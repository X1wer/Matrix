// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Common.Files;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Charts;

public enum ChartKind
{
    Column, Bar, Line, Area, Pie, Ring, Scatter, Bubble, Radar, Waterfall, Histogram,

    /// <summary>The highest, lowest and last price of every day, often the first one as well.</summary>
    Stock,

    /// <summary>Numbers over two rows of names, as hills seen from the side.</summary>
    Surface,

    /// <summary>The same seen from above, as on a map.</summary>
    Contour,

    /// <summary>Bars in the middle, one below the other: what is left step by step.</summary>
    Funnel,

    /// <summary>Areas beside each other, in groups.</summary>
    Treemap,

    /// <summary>The same as rings around each other.</summary>
    Sunburst,

    /// <summary>How the values are spread: half of them inside a box.</summary>
    Box,
}

/// <summary>Side by side, on top of each other, or as parts of the whole.</summary>
public enum Stacking { None, Stacked, Full }

/// <summary>What stands in the place of an empty cell.</summary>
public enum Missing { Gap, Zero, Span }

public enum MarkShape { None, Auto, Circle, Square, Diamond, Triangle, Cross, Plus, Star, Dash, Dot }

public enum Side { Left, Top, Right, Bottom }

public enum AxisKind { Category, Value, Date, Series }

public enum AxisLabels { Next, Low, High, None }

public enum TimeUnit { Days, Months, Years }

/// <summary>A colour as the file gives it; the default value means that the program chooses.</summary>
public readonly record struct ChartColor(Rgb? Value, double Alpha = 1, bool IsNone = false)
{
    public static readonly ChartColor None = new(null, 0, true);

    public bool IsAuto => Value is null && !IsNone;

    public ChartColor Or(ChartColor other) => IsAuto ? other : this;

    public static implicit operator ChartColor(Rgb c) => new(c);
}

/// <param name="Color">The colour.</param>
/// <param name="Width">In points; null when the file does not say.</param>
/// <param name="Dash">The name of the pattern in the file ("dash", "sysDot"…); empty for a whole line.</param>
public sealed record ChartLine(ChartColor Color, double? Width = null, string Dash = "")
{
    public static readonly ChartLine Auto = new(default(ChartColor));
}

public sealed record ChartLook(ChartColor Fill, ChartLine Line)
{
    public static readonly ChartLook Auto = new(default, ChartLine.Auto);
}

/// <summary>How a text looks; what is null comes from the text of the whole chart.</summary>
public sealed record ChartFont(double? Size = null, bool? Bold = null, bool? Italic = null, Rgb? Color = null, string? Name = null)
{
    public static readonly ChartFont Auto = new();

    public ChartFont Over(ChartFont outer) => new(Size ?? outer.Size, Bold ?? outer.Bold, Italic ?? outer.Italic, Color ?? outer.Color, Name ?? outer.Name);
}

/// <summary>Numbers and names written beside the marks.</summary>
/// <param name="Place">The file's word for the place ("outEnd", "ctr", "t"…); null for the usual one.</param>
/// <param name="Format">A number format of their own; null for that of the cells.</param>
/// <param name="Gone">Points without a label.</param>
public sealed record ChartLabels(bool Value, bool Category, bool Series, bool Percent, string? Place, string? Separator, string? Format, ChartFont Font, IReadOnlySet<int> Gone)
{
    /// <summary>How large a bubble is.</summary>
    public bool Size { get; init; }

    public bool IsEmpty => !Value && !Category && !Series && !Percent && !Size;
}

/// <summary>One point that looks different from the others of its series.</summary>
public sealed record ChartPoint(ChartLook Look, double? Explosion, ChartMark? Mark);

public sealed record ChartMark(MarkShape Shape, double Size, ChartLook Look);

/// <summary>One row of data: where it comes from and how it looks.</summary>
public sealed record ChartSeries(int Index, XElement Xml)
{
    /// <summary>The elements that say where the name, the categories (or x values) and the values are.</summary>
    public XElement? NameXml { get; init; }

    public XElement? CategoryXml { get; init; }

    public XElement? ValueXml { get; init; }

    /// <summary>Where the sizes of bubbles are.</summary>
    public XElement? SizeXml { get; init; }

    public ChartLook Look { get; init; } = ChartLook.Auto;

    public ChartMark? Mark { get; init; }

