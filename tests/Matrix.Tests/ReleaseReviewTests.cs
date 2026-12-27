// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Matrix.Common.Files;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Charts;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Files.Foreign;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;
using Matrix.Sheets.Shapes;
using Xunit;
using static Matrix.Tests.ForeignSample;

namespace Matrix.Tests;

/// <summary>What the review before 0.3.0 has found: wrong numbers, files Excel would take for damaged, and files made to keep the program busy for hours.</summary>
public class ReleaseReviewTests
{
    private static readonly CultureInfo Hu = CultureInfo.GetCultureInfo("hu-HU");
    private static readonly XNamespace N = "http://schemas.openxmlformats.org/spreadsheetml/2006/main", C = "http://schemas.openxmlformats.org/drawingml/2006/chart";

    private static Area R(string a) => Calc.Range(a);

    private static byte[] Saved(Workbook book)
    {
        var saved = XlsxWriter.Write(book);
        PreservationTests.AssertValid(saved);
        XlsxWriter.Verify(book, saved);
        return saved;
    }

    /// <summary>So long nothing here may take, even on a busy computer; without the limits it would be minutes or hours.</summary>
    private static void Soon(Action act, int seconds = 20)
    {
        var clock = Stopwatch.StartNew();
        act();
        Assert.True(clock.Elapsed.TotalSeconds < seconds, $"{clock.Elapsed.TotalSeconds:0.0} s");
    }

    // ---- Numbers ----

    /// <summary>All measured in Excel: the first place where they differ decides, a hyphen comes after an apostrophe, and both after a letter.</summary>
    [Theory]
    [InlineData("A-1-12", "A-11-2", 1)]
    [InlineData("co-op", "coop", 1)]
    [InlineData("co-op", "co'op", 1)]
    [InlineData("-ab", "ab-", 1)]
    [InlineData("ab--", "a-b", -1)]
    [InlineData("a-b", "ab''", 1)]
    [InlineData("a'b", "ab--", 1)]
    [InlineData("a'b'", "a-b-", -1)]
    [InlineData("a-bc-", "a--bc", -1)]
    [InlineData("10-1-1", "1-01-1", -1)]
    [InlineData("a-bc", "A-b-c", -1)]
    [InlineData("a''b", "a-b", -1)]
    [InlineData("a-B", "A-b", 0)]
    [InlineData("A-11-2", "B-11-2", -1)]
    public void CodesWithHyphensAreNotTheSame(string a, string b, int order)
    {
        var c = new Calc("hu-HU").Fill("A1", $"{a}|{b}".Replace("-ab|", "'-ab|"));
        c["C1"] = "=A1=B1";
        c["C2"] = "=A1<B1";
        c["C3"] = "=A1>B1";
        c["C4"] = "=DARABTELI(B1:B1;A1)";
        c["C5"] = "=SZÁM(HOL.VAN(A1;B1:B1;0))";
        Assert.Equal(order == 0 ? "TRUE|FALSE|FALSE|1|TRUE" : $"FALSE|{(order < 0 ? "TRUE" : "FALSE")}|{(order > 0 ? "TRUE" : "FALSE")}|0|FALSE", string.Join('|', Enumerable.Range(1, 5).Select(i => c["C" + i])));
    }

    [Fact]
    public void APriceIsFoundByItsOwnCode()
    {
        var c = new Calc("hu-HU").Fill("A1", "A-1-12|100/A-11-2|5");
        c["D1"] = "=FKERES(\"A-11-2\";A1:B2;2;HAMIS)";
        c["D2"] = "=SZUMHA(A:A;\"A-11-2\";B:B)";
        Assert.Equal("5|5", $"{c["D1"]}|{c["D2"]}");
    }

    [Fact]
    public void AWholeColumnIsFollowedWhereverItGoes()
    {
        var c = new Calc().Fill("B1", "1/2/3/4");
        c["F1"] = "=SUM(B:B)";
        c["F2"] = "=SUM(B:C)";
        c["H50"] = "7";
        c.Ed.DefineName("all", c.S, R("B:B"));
        c.Ed.Paste(c.Ed.Cut(c.S, R("B:B")), c.S, R("H:H"));
        // In Excel as well what was in the new place is gone, down to the last row, and a reference to more columns stays.
        Assert.Equal("=SUM(H:H)|10|0||", $"{c.Formula("F1")}|{c["F1"]}|{c["F2"]}|{c["B1"]}|{c["H50"]}");
        Assert.Equal("Sheet1!$H:$H", c.Book.FindName("all", null)!.Text);
        c.Book.History.Undo();
        Assert.Equal("=SUM(B:B)|10|10|1|7", $"{c.Formula("F1")}|{c["F1"]}|{c["F2"]}|{c["B1"]}|{c["H50"]}");
        // Rows, and another sheet with more in it than what comes.
        c["J1"] = "=SUM(2:2)";
        c.Ed.AddSheet(1);
        var other = c.Book.Sheets[1];
        for (var r = 0; r < 30; r++)
        {
            c.Ed.SetInput(other, r, 1, "9");
        }
        c.Ed.Paste(c.Ed.Cut(c.S, R("B:B")), other, R("B:B"));
        Assert.Equal((4, 10.0), (other.Cells.In(R("B:B")).Count(), c.S.ValueAt(0, 5).Number));
        c.Book.History.Undo();
        c.Ed.Paste(c.Ed.Cut(c.S, R("2:2")), c.S, R("9:9"));
        // (The second row has a sum of its own as well, 10.)
        Assert.Equal("=SUM(9:9)|12", $"{c.Formula("J1")}|{c["J1"]}");
        // What is repeated on every page of a sheet does not go to another sheet with the row.
        c.Book.History.Undo();
        c.Ed.SetPage(c.S, PageSettings.Of(c.S) with { TitleRows = (0, 0), PrintArea = R("A1:F20") });
        string BuiltIn() => string.Join(' ', c.Book.Names.Where(n => n.IsBuiltIn).Select(n => n.Text));
        c.Ed.Paste(c.Ed.Cut(c.S, R("1:1")), other, R("40:40"));
        Assert.Equal("Sheet1!$A$1:$F$20 Sheet1!$1:$1", BuiltIn());
        Saved(c.Book);
    }

