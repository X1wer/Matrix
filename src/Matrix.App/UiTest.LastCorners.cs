// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Matrix.Common.Files;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI;
using Matrix.Sheets.UI.Panels;
using Matrix.Shell;

namespace Matrix.App;

/// <summary>Macros that start by themselves, forms, and two windows at the worst moment: ways to lose what was typed.</summary>
internal sealed partial class UiTest
{
    private async Task LastCorners()
    {
        var only = Environment.GetEnvironmentVariable("MATRIX_UI_ONLY");
        Func<Task>[] all = [LastSeriesThere, LastSilentHere, LastForm, LastNameBox, LastTableRow, LastSaving, LastTabInTable, LastDeadlock, LastClosedMeanwhile, LastJumps, LastKeys, LastFormThere, LastTypedInField, LastClosedBySession, LastNoteRefused, LastBrokenSettings, LastFormatTyped];
        for (var i = 0; i < all.Length; i++)
        {
            // 8 and 9 close the window of the test itself: each of them only alone.
            if (string.IsNullOrEmpty(only) ? i is not (7 or 8) : only == (i + 1).ToString())
            {
                await all[i]();
            }
        }
    }

    private async Task<string> LastOpen()
    {
        var path = await OpenVba("corners.xlsm");
        await LastAgree();
        return path;
    }

    private async Task LastAgree()
    {
        Book.StartsCommand.Execute(null);
        await Asked(Loc.Get("VbaSelf_Title"), "asked whether they may start");
        await Answer(0);
        await Settle(200);
        Check(Book.AreStartsOn, "they are on");
        Shell.ShowToast("");
    }

    private async Task LastOpenOther()
    {
        var path = Path.Combine(OutDir, "Másik.xlsm");
        File.Copy(Path.Combine(host.Paths.DataDir, "corners.xlsm"), path, true);
        _other = host.NewWindow();
        _other.WindowStartupLocation = WindowStartupLocation.Manual;
        (_other.Width, _other.Height) = (900, 640);
        await _other.ViewModel.OpenAsync(path);
        await Settle(300);
        Check(_other.ViewModel.FilePath == path, "the other workbook is open beside it");
    }

    private void LastTypeThere(string cell, string text)
    {
        A1.TryRange(cell, out var a);
        OtherBook.Place.Select(a);
        _other.ViewModel.LastInput = DateTime.UtcNow;
        Note($"      typing there: {OtherBook.SheetView.Grid.Editor.Begin(text, enterMode: true)} {OtherBook.SheetView.Grid.Editor.OnKey(Key.Enter, ModifierKeys.None)}, there is now [{ShownThere(cell)}]");
        _other.ViewModel.LastInput = DateTime.UtcNow;
    }

    private async Task LastReplace(string with)
    {
        Book.FindCommand.Execute(null);
        await Settle(200);
        var find = (FindPanel)Book.Panel!;
        (find.Text, find.With) = ("x", with);
        await Settle(200);
        find.ReplaceAllCommand.Execute(null);
        await Settle(100);
    }

    /// <summary>One edit starts a macro for each of three cells, and each of them wants the other workbook. Between two of them that one is free, and somebody types there.</summary>
    private async Task LastSeriesThere()
    {
        foreach (var fails in new[] { true, false })
        {
            await LastOpen();
            await LastOpenOther();
            Go("E5");
            Type("x");
            Type("x");
            Type("x");
            await Settle(200);
            await LastReplace(fails ? "kettő" : "három");
            await Asked(Loc.F("VbaOther_Title", "Másik.xlsm"), "asked for the other workbook");
            await Answer(1);
            await Asked(From("Worksheet_Change"), "the first one asks something");
            Check(_other.ViewModel.IsCovered, "the other one is covered");
            // Somebody presses a key there, or clicks: it is covered.
            Press(FocusManager.GetFocusedElement(_other) as UIElement ?? OtherBook.SheetView.Grid, Key.D3);
            Shell.Dialog!.CloseCommand.Execute(null);
            await Until(() => !_other.ViewModel.IsCovered, "then it is free");
            await Settle(60);
            Check(!_other.ViewModel.IsCovered, "still free: the next macro waits, " + Shell.Busy);
            LastTypeThere("A20", "kézzel írtam");
            Same("kézzel írtam", ShownThere("A20"), "typed there");
            if (fails)
            {
                await Asked(Loc.Get("VbaSelf_FailedTitle"), "the second one cannot go on");
                Same("kézzel írtam", ShownThere("A20"), "what the user has typed in the other window stays when a macro of this one fails");
                Same("", ShownThere("B5"), "what the macros did there is gone");
                Check(OtherBook.Book.History.CanUndo || OtherBook.Book.History.CanRedo, "and can be done again at least");
                await Answer(-1);
            }
            else
            {
                await Until(() => ShownThere("B7") == "makró" && IsFree, "all have come to their end");
                await Settle(100);
                _other.ViewModel.UndoCommand.Execute(null);
                await Settle(100);
                Check((ShownThere("A20") == "") != (ShownThere("B7") == ""), $"undoing takes back what the macros have done or the user's own entry, not both at once: A20 [{ShownThere("A20")}], B7 [{ShownThere("B7")}]");
            }
            Book.ClosePanel();
            await CloseOther();
        }
    }

