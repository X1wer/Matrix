// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Macros;
using Matrix.Sheets.Vba;
using Matrix.Sheets.Vba.Forms;
using Matrix.Sheets.Vba.Run;
using Xunit;
using Module = Matrix.Tests.VbaSample.Module;

namespace Matrix.Tests;

/// <summary>A macro with a window, and a user who does one thing after the other on it. What is told goes into one line.</summary>
internal sealed class VbaWindowTry
{
    private readonly Queue<string> _acts;

    public List<string> Said { get; } = [];

    public VbaRunner Runner { get; }

    public Calc Calc { get; }

    /// <summary>What a handler for every event of a control looks like when it only tells that it was called.</summary>
    public static string Handlers(string control, params string[] events) => string.Concat(events.Select(e => $"Private Sub {control}_{e switch
    {
        "Exit" or "BeforeUpdate" or "DblClick" => e + "(ByVal Cancel As MSForms.ReturnBoolean)", "KeyDown" or "KeyUp" => e + "(ByVal KeyCode As MSForms.ReturnInteger, ByVal Shift As Integer)", "KeyPress" => "KeyPress(ByVal KeyAscii As MSForms.ReturnInteger)",
        "QueryClose" => "QueryClose(Cancel As Integer, CloseMode As Integer)", _ => e + "()",
    }}\n    Mond \"{control}.{e}\"\nEnd Sub\n"));

    public static VbaProject Project(FormSample look, string code, string macro = "Ablak.Show", params Module[] more) => VbaProject.Read(new VbaSample
    {
        Modules = [new Module("Modul1", VbaModuleKind.Standard, ("Public Sub Mond(ByVal s As String)\n    MsgBox s\nEnd Sub\nSub Proba()\n" + macro + "\nEnd Sub").Replace("\r", "")), new Module("Ablak", VbaModuleKind.Form, code.Replace("\r", "")) { Look = look }, .. more],
    }.Build());

    public static VbaProgram Read(Calc c, VbaProject project) => VbaTry.Read(c, project, "Proba");

    public VbaWindowTry(Calc c, VbaProject project, string acts, MacroLimits? limits = null, Func<VbaQuestion, object?>? answer = null)
    {
        Calc = c;
        _acts = new Queue<string>(acts.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        var program = Read(c, project);
        Assert.True(program.CanRun, string.Join("; ", program.Problems.Select(VbaTry.Said)));
        Runner = new VbaRunner(c.Ed, program, c.S, [Calc.Range("A1")], null, limits);
        Runner.RunAll(q =>
        {
            Said.Add(q.Text);
            return answer?.Invoke(q);
        }, _ => _acts.TryDequeue(out var act) && Do(act));
    }

    /// <summary>One thing the user does: "press x", "write x=abc", "tab"… With "!" before it, it is not taken.</summary>
    private bool Do(string act)
    {
        var refused = act.StartsWith('!');
        act = act.TrimStart('!');
        var f = Runner.Windows[^1];
        var cut = act.IndexOf(' ');
        var (what, with) = cut < 0 ? (act, "") : (act[..cut], act[(cut + 1)..]);
        var (name, value) = with.IndexOf('=') is > 0 and var at ? (with[..at], with[(at + 1)..]) : (with, "");
        LiveControl Of() => f.Find(name) ?? throw new ArgumentException(name);
        var taken = what switch
        {
            "press" => Runner.Press(name.Length == 0 ? f.Window : Of()), "twice" => Runner.PressTwice(Of()), "go" => Runner.Go(Of()), "write" => Runner.Write(Of(), value, value.Length, 0), "choose" => Runner.Choose(Of(), int.Parse(value)), "seek" => Runner.Seek(Of(), value),
            "slide" => Runner.Slide(Of(), int.Parse(value), false), "move" => Runner.Slide(Of(), int.Parse(value), true), "stop" => Runner.Stopped(Of()), "up" => Runner.Spin(Of(), true), "down" => Runner.Spin(Of(), false), "turn" => Runner.Turn(Of(), int.Parse(value), true),
            "tab" => Runner.Step(f, false), "back" => Runner.Step(f, true), "enter" => Runner.Enter(f), "esc" => Runner.Escape(f), "close" => Runner.Close(f), "drop" => Runner.Drop(Of()),
            "say" => Note(value.Length > 0 ? Of().Name + "=" + Of().Text : f.Focus?.Name ?? "-"),
            _ => throw new ArgumentException(act),
        };
        Assert.True(taken != refused, act + (refused ? " was taken" : " was not taken"));
        return true;
    }

    private bool Note(string text)
    {
        Said.Add("[" + text + "]");
        return true;
    }

    public override string ToString() => string.Join(" ", Said);
}

/// <summary>
/// Windows of macros at work. The order in which things are told, and what values become, were measured with the controls of Excel (tool "forms-host"): what stands here as expected is what came
/// out there, not what a description says.
/// </summary>
public class VbaWindowTests
{
    private static readonly string[] Box = ["Enter", "Exit", "BeforeUpdate", "AfterUpdate", "Change"], Tick = ["Enter", "Exit", "BeforeUpdate", "AfterUpdate", "Change", "Click"];

    /// <summary>Everything that happens on it is told.</summary>
    private static string All(FormSample look, params (string Name, string Kind)[] controls) => string.Concat(controls.Select(c => VbaWindowTry.Handlers(c.Name, c.Kind switch { "TextBox" or "ScrollBar" or "SpinButton" => Box, "Label" => ["Click"], "CommandButton" => ["Enter", "Exit", "Click"], _ => Tick })));

    private static string Use(FormSample look, string code, string acts, string macro = "Ablak.Show", Calc? on = null, params Module[] more) => new VbaWindowTry(on ?? new Calc(), VbaWindowTry.Project(look, code, macro, more), acts).ToString();

    private static FormSample Two() => new FormSample().Put("TextBox", "a").Put("TextBox", "b").Put("CommandButton", "ok");

    private static readonly (string, string)[] OfTwo = [("a", "TextBox"), ("b", "TextBox"), ("ok", "CommandButton")];

