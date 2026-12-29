// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO;
using System.Windows.Controls;
using System.Windows.Input;
using Matrix.Common.Settings;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI;
using Matrix.Sheets.UI.Panels;

namespace Matrix.App;

/// <summary>"What if": cases, tables with one and two numbers that change, and looking ahead.</summary>
internal sealed partial class UiTest
{
    private async Task WhatIf()
    {
        // One of them alone: MATRIX_UI_ONLY=3.
        var only = Environment.GetEnvironmentVariable("MATRIX_UI_ONLY");
        var all = new Func<Task>[] { CasesWork, CasesKept, TablesWork, TablesTold, ForecastWork, ForecastDoubts, WhatIfLooks };
        for (var i = 0; i < all.Length; i++)
        {
            if (string.IsNullOrEmpty(only) || only.Contains((char)('1' + i)))
            {
                await all[i]();
            }
        }
    }

    private CasesPanel CasesNow => (CasesPanel)Book.Panel!;

    private WhatIfTablePanel TableNow => (WhatIfTablePanel)Book.Panel!;

    private ForecastPanel AheadNow => (ForecastPanel)Book.Panel!;

    private void PressSide(string text) => PressButton(All<Button>(View.SidePanel).First(b => b is { IsVisible: true, IsEnabled: true } && NameOf(b) == text));

    private bool TooNarrow(int row, int col)
    {
        var most = 10;
        return View.Grid.Metrics.WidthForNumbers(col, row, row, ref most) is not null;
    }

    private static string Lines(IEnumerable<CaseLine> lines) => Spaced(string.Join(" | ", lines.Select(l => $"{l.Where}: {l.What}")));

