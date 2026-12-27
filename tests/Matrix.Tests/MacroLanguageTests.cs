// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Xml.Linq;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Xunit;

namespace Matrix.Tests;

/// <summary>The macro language: what its lines mean, what is said about mistakes, and where it ends.</summary>
public class MacroLanguageTests
{
    private const string Costs = "Dátum|Kategória|Tétel|Összeg/2026.01.05|Élelmiszer|Kenyér|890/2026.01.07|Rezsi|Villany|12500/2026.02.02|Rezsi|Gáz|18400/2026.02.11|Élelmiszer|Alma|1350";

    internal static MacroProgram Read(Calc c, string text, string language = "hu") => MacroProgram.Read(text.Replace("\r", ""), language, c.Book);

    internal static MacroRunner Run(Calc c, string text, string language = "hu", string selection = "A1", MacroLimits? limits = null)
    {
        var program = Read(c, text, language);
        Assert.True(program.CanRun, string.Join("; ", program.Problems.Select(Said)));
        var runner = new MacroRunner(c.Ed, program, c.S, [Calc.Range(selection)], null, limits);
        runner.RunAll();
        return runner;
    }

    internal static MacroProblem Fails(Calc c, string text, string language = "hu", MacroLimits? limits = null)
    {
        var before = Calc.State(c.Book);
        var steps = c.Book.History.CanUndo;
        var e = Assert.Throws<MacroStoppedException>(() => Run(c, text, language, limits: limits));
        // Whatever happens, nothing of it stays.
        Assert.Equal(before, Calc.State(c.Book));
        Assert.Equal(steps, c.Book.History.CanUndo);
        return e.Problem;
    }

    private static string Said(MacroProblem p) => $"{p.Line + 1}:{p.Start}+{p.Length} {p.Key} {string.Join(",", p.Args)}";

    private static Calc Hu(string? table = null) => table is null ? new Calc("hu-HU") : new Calc("hu-HU").Fill("A1", table);

    // ---- What the lines do ----

