// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;
using Xunit;
using SortKey = Matrix.Sheets.Editing.SortKey;

namespace Matrix.Tests;

/// <summary>Groups that fold up, subtotals, repeated rows, texts taken apart, and how much there is in each category.</summary>
public class ListTests
{
    private const string Costs = "Dátum|Kategória|Tétel|Összeg|Darab/2026.01.05|Élelmiszer|Kenyér|890|1/2026.01.07|Rezsi|Villany|12500|1/2026.01.20|élelmiszer|Tej|1596|4/2026.02.02|Rezsi|Gáz|18400|1/2026.02.11|Élelmiszer|Alma|1350|3/2026.02.28|Ruha|Sál|4990|1";

    private static ListPlace List(Calc c, string at = "A1") => c.Ed.ListAt(c.S, Calc.Range(at));

    private static void Refused(string key, Action action) => Assert.Equal(key, Assert.Throws<EditRefusedException>(action).Key);

    /// <summary>Saves, has two others look at it, and reads it again.</summary>
    private static Workbook Saved(Workbook book)
    {
        var file = XlsxWriter.Write(book);
        PreservationTests.AssertValid(file);
        XlsxWriter.Verify(book, file);
        return XlsxReader.Read(file, book.Culture);
    }

    /// <summary>A sum under a list is not one of its rows: it would add up itself after sorting, and vanish behind a filter.</summary>
    [Fact]
    public void TheSumUnderAListStaysOutOfIt()
    {
        var c = new Calc("hu-HU").Fill("A1", "Mire|Mennyi/Tej|450/Kenyér|890/Alma|620/|=SZUM(B2:B4)");
        foreach (var at in new[] { "A1", "B3", "B5" })
        {
            Assert.Equal("A1:B4", A1.Range(c.Ed.ListRegion(c.S, Calc.Range(at))));
            Assert.Equal("A1:B4", A1.Range(c.Ed.TableAreaFor(c.S, Calc.Range(at))));
        }
        // What is around a cell is another question: this one the macros of Excel ask as well.
        Assert.Equal("A1:B5", A1.Range(c.Ed.Region(c.S, Calc.Range("A1"))));
        Assert.Equal(3, c.Ed.ChartSourceFor(c.S, [Calc.Range("A3")]).Rows[^1]);
        c.Ed.ToggleFilter(c.S, Calc.Range("A2"));
        Assert.Equal("A1:B4", A1.Range(c.S.Filters.Single().Area));
        c.Book.History.Undo();
        Both(c.Book, () => c.Ed.Sort(c.S, c.Ed.ListRegion(c.S, Calc.Range("B2")), [new SortKey(1, true)], true));
        Assert.Equal("890|620|450|1960|=SZUM(B2:B4)", $"{c["B2"]}|{c["B3"]}|{c["B4"]}|{c["B5"]}|{c.Formula("B5")}");
        var table = c.Ed.MakeTable(c.S, Calc.Range("B2"), true);
        Assert.Equal("A1:B4", A1.Range(table.Area));
        // A sum of only a part, or of something else, is a row like any other.
        foreach (var other in new[] { "=SZUM(B3:B4)", "=SZUM(C2:C4)", "=B2+B3", "5" })
        {
            var d = new Calc("hu-HU").Fill("A1", "Mire|Mennyi/Tej|450/Kenyér|890/Alma|620/|" + other);
            Assert.Equal("A1:B5", A1.Range(d.Ed.ListRegion(d.S, Calc.Range("A1"))));
        }
        // Sum and average below each other, and a list without a header.
        Assert.Equal("A1:A3", A1.Range(new Calc("hu-HU").Fill("A1", "1/2/3/=SZUM(A1:A3)/=ÁTLAG(A1:A3)") is var e ? e.Ed.ListRegion(e.S, Calc.Range("A2")) : default));
    }

    /// <summary>Does something, and sees that undoing and doing it again give the same workbooks.</summary>
    private static void Both(Workbook book, Action action)
    {
        var before = Calc.State(book);
        action();
        var after = Calc.State(book);
        Assert.NotEqual(before, after);
        book.History.Undo();
        Assert.Equal(before, Calc.State(book));
        book.History.Redo();
        Assert.Equal(after, Calc.State(book));
    }

    private static string Levels(Sheet s, int rows) => string.Concat(Enumerable.Range(0, rows).Select(r => s.Cells.Props(r) is var p && p.Hidden ? (char)('a' + p.Outline) : (char)('0' + p.Outline)));

    // ---- What a list is ----

    [Fact]
    public void AListIsFoundWithoutItsTitleAndTotals()
    {
        var c = new Calc("hu-HU").Fill("B3", "Kiadások/Tétel|Ár/Alma|450/Körte|600/Szilva|300/Összesen");
        c["C8"] = "=SZUM(C5:C7)";
        var list = List(c, "C6");
        Assert.Equal("B4:C7", A1.Range(list.Area));
        Assert.True(list.Header);
        Assert.Equal("B5:C7", A1.Range(list.Data));
        Assert.Equal(["Tétel", "Ár"], new[] { 0, 1 }.Select(i => c.Ed.ColumnName(list, i)));
        Assert.Equal([1], c.Ed.NumberColumnsOf(list));
        // What the user has selected is taken as it is, but for the totals.
        Assert.Equal("B5:C7", A1.Range(c.Ed.ListAt(c.S, Calc.Range("B5:C8")).Area));
        var plain = new Calc("hu-HU").Fill("A1", "1|alma|5/2|körte|6/3|alma|7/4|dió|9");
        list = List(plain);
        Assert.False(list.Header);
        Assert.Equal("B oszlop", plain.Ed.ColumnName(list, 1));
        Assert.Equal(1, plain.Ed.GroupColumnOf(list));
        Assert.Equal([2], plain.Ed.NumberColumnsOf(list));
    }

