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
using Matrix.Sheets.Shapes;
using Matrix.Sheets.UI.Panels;

namespace Matrix.App;

/// <summary>
/// A list of a million rows in the window: opened, looked through, changed, saved. It takes gigabytes and minutes, so it only runs when
/// it is asked for ("dev.sh big"); the file comes from the unit tests (BigFiles).
/// </summary>
internal sealed partial class UiTest
{
    /// <summary>
    /// Asks the window again and again, from another thread, whether it answers: as long as it does not, nothing on it moves, no key is heard,
    /// and after five seconds Windows says that the program does not respond.
    /// </summary>
    private sealed class Pulse : IDisposable
    {
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly Thread _thread;
        private volatile bool _ends;
        private long _asked;
        private long _longest;

        public Pulse(Dispatcher window)
        {
            _thread = new Thread(() =>
            {
                using var answered = new ManualResetEventSlim();
                while (!_ends)
                {
                    answered.Reset();
                    Interlocked.Exchange(ref _asked, _clock.ElapsedMilliseconds);
                    window.BeginInvoke(DispatcherPriority.Input, answered.Set);
                    while (!answered.Wait(50) && !_ends)
                    {
                    }
                    if (!_ends)
                    {
                        Note();
                    }
                    Thread.Sleep(5);
                }
            }) { IsBackground = true };
            _thread.Start();
        }

        /// <summary>The longest time without an answer, in milliseconds.</summary>
        public long Longest
        {
            get
            {
                Note();
                return Interlocked.Read(ref _longest);
            }
        }

        private void Note() => Interlocked.Exchange(ref _longest, Math.Max(Interlocked.Read(ref _longest), _clock.ElapsedMilliseconds - Interlocked.Read(ref _asked)));

        public void Dispose()
        {
            _ends = true;
            _thread.Join();
        }
    }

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
            using var pulse = new Pulse(Dispatcher.CurrentDispatcher);
            Lap();
            await run();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var ms = Lap();
            using var me = Process.GetCurrentProcess();
            Check(ms < limit, FormattableString.Invariant($"{what}: {ms:0} ms, the window stood still for {pulse.Longest:0} (memory {me.WorkingSet64 / 1_000_000} MB, at most {me.PeakWorkingSet64 / 1_000_000} MB)"));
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
        if (Environment.GetEnvironmentVariable("MATRIX_UI_ONLY") == "lists")
        {
            await BigLists(Took, Now);
            return;
        }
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

        // The same with lines under words: a dictionary that knows nothing, and takes its time for every text.
        var ownWords = host.Spelling;
        var emptyWords = new Matrix.Shell.TestSpelling();
        emptyWords.Words["hu-HU"] = [];
        host.Spelling = new VerySlowSpelling(emptyWords, 3);
        View.Grid.ScrollTo(0, 0);
        await Looked();
        Check(View.Grid.Lined.Count > 10, $"wrong words have lines ({View.Grid.Lined.Count})");
        await Steps("a turn of the wheel, with lines under words", 100, 60, 400, _ => View.Grid.ScrollRows(3));
        await Steps("a page down with them", 60, 90, 400, _ => View.Grid.Press(Key.PageDown, ModifierKeys.None));
        await Steps("the scroll bar pulled through with them", 60, 90, 400, i => View.Grid.ScrollTo(i * 17_000, 0));
        await Took("the lines of the last page", 3000, Looked);
        Check(View.Grid.Lined.Count > 10, $"are there ({View.Grid.Lined.Count})");
        Go("K3");
        await Took("a slip typed and put right", 1500, () => Now(() => Type("hgoy")));
        Same("hogy", Shown("K3"), "it is");
        Shell.UndoCommand.Execute(null);
        Shell.UndoCommand.Execute(null);
        Same("", Shown("K3"), "and gone again");
        host.Spelling = ownWords;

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
        Go("K1");
        await Took("a million rows grouped by a formula", 20_000, () => Now(() => Type("=GROUPBY(D:D;G:G;SZUM;3)")));
        var groups = Shown("L2");
        Check(Shown("K2") == "Fajta 1" && groups.Length > 6 && !Book.Editor.HasTablesBehind, $"and it is there: {Shown("K1")}, {Shown("K2")}: {groups}");
        // The first line of its kind that has a price.
        Go("E22");
        await Took("a number of its list typed", 6000, () => Now(() => Type("100000")));
        Check(Shown("L2") != groups || Book.Editor.HasTablesBehind, $"the groups follow, or say that they do not yet: {Shown("L2")}, {Book.Editor.HasTablesBehind}");
        await Took("that undone", 6000, () => Now(() => Shell.UndoCommand.Execute(null)));
        await Took("all worked out anew", 60_000, () => Now(() => Book.RecalculateCommand.Execute(null)));
        Same(groups, Shown("L2"), "and all is as before");
        Go("K1");
        await Took("the groups taken away", 3000, () => Now(() => Book.ClearCommand.Execute(null)));

