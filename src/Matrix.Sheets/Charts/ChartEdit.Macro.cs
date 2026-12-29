// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Charts;

/// <summary>What one part of a series is given: cells, as a formula names them, or values that are written down.</summary>
/// <param name="Formula">The address with its sheet; null for values.</param>
/// <param name="Values">The values; null for cells.</param>
/// <param name="IsText">They are names, not numbers.</param>
/// <param name="Levels">The names stand in so many columns.</param>
internal sealed record SeriesCells(string? Formula, IReadOnlyList<CellValue>? Values, bool IsText, int Levels = 1);

internal enum SeriesPart { Name, Along, Values }

/// <summary>What the panel has no need of, and macros do: a chart without anything in it, and series one by one.</summary>
internal sealed partial class ChartEdit
{
    /// <summary>A chart that waits for its series, with its axes and a list for them.</summary>
    public void FillEmpty(ChartForm form)
    {
        Fill(form, [], 0, false, false);
        SetTitle("");
        SetLegend(Side.Right);
    }

    private XElement? SeriesXml(int index) => Groups.SelectMany(g => g.Elements(C + "ser")).FirstOrDefault(s => Chart.Whole(s, "idx") == index);

    /// <summary>One more series, behind all the others; until it gets its cells it has a single value, as in Excel.</summary>
    /// <returns>Its number.</returns>
    public int AddSeries()
    {
        var chart = Now;
        var (group, xml) = (chart.Groups[^1], Groups[^1]);
        var all = Groups.SelectMany(g => g.Elements(C + "ser")).ToList();
        var number = all.Count == 0 ? 0 : all.Max(s => Chart.Whole(s, "idx") ?? 0) + 1;
        var form = new ChartForm(group.Kind, group.Stacking, group.Kind is ChartKind.Scatter or ChartKind.Radar && group.HasLines);
        var s = new XElement(C + "ser", V("idx", number), V("order", all.Count));
        Look(s, form, Accent(number), true);
        var points = group.Kind is ChartKind.Scatter or ChartKind.Bubble;
        Put(s, new XElement(C + (points ? "yVal" : "val"), Literal([1.0], false)), SeriesOrder(group.Kind));
        Add(xml, s, GroupOrder(group.Kind));
        if (group.Kind is ChartKind.Line or ChartKind.Scatter or ChartKind.Radar)
        {
            // It looks like the one before it; the first one like what was said about the empty chart.
            var (dots, lines, bent) = MarksOfLast(group) ?? MarksOfEmpty(xml);
            SetMarks(dots, lines, bent, number);
        }
        return number;
    }

    /// <summary>How the last series is drawn; null when there is none, or when it has neither points nor lines.</summary>
    private static (bool Points, bool Lines, bool Bent)? MarksOfLast(ChartGroup group) =>
        group.Kind is ChartKind.Line or ChartKind.Scatter or ChartKind.Radar && group.Series.Count > 0 && group.Series[^1] is var last ? (last.Mark is null ? group.HasMarks : last.Mark.Shape != MarkShape.None, !last.Look.Line.Color.IsNone, last.Smooth) : null;

    /// <summary>What an empty chart of lines or points says about the series that are to come.</summary>
    internal static (bool Points, bool Lines, bool Bent) MarksOfEmpty(XElement group) => group.Name.LocalName switch
    {
        "scatterChart" => Chart.Word(group, "scatterStyle") switch { "marker" => (true, false, false), "line" => (false, true, false), "smooth" => (false, true, true), "smoothMarker" => (true, true, true), _ => (true, true, false) },
        "radarChart" => (Chart.Word(group, "radarStyle") == "marker", true, false),
        _ => (Chart.Flag(group, "marker", false), true, false),
    };

    /// <summary>The same for the chart as it stands in the file.</summary>
    public (bool Points, bool Lines, bool Bent) EmptyMarks => MarksOfEmpty(Groups[0]);

