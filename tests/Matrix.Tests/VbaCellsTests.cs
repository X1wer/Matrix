// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Matrix.Sheets.Vba;
using Matrix.Sheets.Vba.Run;
using Xunit;
using Module = Matrix.Tests.VbaSample.Module;

namespace Matrix.Tests;

/// <summary>What the macros of Excel do with cells and sheets: the same as there.</summary>
public class VbaCellsTests
{
    private static Calc Us(string? table = null) => table is null ? new Calc() : new Calc().Fill("A1", table);

    private static string Row(Calc c, params string[] cells) => string.Join("|", cells.Select(a => c[a]));

    /// <summary>What each expression comes to, one after the other.</summary>
    private static void Gives(Calc c, params (string Expression, string Expected)[] all) =>
        Assert.Equal(all.Select(a => a.Expression + " = " + a.Expected), VbaTry.Do(c, string.Join("\n", all.Select(a => "MsgBox " + a.Expression))).Zip(all, (said, a) => a.Expression + " = " + said));

    /// <summary>Runs it, and then takes it back: afterwards everything has to be as it was.</summary>
    private static Calc Did(Calc c, string body, string selection = "A1")
    {
        var before = Calc.State(c.Book);
        VbaTry.Do(c, body, selection);
        var after = Calc.State(c.Book);
        c.Book.History.Undo();
        Assert.Equal(before, Calc.State(c.Book));
        c.Book.History.Redo();
        Assert.Equal(after, Calc.State(c.Book));
        return c;
    }

    // ---- Which cells ----

    [Fact]
    public void CellsAreFound()
    {
        var c = Us("1|2|3/4|5|6//7||9");
        c.Ed.DefineName("adat", c.S, Calc.Range("B2:C3"));
        Gives(c,
            ("Range(\"A1:B2\").Address", "$A$1:$B$2"), ("Range(\"A1\", \"C3\").Address(False, False)", "A1:C3"), ("Range(Cells(1, 2), Cells(3, 4)).Address", "$B$1:$D$3"), ("Range(\"A1,C3:D4\").Address", "$A$1,$C$3:$D$4"),
            ("Cells(2, \"C\").Value", "6"), ("Cells(5).Address", "$E$1"), ("[B2].Value", "5"), ("Range(\"adat\").Address", "$B$2:$C$3"), ("[adat].Count", "4"),
            ("Range(\"B2\").Offset(1, 1).Address", "$C$3"), ("Range(\"B2:C3\").Offset(1).Address", "$B$3:$C$4"), ("Range(\"B2\").Resize(2, 3).Address", "$B$2:$D$3"), ("Range(\"B2:C4\").Cells(2, 1).Address", "$B$3"), ("Range(\"B2:C4\")(3).Address", "$B$3"),
            ("Range(\"B2:C4\").Range(\"A2\").Address", "$B$3"), ("Range(\"B2:C4\").Rows(2).Address", "$B$3:$C$3"), ("Range(\"B2:C4\").Columns(2).Address", "$C$2:$C$4"), ("Range(\"B2:C4\").Rows.Count & Range(\"B2:C4\").Columns.Count & Range(\"B2:C4\").Count", "326"),
            ("Rows(3).Address", "$3:$3"), ("Rows(\"2:4\").Address", "$2:$4"), ("Columns(2).Address", "$B:$B"), ("Columns(\"B:D\").Address", "$B:$D"), ("Range(\"B2\").EntireRow.Address", "$2:$2"), ("Range(\"B2:C2\").EntireColumn.Address", "$B:$C"),
            ("Rows.Count", "1048576"), ("Columns.Count", "16384"), ("Range(\"D5\").Row & \",\" & Range(\"D5\").Column", "5,4"),
            ("Range(\"A1\").End(xlDown).Address", "$A$2"), ("Range(\"A2\").End(xlDown).Address", "$A$4"), ("Range(\"A4\").End(xlDown).Row", "1048576"), ("Cells(Rows.Count, 1).End(xlUp).Row", "4"), ("Cells(Rows.Count, 2).End(xlUp).Row", "2"), ("Cells(1, Columns.Count).End(xlToLeft).Column", "3"),
            ("Range(\"A4\").End(xlToRight).Address", "$C$4"), ("Cells(Rows.Count, 9).End(xlUp).Row", "1"), ("Range(\"C4\").End(xlUp).Address", "$C$2"),
            ("Range(\"A1\").CurrentRegion.Address", "$A$1:$C$2"), ("ActiveSheet.UsedRange.Address", "$A$1:$C$4"), ("ActiveSheet.UsedRange.Rows.Count", "4"),
            ("Union(Range(\"A1\"), Range(\"C1\")).Address", "$A$1,$C$1"), ("Union(Range(\"A1\"), Range(\"A2\")).Address", "$A$1:$A$2"), ("Intersect(Range(\"A1:B3\"), Range(\"B2:D9\")).Address", "$B$2:$B$3"), ("Intersect(Range(\"A1\"), Range(\"B2\")) Is Nothing", "True"),
            ("Range(\"A1,C3:D4\").Areas.Count", "2"), ("Range(\"A1,C3:D4\").Areas(2).Address", "$C$3:$D$4"), ("Range(\"A1:C4\").SpecialCells(xlCellTypeBlanks).Address", "$A$3:$C$3,$B$4"), ("Cells.SpecialCells(xlCellTypeLastCell).Address", "$C$4"),
            ("WorksheetFunction.Sum(Range(\"A1:C2\"))", "21"), ("Application.WorksheetFunction.Max(Range(\"A:A\"), 5)", "7"), ("WorksheetFunction.CountIf(Range(\"A1:C4\"), \">4\")", "4"), ("Application.Sum(1, 2, Array(3, 4))", "10"), ("IsError(Application.Match(99, Range(\"A1:A4\"), 0))", "True"), ("Application.Match(4, Range(\"A1:A4\"), 0)", "2"),
            ("WorksheetFunction.VLookup(4, Range(\"A1:C4\"), 3, False)", "6"), ("WorksheetFunction.Transpose(Range(\"A1:A2\"))(2)", "4"), ("WorksheetFunction.RoundUp(1.21, 1)", "1.3"));
        Assert.False(c.Book.History.CanUndo && Calc.State(c.Book).Length == 0);
    }

