// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Matrix.Common.Ooxml;
using Matrix.Common.Settings;
using Matrix.Sheets.UI;
using Matrix.Sheets.UI.Writing;
using Matrix.Shell;
using Matrix.Shell.Views;

namespace Matrix.App;

/// <summary>Macros that start by themselves: only after the user has agreed, for this file, and until it is closed. And macros that want another open workbook.</summary>
internal sealed partial class UiTest
{
    private async Task ExcelStarts()
    {
        await Part("nothing before it is agreed to", StartsAreAsked);
        await Part("what goes wrong", StartsGoWrong);
        await Part("switched off by a macro, saving, opening again", StartsEnd);
        await Part("looks", StartsLooks);
    }

    private async Task ExcelOthers()
    {
        await Part("another workbook", OthersAreLent);
        await Part("another workbook, busy or gone", OthersAreBusy);
    }

    private async Task<string> OpenStarts() => await OpenVba("vba-starts.xlsm");

    /// <summary>Says yes to what starts by itself, from the notice.</summary>
    private async Task AgreeToStarts()
    {
        PressButton(View.StartsButton);
        await Asked(Loc.Get("VbaSelf_Title"), "it is asked");
        await Answer(0);
        await Until(() => Book.AreStartsOn && !Shell.IsBusy && Shown("J2") != "", "they are on");
        await Settle(60);
    }

