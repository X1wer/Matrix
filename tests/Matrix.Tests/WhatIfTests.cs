// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.IO.Compression;
using System.Text;
using Matrix.Common.Editing;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;
using Xunit;

namespace Matrix.Tests;

/// <summary>What if: tables of results, cases kept under a name, and a list looked ahead. Held against what Excel makes of the same (Samples/whatif-by-excel.zip).</summary>
public class WhatIfTests
{
    private static CellPos P(string a1) => new(Calc.At(a1).Row, Calc.At(a1).Col);

    private static byte[] Sample(string name, string from = "whatif")
    {
        using var zip = new ZipArchive(typeof(WhatIfTests).Assembly.GetManifestResourceStream(from + "-by-excel.zip")!);
        using var part = zip.GetEntry(name)!.Open();
        using var copy = new MemoryStream();
        part.CopyTo(copy);
        return copy.ToArray();
    }

    private static Workbook Open(byte[] file) => XlsxReader.Read(file, CultureInfo.GetCultureInfo("en-US"));

    private static string Row(Sheet s, string area) => string.Join('|', Enumerable.Range(Calc.Range(area).Row1, Calc.Range(area).Rows).SelectMany(r => Enumerable.Range(Calc.Range(area).Col1, Calc.Range(area).Cols).Select(c => Calc.Text(s.ValueAt(r, c)))));

    /// <summary>A loan: interest, months, amount, and what it costs a month.</summary>
    private static Calc Loan(string language = "en-US")
    {
        var c = new Calc(language);
        (c["A1"], c["A2"], c["A3"], c["A4"], c["A5"]) = ("Interest", "Months", "Amount", "Monthly", "In all");
        c["B1"] = language == "hu-HU" ? "0,05" : "0.05";
        (c["B2"], c["B3"]) = ("240", "1000000");
        c["B4"] = language == "hu-HU" ? "=RÉSZLET(B1/12;B2;-B3)" : "=PMT(B1/12,B2,-B3)";
        c["B5"] = "=B4*B2";
        return c;
    }

    private static WhatIfTable Plan(string at, double[] values, params string[] results) => new([.. results.Select(r => new WhatIfResult(null, P(r), ""))], new WhatIfInput(P("B1"), "Interest", values), null, P(at));

    // ---- Tables of results ----

    [Fact]
    public void ATableShowsWhatWouldComeOut()
    {
        var c = Loan();
        c.Ed.MakeWhatIfTable(c.S, Plan("D1", [.03, .04, .05], "B4", "B5"));
        Assert.Equal("Interest|B4|B5|0.05|6599.55739217|1583893.77412|0.03|5545.97597854|1331034.23485|0.04|6059.80329299|1454352.79032|0.05|6599.55739217|1583893.77412", Row(c.S, "D1:F5"));
        Assert.Equal("{=TABLE(,B1)}", c.Ed.EditText(c.S, P("E3").Row, P("E3").Col));
        Assert.Equal("{=TABLE(,B1)}", c.Ed.EditText(c.S, P("F5").Row, P("F5").Col));
        // The number it is tried with stays what it is.
        Assert.Equal("0.05", c["B1"]);
        c["B3"] = "2000000";
        Assert.Equal("11091.9519571", c["E3"]);
        c["D3"] = "0.06";
        Assert.Equal("14328.6211696", c["E3"]);
        c.Book.History.Undo();
        c.Book.History.Undo();
        Assert.Equal("5545.97597854", c["E3"]);
        c.Book.History.Undo();
        Assert.Equal("", c["E3"]);
        Assert.False(c.S.Spills.Count > 0);
        c.Book.History.Redo();
        Assert.Equal("1331034.23485", c["F3"]);
    }

    [Fact]
    public void ATableOfTwoNumbers()
    {
        var c = Loan("hu-HU");
        c.Ed.MakeWhatIfTable(c.S, new WhatIfTable([new WhatIfResult(null, P("B4"), "Havi")], new WhatIfInput(P("B1"), "Kamat", [.03, .05, .07]), new WhatIfInput(P("B2"), "Hónap", [120, 240]), P("D1")));
        Assert.Equal("Kamat|Hónap||6599.55739217|120|240|0.03|9656.07446984|5545.97597854|0.05|10606.5515239|6599.55739217|0.07|11610.8479219|7752.98935619", Row(c.S, "D1:F5"));
        Assert.Equal("{=TÁBLA(B2;B1)}", c.Ed.EditText(c.S, P("E3").Row, P("E3").Col));
        Assert.Equal("{=TÁBLA(B2;B1)}", c.Run("=KÉPLETSZÖVEG(F5)"));
    }

    [Fact]
    public void TablesOfExcelGiveWhatExcelGives()
    {
        var book = Open(Sample("tables.xlsx"));
        var s = book.Sheets[0];
        var before = s.Cells.In(Area.Whole).Select(x => (x.Row, x.Col)).Concat(s.Spills.Keys.Select(k => ((int)(k >> 14), (int)(k & 16383)))).ToDictionary(p => p, p => s.ValueAt(p.Item1, p.Item2));
        Assert.Equal(14, DataTables.In(s).Count);
        book.Calculator.RecalculateAll();
        var wrong = before.Where(b => s.ValueAt(b.Key.Item1, b.Key.Item2) is var now && !(now == b.Value || now.IsNumber && b.Value.IsNumber && Math.Abs(now.Number - b.Value.Number) <= 1e-9 * Math.Abs(b.Value.Number)))
            .Select(b => $"{A1.Cell(b.Key.Item1, b.Key.Item2)}: {Calc.Text(s.ValueAt(b.Key.Item1, b.Key.Item2))}, in Excel {Calc.Text(b.Value)}").Order(StringComparer.Ordinal).ToList();
        // Values worked out from the very number they are put in place of: Excel goes on from the one before; and a table over itself is a circle, where Excel leaves some number.
        Assert.Equal(["E35", "E88", "E89", "E90"], wrong.Select(w => w.Split(':')[0]));
        Assert.Equal("#CIRCULAR!", Calc.Text(s.ValueAt(P("E89").Row, P("E89").Col)));
        // A table over a table: the inner one keeps its numbers.
        var nested = Open(Sample("nested.xlsx"));
        var t = nested.Sheets[0];
        nested.Calculator.RecalculateAll();
        Assert.Equal("80|100|80|1000|80", Row(t, "D6:E8")[1..]);
        Assert.Equal("22|60|20 db|7|27|167|20 db|8|28|188|20 db", Row(t, "D17:G19")[1..]);
        Assert.Equal("20020", Calc.Text(t.ValueAt(1000, 12)));
    }

