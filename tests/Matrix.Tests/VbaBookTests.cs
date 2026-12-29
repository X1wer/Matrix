// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Matrix.Sheets.Vba.Run;
using Xunit;

namespace Matrix.Tests;

/// <summary>
/// A macro and another open workbook. It gets that only by its name, and only when the user gives it; what it may only read it cannot change; and what it does there is one step there, too.
/// How two workbooks behave beside each other was measured in Excel ("events-other…" and the like in macros-by-excel.zip).
/// </summary>
public class VbaBookTests
{
    private static SelfStarter Two(string body, bool mayWrite = true, string name = "Munka.xlsm")
    {
        var s = new SelfStarter(VbaTry.Whole(body), name: name);
        s.C.Fill("A1", "saját|1");
        s.Beside["Másik.xlsx"] = (new Calc().Fill("A1", "idegen|2/=B1*2|3"), mayWrite);
        return s;
    }

    private static Calc Other(SelfStarter s) => s.Beside["Másik.xlsx"].Book;

    [Fact]
    public void ReadsAndWritesInBoth()
    {
        var s = Two("Dim w As Workbook\nSet w = Workbooks(\"Másik.xlsx\")\nRange(\"C1\") = w.Worksheets(1).Range(\"A1\")\nw.Worksheets(1).Range(\"B1\") = 10\nRange(\"C2\") = w.Worksheets(1).Range(\"A2\")\nw.Worksheets(1).Range(\"C1\") = ThisWorkbook.Worksheets(1).Range(\"A1\")\nRange(\"C3\") = w.Name & ThisWorkbook.Name & ActiveWorkbook.Name");
        var (here, there) = (Calc.State(s.C.Book), Calc.State(Other(s).Book));
        var runner = s.Run();
        Assert.Equal(("idegen", "20", "Másik.xlsxMunka.xlsmMunka.xlsm"), (s.C["C1"], s.C["C2"], s.C["C3"]));
        Assert.Equal(("10", "saját"), (Other(s)["B1"], Other(s)["C1"]));
        Assert.Same(Other(s).Ed, Assert.Single(runner.ChangedOthers));
        // One step in each, and each for itself.
        Assert.Equal("undo.macro", Other(s).Book.History.UndoName);
        Other(s).Book.History.Undo();
        Assert.Equal(there, Calc.State(Other(s).Book));
        Assert.Equal("idegen", s.C["C1"]);
        s.C.Book.History.Undo();
        Assert.Equal(here, Calc.State(s.C.Book));
        Other(s).Book.History.Redo();
        Assert.Equal("10", Other(s)["B1"]);
    }

    [Fact]
    public void AskedForOnceAndOnlyWhenItGetsThere()
    {
        var s = Two("If Range(\"A1\") = \"saját\" Then x = Workbooks(\"Másik.xlsx\").Name\ny = Workbooks(\"MÁSIK.XLSX\").Name\nWindows(\"Másik.xlsx\").Activate\nThisWorkbook.Activate\nIf 1 = 2 Then x = Workbooks(\"Harmadik.xlsx\").Name\nw = Workbooks(\"munka.xlsm\").Name");
        s.Run();
        Assert.Equal(["Másik.xlsx"], s.Wished);
        Assert.False(s.C.Book.History.CanUndo && s.C.Book.History.UndoName == "undo.macro");
    }