    private async Task StartsAreAsked()
    {
        await OpenStarts();
        Check(Shown("J1") == "" && Shown("J2") == "" && !Book.Book.History.IsDirty && !Shell.HasDialog, "opening the file starts nothing, and asks nothing");
        Check(View.NoticeBar.IsVisible && View.StartsButton.IsVisible && Book.Notice!.Contains(Loc.Get("VbaSelf_Notice"), StringComparison.Ordinal), "the notice says that they are switched off: " + Book.Notice);
        await Shot("starts-notice");
        Go("E2");
        Type("alma");
        await Settle(100);
        Check(Shown("F2") == "" && Shown("J3") == "", "typing starts nothing either");
        Shell.UndoCommand.Execute(null);

        PressButton(View.StartsButton);
        await Asked(Loc.Get("VbaSelf_Title"), "the button of the notice asks");
        var text = Shell.Dialog!.Text;
        Check(text.Contains(Loc.Get("VbaSelf_Now") + "\n• Workbook_Open (ThisWorkbook)\n• Auto_Open (Feladatok)", StringComparison.Ordinal), "what would run now: " + text);
        Check(text.Contains(Loc.Get("VbaSelf_Change"), StringComparison.Ordinal) && text.Contains("• Worksheet_Change: a „Költségek” lapon", StringComparison.Ordinal) && text.Contains("• Workbook_SheetChange: bármelyik lapon", StringComparison.Ordinal), "what starts later, and where");
        Check(text.IndexOf(Loc.Get("VbaSelf_Never"), StringComparison.Ordinal) is > 0 and var never && new[] { "Workbook_BeforeClose", "Workbook_BeforeSave", "Workbook_BeforePrint", "Worksheet_SelectionChange" }.All(n => text.IndexOf(n, StringComparison.Ordinal) > never), "and what never does");
        await Shot("starts-ask");
        Usable("the question about macros that start by themselves");
        Press(_window, Key.Escape);
        await Settle();
        Check(!Book.AreStartsOn && Shown("J1") == "" && !Book.Book.History.IsDirty, "closed: they stay off");

        // Looked at first.
        PressButton(View.StartsButton);
        await Answer(1);
        await Settle(200);
        Check(Shell.Page is VbaPage && Reading.Shown?.Name == "ThisWorkbook" && !Book.AreStartsOn, "their text is shown");
        await Choose("Áttekintés");
        Same(Loc.Get("VbaSelf_BarOff"), Reading.StartsSay, "the page says that they are off");
        await Shot("starts-page-off");
        Usable("the page with macros that start by themselves");
        PressButton(Reading.SwitchStarts);
        await Asked(Loc.Get("VbaSelf_Title"), "asked from there as well");
        await Answer(0);
        await Until(() => !Shell.IsBusy && Shown("J2") != "", "what belongs to the opening has run");
        Same("megnyílt|megnyílt utána|", Shown("J1") + "|" + Shown("J2") + "|" + Shown("J3"), "in the right order");
        Check(Book.AreStartsOn && !Shell.HasDialog, "they are on: " + Shell.Toast);
        Same(Loc.Get("VbaSelf_BarOn"), Reading.StartsSay, "the page says so");
        await Shot("starts-page-on");
        Shell.Back();
        await Settle();
        Check(!View.StartsButton.IsVisible && Book.Notice!.Contains(Loc.Get("VbaSelf_NoticeOn"), StringComparison.Ordinal), "and the notice: " + Book.Notice);

        // Typing starts them, before the next key.
        Shell.ShowToast("");
        Go("E2");
        Type("alma");
        await Settle(100);
        Type("körte");
        await Settle(100);
        Same("írta: alma E3|írta: körte E4|2", Shown("F2") + "|" + Shown("F3") + "|" + Shown("J3"), "each cell that is typed starts them, the sheet's own first");
        Same("E4", Book.Place.Active.ToString(), "and the user is where they were");
        Check(string.IsNullOrEmpty(Shell.Toast) && !Shell.HasDialog, "nothing is said about it: " + Shell.Toast);
        await Shot("starts-typed");
        Go("A2");
        Type("más");
        await Settle(100);
        Check(Shown("J3") == "2", "another column does not concern them");
        Shell.UndoCommand.Execute(null);

        // Typed faster than they are done: none is left out.
        Go("E6");
        Type("dió");
        Type("mogyoró");
        await Settle(150);
        Same("írta: dió E8|írta: mogyoró E8|4", Shown("F6") + "|" + Shown("F7") + "|" + Shown("J3"), "two at once are done one after the other");
        for (var i = 0; i < 4; i++)
        {
            Shell.UndoCommand.Execute(null);
        }
        await Settle(100);
        Same("|||2", Shown("E6") + "|" + Shown("F6") + "|" + Shown("F7") + "|" + Shown("J3"), "and undone");

        // Undoing starts nothing.
        for (var i = 0; i < 2; i++)
        {
            Shell.UndoCommand.Execute(null);
        }
        await Settle(100);
        Same("||1", Shown("F3") + "|" + Shown("E3") + "|" + Shown("J3"), "undone step by step: what the macros have done, and what was typed");
        for (var i = 0; i < 2; i++)
        {
            Shell.UndoCommand.Execute(null);
        }
        await Settle(100);
        Same("||", Shown("E2") + "|" + Shown("F2") + "|" + Shown("J3"), "and the one before");
        for (var i = 0; i < 2; i++)
        {
            Shell.RedoCommand.Execute(null);
        }
        await Settle(100);
        Same("alma|írta: alma E3|1", Shown("E2") + "|" + Shown("F2") + "|" + Shown("J3"), "and done again, once");

        // Not only typing: clearing, pasting, deleting rows; not colours and sorting.
        Go("E2");
        Book.CopyCommand.Execute(null);
        Go("E5");
        Book.PasteCommand.Execute(null);
        await Settle(150);
        Same("írta: alma E5|2", Shown("F5") + "|" + Shown("J3"), "pasting");
        View.Grid.Focus();
        Go("E5");
        Press(View.Grid, Key.Delete);
        await Settle(150);
        Same("írta:  E5|3", Shown("F5") + "|" + Shown("J3"), "clearing");
        Book.BoldCommand.Execute(null);
        await Settle(100);
        Same("3", Shown("J3"), "bold letters are no change");

        // A macro of the user's own starts them as well.
        await PressOnSheet("Ír");
        await Asked(Loc.Get("Macro_AskTitle"), "a macro with a button is still asked about");
        Check(!Shell.Dialog!.Text.Contains(Loc.Get("Vba_AskEvents"), StringComparison.Ordinal), "without the word that others stay off");
        await Answer(0);
        await Played();
        Same("makró|írta: makró E5|4", Shown("E8") + "|" + Shown("F8") + "|" + Shown("J3"), "what it writes starts them");
        Shell.UndoCommand.Execute(null);
        await Settle();
        Same("||3", Shown("E8") + "|" + Shown("F8") + "|" + Shown("J3"), "all of it is one step");
    }

