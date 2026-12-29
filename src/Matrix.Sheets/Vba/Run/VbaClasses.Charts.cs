// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Charts;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Vba.Run;

/// <summary>Charts as macros see them. "Export", "PrintOut", "Paste" and the like are not here: a chart stays in its workbook.</summary>
internal static partial class VbaClasses
{
    /// <summary>The kinds, by Excel's numbers; with the marks that tell those of lines and points apart.</summary>
    private static readonly (int Type, ChartForm Form, (bool Points, bool Lines, bool Bent)? Marks)[] ChartTypes =
    [
        (51, new(ChartKind.Column), null), (52, new(ChartKind.Column, Stacking.Stacked), null), (53, new(ChartKind.Column, Stacking.Full), null), (57, new(ChartKind.Bar), null), (58, new(ChartKind.Bar, Stacking.Stacked), null), (59, new(ChartKind.Bar, Stacking.Full), null),
        (4, new(ChartKind.Line), (false, true, false)), (65, new(ChartKind.Line), (true, true, false)), (63, new(ChartKind.Line, Stacking.Stacked), (false, true, false)), (66, new(ChartKind.Line, Stacking.Stacked), (true, true, false)),
        (64, new(ChartKind.Line, Stacking.Full), (false, true, false)), (67, new(ChartKind.Line, Stacking.Full), (true, true, false)), (1, new(ChartKind.Area), null), (76, new(ChartKind.Area, Stacking.Stacked), null), (77, new(ChartKind.Area, Stacking.Full), null),
        (5, new(ChartKind.Pie), null), (-4120, new(ChartKind.Ring), null), (-4169, new(ChartKind.Scatter), (true, false, false)), (74, new(ChartKind.Scatter, Lines: true), (true, true, false)), (75, new(ChartKind.Scatter, Lines: true), (false, true, false)),
        (72, new(ChartKind.Scatter, Lines: true), (true, true, true)), (73, new(ChartKind.Scatter, Lines: true), (false, true, true)), (-4151, new(ChartKind.Radar, Lines: true), (false, true, false)), (81, new(ChartKind.Radar, Lines: true), (true, true, false)),
        (82, new(ChartKind.Radar), null), (15, new(ChartKind.Bubble), null),
    ];

    internal static (ChartForm Form, (bool Points, bool Lines, bool Bent)? Marks) FormOf(int type)
    {
        foreach (var t in ChartTypes)
        {
            if (t.Type == type)
            {
                return (t.Form, t.Marks);
            }
        }
        throw VbaRunner.Unsupported("ChartType = " + VbaRunner.Whole(type));
    }

    internal static int TypeOf(ChartGroup g, (bool Points, bool Lines, bool Bent) marks)
    {
        foreach (var t in ChartTypes)
        {
            if (t.Form.Kind == g.Kind && t.Form.Stacking == g.Stacking && (t.Marks is null || t.Marks == marks) && (g.Kind != ChartKind.Radar || t.Form.Lines == !g.IsFilled))
            {
                return t.Type;
            }
        }
        throw VbaRunner.Unsupported("ChartType");
    }

    /// <summary>What kind of marks one series has.</summary>
    private static int TypeOf(ChartGroup g, ChartSeries s)
    {
        var points = s.Mark is not { Shape: MarkShape.None } && (s.Mark is not null || g.HasMarks);
        var lines = g.HasLines && !s.Look.Line.Color.IsNone;
        var stacking = g.Kind is ChartKind.Column or ChartKind.Bar or ChartKind.Line or ChartKind.Area ? g.Stacking : Stacking.None;
        foreach (var t in ChartTypes)
        {
            if (t.Form.Kind == g.Kind && t.Form.Stacking == stacking && (g.Kind != ChartKind.Radar || t.Form.Lines == !g.IsFilled) && (t.Marks is not { } m || m.Points == points && (g.Kind != ChartKind.Scatter || m.Lines == lines && (!lines || m.Bent == s.Smooth))))
            {
                return t.Type;
            }
        }
        throw VbaRunner.Unsupported("ChartType");
    }

    private static VbaMember OfChart(string name, Func<VbaRunner, VbaDrawn, object?> get, Action<VbaRunner, VbaDrawn, object?> put, VbaType type = VbaType.Variant) => OfDrawn(name, get, put, type);

    private static VbaMember Picks(string name = "Select") => Do(name + " Replace?", (r, o, _) => r.Pick(D(o).Sheet, o));