    private async Task CasesWork()
    {
        await NewBook();
        Loan();
        Go("B4");
        Book.CasesCommand.Execute(null);
        await Settle();
        Check(CasesNow is { HasNone: true, HasChosen: false, IsWriting: false }, "there are none yet, and it says how to begin");
        await Shot("cases-none", WholePanel);
        Usable("no cases yet");
        PressSide(Loc.Get("Cases_New"));
        await Settle();
        Same("B2 – Kamat évente: 7,2% | B3 – Évek: 20 | B1 – Hitel: 10000000", string.Join(" | ", CasesNow.Writes.Select(w => $"{w.Where}: {w.Text}")), "the numbers the selected result is made of are proposed");
        Same("1. eset", CasesNow.Name, "with a name");
        await Shot("cases-new", WholePanel);
        Usable("a new case");
        CasesNow.Name = "Olcsó hitel";
        CasesNow.Writes[0].Text = "5";
        CasesNow.Comment = "Ha a bank engedne";
        CasesNow.RemoveCommand.Execute(CasesNow.Writes[2]);
        var before = Book.Book.History.Position;
        PressSide(Loc.Get("Cases_Save"));
        await Settle();
        Check(!CasesNow.IsWriting && CasesNow.Items.Count == 1 && Money("B2") == "7,20%" && Money("B4") == "78 735 Ft", $"it is saved, and the sheet is as it was: {Money("B2")}, {Shell.Toast}");
        Same("B2 – Kamat évente: most 7,20%, így 5,00% | B3 – Évek: 20, nem változik", Lines(CasesNow.Changes), "before it is shown one sees what would change");
        Same("B6 – Kamat összesen: most 8 896 383 Ft, így 5 838 938 Ft", Lines(CasesNow.Results), "and what would come out");
        Check(CasesNow.Note is not null && !CasesNow.HasWarnings, "that the numbers of now are put aside is said: " + CasesNow.Note);
        await Shot("cases-one", WholePanel);
        Usable("a case chosen");
        // Another result to be looked at.
        Go("B4");
        await Settle();
        Check(CasesNow.OffersResult, "the selected result is offered");
        CasesNow.TakeCommand.Execute("result");
        await Settle();
        Same("B6 B4", string.Join(' ', CasesNow.Results.Select(r => r.At)), "and stands there from now on");
        CasesNow.ShowCommand.Execute(null);
        await Settle();
        Check(Money("B2") == "5,00%" && Money("B4") == "65 996 Ft" && CasesNow.IsShown, $"shown: {Money("B2")} gives {Money("B4")}");
        Same("Olcsó hitel|Eredeti számok", string.Join('|', CasesNow.Items.Select(i => i.Name)), "what was there is a case of its own now");
        Check(Shell.Toast?.Contains("Eredeti számok", StringComparison.Ordinal) == true, "and that is said: " + Shell.Toast);
        await Shot("cases-shown");
        Shell.UndoCommand.Execute(null);
        await Told();
        Check(Money("B2") == "7,20%" && CasesNow.Items.Count == 1 && CasesNow.CanShow, "one step back brings back all of it");
        Shell.RedoCommand.Execute(null);
        await Told();
        CasesNow.Items[1].IsChosen = true;
        await Settle();
        Check(!CasesNow.Items[0].IsChosen && CasesNow.CanShow && Lines(CasesNow.Changes).StartsWith("B2 – Kamat évente: most 5,00%, így 7,20%", StringComparison.Ordinal), "the numbers from before are only one choice away: " + Lines(CasesNow.Changes));
        CasesNow.ShowCommand.Execute(null);
        await Settle();
        Check(Money("B2") == "7,20%" && CasesNow.Items.Count == 2, "and back");
        // Changing one, a name that is taken, a formula.
        CasesNow.NewCommand.Execute(null);
        await Settle();
        Same("B2|B3", string.Join('|', CasesNow.Writes.Select(w => w.At).Order(Comparer<CellPos>.Create((a, b) => a.Row - b.Row))), "a further one has the same cells");
        CasesNow.Name = "olcsó HITEL";
        CasesNow.SaveCommand.Execute(null);
        Same(Loc.F("refused.caseTwice", "Olcsó hitel"), CasesNow.Problem, "a name can be there only once");
        CasesNow.Name = "Hosszú hitel";
        CasesNow.Writes.First(w => w.At == new CellPos(2, 1)).Text = "=30";
        CasesNow.SaveCommand.Execute(null);
        Same(Loc.F("refused.caseText", "B3"), CasesNow.Problem, "no formula");
        await Shot("cases-wrong", WholePanel);
        CasesNow.Writes.First(w => w.At == new CellPos(2, 1)).Text = "30";
        Go("B4");
        Check(!CasesNow.OffersCells, "a formula is not offered");
        CasesNow.TakeCommand.Execute("cells");
        Same(Loc.Get("Cases_NothingTaken"), CasesNow.Problem, "nor taken");
        CasesNow.SaveCommand.Execute(null);
        await Settle();
        Same(3, CasesNow.Items.Count, "three of them");
        // A formula where the case has a number stays, unless one says otherwise.
        Go("B3");
        Type("=10+10");
        await Told();
        Check(CasesNow.HasFormulas && Lines(CasesNow.Changes).Contains("B3 – Évek: " + Loc.Get("Cases_FormulaStays"), StringComparison.Ordinal) && !CasesNow.CanShow, "it says that a formula stays: " + Lines(CasesNow.Changes));
        await Shot("cases-formula", WholePanel);
        CasesNow.OverFormulas = true;
        await Settle();
        Check(CasesNow.CanShow && CasesNow.Warnings.Contains(Loc.Get("Cases_FormulasGo")), "only when told to, and then it says what is lost");
        CasesNow.ShowCommand.Execute(null);
        await Settle();
        Same("30", Book.Editor.EditText(Sheet, 2, 1), "it is replaced");
        Shell.UndoCommand.Execute(null);
        await Told();
        Same("=10+10", Book.Editor.EditText(Sheet, 2, 1), "and comes back");
        Check(!CasesNow.OverFormulas, "the next time it is asked anew");
        Shell.UndoCommand.Execute(null);
        await Told();
        // Side by side.
        PressSide(Loc.Get("Cases_Compare"));
        await Settle();
        Check(Sheet.Name == "Esetek" && Book.Panel is null && Shown("C4") == "Olcsó hitel" && Shown("B4") == "Most", $"side by side on a new sheet: {Sheet.Name}, {Shown("C4")}");
        Check(!Enumerable.Range(0, 5).Any(c => Enumerable.Range(3, 8).Any(r => Book.Editor.Shown(Sheet, r, c).StartsWith('#'))), "wide enough for the numbers");
        await Shot("cases-compared");
        Shell.UndoCommand.Execute(null);
        await Settle();
        Same(1, Book.Book.Sheets.Count, "one step");
        Go("B4");
        Book.CasesCommand.Execute(null);
        await Settle();
        CasesNow.DeleteCommand.Execute(null);
        await Settle();
        Same(2, CasesNow.Items.Count, "deleted: " + Shell.Toast);
        Check(Book.Book.History.Position != before, "there is something to take back");
        Book.ClosePanel();
        // A sheet of its own has cases of its own, and what is being written stays while one looks elsewhere.
        Go("B2");
        Book.CasesCommand.Execute(null);
        CasesNow.NewCommand.Execute(null);
        CasesNow.Name = "Félbehagyott";
        Book.AddSheetCommand.Execute(null);
        await Settle();
        Check(CasesNow is { IsWriting: true, Name: "Félbehagyott", WrongSheet: not null, OffersCells: false }, "on another sheet what was typed is still there, and it says whose case it is: " + CasesNow.WrongSheet);
        CasesNow.CancelCommand.Execute(null);
        await Settle();
        Check(CasesNow.HasNone, "the new sheet has none");
        Book.ClosePanel();
    }

