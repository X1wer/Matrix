// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Matrix.Sheets.Files;
using Matrix.Sheets.UI;
using Matrix.Sheets.UI.Panels;
using Matrix.Sheets.UI.Writing;
using Matrix.Shell;

namespace Matrix.App;

/// <summary>
/// Macros that start by themselves, and those that use another window's workbook, at the worst moments: in the middle of typing, before saving, while Windows is being shut down, with a form in
/// front, and with macros that take their time. All of it went wrong once.
/// </summary>
internal sealed partial class UiTest
{
    private async Task StartsAtWorst()
    {
        await Part("saving, closing and printing right after typing", StartsBeforeSaving);
        await Part("commands right after typing", StartsBeforeCommands);
        await Part("many cells at once", StartsForMany);
        await Part("while Windows is being shut down", StartsAtShutdown);
        await Part("recording, sheets, forms", StartsElsewhere);
        await Part("a window of a macro that is stopped", StartsWithWindow);
    }

    private async Task LendingAtWorst()
    {
        await Part("somebody is typing there", LentWhileTyping);
        await Part("a file is being chosen there", LentWhilePicking);
        await Part("a page is in front there", LentBehindPage);
        await Part("commands there, and what cannot be had", LentCommands);
        await Part("somebody works there between two macros of a series", LentBetween);
    }

    private async Task<string> OpenCorners()
    {
        var path = await OpenVba("vba-corners.xlsm");
        Book.StartsCommand.Execute(null);
        await Asked(Loc.Get("VbaSelf_Title"), "asked whether they may start");
        await Answer(0);
        await Settle(200);
        Check(Book.AreStartsOn, "they are on");
        Shell.ShowToast("");
        return path;
    }

    /// <summary>Typed into a cell, and not finished.</summary>
    private void Begin(string cell, string text)
    {
        Go(cell);
        View.Grid.Editor.Begin(text, enterMode: true);
    }

    private string InFile(string path, int row, int col) => XlsxReader.Read(File.ReadAllBytes(path), Book.Book.Culture).Sheets[0].ValueAt(row, col) is { IsText: true, Text: var text } ? text : "";

    private async Task StartsBeforeSaving()
    {
        var path = await OpenCorners();
        // The macro takes 0.4 seconds.
        Begin("E2", "lassú");
        Shell.SaveCommand.Execute(null);
        await Until(() => IsFree && !Book.Book.History.IsDirty, "saved by the one press");
        Same("lassú|kész", InFile(path, 1, 4) + "|" + InFile(path, 1, 5), "with what the macro has made of the last entry");
        // One that asks something first.
        Begin("E3", "kérdez");
        Shell.SaveCommand.Execute(null);
        await Asked(From("Worksheet_Change"), "the macro asks");
        AnswerField.Text = "17";
        await Answer(0);
        await Until(() => IsFree && !Book.Book.History.IsDirty, "answered, and saved");
        Same("17", XlsxReader.Read(File.ReadAllBytes(path), Book.Book.Culture).Sheets[0].ValueAt(2, 5).ToString(), "with the answer");
        // One that is stopped: saving goes on.
        Begin("E4", "végtelen");
        Shell.SaveCommand.Execute(null);
        await Until(() => Shell.IsBusy && Shell.CanStop, "one without an end");
        Press(_window, Key.Escape);
        await Asked(Loc.Get("VbaSelf_StoppedTitle"), "stopped");
        await Answer(-1);
        await Until(() => IsFree && !Book.Book.History.IsDirty, "and what was typed is saved all the same");
        Same("végtelen|", InFile(path, 3, 4) + "|" + InFile(path, 3, 5), "without what the macro had done");

        Begin("E5", "lassú");
        _window.Close();
        await Until(() => Shell.Dialog?.Title == Loc.Get("Close_Title"), "closing asks about the last entry");
        Same("kész", Shown("F5"), "after the macro");
        await Answer(-1);
        Begin("E6", "lassú");
        Shell.PrintCommand.Execute(null);
        await Until(() => !Shell.IsDocumentShown, "printing shows its page");
        Same("kész", Shown("F6"), "after the macro as well");
        Shell.Home();
        await Settle();

        // The menu is in front: nothing is said to be wrong.
        Begin("E7", "alma");
        Shell.MenuCommand.Execute(null);
        await Settle(200);
        Shell.SaveCommand.Execute(null);
        await Until(() => IsFree && !Book.Book.History.IsDirty, "saved from the menu");
        Check(Shell.Toast != Loc.Get("Finish_First") && InFile(path, 6, 5) == "írta: alma", "nothing is said to be wrong: " + Shell.Toast);
        Shell.Home();
    }