    /// <summary>The macro waits for one of the other workbook, which is asking something there. Here nothing is said about it.</summary>
    private async Task LastSilentHere()
    {
        await LastOpen();
        await LastOpenOther();
        // Those of the other one are on as well, and one is asking something.
        var here = _window;
        _window = _other;
        await LastAgree();
        Go("E5");
        Type("kérdez");
        await Asked(From("Worksheet_Change"), "there one is asking something");
        _window = here;
        await Task.Delay(800);
        await Pressed("Elromlik");
        await Asked(Loc.F("VbaOther_Title", "Másik.xlsm"), "asked for the other workbook");
        await Answer(1);
        await Task.Delay(1500);
        Check(Shell.IsBusy || Shell.HasDialog || Shell.IsCovered, "the window says that something is going on");
        // While something is said to be going on, the keys do not get to the sheet.
        var typed = !Shell.IsBusy;
        if (typed)
        {
            Go("A20");
            Type("kézzel írtam");
            await Settle(100);
            Same("kézzel írtam", Shown("A20"), "typed here meanwhile");
        }
        _other.ViewModel.Dialog!.CloseCommand.Execute(null);
        await Asked(Loc.Get("Macro_FailedTitle"), "the macro here goes on, and fails");
        Same(typed ? "kézzel írtam" : "", Shown("A20"), "what the user has typed meanwhile stays");
        await Answer(-1);
        await CloseOther();
    }

    /// <summary>The form of a list whose first column says the same for many: the macro takes the record away.</summary>
    private async Task LastForm()
    {
        await LastOpen();
        Go("A42");
        Book.FormCommand.Execute(null);
        await Until(() => Shell.Page is Matrix.Shell.Forms.RecordPage, "the form is open");
        await Settle(200);
        Same("Béla", Field("Név").Box.Text, "Béla is shown");
        FillIn("Állapot", "töröl");
        await Settle(300);
        Check(Shell.Toast == Loc.Get("VbaSelf_OtherRecord"), $"Béla is gone, {Field("Név").Box.Text} is shown, and that is said: {Shell.Toast}");
        FillIn("Megjegyzés", "Bélának visszahívni");
        await Settle(200);
        Note("      the row of Csaba now: " + string.Join("|", new[] { "A42", "B42", "C42", "D42" }.Select(Shown)));
        Shell.Home();
        await Settle();
    }

    /// <summary>Typed into a cell, and then an address of another sheet into the box above: the macro finds another sheet in front than the one that was typed into.</summary>
    private async Task LastNameBox()
    {
        await LastOpen();
        var (first, second) = (Book.Book.Sheets[0], Book.Book.Sheets[1]);
        Begin("G5", "alma");
        var box = (TextBox)View.FindName("PlaceBox");
        box.Focus();
        box.Text = second.Name + "!B2";
        Press(box, Key.Enter);
        await Settle(300);
        Same("ide: alma|", Book.Editor.Shown(first, 0, 7) + "|" + Book.Editor.Shown(second, 0, 7), "the sheet that was typed into is the active one for the macro");
        Check(Book.Sheet == second, "and then the other one is shown");
    }