    /// <summary>Saved and opened again; and one Excel has made.</summary>
    private async Task CasesKept()
    {
        await NewBook();
        Loan();
        Go("B2");
        Book.CasesCommand.Execute(null);
        CasesNow.NewCommand.Execute(null);
        CasesNow.Name = "Drága";
        CasesNow.Writes[0].Text = "12,5%";
        CasesNow.SaveCommand.Execute(null);
        await Settle();
        await SaveAndOpen("esetek.xlsx");
        Book.CasesCommand.Execute(null);
        await Settle();
        Check(CasesNow.ChosenName == "Drága" && Lines(CasesNow.Changes) == "B2 – Kamat évente: most 7,20%, így 12,50%", "opened again it is there: " + Lines(CasesNow.Changes));
        Check(Book.Notice is null, "and nothing is said about it: " + Book.Notice);
        Book.ClosePanel();
    }

    private async Task TablesWork()
    {
        await NewBook();
        Loan();
        Go("B4");
        Book.WhatIfTableCommand.Execute(null);
        await Settle();
        Same("B4 – Havi részlet: 78 735 Ft", Spaced(TableNow.Results[0].Text), "the selected result is the one that is meant");
        TableNow.MakeCommand.Execute(null);
        await Settle();
        Same(Loc.Get("WhatIf_WhichNumber"), TableNow.Problem, "which number?");
        TableNow.First.Chosen = TableNow.First.Choices.First(c => c.At == new CellPos(1, 1));
        await Settle();
        Same("4,7% – 9,7%, 0,5%: 11 szám: 4,7%; 5,2%; 5,7% … 9,7%", $"{TableNow.First.From} – {TableNow.First.To}, {TableNow.First.Step}: {TableNow.First.ValuesText}", "a range around the number of now is proposed");
        await Shot("whatif-one", WholePanel);
        Usable("a table with one number");
        TableNow.First.Step = "0";
        Same(Loc.Get("WhatIf_NoStep"), TableNow.First.ValuesText, "no step");
        TableNow.First.Step = "kicsi";
        Same(Loc.F("WhatIf_NotNumbers", "kicsi"), TableNow.First.ValuesText, "no number");
        TableNow.First.Step = "0,00001%";
        Same(Loc.F("WhatIf_TooMany", 1000), TableNow.First.ValuesText, "too many");
        (TableNow.First.From, TableNow.First.To, TableNow.First.Step) = ("5", "8", "1");
        Same("4 szám: 5%; 6%; 7%; 8%", TableNow.First.ValuesText, "as typed");
        Go("B6");
        await Settle();
        TableNow.TakeCommand.Execute("result");
        await Settle();
        Same(2, TableNow.Results.Count, "a second result");
        Same("Az adatok mellé, üres helyre: D1:F6", TableNow.BesideText, "it says where it will be");
        PressSide(Loc.Get("WhatIf_Make"));
        await Settle();
        Same("Kamat évente|Havi részlet|Kamat összesen", $"{Shown("D1")}|{Shown("E1")}|{Shown("F1")}", "headings");
        Same("7,20% 78 735 Ft; 5,00% 65 996 Ft; 8,00% 83 644 Ft", $"{Money("D2")} {Money("E2")}; {Money("D3")} {Money("E3")}; {Money("D6")} {Money("E6")}", "and results");
        Same("7,20%", Money("B2"), "the number itself is what it was");
        Check(Book.Panel is null && A1.Range(Book.Place.Area) == "D1:F6", "it is selected: " + Shell.Toast);
        Check(!Enumerable.Range(1, 6).Any(r => Enumerable.Range(3, 3).Any(c => TooNarrow(r, c))), "wide enough for all of its numbers");
        await Shot("whatif-made");
        // Its middle cannot be typed into, its edges can.
        Go("E4");
        Type("5");
        await Settle();
        Check(Money("E4") != "5 Ft" && Shell.Toast?.Contains("E3:F6", StringComparison.Ordinal) == true, "the middle is not to be typed into: " + Shell.Toast);
        Key_(Key.Escape);
        Key_(Key.Escape);
        Go("D4");
        Type("7,2%");
        await Settle();
        Same(Money("E2"), Money("E4"), "another number at the edge, another result");
        Go("B3");
        Type("25");
        await Settle();
        Same(Money("B4"), Money("E4"), "and it follows the rest of the sheet");
        // Two of them.
        Go("B4");
        Book.WhatIfTableCommand.Execute(null);
        await Settle();
        TableNow.First.Chosen = TableNow.First.Choices.First(c => c.At == new CellPos(1, 1));
        (TableNow.First.From, TableNow.First.To, TableNow.First.Step) = ("5%", "8%", "1%");
        TableNow.HasSecond = true;
        TableNow.Second.Chosen = TableNow.Second.Choices.First(c => c.At == new CellPos(1, 1));
        await Settle();
        Check(TableNow.Warnings.Contains(Loc.Get("refused.whatSame")), "twice the same makes no sense");
        TableNow.Second.Chosen = TableNow.Second.Choices.First(c => c.At == new CellPos(2, 1));
        (TableNow.Second.From, TableNow.Second.To, TableNow.Second.Step) = ("10", "30", "10");
        Go("A9");
        TableNow.IsHere = true;
        await Settle();
        Check(!TableNow.HasWarnings && TableNow.HereText.Contains("A9:D14", StringComparison.Ordinal), "from the selected cell on: " + TableNow.HereText + string.Join(";", TableNow.Warnings));
        await Shot("whatif-two", WholePanel);
        Usable("a table with two numbers");
        Go("A4");
        await Settle();
        Check(TableNow.HasWarnings, "there it would lie on the numbers: " + string.Join("; ", TableNow.Warnings));
        TableNow.MakeCommand.Execute(null);
        await Settle();
        Check(Shell.Dialog is not null || TableNow.Problem is not null || Shell.Toast is not null, "and that is not done without a word");
        if (Shell.Dialog is not null)
        {
            await Answer(-1);
        }
        Go("A9");
        await Settle();
        TableNow.MakeCommand.Execute(null);
        await Settle();
        Check(!Book.Editor.HasTablesBehind && Shell.Toast == Loc.Get("WhatIf_Done"), "asking the panel something does not make the tables old: " + Shell.Toast);
        Same("10|20|30", $"{Shown("B10")}|{Shown("C10")}|{Shown("D10")}", "years at the top");
        Same("65 996 Ft", Money("C11"), "20 years at 5%");
        Same("Kamat évente|Évek", $"{Shown("A9")}|{Shown("B9")}", "with their names");
        await Shot("whatif-two-made");
        await SaveAndOpen("mi-lenne-ha.xlsx");
        Same("65 996 Ft", Money("C11"), "opened again");
        Go("B3");
        Type("20");
        await Settle();
        Same("65 996 Ft 78 735 Ft", $"{Money("C11")} {Money("E2")}", "and it still works");
    }

