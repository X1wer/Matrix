// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Matrix.Sheets.Vba;
using Matrix.Sheets.Vba.Run;
using Xunit;
using Module = Matrix.Tests.VbaSample.Module;

namespace Matrix.Tests;

/// <summary>A workbook with macros that start by themselves, as the window would treat it once the user has agreed.</summary>
internal sealed class SelfStarter
{
    public SelfStarter(string standard = "", string? sheet = null, string? book = null, string name = "Munka.xlsm", Module[]? others = null)
    {
        C = new Calc();
        C.S.Xml.AddFirst(new XElement(Sheet.Ns + "sheetPr", new XAttribute("codeName", "Munka1")));
        Name = name;
        List<Module> more = [.. others ?? []];
        if (sheet is not null)
        {
            more.Add(new Module("Munka1", VbaModuleKind.Document, sheet));
        }
        if (book is not null)
        {
            more.Add(new Module("ThisWorkbook", VbaModuleKind.Document, book));
        }
        Project = VbaTry.Project(standard, [.. more]);
        C.Ed.WhenTold = () => { };
    }

    public Calc C { get; }

    public string Name { get; }

    public VbaProject Project { get; }

    public VbaMemory Memory { get; } = new();

    public bool EventsAreOn { get; set; } = true;

    public List<string> Said { get; } = [];

    public Dictionary<string, (Calc Book, bool MayWrite)> Beside { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The workbooks that were asked for.</summary>
    public List<string> Wished { get; } = [];

    public VbaSelfStarts? Starts => VbaSelfStarts.Of(C.Book, Project, VbaReport.Of(Project));

    public VbaRunner Run(VbaProgram program, ToldCells? told = null, MacroLimits? limits = null, Func<VbaQuestion, object?>? answer = null)
    {
        Assert.True(program.CanRun, string.Join("; ", program.Problems.Select(VbaTry.Said)));
        var runner = new VbaRunner(C.Ed, program, C.S, [Calc.Range("A1")], null, limits, around: new VbaAround { Name = Name, Changed = told is null ? null : (told.Sheet, told.Areas), Memory = Memory, EventsAreOn = EventsAreOn });
        try
        {
            runner.RunAll(q =>
            {
                Said.Add(q.Text);
                return answer?.Invoke(q);
            }, give: (r, wish) =>
            {
                Wished.Add(wish.Name);
                if (Beside.TryGetValue(wish.Name, out var other))
                {
                    r.Give(other.Book.Ed, wish.Name, other.Book.S, [Calc.Range("A1")], other.MayWrite);
                }
                else
                {
                    r.HasNone();
                }
            });
        }
        finally
        {
            EventsAreOn = runner.EventsAreOn;
        }
        return runner;
    }

    /// <summary>A macro the user starts.</summary>
    public VbaRunner Run(string macro = "Proba", MacroLimits? limits = null)
    {
        var (module, procedure) = Project.Modules.SelectMany(m => m.Procedures.Select(p => (m, p))).First(x => x.p.Name == macro);
        return Run(Starts?.Read(module, procedure) ?? VbaTry.Read(C, Project, macro), null, limits);
    }

    /// <summary>What belongs to the opening of the file.</summary>
    public void Open()
    {
        foreach (var s in Starts!.Running.Where(s => s.Moment == VbaMoment.Opening).ToList())
        {
            Run(Starts!.Read(s));
        }
    }

    /// <summary>The user does something, and what is there for that starts.</summary>
    public void Do(Action<Editor> edit, MacroLimits? limits = null)
    {
        edit(C.Ed);
        foreach (var told in C.Ed.TakeTold())
        {
            foreach (var s in Starts!.Running.Where(s => s.Moment == VbaMoment.Change && (s.Sheet is null || s.Sheet == told.Sheet)).OrderBy(s => s.Sheet is null).ToList())
            {
                if (EventsAreOn)
                {
                    Run(Starts!.Read(s), told, limits);
                }
            }
        }
    }

    public void Type(string cell, string text) => Do(ed => ed.SetInput(C.S, Calc.Range(cell).Row1, Calc.Range(cell).Col1, text));
}

/// <summary>Macros that start by themselves, once the user has agreed. Which changes start them, and in which order, was measured in Excel (see also "events-*" in macros-by-excel.zip).</summary>
public class VbaStartTests
{
    private const string Tells = "Private Sub Worksheet_Change(ByVal Target As Range)\nMsgBox \"W \" & Target.Address(0, 0)\nEnd Sub";

    private static string Change(string body) => "Private Sub Worksheet_Change(ByVal Target As Range)\n" + body + "\nEnd Sub";