    // ---- Groups ----

    [Fact]
    public void RowsFoldUpAndOut()
    {
        var c = new Calc().Fill("A1", "1/2/3/4/5/6/7/8");
        c["B1"] = "=SUBTOTAL(9,A1:A8)";
        c["B2"] = "=SUBTOTAL(109,A1:A8)";
        Both(c.Book, () => c.Ed.Group(c.S, true, 1, 5));
        Both(c.Book, () => c.Ed.Group(c.S, true, 2, 3));
        Assert.Equal("01221100", Levels(c.S, 8));
        var outline = c.S.RowOutline;
        Assert.Equal(2, outline.Depth);
        Assert.Equal([(1, 1, 5, 6), (2, 2, 3, 4)], outline.Groups.Select(g => (g.Level, g.First, g.Last, g.Summary)));
        Assert.Equal(2, outline.At(2)!.Level);
        Assert.Equal(1, outline.At(4)!.Level);
        Assert.Equal(1, outline.At(6)!.Level);
        Assert.Null(outline.At(7));
        Both(c.Book, () => c.Ed.Fold(c.S, outline.Groups[1], true));
        Assert.Equal("01cc1100", Levels(c.S, 8));
        Assert.True(c.S.Cells.Props(4).Collapsed);
        Both(c.Book, () => c.Ed.Fold(c.S, c.S.RowOutline.Groups[0], true));
        Assert.Equal("0bccbb00", Levels(c.S, 8));
        // Rows folded away are still added up; only 109 leaves them out.
        Assert.Equal(["36", "16"], new[] { c["B1"], c["B2"] });
        // Folded out again, the inner group is still folded up.
        Both(c.Book, () => c.Ed.Fold(c.S, c.S.RowOutline.Groups[0], false));
        Assert.Equal("01cc1100", Levels(c.S, 8));
        var again = Saved(c.Book).Sheets[0];
        Assert.Equal("01cc1100", Levels(again, 8));
        Assert.True(again.Cells.Props(4).Collapsed);
        Assert.Equal("2", (string?)again.Element("sheetFormatPr")?.Attribute("outlineLevelRow"));
        Both(c.Book, () => c.Ed.ShowLevel(c.S, true, 3));
        Assert.Equal("01221100", Levels(c.S, 8));
        Assert.False(c.S.Cells.Props(4).Collapsed);
        Both(c.Book, () => c.Ed.ShowLevel(c.S, true, 1));
        Assert.Equal("0bccbb00", Levels(c.S, 8));
        Both(c.Book, () => c.Ed.ShowLevel(c.S, true, 2));
        Assert.Equal("01cc1100", Levels(c.S, 8));
        Both(c.Book, () => c.Ed.Ungroup(c.S, true, 2, 3));
        Assert.Equal("01111100", Levels(c.S, 8));
        Assert.False(c.S.Cells.Props(4).Collapsed);
        c.Ed.Fold(c.S, c.S.RowOutline.Groups[0], true);
        Both(c.Book, () => c.Ed.Ungroup(c.S, true, 0, 7));
        Assert.Equal("00000000", Levels(c.S, 8));
        Refused("refused.noGroup", () => c.Ed.Ungroup(c.S, true, 0, 7));
        Refused("refused.noGroup", () => c.Ed.ShowLevel(c.S, true, 1));
    }

    [Fact]
    public void ColumnsFoldUpAsWell()
    {
        var c = new Calc().Fill("A1", "1|2|3|4|5|6");
        Both(c.Book, () => c.Ed.Group(c.S, false, 1, 3));
        Both(c.Book, () => c.Ed.Fold(c.S, c.S.ColumnOutline.Groups.Single(), true));
        Assert.All([1, 2, 3], i => Assert.True(c.S.ColumnAt(i)!.Hidden));
        Assert.True(c.S.ColumnAt(4)!.Collapsed);
        var again = Saved(c.Book).Sheets[0];
        Assert.True(again.ColumnOutline.Groups.Single() is { First: 1, Last: 3, Summary: 4, IsFolded: true });
        // A column put in beside the group is not in it, one in its middle is.
        c.Ed.InsertCols(c.S, 5, 1);
        Assert.False(c.S.ColumnAt(5)?.Collapsed ?? false);
        c.Ed.Fold(c.S, c.S.ColumnOutline.Groups.Single(), false);
        c.Ed.InsertCols(c.S, 2, 1);
        c.Ed.InsertCols(c.S, 5, 1);
        Assert.True(c.S.ColumnOutline.Groups.Single() is { First: 1, Last: 4, IsFolded: false });
        Both(c.Book, () => c.Ed.Ungroup(c.S, false, 0, 9));
        Assert.Empty(c.S.ColumnOutline.Groups);
    }

