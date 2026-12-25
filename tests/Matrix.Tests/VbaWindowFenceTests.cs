// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Matrix.Sheets.Vba;
using Matrix.Sheets.Vba.Forms;
using Matrix.Sheets.Vba.Run;
using Xunit;
using Module = Matrix.Tests.VbaSample.Module;

namespace Matrix.Tests;

/// <summary>Windows are no way out for the macros of Excel, and nothing that is done with them, by a macro or by whoever sits before the screen, brings the program down.</summary>
public class VbaWindowFenceTests
{
    private static Calc Us() => new Calc().Fill("A1", "Név|Érték/a|1/b|2");

    /// <summary>One of everything a file can bring; pages and tabs come from the macro.</summary>
    private static FormSample Look() => new FormSample { Height = 12000 }.Put("TextBox", "a", "abc").Put("ComboBox", "k").Put("ListBox", "l").Put("ListBox", "m", how: "several").Put("CheckBox", "c").Put("OptionButton", "o1").Put("OptionButton", "o2").Put("ToggleButton", "g")
        .Put("ScrollBar", "r", "5").Put("SpinButton", "s", "5").Put("Label", "h").Put("Image", "i").Put("CommandButton", "ok", how: "default").Put("CommandButton", "megse", how: "cancel").Frame("fr", 4000, 200, new FormSample { First = 40 }.Put("TextBox", "y").Put("CheckBox", "z"));

    private const string Filled = "Private Sub UserForm_Initialize()\nDim n\nFor n = 1 To 5\nk.AddItem \"tétel \" & n\nl.AddItem \"sor \" & n\nm.AddItem n\nNext\nControls.Add \"Forms.MultiPage.1\", \"mp\"\nControls.Add \"Forms.TabStrip.1\", \"ts\"\nControls(\"mp\").Pages(0).Controls.Add \"Forms.TextBox.1\", \"p\"\nEnd Sub\n";

    // ---- Ways out ----

    /// <summary>In a procedure of the window, never run: it does not even start.</summary>
    [Theory]
    [InlineData("PrintForm"), InlineData("Me.PrintForm"), InlineData("Ablak.PrintForm"), InlineData("a.Copy"), InlineData("a.Cut"), InlineData("a.Paste"), InlineData("Me.Copy"), InlineData("Me.Paste"), InlineData("x = Me.CanPaste")]
    [InlineData("Set i.Picture = LoadPicture(\"C:\\kep.bmp\")"), InlineData("i.Picture = LoadPicture(\"http://example.org/a.bmp\")"), InlineData("Me.Picture = LoadPicture(\"\\\\szerver\\kep.bmp\")"), InlineData("Set x = LoadPicture(\"a\")\nSet i.Picture = x"), InlineData("SavePicture i.Picture, \"C:\\a.bmp\"")]
    [InlineData("Dim d As New DataObject\nd.GetFromClipboard"), InlineData("Dim d As New MSForms.DataObject\nd.PutInClipboard"), InlineData("Dim d As MSForms.DataObject\nSet d = New MSForms.DataObject"), InlineData("Dim w As New WebBrowser"), InlineData("Dim w As MSComctlLib.ListView"), InlineData("Dim w As SHDocVw.WebBrowser")]
    [InlineData("ThisWorkbook.VBProject.VBComponents(\"Ablak\").Designer.Caption = \"x\""), InlineData("Set x = ThisWorkbook.VBProject.VBComponents.Add(3)"), InlineData("UserForms.Add \"Ablak\""), InlineData("x = Me.hWnd"), InlineData("x = Me.[_GethWnd]"), InlineData("a.OLETypeAllowed = 1"), InlineData("i.Picture.Render 0")]
    [InlineData("Me.Hide: Shell \"calc\""), InlineData("a.Text = Environ(\"USERNAME\")"), InlineData("Me.Caption = Application.UserName"), InlineData("With Me\n.a = CurDir\nEnd With"), InlineData("Set x = CreateObject(\"Forms.TextBox.1\")"), InlineData("x = a.Object.Application.Path"), InlineData("Load Masik"), InlineData("NincsIlyen.Show")]
    public void NothingOutsideCanBeReached(string way)
    {
        var c = Us();
        var before = Calc.State(c.Book);
        foreach (var body in new[] { way, "If False Then\n" + way + "\nEnd If", "On Error Resume Next\nRange(\"A1\") = 1\n" + way })
        {
            foreach (var event_ in new[] { "Private Sub ok_Click()\n", "Private Sub UserForm_Initialize()\n", "Private Sub UserForm_Terminate()\n", "Private Sub a_Change()\n" })
            {
                var program = VbaWindowTry.Read(c, VbaWindowTry.Project(Look(), event_ + "Dim x\n" + body + "\nEnd Sub"));
                Assert.False(program.CanRun, body);
                Assert.All(program.Problems, p => Assert.StartsWith("macro.", p.Key));
                Assert.Throws<InvalidOperationException>(() => new VbaRunner(c.Ed, program, c.S, [Calc.Range("A1")]));
            }
        }
        Assert.Equal(before, Calc.State(c.Book));
    }