    [Fact]
    public void EachIsFoundWithItsMoment()
    {
        var s = new SelfStarter(
            "Sub Auto_Open()\nRange(\"A1\") = 1\nEnd Sub\nSub Auto_Close()\nEnd Sub\nSub Workbook_Open()\nEnd Sub\nSub Auto_Open_2()\nEnd Sub",
            Tells + "\nPrivate Sub Worksheet_SelectionChange(ByVal Target As Range)\nEnd Sub\nPrivate Sub Worksheet_Calculate()\nEnd Sub\nPrivate Sub Worksheet_Activate()\nEnd Sub\nPrivate Sub Worksheet_BeforeDoubleClick(ByVal Target As Range, Cancel As Boolean)\nCancel = True\nEnd Sub",
            "Private Sub Workbook_Open()\nEnd Sub\nPrivate Sub Workbook_BeforeClose(Cancel As Boolean)\nCancel = True\nEnd Sub\nPrivate Sub Workbook_BeforeSave(ByVal SaveAsUI As Boolean, Cancel As Boolean)\nCancel = True\nEnd Sub\nPrivate Sub Workbook_BeforePrint(Cancel As Boolean)\nEnd Sub\n"
            + "Private Sub Workbook_SheetChange(ByVal Sh As Object, ByVal Target As Range)\nEnd Sub\nPrivate Sub Workbook_AfterSave(ByVal Success As Boolean)\nEnd Sub\nPrivate Sub Workbook_Deactivate()\nEnd Sub").Starts!;
        Assert.Equal("Workbook_Open Opening,Auto_Open Opening", string.Join(",", s.Running.Where(x => x.Moment == VbaMoment.Opening).OrderByDescending(x => x.Procedure.Name).Select(x => x.Procedure.Name + " " + x.Moment)));
        Assert.Equal(["Workbook_SheetChange", "Worksheet_Change"], s.Running.Where(x => x.Moment == VbaMoment.Change).Select(x => x.Procedure.Name).Order(StringComparer.Ordinal));
        Assert.True(s.CanRun && s.HearsChanges);
        // Nothing that could be in the way of closing, saving or printing has a moment here.
        var never = s.All.Where(x => x.Moment is null).Select(x => x.Procedure.Name).ToList();
        foreach (var name in new[] { "Workbook_BeforeClose", "Workbook_BeforeSave", "Workbook_BeforePrint", "Workbook_AfterSave", "Workbook_Deactivate", "Worksheet_SelectionChange", "Worksheet_Calculate", "Worksheet_Activate", "Worksheet_BeforeDoubleClick", "Auto_Close" })
        {
            Assert.Contains(name, never);
        }
        Assert.All(s.All.Where(x => x.Moment is null), x => Assert.False(x.Runs));
        // In an ordinary module the name means nothing.
        Assert.DoesNotContain(s.All, x => x.Module.Name == "Module1" && x.Procedure.Name == "Workbook_Open" && x.Runs);
    }

    [Fact]
    public void WhatCannotRunSaysWhy()
    {
        var s = new SelfStarter("", Change("Shell \"calc.exe\""), "Private Sub Workbook_Open()\nRange(\"A1\") = 1\nEnd Sub");
        var change = s.Starts!.All.First(x => x.Procedure.Name == "Worksheet_Change");
        Assert.Equal("macro.vba.outside", change.Problem?.Key);
        Assert.False(change.Runs || s.Starts.HearsChanges);
        s.Open();
        s.Type("A2", "x");
        Assert.Equal(("1", "x"), (s.C["A1"], s.C["A2"]));
    }

    [Fact]
    public void ASheetThatIsGoneHearsNothing()
    {
        var s = new SelfStarter("", Tells);
        s.C.Ed.AddSheet(1);
        var digest = s.Starts!.Digest;
        s.C.Ed.DeleteSheet(s.C.S);
        Assert.False(s.Starts!.CanRun);
        Assert.Equal(digest, s.Starts.Digest);
    }