    [Fact]
    public void GroupsFollowTheRows()
    {
        var c = new Calc().Fill("A1", "1/2/3/4/5/6");
        c.Ed.Group(c.S, true, 1, 3);
        Both(c.Book, () => c.Ed.InsertRows(c.S, 2, 2));
        Assert.Equal("01111100", Levels(c.S, 8));
        c.Ed.InsertRows(c.S, 6, 1);
        c.Ed.InsertRows(c.S, 1, 1);
        Assert.Equal("001111100", Levels(c.S, 9));
        c.Ed.DeleteRows(c.S, 3, 2);
        Assert.Equal("0011100", Levels(c.S, 7));
        for (var i = 0; i < 6; i++)
        {
            c.Ed.Group(c.S, true, 2, 3);
        }
        Refused("refused.outlineDeep", () => c.Ed.Group(c.S, true, 3, 5));
        c.Ed.Group(c.S, true, 5, 5);
        PreservationTests.AssertValid(XlsxWriter.Write(c.Book));
    }

    [Fact]
    public void FoldingLeavesTheFilterAlone()
    {
        var c = new Calc().Fill("A1", "Név|Hely/a|x/b|y/c|x/d|y/e|x");
        c.Ed.Group(c.S, true, 1, 4);
        c.Ed.ToggleFilter(c.S, Calc.Range("A1"));
        c.Ed.SetFilter(c.S, c.S.FilterArea!.Value, null, 1, new FilterChoice { Values = ["x"] });
        Assert.Equal("01b1b0", Levels(c.S, 6));
        Both(c.Book, () => c.Ed.Fold(c.S, c.S.RowOutline.Groups[0], true));
        Both(c.Book, () => c.Ed.Fold(c.S, c.S.RowOutline.Groups[0], false));
        Assert.Equal("01b1b0", Levels(c.S, 6));
        c.Ed.ShowLevel(c.S, true, 2);
        Assert.Equal("01b1b0", Levels(c.S, 6));
        c.Ed.Fold(c.S, c.S.RowOutline.Groups[0], true);
        c.Ed.Ungroup(c.S, true, 1, 4);
        Assert.Equal("00a0a0", Levels(c.S, 6));
    }

    // ---- Subtotals ----

    [Fact]
    public void EveryGroupIsSummedUp()
    {
        var c = new Calc("hu-HU").Fill("A1", Costs);
        var list = List(c, "B3");
        Assert.False(c.Ed.IsGrouped(list, 1, GroupUnit.Value));
        SubtotalResult? result = null;
        Both(c.Book, () => result = c.Ed.AddSubtotals(list, new SubtotalPlan(1, TotalKind.Sum, [3, 4])));
        Assert.Equal(3, result!.Groups);
        Assert.Null(result.Doubled);
        Assert.Equal("A1:E11", A1.Range(result.List.Area));
        Assert.Equal(["Kategória", "Élelmiszer", "élelmiszer", "Élelmiszer", "Élelmiszer összesen", "Rezsi", "Rezsi", "Rezsi összesen", "Ruha", "Ruha összesen", "Végösszeg"], Enumerable.Range(1, 11).Select(r => c["B" + r]));
        Assert.Equal(["=RÉSZÖSSZEG(9;D2:D4)", "3836"], new[] { c.Formula("D5"), c["D5"] });
        Assert.Equal(["30900", "4990", "39726"], new[] { c["D8"], c["D10"], c["D11"] });
        Assert.Equal(["8", "2", "1", "11"], new[] { c["E5"], c["E8"], c["E10"], c["E11"] });
        Assert.Equal("02221221210", Levels(c.S, 11));
        Assert.True(c.Book.Styles[c.S.StyleAt(4, 3)].Bold);
        Assert.False(c.Book.Styles[c.S.StyleAt(3, 3)].Bold);
        Assert.Equal(3, c.S.RowOutline.Groups.Count(g => g.Level == 2));
        // The level buttons: only the grand total, the subtotals, everything.
        c.Ed.ShowLevel(c.S, true, 2);
        Assert.Equal([1, 5, 8, 10, 11], Enumerable.Range(1, 11).Where(r => !c.S.Cells.Props(r - 1).Hidden));
        Assert.Equal("39726", c["D11"]);
        var again = Saved(c.Book);
        Assert.Equal("39726", Calc.Text(again.Sheets[0].ValueAt(10, 3)));
        Assert.Equal(7, again.Sheets[0].RowOutline.Groups.Count + 3);
        c.Ed.ShowLevel(c.S, true, 1);
        Both(c.Book, () => c.Ed.RemoveSubtotals(List(c, "B1")));
        Assert.Equal("0000000", Levels(c.S, 7));
        Refused("refused.noSubtotals", () => c.Ed.RemoveSubtotals(List(c)));
    }

    [Theory]
    [InlineData(TotalKind.Average, "Élelmiszer – átlag", "1278,66666667", "Átlag az egészben", "6621")]
    [InlineData(TotalKind.Count, "Élelmiszer – darab", "3", "Darab összesen", "6")]
    [InlineData(TotalKind.Max, "Élelmiszer – legnagyobb", "1596", "Legnagyobb az egészben", "18400")]
    [InlineData(TotalKind.Min, "Élelmiszer – legkisebb", "890", "Legkisebb az egészben", "890")]
    public void OtherKindsOfSubtotals(TotalKind kind, string name, string result, string all, string overall)
    {
        var c = new Calc("hu-HU").Fill("A1", Costs);
        c.Ed.AddSubtotals(List(c), new SubtotalPlan(1, kind, [3]));
        Assert.Equal([name, result, all, overall], new[] { c["B5"], c["D5"].Replace('.', ','), c["B11"], c["D11"] });
        Assert.Equal("", c["E5"]);
    }

