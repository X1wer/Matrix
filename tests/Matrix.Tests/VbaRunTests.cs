// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Matrix.Sheets.Vba;
using Matrix.Sheets.Vba.Run;
using Xunit;
using Module = Matrix.Tests.VbaSample.Module;

namespace Matrix.Tests;

/// <summary>Runs macros of Excel in the tests: only here, inside this program. Neither Excel nor anything else of Windows ever gets one.</summary>
internal static class VbaTry
{
    public static VbaProject Project(string text, params Module[] more) => VbaProject.Read(new VbaSample { Modules = [new Module("Module1", VbaModuleKind.Standard, text.Replace("\r", "")), .. more] }.Build());

    public static VbaProgram Read(Calc c, VbaProject project, string? macro = null)
    {
        var (module, procedure) = project.Modules.SelectMany(m => m.Procedures.Select(p => (m, p))).First(x => macro is null || x.p.Name == macro);
        return new VbaCompiler(project, c.Book).Compile(module, procedure);
    }

    public static string Said(VbaProblem p) => $"{p.Module}:{p.Line + 1}:{p.Start}+{p.Length} {p.Key} {string.Join(",", p.Args)}";

    public static VbaRunner Run(Calc c, VbaProject project, Func<VbaQuestion, object?>? answer = null, string selection = "A1", MacroLimits? limits = null, string? macro = null)
    {
        var program = Read(c, project, macro);
        Assert.True(program.CanRun, string.Join("; ", program.Problems.Select(Said)));
        var runner = new VbaRunner(c.Ed, program, c.S, [Calc.Range(selection)], null, limits);
        runner.RunAll(answer);
        return runner;
    }

    /// <summary>Runs the lines of one macro; what it says comes back.</summary>
    public static List<string> Do(Calc c, string body, string selection = "A1", Func<VbaQuestion, object?>? answer = null, MacroLimits? limits = null)
    {
        var said = new List<string>();
        Run(c, Project(Whole(body)), q =>
        {
            said.Add(q.Text);
            return answer?.Invoke(q);
        }, selection, limits);
        return said;
    }

    public static string Whole(string body) => body.Contains("End Sub", StringComparison.Ordinal) ? body : "Sub Proba()\n" + body + "\nEnd Sub";

    /// <summary>It starts and is stopped, and nothing of it stays.</summary>
    public static VbaProblem Fails(Calc c, string body, MacroLimits? limits = null, Func<VbaQuestion, object?>? answer = null)
    {
        var before = Calc.State(c.Book);
        var steps = c.Book.History.CanUndo;
        var e = Assert.Throws<VbaStoppedException>(() => Do(c, body, limits: limits, answer: answer));
        Assert.Equal(before, Calc.State(c.Book));
        Assert.Equal(steps, c.Book.History.CanUndo);
        return e.Problem;
    }

    public static IReadOnlyList<VbaProblem> Refused(Calc c, string body)
    {
        var program = Read(c, Project(Whole(body)));
        Assert.False(program.CanRun, body);
        Assert.Throws<InvalidOperationException>(() => new VbaRunner(c.Ed, program, c.S, [Calc.Range("A1")]));
        return program.Problems;
    }
}

/// <summary>The language of the macros of Excel: what they work out here is what they work out there.</summary>
public class VbaRunTests
{
    private static Calc Us(string? table = null) => table is null ? new Calc() : new Calc().Fill("A1", table);

    private static List<string> Do(string body) => VbaTry.Do(Us(), body);