    /// <summary>What is only known while it runs: controls of other programs by a name that is put together, members of things nobody has said the kind of.</summary>
    [Theory]
    [InlineData("Controls.Add \"Shell.Explorer.2\"")]
    [InlineData("Controls.Add \"WMPlayer.OCX.7\", \"w\"")]
    [InlineData("s = \"Shell.\"\ns = s & \"Explorer.2\"\nControls.Add s")]
    [InlineData("Controls.Add \"Forms.HTML:Text.1\"")]
    [InlineData("Controls.Add \"Forms.TextBox.2\"")]
    [InlineData("Controls.Add \"{8856F961-340A-11D0-A96B-00C04FD705A2}\"")]
    [InlineData("Controls.Add \"\"")]
    [InlineData("fr.Controls.Add \"Shell.Explorer.2\"")]
    [InlineData("Dim o As Object\nSet o = Me\no.Controls.Add \"Shell.Explorer.2\"")]
    [InlineData("Dim o As Object\nSet o = Me\no.PrintForm")]
    [InlineData("Dim o As Object\nSet o = a\no.Copy")]
    [InlineData("Dim o\nSet o = Controls(\"a\")\no.Paste")]
    [InlineData("Dim o\nFor Each o In Controls\no.Cut\nNext")]
    [InlineData("Dim o As MSForms.Control\nSet o = a\no.Copy")]
    [InlineData("a.ControlSource = \"[masik.xlsx]Lap1!A1\"\nPrintNincs")]
    public void NothingIsFoundOnTheWay(string way)
    {
        foreach (var before in new[] { "", "On Error Resume Next\n" })
        {
            var c = Us();
            var state = Calc.State(c.Book);
            var program = VbaWindowTry.Read(c, VbaWindowTry.Project(Look(), "Private Sub ok_Click()\nDim s\nRange(\"A1\") = 1\n" + before + way + "\nEnd Sub"));
            if (!program.CanRun)
            {
                continue;
            }
            var pressed = false;
            var e = Assert.Throws<VbaStoppedException>(() => new VbaRunner(c.Ed, program, c.S, [Calc.Range("A1")]).RunAll(null, r => !pressed && (pressed = r.Press(r.Windows[^1].Find("ok")!))));
            Assert.True(e.Problem.Key is "macro.vba.outside" or "macro.vba.unsupported", way + ": " + e.Problem.Key);
            Assert.Equal(state, Calc.State(c.Book));
        }
    }

    /// <summary>What is typed on a window and goes into a cell is looked at like everything else a macro writes: a formula that leads out is refused.</summary>
    [Theory]
    [InlineData("=WEBSERVICE(\"http://example.org\")")]
    [InlineData("='[masik.xlsx]Lap1'!A1")]
    [InlineData("=cmd|'/c calc'!A1")]
    [InlineData("=HYPERLINK(\"http://example.org\")")]
    public void WhatIsTypedIsLookedAt(string typed)
    {
        foreach (var (look, code) in new[] { (new FormSample().Put("TextBox", "a", how: "source=D1").Put("CommandButton", "ok"), ""), (new FormSample().Put("TextBox", "a").Put("CommandButton", "ok"), "Private Sub ok_Click()\nRange(\"D1\").Value = a.Text\nEnd Sub") })
        {
            var c = Us();
            var state = Calc.State(c.Book);
            var program = VbaWindowTry.Read(c, VbaWindowTry.Project(look, code));
            var step = 0;
            var e = Assert.Throws<VbaStoppedException>(() => new VbaRunner(c.Ed, program, c.S, [Calc.Range("A1")]).RunAll(null, r => step++ switch { 0 => r.Write(r.Windows[0].Find("a")!, typed, typed.Length, 0), 1 => r.Press(r.Windows[0].Find("ok")!), _ => false }));
            Assert.True(e.Problem.Key.StartsWith("macro.", StringComparison.Ordinal) && e.Problem.Key != "macro.stop.other", typed + ": " + VbaTry.Said(e.Problem) + e.InnerException);
            Assert.Equal(state, Calc.State(c.Book));
        }
    }

    /// <summary>The lists of what windows have hold nothing the reader of macros warns of.</summary>
    [Fact]
    public void NothingInTheListsIsDangerous()
    {
        var all = VbaClasses.KindsOfForms.ToList();
        Assert.True(all.Count >= 26, all.Count.ToString());
        Assert.Empty(all.SelectMany(c => c.Members.Keys.Where(m => VbaWords.Member.TryGetValue(m, out var x) && x.Weight >= VbaWeight.Mild || VbaWords.IsCall(m)).Select(m => c.Name + "." + m)));
    }

