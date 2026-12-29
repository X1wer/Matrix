// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.IO.Compression;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Matrix.Sheets.Templates;
using Xunit;
using Xunit.Abstractions;

namespace Matrix.Tests;

/// <summary>Cells that look like a slip: found where there is one, and not where there is none.</summary>
public class SuspectTests(ITestOutputHelper output)
{
    private static string Marks(Sheet s) => string.Join(" ", s.Suspects.All().Select(x => $"{x.At}:{x.Kind}"));

    /// <summary>A text gets into a cell as a text, whatever it looks like.</summary>
    private static void Text(Calc c, string from, params string[] texts)
    {
        var (r, col) = Calc.At(from);
        c.Book.History.Run("test", () =>
        {
            for (var i = 0; i < texts.Length; i++)
            {
                c.Book.Put(c.S, r + i, col, new Cell(texts[i], null, 0));
            }
        });
    }

    // ---- What Excel marks as well ----

    [Fact]
    public void AFormulaUnlikeTheOthersIsFound()
    {
        var c = new Calc().Fill("A1", "db|ár|összeg/1|5|=A2*B2/2|6|=A3*B3/3|7|=A4*B3/4|8|=A5*B5/5|9|=A6*B6");
        Assert.Equal("C4:Differs", Marks(c.S));
        var found = c.S.Suspects.At(3, 2)!;
        Assert.Equal(("=A4*B4", "21"), c.Ed.ProposalFor(c.S, found) is var (f, r) ? (f, r.Number.ToString(CultureInfo.InvariantCulture)) : default);
        c["C4"] = "=A4*B4";
        Assert.Equal("", Marks(c.S));
        // The first and the last one are often another one, and rightly so.
        c["C2"] = "=B2";
        c["C6"] = "=A6+B6";
        Assert.Equal("", Marks(c.S));
        // Along a row it is the same.
        c = new Calc().Fill("A1", "1|2|3|4|5/=A1*2|=B1*2|=C1*3|=D1*2|=E1*2");
        Assert.Equal("C2:Differs", Marks(c.S));
    }

    [Fact]
    public void SumsBelowAndBetweenAreNoSlips()
    {
        // Every column has its sum: those are like one another.
        var c = new Calc().Fill("A1", "a|b|c|d/1|2|=A2*B2|=C2*2/3|4|=A3*B3|=C3*2/5|6|=A4*B4|=C4*2/=SUM(A2:A4)|=SUM(B2:B4)|=SUM(C2:C4)|=SUM(D2:D4)/7|8|=A6*B6|=C6*2/9|1|=A7*B7|=C7*2/2|3|=A8*B8|=C8*2/=SUM(A6:A8)|=SUM(B6:B8)|=SUM(C6:C8)|=SUM(D6:D8)");
        Assert.Equal("", Marks(c.S));
        // One column alone, with a sum of its own in the middle.
        c = new Calc().Fill("A1", "1|=A1*2/2|=A2*2/3|=A3*2/|=SUM(B1:B3)/4|=A5*2/5|=A6*2/6|=A7*2");
        Assert.Equal("", Marks(c.S));
        // Two kinds of rows that take turns.
        c = new Calc().Fill("A1", "1|=A1*2/2|=A2+1/3|=A3*2/4|=A4+1/5|=A5*2/6|=A6+1/7|=A7*2");
        Assert.Equal("", Marks(c.S));
    }

