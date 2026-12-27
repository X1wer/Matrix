// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Xml.Linq;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Charts;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Editing;

/// <summary>
/// Making charts and changing them. The description of a chart is a part of its own in the file; an edit changes a copy
/// of it (see <see cref="ChartEdit"/>), so everything this program does not know stays in it, and undoing needs nothing else.
/// </summary>
public sealed partial class Editor
{
    private const string ChartType = "application/vnd.openxmlformats-officedocument.drawingml.chart+xml";
    private const string NewerChartType = "application/vnd.ms-office.chartex+xml";
    private const string NewerChartRel = "http://schemas.microsoft.com/office/2014/relationships/chartEx";

    /// <summary>To find out what a column holds, no more rows are looked at than this.</summary>
    private const int LookedAt = 1000;

    // ---- Which cells ----

    /// <summary>
    /// Finds out what a chart of the selected cells would show: which rows are headings, which columns are names, and
    /// whether the series go down or across. A single cell stands for the list around it.
    /// </summary>
    public ChartSource ChartSourceFor(Sheet sheet, IReadOnlyList<Area> selection)
    {
        if (!sheet.IsWorksheet)
        {
            throw new EditRefusedException("refused.notWorksheet");
        }
        var whole = selection is [var only] && (only.IsSingle || sheet.MergeAt(only.Row1, only.Col1) == only);
        var used = sheet.UsedArea;
        List<Area> areas = [.. selection.Select(a => whole ? ListRegion(sheet, a) : a.Intersect(used)).OfType<Area>().Distinct()];
        if (areas.Count == 0)
        {
            throw new EditRefusedException("refused.chartEmpty");
        }
        if (!(areas.All(a => a.Row1 == areas[0].Row1 && a.Row2 == areas[0].Row2) || areas.All(a => a.Col1 == areas[0].Col1 && a.Col2 == areas[0].Col2)))
        {
            throw new EditRefusedException("refused.chartAreas");
        }
        List<int> rows = [.. areas.SelectMany(a => Enumerable.Range(a.Row1, a.Rows)).Distinct().Order()], cols = [.. areas.SelectMany(a => Enumerable.Range(a.Col1, a.Cols)).Distinct().Order()];
        cols.RemoveAll(c => sheet.ColumnAt(c) is { Hidden: true });
        return Sorted(sheet, rows, cols, whole) ?? throw new EditRefusedException("refused.chartEmpty");
    }