    private static (Workbook Book, Func<string, string> Shown) Read(string text)
    {
        var book = ForeignFile.Open(Encoding.UTF8.GetBytes(text), Hu, "lista").Book;
        var ed = new Editor(book);
        return (book, a => ed.Shown(book.Sheets[0], Calc.At(a).Row, Calc.At(a).Col).Replace((char)160, ' '));
    }

    [Theory]
    [InlineData("Sorszám;Megnevezés;Összeg\n1.;Áram;12.500\n2.;Víz;4.300\n3.;Gáz;8.100\n", "C2", 12500)]
    [InlineData("Hónap;Összeg\n2026.10;12.500 Ft\n2026.11;4.300 Ft\n", "B2", 12500)]
    [InlineData("<table><tr><td>Sorszám<td>Összeg<tr><td>1.<td>12.500 Ft<tr><td>2.<td>4.300 Ft</table>", "B2", 12500)]
    // Decimals that are some stay some.
    [InlineData("Sorszám;Összeg\n1.;12.50\n2.;4.30\n", "B2", 12.5)]
    public void TheNumbersOfTheLinesDoNotSayWhereDecimalsBegin(string text, string cell, double value)
    {
        var (book, _) = Read(text);
        Assert.Equal(value, book.Sheets[0].ValueAt(Calc.At(cell).Row, Calc.At(cell).Col).Number);
    }

    [Theory]
    [InlineData("Dátum;Összeg\n10/12/2026;1\n24/12/2026;2\n05/12/2026;3\nÖsszesen;6\n")]
    [InlineData("<table><tr><td>Dátum<td>Összeg<tr><td>10/12/2026<td>1<tr><td>24/12/2026<td>2<tr><td>05/12/2026<td>3<tr><td>Összesen<td>6</table>")]
    public void DaysAboveASumAreReadAsDaysOfOneKind(string text)
    {
        var (_, shown) = Read(text);
        Assert.Equal("2026. 12. 10.|2026. 12. 24.|2026. 12. 05.|Összesen", $"{shown("A2")}|{shown("A3")}|{shown("A4")}|{shown("A5")}");
    }

    [Fact]
    public void NumbersOfChaptersAreNoDays()
    {
        var (book, _) = Read("Fejezet;Cím\n1.2.13;Egy\n1.13.2;Kettő\nVége;Három\n");
        Assert.All(new[] { 1, 2 }, r => Assert.True(book.Sheets[0].ValueAt(r, 0).IsText));
    }

    [Fact]
    public void AnEarlyHourIsATimeLikeALateOne()
    {
        var (book, _) = Read("Kezdés;Kód\n08:30;0815\n10:15;0930\n");
        Assert.Equal((8.5, 10.25), (Math.Round(book.Sheets[0].ValueAt(1, 0).Number * 24, 9), Math.Round(book.Sheets[0].ValueAt(2, 0).Number * 24, 9)));
        Assert.Equal("0815", book.Sheets[0].ValueAt(1, 1).Text);
    }

    [Fact]
    public void EveryAmountKeepsItsCurrency()
    {
        var (book, shown) = Read("Név;Egyenleg\nFolyó;120 000 Ft\nDeviza;350,00 EUR\nMás;12,50\n");
        Assert.Equal(120000, book.Sheets[0].ValueAt(1, 1).Number);
        Assert.Contains("Ft", shown("B2"), StringComparison.Ordinal);
        Assert.Contains("EUR", shown("B3"), StringComparison.Ordinal);
        Assert.Equal("12,50", shown("B4"));
    }