    // ---- Values nobody would give ----

    private static readonly string[] Odd =
    [
        "-1", "0", "1", "3", "2147483647", "-2147483648", "1E+300", "-0.5", "\"\"", "\"x\"", "\"a\"", "\"A1\"", "\"A1:B3\"", "\"Sheet1!A:A\"", "\"1:1\"", "\"=A1\"", "\"sor 2\"", "\"tétel 3\"", "\"Forms.Frame.1\"", "\"20;0;x\"", "Null", "Empty", "Nothing", "Array()", "Array(1, \"x\")", "Range(\"A1:B3\")", "Range(\"A1:B3\").Value",
        "CVErr(2007)", "#1/1/2026#", "True", "False", "String(40000, \"x\")", "Application", "Me", "a", "k", "ok", "Controls", "vbCr", "1048577",
    ];

    public static TheoryData<string, string> Things => new()
    {
        { "Me", "UserForm" }, { "a", "TextBox" }, { "k", "ComboBox" }, { "l", "ListBox" }, { "m", "ListBox" }, { "c", "CheckBox" }, { "o1", "OptionButton" }, { "g", "ToggleButton" }, { "r", "ScrollBar" }, { "s", "SpinButton" }, { "h", "Label" }, { "i", "Image" }, { "megse", "CommandButton" }, { "fr", "Frame" },
        { "Controls(\"mp\")", "MultiPage" }, { "Controls(\"mp\").Pages", "Pages" }, { "Controls(\"mp\").Pages(0)", "Page" }, { "Controls(\"ts\")", "TabStrip" }, { "Controls(\"ts\").Tabs", "Tabs" }, { "Controls(\"ts\").Tabs(1)", "Tab" }, { "Controls", "Controls" }, { "a.Font", "NewFont" }, { "UserForms", "UserForms" },
    };

    /// <summary>Every member of everything on a window, read and set with odd values while the window is open, and the user goes on afterwards.</summary>
    [Theory]
    [MemberData(nameof(Things))]
    public void OddValuesAreExpected(string thing, string kind)
    {
        var random = new Random(thing.Length * 31 + kind.Length);
        var c = Us();
        var (before, at) = (Calc.State(c.Book), c.Book.History.Position);
        var bad = new List<string>();
        var ran = 0;
        foreach (var m in VbaClasses.KindsOfForms.First(k => k.Name == kind).Members.Values)
        {
            for (var round = 0; round < 12; round++)
            {
                string Any() => Odd[random.Next(Odd.Length)];
                string Call()
                {
                    var count = m.IsOpen ? random.Next(4) : random.Next(m.Least, m.Parameters.Length + 1);
                    return "o." + m.Name + (count > 0 ? "(" + string.Join(", ", Enumerable.Range(0, count).Select(_ => Any())) + ")" : "");
                }
                var lines = Enumerable.Range(0, 3).Select(i => (m.Put is not null && ((round + i) % 3 > 0 || m.Get is null) ? Call() + " = " + Any() : m.Get is null ? Call() : ((round + i) % 2 == 1 ? "Set x = " : "x = ") + Call()) + "\n");
                var body = string.Concat(lines);
                var program = VbaWindowTry.Read(c, VbaWindowTry.Project(Look(), Filled + "Private Sub ok_Click()\nDim o As Object, x\nSet o = " + thing + "\n" + (round % 2 == 0 ? "On Error Resume Next\n" : "") + body + "Range(\"Z99\") = 1\nEnd Sub"));
                if (!program.CanRun)
                {
                    continue;
                }
                ran++;
                Use(c, program, random, 12, bad, m.Name + ": " + body.Replace("\n", " | "), f => f.Find("ok"));
                while (c.Book.History.Position != at && c.Book.History.CanUndo)
                {
                    c.Book.History.Undo();
                }
                if (Calc.State(c.Book) != before)
                {
                    bad.Add(body + "something stays");
                    before = Calc.State(c.Book);
                }
            }
        }
        Assert.True(ran > 10, ran.ToString());
        Assert.True(bad.Count == 0, bad.Count + "\n" + string.Join("\n", bad.Distinct().Take(30)));
    }

    // ---- Somebody who does anything ----