    public bool Smooth { get; init; }

    public double Explosion { get; init; }

    public ChartLabels? Labels { get; init; }

    public IReadOnlyDictionary<int, ChartPoint> Points { get; init; } = new Dictionary<int, ChartPoint>();

    public IReadOnlyList<ChartTrend> Trends { get; init; } = [];

    /// <summary>In a waterfall: the points that are sums, standing on the ground, not changes.</summary>
    public IReadOnlySet<int> Totals { get; init; } = new HashSet<int>();

    public IReadOnlyList<ChartErrors> Errors { get; init; } = [];

    /// <summary>What is shown of the values in a box chart.</summary>
    public ChartBox Box { get; init; } = ChartBox.Usual;
}

/// <summary>What a bar of a waterfall is; the numbers are those of the colours.</summary>
public enum ChartChange { Up, Down, Total }

/// <summary>How a histogram puts its values together.</summary>
/// <param name="Width">The size of a step; null when it is worked out.</param>
/// <param name="Count">How many steps; null when it is not said.</param>
/// <param name="Under">Everything up to this is one step.</param>
/// <param name="Over">Everything above this is one step.</param>
public sealed record ChartBins(double? Width = null, int? Count = null, double? Under = null, double? Over = null)
{
    /// <summary>Every step has its lower end with it, not its upper one.</summary>
    public bool FromBelow { get; init; }

    /// <summary>Not steps of numbers: the values of the same name are added up.</summary>
    public bool ByName { get; init; }

    /// <summary>The largest first (a Pareto chart).</summary>
    public bool Sorted { get; init; }
}

/// <summary>Series drawn in the same way on the same axes.</summary>
public sealed record ChartGroup(ChartKind Kind, IReadOnlyList<ChartSeries> Series)
{
    /// <summary>A pie or a ring.</summary>
    public bool IsRound => Kind is ChartKind.Pie or ChartKind.Ring;

    public Stacking Stacking { get; init; }

    /// <summary>The room between the categories, in percent of a bar.</summary>
    public double Gap { get; init; } = 150;

    /// <summary>How far the bars of a category cover each other, in percent; negative: a gap.</summary>
    public double Overlap { get; init; }

    /// <summary>Every point has a colour of its own when there is one series.</summary>
    public bool VaryColors { get; init; }

    public bool HasMarks { get; init; }

    public bool HasLines { get; init; } = true;

    /// <summary>Where the first slice begins, in degrees from the top.</summary>
    public double FirstAngle { get; init; }

    /// <summary>The hole of a ring, in percent of its size.</summary>
    public double Hole { get; init; } = 50;

    /// <summary>A radar chart whose series are surfaces.</summary>
    public bool IsFilled { get; init; }

    /// <summary>The size of the largest bubble, in percent of the usual one.</summary>
    public double BubbleScale { get; init; } = 100;

    /// <summary>The number is the width of the bubble, not its surface.</summary>
    public bool SizeIsWidth { get; init; }

    /// <summary>Bubbles of a size below zero are shown, too (empty inside).</summary>
    public bool ShowsNegative { get; init; }

    /// <summary>The bars of a waterfall are joined by lines.</summary>
    public bool IsJoined { get; init; }

    public ChartBins? Bins { get; init; }

    /// <summary>The line of a Pareto chart: the parts of the whole that the bars of the group before it make up together.</summary>
    public bool IsShare { get; init; }

    /// <summary>Lines from the highest to the lowest value of every place; null for none.</summary>
    public ChartLine? HighLow { get; init; }

    /// <summary>Bars from the first to the last series; null for none.</summary>
    public ChartUpDown? UpDown { get; init; }

    /// <summary>Lines from the marks down to the axis.</summary>
    public ChartLine? Drops { get; init; }

    /// <summary>Lines joining the ends of bars that stand on top of each other.</summary>
    public ChartLine? Joins { get; init; }

    /// <summary>A surface of lines only.</summary>
    public bool IsWire { get; init; }

    /// <summary>The looks of the steps of a surface that have one of their own, by their number from below.</summary>
    public IReadOnlyDictionary<int, ChartLook> Bands { get; init; } = new Dictionary<int, ChartLook>();

    /// <summary>How the names of the groups of a treemap are written.</summary>
    public ParentNames Parents { get; init; } = ParentNames.Over;

