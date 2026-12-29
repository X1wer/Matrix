// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Charts;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Matrix.Sheets.Pivots;
using Xunit;
using Xunit.Abstractions;

namespace Matrix.Tests;

/// <summary>What the fourth reviewer of cycle 48 has found in charts; each of these fails until its fault is mended.</summary>
public class ChartLastTests(ITestOutputHelper output)
{
    private static readonly CultureInfo Hu = CultureInfo.GetCultureInfo("hu-HU");

    private static readonly DrawingPlace Place = new(new CellPos(18, 0), (0, 0), new CellPos(38, 8), (0, 0), (0, 0), (5_334_000, 3_556_000));

    private static (double W, double H) Measured(string text, TextLook look) => (text.Length * look.Size * 0.5, look.Size * 1.25);

    private static ChartPicture Picture(Chart chart, Sheet sheet, double w = 640, double h = 400) => ChartLayout.Of(chart, ChartData.Of(chart, sheet), w, h, 1, Measured);

    private static Drawing Only(Sheet sheet) => Drawing.Of(sheet).Single(d => d.Kind == DrawingKind.Chart);

    private static Chart ChartOn(Sheet sheet) => Chart.Of(sheet, Only(sheet))!;

    private static XElement Xml(Calc c) => c.Book.Package!.Xml(Only(c.S).ChartPart!)!;

    private static Workbook Again(Workbook book, [System.Runtime.CompilerServices.CallerMemberName] string test = "")
    {
        var saved = XlsxWriter.Write(book);
        PreservationTests.AssertValid(saved, test);
        XlsxWriter.Verify(book, saved);
        return XlsxReader.Read(saved, Hu);
    }

    private static string Shown(Workbook book, int at = 0)
    {
        var (chart, sheet) = (ChartOn(book.Sheets[at]), book.Sheets[at]);
        var all = ChartData.Of(chart, sheet);
        return string.Join("; ", all.Series.Select(s => s.Group.Kind + " " + s.Name + ": " + string.Join(" ", s.Values.Select((v, i) => $"{all.CategoryText(s.Categories, i)}={v}{(s.X.Count > i ? "@" + s.X[i] : "")}"))));
    }

    public static TheoryData<string> All => [.. ChartForm.Offered.Select(f => f.Key)];

    // ---- Names of points ----

    /// <summary>Names in two columns, and a filter that leaves one row: the point is called by its own name, not by that of its group.</summary>
    [Theory]
    [InlineData(ChartKind.Column)]
    [InlineData(ChartKind.Treemap)]
    public void OneRowLeftKeepsItsName(ChartKind kind)
    {
        var c = new Calc("hu-HU").Fill("A1", "Régió|Város|Ft/Kelet|Pécs|5/|Győr|6/Nyugat|Ózd|7/|Eger|8");
        c.Ed.AddChart(c.S, new ChartForm(kind), c.Ed.ChartSourceFor(c.S, [Calc.Range("A1:C5")]), "", Place);
        output.WriteLine(Shown(c.Book));
        c.Ed.HideRows(c.S, 1, 2, true);
        c.Ed.HideRows(c.S, 4, 4, true);
        output.WriteLine(Shown(c.Book));
        Assert.Contains("Ózd", Shown(c.Book), StringComparison.Ordinal);
        var cache = Xml(c).ToString();
        output.WriteLine(cache.Contains("multiLvl", StringComparison.Ordinal) ? OoxmlPackage.Read(XlsxWriter.Write(c.Book)).Xml(Only(c.S).ChartPart!)!.Descendants().First(e => e.Name.LocalName == "cat").ToString() : "");
    }

    /// <summary>Two rows of headings over two columns, and every row a series: as many levels as points.</summary>
    [Fact]
    public void AsManyLevelsAsPointsInRows()
    {
        var c = new Calc("hu-HU").Fill("A1", "|Kelet|Nyugat/|Pécs|Ózd/Alma|1|2/Körte|3|4/Szilva|5|6");
        var source = new ChartSource(c.S, [0, 1, 2, 3, 4], [0, 1, 2], 2, 1, true);
        c.Ed.AddChart(c.S, new ChartForm(ChartKind.Column), source, "", Place);
        output.WriteLine(Shown(c.Book));
        Assert.Contains("Pécs=1", Shown(c.Book), StringComparison.Ordinal);
        Assert.Contains("Ózd=2", Shown(c.Book), StringComparison.Ordinal);
    }