    private static XElement Literal(IReadOnlyList<CellValue> values, bool isText) => new(C + (isText ? "strLit" : "numLit"), isText ? null : new XElement(C + "formatCode", "General"), V("ptCount", values.Count),
        values.Select((v, i) => v.IsEmpty || !isText && !v.IsNumber ? null : new XElement(C + "pt", new XAttribute("idx", i), new XElement(C + "v", v.IsNumber ? N(v.Number) : OoxmlPackage.Proper(v.IsBool ? v.Bool ? "TRUE" : "FALSE" : v.Text)))));

    /// <summary>Gives a series other cells for one of its parts; null takes the part away.</summary>
    public void SetCells(int index, SeriesPart part, SeriesCells? cells)
    {
        if (SeriesXml(index) is not { } s || Now.Groups.FirstOrDefault(g => g.Series.Any(x => x.Index == index)) is not { } group)
        {
            return;
        }
        var points = group.Kind is ChartKind.Scatter or ChartKind.Bubble;
        var name = part switch { SeriesPart.Name => "tx", SeriesPart.Along => points ? "xVal" : "cat", _ => points ? "yVal" : "val" };
        if (cells is null)
        {
            Drop(s, name);
        }
        else
        {
            var content = cells.Formula is not { } formula ? part == SeriesPart.Name ? new XElement(C + "v", OoxmlPackage.Proper(cells.Values![0].Text)) : Literal(cells.Values!, cells.IsText)
                : !cells.IsText ? new XElement(C + "numRef", new XElement(C + "f", formula), new XElement(C + "numCache", new XElement(C + "formatCode", "General"), V("ptCount", 0)))
                : cells.Levels > 1 ? new XElement(C + "multiLvlStrRef", new XElement(C + "f", formula), new XElement(C + "multiLvlStrCache", V("ptCount", 0)))
                : new XElement(C + "strRef", new XElement(C + "f", formula), new XElement(C + "strCache", V("ptCount", 0)));
            Put(s, new XElement(C + name, content), SeriesOrder(group.Kind));
        }
        ChartCache.Refresh(space, home);
    }

    /// <summary>Takes a series away; the last one leaves an empty chart.</summary>
    public void RemoveSeries(int index)
    {
        // Without any the chart still knows how they were drawn, and the next one looks the same.
        var left = Now.Groups is [{ Series: [var only] } group] && only.Index == index ? MarksOfLast(group) : null;
        SeriesXml(index)?.Remove();
        if (left is var (dots, lines, bent))
        {
            SetMarks(dots, lines, bent);
        }
        var groups = Groups;
        foreach (var g in groups.Where(g => Chart.Child(g, "ser") is null).Skip(groups.All(g => Chart.Child(g, "ser") is null) ? 1 : 0).ToList())
        {
            g.Remove();
        }
        foreach (var (i, s) in Groups.SelectMany(g => g.Elements(C + "ser").Select(s => (Group: g, Series: s))).OrderBy(x => Chart.Whole(x.Series, "order") ?? int.MaxValue).ToList().Index())
        {
            if (Chart.Child(s.Series, "order") is { } order)
            {
                order.SetAttributeValue("val", i);
            }
        }
        if (Now is { } chart && chart.AxesOf(chart.Groups[0]) is not null && AxesOf(chart) is ({ } usual, { } other))
        {
            OnlyRightLeft(usual, other);
        }
        SameNames();
        DropAxes();
        ChartCache.Refresh(space, home);
    }

    /// <summary>Whether the values of one series are written beside its marks.</summary>
    public void SetSeriesLabels(int index, bool shown)
    {
        foreach (var (group, xml) in Now.Groups.Zip(Groups).Where(g => !g.First.IsSurface && g.First.Kind != ChartKind.Stock && g.First.Series.Any(s => s.Index == index)))
        {
            var form = new ChartForm(group.Kind, group.Stacking, group is { Kind: ChartKind.Radar, IsFilled: false });
            if (!shown && Chart.Child(xml, "dLbls") is { } common)
            {
                // What was said about all of them is said about each from now on.
                foreach (var s in xml.Elements(C + "ser").Where(s => Chart.Child(s, "dLbls") is null).ToList())
                {
                    Add(s, new XElement(common), SeriesOrder(group.Kind));
                }
                common.Remove();
            }
            LabelSeries(SeriesXml(index)!, form, shown, null);
        }
    }