    /// <summary>After the subtotals have been taken out, everything is as it was: formats, heights, notes, rules, formulas elsewhere.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WithoutSubtotalsTheListIsWhatItWas(bool reopened)
    {
        var c = new Calc("hu-HU").Fill("A1", Costs.Replace("élelmiszer", "Élelmiszer"));
        c["I1"] = "=SZUM(D2:D7)";
        c["I2"] = "=D4*2";
        c["I3"] = "=SZUM(D:D)";
        c["A10"] = "Alul";
        c["B10"] = "=D7";
        c["F3"] = "=D3/SZUM($D$2:$D$7)";
        c.Ed.Sort(c.S, Calc.Range("A1:F7"), [new SortKey(1, false)], true);
        c.Ed.SetStyle(c.S, [Calc.Range("D2:D7")], new StyleChange { Format = "#,##0\\ \"Ft\"" });
        c.Ed.SetStyle(c.S, [Calc.Range("C4")], new StyleChange { Fill = 0xFFFF00 });
        c.Ed.SetNote(c.S, new CellPos(4, 2), "jegyzet");
        c.Ed.SetLink(c.S, new CellPos(5, 2), LinkTarget.From("https://example.com/")!, null);
        c.Ed.AddRule(c.S, [Calc.Range("D2:D7")], new RuleDraft(RuleKind.Cell) { Comparison = Comparison.Greater, First = "5000", Look = new StyleChange { Bold = true } });
        c.Ed.SetCheck(c.S, null, [Calc.Range("B2:B7")], new CheckDraft(CheckKind.List) { Items = ["Élelmiszer", "Rezsi", "Ruha"] });
        c.Ed.AddPicture(c.S, FullSample.Picture, new DrawingPlace(new CellPos(5, 7), default, new CellPos(8, 9), default, (0, 0), (9525 * 40, 9525 * 30)));
        c.Ed.DefineName("Összegek", c.S, Calc.Range("D2:D7"));
        c.Ed.Group(c.S, true, 1, 2);
        var before = Calc.State(c.Book);
        var result = c.Ed.AddSubtotals(List(c), new SubtotalPlan(1, TotalKind.Sum, [3, 4]));
        Assert.Equal((c.S, new CellPos(0, 8)), result.Doubled);
        Assert.Equal("=SZUM(D2:D9)", c.Formula("I1"));
        Assert.True(c.S.Rules.All.Single().Areas.Single() == Calc.Range("D2:D9"));
        if (!reopened)
        {
            c.Ed.RemoveSubtotals(List(c));
            Assert.Equal(before, Calc.State(c.Book));
            return;
        }
        // Another day: from the file it is known as well what belongs to the subtotals.
        var values = c.S.Cells.In(Area.Whole).Count();
        var book = Saved(c.Book);
        var ed = new Editor(book);
        var s = book.Sheets[0];
        Assert.Equal(values, s.Cells.In(Area.Whole).Count());
        ed.RemoveSubtotals(ed.ListAt(s, Calc.Range("A1")));
        c.Book.History.Undo();
        foreach (var (r, k, cell) in c.S.Cells.In(Area.Whole))
        {
            Assert.Equal((cell.Value, cell.Formula?.FileText(r, k)), (s.ValueAt(r, k), s.Cells.Get(r, k)?.Formula?.FileText(r, k)));
        }
        Assert.Equal(c.S.Cells.In(Area.Whole).Count(), s.Cells.In(Area.Whole).Count());
        Assert.Equal(Levels(c.S, 12), Levels(s, 12));
        PreservationTests.AssertValid(XlsxWriter.Write(book));
    }

    [Fact]
    public void MonthsAndYearsMakeGroups()
    {
        var c = new Calc("hu-HU").Fill("A1", Costs);
        c.Ed.AddSubtotals(List(c), new SubtotalPlan(0, TotalKind.Sum, [3]) { Unit = GroupUnit.Month });
        Assert.Equal(["2026. január összesen", "2026. február összesen", "Végösszeg"], new[] { c["A5"], c["A9"], c["A10"] });
        Assert.Equal(["14986", "24740", "39726"], new[] { c["D5"], c["D9"], c["D10"] });
        // Asked for again, the old ones make room for the new ones.
        c.Ed.AddSubtotals(List(c), new SubtotalPlan(0, TotalKind.Count, [2]) { Unit = GroupUnit.Year });
        Assert.Equal(["2026 – darab", "Darab összesen", ""], new[] { c["A8"], c["A9"], c["A10"] });
        Assert.Equal("6", c["C8"]);
        Assert.Equal("022222210", Levels(c.S, 9));
    }

