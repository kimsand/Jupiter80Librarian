// Port of Jupiter80Librarian/Model/SVDFile.swift
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;

namespace Jupiter80Librarian.Core;

/// <summary>A location/length window into the SVD file, optionally with expected bytes.</summary>
public struct SvdBytes
{
    public int Location;
    public int Length;
    public byte[] Bytes;

    public SvdBytes(int location, byte[] bytes)
    {
        Location = location;
        Bytes = bytes;
        Length = bytes.Length;
    }

    public SvdBytes(int location, int length)
    {
        Location = location;
        Length = length;
        Bytes = Array.Empty<byte>();
    }
}

public enum SvdFileFormat { Unknown, Jupiter80, Jupiter50 }

public enum SvdPartMainType { Unknown, LiveSet, Synth, Acoustic, DrumSet }

public enum SvdPartSubType
{
    Unknown, LiveSet1, LiveSet2, Synth1, Synth2,
    AcousticPiano, Acoustic1, Acoustic2, Acoustic3, AcousticTWOrgan,
    DrumSet1, DrumSet2,
}

public readonly record struct SvdPartType(SvdPartMainType MainType, SvdPartSubType SubType);

public sealed class SvdFile
{
    private static readonly SvdBytes BytesSVD = new(0x2, new byte[] { 0x53, 0x56, 0x44 });
    private static readonly SvdBytes BytesREG = new(0x10, new byte[] { 0x52, 0x45, 0x47 });
    private static readonly SvdBytes BytesJPTR = new(0x14, new byte[] { 0x4A, 0x50, 0x54, 0x52 });
    private static readonly SvdBytes BytesJP50 = new(0x14, new byte[] { 0x4A, 0x50, 0x35, 0x30 });
    private static readonly SvdBytes BytesVCL = new(0x40, new byte[] { 0x56, 0x43, 0x4C });
    private static readonly SvdBytes BytesSYS = new(0x50, new byte[] { 0x53, 0x59, 0x53 });
    private static readonly SvdBytes BytesRBN = new(0x60, new byte[] { 0x52, 0x42, 0x4E });

    private const int LiveMetaLength = 0x0c;
    private const int ToneMetaLength = 0x0c;

    private const int PartTypeLiveSet1 = 0xD4;
    private const int PartTypeLiveSet2 = 0x54;
    private const int PartTypeSynth1 = 0xDD;
    private const int PartTypeSynth2 = 0x5D;
    private const int PartTypeAcousticPiano = 0x5A; // MSB: 90
    private const int PartTypeAcoustic1 = 0x59; // MSB: 89
    private const int PartTypeAcoustic2 = 0xD9;
    private const int PartTypeAcoustic3 = 0xDA;
    private const int PartTypeAcousticTWOrgan = 0x5C;
    private const int PartTypeDrumSet1 = 0x56;
    private const int PartTypeDrumSet2 = 0xD6;

    private SvdBytes _nrOfRegsBytes = new(0x40, 0x4);
    private SvdBytes _regBytes = new(0x50, 0x2F4);
    private SvdBytes _nrOfLivesBytes = new(0x0, 0x4);
    private SvdBytes _liveBytes = new(0x0, 0x48E);
    private SvdBytes _nrOfTonesBytes = new(0x0, 0x4);
    private SvdBytes _toneBytes = new(0x0, 0xA8);

    private readonly byte[] _fileData;

    public bool IsFileValid { get; }
    public int HeaderOffset { get; private set; }
    public SvdFileFormat FileFormat { get; private set; } = SvdFileFormat.Unknown;

    public int NrOfRegs { get; private set; }
    public int NrOfLives { get; private set; }
    public int NrOfTones { get; private set; }

    public List<SvdRegistration> Registrations { get; } = new();
    public List<SvdLiveSet> LiveSets { get; } = new();
    public List<SvdTone> Tones { get; } = new();

    public SvdFile(byte[] fileData)
    {
        _fileData = fileData ?? throw new ArgumentNullException(nameof(fileData));

        IsFileValid = CheckValidityOfData();
        if (!IsFileValid)
        {
            return;
        }

        FindHeaderOffset();
        FindPartLengths();
        FindRegistrations();
        FindLiveSets();
        FindTones();

        foreach (var reg in Registrations)
        {
            reg.FindDependencies();
        }

        foreach (var live in LiveSets)
        {
            live.FindDependencies();
        }
    }

    public static SvdFile Load(string path) => new(System.IO.File.ReadAllBytes(path));

    private bool CheckValidityOfData()
    {
        if (_fileData.Length < 0x70)
        {
            return false;
        }

        if (!CompareData(BytesSVD))
        {
            return false;
        }

        if (!CompareData(BytesREG))
        {
            return false;
        }

        if (CompareData(BytesJPTR))
        {
            FileFormat = SvdFileFormat.Jupiter80;
        }
        else if (CompareData(BytesJP50))
        {
            FileFormat = SvdFileFormat.Jupiter50;
        }

        return true;
    }

