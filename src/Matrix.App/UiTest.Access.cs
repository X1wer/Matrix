// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI;
using Matrix.Sheets.UI.Panels;
using Matrix.Shell.Help;

namespace Matrix.App;

/// <summary>For those who use no mouse, and for those who hear what is on the screen: every part can be reached with the keys and says what it is.</summary>
internal sealed partial class UiTest
{
    /// <summary>A name that is really the name of a class: what WPF says of a thing nobody has given a name to.</summary>
    [GeneratedRegex(@"^(?:System|Matrix)\.[\w.+`]+|\{ .* = .* \}$")]
    private static partial Regex ClassName();

    // ---- Every tab, panel and page ----

    /// <summary>What a screen reader finds in a part of the window: everything that can be used has a name that says something.</summary>
    private void Speaks(FrameworkElement part, string what)
    {
        var bad = new List<string>();
        var all = 0;
        void Look(AutomationPeer p, int depth)
        {
            if (p.IsOffscreen() || depth > 60)
            {
                return;
            }
            var type = p.GetAutomationControlType();
            var usable = p.IsKeyboardFocusable() || p.GetPattern(PatternInterface.Invoke) is not null || p.GetPattern(PatternInterface.Toggle) is not null || p.GetPattern(PatternInterface.SelectionItem) is not null || p.GetPattern(PatternInterface.ExpandCollapse) is not null;
            var inner = type is AutomationControlType.ScrollBar or AutomationControlType.Thumb;
            if (usable && !inner && type is not (AutomationControlType.Pane or AutomationControlType.Window))
            {
                all++;
                var name = p.GetName();
                if (string.IsNullOrWhiteSpace(name) || ClassName().IsMatch(name) || name.All(c => c >= 0xE000 && c <= 0xF8FF))
                {
                    bad.Add($"{type} {p.GetClassName()} {p.GetAutomationId()} [{name}]");
                }
            }
            if (inner || p is UIElementAutomationPeer { Owner: Matrix.Sheets.UI.Grid.SheetGrid })
            {
                return;
            }
            foreach (var child in p.GetChildren() ?? [])
            {
                Look(child, depth + 1);
            }
        }
        foreach (var root in Roots(part))
        {
            Look(root, 0);
        }
        // Of a list that is closed only what would be said can be looked at.
        foreach (var list in All<ComboBox>(part).Where(b => b.IsVisible))
        {
            var said = list.Items.Cast<object?>().Take(60).Select(i => i is ContentControl c ? $"{AutomationProperties.GetName(c)}{c.Content}" : $"{i}").FirstOrDefault(t => string.IsNullOrWhiteSpace(t) || ClassName().IsMatch(t));
            if (said is not null)
            {
                bad.Add($"in the list {NameOf(list)}: [{said}]");
            }
        }
        Check(bad.Count == 0 && all > 0, $"a screen reader can name all {all} things of {what}: " + string.Join("; ", bad.Take(12)));
    }

    /// <summary>The question, the page or the panel in front, whichever there is. Afterwards the keyboard is where it was.</summary>
    private void Usable(string what)
    {
        var now = Focused as UIElement;
        var part = Shell.HasDialog ? (FrameworkElement)((ScrollViewer)_window.FindName("DialogScroll")).Content : Shell.IsCovered ? Stage : Shell.IsDocumentShown ? View.SidePanel : (FrameworkElement)_window.FindName("PageHost");
        Speaks(part, what);
        ByKeys(part, what);
        now?.Focus();
    }