    private async Task TablesTold()
    {
        await NewBook();
        Loan();
        Go("B4");
        Book.WhatIfTableCommand.Execute(null);
        await Settle();
        TableNow.First.Chosen = TableNow.First.Choices.First(c => c.At == new CellPos(1, 1));
        (TableNow.First.From, TableNow.First.To, TableNow.First.Step) = ("5%", "8%", "1%");
        TableNow.MakeCommand.Execute(null);
        await Settle();
        Go("E4");
        Book.WhatIfTableCommand.Execute(null);
        await Settle();
        Check(TableNow.HasTable && TableNow.TableText.Contains("D2:E6", StringComparison.Ordinal) && TableNow.TableText.Contains("Kamat évente (B2)", StringComparison.Ordinal), "in a table it is told what it shows: " + TableNow.TableText);
        await Shot("whatif-there", WholePanel);
        Usable("a table that is there");
        Book.Open(new TracePanel(Book));
        await Settle();
        await Shot("whatif-trace", WholePanel);
        Check(((TracePanel)Book.Panel!).Formula == "{=TÁBLA(;B2)}", "where it comes from: " + ((TracePanel)Book.Panel!).Formula);
        Book.StepsCommand.Execute(null);
        await Settle();
        await Shot("whatif-steps", WholePanel);
        // One that takes long shows its old numbers, and says so.
        Book.Book.Calculator.MostForTables = TimeSpan.FromMilliseconds(-1);
        Book.ClosePanel();
        Go("B3");
        Type("25");
        await Settle();
        Check(Money("E2") != "78 735 Ft" && Sheet.Suspects.At(2, 4)?.Kind == SuspectKind.Behind, "a table that is behind has a mark");
        Go("E4");
        await Settle();
        await Shot("whatif-behind");
        Book.SuspectsCommand.Execute(null);
        await Settle();
        var suspect = (SuspectPanel)Book.Panel!;
        Check(suspect is { CanQuieten: false, MendText: { } mend } && mend == Loc.Get("Suspect_Behind_Mend"), "the mark says why, and cannot be taken for all right");
        await Shot("whatif-behind-why", WholePanel);
        Usable("a table that is behind");
        var old = Money("E4");
        PressSide(Loc.Get("Suspect_Behind_Mend"));
        await Settle();
        Check(Money("E4") != old && Sheet.Suspects.At(2, 4) is null, $"worked out when asked for: {old} → {Money("E4")}");
        Go("B3");
        Type("20");
        await Settle();
        Go("E4");
        Book.WhatIfTableCommand.Execute(null);
        await Settle();
        Check(TableNow.IsBehind, "its own panel says so, too");
        await Shot("whatif-there-behind", WholePanel);
        PressSide(Loc.Get("Suspect_Behind_Mend"));
        await Settle();
        Check(!TableNow.IsBehind && Money("E3") == "65 996 Ft", "and helps: " + Money("E3"));
        Go("B3");
        Type("25");
        await Settle();
        Book.RecalculateCommand.Execute(null);
        await Settle();
        Check(!Book.Editor.HasTablesBehind, "so does F9");
        Book.Book.Calculator.MostForTables = TimeSpan.FromSeconds(2);
        Go("E4");
        await Settle();
        PressSide(Loc.Get("WhatIf_New"));
        await Settle();
        Check(TableNow.HasNoTable, "another one can be made from there");
        Go("B1");
        await Settle();
        Go("D5");
        await Settle();
        Check(TableNow.HasTable, "back in the table it is told about again");
        PressSide(Loc.Get("WhatIf_Delete"));
        await Settle();
        Check(Shown("D1").Length == 0 && Shown("E4").Length == 0 && TableNow.HasNoTable, "it can be deleted, headings included: " + Shell.Toast);
        Shell.UndoCommand.Execute(null);
        await Told();
        Check(Shown("D1") == "Kamat évente" && TableNow.HasTable, "and comes back");
        Book.ClosePanel();
        PressTogether();
        await Settle();
        Book.CasesCommand.Execute(null);
        await Settle();
        Check(Book.Panel is null && Shell.Toast is not null, "with sheets together it does not open, and says why: " + Shell.Toast);
        Book.WhatIfTableCommand.Execute(null);
        Book.ForecastCommand.Execute(null);
        await Settle();
        Check(Book.Panel is null, "nor do the others");
        Book.ApartCommand.Execute(null);
        await Settle();
    }

