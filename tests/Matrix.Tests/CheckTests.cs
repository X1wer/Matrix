// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Xml.Linq;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;
using Xunit;

namespace Matrix.Tests;

/// <summary>What may be typed where ("data validation"), and the lists to choose from. The expected results were worked out by hand.</summary>
public class CheckTests
{
    private const string Names = "xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:x14=\"http://schemas.microsoft.com/office/spreadsheetml/2009/9/main\" xmlns:xm=\"http://schemas.microsoft.com/office/excel/2006/main\" xmlns:mc=\"http://schemas.openxmlformats.org/markup-compatibility/2006\" xmlns:x12ac=\"http://schemas.microsoft.com/office/spreadsheetml/2011/1/ac\"";

    private static Calc New() => new("hu-HU");

    /// <summary>Puts checks into the sheet as a file would have them; "x14:" ones go among the extensions.</summary>
    private static void Checks(Calc c, params string[] checks)
    {
        var xml = new XElement(c.S.Xml);
        xml.Elements().Where(e => e.Name.LocalName is "dataValidations" or "extLst").Remove();
        string old = string.Concat(checks.Where(x => !x.StartsWith("<x14:", StringComparison.Ordinal))), newer = string.Concat(checks.Where(x => x.StartsWith("<x14:", StringComparison.Ordinal)));
        if (old.Length > 0)
        {
            Sheet.Insert(xml, XElement.Parse($"<dataValidations {Names} count=\"{checks.Length}\">{old}</dataValidations>"));
        }
        if (newer.Length > 0)
        {
            Sheet.Insert(xml, XElement.Parse($"<extLst {Names}><ext uri=\"{{CCE6A557-97BC-4b89-ADB6-D9C93CAAB3DF}}\"><x14:dataValidations count=\"1\">{newer}</x14:dataValidations></ext></extLst>"));
        }
        c.Book.History.Run("checks", () => c.Book.SetXml(c.S, xml), null);
    }

    private static string Check(string type, string area, string first, string second = "", string more = "") =>
        $"<dataValidation type=\"{type}\" allowBlank=\"1\" showErrorMessage=\"1\" {more} sqref=\"{area}\"><formula1>{first}</formula1>{(second.Length > 0 ? $"<formula2>{second}</formula2>" : "")}</dataValidation>";

    private static string List(Calc c, string cell, Sheet? s = null)
    {
        var (row, col) = Calc.At(cell);
        return (s ?? c.S).Checks.ChoicesAt(row, col) is { } list ? string.Join("|", list.Shown.Select(x => x.Text)) : "-";
    }

    private static string Wrong(Sheet s) => string.Join(' ', s.Checks.Wrong());

    /// <summary>Whether a cell takes what is typed.</summary>
    private static bool Takes(Calc c, string cell, string typed)
    {
        var before = c.Formula(cell);
        try
        {
            c[cell] = typed;
            return true;
        }
        catch (CheckFailedException)
        {
            Assert.Equal(before, c.Formula(cell));
            return false;
        }
    }

    private static string Areas(Sheet s) => string.Join(" | ", s.Checks.All.Select(r => string.Join(' ', r.Areas)));

    /// <summary>How many checks a sheet has in the older and in the newer form.</summary>
    private static string Form(Sheet s) => $"{s.Xml.Descendants(s.N + "dataValidation").Count()}+{s.Xml.Descendants(FormatRule.X14 + "dataValidation").Count()}";

    private static Workbook Again(Calc c)
    {
        var file = XlsxWriter.Write(c.Book);
        PreservationTests.AssertValid(file);
        var book = XlsxReader.Read(file, c.Book.Culture);
        book.Now = c.Book.Now;
        return book;
    }

    // ---- Each kind ----