    [Theory]
    [InlineData("899 Ft|899/2199 Ft|/12 500 Ft|", "2199|12500")]
    [InlineData("'Tej 899|899/'Vaj 2 199|/'Hal 12 500|", "2199|12500")]
    [InlineData("'899 Ft|899/'2 199 Ft|/'12 500 Ft|", "2199|12500")]
    // A word that begins with a number, or has one in it, is still a word.
    [InlineData("'1001 Kiss|'1001/'A204 Nagy|/'77 Tóth|", "A204|77")]
    // (Excel takes the 12 of the second one, too; here it is what stands before the space.)
    [InlineData("'12 Fő utca|'12/'12-A Kossuth utca|/'7-9 Piac tér|", "12-A|7-9")]
    public void AnAmountIsTakenWhole(string rows, string expected)
    {
        var c = new Calc("hu-HU").Fill("A1", rows);
        c.Ed.FillByExample(c.S, new CellPos(0, 1));
        Assert.Equal(expected, $"{c["B2"]}|{c["B3"]}");
    }

    // ---- Files Excel would take for damaged, or something lost ----

    [Fact]
    public void AChartKeepsItsUsualAxesWhateverItWas()
    {
        var c = new Calc("hu-HU").Fill("A1", "x|A|B/jan|1|100/feb|2|300/már|3|200");
        c.Ed.AddChart(c.S, new ChartForm(ChartKind.Column), c.Ed.ChartSourceFor(c.S, [R("A1:C4")]), "", ShapeTests.Place("F2", "L14"));
        Drawing Only() => Assert.Single(Drawing.Of(c.S));
        List<XElement> Axes() => [.. c.Book.Package!.Xml(Only().ChartPart!)!.Descendants().Where(e => e.Name == C + "catAx" || e.Name == C + "valAx")];
        void Sound()
        {
            var ids = Axes().Select(a => (string)a.Element(C + "axId")!.Attribute("val")!).ToList();
            Assert.Equal(ids.Count, ids.Distinct().Count());
            Assert.Contains(Axes(), a => a.Name == C + "catAx" && (string?)a.Element(C + "delete")?.Attribute("val") != "1");
            Saved(c.Book);
        }
        c.Ed.SetChartSeries(c.S, Only(), 1, ChartKind.Line, true);
        c.Ed.SetChartSeries(c.S, Only(), 0, ChartKind.Line, false);
        Sound();
        // The group of the other axis stands first in the file by now.
        c.Ed.SetChartForm(c.S, Only(), new ChartForm(ChartKind.Column));
        Assert.Equal(2, Axes().Count);
        Sound();
        c.Ed.SetChartSeries(c.S, Only(), 1, ChartKind.Line, true);
        Assert.Equal(4, Axes().Count);
        Sound();
        // Only what stood at the axis on the right is left.
        c.Ed.SetChartSource(c.S, Only(), c.Ed.ChartSourceFor(c.S, [R("A1:A4"), R("C1:C4")]));
        Assert.Equal(2, Axes().Count);
        Sound();
    }

    [Fact]
    public void AGroupWithAChartInItIsNotCopiedInHalves()
    {
        var c = new Calc("hu-HU").Fill("A1", "x|1/y|2");
        c.Ed.AddShape(c.S, "rect", ShapeTests.Place("B5", "D9"), "Egy");
        c.Ed.AddChart(c.S, new ChartForm(ChartKind.Column), c.Ed.ChartSourceFor(c.S, [R("A1:B2")]), "", ShapeTests.Place("F2", "L14"));
        var package = c.Book.Package!.Clone();
        var part = package.RelOfKind(c.S.Part!, "drawing")!.Target;
        var root = package.Xml(part)!;
        XNamespace d = root.Name.Namespace, a = "http://schemas.openxmlformats.org/drawingml/2006/main";
        var (shape, frame) = (root.Descendants(d + "sp").Single(), root.Descendants(d + "graphicFrame").Single());
        frame.Remove();
        var anchor = shape.Parent!;
        shape.ReplaceWith(new XElement(d + "grpSp", new XElement(d + "nvGrpSpPr", new XElement(d + "cNvPr", new XAttribute("id", 90), new XAttribute("name", "Csoport")), new XElement(d + "cNvGrpSpPr")), new XElement(d + "grpSpPr",
            new XElement(a + "xfrm", new XElement(a + "off", new XAttribute("x", 0), new XAttribute("y", 0)), new XElement(a + "ext", new XAttribute("cx", 1000), new XAttribute("cy", 1000)), new XElement(a + "chOff", new XAttribute("x", 0), new XAttribute("y", 0)), new XElement(a + "chExt", new XAttribute("cx", 1000), new XAttribute("cy", 1000)))), new XElement(shape), frame));
        root.Elements().Where(e => e != anchor).Remove();
        package.Set(part, root);
        c.Book.History.Run("undo.shape", () => c.Book.SetPackage(package));
        var group = Assert.Single(Drawing.Of(c.S));
        Assert.Equal(DrawingKind.Shape, group.Kind);
        Assert.Equal("refused.shapeHolds", Assert.Throws<EditRefusedException>(() => c.Ed.CopyShape(c.S, group)).Key);
        Assert.Equal("refused.shapeHolds", Assert.Throws<EditRefusedException>(() => c.Ed.CopyShape(c.S, group, cut: true)).Key);
        Assert.Single(Drawing.Of(c.S));
    }

