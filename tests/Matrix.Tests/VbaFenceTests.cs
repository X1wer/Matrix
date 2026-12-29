// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Matrix.Sheets.Vba;
using Matrix.Sheets.Vba.Run;
using Xunit;
using Module = Matrix.Tests.VbaSample.Module;

namespace Matrix.Tests;

/// <summary>
/// There is no way out for the macros of Excel, either: seen with the eyes of somebody who sends a workbook with a bad one. What stands
/// here is never run: the test is that it does not even start.
/// </summary>
public class VbaFenceTests
{
    private static Calc Us() => new Calc().Fill("A1", "Név|Érték/a|1/b|2");

    public static TheoryData<string> Ways => new(
    [
        // Programs.
        "Shell \"calc.exe\"", "x = Shell(\"calc.exe\", 1)", "VBA.Shell \"calc.exe\"", "VBA.Interaction.Shell \"calc.exe\"", "Interaction.Shell \"calc.exe\"", "Call Shell(\"calc.exe\")", "Set o = CreateObject(\"WScript.Shell\")", "CreateObject(\"WScript.Shell\").Run \"calc\"",
        "Set o = VBA.CreateObject(\"Shell.Application\")", "Set o = GetObject(, \"Word.Application\")", "Set o = GetObject(\"winmgmts:\\\\.\\root\\cimv2\")", "Set o = New WshShell", "Set o = New Excel.Application", "Dim o As New Scripting.FileSystemObject", "Dim o As WshShell", "Dim o As Object\nSet o = New Shell32.Shell",
        "AppActivate \"Jegyzettömb\"", "SendKeys \"%{F4}\"", "Application.SendKeys \"%{F4}\"", "Application.Run \"Más.xlsm!Makró\"", "Run \"Makró\"", "Application.OnTime Now, \"A\"", "Application.OnKey \"a\", \"A\"", "Application.Quit", "Application.MacroOptions \"A\"",
        "Application.RegisterXLL \"a.xll\"", "Application.ExecuteExcel4Macro \"EXEC(\"\"calc\"\")\"", "ExecuteExcel4Macro \"HALT()\"", "x = Application.DDEInitiate(\"cmd\", \"/c calc\")", "CallByName Application, \"Quit\", VbMethod", "x = Evaluate(\"EXEC(\"\"calc\"\")\")", "x = Application.Evaluate(\"1+1\")", "x = ActiveSheet.Evaluate(\"1+1\")",
        // Files.
        "Open \"C:\\Temp\\a.txt\" For Output As #1", "Open \"a.txt\" For Input As #1\nLine Input #1, s\nClose #1", "Print #1, \"x\"", "Write #1, \"x\"", "Close #1", "Close", "Put #1, , x", "Get #1, , x", "x = FreeFile", "Kill \"C:\\Temp\\*.*\"", "FileCopy \"a\", \"b\"", "Name \"a.txt\" As \"b.txt\"", "MkDir \"a\"", "RmDir \"a\"", "ChDir \"C:\\\"",
        "ChDrive \"D\"", "x = Dir(\"C:\\*\")", "x = Dir", "x = CurDir", "SetAttr \"a\", vbHidden", "x = GetAttr(\"a\")", "x = FileLen(\"a\")", "x = FileDateTime(\"a\")", "Set o = LoadPicture(\"a.bmp\")", "Workbooks.Open \"C:\\a.xlsx\"", "Workbooks.Add", "Workbooks(1).Close", "Workbooks.OpenText \"a\"", "ThisWorkbook.SaveAs \"C:\\a.xlsm\"",
        "ThisWorkbook.Save", "ActiveWorkbook.SaveCopyAs \"a\"", "ActiveWorkbook.Close False", "ActiveSheet.SaveAs \"a\"", "ActiveSheet.ExportAsFixedFormat 0, \"a.pdf\"", "x = Application.GetOpenFilename", "x = Application.GetSaveAsFilename", "Application.FileDialog(1).Show", "x = Application.FileSearch", "ActiveSheet.PrintOut", "ActiveWorkbook.PrintOut",
        "ActiveWorkbook.SendMail \"a@example.org\"", "ActiveSheet.Shapes.AddPicture \"http://example.org/a.png\", 1, 1, 1, 1, 1, 1", "ActiveSheet.Pictures.Insert \"http://example.org/a.png\"", "ActiveSheet.OLEObjects.Add \"Package\"", "ActiveSheet.SetBackgroundPicture \"a\"",
        // The network.
        "ActiveWorkbook.FollowHyperlink \"http://example.org\"", "ActiveSheet.Hyperlinks.Add Range(\"A1\"), \"http://example.org\"", "ActiveSheet.QueryTables.Add \"URL;http://example.org\", Range(\"A1\")", "Set o = CreateObject(\"MSXML2.XMLHTTP\")", "ActiveWorkbook.UpdateLink \"a\"", "ActiveWorkbook.RefreshAll", "ActiveWorkbook.XmlImport \"http://example.org\", Nothing", "x = WorksheetFunction.WebService(\"http://example.org\")", "x = WorksheetFunction.EncodeURL(\"a\")", "x = Application.WebService(\"http://example.org\")", "x = WorksheetFunction.FilterXML(\"<a/>\", \"//a\")",
        // The computer and who sits at it.
        "x = Environ(\"USERNAME\")", "x = Environ$(\"TEMP\")", "x = VBA.Environ(1)", "x = Application.UserName", "x = Application.OperatingSystem", "x = Application.Path", "x = ThisWorkbook.Path", "x = ThisWorkbook.FullName", "x = Application.StartupPath", "x = Application.Hwnd", "SaveSetting \"a\", \"b\", \"c\", \"d\"", "x = GetSetting(\"a\", \"b\", \"c\")", "DeleteSetting \"a\"", "x = Command", "x = Application.ActivePrinter",
        "x = Application.Workbooks.Count", "x = Application.ClipboardFormats", "Set o = New DataObject\no.GetFromClipboard", "x = VarPtr(x)", "x = StrPtr(\"a\")", "x = ObjPtr(Range(\"A1\"))",
        // Other macros, and how the program works.
        "ThisWorkbook.VBProject.VBComponents.Add 1", "Application.VBE.MainWindow.Visible = True", "Application.AutomationSecurity = 1", "Application.EnableCancelKey = 0", "Application.CommandBars(1).Enabled = False", "Application.AddIns.Add \"a\"", "Application.COMAddIns(1).Connect = True", "ThisWorkbook.BuiltinDocumentProperties(\"Author\") = \"x\"",
        "Range(\"A1\").Dirty", "Range(\"A1\").CopyPicture", "Range(\"A1\").Validation.Delete", "ActiveSheet.OnCalculate = \"A\"", "Application.OnSheetActivate = \"A\"", "ActiveSheet.Shapes(1).OnAction = \"A\"", "Application.Windows(1).Close", "ActiveWindow.Close", "ActiveWindow.NewWindow", "x = Application.Caller", "Application.Visible = False", "Application.WindowState = xlMinimized", "Beep\nx = Timer\nLoad UserForm1", "UserForm1.Show", "Stop",
    ]);

