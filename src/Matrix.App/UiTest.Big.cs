// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows.Input;
using System.Windows.Threading;
using Matrix.Common.Localization;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI.Panels;

namespace Matrix.App;

/// <summary>
/// A list of a million rows in the window: opened, looked through, changed, saved. It takes gigabytes and minutes, so it only runs when
/// it is asked for ("dev.sh big"); the file comes from the unit tests (BigFiles).
/// </summary>
internal sealed partial class UiTest
{
    private async Task Big()
    {
        var path = Path.Combine(OutDir, "..", "big-rows.xlsx");
        if (!File.Exists(path))
        {
            Check(false, "the big file is there: " + Path.GetFullPath(path));
            return;
        }
        var clock = Stopwatch.StartNew();
        double Lap()
        {
            var ms = clock.Elapsed.TotalMilliseconds;
            clock.Restart();
            return ms;
        }
        async Task Took(string what, double limit, Func<Task> run)
        {
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Lap();
            await run();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var ms = Lap();
            using var me = Process.GetCurrentProcess();
            Check(ms < limit, FormattableString.Invariant($"{what}: {ms:0} ms (memory {me.WorkingSet64 / 1_000_000} MB, at most {me.PeakWorkingSet64 / 1_000_000} MB)"));
        }
        Task Now(Action act)
        {
            act();
            return Task.CompletedTask;
        }
        // Every step is drawn before the next one, as when a key is held down.
        async Task Steps(string what, int count, double average, double longest, Action<int> step)
        {
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            double all = 0, most = 0;
            for (var i = 0; i < count; i++)
            {
                Lap();
                step(i);
                await Dispatcher.Yield(DispatcherPriority.Background);
                var ms = Lap();
                all += ms;
                most = Math.Max(most, ms);
            }
            Check(all / count < average && most < longest, FormattableString.Invariant($"{what}: {all / count:0.0} ms each, {most:0} ms at most"));
        }

        await Took("opened", 60_000, () => Shell.OpenAsync(path));
        Same(A1.MaxRows, Sheet.UsedArea.Rows, "all of it");
        await Shot("big-top");
        await Steps("a turn of the wheel", 100, 60, 400, _ => View.Grid.ScrollRows(3));
        await Steps("a page down", 60, 90, 400, _ => View.Grid.Press(Key.PageDown, ModifierKeys.None));
        await Steps("the scroll bar pulled through", 60, 90, 400, i => View.Grid.ScrollTo(i * 17_000, 0));
        await Took("to the end", 1000, () => Now(() => View.Grid.Press(Key.End, ModifierKeys.Control)));
        await Shot("big-end");
        await Took("back to the beginning", 1000, () => Now(() => View.Grid.Press(Key.Home, ModifierKeys.Control)));
        await Took("down the column", 1000, () => Now(() => View.Grid.Press(Key.Down, ModifierKeys.Control)));
        await Took("and up", 1000, () => Now(() => View.Grid.Press(Key.Up, ModifierKeys.Control)));
        Go("C3");
        await Steps("a step with the arrow", 40, 60, 400, _ => View.Grid.Press(Key.Down, ModifierKeys.None));

        Go("F2");
        await Took("the column selected", 1500, () => Now(() => View.Grid.Press(Key.Space, ModifierKeys.Control)));
        await Took("its sum is there", 3000, () => Until(() => Book.Sums.Length > 0, "a sum"));
        Note("      " + Book.Sums);
        Go("A1");
        await Took("everything selected", 1500, () => Now(() => View.Grid.Press(Key.A, ModifierKeys.Control)));
        await Took("the sum of it", 6000, () => Until(() => Book.Sums.Length > 0, "a sum"));

        Go("E5");
        await Took("a number typed, twenty sums follow", 3000, () => Now(() => Type("1000")));
        await Took("that undone", 3000, () => Now(() => Shell.UndoCommand.Execute(null)));
        Go("I5");
        await Took("a text typed beside it", 1500, () => Now(() => Type("megjegyzés")));
        await Took("a sum of the whole column typed", 3000, () => Now(() => Type("=SZUM(F:F)")));
        await Took("a condition for the whole column", 3000, () => Now(() => Type("=DARABTELI(C:C;C2)")));

        Go("G2");
        View.Grid.Press(Key.Space, ModifierKeys.Control);
        await Took("a whole column made bold", 6000, () => Now(() => Book.BoldCommand.Execute(null)));
        await Took("that undone", 6000, () => Now(() => Shell.UndoCommand.Execute(null)));
        Go("C2");
        await Took("sorted", 20_000, () => Now(() => Book.SortCommand.Execute("down")));
        await Took("that undone", 20_000, () => Now(() => Shell.UndoCommand.Execute(null)));
        Go("C2");
        await Took("the filter put on", 6000, () => Now(() => Book.ToggleFilterCommand.Execute(null)));
        await Took("its panel opened", 6000, () => Now(() => Book.Open(new FilterPanel(Book, 0, 2))));
        await Took("filtered", 10_000, () => Now(() => Book.Editor.SetFilter(Sheet, new Area(0, 0, Sheet.UsedArea.Row2, 6), null, 2, new FilterChoice { Rules = [new FilterRule("equal", Shown("C3")[..3] + "*")] })));
        await Shot("big-filtered");
        await Steps("a turn of the wheel in the filtered list", 60, 90, 500, _ => View.Grid.ScrollRows(3));
        await Took("all shown again", 10_000, () => Now(() => Book.ShowAllCommand.Execute(null)));
        Book.ClosePanelCommand.Execute(null);
        // The sheet is full to its last row: one has to go before another can come.
        Go("A3");
        var third = Shown("A3");
        await Took("a row taken out", 12_000, () => Now(() => Book.DeleteRowsCommand.Execute(null)));
        Check(Shown("A3") != third && Sheet.UsedArea.Rows == A1.MaxRows - 1, "it is gone");
        await Took("a row put in", 12_000, () => Now(() => Book.InsertRowsCommand.Execute(null)));
        Check(Shown("A3").Length == 0 && Sheet.UsedArea.Rows == A1.MaxRows, "it is there");
        await Took("that undone", 12_000, () => Now(() => Shell.UndoCommand.Execute(null)));
        Shell.UndoCommand.Execute(null);
        Same(third, Shown("A3"), "as it was");
        Book.FindCommand.Execute(null);
        await Took("a text looked for that is not there", 15_000, async () =>
        {
            ((FindPanel)Book.Panel!).Text = "nincs ilyen";
            await Task.Delay(400);
        });
        Book.ClosePanelCommand.Execute(null);

        // The copy for the worst case is made on the side: the window goes on meanwhile.
        Go("I6");
        Type("5");
        var copies = host.Paths.RecoveryDir;
        int Copies() => Directory.Exists(copies) ? Directory.GetFiles(copies, "*.json").Length : 0;
        Shell.Keep(aside: true);
        await Steps("a turn of the wheel while a copy is made", 60, 90, 1500, _ => View.Grid.ScrollRows(3));
        await Took("the copy is there", 60_000, () => Until(() => Copies() > 0, "a copy"));
        Type("7");
        Shell.Keep(aside: true);
        await Took("a number typed while one is made", 3000, () => Now(() => Type("6")));

        var saved = Path.Combine(OutDir, "..", "big-saved.xlsx");
        _picker.Answers.Enqueue(saved);
        await Took("saved and checked", 60_000, async () =>
        {
            Shell.SaveAsCommand.Execute(null);
            for (var i = 0; i < 4000 && !(File.Exists(saved) && !Book.Book.History.IsDirty && IsFree); i++)
            {
                await Task.Delay(30);
            }
        });
        Check(!Book.Book.History.IsDirty, "it is saved");
        File.Delete(saved);
    }

