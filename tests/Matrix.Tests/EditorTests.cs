// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Editing;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;
using Xunit;

namespace Matrix.Tests;

public class EditorTests
{
    [Theory]
    [InlineData("12", "12")]
    [InlineData("1234,5", "1234,5")]
    [InlineData("50%", "50%")]
    [InlineData("12,5%", "12,5%")]
    [InlineData("alma", "alma")]
    [InlineData("'12", "'12")]
    [InlineData("'=1+1", "'=1+1")]
    [InlineData("=SZUM(A1:A3;2,5)", "=SZUM(A1:A3;2,5)")]
    [InlineData("=szum(a1:a3)", "=SZUM(A1:A3)")]
    [InlineData("igaz", "IGAZ")]
    [InlineData("14:30", "14:30:00")]
    [InlineData("#HIÁNYZIK", "#HIÁNYZIK")]
    public void WhatWasTypedCanBeEdited(string typed, string edited)
    {
        var c = new Calc("hu-HU");
        c["C5"] = typed;
        Assert.Equal(edited, c.Formula("C5"));
        // Entering the same again changes nothing.
        var before = c.Book.History.Position;
        c["C5"] = c.Formula("C5");
        Assert.Equal(before, c.Book.History.Position);
    }

    [Fact]
    public void DatesCanBeEdited()
    {
        var c = new Calc("hu-HU");
        c["A1"] = "2026.12.22";
        Assert.Equal("46378", c["A1"]);
        var text = c.Formula("A1");
        Assert.StartsWith("2026.", text);
        c["A2"] = text;
        Assert.Equal("46378", c["A2"]);
        c["A3"] = "2026.12.22 14:30";
        c["A4"] = c.Formula("A3");
        Assert.Equal(c["A3"], c["A4"]);
    }

    [Fact]
    public void FormatsFollowTheFormula()
    {
        var c = new Calc("hu-HU");
        c["A1"] = "1500 Ft";
        c["A2"] = "2500 Ft";
        c["A3"] = "=SZUM(A1:A2)";
        Assert.Contains("Ft", c.Shown("A3"));
        c["B1"] = "=MA()";
        Assert.StartsWith("2026", c.Shown("B1"));
        c["B2"] = "=MA()-DÁTUM(2026;12;1)";
        Assert.Equal("21", c.Shown("B2"));
    }

    [Fact]
    public void PercentCellsTakePlainNumbers()
    {
        var c = new Calc();
        c["A1"] = "5%";
        c["A1"] = "7";
        Assert.Equal("0.07", c["A1"]);
    }

    [Fact]
    public void ClearingKeepsTheLook()
    {
        var c = new Calc();
        c["A1"] = "x";
        var a = new[] { Calc.Range("A1:B2") };
        c.Ed.SetStyle(c.S, a, new StyleChange { Bold = true });
        c.Ed.Clear(c.S, a);
        Assert.Equal("", c["A1"]);
        Assert.True(c.Book.Styles[c.S.StyleAt(0, 0)].Bold);
        c.Ed.Clear(c.S, a, false, true);
        Assert.Equal(0, c.S.StyleAt(0, 0));
        c.Book.History.Undo();
        Assert.True(c.Book.Styles[c.S.StyleAt(1, 1)].Bold);
    }

    [Fact]
    public void WholeColumnsAndRowsHaveFormats()
    {
        var c = new Calc();
        c["B2"] = "x";
        c.Ed.SetStyle(c.S, [Calc.Range("B:B")], new StyleChange { Bold = true });
        c.Ed.SetStyle(c.S, [Calc.Range("3:3")], new StyleChange { Italic = true });
        CellStyle At(string a) => c.Book.Styles[c.S.StyleAt(Calc.At(a).Row, Calc.At(a).Col)];
        Assert.True(At("B1").Bold && At("B2").Bold && At("B500").Bold && !At("A1").Bold);
        Assert.True(At("B3") is { Bold: true, Italic: true } && At("A3") is { Bold: false, Italic: true });
        c["B700"] = "y";
        Assert.True(At("B700").Bold);
        c.Book.History.Undo();
        c.Book.History.Undo();
        c.Book.History.Undo();
        Assert.False(At("B1").Bold || At("B2").Bold);
    }