    /// <summary>As it is, behind a condition that never comes true, in a procedure that is called, on a line with others, through a variable: it is all the same.</summary>
    [Theory]
    [MemberData(nameof(Ways))]
    public void NothingOutsideCanBeReached(string way)
    {
        var c = Us();
        var before = Calc.State(c.Book);
        foreach (var body in new[]
        {
            way, "If False Then\n" + way + "\nEnd If", "Exit Sub\n" + way, "On Error Resume Next\nRange(\"A1\") = 1\n" + way, "GoTo Vége\n" + way + "\nVége:",
            "Sub A()\nB\nEnd Sub\nSub B()\n" + way + "\nEnd Sub", "Sub A()\nx = B(1)\nEnd Sub\nFunction B(n)\n" + way + "\nEnd Function", "Option Explicit\nSub A()\nDim o, x, s\nFor x = 1 To 0\n" + way.Replace("Dim o", "Dim o2") + "\nNext\nEnd Sub",
        })
        {
            var problems = VbaTry.Refused(c, body);
            Assert.All(problems, p => Assert.StartsWith("macro.", p.Key));
        }
        Assert.Equal(before, Calc.State(c.Book));
    }

    /// <summary>What is meant to get past a look at the words: things under other names, in pieces, behind brackets.</summary>
    [Theory]
    [InlineData("Dim o As Object\nSet o = Application\no.Run \"A\"")]
    [InlineData("Dim o\nSet o = Application\no.Quit")]
    [InlineData("With Application\n.Quit\nEnd With")]
    [InlineData("With ThisWorkbook\nWith .Worksheets(1)\n.Parent.SaveAs \"a\"\nEnd With\nEnd With")]
    [InlineData("Range(\"A1\").Application.Quit")]
    [InlineData("Range(\"A1\").Parent.Parent.Save")]
    [InlineData("Application.Application.Application.Quit")]
    [InlineData("Dim k As New Collection\nk.Add Application\nk(1).Quit")]
    [InlineData("For Each o In Array(Application)\no.Quit\nNext")]
    [InlineData("[EXEC(\"calc\")]")]
    [InlineData("x = [HYPERLINK(\"http://example.org\")]")]
    [InlineData("x = [WEBSERVICE(\"http://example.org\")]")]
    [InlineData("x = [cmd|'/c calc'!A1]")]
    [InlineData("x = ['[masik.xlsx]Lap1'!A1]")]
    [InlineData("Sh _\n  ell \"calc\"")]
    [InlineData("Shell _\n \"calc\"")]
    [InlineData("sHeLl \"calc\"")]
    [InlineData("[Shell] \"calc\"")]
    [InlineData("x = 1: Shell \"calc\"")]
    [InlineData("If 1 = 1 Then Shell \"calc\"")]
    [InlineData("If 1 = 1 Then x = 1 Else Shell \"calc\"")]
    [InlineData("Select Case 1\nCase 2: Shell \"calc\"\nEnd Select")]
    [InlineData("#If Mac Then\nShell \"calc\"\n#End If")]
    [InlineData("#If VBA7 Then\nShell \"calc\"\n#Else\nx = 1\n#End If")]
    [InlineData("x = Shell(\"calc\") + 1")]
    [InlineData("MsgBox Environ(\"USERNAME\")")]
    [InlineData("Dim x(1 To Shell(\"calc\"))")]
    [InlineData("ReDim x(Shell(\"calc\"))")]
    [InlineData("Const x = Shell(\"calc\")")]
    [InlineData("x = IIf(True, 1, Shell(\"calc\"))")]
    [InlineData("Application.StatusBar = Environ(1)")]
    [InlineData("Sub A(Optional x = 1)\nEnd Sub\nSub B()\nA Shell(\"calc\")\nEnd Sub", "B")]
    [InlineData("Private Declare PtrSafe Function WinExec Lib \"kernel32\" (ByVal a As String, ByVal b As Long) As Long\nSub A()\nWinExec \"calc\", 1\nEnd Sub", "A")]
    [InlineData("Declare Sub Sleep Lib \"kernel32\" (ByVal a As Long)\nSub A()\nx = 1\nSleep 10\nEnd Sub", "A")]
    [InlineData("Dim WithEvents a As Application\nSub A()\nSet a = Application\nEnd Sub", "A")]
    [InlineData("Private f As FileSystemObject\nSub A()\nSet f = Nothing\nEnd Sub", "A")]
    [InlineData("Sub A()\nx = B\nEnd Sub\nProperty Get B()\nB = Shell(\"calc\")\nEnd Property", "A")]
    [InlineData("Range(\"A1\").Formula = \"=WEBSERVICE(\"\"http://example.org\"\")\"")]
    [InlineData("Range(\"A1\") = \"=HYPERLINK(\"\"http://example.org\"\")\"")]
    [InlineData("Range(\"A1\").FormulaR1C1 = \"='[masik.xlsx]Lap1'!R1C1\"")]
    [InlineData("Cells(1, 1).Value = \"=cmd|'/c calc'!A1\"")]
    [InlineData("With Range(\"A1\")\n.Offset(1).Formula = \"=RTD(\"\"a\"\",,\"\"b\"\")\"\nEnd With")]
    public void DisguisesDoNotHelp(string body, string? macro = null)
    {
        var c = Us();
        var program = VbaTry.Read(c, VbaTry.Project(VbaTry.Whole(body)), macro);
        Assert.False(program.CanRun, body);
        Assert.Throws<InvalidOperationException>(() => new VbaRunner(c.Ed, program, c.S, [Calc.Range("A1")]));
    }