    private ChartSource? Sorted(Sheet sheet, List<int> rows, List<int> cols, bool whole)
    {
        CellValue V(int row, int col) => sheet.ValueAt(row, col);
        bool Date(int row, int col) => V(row, col).IsNumber && NumberFormat.For(Book.Styles[sheet.StyleAt(row, col)].Format).IsDate;
        bool Plain(int row, int col) => V(row, col).IsNumber && !Date(row, col);
        bool Year(int row, int col) => V(row, col) is { IsNumber: true, Number: >= 1900 and <= 2100 and var n } && n == Math.Floor(n);
        bool Filled(int row, int col) => !(V(row, col) is var v && (v.IsEmpty || v.IsText && v.Text.Trim().Length == 0));

        // Free edges say nothing, and a free column has nothing to draw.
        while (rows.Count > 0 && !cols.Exists(c => Filled(rows[0], c)))
        {
            rows.RemoveAt(0);
        }
        while (rows.Count > 0 && !cols.Exists(c => Filled(rows[^1], c)))
        {
            rows.RemoveAt(rows.Count - 1);
        }
        cols.RemoveAll(c => !rows.Exists(r => Filled(r, c)));
        var caption = "";
        while (rows.Count > 2 && cols.Count > 1 && cols.Count(c => Filled(rows[0], c)) == 1 && Filled(rows[0], cols[0]) && V(rows[0], cols[0]) is { IsText: true } text && cols.Count(c => Filled(rows[1], c)) != 0)
        {
            // A text alone above the list names all of it.
            caption = text.Text.Trim();
            rows.RemoveAt(0);
            while (rows.Count > 1 && !cols.Exists(c => Filled(rows[0], c)))
            {
                rows.RemoveAt(0);
            }
        }
        if (rows.Count == 0 || cols.Count == 0)
        {
            return null;
        }

        // Headings: rows of texts at the top, or of dates or years above numbers of another sort.
        bool IsHeading(int i)
        {
            var filled = cols.Where(c => Filled(rows[i], c)).ToList();
            if (filled.Count == 0)
            {
                return false;
            }
            if (filled.TrueForAll(c => V(rows[i], c).IsText))
            {
                return true;
            }
            var numbers = filled.Where(c => V(rows[i], c).IsNumber).ToList();
            return (!Filled(rows[i], cols[0]) || V(rows[i], cols[0]).IsText) && filled.TrueForAll(c => V(rows[i], c).IsText || numbers.Contains(c))
                && (numbers.TrueForAll(c => Date(rows[i], c)) && numbers.Exists(c => !Date(rows[i + 1], c)) || numbers.TrueForAll(c => Year(rows[i], c) && !Date(rows[i], c)) && numbers.Exists(c => !Year(rows[i + 1], c)));
        }
        var top = 0;
        while (top < Math.Min(3, rows.Count - 1) && IsHeading(top))
        {
            top++;
        }
        var data = rows.Skip(top).Take(LookedAt).ToList();

        // Names: columns of texts or dates at the left; years and running numbers when there is something else to draw.
        bool HasPlain(int c) => data.Exists(r => Plain(r, c));
        bool Counts(int c) => c == cols[0] && data.TrueForAll(r => Plain(r, c)) && (data.TrueForAll(r => Year(r, c)) || data.Count > 1 && V(data[0], c).Number is 0 or 1 && data.Zip(data.Skip(1)).All(p => V(p.Second, c).Number == V(p.First, c).Number + 1));
        var numeric = cols.Where(HasPlain).ToList();
        var left = cols.TakeWhile(c => !HasPlain(c) || Counts(c) && (top > 0 || !Filled(rows[0], c)) && numeric.Count > 1 && numeric[^1] != c).ToList();
        if (left.Count == 0 && top > 0 && !Filled(rows[0], cols[0]) && numeric.Count > 1)
        {
            // Nothing is written above the names.
            left.Add(cols[0]);
        }
        var values = cols.Skip(left.Count).Where(HasPlain).ToList();
        if (values.Count == 0)
        {
            return null;
        }
        // Several columns of names are groups when the outer ones are written only once for each group; otherwise one is enough.
        if (left.Count > 1 && !(left.Count <= 3 && data.Exists(r => !Filled(r, left[0])) && data.TrueForAll(r => Filled(r, left[^1]))))
        {
            left = [left.Find(c => !HasPlain(c)) is var named && left.Exists(c => !HasPlain(c)) ? named : left[0]];
        }
        if (whole && left.Count > 0)
        {
            // The sum under a list is no more of it: beside it everything else would be small.
            bool Sums(CellValue v) => v.IsText && Closing.Contains(v.Text.Trim().TrimEnd(':', '.'));
            while (rows.Count > top + 1 && left.Exists(c => Sums(V(rows[^1], c))))
            {
                rows.RemoveAt(rows.Count - 1);
            }
            while (values.Count > 1 && Enumerable.Range(0, top).Any(i => Sums(V(rows[i], values[^1]))))
            {
                values.RemoveAt(values.Count - 1);
            }
        }
        var points = rows.Count - top;
        return new ChartSource(sheet, rows, [.. left, .. values], top, left.Count, values.Count > points) { Caption = caption };
    }

    /// <summary>
    /// Everything that could be drawn from the list a chart is made of: its series together with those of the list that
    /// have been left out, in the order in which they stand in the sheet.
    /// </summary>
    public ChartSource ChartChoices(ChartSource source)
    {
        try
        {
            var all = ChartSourceFor(source.Sheet, [Area.Of(source.InRows ? source.Lines[0] : source.Points[0], source.InRows ? source.Points[0] : source.Lines[0])]);
            all = all.InRows == source.InRows ? all : all.Turned;
            return !source.Points.Except(all.Points).Any() ? source.Only(source.Lines.Union(all.Lines).Order().Take(ChartSource.MaxSeries)) : source;
        }
        catch (EditRefusedException)
        {
            return source;
        }
    }

