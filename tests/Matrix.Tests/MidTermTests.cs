// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Charts;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Xunit;
using static Matrix.Tests.ChartSample;

namespace Matrix.Tests;

/// <summary>What the review in the middle of the work found: each of these went wrong once.</summary>
public class MidTermTests
{
    private const string X14 = "http://schemas.microsoft.com/office/spreadsheetml/2009/9/main";
    private const string Xm = "http://schemas.microsoft.com/office/excel/2006/main";
    private static readonly CultureInfo Hu = CultureInfo.GetCultureInfo("hu-HU");
    private static readonly DrawingPlace Place = new(new CellPos(1, 14), (0, 0), new CellPos(19, 22), (100_000, 50_000), (8_000_000, 190_500), (5_000_000, 3_400_000));

    private static CellPos At(string a) => new(Calc.At(a).Row, Calc.At(a).Col);

    private static Drawing Only(Sheet sheet) => Drawing.Of(sheet).Single(d => d.Kind == DrawingKind.Chart);

    private static XElement ChartXml(Workbook book) => book.Package!.Xml("xl/charts/chart1.xml")!;

    private static List<string> Addresses(Workbook book) => [.. ChartXml(book).Descendants().Where(e => e.Name.LocalName == "f").Select(e => e.Value)];

    /// <summary>Saves, has two others look at it, and reads it again.</summary>
    private static Workbook Saved(Workbook book)
    {
        var file = XlsxWriter.Write(book);
        PreservationTests.AssertValid(file);
        XlsxWriter.Verify(book, file);
        return XlsxReader.Read(file, book.Culture);
    }

    private static (double W, double H) Measured(string text, TextLook look) => (text.Length * look.Size * 0.5, look.Size * 1.25);

    private static ChartPicture Picture(Sheet sheet, Drawing d)
    {
        var chart = Chart.Of(sheet, d)!;
        return ChartLayout.Of(chart, ChartData.Of(chart, sheet), 640, 400, 1, Measured);
    }

    private static Workbook With(Calc c, Action<XElement> change)
    {
        var package = OoxmlPackage.Read(XlsxWriter.Write(c.Book));
        var part = package.Rels(package.MainPart!).First(r => r.Kind == "worksheet").Target;
        var xml = package.Xml(part)!;
        change(xml);
        package.Set(part, xml);
        return XlsxReader.Read(package.ToBytes(), c.Book.Culture);
    }

    // ---- Nothing in a cell keeps the workbook from being saved ----

    [Fact]
    public void ABellInACellDoesNotKeepAChartFromBeingSaved()
    {
        var bell = "a" + (char)7;
        var c = new Calc("hu-HU").Fill("A1", "Hónap|Bevétel/x|5/y|6/z|7");
        c["A2"] = "=\"a\"&KARAKTER(7)";
        c["A3"] = "=BAL(\"" + char.ConvertFromUtf32(0x1F600) + "\";1)";
        c["A4"] = "_x0041_";
        c.Ed.AddChart(c.S, ChartForm.Offered[0], c.Ed.ChartSourceFor(c.S, [Calc.Range("A1:B4")]), "Cím" + (char)7 + (char)11 + "két sor", Place);
        Assert.Equal(bell, c["A2"]);
        var again = Saved(c.Book);
        Assert.Equal("Cím\nkét sor", ChartData.Of(Chart.Of(again.Sheets[0], Only(again.Sheets[0]))!, again.Sheets[0]).Title);
        var names = ChartXml(again).Descendants().First(e => e.Name.LocalName == "cat").Descendants().Where(e => e.Name.LocalName == "v").Select(e => e.Value).ToList();
        Assert.Equal(["a_x0007_", "_xD83D_", "_x005F_x0041_"], names);
        // What the file remembers says the same as the cells, so nothing is written anew.
        Assert.False(ChartCache.Refresh(ChartXml(again), again.Sheets[0]));
    }