    /// <summary>A workbook for the window test: the window Excel has made, at work; one with every kind of thing on it; one that shows how far a macro is; one that goes wrong.</summary>
    internal static byte[] Workbook()
    {
        const string customers = """
            Option Explicit
            Private Sub UserForm_Initialize()
                Dim v
                For Each v In Array("Szeged", "Pécs", "Miskolc", "Miskolctapolca", "Győr")
                    cboVaros.AddItem v
                Next
                lstCsoport.AddItem "új": lstCsoport.AddItem "törzsvásárló": lstCsoport.AddItem "cég"
                scrSzazalek_Change
            End Sub
            Private Sub scrSzazalek_Change()
                cimSzazalek.Caption = "Százalék: " & scrSzazalek.Value
            End Sub
            Private Sub txtNev_Exit(ByVal Cancel As MSForms.ReturnBoolean)
                If txtNev.Text Like "*#*" Then
                    MsgBox "A névben nem lehet szám.", vbExclamation, "Hibás név"
                    Cancel = True
                End If
            End Sub
            Private Sub lstCsoport_DblClick(ByVal Cancel As MSForms.ReturnBoolean)
                txtMegj.Text = "Csoport: " & lstCsoport.Value
            End Sub
            Private Sub cmdMentes_Click()
                If Trim(txtNev.Text) = "" Then
                    MsgBox "Előbb írd be a nevet.", vbInformation
                    txtNev.SetFocus
                    Exit Sub
                End If
                With Cells(Rows.Count, 1).End(xlUp).Offset(1)
                    .Value = txtNev.Text
                    .Offset(0, 1).Value = cboVaros.Text
                    .Offset(0, 2).Value = IIf(optKp.Value, "készpénz", "kártya")
                    .Offset(0, 3).Value = scrSzazalek.Value
                    .Offset(0, 4).Value = 1234567.5
                End With
                txtNev.Text = ""
                txtNev.SetFocus
            End Sub
            Private Sub cmdMegse_Click()
                Unload Me
            End Sub
            Private Sub UserForm_QueryClose(Cancel As Integer, CloseMode As Integer)
                If CloseMode = vbFormControlMenu And txtNev.Text <> "" Then
                    If MsgBox("Eldobod, amit beírtál?", vbYesNo + vbQuestion) = vbNo Then Cancel = True
                End If
            End Sub
            """;
        const string macros = """
            Sub VevoFelvetele()
                Vevo.Show
            End Sub
            Sub MindenFele()
                Minden.Show
                MsgBox Minden.Tag
            End Sub
            Sub Halado()
                Dim i As Long, t
                Halad.Show vbModeless
                t = Timer
                For i = 1 To 10000000
                    Halad.hol.Caption = i & ". lépés"
                    If Timer > t + 0.2 Then DoEvents: t = Timer
                    If Halad.Megszakit Then Exit For
                Next
                Unload Halad
                Range("G1").Value = "megszakítva"
            End Sub
            Sub Hosszu()
                Rossz.Show
            End Sub
            Sub Reszletek()
                Lassu.Show
            End Sub
            Sub CsakSzoveg()
                Felirat.Show
            End Sub
            """;
        const string all = """
            Private Sub UserForm_Initialize()
                Dim i
                For i = 1 To 40
                    lista.AddItem "sor " & i
                    tobb.AddItem "tétel " & i
                    valaszt.AddItem "választék " & i
                Next
                valaszt.ListIndex = 2
                beir.AddItem "alma": beir.AddItem "barack": beir.AddItem "banán"
            End Sub
            Private Sub kattint_Click()
                kattint.Caption = "Rákattintottál"
            End Sub
            Private Sub szam_Change()
                felirat.Caption = "Szám: " & szam.Value
            End Sub
            Private Sub csakszam_KeyPress(ByVal KeyAscii As MSForms.ReturnInteger)
                If KeyAscii = Asc("k") Then KeyAscii = Asc("0")
                If KeyAscii < 48 Or KeyAscii > 57 Then KeyAscii = 0
            End Sub
            Private Sub tiltott_Enter()
                kesz.SetFocus
            End Sub
            Private Sub kesz_Click()
                Dim i, s
                For i = 0 To tobb.ListCount - 1
                    If tobb.Selected(i) Then s = s & i & ","
                Next
                Tag = jelol.Value & "|" & nyomva.Value & "|" & lista.ListIndex & "|" & s & "|" & valaszt.Text & "|" & beir.Text & "|" & csakszam.Text & "|" & csuszka.Value & "|" & szam.Value & "|" & titok.Text
                Hide
            End Sub
            """;
        const string wrong = "Private Sub mit_Change()\n    Dim t\n    If Left(mit.Text, 2) = \"la\" Then\n        t = Timer\n        Do While Timer < t + 0.25\n        Loop\n    End If\nEnd Sub\nPrivate Sub ment_Click()\n    Cells(Rows.Count, 1).End(xlUp).Offset(1).Value = mit.Text\n    If mit.Text = \"rossz\" Then Range(\"A1\").Value = \"elrontva\": Err.Raise 5\n    If mit.Text = \"sok\" Then\n        Do\n        Loop\n    End If\nEnd Sub";
        const string slow = """
            Private Sub Vár()
                Dim t
                t = Timer
                Do While Timer < t + 0.25
                Loop
            End Sub
            Private Sub UserForm_Initialize()
                Dim i, m
                For i = 1 To 5000
                    nagy.AddItem "sor " & i
                Next
                Set m = Controls.Add("Forms.MultiPage.1", "lapok")
                m.Move 5, 150, 200, 60
                With m.Pages(1).Controls.Add("Forms.ComboBox.1", "hatul")
                    .AddItem "első": .AddItem "második"
                End With
            End Sub
            Private Sub jegy_KeyPress(ByVal KeyAscii As MSForms.ReturnInteger)
                Vár
                If KeyAscii = Asc("k") Then KeyAscii = Asc("0")
                If KeyAscii = Asc("x") Then KeyAscii = 0
            End Sub
            Private Sub gomb_KeyDown(ByVal KeyCode As MSForms.ReturnInteger, ByVal Shift As Integer)
                Vár
                If KeyCode = vbKeyQ Then KeyCode = 0
            End Sub
            Private Sub csere_Click()
                Set kep.Picture = masik.Picture
            End Sub
            Private Sub mind_Click()
                Dim i
                For i = 0 To nagy.ListCount - 1
                    nagy.Selected(i) = True
                Next
            End Sub
            Private Sub lapoz_Click()
                Controls("lapok").Value = 1
                Controls("hatul").DropDown
            End Sub
            Private Sub szines_MouseMove(ByVal Button As Integer, ByVal Shift As Integer, ByVal X As Single, ByVal Y As Single)
                szines.Tag = szines.Tag & "s"
            End Sub
            Private Sub UserForm_MouseMove(ByVal Button As Integer, ByVal Shift As Integer, ByVal X As Single, ByVal Y As Single)
                szines.Tag = szines.Tag & "u"
            End Sub
            """;
        var forms = VbaFormTests.OfExcel().Forms;
        return VbaSample.Workbook(new VbaSample
        {
            CodePage = 1250,
            Modules =
            [
                new Module("ThisWorkbook", VbaModuleKind.Document, ""), new Module("Munka1", VbaModuleKind.Document, ""), new Module("Modul1", VbaModuleKind.Standard, macros.Replace("\r", "")),
                new Module("Vevo", VbaModuleKind.Form, customers.Replace("\r", "")) { Streams = forms["Vevo"] },
                new Module("Minden", VbaModuleKind.Form, all.Replace("\r", ""))
                {
                    Look = new FormSample { Caption = "Mindenféle", Width = 9000, Height = 10800 }
                        .Put("Label", "felirat", caption: "Szám:").Put("CheckBox", "jelol", caption: "Jelölőnégyzet", how: "letter=J").Put("ToggleButton", "nyomva", caption: "Benyomva marad").Put("OptionButton", "egyik", "1", "Egyik").Put("OptionButton", "masik", caption: "Másik")
                        .Put("ComboBox", "valaszt", how: "list").Put("ComboBox", "beir").Put("TextBox", "csakszam").Put("ScrollBar", "csuszka", "10").Put("SpinButton", "szam", "5").Put("TextBox", "titok", how: "password").Put("Label", "kattint", caption: "Kattints ide").Put("TextBox", "tiltott").Put("CommandButton", "kesz", caption: "Kész", how: "letter=K")
                        .Frame("ket", 3800, 200, new FormSample { First = 30, Width = 4500, Height = 4000 }.Put("ListBox", "lista").Put("Label", "koz", caption: "", how: "hidden").Put("Label", "koz2", caption: "", how: "hidden").Put("ListBox", "tobb", how: "several")),
                },
                new Module("Halad", VbaModuleKind.Form, "Public Megszakit As Boolean\nPrivate Sub elég_Click()\nMegszakit = True\nEnd Sub") { Look = new FormSample { Caption = "Dolgozom", Width = 6000, Height = 2500 }.Put("Label", "hol", caption: "Indul…").Put("CommandButton", "elég", caption: "Elég volt") },
                new Module("Rossz", VbaModuleKind.Form, wrong) { Look = new FormSample { Caption = "Elromlik", Width = 6000, Height = 2500 }.Put("TextBox", "mit").Put("CommandButton", "ment", caption: "Mentés", how: "default") },
                new Module("Lassu", VbaModuleKind.Form, slow.Replace("\r", ""))
                {
                    Look = new FormSample { Caption = "Részletek", Width = 9000, Height = 9000 }.Put("TextBox", "jegy").Put("TextBox", "gomb").Put("ListBox", "nagy", how: "several").Put("CommandButton", "mind", caption: "Mind").Put("CommandButton", "csere", caption: "Csere").Put("CommandButton", "lapoz", caption: "Lapoz")
                        .Put("Label", "szines", caption: "Színes").Image("kep", 5500, 400, FormSample.Bitmap(8, 8, 250, 0, 0)).Image("masik", 7000, 400, FormSample.Bitmap(8, 8, 0, 0, 250)),
                },
                new Module("Felirat", VbaModuleKind.Form, "Private Sub UserForm_KeyDown(ByVal KeyCode As MSForms.ReturnInteger, ByVal Shift As Integer)\nszoveg.Caption = szoveg.Caption & KeyCode & \" \"\nEnd Sub") { Look = new FormSample { Caption = "Csak szöveg", Width = 6000, Height = 2500 }.Put("Label", "szoveg", caption: "") },
            ],
        }.Build());
    }