    [Fact]
    public void BordersAroundAndBetween()
    {
        var c = new Calc();
        c.Ed.SetBorders(c.S, [Calc.Range("B2:C3")], BorderKind.Outline);
        CellStyle At(string a) => c.Book.Styles[c.S.StyleAt(Calc.At(a).Row, Calc.At(a).Col)];
        Assert.Equal(LineStyle.Thin, At("B2").Top.Style);
        Assert.Equal(LineStyle.Thin, At("B2").Left.Style);
        Assert.Equal(LineStyle.None, At("B2").Bottom.Style);
        Assert.Equal(LineStyle.Thin, At("C3").Right.Style);
        c.Ed.SetBorders(c.S, [Calc.Range("B2:C3")], BorderKind.None);
        Assert.Equal(LineStyle.None, At("B2").Top.Style);
    }

    [Fact]
    public void MergingKeepsTheFirstValue()
    {
        var c = new Calc();
        c["B2"] = "=A1+1";
        c.Ed.Merge(c.S, Calc.Range("A2:C3"), true);
        Assert.Single(c.S.Merges);
        Assert.Equal("=A1+1", c.Formula("A2"));
        c["C3"] = "5"; // Typed into the merged cell.
        Assert.Equal("5", c["A2"]);
        c.Ed.Unmerge(c.S, Calc.Range("A2"));
        Assert.Empty(c.S.Merges);
        Assert.Throws<EditRefusedException>(() =>
        {
            c.Ed.Merge(c.S, Calc.Range("A2:C3"), false);
            c.Ed.Merge(c.S, Calc.Range("C3:D4"), false);
        });
    }

    [Theory]
    [InlineData("1", "4", "1,1,1")]
    [InlineData("1/2", "6", "3,4,5,6")]
    [InlineData("10/8", "5", "6,4,2")]
    [InlineData("Week 1", "4", "Week 2,Week 3,Week 4")]
    [InlineData("January", "3", "February,March")]
    [InlineData("Mon", "3", "Tue,Wed")]
    [InlineData("a/b", "5", "a,b,a")]
    [InlineData("0.1/0.2", "4", "0.3,0.4")]
    [InlineData("A009", "3", "A010,A011")]
    [InlineData("2026-01-31/2026-02-28", "4", "46112,46142")]
    [InlineData("2026-12-22", "3", "46379,46380")]
    public void FillGoesOn(string given, string to, string expected)
    {
        var c = new Calc().Fill("A1", given);
        var n = given.Split('/').Length;
        c.Ed.Fill(c.S, new Area(0, 0, n - 1, 0), Calc.Range("A1:A" + to));
        Assert.Equal(expected, string.Join(",", Enumerable.Range(n + 1, int.Parse(to) - n).Select(i => c["A" + i])));
    }

    [Fact]
    public void FillUpAndSideways()
    {
        var c = new Calc();
        c["A5"] = "5";
        c["A6"] = "6";
        c.Ed.Fill(c.S, Calc.Range("A5:A6"), Calc.Range("A3:A6"));
        Assert.Equal(("3", "4"), (c["A3"], c["A4"]));
        c["B1"] = "=A5*$A$6";
        c.Ed.Fill(c.S, Calc.Range("B1"), Calc.Range("B1:C1"));
        Assert.Equal("=B5*$A$6", c.Formula("C1"));
        Assert.Equal("30", c["B1"]);
    }

    [Fact]
    public void CopyMovesReferencesCutKeepsThem()
    {
        var c = new Calc().Fill("A1", "1|=A1*2/2|=A2*2");
        c["D1"] = "=B1";
        c["E1"] = "=SUM(B1:B2)";
        c.Ed.Paste(c.Ed.Copy(c.S, Calc.Range("B1:B2")), c.S, Calc.Range("C5"));
        Assert.Equal("=B5*2", c.Formula("C5"));
        c.Ed.Paste(c.Ed.Cut(c.S, Calc.Range("B1:B2")), c.S, Calc.Range("C10"));
        Assert.Equal("=A1*2", c.Formula("C10"));
        Assert.Equal("=C10", c.Formula("D1"));
        Assert.Equal("=SUM(C10:C11)", c.Formula("E1"));
        Assert.Equal("", c.Formula("B1"));
        Assert.Equal("6", c["E1"]);
        c.Book.History.Undo();
        Assert.Equal(("=B1", "2"), (c.Formula("D1"), c["D1"]));
    }

