// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Matrix.Common.Settings;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI;
using Matrix.Sheets.UI.Panels;
using Matrix.Sheets.UI.Printing;
using Matrix.Shell.Views;

namespace Matrix.App;

/// <summary>
/// The program tries itself out: real windows, the real toolbar and grid, files it writes itself. Pictures and a report
/// go into the data folder. <c>--part a</c> (a to z) runs one part only, so the parts can run side by side.
/// A file named sample.xlsx or sample.xlsm in the data folder (written by the unit tests) is opened as well.
/// </summary>
internal sealed partial class UiTest(ShellHost host)
{
    private readonly TestFilePicker _picker = new();
    private int _failed;
    private int _checks;
    private int _shot;
    private MainWindow _window = null!;

    private string OutDir { get; } = Path.Combine(host.Paths.DataDir, "ui-test");

    private ShellViewModel Shell => _window.ViewModel;

    private WorkbookViewModel Book => (WorkbookViewModel)Shell.Document!;

    private WorkbookView View => Book.SheetView;

    private Sheet Sheet => Book.Sheet;

    public async Task StartAsync()
    {
        try
        {
            Directory.CreateDirectory(OutDir);
            foreach (var f in Directory.GetFiles(OutDir))
            {
                File.Delete(f);
            }
            Note("      desktop: " + TestDesktop.NameOfThis());
            EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.SizeChangedEvent, new SizeChangedEventHandler((w, _) => KeepUp((Window)w)));
            host.Picker = _picker;
            host.Settings.Update(s => (s.Language, s.Theme, s.TextScale) = ("hu", ThemeChoice.Light, 1));
            Loc.Instance.SetLanguage("hu");
            Appearance.ApplyTheme(ThemeChoice.Light);
            if (Environment.GetEnvironmentVariable("MATRIX_ASIDE") == "2")
            {
                // The window goes on during every edit, however short: whatever may come in between comes in between.
                (WorkbookViewModel.AlwaysAside, ShellViewModel.Patience, ShellViewModel.TypingPatience) = (true, 0, 0);
            }
            // The bar about a missing dictionary would come in every part of the test on a computer without a Hungarian one; it has a part of its own.
            host.Settings.UpdateModule("sheets", new SheetsSettings { ToldMissing = ["hu-HU", "en-US"] });
            _window = host.NewWindow();
            _window.WindowStartupLocation = WindowStartupLocation.Manual;
            (_window.Width, _window.Height) = (1380, 880);
            await Settle(500);
            var args = Environment.GetCommandLineArgs();
            var part = Array.IndexOf(args, "--part") is >= 0 and var i && i + 1 < args.Length ? args[i + 1] : "abcefghijklmnopqrstuvxyz123456789+=%d";
            if (part.Contains('a'))
            {
                await Part("typing", Typing);
                await Part("mouse", MouseWork);
                await Part("format", Formatting);
                await Part("lists", Lists);
                await Part("rules", Rules);
            }
            if (part.Contains('b'))
            {
                await Part("files", Files);
                await Part("sample", Sample);
                await Part("printing", Printing);
            }
            if (part.Contains('c'))
            {
                await Part("looks", Looks);
                await Part("sheets", Sheets);
            }
            if (part.Contains('e'))
            {
                await Part("choices", Choices);
            }
            if (part.Contains('f'))
            {
                await Part("tables", Tables);
            }
            if (part.Contains('g'))
            {
                await Part("notes", Notes);
                await Part("links", Links);
                await Part("strange", Strange);
                await Part("foreign", Foreign);
                await Part("pictures", Pictures);
                await Part("pieces", Pieces);
                await Part("objects", ObjectLooks);
            }
            if (part.Contains('h'))
            {
                await Part("charts", Charts);
                await Part("chart looks", ChartLooks);
            }
            if (part.Contains('i'))
            {
                await Part("making charts", ChartMaking);
                await Part("changing charts", ChartChanging);
                await Part("foreign charts", ForeignCharts);
                await Part("chart panels", ChartPanelLooks);
                await Part("small charts", Sparks);
            }
            if (part.Contains('j'))
            {
                await Part("small window", () => Surface("laptop"));
            }
            if (part.Contains('k'))
            {
                await Part("large window", () => Surface("monitor"));
            }
            if (part.Contains('l'))
            {
                await Part("handling", Handling);
            }
            if (part.Contains('m'))
            {
                await Part("money", Money);
            }
            if (part.Contains('n'))
            {
                await Part("pivot tables", Pivots);
            }
            if (part.Contains('o'))
            {
                await Part("macros", Macros);
            }
            if (part.Contains('p'))
            {
                await Part("more macros", MoreMacros);
            }
            if (part.Contains('q'))
            {
                await Part("written macros", Written);
            }
            if (part.Contains('r'))
            {
                await Part("macros of Excel", ExcelMacros);
            }
            if (part.Contains('s'))
            {
                await Part("looks of the page for them", VbaLooks);
            }
            if (part.Contains('t'))
            {
                await Part("running macros of Excel", ExcelMacrosRun);
            }
            if (part.Contains('u'))
            {
                await Part("forms", Forms);
            }
            if (part.Contains('v'))
            {
                await Part("linked tables", Relations);
            }
            if (part.Contains('y'))
            {
                await Part("final review", FinalReview);
            }
            if (part.Contains('z'))
            {
                await Part("passwords", Passwords);
            }
            if (part.Contains('1'))
            {
                await Part("old workbooks", OldFiles);
            }
            if (part.Contains('2'))
            {
                await Part("slicers", Slicers);
            }
            if (part.Contains('3'))
            {
                await Part("windows and classes of macros of Excel", ExcelForms);
            }
            if (part.Contains('4'))
            {
                await Part("windows of macros of Excel at work", ExcelWindows);
            }
            if (part.Contains('5'))
            {
                await Part("paper", PaperWork);
            }
            if (part.Contains('6'))
            {
                await Part("lists", ListWork);
            }
            if (part.Contains('7'))
            {
                await Part("files of other programs", ForeignFiles);
            }
            if (part.Contains('8'))
            {
                await Part("newer charts", NewCharts);
            }
            if (part.Contains('9'))
            {
                await Part("protection, letters, styles, boxes", Locks);
            }
            if (part.Contains('@'))
            {
                await Part("shapes, filling by example, spelling", Shapes);
            }
            if (part.Contains('+'))
            {
                await Part("where numbers come from, names", Numbers);
            }
            if (part.Contains('x'))
            {
                await Part("keys and screen reader", Access);
            }
            if (part.Contains('='))
            {
                await Asides();
            }
            if (part.Contains('!'))
            {
                await Part("review of 0.3.0", Review);
            }
            if (part.Contains('%'))
            {
                await Part("several sheets together, and added up", Together);
            }
            if (part.Contains('_'))
            {
                await Part("groups, calculations and totals in pivot tables", PivotParts);
            }
            if (part.Contains('~'))
            {
                await Part("charts of pivot tables", PivotCharts);
            }
            if (part.Contains('#'))
            {
                await Part("cells to check, formulas shown, numbers out of other files", Checking);
            }
            if (part.Contains(','))
            {
                await Part("what if: cases, tables, looking ahead", WhatIf);
            }
            if (part.Contains('^'))
            {
                await Part("spelling while typing", WordsWhileTyping);
            }
            if (part.Contains(';'))
            {
                await Part("kinds of charts one does not meet every day", RareCharts);
            }
            if (part.Contains('-'))
            {
                await Part("groups made by formulas, formulas that take long", Groupings);
            }
            if (part.Contains('{'))
            {
                await Part("the window cut in two, pages on the screen, the whole screen", Views);
            }
            if (part.Contains('W'))
            {
                await Part("views where nobody looks, a random walk among them", ViewsAgain);
            }
            if (part.Contains('&'))
            {
                await Part("the same where it is not usual", ViewsElsewhere);
            }
            if (part.Contains('}'))
            {
                await Part("macros of Excel that start by themselves", ExcelStarts);
            }
            if (part.Contains(')'))
            {
                await Part("macros of Excel and other workbooks", ExcelOthers);
            }
            if (part.Contains('('))
            {
                await Part("macros of Excel that start at the worst moment", StartsAtWorst);
            }
            if (part.Contains('['))
            {
                await Part("macros of Excel that want a workbook at the worst moment", LendingAtWorst);
            }
            if (part.Contains(']'))
            {
                await Part("diagrams of words, icons, tied lines, groups", Drawings);
            }
            if (part.Contains('L'))
            {
                await Part("windows that cannot be drawn, rules that never end, the largest letters", LastWork);
            }
            if (part.Contains('R'))
            {
                await Part("macros that start by themselves, forms and two windows at the worst moment", LastCorners);
            }
            if (part.Contains('Q'))
            {
                await Part("keys pressed while the window is busy, pages at the end", WhileBusy);
            }
            if (part.Contains('P'))
            {
                await Part("somebody who presses everything", PressedByHand);
            }
            if (part.Contains('w'))
            {
                await Part("a million rows", Big);
            }
            if (part.Contains('0'))
            {
                await Part("a folder on paper", PrintFolder);
            }
            if (part.Contains('d'))
            {
                await Part("speed", Speed);
                await Part("very long macros of Excel", LongMacros);
            }
            Check(host.UnexpectedErrors == 0, $"no unexpected errors ({host.UnexpectedErrors})");
            if (Matrix.Sheets.UI.WorkbookViewModel.AlwaysAside)
            {
                Note("      every edit was done on another thread");
            }
            Check(_near.IsEmpty, $"nobody looks at a workbook that another thread is changing ({_near.Sum(n => n.Value)})" + string.Concat(_near.OrderByDescending(n => n.Value).Select(n => $"\n      {n.Value} times: {n.Key}")));
        }
        catch (Exception e)
        {
            Check(false, "the test ran to its end: " + e);
        }
        Note($"{_checks} checks, {_failed} failed");
        host.Dispose();
        DrawnPdf.EndIfUsed(_failed == 0 ? 0 : 1);
        Environment.Exit(_failed == 0 ? 0 : 1);
    }

    /// <summary>Who has looked at a workbook while another thread was changing it.</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> _near = new();

    private bool _hearsCircles, _makesCircles;
    private readonly List<string> _circles = [];

    private async Task Part(string name, Func<Task> run)
    {
        Note("== " + name);
        if (!_hearsCircles)
        {
            _hearsCircles = true;
            ObservableObject.Circled += what =>
            {
                _circles.Add(what);
                Check(_makesCircles, "a list has set itself off again and again: " + what);
            };
        }
        Matrix.Sheets.Model.Workbook.Trespassed ??= () =>
        {
            // The way from the window to it, without what WPF does in between.
            var way = Environment.StackTrace.Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("at Matrix.", StringComparison.Ordinal)).Skip(2).TakeWhile(l => !l.Contains(".GoOnUntil(", StringComparison.Ordinal)).Select(l => l[3..].Split('(')[0].Split('.')[^1]);
            _near.AddOrUpdate(string.Join(" < ", way.Take(12)), 1, (_, n) => n + 1);
        };
        try
        {
            await run();
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Check(false, $"{name} ran to its end: {e}");
        }
    }

    // ---- Helpers ----

    private void Check(bool ok, string what)
    {
        _checks++;
        _failed += ok ? 0 : 1;
        Note((ok ? "ok    " : "FAIL  ") + what);
        if (!ok)
        {
            Note("      " + Around());
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LastInput info);

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct LastInput
    {
        public uint Size, Time;
    }

    /// <summary>
    /// What may have come in between from outside: somebody working at the computer holds a key down (it counts for keys that are pressed here as well), or has got hold of the window. Only
    /// whether, and since when; not which key.
    /// </summary>
    private string Around()
    {
        var last = new LastInput { Size = 8 };
        var idle = GetLastInputInfo(ref last) ? unchecked((uint)Environment.TickCount - last.Time) : 0;
        return $"held: {Keyboard.Modifiers}; the computer was used {idle} ms ago; the window: {_window.Width:0}x{_window.Height:0}, {_window.WindowState}, active {_window.IsActive}, mouse over it {_window.IsMouseOver}";
    }

    private readonly HashSet<Window> _keptUp = [];

    /// <summary>No test puts a window away, and one that is away has no keyboard: whoever does it from outside is told of, and the window comes back.</summary>
    private void KeepUp(Window window)
    {
        if (!_keptUp.Add(window))
        {
            return;
        }
        window.Closed += (_, _) => _keptUp.Remove(window);
        window.StateChanged += (_, _) =>
        {
            if (window.WindowState == WindowState.Minimized)
            {
                var own = new System.Diagnostics.StackTrace().GetFrames().Select(f => f.GetMethod()?.DeclaringType?.FullName + "." + f.GetMethod()?.Name).Where(n => n.StartsWith("Matrix.", StringComparison.Ordinal) && !n.Contains(nameof(KeepUp), StringComparison.Ordinal)).Take(6);
                Note($"      put away on the desktop {TestDesktop.NameOfThis()}: {window.Title}; on the way: {string.Join(" < ", own)}");
                window.Dispatcher.BeginInvoke(() => window.WindowState = WindowState.Normal);
            }
        };
    }

    /// <summary>Written line by line, so the report tells where a test that never ended was.</summary>
    private void Note(string line) => File.AppendAllText(Path.Combine(OutDir, "report.txt"), line + "\n");

    private void Same(object? expected, object? actual, string what) => Check(Equals(expected, actual), Equals(expected, actual) ? what : $"{what}: expected [{expected}], got [{actual}]");

    private static async Task Settle(int ms = 120)
    {
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        await Task.Delay(ms);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        // The window may be idle because another thread is at work for it.
        while (ShellHost.Current?.Windows.Any(w => w.ViewModel.IsAway) == true)
        {
            await Task.Delay(5);
        }
    }

    private static void SavePng(BitmapSource picture, string path)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(picture));
        using var file = File.Create(path);
        encoder.Save(file);
    }

    private async Task Shot(string name, FrameworkElement? of = null)
    {
        await Settle();
        SavePng(Seen(of), Path.Combine(OutDir, $"{++_shot:D2}-{name}.png"));
    }

    private RenderTargetBitmap Seen(FrameworkElement? of)
    {
        var root = of ?? (FrameworkElement)_window.Content;
        var dpi = VisualTreeHelper.GetDpi(root);
        var area = root.LayoutTransform is { } t && of is null ? t.TransformBounds(new Rect(root.RenderSize)) : new Rect(root.RenderSize);
        var bitmap = new RenderTargetBitmap(Math.Max(1, (int)Math.Ceiling(area.Width * dpi.DpiScaleX)), Math.Max(1, (int)Math.Ceiling(area.Height * dpi.DpiScaleY)), 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Appearance.Brush("MxWindowBrush"), null, area);
            dc.DrawRectangle(new VisualBrush(root) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = area }, null, area);
        }
        bitmap.Render(visual);
        return bitmap;
    }

    /// <summary>How many points of the sheet have exactly this colour, as it is drawn now.</summary>
    private int Dots(Color c)
    {
        var picture = Seen(View.Grid);
        var all = new int[picture.PixelWidth * picture.PixelHeight];
        picture.CopyPixels(all, picture.PixelWidth * 4, 0);
        var wanted = unchecked((int)(0xFF000000 | ((uint)c.R << 16) | ((uint)c.G << 8) | c.B));
        return all.Count(x => x == wanted);
    }

    private static IEnumerable<T> All<T>(DependencyObject root)
        where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t)
            {
                yield return t;
            }
            foreach (var below in All<T>(child))
            {
                yield return below;
            }
        }
    }

    private async Task Answer(int choice)
    {
        for (var i = 0; i < 100 && Shell.Dialog is null; i++)
        {
            await Task.Delay(30);
        }
        if (Shell.Dialog is not { } d)
        {
            Check(false, "a question was asked");
            return;
        }
        Note($"      asked: {d.Title}");
        (choice < 0 ? d.CloseCommand : d.Choices[choice].Command).Execute(null);
        await Settle(60);
    }

    /// <summary>A save has come to its very end: for a moment after the work is done its command still takes no other.</summary>
    private bool IsFree => !Shell.IsBusy && Shell.SaveCommand.CanExecute(null) && Shell.SaveAsCommand.CanExecute(null);

    private async Task Until(Func<bool> done, string what)
    {
        for (var i = 0; i < 300 && !done(); i++)
        {
            await Task.Delay(30);
        }
        Check(done(), what);
    }

    private string Shown(string cell)
    {
        A1.TryRange(cell, out var a);
        return Book.Editor.Shown(Sheet, a.Row1, a.Col1);
    }

    /// <summary>The same with plain spaces between the thousands.</summary>
    private string Money(string cell) => Shown(cell).Replace((char)160, ' ').Replace((char)0x202F, ' ');

    private void Go(string range)
    {
        A1.TryRange(range, out var a);
        Book.Place.Select(a);
    }

    /// <summary>Types as the keyboard would: into the active cell, finished with a key.</summary>
    private void Type(string text, Key end = Key.Enter)
    {
        View.Grid.Editor.Begin(text, enterMode: true);
        View.Grid.Editor.OnKey(end, ModifierKeys.None);
    }

    private void Fill(string at, params object[][] rows)
    {
        Go(at);
        var first = Book.Place.Active;
        for (var r = 0; r < rows.Length; r++)
        {
            for (var c = 0; c < rows[r].Length; c++)
            {
                Book.Editor.SetInput(Sheet, first.Row + r, first.Col + c, Convert.ToString(rows[r][c], Book.Book.Culture)!);
            }
        }
    }

    private async Task NewBook()
    {
        if (Shell.Document is not null)
        {
            // The same window again: what is in it is thrown away.
            var old = _window;
            _window = host.NewWindow();
            _window.WindowStartupLocation = WindowStartupLocation.Manual;
            (_window.Width, _window.Height) = (1380, 880);
            old.Close();
            await Settle(60);
            Same(old.ViewModel.Document?.History.IsDirty == true, old.ViewModel.HasDialog, "closing a window asks only when something is not saved");
            old.ViewModel.Dialog?.Choices[1].Command.Execute(null);
            await Settle(60);
            Check(!host.Windows.Contains(old), "the window is closed");
        }
        Shell.NewCommand.Execute(null);
        await Until(() => Shell.Document is not null && Shell.IsDocumentShown, "a new workbook opened");
        await Settle(250);
    }

    // ---- The parts ----

    private async Task Typing()
    {
        await Shot("start");
        await NewBook();
        await Shot("empty");
        Go("A1");
        Type("Tétel", Key.Tab);
        Type("Ár", Key.Tab);
        Type("Darab", Key.Tab);
        Type("Összesen");
        Same("A2", Book.Place.Active.ToString(), "Enter after Tab goes back to the first column");
        Fill("A2", ["Alma", "450", "3"], ["Kenyér", "890", "1"], ["Tej", "399,5", "4"]);
        Go("D2");
        View.Grid.Editor.Begin("=", enterMode: true);
        // The formula is put together with the mouse and the keyboard.
        View.Grid.Editor.PointTo(new CellPos(1, 1), false);
        Same("=B2", View.Grid.Editor.Text, "a click puts the address into the formula");
        View.Grid.Editor.Box.AppendText("*");
        View.Grid.Editor.Box.CaretIndex = View.Grid.Editor.Box.Text.Length;
        View.Grid.Editor.PointTo(new CellPos(1, 2), false);
        await Shot("formula");
        View.Grid.Editor.OnKey(Key.Enter, ModifierKeys.None);
        Same("1350", Shown("D2"), "=B2*C2");
        Go("D2");
        Book.FillTo(new Area(1, 3, 3, 3), false);
        Same("1598", Shown("D4"), "filled down");
        Go("D5");
        Book.SumCommand.Execute("SUM");
        await Settle();
        Same("=SZUM(D2:D4)", View.Grid.Editor.Text, "the sum button offers the numbers above");
        View.Grid.Editor.OnKey(Key.Enter, ModifierKeys.None);
        Same("3838", Shown("D5"), "sum");
        Go("E2");
        View.Grid.Editor.Begin("=sz", enterMode: true);
        await Settle();
        Check(View.Grid.Editor.IsListOpen && View.Grid.Editor.Suggestions.Any(s => s.Name == "SUM" || s.OtherName.Contains("SZUM", StringComparison.Ordinal)), "functions are offered while typing");
        await Shot("functions-offered");
        View.Grid.Editor.Cancel();
        Go("E3");
        View.Grid.Editor.Begin("=SZUM(B2:B4", enterMode: true);
        await Settle();
        Check(View.Grid.Editor.Hint.Length > 0, "a hint tells what the function needs");
        View.Grid.Editor.OnKey(Key.Enter, ModifierKeys.None);
        Same("1739,5", Shown("E3"), "the missing bracket is added");
        Go("E4");
        Type("=HA(B2>");
        await Settle();
        Check(Book.Problem is { Length: > 0 } && View.Grid.Editor.Session is not null, "a wrong formula is explained and can be corrected");
        await Shot("wrong-formula");
        View.Grid.Editor.Cancel();
        Check(Book.Problem is null, "Escape clears the message");
        Go("E5");
        Type("=1/0");
        Same("#ZÉRÓOSZTÓ!", Shown("E5"), "division by zero");
        while (Shell.UndoCommand.CanExecute(null))
        {
            Shell.UndoCommand.Execute(null);
        }
        Same("", Shown("A1"), "everything undone");
        while (Shell.RedoCommand.CanExecute(null))
        {
            Shell.RedoCommand.Execute(null);
        }
        Same("3838", Shown("D5"), "everything done again");
        // A number that does not fit makes its column wider, in the same step.
        Go("H1");
        Type("123456789,25");
        Go("H1");
        var before = Sheet.ColumnAt(7)?.Width;
        Book.FormatCommand.Execute("#,##0.00\\ \"Ft\"");
        await Settle();
        Check(Sheet.ColumnAt(7) is { Width: > 12, CustomWidth: false }, $"the column has grown: {Sheet.ColumnAt(7)?.Width}");
        Shell.UndoCommand.Execute(null);
        Same(before, Sheet.ColumnAt(7)?.Width, "and is as before after one undo");
        Shell.UndoCommand.Execute(null);
        // The bar above the sheet.
        Go("D5");
        await Settle();
        Same("=SZUM(D2:D4)", View.FormulaBar.Text, "the bar shows the formula");
        Book.GoTo("B2:C4");
        await Settle(250);
        Check(Book.Sums.Replace((char)160, ' ').Contains("1 747,5", StringComparison.Ordinal), $"sum of the selection: {Book.Sums}");
        await Shot("typed");
    }

    private async Task MouseWork()
    {
        await NewBook();
        Fill("A1", ["1"], ["2"]);
        var grid = View.Grid;
        await Settle();
        Point Middle(string cell)
        {
            A1.TryRange(cell, out var a);
            var r = grid.RectOf(a.Row1, a.Col1)!.Value;
            return new Point(r.Left + (r.Width / 2), r.Top + (r.Height / 2));
        }
        void Drag(Point from, Point to, bool ctrl = false)
        {
            grid.Press(from, false, 1, ModifierKeys.None);
            grid.Move(new Point((from.X + to.X) / 2, (from.Y + to.Y) / 2));
            grid.Move(to);
            grid.Release(to, ctrl);
        }
        Drag(Middle("A1"), Middle("A2"));
        Same("A1:A2", A1.Range(Book.Place.Area), "selected with the mouse");
        await Settle();
        var corner = grid.RectOf(1, 0)!.Value.BottomRight;
        Drag(new Point(corner.X - 1, corner.Y - 1), Middle("A6"));
        await Settle();
        Same("6", Shown("A6"), "the series goes on when the corner is dragged");
        var edge = grid.RectOf(0, 1)!.Value;
        var before = edge.Width;
        Drag(new Point(edge.Right - 1, 8), new Point(edge.Right + 59, 8));
        await Settle();
        Check(Math.Abs(grid.RectOf(0, 1)!.Value.Width - before - 60) < 9, $"column wider: {before} -> {grid.RectOf(0, 1)!.Value.Width}");
        grid.Press(new Point(Middle("C1").X, 8), false, 1, ModifierKeys.None);
        grid.Release(new Point(Middle("C1").X, 8));
        Same("C:C", A1.Range(Book.Place.Area), "a click on the letter selects the column");
        Book.InsertColsCommand.Execute(null);
        Book.DeleteColsCommand.Execute(null);
        grid.Press(Middle("B2"), false, 1, ModifierKeys.None);
        grid.Release(Middle("B2"));
        grid.Press(Key.Down, ModifierKeys.None);
        grid.Press(Key.Right, ModifierKeys.Shift);
        Same("B3:C3", A1.Range(Book.Place.Area), "arrow keys and Shift");
        Go("A1");
        grid.Press(Key.Down, ModifierKeys.Control);
        Same("A6", Book.Place.Active.ToString(), "Ctrl+Down jumps to the end of the data");
        grid.Press(Key.Down, ModifierKeys.Control);
        await Settle();
        Same("A1048576", Book.Place.Active.ToString(), "and to the last row");
        Check(grid.RectOf(1048575, 0) is not null, "the last row is in view");
        grid.Press(Key.Home, ModifierKeys.Control);
        await Settle();
        Same("A1", Book.Place.Active.ToString(), "Ctrl+Home");
        // Copying.
        Go("A1:A2");
        Book.CopyCommand.Execute(null);
        Same("1\r\n2", host.Clipboard.GetText()?.TrimEnd('\r', '\n'), "copied as text");
        Go("D4");
        Book.PasteCommand.Execute(null);
        Same("2", Shown("D5"), "pasted");
        await Shot("copied");
        host.Clipboard.Set("a\tb\r\n12,5\t2026.12.24.");
        Go("F1");
        Book.PasteCommand.Execute(null);
        Same("2026.12.24", Shown("G2").Replace(" ", "").TrimEnd('.'), "text from another program is spread over cells");
        Go("D4:D5");
        Book.CutCommand.Execute(null);
        Go("E8");
        Book.PasteCommand.Execute(null);
        Same("|1|2", $"{Shown("D4")}|{Shown("E8")}|{Shown("E9")}", "cut and pasted");
        // The menu of the right button.
        // Windows closes an open menu when something happens in another program meanwhile, so it may take more than one try.
        ContextMenu? menu = null;
        var tries = 0;
        while (menu is not { IsOpen: true } && tries++ < 3)
        {
            grid.Press(Middle("A3"), true, 1, ModifierKeys.None);
            await Settle(200);
            menu = PresentationSource.CurrentSources.OfType<System.Windows.Interop.HwndSource>().Select(s => s.RootVisual).OfType<FrameworkElement>().SelectMany(All<ContextMenu>).FirstOrDefault(m => m.IsOpen);
        }
        Check(menu is { IsOpen: true, Items.Count: > 8 }, $"menu of the right button (tries: {Math.Min(tries, 3)})");
        if (menu is not null)
        {
            await Shot("cell-menu", menu);
            menu.IsOpen = false;
        }
        await Settle();
    }

    private async Task Formatting()
    {
        await NewBook();
        Fill("A1", ["Hónap", "Bevétel", "Kiadás", "Arány"], ["Január", "1250000", "980000,5", "=C2/B2"], ["Február", "-45000", "120", "=C3/B3"], ["2026.03.15", "0", "3", "0,5"]);
        Go("A1:D1");
        Book.BoldCommand.Execute(null);
        Book.FillColorCommand.Execute(0x123F80);
        Book.TextColorCommand.Execute(0xFFFFFF);
        Book.AlignCommand.Execute(HAlign.Center);
        Check(Book.IsBold && Book.IsCenter, "the buttons show the format of the cell");
        Go("B2:C4");
        Book.FormatCommand.Execute("#,##0\\ \"Ft\"");
        Same("1 250 000 Ft", Money("B2"), "currency");
        Book.DecimalsCommand.Execute(1);
        Same("980 000,5 Ft", Money("C2"), "one more decimal");
        Go("D2:D4");
        Book.FormatCommand.Execute("0%");
        Same("50%", Shown("D4"), "percent");
        Go("A1:D4");
        Book.BorderCommand.Execute(BorderKind.All);
        Book.BorderCommand.Execute(BorderKind.ThickOutline);
        Book.AutoSizeCommand.Execute("cols");
        Go("A6:D6");
        Type("Egyesített cím");
        Go("A6:D6");
        Book.MergeCommand.Execute(null);
        await Settle();
        Check(Book.IsMerged, "merged");
        Go("F1");
        Type("Ez egy hosszú szöveg, amely több sorba törve is elfér a cellában");
        Go("F1");
        Book.WrapCommand.Execute(null);
        Book.LargerFontCommand.Execute(null);
        Book.ItalicCommand.Execute(null);
        Go("H1");
        Type("Ferde");
        Go("H1");
        Book.Style(new StyleChange { Rotation = 45 });
        await Shot("formatted");
        // The format painter.
        Go("A1");
        Book.PaintFormatCommand.Execute(null);
        Go("H3");
        Book.SelectionMade();
        Same(Sheet.StyleAt(0, 0), Sheet.StyleAt(2, 7), "format copied to another cell");
        // The panel.
        Go("B2");
        Book.FormatCellsCommand.Execute(null);
        await Settle(200);
        var panel = (FormatPanel)Book.Panel!;
        Same("Currency", panel.Kind!.Value.ToString(), "the panel recognises the currency format");
        panel.RedNegative = true;
        await Shot("panel-format");
        panel.Kind = panel.Kinds.First(k => k.Value == Matrix.Sheets.Formats.FormatKind.Date);
        await Shot("panel-date");
        Shell.UndoCommand.Execute(null);
        Same("1 250 000,0 Ft", Money("B2"), "undone in the panel as well");
        Book.ClosePanel();
        foreach (var page in (int[])[1, 2, 3, 4, 5])
        {
            View.Ribbon.Show(page, remember: false);
            await Shot("ribbon-" + page);
        }
        View.Ribbon.Show(-1, remember: false);
        await Shot("ribbon-closed");
        View.Ribbon.Show(0, remember: false);
    }

    private async Task Lists()
    {
        await NewBook();
        Fill("A1", ["Név", "Város", "Kor"], ["Kovács", "Szeged", "61"], ["Ádám", "Pécs", "34"], ["Nagy", "Szeged", "47"], ["Zoltán", "Győr", "25"], ["Bíró", "Pécs", "72"]);
        Go("C2");
        Book.SortCommand.Execute("up");
        await Settle();
        Same("Zoltán|Ádám|Bíró", $"{Shown("A2")}|{Shown("A3")}|{Shown("A6")}", "sorted by age, the header stays");
        Go("A3");
        Book.SortCommand.Execute("up");
        await Settle();
        Same("Ádám|Bíró|Zoltán", $"{Shown("A2")}|{Shown("A3")}|{Shown("A6")}", "sorted by name, the Hungarian way");
        Book.SortPanelCommand.Execute(null);
        await Settle(200);
        var sort = (SortPanel)Book.Panel!;
        Check(sort.Header && sort.Columns.Any(c => c.Text.StartsWith("Város", StringComparison.Ordinal)), "the panel knows the headers");
        sort.Lines[0].Column = sort.Columns.First(c => c.Value == 1);
        sort.Lines[1].Column = sort.Columns.First(c => c.Value == 2);
        sort.Lines[1].Descending = true;
        await Shot("panel-sort");
        sort.SortCommand.Execute(null);
        Same("Zoltán|Bíró|Ádám|Kovács|Nagy", string.Join('|', new[] { "A2", "A3", "A4", "A5", "A6" }.Select(Shown)), "sorted by town, then by age downwards");
        Go("B2");
        Book.ToggleFilterCommand.Execute(null);
        Check(Book.IsFiltered, "filter on");
        Book.ShowFilter(0, 1);
        await Settle(200);
        var filter = (FilterPanel)Book.Panel!;
        Same(3, filter.Items.Count, "the values of the column are listed");
        filter.Items.First(i => i.Text == "Pécs").IsOn = false;
        filter.ApplyCommand.Execute(null);
        await Shot("panel-filter");
        Check(Sheet.Cells.Props(2).Hidden && !Sheet.Cells.Props(1).Hidden, "rows that do not fit are hidden");
        Book.ShowAllCommand.Execute(null);
        Check(!Sheet.Cells.Props(2).Hidden, "all rows are shown again");
        filter = new FilterPanel(Book, 0, 2);
        Book.Open(filter);
        filter.Operator1 = filter.Operators.First(o => o.Value == "greaterThan");
        filter.Value1 = "40";
        filter.ApplyRulesCommand.Execute(null);
        Same(2, Enumerable.Range(1, 5).Count(r => Sheet.Cells.Props(r).Hidden), "filtered with a condition");
        filter.ClearCommand.Execute(null);
        Book.FindCommand.Execute(null);
        await Settle(200);
        var find = (FindPanel)Book.Panel!;
        find.Text = "szeged";
        await Settle(400);
        Check(find.Result.Contains('2'), "two found: " + find.Result);
        find.NextCommand.Execute(null);
        Same("Szeged", Shown(Book.Place.Active.ToString()), "the next one is selected");
        await Shot("panel-find");
        Book.ReplaceCommand.Execute(null);
        find = (FindPanel)Book.Panel!;
        find.With = "Budapest";
        find.ReplaceAllCommand.Execute(null);
        Same(2, new[] { "B2", "B3", "B4", "B5", "B6" }.Count(c => Shown(c) == "Budapest"), "both replaced");
        await Shot("panel-replace");
        Book.FunctionsCommand.Execute(null);
        await Settle(200);
        var functions = (FunctionsPanel)Book.Panel!;
        functions.Search = "átlag";
        Check(functions.Items.Any(i => i.Name == "ÁTLAG"), "functions found by what they do");
        await Shot("panel-functions");
        Go("E2");
        functions.Chosen = functions.Items.First(i => i.Name == "ÁTLAG");
        functions.InsertCommand.Execute(null);
        await Settle();
        View.Grid.Editor.PointTo(new CellPos(1, 2), false);
        View.Grid.Editor.PointTo(new CellPos(5, 2), true);
        View.Grid.Editor.OnKey(Key.Enter, ModifierKeys.None);
        Same("47,8", Shown("E2"), "average put together with the panel and the mouse");
        Book.NamesCommand.Execute(null);
        Go("C2:C6");
        var names = (NamesPanel)Book.Panel!;
        names.NewName = "Korok";
        names.AddCommand.Execute(null);
        await Shot("panel-names");
        Go("E3");
        Type("=MAX(Korok)");
        Same("72", Shown("E3"), "a name in a formula");
        Book.ClosePanel();
        Go("A2");
        Book.FreezeCommand.Execute("row");
        View.Grid.ScrollTo(3, 0);
        await Shot("frozen");
        Check(View.Grid.RectOf(0, 0) is not null && View.Grid.RectOf(1, 0) is null, "the header stays in view");
    }

    /// <summary>Colouring by rules: made in the panel, seen in the sheet, in every colour of the program and on paper.</summary>
    private async Task Rules()
    {
        await NewBook();
        var today = DateTime.Today;
        string Day(int from) => today.AddDays(from).ToString("yyyy.MM.dd.", System.Globalization.CultureInfo.InvariantCulture);
        Fill("A1", ["Tétel", "Ár", "Darab", "Változás", "Határidő", "Készültség", "Állapot"],
            ["Asztal", "48000", "12", "350", Day(-20), "100", "kész"], ["Szék", "12500", "48", "-120", Day(-3), "80", "folyamatban"], ["Lámpa", "8900", "5", "90", Day(0), "55", "folyamatban"],
            ["Szőnyeg", "64000", "3", "-410", Day(2), "30", "elakadt"], ["Polc", "10000", "27", "0", Day(9), "10", "kész"], ["Asztal", "31000", "9", "220", Day(40), "0", "elakadt"]);
        Go("A1:G1");
        Book.BoldCommand.Execute(null);
        Book.AutoSizeCommand.Execute("cols");
        CellLook? LookOf(string cell)
        {
            A1.TryRange(cell, out var a);
            return Sheet.Rules.At(a.Row1, a.Col1);
        }
        // "Make red what is over 10,000", for a whole column.
        Go("B2");
        var (menuBefore, coloursBefore) = (await MenuHeight(), await RulesFromFill("fill-colours"));
        var panel = (RulePanel)Book.Panel!;
        Same("B2", panel.Where, "the first rule can be made at once, for the selected cell");
        Check(panel.IsSingle, "the whole column is offered");
        panel.ColumnCommand.Execute(null);
        Same("B oszlop", panel.Where, "the rule is for what is selected");
        panel.ApplyCommand.Execute(null);
        Same(Loc.Get("refused.ruleValue"), panel.Problem, "a missing value is asked for");
        panel.First = "sok";
        Check(panel.Problem is null, "typing clears the message");
        panel.ApplyCommand.Execute(null);
        Same(Loc.Get("refused.ruleNumber"), panel.Problem, "a word cannot be a limit");
        await Shot("panel-rule-problem");
        var message = All<ProblemText>(View.SidePanel).Single();
        Check(message.IsVisible && message.TranslatePoint(default, View.SidePanel).Y is > 0 and var y && y + message.ActualHeight <= View.SidePanel.ActualHeight, "the message can be seen");
        panel.First = "10000";
        panel.DefaultCommand!.Execute(null);
        await Settle(200);
        var list = (RulesPanel)Book.Panel!;
        Same("Nagyobb, mint 10000 / B oszlop", string.Join(" | ", list.Items.Select(i => i.Text + " / " + i.Where)), "the rule is in the list");
        Same("B2 B3 B5 B7", string.Join(' ', new[] { "B1", "B2", "B3", "B4", "B5", "B6", "B7", "B8" }.Where(c => LookOf(c)?.Style.Fill == new Rgb(0xFFC7CE))), "what is over 10,000 is red; the heading and the empty cells are not");
        Go("B4");
        Type("15000");
        Same(0xFFC7CE, LookOf("B4")?.Style.Fill?.Value, "the colour follows the value");
        Shell.UndoCommand.Execute(null);

        // The way there from the colours of cells, as the user goes it.
        DropButton Drop(string key) => All<DropButton>(View).First(b => System.Windows.Automation.AutomationProperties.GetAutomationId(b) == key);
        async Task<double> MenuHeight()
        {
            var drop = Drop("Tool_Borders");
            drop.IsChecked = true;
            await Settle(200);
            var height = drop.ContextMenu!.DesiredSize.Height;
            Same(Appearance.ColorOf("MxCardBrush"), (All<System.Windows.Controls.Border>(drop.ContextMenu).First().Background as SolidColorBrush)?.Color, "a menu has the background of the theme");
            drop.ContextMenu.IsOpen = false;
            await Settle(200);
            return height;
        }
        async Task<double> RulesFromFill(string picture)
        {
            var drop = Drop("Tool_Fill");
            drop.IsChecked = true;
            await Settle(200);
            var frame = (FrameworkElement)((FrameworkElement)drop.DropContent!.Parent).Parent;
            Check(frame.DesiredSize.Height < SystemParameters.WorkArea.Height, $"the colours fit on the screen: {frame.DesiredSize.Height:0}");
            Same(Appearance.ColorOf("MxCardBrush"), ((SolidColorBrush)((System.Windows.Controls.Border)frame).Background).Color, "the colours are shown on the background of the theme");
            await Shot(picture, frame);
            var height = frame.DesiredSize.Height;
            var more = All<Button>(drop.DropContent!).Single(b => b.Command == Book.RulesCommand);
            ((System.Windows.Automation.Provider.IInvokeProvider)new System.Windows.Automation.Peers.ButtonAutomationPeer(more)).Invoke();
            await Settle(300);
            Check(drop.IsChecked == false, "the colours close behind it");
            return height;
        }

        async Task Rule(string range, string kind, Action<RulePanel>? set = null, string? look = null)
        {
            Go(range);
            ((RulesPanel)Book.Panel!).NewCommand.Execute(null);
            var p = (RulePanel)Book.Panel!;
            p.Kind = p.Kinds.First(k => k.Value == kind);
            set?.Invoke(p);
            if (look is not null)
            {
                p.Look = p.LookOptions.First(l => l.Text == Loc.Get(look));
            }
            await Shot("panel-rule-" + kind[5..]);
            p.ApplyCommand.Execute(null);
            Check(Book.Panel is RulesPanel, $"{kind}: accepted {p.Problem}");
        }
        await Rule("C2:C7", "When_Scale", look: "Look_ToGreen");
        await Rule("D2:D7", "When_Bar", look: "Color_Green");
        await Rule("E2:E7", "When_Date", p => p.Period = p.Periods.First(x => x.Value == "past"), "Look_Struck");
        await Rule("F2:F7", "When_Icons", look: "Icons_Arrows5");
        await Rule("G2:G7", "When_Contains", p => p.Text = "elakadt", "Look_StrongRed");
        await Rule("A2:A7", "When_Duplicate", look: "Look_Yellow");
        await Rule("A2:G7", "When_Formula", p => p.First = "$G2=\"kész\"", "Look_GreenText");
        Same("A2 G2 A6", string.Join(' ', new[] { "A2", "G2", "A3", "A6", "A7" }.Where(c => LookOf(c)?.Style.Color == new Rgb(0x1F6B2E))), "a formula for whole rows");
        Check(LookOf("E3")!.Style.Strike && LookOf("E4") is null && LookOf("E5") is null, "dates in the past, without today");
        Check(LookOf("D3")!.Bar is { IsNegative: true, Axis: > 0.4 and < 0.6 }, "bars to both sides of the axis");
        Same("5Arrows4 5Arrows0", LookOf("F2")!.Icon!.Value.Set + LookOf("F2")!.Icon!.Value.Index + " " + LookOf("F7")!.Icon!.Value.Set + LookOf("F7")!.Icon!.Value.Index, "icons");
        // A dark background from one rule and dark letters from another: they can still be read.
        A1.TryRange("B2", out var both);
        foreach (var (ink, fill) in new[] { (0x1F6B2E, 0x123F80), (0x000000, 0x1F5F1B), (0xFFFFFF, 0xFFFFCC) })
        {
            var mixed = Matrix.Sheets.UI.Grid.CellPainter.StyleOf(LookOf("B2")! with { Style = Sheet.LookAt(both.Row1, both.Col1) with { Fill = new Rgb(fill), Color = ink == 0 ? null : new Rgb(ink) }, Mixed = true });
            var contrast = Matrix.Sheets.UI.Grid.CellPainter.Contrast(Matrix.Sheets.UI.Grid.CellPainter.ToColor(mixed.Color ?? Rgb.Black), Matrix.Sheets.UI.Grid.CellPainter.ToColor(mixed.Fill!.Value));
            Check(contrast >= 4.5, $"text {ink:X6} on {fill:X6} is readable: {contrast:0.0}");
        }
        var hidden = LookOf("B2")! with { Style = Sheet.LookAt(both.Row1, both.Col1) with { Fill = Rgb.Black, Color = Rgb.Black }, Mixed = true };
        Same(Rgb.Black, Matrix.Sheets.UI.Grid.CellPainter.StyleOf(hidden).Color, "a text hidden by its colour stays hidden");
        Go("I9");
        await Shot("rules");
        Same(8, ((RulesPanel)Book.Panel!).Items.Count, "every rule is in the list");
        foreach (var (theme, name) in new[] { (ThemeChoice.Dark, "dark"), (ThemeChoice.Neon, "neon") })
        {
            host.Settings.Update(s => s.Theme = theme);
            Appearance.ApplyTheme(theme);
            await Shot("rules-" + name);
        }
        // What there is to choose from.
        list = (RulesPanel)Book.Panel!;
        list.ChangeCommand.Execute(list.Items[0]);
        await Settle(200);
        panel = (RulePanel)Book.Panel!;
        Same("A2:G7", panel.Where, "the cells of the rule are selected");
        Same("=$G2=\"kész\"", panel.First, "the formula can be changed");
        await Shot("rules-neon-change");
        async Task Choices(string name)
        {
            var box = All<ComboBox>(View.SidePanel).First(c => c.ItemsSource is IEnumerable<LookOption>);
            box.IsDropDownOpen = true;
            await Settle(200);
            await Shot(name, (FrameworkElement)((System.Windows.Controls.Primitives.Popup)box.Template.FindName("PART_Popup", box)).Child);
            box.IsDropDownOpen = false;
        }
        await Choices("looks-neon");
        host.Settings.Update(s => s.Theme = ThemeChoice.Light);
        Appearance.ApplyTheme(ThemeChoice.Light);
        await Settle(200);
        await Choices("looks-light");
        foreach (var kind in new[] { "When_Scale", "When_Bar", "When_Icons" })
        {
            panel.Kind = panel.Kinds.First(k => k.Value == kind);
            await Settle();
            await Choices("looks-" + kind[5..]);
        }
        panel.CancelCommand.Execute(null);
        Same(8, Sheet.Rules.All.Count, "thinking it over changes nothing");
        // A colour of one's own keeps the text readable.
        Go("B2:B7");
        list = (RulesPanel)Book.Panel!;
        list.ChangeCommand.Execute(list.Items.First(i => i.Where == "B oszlop"));
        panel = (RulePanel)Book.Panel!;
        Same("10000", panel.First, "the limit can be changed");
        panel.FillCommand.Execute(0x123F80);
        Same(0xFFFFFF, panel.Look!.Part.Look!.Color, "white text on a dark background");
        panel.IsBold = true;
        panel.First = "30000";
        panel.ApplyCommand.Execute(null);
        Same("0:False 1:True", string.Join(' ', new[] { "B3", "B5" }.Select((c, i) => $"{i}:{LookOf(c)?.Style is { Bold: true, Fill.Value: 0x123F80 }}")), "the rule is changed");
        // Order, deleting, undoing.
        list = (RulesPanel)Book.Panel!;
        var second = list.Items[1].Text;
        list.UpCommand.Execute(list.Items[1]);
        await Settle(400);
        Same(second, list.Items[0].Text, "moved up");
        list.DeleteCommand.Execute(list.Items[0]);
        await Settle(400);
        Same(7, list.Items.Count, "deleted");
        Shell.UndoCommand.Execute(null);
        await Settle(400);
        Same(8, list.Items.Count, "and brought back");
        // Large letters.
        foreach (var percent in (int[])[150, 250])
        {
            host.Settings.Update(s => s.TextScale = percent / 100.0);
            await Settle(300);
            await Shot($"rules-{percent}");
            list.ChangeCommand.Execute(list.Items.First(i => i.Where == "B oszlop"));
            await Settle(200);
            await Shot($"rules-{percent}-change");
            ((RulePanel)Book.Panel!).CancelCommand.Execute(null);
            list = (RulesPanel)Book.Panel!;
        }
        Book.ClosePanel();
        Go("B2");
        // What was opened before follows the new size and colours.
        Appearance.ApplyTheme(ThemeChoice.Dark);
        View.Ribbon.Show(0);
        await Settle(200);
        Check(await MenuHeight() is var menuNow && menuNow > menuBefore * 1.5, $"a menu grows with the letters: {menuBefore:0}, {menuNow:0}");
        Check(await RulesFromFill("fill-colours-dark") is var coloursNow && coloursNow > coloursBefore * 1.8, $"the colours grow with the letters: {coloursBefore:0}, {coloursNow:0}");
        Check(Book.Panel is RulesPanel, "the list opens where there are rules");
        Appearance.ApplyTheme(ThemeChoice.Light);
        Book.ClosePanel();
        Book.Zoom = 1.5;
        await Shot("rules-250-sheet");
        Book.Zoom = 1;
        host.Settings.Update(s => s.TextScale = 1);
        await Settle(200);
        // English, and on paper.
        Loc.Instance.SetLanguage("en");
        Book.RulesCommand.Execute(null);
        await Settle(200);
        Check(((RulesPanel)Book.Panel!).Items.Any(i => i.Text == "Greater than 30000"), "the rules in English");
        await Shot("rules-english");
        Loc.Instance.SetLanguage("hu");
        Book.ClosePanel();
        host.Settings.Update(s => s.Theme = ThemeChoice.Dark);
        Appearance.ApplyTheme(ThemeChoice.Dark);
        Shell.PrintCommand.Execute(null);
        await Settle(300);
        await Shot("rules-print-dark");
        SavePages(((PrintPage)Shell.Page).ViewModel.Pages, "rules-print");
        Shell.BackCommand.Execute(null);
        host.Settings.Update(s => s.Theme = ThemeChoice.Light);
        Appearance.ApplyTheme(ThemeChoice.Light);
        await Settle();
    }

    /// <summary>Lists in cells and checks of what is typed.</summary>
    private async Task Choices()
    {
        await NewBook();
        var grid = View.Grid;
        var editor = grid.Editor;
        Fill("A1", ["Tétel", "Darab", "Mikor", "Állapot"], ["Asztal", "12"], ["Szék", "48"], ["Lámpa", "5"]);
        Go("A1:D1");
        Book.BoldCommand.Execute(null);
        // Typed letter by letter, the way the keyboard sends it.
        async Task Letters(string text)
        {
            foreach (var c in text)
            {
                if (editor.Session is null)
                {
                    grid.RaiseEvent(new TextCompositionEventArgs(Keyboard.PrimaryDevice, new TextComposition(InputManager.Current, grid, c.ToString())) { RoutedEvent = UIElement.TextInputEvent });
                }
                else
                {
                    editor.Box.RaiseEvent(new TextCompositionEventArgs(Keyboard.PrimaryDevice, new TextComposition(InputManager.Current, editor.Box, c.ToString())) { RoutedEvent = UIElement.TextInputEvent });
                }
                await Settle(40);
            }
        }
        string Offered() => string.Join("|", editor.Offered.Select(c => c.Text));
        async Task ClickArrow()
        {
            await Settle();
            var r = grid.ChoiceArrow!.Value;
            grid.Press(new Point(r.Left + (r.Width / 2), r.Top + (r.Height / 2)), false, 1, ModifierKeys.None);
            await Settle();
        }
        // A list written out, for a few cells: the first one is made at once.
        Go("D2:D9");
        Book.ChecksCommand.Execute(null);
        await Settle(200);
        var panel = (CheckPanel)Book.Panel!;
        Same("D2:D9", panel.Where, "the list is for what is selected");
        Check(All<TextBox>(View.SidePanel).First(b => b.IsVisible) is { AcceptsReturn: true, IsFocused: true }, "the choices can be typed at once");
        panel.ApplyCommand.Execute(null);
        Same(Loc.Get("refused.checkEmpty"), panel.Problem, "an empty list is asked for");
        panel.ItemsText = "kész\r\nfolyamatban\r\nelakadt, vár\r\n";
        panel.ApplyCommand.Execute(null);
        Check(panel.Problem?.Contains("elakadt, vár", StringComparison.Ordinal) == true, "a comma cannot be in a typed list");
        await Shot("panel-check-problem");
        panel.ItemsText = "kész\r\nfolyamatban\r\nelakadt\r\nkésik\r\n";
        await Shot("panel-check-list");
        panel.ApplyCommand.Execute(null);
        await Settle(200);
        Same("Választék: kész, folyamatban, elakadt, késik / D2:D9", string.Join(" | ", ((ChecksPanel)Book.Panel!).Items.Select(i => i.Text + " / " + i.Where)), "the list is on the sheet");
        Book.ClosePanel();

        // The arrow, the mouse.
        Go("D2");
        await Shot("choice-arrow");
        Check(grid.ChoiceArrow is { Width: >= 22 } && grid.ChoiceArrow.Value.Left >= grid.RectOf(1, 3)!.Value.Right, "the arrow is beside the cell");
        await ClickArrow();
        Same("kész|folyamatban|elakadt|késik", Offered(), "a click on the arrow opens the list");
        Check(editor.Picked is null, "nothing is chosen yet in an empty cell");
        await Shot("choice-open");
        await ClickArrow();
        Check(!editor.IsPickOpen && editor.Session is null, "a second click closes it");
        await ClickArrow();
        var item = (ListBoxItem)editor.Pick.ItemContainerGenerator.ContainerFromIndex(1);
        Check(item.ActualHeight >= 34, $"large lines: {item.ActualHeight:0}");
        item.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Mouse.PreviewMouseUpEvent });
        await Settle();
        Same("folyamatban D2", Shown("D2") + " " + Book.Place.Active, "a click on a line puts it into the cell");
        Check(editor.Session is null && !editor.IsPickOpen, "and the list is closed");
        Shell.UndoCommand.Execute(null);
        Same("", Shown("D2"), "undone in one step");

        // The keyboard.
        grid.Press(Key.Down, ModifierKeys.Alt);
        await Settle();
        editor.OnKey(Key.Down, ModifierKeys.None);
        editor.OnKey(Key.Down, ModifierKeys.None);
        editor.OnKey(Key.Down, ModifierKeys.None);
        Same("elakadt", editor.Picked?.Text, "Alt+Down and the arrow keys");
        editor.OnKey(Key.Enter, ModifierKeys.None);
        await Settle();
        Same("elakadt D2", Shown("D2") + " " + Book.Place.Active, "Enter takes it");
        grid.Press(Key.Down, ModifierKeys.Alt);
        await Settle();
        Same("elakadt", editor.Picked?.Text, "what is in the cell is marked in the list");
        editor.OnKey(Key.Up, ModifierKeys.None);
        editor.OnKey(Key.Escape, ModifierKeys.None);
        Same("elakadt", Shown("D2"), "Escape leaves the cell as it was");
        var position = Book.Book.History.Position;
        grid.Press(Key.Down, ModifierKeys.Alt);
        await Settle();
        editor.OnKey(Key.Enter, ModifierKeys.None);
        Check(editor.Session is null && Book.Book.History.Position == position, "looking at the list changes nothing");

        // Typing narrows the list; accents and capitals do not matter.
        Go("D3");
        await Letters("ke");
        Same("kész|késik", Offered(), "typing narrows the list");
        Same("kész", editor.Picked?.Text, "the first one is marked");
        await Shot("choice-narrowed");
        await Letters("si");
        Same("késik", Offered(), "and narrows it on");
        editor.OnKey(Key.Enter, ModifierKeys.None);
        await Settle();
        Same("késik D4", Shown("D3") + " " + Book.Place.Active, "Enter takes the marked one and goes on");
        await Letters("KÉSZ");
        editor.OnKey(Key.Tab, ModifierKeys.None);
        await Settle();
        Same("kész E4", Shown("D4") + " " + Book.Place.Active, "the list's own spelling, and Tab goes to the right");

        // Opened with the arrow, narrowed by typing.
        Go("D4");
        await ClickArrow();
        await Letters("fo");
        Same("folyamatban", Offered(), "an open list can be narrowed as well");
        editor.OnKey(Key.Enter, ModifierKeys.None);
        await Settle();
        Same("folyamatban D4", Shown("D4") + " " + Book.Place.Active, "and Enter takes the line");
        await Letters("xyz");
        editor.OnKey(Key.Enter, ModifierKeys.None);
        editor.OnKey(Key.Enter, ModifierKeys.None);
        Check(editor.Session is not null && Book.Problem is not null, "a second Enter does not choose by itself");
        editor.Cancel();
        Shell.UndoCommand.Execute(null);

        // Something else: stopped, and explained.
        Go("D5");
        await Letters("xyz");
        Check(!editor.IsPickOpen, "nothing to offer");
        editor.OnKey(Key.Enter, ModifierKeys.None);
        await Settle();
        Check(Book.Problem?.StartsWith(Loc.Get("Check_NeedsList"), StringComparison.Ordinal) == true && editor.Session is not null, $"it is refused with a reason: {Book.Problem}");
        Same(4, editor.Offered.Count, "and the list shows what there is");
        Same("xyz", editor.Box.SelectedText, "typing replaces what is wrong");
        await Shot("choice-refused");
        editor.OnKey(Key.Down, ModifierKeys.None);
        editor.OnKey(Key.Enter, ModifierKeys.None);
        await Settle();
        Check(Shown("D5") == "kész" && Book.Problem is null, "a choice puts it right");
        Go("D6");
        Type("xyz");
        Check(!Book.FinishTyping(), "a click elsewhere does not let it in either");
        editor.OnKey(Key.Escape, ModifierKeys.None);
        editor.OnKey(Key.Escape, ModifierKeys.None);
        Check(editor.Session is null && Shown("D6") == "", "Escape gives it up");

        // The cells of another sheet, picked with the mouse.
        Book.AddSheetCommand.Execute(null);
        var second = Sheet;
        Fill("B2", ["Budapest"], ["Győr"], ["Pécs"], ["Szeged"], ["Kaposvár"], ["Hódmezővásárhely"]);
        Book.Show(Book.Book.Sheets[0]);
        Fill("E1", ["Hol"]);
        Go("E2:E9");
        Book.ChecksCommand.Execute(null);
        ((ChecksPanel)Book.Panel!).NewCommand.Execute(null);
        panel = (CheckPanel)Book.Panel!;
        panel.Source = panel.Sources[1];
        panel.ApplyCommand.Execute(null);
        Same(Loc.Get("Check_NoSource"), panel.Problem, "the cells are asked for");
        panel.PickCommand.Execute(null);
        await Settle();
        Same("E2:E9", panel.Where, "the check stays for these cells");
        Book.Show(second);
        await Settle();
        var from = grid.RectOf(1, 1)!.Value;
        var to = grid.RectOf(6, 1)!.Value;
        grid.Press(new Point(from.Left + 9, from.Top + 9), false, 1, ModifierKeys.None);
        grid.Move(new Point(to.Left + 9, to.Top + 9));
        grid.Release(new Point(to.Left + 9, to.Top + 9));
        await Settle();
        Same("Munka2!B2:B7", panel.SourceText, "the selected cells are the source");
        await Shot("panel-check-picking");
        panel.PickCommand.Execute(null);
        await Settle();
        Same("Munka1 E2:E9", Sheet.Name + " " + A1.Range(Book.Place.Area), "back to the cells of the check");
        panel.ApplyCommand.Execute(null);
        await Settle(200);
        Check(Book.Panel is ChecksPanel { Items.Count: 2 } two && two.Items.Any(i => i.Text == "Választék innen: Munka2!B2:B7"), $"a list from another sheet {panel.Problem}");
        Go("E3");
        Type("győr");
        Same("Győr", Shown("E3"), "chosen from another sheet");

        // Numbers between limits, with the maker's own words and a help beside the cell.
        Go("B2:B9");
        ((ChecksPanel)Book.Panel!).NewCommand.Execute(null);
        panel = (CheckPanel)Book.Panel!;
        panel.Kind = panel.Kinds.First(k => k.Value == CheckKind.Whole);
        panel.Limit = panel.Limits.First(l => l.Value == "Between");
        panel.First = "1";
        panel.ApplyCommand.Execute(null);
        Same(Loc.Get("refused.checkLimit"), panel.Problem, "the other limit is asked for");
        panel.Second = "20";
        panel.MoreCommand.Execute(null);
        panel.Prompt = "Hány darabot rendelünk? Egyszerre legfeljebb húsz fér a kocsiba.";
        await Shot("panel-check-limits");
        panel.ApplyCommand.Execute(null);
        await Settle(200);
        Book.ClosePanel();
        Go("B5");
        await Settle();
        Same("Hány darabot rendelünk? Egyszerre legfeljebb húsz fér a kocsiba.", editor.Note, "the help is beside the cell");
        var note = editor.NoteBox;
        var shown = new Rect(note.TranslatePoint(default, grid), note.RenderSize);
        Check(!shown.IntersectsWith(grid.RectOf(4, 1)!.Value) && new Rect(grid.RenderSize).Contains(shown), $"and covers it not: {shown:0}");
        Type("21");
        await Settle();
        Same("Ide egész szám kell: 1 és 20 között. " + Loc.Get("Typing_Escape"), Book.Problem, "why it is wrong");
        await Shot("number-refused");
        editor.Box.Text = "20";
        editor.OnKey(Key.Enter, ModifierKeys.None);
        Same("20", Shown("B5"), "the limit itself is good");
        grid.Press(Key.Escape, ModifierKeys.None);
        await Settle();
        Same("", editor.Note, "Escape hides the help");
        // What was there before may stay.
        Go("B3");
        editor.Begin(null, enterMode: false);
        editor.OnKey(Key.Enter, ModifierKeys.None);
        Check(editor.Session is null && Shown("B3") == "48", "an old value is not refused when it is not changed");

        // Asking and telling.
        async Task Only(string cells, CheckKind kind, string limit, string first, string level, string words)
        {
            Go(cells);
            Book.ChecksCommand.Execute(null);
            ((ChecksPanel)Book.Panel!).NewCommand.Execute(null);
            var p = (CheckPanel)Book.Panel!;
            p.Kind = p.Kinds.First(k => k.Value == kind);
            p.Limit = p.Limits.First(l => l.Value == limit);
            (p.First, p.Level, p.HasMore, p.Words) = (first, p.Levels.First(l => l.Value == level), true, words);
            p.ApplyCommand.Execute(null);
            Check(Book.Panel is ChecksPanel, $"{kind}: accepted {p.Problem}");
            Book.ClosePanel();
            await Settle();
        }
        await Only("C2:C9", CheckKind.Date, "AtLeast", "=MA()", "Ask", "");
        Go("C2");
        Type("2001.02.03", Key.Tab);
        await Settle(200);
        Check(Shell.Dialog is { } d && d.Text == $"Ide dátum kell: legkorábban {DateTime.Today.ToString("d", Book.Book.Culture).TrimEnd('.')}.", $"the question tells the day: {Shell.Dialog?.Text}");
        await Shot("check-question");
        await Answer(-1);
        Check(editor.Session is not null && editor.Box.SelectedText.Length > 0, "it can be corrected");
        editor.OnKey(Key.Tab, ModifierKeys.None);
        await Answer(0);
        Check(Shown("C2").StartsWith("2001", StringComparison.Ordinal) && Book.Place.Active.ToString() == "D2", $"or kept, and Tab goes on: {Shown("C2")} {Book.Place.Active}");
        await Only("F2:F9", CheckKind.Length, "AtMost", "5", "Tell", "Ez hosszú lesz.");
        Go("F2");
        Type("hosszú szöveg");
        await Settle();
        Check(Shown("F2") == "hosszú szöveg" && Shell.Toast == "Ez hosszú lesz.", $"accepted with a word: {Shell.Toast}");

        // What is wrong already.
        Book.ChecksCommand.Execute(null);
        var list = (ChecksPanel)Book.Panel!;
        Check(!Book.Matches(Sheet).Any(), "nothing is marked unasked");
        list.Marks = true;
        await Settle(200);
        Same("C2 F2 B3", string.Join(' ', Book.Matches(Sheet).Select(m => A1.Cell(m.Row, m.Col))), "the wrong ones are marked");
        Go("A1");
        list.NextCommand.Execute(null);
        list.NextCommand.Execute(null);
        list.NextCommand.Execute(null);
        await Settle();
        Same("B3", Book.Place.Active.ToString(), "from one wrong cell to the next");
        Same("Hibás adat: 3 cellában.\nB3: Ide egész szám kell: 1 és 20 között.", list.Result, "and why");
        await Shot("checks-marked");
        Type("8");
        await Settle(400);
        Check(list.Result.StartsWith("Hibás adat: 2 cellában.", StringComparison.Ordinal), "one less when it is put right");
        // Pasted: the wrong value stays, and is marked.
        Go("A2");
        Book.CopyCommand.Execute(null);
        Go("D7");
        Book.PasteCommand.Execute(null);
        await Settle(400);
        Same("Asztal 3", Shown("D7") + " " + Book.Matches(Sheet).Count(), "what is pasted stays, right or wrong");
        // Changing and deleting.
        list.ChangeCommand.Execute(list.Items.First(i => i.Where == "D2:D9"));
        await Settle(200);
        panel = (CheckPanel)Book.Panel!;
        Same("kész/folyamatban/elakadt/késik", panel.ItemsText.Replace("\r\n", "/"), "the choices can be changed");
        panel.ItemsText = "Asztal; Szék; Lámpa";
        panel.ApplyCommand.Execute(null);
        await Settle(200);
        list = (ChecksPanel)Book.Panel!;
        Check(list.Items.Any(i => i.Text == "Választék: Asztal, Szék, Lámpa"), "all in one line, with semicolons");
        list.DeleteCommand.Execute(list.Items.First(i => i.Where == "D2:D9"));
        await Settle(300);
        Go("D8");
        Check(grid.ChoiceArrow is null, "no arrow where the list is deleted");
        Type("bármi");
        Same("bármi", Shown("D8"), "anything can be typed again");
        Shell.UndoCommand.Execute(null);
        Shell.UndoCommand.Execute(null);
        Shell.UndoCommand.Execute(null);
        await Settle(300);
        Same(5, list.Items.Count, "and brought back");
        Book.ClosePanel();

        // The menu of the cell.
        Go("D3");
        var menu = Ribbon.CellMenu(Book);
        Check(menu.Items.OfType<MenuItem>().First() is { } top && top.Command == Book.ChooseCommand && top.Command.CanExecute(null), "the menu of the cell offers the list");

        // Every way to look at it.
        foreach (var (theme, scale) in new[] { (ThemeChoice.Light, 1.0), (ThemeChoice.Dark, 1.0), (ThemeChoice.Neon, 1.0), (ThemeChoice.Light, 2.5), (ThemeChoice.Dark, 2.5) })
        {
            host.Settings.Update(s => (s.Theme, s.TextScale) = (theme, scale));
            Appearance.ApplyTheme(theme);
            await Settle(300);
            var name = $"{theme}-{scale * 100:0}".ToLowerInvariant();
            foreach (var cell in new[] { "E3", "E9" })
            {
                Go(cell);
                grid.BringIntoView(Book.Place.Active.Row, Book.Place.Active.Col);
                await ClickArrow();
                Check(editor.IsPickOpen, $"{name}: the list is open at {cell}");
                editor.OnKey(Key.Down, ModifierKeys.None);
                await Settle();
                var box = new Rect(editor.Pick.TranslatePoint(default, View), editor.Pick.RenderSize);
                Check(new Rect(View.RenderSize).Contains(box) && box.Height > 110, $"{name}: the whole list can be seen: {box:0} in {View.RenderSize:0}");
                var under = grid.RectOf(Book.Place.Active.Row, Book.Place.Active.Col)!.Value;
                Check(!box.IntersectsWith(Rect.Inflate(new Rect(grid.TranslatePoint(under.TopLeft, View), under.Size), -1, -1)), $"{name}: the list does not cover the cell");
                await Shot($"choice-open-{cell}-{name}");
                editor.Cancel();
            }
            Go("B4");
            grid.BringIntoView(3, 1);
            await Settle();
            Check(editor.Note.Length > 0 && new Rect(grid.RenderSize).Contains(new Rect(editor.NoteBox.TranslatePoint(default, grid), editor.NoteBox.RenderSize)), $"{name}: the whole help can be seen");
            await Shot($"note-{name}");
        }
        // The panels with large letters.
        Appearance.ApplyTheme(ThemeChoice.Light);
        Book.ChecksCommand.Execute(null);
        await Settle(200);
        await Shot("checks-250");
        list = (ChecksPanel)Book.Panel!;
        list.ChangeCommand.Execute(list.Items.First(i => i.Where == "E2:E9"));
        await Settle(200);
        await Shot("checks-250-change");
        panel = (CheckPanel)Book.Panel!;
        panel.PickCommand.Execute(null);
        await Settle(200);
        Check(!View.SidePanel.IsVisible && grid.RectOf(3, 0) is not null, "the panel does not cover the sheet while cells are selected");
        Go("A2:A4");
        await Shot("checks-250-picking");
        var done = All<Button>(View).Single(b => b.IsVisible && b.Command == panel.PickCommand);
        ((System.Windows.Automation.Provider.IInvokeProvider)new System.Windows.Automation.Peers.ButtonAutomationPeer(done)).Invoke();
        await Settle(200);
        Check(View.SidePanel.IsVisible && panel.SourceText == "A2:A4" && A1.Range(Book.Place.Area) == "E2:E9", $"and comes back with them: {panel.SourceText} {A1.Range(Book.Place.Area)}");
        ((CheckPanel)Book.Panel!).CancelCommand.Execute(null);
        Book.ClosePanel();
        host.Settings.Update(s => (s.Theme, s.TextScale) = (ThemeChoice.Light, 1));
        await Settle(200);
        // In English.
        Loc.Instance.SetLanguage("en");
        Book.ChecksCommand.Execute(null);
        await Settle(200);
        list = (ChecksPanel)Book.Panel!;
        Check(list.Items.Any(i => i.Text == "Whole number: between 1 and 20"), "the checks in English");
        await Shot("checks-english");
        Loc.Instance.SetLanguage("hu");
        Book.ClosePanel();
        await Settle();
    }

    private async Task Tables()
    {
        await NewBook();
        var grid = View.Grid;
        Fill("A1", ["Tétel", "Mikor", "Összeg", "Ki fizette"], ["Lakbér", "2026.12.01.", "180000 Ft", "Anna"], ["Villany", "2026.12.05.", "12500 Ft", "Béla"], ["Gáz", "2026.12.07.", "21300 Ft", "Anna"], ["Víz", "2026.12.09.", "4300 Ft", "Béla"], ["Internet", "2026.12.10.", "7990 Ft", "Anna"]);
        Go("B3");
        TableInfo T(int i = 0) => Book.Book.Tables[i];
        string Where(int i = 0) => A1.Range(T(i).Area);

        // One press makes a table of a list with a header.
        Same(true, grid.Press(Key.T, ModifierKeys.Control), "Ctrl+T");
        await Settle(200);
        Same("A1:D6", Where(), "the whole list has become a table");
        var panel = (TablePanel)Book.Panel!;
        Check(panel.IsTable && Book.IsInTable && View.SidePanel.IsVisible, "and its panel is open");
        Check(grid.IsFocused, "one can go on typing in the sheet");
        Same(0.0, All<ScrollViewer>(View.SidePanel).First().VerticalOffset, "the panel shows its top");
        await Shot("table-made");
        Check(Enumerable.Range(0, 4).All(c => !Enumerable.Range(1, 5).Any(r => Book.Editor.Shown(Sheet, r, c).StartsWith('#')) && grid.Metrics.WidthForHeader(0, c) is null), "the columns are wide enough for the header and its buttons");
        Same("csíkos / kék", $"{panel.Kind} / {panel.Tone}", "the usual look is striped and blue");
        Check(panel.KindChoices.Count == 9 && panel.ColorChoices.Count == 7, $"{panel.KindChoices.Count} kinds, {panel.ColorChoices.Count} colours");

        // Typing below it, and Tab at its end.
        Go("A7");
        Type("Tüzifa", Key.Tab);
        Same("A1:D7 B7", Where() + " " + Book.Place.Active, "typing below makes it longer");
        Type("2026.12.12.", Key.Tab);
        Type("45000", Key.Tab);
        Same("45 000 Ft", Money("C7"), "what is typed looks like the rows above");
        Type("Béla", Key.Tab);
        await Settle();
        Same("A1:D8 A8", Where() + " " + Book.Place.Active, "Tab in the last cell begins a new row");
        grid.Press(Key.Tab, ModifierKeys.Shift);
        Same("D7", Book.Place.Active.ToString(), "Shift+Tab goes back to the row before");
        grid.Press(Key.Tab, ModifierKeys.None);
        Go("D8");
        grid.Press(Key.Tab, ModifierKeys.None);
        Same("A1:D8 E8", Where() + " " + Book.Place.Active, "one empty row is enough");
        Shell.UndoCommand.Execute(null);
        Same("A1:D7", Where(), "the new row is undone");

        // A new column, and a formula for all of it.
        Go("E1");
        Type("Fele");
        Same("A1:E7", Where(), "typing beside it makes it wider");
        Go("E3");
        Type("=[@Összeg]/2");
        await Settle();
        Same("6 250 Ft|22 500 Ft", Money("E3") + "|" + Money("E7"), "a formula fills the column");
        Go("H3");
        Type("=[@Összeg]");
        await Settle();
        Check(Book.Problem?.StartsWith(Loc.Get("refused.tableUnnamed"), StringComparison.Ordinal) == true, "outside the table its name is asked for");
        View.Grid.Editor.Cancel();

        // Totals.
        Go("C4");
        panel.TotalsRow = true;
        await Settle(200);
        Same("A1:E8", Where(), "a row of totals");
        Same("Összesen", Shown("A8"), "its label");
        Same("„Összeg” oszlop alatt:", panel.TotalOf, "the panel asks about the column of the active cell");
        Same(TotalKind.None, panel.Total!.Value, "nothing there yet");
        panel.Total = panel.Totals.First(o => o.Value == TotalKind.Sum);
        await Settle();
        Same("271 090 Ft", Money("C8"), "the sum");
        Go("D4");
        panel.Total = panel.Totals.First(o => o.Value == TotalKind.Count);
        Same("6", Shown("D8"), "how many are filled in");
        var box = All<ComboBox>(View.SidePanel).First(b => b.IsVisible);
        Same("hány van kitöltve", box.SelectedItem?.ToString(), "the box shows the choice");
        Go("C4");
        await Settle();
        Same("összeg", box.SelectedItem?.ToString(), "and follows the column");
        panel.AddRowCommand.Execute(null);
        await Settle();
        Same("A1:E9 A8", Where() + " " + Book.Place.Active, "a new row at the end, above the totals");
        Type("Szemétdíj", Key.Tab);
        Type("2026.12.20.", Key.Tab);
        Type("1000");
        Same("272 090 Ft", Money("C9"), "which count it at once");
        await Shot("table-totals");

        // Name.
        panel.Name = "két szó";
        Check(panel.IsRenamed, "a new name can be used");
        panel.RenameCommand.Execute(null);
        await Settle();
        Check(panel.Problem?.Contains("két szó", StringComparison.Ordinal) == true, "a wrong name is explained");
        await Shot("table-name");
        panel.Name = "Költségek";
        panel.DefaultCommand!.Execute(null);
        Check(T().Name == "Költségek" && panel.Problem is null && !panel.IsRenamed, "renamed with Enter");
        Go("H1");
        Type("=SZUM(Költségek[Összeg])");
        Same("272 090 Ft", Money("H1"), "and used in a formula");
        Check(!panel.IsTable && Book.Panel == panel, "outside the table the panel offers to make one");
        Go("B2");
        Check(panel.IsTable && panel.Name == "Költségek", "and shows it again inside");

        // Looks: with the keyboard, and undone together.
        await Settle(200);
        var kinds = All<ListBox>(View.SidePanel).First(l => ReferenceEquals(l.ItemsSource, panel.KindChoices));
        kinds.BringIntoView();
        await Settle();
        var first = (ListBoxItem)kinds.ItemContainerGenerator.ContainerFromIndex(0);
        first.Focus();
        for (var i = 1; i <= 3; i++)
        {
            kinds.SelectedIndex = i;
            await Settle(60);
        }
        Same("TableStyleLight16", T().StyleName, "going along the pictures tries them");
        Check(ReferenceEquals(kinds.ItemContainerGenerator.ContainerFromIndex(0), first), "the pictures stay the same ones, so the keyboard keeps its place");
        panel.Tone = panel.ColorChoices[3];
        Same("TableStyleLight18", T().StyleName, "another colour");
        await Shot("table-looks");
        Shell.UndoCommand.Execute(null);
        await Settle();
        Same("TableStyleMedium2 csíkos", $"{T().StyleName} {panel.Kind}", "one undo takes back all that was tried");
        foreach (var kind in panel.KindChoices.ToList())
        {
            panel.Kind = kind;
            await Shot("table-kind-" + kind.Number, View.Grid);
        }
        Check(!panel.HasColors && T().StyleName is null, "a table can be without a look");
        panel.Kind = panel.KindChoices[2];
        panel.Tone = panel.ColorChoices[6];
        (panel.FirstColumn, panel.LastColumn, panel.ColumnStripes, panel.RowStripes) = (true, true, true, false);
        await Shot("table-options");
        (panel.FirstColumn, panel.LastColumn, panel.ColumnStripes, panel.RowStripes) = (false, false, false, true);

        // The buttons in the header, with the mouse.
        var head = grid.RectOf(0, 3)!.Value;
        grid.Press(new Point(head.Right - 8, head.Bottom - 8), false, 1, ModifierKeys.None);
        await Settle(200);
        var filter = Book.Panel as FilterPanel;
        Same(3, filter?.Items.Count, "the button in the header opens the filter, with the new row in it");
        filter!.Items.First(i => i.Text == "Béla").IsOn = false;
        filter.ApplyCommand.Execute(null);
        await Settle();
        Check(Sheet.Cells.Props(2).Hidden && !Sheet.Cells.Props(1).Hidden && !Sheet.Cells.Props(8).Hidden, "rows are hidden, the totals are not");
        Same("210 290 Ft", Money("C9"), "the totals count what can be seen");
        await Shot("table-filtered");
        Go("C2");
        Book.ShowAllCommand.Execute(null);
        Book.SortCommand.Execute("down");
        await Settle();
        Same("Lakbér|Tüzifa|Szemétdíj|Összesen", $"{Shown("A2")}|{Shown("A3")}|{Shown("A8")}|{Shown("A9")}", "sorted, with the totals staying below");

        // Rows of the table only.
        Fill("H6", ["mellette"]);
        Go("A4");
        var menu = Ribbon.CellMenu(Book);
        Check(menu.Items.OfType<MenuItem>().Any(m => m.Header as string == "Új sor a táblázatba, fölé") && menu.Items.OfType<MenuItem>().Any(m => m.Header as string == "Sor törlése a táblázatból"), "the menu of a cell offers rows of the table");
        Book.TableRowsCommand.Execute("above");
        Same("A1:E10 mellette", Where() + " " + Shown("H6"), "a row in the table, what is beside it stays");
        Book.DeleteCommand.Execute(null);
        Same("A1:E9 mellette", Where() + " " + Shown("H6"), "and out again");

        // Another size.
        Go("A1:C9");
        Check(panel.CanResize || Book.Panel is not TablePanel, "another size can be chosen");
        Book.TableCommand.Execute(null);
        panel = (TablePanel)Book.Panel!;
        panel.ResizeCommand.Execute(null);
        Check(Where() == "A1:E9", "not while there is a row of totals");
        panel.TotalsRow = false;
        Go("A1:C8");
        await Settle();
        await Shot("table-resize");
        panel.ResizeCommand.Execute(null);
        Same("A1:C8", Where(), "the table has the size of the selection");
        Shell.UndoCommand.Execute(null);

        // A list of texts only: the program asks.
        Book.ClosePanel();
        Fill("J1", ["Név", "Város"], ["Anna", "Pécs"], ["Béla", "Győr"]);
        Go("J2");
        Book.TableCommand.Execute(null);
        await Settle(200);
        panel = (TablePanel)Book.Panel!;
        Check(panel.CanMake && panel.Header && Book.Book.Tables.Count == 1, "where the first row may be a header the panel asks");
        Same("Ebből lesz táblázat: J1:K3", panel.AreaText, "and tells what it would take");
        Check(All<CheckBox>(View.SidePanel).First(b => b.IsVisible).IsFocused, "with the keyboard at its first question");
        await Shot("table-ask");
        panel.Header = false;
        panel.MakeCommand.Execute(null);
        await Settle(200);
        Same("J1:K4 Oszlop1 Név", $"{Where(1)} {Shown("J1")} {Shown("J2")}", "without a header the columns get names");
        Check(grid.IsFocused, "and the keyboard is back in the sheet");
        Go("B2");
        panel.RowStripes = false;
        Go("J2");
        panel.RowStripes = false;
        Shell.UndoCommand.Execute(null);
        Same("False True", $"{T(0).RowStripes} {T(1).RowStripes}", "the looks of two tables are two steps");
        Shell.UndoCommand.Execute(null);
        Go("J2");
        Shell.UndoCommand.Execute(null);
        Go("M20");
        Check(panel.HasNoList && !panel.MakeCommand.CanExecute(null), "in an empty place there is nothing to make a table of");
        await Shot("table-no-list");

        // Large letters, dark and neon colours.
        Go("C3");
        foreach (var (theme, percent) in new[] { (ThemeChoice.Dark, 100), (ThemeChoice.Neon, 100), (ThemeChoice.Light, 250), (ThemeChoice.Dark, 250) })
        {
            host.Settings.Update(s => (s.Theme, s.TextScale) = (theme, percent / 100.0));
            Appearance.ApplyTheme(theme);
            await Settle(200);
            await Shot($"table-{theme}-{percent}".ToLowerInvariant());
            var scroll = All<ScrollViewer>(View.SidePanel).First();
            Check(scroll.ExtentWidth <= scroll.ViewportWidth + 1, $"{theme} {percent}: nothing sticks out of the panel ({scroll.ExtentWidth:0} of {scroll.ViewportWidth:0})");
            scroll.ScrollToVerticalOffset(scroll.ScrollableHeight * 0.5);
            await Shot($"table-{theme}-{percent}-middle".ToLowerInvariant());
            scroll.ScrollToEnd();
            await Shot($"table-{theme}-{percent}-end".ToLowerInvariant());
        }
        host.Settings.Update(s => (s.Theme, s.TextScale) = (ThemeChoice.Light, 1));
        Appearance.ApplyTheme(ThemeChoice.Light);
        await Settle(200);

        // In English, on paper, in a file, and a plain list again.
        Loc.Instance.SetLanguage("en");
        await Settle(200);
        panel = (TablePanel)Book.Panel!;
        Check(panel.Kind?.Text == "colourful" && panel.Title == "Table", $"in English: {panel.Kind}");
        await Shot("table-english");
        Loc.Instance.SetLanguage("hu");
        await Settle(200);
        SavePages(new SheetPages(Sheet, PageSettings.Of(Sheet), Book.PicturesOf(Sheet), "", DateTime.Now), "table-print");
        var path = Path.Combine(OutDir, "tablazat.xlsx");
        _picker.Answers.Enqueue(path);
        Shell.SaveAsCommand.Execute(null);
        await Until(() => File.Exists(path) && IsFree, "saved");
        var again = XlsxReader.Read(File.ReadAllBytes(path), Loc.Instance.Texts.Culture);
        Same("Költségek A1:E8", $"{again.Tables[0].Name} {A1.Range(again.Tables[0].Area)}", "the table is in the file");
        panel = (TablePanel)Book.Panel!;
        Go("C3");
        panel.PlainCommand.Execute(null);
        await Settle();
        Check(Book.Book.Tables.Count == 0 && !panel.IsTable && Book.Book.Styles[Sheet.StyleAt(0, 0)].Bold, "a plain list again, with its colours");
        Same("272 090 Ft", Money("H1"), "the formulas still work");
        await Shot("table-plain");
        Book.ClosePanel();
    }

    private async Task Files()
    {
        await NewBook();
        Fill("A1", ["Tétel", "Ár"], ["Alma", "450"], ["Körte", "=B2*2"]);
        Go("B3");
        Book.Zoom = 1.2;
        var path = Path.Combine(OutDir, "mentett.xlsx");
        _picker.Answers.Enqueue(path);
        Shell.SaveCommand.Execute(null);
        await Until(() => File.Exists(path) && IsFree, "saved");
        await Settle(200);
        Check(!Book.Book.History.IsDirty, "nothing left to save");
        var again = XlsxReader.Read(File.ReadAllBytes(path), Loc.Instance.Texts.Culture);
        Same("900", new Editor(again).Shown(again.Sheets[0], 2, 1), "the formula and its result are in the file");
        Fill("A4", ["Szilva", "1000"]);
        Shell.SaveCommand.Execute(null);
        await Until(() => !Book.Book.History.IsDirty && IsFree, "saved again under the same name");
        Check(Directory.GetFiles(OutDir, "*.tmp").Length == 0 && Directory.GetFiles(OutDir, "*~*").Length == 0, "no temporary files left");

        // Another program has changed the file in the meantime.
        File.WriteAllBytes(path, XlsxWriter.Write(again, XlsxKind.Workbook, again.Sheets[0]));
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(5));
        Fill("A5", ["Barack", "5"]);
        Shell.SaveCommand.Execute(null);
        await Answer(-1);
        Check(Book.Book.History.IsDirty, "a file changed by others is not overwritten without asking");

        // Text files.
        var csv = Path.Combine(OutDir, "szoveg.csv");
        _picker.Answers.Enqueue(csv);
        Shell.SaveAsCommand.Execute(null);
        await Answer(1);
        await Until(() => File.Exists(csv) && IsFree, "saved as text after a warning");
        Check(File.Exists(csv) && File.ReadAllText(csv).Contains("Körte;900", StringComparison.Ordinal), "values, separated the Hungarian way");

        // Work left over from a crash.
        Fill("A6", ["Dió", "7"]);
        Shell.KeepForRecovery(force: true);
        var kept = Directory.Exists(host.Paths.RecoveryDir) ? Directory.GetFiles(host.Paths.RecoveryDir, "*.json") : [];
        Check(kept.Length > 0, "unsaved work is put by");
        // As if the program that kept it had crashed: another process.
        foreach (var f in kept)
        {
            var copy = Path.Combine(host.Paths.RecoveryDir, "crashed");
            var node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(f))!;
            File.Copy(Path.ChangeExtension(f, (string)node["Extension"]!), copy + (string)node["Extension"]!, true);
            node["ProcessStart"] = 1;
            File.WriteAllText(copy + ".json", node.ToJsonString());
        }
        await NewBook();
        Shell.MenuCommand.Execute(null);
        await Settle(200);
        await Shot("menu-recovery");
        var found = host.Recovery.Find();
        Check(found.Count > 0, "unsaved work is offered again");
        if (found.Count > 0)
        {
            await Shell.RecoverAsync(found[0]);
            await Settle(300);
            Same("Dió", Shown("A6"), "recovered");
            Check(Book.Book.History.IsDirty || !Shell.IsMenuShown, "and still to be saved");
        }

        // Files that cannot be opened.
        var bad = Path.Combine(OutDir, "hibas.xlsx");
        File.WriteAllBytes(bad, [0x89, 0x50, 0x4E, 0x47, .. Enumerable.Range(0, 400).Select(i => (byte)(i * 7))]);
        Shell.OpenPathCommand.Execute(bad);
        await Until(() => Shell.Dialog is not null, "a file that cannot be opened is told of");
        await Settle(200);
        await Shot("cannot-open");
        Same(Loc.F("Open_Damaged", "hibas.xlsx"), Shell.Dialog?.Text, "a file that is not what its name says");
        await Answer(-1);
        Shell.OpenPathCommand.Execute(Path.Combine(OutDir, "nincs-ilyen.xlsx"));
        await Answer(-1);

        // Windows is being shut down: its way of closing windows takes no "no" for an answer.
        int Kept() => Directory.GetFiles(host.Paths.RecoveryDir, "*.json").Length;
        var ending = host.NewWindow();
        ending.ViewModel.NewCommand.Execute(null);
        await Settle(200);
        var count = Kept();
        ((WorkbookViewModel)ending.ViewModel.Document!).Editor.SetInput(((WorkbookViewModel)ending.ViewModel.Document!).Sheet, 0, 0, "x");
        typeof(Window).GetMethod("InternalClose", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(ending, [false, true]);
        await Settle(60);
        Check(!host.Windows.Contains(ending), "closed without waiting for an answer");
        Same(count + 1, Kept(), "unsaved work is put by when Windows is shut down");

        // Closing: thinking it over, then saving.
        Check(Book.Book.History.IsDirty, "the recovered work is not saved yet");
        var window = _window;
        window.Close();
        await Answer(-1);
        Check(host.Windows.Contains(window), "the window stays when closing is thought over");
        _window = host.NewWindow();
        window.Close();
        await Settle(60);
        window.ViewModel.Dialog?.Choices[0].Command.Execute(null);
        for (var i = 0; i < 100 && host.Windows.Contains(window); i++)
        {
            // The question about what a text file does not keep.
            await Settle(60);
            if (window.ViewModel.Dialog is { } more)
            {
                Note("      asked: " + more.Title);
                more.Choices[^1].Command.Execute(null);
            }
        }
        Check(!host.Windows.Contains(window), "saved and closed");
        Check(File.ReadAllText(csv).Contains("Dió"), "with what was recovered");
        await NewBook();
    }

    private async Task Sample()
    {
        foreach (var name in new[] { "sample.xlsx", "sample.xlsm" })
        {
            var source = Path.Combine(host.Paths.DataDir, name);
            if (!File.Exists(source))
            {
                Check(false, $"{name} is there");
                continue;
            }
            var path = Path.Combine(OutDir, name);
            File.Copy(source, path, true);
            await NewBook();
            await Shell.OpenAsync(path);
            await Settle(400);
            Same(path, Shell.FilePath, name + " opened");
            // Of the one without macros everything can be shown by now.
            Check(Book.Notice is { Length: > 0 } == name.EndsWith('m'), "said what is kept: " + Book.Notice);
            foreach (var tab in Book.Tabs.Select(t => t.Sheet).ToList())
            {
                Book.Show(tab);
                await Shot($"{Path.GetExtension(name)[1..]}-{tab.SheetId}");
            }
            Book.Show(Book.Book.Sheets[0]);
            Book.CompareCommand.Execute(null);
            await Until(() => Book.Panel is ComparePanel, "compared with the stored results");
            await Shot("panel-compare");
            Book.ClosePanel();
            Go("A20");
            Type("Új sor");
            Shell.SaveCommand.Execute(null);
            // As long as Until waits: beside two dozen other windows three seconds were not always enough.
            for (var i = 0; i < 180 && Book.Book.History.IsDirty; i++)
            {
                if (Shell.HasDialog)
                {
                    Note("      asked: " + Shell.Dialog!.Title);
                    Shell.Dialog.Choices[^1].Command.Execute(null);
                }
                await Task.Delay(50);
            }
            Check(!Book.Book.History.IsDirty, name + " saved");
            using var before = new System.IO.Compression.ZipArchive(File.OpenRead(source));
            using var after = new System.IO.Compression.ZipArchive(File.OpenRead(path));
            var missing = before.Entries.Select(e => e.FullName).Except(after.Entries.Select(e => e.FullName)).Except(["xl/calcChain.xml"]).ToList();
            Same("", string.Join(", ", missing), "no part of the file is lost");
        }
    }

    private async Task Printing()
    {
        await NewBook();
        Fill("A1", ["Sorszám", "Megnevezés", "Összeg", "Megjegyzés"]);
        Book.Book.History.Run("undo.type", () =>
        {
            for (var r = 1; r <= 120; r++)
            {
                Fill($"A{r + 1}", [$"{r}", $"Tétel {r}", $"{r * 1375}", r % 7 == 0 ? "hosszabb megjegyzés ehhez a tételhez" : ""]);
            }
        }, null);
        Go("C2:C121");
        Book.FormatCommand.Execute("#,##0\\ \"Ft\"");
        Go("A1:D1");
        Book.BoldCommand.Execute(null);
        Book.BorderCommand.Execute(BorderKind.Bottom);
        Shell.PrintCommand.Execute(null);
        await Settle(300);
        var page = (PrintPage)Shell.Page;
        var vm = page.ViewModel;
        Check(vm.Pages.PageCount >= 3, $"several pages: {vm.Pages.PageCount}");
        Check(vm.Pages.Pages.Max(x => x.Col2) > 3, "a long text in the last column is printed to its end");
        vm.PageNumbers = true;
        vm.RepeatTop = true;
        vm.SheetTitle = true;
        vm.Shown = 1;
        await Shot("print");
        SavePages(vm.Pages, "print");
        vm.Landscape = true;
        vm.Fit = PrintFit.Page;
        Same(1, vm.Pages.PageCount, "everything on one page");
        vm.GridLines = true;
        var values = new HeaderText.Values(3, 9, new DateTime(2026, 3, 15, 8, 5, 0), "Lap", "f.xlsx", "C:\\", System.Globalization.CultureInfo.GetCultureInfo("hu-HU"));
        var header = HeaderText.Parse("&L&\"Arial,Bold\"&14&A && társa&C&P+2 / &N&R&Kff0000&D &I&F", values);
        Same("Lap & társa", string.Concat(header[0].Select(x => x.Text)), "left part of a header");
        Check(header[0][0] is { Font: "Arial", Size: 14, Bold: true }, "with its font");
        Same("5 / 9", string.Concat(header[1].Select(x => x.Text)), "middle part of a header");
        Same("2026. 03. 15. f.xlsx", string.Concat(header[2].Select(x => x.Text)), "right part of a header");
        vm.Headings = true;
        await Shot("print-one-page");
        SavePages(vm.Pages, "print-one");
        vm.What = PrintWhat.Selection;
        vm.Fit = PrintFit.Normal;
        Same(1, vm.Pages.PageCount, "only the selection");
        var xps = Path.Combine(OutDir, "print.xps");
        using (var document = new System.Windows.Xps.Packaging.XpsDocument(xps, FileAccess.ReadWrite))
        {
            System.Windows.Xps.Packaging.XpsDocument.CreateXpsDocumentWriter(document).Write(vm.Pages);
        }
        Check(new FileInfo(xps).Length > 1000, "the print system takes the pages");
        Shell.BackCommand.Execute(null);
        Check(Shell.IsDocumentShown, "back to the sheet");
        Check(PageSettings.Of(Sheet).Landscape, "the settings are kept with the sheet");
    }

    private void SavePages(System.Windows.Documents.DocumentPaginator pages, string name)
    {
        for (var i = 0; i < Math.Min(3, pages.PageCount); i++)
        {
            var p = pages.GetPage(i);
            var bitmap = new RenderTargetBitmap((int)p.Size.Width, (int)p.Size.Height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(p.Visual);
            SavePng(bitmap, Path.Combine(OutDir, $"{name}-page{i + 1}.png"));
        }
    }

    private async Task Looks()
    {
        await NewBook();
        Fill("A1", ["Hónap", "Bevétel", "Kiadás", "Egyenleg"], ["Január", "250000", "198000", "=B2-C2"], ["Február", "245000", "261000", "=B3-C3"], ["Március", "252000", "187500", "=B4-C4"]);
        Go("A1:D1");
        Book.BoldCommand.Execute(null);
        Book.FillColorCommand.Execute(0xDCE9FA);
        Go("B2:D4");
        Book.FormatCommand.Execute("#,##0\\ \"Ft\";[Red]\\-#,##0\\ \"Ft\"");
        Go("A1:D4");
        Book.BorderCommand.Execute(BorderKind.All);
        Book.AutoSizeCommand.Execute("cols");
        Go("D3");
        foreach (var (theme, name) in new[] { (ThemeChoice.Dark, "dark"), (ThemeChoice.Neon, "neon") })
        {
            host.Settings.Update(s => s.Theme = theme);
            Appearance.ApplyTheme(theme);
            await Shot("theme-" + name);
            Book.FormatCellsCommand.Execute(null);
            await Shot($"theme-{name}-panel");
            Book.ClosePanel();
        }
        Shell.MenuCommand.Execute(null);
        await Shot("neon-menu");
        Shell.SettingsCommand.Execute(null);
        await Shot("neon-settings");
        Shell.Home();
        host.Settings.Update(s => s.Theme = ThemeChoice.Light);
        Appearance.ApplyTheme(ThemeChoice.Light);
        foreach (var percent in (int[])[150, 250])
        {
            host.Settings.Update(s => s.TextScale = percent / 100.0);
            await Settle(300);
            await Shot($"text-{percent}");
            Check(View.Grid.RectOf(0, 0) is not null, $"cells can be seen at {percent} %");
            Check(View.Grid.ActualHeight > 60, $"the sheet has room at {percent} %: {View.Grid.ActualHeight:0}");
            Book.FindCommand.Execute(null);
            await Settle(200);
            await Shot($"text-{percent}-panel");
            Book.ClosePanel();
            if (View.Ribbon.Folds)
            {
                View.Ribbon.Show(0);
                await Shot($"text-{percent}-buttons");
                View.Ribbon.FoldAgain();
            }
        }
        Shell.PrintCommand.Execute(null);
        await Settle(200);
        await Shot("text-250-print");
        Shell.Home();
        Shell.MenuCommand.Execute(null);
        await Shot("text-250-menu");
        Shell.Home();
        host.Settings.Update(s => (s.TextScale, s.IconSize, s.TextWeight) = (1.3, IconSize.ExtraLarge, TextWeight.Bold));
        await Settle(200);
        View.Ribbon.Show(0);
        await Shot("big-icons");
        Check(All<Symbol>(View.Ribbon).Select(s => s.Size).ToHashSet().IsSupersetOf([36.0, 52.0]), "the symbols of the sheet's buttons follow the setting");
        host.Settings.Update(s => s.TextWeight = TextWeight.SemiBold);
        await Settle(200);
        await Shot("semi-bold");
        host.Settings.Update(s => (s.TextScale, s.IconSize, s.TextWeight) = (1, IconSize.Medium, TextWeight.Normal));
        Loc.Instance.SetLanguage("en");
        await Settle(200);
        Go("D5");
        Type("=SUM(D2:D4)");
        await Settle();
        Go("D5");
        await Settle();
        Same("=SUM(D2:D4)", View.FormulaBar.Text, "English function names in English");
        await Shot("english");
        var nameless = All<ButtonBase>(View).Where(b => b.IsVisible && b is not RepeatButton && string.IsNullOrEmpty(System.Windows.Automation.AutomationProperties.GetName(b)) && !All<TextBlock>(b).Any(t => t.Text.Length > 0)).ToList();
        Same(0, nameless.Count, "every button has a name for screen readers: " + string.Join(", ", nameless.Select(b => b.Name + "/" + b.ToolTip)));
        Loc.Instance.SetLanguage("hu");
        await Settle();
        Same("=SZUM(D2:D4)", View.FormulaBar.Text, "and Hungarian ones again");
        (_window.Width, _window.Height) = (760, 620);
        await Settle(200);
        await Shot("small-window");
        Book.SortPanelCommand.Execute(null);
        await Shot("small-window-panel");
        Book.ClosePanel();
        (_window.Width, _window.Height) = (1380, 880);
        await Settle();
    }

    private async Task Sheets()
    {
        await NewBook();
        Fill("A1", ["5"]);
        Book.AddSheetCommand.Execute(null);
        Same("Munka2", Sheet.Name, "a new sheet");
        Go("A1");
        Type("=Munka1!A1*2");
        Same("10", Shown("A1"), "a formula to the other sheet");
        Book.SheetCommand.Execute("rename");
        await Settle(200);
        var panel = (SheetPanel)Book.Panel!;
        panel.Name = "Össze/sítő";
        panel.RenameCommand.Execute(null);
        Check(panel.Problem is { Length: > 0 }, "a wrong name is explained");
        panel.Name = "Összesítő";
        panel.RenameCommand.Execute(null);
        panel.ColorCommand.Execute(0xEF7A1A);
        Same("Összesítő", Book.Tabs[1].Name, "renamed");
        await Shot("panel-sheet");
        Book.SheetCommand.Execute("copy");
        Same(3, Book.Tabs.Count, "copied");
        Book.SheetCommand.Execute("left");
        Book.SheetCommand.Execute("hide");
        Same(2, Book.Tabs.Count, "hidden");
        Same(1, Book.HiddenSheets.Count, "and can be shown again");
        Book.Unhide(Book.HiddenSheets[0]);
        Book.SheetCommand.Execute("delete");
        Same(2, Book.Tabs.Count, "deleted");
        Shell.UndoCommand.Execute(null);
        Same(3, Book.Tabs.Count, "brought back");
        Book.NextSheet(-1);
        Go("B2");
        Book.SizeCommand.Execute("cols");
        var size = (SizePanel)Book.Panel!;
        size.Text = "25";
        size.ApplyCommand.Execute(null);
        Check(Sheet.ColumnAt(1)?.Width is 25, "column width in numbers");
        await Shot("panel-size");
        Book.HideCommand.Execute("hideCols");
        Check(Sheet.ColumnAt(1)?.Hidden == true, "column hidden");
        Go("C1");
        Book.HideCommand.Execute("showCols");
        Check(Sheet.ColumnAt(1)?.Hidden != true, "and shown from its neighbour");
        Book.ClosePanel();
        await Settle();
    }

    private async Task Speed()
    {
        await NewBook();
        var culture = Loc.Instance.Texts.Culture;
        var text = new StringBuilder("Sorszám;Név;Összeg;Dátum;Arány\n");
        for (var i = 1; i <= 60_000; i++)
        {
            text.Append(culture, $"{i};Név {i % 977};{i * 13.5:0.0};{new DateTime(2020, 1, 1).AddDays(i % 2000):yyyy.MM.dd.};{i % 100 / 100.0:0.00}\n");
        }
        var path = Path.Combine(OutDir, "nagy.csv");
        File.WriteAllText(path, text.ToString(), new UTF8Encoding(true));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        await Shell.OpenAsync(path);
        await Settle(0);
        Limit("300,000 cells opened", 15000);
        void Limit(string what, int most)
        {
            var ms = clock.ElapsedMilliseconds;
            Check(ms < most, $"{what}: {ms} ms");
            clock.Restart();
        }
        clock.Restart();
        for (var i = 0; i < 40; i++)
        {
            View.Grid.ScrollRows(3);
            await Dispatcher.Yield(DispatcherPriority.Background);
        }
        Limit("40 steps of scrolling", 6000);
        Go("G1");
        Type("=SZUM(C2:C60001)");
        await Settle(0);
        Limit("a sum of 60,000 cells", 3000);
        for (var i = 0; i < 20; i++)
        {
            View.Grid.Press(Key.Down, ModifierKeys.None);
            await Dispatcher.Yield(DispatcherPriority.Background);
        }
        Limit("20 steps with the arrow", 3000);
        Go("C2");
        Book.SortCommand.Execute("down");
        await Settle(0);
        Limit("sorting 60,000 rows", 15000);
        Same("60000", Shown("A2"), "the largest first");
        // Rules for the whole length of the list: what needs every cell is worked out once.
        Area Column(int col) => new(1, col, 60_000, col);
        Book.Editor.AddRule(Sheet, [Column(2)], new RuleDraft(RuleKind.Scale) { Colors = [new(0xF8696B), new(0xFFEB84), new(0x63BE7B)] });
        Book.Editor.AddRule(Sheet, [Column(0)], new RuleDraft(RuleKind.Bar) { Colors = [new(0x8DB8E8)] });
        Book.Editor.AddRule(Sheet, [Column(1)], new RuleDraft(RuleKind.Duplicate) { Look = new StyleChange { Bold = true } });
        Book.Editor.AddRule(Sheet, [Column(3)], new RuleDraft(RuleKind.Top) { Rank = 10, Percent = true, Look = new StyleChange { Fill = 0xFFC7CE } });
        Book.Editor.AddRule(Sheet, [Column(4)], new RuleDraft(RuleKind.Icons) { Icons = "5Quarters" });
        View.Grid.ScrollTo(1, 0);
        await Settle(0);
        Limit("five rules for 60,000 rows", 6000);
        for (var i = 0; i < 40; i++)
        {
            View.Grid.ScrollRows(3);
            await Dispatcher.Yield(DispatcherPriority.Background);
        }
        Limit("40 steps of scrolling with rules", 6000);
        Go("C5");
        Type("99999999");
        await Settle(0);
        Limit("a change that every rule has to follow", 3000);
        // A list of the whole length, and as many cells to be looked through.
        Book.Editor.SetCheck(Sheet, null, [Column(5)], new CheckDraft(CheckKind.List) { First = "=A2:A60001" });
        Book.Editor.SetCheck(Sheet, null, [Column(2)], new CheckDraft(CheckKind.Number) { Comparison = Comparison.AtMost, First = "100000" });
        Go("F2");
        clock.Restart();
        View.Grid.Editor.OpenChoices();
        await Settle(0);
        Limit("a list of 60,000 opened", 3000);
        Same(Matrix.Sheets.Model.Choices.MaxShown, View.Grid.Editor.Offered.Count, "as many lines as can be looked through");
        View.Grid.Editor.Box.Text = "5999";
        await Settle(0);
        Limit("and narrowed", 1500);
        View.Grid.Editor.Cancel();
        Book.ChecksCommand.Execute(null);
        ((ChecksPanel)Book.Panel!).Marks = true;
        await Settle(0);
        Limit("60,000 cells looked through for wrong data", 3000);
        Check(((ChecksPanel)Book.Panel!).HasWrong, "wrong ones are found");
        Book.ClosePanelCommand.Execute(null);
        var xlsx = Path.Combine(OutDir, "nagy.xlsx");
        _picker.Answers.Enqueue(xlsx);
        Shell.SaveAsCommand.Execute(null);
        await Until(() => File.Exists(xlsx) && !Book.Book.History.IsDirty && IsFree, "saved");
        Limit("saving 300,000 cells with checking", 30000);
        await Shot("large");
        // The same list as a table: stripes, a formula for every row, totals, and a new row at its end.
        Go("B3");
        clock.Restart();
        View.Grid.Press(Key.T, ModifierKeys.Control);
        await Settle(0);
        Limit("a table of 60,000 rows", 5000);
        for (var i = 0; i < 40; i++)
        {
            View.Grid.ScrollRows(3);
            await Dispatcher.Yield(DispatcherPriority.Background);
        }
        Limit("40 steps of scrolling in the table", 6000);
        Go("A60002");
        Type("60001");
        await Settle(0);
        Limit("a new row at its end", 3000);
        Same("A1:E60002 =SZUM(C2:C60002)", $"{A1.Range(Book.Book.Tables[0].Area)} {Book.Editor.EditText(Sheet, 0, 6)}", "the table and the sum beside it have the row");
        // Typing has left the table: the panel means the one the active cell is in.
        Go("C9");
        var table = (TablePanel)Book.Panel!;
        clock.Restart();
        table.TotalsRow = true;
        await Settle(0);
        Limit("a row of totals under 60,001 rows", 3000);
        table.Total = table.Totals.First(o => o.Value == TotalKind.Sum);
        await Settle(0);
        Limit("another total chosen", 3000);
        Same(1, Book.Book.Tables[0].TotalsRows, "the table has its totals");
        double Sum() => Sheet.ValueAt(60_002, 2).Number;
        var (sum, was) = (Sum(), Sheet.ValueAt(8, 2).Number);
        clock.Restart();
        Type("12");
        await Settle(0);
        Limit("a change the totals follow", 3000);
        Check(sum > 1e9 && Math.Abs(Sum() - (sum - was + 12)) < 0.001, $"and they are right: {sum} - {was} + 12 = {Sum()}");
        await Shot("large-table");

        // Charts are drawn once, and only moved while scrolling.
        await OpenCharts("sok diagram.xlsx");
        Book.Show(Book.Book.FindSheet("Diagramok")!);
        View.Grid.ScrollTo(0, 0);
        await Settle(0);
        var blue = Color.FromRgb(0x44, 0x72, 0xC4);
        var passed = new HashSet<string>();
        clock.Restart();
        for (var i = 0; i < 40; i++)
        {
            View.Grid.ScrollRows(3);
            await Dispatcher.Yield(DispatcherPriority.Background);
            passed.UnionWith(Book.PicturesOf(Sheet).Where(p => View.Grid.RectOf(p) is not null).Select(p => p.Name));
        }
        Limit("40 steps of scrolling among charts", 6000);
        Check(passed.Count >= 16 && View.Grid.IsDrawn && Dots(blue) > 2000, $"and they are drawn: {passed.Count} charts passed, {Dots(blue)} dots of blue");
        await RevealChart(ChartCalled("Oszlop"));
        var full = Dots(blue);
        clock.Restart();
        Book.Editor.SetInput(Book.Book.FindSheet("Adatok")!, 1, 1, "20");
        await Settle(0);
        Limit("a change the charts follow", 3000);
        Check(full - Dots(blue) > 1000, $"and the column is lower on the screen: {full} dots of blue, then {Dots(blue)}");
    }
}
