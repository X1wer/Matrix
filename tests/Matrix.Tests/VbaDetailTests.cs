// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Macros;
using Matrix.Sheets.Vba;
using Matrix.Sheets.Vba.Run;
using Xunit;
using Module = Matrix.Tests.VbaSample.Module;

namespace Matrix.Tests;

/// <summary>What a review before a release has found in the runner of macros: details of the language, and ways to keep the program busy.</summary>
public class VbaDetailTests
{
    private static string Do(string text, string language = "en-US", params Module[] more)
    {
        var said = new List<string>();
        VbaTry.Run(new Calc(language), VbaTry.Project(text.Contains("Sub Proba", StringComparison.Ordinal) ? text : "Sub Proba()\n" + text + "\nEnd Sub", more), q =>
        {
            said.Add(q.Text);
            return null;
        }, macro: "Proba");
        return string.Join("|", said);
    }

    private static string Problems(string text, params Module[] more) => string.Join("; ", VbaTry.Read(new Calc(), VbaTry.Project(text, more), "Proba").Problems.Select(p => p.Key));

    /// <summary>The value is worked out first, and then where it goes.</summary>
    [Theory]
    [InlineData("Dim n As Long\nSub Proba()\nDim a(2) As Long\nn = 0\na(n) = Kov()\nMsgBox a(0) & a(1)\nEnd Sub\nFunction Kov() As Long\nn = n + 1\nKov = 7\nEnd Function", "07")]
    [InlineData("Sub Proba()\nRange(\"A1\").Select\nActiveCell.Value = Lep()\nMsgBox \"[\" & Range(\"A1\") & \"]\" & Range(\"A2\")\nEnd Sub\nFunction Lep() As Long\nRange(\"A2\").Select\nLep = 5\nEnd Function", "[]5")]
    [InlineData("Dim l() As Long\nSub Proba()\nReDim l(0)\nl(0) = 1\nl(UBound(l)) = Uj()\nMsgBox l(0) & l(1)\nEnd Sub\nFunction Uj() As Long\nReDim Preserve l(UBound(l) + 1)\nUj = 9\nEnd Function", "19")]
    [InlineData("Dim c As Collection\nSub Proba()\nDim t(1 To 2) As Collection\nDim n As Long\nSet c = New Collection\nn = 1\nSet t(n) = Kap(n)\nMsgBox (t(1) Is Nothing) & t(2).Count\nEnd Sub\nFunction Kap(ByRef n As Long) As Collection\nn = 2\nc.Add 1\nSet Kap = c\nEnd Function", "True1")]
    [InlineData("Dim a(3) As Long, i As Long\nFor i = 0 To 3\na(i) = i * 2 + CLng(\"1\")\nNext\nWith Range(\"B2\")\n.Offset(1, 0).Value = .Row + a(3)\nEnd With\nOn Error Resume Next\na(9) = Abs(-1)\nRange(\"B4\") = Err.Number\nMsgBox Range(\"B3\") & \",\" & Range(\"B4\") & a(0) & a(3)", "9,917")]
    public void TheValueComesFirst(string text, string expected) => Assert.Equal(expected, Do(text));

    [Theory]
    // An array out of a field is a copy, whatever the field is called.
    [InlineData("Private Type T\nValue As Variant\nEnd Type\nSub Proba()\nDim o As T, x\no.Value = Array(1, 2)\nx = o.Value\nx(0) = 99\nMsgBox o.Value(0) & x(0)\nEnd Sub", "199")]
    // How much room a number takes, not how long it is.
    [InlineData("Dim n As Long, d As Double, i As Integer, b As Boolean, c As Currency, s As Single, y As Byte, v, t As String\nn = 12345: v = 12345: t = \"abc\"\nMsgBox Len(n) & Len(d) & Len(i) & Len(b) & Len(c) & Len(s) & Len(y) & Len(v) & Len(t) & Len(12345 & \"\")", "4822841535")]
    [InlineData("MsgBox StrConv(\"KOVACS-NAGY 3rd o'NEIL\" & vbTab & \"x\", vbProperCase)", "Kovacs-nagy 3rd O'neil\tX")]
    [InlineData("Dim c As New Collection\nOn Error Resume Next\nc.Add \"x\", 5\nMsgBox Err.Number & c.Count\nErr.Clear\nc.Add \"y\", \"5\"\nMsgBox Err.Number & c(\"5\")", "130|0y")]
    [InlineData("MsgBox IsDate(\"30/1/2020\") & Format(CDate(\"30/1/2020\"), \"yyyy-mm-dd\") & IsDate(\"30/13/2020\") & IsDate(\"1/30/2020\")", "True2020-01-30FalseTrue")]
    [InlineData("Dim d As Date\nMsgBox d & \"|\" & TimeValue(\"0:00\") & \"|\" & CDate(1.5)", "12:00:00 AM|12:00:00 AM|12/31/1899 12:00:00 PM")]
    public void DetailsOfTheLanguage(string text, string expected) => Assert.Equal(expected, Do(text));

