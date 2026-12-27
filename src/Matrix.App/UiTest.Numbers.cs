// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Matrix.Common.Settings;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI;
using Matrix.Sheets.UI.Panels;

namespace Matrix.App;

/// <summary>The number that gives the wanted result, where a number comes from, a formula step by step, and the names.</summary>
internal sealed partial class UiTest
{
    private async Task Numbers()
    {
        var only = Environment.GetEnvironmentVariable("MATRIX_UI_ONLY");
        var all = new Func<Task>[] { FindingTheNumber, StoppingTheSearch, WhereItComesFrom, StepByStep, AllNames, HiddenOnes, NumberLooks };
        for (var i = 0; i < all.Length; i++)
        {
            if (string.IsNullOrEmpty(only) || only.Contains((char)('1' + i)))
            {
                await all[i]();
            }
        }
    }

    /// <summary>A loan: what it costs every month, and in all.</summary>
    private void Loan()
    {
        Fill("A1", ["Hitel", "10000000 Ft"], ["Kamat évente", "7,2%"], ["Évek", "20"], ["Havi részlet", "=-RÉSZLET(B2/12;B3*12;B1)"], ["Összesen", "=B4*B3*12"], ["Kamat összesen", "=B5-B1"]);
        Book.Editor.SetWidth(Sheet, 0, 0, 18);
        Book.Editor.SetWidth(Sheet, 1, 1, 18);
        Go("B4:B6");
        Book.FormatCommand.Execute("#,##0 \"Ft\"");
    }

    private static string Spaced(string? text) => (text ?? "").Replace((char)160, ' ').Replace((char)0x202F, ' ');