    [Fact]
    public void PasteRepeatsAndTransposes()
    {
        var c = new Calc().Fill("A1", "1|2|=A1+B1");
        c.Ed.Paste(c.Ed.Copy(c.S, Calc.Range("A1:C1")), c.S, Calc.Range("A3:C5"));
        Assert.Equal("=A5+B5", c.Formula("C5"));
        c.Ed.Paste(c.Ed.Copy(c.S, Calc.Range("A1:C1")), c.S, Calc.Range("E1"), PasteWhat.All, true);
        Assert.Equal(("1", "2", "3"), (c["E1"], c["E2"], c["E3"]));
        Assert.Equal("=E1+E2", c.Formula("E3"));
        c.Ed.Paste(c.Ed.Copy(c.S, Calc.Range("A1:C1")), c.S, Calc.Range("G1"), PasteWhat.Values);
        Assert.Equal("3", c.Formula("I1"));
    }

    [Fact]
    public void TextFromElsewhereIsNeverAFormula()
    {
        var c = new Calc();
        c.Ed.PasteText(c.S, new CellPos(0, 0), "=1+1\t5\r\n\"two\nlines\"\t2026-12-22\r\n");
        Assert.Equal("=1+1", c["A1"]);
        Assert.Null(c.S.Cells.Get(0, 0)!.Formula);
        Assert.Equal("5", c["B1"]);
        Assert.Equal("two\nlines", c["A2"]);
        Assert.Equal("46378", c["B2"]);
        Assert.Equal("=1+1\t5\r\n\"two\nlines\"\t" + c.Shown("B2") + "\r\n", c.Ed.CopyText(c.S, Calc.Range("A1:B2")));
    }

    [Fact]
    public void InsertedRowsMoveEverything()
    {
        var c = new Calc().Fill("A1", "1/2/3");
        c["B1"] = "=SUM(A1:A3)";
        c["B5"] = "=A3*2";
        var other = c.Ed.AddSheet(1);
        c.Ed.SetInput(other, 0, 0, "=Sheet1!A3+1");
        c.Ed.DefineName("total", c.S, Calc.Range("A1:A3"));
        c.Ed.InsertRows(c.S, 1, 2);
        Assert.Equal("=SUM(A1:A5)", c.Formula("B1"));
        Assert.Equal("=A5*2", c.Formula("B7"));
        Assert.Equal("=Sheet1!A5+1", c.Formula("A1", other));
        Assert.Equal("Sheet1!$A$1:$A$5", c.Book.Names[0].Text);
        Assert.Equal("4", Calc.Text(other.ValueAt(0, 0)));
        c.Ed.DeleteRows(c.S, 4, 1);
        Assert.Equal("=#REF!*2", c.Formula("B6"));
        Assert.Equal("=SUM(A1:A4)", c.Formula("B1"));
        Assert.Equal("3", c["B1"]);
        c.Book.History.Undo();
        c.Book.History.Undo();
        Assert.Equal(("=SUM(A1:A3)", "6"), (c.Formula("B1"), c["B1"]));
        Assert.Equal("=A3*2", c.Formula("B5"));
        Assert.Equal("Sheet1!$A$1:$A$3", c.Book.Names[0].Text);
    }

    [Fact]
    public void InsertedColumnsKeepWidthsAndFormats()
    {
        var c = new Calc();
        c.Ed.SetWidth(c.S, 1, 1, 20);
        c.Ed.SetWidth(c.S, 3, 3, 30);
        c.Ed.InsertCols(c.S, 2, 1);
        Assert.Equal(20, c.S.ColumnAt(2)!.Width);
        Assert.Equal(30, c.S.ColumnAt(4)!.Width);
        c.Ed.DeleteCols(c.S, 1, 2);
        Assert.Null(c.S.ColumnAt(1));
        Assert.Equal(30, c.S.ColumnAt(2)!.Width);
    }

    [Fact]
    public void SheetsAreRenamedInFormulas()
    {
        var c = new Calc();
        var s = c.Ed.AddSheet(1, "Data");
        c.Ed.SetInput(s, 0, 0, "7");
        c["A1"] = "=Data!A1*2";
        c.Ed.RenameSheet(s, "My data");
        Assert.Equal("='My data'!A1*2", c.Formula("A1"));
        Assert.Equal("14", c["A1"]);
        c.Ed.DeleteSheet(s);
        Assert.Equal("#REF!", c["A1"]);
        c.Book.History.Undo();
        Assert.Equal("14", c["A1"]);
        Assert.Throws<EditRefusedException>(() => c.Ed.RenameSheet(s, "a/b"));
        Assert.Throws<EditRefusedException>(() => c.Ed.RenameSheet(s, "sheet1"));
        var (copy, incomplete) = c.Ed.DuplicateSheet(s);
        Assert.False(incomplete);
        Assert.Equal("My data (2)", copy.Name);
        Assert.Equal("7", Calc.Text(copy.ValueAt(0, 0)));
    }

