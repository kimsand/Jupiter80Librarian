// UI-independent list logic ported from SuperListViewController.swift and its subclasses.
using System;
using System.Collections.Generic;
using System.Linq;

namespace Jupiter80Librarian.Core;

public enum DependencyFilter { All = 1, Selected, Used, Unused }

/// <summary>How a cell should be coloured (mapped to real colours by the UI).</summary>
public enum CellStyle { Normal, Dimmed, Acoustic, DrumSet, Oscillator }

/// <summary>A column in one of the main lists.</summary>
public sealed record ListColumn(string Header, int Width, bool IsOrder, Func<SvdType, string> Value, Func<SvdType, CellStyle> Style)
{
    /// <summary>Columns other than Order get a filter box.</summary>
    public bool IsFilterable => !IsOrder;
}

public static class ListLogic
{
    // MARK: - Columns

    public static IReadOnlyList<ListColumn> ColumnsFor(SvdSubType subType, SvdFileFormat format) => subType switch
    {
        SvdSubType.Registration => new[]
        {
            OrderColumn(),
            new ListColumn("Registration Name", 150, false, t => R(t).RegName, t => NameStyle(t)),
            new ListColumn("Upper Live Set", 150, false, t => R(t).UpperName, t => LinkedStyle(t, R(t).UpperLiveSet)),
            new ListColumn("Lower Live Set", 150, false,
                t => format == SvdFileFormat.Jupiter80 ? R(t).LowerName ?? "" : "NOT USED",
                t => format == SvdFileFormat.Jupiter80 ? LinkedStyle(t, R(t).LowerLiveSet) : CellStyle.Dimmed),
            new ListColumn("Solo Tone", 130, false, t => R(t).SoloName, t => PartStyle(t, R(t).SoloTone, R(t).SoloToneType)),
            new ListColumn("Perc Tone", 130, false, t => R(t).PercName, t => PartStyle(t, R(t).PercTone, R(t).PercToneType)),
        },
        SvdSubType.LiveSet => new[]
        {
            OrderColumn(),
            new ListColumn("Live Set Name", 150, false, t => L(t).LiveName, t => NameStyle(t)),
            LayerColumn(0), LayerColumn(1), LayerColumn(2), LayerColumn(3),
        },
        SvdSubType.Tone => new[]
        {
            OrderColumn(),
            new ListColumn("Tone Name", 150, false, t => T(t).ToneName, t => NameStyle(t)),
            PartialColumn(0), PartialColumn(1), PartialColumn(2),
        },
        _ => throw new ArgumentOutOfRangeException(nameof(subType)),
    };

    private static SvdRegistration R(SvdType t) => (SvdRegistration)t;
    private static SvdLiveSet L(SvdType t) => (SvdLiveSet)t;
    private static SvdTone T(SvdType t) => (SvdTone)t;

    private static ListColumn OrderColumn() =>
        new("Order", 60, true, t => t.OrderNr.ToString(), _ => CellStyle.Normal);

    private static ListColumn LayerColumn(int i) =>
        new($"Layer {i + 1} Tone", 130, false, t => L(t).LayerNames[i], t => PartStyle(t, L(t).LayerTones[i], L(t).LayerToneTypes[i]));

    private static ListColumn PartialColumn(int i) =>
        new($"Partial {i + 1}", 130, false, t => T(t).PartialNames[i], t => OscStyle(t, T(t).PartialOscTypes[i]));

    // MARK: - Text colours based on sound type and sound name
    // In the original, cells after the name column are dimmed when the row's own sound is an INIT sound.

    private static CellStyle NameStyle(SvdType row) => row.IsInit ? CellStyle.Dimmed : CellStyle.Normal;

    private static CellStyle LinkedStyle(SvdType row, SvdType? linked) =>
        row.IsInit || (linked?.IsInit ?? false) ? CellStyle.Dimmed : CellStyle.Normal;

    private static CellStyle PartStyle(SvdType row, SvdTone? tone, SvdPartType partType)
    {
        if (tone != null) return LinkedStyle(row, tone);
        if (row.IsInit) return CellStyle.Dimmed;
        return partType.MainType switch
        {
            SvdPartMainType.Acoustic => CellStyle.Acoustic,
            SvdPartMainType.DrumSet => CellStyle.DrumSet,
            _ => CellStyle.Normal,
        };
    }

