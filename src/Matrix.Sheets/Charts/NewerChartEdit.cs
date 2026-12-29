// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Charts;

/// <summary>Makes and changes waterfalls, histograms, funnels, treemaps, sunbursts and box charts, whose files describe them in the newer way (see <see cref="Chart"/>).</summary>
/// <param name="space">The root of the chart's part; it is changed in place.</param>
/// <param name="home">The sheet the chart is on.</param>
internal sealed class NewerChartEdit(XElement space, Sheet home) : IChartEdit
{
    private static readonly XNamespace X = Chart.Newer;
    private static readonly XNamespace A = ChartEdit.A;

    private static readonly string[] SpaceOrder = ["chartData", "chart", "spPr", "txPr", "clrMapOvr", "fmtOvrs", "printSettings", "extLst"];
    private static readonly string[] RootOrder = ["title", "plotArea", "legend", "extLst"];
    private static readonly string[] AxisOrder = ["catScaling", "valScaling", "title", "units", "majorGridlines", "minorGridlines", "majorTickMarks", "minorTickMarks", "tickLabels", "numFmt", "spPr", "txPr", "extLst"];
    private static readonly string[] SeriesOrder = ["tx", "spPr", "valueColors", "valueColorPositions", "dataPt", "dataLabels", "dataId", "layoutPr", "axisId", "extLst"];
    private static readonly string[] LayoutOrder = ["parentLabelLayout", "regionLabelLayout", "visibility", "aggregation", "binning", "geography", "statistics", "subtotals", "extLst"];
    private static readonly string[] LabelsOrder = ["numFmt", "spPr", "txPr", "visibility", "separator", "dataLabel", "dataLabelHidden", "extLst"];
    private static readonly string[] LookOrder = ["xfrm", "custGeom", "prstGeom", "noFill", "solidFill", "gradFill", "blipFill", "pattFill", "grpFill", "ln", "effectLst", "effectDag", "scene3d", "sp3d", "extLst"];

    public XElement Space => space;

    // ---- What has to lie beside it ----

    /// <summary>
    /// Two more parts, of looks and of colours, that no standard asks for: without them Excel takes the whole file for damaged (tried on
    /// 2026-12-26). What the chart itself does not say is taken from there: a style that says nothing of the marks leaves them without
    /// any colour (seen on 2026-12-28).
    /// </summary>
    internal static readonly IReadOnlyList<(string Pattern, string Type, string Rel, Func<XElement, XElement> Make)> Beside =
    [
        ("xl/charts/style{0}.xml", "application/vnd.ms-office.chartstyle+xml", "http://schemas.microsoft.com/office/2011/relationships/chartStyle", Style),
        ("xl/charts/colors{0}.xml", "application/vnd.ms-office.chartcolorstyle+xml", "http://schemas.microsoft.com/office/2011/relationships/chartColorStyle", _ => Colors()),
    ];

    private static readonly XNamespace S = "http://schemas.microsoft.com/office/drawing/2012/chartStyle";