    [Theory]
    [InlineData("Format(#1/1/2023#, \"ww\", vbMonday, vbFirstFourDays)", "52")]
    [InlineData("Format(#1/1/2023#, \"w\", vbMonday)", "7")]
    [InlineData("Format(#1/1/2023#, \"ww\")", "1")]
    [InlineData("DatePart(\"ww\", #12/31/2013#, vbMonday, vbFirstFourDays)", "1")]
    [InlineData("DatePart(\"ww\", #1/3/2021#, vbMonday, vbFirstFourDays)", "53")]
    [InlineData("DatePart(\"ww\", #1/4/2021#, vbMonday, vbFirstFourDays)", "1")]
    [InlineData("DatePart(\"ww\", #1/3/2021#, vbMonday, vbFirstFullWeek)", "52")]
    [InlineData("DatePart(\"ww\", #1/4/2021#, vbMonday, vbFirstFullWeek)", "1")]
    [InlineData("FormatNumber(1234.5, 2, , , vbFalse)", "1234.50")]
    [InlineData("FormatNumber(0.5, 2, vbFalse)", ".50")]
    [InlineData("FormatNumber(-0.5, 2, vbFalse)", "-.50")]
    [InlineData("FormatNumber(-5, 2, , vbTrue)", "(5.00)")]
    [InlineData("FormatNumber(-5, 2)", "-5.00")]
    [InlineData("FormatNumber(-0.001, 2, , vbTrue)", "0.00")]
    [InlineData("FormatPercent(-0.05, 1, , vbTrue)", "(5.0%)")]
    [InlineData("Format(\"abc\", \"!@@@@@\") & \"|\" & Format(\"abc\", \"@@@@@\") & \"|\" & Format(\"abc\", \"!&&&&&\") & \"|\" & Format(\"123456789\", \"@@@ @@@ @@@\")", "abc  |  abc|abc|123 456 789")]
    public void NumbersAndDaysAsTexts(string what, string expected) => Assert.Equal(expected, Do("MsgBox " + what));

    [Fact]
    public void InHungarianNothingIsNoDay() => Assert.Equal("0:00:00", Do("Dim d As Date\nMsgBox d", "hu-HU"));

    [Theory]
    // For the last Monday of some years VBA is known to be wrong, so nobody can say what a macro expects.
    [InlineData("x = DatePart(\"ww\", #12/29/2003#, vbMonday, vbFirstFourDays)")]
    [InlineData("x = Format(\"abcdef\", \"!@@@\")")]
    [InlineData("Rows(2).Insert CopyOrigin:=xlFormatFromRightOrBelow")]
    [InlineData("Range(\"A1:A3\").Sort Range(\"A1\"), DataOption1:=xlSortTextAsNumbers")]
    [InlineData("ActiveSheet.Sort.SortFields.Add Key:=Range(\"A1\"), DataOption:=xlSortTextAsNumbers")]
    public void WhatWouldComeOutDifferentlyStops(string text) => Assert.Equal("macro.vba.unsupported", VbaTry.Fails(new Calc().Fill("A1", "3/2/1"), "Dim x\n" + text).Key);

    /// <summary>In Excel a ParamArray holds the variables themselves; here copies. A procedure that changes them does not start.</summary>
    [Fact]
    public void ChangingAParamArrayIsRefused()
    {
        const string text = "Sub Proba()\nDim x, y\nx = 1\nInc x, y\nEnd Sub\nSub Inc(ParamArray p())\np(0) = p(0) + 1\nEnd Sub";
        Assert.Equal("macro.vba.byRef", Problems(text));
        Assert.Equal("", Problems(text.Replace("Inc x, y", "Inc 1, 2")));
        Assert.Equal("", Problems(text.Replace("p(0) = p(0) + 1", "y = p(0) + 1")));
    }

    /// <summary>Only looked at, never run: the longest and deepest sum the reader allows.</summary>
    [Fact]
    public void AnEndlessSumDoesNotEndTheProgram()
    {
        var sum = "1";
        for (var i = 0; i < 10; i++)
        {
            sum = "(" + sum + string.Concat(Enumerable.Repeat("+1", 900)) + ")";
        }
        var text = "Sub Proba()\nDim a(1) As Long\nF a(0)\nEnd Sub\nSub F(x As Integer)\nDim y\ny = " + sum + "\nEnd Sub";
        VbaProgram? read = null;
        var thread = new Thread(() => read = VbaTry.Read(new Calc(), VbaTry.Project(text), "Proba"), 512 * 1024);
        thread.Start();
        thread.Join();
        Assert.NotNull(read);
    }