    [Fact]
    public void ValuesHaveTheirKinds()
    {
        var c = Us("1|szöveg|TRUE|2026-12-23|=NA()||=A1*2|5%");
        Gives(c, ("TypeName(Range(\"A1\").Value)", "Double"), ("TypeName(Range(\"B1\").Value)", "String"), ("TypeName(Range(\"C1\").Value)", "Boolean"), ("TypeName(Range(\"D1\").Value)", "Date"), ("TypeName(Range(\"D1\").Value2)", "Double"), ("TypeName(Range(\"E1\").Value)", "Error"), ("TypeName(Range(\"F1\").Value)", "Empty"),
            ("Range(\"G1\").Value", "2"), ("Range(\"G1\").Formula", "=A1*2"), ("Range(\"A1\").Formula", "1"), ("Range(\"G1\").HasFormula", "True"), ("Range(\"A1\").HasFormula", "False"), ("Range(\"H1\").Text", "5%"), ("Range(\"H1\").Value", "0.05"), ("Range(\"D1\").Value = DateSerial(2026, 12, 23)", "True"),
            ("Range(\"F1\").Value = \"\"", "True"), ("Range(\"F1\").Value = 0", "True"), ("IsEmpty(Range(\"F1\"))", "True"), ("Range(\"A1\") + Range(\"G1\")", "3"), ("Range(\"A1\") & Range(\"B1\")", "1szöveg"), ("CVErr(xlErrNA) = Range(\"E1\").Value", "True"), ("UBound(Range(\"A1:C2\").Value, 2)", "3"));
        Assert.Equal("=SUM(A1:A2)", VbaTry.Do(new Calc("hu-HU").Fill("C1", "=SZUM(A1:A2)"), "MsgBox Range(\"C1\").Formula")[0]);
    }

    // ---- Writing ----