    [Fact]
    public void SubtotalsSayWhyNot()
    {
        var c = new Calc("hu-HU").Fill("A1", Costs);
        var plan = new SubtotalPlan(1, TotalKind.Sum, [3]);
        Refused("refused.subtotalColumns", () => c.Ed.AddSubtotals(List(c), plan with { Columns = [1] }));
        c.Ed.ToggleFilter(c.S, Calc.Range("A1"));
        c.Ed.SetFilter(c.S, c.S.FilterArea!.Value, null, 1, new FilterChoice { Values = ["Rezsi"] });
        Refused("refused.listFiltered", () => c.Ed.AddSubtotals(List(c), plan));
        c.Book.History.Undo();
        c.Ed.AddSubtotals(List(c), plan);
        c["H5"] = "megjegyzés";
        var before = Calc.State(c.Book);
        Refused("refused.subtotalOther", () => c.Ed.RemoveSubtotals(List(c)));
        Refused("refused.hasSubtotals", () => c.Ed.Sort(c.S, List(c).Area, [new SortKey(3, true)], true));
        Refused("refused.hasSubtotals", () => c.Ed.MakeTable(c.S, List(c).Area, true));
        Assert.Equal(before, Calc.State(c.Book));
        c["H5"] = "";
        c.Ed.RemoveSubtotals(List(c));
        c.Book.History.Undo();
        c.Book.History.Undo();
        c.Book.History.Undo();
        c.Book.History.Undo();
        c.Book.History.Undo();
        var table = c.Ed.MakeTable(c.S, Calc.Range("A1"), true);
        Refused("refused.subtotalTable", () => c.Ed.AddSubtotals(List(c), plan));
        Assert.Equal("A1:E7", A1.Range(List(c).Area));
        c.Ed.MakePlain(table, true);
        c.Fill("H1", "x|y/1|2/3|4");
        c.Ed.MakeTable(c.S, Calc.Range("H1"), true);
        Refused("refused.subtotalBeside", () => c.Ed.AddSubtotals(List(c), plan));
        c.Book.History.Undo();
        c.Ed.Merge(c.S, Calc.Range("C2:C3"), false);
        Refused("refused.listMerged", () => c.Ed.AddSubtotals(List(c), plan));
        var empty = new Calc();
        Refused("refused.listEmpty", () => empty.Ed.AddSubtotals(List(empty), plan));
    }

    /// <summary>Many rows put in or taken out at once are the same as one after the other.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void ManyRowsAtOnce(int seed)
    {
        var random = new Random(seed);
        string[] formulas = ["=SUM(A2:A9)", "=A5", "=SUM(A:A)", "=SUM(B3:C7)*2", "=$A$4&\"x\"", "=SUM(5:8)", "=A12", "=INDEX(A1:C20,3,1)"];
        Calc Made()
        {
            var c = new Calc();
            for (var r = 0; r < 20; r++)
            {
                c.Fill("A" + (r + 1), $"{r}|{r * 7 % 11}|t{r}");
                c.Ed.HideRows(c.S, r, r, r % 5 == 3);
            }
            for (var i = 0; i < formulas.Length; i++)
            {
                c["E" + (i * 2 + 1)] = formulas[i];
            }
            c.Ed.Merge(c.S, Calc.Range("G3:H6"), false);
            c.Ed.SetNote(c.S, new CellPos(6, 1), "n");
            c.Ed.AddRule(c.S, [Calc.Range("A2:B15")], new RuleDraft(RuleKind.Cell) { Comparison = Comparison.Greater, First = "5", Look = new StyleChange { Bold = true } });
            c.Ed.AddPicture(c.S, FullSample.Picture, new DrawingPlace(new CellPos(4, 9), default, new CellPos(9, 11), default, (0, 0), (9525 * 40, 9525 * 30)));
            c.Ed.DefineName("list", c.S, Calc.Range("A2:C17"));
            return c;
        }
        var rows = Enumerable.Range(0, 20).Where(_ => random.Next(3) == 0).ToList();
        rows = rows.Count == 0 ? [4] : rows;
        foreach (var insert in new[] { true, false })
        {
            Calc one = Made(), all = Made();
            one.Book.History.Run("one", () =>
            {
                foreach (var r in Enumerable.Reverse(rows))
                {
                    if (insert)
                    {
                        one.Ed.InsertRows(one.S, r, 1);
                    }
                    else
                    {
                        one.Ed.DeleteRows(one.S, r, 1);
                    }
                }
            });
            Both(all.Book, () => all.Ed.EditRows(all.S, rows, insert));
            Assert.Equal(Calc.State(one.Book), Calc.State(all.Book));
        }
    }

    // ---- Repeated rows ----

    [Fact]
    public void RepeatedRowsAreFoundAndTakenOut()
    {
        var c = new Calc("hu-HU").Fill("A1", "Név|Város|Kor/Kis Anna|Pécs|30/Nagy Pál|Győr|41/KIS ANNA|pécs|30/Kis Anna|Pécs|31/||/Nagy Pál|Győr|41/||");
        c["A4"] = "Kis Anna  ";
        c["E1"] = "=SZUM(C2:C7)";
        c["A10"] = "vége";
        var list = List(c);
        // A row with nothing in it ends the list; with it selected as well, it repeats nothing.
        list = c.Ed.ListAt(c.S, Calc.Range("A1:C8"));
        var found = c.Ed.FindRepeats(list, []);
        Assert.Equal([3, 6], found.Extra);
        Assert.Equal([1, 3], found.Groups[0]);
        Assert.Equal([3, 4, 6], c.Ed.FindRepeats(list, [0]).Extra);
        Assert.DoesNotContain(c.Ed.FindRepeats(list with { Header = true }, [0, 1, 2]).Groups, g => g.Contains(5));
        Sheet? copy = null;
        Both(c.Book, () => copy = c.Ed.CopyWithoutRepeats(found, "Egyediek"));
        Assert.Equal(["Név", "Kis Anna", "Nagy Pál", "Kis Anna"], Enumerable.Range(0, 4).Select(r => copy!.ValueAt(r, 0).Text));
        Assert.Equal("41", c["C7"]);
        c.Book.History.Undo();
        Both(c.Book, () => Assert.Equal(2, c.Ed.RemoveRepeats(found)));
        Assert.Equal(["Név", "Kis Anna", "Nagy Pál", "Kis Anna", "", "", "", "vége"], Enumerable.Range(1, 8).Select(r => c["A" + r]));
        Assert.Equal(["=SZUM(C2:C5)", "102"], new[] { c.Formula("E1"), c["E1"] });
        Assert.Equal(0, c.Ed.RemoveRepeats(c.Ed.FindRepeats(List(c), [])));
    }