    [Fact]
    public void ATableGoesThroughTheFile()
    {
        foreach (var name in new[] { "tables.xlsx", "nested.xlsx" })
        {
            var book = Open(Sample(name));
            var ed = new Editor(book);
            ed.SetInput(book.Sheets[0], 150, 0, "x");
            var saved = XlsxWriter.Write(book);
            PreservationTests.AssertValid(saved);
            var again = Open(saved);
            Assert.Equal(DataTables.In(book.Sheets[0]).Select(f => (f.ArrayArea, DataTables.InputsOf(f))), DataTables.In(again.Sheets[0]).Select(f => (f.ArrayArea, DataTables.InputsOf(f))));
            using var zip = new ZipArchive(new MemoryStream(saved));
            using var sheet = new StreamReader(zip.Entries.First(e => e.FullName.EndsWith("sheet1.xml", StringComparison.Ordinal)).Open());
            var xml = sheet.ReadToEnd();
            Assert.Contains("t=\"dataTable\"", xml);
            // Excel takes the file for damaged when there is a text in it.
            Assert.DoesNotMatch("<f t=\"dataTable\"[^>]*[^/]>", xml);
        }
    }

    [Fact]
    public void ATableStaysInOnePiece()
    {
        var c = Loan();
        c.Ed.MakeWhatIfTable(c.S, Plan("D3", [.03, .04, .05], "B4"));
        void Refused(Action a) => Assert.Equal("refused.dataTable", Assert.Throws<EditRefusedException>(a).Key);
        Refused(() => c["E6"] = "5");
        Refused(() => c["E6"] = "=5");
        Refused(() => c.Ed.Clear(c.S, [Calc.Range("E6")]));
        Refused(() => c.Ed.InsertRows(c.S, P("E6").Row, 1));
        Refused(() => c.Ed.InsertRows(c.S, P("E5").Row, 1));
        Refused(() => c.Ed.DeleteRows(c.S, P("E4").Row, 1));
        Assert.Equal("5545.97597854", c["E5"]);
        // Above it and beside it there is room; the cell it is tried with may move as well.
        c.Ed.InsertRows(c.S, 0, 2);
        Assert.Equal("{=TABLE(,B3)}", c.Ed.EditText(c.S, P("E7").Row, P("E7").Col));
        Assert.Equal("5545.97597854", c["E7"]);
        c.Ed.InsertCols(c.S, 0, 1);
        Assert.Equal("{=TABLE(,C3)}", c.Ed.EditText(c.S, P("F7").Row, P("F7").Col));
        var clip = c.Ed.Cut(c.S, Calc.Range("C3"));
        c.Ed.Paste(clip, c.S, Calc.Range("H20"));
        Assert.Equal("{=TABLE(,H20)}", c.Ed.EditText(c.S, P("F7").Row, P("F7").Col));
        Assert.Equal("5545.97597854", c["F7"]);
        // Moved as a whole it goes along; copied, only its numbers do.
        c.Ed.Paste(c.Ed.Cut(c.S, Calc.Range("E5:F9")), c.S, Calc.Range("K5"));
        Assert.Equal("5545.97597854", c["L7"]);
        Assert.Equal("{=TABLE(,H20)}", c.Ed.EditText(c.S, P("L7").Row, P("L7").Col));
        c.Ed.Paste(c.Ed.Copy(c.S, Calc.Range("K5:L9")), c.S, Calc.Range("P5"));
        Assert.Equal("5545.97597854|0.04|6059.80329299", Row(c.S, "P7:Q8")[5..]);
        Assert.Null(c.S.Cells.Get(P("Q7").Row, P("Q7").Col)!.Formula);
        // The results do not go without their head: in the first column there would be no room for it, and the file could not be saved.
        var results = c.Ed.Cut(c.S, Calc.Range("L:L"));
        Assert.Equal("refused.dataTable", Assert.Throws<EditRefusedException>(() => c.Ed.Paste(results, c.S, Calc.Range("A1"))).Key);
        // Without the cell there is nothing to put the values into.
        c.Ed.DeleteRows(c.S, P("H20").Row, 1);
        Assert.Equal("#REF!", c["L7"]);
        var again = Open(XlsxWriter.Write(c.Book));
        Assert.Equal("#REF!", Calc.Text(again.Sheets[0].ValueAt(P("L7").Row, P("L7").Col)));
        PreservationTests.AssertValid(XlsxWriter.Write(c.Book));
    }

    [Fact]
    public void WhatCannotBeATableIsRefused()
    {
        var c = Loan();
        c["C1"] = "x";
        string Key(WhatIfTable plan, bool over = false) => Assert.Throws<EditRefusedException>(() => c.Ed.MakeWhatIfTable(c.S, plan, over)).Key;
        Assert.Equal("refused.goalNoFormula", Key(Plan("D1", [1], "B3")));
        Assert.Equal("refused.whatInside", Key(Plan("B1", [1], "B4"), true));
        Assert.Equal("refused.gatherTaken", Key(Plan("C1", [1], "B4")));
        Assert.Equal("refused.whatSame", Key(new WhatIfTable([new WhatIfResult(null, P("B4"), "")], new WhatIfInput(P("B1"), "", [1]), new WhatIfInput(P("B1"), "", [1]), P("D1"))));
        Assert.Equal(0, c.Book.History.Position - 11);
        c.Ed.Protect(c.S, Permissions.None);
        Assert.StartsWith("refused.protected", Key(Plan("D1", [1], "B4")));
    }

    [Fact]
    public void ATableIsNoCircleAndKeepsUp()
    {
        var c = new Calc();
        (c["A1"], c["B1"]) = ("2", "=A1*RAND()");
        // Every line is another draw: chances are looked at like that.
        c.Ed.MakeWhatIfTable(c.S, new WhatIfTable([new WhatIfResult(null, P("B1"), "")], new WhatIfInput(P("Z9"), "", [.. Enumerable.Range(1, 50).Select(i => (double)i)]), null, P("D1")));
        Assert.True(Enumerable.Range(2, 50).Select(r => c.S.ValueAt(r, 4).Number).Distinct().Count() > 45);
        // The number the values stand for may be worked out itself, even from the table.
        c = new Calc();
        (c["A1"], c["B1"]) = ("=SUM(E3:E5)*0+7", "=A1*10");
        c.Ed.MakeWhatIfTable(c.S, new WhatIfTable([new WhatIfResult(null, P("B1"), "")], new WhatIfInput(P("A1"), "", [1, 2, 3]), null, P("D1")));
        Assert.Equal("7|70|1|10|2|20|3|30", Row(c.S, "D2:E5"));
        Assert.Equal("=SUM(E3:E5)*0+7", c.Ed.EditText(c.S, 0, 0));
        // A result that spreads over cells on the way.
        c = new Calc();
        (c["A1"], c["A3"], c["B1"]) = ("3", "=SEQUENCE(A1)", "=SUM(A3:A20)");
        c.Ed.MakeWhatIfTable(c.S, new WhatIfTable([new WhatIfResult(null, P("B1"), "")], new WhatIfInput(P("A1"), "", [1, 5, 2]), null, P("D1")));
        Assert.Equal("3|6|1|1|5|15|2|3", Row(c.S, "D2:E5"));
        Assert.Equal("1|2|3|", Row(c.S, "A3:A6"));
    }