    private async Task StartsGoWrong()
    {
        await OpenStarts();
        await AgreeToStarts();
        Go("E2");
        Type("hiba");
        await Asked(Loc.Get("VbaSelf_FailedTitle"), "an error is told");
        Check(Shell.Dialog!.Text.Contains("Worksheet_Change", StringComparison.Ordinal), "with the name of the macro: " + Shell.Dialog.Text);
        await Shot("starts-failed");
        Usable("a macro that has started by itself and failed");
        await Answer(-1);
        await Settle(100);
        Same("hiba||", Shown("E2") + "|" + Shown("F9") + "|" + Shown("J3"), "what was typed has stayed, what the macro did has not");
        Check(Book.AreStartsOn, "they stay on");
        Go("E3");
        Type("kör");
        await Asked(Loc.Get("VbaSelf_FailedTitle"), "one that wakes itself again and again is stopped");
        Check(Shell.Dialog!.Text.Contains(Loc.Get("macro.vba.again"), StringComparison.Ordinal), "and that is said: " + Shell.Dialog.Text);
        await Answer(0);
        await Settle(200);
        Check(Shell.Page is VbaPage && VbaText.SelectedText.Length > 0, "the line is shown: " + (Shell.Page as VbaPage)?.Editor.Box.SelectedText);
        Shell.Back();
        await Settle();

        // A question of its own, and one that is not answered.
        Go("E4");
        Type("kérdez");
        await Asked(From("Worksheet_Change"), "it may ask something");
        await Shot("starts-question");
        AnswerField.Text = "17";
        await Answer(0);
        await Until(() => Shown("F4") == "17", "and goes on with the answer");

        // One that never ends.
        Go("E5");
        Type("végtelen");
        // Without waiting for the window to have nothing to do: it always has, until this one is stopped.
        await Until(() => Shell.IsBusy && Shell.CanStop, "one that does not end can be stopped");
        SavePng(Seen((FrameworkElement?)null), Path.Combine(OutDir, $"{++_shot:D2}-starts-endless.png"));
        Press(_window, Key.Escape);
        await Asked(Loc.Get("VbaSelf_StoppedTitle"), "it is asked whether they are to stay on");
        await Shot("starts-stopped");
        Usable("the question after one was stopped");
        Same("végtelen|", Shown("E5") + "|" + Shown("F9"), "what it did is gone, what was typed is there");
        await Answer(0);
        await Settle(100);
        Check(!Book.AreStartsOn && Shell.Toast == Loc.Get("VbaSelf_Off"), "switched off: " + Shell.Toast);
        Go("E6");
        Type("alma");
        await Settle(100);
        Same("alma|", Shown("E6") + "|" + Shown("F6"), "and nothing starts any more");
        Check(View.StartsButton.IsVisible, "the notice offers them again");
    }