    /// <summary>What was only given for reading cannot be changed in any way, and nothing of an attempt stays.</summary>
    [Theory]
    [InlineData("w.Worksheets(1).Range(\"A1\") = 1")]
    [InlineData("w.Worksheets(1).Range(\"A1\").ClearContents")]
    [InlineData("w.Worksheets(1).Range(\"A1\").Font.Bold = True")]
    [InlineData("w.Worksheets(1).Name = \"x\"")]
    [InlineData("w.Worksheets.Add")]
    [InlineData("w.Worksheets(1).Rows(1).Delete")]
    [InlineData("w.Worksheets(1).Rows(1).Hidden = True")]
    [InlineData("w.Worksheets(1).Tab.Color = 255")]
    [InlineData("w.Worksheets(1).PageSetup.Orientation = 2")]
    [InlineData("w.Worksheets(1).Shapes.AddShape 1, 1, 1, 50, 50")]
    [InlineData("w.Worksheets(1).Protect")]
    [InlineData("w.Names.Add \"uj\", \"=A1\"")]
    [InlineData("w.Worksheets(1).Range(\"A1\").AddComment \"x\"")]
    [InlineData("w.Worksheets(1).Range(\"A1:B2\").Sort w.Worksheets(1).Range(\"B1\"), 2, Header:=2")]
    [InlineData("w.Worksheets(1).Range(\"A1:B2\").Replace \"i\", \"x\"")]
    [InlineData("Range(\"A1\").Copy w.Worksheets(1).Range(\"D1\")")]
    [InlineData("Range(\"A1\").Copy\nw.Worksheets(1).Paste w.Worksheets(1).Range(\"D1\")")]
    [InlineData("On Error Resume Next\nw.Worksheets(1).Range(\"A1\") = 1")]
    [InlineData("w.Activate\nRange(\"A1\") = 1")]
    [InlineData("w.Worksheets(1).ListObjects.Add 1, w.Worksheets(1).Range(\"A1:B2\")")]
    [InlineData("Set p = w.PivotCaches.Create(1, w.Worksheets(1).Range(\"A1:B2\")).CreatePivotTable(w.Worksheets(1).Range(\"F1\"))\np.AddDataField p.PivotFields(1)")]
    public void ReadingIsNotWriting(string body)
    {
        var s = Two("Dim w As Workbook\nRange(\"D1\") = 1\nSet w = Workbooks(\"Másik.xlsx\")\nx = w.Worksheets(1).Range(\"A1\")\n" + body, mayWrite: false);
        var (here, there, at) = (Calc.State(s.C.Book), Calc.State(Other(s).Book), Other(s).Book.History.Position);
        var program = VbaTry.Read(s.C, s.Project);
        if (!program.CanRun)
        {
            // Lists of cells cannot be made by a macro here at all.
            Assert.Contains("ListObjects", body, StringComparison.Ordinal);
            return;
        }
        var e = Assert.Throws<VbaStoppedException>(() => s.Run());
        Assert.True(e.Problem.Key is "macro.vba.onlyRead" or "macro.vba.unsupported", VbaTry.Said(e.Problem));
        Assert.Equal(here, Calc.State(s.C.Book));
        Assert.Equal((there, at), (Calc.State(Other(s).Book), Other(s).Book.History.Position));
        Assert.False(Other(s).Ed.IsOnlyRead || Other(s).Ed.IsFenced || Other(s).Book.History.IsRunning);
        Other(s)["A1"] = "a felhasználó";
    }

    /// <summary>It is not open: error 9, as in Excel, and the macro may deal with it.</summary>
    [Fact]
    public void WhatIsNotOpenIsError9()
    {
        var s = Two("On Error Resume Next\nx = Workbooks(\"Nincs.xlsx\").Name\nRange(\"C1\") = Err.Number");
        s.Run();
        Assert.Equal("9", s.C["C1"]);
        var e = Assert.Throws<VbaStoppedException>(() => Two("x = Workbooks(\"Nincs.xlsx\").Name").Run());
        Assert.Equal(("macro.vba.error", "9"), (e.Problem.Key, Convert.ToString(e.Problem.Args[0], System.Globalization.CultureInfo.InvariantCulture)));
    }

    /// <summary>Paths, patterns and the like name no open workbook. Nobody is even asked.</summary>
    [Theory]
    [InlineData("C:\\Temp\\Másik.xlsx"), InlineData("\\\\szerver\\Másik.xlsx"), InlineData("../Másik.xlsx"), InlineData("*.xlsx"), InlineData("Más?k.xlsx"), InlineData("http://example.org/Másik.xlsx"), InlineData(""), InlineData("a|b")]
    public void APathNamesNoWorkbook(string name)
    {
        var s = Two($"On Error Resume Next\nx = Workbooks(\"{name}\").Name\nRange(\"C1\") = Err.Number");
        s.Run();
        Assert.Equal("9", s.C["C1"]);
        Assert.Empty(s.Wished);
    }