    // ---- Other cells ----

    /// <summary>Lines at the usual axis and columns: the lines stand first in the file. One more series is made for the group it goes into.</summary>
    [Fact]
    public void OneMoreSeriesInAChartThatBeginsWithLines()
    {
        var c = new Calc("hu-HU").Fill("A1", "n|a|b|c/x|1|2|3/y|2|3|4/z|3|4|5");
        c.Ed.AddChart(c.S, new ChartForm(ChartKind.Line), c.Ed.ChartSourceFor(c.S, [Calc.Range("A1:C4")]), "", Place);
        c.Ed.SetChartSeries(c.S, Only(c.S), 1, ChartKind.Column, false);
        output.WriteLine(ChartForm.Of(ChartOn(c.S))?.Key + " " + string.Join(" ", ChartOn(c.S).Groups.Select(g => g.Kind)));
        c.Ed.SetChartSource(c.S, Only(c.S), c.Ed.ChartSourceFor(c.S, [Calc.Range("A1:D4")]));
        output.WriteLine(Shown(c.Book));
        Again(c.Book);
    }

    /// <summary>The first column of three is no longer drawn: the others keep the colours somebody has given them.</summary>
    [Theory]
    [InlineData(ChartKind.Box)]
    [InlineData(ChartKind.Column)]
    public void ColoursStayWithTheirColumns(ChartKind kind)
    {
        var c = new Calc("hu-HU").Fill("A1", "n|a|b|c/x|1|2|3/x|2|3|4/y|3|4|5/y|4|5|7");
        c.Ed.AddChart(c.S, new ChartForm(kind), new ChartSource(c.S, [0, 1, 2, 3, 4], [0, 1, 2, 3], 1, 1, false), "", Place);
        c.Ed.SetChartColor(c.S, Only(c.S), 1, null, new Rgb(0xFF0000));
        string Colours() => string.Join(" ", ChartData.Of(ChartOn(c.S), c.S).Series.Select(s => s.Name + "=" + ChartOn(c.S).ColorOf(s.Group, s.Series)?.Hex));
        output.WriteLine(Colours());
        var was = Colours().Split(' ').Single(x => x.StartsWith("b=", StringComparison.Ordinal));
        c.Ed.SetChartSource(c.S, Only(c.S), new ChartSource(c.S, [0, 1, 2, 3, 4], [0, 2, 3], 1, 1, false));
        output.WriteLine(Colours());
        Assert.Contains(was, Colours(), StringComparison.Ordinal);
    }

    // ---- Axes ----

    /// <summary>On an axis of powers that runs downwards, a bar that reaches below zero goes to the foot of the axis, not to its head.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ErrorsBelowZeroOnAnAxisOfPowers(bool reversed)
    {
        var c = new Calc("hu-HU").Fill("A1", "n|a/x|10/y|100/z|1000");
        c.Ed.AddChart(c.S, new ChartForm(ChartKind.Column), c.Ed.ChartSourceFor(c.S, [Calc.Range("A1:B4")]), "", Place);
        c.Ed.SetChartErrors(c.S, Only(c.S), 0, false, new ErrorLook(false, true, ErrorKind.Fixed, 50));
        var book = Changed(c, x => x.Replace("<c:orientation val=\"minMax\" /></c:scaling><c:delete val=\"0\" /><c:axPos val=\"l\" />", $"<c:logBase val=\"10\"/><c:orientation val=\"{(reversed ? "maxMin" : "minMax")}\"/></c:scaling><c:delete val=\"0\"/><c:axPos val=\"l\"/>", StringComparison.Ordinal));
        var chart = ChartOn(book.Sheets[0]);
        Assert.Contains(chart.Axes, a => a.LogBase is 10 && a.Reversed == reversed);
        var p = Picture(chart, book.Sheets[0]);
        var bar = p.Hits.First(h => h.Point == 0).Box!.Value;
        var ends = p.Shapes.OfType<LineShape>().Where(l => l.Role == ShapeRole.Mark && l.Points.Count == 2 && Math.Abs(l.Points[0].X - bar.Center.X) < 1 && Math.Abs(l.Points[1].X - bar.Center.X) < 1).SelectMany(l => l.Points).Select(x => x.Y).ToList();
        output.WriteLine($"{bar} plot {p.Plot} ends {string.Join(" ", ends)}");
        // From the value to the foot of the axis, where its bar begins.
        Assert.All(ends, y => Assert.InRange(y, bar.Y - 1, bar.Bottom + 1));
    }

