// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO;
using System.Windows.Controls;
using System.Windows.Input;
using Matrix.Common.Ooxml;
using Matrix.Common.Settings;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI;
using Matrix.Sheets.UI.Panels;
using Matrix.Sheets.UI.Writing;

namespace Matrix.App;

/// <summary>Running the macros of Excel: only after the user has agreed, and never by themselves.</summary>
internal sealed partial class UiTest
{
    private async Task ExcelMacrosRun()
    {
        await Part("asked, run and undone", VbaIsAsked);
        await Part("what a macro asks", VbaAsks);
        await Part("what cannot be run, or goes wrong", VbaCannot);
        await Part("looks of running", VbaRunLooks);
    }

    private PictureInfo MacroButton(string text) => Book.PicturesOf(Sheet).First(p => p.ButtonText == text);

    private TextBox AnswerField => (TextBox)_window.FindName("DialogField");

    private Button StopMacro => (Button)_window.FindName("DialogStop");

    private async Task PressOnSheet(string button)
    {
        var at = MiddleOf(MacroButton(button));
        View.Grid.Press(at, false, 1, ModifierKeys.None);
        View.Grid.Release(at);
        await Settle(150);
    }

    /// <summary>A question is up, asked by the program or by a macro.</summary>
    private async Task Asked(string title, string what)
    {
        await Until(() => Shell.Dialog?.Title == title, $"{what}: {Shell.Dialog?.Title} {Shell.Dialog?.Text}");
        await Settle();
    }

    private static string From(string macro) => Loc.F("Vba_From", macro);