    [Fact]
    public void TheSampleRuns()
    {
        var project = VbaProject.Of(Matrix.Sheets.Files.XlsxReader.Read(Workbook(), System.Globalization.CultureInfo.GetCultureInfo("hu-HU")))!;
        Assert.True(project.IsWhole);
        var c = new Calc("hu-HU");
        var macros = project.Modules.First(m => m.Kind == VbaModuleKind.Standard);
        foreach (var p in macros.Procedures)
        {
            var program = new VbaCompiler(project, c.Book).Compile(macros, p);
            Assert.True(program.CanRun && program.HasWindows, p.Name + ": " + string.Join("; ", program.Problems.Select(VbaTry.Said)));
        }
    }

    // ---- What the user does ----

    [Theory]
    [InlineData("", "a.Enter")]
    [InlineData("write a=x; tab; say", "a.Enter a.Change a.BeforeUpdate a.AfterUpdate a.Exit b.Enter [b]")]
    [InlineData("tab; back; say", "a.Enter a.Exit b.Enter b.Exit a.Enter [a]")]
    [InlineData("write a=w; press ok; say", "a.Enter a.Change a.BeforeUpdate a.AfterUpdate a.Exit ok.Enter ok.Click [ok]")]
    [InlineData("enter; enter; enter; say", "a.Enter a.Exit b.Enter b.Exit ok.Enter ok.Click [ok]")]
    [InlineData("tab; tab; tab; say", "a.Enter a.Exit b.Enter b.Exit ok.Enter ok.Exit a.Enter [a]")]
    // Esc brings back what stood there, and that is a change; nothing counts as changed then.
    [InlineData("write a=q; esc; say a=; tab", "a.Enter a.Change a.Change [a=] a.Exit b.Enter")]
    public void FromOneToTheNext(string acts, string said) => Assert.Equal(said, Use(Two(), All(Two(), OfTwo), acts.Replace("say a=", "say a=1")));

    [Fact]
    public void ButtonsForEnterAndEsc()
    {
        FormSample Look(string ok) => new FormSample().Put("TextBox", "a").Put("CommandButton", "ok", how: ok).Put("CommandButton", "no", how: "cancel");
        (string, string)[] all = [("a", "TextBox"), ("ok", "CommandButton"), ("no", "CommandButton")];
        Assert.Equal("a.Enter a.Change a.BeforeUpdate a.AfterUpdate a.Exit ok.Enter ok.Click", Use(Look("default"), All(null!, all), "write a=z; enter"));
        Assert.Equal("a.Enter a.Change a.Change a.Exit no.Enter no.Click", Use(Look("default"), All(null!, all), "write a=q; esc"));
        // One that leaves the keyboard where it is: with the mouse it does, with Enter it does not.
        Assert.Equal("a.Enter a.Change ok.Click [a]", Use(Look("nofocus"), All(null!, all), "write a=u; press ok; say"));
        Assert.Equal("a.Enter a.Change a.BeforeUpdate a.AfterUpdate a.Exit ok.Enter ok.Click", Use(Look("default nofocus"), All(null!, all), "write a=e; enter"));
        // One that cannot be used is passed over.
        Assert.Equal("a.Enter a.Exit no.Enter", Use(Look("default off"), All(null!, all), "enter"));
        // With another one in hand, Enter presses that.
        Assert.Equal("a.Enter a.Exit ok.Enter ok.Exit no.Enter no.Click", Use(Look("default"), All(null!, all), "tab; tab; enter"));
    }

    [Fact]
    public void ChangesCanBeRefused()
    {
        const string exit = "Private Sub a_Exit(ByVal Cancel As MSForms.ReturnBoolean)\nMond \"a.Exit\"\nCancel = Len(a) < 3\nEnd Sub\n", update = "Private Sub a_BeforeUpdate(ByVal Cancel As MSForms.ReturnBoolean)\nMond \"a.BeforeUpdate\"\nIf Not IsNumeric(a.Text) Then Cancel = True\nEnd Sub\n";
        var rest = VbaWindowTry.Handlers("a", "AfterUpdate") + VbaWindowTry.Handlers("ok", "Enter", "Click");
        Assert.Equal("a.BeforeUpdate a.AfterUpdate a.Exit [a] a.Exit [a] a.BeforeUpdate a.AfterUpdate a.Exit ok.Enter ok.Click", Use(Two(), exit + VbaWindowTry.Handlers("a", "BeforeUpdate") + rest, "write a=xy; press ok; say; tab; say; write a=xyz; press ok"));
        Assert.Equal("a.BeforeUpdate [a] a.BeforeUpdate [a] a.BeforeUpdate a.AfterUpdate a.Exit ok.Enter ok.Click", Use(Two(), update + VbaWindowTry.Handlers("a", "Exit") + rest, "write a=xy; tab; say; press ok; say; write a=12; press ok"));
    }

    [Theory]
    [InlineData("press c; press c", "c.Enter c.Change c.Click c.BeforeUpdate c.AfterUpdate c.Change c.Click c.BeforeUpdate c.AfterUpdate")]
    [InlineData("press o; press p; press p", "c.Enter c.Exit o.Enter o.Change o.Click o.BeforeUpdate o.AfterUpdate o.Exit p.Enter o.Change p.Change p.Click p.BeforeUpdate p.AfterUpdate")]
    [InlineData("press g", "c.Enter c.Exit g.Enter g.Change g.Click g.BeforeUpdate g.AfterUpdate")]
    // Neither yes nor no is no "Click".
    [InlineData("press h; press h; press h", "c.Enter c.Exit h.Enter h.Change h.BeforeUpdate h.AfterUpdate h.Change h.Click h.BeforeUpdate h.AfterUpdate h.Change h.Click h.BeforeUpdate h.AfterUpdate")]
    // One that is locked does not even take the keyboard.
    [InlineData("press z; say", "c.Enter [c]")]
    public void BoxesAreTicked(string acts, string said)
    {
        var look = new FormSample().Put("CheckBox", "c").Put("OptionButton", "o").Put("OptionButton", "p").Put("ToggleButton", "g").Put("CheckBox", "h", how: "three").Put("CheckBox", "z", how: "locked").Put("OptionButton", "q", how: "group=más");
        Assert.Equal(said, Use(look, All(look, ("c", "CheckBox"), ("o", "OptionButton"), ("p", "OptionButton"), ("g", "ToggleButton"), ("h", "CheckBox"), ("z", "CheckBox"), ("q", "OptionButton")), acts));
    }