    // ---- Windows ----

    private static FormSample Look() => new FormSample().Put("TextBox", "a").Put("CommandButton", "ok");

    private static VbaWindowTry Start(string code, string acts = "") => new(new Calc(), VbaWindowTry.Project(Look(), code), acts);

    [Fact]
    public void FramesInFramesHaveAnEnd()
    {
        var e = Assert.Throws<VbaStoppedException>(() => Start("Private Sub UserForm_Initialize()\nDim f As Object, i As Long\nSet f = Me\nFor i = 1 To 40\nSet f = f.Controls.Add(\"Forms.Frame.1\")\nNext\nEnd Sub"));
        Assert.Contains("7", VbaTry.Said(e.Problem));
        Start("Private Sub UserForm_Initialize()\nDim f As Object, i As Long\nSet f = Me\nFor i = 1 To 10\nSet f = f.Controls.Add(\"Forms.Frame.1\")\nNext\nf.Controls.Add \"Forms.TextBox.1\"\nEnd Sub");
    }

    /// <summary>However often a button is pressed: what is held counts from the beginning.</summary>
    [Fact]
    public void MemoryIsCountedOverAllTurns()
    {
        const string code = "Dim k As New Collection\nPrivate Sub ok_Click()\nDim i As Long\nFor i = 1 To 8\nk.Add Space(16000000)\nNext\nEnd Sub";
        // One press stays below the limit, several of them do not. (The memory is that of the whole program, so other tests have a say in when exactly that is.)
        var e = Assert.Throws<VbaStoppedException>(() => new VbaWindowTry(new Calc(), VbaWindowTry.Project(Look(), code), "press ok; press ok; press ok; press ok; press ok", new MacroLimits { Bytes = 320_000_000 }));
        Assert.Equal("macro.stop.memory", e.Problem.Key);
    }

    /// <summary>The cells a box belongs to are deleted while the window is open: it goes on.</summary>
    [Fact]
    public void ABoxOutlivesItsCells()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var c = new Calc().Fill("A1", "1/2/3");
        c.Ed.DefineName("nev", c.S, Calc.Range("A2"));
        var w = new VbaWindowTry(c, VbaWindowTry.Project(Look(), "Private Sub UserForm_Initialize()\na.ControlSource = \"nev\"\nEnd Sub\nPrivate Sub ok_Click()\nThisWorkbook.Names(\"nev\").Delete\nEnd Sub", "On Error Resume Next\nAblak.Show\nRange(\"C1\") = \"vége\""), "say a=1; press ok; say a=1; close");
        Assert.Equal("[a=2] [a=2]", w.ToString());
        Assert.Equal("vége", c["C1"]);
        Assert.True(clock.Elapsed.TotalSeconds < 5, clock.Elapsed.ToString());
    }

    /// <summary>A window made anew for every press, hidden and forgotten.</summary>
    [Fact]
    public void ForgottenWindowsMakeRoom() => Assert.Equal("250", Do("Sub Proba()\nDim i As Long, n As Long\nFor i = 1 To 250\nn = n + Uj()\nNext\nMsgBox n\nEnd Sub\nFunction Uj() As Long\nDim d As Ablak\nSet d = New Ablak\nd.Caption = \"x\"\nUj = Len(d.Caption)\nEnd Function", "en-US", new Module("Ablak", VbaModuleKind.Form, "") { Look = Look() }));

    [Fact]
    public void APageThatIsGoneHasNoTitle()
    {
        var c = new Calc();
        var e = Assert.Throws<VbaStoppedException>(() => new VbaWindowTry(c, VbaWindowTry.Project(Look(), "Private Sub UserForm_Initialize()\nDim m, p, x\nSet m = Controls.Add(\"Forms.MultiPage.1\", \"m\")\nSet p = m.Pages(0)\nm.Pages.Remove 0\nx = p.Caption\nEnd Sub", "Ablak.Show"), ""));
        Assert.Contains("91", VbaTry.Said(e.Problem));
    }

    [Fact]
    public void AControlWithoutANameIsNoReasonToFail()
    {
        var program = VbaWindowTry.Read(new Calc(), VbaWindowTry.Project(Look().Put("TextBox", ""), "", "Ablak.Show"));
        Assert.False(program.CanRun);
        Assert.Contains(program.Problems, p => p.Key == "macro.vba.form");
    }
}