    [Theory]
    // Whole numbers stay small as long as they fit.
    [InlineData("1 + 2", "Integer 3")]
    [InlineData("7 / 2", "Double 3.5")]
    [InlineData("7 \\ 2", "Integer 3")]
    [InlineData("-7 \\ 2", "Integer -3")]
    [InlineData("-7 Mod 3", "Integer -1")]
    [InlineData("7.6 Mod 3", "Long 2")]
    [InlineData("2 ^ 10", "Double 1024")]
    [InlineData("-2 ^ 2", "Double -4")]
    [InlineData("2 ^ -1", "Double 0.5")]
    [InlineData("32767& + 1", "Long 32768")]
    [InlineData("40000 + 1", "Long 40001")]
    [InlineData("&HFF", "Integer 255")]
    [InlineData("&HFFFF", "Integer -1")]
    [InlineData("&HFFFF&", "Long 65535")]
    [InlineData("&O17", "Integer 15")]
    [InlineData("1.5 + 1", "Double 2.5")]
    [InlineData("CSng(1.5) + 1", "Single 2.5")]
    [InlineData("0.1 + 0.2", "Double 0.3")]
    [InlineData("1E+20 * 1", "Double 1E+20")]
    [InlineData("CCur(1.23456)", "Currency 1.2346")]
    [InlineData("CDec(1) / 3", "Decimal 0.3333333333333333333333333333")]
    [InlineData("10 - 2 - 3", "Integer 5")]
    [InlineData("2 + 3 * 4 - 6 / 2", "Double 11")]
    [InlineData("17 \\ 4 * 2", "Integer 2")]
    // Texts and numbers.
    [InlineData("\"3\" + 4", "Double 7")]
    [InlineData("\"3\" & 4", "String 34")]
    [InlineData("\"3\" + \"4\"", "String 34")]
    [InlineData("\"a\" & 1 + 2", "String a3")]
    [InlineData("Null & \"x\"", "String x")]
    // Yes and no.
    [InlineData("True + 1", "Integer 0")]
    [InlineData("1 = True", "Boolean False")]
    [InlineData("-1 = True", "Boolean True")]
    [InlineData("\"a\" < \"B\"", "Boolean False")]
    [InlineData("\"1\" > 9", "Boolean False")]
    [InlineData("1 < 2 And 2 < 3", "Boolean True")]
    [InlineData("Not 1 = 2", "Boolean True")]
    [InlineData("5 And 3", "Integer 1")]
    [InlineData("5 Or 3", "Integer 7")]
    [InlineData("5 Xor 3", "Integer 6")]
    [InlineData("Not 5", "Integer -6")]
    [InlineData("True Imp False", "Boolean False")]
    [InlineData("True Eqv True", "Boolean True")]
    [InlineData("\"abc\" Like \"a*c\"", "Boolean True")]
    [InlineData("\"a1\" Like \"a#\"", "Boolean True")]
    [InlineData("\"b\" Like \"[!a]\"", "Boolean True")]
    [InlineData("\"d\" Like \"[a-c]\"", "Boolean False")]
    [InlineData("\"A\" Like \"a\"", "Boolean False")]
    // From one kind into another: halves go to the even number.
    [InlineData("CInt(2.5)", "Integer 2")]
    [InlineData("CInt(3.5)", "Integer 4")]
    [InlineData("CLng(\"12\")", "Long 12")]
    [InlineData("CDbl(\"1.5\")", "Double 1.5")]
    [InlineData("CBool(\"True\")", "Boolean True")]
    [InlineData("CStr(1 / 4)", "String 0.25")]
    [InlineData("Round(2.5)", "Double 2")]
    [InlineData("Round(0.125, 2)", "Double 0.12")]
    [InlineData("Int(-2.5)", "Double -3")]
    [InlineData("Fix(-2.5)", "Double -2")]
    [InlineData("Abs(-3)", "Integer 3")]
    [InlineData("Sgn(-3)", "Integer -1")]
    [InlineData("Sqr(16)", "Double 4")]
    [InlineData("Val(\"12abc\")", "Double 12")]
    [InlineData("Val(\" 1 2.5x\")", "Double 12.5")]
    [InlineData("Str(5)", "String  5")]
    [InlineData("Str(-0.5)", "String -.5")]
    [InlineData("Hex(255)", "String FF")]
    [InlineData("Oct(8)", "String 10")]
    // Texts.
    [InlineData("Left(\"abcdef\", 2)", "String ab")]
    [InlineData("Right$(\"abcdef\", 2)", "String ef")]
    [InlineData("Mid(\"abcdef\", 3, 2)", "String cd")]
    [InlineData("Mid(\"abcdef\", 5)", "String ef")]
    [InlineData("Len(\"abc\")", "Long 3")]
    [InlineData("InStr(\"hello\", \"l\")", "Long 3")]
    [InlineData("InStr(4, \"hello\", \"l\")", "Long 4")]
    [InlineData("InStr(1, \"HELLO\", \"l\", vbTextCompare)", "Long 3")]
    [InlineData("InStrRev(\"hello\", \"l\")", "Long 4")]
    [InlineData("Replace(\"aXbX\", \"X\", \"-\")", "String a-b-")]
    [InlineData("Split(\"a,b,c\", \",\")(1)", "String b")]
    [InlineData("UBound(Split(\"\", \",\"))", "Long -1")]
    [InlineData("Join(Array(\"a\", \"b\"), \"-\")", "String a-b")]
    [InlineData("UCase(\"árvíz\")", "String ÁRVÍZ")]
    [InlineData("StrConv(\"john smith\", vbProperCase)", "String John Smith")]
    [InlineData("Trim(\"  a \") & \"|\"", "String a|")]
    [InlineData("Space(3) & \"|\"", "String    |")]
    [InlineData("String(3, \"x\")", "String xxx")]
    [InlineData("StrReverse(\"abc\")", "String cba")]
    [InlineData("Asc(\"A\")", "Integer 65")]
    [InlineData("Chr(65)", "String A")]
    [InlineData("StrComp(\"a\", \"A\", vbTextCompare)", "Integer 0")]
    // Days.
    [InlineData("#1/2/2026# + 1", "Date 1/3/2026")]
    [InlineData("#1/3/2026# - #1/1/2026#", "Double 2")]
    [InlineData("DateSerial(2026, 2, 31)", "Date 3/3/2026")]
    [InlineData("DateDiff(\"m\", #1/31/2026#, #2/1/2026#)", "Long 1")]
    [InlineData("DateDiff(\"d\", #1/31/2026#, #2/1/2026#)", "Long 1")]
    [InlineData("DateAdd(\"m\", 1, #1/31/2026#)", "Date 2/28/2026")]
    [InlineData("Weekday(#12/23/2026#)", "Integer 4")]
    [InlineData("Weekday(#12/23/2026#, vbMonday)", "Integer 3")]
    [InlineData("Year(#12/23/2026#) * 10", "Integer 20260")]
    [InlineData("MonthName(2)", "String February")]
    [InlineData("CDate(\"2026-02-03\")", "Date 2/3/2026")]
    [InlineData("TimeSerial(1, 30, 0)", "Date 1:30:00 AM")]
    // How they are written.
    [InlineData("Format(1234.5, \"#,##0.00\")", "String 1,234.50")]
    [InlineData("Format(0.256, \"0%\")", "String 26%")]
    [InlineData("Format(5, \"000\")", "String 005")]
    [InlineData("Format(#12/23/2026#, \"yyyy-mm-dd\")", "String 2026-12-23")]
    [InlineData("Format(#12/23/2026 14:05:00#, \"hh:nn\")", "String 14:05")]
    [InlineData("Format(-5, \"0;(0)\")", "String (5)")]
    [InlineData("Format(1234.5, \"Standard\")", "String 1,234.50")]
    [InlineData("FormatNumber(1234.567, 1)", "String 1,234.6")]
    // Choices and kinds.
    [InlineData("IIf(1 > 2, \"a\", \"b\")", "String b")]
    [InlineData("Choose(2, \"a\", \"b\")", "String b")]
    [InlineData("Switch(False, 1, True, 2)", "Integer 2")]
    [InlineData("IsNumeric(\"12\")", "Boolean True")]
    [InlineData("IsNumeric(\"x\")", "Boolean False")]
    [InlineData("IsDate(\"2026-01-01\")", "Boolean True")]
    [InlineData("IsNull(Null)", "Boolean True")]
    [InlineData("IsArray(Array(1))", "Boolean True")]
    [InlineData("IsError(CVErr(2042))", "Boolean True")]
    [InlineData("TypeName(Array(1))", "String Variant()")]
    [InlineData("TypeName(Range(\"A1\"))", "String Range")]
    [InlineData("TypeName(Empty)", "String Empty")]
    [InlineData("vbCrLf = Chr(13) & Chr(10)", "Boolean True")]
    [InlineData("RGB(255, 0, 0)", "Long 255")]
    [InlineData("xlUp", "Long -4162")]
    [InlineData("XlDirection.xlUp", "Long -4162")]
    [InlineData("VBA.Len(\"ab\")", "Long 2")]
    public void ExpressionsAreWorkedOut(string expression, string expected)
    {
        Assert.Equal([expected], Do("Dim v\nv = " + expression + "\nMsgBox TypeName(v) & \" \" & v"));
    }