    private async Task StartsEnd()
    {
        var path = await OpenStarts();
        await AgreeToStarts();
        Go("E2");
        Type("ki");
        await Until(() => Book.AreStartsPaused, "a macro has halted them");
        Same(Loc.F("VbaSelf_LeftOff", "Worksheet_Change"), Shell.Toast, "that is said");
        Type("alma");
        await Settle(100);
        Same("", Shown("F3"), "nothing starts");
        Book.VbaCommand.Execute(null);
        await Settle(200);
        Same(Loc.Get("VbaSelf_BarPaused"), Reading.StartsSay, "the page tells why");
        await Shot("starts-paused");
        Check(Reading.StartAgain.IsVisible, "and has a button for it");
        PressButton(Reading.StartAgain);
        await Settle();
        Check(!Book.AreStartsPaused && Reading.StartsSay == Loc.Get("VbaSelf_BarOn"), "they start again");
        Shell.Back();
        await Settle();
        Go("E3");
        Type("alma");
        await Settle(100);
        Same("írta: alma E4", Shown("F3"), "again with each cell");

        // Whatever comes right after the typing comes after the macro as well: putting in a row, undoing, saving.
        Go("E12");
        View.Grid.Editor.Begin("sor", enterMode: true);
        Book.InsertRowsCommand.Execute(null);
        await Settle(100);
        Same("sor|írta: sor E12", Shown("E13") + "|" + Shown("F13"), "the macro has written beside what was typed, not where the new row is");
        Go("E14");
        View.Grid.Editor.Begin("mentés", enterMode: true);
        Shell.SaveCommand.Execute(null);
        await Until(() => IsFree && !Book.Book.History.IsDirty, "saved at once");
        var saved = Matrix.Sheets.Files.XlsxReader.Read(File.ReadAllBytes(path), System.Globalization.CultureInfo.GetCultureInfo("hu-HU"));
        Same("írta: mentés E14", saved.Sheets[0].ValueAt(13, 5).Text, "what the macro makes of the last entry is in the file, too");

        // Several sheets together.
        Book.AddSheetCommand.Execute(null);
        await Settle();
        Book.Show(Book.Book.Sheets[0]);
        Book.ToggleTogether(Book.Book.Sheets[1]);
        await Settle();
        Same(Loc.Get("VbaSelf_Together"), Shell.Toast, "on several sheets at once they do not start, and that is said");
        Go("E7");
        Type("körte");
        await Settle(100);
        Same("körte|", Shown("E7") + "|" + Shown("F7"), "nothing has started");
        Book.Leave(false);
        await Settle();

        // Saving cannot be hindered, and closing neither.
        Shell.SaveCommand.Execute(null);
        await Until(() => IsFree && !Book.Book.History.IsDirty, "saved, whatever a macro says to that");
        Check(Shown("J5") == "" && Shown("J4") == "", "none of the others has run");
        Check(!Book.SheetsModule.Settings.KnownRecordings.Any(k => k.Length > 0 && Book.SelfStarts!.Digest.StartsWith(k, StringComparison.Ordinal)), "nothing of it is written into the settings");
        await NewBook();
        await Shell.OpenAsync(path);
        await Settle(300);
        Check(!Book.AreStartsOn && View.StartsButton.IsVisible && Shown("J1") == "megnyílt", "opened again, they are off");
        Go("E9");
        Type("alma");
        await Settle(100);
        Same("", Shown("F9"), "and have to be agreed to again");
        Check(!Book.Book.History.CanUndo || Book.Book.History.UndoName == "undo.type", "nothing but the typing has happened");
        Shell.UndoCommand.Execute(null);
    }

    // ---- Another workbook ----

    private MainWindow _other = null!;

    private WorkbookViewModel OtherBook => (WorkbookViewModel)_other.ViewModel.Document!;

    private string ShownThere(string cell)
    {
        Matrix.Sheets.Model.A1.TryRange(cell, out var a);
        return OtherBook.Editor.Shown(OtherBook.Book.Sheets[0], a.Row1, a.Col1);
    }