    [Fact]
    public void ANumberTypedOverAFormulaIsFound()
    {
        var c = new Calc().Fill("A1", "1|5|=A1*B1/2|6|=A2*B2/3|7|999/4|8|=A4*B4/5|9|=A5*B5");
        Assert.Equal("C3:TypedOver", Marks(c.S));
        Assert.Equal(("=A3*B3", 21.0), c.Ed.ProposalFor(c.S, c.S.Suspects.At(2, 2)!) is var (f, r) ? (f, r.Number) : default);
        // Beside another typed number the whole row is meant to be typed.
        c = new Calc().Fill("A1", "1|=A1*2|=A1*3/2|=A2*2|=A2*3/3|50|60/4|=A4*2|=A4*3/5|=A5*2|=A5*3");
        Assert.Equal("", Marks(c.S));
        // A numbering that begins anew, and a balance that has been carried over: those below go on from them.
        c = new Calc().Fill("A1", "1/=A1+1/=A2+1/=A3+1/=A4+1/1/=A6+1/=A7+1/=A8+1/=A9+1");
        Assert.Equal("", Marks(c.S));
        c = new Calc().Fill("A1", "5|100/6|=B1+A2/7|=B2+A3/8|=B3+A4/9|500/7|=B5+A6/8|=B6+A7/9|=B7+A8");
        Assert.Equal("", Marks(c.S));
        // A word is no slip, and at the end of a list one goes on as one likes.
        c = new Calc().Fill("A1", "1|=A1*2/2|=A2*2/3|elmarad/4|=A4*2/5|=A5*2/6|=A6*2/7|100");
        Assert.Equal("", Marks(c.S));
    }

    [Fact]
    public void InATableTheFirstAndTheLastRowCountAsWell()
    {
        var c = new Calc().Fill("A1", "db|ár|összeg/1|5|/2|6|/3|7|/4|8|/5|9|");
        c.Ed.MakeTable(c.S, Calc.Range("A1:C6"), true);
        c["C2"] = "=[@db]*[@ár]";
        Assert.Equal("45", c["C6"]);
        Assert.Equal("", Marks(c.S));
        c["C6"] = "50";
        Assert.Equal("C6:TypedOver", Marks(c.S));
        c["C2"] = "7";
        Assert.Equal("C2:TypedOver C6:TypedOver", Marks(c.S));
    }

    [Fact]
    public void ASumThatStopsShortIsFound()
    {
        var c = new Calc().Fill("A1", "összeg/10/20/30/40/=SUM(A2:A4)");
        var found = Assert.Single(c.S.Suspects.All());
        Assert.Equal((SuspectKind.Omits, Calc.Range("A2:A4"), Calc.Range("A5:A5")), (found.Kind, found.Range, found.Left));
        Assert.Equal(("=SUM(A2:A5)", 100.0), c.Ed.ProposalFor(c.S, found) is var (f, r) ? (f, r.Number) : default);
        c["A6"] = "=SUM(A2:A5)";
        Assert.Equal("", Marks(c.S));
        // With an empty row before the sum, and in a longer formula.
        c = new Calc().Fill("A1", "10/20/30//=ROUND(SUM(A1:A2)*1.27,0)");
        Assert.Equal("A5:Omits", Marks(c.S));
        Assert.Equal("=ROUND(SUM(A1:A3)*1.27,0)", c.Ed.ProposalFor(c.S, c.S.Suspects.At(4, 0)!)!.Value.Formula);
        // From another place, when the list begins where the sum does and only its end is missing.
        c = new Calc().Fill("A1", "név|összeg||=SUM(B2:B6)/a|1/b|2/c|3/d|4/e|5/f|6");
        Assert.Equal("D1:Omits", Marks(c.S));
        // Across.
        c = new Calc().Fill("A1", "1|2|3|4|=SUM(A1:C1)");
        Assert.Equal("E1:Omits", Marks(c.S));
    }

    /// <summary>Sums that are meant to be of a part. Excel marks most of these.</summary>
    [Theory]
    [InlineData("2024/20/30/40/=SUM(A2:A4)")]
    [InlineData("1|=SUM(A1:A3)/2/3/4|=SUM(A4:A6)/5/6")]
    [InlineData("1|=AVERAGE(A1:A3)/2|=AVERAGE(A2:A4)/3|=AVERAGE(A3:A5)/4/5/6")]
    [InlineData("1|=SUM(A$1:A1)/2|=SUM(A$1:A2)/3|=SUM(A$1:A3)/4|=SUM(A$1:A4)")]
    [InlineData("1|=SUM(A1:A2)/2/3/4/5/6/7/8")]
    [InlineData("ár/20/30/40/50/15//=SUM(A2:A5)-A6")]
    [InlineData("ár/20/30/40/50/15//=SUM(A2:A5)+A6*2")]
    [InlineData("ár/20/30/40/50/15//=IF(A6>0,SUM(A2:A5),0)")]
    [InlineData("1|=SUM(A3:A6)/2/3/4/5/6/7")]
    [InlineData("1|=SUM(A1:A3)|=SUM(A4:A6)/2/3/4/5/6")]
    [InlineData("10/20/30/=SUM(A1:A3)/=A4*0.27/=A4+A5")]
    public void SumsOfAPartAreNoSlips(string table) => Assert.Equal("", Marks(new Calc().Fill("A1", table).S));