    private async Task VbaIsAsked()
    {
        var path = await OpenVba("vba-run.xlsm");
        byte[] Part(string file) => OoxmlPackage.Read(File.ReadAllBytes(file)).Bytes("xl/vbaProject.bin") ?? [];
        var before = Part(path);
        Check(Shown("G1") == "" && Shown("G2") == "" && !Book.Book.History.IsDirty, "opening the file has started nothing");
        Same("Összesítés,Levél küldése,Régi gomb,Áremelés", string.Join(',', Book.PicturesOf(Sheet).Where(p => p.IsButton).Select(p => p.ButtonText)), "the buttons of the file can be pressed");
        Check(Dots(System.Windows.Media.Color.FromRgb(0x1F, 0x5C, 0x99)) > 3000, "and are seen");
        await Shot("vbarun-sheet");

        // Not wanted.
        await PressOnSheet("Összesítés");
        await Asked(Loc.Get("Macro_AskTitle"), "a button asks first");
        Check(Shell.Dialog!.Text.Contains("„Összesít”", StringComparison.Ordinal) && Shell.Dialog.Text.Contains(Loc.Get("Vba_AskEvents"), StringComparison.Ordinal) && !Shell.Dialog.Text.Contains(Loc.Get("Vba_AskAlarm"), StringComparison.Ordinal), "with its name, and what Excel would do besides");
        await Shot("vbarun-ask");
        Usable("the question before a macro runs");
        Press(_window, Key.Escape);
        await Settle();
        Check(!Shell.HasDialog && Shown("A5") == "" && !Book.Book.History.IsDirty, "closed: nothing has happened");

        // Looked at first, and run from there.
        await PressOnSheet("Összesítés");
        await Answer(1);
        await Settle(200);
        Check(Shell.Page is VbaPage && Reading.Shown?.Name == "Feladatok" && ((VbaItem)Reading.List.SelectedItem).Name == "Összesít" && LineOf(VbaText.SelectionStart) == "3", "its text is shown: " + LineOf(VbaText.SelectionStart));
        Same(Loc.Get("Vba_CanRun"), Reading.RunSays, "it can be run from here");
        Check(Reading.RunIt.IsVisible && !Reading.Why.IsVisible && !Reading.TakeBack.IsVisible, "with a button");
        await Shot("vbarun-page");
        Usable("the page with macros that can run");
        PressButton(Reading.RunIt);
        await Asked(Loc.Get("Macro_AskTitle"), "asked again");
        Check(Shell.Dialog!.Choices.Count == 1, "it is seen already");
        await Answer(0);
        await Asked(From("Összesít"), "the macro speaks");
        Same("Kész\n\nÖsszesen: 13500 Ft", Shell.Dialog!.Text, "with its own words");
        Check(Shell.IsDocumentShown && Shown("C5") != "" && StopMacro.IsVisible && !AnswerField.IsVisible, "over the sheet, which shows what is done so far");
        await Shot("vbarun-message");
        Check(!Shell.UndoCommand.CanExecute(null) || !Book.Book.History.CanUndo, "nothing can be undone meanwhile");
        await Answer(-1);
        await Until(() => Shell.Toast?.StartsWith("„Összesít” lefutott.", StringComparison.Ordinal) == true, "it has come to its end: " + Shell.Toast);
        Same("Összesen|13500", Shown("A5") + "|" + Shown("C5"), "the sum is there");
        Check(Shown("G1") == "" && Shown("G2") == "", "what has changed has not started another macro");
        await Shot("vbarun-done");
        Shell.UndoCommand.Execute(null);
        await Settle();
        Check(Shown("A5") == "" && Shown("C5") == "" && !Book.Book.History.CanUndo, "one step back, and everything is as it was");
        Shell.RedoCommand.Execute(null);
        Same("13500", Shown("C5"), "and forward again");
        Shell.UndoCommand.Execute(null);

        // From now on it is known. What is being typed goes in first, a cut range waits, a panel is open.
        Book.RecordingsCommand.Execute(null);
        await Settle();
        Go("A2:C2");
        Book.CutCommand.Execute(null);
        Go("C2");
        View.Grid.Editor.Begin("5000", enterMode: true);
        await PressOnSheet("Összesítés");
        await Asked(From("Összesít"), "it runs without being asked about");
        Check(Shell.Dialog!.Text.EndsWith("Összesen: 14500 Ft", StringComparison.Ordinal), "with what was just being typed: " + Shell.Dialog.Text);
        await Answer(-1);
        await Played();
        Check(Book.Panel is RecordingsPanel && Shown("C5") == "14500", "the panel stays open");
        Check(Book.CopiedArea is null && Shown("A2") == "január", "what had been cut is not left lying about, and still where it was");
        Shell.UndoCommand.Execute(null);
        Shell.UndoCommand.Execute(null);
        await Settle();
        Check(Shown("C5") == "" && Shown("C2") == "4000" && Shown("A2") == "január", "undone, with what was typed");
        Book.ClosePanel();

        // The permission is taken back.
        Book.VbaCommand.Execute(null);
        await Settle(200);
        await Choose("Összesít");
        Same(Loc.Get("Vba_Allowed"), Reading.RunSays, "the page tells that it is allowed");
        await Choose("Elromlik");
        Same(Loc.Get("Vba_CanRun"), Reading.RunSays, "but only this one");
        await Choose("Összesít");
        await Shot("vbarun-allowed");
        var known = Book.SheetsModule.Settings.KnownRecordings.Count;
        PressButton(Reading.TakeBack);
        await Settle();
        Check(Reading.RunSays == Loc.Get("Vba_CanRun") && Shell.Toast == Loc.Get("Vba_Forgotten") && Book.SheetsModule.Settings.KnownRecordings.Count == known - 1, "it is taken back");
        Check(Reading.Press(Key.F5, ModifierKeys.None), "F5 runs it as well");
        await Asked(Loc.Get("Macro_AskTitle"), "and it is asked again");
        await Answer(0);
        await Asked(From("Összesít"), "agreed to");
        await Answer(-1);
        await Played();
        Shell.SaveCommand.Execute(null);
        await Until(() => IsFree && !Book.Book.History.IsDirty, "saved");
        Check(before.Length > 0 && before.AsSpan().SequenceEqual(Part(path)), "the macros are in the file byte for byte");
    }

