// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
namespace Matrix.Sheets.Charts;

/// <summary>What a chart looks like, as one chooses it: the kind of its marks and how they stand to each other.</summary>
/// <param name="Kind">The marks.</param>
/// <param name="Stacking">Beside or on top of each other.</param>
/// <param name="Lines">For points only: they are joined by lines.</param>
public sealed record ChartForm(ChartKind Kind, Stacking Stacking = Stacking.None, bool Lines = false)
{
    /// <summary>
    /// The ones to choose from. Areas come only on top of each other: side by side the ones behind would be covered.
    /// </summary>
    public static readonly IReadOnlyList<ChartForm> Offered =
    [
        new(ChartKind.Column), new(ChartKind.Column, Stacking.Stacked), new(ChartKind.Column, Stacking.Full),
        new(ChartKind.Bar), new(ChartKind.Bar, Stacking.Stacked), new(ChartKind.Bar, Stacking.Full),
        new(ChartKind.Line), new(ChartKind.Area, Stacking.Stacked), new(ChartKind.Pie),
        new(ChartKind.Ring), new(ChartKind.Scatter), new(ChartKind.Scatter, Lines: true),
    ];

    /// <summary>A pie or a ring: slices of a whole, without axes.</summary>
    public bool IsRound => Kind is ChartKind.Pie or ChartKind.Ring;

    /// <summary>Bars standing or lying.</summary>
    public bool IsBars => Kind is ChartKind.Column or ChartKind.Bar;

    /// <summary>The marks are lines or points; their colour is that of a line, not of a surface.</summary>
    public bool IsDrawnWithLines => Kind is ChartKind.Line or ChartKind.Scatter;

    /// <summary>The name the texts know it by.</summary>
    public string Key => Kind + (Stacking == Stacking.None ? "" : Stacking.ToString()) + (Lines ? "Lines" : "");

    /// <summary>The form of a chart; null when it has marks of several kinds.</summary>
    public static ChartForm? Of(Chart chart) => chart.Groups is not [var g] ? null
        : new ChartForm(g.Kind, g.Kind is ChartKind.Pie or ChartKind.Ring or ChartKind.Scatter ? Stacking.None : g.Stacking, g.Kind == ChartKind.Scatter && g.HasLines && g.Series.Any(s => !s.Look.Line.Color.IsNone));
}
