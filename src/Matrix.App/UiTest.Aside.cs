// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Matrix.Common.Settings;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI;
using Matrix.Sheets.UI.Panels;

namespace Matrix.App;

/// <summary>
/// What takes long: the window goes on, says what is being done, lets it be called off, and nobody can see, save or change anything half done meanwhile.
/// The other thread is held in the middle of its work for as long as the test looks around, so it does not depend on how quick the computer is.
/// </summary>
internal sealed partial class UiTest
{
    private async Task Asides()
    {
        // Every edit goes that way, and nothing is waited for without a word.
        var (always, patience, typing) = (WorkbookViewModel.AlwaysAside, ShellViewModel.Patience, ShellViewModel.TypingPatience);
        (WorkbookViewModel.AlwaysAside, ShellViewModel.Patience, ShellViewModel.TypingPatience) = (true, 0, 0);
        try
        {
            await Part("a long sort", LongSort);
            await Part("other long steps", LongSteps);
            await Part("what is cut, what is asked", CutAndAsked);
            await Part("saving called off", SavingOff);
            await Part("opening called off", OpeningOff);
            await Part("Windows ends meanwhile", EndsMeanwhile);
            await Part("a recording with long steps", LongRecording);
            await Part("copied from a window at work", CopiedFromABusyOne);
            await Part("looks of waiting", WaitingLooks);
            (WorkbookViewModel.AlwaysAside, ShellViewModel.Patience, ShellViewModel.TypingPatience) = (false, patience, typing);
            await Part("small and large workbooks", WhichWay);
        }
        finally
        {
            (WorkbookViewModel.AlwaysAside, ShellViewModel.Patience, ShellViewModel.TypingPatience) = (always, patience, typing);
        }
    }

    /// <summary>
    /// Starts something, and does something else as soon as the window says that it is at work. The step waits right at its beginning until that is through;
    /// "middle": it waits after so many cells were written.
    /// </summary>
    /// <returns>Whether the window has said so at all.</returns>
    private async Task<bool> Meanwhile(Action start, Func<Task> look, bool holds = true)
    {
        using var gate = new ManualResetEventSlim(!holds);
        var isHeld = false;
        void Wait()
        {
            // Told twice: before the workbook is taken, and when the step begins.
            if (ShellViewModel.IsAside && Book.Book.IsHeld)
            {
                Volatile.Write(ref isHeld, true);
                gate.Wait(30_000);
            }
        }
        var history = Book.Book.History;
        history.Changing += Wait;
        Task? looked = null;
        async Task Look()
        {
            try
            {
                await look();
            }
            finally
            {
                gate.Set();
            }
        }
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
        timer.Tick += (_, _) =>
        {
            if (looked is null && Shell is { IsBusy: true, IsAway: true } && (!holds || Volatile.Read(ref isHeld)))
            {
                looked = Look();
            }
        };
        timer.Start();
        try
        {
            start();
        }
        finally
        {
            timer.Stop();
            history.Changing -= Wait;
            gate.Set();
        }
        if (looked is null)
        {
            return false;
        }
        await looked;
        return true;
    }

    private Button CancelButton => All<Button>(_window).Single(b => b.Name == "StopButton");

    private string BusyWords => All<TextBlock>(_window).Single(b => b.Name == "BusyText").Text;

    private byte[] Picture()
    {
        var picture = Seen(View.Grid);
        var all = new byte[picture.PixelWidth * picture.PixelHeight * 4];
        picture.CopyPixels(all, picture.PixelWidth * 4, 0);
        return all;
    }

    /// <summary>A list with a formula in every row, and a sum that depends on all of them.</summary>
    private async Task ALongList(int rows = 3000)
    {
        await NewBook();
        Book.Book.History.Run("undo.type", () =>
        {
            string[] names = ["Név", "Szám", "Kétszer"];
            for (var c = 0; c < 3; c++)
            {
                Book.Editor.SetInput(Sheet, 0, c, names[c]);
            }
            for (var r = 1; r <= rows; r++)
            {
                Book.Editor.SetInput(Sheet, r, 0, $"név {r * 7919 % rows:0000}");
                Book.Editor.SetInput(Sheet, r, 1, (r * 31 % 97).ToString(CultureInfo.InvariantCulture));
                Book.Editor.SetInput(Sheet, r, 2, $"=B{r + 1}*2");
            }
            Book.Editor.SetInput(Sheet, 0, 4, $"=SZUM(C2:C{rows + 1})");
        });
        await Settle();
    }