    private async Task StartsBeforeCommands()
    {
        await OpenCorners();
        var wrong = 0;
        for (var i = 0; i < 8; i++)
        {
            Begin("E12", "sor" + i);
            Book.InsertRowsCommand.Execute(null);
            await Settle(100);
            wrong += Shown("E13") == "sor" + i && Shown("F13") == "írta: sor" + i ? 0 : 1;
            Go("E20");
            Type("egy" + i);
            View.Grid.Editor.Begin("két" + i, enterMode: true);
            await Task.Delay(60);
            Book.InsertRowsCommand.Execute(null);
            await Settle(100);
            wrong += Shown("F20") == "írta: egy" + i && Shown("F22") == "írta: két" + i ? 0 : 1;
        }
        Check(wrong == 0, $"a row that is put in right after typing: the macro has worked beside what was typed each time ({wrong} went wrong)");
        Begin("E2", "lassú");
        Book.InsertRowsCommand.Execute(null);
        await Until(() => Shown("E3") == "lassú", "with a slow macro the command follows by itself");
        Same("kész", Shown("F3"), "and the macro was first");
        Begin("E16", "kérdez");
        Book.InsertRowsCommand.Execute(null);
        await Asked(From("Worksheet_Change"), "one that asks something");
        Same("kérdez", Shown("E16"), "nothing is put in before it is answered");
        AnswerField.Text = "5";
        await Answer(0);
        await Until(() => Shown("E17") == "kérdez", "then the row comes by itself");
        Same("5", Shown("F17"), "and the answer is where it belongs");

        // Right after a save, when it is only waiting for its turn.
        Begin("E10", "első");
        Shell.SaveCommand.Execute(null);
        while (Shell.IsBusy)
        {
            await Dispatcher.Yield(DispatcherPriority.Background);
        }
        Go("E12");
        await Until(() => View.Grid.Editor.Session is not null || !Shell.IsBusy && View.Grid.Editor.Begin("sor", enterMode: true), "typing goes on");
        await Task.Delay(300);
        await Until(() => !Shell.IsBusy, "nothing else is going on");
        Check(View.Grid.Editor.Session is not null, "what is typed is still there");
        Book.InsertRowsCommand.Execute(null);
        await Until(() => Shown("E13") == "sor", "the row is there");
        await Settle(100);
        Same("sor|írta: sor", Shown("E13") + "|" + Shown("F13"), "also right after a save");

        // Undone before it has started: then it does not.
        await Until(() => IsFree, "free");
        Begin("E90", "lassú");
        Shell.UndoCommand.Execute(null);
        await Settle(700);
        Same("|", Shown("E90") + "|" + Shown("F90"), "undoing takes back the entry, and nothing starts because of it");

        // Quick typing goes on: nothing is said in the first second, and no key is lost.
        var busy = false;
        void Watch(object? s, System.ComponentModel.PropertyChangedEventArgs e) => busy |= e.PropertyName == nameof(ShellViewModel.IsBusy) && Shell.IsBusy;
        Shell.PropertyChanged += Watch;
        Go("E30");
        Type("lassú");
        await Settle(600);
        Shell.PropertyChanged -= Watch;
        Check(Shown("F30") == "kész" && (!busy || WorkbookViewModel.AlwaysAside), "a macro of 0.4 seconds shuts the window for nobody");
    }