    private void FindHeaderOffset()
    {
        if (CompareData(BytesVCL)) HeaderOffset += 0x10;
        if (CompareData(BytesSYS)) HeaderOffset += 0x10;
        if (CompareData(BytesRBN)) HeaderOffset += 0x10;
    }

    private void FindPartLengths()
    {
        _regBytes.Location += HeaderOffset;
        _nrOfRegsBytes.Location += HeaderOffset;

        NrOfRegs = NumberFromBytes(_nrOfRegsBytes);

        _nrOfLivesBytes.Location = _regBytes.Location + (NrOfRegs * _regBytes.Length);
        NrOfLives = NumberFromBytes(_nrOfLivesBytes);
        _liveBytes.Location = _nrOfLivesBytes.Location + _nrOfLivesBytes.Length + LiveMetaLength;

        _nrOfTonesBytes.Location = _liveBytes.Location + (NrOfLives * _liveBytes.Length);
        NrOfTones = NumberFromBytes(_nrOfTonesBytes);
        _toneBytes.Location = _nrOfTonesBytes.Location + _nrOfTonesBytes.Length + ToneMetaLength;

        Debug.WriteLine($"Nr of regs: {NrOfRegs}, lives: {NrOfLives}, tones: {NrOfTones}");
    }

    private void FindRegistrations()
    {
        for (int index = 0; index < NrOfRegs; index++)
        {
            var regBytes = _regBytes;
            regBytes.Location += regBytes.Length * index;
            Registrations.Add(new SvdRegistration(this, regBytes, _regBytes.Location - HeaderOffset, index + 1));
        }
    }

    private void FindLiveSets()
    {
        for (int index = 0; index < NrOfLives; index++)
        {
            var liveBytes = _liveBytes;
            liveBytes.Location += liveBytes.Length * index;
            LiveSets.Add(new SvdLiveSet(this, liveBytes, index + 1));
        }
    }

    private void FindTones()
    {
        for (int index = 0; index < NrOfTones; index++)
        {
            var toneBytes = _toneBytes;
            toneBytes.Location += toneBytes.Length * index;
            Tones.Add(new SvdTone(this, toneBytes, index + 1));
        }
    }

    // MARK: - Byte helpers

    /// <summary>Returns the bytes in the given window. Bytes past the end of the file read as zero.</summary>
    internal byte[] DataFromBytes(SvdBytes byteStruct)
    {
        var result = new byte[byteStruct.Length];
        int start = byteStruct.Location;
        int available = Math.Max(0, Math.Min(byteStruct.Length, _fileData.Length - start));
        if (start >= 0 && available > 0)
        {
            Buffer.BlockCopy(_fileData, start, result, 0, available);
        }
        return result;
    }

    internal bool CompareData(SvdBytes byteStruct)
    {
        var data = DataFromBytes(byteStruct);
        return data.AsSpan().SequenceEqual(byteStruct.Bytes);
    }

    internal int NumberFromBytes(SvdBytes byteStruct) => NumberFromData(DataFromBytes(byteStruct), 8);

    internal int NumberFromShiftedBytes(SvdBytes byteStruct) => NumberFromData(UnshiftedBytesFromBytes(byteStruct), 7);

    /// <summary>
    /// Combines bytes into a number. The last byte is the least significant; each preceding byte
    /// is weighted by 2^(nrOfBits + i). This mirrors the original implementation exactly.
    /// </summary>
    internal static int NumberFromData(byte[] bytes, int nrOfBits)
    {
        if (bytes.Length == 0) return 0;

        long number = bytes[^1];
        int iteration = 0;
        for (int i = bytes.Length - 2; i >= 0; i--)
        {
            number += (long)bytes[i] << (nrOfBits + iteration);
            iteration++;
        }
        return (int)Math.Clamp(number, int.MinValue, int.MaxValue);
    }

    // 7 bytes shifted contain 8 bytes of information unshifted.
    // We only need to read 7 bytes (shifted) to produce 8 (unshifted).
    // Instead of unshifting the bytes, the 7 bits can be extracted by offset.
    // We need to read at most two bytes each step to extract all 7 bits.
    // Each step we increase the byte offset by 1 (reading two bytes).
    // Each step we decrease the bit offset by 1.
    // In eight steps the bit offset has wrapped around.
    private static readonly ushort[] Bitmasks =
    {
        0b1111111000000000, 0b0000000111111100, 0b0000001111111000, 0b0000011111110000,
        0b0000111111100000, 0b0001111111000000, 0b0011111110000000, 0b0111111100000000,
    };

    private static readonly int[] Shiftbits = { 9, 2, 3, 4, 5, 6, 7, 8 };

    internal byte[] UnshiftedBytesFromBytes(SvdBytes byteStruct)
    {
        var byteData = DataFromBytes(byteStruct);
        var unshifted = new byte[byteStruct.Length];

        int byteIndex = 0;
        int bitmaskIndex = 0;

        for (int i = 0; i < byteStruct.Length; i++)
        {
            byte hi = byteIndex < byteData.Length ? byteData[byteIndex] : (byte)0;
            byte lo = byteIndex + 1 < byteData.Length ? byteData[byteIndex + 1] : (byte)0;
            ushort twoBytes = (ushort)((hi << 8) | lo);

            unshifted[i] = (byte)((twoBytes & Bitmasks[bitmaskIndex]) >> Shiftbits[bitmaskIndex]);

            bitmaskIndex++;
            if (bitmaskIndex > 7)
            {
                bitmaskIndex = 0;
            }

            // For each eighth byte, skip incrementing the index.
            if (bitmaskIndex != 1)
            {
                byteIndex++;
            }
        }

        return unshifted;
    }