    private async Task FindingTheNumber()
    {
        await NewBook();
        Loan();
        Go("B4");
        Book.GoalCommand.Execute(null);
        await Settle();
        var panel = (GoalPanel)Book.Panel!;
        Same("B4 – Havi részlet: 78 735 Ft", Spaced(panel.TargetText), "the result one is in is the one that is meant");
        Same("B2|B3|B1", string.Join('|', panel.Inputs.Select(i => i.At)), "the numbers it depends on are offered");
        Check(panel.Chosen is null && !panel.OffersTarget && !panel.CanSet, "none of three is chosen beforehand");
        await Shot("goal", WholePanel);
        Usable("looking for a number");
        // One question after the other that has not been answered yet.
        panel.SearchCommand.Execute(null);
        await Settle();
        Same(Loc.Get("Goal_HowMuch"), panel.Problem, "how much?");
        panel.Goal = "sokat";
        panel.SearchCommand.Execute(null);
        await Settle();
        Same(Loc.F("Goal_NotANumber", "sokat"), panel.Problem, "that is no number");
        panel.Goal = "60 000 Ft";
        Check(panel.Problem is null, "typing takes the word of it away");
        panel.DefaultCommand!.Execute(null);
        await Settle();
        Same(Loc.Get("Goal_WhichInput"), panel.Problem, "which number?");
        panel.Chosen = panel.Inputs.First(i => i.At == new CellPos(0, 1));
        var before = Book.Book.History.Position;
        panel.SearchCommand.Execute(null);
        await Until(() => panel.Answer is not null, "an answer");
        Check(panel.CanSet && Spaced(panel.Answer).StartsWith("Megvan! Ha B1 értéke 7 620", StringComparison.Ordinal) && Spaced(panel.Answer).Contains("B4 eredménye 60 000 Ft", StringComparison.Ordinal), "it is found: " + panel.Answer);
        Check(Book.Book.History.Position == before && Money("B1") == "10 000 000 Ft", "nothing has changed yet");
        await Shot("goal-found", WholePanel);
        Usable("a number found");
        panel.SetCommand.Execute(null);
        await Settle();
        Check(Money("B4") == "60 000 Ft" && Money("B1").StartsWith("7 620", StringComparison.Ordinal) && !panel.CanSet && panel.Answer!.StartsWith("Beírva", StringComparison.Ordinal), $"written: {Money("B1")} gives {Money("B4")}; {panel.Answer}");
        await Told();
        Check(panel.Answer is not null, "what was done is still said");
        Shell.UndoCommand.Execute(null);
        await Told();
        Check(Money("B1") == "10 000 000 Ft" && panel.Answer is null, "undone, and the answer is gone");
        // Other cells are chosen in the sheet.
        Go("B5");
        await Settle();
        Check(panel.OffersTarget && !panel.OffersInput && panel.TakeTarget.Contains("B5", StringComparison.Ordinal), "a result can only be the first: " + panel.TakeTarget);
        panel.TakeCommand.Execute("target");
        Go("B3");
        await Settle();
        Check(!panel.OffersTarget && panel.OffersInput, "and a number only the third");
        panel.TakeCommand.Execute("input");
        panel.Goal = "15000000";
        panel.SearchCommand.Execute(null);
        await Until(() => panel.Answer is not null, "an answer");
        Check(panel.CanSet && Spaced(panel.Answer).Contains("B3 értéke 12,", StringComparison.Ordinal), "years for a total: " + panel.Answer);
        panel.KeepCommand.Execute(null);
        Check(panel.Answer is null && !panel.CanSet && Money("B3") == "20", "or it stays as it was");
        // What cannot be, and what it is already.
        Go("D1");
        Type("=B3*0+5");
        Go("D1");
        await Settle();
        panel.TakeCommand.Execute("target");
        panel.Goal = "6";
        panel.SearchCommand.Execute(null);
        await Until(() => panel.Answer is not null, "an answer");
        Check(panel.Answer!.StartsWith("Pontosan ennyi", StringComparison.Ordinal), "never 6: " + panel.Answer);
        panel.Goal = "5";
        panel.SearchCommand.Execute(null);
        await Until(() => panel.Answer is not null, "an answer");
        Check(!panel.CanSet && panel.Answer == Loc.F("Goal_Already", "D1", "5"), "it is 5 already");
        Go("D2");
        Type("3");
        Go("D2");
        await Settle();
        panel.TakeCommand.Execute("input");
        panel.Goal = "7";
        panel.SearchCommand.Execute(null);
        await Until(() => panel.Answer is not null, "an answer");
        Same(Loc.F("Goal_NoEffect", "D1", "D2"), panel.Answer, "it does not depend on that at all");
        // A check of the cell is asked about.
        Book.Editor.SetCheck(Sheet, null, [Area.Of(2, 1)], new CheckDraft(CheckKind.Whole) { Comparison = Comparison.Between, First = "1", Second = "40", Level = CheckLevel.Ask });
        Go("B4");
        await Settle();
        panel.TakeCommand.Execute("target");
        panel.Chosen = panel.Inputs.First(i => i.At == new CellPos(2, 1));
        panel.Goal = "100000";
        panel.SearchCommand.Execute(null);
        await Until(() => panel.Answer is not null, "an answer");
        panel.SetCommand.Execute(null);
        await Answer(-1);
        Same("20", Money("B3"), "years that are no whole number are asked about; no is no");
        panel.SetCommand.Execute(null);
        await Answer(0);
        Check(Money("B4") == "100 000 Ft", "and yes is yes: " + Money("B3"));
        // From the menu of the cell, and in English.
        Go("B4");
        Check(Ribbon.CellMenu(Book).Items.OfType<MenuItem>().Any(i => i.Command == Book.TraceCommand), "a cell with a formula says where it comes from");
        Go("A1");
        Check(!Ribbon.CellMenu(Book).Items.OfType<MenuItem>().Any(i => i.Command == Book.TraceCommand), "another one does not");
        Loc.Instance.SetLanguage("en");
        await Settle(300);
        await Shot("goal-english", WholePanel);
        Loc.Instance.SetLanguage("hu");
        await Settle(200);
        Book.ClosePanel();
    }