    [Fact]
    public void SortKeepsRowsTogether()
    {
        var c = new Calc().Fill("A1", "Name|Qty|Twice/b|2|=B2*2/c|3|=B3*2/a|1|=B4*2/|5|=B5*2");
        c["E1"] = "=B3";
        Assert.Equal(Calc.Range("A1:C5"), c.Ed.Region(c.S, Calc.Range("B3")));
        Assert.True(c.Ed.LooksLikeHeader(c.S, Calc.Range("A1:C5")));
        c.Ed.Sort(c.S, Calc.Range("A1:C5"), [new SortKey(0, false)], true);
        Assert.Equal(("a", "b", "c", ""), (c["A2"], c["A3"], c["A4"], c["A5"]));
        Assert.Equal(("1", "2", "3", "5"), (c["B2"], c["B3"], c["B4"], c["B5"]));
        Assert.Equal(("2", "=B2*2"), (c["C2"], c.Formula("C2")));
        c.Ed.Sort(c.S, Calc.Range("A1:C5"), [new SortKey(1, true)], true);
        Assert.Equal(("5", "3", "2", "1"), (c["B2"], c["B3"], c["B4"], c["B5"]));
        c.Book.History.Undo();
        c.Book.History.Undo();
        Assert.Equal(("b", "c", "a"), (c["A2"], c["A3"], c["A4"]));
    }

    [Fact]
    public void FilterHidesRows()
    {
        var c = new Calc().Fill("A1", "Name|Qty/a|1/b|2/a|3/|4");
        c["D1"] = "=SUBTOTAL(9,B2:B5)";
        c["D2"] = "=SUBTOTAL(103,A2:A5)";
        c.Ed.ToggleFilter(c.S, Calc.Range("A1"));
        var f = Editor.FilterAt(c.S, 0, 0)!.Value;
        Assert.Equal(Calc.Range("A1:B5"), f.Area);
        var (values, blanks, _) = c.Ed.FilterValues(c.S, f.Area, f.Filter, 0);
        Assert.Equal(["a", "b"], values.Select(v => v.Text));
        Assert.True(blanks);
        bool Hidden(int row) => c.S.Cells.Props(row - 1).Hidden;
        c.Ed.SetFilter(c.S, f.Area, null, 0, new FilterChoice { Values = ["a"] });
        Assert.Equal((false, true, false, true), (Hidden(2), Hidden(3), Hidden(4), Hidden(5)));
        Assert.Equal(("4", "2"), (c["D1"], c["D2"]));
        // The second column offers only what the first one shows.
        f = Editor.FilterAt(c.S, 0, 1)!.Value;
        Assert.Equal(["1", "3"], c.Ed.FilterValues(c.S, f.Area, f.Filter, 1).Values.Select(v => v.Text));
        c.Ed.SetFilter(c.S, f.Area, null, 1, new FilterChoice { Rules = [new FilterRule("greaterThan", "1")] });
        Assert.Equal((true, true, false, true), (Hidden(2), Hidden(3), Hidden(4), Hidden(5)));
        c.Ed.SetFilter(c.S, f.Area, null, 0, null);
        Assert.Equal((true, false, false, false), (Hidden(2), Hidden(3), Hidden(4), Hidden(5)));
        c.Ed.ToggleFilter(c.S, Calc.Range("A1"));
        Assert.False(Hidden(2));
        Assert.Null(c.S.FilterArea);
        c.Book.History.Undo();
        Assert.True(Hidden(2));
    }