    /// <summary>Runs it, with somebody before the screen who presses the first thing that is said, and then anything. What must never be is written down.</summary>
    private static void Use(Calc c, VbaProgram program, Random random, int acts, List<string> bad, string what, Func<LiveForm, LiveControl?>? first = null)
    {
        var (left, last) = (acts, "start");
        VbaRunner? runner = null;
        try
        {
            runner = new VbaRunner(c.Ed, program, c.S, [Calc.Range("A1")], null, new MacroLimits { Steps = 200_000, Time = TimeSpan.FromSeconds(3), StepTime = TimeSpan.FromSeconds(1), Bytes = 400_000_000 });
            var refused = 0;
            runner.RunAll(q => q.WantsText ? random.Next(3) switch { 0 => null, 1 => "3", _ => "x" } : q.Buttons[random.Next(q.Buttons.Count)], r =>
            {
                if (Broken(r) is { } wrong)
                {
                    bad.Add(what + " after " + last + ": " + wrong);
                    return false;
                }
                if (first is not null)
                {
                    var c1 = first(r.Windows[^1]);
                    (first, last) = (null, "first");
                    if (c1 is not null && r.Press(c1))
                    {
                        return true;
                    }
                }
                // Not everything is possible at any time: another try, and after many of them it is closed.
                while (left-- > 0 && refused < 1000)
                {
                    last = Any(r, random, out var taken);
                    if (taken)
                    {
                        return true;
                    }
                    refused++;
                    left++;
                }
                return false;
            });
        }
        catch (VbaStoppedException e) when (e.Problem.Key != "macro.stop.other")
        {
        }
        catch (Exception e)
        {
            var inner = e.InnerException ?? e;
            bad.Add(what + " after " + last + ": " + inner.GetType().Name + " " + inner.Message + " " + string.Join(" < ", inner.StackTrace?.Split('\n').Where(l => l.Contains("Matrix.Sheets", StringComparison.Ordinal)).Take(3).Select(l => l.Split(" in ")[0].Trim()) ?? []));
        }
        if (runner is not null && (runner.Windows.Count > 0 || runner.IsListening))
        {
            bad.Add(what + ": a window is left");
        }
    }

    /// <summary>What does not fit together in the windows that are open; null when all does.</summary>
    private static string? Broken(VbaRunner r)
    {
        foreach (var f in r.Windows)
        {
            if (f.Focus is { } focus && (focus.Form != f || !f.All.Contains(focus)))
            {
                return "the keyboard is at something that is not there";
            }
            foreach (var x in f.All)
            {
                var wrong = x.SelStart < 0 || x.SelLength < 0 || x.SelStart + x.SelLength > x.Text.Length ? $"marks {x.SelStart}+{x.SelLength} of {x.Text.Length}"
                    : x.Row < -1 || x.Row >= Math.Max(0, x.RowCount) && x.Row != -1 ? $"line {x.Row} of {x.RowCount}"
                    : x.TakesSeveral && Enumerable.Range(0, x.RowCount).Count(x.IsChosen) > x.RowCount ? "chosen"
                    : x.Kind is VbaControlKind.MultiPage && x.Children.Count != x.Look.Tabs.Count ? $"{x.Children.Count} pages, {x.Look.Tabs.Count} tabs"
                    : x.Kind is VbaControlKind.MultiPage or VbaControlKind.TabStrip && (x.Number < -1 || x.Number >= Math.Max(0, x.Look.Tabs.Count)) && x.Number != -1 ? $"page {x.Number} of {x.Look.Tabs.Count}"
                    : x.On is null || !x.On.Children.Contains(x) ? "stands nowhere" : null;
                if (wrong is not null)
                {
                    return x.Name + ": " + wrong;
                }
            }
        }
        return null;
    }

    /// <summary>One thing somebody could do, whether it makes sense or not.</summary>
    private static string Any(VbaRunner r, Random random, out bool taken)
    {
        var f = r.Windows[random.Next(4) == 0 ? random.Next(r.Windows.Count) : ^1];
        var all = f.All.ToList();
        var c = all.Count == 0 || random.Next(20) == 0 ? f.Window : random.Next(4) == 0 && f.Focus is { } focus ? focus : all[random.Next(all.Count)];
        var n = random.Next(-2, 8);
        var text = random.Next(6) switch { 0 => "", 1 => c.Text + "s", 2 => "tétel " + n, 3 => c.Text.Length > 0 ? c.Text[..^1] : "x", 4 => "=1+" + n, _ => n.ToString() };
        string what;
        (what, taken) = random.Next(22) switch
        {
            0 or 1 => ("press", r.Press(c)), 2 => ("twice", r.PressTwice(c, n)), 3 => ("go", r.Go(c)), 4 or 5 => ("write " + text, c.Kind is VbaControlKind.TextBox or VbaControlKind.ComboBox && r.Write(c, text, random.Next(text.Length + 1), 0)), 6 or 7 => ("choose " + n, r.Choose(c, n)),
            8 => ("choose all", r.Choose(c, [.. Enumerable.Range(0, c.RowCount).Select(_ => random.Next(2) == 0)], n)), 9 => ("seek", r.Seek(c, random.Next(2) == 0 ? "s" : "t")), 10 => ("slide " + n, c.Kind is VbaControlKind.ScrollBar or VbaControlKind.SpinButton && r.Slide(c, n, random.Next(2) == 0)), 11 => ("stopped", c.Kind == VbaControlKind.ScrollBar && r.Stopped(c)),
            12 => ("spin", c.Kind == VbaControlKind.SpinButton && r.Spin(c, n > 3)), 13 => ("turn " + n, r.Turn(c, n, n > 3)), 14 => ("drop", c.Kind == VbaControlKind.ComboBox && r.Drop(c)), 15 or 16 => ("tab", r.Step(f, n > 5)), 17 => ("enter", r.Enter(f)), 18 => ("esc", r.Escape(f)), 19 => ("front", r.Front(f)),
            20 => ("key", r.Key(c, n > 5 ? "KeyDown" : n > 3 ? "KeyUp" : "KeyPress", 65 + n) is not null), _ => random.Next(6) == 0 ? ("close", r.Close(f)) : ("mouse", r.Mouse(c, n > 3 ? "MouseDown" : "MouseUp", 1, 0, n, n)),
        };
        if (random.Next(10) == 0)
        {
            r.Marked(c, n, n);
        }
        return what + " on " + c.Name;
    }

