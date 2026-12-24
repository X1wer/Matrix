// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Matrix.Common.Forms;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;
using Matrix.Sheets.Pivots;
using Xunit;
using SortKey = Matrix.Sheets.Editing.SortKey;

namespace Matrix.Tests;

/// <summary>What the review at the end of the work and the long trial have found: each of these went wrong once.</summary>
public class FinalReviewTests
{
    private const string Costs = "Dátum|Kategória|Tétel|Összeg/2026.01.05|Élelmiszer|Kenyér|890/2026.01.07|Rezsi|Villany|12500/2026.02.02|Rezsi|Gáz|18400/2026.02.11|Élelmiszer|Alma|1350/2026.02.12|Ruha|Kabát|21000/2026.02.13|Rezsi|Víz|3300";

    private static readonly CultureInfo Hu = CultureInfo.GetCultureInfo("hu-HU");

    private static Area R(string a1) => Calc.Range(a1);

    private static Calc List() => new Calc("hu-HU").Fill("A1", Costs);

    private static string Column(Sheet s, string area) => string.Join("|", Enumerable.Range(R(area).Row1, R(area).Rows).SelectMany(r => Enumerable.Range(R(area).Col1, R(area).Cols).Select(c => Calc.Text(s.ValueAt(r, c)))));

    /// <summary>Does it, takes it back and does it again: in between everything has to be as it was.</summary>
    private static void Both(Calc c, Action act)
    {
        var before = Calc.State(c.Book);
        act();
        var after = Calc.State(c.Book);
        c.Book.History.Undo();
        Assert.Equal(before, Calc.State(c.Book));
        c.Book.History.Redo();
        Assert.Equal(after, Calc.State(c.Book));
    }

    private static Workbook Saved(Workbook book)
    {
        var file = XlsxWriter.Write(book);
        PreservationTests.AssertValid(file);
        XlsxWriter.Verify(book, file);
        return XlsxReader.Read(file, book.Culture);
    }

    /// <summary>The same workbook with a part of its file rewritten as a text.</summary>
    private static Workbook With(Workbook book, string part, Func<string, string> change)
    {
        var package = OoxmlPackage.Read(XlsxWriter.Write(book));
        package.Set(part, Encoding.UTF8.GetBytes(change(Encoding.UTF8.GetString(package.Bytes(part)!))));
        return XlsxReader.Read(package.ToBytes(), book.Culture);
    }

    private static string Refused(Action act) => Assert.Throws<EditRefusedException>(act).Key;

    // ---- What a filter hides is left alone ----

    private static Calc Filtered(bool table = false)
    {
        var c = List();
        if (table)
        {
            var t = c.Ed.MakeTable(c.S, R("A1"), true);
            c.Ed.SetFilter(c.S, t.Area, t, 1, new FilterChoice { Values = ["Rezsi"] });
        }
        else
        {
            c.Ed.ToggleFilter(c.S, R("A1"));
            c.Ed.SetFilter(c.S, R("A1:D7"), null, 1, new FilterChoice { Values = ["Rezsi"] });
        }
        return c;
    }

    [Fact]
    public void ClearingLeavesHiddenRowsAlone()
    {
        var c = Filtered();
        c.Ed.SetLink(c.S, new CellPos(1, 3), LinkTarget.From("https://example.org/1")!);
        Both(c, () => c.Ed.Clear(c.S, [R("D2:D7")]));
        Assert.Equal("890|||1350|21000|", Column(c.S, "D2:D7"));
        Assert.Single(c.S.Links.All);
        // A cell that is not to be seen, and meant by itself, is cleared.
        c.Ed.Clear(c.S, [R("D5")]);
        Assert.Equal("890||||21000|", Column(c.S, "D2:D7"));
    }