    [Fact]
    public void ValuesAreWritten()
    {
        var c = Did(Us(), """
            Range("A1").Value = 5
            Range("A2") = "szöveg"
            Cells(3, 1) = True
            Range("A4").Value = "12.5"
            Range("A5").Value = "=A1*2"
            Range("A6").Formula = "=SUM(A1,A4)"
            Range("A7").Value = #12/23/2026#
            Range("A8").Value = "'007"
            Range("A9").NumberFormat = "@"
            Range("A9").Value = "007"
            Range("B1:C2").Value = 7
            Range("D1:F1").Value = Array(1, 2, 3)
            Range("D2:F2").Formula = "=D1+1"
            Range("G1:G3").Value = Range("A1:A3").Value
            Range("H1:H3").Value = WorksheetFunction.Transpose(Array("x", "y", "z"))
            Range("I1:I3").FormulaR1C1 = "=RC[-1]&R1C1&R[1]C1"
            Range("A10").Value = 1.5
            Range("A10").Value = Empty
            [J1] = 8
            With Range("J2")
                .Value = 9
                .Offset(1).Value = .Value + 1
            End With
            """);
        Assert.Equal("5|szöveg|TRUE|12.5|10|17.5|46379|007|007|", Row(c, "A1", "A2", "A3", "A4", "A5", "A6", "A7", "A8", "A9", "A10"));
        Assert.Equal("7|7|1|2|3|2|3|4", Row(c, "B1", "C2", "D1", "E1", "F1", "D2", "E2", "F2"));
        Assert.Equal("5|szöveg|TRUE|x|y|z|x5szöveg|y5TRUE|z512.5|8|9|10", Row(c, "G1", "G2", "G3", "H1", "H2", "H3", "I1", "I2", "I3", "J1", "J2", "J3"));
        Assert.Equal("12/23/2026", c.Shown("A7"));
        Assert.Equal("=H2&$A$1&$A3", c.Formula("I2"));
        // Formulas are written in English, whatever language the workbook has.
        var hu = new Calc("hu-HU").Fill("A1", "1/2");
        VbaTry.Do(hu, "Range(\"B1\").Formula = \"=SUM(A1:A2)+1.5\"\nRange(\"B2\").FormulaLocal = \"=SZUM(A1:A2)+1,5\"\nRange(\"B3\") = \"1.5\"\nRange(\"B4\") = \"'\" & Range(\"B2\").Formula & Range(\"B2\").FormulaLocal");
        Assert.Equal("4.5|4.5|1.5", Row(hu, "B1", "B2", "B3"));
        Assert.Equal("=SZUM(A1:A2)+1,5", hu.Formula("B1"));
    }

    [Fact]
    public void WhatIsNotPossibleIsAnError()
    {
        var c = Us("1");
        Assert.Equal(1004, VbaTry.Fails(c, "Range(\"A1\").Formula = \"=SUM(\"").Args[0]);
        Assert.Equal(1004, VbaTry.Fails(c, "Range(\"A1\").NumberFormat = \"[\"").Args[0]);
        Assert.Equal(1004, VbaTry.Fails(c, "Range(\"A1\").Font.Size = 0").Args[0]);
        Assert.Equal(1004, VbaTry.Fails(c, "ActiveSheet.Name = \"a/b\"").Args[0]);
        Assert.Equal(1004, VbaTry.Fails(c, "Range(\"A1\").Resize(0).Select").Args[0]);
        Assert.Equal(1004, VbaTry.Fails(c, "ActiveSheet.Delete").Args[0]);
        Assert.Equal(1004, VbaTry.Fails(c, "ActiveSheet.Paste").Args[0]);
        // What was deleted is gone.
        Assert.Equal(424, VbaTry.Fails(c, "Dim r As Range\nSet r = Range(\"A5\")\nRows(5).Delete\nr.Value = 1").Args[0]);
        Assert.Equal(424, VbaTry.Fails(c, "Dim w As Worksheet\nSet w = Worksheets.Add\nw.Delete\nw.Range(\"A1\") = 1").Args[0]);
    }

    /// <summary>The checks of the cells are for those who type; macros pass them by, as in Excel.</summary>
    [Fact]
    public void ChecksDoNotStopMacros()
    {
        var c = Us("1");
        Assert.Contains("A1", VbaTry.Do(c, "Range(\"A1\").Value = 100\nMsgBox Range(\"A1\").Address(0, 0)")[0]);
        Assert.Equal("100", c["A1"]);
    }

    // ---- Looks ----