    [Theory]
    [InlineData("x = 1 / 0", 11)]
    [InlineData("x = 32767 + 1", 6)]
    [InlineData("x = 300 * 300", 6)]
    [InlineData("x = CByte(256)", 6)]
    [InlineData("Dim i As Integer\ni = 40000", 6)]
    [InlineData("x = CInt(\"x\")", 13)]
    [InlineData("x = \"a\" * 1", 13)]
    [InlineData("x = Sqr(-1)", 5)]
    [InlineData("x = Mid(\"abc\", 0)", 5)]
    [InlineData("Dim a(3)\na(4) = 1", 9)]
    [InlineData("x = Split(\"a\", \",\")(1)", 9)]
    [InlineData("Dim r As Range\nx = r.Value", 91)]
    [InlineData("Dim s As String\ns = Null", 94)]
    [InlineData("Worksheets(\"Nincs\").Activate", 9)]
    [InlineData("Dim c As New Collection\nc.Add 1, \"a\"\nc.Add 2, \"a\"", 457)]
    [InlineData("Dim c As New Collection\nx = c(\"b\")", 5)]
    [InlineData("Dim o As Object\nSet o = New Collection\no.Value = 5", 438)]
    // Into the middle of a loop that has not begun.
    [InlineData("GoTo Bent\nFor i = 1 To 3\nBent:\nx = x + 1\nNext", 92)]
    [InlineData("GoTo Bent\nFor Each i In Array(1, 2)\nBent:\nx = x + 1\nNext", 92)]
    [InlineData("x = InStr(1, \"a\", \"a\", 2)", 5)]
    [InlineData("x = Range(\"nincs ilyen\").Value", 1004)]
    [InlineData("Range(\"A1\").Offset(-1, 0).Select", 1004)]
    [InlineData("Err.Raise 1234, , \"ez\"", 1234)]
    [InlineData("x = WorksheetFunction.Match(5, Range(\"A1:A3\"), 0)", 1004)]
    [InlineData("Resume Next", 20)]
    public void MistakesHaveTheirNumbers(string body, int number)
    {
        var p = VbaTry.Fails(Us(), "Range(\"C3\").Value = 1\n" + body);
        Assert.Equal("macro.vba.error", p.Key);
        Assert.Equal(number, p.Args[0]);
        Assert.Equal(1 + body.Split('\n').Length, p.Line);
    }

