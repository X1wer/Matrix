// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Charts;

/// <summary>
/// The kinds that came with Excel 2016 are described in a language of their own ("chartex"). They are read here into the same
/// model as the others; only maps are not drawn.
/// </summary>
public sealed partial class Chart
{
    /// <summary>The names of the elements in the newer description.</summary>
    internal static readonly XNamespace Newer = "http://schemas.microsoft.com/office/drawing/2014/chartex";

    private static readonly XNamespace Older = "http://schemas.openxmlformats.org/drawingml/2006/chart";

    private static Chart? ReadNewer(XElement space, Workbook book)
    {
        if (Child(space, "chart") is not { } root || Child(root, "plotArea") is not { } plot)
        {
            return null;
        }
        var chart = new Chart(new ChartColors(book.Styles.Colors)) { IsNewer = true };
        var data = Child(space, "chartData")?.Elements().Where(e => e.Name.LocalName == "data").GroupBy(e => (string?)e.Attribute("id") ?? "").ToDictionary(g => g.Key, g => g.First()) ?? [];
        var axes = plot.Elements().Where(e => e.Name.LocalName == "axis").ToList();
        var names = axes.Find(e => Child(e, "catScaling") is not null);
        var numbers = axes.Where(e => Child(e, "valScaling") is not null).ToList();
        static string Id(XElement axis) => (string?)axis.Attribute("id") ?? "";
        var gap = names is not null && double.TryParse((string?)Child(names, "catScaling")!.Attribute("gapWidth"), NumberStyles.Float, CultureInfo.InvariantCulture, out var g) && double.IsFinite(g) ? Math.Clamp(g * 100, 0, 500) : (double?)null;
        var groups = new List<ChartGroup>();
        var boxes = new List<ChartSeries>();
        // The number of a series counts those that are switched off, too.
        var all = plot.Descendants().Where(e => e.Name.LocalName == "series").Take(500).ToList();
        foreach (var (s, i) in all.Select((s, i) => (s, i)))
        {
            if (Sheet.Flag(s, "hidden", false))
            {
                continue;
            }
            var layout = Child(s, "layoutPr");
            var kind = (string?)s.Attribute("layoutId");
            if (kind is "waterfall" or "clusteredColumn" or "paretoLine" or "boxWhisker" && (names is null || numbers.Count == 0))
            {
                return null;
            }
            var axis = numbers.Find(a => Id(a) == Word(s, "axisId")) ?? numbers.FirstOrDefault();
            var ids = names is null || axis is null ? [] : (string[])[Id(names), Id(axis)];
            var about = Child(s, "dataId") is { } link ? data.GetValueOrDefault((string?)link.Attribute("val") ?? "") : null;
            switch (kind)
            {
                case "waterfall":
                    groups.Add(new ChartGroup(ChartKind.Waterfall, [chart.NewerSeries(s, i, about, book)])
                    {
                        Gap = gap ?? 50,
                        IsJoined = layout is null || Child(layout, "visibility") is not { } seen || Sheet.Flag(seen, "connectorLines", true),
                        AxisIds = ids,
                    });
                    break;
                case "clusteredColumn":
                    var sorted = all.Exists(x => (string?)x.Attribute("layoutId") == "paretoLine" && (string?)x.Attribute("ownerIdx") == i.ToString(CultureInfo.InvariantCulture));
                    if (BinsOf(layout) is not { } bins)
                    {
                        return null;
                    }
                    groups.Add(new ChartGroup(ChartKind.Histogram, [chart.NewerSeries(s, i, about, book)]) { Gap = gap ?? 0, Bins = bins with { Sorted = sorted }, AxisIds = ids });
                    break;
                case "paretoLine" when groups is [.., { Kind: ChartKind.Histogram }]:
                    groups.Add(new ChartGroup(ChartKind.Line, [chart.NewerSeries(s, i, null, book)]) { IsShare = true, AxisIds = ids });
                    break;
                case "boxWhisker":
                    boxes.Add(chart.NewerSeries(s, i, about, book));
                    if (boxes.Count == 1)
                    {
                        groups.Add(new ChartGroup(ChartKind.Box, boxes) { Gap = gap ?? 100, AxisIds = ids });
                    }
                    break;
                case "funnel":
                    groups.Add(new ChartGroup(ChartKind.Funnel, [chart.NewerSeries(s, i, about, book)]) { Gap = gap ?? 6 });
                    break;
                case "treemap" or "sunburst":
                    groups.Add(new ChartGroup(kind == "treemap" ? ChartKind.Treemap : ChartKind.Sunburst, [chart.NewerSeries(s, i, about, book)])
                    {
                        Parents = layout is not null && Child(layout, "parentLabelLayout") is { } where ? (string?)where.Attribute("val") switch { "none" => ParentNames.None, "banner" => ParentNames.Strip, _ => ParentNames.Over } : ParentNames.None,
                    });
                    break;
                default:
                    return null;
            }
        }
        // Several of them would lie over each other; Excel shows the first one, too, and switches off the others.
        if (groups.Count == 0 || groups.Count(x => x.Kind != ChartKind.Line) > 1)
        {
            return null;
        }
        chart.Groups = groups;
        chart.Axes = names is null ? [] : numbers.Count == 0 ? [chart.NewerAxis(names, AxisKind.Category, "", false)] : [chart.NewerAxis(names, AxisKind.Category, Id(numbers[0]), false), .. numbers.Select((a, i) => chart.NewerAxis(a, AxisKind.Value, Id(names), i > 0))];
        if (groups.Exists(x => x.Kind is not ChartKind.Funnel && !x.IsTree && chart.AxesOf(x) is null))
        {
            // Two axes with the same number.
            return null;
        }
        chart.Title = Child(root, "title") is { } title ? chart.ReadTitle(title) : null;
        chart.NoTitle = chart.Title is null;
        chart.Look = chart._colors.LookOf(Child(space, "spPr"));
        chart.PlotLook = Child(plot, "plotAreaRegion") is { } region && Child(region, "plotSurface") is { } surface ? chart._colors.LookOf(Child(surface, "spPr")) : ChartLook.Auto;
        chart.Font = chart.FontOf(Child(space, "txPr"));
        chart.Kept = KeptIn(space, chart);
        if (Child(root, "legend") is { } legend)
        {
            chart.Legend = new ChartLegend((string?)legend.Attribute("pos") switch { "l" => Side.Left, "t" => Side.Top, "b" => Side.Bottom, _ => Side.Right }, chart.FontOf(Child(legend, "txPr")), new HashSet<int>());
        }
        return chart;
    }

