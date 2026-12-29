// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using Matrix.Sheets.Charts;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Matrix.Sheets.Pivots;
using Matrix.Sheets.Shapes;
using Xunit;
using Xunit.Abstractions;

namespace Matrix.Tests;

/// <summary>What is new in 0.4 used together: recordings, "what if" tables, groups, several sheets, macros.</summary>
public class TogetherLastTests(ITestOutputHelper output)
{
    private static readonly CultureInfo Hu = CultureInfo.GetCultureInfo("hu-HU");

    private void Say(string text)
    {
        output.WriteLine(text);
        if (Environment.GetEnvironmentVariable("MATRIX_LONG_LOG") is { Length: > 0 } folder)
        {
            File.AppendAllText(Path.Combine(folder, "look.txt"), text + "\n");
        }
    }

    private static Workbook Again(Workbook book)
    {
        var saved = XlsxWriter.Write(book);
        XlsxWriter.Verify(book, saved);
        PreservationTests.AssertValid(saved);
        return XlsxReader.Read(saved, Hu);
    }

    private static string Row(Sheet s, string area) => string.Join("|", Enumerable.Range(Calc.Range(area).Row1, Calc.Range(area).Rows).SelectMany(r => Enumerable.Range(Calc.Range(area).Col1, Calc.Range(area).Cols).Select(c => Calc.Text(s.ValueAt(r, c)))));

    /// <summary>Rate and years, and a "what if" table of both at D5:G8: its results are E7:G8.</summary>
    private static Calc Loan()
    {
        var c = new Calc("hu-HU").Fill("A1", "Hitel|1000/Kamat|0,1/Évek|2").Fill("A4", "Részlet|=B1*B2*B3");
        c.Ed.MakeWhatIfTable(c.S, new WhatIfTable([new(null, new CellPos(3, 1), "Részlet")], new(new CellPos(1, 1), "Kamat", [.1, .2]), new(new CellPos(2, 1), "Évek", [1, 2, 3]), new CellPos(4, 3)));
        Assert.Equal("100|200|300|200|400|600", Row(c.S, "E7:G8"));
        return c;
    }

    /// <summary>
    /// Pasting over the whole of a "what if" table's results without its first cell (skipping blanks), or adding to them: numbers lie under the results then, the table goes on, and
    /// shows them; saved and opened again they are gone, and the table says something else.
    /// </summary>
    [Theory]
    [InlineData("|1|2/3|4|5", true, PasteSum.None)]
    [InlineData("x|1|2/3|4|5", false, PasteSum.Multiply)]
    [InlineData("1|1|2/3|4|5", false, PasteSum.Add)]
    public void PastingOverResultsDoesNotLieUnderThem(string what, bool skips, PasteSum sum)
    {
        var c = Loan().Fill("J1", what);
        var before = Calc.State(c.Book);
        try
        {
            c.Ed.Paste(c.Ed.Copy(c.S, Calc.Range("J1:L2")), c.S, Calc.Range("E7"), new PasteHow { SkipBlanks = skips, Sum = sum });
        }
        catch (EditRefusedException)
        {
            Assert.Equal(before, Calc.State(c.Book));
            return;
        }
        var under = c.S.Cells.In(Calc.Range("E7:G8")).Where(x => !x.Cell.Constant.IsEmpty && c.S.Spills.ContainsKey(Sheet.Key(x.Row, x.Col))).Select(x => A1.Cell(x.Row, x.Col)).ToList();
        Say($"{Row(c.S, "E7:G8")}  under results: {string.Join(' ', under)}  {c.Formula("E7")}");
        var again = Again(c.Book);
        Say(Row(again.Sheets[0], "E7:G8"));
        Assert.Empty(under);
        Assert.DoesNotContain("TÁBLA", c.Formula("E7"), StringComparison.Ordinal);
        Assert.True(sum == PasteSum.None || Row(c.S, "E7:G8") == "101|201|302|203|404|605", Row(c.S, "E7:G8"));
        Assert.Equal(Row(c.S, "E7:G8"), Row(again.Sheets[0], "E7:G8"));
    }