    [Fact]
    public void ABellInAHeaderOrARuleDoesNotEither()
    {
        var c = new Calc("hu-HU").Fill("A1", "x|b/1|2/3|4");
        c["D1"] = "=\"fej\"&KARAKTER(7)&KARAKTER(10)&\"_x0041_\"";
        c.Ed.Paste(c.Ed.Copy(c.S, Calc.Range("D1")), c.S, Calc.Range("A1"), PasteWhat.Values);
        var t = c.Ed.MakeTable(c.S, Calc.Range("A1:B3"), true)!;
        c.Ed.SetCheck(c.S, null, [Calc.Range("B2:B3")], new CheckDraft(CheckKind.List) { Items = ["igen" + (char)7, "nem"] });
        c.Ed.SetNote(c.S, At("F1"), "csengő" + (char)7 + " szól");
        var again = Saved(c.Book);
        Assert.Equal("fej" + (char)7 + "\n_x0041_", again.Tables.Single().Columns[0]);
        Assert.NotNull(t);
    }

    // ---- What moves takes everything along ----

    [Fact]
    public void WhatIsCutTakesItsChartAlong()
    {
        var c = new Calc("hu-HU").Fill("A1", "Hónap|Bevétel/január|5/február|6/március|7");
        c.Ed.AddChart(c.S, ChartForm.Offered[0], c.Ed.ChartSourceFor(c.S, [Calc.Range("A1:B4")]), "", Place);
        c.Ed.Paste(c.Ed.Cut(c.S, Calc.Range("A1:B4")), c.S, Calc.Range("D10"));
        Assert.Equal(["Munka1!$E$10", "Munka1!$D$11:$D$13", "Munka1!$E$11:$E$13"], Addresses(c.Book));
        Assert.Equal([5, 6, 7], ChartData.Of(Chart.Of(c.S, Only(c.S))!, c.S).Series[0].Values.Select(v => v!.Value));
        // To another sheet, and all of it back again.
        var other = c.Ed.AddSheet(1, "Másik lap");
        c.Ed.Paste(c.Ed.Cut(c.S, Calc.Range("D10:E13")), other, Calc.Range("A1"));
        Assert.Equal("'Másik lap'!$B$2:$B$4", Addresses(c.Book)[2]);
        Saved(c.Book);
        c.Book.History.Undo();
        c.Book.History.Undo();
        c.Book.History.Undo();
        Assert.Equal("Munka1!$B$2:$B$4", Addresses(c.Book)[2]);
    }

    [Fact]
    public void WhatATableKeepsForNewRowsFollowsAMovedCell()
    {
        var c = new Calc("hu-HU").Fill("A1", "Ár|Áfával/100|/200|");
        c["H1"] = "1,27";
        c.Ed.MakeTable(c.S, Calc.Range("A1:B3"), true);
        c["B2"] = "=A2*$H$1";
        Assert.Contains("$H$1", c.Book.Tables[0].Xml.ToString());
        c.Ed.Paste(c.Ed.Cut(c.S, Calc.Range("H1")), c.S, Calc.Range("J5"));
        Assert.Contains("$J$5", c.Book.Tables[0].Xml.ToString());
        c["A4"] = "300";
        Assert.Equal("381", c["B4"]);
        Saved(c.Book);
    }

    [Fact]
    public void SmallChartsInCellsFollowToo()
    {
        var c = new Calc("hu-HU").Fill("A1", "1|5|3/2|4|6");
        Sparks(c, ("Munka1!A1:C1", "E1"), ("Munka1!$A$2:$C$2", "E2"));
        // A rule on the sheet: then the sheet is looked through for its sake as well.
        c.Ed.AddRule(c.S, [Calc.Range("H1:H3")], new RuleDraft(RuleKind.Cell) { Comparison = Comparison.Less, First = "$A$2", Look = new StyleChange { Bold = true } });
        c.Ed.Paste(c.Ed.Cut(c.S, Calc.Range("A1:E2")), c.S, Calc.Range("B8"));
        Assert.Equal([("Munka1!B8:D8", "F8"), ("Munka1!$B$9:$D$9", "F9")], SparksOf(c.S));
        // Where cells are put over one, it is gone; the empty group goes with the last one.
        c.Ed.Paste(c.Ed.Cut(c.S, Calc.Range("M1")), c.S, Calc.Range("F9"));
        Assert.Equal([("Munka1!B8:D8", "F8")], SparksOf(c.S));
        c.Ed.Paste(c.Ed.Cut(c.S, Calc.Range("M1")), c.S, Calc.Range("F8"));
        Assert.Null(c.S.Element("extLst"));
        Saved(c.Book);
    }