    private static ChartBins? BinsOf(XElement? layout)
    {
        if (layout is null)
        {
            return null;
        }
        if (Child(layout, "aggregation") is not null)
        {
            return new ChartBins { ByName = true };
        }
        if (Child(layout, "binning") is not { } b)
        {
            return null;
        }
        double? End(string name) => double.TryParse((string?)b.Attribute(name), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : null;
        return new ChartBins(Number(b, "binSize") is > 0 and var size ? size : null, Whole(b, "binCount") is > 0 and var count ? count : null, End("underflow"), End("overflow")) { FromBelow = (string?)b.Attribute("intervalClosed") == "l" };
    }

    /// <summary>The series with its addresses in the words of the older description, so everything else need not know of the newer one.</summary>
    private ChartSeries NewerSeries(XElement s, int number, XElement? data, Workbook book)
    {
        XElement? Cells(string dimension, string type, string holder)
        {
            var e = data?.Elements().FirstOrDefault(x => x.Name.LocalName == dimension && (string?)x.Attribute("type") == type);
            if (e?.Elements().Where(x => x.Name.LocalName == "lvl").ToList() is { Count: > 1 } levels && dimension == "strDim")
            {
                // Names in groups, as they are remembered: the innermost level first.
                return new XElement(Older + holder, new XElement(Older + "multiLvlStrRef", new XElement(Older + "f", Formula(Child(e, "f")?.Value, book)), new XElement(Older + "multiLvlStrCache",
                    new XElement(Older + "ptCount", new XAttribute("val", (string?)levels[0].Attribute("ptCount") ?? "0")), levels.Select(l => new XElement(Older + "lvl", Points(l))))));
            }
            return e is null ? null : Source(holder, dimension == "numDim", (Child(e, "f")?.Value, Child(e, "lvl")), book);
        }
        var points = new Dictionary<int, ChartPoint>();
        foreach (var p in s.Elements().Where(x => x.Name.LocalName == "dataPt"))
        {
            if (int.TryParse((string?)p.Attribute("idx"), NumberStyles.None, CultureInfo.InvariantCulture, out var i))
            {
                points[i] = new ChartPoint(_colors.LookOf(Child(p, "spPr")), null, null);
            }
        }
        var named = Child(s, "tx") is { } tx ? Child(tx, "txData") : null;
        var layout = Child(s, "layoutPr");
        var seen = layout is null ? null : Child(layout, "visibility");
        return new ChartSeries(number, s)
        {
            NameXml = named is null ? null : Child(named, "f") is { } f ? Source("tx", false, (f.Value, null), book, Child(named, "v")?.Value) : Child(named, "v") is { } v ? new XElement(Older + "tx", new XElement(Older + "v", v.Value)) : null,
            CategoryXml = Cells("strDim", "cat", "cat") ?? Cells("numDim", "cat", "cat"),
            ValueXml = Cells("numDim", "val", "val") ?? Cells("numDim", "size", "val"),
            Look = _colors.LookOf(Child(s, "spPr")),
            Points = points,
            Labels = Child(s, "dataLabels") is { } labels ? NewerLabels(labels) : null,
            Totals = layout is not null && Child(layout, "subtotals") is { } sums ? sums.Elements().Select(e => int.TryParse((string?)e.Attribute("val"), NumberStyles.None, CultureInfo.InvariantCulture, out var i) ? i : -1).Where(i => i >= 0).ToHashSet() : [],
            Box = layout is null ? ChartBox.Usual : new ChartBox(Child(layout, "statistics") is { } how && (string?)how.Attribute("quartileMethod") == "inclusive",
                Sheet.Flag(seen, "meanLine", false), Sheet.Flag(seen, "meanMarker", seen is null), Sheet.Flag(seen, "nonoutliers", false), Sheet.Flag(seen, "outliers", seen is null)),
        };
    }

    /// <summary>
    /// Excel writes no addresses into these charts but hidden names ("_xlchart.v1.3"), one for every place; what the name
    /// stands for is what matters.
    /// </summary>
    internal static string Formula(string? written, Workbook book)
    {
        var formula = written?.Trim() ?? "";
        // Several areas have brackets around them in a formula.
        return formula.StartsWith("_xlchart", StringComparison.OrdinalIgnoreCase) && book.FindName(formula, null) is { } name ? name.Tree is Formulas.BinaryNode ? $"({name.Text})" : name.Text : formula;
    }

    private static IEnumerable<XElement> Points(XElement level) => level.Elements().Where(e => e.Name.LocalName == "pt").Select(p => new XElement(Older + "pt", new XAttribute("idx", (string?)p.Attribute("idx") ?? "-1"), new XElement(Older + "v", p.Value)));

    private static XElement Source(string holder, bool numbers, (string? Formula, XElement? Known) at, Workbook book, string? text = null)
    {
        var formula = Formula(at.Formula, book);
        var cache = new XElement(Older + (numbers ? "numCache" : "strCache"));
        if (numbers && (string?)at.Known?.Attribute("formatCode") is { Length: > 0 } format)
        {
            cache.Add(new XElement(Older + "formatCode", format));
        }
        cache.Add(new XElement(Older + "ptCount", new XAttribute("val", text is not null ? "1" : (string?)at.Known?.Attribute("ptCount") ?? "0")));
        if (text is not null)
        {
            cache.Add(new XElement(Older + "pt", new XAttribute("idx", 0), new XElement(Older + "v", text)));
        }
        else if (at.Known is { } known)
        {
            cache.Add(Points(known));
        }
        return new XElement(Older + holder, new XElement(Older + (numbers ? "numRef" : "strRef"), new XElement(Older + "f", formula), cache));
    }

    private ChartLabels? NewerLabels(XElement e)
    {
        var seen = Child(e, "visibility");
        bool Shows(string name, bool missing) => seen is null ? missing : Sheet.Flag(seen, name, missing);
        var format = Child(e, "numFmt");
        var gone = e.Elements().Where(x => x.Name.LocalName == "dataLabelHidden").Select(x => int.TryParse((string?)x.Attribute("idx"), NumberStyles.None, CultureInfo.InvariantCulture, out var i) ? i : -1).ToHashSet();
        var labels = new ChartLabels(Shows("value", true), Shows("categoryName", false), Shows("seriesName", false), false, (string?)e.Attribute("pos"), Child(e, "separator")?.Value,
            format is not null && !Sheet.Flag(format, "sourceLinked", false) ? (string?)format.Attribute("formatCode") : null, FontOf(Child(e, "txPr")), gone);
        return labels.IsEmpty ? null : labels;
    }

    private ChartAxis NewerAxis(XElement e, AxisKind kind, string cross, bool isSecond)
    {
        var scaling = Child(e, kind == AxisKind.Value ? "valScaling" : "catScaling")!;
        double? Limit(string name) => double.TryParse((string?)scaling.Attribute(name), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : null;
        var format = Child(e, "numFmt");
        var percent = Child(e, "units") is { } units && (string?)units.Attribute("unit") == "percentage";
        ChartLine? Lines(string name) => Child(e, name) is { } g ? _colors.LookOf(Child(g, "spPr")).Line : null;
        return new ChartAxis((string?)e.Attribute("id") ?? "", kind)
        {
            CrossId = cross,
            IsHidden = Sheet.Flag(e, "hidden", false),
            Min = Limit("min"),
            Max = Limit("max"),
            Step = Limit("majorUnit") is > 0 and var step ? step : null,
            MinorStep = Limit("minorUnit") is > 0 and var minor ? minor : null,
            Format = percent ? "0%" : (string?)format?.Attribute("formatCode"),
            FormatLinked = !percent && (format is null || Sheet.Flag(format, "sourceLinked", false)),
            Grid = Lines("majorGridlines"),
            MinorGrid = Lines("minorGridlines"),
            Title = Child(e, "title") is { } title ? ReadTitle(title) : null,
            Crosses = isSecond ? "max" : "autoZero",
            // The names stay below the bars, wherever zero is.
            Labels = Child(e, "tickLabels") is null ? AxisLabels.None : kind == AxisKind.Category ? AxisLabels.Low : AxisLabels.Next,
            Line = _colors.LookOf(Child(e, "spPr")).Line,
            Font = FontOf(Child(e, "txPr")),
        };
    }
}
