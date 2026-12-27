// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Editing;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Macros;

/// <summary>Small charts in cells.</summary>
/// <param name="Of">The sheet of the numbers.</param>
/// <param name="From">The numbers.</param>
/// <param name="Look">What they look like.</param>
public sealed record SparksStep(string Of, Area From, SparkLook Look) : MacroStep
{
    internal override IEnumerable<(string On, Area Area)> Sources() => [(Of, From)];

    internal override void Play(Player p)
    {
        var (sheet, place) = p.Place(this);
        var (from, source) = p.Place(this, Of, From, wider: false);
        // In a list that has become longer there is one for every row.
        place = place.Cols == 1 && At[0].Rows == From.Rows ? place with { Row2 = place.Row1 + source.Rows - 1 } : place;
        p.Editor.AddSparks(sheet, from, source, place, Look);
    }

    internal override bool IsSound() => base.IsSound() && Of.Length is > 0 and <= 31 && Enum.IsDefined(Look.Kind);
}

public sealed record SparkLookStep(SparkLook Look) : MacroStep
{
    internal override void Play(Player p)
    {
        var (sheet, areas) = p.Places(this);
        p.Editor.ChangeSparks(sheet, areas, Look);
    }

    internal override bool IsSound() => base.IsSound() && Enum.IsDefined(Look.Kind);
}

public sealed record DeleteSparksStep : MacroStep
{
    internal override void Play(Player p)
    {
        var (sheet, areas) = p.Places(this);
        p.Editor.DeleteSparks(sheet, areas);
    }
}