    [Fact]
    public void OnlyTheErrorThatOthersHaveItFromIsFound()
    {
        var c = new Calc();
        c["A1"] = "=1/0";
        c.Fill("B1", "=A1+1|=B1*2|=SUM(A1:C1)|=NA()|=IF(1,NA(),2)|=VLOOKUP(5,J1:K2,2,FALSE)|=NOSUCH(1)|=IFERROR(A1,0)");
        Assert.Equal("A1:Error G1:Error H1:Error", Marks(c.S));
        c = new Calc().Fill("A1", "=B1|=A1");
        Assert.Equal("A1:Error B1:Error", Marks(c.S));
    }

    // ---- Numbers that are texts ----

    [Fact]
    public void NumbersThatAreTextsAreFoundWhereTheyMatter()
    {
        var c = new Calc();
        c["A1"] = "összeg";
        Text(c, "A2", "12", "13", "14", "15");
        // Nobody asks for them so far: they may be anything.
        Assert.Equal("", Marks(c.S));
        c["A6"] = "=SUM(A2:A5)";
        Assert.Equal("A2:TextNumber A3:TextNumber A4:TextNumber A5:TextNumber", Marks(c.S));
        Assert.Equal(4, c.S.Suspects.Together(c.S.Suspects.At(3, 0)!).Count);
        c.Ed.MakeNumbers(c.S, [Calc.Range("A2:A5")]);
        Assert.Equal(("54", ""), (c["A6"], Marks(c.S)));
        c.Book.History.Undo();
        Assert.Equal("0", c["A6"]);
        // Among real numbers it does not take a sum.
        c = new Calc().Fill("A1", "ár/12/13//15/16");
        Text(c, "A4", "1,400.50");
        Assert.Equal("A4:TextNumber", Marks(c.S));
        c.Ed.MakeNumbers(c.S, [Calc.Range("A4:A4")]);
        Assert.Equal(1400.5, c.S.ValueAt(3, 0).Number);
        // In a condition of a sum it is a name like any other; what is added up is another column.
        c = new Calc();
        Text(c, "A1", "1051", "1052", "1053");
        c.Fill("B1", "1/2/3").Fill("C1", "=SUMIF(A1:A3,\"1051\",B1:B3)");
        Assert.Equal("", Marks(c.S));
        c["D1"] = "=SUMIFS(A1:A3,B1:B3,\">0\")";
        Assert.StartsWith("A1:TextNumber", Marks(c.S));
    }

    /// <summary>Codes, numbers of telephones and accounts, years above their columns: no slips, though some of them look like numbers.</summary>
    [Fact]
    public void CodesAreNoSlips()
    {
        var c = new Calc("hu-HU");
        Text(c, "A1", "0012", "0013", "0014", "+36301234567", "11773016-11111018", "1177301611111018", "12A", "3/A");
        c["A9"] = "=SZUM(A1:A8)";
        Assert.Equal("", Marks(c.S));
        // The years of a table are texts, as all of its heads are.
        c = new Calc("hu-HU").Fill("A1", "|2024|2025/bér|5|6/lakás|7|8");
        c.Ed.MakeTable(c.S, Calc.Range("A1:C3"), true);
        c["B5"] = "=SZUM(B1:B3)";
        Assert.True(c.S.ValueAt(0, 1).IsText);
        Assert.Equal("", Marks(c.S));
        // And without a table.
        c = new Calc("hu-HU").Fill("B2", "5/6/7");
        Text(c, "B1", "2024");
        c["B5"] = "=SZUM(B1:B4)";
        Assert.Equal("", Marks(c.S));
        // A list of codes in which only some are written as texts.
        c = new Calc("hu-HU").Fill("A1", "kód/A12/15/B7/16/17");
        Text(c, "A7", "18");
        Assert.Equal("", Marks(c.S));
    }