    /// <summary>The results of a "what if" table added to other numbers: their values count, "=(TÁBLA(…))+5" is no formula, and Excel takes a file with it for damaged.</summary>
    [Fact]
    public void ResultsOfAWhatIfTableAreAddedAsNumbers()
    {
        var c = Loan().Fill("J1", "5|5|5");
        c.Ed.Paste(c.Ed.Copy(c.S, Calc.Range("E7:G7")), c.S, Calc.Range("J1"), new PasteHow { Sum = PasteSum.Add });
        Say($"{c.Formula("J1")} {c.Formula("K1")} {Row(c.S, "J1:L1")}");
        Assert.DoesNotContain("TÁBLA", c.Formula("J1"), StringComparison.Ordinal);
        Assert.Equal("105|205|305", Row(c.S, "J1:L1"));
    }

    /// <summary>Something typed over the head of a "what if" table and taken back: its results are those of before.</summary>
    [Theory]
    [InlineData("C6:D8")]
    [InlineData("D6:D8")]
    [InlineData("D6")]
    [InlineData("D7")]
    [InlineData("D6:G6")]
    [InlineData("B1:B4")]
    public void TakenBackAWhatIfTableShowsItsOldResults(string area)
    {
        foreach (var text in new[] { "1500 Ft", "=B2", "x", "" })
        {
            var c = Loan();
            var before = Calc.State(c.Book);
            c.Ed.SetInputs(c.S, [Calc.Range(area)], Calc.Range(area).TopLeft, text, true);
            var after = Calc.State(c.Book);
            c.Book.Calculator.RecalculateAll();
            Assert.Equal(after, Calc.State(c.Book));
            c.Book.History.Undo();
            Assert.Equal(before, Calc.State(c.Book));
            c.Book.History.Redo();
            Assert.Equal(after, Calc.State(c.Book));
        }
    }

    private static Workbook Kept(string name)
    {
        var book = XlsxReader.Read(File.ReadAllBytes(Path.Combine(Environment.GetEnvironmentVariable("MATRIX_LONG_LOG")!, name)), Hu);
        book.Now = () => new DateTime(2026, 12, 22, 14, 30, 0);
        book.Calculator.MostForTables = TimeSpan.MaxValue;
        book.Calculator.RecalculateAll();
        return book;
    }

    /// <summary>
    /// Formulas in a circle that never come to rest (lists that would lie on each other) use up all rounds of a calculation, and a "what if" table that waits for the end of them keeps
    /// the numbers of before: after undoing, those of the edit that was taken back.
    /// </summary>
    [Fact]
    public void ACircleElsewhereDoesNotKeepATableFromBeingWorkedOut()
    {
        var c = Loan();
        c["B10"] = "=EGYEDI(B2:B16)";
        c["B11"] = "=EGYEDI(B3:B17)";
        c["B12"] = "=EGYEDI(B4:B18)";
        var before = Row(c.S, "E7:G8");
        Assert.Equal("100|200|300|200|400|600", before);
        c.Ed.SetInputs(c.S, [Calc.Range("B14:D14"), Calc.Range("D6:D8")], new CellPos(13, 1), "1500 Ft", true);
        c.Book.History.Undo();
        Say($"{Row(c.S, "E7:G8")} behind {DataTables.In(c.S)[0].IsBehind}");
        Assert.Equal(before, Row(c.S, "E7:G8"));
    }