    private async Task VbaAsks()
    {
        await OpenVba("vba-run.xlsm");
        // A button as Excel itself makes them.
        await PressOnSheet("Áremelés");
        await Answer(0);
        await Asked(From("Áremelés"), "it asks for a number");
        Check(AnswerField.IsVisible && AnswerField.Text == "10" && AnswerField.SelectedText == "10" && AnswerField.IsKeyboardFocused | !_window.IsActive, "with what is usual in the field: " + AnswerField.Text);
        await Shot("vbarun-input");
        Usable("the question of a macro");
        AnswerField.Text = "sok";
        Press(AnswerField, Key.Enter);
        await Asked(From("Áremelés"), "asked once more");
        Check(AnswerField.Text == "sok" && Shell.Dialog!.Wrong == Loc.Get("Vba_NumberNeeded"), "a number is needed, and what was typed is still there");
        await Shot("vbarun-input-wrong");
        AnswerField.Text = "20";
        Press(AnswerField, Key.Enter);
        await Until(() => Shell.Dialog?.Text.Contains("Biztosan emeljem 20%-kal?", StringComparison.Ordinal) == true, "then it asks whether it is meant: " + Shell.Dialog?.Text);
        await Settle();
        Same("Igen,Nem", string.Join(',', Shell.Dialog!.Choices.Select(c => c.Text)), "yes or no");
        Check(!Shell.Dialog.CanClose && Shell.Dialog.Usual == 1, "one of them has to be chosen");
        Press(_window, Key.Escape);
        await Settle();
        Check(Shell.HasDialog, "Esc is no answer to that");
        await Shot("vbarun-yesno");
        await Answer(0);
        await Played();
        Same("Emelés|Kész|B2:C3", $"{Sheet.Name}|{Shown("A1")}|{A1.Range(Book.Place.Area)}", "the user is where the macro has gone");
        Same("4800", Book.Editor.Shown(Book.Book.Sheets[0], 1, 2), "and the prices are higher");
        await Shot("vbarun-new-sheet");
        Shell.UndoCommand.Execute(null);
        await Settle();
        Check(Book.Book.Sheets.Count == 1 && Shown("C2") == "4000" && !Book.Book.History.CanUndo, "one step back: the new sheet is gone as well");

        // Cancelled, answered with no, stopped.
        await PressOnSheet("Áremelés");
        await Asked(From("Áremelés"), "again");
        Press(AnswerField, Key.Escape);
        await Played();
        Check(!Shell.HasDialog && !Book.Book.History.CanUndo && Shell.Toast == Loc.F("Macro_Nothing", "Áremelés"), "cancelled as the macro understands it: " + Shell.Toast);
        await PressOnSheet("Áremelés");
        await Asked(From("Áremelés"), "and again");
        PressButton(StopMacro);
        await Played();
        Check(!Shell.HasDialog && !Book.Book.History.CanUndo && Shell.Toast == Loc.Get("Macro_Stopped"), "stopped from the question: " + Shell.Toast);
        await PressOnSheet("Összesítés");
        await Asked(From("Összesít"), "this one has done something already");
        Check(Shown("A5") == "Összesen", "it is seen");
        PressButton(StopMacro);
        await Played();
        Check(Shown("A5") == "" && Shown("C5") == "" && !Book.Book.History.CanUndo && Shell.Toast == Loc.Get("Macro_Stopped"), "stopped, it is all taken back");
    }