    /// <summary>The same small programs in both languages; the last part tells what has to be in the cells.</summary>
    [Theory]
    [InlineData("A1 = 5\nB1 = A1 * 2 + 1", "A1 = 5\nB1 = A1 * 2 + 1", "A1=5 B1=11")]
    [InlineData("legyen x = 3\nx = x + 1\nA1 = x", "let x = 3\nx = x + 1\nA1 = x", "A1=4")]
    [InlineData("LEGYEN X = 3\nKÜLÖNBENI = 2\nA1 = x", "", "")]
    [InlineData("minden i 1-től 5-ig\n  A{i} = i * i\nvége", "for i = 1 to 5\n  A{i} = i * i\nend", "A1=1 A2=4 A3=9 A4=16 A5=25 A6=")]
    [InlineData("minden i 10-től 1-ig lépés -3\n A{i} = i\nvége", "for i = 10 to 1 step -3\n A{i} = i\nend", "A10=10 A7=7 A4=4 A1=1 A2=")]
    [InlineData("minden i 5-től 1-ig\n A{i} = i\nvége\nB1 = 1", "for i = 5 to 1\n A{i} = i\nend\nB1 = 1", "A1= A5= B1=1")]
    [InlineData("legyen n = 0\nismételd 4-szer\n n = n + 2\nvége\nA1 = n", "let n = 0\nrepeat 4 times\n n = n + 2\nend\nA1 = n", "A1=8")]
    [InlineData("legyen n = 0\nismételd 3 alkalommal\n n = n + 1\nvége\nA1 = n", "let n = 0\nrepeat 3 times\n n = n + 1\nend\nA1 = n", "A1=3")]
    [InlineData("legyen n = 1\namíg n < 100\n n = n * 2\nvége\nA1 = n", "let n = 1\nwhile n < 100\n n = n * 2\nend\nA1 = n", "A1=128")]
    [InlineData("A1 = 7\nha A1 > 5 akkor\n B1 = \"nagy\"\nkülönben\n B1 = \"kicsi\"\nvége", "A1 = 7\nif A1 > 5 then\n B1 = \"nagy\"\nelse\n B1 = \"kicsi\"\nend", "B1=nagy")]
    [InlineData("A1 = 5\nha A1 > 5 akkor\n B1 = 1\nkülönben ha A1 = 5 akkor\n B1 = 2\nkülönben\n B1 = 3\nvége", "A1 = 5\nif A1 > 5 then\n B1 = 1\nelse if A1 = 5 then\n B1 = 2\nelse\n B1 = 3\nend", "B1=2")]
    [InlineData("A1 = 1\nha A1 > 5 akkor\n B1 = 1\nkülönben ha A1 = 5 akkor\n B1 = 2\nvége\nC1 = 9", "A1 = 1\nif A1 > 5 then\n B1 = 1\nelse if A1 = 5 then\n B1 = 2\nend\nC1 = 9", "B1= C1=9")]
    [InlineData("ha 1 > 2 akkor A1 = 1 különben A1 = 2\nha 1 < 2 akkor B1 = 3", "if 1 > 2 then A1 = 1 else A1 = 2\nif 1 < 2 then B1 = 3", "A1=2 B1=3")]
    [InlineData("minden i 1-től 10-ig\n ha i = 3 akkor tovább\n ha i = 5 akkor kilép\n A{i} = i\nvége\nB1 = i", "for i = 1 to 10\n if i = 3 then continue\n if i = 5 then break\n A{i} = i\nend\nB1 = i", "A1=1 A2=2 A3= A4=4 A5= B1=5")]
    [InlineData("A1 = 1\nállj\nA1 = 2", "A1 = 1\nstop\nA1 = 2", "A1=1")]
    [InlineData("A1:A3 = 2\nB1 = SZUM(A1:A3)", "A1:A3 = 2\nB1 = SUM(A1:A3)", "A3=2 B1=6")]
    [InlineData("A1 = {1\\2;3\\4}", "A1 = {1,2;3,4}", "A1=1 B1=2 A2=3 B2=4")]
    [InlineData("A1:A3 = 3\nminden c ebben: A1:A3\n c = c * 2\nvége", "A1:A3 = 3\nfor each c in A1:A3\n c = c * 2\nend", "A1=6 A2=6 A3=6 A4=")]
    [InlineData("legyen n = 0\nminden v ebben: {4;5;6}\n n = n + v\nvége\nA1 = n", "let n = 0\nfor each v in {4,5,6}\n n = n + v\nend\nA1 = n", "A1=15")]
    [InlineData("hely h = B2\nh = 4\nA1 = h + 1", "place h = B2\nh = 4\nA1 = h + 1", "B2=4 A1=5")]
    [InlineData("A1 = 4\nlegyen x = A1\nA1 = 9\nB1 = x", "A1 = 4\nlet x = A1\nA1 = 9\nB1 = x", "A1=9 B1=4")]
    [InlineData("A1:A4 = 1\nképlet B1 = SZUM(A1:A4)\nA1 = 5", "A1:A4 = 1\nformula B1 = SUM(A1:A4)\nA1 = 5", "B1=8")]
    [InlineData("A1:A3 = 2\nképlet B1:B3 = A1 * 10\nA2 = 7", "A1:A3 = 2\nformula B1:B3 = A1 * 10\nA2 = 7", "B1=20 B2=70 B3=20")]
    [InlineData("legyen sz = 3\nA1 = 2\nképlet B1 = A1 * sz\nA1 = 5", "let sz = 3\nA1 = 2\nformula B1 = A1 * sz\nA1 = 5", "B1=15")]
    [InlineData("minden i 1-től 3-ig\n A{i} = i\n képlet B{i} = A{i} * 2\nvége\nA3 = 10", "for i = 1 to 3\n A{i} = i\n formula B{i} = A{i} * 2\nend\nA3 = 10", "B1=2 B2=4 B3=20")]
    [InlineData("A1 = 1\nA2 = 2\nA5 = 3\nB1 = UTOLSÓSOR(A:A)\nA{B1 + 1} = \"új\"", "A1 = 1\nA2 = 2\nA5 = 3\nB1 = LASTROW(A:A)\nA{B1 + 1} = \"új\"", "B1=5 A6=új")]
    [InlineData("A1 = 1 // megjegyzés\n// csak ez\n\nB1 = \"http://nem megjegyzés\"", "A1 = 1 // note\n// only this\n\nB1 = \"http://nem megjegyzés\"", "A1=1 B1=http://nem megjegyzés")]
    [InlineData("másold A1 ide C1\nA1 = 3\nmásold A1 ide B1:B3", "copy A1 to C1\nA1 = 3\ncopy A1 to B1:B3", "B1=3 B3=3 C1=")]
    [InlineData("A1 = 3\nhelyezd át A1 ide B2", "A1 = 3\nmove A1 to B2", "A1= B2=3")]
    [InlineData("A1 = 1\nA2 = 2\ntöltsd ki A1:A2 eddig A5", "A1 = 1\nA2 = 2\nfill A1:A2 to A5", "A5=5")]
    [InlineData("A1 = {1;2;3}\nC1 = {10;20;30}\nmásold A1:A3 ide C1 csak értéket, hozzáadva", "A1 = {1;2;3}\nC1 = {10;20;30}\ncopy A1:A3 to C1 values only, added", "C1=11 C2=22 C3=33")]
    [InlineData("A1 = {1;2;3}\nC1 = {10;20;30}\nmásold A1:A4 ide C1 szorozva üresek nélkül\nC4 = 7\nmásold A4:A4 ide C4 osztva, üresek nélkül", "A1 = {1;2;3}\nC1 = {10;20;30}\ncopy A1:A4 to C1 multiplied without blanks\nC4 = 7\ncopy A4:A4 to C4 divided, without blanks", "C1=10 C2=40 C3=90 C4=7")]
    [InlineData("másold A1:A2 ide C1 hivatkozásként\nA2 = 5", "copy A1:A2 to C1 as links\nA2 = 5", "C2=5")]
    [InlineData("A1 = {1;2;3}\nmásold A1:A3 ide C1 csak értéket elforgatva", "A1 = {1;2;3}\ncopy A1:A3 to C1 values only, turned", "C1=1 D1=2 E1=3 C2=")]
    [InlineData("A1:B2 = 1\ntöröld A1:A2", "A1:B2 = 1\nclear A1:A2", "A1= A2= B1=1")]
    [InlineData("A1 = 1\nA2 = 2\nA3 = 3\ntöröld a sort 2", "A1 = 1\nA2 = 2\nA3 = 3\ndelete row 2", "A1=1 A2=3 A3=")]
    [InlineData("A1 = 1\nA2 = 2\núj sor 2\nA2 = 9", "A1 = 1\nA2 = 2\nnew row 2\nA2 = 9", "A1=1 A2=9 A3=2")]
    [InlineData("A1 = 1\nB1 = 2\núj oszlop B\ntöröld az oszlopot 1", "A1 = 1\nB1 = 2\nnew column B\ndelete column 1", "A1= B1=2")]
    [InlineData("A1 = 1\nA2 = 2\nA3 = 3\nA4 = 4\ntöröld a sort 2:3", "A1 = 1\nA2 = 2\nA3 = 3\nA4 = 4\ndelete row 2:3", "A1=1 A2=4 A3=")]
    [InlineData("A1 = HA(1 > 2; \"a\"; \"b\")\nB1 = ÉS(1 = 1; 2 = 2)", "A1 = IF(1 > 2, \"a\", \"b\")\nB1 = AND(1 = 1, 2 = 2)", "A1=b B1=TRUE")]
    public void LinesDoWhatTheySay(string hungarian, string english, string cells)
    {
        if (cells.Length == 0)
        {
            // A name that only begins like a word of the language is a name.
            Assert.Equal("macro.noVariable", Assert.Single(Read(Hu(), hungarian).Problems).Key);
            return;
        }
        foreach (var (text, language) in new[] { (hungarian, "hu"), (english, "en") })
        {
            var c = new Calc(language == "hu" ? "hu-HU" : "en-US");
            var before = Calc.State(c.Book);
            Run(c, text, language);
            Assert.Equal(cells, string.Join(" ", System.Text.RegularExpressions.Regex.Matches(cells, @"[A-Z]+\d+(?==)").Select(m => m.Value + "=" + c[m.Value])));
            // All of it is one step.
            c.Book.History.Undo();
            Assert.Equal(before, Calc.State(c.Book));
            Assert.False(c.Book.History.CanUndo);
        }
    }