    [Fact]
    public void ATableGetsShorterWithoutItsRepeats()
    {
        var c = new Calc("hu-HU").Fill("A1", "Név|Pont/a|1/b|2/a|1/c|3/a|1").Fill("D1", "mellette/1/2/3/4/5");
        var table = c.Ed.MakeTable(c.S, Calc.Range("A1:B6"), true);
        c.Ed.SetTotalsRow(table, true);
        Assert.Equal("8", c["B7"]);
        var list = List(c, "B3");
        Assert.Equal("A1:B6", A1.Range(list.Area));
        Both(c.Book, () => c.Ed.RemoveRepeats(c.Ed.FindRepeats(list, [])));
        Assert.Equal("A1:B5", A1.Range(c.Book.Tables[0].Area));
        Assert.Equal(["a", "b", "c", "Összesen", ""], Enumerable.Range(2, 5).Select(r => c["A" + r]));
        Assert.Equal("6", c["B5"]);
        // What stands beside the table has not moved.
        Assert.Equal("5", c["D6"]);
        Saved(c.Book);
    }

    [Fact]
    public void AFilteredListGrowsOnlyToTheTableBelow()
    {
        var c = new Calc();
        c.Fill("A1", "Név|Összeg/a|1/b|2");
        c.Fill("A6", "Kód|Ár/x|5/y|6");
        c.Ed.MakeTable(c.S, Calc.Range("A6:B8"), true);
        c.Ed.ToggleFilter(c.S, Calc.Range("A1"));
        Assert.Equal(Calc.Range("A1:B3"), c.S.FilterArea);
        c.Fill("A4", "c|3/a|4");
        c.Ed.SetFilter(c.S, c.S.FilterArea!.Value, null, 0, new FilterChoice { Values = ["a"] });
        Assert.Equal(Calc.Range("A1:B5"), c.S.FilterArea);
        Assert.Equal([2, 3], c.S.Cells.Rows().Where(r => r.Data.Props.Hidden).Select(r => r.Row));
        PreservationTests.AssertValid(XlsxWriter.Write(c.Book, XlsxKind.Workbook));
    }

    [Fact]
    public void RepeatsAreNotTakenOutOfSight()
    {
        var c = new Calc("hu-HU").Fill("A1", "Név|Hely/a|x/b|y/a|x/c|y");
        c.Ed.ToggleFilter(c.S, Calc.Range("A1"));
        c.Ed.SetFilter(c.S, c.S.FilterArea!.Value, null, 1, new FilterChoice { Values = ["y"] });
        Refused("refused.listFiltered", () => c.Ed.RemoveRepeats(c.Ed.FindRepeats(List(c), [])));
        c.Book.History.Undo();
        c.Book.History.Undo();
        // Something wider further down would be torn apart.
        c.Fill("E2", "z");
        c.Fill("A8", "1|2|3|4|5");
        Refused("refused.listBeside", () => c.Ed.RemoveRepeats(c.Ed.FindRepeats(List(c), [])));
        Assert.Equal("a", c["A4"]);
    }

    // ---- Texts taken apart ----

    [Fact]
    public void NamesAreTakenApart()
    {
        var c = new Calc("hu-HU").Fill("A1", "Név/Kis Anna/Nagy  Pál Béla/Madonna");
        c.Ed.SetStyle(c.S, [Calc.Range("A1")], new StyleChange { Bold = true });
        var (list, column) = c.Ed.SplitColumnFor(c.S, Calc.Range("A3"));
        Assert.Equal("A2:A4", A1.Range(column));
        var preview = c.Ed.PreviewSplit(list, column, new SplitPlan());
        Assert.True(preview is { Columns: 3, IsFree: true });
        Both(c.Book, () => c.Ed.SplitText(list, column, new SplitPlan(), false));
        Assert.Equal(["Név", "Név 2", "Név 3", "Kis", "Anna", "", "Nagy", "Pál", "Béla", "Madonna", "", ""], new[] { "A1", "B1", "C1", "A2", "B2", "C2", "A3", "B3", "C3", "A4", "B4", "C4" }.Select(a => c[a]));
        c.Book.History.Undo();
        c.Ed.SplitText(list, column, new SplitPlan { FirstOnly = true }, false);
        Assert.Equal(["Nagy", "Pál Béla", ""], new[] { c["A3"], c["B3"], c["C3"] });
    }

    [Fact]
    public void WhatStandsToTheRightIsNotOverwritten()
    {
        var c = new Calc("hu-HU").Fill("A1", "Cím|Ár/1011, Budapest, Fő u. 1|500/0600, Pécs|700");
        c["D1"] = "=SZUM(B2:B3)";
        var (list, column) = c.Ed.SplitColumnFor(c.S, Calc.Range("A:A"));
        Assert.Equal("A2:A3", A1.Range(column));
        var plan = new SplitPlan { Marks = "," };
        Assert.False(c.Ed.PreviewSplit(list, column, plan).IsFree);
        var before = Calc.State(c.Book);
        Refused("refused.splitRight", () => c.Ed.SplitText(list, column, plan, false));
        Assert.Equal(before, Calc.State(c.Book));
        Both(c.Book, () => c.Ed.SplitText(list, column, plan, true));
        Assert.Equal(["1011", "Budapest", "Fő u. 1", "500", "0600", "Pécs", "", "700"], new[] { "A2", "B2", "C2", "D2", "A3", "B3", "C3", "D3" }.Select(a => c[a]));
        // A number is a number, but the zero in front of a code stays.
        Assert.True(c.S.ValueAt(1, 0).IsNumber);
        Assert.True(c.S.ValueAt(2, 0).IsText);
        Assert.Equal("=SZUM(D2:D3)", c.Formula("F1"));
        Assert.Equal("Cím 2", c["B1"]);
        Refused("refused.splitNothing", () => c.Ed.SplitText(c.Ed.SplitColumnFor(c.S, Calc.Range("B2")).List, Calc.Range("B2:B3"), plan, true));
        c["B2"] = "=\"a, b\"";
        Refused("refused.splitFormula", () => c.Ed.SplitText(list, Calc.Range("B2:B3"), plan, true));
    }