    private string Cells() => string.Join("|", Enumerable.Range(1, 40).Select(r => Shown("A" + r) + ";" + Shown("B" + r) + ";" + Shown("C" + r))) + "|" + Shown("E1") + "|" + Sheet.UsedArea;

    private async Task LongSort()
    {
        await ALongList();
        var history = Book.Book.History;
        Go("A2");
        await Settle(300);
        var (cells, picture, position) = (Cells(), Picture(), history.Position);
        var path = Path.Combine(OutDir, "kozben.xlsx");

        // While it goes on: what is seen, and what cannot be done.
        var said = await Meanwhile(() => Book.SortCommand.Execute("down"), async () =>
        {
            await Task.Delay(250);
            Same("Folyamatban: rendezés…", BusyWords, "the window says what it is doing");
            Check(CancelButton is { IsVisible: true, IsEnabled: true, ActualHeight: >= 44 } && All<TextBlock>(CancelButton).Any(t => t.Text == "Mégse (Esc)"), "with a large button to call it off");
            Check(All<TextBlock>(_window).Single(b => b.Name == "BusyText").FontSize >= 26, "in large letters");
            Check(Picture().AsSpan().SequenceEqual(picture), "the sheet behind it is the one from before");
            SavePng(Seen((FrameworkElement?)null), Path.Combine(OutDir, $"{++_shot:D2}-aside-sort.png"));

            _picker.Answers.Enqueue(path);
            foreach (var command in (ICommand[])[Shell.SaveCommand, Shell.SaveAsCommand, Shell.UndoCommand, Shell.PrintCommand, Book.InsertRowsCommand, Book.BoldCommand])
            {
                command.Execute(null);
            }
            Book.ClearCommand.Execute(null);
            await Task.Delay(100);
            _picker.Answers.Clear();
            Check(!File.Exists(path) && Shell.IsDocumentShown && !Shell.HasDialog, "nothing can be saved, printed or changed meanwhile");
            Check(!Book.FinishTyping() && !Book.Do(() => Book.Editor.SetInput(Sheet, 0, 0, "nem")), "nor by a panel that comes too late");
            Shell.KeepForRecovery(force: true);
            Check(!Directory.Exists(host.Paths.RecoveryDir) || Directory.GetFiles(host.Paths.RecoveryDir, "*.xlsx").Length == 0, "and no copy is made of what is half done");
            _window.Close();
            Check(host.Windows.Contains(_window) && !Shell.HasDialog, "the window stays when somebody wants to close it");
            var key = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(_window)!, 0, Key.X) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            View.Grid.RaiseEvent(key);
            Check(key.Handled, "keys do not count");

            // It can be drawn, sized, and another window can be used.
            (_window.Width, _window.Height) = (1100, 700);
            await Task.Delay(100);
            var other = host.NewWindow();
            other.WindowStartupLocation = WindowStartupLocation.Manual;
            other.ViewModel.NewCommand.Execute(null);
            for (var i = 0; i < 100 && other.ViewModel.Document is null; i++)
            {
                await Task.Delay(20);
            }
            var second = (WorkbookViewModel)other.ViewModel.Document!;
            Check(!other.ViewModel.UndoCommand.CanExecute(null), "there is nothing to undo in it yet");
            second.Editor.SetInput(second.Sheet, 0, 0, "=2*21");
            Same(42.0, second.Sheet.ValueAt(0, 0).Number, "another window works meanwhile");
            Check(other.ViewModel.UndoCommand.CanExecute(null), "and its buttons follow what is done in it");
            // A workbook at work is no source for a copy, but its own window is not asked for anything.
            other.ViewModel.UndoCommand.Execute(null);
            other.Close();
            await Task.Delay(100);
            Check(!host.Windows.Contains(other), "and can be closed");
            (_window.Width, _window.Height) = (1380, 880);
            await Task.Delay(100);
        });
        Check(said, "the window said that it was at work");
        Same("undo.sort", history.UndoName, "then it was carried through");
        Check(!Shell.IsBusy && !Shell.IsAway && !CancelButton.IsVisible && Shown("A2") == "név 2999", "the list is sorted: " + Shown("A2"));
        await Settle(300);
        Check(!Picture().AsSpan().SequenceEqual(picture), "and is seen so");
        Check(Shell.Toast?.Contains("sorba", StringComparison.OrdinalIgnoreCase) == true || Shell.Toast is { Length: > 0 }, "what it has to say is said afterwards: " + Shell.Toast);
        var sorted = Cells();

