// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Charts;

/// <summary>Makes and changes waterfalls and histograms, whose files describe them in the newer way (see <see cref="Chart"/>).</summary>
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
    /// 2026-12-26; empty ones will not do either). They say nothing here: the looks are those of the chart itself.
    /// </summary>
    internal static readonly IReadOnlyList<(string Pattern, string Type, string Rel, Func<XElement> Make)> Beside =
    [
        ("xl/charts/style{0}.xml", "application/vnd.ms-office.chartstyle+xml", "http://schemas.microsoft.com/office/2011/relationships/chartStyle", Style),
        ("xl/charts/colors{0}.xml", "application/vnd.ms-office.chartcolorstyle+xml", "http://schemas.microsoft.com/office/2011/relationships/chartColorStyle", Colors),
    ];

    private static readonly XNamespace S = "http://schemas.microsoft.com/office/drawing/2012/chartStyle";

    private static XElement Style()
    {
        string[] all =
        [
            "axisTitle", "categoryAxis", "chartArea", "dataLabel", "dataLabelCallout", "dataPoint", "dataPoint3D", "dataPointLine", "dataPointMarker", "dataPointWireframe", "dataTable", "downBar", "dropLine", "errorBar", "floor", "gridlineMajor",
            "gridlineMinor", "hiLoLine", "leaderLine", "legend", "plotArea", "plotArea3D", "seriesAxis", "seriesLine", "title", "trendline", "trendlineLabel", "upBar", "valueAxis", "wall",
        ];
        static XElement None(string name) => new(S + name, new XAttribute("idx", 0));
        return new XElement(S + "chartStyle", new XAttribute(XNamespace.Xmlns + "cs", S), new XAttribute(XNamespace.Xmlns + "a", A), new XAttribute("id", 395),
            all.Select(name => new XElement(S + name, None("lnRef"), None("fillRef"), None("effectRef"), new XElement(S + "fontRef", new XAttribute("idx", "minor")))));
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
        static XElement Grey(string scheme, int mod, int off) => new(A + "solidFill", new XElement(A + "schemeClr", new XAttribute("val", scheme), new XElement(A + "lumMod", new XAttribute("val", mod * 1000)), new XElement(A + "lumOff", new XAttribute("val", off * 1000))));
        static XElement Line(int light) => new(X + "spPr", new XElement(A + "ln", new XAttribute("w", 9525), Grey("tx1", 100 - light, light)));
        var falls = form.Kind == ChartKind.Waterfall;
        var line = source.Lines[0];
        var series = new XElement(X + "series", new XAttribute("layoutId", falls ? "waterfall" : "clusteredColumn"),
            falls ? new XElement(X + "dataLabels", new XAttribute("pos", "outEnd"), new XElement(X + "visibility", new XAttribute("seriesName", 0), new XAttribute("categoryName", 0), new XAttribute("value", 1))) : null,
            new XElement(X + "dataId", new XAttribute("val", 0)),
            new XElement(X + "layoutPr", falls ? [new XElement(X + "visibility", new XAttribute("connectorLines", 1)), new XElement(X + "subtotals")] : (object[])[new XElement(X + "binning", new XAttribute("intervalClosed", "r"))]));
        var space = new XElement(X + "chartSpace", new XAttribute(XNamespace.Xmlns + "a", A), new XAttribute(XNamespace.Xmlns + "r", Sheet.RelNs), new XAttribute(XNamespace.Xmlns + "cx", X),
            new XElement(X + "chartData", new XElement(X + "data", new XAttribute("id", 0))),
            new XElement(X + "chart",
                new XElement(X + "plotArea", new XElement(X + "plotAreaRegion", series),
                    new XElement(X + "axis", new XAttribute("id", 0), new XElement(X + "catScaling", new XAttribute("gapWidth", falls ? "0.5" : "0")), new XElement(X + "tickLabels"), Line(50)),
                    new XElement(X + "axis", new XAttribute("id", 1), new XElement(X + "valScaling"), new XElement(X + "majorGridlines", Line(85)), new XElement(X + "tickLabels")))),
            new XElement(X + "spPr", new XElement(A + "solidFill", new XElement(A + "schemeClr", new XAttribute("val", "bg1"))), new XElement(A + "ln", new XAttribute("w", 9525), Grey("tx1", 25, 75))),
            new XElement(X + "txPr", new XElement(A + "bodyPr"), new XElement(A + "lstStyle"), new XElement(A + "p", new XElement(A + "pPr", new XElement(A + "defRPr", new XAttribute("sz", 1200))), new XElement(A + "endParaRPr", new XAttribute("lang", home.Book.Culture.Name)))));
        var edit = new NewerChartEdit(space, home);
        edit.Point(series, source, line, falls);
        if (falls)
        {
            edit.SetTotals(Sums(source, line));
            edit.SetLegend(Side.Bottom);
        }
        // Nothing else would tell what is counted here: these charts do not take their heading from their series by themselves.
        edit.SetTitle(title ?? source.TitleOf(line) ?? "");
        return edit;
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
            new XElement(X + "numDim", new XAttribute("type", "val"), F(source.ValuesOf(line))));
        Child(series, "tx")?.Remove();
        if (source.NameOf(line) is { } name)
        {
            Add(series, new XElement(X + "tx", new XElement(X + "txData", new XElement(X + "f", name), new XElement(X + "v", source.TitleOf(line) ?? ""))), SeriesOrder);
        }
    }

    // ---- Changes ----

    public void SetSource(ChartSource source)
    {
        var (shown, falls) = (Shown, Now.Groups[0].Kind == ChartKind.Waterfall);
        var before = falls ? Child(shown.Xml, "layoutPr") : null;
        Point(shown.Xml, source, source.Lines[0], falls || Now.Groups[0].Bins is { ByName: true });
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

    /// <summary>The bars of a waterfall that stand on the ground.</summary>
    public void SetTotals(IReadOnlySet<int> points)
    {
        var layout = Have(Series, "layoutPr", SeriesOrder);
        Have(layout, "subtotals", LayoutOrder).ReplaceNodes(points.Order().Select(i => new XElement(X + "idx", new XAttribute("val", i))));
    }

    /// <summary>The first series that is not switched off, also before the chart is complete.</summary>
    private XElement Series => Plot.Descendants(X + "series").First(s => !Sheet.Flag(s, "hidden", false));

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
        // Where a text was written with its look, the words stand there once more.
        foreach (var run in look.Descendants(A + "r").Skip(1).ToList())
        {
            run.Remove();
        }
        if (look.Descendants(A + "t").FirstOrDefault() is { } written)
        {
            written.Value = text;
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
        var series = Series;
        if (!shown)
        {
            Child(series, "dataLabels")?.Remove();
            return;
        }
        var labels = Child(series, "dataLabels");
        if (labels is null)
        {
            Add(series, labels = new XElement(X + "dataLabels", new XAttribute("pos", "outEnd")), SeriesOrder);
        }
        var seen = Child(labels, "visibility");
        if (seen is null)
        {
            Add(labels, seen = new XElement(X + "visibility", new XAttribute("seriesName", 0), new XAttribute("categoryName", 0)), LabelsOrder);
        }
        seen.SetAttributeValue("value", 1);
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