    private static XElement Style(XElement space)
    {
        // Names and numbers stand on the marks here, not beside them.
        var layout = space.Descendants().Select(e => (string?)e.Attribute("layoutId")).FirstOrDefault(l => l is not null);
        var isTree = layout is "treemap" or "sunburst";
        string[] all =
        [
            "axisTitle", "categoryAxis", "chartArea", "dataLabel", "dataLabelCallout", "dataPoint", "dataPoint3D", "dataPointLine", "dataPointMarker", "dataPointWireframe", "dataTable", "downBar", "dropLine", "errorBar", "floor", "gridlineMajor",
            "gridlineMinor", "hiLoLine", "leaderLine", "legend", "plotArea", "plotArea3D", "seriesAxis", "seriesLine", "title", "trendline", "trendlineLabel", "upBar", "valueAxis", "wall",
        ];
        static XElement None(string name, bool isOwn) => new(S + name, new XAttribute("idx", 0), isOwn ? new XElement(S + "styleClr", new XAttribute("val", "auto")) : null);
        static XElement Scheme(string color) => new(A + "schemeClr", new XAttribute("val", color));
        static XElement Solid(string color) => new(A + "solidFill", Scheme(color));
        return new XElement(S + "chartStyle", new XAttribute(XNamespace.Xmlns + "cs", S), new XAttribute(XNamespace.Xmlns + "a", A), new XAttribute("id", 395),
            all.Select(name =>
            {
                bool isArea = name is "dataPoint" or "dataPoint3D" or "dataPointMarker", isLine = name is "dataPointLine" or "dataPointWireframe" or "seriesLine";
                return new XElement(S + name, None("lnRef", isLine), None("fillRef", isArea), None("effectRef", false),
                    new XElement(S + "fontRef", new XAttribute("idx", "minor"), Scheme(name == "dataLabel" && (isTree || layout == "funnel") ? "lt1" : "tx1")),
                    isArea ? new XElement(S + "spPr", Solid("phClr"), isTree ? new XElement(A + "ln", new XAttribute("w", 19_050), Solid("lt1")) : null)
                        : isLine ? new XElement(S + "spPr", new XElement(A + "ln", new XAttribute("w", 19_050), Solid(name == "seriesLine" ? "tx1" : "phClr"))) : null);
            }));
    }

    private static XElement Colors() => new(S + "colorStyle", new XAttribute(XNamespace.Xmlns + "cs", S), new XAttribute(XNamespace.Xmlns + "a", A), new XAttribute("meth", "cycle"), new XAttribute("id", 10),
        Enumerable.Range(1, 6).Select(i => new XElement(A + "schemeClr", new XAttribute("val", "accent" + i))), new XElement(S + "variation"));

    private XElement Root => Chart.Child(space, "chart")!;

    private XElement Plot => Chart.Child(Root, "plotArea")!;

    private Chart Now => Chart.Read(space, home.Book)!;

    /// <summary>The series that is drawn; the others are switched off, or belong to it.</summary>
    private ChartSeries Shown => Now.Groups[0].Series[0];

    private static XElement? Child(XElement e, string name) => Chart.Child(e, name);

    private static void Add(XElement parent, XElement child, string[] order)
    {
        var place = Array.IndexOf(order, child.Name.LocalName);
        if (parent.Elements().LastOrDefault(e => Array.IndexOf(order, e.Name.LocalName) is var i && i >= 0 && i <= place) is { } before)
        {
            before.AddAfterSelf(child);
        }
        else
        {
            parent.AddFirst(child);
        }
    }

    private static XElement Have(XElement parent, string name, string[] order)
    {
        if (Child(parent, name) is not { } e)
        {
            Add(parent, e = new XElement(X + name), order);
        }
        return e;
    }

    // ---- A new one ----