    /// <summary>This is looked up when a file is opened, before anybody has agreed to anything: a hundred sheets that all call the same thousand procedures do not hold it up.</summary>
    [Fact]
    public void LookingThemUpHasAnEnd()
    {
        const int Sheets = 300, Deep = 1500;
        var chain = string.Concat(Enumerable.Range(0, Deep).Select(i => $"Sub P{i}()\n{(i + 1 < Deep ? $"P{i + 1}\n" : "")}Range(\"A1\") = Cells(1, 2).Value + {i}\nEnd Sub\n"));
        var c = new Calc();
        c.Book.History.Run("undo.addSheet", () =>
        {
            for (var i = 0; i < Sheets; i++)
            {
                var sheet = i == 0 ? c.S : c.Ed.AddSheet(i);
                c.Book.SetXml(sheet, "sheetPr", new XElement(Sheet.Ns + "sheetPr", new XAttribute("codeName", "Lap" + i)));
            }
        });
        var project = VbaTry.Project(chain, [.. Enumerable.Range(0, Sheets).Select(i => new Module("Lap" + i, VbaModuleKind.Document, "Private Sub Worksheet_Change(ByVal Target As Range)\nP0\nEnd Sub"))]);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var starts = VbaSelfStarts.Of(c.Book, project, VbaReport.Of(project))!;
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(6), watch.Elapsed.ToString());
        Assert.Equal(Sheets, starts.All.Count);
        Assert.True(starts.Running.Count() is > 5 and < Sheets, starts.Running.Count().ToString(CultureInfo.InvariantCulture));
        // The others say so, and do not run.
        Assert.All(starts.All.Where(s => !s.Runs), s => Assert.True(s.Problem?.Key is "macro.vba.tooMany" or "macro.vba.tooLong", s.Problem?.Key));
        Assert.Same(starts.Read(starts.All[0]), starts.Read(starts.All[0]));
    }

