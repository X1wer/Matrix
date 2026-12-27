// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
namespace Matrix.Sheets.Charts;

/// <summary>What a chart looks like, as one chooses it: the kind of its marks and how they stand to each other.</summary>
/// <param name="Kind">The marks.</param>
/// <param name="Stacking">Beside or on top of each other.</param>
/// <param name="Lines">For points and radar charts: they are joined by lines; for columns: the last series is a line over them.</param>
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
        new(ChartKind.Column, Lines: true), new(ChartKind.Bubble), new(ChartKind.Radar, Lines: true),
        new(ChartKind.Waterfall), new(ChartKind.Histogram),
    ];

    /// <summary>A pie or a ring: slices of a whole, without axes.</summary>
    public bool IsRound => Kind is ChartKind.Pie or ChartKind.Ring;

    /// <summary>Bars standing or lying.</summary>
    public bool IsBars => Kind is ChartKind.Column or ChartKind.Bar;

    /// <summary>The marks are lines or points; their colour is that of a line, not of a surface.</summary>
    public bool IsDrawnWithLines => Kind is ChartKind.Line or ChartKind.Scatter || this is { Kind: ChartKind.Radar, Lines: true };

    /// <summary>Every point stands by two numbers, along and up.</summary>
    public bool IsPoints => Kind is ChartKind.Scatter or ChartKind.Bubble;

    /// <summary>Columns with a line over them.</summary>
    public bool IsMixed => this is { Kind: ChartKind.Column, Lines: true };

    /// <summary>Kinds that came with Excel 2016; their files describe them in another way.</summary>
    public bool IsNewer => Kind is ChartKind.Waterfall or ChartKind.Histogram;

    /// <summary>It shows only one of the columns.</summary>
    public bool IsOfOne => Kind == ChartKind.Pie || IsNewer;

    /// <summary>The name the texts know it by.</summary>
    public string Key => Kind + (Stacking == Stacking.None ? "" : Stacking.ToString()) + (Lines ? "Lines" : "");

    /// <summary>The form of a chart; null when it has marks of several kinds that are not among those offered.</summary>
    public static ChartForm? Of(Chart chart) => chart.Groups switch
    {
        [var g] => new ChartForm(g.Kind, g.Kind is ChartKind.Pie or ChartKind.Ring or ChartKind.Scatter ? Stacking.None : g.Stacking,
            g.Kind == ChartKind.Scatter && g.HasLines && g.Series.Any(s => !s.Look.Line.Color.IsNone) || g is { Kind: ChartKind.Radar, IsFilled: false }),
        [{ Kind: ChartKind.Histogram }, { IsShare: true }] => new ChartForm(ChartKind.Histogram),
        _ when chart.Groups.All(g => g is { Kind: ChartKind.Column, Stacking: Stacking.None } or { Kind: ChartKind.Line, Stacking: Stacking.None }) && chart.Groups.Any(g => g.Kind == ChartKind.Column) && chart.Groups.Any(g => g.Kind == ChartKind.Line) => new ChartForm(ChartKind.Column, Lines: true),
        _ => null,
    };
}
