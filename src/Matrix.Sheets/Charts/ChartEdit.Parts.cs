// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Xml.Linq;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Charts;

/// <summary>Stock charts and surfaces, error bars, and the table below a chart.</summary>
internal sealed partial class ChartEdit
{
    private static readonly string[] ErrorOrder = ["errDir", "errBarType", "errValType", "noEndCap", "plus", "minus", "val", "spPr", "extLst"];
    private static readonly string[] PlotOrder = ["layout", "barChart", "bar3DChart", "lineChart", "line3DChart", "areaChart", "area3DChart", "stockChart", "scatterChart", "surfaceChart", "surface3DChart", "valAx", "catAx", "dateAx", "serAx", "dTable", "spPr", "extLst"];

    private static XElement Ink(int light) => new(A + "solidFill", new XElement(A + "schemeClr", new XAttribute("val", "tx1"), new XElement(A + "lumMod", new XAttribute("val", (100 - light) * 1000)), new XElement(A + "lumOff", new XAttribute("val", light * 1000))));

    private static XElement Pen(int width, XElement color) => new(A + "ln", new XAttribute("w", width), new XAttribute("cap", "flat"), color);

    /// <summary>Points over the names of columns take their places from their number: with years or dates of their own they would stand far outside. Whatever has lost its names gets those of the others.</summary>
    private void SameNames()
    {
        var chart = Now;
        if (chart is null)
        {
            return;
        }
        var names = Groups.SelectMany(g => g.Elements(C + "ser")).Select(s => Chart.Child(s, "cat")).FirstOrDefault(c => c is not null);
        foreach (var (group, xml) in chart.Groups.Zip(Groups))
        {
            var isOverNames = group.Kind == ChartKind.Scatter && chart.AxesOf(group) is { Along.Kind: AxisKind.Category };
            foreach (var s in xml.Elements(C + "ser"))
            {
                if (isOverNames)
                {
                    if (Chart.Child(s, "xVal") is { } x && ChartData.Source(x) is { } source && source.Name.LocalName is "numRef" or "numLit" or "multiLvlStrRef")
                    {
                        Drop(s, "xVal");
                    }
                }
                else if (names is not null && group.Kind is not (ChartKind.Scatter or ChartKind.Bubble) && Chart.Child(s, "cat") is null)
                {
                    Add(s, new XElement(names), SeriesOrder(group.Kind));
                }
            }
        }
    }

    // ---- Stock charts ----

    /// <summary>The prices of a stock: how many were sold as pale columns behind them, a line from the highest to the lowest price, and a bar from the opening to the closing price, or a mark at the closing one.</summary>
    private void Prices(ChartSource source)
    {
        var form = new ChartForm(ChartKind.Stock);
        var roles = source.Prices;
        XElement Series(int line, int index)
        {
            var s = new XElement(C + "ser", V("idx", index), V("order", index));
            Point(s, ChartKind.Stock, source, (line, null));
            return s;
        }
        var number = 0;
        (string Along, string Value)? axes = null;
        if (roles is [(PriceRole.Volume, var sold), ..])
        {
            var bars = new XElement(C + "barChart", V("barDir", "col"), V("grouping", "clustered"), V("varyColors", 0));
            var s = new XElement(C + "ser", V("idx", 0), V("order", 0));
            Put(s, new XElement(C + "spPr", new XElement(A + "solidFill", new XElement(A + "schemeClr", new XAttribute("val", "bg1"), new XElement(A + "lumMod", new XAttribute("val", 75_000))))), SeriesOrder(ChartKind.Column));
            Say(s, "invertIfNegative", 0, SeriesOrder(ChartKind.Column));
            Point(s, ChartKind.Column, source, (sold, null));
            bars.Add(s, V("gapWidth", 60), V("overlap", 0));
            Plot.Add(bars);
            AddAxes(bars, new ChartForm(ChartKind.Column), false);
            number = 1;
            var close = Series(roles[^1].Line, 9);
            var usual = Now.AxesOf(Now.Groups[0])!.Value;
            axes = AddSecondAxes(usual.Along, usual.Value, new ChartSeries(9, close) { ValueXml = Chart.Child(close, "val") });
        }
        var group = new XElement(C + "stockChart");
        var hasOpen = roles.Any(r => r.Role == PriceRole.Open);
        foreach (var (role, line) in roles.Where(r => r.Role != PriceRole.Volume))
        {
            var s = Series(line, number++);
            Put(s, new XElement(C + "spPr", new XElement(A + "ln", new XAttribute("w", 28_575), new XAttribute("cap", "rnd"), new XElement(A + "noFill"), new XElement(A + "round"))), SeriesOrder(ChartKind.Stock));
            Put(s, role == PriceRole.Close && !hasOpen ? new XElement(C + "marker", V("symbol", "dot"), V("size", 9), new XElement(C + "spPr", Ink(15), new XElement(A + "ln", new XAttribute("w", 9525), Ink(15)))) : new XElement(C + "marker", V("symbol", "none")), SeriesOrder(ChartKind.Stock));
            Say(s, "smooth", 0, SeriesOrder(ChartKind.Stock));
            group.Add(s);
        }
        group.Add(new XElement(C + "hiLowLines", new XElement(C + "spPr", Pen(19_050, Ink(25)))));
        if (hasOpen)
        {
            XElement Bar(string name, XElement fill) => new(C + name, new XElement(C + "spPr", fill, Pen(12_700, Ink(25))));
            group.Add(new XElement(C + "upDownBars", V("gapWidth", 80), Bar("upBars", new XElement(A + "solidFill", new XElement(A + "schemeClr", new XAttribute("val", "bg1")))), Bar("downBars", Ink(25))));
        }
        Groups.LastOrDefault()?.AddAfterSelf(group);
        if (axes is { } known)
        {
            group.Add(V("axId", known.Along), V("axId", known.Value));
        }
        else
        {
            Plot.Add(group);
            AddAxes(group, form, false);
        }
        if (hasOpen || axes is not null)
        {
            SetLegend(Side.Bottom);
        }
    }