    /// <summary>1.500 of a bank is no one and a half: what can be read in two ways is left to people.</summary>
    [Fact]
    public void WhatCanBeReadInTwoWaysIsLeftAlone()
    {
        var c = new Calc("hu-HU");
        Text(c, "A1", "1.500", "2.300 Ft", "-12.750", "1.200.000", "(12)", "12E3", "1e5", "€1.500");
        c["A9"] = "=SZUM(A1:A8)";
        Assert.Equal("", Marks(c.S));
        var before = Calc.State(c.Book);
        c.Ed.MakeNumbers(c.S, [Calc.Range("A1:A8")]);
        Assert.Equal(before, Calc.State(c.Book));
        // These can only be meant in one way.
        c = new Calc("hu-HU");
        Text(c, "A1", "1 500", "2300 Ft", "1,5", "0.5", "1500.25", "12%");
        c["A7"] = "=SZUM(A1:A6)";
        Assert.Equal(6, c.S.Suspects.All().Count);
        Assert.Equal(["1500", "2300", "1,5"], new[] { "A1", "A2", "A3" }.Select(at => string.Concat(c.Ed.NumberFor(c.S, Calc.At(at) is var (r, col) ? new CellPos(r, col) : default)!.Where(x => char.IsAsciiDigit(x) || x == ','))));
        c = new Calc();
        Text(c, "A1", "1,500", "2.300");
        c["A3"] = "=SUM(A1:A2)";
        Assert.Equal(2, c.S.Suspects.All().Count);
        c.Ed.MakeNumbers(c.S, [Calc.Range("A1:A2")]);
        Assert.Equal((1500.0, 2.3), (c.S.ValueAt(0, 0).Number, c.S.ValueAt(1, 0).Number));
    }

    /// <summary>What a filter hides is not changed, and not counted.</summary>
    [Fact]
    public void HiddenRowsAreNotCounted()
    {
        var c = new Calc("hu-HU").Fill("A1", "bolt|ár/a|/b|/a|/b|/b|/a|");
        Text(c, "B2", "1", "2", "3", "4", "5", "6");
        c["D1"] = "=SZUM(B2:B7)";
        c.Ed.ToggleFilter(c.S, Calc.Range("A1:B7"));
        c.Ed.SetFilter(c.S, Calc.Range("A1:B7"), null, 0, new FilterChoice { Rules = [new FilterRule("equal", "a")] });
        var together = c.S.Suspects.Together(c.S.Suspects.At(1, 1)!);
        Assert.Equal(["B2", "B4", "B7"], together.Select(p => p.ToString()));
        c.Ed.MakeNumbers(c.S, [.. together.Select(p => Area.Of(p.Row, p.Col))]);
        Assert.Equal([true, false, true, false, false, true], Enumerable.Range(1, 6).Select(r => c.S.ValueAt(r, 1).IsNumber));
    }

    [Fact]
    public void DaysThatAreTextsAreFoundAmongDays()
    {
        var c = new Calc("hu-HU").Fill("A1", "nap/2026.01.05/2026.01.06//2026.01.08");
        Text(c, "A4", "2026.01.07.");
        Assert.Equal("A4:TextDate", Marks(c.S));
        c.Ed.MakeNumbers(c.S, [Calc.Range("A4:A4")]);
        Assert.Equal((c.S.ValueAt(2, 0).Number + 1, ""), (c.S.ValueAt(3, 0).Number, Marks(c.S)));
        Assert.Equal(c.Shown("A3")[..8], c.Shown("A4")[..8]);
    }

    // ---- What is said to be all right ----