    private static Workbook WithStyles(Action<XElement> change)
    {
        var c = new Calc("hu-HU").Fill("A1", "egy/kettő/három");
        var package = OoxmlPackage.Read(Saved(c.Book));
        var part = package.RelOfKind(package.MainPart!, "styles")!.Target;
        var xml = package.Xml(part)!;
        change(xml);
        package.Set(part, xml);
        return XlsxReader.Read(package.ToBytes(), Hu);
    }

    private static CellStyle LookAt(Workbook book, string cell) => book.Styles[book.Sheets[0].StyleAt(Calc.At(cell).Row, Calc.At(cell).Col)];

    [Theory]
    [InlineData("cellStyles")]
    [InlineData("cellStyleXfs", "cellStyles")]
    public void AFileWithoutNamedStylesGetsThem(params string[] missing)
    {
        var book = WithStyles(x => x.Elements().Where(e => missing.Contains(e.Name.LocalName)).Remove());
        var ed = new Editor(book);
        var s = book.Sheets[0];
        var normal = ed.CellStyles.Single(x => x.BuiltIn == 0);
        Assert.Equal(0, normal.Xf);
        ed.ApplyStyle(s, [R("A1")], ed.CellStyles.Single(x => x.BuiltIn == 26));
        ed.ApplyStyle(s, [R("A2")], ed.CellStyles.Single(x => x.BuiltIn == 0));
        // The ordinary cells stay ordinary.
        Assert.Equal((true, null, null), (LookAt(book, "A1").Fill is not null, LookAt(book, "A2").Fill, LookAt(book, "A3").Fill));
        Assert.Equal((26, null, null), (ed.CellStyleAt(s, 0, 0)?.BuiltIn, ed.CellStyleAt(s, 1, 0)?.BuiltIn, ed.CellStyleAt(s, 2, 0)?.BuiltIn));
        var again = XlsxReader.Read(Saved(book), Hu);
        var list = book.Styles.CellStylesXml!.Elements().Select(e => ((string?)e.Attribute("builtinId"), (string?)e.Attribute("xfId"))).ToList();
        Assert.Equal(list.Count, list.Distinct().Count());
        Assert.Equal(list.Count, list.Select(e => e.Item2).Distinct().Count());
        Assert.Null(LookAt(again, "A3").Fill);
    }

    [Fact]
    public void StylesThatLookTheSameAreTwoAllTheSame()
    {
        var c = new Calc("hu-HU").Fill("A1", "egy/kettő/három");
        c.Ed.SetStyle(c.S, [R("A1")], new StyleChange { Bold = true });
        c.Ed.SetStyle(c.S, [R("A2")], new StyleChange { Bold = true });
        c.Ed.KeepStyle("Első", c.S, 0, 0);
        c.Ed.KeepStyle("Második", c.S, 1, 0);
        Assert.Equal(("Első", "Második"), (c.Ed.CellStyleAt(c.S, 0, 0)?.Name, c.Ed.CellStyleAt(c.S, 1, 0)?.Name));
        // One changes, the other does not; one goes, the other stays.
        c.Ed.SetStyle(c.S, [R("A1")], new StyleChange { Fill = 0xFFFF00 });
        c.Ed.KeepStyle("Első", c.S, 0, 0, replace: true);
        Assert.Null(LookAt(c.Book, "A2").Fill);
        c.Ed.DeleteStyle("Első", c.S);
        Assert.Equal("Második", c.Ed.CellStyleAt(c.S, 1, 0)?.Name);
        Assert.Equal(["Második"], c.Ed.CellStyles.Where(x => x.IsOwn).Select(x => x.Name));
        Saved(c.Book);
        // Older files may have two names for one format: then taking one away leaves the other to its cells.
        var book = WithStyles(x =>
        {
            x.Element(N + "cellStyleXfs")!.Add(new XElement(N + "xf", new XAttribute("numFmtId", 0), new XAttribute("fontId", 0), new XAttribute("fillId", 0), new XAttribute("borderId", 0)));
            var list = x.Element(N + "cellStyles")!;
            list.Add(new XElement(N + "cellStyle", new XAttribute("name", "Egyik"), new XAttribute("xfId", 1)), new XElement(N + "cellStyle", new XAttribute("name", "Másik"), new XAttribute("xfId", 1)));
            x.Element(N + "cellXfs")!.Elements().Last().SetAttributeValue("xfId", 1);
        });
        var ed = new Editor(book);
        ed.DeleteStyle("Másik", book.Sheets[0]);
        Assert.Equal(["Egyik"], ed.CellStyles.Where(x => x.IsOwn).Select(x => x.Name));
        Saved(book);
    }