    private static Workbook Changed(Calc c, Func<string, string> change)
    {
        var package = OoxmlPackage.Read(XlsxWriter.Write(c.Book));
        var part = Only(c.S).ChartPart!;
        var text = package.Xml(part)!.ToString(SaveOptions.DisableFormatting);
        var now = change(text);
        Assert.NotEqual(text, now);
        package.Set(part, XElement.Parse(now));
        return XlsxReader.Read(package.ToBytes(), Hu);
    }

    // ---- What is told as gone ----

    /// <summary>The values written beside the marks are something chosen; a kind without them does not keep them, and that is told.</summary>
    [Theory]
    [InlineData(ChartKind.Column, ChartKind.Contour)]
    [InlineData(ChartKind.Line, ChartKind.Stock)]
    [InlineData(ChartKind.Column, ChartKind.Box)]
    [InlineData(ChartKind.Funnel, ChartKind.Column)]
    public void ValuesBesideTheMarksGoWithAWord(ChartKind from, ChartKind to)
    {
        var c = new Calc("hu-HU").Fill("A1", "Nap|Forgalom|Nyitó|Max|Min|Záró/h|1200|50|58|47|55/k|900|55|60|52|53/sze|1500|53|57|49|50/cs|700|50|66|50|64");
        c.Ed.AddChart(c.S, new ChartForm(from), c.Ed.ChartSourceFor(c.S, [Calc.Range("A1:F5")]), "Cím", Place);
        c.Ed.SetChartLabels(c.S, Only(c.S), true);
        var was = ChartOn(c.S);
        Assert.Contains(was.Groups[0].Series, s => s.Labels is not null);
        c.Ed.SetChartForm(c.S, Only(c.S), new ChartForm(to));
        Assert.DoesNotContain(ChartOn(c.S).Groups.SelectMany(g => g.Series), s => s.Labels is not null);
        Assert.NotEmpty(Editor.LostBetween(was, ChartOn(c.S)));
    }

    /// <summary>An axis of powers is something chosen, too.</summary>
    [Theory]
    [InlineData(ChartKind.Pie)]
    [InlineData(ChartKind.Treemap)]
    [InlineData(ChartKind.Box)]
    [InlineData(ChartKind.Radar)]
    [InlineData(ChartKind.Stock)]
    public void AnAxisOfPowersGoesWithAWord(ChartKind to)
    {
        var c = new Calc("hu-HU").Fill("A1", "Nap|Forgalom|Nyitó|Max|Min|Záró/h|1200|50|58|47|55/k|900|55|60|52|53/sze|1500|53|57|49|50/cs|700|50|66|50|64");
        c.Ed.AddChart(c.S, new ChartForm(ChartKind.Column), c.Ed.ChartSourceFor(c.S, [Calc.Range("A1:F5")]), "Cím", Place);
        var book = Changed(c, x => x.Replace("<c:orientation val=\"minMax\" /></c:scaling><c:delete val=\"0\" /><c:axPos val=\"l\" />", "<c:logBase val=\"10\"/><c:orientation val=\"minMax\"/></c:scaling><c:delete val=\"0\"/><c:axPos val=\"l\"/>", StringComparison.Ordinal));
        var (ed, sheet) = (new Editor(book), book.Sheets[0]);
        var was = ChartOn(sheet);
        ed.SetChartForm(sheet, Only(sheet), new ChartForm(to));
        var now = ChartOn(sheet);
        Assert.True(now.Axes.Any(a => a.LogBase is not null) || Editor.LostBetween(was, now).Count > 0, "the axis of powers is gone without a word");
    }

    // ---- Charts of Excel ----

    public static TheoryData<string> Samples => ExcelChartTests.Parts;

    private static List<string> Lines(XElement e) => [.. e.DescendantsAndSelf().Select(x => string.Join("/", x.AncestorsAndSelf().Reverse().Select(a => a.Name.LocalName)) + "=" + (x.HasElements ? "" : x.Value) + " " + string.Join(" ", x.Attributes().Where(a => !a.IsNamespaceDeclaration).Select(a => a.ToString())))];