    /// <summary>
    /// A recording that begins at the selected cell: everything goes along with it, also what a "what if" table is about. Now the table stands in its new place and shows what comes of the
    /// old cells, without a word.
    /// </summary>
    [Fact]
    public void AWhatIfTableGoesAlongWithTheSelectedCell()
    {
        var c = new Calc("hu-HU");
        var r = MacroTests.Record(c, () =>
        {
            c["A1"] = "1000";
            c["A2"] = "0,1";
            c["A3"] = "=A1*A2";
            c.Ed.MakeWhatIfTable(c.S, new WhatIfTable([new(null, new CellPos(2, 0), "Mennyi")], new(new CellPos(1, 0), "Kamat", [.1, .2]), null, new CellPos(0, 2)));
        }, PlayWhere.FromCell, "A1");
        Assert.Equal("0,1|100|0,2|200", Row(c.S, "C3:D4").Replace('.', ','));
        MacroTests.Play(c, r, at: "A20");
        c["A20"] = "5000";
        Say($"{Row(c.S, "A20:A22")} table {Row(c.S, "C21:D23")} head {c.Formula("D21")}");
        Assert.Equal("500", c["A22"]);
        Assert.Equal("0,1|500|0,2|1000", Row(c.S, "C22:D23").Replace('.', ','));
    }

    /// <summary>The same with the cells of a case.</summary>
    [Fact]
    public void ACaseGoesAlongWithTheSelectedCell()
    {
        var c = new Calc("hu-HU");
        var r = MacroTests.Record(c, () =>
        {
            c["A1"] = "1000";
            c["A2"] = "=A1*2";
            c.Ed.SaveCase(c.S, "Sok", [(new CellPos(0, 0), 5000)]);
            c.Ed.ShowCase(c.S, "Sok");
        }, PlayWhere.FromCell, "A1");
        c.Ed.DeleteCase(c.S, "Sok");
        c["A1"] = "7";
        MacroTests.Play(c, r, at: "A20");
        Say($"{Row(c.S, "A1:A2")} / {Row(c.S, "A20:A21")}");
        Assert.Equal("7", c["A1"]);
        Assert.Equal("5000", c["A20"]);
    }

    /// <summary>Looking ahead from a list that has grown since: a recording goes to the new end of its list, as sorting, adding up or looks do. Now the new rows are left out without a word, and what is known already is "guessed".</summary>
    [Fact]
    public void AForecastGoesToTheNewEndOfTheList()
    {
        static Calc List(int rows)
        {
            var c = new Calc("hu-HU").Fill("A1", "Nap|Mennyi");
            for (var i = 1; i <= rows; i++)
            {
                c[$"A{i + 1}"] = i.ToString(Hu);
                c[$"B{i + 1}"] = (i * 10).ToString(Hu);
            }
            return c;
        }
        var first = List(12);
        var r = MacroTests.Record(first, () => first.Ed.MakeForecast(new ForecastPlan(first.S, Calc.Range("B2:B13"), 0, 3, 0, .9, false), "Előre"));
        var c = List(20);
        MacroTests.Play(c, r);
        var made = c.Book.Sheets.Single(s => s != c.S);
        var texts = made.Cells.In(made.UsedArea).Select(x => $"{A1.Cell(x.Row, x.Col)} {x.Cell.Formula?.FileText(x.Row, x.Col)} {Calc.Text(x.Cell.Value)}").ToList();
        Say(string.Join("; ", texts));
        // The rows of the list are copied onto the new sheet: 20 of them, then three that are looked ahead.
        Assert.Contains(made.Cells.In(made.UsedArea), x => x.Cell.Value is { IsNumber: true, Number: 200 });
        Assert.DoesNotContain(texts, t => t.Contains("FORECAST", StringComparison.Ordinal) && t.EndsWith(" 130", StringComparison.Ordinal));
    }

    /// <summary>The same settings for several sheets are one step to undo, also while it is recorded.</summary>
    [Fact]
    public void PagesOfSeveralSheetsAreOneStepWhileRecording()
    {
        var c = new Calc("hu-HU").Fill("A1", "1");
        c.Ed.AddSheet(1, "Másik");
        c.Ed.AddSheet(2, "Harmadik");
        using var recorder = new Recorder(c.Ed, c.S, new CellPos(0, 0));
        c.Ed.SetPages([.. c.Book.Sheets.Select(s => (s, PageSettings.Of(s) with { Landscape = true }))]);
        Assert.All(c.Book.Sheets, s => Assert.True(PageSettings.Of(s).Landscape));
        Assert.Equal(3, recorder.Count);
        c.Book.History.Undo();
        Assert.All(c.Book.Sheets, s => Assert.False(PageSettings.Of(s).Landscape));
    }