    [Theory]
    [InlineData("whole", "between", "2", "5", "2 5 3", "1 6 2,5 alma IGAZ")]
    [InlineData("whole", "between", "5", "2", "2 5", "1 6")]
    [InlineData("whole", "notBetween", "2", "5", "1 6 -7", "2 5 3 7,5")]
    [InlineData("whole", "equal", "4", "", "4 =2*2", "5 =9/2")]
    [InlineData("whole", "notEqual", "4", "", "5", "4 4,5")]
    [InlineData("whole", "greaterThan", "4", "", "5", "4 4,1")]
    [InlineData("whole", "greaterThanOrEqual", "4", "", "4 5", "3")]
    [InlineData("whole", "lessThan", "4", "", "3 -3", "4")]
    [InlineData("whole", "lessThanOrEqual", "4", "", "4", "5 négy")]
    [InlineData("decimal", "between", "0.1", "0.3", "0,1 0,3 =0,1+0,2 20%", "0,09 0,31 1/3 x")]
    [InlineData("date", "between", "46000", "46010", "2025.12.09 2025.12.19 46005", "2025.12.08 2025.12.20 karácsony -1")]
    [InlineData("date", "greaterThanOrEqual", "TODAY()", "", "2026.12.22 2027.1.1", "2026.12.21")]
    [InlineData("time", "between", "0.25", "0.75", "6:00 18:00 12:30", "5:59 18:01 este")]
    [InlineData("textLength", "lessThanOrEqual", "4", "", "alma 1234 -123", "körte 12345 =\"abc\"&\"de\"")]
    [InlineData("textLength", "equal", "3", "", "abc 123", "ab")]
    [InlineData("custom", "", "ISTEXT(B2)", "", "alma", "12")]
    [InlineData("custom", "", "COUNTIF($B$1:$B$9,B2)=1", "", "9 más", "7 ALMA")]
    [InlineData("custom", "", "FIND(\"@\",B2)&gt;1", "", "a@b", "ab @b")]
    [InlineData("custom", "", "SUM(B:B)&lt;=20", "", "12 13", "14")]
    public void Kinds(string type, string op, string first, string second, string good, string bad)
    {
        var c = New().Fill("B1", "7//alma");
        Checks(c, Check(type, "B2", first, second, op.Length > 0 ? $"operator=\"{op}\"" : ""));
        foreach (var typed in good.Split(' '))
        {
            Assert.True(Takes(c, "B2", typed), typed);
            Assert.False(c.S.Checks.IsWrong(1, 1), typed);
        }
        c["B2"] = "";
        foreach (var typed in bad.Split(' '))
        {
            Assert.False(Takes(c, "B2", typed), typed);
        }
        // Nothing of the refused ones is left behind, not even to redo.
        Assert.Equal("", c["B2"]);
        Assert.False(c.Book.History.CanRedo);
        // Everything can be emptied.
        Assert.True(Takes(c, "B2", ""));
    }

    [Fact]
    public void LimitsFromCells()
    {
        var c = New().Fill("A1", "10|/20|");
        Checks(c, Check("whole", "B1:B3", "1", "$A1"));
        Assert.True(Takes(c, "B1", "10"));
        Assert.False(Takes(c, "B1", "11"));
        Assert.True(Takes(c, "B2", "20"));
        // An empty limit is none…
        Assert.True(Takes(c, "B3", "999"));
        // …unless the check says that empty cells count.
        Checks(c, Check("whole", "B1:B3", "1", "$A1").Replace("allowBlank=\"1\"", ""));
        Assert.False(Takes(c, "B3", "998"));
        // The limit has changed: what was good is so no more.
        Checks(c, Check("whole", "B1:B3", "1", "$A1"));
        c["B1"] = "10";
        c["A1"] = "5";
        Assert.Equal("B1", Wrong(c.S));
        // With the limit itself wrong nobody is kept from working.
        c["A1"] = "=1/0";
        Assert.True(Takes(c, "B1", "77"));
        // So it is when the formula has a function in it that is not known here.
        Checks(c, Check("custom", "D1", "_xlfn.JOVOBELI(D1)"));
        Assert.True(Takes(c, "D1", "8"));
        // A formula that looks at an empty cell.
        Checks(c, Check("custom", "D1", "D1&lt;=E1"));
        Assert.True(Takes(c, "D1", "8"));
        c["E1"] = "7";
        Assert.False(Takes(c, "D1", "9"));
    }

    [Fact]
    public void LevelsAndSilence()
    {
        var c = New();
        Checks(c, Check("whole", "A1", "1", "5", "errorStyle=\"warning\" errorTitle=\"Darab\" error=\"Öt alatt._x000a_Biztos?\""), Check("whole", "A2", "1", "5", "errorStyle=\"information\""), Check("whole", "A3", "1", "5").Replace("showErrorMessage=\"1\"", ""), "<dataValidation showInputMessage=\"1\" promptTitle=\"Cím\" prompt=\"Ide írd\" sqref=\"A4\"/>");
        var wrong = Assert.Throws<CheckFailedException>(() => c["A1"] = "9");
        Assert.Equal((CheckLevel.Ask, "Darab", "Öt alatt.\nBiztos?"), (wrong.Check.Level, wrong.Check.ProblemTitle, wrong.Check.Problem));
        Assert.Equal("", c["A1"]);
        c.Ed.SetInput(c.S, 0, 0, "9", accept: true);
        Assert.Equal("9", c["A1"]);
        Assert.Equal(CheckLevel.Tell, Assert.Throws<CheckFailedException>(() => c["A2"] = "9").Check.Level);
        // A check that says nothing lets everything in, but it is shown among the wrong ones.
        c["A3"] = "9";
        c["A4"] = "bármi";
        Assert.Equal("A1 A3", Wrong(c.S));
        Assert.Equal(("Cím", "Ide írd"), (c.S.Checks.At(3, 0)!.PromptTitle, c.S.Checks.At(3, 0)!.Prompt));
        c.Book.History.Undo();
        c.Book.History.Undo();
        c.Book.History.Undo();
        Assert.Equal("", c["A1"]);
    }

