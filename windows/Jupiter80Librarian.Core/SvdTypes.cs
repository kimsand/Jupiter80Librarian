// Port of SVDType.swift, SVDRegistration.swift, SVDLiveSet.swift and SVDTone.swift
using System.Collections.Generic;

namespace Jupiter80Librarian.Core;

public enum SvdSubType { Registration, LiveSet, Tone }

public enum SvdOscType { Unknown, Saw, Square, Pulse, Triangle, Sine, Noise, SuperSaw, Pcm }

public abstract class SvdType
{
    public const string InitRegistrationName = "INIT REGIST";
    public const string InitLiveSetName = "INIT LIVESET";
    public const string InitToneName = "INIT SYNTH";

    protected SvdType(SvdFile svdFile, int orderNr)
    {
        SvdFile = svdFile;
        OrderNr = orderNr;
    }

    protected SvdFile SvdFile { get; }

    public int OrderNr { get; }

    /// <summary>The sound's own name.</summary>
    public abstract string Name { get; }

    /// <summary>True for an uninitialized sound slot.</summary>
    public abstract bool IsInit { get; }
}

public sealed class SvdRegistration : SvdType
{
    private const int RegNameLength = 0x10;

    private SvdBytes _upperBytes = new(0x85, 0x2);
    private SvdBytes _lowerBytes = new(0x8C, 0x2);
    private SvdBytes _soloBytes = new(0x93, 0x2);
    private SvdBytes _percBytes = new(0x9A, 0x2);
    private SvdBytes _soloTypeBytes = new(0x92, 0x1);
    private SvdBytes _percTypeBytes = new(0x99, 0x1);

    internal SvdRegistration(SvdFile svdFile, SvdBytes regBytes, int regBytesOffset, int orderNr)
        : base(svdFile, orderNr)
    {
        RegName = svdFile.StringFromShiftedBytes(new SvdBytes(regBytes.Location, RegNameLength));

        int delta = regBytes.Location - regBytesOffset;
        _upperBytes.Location += delta;
        _lowerBytes.Location += delta;
        _soloBytes.Location += delta;
        _percBytes.Location += delta;
        _soloTypeBytes.Location += delta;
        _percTypeBytes.Location += delta;
    }

    public string RegName { get; }
    public string UpperName { get; private set; } = "";
    /// <summary>Null for Jupiter-50 files, which have no lower part.</summary>
    public string? LowerName { get; private set; }
    public string SoloName { get; private set; } = "";
    public string PercName { get; private set; } = "";

    public SvdLiveSet? UpperLiveSet { get; private set; }
    public SvdLiveSet? LowerLiveSet { get; private set; }
    public SvdPartType SoloToneType { get; private set; }
    public SvdPartType PercToneType { get; private set; }
    public SvdTone? SoloTone { get; private set; }
    public SvdTone? PercTone { get; private set; }

    public override string Name => RegName;
    public override bool IsInit => RegName == InitRegistrationName;

    internal void FindDependencies()
    {
        int upperLocation = SvdFile.NumberFromShiftedBytes(_upperBytes);
        UpperLiveSet = ElementAtOrNull(SvdFile.LiveSets, upperLocation);
        UpperName = UpperLiveSet?.LiveName ?? "";
        UpperLiveSet?.AddDependencyToRegistration(this);

        if (SvdFile.FileFormat == SvdFileFormat.Jupiter80)
        {
            int lowerLocation = SvdFile.NumberFromShiftedBytes(_lowerBytes);
            LowerLiveSet = ElementAtOrNull(SvdFile.LiveSets, lowerLocation);
            LowerName = LowerLiveSet?.LiveName ?? "";
            LowerLiveSet?.AddDependencyToRegistration(this);
        }

        SoloToneType = SvdFile.PartTypeFromBytes(_soloTypeBytes);
        PercToneType = SvdFile.PartTypeFromBytes(_percTypeBytes);

        (SoloTone, SoloName) = ResolvePart(SoloToneType, _soloBytes);
        (PercTone, PercName) = ResolvePart(PercToneType, _percBytes);
    }

    private (SvdTone?, string) ResolvePart(SvdPartType partType, SvdBytes partBytes)
    {
        if (partType.MainType == SvdPartMainType.Synth)
        {
            var tone = ElementAtOrNull(SvdFile.Tones, SvdFile.NumberFromShiftedBytes(partBytes));
            tone?.AddDependencyToRegistration(this);
            return (tone, tone?.ToneName ?? "");
        }

        return (null, SvdFile.PartNameFromShiftedBytes(partBytes, partType));
    }

    internal static T? ElementAtOrNull<T>(List<T> list, int index) where T : class =>
        index >= 0 && index < list.Count ? list[index] : null;
}

public sealed class SvdLiveSet : SvdType
{
    private const int LiveNameLength = 0x10;