    [Theory]
    [InlineData("choose l=0; choose l=0; choose l=1", "l.Enter l.Change l.Click l.BeforeUpdate l.AfterUpdate l.Change l.Click l.BeforeUpdate l.AfterUpdate")]
    [InlineData("choose l=1; twice l", "l.Enter l.Change l.Click l.BeforeUpdate l.AfterUpdate l.DblClick")]
    [InlineData("go m; choose m=2; choose m=2", "l.Enter l.Exit m.Enter m.Change m.BeforeUpdate m.AfterUpdate m.Change m.BeforeUpdate m.AfterUpdate")]
    [InlineData("go k; choose k=1; tab", "l.Enter l.Exit k.Enter k.Change k.Click k.BeforeUpdate k.AfterUpdate k.Exit l.Enter")]
    // What is typed is made whole; the first letter alone is no "Click".
    [InlineData("go k; write k=b; say k=1; write k=ba; write k=ban; say k=1; write k=banx; say k=1", "l.Enter l.Exit k.Enter k.Change [k=barack] k.Change k.Click [k=banán] k.Change [k=banx]")]
    [InlineData("seek l=b; seek l=b; seek l=b; seek l=c", "l.Enter l.Change l.Click l.BeforeUpdate l.AfterUpdate l.Change l.Click l.BeforeUpdate l.AfterUpdate l.Change l.Click l.BeforeUpdate l.AfterUpdate l.Change l.Click l.BeforeUpdate l.AfterUpdate")]
    public void LinesAreChosen(string acts, string said)
    {
        var look = new FormSample().Put("ListBox", "l").Put("ListBox", "m", how: "several").Put("ComboBox", "k");
        var code = All(look, ("l", "ListBox"), ("m", "ListBox"), ("k", "ComboBox")) + VbaWindowTry.Handlers("l", "DblClick") + "Private Sub UserForm_Initialize()\nDim x\nFor Each x In Array(\"alma\", \"barack\", \"banán\", \"citrom\")\nl.AddItem x\nm.AddItem x\nk.AddItem x\nNext\nEnd Sub\n";
        Assert.Equal(said, Use(look, code, acts));
    }

    [Theory]
    [InlineData("up s; down s; down s; tab", "s.Enter s.Change s.SpinUp s.Change s.SpinDown s.SpinDown s.BeforeUpdate s.AfterUpdate s.Exit r.Enter")]
    [InlineData("go r; slide r=5; slide r=5; move r=7; move r=9; stop r; slide r=500; tab", "s.Enter s.Exit r.Enter r.Change r.Scroll r.Scroll r.Change r.Change r.BeforeUpdate r.AfterUpdate r.Exit s.Enter")]
    public void BarsAreMoved(string acts, string said)
    {
        var look = new FormSample().Put("SpinButton", "s").Put("ScrollBar", "r");
        Assert.Equal(said, Use(look, All(look, ("s", "SpinButton"), ("r", "ScrollBar")) + VbaWindowTry.Handlers("s", "SpinUp", "SpinDown") + VbaWindowTry.Handlers("r", "Scroll"), acts));
    }

    [Fact]
    public void FramesAreGoneThrough()
    {
        var look = new FormSample().Put("TextBox", "x").Frame("fr", 4000, 200, new FormSample { First = 20 }.Put("TextBox", "y1").Put("TextBox", "y2")).Put("CommandButton", "b");
        var code = All(look, ("x", "TextBox"), ("y1", "TextBox"), ("y2", "TextBox"), ("b", "CommandButton")) + VbaWindowTry.Handlers("fr", "Enter", "Exit");
        // Whoever stands in a frame does not hear that the keyboard leaves the frame; that its change counts is told late.
        Assert.Equal("x.Enter x.Exit fr.Enter y1.Enter y1.Change y1.BeforeUpdate y1.AfterUpdate y1.Exit y2.Enter y2.Change fr.Exit b.Enter y2.BeforeUpdate y2.AfterUpdate b.Exit fr.Enter [y2] fr.Exit b.Enter b.Click", Use(look, code, "tab; write y1=q; tab; write y2=w; tab; back; say; press b"));
        // Back into the frame, but to another one in it.
        Assert.Equal("x.Enter x.Exit fr.Enter y1.Enter y1.Exit y2.Enter fr.Exit x.Enter x.Exit fr.Enter y2.Exit y1.Enter", Use(look, code, "tab; tab; go x; go y1"));
    }

    // ---- What the macros do ----

    [Theory]
    // Texts.
    [InlineData("TextBox", "x.Value = \"abc\"\nx.Value = \"abc\"\nx.Text = \"d\"\nMond x.Text & x.SelStart & x.TextLength", "x.Change x.Change d11")]
    [InlineData("TextBox", "x = 5\nMond x & TypeName(x.Value)\nx = 1.5\nMond x\nx = True\nMond x\nx = Empty\nMond \"[\" & x & \"]\"\nx = Null\nx = #12/25/2026 10:05:00 AM#\nMond x\nx = #12/25/2026#\nMond x", "x.Change 5String x.Change 1.5 x.Change TRUE x.Change [] x.Change 12/25/2026 10:05:00 AM x.Change 12/25/2026")]
    [InlineData("TextBox", "x.MultiLine = True\nx = \"a\" & vbLf & \"b\"\nMond Len(x) & x.SelStart\nx.SelStart = 1\nx.SelLength = 99\nMond x.SelLength & Asc(x.SelText)\nx.SelText = \"QQ\"\nMond x & x.SelStart", "x.Change 44 313 x.Change aQQ3")]
    [InlineData("TextBox", "x.MaxLength = 3\nx = \"abcdef\"\nMond x\nx.Enabled = False\nx = \"z\"\nx.Locked = True\nx = \"y\"\nMond x", "x.Change abcdef x.Change x.Change y")]
    [InlineData("TextBox", "On Error Resume Next\nx.SelStart = -1\nMond Err.Number\nErr.Clear\nx.Width = -1\nMond Err.Number\nErr.Clear\nx.Text = Null\nMond Err.Number", "380 380 94")]
    // Yes, no and neither.
    [InlineData("CheckBox", "x = True\nx = True\nx = False\nx = Null\nMond IsNull(x.Value)\nx = 1\nMond x\nx = 0\nx = \"x\"\nMond IsNull(x)\nx = \"True\"\nx = \"0\"\nx = 5\nMond IsNull(x.Value)", "x.Change x.Click x.Change x.Click x.Change True x.Change x.Click True x.Change x.Click x.Change True x.Change x.Click x.Change x.Click x.Change True")]
    [InlineData("OptionButton", "x = True\nx = False\nx = Null\nx = True", "x.Change x.Click x.Change x.Change x.Change x.Click")]
    [InlineData("CommandButton", "Mond x.Value\nx = True\nMond x\nx = False", "False x.Click False")]
    // Bars.
    [InlineData("ScrollBar", "Mond x.Min & x.Max\nx.Max = 10\nx = 5\nx = 5\nx = 2.5\nMond x\nx = 3.5\nMond x\nx.Max = 3\nMond x\nx.Min = 6\nx = 4\nOn Error Resume Next\nx = 99\nMond Err.Number & x", "0100 x.Change x.Change 2 x.Change 4 x.Change 3 x.Change 3804")]
    public void ValuesArePutIntoThem(string kind, string body, string said)
    {
        var look = new FormSample().Put("CommandButton", "gomb").Put(kind, "x");
        Assert.Equal(said, Use(look, All(look, ("x", kind)) + "Private Sub UserForm_Initialize()\n" + body + "\nEnd Sub", ""));
    }