    public static readonly VbaClass ChartObjects = new VbaClass("ChartObjects").With(
        Get("Count", (r, o) => ChartsOn(r, o).Count, VbaType.Long),
        Call("Item Index", (r, o, a) => r.DrawnAt(((VbaPart)o).Sheet, a[0], ChartObject!, true), gives: "ChartObject"),
        Call("Add Left Top Width Height", (r, o, a) => r.AddChart(((VbaPart)o).Sheet, null, a[0], a[1], a[2], a[3], false), gives: "ChartObject"),
        Do("Delete", (r, o, _) =>
        {
            var all = ChartsOn(r, o);
            if (all.Count == 0)
            {
                throw new VbaError(1004);
            }
            foreach (var one in all)
            {
                Formulas.WorkGuard.Tick(1000);
                r.Editor.DeleteDrawing(one.Sheet, one.Now);
                one.End();
                r.Touch(one.Sheet, Area.Of(0, 0));
            }
        }));

    internal static List<VbaDrawn> ChartsOn(VbaRunner r, VbaObject o) => ((VbaPart)o).Sheet is var sheet ? [.. r.DrawingsOn(sheet).Where(d => d.Kind == DrawingKind.Chart).Select(d => d.Id > 0 ? new VbaDrawn(ChartObject!, r, sheet, d.Id) : throw VbaRunner.Unsupported("ChartObjects"))] : [];

    public static readonly VbaClass ChartObject = new VbaClass("ChartObject").With(Places()).With(
        Get("Index", (r, o) => r.DrawingsOn(D(o).Sheet).Where(d => d.Kind == DrawingKind.Chart).ToList().FindIndex(d => d.Id == D(o).Number) + 1, VbaType.Long),
        Get("Chart", (_, o) => D(o).As(Chart!), gives: "Chart"),
        Get("ShapeRange", (_, o) => new VbaDrawnList([D(o).As(Shape!)]), gives: "ShapeRange"),
        Get("Parent", (_, o) => new VbaSheet(D(o).Sheet), gives: "Worksheet"),
        OfDrawn("Visible", (_, d) => !d.Now.IsHidden, (r, d, v) => r.SetTraits(d, new Editor.DrawingTraits(Hidden: !r.Convert.ToBool(v))), VbaType.Boolean),
        Picks(), Do("Activate", (r, o, _) => r.Pick(D(o).Sheet, o)),
        Do("BringToFront", (r, o, _) => r.ChangeChart(D(o), (s, d) => r.Editor.OrderDrawing(s, d, LayerMove.Front))),
        Do("SendToBack", (r, o, _) => r.ChangeChart(D(o), (s, d) => r.Editor.OrderDrawing(s, d, LayerMove.Back))));

    // ---- The chart ----

    private static bool HasTitle(VbaRunner r, VbaDrawn d) => r.DataOf(d).Title.Length > 0;

    private static void Element(VbaRunner r, VbaDrawn d, int which)
    {
        void AxisTitle(int type, bool shown) => SetAxisTitled(r, new VbaPart(Axis!, d, type * 10 + 1), shown);
        void Grid(int type, bool shown) => r.EditChart(d, e => e.SetGrid(AxisOf(r, new VbaPart(Axis!, d, type * 10 + 1)).Id, shown));
        switch (which)
        {
            case 0 or 2: SetTitled(r, d, which == 2); break;
            case 100: r.ChangeChart(d, (s, n) => r.Editor.SetChartLegend(s, n, null)); break;
            case >= 101 and <= 104: r.ChangeChart(d, (s, n) => r.Editor.SetChartLegend(s, n, which switch { 101 => Side.Right, 102 => Side.Top, 103 => Side.Left, _ => Side.Bottom })); break;
            case 200 or 201: r.ChangeChart(d, (s, n) => r.Editor.SetChartLabels(s, n, which == 201)); break;
            // At the end of columns and bars they stand outside anyway.
            case 205 when r.ChartOf(d).Groups.All(g => g is { Kind: ChartKind.Column or ChartKind.Bar, Stacking: Stacking.None }): r.ChangeChart(d, (s, n) => r.Editor.SetChartLabels(s, n, true)); break;
            case 300 or 301: AxisTitle(1, which == 301); break;
            case 306 or 309: AxisTitle(2, which == 309); break;
            case 328 or 330: Grid(2, which == 330); break;
            case 332 or 334: Grid(1, which == 334); break;
            case 500 or 501: r.ChangeChart(d, (s, n) => r.Editor.SetChartTable(s, n, which == 501)); break;
            default: throw VbaRunner.Unsupported("SetElement " + VbaRunner.Whole(which));
        }
    }