    /// <summary>A surface, from the side or from above.</summary>
    public bool IsSurface => Kind is ChartKind.Surface or ChartKind.Contour;

    /// <summary>Items in groups, each as large as its number.</summary>
    public bool IsTree => Kind is ChartKind.Treemap or ChartKind.Sunburst;

    /// <summary>A line through the values of a series can be drawn: they stand beside each other, not on top of each other.</summary>
    public bool CanHaveTrend => Stacking == Stacking.None && Kind is ChartKind.Column or ChartKind.Bar or ChartKind.Line or ChartKind.Area or ChartKind.Scatter or ChartKind.Bubble;

    /// <summary>Its values can have bars that show how far they may be off.</summary>
    public bool CanHaveErrors => Kind is ChartKind.Column or ChartKind.Bar or ChartKind.Line or ChartKind.Area or ChartKind.Scatter or ChartKind.Bubble;

    public IReadOnlyList<string> AxisIds { get; init; } = [];
}

public sealed record ChartTitle(XElement Xml, ChartFont Font);

public sealed record ChartAxis(string Id, AxisKind Kind)
{
    public string CrossId { get; init; } = "";

    public bool IsHidden { get; init; }

    public double? Min { get; init; }

    public double? Max { get; init; }

    public double? LogBase { get; init; }

    public bool Reversed { get; init; }

    public double? Step { get; init; }

    public string? Format { get; init; }

    /// <summary>The number format is that of the cells.</summary>
    public bool FormatLinked { get; init; } = true;

    /// <summary>Null when there are no lines.</summary>
    public ChartLine? Grid { get; init; }

    public ChartLine? MinorGrid { get; init; }

    public double? MinorStep { get; init; }

    public ChartTitle? Title { get; init; }

    /// <summary>Where it meets the other axis: "autoZero", "min" or "max".</summary>
    public string Crosses { get; init; } = "autoZero";

    public double? CrossesAt { get; init; }

    /// <summary>The marks stand between the ticks, as bars do, not on them.</summary>
    public bool Between { get; init; } = true;

    public AxisLabels Labels { get; init; }

    public int? LabelSkip { get; init; }

    public ChartLine Line { get; init; } = ChartLine.Auto;

    public ChartFont Font { get; init; } = ChartFont.Auto;

    /// <summary>The numbers are divided by this.</summary>
    public double Unit { get; init; } = 1;

    public TimeUnit? BaseUnit { get; init; }

    public TimeUnit? StepUnit { get; init; }
}

public sealed record ChartLegend(Side Side, ChartFont Font, IReadOnlySet<int> Gone);

/// <summary>A chart as its part of the file describes it; the numbers come from the cells (<see cref="ChartData"/>).</summary>
public sealed partial class Chart
{
    private readonly ChartColors _colors;

    private Chart(ChartColors colors) => _colors = colors;

    public IReadOnlyList<ChartGroup> Groups { get; private set; } = [];

    public IReadOnlyList<ChartAxis> Axes { get; private set; } = [];

    public ChartTitle? Title { get; private set; }

    /// <summary>A chart with one series is headed by its name, unless this has been switched off.</summary>
    public bool NoTitle { get; private set; }

    public ChartLegend? Legend { get; private set; }

    /// <summary>Hidden rows and columns are left out.</summary>
    public bool VisibleOnly { get; private set; } = true;

    public Missing Missing { get; private set; }

    public ChartLook Look { get; private set; } = ChartLook.Auto;

    public ChartLook PlotLook { get; private set; } = ChartLook.Auto;

    public ChartFont Font { get; private set; } = ChartFont.Auto;

    /// <summary>It has depth in the file; here it is drawn flat.</summary>
    public bool IsFlattened { get; private set; }

    /// <summary>It has something this program leaves out: a trend line, error bars or a table where they mean nothing.</summary>
    public bool HasMore { get; private set; }

    /// <summary>The table of the values below it; null for none.</summary>
    public ChartTable? Table { get; private set; }

    /// <summary>From where a surface is looked at.</summary>
    public ChartView3 View { get; private set; } = ChartView3.Usual;

    /// <summary>What the file has that is kept, but neither shown as it is nor changed here; the names the texts know them by.</summary>
    public IReadOnlyList<string> Kept { get; private set; } = [];

    /// <summary>It is described in the newer way (waterfalls and histograms).</summary>
    public bool IsNewer { get; private set; }