    [Fact]
    public void WhatIsAllRightIsQuiet()
    {
        var c = new Calc().Fill("A1", "1|=A1*2/2|=A2*2/3|=A3*3/4|=A4*2/5|=A5*2/6|7/7|=A7*2/8|=A8*2/9|=SUM(B1:B7)");
        c["C1"] = "=1/0";
        Assert.Equal("C1:Error B3:Differs B6:TypedOver B9:Omits", Marks(c.S));
        c.Ed.SetQuiet(c.S, [Calc.Range("B3:B3")], SuspectKind.Differs, true);
        c.Ed.SetQuiet(c.S, [Calc.Range("B9:B9")], SuspectKind.Omits, true);
        Assert.Equal("C1:Error B6:TypedOver", Marks(c.S));
        Assert.Equal(SuspectKind.Differs, c.S.Suspects.QuietAt(2, 1)!.Kind);
        // It goes with its cell, stands in the file, and Excel is quiet about it, too.
        c.Ed.InsertRows(c.S, 0, 1);
        Assert.Equal("C2:Error B7:TypedOver", Marks(c.S));
        var file = XlsxWriter.Write(c.Book);
        PreservationTests.AssertValid(file);
        var again = XlsxReader.Read(file, c.Book.Culture);
        Assert.Equal("C2:Error B7:TypedOver", Marks(again.Sheets[0]));
        Assert.Equal("<ignoredErrors><ignoredError sqref=\"B4\" formula=\"1\" calculatedColumn=\"1\" /><ignoredError sqref=\"B10\" formulaRange=\"1\" /></ignoredErrors>", again.Sheets[0].Element("ignoredErrors")!.ToString(System.Xml.Linq.SaveOptions.DisableFormatting).Replace(" xmlns=\"" + Sheet.Ns + "\"", ""));
        c.Book.History.Undo();
        // Another formula is another matter.
        c["B3"] = "=A3*4";
        Assert.Contains("B3:Differs", Marks(c.S));
        c.Book.History.Undo();
        Assert.DoesNotContain("B3", Marks(c.S));
        c.Ed.SetQuiet(c.S, [Calc.Range("B3:B3")], SuspectKind.Differs, false);
        Assert.Contains("B3:Differs", Marks(c.S));
        c.Book.History.Undo();
        c.Book.History.Undo();
        c.Book.History.Undo();
        Assert.Equal("C1:Error B3:Differs B6:TypedOver B9:Omits", Marks(c.S));
        Assert.Null(c.S.Element("ignoredErrors"));
    }

    [Fact]
    public void ExcelsOwnListIsUnderstood()
    {
        var c = new Calc().Fill("A1", "ár/12/13//15/16");
        Text(c, "A4", "14");
        c.Book.History.Run("test", () => c.Book.SetXml(c.S, "ignoredErrors", System.Xml.Linq.XElement.Parse("<ignoredErrors xmlns=\"" + Sheet.Ns + "\"><ignoredError sqref=\"A2:A3 A4:B9\" numberStoredAsText=\"1\"/><ignoredError sqref=\"X1\"/><ignoredError sqref=\"nonsense\" evalError=\"1\"/></ignoredErrors>")));
        Assert.Equal("", Marks(c.S));
        // Out of a larger area only this cell is taken.
        c.Ed.SetQuiet(c.S, [Calc.Range("A4:A4")], SuspectKind.TextNumber, false);
        Assert.Equal("A4:TextNumber", Marks(c.S));
        Assert.Contains("A5:B9", (string?)c.S.Element("ignoredErrors")!.Elements().First().Attribute("sqref"));
        Assert.DoesNotContain("A4:B9", (string?)c.S.Element("ignoredErrors")!.Elements().First().Attribute("sqref"));
    }

