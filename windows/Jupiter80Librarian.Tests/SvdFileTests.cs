using Jupiter80Librarian.Core;
using Xunit;

namespace Jupiter80Librarian.Tests;

public class SvdFileTests
{
    private static byte[] SampleBytes() => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "MiamiVice.SVD"));

    private static SvdFile Sample() => new(SampleBytes());

    /// <summary>Packs 7-bit values MSB-first into the byte stream at offset, keeping trailing bits intact.</summary>
    private static void PackSevenBit(byte[] data, int offset, params int[] values)
    {
        int bit = 0;
        foreach (var value in values)
        {
            for (int b = 6; b >= 0; b--, bit++)
            {
                int byteIndex = offset + bit / 8;
                int mask = 0x80 >> (bit % 8);
                if (((value >> b) & 1) == 1) data[byteIndex] |= (byte)mask;
                else data[byteIndex] &= (byte)~mask;
            }
        }
    }

    [Fact]
    public void ParsesHeader()
    {
        var file = Sample();

        Assert.True(file.IsFileValid);
        Assert.Equal(SvdFileFormat.Jupiter80, file.FileFormat);
        Assert.Equal(1, file.NrOfRegs);
        Assert.Equal(2, file.NrOfLives);
        Assert.Equal(10, file.NrOfTones);
    }

    [Fact]
    public void ParsesRegistration()
    {
        var reg = Sample().Registrations.Single();

        Assert.Equal("Miami Vice", reg.RegName);
        Assert.Equal("Miami Vice Lead", reg.UpperName);
        Assert.Equal("Miami Vice Strng", reg.LowerName);
        Assert.Equal("Celesta", reg.SoloName);
        Assert.Equal("AnalogBrs 8", reg.PercName);
        Assert.Equal(SvdPartMainType.Synth, reg.SoloToneType.MainType);
        Assert.Equal("Celesta", reg.SoloTone?.ToneName);
    }

    [Fact]
    public void ParsesLiveSetsAndLayers()
    {
        var file = Sample();

        Assert.Equal(new[] { "Miami Vice Lead", "Miami Vice Strng" }, file.LiveSets.Select(l => l.LiveName));
        Assert.Equal(new[] { "Miami Pipe", "Miami Vox", "Miami Vox 2", "Miami Pluck" }, file.LiveSets[0].LayerNames);
        Assert.Equal(new[] { "SoftPad 13", "JP8Strings24", "JP8 Strings1", "JP8 Strings4" }, file.LiveSets[1].LayerNames);
        Assert.All(file.LiveSets, l => Assert.Equal(file.Registrations, l.Registrations));
    }

    [Fact]
    public void ParsesTonesAndPartials()
    {
        var file = Sample();
        var strings1 = file.Tones[0];

        Assert.Equal("JP8 Strings1", strings1.ToneName);
        Assert.Equal(new[] { "SuperSaw", "SynStrings 1", "Fine Wine" }, strings1.PartialNames);
        Assert.Equal(new[] { SvdOscType.SuperSaw, SvdOscType.Pcm, SvdOscType.Pcm }, strings1.PartialOscTypes);

        var pluck = file.Tones.Single(t => t.ToneName == "Miami Pluck");
        Assert.Equal(new[] { "Pulse", "Wire String", "Pulse" }, pluck.PartialNames);
    }

    [Fact]
    public void ResolvesToneDependencies()
    {
        var file = Sample();
        var celesta = file.Tones.Single(t => t.ToneName == "Celesta");
        var strings1 = file.Tones.Single(t => t.ToneName == "JP8 Strings1");

        Assert.Equal(file.Registrations, celesta.Registrations);
        Assert.Empty(celesta.LiveSets);
        Assert.Equal(new[] { file.LiveSets[1] }, strings1.LiveSets);
        Assert.Empty(strings1.Registrations);
    }

    [Fact]
    public void ResolvesAcousticAndDrumLayerNames()
    {
        var data = SampleBytes();
        // First Live Set starts after: 0x50 (regs) + 1 reg * 0x2F4 + 4 (count) + 0x0C (meta)
        int liveStart = 0x50 + 0x2F4 + 4 + 0x0C;
        PackSevenBit(data, liveStart + 0x19F, 0x5A, 67, 0); // Acoustic piano "67 1"
        PackSevenBit(data, liveStart + 0x1C5, 0x56, 64, 0); // Drum set "64 1"
        PackSevenBit(data, liveStart + 0x1EB, 0x59, 64, 24); // Acoustic "64 25"

        var live = new SvdFile(data).LiveSets[0];

        Assert.Equal("Concert Grand", live.LayerNames[0]);
        Assert.Equal(SvdPartMainType.Acoustic, live.LayerToneTypes[0].MainType);
        Assert.Null(live.LayerTones[0]);
        Assert.Equal("Standard 1", live.LayerNames[1]);
        Assert.Equal(SvdPartMainType.DrumSet, live.LayerToneTypes[1].MainType);
        Assert.Equal("Nylon Guitar", live.LayerNames[2]);
        Assert.Equal("Miami Pluck", live.LayerNames[3]);
    }

    [Fact]
    public void ResolvesPianoNamesForHighBitAcousticType()
    {
        var data = SampleBytes();
        // Registration 1 solo part: raw type byte at 0x92, 7-bit packed key at 0x93
        data[0x92] = 0xDA;
        PackSevenBit(data, 0x93, 67, 3); // "67 4"

        var reg = new SvdFile(data).Registrations[0];

        Assert.Equal(SvdPartMainType.Acoustic, reg.SoloToneType.MainType);
        Assert.Equal("Grand Piano3", reg.SoloName);
        Assert.Null(reg.SoloTone);
    }

    [Fact]
    public void UnshiftingDecodesSevenBitStream()
    {
        var values = Enumerable.Range(0, 20).Select(i => (i * 37 + 5) & 0x7F).ToArray();
        var data = SampleBytes();
        int offset = 0x100;
        PackSevenBit(data, offset, values);

        var decoded = new SvdFile(data).UnshiftedBytesFromBytes(new SvdBytes(offset, values.Length));

        Assert.Equal(values.Select(v => (byte)v), decoded);
    }

    [Fact]
    public void RejectsNonSvdData()
    {
        Assert.False(new SvdFile(new byte[0x200]).IsFileValid);
        Assert.False(new SvdFile(new byte[4]).IsFileValid);
    }

    [Fact]
    public void TruncatedFileDoesNotThrow()
    {
        var data = SampleBytes()[..0x400];

        var file = new SvdFile(data);

        Assert.True(file.IsFileValid);
    }

    [Fact]
    public void DetectsJupiter50()
    {
        var data = SampleBytes();
        "JP50"u8.CopyTo(data.AsSpan(0x14));

        var file = new SvdFile(data);

        Assert.Equal(SvdFileFormat.Jupiter50, file.FileFormat);
        Assert.Null(file.Registrations[0].LowerName);
        Assert.Equal(new[] { file.Registrations[0] }, file.LiveSets[0].Registrations);
        Assert.Empty(file.LiveSets[1].Registrations);
    }
}