    /// <summary>A search among many formulas shows how far it is, can be stopped, and leaves everything as it was.</summary>
    private async Task StoppingTheSearch()
    {
        await NewBook();
        Fill("A1", ["1"], ["=A1*1,0001+0,5"]);
        Book.Editor.Fill(Sheet, new Area(1, 0, 1, 0), new Area(1, 0, 300_000, 0));
        // It never gets below nothing, so the search goes on for as long as it may.
        Fill("C1", ["=ABS(SZUM(A1:A300001))+ABS(INT(A1/7))"]);
        Go("C1");
        var before = Shown("C1");
        Book.GoalCommand.Execute(null);
        await Settle();
        var panel = (GoalPanel)Book.Panel!;
        Same("A1", $"{panel.Chosen?.At}", "the only number there is needs no choosing");
        panel.Goal = "-5";
        panel.SearchCommand.Execute(null);
        await Until(() => Shell.CanStop, "it can be stopped");
        Check(Shell.Busy!.Contains("próbálkozás", StringComparison.Ordinal), "how far it is: " + Shell.Busy);
        // The window is never idle meanwhile, so nothing here may wait for that.
        await Task.Delay(100);
        SavePng(Seen((FrameworkElement?)null), Path.Combine(OutDir, "goal-busy.png"));
        Shell.StopCommand!.Execute(null);
        await Until(() => !Shell.IsBusy && panel.Answer is not null, "stopped");
        Check(panel.Answer!.StartsWith("Leállítottad", StringComparison.Ordinal) && Shown("C1") == before && Shown("A1") == "1", "said so, and all is as it was: " + panel.Answer);
        Book.ClosePanel();
    }

    private async Task WhereItComesFrom()
    {
        await NewBook();
        Loan();
        Book.AddSheetCommand.Execute(null);
        var other = Sheet;
        Fill("A1", ["Fizetés", "450000"], ["Marad", "=B1-Munka1!B4"]);
        Book.Show(Book.Book.Sheets[0]);
        Go("B4");
        var plain = Dots(Matrix.Shell.Appearance.ColorOf("MxCautionBrush"));
        Book.TraceCommand.Execute(null);
        await Settle();
        var panel = (TracePanel)Book.Panel!;
        Same("B4 – Havi részlet|78 735 Ft", Spaced(panel.Where + "|" + panel.Shows), "what it is about");
        Same("=-RÉSZLET(B2/12;B3*12;B1)", panel.Formula, "its formula");
        Same("B2: Kamat évente: 7,20%|B3: Évek: 20|B1: Hitel: 10 000 000 Ft", Spaced(string.Join('|', panel.Sources.Select(s => s.Where + ": " + s.What))), "what it is worked out from");
        Same("B5|Munka2!B2", string.Join('|', panel.Users.Select(s => s.Where)), "what is worked out from it, on other sheets too");
        Check(Dots(Matrix.Shell.Appearance.ColorOf("MxCautionBrush")) > plain + 100, "with arrows on the sheet");
        await Shot("trace");
        await Shot("trace-panel", WholePanel);
        Usable("where a number comes from");
        panel.GoCommand.Execute(panel.Users[1]);
        await Settle();
        Check(Sheet == other && panel.Where == "B2 – Marad" && panel.CanGoBack && panel.BackText.Contains("Munka1!B4", StringComparison.Ordinal), "one press goes there, and the panel goes along: " + panel.BackText);
        Same("B1|Munka1!B4", string.Join('|', panel.Sources.Select(s => s.Where)), "from another sheet");
        panel.GoCommand.Execute(panel.Sources[0]);
        await Settle();
        Same(Loc.Get("Trace_Typed"), panel.State, "at the end of the way there is a number somebody has typed");
        panel.BackCommand.Execute(null);
        panel.BackCommand.Execute(null);
        await Settle();
        Check(Sheet != other && Book.Place.Active == new CellPos(3, 1) && !panel.CanGoBack, "and back the same way");
        // It follows whoever moves about.
        Go("B5");
        await Settle();
        Same("B4|B3", string.Join('|', panel.Sources.Select(s => s.Where)), "another cell");
        Go("A5");
        await Settle();
        Check(panel.State == Loc.Get("Trace_Typed") && !panel.HasFormula && panel.UsersNote == Loc.Get("Trace_NoUsers"), "words");
        Go("F20");
        await Settle();
        Same(Loc.Get("Trace_Empty"), panel.State, "nothing");
        // An error: what it means, and where it begins.
        Go("B3");
        Type("0");
        Go("B6");
        await Settle();
        Check(panel.Fault is { Length: > 0 } && panel.HasOrigin && panel.Origin!.Where == "B4", $"the error comes from somewhere else: {panel.OriginText}; {panel.Fault}");
        await Shot("trace-error", WholePanel);
        Usable("where an error comes from");
        panel.OriginCommand.Execute(null);
        await Settle();
        Check(!panel.HasOrigin && panel.Fault!.EndsWith(Loc.Get("Trace_FaultHere"), StringComparison.Ordinal), "there it arises");
        Shell.UndoCommand.Execute(null);
        // Many cells in one, a name, results that spread, frozen rows and columns, a source far away.
        Fill("D1", ["Ár"], ["100"], ["250"], ["még nincs"], ["400"]);
        Book.Editor.DefineName("Árak", Sheet, new Area(1, 3, 4, 3));
        Fill("F1", ["=SZUM(Árak)+D900"], ["=SORBA.RENDEZ(D2:D3)"], [""], ["5"]);
        Go("F1");
        await Settle();
        Same("Árak (D2:D5): 3 szám, összesen 750, 1 szöveg|D900: üres", string.Join('|', panel.Sources.Select(s => s.Where + ": " + s.What)), "a name for many cells");
        Go("B2");
        Book.FreezeCommand.Execute("both");
        Go("F1");
        await Settle();
        View.Grid.BringIntoView(60, 12);
        await Settle();
        await Shot("trace-frozen");
        Go("F3");
        await Settle();
        Same(Loc.F("Trace_Spilled", new CellPos(1, 5)), panel.State, "a cell filled by the formula above it");
        // Typing goes on beside it, without arrows in the way.
        Go("F4");
        View.Grid.Editor.Begin("=B1+B2", enterMode: true);
        await Settle();
        View.Grid.Editor.OnKey(Key.Enter, ModifierKeys.None);
        Go("F4");
        await Told();
        Same("B1|B2", string.Join('|', panel.Sources.Select(s => s.Where)), "and it follows what is typed");
        Book.ClosePanel();
    }