    /// <summary>Which ones are open is nobody's business: neither how many, nor which is the first.</summary>
    [Theory]
    [InlineData("x = Workbooks.Count"), InlineData("x = Workbooks(1).Name"), InlineData("x = Windows(1).Caption"), InlineData("For Each w In Workbooks\nx = w.Name\nNext"), InlineData("For Each w In Application.Workbooks\nx = w.Name\nNext"), InlineData("For Each w In Windows\nNext"), InlineData("i = 2\nx = Workbooks(i).Name")]
    [InlineData("Set w = Workbooks\nx = w.Count"), InlineData("Workbooks.Open \"a\""), InlineData("Workbooks(\"Másik.xlsx\").Close"), InlineData("Workbooks(\"Másik.xlsx\").Save"), InlineData("Workbooks(\"Másik.xlsx\").Close False"), InlineData("Workbooks(\"Másik.xlsx\").SaveAs \"a\""), InlineData("x = Workbooks(\"Másik.xlsx\").Path"), InlineData("x = Workbooks(\"Másik.xlsx\").FullName")]
    [InlineData("Workbooks(\"Másik.xlsx\").PrintOut"), InlineData("Windows(\"Másik.xlsx\").Close"), InlineData("Workbooks(\"Másik.xlsx\").Worksheets(1).PrintOut"), InlineData("Workbooks(\"Másik.xlsx\").Worksheets(1).Copy"), InlineData("Workbooks(\"Másik.xlsx\").RunAutoMacros 1"), InlineData("Workbooks(\"Másik.xlsx\").VBProject.Name = 1")]
    public void NothingIsListedOpenedOrClosed(string body)
    {
        var s = Two(body);
        var before = Calc.State(s.C.Book);
        var program = VbaTry.Read(s.C, s.Project);
        if (program.CanRun)
        {
            var e = Assert.Throws<VbaStoppedException>(() => s.Run());
            Assert.True(e.Problem.Key is "macro.vba.unsupported" or "macro.vba.outside", body + ": " + VbaTry.Said(e.Problem));
        }
        Assert.Equal(before, Calc.State(s.C.Book));
        Assert.False(Other(s).Book.History.IsRunning);
    }

    /// <summary>Without a name of its own to go by, a macro cannot ask for others.</summary>
    [Fact]
    public void WithoutANameThereAreNoOthers()
    {
        var c = new Calc();
        Assert.Equal("macro.vba.unsupported", VbaTry.Fails(c, "x = Workbooks(\"Másik.xlsx\").Name").Key);
    }

    /// <summary>Not given: the macro is over, and nothing of it stays.</summary>
    [Fact]
    public void NotGivenMeansStopped()
    {
        var s = Two("Range(\"C1\") = 1\nOn Error Resume Next\nx = Workbooks(\"Másik.xlsx\").Name\nRange(\"C2\") = 2");
        var before = Calc.State(s.C.Book);
        var runner = new VbaRunner(s.C.Ed, VbaTry.Read(s.C, s.Project), s.C.S, [Calc.Range("A1")], around: new VbaAround { Name = "Munka.xlsm" });
        while (runner.Work(TimeSpan.FromSeconds(1)) && runner.Wish is null)
        {
        }
        Assert.Equal("Másik.xlsx", runner.Wish?.Name);
        Assert.True(runner.IsAsking);
        // It does not go on by itself, and does not take another one for it.
        Assert.Throws<InvalidOperationException>(() => runner.Work(TimeSpan.FromMilliseconds(20)));
        Assert.NotNull(runner.Wish);
        Assert.Throws<InvalidOperationException>(() => runner.Give(new Calc().Ed, "Harmadik.xlsx", s.C.S, [Calc.Range("A1")], true));
        runner.Cancel();
        Assert.Equal(before, Calc.State(s.C.Book));
        Assert.Throws<InvalidOperationException>(() => runner.Give(Other(s).Ed, "Másik.xlsx", Other(s).S, [Calc.Range("A1")], true));
        Assert.False(s.C.Book.History.IsRunning || s.C.Ed.IsFenced);
    }