    public static NewerChartEdit New(Sheet home, ChartForm form, ChartSource source, string? title)
    {
        source = source.For(form);
        static XElement Grey(string scheme, int mod, int off) => new(A + "solidFill", new XElement(A + "schemeClr", new XAttribute("val", scheme), new XElement(A + "lumMod", new XAttribute("val", mod * 1000)), new XElement(A + "lumOff", new XAttribute("val", off * 1000))));
        static XElement Line(int light) => new(X + "spPr", new XElement(A + "ln", new XAttribute("w", 9525), Grey("tx1", 100 - light, light)));
        static XElement Labels(string? place, bool names, bool values, string? between = null) => new(X + "dataLabels", place is null ? null : new XAttribute("pos", place),
            new XElement(X + "visibility", new XAttribute("seriesName", 0), new XAttribute("categoryName", names ? 1 : 0), new XAttribute("value", values ? 1 : 0)), between is null ? null : new XElement(X + "separator", between));
        static XElement Names(int id, string gap) => new(X + "axis", new XAttribute("id", id), new XElement(X + "catScaling", new XAttribute("gapWidth", gap)), new XElement(X + "tickLabels"), Line(50));
        static XElement Numbers() => new(X + "axis", new XAttribute("id", 1), new XElement(X + "valScaling"), new XElement(X + "majorGridlines", Line(85)), new XElement(X + "tickLabels"));
        var (layout, labels, inside, axes) = form.Kind switch
        {
            ChartKind.Waterfall => ("waterfall", Labels("outEnd", false, true), (object[])[new XElement(X + "visibility", new XAttribute("connectorLines", 1)), new XElement(X + "subtotals")], (XElement[])[Names(0, "0.5"), Numbers()]),
            ChartKind.Funnel => ("funnel", Labels(null, false, true), [], [Names(1, "0.06")]),
            ChartKind.Treemap => ("treemap", Labels("inEnd", true, true), [new XElement(X + "parentLabelLayout", new XAttribute("val", "overlapping"))], []),
            ChartKind.Sunburst => ("sunburst", Labels("ctr", true, false), [], []),
            ChartKind.Box => ("boxWhisker", null, Spread(ChartBox.Usual), [Names(0, "1"), Numbers()]),
            _ => ("clusteredColumn", null, [new XElement(X + "binning", new XAttribute("intervalClosed", "r"))], [Names(0, "0"), Numbers()]),
        };
        List<int> lines = form.Kind == ChartKind.Box ? [.. source.Lines] : [source.Lines[0]];
        var series = lines.Select((_, i) => new XElement(X + "series", new XAttribute("layoutId", layout), labels is null ? null : new XElement(labels), new XElement(X + "dataId", new XAttribute("val", i)), inside.Length == 0 ? null : new XElement(X + "layoutPr", inside.Select(e => new XElement((XElement)e))))).ToList();
        var space = new XElement(X + "chartSpace", new XAttribute(XNamespace.Xmlns + "a", A), new XAttribute(XNamespace.Xmlns + "r", Sheet.RelNs), new XAttribute(XNamespace.Xmlns + "cx", X),
            new XElement(X + "chartData", lines.Select((_, i) => new XElement(X + "data", new XAttribute("id", i)))),
            new XElement(X + "chart", new XElement(X + "plotArea", new XElement(X + "plotAreaRegion", series), axes)),
            new XElement(X + "spPr", new XElement(A + "solidFill", new XElement(A + "schemeClr", new XAttribute("val", "bg1"))), new XElement(A + "ln", new XAttribute("w", 9525), Grey("tx1", 25, 75))),
            new XElement(X + "txPr", new XElement(A + "bodyPr"), new XElement(A + "lstStyle"), new XElement(A + "p", new XElement(A + "pPr", new XElement(A + "defRPr", new XAttribute("sz", 1200))), new XElement(A + "endParaRPr", new XAttribute("lang", home.Book.Culture.Name)))));
        var edit = new NewerChartEdit(space, home);
        foreach (var (s, i) in series.Select((s, i) => (s, i)))
        {
            edit.Point(s, source, lines[i], form.Kind != ChartKind.Histogram);
            if (form.Kind == ChartKind.Box)
            {
                Dress(s, i);
            }
        }
        if (form.Kind == ChartKind.Waterfall)
        {
            edit.SetTotals(Sums(source, lines[0]));
            edit.SetLegend(Side.Bottom);
        }
        else if (form.Kind == ChartKind.Treemap || lines.Count > 1)
        {
            edit.SetLegend(Side.Bottom);
        }
        // Nothing else would tell what is counted here: these charts do not take their heading from their series by themselves.
        edit.SetTitle(title ?? source.TitleOf(lines[0]) ?? "");
        return edit;
    }

    private static XElement[] Spread(ChartBox box) =>
    [
        new(X + "visibility", new XAttribute("meanLine", box.MeanLine ? 1 : 0), new XAttribute("meanMarker", box.Mean ? 1 : 0), new XAttribute("nonoutliers", box.Inner ? 1 : 0), new XAttribute("outliers", box.Outliers ? 1 : 0)),
        new(X + "statistics", new XAttribute("quartileMethod", box.Inclusive ? "inclusive" : "exclusive")),
    ];