    [Fact]
    public void TypingAndFillingLeaveHiddenRowsAlone()
    {
        var c = Filtered();
        Both(c, () => c.Ed.SetInputs(c.S, [R("D3:D7")], new CellPos(2, 3), "5"));
        Assert.Equal("890|5|5|1350|21000|5", Column(c.S, "D2:D7"));
        c["D3"] = "7";
        Both(c, () => c.Ed.Fill(c.S, R("D3"), R("D3:D7"), true));
        Assert.Equal("890|7|7|1350|21000|7", Column(c.S, "D2:D7"));
        // A series goes on with the next row that is to be seen.
        c["D3"] = "1";
        c["D4"] = "2";
        c.Ed.Fill(c.S, R("D3:D4"), R("D3:D7"));
        Assert.Equal("890|1|2|1350|21000|3", Column(c.S, "D2:D7"));
        // To the right as well.
        c.Ed.Fill(c.S, R("C2:C7"), R("C2:D7"), true);
        Assert.Equal("890|Villany|Gáz|1350|21000|Víz", Column(c.S, "D2:D7"));
    }

    [Fact]
    public void ColouringLeavesHiddenRowsAlone()
    {
        var c = Filtered();
        Both(c, () => c.Ed.SetStyle(c.S, [R("A2:D7")], new StyleChange { Fill = 0xFFFF00 }));
        Assert.Equal([3, 4, 7], Enumerable.Range(2, 6).Where(r => c.Book.Styles[c.S.StyleAt(r - 1, 0)].Fill is not null));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void DeletingRowsLeavesHiddenOnesAlone(bool table, bool beside)
    {
        var c = Filtered(table);
        if (beside)
        {
            c["F4"] = "mellette";
        }
        c["H1"] = "=SZUM(D2:D7)";
        Both(c, () =>
        {
            if (table)
            {
                c.Ed.DeleteTableRows(c.Book.Tables[0], 1, 6);
            }
            else
            {
                c.Ed.DeleteRows(c.S, 1, 6);
            }
        });
        c.Ed.ShowAll(c.S);
        Assert.Equal("Kenyér|Alma|Kabát|", Column(c.S, "C2:C5"));
        Assert.Equal("23240", c["H1"]);
        Assert.Equal(beside ? "mellette" : "", c["F4"]);
        Saved(c.Book);
    }

    [Fact]
    public void AMacroThatDeletesRowsKeepsItsPlacesWhenAFilterHidesSome()
    {
        var c = Filtered();
        Assert.Equal(["$C$4", "Kabát"], VbaTry.Do(c, "Dim r\nSet r = Range(\"C6\")\nRows(\"2:4\").Delete\nMsgBox r.Address\nMsgBox r.Value"));
        c.Ed.ShowAll(c.S);
        Assert.Equal("Kenyér|Alma|Kabát|Víz", Column(c.S, "C2:C5"));
    }

    [Fact]
    public void CellsAreNotTakenOutFromUnderAFilter()
    {
        foreach (var table in new[] { false, true })
        {
            var c = Filtered(table);
            var before = Calc.State(c.Book);
            Assert.Throws<EditRefusedException>(() => c.Ed.DeleteCells(c.S, R("A2:D7"), true));
            Assert.Equal(before, Calc.State(c.Book));
            Both(c, () => c.Ed.DeleteCells(c.S, R("2:4"), true));
            c.Ed.ShowAll(c.S);
            Assert.Equal("Kenyér|Alma|Kabát|Víz", Column(c.S, "C2:C5"));
        }
    }

    [Fact]
    public void CopyingOnlyHiddenRowsTakesThem()
    {
        var c = Filtered();
        c.Ed.Paste(c.Ed.Copy(c.S, R("C5:C6")), c.S, R("F1"));
        Assert.Equal("Alma|Kabát", Column(c.S, "F1:F2"));
        Assert.Equal("Alma\r\nKabát\r\n", c.Ed.CopyText(c.S, R("C5:C6")));
        Assert.Contains("Alma", c.Ed.CopyHtml(c.S, R("C5:C6")));
        Assert.Equal("Villany\r\nGáz\r\nVíz\r\n", c.Ed.CopyText(c.S, R("C2:C7")));
    }

    // ---- Undo ----

    /// <summary>A row that was moved, emptied and filled again is another object: putting the old one back lost what was in it.</summary>
    [Fact]
    public void SubtotalsMadeAnewAreTakenBackWhole()
    {
        var c = List();
        c.Ed.AddSubtotals(c.Ed.ListAt(c.S, R("A1")), new SubtotalPlan(1, TotalKind.Sum, [3]));
        Both(c, () => c.Ed.AddSubtotals(c.Ed.ListAt(c.S, R("A1")), new SubtotalPlan(2, TotalKind.Average, [3])));

        var d = List();
        Both(d, () => d.Book.History.Run("x", () =>
        {
            d.Ed.EditRows(d.S, [2, 4], false);
            d.Ed.Clear(d.S, [R("A4:D5")], true, true);
        }));
        Both(d, () => d.Book.History.Run("x", () =>
        {
            d.Ed.EditRows(d.S, [1, 3], true);
            d.Ed.Paste(d.Ed.Cut(d.S, R("A3:D6")), d.S, R("F20"));
        }));
    }

    [Fact]
    public void ARowAtTheVeryEndCanBePutIn()
    {
        var c = List();
        var last = A1.MaxRows - 1;
        Both(c, () => c.Ed.InsertRows(c.S, last, 1));
        c.Ed.Group(c.S, true, last - 3, last);
        c.Ed.InsertRows(c.S, last - 2, 3);
        Assert.Equal("890", c["D2"]);
    }

    // ---- Merged cells, circles ----

    [Fact]
    public void ResultsOverSeveralCellsNoticeMergedOnes()
    {
        var c = new Calc();
        c["B2"] = "=SEQUENCE(3,2)";
        c.Ed.Merge(c.S, R("C3:D3"), false);
        Assert.Equal("#SPILL!", c["B2"]);
        c.Ed.Unmerge(c.S, R("C3:D3"));
        Assert.Equal("4", c["C3"]);
        Both(c, () => c.Ed.Merge(c.S, R("B4:B5"), false));
    }

    [Fact]
    public void ACircleBecomesZeroWhenOnlyTheValueIsTaken()
    {
        var c = new Calc();
        c["A1"] = "=A1+1";
        c.Ed.Paste(c.Ed.Copy(c.S, R("A1")), c.S, R("B1"), PasteWhat.Values);
        Assert.Equal("0", c["B1"]);
        Assert.Equal(0.0, Saved(c.Book).Sheets[0].ValueAt(0, 1).Number);
    }

    // ---- Pivot tables ----

    private static readonly PivotBy Category = new(1), Item = new(2);

    private static PivotPlan Plan(params PivotBy[] filters) => new() { Rows = [new PivotBy(0, PivotUnit.Months)], Values = [new PivotAsk(3)], Columns = filters.Length > 1 ? [] : [Item], Filters = filters };

    /// <summary>What stands beside the filters of a pivot table, or in the empty row below them, belongs to the user.</summary>
    [Fact]
    public void RemarksBesideThePivotTableStay()
    {
        var c = List();
        c.Ed.AddPivot(c.Ed.PivotSourceOf(c.Ed.ListAt(c.S, R("A1"))), Plan(Category), "Kimutatás");
        var s = c.Book.FindSheet("Kimutatás")!;
        PivotTable P() => s.Pivots.All[0];
        int free = P().PageCells!.Value.Row2 + 1;
        c.Ed.SetInput(s, free, 0, "alatta");
        c.Ed.SetInput(s, free - 1, 3, "mellette");
        string Remarks() => Calc.Text(s.ValueAt(free, 0)) + "|" + Calc.Text(s.ValueAt(free - 1, 3));
        c["D2"] = "900";
        Both(c, () => c.Ed.RefreshPivot(P()));
        Assert.Equal("alatta|mellette", Remarks());
        // Fewer columns: the box around it gets smaller.
        Both(c, () => c.Ed.ChangePivot(P(), Plan(Category) with { Columns = [] }));
        Assert.Equal("alatta|mellette", Remarks());
        Both(c, () => c.Ed.ChangePivot(P(), Plan() with { Columns = [] }));
        Assert.Equal("alatta|mellette", Remarks());
        Both(c, () => c.Ed.ChangePivot(P(), Plan(Category) with { Columns = [] }));
        Assert.Equal("alatta|mellette", Remarks());
        // Where a second filter would have to stand, the remark is in the way, and that is said.
        try
        {
            c.Ed.ChangePivot(P(), Plan(Category, Item));
        }
        catch (EditRefusedException e)
        {
            Assert.Equal("pivot.noRoom", e.Key);
        }
        Assert.Equal("alatta|mellette", Remarks());
        Saved(c.Book);
        Both(c, () => c.Ed.DeletePivot(P()));
        Assert.Equal("alatta|mellette", Remarks());
        Assert.Equal(2, s.Cells.In(Area.Whole).Count(x => !x.Cell.IsBlank));
    }

    // ---- Texts and numbers ----

    [Fact]
    public void NumbersThatAreTooLargeForMoneyAreNumbersAllTheSame()
    {
        var c = new Calc();
        c["A1"] = "1E30%";
        Assert.Equal(1e28, c.S.ValueAt(0, 0).Number, 1e14);
        c.Ed.SetStyle(c.S, [R("A2")], new StyleChange { Format = "0%" });
        c["A2"] = "1" + new string('0', 29);
        Assert.Equal(1e27, c.S.ValueAt(1, 0).Number, 1e13);
        c["A3"] = "=\"1E30%\"+1";
        Assert.Equal(1e28, c.S.ValueAt(2, 0).Number, 1e14);
        c["A4"] = "7%";
        Assert.Equal(0.07, c.S.ValueAt(3, 0).Number);
        Assert.Equal(1e28, TextImport.ReadNumber("1000000000000000000000000000000%", '.')!.Value.Value, 1e14);
    }

    [Theory]
    [InlineData("2026.01.05;Kovács;1500", "2026. 01. 05.|Kovács|1500")]
    [InlineData("50%;12", "50%|12|")]
    [InlineData("1 500 Ft;3", "1 500 Ft|3|")]
    public void EachPartOfASplitTextHasItsOwnLook(string text, string expected)
    {
        var c = new Calc("hu-HU").Fill("A1", "Szöveg/a;b;c");
        c.Book.History.Run("x", () => c.Book.Put(c.S, 1, 0, new Cell(text)));
        c.Ed.SplitText(new ListPlace(c.S, R("A1:A3"), true), R("A2:A3"), new SplitPlan { Marks = ";" }, false);
        Assert.Equal(expected, string.Join("|", new[] { "A2", "B2", "C2" }.Select(a => c.Shown(a).Replace((char)160, ' '))));
    }

    [Fact]
    public void ANumberIsNotTakenApartByTheSpacesOfItsFormat()
    {
        var c = new Calc("hu-HU").Fill("A1", "Kis Éva/1500/Nagy Béla");
        c.Ed.SetStyle(c.S, [R("A2")], new StyleChange { Format = "#,##0 \"Ft\"" });
        c.Ed.SplitText(new ListPlace(c.S, R("A1:A3"), false), R("A1:A3"), new SplitPlan(), false);
        Assert.Equal("Kis|Éva|1500||Nagy|Béla", Column(c.S, "A1:B3"));
    }

    [Theory]
    [InlineData("hu-HU", "a,b\n\"1,234\",x\n999,y\nn/a,z\n12.5,v\n", "1234|999|n/a|12.5")]
    [InlineData("en-US", "a;b\n12,500;x\n3,25;y\nn/a;z\n1.000,5;v\n", "12.5|3.25|n/a|1000.5")]
    [InlineData("en-US", "a,b\n0.30000000000000004,x\n12.345678901234567,y\n1234567890123456,z\n", "0.3|12.3456789012|1234567890123456")]
    [InlineData("hu-HU", "a;b\n0,30000000000000004;x\n12,345678901234567;y\n", "0.3|12.3456789012")]
    public void ColumnsWithOneRemarkKeepTheirNumbers(string culture, string text, string expected)
    {
        var s = Csv.Read(Encoding.UTF8.GetBytes(text), CultureInfo.GetCultureInfo(culture), "M").Sheets[0];
        Assert.Equal(expected, Column(s, "A2:A" + (expected.Count(x => x == '|') + 2)));
    }

    /// <summary>What a text file holds is still in it after something else has been changed and saved, whatever the cells show.</summary>
    [Theory]
    [InlineData("hu-HU", "Idő;Ár;Más\r\n2026-01-05 13:45:27;12,3456 Ft;1,234567E-05\r\n2026-01-06 08:00:00;1 234,5678 Ft;0,5\r\n")]
    [InlineData("en-US", "Time,Price,Other\r\n2026-01-05 13:45:27.125,\"$1,234.5678\",12.34567%\r\n2026-01-06 08:00:05,$2.50,3%\r\n")]
    [InlineData("hu-HU", "Óra;Arány\r\n13:45:27;12,3456%\r\n08:00;7%\r\n")]
    public void TextFilesKeepAllTheirDigits(string culture, string text)
    {
        var info = CultureInfo.GetCultureInfo(culture);
        var book = Csv.Read(Encoding.UTF8.GetBytes(text), info, "M");
        var s = book.Sheets[0];
        Assert.Contains(s.Cells.In(Area.Whole), x => x.Cell.Constant.IsNumber && !book.Styles[x.Cell.Style].Format.StartsWith("General", StringComparison.Ordinal));
        var again = Csv.Read(Csv.Write(book, s, culture == "hu-HU" ? ';' : ','), info, "M").Sheets[0];
        foreach (var (r, c, cell) in s.Cells.In(Area.Whole))
        {
            var now = again.ValueAt(r, c);
            Assert.Equal(cell.Value.Kind, now.Kind);
            Assert.True(cell.Value.IsNumber ? Math.Abs(cell.Value.Number - now.Number) < Math.Max(1e-9, Math.Abs(cell.Value.Number) * 1e-13) : cell.Value.Text == now.Text, $"{A1.Cell(r, c)}: {cell.Value} {now}");
        }
    }

    [Fact]
    public void ATimeWithAnotherZoneStaysAText()
    {
        var s = Csv.Read(Encoding.UTF8.GetBytes("a;b\n2026-01-05T13:45:27+02:00;1\n2026-01-06T13:45:27+02:00;2\n"), Hu, "M").Sheets[0];
        Assert.Equal("2026-01-05T13:45:27+02:00", s.ValueAt(1, 0).Text);
    }

    // ---- Lists ----

    [Fact]
    public void GroupsOfTheUserOutliveSubtotals()
    {
        var c = List();
        c.Ed.Group(c.S, true, 1, 6);
        c.Ed.Group(c.S, true, 1, 2);
        var before = string.Join(",", Enumerable.Range(0, 9).Select(r => c.S.Cells.Props(r).Outline));
        var list = c.Ed.ListAt(c.S, R("A1"));
        c.Ed.AddSubtotals(list, new SubtotalPlan(1, TotalKind.Sum, [3]) { Sort = false });
        c.Ed.RemoveSubtotals(c.Ed.ListAt(c.S, R("A1")));
        Assert.Equal(before, string.Join(",", Enumerable.Range(0, 9).Select(r => c.S.Cells.Props(r).Outline)));
    }

    [Fact]
    public void ARequiredColumnWithAFormulaIsGuardedToo()
    {
        var c = new Calc("hu-HU").Fill("A1", "Név|Kis/Anna|a/=NAGYBETŰS(B3)|b/Béla|c");
        var t = c.Ed.MakeTable(c.S, R("A1:B4"), true);
        c.Ed.SetColumnRule(t, 0, true, false);
        Assert.Equal("refused.required", Refused(() => c.Ed.Clear(c.S, [R("A4")])));
        Assert.Equal("refused.required", Refused(() => c["A2"] = ""));
        c["A2"] = "Kati";
        // Rows may still be sorted, put in and taken out.
        c.Ed.InsertTableRows(c.Book.Tables[0], 2, 1);
        c.Ed.DeleteTableRows(c.Book.Tables[0], 1, 1);
        Assert.Equal("|B|Béla", Column(c.S, "A2:A4"));
    }

    // ---- The file ----

    [Fact]
    public void TextsThatAnArrayFormulaGivesSurviveManySaves()
    {
        var c = new Calc().Fill("A1", "alma/körte/szilva");
        c["D1"] = "=A1:A3&\" kg\"";
        var other = c.Ed.AddSheet(1, "Más");
        c.Ed.SetInput(other, 0, 0, "x");
        var book = c.Book;
        for (var i = 0; i < 3; i++)
        {
            book = Saved(book);
            new Editor(book).SetInput(book.Sheets[1], i, 1, "y" + i);
        }
        Assert.Equal("alma kg|körte kg|szilva kg", Column(Saved(book).Sheets[0], "D1:D3"));
    }

    [Fact]
    public void TheCheckAfterSavingLooksAtResultsNamesAndErrors()
    {
        var c = new Calc().Fill("A1", "alma/körte");
        c["D1"] = "=A1:A2&\" kg\"";
        c["E1"] = "#N/A";
        c.Ed.DefineName("gyümölcs", c.S, R("A1:A2"));
        var file = XlsxWriter.Write(c.Book);
        XlsxWriter.Verify(c.Book, file);
        foreach (var (part, from, to) in new[] { ("xl/sharedStrings.xml", "körte kg", "körte k"), ("xl/worksheets/sheet1.xml", "#N/A", "#REF!"), ("xl/workbook.xml", "$A$1:$A$2", "$A$1:$A$3") })
        {
            var package = OoxmlPackage.Read(file);
            var text = Encoding.UTF8.GetString(package.Bytes(part)!);
            Assert.Contains(from, text);
            package.Set(part, Encoding.UTF8.GetBytes(text.Replace(from, to)));
            Assert.Throws<Common.Files.SaveCheckException>(() => XlsxWriter.Verify(c.Book, package.ToBytes()));
        }
    }

    // ---- Formulas ----

    private static Workbook WithFormula(string formula, string? value = "7")
    {
        var c = new Calc().Fill("A1", "1|2/3|4/5|6").Fill("E1", "x");
        c["C2"] = "=A2+B2";
        return With(c.Book, "xl/worksheets/sheet1.xml", x => System.Text.RegularExpressions.Regex.Replace(x, "<f>A2\\+B2</f><v>7</v>", $"<f>{formula}</f><v>{value}</v>"));
    }

    [Fact]
    public void AFunctionOfAnAddInFollowsItsCells()
    {
        var book = WithFormula("[1]!Kamat(A2,$B$2)+Sheet1!Sajat(B2)*[1]!arany");
        var ed = new Editor(book);
        Assert.Equal("7", Calc.Text(book.Sheets[0].ValueAt(1, 2)));
        ed.InsertRows(book.Sheets[0], 0, 2);
        Assert.Equal("[1]!Kamat(A4,$B$4)+Sheet1!Sajat(B4)*[1]!arany", book.Sheets[0].Cells.Get(3, 2)!.Formula!.FileText(3, 2));
        Assert.Equal("7", Calc.Text(book.Sheets[0].ValueAt(3, 2)));
        ed.RenameSheet(book.Sheets[0], "Új lap");
        Assert.Equal("[1]!Kamat(A4,$B$4)+'Új lap'!Sajat(B4)*[1]!arany", book.Sheets[0].Cells.Get(3, 2)!.Formula!.FileText(3, 2));
    }

    [Fact]
    public void NothingMovesAwayFromUnderAFormulaThatCannotBeRead()
    {
        var formula = "A2" + string.Concat(Enumerable.Repeat("+B2", 1200));
        var book = WithFormula(formula);
        var s = book.Sheets[0];
        var ed = new Editor(book);
        Assert.Null(s.Cells.Get(1, 2)!.Formula!.Tree);
        Assert.Equal("refused.unreadable", Refused(() => ed.InsertRows(s, 0, 1)));
        Assert.Equal("refused.unreadable", Refused(() => ed.DeleteCols(s, 0, 1)));
        Assert.Equal("refused.unreadable", Refused(() => ed.Sort(s, R("A1:C3"), [new SortKey(0, true)], false)));
        Assert.Equal("refused.unreadable", Refused(() => ed.Paste(ed.Cut(s, R("A2")), s, R("H9"))));
        // Everything else goes on as usual, on other sheets as well.
        ed.SetInput(s, 0, 0, "5");
        var other = ed.AddSheet(1, "Más");
        ed.InsertRows(other, 0, 1);
        ed.RenameSheet(s, "Első");
        Assert.Equal(formula, Saved(book).Sheets[0].Cells.Get(1, 2)!.Formula!.FileText(1, 2));
    }

    /// <summary>What files of Excel may well hold. A formula that cannot be read keeps the rows of its sheet from being moved, so these have to be read.</summary>
    [Fact]
    public void WhatExcelWritesCanBeRead()
    {
        string[] all =
        [
            "#REF!A1", "#REF!$A$1:$B$2", "SUM(#REF!A1:B2)", "Sheet1!#REF!", "'Sheet 1'!#REF!", "SUM(Sheet1!A1,#REF!)", "A1:INDEX(B:B,3)", "SUM((A1,B2))", "A1:B3 B1:C2", "-A1%", "SUM({1,2;3,4})", "{\"a\",TRUE,#N/A}",
            "1E+5", ".5", "_xlfn.ANCHORARRAY(A1)", "_xlfn.SINGLE(A1:A3)", "_xlfn.LAMBDA(_xlpm.x,_xlpm.x+1)(5)", "_xlfn.LET(_xlpm.a,1,_xlpm.a)", "SUM(Sheet1:Sheet3!A1)", "SUM('Jan 1:Mar 1'!A1)", "TRUE", "IF(A1,,2)", "IF(A1,)", "PI()",
            "Table1[[#Headers],[x]:[y]]", "Table1[[#All],[x]]", "Table1[[#This Row],[x]]", "Table1[]", "Table1[#Data]", "SUM(Table1[x])", "Table1[[#Headers],[#Data],[x]]", "[1]Sheet1!$A$1", "'[1]Sheet 1'!A1:B3", "'C:\\a\\[a.xlsx]S'!A1", "[1]!Tabla", "[1]!Tabla[x]",
            "[1]!Tabla[[#All],[x]]", "[1]Sheet1!nev", "[0]!Sajat(A1)", "Sheet1!Sajat(A1)", "COUNTIF(Sheet1!A:A,\">\"&A1)", "SUM(1:1)", "SUM($1:$3)", "SUM(A:A)", "+A1", "--A1", "A1=B1", "A1<>\"\"", "\"a\"\"b\"", "A1^-2", "2^3^2", "'O''Neil'!A1", "SUM(A1:A3 )", "SUM( A1 , B1 )",
            "A1 + B1", "_xll.SAJAT(A1)", "sajat.fv(A1)", "OFFSET(A1,1,1):B5", "IF(TRUE,A1,B1):C3", "Sheet1!A1:B2", "Sheet1!A1:Sheet1!B2", "Sheet1!$A:$A", "Sheet1!$1:$1", "A1:B2:C3", "SUM(A1:B2,,C3)", "INDEX((A1:B2,C1:D2),1,1,2)", "_xlfn._xlws.FILTER(A1:A3,B1:B3>1)", "\u00e1rak*2",
            "A1&CHAR(10)&B1", "SUMPRODUCT(--(A1:A3=\"x\"),B1:B3)", "TEXT(A1,\"yyyy-mm-dd\")", "IFERROR(1/0,\"\")", "1.5%", "A1%%", "(A1)", "((A1))", "#N/A", "#DIV/0!", "ISERROR(#NAME?)", "Table1[[x]:[y]]", "Table1['#x]", "Table1[a b]", "R1C1name+1",
        ];
        var unread = all.Where(f => !Parser.TryParse(f, FormulaSyntax.InFile, 9, 9, out _)).ToList();
        // And they are written as they were, but for spaces.
        static string Bare(string t) => t.Replace(" ", "");
        string Again(string f) => Parser.TryParse(f, FormulaSyntax.InFile, 9, 9, out var tree) ? Printer.Print(tree!, FormulaSyntax.InFile, 9, 9) : f;
        var different = all.Where(f => !string.Equals(Bare(Again(f)), System.Text.RegularExpressions.Regex.Replace(Bare(f), @"('?Sheet1'?!)?#REF!(\$?[A-Z]+\$?\d+(:\$?[A-Z]+\$?\d+)?)?", "#REF!").Replace("1[#Data]", "1[]"), StringComparison.OrdinalIgnoreCase)).Select(f => f + " -> " + Again(f)).ToList();
        Assert.True(unread.Count + different.Count == 0, "not read:\n" + string.Join("\n", unread) + "\nwritten in another way:\n" + string.Join("\n", different));
    }

    [Theory]
    [InlineData("_xlfn.FORECAST.ETS.CONFINT(A2,A1:A3,B1:B3)")]
    [InlineData("_xlfn.EGESZENUJ(A2)")]
    [InlineData("_xlfn._xlws.VALAMI(A2)")]
    [InlineData("_xlfn.STOCKHISTORY(A2)")]
    public void ANewerFunctionKeepsItsMark(string formula)
    {
        var book = WithFormula(formula);
        var ed = new Editor(book);
        ed.InsertRows(book.Sheets[0], 5, 1);
        ed.InsertRows(book.Sheets[0], 0, 1);
        Assert.Equal(formula.Replace("A2", "A3").Replace("A1:A3,B1:B3", "A2:A4,B2:B4").Replace("A2:A3,", "A2:A4,"), book.Sheets[0].Cells.Get(2, 2)!.Formula!.FileText(2, 2));
        // Looked at and left as it is, it is still the same.
        ed.SetInput(book.Sheets[0], 2, 2, ed.EditText(book.Sheets[0], 2, 2));
        Assert.StartsWith(formula[..12], book.Sheets[0].Cells.Get(2, 2)!.Formula!.FileText(2, 2));
    }

    [Fact]
    public void NoFormulaEndsTheProgram()
    {
        var thread = new Thread(() =>
        {
            Assert.False(Parser.TryParse(new string('@', 40_000) + "A1", FormulaSyntax.InFile, 0, 0, out _));
            Assert.True(Parser.TryParse("@@@A1", FormulaSyntax.InFile, 0, 0, out _));
            var c = new Calc();
            c["A1"] = "=INDIRECT(REPT(\"@\",30000)&\"B1\")";
            Assert.StartsWith("#", c["A1"]);
            var program = MacroLanguageTests.Read(c, "A1 = " + string.Concat(Enumerable.Repeat("{a}!", 40_000)) + "B1");
            Assert.False(program.CanRun);
        }, 1 << 20);
        Exception? wrong = null;
        thread.Start();
        thread.Join();
        Assert.Null(wrong);
    }

    [Fact]
    public void AnElementInAnElementInAnElementIsRefused()
    {
        var c = List();
        var deep = string.Concat(Enumerable.Repeat("<x>", 5000)) + string.Concat(Enumerable.Repeat("</x>", 5000));
        Assert.ThrowsAny<Exception>(() => With(c.Book, "xl/styles.xml", x => x.Replace("</styleSheet>", $"<extLst><ext>{deep}</ext></extLst></styleSheet>")));
        Assert.ThrowsAny<Exception>(() => With(c.Book, "xl/worksheets/sheet1.xml", x => x.Replace("</worksheet>", $"<extLst><ext>{deep}</ext></extLst></worksheet>")));
    }

    [Fact]
    public void AnArrayOverTheWholeSheetIsOnlyKept()
    {
        var c = List();
        var book = With(c.Book, "xl/worksheets/sheet1.xml", x => x.Replace("<v>890</v>", "<f t=\"array\" ref=\"A1:XFD1048576\">1</f><v>890</v>"));
        Assert.Equal("890", Calc.Text(book.Sheets[0].ValueAt(1, 3)));
        new Editor(book).SetInput(book.Sheets[0], 0, 6, "x");
        Assert.Contains("ref=\"A1:XFD1048576\"", Encoding.UTF8.GetString(OoxmlPackage.Read(XlsxWriter.Write(book)).Bytes("xl/worksheets/sheet1.xml")!));
    }

    [Theory]
    [InlineData("<v>890</v>", "<v a=\">\">890</v>")]
    [InlineData("<v>890</v>", "<v a=\"1\" a=\"2\">890</v>")]
    [InlineData("<sheetData>", "<?x <sheetData><row r=\"9\"><c r=\"A9\"><v>5</v></c></row></sheetData> ?><sheetData>")]
    public void UnusualTextsAreReadThoroughly(string from, string to)
    {
        var c = List();
        string Read(Func<Workbook> open)
        {
            try
            {
                return Calc.State(open());
            }
            catch (Exception e)
            {
                return e.GetType().Name;
            }
        }
        var quick = Read(() => With(c.Book, "xl/worksheets/sheet1.xml", x => x.Replace(from, to)));
        // A comment in front makes the quick reader leave the sheet to the thorough one.
        var thorough = Read(() => With(c.Book, "xl/worksheets/sheet1.xml", x => x.Replace(from, to).Replace("<sheetData>", "<!-- --><sheetData>")));
        Assert.Equal(thorough, quick);
    }
}