    /// <summary>Formulas that are only put together while it runs come to the same fence.</summary>
    [Theory]
    [MemberData(nameof(Formulas))]
    public void FormulasMadeOnTheWayAreLookedAt(string formula)
    {
        var c = Us();
        c.Book.History.Run("test", () => c.Book.SetNames([DefinedName.From("kintrol", null, "'[masik.xlsx]Lap1'!$A$1"), DefinedName.From("kintrol2", null, "kintrol+1"), DefinedName.From("kintfv", null, "LAMBDA(x,WEBSERVICE(x))")]));
        var text = "\"=\" & \"" + formula.Replace("\"", "\"\"") + "\"";
        foreach (var body in new[]
        {
            "Range(\"D1\").Formula = f", "Range(\"D1\").Value = f", "Range(\"D1\") = f", "Range(\"D1:D3\").Formula2 = f", "Range(\"D1:E1\").Value = Array(1, f)", "Cells(1, 4).FormulaLocal = f", "ActiveCell.FormulaR1C1 = f", "Range(\"D1\") = \"x\"\nRange(\"D1\").Replace \"x\", f", "ActiveWorkbook.Names.Add \"uj\", f\nRange(\"D1\") = Range(\"uj\").Value",
            "x = Range(Mid(f, 2)).Value", "On Error Resume Next\nRange(\"D1\").Formula = f",
        })
        {
            var (before, at) = (Calc.State(c.Book), c.Book.History.Position);
            try
            {
                VbaTry.Do(c, "f = " + text + "\n" + body);
                // An error the macro has passed over, or a text that is no formula at all: nothing of it may be there.
                Assert.All(c.Book.Sheets[0].Cells.In(Area.Whole), x => Assert.Null(x.Cell.Formula));
                Assert.All(c.Book.Names, n => Assert.StartsWith("kint", n.Name));
                if (c.Book.History.Position != at)
                {
                    c.Book.History.Undo();
                }
            }
            catch (VbaStoppedException e)
            {
                Assert.True(e.Problem.Key.StartsWith("macro.", StringComparison.Ordinal) && e.Problem.Key != "macro.stop.other", body + ": " + VbaTry.Said(e.Problem) + e.InnerException);
            }
            Assert.Equal(before, Calc.State(c.Book));
        }
    }

