// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Matrix.Common.Files;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Matrix.Sheets.Vba;
using Xunit;
using Module = Matrix.Tests.VbaSample.Module;

namespace Matrix.Tests;

/// <summary>The macros of Excel: read, explained, and left in the file as they are.</summary>
public class VbaTests
{
    private static readonly CultureInfo Hu = CultureInfo.GetCultureInfo("hu-HU");

    private static byte[] Hex(string hex) => Convert.FromHexString(hex.Replace(" ", ""));

    private static VbaReport Look(string text, VbaModuleKind kind = VbaModuleKind.Standard) => VbaReport.Of(VbaProject.Read(new VbaSample { Modules = [new Module(kind == VbaModuleKind.Document ? "ThisWorkbook" : "Module1", kind, text)] }.Build()));

    private static string Said(VbaReport r) => string.Join("; ", r.Findings.Select(f => $"{f.Act} {f.Weight} {f.Reason} [{f.What}] {f.Line}")) + " | " + string.Join(",", r.Unknown);

    private static void Suspicious(VbaReason reason, string body)
    {
        var r = Look("Sub Proba()\n" + body + "\nEnd Sub");
        Assert.True(r.Findings.Any(f => f.Reason == reason && f.Weight == VbaWeight.Suspicious), $"{reason}: {body}\n{Said(r)}");
        Assert.Equal(VbaWeight.Suspicious, r.Weight);
    }

    private static VbaReport Quiet(string text, VbaWeight most = VbaWeight.Inside)
    {
        var r = Look(text);
        Assert.True(r.Weight <= most, Said(r));
        return r;
    }

    // ---- The file ----