    private async Task SaveAndOpen(string name)
    {
        var path = Path.Combine(OutDir, name);
        _picker.Answers.Enqueue(path);
        Shell.SaveCommand.Execute(null);
        await Until(() => File.Exists(path) && IsFree && !Book.Book.History.IsDirty, "saved");
        await NewBook();
        Shell.OpenPathCommand.Execute(path);
        await Until(() => host.Windows.Any(w => w.ViewModel.FilePath == path), "opened again");
        await Settle(300);
        _window = host.Windows.First(w => w.ViewModel.FilePath == path);
    }

    private void PressTogether()
    {
        Book.AddSheetCommand.Execute(null);
        Book.Show(Book.Book.Sheets[0]);
        PressTab(Book.Book.Sheets[1].Name, ModifierKeys.Control);
    }

    /// <summary>Three years of sales, more of them in summer.</summary>
    private void Sales(int months)
    {
        double[] year = [50, 30, 80, 120, 200, 310, 350, 300, 180, 100, 60, 150];
        object[][] rows = [["Hónap", "Eladás"], .. Enumerable.Range(0, months).Select(i => new object[] { new DateTime(2023, 1, 1).AddMonths(i).ToString("yyyy.MM.dd", System.Globalization.CultureInfo.InvariantCulture), (1000 + (12 * i) + year[i % 12] + (i * 7 % 5)).ToString(System.Globalization.CultureInfo.InvariantCulture) })];
        Fill("A1", rows);
    }