        Go("I6");
        await Took("where that sum comes from", 2000, () => Now(() => Book.TraceCommand.Execute(null)));
        var trace = (TracePanel)Book.Panel!;
        Note("      " + string.Join("; ", trace.Sources.Select(s => s.Where + ": " + s.What)));
        Go("E5");
        await Took("what is worked out from a number", 2000, () => Settle(60));
        Note("      " + string.Join("; ", trace.Users.Select(s => s.Where)) + " " + trace.UsersNote);
        await Steps("a step with the arrow beside that panel", 30, 90, 500, _ => View.Grid.Press(Key.Down, ModifierKeys.None));
        Go("I6");
        await Took("that sum step by step", 3000, () => Now(() => Book.StepsCommand.Execute(null)));
        await Took("the panel to look for a number", 3000, () => Now(() => Book.GoalCommand.Execute(null)));
        var goal = (GoalPanel)Book.Panel!;
        // Of a million numbers none is offered: it is chosen in the sheet.
        Same(Loc.Get("Goal_NoInputs"), goal.NoInputs, "none of a million numbers is offered");
        Go("F5");
        await Settle(60);
        goal.TakeCommand.Execute("input");
        goal.Goal = "1310600000";
        await Took("a number found with a sum of a million", 65_000, async () =>
        {
            goal.SearchCommand.Execute(null);
            while (goal.Answer is null && goal.Problem is null)
            {
                await Task.Delay(30);
            }
        });
        Check(goal.CanSet && goal.Answer!.Contains("Megvan", StringComparison.Ordinal), "it is found: " + goal.Answer + goal.Problem);
        Book.Editor.DefineName("Mind", Sheet, new Area(0, 5, A1.MaxRows - 1, 5));
        await Took("the names, with how many formulas use them", 3000, () => Now(() => Book.NamesCommand.Execute(null)));
        Shell.UndoCommand.Execute(null);
        Book.ClosePanelCommand.Execute(null);

        // The new ones of the 34th round: an example, the words, a shape.
        Go("H2");
        Type(Shown("C2").Split(' ')[0]);
        Go("H3");
        await Took("the panel that learns from an example", 3000, () => Now(() => Book.FlashPanelCommand.Execute(null)));
        await Took("a million rows filled after it", 60_000, () => Now(() => Book.FlashCommand.Execute(null)));
        Same(Shown("C9").Split(' ')[0], Shown("H9"), "filled");
        await Took("that undone", 12_000, () => Now(() => Shell.UndoCommand.Execute(null)));
        Shell.UndoCommand.Execute(null);
        var windows = host.Spelling;
        var none = new Matrix.Shell.TestSpelling();
        none.Words["hu-HU"] = [];
        host.Spelling = none;
        await Took("the first wrong word", 8000, async () =>
        {
            Go("A1");
            Book.SpellingCommand.Execute(null);
            await Until(() => ((SpellingPanel)Book.Panel!).HasWord, "a word");
        });
        host.Spelling = windows;
        Book.ClosePanelCommand.Execute(null);
        Go("K5");
        await Took("a shape laid on it", 2000, () => Now(() => Book.AddShape("rightArrow", "Itt!", new ShapeDress())));
        await Took("and deleted", 2000, () => Now(() => Book.DeletePictureCommand.Execute(null)));
        Shell.UndoCommand.Execute(null);
        Shell.UndoCommand.Execute(null);