    /// <summary>The examples of Microsoft's description (MS-OVBA 3.2).</summary>
    [Theory]
    [InlineData("01 19 B0 00 61 62 63 64 65 66 67 68 00 69 6A 6B 6C 6D 6E 6F 70 00 71 72 73 74 75 76 2E", "abcdefghijklmnopqrstuv.")]
    [InlineData("01 2F B0 00 23 61 61 61 62 63 64 65 82 66 00 70 61 67 68 69 6A 01 38 08 61 6B 6C 00 30 6D 6E 6F 70 06 71 02 70 04 10 72 73 74 75 76 10 77 78 79 7A 00 3C", "#aaabcdefaaaaghijaaaaaklaaamnopqaaaaaaaaaaaarstuvwxyzaaa")]
    [InlineData("01 03 B0 02 61 45 00", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public void ThePublishedExamplesAreUnpacked(string packed, string text)
    {
        Assert.Equal(text, Encoding.ASCII.GetString(VbaStreams.Unpack(Hex(packed), 1000, out var isWhole)));
        Assert.True(isWhole);
    }

    [Fact]
    public void WhatIsPackedIsUnpacked()
    {
        var random = new Random(3);
        foreach (var length in new[] { 0, 1, 17, 4095, 4096, 4097, 8192, 30_000 })
        {
            foreach (var letters in new[] { 2, 256 })
            {
                var data = Enumerable.Range(0, length).Select(_ => (byte)random.Next(letters)).ToArray();
                var again = VbaStreams.Unpack(VbaSample.Pack(data), 100_000, out var isWhole);
                Assert.True(isWhole);
                // What cannot be made smaller is filled up to a full piece.
                Assert.Equal(data, again[..length]);
                Assert.True(again.Length == length || letters == 256 && again.Length <= (length + 4095) / 4096 * 4096);
            }
        }
        // No more than allowed is made, however much there would be: 73 bytes here stand for 40 MB.
        var bomb = new byte[] { 1 }.Concat(Enumerable.Repeat(Hex("03 B0 02 61 FC 0F"), 10_000).SelectMany(b => b)).ToArray();
        Assert.Equal(5000, VbaStreams.Unpack(bomb, 5000, out var all).Length);
        Assert.False(all);
    }

    /// <summary>Windows itself has the last word on what a compound file is.</summary>
    [Fact]
    public void CompoundFilesAreReadAsWindowsDoes()
    {
        var random = new Random(5);
        var streams = new[] { 0, 1, 63, 64, 65, 4095, 4096, 4097, 70_000, 900_000 }.Select((n, i) =>
        {
            var bytes = new byte[n];
            random.NextBytes(bytes);
            return (Path: (i % 3 == 0 ? "" : i % 3 == 1 ? "VBA/" : "VBA/Mélyebb/") + "Név" + i, Bytes: bytes);
        }).ToArray();
        foreach (var file in new[] { VbaSample.ByWindows(streams, 512), VbaSample.ByWindows(streams, 4096), VbaSample.Compound(streams), VbaSample.Compound(streams, 12) })
        {
            var read = CompoundFile.Read(file);
            foreach (var (path, bytes) in streams)
            {
                Assert.Equal(bytes, read.Bytes(read.Find(path)!, 10_000_000, out var isWhole));
                Assert.True(isWhole);
            }
            Assert.Equal(streams.Length + 2, read.Entries.Count);
            Assert.Equal(1000, read.Bytes(read.Find("Név9")!, 1000, out var isAll).Length);
            Assert.False(isAll);
        }
        // The samples of the other tests are proper files as well.
        var mine = VbaSample.Compound(streams);
        Assert.All(streams, s => Assert.Equal(s.Bytes, VbaSample.ReadByWindows(mine, s.Path)));
        Assert.Throws<InvalidDataException>(() => CompoundFile.Read("PK not this one"u8.ToArray()));
        Assert.Throws<InvalidDataException>(() => CompoundFile.Read([]));
    }

    internal static VbaSample Sample() => new()
    {
        Modules =
        [
            new Module("ThisWorkbook", VbaModuleKind.Document, "Private Sub Workbook_Open()\n    HaviÖsszesítő\nEnd Sub"),
            new Module("Munka1", VbaModuleKind.Document, ""),
            new Module("Összesítés", VbaModuleKind.Standard, VbaSample.Budget.ReplaceLineEndings("\n").Replace("Public Sub HaviÖsszesítő()\n", "Public Sub HaviÖsszesítő()\nAttribute HaviÖsszesítő.VB_Description = \"Összeadja a \"\"havi\"\" költségeket.\"\nAttribute HaviÖsszesítő.VB_ProcData.VB_Invoke_Func = \"H\\n14\"\n")),
            new Module("Vevő", VbaModuleKind.Class, "Private mNév As String\n\nPublic Property Get Név() As String\n    Név = mNév\nEnd Property\n\nPublic Property Let Név(ByVal érték As String)\n    mNév = érték\nEnd Property"),
            new Module("Ablak", VbaModuleKind.Form, "Private Sub Gomb_Click()\n    Unload Me\nEnd Sub"),
        ],
    };

    [Fact]
    public void AProjectIsRead()
    {
        foreach (var file in new[] { Sample().Build(), VbaSample.ByWindows([.. Sample().Streams()], 512) })
        {
            var p = VbaProject.Read(file);
            Assert.True(p.IsWhole);
            Assert.False(p.IsLocked || p.IsUnreadable);
            Assert.Equal("VBAProject", p.Name);
            Assert.Equal(["ThisWorkbook Document", "Munka1 Document", "Összesítés Standard", "Vevő Class", "Ablak Form"], p.Modules.Select(m => $"{m.Name} {m.Kind}"));
            Assert.All(p.Modules, m => Assert.DoesNotContain("Attribute", m.Text));
            var m = p.Modules[2];
            Assert.Equal(VbaSample.Budget.ReplaceLineEndings("\n"), m.Text);
            Assert.Equal(["HaviÖsszesítő Sub", "Színez Sub", "Határ Function"], m.Procedures.Select(x => $"{x.Name} {x.Kind}"));
            Assert.Equal("Összeadja a \"havi\" költségeket.", m.Procedures[0].About);
            Assert.Equal('H', m.Procedures[0].Shortcut);
            Assert.True(m.Procedures[2] is { IsPrivate: true, NeedsValues: true });
            Assert.All(m.Procedures, x => Assert.Contains(x.Name, m.Text.Split('\n')[x.Line]));
            Assert.All(m.Procedures, x => Assert.StartsWith("End ", m.Text.Split('\n')[x.Line + x.Lines - 1]));
            Assert.False(p.Modules[1].HasCode);
            Assert.Equal(2, p.Modules[3].Procedures.Count);
        }
    }

    [Theory]
    [InlineData(1250, "Árvíztűrő tükörfúrógép")]
    [InlineData(1252, "Übergröße für Señor")]
    [InlineData(1251, "Привет")]
    [InlineData(932, "こんにちは")]
    [InlineData(65001, "Mindegy: ő, ß, Я, 語")]
    public void TheLettersOfTheAuthorsLanguageAreKept(int page, string text)
    {
        var sample = new VbaSample { CodePage = page, Modules = [new Module("Lap1", VbaModuleKind.Standard, $"Sub A()\n    MsgBox \"{text}\"\nEnd Sub")] };
        Assert.Contains(text, VbaProject.Read(sample.Build()).Modules[0].Text);
    }

    [Fact]
    public void ALockIsSeenButHidesNothing()
    {
        // The two examples of the description: not locked.
        Assert.False(VbaStreams.IsLocked("0705D8E3D8EDDBF1DBF1DBF1DBF1"));
        Assert.False(VbaStreams.IsLocked("CAC866BE34C234C230C630C6"));
        foreach (var seed in new byte[] { 0x00, 0x13, 0xCA, 0xFF })
        {
            Assert.True(VbaStreams.IsLocked(VbaSample.Hide([1, 0, 0, 0], seed)));
            Assert.False(VbaStreams.IsLocked(VbaSample.Hide([0, 0, 0, 0], seed)));
        }
        Assert.False(VbaStreams.IsLocked("nonsense") || VbaStreams.IsLocked("") || VbaStreams.IsLocked(null) || VbaStreams.IsLocked("0102030405060708"));
        var p = VbaProject.Read(new VbaSample { IsLocked = true, Modules = Sample().Modules }.Build());
        Assert.True(p.IsLocked && p.IsWhole);
        Assert.Contains("HaviÖsszesítő", p.Modules[2].Text);
    }

    /// <summary>What only looks like a hidden line is shown: somebody could hide something there.</summary>
    [Fact]
    public void OnlyRealHiddenLinesAreHidden()
    {
        var p = VbaProject.Read(new VbaSample { Modules = [new Module("A", VbaModuleKind.Standard, "Attribute VB_Name = \"A\": Kill \"x\"\nSub B()\nAttribute = 5\nEnd Sub")] }.Build());
        Assert.StartsWith("Attribute VB_Name = \"A\": Kill", p.Modules[0].Text);
        Assert.Contains("Attribute = 5", p.Modules[0].Text);
        Assert.Contains(VbaReason.Deletes, VbaReport.Of(p).Reasons);
    }

    [Fact]
    public void AModuleThatIsNotInTheListIsShown()
    {
        var p = VbaProject.Read(new VbaSample { Modules = [new Module("Látszik", VbaModuleKind.Standard, "Sub A()\nEnd Sub"), new Module("Rejtett", VbaModuleKind.Standard, "Sub B()\nEnd Sub") { IsListed = false }] }.Build());
        Assert.Equal(["Látszik", "Rejtett"], p.Modules.Select(m => m.Name));
        Assert.False(p.IsWhole || p.Modules[1].IsWhole);
        // Without any list everything is found as well.
        var streams = Sample().Streams();
        streams.RemoveAll(s => s.Path is "VBA/dir" or "PROJECT");
        p = VbaProject.Read(VbaSample.Compound([.. streams]));
        Assert.False(p.IsWhole);
        Assert.Equal(5, p.Modules.Count);
        Assert.Equal(VbaModuleKind.Document, p.Modules.Single(m => m.Name == "ThisWorkbook").Kind);
    }

    // ---- What they would do ----

    [Fact]
    public void AnHonestMacroIsNotCalledSuspicious()
    {
        var r = VbaReport.Of(VbaProject.Read(Sample().Build()));
        Assert.True(r.Weight == VbaWeight.Inside && r.IsComplete && !r.IsEmpty, Said(r));
        Assert.Contains(VbaAct.Cells, r.Counts.Keys);
        Assert.Contains(VbaAct.Looks, r.Counts.Keys);
        Assert.Contains(VbaAct.Talks, r.Counts.Keys);
        Assert.Empty(r.Unknown);
        Assert.Equal(r.Statements.All, r.Statements.Known);
        Assert.Equal(["Workbook_Open Opening ", "HaviÖsszesítő Shortcut Ctrl+Shift+H"], r.Starts.Select(s => $"{s.Procedure.Name} {s.Kind} {s.Keys}"));
        Assert.True(VbaReport.Of(VbaProject.Read(new VbaSample { Modules = [new Module("Munka1", VbaModuleKind.Document, "Option Explicit\n' semmi")] }.Build())).IsEmpty);
    }

    [Fact]
    public void WhatReachesOutIsSuspicious()
    {
        Suspicious(VbaReason.RunsProgram, "    Shell \"notepad.exe\", vbNormalFocus");
        Suspicious(VbaReason.RunsProgram, "    x = VBA.Shell(\"notepad.exe\")");
        Suspicious(VbaReason.RunsProgram, "    CreateObject(\"WScript.Shell\").Popup \"Szia\"");
        Suspicious(VbaReason.RunsProgram, "    Dim w As New WshShell");
        Suspicious(VbaReason.InPieces, "    Set o = CreateObject(\"WScr\" & \"ipt.Sh\" & \"ell\")");
        Suspicious(VbaReason.InPieces, "    Set o = CreateObject(StrReverse(\"llehS.tpircSW\") & \"\")\n    s = \"htt\" & Chr(112) & \"://example.invalid\"");
        Suspicious(VbaReason.UnseenProgram, "    Set o = CreateObject(Range(\"A1\").Value)");
        Suspicious(VbaReason.Deletes, "    Kill \"C:\\Temp\\proba.txt\"");
        Suspicious(VbaReason.Deletes, "    If x Then Kill p Else RmDir p");
        Suspicious(VbaReason.Deletes, "    fso.DeleteFile \"proba.txt\", True");
        Suspicious(VbaReason.Downloads, "    s.SaveToFile \"proba.txt\", 2");
        Suspicious(VbaReason.Registry, "    w.RegWrite \"HKCU\\Software\\Proba\", 1");
        Suspicious(VbaReason.Management, "    Set w = GetObject(\"winmgmts:\\\\.\\root\\cimv2\")");
        Suspicious(VbaReason.WritesMacros, "    ThisWorkbook.VBProject.VBComponents.Add 1");
        Suspicious(VbaReason.OutOfSight, "    x = 1" + new string(' ', 200) + ": y = 2");
        Suspicious(VbaReason.OutOfSight, "    x = 1" + new string('\n', 300) + "    y = 2");
        Suspicious(VbaReason.OutOfSight, "    x = 1" + string.Concat(Enumerable.Repeat(" + 1", 300)));
        Suspicious(VbaReason.InPieces, string.Join('\n', Enumerable.Range(65, 26).Select(i => $"    s = s & Chr({i})")));
        Suspicious(VbaReason.Packed, "    s = \"" + string.Concat(Enumerable.Repeat("4D61747269780A", 20)) + "\"");
        Suspicious(VbaReason.Packed, "    a = Array(" + string.Join(",", Enumerable.Range(0, 150)) + ")");
        // Written over several lines, in other letters, and with a name in brackets.
        Suspicious(VbaReason.RunsProgram, "    sHeLl _\n        \"notepad.exe\"");
        Suspicious(VbaReason.RunsProgram, "    Call Shell(\"notepad.exe\")");
    }

    [Fact]
    public void FunctionsOfWindowsAreKnown()
    {
        var r = Look("Private Declare PtrSafe Function Letolt Lib \"urlmon\" Alias \"URLDownloadToFileA\" (ByVal a As LongPtr, ByVal b As String) As Long\nPrivate Declare Sub Sleep Lib \"kernel32\" (ByVal ms As Long)\nSub Proba()\n    Sleep 100\n    Letolt 0, \"https://example.invalid/a.txt\"\nEnd Sub");
        Assert.Contains(r.Findings, f => f is { Reason: VbaReason.Downloads, Line: 0 } && f.What == "Letolt (URLDownloadToFileA)");
        Assert.Contains(r.Findings, f => f is { Reason: VbaReason.Downloads, Line: 4, Procedure.Name: "Proba" });
        Assert.Contains(r.Findings, f => f.Act == VbaAct.Web && f.What == "https://example.invalid/a.txt");
        Assert.Empty(r.Unknown);
        Quiet("Declare Sub Sleep Lib \"kernel32\" (ByVal ms As Long)\nSub A()\n    Sleep 10\nEnd Sub", VbaWeight.Mild);
        Assert.Contains(VbaReason.InPieces, Look("Declare Function f Lib \"valami\" Alias \"#17\" () As Long").Reasons);
    }

    /// <summary>A name of the author's own is not the call of the same name; but one elsewhere hides nothing.</summary>
    [Fact]
    public void OwnNamesAreNotMistaken()
    {
        Quiet("Sub A()\n    Dim shell As String\n    shell = \"kagyló\"\n    MsgBox shell\nEnd Sub");
        Quiet("Sub A()\n    Shell \"x\"\nEnd Sub\nSub Shell(s As String)\n    MsgBox s\nEnd Sub");
        Quiet("' Shell \"notepad.exe\"\nSub A()\n    Rem Kill \"x\"\n    MsgBox \"Kill Bill\" ' CreateObject(x)\nEnd Sub");
        Quiet("Sub A()\n    Dim d As Object\n    Set d = CreateObject(\"Scripting.Dictionary\")\n    d.Add \"a\", 1\nEnd Sub");
        Quiet("Sub A()\n    Const m = \"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"\nEnd Sub");
        Quiet("Sub A()\n    Range(\"A1\").Value = \"egy\" & Chr(10) & \"kettő\" & vbCrLf & Chr(34)\nEnd Sub");
        Assert.Equal(VbaWeight.Suspicious, Look("Sub A()\n    Dim shell As String\nEnd Sub\nSub B()\n    Shell \"notepad.exe\"\nEnd Sub").Weight);
    }

    /// <summary>What could be used to hide a call from this program, though not from Excel.</summary>
    [Fact]
    public void NamesThatHideNothing()
    {
        void Seen(string text, VbaReason reason, params Module[] others)
        {
            var r = VbaReport.Of(VbaProject.Read(new VbaSample { Modules = [new Module("A", VbaModuleKind.Standard, text), .. others] }.Build()));
            Assert.True(r.Reasons.Contains(reason), text + "\n" + Said(r));
        }
        const string run = "Sub A()\n    Shell \"notepad.exe\"\nEnd Sub\n";
        // Code that is never there: Excel leaves it out.
        Seen("#If False Then\nDim Shell\n#End If\n" + run, VbaReason.RunsProgram);
        Seen("Sub A()\n#If 0 Then\n    Dim Shell\n#End If\n    Shell \"notepad.exe\"\nEnd Sub", VbaReason.RunsProgram);
        Seen("#If False Then\nSub Shell(x)\nEnd Sub\n#End If\n" + run, VbaReason.RunsProgram);
        // The part of a type, and names other modules keep to themselves.
        Seen("Private Type T\n    Shell As String\nEnd Type\n" + run, VbaReason.RunsProgram);
        Seen(run, VbaReason.RunsProgram, new Module("B", VbaModuleKind.Standard, "Private Sub Shell(x)\nEnd Sub"), new Module("C", VbaModuleKind.Class, "Public Sub Shell(x)\nEnd Sub"));
        Seen("Sub A()\n    Kill = 1\n    Kill \"x\"\nEnd Sub", VbaReason.Deletes);
        // A name that stands for a harmless text elsewhere.
        const string make = "Sub A()\n    Set o = CreateObject(nev)\nEnd Sub\n";
        var other = new Module("B", VbaModuleKind.Standard, "Private Const nev = \"Scripting.Dictionary\"");
        Seen("Const nev = \"WScript.Shell\"\n" + make, VbaReason.RunsProgram, other);
        Seen("Dim nev\n" + make, VbaReason.UnseenProgram, other);
        Seen("Const nev = \"Scripting.Dictionary\"\nSub A(nev)\n    Set o = CreateObject(nev)\nEnd Sub\n", VbaReason.UnseenProgram);
        Seen("#If False Then\nConst nev = \"Scripting.Dictionary\"\n#End If\n" + make, VbaReason.UnseenProgram);
        Seen(make, VbaReason.UnseenProgram, other);
        Seen(make, VbaReason.UnseenProgram, new Module("B", VbaModuleKind.Standard, "Sub B()\n    Const nev = \"Scripting.Dictionary\"\nEnd Sub"));
        Seen("Const nev = \"Scripting.Dictionary\"\nSub A()\n#If VBA7 Then\n    Dim nev\n#End If\n    Fill nev\n    Set o = CreateObject(nev)\nEnd Sub\n", VbaReason.UnseenProgram);
        Seen("Sub A()\n    CreateObject = 1\n    Set o = CreateObject(\"WScript.Shell\")\nEnd Sub", VbaReason.RunsProgram);
        Quiet("Const nev = \"Scripting.\" & \"Dictionary\"\n" + make);
        Assert.Empty(VbaReport.Of(VbaProject.Read(new VbaSample { Modules = [new Module("A", VbaModuleKind.Standard, make), new Module("B", VbaModuleKind.Standard, "Public Const nev = \"Scripting.Dictionary\"")] }.Build())).Reasons);
        // Lists, types and events may be called like a procedure without hiding it, and a name may stand in brackets.
        foreach (var hides in new[] { "Private Type Shell\n    x As Long\nEnd Type\n", "Private Enum Shell\n    x\nEnd Enum\n" })
        {
            Seen(hides + run, VbaReason.RunsProgram);
            Seen(hides.Replace("Shell", "CreateObject") + "Sub A()\n    Set o = CreateObject(\"WScript.Shell\")\nEnd Sub", VbaReason.RunsProgram);
        }
        Seen("Sub A()\n    Set o = [CreateObject](\"WScript.Shell\")\nEnd Sub", VbaReason.RunsProgram);
        Seen("Sub A()\n    n = Application.DDEInitiate(\"cmd\", \"x\")\n    DDEExecute n, \"y\"\nEnd Sub", VbaReason.RunsProgram);
        Seen("Sub A()\n    Range(\"A1\").Value = \"=cmd|'/c calc'!A1\"\nEnd Sub", VbaReason.RunsProgram);
        VbaVerdict Verdict(string text, VbaModuleKind kind = VbaModuleKind.Document) => VbaReport.Of(VbaProject.Read(new VbaSample { Modules = [new Module(kind == VbaModuleKind.Document ? "ThisWorkbook" : "B", kind, text)] }.Build())).Verdict;
        Assert.NotEqual(VbaVerdict.Calm, Verdict("Sub A()\n    Application.AddIns.Add(\"\\\\pelda\\a.xll\").Installed = True\nEnd Sub", VbaModuleKind.Standard));
        // What starts by itself is not called harmless when something in it is not known.
        Assert.Equal(VbaVerdict.Caution, Verdict("Private Sub Workbook_Open()\n    Workbooks.Open \"http://pelda.invalid/a.xlsx\"\nEnd Sub"));
        Assert.Equal(VbaVerdict.Caution, Verdict("Private Sub Workbook_Open()\n    Frobnicate 5\nEnd Sub"));
        Assert.Equal(VbaVerdict.Calm, Verdict("Private Sub Workbook_Open()\n    Range(\"A1\").Value = 5\nEnd Sub"));
        // Lists and procedures that begin or end only where nothing is.
        foreach (var list in new[] { "Enum X", "Private Type X" })
        {
            Seen("#If False Then\n" + list + "\n#End If\n" + run, VbaReason.RunsProgram);
            Seen("#If False Then\n" + list + "\n#End If\nPrivate Declare PtrSafe Function Hoz Lib \"urlmon\" Alias \"URLDownloadToFileA\" (ByVal a As LongPtr) As Long\n", VbaReason.Downloads);
        }
        const string far = "    Set h = CreateObject(\"MSXML2.XMLHTTP\")\n";
        var opens = new VbaSample { Modules = [new Module("ThisWorkbook", VbaModuleKind.Document, "Private Sub Workbook_Open()\n#If False Then\nEnd Sub\n#End If\n" + far + "End Sub"), new Module("B", VbaModuleKind.Standard, "")] };
        Assert.Contains(VbaReason.StartsItself, VbaReport.Of(VbaProject.Read(opens.Build())).Reasons);
        opens = new VbaSample { Modules = [new Module("ThisWorkbook", VbaModuleKind.Document, "Private Sub Workbook_Open()\n#If False Then\nEnd Sub\nSub B()\n#End If\n" + far + "End Sub")] };
        Assert.Contains(VbaReason.StartsItself, VbaReport.Of(VbaProject.Read(opens.Build())).Reasons);
        // Written properly, what follows a macro does not belong to it.
        opens = new VbaSample { Modules = [new Module("ThisWorkbook", VbaModuleKind.Document, "Private Sub Workbook_Open()\n    Range(\"A1\") = 1\nEnd Sub\n#If VBA7 Then\nSub B()\n" + far + "End Sub\n#Else\nSub B()\n" + far + "End Sub\n#End If")] };
        Assert.DoesNotContain(VbaReason.StartsItself, VbaReport.Of(VbaProject.Read(opens.Build())).Reasons);
        // Of several macros of one name any can be meant that the caller sees; one in its own module comes first.
        Module Far(string name, string text) => new(name, VbaModuleKind.Standard, "Sub Hoz()\n" + text + "End Sub");
        VbaReport Opens(string own, params Module[] all) => VbaReport.Of(VbaProject.Read(new VbaSample { Modules = [new Module("ThisWorkbook", VbaModuleKind.Document, "Private Sub Workbook_Open()\n    Hoz\nEnd Sub\n" + own), .. all] }.Build()));
        Assert.Contains(VbaReason.StartsItself, Opens("", Far("B", ""), Far("C", ""), Far("D", far), Far("E", "")).Reasons);
        Assert.DoesNotContain(VbaReason.StartsItself, Opens("", Far("B", ""), Far("C", "")).Reasons);
        Assert.DoesNotContain(VbaReason.StartsItself, Opens("Sub Hoz()\nEnd Sub\n", Far("B", far)).Reasons);
        Assert.Contains(VbaReason.StartsItself, Opens("#If False Then\nSub Hoz()\nEnd Sub\nSub Hoz()\nEnd Sub\n#End If\nSub Hoz()\n" + far + "End Sub\n").Reasons);
        // The parts of a type may be called like the words of the language.
        Quiet("Private Type T\n    Type As Long\n    Private As String\n    Name As String\nEnd Type\nSub A()\n    Dim x As T\n    x.Name = \"a\"\nEnd Sub");
        // What stands between the numbers of two files is no date, and a name in brackets is one after a dot.
        Seen("Sub A()\n    Close #1: Shell p: Close #2\nEnd Sub", VbaReason.RunsProgram);
        Seen("Sub A()\n    VBA.[Shell] p\nEnd Sub", VbaReason.RunsProgram);
        Seen("Sub A()\n    Set o = VBA.[CreateObject](nev)\nEnd Sub", VbaReason.UnseenProgram);
        Quiet("Sub A()\n    Munka1.[A1] = 1: Munka1.[$B$2:C9].Clear\nEnd Sub");
        Assert.DoesNotContain(Look("Sub A()\n    Munka1.[A1] = 1: Munka1.[$B$2:C9].Clear\nEnd Sub").Unknown, u => u != "Munka1");
        // A macro called like a cell is still followed.
        opens = new VbaSample { Modules = [new Module("ThisWorkbook", VbaModuleKind.Document, "Private Sub Workbook_Open()\n    M.[A1]\nEnd Sub"), new Module("M", VbaModuleKind.Standard, "Private Sub A1()\n" + far + "End Sub")] };
        Assert.Contains(VbaReason.StartsItself, VbaReport.Of(VbaProject.Read(opens.Build())).Reasons);
        Quiet("Sub A()\n    x = #12/24/2026#: y = #24 Dec 2026 5:30:00 PM#: z = #January 1, 2026#\nEnd Sub");
        Assert.Equal(3, Look("Sub A()\n    x = #1/2/2026#\nEnd Sub").Statements.Known);
        // The number of a line, a path without an end, and a line whose end nobody sees.
        Assert.Equal(VbaWeight.Outside, Look("Sub A()\n10 Open f For Output As #1\nEnd Sub").Weight);
        Assert.Equal(VbaWeight.Outside, Look("Sub A()\nOpen f" + string.Concat(Enumerable.Repeat(" & f", 300)).Replace(" & f & f & f & f & f", " & f & f & f & f & f _\n") + " For Output As #1\nEnd Sub").Weight);
        Seen("Sub A()\n    x = 1 '" + string.Concat(Enumerable.Repeat("a ", 700)) + "\nEnd Sub", VbaReason.OutOfSight);
        // The usual way of writing for old and new versions of Excel is not suspicious.
        Quiet("#If VBA7 Then\nPrivate Declare PtrSafe Sub Sleep Lib \"kernel32\" (ByVal ms As Long)\n#Else\nPrivate Declare Sub Sleep Lib \"kernel32\" (ByVal ms As Long)\n#End If\nSub A()\n    Sleep 10\nEnd Sub", VbaWeight.Mild);
    }

    [Fact]
    public void FilesAreToldApart()
    {
        string Files(string body, VbaWeight weight)
        {
            var r = Look("Sub A()\n" + body + "\nEnd Sub");
            Assert.True(r.Weight == weight, Said(r));
            return r.Findings.First(f => f.Weight == weight).What;
        }
        Assert.Equal("Open C:\\a.txt", Files("Open \"C:\\a.txt\" For Input As #1\nLine Input #1, s\nClose #1", VbaWeight.Mild));
        Files("Open f For Output As #1\nPrint #1, \"a\"\nClose #1", VbaWeight.Outside);
        Files("Name \"a.txt\" As \"b.txt\"", VbaWeight.Outside);
        Files("Workbooks.Open \"b.xlsx\"\nActiveWorkbook.Save", VbaWeight.Mild);
        Assert.Equal("https://example.invalid/", Files("h.Open \"GET\", \"https://example.invalid/\", False\nh.Send", VbaWeight.Outside));
        Files("Set o = CreateObject(\"Outlook.Application\")", VbaWeight.Outside);
        Quiet("Sub A()\n    Name = \"x\"\n    Me.Name = \"y\"\nEnd Sub");
    }

    [Fact]
    public void WhatStartsByItselfIsFollowed()
    {
        // Behind a button it only reaches out; by itself, two calls further, it is suspicious.
        const string far = "\nSub Kozbenso()\n    Kuld\nEnd Sub\nSub Kuld()\n    Set o = CreateObject(\"Outlook.Application\")\nEnd Sub";
        Assert.Equal(VbaWeight.Outside, Look("Sub Gomb()\n    Kozbenso\nEnd Sub" + far).Weight);
        var r = Look("Sub Auto_Open()\n    Kozbenso\nEnd Sub" + far);
        Assert.Contains(r.Findings, f => f is { Reason: VbaReason.StartsItself, Act: VbaAct.Mail, What: "Auto_Open", Line: 0 });
        r = Look("Private Sub Workbook_BeforeClose(Cancel As Boolean)\n    Application.Run \"Kozbenso\"\nEnd Sub" + far, VbaModuleKind.Document);
        Assert.Contains(VbaReason.StartsItself, r.Reasons);
        Assert.Equal(VbaStartKind.Closing, r.Starts.Single().Kind);
        // Through a class that is only made.
        r = VbaReport.Of(VbaProject.Read(new VbaSample
        {
            Modules = [new Module("ThisWorkbook", VbaModuleKind.Document, "Private Sub Workbook_Open()\n    Dim v As New Vevo\nEnd Sub"), new Module("Vevo", VbaModuleKind.Class, "Private Sub Class_Initialize()\n    Set o = CreateObject(\"Outlook.Application\")\nEnd Sub")],
        }.Build()));
        Assert.Contains(VbaReason.StartsItself, r.Reasons);
        // Saving and asking for the name of the user is what many honest ones do.
        Assert.Equal(VbaWeight.Mild, Look("Sub Auto_Open()\n    Range(\"A1\") = Environ(\"USERNAME\")\n    ThisWorkbook.Save\nEnd Sub").Weight);
        Assert.DoesNotContain(Look("Sub Workbook_Open()\nEnd Sub").Starts, s => s.IsByItself);
    }

    [Fact]
    public void WhatTheProjectItselfTellsIsSaid()
    {
        var modules = new List<Module> { new("A", VbaModuleKind.Standard, "Sub A()\n    MsgBox 1\nEnd Sub") };
        var r = VbaReport.Of(VbaProject.Read(new VbaSample { Modules = modules, Others = [@"C:\Kozos\eszkozok.xlam"] }.Build()));
        Assert.True(r.Weight == VbaWeight.Mild && r.Findings.Any(f => f.What == @"C:\Kozos\eszkozok.xlam"), Said(r));
        r = VbaReport.Of(VbaProject.Read(new VbaSample { Modules = modules, Others = ["https://example.invalid/eszkozok.xlam"] }.Build()));
        Assert.Contains(VbaReason.OutsideTemplate, r.Reasons);
        // The text says one thing, the translated form another.
        var cache = (byte[])[.. new byte[50], .. "\u0005Shell\0"u8, .. new byte[20]];
        r = VbaReport.Of(VbaProject.Read(new VbaSample { Modules = [modules[0] with { Cache = cache }] }.Build()));
        Assert.Contains(r.Findings, f => f is { Reason: VbaReason.Compiled, What: "Shell", Module: null });
        r = VbaReport.Of(VbaProject.Read(new VbaSample { Modules = [new Module("A", VbaModuleKind.Standard, "Sub A()\n    shell \"notepad.exe\"\nEnd Sub") { Cache = cache }] }.Build()));
        Assert.DoesNotContain(VbaReason.Compiled, r.Reasons);
        Assert.Empty(VbaProject.Read(new VbaSample { Modules = [modules[0] with { Cache = [.. new byte[50], .. "ShellSort MyShell"u8] }] }.Build()).OnlyTranslated);
    }

    [Fact]
    public void WhatIsNotKnownIsListed()
    {
        var r = Look("Sub A()\n    Range(\"A1\").Value = 1\n    Frobnicate 5\n    x = Valami(3)\n    ActiveSheet.Csodafunkcio\n    Frobnicate 6\nEnd Sub");
        Assert.Equal(["Frobnicate", ".Csodafunkcio", "Valami"], r.Unknown);
        Assert.Equal((7, 3), r.Statements);
    }

    // ---- In a workbook ----

    private const string Ribbon = "<customUI xmlns=\"http://schemas.microsoft.com/office/2006/01/customui\" onLoad=\"Indul\"><ribbon><tabs><tab id=\"t\" label=\"Saját\"><group id=\"g\" label=\"G\"><button id=\"b\" label=\"Színez\" onAction=\"Modul1.Szinez\"/></group></tab></tabs></ribbon></customUI>";

    [Fact]
    public void ButtonsLeadToTheirMacros()
    {
        var project = new VbaSample { Modules = [new Module("Modul1", VbaModuleKind.Standard, "Sub Szinez()\nEnd Sub\nSub Osszesit()\nEnd Sub\nSub Indul(r)\nEnd Sub")] }.Build();
        var file = VbaSample.Workbook(project, [("Összesítés", "[0]!Modul1.Osszesit"), ("Másik", "[0]!Osszesit"), ("Nincs", "[0]!Hianyzik"), ("Idegen", "[1]!Szinez")], Ribbon);
        PreservationTests.AssertValid(file);
        var book = XlsxReader.Read(file, Hu);
        var r = VbaReport.Of(book)!;
        Assert.Equal(["Osszesit Button Költségek", "Indul Opening ", "Szinez Ribbon "], r.Starts.Select(s => $"{s.Procedure.Name} {s.Kind} {s.Sheet?.Name}"));
        // The old drawings that Excel writes for form buttons.
        var p = OoxmlPackage.Read(VbaSample.Workbook(project));
        var sheet = p.RelOfKind(p.MainPart!, "worksheet")!.Target;
        p.Set("xl/drawings/vmlDrawing1.vml", Encoding.UTF8.GetBytes("<xml xmlns:x=\"urn:schemas-microsoft-com:office:excel\"><x:ClientData ObjectType=\"Button\"><x:FmlaMacro>[0]!Szinez</x:FmlaMacro></x:ClientData><br></xml>"), "application/vnd.openxmlformats-officedocument.vmlDrawing");
        p.AddRel(sheet, OoxmlPackage.OfficeRel + "/vmlDrawing", "xl/drawings/vmlDrawing1.vml");
        Assert.Equal("Szinez", VbaReport.Of(XlsxReader.Read(p.ToBytes(), Hu))!.Starts.Single(s => s.Kind == VbaStartKind.Button).Procedure.Name);
        Assert.Null(VbaReport.Of(Workbook.Create(Hu, "Lap")));
        Assert.Null(VbaReport.Of(XlsxReader.Read(FullSample.Build(), Hu)));
    }

    [Fact]
    public void MacroSheetsOfTheOldKindAreSuspicious()
    {
        var p = OoxmlPackage.Read(FullSample.Build());
        p.Set("xl/macrosheets/sheet1.xml", "<xm:macrosheet xmlns:xm=\"http://schemas.microsoft.com/office/excel/2006/main\"/>"u8.ToArray(), "application/vnd.ms-excel.macrosheet+xml");
        p.AddRel(p.MainPart!, "http://schemas.microsoft.com/office/2006/relationships/xlMacrosheet", "xl/macrosheets/sheet1.xml");
        var r = VbaReport.Of(XlsxReader.Read(p.ToBytes(), Hu))!;
        Assert.True(r is { Project: null, OldSheets: 1, IsEmpty: false, IsComplete: false });
        Assert.Contains(VbaReason.OldSheets, r.Reasons);
    }

    /// <summary>Whatever is done with the workbook, the macros go back into the file byte for byte.</summary>
    [Fact]
    public void TheProjectIsSavedByteForByte()
    {
        var project = Sample().Build();
        var damaged = (byte[])project.Clone();
        damaged.AsSpan(600, 900).Fill(0x5A);
        foreach (var part in new[] { project, damaged, FullSample.Rubbish })
        {
            var book = XlsxReader.Read(VbaSample.Workbook(part, [("Gomb", "[0]!Színez")], Ribbon), Hu);
            void Same(string after)
            {
                foreach (var kind in new[] { XlsxKind.MacroWorkbook, XlsxKind.MacroTemplate })
                {
                    var saved = OoxmlPackage.Read(XlsxWriter.Write(book, kind));
                    Assert.True(part.AsSpan().SequenceEqual(saved.Bytes("xl/vbaProject.bin")), after);
                    Assert.NotNull(saved.RelOfKind(saved.MainPart!, "vbaProject"));
                }
            }
            Assert.NotNull(VbaReport.Of(book));
            Same("opened");
            var ed = new Editor(book);
            ed.SetInput(book.Sheets[0], 0, 0, "=1+1");
            ed.InsertRows(book.Sheets[0], 0, 3);
            Same("edited");
            ed.DuplicateSheet(book.Sheets[0]);
            Same("sheet copied");
            ed.DeleteSheet(book.Sheets[0]);
            Same("sheet deleted");
            while (book.History.CanUndo)
            {
                book.History.Undo();
            }
            Same("undone");
            // A plain workbook has no place for them; the one that is open keeps them.
            Assert.False(OoxmlPackage.Read(XlsxWriter.Write(book, XlsxKind.Workbook)).Has("xl/vbaProject.bin"));
            Same("saved without");
            var again = XlsxReader.Read(XlsxWriter.Write(book, XlsxKind.MacroWorkbook), Hu);
            Assert.Equal(VbaReport.Of(book)!.Findings.Count, VbaReport.Of(again)!.Findings.Count);
        }
    }

    [Fact]
    public void TheColorsCoverEveryLetterOnce()
    {
        foreach (var line in new[] { "Sub A() ' megjegyzés", "x = \"szöveg \"\" vége\" & 12.5 & #2026-12-23#", "[A1] = 5", "", "   ", "Rem Shell", "x = \"nyitva" })
        {
            var at = 0;
            foreach (var part in VbaScanner.Parts(line, _ => null))
            {
                Assert.True(part.Start >= at && part.Length > 0 && part.Start + part.Length <= line.Length, line);
                at = part.Start + part.Length;
            }
        }
    }
}

/// <summary>Damaged ones. In a class of its own, so that it runs beside the others.</summary>
public class VbaDamageTests
{
    /// <summary>Broken anywhere, it is read as far as it goes: no error, no waiting, no flood of memory.</summary>
    [Fact]
    public void ADamagedProjectNeverBreaksTheProgram()
    {
        var random = new Random(11);
        var file = VbaTests.Sample().Build();
        var (list, streams) = (Array.Empty<byte>(), VbaTests.Sample().Streams());
        new VbaSample { Modules = VbaTests.Sample().Modules, Spoil = b => list = b }.Build();
        var (most, slowest) = (0L, TimeSpan.Zero);
        void Try(byte[] bytes)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            var watch = Stopwatch.StartNew();
            var r = VbaReport.Of(VbaProject.Read(bytes));
            _ = (r.Weight, r.Reasons, r.IsEmpty);
            (most, slowest) = (Math.Max(most, GC.GetAllocatedBytesForCurrentThread() - before), watch.Elapsed > slowest ? watch.Elapsed : slowest);
        }
        byte[] Broken(byte[] good)
        {
            var bytes = (byte[])good.Clone();
            for (var k = random.Next(1, 6); k > 0; k--)
            {
                var at = random.Next(bytes.Length);
                switch (random.Next(4))
                {
                    case 0:
                        bytes[at] = (byte)random.Next(256);
                        break;
                    case 1:
                        bytes[at] ^= (byte)(1 << random.Next(8));
                        break;
                    case 2:
                        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(Math.Min(at & ~3, bytes.Length - 4)), random.Next(3) switch { 0 => -1, 1 => int.MaxValue, _ => random.Next(64) });
                        break;
                    default:
                        bytes.AsSpan(at, Math.Min(random.Next(200), bytes.Length - at)).Fill((byte)random.Next(256));
                        break;
                }
            }
            return random.Next(20) == 0 ? bytes[..random.Next(bytes.Length)] : bytes;
        }
        for (var i = 0; i < 1500; i++)
        {
            Try(Broken(file));
            // Behind the packing as well, where a change of the file seldom gets to: the list of the modules, and the texts.
            Try(new VbaSample { Modules = [VbaTests.Sample().Modules[2]], Spoil = Broken }.Build());
        }
        // The header, the tables and the directory, place by place.
        for (var at = 0; at < 512; at++)
        {
            foreach (var value in new byte[] { 0, 1, 0x7F, 0xFF })
            {
                var bytes = (byte[])file.Clone();
                bytes[at] = value;
                Try(bytes);
            }
        }
        Assert.True(most < 40_000_000 && slowest < TimeSpan.FromSeconds(5), $"{most:N0} bytes, {slowest}");
    }

    [Fact]
    public void ChainsWithoutAnEndAreLeft()
    {
        var file = VbaSample.Compound([("VBA/dir", new byte[20_000]), ("VBA/A", new byte[20_000])]);
        // Every place in the table leads to the one before it, or to itself.
        var table = 512 * (1 + BitConverter.ToInt32(file, 76));
        foreach (var step in new[] { 0, 1 })
        {
            var bytes = (byte[])file.Clone();
            for (var i = 0; i < 128; i++)
            {
                BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(table + (i * 4)), Math.Max(0, i - step));
            }
            Assert.False(VbaProject.Read(bytes).IsWhole);
        }
    }
}