    private async Task StepByStep()
    {
        await NewBook();
        Fill("A1", ["Ár", "1000"], ["Darab", "3"], ["Kedvezmény", "=HA(B2>=3;10%;0)"], ["Fizetendő", "=KEREKÍTÉS(B1*B2*(1-B3);0)"], ["Átlag", "=HAHIBA(B4/0;\"nincs\")"]);
        Go("B4");
        Book.StepsCommand.Execute(null);
        await Settle();
        var panel = (StepsPanel)Book.Panel!;
        Check(panel.HasSteps && panel.Before + panel.Part + panel.After == "KEREKÍTÉS(B1*B2*(1-B3);0)" && panel.Part == "B1", $"the whole formula, with its first part marked: {panel.Before}[{panel.Part}]{panel.After}");
        Same("B1 = 1000", panel.Result, "and what that part gives");
        await Shot("steps");
        await Shot("steps-panel", WholePanel);
        Usable("step by step");
        var seen = new List<string>();
        while (panel.CanGoOn && seen.Count < 50)
        {
            seen.Add(panel.Result);
            panel.NextCommand.Execute(null);
        }
        Same("B1 = 1000|B2 = 3|1000*3 = 3000|B3 = 0,1|1-0,1 = 0,9|3000*0,9 = 2700|KEREKÍTÉS(2700;0) = 2700", string.Join('|', seen.Select(s => s.Replace("(0,9)", "0,9"))), "all of the steps");
        Check(panel.IsAtEnd && panel.Result == Loc.F("Steps_Result", "2700") && panel.Lines.Count == seen.Count, "at the end the result of the cell");
        await Shot("steps-end", WholePanel);
        Usable("the end of the steps");
        panel.NextCommand.Execute(null);
        Same("B1 = 1000|0", panel.Result + "|" + panel.Lines.Count, "and from the beginning again");
        panel.LastCommand.Execute(null);
        while (panel.Result != "B3 = 0,1")
        {
            panel.PreviousCommand.Execute(null);
        }
        Check(panel.HasCellOfStep && panel.CellText == Loc.F("Steps_GoInto", "B3"), "back again; from there one can go into the cell: " + panel.CellText);
        panel.CellCommand.Execute(null);
        await Settle();
        Check(Book.Place.Active == new CellPos(2, 1) && panel.CanGoBack, "there it goes on with the formula of that cell");
        panel.NextCommand.Execute(null);
        panel.NextCommand.Execute(null);
        Check(panel.Note == Loc.Get("StepNote_BranchTrue"), $"an IF says which way it goes: {panel.Result}; {panel.Note}");
        await Shot("steps-if", WholePanel);
        panel.LastCommand.Execute(null);
        Check(panel.IsAtEnd, "all the way at once");
        panel.BackCommand.Execute(null);
        await Settle();
        Same("B4 – Fizetendő", panel.Where, "and back to where one came from");
        // Where the numbers change one stays at the same step.
        panel.NextCommand.Execute(null);
        panel.NextCommand.Execute(null);
        Book.Editor.SetInput(Sheet, 1, 1, "5");
        await Told();
        Same("1000*5 = 5000", panel.Result, "with the new number");
        Go("B5");
        await Settle();
        panel.LastCommand.Execute(null);
        panel.PreviousCommand.Execute(null);
        Same(Loc.Get("StepNote_InsteadOfError"), panel.Note, "an error that is caught");
        Go("B1");
        await Settle();
        Check(!panel.HasSteps && panel.Problem == Loc.F("refused.noFormula", "B1"), "a number has no steps");
        // No room for the result: the steps come to their end, and it is said why the cell shows something else.
        Fill("F1", ["=SORSZÁMLISTA(3)"], ["útban"]);
        Go("F1");
        await Settle();
        panel.LastCommand.Execute(null);
        Same(Loc.Get("Fault_Spill"), panel.Note, "what is in the way of a result: " + panel.Result);
        // From one panel to the other and back, with the way one has come.
        Go("B4");
        await Settle();
        panel.TraceCommand.Execute(null);
        await Settle();
        var trace = (TracePanel)Book.Panel!;
        trace.GoCommand.Execute(trace.Sources[2]);
        await Settle();
        trace.StepsCommand.Execute(null);
        await Settle();
        Check(Book.Panel is StepsPanel { CanGoBack: true, Where: "B3 – Kedvezmény" }, "the way is kept");
        // A long one: only what is around the step is shown, and it stays quick.
        Go("D1");
        Type("=" + string.Join("+", Enumerable.Range(1, 400).Select(i => $"HA(B1>{i};{i};0)")));
        Go("D1");
        await Settle(300);
        panel = (StepsPanel)Book.Panel!;
        Check(panel.HasSteps && (panel.Before + panel.Part + panel.After).Length < 700, "a part of a long formula");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        panel.LastCommand.Execute(null);
        Check(panel.IsAtEnd && clock.ElapsedMilliseconds < 3000, $"to its end ({clock.ElapsedMilliseconds} ms)");
        await Shot("steps-long", WholePanel);
        Book.ClosePanel();
    }