    private static Calc Shops()
    {
        var c = new Calc("hu-HU").Fill("A1", "Bolt|Fajta|Összeg/Piac|Étel|10/Kisbolt|Étel|20/Piac|Ruha|30/Vízmű|Rezsi|40/Kisbolt|Ruha|50");
        c.Ed.AddPivot(c.Ed.PivotSourceOf(c.Ed.ListAt(c.S, Calc.Range("A1"))), new PivotPlan { Rows = [new PivotBy(0)], Values = [new PivotAsk(2)] }, "Kimutatás");
        var s = c.Book.FindSheet("Kimutatás")!;
        c.Ed.AddPivotChart(s.Pivots.All[0], new ChartForm(ChartKind.Column), "Boltok", new DrawingPlace(new CellPos(1, 6), (0, 0), new CellPos(15, 12), (0, 0), (0, 0), (400, 200)));
        return c;
    }

    private static string Shows(Sheet s) => string.Join(" + ", Drawing.Of(s).Where(d => d.Kind == DrawingKind.Chart).Select(d => string.Join(";", ChartData.Of(Chart.Of(s, d)!, s).Series.Select(x => string.Join("|", x.Values)))));

    /// <summary>A sheet with a pivot table and its chart copied: each chart goes with the table on its own sheet, also when it is saved and opened again.</summary>
    [Fact]
    public void ACopiedPivotChartGoesWithTheCopy()
    {
        var c = Shops();
        var s = c.Book.FindSheet("Kimutatás")!;
        var copy = c.Ed.DuplicateSheet(s).Copy;
        c.Ed.ChoosePivot(copy.Pivots.All[0], "Bolt", ["Piac"]);
        Say($"{Shows(s)} / {Shows(copy)}");
        Assert.Equal(("70|40|40", "70|40"), (Shows(s), Shows(copy)));
        c.Ed.RenameSheet(copy, "Másolat");
        c.Ed.ChoosePivot(s.Pivots.All[0], "Bolt", ["Vízmű", "Kisbolt"]);
        Assert.Equal(("40", "70|40"), (Shows(s), Shows(copy)));
        var again = Again(c.Book);
        Assert.Equal(("40", "70|40"), (Shows(again.FindSheet("Kimutatás")!), Shows(again.FindSheet("Másolat")!)));
        c.Ed.DeleteSheet(c.S);
        Say($"without the list: {Shows(s)} / {Shows(copy)}");
        Assert.Equal(("40", "70|40"), (Shows(s), Shows(copy)));
        Again(c.Book);
    }

    /// <summary>A case shown over the numbers of a list: a pivot table made of it says that it is old, its chart with it, and refreshed all follow; one undo each.</summary>
    [Fact]
    public void ACaseAndAPivotTable()
    {
        var c = Shops();
        var s = c.Book.FindSheet("Kimutatás")!;
        c.Ed.SaveCase(c.S, "Drága", [(new CellPos(1, 2), 1000)]);
        c.Ed.ShowCase(c.S, "Drága", accept: true);
        Assert.True(c.Ed.IsPivotOld(s.Pivots.All[0]));
        c.Ed.RefreshPivot(s.Pivots.All[0]);
        Assert.Equal("70|1030|40", Shows(s));
        c.Book.History.Undo();
        c.Book.History.Undo();
        Assert.False(c.Ed.IsPivotOld(s.Pivots.All[0]));
        Assert.Equal(("70|40|40", "10"), (Shows(s), c["C2"]));
    }

