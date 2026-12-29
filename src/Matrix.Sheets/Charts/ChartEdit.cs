// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Charts;

/// <summary>
/// Changes a chart in its own XML, one property at a time. Whatever is not concerned, known or not, stays where it is;
/// what the new kind of chart cannot have (Office takes a file with such things for damaged) is taken out.
/// </summary>
/// <param name="space">The root of the chart's part; it is changed in place.</param>
/// <param name="home">The sheet the chart is on.</param>
internal sealed partial class ChartEdit(XElement space, Sheet home) : IChartEdit
{
    public static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    public static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";

    // ---- The order in which Office wants the elements ----

    private static readonly string[] SpaceOrder = ["date1904", "lang", "roundedCorners", "style", "clrMapOvr", "pivotSource", "protection", "chart", "spPr", "txPr", "externalData", "printSettings", "userShapes", "extLst"];
    private static readonly string[] RootOrder = ["title", "autoTitleDeleted", "pivotFmts", "view3D", "floor", "sideWall", "backWall", "plotArea", "legend", "plotVisOnly", "dispBlanksAs", "showDLblsOverMax", "extLst"];
    private static readonly string[] TitleOrder = ["tx", "layout", "overlay", "spPr", "txPr", "extLst"];
    private static readonly string[] LegendOrder = ["legendPos", "legendEntry", "layout", "overlay", "spPr", "txPr", "extLst"];
    private static readonly string[] ScalingOrder = ["logBase", "orientation", "max", "min", "extLst"];
    private static readonly string[] LabelsOrder = ["dLbl", "delete", "numFmt", "spPr", "txPr", "dLblPos", "showLegendKey", "showVal", "showCatName", "showSerName", "showPercent", "showBubbleSize", "separator", "showLeaderLines", "leaderLines", "extLst"];
    private static readonly string[] LabelOrder = ["idx", "delete", "layout", "tx", "numFmt", "spPr", "txPr", "dLblPos", "showLegendKey", "showVal", "showCatName", "showSerName", "showPercent", "showBubbleSize", "separator", "extLst"];
    private static readonly string[] PointOrder = ["idx", "invertIfNegative", "marker", "bubble3D", "explosion", "spPr", "pictureOptions", "extLst"];
    private static readonly string[] MarkerOrder = ["symbol", "size", "spPr", "extLst"];
    private static readonly string[] LookOrder = ["xfrm", "custGeom", "prstGeom", "noFill", "solidFill", "gradFill", "blipFill", "pattFill", "grpFill", "ln", "effectLst", "effectDag", "scene3d", "sp3d", "extLst"];
    private static readonly string[] LineOrder = ["noFill", "solidFill", "gradFill", "pattFill", "prstDash", "custDash", "round", "bevel", "miter", "headEnd", "tailEnd", "extLst"];
    private static readonly string[] Fills = ["noFill", "solidFill", "gradFill", "blipFill", "pattFill", "grpFill"];

    private static string[] AxisOrder(string kind) =>
    [
        "axId", "scaling", "delete", "axPos", "majorGridlines", "minorGridlines", "title", "numFmt", "majorTickMark", "minorTickMark", "tickLblPos", "spPr", "txPr", "crossAx", "crosses", "crossesAt",
        .. kind switch
        {
            "valAx" => (string[])["crossBetween", "majorUnit", "minorUnit", "dispUnits"],
            "dateAx" => ["auto", "lblOffset", "baseTimeUnit", "majorUnit", "majorTimeUnit", "minorUnit", "minorTimeUnit"],
            _ => ["auto", "lblAlgn", "lblOffset", "tickLblSkip", "tickMarkSkip", "noMultiLvlLbl"],
        },
        "extLst",
    ];

    private static string[] GroupOrder(ChartKind kind) => kind switch
    {
        ChartKind.Column or ChartKind.Bar => ["barDir", "grouping", "varyColors", "ser", "dLbls", "gapWidth", "overlap", "serLines", "axId", "extLst"],
        ChartKind.Line => ["grouping", "varyColors", "ser", "dLbls", "dropLines", "hiLowLines", "upDownBars", "marker", "smooth", "axId", "extLst"],
        ChartKind.Area => ["grouping", "varyColors", "ser", "dLbls", "dropLines", "axId", "extLst"],
        ChartKind.Pie => ["varyColors", "ser", "dLbls", "firstSliceAng", "extLst"],
        ChartKind.Ring => ["varyColors", "ser", "dLbls", "firstSliceAng", "holeSize", "extLst"],
        ChartKind.Bubble => ["varyColors", "ser", "dLbls", "bubble3D", "bubbleScale", "showNegBubbles", "sizeRepresents", "axId", "extLst"],
        ChartKind.Radar => ["radarStyle", "varyColors", "ser", "dLbls", "axId", "extLst"],
        ChartKind.Stock => ["ser", "dLbls", "dropLines", "hiLowLines", "upDownBars", "axId", "extLst"],
        ChartKind.Surface or ChartKind.Contour => ["wireframe", "ser", "bandFmts", "axId", "extLst"],
        _ => ["scatterStyle", "varyColors", "ser", "dLbls", "axId", "extLst"],
    };

    private static string[] SeriesOrder(ChartKind kind) => ["idx", "order", "tx", "spPr", .. kind switch
    {
        ChartKind.Column or ChartKind.Bar => (string[])["invertIfNegative", "pictureOptions", "dPt", "dLbls", "trendline", "errBars", "cat", "val", "shape"],
        ChartKind.Line or ChartKind.Stock => ["marker", "dPt", "dLbls", "trendline", "errBars", "cat", "val", "smooth"],
        ChartKind.Surface or ChartKind.Contour => ["cat", "val"],
        ChartKind.Area => ["pictureOptions", "dPt", "dLbls", "trendline", "errBars", "cat", "val"],
        ChartKind.Pie or ChartKind.Ring => ["explosion", "dPt", "dLbls", "cat", "val"],
        ChartKind.Bubble => ["invertIfNegative", "dPt", "dLbls", "trendline", "errBars", "xVal", "yVal", "bubbleSize", "bubble3D"],
        ChartKind.Radar => ["marker", "dPt", "dLbls", "cat", "val"],
        _ => ["marker", "dPt", "dLbls", "trendline", "errBars", "xVal", "yVal", "smooth"],
    }, "extLst"];

    private static string ElementOf(ChartKind kind) => kind switch
    {
        ChartKind.Column or ChartKind.Bar => "barChart", ChartKind.Line => "lineChart", ChartKind.Area => "areaChart", ChartKind.Pie => "pieChart", ChartKind.Ring => "doughnutChart",
        ChartKind.Bubble => "bubbleChart", ChartKind.Radar => "radarChart", ChartKind.Stock => "stockChart", ChartKind.Surface => "surface3DChart", ChartKind.Contour => "surfaceChart", _ => "scatterChart",
    };

    // ---- Small helpers ----

    private XElement Root => Chart.Child(space, "chart")!;

    private XElement Plot => Chart.Child(Root, "plotArea")!;

    private List<XElement> Groups => [.. Plot.Elements().Where(e => e.Name.LocalName.EndsWith("Chart", StringComparison.Ordinal))];