    [Fact]
    public void FindAndReplace()
    {
        var c = new Calc().Fill("A1", "Árvíz|arviz 2/x|=A2&\"x\"/12|120");
        var o = new FindOptions("arviz");
        Assert.Equal(2, c.Ed.FindAll(c.S, o).Count());
        Assert.Equal((0, 1), c.Ed.FindNext(c.S, new CellPos(0, 0), o) is { } n ? (n.Row, n.Col) : (-1, -1));
        Assert.Single(c.Ed.FindAll(c.S, o with { WholeCell = true }));
        Assert.Equal(2, c.Ed.FindAll(c.S, new FindOptions("12")).Count());
        Assert.Equal((2, 0), c.Ed.ReplaceAll(c.S, new FindOptions("12"), "34"));
        Assert.Equal(("34", "340"), (c["A3"], c["B3"]));
        Assert.True(c.S.Cells.Get(2, 0)!.Constant.IsNumber);
        Assert.Equal((2, 0), c.Ed.ReplaceAll(c.S, new FindOptions("x"), "y"));
        Assert.Equal("=A2&\"y\"", c.Formula("B2"));
        c.Book.History.Undo();
        Assert.Equal("x", c["A2"]);
    }

    [Fact]
    public void QuickSum()
    {
        var c = new Calc("hu-HU").Fill("A1", "Ár/1/2/3");
        Assert.Equal("=SZUM(A2:A4)", c.Ed.SumFormula(c.S, 4, 0));
        Assert.Equal("=SZUM(A2)", c.Ed.SumFormula(c.S, 1, 1)?.Replace("A2:A2", "A2"));
        Assert.Null(c.Ed.SumFormula(c.S, 10, 10));
    }

    [Fact]
    public void ProtectedSheetsAreGuarded()
    {
        var c = new Calc();
        c["A1"] = "1";
        c.Ed.SetStyle(c.S, [Calc.Range("B1")], new StyleChange { Locked = false });
        c.Book.History.Run("x", () => c.Book.SetXml(c.S, "sheetProtection", new System.Xml.Linq.XElement(Sheet.Ns + "sheetProtection", new System.Xml.Linq.XAttribute("sheet", 1))));
        Assert.Throws<EditRefusedException>(() => c["A1"] = "2");
        c["B1"] = "3";
        Assert.Equal("3", c["B1"]);
        Assert.Throws<EditRefusedException>(() => c.Ed.InsertRows(c.S, 0, 1));
    }

    /// <summary>A row in which there was something may not get in the way at the end of the sheet, nor stay behind.</summary>
    [Fact]
    public void EmptyRowsLeaveNothingBehind()
    {
        var c = new Calc().Fill("A1", "1/2/3");
        // Everything taken out, something typed, and both undone.
        c.Ed.DeleteRows(c.S, 0, A1.MaxRows);
        c["C7"] = "x";
        c.Book.History.Undo();
        c.Book.History.Undo();
        Assert.Equal(["1", "2", "3", ""], new[] { "A1", "A2", "A3", "C7" }.Select(a => c[a]));
        // The same in the last row, with rows put in, one by one, too.
        c["A1048576"] = "x";
        c.Book.History.Undo();
        c.Ed.InsertRows(c.S, 1, 2);
        Assert.Equal("2", c["A4"]);
        c.Book.History.Undo();
        c.Ed.EditRows(c.S, [1, 2], true);
        Assert.Equal(["2", "3"], new[] { "A3", "A5" }.Select(a => c[a]));
        c.Book.History.Undo();
        // A height at the end comes back when it is undone.
        c.Ed.SetHeight(c.S, A1.MaxRows - 1, A1.MaxRows - 1, 40);
        c.Ed.InsertRows(c.S, 1, 2);
        Assert.Null(c.S.Cells.Props(A1.MaxRows - 1).Height);
        c.Book.History.Undo();
        Assert.Equal(40, c.S.Cells.Props(A1.MaxRows - 1).Height);
        Assert.Equal(["1", "2", "3"], new[] { "A1", "A2", "A3" }.Select(a => c[a]));
        c.Book.History.Undo();
        Assert.Equal([0, 1, 2], c.S.Cells.Rows().Select(r => r.Row));
    }

    [Fact]
    public void FreezeAndSizes()
    {
        var c = new Calc();
        c.Ed.Freeze(c.S, 1, 2);
        Assert.Equal((1, 2), (c.S.FrozenRows, c.S.FrozenCols));
        c.Ed.Freeze(c.S, 0, 0);
        Assert.Equal((0, 0), (c.S.FrozenRows, c.S.FrozenCols));
        c.Ed.SetHeight(c.S, 3, 4, 40);
        Assert.Equal(40, c.S.Cells.Props(4).Height);
        c.Ed.HideCols(c.S, 2, 3, true);
        Assert.True(c.S.ColumnAt(3)!.Hidden);
        c.Ed.HideCols(c.S, 0, 10, false);
        Assert.False(c.S.ColumnAt(3)?.Hidden ?? false);
    }
}