    /// <summary>A few kilobytes that would take minutes: each call of a long procedure went through all of it again, each start read everything anew, each variable was looked for among all.</summary>
    [Theory]
    [InlineData("calls"), InlineData("starts"), InlineData("fields")]
    public void ASmallFileCannotHoldUpItsOpening(string kind)
    {
        var c = new Calc();
        var project = kind switch
        {
            "calls" => VbaTry.Project("Sub Auto_Open()\nDim a(5) As Long\n" + string.Concat(Enumerable.Repeat("B a(1)\n", 12_000)) + "End Sub\nSub B(n As Double)\n" + string.Concat(Enumerable.Repeat("x = 1\n", 12_000)) + "End Sub"),
            "starts" => VbaTry.Project("Sub Kozos()\n" + string.Concat(Enumerable.Repeat("x = x + 1\n", 12_000)) + "End Sub", [.. Enumerable.Range(0, 300).Select(i => new Module("M" + i, VbaModuleKind.Standard, "Sub Auto_Open()\nKozos\nEnd Sub"))]),
            _ => VbaTry.Project("Sub Auto_Open()\nDim k As New Klass\nk.Fut\nEnd Sub", new Module("Klass", VbaModuleKind.Class, string.Concat(Enumerable.Range(0, 40_000).Select(i => $"Private v{i}\n")) + "Sub Fut()\n" + string.Concat(Enumerable.Range(0, 40_000).Select(i => $"v{i} = 1\n")) + "End Sub")),
        };
        var report = VbaReport.Of(project);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var starts = VbaSelfStarts.Of(c.Book, project, report)!;
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(8), watch.Elapsed.ToString());
        Assert.All(starts.All, s => Assert.True(s.Problem is null or { Key: "macro.vba.tooLong" or "macro.vba.tooMany" }, s.Problem?.Key));
        // It is counted and not timed: another time the same ones can run.
        Assert.Equal(starts.All.Select(s => s.Runs), VbaSelfStarts.Of(c.Book, project, report)!.All.Select(s => s.Runs));
        Assert.Equal(kind == "starts", starts.All.Any(s => !s.Runs));
    }

    [Fact]
    public void AnotherTextIsAnotherAgreement()
    {
        var one = new SelfStarter("", Tells).Starts!.Digest;
        Assert.Equal(one, new SelfStarter("", Tells).Starts!.Digest);
        Assert.NotEqual(one, new SelfStarter("", Tells + "\n' x").Starts!.Digest);
        Assert.NotEqual(one, new SelfStarter("Sub A()\nEnd Sub", Tells).Starts!.Digest);
    }

    [Fact]
    public void TypingStartsTheSheetThenTheWorkbook()
    {
        var s = new SelfStarter("", Tells, "Private Sub Workbook_SheetChange(ByVal Sh As Object, ByVal Target As Range)\nMsgBox \"B \" & Sh.Name & \" \" & Target.Address(0, 0)\nEnd Sub");
        s.Type("B2", "5");
        Assert.Equal(["W B2", "B " + s.C.S.Name + " B2"], s.Said);
    }

    [Fact]
    public void WhatItDoesIsOneStepBesideTheTyping()
    {
        var s = new SelfStarter("", Change("If Target.Column = 1 Then Target.Offset(0, 1).Value = Target.Value * 2: Target.Offset(0, 2).Value = Now"));
        var before = Calc.State(s.C.Book);
        s.Type("A2", "21");
        Assert.Equal("42", s.C["B2"]);
        s.C.Book.History.Undo();
        Assert.Equal(("21", "", ""), (s.C["A2"], s.C["B2"], s.C["C2"]));
        s.C.Book.History.Undo();
        Assert.Equal(before, Calc.State(s.C.Book));
        Assert.Empty(s.C.Ed.TakeTold());
    }

    /// <summary>Excel itself breaks down when changes set off one another without an end.</summary>
    [Theory]
    [InlineData("Target.Value = Target.Value + 1")]
    [InlineData("Target.Offset(1, 0).Value = 1")]
    [InlineData("On Error Resume Next\nTarget.Value = Target.Value + 1")]
    [InlineData("On Error GoTo Vége\nTarget.Value = 1\nVége:\nTarget.Value = 2")]
    public void OneThatWakesItselfIsStopped(string body)
    {
        var s = new SelfStarter("", Change(body));
        var e = Assert.Throws<VbaStoppedException>(() => s.Type("A1", "7"));
        Assert.Equal("macro.vba.again", e.Problem.Key);
        Assert.Equal("7", s.C["A1"]);
        Assert.Equal("undo.type", s.C.Book.History.UndoName);
        Assert.False(s.C.Ed.IsFenced);
        // The next one works as ever.
        s.C.Book.History.Undo();
        Assert.Equal("", s.C["A1"]);
    }

    [Fact]
    public void TwoThatWakeEachOtherAreStopped()
    {
        var s = new SelfStarter("", Change("Worksheets(2).Range(\"A1\") = Range(\"A1\")"), "Private Sub Workbook_SheetChange(ByVal Sh As Object, ByVal Target As Range)\nIf Sh.Index = 2 Then Worksheets(1).Range(\"A1\") = 1\nEnd Sub");
        s.C.Ed.AddSheet(1);
        var before = Calc.State(s.C.Book);
        Assert.Equal("macro.vba.again", Assert.Throws<VbaStoppedException>(() => s.Type("A1", "7")).Problem.Key);
        s.C.Book.History.Undo();
        Assert.Equal(before, Calc.State(s.C.Book));
    }

    /// <summary>A chain that has an end goes to it: 40 cells, each filled by the one above.</summary>
    [Fact]
    public void AChainWithAnEndIsFollowed()
    {
        var s = new SelfStarter("", Change("If Target.Row < 40 Then Target.Offset(1, 0).Value = Target.Value + 1"));
        s.Type("A1", "1");
        Assert.Equal("40", s.C["A40"]);
        s.C.Book.History.Undo();
        Assert.Equal(("1", ""), (s.C["A1"], s.C["A2"]));
    }

    [Fact]
    public void OneWithoutAnEndIsStoppedByItsLimitsOrTheUser()
    {
        var s = new SelfStarter("", Change("If Target.Column = 2 Then Exit Sub\nDo\nRange(\"B1\") = Range(\"B1\") + 1\nLoop"));
        var e = Assert.Throws<VbaStoppedException>(() => s.Do(ed => ed.SetInput(s.C.S, 0, 0, "x"), new MacroLimits { Time = TimeSpan.FromSeconds(0.4), StepTime = TimeSpan.FromSeconds(0.4) }));
        Assert.StartsWith("macro.", e.Problem.Key);
        Assert.Equal(("x", ""), (s.C["A1"], s.C["B1"]));
        // The user: in the middle of it.
        s.C.Ed.SetInput(s.C.S, 0, 0, "y");
        var told = Assert.Single(s.C.Ed.TakeTold());
        var runner = new VbaRunner(s.C.Ed, s.Starts!.Read(s.Starts.Running.First()), s.C.S, [Calc.Range("A1")], around: new VbaAround { Changed = (told.Sheet, told.Areas) });
        Assert.True(runner.Work(TimeSpan.FromMilliseconds(30)));
        Assert.NotEqual("", s.C["B1"]);
        runner.Cancel();
        Assert.Equal(("y", ""), (s.C["A1"], s.C["B1"]));
        Assert.True(runner.IsOver && !s.C.Book.History.IsRunning);
    }

    [Fact]
    public void EventsCanBeSwitchedOffAndStaySo()
    {
        var s = new SelfStarter("Sub Ki()\nApplication.EnableEvents = False\nRange(\"A5\") = 1\nEnd Sub\nSub Be()\nApplication.EnableEvents = True\nRange(\"A6\") = 1\nEnd Sub", Tells);
        s.Run("Ki");
        Assert.False(s.EventsAreOn);
        s.Type("A1", "x");
        Assert.Empty(s.Said);
        s.Run("Be");
        s.Type("A1", "y");
        Assert.Equal(["W A6", "W A1"], s.Said);
    }

    [Fact]
    public void TheMacrosOfTheUserStartThemToo()
    {
        var s = new SelfStarter("Sub Proba()\nRange(\"A1:B2\") = 5\nRange(\"A1\").Font.Bold = True\nRange(\"C1\").Formula = \"=A1\"\nRange(\"A1:A2\").ClearContents\nEnd Sub", Tells);
        s.Run();
        Assert.Equal(["W A1:B2", "W C1", "W A1:A2"], s.Said);
    }

    /// <summary>Without the agreement the same macro starts nobody.</summary>
    [Fact]
    public void WithoutTheAgreementNobodyHears()
    {
        var s = new SelfStarter("Sub Proba()\nRange(\"A1\") = 5\nEnd Sub", Tells);
        var module = s.Project.Modules[0];
        s.Run(new VbaCompiler(s.Project, s.C.Book).Compile(module, module.Procedures[0]));
        Assert.Empty(s.Said);
        Assert.Equal("5", s.C["A1"]);
    }

    [Fact]
    public void ModulesRememberBetweenMacros()
    {
        var s = new SelfStarter("Public n As Long, lista(3) As String, szoveg\nSub Auto_Open()\nn = 10\nlista(2) = \"kettő\"\nszoveg = Array(1, \"a\")\nEnd Sub", Change("n = n + 1\nMsgBox n & lista(2) & szoveg(1)"));
        s.Open();
        s.Type("A1", "x");
        s.Type("A1", "y");
        Assert.Equal(["11kettőa", "12kettőa"], s.Said);
        // Forgotten after "End", as in Excel.
        var end = new SelfStarter("Public n As Long\nSub Proba()\nn = 5\nEnd\nEnd Sub", Change("MsgBox n"));
        end.Run();
        end.Type("A1", "x");
        Assert.Equal(["0"], end.Said);
    }

    /// <summary>Cells and other things are not kept: nobody may take their place for empty.</summary>
    [Fact]
    public void AThingIsNotKeptButNotDeniedEither()
    {
        const string Auto = "Public hol As Range\nPublic hova As Range\nSub Auto_Open()\nSet hol = Range(\"A1\")\nEnd Sub";
        var s = new SelfStarter(Auto, Change("If hova Is Nothing Then MsgBox \"semmi\""));
        s.Open();
        s.Type("A1", "x");
        Assert.Equal(["semmi"], s.Said);
        foreach (var body in new[] { "If hol Is Nothing Then Range(\"C1\") = 1", "On Error Resume Next\nRange(\"C1\") = hol.Value", "hol.Value = 1", "x = hol" })
        {
            var t = new SelfStarter(Auto, Change(body));
            t.Open();
            var e = Assert.Throws<VbaStoppedException>(() => t.Type("A1", "x"));
            Assert.Equal(("macro.vba.forgotten", "hol"), (e.Problem.Key, e.Problem.Args[0]));
            Assert.Equal("", t.C["C1"]);
        }
    }

    /// <summary>A sheet or cells in a variable of the module, as very many macros have them: naming it where it does not matter is no harm, and whatever happens, undoing goes on working.</summary>
    [Theory]
    [InlineData("Public ws As Worksheet\nSub Auto_Open()\nSet ws = Worksheets(1)\nEnd Sub", "ws.Range(\"A9\") = 1")]
    [InlineData("Public hol\nSub Auto_Open()\nSet hol = Range(\"A1\")\nEnd Sub", "hol.Value = 1")]
    [InlineData("Public hol(3)\nSub Auto_Open()\nSet hol(1) = Range(\"A1\")\nEnd Sub", "hol(1) = 1")]
    [InlineData("Public k As New Collection\nSub Auto_Open()\nk.Add 1\nEnd Sub", "k.Add 2")]
    [InlineData("Public nagy(3000000) As Byte\nSub Auto_Open()\nnagy(2) = 5\nEnd Sub", "nagy(1) = 2")]
    [InlineData("Public k As Klass\nSub Auto_Open()\nSet k = New Klass\nk.n = 7\nEnd Sub", "k.n = 2")]
    [InlineData("Public k As Object\nSub Auto_Open()\nSet k = New Klass\nk.n = 7\nEnd Sub", "k.n = 2")]
    [InlineData("Sub Auto_Open()\nEgyetlen.n = 7\nEnd Sub", "Egyetlen.n = 2")]
    public void NamingAForgottenThingDoesNoHarm(string standard, string use)
    {
        Module[] classes = [new Module("Klass", VbaModuleKind.Class, "Public n As Long"), new Module("Egyetlen", VbaModuleKind.Class, "Public n As Long") { IsPredeclared = true }];
        var s = new SelfStarter(standard, Change("If Target.Row = 100 Then\n" + use + "\nEnd If\nIf Target.Column = 1 Then Range(\"C1\") = Range(\"C1\") + 1"), others: classes);
        s.Open();
        foreach (var n in new[] { "1", "2", "3" })
        {
            s.Type("A1", n);
            Assert.Equal(n, s.C["C1"]);
            Assert.False(s.C.Book.History.IsRunning || s.C.Book.History.IsGrouped || s.C.Ed.IsFenced);
        }
        // Used, it is not taken for empty.
        var e = Assert.Throws<VbaStoppedException>(() => s.Type("A100", "x"));
        Assert.Equal("macro.vba.forgotten", e.Problem.Key);
        Assert.Equal("3", s.C["C1"]);
        s.C.Book.History.Undo();
        s.C.Book.History.Undo();
        Assert.Equal(("", "2"), (s.C["A100"], s.C["C1"]));
        // After an error nothing is remembered, as in Excel: that is an ordinary beginning.
        s.Type("A1", "4");
        Assert.Equal("3", s.C["C1"]);
    }

    /// <summary>Something else may be put into it.</summary>
    [Theory]
    [InlineData("Public hol As Range\nSub Auto_Open()\nSet hol = Range(\"A1\")\nEnd Sub", "Set hol = Target\nMsgBox hol.Address(0, 0)", "A5")]
    [InlineData("Public hol\nSub Auto_Open()\nSet hol = Range(\"A1\")\nEnd Sub", "hol = 5\nMsgBox hol", "5")]
    [InlineData("Public hol()\nSub Auto_Open()\nReDim hol(2)\nSet hol(1) = Range(\"A1\")\nEnd Sub", "ReDim hol(3)\nhol(1) = 7\nMsgBox hol(1)", "7")]
    public void AForgottenThingCanBeReplaced(string standard, string change, string said)
    {
        var s = new SelfStarter(standard, Change(change));
        s.Open();
        s.Type("A5", "x");
        s.Type("A5", "y");
        Assert.Equal([said, said], s.Said);
    }

    /// <summary>Types of the author's own are values: they stay, also in lists and in each other.</summary>
    [Fact]
    public void TypesAreRemembered()
    {
        const string Types = "Type Belso\nnev As String\nszam(2) As Long\nEnd Type\nType Kulso\na As Double\nb As Belso\nEnd Type\nPublic r As Kulso, lista(3) As Kulso, uj() As Belso, ures As Kulso\n";
        var s = new SelfStarter(Types + "Sub Auto_Open()\nr.a = 1.5\nr.b.nev = \"bel\"\nr.b.szam(1) = 4\nlista(2).b.nev = \"kettő\"\nReDim uj(1 To 2)\nuj(2).nev = \"új\"\nEnd Sub",
            Change("r.b.szam(1) = r.b.szam(1) + 1\nMsgBox r.a & r.b.nev & r.b.szam(1) & lista(2).b.nev & uj(2).nev & UBound(uj) & ures.a"));
        s.Open();
        s.Type("A1", "x");
        s.Type("A1", "y");
        Assert.Equal(["1.5bel5kettőúj20", "1.5bel6kettőúj20"], s.Said);
    }

    [Fact]
    public void AnErrorTakesBackOnlyWhatTheMacroDid()
    {
        var s = new SelfStarter("", Change("If Target.Column = 3 Then Exit Sub\nRange(\"C1\") = \"félig\"\nWorksheets(\"Nincs\").Activate"));
        var e = Assert.Throws<VbaStoppedException>(() => s.Type("A1", "x"));
        Assert.Equal(("macro.vba.error", 9), (e.Problem.Key, Convert.ToInt32(e.Problem.Args[0], CultureInfo.InvariantCulture)));
        Assert.Equal(("x", ""), (s.C["A1"], s.C["C1"]));
    }

    [Fact]
    public void TheCellsOfTheChangeAreGiven()
    {
        var s = new SelfStarter("", Change("MsgBox Target.Address(0, 0) & \" \" & Target.Count & \" \" & Target.Worksheet.Name & \" \" & (Target.Areas.Count) & \" \" & (Not Intersect(Target, Range(\"B:B\")) Is Nothing)"));
        s.Do(ed => ed.SetInputs(s.C.S, [Calc.Range("A1:B2"), Calc.Range("D4")], new CellPos(0, 0), "x"));
        s.Type("C3", "1");
        Assert.Equal([$"A1:B2,D4 5 {s.C.S.Name} 2 True", $"C3 1 {s.C.S.Name} 1 False"], s.Said);
    }

    /// <summary>A change of a workbook that was only lent starts nobody there: its macros are not the ones the user has agreed to.</summary>
    [Fact]
    public void AnotherWorkbookHearsNothing()
    {
        var s = new SelfStarter("Sub Proba()\nWorkbooks(\"B.xlsx\").Worksheets(1).Range(\"A1\") = 5\nRange(\"A1\") = 6\nEnd Sub", Tells, "Private Sub Workbook_SheetChange(ByVal Sh As Object, ByVal Target As Range)\nMsgBox \"B \" & Sh.Name\nEnd Sub");
        s.Beside["B.xlsx"] = (new Calc(), true);
        s.Run();
        Assert.Equal(["W A1", "B " + s.C.S.Name], s.Said);
        Assert.Equal("5", s.Beside["B.xlsx"].Book["A1"]);
    }
}