    /// <summary>A pale box with dark lines: on a dark one the lines inside could hardly be seen, in Excel either.</summary>
    private static void Dress(XElement series, int index)
    {
        XElement Accent(int mod, int off) => new(A + "solidFill", new XElement(A + "schemeClr", new XAttribute("val", "accent" + ((index % 6) + 1)), new XElement(A + "lumMod", new XAttribute("val", mod * 1000)), off == 0 ? null : new XElement(A + "lumOff", new XAttribute("val", off * 1000))));
        Child(series, "spPr")?.Remove();
        Add(series, new XElement(X + "spPr", Accent(60, 40), new XElement(A + "ln", new XAttribute("w", 19_050), Accent(50, 0))), SeriesOrder);
    }

    /// <summary>Points of a waterfall that are sums already: the closing balance under the changes, for one. Then the first one is the opening balance.</summary>
    internal static IReadOnlySet<int> Sums(ChartSource source, int line)
    {
        List<double> values = [.. source.Points.Select(p => source.InRows ? source.Sheet.ValueAt(line, p) : source.Sheet.ValueAt(p, line)).Select(v => v.IsNumber ? v.Number : 0)];
        var sums = new HashSet<int>();
        var (level, changes) = (0.0, 0);
        for (var i = 0; i < values.Count; i++)
        {
            if (changes > 1 && values[i] != 0 && Math.Abs(values[i] - level) <= 1e-9 * Math.Max(1, Math.Abs(level)))
            {
                sums.Add(i);
                continue;
            }
            level += values[i];
            changes += values[i] != 0 ? 1 : 0;
        }
        if (sums.Count > 0 && !sums.Contains(0))
        {
            sums.Add(0);
        }
        return sums;
    }

    private void Point(XElement series, ChartSource source, int line, bool named)
    {
        var id = (string?)Child(series, "dataId")?.Attribute("val") ?? "0";
        var chartData = Child(space, "chartData");
        if (chartData is null)
        {
            space.AddFirst(chartData = new XElement(X + "chartData"));
        }
        var data = chartData.Elements().FirstOrDefault(e => e.Name.LocalName == "data" && (string?)e.Attribute("id") == id);
        if (data is null)
        {
            // The file names cells that are nowhere in it.
            chartData.Add(data = new XElement(X + "data", new XAttribute("id", id)));
            Child(series, "dataId")?.Remove();
            Add(series, new XElement(X + "dataId", new XAttribute("val", id)), SeriesOrder);
        }
        XElement F(string formula) => new(X + "f", source.InRows ? new XAttribute("dir", "row") : null, formula);
        data.ReplaceNodes(
            named && source.Categories is { } names ? new XElement(X + "strDim", new XAttribute("type", "cat"), F(names)) : null,
            new XElement(X + "numDim", new XAttribute("type", (string?)series.Attribute("layoutId") is "treemap" or "sunburst" ? "size" : "val"), F(source.ValuesOf(line))));
        Child(series, "tx")?.Remove();
        if (source.NameOf(line) is { } name)
        {
            Add(series, new XElement(X + "tx", new XElement(X + "txData", new XElement(X + "f", name), new XElement(X + "v", source.TitleOf(line) ?? ""))), SeriesOrder);
        }
    }