    private async Task AllNames()
    {
        await NewBook();
        Fill("A1", ["Termék", "Ár"], ["Kenyér", "890"], ["Tej", "450"]);
        Go("B2:B3");
        View.Focus();
        Press(View.Grid, Key.F3);
        Book.NamesCommand.Execute(null);
        await Settle();
        var panel = (NamesPanel)Book.Panel!;
        Check(panel.IsEmpty && panel.Selected.Contains("B2:B3", StringComparison.Ordinal), "no names yet");
        panel.NewName = "Árak";
        panel.DefaultCommand!.Execute(null);
        await Settle();
        Same("Árak|Munka1!B2:B3|" + Loc.Get("Names_Unused"), panel.Items is [var first] ? $"{first.Text}|{first.What}|{first.Uses}" : "?", "the selected cells have a name");
        // A number, and a formula.
        panel.NewCommand.Execute(null);
        await Settle();
        var one = (NamePanel)Book.Panel!;
        await Shot("name-new", WholePanel);
        Usable("a new name");
        (one.Name, one.What, one.Comment) = ("Áfa", "27%", "2024-től");
        one.DefaultCommand!.Execute(null);
        await Settle();
        panel = (NamesPanel)Book.Panel!;
        panel.NewCommand.Execute(null);
        one = (NamePanel)Book.Panel!;
        (one.Name, one.What) = ("Bruttó", "=SZUM(Árak*(1+Áfa)");
        one.SaveCommand.Execute(null);
        Check(one.Problem is { Length: > 0 }, "what is no formula is explained: " + one.Problem);
        one.What = "=SZUM(Árak)*(1+Áfa)";
        one.SaveCommand.Execute(null);
        await Settle();
        panel = (NamesPanel)Book.Panel!;
        Go("D1");
        Type("=Bruttó+Áfa");
        Go("D1");
        await Told();
        Same("Áfa: 27%, 2024-től, 2|Árak: Munka1!B2:B3, , 1|Bruttó: =SZUM(Árak)*(1+Áfa), , 1", string.Join('|', panel.Items.Select(i => $"{i.Text}: {i.What}, {i.Comment}, {i.Uses.Split(' ')[^1]}")), "all of them, with what uses them");
        Same(Loc.F("Names_Gives", "1701,8"), panel.Items[2].Value, "a formula says what it gives");
        await Shot("names", WholePanel);
        Usable("the names");
        // Called differently: every formula follows.
        panel.ChangeCommand.Execute(panel.Items[0]);
        await Settle();
        one = (NamePanel)Book.Panel!;
        Check(one is { Name: "Áfa", What: "27%", Comment: "2024-től", IsNew: false }, "what there is stands in the fields");
        await Shot("name-change", WholePanel);
        Usable("changing a name");
        one.Name = "Adókulcs";
        one.What = "5%";
        one.SaveCommand.Execute(null);
        await Settle();
        Same("=Bruttó+Adókulcs|1407,05", Book.Editor.EditText(Sheet, 0, 3) + "|" + Shown("D1"), "the formulas say the new name, and count with the new number");
        Shell.UndoCommand.Execute(null);
        await Told();
        Same("=Bruttó+Áfa", Book.Editor.EditText(Sheet, 0, 3), "undone in one step");
        panel = (NamesPanel)Book.Panel!;
        // Cells chosen in the sheet for one that is there.
        panel.ChangeCommand.Execute(panel.Items[1]);
        one = (NamePanel)Book.Panel!;
        Go("B2:B9");
        await Settle();
        one.TakeCommand.Execute("cells");
        Same("=Munka1!B2:B9", one.What, "the selected cells");
        one.CancelCommand.Execute(null);
        await Settle();
        panel = (NamesPanel)Book.Panel!;
        Same("Munka1!B2:B3", panel.Items[1].What, "not after all");
        panel.GoCommand.Execute(panel.Items[1]);
        Same(new Area(1, 1, 2, 1), Book.Place.Area, "goes to its cells");
        // One that is used is asked about before it goes.
        panel.DeleteCommand.Execute(panel.Items[0]);
        await Answer(-1);
        Same(3, panel.Items.Count, "no is no");
        panel.DeleteCommand.Execute(panel.Items[0]);
        await Answer(0);
        Check(panel.Items.Count == 2 && Shown("D1") == "#NÉV?", "yes: " + Shown("D1"));
        Shell.UndoCommand.Execute(null);
        await Told();
        Check(panel.Items.Count == 3 && Shown("D1") != "#NÉV?", "and it is back");
        // Very many of them can be searched.
        for (var i = 0; i < 150; i++)
        {
            Book.Editor.DefineName($"Név_{i}", Sheet, Area.Of(i, 7));
        }
        await Told();
        Check(panel.CanSearch && panel.Items.Count == 100 && panel.More is not null, "not all at once: " + panel.More);
        panel.Search = "név_14";
        Same("Név_14|Név_140|Név_141|Név_142|Név_143|Név_144|Név_145|Név_146|Név_147|Név_148|Név_149", string.Join('|', panel.Items.Select(i => i.Text)), "those one looks for");
        Book.ClosePanel();
    }