    [Fact]
    public void LooksAreChanged()
    {
        var c = Did(Us("1|2/3|4"), """
            With Range("A1:B1")
                .Font.Bold = True
                .Font.Color = vbRed
                .Font.Size = 14
                .Font.Name = "Arial"
                .Interior.Color = RGB(255, 255, 0)
                .HorizontalAlignment = xlCenter
                .NumberFormat = "0.00"
                .WrapText = True
            End With
            Range("A2").Interior.ColorIndex = 3
            Range("B2").Font.Underline = xlUnderlineStyleSingle
            Range("B2").Interior.Color = 255
            Range("B2").Interior.Pattern = xlNone
            Columns("A").ColumnWidth = 20
            Rows(1).RowHeight = 30
            Columns("D:E").Hidden = True
            Rows("5:6").Hidden = True
            Range("A8:B9").Merge
            """);
        var s = c.Book.Styles[c.S.StyleAt(0, 0)];
        Assert.Equal((true, 14.0, "Arial", 0xFF0000, 0xFFFF00, HAlign.Center, "0.00", true), (s.Bold, s.FontSize, s.FontName, s.Color!.Value.Value, s.Fill!.Value.Value, s.HAlign, s.Format, s.Wrap));
        Assert.Equal(0xFF0000, c.Book.Styles[c.S.StyleAt(1, 0)].Fill!.Value.Value);
        Assert.Null(c.Book.Styles[c.S.StyleAt(1, 1)].Fill);
        Assert.True(c.S.ColumnAt(3)!.Hidden && c.S.Cells.Props(4).Hidden && c.S.MergeAt(8, 1) == Calc.Range("A8:B9"));
        Gives(c, ("Range(\"A1\").Font.Color = vbRed", "True"), ("Range(\"A1\").Interior.Color", "65535"), ("Range(\"A2\").Interior.ColorIndex", "3"), ("Range(\"B2\").Interior.ColorIndex = xlNone", "True"), ("Range(\"A1\").Font.Bold", "True"), ("IsNull(Range(\"A1:A2\").Font.Bold)", "True"), ("Range(\"A1\").HorizontalAlignment = xlCenter", "True"),
            ("Columns(1).ColumnWidth", "20"), ("Rows(1).RowHeight", "30"), ("Columns(4).Hidden", "True"), ("Columns(1).Hidden", "False"), ("Range(\"A8\").MergeCells", "True"), ("Range(\"B9\").MergeArea.Address", "$A$8:$B$9"), ("Range(\"A1\").Text", "1.00"), ("Range(\"B2\").Font.Underline = xlUnderlineStyleSingle", "True"));
    }

    [Fact]
    public void BordersAreDrawn()
    {
        var c = Did(Us(), """
            Range("B2:D4").Borders.LineStyle = xlContinuous
            Range("B2:D4").Borders(xlEdgeBottom).Weight = xlThick
            Range("F2:G3").Borders(xlEdgeTop).LineStyle = xlDouble
            Range("F2:G3").Borders(xlInsideVertical).Color = vbBlue
            Range("I2:J3").BorderAround xlContinuous, xlMedium
            Range("B2:C2").Borders(xlEdgeTop).LineStyle = xlNone
            Range("B2").Borders(xlDiagonalDown).LineStyle = xlNone
            """);
        CellStyle At(string a) => c.Book.Styles[c.S.StyleAt(Calc.At(a).Row, Calc.At(a).Col)];
        Assert.Equal((LineStyle.Thin, LineStyle.Thin, LineStyle.Thin), (At("C3").Left.Style, At("C3").Top.Style, At("D4").Right.Style));
        Assert.Equal((LineStyle.Thick, LineStyle.Thin, LineStyle.None), (At("C4").Bottom.Style, At("C3").Bottom.Style, At("C2").Top.Style));
        Assert.Equal((LineStyle.Double, LineStyle.None, LineStyle.Thin, 0x0000FF), (At("G2").Top.Style, At("G3").Top.Style, At("F3").Right.Style, At("F3").Right.Color!.Value.Value));
        Assert.Equal((LineStyle.Medium, LineStyle.Medium, LineStyle.None), (At("I2").Left.Style, At("J3").Bottom.Style, At("J3").Top.Style));
        Gives(c, ("Range(\"B2:D4\").Borders(xlEdgeBottom).Weight = xlThick", "True"), ("Range(\"F2:G3\").Borders(xlEdgeTop).LineStyle = xlDouble", "True"), ("Range(\"L9\").Borders(xlEdgeLeft).LineStyle = xlNone", "True"));
    }

    // ---- Rows, columns, sheets ----

    [Fact]
    public void RowsComeAndGo()
    {
        var c = Did(Us("1/2/3/4/5/6"), "Dim r As Range\nSet r = Range(\"A5\")\nRows(2).Insert\nr.Interior.Color = vbRed\nRows(\"1:1\").Delete\nr.Value = 50\nRange(\"A3\").EntireRow.Delete");
        Assert.Equal("|2|4|50|6|", Row(c, "A1", "A2", "A3", "A4", "A5", "A6"));
        // The usual way of deleting some of the rows: from below.
        c = Did(Us("1/x/3/x/x/6"), "Dim i As Long\nFor i = Cells(Rows.Count, 1).End(xlUp).Row To 1 Step -1\nIf Cells(i, 1).Value = \"x\" Then Rows(i).Delete\nNext");
        Assert.Equal("1|3|6|", Row(c, "A1", "A2", "A3", "A4"));
        // All of them at once.
        c = Did(Us("1/x/3/x/x/6"), "Dim c As Range, d As Range\nFor Each c In Range(\"A1:A6\")\nIf c = \"x\" Then\nIf d Is Nothing Then Set d = c Else Set d = Union(d, c)\nEnd If\nNext\nd.EntireRow.Delete");
        Assert.Equal("1|3|6|", Row(c, "A1", "A2", "A3", "A4"));
        c = Did(Us("1|2|3/4|5|6"), "Range(\"A1\").Insert Shift:=xlDown\nRange(\"B1\").Insert xlToRight\nRange(\"C2\").Delete xlUp\nColumns(1).Insert");
        Assert.Equal("||2|3|1|5||4", Row(c, "B1", "C1", "D1", "E1", "B2", "C2", "D2", "B3"));
    }