    private Chart Now => Chart.Read(space, home.Book)!;

    /// <summary>What stands in the cells of a series; of a pivot table there is only what is remembered of it, for between its cells there are totals.</summary>
    private ChartItems Items(XElement? holder) => ChartData.Read(holder, home, false, IsTied);

    private static XElement V(string name, object value) => new(C + name, new XAttribute("val", value));

    private static string N(double v) => v.ToString("R", CultureInfo.InvariantCulture);

    /// <summary>Puts an element among its siblings where it belongs, in place of the one of its kind.</summary>
    private static void Put(XElement parent, XElement child, string[] order)
    {
        if (Chart.Child(parent, child.Name.LocalName) is { } old)
        {
            old.ReplaceWith(child);
            return;
        }
        Add(parent, child, order);
    }

    /// <summary>Adds an element behind those of its kind.</summary>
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

    private static void Drop(XElement parent, params string[] names) => parent.Elements().Where(e => names.Contains(e.Name.LocalName)).ToList().ForEach(e => e.Remove());

    /// <summary>The value of a simple element; only it changes, other attributes stay.</summary>
    private static void Say(XElement parent, string name, object value, string[] order)
    {
        if (Chart.Child(parent, name) is { } old)
        {
            old.SetAttributeValue("val", value);
        }
        else
        {
            Add(parent, V(name, value), order);
        }
    }

    /// <summary>
    /// The same element under another name with the children allowed there, in their order. Elements of other languages
    /// stand at the end, before the extensions.
    /// </summary>
    private static XElement Reshape(XElement e, XName name, string[] order)
    {
        var children = e.Elements().Where(x => x.Name.Namespace != C || order.Contains(x.Name.LocalName)).Select((x, i) => (x, i))
            .OrderBy(p => p.x.Name.Namespace != C ? order.Length - 1.5 : Array.IndexOf(order, p.x.Name.LocalName)).ThenBy(p => p.i).Select(p => p.x).ToList();
        return new XElement(name, e.Attributes(), children);
    }

    // ---- A new chart ----

    /// <summary>A chart with nothing in it but its frame: no series, no axes.</summary>
    public static ChartEdit New(Sheet home)
    {
        static XElement Color(string scheme, int mod, int off) => new(A + "solidFill", new XElement(A + "schemeClr", new XAttribute("val", scheme), new XElement(A + "lumMod", new XAttribute("val", mod * 1000)), new XElement(A + "lumOff", new XAttribute("val", off * 1000))));
        var space = new XElement(C + "chartSpace", new XAttribute(XNamespace.Xmlns + "c", C), new XAttribute(XNamespace.Xmlns + "a", A), new XAttribute(XNamespace.Xmlns + "r", Sheet.RelNs),
            V("date1904", home.Book.Date1904 ? 1 : 0), V("roundedCorners", 0),
            new XElement(C + "chart", V("autoTitleDeleted", 1), new XElement(C + "plotArea", new XElement(C + "layout")), V("plotVisOnly", 1), V("dispBlanksAs", "gap")),
            new XElement(C + "spPr", new XElement(A + "solidFill", new XElement(A + "schemeClr", new XAttribute("val", "bg1"))), new XElement(A + "ln", new XAttribute("w", 9525), Color("tx1", 25, 75))),
            new XElement(C + "txPr", new XElement(A + "bodyPr"), new XElement(A + "lstStyle"), new XElement(A + "p", new XElement(A + "pPr", new XElement(A + "defRPr", new XAttribute("sz", 1200))), new XElement(A + "endParaRPr", new XAttribute("lang", home.Book.Culture.Name)))));
        return new ChartEdit(space, home);
    }

    public XElement Space => space;

    /// <summary>Fills an empty chart.</summary>
    /// <param name="form">What it looks like.</param>
    /// <param name="source">Where its data are.</param>
    /// <param name="title">Its heading; empty for none, null for the name of its only series.</param>
    public void Fill(ChartForm form, ChartSource source, string? title)
    {
        source = source.For(form);
        if (form.Kind == ChartKind.Stock)
        {
            Prices(source);
            Head(title);
            return;
        }
        var few = source.Points.Count <= 24;
        var all = source.SeriesFor(form.Kind);
        var dates = source.LabelsAreNumbers && Formats.NumberFormat.For(FormatOf(source)).IsDate;
        Fill(form, [.. all.Select((l, i) => NewSeries(form, source, l, i, few))], source.Points.Count, source.Labels.Count > 0, dates);
        Head(title);
    }

    private void Head(string? title)
    {
        if (title is null)
        {
            Say(Root, "autoTitleDeleted", 0, RootOrder);
        }
        else
        {
            SetTitle(title);
        }
        ChartCache.Refresh(space, home);
    }

    /// <param name="form">What it looks like.</param>
    /// <param name="series">The series.</param>
    /// <param name="points">How many points each of them has.</param>
    /// <param name="named">The points have names.</param>
    /// <param name="dates">These are days.</param>
    private void Fill(ChartForm form, List<XElement> series, int points, bool named, bool dates)
    {
        var group = new XElement(C + ElementOf(form.Kind));
        if (form.IsBars)
        {
            group.Add(V("barDir", form.Kind == ChartKind.Bar ? "bar" : "col"));
        }
        if (form.Kind == ChartKind.Scatter)
        {
            group.Add(V("scatterStyle", "lineMarker"));
        }
        else if (form.Kind == ChartKind.Radar)
        {
            group.Add(V("radarStyle", form.Lines ? "marker" : "filled"));
        }
        else if (form.IsSurface)
        {
            group.Add(V("wireframe", form.Lines ? 1 : 0));
        }
        else if (!form.IsRound && !form.IsPoints)
        {
            group.Add(V("grouping", GroupingOf(form)));
        }
        group.Add(form.IsSurface ? null : V("varyColors", form.IsRound ? 1 : 0), series);
        if (form.Kind == ChartKind.Bubble)
        {
            group.Add(V("bubbleScale", 100), V("showNegBubbles", 0));
        }
        Plot.Add(group);
        Bars(group, form);
        if (form.IsRound)
        {
            group.Add(V("firstSliceAng", 0));
            if (form.Kind == ChartKind.Ring)
            {
                group.Add(V("holeSize", 55));
            }
        }
        else
        {
            if (form.Kind == ChartKind.Line)
            {
                group.Add(V("marker", 1));
            }
            // Along lines and areas the time between two dates shows; bars stand beside each other whatever the date.
            AddAxes(group, form, dates && form.Kind is (ChartKind.Line or ChartKind.Area));
        }
        if (form.IsMixed)
        {
            LastApart(form);
        }
        if (form.IsSurface)
        {
            Deepen(group, form);
            return;
        }
        if (form.IsRound || series.Count > 1)
        {
            // Slices are named beside themselves; only when there are too many to name them there, in a list.
            var beside = form.Kind == ChartKind.Pie && points <= 8 && named;
            Labels(group, form, form.IsRound, names: beside);
            if (!beside)
            {
                SetLegend(form.IsRound ? Side.Right : Side.Bottom);
            }
        }
    }

    private string FormatOf(ChartSource s) => home.Book.Styles[s.InRows ? s.Sheet.StyleAt(s.Labels[0], s.Points[0]) : s.Sheet.StyleAt(s.Points[0], s.Labels[0])].Format;