    [Fact]
    public void AProtectedSheetTellsAndChangesNothing()
    {
        var c = new Calc().Fill("A1", "1|=A1*2/2|=A2*2/3|=A3*3/4|=A4*2/5|=A5*2");
        c.Ed.SetStyle(c.S, [Calc.Range("B3:B3")], new StyleChange { HidesFormula = true });
        Assert.Equal("B3:Differs", Marks(c.S));
        c.Ed.Protect(c.S, default);
        // That a hidden formula is another one than the rest would already tell something about it.
        Assert.Equal("", Marks(c.S));
        Assert.Throws<EditRefusedException>(() => c.Ed.SetQuiet(c.S, [Calc.Range("B3:B3")], SuspectKind.Differs, true));
        Assert.Throws<EditRefusedException>(() => c.Ed.MakeNumbers(c.S, [Calc.Range("A1:A1")]));
        // Nor what a hidden formula reads, nor that its error comes from nowhere else.
        c = new Calc();
        Text(c, "A1", "12", "13", "14");
        c["C1"] = "=SUM(A1:A3)";
        c["C2"] = "=1/0";
        Assert.Equal("A1:TextNumber A2:TextNumber C2:Error A3:TextNumber", Marks(c.S));
        c.Ed.SetStyle(c.S, [Calc.Range("C1:C2")], new StyleChange { HidesFormula = true });
        c.Ed.Protect(c.S, default);
        Assert.Equal("", Marks(c.S));
    }

    /// <summary>However many pieces are taken out of however many others: what is left are the cells that were in none of them.</summary>
    [Fact]
    public void TakingAreasOutLeavesTheRest()
    {
        var random = new Random(40);
        Area Some() => new Area(random.Next(12), random.Next(6), 0, 0) is var a ? new Area(a.Row1, a.Col1, a.Row1 + random.Next(5), a.Col1 + random.Next(3)) : default;
        static HashSet<CellPos> Cells(IEnumerable<Area> all) => [.. from a in all from r in Enumerable.Range(a.Row1, a.Rows) from c in Enumerable.Range(a.Col1, a.Cols) select new CellPos(r, c)];
        for (var round = 0; round < 3000; round++)
        {
            List<Area> own = [.. Enumerable.Range(0, random.Next(1, 6)).Select(_ => Some())], holes = [.. Enumerable.Range(0, random.Next(0, 7)).Select(_ => Some())];
            var left = RuleEdit.Without(own, holes);
            var expected = Cells(own);
            expected.ExceptWith(Cells(holes));
            Assert.True(expected.SetEquals(Cells(left)), $"round {round}");
        }
    }