    [Fact]
    public void ASlowTableSaysThatItIsBehind()
    {
        var c = Loan();
        c.Ed.MakeWhatIfTable(c.S, Plan("D1", [.03, .04, .05], "B4"));
        c.Book.Calculator.MostForTables = TimeSpan.Zero;
        Thread.Sleep(2);
        c["B3"] = "2000000";
        Assert.Equal("5545.97597854", c["E3"]);
        Assert.True(c.Ed.HasTablesBehind);
        Assert.Equal(SuspectKind.Behind, c.S.Suspects.At(P("E3").Row, P("E3").Col)?.Kind);
        c.Ed.CatchUpTables();
        Assert.False(c.Ed.HasTablesBehind);
        Assert.Equal("11091.9519571", c["E3"]);
        Assert.Null(c.S.Suspects.At(P("E3").Row, P("E3").Col));
    }

    [Fact]
    public void GoalsAreFoundBesideTables()
    {
        var c = Loan();
        c.Ed.MakeWhatIfTable(c.S, Plan("D1", [.03, .04, .05], "B4"));
        var found = c.Ed.SeekGoal(c.S, P("B4"), 6000, c.S, P("B1")).Run();
        Assert.Equal(GoalEnd.Found, found.End);
        Assert.Equal("5545.97597854", c["E3"]);
        Assert.Equal("0.05", c["B1"]);
    }

    [Theory]
    [InlineData(1, 2, .25, "1 1.25 1.5 1.75 2")]
    [InlineData(.1, .5, .1, "0.1 0.2 0.3 0.4 0.5")]
    [InlineData(5, 1, 2, "5 3 1")]
    [InlineData(1, 10, 4, "1 5 9")]
    [InlineData(3, 3, 1, "3")]
    [InlineData(1, 2, 0, null)]
    [InlineData(1, 1e9, 1, null)]
    public void ValuesInEqualSteps(double from, double to, double step, string? all) =>
        Assert.Equal(all, Editor.Series(from, to, step, 1000) is { } s ? string.Join(' ', s.Select(v => v.ToString("R", CultureInfo.InvariantCulture))) : null);

    // ---- Cases ----

    [Fact]
    public void CasesAreShownAndTheNumbersBeforeComeBack()
    {
        var c = Loan();
        c.Ed.SaveCase(c.S, "Good", [(P("B1"), .03), (P("B2"), 240)], "cheap");
        c.Ed.SaveCase(c.S, "Bad", [(P("B1"), .09), (P("B2"), 300)]);
        Assert.Equal("6599.55739217", c["B4"]);
        Assert.Equal([P("B5")], c.Ed.ResultsOf(c.S, [P("B1"), P("B2")]));
        var look = c.Ed.LookAtCase(c.S, "bad", [P("B4"), P("B5")]);
        Assert.Equal([(P("B1"), .05, .09), (P("B2"), 240.0, 300.0)], look.Cells.Select(x => (x.At, x.Now.Number, x.Then.Number)));
        Assert.Equal(8391.96, look.Results[0].Then.Number, 2);
        Assert.True(look.KeepsOriginal);
        Assert.False(look.Loses);
        Assert.Equal("6599.55739217", c["B4"]);
        var before = c.Book.History.Position;
        Assert.Equal(2, c.Ed.ShowCase(c.S, "Bad"));
        Assert.Equal("0.09|300", Row(c.S, "B1:B2"));
        Assert.Equal(["Good", "Bad", "Original numbers"], c.S.Cases.All.Select(x => x.Name));
        // One step brings back everything; and so does the case with the numbers from before, whatever was done since.
        c.Book.History.Undo();
        Assert.Equal(before, c.Book.History.Position);
        Assert.Equal("0.05|240", Row(c.S, "B1:B2"));
        Assert.Equal(2, c.S.Cases.All.Count);
        c.Book.History.Redo();
        c.Ed.ShowCase(c.S, "Good");
        Assert.Equal(3, c.S.Cases.All.Count);
        c.Ed.ShowCase(c.S, "Original numbers");
        Assert.Equal("0.05|240", Row(c.S, "B1:B2"));
        // A number typed meanwhile is in no case, and there are older ones already: that is said.
        c["B1"] = "0.055";
        look = c.Ed.LookAtCase(c.S, "Good", []);
        Assert.False(look.KeepsOriginal);
        Assert.True(look.Loses);
        // Another cell is added to them.
        c.Ed.SaveCase(c.S, "Large", [(P("B3"), 5_000_000)]);
        Assert.True(c.Ed.LookAtCase(c.S, "Large", []).KeepsOriginal);
        c.Ed.ShowCase(c.S, "Large");
        Assert.Equal([P("B1"), P("B2"), P("B3")], c.S.Cases.Original!.Cells.Select(x => x.At));
        c.Ed.ShowCase(c.S, "Original numbers");
        Assert.Equal("0.05|240|1000000", Row(c.S, "B1:B3"));
    }

    [Fact]
    public void NoFormulaGivesWayUnasked()
    {
        var c = Loan();
        c.Ed.SaveCase(c.S, "Mine", [(P("B1"), .03), (P("B2"), 120)]);
        c["B2"] = "=20*12";
        var look = c.Ed.LookAtCase(c.S, "Mine", [P("B4")]);
        Assert.Equal([false, true], look.Cells.Select(x => x.IsFormula));
        Assert.Equal(5545.976, look.Results[0].Then.Number, 3);
        Assert.Equal(1, c.Ed.ShowCase(c.S, "Mine"));
        Assert.Equal("=20*12", c.Ed.EditText(c.S, 1, 1));
        Assert.Equal(1, c.Ed.ShowCase(c.S, "Mine", overFormulas: true));
        Assert.Equal("120", c.Ed.EditText(c.S, 1, 1));
        c.Book.History.Undo();
        Assert.Equal("=20*12", c.Ed.EditText(c.S, 1, 1));
        Assert.Equal("refused.caseFormula", Assert.Throws<EditRefusedException>(() => c.Ed.SaveCase(c.S, "No", [(P("B4"), null)])).Key);
        // Nor does one come out of a file.
        var xml = System.Xml.Linq.XElement.Parse("<scenarios xmlns=\"" + Sheet.Ns.NamespaceName + "\"><scenario name=\"Evil\" count=\"1\"><inputCells r=\"B1\" val=\"=HYPERLINK(&quot;x&quot;)\"/></scenario></scenarios>");
        c.Book.History.Run("x", () => c.Book.SetXml(c.S, "scenarios", xml));
        Assert.True(c.Ed.LookAtCase(c.S, "Evil", []).Cells[0].IsUnclear);
        Assert.Equal(0, c.Ed.ShowCase(c.S, "Evil", overFormulas: true));
        Assert.Equal("0.03", c["B1"]);
    }