    /// <summary>One that is in the middle of something is not given away.</summary>
    [Fact]
    public void ABusyOneIsNotTaken()
    {
        var s = Two("x = Workbooks(\"Másik.xlsx\").Name");
        Other(s).Book.History.StartGroup("undo.macro");
        Assert.Throws<InvalidOperationException>(() => s.Run());
        Assert.False(s.C.Book.History.CanUndo && s.C.Book.History.UndoName == "undo.macro");
    }

    /// <summary>An error, a limit, the user: whatever ends it, both are as they were.</summary>
    [Theory]
    [InlineData("Worksheets(\"Nincs\").Activate")]
    [InlineData("Do\nw.Worksheets(1).Range(\"C9\") = 1\nLoop")]
    [InlineData("w.Worksheets(1).Range(\"A1\").Font.Shadow.Nincs = 1")]
    [InlineData("w.Worksheets(1).Range(\"A1:B2\").Cut Range(\"F1\")")]
    [InlineData("w.Worksheets(1).Range(\"A2\").Copy Range(\"F1\")\nw.Names.Add \"nev\", \"=Sheet1!$A$1\"\nw.Worksheets(1).Range(\"A3\") = \"=nev\"\nw.Worksheets(1).Range(\"A3\").Copy Range(\"F1\")")]
    public void WhateverEndsItBothAreAsTheyWere(string end)
    {
        BothAreAsTheyWere("", end);
        // The same after a question: what was done before it is through already, and has to be taken back by itself.
        BothAreAsTheyWere("MsgBox \"?\"\n", end);
    }

    private static void BothAreAsTheyWere(string between, string end)
    {
        var s = Two("Dim w As Workbook\nSet w = Workbooks(\"Másik.xlsx\")\nw.Worksheets(1).Range(\"A1:C5\") = 7\nRange(\"A1:C5\") = 8\nw.Worksheets.Add\n" + between + "w.Worksheets(1).Range(\"A1\") = 1\n" + end);
        var (here, there) = (Calc.State(s.C.Book), Calc.State(Other(s).Book));
        var program = VbaTry.Read(s.C, s.Project);
        if (program.CanRun)
        {
            Assert.Throws<VbaStoppedException>(() => s.Run(limits: new MacroLimits { Time = TimeSpan.FromSeconds(0.5), StepTime = TimeSpan.FromSeconds(0.5) }));
        }
        Assert.Equal((here, there), (Calc.State(s.C.Book), Calc.State(Other(s).Book)));
        Assert.All(new[] { s.C, Other(s) }, c => Assert.False(c.Ed.IsFenced || c.Ed.IsOnlyRead || c.Book.History.IsRunning));
        Assert.False(Other(s).Book.History.UndoName == "undo.macro" || s.C.Book.History.UndoName == "undo.macro");
    }

