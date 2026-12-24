// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Sheets.Charts;

namespace Matrix.Sheets.Model;

public enum SparkKind { Line, Column, WinLoss }

/// <summary>How an end of the scale of small charts is found: from their own values, from those of the whole group, or as given.</summary>
public enum SparkEnd { Own, Group, Given }

/// <summary>Small charts in cells that look the same and may share a scale.</summary>
/// <param name="Kind">A line, columns, or only whether a value is above or below zero.</param>
public sealed record SparkGroup(SparkKind Kind)
{
    public Rgb Color { get; init; }

    /// <summary>Colours of single points; null when they are not to stand out.</summary>
    public Rgb? Negative { get; init; }

    public Rgb? First { get; init; }

    public Rgb? Last { get; init; }

    public Rgb? High { get; init; }

    public Rgb? Low { get; init; }

    /// <summary>The colour of the dots on a line; null for a line without dots.</summary>
    public Rgb? Markers { get; init; }

    /// <summary>The colour of the line at zero; null when it is not shown.</summary>
    public Rgb? Axis { get; init; }

    /// <summary>In points.</summary>
    public double Weight { get; init; } = 0.75;

    public Missing Missing { get; init; } = Missing.Zero;

    /// <summary>Hidden rows and columns are drawn, too.</summary>
    public bool WithHidden { get; init; }

    public bool RightToLeft { get; init; }

    public SparkEnd Min { get; init; }

    public SparkEnd Max { get; init; }

    public double GivenMin { get; init; }

    public double GivenMax { get; init; }

    /// <summary>Where the dates are that tell how far the points stand from each other; empty when they are all alike.</summary>
    public string Dates { get; init; } = "";
}

/// <summary>A small chart in a cell.</summary>
/// <param name="Group">Its look.</param>
/// <param name="Source">The address of its values.</param>
/// <param name="At">The cell.</param>
public sealed record Spark(SparkGroup Group, string Source, CellPos At);

/// <summary>What a small chart is drawn from.</summary>
public sealed record SparkValues(IReadOnlyList<double?> Values, IReadOnlyList<double?> Dates, double Min, double Max);

/// <summary>The small charts in the cells of a sheet. They are only shown; the file keeps them as they are.</summary>
public sealed class SheetSparks
{
    /// <summary>More points than this no cell can show.</summary>
    private const int MaxPoints = 5000;

    private readonly Sheet _sheet;
    private readonly Dictionary<CellPos, Spark> _all = [];
    private readonly Dictionary<Spark, SparkValues?> _values = [];
    private readonly Dictionary<SparkGroup, (double Min, double Max)> _ranges = new(ReferenceEqualityComparer.Instance);
    private int _version = -1;