    private async Task StartsForMany()
    {
        await OpenCorners();
        const int N = 300;
        Book.StopStarts();
        Book.Do(() => Book.Editor.SetInputs(Sheet, [new Matrix.Sheets.Model.Area(1, 4, N, 4)], new Matrix.Sheets.Model.CellPos(1, 4), "húszas"));
        await Settle(100);
        Book.StartsCommand.Execute(null);
        await Answer(0);
        await Settle(200);
        Go("A1");
        Book.FindCommand.Execute(null);
        await Settle(200);
        var find = (FindPanel)Book.Panel!;
        (find.Text, find.With) = ("húszas", "húsz");
        await Settle(200);
        var (longest, last, said) = (TimeSpan.Zero, System.Diagnostics.Stopwatch.StartNew(), new HashSet<string>());
        var timer = new DispatcherTimer(DispatcherPriority.Send) { Interval = TimeSpan.FromMilliseconds(20) };
        timer.Tick += (_, _) =>
        {
            longest = last.Elapsed > longest ? last.Elapsed : longest;
            last.Restart();
            said.Add(Shell.Busy ?? "");
        };
        timer.Start();
        find.ReplaceAllCommand.Execute(null);
        // Three hundred of them take their time, the more so when the window is drawn after each.
        for (var i = 0; i < 1200 && (Shown($"F{N + 1}") != "kész" || Shell.IsBusy); i++)
        {
            await Task.Delay(50);
        }
        Check(Shown($"F{N + 1}") == "kész" && !Shell.IsBusy, "a macro has run for each of them");
        timer.Stop();
        Check(longest.TotalSeconds < 2 && said.Any(s => s.Contains($"/ {N}", StringComparison.Ordinal)), $"the window goes on, and tells how far it is: {longest.TotalSeconds:0.0} s, {said.Count} words");
        await Settle(100);
        Shell.UndoCommand.Execute(null);
        await Settle(100);
        Same("húsz|", Shown("E2") + "|" + Shown("F2") + Shown($"F{N + 1}"), "what all of them have done is one step");
        Shell.UndoCommand.Execute(null);
        await Settle(100);
        Same("húszas|húszas", Shown("E2") + "|" + Shown($"E{N + 1}"), "and so is the replacing");
        // Stopped in the middle of it: all of it is taken back.
        find.ReplaceAllCommand.Execute(null);
        await Until(() => Shell.IsBusy && Shell.CanStop && Shown("F30") == "kész", "it can be stopped on the way");
        Press(_window, Key.Escape);
        await Asked(Loc.Get("VbaSelf_StoppedTitle"), "and that is said");
        Same("húsz||", Shown("E2") + "|" + Shown("F2") + "|" + Shown("F30"), "nothing of the macros is left, the replacing is");
        await Answer(-1);
        Book.ClosePanel();
    }

    private async Task StartsAtShutdown()
    {
        foreach (var typed in new[] { "kérdez", "lassú", "alma" })
        {
            await OpenCorners();
            Shell.Keep(aside: false);
            string[] Kept() => Directory.Exists(host.Paths.RecoveryDir) ? Directory.GetFiles(host.Paths.RecoveryDir, "*.xls?") : [];
            foreach (var f in Kept())
            {
                File.Delete(f);
            }
            Go("A20");
            Type("fontos munka");
            await Settle(100);
            Begin("E2", typed);
            var args = (SessionEndingCancelEventArgs)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(SessionEndingCancelEventArgs));
            typeof(Application).GetMethod("OnSessionEnding", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(Application.Current, [args]);
            Check(Kept().Any(k => InFile(k, 19, 0) == "fontos munka" && InFile(k, 1, 4) == typed), $"“{typed}”: the unsaved work is kept for the next start, with the last entry");
            await Settle(700);
            if (Shell.HasDialog)
            {
                await Answer(-1);
            }
            await Settle(100);
        }
    }