    private async Task OpenOther(string name = "Másik.xlsx", string folder = "")
    {
        var path = Path.Combine(OutDir, folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var book = Matrix.Sheets.Model.Workbook.Create(System.Globalization.CultureInfo.GetCultureInfo("hu-HU"), "Lap");
        new Matrix.Sheets.Editing.Editor(book).SetInput(book.Sheets[0], 0, 0, "titok");
        File.WriteAllBytes(path, Matrix.Sheets.Files.XlsxWriter.Write(book));
        _other = host.NewWindow();
        _other.WindowStartupLocation = WindowStartupLocation.Manual;
        (_other.Width, _other.Height) = (900, 640);
        await _other.ViewModel.OpenAsync(path);
        await Settle(300);
        Check(_other.ViewModel.FilePath == path, "the other workbook is open beside it");
    }

    private async Task CloseOther()
    {
        _other.Close();
        await Settle(60);
        _other.ViewModel.Dialog?.Choices[1].Command.Execute(null);
        await Settle(60);
        Check(!host.Windows.Contains(_other), "the other window is closed");
    }

    private async Task OthersAreLent()
    {
        await OpenStarts();
        // Not open: the same error as in Excel.
        await PressOnSheet("Nincs");
        await Answer(0);
        await Asked(Loc.Get("Macro_FailedTitle"), "a workbook that is not open");
        Check(Shell.Dialog!.Text.Contains("9", StringComparison.Ordinal), "the macro gets the error of Excel: " + Shell.Dialog.Text);
        await Answer(-1);
        await OpenOther();
        var title = Loc.F("VbaOther_Title", "Másik.xlsx");

        await PressOnSheet("Olvas");
        await Asked(Loc.Get("Macro_AskTitle"), "the macro itself first");
        await Answer(0);
        await Asked(title, "then the other workbook, by its name");
        Check(Shell.Dialog!.Text.Contains("vba-starts.xlsm", StringComparison.Ordinal) && Shell.Dialog.Text.Contains("Olvas", StringComparison.Ordinal) && Shell.Dialog.Choices.Count == 2, "who asks for it: " + Shell.Dialog.Text);
        await Shot("others-ask");
        Usable("the question about another workbook");
        await Answer(-1);
        await Until(() => Shell.Toast == Loc.Get("VbaOther_Refused"), "not given: it stops, " + Shell.Toast);
        Check(Shown("B9") == "" && !Book.Book.History.IsDirty && !_other.ViewModel.IsCovered, "nothing has happened");

        // Only for reading.
        await PressOnSheet("Olvas");
        await Asked(title, "asked again");
        await Answer(0);
        await Until(() => Shown("B9") == "titok", "it has read the cell");
        await Played();
        Check(!OtherBook.Book.History.IsDirty && !_other.ViewModel.IsCovered, "the other one is as it was, and free");
        await PressOnSheet("Olvas");
        await Played();
        Check(!Shell.HasDialog, "while both are open it is not asked again");
        await PressOnSheet("Átír");
        await Answer(0);
        await Asked(Loc.Get("Macro_FailedTitle"), "one that wants to change it is stopped");
        Check(Shell.Dialog!.Text.Contains(Loc.Get("macro.vba.onlyRead"), StringComparison.Ordinal), "and that is said: " + Shell.Dialog.Text);
        await Shot("others-only-read");
        await Answer(-1);
        Check(ShownThere("A1") == "titok" && Shown("B8") == "" && !OtherBook.Book.History.IsDirty, "in both everything is as it was");

        // For writing, too.
        await PressOnSheet("Átír");
        await Asked(title, "the choice can be made anew");
        await Answer(1);
        await Played();
        await Until(() => ShownThere("A1") == "átírta", "the other one is changed");
        Same("Másik.xlsx", Shown("B8"), "and this one");
        Check(Shell.Toast?.Contains(Loc.F("VbaOther_Also", "Másik.xlsx"), StringComparison.Ordinal) == true, "it is said here: " + Shell.Toast);
        Check(_other.ViewModel.Toast?.Contains("vba-starts.xlsm", StringComparison.Ordinal) == true, "and there: " + _other.ViewModel.Toast);
        Check(OtherBook.Book.Sheets[0].Columns.Any(c => c is { First: 0, Width: > 10 }), "the long number fits into its column: " + string.Join(", ", OtherBook.Book.Sheets[0].Columns));
        await Shot("others-changed", (FrameworkElement)_other.Content);
        _other.ViewModel.UndoCommand.Execute(null);
        await Settle();
        Check(ShownThere("A1") == "titok" && ShownThere("A2") == "" && !OtherBook.Book.History.CanUndo && Shown("B8") == "Másik.xlsx", "one step back there, and here it stays");
        Shell.UndoCommand.Execute(null);
        await Settle();
        Same("", Shown("B8"), "until it is undone here as well");

        // Covered while the macro waits; stopped from there.
        Go("B7");
        Type("áll");
        await PressOnSheet("Átír");
        await Asked(From("Átír"), "the macro waits for an answer in the middle of it");
        Check(_other.ViewModel.Cover is LentCover { StopButton.IsVisible: true } && !_other.ViewModel.SaveCommand.CanExecute(null) && !_other.ViewModel.UndoCommand.CanExecute(null), "meanwhile nothing can be done with the other one");
        await Shot("others-covered", (FrameworkElement)_other.Content);
        _other.Close();
        await Settle();
        Check(host.Windows.Contains(_other), "nor can it be closed");
        PressButton(((LentCover)_other.ViewModel.Cover!).StopButton);
        await Until(() => !_other.ViewModel.IsCovered, "but the macro can be stopped there");
        await Settle(100);
        Check(ShownThere("A1") == "titok" && Shown("B8") == "" && !Shell.HasDialog && Shell.Toast == Loc.Get("Macro_Stopped"), "and both are as they were: " + Shell.Toast);

        // Taken back on the page.
        Book.VbaCommand.Execute(null);
        await Settle(200);
        Same(Loc.F("VbaOther_Bar", "Másik.xlsx"), Reading.LentSays, "the page tells which ones may be used");
        await Shot("others-page");
        Usable("the page with a workbook that was lent");
        PressButton(Reading.TakeLent);
        await Settle();
        Check(Reading.LentSays is null, "it can be taken back");
        Shell.Back();
        await Settle();
        await PressOnSheet("Olvas");
        await Asked(title, "then it is asked again");
        await Answer(-1);

        // What starts by itself may ask as well.
        await AgreeToStarts();
        Go("E2");
        Type("másik");
        await Asked(title, "one that has started by itself asks, too");
        await Answer(0);
        await Until(() => Shown("F2") == "titok", "and reads");
        Type("másik");
        await Settle(150);
        Check(Shown("F3") == "titok" && !Shell.HasDialog, "from then on without a word");
        await CloseOther();
        Check(Book.LentNames.Count == 0, "closed, it is no longer lent");
        await OpenOther();
        Type("másik");
        await Asked(title, "opened again, it is another one");
        await Answer(-1);
        await Asked(Loc.Get("VbaSelf_StoppedTitle"), "not given: it stops");
        await Answer(-1);
        await CloseOther();
    }

    private async Task OthersAreBusy()
    {
        await OpenStarts();
        await OpenOther();
        // Sheets chosen together there.
        OtherBook.AddSheetCommand.Execute(null);
        await Settle();
        OtherBook.ToggleTogether(OtherBook.Book.Sheets[0]);
        await Settle();
        await PressOnSheet("Átír");
        if (Shell.Dialog?.Title == Loc.Get("Macro_AskTitle"))
        {
            await Answer(0);
        }
        await Asked(Loc.F("VbaOther_Title", "Másik.xlsx"), "it is asked");
        await Answer(1);
        await Asked(Loc.Get("VbaOther_BusyTitle"), "but it cannot be had now");
        await Shot("others-busy");
        await Answer(-1);
        await Settle(100);
        Check(ShownThere("A1") == "titok" && Shown("B8") == "" && !_other.ViewModel.IsCovered, "nothing has changed");
        OtherBook.Leave(false);
        await Settle();

        // What is being typed there goes in first.
        OtherBook.Show(OtherBook.Book.Sheets[0]);
        OtherBook.Place.Select(Matrix.Sheets.Model.Area.Of(0, 0));
        OtherBook.SheetView.Grid.Editor.Begin("frissen", enterMode: true);
        await PressOnSheet("Olvas");
        if (Shell.Dialog?.Title == Loc.Get("Macro_AskTitle"))
        {
            await Answer(0);
        }
        await Until(() => Shown("B9") == "frissen", "what was being typed is there: " + Shown("B9"));
        await Played();

        // Two of the same name.
        var first = _other;
        await OpenOther(folder: "masutt");
        await PressOnSheet("Olvas");
        await Asked(Loc.Get("VbaOther_TwoTitle"), "two of one name: nobody can tell which");
        await Answer(-1);
        await CloseOther();
        _other = first;
        await CloseOther();
    }

    private async Task StartsLooks()
    {
        foreach (var (theme, percent, language) in new[] { (ThemeChoice.Light, 250, "hu"), (ThemeChoice.Dark, 100, "en"), (ThemeChoice.Dark, 250, "hu"), (ThemeChoice.Neon, 175, "hu") })
        {
            host.Settings.Update(s => (s.Theme, s.TextScale) = (theme, percent / 100.0));
            Appearance.ApplyTheme(theme);
            Loc.Instance.SetLanguage(language);
            var name = $"{theme}-{percent}".ToLowerInvariant();
            await OpenStarts();
            await Shot("starts-notice-" + name);
            PressButton(View.StartsButton);
            await Asked(Loc.Get("VbaSelf_Title"), "asked, " + name);
            await Shot("starts-ask-" + name);
            ((ScrollViewer)_window.FindName("DialogScroll")).ScrollToEnd();
            await Shot("starts-ask-end-" + name);
            await Answer(0);
            await Settle(200);
            Book.VbaCommand.Execute(null);
            await Settle(300);
            Shell.ShowToast("");
            await Shot("starts-page-" + name);
            Whole(Reading, "the page with macros that are switched on, " + name);
            Shell.Back();
            await Settle();
        }
        host.Settings.Update(s => (s.Theme, s.TextScale) = (ThemeChoice.Light, 1.0));
        Appearance.ApplyTheme(ThemeChoice.Light);
        Loc.Instance.SetLanguage("hu");
    }
}