    /// <summary>The copy for the worst case is made in the background. Whoever goes on working stops it, and it never holds half of a change.</summary>
    private async Task CopiesOnTheSide()
    {
        await NewBook();
        Book.Book.History.Run("test", () =>
        {
            for (var r = 0; r < 60_000; r++)
            {
                Book.Editor.SetInput(Sheet, r, 0, (r % 977).ToString(CultureInfo.InvariantCulture));
                Book.Editor.SetInput(Sheet, r, 1, r % 3 == 0 ? $"=A{r + 1}*2" : $"szöveg {r}");
            }
        });
        var copies = host.Paths.RecoveryDir;
        List<string> Copies() => Directory.Exists(copies) ? [.. Directory.GetFiles(copies, "*.xlsx")] : [];
        var kept = Copies();
        string? Mine() => Copies().Except(kept).FirstOrDefault();
        Go("D1");
        var stopped = 0;
        for (var i = 1; i <= 8 && Mine() is null; i++)
        {
            Shell.Keep(aside: true);
            Type($"{i}");
            Go("D1");
            await Settle(30);
            stopped = i;
        }
        // A quick machine may have it ready before the first number; then nothing had to be stopped.
        Check(stopped <= 5, $"who goes on typing stops a copy at first, but not for ever: {stopped}");
        await Until(() => Mine() is not null && IsFree, "a copy is there");
        await Settle(300);
        var copy = Matrix.Sheets.Files.XlsxReader.Read(await File.ReadAllBytesAsync(Mine()!), Book.Book.Culture);
        // It was made of the state before the number that waited for it.
        Same($"{(stopped > 1 ? stopped - 1 : "")}|{Shown("A60000")}|{Book.Book.Sheets[0].ValueAt(59_997, 1)}", $"{copy.Sheets[0].ValueAt(0, 3)}|{copy.Sheets[0].ValueAt(59_999, 0)}|{copy.Sheets[0].ValueAt(59_997, 1)}", "the copy holds one state of the workbook");
        Shell.Keep(aside: true);
        Book.RecalculateCommand.Execute(null);
        Shell.UndoCommand.Execute(null);
        Shell.Keep(aside: true);
        var path = Path.Combine(OutDir, "side.xlsx");
        _picker.Answers.Enqueue(path);
        Shell.SaveAsCommand.Execute(null);
        await Until(() => File.Exists(path) && !Book.Book.History.IsDirty && IsFree, "saved while a copy is made");
        await Settle(600);
        Check(Mine() is null, $"no copy is left once it is saved: {Mine()}");
        Type("100");
        Shell.Keep(aside: true);
        await NewBook();
        await Settle(600);
        Check(Mine() is null, $"nor when the window is closed without saving: {Mine()}");
        File.Delete(path);
    }
}