    private async Task StartsElsewhere()
    {
        await OpenCorners();
        // While everything is recorded.
        var errors = host.UnexpectedErrors;
        Book.RecordCommand.Execute(null);
        await Settle();
        Check(Book.IsRecording && Shell.Toast == Loc.Get("VbaSelf_Recording"), "while recording none starts, and that is said: " + Shell.Toast);
        Go("E2");
        Type("alma");
        Type("körte");
        await Settle(200);
        Same("alma||0", Shown("E2") + "|" + Shown("F2") + "|" + (host.UnexpectedErrors - errors), "typed, and nothing has started, nor gone wrong");
        Book.DropRecordingCommand.Execute(null);
        await Settle();
        if (Shell.HasDialog)
        {
            await Answer(0);
        }
        await Until(() => !Book.IsRecording, "the recording is over");
        Go("E4");
        Type("alma");
        await Settle(150);
        Same("írta: alma", Shown("F4"), "then they start again");

        // The entry ends with a click on another sheet.
        Book.AddSheetCommand.Execute(null);
        await Settle();
        Book.Show(Book.Book.Sheets[0]);
        await Settle();
        Begin("E2", "lap");
        View.PressTab(Book.Book.Sheets[1], ModifierKeys.None);
        await Settle(200);
        Same("ide|", Book.Editor.Shown(Book.Book.Sheets[0], 29, 6) + "|" + Book.Editor.Shown(Book.Book.Sheets[1], 29, 6), "the active sheet is the one that was typed into");
        Check(Book.Sheet == Book.Book.Sheets[1], "and then the other one is shown");
        Book.Show(Book.Book.Sheets[0]);

        // The form: a macro takes the row away, or writes into it.
        Go("A41");
        Book.FormCommand.Execute(null);
        await Until(() => Shell.Page is Matrix.Shell.Forms.RecordPage, "the form is open");
        await Settle(200);
        Same("Anna", Field("Név").Box.Text, "Anna is shown");
        FillIn("Állapot", "alma");
        await Settle(200);
        Same("írta: alma|írta: alma", Shown("F41") + "|" + Field("Megjegyzés").Box.Text, "the form shows what the macro has written");
        FillIn("Állapot", "végére");
        await Settle(200);
        Same("Anna|Anna", Shown("A44") + "|" + Field("Név").Box.Text, "it follows the record to another place");
        FillIn("Megjegyzés", "fizetett");
        await Settle(200);
        Same("fizetett", Shown("F44"), "and what is typed gets into it there");
        FillIn("Állapot", "töröl");
        await Settle(200);
        Check(Shell.Toast == Loc.Get("VbaSelf_OtherRecord") && Field("Név").Box.Text is not "Anna" and var other && other == Shown($"A{41 + Form.Session.Record}"), "where it is gone another one is shown, and that is said: " + Field("Név").Box.Text);
        Shell.Home();
        await Settle();
    }

    private async Task StartsWithWindow()
    {
        await OpenVba("vba-corners-form.xlsm");
        Book.StartsCommand.Execute(null);
        await Asked(Loc.Get("VbaSelf_Title"), "asked");
        Check(Shell.Dialog!.Text.Contains(Loc.Get("VbaForm_Ask"), StringComparison.Ordinal), "with a word about its window");
        Shell.Dialog.Choices[0].Command.Execute(null);
        await Until(() => Shell.IsCovered && Stage.Shown is { ActualWidth: > 0 }, "its window is open");
        await Settle(150);
        On<Button>("ok").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        await Settle(200);
        Stage.Stop();
        await Asked(Loc.Get("VbaSelf_StoppedTitle"), "stopped");
        Check(Shown("A1") == "rögzítve" && Shell.Dialog!.Text.Contains(Loc.Get("VbaSelf_Kept"), StringComparison.Ordinal), "what was done on the window has stayed, and it says so: " + Shell.Dialog?.Text);
        await Answer(-1);
    }

    // ---- The other window ----

    /// <summary>The macros of this workbook get the other one, for reading or for writing as well.</summary>
    private async Task Lend(int how)
    {
        await Pressed("Olvas");
        await Asked(Loc.F("VbaOther_Title", "Másik.xlsx"), "asked for the other workbook");
        await Answer(how);
        await Played();
    }