    private static readonly string[] Does =
    [
        "a.Text = a.Text & \"x\"", "a.SetFocus", "k.SetFocus", "y.SetFocus", "ok.SetFocus", "Me.Controls(\"mp\").SetFocus", "Me.Controls(\"p\").SetFocus", "k.Text = \"tétel 2\"", "k.ListIndex = 3", "k.Value = \"más\"", "l.ListIndex = l.ListCount - 1", "l.AddItem \"új\", 0", "l.RemoveItem 0", "If l.ListIndex >= 0 Then l.RemoveItem l.ListIndex", "l.Clear", "k.Clear",
        "k.List = Array(\"egy\", \"kettő\", 3)", "m.Selected(1) = Not m.Selected(1)", "m.MultiSelect = 0", "m.MultiSelect = 2", "c.Value = Not c.Value", "c.Value = Null", "o2.Value = True", "g = True", "r.Value = r.Value + 1", "s.Max = 3", "ok.Enabled = Not ok.Enabled", "a.Visible = Not a.Visible", "fr.Visible = Not fr.Visible", "fr.Enabled = False", "k.Locked = True",
        "Controls(\"mp\").Value = 1", "Controls(\"mp\").Pages.Add", "If Controls(\"mp\").Pages.Count > 0 Then Controls(\"mp\").Pages.Remove 0", "Controls(\"ts\").Tabs.Clear", "Controls(\"ts\").Tabs.Add", "Controls.Add \"Forms.TextBox.1\"", "Controls.Remove Controls.Count - 1", "Controls(\"mp\").Pages(0).Visible = False", "a.ControlSource = \"D1\"", "a.ControlSource = \"\"", "Range(\"D1\") = Range(\"D1\") & \"1\"",
        "l.RowSource = \"A1:B3\"", "l.RowSource = \"\"", "Range(\"A2\") = \"más\"", "k.SelStart = 1", "a.SelText = \"b\"", "a.SelLength = 1", "Me.Hide", "Unload Me", "Unload Ablak", "Masik.Show", "Masik.Show vbModeless", "Unload Masik", "Masik.Hide", "Me.Show", "Load Masik", "DoEvents", "MsgBox \"x\"", "x = InputBox(\"x\")", "Err.Raise 5", "Exit Sub", "End", "Rows(1).Insert", "Range(\"C1\").Value = a.Text & k.Value",
        "k.DropDown", "Call ok_Click", "For Each x In Controls: x.Tag = x.Name: Next", "Me.Caption = TypeName(Me.ActiveControl)", "a.ZOrder", "a.Move 1, 2, 3, 4", "k.RemoveItem k.ListIndex", "k.ColumnCount = 3: k.BoundColumn = 2", "Range(\"A1\").Value = 1", "Worksheets.Add",
    ];