    /// <summary>It shows a pivot table, not cells of its own choice.</summary>
    public bool IsTied { get; private set; }

    /// <summary>The pivot table it shows; null when it shows none, or one that is not there.</summary>
    public Pivots.PivotTable? Pivot { get; private set; }

    /// <summary>For which parts of the pivot table there are buttons on the chart: the filters above it, the names of the points, the series.</summary>
    public (bool Filters, bool Points, bool Series) Buttons { get; private set; }

    /// <summary>The colour of a series or point the file gives none.</summary>
    public Rgb Automatic(int number) => _colors.Automatic(number);

    /// <summary>Every point has its own colour, so the points are what the legend lists.</summary>
    public bool Varies(ChartGroup g) => g.VaryColors && (g.IsRound || Groups.Count == 1 && g.Series.Count == 1 && g.Kind is ChartKind.Column or ChartKind.Bar or ChartKind.Bubble);

    /// <summary>What a point of a waterfall is.</summary>
    public static ChartChange ChangeAt(SeriesData s, int point) => s.Series.Totals.Contains(point) ? ChartChange.Total : point >= 0 && point < s.Values.Count && s.Values[point] < 0 ? ChartChange.Down : ChartChange.Up;

    /// <summary>The colour a series is drawn in, or one of its points; null when it is not a plain one.</summary>
    public Rgb? ColorOf(ChartGroup g, ChartSeries s, int? point = null)
    {
        ChartColor automatic = Automatic(point ?? s.Index);
        if (g.Kind == ChartKind.Stock && s.Look.Line.Color.IsNone)
        {
            // Of the four prices only the last one can have a mark; the others are the ends of lines and bars.
            return s.Mark is null or { Shape: MarkShape.None } ? null : s.Mark.Look.Fill.Or(s.Mark.Look.Line.Color).Value;
        }
        if (g.Kind is ChartKind.Line or ChartKind.Scatter or ChartKind.Stock || g is { Kind: ChartKind.Radar, IsFilled: false })
        {
            var line = s.Look.Line.Color;
            return (line.IsNone || !g.HasLines ? (s.Mark?.Look.Fill ?? default).Or(line.IsNone ? default : line) : line).Or(automatic).Value;
        }
        var own = point is { } p && s.Points.TryGetValue(p, out var known) ? known.Look.Fill : default;
        return own.Or(s.Look.Fill).Or(automatic).Value;
    }

    // ---- Reading ----

    /// <summary>The chart lying on a sheet; null when it is of a kind that cannot be drawn.</summary>
    public static Chart? Of(Sheet sheet, Drawing drawing) => drawing.ChartPart is { } part && sheet.Book.Package is { } package && Space(package, part) is { } space ? Read(ChartEdit.Current(space, sheet), sheet.Book) : null;

    /// <summary>The XML of a chart; null when it is damaged: that is no reason not to open or save the workbook.</summary>
    internal static XElement? Space(OoxmlPackage package, string part)
    {
        try
        {
            return package.Xml(part);
        }
        catch (FileOpenException)
        {
            return null;
        }
    }

