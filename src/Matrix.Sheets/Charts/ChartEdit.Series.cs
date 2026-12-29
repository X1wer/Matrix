// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Xml.Linq;
using Matrix.Sheets.Formats;

namespace Matrix.Sheets.Charts;

/// <summary>One series among the others: marks of another kind, an axis of its own, a line that shows where it is going.</summary>
internal sealed partial class ChartEdit
{

    // ---- Columns and lines in one chart ----

    /// <summary>Whether a chart consists of marks that can stand together over the same names: columns, lines, areas and points, or lying bars with lines and areas.</summary>
    internal static bool CanMix(Chart chart) => MarksOf(chart).Count > 0;

    /// <summary>The marks a series of a chart can have; none where there is no choice.</summary>
    internal static IReadOnlyList<ChartKind> MarksOf(Chart chart) => chart.IsNewer ? []
        : chart.Groups.All(g => g.Kind is ChartKind.Column or ChartKind.Line or ChartKind.Area || g.Kind == ChartKind.Scatter && chart.AxesOf(g) is { Along.Kind: not AxisKind.Value }) ? chart.IsTied ? [ChartKind.Column, ChartKind.Line, ChartKind.Area] : [ChartKind.Column, ChartKind.Line, ChartKind.Area, ChartKind.Scatter]
        : chart.Groups.Any(g => g.Kind == ChartKind.Bar) && chart.Groups.All(g => g.Kind is ChartKind.Bar or ChartKind.Line or ChartKind.Area) ? [ChartKind.Bar, ChartKind.Line, ChartKind.Area] : [];

    /// <summary>The axes most of the series stand on, and the others; the second ones only where there are any.</summary>
    internal static ((ChartAxis Along, ChartAxis Value) First, (ChartAxis Along, ChartAxis Value)? Second) AxesOf(Chart chart)
    {
        // Among lying bars everything else has axes of its own.
        var first = chart.AxesOf(chart.Groups.FirstOrDefault(g => g.Kind == ChartKind.Bar) ?? chart.Groups[0])!.Value;
        (ChartAxis, ChartAxis)? second = null;
        foreach (var g in chart.Groups)
        {
            var own = chart.AxesOf(g)!.Value;
            if (own.Value.Id != first.Value.Id)
            {
                second = own;
            }
        }
        // The one whose names are only a formality of the file is the second one, whichever comes first.
        return second is { } other && !chart.Groups.Any(g => g.Kind == ChartKind.Bar) && first.Along.IsHidden && !other.Item1.IsHidden ? (other, first) : (first, second);
    }

    /// <summary>The marks of a series, and whether it has an axis of its own at the right side.</summary>
    public void SetSeries(int index, ChartKind kind, bool second)
    {
        var chart = Now;
        var (main, other) = AxesOf(chart);
        if (chart.Groups.FirstOrDefault(g => g.Series.Any(s => s.Index == index)) is not { } group)
        {
            return;
        }
        var series = group.Series.First(s => s.Index == index);
        var isSecond = other is { } o && chart.AxesOf(group)!.Value.Value.Id == o.Value.Id;
        var lying = chart.Groups.Any(g => g.Kind == ChartKind.Bar);
        if (lying)
        {
            // A line goes from left to right, the names of the bars from top to bottom: they cannot share an axis.
            second = kind != ChartKind.Bar;
            if (second && !chart.Groups.Any(g => g.Kind == ChartKind.Bar && g.Series.Any(s => s.Index != index)))
            {
                return;
            }
        }
        if (group.Kind == kind && isSecond == second)
        {
            return;
        }
        if (second && !isSecond && !lying && !chart.Groups.Any(g => chart.AxesOf(g)!.Value.Value.Id == main.Value.Id && g.Series.Any(s => s.Index != index)))
        {
            // One of them has to stay at the usual axis.
            second = false;
        }
        var (along, value) = second ? other is { } known ? (known.Along.Id, known.Value.Id) : AddSecondAxes(main.Along, main.Value, series, lying) : (main.Along.Id, main.Value.Id);
        var xml = series.Xml;
        var from = xml.Parent!;
        var order = GroupOrder(kind);
        var to = Groups.FirstOrDefault(g => g.Name == C + ElementOf(kind) && Ids(g) is [var a, var b] && a == along && b == value);
        if (to is null)
        {
            to = new XElement(C + ElementOf(kind));
            if (kind == ChartKind.Scatter)
            {
                to.Add(V("scatterStyle", "lineMarker"), V("varyColors", 0));
            }
            else if (kind is ChartKind.Column or ChartKind.Bar)
            {
                to.Add(V("barDir", kind == ChartKind.Bar ? "bar" : "col"), V("grouping", "clustered"), V("varyColors", 0), V("gapWidth", 80), V("overlap", 0));
            }
            else
            {
                to.Add(V("grouping", "standard"), V("varyColors", 0));
                if (kind == ChartKind.Line)
                {
                    to.Add(V("marker", 1));
                }
            }
            to.Add(V("axId", along), V("axId", value));
            Groups[^1].AddAfterSelf(to);
        }
        var stacking = Chart.Word(to, "grouping") switch { "stacked" => Stacking.Stacked, "percentStacked" => Stacking.Full, _ => Stacking.None };
        var few = Items(series.ValueXml).Count <= 24;
        var moved = new XElement(xml);
        xml.Remove();
        Add(to, moved, order);
        Convert(moved, group, series, new ChartForm(group.Kind, group.Stacking), new ChartForm(kind, stacking), few, chart);
        // In the order of their numbers, as they stand in the list.
        var sorted = to.Elements(C + "ser").OrderBy(s => Chart.Whole(s, "order") ?? 0).ToList();
        sorted.ForEach(s => s.Remove());
        sorted.ForEach(s => Add(to, s, order));
        if (Chart.Child(from, "ser") is null)
        {
            from.Remove();
        }
        SameNames();
        DropAxes();
        DropTable();
        ChartCache.Refresh(space, home);
    }