    /// <summary>The prices put together anew from other cells; heading, frame and letters stay, and so do the words and limits of the axes and the looks of what stands between the prices.</summary>
    private void Renew(ChartSource source)
    {
        var was = Now;
        var group = was.Groups.FirstOrDefault(g => g.Kind == ChartKind.Stock);
        var axes = was.AxesOf(group ?? was.Groups[0]) is null ? null : group is not null ? was.AxesOf(group) : AxesOf(was).First;
        XElement? along = axes is { } a ? AxisXml(a.Along.Id) : null, value = axes is { } v ? AxisXml(v.Value.Id) : null;
        var old = group is null ? null : Groups[was.Groups.ToList().IndexOf(group)];
        Plot.Elements().Where(e => e.Name.LocalName.EndsWith("Chart", StringComparison.Ordinal) || e.Name.LocalName.EndsWith("Ax", StringComparison.Ordinal)).ToList().ForEach(e => e.Remove());
        Drop(Root, "view3D", "floor", "sideWall", "backWall");
        Drop(Root, "legend");
        var rest = Plot.Elements().Where(e => e.Name.LocalName != "layout").ToList();
        rest.ForEach(e => e.Remove());
        Prices(source);
        rest.ForEach(e => Plot.Add(e));
        var now = Now;
        var made = now.Groups.First(g => g.Kind == ChartKind.Stock);
        var fresh = Groups[now.Groups.ToList().IndexOf(made)];
        foreach (var name in (string[])["hiLowLines", "upDownBars"])
        {
            if (old is not null && Chart.Child(old, name) is { } look && Chart.Child(fresh, name) is { } usual)
            {
                usual.ReplaceWith(new XElement(look));
            }
        }
        if (now.AxesOf(made) is { } own)
        {
            foreach (var (from, to) in ((XElement?, XElement?)[])[(along, AxisXml(own.Along.Id)), (value, AxisXml(own.Value.Id))])
            {
                if (from is null || to is null)
                {
                    continue;
                }
                if (Chart.Child(from, "title") is { } title)
                {
                    Put(to, new XElement(title), AxisOrder(to.Name.LocalName));
                }
                if (to.Name.LocalName == "valAx" && from.Name.LocalName == "valAx" && Chart.Child(from, "scaling") is { } limits)
                {
                    Put(to, new XElement(limits), AxisOrder("valAx"));
                }
            }
        }
        ChartCache.Refresh(space, home);
    }

    private void SetPrices(Chart chart, ChartSource source)
    {
        source = source.For(new ChartForm(ChartKind.Stock));
        var stock = chart.Groups.First(g => g.Kind == ChartKind.Stock);
        var sold = chart.Groups.FirstOrDefault(g => g is { Kind: ChartKind.Column, Series.Count: 1 });
        var old = (sold is null ? [] : new[] { sold }).Append(stock).SelectMany(g => g.Series.Select(s => (g.Kind, s.Xml))).ToList();
        var roles = source.Prices;
        // The same prices from other cells: every look stays, and so does a line of averages, for one, that somebody has added.
        if (roles.Count == old.Count && roles.Any(r => r.Role == PriceRole.Volume) == sold is not null)
        {
            foreach (var ((kind, xml), (_, line)) in old.Zip(roles))
            {
                Point(xml, kind, source, (line, null));
            }
            ChartCache.Refresh(space, home);
        }
        else if (chart.Groups.Any(g => g != stock && g != sold))
        {
            throw new EditRefusedException("refused.chartStockMore");
        }
        else if (roles.Count >= 3)
        {
            Renew(source);
        }
    }