    /// <summary>Null when the chart is of a kind that cannot be drawn.</summary>
    public static Chart? Read(XElement space, Workbook book)
    {
        var palette = book.Styles.Colors;
        if (space.Name.Namespace == Newer)
        {
            return ReadNewer(space, book);
        }
        if (Child(space, "chart") is not { } root || Child(root, "plotArea") is not { } plot)
        {
            return null;
        }
        var chart = new Chart(new ChartColors(palette, StyleOf(space)));
        if (ChartEdit.TieOf(space) is not null)
        {
            (chart.IsTied, chart.Pivot, chart.Buttons) = (true, ChartEdit.TableOf(space, book), ChartEdit.ButtonsOf(space));
        }
        var groups = new List<ChartGroup>();
        foreach (var e in plot.Elements().Where(e => e.Name.LocalName.EndsWith("Chart", StringComparison.Ordinal)))
        {
            if (chart.ReadGroup(e) is not { } g)
            {
                return null;
            }
            groups.Add(g);
        }
        if (groups.Count == 0 || !FitTogether(groups))
        {
            return null;
        }
        chart.Groups = groups;
        chart.Axes = [.. plot.Elements().Where(e => e.Name.LocalName is "catAx" or "valAx" or "dateAx" or "serAx").Select(chart.ReadAxis)];
        if (groups[0].Kind is not (ChartKind.Pie or ChartKind.Ring) && groups.Any(g => chart.AxesOf(g) is null))
        {
            return null;
        }
        chart.Table = Child(plot, "dTable") is { } table && CanHaveTable(groups) ? chart.ReadTable(table) : null;
        chart.View = Child(root, "view3D") is { } view ? ReadView(view) : ChartView3.Usual;
        chart.HasMore |= groups.Exists(g => !g.CanHaveTrend && g.Series.Any(s => s.Trends.Count > 0) || !g.CanHaveErrors && g.Series.Any(s => s.Errors.Count > 0));
        chart.Title = Child(root, "title") is { } title ? chart.ReadTitle(title) : null;
        chart.NoTitle = Flag(root, "autoTitleDeleted", false);
        chart.VisibleOnly = Flag(root, "plotVisOnly", true);
        chart.Missing = Word(root, "dispBlanksAs") switch { "gap" => Missing.Gap, "span" => Missing.Span, null => Missing.Gap, _ => Missing.Zero };
        chart.Look = chart._colors.LookOf(Child(space, "spPr"));
        chart.PlotLook = chart._colors.LookOf(Child(plot, "spPr"));
        chart.Font = chart.FontOf(Child(space, "txPr"));
        chart.Kept = KeptIn(space, chart);
        if (Child(root, "legend") is { } legend)
        {
            chart.Legend = new ChartLegend(
                Word(legend, "legendPos") switch { "l" => Side.Left, "t" => Side.Top, "b" => Side.Bottom, _ => Side.Right },
                chart.FontOf(Child(legend, "txPr")),
                legend.Elements().Where(e => e.Name.LocalName == "legendEntry" && Flag(e, "delete", false)).Select(e => Whole(e, "idx") ?? -1).ToHashSet());
        }
        return chart;
    }

