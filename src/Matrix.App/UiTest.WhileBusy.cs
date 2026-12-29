// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Matrix.Sheets.Pivots;
using Matrix.Sheets.UI;
using Matrix.Sheets.UI.Panels;
using Matrix.Sheets.UI.Printing;
using Matrix.Shell;

namespace Matrix.App;

/// <summary>Keys pressed while the window is busy, blank pages at the end, lists that set themselves off: what the last review of the window before 0.4 has found. MATRIX_UI_ONLY: one of them.</summary>
internal sealed partial class UiTest
{
    private async Task WhileBusy()
    {
        var only = Environment.GetEnvironmentVariable("MATRIX_UI_ONLY");
        Func<Task>[] all = [R8Spaces, R8TickBox, R8OtherWindow, R8Escape, R8CalledOff, R8Between, R8TabInForm, R8SpaceOnButton, R8Paste, R8BlankMerge, R8BlankColumn, R8BlankRule, R8BlankNote, R8BlankCentred, R8BlankLines, R8DrawingBug, R8HideShow, R8Held, R8InTurn, R8Finding, R8EveryPage, R8GoesOn, R8GoesOnRefused, R8LostTwice, R8Unseen, R8PagesTime, R8RefusedChoice, R8Circle];
        for (var i = 0; i < all.Length; i++)
        {
            // 22 to 24 begin with a program that has just started, and nothing kept: each of them only alone.
            if (string.IsNullOrEmpty(only) ? i is not (21 or 22 or 23) : only == (i + 1).ToString(CultureInfo.InvariantCulture))
            {
                await all[i]();
            }
        }
    }