    [Fact]
    public void NoEmptyGroupOfSmallChartsStaysBehind()
    {
        var c = new Calc("hu-HU").Fill("A1", "1|5|3/2|4|6");
        Sparks(c, ("Munka1!A1:C1", "E1"), ("Munka1!A2:C2", "E2"));
        c.Ed.DeleteCols(c.S, 4, 1);
        Assert.DoesNotContain("sparkline", c.S.Xml.ToString());
        Saved(c.Book);
    }

    private static void Sparks(Calc c, params (string From, string At)[] sparks)
    {
        var ext = XElement.Parse($"<extLst xmlns=\"{Sheet.Ns}\"><ext uri=\"{{05C60535-1F16-4fd2-B633-F4F36F0B64E0}}\" xmlns:x14=\"{X14}\"><x14:sparklineGroups xmlns:xm=\"{Xm}\"><x14:sparklineGroup><x14:colorSeries rgb=\"FF376092\"/><x14:sparklines>"
            + string.Concat(sparks.Select(s => $"<x14:sparkline><xm:f>{s.From}</xm:f><xm:sqref>{s.At}</xm:sqref></x14:sparkline>")) + "</x14:sparklines></x14:sparklineGroup></x14:sparklineGroups></ext></extLst>");
        c.Book.History.Run("x", () => c.Book.SetXml(c.S, "extLst", ext));
    }

    private static List<(string, string)> SparksOf(Sheet s) => [.. s.Xml.Descendants().Where(e => e.Name.LocalName == "sparkline").Select(e => (e.Elements().First().Value, e.Elements().Last().Value))];

    [Fact]
    public void ALinkOverSeveralCellsMovesWithThem()
    {
        var c = new Calc("hu-HU").Fill("B2", "Honlap||");
        c.Ed.Merge(c.S, Calc.Range("B2:D2"), false);
        c.Ed.SetLink(c.S, At("B2"), LinkTarget.FromTyped("pelda.hu")!);
        c.Book.History.Run("x", () => c.Book.SetXml(c.S, "hyperlinks", new XElement(c.S.N + "hyperlinks", c.S.Element("hyperlinks")!.Elements().Select(e => { var x = new XElement(e); x.SetAttributeValue("ref", "B2:D2"); return x; }))));
        c.Ed.Paste(c.Ed.Cut(c.S, Calc.Range("B2:D2")), c.S, Calc.Range("B8"));
        Assert.Equal("B8:D8", A1.Range(c.S.Links.All.Single().Area));
        // A part of the cells does not take it along.
        c.Ed.Unmerge(c.S, Calc.Range("B8:D8"));
        c.Ed.Paste(c.Ed.Cut(c.S, Calc.Range("C8:D8")), c.S, Calc.Range("C12"));
        Assert.Equal("B8:D8", A1.Range(c.S.Links.All.Single().Area));
        Saved(c.Book);
    }

    // ---- Tables ----

    [Fact]
    public void NoMergedCellsGetIntoATable()
    {
        foreach (var how in (string[])["paste", "below", "cut", "fill"])
        {
            var c = new Calc("hu-HU").Fill("A1", "a|b|c/1|2|3/4|5|6/7|8|9");
            c["E1"] = "cím";
            c.Ed.Merge(c.S, Calc.Range("E1:F1"), false);
            if (how == "fill")
            {
                c.Ed.Merge(c.S, Calc.Range("B12:C12"), false);
                c.Fill("A12", "x|y");
                c.Ed.MakeTable(c.S, Calc.Range("A1:C11"), true);
                c.Ed.Fill(c.S, Calc.Range("A12:C12"), Calc.Range("A9:C12"));
                Assert.Equal(["E1:F1", "B12:C12"], c.S.Merges.Select(A1.Range));
            }
            else
            {
                c.Ed.MakeTable(c.S, Calc.Range("A1:C4"), true);
                var clip = how == "cut" ? c.Ed.Cut(c.S, Calc.Range("E1:F1")) : c.Ed.Copy(c.S, Calc.Range("E1:F1"));
                c.Ed.Paste(clip, c.S, Calc.Range(how == "below" ? "A5" : "A3"));
                Assert.Equal("cím", c[how == "below" ? "A5" : "A3"]);
                Assert.Equal(how == "cut" ? [] : ["E1:F1"], c.S.Merges.Select(A1.Range));
            }
            Assert.DoesNotContain(c.S.Merges, m => c.Book.Tables[0].Area.Overlaps(m));
            Saved(c.Book);
        }
    }