    [Fact]
    public void LoopsGoRound()
    {
        Assert.Equal(["55", "30", "10,7,4,1", "6"], Do("""
            Dim i As Integer, s As Long, t As String
            For i = 1 To 10: s = s + i: Next i
            MsgBox s
            s = 0
            For i = 2 To 10 Step 2
                s = s + i
            Next
            MsgBox s
            For i = 10 To 1 Step -3
                t = t & i & ","
            Next
            MsgBox Left(t, Len(t) - 1)
            For i = 1 To 5
            Next
            MsgBox i
            """));
        Assert.Equal(["3", "0", "5", "5", "4"], Do("""
            Dim n As Long
            Do While n < 3
                n = n + 1
            Loop
            MsgBox n
            Do Until n = 0
                n = n - 1
            Loop
            MsgBox n
            Do
                n = n + 1
                If n = 5 Then Exit Do
            Loop
            MsgBox n
            Do
                n = n + 1
            Loop While n < 3
            MsgBox n - 1
            While n > 4
                n = n - 1
            Wend
            MsgBox n
            """));
        // Loops in loops, closed by one Next.
        Assert.Equal(["11 12 21 22 "], Do("Dim i, j, t\nFor i = 1 To 2\nFor j = 1 To 2\nt = t & i & j & \" \"\nNext j, i\nMsgBox t"));
        // The end is looked at once only; a loop that has nothing to do is passed over.
        // A counter without a type grows with the number, one with a type does not.
        Assert.Equal(["40001 Long"], Do("For i = 1 To 40000\nNext\nMsgBox i & \" \" & TypeName(i)"));
        Assert.Equal(6, VbaTry.Fails(Us(), "Dim i As Integer\nFor i = 32000 To 32767\nNext").Args[0]);
        Assert.Equal(["3", "1"], Do("Dim i, n, k\nn = 3\nFor i = 1 To n\nn = 10: k = k + 1\nNext\nMsgBox k\nFor i = 1 To 0\nk = 100\nNext\nMsgBox i"));
        // 0.1 and so on, as many times as in Excel.
        Assert.Equal(["10"], Do("Dim x As Double, n\nFor x = 0.1 To 1 Step 0.1\nn = n + 1\nNext\nMsgBox n"));
    }

    [Fact]
    public void ConditionsChoose()
    {
        Assert.Equal(["c", "x", "nem", "igen", "igen2"], Do("""
            Dim n: n = 3
            If n = 1 Then
                MsgBox "a"
            ElseIf n = 2 Then
                MsgBox "b"
            Else
                MsgBox "c"
            End If
            If n = 3 Then MsgBox "x" Else MsgBox "y"
            If n = 4 Then MsgBox "igen" Else MsgBox "nem"
            If n = 3 Then MsgBox "igen": MsgBox "igen2"
            If n = 4 Then MsgBox "egy": MsgBox "kettő"
            """));
        Assert.Equal(["kicsi", "2-4", "sok", "10", "b", "más"], Do("""
            Dim i
            For Each i In Array(1, 3, 7, 10)
                Select Case i
                    Case 1: MsgBox "kicsi"
                    Case 2 To 4
                        MsgBox "2-4"
                    Case Is > 9, 100
                        MsgBox i
                    Case Else
                        MsgBox "sok"
                End Select
            Next
            Select Case "b"
                Case "a", "c": MsgBox "ac"
                Case "b": MsgBox "b"
            End Select
            Select Case True
                Case 1 > 2: MsgBox "hiba"
                Case Else: MsgBox "más"
            End Select
            """));
        // What is not known is not true.
        Assert.Equal(["nem"], Do("If Null Then MsgBox \"igen\" Else MsgBox \"nem\""));
    }