    /// <summary>Points whose two axes are one and the same, as a broken file may have it: it is no chart that can be drawn, or it can be changed like any other.</summary>
    [Theory]
    [InlineData(ChartKind.Scatter)]
    [InlineData(ChartKind.Bubble)]
    public void PointsWhoseTwoAxesAreOne(ChartKind kind)
    {
        var c = new Calc("hu-HU").Fill("A1", "a|b|c/1|2|3/2|3|4/3|5|6");
        c.Ed.AddChart(c.S, new ChartForm(kind), c.Ed.ChartSourceFor(c.S, [Calc.Range("A1:C4")]), "Cím", Place);
        var package = OoxmlPackage.Read(XlsxWriter.Write(c.Book));
        var part = Only(c.S).ChartPart!;
        var xml = package.Xml(part)!;
        var ids = xml.Descendants().Where(e => e.Name.LocalName == "axId" && e.Parent!.Name.LocalName.EndsWith("Chart", StringComparison.Ordinal)).ToList();
        ids[0].SetAttributeValue("val", (string?)ids[1].Attribute("val"));
        package.Set(part, xml);
        var book = XlsxReader.Read(package.ToBytes(), Hu);
        var sheet = book.Sheets[0];
        // The panel does this for its small pictures as soon as the chart is chosen.
        foreach (var form in ChartForm.Offered)
        {
            _ = Editor.SketchChart(sheet, Only(sheet), form, bare: true);
        }
    }

    // ---- Rows, sheets, copies ----

    /// <summary>All that a chart shows: names, numbers, error bars, whichever way they are read.</summary>
    private static string Everything(Workbook book, Sheet sheet, Drawing d)
    {
        var chart = Chart.Of(sheet, d)!;
        var all = ChartData.Of(chart, sheet);
        return all.Title + " # " + string.Join("; ", all.Series.Select(s => s.Group.Kind + " " + s.Name + ": " + string.Join(" ", s.Values.Select((v, i) => $"{all.CategoryText(s.Categories, i)}={v}{(s.X.Count > i ? "@" + s.X[i] : "")}"))
            + " E " + string.Join(" ", s.Errors.Select(e => string.Join(",", e.Ends)))));
    }

    // ---- Recordings ----

    private const string Table = "Csoport|Nap|Forgalom|Nyitó|Max|Min|Záró|E|F/A|h|1200|50|58|47|55|1|5/A|k|900|55|60|52|53|2|6/B|sze|1500|53|57|49|50|3|7/B|cs|700|50|66|50|64|4|8";

    // ---- The picture against the numbers of its own axes ----

    // ---- Series taken away and put back ----

    /// <summary>One price is ticked off in the panel: what the headings call the opening price or how many were sold is not drawn as the highest price of the day.</summary>
    [Theory]
    [InlineData("Nap|Nyitó|Max|Min|Záró", 2)]
    [InlineData("Nap|Forgalom|Max|Min|Záró", 2)]
    public void WithoutItsHighestPriceNothingElseIsTheHighest(string headings, int gone)
    {
        var c = new Calc("hu-HU").Fill("A1", headings + "/h|55|58|47|55/k|55|60|52|53/sze|53|57|49|50/cs|50|66|50|64");
        c.Ed.AddChart(c.S, new ChartForm(ChartKind.Stock), c.Ed.ChartSourceFor(c.S, [Calc.Range("A1:E5")]), "", Place);
        var source = ChartSource.Of(ChartOn(c.S), c.S)!;
        try
        {
            c.Ed.SetChartSource(c.S, Only(c.S), source.Only(source.Lines.Where(l => l != gone)));
        }
        catch (EditRefusedException e)
        {
            Assert.Equal("refused.chartStock", e.Key);
        }
        var drawn = ChartData.Of(ChartOn(c.S), c.S).Series.Where(s => s.Group.Kind == ChartKind.Stock).Select(s => s.Name).ToList();
        output.WriteLine(string.Join(" ", drawn));
        Assert.DoesNotContain(drawn.Count == 3 ? drawn[0] : drawn[1], new[] { "Nyitó", "Forgalom" });
    }

    // ---- Time ----

    // ---- Charts of pivot tables ----

    private static readonly DrawingPlace Aside = PivotChartTests.Place;