    /// <summary>What is refused has never been there: neither in the cells that count with it, nor among the steps.</summary>
    [Fact]
    public void RefusedLeavesNothingBehind()
    {
        var c = New();
        c["A1"] = "3";
        c["B1"] = "=A1*2";
        Checks(c, Check("whole", "A1:A9", "1", "5"));
        c["C1"] = "x";
        c.Book.History.Undo();
        Assert.True(c.Book.History.CanRedo);
        Assert.Throws<CheckFailedException>(() => c["A1"] = "9");
        Assert.Throws<CheckFailedException>(() => c["A2"] = "=B1+3");
        Assert.Equal(("3", "6", ""), (c["A1"], c["B1"], c["A2"]));
        c["A1"] = "4";
        Assert.Equal("8", c["B1"]);
        c.Book.History.Undo();
        Assert.Equal(("3", "6"), (c["A1"], c["B1"]));
    }

    // ---- Lists ----

    [Fact]
    public void WhereListsComeFrom()
    {
        var c = New().Fill("A1", "Lakbér/Gáz//Víz/gáz/  /12,5");
        c.Ed.SetStyle(c.S, [Calc.Range("A7")], new StyleChange { Format = "0.00\\ \"m3\"" });
        c.Ed.AddSheet(1, "Más lap");
        var other = c.Book.FindSheet("Más lap")!;
        c.Ed.SetInput(other, 0, 0, "egy");
        c.Ed.SetInput(other, 0, 1, "kettő");
        c.Ed.DefineName("Tételek", c.S, Calc.Range("A1:A4"));
        c.Fill("C1", "Tételek|A4|Más lap!A1:B1|semmi");
        string From(string formula, string cell = "F1")
        {
            Checks(c, Check("list", "F1:F9", formula));
            return List(c, cell);
        }
        // Written out: trimmed, without empty ones and repetitions.
        Assert.Equal("igen|nem|talán", From("\"igen, nem,,talán,IGEN\""));
        Assert.Equal("a\"b|c", From("\"a\"\"b,c\""));
        // Cells: as they are shown, empty ones left out.
        Assert.Equal("Lakbér|Gáz|Víz|12,50 m3", From("$A$1:$A$8"));
        Assert.Equal("Lakbér|Gáz|Víz|12,50 m3", From("$A:$A"));
        Assert.Equal("egy|kettő", From("'Más lap'!$A$1:$B$1"));
        // Relative: the list goes on with the cell.
        Assert.Equal("Gáz|Víz", From("A1:A3", "F2"));
        Assert.Equal("Lakbér|Gáz|Víz", From("Tételek"));
        Assert.Equal("Lakbér|Gáz|Víz", From("INDIRECT(C1)"));
        Assert.Equal("Víz", From("INDIRECT(D1)"));
        Assert.Equal("egy|kettő", From("INDIRECT(\"'Más lap'!A1:B1\")"));
        Assert.Equal("Gáz|Víz", From("OFFSET($A$1,1,0,3,1)"));
        Assert.Equal("egy|kettő", From("IF($C$1=\"\",$A$1:$A$4,'Más lap'!$A$1:$B$1)".Replace("=\"\"", "&lt;&gt;\"x\"").Replace("$A$1:$A$4,'Más lap'!$A$1:$B$1", "'Más lap'!$A$1:$B$1,$A$1:$A$4")));
        // Nothing to be found: no list, and nobody is stopped.
        Assert.Equal("-", From("INDIRECT(F1)"));
        Assert.True(Takes(c, "F1", "akármi"));
        Assert.Equal("-", From("#REF!"));
        Assert.True(Takes(c, "F1", "akármi más"));
        Assert.Equal("", From("$Z$1:$Z$9"));
        Assert.True(Takes(c, "F1", "akármi"));
        // As Excel writes items with a comma.
        Checks(c, "<dataValidation type=\"list\" allowBlank=\"1\" showErrorMessage=\"1\" sqref=\"F1:F9\"><mc:AlternateContent><mc:Choice Requires=\"x12ac\"><x12ac:list>\"1,5\",\"2,5\",3</x12ac:list></mc:Choice><mc:Fallback><formula1>\"1,5,2,5,3\"</formula1></mc:Fallback></mc:AlternateContent></dataValidation>");
        Assert.Equal("1,5|2,5|3", List(c, "F1"));
        Assert.True(Takes(c, "F1", "2,5"));
        Assert.False(Takes(c, "F1", "5"));
        // The newer form.
        Checks(c, "<x14:dataValidation type=\"list\" allowBlank=\"1\" showErrorMessage=\"1\"><x14:formula1><xm:f>'Más lap'!$A$1:$B$1</xm:f></x14:formula1><xm:sqref>F1:F9 H1</xm:sqref></x14:dataValidation>");
        Assert.Equal("egy|kettő", List(c, "H1"));
        Assert.False(Takes(c, "H1", "három"));
        // The list changes with its cells.
        c.Ed.SetInput(other, 0, 1, "három");
        Assert.True(Takes(c, "H1", "három"));
        // The way back to typing goes over the list as well: both forms are known, with or without an arrow.
        Assert.True(c.S.Checks.At(0, 5)!.HasArrow);
        Checks(c, Check("list", "F1", "\"a,b\"", more: "showDropDown=\"1\""));
        Assert.False(c.S.Checks.At(0, 5)!.HasArrow);
    }