    private static void SetTitled(VbaRunner r, VbaDrawn d, bool shown)
    {
        if (shown != HasTitle(r, d))
        {
            r.ChangeChart(d, (s, n) => r.Editor.SetChartTitle(s, n, shown ? r.DataOf(d).Series is [{ HasName: true } one] ? one.Name : r.Heading : ""));
        }
    }

    public static readonly VbaClass Chart = new VbaClass("Chart").With(
        OfChart("ChartType", (r, d) => r.SeriesOf(d) is var all && all.Count == 0 ? r.EmptyType(d)
            : all.Select(x => TypeOf(x.Group, x.Series)).Distinct().Take(2).ToList() is [var only] ? only : -4111, (r, d, v) => r.SetChartType(d, r.Convert.ToInt(v)), VbaType.Long),
        Do("SetSourceData Source PlotBy?", (r, o, a) => r.SetSource(D(o), a[0] as VbaRange ?? throw new VbaError(1004), IsLeft(a[1]) ? null : r.Int(a[1]))),
        OfChart("PlotBy", (r, d) => ChartSource.Of(r.ChartOf(d), d.Sheet) is { } s ? s.InRows ? 1 : 2 : throw VbaRunner.Unsupported("PlotBy"), (r, d, v) =>
        {
            var source = ChartSource.Of(r.ChartOf(d), d.Sheet) ?? throw VbaRunner.Unsupported("PlotBy");
            var rows = r.Convert.ToInt(v) switch { 1 => true, 2 => false, _ => throw new VbaError(1004) };
            if (rows != source.InRows)
            {
                r.ChangeChart(d, (s, n) => r.Editor.SetChartSource(s, n, source.Turned));
            }
        }, VbaType.Long),
        OfChart("HasTitle", HasTitleAsValue, (r, d, v) => SetTitled(r, d, r.Convert.ToBool(v)), VbaType.Boolean),
        Get("ChartTitle", (r, o) => HasTitle(r, D(o)) ? new VbaPart(ChartTitle!, D(o)) : throw new VbaError(VbaRunner.NoDrawing), gives: "ChartTitle"),
        OfChart("HasLegend", (r, d) => r.ChartOf(d).Legend is not null, (r, d, v) =>
        {
            var on = r.Convert.ToBool(v);
            if (on != r.ChartOf(d).Legend is not null)
            {
                r.ChangeChart(d, (s, n) => r.Editor.SetChartLegend(s, n, on ? Side.Right : null));
            }
        }, VbaType.Boolean),
        Get("Legend", (r, o) => r.ChartOf(D(o)).Legend is not null ? new VbaPart(Legend!, D(o)) : throw new VbaError(1004), gives: "Legend"),
        OfChart("HasDataTable", (r, d) => r.ChartOf(d).Table is not null, (r, d, v) => r.ChangeChart(d, (s, n) => r.Editor.SetChartTable(s, n, r.Convert.ToBool(v))), VbaType.Boolean),
        Get("SeriesCollection", (_, o) => new VbaPart(SeriesCollection!, D(o)), gives: "SeriesCollection"),
        Get("FullSeriesCollection", (_, o) => new VbaPart(SeriesCollection!, D(o)), gives: "SeriesCollection"),
        Call("Axes Type? AxisGroup?", (r, o, a) => IsLeft(a[0]) ? throw VbaRunner.Unsupported("Axes") : new VbaPart(Axis!, D(o), r.Int(a[0]) * 10 + Or(r, a[1], 1)) is var axis && AxisOf(r, axis) is not null ? axis : axis, gives: "Axis"),
        Do("SetElement Element", (r, o, a) => Element(r, D(o), r.Int(a[0]))),
        Get("ChartArea", (_, o) => new VbaPart(ChartArea!, D(o)), gives: "ChartArea"),
        Get("PlotArea", (_, o) => new VbaPart(PlotArea!, D(o)), gives: "PlotArea"),
        Do("Refresh", (r, _, _) => r.Refresh()),
        Do("Select Replace?", (r, o, _) => r.Pick(D(o).Sheet, D(o).As(ChartObject))), Do("Activate", (r, o, _) => r.Pick(D(o).Sheet, D(o).As(ChartObject))),
        Get("Parent", (_, o) => D(o).As(ChartObject), gives: "ChartObject"),
        Get("Application", (_, _) => One(ref s_app, Application!), gives: "Application"));