    private static string PivotState(Workbook book) => PivotChartTests.StateOf(book) + string.Join("", book.Package!.PartNames.Where(p => p.StartsWith("xl/slicer", StringComparison.Ordinal) && p.EndsWith(".xml", StringComparison.Ordinal)).Order(StringComparer.Ordinal).Select(p => book.Package.Xml(p)));

    // ---- Numbers cut off ----

    /// <summary>A number with spaces in it, or a day, is written as a whole or not at all, also where a text is broken into lines.</summary>
    [Theory]
    [InlineData(ChartKind.Funnel)]
    [InlineData(ChartKind.Treemap)]
    [InlineData(ChartKind.Sunburst)]
    [InlineData(ChartKind.Bar)]
    [InlineData(ChartKind.Pie)]
    [InlineData(ChartKind.Column)]
    public void NumbersWithSpacesAreNotCutWhereLinesAreBroken(ChartKind kind)
    {
        string[] names = ["12 345 678 901", "12 345 999 902", "36 30 123 4567", "2026. 01. 15.", "2026. 01. 16.", "1 000 000 Ft", "Cikk 123 456 789"];
        var c = new Calc("hu-HU").Fill("A1", "név|v");
        for (var i = 0; i < names.Length; i++)
        {
            c.S.Cells.Set(i + 1, 0, new Cell(names[i]));
            c.S.Cells.Set(i + 1, 1, new Cell(10.0 + i));
        }
        c.Ed.AddChart(c.S, new ChartForm(kind), new ChartSource(c.S, [0, 1, 2, 3, 4, 5, 6, 7], [0, 1], 1, 1, false), "", Place);
        if (kind == ChartKind.Column)
        {
            c.Ed.SetChartTable(c.S, Only(c.S), true);
        }
        c.Ed.SetChartLegend(c.S, Only(c.S), Side.Right);
        var cut = new HashSet<string>();
        for (var w = 60; w < 700; w += 20)
        {
            for (var h = 60; h < 420; h += 60)
            {
                foreach (var t in Picture(ChartOn(c.S), c.S, w, h).Shapes.OfType<TextShape>().Where(t => t.Text.EndsWith('…')))
                {
                    var rest = t.Text.TrimEnd('…').TrimEnd();
                    foreach (var name in names.Where(n => rest.Length > 0 && n.Contains(rest, StringComparison.Ordinal)))
                    {
                        // The end of a number standing on two lines is no beginning.
                        var after = name.LastIndexOf(rest, StringComparison.Ordinal) + rest.Length;
                        if (char.IsDigit(rest[^1]) && name[after..].TrimStart(' ', '.') is { Length: > 0 } next && char.IsDigit(next[0]))
                        {
                            cut.Add($"“{t.Text}” of “{name}”");
                        }
                    }
                }
            }
        }
        Assert.True(cut.Count == 0, string.Join("\n", cut));
    }

    /// <summary>A chart that was called after its only column by the program is not called after it any more when it shows another one.</summary>
    [Theory]
    [InlineData(ChartKind.Pie)]
    [InlineData(ChartKind.Funnel)]
    [InlineData(ChartKind.Treemap)]
    [InlineData(ChartKind.Waterfall)]
    [InlineData(ChartKind.Histogram)]
    [InlineData(ChartKind.Box)]
    public void AnotherColumnHasAnotherHeading(ChartKind kind)
    {
        var c = new Calc("hu-HU").Fill("A1", "n|Bevétel|Kiadás/a|10|3/b|20|4/c|30|5");
        var all = c.Ed.ChartSourceFor(c.S, [Calc.Range("A1:C4")]);
        // As the panel makes it: nobody has typed a name.
        c.Ed.AddChart(c.S, new ChartForm(kind), all.Only([1]), null, Place);
        Assert.Equal("Bevétel", ChartData.Of(ChartOn(c.S), c.S).Title);
        c.Ed.SetChartSource(c.S, Only(c.S), all.Only([2]));
        var data = ChartData.Of(ChartOn(c.S), c.S);
        Assert.Equal(("Kiadás", "Kiadás"), (data.Series[0].Name, data.Title));
        // One that has been typed stays.
        c.Ed.SetChartTitle(c.S, Only(c.S), "Saját cím");
        c.Ed.SetChartSource(c.S, Only(c.S), all.Only([1]));
        Assert.Equal("Saját cím", ChartData.Of(ChartOn(c.S), c.S).Title);
    }