    private static List<string> Ids(XElement group) => [.. group.Elements(C + "axId").Select(e => (string?)e.Attribute("val") ?? "")];

    /// <summary>The axis at the right side, and one of names that is not shown: a pair is what every group of series needs.</summary>
    /// <param name="along">The axis of names there is.</param>
    /// <param name="value">The axis of numbers there is.</param>
    /// <param name="series">What it is for.</param>
    /// <param name="lying">The others are bars that lie: then the names stand along the top, or nobody would know which point of a line belongs to which.</param>
    private (string Along, string Value) AddSecondAxes(ChartAxis along, ChartAxis value, ChartSeries series, bool lying = false)
    {
        XElement first = AxisXml(along.Id)!, up = AxisXml(value.Id)!;
        // Two axes of one number would make the whole file damaged for Excel.
        var taken = Plot.Descendants(C + "axId").Select(e => (string?)e.Attribute("val")).ToHashSet();
        var free = Enumerable.Range(500_000_003, taken.Count + 2).Select(n => n.ToString(System.Globalization.CultureInfo.InvariantCulture)).Where(n => !taken.Contains(n)).ToList();
        var (names2, values2) = (free[0], free[1]);
        var names = new XElement(C + first.Name.LocalName, V("axId", names2), new XElement(Chart.Child(first, "scaling") ?? new XElement(C + "scaling", V("orientation", "minMax"))), V("delete", 1), V("axPos", Chart.Word(first, "axPos") ?? "b"),
            Chart.Child(first, "numFmt") is { } format ? new XElement(format) : null, V("majorTickMark", "none"), V("minorTickMark", "none"), V("tickLblPos", "nextTo"), V("crossAx", values2), V("crosses", "autoZero"),
            first.Elements().Where(e => e.Name.LocalName is "auto" or "lblAlgn" or "lblOffset" or "baseTimeUnit" or "noMultiLvlLbl").Select(e => new XElement(e)));
        if (lying)
        {
            Say(names, "delete", 0, AxisOrder(names.Name.LocalName));
            Say(names, "axPos", "t", AxisOrder(names.Name.LocalName));
            Say(names, "crosses", "max", AxisOrder(names.Name.LocalName));
            Turn(names, false);
            foreach (var e in first.Elements().Where(e => e.Name.LocalName is "spPr" or "txPr"))
            {
                Add(names, new XElement(e), AxisOrder(names.Name.LocalName));
            }
        }
        // Percents are written as percents: the numbers of this axis are those of its own series.
        var right = new XElement(C + "valAx", V("axId", values2), new XElement(C + "scaling", V("orientation", "minMax")), V("delete", 0), V("axPos", lying || Chart.Word(up, "axPos") != "r" ? "r" : "l"),
            new XElement(C + "numFmt", new XAttribute("formatCode", Items(series.ValueXml).Format), new XAttribute("sourceLinked", 1)), V("majorTickMark", "none"), V("minorTickMark", "none"), V("tickLblPos", "nextTo"),
            Chart.Child(up, "spPr") is { } look ? new XElement(look) : null, Chart.Child(up, "txPr") is { } font ? new XElement(font) : null, V("crossAx", names2), V("crosses", "max"), V("crossBetween", lying ? "between" : Chart.Word(up, "crossBetween") ?? "between"));
        Plot.Elements().Last(e => e.Name.LocalName.EndsWith("Ax", StringComparison.Ordinal)).AddAfterSelf(names, right);
        return (names2, values2);
    }