/// <summary>Which cells an edit of the user has changed. What counts was measured in Excel with the statements that do the same.</summary>
public class ToldTests
{
    private static (Calc C, List<string> Told) Listening(string? table = "Név|Érték|Hely/a|3|x/b|1|y/c|2|x")
    {
        var c = table is null ? new Calc() : new Calc().Fill("A1", table);
        c.Ed.WhenTold = () => { };
        return (c, []);
    }

    private static string Told(Calc c) => string.Join(" ; ", c.Ed.TakeTold().Select(t => (t.Sheet == c.S ? "" : t.Sheet.Name + "!") + string.Join(",", t.Areas.Select(A1.Range))));

    [Fact]
    public void EditsThatCount()
    {
        var (c, _) = Listening();
        void Is(string expected, Action<Editor> edit)
        {
            edit(c.Ed);
            Assert.Equal(expected, Told(c));
        }
        Is("B2", ed => ed.SetInput(c.S, 1, 1, "4"));
        Is("B2", ed => ed.SetInput(c.S, 1, 1, "4"));
        Is("E1:F2,H1", ed => ed.SetInputs(c.S, [Calc.Range("E1:F2"), Calc.Range("H1")], new CellPos(0, 4), "7"));
        Is("E1:F2", ed => ed.Clear(c.S, [Calc.Range("E1:F2")]));
        Is("K1:K3", ed => ed.Clear(c.S, [Calc.Range("K1:K3")]));
        Is("A1:B2", ed => ed.Clear(c.S, [Calc.Range("A1:B2")], contents: false, formats: true));
        Is("B5:B8", ed => ed.Fill(c.S, Calc.Range("B2:B4"), Calc.Range("B2:B8"), true));
        Is("E1:G4", ed => ed.Paste(ed.Copy(c.S, Calc.Range("A1:C4")), c.S, Calc.Range("E1")));
        Is("E1:G4 ; I1:K4", ed => ed.Paste(ed.Cut(c.S, Calc.Range("E1:G4")), c.S, Calc.Range("I1")));
        Is("2:2", ed => ed.InsertRows(c.S, 1, 1));
        Is("2:3", ed => ed.DeleteRows(c.S, 1, 2));
        Is("B:B", ed => ed.InsertCols(c.S, 1, 1));
        Is("B:B", ed => ed.DeleteCols(c.S, 1, 1));
    }