    [Fact]
    public void ProceduresCallEachOther()
    {
        Assert.Equal(["120", "6", "5 5", "10", "a-b-3", "7 1", "x", "1 2 3 "], Do("""
            Sub Fő()
                Dim a As Long, b As Long
                MsgBox Faktor(5)
                a = 5: b = 5
                Növel a
                MsgBox a
                a = 5
                Növel (a)
                NemNövel b
                MsgBox a & " " & b
                Call Növel(a): Call Növel(a): Call Növel(a): Call Növel(a): Call Növel(a)
                MsgBox a
                MsgBox Össze("a", "b", 3)
                MsgBox Alap(7) & " " & Alap(, 1)
                MsgBox Alap(másik:=0, első:="x")
                Dim t(2) As Integer
                Tölt t
                MsgBox t(0) & " " & t(1) & " " & t(2) & " "
            End Sub
            Function Faktor(ByVal n As Long) As Long
                If n <= 1 Then
                    Faktor = 1
                    Exit Function
                End If
                Faktor = n * Faktor(n - 1)
            End Function
            Private Sub Növel(x As Long)
                x = x + 1
            End Sub
            Private Sub NemNövel(ByVal x As Long)
                x = x + 1
            End Sub
            Function Össze(ParamArray mind()) As String
                Össze = Join(mind, "-")
            End Function
            Function Alap(Optional első, Optional másik As Integer = 5)
                If IsMissing(első) Then Alap = másik Else Alap = első
            End Function
            Sub Tölt(t() As Integer)
                Dim i
                For i = LBound(t) To UBound(t): t(i) = i + 1: Next
            End Sub
            """));
        // Variables of the module, constants, lists of numbers.
        Assert.Equal(["3", "20", "6.28", "2"], Do("""
            Option Explicit
            Private számláló As Long
            Const Kétszer = 2, Pi As Double = 3.14
            Enum Színek
                Piros = 1
                Zöld
                Kék = Zöld * 10
            End Enum
            Sub Fő()
                számláló = 0
                Call Lép: Lép: Lép
                MsgBox számláló
                MsgBox Kék
                MsgBox Kétszer * Pi
                Dim s As Színek
                s = Színek.Zöld
                MsgBox s
            End Sub
            Sub Lép()
                számláló = számláló + 1
            End Sub
            """));
    }

    [Fact]
    public void ErrorsCanBeDealtWith()
    {
        Assert.Equal(["11: Division by zero", "0", "itt", "9 hiba", "újra 2", "kívül 13"], Do("""
            Sub Fő()
                Dim n, x
                On Error Resume Next
                x = 1 / 0
                MsgBox Err.Number & ": " & Err.Description
                Err.Clear
                MsgBox Err.Number
                On Error GoTo Hiba
                x = Split("a", ",")(5)
                MsgBox "itt"
                n = 0
                On Error GoTo Újra
                x = 1 / n
                MsgBox "újra " & n
                On Error GoTo Kívül
                Belül
                Exit Sub
            Hiba:
                MsgBox "itt"
                MsgBox Err.Number & " hiba"
                n = 0
                On Error GoTo Újra
                Resume Tovább
            Tovább:
                x = 1 / n
                MsgBox "újra " & n
                On Error GoTo Kívül
                Belül
                Exit Sub
            Újra:
                n = 2
                Resume
            Kívül:
                MsgBox "kívül " & Err.Number
            End Sub
            Sub Belül()
                Dim i As Integer
                i = "szöveg"
                MsgBox "sosem"
            End Sub
            """));
        // An error in the part that deals with one is not caught by it again.
        Assert.Equal(6, VbaTry.Fails(Us(), "On Error GoTo H\nx = 1 / 0\nExit Sub\nH:\nx = 32767 + 1").Args[0]);
        // After "On Error GoTo 0" they stop it as before.
        Assert.Equal(11, VbaTry.Fails(Us(), "On Error Resume Next\nx = 1 / 0\nOn Error GoTo 0\nx = 1 / 0").Args[0]);
        // A condition that fails is passed over like any other statement: into the block, as in Excel.
        Assert.Equal(["benn"], Do("On Error Resume Next\nIf 1 / 0 = 1 Then\nMsgBox \"benn\"\nEnd If"));
        // GoTo and labels, with names or numbers.
        Assert.Equal(["3"], Do("n = 0\nVissza:\nn = n + 1\nIf n < 3 Then GoTo Vissza\nGoTo 10\nn = 99\n10 MsgBox n"));
    }