/// <summary>Hostile ones: far too large, or made to keep a program busy.</summary>
[Collection(nameof(SpeedTests))]
public class VbaHostileTests
{
    [Fact]
    public void TooMuchIsCutShort()
    {
        // 30 modules of 1.2 MB each: more than is read, and it says so.
        var line = "    Range(\"A1\").Value = Range(\"A1\").Value + 1\n";
        var text = "Sub A()\n" + string.Concat(Enumerable.Repeat(line, 1_200_000 / line.Length)) + "End Sub";
        var before = GC.GetAllocatedBytesForCurrentThread();
        var watch = Stopwatch.StartNew();
        var one = VbaSample.Pack(Encoding.ASCII.GetBytes("Attribute VB_Name = \"M\"\r\n" + text.Replace("\n", "\r\n")));
        var file = VbaSample.Compound([.. Enumerable.Range(0, 30).Select(i => ("VBA/M" + i, one))]);
        var made = watch.Elapsed;
        var p = VbaProject.Read(file);
        var r = VbaReport.Of(p);
        Assert.False(p.IsWhole);
        Assert.InRange(p.Modules.Sum(m => (long)m.Text.Length), VbaProject.MaxBytes * 9L / 10, VbaProject.MaxBytes);
        Assert.True(r.Findings.Count <= VbaReport.MaxFindings * 2);
        Assert.True(watch.Elapsed - made < TimeSpan.FromSeconds(20), $"{watch.Elapsed - made}");
        _ = before;
        // Many of everything.
        p = VbaProject.Read(new VbaSample { Modules = [new Module("M", VbaModuleKind.Standard, string.Concat(Enumerable.Range(0, 30_000).Select(i => $"Sub A{i}()\nKill \"x\"\nEnd Sub\n")))] }.Build());
        r = VbaReport.Of(p);
        Assert.Equal(VbaProject.MaxProcedures, p.Modules[0].Procedures.Count);
        Assert.Equal(30_000, r.Counts[VbaAct.Files]);
        Assert.InRange(r.Findings.Count, VbaReport.MaxFindings, VbaReport.MaxFindings * 2);
    }