    private static object? HasTitleAsValue(VbaRunner r, VbaDrawn d) => HasTitle(r, d);

    public static readonly VbaClass ChartArea = new VbaClass("ChartArea").With(Picks()), PlotArea = new VbaClass("PlotArea").With(Picks());

    private static VbaMember TitleText(string name) => OfChart(name, (r, d) => r.DataOf(d).Title, (r, d, v) => r.ChangeChart(d, (s, n) => r.Editor.SetChartTitle(s, n, Words(r, v))), VbaType.String);

    private static string Words(VbaRunner r, object? v) => r.Convert.ToText(v) is { Length: <= 1_000 } text ? text : throw new VbaError(1004);

    public static readonly VbaClass ChartTitle = new VbaClass("ChartTitle").With(TitleText("Text"), TitleText("Caption"), Picks(), Do("Delete", (r, o, _) => SetTitled(r, D(o), false))).Stands("Text");

    private static readonly (int Number, Side Side)[] LegendSides = [(-4107, Side.Bottom), (-4131, Side.Left), (-4152, Side.Right), (-4160, Side.Top)];

    public static readonly VbaClass Legend = new VbaClass("Legend").With(
        OfChart("Position", (r, d) => r.ChartOf(d).Legend is { } l ? LegendSides.First(s => s.Side == l.Side).Number : throw new VbaError(1004),
            (r, d, v) => r.ChangeChart(d, (s, n) => r.Editor.SetChartLegend(s, n, r.Convert.ToInt(v) is var at && LegendSides.FirstOrDefault(x => x.Number == at) is { Number: not 0 } side ? side.Side : throw VbaRunner.Unsupported("Legend.Position"))), VbaType.Long),
        Picks(), Do("Delete", (r, o, _) => r.ChangeChart(D(o), (s, n) => r.Editor.SetChartLegend(s, n, null))));

    // ---- Axes ----

    /// <summary>An axis by its kind (1 along, 2 up) and pair (1 the usual one, 2 the one at the right side).</summary>
    private static ChartAxis AxisOf(VbaRunner r, VbaObject o)
    {
        var part = (VbaPart)o;
        var chart = r.ChartOf(part.Drawn);
        if (part.Number is not (11 or 12 or 21 or 22) || chart.AxesOf(chart.Groups[0]) is null)
        {
            throw new VbaError(1004);
        }
        var (first, second) = ChartEdit.AxesOf(chart);
        var pair = part.Number % 10 == 1 ? first : second ?? throw new VbaError(1004);
        return part.Number / 10 == 1 ? pair.Along : pair.Value;
    }

    private static string TitleOf(ChartAxis axis) => axis.Title is { } t ? string.Join("\n", t.Xml.Descendants().Where(e => e.Name.LocalName == "p").Select(p => string.Concat(p.Descendants().Where(e => e.Name.LocalName == "t").Select(e => e.Value)))) is { Length: > 0 } said ? said : string.Concat(t.Xml.Descendants().Where(e => e.Name.LocalName == "v").Select(e => e.Value)) : "";

    private static void SetAxisTitled(VbaRunner r, VbaPart axis, bool shown)
    {
        if (AxisOf(r, axis).Title is not null != shown)
        {
            r.ChangeChart(axis.Drawn, (s, n) => r.Editor.SetChartAxisTitle(s, n, AxisOf(r, axis).Id, shown ? r.IsHungarian ? "Tengelycím" : "Axis Title" : ""));
        }
    }

    private static VbaMember Limit(string name, bool low) => Property(name, (r, o) => (low ? AxisOf(r, o).Min : AxisOf(r, o).Max) ?? throw VbaRunner.Unsupported("Axis." + name), (r, o, v) => Limits(r, o, low, r.Convert.ToDouble(v)), VbaType.Double);

    private static VbaMember LimitIsOpen(string name, bool low) => Property(name, (r, o) => (low ? AxisOf(r, o).Min : AxisOf(r, o).Max) is null, (r, o, v) =>
    {
        if (r.Convert.ToBool(v))
        {
            Limits(r, o, low, null);
        }
        else if ((low ? AxisOf(r, o).Min : AxisOf(r, o).Max) is null)
        {
            throw VbaRunner.Unsupported("Axis." + name);
        }
    }, VbaType.Boolean);

