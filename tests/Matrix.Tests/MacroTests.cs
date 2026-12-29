// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Reflection;
using System.Text.Json.Serialization;
using System.Xml.Linq;
using Matrix.Common.Forms;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Charts;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Matrix.Sheets.Pivots;
using Matrix.Sheets.Shapes;
using Xunit;
using SortKey = Matrix.Sheets.Editing.SortKey;

namespace Matrix.Tests;

/// <summary>Steps written down while they are done, and done again.</summary>
public class MacroTests
{
    private const string Costs = "Dátum|Kategória|Tétel|Összeg/2026.01.05|Élelmiszer|Kenyér|890/2026.01.07|Rezsi|Villany|12500/2026.02.02|Rezsi|Gáz|18400/2026.02.11|Élelmiszer|Alma|1350";

    private static Area R(string a1) => Calc.Range(a1);

    private static CellPos P(string a1) => new(Calc.At(a1).Row, Calc.At(a1).Col);

    private static DrawingPlace Place(string from, string to) => new(P(from), (0, 0), P(to), (0, 0), (0, 0), (400, 200));

    /// <summary>Records what is done; every recording goes through the text that is kept in the file.</summary>
    internal static Recording Record(Calc c, Action act, PlayWhere where = PlayWhere.OpenSheet, string at = "A1", Sheet? on = null)
    {
        Recording? made;
        using (var recorder = new Recorder(c.Ed, on ?? c.S, P(at)))
        {
            act();
            made = recorder.ToRecording("Próba", where);
        }
        Assert.NotNull(made);
        var text = made.ToText();
        var read = Recording.FromText(text, made.Id, made.Name);
        Assert.NotNull(read);
        Assert.Equal(text, read.ToText());
        Assert.Equal(made.Digest, read.Digest);
        return read;
    }

    internal static Player Play(Calc c, Recording r, Sheet? on = null, string at = "A1")
    {
        var player = new Player(c.Ed, r, on ?? c.S, P(at));
        player.PlayAll();
        return player;
    }

    private static string Row(Sheet s, string area) => string.Join("|", Enumerable.Range(R(area).Row1, R(area).Rows).SelectMany(r => Enumerable.Range(R(area).Col1, R(area).Cols).Select(c => Calc.Text(s.ValueAt(r, c)))));

    // ---- Every command ----