    [Fact]
    public void TypedAndChosen()
    {
        var c = New().Fill("A1", "Villany/12,5/2026.12.24/'007/IGAZ");
        c.Ed.SetStyle(c.S, [Calc.Range("A2")], new StyleChange { Format = "0.0" });
        Checks(c, Check("list", "C1:C9", "$A$1:$A$5"));
        // The list's own spelling gets into the cell.
        Assert.True(Takes(c, "C1", " villany"));
        Assert.Equal("Villany", c["C1"]);
        Assert.True(Takes(c, "C2", "12,5"));
        Assert.True(Takes(c, "C3", "2026.12.24"));
        Assert.True(Takes(c, "C5", "igaz"));
        Assert.False(Takes(c, "C1", "Vill"));
        Assert.False(Takes(c, "C1", "12"));
        // A formula counts by its result.
        Assert.True(Takes(c, "C6", "=A1"));
        Assert.False(Takes(c, "C7", "=A1&\"x\""));
        // Chosen ones: the value itself, with the look of its cell where the target has none of its own.
        var list = c.S.Checks.ChoicesAt(6, 2)!.Shown;
        Assert.Equal(["Villany", "12,5", "2026.12.24", "007", "IGAZ"], list.Select(x => x.Text.Replace(" ", "").TrimEnd('.')));
        for (var i = 0; i < list.Count; i++)
        {
            c.Ed.Choose(c.S, 10 + i, 2, list[i]);
        }
        Assert.Equal(["Villany", "12,5", list[2].Text, "007", "IGAZ"], Enumerable.Range(11, 5).Select(r => c.Shown($"C{r}")));
        Assert.Equal("'007", c.Formula("C14"));
        Assert.True(c.S.ValueAt(12, 2).IsNumber);
        Assert.Equal("undo.choose", c.Book.History.UndoName);
        c.Book.History.Undo();
        Assert.Equal("", c["C15"]);
        // Into several cells at once.
        c.Ed.SetInputs(c.S, [Calc.Range("C1:C4"), Calc.Range("E1")], new CellPos(0, 4), "Villany");
        Assert.Equal("Villany", c["C4"]);
        Assert.Throws<CheckFailedException>(() => c.Ed.SetInputs(c.S, [Calc.Range("E1:E3"), Calc.Range("C3:C4")], new CellPos(0, 4), "rossz"));
        Assert.Equal(("Villany", ""), (c["C4"], c["E2"]));
        // In a merged cell the check of its first cell counts.
        c.Ed.Merge(c.S, Calc.Range("C8:D9"), false);
        Assert.Equal(list.Count, c.S.Checks.ChoicesAt(8, 3)!.Shown.Count);
    }

    /// <summary>Measured by itself: other tests at the same time would be measured, too.</summary>
    [Trait("Category", "Speed")]
    [Collection(nameof(SpeedTests))]
    public class Speed
    {
        [Fact]
        public void LongListsAreQuick()
        {
            var c = New();
            c.Book.History.Run("fill", () =>
            {
                for (var r = 0; r < 60_000; r++)
                {
                    c.Book.Put(c.S, r, 0, new Cell($"tétel {r}", null, 0));
                    c.Book.Put(c.S, r, 2, new Cell(r % 100 == 7 ? "nincs" : $"TÉTEL {r * 7 % 60_000}", null, 0));
                }
            }, null);
            Checks(c, Check("list", "C:C", "$A:$A"));
            var clock = System.Diagnostics.Stopwatch.StartNew();
            Assert.Equal((600, 100), (c.S.Checks.Wrong().Count, c.S.Checks.Wrong(100).Count));
            Assert.Equal(Choices.MaxShown, c.S.Checks.ChoicesAt(5, 2)!.Shown.Count);
            c["C1"] = "tétel 59999";
            Assert.True(clock.ElapsedMilliseconds < 3000, $"{clock.ElapsedMilliseconds} ms");
        }
    }

    // ---- Made here ----