    /// <summary>A button of a macro; what is asked before its first run is agreed to.</summary>
    private async Task Pressed(string button)
    {
        await PressOnSheet(button);
        if (Shell.Dialog?.Title == Loc.Get("Macro_AskTitle"))
        {
            Shell.Dialog.Choices[0].Command.Execute(null);
            await Dispatcher.Yield(DispatcherPriority.Background);
        }
    }

    private async Task LentWhileTyping()
    {
        await OpenCorners();
        await OpenOther();
        await Lend(1);
        OtherBook.Place.Select(Matrix.Sheets.Model.Area.Of(4, 0));
        await Pressed("Később");
        await Until(() => Shell.IsBusy, "the macro is at work here");
        // Meanwhile somebody types a number in the other window.
        OtherBook.SheetView.Grid.Editor.Begin("12", enterMode: true);
        _other.ViewModel.LastInput = DateTime.UtcNow;
        await Until(() => Shell.Busy?.Contains(Loc.F("VbaOther_Waits", "Másik.xlsx"), StringComparison.Ordinal) == true, "it waits until that is finished: " + Shell.Busy);
        Check(!_other.ViewModel.IsCovered && OtherBook.SheetView.Grid.Editor.Session is not null && ShownThere("A5") == "", "nothing is taken out of their hands");
        OtherBook.SheetView.Grid.Editor.Box.Text += "34";
        OtherBook.SheetView.Grid.Editor.OnKey(Key.Enter, ModifierKeys.None);
        _other.ViewModel.LastInput = DateTime.UtcNow;
        await Until(() => _other.ViewModel.IsCovered, "then it goes on");
        Same("1234", ShownThere("A5"), "with the whole number");
        // Keys that were meant for the sheet put an end to nothing.
        foreach (var key in new[] { Key.D3, Key.Enter, Key.Space, Key.Escape })
        {
            Press(FocusManager.GetFocusedElement(_other) as UIElement ?? OtherBook.SheetView.Grid, key);
        }
        await Until(() => !Shell.IsBusy && !_other.ViewModel.IsCovered, "over");
        Same("vége", Shown("B10"), "the macro has come to its end");
        await CloseOther();
    }

    private sealed class SlowPicker(IFilePicker real, Func<Task> meanwhile, string path) : IFilePicker
    {
        public string? Open(string filter, string? folder) => real.Open(filter, folder);

        public string? Save(string filter, int filterIndex, string folder, string name)
        {
            // The window of Windows only shuts the one it belongs to; the others go on.
            var frame = new DispatcherFrame();
            _ = GoOn();
            async Task GoOn()
            {
                await meanwhile();
                frame.Continue = false;
            }
            Dispatcher.PushFrame(frame);
            return path;
        }
    }

    private async Task LentWhilePicking()
    {
        await OpenCorners();
        await OpenOther();
        await Lend(1);
        var path = Path.Combine(OutDir, "mentve.xlsx");
        host.Picker = new SlowPicker(_picker, async () =>
        {
            await Pressed("Átír");
            await Asked(Loc.Get("VbaOther_BusyTitle"), "while a file is chosen there, the macro does not get it");
            Check(!_other.ViewModel.IsCovered, "it is not covered");
            await Answer(-1);
        }, path);
        var saving = _other.ViewModel.SaveAsAsync();
        host.Picker = _picker;
        Check(await saving, "it is saved");
        Same("titok", InFile(path, 0, 0), "as it was");
        await CloseOther();
    }

    private async Task LentBehindPage()
    {
        await OpenCorners();
        await OpenOther();
        await Lend(1);
        _other.ViewModel.SettingsCommand.Execute(null);
        await Settle(300);
        await Pressed("Átír");
        await Asked(From("Átír"), "the macro waits in the middle of it");
        Press(FocusManager.GetFocusedElement(_other) as UIElement ?? (UIElement)_other.Content, Key.Tab);
        Check(FocusManager.GetFocusedElement(_other) is Button, "Tab leads to the button that stops it");
        await Answer(-1);
        await Settle(300);
        Check(FocusManager.GetFocusedElement(_other) is UIElement { IsVisible: true }, "afterwards the keyboard is on the page again: " + FocusManager.GetFocusedElement(_other)?.GetType().Name);
        await CloseOther();
    }