    [Fact]
    public void ArraysHoldWhatIsPutIntoThem()
    {
        Assert.Equal(["1 3 6", "0-9", "5 0", "a b", "2", "1", "3 1", "7", "0", "Empty"], Do("""
            Dim a(1 To 3) As Long, b(), c() As Integer, d(1 To 2, 1 To 3) As String, i, v
            For i = 1 To 3: a(i) = i * (i + 1) / 2: Next
            MsgBox a(1) & " " & a(2) & " " & a(3)
            ReDim c(9)
            MsgBox LBound(c) & "-" & UBound(c)
            c(3) = 5
            ReDim Preserve c(12)
            MsgBox c(3) & " " & c(12)
            d(1, 3) = "a": d(2, 1) = "b"
            MsgBox d(1, 3) & " " & d(2, 1)
            MsgBox UBound(d)
            MsgBox LBound(d, 2)
            v = Array(1, 2, 3)
            b = v
            b(0) = 3
            MsgBox b(0) & " " & v(0)
            v = Array(Array(1, 7), 2)
            MsgBox v(0)(1)
            Erase a
            MsgBox a(2)
            Dim üres(2)
            MsgBox TypeName(üres(1))
            """));
        // An array is a value: changing the copy leaves the first one alone, whatever it was taken out of.
        Assert.Equal(["1 9", "1", "1 5"], Do("""
            Dim a, b, c As New Collection, k(1)
            a = Array(1, 2)
            k(0) = a
            b = k(0)
            b(0) = 9
            MsgBox k(0)(0) & " " & b(0)
            c.Add a
            b = c(1)
            b(0) = 9
            MsgBox c(1)(0)
            b = a
            k(1) = b
            b(0) = 5
            MsgBox k(1)(0) & " " & b(0)
            """));
        Assert.Equal(["6"], Do("Dim x, s\nFor Each x In Array(1, 2, 3)\ns = s + x\nNext\nMsgBox s"));
        // Also when it comes back out of a function that only passes it on, out of a loop, or goes into another one.
        Assert.Equal(["1 1 1 1 1 1"], Do("""
            Dim a, b, c, d, e, f, x
            a = Array(1, 2)
            b = IIf(True, a, 0): b(0) = 9
            c = Choose(1, a): c(0) = 9
            d = Switch(True, a): d(0) = 9
            e = CVar(a): e(0) = 9
            f = Array(a, 5): f(0)(0) = 9
            g = Array(a)
            For Each x In g
                x(0) = 9
            Next
            MsgBox a(0) & " " & g(0)(0) & " " & Array(a)(0)(0) & " " & VBA.Array(a)(0)(0) & " " & a(0) & " " & a(0)
            """));
        // Option Base counts for Array as well, but not when it is said whose it is, and not for Split.
        Assert.Equal(["1 0 0 1", "b"], Do("Option Base 1\nSub A()\nv = Array(5, 6)\nMsgBox LBound(v) & \" \" & LBound(VBA.Array(5, 6)) & \" \" & LBound(Split(\"a b\")) & \" \" & LBound(Array(Array(1))(1))\nMsgBox Array(\"a\", \"b\")(2)\nEnd Sub"));
        Assert.Equal(["1"], Do("Option Base 1\nSub A()\nDim x(5)\nMsgBox LBound(x)\nEnd Sub"));
    }

    /// <summary>The numbers of letters are those of Windows for the language of the workbook, as in Excel; capital letters count as the module says.</summary>
    [Fact]
    public void LettersHaveTheirNumbers()
    {
        var hu = new Calc("hu-HU");
        Assert.Equal(["őűŐŰ€", "245 251 128 63 228", "őőő", "őű", "337"], VbaTry.Do(hu, """
            Const KÉT = Chr(245) & Chr(251)
            MsgBox Chr(245) & Chr(251) & Chr(213) & Chr(219) & Chr(128)
            MsgBox Asc("ő") & " " & Asc("ű") & " " & Asc("€") & " " & Asc(ChrW(26085)) & " " & Asc("ä")
            MsgBox String(3, 245)
            MsgBox KÉT
            MsgBox AscW("ő")
            """));
        // A letter of two signs is found as well as each of them.
        Assert.Equal(["1 1 2", "0 1 4", "kutya", "x-x-", "3", "2"], VbaTry.Do(hu, """
            MsgBox InStr(1, "Csak", "c", vbTextCompare) & " " & InStr(1, "csak", "CS", vbTextCompare) & " " & InStr("xÁá", "Á")
            MsgBox InStr("Alma", "a" & "l") & " " & InStr(1, "ÁLMA", "álma", vbTextCompare) & " " & InStrRev("ALMa", "a")
            MsgBox Replace("KUTYA", "KUTYA", "kutya", , , vbTextCompare)
            MsgBox Replace("aAbB", "ab", "x-x-", , , vbTextCompare) & ""
            MsgBox UBound(Split("aXbxcXd", "x", , vbTextCompare))
            MsgBox UBound(Filter(Array("Alma", "ALMOS", "körte", "almafa"), "alm", True, vbTextCompare))
            """.Replace("\"aAbB\"", "\"AB\"")));
        Assert.Equal(["1 0 True", "1 2"], VbaTry.Do(hu, "Option Compare Text\nSub A()\nMsgBox InStr(\"ALMA\", \"a\") & \" \" & StrComp(\"alma\", \"ALMA\") & \" \" & (\"a\" = \"A\")\nMsgBox InStr(1, \"xa\", \"X\") & \" \" & InStr(1, \"xA\", \"A\", vbBinaryCompare)\nEnd Sub"));
        // A sign nobody sees counts as one: nothing is lost, and nothing goes wrong.
        Assert.Equal(["a" + (char)0xAD + "b|3"], VbaTry.Do(hu, "MsgBox Replace(\"a\" & ChrW(173) & \"b\", \"\" & ChrW(173) & ChrW(173), \"\", , , vbTextCompare) & \"|\" & Len(Replace(\"a\" & ChrW(173) & \"bc\", ChrW(173), \"\", , , vbTextCompare))"));
    }