    public static TheoryData<string, CheckDraft, string, string> Drafts => new()
    {
        { "written out", new CheckDraft(CheckKind.List) { Items = ["igen", "nem", "talán \"igen\""] }, "igen", "soha" },
        { "from cells", new CheckDraft(CheckKind.List) { First = "=$H$1:$H$3", HasArrow = false }, "alma", "dió" },
        { "from another sheet", new CheckDraft(CheckKind.List) { First = "='Más lap'!$A$1:$A$2", Problem = "Csak a listából.", ProblemTitle = "Hoppá" }, "egy", "dió" },
        { "from a name", new CheckDraft(CheckKind.List) { First = "=Gyümölcs", Level = CheckLevel.Ask }, "körte", "dió" },
        { "from a formula", new CheckDraft(CheckKind.List) { First = "=INDIREKT($I$1)" }, "körte", "dió" },
        { "whole", new CheckDraft(CheckKind.Whole) { Comparison = Comparison.Between, First = "1", Second = "10", Prompt = "1 és 10 között" }, "10", "11" },
        { "any whole", new CheckDraft(CheckKind.Whole), "-5", "1,5" },
        { "any number", new CheckDraft(CheckKind.Number) { Level = CheckLevel.Tell }, "-5,5", "sok" },
        { "number", new CheckDraft(CheckKind.Number) { Comparison = Comparison.NotBetween, First = "-1,5", Second = "=$H$9*2" }, "3", "-1" },
        { "date", new CheckDraft(CheckKind.Date) { Comparison = Comparison.AtLeast, First = "2026. 01. 01." }, "2026.05.01", "2025.12.31" },
        { "any date", new CheckDraft(CheckKind.Date), "2026.05.01", "holnap" },
        { "today", new CheckDraft(CheckKind.Date) { Comparison = Comparison.AtMost, First = "=MA()" }, "2026.12.22", "2026.12.23" },
        { "time", new CheckDraft(CheckKind.Time) { Comparison = Comparison.Less, First = "12:00:00" }, "11:59", "12:00" },
        { "length", new CheckDraft(CheckKind.Length) { Comparison = Comparison.Equal, First = "4", AllowsBlank = false }, "1234", "123" },
        { "formula", new CheckDraft(CheckKind.Formula) { First = "=DARABTELI($B$2:$B$9;B2)=1" }, "egyetlen", "hetedik" },
        { "message alone", new CheckDraft(CheckKind.Any) { Prompt = "Ide a neved kerül.", PromptTitle = "Név" }, "bármi", "" },
    };

    [Theory]
    [MemberData(nameof(Drafts))]
    public void MadeWrittenAndRead(string name, CheckDraft draft, string good, string bad)
    {
        _ = name;
        var c = New().Fill("H1", "alma|Gyümölcs/körte/szilva").Fill("B7", "hetedik");
        c.Ed.AddSheet(1, "Más lap");
        var other = c.Book.FindSheet("Más lap")!;
        c.Ed.SetInput(other, 0, 0, "egy");
        c.Ed.SetInput(other, 1, 0, "kettő");
        c.Ed.DefineName("Gyümölcs", c.S, Calc.Range("H1:H3"));
        c.Ed.SetCheck(c.S, null, [Calc.Range("B2:B6"), Calc.Range("D2")], draft);
        Assert.Equal(draft.First.Contains("Más", StringComparison.Ordinal) ? "0+1" : "1+0", Form(c.S));
        var book = Again(c);
        foreach (var s in new[] { c.S, book.Sheets[0] })
        {
            var ed = new Editor(s.Book);
            ed.SetInput(s, 1, 1, good);
            Assert.False(s.Checks.IsWrong(1, 1));
            ed.SetInput(s, 1, 3, good, true);
            if (bad.Length > 0)
            {
                Assert.Throws<CheckFailedException>(() => ed.SetInput(s, 2, 1, bad));
            }
            // What was asked for can be given back, to change it.
            Assert.Equal(draft, ed.Draft(s, Assert.Single(s.Checks.All)));
            Assert.Equal("D2 B2:B6", string.Join(' ', s.Checks.All[0].Areas.OrderBy(a => a.Rows)));
        }
        // Nothing of it is left after deleting it.
        var again = new Editor(book);
        again.RemoveCheck(book.Sheets[0], book.Sheets[0].Checks.All[0]);
        Assert.DoesNotContain("dataValidation", book.Sheets[0].Xml.ToString());
        Assert.DoesNotContain("extLst", book.Sheets[0].Xml.ToString());
        PreservationTests.AssertValid(XlsxWriter.Write(book));
        book.History.Undo();
        Assert.Single(book.Sheets[0].Checks.All);
    }