    private static IEnumerable<AutomationPeer> Roots(DependencyObject at)
    {
        if (at is UIElement e && UIElementAutomationPeer.CreatePeerForElement(e) is { } peer)
        {
            return [peer];
        }
        return Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(at)).SelectMany(i => Roots(VisualTreeHelper.GetChild(at, i)));
    }

    /// <summary>With Tab (and the arrows inside lists) everything in a part of the window can be reached that the mouse can press.</summary>
    private void ByKeys(FrameworkElement part, string what)
    {
        bool Counts(Control c) => c is { IsVisible: true, IsEnabled: true } && c is ButtonBase and not RepeatButton or TextBox or ComboBox or ListBox or Slider
            && c.TemplatedParent is not (ComboBox or ScrollBar or Slider) && c is not GridViewColumnHeader;
        var wanted = All<Control>(part).Where(Counts).ToList();
        // What a list holds is reached with the arrows.
        wanted.RemoveAll(c => Above<ListBoxItem>(c) is not null);
        // On the window of a macro words are only something to press when there is a macro behind them, and F4 does what the arrow of a box does.
        wanted.RemoveAll(c => c is Matrix.Sheets.UI.Writing.FormWords { IsPressable: false } || NameOf(c) == Loc.Get("VbaForm_OpenList"));
        var start = wanted.FirstOrDefault(c => c.Focusable && c.IsTabStop);
        if (start is null)
        {
            Check(wanted.Count == 0, $"something in {what} can have the keyboard");
            return;
        }
        var been = new HashSet<object>();
        var now = (UIElement)start;
        now.Focus();
        for (var i = 0; i < (wanted.Count * 3) + 60; i++)
        {
            if (Focused is not UIElement at)
            {
                break;
            }
            been.Add(at);
            if (VisualTreeHelper.GetParent(at) is Panel { } group && KeyboardNavigation.GetTabNavigation(group) == KeyboardNavigationMode.Once)
            {
                // At once: when the keyboard has left the panel, it may show something else.
                Arrows([at]);
            }
            for (DependencyObject? up = at; up is not null; up = VisualTreeHelper.GetParent(up))
            {
                if (up is ListBox or ComboBox)
                {
                    been.Add(up);
                }
            }
            at.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
            if (ReferenceEquals(Focused, at))
            {
                break;
            }
            now = at;
        }
        Arrows(been.OfType<UIElement>());

        // Of buttons that exclude each other, or in a grid, the arrows lead to the others.
        void Arrows(IEnumerable<UIElement> begin)
        {
            var open = new Queue<UIElement>(begin);
            while (open.TryDequeue(out var from))
            {
                foreach (var direction in new[] { FocusNavigationDirection.Right, FocusNavigationDirection.Down })
                {
                    if (from.IsVisible && from.PredictFocus(direction) is Control to && wanted.Contains(to) && to.Focusable && been.Add(to))
                    {
                        open.Enqueue(to);
                    }
                }
            }
        }

        var missed = wanted.Where(c => !been.Contains(c)).Select(c => $"{c.GetType().Name} {c.Name} [{NameOf(c)}] focusable: {c.Focusable}, tab: {c.IsTabStop}").ToList();
        Check(missed.Count == 0, $"the keys lead to all {wanted.Count} things of {what}: " + string.Join("; ", missed.Take(12)));
    }

    private static T? Above<T>(DependencyObject at)
        where T : DependencyObject
    {
        for (var up = VisualTreeHelper.GetParent(at); up is not null; up = VisualTreeHelper.GetParent(up))
        {
            if (up is T found)
            {
                return found;
            }
        }
        return null;
    }

    // ---- The parts of the window ----

    private async Task Access()
    {
        await NewBook();
        await MakeEverything();
        await WithoutMouse();
        await HelpInside();
        await ScreenReader();
        await FirstSteps();
        await PagesOfTables();
    }

    private async Task WithoutMouse()
    {
        Go("B3");
        View.FocusSheet();
        await Settle();
        bool InSheet() => Focused is Matrix.Sheets.UI.Grid.SheetGrid;
        Press(View.Grid, Key.F6);
        Check(WorkbookView.HasKeyboard(View.Ribbon), "F6: to the buttons");
        Press((UIElement)Focused!, Key.F6);
        Check(Focused is TextBox { Name: "PlaceBox" }, $"then to the address of the cell: {Focused}");
        Press((UIElement)Focused!, Key.F6);
        Check(Focused is ToggleButton { DataContext: SheetTab { IsCurrent: true } }, $"then to the sheets: {Focused}");
        ByKeys((FrameworkElement)View.FindName("BottomRow"), "the bottom row");
        View.FocusSheet();
        View.NextPart(back: true);
        var header = _window.Header;
        Check(header.HasKeyboard, $"then to the bar at the top: {Focused}");
        ByKeys((FrameworkElement)_window.FindName("HeaderBar"), "the bar at the top");
        // On the way from there Tab has come by the content of the cell as well, where typing begins.
        Check(Book.FinishTyping(), "nothing has been typed on the way");
        View.FocusSheet();
        View.NextPart(back: true);
        Press((UIElement)Focused!, Key.F6);
        Check(InSheet(), $"and back to the sheet: {Focused}");
        View.NextPart(back: true);
        Check(header.HasKeyboard, "Shift+F6 goes the other way round");
        Press((UIElement)Focused!, Key.Escape);
        await Settle();
        Check(InSheet() && Shell.IsDocumentShown, $"Escape leads back from there: {Focused}");
        Check(!All<Button>((DependencyObject)_window.FindName("HeaderBar")).Single(b => b.Command == Shell.SaveCommand).Focusable, "and a click on a button there does not take the keyboard");

        Press(View.Grid, Key.F5);
        Check(Focused is TextBox { Name: "PlaceBox" } place, "F5 leads to where one can say where to go");
        ((TextBox)Focused!).Text = "D4";
        Press((UIElement)Focused!, Key.Enter);
        Check(InSheet() && Book.Place.Active.ToString() == "D4", $"and Enter goes there: {Book.Place.Active}");

        // A sheet is changed with the keys alone.
        var first = Sheet;
        AddSheet();
        View.FocusSheet();
        await Settle();
        View.NextPart(back: true);
        View.NextPart(back: true);
        var tab = KeyWalk.Below((DependencyObject)View.FindName("TabList")).First(b => b.DataContext is SheetTab t && t.Sheet == first);
        Check(tab.Focus() || ReferenceEquals(Focused, tab), $"the name of the other sheet can have the keyboard: {Focused}");
        ((System.Windows.Automation.Provider.IToggleProvider)UIElementAutomationPeer.CreatePeerForElement(tab).GetPattern(PatternInterface.Toggle)).Toggle();
        await Settle();
        Check(Sheet == first && InSheet(), $"and shows it: {Sheet.Name}, {Focused}");
        Shell.UndoCommand.Execute(null);

        // A colour out of a list that opens.
        Go("H12");
        Type("x");
        Go("H12");
        View.FocusSheet();
        Press(View.Grid, Key.F6);
        var fill = All<DropButton>(View.Ribbon).First(b => b.IsVisible && b.DropContent is not null);
        Check(fill.Focus() || ReferenceEquals(Focused, fill), "a button with a list has the keyboard");
        // A list that lies over the window closes when another program comes to the front; once that has happened here while many tests ran.
        var tries = 0;
        List<ButtonBase> inside = [];
        while (tries < 3 && !inside.Exists(b => b.IsVisible))
        {
            tries++;
            fill.IsChecked = false;
            fill.IsChecked = true;
            for (var i = 0; i < 20 && !inside.Exists(b => b.IsVisible); i++)
            {
                await Settle(60);
                inside = [.. KeyWalk.Below(fill.DropContent!)];
            }
        }
        Note($"      opened: {tries} time(s)");
        Check(inside.Count > 30 && inside.All(b => b.Focusable), $"its {inside.Count} colours can have it as well");
        ByKeysIn(fill.DropContent!, "a list of colours");
        ((System.Windows.Automation.Provider.IInvokeProvider)new ButtonAutomationPeer((Button)inside[5])).Invoke();
        await Settle();
        Check(!fill.IsChecked!.Value && InSheet() && Shell.UndoCommand.CanExecute(null), $"one is chosen, and one goes on in the sheet: {Focused}");
        Shell.UndoCommand.Execute(null);
        Shell.UndoCommand.Execute(null);

        // The numbers go on as with the handle at the corner.
        Go("P1");
        Fill("P1", ["2"], ["4"]);
        Go("P1:P6");
        Book.GoOnCommand.Execute("down");
        Same("12", Shown("P6"), "2, 4 goes on to 12");
        Shell.UndoCommand.Execute(null);
        Same("", Shown("P6"), "and comes back as one step");
        // After cutting, with a panel open, and for a whole column (which goes no further than the sheet is used).
        Go("P1:P2");
        Book.CutCommand.Execute(null);
        Book.FindCommand.Execute(null);
        Go("P1:P4");
        Book.GoOnCommand.Execute("down");
        Same("2 4 6 8", string.Join(" ", new[] { "P1", "P2", "P3", "P4" }.Select(Shown)), "with a panel open and something cut");
        Go("P8");
        Book.PasteCommand.Execute(null);
        Same("6 8", $"{Shown("P3")} {Shown("P4")}", "and pasting afterwards spoils nothing of it");
        while (Shown("P3").Length > 0)
        {
            Shell.UndoCommand.Execute(null);
        }
        Same("2 4 ", $"{Shown("P1")} {Shown("P2")} {Shown("P8")}", "all of it taken back");
        Book.ClosePanel();
        Go("P1");
        View.Grid.Press(Key.Space, ModifierKeys.Control);
        Book.GoOnCommand.Execute("down");
        Check(Shown("P" + Sheet.UsedArea.Rows) == (2 * Sheet.UsedArea.Rows).ToString(System.Globalization.CultureInfo.InvariantCulture) && Sheet.UsedArea.Rows < 100, $"a whole column: {Sheet.UsedArea}");
        Shell.UndoCommand.Execute(null);
        Go("P1:P2");
        var said = Shell.Toast;
        Book.GoOnCommand.Execute("down");
        Check(Shell.Toast is { Length: > 10 } hint && hint != said, "without empty cells it says what is needed");
        Go("P1:R2");
        Book.GoOnCommand.Execute("right");
        Same("2 2", $"{Shown("Q1")} {Shown("R1")}", "to the right a single number is repeated, as with the handle");
        Shell.UndoCommand.Execute(null);
        Shell.UndoCommand.Execute(null);
        Shell.UndoCommand.Execute(null);
        Go("B3");
    }

    private void ByKeysIn(FrameworkElement part, string what)
    {
        var all = KeyWalk.Below(part).Where(b => b.IsVisible && b.IsEnabled).ToList();
        var been = new HashSet<DependencyObject> { all[0] };
        for (var again = true; again;)
        {
            again = false;
            foreach (var from in been.Cast<UIElement>().ToList())
            {
                foreach (var d in new[] { FocusNavigationDirection.Right, FocusNavigationDirection.Down })
                {
                    if (from.PredictFocus(d) is ButtonBase b && been.Add(b))
                    {
                        again = true;
                    }
                }
            }
        }
        Same(all.Count, been.Count, "the arrows lead to everything in " + what);
    }

    // ---- The manual ----

    private async Task HelpInside()
    {
        Press(View.Grid, Key.F1);
        await Settle(200);
        if (!Shell.IsHelpShown)
        {
            // A key raised by hand does not reach the shortcuts of the window.
            Check(_window.InputBindings.OfType<KeyBinding>().Any(b => b.Key == Key.F1 && b.Command == Shell.HelpCommand), "F1 stands for the help");
            Shell.HelpCommand.Execute(null);
            await Settle(200);
        }
        Check(Shell.Page is HelpPage, "the help is shown");
        var page = (HelpPage)Shell.Page;
        var (box, list) = ((TextBox)page.FindName("Box"), (ListBox)page.FindName("List"));
        await Shot("help");
        Check(page.Offered.Count > 12, $"{page.Offered.Count} chapters");
        Check(page.Shown is { Title: "Első lépések" } start && start.Blocks.Count(b => b.Kind == Matrix.Common.Help.HelpKind.Numbered) == 10, $"it begins with the first steps, ten of them: {page.Shown?.Title}");
        Speaks(page, "the help");
        ByKeys(page, "the help");
        box.Text = "szuro";
        await Settle();
        Check(page.Offered.Count is > 0 and < 12 && All<TextBlock>(page).Any(t => t.IsVisible && t.Inlines.OfType<System.Windows.Documents.Run>().Any(r => r.TextDecorations.Count > 0)), $"what is searched is found without accents and stands out: {page.Offered.Count}");
        await Shot("help-search");
        box.Text = "qqqq";
        await Settle();
        Same(0, page.Offered.Count, "nothing is found where there is nothing");
        Check(((IPage)page).Escape() && box.Text.Length == 0, "Escape ends the search first");
        var hu = page.Offered.Count;
        var hungarian = string.Join("\n", page.Offered.SelectMany(c => c.Blocks).Select(b => b.Text));
        Loc.Instance.SetLanguage("en");
        await Settle();
        Same(hu, page.Offered.Count, "the English manual has as many chapters");
        Same("Contents", ((TextBlock)page.FindName("Said")).Text, "the caption of the list is in English as well");
        Check(page.Shown?.Title == "First steps", $"and stays where it was: {page.Shown?.Title}");
        await Shot("help-english");
        Loc.Instance.SetLanguage("hu");
        await Settle();
        foreach (var chapter in page.Offered)
        {
            list.SelectedItem = chapter;
            await Settle(10);
            Whole(page, $"chapter {chapter.Title}");
        }
        Shell.Back();
        Check(Shell.IsDocumentShown, "and back to the document");
        // In the middle of typing, with a panel open, and from a page on a page.
        Go("M20");
        Book.FindCommand.Execute(null);
        View.Grid.Editor.Begin("félig", enterMode: true);
        Shell.ShowToast("a message");
        Shell.HelpCommand.Execute(null);
        await Settle();
        Check(Shell.IsHelpShown && Shell.Toast is null, "the help can be asked for while typing, and no message lies over it");
        Shell.Back();
        await Settle();
        Check(Book.Panel is FindPanel && (View.Grid.Editor.Session is null ? Shown("M20") == "félig" : View.Grid.Editor.Text == "félig"), $"nothing that was typed is lost: {View.Grid.Editor.Session is null}, {Shown("M20")}");
        if (View.Grid.Editor.Session is not null)
        {
            View.Grid.Editor.Cancel();
        }
        else
        {
            Shell.UndoCommand.Execute(null);
        }
        Book.ClosePanel();
        Shell.AboutCommand.Execute(null);
        await Settle();
        await HelpInLargeLetters();
        Shell.Home();
        await ButtonsAreWhereTheManualSays(hungarian);
        Shell.AboutCommand.Execute(null);
        await Settle();
        Shell.HelpCommand.Execute(HelpPage.Privacy);
        await Settle();
        Same("Adatkezelési tájékoztató", ((HelpPage)Shell.Page).Shown?.Title, "a notice can be opened by itself");
        var notices = (ListBox)((HelpPage)Shell.Page).FindName("List");
        Check(notices.ItemContainerGenerator.ContainerFromItem(notices.SelectedItem) is ListBoxItem { IsVisible: true } chosen && Rect.Intersect(chosen.TransformToAncestor(notices).TransformBounds(new Rect(chosen.RenderSize)), new Rect(notices.RenderSize)).Height > 20, "and is seen chosen in the list");
        await Shot("help-privacy");
        Shell.Home();
        await Settle();
    }

    /// <summary>A button the manual sends one to is on the tab it says.</summary>
    private async Task ButtonsAreWhereTheManualSays(string manual)
    {
        string[] tabs = ["Alap", "Beszúrás", "Képletek", "Adatok", "Nézet", "Automatika"];
        var there = new List<HashSet<string>>();
        for (var i = 0; i < tabs.Length; i++)
        {
            View.Ribbon.Show(i, remember: false);
            await Settle(60);
            there.Add([.. All<ButtonBase>(View.Ribbon).Where(b => b.IsVisible).SelectMany(b => new[] { NameOf(b), string.Join(" ", All<TextBlock>(b).Select(t => t.Text)).Trim() })]);
        }
        View.Ribbon.Show(0, remember: false);
        // „Name” … on the X tab; the X tab's „Name”; Name (X tab).
        var said = Regex.Matches(manual, @"„([^”]+)”(?: \([^)]*\))? gomb\w* az? (\w+) fülön").Select(m => (m.Groups[1].Value, m.Groups[2].Value))
            .Concat(Regex.Matches(manual, @"az? (\w+) fül „([^”]+)”").Select(m => (m.Groups[2].Value, m.Groups[1].Value)))
            .Concat(Regex.Matches(manual, @"^([\w ]+?):? \((\w+) fül\)", RegexOptions.Multiline).Select(m => (m.Groups[1].Value, m.Groups[2].Value))).ToList();
        var wrong = said.Where(s => Array.IndexOf(tabs, s.Item2) is var i && (i < 0 || !there[i].Contains(s.Item1))).ToList();
        Check(said.Count >= 12 && wrong.Count == 0, $"{said.Count} buttons of the manual are on the tab it says: {string.Join("; ", wrong)}");
    }

    /// <summary>In little room the contents and the text take turns; in dark colours, too, both can be read.</summary>
    private async Task HelpInLargeLetters()
    {
        Shell.Home();
        (_window.Width, _window.Height) = (1366, 768);
        host.Settings.Update(s => (s.TextScale, s.Theme) = (2.5, Matrix.Common.Settings.ThemeChoice.Dark));
        Appearance.ApplyTheme(Matrix.Common.Settings.ThemeChoice.Dark);
        Shell.HelpCommand.Execute(null);
        await Settle(300);
        var page = (HelpPage)Shell.Page;
        var (list, text) = ((ListBox)page.FindName("List"), (ScrollViewer)page.FindName("Scroll"));
        Check(list.IsVisible && !text.IsVisible, "in little room only the contents are there at first");
        list.SelectedItem = page.Offered.First(c => c.Title == "Képletek");
        list.ScrollIntoView(list.SelectedItem);
        await Settle();
        Press((UIElement)list.ItemContainerGenerator.ContainerFromItem(list.SelectedItem), Key.Enter);
        await Settle();
        Check(!list.IsVisible && text.IsVisible && text.IsFocused, "Enter opens a chapter, and the keyboard is in its text");
        await Shot("help-250-dark");
        text.ScrollToVerticalOffset(700);
        await Settle();
        await Shot("help-250-dark-table");
        Usable("a chapter in large letters");
        Check(((IPage)page).Escape() && list.IsVisible, "Escape leads back to the contents");
        Shell.Home();
        host.Settings.Update(s => (s.TextScale, s.Theme) = (1, Matrix.Common.Settings.ThemeChoice.Light));
        Appearance.ApplyTheme(Matrix.Common.Settings.ThemeChoice.Light);
        (_window.Width, _window.Height) = (1380, 880);
        await Settle(200);
    }

    /// <summary>What the first chapter of the manual says is done word for word, and comes out as it says.</summary>
    private async Task FirstSteps()
    {
        await NewBook();
        Go("A1");
        Type("Mire", Key.Tab);
        Type("Mennyi");
        foreach (var (what, price) in new[] { ("Kenyér", "890"), ("Tej", "450"), ("Alma", "620") })
        {
            Type(what, Key.Tab);
            Type(price);
        }
        Same("A5", Book.Place.Active.ToString(), "Enter leads to the beginning of the next row");
        Go("B5");
        Book.SumCommand.Execute("SUM");
        await Settle();
        View.Grid.Editor.OnKey(Key.Enter, ModifierKeys.None);
        Same("1960", Shown("B5"), "the sum of the three");
        Go("A3");
        Book.TableCommand.Execute(null);
        await Settle();
        Check(Book.Panel is TablePanel, "with a panel beside it");
        Check(Book.Book.TableAt(Sheet, 2, 0) is { Area: { Row1: 0, Col2: 1 } }, $"the list is a table: {Book.Book.TableAt(Sheet, 2, 0)?.Area}");
        Book.ShowFilter(0, 1);
        await Settle();
        await Shot("first-steps");
        ((FilterPanel)Book.Panel!).SortDownCommand.Execute(null);
        await Settle();
        Same("Kenyér Alma Tej 1960", $"{Shown("A2")} {Shown("A3")} {Shown("A4")} {Shown("B5")}", "sorted from the largest, and the sum stays right");
    }

    private async Task PagesOfTables()
    {
        Go("A2");
        foreach (var (what, open) in new (string, Action)[] { ("links", () => Book.RelationsCommand.Execute(null)), ("the query", () => Book.QueryCommand.Execute(null)) })
        {
            open();
            await Settle();
            Usable("the panel of " + what);
            Book.ClosePanel();
        }
        Book.FormSearchCommand.Execute(null);
        await Until(() => !Shell.IsDocumentShown, "the search page is there");
        await Settle();
        Usable("the search page");
        Shell.Home();
        Book.FormCommand.Execute(null);
        await Until(() => !Shell.IsDocumentShown, "the form is there");
        await Settle();
        Usable("the form of the first list");
        var settings = All<ButtonBase>((FrameworkElement)_window.FindName("PageHost")).First(b => b.IsVisible && NameOf(b) == Loc.Get("Form_Fields"));
        ((System.Windows.Automation.Provider.IInvokeProvider)UIElementAutomationPeer.CreatePeerForElement(settings).GetPattern(PatternInterface.Invoke)).Invoke();
        await Settle();
        Usable("the settings of the form");
        Shell.Home();
        var asked = Shell.AskAsync("Kérdés", "Mi legyen?", ["Ez", "Az"]);
        await Settle();
        Check(Shell.HasDialog, "a question is asked");
        Usable("a question");
        Shell.Dialog!.Choices[0].Command.Execute(null);
        await asked;
    }

    // ---- As a screen reader sees it ----

    /// <summary>Asks through Windows, as a screen reader does: from another thread, about the window.</summary>
    private async Task ScreenReader()
    {
        Go("B3");
        View.Grid.BringIntoView(2, 1);
        View.FocusSheet();
        await Settle();
        var handle = new WindowInteropHelper(_window).Handle;
        var heard = new System.Collections.Concurrent.ConcurrentQueue<string>();
        AutomationElement? grid = null;
        void OnFocus(object s, AutomationFocusChangedEventArgs e)
        {
            try
            {
                if (s is AutomationElement at)
                {
                    heard.Enqueue(at.Current.Name);
                }
            }
            catch (ElementNotAvailableException)
            {
            }
        }
        await Task.Run(() =>
        {
            grid = AutomationElement.FromHandle(handle).FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.ClassNameProperty, "SheetGrid"));
            Automation.AddAutomationFocusChangedEventHandler(OnFocus);
        });
        if (grid is null)
        {
            Check(false, "Windows finds the table");
            return;
        }
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var seen = await Task.Run(() =>
        {
            var table = (GridPattern)grid.GetCurrentPattern(GridPattern.Pattern);
            var cell = table.GetItem(2, 1);
            var far = table.GetItem(5000, 30);
            var item = (TableItemPattern)cell.GetCurrentPattern(TableItemPattern.Pattern);
            var value = (ValuePattern)cell.GetCurrentPattern(ValuePattern.Pattern);
            var picked = ((SelectionPattern)grid.GetCurrentPattern(SelectionPattern.Pattern)).Current.GetSelection();
            var children = grid.FindAll(TreeScope.Children, System.Windows.Automation.Condition.TrueCondition);
            var picture = grid.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.ClassNameProperty, "SheetPicture"));
            var r = cell.Current.BoundingRectangle;
            var hit = AutomationElement.FromHandle(handle).FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "C4"));
            return new
            {
                Table = $"{grid.Current.Name}|{grid.Current.ControlType.ProgrammaticName}|{table.Current.RowCount}|{table.Current.ColumnCount}",
                Cell = $"{cell.Current.Name}|{cell.Current.ControlType.ProgrammaticName}|{cell.Current.LocalizedControlType}|{value.Current.Value}|{value.Current.IsReadOnly}|{cell.Current.AutomationId}|{cell.Current.HasKeyboardFocus}",
                Heads = string.Join("|", item.Current.GetColumnHeaderItems().Concat(item.Current.GetRowHeaderItems()).Select(h => h.Current.Name)),
                Place = $"{item.Current.Row}|{item.Current.Column}|{item.Current.RowSpan}",
                Far = $"{far.Current.Name}|{far.Current.IsOffscreen}",
                Picked = string.Join("|", picked.Select(p => p.Current.AutomationId)),
                Count = children.Count,
                Nameless = children.Cast<AutomationElement>().Count(c => c.Current.Name.Length == 0),
                Picture = picture is null ? "" : $"{picture.Current.Name}|{picture.Current.ControlType.ProgrammaticName}",
                Rect = r,
                Hit = hit?.Current.Name,
                Parent = Equals(TreeWalker.RawViewWalker.GetParent(cell), grid) && Equals(item.Current.ContainingGrid, grid),
            };
        });
        Note($"      asked in {clock.ElapsedMilliseconds} ms; {seen}");
        Same($"{Sheet.Name} munkalap|ControlType.DataGrid|1048576|16384", seen.Table, "the table has a name and a role");
        Check(seen.Cell == $"B3: {Shown("B3")}|ControlType.DataItem|cella|{Shown("B3")}|False|B3|{View.Grid.IsKeyboardFocused}", $"a cell has a name, a role and a value: {seen.Cell}");
        Same("Bevétel, B oszlop|3. sor", seen.Heads, "it knows its column, with its name in the list, and its row");
        Same("2|1|1", seen.Place, "and its place");
        Same("AE5001: üres|True", seen.Far, "a cell far away can be asked about as well");
        Same("B3", seen.Picked, "the selected one is known");
        Check(seen.Count > 100 && seen.Nameless == 0, $"all {seen.Count} parts of the table have a name");
        Same("Családi pénzügyek|ControlType.Image", seen.Picture, "the chart is there with its title");
        var expected = View.Grid.PointToScreen(View.Grid.RectOf(2, 1)!.Value.TopLeft);
        Check(Math.Abs(seen.Rect.X - expected.X) < 2 && Math.Abs(seen.Rect.Y - expected.Y) < 2 && seen.Rect.Width > 20, $"it is where it is drawn: {seen.Rect}, {expected}");
        Check(seen.Hit?.StartsWith("C4: ", StringComparison.Ordinal) == true, $"it is found by its address: {seen.Hit}");
        Check(seen.Parent, "table and cell know each other");

        // What is done through Windows.
        heard.Clear();
        await Task.Run(() =>
        {
            var table = (GridPattern)grid.GetCurrentPattern(GridPattern.Pattern);
            ((ValuePattern)table.GetItem(9, 6).GetCurrentPattern(ValuePattern.Pattern)).SetValue("=2*21");
        });
        await Settle();
        Same("42 G10", $"{Shown("G10")} {Book.Place.Active}", "a value put in through Windows is worked out like a typed one");
        Shell.UndoCommand.Execute(null);
        Same("", Shown("G10"), "and undone in one step");
        var refused = await Task.Run(() =>
        {
            try
            {
                ((ValuePattern)((GridPattern)grid.GetCurrentPattern(GridPattern.Pattern)).GetItem(9, 6).GetCurrentPattern(ValuePattern.Pattern)).SetValue("=2*(");
                return "";
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.Runtime.InteropServices.COMException)
            {
                return e.GetType().Name;
            }
        });
        await Settle();
        Check(refused.Length > 0 && View.Grid.Editor.Session is null && Shown("G10").Length == 0, $"a wrong formula is refused and leaves nothing behind: {refused}");
        await Task.Run(() => ((SelectionItemPattern)((GridPattern)grid.GetCurrentPattern(GridPattern.Pattern)).GetItem(3, 2).GetCurrentPattern(SelectionItemPattern.Pattern)).Select());
        await Settle();
        Same("C4", Book.Place.Active.ToString(), "a cell is chosen through Windows");
        await Task.Run(() => ((InvokePattern)grid.FindFirst(TreeScope.Children, new AndCondition(new PropertyCondition(AutomationElement.ClassNameProperty, "SheetColumnHead"), new PropertyCondition(AutomationElement.AutomationIdProperty, "D"))).GetCurrentPattern(InvokePattern.Pattern)).Invoke());
        await Settle();
        Check(Book.Place.Area.IsWholeCols && Book.Place.Area.Col1 == 3, "a press on a head selects its column");
        Go("B1");
        await Task.Run(() => ((ExpandCollapsePattern)((GridPattern)grid.GetCurrentPattern(GridPattern.Pattern)).GetItem(0, 1).GetCurrentPattern(ExpandCollapsePattern.Pattern)).Expand());
        await Settle();
        Check(Book.Panel is FilterPanel, $"the filter of a column opens: {Book.Panel?.GetType().Name}");
        Book.ClosePanel();

        // Going about with the keys, the way of the keyboard is told. (Windows only passes that on for the window in front.)
        Go("B3");
        View.FocusSheet();
        await Settle();
        heard.Clear();
        clock.Restart();
        for (var i = 0; i < 20; i++)
        {
            View.Grid.Press(i % 2 == 0 ? Key.Down : Key.Up, ModifierKeys.None);
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
        }
        Check(clock.ElapsedMilliseconds < 4000, $"twenty steps while a screen reader listens: {clock.ElapsedMilliseconds} ms");
        clock.Restart();
        for (var i = 0; i < 20; i++)
        {
            View.Grid.ScrollRows(3);
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
        }
        Check(clock.ElapsedMilliseconds < 4000, $"twenty turns of the wheel meanwhile: {clock.ElapsedMilliseconds} ms");
        // Windows tells a window only after a while that somebody listens, when it has much to do.
        await Until(() => AutomationPeer.ListenerExists(AutomationEvents.AutomationFocusChanged), "the window knows that somebody listens");
        View.Grid.Press(Key.Down, ModifierKeys.None);
        await Settle(100);
        var told = View.Grid.LastTold;
        View.Grid.Press(Key.Up, ModifierKeys.None);
        await Settle(300);
        var peer = UIElementAutomationPeer.CreatePeerForElement(View.Grid);
        Check(peer.EventsSource is { } source && source.GetName().StartsWith("B3: ", StringComparison.Ordinal), $"who asks for the keyboard hears of the cell: {peer.EventsSource?.GetName()}");
        Note($"      heard: {string.Join("; ", heard.Take(4))} ({heard.Count}), window in front: {_window.IsActive}, somebody listens: {AutomationPeer.ListenerExists(AutomationEvents.AutomationFocusChanged)}, keyboard: {View.Grid.IsKeyboardFocused}");
        Check(!View.Grid.IsKeyboardFocused || told.StartsWith("B4: ", StringComparison.Ordinal) && View.Grid.LastTold.StartsWith("B3: ", StringComparison.Ordinal), $"where the keyboard goes is told: {told}, {View.Grid.LastTold}");
        // A value that changes under the user is told as well, whichever window is in front.
        var values = new System.Collections.Concurrent.ConcurrentQueue<string>();
        void OnValue(object s, AutomationPropertyChangedEventArgs e) => values.Enqueue($"{e.NewValue}");
        Go("G12");
        View.FocusSheet();
        await Settle();
        await Task.Run(() => Automation.AddAutomationPropertyChangedEventHandler(grid, TreeScope.Subtree, OnValue, ValuePattern.ValueProperty));
        for (var i = 1; i <= 8 && (values.IsEmpty || View.Grid.LastTold.Length == 0); i++)
        {
            Book.Do(() => Book.Editor.SetInput(Sheet, 11, 6, $"{700 + i}"));
            await Settle(250);
        }
        Check(View.Grid.LastTold == Shown("G12") && View.Grid.LastTold.StartsWith('7'), $"and so is a value that changes: {View.Grid.LastTold}");
        Note($"      heard of the value: {string.Join(" ", values)}, somebody listens: {AutomationPeer.ListenerExists(AutomationEvents.PropertyChanged)}");
        await Task.Run(() => Automation.RemoveAutomationPropertyChangedEventHandler(grid, OnValue));
        while (Shown("G12").Length > 0)
        {
            Shell.UndoCommand.Execute(null);
        }
        Go("B3");

        // Another sheet, and none of its cells is taken for one of the old.
        var old = await Task.Run(() => ((GridPattern)grid.GetCurrentPattern(GridPattern.Pattern)).GetItem(2, 1));
        AddSheet();
        await Settle();
        var gone = await Task.Run(() =>
        {
            try
            {
                return old.Current.Name;
            }
            catch (ElementNotAvailableException)
            {
                return "";
            }
        });
        Same("", gone, "a cell of a sheet that is not shown says nothing");
        var fresh = await Task.Run(() => ((GridPattern)grid.GetCurrentPattern(GridPattern.Pattern)).GetItem(2, 1).Current.Name);
        Same("B3: üres", fresh, "the one at the same place of the new sheet does");
        Shell.UndoCommand.Execute(null);
        await Task.Run(() => Automation.RemoveAutomationFocusChangedEventHandler(OnFocus));
    }
}