    [Fact]
    public void AColumnOfATableIsTakenApart()
    {
        var c = new Calc("hu-HU").Fill("A1", "Név|Kor/Kis Anna|30/Nagy Pál|41");
        c.Ed.MakeTable(c.S, Calc.Range("A1"), true);
        var (list, column) = c.Ed.SplitColumnFor(c.S, Calc.Range("A2"));
        Both(c.Book, () => c.Ed.SplitText(list, column, new SplitPlan(), true));
        Assert.Equal(["Név", "Név 2", "Kor"], c.Book.Tables[0].Columns);
        Assert.Equal(["Pál", "41"], new[] { c["B3"], c["C3"] });
        c["D1"] = "";
        // At the right end the table gets wider by itself.
        c.Ed.SetStyle(c.S, [Calc.Range("C2:C3")], new StyleChange { Format = "@" });
        c["C2"] = "30-31";
        (list, column) = c.Ed.SplitColumnFor(c.S, Calc.Range("C2"));
        c.Ed.SplitText(list, column, new SplitPlan { Marks = "-" }, false);
        Assert.Equal(["Név", "Név 2", "Kor", "Kor 2"], c.Book.Tables[0].Columns);
        Saved(c.Book);
    }

    [Theory]
    [InlineData("a;b;;c", ";", "", false, "a|b||c")]
    [InlineData("a;b;;c", ";", "", true, "a|b|c")]
    [InlineData("a - b-c", "", " - ", true, "a|b-c")]
    [InlineData(" a  b ", " ", "", true, "a|b")]
    [InlineData("a,", ",", "", false, "a|")]
    [InlineData("a,", ",", "", true, "a")]
    [InlineData(";;", ";", "", true, "")]
    public void PartsOfATextAre(string text, string marks, string other, bool merge, string parts) =>
        Assert.Equal(parts, string.Join('|', new SplitPlan { Marks = marks, Other = other, Merge = merge }.Parts(text)));

    // ---- How much in each category ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EachCategoryHasItsSum(bool table)
    {
        var c = new Calc("hu-HU").Fill("A1", Costs);
        if (table)
        {
            c.Ed.MakeTable(c.S, Calc.Range("A1"), true);
        }
        var list = List(c);
        Assert.Equal(1, c.Ed.GroupColumnOf(list));
        Assert.Equal([3, 4], c.Ed.NumberColumnsOf(list));
        var plan = new SummaryPlan(1, GroupUnit.Value, 3, TotalKind.Sum);
        Assert.Equal([("Élelmiszer", 3836.0, 3), ("Rezsi", 30900, 2), ("Ruha", 4990, 1)], c.Ed.Summarize(list, plan).Select(r => (r.Name, r.Result, r.Rows)));
        Sheet? s = null;
        Both(c.Book, () => s = c.Ed.AddSummary(list, plan, "Összesítés"));
        Assert.Equal("Összesítés", s!.Name);
        string At(string a) => Calc.At(a) is var (r, k) ? Calc.Text(s!.ValueAt(r, k)) : "";
        Assert.Equal(["Kategória", "Összeg összesen", "Élelmiszer", "3836", "Rezsi", "30900", "Ruha", "4990", "Összesen", "39726"], new[] { "A1", "B1", "A2", "B2", "A3", "B3", "A4", "B4", "A5", "B5" }.Select(At));
        // The formulas are alive.
        c["D2"] = "1000";
        Assert.Equal(["3946", "39836"], new[] { At("B2"), At("B5") });
        Assert.StartsWith(table ? "=SZUMHATÖBB(Táblázat1[Összeg];Táblázat1[Kategória];" : "=SZUMHATÖBB(Munka1!$D$2:$D$7;Munka1!$B$2:$B$7;", c.Formula("B2", s));
        s = c.Ed.AddSummary(list, plan with { Kind = TotalKind.Average }, "Összesítés");
        Assert.Equal("Összesítés (2)", s.Name);
        Assert.Equal(["1315.33333333", "15450", "4990", "6639.33333333"], new[] { At("B2"), At("B3"), At("B4"), At("B5") });
        s = c.Ed.AddSummary(list, plan with { Kind = TotalKind.Count, Values = null }, "Összesítés");
        Assert.Equal(["3", "2", "1", "6"], new[] { At("B2"), At("B3"), At("B4"), At("B5") });
        s = c.Ed.AddSummary(list, new SummaryPlan(0, GroupUnit.Month, 3, TotalKind.Sum), "Havonta");
        Assert.Equal(["Hónap", "15096", "24740", "39836"], new[] { At("A1"), At("B2"), At("B3"), At("B4") });
        Assert.Equal("2026. február", c.Ed.Shown(s, 2, 0));
        s = c.Ed.AddSummary(list, new SummaryPlan(0, GroupUnit.Year, 3, TotalKind.Average), "Évente");
        Assert.Equal("2026", c.Ed.Shown(s, 1, 0));
        Assert.Equal("6639.33333333", At("B2"));
        Saved(c.Book);
    }

