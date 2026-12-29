// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Charts;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Vba.Run;

/// <summary>Charts, for macros. Their data are cells of the same workbook or numbers the macro writes down; no other file, no picture of a chart written anywhere.</summary>
public sealed partial class VbaRunner
{
    /// <summary>Excel refuses the same, with a number of its own.</summary>
    private static bool IsAboutChart(EditRefusedException e) => e.Key.Split('.') is ["refused", var what] && what.StartsWith("chart", StringComparison.Ordinal);

    /// <summary>Written down in a chart instead of being taken from cells, a series has no more values than these.</summary>
    private const int MostWritten = 1_000;

    private (object? Package, Drawing? Drawing, Chart? Chart) _chart;

    internal Chart ChartOf(VbaDrawn d)
    {
        var now = d.Now;
        if (_chart.Chart is null || !ReferenceEquals(_chart.Package, d.Sheet.Book.Package) || !ReferenceEquals(_chart.Drawing, now) || d.Sheet.Book.Calculator is null)
        {
            WorkGuard.Tick(200);
            _chart = (d.Sheet.Book.Package, now, Chart.Of(d.Sheet, now) ?? throw Unsupported("Chart (3D)"));
        }
        return _chart.Chart;
    }

    /// <summary>What it shows, with the numbers as they are in the cells now.</summary>
    internal ChartData DataOf(VbaDrawn d)
    {
        InBook(d.Sheet, Refresh);
        var chart = ChartOf(d);
        WorkGuard.Tick(500);
        return ChartData.Of(chart, d.Sheet);
    }

    internal void EditChart(VbaDrawn d, Action<ChartEdit> change)
    {
        if (ChartOf(d) is { IsTied: true })
        {
            throw Unsupported("PivotChart.SeriesCollection");
        }
        Editor.EditChart(d.Sheet, d.Now, change);
        Touch(d.Sheet, Area.Of(0, 0));
    }

    internal void ChangeChart(VbaDrawn d, Action<Sheet, Drawing> change)
    {
        change(d.Sheet, d.Now);
        Touch(d.Sheet, Area.Of(0, 0));
    }

    // ---- New ones ----

    /// <summary>"ChartObjects.Add": a frame of this size with nothing in it. "Shapes.AddChart2": what is selected is in it already, with a heading and a list of the series.</summary>
    internal VbaDrawn AddChart(Sheet sheet, int? type, object? left, object? top, object? width, object? height, bool filled)
    {
        CheckRoom(sheet);
        var (form, marks) = VbaClasses.FormOf(type ?? 51);
        if (form.IsNewer || form.Kind is ChartKind.Stock or ChartKind.Bubble || form.IsSurface)
        {
            // They cannot be empty, and Excel does not let macros give them their cells afterwards either.
            throw Unsupported("AddChart2 " + type);
        }
        var active = SelectionOn(sheet);
        ChartSource? source = null;
        if (filled)
        {
            Refresh();
            try
            {
                source = Editor.ChartSourceFor(sheet, active.Cells.Areas);
            }
            catch (EditRefusedException e) when (IsAboutChart(e))
            {
                // Nothing there that could be shown: it stays empty.
            }
        }
        double Said(object? v, double usual) => v is VbaMissing ? usual : Number(v);
        var (x, y) = source is null ? CornerOf(sheet, active.Active.Area.Row1, active.Active.Area.Col1) : CornerOf(sheet, source.Around.Row1, source.Around.Col2 + 1) is var beside ? (beside.X + 12, beside.Y) : default;
        var place = PlaceOf(sheet, Said(left, x), Said(top, y), Said(width, 360), Said(height, 216));
        VbaDrawn made;
        if (source is null)
        {
            made = Made(sheet, Editor.AddEmptyChart(sheet, form, place), VbaClasses.ChartObject);
        }
        else
        {
            var one = source.SeriesFor(form.Kind).Count == 1;
            made = Made(sheet, Editor.AddChart(sheet, form, source, one ? null : Heading, place), VbaClasses.ChartObject);
            EditChart(made, e =>
            {
                e.SetLabels(false);
                e.SetLegend(one && !form.IsRound ? null : Side.Bottom);
            });
        }
        if (marks is { } m)
        {
            EditChart(made, e => e.SetMarks(m.Points, m.Lines, m.Bent));
        }
        return made;
    }

    /// <summary>What stands over a chart until somebody writes something else.</summary>
    internal string Heading => IsHungarian ? "Diagramcím" : "Chart Title";

    internal void SetChartType(VbaDrawn d, int type)
    {
        var (form, marks) = VbaClasses.FormOf(type);
        if (SeriesOf(d).Count == 0)
        {
            if (form.IsNewer || form.Kind is ChartKind.Bubble)
            {
                throw Unsupported("ChartType = " + Whole(type));
            }
            EditChart(d, e => e.SetForm(form));
        }
        else
        {
            ChangeChart(d, (s, now) => Editor.SetChartForm(s, now, form));
        }
        if (marks is { } m && !ChartOf(d).IsTied)
        {
            EditChart(d, e => e.SetMarks(m.Points, m.Lines, m.Bent));
        }
    }

    /// <summary>The kind of a chart that has no series yet.</summary>
    internal int EmptyType(VbaDrawn d) => VbaClasses.TypeOf(ChartOf(d).Groups[0], EmptyMarks(d));

    private static (bool Points, bool Lines, bool Bent) EmptyMarks(VbaDrawn d) => Chart.Space(d.Sheet.Book.Package!, d.Now.ChartPart!) is { } space ? new ChartEdit(space, d.Sheet).EmptyMarks : throw new VbaError(424);