    /// <summary>Looking for long texts finds the same as looking for them slowly.</summary>
    [Fact]
    public void LongTextsAreFoundWhereTheyAre()
    {
        var random = new Random(3);
        for (var round = 0; round < 3000; round++)
        {
            string Letters(int n) => string.Concat(Enumerable.Range(0, n).Select(_ => random.Next(12) == 0 ? 'b' : 'a'));
            var what = Letters(random.Next(1, 150));
            var text = Letters(random.Next(400)) + (random.Next(2) == 0 ? what : "") + Letters(random.Next(200)) + (random.Next(3) == 0 ? what + what[..^1] : "");
            var from = random.Next(text.Length + 1);
            var search = new VbaSearch(text, what, null);
            Assert.Equal(text.IndexOf(what, from, StringComparison.Ordinal), search.Next(from));
            Assert.Equal(text.LastIndexOf(what, StringComparison.Ordinal), search.Last());
            Assert.Equal(text.IndexOf(what, from, StringComparison.Ordinal), new VbaSearch(text.ToUpperInvariant(), what, CultureInfo.InvariantCulture).Next(from));
        }
    }

    [Fact]
    public void VariablesOfOtherModulesCanBeChanged()
    {
        var c = Us();
        var project = VbaTry.Project("Sub A()\nMásik.szám = 1\nNövel Másik.szám\nNövel Másik.szám\nMsgBox Másik.szám\nMásik.sor(2) = 5\nNövel Másik.sor(2)\nMsgBox Másik.sor(2)\nEnd Sub\nSub Növel(x As Long)\nx = x + 1\nEnd Sub", new Module("Másik", VbaModuleKind.Standard, "Public szám As Long\nPublic sor(3) As Long"));
        var said = new List<string>();
        VbaTry.Run(c, project, q =>
        {
            said.Add(q.Text);
            return null;
        }, macro: "A");
        Assert.Equal(["3", "6"], said);
        // Of another type than the one that is asked for: refused as in Excel, and not lost without a word.
        project = VbaTry.Project("Sub A()\nMásik.szám = 1\nNövel Másik.szám\nMsgBox Másik.szám\nEnd Sub\nSub Növel(x As Double)\nx = x + 1\nEnd Sub", new Module("Másik", VbaModuleKind.Standard, "Public szám As Long"));
        Assert.Equal("macro.vba.byRef", VbaTry.Read(c, project, "A").Problems.Single().Key);
    }

    [Fact]
    public void CollectionsKeepTheirOrder()
    {
        Assert.Equal(["3 b", "z a b c ", "3", "B"], Do("""
            Dim c As New Collection, x, t
            c.Add "a": c.Add "b", "kulcs": c.Add "c"
            MsgBox c.Count & " " & c("KULCS")
            c.Add "z", Before:=1
            For Each x In c: t = t & x & " ": Next
            MsgBox t
            c.Remove 1
            MsgBox c.Count
            Dim m As Collection
            Set m = New Collection
            m.Add Item:=Range("B2")
            MsgBox Split(m(1).Address, "$")(1)
            """));
    }

    [Fact]
    public void QuestionsAreAnswered()
    {
        var c = Us();
        var asked = new List<VbaQuestion>();
        VbaTry.Run(c, VbaTry.Project("""
            Sub Kérdez()
                Dim v
                v = MsgBox("Folytassa?", vbYesNoCancel + vbQuestion + vbDefaultButton2, "Cím")
                Range("A1").Value = v
                v = InputBox("Név?", "Név", "Éva")
                Range("A2").Value = v
                v = InputBox("Név?")
                Range("A3").Value = (v = "")
                v = Application.InputBox("Szám?", Type:=1)
                Range("A4").Value = v * 2
                v = Application.InputBox("Szám?", Type:=1)
                Range("A5").Value = (VarType(v) = vbBoolean)
                MsgBox "Vége"
            End Sub
            """), q =>
        {
            asked.Add(q);
            return asked.Count switch { 1 => 7, 2 => "Anna", 4 => "2.5", _ => null };
        });
        Assert.Equal("7|Anna|TRUE|5|TRUE", string.Join("|", new[] { "A1", "A2", "A3", "A4", "A5" }.Select(a => c[a])));
        Assert.Equal(("Folytassa?", "Cím", 7, 32), (asked[0].Text, asked[0].Title, asked[0].Chosen, asked[0].Mark));
        Assert.Equal([6, 7, 2], asked[0].Buttons);
        Assert.Equal("Éva", asked[1].Initial);
        Assert.True(asked[3].WantsNumber);
        Assert.Equal([1], asked[5].Buttons);
        // All of it is one step.
        c.Book.History.Undo();
        Assert.Equal("", c["A1"] + c["A5"]);
        Assert.False(c.Book.History.CanUndo);
    }