    /// <summary>Names that mean something else in a condition, spaces, blanks, texts that look like numbers: the parts still make up the whole.</summary>
    [Fact]
    public void StrangeCategoriesAreCountedOnce()
    {
        var c = new Calc("hu-HU").Fill("A1", "Mi|Mennyi");
        string[] names = ["a*", "ab", ">5", "'007", "'7", "7", "a?", "", "Kis", "'Kis ", "~x", "=", "igaz", "'igaz", "a  b", "a b", "2026.01.05", "x\"y"];
        for (var i = 0; i < names.Length; i++)
        {
            c["A" + (i + 2)] = names[i] == "=" ? "'=" : names[i];
            c["B" + (i + 2)] = (1 << i).ToString(CultureInfo.InvariantCulture);
        }
        var list = c.Ed.ListAt(c.S, Calc.Range("A1:B19"));
        var plan = new SummaryPlan(0, GroupUnit.Value, 1, TotalKind.Sum);
        foreach (var kind in new[] { TotalKind.Sum, TotalKind.Average, TotalKind.Count })
        {
            var rows = c.Ed.Summarize(list, plan with { Kind = kind });
            var s = c.Ed.AddSummary(list, plan with { Kind = kind }, "Ö");
            for (var i = 0; i < rows.Count; i++)
            {
                Assert.Equal((rows[i].Name, rows[i].Result), (rows[i].Name, s.ValueAt(i + 1, 1).Number));
            }
            Assert.Equal(kind switch { TotalKind.Sum => (1 << names.Length) - 1, TotalKind.Count => names.Length, _ => ((1 << names.Length) - 1) / (double)names.Length }, s.ValueAt(rows.Count + 1, 1).Number, 6);
        }
        Saved(c.Book);
    }

    [Fact]
    public void SubtotalsAreNoCategories()
    {
        var c = new Calc("hu-HU").Fill("A1", Costs);
        c.Ed.AddSubtotals(List(c), new SubtotalPlan(1, TotalKind.Sum, [3]));
        var list = List(c);
        Assert.Equal(["Élelmiszer", "Rezsi", "Ruha"], c.Ed.Summarize(list, new SummaryPlan(1, GroupUnit.Value, 3, TotalKind.Sum)).Select(r => r.Name));
        var s = c.Ed.AddSummary(list, new SummaryPlan(1, GroupUnit.Value, 3, TotalKind.Sum), "Ö");
        Assert.Equal(39726, s.ValueAt(4, 1).Number);
        s = c.Ed.AddSummary(list, new SummaryPlan(1, GroupUnit.Value, 3, TotalKind.Average), "Ö");
        Assert.Equal(6621, s.ValueAt(4, 1).Number);
    }

    [Fact]
    public void ASelectionIsWorkedOutAtOnce()
    {
        var c = new Calc("hu-HU").Fill("A1", "1|x/2,5|/4|7");
        var t = c.Ed.TotalsOf(c.S, [Calc.Range("A1:B3"), Calc.Range("A1:A2")]);
        Assert.Equal((5, 4, 14.5, 1.0, 7.0, 3.625), (t.Filled, t.Numbers, t.Sum, t.Min, t.Max, t.Average));
        Assert.Equal((0, 0, 0.0, 0.0), c.Ed.TotalsOf(c.S, [Calc.Range("D1:D9")]) is var e ? (e.Filled, e.Numbers, e.Sum, e.Average) : default);
    }

    /// <summary>What has been cut waits for its new place; whatever is done meanwhile, nothing is lost.</summary>
    [Fact]
    public void CuttingAndTheCommandsForLists()
    {
        var c = new Calc("hu-HU").Fill("A1", Costs);
        c.Ed.AddSubtotals(List(c), new SubtotalPlan(1, TotalKind.Sum, [3]));
        // The list goes elsewhere with its subtotals: they still add up the same rows.
        Both(c.Book, () => c.Ed.Paste(c.Ed.Cut(c.S, Calc.Range("A1:E11")), c.S, Calc.Range("H1")));
        Assert.Equal(["=RÉSZÖSSZEG(9;K2:K4)", "39726"], new[] { c.Formula("K5"), c["K11"] });
        var list = List(c, "H1");
        Assert.Equal(4, c.Ed.SubtotalRows(list).Count);
        Both(c.Book, () => c.Ed.RemoveSubtotals(list));
        Assert.Equal("H1:L7", A1.Range(List(c, "H1").Area));
        Assert.Equal("0000000000", Levels(c.S, 10));
        // A summary follows the list that is moved away.
        var s = c.Ed.AddSummary(List(c, "H1"), new SummaryPlan(1, GroupUnit.Value, 3, TotalKind.Sum), "Ö");
        c.Ed.Paste(c.Ed.Cut(c.S, Calc.Range("H1:L7")), c.S, Calc.Range("B20"));
        Assert.Equal(39726, s.ValueAt(4, 1).Number);
        c.Ed.Sort(c.S, Calc.Range("B20:F26"), [new SortKey(3, true)], true);
        Assert.Equal(39726, s.ValueAt(4, 1).Number);
    }
}