    [Fact]
    public void ANameTheFileHasInAnotherLanguageIsTaken()
    {
        var book = WithStyles(x =>
        {
            x.Element(N + "cellStyleXfs")!.Add(new XElement(N + "xf", new XAttribute("numFmtId", 0), new XAttribute("fontId", 0), new XAttribute("fillId", 0), new XAttribute("borderId", 0)));
            x.Element(N + "cellStyles")!.Add(new XElement(N + "cellStyle", new XAttribute("name", "Total"), new XAttribute("xfId", 1), new XAttribute("builtinId", 25)));
        });
        var ed = new Editor(book);
        Assert.Equal("refused.styleTaken", Assert.Throws<EditRefusedException>(() => ed.KeepStyle("total", book.Sheets[0], 0, 0)).Key);
        ed.KeepStyle("Végösszeg", book.Sheets[0], 0, 0);
        Saved(book);
    }

    [Fact]
    public void AChartOfANameFollowsItsNewName()
    {
        var c = new Calc("hu-HU").Fill("A1", "x|1/y|2/z|3");
        c.Ed.DefineName("Eladás", c.S, R("B1:B3"));
        c.Ed.AddChart(c.S, new ChartForm(ChartKind.Column), c.Ed.ChartSourceFor(c.S, [R("A1:B3")]), "", ShapeTests.Place("F2", "L14"));
        var part = Assert.Single(Drawing.Of(c.S)).ChartPart!;
        var package = c.Book.Package!.Clone();
        var xml = package.Xml(part)!;
        var values = xml.Descendants(C + "val").Single().Descendants(C + "f").Single();
        // So Excel writes it.
        values.Value = "[0]!Eladás";
        package.Set(part, xml);
        c.Book.History.Run("undo.chart", () => c.Book.SetPackage(package));
        c.Ed.SetName(c.Book.FindName("Eladás", null), "Forgalom", null, c.S, new CellPos(0, 0));
        string Now() => c.Book.Package!.Xml(part)!.Descendants(C + "val").Single().Descendants(C + "f").Single().Value;
        Assert.Equal("[0]!Forgalom", Now());
        c.Book.History.Undo();
        Assert.Equal("[0]!Eladás", Now());
    }

    [Fact]
    public void ANameGivenToOtherCellsKeepsWhatIsWrittenAboutIt()
    {
        var c = new Calc("hu-HU").Fill("A1", "1/2");
        c.Ed.SetName(null, "kulcs", "=A1", c.S, new CellPos(0, 0), comment: "Az áfa kulcsa");
        c.Ed.DefineName("kulcs", c.S, R("A2"));
        Assert.Contains(c.Book.FindName("kulcs", null)!.Attributes, a => a.Name == "comment" && a.Value == "Az áfa kulcsa");
    }

    /// <summary>Found by the long random run and Excel: the whole file is damaged when a result fills several cells of a table.</summary>
    [Fact]
    public void AResultOfSeveralCellsDoesNotStandInATable()
    {
        var c = new Calc("hu-HU").Fill("A1", "Név|Szám/a|1/b|2/a|3");
        c.Ed.MakeTable(c.S, R("A1:B4"), true);
        c["F2"] = "=EGYEDI(A2:A4)";
        Assert.Equal("a|b", $"{c["F2"]}|{c["F3"]}");
        // Beside the table, which grows with it: no room, as in Excel.
        c.Ed.Paste(c.Ed.Cut(c.S, R("F2")), c.S, R("B2"));
        Assert.Equal("#KIBONTÁS!|2", $"{c.Shown("B2")}|{c["B3"]}");
        Saved(c.Book);
        c.Book.History.Undo();
        Assert.Equal("a|b", $"{c["F2"]}|{c["F3"]}");
        // Outside, but reaching into it from above.
        var d = new Calc("hu-HU").Fill("A5", "Név|Szám/a|/b|/a|");
        d.Ed.MakeTable(d.S, R("A5:B8"), true);
        d["D1"] = "=SORSZÁMLISTA(3)";
        Assert.Equal("3", d["D3"]);
        d.Ed.Paste(d.Ed.Cut(d.S, R("D1")), d.S, R("B4"));
        Assert.Equal("#KIBONTÁS!", d.Shown("B4"));
        Saved(d.Book);
        // One formula entered for several cells is refused: there is no such error for it.
        d.Book.History.Undo();
        d.Ed.Paste(ArrayAt(d, "H1:H2"), d.S, R("J1"));
        Assert.Equal("refused.arrayInTable", Assert.Throws<EditRefusedException>(() => d.Ed.Paste(d.Ed.Copy(d.S, R("H1:H2")), d.S, R("B6"))).Key);
        Assert.Equal("refused.arrayInTable", Assert.Throws<EditRefusedException>(() => d.Ed.Paste(d.Ed.Cut(d.S, R("H1:H2")), d.S, R("B6"))).Key);
        Saved(d.Book);

        static Clip ArrayAt(Calc c, string cells)
        {
            var (a, at) = (R(cells), R(cells).TopLeft);
            Assert.True(Parser.TryParse("{1;2}", FormulaSyntax.English, at.Row, at.Col, out var tree));
            c.Book.History.Run("undo.type", () => c.Book.Put(c.S, at.Row, at.Col, new Cell(CellValue.Empty, new Formula(tree!, null, FormulaKind.Array, a), 0)));
            return c.Ed.Copy(c.S, a);
        }
    }