    [Theory]
    [InlineData("Mond IsNull(x.Value) & x.Text & x.ListIndex & x.ListCount\nx.AddItem \"egy\"\nx.AddItem \"kettő\"\nx.AddItem 3\nx.AddItem 4.5\nMond x.List(0) & TypeName(x.List(2)) & x.List(3, 0) & IsNull(x.List(0, 1)) & UBound(x.List, 1) & UBound(x.List, 2)", "True-10 egyString4.5True39")]
    [InlineData("F x\nx.ListIndex = 1\nx.ListIndex = 1\nMond x & x.Text & x.Selected(1) & x.Selected(0)\nx.Value = \"egy\"\nx.Value = 3\nMond x.ListIndex\nx.Text = \"KETTŐ\"\nMond x\nx.ListIndex = -1\nMond IsNull(x)", "x.Change x.Click kettőkettőTrueFalse x.Change x.Click x.Change x.Click 2 x.Change x.Click kettő x.Change True")]
    [InlineData("F x\nx.Selected(2) = True\nx.Selected(1) = True\nMond x.ListIndex\nx.Selected(1) = False\nMond x.ListIndex\nx.ListIndex = 1\nx.Value = Null\nMond x.ListIndex", "x.Change x.Click x.Change x.Click 1 x.Change -1 x.Change x.Click x.Change -1")]
    // Lines come and go, and the one that is chosen stays the same one.
    [InlineData("F x\nx.ListIndex = 1\nx.AddItem \"új\", 0\nMond x & x.ListIndex\nx.AddItem \"vége\", 4\nx.RemoveItem 0\nMond x & x.ListIndex\nx.RemoveItem 1\nMond x & x.ListIndex\nx.List(1) = \"q\"\nMond x", "x.Change x.Click kettő2 kettő1 x.Change x.Click 31 x.Change x.Click q")]
    [InlineData("F x\nx.ListIndex = 2\nx.RemoveItem 2\nMond x & x.ListIndex\nx.Clear\nMond x.ListIndex & x.ListCount\nx.Clear", "x.Change x.Click x.Change x.Click kettő1 x.Change -10")]
    // Arrays.
    [InlineData("x.List = Array(\"a\", 2, 3.5, True, Empty)\nMond x.ListCount & TypeName(x.List(1)) & TypeName(x.List(2)) & UBound(x.List, 2)\nx.ColumnCount = 2\nDim t(1, 1)\nt(0, 0) = \"a\"\nt(0, 1) = 1\nt(1, 0) = \"b\"\nt(1, 1) = 2\nx.List = t\nx.ListIndex = 1\nMond x.Column(1) & x.Column(0, 0) & x.Column(1, 0) & UBound(x.Column, 2)\nx.BoundColumn = 2\nMond x.Value + 1 & x.Text\nx.BoundColumn = 0\nMond x.Value\nx.TextColumn = 2\nMond x.Text", "5IntegerDouble0 x.Change x.Click 2a11 3b 1 2")]
    [InlineData("Dim t(1, 2)\nt(0, 0) = \"a\"\nt(0, 1) = \"b\"\nt(0, 2) = \"c\"\nt(1, 0) = 1\nt(1, 1) = 2\nt(1, 2) = 3\nx.Column = t\nMond x.ListCount & x.List(2, 0) & x.List(2, 1)\nx.ColumnWidths = \"0;30\"\nx.ColumnCount = 2\nMond x.ColumnWidths\nx.ListIndex = 0\nMond x.Text & x.Value", "3c3 0 pt;30 pt x.Change x.Click 1a")]
    [InlineData("F x\nOn Error Resume Next\nx.Value = \"nincs\"\nMond Err.Number\nErr.Clear\nx.ListIndex = 9\nMond Err.Number\nErr.Clear\nMond x.List(9)\nMond Err.Number\nErr.Clear\nx.AddItem \"q\", 9\nMond Err.Number\nErr.Clear\nx.List = \"abc\"\nMond Err.Number\nErr.Clear\nx.List(0, 12) = 1\nMond Err.Number", "380 380 381 -2147024809 381 380")]
    [InlineData("F x\nx.MultiSelect = 1\nMond IsNull(x) & x.ListIndex\nx.Selected(2) = True\nx.Selected(2) = True\nx.ListIndex = 1\nMond x.Selected(2) & x.Selected(1) & x.ListIndex\nx.RemoveItem 0\nMond x.Selected(1)", "True0 x.Change x.Change TrueFalse1 True")]
    public void ListsAreFilled(string body, string said)
    {
        var look = new FormSample().Put("CommandButton", "gomb").Put("ListBox", "x");
        Assert.Equal(said, Use(look, All(look, ("x", "ListBox")) + "Private Sub F(l As MSForms.ListBox)\nl.AddItem \"egy\"\nl.AddItem \"kettő\"\nl.AddItem \"3\"\nEnd Sub\nPrivate Sub UserForm_Initialize()\n" + body + "\nEnd Sub", ""));
    }

    [Theory]
    [InlineData("", "F\nx.ListIndex = 1\nMond x & x.ListIndex & x.MatchFound\nx = \"egy\"\nx = \"más\"\nMond x & x.ListIndex\nx = 3\nx.Text = \"KETTŐ\"\nMond x\nx = \"\"\nMond x.ListIndex", "x.Change x.Click kettő1True x.Change x.Click x.Change más-1 x.Change x.Click x.Change x.Click kettő x.Change -1")]
    [InlineData("", "F\nx.ListIndex = 0\nx.RemoveItem 0\nMond x & x.ListIndex\nx.ListIndex = 0\nx.Clear\nMond \"[\" & x & \"]\"\nx = \"abc\"\nx.Clear\nMond x", "x.Change x.Click x.Change egy-1 x.Change x.Click x.Change [] x.Change abc")]
    [InlineData("list", "F\nx = \"egy\"\nx = \"\"\nMond x.ListIndex\nOn Error Resume Next\nx = \"más\"\nMond Err.Number & x.ListIndex", "x.Change x.Click x.Change -1 380-1")]
    // The words of one column are shown, the value is another one.
    [InlineData("columns=2 bound=2", "x.AddItem \"Szeged\"\nx.List(0, 1) = \"6720\"\nx.AddItem \"Pécs\"\nx.List(1, 1) = \"7621\"\nx.Value = \"7621\"\nMond x.Text & x.Value & x.Column(1)\nOn Error Resume Next\nx = \"Szeged\"\nMond Err.Number\nx.Text = \"Szeged\"\nMond x", "x.Change x.Click Pécs76217621 380 x.Change x.Click 6720")]
    public void BoxesWithLists(string how, string body, string said)
    {
        var look = new FormSample().Put("CommandButton", "gomb").Put("ComboBox", "x", how: how);
        Assert.Equal(said, Use(look, All(look, ("x", "ComboBox")) + "Private Sub F()\nx.AddItem \"egy\"\nx.AddItem \"kettő\"\nx.AddItem \"3\"\nEnd Sub\nPrivate Sub UserForm_Initialize()\n" + body + "\nEnd Sub", ""));
    }

    // ---- Opening, closing ----