    private static string GroupingOf(ChartForm form) => form.Stacking switch { Stacking.Stacked => "stacked", Stacking.Full => "percentStacked", _ => form.IsBars ? "clustered" : "standard" };

    /// <summary>The place and size of bars: how much they cover each other and how much is free between them.</summary>
    private static void Bars(XElement group, ChartForm form)
    {
        if (form.IsBars)
        {
            var order = GroupOrder(form.Kind);
            Say(group, "gapWidth", form.Stacking == Stacking.None ? 80 : 60, order);
            Say(group, "overlap", form.Stacking == Stacking.None ? 0 : 100, order);
        }
    }

    private static XElement NewSeries(ChartForm form, ChartSource source, (int Line, int? Size) line, int index, bool few)
    {
        var s = new XElement(C + "ser", V("idx", index), V("order", index));
        Look(s, form, Accent(index), few);
        Point(s, form.Kind, source, line);
        return s;
    }

    /// <summary>The six colours of the theme in their order, then darker and lighter ones of them: the row of Excel.</summary>
    private static XElement Accent(int index)
    {
        var (mod, off) = (index / 6 % 9) switch { 0 => (0, 0), 1 => (60, 0), 2 => (80, 20), 3 => (80, 0), 4 => (60, 40), 5 => (50, 0), 6 => (70, 30), 7 => (70, 0), _ => (50, 50) };
        return new XElement(A + "solidFill", new XElement(A + "schemeClr", new XAttribute("val", "accent" + ((index % 6) + 1)), mod == 0 ? null : new XElement(A + "lumMod", new XAttribute("val", mod * 1000)), off == 0 ? null : new XElement(A + "lumOff", new XAttribute("val", off * 1000))));
    }

    /// <summary>The look of the marks in the way their kind has it; slices choose their own.</summary>
    private static void Look(XElement s, ChartForm form, XElement color, bool few)
    {
        var order = SeriesOrder(form.Kind);
        if (form.IsRound || form.IsSurface)
        {
            // The colours of a surface are those of its steps.
            Drop(s, "spPr");
            return;
        }
        if (form.Kind == ChartKind.Bubble)
        {
            // One can see through them a little, as in Excel: they lie over each other.
            foreach (var c in color.Elements().Where(c => Chart.Child(c, "alpha") is null))
            {
                c.Add(new XElement(A + "alpha", new XAttribute("val", 75_000)));
            }
            Put(s, new XElement(C + "spPr", color), order);
            Say(s, "invertIfNegative", 0, order);
            return;
        }
        if (!form.IsDrawnWithLines)
        {
            Put(s, new XElement(C + "spPr", color), order);
            if (form.IsBars)
            {
                Say(s, "invertIfNegative", 0, order);
            }
            return;
        }
        var line = new XElement(A + "ln", new XAttribute("w", 34925), new XAttribute("cap", "rnd"), form.Kind == ChartKind.Scatter && !form.Lines ? new XElement(A + "noFill") : new XElement(color), new XElement(A + "round"));
        Put(s, new XElement(C + "spPr", line), order);
        Put(s, form.Kind == ChartKind.Scatter || few
            ? new XElement(C + "marker", V("symbol", "circle"), V("size", form.Kind == ChartKind.Scatter ? 9 : 7), new XElement(C + "spPr", new XElement(color), new XElement(A + "ln", new XAttribute("w", 9525), new XElement(color))))
            : new XElement(C + "marker", V("symbol", "none")), order);
        if (form.Kind != ChartKind.Radar)
        {
            Say(s, "smooth", 0, order);
        }
    }

    // ---- Where the data are ----

    /// <summary>Points a series to its cells; what points there already stays as it is.</summary>
    private static void Point(XElement s, ChartKind kind, ChartSource source, (int Line, int? Size) at)
    {
        var order = SeriesOrder(kind);
        var (line, scatter) = (at.Line, kind is ChartKind.Scatter or ChartKind.Bubble);
        void Set(string name, string? formula, bool text)
        {
            if (formula is null)
            {
                Drop(s, name);
                return;
            }
            var (reference, cache) = !text ? ("numRef", "numCache") : name != "tx" && source.Labels.Count > 1 ? ("multiLvlStrRef", "multiLvlStrCache") : ("strRef", "strCache");
            if (Chart.Child(s, name) is { } old && ChartData.Source(old) is { } known && known.Name.LocalName == reference && Chart.Child(known, "f") is { } f)
            {
                // Only the address changes; what is remembered of the cells is brought up to date afterwards.
                f.Value = formula;
                return;
            }
            Put(s, new XElement(C + name, new XElement(C + reference, new XElement(C + "f", formula), new XElement(C + cache, text ? null : new XElement(C + "formatCode", "General"), V("ptCount", 0)))), order);
        }
        Set("tx", source.NameOf(line), true);
        Set(scatter ? "xVal" : "cat", source.Categories, !source.LabelsAreNumbers);
        Set(scatter ? "yVal" : "val", source.ValuesOf(line), false);
        if (kind == ChartKind.Bubble)
        {
            Set("bubbleSize", at.Size is { } size ? source.ValuesOf(size) : null, false);
        }
    }

    /// <summary>Takes other cells for the data. A series that stays keeps its look, wherever it now is among the others.</summary>
    public void SetSource(ChartSource source)
    {
        var chart = Now;
        var kinds = chart.Groups;
        if (ChartForm.Of(chart) is { Kind: ChartKind.Stock } || kinds.Any(g => g.Kind == ChartKind.Stock))
        {
            SetPrices(chart, source);
            return;
        }
        source = source.For(new ChartForm(kinds[0].Kind));
        var old = chart.Groups.SelectMany(g => g.Series.Select(s => (g.Kind, s.Xml, At: ChartSource.AreasOf(s.ValueXml, home)))).ToList();
        var free = old.ToList();
        var all = source.SeriesFor(kinds[0].Kind);
        var chosen = new (ChartKind Kind, XElement Xml, bool Known)?[all.Count];
        void Take(int i, Func<(ChartKind Kind, XElement Xml, (Sheet Sheet, IReadOnlyList<Area> Areas)? At), bool> suits)
        {
            if (chosen[i] is null && free.FindIndex(s => suits(s)) is >= 0 and var k)
            {
                chosen[i] = (free[k].Kind, free[k].Xml, true);
                free.RemoveAt(k);
            }
        }
        // First the ones with their values in the same column (or row), then whatever is left, in order.
        for (var i = 0; i < chosen.Length; i++)
        {
            var line = all[i].Line;
            Take(i, s => s.At is var (sheet, areas) && sheet == source.Sheet && areas.All(a => source.InRows ? a.Row1 == line && a.Row2 == line : a.Col1 == line && a.Col2 == line));
        }
        for (var i = 0; i < chosen.Length; i++)
        {
            Take(i, _ => true);
        }
        var numbers = old.Select(s => Chart.Whole(s.Xml, "idx") ?? 0).ToHashSet();
        var form = ChartForm.Of(chart) ?? new ChartForm(kinds[0].Kind, kinds[0].Stacking);
        // Among columns and a line the new one is a column, whichever group comes first in the file.
        var first = Groups[Math.Max(0, kinds.ToList().FindIndex(g => g.Kind == form.Kind))];
        for (var i = 0; i < chosen.Length; i++)
        {
            if (chosen[i] is not { } known)
            {
                var number = 0;
                while (!numbers.Add(number))
                {
                    number++;
                }
                var made = NewSeries(form, source, all[i], number, source.Points.Count <= 24);
                Add(first, made, GroupOrder(form.Kind));
                if (old.Select(s => LabelsOf(s.Xml)).FirstOrDefault(l => l is not null) is { } labels)
                {
                    // Written values belong to all of them, with names only where the others have them, too.
                    LabelSeries(made, form, true, Chart.Flag(labels, "showCatName", false));
                }
                known = (form.Kind, made, false);
            }
            else
            {
                Point(known.Xml, known.Kind, source, all[i]);
            }
            Say(known.Xml, "order", i, SeriesOrder(known.Kind));
        }
        foreach (var (_, gone, _) in free)
        {
            gone.Remove();
        }
        foreach (var g in Groups.Where(g => Chart.Child(g, "ser") is null).Skip(Groups.All(g => Chart.Child(g, "ser") is null) ? 1 : 0).ToList())
        {
            g.Remove();
        }
        if (chart.AxesOf(kinds[0]) is not null && AxesOf(chart) is ({ } usual, { } other))
        {
            OnlyRightLeft(usual, other);
        }
        SameNames();
        DropAxes();
        if (!source.LabelsAreNumbers)
        {
            // Names cannot stand on an axis of dates.
            foreach (var axis in Plot.Elements(C + "dateAx").ToList())
            {
                Name(axis);
            }
        }
        ChartCache.Refresh(space, home);
    }