    private static void CheckSource(ChartSource source, ChartForm? form = null)
    {
        if (source.Lines.Count == 0 || source.Points.Count == 0)
        {
            throw new EditRefusedException("refused.chartEmpty");
        }
        if (form is { IsMixed: true } && source.Lines.Count < 2)
        {
            throw new EditRefusedException("refused.chartOneSeries");
        }
        if (source.Lines.Count > ChartSource.MaxSeries)
        {
            throw new EditRefusedException("refused.chartSeries", ChartSource.MaxSeries);
        }
        if (source.ValuesOf(source.Lines[0]).Length > 4000 || source.Categories?.Length > 4000)
        {
            throw new EditRefusedException("refused.chartAreas");
        }
    }

    // ---- A new one ----

    /// <summary>What a chart would look like before it is made; nothing is changed by it.</summary>
    /// <param name="sheet">The sheet it would be on.</param>
    /// <param name="form">Its kind.</param>
    /// <param name="source">Where its data are.</param>
    /// <param name="title">Its heading; empty for none, null for the name of its only series.</param>
    /// <param name="bare">Only the marks, for a very small picture.</param>
    public static Chart SketchChart(Sheet sheet, ChartForm form, ChartSource source, string? title, bool bare = false) => Chart.Read(MakeChart(sheet, form, source, title, bare), sheet.Book)!;

    private static XElement MakeChart(Sheet sheet, ChartForm form, ChartSource source, string? title, bool bare = false)
    {
        CheckSource(source);
        IChartEdit edit;
        if (form.IsNewer)
        {
            edit = NewerChartEdit.New(sheet, form, source, title);
        }
        else
        {
            var made = ChartEdit.New(sheet);
            made.Fill(form, source, title);
            edit = made;
        }
        if (bare)
        {
            edit.Strip();
        }
        return edit.Space;
    }

    /// <summary>Makes a chart and lays it on a sheet, over everything else.</summary>
    /// <returns>Which one it is among the drawings of the sheet.</returns>
    public int AddChart(Sheet sheet, ChartForm form, ChartSource source, string? title, DrawingPlace place)
    {
        CheckObjects(sheet);
        CheckSource(source, form);
        var space = MakeChart(sheet, form, source, title);
        using var note = Note(sheet, [], () => new ChartStep(form, ChartCells.Of(source), title, place, ""));
        var index = AddDrawing("undo.addChart", sheet, place, (package, part, number) => ChartFrame(package, part, space, new XElement(Xdr + "cNvPr", new XAttribute("id", number), new XAttribute("name", (Hungarian ? "Diagram " : "Chart ") + (number - 1))), place.Size));
        note?.Add<ChartStep>(s => s with { Made = Drawing.Of(sheet).FirstOrDefault(d => d.Index == index)?.Name ?? "" });
        return index;
    }

    /// <summary>Puts the description of a chart into the package, and gives what stands for it among the drawings.</summary>
    /// <param name="package">The package; it is changed.</param>
    /// <param name="part">The part of the drawings.</param>
    /// <param name="space">The description.</param>
    /// <param name="about">Its number, name and words.</param>
    /// <param name="size">Its size, for programs that do not know charts of the newer kind.</param>
    private XElement ChartFrame(OoxmlPackage package, string part, XElement space, XElement about, (double X, double Y) size)
    {
        var isNewer = space.Name.Namespace == Chart.Newer;
        var chart = package.FreeName(isNewer ? "xl/charts/chartEx{0}.xml" : "xl/charts/chart{0}.xml");
        package.Set(chart, space, isNewer ? NewerChartType : ChartType);
        foreach (var (pattern, type, rel, make) in isNewer ? NewerChartEdit.Beside : [])
        {
            var beside = package.FreeName(pattern);
            package.Set(beside, make(), type);
            package.AddRel(chart, rel, beside);
        }
        var link = package.AddRel(part, isNewer ? NewerChartRel : Office + "chart", chart);
        return ChartFrame(link, space.Name.Namespace, about, size);
    }