    private static readonly (string Name, Action<Calc> Before, Action<Calc> Act)[] All =
    [
        ("type", c => { }, c => { c["F2"] = "12,5"; c["F3"] = "=F2*2"; c["F4"] = "2026.03.01"; c["F5"] = "szöveg"; }),
        ("typeMany", c => { }, c => c.Ed.SetInputs(c.S, [R("F2:F5"), R("H2:H3")], P("F3"), "=D3*2")),
        ("choose", c => c.Ed.SetCheck(c.S, null, [R("F2:F3")], new CheckDraft(CheckKind.List) { Items = ["igen", "nem"] }), c => c.Ed.Choose(c.S, 1, 5, c.S.Checks.ChoicesAt(1, 5)!.Shown[1])),
        ("clear", c => { }, c => { c.Ed.Clear(c.S, [R("D2:D3")]); c.Ed.Clear(c.S, [R("A2:A3")], false, true); }),
        ("format", c => { }, c => c.Ed.SetStyle(c.S, [R("A1:D1"), R("D2:D5")], new StyleChange { Bold = true, Fill = 0xFFEE00, Color = -1, Format = "#,##0 \"Ft\"", HAlign = HAlign.Center, FontSize = 14, Underline = Underline.Single })),
        ("border", c => { }, c => c.Ed.SetBorders(c.S, [R("A1:D5")], BorderKind.Outline, LineStyle.Medium, new Rgb(0x112233))),
        ("protect", c => { }, c => { c.Ed.SetStyle(c.S, [R("D2:D5")], new StyleChange { Locked = false, HidesFormula = true }); c.Ed.Protect(c.S, Permissions.Sort | Permissions.Cells); c["D2"] = "900"; c.Ed.Unprotect(c.S); c.Ed.Protect(c.S, Permissions.None); }),
        ("protectBook", c => { }, c => { c.Ed.ProtectBook(); c.Ed.UnprotectBook(); c.Ed.AddSheet(1); c.Ed.ProtectBook(); }),
        ("letters", c => { }, c => { c.Ed.SetLetters(c.S, 1, 2, 0, 3, new StyleChange { Bold = true, Color = 0xC00000 }); c.Ed.SetLetters(c.S, 1, 2, 5, 1, new StyleChange { Raise = Raise.Sub, FontSize = 9 }); }),
        ("namedStyles", c => { }, c =>
        {
            c.Ed.ApplyStyle(c.S, [R("A1:D1")], c.Ed.CellStyles.First(s => s.BuiltIn == 16));
            c.Ed.SetStyle(c.S, [R("F1")], new StyleChange { Fill = 0xFFEE00 });
            c.Ed.KeepStyle("Saját", c.S, 0, 5);
            c.Ed.ApplyStyle(c.S, [R("A2:A5")], c.Ed.CellStyles.First(s => s.Name == "Saját"));
            c.Ed.SetStyle(c.S, [R("F1")], new StyleChange { Fill = 0x00EE00 });
            c.Ed.KeepStyle("Saját", c.S, 0, 5, true);
            c.Ed.KeepStyle("Másik", c.S, 0, 5);
            c.Ed.DeleteStyle("Másik", c.S);
        }),
        ("numbers out of texts", c => { c.Ed.SetStyle(c.S, [R("F2:F5")], new StyleChange { Format = "@" }); c["F2"] = "12"; c["F3"] = "13"; c["F4"] = "alma"; }, c => { c.Ed.SetQuiet(c.S, [R("F2:F3")], SuspectKind.TextNumber, true); c.Ed.SetQuiet(c.S, [R("F3")], SuspectKind.TextNumber, false); c.Ed.MakeNumbers(c.S, [R("F2:F5")]); }),
        ("boxes", c => { }, c => { c.Ed.SetBoxes(c.S, [R("F2:F5")], true); c.Ed.Tick(c.S, [R("F2:F3")], true); c.Ed.Tick(c.S, [R("F3")], false); c.Ed.SetBoxes(c.S, [R("F5")], false); }),
        ("width", c => { }, c => { c.Ed.SetWidth(c.S, 1, 2, 25.5); c.Ed.SetWidth(c.S, 2, 2, null); }),
        ("fitWidth", c => { }, c => c.Ed.FitWidth(c.S, 0, 3, _ => null)),
        ("height", c => { }, c => { c.Ed.SetHeight(c.S, 1, 2, 40); c.Ed.SetHeight(c.S, 2, 2, null); }),
        ("hide", c => { }, c => { c.Ed.HideRows(c.S, 2, 3, true); c.Ed.HideCols(c.S, 1, 1, true); c.Ed.HideRows(c.S, 3, 3, false); }),
        ("merge", c => { }, c => { c.Ed.Merge(c.S, R("F1:H1"), true); c.Ed.Merge(c.S, R("F3:F4"), false); c.Ed.Unmerge(c.S, R("F3:F4")); }),
        ("freeze", c => { }, c => { c.Ed.Freeze(c.S, 1, 1); c.Ed.ShowGridLines(c.S, false); }),
        ("window", c => { }, c => { c.Ed.CutWindow(c.S, new WindowCut(120, 200)); c.Ed.CutWindow(c.S, null); c.Ed.CutWindow(c.S, new WindowCut(0, 150)); }),
        ("views", c => c.Ed.Freeze(c.S, 2, 1), c => { c.Ed.LookAt(c.S, ViewKind.Pages); c.Ed.LookAt(c.S, ViewKind.Breaks, 2, 1); c.Ed.MoveBreak(c.S, true, 50, 30); c.Ed.MoveBreak(c.S, true, 30, 60, 80); c.Ed.MoveBreak(c.S, false, 9, 3); }),
        ("name", c => c.Ed.DefineName("régi", c.S, R("A1")), c => { c.Ed.DefineName("összegek", c.S, R("D2:D5")); c["F1"] = "=SZUM(összegek)"; c.Ed.DeleteName(c.Book.Names.First(n => n.Name == "régi"), c.S); }),
        ("nameAnything", c => { c.Ed.DefineName("régi", c.S, R("D2:D5")); c["F1"] = "=SZUM(régi)"; }, c =>
        {
            DefinedName Named(string name, Sheet? scope = null) => c.Book.Names.First(n => n.Name == name && n.Scope == scope);
            c.Ed.SetName(null, "Áfa", "27%", c.S, P("F2"), null, "kulcs");
            c.Ed.SetName(null, "Bruttó", "=SZUM(régi)*(1+Áfa)", c.S, P("F2"));
            c.Ed.SetName(null, "Áfa", "5%", c.S, P("F2"), c.S);
            c["F2"] = "=Bruttó+Áfa";
            c.Ed.SetName(Named("régi"), "Összegek", null, c.S, P("F2"));
            c.Ed.SetName(Named("Áfa"), "Áfa", "=D2/100", c.S, P("F2"), null, "");
            c.Ed.DeleteName(Named("Áfa", c.S), c.S);
        }),
        ("goal", c => { c["F1"] = "10"; c["F2"] = "=F1*3"; c["F3"] = "=INT(F1)*7"; }, c =>
        {
            c.Ed.SetGoal(c.Ed.SeekGoal(c.S, P("F2"), 60, c.S, P("F1")).Run());
            c.Ed.SetGoal(c.Ed.SeekGoal(c.S, P("F3"), 100, c.S, P("F1")).Run());
        }),
        ("cases", c => { c["F1"] = "5%"; c["F2"] = "20"; c["F3"] = "=F1*F2"; }, c =>
        {
            c.Ed.SaveCase(c.S, "Olcsó", [(P("F1"), .03), (P("F2"), null)], "ha engednek");
            c.Ed.SaveCase(c.S, "Drága", [(P("F1"), .08)]);
            c.Ed.SaveCase(c.S, "Nagyon drága", [(P("F1"), .09), (P("F2"), "sok")], instead: "Drága");
            c.Ed.SetCaseResults(c.S, [P("F3")]);
            c.Ed.ShowCase(c.S, "Olcsó");
            c.Ed.ReportCases(c.S, [P("F3")], new Dictionary<CellPos, string> { [P("F1")] = "Kamat" }, "Esetek");
            c.Ed.DeleteCase(c.S, "nagyon drága");
        }),
        ("whatIf", c => { c["F1"] = "5%"; c["F2"] = "20"; c["F3"] = "=F1*F2"; }, c =>
        {
            c.Ed.MakeWhatIfTable(c.S, new WhatIfTable([new(null, P("F3"), "Mennyi")], new(P("F1"), "Kamat", [.01, .02]), null, P("H1")));
            c.Ed.MakeWhatIfTable(c.S, new WhatIfTable([new(null, P("F3"), "Mennyi")], new(P("F1"), "Kamat", [.01, .02]), new(P("F2"), "Év", [10, 30]), P("H10")));
        }),
        ("forecast", c => { }, c => c.Ed.MakeForecast(new ForecastPlan(c.S, R("D2:D5"), null, 3, 0, .8, false) { GapsAreZero = true }, "Előre")),
        ("copy", c => { }, c => { c.Ed.Paste(c.Ed.Copy(c.S, R("A1:D3")), c.S, R("F1")); c.Ed.Paste(c.Ed.Copy(c.S, R("A1:B3")), c.S, R("F10"), PasteWhat.Values, true); }),
        ("cut", c => c["F1"] = "=D2", c => c.Ed.Paste(c.Ed.Cut(c.S, R("D1:D5")), c.S, R("H1"))),
        ("fill", c => { c["F1"] = "1"; c["F2"] = "2"; }, c => { c.Ed.Fill(c.S, R("F1:F2"), R("F1:F6")); c.Ed.Fill(c.S, R("F1:F2"), R("F1:H2"), true); }),
        ("replace", c => { }, c => { c.Ed.Replace(c.S, 1, 1, new FindOptions("Élelmi"), "Étel"); c.Ed.ReplaceAll(c.S, new FindOptions("Rezsi") { WholeCell = true }, "Számla"); c.Ed.ReplaceAll(c.S, new FindOptions("nincs ilyen"), "x"); }),
        ("link", c => { }, c => { c.Ed.SetLink(c.S, P("F1"), LinkTarget.From("https://example.org/a?b=1")!, "Oldal"); c.Ed.SetLink(c.S, P("F2"), "Munka1!B2"); c.Ed.SetLink(c.S, P("F3"), "Munka1!B2", "Oda"); c.Ed.DeleteLinks(c.S, [R("F3")]); }),
        ("note", c => { }, c => { c.Ed.SetNote(c.S, P("B2"), "Megjegyzés\nkét sorban"); c.Ed.SetNote(c.S, P("B3"), "másik"); c.Ed.DeleteNotes(c.S, [R("B3")]); }),
        ("check", c => { }, c =>
        {
            c.Ed.SetCheck(c.S, null, [R("D2:D5")], new CheckDraft(CheckKind.Whole) { Comparison = Comparison.AtLeast, First = "=$F$1", Problem = "Kevés" });
            c.Ed.SetCheck(c.S, c.S.Checks.At(1, 3), [R("D2:D6")], new CheckDraft(CheckKind.List) { First = "B2:B5" });
            c.Ed.SetCheck(c.S, null, [R("H1")], new CheckDraft(CheckKind.List) { Items = ["a", "b"] });
            c.Ed.RemoveCheck(c.S, c.S.Checks.At(0, 7)!);
        }),
        ("rule", c => { }, c =>
        {
            c.Ed.AddRule(c.S, [R("D2:D5")], new RuleDraft(RuleKind.Cell) { Comparison = Comparison.Greater, First = "1000", Look = new StyleChange { Fill = 0xFF0000 } });
            c.Ed.AddRule(c.S, [R("A2:D5")], new RuleDraft(RuleKind.Formula) { First = "=$D2>1000", Look = new StyleChange { Bold = true } });
            c.Ed.AddRule(c.S, [R("D2:D5")], new RuleDraft(RuleKind.Scale) { Colors = [new Rgb(0xFF0000), new Rgb(0x00FF00)] });
            c.Ed.MoveRule(c.S, c.S.Rules.All[0], 1);
            c.Ed.ChangeRule(c.S, c.S.Rules.All[2], [R("D2:D4")], new RuleDraft(RuleKind.Cell) { Comparison = Comparison.Less, First = "500", Look = new StyleChange { Fill = 0x00FF00 } });
            c.Ed.RemoveRule(c.S, c.S.Rules.All[0]);
        }),
        ("lines", c => { }, c => { c.Ed.InsertRows(c.S, 2, 2); c.Ed.DeleteRows(c.S, 5, 1); c.Ed.InsertCols(c.S, 1, 1); c.Ed.DeleteCols(c.S, 3, 1); c.Ed.EditRows(c.S, [1, 3], true); c.Ed.EditRows(c.S, [1, 4], false); }),
        ("cells", c => { }, c => { c.Ed.InsertCells(c.S, R("B2:B3"), true); c.Ed.DeleteCells(c.S, R("C2"), false); }),
        ("group", c => { }, c => { c.Ed.Group(c.S, true, 1, 2); c.Ed.Group(c.S, true, 3, 3); c.Ed.Group(c.S, false, 1, 2); c.Ed.Ungroup(c.S, true, 3, 3); c.Ed.Fold(c.S, c.S.RowOutline.Groups[0], true); c.Ed.ShowLevel(c.S, false, 1); c.Ed.ShowLevel(c.S, true, 2); }),
        ("page", c => { }, c => c.Ed.SetPage(c.S, PageSettings.Of(c.S) with { Landscape = true, FitWidth = true, PrintArea = R("A1:D5"), TitleRows = (0, 0), Footer = "&COldal &P", Wide = 2, TitleCols = (0, 1), Notes = NotesOnPaper.AtEnd, OtherFirst = true, FirstHeader = "&LElső" })),
        ("pageAreas", c => { }, c => c.Ed.SetPage(c.S, PageSettings.Of(c.S).Print([R("A1:B2"), R("D4:D5")]))),
        ("breaks", c => { }, c => { c.Ed.BreakPage(c.S, R("A3"), true, true); c.Ed.BreakPage(c.S, R("C1"), false, true); c.Ed.BreakPage(c.S, R("A5"), true, true); c.Ed.BreakPage(c.S, R("A5"), true, false); }),
        ("clearBreaks", c => c.Ed.BreakPage(c.S, R("A3"), true, true), c => c.Ed.ClearBreaks(c.S)),
        ("sort", c => { }, c => { c.Ed.Sort(c.S, R("A1:D5"), [new SortKey(1, false), new SortKey(3, true)], true); c.Ed.Sort(c.S, R("A1:D5"), [new SortKey(1, false), new SortKey(3, true)], true); }),
        ("filter", c => { }, c =>
        {
            c.Ed.ToggleFilter(c.S, R("A1"));
            c.Ed.SetFilter(c.S, R("A1:D5"), null, 1, new FilterChoice { Values = ["Rezsi"], Blanks = true });
            c.Ed.SetFilter(c.S, R("A1:D5"), null, 3, new FilterChoice { Rules = [new FilterRule("greaterThan", "15000")] });
            c.Ed.Refilter(c.S);
        }),
        ("sortWays", c => { c.Ed.SetStyle(c.S, [R("B3")], new StyleChange { Fill = 0xFFEE00 }); c["F1"] = "z"; c["G1"] = "x"; c["H1"] = "y"; }, c =>
        {
            c.Ed.Sort(c.S, R("A1:D5"), [new SortKey(1, false) { On = SortOn.Fill, Color = new Rgb(0xFFEE00) }, new SortKey(1, true) { Order = ["Rezsi", "Élelmiszer"], MatchCase = true, TextAsNumbers = true }], true);
            c.Ed.Sort(c.S, R("F1:H1"), [new SortKey(0, false)], false, true);
        }),
        ("filterWays", c => c.Ed.SetStyle(c.S, [R("B3")], new StyleChange { Fill = 0xFFEE00, Color = 0x112233 }), c =>
        {
            c.Ed.ToggleFilter(c.S, R("A1"));
            foreach (var (column, choice) in new (int, FilterChoice)[]
            {
                (3, new FilterChoice { Top = new TopChoice(2) }), (3, new FilterChoice { Top = new TopChoice(40, true, true) }), (3, new FilterChoice { Period = FilterChoice.AboveAverage }), (0, new FilterChoice { Period = "Q1" }), (0, new FilterChoice { Period = "thisYear" }),
                (0, new FilterChoice { Values = [], Days = [new DayPart(2026, 2), new DayPart(2025)] }), (1, new FilterChoice { Color = new ColorChoice(new Rgb(0xFFEE00)) }), (1, new FilterChoice { Color = new ColorChoice(null, true) }),
            })
            {
                c.Ed.SetFilter(c.S, c.S.FilterArea!.Value, null, column, choice);
            }
        }),
        ("pasteWays", c => { c["F1"] = "5"; c["F2"] = "6"; c["H1"] = "7"; c["H2"] = "=H1*2"; }, c =>
        {
            c.Ed.Paste(c.Ed.Copy(c.S, R("F1:F3")), c.S, R("H1"), new PasteHow(PasteWhat.Values) { Sum = PasteSum.Multiply, SkipBlanks = true });
            c.Ed.Paste(c.Ed.Copy(c.S, R("F1:F3")), c.S, R("J1"), new PasteHow { Linked = true });
            c.Ed.Paste(c.Ed.Copy(c.S, R("A1:B3")), c.S, R("L1"), new PasteHow(PasteWhat.WithWidths));
            c.Ed.Paste(c.Ed.Copy(c.S, R("A1:B3")), c.S, R("O1"), new PasteHow(PasteWhat.ButBorders) { Turned = true });
        }),
        ("fillWays", c => { c["F1"] = "2026.01.31"; c["G1"] = "2026.01.02"; c["H1"] = "3"; }, c =>
        {
            c.Ed.Fill(c.S, R("F1"), R("F1:F6"), FillHow.Months);
            c.Ed.Fill(c.S, R("G1"), R("G1:G6"), FillHow.Weekdays);
            c.Ed.Fill(c.S, R("H1"), R("H1:H6"), FillHow.Series);
            c.Ed.Fill(c.S, R("F1"), R("F1:K1"), FillHow.Formats);
        }),
        ("showAll", c => { c.Ed.ToggleFilter(c.S, R("A1")); c.Ed.SetFilter(c.S, R("A1:D5"), null, 1, new FilterChoice { Values = ["Rezsi"] }); }, c => { c.Ed.ShowAll(c.S); c.Ed.ToggleFilter(c.S, R("A1")); }),
        ("split", c => c.Fill("F1", "Név/Kis Éva/Nagy Béla Géza"), c => c.Ed.SplitText(c.Ed.ListAt(c.S, R("F1")), R("F2:F3"), new SplitPlan { FirstOnly = true }, false)),
        ("repeats", c => { c["A6"] = "2026.02.11"; c["B6"] = "Élelmiszer"; c["C6"] = "Alma"; c["D6"] = "1350"; }, c =>
        {
            c.Ed.CopyWithoutRepeats(c.Ed.FindRepeats(c.Ed.ListAt(c.S, R("A1")), [1]), "Egyszer");
            c.Ed.RemoveRepeats(c.Ed.FindRepeats(c.Ed.ListAt(c.S, R("A1")), [0, 1, 2, 3]));
        }),
        ("subtotals", c => { }, c =>
        {
            c.Ed.AddSubtotals(c.Ed.ListAt(c.S, R("A1")), new SubtotalPlan(1, TotalKind.Sum, [3]) { Sort = true });
        }),
        ("removeSubtotals", c => c.Ed.AddSubtotals(c.Ed.ListAt(c.S, R("A1")), new SubtotalPlan(1, TotalKind.Sum, [3]) { Sort = true }), c => c.Ed.RemoveSubtotals(c.Ed.ListAt(c.S, R("A1")))),
        ("query", c => MakeTwoTables(c), c =>
        {
            var s = c.Ed.AddQuery(c.Book.Tables[0], new RecordQuery([new("Tétel"), new("Hol", "Bolt")], [new(new("Hol", "Bolt"), QueryTest.Contains, "utca")]), "Kérdés", "Hol?");
            c.Ed.SetInput(s, 0, 5, "kész");
        }),
        ("gather", c => c.Ed.AddSheet(1, "Másik"), c => { var o = c.Book.FindSheet("Másik")!; c.Ed.SetInput(o, 0, 0, "Mi"); c.Ed.SetInput(o, 0, 1, "Összeg"); c.Ed.SetInput(o, 1, 0, "alma"); c.Ed.SetInput(o, 1, 1, "5"); c.Ed.Gather(new GatherPlan([c.S, o], GatherBy.Labels, TotalKind.Sum, true), "Együtt"); }),
        ("summary", c => { }, c => { var s = c.Ed.AddSummary(c.Ed.ListAt(c.S, R("A1")), new SummaryPlan(1, GroupUnit.Value, 3, TotalKind.Sum), "Összesítés"); c.Ed.SetInput(s, 0, 5, "kész"); }),
        ("table", c => { }, c =>
        {
            var t = c.Ed.MakeTable(c.S, R("A1"), true);
            c.Ed.RenameTable(t, "Költség");
            c.Ed.SetTableDress(c.Book.Tables[0], new TableDress("TableStyleMedium9", false, true));
            c.Ed.SetTotalsRow(c.Book.Tables[0], true);
            c.Ed.SetTotal(c.Book.Tables[0], 3, TotalKind.Max);
            c.Ed.InsertTableRows(c.Book.Tables[0], 2, 2);
            c.Ed.DeleteTableRows(c.Book.Tables[0], 2, 2);
            c.Ed.SetTotalsRow(c.Book.Tables[0], false);
            c.Ed.ResizeTable(c.Book.Tables[0], R("A1:E8"));
            c["G1"] = "=SZUM(Költség[Összeg])";
        }),
        ("plainTable", c => c.Ed.MakeTable(c.S, R("A1"), true), c => c.Ed.MakePlain(c.Book.Tables[0], true)),
        ("sheets", c => { }, c =>
        {
            var s = c.Ed.AddSheet(1);
            c.Ed.SetInput(s, 0, 0, "=Munka1!D2");
            c.Ed.RenameSheet(s, "Új lap");
            c.Ed.SetInput(s, 1, 0, "=A1*2");
            var copy = c.Ed.DuplicateSheet(s).Copy;
            c.Ed.SetInput(copy, 2, 0, "másolat");
            c.Ed.MoveSheet(copy, 0);
            c.Ed.SetTabColor(copy, new Rgb(0xFF8800));
            c.Ed.SetSheetHidden(copy, true);
            c.Ed.DeleteSheet(c.Ed.AddSheet(2, "Fölös"));
        }),
        ("chart", c => { }, c =>
        {
            var i = c.Ed.AddChart(c.S, new ChartForm(ChartKind.Column), c.Ed.ChartSourceFor(c.S, [R("C1:D5")]), "Kiadások", Place("F2", "L15"));
            Drawing D() => Drawing.Of(c.S).First(d => d.Index == i);
            string Axis(int n) => Chart.Of(c.S, D())!.Axes[n].Id;
            c.Ed.SetChartForm(c.S, D(), new ChartForm(ChartKind.Bar));
            c.Ed.SetChartSource(c.S, D(), c.Ed.ChartSourceFor(c.S, [R("C1:D4")]));
            c.Ed.SetChartTitle(c.S, D(), "Új cím");
            c.Ed.SetChartAxisTitle(c.S, D(), Axis(1), "Forint");
            c.Ed.SetChartLimits(c.S, D(), Axis(1), 0, 20000);
            c.Ed.SetChartLegend(c.S, D(), Side.Top);
            c.Ed.SetChartLabels(c.S, D(), true);
            c.Ed.SetChartColor(c.S, D(), 0, null, new Rgb(0x336699));
            c.Ed.PlaceDrawing(c.S, D(), Place("G3", "M16"), true);
            c.Ed.DescribeDrawing(c.S, D(), "A kiadások rajza");
        }),
        ("oneSeries", c => c.Fill("F1", "Hó|Be|Ki|Arány/a|100|80|0,2/b|120|90|0,3/c|130|70|0,4"), c =>
        {
            c.Ed.AddChart(c.S, new ChartForm(ChartKind.Column), c.Ed.ChartSourceFor(c.S, [R("F1:I4")]), "Három", Place("F8", "L20"));
            Drawing D() => Drawing.Of(c.S)[0];
            c.Ed.SetChartSeries(c.S, D(), 2, ChartKind.Line, true);
            c.Ed.SetChartTrend(c.S, D(), 0, new ChartTrend(TrendKind.Polynomial) { Order = 3, Forward = 1, ShowsFit = true });
            c.Ed.SetChartTrend(c.S, D(), 1, new ChartTrend(TrendKind.Average) { Period = 2 });
            c.Ed.SetChartTrend(c.S, D(), 1, null);
            c.Ed.SetChartErrors(c.S, D(), 0, false, new ErrorLook(true, false, ErrorKind.Percent, 5));
            c.Ed.SetChartErrors(c.S, D(), 1, false, new ErrorLook(true, true, ErrorKind.Custom, 0, c.S.Name, R("I2:I4"), R("H2:H4")));
            c.Ed.SetChartTable(c.S, D(), true);
            c.Ed.SetChartErrors(c.S, D(), 0, false, null);
            c.Ed.SetChartTable(c.S, D(), false);
            c.Ed.SetChartForm(c.S, D(), new ChartForm(ChartKind.Column, Points: true));
            c.Ed.SetChartForm(c.S, D(), new ChartForm(ChartKind.Bar, Lines: true));
        }),
        ("rareCharts", c => c.Fill("F1", "Nap|Nyitó|Max|Min|Záró/h|5|9|4|8/k|8|10|6|7/sze|7|8|3|4/cs|4|9|3|8"), c =>
        {
            Drawing D(int i) => Drawing.Of(c.S)[i];
            c.Ed.AddChart(c.S, new ChartForm(ChartKind.Stock), c.Ed.ChartSourceFor(c.S, [R("F1:J5")]), "Árak", Place("F8", "L20"));
            c.Ed.SetChartColor(c.S, D(0), 0, -1, new Rgb(0x2E8B57));
            c.Ed.AddChart(c.S, new ChartForm(ChartKind.Box), c.Ed.ChartSourceFor(c.S, [R("F1:J5")]), "Dobozok", Place("M8", "S20"));
            c.Ed.SetChartBox(c.S, D(1), new ChartBox(true, true, false, true, false));
            c.Ed.SetChartSource(c.S, D(1), c.Ed.ChartSourceFor(c.S, [R("G1:H5")]));
            foreach (var kind in (ChartKind[])[ChartKind.Treemap, ChartKind.Sunburst, ChartKind.Funnel, ChartKind.Surface, ChartKind.Contour])
            {
                c.Ed.AddChart(c.S, new ChartForm(kind), c.Ed.ChartSourceFor(c.S, [R("F1:J5")]), null, Place("F22", "L34"));
            }
            c.Ed.SetChartColor(c.S, D(2), 0, 1, new Rgb(0xC00000));
            c.Ed.SetChartColor(c.S, D(6), 0, 2, new Rgb(0xC00000));
        }),
        ("newerCharts", c => { }, c =>
        {
            Drawing D(int i) => Drawing.Of(c.S)[i];
            c.Ed.AddChart(c.S, new ChartForm(ChartKind.Waterfall), c.Ed.ChartSourceFor(c.S, [R("C1:D5")]), "Esés", Place("F2", "L15"));
            c.Ed.SetChartTotals(c.S, D(0), new HashSet<int> { 0, 3 });
            c.Ed.SetChartColor(c.S, D(0), 0, -1, new Rgb(0x336699));
            c.Ed.AddChart(c.S, new ChartForm(ChartKind.Column), c.Ed.ChartSourceFor(c.S, [R("C1:D5")]), null, Place("M2", "T15"));
            c.Ed.SetChartForm(c.S, D(1), new ChartForm(ChartKind.Histogram));
            c.Ed.SetChartBins(c.S, D(1), new ChartBins(500, null, 1000, 20000));
            c.Ed.SetChartBins(c.S, D(1), new ChartBins(Count: 4));
            var other = c.Ed.AddSheet(1, "Ide");
            c.Ed.PasteChart(c.Ed.CopyChart(c.S, D(0)), other, Place("B2", "H15"));
            c.Ed.PasteChart(c.Ed.CopyChart(c.S, D(1), cut: true), other, Place("J2", "P15"));
        }),
        ("shapes", c => c.Ed.AddSheet(1, "Oda"), c =>
        {
            Drawing D(int i) => Drawing.Of(c.S)[i];
            c.Ed.AddShape(c.S, "rightArrow", Place("F2", "I6"), "Erre!", new ShapeDress { Fill = 0xFFC000, TextSize = 14 });
            c.Ed.AddShape(c.S, "straightConnector1", Place("F8", "I10"), look: new ShapeDress { End = "triangle" }, flipX: true);
            c.Ed.DressShape(c.S, D(0), new ShapeDress { Line = -1, Bold = true, Side = TextSide.Right });
            c.Ed.SetShapeText(c.S, D(0), "Arra!\nMost");
            c.Ed.SetShapeKind(c.S, D(0), "leftArrow");
            c.Ed.TurnDrawing(c.S, D(0), 90, false, true, Place("G2", "H8"));
            c.Ed.OrderDrawing(c.S, D(0), LayerMove.Front);
            c.Ed.PasteShape(c.Ed.CopyShape(c.S, D(1)), c.S, Place("K2", "M6"));
            c.Ed.PasteShape(c.Ed.CopyShape(c.S, D(0), cut: true), c.Book.Sheets[1], Place("B2", "D6"));
        }),
        ("tiedLines", c => { }, c =>
        {
            Drawing D(int i) => Drawing.Of(c.S)[i];
            c.Ed.AddShape(c.S, "rect", Place("F2", "H6"));
            c.Ed.AddShape(c.S, "ellipse", Place("K12", "M16"));
            c.Ed.ConnectShapes(c.S, "bentConnector3", LineEnd.On(D(0).Id), LineEnd.On(D(1).Id), new ShapeDress { End = "triangle" });
            c.Ed.ConnectShapes(c.S, "straightConnector1", LineEnd.On(D(0).Id, 2), LineEnd.Loose(700_000, 5_000_000));
            c.Ed.TieLine(c.S, D(3), LineEnd.On(D(0).Id, 1), LineEnd.On(D(1).Id));
            c.Ed.GroupShapes(c.S, [D(0), D(1), D(2)]);
            c.Ed.UngroupShape(c.S, Drawing.Of(c.S).Single(d => d.Name.StartsWith("Csoport", StringComparison.Ordinal)));
            c.Ed.GroupShapes(c.S, [D(0), D(1)]);
        }),
        ("diagrams", c => { }, c =>
        {
            Drawing D(int i) => Drawing.Of(c.S)[i];
            c.Ed.AddIcon(c.S, "house", Place("F2", "H6"), "ház", new ShapeDress { Fill = 0x00AA00 });
            c.Ed.AddDiagram(c.S, new DiagramForm(DiagramKind.Tree, DiagramColors.Many), "Nagymama\n- Péter\n- Kati", Place("K2", "P16"));
            c.Ed.ChangeDiagram(c.S, D(1), new DiagramForm(DiagramKind.Process), null);
            c.Ed.ChangeDiagram(c.S, D(1), null, "Egy\nKettő\nHárom");
        }),
        ("byExample", c => c.Fill("F1", "Név|Vezetéknév/Kovács János|Kovács/Nagy Éva/Tóth Anna Mária"), c => c.Ed.FillByExample(c.S, P("G2"))),
        ("ownList", c => { c.Ed.OwnLists = [["Anya", "Apa", "Zsófi", "Bence"]]; c.Fill("F1", "Zsófi"); }, c => c.Ed.Fill(c.S, R("F1"), R("F1:F6"))),
        ("sparks", c => c.Fill("F1", "a|1|2|3/b|4|5|6/c|7|8|7"), c =>
        {
            c.Ed.AddSparks(c.S, c.S, R("G1:I3"), R("J1:J3"), new SparkLook(SparkKind.Line) { High = true, Color = new Rgb(0x336699) });
            c.Ed.ChangeSparks(c.S, [R("J2")], new SparkLook(SparkKind.Column) { Negative = true, SameScale = true });
            c.Ed.DeleteSparks(c.S, [R("J3")]);
        }),
        ("deleteChart", c => c.Ed.AddChart(c.S, new ChartForm(ChartKind.Pie), c.Ed.ChartSourceFor(c.S, [R("C1:D5")]), null, Place("F2", "L15")), c => c.Ed.DeleteDrawing(c.S, Drawing.Of(c.S)[0])),
        ("pivot", c => { }, c =>
        {
            var plan = new PivotPlan { Rows = [new PivotBy(1)], Values = [new PivotAsk(3)] };
            var t = c.Ed.AddPivot(c.Ed.PivotSourceOf(c.Ed.ListAt(c.S, R("A1"))), plan, "Kimutatás").Table;
            c["D2"] = "5000";
            c.Ed.RefreshPivot(t);
            var s = c.Book.FindSheet("Kimutatás")!;
            c.Ed.ChangePivot(s.Pivots.All[0], plan with { Columns = [new PivotBy(0, PivotUnit.Months)], Hidden = new Dictionary<PivotBy, IReadOnlySet<string>> { [new PivotBy(1)] = new HashSet<string> { "Rezsi" } } });
        }),
        ("foldPivot", c => c.Ed.AddPivot(c.Ed.PivotSourceOf(c.Ed.ListAt(c.S, R("A1"))), new PivotPlan { Rows = [new PivotBy(1), new PivotBy(2)], Values = [new PivotAsk(3)] }, "Kimutatás"), c =>
        {
            var s = c.Book.Sheets[1];
            c.Ed.FoldPivot(s.Pivots.All[0], "Kategória", null, true);
            c.Ed.FoldPivot(s.Pivots.All[0], "Kategória", "Rezsi", false);
        }),
        ("pivotParts", c => c.Ed.AddPivot(c.Ed.PivotSourceOf(c.Ed.ListAt(c.S, R("A1"))), new PivotPlan { Rows = [new PivotBy(2)], Values = [new PivotAsk(3)] }, "Kimutatás"), c =>
        {
            PivotTable Now() => c.Book.Sheets[1].Pivots.All[0];
            var column = c.Ed.PivotColumnsToGroup(Now())[0];
            var shops = c.Ed.PivotPartiesOf(Now(), column).Alone;
            c.Ed.GroupPivot(Now(), column, [.. shops.Take(2)], "Egyik");
            c.Ed.GroupPivot(Now(), column, [shops[0], shops[^1]], "Másik", null, "Egyik");
            c.Ed.RenamePivotGroup(Now(), column, "Másik", "Harmadik");
            c.Ed.SetPivotField(Now(), null, "Áfával", c.Ed.PivotDeskOf(Now(), null).Try("Összeg*1,27").Formula);
            c.Ed.SetPivotField(Now(), "Áfával", "Bruttó", "Összeg*1.05");
            var plan = c.Ed.PlanOf(Now(), c.Ed.SourceOf(Now()))!;
            c.Ed.ChangePivot(Now(), plan with { Rows = [plan.Rows[0], new PivotBy(0, PivotUnit.Months) { Alone = true }], ValuesDown = true });
            c.Ed.SetPivotField(Now(), null, "Még", "1");
            c.Ed.RemovePivotField(Now(), "Még");
            c.Ed.RemovePivotField(Now(), "Bruttó");
            plan = c.Ed.PlanOf(Now(), c.Ed.SourceOf(Now()))!;
            c.Ed.ChangePivot(Now(), plan with { Totals = new Dictionary<PivotBy, IReadOnlyList<PivotFunction>> { [plan.Rows[0]] = [PivotFunction.Average, PivotFunction.Max] }, Values = [plan.Values[0], new(3) { Base = new PivotBase(plan.Rows[0], "Harmadik"), Show = PivotShow.DifferenceFrom }] });
            c.Ed.ChangePivot(Now(), plan);
            c.Ed.UngroupPivot(Now(), column, "Harmadik");
        }),
        ("slicers", c => { c.Ed.MakeTable(c.S, R("A1:D5"), true); c.Ed.AddPivot(c.Ed.PivotSourceOf(c.Ed.ListAt(c.S, R("A1"))), new PivotPlan { Rows = [new PivotBy(2)], Values = [new PivotAsk(3)] }, "Kimutatás"); c.Ed.AddPivot(c.Ed.PivotSourceOf(c.Ed.ListAt(c.S, R("A1"))), new PivotPlan { Rows = [new PivotBy(1)], Values = [new PivotAsk(3)] }, "Másik"); }, c =>
        {
            Matrix.Sheets.Slicers.Slicer Of(string name) => c.Book.Slicers.All.Single(s => s.Name == name);
            c.Ed.AddSlicer(c.Book.Tables[0], "Kategória", Place("F2", "H9"));
            c.Ed.Slice(Of("Kategória"), ["Rezsi"]);
            c.Ed.AddSlicer(c.Book.FindSheet("Kimutatás")!.Pivots.All[0], "Dátum", true, Place("F2", "K6"));
            c.Ed.SliceDays(Of("Dátum"), (46023, 46053));
            c.Ed.ConnectSlicer(Of("Dátum"), [.. c.Book.Sheets.SelectMany(s => s.Pivots.All)]);
            c.Ed.SetSlicerLook(Of("Dátum"), new SlicerLook { Level = Matrix.Sheets.Slicers.TimeLevel.Quarters });
        }),
        ("pivot beside", c => { }, c => c.Ed.AddPivot(c.Ed.PivotSourceOf(c.Ed.ListAt(c.S, R("A1"))), new PivotPlan { Rows = [new PivotBy(3, PivotUnit.Ranges, 1000)], Values = [new PivotAsk(3, PivotFunction.Sum, PivotShow.PercentOfTotal)], Top = new PivotTop(2) }, "Kimutatás", (c.S, new CellPos(0, 9)))),
        ("pivotChart", c => c.Ed.AddPivot(c.Ed.PivotSourceOf(c.Ed.ListAt(c.S, R("A1"))), new PivotPlan { Rows = [new PivotBy(1)], Columns = [new PivotBy(2)], Values = [new PivotAsk(3)] }, "Kimutatás"), c =>
        {
            PivotTable Now() => c.Book.Sheets[1].Pivots.All[0];
            c.Ed.AddPivotChart(Now(), new ChartForm(ChartKind.Bar), "Mire ment el?", Place("H2", "N15"));
            c.Ed.AddPivotChart(Now(), new ChartForm(ChartKind.Line), null, Place("H20", "N32"));
            c.Ed.ChoosePivot(Now(), "Kategória", [Editor.ItemsOf(Now(), "Kategória")[0].Name]);
            c.Ed.SetChartButtons(c.Book.Sheets[1], Drawing.Of(c.Book.Sheets[1])[1], false);
            c.Ed.ChoosePivot(Now(), "Kategória", null);
            var across = Editor.LeversOf(Now())[1].Field;
            c.Ed.ChoosePivot(Now(), across, [.. Editor.ItemsOf(Now(), across).Skip(1).Select(i => i.Name)]);
        }),
        ("deletePivot", c => c.Ed.AddPivot(c.Ed.PivotSourceOf(c.Ed.ListAt(c.S, R("A1"))), new PivotPlan { Rows = [new PivotBy(1)], Values = [new PivotAsk(3)] }, "Kimutatás"), c => c.Ed.DeletePivot(c.Book.Sheets[1].Pivots.All[0])),
        ("plainPivot", c => c.Ed.AddPivot(c.Ed.PivotSourceOf(c.Ed.ListAt(c.S, R("A1"))), new PivotPlan { Rows = [new PivotBy(1)], Values = [new PivotAsk(3)] }, "Kimutatás"), c => c.Ed.MakePivotPlain(c.Book.Sheets[1].Pivots.All[0])),
    ];