    /// <summary>
    /// Writes the values beside their addresses. Excel does without them, and so do we, as long as the cells are there; when their sheet is
    /// deleted, the chart keeps the last numbers in this way, as the older kinds do.
    /// </summary>
    internal static void Remember(XElement space, Sheet home, bool visibleOnly)
    {
        foreach (var data in Child(space, "chartData")?.Elements().Where(e => e.Name.LocalName == "data") ?? [])
        {
            ChartItems? Now(XElement? dimension) => dimension is not null && Child(dimension, "f") is { } f ? ChartData.FromCells(Chart.Formula(f.Value, home.Book), home, visibleOnly) : null;
            var count = Now(data.Elements().FirstOrDefault(e => e.Name.LocalName == "numDim"))?.Count ?? 0;
            foreach (var dimension in data.Elements().Where(e => e.Name.LocalName is "strDim" or "numDim"))
            {
                if (Now(dimension) is not { } now)
                {
                    continue;
                }
                var isNumbers = dimension.Name.LocalName == "numDim";
                var items = isNumbers ? now : ChartData.Levels(now, count);
                dimension.Elements().Where(e => e.Name.LocalName == "lvl").ToList().ForEach(e => e.Remove());
                foreach (var level in (IEnumerable<IReadOnlyList<CellValue>>)[items.Values, .. items.Outer])
                {
                    dimension.Add(new XElement(X + "lvl", new XAttribute("ptCount", level.Count), isNumbers ? new XAttribute("formatCode", items.Format) : null,
                        level.Select((v, i) => v.IsEmpty || isNumbers && !v.IsNumber ? null : new XElement(X + "pt", new XAttribute("idx", i), Files.XText.Encode(v.IsNumber && !isNumbers ? Formats.NumberFormat.For(items.Formats[i]).Format(v, home.Book.Culture, home.Book.Date1904).Text : v.ToString())))));
                }
            }
        }
    }

    // ---- Changes ----

    public void SetSource(ChartSource source)
    {
        // These charts do not take their heading from their only series by themselves: where the program has written it there, it is that of the new one.
        var before = ChartData.Of(Now, home);
        var isCalledAfterIt = before.Series is [{ HasName: true } only] && only.Name == before.Title;
        Point(source);
        if (isCalledAfterIt)
        {
            SetTitle(source.Lines.Count == 1 || (Now.Groups[0].Kind != ChartKind.Box) ? source.TitleOf(source.Lines[0]) ?? "" : "");
        }
    }

    private void Point(ChartSource source)
    {
        var (shown, group) = (Shown, Now.Groups[0]);
        source = source.For(new ChartForm(group.Kind));
        if (group.Kind == ChartKind.Box)
        {
            SetBoxes(source);
            return;
        }
        var before = group.Kind == ChartKind.Waterfall ? Child(shown.Xml, "layoutPr") : null;
        Point(shown.Xml, source, source.Lines[0], group.Kind != ChartKind.Histogram || group.Bins is { ByName: true });
        foreach (var p in shown.Xml.Elements(X + "dataPt").ToList())
        {
            // The third bar is another one now.
            p.Remove();
        }
        if (before is not null)
        {
            SetTotals(Sums(source, source.Lines[0]));
        }
    }

    /// <summary>Every line of the source is a series of its own; those that stay keep their looks.</summary>
    private void SetBoxes(ChartSource source)
    {
        var old = AllSeries;
        // First the ones with their values in the same column (or row), then whatever is left, in order.
        var shown = Now.Groups[0].Series;
        var free = old.Select(s => (Xml: s, At: ChartSource.AreasOf(shown.FirstOrDefault(x => x.Xml == s)?.ValueXml, home))).ToList();
        var kept = new XElement?[source.Lines.Count];
        foreach (var isLoose in (bool[])[false, true])
        {
            for (var i = 0; i < kept.Length; i++)
            {
                var line = source.Lines[i];
                if (kept[i] is null && free.FindIndex(s => isLoose || s.At is var (sheet, areas) && sheet == source.Sheet && areas.All(a => source.InRows ? a.Row1 == line && a.Row2 == line : a.Col1 == line && a.Col2 == line)) is >= 0 and var k)
                {
                    kept[i] = free[k].Xml;
                    free.RemoveAt(k);
                }
            }
        }
        foreach (var gone in free.Select(f => f.Xml))
        {
            Child(space, "chartData")?.Elements().Where(d => d.Name.LocalName == "data" && (string?)d.Attribute("id") == (string?)Child(gone, "dataId")?.Attribute("val")).ToList().ForEach(d => d.Remove());
            gone.Remove();
        }
        XElement? before = null;
        for (var i = 0; i < source.Lines.Count; i++)
        {
            if (kept[i] is not { } s)
            {
                var ids = Child(space, "chartData")?.Elements().Select(d => (string?)d.Attribute("id")).ToHashSet() ?? [];
                s = new XElement(old[0]);
                s.Attribute("uniqueId")?.Remove();
                s.Elements(X + "dataPt").ToList().ForEach(p => p.Remove());
                Child(s, "dataId")?.Remove();
                Add(s, new XElement(X + "dataId", new XAttribute("val", Enumerable.Range(0, ids.Count + 1).First(n => !ids.Contains(n.ToString(CultureInfo.InvariantCulture))))), SeriesOrder);
                Dress(s, i);
                (before ?? AllSeries[^1]).AddAfterSelf(s);
            }
            else if (before is not null)
            {
                s.Remove();
                before.AddAfterSelf(s);
            }
            before = s;
            Point(s, source, source.Lines[i], true);
        }
        if (source.Lines.Count > 1 && Child(Root, "legend") is null)
        {
            SetLegend(Side.Bottom);
        }
    }