    [Fact]
    public void EditsThatDoNot()
    {
        var (c, _) = Listening();
        c.Ed.SetStyle(c.S, [Calc.Range("A1:C4")], new StyleChange { Bold = true });
        c.Ed.Sort(c.S, Calc.Range("A1:C4"), [new Matrix.Sheets.Editing.SortKey(1, false)], true);
        c.Ed.SetNote(c.S, new CellPos(0, 0), "x");
        c.Ed.DefineName("nev", c.S, Calc.Range("A1"));
        c.Ed.Merge(c.S, Calc.Range("E1:F1"), false);
        c.Ed.ToggleFilter(c.S, Calc.Range("A1:C4"));
        c.Ed.AddSheet(1);
        Assert.Equal("", Told(c));
        c.Book.History.Undo();
        c.Book.History.Redo();
        Assert.Equal("", Told(c));
    }

    [Fact]
    public void UndoingTellsNothing()
    {
        var (c, _) = Listening();
        c.Ed.SetInput(c.S, 1, 1, "9");
        _ = c.Ed.TakeTold();
        c.Book.History.Undo();
        c.Book.History.Redo();
        Assert.Equal("", Told(c));
    }

    /// <summary>What was refused or taken back has not happened.</summary>
    [Fact]
    public void WhatFailsTellsNothing()
    {
        var (c, _) = Listening();
        c.Ed.SetCheck(c.S, null, [Calc.Range("B2")], new CheckDraft(CheckKind.List) { Items = ["igen", "nem"] });
        Assert.Throws<CheckFailedException>(() => c.Ed.SetInput(c.S, 1, 1, "99"));
        Assert.Equal("", Told(c));
        Assert.ThrowsAny<Exception>(() => c.Book.History.Run("undo.spelling", () =>
        {
            c.Ed.SetInput(c.S, 1, 2, "z");
            throw new InvalidOperationException("x");
        }));
        Assert.Equal("", Told(c));
        c.Ed.SetInput(c.S, 1, 2, "z");
        Assert.Equal("C2", Told(c));
    }