    // ---- The kind ----

    public void SetForm(ChartForm form)
    {
        var chart = Now;
        var before = ChartForm.Of(chart);
        if (before == form)
        {
            return;
        }
        if (form.Kind == ChartKind.Bubble && ChartSource.Of(chart, home)?.For(form) is { } cells && cells.SeriesFor(ChartKind.Bubble) is var bubbles && bubbles.Any(b => b.Size is not null))
        {
            // Of the lines that have been series some say now where the others stand, and how large they are.
            Drop(Root, "view3D", "floor", "sideWall", "backWall");
            var titled = chart.Title is not null || chart.NoTitle;
            var many = chart.Groups.Sum(g => g.Series.Count) > 1;
            SetForm(new ChartForm(ChartKind.Scatter));
            foreach (var s in Groups[0].Elements(C + "ser").Skip(bubbles.Count).ToList())
            {
                s.Remove();
            }
            if (!titled && bubbles.Count == 1 && many)
            {
                // The name of the only series that is left would become the heading.
                Say(Root, "autoTitleDeleted", 1, RootOrder);
            }
            SetForm(form with { Kind = ChartKind.Bubble }, cells);
            return;
        }
        SetForm(form, null);
    }

    /// <param name="form">What it is to look like.</param>
    /// <param name="cells">For bubbles: the lines that say where they are, and how large; null when the series stay as they are.</param>
    private void SetForm(ChartForm form, ChartSource? cells)
    {
        var chart = Now;
        var before = ChartForm.Of(chart);
        if (form.Kind == ChartKind.Stock)
        {
            if (ChartSource.Of(chart, home)?.For(form) is { Lines.Count: >= 3 } prices)
            {
                Renew(prices);
            }
            return;
        }
        var few = chart.Groups.SelectMany(g => g.Series).All(s => Items(s.ValueXml).Count <= 24);
        // What a chart in space has besides its marks goes with its depth.
        Drop(Root, "view3D", "floor", "sideWall", "backWall");
        var groups = Groups;
        var order = GroupOrder(form.Kind);
        var name = C + ElementOf(form.Kind);
        // The usual pair, whichever group comes first in the file: the other one, at the right side, has no names to be seen.
        var axes = chart.AxesOf(chart.Groups[0]) is null ? null : ((ChartAxis Along, ChartAxis Value)?)AxesOf(chart).First;
        var all = chart.Groups.SelectMany(g => g.Series.Select(s => (From: g, Series: s))).ToList();
        if (groups.Count > 1)
        {
            // Out of several groups they go into one in the order the list of colours has them.
            all = [.. all.OrderBy(s => Chart.Whole(s.Series.Xml, "order") ?? int.MaxValue)];
        }
        XElement group;
        List<XElement> now;
        if (groups is [var same] && same.Name == name)
        {
            group = same;
            now = [.. all.Select(s => s.Series.Xml)];
        }
        else
        {
            group = Reshape(groups[0], name, order);
            // The list of switched-off series is kept in the form of the old kind; what joins the prices of a stock is no use for anything else.
            Drop(group, "extLst", "ser", "hiLowLines", "upDownBars", "dropLines");
            now = [.. all.Select(s => new XElement(s.Series.Xml))];
            foreach (var s in now)
            {
                Add(group, s, order);
            }
            groups[0].ReplaceWith(group);
            groups.Skip(1).ToList().ForEach(g => g.Remove());
        }
        foreach (var ((from, series), xml) in all.Zip(now))
        {
            Convert(xml, from, series, new ChartForm(from.Kind, from.Stacking, from.Kind == ChartKind.Scatter && from.HasLines && !series.Look.Line.Color.IsNone || from is { Kind: ChartKind.Radar, IsFilled: false }), form, few, chart);
        }
        if (Chart.Child(group, "dLbls") is { } common)
        {
            Suit(common, form);
        }
        if (form.IsBars)
        {
            Say(group, "barDir", form.Kind == ChartKind.Bar ? "bar" : "col", order);
        }
        if (form.Kind == ChartKind.Scatter)
        {
            Say(group, "scatterStyle", "lineMarker", order);
        }
        else if (form.Kind == ChartKind.Radar)
        {
            Say(group, "radarStyle", form.Lines ? "marker" : "filled", order);
        }
        else if (form.IsSurface)
        {
            Say(group, "wireframe", form.Lines ? 1 : 0, order);
        }
        else if (!form.IsRound && !form.IsPoints)
        {
            Say(group, "grouping", GroupingOf(form), order);
        }
        if (form.Kind == ChartKind.Bubble)
        {
            Say(group, "bubbleScale", 100, order);
            Say(group, "showNegBubbles", 0, order);
            foreach (var (s, at) in cells is null ? [] : group.Elements(C + "ser").ToList().Zip(cells.SeriesFor(ChartKind.Bubble)))
            {
                Point(s, ChartKind.Bubble, cells!, at);
            }
        }
        if (!form.IsSurface && (form.IsRound != (before?.IsRound == true) || before is { Kind: ChartKind.Stock } or { IsSurface: true }))
        {
            Say(group, "varyColors", form.IsRound ? 1 : 0, order);
        }
        if (form.IsBars && before is { IsBars: true })
        {
            // The room between the bars stays, unless it is that between bars beside each other.
            if ((form.Stacking == Stacking.None) != (before.Stacking == Stacking.None))
            {
                Say(group, "overlap", form.Stacking == Stacking.None ? 0 : 100, order);
            }
        }
        else
        {
            Bars(group, form);
        }
        if (form.Kind == ChartKind.Line)
        {
            Say(group, "marker", 1, order);
        }
        if (form.IsRound)
        {
            Say(group, "firstSliceAng", Chart.Whole(group, "firstSliceAng") ?? 0, order);
            if (form.Kind == ChartKind.Ring)
            {
                Say(group, "holeSize", Chart.Whole(group, "holeSize") ?? 55, order);
            }
            Drop(group, "axId");
            DropAxes();
            // Without names beside the slices or in a list nobody could tell them apart.
            if (Now is { Legend: null } round && !round.Groups[0].Series.Any(s => s.Labels is { Category: true }))
            {
                SetLegend(Side.Right);
            }
        }
        else if (axes is null)
        {
            Drop(group, "axId");
            DropAxes();
            AddAxes(group, form, false);
            if (all.Count == 1)
            {
                // The names stand at the axis now.
                Drop(Root, "legend");
            }
        }
        else
        {
            ConvertAxes(group, form, axes.Value.Along, axes.Value.Value, wasWeb: before?.Kind == ChartKind.Radar);
        }
        SameNames();
        if (form.IsMixed)
        {
            LastApart(form);
        }
        if (form.IsSurface)
        {
            Deepen(group, form);
        }
        else if (before is { Kind: ChartKind.Contour } && !form.IsRound && Now.AxesOf(Now.Groups[0]) is { } seen && AxisXml(seen.Value.Id) is { } numbers)
        {
            Say(numbers, "tickLblPos", "nextTo", AxisOrder("valAx"));
        }
        DropTable();
        ChartCache.Refresh(space, home);
    }