    [Fact]
    public void CasesOfExcelAreUnderstood()
    {
        var book = Open(Sample("cases.xlsx"));
        var s = book.Sheets[0];
        Assert.Equal(["Jó", "Mostani", "Képletes", "Sok"], s.Cases.All.Select(c => c.Name));
        Assert.Equal("0.03|240|1000000.5", string.Join('|', s.Cases.Named("jó")!.Cells.Select(c => Calc.Text(s.Cases.ValueOf(c)))));
        Assert.Equal("0.05|240|1000000|szöveg|45000|TRUE|", string.Join('|', s.Cases.Named("Mostani")!.Cells.Select(c => Calc.Text(s.Cases.ValueOf(c)))));
        var ed = new Editor(book);
        ed.ShowCase(s, "Jó");
        ed.SaveCase(s, "Enyém", [(new CellPos(0, 1), .125), (new CellPos(5, 1), "0012")]);
        var saved = XlsxWriter.Write(book);
        PreservationTests.AssertValid(saved);
        var again = Open(saved).Sheets[0];
        Assert.Contains("Enyém", again.Cases.All.Select(c => c.Name));
        Assert.Equal(["0.125", "0012"], again.Cases.Named("Enyém")!.Cells.Select(c => Calc.Text(again.Cases.ValueOf(c))));
        Assert.True(again.Cases.ValueOf(again.Cases.Named("Enyém")!.Cells[1]).IsText);
        Assert.Equal(32, again.Cases.Named("Sok")!.Cells.Count);
    }

    [Theory]
    [InlineData("0.03", "0.03")]
    [InlineData("0,03", "0.03")]
    [InlineData("1,5E-3", "0.0015")]
    [InlineData("1.5E-3", "0.0015")]
    [InlineData("-5,25", "-5.25")]
    [InlineData("TRUE", "TRUE")]
    [InlineData("IGAZ", "TRUE")]
    [InlineData("5%", "0.05")]
    [InlineData("'0012", "0012")]
    [InlineData("alma", "alma")]
    [InlineData("", "")]
    public void ValuesOfCasesAreReadOnAnyComputer(string text, string value) => Assert.Equal(value, Calc.Text(new Calc().S.Cases.ValueOf(new CaseCell(default, text))));

    [Fact]
    public void CasesFollowTheirCells()
    {
        var c = Loan();
        c.Ed.SaveCase(c.S, "A", [(P("B1"), .03), (P("B2"), 120)]);
        c.Ed.SaveCase(c.S, "B", [(P("B2"), 60)]);
        c.Ed.SetCaseResults(c.S, [P("B4"), P("B5")]);
        c.Ed.InsertRows(c.S, 1, 1);
        Assert.Equal([P("B1"), P("B3")], c.S.Cases.All[0].Cells.Select(x => x.At));
        Assert.Equal([P("B5"), P("B6")], c.S.Cases.Results);
        c.Ed.Paste(c.Ed.Cut(c.S, Calc.Range("B1")), c.S, Calc.Range("G1"));
        Assert.Equal([P("G1"), P("B3")], c.S.Cases.All[0].Cells.Select(x => x.At));
        c.Ed.DeleteRows(c.S, 2, 1);
        Assert.Equal(["A"], c.S.Cases.All.Select(x => x.Name));
        PreservationTests.AssertValid(XlsxWriter.Write(c.Book));
        c.Ed.DeleteCase(c.S, "a");
        Assert.Null(c.S.Element("scenarios"));
    }

    [Fact]
    public void CasesOfAProtectedSheet()
    {
        var c = Loan();
        c.Ed.SaveCase(c.S, "A", [(P("B1"), .03)]);
        c.Ed.SetStyle(c.S, [Calc.Range("B1")], new StyleChange { Locked = false });
        c.Ed.Protect(c.S, Permissions.None);
        Assert.StartsWith("refused.protected", Assert.Throws<EditRefusedException>(() => c.Ed.SaveCase(c.S, "B", [(P("B1"), .04)])).Key);
        Assert.StartsWith("refused.protected", Assert.Throws<EditRefusedException>(() => c.Ed.DeleteCase(c.S, "A")).Key);
        // A cell that is open can be written into.
        Assert.Equal(1, c.Ed.ShowCase(c.S, "A"));
        Assert.Equal("0.03", c["B1"]);
    }

    [Fact]
    public void CasesBesideEachOther()
    {
        var c = Loan("hu-HU");
        c.Ed.SaveCase(c.S, "Olcsó", [(P("B1"), .03)]);
        c.Ed.SaveCase(c.S, "Rövid", [(P("B2"), 120)]);
        var made = c.Ed.ReportCases(c.S, [P("B4")], new Dictionary<CellPos, string> { [P("B1")] = "Kamat", [P("B4")] = "Havi" }, "Esetek");
        Assert.Equal("|Most|Olcsó|Rövid|Ami változik||||Kamat|0.05|0.03|0.05|B2|240|240|120|Ami kijön||||Havi|6599.55739217|5545.97597854|10606.5515239", Row(made, "A4:D9"));
        Assert.Equal("6599.55739217", c["B4"]);
        c.Book.History.Undo();
        Assert.Single(c.Book.Sheets);
    }

    [Fact]
    public void ACellMovedToAnotherSheetIsGoneUntilItComesBack()
    {
        var c = Loan();
        c.Ed.MakeWhatIfTable(c.S, Plan("D1", [.03, .04], "B4"));
        var before = c["E3"];
        var other = c.Ed.AddSheet(1, "Other");
        c.Ed.Paste(c.Ed.Cut(c.S, Calc.Range("B1")), other, Calc.Range("C3"));
        Assert.Equal(("#REF!", "{=TABLE(,#REF!)}"), (c["E3"], c.Ed.EditText(c.S, 2, 4)));
        var file = XlsxWriter.Write(c.Book);
        XlsxWriter.Verify(c.Book, file);
        PreservationTests.AssertValid(file);
        Assert.Equal("#REF!", Calc.Text(XlsxReader.Read(file, CultureInfo.GetCultureInfo("en-US")).Sheets[0].ValueAt(2, 4)));
        c.Ed.Paste(c.Ed.Cut(other, Calc.Range("C3")), c.S, Calc.Range("B1"));
        Assert.Equal((before, "{=TABLE(,B1)}"), (c["E3"], c.Ed.EditText(c.S, 2, 4)));
    }

    [Fact]
    public void WhatComesOutOfATableIsNotPromised()
    {
        var c = Loan();
        c.Ed.MakeWhatIfTable(c.S, Plan("D1", [.03, .04], "B4"));
        c["H1"] = "=SUM(E3:E4)";
        c["H2"] = "=B4+1";
        c.Ed.SaveCase(c.S, "A", [(P("B2"), 100)]);
        Assert.Equal("refused.caseTable", Assert.Throws<EditRefusedException>(() => c.Ed.SetCaseResults(c.S, [P("E3")])).Key);
        Assert.Equal("refused.caseTable", Assert.Throws<EditRefusedException>(() => c.Ed.SetCaseResults(c.S, [P("H1")])).Key);
        Assert.Equal([P("H2")], c.Ed.ResultsOf(c.S, [P("B2")]).Where(p => p.Col == 7));
        var seen = c.Ed.LookAtCase(c.S, "A", [P("E3"), P("H1"), P("H2")]);
        Assert.Equal([P("H2")], seen.Results.Select(r => r.At));
        c.Ed.ShowCase(c.S, "A");
        Assert.Equal(seen.Results[0].Then, c.S.ValueAt(1, 7));
        Assert.Equal(c.S.ValueAt(2, 4).Number + c.S.ValueAt(3, 4).Number, c.S.ValueAt(0, 7).Number, 9);
    }