    [Fact]
    public void InAGroupNothingIsTold()
    {
        var (c, _) = Listening();
        c.Book.History.StartGroup("undo.macro");
        c.Ed.SetInput(c.S, 1, 1, "9");
        c.Ed.Clear(c.S, [Calc.Range("A2")]);
        c.Ed.InsertRows(c.S, 1, 1);
        c.Ed.ReplaceAll(c.S, new FindOptions("b"), "q");
        c.Book.History.EndGroup();
        Assert.Equal("", Told(c));
        c.Ed.SetInput(c.S, 0, 0, "x");
        Assert.Equal("A1", Told(c));
    }

    [Fact]
    public void WithoutAListenerNothingIsKept()
    {
        var c = new Calc();
        c.Ed.SetInput(c.S, 0, 0, "x");
        Assert.Empty(c.Ed.TakeTold());
        c.Ed.WhenTold = () => { };
        c.Ed.SetInput(c.S, 0, 0, "y");
        c.Ed.WhenTold = null;
        Assert.Empty(c.Ed.TakeTold());
    }

    /// <summary>Replacing tells each cell for itself, as Excel does; very many are told at once.</summary>
    [Fact]
    public void ReplacingTellsEachCell()
    {
        var (c, _) = Listening("x|1/y|2/x|3");
        c.Ed.ReplaceAll(c.S, new FindOptions("x"), "z");
        Assert.Equal("A1 ; A3", Told(c));
        var n = Editor.MostTold + 5;
        c.Ed.SetInputs(c.S, [new Area(0, 3, n - 1, 3)], new CellPos(0, 3), "x");
        _ = c.Ed.TakeTold();
        c.Ed.ReplaceAll(c.S, new FindOptions("x"), "z");
        Assert.Equal($"D1:D{n}", Told(c));
    }