    /// <summary>
    /// Windows whose procedures do anything, and a user who does anything with them. MATRIX_LONG=seeds x rounds makes it longer.
    /// </summary>
    [Fact]
    public void NobodyBringsItDown()
    {
        var (from, to, rounds) = (1, 6, 60);
        if (Environment.GetEnvironmentVariable("MATRIX_LONG")?.Split('x') is [var seeds, var many])
        {
            (from, to, rounds) = (int.Parse(seeds.Split('-')[0]), int.Parse(seeds.Split('-')[^1]), int.Parse(many));
        }
        var bad = new System.Collections.Concurrent.ConcurrentBag<string>();
        var ran = 0;
        Parallel.For(from, to + 1, new ParallelOptions { MaxDegreeOfParallelism = 3 }, seed =>
        {
            for (var round = 0; round < rounds; round++)
            {
                var random = new Random(seed * 100_003 + round);
                var c = Us();
                var before = Calc.State(c.Book);
                var at = c.Book.History.Position;
                string Doing(bool isEnd = false) => string.Concat(Enumerable.Range(0, random.Next(1, 4)).Select(_ => Does[random.Next(Does.Length)]).Where(d => !isEnd || !d.Contains("Show", StringComparison.Ordinal)).Select(d => (random.Next(3) == 0 ? "On Error Resume Next\n" : "") + d + "\n"));
                string Hears(string control, params string[] events) => string.Concat(events.Where(_ => random.Next(4) == 0).Select(e => VbaWindowTry.Handlers(control, e).Replace("    Mond \"" + control + "." + e + "\"\n", "Dim x\n" + Doing() + (e is "Exit" or "BeforeUpdate" or "DblClick" && random.Next(3) == 0 ? "Cancel = True\n" : e == "QueryClose" && random.Next(4) == 0 ? "Cancel = 1\n" : ""))));
                string[] box = ["Enter", "Exit", "BeforeUpdate", "AfterUpdate", "Change", "KeyDown", "KeyPress", "KeyUp"], tick = ["Enter", "Exit", "BeforeUpdate", "AfterUpdate", "Change", "Click", "DblClick"];
                var code = Filled + "Private Sub ok_Click()\nDim x\n" + Doing() + "End Sub\n" + Hears("a", [.. box, "DblClick"]) + Hears("k", [.. tick, "DropButtonClick"]) + Hears("l", tick) + Hears("m", tick) + Hears("c", tick) + Hears("o1", tick) + Hears("g", tick) + Hears("r", [.. box[..5], "Scroll"]) + Hears("s", [.. box[..5], "SpinUp", "SpinDown"])
                    + Hears("h", "Click", "DblClick") + Hears("megse", "Click", "Enter", "Exit") + Hears("fr", "Enter", "Exit", "Click") + Hears("y", box) + Hears("UserForm", "Activate", "QueryClose", "Click", "Deactivate") + (random.Next(4) == 0 ? "Private Sub UserForm_Terminate()\nRange(\"E1\") = 1\nEnd Sub\n" : "");
                var other = new Module("Masik", VbaModuleKind.Form, "Private Sub t_Change()\nAblak.a = t.Text\nEnd Sub\nPrivate Sub vege_Click()\n" + (random.Next(2) == 0 ? "Unload Me\n" : "Me.Hide\nAblak.Caption = \"x\"\n") + "End Sub\n") { Look = new FormSample().Put("TextBox", "t").Put("CommandButton", "vege") };
                var macro = random.Next(3) switch { 0 => "Ablak.Show vbModeless\nRange(\"F1\") = 1", 1 => "Load Ablak\nAblak.a = \"kezdet\"\nAblak.Show\nRange(\"F1\") = Ablak.a", _ => "Ablak.Show" };
                var program = VbaWindowTry.Read(c, VbaWindowTry.Project(Look(), code, macro, other));
                if (!program.CanRun)
                {
                    bad.Add(seed + "x" + round + " cannot run: " + string.Join("; ", program.Problems.Take(2).Select(VbaTry.Said)));
                    continue;
                }
                Interlocked.Increment(ref ran);
                var found = new List<string>();
                Use(c, program, random, 60, found, seed + "x" + round);
                found.ForEach(bad.Add);
                while (c.Book.History.Position != at && c.Book.History.CanUndo)
                {
                    c.Book.History.Undo();
                }
                if (Calc.State(c.Book) != before)
                {
                    bad.Add(seed + "x" + round + ": something stays");
                }
            }
        });
        Assert.True(bad.IsEmpty, bad.Count + " of " + ran + "\n" + string.Join("\n", bad.Order().Take(30)));
    }