    [Fact]
    public void SheetsComeAndGo()
    {
        var c = Did(Us("1"), """
            Dim w As Worksheet, s As Worksheet, t
            Worksheets.Add(After:=Worksheets(Worksheets.Count)).Name = "Új"
            Range("A1") = "itt"
            Set w = Worksheets("Sheet1")
            w.Copy Before:=Worksheets(1)
            ActiveSheet.Name = "Másolat"
            w.Range("B1") = ActiveSheet.Index & Worksheets.Count
            Sheets("Új").Move Before:=Sheets(1)
            Set s = Worksheets.Add
            s.Name = "Rejtett"
            s.Visible = xlSheetHidden
            For Each s In ThisWorkbook.Worksheets
                t = t & s.Name & ","
            Next
            w.Activate
            w.Range("B2") = t
            w.Tab.Color = vbGreen
            Worksheets("Másolat").Delete
            w.Range("B3") = Worksheets("Rejtett").Visible = xlSheetHidden
            w.Range("B4").Formula = "=Új!A1"
            """);
        Assert.Equal("Új|Rejtett|Sheet1".Split('|').Order(), c.Book.Sheets.Select(s => s.Name).Order());
        var w = c.Book.FindSheet("Sheet1")!;
        string At(int row) => w.ValueAt(row, 1).Text;
        Assert.Equal(("13", "itt"), (w.ValueAt(0, 1).Number.ToString("0"), At(3)));
        Assert.Equal(4, At(1).Split(',', StringSplitOptions.RemoveEmptyEntries).Length);
        Assert.True(w.ValueAt(2, 1).Bool);
    }

    [Fact]
    public void ThePlaceIsRemembered()
    {
        var c = Us("1|2/3|4");
        c.Ed.AddSheet(1, "Másik");
        var r = VbaTry.Run(c, VbaTry.Project("Sub A()\nWorksheets(\"Másik\").Select\nRange(\"B2:C5\").Select\nSelection.Value = 1\nActiveCell.Offset(1, 0).Activate\nActiveCell.Value = 9\nEnd Sub"));
        Assert.Equal("Másik", r.LastSheet.Name);
        Assert.Equal([Calc.Range("B2:C5")], r.LastSelection);
        Assert.Equal(9, r.LastSheet.ValueAt(2, 1).Number);
        Assert.Equal(1004, VbaTry.Fails(c, "Worksheets(\"Másik\").Range(\"A1\").Select").Args[0]);
        c = Did(Us("1|2/3|4"), "For Each c In Selection\nc.Value = c.Value * 10\nNext", "A1:B2");
        Assert.Equal("10|20|30|40", Row(c, "A1", "B1", "A2", "B2"));
    }

    // ---- Copying, lists ----

    [Fact]
    public void CellsAreCopied()
    {
        var c = Did(Us("1|=A1+1/3|=A2+1"), """
            Range("B1:B2").Copy Destination:=Range("D1")
            Range("B1:B2").Copy
            Range("E1").PasteSpecial Paste:=xlPasteValues
            Range("F1").PasteSpecial xlPasteFormulas
            Range("G1").PasteSpecial Transpose:=True
            Application.CutCopyMode = False
            Range("A1:A2").Copy
            Range("A5").Select
            ActiveSheet.Paste
            Range("A5").Cut Range("C9")
            Range("A1:A2").AutoFill Destination:=Range("A1:A4")
            Range("I1") = 7
            Range("I1:I3").FillDown
            """);
        Assert.Equal("=C1+1|2|=E1+1", $"{c.Formula("D1")}|{c.Formula("E1")}|{c.Formula("F1")}");
        Assert.Equal("|3|1|5|7|7|7|7", Row(c, "A5", "A6", "C9", "A3", "A4", "I1", "I2", "I3"));
        // Copied rows are put in between.
        c = Did(Us("1/2/3"), "Rows(1).Copy\nRows(3).Insert\nApplication.CutCopyMode = False");
        Assert.Equal("1|2|1|3", Row(c, "A1", "A2", "A3", "A4"));
        // Into several places at once: into each of them.
        c = Did(Us("1|2/3|4"), "Range(\"A1:B1\").Copy\nRange(\"D1,D5,D9:E10\").PasteSpecial xlPasteValues\nRange(\"A1\").Copy Range(\"G1,G3\")");
        Assert.Equal("1|2|1|2|1|2|1|2|1||1", Row(c, "D1", "E1", "D5", "E5", "D9", "E9", "D10", "E10", "G1", "G2", "G3"));
        // Nothing comes from the clipboard of Windows: without a copy made by the macro there is nothing to paste.
        Assert.Equal(1004, VbaTry.Fails(c, "Range(\"A1\").PasteSpecial xlPasteValues").Args[0]);
    }