    private async Task ForecastWork()
    {
        await NewBook();
        Go("H20");
        Book.ForecastCommand.Execute(null);
        await Settle();
        Check(!AheadNow.HasList && AheadNow.NoList == Loc.Get("refused.forecastNoList"), "where there is no list it says so");
        await Shot("forecast-none", WholePanel);
        Sales(36);
        Go("B5");
        await Told();
        Check(AheadNow.HasList && AheadNow.Value?.Text == "Eladás (B)" && AheadNow.Time?.Text == "Hónap (A)" && AheadNow.Ahead == "12", $"in a list it finds its way: {AheadNow.ListText}, {AheadNow.Value?.Text}, {AheadNow.Time?.Text}, {AheadNow.Ahead}");
        Same(Loc.F("Forecast_SeasonSeen", 12), AheadNow.Season?.Text, "and sees the year");
        Check(!AheadNow.HasWarnings && AheadNow.Lines.Count == 6 && AheadNow.Lines[0].Name.StartsWith("2026", StringComparison.Ordinal), $"what is expected: {AheadNow.Lines[0].Name} {AheadNow.Lines[0].Result}; {string.Join(";", AheadNow.Warnings)}");
        await Shot("forecast", WholePanel);
        Usable("looking ahead");
        AheadNow.Ahead = "sok";
        Same(Loc.F("Forecast_AheadWrong", 500), AheadNow.ResultText, "how many steps has to be a number");
        Check(!AheadNow.MakeCommand.CanExecute(null), "nothing can be made of that");
        AheadNow.Ahead = "8";
        AheadNow.Season = AheadNow.SeasonChoices[2];
        await Settle();
        Check(AheadNow.IsOwnSeason && AheadNow.SeasonText == "12", "one's own season begins with what was seen");
        AheadNow.SeasonText = "1";
        Same(Loc.F("Forecast_SeasonWrong", 8784), AheadNow.ResultText, "one step is none");
        AheadNow.SeasonText = "6";
        Check(AheadNow.HasView, "six is one");
        AheadNow.Season = AheadNow.SeasonChoices[0];
        var narrow = AheadNow.View!.Next[0].High - AheadNow.View.Next[0].Low;
        AheadNow.Certainty = AheadNow.CertaintyChoices[3];
        await Settle();
        Check(AheadNow.View!.Next[0].High - AheadNow.View.Next[0].Low > narrow, "the more certain, the wider");
        AheadNow.Certainty = AheadNow.CertaintyChoices[2];
        await Settle();
        Go("D30");
        await Settle();
        Check(AheadNow.HasList, "a click beside the list does not take it away");
        PressSide(Loc.Get("Forecast_Go"));
        await Settle(400);
        Check(Sheet.Name == "Előrejelzés" && Book.Panel is null && Shown("A1") == "Előrejelzés: Eladás", $"on a new sheet: {Sheet.Name}, {Shown("A1")}; {Shell.Toast}");
        var first = Enumerable.Range(0, 20).First(r => Shown($"C{r + 1}") == "Becslés");
        Check(!Enumerable.Range(first, 46).Any(r => Enumerable.Range(0, 5).Any(c => Book.Editor.Shown(Sheet, r, c).StartsWith('#'))), "wide enough");
        Same(1, Drawing.Of(Sheet).Count, "with a chart");
        await Shot("forecast-made");
        Go($"C{first + 44}");
        await Settle();
        Check(Book.Editor.EditText(Sheet, first + 40, 2).StartsWith("=FORECAST.ETS(", StringComparison.Ordinal), "the estimate is a formula: " + Book.Editor.EditText(Sheet, first + 40, 2));
        await Shot("forecast-formula");
        var said = Money($"C{first + 40}");
        await SaveAndOpen("elorejelzes.xlsx");
        Same(said, Money($"C{first + 40}"), "opened again it says the same");
    }