    /// <summary>The number of the ready-made style, from 1 to 48.</summary>
    private static int StyleOf(XElement space)
    {
        // Newer programs wrap it together with a style of their own that is counted from 101.
        var style = Child(space, "style") ?? (Child(space, "AlternateContent") is { } both ? both.Descendants().FirstOrDefault(e => e.Name.LocalName == "style") : null);
        return int.TryParse((string?)style?.Attribute("val"), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n is > 0 and < 1000 ? n % 100 : 2;
    }

    /// <summary>Marks between the same sides can share a picture; slices, bubbles and radars cannot. Of the prices of a stock there is one group only.</summary>
    private static bool FitTogether(List<ChartGroup> groups) => groups.Count == 1
        || groups.All(g => g.Kind is ChartKind.Column or ChartKind.Bar or ChartKind.Line or ChartKind.Area or ChartKind.Scatter or ChartKind.Stock) && groups.Count(g => g.Kind == ChartKind.Stock) < 2 || groups.All(g => g.Kind == ChartKind.Bubble) || groups.All(g => g.Kind == ChartKind.Radar);

    /// <summary>The axis along which the categories (or x values) stand, and that of the values.</summary>
    public (ChartAxis Along, ChartAxis Value)? AxesOf(ChartGroup g)
    {
        var own = g.AxisIds.Distinct().Select(id => Axes.FirstOrDefault(a => a.Id == id)).OfType<ChartAxis>().ToList();
        if (own.Count < 2)
        {
            return null;
        }
        if (g.Kind is not (ChartKind.Scatter or ChartKind.Bubble) || g.Kind == ChartKind.Scatter && own.Exists(a => a.Kind is AxisKind.Category or AxisKind.Date))
        {
            // Points can stand over the names of columns as well: 1 is the first of them.
            return own.Find(a => a.Kind is AxisKind.Category or AxisKind.Date) is { } along && own.Find(a => a.Kind == AxisKind.Value) is { } value ? (along, value) : null;
        }
        // The one that lies down is named first; its place tells it for certain.
        return own[0].Kind == AxisKind.Value && own[1].Kind == AxisKind.Value ? _standing.Contains(own[0].Id) && !_standing.Contains(own[1].Id) ? (own[1], own[0]) : (own[0], own[1]) : null;
    }

    /// <summary>Axes at the left or right side.</summary>
    private readonly HashSet<string> _standing = [];

    private ChartGroup? ReadGroup(XElement e)
    {
        var name = e.Name.LocalName;
        ChartKind? kind = name switch
        {
            "barChart" or "bar3DChart" => Word(e, "barDir") == "bar" ? ChartKind.Bar : ChartKind.Column,
            "lineChart" or "line3DChart" => ChartKind.Line,
            "areaChart" or "area3DChart" => ChartKind.Area,
            "pieChart" or "pie3DChart" => ChartKind.Pie,
            "doughnutChart" => ChartKind.Ring,
            "scatterChart" => ChartKind.Scatter,
            "bubbleChart" => ChartKind.Bubble,
            "radarChart" => ChartKind.Radar,
            "stockChart" => ChartKind.Stock,
            "surface3DChart" => ChartKind.Surface,
            "surfaceChart" => ChartKind.Contour,
            _ => null,
        };
        if (kind is not { } k)
        {
            return null;
        }
        IsFlattened |= name.Contains("3D", StringComparison.Ordinal) && k != ChartKind.Surface;
        var common = Child(e, "dLbls") is { } labels ? ReadLabels(labels, null) : null;
        var round = k is ChartKind.Pie or ChartKind.Ring;
        return new ChartGroup(k, [.. e.Elements().Where(s => s.Name.LocalName == "ser").Take(500).Select((s, i) => ReadSeries(s, i, common)).OrderBy(s => s.Order).Select(s => s.Series)])
        {
            Stacking = round || k is ChartKind.Scatter or ChartKind.Bubble or ChartKind.Radar or ChartKind.Stock or ChartKind.Surface or ChartKind.Contour ? Stacking.None : Word(e, "grouping") switch { "stacked" => Stacking.Stacked, "percentStacked" => Stacking.Full, _ => Stacking.None },
            Gap = Math.Clamp(Number(e, "gapWidth") ?? 150, 0, 500),
            Overlap = Math.Clamp(Number(e, "overlap") ?? 0, -100, 100),
            VaryColors = Flag(e, "varyColors", round),
            HasMarks = k is ChartKind.Scatter or ChartKind.Stock || (k == ChartKind.Radar ? Word(e, "radarStyle") == "marker" : Flag(e, "marker", false)),
            HasLines = k != ChartKind.Bubble && (k != ChartKind.Scatter || Word(e, "scatterStyle") is not ("marker" or "none")),
            IsFilled = k == ChartKind.Radar && Word(e, "radarStyle") == "filled",
            BubbleScale = Math.Clamp(Number(e, "bubbleScale") ?? 100, 0, 300),
            SizeIsWidth = Word(e, "sizeRepresents") == "w",
            ShowsNegative = Flag(e, "showNegBubbles", false),
            FirstAngle = Math.Clamp(Number(e, "firstSliceAng") ?? 0, 0, 360),
            Hole = Math.Clamp(Number(e, "holeSize") ?? 50, 1, 90),
            HighLow = k is ChartKind.Line or ChartKind.Stock ? LineIn(e, "hiLowLines") : null,
            UpDown = k is ChartKind.Line or ChartKind.Stock && Child(e, "upDownBars") is { } bars ? ReadUpDown(bars) : null,
            Drops = k is ChartKind.Line or ChartKind.Stock or ChartKind.Area ? LineIn(e, "dropLines") : null,
            Joins = k is ChartKind.Column or ChartKind.Bar ? LineIn(e, "serLines") : null,
            IsWire = Flag(e, "wireframe", false),
            Bands = Child(e, "bandFmts") is { } steps ? BandsOf(steps) : new Dictionary<int, ChartLook>(),
            AxisIds = [.. e.Elements().Where(a => a.Name.LocalName == "axId").Select(a => (string?)a.Attribute("val") ?? "")],
        };
    }

    private (int Order, ChartSeries Series) ReadSeries(XElement s, int number, ChartLabels? common)
    {
        var points = new Dictionary<int, ChartPoint>();
        foreach (var p in s.Elements().Where(x => x.Name.LocalName == "dPt"))
        {
            if (Whole(p, "idx") is { } i)
            {
                points[i] = new ChartPoint(_colors.LookOf(Child(p, "spPr")), Number(p, "explosion"), ReadMark(p));
            }
        }
        return (Whole(s, "order") ?? number, new ChartSeries(Whole(s, "idx") ?? number, s)
        {
            NameXml = Child(s, "tx"),
            CategoryXml = Child(s, "cat") ?? Child(s, "xVal"),
            ValueXml = Child(s, "val") ?? Child(s, "yVal"),
            SizeXml = Child(s, "bubbleSize"),
            Look = _colors.LookOf(Child(s, "spPr")),
            Mark = ReadMark(s),
            Smooth = Flag(s, "smooth", false),
            Explosion = Number(s, "explosion") ?? 0,
            Labels = Child(s, "dLbls") is { } labels ? ReadLabels(labels, common) : common,
            Points = points,
            Trends = [.. s.Elements().Where(x => x.Name.LocalName == "trendline").Take(20).Select(ReadTrend)],
            Errors = [.. s.Elements().Where(x => x.Name.LocalName == "errBars").Take(2).Select(ReadErrors)],
        });
    }

    private ChartTrend ReadTrend(XElement e)
    {
        var label = Child(e, "trendlineLbl");
        var format = label is null ? null : Child(label, "numFmt");
        return new ChartTrend(Word(e, "trendlineType") switch { "exp" => TrendKind.Exponential, "log" => TrendKind.Logarithmic, "movingAvg" => TrendKind.Average, "poly" => TrendKind.Polynomial, "power" => TrendKind.Power, _ => TrendKind.Linear })
        {
            Name = Child(e, "name")?.Value.Trim() is { Length: > 0 } name ? name : null,
            Order = Math.Clamp(Whole(e, "order") ?? 2, 2, 6),
            Period = Math.Clamp(Whole(e, "period") ?? 2, 2, 255),
            Forward = Math.Clamp(Number(e, "forward") ?? 0, 0, 1e6),
            Backward = Math.Clamp(Number(e, "backward") ?? 0, 0, 1e6),
            Intercept = Number(e, "intercept"),
            ShowsEquation = Flag(e, "dispEq", false),
            ShowsFit = Flag(e, "dispRSqr", false),
            Line = _colors.LookOf(Child(e, "spPr")).Line,
            Font = label is null ? ChartFont.Auto : FontOf(Child(label, "txPr")),
            Format = format is not null && !Sheet.Flag(format, "sourceLinked", false) && (string?)format.Attribute("formatCode") is { Length: > 0 } code and not "General" ? code : null,
        };
    }

    private ChartMark? ReadMark(XElement e) => Child(e, "marker") is not { } m ? null : new ChartMark(
        Word(m, "symbol") switch
        {
            "none" => MarkShape.None, "circle" => MarkShape.Circle, "square" => MarkShape.Square, "diamond" => MarkShape.Diamond, "triangle" => MarkShape.Triangle,
            "x" => MarkShape.Cross, "plus" => MarkShape.Plus, "star" => MarkShape.Star, "dash" => MarkShape.Dash, "dot" => MarkShape.Dot, _ => MarkShape.Auto,
        },
        Math.Clamp(Number(m, "size") ?? 5, 2, 72), _colors.LookOf(Child(m, "spPr")));

    private ChartLabels? ReadLabels(XElement e, ChartLabels? common)
    {
        if (Flag(e, "delete", false))
        {
            return null;
        }
        // An element left out means what the whole group says.
        bool Shows(string name, bool? inherited) => Child(e, name) is not null ? Flag(e, name, true) : inherited ?? false;
        var gone = e.Elements().Where(x => x.Name.LocalName == "dLbl" && Flag(x, "delete", false)).Select(x => Whole(x, "idx") ?? -1).ToHashSet();
        var labels = new ChartLabels(Shows("showVal", common?.Value), Shows("showCatName", common?.Category), Shows("showSerName", common?.Series), Shows("showPercent", common?.Percent),
            Word(e, "dLblPos") ?? common?.Place, Child(e, "separator")?.Value ?? common?.Separator,
            Child(e, "numFmt") is { } f && !Sheet.Flag(f, "sourceLinked", false) ? (string?)f.Attribute("formatCode") : common?.Format,
            FontOf(Child(e, "txPr")).Over(common?.Font ?? ChartFont.Auto), gone) { Size = Shows("showBubbleSize", common?.Size) };
        return labels.IsEmpty ? null : labels;
    }

    private ChartAxis ReadAxis(XElement e)
    {
        var scaling = Child(e, "scaling");
        var format = Child(e, "numFmt");
        var units = Child(e, "dispUnits");
        var id = Word(e, "axId") ?? "";
        if (Word(e, "axPos") is "l" or "r")
        {
            _standing.Add(id);
        }
        static TimeUnit? Time(string? s) => s switch { "days" => TimeUnit.Days, "months" => TimeUnit.Months, "years" => TimeUnit.Years, _ => null };
        return new ChartAxis(id, e.Name.LocalName switch { "valAx" => AxisKind.Value, "dateAx" => AxisKind.Date, "serAx" => AxisKind.Series, _ => AxisKind.Category })
        {
            CrossId = Word(e, "crossAx") ?? "",
            IsHidden = Flag(e, "delete", false),
            Min = scaling is null ? null : Number(scaling, "min"),
            Max = scaling is null ? null : Number(scaling, "max"),
            LogBase = scaling is not null && Number(scaling, "logBase") is >= 2 and <= 1000 and var b ? b : null,
            Reversed = scaling is not null && Word(scaling, "orientation") == "maxMin",
            Step = Number(e, "majorUnit") is > 0 and var step ? step : null,
            MinorStep = Number(e, "minorUnit") is > 0 and var minor ? minor : null,
            Format = (string?)format?.Attribute("formatCode"),
            FormatLinked = format is null || Sheet.Flag(format, "sourceLinked", false),
            Grid = Child(e, "majorGridlines") is { } grid ? _colors.LookOf(Child(grid, "spPr")).Line : null,
            MinorGrid = Child(e, "minorGridlines") is { } fine ? _colors.LookOf(Child(fine, "spPr")).Line : null,
            Title = Child(e, "title") is { } title ? ReadTitle(title) : null,
            Crosses = Word(e, "crosses") ?? "autoZero",
            CrossesAt = Number(e, "crossesAt"),
            Between = Word(e, "crossBetween") != "midCat",
            Labels = Word(e, "tickLblPos") switch { "none" => AxisLabels.None, "low" => AxisLabels.Low, "high" => AxisLabels.High, _ => AxisLabels.Next },
            LabelSkip = Whole(e, "tickLblSkip") is > 0 and var skip ? skip : null,
            Line = _colors.LookOf(Child(e, "spPr")).Line,
            Font = FontOf(Child(e, "txPr")),
            Unit = units is null ? 1 : Number(units, "custUnit") is > 0 and var own ? own : Word(units, "builtInUnit") switch
            {
                "hundreds" => 1e2, "thousands" => 1e3, "tenThousands" => 1e4, "hundredThousands" => 1e5, "millions" => 1e6, "tenMillions" => 1e7, "hundredMillions" => 1e8, "billions" => 1e9, "trillions" => 1e12, _ => 1,
            },
            BaseUnit = Time(Word(e, "baseTimeUnit")),
            StepUnit = Time(Word(e, "majorTimeUnit")),
        };
    }

    private ChartTitle ReadTitle(XElement e)
    {
        // A text typed for the title carries its look with it, a text from a cell gets it from beside.
        var rich = Child(e, "tx") is { } tx ? Child(tx, "rich") : null;
        var run = rich?.Descendants().FirstOrDefault(x => x.Name.LocalName == "rPr");
        return new ChartTitle(e, _colors.FontOf(run).Over(FontOf(rich).Over(FontOf(Child(e, "txPr")))));
    }

    private ChartFont FontOf(XElement? body) => _colors.FontOf(body?.Descendants().FirstOrDefault(x => x.Name.LocalName == "defRPr"));

    // ---- The XML of charts: values stand in attributes called "val" ----

    internal static XElement? Child(XElement e, string name) => e.Elements().FirstOrDefault(x => x.Name.LocalName == name);

    internal static string? Word(XElement e, string name) => (string?)Child(e, name)?.Attribute("val");

    internal static double? Number(XElement e, string name) => double.TryParse(Word(e, name)?.TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : null;

    internal static int? Whole(XElement e, string name) => Number(e, name) is >= 0 and < int.MaxValue and var v ? (int)v : null;

    /// <summary>An element without a value means "yes".</summary>
    internal static bool Flag(XElement e, string name, bool missing) => Child(e, name) is not { } x ? missing : (string?)x.Attribute("val") is not { } v || v is "1" or "true";
}