    /// <summary>Gives a series the elements and the look its new kind has.</summary>
    private void Convert(XElement s, ChartGroup group, ChartSeries series, ChartForm from, ChartForm to, bool few, Chart chart)
    {
        var order = SeriesOrder(to.Kind);
        var color = ColorOf(s, group, series, chart);
        if (ElementOf(from.Kind) != ElementOf(to.Kind))
        {
            foreach (var (a, b) in (to.IsPoints ? ((string, string)[])[("cat", "xVal"), ("val", "yVal")] : [("xVal", "cat"), ("yVal", "val")]))
            {
                if (Chart.Child(s, a) is { } e)
                {
                    e.Name = C + b;
                }
            }
            if (to.IsPoints && Chart.Child(s, "xVal") is { } x && ChartData.Source(x) is { } names && names.Name.LocalName == "multiLvlStrRef")
            {
                // Points cannot be named by groups; they are numbered.
                x.Remove();
            }
            // Points with a look of their own keep it where it means the same: from bars to slices.
            if (!(from.IsBars && to.IsRound))
            {
                Drop(s, "dPt");
            }
            if (!to.IsPoints)
            {
                // Only a point has something to its left and right.
                s.Elements().Where(e => e.Name.LocalName == "errBars" && Chart.Word(e, "errDir") == "x").ToList().ForEach(e => e.Remove());
            }
            s.ReplaceWith(s = Reshape(s, s.Name, order));
        }
        if (from.Kind is ChartKind.Stock or ChartKind.Surface or ChartKind.Contour || to.IsSurface || from.IsDrawnWithLines != to.IsDrawnWithLines || from.IsRound != to.IsRound || from.IsDrawnWithLines && from.Lines != to.Lines || from.Kind == ChartKind.Scatter != (to.Kind == ChartKind.Scatter) || from.Kind == ChartKind.Radar != (to.Kind == ChartKind.Radar) || from.Kind == ChartKind.Bubble != (to.Kind == ChartKind.Bubble))
        {
            Look(s, to, color, few);
        }
        else if (to.IsBars && !from.IsBars && Chart.Child(s, "invertIfNegative") is null)
        {
            Say(s, "invertIfNegative", 0, order);
        }
        if (!new ChartGroup(to.Kind, []).CanHaveErrors)
        {
            Drop(s, "errBars");
        }
        if (!new ChartGroup(to.Kind, []) { Stacking = to.Stacking }.CanHaveTrend)
        {
            // On top of each other the values do not stand where a line through them would go; Excel has none there either.
            Drop(s, "trendline");
        }
        if (Chart.Child(s, "dLbls") is { } labels)
        {
            Suit(labels, to);
        }
        if (to.IsPoints)
        {
            // Points have error bars in both directions, and the file has to say which.
            foreach (var e in s.Elements(C + "errBars").Where(e => Chart.Child(e, "errDir") is null))
            {
                e.AddFirst(V("errDir", "y"));
            }
        }
    }

    /// <summary>The colour a series has now, as a filling: the one in the file, or what the program gave it.</summary>
    private static XElement ColorOf(XElement s, ChartGroup group, ChartSeries series, Chart chart)
    {
        var look = Chart.Child(s, "spPr");
        var line = look is null ? null : Chart.Child(look, "ln");
        var marker = Chart.Child(s, "marker") is { } m ? Chart.Child(m, "spPr") : null;
        foreach (var place in (XElement?[])(IsLine(group) ? [line, marker] : [look]))
        {
            if (place is not null && Chart.Child(place, "solidFill") is { } fill)
            {
                return new XElement(fill);
            }
        }
        var color = IsLine(group) ? series.Look.Line.Color : series.Look.Fill;
        return color.Value is { } rgb ? Solid(rgb) : series.Index < 6 ? Accent(series.Index) : Solid(chart.Automatic(series.Index));
    }

    private static bool IsLine(ChartGroup g) => g.Kind is ChartKind.Line or ChartKind.Scatter || g is { Kind: ChartKind.Radar, IsFilled: false };

    private static XElement Solid(Rgb c) => new(A + "solidFill", new XElement(A + "srgbClr", new XAttribute("val", c.Hex)));

    // ---- Axes ----

    /// <summary>The usual two axes under a new kind of marks.</summary>
    private void AddAxes(XElement group, ChartForm form, bool dates)
    {
        static XElement Grey(int light) => new(C + "spPr", new XElement(A + "ln", new XAttribute("w", 9525), new XElement(A + "solidFill", new XElement(A + "schemeClr", new XAttribute("val", "tx1"), new XElement(A + "lumMod", new XAttribute("val", (100 - light) * 1000)), new XElement(A + "lumOff", new XAttribute("val", light * 1000))))));
        const int First = 500_000_001, Second = 500_000_002;
        var lying = form.Kind == ChartKind.Bar;
        var scatter = form.IsPoints;
        IEnumerable<object> Common(int id, bool stands, bool grid, string format) =>
        [
            V("axId", id), new XElement(C + "scaling", V("orientation", "minMax")), V("delete", 0), V("axPos", stands ? "l" : "b"),
            grid ? new XElement(C + "majorGridlines", Grey(85)) : (object)Array.Empty<object>(),
            new XElement(C + "numFmt", new XAttribute("formatCode", format), new XAttribute("sourceLinked", format == "General" ? 1 : 0)), V("majorTickMark", "none"), V("minorTickMark", "none"),
            // The names stay at the edge when there are bars below zero.
            V("tickLblPos", id == First || scatter ? "low" : "nextTo"), Grey(50), V("crossAx", id == First ? Second : First), V("crosses", "autoZero"),
        ];
        var along = new XElement(C + (scatter ? "valAx" : dates ? "dateAx" : "catAx"), Common(First, lying, scatter || form.Kind == ChartKind.Radar, "General"));
        if (scatter)
        {
            along.Add(V("crossBetween", "midCat"));
        }
        else if (dates)
        {
            along.Add(V("auto", 1), V("lblOffset", 100));
        }
        else
        {
            along.Add(V("auto", 0), V("lblAlgn", "ctr"), V("lblOffset", 100), V("noMultiLvlLbl", 0));
        }
        var value = new XElement(C + "valAx", Common(Second, !lying, true, form.Stacking == Stacking.Full ? "0%" : "General"), V("crossBetween", form.Kind == ChartKind.Area || scatter || form.IsSurface ? "midCat" : "between"));
        var order = GroupOrder(form.Kind);
        Add(group, V("axId", First), order);
        Add(group, V("axId", Second), order);
        var after = Groups[^1];
        after.AddAfterSelf(along, value);
        if (lying)
        {
            Downwards(along, value);
        }
    }