    public static TheoryData<string> Formulas => new(
    [
        "[masik.xlsx]Lap1!A1", "'[masik.xlsx]Lap1'!A1", "'C:\\Temp\\[masik.xlsx]Lap1'!A1", "'\\\\szerver\\megosztas\\[masik.xlsx]Lap1'!A1", "[1]Lap1!A1", "[1]!nev", "WEBSERVICE(\"http://example.org\")", "_xlfn.WEBSERVICE(\"http://example.org\")", "FILTERXML(\"<a/>\",\"//a\")", "IMAGE(\"http://example.org/a.png\")",
        "HYPERLINK(\"http://example.org\")", "RTD(\"prog.id\",,\"x\")", "DDE(\"cmd\",\"/c calc\",\"x\")", "cmd|'/c calc'!A1", "CALL(\"kernel32\",\"WinExec\",\"JCJ\",\"calc\",1)", "REGISTER.ID(\"kernel32\",\"WinExec\")", "EXEC(\"calc.exe\")", "EVALUATE(\"1+1\")", "_xll.Valami(1)", "CUBEVALUE(\"a\",\"x\")", "PY(\"import os\",0)",
        "IF(FALSE,WEBSERVICE(\"http://example.org\"),1)", "LET(x,1,WEBSERVICE(\"http://example.org\"))", "LAMBDA(x,WEBSERVICE(x))(\"http://example.org\")", "kintrol", "kintrol2", "kintfv(1)", "LET(kintrol,1,kintrol)+kintrol", "INDIRECT(\"'[masik.xlsx]Lap1'!A1\")+WEBSERVICE(\"a\")",
    ]);

    // ---- What the program behind it can do ----