    private XElement ChartFrame(string link, XNamespace kind, XElement about, (double X, double Y) size)
    {
        var isNewer = kind == Chart.Newer;
        var frame = new XElement(Xdr + "graphicFrame", new XAttribute("macro", ""),
            new XElement(Xdr + "nvGraphicFramePr", about, new XElement(Xdr + "cNvGraphicFramePr")),
            new XElement(Xdr + "xfrm", new XElement(Dml + "off", new XAttribute("x", 0), new XAttribute("y", 0)), new XElement(Dml + "ext", new XAttribute("cx", 0), new XAttribute("cy", 0))),
            new XElement(Dml + "graphic", new XElement(Dml + "graphicData", new XAttribute("uri", kind.NamespaceName),
                new XElement(kind + "chart", new XAttribute(XNamespace.Xmlns + (isNewer ? "cx" : "c"), kind), new XAttribute(XNamespace.Xmlns + "r", Sheet.RelNs), new XAttribute(Sheet.RelNs + "id", link)))));
        if (!isNewer)
        {
            return frame;
        }
        // Programs older than these charts show a box with a few words instead, as Excel has it.
        return new XElement(Mc + "AlternateContent", new XAttribute(XNamespace.Xmlns + "mc", Mc),
            new XElement(Mc + "Choice", new XAttribute(XNamespace.Xmlns + "cx1", "http://schemas.microsoft.com/office/drawing/2015/9/8/chartex"), new XAttribute("Requires", "cx1"), frame),
            new XElement(Mc + "Fallback", new XElement(Xdr + "sp", new XAttribute("macro", ""), new XAttribute("textlink", ""),
                new XElement(Xdr + "nvSpPr", new XElement(Xdr + "cNvPr", new XAttribute("id", 0), new XAttribute("name", "")), new XElement(Xdr + "cNvSpPr", new XElement(Dml + "spLocks", new XAttribute("noTextEdit", 1)))),
                new XElement(Xdr + "spPr",
                    new XElement(Dml + "xfrm", new XElement(Dml + "off", new XAttribute("x", 0), new XAttribute("y", 0)), new XElement(Dml + "ext", new XAttribute("cx", Emu(size.X)), new XAttribute("cy", Emu(size.Y)))),
                    new XElement(Dml + "prstGeom", new XAttribute("prst", "rect"), new XElement(Dml + "avLst")), new XElement(Dml + "solidFill", new XElement(Dml + "prstClr", new XAttribute("val", "white"))),
                    new XElement(Dml + "ln", new XAttribute("w", 9525), new XElement(Dml + "solidFill", new XElement(Dml + "prstClr", new XAttribute("val", "gray"))))),
                new XElement(Xdr + "txBody", new XElement(Dml + "bodyPr", new XAttribute("vertOverflow", "clip"), new XAttribute("horzOverflow", "clip")), new XElement(Dml + "lstStyle"),
                    new XElement(Dml + "p", new XElement(Dml + "r", new XElement(Dml + "rPr", new XAttribute("lang", Book.Culture.Name), new XAttribute("sz", 1100)), new XElement(Dml + "t", Hungarian ? "Ezt a diagramot az Excel 2016 és az újabbak mutatják." : "Excel 2016 and newer show this chart.")))))));
    }

    // ---- Changing one ----

    private static IChartEdit EditOf(XElement space, Sheet sheet) => space.Name.Namespace == Chart.Newer ? new NewerChartEdit(space, sheet) : new ChartEdit(space, sheet);

    /// <summary>Changes one property of a chart; every other part of the file stays as it is.</summary>
    private void ChangeChart(string name, Sheet sheet, Drawing drawing, Action<IChartEdit> change, Func<string, MacroStep> step)
    {
        using var note = Note(sheet, drawing, step);
        CheckChart(sheet);
        if (drawing.ChartPart is not { } part || Book.Package is not { } old || Chart.Space(old, part) is not { } space || Chart.Read(space, Book) is null)
        {
            throw new EditRefusedException("refused.chartKind");
        }
        var before = new XElement(space);
        change(EditOf(space, sheet));
        if (XNode.DeepEquals(before, space))
        {
            note?.Keep();
            return;
        }
        Do(name, sheet, Area.Of(drawing.From.Row, drawing.From.Col), () =>
        {
            var package = Book.Package!.Clone();
            package.Set(part, space);
            Book.SetPackage(package);
        }, drawing);
    }

    /// <summary>A chart may have a sheet of its own; it is protected like the others.</summary>
    private void CheckChart(Sheet sheet)
    {
        if (sheet.IsWorksheet)
        {
            CheckObjects(sheet);
        }
        else if (sheet.Element("sheetProtection") is { } p && (Sheet.Flag(p, "content", false) || Sheet.Flag(p, "objects", false)))
        {
            throw Shut(sheet);
        }
    }

    private static int AxisAt(Sheet sheet, Drawing drawing, string axis) => Math.Max(0, Chart.Of(sheet, drawing)?.Axes.ToList().FindIndex(a => a.Id == axis) ?? 0);