    public static TheoryData<string> Names => [.. All.Select(a => a.Name)];

    /// <summary>A shopping list whose shops are in another table.</summary>
    private static void MakeTwoTables(Calc c)
    {
        c.Fill("L1", "Tétel|Bolt/Kenyér|A/Tej|B/Sajt|A").Fill("P1", "Jel|Hol/A|Fő utca/B|Piac");
        c.Ed.MakeTable(c.S, R("L1:M4"), true);
        c.Ed.MakeTable(c.S, R("P1:Q3"), true);
        c.Ed.SetLink(c.Book.Tables[0], 1, c.Book.Tables[1], 0);
    }

    private static Calc Fresh(string name)
    {
        var c = new Calc("hu-HU").Fill("A1", Costs);
        All.First(a => a.Name == name).Before(c);
        return c;
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void DoneAgainItGivesTheSameWorkbook(string name)
    {
        var act = All.First(a => a.Name == name).Act;
        var first = Fresh(name);
        var before = Calc.State(first.Book);
        var recording = Record(first, () => act(first));
        Assert.DoesNotContain(recording.Steps, s => s is SkippedStep);
        var after = Calc.State(first.Book);
        if (name != "fitWidth")
        {
            Assert.NotEqual(before, after);
        }

        // Without a recorder the same is done.
        var plain = Fresh(name);
        act(plain);
        Assert.Equal(after, Calc.State(plain.Book));

        var second = Fresh(name);
        var history = second.Book.History;
        Assert.Equal(before, Calc.State(second.Book));
        var steps = 0;
        history.Changed += _ => steps++;
        var player = new Player(second.Ed, recording, second.Book.FindSheet(recording.Home)!, new CellPos(0, 0));
        Assert.Equal(recording.Steps.Count, player.Count);
        while (player.Next())
        {
        }
        Assert.Equal(name != "fitWidth", player.Finish());
        Assert.Equal(after, Calc.State(second.Book));
        if (name != "fitWidth")
        {
            // One step takes everything back, and does it again.
            history.Undo();
            Assert.Equal(before, Calc.State(second.Book));
            history.Redo();
            Assert.Equal(after, Calc.State(second.Book));
            PreservationTests.AssertValid(XlsxWriter.Write(second.Book));
        }

        // Stopped after any of the steps, nothing is left of it.
        var third = Fresh(name);
        var stopped = new Player(third.Ed, recording, third.Book.FindSheet(recording.Home)!, new CellPos(0, 0));
        for (var i = 0; i < Math.Max(1, recording.Steps.Count - 1); i++)
        {
            stopped.Next();
        }
        stopped.Cancel();
        Assert.Equal(before, Calc.State(third.Book));
        Assert.Equal(Fresh(name).Book.History.UndoName, third.Book.History.UndoName);
    }

    [Fact]
    public void EveryCommandIsTried()
    {
        var known = typeof(MacroStep).GetCustomAttributes<JsonDerivedTypeAttribute>().ToList();
        var written = typeof(MacroStep).Assembly.GetTypes().Where(t => t.IsSubclassOf(typeof(MacroStep)) && !t.IsAbstract).ToList();
        Assert.Empty(written.Except(known.Select(k => k.DerivedType)));
        Assert.Equal(known.Count, known.Select(k => k.TypeDiscriminator).Distinct().Count());
        var tried = new HashSet<Type> { typeof(SkippedStep) };
        foreach (var (name, _, act) in All)
        {
            var c = Fresh(name);
            tried.UnionWith(Record(c, () => act(c)).Steps.Select(s => s.GetType()));
        }
        Assert.Empty(written.Except(tried).Select(t => t.Name));
    }

    // ---- In another place ----

    [Fact]
    public void ItIsPlayedOnTheSheetInFront()
    {
        var c = new Calc("hu-HU").Fill("A1", "Tétel|Ár/Alma|100/Körte|200");
        var other = c.Ed.AddSheet(1, "Február");
        c.Ed.SetInput(other, 0, 0, "Tétel");
        c.Ed.SetInput(other, 1, 1, "7");
        c.Ed.SetInput(other, 2, 1, "8");
        var r = Record(c, () =>
        {
            c["C1"] = "Bruttó";
            c["C2"] = "=Munka1!B2*2+$B$3";
            c.Ed.SetStyle(c.S, [R("C1")], new StyleChange { Bold = true });
        });
        Assert.Equal("Munka1", r.Home);
        Assert.Equal(P("C1"), r.Start);
        Play(c, r, other);
        Assert.Equal("Bruttó|22", Row(other, "C1:C2"));
        Assert.Equal("=Február!B2*2+$B$3", c.Formula("C2", other));

        // Bound to its place it goes there, whatever is in front.
        c["B2"] = "1000";
        c["C2"] = "";
        Play(c, r with { Where = PlayWhere.SamePlace }, other);
        Assert.Equal("2200", c["C2"]);
        // The sheet has another name now; it is found by its number.
        c.Ed.RenameSheet(c.S, "Január");
        c["C2"] = "";
        Play(c, r with { Where = PlayWhere.SamePlace }, other);
        Assert.Equal("2200", c["C2"]);
        c.Ed.DeleteSheet(c.S);
        var gone = Assert.Throws<PlayStoppedException>(() => Play(c, r with { Where = PlayWhere.SamePlace }));
        Assert.Equal((0, "refused.macroSheet"), (gone.Index, Assert.IsType<EditRefusedException>(gone.InnerException).Key));
    }

    [Fact]
    public void ItBeginsAtTheSelectedCell()
    {
        var c = new Calc("hu-HU");
        c["A1"] = "5";
        var r = Record(c, () =>
        {
            c["B2"] = "10";
            c["B3"] = "=B2*$A$1";
            c["C3"] = "=SZUM(B2:B3)";
            c.Ed.SetStyle(c.S, [R("B2:C3")], new StyleChange { Bold = true });
            c.Ed.SetWidth(c.S, 1, 1, 30);
        }, PlayWhere.FromCell, "B2");
        Play(c, r, at: "E10");
        Assert.Equal("10||50|60", Row(c.S, "E10:F11"));
        Assert.Equal("=E10*$A$1", c.Formula("E11"));
        Assert.True(c.Book.Styles[c.S.StyleAt(10, 5)].Bold);
        Assert.Equal(30, Assert.Single(c.S.Columns, x => x.First == 4).Width);
        // Too near to the edge nothing is done at all.
        var before = Calc.State(c.Book);
        var e = Assert.Throws<PlayStoppedException>(() => Play(c, r, at: "XFD1"));
        Assert.Equal((2, "refused.macroEdge"), (e.Index, ((EditRefusedException)e.InnerException!).Key));
        Assert.Equal(before, Calc.State(c.Book));
    }

    // ---- Lists that have grown ----

    private static Calc Costly(string rows)
    {
        var c = new Calc("hu-HU").Fill("A1", "Tétel|Kategória|Ár");
        return c.Fill("A2", rows);
    }

    private const string Few = "Alma|Étel|300/Villany|Rezsi|900/Tej|Étel|200", Many = "Alma|Étel|300/Villany|Rezsi|900/Tej|Étel|200/Gáz|Rezsi|700/Sál|Ruha|500", One = "Alma|Étel|300";

    [Fact]
    public void ItGoesAsFarAsTheListGoesNow()
    {
        var c = Costly(Few);
        void Act()
        {
            c.Ed.SetStyle(c.S, [R("A1:C1")], new StyleChange { Bold = true });
            c.Ed.SetStyle(c.S, [R("C2:C4")], new StyleChange { Format = "#,##0 \"Ft\"" });
            c.Ed.Sort(c.S, R("A1:C4"), [new SortKey(2, true)], true);
            c["D1"] = "Arány";
            c.Ed.SetInputs(c.S, [R("D2:D4")], P("D2"), "=C2/SZUM(C$2:C$4)");
            c["C5"] = "=SZUM(C2:C4)";
            c.Ed.SetStyle(c.S, [R("A5:D5")], new StyleChange { Italic = true });
        }
        var r = Record(c, Act);
        Assert.All(r.Steps.Where((_, i) => i != 3), s => Assert.True(s.Follows));

        // On a longer one.
        c = Costly(Many);
        Play(c, r);
        Assert.Equal("Villany|Gáz|Sál|Alma|Tej", Row(c.S, "A2:A6"));
        Assert.Equal("=SZUM(C2:C6)", c.Formula("C7"));
        Assert.Equal("2600", c["C7"]);
        Assert.Equal("=C6/SZUM(C$2:C$6)", c.Formula("D6"));
        Assert.Equal("700 Ft", c.Shown("C3").Replace((char)160, ' '));
        Assert.True(c.Book.Styles[c.S.StyleAt(6, 0)].Italic);
        Assert.False(c.Book.Styles[c.S.StyleAt(4, 0)].Italic);

        // On a shorter one.
        c = Costly(One);
        Play(c, r);
        Assert.Equal("=SZUM(C2:C2)", c.Formula("C3"));
        Assert.Equal("1", c["D2"]);
        Assert.Equal("", c["D3"]);

        // Exactly the same cells, when the user wants that.
        c = Costly(Many);
        Play(c, r with { Steps = [.. r.Steps.Select(s => s with { Exact = true })] });
        Assert.Equal("Gáz", c["A5"]);
        Assert.Equal("=SZUM(C2:C4)", c.Formula("C5"));
    }

    [Fact]
    public void AColumnIsFoundByItsName()
    {
        var c = Costly(Few);
        var r = Record(c, () => c.Ed.Sort(c.S, R("A1:C4"), [new SortKey(2, false)], true));
        var other = new Calc("hu-HU").Fill("A1", "Ár|Megjegyzés|Tétel/30|x|a/10|y|b/20|z|c/5|w|d");
        Play(other, r);
        Assert.Equal("d|b|c|a", Row(other.S, "C2:C5"));
        other["A1"] = "Összeg";
        var before = Calc.State(other.Book);
        var e = Assert.Throws<PlayStoppedException>(() => Play(other, r));
        Assert.Equal("refused.macroColumn", ((EditRefusedException)e.InnerException!).Key);
        Assert.Equal("Ár", ((EditRefusedException)e.InnerException!).Args[0]);
        Assert.Equal(before, Calc.State(other.Book));
    }

    [Fact]
    public void WhatIsJustBeingWrittenIsNoListToFollow()
    {
        var c = new Calc("hu-HU");
        var r = Record(c, () =>
        {
            c["A1"] = "Név";
            c["A2"] = "Alma";
            c["A3"] = "Körte";
            c["B1"] = "Ár";
            c["B2"] = "10";
            c["B3"] = "20";
            c["B4"] = "=SZUM(B2:B3)";
        });
        Assert.DoesNotContain(r.Steps, s => s.Follows);
        // Played twice in the same place it gives the same.
        Play(c, r);
        Assert.Equal("30", c["B4"]);
        Assert.Equal("=SZUM(B2:B3)", c.Formula("B4"));
        Assert.Equal("", c["B5"]);
    }

    [Fact]
    public void AMonthlyListIsSummedUpAndDrawnToItsEnd()
    {
        var c = Costly(Few);
        var r = Record(c, () =>
        {
            c.Ed.AddChart(c.S, new ChartForm(ChartKind.Column), c.Ed.ChartSourceFor(c.S, [R("A1:A4"), R("C1:C4")]), "Árak", Place("F2", "L15"));
            c.Ed.AddPivot(c.Ed.PivotSourceOf(c.Ed.ListAt(c.S, R("A1"))), new PivotPlan { Rows = [new PivotBy(1)], Values = [new PivotAsk(2)] }, "Kimutatás");
        });
        var other = Costly(Many);
        Play(other, r);
        var chart = Chart.Of(other.S, Assert.Single(Drawing.Of(other.S)))!;
        Assert.Contains("$C$2:$C$6", other.S.Book.Package!.Xml(Drawing.Of(other.S)[0].ChartPart!)!.ToString());
        Assert.DoesNotContain("$B$", other.S.Book.Package!.Xml(Drawing.Of(other.S)[0].ChartPart!)!.ToString());
        Assert.NotNull(chart);
        Assert.Contains("Ruha|500", PivotTests.Picture(other.Book.FindSheet("Kimutatás")!));
        // A second time the names are taken; the new sheet and the new chart get others.
        Play(other, r);
        Assert.NotNull(other.Book.FindSheet("Kimutatás (2)") ?? other.Book.FindSheet("Kimutatás2") ?? other.Book.Sheets.ElementAtOrDefault(2));
        Assert.Equal(2, Drawing.Of(other.S).Select(d => d.Name).Distinct().Count());
    }

    // ---- While it is being recorded ----

    [Fact]
    public void WhatIsUndoneIsNotInTheRecording()
    {
        var c = new Calc("hu-HU");
        using var recorder = new Recorder(c.Ed, c.S, default);
        var told = 0;
        recorder.Changed += () => told++;
        c["A1"] = "1";
        c["A2"] = "2";
        c["A3"] = "3";
        Assert.Equal((3, 3), (recorder.Count, told));
        c.Book.History.Undo();
        c.Book.History.Undo();
        Assert.Equal(1, recorder.Count);
        c.Book.History.Redo();
        Assert.Equal(2, recorder.Count);
        c["B1"] = "4";
        Assert.Equal(["1", "2", "4"], recorder.Steps.Cast<TypeStep>().Select(s => s.Text));
        // What was refused, or failed half way, is not in it either.
        Assert.Throws<FormulaException>(() => c["B2"] = "=1+");
        Assert.Throws<NotSupportedException>(() => c.Book.History.Run("x", () =>
        {
            c["C1"] = "5";
            throw new NotSupportedException();
        }));
        Assert.Equal(3, recorder.Count);
        // Several edits in one step of the history are several steps here, and are undone together.
        c.Book.History.Run("x", () =>
        {
            c["C1"] = "5";
            c["C2"] = "6";
        });
        Assert.Equal(5, recorder.Count);
        c.Book.History.Undo();
        Assert.Equal(3, recorder.Count);
        // The columns that grow by themselves are not recorded.
        c["D1"] = "1";
        c.Book.History.Extend(() => c.Ed.SetWidth(c.S, 3, 3, 20, custom: false));
        Assert.Equal(4, recorder.Count);
        // The same text again changes nothing here, but it may elsewhere.
        c["D1"] = "1";
        Assert.Equal(5, recorder.Count);
    }

    [Fact]
    public void WhatCannotBeRecordedIsSaid()
    {
        var c = new Calc("hu-HU").Fill("A1", "1|2");
        using var recorder = new Recorder(c.Ed, c.S, default);
        var missed = new List<string>();
        recorder.Missed += missed.Add;
        c.Ed.PasteText(c.S, P("C1"), "valami máshonnan");
        c.Ed.AddPicture(c.S, FullSample.Picture, Place("F1", "H4"));
        // Copied, then changed: what is on the clipboard is nowhere any more.
        var clip = c.Ed.Copy(c.S, R("A1:B1"));
        c["A1"] = "9";
        c.Ed.Paste(clip, c.S, R("A5"));
        // From another workbook.
        var other = new Calc("hu-HU").Fill("A1", "x");
        c.Ed.Paste(other.Ed.Copy(other.S, R("A1")).For(c.Book), c.S, R("A6"));
        Assert.Equal(["undo.paste", "undo.addPicture", "record.paste", "record.paste"], missed);
        var made = recorder.ToRecording("x")!;
        Assert.Equal(4, made.Steps.Count(s => s is SkippedStep));
        recorder.Dispose();
        var fresh = new Calc("hu-HU").Fill("A1", "1|2");
        Play(fresh, made);
        Assert.Equal("9|2", Row(fresh.S, "A1:B1"));
        Assert.Equal("", fresh["C1"]);
        // Nothing is noted once the recording is over.
        c["A1"] = "3";
        Assert.Equal(5, recorder.Count);
    }

    [Fact]
    public void NothingRecordedIsNoRecording()
    {
        var c = new Calc("hu-HU");
        using var recorder = new Recorder(c.Ed, c.S, default);
        Assert.Null(recorder.ToRecording("x"));
        Assert.Throws<InvalidOperationException>(() => new Player(c.Ed, new Recording { Home = "Munka1" }, c.S, default));
    }

    // ---- When something goes wrong ----

    [Fact]
    public void AFailedStepTakesEverythingBack()
    {
        var c = new Calc("hu-HU");
        var r = Record(c, () =>
        {
            c["A1"] = "1";
            c.Ed.Merge(c.S, R("C1:D1"), false);
            c["A2"] = "2";
        });
        c = new Calc("hu-HU").Fill("A1", "régi");
        c.Ed.MakeTable(c.S, R("C1:D3"), true);
        c.Book.History.Undo();
        c.Book.History.Redo();
        c.Book.History.Undo();
        c.Book.History.Redo();
        c.Book.History.MarkSaved();
        var (before, name) = (Calc.State(c.Book), c.Book.History.UndoName);
        var player = new Player(c.Ed, r, c.S, default);
        Assert.True(player.Next());
        Assert.Equal("1", c["A1"]);
        Assert.False(c.Book.History.CanUndo);
        var e = Assert.Throws<PlayStoppedException>(() => player.Next());
        Assert.Equal(1, e.Index);
        Assert.Equal(before, Calc.State(c.Book));
        Assert.Equal(name, c.Book.History.UndoName);
        Assert.False(c.Book.History.IsDirty);
        Assert.False(player.Next());
        Assert.False(player.Finish());
        // The workbook works as before.
        c["A1"] = "új";
        Assert.Equal("új", c["A1"]);
    }

    [Fact]
    public void OverwrittenCellsAreCounted()
    {
        var c = new Calc("hu-HU");
        var r = Record(c, () =>
        {
            c["A1"] = "1";
            c["A2"] = "2";
            c["A3"] = "=A1+A2";
            c["A1"] = "5";
        });
        c = new Calc("hu-HU").Fill("A1", "régi//10");
        Assert.Equal(2, Play(c, r).Overwritten);
        c = new Calc("hu-HU");
        Assert.Equal(0, Play(c, r).Overwritten);
    }

    [Fact]
    public void ItMeansTheSameInAnotherLanguage()
    {
        var c = new Calc("hu-HU");
        var r = Record(c, () =>
        {
            c["A1"] = "1,5";
            c["A2"] = "=HA(A1>1;SZUM(A1;1,5);0)";
            c["A3"] = "2026.03.04";
        });
        var english = new Calc("en-US");
        Play(english, r);
        Assert.Equal("3", english["A2"]);
        Assert.Equal("=IF(A1>1,SUM(A1,1.5),0)", english.Formula("A2"));
        Assert.Equal(c["A3"], english["A3"]);
        Assert.Equal("en-US", english.Book.Culture.Name);
    }

    [Fact]
    public void ThingsMadeOnTheWayAreFoundUnderTheirNewNames()
    {
        var c = Costly(Few);
        var r = Record(c, () =>
        {
            c.Ed.MakeTable(c.S, R("A1"), true);
            c["E1"] = "=SZUM(Táblázat1[Ár])";
            var s = c.Ed.AddSheet(1);
            c.Ed.SetInput(s, 0, 0, "=Munka1!E1+1");
            c["E2"] = "=" + s.Name + "!A1+1";
        });
        // Another sheet of a workbook where both names are taken already.
        c = Costly(Few);
        c.Ed.MakeTable(c.S, R("A1"), true);
        var other = c.Ed.AddSheet(1);
        Assert.Equal("Munka2", other.Name);
        foreach (var (row, col, cell) in Costly(Many).S.Cells.In(Area.Whole))
        {
            c.Ed.SetInput(other, row, col, cell.Value.ToString());
        }
        Play(c, r, other);
        Assert.Equal("2600|2602", Row(other, "E1:E2"));
        Assert.Equal(["Munka1", "Munka2", "Munka3"], c.Book.Sheets.Select(s => s.Name).Order());
        Assert.Equal("=Munka2!E1+1", c.Formula("A1", c.Book.FindSheet("Munka3")));
        Assert.Equal("=SZUM(Táblázat2[Ár])", c.Formula("E1", other));
        Assert.Equal("", c["E1"]);
    }

    // ---- What a file may bring along ----

    [Theory]
    [InlineData("\"do\":\"type\"", "\"do\":\"run\"")]
    [InlineData("\"text\":\"1\"", "\"text\":null")]
    [InlineData("\"text\":\"1\"", "\"text\":1")]
    [InlineData("\"text\":\"1\"", "\"text\":\"1\",\"shell\":\"x\"")]
    [InlineData("\"text\":\"1\",", "")]
    [InlineData("\"at\":[\"A1\"]", "\"at\":[]")]
    [InlineData("\"at\":[\"A1\"]", "\"at\":[\"A0\"]")]
    [InlineData("\"at\":[\"A1\"]", "\"at\":[\"XFE1\"]")]
    [InlineData("\"at\":[\"A1\"]", "\"at\":null")]
    [InlineData("\"on\":\"Munka1\"", "\"on\":\"\"")]
    [InlineData("\"language\":\"hu\"", "\"language\":\"de\"")]
    [InlineData("\"where\":\"OpenSheet\"", "\"where\":\"7\"")]
    [InlineData("\"where\":\"OpenSheet\"", "\"where\":7")]
    [InlineData("\"where\":\"OpenSheet\"", "\"where\":\"OpenSheet, FromCell\"")]
    [InlineData("\"steps\":[", "\"steps\":[null,")]
    [InlineData("{", "")]
    public void WhatIsNotUnderstoodIsNotPlayed(string good, string bad)
    {
        var c = new Calc("hu-HU");
        var text = Record(c, () => c["A1"] = "1").ToText();
        Assert.Contains(good, text);
        Assert.NotNull(Recording.FromText(text, "a", "x"));
        var i = text.IndexOf(good, StringComparison.Ordinal);
        Assert.Null(Recording.FromText(text[..i] + bad + text[(i + good.Length)..], "a", "x"));
    }

    [Fact]
    public void AnyChangeOfWhatItDoesGivesAnotherDigest()
    {
        var c = new Calc("hu-HU");
        var r = Record(c, () => { c["A1"] = "1"; c["A2"] = "2"; });
        Assert.Equal(r.Digest, (r with { Name = "Más név", Id = "b" }).Digest);
        Assert.NotEqual(r.Digest, (r with { Steps = [r.Steps[1], r.Steps[0]] }).Digest);
        Assert.NotEqual(r.Digest, (r with { Where = PlayWhere.SamePlace }).Digest);
        Assert.NotEqual(r.Digest, (r with { Steps = [r.Steps[0], r.Steps[1] with { Exact = true }] }).Digest);
    }

    // ---- In the file ----

    private static Workbook Again(Workbook book)
    {
        var file = XlsxWriter.Write(book);
        PreservationTests.AssertValid(file);
        XlsxWriter.Verify(book, file);
        return XlsxReader.Read(file, book.Culture);
    }

    [Fact]
    public void RecordingsAreKeptInTheFile()
    {
        var c = new Calc("hu-HU");
        var r = Record(c, () => { c["A1"] = "Jegy < & > \" ' \u0001 " + char.ConvertFromUtf32(0x1F600) + " ]]> űő"; c["A2"] = "=1+1"; }) with { Name = "  Havi \n zárás " };
        var other = Record(c, () => c["B1"] = "2") with { Name = "Másik" };
        c.Ed.KeepRecording(r, c.S);
        c.Ed.KeepRecording(other, c.S);
        var book = Again(c.Book);
        Assert.Equal(["Havi zárás", "Másik"], book.Recordings.Select(x => x.Name));
        Assert.Equal(r.Digest, book.Recordings[0].Recording!.Digest);
        Assert.Equal(r.Id, book.Recordings[0].Id);

        // Changed in its place, undone, done again.
        var ed = new Editor(book);
        ed.KeepRecording(book.Recordings[0].Recording! with { Name = "Zárás", Steps = [r.Steps[1]] }, book.Sheets[0]);
        Assert.Equal(["Zárás", "Másik"], book.Recordings.Select(x => x.Name));
        Assert.Single(book.Recordings[0].Recording!.Steps);
        book.History.Undo();
        Assert.Equal(r.Digest, book.Recordings[0].Recording!.Digest);
        book.History.Redo();
        Assert.Equal("taken", Assert.Throws<EditRefusedException>(() => ed.KeepRecording(other with { Id = "uj", Name = "zárás" }, book.Sheets[0])).Key == "refused.recordingTaken" ? "taken" : "");
        Assert.Throws<EditRefusedException>(() => ed.KeepRecording(other with { Id = "uj", Name = " " }, book.Sheets[0]));
        Assert.Throws<EditRefusedException>(() => ed.KeepRecording(other with { Id = "uj", Name = "Üres", Steps = [] }, book.Sheets[0]));

        // With the last one the part goes, too.
        ed.DeleteRecording(r.Id, book.Sheets[0]);
        ed.DeleteRecording(other.Id, book.Sheets[0]);
        Assert.Empty(book.Recordings);
        book = Again(book);
        Assert.DoesNotContain(book.Package!.PartNames, p => p.StartsWith("customXml", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void TheDataOfOtherProgramsIsLeftAlone()
    {
        var book = XlsxReader.Read(FullSample.Build(), System.Globalization.CultureInfo.GetCultureInfo("hu-HU"));
        var ed = new Editor(book);
        Assert.Empty(book.Recordings);
        var c = new Calc("hu-HU");
        var r = Record(c, () => c["A1"] = "1") with { Name = "Első" };
        ed.KeepRecording(r, book.Sheets[0]);
        var again = Again(book);
        Assert.Equal("Első", Assert.Single(again.Recordings).Name);
        Assert.Equal("megmarad", again.Package!.Xml("customXml/item1.xml")!.Value);
        new Editor(again).DeleteRecording(r.Id, again.Sheets[0]);
        again = Again(again);
        Assert.Empty(again.Recordings);
        Assert.Equal("megmarad", again.Package!.Xml("customXml/item1.xml")!.Value);
        Assert.NotNull(again.Package.Xml("customXml/itemProps1.xml"));
    }

    [Fact]
    public void ARecordingThatIsNotUnderstoodStaysInTheFile()
    {
        var c = new Calc("hu-HU");
        var r = Record(c, () => c["A1"] = "1") with { Name = "Jó" };
        c.Ed.KeepRecording(r, c.S);
        var package = OoxmlPackage.Read(XlsxWriter.Write(c.Book));
        var root = package.Xml("customXml/item1.xml")!;
        var n = root.Name.Namespace;
        root.Add(new XElement(n + "recording", new XAttribute("id", "kesobbi"), new XAttribute("name", "Egy újabb programé"), "{\"home\":\"Munka1\",\"steps\":[{\"do\":\"dance\"}]}"),
            new XElement(n + "recording", new XAttribute("id", "../x"), new XAttribute("name", "Rossz szám"), "x"), new XElement(n + "recording", new XAttribute("name", "Szám nélkül")), new XElement("valami"));
        package.Set("customXml/item1.xml", root);
        var book = XlsxReader.Read(package.ToBytes(), c.Book.Culture);
        Assert.Equal(["Jó", "Egy újabb programé"], book.Recordings.Select(x => x.Name));
        Assert.Null(book.Recordings[1].Recording);
        new Editor(book).KeepRecording(r with { Name = "Jobb" }, book.Sheets[0]);
        book = Again(book);
        Assert.Contains("dance", book.Package!.Xml("customXml/item1.xml")!.Value);
        Assert.Equal(["Jobb", "Egy újabb programé"], book.Recordings.Select(x => x.Name));

        // Damaged altogether the workbook opens all the same.
        package.Set("customXml/item1.xml", System.Text.Encoding.UTF8.GetBytes("<recordings xmlns=\"" + n + "\"><recording"));
        book = XlsxReader.Read(package.ToBytes(), c.Book.Culture);
        Assert.Empty(book.Recordings);
        Assert.Equal("1", Calc.Text(book.Sheets[0].ValueAt(0, 0)));
    }

    /// <summary>A workbook with a recording of every kind of step, and one with a button; for the window test.</summary>
    internal static byte[] Sample()
    {
        var c = new Calc("hu-HU").Fill("A1", Costs);
        foreach (var (name, _, act) in All)
        {
            var from = Fresh(name);
            c.Ed.KeepRecording(Record(from, () => act(from)) with { Name = name }, c.S);
        }
        var done = new Calc("hu-HU");
        var r = Record(done, () => { done["F1"] = "Összesen"; done["F2"] = "=SZUM(D2:D5)"; }) with { Name = "Összegzés" };
        c.Ed.KeepRecording(r, c.S);
        c.Ed.AddButton(c.S, c.Book.Recordings[^1], Place("H2", "J4"));
        return XlsxWriter.Write(c.Book);
    }

    [Fact]
    public void ItSaysWhereSomethingHasHappened()
    {
        var c = new Calc("hu-HU").Fill("A1", Costs);
        var r = Record(c, () => { c["F2"] = "1"; c.Ed.SetStyle(c.S, [R("A1")], new StyleChange { Bold = true }); });
        var other = c.Ed.AddSheet(1, "Más");
        var player = Play(c, r, other);
        Assert.Equal(other, player.LastSheet);
        Assert.Equal([(other, R("F2"))], player.Touched);

        // What has been made is what the user wants to see, and a step that does nothing changes nothing about it.
        var sheets = Record(c, () => c.Ed.SetInput(c.Ed.AddSheet(2, "Új"), 0, 0, "x"));
        c.Book.History.Undo();
        c.Book.History.Undo();
        player = Play(c, sheets with { Steps = [sheets.Steps[0], new SkippedStep("record.paste") { On = "Munka1" }] });
        Assert.Equal("Új", player.LastSheet!.Name);
        Assert.Empty(player.Touched);
    }

    [Fact]
    public void AProtectedSheetIsProtectedFromRecordingsToo()
    {
        var c = new Calc("hu-HU").Fill("A1", Costs);
        var r = Record(c, () => { c["H1"] = "szabad"; c["A1"] = "zárolt"; });
        c.Book.History.Undo();
        c.Book.History.Undo();
        c.Ed.SetStyle(c.S, [R("H1")], new StyleChange { Locked = false });
        c.Book.History.Run("x", () => c.Book.SetXml(c.S, "sheetProtection", new XElement(Sheet.Ns + "sheetProtection", new XAttribute("sheet", 1), new XAttribute("objects", 1))));
        var before = Calc.State(c.Book);
        Assert.Equal(1, Assert.Throws<PlayStoppedException>(() => Play(c, r)).Index);
        Assert.Equal(before, Calc.State(c.Book));
        Play(c, r with { Steps = [r.Steps[0]] });
        Assert.Equal("szabad", c["H1"]);
        // The recording itself belongs to the workbook, a button to the sheet.
        c.Ed.KeepRecording(r, c.S);
        Assert.Throws<EditRefusedException>(() => c.Ed.AddButton(c.S, c.Book.Recordings[0], Place("D2", "F4")));
    }

    [Fact]
    public void ItDoesNotFillTheMemory()
    {
        var c = new Calc("hu-HU").Fill("A1", Costs);
        var r = Record(c, () => { c.Ed.SetStyle(c.S, [R("A1:D5")], new StyleChange { Bold = true }); c.Ed.SetStyle(c.S, [R("A1:D5")], new StyleChange { Bold = false }); });
        var before = Calc.State(c.Book);
        var player = new Player(c.Ed, r, c.S, P("A1")) { Limit = 30 };
        var e = Assert.Throws<PlayStoppedException>(() => player.PlayAll());
        Assert.Equal((1, "refused.macroLarge"), (e.Index, ((EditRefusedException)e.InnerException!).Key));
        Assert.Equal(before, Calc.State(c.Book));
        Assert.True(new Player(c.Ed, r, c.S, P("A1")) { Limit = 60 }.PlayAll());
    }

    [Fact]
    public void AButtonIsAShapeToOthers()
    {
        var c = new Calc("hu-HU");
        var r = Record(c, () => c["A1"] = "1") with { Name = "Havi zárás" };
        c.Ed.KeepRecording(r, c.S);
        c.Ed.AddButton(c.S, c.Book.Recordings[0], Place("D2", "F4"));
        c.Ed.AddButton(c.S, c.Book.Recordings[0], Place("D6", "F8"));
        c.Ed.AddPicture(c.S, FullSample.Picture, Place("H1", "J4"), "kép");
        var book = Again(c.Book);
        Assert.DoesNotContain("shapes", book.Notices);
        var all = Drawing.Of(book.Sheets[0]);
        Assert.Equal([new SheetButton(r.Id, "Havi zárás"), new SheetButton(r.Id, "Havi zárás"), null], all.Select(d => d.Button));
        Assert.Equal([false, false, true], all.Select(d => d.Prints));
        Assert.Equal(3, all.Select(d => d.Name).Distinct().Count());
        Assert.All(all, d => Assert.True(d.CanChange));

        // It takes over the new name, unless it has words of its own.
        var ed = new Editor(book);
        var root = book.Package!.Xml("xl/drawings/drawing1.xml")!;
        ed.KeepRecording(book.Recordings[0].Recording! with { Name = "Zárás" }, book.Sheets[0]);
        Assert.Equal(["Zárás", "Zárás"], Drawing.Of(book.Sheets[0]).Take(2).Select(d => d.Button!.Text));
        book.History.Undo();
        Assert.Equal(["Havi zárás", "Havi zárás"], Drawing.Of(book.Sheets[0]).Take(2).Select(d => d.Button!.Text));

        // On the copy of the sheet the buttons work as well.
        var copy = ed.DuplicateSheet(book.Sheets[0]).Copy;
        Assert.Equal(2, Drawing.Of(copy).Count(d => d.Button?.Id == r.Id));
        book = Again(book);
        // The buttons go with the recording, and come back with it.
        ed = new Editor(book);
        var before = Calc.State(book);
        ed.DeleteRecording(r.Id, book.Sheets[0]);
        Assert.Equal([1, 1], book.Sheets.Select(s => Drawing.Of(s).Count));
        Assert.Empty(book.Recordings);
        Again(book);
        book.History.Undo();
        Assert.Equal(before, Calc.State(book));
        Assert.Single(book.Recordings);
        Assert.Equal(3, Drawing.Of(copy).Count);
    }
}