    private readonly SvdBytes[] _layerBytes =
    {
        new(0x19F, 0x3), new(0x1C5, 0x3), new(0x1EB, 0x3), new(0x211, 0x3),
    };

    internal SvdLiveSet(SvdFile svdFile, SvdBytes liveBytes, int orderNr) : base(svdFile, orderNr)
    {
        LiveName = svdFile.StringFromShiftedBytes(new SvdBytes(liveBytes.Location, LiveNameLength));

        for (int i = 0; i < _layerBytes.Length; i++)
        {
            _layerBytes[i].Location += liveBytes.Location;
        }
    }

    public string LiveName { get; }
    public List<SvdRegistration> Registrations { get; } = new();
    public List<SvdPartType> LayerToneTypes { get; } = new();
    public List<SvdTone?> LayerTones { get; } = new();
    public List<string> LayerNames { get; } = new();

    public override string Name => LiveName;
    public override bool IsInit => LiveName == InitLiveSetName;

    internal void AddDependencyToRegistration(SvdRegistration registration)
    {
        // Ignore Registrations that are not initialized
        if (!registration.IsInit)
        {
            Registrations.Add(registration);
        }
    }

    internal void FindDependencies()
    {
        foreach (var layerBytes in _layerBytes)
        {
            var meta = SvdFile.UnshiftedBytesFromBytes(layerBytes);
            var typeData = meta[0..1];
            var locationData = meta[1..3];
            var toneType = SvdFile.PartTypeFromData(typeData);

            LayerToneTypes.Add(toneType);

            if (toneType.MainType == SvdPartMainType.Synth)
            {
                var tone = SvdRegistration.ElementAtOrNull(SvdFile.Tones, SvdFile.NumberFromData(locationData, 7));
                LayerTones.Add(tone);
                LayerNames.Add(tone?.ToneName ?? "");
                tone?.AddDependencyToLiveSet(this);
            }
            else
            {
                LayerTones.Add(null);
                LayerNames.Add(SvdFile.PartNameFromData(locationData, toneType));
            }
        }
    }
}

public sealed class SvdTone : SvdType
{
    private const int ToneNameLength = 0x0C;

    private static readonly (int osc, int pcm)[] PartialOffsets = { (0x1E, 0x45), (0x4C, 0x73), (0x7A, 0xA1) };

    internal SvdTone(SvdFile svdFile, SvdBytes toneBytes, int orderNr) : base(svdFile, orderNr)
    {
        ToneName = svdFile.StringFromShiftedBytes(new SvdBytes(toneBytes.Location, ToneNameLength));

        foreach (var (osc, pcm) in PartialOffsets)
        {
            var oscBytes = new SvdBytes(toneBytes.Location + osc, 0x1);
            var pcmBytes = new SvdBytes(toneBytes.Location + pcm, 0x2);

            var oscType = OscTypeFromNumber(svdFile.UnshiftedNumberFromBytes(oscBytes, 3));
            PartialOscTypes.Add(oscType);
            PartialNames.Add(oscType == SvdOscType.Pcm ? svdFile.PcmNameFromNibbleBytes(pcmBytes) : PartialNameFromOscType(oscType));
        }
    }

    public string ToneName { get; }
    public List<SvdRegistration> Registrations { get; } = new();
    public List<SvdLiveSet> LiveSets { get; } = new();
    public List<SvdOscType> PartialOscTypes { get; } = new();
    public List<string> PartialNames { get; } = new();

    public override string Name => ToneName;
    public override bool IsInit => ToneName == InitToneName;

    internal void AddDependencyToRegistration(SvdRegistration registration)
    {
        // Ignore Registrations that are not initialized
        if (!registration.IsInit)
        {
            Registrations.Add(registration);
        }
    }

    internal void AddDependencyToLiveSet(SvdLiveSet liveSet)
    {
        // Ignore Live Sets that are not initialized
        if (!liveSet.IsInit)
        {
            LiveSets.Add(liveSet);
        }
    }

    private static SvdOscType OscTypeFromNumber(int number) => number switch
    {
        0 => SvdOscType.Saw,
        1 => SvdOscType.Square,
        2 => SvdOscType.Pulse,
        3 => SvdOscType.Triangle,
        4 => SvdOscType.Sine,
        5 => SvdOscType.Noise,
        6 => SvdOscType.SuperSaw,
        7 => SvdOscType.Pcm,
        _ => SvdOscType.Unknown,
    };

    public static string PartialNameFromOscType(SvdOscType oscType) => oscType switch
    {
        SvdOscType.Saw => "Saw",
        SvdOscType.Square => "Square",
        SvdOscType.Pulse => "Pulse",
        SvdOscType.Triangle => "Triangle",
        SvdOscType.Sine => "Sine",
        SvdOscType.Noise => "Noise",
        SvdOscType.SuperSaw => "SuperSaw",
        SvdOscType.Pcm => "PCM",
        _ => "Unknown",
    };
}