    /// <summary>Copied from one to the other: values, looks and formulas; what a formula means has to be there, too.</summary>
    [Fact]
    public void CopiesBetweenThem()
    {
        var s = Two("Dim w As Workbook\nSet w = Workbooks(\"Másik.xlsx\")\nw.Worksheets(1).Range(\"A1\").Font.Bold = True\nw.Worksheets(1).Range(\"A1\").Interior.Color = RGB(1, 2, 3)\nw.Worksheets(1).Range(\"A1:B2\").Copy Range(\"D1\")\nRange(\"A1\").Copy\nw.Worksheets(1).Range(\"F1\").PasteSpecial xlPasteValues");
        s.Run();
        Assert.Equal(("idegen", "2", "4", "3"), (s.C["D1"], s.C["E1"], s.C["D2"], s.C["E2"]));
        Assert.Equal("=E1*2", s.C.Formula("D2"));
        Assert.True(s.C.Book.Styles[s.C.S.StyleAt(0, 3)].Bold);
        Assert.Equal("saját", Other(s)["F1"]);
        // A formula that names a sheet of the other one would have to become a link between the files.
        var t = Two("Dim w As Workbook\nSet w = Workbooks(\"Másik.xlsx\")\nw.Worksheets(1).Range(\"C1\").Formula = \"=Sheet1!A1\"\nw.Worksheets(1).Range(\"C1\").Copy Range(\"D1\")");
        Assert.Equal("macro.vba.across", Assert.Throws<VbaStoppedException>(() => t.Run()).Problem.Key);
    }

    /// <summary>Copied cells that are put in between go the same way as pasted ones, looks and formulas.</summary>
    [Fact]
    public void InsertingCopiedCellsHasTheSameRules()
    {
        const string Begin = "Dim w As Workbook\nSet w = Workbooks(\"Másik.xlsx\")\n";
        var s = Two(Begin + "For i = 1 To 30\nw.Worksheets(1).Cells(i, 8).Interior.Color = i * 1000\nNext\nw.Worksheets(1).Range(\"H30\").Value = \"szín\"\nw.Worksheets(1).Range(\"H30\").Copy\nRange(\"D1\").Insert");
        s.Run();
        Assert.Equal("szín", s.C["D1"]);
        Assert.Equal(Other(s).Book.Styles[Other(s).S.StyleAt(29, 7)].Fill, s.C.Book.Styles[s.C.S.StyleAt(0, 3)].Fill);
        _ = Matrix.Sheets.Files.XlsxReader.Read(Matrix.Sheets.Files.XlsxWriter.Write(s.C.Book), System.Globalization.CultureInfo.GetCultureInfo("en-US"));
        var t = Two(Begin + "w.Worksheets(1).Range(\"C1\").Formula = \"=Sheet1!B1\"\nw.Worksheets(1).Range(\"C1\").Copy\nRange(\"A1\").Insert");
        Assert.Equal("macro.vba.across", Assert.Throws<VbaStoppedException>(() => t.Run()).Problem.Key);
        Assert.Equal("saját", t.C["A1"]);
    }

    /// <summary>What a function is given may lie in either of them, and has to be worked out by then.</summary>
    [Fact]
    public void FunctionsSeeWhatIsThereNow()
    {
        var s = Two("Dim w As Workbook, h As Worksheet\nSet h = Worksheets(1)\nSet w = Workbooks(\"Másik.xlsx\")\nh.Range(\"D1\").Formula = \"=B1*2\"\nMsgBox WorksheetFunction.Sum(w.Worksheets(1).Range(\"A2\"), h.Range(\"D1\"))\n"
            + "w.Worksheets(1).Range(\"B1\") = 100\nh.Range(\"B1\") = 10\nMsgBox WorksheetFunction.Sum(w.Worksheets(1).Range(\"A2\")) & \" \" & Application.Sum(h.Range(\"D1\"))\nw.Activate\nh.Range(\"B1\") = 11\nMsgBox Application.Max(h.Range(\"D1\"))\nh.Range(\"E1\").Value = w.Worksheets(1).Range(\"A2\")\nw.Worksheets(1).Range(\"B1\") = 7\nh.Range(\"E2\").Value = w.Worksheets(1).Range(\"A2\")");
        s.Run();
        Assert.Equal(["6", "200 20", "22"], s.Said);
        Assert.Equal(("200", "14"), (s.C["E1"], s.C["E2"]));
    }