    private async Task VbaCannot()
    {
        await OpenVba("vba-run.xlsm");
        await PressOnSheet("Levél küldése");
        await Asked(Loc.Get("Vba_CannotTitle"), "one that reaches out is not even asked about");
        Check(Shell.Dialog!.Text.StartsWith("47. sor:", StringComparison.Ordinal) && Shell.Dialog.Text.Contains("CreateObject", StringComparison.Ordinal) && Shown("A1") == "Hónap", "it says where and why: " + Shell.Dialog.Text);
        await Shot("vbarun-cannot");
        await Answer(0);
        await Settle(200);
        Check(Shell.Page is VbaPage && VbaText.SelectedText.Contains("CreateObject", StringComparison.Ordinal), "the place is shown: " + VbaText.SelectedText);
        Check(Reading.RunSays?.StartsWith("Itt nem futtatható. 47. sor:", StringComparison.Ordinal) == true && !Reading.RunIt.IsVisible && Reading.Why.IsVisible, "and the page says it too: " + Reading.RunSays);
        await Shot("vbarun-cannot-page");
        await Choose("Levél");
        PressButton(Reading.Why);
        await Settle();
        Check(VbaText.SelectedText.Contains("CreateObject", StringComparison.Ordinal) && ((VbaItem)Reading.List.SelectedItem).Name == "Levél", "from there as well");
        Check(Reading.Press(Key.F5, ModifierKeys.None) && !Shell.HasDialog, "F5 does nothing with it");
        await Choose("Duplája");
        Check(Reading.RunSays == Loc.Get("Vba_OnlyUsed") && !Reading.RunIt.IsVisible && !Reading.Why.IsVisible, "a function is no macro: " + Reading.RunSays);
        await Choose("Workbook_Open");
        Check(Reading.RunIt.IsVisible, "one that Excel would start by itself waits to be pressed here");
        await Choose("Feladatok");
        Check(Reading.RunSays is null, "a module is no macro");
        await Choose("Áttekintés");
        Check(Reading.RunSays is null, "nor is the overview");
        Shell.Back();
        await Settle();
        await PressOnSheet("Régi gomb");
        await Asked(Loc.Get("Vba_GoneTitle"), "a button whose macro is not there");
        await Answer(-1);

        // It goes wrong on its way.
        Book.VbaCommand.Execute(null);
        await Settle(200);
        await Choose("Elromlik");
        PressButton(Reading.RunIt);
        await Answer(0);
        await Asked(Loc.Get("Macro_FailedTitle"), "it is told what went wrong");
        Check(Shell.Dialog!.Text.StartsWith("35. sor:", StringComparison.Ordinal) && Shown("A1") == "Hónap" && !Book.Book.History.CanUndo, "where, and that all is as before: " + Shell.Dialog.Text);
        await Shot("vbarun-failed");
        await Answer(0);
        await Settle(200);
        Check(Shell.Page is VbaPage && VbaText.SelectedText.Contains("Nincs ilyen", StringComparison.Ordinal), "the line is shown: " + VbaText.SelectedText);

        // One that never ends.
        await Choose("Végtelen");
        PressButton(Reading.RunIt);
        await Asked(Loc.Get("Macro_AskTitle"), "asked about");
        // Without waiting for the window to have nothing to do: it always has, until this one is stopped.
        Shell.Dialog!.Choices[0].Command.Execute(null);
        await Until(() => Shell.IsBusy && Shell.Busy!.Contains("Számolok, türelem…", StringComparison.Ordinal), "it is busy, with its own words: " + Shell.Busy);
        Check(Shell.CanStop && Shown("E1") != "", "it can be stopped");
        await Task.Delay(400);
        SavePng(Seen((System.Windows.FrameworkElement?)null), Path.Combine(OutDir, $"{++_shot:D2}-vbarun-busy.png"));
        Press(_window, Key.Escape);
        await Played();
        Check(Shown("E1") == "" && !Book.Book.History.CanUndo && Shell.Toast == Loc.Get("Macro_Stopped"), "stopped, all is as before: " + Shell.Toast);

        // While everything is being recorded none is run.
        Book.RecordCommand.Execute(null);
        await PressOnSheet("Összesítés");
        Check(!Shell.HasDialog && Shell.Toast == Loc.Get("Macro_WhileRecording"), "not while recording: " + Shell.Toast);
        Book.DropRecordingCommand.Execute(null);
        await Settle();
        if (Shell.HasDialog)
        {
            await Answer(0);
        }
        // A suspicious file says so once more.
        await OpenVba("vba-alarm.xlsm");
        Book.VbaCommand.Execute(null);
        await Settle(200);
        await Choose("Takarít");
        Check(Reading.RunSays?.Contains("Kill", StringComparison.Ordinal) == true && !Reading.RunIt.IsVisible, "deleting files: " + Reading.RunSays);
        await Choose("Indul");
        Check(Reading.RunSays?.Contains("Shell", StringComparison.Ordinal) == true && !Reading.RunIt.IsVisible, "starting a program: " + Reading.RunSays);
        Shell.Back();
    }