    /// <summary>What a box chart shows of its values, for all of its series.</summary>
    public void SetBox(ChartBox box)
    {
        foreach (var s in AllSeries)
        {
            var layout = Have(s, "layoutPr", SeriesOrder);
            foreach (var e in Spread(box))
            {
                if (Child(layout, e.Name.LocalName) is { } old)
                {
                    foreach (var a in e.Attributes())
                    {
                        old.SetAttributeValue(a.Name, a.Value);
                    }
                }
                else
                {
                    Add(layout, e, LayoutOrder);
                }
            }
        }
    }

    /// <summary>The bars of a waterfall that stand on the ground.</summary>
    public void SetTotals(IReadOnlySet<int> points)
    {
        var layout = Have(Series, "layoutPr", SeriesOrder);
        Have(layout, "subtotals", LayoutOrder).ReplaceNodes(points.Order().Select(i => new XElement(X + "idx", new XAttribute("val", i))));
    }

    /// <summary>The first series that is not switched off, also before the chart is complete.</summary>
    private XElement Series => AllSeries[0];

    private List<XElement> AllSeries => [.. Plot.Descendants(X + "series").Where(s => !Sheet.Flag(s, "hidden", false))];

    /// <summary>The steps of a histogram.</summary>
    public void SetBins(ChartBins bins)
    {
        var layout = Have(Series, "layoutPr", SeriesOrder);
        if (Child(layout, "aggregation") is { } names)
        {
            names.Remove();
        }
        var b = Have(layout, "binning", LayoutOrder);
        b.Elements().Where(e => e.Name.LocalName is "binSize" or "binCount").ToList().ForEach(e => e.Remove());
        static string N(double v) => v.ToString("R", CultureInfo.InvariantCulture);
        if (bins.Width is { } width)
        {
            b.AddFirst(new XElement(X + "binSize", new XAttribute("val", N(width))));
        }
        else if (bins.Count is { } count)
        {
            b.AddFirst(new XElement(X + "binCount", new XAttribute("val", count)));
        }
        if (b.Attribute("intervalClosed") is null)
        {
            b.SetAttributeValue("intervalClosed", bins.FromBelow ? "l" : "r");
        }
        b.SetAttributeValue("underflow", bins.Under is { } under ? N(under) : null);
        b.SetAttributeValue("overflow", bins.Over is { } over ? N(over) : null);
    }

    public void SetTitle(string text) => Write(Root, Proper(text), RootOrder, 1600, true, true);

    public void SetAxisTitle(string axis, string text)
    {
        if (AxisXml(axis) is { } e)
        {
            Write(e, Proper(text), AxisOrder, 1200, false, false);
        }
    }

    private static string Proper(string text) => Common.Ooxml.OoxmlPackage.Proper(text.Replace('\v', '\n').ReplaceLineEndings("\n")).Trim();