    /// <summary>Texts that are made to keep a program busy.</summary>
    [Fact]
    public void HostileTextsTakeNoTime()
    {
        const int n = 300_000;
        foreach (var (what, text) in new (string, string)[]
        {
            ("brackets", "Sub A()\nx = " + new string('(', n) + "\nEnd Sub"),
            ("square", "Sub A()\nx = " + new string('[', n) + "\nEnd Sub"),
            ("quotes", "Sub A()\nx = " + new string('"', n) + "\nEnd Sub"),
            ("joined", "Sub A()\nx = \"a\"" + string.Concat(Enumerable.Repeat(" & \"a\"", n / 6)) + "\nEnd Sub"),
            ("lines", "Sub A()\nx = 1 " + string.Concat(Enumerable.Repeat("_\n + 1 ", n / 7)) + "\nEnd Sub"),
            ("colons", "Sub A()\n" + new string(':', n) + "\nEnd Sub"),
            ("reversed", "Sub A()\nx = " + string.Concat(Enumerable.Repeat("StrReverse(", n / 11)) + "\nEnd Sub"),
            ("constants", string.Concat(Enumerable.Range(0, 9000).Select(i => $"Const c{i} = c{i - 1} & c{i - 1} & \"a\"\n"))),
            ("one word", "Sub A()\n" + new string('a', n) + "\nEnd Sub"),
            ("one name", string.Concat(Enumerable.Repeat("Sub A()\nA\nEnd Sub\n", n / 19))),
            ("dots", "Sub A()\nx" + string.Concat(Enumerable.Repeat(".a", n / 2)) + "\nEnd Sub"),
            ("hidden", string.Concat(Enumerable.Repeat("Attribute VB_A = \"\"\"\"\"\"\"\"\"\"\", \"\nAttribute ", n / 40))),
            ("numbers", "Sub A()\nx = Array(" + string.Join(",", Enumerable.Repeat("1", n / 2)) + ")\nEnd Sub"),
        })
        {
            var file = new VbaSample { Modules = [new Module("M", VbaModuleKind.Standard, text)] }.Build();
            var before = GC.GetAllocatedBytesForCurrentThread();
            var watch = Stopwatch.StartNew();
            var r = VbaReport.Of(VbaProject.Read(file));
            var used = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(4) && used < 400_000_000, $"{what}: {watch.Elapsed}, {used:N0} bytes");
            Assert.NotNull(r.Project);
        }
    }
}