    /// <summary>What a chart would look like in another form; null when it cannot be changed.</summary>
    public static Chart? SketchChart(Sheet sheet, Drawing drawing, ChartForm form, bool bare = false)
    {
        if (drawing.ChartPart is not { } part || sheet.Book.Package is not { } package || Chart.Space(package, part) is not { } space || Chart.Read(space, sheet.Book) is not { } chart)
        {
            return null;
        }
        if (chart.IsNewer || form.IsNewer)
        {
            // It would be made anew from its cells.
            return ChartSource.Of(chart, sheet) is { } source ? SketchChart(sheet, form, source, "", bare) : null;
        }
        var edit = new ChartEdit(space, sheet);
        edit.SetForm(form);
        if (bare)
        {
            edit.Strip();
        }
        return Chart.Read(space, sheet.Book);
    }

    public void SetChartForm(Sheet sheet, Drawing drawing, ChartForm form)
    {
        var chart = Chart.Of(sheet, drawing);
        if (form.IsMixed && chart is not null && chart.Groups.Sum(g => g.Series.Count) < 2)
        {
            throw new EditRefusedException("refused.chartOneSeries");
        }
        if (chart is null || !chart.IsNewer && !form.IsNewer)
        {
            ChangeChart("undo.chartForm", sheet, drawing, e => ((ChartEdit)e).SetForm(form), n => new ChartFormStep(n, form));
        }
        else if (ChartForm.Of(chart) != form)
        {
            RemakeChart(sheet, drawing, chart, form);
        }
    }

    /// <summary>
    /// Between the older and the newer kinds there is nothing to be changed over: a new chart takes the place of the one before,
    /// with its cells, heading, name and place.
    /// </summary>
    private void RemakeChart(Sheet sheet, Drawing drawing, Chart chart, ChartForm form)
    {
        if (!sheet.IsWorksheet)
        {
            // Excel has none of the newer charts on a sheet of its own.
            throw new EditRefusedException("refused.chartOwnSheet");
        }
        var source = ChartSource.Of(chart, sheet) ?? throw new EditRefusedException("refused.chartPlaces");
        CheckSource(source, form);
        using var note = Note(sheet, drawing, n => new ChartFormStep(n, form));
        var data = ChartData.Of(chart, sheet);
        // A heading that is only the name of the series stays with it.
        var title = data.Series is [{ HasName: true } one, ..] && one.Name == data.Title && source.SeriesFor(form.Kind).Count == 1 ? null : data.Title;
        var space = MakeChart(sheet, form, source, title);
        ChangeDrawing("undo.chartForm", sheet, drawing, Area.Of(drawing.From.Row, drawing.From.Col), (anchor, root, package, part) =>
        {
            var old = Drawing.Content(anchor)!;
            var about = new XElement(old.Descendants().First(e => e.Name.LocalName == "cNvPr"));
            // Newer files wrap it together with what older programs show instead.
            var whole = old.AncestorsAndSelf().TakeWhile(e => e != anchor).Last();
            var frame = ChartFrame(package, part, space, about, drawing.Size);
            Rename(frame, anchor.Name.Namespace);
            whole.ReplaceWith(frame);
            package.Set(part, root);
            UnlinkUnused(package, part, whole, root);
        });
    }

    /// <summary>The marks of one series among columns, lines and areas, and whether it has an axis of its own at the right side.</summary>
    /// <param name="sheet">The sheet.</param>
    /// <param name="drawing">The chart.</param>
    /// <param name="series">The number the series has in the file.</param>
    /// <param name="kind">Columns, a line or an area.</param>
    /// <param name="second">The axis at the right side.</param>
    public void SetChartSeries(Sheet sheet, Drawing drawing, int series, ChartKind kind, bool second)
    {
        if (kind is not (ChartKind.Column or ChartKind.Line or ChartKind.Area) || Chart.Of(sheet, drawing) is { } chart && !ChartEdit.CanMix(chart))
        {
            throw new EditRefusedException("refused.chartMix");
        }
        ChangeChart("undo.chartSeries", sheet, drawing, e => ((ChartEdit)e).SetSeries(series, kind, second), n => new ChartSeriesStep(n, series, kind, second));
    }