    /// <summary>The last series becomes a line, or a row of points, over the columns, with an axis of its own when its numbers are of quite another size.</summary>
    private void LastApart(ChartForm form)
    {
        var all = Now.Groups.SelectMany(g => g.Series).ToList();
        if (all.Count < 2)
        {
            return;
        }
        (double Size, bool Percent) About(IEnumerable<ChartSeries> series)
        {
            var items = series.Select(s => Items(s.ValueXml)).ToList();
            return (items.SelectMany(i => i.Values).Where(v => v.IsNumber).Select(v => Math.Abs(v.Number)).DefaultIfEmpty(0).Max(), items.Exists(i => NumberFormat.For(i.Format).IsPercent));
        }
        // Of a pivot table with several values all series of the last one are lines.
        var last = IsTied && TableOf(space, home.Book) is { IsUnderstood: true } table && table.Understand().Points.Series is var ends && ends.Count == all.Count && ends[^1].Value is { } value && ends.Any(e => e.Value != value)
            ? all.OrderBy(s => Chart.Whole(s.Xml, "order") ?? 0).Where((_, i) => ends[i].Value == value).ToList() : [all[^1]];
        var (own, others) = (About(last), About(all.Except(last)));
        var second = own.Percent != others.Percent || own.Size > 0 && others.Size > 0 && own.Size / others.Size is < 0.12 or > 8;
        foreach (var s in last)
        {
            SetSeries(s.Index, form.Points == true ? ChartKind.Scatter : ChartKind.Line, second);
        }
    }

    // ---- Trend lines ----

    private static readonly string[] TrendOrder = ["name", "spPr", "trendlineType", "order", "period", "forward", "backward", "intercept", "dispRSqr", "dispEq", "trendlineLbl", "extLst"];

    /// <summary>The trend line of a series; null takes it away. Further ones the file may have stay.</summary>
    public void SetTrend(int index, ChartTrend? trend)
    {
        foreach (var (group, xml) in Now.Groups.Zip(Groups))
        {
            if (group.Series.FirstOrDefault(s => s.Index == index) is not { } series)
            {
                continue;
            }
            var e = Chart.Child(series.Xml, "trendline");
            if (trend is null || !group.CanHaveTrend)
            {
                e?.Remove();
                return;
            }
            if (e is null)
            {
                var color = ColorOf(series.Xml, group, series, Now);
                // A little darker than its series, and broken, so that nobody takes it for the values themselves.
                foreach (var c in color.Elements())
                {
                    c.Elements().Where(x => x.Name.LocalName == "alpha").ToList().ForEach(x => x.Remove());
                    c.Add(new XElement(A + "lumMod", new XAttribute("val", 75_000)));
                }
                e = new XElement(C + "trendline", new XElement(C + "spPr", new XElement(A + "ln", new XAttribute("w", 28_575), new XAttribute("cap", "rnd"), color, new XElement(A + "prstDash", new XAttribute("val", "sysDash")))), V("trendlineType", "linear"));
                Add(series.Xml, e, SeriesOrder(group.Kind));
            }
            Say(e, "trendlineType", trend.Kind switch { TrendKind.Exponential => "exp", TrendKind.Logarithmic => "log", TrendKind.Average => "movingAvg", TrendKind.Polynomial => "poly", TrendKind.Power => "power", _ => "linear" }, TrendOrder);
            void Set(string name, object? value)
            {
                if (value is null)
                {
                    Drop(e, name);
                }
                else
                {
                    Say(e, name, value, TrendOrder);
                }
            }
            var isCurve = trend.Kind != TrendKind.Average;
            Set("order", trend.Kind == TrendKind.Polynomial ? Math.Clamp(trend.Order, 2, 6) : null);
            Set("period", isCurve ? null : Math.Clamp(trend.Period, 2, 255));
            Set("forward", isCurve && trend.Forward > 0 ? N(trend.Forward) : null);
            Set("backward", isCurve && trend.Backward > 0 ? N(trend.Backward) : null);
            Set("intercept", trend is { Kind: TrendKind.Linear or TrendKind.Polynomial or TrendKind.Exponential, Intercept: { } at } ? N(at) : null);
            Set("dispRSqr", isCurve && trend.ShowsFit ? 1 : 0);
            Set("dispEq", isCurve && trend.ShowsEquation ? 1 : 0);
            if (!isCurve || !trend.ShowsFit && !trend.ShowsEquation)
            {
                Drop(e, "trendlineLbl");
            }
            return;
        }
    }
}