    /// <summary>A macro of Excel that writes into a "what if" table is told what is there, and one that changes the cell it is about changes its results.</summary>
    [Fact]
    public void AMacroAndAWhatIfTable()
    {
        var c = Loan();
        Assert.Equal("refused.dataTable", Assert.Throws<EditRefusedException>(() => c.Ed.SetInput(c.S, 7, 5, "1")).Key);
        var e = VbaTry.Fails(c, "Range(\"F8\").Value = 1");
        Say(VbaTry.Said(e));
        VbaTry.Do(c, "Range(\"B1\").Value = 2000");
        Assert.Equal("200|400|600|400|800|1200", Row(c.S, "E7:G8"));
        c.Book.History.Undo();
        Assert.Equal("100|200|300|200|400|600", Row(c.S, "E7:G8"));
        VbaTry.Do(c, "Range(\"D5:G8\").Cut Range(\"J10\")\nRows(1).Insert");
        Assert.Equal("100|200|300|200|400|600", Row(c.S, "K13:M14"));
        Again(c.Book);
    }

    /// <summary>A page break that is made and then dragged, in a recording that begins at the selected cell: the dragging goes along with the break.</summary>
    [Fact]
    public void ADraggedBreakGoesAlongWithTheSelectedCell()
    {
        var c = new Calc("hu-HU");
        for (var i = 1; i <= 60; i++)
        {
            c[$"A{i}"] = "1";
        }
        var r = MacroTests.Record(c, () =>
        {
            c.Ed.BreakPage(c.S, Calc.Range("A11"), true, true);
            c.Ed.MoveBreak(c.S, true, 10, 15);
        }, PlayWhere.FromCell, "A11");
        Assert.Equal([15], PageBreaks.Of(c.S).Rows);
        c.Ed.ClearBreaks(c.S);
        MacroTests.Play(c, r, at: "A21");
        Say(string.Join(",", PageBreaks.Of(c.S).Rows));
        Assert.Equal([25], PageBreaks.Of(c.S).Rows);
    }

    /// <summary>Sheets added up "from the selected cell on": played from another cell the sums come there, and what stands in the old place stays.</summary>
    [Fact]
    public void SumsOfSheetsGoToTheSelectedCell()
    {
        var c = new Calc("hu-HU").Fill("A1", "Mi|Összeg/alma|5/körte|7");
        var o = c.Ed.AddSheet(1, "Másik");
        c.Ed.Paste(c.Ed.Copy(c.S, Calc.Range("A1:B3")), o, Calc.Range("A1"));
        var sums = c.Ed.AddSheet(2, "Ide");
        var r = MacroTests.Record(c, () =>
        {
            c.Ed.SetInput(sums, 0, 0, "Cím");
            c.Ed.Gather(new GatherPlan([c.S, o], GatherBy.Labels, TotalKind.Sum, false), "Együtt", (sums, new CellPos(2, 0)), true);
        }, PlayWhere.FromCell, "A1", sums);
        c.Ed.Clear(sums, [Calc.Range("A1:C9")]);
        c.Ed.SetInput(sums, 3, 1, "fontos");
        MacroTests.Play(c, r, sums, "F1");
        Say($"{Row(sums, "A3:B5")} / {Row(sums, "F3:G5")}");
        Assert.Equal("fontos", Row(sums, "B4"));
        Assert.Equal("Mi|Összeg|alma|10|körte|14", Row(sums, "F3:G5"));
    }