    [Fact]
    public void ACopiedTableNeverGetsTheNameOfACell()
    {
        var c = new Calc("hu-HU").Fill("A1", "a|b/1|2");
        c.Ed.MakeTable(c.S, Calc.Range("A1:B2"), true);
        c.Ed.RenameTable(c.Book.Tables[0], "Jan20250101");
        c.Ed.DuplicateSheet(c.S);
        Assert.Equal(["Jan20250101", "Jan_1"], c.Book.Tables.Select(t => t.Name));
        Assert.All(c.Book.Tables, t => Assert.True(Editor.IsValidName(t.Name)));
        Saved(c.Book);
    }

    [Fact]
    public void TheLastRowOfATableIsEmptiedWithItsNotesAndLinks()
    {
        var c = new Calc("hu-HU").Fill("A1", "a|b/x|2/y|4");
        c.Ed.MakeTable(c.S, Calc.Range("A1:B3"), true);
        c.Ed.SetNote(c.S, At("A2"), "jegyzet");
        c.Ed.SetLink(c.S, At("B2"), LinkTarget.FromTyped("pelda.hu")!);
        c.Ed.DeleteTableRows(c.Book.Tables[0], 1, 2);
        Assert.Equal((0, 0, ""), (c.S.Notes.Count, c.S.Links.All.Count(), c["A2"]));
        c.Book.History.Undo();
        Assert.Equal((1, 1, "x"), (c.S.Notes.Count, c.S.Links.All.Count(), c["A2"]));
    }

    // ---- Sheets with buttons and the like ----

    private static Workbook WithButton()
    {
        var c = new Calc("hu-HU").Fill("A1", "a|b/1|2/3|4");
        c.Ed.SetNote(c.S, At("D4"), "jegyzet");
        return With(c, xml => xml.Add(XElement.Parse($"<mc:AlternateContent xmlns:mc=\"http://schemas.openxmlformats.org/markup-compatibility/2006\" xmlns:r=\"{Sheet.RelNs}\"><mc:Choice Requires=\"x14\" xmlns:x14=\"{X14}\"><controls xmlns=\"{Sheet.Ns}\"><control shapeId=\"1025\" r:id=\"rId9\" name=\"Gomb\"/></controls></mc:Choice></mc:AlternateContent>")));
    }

    [Fact]
    public void WhatIsAddedStandsBehindTheButtonsInTheFile()
    {
        var book = WithButton();
        var ed = new Editor(book);
        var s = book.Sheets[0];
        ed.MakeTable(s, Calc.Range("A1:B3"), true);
        ed.AddRule(s, [Calc.Range("A2:A3")], new RuleDraft(RuleKind.Bar) { Colors = [new(0x5B9BD5)], Look = null });
        var xml = OoxmlPackage.Read(XlsxWriter.Write(book)).Xml(s.Part!)!;
        Assert.Equal(["legacyDrawing", "AlternateContent", "tableParts", "extLst"], xml.Elements().Select(e => e.Name.LocalName).SkipWhile(n => n != "legacyDrawing"));
    }

    [Fact]
    public void ACopiedSheetSaysThatItsButtonsStayedBehind()
    {
        var book = WithButton();
        var (copy, incomplete) = new Editor(book).DuplicateSheet(book.Sheets[0]);
        Assert.True(incomplete);
        Assert.DoesNotContain("control", copy.Xml.ToString());
        Assert.Equal(1, copy.Notes.Count);
    }

    // ---- Charts ----

    [Fact]
    public void LyingBarsBecomeColumnsWithOneCrossing()
    {
        var axes = Axes(lying: true);
        var (book, sheet) = One(Numbers, Space(Bars(Series(0, 'B'), dir: "bar") + axes));
        var ed = new Editor(book);
        var chart = ChartXml(book);
        var value = chart.Descendants().First(e => e.Name.LocalName == "valAx");
        value.Elements().First(e => e.Name.LocalName == "crosses").ReplaceWith(new XElement(value.Name.Namespace + "crossesAt", new XAttribute("val", 3)));
        book.History.Run("x", () => { var p = book.Package!.Clone(); p.Set("xl/charts/chart1.xml", chart); book.SetPackage(p); });
        ed.SetChartForm(sheet, Only(sheet), new ChartForm(ChartKind.Column));
        Assert.Single(ChartXml(book).Descendants().First(e => e.Name.LocalName == "valAx").Elements(), e => e.Name.LocalName is "crosses" or "crossesAt");
        Saved(book);
    }

