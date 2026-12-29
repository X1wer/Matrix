// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using Matrix.Common.Editing;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;
using Xunit;

namespace Matrix.Tests;

/// <summary>What the fifth reviewer of 0.4.0 has found about formulas, "what if" tables, cases and other workbooks.</summary>
public class FormulaLastTests
{
    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US"), Hu = CultureInfo.GetCultureInfo("hu-HU");

    private static CellPos P(string a1) => new(Calc.At(a1).Row, Calc.At(a1).Col);

    private static string Row(Workbook book, string area) => Calc.Range(area) is var a ? string.Join('|', Enumerable.Range(a.Row1, a.Rows).SelectMany(r => Enumerable.Range(a.Col1, a.Cols).Select(c => Calc.Text(book.Sheets[0].ValueAt(r, c))))) : "";

    private static Workbook Again(Workbook book) => XlsxReader.Read(XlsxWriter.Write(book), book.Culture);

    private static string Part(byte[] file, string name)
    {
        using var zip = new ZipArchive(new MemoryStream(file));
        using var r = new StreamReader(zip.GetEntry(name)!.Open());
        return r.ReadToEnd();
    }

    private static byte[] With(byte[] file, Func<string, bool> parts, Func<string, string> change)
    {
        var ms = new MemoryStream();
        ms.Write(file);
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Update, leaveOpen: true))
        {
            foreach (var entry in zip.Entries.Where(e => parts(e.FullName)).ToList())
            {
                string text;
                using (var r = new StreamReader(entry.Open()))
                {
                    text = r.ReadToEnd();
                }
                var name = entry.FullName;
                entry.Delete();
                using var w = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
                w.Write(change(text));
            }
        }
        return ms.ToArray();
    }

    /// <summary>The file as Excel would have written it, with other texts in it.</summary>
    private static byte[] OfExcel(Workbook book, params (string Old, string New)[] texts) =>
        With(XlsxWriter.Write(book), n => n.EndsWith(".xml", StringComparison.Ordinal), t => texts.Append((XlsxWriter.Application, "Microsoft Excel")).Aggregate(t, (x, y) => x.Replace(y.Item1, y.Item2, StringComparison.Ordinal)));

    private static void Table(Calc c, string area, string input) => c.Book.History.Run("table", () => c.Book.Put(c.S, Calc.Range(area).Row1, Calc.Range(area).Col1, new Cell(CellValue.Empty, DataTables.Make(Calc.Range(area), null, P(input)), 0)));

    // ---- 1. Two results on the same cells ----

    /// <summary>Rows between two spilled results are deleted: the lower one has no room any more. It must not write over the end of the upper one, nor stand in the file on the same cells.</summary>
    [Fact]
    public void DeletingRowsPutsNoResultOnAnother()
    {
        var c = new Calc();
        c["C2"] = "=SEQUENCE(6)";
        c["B9"] = "=SEQUENCE(1,3,100)";
        c["F1"] = "=SUM(C1:C20)";
        c.Ed.DeleteRows(c.S, 3, 2);
        Assert.Equal(("6", "#SPILL!", "21"), (c["C7"], c["B7"], c["F1"]));
        var sheet = Part(XlsxWriter.Write(c.Book), "xl/worksheets/sheet1.xml");
        Assert.Contains("ref=\"C2:C7\"", sheet);
        Assert.DoesNotContain("ref=\"B7:D7\"", sheet);
        c.Book.History.Undo();
        Assert.Equal(("6", "100", "102", "122"), (c["C7"], c["B9"], c["D9"], c["F1"]));
    }

    /// <summary>The same with columns, with results of Excel that stay, and with a file that already has them on each other.</summary>
    [Fact]
    public void AFileWithResultsOnEachOtherIsSortedOut()
    {
        var c = new Calc();
        c["C2"] = "=SEQUENCE(6)";
        c["B9"] = "=SEQUENCE(1,3,100)";
        var file = With(XlsxWriter.Write(c.Book), n => n == "xl/worksheets/sheet1.xml", t => t.Replace("ref=\"C2:C7\"", "ref=\"C2:C9\"").Replace("SEQUENCE(6)", "SEQUENCE(8)"));
        var book = XlsxReader.Read(file, En);
        Assert.Equal("#SPILL!", Row(book, "B9:B9"));
        var filled = book.Sheets[0].Cells.In(Area.Whole).Select(x => x.Cell.Formula?.Filled).OfType<Area>().ToList();
        Assert.True(filled.Count < 2 || !filled[0].Overlaps(filled[1]));
    }

    // ---- 2. A formula that spreads over what it reads itself ----

    /// <summary>The known one of the long random test: the results of B5 would lie in its own list. The round of working out began again and again (40 times), and the "what if" table was never worked out.</summary>
    [Fact]
    public void ATableBesideACircleIsWorkedOut()
    {
        var c = new Calc();
        c["B2"] = "k";
        c["B5"] = "7";
        c["G2"] = "=B5";
        c["F3"] = "1";
        c["F4"] = "2";
        c["F5"] = "3";
        Table(c, "G3:G5", "B2");
        Assert.Equal("7|7|7", Row(c.Book, "G3:G5"));
        c["B5"] = "=PIVOTBY(B2:B20,C2:C20,D2:D20,AVERAGE)";
        var live = Row(c.Book, "B5:B5") + " " + Row(c.Book, "G2:G5");
        Assert.Equal("#CIRCULAR! #CIRCULAR!|#CIRCULAR!|#CIRCULAR!|#CIRCULAR!", live);
        Assert.False(c.Ed.HasTablesBehind);
        var book = Again(c.Book);
        book.Calculator.RecalculateAll();
        Assert.Equal(live, Row(book, "B5:B5") + " " + Row(book, "G2:G5"));
    }

    /// <summary>Whatever is typed anywhere, a circle stays one: it does not come and go with every number.</summary>
    [Fact]
    public void ACircleDoesNotComeAndGo()
    {
        var c = new Calc();
        c["A1"] = "=SEQUENCE(3)+COUNT(INDIRECT(\"A2:A5\"))";
        var seen = new List<string> { Row(c.Book, "A1:A3") };
        for (var i = 1; i <= 4; i++)
        {
            c["C" + i] = "1";
            seen.Add(Row(c.Book, "A1:A3"));
        }
        Assert.Equal(["#CIRCULAR!||"], seen.Distinct());
    }

    /// <summary>What was in the circle is told when it is broken, also when that happens by undoing.</summary>
    [Fact]
    public void ABrokenCircleIsForgotten()
    {
        var c = new Calc();
        c["I6"] = "=TRANSPOSE(G1:G5)";
        Assert.Equal("0|0|0|0|0", Row(c.Book, "I6:M6"));
        c["E2"] = "=I6#";
        Assert.Equal("#CIRCULAR!", c["I6"]);
        c.Book.History.Undo();
        Assert.Equal("0|0|0|0|0", Row(c.Book, "I6:M6"));
    }

    /// <summary>A list that is longer in one of the trials of a table: something typed into its way counts there, though the list of now does not reach so far.</summary>
    [Fact]
    public void WhatStandsInTheWayOfATrialCounts()
    {
        var c = new Calc();
        c["A1"] = "1";
        c["B1"] = "=SEQUENCE(A1)";
        c["E1"] = "=B1";
        c["D2"] = "2";
        c["D3"] = "3";
        Table(c, "E2:E3", "A1");
        Assert.Equal("1|1", Row(c.Book, "E2:E3"));
        c["B3"] = "x";
        var live = Row(c.Book, "E2:E3");
        c.Book.Calculator.RecalculateAll();
        Assert.Equal(("1|#SPILL!", "1|#SPILL!"), (live, Row(c.Book, "E2:E3")));
    }

    // ---- 3. What finds its cells while it is worked out ----

    /// <summary>INDIRECT and OFFSET read a list that grows in the same moment: they have to see all of it.</summary>
    [Theory]
    [InlineData("=SUM(INDIRECT(\"B1:B9\"))", "6")]
    [InlineData("=SUM(OFFSET(B1,0,0,9,1))", "6")]
    [InlineData("=SUM(INDIRECT(\"B2:B9\"))", "5")]
    [InlineData("=SUM(B1:INDEX(B:B,9))", "6")]
    public void WhatHasJustSpilledIsRead(string formula, string expected)
    {
        var c = new Calc();
        c["A1"] = "1";
        c["B1"] = "=SEQUENCE(A1)";
        c["C1"] = formula;
        c["A1"] = "3";
        Assert.Equal(expected, c["C1"]);
        c.Book.History.Undo();
        c.Book.History.Redo();
        Assert.Equal(expected, c["C1"]);
    }

    /// <summary>The same for the results of a "what if" table, which come last.</summary>
    [Fact]
    public void ResultsOfATableAreReadByPlace()
    {
        var c = new Calc();
        c["A1"] = "1";
        c["B1"] = "10";
        c["C1"] = "=A1*B1";
        c["E1"] = "=C1";
        c["D2"] = "2";
        c["D3"] = "3";
        Table(c, "E2:E3", "A1");
        c["G1"] = "=SUM(INDIRECT(\"E2:E3\"))";
        Assert.Equal("50", c["G1"]);
        c["B1"] = "100";
        Assert.Equal(("200|300", "500"), (Row(c.Book, "E2:E3"), c["G1"]));
    }

    // ---- 4. What a file cannot say ----

    /// <summary>A list without room says so after opening as well, and is there as soon as there is room.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AListWithoutRoomComesAfterOpening(bool isOfExcel)
    {
        var c = new Calc();
        c["A2"] = "=SEQUENCE(3)";
        c["A3"] = "x";
        c["C1"] = "=SUM(A2:A4)";
        Assert.Equal(("#SPILL!", "#SPILL!"), (c["A2"], c["C1"]));
        var book = isOfExcel ? XlsxReader.Read(OfExcel(c.Book, ("fullCalcOnLoad=\"1\"", "")), En) : Again(c.Book);
        var shown = Row(book, "A2:A2");
        new Editor(book).SetInput(book.Sheets[0], 2, 0, "");
        Assert.Equal(("1|2|3", "6", "#SPILL!"), (Row(book, "A2:A4"), Row(book, "C1:C1"), shown));
    }

    /// <summary>A list without room is tried again on opening, but that is no edit: a file of Excel is written back byte for byte.</summary>
    [Fact]
    public void TryingAgainChangesNothingInTheFile()
    {
        var c = new Calc();
        c["A2"] = "=SEQUENCE(3)";
        c["A3"] = "x";
        c["C1"] = "=SUM(A2:A9)";
        var file = OfExcel(c.Book, ("fullCalcOnLoad=\"1\"", ""));
        var book = XlsxReader.Read(file, En);
        Assert.Equal("#SPILL!", Row(book, "A2:A2"));
        var sheet = book.Sheets[0].Part!;
        Assert.Equal(OoxmlPackage.Read(file).Bytes(sheet), OoxmlPackage.Read(XlsxWriter.Write(book)).Bytes(sheet));
    }

    /// <summary>A circle is one after opening, too, and no zero that everything is reckoned with.</summary>
    [Fact]
    public void ACircleIsOneAfterOpening()
    {
        var c = new Calc();
        c["A1"] = "5";
        c["A2"] = "=SUM(A1:A2)";
        c["A3"] = "=A2*2+100";
        Assert.Equal("5|#CIRCULAR!|#CIRCULAR!", Row(c.Book, "A1:A3"));
        Assert.Equal("5|#CIRCULAR!|#CIRCULAR!", Row(Again(c.Book), "A1:A3"));
    }

    // ---- 5. and 6. Whose results are these? ----

    private static Calc Regions() => new Calc().Fill("A1", "k|v/North|2/East|6/North|7");

    /// <summary>
    /// The signs Excel has put on a formula ("ca", "aca") say nothing about whose results they are: its own stay, also after the sheet was edited, saved and opened. (A sheet nobody has edited is
    /// written byte for byte as Excel has made it: there its signs stay as they are.)
    /// </summary>
    [Theory]
    [InlineData(" ca=\"1\"")]
    [InlineData(" aca=\"1\" ca=\"1\"")]
    public void SignsOfExcelDoNotLoseItsResults(string signs)
    {
        var c = Regions();
        c["D1"] = "=GROUPBY(A2:A4,B2:B4,SUM)";
        var book = XlsxReader.Read(OfExcel(c.Book, ("Total", "Everything"), ("ref=\"D1:E3\"", "ref=\"D1:E3\"" + signs)), En);
        Assert.Equal("East|6|North|9|Everything|15", Row(book, "D1:E3"));
        new Editor(book).SetInput(book.Sheets[0], 1, 1, "3");
        Assert.Equal("East|6|North|9|Everything|15", Row(book, "D1:E3"));
        Assert.Equal("East|6|North|9|Everything|15", Row(Again(book), "D1:E3"));
    }

    /// <summary>Results worked out here are ours, whatever sign the formula has had in the file before: they follow their list.</summary>
    [Fact]
    public void OurOwnResultsAreNotTakenForThoseOfExcel()
    {
        var c = Regions();
        c["D1"] = "=GROUPBY(A2:A4,B2:B4,SUM)";
        var book = XlsxReader.Read(OfExcel(c.Book, ("Total", "Everything")), En);
        new Editor(book).SetInput(book.Sheets[0], 1, 3, "typed");
        new Editor(book).SetInput(book.Sheets[0], 1, 1, "3");
        book = Again(book);
        new Editor(book).SetInput(book.Sheets[0], 1, 3, "");
        Assert.Equal("East|6|North|10|Total|16", Row(book, "D1:E3"));
        book = Again(book);
        new Editor(book).SetInput(book.Sheets[0], 1, 1, "100");
        Assert.Equal(("East|6|North|107|Total|113", null), (Row(book, "D1:E3"), book.Sheets[0].Suspects.At(0, 3)?.Kind));
    }

    /// <summary>An error that has no name in files (#CALC!) among the results of a grouping: saved and opened again it is still worked out here.</summary>
    [Fact]
    public void ANewerErrorAmongTheResultsFreezesNothing()
    {
        var c = Regions();
        c["D1"] = "=GROUPBY(A2:A4,B2:B4,LAMBDA(x,IF(SUM(x)>6,SUM(x),FILTER(x,x>100))))";
        Assert.Equal("East|#CALC!|North|9|Total|15", Row(c.Book, "D1:E3"));
        var book = Again(c.Book);
        Assert.Equal(0, book.Calculator.CountOfUncalculated);
        new Editor(book).SetInput(book.Sheets[0], 1, 1, "3");
        Assert.Equal("East|#CALC!|North|10|Total|16", Row(book, "D1:E3"));
    }

    // ---- 7. Other workbooks ----

    /// <summary>A list out of another workbook of which the file has kept only the first cell: the others are not known, and must not become zeros.</summary>
    [Theory]
    [InlineData("")]
    [InlineData(" cm=\"1\"")]
    public void EveryCellOfAListIsHeldAgainstTheFile(string mark)
    {
        using var zip = new ZipArchive(typeof(FormulaLastTests).Assembly.GetManifestResourceStream("links-by-excel.zip")!);
        using var ms = new MemoryStream();
        zip.GetEntry("reader.xlsx")!.Open().CopyTo(ms);
        var file = With(ms.ToArray(), n => n == "xl/externalLinks/externalLink1.xml", t => t.Replace("<cell r=\"G2\"><v>7</v></cell>", "<cell r=\"G2\"><v>7</v></cell><cell r=\"H2\"><v>5</v></cell>"));
        file = With(file, n => n == "xl/worksheets/sheet1.xml", t => t
            .Replace("<f>[1]Árak!B2</f><v>100</v></c></row>", $"<f>[1]Árak!B2</f><v>100</v></c><c r=\"H5\"{mark}><f t=\"array\" ref=\"H5:H7\">[1]Árak!H2:H4*$A$1</f><v>10</v></c></row>")
            .Replace("<f>[1]Árak!B2*A1</f><v>200</v></c></row>", "<f>[1]Árak!B2*A1</f><v>200</v></c><c r=\"H6\"><v>20</v></c></row>")
            .Replace("<f>SUM([1]Árak!B2:B6)</f><v>1500</v></c></row>", "<f>SUM([1]Árak!B2:B6)</f><v>1500</v></c><c r=\"H7\"><v>30</v></c></row>"));
        var book = XlsxReader.Read(file, Hu);
        Assert.Equal("10|20|30", Row(book, "H5:H7"));
        new Editor(book).SetInput(book.Sheets[0], 0, 0, "3");
        Assert.Equal("10|20|30", Row(book, "H5:H7"));
    }

    // ---- 8. Files made to do harm ----

    private static byte[] Harmful(string formula, string names = "")
    {
        var c = new Calc();
        c["A1"] = "1";
        var file = OfExcel(c.Book);
        file = With(file, n => n == "xl/worksheets/sheet1.xml", t => Regex.Replace(t, "<sheetData>.*?</sheetData>", $"<sheetData><row r=\"1\"><c r=\"A1\"><f>{System.Security.SecurityElement.Escape(formula)}</f></c></row></sheetData>"));
        return names.Length == 0 ? file : With(file, n => n == "xl/workbook.xml", t => t.Replace("</sheets>", "</sheets><definedNames>" + names + "</definedNames>"));
    }

    /// <summary>Opens a file with somebody who loses patience after two seconds; false when that is of no use.</summary>
    private static bool Opens(byte[] file, out Workbook? book)
    {
        Workbook? found = null;
        var sign = new StopSign();
        var isOver = false;
        var thread = new Thread(() =>
        {
            try
            {
                found = sign.Watch(() => XlsxReader.Read(file, En));
            }
            catch (CalledOffException)
            {
            }
            isOver = true;
        }) { IsBackground = true };
        thread.Start();
        if (!thread.Join(2000))
        {
            sign.Ask();
            thread.Join(20_000);
        }
        book = found;
        return isOver;
    }

    /// <summary>Names made of each other, or of themselves, two at a time: a file of four kilobytes must not keep the program busy for ever.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NamesMadeOfNamesTakeNoTime(bool isOfItself)
    {
        var names = isOfItself ? "<definedName name=\"nev_0\">nev_0+nev_0</definedName>"
            : string.Concat(Enumerable.Range(0, 45).Select(i => $"<definedName name=\"nev_{i}\">nev_{i + 1}+nev_{i + 1}</definedName>")) + "<definedName name=\"nev_45\">1</definedName>";
        Assert.True(Opens(Harmful("nev_0", names), out var book) && book is not null);
        Assert.Equal(isOfItself ? "#CIRCULAR!" : "3.51843720888E+13", Row(book, "A1:A1"));
    }

    /// <summary>Opening can be called off, also while a formula without a result is worked out.</summary>
    [Fact]
    public void OpeningCanBeCalledOffInTheMiddleOfAFormula() =>
        Assert.True(Opens(Harmful("_xlfn.REDUCE(0,_xlfn.SEQUENCE(1000000),_xlfn.LAMBDA(_xlpm.a,_xlpm.b,SUM(_xlfn.SEQUENCE(1000))))"), out _));

    // ---- 9. Cases ----

    /// <summary>In a cell for texts a text may begin with "="; out of a case it comes back without the sign that has only kept it from being a formula.</summary>
    [Fact]
    public void ATextWithAnEqualSignComesBackIntoACellForTexts()
    {
        var c = new Calc();
        c.Ed.SetStyle(c.S, [Calc.Range("A1")], new StyleChange { Format = "@" });
        c["A1"] = "=abc";
        Assert.True(c.S.ValueAt(0, 0) is { IsText: true, Text: "=abc" });
        c.Ed.SaveCase(c.S, "one", [(P("A1"), null)]);
        c["A1"] = "other";
        c.Ed.ShowCase(c.S, "one");
        Assert.Equal("=abc", c["A1"]);
    }

    // ---- 10. Suspicious cells ----

    /// <summary>A formula that only reads a circle has its error from there: it does not begin in it.</summary>
    [Fact]
    public void AnErrorOfACircleBeginsInTheCircle()
    {
        var c = new Calc();
        c["D1"] = "=SUM(D1:D3)";
        c["E1"] = "=D1*2";
        Assert.Equal(SuspectKind.Error, c.S.Suspects.At(0, 3)?.Kind);
        Assert.Null(c.S.Suspects.At(0, 4));
    }

    // ---- All of it at random ----

    private static readonly string[] Formulas =
    [
        "=GROUPBY({A},{B},SUM)", "=PIVOTBY({A},{B},{C},SUM)", "=GROUPBY({A},{B},HSTACK(SUM,COUNT),3)", "=SUM(GROUPBY({A},{B},SUM,,0))", "=SORT({A})", "=UNIQUE({A})", "=VSTACK({A},{B})", "=FILTER({A},{B}>3)", "=TRANSPOSE({A})", "=SEQUENCE(MOD(N({c}),4)+1,2)",
        "=SUM(INDIRECT(\"{A}\"))", "=SUM(OFFSET({c},0,0,3,1))", "=SUM({A})", "={c}+1", "={c}", "={c}#", "=FILTERXML(\"<a><b>\"&{c}&\"</b><b>2</b></a>\",\"//b\")", "=TEXTJOIN(\",\",FALSE,{A})", "=IFERROR({c}/{c},\"err\")", "=MAKEARRAY(2,2,LAMBDA(r,c,r*c+N({c})))",
    ];

    /// <summary>Values and spilled results; the errors files have no name for as the one they become there.</summary>
    private static string State(Workbook book, bool asInFile = false) => string.Join(' ', book.Sheets[0].Cells.In(Area.Whole).Where(x => !x.Cell.IsBlank).Select(x => Sheet.Key(x.Row, x.Col)).Concat(book.Sheets[0].Spills.Keys).Distinct().Order()
        .Select(k => (Row: (int)(k >> 14), Col: (int)(k & 16383))).Select(p => A1.Cell(p.Row, p.Col) + "=" + (book.Sheets[0].ValueAt(p.Row, p.Col) is var v && asInFile && v is { IsError: true, Error: > ErrorCode.GettingData } ? "#VALUE!" : v.IsNumber ? Math.Round(v.Number, 6).ToString(CultureInfo.InvariantCulture) : v.ToString())));

    /// <summary>
    /// New functions, "what if" tables, cases, rows put in and taken out: what is seen is the same after undoing and redoing, after opening (without working everything out), and after working everything out;
    /// and no cell belongs to two results. Formulas read only what stands left of them, so there are no circles; those have tests of their own above.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void WhatIsSeenDoesNotDependOnTheWayThere(int part)
    {
        string[] values = ["", "1", "2", "3", "5", "7.5", "k", "m", "=1/0", "'5", "0", "=\"\""];
        for (var seed = part * 1000; seed < (part * 1000) + 40; seed++)
        {
            var random = new Random(seed);
            var c = new Calc();
            c.Book.Calculator.MostForTables = TimeSpan.MaxValue;
            var said = new List<string>();
            string Where() => $"seed {seed}: {string.Join(" ; ", said.TakeLast(4))}";
            for (var step = 0; step < 30; step++)
            {
                var (before, position) = (State(c.Book), c.Book.History.Position);
                try
                {
                    switch (random.Next(12))
                    {
                        case < 4:
                            var (at, value) = (A1.Cell(random.Next(8), random.Next(4)), values[random.Next(values.Length)]);
                            said.Add($"{at} {value}");
                            c[at] = value;
                            break;
                        case < 9:
                            // The further right a formula stands, the further right it may read.
                            var col = random.Next(5, 14);
                            int row = random.Next(3), end = row + random.Next(2, 6), first = random.Next(2);
                            string Of(int i) => A1.Range(new Area(row, first + i, end, first + i));
                            var formula = Formulas[random.Next(Formulas.Length)].Replace("{A}", Of(0)).Replace("{B}", Of(1)).Replace("{C}", Of(2)).Replace("{c}", A1.Cell(random.Next(8), random.Next(4)));
                            var place = A1.Cell(random.Next(14), col);
                            said.Add($"{place} {formula}");
                            c[place] = formula;
                            break;
                        case 9:
                            var gone = random.Next(14);
                            said.Add("delete row " + (gone + 1));
                            c.Ed.DeleteRows(c.S, gone, 1);
                            break;
                        case 10:
                            var taken = random.Next(5, 13);
                            said.Add("delete column " + A1.Col(taken));
                            c.Ed.DeleteCols(c.S, taken, 1);
                            break;
                        default:
                            var name = "c" + random.Next(2);
                            said.Add("case " + name);
                            c.Ed.SaveCase(c.S, name, [(new CellPos(random.Next(8), random.Next(4)), random.Next(9)), (new CellPos(random.Next(8), random.Next(4)), "=1+1")]);
                            c.Ed.LookAtCase(c.S, name, c.Ed.ResultsOf(c.S, c.S.Cases.Named(name)!.Cells.Select(x => x.At)));
                            c.Ed.ShowCase(c.S, name);
                            break;
                    }
                }
                catch (EditRefusedException)
                {
                    Assert.True(before == State(c.Book), "refused: " + Where());
                    continue;
                }
                var now = State(c.Book);
                var filled = c.S.Cells.In(Area.Whole).Select(x => x.Cell.Formula?.Filled).OfType<Area>().ToList();
                Assert.False(filled.SelectMany((a, i) => filled.Skip(i + 1).Where(a.Overlaps)).Any(), "on each other: " + Where());
                if (c.Book.History.Position != position && said[^1].StartsWith("case", StringComparison.Ordinal) == false)
                {
                    c.Book.History.Undo();
                    Assert.True(before == State(c.Book), "undone: " + Where());
                    c.Book.History.Redo();
                    Assert.True(now == State(c.Book), "redone: " + Where());
                }
                if (step % 5 == 4)
                {
                    var book = Again(c.Book);
                    Assert.True(State(c.Book, true) == State(book, true), $"opened: {Where()}\n{State(c.Book, true)}\n{State(book, true)}");
                    book.Calculator.RecalculateAll();
                    Assert.True(now == State(book), $"worked out: {Where()}\n{now}\n{State(book)}");
                }
            }
        }
    }

    /// <summary>What repeats something a million times does not hold the window up: it is broken off, says so, and is gone on with where the user can call it off.</summary>
    [Theory]
    [InlineData("REDUCE(0,SEQUENCE(1000000),LAMBDA(a,b,SUM(SEQUENCE(1000))))")]
    [InlineData("SUM(MAP(SEQUENCE(1000000),LAMBDA(b,SUM(SEQUENCE(1000)))))")]
    [InlineData("SUM(SCAN(0,SEQUENCE(1000000),LAMBDA(a,b,SUM(SEQUENCE(1000)))))")]
    [InlineData("SUM(MAKEARRAY(1000,1000,LAMBDA(a,b,SUM(SEQUENCE(1000)))))")]
    [InlineData("SUM(BYROW(SEQUENCE(1000000),LAMBDA(b,SUM(SEQUENCE(1000)))))")]
    [InlineData("SUM(BYCOL(SEQUENCE(1,16000),LAMBDA(b,SUM(SEQUENCE(100000)))))")]
    public void WhatRepeatsForEverIsBrokenOff(string formula)
    {
        var c = new Calc();
        var k = c.Book.Calculator;
        k.MostAtOnce = TimeSpan.FromMilliseconds(100);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        c["B1"] = "=" + formula;
        Assert.True(clock.Elapsed.TotalSeconds < 10, $"{clock.ElapsedMilliseconds} ms");
        Assert.Equal((Unfinished.New, "#N/A"), (k.TakeUnfinished(), c["B1"]));
        var sign = new StopSign();
        var user = new Thread(() =>
        {
            Thread.Sleep(200);
            sign.Ask();
        }) { IsBackground = true, Priority = ThreadPriority.Highest };
        user.Start();
        Assert.Throws<CalledOffException>(() => sign.Watch(() =>
        {
            c.Ed.GoOnWithFormulas();
            return true;
        }));
        c["A1"] = "5";
        Assert.Equal("5", c["A1"]);
        k.TakeUnfinished();
        c["B1"] = "=REDUCE(0,SEQUENCE(4),LAMBDA(a,b,a+b))";
        Assert.Equal(("10", Unfinished.Nothing), (c["B1"], k.TakeUnfinished()));
    }

    /// <summary>One that lies in its own list is a circle when the file is opened, and no "old result of Excel" (found by the long random test, 52205).</summary>
    [Fact]
    public void AListInItsOwnListIsNoResultOfExcel()
    {
        var c = new Calc("hu-HU").Fill("A1", "Kód|Név|Város/V-04|Senki|Eger/V-03|Teszt|Pécs/V-02|Próba|Győr/V-01|Minta|Vác");
        c["C5"] = "=PIVOTBY(B2:B20;C2:C20;D2:D20;ÁTLAG)";
        Assert.Equal("#CIRCULAR!", c["C5"]);
        var again = Again(c.Book);
        var f = again.Sheets[0].Cells.Get(4, 2)!.Formula!;
        Assert.Equal(("#CIRCULAR!", false, true), (Calc.Text(again.Sheets[0].ValueAt(4, 2)), f.KeepsLast, f.CanCalculate));
    }

    /// <summary>Long lists are taken out of the cells once for all formulas that go through them: after every change they still say what the same formulas say in a workbook that has never seen another.</summary>
    [Fact]
    public void FormulasOverTheSameListsAreNeverOutOfDate()
    {
        string[] formulas =
        [
            "SUM(IF(A1:A300=\"b\",IF(B1:B300=\"\",\"\",B1:B300)))", "MAX(IF(A1:A300=\"b\",IF(B1:B300=\"\",\"\",B1:B300)))", "SUM((A1:A300>\"b\")*1)", "SUM(IF(A1:A300<>B1:B300,1,0))", "SUM(IF(\"B\"=A1:A300,B1:B300,C1:C300))",
            "SUMPRODUCT((A1:A300=\"a-b\")*(C1:C300))", "SUM(IF(C1:C300>5,C1:C300))",
        ];
        var c = new Calc();
        var r = new Random(5);
        string[] words = ["a", "b", "B", "a-b", "ab", "á", "", "7"];
        c.Ed.SetValues(c.S, Calc.Range("A1:B300"), (_, col) => col == 0 ? words[r.Next(words.Length)] : r.Next(9).ToString(CultureInfo.InvariantCulture), null, accept: true);
        for (var i = 0; i < 300; i++)
        {
            c.Ed.SetInput(c.S, i, 2, $"=B{i + 1}*2");
        }
        for (var i = 0; i < formulas.Length; i++)
        {
            c.Ed.SetInput(c.S, i, 5, "=" + formulas[i]);
        }
        void Check(string after)
        {
            var again = new Calc(XlsxReader.Read(XlsxWriter.Write(c.Book), CultureInfo.GetCultureInfo("en-US")));
            again.Book.Calculator.RecalculateAll();
            Assert.Equal((after, string.Join("|", Enumerable.Range(0, formulas.Length).Select(i => Calc.Text(again.S.ValueAt(i, 5))))), (after, string.Join("|", Enumerable.Range(0, formulas.Length).Select(i => Calc.Text(c.S.ValueAt(i, 5))))));
        }
        Check("begin");
        for (var i = 0; i < 12; i++)
        {
            c.Ed.SetInput(c.S, r.Next(300), i % 2, i % 2 == 0 ? words[r.Next(words.Length)] : r.Next(9).ToString(CultureInfo.InvariantCulture));
            Check("typed " + i);
            if (i % 4 == 3)
            {
                c.Book.History.Undo();
                Check("undone " + i);
                c.Ed.DeleteRows(c.S, 100 + i, 2);
                Check("deleted " + i);
            }
        }
    }
}