    internal int UnshiftedNumberFromBytes(SvdBytes byteStruct, int nrOfBits)
    {
        var data = DataFromBytes(byteStruct);
        return data.Length == 0 ? 0 : data[0] >> (8 - nrOfBits);
    }

    internal string StringFromShiftedBytes(SvdBytes byteStruct) => StringFromData(UnshiftedBytesFromBytes(byteStruct));

    internal static string StringFromData(byte[] data)
    {
        var sb = new StringBuilder(data.Length);
        foreach (var b in data)
        {
            sb.Append(b < 0x80 ? (char)b : '?');
        }
        return sb.ToString().Trim(' ', '\t', '\0');
    }

    internal static string PartMapKeyFromData(byte[] data, int location)
    {
        int v1 = location < data.Length ? data[location] : 0;
        int v2 = location + 1 < data.Length ? data[location + 1] : 0;
        return $"{v1} {v2 + 1}";
    }

    internal string PcmMapKeyFromNibbleBytes(SvdBytes byteStruct)
    {
        var data = DataFromBytes(byteStruct);
        var hex = $"{data[0]:X2}{data[1]:X2}";
        // Remove last nibble which belongs to the next byte
        return hex[..^1];
    }

    internal string PcmNameFromNibbleBytes(SvdBytes byteStruct) =>
        Mapping.PcmMap.TryGetValue(PcmMapKeyFromNibbleBytes(byteStruct), out var name) ? name : "";

    internal SvdPartType PartTypeFromBytes(SvdBytes byteStruct) => PartTypeFromData(DataFromBytes(byteStruct));

    internal static SvdPartType PartTypeFromData(byte[] data)
    {
        int partByte = data.Length > 0 ? data[0] : 0;

        return partByte switch
        {
            PartTypeSynth1 => new(SvdPartMainType.Synth, SvdPartSubType.Synth1),
            PartTypeSynth2 => new(SvdPartMainType.Synth, SvdPartSubType.Synth2),
            PartTypeAcousticPiano => new(SvdPartMainType.Acoustic, SvdPartSubType.AcousticPiano),
            PartTypeAcoustic1 => new(SvdPartMainType.Acoustic, SvdPartSubType.Acoustic1),
            PartTypeAcoustic2 => new(SvdPartMainType.Acoustic, SvdPartSubType.Acoustic2),
            PartTypeAcoustic3 => new(SvdPartMainType.Acoustic, SvdPartSubType.Acoustic3),
            PartTypeAcousticTWOrgan => new(SvdPartMainType.Acoustic, SvdPartSubType.AcousticTWOrgan),
            PartTypeDrumSet1 => new(SvdPartMainType.DrumSet, SvdPartSubType.DrumSet1),
            PartTypeDrumSet2 => new(SvdPartMainType.DrumSet, SvdPartSubType.DrumSet2),
            PartTypeLiveSet1 => new(SvdPartMainType.LiveSet, SvdPartSubType.LiveSet1),
            PartTypeLiveSet2 => new(SvdPartMainType.LiveSet, SvdPartSubType.LiveSet2),
            _ => new(SvdPartMainType.Unknown, SvdPartSubType.Unknown),
        };
    }

    internal string PartNameFromShiftedBytes(SvdBytes byteStruct, SvdPartType partType) =>
        PartNameFromPartKey(PartMapKeyFromData(UnshiftedBytesFromBytes(byteStruct), 0), partType);

    internal static string PartNameFromData(byte[] data, SvdPartType partType) =>
        PartNameFromPartKey(PartMapKeyFromData(data, 0), partType);

    internal static string PartNameFromPartKey(string partKey, SvdPartType partType)
    {
        string? name = null;

        if (partType.MainType == SvdPartMainType.Acoustic)
        {
            // 0xDA (Acoustic3) is the high-bit twin of the piano type 0x5A, as 0xD9/0x59 and 0xDD/0x5D are pairs.
            // Factory files use it with piano keys ("67 n"), so try the piano table first. The macOS
            // original only looked in the general table and left these names blank.
            bool isPiano = partType.SubType is SvdPartSubType.AcousticPiano or SvdPartSubType.Acoustic3;
            if (!(isPiano && Mapping.PartMapAcousticPianos.TryGetValue(partKey, out name)) && partType.SubType != SvdPartSubType.AcousticPiano)
            {
                Mapping.PartMapAcoustic.TryGetValue(partKey, out name);
            }
        }
        else if (partType.MainType == SvdPartMainType.DrumSet)
        {
            Mapping.PartMapDrumSet.TryGetValue(partKey, out name);
        }

        return name ?? "";
    }
}