    /// <summary>What else a chart made anew has no more, and is told: a ground of a chosen colour, and the rows that are hidden, where the chart shows them.</summary>
    [Theory]
    [InlineData("ground")]
    [InlineData("hidden")]
    public void AChartMadeAnewTellsAllThatIsGone(string what)
    {
        var c = new Calc("hu-HU").Fill("A1", "n|v/a|10/b|20/c|30/d|40");
        c.Ed.AddChart(c.S, new ChartForm(ChartKind.Column), c.Ed.ChartSourceFor(c.S, [Calc.Range("A1:B5")]), "Cím", Place);
        c.Ed.HideRows(c.S, 2, 2, true);
        var book = Changed(c, x => what == "hidden" ? x.Replace("<c:plotVisOnly val=\"1\"", "<c:plotVisOnly val=\"0\"", StringComparison.Ordinal)
            : x.Replace("</c:chart><c:spPr><a:solidFill><a:schemeClr val=\"bg1\" /></a:solidFill>", "</c:chart><c:spPr><a:solidFill><a:srgbClr val=\"FFE9A8\" /></a:solidFill>", StringComparison.Ordinal));
        var (ed, sheet) = (new Editor(book), book.Sheets[0]);
        var was = ChartOn(sheet);
        var before = Shown(book);
        ed.SetChartForm(sheet, Only(sheet), new ChartForm(ChartKind.Funnel));
        var now = ChartOn(sheet);
        output.WriteLine(before + " → " + Shown(book) + " " + now.Look.Fill.Value?.Hex);
        var isGone = what == "hidden" ? !Shown(book).Contains("b=20", StringComparison.Ordinal) : now.Look.Fill.Value?.Hex != "FFE9A8";
        Assert.Equal(isGone, Editor.LostBetween(was, now).Count > 0);
    }

    /// <summary>A macro that belongs to a chart goes with it when it becomes one of the newer kinds, or its sheet is copied.</summary>
    [Theory]
    [InlineData(ChartKind.Column, ChartKind.Funnel)]
    [InlineData(ChartKind.Funnel, ChartKind.Column)]
    [InlineData(ChartKind.Funnel, null)]
    [InlineData(ChartKind.Column, null)]
    [InlineData(ChartKind.Funnel, ChartKind.Funnel)]
    public void TheMacroOfAChartStays(ChartKind from, ChartKind? to)
    {
        var c = new Calc("hu-HU").Fill("A1", "n|v/a|10/b|20/c|30/d|40");
        c.Ed.AddChart(c.S, new ChartForm(from), c.Ed.ChartSourceFor(c.S, [Calc.Range("A1:B5")]), "Cím", Place);
        var package = OoxmlPackage.Read(XlsxWriter.Write(c.Book));
        var part = package.PartNames.Single(p => p.StartsWith("xl/drawings/drawing", StringComparison.Ordinal));
        var xml = package.Xml(part)!;
        xml.Descendants().Single(e => e.Name.LocalName == "graphicFrame").SetAttributeValue("macro", "[0]!Frissites");
        package.Set(part, xml);
        var book = XlsxReader.Read(package.ToBytes(), Hu);
        var (ed, sheet) = (new Editor(book), book.Sheets[0]);
        if (to == from)
        {
            ed.PasteChart(ed.CopyChart(sheet, Only(sheet), true), sheet, Place);
        }
        else if (to is { } kind)
        {
            ed.SetChartForm(sheet, Only(sheet), new ChartForm(kind));
        }
        else
        {
            ed.DuplicateSheet(sheet);
        }
        Assert.All(book.Package!.PartNames.Where(p => p.StartsWith("xl/drawings/drawing", StringComparison.Ordinal)), p => Assert.Equal("[0]!Frissites", (string?)book.Package.Xml(p)!.Descendants().Single(e => e.Name.LocalName == "graphicFrame").Attribute("macro")));
    }