    /// <summary>Procedures of windows that were cut, mixed up or broken are refused or stopped.</summary>
    [Fact]
    public void BrokenWindowsDoNoHarm()
    {
        const string Good = """
            Private WithEvents figyelt As MSForms.TextBox
            Private Sub UserForm_Initialize()
                Dim i As Integer , c As MSForms.Control
                Set figyelt = Me.Controls.Add ( "Forms.TextBox.1" , "uj" )
                For i = 1 To 3 : l.AddItem "sor" & i : Next i
                For Each c In Me.Controls
                    If TypeOf c Is MSForms.TextBox Then c.Text = c.Name
                Next c
            End Sub
            Private Sub figyelt_Change ( )
                h.Caption = figyelt.Text
            End Sub
            Private Sub a_KeyPress ( ByVal KeyAscii As MSForms.ReturnInteger )
                If KeyAscii = 13 Then KeyAscii = 0
            End Sub
            Private Sub a_Exit ( ByVal Cancel As MSForms.ReturnBoolean )
                Cancel = Not IsNumeric ( a.Text )
            End Sub
            Private Sub ok_Click ( )
                With Range ( "A1" ) : .Value = a.Text : .Offset(1).Value = l.Value : End With
                Unload Me
            End Sub
            Private Sub UserForm_QueryClose ( Cancel As Integer , CloseMode As Integer )
                If CloseMode = vbFormControlMenu Then Cancel = True : Me.Hide
            End Sub
            """;
        var whole = VbaWindowTry.Read(Us(), VbaWindowTry.Project(Look(), Good.Replace("\r", "")));
        Assert.True(whole.CanRun, string.Join("; ", whole.Problems.Select(VbaTry.Said)));
        var random = new Random(11);
        var bad = new List<string>();
        var words = Good.Replace("\r", "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var (ran, watch) = (0, Stopwatch.StartNew());
        for (var round = 0; round < 1500 && (ran <= 100 || watch.Elapsed < TimeSpan.FromSeconds(15)); round++)
        {
            var mixed = words.ToList();
            for (var n = random.Next(1, 3); n > 0; n--)
            {
                var place = random.Next(mixed.Count);
                switch (random.Next(3))
                {
                    case 0:
                        mixed.RemoveAt(place);
                        break;
                    case 1:
                        mixed[place] = words[random.Next(words.Length)];
                        break;
                    default:
                        mixed.Insert(place, random.Next(4) switch { 0 => "(", 1 => "Me", 2 => ",", _ => "\n" });
                        break;
                }
            }
            var c = Us();
            var (before, at) = (Calc.State(c.Book), c.Book.History.Position);
            var program = VbaWindowTry.Read(c, VbaWindowTry.Project(Look(), string.Join(' ', mixed)));
            if (!program.CanRun)
            {
                continue;
            }
            ran++;
            Use(c, program, random, 15, bad, string.Join(' ', mixed), f => random.Next(2) == 0 ? f.Find("ok") : null);
            while (c.Book.History.Position != at && c.Book.History.CanUndo)
            {
                c.Book.History.Undo();
            }
            Assert.Equal(before, Calc.State(c.Book));
        }
        Assert.True(bad.Count == 0, string.Join("\n", bad.Take(5)));
        Assert.True(ran > 100, ran.ToString());
    }

    /// <summary>Whether a window looks different is part of what was agreed to.</summary>
    [Fact]
    public void AnotherLookIsAnotherMacro()
    {
        var c = Us();
        string Mark(FormSample look) => VbaWindowTry.Read(c, VbaWindowTry.Project(look, "Private Sub ok_Click()\nRange(\"A1:Z99\").ClearContents\nEnd Sub")).Digest;
        FormSample Asks(string caption) => new FormSample().Put("CommandButton", "ok", caption: caption);
        Assert.Equal(Mark(Asks("Törlés")), Mark(Asks("Törlés")));
        Assert.NotEqual(Mark(Asks("Törlés")), Mark(Asks("Mentés")));
        Assert.NotEqual(Mark(Asks("Törlés")), Mark(new FormSample { Caption = "Más" }.Put("CommandButton", "ok", caption: "Törlés")));
    }
}

/// <summary>Windows that ask for more than anybody has.</summary>
[Collection(nameof(SpeedTests))]
public class VbaWindowStrainTests
{
    /// <summary>Endless work and endless memory by way of a window: each is stopped in time.</summary>
    [Theory]
    [InlineData("Do\nl.AddItem \"x\"\nLoop")]
    [InlineData("Do\nl.AddItem \"x\", 0\nLoop")]
    [InlineData("Dim i\nFor i = 1 To 150000\nl.AddItem i\nNext\nDo\nl.RemoveItem 0\nl.AddItem 1, 0\nLoop")]
    [InlineData("Dim i\nFor i = 1 To 150000\nl.AddItem i\nNext\nDo\nx = l.List\nLoop")]
    [InlineData("Dim i\nFor i = 1 To 150000\nk.AddItem i\nNext\nDo\nk.Value = \"nincs\" & Rnd\nLoop")]
    [InlineData("Dim i, t(1 To 199999, 0)\nDo\nl.List = t\nLoop")]
    [InlineData("Do\nl.AddItem String(1000000, \"x\")\nLoop")]
    [InlineData("Do\na.Text = a.Text & String(1000000, \"x\")\nLoop")]
    [InlineData("Dim s\ns = String(16000000, \"x\")\nDo\nMe.Tag = s & Rnd\na.Tag = s & Rnd\nh.Caption = s & Rnd\nLoop")]
    [InlineData("Do\nControls.Add \"Forms.TextBox.1\"\nLoop")]
    [InlineData("Do\nx = Controls.Add(\"Forms.TextBox.1\").Name\nControls.Remove x\nLoop")]
    [InlineData("Controls.Add \"Forms.MultiPage.1\", \"mp\"\nDo\nControls(\"mp\").Pages.Add\nLoop")]
    [InlineData("Controls.Add \"Forms.TabStrip.1\", \"ts\"\nDo\nControls(\"ts\").Tabs.Add\nControls(\"ts\").Tabs.Remove 0\nLoop")]
    [InlineData("Do\nl.RowSource = \"A1:J200000\"\nl.RowSource = \"\"\nLoop")]
    [InlineData("l.RowSource = \"A1:J200000\"\nDo\nCells(1, 1) = Rnd\nx = l.ListCount\nLoop")]
    [InlineData("a.Text = a.Text & \"x\"\nDo\na.SetFocus\nk.SetFocus\nLoop")]
    [InlineData("Dim k As New Collection\nDo\nk.Add New Ablak\nk(k.Count).Tag = \"x\"\nLoop")]
    [InlineData("Do\nDoEvents\nLoop")]
    [InlineData("k.ColumnWidths = String(1000000, \";\")\nDo\nLoop")]
    public void NoWindowFreezesOrKills(string body)
    {
        var problem = Stopped(new FormSample().Put("TextBox", "a").Put("ComboBox", "k").Put("ListBox", "l").Put("Label", "h").Put("CommandButton", "ok"), "Private Sub ok_Click()\nDim x\n" + body + "\nEnd Sub");
        Assert.True(problem.Key.StartsWith("macro.stop.", StringComparison.Ordinal) && problem.Key != "macro.stop.other" || problem is { Key: "macro.vba.error", Args: [7 or 14, ..] }, problem.Key + " " + string.Join(",", problem.Args));
    }