    [Theory]
    [InlineData("ThisWorkbook.Names.Add \"nev\", w.Worksheets(1).Range(\"A1\")", "macro.vba.unsupported")]
    [InlineData("ActiveSheet.Sort.SetRange w.Worksheets(1).Range(\"A1:B2\")", "macro.vba.error")]
    [InlineData("ActiveSheet.Sort.SortFields.Add w.Worksheets(1).Range(\"A1:A2\")", "macro.vba.error")]
    [InlineData("Range(\"A1:B2\").Sort w.Worksheets(1).Range(\"A1\")", "macro.vba.error")]
    public void CellsOfTheOtherOneDoNotFitHere(string body, string key)
    {
        var s = Two("Dim w As Workbook\nSet w = Workbooks(\"Másik.xlsx\")\n" + body);
        var e = Assert.Throws<VbaStoppedException>(() => s.Run());
        Assert.Equal(key, e.Problem.Key);
    }

    /// <summary>Formulas cannot point from one to the other: that would be a link to a file.</summary>
    [Theory]
    [InlineData("Range(\"D1\").Formula = \"=[Másik.xlsx]Sheet1!A1\"")]
    [InlineData("w.Worksheets(1).Range(\"D1\").Formula = \"='[Munka.xlsm]Sheet1'!A1\"")]
    [InlineData("w.Worksheets(1).Range(\"D1\").Formula = \"=WEBSERVICE(\"\"http://example.org\"\")\"")]
    [InlineData("x = \"WEBSERVICE\"\nw.Worksheets(1).Range(\"D1\").Formula = \"=\" & x & \"(\"\"http://example.org\"\")\"")]
    public void NoFormulaLeadsOut(string body)
    {
        var s = Two("Dim w As Workbook\nSet w = Workbooks(\"Másik.xlsx\")\n" + body);
        var there = Calc.State(Other(s).Book);
        var program = VbaTry.Read(s.C, s.Project);
        if (program.CanRun)
        {
            Assert.StartsWith("macro.", Assert.Throws<VbaStoppedException>(() => s.Run()).Problem.Key);
        }
        Assert.Equal(there, Calc.State(Other(s).Book));
    }

    /// <summary>Its cells are not those of this one: together they are no area, and selecting where one is not is an error. As in Excel.</summary>
    [Fact]
    public void CellsOfBothAreNoArea()
    {
        var s = Two("Dim r As Range\nSet r = Workbooks(\"Másik.xlsx\").Worksheets(1).Range(\"A1\")\nOn Error Resume Next\nSet x = Union(r, Range(\"A1\"))\nRange(\"C1\") = Err.Number\nErr.Clear\nr.Select\nRange(\"C2\") = Err.Number\nErr.Clear\nRange(\"C3\") = r.Address(0, 0, xlA1, False)\nRange(\"C4\") = r.Parent.Parent.Name");
        s.Run();
        Assert.Equal(("1004", "1004", "A1", "Másik.xlsx"), (s.C["C1"], s.C["C2"], s.C["C3"], s.C["C4"]));
    }

    /// <summary>What is in front there and here afterwards.</summary>
    [Fact]
    public void ActivatingBringsItToTheFront()
    {
        var s = Two("Workbooks(\"Másik.xlsx\").Activate\nx = ActiveWorkbook.Name\nRange(\"E1\") = \"itt\"\nThisWorkbook.Activate\nRange(\"E1\") = x & ActiveWorkbook.Name");
        var runner = s.Run();
        Assert.Equal(("itt", "Másik.xlsxMunka.xlsm"), (Other(s)["E1"], s.C["E1"]));
        Assert.Same(s.C.S, runner.LastSheet);
        Assert.Same(Other(s).S, runner.LastSheetIn(Other(s).Book));
    }

    /// <summary>A list without an end of wishes has one.</summary>
    [Fact]
    public void NotEndlesslyMany()
    {
        var s = Two("For i = 1 To 100\nx = Workbooks(\"k\" & i & \".xlsx\").Name\nNext");
        for (var i = 1; i <= 100; i++)
        {
            s.Beside[$"k{i}.xlsx"] = (new Calc(), false);
        }
        Assert.Throws<VbaStoppedException>(() => s.Run());
        Assert.True(s.Wished.Count <= 25, s.Wished.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }
}