    [Fact]
    public void ListsAreSortedAndFiltered()
    {
        var c = Hu(Costs);
        Run(c, "rendezd A1 eszerint \"Kategória\" és \"Összeg\" csökkenő");
        Assert.Equal("Alma|Kenyér|Gáz|Villany", string.Join("|", Enumerable.Range(2, 4).Select(r => c["C" + r])));
        Run(c, "rendezd A1:D5 eszerint D");
        Assert.Equal("Kenyér|Alma|Villany|Gáz", string.Join("|", Enumerable.Range(2, 4).Select(r => c["C" + r])));
        Run(c, "rendezd A1 eszerint 4 csökkenő");
        Assert.Equal("Gáz", c["C2"]);
        string Hidden() => string.Join(",", Enumerable.Range(1, 5).Where(r => c.S.Cells.Props(r - 1).Hidden));
        Run(c, "szűrd A1 ahol \"Kategória\" = \"Rezsi\"");
        Assert.Equal("4,5", Hidden());
        Run(c, "legyen határ = 13000\nszűrd A1 ahol \"Összeg\" > határ");
        Assert.Equal("3,4,5", Hidden());
        Run(c, "szűrd A1 ahol \"Összeg\" >= 1000 és \"Összeg\" <= 13000 és B <> \"Rezsi\"");
        Assert.Equal("2,3,5", Hidden());
        Run(c, "minden látszik");
        Assert.Equal("", Hidden());
        Assert.NotEmpty(c.S.Filters);
        Run(c, "szűrő ki");
        Assert.Empty(c.S.Filters);
    }