    /// <summary>These keys were pressed before the notice came, and are heard when it is there.</summary>
    private void R8Pressed(params Key[] keys)
    {
        foreach (var key in keys)
        {
            _window.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(_window)!, (int)typeof(ShellViewModel).GetProperty("BusySince", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(Shell)! - 50, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        }
    }

    /// <summary>The window is busy for a moment; the keys were pressed just before that was said.</summary>
    private async Task R8Busy(params Key[] keys)
    {
        var all = Shell.WhileBusyAsync("próba", () =>
        {
            Thread.Sleep(200);
            return true;
        });
        R8Pressed(keys);
        await all;
        await Settle(200);
    }

    /// <summary>1: a text of two words, typed while the window was busy.</summary>
    private async Task R8Spaces()
    {
        await NewBook();
        Go("A1");
        View.FocusSheet();
        await R8Busy(Key.K, Key.E, Key.T, Key.Space, Key.S, Key.O, Key.Enter);
        Same("ket so", Shown("A1"), "two words with one space between them");
    }

    /// <summary>2: the space bar on a tick box.</summary>
    private async Task R8TickBox()
    {
        await NewBook();
        Go("B2:B4");
        Book.BoxesCommand.Execute(null);
        await Settle();
        Go("B2");
        View.FocusSheet();
        await R8Busy(Key.Space, Key.Down, Key.Space, Key.Down);
        Same("True|True|False", $"{Sheet.BoxAt(1, 1)}|{Sheet.BoxAt(2, 1)}|{Sheet.BoxAt(3, 1)}", "two boxes are ticked: " + View.Grid.Editor.Session + " [" + View.Grid.Editor.Text + "] active " + Book.Place.Active);
        Note($"      B2 [{Book.Editor.EditText(Sheet, 1, 1)}], B3 [{Book.Editor.EditText(Sheet, 2, 1)}], B4 [{Book.Editor.EditText(Sheet, 3, 1)}]");
        View.Grid.Editor.Cancel();
    }

    /// <summary>3: typed here, and then the user goes to another window of the program, which can be used meanwhile.</summary>
    private async Task R8OtherWindow()
    {
        await NewBook();
        Go("A1");
        View.FocusSheet();
        _other = host.NewWindow();
        _other.WindowStartupLocation = WindowStartupLocation.Manual;
        (_other.Width, _other.Height) = (900, 640);
        _other.ViewModel.NewCommand.Execute(null);
        await Settle(300);
        OtherBook.Editor.SetInput(OtherBook.Book.Sheets[0], 0, 0, "fontos");
        await Settle();
        View.FocusSheet();
        await Settle();
        Note($"      keyboard: {Keyboard.FocusedElement}, in this window {Keyboard.FocusedElement is DependencyObject d && Window.GetWindow(d) == _window}");
        var all = Shell.WhileBusyAsync("próba", () =>
        {
            Thread.Sleep(400);
            return true;
        });
        R8Pressed(Key.D7, Key.D5, Key.Enter);
        // The user goes to the other window.
        OtherBook.SheetView.Grid.Focus();
        Note($"      keyboard: {Keyboard.FocusedElement}, in the other window {Keyboard.FocusedElement is DependencyObject e && Window.GetWindow(e) == _other}; focus there: {_other.IsKeyboardFocusWithin}");
        await all;
        await Settle(300);
        Check(ShownThere("A1") == "fontos" && (Shown("A1") == "75" || Shown("A1") == "" && Shell.Toast == Loc.Get("Keys_Lost")), $"what was typed here is here, or it is told that it is lost, and nothing has changed in the other workbook: here [{Shown("A1")}] {Shell.Toast}, there [{ShownThere("A1")}]");
        await CloseOther();
    }

    /// <summary>4: typed, Escape because it was wrong, and the right one, all before the notice came.</summary>
    private async Task R8Escape()
    {
        await NewBook();
        Go("A1");
        View.FocusSheet();
        await R8Busy(Key.D1, Key.D2, Key.Escape, Key.D5, Key.Enter);
        Check(Shown("A1") is "5" or "", "“12”, Escape, “5”, Enter gives 5 (or nothing), and never 125: " + Shown("A1") + ", " + Shell.Toast);
    }

    /// <summary>5: the entry before is called off with Escape; what was typed after it was about the next cell.</summary>
    private async Task R8CalledOff()
    {
        await ALongList();
        Go("B2");
        View.FocusSheet();
        View.Grid.Editor.Begin("11", enterMode: true);
        var (always, typing) = (WorkbookViewModel.AlwaysAside, ShellViewModel.TypingPatience);
        (WorkbookViewModel.AlwaysAside, ShellViewModel.TypingPatience) = (true, 0);
        try
        {
            await Meanwhile(() => View.Grid.Editor.OnKey(Key.Enter, ModifierKeys.None), async () =>
            {
                R8Pressed(Key.D7, Key.D5, Key.Enter);
                await Task.Delay(50);
                Shell.StopCommand?.Execute(null);
            });
            await Settle(500);
        }
        finally
        {
            (WorkbookViewModel.AlwaysAside, ShellViewModel.TypingPatience) = (always, typing);
        }
        Check(Shown("B2") is not "1175", $"“11” and “75” were two numbers for two cells: B2 [{Shown("B2")}], B3 [{Shown("B3")}], editor [{(View.Grid.Editor.Session is null ? "-" : View.Grid.Editor.Text)}], {Shell.Toast}");
        View.Grid.Editor.Cancel();
    }

    /// <summary>6: a command that waits twice (a formula is worked out on its own after the entry): the keys come between the two.</summary>
    private async Task R8Between()
    {
        await NewBook();
        Shops();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Fill("P1", [Slow(20_000)]);
        var count = (int)Math.Clamp(20_000 / Math.Max(clock.Elapsed.TotalSeconds, 0.001) * 1.5, 20_000, 1_000_000);
        Fill("P1", [""]);
        View.FocusSheet();
        Go("F1");
        Type(Slow(count));
        await Settle(300);
        Go("D2");
        View.FocusSheet();
        var (always, typing, patience) = (WorkbookViewModel.AlwaysAside, ShellViewModel.TypingPatience, ShellViewModel.Patience);
        (WorkbookViewModel.AlwaysAside, ShellViewModel.TypingPatience, ShellViewModel.Patience) = (true, 50, 50);
        try
        {
            View.Grid.Editor.Begin("11", enterMode: true);
            await Meanwhile(() => View.Grid.Editor.OnKey(Key.Enter, ModifierKeys.None), async () =>
            {
                R8Pressed(Key.D7, Key.D5, Key.Enter);
                await Task.Yield();
            }, holds: false);
            await Settle(800);
            await Until(() => IsFree, "over");
        }
        finally
        {
            (WorkbookViewModel.AlwaysAside, ShellViewModel.TypingPatience, ShellViewModel.Patience) = (always, typing, patience);
        }
        Same("11|75", Shown("D2") + "|" + Shown("D3"), $"two numbers in two cells; errors {host.UnexpectedErrors}, {Shell.Toast}, editor [{(View.Grid.Editor.Session is null ? "-" : View.Grid.Editor.Text)}]");
    }

    /// <summary>7: in the form Tab leads from field to field.</summary>
    private async Task R8TabInForm()
    {
        await MakePeople();
        Book.FormCommand.Execute(null);
        await Until(() => Shell.Page is Matrix.Shell.Forms.RecordPage, "the form is open");
        await Settle(200);
        Note("      fields: " + string.Join(", ", Form.Views.Select(v => v.Entry.Field.Label + "=" + v.Box.Text)));
        var fields = Form.Views.Where(v => v.Box.IsVisible && !v.Box.IsReadOnly).Take(3).ToList();
        fields[0].Box.Focus();
        fields[0].Box.SelectAll();
        await Settle();
        await R8Busy(Key.A, Key.Tab, Key.B, Key.Tab, Key.C);
        Check(fields[0].Box.Text != "abc" && !fields[0].Box.Text.EndsWith("abc", StringComparison.Ordinal), "each letter in a field of its own: " + string.Join(" | ", fields.Select(f => f.Box.Text)) + "; " + Shell.Toast);
    }

    /// <summary>8: the space bar on a button.</summary>
    private async Task R8SpaceOnButton()
    {
        await NewBook();
        Book.FindCommand.Execute(null);
        await Settle(200);
        var button = All<Button>(View.PanelHost).First(b => b is { IsVisible: true, IsEnabled: true, Focusable: true });
        button.Focus();
        await Settle();
        await R8Busy(Key.Space);
        Note($"      {button.Name} {button.Content}: pressed {button.IsPressed}, mouse held by {Mouse.Captured}");
        Check(!button.IsPressed && Mouse.Captured is null, "the button is not held down for ever");
        Mouse.Capture(null);
    }

    /// <summary>9: something that cannot be kept comes first, and what follows it is lost.</summary>
    private async Task R8Paste()
    {
        await NewBook();
        Go("A1");
        View.FocusSheet();
        Shell.ShowToast("");
        await R8Busy(Key.F9, Key.D5, Key.Enter);
        Check(Shown("A1") == "5" || Shell.Toast == Loc.Get("Keys_Lost"), $"5 has got in, or it is said that it has not: [{Shown("A1")}], {Shell.Toast}");
    }

    // ---- Pages at the end that are left out ----

    /// <summary>The pages of the sheet that are not printed though something can be seen on them.</summary>
    private string R8LeftOut()
    {
        var page = PageSettings.Of(Sheet) with { Header = "", Footer = "" };
        var printed = new SheetPages(Sheet, page, Book.PicturesOf(Sheet), "", DateTime.Now);
        // The same rectangle as an area of its own: nothing is left out of that.
        var all = new SheetPages(Sheet, page, Book.PicturesOf(Sheet), "", DateTime.Now, [printed.Extent.Area!.Value]);
        var lost = new List<string>();
        for (var i = 0; i < all.Pages.Count; i++)
        {
            if (printed.Pages.Contains(all.Pages[i]))
            {
                continue;
            }
            var bitmap = new RenderTargetBitmap((int)all.PageSize.Width, (int)all.PageSize.Height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(all.GetPage(i).Visual);
            var dots = new int[bitmap.PixelWidth * bitmap.PixelHeight];
            bitmap.CopyPixels(dots, bitmap.PixelWidth * 4, 0);
            var ink = dots.Count(d => d != -1 && d != 0);
            Note($"      left out: page {i + 1} of {all.Pages.Count}, {all.Pages[i]}, dots with a colour: {ink}");
            if (ink > 20)
            {
                SavePng(bitmap, Path.Combine(OutDir, $"left-out-{++_shot:D2}.png"));
                lost.Add($"{A1.Range(new Area(all.Pages[i].Row1, all.Pages[i].Col1, all.Pages[i].Row2, all.Pages[i].Col2))} ({ink})");
            }
        }
        Note($"      printed: {printed.Pages.Count} of {all.Pages.Count}");
        return string.Join(", ", lost);
    }

    /// <summary>10: a merged cell over several pages: its words stand at its lower end.</summary>
    private async Task R8BlankMerge()
    {
        await NewBook();
        Go("A1");
        Type("Ez az aláírás helye");
        Go("A1:C120");
        Book.MergeCommand.Execute(null);
        await Settle(200);
        Same("", R8LeftOut(), "no page with something on it is left out (words in a merged cell)");
        Go("A1:C120");
        Book.FillColorCommand.Execute(0xFFFF00);
        Same("", R8LeftOut(), "nor one with its colour");
    }

    /// <summary>11: whole columns, and whole rows, with a colour.</summary>
    private async Task R8BlankColumn()
    {
        await NewBook();
        Fill("A1", ["a"]);
        Fill("A120", ["z"]);
        Fill("L1", ["összeg"]);
        Go("L:L");
        Book.FillColorCommand.Execute(0xFFFF00);
        await Settle(200);
        // As in Excel, by the author's own measurements (c-col-fill, c-row-fill, c-cf): only told here.
        Note("      a coloured column: " + R8LeftOut());
        await NewBook();
        Fill("A1", ["a"]);
        Fill("A120", ["z"]);
        Fill("L1", ["összeg"]);
        Go("110:115");
        Book.FillColorCommand.Execute(0xFFFF00);
        await Settle(200);
        Note("      coloured rows: " + R8LeftOut());
    }

    /// <summary>12: a colouring rule for empty cells.</summary>
    private async Task R8BlankRule()
    {
        await NewBook();
        Fill("A1", ["a"]);
        Fill("A120", ["z"]);
        Fill("L1", ["kitöltve"]);
        R8Rule("A1:L120");
        await Settle(200);
        Note("      every second row has a colour by a rule: " + R8LeftOut());
    }

    private void R8Rule(string where)
    {
        A1.TryRange(where, out var a);
        Book.Editor.AddRule(Sheet, [a], new Matrix.Sheets.Editing.RuleDraft(RuleKind.Formula) { First = "=MARADÉK(SOR();2)=0", Look = new StyleChange { Fill = 0xFFC7CE } });
    }

    /// <summary>13: a note that is shown on the sheet, printed as it is shown.</summary>
    private async Task R8BlankNote()
    {
        await NewBook();
        Fill("A1", ["a"]);
        Fill("A120", ["z"]);
        Fill("L1", ["x"]);
        Book.Editor.SetNote(Sheet, new CellPos(109, 9), "Ezt is ki kell nyomtatni.");
        var package = Book.Book.Package!;
        var part = package.Rel(Sheet.Part!, (string)Sheet.Element("legacyDrawing")!.Attribute(Sheet.RelNs + "id")!)!.Target;
        var vml = System.Text.Encoding.UTF8.GetString(package.Bytes(part)!);
        package.Set(part, System.Text.Encoding.UTF8.GetBytes(vml.Replace("<x:Row>", "<x:Visible/><x:Row>", StringComparison.Ordinal)));
        Same(1, PaperParts.NotesOf(Sheet).Count, "a note that is always shown, as Excel can make them");
        Book.Editor.SetPage(Sheet, PageSettings.Of(Sheet) with { Notes = NotesOnPaper.AsShown });
        await Settle();
        Same("", R8LeftOut(), "no page with something on it is left out (a note printed as it is shown)");
    }

    /// <summary>14: a long text in the middle of its cell runs over to the next page.</summary>
    private async Task R8BlankCentred()
    {
        await NewBook();
        Fill("A1", ["a"]);
        Fill("A120", ["z"]);
        Fill("L1", ["x"]);
        Go("I118");
        Type(string.Concat(Enumerable.Repeat("Középre igazított hosszú szöveg. ", 6)));
        Go("I118");
        Book.AlignCommand.Execute(HAlign.Center);
        await Settle(200);
        Same("", R8LeftOut(), "no page with something on it is left out (a text in the middle that runs over)");
    }

    /// <summary>15: the lines of the sheet are printed.</summary>
    private async Task R8BlankLines()
    {
        await NewBook();
        Fill("A1", ["a"]);
        Fill("A120", ["z"]);
        Fill("L1", ["x"]);
        await Settle(200);
        Same("", R8LeftOut(), "nothing there");
    }

    private sealed class R8Broken : FrameworkElement
    {
        public bool Throws { get; set; }

        protected override void OnRender(DrawingContext dc)
        {
            if (Throws)
            {
                throw new InvalidOperationException("an ordinary mistake in drawing something");
            }
        }
    }

    /// <summary>16: something goes wrong while one thing is drawn: that is told, and no reason to start the program anew.</summary>
    private async Task R8DrawingBug()
    {
        await NewBook();
        var broken = new R8Broken { Width = 20, Height = 20 };
        var panel = All<Panel>((DependencyObject)_window.Content).First(x => x is Grid);
        panel.Children.Add(broken);
        await Settle();
        var asks = typeof(ShellViewModel).Assembly.GetType("Matrix.Shell.LostPicture")!.GetMethod("IsDrawn")!;
        var means = typeof(ShellViewModel).Assembly.GetType("Matrix.Shell.LostPicture")!.GetMethod("IsMeantBy")!;
        Note($"      as usual: {asks.Invoke(null, null)}");
        broken.Throws = true;
        broken.InvalidateVisual();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var now = asks.Invoke(null, null);
        Same(true, now, $"the drawing thread is well, {clock.ElapsedMilliseconds} ms");
        broken.InvalidateVisual();
        try
        {
            _window.UpdateLayout();
        }
        catch (InvalidOperationException e)
        {
            Same(false, means.Invoke(null, [e]), "nor does the error say so");
        }
        broken.Throws = false;
        panel.Children.Remove(broken);
        await Settle();
    }

    /// <summary>17: rows are hidden, and shown again at once.</summary>
    private async Task R8HideShow()
    {
        await NewBook();
        Fill("A1", ["1"], ["2"], ["3"], ["4"], ["5"], ["6"], ["7"], ["8"]);
        foreach (var (hide, what) in new[] { ("3:5", "Rows"), ("1:2", "Rows"), ("B:D", "Cols"), ("A:B", "Cols") })
        {
            Go(hide);
            Book.HideCommand.Execute("hide" + what);
            await Settle(60);
            var at = Book.PlaceName;
            Book.HideCommand.Execute("show" + what);
            await Settle(60);
            A1.TryRange(hide, out var a);
            var left = what == "Rows" ? Enumerable.Range(a.Row1, a.Rows).Count(r => Sheet.Cells.Props(r).Hidden) : Enumerable.Range(a.Col1, a.Cols).Count(c => Sheet.ColumnAt(c)?.Hidden == true);
            Same(0, left, $"{hide} hidden (then at {at}) and shown again");
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetKeyboardState(byte[] state);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetKeyboardState([System.Runtime.InteropServices.Out] byte[] state);

    /// <summary>For this thread alone: nobody else notices.</summary>
    private static void R8Hold(byte key, bool down)
    {
        var state = new byte[256];
        GetKeyboardState(state);
        state[key] = state[0xA2] = (byte)(down ? 0x80 : 0);
        SetKeyboardState(state);
    }

    /// <summary>18: Ctrl is held down already (for Ctrl+S) when the notice goes away.</summary>
    private async Task R8Held()
    {
        await NewBook();
        Go("A1");
        Type("fontos");
        await Settle();
        Go("A1");
        View.FocusSheet();
        await Settle();
        var number = Book.Book.History.LastNumber;
        var all = Shell.WhileBusyAsync("próba", () =>
        {
            Thread.Sleep(300);
            return true;
        });
        // "Down, z" was typed before the notice.
        R8Pressed(Key.Down, Key.Z);
        R8Hold(0x11, true);
        try
        {
            await all;
            await Dispatcher.Yield(DispatcherPriority.ContextIdle);
            Note($"      held: {Keyboard.Modifiers}");
        }
        finally
        {
            R8Hold(0x11, false);
        }
        await Settle(200);
        Check(Shown("A1") == "fontos" && Book.Book.History.LastNumber == number, $"“↓z” is no Ctrl+Z: A1 [{Shown("A1")}], at {Book.Place.Active}, can be redone: {Book.Book.History.CanRedo}, editor [{(View.Grid.Editor.Session is null ? "-" : View.Grid.Editor.Text)}]");
        View.Grid.Editor.Cancel();
    }

    /// <summary>19: every entry takes long, and somebody goes on typing while those before are still being entered.</summary>
    private async Task R8InTurn()
    {
        await ALongList();
        Go("B2");
        View.FocusSheet();
        var (always, typing) = (WorkbookViewModel.AlwaysAside, ShellViewModel.TypingPatience);
        (WorkbookViewModel.AlwaysAside, ShellViewModel.TypingPatience) = (true, 0);
        var times = 0;
        void Heard(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(ShellViewModel.IsBusy) && Shell.IsBusy)
            {
                times++;
                if (times == 1)
                {
                    R8Pressed(Key.D5, Key.Enter, Key.D6, Key.Enter, Key.D7, Key.Enter);
                }
                else if (times == 2)
                {
                    R8Pressed(Key.D8, Key.D9, Key.Enter);
                }
            }
        }
        Shell.PropertyChanged += Heard;
        try
        {
            View.Grid.Editor.Begin("11", enterMode: true);
            View.Grid.Editor.OnKey(Key.Enter, ModifierKeys.None);
            await Settle(800);
            await Until(() => IsFree, "over");
        }
        finally
        {
            Shell.PropertyChanged -= Heard;
            (WorkbookViewModel.AlwaysAside, ShellViewModel.TypingPatience) = (always, typing);
        }
        // On a busy computer the window may have waited only once: then nobody has typed the rest.
        var typed = times > 1 ? 5 : times > 0 ? 4 : 1;
        Same(string.Join("|", new[] { "11", "5", "6", "7", "89" }.Take(typed)), string.Join("|", Enumerable.Range(2, typed).Select(r => Shown("B" + r))), $"one after the other; {times} times busy; {Shell.Toast}, editor [{(View.Grid.Editor.Session is null ? "-" : View.Grid.Editor.Text)}]");
        View.Grid.Editor.Cancel();
    }

    /// <summary>20: a word typed into the field for searching, in a long list.</summary>
    private async Task R8Finding()
    {
        await ALongList();
        Book.FindCommand.Execute(null);
        await Settle(300);
        var (always, typing) = (WorkbookViewModel.AlwaysAside, ShellViewModel.TypingPatience);
        (WorkbookViewModel.AlwaysAside, ShellViewModel.TypingPatience) = (true, 0);
        var times = 0;
        void Heard(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(ShellViewModel.IsBusy) && Shell.IsBusy && ++times == 1)
            {
                R8Pressed(Key.E, Key.V, Key.Space, Key.D2);
            }
        }
        Shell.PropertyChanged += Heard;
        try
        {
            var box = (Keyboard.FocusedElement ?? FocusManager.GetFocusedElement(_window)) as TextBox ?? All<TextBox>(View.SidePanel).First();
            FocusManager.SetFocusedElement(_window, box);
            box.Text = "n";
            box.CaretIndex = 1;
            await Settle(1500);
        }
        finally
        {
            Shell.PropertyChanged -= Heard;
            (WorkbookViewModel.AlwaysAside, ShellViewModel.TypingPatience) = (always, typing);
        }
        Same("nev 2", ((FindPanel)Book.Panel!).Text, $"the word is whole; {times} times busy; {Shell.Toast}");
    }

    /// <summary>21: whatever stands in any list of any page can be chosen.</summary>
    private async Task R8EveryPage()
    {
        await MakePeople();
        Fill("A200", ["vége"]);
        var pages = new List<(string Name, Action Open)>
        {
            ("print", () => Shell.PrintCommand.Execute(null)), ("pdf", () => Shell.PrintCommand.Execute("pdf")), ("settings", () => Shell.SettingsCommand.Execute(null)), ("menu", () => Shell.MenuCommand.Execute(null)),
            ("form", () => Book.FormCommand.Execute(null)), ("help", () => Shell.HelpCommand.Execute(null)), ("password", () => Shell.PasswordCommand.Execute(null)), ("about", () => Shell.AboutCommand.Execute(null)),
        };
        foreach (var (name, open) in pages)
        {
            Go("A2");
            open();
            await Settle(300);
            if (Shell.IsDocumentShown)
            {
                Note("      no page: " + name);
                continue;
            }
            var tried = 0;
            for (var i = 0; i < All<Selector>(Root()).Count(x => x.IsVisible && x.IsEnabled); i++)
            {
                for (var k = 0; k < 12; k++)
                {
                    var lists = All<Selector>(Root()).Where(x => x.IsVisible && x.IsEnabled).ToList();
                    if (i >= lists.Count || k >= lists[i].Items.Count)
                    {
                        break;
                    }
                    var errors = host.UnexpectedErrors;
                    var what = $"{name}, {System.Windows.Automation.AutomationProperties.GetName(lists[i])}, {k} of {lists[i].Items.Count}";
                    File.WriteAllText(Path.Combine(OutDir, "now.txt"), what);
                    lists[i].SelectedIndex = k;
                    await Settle(20);
                    tried++;
                    if (host.UnexpectedErrors != errors)
                    {
                        Check(false, what + ": " + LastError());
                    }
                }
            }
            for (var i = 0; i < All<ToggleButton>(Root()).Count(x => x is { IsVisible: true, IsEnabled: true }); i++)
            {
                var b = All<ToggleButton>(Root()).Where(x => x is { IsVisible: true, IsEnabled: true }).ElementAtOrDefault(i);
                if (b is null)
                {
                    break;
                }
                var errors = host.UnexpectedErrors;
                var what = $"{name}, {b.GetType().Name} {b.Name} {System.Windows.Automation.AutomationProperties.GetName(b)} {(b.Content as TextBlock)?.Text ?? b.Content}";
                File.WriteAllText(Path.Combine(OutDir, "now.txt"), what);
                b.IsChecked = b.IsChecked != true;
                await Settle(20);
                tried++;
                if (host.UnexpectedErrors != errors)
                {
                    Check(false, what + ": " + LastError());
                }
                if (Shell.HasDialog)
                {
                    Shell.Dialog!.CloseCommand.Execute(null);
                    await Settle(20);
                }
            }
            Note($"      {name}: {tried} choices");
            host.Settings.Update(s => (s.Language, s.TextScale) = ("hu", 1));
            Loc.Instance.SetLanguage("hu");
            Shell.Home();
            await Settle(100);
        }
        DependencyObject Root() => (DependencyObject)_window.Content;
    }

    /// <summary>The copies of unsaved work as a program that has ended would have left them.</summary>
    private void R8Orphans(int process)
    {
        foreach (var f in Directory.GetFiles(host.Paths.RecoveryDir, "*.json"))
        {
            var text = File.ReadAllText(f);
            File.WriteAllText(f, System.Text.RegularExpressions.Regex.Replace(text, "\"Process\":\\d+", $"\"Process\":{process}"));
        }
    }

    private async Task R8Started(string[] files, int process, Func<Task> answers)
    {
        const System.Reflection.BindingFlags Any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        typeof(ShellHost).GetField("_after", Any)!.SetValue(host, process);
        typeof(ShellHost).GetField("<Arguments>k__BackingField", Any)!.SetValue(host, files);
        var all = host.GoOnAsync();
        await answers();
        await Settle(300);
        Note("      windows: " + string.Join(" | ", host.Windows.Select(w => $"{w.ViewModel.WindowTitle} [{w.ViewModel.Dialog?.Title}] protected {w.ViewModel.IsProtected}")));
        foreach (var w in host.Windows.Where(w => w.ViewModel.Dialog?.Title == Loc.Get("Restart_Title")).ToList())
        {
            Note("      it says: " + w.ViewModel.Dialog!.Text);
            w.ViewModel.Dialog.CloseCommand.Execute(null);
        }
        await all;
    }

    private async Task<string[]> R8Three()
    {
        // One saved with a password, one with a password and unsaved work, one never saved.
        await NewBook();
        Type("mentett");
        await SaveTo("jelszavas.xlsx");
        await Shell.SetPasswordAsync("titok");
        await Until(() => IsFree && !Shell.IsDirty, "saved with a password");
        var first = _window;
        _window = host.NewWindow();
        await NewBook();
        Type("régi");
        await SaveTo("jelszavas2.xlsx");
        await Shell.SetPasswordAsync("titok");
        await Until(() => IsFree && !Shell.IsDirty, "saved with a password");
        Go("A2");
        Type("új");
        Shell.KeepForRecovery(force: true);
        var second = _window;
        _window = host.NewWindow();
        await NewBook();
        Type("sosem mentett");
        Shell.KeepForRecovery(force: true);
        string[] files = [first.ViewModel.FilePath!, second.ViewModel.FilePath!];
        var kept = Path.Combine(host.Paths.DataDir, "kept");
        Directory.CreateDirectory(kept);
        foreach (var f in Directory.GetFiles(host.Paths.RecoveryDir))
        {
            File.Copy(f, Path.Combine(kept, Path.GetFileName(f)), true);
        }
        var spare = host.NewWindow();
        foreach (var w in new[] { first, second, _window })
        {
            w.Close();
            await Settle(60);
            w.ViewModel.Dialog?.Choices[1].Command.Execute(null);
            await Settle(60);
        }
        _window = spare;
        foreach (var f in Directory.GetFiles(kept))
        {
            File.Copy(f, Path.Combine(host.Paths.RecoveryDir, Path.GetFileName(f)), true);
        }
        R8Orphans(999_999);
        Note($"      kept: {Directory.GetFiles(kept).Length} files, windows {host.Windows.Count}");
        return files;
    }

    private async Task R8Password(string? password)
    {
        for (var i = 0; i < 200 && !host.Windows.Any(w => w.ViewModel.Dialog is { HasSecret: true }); i++)
        {
            await Task.Delay(30);
        }
        if (host.Windows.FirstOrDefault(w => w.ViewModel.Dialog is { HasSecret: true }) is not { } asked)
        {
            Check(false, "a password is asked for");
            return;
        }
        var d = asked.ViewModel.Dialog!;
        Note($"      asked: {d.Text}");
        d.Field = password ?? "";
        (password is null ? d.CloseCommand : d.Choices[0].Command).Execute(null);
        await Task.Delay(300);
    }

    /// <summary>22: the program goes on after it has started itself anew: files with a password, and something never saved.</summary>
    private async Task R8GoesOn()
    {
        var files = await R8Three();
        await R8Started([files[0]], 999_999, async () =>
        {
            await R8Password("titok");
            await R8Password("titok");
            await Until(() => host.Windows.Any(w => w.ViewModel.Dialog?.Title == Loc.Get("Restart_Title")), "it says why");
        });
        Same("jelszavas.xlsx – Mátrix False True|jelszavas2.xlsx • – Mátrix True True|Új táblázat • – Mátrix True False", string.Join("|", host.Windows.Where(w => w.ViewModel.Document is not null).Select(w => $"{w.ViewModel.WindowTitle} {w.ViewModel.IsDirty} {w.ViewModel.IsProtected}").Order(StringComparer.Ordinal)), "all three are there, once each");
        Same(2, Directory.GetFiles(host.Paths.RecoveryDir, "*.json").Length, "and there are still two copies");
    }

    /// <summary>23: the user cannot give the password just now.</summary>
    private async Task R8GoesOnRefused()
    {
        var files = await R8Three();
        var text = "";
        await R8Started([files[0]], 999_999, async () =>
        {
            await R8Password(null);
            await R8Password(null);
            await Until(() => host.Windows.Any(w => w.ViewModel.Dialog?.Title == Loc.Get("Restart_Title")), "it says why");
            text = host.Windows.Select(w => w.ViewModel.Dialog).First(d => d?.Title == Loc.Get("Restart_Title"))!.Text;
        });
        Same(2, Directory.GetFiles(host.Paths.RecoveryDir, "*.json").Length, "the copy that was not opened stays, to be offered again");
        Check(!text.Contains("Minden itt van", StringComparison.Ordinal), "it does not say that everything is here when a copy was not opened: " + text);
    }

    /// <summary>24: it is lost once more before everything was back (the first copy still asked for a password): what the very first one has kept is there, but belongs to neither of the two.</summary>
    private async Task R8LostTwice()
    {
        await R8Three();
        var text = "";
        await R8Started([], 888_888, async () =>
        {
            for (var i = 0; i < 100 && !host.Windows.Any(w => w.ViewModel.Dialog is not null); i++)
            {
                await Task.Delay(30);
            }
            for (var i = 0; i < 2 && host.Windows.Any(w => w.ViewModel.Dialog is { HasSecret: true }); i++)
            {
                await R8Password("titok");
            }
            await Until(() => host.Windows.Any(w => w.ViewModel.Dialog?.Title == Loc.Get("Restart_Title")), "it says why");
            text = host.Windows.Select(w => w.ViewModel.Dialog).First(d => d?.Title == Loc.Get("Restart_Title"))!.Text;
        });
        var waiting = host.Recovery.Find();
        Check(waiting.Count == 0 || text != Loc.Get("Restart_Nothing"), $"{waiting.Count} copies wait to be opened, so it must not say that everything had been saved: {text}");
    }

    /// <summary>25: the active cell is on no page of the paper view: which commands change what nobody sees?</summary>
    private async Task R8Unseen()
    {
        await NewBook();
        Fill("A1", ["a", "b"], ["1", "2"], ["3", "4"]);
        Fill("Z98", ["10", "20", "30"], ["fontos", "20", "30"], ["11", "21", "31"]);
        Book.Editor.SetPage(Sheet, PageSettings.Of(Sheet).Print([new Area(0, 0, 9, 2)]));
        Book.LookAtCommand.Execute(ViewKind.Pages);
        await Settle(300);
        A1.TryRange("Z99", out var there);
        string Contents() => string.Join("|", from r in Enumerable.Range(94, 10) from c in Enumerable.Range(22, 8) select Book.Editor.EditText(Sheet, r, c));
        var before = Contents();
        // Tried with every command there is: these are left. (Sorting changes them as well, but says where; inserting moves them only.)
        var tries = new List<(string Name, Action Do)>
        {
            ("delete cells, the others up", () => Book.DeleteCellsCommand.Execute(true)), ("delete cells, the others to the left", () => Book.DeleteCellsCommand.Execute(false)), ("sum", () => Book.SumCommand.Execute("SUM")),
            ("clear all", () => Book.ClearAllCommand.Execute(null)), ("delete rows", () => Book.DeleteRowsCommand.Execute(null)), ("paste", () => Book.PasteCommand.Execute(null)), ("go on", () => Book.GoOnCommand.Execute("down")),
        };
        foreach (var (key, mods) in new[] { (Key.Delete, ModifierKeys.None), (Key.V, ModifierKeys.Control), (Key.X, ModifierKeys.Control), (Key.E, ModifierKeys.Control), (Key.D, ModifierKeys.Control), (Key.R, ModifierKeys.Control), (Key.Subtract, ModifierKeys.Control), (Key.Back, ModifierKeys.None), (Key.OemComma, ModifierKeys.Control), (Key.OemPlus, ModifierKeys.Alt) })
        {
            tries.Add(($"{mods}+{key}", () => View.Grid.Press(key, mods)));
        }
        var changed = new List<string>();
        foreach (var (name, act) in tries)
        {
            foreach (var where in new[] { "Z99", "Z98:AB100" })
            {
                View.Grid.Editor.Cancel();
                host.Clipboard.Set("beillesztve");
                Book.ClosePanel();
                var position = Book.Book.History.Position;
                A1.TryRange(where, out var a);
                Book.Place.Select(a);
                Shell.ShowToast("");
                try
                {
                    act();
                }
                catch (Exception e) when (e is NullReferenceException or InvalidCastException or ArgumentException or FormatException)
                {
                }
                await Settle(1);
                for (var k = 0; k < 4 && Shell.HasDialog; k++)
                {
                    Shell.Dialog!.CloseCommand.Execute(null);
                    await Settle(1);
                }
                if (View.Grid.Editor.Session is { } s)
                {
                    changed.Add($"{name} at {where}: the editor opens at {new CellPos(s.Row, s.Col)}");
                    View.Grid.Editor.Cancel();
                }
                if (Book.Sheet == Sheet && Contents() != before)
                {
                    changed.Add($"{name} at {where}: {Shell.Toast}");
                }
                if (!Shell.IsDocumentShown)
                {
                    Shell.Home();
                }
                for (var k = 0; k < 20 && Book.Book.History.Position != position && Shell.UndoCommand.CanExecute(null); k++)
                {
                    Shell.UndoCommand.Execute(null);
                }
                if (Book.ShownAs != ViewKind.Pages)
                {
                    Book.LookAtCommand.Execute(ViewKind.Pages);
                    await Settle(20);
                }
                if (Contents() != before)
                {
                    Note("      not as before after " + name);
                    before = Contents();
                }
            }
        }
        Note("      changed where nobody sees it:\n        " + string.Join("\n        ", changed));
        Check(changed.Count == 0, $"{changed.Count} commands change cells that nobody can see");
        _ = there;
    }

    /// <summary>26: how long it takes to divide a long list into pages (only told).</summary>
    private async Task R8PagesTime()
    {
        await NewBook();
        Book.Book.History.Run("undo.type", () =>
        {
            for (var r = 0; r < 60_000; r++)
            {
                Book.Editor.SetInput(Sheet, r, 0, $"Ez a {r}. sor szövege, amely átlóg a szomszéd cellák fölé, mert hosszú, de a másik oldalig nem ér el");
            }
            Book.Editor.SetInput(Sheet, 0, 40, "vége");
        });
        await Settle();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var printed = new SheetPages(Sheet, PageSettings.Of(Sheet), [], "", DateTime.Now);
        Note($"      {printed.Pages.Count} pages in {clock.ElapsedMilliseconds} ms");
        clock.Restart();
        var all = new SheetPages(Sheet, PageSettings.Of(Sheet), [], "", DateTime.Now, [printed.Extent.Area!.Value]);
        Note($"      {all.Pages.Count} without leaving out, in {clock.ElapsedMilliseconds} ms (without looking for the end)");
        clock.Restart();
        var again = new SheetPages(Sheet, PageSettings.Of(Sheet), [], "", DateTime.Now, null, printed.Extent);
        var took = clock.ElapsedMilliseconds;
        Check(took < 3000, $"once it is known where the sheet ends, dividing it again is quick: {again.Pages.Count} pages in {took} ms");
    }

    /// <summary>
    /// 27: a pivot table cannot be arranged as it was chosen in the list, because something stands in its way: it is said once, and the list shows what holds. (The list was filled anew after that, told its choice once
    /// more, was refused again, and so on until the stack had run over and the program was gone.)
    /// </summary>
    private async Task R8RefusedChoice()
    {
        await NewBook();
        Fill("A1", [["Fajta", "Bolt", "Ft"], .. Enumerable.Range(1, 14).Select(i => new object[] { i % 2 == 0 ? "a" : "b", "bolt " + i, i.ToString(CultureInfo.InvariantCulture) })]);
        var place = new ListPlace(Sheet, new Area(0, 0, 14, 2), true);
        Go("B3");
        Book.Editor.AddPivot(Book.Editor.PivotSourceOf(place), new PivotPlan { Rows = [new PivotBy(0)], Values = [new PivotAsk(2)] }, "K", (Sheet, new CellPos(0, 4)));
        Book.Editor.SetInput(Sheet, 8, 4, "fontos");
        Go("E2");
        Book.PivotCommand.Execute(null);
        await Settle(200);
        var list = All<ComboBox>(View.SidePanel).First(b => b.IsVisible && b.Items.Count == 3 && b.SelectedItem is Option<PivotPick> { Text: "Fajta" });
        Shell.ShowToast("");
        list.SelectedIndex = 1;
        await Settle(300);
        Note($"      said: {Shell.Toast} / {Shell.Dialog?.Title}");
        Check(Shell.Toast is { Length: > 0 } || Shell.HasDialog, "it is said why it cannot be done");
        for (var i = 0; i < 3 && Shell.HasDialog; i++)
        {
            Shell.Dialog!.CloseCommand.Execute(null);
            await Settle(100);
        }
        list = All<ComboBox>(View.SidePanel).First(b => b.IsVisible && b.Items.Count == 3);
        Same("Fajta|fontos", (list.SelectedItem as Option<PivotPick>)?.Text + "|" + Shown("E9"), "the list shows what holds, and what stood there stands there");
    }

    private sealed class Circle : ObservableObject
    {
        public int Told { get; private set; }

        public int Value
        {
            get;
            set
            {
                field = value;
                Told++;
                RaiseAll();
            }
        }
    }

    /// <summary>28: should such a circle ever come again, it is cut, and afterwards everything goes on as usual.</summary>
    private async Task R8Circle()
    {
        await NewBook();
        var before = _circles.Count;
        _makesCircles = true;
        var c = new Circle();
        c.PropertyChanged += (_, _) => c.Value++;
        c.Value = 1;
        var first = c.Told;
        c.Value = 1;
        _makesCircles = false;
        Check(first is > 2 and < 100 && c.Told - first is > 2 and < 100 && _circles.Count == before + 2, $"cut after {first} and {c.Told - first} rounds");
        Go("A1");
        Type("5");
        Same("5", Shown("A1"), "and the window goes on");
    }
}