    [Theory]
    [InlineData("A1", "A1")]
    [InlineData("A1 A2 A3", "A1:A3")]
    [InlineData("A1 B1 A2 B2", "A1:B2")]
    [InlineData("A1 C1", "A1,C1")]
    [InlineData("A1 B2", "A1,B2")]
    [InlineData("A1 B1 A2", "A1:A2,B1")]
    [InlineData("A1 B1 C1 D1 A3 B3", "A1:D1,A3:B3")]
    [InlineData("A1 A2 B1 B2 C1 C2 C3", "A1:B2,C1:C3")]
    public void CellsAreGatheredIntoAreas(string cells, string areas) =>
        Assert.Equal(areas, string.Join(",", Editor.Covering([.. cells.Split(' ').Select(x => (Calc.Range(x).Row1, Calc.Range(x).Col1))])));

    /// <summary>Whatever they are, the areas hold these cells and no others.</summary>
    [Fact]
    public void AreasHoldExactlyTheCells()
    {
        var random = new Random(46);
        for (var i = 0; i < 300; i++)
        {
            var cells = Enumerable.Range(0, random.Next(1, 40)).Select(_ => (Row: random.Next(8), Col: random.Next(8))).ToHashSet();
            var areas = Editor.Covering(cells);
            Assert.Equal(cells.Count, areas.Sum(a => a.Count));
            Assert.All(cells, p => Assert.Single(areas, a => a.Contains(p.Row, p.Col)));
        }
    }

    /// <summary>Lists tell what Excel tells: the row of the totals when it comes.</summary>
    [Fact]
    public void ListsTellTheirTotals()
    {
        var (c, _) = Listening();
        var table = c.Ed.MakeTable(c.S, Calc.Range("A1:C4"), true);
        Assert.Equal("", Told(c));
        c.Ed.SetTotalsRow(table, true);
        Assert.StartsWith("A5", Told(c));
    }

    /// <summary>A pivot table tells all of itself, as it is afterwards.</summary>
    [Fact]
    public void PivotTablesTellAllOfThemselves()
    {
        var (c, _) = Listening();
        var made = c.Ed.AddPivot(c.Ed.PivotSourceOf(new ListPlace(c.S, Calc.Range("A1:C4"), true)), new Matrix.Sheets.Pivots.PivotPlan { Rows = [new Matrix.Sheets.Pivots.PivotBy(0)], Values = [new Matrix.Sheets.Pivots.PivotAsk(1, Matrix.Sheets.Pivots.PivotFunction.Sum)] }, "", (c.S, new CellPos(0, 5)));
        Assert.Equal(A1.Range(made.Table.Full), Told(c));
        c.Ed.SetInput(c.S, 1, 1, "30");
        _ = c.Ed.TakeTold();
        c.Ed.RefreshPivot(c.S.Pivots.All.Single());
        Assert.Equal(A1.Range(made.Table.Full), Told(c));
    }
}