    [Fact]
    public void CellsLookAsTheyAreTold()
    {
        var c = Hu(Costs);
        Run(c, """
            formázd A1:D1 félkövér, sárga háttér, kék betű, középre
            számformátum D2:D5 = "0,00"
            oszlopszélesség B = 30
            sormagasság 1 = 40
            rejtsd el C:C
            egyesítsd F1:H1
            jegyzet A1 = "Ez egy jegyzet"
            rögzítsd A2
            """);
        var head = c.Book.Styles[c.S.StyleAt(0, 0)];
        Assert.True(head.Bold);
        Assert.Equal(HAlign.Center, head.HAlign);
        Assert.Equal("890,00", c.Shown("D2"));
        Assert.True(c.S.ColumnAt(2) is { Hidden: true });
        Assert.Equal("F1:H1", A1.Range(Assert.Single(c.S.Merges)));
        Assert.Equal("Ez egy jegyzet", Assert.Single(c.S.Notes.All).Text);
        Run(c, "mutasd C:C\nválaszd szét F1:H1\njegyzet A1 = \"\"\ntöröld a formázást A1:D1");
        Assert.False(c.S.ColumnAt(2) is { Hidden: true });
        Assert.Empty(c.S.Merges);
        Assert.Empty(c.S.Notes.All);
        Assert.False(c.Book.Styles[c.S.StyleAt(0, 0)].Bold);
        Assert.Equal("Dátum", c["A1"]);
    }

    [Fact]
    public void SheetsAreMadeNamedAndLeft()
    {
        var c = Hu(Costs);
        var runner = Run(c, """
            új lap "Összesítő"
            A1 = "Összesen"
            B1 = SZUM(Munka1!D2:D5)
            képlet B2 = SZUM(Munka1!D2:D5)
            lap "Munka1"
            F1 = Összesítő!B1
            legyen név = "Összesítő"
            F2 = {név}!B2
            lapnév "Összesítő" = "Vége"
            F3 = LAPNÉV()
            F4 = VANLAP("Vége")
            """.Replace("LAPNÉV()", "LAPNEVE()"));
        Assert.Equal(["Munka1", "Vége"], c.Book.Sheets.Select(s => s.Name));
        Assert.Equal("33140", c["F1"]);
        Assert.Equal("33140", c["F2"]);
        Assert.Equal("Munka1", c["F3"]);
        Assert.Equal("TRUE", c["F4"]);
        Assert.Equal("=SZUM(Munka1!D2:D5)", c.Formula("B2", c.Book.Sheets[1]));
        Assert.Same(c.S, runner.LastSheet);
        Run(c, "töröld a lapot \"Vége\"");
        Assert.Single(c.Book.Sheets);
        c.Book.History.Undo();
        Assert.Equal(2, c.Book.Sheets.Count);
        // The last sheet stays.
        Assert.Equal("macro.stop.refused", Fails(Hu(), "töröld a lapot \"Munka1\"").Key);
    }

    [Fact]
    public void MessagesAreCollected()
    {
        var c = Hu(Costs);
        var runner = Run(c, "üzenet \"Összesen: \" & SZUM(D2:D5) & \" Ft\"\nállj \"Kész\"");
        Assert.Equal(["Összesen: 33140 Ft", "Kész"], runner.Messages);
        Assert.False(c.Book.History.CanUndo && c.Book.History.UndoName == "undo.macro");
    }

    [Fact]
    public void TheSelectionIsAPlace()
    {
        var c = Hu(Costs);
        Run(c, "minden c ebben: kijelölés\n c = c + 1\nvége", selection: "D2:D3");
        Assert.Equal("891", c["D2"]);
        Assert.Equal("12501", c["D3"]);
        Assert.Equal("18400", c["D4"]);
    }

    /// <summary>What a macro puts into a cell is a value; only "formula" makes a formula.</summary>
    [Fact]
    public void TextsNeverBecomeFormulas()
    {
        var c = Hu();
        Run(c, "A1 = \"=1+1\"\nA2 = \"2026.01.05\"\nA3 = \"007\"\nA4 = \"=HIPERHIVATKOZÁS(\"\"http://example.org\"\")\"");
        Assert.Equal("=1+1", c["A1"]);
        Assert.Equal("2026.01.05", c["A2"]);
        Assert.Equal("007", c["A3"]);
        Assert.All(c.S.Cells.In(Area.Whole), x => Assert.Null(x.Cell.Formula));
    }