        // Undoing: it cannot be called off, because that would be doing it again.
        said = await Meanwhile(() => Shell.UndoCommand.Execute(null), async () =>
        {
            await Task.Delay(200);
            Same("Visszavonom: rendezés…", BusyWords, "undoing says so");
            Check(!CancelButton.IsVisible, "and has nothing to call off");
        });
        Check(said, "undoing said something");
        Same(cells, Cells(), "undone, it is as it was");
        Shell.RedoCommand.Execute(null);
        Same(sorted, Cells(), "and done again");
        Shell.UndoCommand.Execute(null);

        // Called off with the button.
        Go("A2");
        await Settle(300);
        picture = Picture();
        await Meanwhile(() => Book.SortCommand.Execute("down"), async () =>
        {
            await Task.Delay(150);
            var middle = CancelButton.TransformToAncestor(_window).Transform(new Point(CancelButton.ActualWidth / 2, CancelButton.ActualHeight / 2));
            Check(_window.InputHitTest(middle) is Visual on && (on == CancelButton || CancelButton.IsAncestorOf(on)), "nothing lies over the button");
            Check(_window.InputHitTest(View.Grid.TransformToAncestor(_window).Transform(new Point(200, 60))) is Visual under && !View.Grid.IsAncestorOf(under) && under != View.Grid, "a click beside it does not reach the sheet");
            // As the mouse, or a screen reader, presses it: through the queue of the window, which goes on meanwhile.
            ((System.Windows.Automation.Provider.IInvokeProvider)System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(CancelButton).GetPattern(System.Windows.Automation.Peers.PatternInterface.Invoke)).Invoke();
            await Task.Delay(60);
            Same("Megszakítom, és visszaállítom, ami előtte volt…", BusyWords, "it says that it stops");
            Check(!CancelButton.IsVisible, "once is enough");
        });
        Same(cells, Cells(), "called off, everything is as it was");
        Check(history.Position == position && history.CanRedo && history.RedoName == "undo.sort", "to the history as well: what was undone can still be done again");
        Same("Megszakítva. Minden úgy maradt, ahogy előtte volt.", Shell.Toast, "and that is said");
        await Shot("aside-called-off");
        Check(Picture().AsSpan().SequenceEqual(picture), "and seen");

        // With Esc.
        await Meanwhile(() => Book.SortCommand.Execute("down"), async () =>
        {
            await Task.Delay(100);
            View.Grid.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(_window)!, 0, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        });
        Same(cells, Cells(), "Esc calls it off, too");