    /// <summary>A typed text in the place of a title; the look of the one before stays.</summary>
    private static void Write(XElement parent, string text, string[] order, int size, bool bold, bool placed)
    {
        var title = Child(parent, "title");
        if (text.Length == 0)
        {
            title?.Remove();
            return;
        }
        if (title is null)
        {
            title = new XElement(X + "title", placed ? [new XAttribute("pos", "t"), new XAttribute("align", "ctr"), new XAttribute("overlay", 0)] : (object[])[]);
            Add(parent, title, order);
        }
        string[] inside = ["tx", "spPr", "txPr", "extLst"];
        var look = Child(title, "txPr");
        if (look is null)
        {
            Add(title, look = new XElement(X + "txPr", new XElement(A + "bodyPr"), new XElement(A + "lstStyle"), new XElement(A + "p", new XElement(A + "pPr", new XElement(A + "defRPr", new XAttribute("sz", size), new XAttribute("b", bold ? 1 : 0))))), inside);
        }
        Child(title, "tx")?.Remove();
        Add(title, new XElement(X + "tx", new XElement(X + "txData", new XElement(X + "v", text))), inside);
        // Where a text has its look written beside it, Excel takes the words from there: without them it shows no heading at all (seen on 2026-12-28).
        var paragraph = Child(look, "p") ?? new XElement(A + "p");
        var before = Child(paragraph, "pPr");
        var run = paragraph.Elements(A + "r").Select(r => Child(r, "rPr")).FirstOrDefault(r => r is not null);
        if (run is null)
        {
            var general = before is null ? null : Child(before, "defRPr");
            run = new XElement(A + "rPr", general?.Attributes(), general?.Elements());
        }
        look.Elements(A + "p").ToList().ForEach(p => p.Remove());
        foreach (var line in text.Split('\n'))
        {
            look.Add(new XElement(A + "p", before is null ? null : new XElement(before), new XElement(A + "r", new XElement(run), new XElement(A + "t", line))));
        }
    }

    private XElement? AxisXml(string id) => Plot.Elements().FirstOrDefault(e => e.Name.LocalName == "axis" && (string?)e.Attribute("id") == id);

    public void SetLimits(string axis, double? min, double? max)
    {
        if (AxisXml(axis) is { } e && Child(e, "valScaling") is { } scaling)
        {
            scaling.SetAttributeValue("min", min?.ToString("R", CultureInfo.InvariantCulture));
            scaling.SetAttributeValue("max", max?.ToString("R", CultureInfo.InvariantCulture));
        }
    }

    public void SetLegend(Side? side)
    {
        var legend = Child(Root, "legend");
        if (side is not { } s)
        {
            legend?.Remove();
            return;
        }
        if (legend is null)
        {
            Add(Root, legend = new XElement(X + "legend", new XAttribute("pos", "b"), new XAttribute("align", "ctr"), new XAttribute("overlay", 0)), RootOrder);
        }
        legend.SetAttributeValue("pos", s switch { Side.Left => "l", Side.Top => "t", Side.Bottom => "b", _ => "r" });
    }

    public void SetLabels(bool shown)
    {
        foreach (var series in AllSeries.Where(s => (string?)s.Attribute("layoutId") != "paretoLine"))
        {
            var isTree = (string?)series.Attribute("layoutId") is "treemap" or "sunburst";
            var labels = Child(series, "dataLabels");
            // The names of the items of a treemap stand on them, whatever becomes of the numbers.
            if (!shown && !isTree)
            {
                labels?.Remove();
                continue;
            }
            if (labels is null)
            {
                Add(series, labels = new XElement(X + "dataLabels", (string?)series.Attribute("layoutId") switch { "treemap" => new XAttribute("pos", "inEnd"), "sunburst" => new XAttribute("pos", "ctr"), "funnel" => null, "boxWhisker" => new XAttribute("pos", "r"), _ => new XAttribute("pos", "outEnd") }), SeriesOrder);
            }
            var seen = Child(labels, "visibility");
            if (seen is null)
            {
                Add(labels, seen = new XElement(X + "visibility", new XAttribute("seriesName", 0), new XAttribute("categoryName", isTree ? 1 : 0)), LabelsOrder);
            }
            seen.SetAttributeValue("value", shown ? 1 : 0);
            if (isTree && !shown)
            {
                seen.SetAttributeValue("categoryName", 1);
            }
        }
    }