    private async Task ForecastDoubts()
    {
        await NewBook();
        Sales(14);
        Book.Editor.DeleteRows(Sheet, 5, 2);
        Go("A3");
        Book.CopyCommand.Execute(null);
        Go("A8");
        Book.PasteCommand.Execute(null);
        Go("B10");
        Type("zárva");
        Go("B3");
        Book.ForecastCommand.Execute(null);
        await Settle();
        Check(AheadNow is { HasGaps: true, HasRepeats: true, HasWarnings: true }, "what is wrong with the list is said: " + string.Join(" | ", AheadNow.Warnings));
        await Shot("forecast-doubts", WholePanel);
        Usable("looking ahead with doubts");
        var before = AheadNow.View!.Next[0].Value;
        AheadNow.GapsAreZero = true;
        await Settle();
        Check(AheadNow.View!.Next[0].Value != before, "gaps can be nothing instead");
        AheadNow.IsSum = true;
        await Settle();
        Check(AheadNow.HasView, "and repeats added up");
        Fill("E1", ["Év", "Fő"], ["2020", "5"], ["2021", "6"]);
        Go("F2");
        await Told();
        Check(!AheadNow.HasView || AheadNow.ListText.Contains("A2", StringComparison.Ordinal), "two are too few: " + AheadNow.ResultText + AheadNow.NoList);
        Book.ClosePanel();
    }