    /// <summary>
    /// The same windows as in Excel, where the tool "forms-run" has shown them: a macro uses them, for nobody does anything on them. What they say has to come in the same order.
    /// </summary>
    [Fact]
    public void WindowsSpeakInTheOrderOfExcel()
    {
        using var reader = new StreamReader(typeof(VbaWindowTests).Assembly.GetManifestResourceStream("windows-by-excel.txt")!);
        var parts = System.Text.RegularExpressions.Regex.Split(reader.ReadToEnd().Replace("\r", ""), "(?m)^=== (\\w+)\\n");
        string Part(string name) => parts[Array.IndexOf(parts, name) + 1];
        var wrong = new List<string>();
        foreach (var line in Part("said").Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var which = line[3..line.IndexOf(" | ", StringComparison.Ordinal)];
            var c = new Calc();
            c.Ed.RenameSheet(c.S, "Munka1");
            c.Ed.RenameSheet(c.Ed.AddSheet(1), "Naplo");
            c.Ed.SetStyle(c.Book.Sheets[1], [Calc.Range("A1:A300")], new Matrix.Sheets.Model.StyleChange { Format = "@" });
            var look = new FormSample().Put("TextBox", "T1", how: which == "design-bound" ? "source=Munka1!A1" : "").Put("TextBox", "T2").Put("CommandButton", "B1").Put("CheckBox", "C1").Put("ListBox", "L1").Put("ScrollBar", "S1").Put("ComboBox", "K1").Put("OptionButton", "O1");
            var project = VbaProject.Read(new VbaSample
            {
                Modules = [new Module("Module1", VbaModuleKind.Standard, Part("Module1") + "Sub Proba()\nMain \"" + which + "\"\nEnd Sub\n"), new Module("F", VbaModuleKind.Form, Part("F")) { Look = look }, new Module("G", VbaModuleKind.Form, Part("G")) { Look = new FormSample() }],
            }.Build());
            var program = VbaTry.Read(c, project, "Proba");
            Assert.True(program.CanRun, string.Join("; ", program.Problems.Select(VbaTry.Said)));
            string own;
            try
            {
                new VbaRunner(c.Ed, program, c.S, [Calc.Range("A1")]).RunAll();
                own = string.Join(" | ", Enumerable.Range(0, 200).Select(row => c.Book.FindSheet("Naplo")!.ValueAt(row, 0)).TakeWhile(v => !v.IsEmpty).Select(v => v.ToString()));
            }
            catch (VbaStoppedException e)
            {
                own = VbaTry.Said(e.Problem);
            }
            // A window that is hidden and never closed hears in Excel, behind everything else, that it is not in front any more; here it does not.
            if (own != line.Replace(" | G deactivate", "", StringComparison.Ordinal))
            {
                wrong.Add("Excel: " + line + "\nhere:  " + own);
            }
        }
        Assert.True(wrong.Count == 0, string.Join("\n\n", wrong));
    }

    [Fact]
    public void WindowsBeginAndEnd()
    {
        var code = VbaWindowTry.Handlers("UserForm", "Initialize", "Activate", "QueryClose", "Terminate", "Deactivate") + VbaWindowTry.Handlers("a", "Enter") + "Private Sub ok_Click()\nMond \"ok\"\nUnload Me\nEnd Sub\n";
        Assert.Equal("elõ UserForm.Initialize a.Enter UserForm.Activate ok UserForm.QueryClose UserForm.Terminate utó".Replace('õ', 'ő'), Use(Two(), code, "press ok", "Mond \"elő\"\nAblak.Show\nMond \"utó\""));
        // The button at the corner.
        Assert.Equal("UserForm.Initialize a.Enter UserForm.Activate UserForm.QueryClose UserForm.Terminate utó", Use(Two(), code, "close", "Ablak.Show\nMond \"utó\""));
        // "Load" only makes it; to name something on it is enough as well. Another "Show" does not begin anew.
        Assert.Equal("UserForm.Initialize 1 abc a.Enter UserForm.Activate 0 abc UserForm.Activate UserForm.QueryClose UserForm.Terminate UserForm.Initialize [] 1", Use(Two(), code + "Private Sub b_Change()\nMe.Hide\nEnd Sub", "write b=x; close",
            "Load Ablak\nMond UserForms.Count\nAblak.a = \"abc\"\nMond Ablak.a\nAblak.Show\nMond Ablak.Visible + 0\nMond Ablak.a\nAblak.Show\nMond \"[\" & Ablak.a & \"]\"\nMond VBA.UserForms.Count"));
    }

    [Fact]
    public void ClosingCanBeRefused()
    {
        const string code = "Public Volt As Boolean\nPrivate Sub UserForm_QueryClose(Cancel As Integer, CloseMode As Integer)\nMond CloseMode\nIf CloseMode = vbFormControlMenu Then Cancel = True\nEnd Sub\nPrivate Sub ok_Click()\nVolt = True\nMe.Hide\nEnd Sub\n";
        Assert.Equal("0 [a] True 1 False", Use(Two(), code, "close; say; press ok", "Ablak.Show\nMond Ablak.Volt\nUnload Ablak\nMond Ablak.Volt"));
        Assert.Equal("a.BeforeUpdate a.AfterUpdate a.Exit", Use(Two(), VbaWindowTry.Handlers("a", "BeforeUpdate", "AfterUpdate", "Exit"), "write a=x; close"));
    }

    [Fact]
    public void ThereCanBeSeveralOfThem()
    {
        const string code = "Public Eredmeny As String\nPrivate Sub ok_Click()\nEredmeny = a.Text & \"!\"\nHide\nEnd Sub\nPrivate Sub UserForm_Terminate()\nMond \"vége \" & Caption\nEnd Sub\n";
        Assert.Equal("egy!- vége Első egy!kettő! vége Ablak", Use(Two(), code, "write a=egy; press ok; write a=kettő; press ok", """
            Dim f As Ablak, g As New Ablak, s As String
            Set f = New Ablak
            f.Caption = "Első"
            f.Show
            s = f.Eredmeny
            Mond s & "-"
            Set f = Nothing
            g.Show
            Mond s & g.Eredmeny
            """));
        // "With New", as a function that asks for something.
        Assert.Equal("alma! vége Ablak alma!", Use(Two(), code, "write a=alma; press ok", "Mond Kerdez\nEnd Sub\nFunction Kerdez() As String\nWith New Ablak\n.Show\nKerdez = .Eredmeny\nMond Kerdez\nEnd With\nEnd Function\nSub X()"));
    }

    [Fact]
    public void OneOpensAnother()
    {
        var other = new Module("Masik", VbaModuleKind.Form, (VbaWindowTry.Handlers("UserForm", "Initialize", "Activate", "QueryClose") + "Private Sub t_Change()\nAblak.a = t.Text\nEnd Sub\n").Replace("\r", "")) { Look = new FormSample().Put("TextBox", "t") };
        var code = VbaWindowTry.Handlers("UserForm", "Activate", "Deactivate") + "Private Sub ok_Click()\nMasik.Show\nMond \"vissza \" & a\nEnd Sub\n";
        Assert.Equal("UserForm.Activate UserForm.Initialize UserForm.Deactivate UserForm.Activate UserForm.QueryClose vissza xy UserForm.Activate [ok] utó", Use(Two(), code, "press ok; write t=xy; close; say; close", "Ablak.Show\nMond \"utó\"", null, other));
    }