    /// <param name="index">The number of the series.</param>
    /// <param name="point">A point; −1 for all that go up in a waterfall, −2 for all that go down, −3 for the sums.</param>
    /// <param name="color">The colour.</param>
    public void SetColor(int index, int? point, Rgb? color)
    {
        var chart = Now;
        if (chart.Groups.SelectMany(g => g.Series).FirstOrDefault(s => s.Index == index) is not { } series)
        {
            return;
        }
        if (point is null)
        {
            if ((string?)series.Xml.Attribute("layoutId") == "boxWhisker")
            {
                // The lines of a box are a darker shade of it.
                Dress(series.Xml, series.Index);
                if (color is { } c)
                {
                    Child(series.Xml, "spPr")!.ReplaceNodes(new XElement(A + "solidFill", new XElement(A + "srgbClr", new XAttribute("val", c.Hex))),
                        new XElement(A + "ln", new XAttribute("w", 19_050), new XElement(A + "solidFill", new XElement(A + "srgbClr", new XAttribute("val", c.Hex), new XElement(A + "lumMod", new XAttribute("val", 50_000))))));
                }
                return;
            }
            Paint(series.Xml, SeriesOrder, color);
            return;
        }
        List<int> points = [point.Value];
        if (point < 0)
        {
            var data = ChartData.Of(chart, home).Series.First(s => s.Series.Index == index);
            points = [.. Enumerable.Range(0, data.Values.Count).Where(i => data.Values[i] is not null && (int)Chart.ChangeAt(data, i) == -1 - point)];
        }
        foreach (var i in points)
        {
            static int Of(XElement p) => int.TryParse((string?)p.Attribute("idx"), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : -1;
            var own = series.Xml.Elements(X + "dataPt").FirstOrDefault(p => Of(p) == i);
            if (own is null)
            {
                if (color is null)
                {
                    continue;
                }
                own = new XElement(X + "dataPt", new XAttribute("idx", i));
                if (series.Xml.Elements(X + "dataPt").FirstOrDefault(p => Of(p) > i) is { } next)
                {
                    next.AddBeforeSelf(own);
                }
                else
                {
                    Add(series.Xml, own, SeriesOrder);
                }
            }
            Paint(own, ["spPr", "extLst"], color);
            if (!own.HasElements)
            {
                own.Remove();
            }
        }
    }

    private static void Paint(XElement owner, string[] order, Rgb? color)
    {
        var look = Child(owner, "spPr");
        if (look is null)
        {
            if (color is null)
            {
                return;
            }
            Add(owner, look = new XElement(X + "spPr"), order);
        }
        look.Elements().Where(e => e.Name.LocalName is "noFill" or "solidFill" or "gradFill" or "blipFill" or "pattFill" or "grpFill").ToList().ForEach(e => e.Remove());
        if (color is { } c)
        {
            Add(look, new XElement(A + "solidFill", new XElement(A + "srgbClr", new XAttribute("val", c.Hex))), LookOrder);
        }
        if (!look.HasElements)
        {
            look.Remove();
        }
    }

    public void Strip()
    {
        Root.Elements().Where(e => e.Name.LocalName is "title" or "legend").ToList().ForEach(e => e.Remove());
        Plot.Descendants(X + "dataLabels").ToList().ForEach(e => e.Remove());
        foreach (var axis in Plot.Elements(X + "axis"))
        {
            axis.Elements().Where(e => e.Name.LocalName is "title" or "majorGridlines" or "minorGridlines" or "tickLabels" or "majorTickMarks" or "minorTickMarks").ToList().ForEach(e => e.Remove());
        }
    }
}