    [Fact]
    public void GivenAsTyped()
    {
        var c = New().Fill("H1", "a|b/c|d");
        CheckDraft Set(CheckDraft d)
        {
            c.Ed.SetCheck(c.S, null, [Calc.Range("B2:B6")], d);
            return c.Ed.Draft(c.S, c.S.Checks.At(1, 1)!)!;
        }
        string Refused(CheckDraft d) => Assert.Throws<EditRefusedException>(() => Set(d)).Key;
        // A list always means the same cells, however they were typed.
        Assert.Equal("=$H$1:$H$2", Set(new(CheckKind.List) { First = "h1:h2" }).First);
        Assert.Equal("=$H$1:$H$2", Set(new(CheckKind.List) { First = "=H1:H2" }).First);
        Assert.Equal("=$H$1:$H$2", Set(new(CheckKind.List) { First = "=Munka1!H1:H2" }).First);
        Assert.Equal("=$H:$H", Set(new(CheckKind.List) { First = "=H:H" }).First);
        // The limits in either order; a cell without the "=" sign.
        var swapped = Set(new(CheckKind.Whole) { Comparison = Comparison.Between, First = "9", Second = "3" });
        Assert.Equal(("3", "9"), (swapped.First, swapped.Second));
        Assert.Equal("=$H$1", Set(new(CheckKind.Number) { Comparison = Comparison.Less, First = "H1" }).First);
        Assert.Equal("2026.12.24", Set(new(CheckKind.Date) { Comparison = Comparison.Less, First = "2026. december 24." }).First.TrimEnd('.').Replace(" ", ""));
        Assert.Equal("8:30:00", Set(new(CheckKind.Time) { Comparison = Comparison.Less, First = "8:30" }).First);
        // The new one took the place of the old ones every time.
        Assert.Single(c.S.Checks.All);
        Assert.Equal("refused.checkEmpty", Refused(new(CheckKind.List) { Items = [" "] }));
        Assert.Equal("refused.checkComma", Refused(new(CheckKind.List) { Items = ["1,5", "2"] }));
        Assert.Equal("refused.checkLong", Refused(new(CheckKind.List) { Items = [.. Enumerable.Range(0, 60).Select(i => $"elem{i}")] }));
        Assert.Equal("refused.checkSource", Refused(new(CheckKind.List) { First = "=H1:I2" }));
        Assert.Equal("refused.checkSource", Refused(new(CheckKind.List) { First = "=nincsilyen" }));
        Assert.Equal("refused.checkSource", Refused(new(CheckKind.List) { First = "alma" }));
        Assert.Equal("refused.checkFormula", Refused(new(CheckKind.List) { First = "={1;2}" }));
        Assert.Equal("refused.checkFormula", Refused(new(CheckKind.Formula) { First = "=[Más.xlsx]Lap!A1=1" }));
        Assert.Equal("refused.checkUnknown", Refused(new(CheckKind.Formula) { First = "=NINCSILYEN(B2)" }));
        Assert.Equal("refused.checkFormulaEmpty", Refused(new(CheckKind.Formula) { First = " = " }));
        Assert.Equal("refused.checkLimit", Refused(new(CheckKind.Whole) { Comparison = Comparison.Less }));
        Assert.Equal("refused.ruleNumber", Refused(new(CheckKind.Whole) { Comparison = Comparison.Less, First = "sok" }));
        Assert.Equal("refused.checkDate", Refused(new(CheckKind.Date) { Comparison = Comparison.Less, First = "12" }));
        Assert.Equal("refused.checkTime", Refused(new(CheckKind.Time) { Comparison = Comparison.Less, First = "8" }));
        Assert.Equal("refused.checkText", Refused(new(CheckKind.Any) { Prompt = new string('x', 256) }));
        Assert.Throws<FormulaException>(() => Set(new(CheckKind.Formula) { First = "=SZUM(" }));
        // Changed for fewer cells: the others lose it. Another one over a part of it: the rest keeps the old one.
        c.Ed.SetCheck(c.S, c.S.Checks.All[0], [Calc.Range("B2:B4")], new(CheckKind.Whole));
        Assert.Equal("B2:B4", Areas(c.S));
        c.Ed.SetCheck(c.S, null, [Calc.Range("B3")], new(CheckKind.Date));
        Assert.Equal("B2 B4 | B3", Areas(c.S));
        // Formulas left as they were mean the same cells for the cells that keep the check, wherever it begins now.
        Checks(c, Check("list", "B2:B6", "$H2:$K2"), Check("whole", "C2:C6", "B2", "9"));
        foreach (var (check, area) in c.S.Checks.All.Zip(new[] { "B4:B6", "C5:C6" }).ToList())
        {
            c.Ed.SetCheck(c.S, check, [Calc.Range(area)], c.Ed.Draft(c.S, check)! with { Problem = "Nem jó." });
        }
        Assert.Equal("$H4:$K4 | B5,9", string.Join(" | ", c.S.Checks.All.Select(k => string.Join(',', k.Formulas))));
        PreservationTests.AssertValid(XlsxWriter.Write(c.Book));
        c.Book.History.Run("x", () => c.Book.SetXml(c.S, "sheetProtection", new XElement(Sheet.Ns + "sheetProtection", new XAttribute("sheet", 1))));
        Assert.Equal("refused.protected", Refused(new(CheckKind.Whole)));
    }

    // ---- Going with the cells ----