    /// <summary>A number has to be a number; and nothing else can be answered than what was asked.</summary>
    [Fact]
    public void OnlyWhatWasAskedIsTaken()
    {
        var c = Us();
        var program = VbaTry.Read(c, VbaTry.Project("Sub A()\nx = Application.InputBox(\"?\", Type:=1)\nIf MsgBox(\"?\", vbYesNo) = vbNo Then Range(\"A1\") = x\nEnd Sub"));
        var r = new VbaRunner(c.Ed, program, c.S, [Calc.Range("A1")]);
        Assert.True(r.Work(TimeSpan.FromSeconds(1)));
        Assert.Throws<InvalidOperationException>(() => r.Work(TimeSpan.FromSeconds(1)));
        Assert.Throws<InvalidOperationException>(() => r.Answer(1));
        Assert.False(r.Answer("kettő"));
        Assert.NotNull(r.Question);
        Assert.True(r.Answer("2"));
        Assert.True(r.Work(TimeSpan.FromSeconds(1)));
        Assert.Throws<InvalidOperationException>(() => r.Answer(2));
        r.Answer(7);
        Assert.False(r.Work(TimeSpan.FromSeconds(1)));
        Assert.True(r.Finish());
        Assert.Equal("2", c["A1"]);
        // Stopped in the middle of a question: as if it had never begun.
        r = new VbaRunner(c.Ed, VbaTry.Read(c, VbaTry.Project("Sub A()\nRange(\"A1\") = 5\nMsgBox \"?\"\nEnd Sub")), c.S, [Calc.Range("A1")]);
        Assert.True(r.Work(TimeSpan.FromSeconds(1)));
        r.Cancel();
        Assert.Equal("2", c["A1"]);
        Assert.False(r.Work(TimeSpan.FromSeconds(1)));
    }

    /// <summary>It goes on where it was, however small the pieces are.</summary>
    [Fact]
    public void ItRunsInPieces()
    {
        var c = Us();
        var r = new VbaRunner(c.Ed, VbaTry.Read(c, VbaTry.Project("Sub A()\nFor i = 1 To 200\nCells(i, 1) = i\nNext\nEnd Sub")), c.S, [Calc.Range("A1")]);
        var pieces = 0;
        while (r.Work(TimeSpan.Zero))
        {
            pieces++;
        }
        Assert.True(r.Finish());
        Assert.True(pieces > 200, pieces.ToString(CultureInfo.InvariantCulture));
        Assert.Equal("200", c["A200"]);
        c.Book.History.Undo();
        Assert.Equal("", c["A1"]);
    }

    [Fact]
    public void ThereAreLimits()
    {
        var c = Us("1|2");
        Assert.Equal("macro.stop.time", VbaTry.Fails(c, "Range(\"A1\") = 9\nDo\nLoop", new MacroLimits { Time = TimeSpan.FromSeconds(1) }).Key);
        Assert.Equal("macro.stop.steps", VbaTry.Fails(c, "Do\nx = x + 1\nLoop", new MacroLimits { Steps = 10_000 }).Key);
        Assert.Equal("macro.stop.changes", VbaTry.Fails(c, "For i = 1 To 5000\nCells(i, 5) = i\nNext", new MacroLimits { Changes = 1000 }).Key);
        Assert.Equal("macro.stop.memory", VbaTry.Fails(c, "Dim k As New Collection\ns = String(1000000, \"x\")\nDo\nk.Add s & k.Count\nLoop", new MacroLimits { Bytes = 100_000_000 }).Key);
        // Something that calls itself without end.
        Assert.Equal(28, VbaTry.Fails(c, "Sub A()\nB\nEnd Sub\nSub B()\nB\nEnd Sub").Args[0]);
        // A macro cannot catch what stops it.
        Assert.Equal("macro.stop.time", VbaTry.Fails(c, "On Error Resume Next\nDo\nx = 1 / 0\nLoop", new MacroLimits { Time = TimeSpan.FromSeconds(1) }).Key);
        // One single thing that would take for ever.
        Assert.Contains(VbaTry.Fails(c, "Range(\"C1:C3000\").Formula = \"=SUM(SEQUENCE(1000,1000)*ROW())\"\nx = Range(\"C3000\").Value", new MacroLimits { StepTime = TimeSpan.FromSeconds(1), Time = TimeSpan.FromSeconds(3) }).Key, new[] { "macro.stop.time", "macro.stop.stepTime" });
        Assert.Equal("1|2", c["A1"] + "|" + c["B1"]);
        // Too large at once: an error of the macro, not of the program.
        Assert.Equal("macro.vba.size", VbaTry.Refused(c, "Dim a(1 To 100000, 1 To 100000)")[0].Key);
        Assert.Contains(VbaTry.Fails(c, "n = 100000\nReDim a(n, n)").Args[0], new object[] { 7, 9 });
    }
}