    private static void Limits(VbaRunner r, VbaObject o, bool low, double? value)
    {
        var axis = AxisOf(r, o);
        if (axis.Kind == AxisKind.Category || value is { } v && !double.IsFinite(v))
        {
            throw new VbaError(1004);
        }
        r.ChangeChart(D(o), (s, n) => r.Editor.SetChartLimits(s, n, axis.Id, low ? value : axis.Min, low ? axis.Max : value));
    }

    public static readonly VbaClass Axis = new VbaClass("Axis").With(
        Property("HasTitle", (r, o) => AxisOf(r, o).Title is not null, (r, o, v) => SetAxisTitled(r, (VbaPart)o, r.Convert.ToBool(v)), VbaType.Boolean),
        Get("AxisTitle", (r, o) => AxisOf(r, o).Title is not null ? new VbaPart(AxisTitle!, D(o), ((VbaPart)o).Number) : throw new VbaError(424), gives: "AxisTitle"),
        Limit("MinimumScale", true), Limit("MaximumScale", false), LimitIsOpen("MinimumScaleIsAuto", true), LimitIsOpen("MaximumScaleIsAuto", false),
        Property("MajorUnit", (r, o) => AxisOf(r, o).Step ?? throw VbaRunner.Unsupported("Axis.MajorUnit"), (r, o, v) => Step(r, o, r.Convert.ToDouble(v) is > 0 and < 1e300 and var step ? step : throw new VbaError(1004)), VbaType.Double),
        Property("MajorUnitIsAuto", (r, o) => AxisOf(r, o).Step is null, (r, o, v) =>
        {
            if (r.Convert.ToBool(v))
            {
                Step(r, o, null);
            }
            else if (AxisOf(r, o).Step is null)
            {
                throw VbaRunner.Unsupported("Axis.MajorUnitIsAuto");
            }
        }, VbaType.Boolean),
        Property("HasMajorGridlines", (r, o) => AxisOf(r, o).Grid is not null, (r, o, v) => r.EditChart(D(o), e => e.SetGrid(AxisOf(r, o).Id, r.Convert.ToBool(v))), VbaType.Boolean),
        Get("Type", (_, o) => ((VbaPart)o).Number / 10, VbaType.Long), Get("AxisGroup", (_, o) => ((VbaPart)o).Number % 10, VbaType.Long), Picks());

    private static void Step(VbaRunner r, VbaObject o, double? step)
    {
        var axis = AxisOf(r, o);
        r.EditChart(D(o), e => e.SetStep(axis.Kind == AxisKind.Value ? axis.Id : throw new VbaError(1004), step));
    }

    private static VbaMember AxisWords(string name) => Property(name, (r, o) => TitleOf(AxisOf(r, o)), (r, o, v) => r.ChangeChart(D(o), (s, n) => r.Editor.SetChartAxisTitle(s, n, AxisOf(r, o).Id, Words(r, v))), VbaType.String);

    public static readonly VbaClass AxisTitle = new VbaClass("AxisTitle").With(AxisWords("Text"), AxisWords("Caption"), Picks(), Do("Delete", (r, o, _) => SetAxisTitled(r, (VbaPart)o, false))).Stands("Text");

    // ---- Series ----

    private static int Number(VbaObject o) => ((VbaPart)o).Number;

    public static readonly VbaClass SeriesCollection = new VbaClass("SeriesCollection").With(
        Get("Count", (r, o) => r.SeriesOf(D(o)).Count, VbaType.Long),
        Call("Item Index", (r, o, a) =>
        {
            var d = D(o);
            var all = r.SeriesOf(d);
            var found = r.Plain(a[0]) is string name ? all.FirstOrDefault(s => r.SeriesName(d, s.Series.Index).Equals(name, StringComparison.OrdinalIgnoreCase)).Series : r.Int(a[0]) is >= 1 and var n && n <= all.Count ? all[n - 1].Series : null;
            return new VbaPart(Series!, d, found?.Index ?? throw new VbaError(1004));
        }, gives: "Series"),
        Call("NewSeries", (r, o, _) =>
        {
            var (d, made) = (D(o), 0);
            if (r.SeriesOf(d).Count >= ChartSource.MaxSeries)
            {
                throw new VbaError(1004);
            }
            r.EditChart(d, e => made = e.AddSeries());
            return new VbaPart(Series!, d, made);
        }, gives: "Series"));