    /// <summary>Through none of these a hidden formula can be read.</summary>
    private async Task HiddenOnes()
    {
        await NewBook();
        Fill("A1", ["Alap", "100"], ["Szorzó", "=B1*3"], ["Eredmény", "=B2+B1"]);
        Book.Editor.DefineName("Alap", Sheet, Area.Of(0, 1));
        Fill("B2", ["=Alap*3"]);
        Go("B1");
        Book.Editor.SetStyle(Sheet, Book.Place.Areas, new StyleChange { Locked = false });
        Go("B2");
        Book.Editor.SetStyle(Sheet, Book.Place.Areas, new StyleChange { HidesFormula = true });
        Book.Editor.Protect(Sheet, Permissions.None);
        Book.TraceCommand.Execute(null);
        await Settle();
        var panel = (TracePanel)Book.Panel!;
        Check(!panel.HasFormula && !panel.HasSources && panel.State == Loc.Get("Trace_Hidden") && panel.IsPartial && panel.MarksOn(Sheet).All(m => !m.IsSource), "neither the formula nor what it reads: " + panel.State);
        await Shot("trace-hidden", WholePanel);
        Go("B1");
        await Settle();
        Same("B3", string.Join('|', panel.Users.Select(u => u.Where)), "nor is it told that it reads this cell");
        Go("B2");
        Book.StepsCommand.Execute(null);
        await Settle();
        var steps = (StepsPanel)Book.Panel!;
        Check(!steps.HasSteps && steps.Problem == Loc.F("refused.formulaHidden", "B2") && steps.Part.Length == 0 && steps.Result.Length == 0, "no steps either: " + steps.Problem);
        Go("B3");
        await Settle();
        steps.LastCommand.Execute(null);
        Same("B2 = 300|B1 = 100|300+100 = 400", string.Join('|', steps.Lines.Select(l => l.Text)), "of another one the hidden one is only a number");
        steps.PreviousCommand.Execute(null);
        steps.PreviousCommand.Execute(null);
        steps.PreviousCommand.Execute(null);
        Same(Loc.F("Steps_LookAt", "B2"), steps.CellText, "whose cell can be looked at, but not gone into");
        Book.NamesCommand.Execute(null);
        await Settle();
        var names = (NamesPanel)Book.Panel!;
        Check(names.Items[0].Uses == Loc.Get("Names_Unused") && names.More == Loc.Get("Trace_Partial"), "nor is it counted: " + names.More);
        // Looking for a number is allowed where the cell is open, and says nothing of the formula.
        Go("B3");
        Book.GoalCommand.Execute(null);
        await Settle();
        var goal = (GoalPanel)Book.Panel!;
        Same("B1", string.Join('|', goal.Inputs.Select(i => i.At)), "the open number");
        goal.Goal = "800";
        goal.SearchCommand.Execute(null);
        await Until(() => goal.Answer is not null, "an answer");
        goal.SetCommand.Execute(null);
        await Settle();
        Same("200|800", Shown("B1") + "|" + Shown("B3"), "found and written");
        Book.Editor.Unprotect(Sheet, null);
        Go("B1");
        Book.Editor.SetStyle(Sheet, Book.Place.Areas, new StyleChange { Locked = true });
        Book.Editor.Protect(Sheet, Permissions.None);
        await Told();
        Go("B3");
        Book.GoalCommand.Execute(null);
        await Settle();
        goal = (GoalPanel)Book.Panel!;
        Check(!goal.HasInputs && goal.NoInputs == Loc.Get("Goal_InputsLocked"), "a locked one is not offered: " + goal.NoInputs);
        Go("B1");
        await Settle();
        goal.TakeCommand.Execute("input");
        goal.Goal = "900";
        goal.SearchCommand.Execute(null);
        await Settle();
        Check(goal.Problem is { Length: > 0 } && Shown("B1") == "200", "nor written into: " + goal.Problem);
        Book.ClosePanel();
    }