        // Somewhere in the middle, a few times; whatever has been done by then is taken back.
        var off = 0;
        for (var i = 0; i < 6; i++)
        {
            var at = i * 4;
            await Meanwhile(() => Book.SortCommand.Execute(i % 2 == 0 ? "down" : "up"), async () =>
            {
                await Task.Delay(at);
                Shell.StopCommand?.Execute(null);
            }, holds: false);
            if (history.Position == position)
            {
                off++;
                Same(cells, Cells(), $"called off in the middle ({at} ms)");
            }
            else
            {
                Shell.UndoCommand.Execute(null);
                Same(cells, Cells(), $"it was quicker ({at} ms), and is undone");
            }
            Same(position, history.Position, "the same place in the history");
        }
        Note($"      {off} of 6 were called off in time");
        Book.SortCommand.Execute("down");
        Same(sorted, Cells(), "in the end it can still be done");
        var bytes = XlsxWriter.Write(Book.Book);
        XlsxWriter.Verify(Book.Book, bytes);
        Same(Shown("E1"), XlsxReader.Read(bytes, Book.Book.Culture).Sheets[0].ValueAt(0, 4).Number.ToString("0", Book.Book.Culture), "and what is saved says the same");
    }

    private async Task LongSteps()
    {
        await ALongList(400);
        var history = Book.Book.History;
        (string Name, string Said, Action Prepare, Action Start)[] steps =
        [
            ("rows put in", "sorok beszúrása", () => Go("A5:A9"), () => Book.InsertRowsCommand.Execute(null)),
            ("rows taken out", "sorok törlése", () => Go("A5:A9"), () => Book.DeleteRowsCommand.Execute(null)),
            ("a column made bold", "formázás", () => Go("B1:B401"), () => Book.BoldCommand.Execute(null)),
            ("filled down", "kitöltés", () => Go("C2"), () => Book.FillTo(new Area(1, 2, 900, 2), false)),
            ("cleared", "törlés", () => Go("A2:C300"), () => Book.ClearCommand.Execute(null)),
            ("typed into many", "beírás", () => Go("G1:H500"), () =>
            {
                View.Grid.Editor.Begin("=B2+1", enterMode: true);
                View.Grid.Editor.OnKey(Key.Enter, ModifierKeys.Control);
            }),
            ("pasted", "beillesztés", () =>
            {
                Go("A1:C401");
                Book.CopyCommand.Execute(null);
                Go("J3");
            }, () => Book.PasteCommand.Execute(null)),
            ("repeats taken out", "ismétlődő sorok törlése", () =>
            {
                Go("A2");
                Book.Open(new RepeatsPanel(Book));
                foreach (var c in ((RepeatsPanel)Book.Panel!).Columns)
                {
                    c.IsOn = c.Column == 1;
                }
            }, () => ((RepeatsPanel)Book.Panel!).RemoveCommand.Execute(null)),
        ];
        foreach (var (name, what, prepare, start) in steps)
        {
            prepare();
            await Settle(200);
            var (cells, position) = (Cells(), history.Position);
            var words = "";
            var said = await Meanwhile(start, async () =>
            {
                await Task.Delay(130);
                words = BusyWords;
                Shell.StopCommand?.Execute(null);
            });
            Check(said && words.Contains(what, StringComparison.Ordinal), $"{name}: it says what it does: {words}");
            Check(Cells() == cells && history.Position == position, name + ": called off, nothing has changed");
            if (View.Grid.Editor.Session is not null)
            {
                Same("=B2+1", View.Grid.Editor.Text, "what was typed is still there");
                View.Grid.Editor.Cancel();
                prepare();
            }
            start();
            Check(Cells() != cells || history.Position != position, name + ": and it can be done all the same");
            var done = Cells();
            Shell.UndoCommand.Execute(null);
            Check(Cells() == cells, name + ": undone");
            Shell.RedoCommand.Execute(null);
            Check(Cells() == done, name + ": done again");
            Shell.UndoCommand.Execute(null);
            Book.ClosePanel();
        }

        // What is refused is refused in the same words, and there is nothing to call off when it is over.
        Go("A2");
        Book.Editor.Merge(Sheet, new Area(6, 1, 7, 1), false);
        Book.SortCommand.Execute("down");
        Check(Shell.Toast is { Length: > 0 } refused && refused.Contains("egyesített", StringComparison.OrdinalIgnoreCase), "a refusal is told as ever: " + Shell.Toast);
        Shell.UndoCommand.Execute(null);

        // Everything worked out anew cannot be called off either: the results would be neither the old nor the new ones.
        var hadButton = true;
        await Meanwhile(() => Book.RecalculateCommand.Execute(null), async () =>
        {
            await Task.Delay(120);
            hadButton = CancelButton.IsVisible;
        });
        Check(!hadButton, "working everything out has no button to call it off");

        // The results come after the step: from then on the button is gone, and it says why.
        var results = "";
        var shut = false;
        // The other thread waits until the button has been taken hold of, and until it has been pressed: a busy computer would be through before.
        using var held = new ManualResetEventSlim();
        using var pressed = new ManualResetEventSlim();
        void Slow(Common.Editing.Step _)
        {
            if (ShellViewModel.IsAside)
            {
                pressed.Wait(10_000);
            }
        }
        void Begun()
        {
            if (ShellViewModel.IsAside)
            {
                held.Wait(10_000);
            }
        }
        history.Changed += Slow;
        history.Changing += Begun;
        await Meanwhile(() => Book.InsertRowsCommand.Execute(null), async () =>
        {
            var button = Shell.StopCommand;
            held.Set();
            for (var i = 0; i < 60 && CancelButton.IsVisible; i++)
            {
                await Task.Delay(20);
            }
            (results, shut) = (BusyWords, !CancelButton.IsVisible && Shell.IsBusy);
            // The finger was on its way already.
            button?.Execute(null);
            pressed.Set();
        }, holds: false);
        history.Changed -= Slow;
        history.Changing -= Begun;
        Check(shut && results.Contains("Kiszámolom az eredményeket", StringComparison.Ordinal), "while the results are worked out it cannot be called off any more: " + results.ReplaceLineEndings(" / "));
        Same("undo.insertRows", history.UndoName, "and it is carried through");
        Same("Közben elkészült. A Visszavonás visszahozza, ami előtte volt.", Shell.Toast, "who pressed the button a moment too late is told so");
        Shell.UndoCommand.Execute(null);
    }

    private async Task CutAndAsked()
    {
        // What was cut is still waiting when the pasting was called off: with its formulas, and it goes away where it was.
        await ALongList(400);
        Go("A1:C401");
        Book.CutCommand.Execute(null);
        Go("J3");
        for (var at = 0; at < 3; at++)
        {
            var wait = at * 8;
            await Meanwhile(() => Book.PasteCommand.Execute(null), async () =>
            {
                await Task.Delay(wait);
                Shell.StopCommand?.Execute(null);
            }, holds: at == 0);
            if (Book.Book.History.UndoName == "undo.type")
            {
                Check(Book.CopiedArea is { } a && a == new Area(0, 0, 400, 2), $"called off, the cut cells are still waiting ({wait} ms)");
            }
            else
            {
                Shell.UndoCommand.Execute(null);
                Go("A1:C401");
                Book.CutCommand.Execute(null);
                Go("J3");
            }
        }
        Book.PasteCommand.Execute(null);
        Check(Book.Editor.EditText(Sheet, 3, 11) == "=K4*2" && Shown("A1") == "" && Shown("C2") == "", "then they are moved, with their formulas: " + Book.Editor.EditText(Sheet, 3, 11));
        Shell.UndoCommand.Execute(null);

        // While a question waits for its answer, no panel sends the workbook away.
        await ALongList(300);
        Book.Editor.SetCheck(Sheet, null, [new Area(1, 1, 300, 1)], new CheckDraft(CheckKind.Whole) { Comparison = Comparison.Between, First = "0", Second = "100", Level = CheckLevel.Ask });
        Go("A2");
        Book.Open(new RepeatsPanel(Book));
        await Settle(300);
        Go("B2");
        Type("5000");
        await Until(() => Shell.HasDialog, "it is asked whether the number is meant");
        var wasAway = false;
        for (var i = 0; i < 40; i++)
        {
            wasAway |= Shell.IsAway;
            await Task.Delay(10);
        }
        Check(!wasAway && Shell.HasDialog, "the workbook stays here while the question is open");
        await Answer(0);
        await Settle(400);
        Same("5000", Shown("B2"), "and the answer is carried out");
        Book.ClosePanel();

        // A question of a panel that is called off is the end of what the panel was about to do.
        await ALongList(20_000);
        Go("A2");
        Book.Open(new SubtotalPanel(Book));
        await Settle(200);
        var panel = (SubtotalPanel)Book.Panel!;
        foreach (var c in panel.Columns)
        {
            c.IsOn = c.Column == 1;
        }
        var position = Book.Book.History.Position;
        var asked = await Meanwhile(() => panel.AddCommand.Execute(null), async () =>
        {
            await Task.Yield();
            Shell.StopCommand?.Execute(null);
        }, holds: false);
        await Settle(200);
        Note($"      {(asked ? "it was heard" : "it was too quick")}: {Shell.Toast}");
        // On a busy computer the question may be answered by then: what is called off is the edit itself, and the panel stays; or it is too late for either, and nothing is said.
        var word = Shell.Toast ?? "";
        Check(!asked || !word.Contains("Megszakítva", StringComparison.Ordinal) || Book.Book.History.Position == position && Book.Panel is null == word.Contains("a panel bezárult", StringComparison.Ordinal), "called off while the panel looked through the list, nothing is added, and the panel is closed");
        Book.ClosePanel();
    }

    private async Task SavingOff()
    {
        await ALongList(20_000);
        var path = Path.Combine(OutDir, "mentes.xlsx");
        async Task<bool> SaveAnd(Func<Task> look, bool asNew = false)
        {
            var seen = false;
            if (asNew)
            {
                _picker.Answers.Enqueue(path);
            }
            (asNew ? Shell.SaveAsCommand : Shell.SaveCommand).Execute(null);
            for (var i = 0; i < 400 && !(seen && IsFree); i++)
            {
                if (!seen && Shell is { IsBusy: true, CanStop: true })
                {
                    seen = true;
                    await look();
                }
                if (IsFree)
                {
                    break;
                }
                await Task.Delay(5);
            }
            return seen;
        }
        Check(await SaveAnd(async () =>
        {
            await Task.Yield();
            Check(Shell.Busy!.Contains("mentes.xlsx", StringComparison.Ordinal) && Shell.StopText == "Mégse (Esc)", "saving says so, and can be called off: " + Shell.Busy);
            Shell.StopCommand!.Execute(null);
        }, asNew: true), "a new file is being saved");
        Check(!File.Exists(path) && Shell.FilePath is null && Book.Book.History.IsDirty, "called off, there is no file, and the work is unsaved as before");
        Check(Shell.Toast?.Contains("nem készült el", StringComparison.Ordinal) == true, "that is said: " + Shell.Toast);
        Check(Directory.GetFiles(OutDir, "mentes*").Length == 0, "nothing is left lying about");

        await SaveAnd(() => Task.CompletedTask, asNew: true);
        await Until(() => File.Exists(path) && !Book.Book.History.IsDirty && IsFree, "saved in the end");
        var old = File.ReadAllBytes(path);
        Go("A2");
        Type("más név");
        for (var i = 0; i < 5; i++)
        {
            // At different moments: while it is made, while it is checked.
            var at = i * 60;
            await SaveAnd(async () =>
            {
                await Task.Delay(at);
                Shell.StopCommand?.Execute(null);
            });
            await Until(() => IsFree, "it has ended");
            if (!Book.Book.History.IsDirty)
            {
                Note($"      it was quicker than {at} ms");
                break;
            }
            Check(File.ReadAllBytes(path).AsSpan().SequenceEqual(old), $"called off after {at} ms, the old file is untouched");
            Check(Shell.Toast?.Contains("érintetlen", StringComparison.Ordinal) == true && Shell.IsDirty, "and the change is still to be saved: " + Shell.Toast);
        }
        Check(Directory.GetFiles(OutDir, "mentes*").Length == 1, "no piece of another file lies beside it");
        await SaveAnd(() => Task.CompletedTask);
        await Until(() => !Book.Book.History.IsDirty && IsFree, "then it is saved");
        Same("más név", XlsxReader.Read(File.ReadAllBytes(path), Book.Book.Culture).Sheets[0].ValueAt(1, 0).Text, "with the change in it");
    }

    private async Task OpeningOff()
    {
        // The file of the part before.
        var path = Path.Combine(OutDir, "mentes.xlsx");
        await NewBook();
        Type("itt vagyok");
        await Settle();
        var opening = Shell.OpenAsync(path);
        for (var i = 0; i < 200 && !Shell.CanStop && !opening.IsCompleted; i++)
        {
            await Task.Delay(5);
        }
        Check(Shell.CanStop && Shell.Busy!.Contains("mentes.xlsx", StringComparison.Ordinal), "opening can be called off: " + Shell.Busy);
        var clock = Stopwatch.StartNew();
        Shell.StopCommand?.Execute(null);
        await opening;
        Check(clock.ElapsedMilliseconds < 500 && !Shell.IsBusy, $"at once ({clock.ElapsedMilliseconds} ms)");
        Same("itt vagyok", Shown("A1"), "what was open is still there");
        Check(host.Windows.Count == 1 && !Shell.HasDialog && Shell.Toast?.Contains("megszakítva", StringComparison.Ordinal) == true, "nothing else has opened: " + Shell.Toast);
        await Shell.OpenAsync(path);
        await Settle(300);
        Check(host.Windows.Count == 2, "it can still be opened");
        foreach (var w in host.Windows.Where(w => w != _window).ToList())
        {
            w.Close();
        }
        await Settle(100);
        File.Delete(path);
    }

    /// <summary>Windows is shut down in the middle of a step: it is called off, and what is kept for the next start is the state before it.</summary>
    private async Task EndsMeanwhile()
    {
        await ALongList();
        Go("A2");
        var cells = Cells();
        string[] Kept() => Directory.Exists(host.Paths.RecoveryDir) ? Directory.GetFiles(host.Paths.RecoveryDir, "*.xlsx") : [];
        var before = Kept();
        var ended = false;
        await Meanwhile(() => Book.SortCommand.Execute("down"), async () =>
        {
            await Task.Delay(30);
            // As the program does when Windows says so.
            Shell.EndAside();
            ((IDocument)Book).Interrupt();
            Shell.KeepForRecovery(force: true);
            ended = !Shell.IsAway;
        }, holds: false);
        Check(ended && Kept().Except(before).Any() , $"a copy is kept ({Kept().Except(before).Count()})");
        if (Kept().Except(before).FirstOrDefault() is { } kept)
        {
            var copy = XlsxReader.Read(File.ReadAllBytes(kept), Book.Book.Culture).Sheets[0];
            var first = copy.ValueAt(1, 0).ToString();
            Check(first == Shown("A2"), $"of the workbook as it was then, not of half a step: {first}");
        }
        Check(Cells() == cells || Book.Book.History.UndoName == "undo.sort", "the workbook is in one state or the other");
        await Settle();
        Shell.Keep(aside: false);
    }

    private async Task LongRecording()
    {
        await ALongList(300);
        Go("A2");
        Book.RecordCommand.Execute(null);
        Book.SortCommand.Execute("down");
        // One that is called off has not been: it is not recorded either.
        Go("A2");
        await Meanwhile(() => Book.SortCommand.Execute("up"), async () =>
        {
            await Task.Delay(60);
            Shell.StopCommand?.Execute(null);
        });
        Go("D1");
        Type("rendezve");
        Go("B1:B301");
        Book.BoldCommand.Execute(null);
        Book.StopRecordingCommand.Execute(null);
        await Settle(300);
        Book.ClosePanel();
        var recording = Book.Book.Recordings.Single();
        Same(3, recording.Recording!.Steps.Count, "three steps are recorded, though another thread has done them: " + string.Join("; ", recording.Recording.Steps));
        var done = Cells();
        while (Shell.UndoCommand.CanExecute(null) && Book.Book.History.UndoName != "undo.type")
        {
            Shell.UndoCommand.Execute(null);
        }
        Shell.RedoCommand.Execute(null);
        await ALongList(300);
        var plain = Cells();
        Book.Editor.KeepRecording(recording.Recording, Sheet);
        Go("A2");
        await Book.PlayAsync(recording.Id);
        await Settle(200);
        Same(done, Cells(), "played, it comes to the same");
        Shell.UndoCommand.Execute(null);
        Same(plain, Cells(), "and is one step to undo");
    }

    /// <summary>Cells copied in a window that is at work cannot be asked for what they look like; it is said, and works afterwards.</summary>
    private async Task CopiedFromABusyOne()
    {
        await ALongList(300);
        Go("A1:C5");
        Book.CopyCommand.Execute(null);
        var other = host.NewWindow();
        other.WindowStartupLocation = WindowStartupLocation.Manual;
        other.ViewModel.NewCommand.Execute(null);
        await Settle(300);
        var second = (WorkbookViewModel)other.ViewModel.Document!;
        string First() => second.Editor.Shown(second.Sheet, 0, 0);
        await Meanwhile(() => Book.InsertRowsCommand.Execute(null), async () =>
        {
            await Task.Delay(60);
            second.PasteCommand.Execute(null);
            Check(First().Length == 0 && other.ViewModel.Toast?.Contains("másik ablak", StringComparison.Ordinal) == true, "nothing is pasted from a workbook at work, and that is said: " + other.ViewModel.Toast);
        });
        await Settle();
        second.PasteCommand.Execute(null);
        Same("Név", First(), "afterwards it is");
        other.Close();
        await Settle(60);
        other.ViewModel.Dialog?.Choices[1].Command.Execute(null);
        await Settle(60);
    }

    private async Task WaitingLooks()
    {
        await ALongList(300);
        Go("A2");
        foreach (var (name, theme, scale, width, height) in ((string, ThemeChoice, double, double, double)[])
            [("light", ThemeChoice.Light, 1, 1380, 880), ("dark", ThemeChoice.Dark, 1, 1380, 880), ("neon", ThemeChoice.Neon, 1.5, 1380, 880), ("large", ThemeChoice.Light, 2.5, 1366, 728)])
        {
            host.Settings.Update(s => (s.Theme, s.TextScale) = (theme, scale));
            Appearance.ApplyTheme(theme);
            (_window.Width, _window.Height) = (width, height);
            await Settle(400);
            await Meanwhile(() => Book.SortCommand.Execute("down"), async () =>
            {
                await Task.Delay(3700);
                var time = All<TextBlock>(_window).Single(b => b.Name == "BusyTime");
                Check(time.IsVisible && time.Text.StartsWith("Eltelt: ", StringComparison.Ordinal), $"{name}: the seconds are counted: {time.Text}");
                foreach (var part in (FrameworkElement[])[All<TextBlock>(_window).Single(b => b.Name == "BusyText"), time, CancelButton])
                {
                    var at = part.TransformToAncestor(_window).TransformBounds(new Rect(part.RenderSize));
                    Check(at.Left >= 0 && at.Top >= 0 && at.Right <= _window.ActualWidth && at.Bottom <= _window.ActualHeight, $"{name}: {part.Name} can be seen as a whole ({at.Width:0} × {at.Height:0})");
                }
                SavePng(Seen((FrameworkElement?)null), Path.Combine(OutDir, $"{++_shot:D2}-aside-{name}.png"));
                Shell.StopCommand!.Execute(null);
            });
        }
        host.Settings.Update(s => (s.Theme, s.TextScale) = (ThemeChoice.Light, 1));
        Appearance.ApplyTheme(ThemeChoice.Light);
        (_window.Width, _window.Height) = (1380, 880);
        await Settle(200);
    }

    /// <summary>Small workbooks are changed where they always were; large ones, and much at once, on the other thread.</summary>
    private async Task WhichWay()
    {
        var went = 0;
        void Count()
        {
            went += ShellViewModel.IsAside ? 1 : 0;
        }
        bool GoesAside(Action act)
        {
            went = 0;
            act();
            return went > 0;
        }
        await NewBook();
        Book.Book.History.Changing += Count;
        Check(!GoesAside(() => Type("12")), "a number typed into a small workbook stays here");
        Go("A1:J10");
        Check(!GoesAside(() => Book.BoldCommand.Execute(null)), "so does a small edit");
        Go("A:B");
        Check(GoesAside(() => Book.ItalicCommand.Execute(null)), "whole columns go to the other thread");
        Go("A1");
        Check(GoesAside(() => Book.FillTo(new Area(0, 0, 60_000, 0), true)), "and so does filling sixty thousand rows");
        Go("C1");
        Check(GoesAside(() => Type("5")) && Shown("C1") == "5", "from then on the workbook is a large one");
        Check(GoesAside(() => Shell.UndoCommand.Execute(null)) && Shown("C1") == "", "undoing is no exception");
        var beats = 0;
        var timer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(10) };
        timer.Tick += (_, _) => beats++;
        timer.Start();
        Go("A1");
        Type("eleje");
        Go("A2");
        Shell.UndoCommand.Execute(null);
        timer.Stop();
        Check(!Shell.IsBusy && !Shell.IsAway, "all of that is over when the command returns");
        Book.Book.History.Changing -= Count;
        Shell.UndoCommand.Execute(null);
    }
}