    [Fact]
    public void CopyingAndFilling()
    {
        var c = New().Fill("A1", "1|x/2|/3|/4|").Fill("H1", "a/b/c");
        Checks(c, Check("list", "B1", "$H$1:$H$3"), Check("whole", "C1:C2", "$A1", "9"));
        // The list goes with the cell; the same one gets more cells.
        c.Ed.Fill(c.S, Calc.Range("B1"), Calc.Range("B1:B3"));
        Assert.Equal("B1:B3 | C1:C2", Areas(c.S));
        c.Ed.Paste(c.Ed.Copy(c.S, Calc.Range("B1:C1")), c.S, Calc.Range("B4"));
        Assert.Equal("B1:B4 | C1:C2 C4", Areas(c.S));
        // Relative limits go on with it.
        Assert.False(Takes(c, "C4", "3"));
        Assert.True(Takes(c, "C4", "4"));
        // What is pasted stays, right or wrong, and the wrong ones can be found.
        Assert.Equal("B1 B2 B3 B4", Wrong(c.S));
        // A plain cell does not take a list away; its text is pasted all the same.
        c["E1"] = "a";
        c.Ed.Paste(c.Ed.Copy(c.S, Calc.Range("E1")), c.S, Calc.Range("B2"));
        Assert.Equal("B1:B4 | C1:C2 C4", Areas(c.S));
        Assert.Equal("B1 B3 B4", Wrong(c.S));
        // Values, formulas and formats alone bring none.
        foreach (var what in new[] { PasteWhat.Values, PasteWhat.Formulas, PasteWhat.Formats })
        {
            c.Ed.Paste(c.Ed.Copy(c.S, Calc.Range("B1")), c.S, Calc.Range("E2"), what);
        }
        c.Ed.PasteText(c.S, new CellPos(0, 1), "q\nb");
        Assert.Equal("B1:B4 | C1:C2 C4", Areas(c.S));
        Assert.Equal("B1 B3 B4", Wrong(c.S));
        // One with a check over one with another: its own check gets a cell more, the other one loses it.
        c.Ed.Paste(c.Ed.Copy(c.S, Calc.Range("C1")), c.S, Calc.Range("B2"));
        Assert.Equal("B1 B3:B4 | C1:C2 B2 C4", string.Join(" | ", c.S.Checks.All.Select(r => string.Join(' ', r.Areas.OrderBy(a => a.Row1)))));
        PreservationTests.AssertValid(XlsxWriter.Write(c.Book));
        c.Book.History.Undo();
        Assert.Equal("B1:B4 | C1:C2 C4", Areas(c.S));
        // To another sheet: there the list looks back here, and is written in the newer form.
        c.Ed.AddSheet(1, "Másik");
        var other = c.Book.FindSheet("Másik")!;
        c.Ed.Paste(c.Ed.Copy(c.S, Calc.Range("B1:C1")), other, Calc.Range("D2"));
        Assert.Equal("2+0", Form(other));
        Assert.Equal("$H$1:$H$3", other.Checks.At(1, 3)!.Formulas[0]);
        // To another workbook.
        var d = New();
        d.Ed.Paste(c.Ed.Copy(c.S, Calc.Range("B1:C1")).For(d.Book), d.S, Calc.Range("B2"));
        Assert.Equal("B2 | C2", Areas(d.S));
        Assert.Equal("$A2", d.S.Checks.At(1, 2)!.Formulas[0]);
        PreservationTests.AssertValid(XlsxWriter.Write(d.Book));
        // Turned over: the limit to the left becomes one above.
        c.Ed.Paste(c.Ed.Copy(c.S, Calc.Range("A1:C2")), c.S, Calc.Range("J10"), PasteWhat.All, true);
        Assert.Equal("J12:K12", string.Join(' ', c.S.Checks.At(11, 9)!.Areas.Where(a => a.Row1 > 8)));
        // Deleting the content leaves the check, deleting everything takes it.
        c.Ed.Clear(c.S, [Calc.Range("B1:B4")]);
        c.Ed.Clear(c.S, [Calc.Range("B1:B4")], false, true);
        Assert.NotNull(c.S.Checks.At(0, 1));
        c.Ed.Clear(c.S, [Calc.Range("B1:B2")], true, true);
        Assert.Equal((null, true), (c.S.Checks.At(0, 1), c.S.Checks.At(2, 1) is not null));
    }