    internal SheetSparks(Sheet sheet)
    {
        _sheet = sheet;
        Xml = sheet.Xml;
        var palette = sheet.Book.Styles.Colors;
        foreach (var g in sheet.Element("extLst")?.Descendants().Where(e => e.Name.LocalName == "sparklineGroup") ?? [])
        {
            Rgb? Point(string flag, string color) => Sheet.Flag(g, flag, false) ? Color(color) : null;
            Rgb Color(string name) => palette.Read(g.Elements().FirstOrDefault(e => e.Name.LocalName == name)) ?? palette.Read(g.Elements().FirstOrDefault(e => e.Name.LocalName == "colorSeries")) ?? palette.Theme(4);
            double Number(string name, double missing) => double.TryParse((string?)g.Attribute(name), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : missing;
            SparkEnd End(string name, string given) => (string?)g.Attribute(name) switch { "group" => SparkEnd.Group, "custom" when g.Attribute(given) is not null => SparkEnd.Given, _ => SparkEnd.Own };
            var group = new SparkGroup((string?)g.Attribute("type") switch { "column" => SparkKind.Column, "stacked" => SparkKind.WinLoss, _ => SparkKind.Line })
            {
                Color = Color("colorSeries"),
                Negative = Point("negative", "colorNegative"),
                First = Point("first", "colorFirst"),
                Last = Point("last", "colorLast"),
                High = Point("high", "colorHigh"),
                Low = Point("low", "colorLow"),
                Markers = Point("markers", "colorMarkers"),
                Axis = Sheet.Flag(g, "displayXAxis", false) ? palette.Read(g.Elements().FirstOrDefault(e => e.Name.LocalName == "colorAxis")) ?? Rgb.Black : null,
                Weight = Math.Clamp(Number("lineWeight", 0.75), 0.25, 12),
                Missing = (string?)g.Attribute("displayEmptyCellsAs") switch { "gap" => Missing.Gap, "span" => Missing.Span, _ => Missing.Zero },
                WithHidden = Sheet.Flag(g, "displayHidden", false),
                RightToLeft = Sheet.Flag(g, "rightToLeft", false),
                Min = End("minAxisType", "manualMin"),
                Max = End("maxAxisType", "manualMax"),
                GivenMin = Number("manualMin", 0),
                GivenMax = Number("manualMax", 0),
                Dates = Sheet.Flag(g, "dateAxis", false) ? g.Elements().FirstOrDefault(e => e.Name.LocalName == "f")?.Value ?? "" : "",
            };
            foreach (var s in g.Descendants().Where(e => e.Name.LocalName == "sparkline"))
            {
                // In merged cells the whole area is named; the first cell is where it stands.
                if (s.Elements().FirstOrDefault(e => e.Name.LocalName == "f")?.Value is { Length: > 0 } source && A1.Ranges(s.Elements().FirstOrDefault(e => e.Name.LocalName == "sqref")?.Value ?? "") is [var at, ..])
                {
                    _all[at.TopLeft] = new Spark(group, source, at.TopLeft);
                }
            }
        }
    }

    /// <summary>What they were read from; when the sheet has another one, they are read again.</summary>
    internal XElement Xml { get; }

    public bool IsEmpty => _all.Count == 0;

    public IReadOnlyCollection<Spark> All => _all.Values;

    public Spark? At(int row, int col) => _all.GetValueOrDefault(new CellPos(row, col));

    /// <summary>The values of a small chart as they are now, and the ends of its scale; null when there is nothing to draw.</summary>
    public SparkValues? ValuesOf(Spark spark)
    {
        if (_version != _sheet.Book.Calculator.Version)
        {
            _version = _sheet.Book.Calculator.Version;
            _values.Clear();
            _ranges.Clear();
        }
        if (_values.TryGetValue(spark, out var known))
        {
            return known;
        }
        var g = spark.Group;
        var values = Read(spark.Source, g);
        SparkValues? found = null;
        if (values.Exists(v => v is not null))
        {
            var (min, max) = Ends(values);
            if (SparkEnd.Group is var shared && (g.Min == shared || g.Max == shared))
            {
                if (!_ranges.TryGetValue(g, out var range))
                {
                    var all = _all.Values.Where(s => ReferenceEquals(s.Group, g)).SelectMany(s => Read(s.Source, g)).Where(v => v is not null).ToList();
                    _ranges[g] = range = Ends(all);
                }
                (min, max) = (g.Min == shared ? range.Min : min, g.Max == shared ? range.Max : max);
            }
            min = g.Min == SparkEnd.Given ? g.GivenMin : min;
            max = g.Max == SparkEnd.Given ? g.GivenMax : max;
            found = new SparkValues(values, g.Dates.Length > 0 ? Read(g.Dates, g) : [], min, max);
        }
        return _values[spark] = found;
    }

    private static (double Min, double Max) Ends(List<double?> values) => (values.Min() ?? 0, values.Max() ?? 0);

    private List<double?> Read(string source, SparkGroup g) =>
        ChartData.FromCells(source, _sheet, !g.WithHidden) is { } items ? [.. items.Values.Take(MaxPoints).Select(v => v.Kind switch { ValueKind.Number or ValueKind.Bool => v.Number, ValueKind.Text => 0, ValueKind.Empty when g.Missing == Missing.Zero => 0, _ => (double?)null })] : [];
}