    /// <summary>The windows that wait to be told are told once each, also when a procedure of one of them gives the others a turn.</summary>
    [Fact]
    public void AWindowThatIsToldMayGiveTheOthersATurn()
    {
        Module Other(string name) => new(name, VbaModuleKind.Form, "Private Sub UserForm_Activate()\nMond \"" + name + "\"\nEnd Sub\nPrivate Sub UserForm_Deactivate()\nDoEvents\nMond \"-" + name + "\"\nEnd Sub\n") { Look = Two() };
        var told = Use(Two(), "Private Sub UserForm_Deactivate()\nDoEvents\nMond \"-Ablak\"\nEnd Sub\n", "", "Ablak.Show vbModeless\nMasik.Show vbModeless\nHarmadik.Show vbModeless\nDoEvents\nMond \"utó\"", null, Other("Masik"), Other("Harmadik"));
        Assert.Contains("Harmadik", told, StringComparison.Ordinal);
        Assert.Contains("utó", told, StringComparison.Ordinal);
        Assert.Single(told.Split(' '), x => x == "-Ablak");
        Assert.Single(told.Split(' '), x => x == "-Masik");
    }

    [Fact]
    public void OneThatDoesNotWait()
    {
        // The macro goes on behind it, and it is still there when the macro is over; then what is done on it is heard all the same.
        const string code = "Private Sub ok_Click()\nMond \"nyomva\"\nIf a = \"\" Then a = \"x\" Else Unload Me\nEnd Sub\n";
        Assert.Equal("utó nyomva nyomva", Use(Two(), code, "press ok; press ok", "Ablak.Show vbModeless\nMond \"utó\""));
        var c = new Calc();
        var t = new VbaWindowTry(c, VbaWindowTry.Project(Two(), "Private Sub a_Change()\nRange(\"B1\") = a\nEnd Sub", "Ablak.Show False\nRange(\"A1\") = 1"), "write a=q; write a=qq; close");
        Assert.Equal("1|qq", c["A1"] + "|" + c["B1"]);
        // Every turn of the user is a step of its own.
        Assert.True(t.Runner.HasKept);
        c.Book.History.Undo();
        Assert.Equal("1|q", c["A1"] + "|" + c["B1"]);
        // Beside one that waits, there is none that does not.
        Assert.Equal("401 400", Use(Two(), "Private Sub ok_Click()\nOn Error Resume Next\nMasik.Show 0\nMond Err.Number\nErr.Clear\nMe.Show\nMond Err.Number\nEnd Sub", "press ok; close", "Ablak.Show", null, new Module("Masik", VbaModuleKind.Form, "") { Look = Two() }));
    }

    [Fact]
    public void WhatWasDoneStaysWhenALaterStepFails()
    {
        var c = new Calc().Fill("A1", "eredeti");
        const string code = "Private Sub ok_Click()\nCells(Rows.Count, 1).End(xlUp).Offset(1) = a\nIf a = \"rossz\" Then Cells(1, 1) = \"elrontva\": Cells(0, 0) = 1\nEnd Sub";
        var e = Assert.Throws<VbaStoppedException>(() => new VbaWindowTry(c, VbaWindowTry.Project(Two(), code, "Range(\"C1\") = \"fej\"\nAblak.Show"), "write a=egy; press ok; write a=kettő; press ok; write a=rossz; press ok"));
        Assert.StartsWith("macro.vba.error", e.Problem.Key);
        Assert.Equal("eredeti|egy|kettő||fej", string.Join("|", new[] { "A1", "A2", "A3", "A4", "C1" }.Select(x => c[x])));
        Assert.False(c.Book.History.IsRunning);
        c.Book.History.Undo();
        Assert.Equal("eredeti|egy||", string.Join("|", new[] { "A1", "A2", "A3", "A4" }.Select(x => c[x])));
        c.Book.History.Undo();
        c.Book.History.Undo();
        Assert.Equal("eredeti||", string.Join("|", new[] { "A1", "A2", "C1" }.Select(x => c[x])));
        // The user stops it while it waits: the same, and before its first window everything goes back.
        var d = new Calc();
        Assert.True(new VbaWindowTry(d, VbaWindowTry.Project(Two(), code, "Range(\"C1\") = \"fej\"\nAblak.Show\nRange(\"C2\") = 1"), "write a=egy; press ok").Runner.HasKept);
        Assert.Equal("egy|fej|", string.Join("|", new[] { "A2", "C1", "C2" }.Select(x => d[x])));
    }

    // ---- Names, things, lists of controls ----

    [Theory]
    [InlineData("Mond TypeName(a) & TypeName(Me) & TypeName(ok) & TypeName(Controls)", "TextBoxAblakCommandButtonControls")]
    [InlineData("a = \"x\"\nMe.b.Value = \"y\"\nControls(\"ok\").Caption = a & b\nMond ok.Caption & Me(\"a\") & Me.Controls(1).Name & Controls.Count & Ablak(\"b\")", "xyxb3y")]
    [InlineData("Dim c As Control, s\nFor Each c In Me.Controls\ns = s & c.Name & \",\"\nIf TypeOf c Is MSForms.TextBox Then c.Text = \"t\"\nNext\nMond s & a & b & ok.Caption", "a,b,ok,ttok")]
    [InlineData("Dim c As Object, i\nFor i = 1 To 2\nSet c = Controls(Choose(i, \"a\", \"b\"))\nc.Value = i\nc.Enabled = False\nNext\nMond a & b & a.Enabled", "12False")]
    [InlineData("Dim t As MSForms.TextBox\nSet t = a\nt = \"q\"\nT2 t, b\nMond a & b & (t Is a) & (t Is b)\nOn Error Resume Next\nSet t = ok\nMond Err.Number\nEnd Sub\nPrivate Sub T2(x As MSForms.TextBox, y As Object)\ny.Value = x.Value & \"2\"", "qq2TrueFalse 13")]
    // What is called like something of the window is that of the language when something is given to it.
    [InlineData("Caption = \"Új\"\nMond Left(Caption, 1) & Me.Caption & Name & Mid(\"abc\", 2)", "ÚÚjAblakbc")]
    [InlineData("With Me\n.Caption = \"w\"\n.a.Text = .Caption\nWith .a\n.Font.Bold = True\n.Font.Size = 14\n.ForeColor = vbRed\n.BackColor = &H8000000F\nMond .Text & .Font.Bold & .Font.Size & .ForeColor & .BackColor & .FontBold\nEnd With\nEnd With", "wTrue14255-2147483633True")]
    [InlineData("Me.Width = 300\nMe.Height = 200\nMond Me.InsideWidth & \" \" & InsideHeight & \" \" & Width\na.Left = 10.3\na.Move 5, 6, 70\nMond a.Left & \" \" & a.Top & \" \" & a.Width", "288 170.75 300 5 6 70")]
    [InlineData("a.Tag = \"1\"\nb.Tag = \"2\"\na.ControlTipText = \"súgó\"\na.TabIndex = 1\nMond a.TabIndex & b.TabIndex & a.Tag & b.Tag & a.ControlTipText & a.Parent.Name", "1012súgóAblak")]
    [InlineData("ok.Default = True\nMond ok.Default & a.PasswordChar\na.PasswordChar = \"*x\"\nMond a.PasswordChar", "True *")]
    [InlineData("Dim x As MSForms.Label\nSet x = Controls.Add(\"Forms.Label.1\", \"cim\", True)\nx.Caption = \"hé\"\nMond Me(\"cim\").Caption & Controls.Count & Controls.Add(\"Forms.TextBox.1\").Name & x.Width\nControls.Remove \"cim\"\nMond Controls.Count", "hé4TextBox172 4")]
    [InlineData("On Error Resume Next\nMond Controls(\"nincs\").Name\nMond Err.Number\nErr.Clear\nMond Controls(9).Name\nMond Err.Number", "-2147024809 -2147024809")]
    [InlineData("On Error Resume Next\nControls(0).Valami = 1", "!macro.vba.unknown")]
    [InlineData("a.SetFocus\nb.SetFocus\nMond ActiveControl.Name\nb.Enabled = False\nOn Error Resume Next\nb.SetFocus\nMond Err.Number", "b 2110")]
    [InlineData("Mond fmTextAlignCenter & vbKeyReturn & vbFormCode & fmStyleDropDownList", "21312")]
    [InlineData("Set a.Font = Nothing", "!macro.vba.unsupported")]
    public void ControlsAreThings(string body, string said)
    {
        var project = VbaWindowTry.Project(Two(), "Private Sub UserForm_Initialize()\n" + body + "\nEnd Sub");
        if (said[0] == '!')
        {
            var program = VbaWindowTry.Read(new Calc(), project);
            var key = program.CanRun ? Assert.Throws<VbaStoppedException>(() => new VbaWindowTry(new Calc(), project, "")).Problem.Key : program.Problems[0].Key;
            Assert.Equal(said[1..], key);
            return;
        }
        Assert.Equal(said, new VbaWindowTry(new Calc(), project, "").ToString());
    }