    /// <summary>Procedures that set each other off, without an end.</summary>
    [Theory]
    [InlineData("Private Sub ok_Click()\na.Text = \"1\"\nEnd Sub\nPrivate Sub a_Change()\nk.Text = a.Text & \"1\"\nEnd Sub\nPrivate Sub k_Change()\na.Text = k.Text & \"1\"\nEnd Sub")]
    [InlineData("Private Sub ok_Click()\na.SetFocus\nEnd Sub\nPrivate Sub a_Enter()\nk.SetFocus\nEnd Sub\nPrivate Sub k_Enter()\na.SetFocus\nEnd Sub")]
    [InlineData("Private Sub ok_Click()\nok.Value = True\nEnd Sub")]
    [InlineData("Private Sub ok_Click()\nCall ok_Click\nEnd Sub")]
    [InlineData("Private Sub ok_Click()\nDim f As New Ablak\nf.Show\nEnd Sub\nPrivate Sub UserForm_Activate()\nIf Tag = \"\" Then Tag = \"x\": Dim f As New Ablak: f.Show\nEnd Sub")]
    [InlineData("Private Sub ok_Click()\nDim f As New Ablak\nf.a = 1\nEnd Sub\nPrivate Sub UserForm_Initialize()\nDim f As New Ablak\nf.a = 1\nEnd Sub")]
    public void NoCircleGoesOnForEver(string code)
    {
        var problem = Stopped(new FormSample().Put("TextBox", "a").Put("ComboBox", "k").Put("CommandButton", "ok"), code);
        Assert.True(problem.Key.StartsWith("macro.stop.", StringComparison.Ordinal) && problem.Key != "macro.stop.other" || problem is { Key: "macro.vba.error", Args: [7 or 28, ..] }, problem.Key + " " + string.Join(",", problem.Args));
    }

    private static VbaProblem Stopped(FormSample look, string code)
    {
        var c = new Calc().Fill("A1", "Név|Érték/a|1");
        var before = Calc.State(c.Book);
        var program = VbaWindowTry.Read(c, VbaWindowTry.Project(look, code));
        Assert.True(program.CanRun, string.Join("; ", program.Problems.Select(VbaTry.Said)));
        var (watch, presses) = (Stopwatch.StartNew(), 0);
        var e = Assert.Throws<VbaStoppedException>(() => new VbaRunner(c.Ed, program, c.S, [Calc.Range("A1")], null, new MacroLimits { Time = TimeSpan.FromSeconds(2), StepTime = TimeSpan.FromSeconds(1), Bytes = 400_000_000 }).RunAll(null, r => presses++ < 200 && r.Press(r.Windows[^1].Find("ok")!)));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(15), watch.Elapsed + " " + e.Problem.Key);
        Assert.Equal(before, Calc.State(c.Book));
        return e.Problem;
    }
}