        // The window cut in two: the beginning and the end of the list at once.
        Go("A1");
        await Took("the window cut in two", 1500, () => Now(() => Book.CutWindowCommand.Execute("rows")));
        await Took("its lower part at the end of the list", 700, () => Now(() => View.Grid.ScrollPart(true, 1, A1.MaxRows - 12)));
        Same((0, A1.MaxRows - 12), (Book.Place.First(true, 0), Book.Place.First(true, 1)), "the first and the last rows are seen together");
        await Steps("the upper part scrolled", 40, 100, 400, _ => View.Grid.ScrollRows(3, 0));
        await Steps("the lower part scrolled", 40, 100, 400, _ => View.Grid.ScrollRows(-3, 1));
        View.Grid.BeginCutDrag(true, View.Grid.CutBarOf(true)!.Value.Top);
        await Steps("the bar dragged", 30, 100, 400, i => View.Grid.DragCut(150 + (i * 8)));
        await Took("and let go", 1500, () => Now(() => View.Grid.EndCutDrag(true)));
        await Took("the window made one again", 1500, () => Now(() => Book.CutWindowCommand.Execute("none")));
        for (var i = 0; i < 3; i++)
        {
            Shell.UndoCommand.Execute(null);
        }
        Check(!Book.IsWindowCut, "and all of it undone");
        await Took("pages asked for", 700, () => Now(() => Book.LookAtCommand.Execute(ViewKind.Pages)));
        Check(Sheet.ViewAs == ViewKind.Normal && Shell.Toast?.Contains("sornál hosszabb", StringComparison.Ordinal) == true, "so many pages are only shown in the preview, and that is said");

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
        for (var i = 0; i < 4; i++)
        {
            // The first time says little: memory is asked for, and other programs are at work as well.
            Book.ClosePanelCommand.Execute(null);
            await Settle(400);
            await Took("its panel opened again", 6000, () => Now(() => Book.Open(new FilterPanel(Book, 0, 2))));
        }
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

        await BigLists(Took, Now);

        // The copy for the worst case is made on the side: the window goes on meanwhile.
        Go("I6");
        Type("5");
        var copies = host.Paths.RecoveryDir;
        int Copies() => Directory.Exists(copies) ? Directory.GetFiles(copies, "*.json").Length : 0;
        await Took("a copy for the worst case begun", 1000, () => Now(() => Shell.Keep(aside: true)));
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