    /// <summary>Tens of thousands of texts, every other one of them a number and called all right: marks, silence and making numbers of them take no time.</summary>
    [Fact, Trait("Category", "Speed")]
    public void ManyOfThemTakeNoTime()
    {
        const int rows = 60_000;
        var book = Csv.Read(System.Text.Encoding.UTF8.GetBytes("Tétel;Összeg;Kétszer\n" + string.Concat(Enumerable.Range(0, rows).Select(i => $"Tétel {i};{i};{i * 2}\n"))), System.Globalization.CultureInfo.GetCultureInfo("hu-HU"), "Lap");
        var (ed, s) = (new Editor(book), book.Sheets[0]);
        void Took(string what, double most, Action act)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            act();
            output.WriteLine($"{what}: {watch.ElapsedMilliseconds} ms");
            Assert.True(watch.Elapsed.TotalSeconds < most, $"{what}: {watch.Elapsed}");
        }
        // Text in the column of numbers, as other programs hand it over.
        ed.SetStyle(s, [new Area(1, 3, rows, 3)], new StyleChange { Format = "@" });
        ed.SetInputs(s, [new Area(1, 3, rows, 3)], new CellPos(1, 3), "12");
        ed.SetInputs(s, [new Area(1, 4, rows, 4)], new CellPos(1, 4), "=B2*2");
        ed.SetInput(s, 0, 6, $"=SZUM(D2:D{rows + 1})");
        Took("all marks", 15, () => Assert.NotEmpty(s.Suspects.All()));
        List<Area> every = [.. Enumerable.Range(0, rows / 2).Select(i => Area.Of(1 + i * 2, 3))];
        Took("every other one is all right", 20, () => ed.SetQuiet(s, every, SuspectKind.TextNumber, true));
        Took("marks beside them", 15, () => s.Suspects.All());
        Took("typing one", 5, () => ed.SetInput(s, 1, 3, "'7"));
        Took("typing into all of them", 15, () => ed.SetInputs(s, [new Area(1, 3, rows, 3)], new CellPos(1, 3), "8"));
        Assert.DoesNotContain("ignoredError ", s.Xml.ToString(), StringComparison.Ordinal);
        book.History.Undo();
        Assert.Contains("ignoredError ", s.Xml.ToString(), StringComparison.Ordinal);
        Took("numbers out of all of them", 30, () => ed.MakeNumbers(s, [new Area(1, 3, rows, 3)]));
        Assert.DoesNotContain("ignoredError ", s.Xml.ToString(), StringComparison.Ordinal);
        Took("taken back", 15, () => book.History.Undo());
        // A list of codes that a hundred thousand formulas look something up in: the marks are asked for at every drawing.
        for (var i = 0; i < 500; i++)
        {
            ed.SetInput(s, i, 10, "'" + (1000 + i));
        }
        ed.SetInputs(s, [new Area(1, 12, rows, 13)], new CellPos(1, 12), "=FKERES(SZÖVEG(A2;\"0\");$K$1:$K$500;1;HAMIS)");
        Took("codes many read", 3, () =>
        {
            for (var i = 0; i < 500; i++)
            {
                Assert.Null(s.Suspects.At(i, 10));
            }
        });
        // One below the other, all the same: how many there are.
        ed.SetInputs(s, [new Area(0, 15, rows, 15)], new CellPos(0, 15), "'12");
        ed.SetInput(s, 0, 16, "=SZUM(P:P)");
        Took("all of one kind", 6, () => Assert.Equal(rows + 1, s.Suspects.Together(s.Suspects.At(50, 15)!).Count));
    }

    [Fact]
    public void BothCanBeRecorded()
    {
        var c = new Calc().Fill("A1", "ár/12/13//15/16");
        Text(c, "A4", "14");
        var recording = MacroTests.Record(c, () =>
        {
            c.Ed.SetQuiet(c.S, [Calc.Range("A4:A4")], SuspectKind.TextNumber, true);
            c.Ed.MakeNumbers(c.S, [Calc.Range("A2:A6")]);
        });
        Assert.Equal([typeof(QuietStep), typeof(MakeNumbersStep)], recording.Steps.Select(s => s.GetType()));
        Assert.Equal(14, c.S.ValueAt(3, 0).Number);
    }

    // ---- How often it is wrong ----

    /// <summary>Workbooks as people have them: the templates, and all that Excel has made for the other tests. What is marked there is looked at here, one by one.</summary>
    [Fact]
    public void HardlyAnythingIsMarkedWhereNothingIsWrong()
    {
        foreach (var language in new[] { "hu-HU", "en-US" })
        {
            foreach (var t in Template.All)
            {
                var book = t.Make(CultureInfo.GetCultureInfo(language), new DateTime(2026, 12, 27));
                Assert.All(book.Sheets.Where(s => s.IsWorksheet), s => Assert.Equal("", Marks(s)));
            }
        }
        var (cells, marks) = (0, new List<string>());
        void Look(string name, byte[] file)
        {
            var book = XlsxReader.Read(file, CultureInfo.GetCultureInfo("hu-HU"));
            foreach (var s in book.Sheets.Where(s => s.IsWorksheet))
            {
                cells += s.Cells.Count;
                marks.AddRange(s.Suspects.All().Where(x => x.Kind != SuspectKind.Error).Select(x => $"{name} {s.Name}!{x.At} {x.Kind}"));
            }
        }
        var assembly = typeof(SuspectTests).Assembly;
        foreach (var name in assembly.GetManifestResourceNames())
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            if (name.EndsWith(".xlsx", StringComparison.Ordinal))
            {
                Look(name, ms.ToArray());
            }
            else if (name.EndsWith(".zip", StringComparison.Ordinal))
            {
                using var zip = new ZipArchive(ms);
                foreach (var e in zip.Entries.Where(e => e.Name.EndsWith(".xlsx", StringComparison.Ordinal)))
                {
                    using var one = new MemoryStream();
                    using var s = e.Open();
                    s.CopyTo(one);
                    Look(name + "/" + e.Name, one.ToArray());
                }
            }
        }
        Assert.True(cells > 20_000, $"{cells} cells");
        Assert.True(marks.Count == 0, $"{marks.Count} of {cells} cells:\n" + string.Join("\n", marks.Take(60)));
    }
}