    [Fact]
    public void WhatIsPutRightInSpellingNeverBecomesAFormula()
    {
        // The second one was no formula at all, and the program told of a fault.
        foreach (var with in (string[])["=A1", "=A1 (", "+A1", "2026.12.26", "'5"])
        {
            var c = new Calc("hu-HU").Fill("A1", "7/asztla lap/asztla");
            var walk = new SpellWalk(c.Ed, c.S, [R("A2:A3")], t => t.StartsWith("asztla", StringComparison.Ordinal) ? [(0, 6)] : [], _ => false);
            Assert.NotNull(walk.Next());
            walk.Fix(with);
            Assert.NotNull(walk.Next());
            walk.Fix(with);
            Assert.Equal($"7|{with} lap|{with}", $"{c["A1"]}|{c["A2"]}|{c["A3"]}");
            Assert.All((CellPos[])[new(1, 0), new(2, 0)], p => Assert.True(c.S.Cells.Get(p.Row, p.Col) is { Formula: null, Constant.IsText: true }));
        }
    }

    [Fact]
    public void ATextLongerThanExcelTakesIsRefusedInAFormula()
    {
        var c = new Calc("hu-HU");
        var (fits, longer) = (new string('a', 255), new string('a', 256));
        c["A1"] = $"=\"{fits}\"&1";
        Assert.Equal(fits + "1", c["A1"]);
        Assert.Equal("Typing_LongText", Assert.Throws<FormulaException>(() => c["A2"] = $"=HA(1;\"{longer}\";2)").Key);
        // From a file the result stays, and it is told that a formula was left out.
        var book = ForeignFile.Open(Ods(Content(Lap(Row($"<table:table-cell table:formula=\"of:=[.B1]&amp;&quot;{longer}&quot;\" office:value-type=\"string\"><text:p>kész</text:p></table:table-cell>", ForeignSample.Text("b"))))), Hu, "x").Book;
        Assert.Equal("kész", book.Sheets[0].ValueAt(0, 0).Text);
        Assert.Null(book.Sheets[0].Cells.Get(0, 0)!.Formula);
        Assert.Equal(1, book.LostFormulas);
        Saved(book);
    }

    // ---- Files that would keep the program busy ----