    /// <summary>Points on the lines, the lines themselves, and whether they are bent: what tells the kinds of line and point charts apart.</summary>
    /// <param name="points">Points stand on the lines, or alone.</param>
    /// <param name="lines">There are lines.</param>
    /// <param name="bent">They go through the points without corners.</param>
    /// <param name="only">Only this series; null for all.</param>
    public void SetMarks(bool points, bool lines, bool bent, int? only = null)
    {
        foreach (var (group, xml) in Now.Groups.Zip(Groups).Where(g => g.First.Kind is ChartKind.Line or ChartKind.Scatter or ChartKind.Radar))
        {
            var order = SeriesOrder(group.Kind);
            if (group.Series.Count == 0)
            {
                var (name, value) = group.Kind switch
                {
                    ChartKind.Scatter => ("scatterStyle", (object)(!lines ? "marker" : bent ? points ? "smoothMarker" : "smooth" : points ? "lineMarker" : "line")),
                    ChartKind.Radar => ("radarStyle", points ? "marker" : "standard"),
                    _ => ("marker", points ? 1 : 0),
                };
                Say(xml, name, value, GroupOrder(group.Kind));
            }
            foreach (var series in group.Series.Where(s => only is null || s.Index == only))
            {
                var s = series.Xml;
                var color = Accent(series.Index);
                if (Chart.Child(s, "marker") is { } old && Chart.Word(old, "symbol") is null or "none" == points || Chart.Child(s, "marker") is null)
                {
                    Put(s, points ? new XElement(C + "marker", V("symbol", "circle"), V("size", 7), new XElement(C + "spPr", new XElement(color), new XElement(A + "ln", new XAttribute("w", 9525), new XElement(color)))) : new XElement(C + "marker", V("symbol", "none")), order);
                }
                if (group.Kind == ChartKind.Scatter && series.Look.Line.Color.IsNone == lines)
                {
                    Put(s, new XElement(C + "spPr", new XElement(A + "ln", new XAttribute("w", 34925), new XAttribute("cap", "rnd"), lines ? new XElement(color) : new XElement(A + "noFill"), new XElement(A + "round"))), order);
                }
                if (group.Kind != ChartKind.Radar)
                {
                    Say(s, "smooth", bent ? 1 : 0, order);
                }
            }
        }
    }

    /// <summary>The long lines behind the marks, at the numbers of an axis.</summary>
    public void SetGrid(string axis, bool shown)
    {
        if (AxisXml(axis) is not { } e)
        {
            return;
        }
        if (!shown)
        {
            Drop(e, "majorGridlines");
        }
        else if (Chart.Child(e, "majorGridlines") is null)
        {
            Add(e, new XElement(C + "majorGridlines", new XElement(C + "spPr", new XElement(A + "ln", new XAttribute("w", 9525), new XElement(A + "solidFill", new XElement(A + "schemeClr", new XAttribute("val", "tx1"), new XElement(A + "lumMod", new XAttribute("val", 15_000)), new XElement(A + "lumOff", new XAttribute("val", 85_000))))))), AxisOrder(e.Name.LocalName));
        }
    }

    /// <summary>From one number of an axis to the next; null leaves it to the program.</summary>
    public void SetStep(string axis, double? step)
    {
        if (AxisXml(axis) is not { Name.LocalName: "valAx" } e)
        {
            return;
        }
        if (step is { } v)
        {
            Say(e, "majorUnit", v.ToString("R", CultureInfo.InvariantCulture), AxisOrder("valAx"));
        }
        else
        {
            Drop(e, "majorUnit");
        }
    }
}