    /// <summary>A day stays a day, money stays money.</summary>
    [Fact]
    public void KindsOfNumbersAreKept()
    {
        var c = Hu(Costs);
        c.Ed.SetStyle(c.S, [Calc.Range("D2:D5")], new StyleChange { Format = "#,##0 \"Ft\"" });
        Run(c, "F1 = A2\nF2 = D3\nlegyen nap = A2\nF3 = nap + 1\nF4 = SZUM(D2:D5)\nF5:F6 = A2:A3");
        Assert.Equal(c.Shown("A2"), c.Shown("F1"));
        Assert.Equal(c.Shown("D3"), c.Shown("F2"));
        Assert.StartsWith("2026.", c.Shown("F3"));
        Assert.EndsWith("Ft", c.Shown("F4"));
        Assert.Equal(c.Shown("A3"), c.Shown("F6"));
    }

    [Fact]
    public void RecordingsArePlayedAsAPart()
    {
        var c = Hu(Costs);
        var recording = MacroTests.Record(c, () => c.Ed.SetStyle(c.S, [Calc.Range("A1:D1")], new StyleChange { Bold = true }));
        c.Book.History.Undo();
        c.Ed.KeepRecording(recording, c.S);
        var before = Calc.State(c.Book);
        Run(c, "lejátszd \"" + recording.Name + "\"\nF1 = 1");
        Assert.True(c.Book.Styles[c.S.StyleAt(0, 0)].Bold);
        Assert.Equal("1", c["F1"]);
        c.Book.History.Undo();
        Assert.Equal(before, Calc.State(c.Book));
        Assert.Equal("macro.stop.noRecording", Fails(c, "F1 = 1\nlejátszd \"nincs ilyen\"").Key);
    }

    // ---- The help ----

    private static Calc ForExamples(string language)
    {
        var c = language == "hu" ? Hu(Costs) : new Calc().Fill("A1", "Date|Category|Item|Amount/2026-01-05|Food|Bread|890/2026-01-07|Bills|Power|12500/2026-02-02|Bills|Gas|18400/2026-02-11|Food|Apple|1350");
        c.Ed.KeepRecording(MacroTests.Record(c, () => c["J1"] = "1") with { Name = language == "hu" ? "Felvétel 1" : "Recording 1" }, c.S);
        // Playing it has something to do.
        c["J1"] = "2";
        return c;
    }