    private static VbaMember OfSeries(string name, SeriesPart part, Func<VbaRunner, VbaPart, object?> get) => Property(name, (r, o) => get(r, (VbaPart)o), (_, _, _) => { }) is var m ? new VbaMember
    {
        Name = m.Name, Get = m.Get, TakesThing = true, Put = (r, o, _, v) =>
        {
            var cells = v is not VbaObject && r.Plain(v) is "" && part != SeriesPart.Values ? null : r.CellsFor(D(o), v, part);
            r.EditChart(D(o), e => e.SetCells(Number(o), part, cells));
        },
    } : m;

    private static VbaArray Listed(VbaRunner r, VbaPart p, bool names)
    {
        var data = r.DataOf(p.Drawn);
        var s = data.Series.FirstOrDefault(x => x.Series.Index == p.Number) ?? throw new VbaError(424);
        object? One(int i) => names ? s.Series.CategoryXml is null ? (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) : i < s.Categories.Count && s.Categories.Values[i] is { IsNumber: true } v ? v.Number : data.CategoryText(s.Categories, i) : s.Values[i];
        return s.Values.Count > 0 ? VbaArray.Of([.. Enumerable.Range(0, s.Values.Count).Select(One)], 1) : throw new VbaError(1004);
    }

    /// <summary>Whether its colour is that of a line, not of a surface.</summary>
    private static bool IsOfLines(VbaRunner r, VbaPart p) => r.SeriesAt(p.Drawn, SeriesNumber(p)).Group is var g && (g.Kind is ChartKind.Line or ChartKind.Scatter || g is { Kind: ChartKind.Radar, IsFilled: false });

    // A point is told apart by both numbers in one: that of the series, and its own.
    private const int Wide = 1 << 20;

    private static int SeriesNumber(VbaPart p) => p.Number >= Wide ? p.Number / Wide - 1 : p.Number;

    private static int? PointNumber(VbaPart p) => p.Number >= Wide ? p.Number % Wide : null;

    private static VbaMember SeriesColor(string name, bool line, VbaType type = VbaType.Variant) => Property(name, (r, o) => (int)VbaRunner.FromColor(SeenColor(r, (VbaPart)o, line)), (r, o, v) => Paint(r, (VbaPart)o, line, VbaRunner.ToColor(r.Convert.ToInt(v))), type);

    private static Rgb SeenColor(VbaRunner r, VbaPart p, bool line)
    {
        CheckMarks(r, p, line);
        var (g, s) = r.SeriesAt(p.Drawn, SeriesNumber(p));
        return r.ChartOf(p.Drawn).ColorOf(g, s, PointNumber(p)) ?? throw VbaRunner.Unsupported("Format.ForeColor");
    }

    private static void Paint(VbaRunner r, VbaPart p, bool line, Rgb color)
    {
        CheckMarks(r, p, line);
        r.ChangeChart(p.Drawn, (s, n) => r.Editor.SetChartColor(s, n, SeriesNumber(p), PointNumber(p), color));
    }

    /// <summary>The surface of a line, or the edge of a column, is something this program does not colour by itself.</summary>
    private static void CheckMarks(VbaRunner r, VbaPart p, bool line)
    {
        if (IsOfLines(r, p) != line)
        {
            throw VbaRunner.Unsupported(line ? "Series.Format.Line" : "Series.Format.Fill");
        }
    }

    private static VbaMember[] OfMarks() =>
    [
        Get("Format", (_, o) => new VbaPart(ChartFormat!, D(o), Number(o)), gives: "ChartFormat"),
        Get("Interior", (_, o) => new VbaPart(ChartInterior!, D(o), Number(o)), gives: "?ChartInterior"),
        Get("Border", (_, o) => new VbaPart(ChartBorder!, D(o), Number(o)), gives: "?ChartBorder"),
        Picks(),
    ];