    private async Task LentCommands()
    {
        await OpenCorners();
        await OpenOther();
        await Lend(1);
        await Pressed("Átír");
        await Asked(From("Átír"), "in the middle of it");
        // From a menu that was open already, say.
        OtherBook.Place.Select(Matrix.Sheets.Model.Area.Of(4, 0));
        Check(!OtherBook.Do(() => OtherBook.Editor.SetInput(OtherBook.Book.Sheets[0], 4, 0, "a felhasználóé")) && ShownThere("A5") == "", "nothing can be changed there meanwhile: it would be gone afterwards");
        Shell.Dialog!.StopCommand!.Execute(null);
        await Settle(200);
        Same("titok|", ShownThere("A1") + "|" + ShownThere("A2"), "stopped: as it was");
        await CloseOther();
        // Not to be had: that is said, and not that the user has stopped it.
        await OpenOther();
        OtherBook.AddSheetCommand.Execute(null);
        await Settle();
        OtherBook.ToggleTogether(OtherBook.Book.Sheets[0]);
        await Settle();
        Go("E2");
        Type("másik");
        await Asked(Loc.F("VbaOther_Title", "Másik.xlsx"), "one that has started by itself asks");
        await Answer(1);
        await Asked(Loc.Get("VbaOther_BusyTitle"), "it cannot have it now");
        await Answer(-1);
        await Asked(Loc.Get("VbaSelf_StoppedTitle"), "so it has stopped");
        Check(Shell.Dialog!.Text.StartsWith(Loc.F("VbaSelf_StoppedRefused", "Worksheet_Change"), StringComparison.Ordinal), "and why: " + Shell.Dialog.Text);
        await Answer(-1);
        await CloseOther();
    }

    /// <summary>
    /// "Replace all" starts a macro for each cell. The first one uses the other workbook, and gives it back; while the next ones are at work the user enters something there, and then stops them here.
    /// What the user has entered is not theirs to take back.
    /// </summary>
    private async Task LentBetween()
    {
        await OpenCorners();
        await OpenOther();
        await Lend(1);
        Book.StopStarts();
        Book.Do(() =>
        {
            Book.Editor.SetInput(Sheet, 1, 4, "má#ik");
            Book.Editor.SetInputs(Sheet, [new Matrix.Sheets.Model.Area(2, 4, 12, 4)], new Matrix.Sheets.Model.CellPos(2, 4), "la##ú");
        });
        await Settle(100);
        Book.StartsCommand.Execute(null);
        await Answer(0);
        await Settle(200);
        await Lend(1);
        Book.FindCommand.Execute(null);
        await Settle(200);
        var find = (FindPanel)Book.Panel!;
        (find.Text, find.With) = ("#", "s");
        await Settle(200);
        find.ReplaceAllCommand.Execute(null);
        await Until(() => Shown("F3") == "kész", "the first ones are through");
        Same("titok", Shown("F2"), "the first of them has read the other workbook");
        // Either nothing can be entered there until all of them are through, or what is entered stays.
        var entered = OtherBook.Do(() => OtherBook.Editor.SetInput(OtherBook.Book.Sheets[0], 4, 0, "a felhasználóé"));
        Check(entered != _other.ViewModel.IsCovered, "covered, or the user can work there");
        await Until(() => Shell.IsBusy && Shell.CanStop, "the macros go on here");
        Press(_window, Key.Escape);
        await Asked(Loc.Get("VbaSelf_StoppedTitle"), "they are stopped");
        Same(entered ? "a felhasználóé" : "", ShownThere("A5"), "what the user has entered in the other window is still there");
        Check(!_other.ViewModel.IsCovered, "and it belongs to the user again");
        await Answer(-1);
        Book.ClosePanel();
        await CloseOther();
    }
}