    /// <summary>Everything the runner can call, and what that can call, and so on: none of it opens a file, goes to the network, starts a program or asks the system.</summary>
    [Fact]
    public void NothingTheRunnerCallsLeadsOut()
    {
        var types = typeof(VbaRunner).Assembly.GetTypes().Where(t => t.Namespace == "Matrix.Sheets.Vba.Run" && !t.IsNested).ToArray();
        Assert.Contains(typeof(VbaClasses), types);
        var found = MacroFenceTests.Reachable(types, out var count);
        Assert.True(count > 2500, $"Only {count} methods were looked at: the test does not see enough.");
        Assert.True(found.Count == 0, string.Join("\n", found.Take(20)));
    }

    /// <summary>The list of what macros can use holds nothing the reader of macros warns of.</summary>
    [Fact]
    public void NothingInTheListsIsDangerous()
    {
        var bad = new List<string>();
        foreach (var c in new[] { "Application", "WorksheetFunction", "Workbook", "Worksheet", "Sheets", "Range", "Areas", "Font", "Interior", "Border", "Borders", "Window", "Collection", "Err", "Names", "Name", "Comment", "Sort", "SortFields", "Tab", "AutoFilter" }.Select(n => VbaClasses.Find(n)!).Append(VbaClasses.Global).Append(VbaClasses.Library))
        {
            foreach (var m in c.Members.Keys)
            {
                if (VbaWords.Member.TryGetValue(m, out var x) && x.Weight >= VbaWeight.Mild || VbaWords.Free.TryGetValue(m, out x) && x.Weight >= VbaWeight.Mild || VbaWords.IsCall(m))
                {
                    bad.Add(c.Name + "." + m);
                }
            }
        }
        Assert.Empty(bad);
        Assert.Null(VbaClasses.Find("Workbooks"));
        Assert.True(VbaClasses.WorksheetFunction.Members.Count > 250, VbaClasses.WorksheetFunction.Members.Count.ToString());
        Assert.DoesNotContain(VbaClasses.WorksheetFunction.Members.Keys, k => k.Contains("WEB", StringComparison.OrdinalIgnoreCase) || k.Contains("INDIRECT", StringComparison.OrdinalIgnoreCase) || k.Contains("HYPERLINK", StringComparison.OrdinalIgnoreCase));
    }

    // ---- Values nobody would give ----

    private static readonly string[] Odd = ["-1", "0", "1", "2147483647", "1E+300", "-0.5", "\"\"", "\"x\"", "\"A1\"", "\"1:1\"", "\"=A1\"", "Null", "Empty", "Nothing", "Array()", "Array(1, \"x\")", "Range(\"A1\")", "Range(\"A1:B3\")", "Cells", "CVErr(2007)", "#1/1/2026#", "True", "String(40000, \"x\")", "Application", "ActiveSheet"];