    private async Task VbaRunLooks()
    {
        await OpenVba("vba-run.xlsm");
        Book.CloseNoticeCommand.Execute(null);
        foreach (var (theme, percent, language) in new[] { (ThemeChoice.Light, 100, "en"), (ThemeChoice.Light, 250, "hu"), (ThemeChoice.Dark, 100, "hu"), (ThemeChoice.Dark, 250, "en"), (ThemeChoice.Neon, 100, "hu"), (ThemeChoice.Neon, 175, "hu") })
        {
            host.Settings.Update(s => (s.Theme, s.TextScale) = (theme, percent / 100.0));
            Appearance.ApplyTheme(theme);
            Loc.Instance.SetLanguage(language);
            var name = $"{theme}-{percent}".ToLowerInvariant();
            // What was told last would cover what is to be seen.
            Shell.ShowToast("");
            await Settle(250);
            await Shot("vbarun-sheet-" + name);
            Book.VbaCommand.Execute(null);
            await Settle(300);
            await Choose("Összesít");
            Check(Reading.RunIt.IsVisible && Reading.Editor.ActualHeight > 90, $"the text has room beside the button, {name}: {Reading.Editor.ActualHeight:0}");
            await Shot("vbarun-page-" + name);
            Whole(Reading, "a macro that can be run, " + name);
            await Choose("Levél");
            Check(Reading.Why.IsVisible && Reading.Editor.ActualHeight > 90, $"and beside the reason, {name}: {Reading.Editor.ActualHeight:0}");
            await Shot("vbarun-barred-" + name);
            Whole(Reading, "one that cannot, " + name);
            if (percent == 250)
            {
                PressButton(Reading.Why);
                await Asked(Loc.Get("Vba_CannotTitle"), "without room for it the reason is told in full, " + name);
                await Shot("vbarun-why-" + name);
                await Answer(0);
                Check(Shell.Page is VbaPage && VbaText.SelectedText.Contains("CreateObject", StringComparison.Ordinal), "and the line is shown then: " + VbaText.SelectedText);
                Shell.Back();
                Check(Shell.IsDocumentShown, "on the same page: one step back leads to the sheet");
                Book.VbaCommand.Execute(null);
                await Settle(200);
            }
            await Choose("Áremelés");
            PressButton(Reading.RunIt);
            if (Shell.Dialog is null || Shell.Dialog.Title == Loc.Get("Macro_AskTitle"))
            {
                await Settle();
                await Shot("vbarun-ask-" + name);
                var scroll = (ScrollViewer)_window.FindName("DialogScroll");
                Check(scroll.VerticalOffset == 0 && scroll.IsFocused == scroll.ScrollableHeight > 0, $"it is read from its beginning, {name}: {scroll.VerticalOffset:0} of {scroll.ScrollableHeight:0}");
                if (Shell.Dialog?.Title == Loc.Get("Macro_AskTitle"))
                {
                    await Answer(0);
                }
            }
            await Asked(From("Áremelés"), "asked, " + name);
            AnswerField.Text = "x";
            Press(AnswerField, Key.Enter);
            await Until(() => Shell.Dialog?.Wrong is not null, "wrong, " + name);
            await Shot("vbarun-input-" + name);
            Whole(_window, "the question, " + name);
            Check(AnswerField.ActualWidth > 150 && StopMacro.IsVisible, $"the field has room, {name}: {AnswerField.ActualWidth:0}");
            PressButton(StopMacro);
            await Played();
            if (Shell.Page is VbaPage)
            {
                Shell.Back();
            }
            // Asked about once more the next time.
            Book.SheetsModule.ChangeSettings(s => s.KnownRecordings.Clear());
            await Settle();
        }
        Loc.Instance.SetLanguage("hu");
        host.Settings.Update(s => (s.Theme, s.TextScale) = (ThemeChoice.Light, 1));
        Appearance.ApplyTheme(ThemeChoice.Light);
        await Settle(200);
    }
}