    /// <summary>Lying bars are read from top to bottom, with their numbers below.</summary>
    private static void Downwards(XElement along, XElement value)
    {
        Turn(along, true);
        Say(value, "crosses", "max", AxisOrder("valAx"));
        Drop(value, "crossesAt");
    }

    private static void Turn(XElement axis, bool reversed)
    {
        var scaling = Chart.Child(axis, "scaling");
        if (scaling is null)
        {
            Add(axis, scaling = new XElement(C + "scaling"), AxisOrder(axis.Name.LocalName));
        }
        Say(scaling, "orientation", reversed ? "maxMin" : "minMax", ScalingOrder);
    }

    private void ConvertAxes(XElement group, ChartForm form, ChartAxis alongAxis, ChartAxis valueAxis, bool wasWeb)
    {
        XElement? Find(string id) => Plot.Elements().FirstOrDefault(e => e.Name.LocalName.EndsWith("Ax", StringComparison.Ordinal) && Chart.Word(e, "axId") == id);
        if (Find(alongAxis.Id) is not { } along || Find(valueAxis.Id) is not { } value)
        {
            return;
        }
        Drop(group, "axId");
        Add(group, V("axId", alongAxis.Id), GroupOrder(form.Kind));
        Add(group, V("axId", valueAxis.Id), GroupOrder(form.Kind));
        DropAxes();
        var wasLying = Chart.Word(along, "axPos") is "l" or "r";
        var lies = form.Kind == ChartKind.Bar;
        if (wasLying != lies)
        {
            static string Turned(string? side) => side switch { "l" => "b", "b" => "l", "r" => "t", "t" => "r", _ => "b" };
            Say(along, "axPos", Turned(Chart.Word(along, "axPos")), AxisOrder(along.Name.LocalName));
            Say(value, "axPos", Turned(Chart.Word(value, "axPos")), AxisOrder("valAx"));
            StandTitle(along, lies);
            StandTitle(value, !lies);
            if (lies)
            {
                Downwards(along, value);
            }
            else
            {
                Turn(along, false);
                Say(value, "crosses", "autoZero", AxisOrder("valAx"));
                Drop(value, "crossesAt");
            }
        }
        if (form.IsPoints && along.Name.LocalName != "valAx")
        {
            var numbers = Reshape(along, C + "valAx", AxisOrder("valAx"));
            Drop(numbers, "majorUnit", "minorUnit");
            along.ReplaceWith(numbers);
            along = numbers;
        }
        else if (!form.IsPoints && along.Name.LocalName == "valAx" || form.Kind == ChartKind.Radar && along.Name.LocalName == "dateAx")
        {
            along = Name(along);
        }
        if (form.Kind == ChartKind.Radar && Chart.Child(along, "majorGridlines") is null)
        {
            // These are the lines from the middle to the names.
            Add(along, Chart.Child(value, "majorGridlines") is { } lines ? new XElement(lines) : new XElement(C + "majorGridlines"), AxisOrder("catAx"));
        }
        else if (wasWeb && form.Kind != ChartKind.Radar)
        {
            Drop(along, "majorGridlines");
        }
        foreach (var axis in new[] { along, value }.Where(a => a.Name.LocalName == "valAx"))
        {
            Say(axis, "crossBetween", form.Kind == ChartKind.Area || form.IsPoints || form.IsSurface ? "midCat" : "between", AxisOrder("valAx"));
        }
        // Parts of the whole are counted in percents, and nothing else is.
        if (Chart.Child(value, "numFmt") is { } format)
        {
            var percent = (string?)format.Attribute("formatCode") == "0%";
            if (form.Stacking == Stacking.Full && !percent)
            {
                format.SetAttributeValue("formatCode", "0%");
                format.SetAttributeValue("sourceLinked", 0);
            }
            else if (form.Stacking != Stacking.Full && percent && !Sheet.Flag(format, "sourceLinked", false))
            {
                format.SetAttributeValue("formatCode", "General");
                format.SetAttributeValue("sourceLinked", 1);
            }
        }
        // Limits set for one way of adding up mean nothing for the other.
        if (form.Stacking == Stacking.Full && Chart.Child(value, "scaling") is { } scaling)
        {
            Drop(scaling, "min", "max");
            Drop(value, "majorUnit", "minorUnit");
        }
    }

    /// <summary>An axis of names in the place of one of dates or numbers.</summary>
    private static XElement Name(XElement axis)
    {
        var names = Reshape(axis, C + "catAx", AxisOrder("catAx"));
        var order = AxisOrder("catAx");
        Say(names, "auto", 0, order);
        Say(names, "lblAlgn", "ctr", order);
        Say(names, "lblOffset", 100, order);
        Say(names, "noMultiLvlLbl", 0, order);
        if (Chart.Child(names, "scaling") is { } scaling)
        {
            Drop(scaling, "min", "max", "logBase");
        }
        axis.ReplaceWith(names);
        return names;
    }

    /// <summary>Takes out the axes no marks belong to.</summary>
    private void DropAxes()
    {
        var used = Groups.SelectMany(g => g.Elements(C + "axId")).Select(e => (string?)e.Attribute("val")).ToHashSet();
        Plot.Elements().Where(e => e.Name.LocalName.EndsWith("Ax", StringComparison.Ordinal) && !used.Contains(Chart.Word(e, "axId"))).ToList().ForEach(e => e.Remove());
    }

    private XElement? AxisXml(string id) => Plot.Elements().FirstOrDefault(e => e.Name.LocalName.EndsWith("Ax", StringComparison.Ordinal) && Chart.Word(e, "axId") == id);

    /// <summary>Where the numbers of an axis begin and end; null leaves it to the program.</summary>
    public void SetLimits(string axis, double? min, double? max)
    {
        if (AxisXml(axis) is not { } e)
        {
            return;
        }
        var scaling = Chart.Child(e, "scaling");
        if (scaling is null)
        {
            Add(e, scaling = new XElement(C + "scaling", V("orientation", "minMax")), AxisOrder(e.Name.LocalName));
        }
        foreach (var (name, limit) in ((string, double?)[])[("max", max), ("min", min)])
        {
            if (limit is { } v)
            {
                Say(scaling, name, N(v), ScalingOrder);
            }
            else
            {
                Drop(scaling, name);
            }
        }
    }

