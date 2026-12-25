// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Matrix.Sheets.Slicers;

namespace Matrix.Sheets.Macros;

/// <summary>A new slicer or timeline for the table or pivot table the cells belong to.</summary>
/// <param name="Column">The name of the column.</param>
/// <param name="Made">The name it got.</param>
public sealed record AddSlicerStep(string Column, bool Timeline, DrawingPlace Place, string Made) : MacroStep
{
    internal override void Play(Player p)
    {
        var (sheet, area) = p.Place(this);
        var place = p.PlaceNow(this, Place, true);
        // In a table only its filter is concerned; everywhere else a pivot table is meant.
        var name = p.Editor.Book.TableAt(sheet, area.Row1, area.Col1) is { } table && !Timeline ? p.Editor.AddSlicer(table, Column, place) : p.Editor.AddSlicer(p.Pivot(this), Column, Timeline, place);
        p.MadeObject(sheet, Made, name);
    }

    internal override bool IsSound() => base.IsSound() && Column.Length is > 0 and <= MaxText && Made.Length <= 255 && ObjectStep.IsSound(Place);
}

/// <summary>What is done with a slicer or a timeline, known by the name of its window.</summary>
public abstract record SlicerStep(string Name) : ObjectStep(Name)
{
    private protected Slicer Now(Player p) => p.Object(this).Slicer is { } name && p.Editor.Book.Slicers.Named(p.Sheet(this), name) is { } slicer ? slicer : throw new EditRefusedException("refused.macroObject", Name);
}

/// <summary>Only some items are let through; null: all of them. An empty name means the empty cells.</summary>
public sealed record SliceStep(string Name, IReadOnlyList<string>? Items) : SlicerStep(Name)
{
    internal override void Play(Player p) => p.Editor.Slice(Now(p), Items);

    internal override bool IsSound() => base.IsSound() && Items is null or { Count: > 0 and <= 100_000 } && Items?.All(i => i is { Length: <= MaxText }) != false;
}

/// <summary>Only the days from one to another are let through, counted from 1900; without them all are.</summary>
public sealed record SliceDaysStep(string Name, double? From, double? To) : SlicerStep(Name)
{
    internal override void Play(Player p) => p.Editor.SliceDays(Now(p), From is { } from && To is { } to ? (from, to) : null);

    internal override bool IsSound() => base.IsSound() && From is null == To is null && From is null or (>= 0 and < 3_000_000) && To is null or (>= 0 and < 3_000_000);
}

public sealed record SlicerLookStep(string Name, SlicerLook Look) : SlicerStep(Name)
{
    internal override void Play(Player p) => p.Editor.SetSlicerLook(Now(p), Look);

    internal override bool IsSound() => base.IsSound() && Look is not null && Look.Caption is not { Length: > MaxText } && Look.Style is not { Length: > 255 } && Look.Columns is null or (>= 1 and <= 200) && Look.RowHeight is null or (>= 0 and <= 1e9) && Look.Level is null or (>= TimeLevel.Years and <= TimeLevel.Days);
}

/// <summary>The pivot tables a slicer filters, by their names.</summary>
public sealed record ConnectSlicerStep(string Name, IReadOnlyList<string> Pivots) : SlicerStep(Name)
{
    internal override void Play(Player p)
    {
        var all = p.Editor.Book.Sheets.SelectMany(s => s.Pivots.All).ToList();
        p.Editor.ConnectSlicer(Now(p), [.. Pivots.Select(n => all.FirstOrDefault(t => string.Equals(t.Name, n, StringComparison.OrdinalIgnoreCase)) ?? throw new EditRefusedException("refused.macroPivot", n))]);
    }

    internal override bool IsSound() => base.IsSound() && Pivots is { Count: > 0 and <= 1000 } && Pivots.All(n => n is { Length: > 0 and <= 255 });
}