    /// <summary>What else can be done with a list as long as that: the panels that look through it, copying, replacing, and how soon it can be called off.</summary>
    private async Task BigLists(Func<string, double, Func<Task>, Task> took, Func<Action, Task> now)
    {
        // Called off: how long it takes until the workbook is as it was.
        async Task Off(string what, int after, Action start, Func<string> look)
        {
            await Settle(300);
            var (before, position) = (look(), Book.Book.History.Position);
            var pressed = new Stopwatch();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(after) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                if (Shell.StopCommand is { } stop)
                {
                    pressed.Start();
                    stop.Execute(null);
                }
            };
            timer.Start();
            start();
            timer.Stop();
            var ms = pressed.ElapsedMilliseconds;
            if (pressed.IsRunning && Shell.Toast == Loc.Get("Busy_TooLate"))
            {
                // The step was finished while the button was still to be seen: then it is carried through as a whole, and that is said.
                var isWhole = Book.Book.History.Position != position && look() != before;
                Shell.UndoCommand.Execute(null);
                Check(isWhole && look() == before && Book.Book.History.Position == position, $"{what}: after {after} ms it was just finished; it is said, and undone everything is as it was");
            }
            else if (pressed.IsRunning)
            {
                Check(look() == before && Book.Book.History.Position == position && ms < 10_000, $"{what}, called off after {after} ms: {ms} ms until it is as it was");
            }
            else
            {
                Note($"      {what}: after {after} ms there was nothing to call off any more");
                Shell.UndoCommand.Execute(null);
                Same(before, look(), "undone");
            }
        }
        string Look() => string.Join("|", ((int[])[2, 3, 500, 70_000, 900_000]).SelectMany(r => "ABCDEFG".Select(c => Shown($"{c}{r}")))) + Sheet.UsedArea;
        Go("C2");
        foreach (var after in (int[])[600, 2000, 4000, 6000])
        {
            await Off("sorting", after, () => Book.SortCommand.Execute("down"), Look);
        }
        Go("A3");
        foreach (var after in Environment.GetEnvironmentVariable("MATRIX_OFF") is { } times ? [.. times.Split(' ').Select(int.Parse)] : (int[])[700, 1800, 2000])
        {
            Go("A3");
            await Off("a row taken out", after, () => Book.DeleteRowsCommand.Execute(null), Look);
        }

        Go("C1:C1048576");
        await took("a column copied", 60_000, () => now(() => Book.CopyCommand.Execute(null)));
        Go("L1");
        await took("and pasted", 60_000, () => now(() => Book.PasteCommand.Execute(null)));
        Same(Shown("C900"), Shown("L900"), "it is there");
        await took("that undone", 60_000, () => now(() => Shell.UndoCommand.Execute(null)));
        Book.ForgetCopy();
        Go("A2");
        Book.ReplaceCommand.Execute(null);
        var find = (FindPanel)Book.Panel!;
        find.Text = "a";
        find.With = "á";
        await Settle(600);
        await took("a letter replaced everywhere", 90_000, () => now(() => find.ReplaceAllCommand.Execute(null)));
        Note("      " + Shell.Toast);
        await took("that undone", 60_000, () => now(() => Shell.UndoCommand.Execute(null)));
        Book.ClosePanel();
        Go("C2");
        async Task Panel(string what, Func<PanelViewModel> make)
        {
            await took(what, 60_000, () => now(() => Book.Open(make())));
            await Settle(400);
        }
        await Panel("the panel for sorting", () => new SortPanel(Book));
        await Panel("the panel for repeats", () => new RepeatsPanel(Book));
        var repeats = (RepeatsPanel)Book.Panel!;
        await took("another choice on it", 60_000, () => now(() =>
        {
            foreach (var c in repeats.Columns)
            {
                c.IsOn = c.Column == 2;
            }
        }));
        await took("the repeats taken out", 90_000, () => now(() => repeats.RemoveCommand.Execute(null)));
        Note("      " + Shell.Toast + " " + Sheet.UsedArea);
        await took("that undone", 60_000, () => now(() => Shell.UndoCommand.Execute(null)));
        await Panel("the panel for sums by groups", () => new SummaryPanel(Book));
        await Panel("the panel for subtotals", () => new SubtotalPanel(Book));
        await Panel("the panel for a pivot table", () => new PivotPanel(Book));
        await Panel("the panel to divide a column", () => new SplitPanel(Book));
        await Panel("the panel for a table", () => new TablePanel(Book));
        Book.ClosePanel();
        // (A table of a million rows is refused on purpose.)
        await took("a table made of a hundred thousand rows", 60_000, () => now(() => Book.DoInTable(() => Book.Editor.MakeTable(Sheet, new Area(0, 0, 100_000, 6), true))));
        Check(Book.CurrentTable?.Area.Rows == 100_001, "it is one: " + Shell.Toast);
        await took("that undone", 60_000, () => now(() => Shell.UndoCommand.Execute(null)));
        Book.ClosePanel();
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