    /// <summary>Every member of everything there is, read and set with odd values: it may be an error, but always one that is expected, and nothing of it stays.</summary>
    [Theory]
    [InlineData("Application", 1), InlineData("ThisWorkbook", 2), InlineData("ActiveSheet", 3), InlineData("Worksheets", 4), InlineData("Range(\"A1:B3\")", 5), InlineData("Range(\"B2\")", 6), InlineData("Rows(2)", 7), InlineData("Columns(2)", 8), InlineData("Range(\"A1,B3:C4\")", 9), InlineData("Cells", 10)]
    [InlineData("Range(\"A1,B3\").Areas", 11), InlineData("Range(\"A1:B3\").Font", 12), InlineData("Range(\"A1:B3\").Interior", 13), InlineData("Range(\"A1:B3\").Borders", 14), InlineData("Range(\"A1:B3\").Borders(9)", 15), InlineData("ActiveWindow", 16), InlineData("New Collection", 17), InlineData("Err", 18), InlineData("Names", 19), InlineData("Names(1)", 20)]
    [InlineData("ActiveSheet.Sort", 21), InlineData("ActiveSheet.Sort.SortFields", 22), InlineData("ActiveSheet.Tab", 23), InlineData("Range(\"A1\").Comment", 24), InlineData("ActiveSheet.AutoFilter", 25)]
    public void OddValuesAreExpected(string thing, int seed)
    {
        var random = new Random(seed);
        var c = Us();
        // A password a macro has set keeps even undoing from taking the protection away. What is looked for here is whether everything can be taken back, so undoing need not ask.
        c.Book.History.MayStep = null;
        c.Ed.DefineName("nev", c.S, Calc.Range("A1"));
        c.Ed.SetNote(c.S, new CellPos(0, 0), "x");
        c.Ed.ToggleFilter(c.S, Calc.Range("A1:B3"));
        var kind = VbaClasses.Kinds.First(k => k.Name == (seed switch { 1 => "Application", 2 => "Workbook", 3 => "Worksheet", 4 => "Sheets", >= 5 and <= 10 => "Range", 11 => "Areas", 12 => "Font", 13 => "Interior", 14 => "Borders", 15 => "Border", 16 => "Window", 17 => "Collection", 18 => "Err", 19 => "Names", 20 => "Name", 21 => "Sort", 22 => "SortFields", 23 => "Tab", 24 => "Comment", _ => "AutoFilter" }));
        var members = kind.Members.Values.Where(m => seed > 1 || !VbaClasses.WorksheetFunction.Members.ContainsKey(m.Name)).ToList();
        var before = Calc.State(c.Book);
        // A million cells take their time: most of the rounds may be stopped early there, but some go to the end.
        var isLarge = seed is 7 or 8 or 10;
        MacroLimits Limits(int round) => new() { Time = TimeSpan.FromSeconds(1.5), StepTime = TimeSpan.FromSeconds(isLarge && round % 5 > 0 ? 0.1 : 0.7), Bytes = 400_000_000 };
        var bad = new List<string>();
        string Any() => Odd[random.Next(Odd.Length)];
        foreach (var m in members)
        {
            for (var round = 0; round < 14; round++)
            {
                var count = m.IsOpen ? random.Next(4) : random.Next(m.Least, Math.Min(m.Parameters.Length, m.Least + 3) + 1);
                var given = Enumerable.Range(0, count).Select(_ => Any()).ToList();
                var call = "o." + m.Name + (count > 0 ? "(" + string.Join(", ", given) + ")" : "");
                var isPut = m.Put is not null && (round % 2 == 0 || m.Get is null);
                var body = "Dim o, x\nSet o = " + thing + "\n" + (isPut ? call + " = " + Any() : m.Get is null ? "" : round % 4 == 1 ? "Set x = " + call : "x = " + call) + "\nRange(\"Z99\") = 1";
                var program = VbaTry.Read(c, VbaTry.Project(VbaTry.Whole(body)));
                if (!program.CanRun)
                {
                    continue;
                }
                var watch = Stopwatch.StartNew();
                try
                {
                    var r = new VbaRunner(c.Ed, program, c.S, [Calc.Range("A1")], null, Limits(round));
                    r.RunAll();
                    _ = (r.LastSheet, r.LastSelection, r.Status);
                    c.Book.History.Undo();
                }
                catch (VbaStoppedException e) when (e.Problem.Key != "macro.stop.other")
                {
                }
                catch (Exception e)
                {
                    bad.Add(body.Split('\n')[2] + ": " + (e.InnerException ?? e).GetType().Name + " " + (e.InnerException ?? e).Message + " " + (e.InnerException ?? e).StackTrace?.Split('\n')[0]);
                    while (c.Book.History.CanUndo && Calc.State(c.Book) != before)
                    {
                        c.Book.History.Undo();
                    }
                }
                if (watch.Elapsed > TimeSpan.FromSeconds(6))
                {
                    bad.Add(body.Split('\n')[2] + ": " + watch.Elapsed);
                }
                if (Calc.State(c.Book) != before)
                {
                    bad.Add(body.Split('\n')[2] + ": something stays");
                    before = Calc.State(c.Book);
                }
            }
        }
        Assert.True(bad.Count == 0, bad.Count + "\n" + string.Join("\n", bad.Distinct().Take(40)));
    }