    [Fact]
    public void ManyControlsAreHeardByOneClass()
    {
        const string ear = "Public WithEvents Gomb As MSForms.CommandButton\nPrivate WithEvents Mezo As MSForms.TextBox\nPublic Sub Figyel(m As MSForms.TextBox)\nSet Mezo = m\nEnd Sub\nPrivate Sub Gomb_Click()\nMond \"osztály \" & Gomb.Name\nEnd Sub\nPrivate Sub Mezo_Change()\nMond Mezo.Name & \"=\" & Mezo.Text\nEnd Sub\nPrivate Sub Mezo_KeyPress(ByVal KeyAscii As MSForms.ReturnInteger)\nEnd Sub";
        const string code = "Private Fulek As New Collection\nPrivate Sub UserForm_Initialize()\nDim c As Control, f As Ful, i\nFor i = 1 To 2\nControls.Add \"Forms.CommandButton.1\", \"uj\" & i\nNext\nFor Each c In Controls\nSet f = New Ful\nIf TypeName(c) = \"CommandButton\" Then Set f.Gomb = c Else f.Figyel c\nFulek.Add f\nNext\nEnd Sub\nPrivate Sub ok_Click()\nMond \"ablak\"\nEnd Sub\nPrivate Sub uj1_Click()\nMond \"soha\"\nEnd Sub";
        // The window hears its own ones first; one that was only put there is heard by nobody but the class, whatever it is called.
        Assert.Equal("ablak osztály ok osztály uj1 osztály uj2 b=q", Use(Two(), code, "press ok; press uj1; press uj2; write b=q", more: new Module("Ful", VbaModuleKind.Class, ear)));
    }

    [Fact]
    public void KeysCanBeChanged()
    {
        const string code = "Private Sub a_KeyPress(ByVal KeyAscii As MSForms.ReturnInteger)\nSelect Case KeyAscii\nCase 48 To 57\nCase Asc(\"k\")\nKeyAscii = Asc(UCase(Chr(KeyAscii)))\nCase Else\nKeyAscii = 0\nEnd Select\nEnd Sub\nPrivate Sub a_KeyDown(ByVal KeyCode As MSForms.ReturnInteger, ByVal Shift As Integer)\nIf KeyCode = vbKeyF2 And Shift = 1 Then KeyCode = 0: Mond \"F2\"\nEnd Sub";
        var c = new Calc();
        var keys = new List<string>();
        var program = VbaWindowTry.Read(c, VbaWindowTry.Project(Two(), code));
        var runner = new VbaRunner(c.Ed, program, c.S, [Calc.Range("A1")]);
        var queue = new Queue<(string, int, int)>([("KeyPress", '5', 0), ("KeyPress", 'x', 0), ("KeyPress", 'k', 0), ("KeyDown", 113, 1), ("KeyDown", 113, 0)]);
        VbaKey? key = null;
        runner.RunAll(q => null, r =>
        {
            if (key is not null)
            {
                Assert.True(key.IsDone);
                keys.Add(key.Code.ToString());
            }
            return queue.TryDequeue(out var next) && (key = r.Key(r.Windows[0].Find("a")!, next.Item1, next.Item2, next.Item3)) is not null;
        });
        Assert.Equal("53 0 75 0 113", string.Join(" ", keys));
        Assert.True(runner.Windows.Count == 0 && !runner.IsListening);
    }

    // ---- Pages ----

    [Fact]
    public void PagesAreTurned()
    {
        var forms = VbaFormTests.OfExcel().Forms;
        const string code = "Private Sub lapok_Change()\nMond \"lap \" & lapok.Value & lapok.SelectedItem.Caption\nEnd Sub\nPrivate Sub lapok_Click(ByVal Index As Long)\nMond \"katt \" & Index\nEnd Sub\n";
        VbaProject Of(string more) => VbaProject.Read(new VbaSample { Modules = [new Module("Modul1", VbaModuleKind.Standard, "Public Sub Mond(ByVal s As String)\nMsgBox s\nEnd Sub\nSub Proba()\nVevo.Show\nEnd Sub"), new Module("Vevo", VbaModuleKind.Form, code + more) { Streams = forms["Vevo"] }] }.Build());
        Assert.Equal("lap 1Kedvezmény katt 1 katt 1 lap 0Megjegyzés katt 0 [optKp]", new VbaWindowTry(new Calc(), Of(""), "turn lapok=1; turn lapok=1; turn lapok=0; press optKp; say").ToString());
        Assert.Equal("Megjegyzés2 lap 1Kedvezmény 1 Page2 lap 1új új", new VbaWindowTry(new Calc(), Of("Private Sub UserForm_Initialize()\nMond lapok.Pages(0).Caption & lapok.Pages.Count\nlapok.Value = 1\nlapok.Value = 1\nlapok.Pages.Remove 0\nMond lapok.Pages.Count\nMond lapok.Pages(0).Name\nWith lapok.Pages.Add(\"harom\", \"új\")\nlapok.Value = 1\nMond .Caption\nEnd With\nEnd Sub"), "").ToString());
    }

    // ---- Cells ----

    [Fact]
    public void ControlsGoWithCells()
    {
        var c = new Calc().Fill("A1", "alma|10/körte|20/szilva|30").Fill("D1", "1.5");
        var look = new FormSample().Put("TextBox", "t", how: "source=D1").Put("ListBox", "l", how: "rows=A1:B3 columns=2").Put("CheckBox", "k", how: "source=D2").Put("CommandButton", "ok");
        const string code = "Private Sub UserForm_Initialize()\nMond t & l.ListCount & l.List(1, 1) & TypeName(l.List(0, 1))\nt = \"33\"\nMond Range(\"D1\") + 1\nRange(\"A2\") = \"új\"\nMond l.List(1)\nRange(\"D1\") = 7\nMond t\nOn Error Resume Next\nl.AddItem \"x\"\nMond Err.Number\nEnd Sub\nPrivate Sub t_AfterUpdate()\nMond \"cella \" & Range(\"D1\")\nEnd Sub\nPrivate Sub ok_Click()\nMond l.Value & l.Column(1) & Range(\"D2\")\nEnd Sub";
        Assert.Equal("1.53" + "20Double 2.5 új 7 70 cella 55 új20True", Use(look, code, "write t=55; tab; choose l=1; press k; press ok", on: c));
        Assert.Equal("55|TRUE", c["D1"] + "|" + c["D2"]);
    }
}