    // ---- Texts ----

    /// <summary>The heading of the chart; empty for none.</summary>
    public void SetTitle(string text)
    {
        text = text.Trim();
        Write(Root, text, RootOrder, 1600, true, false);
        Say(Root, "autoTitleDeleted", text.Length == 0 ? 1 : 0, RootOrder);
    }

    public void SetAxisTitle(string axis, string text)
    {
        if (AxisXml(axis) is { } e)
        {
            Write(e, text.Trim(), AxisOrder(e.Name.LocalName), 1200, false, Chart.Word(e, "axPos") is "l" or "r");
        }
    }

    /// <summary>A typed text in the place of a title; the look of the one before stays.</summary>
    private void Write(XElement parent, string text, string[] order, int size, bool bold, bool stands)
    {
        var title = Chart.Child(parent, "title");
        if (text.Length == 0)
        {
            title?.Remove();
            return;
        }
        if (title is null)
        {
            Add(parent, title = new XElement(C + "title", V("overlay", 0)), order);
        }
        var rich = Chart.Child(title, "tx") is { } tx ? Chart.Child(tx, "rich") : null;
        if (rich is null)
        {
            // A title taken from a cell has its look beside it.
            var look = Chart.Child(title, "txPr");
            rich = look is not null ? new XElement(C + "rich", look.Elements())
                : new XElement(C + "rich", new XElement(A + "bodyPr", stands ? [new XAttribute("rot", -5_400_000), new XAttribute("vert", "horz")] : (object[])[]), new XElement(A + "lstStyle"), new XElement(A + "p", new XElement(A + "pPr", new XElement(A + "defRPr", new XAttribute("sz", size), new XAttribute("b", bold ? 1 : 0)))));
            Drop(title, "txPr");
            Put(title, new XElement(C + "tx", rich), TitleOrder);
            rich = Chart.Child(Chart.Child(title, "tx")!, "rich")!;
        }
        var paragraph = Chart.Child(rich, "p") ?? new XElement(A + "p");
        var run = paragraph.Elements().FirstOrDefault(e => e.Name.LocalName is "r" or "fld");
        var properties = run is null ? null : Chart.Child(run, "rPr");
        if (properties is null)
        {
            var general = Chart.Child(paragraph, "pPr") is { } p ? Chart.Child(p, "defRPr") : null;
            properties = general is null ? new XElement(A + "rPr") : new XElement(A + "rPr", general.Attributes(), general.Elements());
            properties.SetAttributeValue("lang", home.Book.Culture.Name);
        }
        var before = Chart.Child(paragraph, "pPr");
        Drop(rich, "p");
        // Word ends a line with a vertical tab.
        foreach (var line in Matrix.Common.Ooxml.OoxmlPackage.Proper(text.Replace('\v', '\n').ReplaceLineEndings("\n")).Split('\n'))
        {
            rich.Add(new XElement(A + "p", before is null ? null : new XElement(before), new XElement(A + "r", new XElement(properties), new XElement(A + "t", line))));
        }
    }

    /// <summary>The title of an axis is written along it.</summary>
    private static void StandTitle(XElement axis, bool stands)
    {
        if (Chart.Child(axis, "title") is { } title)
        {
            foreach (var body in title.Descendants(A + "bodyPr"))
            {
                body.SetAttributeValue("rot", stands ? -5_400_000 : 0);
                body.SetAttributeValue("vert", "horz");
            }
        }
    }

    // ---- The list of colours, and values beside the marks ----

    /// <summary>Where the list of the series stands; null for nowhere.</summary>
    public void SetLegend(Side? side)
    {
        if (side is not { } s)
        {
            Drop(Root, "legend");
            if (IsRound && HasLabels)
            {
                SetLabels(true);
            }
            return;
        }
        var legend = Chart.Child(Root, "legend");
        if (legend is null)
        {
            Add(Root, legend = new XElement(C + "legend", V("overlay", 0)), RootOrder);
        }
        Say(legend, "legendPos", s switch { Side.Left => "l", Side.Top => "t", Side.Bottom => "b", _ => "r" }, LegendOrder);
        // A place it was dragged to would come before the side.
        Drop(legend, "layout");
    }

    /// <summary>Whether values (in round charts parts of the whole) are written beside the marks.</summary>
    public void SetLabels(bool shown)
    {
        // The names of slices stand beside them or in the list; without either nobody could tell them apart.
        var alone = IsRound && Chart.Child(Root, "legend") is null;
        foreach (var (group, xml) in Now.Groups.Zip(Groups).Where(g => !g.First.IsSurface && g.First.Kind != ChartKind.Stock))
        {
            Labels(xml, new ChartForm(group.Kind, group.Stacking, group is { Kind: ChartKind.Radar, IsFilled: false }), shown, alone && shown ? true : null);
        }
        if (alone && !shown)
        {
            SetLegend(Side.Right);
        }
    }

    private bool IsRound => Groups[0].Name.LocalName is "pieChart" or "pie3DChart" or "doughnutChart" or "ofPieChart";

    private bool HasLabels => Now.Groups.Any(g => g.Series.Any(s => s.Labels is not null));

    private static void Labels(XElement group, ChartForm form, bool shown, bool? names)
    {
        foreach (var s in group.Elements(C + "ser").ToList())
        {
            LabelSeries(s, form, shown, names);
        }
        if (!shown && Chart.Child(group, "dLbls") is { } common)
        {
            Show(common, form, false, null);
        }
    }

    private static XElement? LabelsOf(XElement s) => Chart.Child(s, "dLbls") is { } l && !Chart.Flag(l, "delete", false) && ((string[])["showVal", "showPercent", "showCatName", "showBubbleSize"]).Any(n => Chart.Flag(l, n, false)) ? l : null;

    private static void LabelSeries(XElement s, ChartForm form, bool shown, bool? names)
    {
        var labels = Chart.Child(s, "dLbls");
        if (labels is null)
        {
            if (!shown)
            {
                return;
            }
            Add(s, labels = new XElement(C + "dLbls"), SeriesOrder(form.Kind));
        }
        Show(labels, form, shown, names);
    }

    private static void Show(XElement labels, ChartForm form, bool shown, bool? names)
    {
        void One(XElement e, string[] order)
        {
            if (Chart.Flag(e, "delete", false))
            {
                if (!shown || e.Name.LocalName == "dLbl")
                {
                    return;
                }
                Drop(e, "delete");
            }
            var called = names ?? Chart.Flag(e, "showCatName", false);
            foreach (var (name, on) in ((string, bool)[])[("showLegendKey", false), ("showVal", shown && form is { IsRound: false, Kind: not ChartKind.Bubble }), ("showCatName", shown && called), ("showSerName", false), ("showPercent", shown && form.IsRound), ("showBubbleSize", shown && form.Kind == ChartKind.Bubble)])
            {
                Say(e, name, on ? 1 : 0, order);
            }
            if (shown && called && form.IsRound && Chart.Child(e, "separator") is null)
            {
                Add(e, new XElement(C + "separator", "\n"), order);
            }
        }
        foreach (var own in labels.Elements(C + "dLbl").ToList())
        {
            One(own, LabelOrder);
        }
        One(labels, LabelsOrder);
        Suit(labels, form);
    }