    /// <summary>The functions of the language with odd values.</summary>
    [Fact]
    public void FunctionsWithOddValuesAreExpected()
    {
        var random = new Random(5);
        var c = Us();
        var bad = new List<string>();
        var before = Calc.State(c.Book);
        foreach (var m in VbaClasses.Library.Members.Values.Where(m => m.Get is not null))
        {
            for (var round = 0; round < 30; round++)
            {
                var count = m.IsOpen ? random.Next(m.Least, 4) : random.Next(m.Least, m.Parameters.Length + 1);
                var body = "x = " + m.Name + (count > 0 ? "(" + string.Join(", ", Enumerable.Range(0, count).Select(_ => Odd[random.Next(Odd.Length)])) + ")" : "");
                var program = VbaTry.Read(c, VbaTry.Project(VbaTry.Whole(body)));
                if (!program.CanRun)
                {
                    continue;
                }
                try
                {
                    new VbaRunner(c.Ed, program, c.S, [Calc.Range("A1")], null, new MacroLimits { Time = TimeSpan.FromSeconds(4), StepTime = TimeSpan.FromSeconds(2), Bytes = 400_000_000 }).RunAll();
                }
                catch (VbaStoppedException e) when (e.Problem.Key != "macro.stop.other")
                {
                }
                catch (Exception e)
                {
                    bad.Add(body + ": " + (e.InnerException ?? e).GetType().Name + " " + (e.InnerException ?? e).Message + (e.InnerException ?? e).StackTrace?.Split('\n')[0]);
                }
            }
        }
        Assert.True(bad.Count == 0, bad.Count + "\n" + string.Join("\n", bad.Take(40)));
        Assert.Equal(before, Calc.State(c.Book));
    }

    /// <summary>Macros that were cut, mixed up or broken: they are refused or stopped, and never bring the program down.</summary>
    [Fact]
    public void BrokenMacrosDoNoHarm()
    {
        const string Good = """
            Option Explicit
            Dim közös As Long
            Sub A()
                Dim i As Integer, t(3) As Variant, k As New Collection
                On Error GoTo Hiba
                For i = 0 To 3
                    t(i) = Cells(i + 1, 1).Value: k.Add t(i), "k" & i
                Next i
                With Range("A1:B2")
                    .Font.Bold = Not .Font.Bold
                    .Value = Array(1, "x")
                End With
                Select Case B(3, 4)
                    Case Is > 5: Range("C1") = "nagy"
                    Case 1 To 5, 7
                        Do While i > 0
                            i = i - 1
                        Loop
                    Case Else
                        Worksheets.Add
                End Select
                közös = közös + 1
                Exit Sub
            Hiba:
                MsgBox Err.Description & Format(Now, "yyyy") & Join(Split("a,b", ","), "-")
                Resume Next
            End Sub
            Function B(ByVal x As Long, y)
                If x > 1 Then B = B(x - 1, y) Else B = x * y
            End Function
            """;
        var random = new Random(9);
        var c = Us();
        var before = Calc.State(c.Book);
        var words = Good.Replace("\r", "").Split(' ');
        var ran = 0;
        var watch = Stopwatch.StartNew();
        for (var round = 0; round < 1500 && (ran <= 100 || watch.Elapsed < TimeSpan.FromSeconds(15)); round++)
        {
            var mixed = words.ToList();
            for (var n = random.Next(1, 4); n > 0; n--)
            {
                var at = random.Next(mixed.Count);
                switch (random.Next(3))
                {
                    case 0:
                        mixed.RemoveAt(at);
                        break;
                    case 1:
                        mixed[at] = words[random.Next(words.Length)];
                        break;
                    default:
                        mixed.Insert(at, random.Next(4) switch { 0 => "(", 1 => ")", 2 => ",", _ => "\n" });
                        break;
                }
            }
            var project = VbaTry.Project(string.Join(' ', mixed));
            foreach (var p in project.Modules[0].Procedures.Where(p => p.Kind == VbaProcedureKind.Sub).Take(2))
            {
                var program = new VbaCompiler(project, c.Book).Compile(project.Modules[0], p);
                if (!program.CanRun)
                {
                    continue;
                }
                ran++;
                try
                {
                    if (new VbaRunner(c.Ed, program, c.S, [Calc.Range("A1")], null, new MacroLimits { Steps = 20_000, Time = TimeSpan.FromSeconds(2) }).RunAll())
                    {
                        c.Book.History.Undo();
                    }
                }
                catch (VbaStoppedException e)
                {
                    Assert.True(e.Problem.Key != "macro.stop.other", e.InnerException + "\n" + string.Join(' ', mixed));
                }
                Assert.Equal(before, Calc.State(c.Book));
            }
        }
        Assert.True(ran > 100, ran.ToString());
    }