    [Fact]
    public void ListsAreSortedAndFiltered()
    {
        const string List = "Név|Kor/Cili|30/Anna|25/Béla|41/Anna|19";
        var c = Did(Us(List), "Range(\"A1:B5\").Sort Key1:=Range(\"A1\"), Order1:=xlAscending, Key2:=Range(\"B1\"), Order2:=xlDescending, Header:=xlYes");
        Assert.Equal("Név|Anna|25|Anna|19|Béla|Cili", Row(c, "A1", "A2", "B2", "A3", "B3", "A4", "A5"));
        c = Did(Us(List), """
            ActiveWorkbook.Worksheets("Sheet1").Sort.SortFields.Clear
            ActiveWorkbook.Worksheets("Sheet1").Sort.SortFields.Add2 Key:=Range("B2:B5"), SortOn:=xlSortOnValues, Order:=xlDescending, DataOption:=xlSortNormal
            With ActiveWorkbook.Worksheets("Sheet1").Sort
                .SetRange Range("A1:B5")
                .Header = xlYes
                .MatchCase = False
                .Orientation = xlTopToBottom
                .SortMethod = xlPinYin
                .Apply
            End With
            """);
        Assert.Equal("Kor|41|30|25|19", Row(c, "B1", "B2", "B3", "B4", "B5"));
        string Seen(Calc x) => string.Join(",", Enumerable.Range(1, 4).Where(r => !x.S.Cells.Props(r).Hidden).Select(r => x.S.ValueAt(r, 1).Number));
        Assert.Equal("30,41", Seen(Did(Us(List), "Range(\"A1:B5\").AutoFilter Field:=2, Criteria1:=\">26\"")));
        Assert.Equal("30,25", Seen(Did(Us(List), "Range(\"A1\").CurrentRegion.AutoFilter 2, \">20\", xlAnd, \"<40\"")));
        Assert.Equal("25,19", Seen(Did(Us(List), "Range(\"A1:B5\").AutoFilter Field:=1, Criteria1:=\"Anna\"")));
        Assert.Equal("25,41,19", Seen(Did(Us(List), "Range(\"A1:B5\").AutoFilter 1, Array(\"Anna\", \"Béla\"), xlFilterValues")));
        Assert.Equal("41", Seen(Did(Us(List), "Range(\"A1:B5\").AutoFilter 1, \"B*\"")));
        c = Did(Us(List), "Range(\"A1:B5\").AutoFilter 1, \"Anna\"\nMsgBox ActiveSheet.FilterMode\nActiveSheet.ShowAllData\nActiveSheet.AutoFilterMode = False");
        Assert.Equal("30,25,41,19", Seen(c));
        c = Did(Us("a/b/A/c/b"), "Range(\"A1:A5\").RemoveDuplicates Columns:=1, Header:=xlNo");
        Assert.Equal("a|b|c|", Row(c, "A1", "A2", "A3", "A4"));
        foreach (var what in new[] { "Sort Range(\"A1\")", "RemoveDuplicates 1", "AutoFilter 1, \"Anna\"" })
        {
            Assert.Equal(1004, VbaTry.Fails(Us(List), "Range(\"A1:B2,A4:B5\")." + what).Args[0]);
        }
        // The visible rows go somewhere else.
        c = Did(Us(List), "Worksheets.Add After:=Worksheets(1)\nWith Worksheets(\"Sheet1\")\n.Range(\"A1:B5\").AutoFilter 1, \"Anna\"\nMsgBox .Range(\"A2:A5\").SpecialCells(xlCellTypeVisible).Count\nEnd With");
        Assert.Equal("25,19", Seen(c));
    }