    /// <summary>Takes out places a kind of chart does not know: Office takes a file with such a place for damaged.</summary>
    private static void Suit(XElement labels, ChartForm form)
    {
        string[] places = form.Kind switch
        {
            ChartKind.Column or ChartKind.Bar => form.Stacking == Stacking.None ? ["ctr", "inEnd", "inBase", "outEnd"] : ["ctr", "inEnd", "inBase"],
            ChartKind.Line or ChartKind.Scatter or ChartKind.Bubble => ["ctr", "l", "r", "t", "b"],
            ChartKind.Pie => ["bestFit", "ctr", "inEnd", "outEnd"],
            _ => [],
        };
        foreach (var e in labels.Elements(C + "dLbl").Prepend(labels).ToList())
        {
            if (Chart.Word(e, "dLblPos") is { } place && !places.Contains(place))
            {
                Drop(e, "dLblPos");
            }
            if (!Chart.Flag(e, "delete", false) && (Chart.Flag(e, "showBubbleSize", false) || Chart.Flag(e, "showVal", false)) && Chart.Flag(e, "showBubbleSize", false) != (form.Kind == ChartKind.Bubble))
            {
                // What cannot be read off the axis is how large a bubble is; other marks have no size.
                var order = e == labels ? LabelsOrder : LabelOrder;
                Say(e, "showBubbleSize", form.Kind == ChartKind.Bubble ? 1 : 0, order);
                Say(e, "showVal", form.Kind == ChartKind.Bubble ? 0 : 1, order);
            }
            if (!form.IsRound)
            {
                Drop(e, "showLeaderLines", "leaderLines");
                if (Chart.Flag(e, "showPercent", false) && !Chart.Flag(e, "delete", false))
                {
                    // Parts of the whole are written only beside slices; elsewhere the value itself is.
                    var order = e == labels ? LabelsOrder : LabelOrder;
                    Say(e, "showPercent", 0, order);
                    Say(e, "showVal", 1, order);
                    Say(e, "showCatName", 0, order);
                    Drop(e, "separator");
                }
            }
        }
    }

    /// <summary>Leaves only what can be recognized in a picture too small for words: the marks and the lines they stand on.</summary>
    public void Strip()
    {
        Drop(Root, "title", "legend");
        Say(Root, "autoTitleDeleted", 1, RootOrder);
        foreach (var words in Plot.Descendants().Where(e => e.Name == C + "dLbls" || e.Name == C + "dispEq" || e.Name == C + "dispRSqr" || e.Name == C + "trendlineLbl").ToList())
        {
            if (words.Name.LocalName is "dispEq" or "dispRSqr")
            {
                words.SetAttributeValue("val", 0);
            }
            else
            {
                words.Remove();
            }
        }
        foreach (var axis in Plot.Elements().Where(e => e.Name.LocalName.EndsWith("Ax", StringComparison.Ordinal)))
        {
            Drop(axis, "title", "majorGridlines", "minorGridlines");
            foreach (var name in (string[])["majorTickMark", "minorTickMark", "tickLblPos"])
            {
                Say(axis, name, "none", AxisOrder(axis.Name.LocalName));
            }
        }
    }

    // ---- Colours ----

    /// <summary>Makes the line of a series a thin one of dashes, as for what only bounds another one.</summary>
    internal void SetBound(int index, Rgb color)
    {
        SetColor(index, null, color);
        if (Now.Groups.SelectMany(g => g.Series).FirstOrDefault(s => s.Index == index) is { } series && Chart.Child(series.Xml, "spPr") is { } look && Chart.Child(look, "ln") is { } line)
        {
            line.SetAttributeValue("w", 15875);
            Drop(line, ["prstDash", "custDash"]);
            Add(line, new XElement(A + "prstDash", new XAttribute("val", "dash")), LineOrder);
        }
    }

    /// <summary>The colour of a series, or of one of its points; null gives it back to the program.</summary>
    public void SetColor(int index, int? point, Rgb? color)
    {
        if (Now.Groups.FirstOrDefault(g => g.Kind == ChartKind.Stock || g.IsSurface) is { } special && point is { } part && (special.IsSurface || special.Series.Any(s => s.Index == index)))
        {
            PaintPart(special, part, color);
            return;
        }
        if (point < 0)
        {
            // The kinds of steps of a waterfall; nothing here is one.
            return;
        }
        foreach (var (group, xml) in Now.Groups.Zip(Groups))
        {
            if (group.Series.FirstOrDefault(s => s.Index == index) is not { } series)
            {
                continue;
            }
            var s = series.Xml;
            var order = SeriesOrder(group.Kind);
            if (point is { } p)
            {
                var own = s.Elements(C + "dPt").FirstOrDefault(e => Chart.Whole(e, "idx") == p);
                if (own is null)
                {
                    if (color is null)
                    {
                        return;
                    }
                    own = new XElement(C + "dPt", V("idx", p), V("bubble3D", 0));
                    // They stand in the order of their numbers.
                    if (s.Elements(C + "dPt").LastOrDefault(e => Chart.Whole(e, "idx") < p) is { } before)
                    {
                        before.AddAfterSelf(own);
                    }
                    else if (Chart.Child(s, "dPt") is { } next)
                    {
                        next.AddBeforeSelf(own);
                    }
                    else
                    {
                        Add(s, own, order);
                    }
                }
                Paint(own, PointOrder, color, false);
                return;
            }
            var lines = IsLine(group);
            var hasLine = !series.Look.Line.Color.IsNone && (group.Kind == ChartKind.Line || group.HasLines);
            if (!lines || hasLine)
            {
                Paint(s, order, color, lines);
            }
            if (lines && Chart.Child(s, "marker") is { } marker && Chart.Word(marker, "symbol") != "none")
            {
                Paint(marker, MarkerOrder, color, false);
                Paint(marker, MarkerOrder, color, true);
            }
            else if (lines && !hasLine && color is not null)
            {
                var made = new XElement(C + "marker", V("symbol", "circle"), V("size", 7));
                Put(s, made, order);
                Paint(made, MarkerOrder, color, false);
            }
            return;
        }
    }

    /// <summary>Changes the filling in the look of something, or that of its line.</summary>
    private static void Paint(XElement owner, string[] order, Rgb? color, bool line)
    {
        var look = Chart.Child(owner, "spPr");
        if (look is null)
        {
            if (color is null)
            {
                return;
            }
            Add(owner, look = new XElement(C + "spPr"), order);
        }
        var (at, inside) = (look, LookOrder);
        if (line)
        {
            if (Chart.Child(look, "ln") is not { } ln)
            {
                if (color is null)
                {
                    return;
                }
                Add(look, ln = new XElement(A + "ln"), LookOrder);
            }
            (at, inside) = (ln, LineOrder);
        }
        Drop(at, Fills);
        if (color is { } c)
        {
            Add(at, Solid(c), inside);
        }
        if (!look.HasElements)
        {
            look.Remove();
        }
    }
}