    [Theory]
    [InlineData(ChartKind.Column)]
    [InlineData(ChartKind.Bar)]
    [InlineData(ChartKind.Line)]
    [InlineData(ChartKind.Area)]
    public void PointsWithTwoKindsOfErrorsKeepOne(ChartKind kind)
    {
        string Bar(char to) => $"<c:errBars><c:errDir val=\"{to}\"/><c:errBarType val=\"both\"/><c:errValType val=\"fixedVal\"/><c:noEndCap val=\"0\"/><c:val val=\"1\"/></c:errBars>";
        var (book, sheet) = One(Numbers, Space(Scatter(Points(0, 'B', 'C', Bar('x') + Bar('y'))) + TwoValues()));
        PreservationTests.AssertValid(XlsxWriter.Write(book));
        new Editor(book).SetChartForm(sheet, Only(sheet), new ChartForm(kind));
        Assert.Equal("y", Chart.Word(ChartXml(book).Descendants().Single(e => e.Name.LocalName == "errBars"), "errDir"));
        Saved(book);
    }

    [Theory]
    [InlineData("-8,9E+307", "8,9E+307", "")]
    [InlineData("1,79E+308", "1", "")]
    [InlineData("1", "2", "<c:max val=\"1e308\"/><c:min val=\"-1e308\"/>")]
    [InlineData("1", "2", "<c:max val=\"1e999\"/>")]
    public async Task NumbersAtTheEndOfTheWorldAreDrawn(string a, string b, string ends)
    {
        var drawn = Task.Run(() =>
        {
            foreach (var lying in (bool[])[false, true])
            {
                var (_, sheet) = One($"x|y/a|{a}/b|{b}", Space(Bars(Series(0, 'B', last: 3), dir: lying ? "bar" : "col") + Axes(lying, scaling: "<c:orientation val=\"minMax\"/>" + ends)));
                Assert.False(Picture(sheet, Only(sheet)).IsEmpty);
            }
        });
        await drawn.WaitAsync(TimeSpan.FromSeconds(20));
    }

    [Fact]
    public void ALogarithmicAxisBetweenTwoPowersIsDrawn()
    {
        var (_, sheet) = One("x|y/a|20/b|80", Space(Bars(Series(0, 'B', last: 3), dir: "bar") + Axes(true, scaling: "<c:logBase val=\"10\"/><c:orientation val=\"minMax\"/><c:max val=\"80\"/><c:min val=\"20\"/>")));
        var p = Picture(sheet, Only(sheet));
        Assert.Contains("20", p.Shapes.OfType<TextShape>().Select(t => t.Text));
        Assert.Contains("80", p.Shapes.OfType<TextShape>().Select(t => t.Text));
    }

    [Fact]
    public void PointsAreNeverPiledUp()
    {
        var xml = Space(Scatter(Points(0, 'B', 'C') + Points(1, 'B', 'D')) + TwoValues()).Replace("<c:scatterChart>", "<c:scatterChart><c:grouping val=\"stacked\"/>").Replace("$D$2:$D$7", "$D$2:$D$4");
        var (_, sheet) = One(Numbers, xml);
        Assert.False(Picture(sheet, Only(sheet)).IsEmpty);
    }