    /// <summary>A small file whose series take their names from a whole column each: it is no reason to wait for minutes.</summary>
    [Fact]
    public void NamesFromWholeColumnsDoNotStopThePicture()
    {
        var c = new Calc("hu-HU").Fill("A1", "n|v/a|10/b|20/c|30");
        c.Ed.AddChart(c.S, new ChartForm(ChartKind.Column), c.Ed.ChartSourceFor(c.S, [Calc.Range("A1:B4")]), "Cím", Place);
        for (var r = 0; r < 100_000; r++)
        {
            c.S.Cells.Set(r, 5, new Cell(1000.5 + r));
        }
        var package = OoxmlPackage.Read(XlsxWriter.Write(c.Book));
        var part = Only(c.S).ChartPart!;
        var xml = package.Xml(part)!;
        var ser = xml.Descendants().Single(e => e.Name.LocalName == "ser");
        ser.Descendants().First(e => e.Name.LocalName == "f").Value = "Munka1!$F:$F";
        for (var i = 1; i < 200; i++)
        {
            var one = new XElement(ser);
            one.Elements().First(e => e.Name.LocalName == "idx").SetAttributeValue("val", i);
            one.Elements().First(e => e.Name.LocalName == "order").SetAttributeValue("val", i);
            ser.Parent!.Elements().Last(e => e.Name.LocalName == "ser").AddAfterSelf(one);
        }
        package.Set(part, xml);
        var file = package.ToBytes();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var book = XlsxReader.Read(file, Hu);
        var opened = watch.ElapsedMilliseconds;
        watch.Restart();
        var chart = ChartOn(book.Sheets[0]);
        var data = ChartData.Of(chart, book.Sheets[0]);
        var read = watch.ElapsedMilliseconds;
        watch.Restart();
        _ = ChartLayout.Of(chart, data, 640, 400, 1, Measured);
        var said = $"{file.Length / 1024} KB; opened in {opened} ms, chart read in {read} ms, laid out in {watch.ElapsedMilliseconds} ms; names of {data.Series[0].Name.Length} letters";
        output.WriteLine(said);
        Assert.True(read < 3000, said);
        Assert.True(data.Series[0].Name.Length < 40_000, said);
    }

    /// <summary>A chart that leads somewhere when it is clicked, copied to another sheet or made into another kind: every link in the drawings is there.</summary>
    [Theory]
    [InlineData("other sheet")]
    [InlineData("same sheet")]
    [InlineData("new kind")]
    [InlineData("sheet")]
    public void ALinkOnAChartGoesAlong(string how)
    {
        var c = new Calc("hu-HU").Fill("A1", "n|v/a|10/b|20/c|30/d|40");
        c.Ed.AddChart(c.S, new ChartForm(ChartKind.Column), c.Ed.ChartSourceFor(c.S, [Calc.Range("A1:B5")]), "Cím", Place);
        var package = OoxmlPackage.Read(XlsxWriter.Write(c.Book));
        var part = package.PartNames.Single(p => p.StartsWith("xl/drawings/drawing", StringComparison.Ordinal));
        var id = package.AddRel(part, "http://schemas.openxmlformats.org/officeDocument/2006/relationships/hyperlink", "https://example.org/", true);
        var xml = package.Xml(part)!;
        XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main", r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        xml.Descendants().Single(e => e.Name.LocalName == "cNvPr").AddFirst(new XElement(a + "hlinkClick", new XAttribute(r + "id", id)));
        package.Set(part, xml);
        var bytes = package.ToBytes();
        PreservationTests.AssertValid(bytes);
        var book = XlsxReader.Read(bytes, Hu);
        var (ed, sheet) = (new Editor(book), book.Sheets[0]);
        switch (how)
        {
            case "other sheet": ed.PasteChart(ed.CopyChart(sheet, Only(sheet)), ed.AddSheet(1, "Más"), Place); break;
            case "same sheet": ed.PasteChart(ed.CopyChart(sheet, Only(sheet)), sheet, Place); break;
            case "new kind": ed.SetChartForm(sheet, Only(sheet), new ChartForm(ChartKind.Funnel)); break;
            default: ed.DuplicateSheet(sheet); break;
        }
        var saved = XlsxWriter.Write(book);
        var now = OoxmlPackage.Read(saved);
        foreach (var p in now.PartNames.Where(p => p.StartsWith("xl/drawings/drawing", StringComparison.Ordinal)))
        {
            foreach (var link in now.Xml(p)!.Descendants().Where(e => e.Name.LocalName == "hlinkClick"))
            {
                Assert.True(now.Rel(p, link.Attributes().First(x => x.Name.Namespace == r).Value) is { External: true }, $"{p}: a link that leads nowhere, or to something else: {link}");
            }
        }
        PreservationTests.AssertValid(saved);
    }

}