public class ListLogicTests
{
    private static SvdFile Sample() => new(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "MiamiVice.SVD")));

    [Theory]
    [InlineData("JP8 Strings1", "strings", true)]
    [InlineData("JP8 Strings1", "jp8 str", true)]
    [InlineData("JP8 Strings1", "str jp8", true)]
    [InlineData("JP8 Strings1", "pad", false)]
    [InlineData("JP8 Strings1", "", true)]
    public void MatchesAllWords(string value, string filter, bool expected) =>
        Assert.Equal(expected, ListLogic.MatchesFilterText(value, filter));

    [Fact]
    public void FiltersByColumnText()
    {
        var file = Sample();
        var columns = ListLogic.ColumnsFor(SvdSubType.Tone, file.FileFormat);
        var filters = new string?[columns.Count];
        filters[2] = "synstrings"; // Partial 1

        var result = ListLogic.Filter(file.Tones, columns, filters, DependencyFilter.All, new List<SvdType>());

        Assert.Equal(new[] { "JP8 Strings4", "JP8Strings24" }, result.Select(t => t.Name));
    }

    [Fact]
    public void FiltersUsedUnusedAndSelected()
    {
        var file = Sample();
        var columns = ListLogic.ColumnsFor(SvdSubType.Tone, file.FileFormat);
        var none = new string?[columns.Count];

        Assert.Equal(10, ListLogic.Filter(file.Tones, columns, none, DependencyFilter.Used, new List<SvdType>()).Count);
        Assert.Empty(ListLogic.Filter(file.Tones, columns, none, DependencyFilter.Unused, new List<SvdType>()));

        var selected = new List<SvdType> { file.Tones[3], file.Tones[1] };
        Assert.Equal(new[] { file.Tones[1], file.Tones[3] }, ListLogic.Filter(file.Tones, columns, none, DependencyFilter.Selected, selected));
    }

    [Fact]
    public void BuildsDependencyLists()
    {
        var file = Sample();
        var strings1 = file.Tones.Single(t => t.ToneName == "JP8 Strings1");

        Assert.Empty(ListLogic.RegistrationsUsingTones(new[] { strings1 }, includeRegsFromLiveSets: false));
        Assert.Equal(file.Registrations, ListLogic.RegistrationsUsingTones(new[] { strings1 }, includeRegsFromLiveSets: true));
        Assert.Equal(new[] { file.LiveSets[1] }, ListLogic.LiveSetsUsingTones(new[] { strings1 }));
        Assert.Equal(file.Registrations, ListLogic.RegistrationsUsingLiveSets(file.LiveSets));
    }

    [Fact]
    public void SortsByTextAndOrder()
    {
        var file = Sample();
        var columns = ListLogic.ColumnsFor(SvdSubType.Tone, file.FileFormat);

        var byName = ListLogic.Sort(file.Tones, columns[1], ascending: true);
        Assert.Equal("AnalogBrs 8", byName[0].Name);

        var byOrderDesc = ListLogic.Sort(file.Tones, columns[0], ascending: false);
        Assert.Equal(10, byOrderDesc[0].OrderNr);
    }

    [Fact]
    public void Jupiter50ShowsLowerAsNotUsed()
    {
        var columns = ListLogic.ColumnsFor(SvdSubType.Registration, SvdFileFormat.Jupiter50);
        var reg = Sample().Registrations[0];

        Assert.Equal("NOT USED", columns[3].Value(reg));
        Assert.Equal(CellStyle.Dimmed, columns[3].Style(reg));
    }
}
