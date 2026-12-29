// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
namespace Matrix.Sheets.Charts;

/// <summary>What a chart looks like, as one chooses it: the kind of its marks and how they stand to each other.</summary>
/// <param name="Kind">The marks.</param>
/// <param name="Stacking">Beside or on top of each other.</param>
/// <param name="Lines">For points and radar charts: they are joined by lines; for columns and bars: the last series is a line over them; for a surface: it consists of lines.</param>
/// <param name="Points">For columns: the last series is a row of points over them.</param>
public sealed record ChartForm(ChartKind Kind, Stacking Stacking = Stacking.None, bool Lines = false, bool? Points = null)
{
    /// <summary>
    /// The ones to choose from, the everyday ones first. Areas come only on top of each other: side by side the ones behind would be covered.
    /// </summary>
    public static readonly IReadOnlyList<ChartForm> Offered =
    [
        new(ChartKind.Column), new(ChartKind.Column, Stacking.Stacked), new(ChartKind.Column, Stacking.Full),
        new(ChartKind.Bar), new(ChartKind.Bar, Stacking.Stacked), new(ChartKind.Bar, Stacking.Full),
        new(ChartKind.Line), new(ChartKind.Area, Stacking.Stacked), new(ChartKind.Pie),
        new(ChartKind.Ring), new(ChartKind.Scatter), new(ChartKind.Column, Lines: true),
        new(ChartKind.Scatter, Lines: true), new(ChartKind.Column, Points: true), new(ChartKind.Bar, Lines: true),
        new(ChartKind.Treemap), new(ChartKind.Sunburst), new(ChartKind.Funnel),
        new(ChartKind.Waterfall), new(ChartKind.Histogram), new(ChartKind.Box),
        new(ChartKind.Bubble), new(ChartKind.Radar, Lines: true), new(ChartKind.Stock),
        new(ChartKind.Surface), new(ChartKind.Contour),
    ];

    /// <summary>The first ones are shown at once, the others when one asks for more.</summary>
    public bool IsEveryday => Offered.Take(12).Contains(this);

    /// <summary>A pie or a ring: slices of a whole, without axes.</summary>
    public bool IsRound => Kind is ChartKind.Pie or ChartKind.Ring;

    /// <summary>Bars standing or lying.</summary>
    public bool IsBars => Kind is ChartKind.Column or ChartKind.Bar;

    /// <summary>The marks are lines or points; their colour is that of a line, not of a surface.</summary>
    public bool IsDrawnWithLines => Kind is ChartKind.Line or ChartKind.Scatter || this is { Kind: ChartKind.Radar, Lines: true };

    /// <summary>Every point stands by two numbers, along and up.</summary>
    public bool IsPoints => Kind is ChartKind.Scatter or ChartKind.Bubble;

    /// <summary>Columns or bars with a line or points over them.</summary>
    public bool IsMixed => IsBars && (Lines || Points == true);

    /// <summary>Kinds that came with Excel 2016; their files describe them in another way.</summary>
    public bool IsNewer => Kind is ChartKind.Waterfall or ChartKind.Histogram or ChartKind.Funnel or ChartKind.Box || IsTree;

    /// <summary>Items in groups, each as large as its number.</summary>
    public bool IsTree => Kind is ChartKind.Treemap or ChartKind.Sunburst;

    public bool IsSurface => Kind is ChartKind.Surface or ChartKind.Contour;

    /// <summary>It shows only one of the columns.</summary>
    public bool IsOfOne => Kind == ChartKind.Pie || IsNewer && Kind != ChartKind.Box;

    /// <summary>With fewer series it could not be drawn.</summary>
    public int Least => IsMixed || IsSurface ? 2 : Kind == ChartKind.Stock ? 3 : 1;

    /// <summary>The name the texts know it by.</summary>
    public string Key => Kind + (Stacking == Stacking.None ? "" : Stacking.ToString()) + (Lines ? "Lines" : "") + (Points == true ? "Points" : "");

    /// <summary>The form of a chart; null when it has marks of several kinds that are not among those offered.</summary>
    public static ChartForm? Of(Chart chart) => chart.Groups switch
    {
        [var g] => new ChartForm(g.Kind, g.Kind is ChartKind.Pie or ChartKind.Ring or ChartKind.Scatter ? Stacking.None : g.Stacking,
            g.Kind == ChartKind.Scatter && g.HasLines && g.Series.Any(s => !s.Look.Line.Color.IsNone) || g is { Kind: ChartKind.Radar, IsFilled: false } || g.IsSurface && g.IsWire),
        [{ Kind: ChartKind.Histogram }, { IsShare: true }] => new ChartForm(ChartKind.Histogram),
        [{ Kind: ChartKind.Column, Stacking: Stacking.None }, { Kind: ChartKind.Stock }] => new ChartForm(ChartKind.Stock),
        _ when Has(chart, ChartKind.Column, ChartKind.Line) => new ChartForm(ChartKind.Column, Lines: true),
        _ when Has(chart, ChartKind.Bar, ChartKind.Line) => new ChartForm(ChartKind.Bar, Lines: true),
        _ when Has(chart, ChartKind.Column, ChartKind.Scatter) => new ChartForm(ChartKind.Column, Points: true),
        _ => null,
    };

    /// <summary>It consists of marks of these two kinds, not on top of each other, and of both of them.</summary>
    private static bool Has(Chart chart, ChartKind one, ChartKind other) => chart.Groups.All(g => g.Stacking == Stacking.None && (g.Kind == one || g.Kind == other)) && chart.Groups.Any(g => g.Kind == one) && chart.Groups.Any(g => g.Kind == other);
}