    [Fact]
    public void APictureThatFillsManyShapesIsThereOnce()
    {
        var c = new Calc("hu-HU");
        c.Ed.AddShape(c.S, "rect", ShapeTests.Place("B2", "D6"), "Egy");
        var package = OoxmlPackage.Read(Saved(c.Book));
        var part = package.PartNames.First(p => p.StartsWith("xl/drawings/drawing", StringComparison.Ordinal));
        package.Set("xl/media/image1.png", [.. Png, .. new byte[5_000_000]], "image/png");
        var id = package.AddRel(part, "http://schemas.openxmlformats.org/officeDocument/2006/relationships/image", "xl/media/image1.png");
        var root = package.Xml(part)!;
        XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main", r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        var anchor = root.Elements().Single();
        anchor.Descendants().Where(e => e.Name.LocalName is "solidFill" && e.Parent!.Name.LocalName == "spPr").Remove();
        anchor.Descendants().Where(e => e.Name.LocalName is "prstGeom").ToList().ForEach(e => e.AddAfterSelf(new XElement(a + "blipFill", new XElement(a + "blip", new XAttribute(r + "embed", id)), new XElement(a + "stretch", new XElement(a + "fillRect")))));
        for (var i = 0; i < 300; i++)
        {
            root.Add(new XElement(anchor));
        }
        package.Set(part, root);
        // Out of a file, where it is packed: it is unpacked anew whenever somebody asks for it.
        var sheet = XlsxReader.Read(package.ToBytes(), Hu).Sheets[0];
        var before = GC.GetAllocatedBytesForCurrentThread();
        var all = ShapePicture.Of(sheet, Drawing.Of(sheet));
        Assert.Equal(301, all.Count);
        Assert.Single(all.Values.Select(s => Assert.IsType<PictureFill>(s.Fill).Image).Distinct(ReferenceEqualityComparer.Instance));
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 300_000_000);
    }

    [Fact]
    public void AGroupCannotMakeItsShapesEndless()
    {
        ShapePart part = new() { Box = new ShapeBox(0, 0, 1e12, 1e12), Preset = "rect" };
        for (var i = 0; i < 100; i++)
        {
            part = new ShapePart { Box = new ShapeBox(0, 0, 1e12, 1e12), Inside = new ShapeBox(0, 0, 1, 1), Children = [part], Turn = 30 };
        }
        Assert.All(part.In(new ShapeBox(0, 0, 100, 100)), p => Assert.True(Math.Abs(p.Box.X) < 1e8 && Math.Abs(p.Box.Y) < 1e8 && p.Box.Width is > 0 and < 1e8 && p.Box.Height is > 0 and < 1e8, p.Box.ToString()));
    }

    [Fact]
    public void PartsThatLeadFromOneToTheNextAreCopiedWithoutEnd()
    {
        var c = new Calc("hu-HU").Fill("A1", "x|1/y|2");
        c.Ed.AddChart(c.S, new ChartForm(ChartKind.Column), c.Ed.ChartSourceFor(c.S, [R("A1:B2")]), "", ShapeTests.Place("F2", "L14"));
        var package = c.Book.Package!.Clone();
        var before = Assert.Single(Drawing.Of(c.S)).ChartPart!;
        const int many = 6000;
        for (var i = 0; i < many; i++)
        {
            package.Set($"xl/more/p{i}.xml", "<x/>"u8.ToArray(), "application/xml");
            package.AddRel(before, "urn:next", $"xl/more/p{i}.xml");
            before = $"xl/more/p{i}.xml";
        }
        c.Book.History.Run("undo.chart", () => c.Book.SetPackage(package));
        // On a small stack: inside each other they would end the whole program.
        Exception? wrong = null;
        var thread = new Thread(() =>
        {
            try
            {
                c.Ed.PasteChart(c.Ed.CopyChart(c.S, Drawing.Of(c.S)[0]), c.S, ShapeTests.Place("F20", "L34"));
            }
            catch (Exception e)
            {
                wrong = e;
            }
        }, 512 * 1024);
        thread.Start();
        thread.Join();
        Assert.Null(wrong);
        Assert.Equal(2, Drawing.Of(c.S).Count);
    }

    /// <summary>Measured by themselves: other tests at the same time would be measured, too.</summary>
    [Trait("Category", "Speed")]
    [Collection(nameof(SpeedTests))]
    public class Speed
    {
        [Fact]
        public void ManyRulesForManyCellsStaySmall()
        {
            var cells = string.Join(' ', Enumerable.Range(1, 3000).Select(i => $"Lap.A{i * 2}"));
            var rules = string.Concat(Enumerable.Range(0, 3000).Select(i => $"<calcext:condition calcext:value=\"={i}\" calcext:apply-style-name=\"s\" calcext:base-cell-address=\"Lap.A2\"/>"));
            var file = Ods(Content($"<table:table table:name=\"Lap\">{Row(Number("1"))}<calcext:conditional-formats><calcext:conditional-format calcext:target-range-address=\"{cells}\">{rules}</calcext:conditional-format></calcext:conditional-formats></table:table>", "<style:style style:name=\"s\" style:family=\"table-cell\"><style:table-cell-properties fo:background-color=\"#00ff00\"/></style:style>"));
            Soon(() =>
            {
                var book = ForeignFile.Open(file, Hu, "x").Book;
                var all = book.Sheets[0].Xml.Elements(N + "conditionalFormatting").ToList();
                Assert.Single(all);
                Assert.Equal(3000, all[0].Elements().Count());
                Saved(book);
            });
        }

        [Fact]
        public void MergedCellsGiveWayToArraysAndToEachOther()
        {
            static string List(IEnumerable<Area> all) => string.Join(' ', all.Select(a => A1.Range(a)));
            Assert.Equal("A1:B2 C1:D1 A3:D4", List(NewSheet.Apart([R("A1:B2"), R("B2:C3"), R("C1:D1"), R("A3:D4"), R("D4:E9")])));
            Assert.Equal("F1:G1 A9:B9", List(NewSheet.Apart([R("A1:B5"), R("F1:G1"), R("A9:B9"), R("D4:E6")], [R("B3:C3"), R("E1:E5"), R("A20:B21")])));
            // Whatever they are: the quick way finds what asking each of them would.
            var random = new Random(36);
            for (var round = 0; round < 300; round++)
            {
                Area Any(int most) => new Area(random.Next(40), random.Next(20), 0, 0) is var a ? a with { Row2 = a.Row1 + random.Next(most), Col2 = a.Col1 + random.Next(most) } : default;
                var arrays = new List<Area>();
                for (var i = 0; i < 12; i++)
                {
                    var one = Any(6);
                    if (!arrays.Exists(one.Overlaps))
                    {
                        arrays.Add(one);
                    }
                }
                var merges = Enumerable.Range(0, 40).Select(_ => Any(7)).ToList();
                var kept = NewSheet.Apart(merges, arrays);
                Assert.All(kept, k => Assert.True(!k.IsSingle && merges.Contains(k) && !arrays.Exists(a => !a.IsSingle && a.Overlaps(k)) && kept.Count(k.Overlaps) == 1));
                var alone = NewSheet.Apart(merges);
                Assert.Equal(alone.Where(k => !arrays.Exists(a => !a.IsSingle && a.Overlaps(k))), kept);
                Assert.All(merges.Where(m => !m.IsSingle && !alone.Contains(m)), m => Assert.Contains(alone, k => k.Overlaps(m)));
            }
            Soon(() => Assert.Equal(200_000, NewSheet.Apart(Enumerable.Range(0, 200_000).Select(i => new Area(i / 1000 * 2, i % 1000 * 3, (i / 1000 * 2) + 1, (i % 1000 * 3) + 1)), [.. Enumerable.Range(0, 100_000).Select(i => new Area(1000 + (i / 1000), i % 1000 * 3, 1000 + (i / 1000), (i % 1000 * 3) + 1))]).Count));
        }

        [Fact]
        public void AWebPageWithEndlessRulesIsReadSoon()
        {
            var rule = string.Concat(Enumerable.Repeat("color:red;border:1px solid blue;", 110));
            var css = string.Concat(Enumerable.Range(0, 20).Select(i => $".c{i}{{{rule}}} td.c{i}{{{rule}}}"));
            var cell = $"<td class=\"{string.Join(' ', Enumerable.Range(0, 20).Select(i => "c" + i))}\">1";
            Soon(() =>
            {
                var book = ForeignFile.Open(Encoding.UTF8.GetBytes($"<html><style>{css}</style><table>{string.Concat(Enumerable.Repeat("<tr>" + string.Concat(Enumerable.Repeat(cell, 20)), 500))}</table></html>"), Hu, "x").Book;
                Assert.Equal(10_000, book.Sheets[0].Cells.In(Area.Whole).Count());
                Assert.Equal(0xFF0000, book.Styles[book.Sheets[0].StyleAt(0, 0)].Color?.Value);
            });
            Soon(() => Assert.True(ForeignFile.Open(Encoding.UTF8.GetBytes("<table><tr><td>" + string.Concat(Enumerable.Repeat("a ", 3_000_000)) + "<td>2</table>"), Hu, "x").Book.Sheets[0].ValueAt(0, 1).IsNumber));
        }

        [Fact]
        public void NamesMadeOfNamesAreLookedAtOnce()
        {
            var c = new Calc();
            c["A1"] = "1";
            c.Ed.SetName(null, "n_20", "=Sheet1!$A$1", c.S, new CellPos(0, 0));
            for (var i = 19; i > 0; i--)
            {
                c.Ed.SetName(null, $"n_{i}", "=" + string.Join('+', Enumerable.Repeat($"n_{i + 1}", 8)), c.S, new CellPos(0, 0));
            }
            // Nobody could work it out; but it need not be, when a file that has its result is opened and something else is changed in it.
            c["B1"] = "=n_20";
            var package = OoxmlPackage.Read(Saved(c.Book));
            var part = package.PartNames.First(p => p.StartsWith("xl/worksheets/sheet", StringComparison.Ordinal));
            package.Set(part, Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(package.Bytes(part)!).Replace("<f>n_20</f>", "<f>n_1</f>", StringComparison.Ordinal)), package.TypeOf(part));
            var file = package.ToBytes();
            Soon(() =>
            {
                var book = XlsxReader.Read(file, Hu);
                Assert.Equal("n_1", book.Sheets[0].Cells.Get(0, 1)!.Formula!.Display(0, 1, FormulaSyntax.English).TrimStart('='));
                new Editor(book).SetInput(book.Sheets[0], 5, 5, "7");
                Assert.Equal("Sheet1!A1", string.Join(' ', FormulaTrace.Sources(book, book.Sheets[0], 0, 1, out _).Select(s => s.Sheet.Name + "!" + A1.Range(s.Area))));
            });
        }

        [Fact]
        public void ALongTextIsNoExample()
        {
            var c = new Calc("hu-HU");
            for (var r = 0; r < 3; r++)
            {
                c.Ed.SetInput(c.S, r, 0, new string('a', 32_000));
            }
            c["B1"] = new string('a', 200);
            Soon(() => Assert.StartsWith("refused.flash", Assert.Throws<EditRefusedException>(() => c.Ed.FillByExample(c.S, new CellPos(0, 1))).Key, StringComparison.Ordinal));
        }

        [Fact]
        public void BoxesOfNotesThatAreNeverClosedAreNoTrouble()
        {
            var open = string.Concat(Enumerable.Repeat("<v:shape id=\"x\">", 300_000));
            Soon(() => Assert.False(Vml.HasShapes("<xml>" + open + "</xml>")));
            Soon(() => Assert.Single(Vml.Shapes("<xml><v:shapetype id=\"t\"/>" + open + "</v:shape></xml>")));
            Assert.Equal("<xml><v:shapetype id=\"t\"></v:shapetype><v:shape>1</v:shape>|</xml>", Vml.WithoutNotes("<xml><v:shapetype id=\"t\"></v:shapetype><v:shape>1</v:shape>|<v:shape b=\"\"><x:ClientData ObjectType=\"Note\"><x:Row>1</x:Row><x:Column>2</x:Column></x:ClientData></v:shape></xml>", p => p == new CellPos(1, 2)));
        }
    }
}