    public static readonly VbaClass Series = new VbaClass("Series").With(OfMarks()).With(
        OfSeries("Name", SeriesPart.Name, (r, p) => r.SeriesName(p.Drawn, p.Number)),
        OfSeries("Values", SeriesPart.Values, (r, p) => Listed(r, p, false)),
        OfSeries("XValues", SeriesPart.Along, (r, p) => Listed(r, p, true)),
        Get("Formula", (r, o) => r.SeriesFormula(D(o), Number(o)), VbaType.String),
        Property("ChartType", (r, o) => r.SeriesAt(D(o), Number(o)) is var (g, s) ? TypeOf(g, s) : 0, (r, o, v) =>
        {
            var (form, marks) = FormOf(r.Convert.ToInt(v));
            var (g, s) = r.SeriesAt(D(o), Number(o));
            if (TypeOf(g, s) == r.Convert.ToInt(v))
            {
                return;
            }
            if (form.Stacking != Stacking.None || form.Kind is not (ChartKind.Column or ChartKind.Bar or ChartKind.Line or ChartKind.Area))
            {
                throw VbaRunner.Unsupported("Series.ChartType");
            }
            r.ChangeChart(D(o), (sheet, d) => r.Editor.SetChartSeries(sheet, d, s.Index, form.Kind, IsSecond(r, D(o), g)));
            if (marks is { } m)
            {
                r.EditChart(D(o), e => e.SetMarks(m.Points, m.Lines, m.Bent, s.Index));
            }
        }, VbaType.Long),
        Property("AxisGroup", (r, o) => IsSecond(r, D(o), r.SeriesAt(D(o), Number(o)).Group) ? 2 : 1, (r, o, v) =>
        {
            var second = r.Convert.ToInt(v) switch { 1 => false, 2 => true, _ => throw new VbaError(1004) };
            var (g, s) = r.SeriesAt(D(o), Number(o));
            // The only one there is stays where it is, as in Excel.
            if (IsSecond(r, D(o), g) != second && r.SeriesOf(D(o)).Count > 1)
            {
                r.ChangeChart(D(o), (sheet, d) => r.Editor.SetChartSeries(sheet, d, s.Index, g.Kind, second));
            }
        }, VbaType.Long),
        Property("HasDataLabels", (r, o) => r.SeriesAt(D(o), Number(o)).Series.Labels is { IsEmpty: false }, (r, o, v) => r.EditChart(D(o), e => e.SetSeriesLabels(Number(o), r.Convert.ToBool(v))), VbaType.Boolean),
        Do("ApplyDataLabels Type?", (r, o, a) => r.EditChart(D(o), e => e.SetSeriesLabels(Number(o), Or(r, a[0], 2) switch { 2 => true, VbaConstants.None => false, _ => throw VbaRunner.Unsupported("ApplyDataLabels Type") }))),
        Get("Points", (_, o) => new VbaPart(Points!, D(o), Number(o)), gives: "Points"),
        Get("Trendlines", (_, o) => new VbaPart(Trendlines!, D(o), Number(o)), gives: "Trendlines"),
        Do("Delete", (r, o, _) => r.EditChart(D(o), e => e.RemoveSeries(Number(o)))));

    private static bool IsSecond(VbaRunner r, VbaDrawn d, ChartGroup g) => r.ChartOf(d) is var chart && chart.AxesOf(g) is var (_, value) && ChartEdit.AxesOf(chart) is (_, { } other) && other.Value.Id == value.Id;

    public static readonly VbaClass ChartFormat = new VbaClass("ChartFormat").With(
        Get("Fill", (_, o) => new VbaPart(ChartFill!, D(o), Number(o)), gives: "?ChartFill"), Get("Line", (_, o) => new VbaPart(ChartStroke!, D(o), Number(o)), gives: "?ChartStroke"));

    private static readonly VbaClass ChartFillColor = new VbaClass("ColorFormat").With(Colours((r, o) => SeenColor(r, (VbaPart)o, false), (r, o, c) => Paint(r, (VbaPart)o, false, c))).Stands("RGB");

    private static readonly VbaClass ChartStrokeColor = new VbaClass("ColorFormat").With(Colours((r, o) => SeenColor(r, (VbaPart)o, true), (r, o, c) => Paint(r, (VbaPart)o, true, c))).Stands("RGB");

    public static readonly VbaClass ChartFill = new VbaClass("FillFormat").With(Get("ForeColor", (_, o) => new VbaPart(ChartFillColor, D(o), Number(o)), gives: "?ChartFillColor"), Usual("Visible", -1, IsYes), Do("Solid", (_, _, _) => { }));

    public static readonly VbaClass ChartStroke = new VbaClass("LineFormat").With(Get("ForeColor", (_, o) => new VbaPart(ChartStrokeColor, D(o), Number(o)), gives: "?ChartStrokeColor"), Usual("Visible", -1, IsYes));

    public static readonly VbaClass ChartInterior = new VbaClass("Interior").With(SeriesColor("Color", false));

    public static readonly VbaClass ChartBorder = new VbaClass("Border").With(SeriesColor("Color", true));