    /// <summary>The macro adds a row to the table, and so does what was pressed.</summary>
    private async Task LastTableRow()
    {
        await LastOpen();
        string All() => string.Join(" / ", Enumerable.Range(39, 10).Select(r => string.Join(",", Enumerable.Range(0, 6).Select(c => Book.Editor.Shown(Sheet, r, c)))).Select(t => t.Trim(','))) + " " + Book.Book.Tables[0].Area;
        Note("      before: " + All());
        // Csaba's row: what is typed there makes the macro put in a row above the list.
        Begin("C43", "beszúr");
        Note("      session: " + (View.Grid.Editor.Session is not null));
        Book.TableRowsCommand.Execute("delete");
        await Settle(300);
        Note("      a row put in above by the macro, then the row of Csaba deleted: " + All() + " " + Shell.Toast);
        Check((!All().Contains("Csaba", StringComparison.Ordinal) || Shell.Toast == Loc.Get("VbaSelf_OnceMore")) && All().Contains("Anna", StringComparison.Ordinal) && All().Contains("Béla", StringComparison.Ordinal) && All().Contains("Dóra", StringComparison.Ordinal), "the row that was meant is gone, and no other");
    }

    private async Task LastSaving()
    {
        await NewBook();
        Go("A1");
        Type("munka");
        var folder = Path.Combine(OutDir, "mappa");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "a.xlsx");
        _picker.Answers.Enqueue(path);
        Shell.SaveCommand.Execute(null);
        await Until(() => IsFree && !Book.Book.History.IsDirty, "saved");
        // Read-only.
        Type("második");
        File.SetAttributes(path, FileAttributes.ReadOnly);
        Shell.SaveCommand.Execute(null);
        await Asked(Loc.Get("Save_Failed"), "read-only: that is said");
        await Answer(-1);
        await Until(() => IsFree, "free");
        Check(Book.Book.History.IsDirty && InFile(path, 0, 0) == "munka", "the old file is as it was, the work is unsaved");
        File.SetAttributes(path, FileAttributes.Normal);
        // Held by another program.
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Shell.SaveCommand.Execute(null);
            await Asked(Loc.Get("Save_Failed"), "held: that is said");
            Note("      " + Shell.Dialog?.Text);
            await Answer(-1);
            await Until(() => IsFree, "free");
        }
        Check(Book.Book.History.IsDirty && InFile(path, 0, 0) == "munka" && Directory.GetFiles(folder).Length == 1, "the old file is as it was, and nothing else is left: " + string.Join(", ", Directory.GetFiles(folder)));
        // The folder is gone.
        Directory.Delete(folder, true);
        Shell.SaveCommand.Execute(null);
        await Until(() => IsFree && !Book.Book.History.IsDirty || Shell.HasDialog, "the folder is gone");
        Check(File.Exists(path), "saved into a new one: " + Shell.Dialog?.Text);
        // Closing with a failed save.
        Type("harmadik");
        File.SetAttributes(path, FileAttributes.ReadOnly);
        _window.Close();
        await Asked(Loc.Get("Close_Title"), "closing asks");
        await Answer(0);
        await Asked(Loc.Get("Save_Failed"), "cannot be saved");
        await Answer(-1);
        await Settle(200);
        Check(host.Windows.Contains(_window) && Book.Book.History.IsDirty, "the window stays, and the work");
        File.SetAttributes(path, FileAttributes.Normal);
    }

    /// <summary>Typed into the last cell of a table and finished with Tab: a new row begins. The macro has put in a row above the table before that.</summary>
    private async Task LastTabInTable()
    {
        var path = await LastOpen();
        string All() => string.Join(" / ", Enumerable.Range(38, 10).Select(r => string.Join(",", Enumerable.Range(0, 6).Select(c => Book.Editor.Shown(Sheet, r, c)))).Select(t => t.Trim(','))) + " " + Book.Book.Tables[0].Area;
        Go("A39");
        Type("A lista címe");
        await Settle(100);
        Begin("D44", "beszúr");
        View.Grid.Editor.OnKey(Key.Tab, ModifierKeys.None);
        await Settle(300);
        Note("      after Tab: " + All() + " toast " + Shell.Toast);
        var t = Book.Book.Tables[0];
        Same("Fajta|Név|Állapot|Megjegyzés", string.Join("|", Enumerable.Range(0, 4).Select(c => Book.Editor.Shown(Sheet, t.Area.Row1, c))), "the table still begins with its names");
        Same("Dóra", Book.Editor.Shown(Sheet, 44, 1), "the last row has gone down by one");
        Same("A lista címe", Shown("A40"), "what stands above the table is not written over");
        Shell.SaveCommand.Execute(null);
        await Until(() => IsFree && !Book.Book.History.IsDirty || Shell.HasDialog, "saved");
        Note("      " + Shell.Dialog?.Text);
        if (!Shell.HasDialog)
        {
            var again = XlsxReader.Read(File.ReadAllBytes(path), Book.Book.Culture);
            Note("      in the file: " + again.Tables[0].Area + " " + again.Tables[0].Xml.ToString(System.Xml.Linq.SaveOptions.DisableFormatting));
        }
    }

    /// <summary>In both windows a macro that has started by itself wants the workbook of the other one.</summary>
    private async Task LastDeadlock()
    {
        await LastOpen();
        await LastOpenOther();
        var here = _window;
        Go("E5");
        Type("kell a másik");
        await Asked(Loc.F("VbaOther_Title", "Másik.xlsm"), "the one here asks for the one there");
        _window = _other;
        await LastAgree();
        Go("E5");
        Type("kell az egyik");
        await Asked(Loc.F("VbaOther_Title", "corners.xlsm"), "and the one there for the one here");
        _window = here;
        await Answer(0);
        await Task.Delay(1500);
        _window = _other;
        if (Shell.HasDialog)
        {
            await Answer(0);
        }
        _window = here;
        for (var i = 0; i < 200 && (Shell.HasDialog || _other.ViewModel.HasDialog || !(Shown("F5").Length > 0)); i++)
        {
            await Task.Delay(30);
        }
        string State(ShellViewModel s) => $"busy [{s.Busy}], question [{s.Dialog?.Title}], covered {s.IsCovered}";
        Note($"      after 6 seconds: here {State(Shell)}, there {State(_other.ViewModel)}; F5 [{Shown("F5")}] [{ShownThere("F5")}]");
        // One of them has to be told that it cannot have the other one now.
        for (var i = 0; i < 40 && (Shell.HasDialog || _other.ViewModel.HasDialog || Shell.IsBusy); i++)
        {
            Shell.Dialog?.CloseCommand.Execute(null);
            _other.ViewModel.Dialog?.CloseCommand.Execute(null);
            await Task.Delay(100);
        }
        Go("A20");
        Type("fontos munka");
        await Settle(100);
        Shell.SaveCommand.Execute(null);
        await Until(() => IsFree && !Book.Book.History.IsDirty || Shell.HasDialog, "it can be saved");
        Note($"      here {State(Shell)}; dirty {Book.Book.History.IsDirty}");
        if (!Shell.HasDialog)
        {
            _window.Close();
            await Until(() => Shell.HasDialog || !host.Windows.Contains(_window), "it can be closed");
        }
        Shell.KeepForRecovery(force: true);
        Check(Shell.Document is null || !Book.Book.History.IsDirty || Directory.Exists(host.Paths.RecoveryDir) && Directory.GetFiles(host.Paths.RecoveryDir, "*.xls?").Any(k => InFile(k, 19, 0) == "fontos munka"), "at least there is a copy");
        // Left open, the next piece would find it instead of opening its own; and with the last window the program ends.
        _window = host.Windows.Contains(_window) ? _window : host.NewWindow();
        await CloseOther();
    }

    /// <summary>The window of the macro is closed while it waits for the other workbook without a word.</summary>
    private async Task LastClosedMeanwhile()
    {
        await LastOpen();
        await LastOpenOther();
        var here = _window;
        _window = _other;
        await LastAgree();
        Go("E5");
        Type("kérdez");
        await Asked(From("Worksheet_Change"), "there one is asking something");
        _window = here;
        await Task.Delay(800);
        await Pressed("Kérdezve");
        await Asked(Loc.F("VbaOther_Title", "Másik.xlsm"), "asked for the other workbook");
        await Answer(1);
        await Task.Delay(1200);
        _window.Close();
        await Settle(200);
        Note($"      closed: {!host.Windows.Contains(here)}, question {Shell.Dialog?.Title}");
        if (Shell.HasDialog)
        {
            await Answer(1);
        }
        _other.ViewModel.Dialog!.CloseCommand.Execute(null);
        await Task.Delay(1000);
        Check(host.Windows.Contains(here) || !_other.ViewModel.IsCovered && ShownThere("A2") != "félig", $"a macro whose window is closed does not take the other workbook: covered {_other.ViewModel.IsCovered}, A2 [{ShownThere("A2")}], windows {host.Windows.Count}");
        if (_other.ViewModel.Cover is Matrix.Sheets.UI.Writing.LentCover cover)
        {
            PressButton(cover.StopButton);
            await Settle(300);
            Note($"      stopped from there: covered {_other.ViewModel.IsCovered}, A2 [{ShownThere("A2")}]");
        }
    }

    /// <summary>The macro ends with selecting another cell, as many do. What was pressed right after the typing was about the row the user was in.</summary>
    private async Task LastJumps()
    {
        foreach (var typed in new[] { "ugrik", "lassan ugrik" })
        {
            await LastOpen();
            Go("A1");
            Type("fejléc");
            Go("A12");
            Type("tizenkettő");
            await Settle(100);
            Begin("E12", typed);
            Book.InsertRowsCommand.Execute(null);
            await Until(() => Shown("F12") == "kész" || Shown("F13") == "kész" || Shown("F14") == "kész", "the macro has run");
            await Settle(400);
            await Until(() => IsFree, "free");
            Check(Shown("A1") == "fejléc" && (Shown("A13") == "tizenkettő" || Shown("A12") == "tizenkettő" && Shell.Toast == Loc.Get("VbaSelf_OnceMore")), $"“{typed}”: a row is put in where the user was, or it is said that nothing was done; not at the top: A1 [{Shown("A1")}], A12 [{Shown("A12")}], {Shell.Toast}");
            await LastOpen();
            Go("A1");
            Type("fejléc");
            Go("A12");
            Type("tizenkettő");
            await Settle(100);
            Begin("E12", typed);
            Book.DeleteRowsCommand.Execute(null);
            await Settle(typed == "ugrik" ? 400 : 3000);
            await Until(() => IsFree, "free");
            Check(Shown("A1") == "fejléc", $"“{typed}”: the first row is not the one that was to be deleted: A1 [{Shown("A1")}], A11 [{Shown("A11")}], A12 [{Shown("A12")}] {Shell.Toast}");
        }
    }

    /// <summary>Keys that are pressed while the window waits without a word: they are in the queue of Windows, and come when the notice is there.</summary>
    private async Task LastKeys()
    {
        await LastOpen();
        Go("E12");
        View.Grid.Editor.Begin("lassan", enterMode: true);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var heard = 0;
        // When every edit goes aside the notice is there at once: what is pressed then does not count, as it says.
        var isLate = false;
        View.Grid.Editor.OnKey(Key.Enter, ModifierKeys.None);
        // A quick typist: the next keys come after 0.3 seconds, when nothing has been said yet.
        _ = Task.Run(async () =>
        {
            await Task.Delay(300);
            var pressed = Environment.TickCount;
            foreach (var key in (Key[])[Key.D7, Key.D5, Key.Enter, Key.D8])
            {
                _ = _window.Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
                {
                    var e = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(_window)!, pressed, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
                    isLate |= unchecked(pressed - (int)typeof(ShellViewModel).GetProperty("BusySince", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(Shell)!) >= 0;
                    _window.RaiseEvent(e);
                    heard++;
                    Note($"      {key}: heard after {clock.ElapsedMilliseconds} ms, {e.Handled}, {Shell.Busy}");
                });
            }
            // And one when the notice is there: it says that it does not count.
            await Task.Delay(1100);
            _ = _window.Dispatcher.BeginInvoke(DispatcherPriority.Input, () => _window.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(_window)!, Environment.TickCount, Key.D9) { RoutedEvent = Keyboard.PreviewKeyDownEvent }));
        });
        await Until(() => Shown("F12") == "kész" && !Shell.IsBusy && heard == 4, "the macro has run");
        if (isLate)
        {
            await Settle(500);
            Same("lassan||False", Shown("E12") + "|" + Shown("E13") + "|" + (View.Grid.Editor.Session is not null), "what is pressed under the notice does not count");
            await Until(() => IsFree, "all is quiet");
            return;
        }
        await Until(() => View.Grid.Editor.Session is not null && View.Grid.Editor.Text == "8" || Shell.Toast is { Length: > 0 }, "they have come");
        Same("lassan|75|8", Shown("E12") + "|" + Shown("E13") + "|" + View.Grid.Editor.Text, "the keys pressed before the notice came are not lost: " + Shell.Toast);
        View.Grid.Editor.Cancel();
        await Until(() => IsFree, "all is quiet");
    }

    /// <summary>In the other window the form of a table is in front while a macro of this one takes away the row it shows.</summary>
    private async Task LastFormThere()
    {
        await LastOpen();
        await LastOpenOther();
        var here = _window;
        _window = _other;
        Go("A42");
        Book.FormCommand.Execute(null);
        await Until(() => Shell.Page is Matrix.Shell.Forms.RecordPage, "the form is open there");
        await Settle(200);
        Same("Béla", Field("Név").Box.Text, "Béla is shown");
        await Task.Delay(800);
        _window = here;
        await Pressed("Töröl");
        await Asked(Loc.F("VbaOther_Title", "Másik.xlsm"), "asked for the other workbook");
        await Answer(1);
        await Played();
        _window = _other;
        await Settle(200);
        Note($"      there: [{Field("Név").Box.Text}] in the form, [{Shown("B42")}] in the row; {Shell.Toast}");
        var toast = Shell.Toast;
        Check(Field("Név").Box.Text == Shown("B42"), "the form shows what stands there now");
        FillIn("Megjegyzés", "Bélának visszahívni");
        await Settle(200);
        Check(Shown("D42") != "Bélának visszahívni" || toast?.StartsWith(Loc.Get("VbaSelf_OtherRecord"), StringComparison.Ordinal) == true, $"nothing about Béla gets into the row of somebody else: {string.Join("|", new[] { "A42", "B42", "C42", "D42" }.Select(Shown))}");
        Shell.Home();
        _window = here;
        await CloseOther();
    }

    /// <summary>Something that does not suit its field stands in the form, with the reason below it; then another field is filled in, and the macro sorts the list.</summary>
    private async Task LastTypedInField()
    {
        await LastOpen();
        Book.StopStarts();
        Book.Do(() => Book.Editor.SetCheck(Sheet, null, [new Area(40, 3, 43, 3)], new Matrix.Sheets.Editing.CheckDraft(CheckKind.Length) { Comparison = Comparison.AtMost, First = "3" }));
        await LastAgree();
        Go("A42");
        Book.FormCommand.Execute(null);
        await Until(() => Shell.Page is Matrix.Shell.Forms.RecordPage, "the form is open");
        await Settle(200);
        FillIn("Megjegyzés", "hosszú megjegyzés Bélához");
        await Settle(200);
        Same("hosszú megjegyzés Bélához", Field("Megjegyzés").Box.Text, "it stays there with the reason");
        FillIn("Állapot", "rendez");
        await Settle(400);
        Same("Béla", Field("Név").Box.Text, "Béla is shown, wherever the row is by now");
        Same("hosszú megjegyzés Bélához", Field("Megjegyzés").Box.Text, "what was typed is still there");
        Note("      " + Shell.Toast);
        Field("Megjegyzés").Entry.Forget();
        Shell.Home();
    }

    /// <summary>Windows is shut down in the middle of a series, with a password on the file, and with both windows waiting for each other.</summary>
    private async Task LastClosedBySession()
    {
        await LastOpen();
        await LastOpenOther();
        string[] Kept() => Directory.Exists(host.Paths.RecoveryDir) ? Directory.GetFiles(host.Paths.RecoveryDir, "*.xls?") : [];
        Go("A20");
        Type("fontos munka");
        Go("E5");
        Type("kettő");
        await Asked(Loc.F("VbaOther_Title", "Másik.xlsm"), "asked for the other workbook");
        await Answer(1);
        await Asked(From("Worksheet_Change"), "the macro asks something in the middle of it");
        foreach (var f in Kept())
        {
            File.Delete(f);
        }
        var args = (SessionEndingCancelEventArgs)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(SessionEndingCancelEventArgs));
        typeof(Application).GetMethod("OnSessionEnding", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(Application.Current, [args]);
        Check(Kept().Any(k => InFile(k, 19, 0) == "fontos munka" && InFile(k, 4, 4) == "kettő"), "kept, with the last entry");
        Same("", ShownThere("B5"), "the other one is as it was");
        await Settle(500);
        Note($"      afterwards: {Shell.Dialog?.Title}, there covered {_other.ViewModel.IsCovered}");
        if (Shell.HasDialog)
        {
            await Answer(-1);
        }
        await CloseOther();
    }

    /// <summary>A note is written on a sheet that is protected.</summary>
    private async Task LastNoteRefused()
    {
        await NewBook();
        Go("A1");
        Type("adat");
        Book.Editor.Protect(Sheet, Permissions.None);
        await Settle();
        Go("A1");
        Shell.ShowToast("");
        Book.NoteCommand.Execute(null);
        await Settle(200);
        if (Book.Panel is not NotePanel note)
        {
            Check(true, "the panel does not open, and it is said why: " + Shell.Toast);
            return;
        }
        var box = All<TextBox>(View.PanelHost).FirstOrDefault(t => t.IsVisible && t.AcceptsReturn);
        Note($"      the box: enabled {box?.IsEnabled}, read-only {box?.IsReadOnly}; {Shell.Toast}");
        if (box is not { IsEnabled: true, IsReadOnly: false })
        {
            Check(true, "nothing can be written there");
            return;
        }
        note.Text = "Hosszú jegyzet, amelyet valaki percekig írt.";
        Book.ClosePanel();
        await Settle(200);
        Check(Sheet.Notes.At(0, 0) is not null || Book.Panel is NotePanel { Text.Length: > 10 }, $"what was written is not gone: [{(Book.Panel as NotePanel)?.Text}], {Shell.Toast}");
    }

    /// <summary>A format typed with a word in it, and one Excel does not know: the first is made a good one, the other is refused, and stays in the field.</summary>
    private async Task LastFormatTyped()
    {
        await NewBook();
        Go("A1");
        Type("12");
        Go("A1");
        Book.FormatCellsCommand.Execute(null);
        await Settle(200);
        var panel = (FormatPanel)Book.Panel!;
        panel.Kind = panel.Kinds.First(k => k.Value == Matrix.Sheets.Formats.FormatKind.Custom);
        await Settle(200);
        panel.Code = "0 kg";
        panel.ApplyCodeCommand.Execute(null);
        await Settle(200);
        Same("12 kg|0 \"kg\"", Shown("A1") + "|" + Book.Look.Format, "a word needs no quotation marks");
        Shell.ShowToast("");
        panel.Code = "0;0;0;0;0";
        panel.ApplyCodeCommand.Execute(null);
        await Settle(200);
        Same(Loc.Get("refused.format"), Shell.Toast, "refused, with the reason");
        Same("0;0;0;0;0|True|12 kg", $"{panel.Code}|{panel.IsCustom}|{Shown("A1")}", "what was typed stays to be put right, and the cell as it was");
        await Shot("format-typed");
        Book.ClosePanel();
        Go("A1");
        Shell.UndoCommand.Execute(null);
        Same("12", Shown("A1"), "one step to undo");
    }

    /// <summary>A number in the settings that no file can hold: the file is saved, and it is said that it is not.</summary>
    private async Task LastBrokenSettings()
    {
        await NewBook();
        Go("A1");
        Type("munka");
        host.Settings.Current.TextScale = double.PositiveInfinity;
        var path = Path.Combine(OutDir, "beállítás.xlsx");
        _picker.Answers.Enqueue(path);
        Shell.SaveCommand.Execute(null);
        await Until(() => Shell.HasDialog || IsFree && !Book.Book.History.IsDirty && Shell.FilePath == path, "over");
        await Settle(200);
        Check(!Shell.HasDialog, $"the file is there ({File.Exists(path)}), and it is not said that it could not be saved: {Shell.Dialog?.Text}");
        host.Settings.Current.TextScale = 1;
        if (Shell.HasDialog)
        {
            await Answer(-1);
        }
    }
}