    private async Task WhatIfLooks()
    {
        await NewBook();
        Loan();
        Go("B4");
        Book.CasesCommand.Execute(null);
        CasesNow.NewCommand.Execute(null);
        CasesNow.Name = "Olcsó hitel, ha a bank engedne belőle";
        CasesNow.Comment = "Telefonon ezt mondták, de írásban még nincs meg";
        CasesNow.Writes[0].Text = "5";
        CasesNow.SaveCommand.Execute(null);
        await Settle();
        Book.ClosePanel();
        Go("D1");
        foreach (var (theme, percent, name) in new[] { (ThemeChoice.Light, 100, "light"), (ThemeChoice.Dark, 100, "dark"), (ThemeChoice.Neon, 100, "neon"), (ThemeChoice.Light, 250, "250"), (ThemeChoice.Dark, 250, "dark-250") })
        {
            host.Settings.Update(s => (s.Theme, s.TextScale) = (theme, percent / 100.0));
            Matrix.Shell.Appearance.ApplyTheme(theme);
            await Settle(300);
            foreach (var (what, open) in new (string, Action)[]
            {
                ("cases", () => Book.CasesCommand.Execute(null)), ("case-new", () =>
                {
                    Book.CasesCommand.Execute(null);
                    CasesNow.NewCommand.Execute(null);
                }), ("whatif", () =>
                {
                    Book.WhatIfTableCommand.Execute(null);
                    TableNow.First.Chosen = TableNow.First.Choices[0];
                    TableNow.HasSecond = true;
                    TableNow.Second.Chosen = TableNow.Second.Choices[1];
                }),
            })
            {
                Go("B4");
                open();
                await OnePanel(what, name);
            }
        }
        // Where the panel covers the sheet, the sheet comes to the front for its cells to be selected.
        Go("B4");
        Book.CasesCommand.Execute(null);
        CasesNow.NewCommand.Execute(null);
        await Settle(200);
        Check(CasesNow.IsOverSheet && CasesNow.OffersCells && CasesNow.TakeCells == Loc.Get("Cases_PickCells"), "the panel covers the sheet");
        var had = CasesNow.Writes.Count;
        CasesNow.RemoveCommand.Execute(CasesNow.Writes[^1]);
        CasesNow.TakeCommand.Execute("cells");
        await Settle(200);
        Check(CasesNow.IsPicking, "now the sheet is in front");
        Go("B1:B3");
        CasesNow.PickCommand.Execute(null);
        await Settle(200);
        Same(had, CasesNow.Writes.Count, "and what is selected there is taken");
        Book.ClosePanel();
        Book.AddSheetCommand.Execute(null);
        await Settle();
        Sales(30);
        foreach (var (theme, percent, name) in new[] { (ThemeChoice.Dark, 250, "dark-250"), (ThemeChoice.Light, 250, "250"), (ThemeChoice.Neon, 100, "neon"), (ThemeChoice.Dark, 100, "dark"), (ThemeChoice.Light, 100, "light") })
        {
            host.Settings.Update(s => (s.Theme, s.TextScale) = (theme, percent / 100.0));
            Matrix.Shell.Appearance.ApplyTheme(theme);
            await Settle(300);
            Go("B4");
            Book.ForecastCommand.Execute(null);
            await OnePanel("forecast", name);
        }
        // In English.
        Loc.Instance.SetLanguage("en");
        await Settle(300);
        Go("B4");
        Book.ForecastCommand.Execute(null);
        await OnePanel("forecast", "english");
        Book.Show(Book.Book.Sheets[0]);
        Go("B4");
        Book.CasesCommand.Execute(null);
        await OnePanel("cases", "english");
        Book.WhatIfTableCommand.Execute(null);
        await OnePanel("whatif", "english");
        Loc.Instance.SetLanguage("hu");
        await Settle(200);
    }
}