    public static readonly VbaClass Points = new VbaClass("Points").With(
        Get("Count", (r, o) => r.DataOf(D(o)).Series.FirstOrDefault(s => s.Series.Index == Number(o))?.Values.Count ?? 0, VbaType.Long),
        Call("Item Index", (r, o, a) => r.Int(a[0]) is >= 1 and < Wide and var n && n <= (r.DataOf(D(o)).Series.FirstOrDefault(s => s.Series.Index == Number(o))?.Values.Count ?? 0) ? new VbaPart(Point!, D(o), (Number(o) + 1) * Wide + n - 1) : throw new VbaError(1004), gives: "Point"));

    public static readonly VbaClass Point = new VbaClass("Point").With(OfMarks());

    // ---- Lines that show where the values are going ----

    private static readonly (int Number, TrendKind Kind)[] Trends = [(-4132, TrendKind.Linear), (5, TrendKind.Exponential), (-4133, TrendKind.Logarithmic), (6, TrendKind.Average), (3, TrendKind.Polynomial), (4, TrendKind.Power)];

    private static ChartTrend? TrendOf(VbaRunner r, VbaObject o) => r.SeriesAt(D(o), Number(o)).Series.Trends is { Count: <= 1 } all ? all.Count == 1 ? all[0] : null : throw VbaRunner.Unsupported("Trendlines");

    private static void SetTrend(VbaRunner r, VbaObject o, ChartTrend? trend) => r.ChangeChart(D(o), (s, d) => r.Editor.SetChartTrend(s, d, Number(o), trend));

    public static readonly VbaClass Trendlines = new VbaClass("Trendlines").With(
        Get("Count", (r, o) => TrendOf(r, o) is null ? 0 : 1, VbaType.Long),
        Call("Item Index", (r, o, a) => r.Int(a[0]) == 1 && TrendOf(r, o) is not null ? new VbaPart(Trendline!, D(o), Number(o)) : throw new VbaError(1004), gives: "Trendline"),
        Call("Add Type? Order? Period? Forward? Backward? Intercept? DisplayEquation? DisplayRSquared? Name?", (r, o, a) =>
        {
            if (TrendOf(r, o) is not null)
            {
                throw VbaRunner.Unsupported("Trendlines.Add");
            }
            var type = Or(r, a[0], -4132);
            var kind = Trends.FirstOrDefault(t => t.Number == type) is { Number: not 0 } found ? found.Kind : throw new VbaError(1004);
            double Far(object? v) => IsLeft(v) ? 0 : r.Number(v) is >= 0 and <= 10_000 and var n ? n : throw new VbaError(1004);
            SetTrend(r, o, new ChartTrend(kind)
            {
                Order = Or(r, a[1], 2) is >= 2 and <= 6 and var order ? order : throw new VbaError(1004), Period = Or(r, a[2], 2) is >= 2 and <= 255 and var period ? period : throw new VbaError(1004), Forward = Far(a[3]), Backward = Far(a[4]),
                Intercept = IsLeft(a[5]) ? null : r.Number(a[5]), ShowsEquation = OrNo(r, a[6]), ShowsFit = OrNo(r, a[7]), Name = IsLeft(a[8]) ? null : Words(r, r.Plain(a[8])),
            });
            return new VbaPart(Trendline!, D(o), Number(o));
        }, gives: "Trendline"));

    private static ChartTrend There(VbaRunner r, VbaObject o) => TrendOf(r, o) ?? throw new VbaError(424);

    public static readonly VbaClass Trendline = new VbaClass("Trendline").With(
        Property("Type", (r, o) => Trends.First(t => t.Kind == There(r, o).Kind).Number, (r, o, v) => SetTrend(r, o, r.Convert.ToInt(v) is var n && Trends.FirstOrDefault(t => t.Number == n) is { Number: not 0 } t ? There(r, o) with { Kind = t.Kind } : throw new VbaError(1004)), VbaType.Long),
        Property("DisplayEquation", (r, o) => There(r, o).ShowsEquation, (r, o, v) => SetTrend(r, o, There(r, o) with { ShowsEquation = r.Convert.ToBool(v) }), VbaType.Boolean),
        Property("DisplayRSquared", (r, o) => There(r, o).ShowsFit, (r, o, v) => SetTrend(r, o, There(r, o) with { ShowsFit = r.Convert.ToBool(v) }), VbaType.Boolean),
        Do("Delete", (r, o, _) => SetTrend(r, o, There(r, o) is not null ? null : null)));
}