    [Fact]
    public void ThingsAreFound()
    {
        var c = Us("alma|körte/Alma|=1+1/almafa|x*y");
        Gives(c, ("Cells.Find(\"alma\").Address", "$A$2"), ("Cells.Find(\"alma\", LookAt:=xlWhole, MatchCase:=True).Address", "$A$1"), ("Range(\"A1:B3\").Find(What:=\"alma\", After:=Range(\"A2\"), LookAt:=xlPart).Address", "$A$3"), ("Cells.Find(\"nincs\") Is Nothing", "True"), ("Cells.Find(\"x~*y\").Address", "$B$3"), ("Cells.Find(\"2\", LookIn:=xlValues).Address", "$B$2"), ("Cells.Find(\"*\", SearchDirection:=xlPrevious, SearchOrder:=xlByRows).Row", "3"));
        // Without a word about it Excel looks at what was typed in, not at what is shown.
        var shown = Us("1500|=A1*2/2.5|x");
        shown.Ed.SetStyle(shown.S, [Calc.Range("A1:B2")], new StyleChange { Format = "#,##0.00" });
        Gives(shown, ("Cells.Find(\"1500\").Address", "$A$1"), ("Cells.Find(3000) Is Nothing", "True"), ("Cells.Find(\"A1*2\").Address", "$B$1"), ("Cells.Find(2.5).Address", "$A$2"), ("Cells.Find(\"1500\", LookIn:=xlValues) Is Nothing", "True"), ("Cells.Find(\"3,000\").Address", "$B$1"));
        Assert.Equal(["$A$2,$A$3,$A$1,"], VbaTry.Do(c, """
            Dim f As Range, first As String, t
            Set f = Range("A1:B3").Find("alma", LookIn:=xlValues, LookAt:=xlPart)
            If Not f Is Nothing Then
                first = f.Address
                Do
                    t = t & f.Address & ","
                    Set f = Range("A1:B3").FindNext(f)
                Loop While Not f Is Nothing And f.Address <> first
            End If
            MsgBox t
            """));
        Did(c, "Cells.Replace What:=\"alma\", Replacement:=\"szilva\", LookAt:=xlPart, MatchCase:=False\nRange(\"B2\").Replace \"1\", \"2\"");
        Assert.Equal("szilva|szilva|szilvafa|4", Row(c, "A1", "A2", "A3", "B2"));
    }

    [Fact]
    public void NamesNotesAndTheWindow()
    {
        var c = Did(Us("1|2"), """
            ActiveWorkbook.Names.Add Name:="összeg", RefersTo:="=Sheet1!$A$1:$B$1"
            Range("C1").Name = "cél"
            Range("cél").Formula = "=SUM(összeg)"
            Range("A1").AddComment "Megjegyzés"
            Range("A1").Comment.Text "Másik"
            Range("B2").Select
            ActiveWindow.FreezePanes = True
            ActiveWindow.DisplayGridlines = False
            Application.ScreenUpdating = False
            Application.StatusBar = "Dolgozom"
            """);
        Assert.Equal("3", c["C1"]);
        Assert.Equal((1, 1, false, "Másik"), (c.S.FrozenRows, c.S.FrozenCols, c.S.ShowGridLines, c.S.Notes.At(0, 0)!.AllText));
        Gives(c, ("Names.Count", "2"), ("Range(\"cél\").Address", "$C$1"), ("Names(\"összeg\").RefersToRange.Count", "2"), ("Range(\"A1\").Comment.Text", "Másik"), ("Range(\"B1\").Comment Is Nothing", "True"), ("ActiveWindow.FreezePanes", "True"), ("Application.ScreenUpdating", "True"));
    }

    [Fact]
    public void NamesForAnythingAndLookingForANumber()
    {
        var c = Did(Us("100|=A1*3|=INT(A1)*7|szó"), """
            ActiveWorkbook.Names.Add Name:="Tax", RefersTo:=0.27
            ActiveWorkbook.Names.Add "Gross", "=Sheet1!$A$1*(1+Tax)"
            Range("E1").Formula = "=Gross"
            Names("Tax").Name = "Rate"
            Names("Rate").RefersTo = "=0.5"
            """);
        Assert.Equal("150", c["E1"]);
        Assert.Equal(["Gross=Sheet1!$A$1*(1+Rate)", "Rate=0.5"], c.Book.Names.Select(n => n.Name + "=" + n.Text).Order());
        Gives(c, ("Names(\"Rate\").RefersTo", "=0.5"), ("Names(\"Gross\").Value", "=Sheet1!$A$1*(1+Rate)"));
        // Found: exactly, where Excel is content with a thousandth.
        Did(c, "If Not Range(\"B1\").GoalSeek(Goal:=450, ChangingCell:=Range(\"A1\")) Then Range(\"A9\") = \"nem\"");
        Assert.Equal("150|450", Row(c, "A1", "B1") + (c.S.Cells.Get(8, 0) is null ? "" : "!"));
        // Not to be found: it says so, and the cell stays as it was.
        Gives(c, ("Range(\"C1\").GoalSeek(3, Range(\"A1\"))", "False"), ("Range(\"A1\").Value", "150"));
        foreach (var wrong in new[] { "Range(\"A1\").GoalSeek 3, Range(\"A2\")", "Range(\"B1\").GoalSeek 3, Range(\"C1\")", "Range(\"B1\").GoalSeek 3, Range(\"D1\")", "Range(\"B1:C1\").GoalSeek 3, Range(\"A1\")", "Range(\"B1\").GoalSeek 3, Range(\"A1:A2\")" })
        {
            Assert.Equal(1004, VbaTry.Fails(c, wrong).Args[0]);
        }
    }