    /// <summary>"SetSourceData": which rows and columns are headings is seen from what is in them, as everywhere in this program.</summary>
    internal void SetSource(VbaDrawn d, VbaRange cells, int? by)
    {
        if (cells.On != d.On)
        {
            throw new VbaError(1004);
        }
        Refresh();
        ChartSource source;
        try
        {
            source = Editor.ChartSourceFor(cells.Sheet, cells.Areas);
        }
        catch (EditRefusedException e) when (IsAboutChart(e))
        {
            throw new VbaError(1004);
        }
        source = by switch { null => source, 1 => source with { InRows = true }, 2 => source with { InRows = false }, _ => throw new VbaError(1004) };
        var marks = SeriesOf(d).Count == 0 ? EmptyMarks(d) : ((bool, bool, bool)?)null;
        ChangeChart(d, (s, now) => Editor.SetChartSource(s, now, source));
        if (marks is var (points, lines, bent))
        {
            EditChart(d, e => e.SetMarks(points, lines, bent));
        }
    }

    // ---- Series ----

    /// <summary>All of them, in the order in which they are drawn and listed.</summary>
    internal List<(ChartGroup Group, ChartSeries Series)> SeriesOf(VbaDrawn d) =>
        [.. ChartOf(d).Groups.SelectMany(g => g.Series.Select(s => (Group: g, Series: s))).OrderBy(x => int.TryParse((string?)x.Series.Xml.Elements().FirstOrDefault(e => e.Name.LocalName == "order")?.Attribute("val"), out var o) ? o : x.Series.Index)];

    internal (ChartGroup Group, ChartSeries Series) SeriesAt(VbaDrawn d, int index) => SeriesOf(d).Find(s => s.Series.Index == index) is { Series: not null } found ? found : throw new VbaError(424);

    /// <summary>What a part of a series is taken from: cells, the address of cells as a text, or a list of values.</summary>
    internal SeriesCells CellsFor(VbaDrawn d, object? value, SeriesPart part)
    {
        VbaRange? cells = value as VbaRange;
        if (cells is null && Plain(value) is string text && text.StartsWith('=') && text.Length < 1000)
        {
            // Read like any address a macro names: nothing outside of the workbook, no formula.
            cells = RangeOf(text[1..], Active);
        }
        if (cells is not null)
        {
            if (cells.On != d.On || cells.Areas.Count > 50 || part == SeriesPart.Name && !cells.Area.IsSingle)
            {
                throw new VbaError(1004);
            }
            InBook(cells.Sheet, Refresh);
            var prefix = Printer.SheetPrefix(new SheetSpec(cells.Sheet.Name));
            var formula = cells.Areas.Count == 1 ? prefix + A1.AbsRange(cells.Area) : "(" + string.Join(",", cells.Areas.Select(a => prefix + A1.AbsRange(a))) + ")";
            var isText = part == SeriesPart.Name || part == SeriesPart.Along && cells.Areas.Select(a => a.Intersect(cells.Sheet.UsedArea)).OfType<Area>().SelectMany(a => cells.Sheet.Book.Calculator.ValuesIn(cells.Sheet, a)).Take(1000).Any(v => v.Value.IsText);
            return new SeriesCells(formula, null, isText, part == SeriesPart.Along && cells.Areas.Count == 1 ? Math.Min(cells.Area.Rows, cells.Area.Cols) : 1);
        }
        var plain = Plain(value);
        if (part == SeriesPart.Name)
        {
            return new SeriesCells(null, [Convert.ToText(plain) is { Length: <= 255 } name ? name : throw new VbaError(1004)], true);
        }
        if (plain is not VbaArray { Bounds.Length: 1, Data.Length: > 0 and <= MostWritten } list)
        {
            throw new VbaError(1004);
        }
        List<CellValue> all = [.. Enumerable.Range(0, list.Data.Length).Select(i => ToCell(list.At(i)).Value)];
        if (all.Sum(v => v.IsText ? v.Text.Length : 10) > 8_000 || all.Exists(v => v.IsError) || part == SeriesPart.Values && all.Exists(v => v.IsText))
        {
            throw new VbaError(1004);
        }
        return new SeriesCells(null, all, part == SeriesPart.Along && all.Exists(v => v.IsText));
    }

    /// <summary>"=SERIES(name, names of the points, values, order)", as Excel writes it.</summary>
    internal string SeriesFormula(VbaDrawn d, int index)
    {
        var (_, s) = SeriesAt(d, index);
        string Part(System.Xml.Linq.XElement? holder, bool name)
        {
            if (holder is null)
            {
                return "";
            }
            if (holder.Descendants().FirstOrDefault(e => e.Name.LocalName == "f") is { } f)
            {
                return f.Value;
            }
            var all = holder.Descendants().Where(e => e.Name.LocalName == "v").Select(e => e.Value).ToList();
            var isText = name || holder.Descendants().Any(e => e.Name.LocalName == "strLit");
            var said = all.Select(v => isText ? "\"" + v.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : v);
            return name ? string.Concat(said) : "{" + string.Join(",", said) + "}";
        }
        return $"=SERIES({Part(s.NameXml, true)},{Part(s.CategoryXml, false)},{Part(s.ValueXml, false)},{SeriesOf(d).FindIndex(x => x.Series.Index == index) + 1})";
    }

    internal string SeriesName(VbaDrawn d, int index) => DataOf(d).Series.FirstOrDefault(s => s.Series.Index == index) is { HasName: true } s ? s.Name : (IsHungarian ? "Adatsor" : "Series") + (SeriesOf(d).FindIndex(x => x.Series.Index == index) + 1);
}