    private static CellStyle OscStyle(SvdType row, SvdOscType oscType)
    {
        if (row.IsInit) return CellStyle.Dimmed;
        return oscType == SvdOscType.Pcm ? CellStyle.Acoustic : CellStyle.Oscillator;
    }

    // MARK: - Filtering

    public static IReadOnlyList<SvdType> AllOfType(SvdFile file, SvdSubType subType) => subType switch
    {
        SvdSubType.Registration => file.Registrations,
        SvdSubType.LiveSet => file.LiveSets,
        _ => file.Tones,
    };

    public static bool IsUsed(SvdType type) => type switch
    {
        SvdLiveSet live => live.Registrations.Count > 0,
        SvdTone tone => tone.LiveSets.Count > 0 || tone.Registrations.Count > 0,
        _ => true,
    };

    public static IEnumerable<SvdType> FilterOnDependencies(IEnumerable<SvdType> types, DependencyFilter filter, ICollection<SvdType> selected) =>
        filter switch
        {
            DependencyFilter.Selected => types.Where(selected.Contains),
            DependencyFilter.Used => types.Where(t => t is not SvdRegistration && IsUsed(t)),
            DependencyFilter.Unused => types.Where(t => t is not SvdRegistration && !IsUsed(t)),
            _ => types,
        };

    /// <summary>
    /// A value matches when it contains every whitespace-separated word of the filter text (case-insensitive).
    /// </summary>
    public static bool MatchesFilterText(string value, string filterText)
    {
        var words = filterText.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return words.All(w => value.Contains(w, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Applies the dependency filter and then every non-empty column filter.</summary>
    public static List<SvdType> Filter(
        IEnumerable<SvdType> types,
        IReadOnlyList<ListColumn> columns,
        IReadOnlyList<string?> columnFilters,
        DependencyFilter dependencyFilter,
        ICollection<SvdType> selected)
    {
        var result = FilterOnDependencies(types, dependencyFilter, selected);

        for (int i = 0; i < columns.Count && i < columnFilters.Count; i++)
        {
            var text = columnFilters[i];
            if (string.IsNullOrWhiteSpace(text) || !columns[i].IsFilterable) continue;

            var column = columns[i];
            result = result.Where(t => MatchesFilterText(column.Value(t), text));
        }

        return result.ToList();
    }

    // MARK: - Dependencies

    /// <summary>Registrations using any of the given Live Sets, ordered by order number.</summary>
    public static List<SvdRegistration> RegistrationsUsingLiveSets(IEnumerable<SvdLiveSet> liveSets) =>
        liveSets.SelectMany(l => l.Registrations).Distinct().OrderBy(r => r.OrderNr).ToList();

    /// <summary>Live Sets using any of the given Tones, ordered by order number.</summary>
    public static List<SvdLiveSet> LiveSetsUsingTones(IEnumerable<SvdTone> tones) =>
        tones.SelectMany(t => t.LiveSets).Distinct().OrderBy(l => l.OrderNr).ToList();

    /// <summary>
    /// Registrations using any of the given Tones directly (solo/perc), and optionally
    /// indirectly through a Live Set, ordered by order number.
    /// </summary>
    public static List<SvdRegistration> RegistrationsUsingTones(IEnumerable<SvdTone> tones, bool includeRegsFromLiveSets)
    {
        var toneList = tones.ToList();
        var regs = toneList.SelectMany(t => t.Registrations);
        if (includeRegsFromLiveSets)
        {
            regs = regs.Concat(toneList.SelectMany(t => t.LiveSets).SelectMany(l => l.Registrations));
        }
        return regs.Distinct().OrderBy(r => r.OrderNr).ToList();
    }

    // MARK: - Sorting

    /// <summary>Sorts by a column; the Order column sorts numerically, others by text.</summary>
    public static List<SvdType> Sort(IEnumerable<SvdType> types, ListColumn column, bool ascending)
    {
        IOrderedEnumerable<SvdType> ordered = column.IsOrder
            ? (ascending ? types.OrderBy(t => t.OrderNr) : types.OrderByDescending(t => t.OrderNr))
            : (ascending
                ? types.OrderBy(column.Value, StringComparer.CurrentCultureIgnoreCase)
                : types.OrderByDescending(column.Value, StringComparer.CurrentCultureIgnoreCase));

        // Stable tie-break on order number
        return ordered.ThenBy(t => t.OrderNr).ToList();
    }
}