    /// <summary>A line that shows where the values of a series are going; null for none.</summary>
    public void SetChartTrend(Sheet sheet, Drawing drawing, int series, ChartTrend? trend)
    {
        if (trend is not null && Chart.Of(sheet, drawing) is { } chart && (chart.IsNewer || chart.Groups.FirstOrDefault(g => g.Series.Any(s => s.Index == series)) is { CanHaveTrend: false }))
        {
            throw new EditRefusedException("refused.chartTrend");
        }
        ChangeChart("undo.chartTrend", sheet, drawing, e => (e as ChartEdit)?.SetTrend(series, trend), n => new ChartTrendStep(n, series, trend is null ? null : TrendLook.Of(trend)));
    }

    /// <summary>The steps of a histogram.</summary>
    public void SetChartBins(Sheet sheet, Drawing drawing, ChartBins bins)
    {
        if (bins.Width <= 0 || bins.Count is < 1 or > ChartSteps.Most || bins.Under >= bins.Over)
        {
            throw new EditRefusedException(bins.Under >= bins.Over ? "refused.chartLimits" : "refused.chartBins", ChartSteps.Most);
        }
        ChangeChart("undo.chartBins", sheet, drawing, e => (e as NewerChartEdit)?.SetBins(bins), n => new ChartBinsStep(n, bins.Width, bins.Count, bins.Under, bins.Over));
    }

    /// <summary>The bars of a waterfall that are sums, standing on the ground.</summary>
    public void SetChartTotals(Sheet sheet, Drawing drawing, IReadOnlySet<int> points) =>
        ChangeChart("undo.chartTotals", sheet, drawing, e => (e as NewerChartEdit)?.SetTotals(points), n => new ChartTotalsStep(n, [.. points.Order()]));

    public void SetChartSource(Sheet sheet, Drawing drawing, ChartSource source)
    {
        CheckSource(source);
        ChangeChart("undo.chartData", sheet, drawing, e => e.SetSource(source), n => new ChartDataStep(n, ChartCells.Of(source)));
    }

    /// <summary>The heading; empty for none.</summary>
    public void SetChartTitle(Sheet sheet, Drawing drawing, string title) => ChangeChart("undo.chartTitle", sheet, drawing, e => e.SetTitle(title), n => new ChartTitleStep(n, title));

    /// <summary>The words along an axis; empty for none.</summary>
    public void SetChartAxisTitle(Sheet sheet, Drawing drawing, string axis, string title) => ChangeChart("undo.chartAxisTitle", sheet, drawing, e => e.SetAxisTitle(axis, title), n => new ChartAxisTitleStep(n, AxisAt(sheet, drawing, axis), title));

    /// <summary>Where the numbers of an axis begin and end; null leaves an end to the program.</summary>
    public void SetChartLimits(Sheet sheet, Drawing drawing, string axis, double? min, double? max)
    {
        if (min >= max)
        {
            throw new EditRefusedException("refused.chartLimits");
        }
        if ((min <= 0 || max <= 0) && Chart.Of(sheet, drawing)?.Axes.FirstOrDefault(a => a.Id == axis) is { LogBase: not null })
        {
            throw new EditRefusedException("refused.chartLog");
        }
        ChangeChart("undo.chartLimits", sheet, drawing, e => e.SetLimits(axis, min, max), n => new ChartLimitsStep(n, AxisAt(sheet, drawing, axis), min, max));
    }

    /// <summary>Where the list of the series stands; null for nowhere.</summary>
    public void SetChartLegend(Sheet sheet, Drawing drawing, Side? side) => ChangeChart("undo.chartLegend", sheet, drawing, e => e.SetLegend(side), n => new ChartLegendStep(n, side));

    /// <summary>Whether the values are written beside the marks.</summary>
    public void SetChartLabels(Sheet sheet, Drawing drawing, bool shown) => ChangeChart("undo.chartLabels", sheet, drawing, e => e.SetLabels(shown), n => new ChartLabelsStep(n, shown));

    /// <summary>The colour of a series, or of one of its points; null gives it back to the program.</summary>
    /// <param name="sheet">The sheet.</param>
    /// <param name="drawing">The chart.</param>
    /// <param name="series">The number the series has in the file.</param>
    /// <param name="point">Which point of it; null for all.</param>
    /// <param name="color">The colour.</param>
    public void SetChartColor(Sheet sheet, Drawing drawing, int series, int? point, Rgb? color) => ChangeChart("undo.chartColor", sheet, drawing, e => e.SetColor(series, point, color), n => new ChartColorStep(n, series, point, color));
}
