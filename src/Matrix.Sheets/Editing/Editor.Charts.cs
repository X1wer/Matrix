// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Xml.Linq;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Charts;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Formulas;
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
        List<int> levels = [.. left.Where(c => !HasPlain(c))];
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
        var found = new ChartSource(sheet, rows, [.. left, .. values], top, left.Count, values.Count > points) { Caption = caption, Levels = levels };
        // A few days of prices have more columns than rows, but their headings tell which way they go.
        return !found.IsOfPrices && found.Turned.IsOfPrices ? found.Turned : found;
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
        CheckForm(form, form is { Kind: ChartKind.Stock } ? source.Prices.Count : source.Lines.Count);
        if (source.Lines.Count > ChartSource.MaxSeries)
        {
            throw new EditRefusedException("refused.chartSeries", ChartSource.MaxSeries);
        }
        if (source.ValuesOf(source.Lines[0]).Length > 4000 || source.Categories?.Length > 4000)
        {
            throw new EditRefusedException("refused.chartAreas");
        }
    }

    /// <summary>Some kinds need more than one series.</summary>
    private static void CheckForm(ChartForm? form, int series)
    {
        if (form is { } f && series < f.Least)
        {
            throw new EditRefusedException(f.Kind == ChartKind.Stock ? "refused.chartStock" : f.IsSurface ? "refused.chartSurface" : f.Points == true ? "refused.chartOnePoint" : "refused.chartOneSeries");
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

    /// <summary>What a kind of chart looks like with made-up numbers: for one that needs more columns than there are.</summary>
    public static (Chart Chart, Sheet Sheet) ExampleChart(ChartForm form)
    {
        lock (Examples)
        {
            if (!Examples.TryGetValue(form, out var known))
            {
                var book = Workbook.Create(System.Globalization.CultureInfo.InvariantCulture, "A");
                var sheet = book.Sheets[0];
                double[,] prices = { { 5, 9, 4, 8 }, { 8, 10, 6, 7 }, { 7, 8, 3, 4 }, { 4, 9, 3, 8 }, { 8, 12, 7, 11 } };
                for (var r = 0; r < prices.GetLength(0); r++)
                {
                    for (var c = 0; c < prices.GetLength(1); c++)
                    {
                        sheet.Cells.Set(r, c, new Cell(prices[r, c]));
                    }
                }
                known = (SketchChart(sheet, form, new ChartSource(sheet, [0, 1, 2, 3, 4], [0, 1, 2, 3], 0, 0, false), "", bare: true), sheet);
                Examples[form] = known;
            }
            return known;
        }
    }

    private static readonly Dictionary<ChartForm, (Chart, Sheet)> Examples = [];

    private static XElement MakeChart(Sheet sheet, ChartForm form, ChartSource source, string? title, bool bare = false)
    {
        CheckSource(source, form);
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
            package.Set(beside, make(space), type);
            package.AddRel(chart, rel, beside);
        }
        var link = package.AddRel(part, isNewer ? NewerChartRel : Office + "chart", chart);
        return ChartFrame(link, space, about, size);
    }

    /// <summary>What a chart is called in the box that programs show which do not know it.</summary>
    private static (string Hungarian, string English) NameOfKind(XElement space) => (string?)space.Descendants().FirstOrDefault(e => e.Name.LocalName == "series")?.Attribute("layoutId") switch
    {
        "waterfall" => ("vízesésdiagram", "a waterfall chart"), "clusteredColumn" => ("hisztogram", "a histogram"), "paretoLine" => ("Pareto-diagram", "a Pareto chart"), "funnel" => ("tölcsérdiagram", "a funnel chart"),
        "treemap" => ("fatérkép", "a treemap"), "sunburst" => ("napkitörés-diagram", "a sunburst chart"), "boxWhisker" => ("dobozdiagram", "a box and whisker chart"), "regionMap" => ("térképdiagram", "a map chart"), _ => ("diagram", "a chart"),
    };

    private XElement ChartFrame(string link, XElement space, XElement about, (double X, double Y) size)
    {
        var kind = space.Name.Namespace;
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
        // Programs older than these charts show a box with a few words instead, as Excel has it. Funnels are a little younger than the others.
        var (needs, language) = space.Descendants().Any(e => (string?)e.Attribute("layoutId") == "funnel") ? ("cx2", "http://schemas.microsoft.com/office/drawing/2015/10/21/chartex") : ("cx1", "http://schemas.microsoft.com/office/drawing/2015/9/8/chartex");
        var (hungarian, english) = NameOfKind(space);
        var words = Hungarian ? $"Itt egy {hungarian} van. Ez a program nem tudja megmutatni, de a fájlban megmarad. Az Excel 2019 és az újabbak, valamint a Mátrix mutatja." : $"There is {english} here. This program cannot show it, but it stays in the file. Excel 2019 and newer show it, and so does Mátrix.";
        return new XElement(Mc + "AlternateContent", new XAttribute(XNamespace.Xmlns + "mc", Mc),
            new XElement(Mc + "Choice", new XAttribute(XNamespace.Xmlns + needs, language), new XAttribute("Requires", needs), frame),
            new XElement(Mc + "Fallback", new XElement(Xdr + "sp", new XAttribute("macro", ""), new XAttribute("textlink", ""),
                new XElement(Xdr + "nvSpPr", new XElement(Xdr + "cNvPr", new XAttribute("id", 0), new XAttribute("name", "")), new XElement(Xdr + "cNvSpPr", new XElement(Dml + "spLocks", new XAttribute("noTextEdit", 1)))),
                new XElement(Xdr + "spPr",
                    new XElement(Dml + "xfrm", new XElement(Dml + "off", new XAttribute("x", 0), new XAttribute("y", 0)), new XElement(Dml + "ext", new XAttribute("cx", Emu(size.X)), new XAttribute("cy", Emu(size.Y)))),
                    new XElement(Dml + "prstGeom", new XAttribute("prst", "rect"), new XElement(Dml + "avLst")), new XElement(Dml + "solidFill", new XElement(Dml + "prstClr", new XAttribute("val", "white"))),
                    new XElement(Dml + "ln", new XAttribute("w", 9525), new XElement(Dml + "solidFill", new XElement(Dml + "prstClr", new XAttribute("val", "gray"))))),
                new XElement(Xdr + "txBody", new XElement(Dml + "bodyPr", new XAttribute("vertOverflow", "clip"), new XAttribute("horzOverflow", "clip")), new XElement(Dml + "lstStyle"),
                    new XElement(Dml + "p", new XElement(Dml + "r", new XElement(Dml + "rPr", new XAttribute("lang", Book.Culture.Name), new XAttribute("sz", 1100)), new XElement(Dml + "t", words)))))));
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
        // One of a pivot table may have come with a file as it was before the table was refreshed.
        space = ChartEdit.Current(space, sheet);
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
            TellTable(package, space, sheet);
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

    /// <summary>The newer kinds of charts hold no copy of their numbers; before the sheet with their cells goes, they get one.</summary>
    private void RememberCharts(Sheet gone)
    {
        OoxmlPackage? package = null;
        foreach (var sheet in Book.Sheets.Where(s => s != gone))
        {
            foreach (var part in Drawing.Of(sheet).Select(d => d.ChartPart).OfType<string>())
            {
                if (Chart.Space(package ?? Book.Package!, part) is { } space && space.Name.Namespace == Chart.Newer && Chart.Read(space, Book) is { } chart && chart.Groups.SelectMany(g => g.Series).Any(s => ChartSource.AreasOf(s.ValueXml, sheet) is var (on, _) && on == gone))
                {
                    space = new XElement(space);
                    NewerChartEdit.Remember(space, sheet, chart.VisibleOnly);
                    (package ??= Book.Package!.Clone()).Set(part, space);
                }
            }
        }
        if (package is not null)
        {
            Book.SetPackage(package);
        }
    }

    private static int AxisAt(Sheet sheet, Drawing drawing, string axis) => Math.Max(0, Chart.Of(sheet, drawing)?.Axes.ToList().FindIndex(a => a.Id == axis) ?? 0);

    /// <summary>What a chart would look like in another form; null when it cannot be changed.</summary>
    public static Chart? SketchChart(Sheet sheet, Drawing drawing, ChartForm form, bool bare = false)
    {
        if (drawing.ChartPart is not { } part || sheet.Book.Package is not { } package || Chart.Space(package, part) is not { } space || Chart.Read(space, sheet.Book) is not { } chart || chart.IsTied && !CanShowPivot(form))
        {
            return null;
        }
        space = ChartEdit.Current(space, sheet);
        if (form.Kind == ChartKind.Stock && (ChartSource.Of(chart, sheet) is not { } cells || cells.Prices.Count < 3))
        {
            return null;
        }
        if (chart.IsNewer || form.IsNewer)
        {
            // It would be made anew from its cells.
            return ChartSource.Of(chart, sheet) is { } source && source.Lines.Count >= form.Least ? SketchChart(sheet, form, source, "", bare) : null;
        }
        if (chart.Groups.Sum(g => g.Series.Count) < form.Least)
        {
            return null;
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
        if (chart is { IsTied: true })
        {
            CheckPivotForm(form, chart.Groups.Sum(g => g.Series.Count));
        }
        if (chart is not null)
        {
            CheckForm(form, chart.Groups.Sum(g => g.Series.Count) is var series && chart.IsNewer && ChartSource.Of(chart, sheet) is { } cells ? cells.Lines.Count : series);
            if (form.Kind == ChartKind.Stock && ChartForm.Of(chart)?.Kind != ChartKind.Stock && (ChartSource.Of(chart, sheet) ?? throw new EditRefusedException("refused.chartPlaces")).Prices.Count < 3)
            {
                throw new EditRefusedException("refused.chartStock");
            }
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
            // A macro that starts with a click on the chart stays.
            frame.DescendantsAndSelf().First(e => e.Name.LocalName == "graphicFrame").SetAttributeValue("macro", (string?)old.Attribute("macro") ?? "");
            Rename(frame, anchor.Name.Namespace);
            whole.ReplaceWith(frame);
            package.Set(part, root);
            UnlinkUnused(package, part, whole, root);
        });
    }

    /// <summary>What a chart had before an edit and has no more after it, by the names the texts know it by: the panel tells it, for undoing brings it back.</summary>
    /// <param name="before">The chart as it was.</param>
    /// <param name="after">As it is now.</param>
    public static IReadOnlyList<string> LostBetween(Chart before, Chart after)
    {
        var lost = new List<string>();
        void Add(string key, Func<Chart, bool> has)
        {
            if (has(before) && !has(after))
            {
                lost.Add(key);
            }
        }
        static IEnumerable<ChartSeries> All(Chart c) => c.Groups.SelectMany(g => g.Series);
        static bool Has(Chart c, Func<ChartErrors, bool> which) => c.Groups.Any(g => g.CanHaveErrors && g.Series.Any(s => s.Errors.Any(which)));
        Add("trend", c => c.Groups.Any(g => g.CanHaveTrend && g.Series.Any(s => s.Trends.Count > 0)));
        Add("errors", c => Has(c, e => !e.Across));
        Add("errorsAcross", c => Has(c, e => e.Across));
        Add("table", c => c.Table is not null);
        Add("labels", c => All(c).Any(s => s.Labels is not null));
        // The newer kinds never show what is hidden.
        Add("hidden", c => !c.VisibleOnly);
        // Between the prices of a stock they belong to the kind.
        Add("between", c => c.Groups.Any(g => g.Kind != ChartKind.Stock && (g.HighLow ?? g.Drops) is not null || g.Kind != ChartKind.Stock && g.UpDown is not null));
        static HashSet<string> Words(Chart c) => [.. c.Axes.Select(a => a.Title is { } t ? string.Concat(t.Xml.Descendants().Where(e => e.Name.LocalName is "t" or "v").Select(e => e.Value)) : "").Where(t => t.Length > 0)];
        static HashSet<double> Limits(Chart c) => [.. c.Axes.Where(a => a.Kind == AxisKind.Value).SelectMany(a => new[] { a.Min, a.Max }).OfType<double>()];
        // Colours somebody has chosen; those of the theme come by themselves.
        static HashSet<string> Colors(Chart c) => [.. All(c).SelectMany(s => s.Xml.Elements().Where(e => e.Name.LocalName is "spPr" or "marker" or "dPt" or "dataPt").Concat(s.Xml.Parent?.Elements().Where(e => e.Name.LocalName is "upDownBars" or "hiLowLines" or "bandFmts") ?? [])).SelectMany(e => e.Descendants()).Where(e => e.Name.LocalName == "srgbClr" && e.Parent is { Name.LocalName: "solidFill" }).Select(e => ((string?)e.Attribute("val"))?.ToUpperInvariant() ?? "")];
        static bool Powers(Chart c) => c.Axes.Any(a => a.Kind == AxisKind.Value && a.LogBase is not null);
        if (Words(before).Except(Words(after)).Any() || Limits(before).Except(Limits(after)).Any() || Powers(before) && !Powers(after))
        {
            lost.Add("axes");
        }
        bool IsGone(Func<Chart, ChartLook> of) => of(before).Fill.Value is { } fill && fill != Rgb.White && of(after).Fill.Value != fill;
        if (Colors(before).Except(Colors(after)).Any() || IsGone(c => c.Look) || IsGone(c => c.PlotLook))
        {
            lost.Add("colors");
        }
        lost.AddRange(before.Kept.Except(after.Kept).Where(k => k is not ("depth" or "more")));
        return lost;
    }

    /// <summary>The marks of one series among columns, lines and areas, and whether it has an axis of its own at the right side.</summary>
    /// <param name="sheet">The sheet.</param>
    /// <param name="drawing">The chart.</param>
    /// <param name="series">The number the series has in the file.</param>
    /// <param name="kind">Columns, a line or an area.</param>
    /// <param name="second">The axis at the right side.</param>
    public void SetChartSeries(Sheet sheet, Drawing drawing, int series, ChartKind kind, bool second)
    {
        if (Chart.Of(sheet, drawing) is { } chart)
        {
            if (!ChartEdit.MarksOf(chart).Contains(kind))
            {
                throw new EditRefusedException("refused.chartMix");
            }
            if (kind != ChartKind.Bar && chart.Groups.Any(g => g.Kind == ChartKind.Bar && g.Series.Any(s => s.Index == series)) && !chart.Groups.Any(g => g.Kind == ChartKind.Bar && g.Series.Any(s => s.Index != series)))
            {
                throw new EditRefusedException("refused.chartLastBar");
            }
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

    /// <summary>The marks a series of a chart can have; none where there is no choice.</summary>
    public static IReadOnlyList<ChartKind> MarksOf(Chart chart) => ChartEdit.MarksOf(chart);

    /// <summary>Bars that show how far the values of a series may be off; null takes them away.</summary>
    /// <param name="sheet">The sheet.</param>
    /// <param name="drawing">The chart.</param>
    /// <param name="series">The number the series has in the file.</param>
    /// <param name="across">Those of the x of points.</param>
    /// <param name="look">What they are like.</param>
    public void SetChartErrors(Sheet sheet, Drawing drawing, int series, bool across, ErrorLook? look)
    {
        if (look is { } l)
        {
            if (Chart.Of(sheet, drawing) is { } chart && (chart.IsNewer || chart.Groups.FirstOrDefault(g => g.Series.Any(s => s.Index == series)) is { CanHaveErrors: false } || across && chart.Groups.FirstOrDefault(g => g.Series.Any(s => s.Index == series)) is { Kind: not (ChartKind.Scatter or ChartKind.Bubble) }))
            {
                throw new EditRefusedException("refused.chartErrors");
            }
            if (l.Kind != ErrorKind.Custom && l.Kind != ErrorKind.Standard && !(l.Amount > 0 && l.Amount <= 1e300))
            {
                throw new EditRefusedException("refused.chartErrorSize");
            }
            if (l.Kind == ErrorKind.Custom)
            {
                // What stays as it is has to be there; without numbers of its own there is no bar that way.
                var now = Chart.Of(sheet, drawing)?.Groups.SelectMany(g => g.Series).FirstOrDefault(s => s.Index == series)?.Errors.FirstOrDefault(e => e.Across == across && e.Kind == ErrorKind.Custom);
                bool plus = l.KeepsPlus && now is { Plus: true, PlusXml: not null }, minus = l.KeepsMinus && now is { Minus: true, MinusXml: not null };
                look = l with { Up = l.Up && (plus || l.Plus is not null), Down = l.Down && (minus || l.Minus is not null), KeepsPlus = plus, KeepsMinus = minus, Plus = plus ? null : l.Plus, Minus = minus ? null : l.Minus };
                if ((look.Plus ?? look.Minus) is not null && (l.On is null || Book.FindSheet(l.On) is not { IsWorksheet: true }) || look is { Up: false, Down: false })
                {
                    throw new EditRefusedException("refused.chartErrorCells");
                }
            }
            else
            {
                look = l with { On = null, Plus = null, Minus = null, KeepsPlus = false, KeepsMinus = false };
            }
        }
        string? Formula(Area? cells) => cells is { } a ? Printer.SheetPrefix(new SheetSpec(look!.On!)) + A1.AbsRange(a) : null;
        ChangeChart("undo.chartErrors", sheet, drawing, e => (e as ChartEdit)?.SetErrors(series, across, look is { } x ? new ChartErrors(across, x.Up, x.Down, x.Kind, x.Amount) : null, Formula(look?.Plus), Formula(look?.Minus), look is { KeepsPlus: true }, look is { KeepsMinus: true }), n => new ChartErrorsStep(n, series, across, look));
    }

    /// <summary>The values as a table below the chart.</summary>
    public void SetChartTable(Sheet sheet, Drawing drawing, bool shown)
    {
        if (shown && Chart.Of(sheet, drawing) is { } chart && (chart.IsNewer || !Chart.CanHaveTable(chart.Groups)))
        {
            throw new EditRefusedException("refused.chartTable");
        }
        ChangeChart("undo.chartTable", sheet, drawing, e => (e as ChartEdit)?.SetTable(shown), n => new ChartTableStep(n, shown));
    }

    /// <summary>What a box chart shows of its values.</summary>
    public void SetChartBox(Sheet sheet, Drawing drawing, ChartBox box)
    {
        CheckChartIs(sheet, drawing, ChartKind.Box);
        ChangeChart("undo.chartBox", sheet, drawing, e => (e as NewerChartEdit)?.SetBox(box), n => new ChartBoxStep(n, box.Inclusive, box.MeanLine, box.Mean, box.Inner, box.Outliers));
    }

    /// <summary>What only one kind of chart has is not written into another one.</summary>
    private static void CheckChartIs(Sheet sheet, Drawing drawing, ChartKind kind)
    {
        if (Chart.Of(sheet, drawing) is { } chart && chart.Groups[0].Kind != kind)
        {
            throw new EditRefusedException("refused.chartOther");
        }
    }

    /// <summary>The steps of a histogram.</summary>
    public void SetChartBins(Sheet sheet, Drawing drawing, ChartBins bins)
    {
        CheckChartIs(sheet, drawing, ChartKind.Histogram);
        if (bins.Width <= 0 || bins.Count is < 1 or > ChartSteps.Most || bins.Under >= bins.Over)
        {
            throw new EditRefusedException(bins.Under >= bins.Over ? "refused.chartLimits" : "refused.chartBins", ChartSteps.Most);
        }
        ChangeChart("undo.chartBins", sheet, drawing, e => (e as NewerChartEdit)?.SetBins(bins), n => new ChartBinsStep(n, bins.Width, bins.Count, bins.Under, bins.Over));
    }

    /// <summary>The bars of a waterfall that are sums, standing on the ground.</summary>
    public void SetChartTotals(Sheet sheet, Drawing drawing, IReadOnlySet<int> points)
    {
        CheckChartIs(sheet, drawing, ChartKind.Waterfall);
        ChangeChart("undo.chartTotals", sheet, drawing, e => (e as NewerChartEdit)?.SetTotals(points), n => new ChartTotalsStep(n, [.. points.Order()]));
    }

    public void SetChartSource(Sheet sheet, Drawing drawing, ChartSource source)
    {
        var chart = Chart.Of(sheet, drawing);
        // Without enough series there would be neither prices nor a surface; all others can be drawn of a single one.
        CheckSource(source, chart?.Groups.FirstOrDefault(g => g.Kind == ChartKind.Stock || g.IsSurface) is { } needy ? new ChartForm(needy.Kind) : null);
        if (chart is { IsTied: true })
        {
            // Which numbers it shows is decided in the table.
            throw new EditRefusedException("refused.chartPivot");
        }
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