    /// <summary>What the two README files show as an example works.</summary>
    [Theory]
    [InlineData("README.md", "hu", "SZUM(C:C)")]
    [InlineData("README.en.md", "en", "SUM(C:C)")]
    public void TheExampleInTheReadmeWorks(string file, string language, string sum)
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder!.FullName, "Matrix.slnx")))
        {
            folder = folder.Parent;
        }
        var parts = File.ReadAllText(Path.Combine(folder.FullName, file)).ReplaceLineEndings("\n").Split("  ```\n");
        Assert.Equal(3, parts.Length);
        var text = string.Join("\n", parts[1].TrimEnd('\n').Split('\n').Select(l => l[2..]));
        var c = new Calc(language == "hu" ? "hu-HU" : "en-US");
        (c["C1"], c["C2"], c["C3"], c["C4"]) = (language == "hu" ? "Bevétel" : "Takings", "1200", "800", "2500");
        var program = MacroProgram.Read(text, language, c.Book);
        Assert.Empty(program.Problems);
        new MacroRunner(c.Ed, program, c.S, [default], null).RunAll();
        Assert.Equal("4500", c["E2"]);
        Assert.Equal(sum, c.Formula("E2").TrimStart('='));
        Assert.Equal("True|False|True", $"{c.S.BaseLook(1, 0).Bold}|{c.S.BaseLook(2, 0).Bold}|{c.S.BaseLook(3, 2).Bold}");
    }

    public static IEnumerable<object[]> Examples => MacroExamples.All.SelectMany(e => new object[][] { [e.Name, "hu"], [e.Name, "en"] });

    /// <summary>What the help shows can be done as it stands there.</summary>
    [Theory]
    [MemberData(nameof(Examples))]
    public void ExamplesOfTheHelpWork(string name, string language)
    {
        var c = ForExamples(language);
        var text = MacroExamples.All.Single(e => e.Name == name).For(language).Replace("\r", "");
        var runner = Run(c, text, language, "E2:E5");
        Assert.True(c.Book.History.UndoName == "undo.macro" || runner.Messages.Count > 0);
        // They are also written as the editor would put them.
        var lines = text.Split('\n');
        Assert.Equal(lines.Select(l => (l.Length - l.TrimStart().Length) / 2), MacroScanner.Levels(lines));
    }

    [Fact]
    public void EveryCommandIsInTheHelp()
    {
        foreach (var hungarian in new[] { true, false })
        {
            var used = MacroExamples.All.SelectMany(e => e.For(hungarian ? "hu" : "en").Replace("\r", "").Split('\n')).SelectMany(l => MacroScanner.Parts(l).Where(p => p.Part == MacroPart.Command).Select(p => MacroWords.Fold(string.Join(' ', l.Substring(p.Start, p.Length).Split(' '))))).ToHashSet();
            Assert.Equal([], MacroWords.Commands.Select(c => MacroWords.Fold(hungarian ? c.Hungarian : c.English)).Where(c => !used.Contains(c)));
        }
    }

    [Theory]
    [InlineData("ha A1 > 5 akkor üzenet \"a // b\" // megjegyzés", "Command:ha Place:A1 Number:5 Link:akkor Command:üzenet Text:\"a // b\" Comment:// megjegyzés")]
    [InlineData("  minden i 2-től UTOLSÓSOR(A:A)-ig lépés 2", "Command:minden Number:2 Link:-től Function:UTOLSÓSOR Link:-ig Link:lépés Number:2")]
    [InlineData("különben ha x = 1,5 akkor", "Command:különben Command:ha Number:1,5 Link:akkor")]
    [InlineData("B{i} = 'Havi lap'!$C$3 + DARAB.HA(A1:A5; \"x\")", "Place:B Place:'Havi lap' Place:$C$3 Function:DARAB.HA Place:A1 Place:A5 Text:\"x\"")]
    [InlineData("töröld a lapot \"lezár", "Command:töröld a lapot Text:\"lezár")]
    [InlineData("lap = 5", "Number:5")]
    [InlineData("if a then b = 1 else stop", "Command:if Link:then Number:1 Link:else Command:stop")]
    public void PartsOfALineHaveTheirColours(string line, string parts) => Assert.Equal(parts, string.Join(' ', MacroScanner.Parts(line).Select(p => p.Part + ":" + line.Substring(p.Start, p.Length))));

    // ---- What is wrong, and where ----

    [Theory]
    [InlineData("A1 = ", "1:0+4 macro.needsValue")]
    [InlineData("A1 = \"abc", "1:5+4 macro.quote")]
    [InlineData("A1 = SZUM(B1:B3", "1:9+1 macro.parenthesis (")]
    [InlineData("A1 = (1 + 2))", "1:12+1 macro.parenthesisMore )")]
    [InlineData("A1 = SZUM(A2, A3)", "1:12+1 macro.comma")]
    [InlineData("A1 = SZUMM(A2)", "1:5+5 macro.functionPerhaps SZUMM,SZUM")]
    [InlineData("A1 = NINCSILYENFÜGGVÉNY(A2)", "1:5+18 macro.functionUnknown NINCSILYENFÜGGVÉNY")]
    [InlineData("legyen összeg = 1\nA1 = öszeg", "2:5+5 macro.noNamePerhaps öszeg,összeg")]
    [InlineData("A1 = valami", "1:5+6 macro.noName valami")]
    [InlineData("x = 5", "1:0+1 macro.noVariable x,legyen x = …")]
    [InlineData("legyen A1 = 5", "1:7+2 macro.nameCell A1")]
    [InlineData("legyen ha = 5", "1:7+2 macro.nameTaken ha")]
    [InlineData("legyen 2x = 5", "1:7+2 macro.nameBad 2x")]
    [InlineData("legyen A1:A2 = 5", "1:7+5 macro.letCell A1:A2")]
    [InlineData("ha A1 > 5\nB1 = 1\nvége", "1:0+9 macro.needsWord akkor")]
    [InlineData("ha A1 > 5 akkor\nB1 = 1", "1:0+15 macro.noEnd ha A1 > 5 akkor")]
    [InlineData("vége", "1:0+4 macro.noStart vége")]
    [InlineData("különben", "1:0+8 macro.noIf különben")]
    [InlineData("kilép", "1:0+5 macro.noLoop kilép")]
    [InlineData("minden i 1-10\nvége", "1:0+13 macro.needsRange minden i 2-től 10-ig,minden i ebben: B2:B10")]
    [InlineData("csinálj valamit", "1:0+15 macro.unknown csinálj")]
    [InlineData("formázd A1 csillogó", "1:11+8 macro.needsLook")]
    [InlineData("formázd A1 félkövér, csillogó", "1:21+8 macro.lookUnknown csillogó")]
    [InlineData("SZUM(A1:A2) = 5", "1:0+11 macro.notPlace SZUM(A1:A2)")]
    [InlineData("másold A1", "1:0+9 macro.needsWord ide")]
    [InlineData("rendezd A1", "1:0+10 macro.needsWord eszerint")]
    [InlineData("lejátszd A1", "1:9+2 macro.needsRecording")]
    [InlineData("ha 1 = 1 akkor ismételd 3-szor", "1:15+15 macro.notInside ismételd")]
    [InlineData("A1 = HA()", "1:5+2 macro.arguments HA,2–3")]
    [InlineData("képlet A1 = UTOLSÓSOR(B:B)", "1:12+14 macro.onlyMacro UTOLSÓSOR")]
    public void MistakesAreNamedWhereTheyAre(string text, string said)
    {
        var problems = Read(Hu(), text).Problems;
        Assert.Contains(said, problems.Select(p => Said(p).TrimEnd()));
        Assert.False(Read(Hu(), text).CanRun);
    }

    [Fact]
    public void EveryMistakeIsFoundAtOnce()
    {
        var problems = Read(Hu(), "A1 = \nB1 = 2\nC1 = nincs\nvége\nha 1 = 1 akkor").Problems;
        Assert.Equal([0, 2, 3, 4], problems.Select(p => p.Line));
        // Not endlessly many.
        Assert.InRange(Read(Hu(), string.Concat(Enumerable.Repeat("???\n", 1000))).Problems.Count, 10, 60);
    }

    /// <summary>While somebody types, every beginning of a program is read as well: nothing may throw.</summary>
    [Fact]
    public void HalfWrittenProgramsAreRead()
    {
        const string text = "legyen x = \"a\"\nminden i 2-től UTOLSÓSOR(A:A)-ig lépés 2\n  ha A{i} <> \"\" akkor\n    képlet B{i} = SZUM(A{i}:A{i+1}) * 2\n  különben ha ÉS(i > 3; x = \"a\") akkor\n formázd A{i}:B{i} félkövér, piros háttér\n vége\nvége\nszűrd A1 ahol \"X\" >= 5 és B = 'Lap 1'!A1\nmásold A1 ide {x}!B2 csak értéket";
        var c = Hu(Costs);
        for (var i = 0; i <= text.Length; i++)
        {
            foreach (var line in text[..i].Split('\n').Concat(text[i..].Split('\n')))
            {
                var at = 0;
                foreach (var (start, length, _) in MacroScanner.Parts(line))
                {
                    Assert.True(start >= at && length > 0 && start + length <= line.Length, line);
                    at = start + length;
                }
            }
            Read(c, text[..i]);
            Read(c, text[i..]);
            Read(c, text[..i], "en");
            // … and with a letter lost or doubled.
            Read(c, i < text.Length ? text.Remove(i, 1) : text);
            Read(c, i < text.Length ? text.Insert(i, text[i].ToString()) : text);
        }
        Assert.Empty(Read(c, text).Problems);
    }

    // ---- In the file ----

    private static Workbook Again(Workbook book)
    {
        var file = XlsxWriter.Write(book);
        PreservationTests.AssertValid(file);
        XlsxWriter.Verify(book, file);
        return XlsxReader.Read(file, book.Culture);
    }

    [Theory]
    [InlineData("A1 = 1")]
    [InlineData("")]
    [InlineData("\n\n")]
    [InlineData("  \n\tA1 = \"<a href='x'>&amp;]]>\" // űő \n\n  ")]
    [InlineData("ez még nem jó (")]
    public void MacrosAreKeptInTheFile(string text)
    {
        var c = Hu(Costs);
        c.Ed.KeepRecording(MacroTests.Record(c, () => c["F1"] = "1") with { Name = "Felvétel" }, c.S);
        c.Ed.KeepMacro(new Macro("m1", " Havi\nzárás ", "hu", text), c.S);
        c.Ed.AddButton(c.S, c.Book.Recordings[1], new DrawingPlace(new CellPos(1, 7), (0, 0), new CellPos(3, 9), (0, 0), (0, 0), (400, 200)));
        var book = Again(c.Book);
        Assert.Equal(["Felvétel", "Havi zárás"], book.Recordings.Select(r => r.Name));
        Assert.Null(book.Recordings[0].Macro);
        Assert.Equal(text, book.Recordings[1].Macro!.Text);
        Assert.Equal(c.Book.Recordings[1].Digest, book.Recordings[1].Digest);
        // Changed in its place, with its button, and back.
        var ed = new Editor(book);
        ed.KeepMacro(book.Recordings[1].Macro! with { Name = "Zárás", Text = "A1 = 2\r\nA2 = 3" }, book.Sheets[0]);
        Assert.Equal("A1 = 2\nA2 = 3", book.Recordings[1].Macro!.Text);
        Assert.Contains("Zárás", book.Package!.Xml("xl/drawings/drawing1.xml")!.ToString());
        book.History.Undo();
        Assert.Equal(text, book.Recordings[1].Macro!.Text);
        // Names are for both kinds together.
        Assert.Throws<EditRefusedException>(() => ed.KeepMacro(new Macro("m2", "felvétel", "hu", ""), book.Sheets[0]));
        Assert.Throws<EditRefusedException>(() => ed.KeepMacro(new Macro("m2", "Nagy", "hu", new string('x', Macro.MaxText + 1)), book.Sheets[0]));
        ed.DeleteRecording("m1", book.Sheets[0]);
        Assert.Single(book.Recordings);
        Assert.Empty(Drawing.Of(book.Sheets[0]));
        Again(book);
    }

    [Fact]
    public void AMacroOfALaterVersionStaysInTheFile()
    {
        var c = Hu();
        c.Ed.KeepMacro(new Macro("m1", "Jó", "hu", "A1 = 1"), c.S);
        var package = OoxmlPackage.Read(XlsxWriter.Write(c.Book));
        var root = package.Xml("customXml/item1.xml")!;
        var n = root.Name.Namespace;
        root.Add(new XElement(n + "macro", new XAttribute("id", "m2"), new XAttribute("name", "Németül"), new XAttribute("language", "de"), "A1 = 1"), new XElement(n + "macro", new XAttribute("id", "m3"), new XAttribute("name", "Rejtett"), new XAttribute("language", "hu"), "A1 = 1" + (char)0x202E + "2"));
        package.Set("customXml/item1.xml", root);
        var book = XlsxReader.Read(package.ToBytes(), c.Book.Culture);
        Assert.Equal([true, false, false], book.Recordings.Select(r => r.Macro is not null));
        new Editor(book).KeepMacro(book.Recordings[0].Macro! with { Text = "A1 = 2" }, book.Sheets[0]);
        Assert.Equal(["Jó", "Németül", "Rejtett"], Again(book).Recordings.Select(r => r.Name));
        Assert.Contains("\"de\"", Again(book).Package!.Xml("customXml/item1.xml")!.ToString());
    }

    // ---- Stopping ----

    [Theory]
    [InlineData("A1 = 1\nha B1 & \"x\" akkor A1 = 2", "2 macro.stop.condition")]
    [InlineData("A1 = 1\nlegyen n = \"szöveg\"\nismételd n-szer\nvége", "3 macro.stop.number")]
    [InlineData("A1 = 1\nminden i 1-től 5-ig lépés 0\nvége", "2 macro.stop.stepZero")]
    [InlineData("A1 = 1\nha 1/0 = 1 akkor A1 = 2", "2 macro.stop.error")]
    [InlineData("A1 = 1\nA{0} = 1", "2 macro.stop.place")]
    [InlineData("A1 = 1\nA1:A2 = {1;2;3}", "2 macro.stop.size")]
    [InlineData("A1 = 1\nlap \"nincs\"", "2 macro.stop.refused")]
    [InlineData("A1 = 1\nnumber format A1 = \"??[[\"", "2 macro.stop.format")]
    public void WhatCannotBeDoneIsTakenBack(string text, string said)
    {
        var p = Fails(Hu(Costs), text);
        Assert.Equal(said, $"{p.Line + 1} {p.Key}");
    }

    [Fact]
    public void EndlessLoopsAreStopped()
    {
        var c = Hu(Costs);
        Assert.Equal("macro.stop.steps", Fails(c, "A1 = 1\namíg igaz\nvége", limits: new MacroLimits { Steps = 10_000 }).Key);
        Assert.Equal("macro.stop.time", Fails(c, "legyen x = 0\namíg igaz\n x = x + 1\nvége", limits: new MacroLimits { Time = TimeSpan.FromMilliseconds(300) }).Key);
        Assert.Equal("macro.stop.changes", Fails(c, "legyen i = 0\namíg igaz\n i = i + 1\n F1 = i\nvége", limits: new MacroLimits { Changes = 500 }).Key);
        Assert.Equal("macro.stop.memory", Fails(c, "legyen x = \"abcdefgh\"\nlegyen y = SORSZÁMLISTA(5000; 5000)", limits: new MacroLimits { Bytes = 50_000_000 }).Key);
    }

    /// <summary>The window asks for a little work at a time, so the button for stopping can be pressed.</summary>
    [Fact]
    public void ItCanBeStoppedInBetween()
    {
        var c = Hu(Costs);
        var before = Calc.State(c.Book);
        var runner = new MacroRunner(c.Ed, Read(c, "legyen i = 0\namíg igaz\n i = i + 1\n F{1 + MARADÉK(i; 50)} = i\nvége"), c.S, [Calc.Range("A1")]);
        for (var i = 0; i < 5; i++)
        {
            Assert.True(runner.Work(TimeSpan.FromMilliseconds(5)));
        }
        Assert.True(runner.Steps > 5);
        runner.Cancel();
        Assert.Equal(before, Calc.State(c.Book));
        Assert.False(runner.Work(TimeSpan.FromSeconds(1)));
        c["F1"] = "utána";
        Assert.Equal("utána", c["F1"]);
    }
}