    /// <summary>
    /// A formula that makes groups out of cells where another one has no room (#KIFOLYÁS!, which stands as #ÉRTÉK! in every file). That other one is worked out anew when the file is opened, and the
    /// result with the real error is then held against the #ÉRTÉK! of the file: it is taken for a result of Excel, frozen, called "old", and does not follow its list any more.
    /// </summary>
    [Fact]
    public void GroupsWithANewErrorGoOnAfterOpening()
    {
        var c = new Calc("hu-HU").Fill("A1", "Mi|Mennyi|Más/alma|1/körte|2|5/alma|3|6");
        c["C1"] = "";
        c["F2"] = "=GROUPBY(A2:A4;B2:B4;SZUM)";
        c["F3"] = "5";
        c["F4"] = "6";
        c["H1"] = "=GROUPBY(A2:A4;F2:F4;SZUM)";
        var shown = Row(c.S, "H1:I3");
        var book = Again(c.Book);
        var s = book.Sheets[0];
        var f = s.Cells.Get(0, 7)!.Formula!;
        Say($"{shown} / {Row(s, "H1:I3")} keeps {f.KeepsLast} can {f.CanCalculate} {string.Join(";", s.Suspects.All(9).Select(x => x.At + " " + x.Kind))}");
        new Editor(book).SetInput(s, 2, 5, "500");
        Say(Row(s, "H1:I3"));
        Assert.DoesNotContain(s.Suspects.All(9), x => x.Kind == SuspectKind.Kept);
        Assert.Equal("500", Calc.Text(s.ValueAt(1, 8)));
    }

    /// <summary>A recording out of somebody else's file that adds a sheet with a name that is taken (or cannot be one): Excel would call the saved file damaged.</summary>
    [Theory]
    [InlineData("Munka1")]
    [InlineData("a/b:c")]
    public void ARecordingCannotMakeASheetWithABadName(string name)
    {
        var c = new Calc("hu-HU").Fill("A1", "1");
        var made = MacroTests.Record(c, () => c.Ed.AddSheet(1));
        var text = made.ToText().Replace("\"name\":null", "").Replace("\"do\":\"addSheet\"", $"\"do\":\"addSheet\",\"name\":\"{name}\"", StringComparison.Ordinal);
        Say(text);
        var r = Recording.FromText(text, made.Id, made.Name);
        if (r is null)
        {
            return;
        }
        c = new Calc("hu-HU").Fill("A1", "1");
        try
        {
            MacroTests.Play(c, r);
        }
        catch (PlayStoppedException e)
        {
            Say(e.InnerException!.ToString());
            return;
        }
        Say(string.Join(" | ", c.Book.Sheets.Select(s => s.Name)));
        Assert.Equal(c.Book.Sheets.Count, c.Book.Sheets.Select(s => s.Name.ToUpperInvariant()).Distinct().Count());
        Assert.All(c.Book.Sheets, s => Assert.Null(Editor.SheetNameProblem(c.Book, s.Name, s)));
    }

    /// <summary>
    /// "Replace everywhere" out of a recording must not write formulas that read another workbook (the fence). Typed ones stop the recording and the user is told why; here those cells are left out and nobody
    /// says so: half of the formulas mean something else than the other half.
    /// </summary>
    [Fact]
    public void ReplacingFromARecordingSaysWhatItLeavesOut()
    {
        using var zip = new System.IO.Compression.ZipArchive(typeof(TogetherLastTests).Assembly.GetManifestResourceStream("links-by-excel.zip")!);
        using var stream = zip.GetEntry("reader.xlsx")!.Open();
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        Calc Reader() => new(XlsxReader.Read(ms.ToArray(), Hu));
        static List<string> Formulas(Calc c) => [.. c.S.Cells.In(Area.Whole).Where(x => x.Cell.Formula is not null).Select(x => $"{A1.Cell(x.Row, x.Col)} {x.Cell.Formula!.FileText(x.Row, x.Col)}")];
        var first = Reader();
        var r = MacroTests.Record(first, () => first.Ed.ReplaceAll(first.S, new FindOptions("A1") { InFormulas = true }, "A2"));
        var second = Reader();
        try
        {
            MacroTests.Play(second, r);
        }
        catch (PlayStoppedException)
        {
            return;
        }
        Say(string.Join("; ", Formulas(first).Except(Formulas(second)).Take(5)));
        Assert.Equal(Formulas(first), Formulas(second));
    }
}