    [Fact]
    public void WhatReadsATableFollowsIt()
    {
        var book = Open(Sample("tables.xlsx"));
        var (s, ed) = (book.Sheets[0], new Editor(book));
        double Sum() => s.ValueAt(1, 4).Number + s.ValueAt(2, 4).Number;
        Assert.Equal(Sum(), s.ValueAt(0, 10).Number, 6);
        ed.SetInput(s, 0, 1, "0.045");
        Assert.Equal(Sum(), s.ValueAt(0, 10).Number, 6);
        ed.SetInput(s, 2, 3, "0.2");
        Assert.Equal(22534.222054136331, Sum(), 6);
        Assert.Equal(Sum(), s.ValueAt(0, 10).Number, 6);
        Assert.Equal(Sum(), s.ValueAt(37, 5).Number, 6);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void WhatReadsATableFollowsItAmongOthers(int kind)
    {
        var c = Loan();
        c.Ed.MakeWhatIfTable(c.S, Plan("D1", [.03, .04], "B4"));
        c["K1"] = "=SUM(E3:E4)";
        if (kind == 2)
        {
            c["B10"] = "=B1*2";
            c.Ed.MakeWhatIfTable(c.S, Plan("D20", [.1, .2], "B10"));
            c["B10"] = "=B1+E22";
            Assert.Equal("#CIRCULAR!", c["E22"]);
        }
        if (kind == 3)
        {
            c["B10"] = "=SUM(E3:E4)";
            c.Ed.MakeWhatIfTable(c.S, Plan("D20", [.1, .2], "B10"));
        }
        if (kind == 4)
        {
            c["B10"] = "=RAND()";
            c.Ed.MakeWhatIfTable(c.S, Plan("D20", [.1, .2], "B10"));
        }
        c["D4"] = "0.2";
        Assert.Equal(c.S.ValueAt(2, 4).Number + c.S.ValueAt(3, 4).Number, c.S.ValueAt(0, 10).Number, 6);
        c["D3"] = "0.1";
        Assert.Equal(c.S.ValueAt(2, 4).Number + c.S.ValueAt(3, 4).Number, c.S.ValueAt(0, 10).Number, 6);
    }

    [Fact]
    public void AskingDoesNotMakeATableOld()
    {
        var c = Loan();
        c.Ed.MakeWhatIfTable(c.S, Plan("D1", [.03, .04], "B4"));
        var before = c["E3"];
        Assert.True(c.Ed.Matters(c.S, P("B1"), c.S, P("B4")));
        c.Ed.SaveCase(c.S, "A", [(P("B1"), .09)]);
        c.Ed.LookAtCase(c.S, "A", [P("B4")]);
        c.Ed.CompareCases(c.S, [P("B4")]);
        Assert.False(c.Ed.HasTablesBehind);
        Assert.Equal(before, c["E3"]);
        Assert.Empty(c.S.Suspects.All());
    }

    // ---- What a review has found ----

    /// <summary>One table's results are not forgotten by the next one, whatever hangs on what.</summary>
    [Fact]
    public void ManyTablesAndWhatReadsThemStayRight()
    {
        for (var seed = 0; seed < 150; seed++)
        {
            var random = new Random(seed);
            var c = new Calc();
            c.Fill("A1", "2|=A1*C1|10/3|=B1+C2|7/5|=SUM(A1:A3)*C1|1");
            var tables = random.Next(1, 4);
            for (var t = 0; t < tables; t++)
            {
                var top = random.Next(3) * 8;
                try
                {
                    c.Ed.MakeWhatIfTable(c.S, new WhatIfTable([new(null, new CellPos(random.Next(3), 1), "x")], new(new CellPos(random.Next(3), 0), "a", [1, 2, 3]), random.Next(2) == 0 ? null : new(new CellPos(random.Next(3), 2), "c", [4, 5]), new CellPos(top, 4 + (t * 4))));
                }
                catch (EditRefusedException)
                {
                    continue;
                }
                c.Ed.SetInput(c.S, 20 + t, 0, $"=SUM({A1.Range(new Area(top + 2, 5 + (t * 4), top + 4, 5 + (t * 4)))})");
                if (random.Next(2) == 0)
                {
                    c.Ed.SetInput(c.S, random.Next(3), 1, $"=A1+C2+A{21 + t}/100");
                }
            }
            for (var i = 0; i < 6; i++)
            {
                c.Ed.SetInput(c.S, random.Next(3), random.Next(2) * 2, random.Next(1, 50).ToString(CultureInfo.InvariantCulture));
                var now = Calc.State(c.Book);
                c.Book.Calculator.RecalculateAll();
                Assert.True(now == Calc.State(c.Book), $"seed {seed}, change {i}");
            }
        }
    }

    [Fact]
    public void AskingChangesNothingThatIsSaved()
    {
        var book = Open(Sample("reader.xlsx", "links"));
        var before = XlsxWriter.Write(book);
        var ed = new Editor(book);
        foreach (var s in book.Sheets.Where(s => s.IsWorksheet))
        {
            foreach (var (r, k, _) in s.Cells.In(Area.Whole).Where(x => x.Cell.Formula is null).Take(60).ToList())
            {
                ed.Matters(s, new CellPos(r, k), s, new CellPos(18, 2));
            }
            s.Changed = true;
        }
        var again = Open(before);
        again.Sheets.ForEach(s => s.Changed = true);
        Assert.Equal(XlsxWriter.Write(again), XlsxWriter.Write(book));
    }

    [Fact]
    public void SpilledResultsAreAsTheyWereAfterAQuestion()
    {
        var c = Loan();
        c["J1"] = "=RANDARRAY(4,1)";
        c["K1"] = "=SUM(J1:J4)";
        c["M1"] = "=SEQUENCE(B2/60)";
        c["N1"] = "=SUM(M1:M40)";
        c["M7"] = "=SEQUENCE(1,2)";
        c.Ed.MakeWhatIfTable(c.S, Plan("D1", [1, 2], "B4", "N1"));
        for (var i = 0; i < 5; i++)
        {
            c["A9"] = i.ToString(CultureInfo.InvariantCulture);
            Assert.Equal(Enumerable.Range(0, 4).Sum(r => c.S.ValueAt(r, 9).Number), c.S.ValueAt(0, 10).Number, 9);
            var before = Calc.State(c.Book) + string.Join(' ', c.S.Spills.Keys.Order());
            // Sixty times as many months: the list grows over the other one meanwhile.
            c.Ed.SaveCase(c.S, "A", [(P("B2"), 1200)]);
            var seen = c.Ed.LookAtCase(c.S, "A", [P("N1"), P("M7")]);
            c.Ed.DeleteCase(c.S, "A");
            Assert.Equal(("#SPILL!", "1"), (Calc.Text(seen.Results[0].Then), Calc.Text(seen.Results[1].Then)));
            Assert.Equal(Enumerable.Range(0, 4).Sum(r => c.S.ValueAt(r, 9).Number), c.S.ValueAt(0, 10).Number, 9);
            Assert.Equal("11|1|2", Row(c.S, "N1:N1") + "|" + Row(c.S, "M7:N7"));
        }
    }

    [Fact]
    public void AnOldTableIsOldAfterOpeningAsWell()
    {
        var c = Loan();
        c.Ed.MakeWhatIfTable(c.S, Plan("D1", [.03, .04], "B4"));
        c.Book.Calculator.MostForTables = TimeSpan.FromMilliseconds(-1);
        c["B3"] = "2000000";
        Assert.True(c.Ed.HasTablesBehind);
        var file = XlsxWriter.Write(c.Book);
        PreservationTests.AssertValid(file);
        XlsxWriter.Verify(c.Book, file);
        var xml = OoxmlPackage.Read(file).Xml(Open(file).Sheets[0].Part!)!;
        Assert.Contains(xml.Descendants(), e => e.Name.LocalName == "f" && (string?)e.Attribute("t") == "dataTable" && (string?)e.Attribute("ca") == "1");
        // There is time enough now, so it is worked out right away.
        var again = Open(file);
        Assert.False(new Editor(again).HasTablesBehind);
        Assert.Equal(11091.9519571, again.Sheets[0].ValueAt(2, 4).Number, 6);
        Assert.DoesNotContain(OoxmlPackage.Read(XlsxWriter.Write(again)).Xml(again.Sheets[0].Part!)!.Descendants(), e => e.Name.LocalName == "f" && e.Attribute("ca") is not null);
    }

    [Fact]
    public void WhatEveryCaseLeavesBehindIsKept()
    {
        var c = new Calc().Fill("A1", "1/2/=A1+A2");
        c.Ed.SaveCase(c.S, "X", [(P("A1"), 10)]);
        c.Ed.SaveCase(c.S, "Y", [(P("A1"), 20), (P("A2"), 200)]);
        c.Ed.ShowCase(c.S, "X");
        var seen = c.Ed.LookAtCase(c.S, "Y", []);
        Assert.Equal((true, false), (seen.KeepsOriginal, seen.Loses));
        c.Ed.ShowCase(c.S, "Y");
        c.Ed.ShowCase(c.S, "Original numbers");
        Assert.Equal("1|2|3", Row(c.S, "A1:A3"));
        // Typed over since, and nobody knows it: that is said.
        c["A1"] = "7";
        seen = c.Ed.LookAtCase(c.S, "Y", []);
        Assert.Equal((false, true), (seen.KeepsOriginal, seen.Loses));
    }

    [Fact]
    public void OddValuesComeBackAsTheyWere()
    {
        var c = new Calc();
        c["A1"] = "'=foo";
        c["A2"] = "#N/A";
        c["A3"] = "'0012";
        c["A4"] = "'TRUE";
        c["A5"] = "'#N/A";
        c["A6"] = "5";
        c.Ed.SetStyle(c.S, [Calc.Range("A6")], new StyleChange { Format = "@" });
        var before = Enumerable.Range(0, 6).Select(r => c.S.ValueAt(r, 0)).ToList();
        c.Ed.SaveCase(c.S, "All", [.. Enumerable.Range(0, 6).Select(r => (new CellPos(r, 0), (CellValue?)(5.5 + r)))]);
        var seen = c.Ed.LookAtCase(c.S, "All", []);
        // A number in a cell for texts would come back as a text: that is said before.
        Assert.Equal((true, true), (seen.KeepsOriginal, seen.Loses));
        c.Ed.ShowCase(c.S, "All");
        c.Ed.ShowCase(c.S, "Original numbers");
        Assert.Equal(before.Take(5), Enumerable.Range(0, 5).Select(r => c.S.ValueAt(r, 0)));
    }

    [Fact]
    public void WhatIsRecordedOfCasesIsDoneAgainAlike()
    {
        var c = new Calc().Fill("A1", "1/2/3");
        c.Ed.SetCheck(c.S, null, [Calc.Range("A3")], new CheckDraft(CheckKind.Whole) { Comparison = Comparison.Between, First = "1", Second = "10", Level = CheckLevel.Ask });
        void Act(Calc x)
        {
            x.Ed.SaveCase(x.S, "A", [(P("A1"), "0012"), (P("A2"), "TRUE"), (P("A3"), 50)]);
            x.Ed.ShowCase(x.S, "A", accept: true);
        }
        var recording = MacroTests.Record(c, () => Act(c));
        Assert.True(c.S.ValueAt(0, 0).IsText && c.S.ValueAt(1, 0).IsText);
        var d = new Calc().Fill("A1", "1/2/3");
        d.Ed.SetCheck(d.S, null, [Calc.Range("A3")], new CheckDraft(CheckKind.Whole) { Comparison = Comparison.Between, First = "1", Second = "10", Level = CheckLevel.Ask });
        MacroTests.Play(d, recording);
        Assert.Equal(Calc.State(c.Book), Calc.State(d.Book));
    }

    [Fact]
    public void ATableKeepsClearOfWhatItWouldSpoil()
    {
        var c = new Calc();
        c["D1"] = "=SEQUENCE(10,2)";
        c["A1"] = "2";
        c["B1"] = "=A1*3";
        Assert.Equal("refused.gatherTaken", Assert.Throws<EditRefusedException>(() => c.Ed.MakeWhatIfTable(c.S, Plan("D3", [1, 2], "B1"))).Key);
        c["H2"] = "=SUM(I:I)*A1";
        Assert.Equal("refused.whatCircle", Assert.Throws<EditRefusedException>(() => c.Ed.MakeWhatIfTable(c.S, Plan("I8", [1, 2], "H2"))).Key);
        c.Ed.MakeWhatIfTable(c.S, Plan("K8", [1, 2], "H2"));
        // A list that grows does not run into the results of a table.
        c.Ed.MakeWhatIfTable(c.S, Plan("P2", [1, 2, 3], "B1"));
        c.Ed.Clear(c.S, [Calc.Range("Q2:Q3")]);
        c["R1"] = "2";
        c["Q1"] = "=SEQUENCE(R1)";
        Assert.Equal("1|2", Row(c.S, "Q1:Q2"));
        c["R1"] = "6";
        Assert.Equal("#SPILL!", c["Q1"]);
        PreservationTests.AssertValid(XlsxWriter.Write(c.Book));
    }

    [Fact]
    public void LongListsWithATableAreLookedThroughQuickly()
    {
        var c = new Calc();
        c.Book.History.Run("test", () => Enumerable.Range(0, 4000).ToList().ForEach(i =>
        {
            c.Book.Put(c.S, i + 2, 1, new Cell(1.0, null, 0));
            c.Book.Put(c.S, i + 2, 2, new Cell(CellValue.Empty, new Formula(Parser.Parse(i == 0 ? "B3" : $"C{i + 2}+B{i + 3}", FormulaSyntax.InFile, i + 2, 2), null), 0));
            c.Book.Put(c.S, i + 2, 3, new Cell(CellValue.Empty, new Formula(Parser.Parse($"C{i + 3}+SUM($C$3:$C$4002)", FormulaSyntax.InFile, i + 2, 3), null), 0));
        }), null);
        c["A1"] = "2";
        c["B1"] = "=A1*3";
        c.Ed.MakeWhatIfTable(c.S, new WhatIfTable([.. Enumerable.Repeat(new WhatIfResult(null, P("B1"), "x"), 10)], new(P("A1"), "a", [.. Enumerable.Range(1, 1000).Select(i => (double)i)]), null, P("H1")));
        c.Ed.SaveCase(c.S, "A", [(P("B3"), 5)]);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal(6, c.Ed.ResultsOf(c.S, [P("B3")]).Count);
        c["F1"] = "=1+1";
        c["A1"] = "3";
        Assert.True(clock.ElapsedMilliseconds < 5000, clock.ElapsedMilliseconds + " ms");
    }

    // ---- Looking ahead ----

    private static Calc Sales(int months, Func<int, double> value)
    {
        var c = new Calc();
        (c["A1"], c["B1"]) = ("Month", "Sales");
        for (var i = 0; i < months; i++)
        {
            c["A" + (i + 2)] = new DateTime(2023, 1, 1).AddMonths(i).ToString("M/d/yyyy", CultureInfo.InvariantCulture);
            c["B" + (i + 2)] = value(i).ToString(CultureInfo.InvariantCulture);
        }
        return c;
    }

    [Fact]
    public void AListIsLookedAhead()
    {
        double[] year = [5, 3, 8, 12, 20, 31, 35, 30, 18, 10, 6, 15];
        var c = Sales(36, i => 100 + (2 * i) + year[i % 12]);
        var list = c.Ed.ForecastListAt(c.S, Area.Of(4, 1));
        Assert.Equal("0|1|Sales", $"{string.Join(',', list.Times)}|{string.Join(',', list.Values)}|{list.Names[1]}");
        var plan = new ForecastPlan(c.S, new Area(1, 1, 36, 1), 0, 6, 12, .95, false);
        Assert.Equal(12, c.Ed.SuggestSeason(plan));
        var view = c.Ed.LookAhead(plan);
        Assert.Equal(46023, view.Next[0].Time);
        Assert.Equal(46054, view.Next[1].Time);
        Assert.Equal(177, view.Next[0].Value, 0);
        Assert.False(view.IsShort);
        Assert.Equal((0, 0, 0), (view.LeftOut, view.Gaps, view.Repeats));
        var sheets = c.Book.Sheets.Count;
        var made = c.Ed.MakeForecast(plan, "Forecast");
        Assert.Equal(view.Next[5].Value, made.ValueAt(7 + 36 + 5, 2).Number, 9);
        Assert.Equal(view.Next[5].Low, made.ValueAt(7 + 36 + 5, 3).Number, 9);
        Assert.StartsWith("=FORECAST.ETS(A44,$B$8:$B$43,$A$8:$A$43,12,1,1)", c.Ed.EditText(made, 43, 2));
        Assert.Single(Drawing.Of(made));
        PreservationTests.AssertValid(XlsxWriter.Write(c.Book));
        c.Book.History.Undo();
        Assert.Equal(sheets, c.Book.Sheets.Count);
    }

    [Fact]
    public void WhatIsMissingIsSaid()
    {
        var c = Sales(14, i => 50 + (3 * i) + (i % 3));
        c["B6"] = "";
        c["B9"] = "closed";
        c.Ed.DeleteRows(c.S, 10, 1);
        var plan = new ForecastPlan(c.S, new Area(1, 1, 13, 1), 0, 3, 0, .95, false);
        var view = c.Ed.LookAhead(plan);
        Assert.Equal((1, 3, 0), (view.LeftOut, view.Gaps, view.Repeats));
        c.Ed.LookAhead(plan with { GapsAreZero = true });
        Assert.True(c.Ed.LookAhead(plan with { Values = new Area(1, 1, 5, 1) }).IsShort);
        Assert.Equal("refused.forecastFew", Assert.Throws<EditRefusedException>(() => c.Ed.LookAhead(plan with { Values = new Area(1, 1, 2, 1) })).Key);
        // Half of the times are missing: no way to tell.
        for (var i = 2; i <= 12; i++)
        {
            c["A" + i] = (i * i).ToString(CultureInfo.InvariantCulture);
        }
        Assert.Equal("refused.forecastTimes", Assert.Throws<EditRefusedException>(() => c.Ed.LookAhead(plan)).Key);
        c = Sales(12, i => 10 + i);
        c["A14"] = "12/1/2023";
        c["B14"] = "5";
        Assert.Equal(1, c.Ed.LookAhead(plan with { Sheet = c.S, Sum = true }).Repeats);
        Assert.Equal(26, c.Ed.LookAhead(plan with { Sheet = c.S, Sum = true }).Known[^1].Value);
    }

    [Fact]
    public void WhatIsNotTakenIntoAccountIsSaid()
    {
        var c = Sales(15, i => 50 + (3 * i) + (i % 3));
        var plan = new ForecastPlan(c.S, new Area(1, 1, 15, 1), 0, 3, 12, .95, false);
        Assert.Equal(1, c.Ed.LookAhead(plan).Season);
        string Said(Sheet s) => string.Join('\n', Enumerable.Range(0, 12).Select(r => Calc.Text(s.ValueAt(r, 0))));
        Assert.Contains("What comes again (12 steps) is not taken into account", Said(c.Ed.MakeForecast(plan, "Few")), StringComparison.Ordinal);
        c["B5"] = "";
        c["B6"] = "";
        c["A9"] = "5/1/2023";
        c["B12"] = "closed";
        c.Ed.DeleteRows(c.S, 13, 4);
        var said = Said(c.Ed.MakeForecast(plan with { Season = 0, Values = new Area(1, 1, 12, 1) }, "Doubts"));
        Assert.Contains("made of only 9 values", said, StringComparison.Ordinal);
        Assert.Contains("1 rows are left out", said, StringComparison.Ordinal);
        Assert.Contains("1 rows have the same time", said, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1e307, 40000)]
    [InlineData(1e160, 40000)]
    [InlineData(1, 2958455)]
    public void NoAnswerIsBetterThanAWrongOne(double size, double day)
    {
        var c = new Calc();
        c.Book.History.Run("test", () => Enumerable.Range(0, 12).ToList().ForEach(i =>
        {
            c.Book.Put(c.S, i, 0, new Cell(size < 2 ? day - 11 + i : day + i, null, c.Book.Styles.With(0, new StyleChange { Format = "yyyy\\-mm\\-dd" })));
            c.Book.Put(c.S, i, 1, new Cell(size * (1 + (i * 7 % 5) + (i / 10.0)), null, 0));
        }), null);
        var plan = new ForecastPlan(c.S, new Area(0, 1, 11, 1), 0, 30, 0, .95, false);
        Assert.Equal("refused.forecastNumbers", Assert.Throws<EditRefusedException>(() => c.Ed.LookAhead(plan)).Key);
    }

    [Fact]
    public void EverythingCanBeRecorded()
    {
        var c = Loan();
        var recording = MacroTests.Record(c, () =>
        {
            c.Ed.SaveCase(c.S, "A", [(P("B1"), .03), (P("B2"), 240)], "why");
            c.Ed.SetCaseResults(c.S, [P("B4")]);
            c.Ed.ShowCase(c.S, "A");
            c.Ed.ReportCases(c.S, [P("B4")], new Dictionary<CellPos, string> { [P("B1")] = "Interest" }, "Cases");
            c.Ed.DeleteCase(c.S, "A");
            c.Ed.MakeWhatIfTable(c.S, Plan("D1", [.03, .04], "B4"));
            (c["H1"], c["H2"], c["H3"], c["H4"]) = ("1", "2", "4", "5");
            c.Ed.MakeForecast(new ForecastPlan(c.S, Calc.Range("H1:H4"), null, 2, 0, .9, false), "Ahead");
        });
        Assert.DoesNotContain(recording.Steps, s => s is Matrix.Sheets.Macros.SkippedStep);
        var d = Loan();
        MacroTests.Play(d, recording);
        Assert.Equal(c.Book.Sheets.Select(s => s.Name), d.Book.Sheets.Select(s => s.Name));
        foreach (var (a, b) in c.Book.Sheets.Zip(d.Book.Sheets))
        {
            Assert.Equal(Row(a, "A1:I20"), Row(b, "A1:I20"));
        }
    }

    // ---- For Excel ----

    /// <summary>Files for `excel/what-here.ps1` (outside of this repository): Excel opens them, works everything out anew, shows every case, and has to come to what stands beside them.</summary>
    [ExcelFact]
    public void FilesForExcel()
    {
        void Keep(Editor ed, string name)
        {
            var told = new List<string>();
            foreach (var s in ed.Book.Sheets.Where(s => s.IsWorksheet))
            {
                var used = s.UsedArea;
                for (var r = used.Row1; r <= used.Row2; r++)
                {
                    for (var k = used.Col1; k <= used.Col2; k++)
                    {
                        var v = s.ValueAt(r, k);
                        if (v.IsNumber && ed.EditText(s, r, k) is ['=', ..] or ['{', '=', ..])
                        {
                            told.Add($"cell|{s.Name}|{A1.Cell(r, k)}|{v.Number.ToString("R", CultureInfo.InvariantCulture)}");
                        }
                    }
                }
                foreach (var one in s.Cases.All)
                {
                    var results = s.Cases.Results.Count > 0 ? s.Cases.Results : ed.ResultsOf(s, one.Cells.Select(x => x.At));
                    var seen = ed.LookAtCase(s, one.Name, results);
                    told.Add($"case|{s.Name}|{one.Name}|{one.Cells.Count}|{string.Join(' ', seen.Results.Select(r => $"{r.At}={r.Then.Number.ToString("R", CultureInfo.InvariantCulture)}"))}");
                }
            }
            ExcelFiles.Put("here", name + ".xlsx", XlsxWriter.Write(ed.Book));
            File.WriteAllLines(Path.Combine(ExcelFiles.Folder!, "here", name + ".told.txt"), told);
        }

        var c = Loan();
        c.Ed.MakeWhatIfTable(c.S, new WhatIfTable([new(null, P("B4"), "Rate"), new(null, P("B5"), "All")], new(P("B1"), "Interest", [.01, .025, .0301, .12]), null, P("D1")));
        c.Ed.MakeWhatIfTable(c.S, new WhatIfTable([new(null, P("B4"), "Rate")], new(P("B1"), "Interest", [.01, .025]), new(P("B2"), "Months", [60, 120, 360]), P("D12")));
        c["K1"] = "=SUM(E3:E6)+E14";
        c.Ed.SaveCase(c.S, "Olcsó – „próba”", [(P("B1"), .0123456789), (P("B2"), null)], "Ha a bank\nengedne & örülne");
        c.Ed.SaveCase(c.S, "Hosszú", [(P("B2"), 480)]);
        c.Ed.SaveCase(c.S, "Üres", [(P("B7"), "'12"), (P("B8"), CellValue.Empty), (P("B1"), .5)]);
        c.Ed.SetCaseResults(c.S, [P("B4"), P("B5")]);
        c.Ed.ShowCase(c.S, "Hosszú");
        c.Ed.ReportCases(c.S, [P("B4")], new Dictionary<CellPos, string> { [P("B1")] = "Interest" }, "Cases");
        Keep(c.Ed, "loan");
        c.Ed.InsertRows(c.S, 0, 2);
        c.Ed.InsertCols(c.S, 0, 1);
        Keep(c.Ed, "loan-moved");

        var made = new Editor(Open(Sample("tables.xlsx")));
        made.SetInput(made.Book.Sheets[0], 0, 1, "0.045");
        made.SetInput(made.Book.Sheets[0], 2, 3, "0.2");
        Keep(made, "by-excel");
        Keep(new Editor(Open(Sample("cases.xlsx"))), "cases-by-excel");

        // One that is behind: Excel has to come to the right numbers, which are told after it has been worked out here.
        c = Loan();
        c.Ed.MakeWhatIfTable(c.S, Plan("D1", [.03, .04], "B4"));
        c.Book.Calculator.MostForTables = TimeSpan.FromMilliseconds(-1);
        c["B3"] = "2000000";
        var behind = XlsxWriter.Write(c.Book);
        c.Ed.CatchUpTables();
        Keep(c.Ed, "behind");
        ExcelFiles.Put("here", "behind.xlsx", behind);

        double[] year = [5, 3, 8, 12, 20, 31, 35, 30, 18, 10, 6, 15];
        var plan = new ForecastPlan(null!, new Area(1, 1, 36, 1), 0, 8, 12, .95, false);
        c = Sales(36, i => 100 + (2 * i) + year[i % 12] + (i * 7 % 5));
        c.Ed.MakeForecast(plan with { Sheet = c.S }, "Forecast");
        Keep(c.Ed, "forecast-year");
        c = Sales(30, i => 100 + (3.7 * i) + (i * 13 % 11));
        c["B9"] = "";
        c["B20"] = "";
        c.Ed.MakeForecast(plan with { Sheet = c.S, Season = 0, Values = new Area(1, 1, 30, 1), Certainty = .8 }, "Forecast");
        c.Ed.MakeForecast(plan with { Sheet = c.S, Season = 0, Values = new Area(1, 1, 30, 1), GapsAreZero = true }, "Zeros");
        c.Ed.MakeForecast(plan with { Sheet = c.S, Season = 4, Times = null, Values = new Area(1, 1, 30, 1), Certainty = .99 }, "Rows");
        Keep(c.Ed, "forecast-gaps");
        c = Sales(20, i => 50 + (i % 4 * 10) + i);
        c["A22"] = "8/1/2024";
        c["B22"] = "33";
        c.Ed.MakeForecast(plan with { Sheet = c.S, Season = 4, Sum = true, Values = new Area(1, 1, 21, 1) }, "Sum");
        c.Ed.MakeForecast(plan with { Sheet = c.S, Season = 4, Values = new Area(1, 1, 21, 1) }, "Mean");
        c.Ed.MakeForecast(plan with { Sheet = c.S, Season = 0, Values = new Area(1, 1, 5, 1), Ahead = 20 }, "Short");
        Keep(c.Ed, "forecast-repeats");
    }
}