    // ---- Surfaces ----

    /// <summary>What a surface needs besides its values: an axis for the names of the series, from where it is looked at, and the list of its colours.</summary>
    private void Deepen(XElement group, ChartForm form)
    {
        var order = GroupOrder(form.Kind);
        if (group.Elements(C + "axId").ToList() is not [var along, var value, ..] all)
        {
            return;
        }
        foreach (var more in all.Skip(2))
        {
            more.Remove();
        }
        DropAxes();
        var taken = Plot.Descendants(C + "axId").Select(e => (string?)e.Attribute("val")).ToHashSet();
        var number = Enumerable.Range(500_000_003, taken.Count + 1).First(n => !taken.Contains(n.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        Add(group, V("axId", number), order);
        var up = (string?)value.Attribute("val") ?? "";
        if (AxisXml(up) is { } heights)
        {
            // From above there is no height to be seen; its numbers would lie on each other in a corner.
            Say(heights, "tickLblPos", form.Kind == ChartKind.Contour ? "none" : "nextTo", AxisOrder("valAx"));
        }
        var names = AxisXml((string?)along.Attribute("val") ?? "");
        Plot.Elements().Last(e => e.Name.LocalName.EndsWith("Ax", StringComparison.Ordinal)).AddAfterSelf(new XElement(C + "serAx", V("axId", number), new XElement(C + "scaling", V("orientation", "minMax")), V("delete", 0), V("axPos", "b"),
            V("majorTickMark", "none"), V("minorTickMark", "none"), V("tickLblPos", "nextTo"), names is not null && Chart.Child(names, "spPr") is { } look ? new XElement(look) : null, V("crossAx", up), V("crosses", "autoZero")));
        Put(Root, form.Kind == ChartKind.Contour ? new XElement(C + "view3D", V("rotX", 90), V("rotY", 0), V("rAngAx", 0), V("perspective", 0)) : new XElement(C + "view3D", V("rotX", 25), V("rotY", 30), V("rAngAx", 0), V("perspective", 10)), RootOrder);
        if (Chart.Child(Root, "legend") is null)
        {
            SetLegend(Side.Bottom);
        }
    }

    /// <summary>The colour of a step of a surface; of a stock chart that of the bars going up (−1) or down (−2), or of its lines (−3).</summary>
    private void PaintPart(ChartGroup group, int part, Rgb? color)
    {
        var xml = Groups[Now.Groups.ToList().FindIndex(g => g.Kind == group.Kind)];
        var order = GroupOrder(group.Kind);
        if (group.IsSurface)
        {
            if (part < 0)
            {
                return;
            }
            var all = Chart.Child(xml, "bandFmts");
            if (all is null)
            {
                if (color is null)
                {
                    return;
                }
                Add(xml, all = new XElement(C + "bandFmts"), order);
            }
            var own = all.Elements(C + "bandFmt").FirstOrDefault(b => Chart.Whole(b, "idx") == part);
            if (own is null)
            {
                own = new XElement(C + "bandFmt", V("idx", part));
                if (all.Elements(C + "bandFmt").FirstOrDefault(b => Chart.Whole(b, "idx") > part) is { } next)
                {
                    next.AddBeforeSelf(own);
                }
                else
                {
                    all.Add(own);
                }
            }
            Paint(own, ["idx", "spPr"], color, line: group.IsWire);
            if (!all.Elements().Any(b => b.Elements().Count() > 1))
            {
                all.Remove();
            }
            return;
        }
        if (part == -3)
        {
            if (Chart.Child(xml, "hiLowLines") is { } lines)
            {
                Paint(lines, ["spPr"], color, line: true);
            }
            return;
        }
        if (Chart.Child(xml, "upDownBars") is { } bars && part is -1 or -2)
        {
            var name = part == -1 ? "upBars" : "downBars";
            string[] inside = ["gapWidth", "upBars", "downBars", "extLst"];
            var bar = Chart.Child(Chart.Child(xml, "upDownBars")!, name);
            if (bar is null)
            {
                Add(Chart.Child(xml, "upDownBars")!, bar = new XElement(C + name), inside);
            }
            Paint(bar, ["spPr"], color, line: false);
        }
    }

    // ---- Error bars ----

    /// <summary>The error bars of a series in one direction; null takes them away. What else the file says of them stays.</summary>
    /// <param name="index">The number of the series.</param>
    /// <param name="across">Those of the x of points.</param>
    /// <param name="errors">What they are like.</param>
    /// <param name="plus">Where the numbers of their own are, as a formula of the file.</param>
    /// <param name="minus">The same for those that go down.</param>
    /// <param name="keepsPlus">The numbers for up stay as the file has them.</param>
    /// <param name="keepsMinus">And those for down.</param>
    public void SetErrors(int index, bool across, ChartErrors? errors, string? plus, string? minus, bool keepsPlus = false, bool keepsMinus = false)
    {
        foreach (var (group, _) in Now.Groups.Zip(Groups))
        {
            if (group.Series.FirstOrDefault(s => s.Index == index) is not { } series || !group.CanHaveErrors)
            {
                continue;
            }
            var points = group.Kind is ChartKind.Scatter or ChartKind.Bubble;
            var xml = series.Xml;
            var e = xml.Elements(C + "errBars").FirstOrDefault(x => Chart.Word(x, "errDir") == "x" == across);
            if (errors is null || across && !points)
            {
                e?.Remove();
                return;
            }
            if (e is null)
            {
                e = new XElement(C + "errBars", points ? V("errDir", across ? "x" : "y") : null, V("errBarType", "both"), V("errValType", "fixedVal"), V("noEndCap", 0), new XElement(C + "spPr", new XElement(A + "noFill"), new XElement(A + "ln", new XAttribute("w", 15_875), new XAttribute("cap", "flat"), Ink(25), new XElement(A + "round"))));
                // Those going up and down come first.
                if (!across && xml.Elements(C + "errBars").FirstOrDefault() is { } other)
                {
                    other.AddBeforeSelf(e);
                }
                else
                {
                    Add(xml, e, SeriesOrder(group.Kind));
                }
            }
            Say(e, "errBarType", (errors.Plus, errors.Minus) switch { (true, false) => "plus", (false, true) => "minus", _ => "both" }, ErrorOrder);
            Say(e, "errValType", errors.Kind switch { ErrorKind.Percent => "percentage", ErrorKind.Deviation => "stdDev", ErrorKind.Standard => "stdErr", ErrorKind.Custom => "cust", _ => "fixedVal" }, ErrorOrder);
            if (errors.Kind is ErrorKind.Custom)
            {
                Drop(e, "val");
                foreach (var (name, formula, has, keeps) in ((string, string?, bool, bool)[])[("plus", plus, errors.Plus, keepsPlus), ("minus", minus, errors.Minus, keepsMinus)])
                {
                    if (has && keeps)
                    {
                        continue;
                    }
                    if (!has || formula is null)
                    {
                        Drop(e, name);
                        continue;
                    }
                    Put(e, new XElement(C + name, new XElement(C + "numRef", new XElement(C + "f", formula), new XElement(C + "numCache", new XElement(C + "formatCode", "General"), V("ptCount", 0)))), ErrorOrder);
                }
            }
            else
            {
                Drop(e, "plus", "minus");
                if (errors.Kind == ErrorKind.Standard)
                {
                    Drop(e, "val");
                }
                else
                {
                    Say(e, "val", N(errors.Amount), ErrorOrder);
                }
            }
            ChartCache.Refresh(space, home);
            return;
        }
    }

    // ---- The table below ----

    /// <summary>The values as a table under the chart, with the names and colours of the series. The list of them stays where it is, as in Excel: when there is no room for the table, nothing else tells them apart.</summary>
    public void SetTable(bool shown)
    {
        if (!shown)
        {
            Drop(Plot, "dTable");
        }
        else if (Chart.Child(Plot, "dTable") is null)
        {
            Add(Plot, new XElement(C + "dTable", V("showHorzBorder", 1), V("showVertBorder", 1), V("showOutline", 1), V("showKeys", 1), new XElement(C + "spPr", new XElement(A + "noFill"), Pen(9525, Ink(65)))), PlotOrder);
        }
    }

    /// <summary>Points, slices and surfaces cannot have a table below; one that nobody sees would come back by surprise.</summary>
    private void DropTable()
    {
        if (!Chart.CanHaveTable(Now.Groups))
        {
            Drop(Plot, "dTable");
        }
    }
}