    [Fact]
    public void MovingAndInserting()
    {
        var c = New().Fill("H1", "a/b/c");
        c.Ed.AddSheet(1, "Másik");
        var other = c.Book.FindSheet("Másik")!;
        Checks(c, Check("list", "B2:B5", "$H$1:$H$3"), Check("custom", "D2:D5", "C2&gt;$F$1"));
        // The cells of the list go elsewhere: the check follows them.
        c.Ed.Paste(c.Ed.Cut(c.S, Calc.Range("H1:H3")), c.S, Calc.Range("K5"));
        Assert.Equal("$K$5:$K$7", c.S.Checks.At(1, 1)!.Formulas[0]);
        c.Ed.Paste(c.Ed.Cut(c.S, Calc.Range("K5:K7")), other, Calc.Range("A1"));
        Assert.Equal("1+1", Form(c.S));
        Assert.Equal("a|b|c", List(c, "B2"));
        PreservationTests.AssertValid(XlsxWriter.Write(c.Book));
        // The checked cells go: the check goes along.
        c.Ed.Paste(c.Ed.Cut(c.S, Calc.Range("D2:D3")), c.S, Calc.Range("E8"));
        Assert.Equal("C2>$F$1", c.S.Checks.At(7, 4)!.Formulas[0]);
        Assert.Equal("D4:D5", string.Join(' ', c.S.Checks.At(3, 3)!.Areas));
        Assert.Null(c.S.Checks.At(1, 3));
        c.Ed.Paste(c.Ed.Cut(c.S, Calc.Range("B2")), other, Calc.Range("C1"));
        Assert.Equal("a|b|c", List(c, "C1", other));
        Assert.Equal("B3:B5", string.Join(' ', c.S.Checks.At(2, 1)!.Areas));
        PreservationTests.AssertValid(XlsxWriter.Write(c.Book));
        for (var i = 0; i < 4; i++)
        {
            c.Book.History.Undo();
        }
        Assert.Equal("B2:B5 | D2:D5", Areas(c.S));
        // Rows and columns.
        c.Ed.InsertRows(c.S, 3, 2);
        c.Ed.InsertCols(c.S, 0, 1);
        Assert.Equal("C2:C7 | E2:E7", Areas(c.S));
        Assert.Equal(("$I$1:$I$3", "D2>$G$1"), (c.S.Checks.All[0].Formulas[0], c.S.Checks.All[1].Formulas[0]));
        c.Ed.DeleteCols(c.S, 2, 1);
        Assert.Equal("D2:D7", Areas(c.S));
        // A copied sheet has checks of its own, for its own cells.
        c.Ed.DuplicateSheet(c.S);
        Assert.Equal("D2:D7", Areas(c.Book.Sheets[1]));
        PreservationTests.AssertValid(XlsxWriter.Write(c.Book));
        // Renaming a sheet reaches the lists that come from it.
        c.Ed.SetInput(other, 0, 0, "egy");
        c.Ed.SetCheck(c.S, null, [Calc.Range("A1")], new CheckDraft(CheckKind.List) { First = "=Másik!A1:A2" });
        c.Ed.RenameSheet(other, "Új név");
        Assert.Equal("egy", List(c, "A1"));
        Assert.Equal("='Új név'!$A$1:$A$2", c.Ed.Draft(c.S, c.S.Checks.At(0, 0)!)!.First);
    }

    [Fact]
    public void TheSampleFile()
    {
        var file = FullSample.Build();
        var book = XlsxReader.Read(file, System.Globalization.CultureInfo.GetCultureInfo("hu-HU"));
        var ed = new Editor(book);
        var s = book.FindSheet("Költségek")!;
        string Shown(string cell) => Calc.At(cell) is var (r, k) && s.Checks.ChoicesAt(r, k) is { } list ? string.Join('|', list.Shown.Select(x => x.Text)) : "-";
        Assert.Equal(("Lakbér|Villany|Gáz|Víz|Internet", "1,5|2,5|3", "alma|körte|szilva"), (Shown("A5"), Shown("E6"), Shown("E9")));
        Assert.Equal("", string.Join(' ', s.Checks.Wrong()));
        // Another check of each form is added and taken away: those of the file stay word for word, in the right order.
        ed.SetCheck(s, null, [Calc.Range("H1")], new CheckDraft(CheckKind.List) { First = "=Adatok!A2:A5" });
        ed.SetCheck(s, null, [Calc.Range("H2")], new CheckDraft(CheckKind.Whole));
        var saved = XlsxWriter.Write(book);
        PreservationTests.AssertValid(saved);
        XElement Xml(byte[] f) => OoxmlPackage.Read(f).Xml("xl/worksheets/sheet1.xml")!;
        var xml = Xml(saved);
        Assert.Equal(("4", "2"), ((string?)xml.Element(s.N + "dataValidations")!.Attribute("count"), (string?)xml.Descendants(FormatRule.X14 + "dataValidations").Single().Attribute("count")));
        Assert.Equal("200", (string?)xml.Element(s.N + "dataValidations")!.Attribute("xWindow"));
        Assert.Equal(["conditionalFormattings", "dataValidations", "sparklineGroups"], xml.Element(s.N + "extLst")!.Elements().Select(e => e.Elements().First().Name.LocalName));
        foreach (var (a, b) in CellCheck.Elements(Xml(file)).Zip(CellCheck.Elements(xml).Where(e => CellCheck.AreasOf(e)[0].Col1 != 7)))
        {
            Assert.Equal(a.ToString(), b.ToString());
        }
        ed.RemoveCheck(s, s.Checks.At(0, 7)!);
        ed.RemoveCheck(s, s.Checks.At(1, 7)!);
        Assert.Equal(CellCheck.Elements(Xml(file)).Select(e => e.ToString()), CellCheck.Elements(s.Xml).Select(e => e.ToString()));
        // A kind of a later version is kept, stops nobody, and is mentioned on opening.
        var strange = OoxmlPackage.Read(file);
        var sheet = Xml(file);
        sheet.Element(s.N + "dataValidations")!.Elements().First().SetAttributeValue("type", "regex");
        strange.Set("xl/worksheets/sheet1.xml", sheet);
        var later = XlsxReader.Read(strange.ToBytes(), book.Culture);
        Assert.Contains("validations", later.Notices);
        new Editor(later).SetInput(later.FindSheet("Költségek")!, 4, 0, "akármi");
        Assert.Contains("type=\"regex\"", System.Text.Encoding.UTF8.GetString(OoxmlPackage.Read(XlsxWriter.Write(later)).Bytes("xl/worksheets/sheet1.xml")!));
    }
}