    private async Task NumberLooks()
    {
        await NewBook();
        Loan();
        Fill("B8", ["=B4/B9"], ["0"]);
        Book.Editor.SetName(null, "Áfa", "27%", Sheet, default, null, "2024-től érvényes kulcs");
        Book.Editor.DefineName("Részlet", Sheet, Area.Of(3, 1));
        foreach (var (theme, percent, name) in new[] { (ThemeChoice.Light, 100, "light"), (ThemeChoice.Dark, 100, "dark"), (ThemeChoice.Neon, 100, "neon"), (ThemeChoice.Light, 250, "250"), (ThemeChoice.Dark, 250, "dark-250") })
        {
            host.Settings.Update(s => (s.Theme, s.TextScale) = (theme, percent / 100.0));
            Matrix.Shell.Appearance.ApplyTheme(theme);
            await Settle(300);
            foreach (var (what, at, open) in new (string, string, Action)[]
            {
                ("goal", "B4", () => Book.GoalCommand.Execute(null)), ("trace", "B4", () => Book.TraceCommand.Execute(null)), ("trace-error", "B8", () => Book.TraceCommand.Execute(null)),
                ("steps", "B4", () => Book.StepsCommand.Execute(null)), ("names", "B4", () => Book.NamesCommand.Execute(null)), ("name", "B4", () => Book.Open(new NamePanel(Book, Book.Book.Names[0]))),
            })
            {
                Go(at);
                open();
                if (Book.Panel is GoalPanel goal)
                {
                    goal.Goal = "60000";
                    goal.Chosen = goal.Inputs[0];
                    await Settle(60);
                    goal.SearchCommand.Execute(null);
                    await Until(() => goal.Answer is not null, "an answer, " + name);
                }
                if (Book.Panel is StepsPanel steps)
                {
                    steps.NextCommand.Execute(null);
                    steps.NextCommand.Execute(null);
                }
                await OnePanel(what, name);
            }
        }
        // Where the panel covers the sheet, the sheet comes to the front for its cells to be selected.
        Go("B4");
        Book.GoalCommand.Execute(null);
        await Settle(200);
        var panel = (GoalPanel)Book.Panel!;
        Check(panel.IsOverSheet && panel.OffersInput && panel.TakeInput == Loc.Get("Check_Pick"), "the panel covers the sheet");
        panel.TakeCommand.Execute("input");
        await Settle(200);
        Check(panel.IsPicking && View.SidePanel.Visibility == Visibility.Collapsed || panel.IsPicking, "now the sheet is in front");
        Go("B2");
        await Settle();
        await Shot("goal-picking");
        Check(View.EndPicking(true) && panel.Chosen?.At == new CellPos(1, 1) && !panel.IsPicking, $"taken: {panel.Chosen}");
        panel.TakeCommand.Execute("target");
        await Settle(200);
        Go("A1");
        Check(View.EndPicking(false) && Book.Place.Active == new CellPos(1, 1) && panel.TargetText.StartsWith("B4", StringComparison.Ordinal), "Escape leaves it as it was");
        host.Settings.Update(s => (s.Theme, s.TextScale) = (ThemeChoice.Light, 1));
        Matrix.Shell.Appearance.ApplyTheme(ThemeChoice.Light);
        await Settle(200);
        Book.ClosePanel();
        File.WriteAllBytes(Path.Combine(OutDir, "numbers.xlsx"), XlsxWriter.Write(Book.Book));
    }
}