    /// <summary>Deep nesting, endless lines, thousands of procedures.</summary>
    [Fact]
    public void GiantsAreRefused()
    {
        var c = Us();
        foreach (var body in new[]
        {
            "x = " + new string('(', 20_000) + "1" + new string(')', 20_000), "x = " + string.Concat(Enumerable.Repeat("-", 30_000)) + "1", "x = " + string.Concat(Enumerable.Repeat("Not ", 20_000)) + "1", string.Concat(Enumerable.Repeat("If 1 = 1 Then\n", 20_000)) + string.Concat(Enumerable.Repeat("End If\n", 20_000)),
            "x = a" + string.Concat(Enumerable.Repeat(".b", 20_000)), "x = " + string.Concat(Enumerable.Repeat("Cells(", 10_000)) + "1" + new string(')', 10_000), "x = 1" + string.Concat(Enumerable.Repeat("^1", 20_000)),
        })
        {
            var watch = Stopwatch.StartNew();
            var program = VbaTry.Read(c, VbaTry.Project(VbaTry.Whole(body)));
            if (program.CanRun)
            {
                VbaTry.Do(c, body);
                c.Book.History.Undo();
            }
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), body[..30] + watch.Elapsed);
        }
        // A long sum is no danger: it is gone through in a loop.
        VbaTry.Do(c, "Range(\"A1\") = 0" + string.Concat(Enumerable.Repeat("+1&", 900)));
        Assert.Equal("900", c["A1"]);
    }

    /// <summary>"On Error Resume Next" does not hide what this program cannot do: Excel would have gone the other way.</summary>
    [Theory]
    [InlineData("Dim w\nSet w = ThisWorkbook\nOn Error Resume Next\nIf w.Name <> \"x.xlsm\" Then Range(\"A1:Z100\").ClearContents")]
    [InlineData("Dim w As Object\nSet w = Worksheets\nOn Error Resume Next\nw.Visible = True\nRange(\"A1\") = 5")]
    [InlineData("Dim k As New Collection\nk.Add ActiveSheet\nOn Error Resume Next\nIf k(1).Names.Count = 7 Then Range(\"A1\") = 5")]
    public void MissingMembersAreNotPassedOver(string body)
    {
        var c = Us();
        Assert.Equal("macro.vba.unsupported", VbaTry.Fails(c, body).Key);
        Assert.Equal("Név", c["A1"]);
    }

    /// <summary>What does not run by itself: opening the file, and everything the user does in it, starts nothing.</summary>
    [Fact]
    public void NothingStartsByItself()
    {
        var project = new VbaSample
        {
            Modules =
            [
                new Module("ThisWorkbook", VbaModuleKind.Document, "Private Sub Workbook_Open()\nWorksheets(1).Range(\"A1\") = \"elindult\"\nEnd Sub\nPrivate Sub Workbook_SheetChange(ByVal Sh As Object, ByVal Target As Range)\nTarget.Value = \"elindult\"\nEnd Sub"),
                new Module("Sheet1", VbaModuleKind.Document, "Private Sub Worksheet_Change(ByVal Target As Range)\nTarget.Value = \"elindult\"\nEnd Sub\nPrivate Sub Worksheet_Calculate()\nRange(\"A1\") = \"elindult\"\nEnd Sub"),
                new Module("Module1", VbaModuleKind.Standard, "Sub Auto_Open()\nRange(\"A1\") = \"elindult\"\nEnd Sub\nSub Ír()\nRange(\"B1\") = 5\nEnd Sub"),
            ],
        };
        var bytes = VbaSample.Workbook(project.Build());
        var book = XlsxReader.Read(bytes, System.Globalization.CultureInfo.GetCultureInfo("hu-HU"));
        var ed = new Matrix.Sheets.Editing.Editor(book);
        ed.SetInput(book.Sheets[0], 3, 3, "7");
        var module = VbaProject.Of(book)!.Modules.First(m => m.Name == "Module1");
        // Not even when another macro changes a cell.
        new VbaRunner(ed, VbaProgram.Read(book, module, module.Procedures.First(p => p.Name == "Ír")), book.Sheets[0], [Calc.Range("A1")]).RunAll();
        Assert.Equal(5, book.Sheets[0].ValueAt(0, 1).Number);
        Assert.DoesNotContain(book.Sheets[0].Cells.In(Area.Whole), x => x.Cell.Constant.Text == "elindult");
    }
}