    // ---- Whole macros ----

    [Fact]
    public void TheSampleRuns()
    {
        var c = new Calc("hu-HU").Fill("A1", "Dátum|Mi|Ft/2026-12-01|Kenyér|900/2026-12-02|Tej|1500/2026-12-03|Sajt|5200");
        c.Ed.RenameSheet(c.S, "Költségek");
        var project = VbaTry.Project(VbaSample.Budget);
        var said = new List<string>();
        VbaTry.Run(c, project, q =>
        {
            said.Add(q.Title + ": " + q.Text);
            return null;
        }, macro: "HaviÖsszesítő");
        Assert.Equal(["Havi összesítő: Kész, az árvíztűrő tükörfúrógép is megvan."], said);
        Assert.Equal("Összesen: 7 600 Ft", c["F1"].Replace((char)0xA0, ' '));
        VbaTry.Run(c, project, selection: "C2:C4", macro: "Színez");
        Assert.Null(c.Book.Styles[c.S.StyleAt(1, 2)].Fill);
        Assert.Equal(0xFFFF00, c.Book.Styles[c.S.StyleAt(3, 2)].Fill?.Value);
    }

    /// <summary>What the recorder of Excel writes down, with all that it says besides.</summary>
    [Fact]
    public void RecordedMacrosRun()
    {
        var c = Did(Us("Név|Ft/a|3/b|5"), """
            Range("A1:B1").Select
            Selection.Font.Bold = True
            With Selection.Interior
                .Pattern = xlSolid
                .PatternColorIndex = xlAutomatic
                .ThemeColor = xlThemeColorAccent1
                .TintAndShade = 0.799981688894314
                .PatternTintAndShade = 0
            End With
            With Selection.Font
                .Name = "Calibri"
                .Size = 12
                .Strikethrough = False
                .Superscript = False
                .Subscript = False
                .OutlineFont = False
                .Shadow = False
                .Underline = xlUnderlineStyleNone
                .ThemeColor = xlThemeColorLight1
                .TintAndShade = 0
                .ThemeFont = xlThemeFontMinor
            End With
            With Selection
                .HorizontalAlignment = xlCenter
                .VerticalAlignment = xlBottom
                .WrapText = False
                .Orientation = 0
                .AddIndent = False
                .IndentLevel = 0
                .ShrinkToFit = False
                .ReadingOrder = xlContext
                .MergeCells = False
            End With
            Selection.Borders(xlDiagonalDown).LineStyle = xlNone
            With Selection.Borders(xlEdgeBottom)
                .LineStyle = xlContinuous
                .ColorIndex = 0
                .TintAndShade = 0
                .Weight = xlThin
            End With
            Range("B4").Select
            ActiveCell.FormulaR1C1 = "=SUM(R[-2]C:R[-1]C)"
            Range("B2:B4").Select
            Selection.NumberFormat = "#,##0 $"
            Selection.Style = "Currency"
            """.Replace("\nSelection.Style = \"Currency\"", ""));
        Assert.Equal("8", c["B4"]);
        var s = c.Book.Styles[c.S.StyleAt(0, 1)];
        Assert.Equal((true, 12.0, HAlign.Center, LineStyle.Thin), (s.Bold, s.FontSize, s.HAlign, s.Bottom.Style));
        Assert.NotNull(s.Fill);
    }

    /// <summary>Hundreds of thousands of statements, thousands of cells: in seconds.</summary>
    [Fact]
    public void LongMacrosAreFastEnough()
    {
        var c = Us();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        VbaTry.Do(c, "Dim i As Long, s As Double\nFor i = 1 To 5000\nCells(i, 1).Value = i\nCells(i, 2).Formula = \"=A\" & i & \"*2\"\nNext\nFor i = 1 To 300000\ns = s + i Mod 7\nNext\nFor i = 1 To 5000\ns = s + Cells(i, 1).Value\nNext\nRange(\"D1\") = s\nRange(\"D2\") = Cells(5000, 2).Value");
        Assert.Equal("10000", c["D2"]);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), watch.Elapsed.ToString());
    }
}