    [Fact]
    public void WholeColumnsNamedHundredsOfTimesDoNotFillTheMemory()
    {
        var series = string.Concat(Enumerable.Range(0, 300).Select(i => Series(i, 'B').Replace("$7", "$1048576")));
        var c = new Calc("hu-HU").Fill("A1", "x|y/a|1");
        var (book, sheet) = One("x|y/a|1", Space(Bars(series) + Axes()));
        new Editor(book).SetInput(book.FindSheet("Adatok")!, 1_048_575, 1, "5");
        var before = GC.GetAllocatedBytesForCurrentThread();
        var data = ChartData.Of(Chart.Of(sheet, Only(sheet))!, sheet);
        Assert.Equal(300, data.Series.Count);
        Assert.InRange(data.Series.Sum(s => (long)s.Values.Count), 1_000_000, 2_400_000);
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 1_500_000_000);
        Assert.NotNull(c);
    }

    // ---- From other programs ----

    [Fact]
    public void ManyNamesForOneLookDoNotFillTheMemory()
    {
        // Each rule is just short enough to be taken in, and is said of a hundred names.
        var names = string.Join(",", Enumerable.Range(0, 100).Select(i => $".x{i}"));
        var css = string.Concat(Enumerable.Range(0, 1500).Select(k => names.Replace(".x", $".c{k}x") + "{" + new string('a', 2700) + ":b}"));
        var before = GC.GetAllocatedBytesForCurrentThread();
        var table = HtmlTable.Read($"<html><style>.piros{{color:#FF0000}}{css}</style><table><tr><td class=piros>x</td></tr></table></html>");
        Assert.NotNull(table);
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 400_000_000);
    }

    [Fact]
    public void APictureBehindANoteStaysInItsOwnDrawing()
    {
        var c = new Calc("hu-HU");
        c.Ed.SetNote(c.S, At("B2"), "képpel");
        var book = XlsxReader.Read(XlsxWriter.Write(c.Book), Hu);
        var part = book.Package!.PartNames.Single(p => p.EndsWith(".vml", StringComparison.Ordinal));
        var package = book.Package.Clone();
        package.Set(part, Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(package.Bytes(part)!).Replace("<v:fill color2=\"#ffffe1\"/>", "<v:fill o:relid=\"rId1\" o:title=\"kep\" recolor=\"t\" type=\"frame\"/>")));
        book.History.Run("x", () => book.SetPackage(package));
        var ed = new Editor(book);
        var other = ed.AddSheet(1, "Másik");
        ed.Paste(ed.Copy(book.Sheets[0], Calc.Range("B2")), other, Calc.Range("C3"));
        Assert.Equal("képpel", other.Notes.At(2, 2)!.Text);
        var drawings = book.Package!.PartNames.Where(p => p.EndsWith(".vml", StringComparison.Ordinal)).Select(p => Encoding.UTF8.GetString(book.Package.Bytes(p)!)).ToList();
        Assert.Equal([true, false], drawings.Select(d => d.Contains("relid", StringComparison.Ordinal)).OrderDescending());
    }

    /// <summary>Measured by itself: other tests at the same time would be measured, too.</summary>
    [Trait("Category", "Speed")]
    [Collection(nameof(SpeedTests))]
    public class Speed
    {
        [Fact]
        public void ThousandsOfNotesAndRulesAreCopiedInGoodTime()
        {
            var c = new Calc("hu-HU");
            const int n = 3000;
            c.Book.History.Run("x", () =>
            {
                for (var i = 0; i < n; i++)
                {
                    c.Book.Put(c.S, i, 0, new Cell(i, null, 0));
                }
                c.Book.SetXml(c.S, new XElement(c.S.Xml.Name, c.S.Xml.Attributes(), c.S.Xml.Elements().TakeWhile(e => e.Name.LocalName != "pageMargins"),
                    Enumerable.Range(0, n).Select(i => XElement.Parse($"<conditionalFormatting xmlns=\"{Sheet.Ns}\" sqref=\"A{i + 1}\"><cfRule type=\"cellIs\" priority=\"{i + 1}\" operator=\"greaterThan\"><formula>{i}</formula></cfRule></conditionalFormatting>")), c.S.Xml.Elements().SkipWhile(e => e.Name.LocalName != "pageMargins")));
            });
            c.Ed.SetNote(c.S, At("A1"), "jegyzet");
            c.Ed.Fill(c.S, Calc.Range("A1"), Calc.Range("A1"));
            c.Ed.Paste(c.Ed.Copy(c.S, Calc.Range("A1")), c.S, Calc.Range("C1:C" + n));
            Assert.Equal(n + 1, c.S.Notes.Count);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            c.Ed.Paste(c.Ed.Copy(c.S, Calc.Range("A1:C" + n)), c.S, Calc.Range("F1"));
            Assert.Equal(2 * (n + 1), c.S.Notes.Count);
            Assert.True(clock.Elapsed.TotalSeconds < 15, $"{clock.Elapsed.TotalSeconds:0.0} s");
        }
    }
}
