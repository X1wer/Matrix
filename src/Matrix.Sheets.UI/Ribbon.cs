// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI.Panels;
using WordSpot = Matrix.Sheets.UI.Grid.WordSpot;

namespace Matrix.Sheets.UI;

/// <summary>Small helpers for building buttons and menus with texts that follow the language.</summary>
public static class Ui
{
    public static Binding Text(string key) => new($"[{key}]") { Source = Loc.Instance, Mode = BindingMode.OneWay };

    public static Symbol Glyph(int code) => new() { Glyph = char.ConvertFromUtf32(code) };

    public static Symbol Lines(string data) => new() { Data = Geometry.Parse(data) };

    public static Symbol Letters(string text) => new() { Letters = text };

    /// <summary>A hint with the shortcut key behind the text.</summary>
    public static TextBlock Hint(string key, string? keys)
    {
        var t = new TextBlock();
        var run = new Run();
        run.SetBinding(Run.TextProperty, Text(key));
        t.Inlines.Add(run);
        if (keys is not null)
        {
            t.Inlines.Add(new Run($"  ({keys})"));
        }
        return t;
    }

    public static MenuItem Item(string key, ICommand command, object? parameter = null, string? keys = null, bool? on = null, UIElement? icon = null)
    {
        var item = new MenuItem { Command = command, CommandParameter = parameter, InputGestureText = keys ?? "", IsChecked = on == true, Icon = icon };
        item.SetBinding(HeaderedItemsControl.HeaderProperty, Text(key));
        return item;
    }

    public static MenuItem Said(string text, ICommand command, object? parameter = null, bool on = false) => new() { Header = new TextBlock { Text = text }, Command = command, CommandParameter = parameter, IsChecked = on };

    /// <summary>Forty colours with their names, and a button for none.</summary>
    /// <param name="command">Takes the colour.</param>
    /// <param name="noneKey">The text for none.</param>
    /// <param name="keys">The colours can have the keyboard; in a list that opens they get it when it is needed.</param>
    public static FrameworkElement Palette(ICommand command, string noneKey, bool keys = false, string forKey = "")
    {
        var all = new StackPanel { Width = 400 };
        var none = new Button { Command = command, CommandParameter = -1, Margin = new Thickness(2, 0, 2, 8), HorizontalAlignment = HorizontalAlignment.Stretch };
        none.SetResourceReference(FrameworkElement.StyleProperty, "SecondaryButton");
        var label = new TextBlock();
        label.SetBinding(TextBlock.TextProperty, Text(noneKey));
        none.Content = label;
        if (forKey.Length > 0)
        {
            none.Loaded += (_, _) => AutomationProperties.SetName(none, Loc.Get(forKey) + ": " + Loc.Get(noneKey));
        }
        all.Children.Add(none);
        var grid = new UniformGrid { Columns = 10 };
        if (keys)
        {
            // One stop for Tab, not forty; the arrow keys go from colour to colour.
            KeyboardNavigation.SetTabNavigation(grid, KeyboardNavigationMode.Once);
            KeyboardNavigation.SetDirectionalNavigation(grid, KeyboardNavigationMode.Contained);
        }
        foreach (var c in Swatches.All)
        {
            var b = new Button { Command = command, CommandParameter = c.Value, Width = 36, Height = 36, Margin = new Thickness(2), Padding = new Thickness(0), MinHeight = 0, MinWidth = 0 };
            b.SetResourceReference(FrameworkElement.StyleProperty, "Tool");
            if (keys)
            {
                b.Focusable = true;
            }
            var square = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1), Background = new SolidColorBrush(Color.FromRgb((byte)(c.Value >> 16), (byte)(c.Value >> 8), (byte)c.Value)) };
            square.SetResourceReference(Border.BorderBrushProperty, "MxBorderBrush");
            b.Content = square;
            b.Loaded += (_, _) =>
            {
                b.ToolTip = Swatches.NameOf(c);
                AutomationProperties.SetName(b, forKey.Length > 0 ? Loc.Get(forKey) + ": " + Swatches.NameOf(c) : Swatches.NameOf(c));
            };
            grid.Children.Add(b);
        }
        all.Children.Add(grid);
        return all;
    }
}

/// <summary>The buttons above the sheet, in five groups of tabs. A click on the open tab folds them away.</summary>
public sealed class Ribbon : StackPanel
{
    private const string Grids = "M3.5,3.5 H20.5 V20.5 H3.5 Z M12,3.5 V20.5 M3.5,12 H20.5";

    /// <summary>A few cells, one of them marked, and bars of different lengths.</summary>
    private const string RuleIcon = "M3.5,3.5 H20.5 V20.5 H3.5 Z M3.5,9.2 H20.5 M3.5,14.8 H20.5 M6,6.3 H17 M6,12 H11 M6,17.6 H14";

    /// <summary>A box with an arrow, and what there is to choose from under it.</summary>
    private const string CheckIcon = "M3.5,3.5 H20.5 V9.5 H3.5 Z M14.5,5.5 L16.5,7.7 L18.5,5.5 M6,6.5 H11 M5.5,9.5 V20.5 H20.5 V9.5 M8.5,13 H17 M8.5,17 H14";

    /// <summary>A header with rows below it.</summary>
    private const string TableIcon = "M3.5,4.5 H20.5 V19.5 H3.5 Z M3.5,6.8 H20.5 M3.5,9.2 H20.5 M3.5,14.4 H20.5 M9.5,9.2 V19.5";

    /// <summary>Two tables, one hanging on the other.</summary>
    private const string RelationsIcon = "M3.5,3.5 H12 V10.5 H3.5 Z M12,13.5 H20.5 V20.5 H12 Z M7.5,10.5 V17 H12";

    /// <summary>The lines of a list under a magnifying glass.</summary>
    private const string QueryIcon = "M3.5,4.5 H20.5 M3.5,9.5 H10 M3.5,14.5 H8.5 M3.5,19.5 H10 M15,9 A4.2,4.2 0 1 0 15.01,9 M18,16.5 L21,20";

    /// <summary>A window with buttons below each other, one of them pressed.</summary>
    private const string SlicerIcon = "M4.5,3.5 H19.5 V20.5 H4.5 Z M4.5,7.5 H19.5 M7.5,10.5 H16.5 M7.5,13.2 H16.5 V14.8 H7.5 Z M7.5,17.5 H16.5";

    /// <summary>A sheet of paper with names and what belongs to them.</summary>
    private const string FormIcon = "M4.5,3.5 H19.5 V20.5 H4.5 Z M7.5,7 H10 M12.5,7 H16.5 M7.5,11.5 H10 M12.5,11.5 H16.5 M7.5,16 H10 M12.5,16 H16.5";

    /// <summary>Names down and across, and an arrow from one to the other.</summary>
    private const string PivotIcon = "M3.5,3.5 H20.5 V20.5 H3.5 Z M9,3.5 V20.5 M3.5,9 H20.5 M12.5,17.5 H17.5 V12.5 M15.3,14.7 L17.5,12.5 L19.7,14.7";

    /// <summary>Bars of different heights on a line.</summary>
    private const string SparkIcon = "M2.5,6.5 H21.5 V17.5 H2.5 Z M5,14.5 L9,10.5 L12.5,13 L19,9";
    private const string ChartIcon = "M3.5,3.5 V20.5 H20.5 M7,20 V13 H9.5 V20 M12,20 V7 H14.5 V20 M17,20 V10.5 H19.5 V20";

    /// <summary>Two cells that lead to a third.</summary>
    private const string TraceIcon = "M3.5,4 H9.5 V9 H3.5 Z M3.5,15 H9.5 V20 H3.5 Z M15.5,9.5 H21 V14.5 H15.5 Z M9.5,6.5 L15.5,11 M9.5,17.5 L15.5,13";

    /// <summary>Steps going down to a result.</summary>
    private const string StepsIcon = "M3.5,5 H9 V10 H14.5 V15 H20.5 V20 M3.5,5 V20 H20.5";

    /// <summary>A cell with a mark in its corner.</summary>
    private const string SuspectIcon = "M3.5,5 H20.5 V19 H3.5 Z M3.5,11 L9.5,5 M12,9.5 A2.2,2.2 0 1 1 13.6,13 V14.2 M13.6,16.2 V16.8";

    /// <summary>A cell with the sign a formula begins with.</summary>
    private const string FormulasIcon = "M3,5 H21 V19 H3 Z M7,10.3 H11 M7,13.7 H11 M14,9.5 L18,14.5 M18,9.5 L14,14.5";

    /// <summary>A sheet of paper that gives something to another one.</summary>
    private const string OthersIcon = "M3,3.5 H11 V14 H3 Z M13,10 H21 V20.5 H13 Z M7,16.5 V18.5 H11 M9,16.3 L11.3,18.5 L9,20.7";

    /// <summary>A way that parts.</summary>
    private const string WhatIfIcon = "M3,12 H9 L15,5.5 H20.5 M9,12 L15,18.5 H20.5 M17.5,2.5 L20.8,5.5 L17.5,8.5 M17.5,15.5 L20.8,18.5 L17.5,21.5";

    /// <summary>Cards one behind the other.</summary>
    private const string CasesIcon = "M3.5,9 H15.5 V20.5 H3.5 Z M6.5,9 V6 H18.5 V17.5 H15.5 M9.5,6 V3 H21.5 V14.5 H18.5 M6.5,13 H12.5 M6.5,16.5 H12.5";

    /// <summary>Values at the edges, results between them.</summary>
    private const string WhatIfTableIcon = "M3.5,3.5 H20.5 V20.5 H3.5 Z M3.5,8.5 H20.5 M8.5,3.5 V20.5 M12,12.5 H17.5 M12,16.5 H17.5";

    /// <summary>A line that goes on as dots, higher or lower.</summary>
    private const string ForecastIcon = "M3,17.5 L7.5,12.5 L11,15 L14,10.5 M16,9 L17,8.2 M18.8,6.8 L20.5,5.5 M16,12 L17.2,12.1 M19,12.4 L20.8,12.7 M3,21 H21";

    /// <summary>A target.</summary>
    private const string GoalIcon = "M12,3.5 A8.5,8.5 0 1 0 12.01,3.5 M12,7.5 A4.5,4.5 0 1 0 12.01,7.5 M12,11.4 A0.6,0.6 0 1 0 12.01,11.4";

    /// <summary>Two sheets of paper, one behind the other.</summary>
    private const string TogetherIcon = "M7.5,3.5 H20.5 V16.5 H7.5 Z M3.5,7.5 V20.5 H16.5";

    /// <summary>Three sheets that lead to one.</summary>
    private const string GatherIcon = "M2.5,3.5 H8 V8 H2.5 Z M2.5,10 H8 V14.5 H2.5 Z M2.5,16.5 H8 V21 H2.5 Z M14.5,8 H21.5 V17 H14.5 Z M9,5.5 L13.5,10.5 M9,12.3 H13.5 M9,19 L13.5,14.5";

    /// <summary>A letter and a small one above it.</summary>
    private const string LettersIcon = "M3,20 L8.5,6 L14,20 M5,15 H12 M16,4 L21,10 M21,4 L16,10";

    /// <summary>Cells in rows, one of them painted.</summary>
    private const string StylesIcon = "M3.5,3.5 H20.5 V20.5 H3.5 Z M3.5,9 H20.5 M12,9 V20.5 M3.5,14.8 H20.5 M5.5,11 H10 M5.5,12.8 H10 M14,17 H18.5 M14,18.8 H18.5";

    /// <summary>Letters with a tick below them.</summary>
    private const string SpellingIcon = "M3,11 L6.5,3 L10,11 M4.3,8.2 H8.7 M13,3 V11 M13,3 H16 A2,2 0 0 1 16,7 H13 M16,7 A2,2 0 0 1 16,11 H13 M8,17 L12,21 L20,13";

    /// <summary>A square, a circle and an arrow.</summary>
    private const string WordsIcon = "M8.5,3.5 H15.5 V8.5 H8.5 Z M3.5,15.5 H10 V20.5 H3.5 Z M14,15.5 H20.5 V20.5 H14 Z M12,8.5 V12 M6.75,15.5 V12 H17.25 V15.5";
    /// <summary>A line from one box to another.</summary>
    private const string ConnectIcon = "M3,3.5 H10 V9 H3 Z M14,15 H21 V20.5 H14 Z M6.5,9 V17.75 H13.3 M10.8,15.2 L13.4,17.75 L10.8,20.3";

    private const string HeartIcon = "M12,20 C5.5,15 3.5,11.8 3.5,8.6 A4.25,4.25 0 0 1 12,7.2 A4.25,4.25 0 0 1 20.5,8.6 C20.5,11.8 18.5,15 12,20 Z";
    private const string ShapeIcon = "M3.5,3.5 H12 V12 H3.5 Z M15.5,8 A5,5 0 1 1 8,15.5 M12,20.5 H20.5 M17.5,17.5 L20.5,20.5 L17.5,23";

    /// <summary>A box with a tick.</summary>
    private const string BoxIcon = "M4,4 H20 V20 H4 Z M8,12 L11,15.5 L16.5,8.5";

    /// <summary>A sheet of paper with a folded corner and lines on it.</summary>
    private const string NoteIcon = "M4,4 H20 V14.5 L14.5,20 H4 Z M20,14.5 H14.5 V20 M7.5,8.2 H16.5 M7.5,12 H12.5";

    private readonly WorkbookViewModel _vm;
    private readonly List<ToggleButton> _tabs = [];
    private readonly Border _body = new() { BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(6, 4, 6, 4) };
    private readonly ScrollViewer _scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
    private readonly FrameworkElement?[] _pages = new FrameworkElement?[6];
    private int _shown = -1;

    public Ribbon(WorkbookViewModel vm)
    {
        _vm = vm;
        DataContext = vm;
        var strip = new WrapPanel { Margin = new Thickness(8, 4, 8, 0) };
        string[] names = ["Tab_Home", "Tab_Insert", "Tab_Formulas", "Tab_Data", "Tab_View", "Tab_Macros"];
        for (var i = 0; i < names.Length; i++)
        {
            var n = i;
            var tab = new StateButton { MinWidth = 96, Padding = new Thickness(16, 4, 16, 4), MinHeight = 38, FontSize = 17 };
            tab.SetResourceReference(StyleProperty, "Tool");
            tab.SetBinding(ContentControl.ContentProperty, Ui.Text(names[i]));
            tab.Click += (_, _) => Show(_shown == n ? -1 : n);
            _tabs.Add(tab);
            strip.Children.Add(tab);
        }
        SetResourceReference(BackgroundProperty, "MxWindowBrush");
        _body.SetResourceReference(Border.BorderBrushProperty, "MxSoftBorderBrush");
        _body.Child = _scroll;
        Children.Add(strip);
        Children.Add(_body);
        Show(vm.SheetsModule.Settings.RibbonOpen ? 0 : -1, remember: false);
        SizeChanged += (_, e) =>
        {
            // With very large letters the names of the tabs come closer together: a second row of them would cost the sheet too much.
            var (least, side) = e.NewSize.Width < 520 ? (30.0, 3.5) : e.NewSize.Width < 700 ? (56.0, 7.0) : (96.0, 16.0);
            foreach (var t in _tabs.Where(t => Math.Abs(t.MinWidth - least) > 1))
            {
                (t.MinWidth, t.Padding) = (least, new Thickness(side, 4, side, 4));
            }
        };
        _scroll.SizeChanged += (_, e) =>
        {
            if (e.WidthChanged)
            {
                Adapt();
            }
        };
        AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(OnToolClick));
        AddHandler(DropButton.ChosenEvent, new RoutedEventHandler((_, _) => LeaveTools()));
        // Not when a menu of one of them has the keyboard for a while, or another program.
        AddHandler(LostFocusEvent, new RoutedEventHandler((_, _) =>
        {
            if (_walks && !WorkbookView.HasKeyboard(this))
            {
                Walk(false);
            }
        }));
        Loaded += (_, _) =>
        {
            Loc.Instance.PropertyChanged += OnTextsChanged;
            vm.Shell.Host.Settings.Changed += OnTextsChanged;
            Adapt();
        };
        Unloaded += (_, _) =>
        {
            Loc.Instance.PropertyChanged -= OnTextsChanged;
            vm.Shell.Host.Settings.Changed -= OnTextsChanged;
        };
    }

    private void OnTextsChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(Adapt, System.Windows.Threading.DispatcherPriority.Loaded);

    /// <summary>Another tab is open, or none.</summary>
    public event Action? Switched;

    /// <summary>The open tab, or -1.</summary>
    public int Shown => _shown;

    /// <summary>Where there is little room the buttons stay folded away, and once used they make room for the sheet again.</summary>
    public bool Folds
    {
        get;
        set
        {
            if (field == value)
            {
                return;
            }
            field = value;
            Show(value || !_vm.SheetsModule.Settings.RibbonOpen ? -1 : 0, remember: false);
        }
    }

    public void FoldAgain()
    {
        if (Folds && _shown >= 0)
        {
            Show(-1, remember: false);
        }
    }

    public double MostHeight
    {
        set => _scroll.MaxHeight = value;
    }

    public void Show(int page, bool remember = true)
    {
        _shown = page;
        for (var i = 0; i < _tabs.Count; i++)
        {
            _tabs[i].IsChecked = i == page;
        }
        _body.Visibility = page < 0 ? Visibility.Collapsed : Visibility.Visible;
        if (page >= 0)
        {
            _scroll.Content = _pages[page] ??= page switch { 0 => Home(), 1 => Insert(), 2 => Formulas(), 3 => Data(), 4 => View(), _ => Macros() };
            Adapt();
        }
        if (_walks)
        {
            Walk(true);
        }
        if (remember && !Folds)
        {
            _vm.SheetsModule.ChangeSettings(s => s.RibbonOpen = page >= 0);
        }
        Switched?.Invoke();
    }

    // ---- With the keyboard ----

    /// <summary>
    /// The buttons do not take the keyboard away from the sheet when they are clicked. Only while one goes about among
    /// them with the keys can they have it.
    /// </summary>
    private bool _walks;

    /// <summary>The keyboard comes to the tabs; the arrow keys and Tab go on from there, and Escape goes back.</summary>
    public void FocusTools()
    {
        Walk(true);
        _tabs[Math.Max(0, _shown)].Focus();
    }

    private void Walk(bool on)
    {
        _walks = on;
        var all = new Stack<DependencyObject>([this]);
        while (all.TryPop(out var at))
        {
            if (at is not ButtonBase b)
            {
                foreach (var child in LogicalTreeHelper.GetChildren(at).OfType<DependencyObject>())
                {
                    all.Push(child);
                }
            }
            else if (on)
            {
                b.Focusable = true;
            }
            else
            {
                b.ClearValue(FocusableProperty);
            }
        }
    }

    /// <summary>One goes on in the sheet after a button has been pressed with the keyboard, too.</summary>
    private void OnToolClick(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is ButtonBase b and not DropButton && !_tabs.Contains(b))
        {
            LeaveTools();
        }
    }

    private void LeaveTools()
    {
        if (_walks)
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (WorkbookView.HasKeyboard(this))
                {
                    _vm.SheetView.FocusSheet();
                }
            }, System.Windows.Threading.DispatcherPriority.Input);
        }
    }

    // ---- Building blocks ----

    /// <summary>
    /// The groups beside each other. Where they need fewer rows without the labels of the small buttons, the labels go:
    /// the hint and the name for screen readers stay.
    /// </summary>
    private void Adapt()
    {
        if (_scroll.Content is not WrapPanel page || _scroll.ActualWidth < 1)
        {
            return;
        }
        double Height(bool labels)
        {
            Resources["MxToolLabels"] = labels ? Visibility.Visible : Visibility.Collapsed;
            Forget(page);
            page.Measure(new Size(_scroll.ActualWidth, double.PositiveInfinity));
            return page.DesiredSize.Height;
        }
        var without = Height(false);
        if (Height(true) > without + 1)
        {
            Height(false);
        }
        page.InvalidateMeasure();
    }

    /// <summary>Everything below is to be measured anew.</summary>
    private static void Forget(DependencyObject o)
    {
        (o as UIElement)?.InvalidateMeasure();
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
        {
            Forget(VisualTreeHelper.GetChild(o, i));
        }
    }

    private static WrapPanel Groups(params FrameworkElement[] groups)
    {
        var w = new WrapPanel();
        foreach (var g in groups)
        {
            var frame = new Border { BorderThickness = new Thickness(0, 0, 1, 0), Padding = new Thickness(3, 0, 4, 0), Margin = new Thickness(0, 2, 1, 2), Child = g };
            frame.SetResourceReference(Border.BorderBrushProperty, "MxSoftBorderBrush");
            w.Children.Add(frame);
        }
        return w;
    }

    private static StackPanel Rows(params FrameworkElement[] rows)
    {
        var s = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        foreach (var r in rows)
        {
            s.Children.Add(r);
        }
        return s;
    }

    private static StackPanel Row(params FrameworkElement[] tools)
    {
        var s = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var t in tools)
        {
            s.Children.Add(t);
        }
        return s;
    }

    private static object Content(Symbol symbol, string? label, bool big, bool drop)
    {
        if (big)
        {
            symbol.SetResourceReference(Symbol.SizeProperty, "MxBigIconSize");
        }
        if (label is null && !drop)
        {
            return symbol;
        }
        var s = new StackPanel { Orientation = big ? Orientation.Vertical : Orientation.Horizontal };
        s.Children.Add(symbol);
        if (label is not null)
        {
            var t = new TextBlock { Margin = big ? new Thickness(0, 5, 0, 0) : new Thickness(7, 0, 1, 0), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            t.SetBinding(TextBlock.TextProperty, Ui.Text(label));
            if (!big)
            {
                t.SetResourceReference(VisibilityProperty, "MxToolLabels");
            }
            s.Children.Add(t);
        }
        if (drop)
        {
            s.Children.Add(new Symbol { Glyph = char.ConvertFromUtf32(0xE70D), Size = 10, Margin = big ? new Thickness(0, 4, 0, 0) : new Thickness(4, 2, 0, 0) });
        }
        return s;
    }

    private static T Dress<T>(T b, string key, string? keys)
        where T : ButtonBase
    {
        b.SetResourceReference(StyleProperty, "Tool");
        b.ToolTip = Ui.Hint(key, keys);
        b.SetBinding(AutomationProperties.NameProperty, Ui.Text(key));
        AutomationProperties.SetAutomationId(b, key);
        return b;
    }

    private static ButtonBase Tool(Symbol symbol, string key, ICommand command, object? parameter = null, string? keys = null, string? label = null, string? on = null, bool big = false)
    {
        ButtonBase b = on is null ? new Button() : new StateButton();
        b.Command = command;
        b.CommandParameter = parameter;
        b.Content = Content(symbol, label, big, drop: false);
        if (on is not null)
        {
            b.SetBinding(ToggleButton.IsCheckedProperty, new Binding(on) { Mode = BindingMode.OneWay });
        }
        return Dress(b, key, keys);
    }

    private static DropButton Menu(Symbol symbol, string key, Func<IEnumerable<Control?>> items, string? label = null, bool big = false)
    {
        var menu = new ContextMenu();
        var b = new DropButton { Content = Content(symbol, label, big, drop: true), ContextMenu = menu };
        b.Opening += (_, _) => Fill(menu, items());
        return Dress(b, key, null);
    }

    public static void Fill(ContextMenu menu, IEnumerable<Control?> items)
    {
        menu.Items.Clear();
        foreach (var i in items)
        {
            menu.Items.Add(i ?? new Separator());
        }
    }

    /// <summary>A button with colours to choose from, and if asked for, another command below them.</summary>
    private static DropButton Colors(Symbol symbol, string key, ICommand command, string noneKey, string? moreKey = null, ICommand? more = null)
    {
        var palette = Ui.Palette(command, noneKey);
        if (moreKey is not null)
        {
            var label = new TextBlock();
            label.SetBinding(TextBlock.TextProperty, Ui.Text(moreKey));
            var b = new Button { Command = more, Content = label, Margin = new Thickness(2, 8, 2, 0), HorizontalAlignment = HorizontalAlignment.Stretch };
            b.SetResourceReference(StyleProperty, "SecondaryButton");
            ((StackPanel)palette).Children.Add(b);
        }
        return Dress(new DropButton { Content = Content(symbol, null, false, drop: true), DropContent = palette }, key, null);
    }

    private ComboBox Combo(string key, double width, string path, IEnumerable<string> items, bool editable)
    {
        var c = new ComboBox { Width = width, IsEditable = editable, ItemsSource = items, MaxDropDownHeight = 420, IsTextSearchEnabled = true, ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(VirtualizingStackPanel))) };
        c.SetResourceReference(StyleProperty, "Choice");
        c.SetBinding(AutomationProperties.NameProperty, Ui.Text(key));
        c.SetBinding(IsEnabledProperty, new Binding(nameof(WorkbookViewModel.IsWorksheet)) { Mode = BindingMode.OneWay });
        c.ToolTip = Ui.Hint(key, null);
        var binding = new Binding(path) { Mode = BindingMode.OneWay };
        if (!editable)
        {
            c.SetBinding(ComboBox.TextProperty, binding);
            c.SetBinding(Selector.SelectedItemProperty, binding);
        }
        else
        {
            c.SetBinding(ComboBox.TextProperty, binding);
        }
        void Take(string? text)
        {
            if (text is null)
            {
                return;
            }
            if (path == nameof(WorkbookViewModel.FontName))
            {
                _vm.FontName = text;
            }
            else
            {
                _vm.FontSize = text;
            }
            c.GetBindingExpression(ComboBox.TextProperty)?.UpdateTarget();
            _vm.SheetView.FocusSheet();
        }
        c.DropDownClosed += (_, _) => Take(c.SelectedItem as string ?? c.Text);
        c.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                if (c.IsDropDownOpen)
                {
                    c.IsDropDownOpen = false;
                }
                else
                {
                    Take(c.Text);
                }
                e.Handled = true;
            }
            else if (e.Key == Key.Escape && !c.IsDropDownOpen)
            {
                c.GetBindingExpression(ComboBox.TextProperty)?.UpdateTarget();
                _vm.SheetView.FocusSheet();
                e.Handled = true;
            }
        };
        return c;
    }

    // ---- The tabs ----

    private WrapPanel Home()
    {
        var vm = _vm;
        var number = new TextBlock { VerticalAlignment = VerticalAlignment.Center, FontSize = 16 };
        number.SetBinding(TextBlock.TextProperty, new Binding(nameof(vm.FormatName)) { Mode = BindingMode.OneWay });
        var formatMenu = new ContextMenu();
        var formats = new DropButton { MinWidth = 138, ContextMenu = formatMenu, Content = Row(number, new Symbol { Glyph = char.ConvertFromUtf32(0xE70D), Size = 10, Margin = new Thickness(10, 2, 0, 0) }) };
        formats.Opening += (_, _) => Fill(formatMenu, Formats());
        Dress(formats, "Tool_NumberFormat", null);
        formats.SetResourceReference(BackgroundProperty, "MxCardBrush");

        return Groups(
            Row(
                Tool(Ui.Glyph(0xE77F), "Tool_Paste", vm.PasteCommand, keys: "Ctrl+V", label: "Tool_Paste", big: true),
                Rows(
                    Row(Tool(Ui.Glyph(0xE8C6), "Tool_Cut", vm.CutCommand, keys: "Ctrl+X"), Tool(Ui.Glyph(0xE8C8), "Tool_Copy", vm.CopyCommand, keys: "Ctrl+C")),
                    Row(Tool(Ui.Glyph(0xE771), "Tool_PaintFormat", vm.PaintFormatCommand, on: nameof(vm.IsPainting)), Menu(Ui.Glyph(0xE712), "Tool_PasteSpecial", () =>
                    [
                        Ui.Item("Paste_Values", vm.PasteValuesCommand, keys: "Ctrl+Shift+V"),
                        Ui.Item("Paste_Formulas", vm.PasteFormulasCommand),
                        Ui.Item("Paste_Formats", vm.PasteFormatsCommand),
                        Ui.Item("Paste_Turned", vm.PasteTurnedCommand),
                        Ui.Item("Paste_WithWidths", vm.PasteWithCommand, new PasteHow(PasteWhat.WithWidths)),
                        Ui.Item("Paste_Linked", vm.PasteWithCommand, PastePanel.PasteLinked), null,
                        .. new[] { PasteSum.Add, PasteSum.Subtract, PasteSum.Multiply, PasteSum.Divide }.Select(s => Ui.Item("PasteSum_" + s, vm.PasteWithCommand, new PasteHow(PasteWhat.Values) { Sum = s })), null,
                        Ui.Item("Paste_More", vm.PastePanelCommand),
                    ])))),
            Rows(
                Row(
                    Combo("Tool_Font", 168, nameof(vm.FontName), SheetsModule.Fonts, editable: false),
                    Combo("Tool_FontSize", 88, nameof(vm.FontSize), WorkbookViewModel.SizeChoices, editable: true),
                    Tool(Ui.Glyph(0xE8E8), "Tool_LargerFont", vm.LargerFontCommand),
                    Tool(Ui.Glyph(0xE8E7), "Tool_SmallerFont", vm.SmallerFontCommand)),
                Row(
                    Tool(Ui.Glyph(0xE8DD), "Tool_Bold", vm.BoldCommand, keys: "Ctrl+B", on: nameof(vm.IsBold)),
                    Tool(Ui.Glyph(0xE8DB), "Tool_Italic", vm.ItalicCommand, keys: "Ctrl+I", on: nameof(vm.IsItalic)),
                    Tool(Ui.Glyph(0xE8DC), "Tool_Underline", vm.UnderlineCommand, keys: "Ctrl+U", on: nameof(vm.IsUnderlined)),
                    Menu(Ui.Lines(LettersIcon), "Tool_LettersHint", () =>
                    [
                        Ui.Item("Tool_Strike", vm.StrikeCommand, keys: "Ctrl+5", on: vm.IsStruck, icon: vm.IsStruck ? null : Ui.Glyph(0xEDE0)), Ui.Item("Letters_Super", vm.RaiseCommand, Raise.Super, on: vm.Look.Raise == Raise.Super), Ui.Item("Letters_Sub", vm.RaiseCommand, Raise.Sub, on: vm.Look.Raise == Raise.Sub), null,
                        Ui.Item("Menu_Letters", vm.LettersCommand),
                    ]),
                    Menu(Ui.Lines(Grids), "Tool_Borders", Borders),
                    Colors(Ui.Lines("M4,13 L12,5 L19,12 L12,19 Z M12,5 L9,2 M20,15 C22,18 21,20 20,20 C19,20 18,18 20,15 Z"), "Tool_Fill", vm.FillColorCommand, "Color_NoFill", "Menu_Rules", vm.RulesCommand),
                    Colors(Ui.Glyph(0xE8D3), "Tool_TextColor", vm.TextColorCommand, "Color_Automatic"))),
            Rows(
                Row(
                    Tool(Ui.Lines("M4,4 H20 M12,20 V9 M8,13 L12,9 L16,13"), "Tool_Top", vm.VerticalCommand, VAlign.Top, on: nameof(vm.IsTop)),
                    Tool(Ui.Lines("M4,12 H20 M12,3 V9 M9.5,6.5 L12,9 L14.5,6.5 M12,21 V15 M9.5,17.5 L12,15 L14.5,17.5"), "Tool_Middle", vm.VerticalCommand, VAlign.Center, on: nameof(vm.IsMiddle)),
                    Tool(Ui.Lines("M4,20 H20 M12,4 V15 M8,11 L12,15 L16,11"), "Tool_Bottom", vm.VerticalCommand, VAlign.Bottom, on: nameof(vm.IsBottom)),
                    Tool(Ui.Lines("M3,5 H21 M3,12 H18 C22,12 22,18 18,18 H13 M15.5,15.5 L13,18 L15.5,20.5 M3,18 H9"), "Tool_Wrap", vm.WrapCommand, on: nameof(vm.IsWrapped)),
                    Tool(Ui.Lines("M3,5 H21 V19 H3 Z M3,12 H7 M17,12 H21 M7,12 L9.5,9.5 M7,12 L9.5,14.5 M17,12 L14.5,9.5 M17,12 L14.5,14.5"), "Tool_Merge", vm.MergeCommand, on: nameof(vm.IsMerged))),
                Row(
                    Tool(Ui.Glyph(0xE8E4), "Tool_Left", vm.AlignCommand, HAlign.Left, on: nameof(vm.IsLeft)),
                    Tool(Ui.Glyph(0xE8E3), "Tool_Center", vm.AlignCommand, HAlign.Center, on: nameof(vm.IsCenter)),
                    Tool(Ui.Glyph(0xE8E2), "Tool_Right", vm.AlignCommand, HAlign.Right, on: nameof(vm.IsRight)),
                    Tool(Ui.Lines("M4,5 H20 M12,10 H20 M12,14 H20 M4,19 H20 M8,9.5 L5,12 L8,14.5"), "Tool_IndentLess", vm.IndentCommand, -1),
                    Tool(Ui.Lines("M4,5 H20 M12,10 H20 M12,14 H20 M4,19 H20 M5,9.5 L8,12 L5,14.5"), "Tool_IndentMore", vm.IndentCommand, 1))),
            Rows(
                Row(formats, Tool(Ui.Lines(StylesIcon), "Tool_StylesHint", vm.StylesCommand)),
                Row(
                    Tool(Ui.Glyph(0xE8C7), "Tool_Currency", new RelayCommand(() => vm.FormatCommand.Execute(Money(FormatKind.Currency)), () => vm.IsWorksheet), label: null),
                    Tool(Ui.Letters("%"), "Tool_Percent", vm.FormatCommand, "0%"),
                    Tool(Ui.Letters("+,0"), "Tool_MoreDecimals", vm.DecimalsCommand, 1),
                    Tool(Ui.Letters("−,0"), "Tool_FewerDecimals", vm.DecimalsCommand, -1))),
            Rows(
                Menu(Ui.Lines("M3.5,3.5 H20.5 V9 H3.5 Z M12,3.5 V9 M12,13 V21 M8,17 H16"), "Tool_Insert", () =>
                [
                    Ui.Item("Menu_InsertRows", vm.InsertRowsCommand), Ui.Item("Menu_InsertCols", vm.InsertColsCommand), null,
                    Ui.Item("Menu_CellsDown", vm.InsertCellsCommand, true), Ui.Item("Menu_CellsRight", vm.InsertCellsCommand, false), null, Ui.Item("Menu_AddSheet", vm.AddSheetCommand),
                ], label: "Tool_Insert"),
                Menu(Ui.Lines("M3.5,3.5 H20.5 V9 H3.5 Z M12,3.5 V9 M8.5,13.5 L15.5,20.5 M15.5,13.5 L8.5,20.5"), "Tool_Delete", () =>
                [
                    Ui.Item("Menu_DeleteRows", vm.DeleteRowsCommand), Ui.Item("Menu_DeleteCols", vm.DeleteColsCommand), null,
                    Ui.Item("Menu_CellsUp", vm.DeleteCellsCommand, true), Ui.Item("Menu_CellsLeft", vm.DeleteCellsCommand, false), null, Ui.Item("Menu_DeleteSheet", vm.SheetCommand, "delete"),
                ], label: "Tool_Delete")),
            Rows(
                Menu(Ui.Letters("Σ"), "Tool_Sum", Sums, label: "Tool_Sum"),
                Menu(Ui.Glyph(0xE75C), "Tool_Clear", () =>
                [
                    Ui.Item("Menu_ClearContents", vm.ClearCommand, keys: "Delete"), Ui.Item("Menu_ClearFormats", vm.ClearFormatsCommand), Ui.Item("Menu_ClearAll", vm.ClearAllCommand),
                ], label: "Tool_Clear")),
            Rows(
                Menu(Ui.Lines("M3,12 H21 M6.5,8.5 L3,12 L6.5,15.5 M17.5,8.5 L21,12 L17.5,15.5 M3,4 V20 M21,4 V20"), "Tool_Size", SizeItems, label: "Tool_Size"),
                Tool(Ui.Glyph(0xE721), "Tool_Find", vm.FindCommand, keys: "Ctrl+F", label: "Tool_Find")));
    }

    private string Money(FormatKind kind)
    {
        var (symbol, decimals) = FormatEdit.Currency(_vm.Book.Culture);
        return FormatEdit.Build(new FormatChoice(kind) { Symbol = symbol, Decimals = decimals });
    }

    private IEnumerable<Control?> Sums()
    {
        foreach (var f in (string[])["SUM", "AVERAGE", "COUNT", "MAX", "MIN"])
        {
            yield return Ui.Item("Sum_" + f, _vm.SumCommand, f, f == "SUM" ? "Alt+=" : null);
        }
        yield return null;
        yield return Ui.Item("Menu_MoreFunctions", _vm.FunctionsCommand, keys: "Shift+F3");
    }

    /// <summary>The usual formats, each with the way the active cell would look.</summary>
    private IEnumerable<Control?> Formats()
    {
        var vm = _vm;
        var value = vm.IsWorksheet ? vm.Sheet.ValueAt(vm.Place.Active.Row, vm.Place.Active.Col) : default;
        var kind = FormatEdit.Read(vm.Look.Format).Kind;
        foreach (var (k, code) in new[]
        {
            (FormatKind.General, "General"), (FormatKind.Number, "#,##0.00"), (FormatKind.Currency, Money(FormatKind.Currency)), (FormatKind.Accounting, Money(FormatKind.Accounting)),
            (FormatKind.Date, BuiltInFormats.ShortDate), (FormatKind.Time, "h:mm"), (FormatKind.Percent, "0%"), (FormatKind.Fraction, "# ?/?"), (FormatKind.Text, "@"),
        })
        {
            var sample = value.IsNumber ? NumberFormat.For(code).Format(value, vm.Book.Culture, vm.Book.Date1904, 14).Text.Trim() : "";
            var item = Ui.Item("Format_" + k, vm.FormatCommand, code, sample, kind == k);
            yield return item;
        }
        yield return null;
        yield return Ui.Item("Menu_FormatCells", vm.FormatCellsCommand, keys: "Ctrl+1");
    }

    private IEnumerable<Control?> Borders()
    {
        foreach (var (kind, data) in new[]
        {
            (BorderKind.All, "M3,3 H21 V21 H3 Z M12,3 V21 M3,12 H21"), (BorderKind.Outline, "M3,3 H21 V21 H3 Z"), (BorderKind.ThickOutline, "M3,3 H21 V21 H3 Z M4.5,4.5 H19.5 V19.5 H4.5 Z"),
            (BorderKind.Bottom, "M3,21 H21"), (BorderKind.Top, "M3,3 H21"), (BorderKind.Left, "M3,3 V21"), (BorderKind.Right, "M21,3 V21"), (BorderKind.TopAndBottom, "M3,3 H21 M3,21 H21"), (BorderKind.None, "M5,5 L19,19 M19,5 L5,19"),
        })
        {
            yield return Ui.Item("Border_" + kind, _vm.BorderCommand, kind, icon: Ui.Lines(data));
        }
        yield return null;
        yield return Ui.Item("Menu_MoreBorders", _vm.FormatCellsCommand);
    }

    private IEnumerable<Control?> SizeItems()
    {
        var vm = _vm;
        return
        [
            Ui.Item("Menu_AutoWidth", vm.AutoSizeCommand, "cols"), Ui.Item("Menu_ColWidth", vm.SizeCommand, "cols"), Ui.Item("Menu_AutoHeight", vm.AutoSizeCommand, "rows"), Ui.Item("Menu_RowHeight", vm.SizeCommand, "rows"), null,
            .. HideItems(),
        ];
    }

    private IEnumerable<Control?> HideItems()
    {
        var vm = _vm;
        return
        [
            Ui.Item("Menu_HideCols", vm.HideCommand, "hideCols"), Ui.Item("Menu_ShowCols", vm.HideCommand, "showCols"), Ui.Item("Menu_HideRows", vm.HideCommand, "hideRows"), Ui.Item("Menu_ShowRows", vm.HideCommand, "showRows"),
        ];
    }

    private WrapPanel Insert()
    {
        var vm = _vm;
        return Groups(
            Rows(
                Tool(Ui.Lines("M3.5,12.5 H20.5 V19.5 H3.5 Z M12,12.5 V19.5 M12,2.5 V9.5 M8.5,6 H15.5"), "Menu_InsertRows", vm.InsertRowsCommand, label: "Tool_RowAbove"),
                Tool(Ui.Lines("M12.5,3.5 H19.5 V20.5 H12.5 Z M12.5,12 H19.5 M2.5,12 H9.5 M6,8.5 V15.5"), "Menu_InsertCols", vm.InsertColsCommand, label: "Tool_ColLeft")),
            Row(
                Tool(Ui.Lines(TableIcon), "Tool_TableHint", vm.TableCommand, keys: "Ctrl+T", label: "Tool_Table", on: nameof(vm.IsInTable), big: true),
                Tool(Ui.Lines(FormIcon), "Tool_FormHint", vm.FormCommand, label: "Tool_Form", big: true),
                Rows(
                    Tool(Ui.Glyph(0xE721), "Tool_FormSearchHint", vm.FormSearchCommand, label: "Tool_FormSearch"),
                    Tool(Ui.Lines(RelationsIcon), "Tool_RelationsHint", vm.RelationsCommand, label: "Tool_Relations"))),
            Row(
                Rows(
                    Tool(Ui.Lines(QueryIcon), "Tool_QueryHint", vm.QueryCommand, label: "Tool_Query"),
                    Tool(Ui.Lines(SlicerIcon), "Tool_SlicerHint", vm.SlicerCommand, label: "Tool_Slicer")),
                Tool(Ui.Lines(PivotIcon), "Tool_PivotHint", vm.PivotCommand, label: "Tool_Pivot", on: nameof(vm.IsInPivot), big: true)),
            // A group of its own: with the largest letters a group is not to be wider than a small window.
            Row(
                Tool(Ui.Lines(ChartIcon), "Tool_ChartHint", vm.ChartCommand, keys: "Alt+F1", label: "Tool_Chart", big: true),
                Rows(
                    Tool(Ui.Lines(SparkIcon), "Tool_SparkHint", vm.SparkCommand, label: "Tool_Spark"),
                    Tool(Ui.Glyph(0xE8B9), "Tool_PictureHint", vm.AddPictureCommand, label: "Tool_Picture"))),
            // Below each other: on a laptop all of this tab is to fit in one row, with the labels of the small buttons.
            Rows(
                Row(
                    Tool(Ui.Lines(ShapeIcon), "Tool_ShapeHint", vm.ShapeCommand, label: "Tool_Shape"),
                    Menu(Ui.Lines(WordsIcon), "Tool_DrawHint", () =>
                    [
                        Ui.Item("Menu_Diagram", vm.DiagramCommand, icon: Ui.Lines(WordsIcon)), Ui.Item("Menu_Icon", vm.IconCommand, icon: Ui.Lines(HeartIcon)), null,
                        Ui.Item("Connect_Button", vm.ConnectCommand, icon: Ui.Lines(ConnectIcon)), Ui.Item("Joined_Button", vm.JoinShapesCommand, icon: Ui.Lines(TogetherIcon)), Ui.Item("Joined_TakeApart", vm.TakeApartCommand),
                    ], label: "Tool_Draw")),
                Tool(Ui.Glyph(0xE8FD), "Tool_PicturesHint", vm.PicturesCommand, label: "Tool_Pictures")),
            Row(
                Tool(Ui.Lines(NoteIcon), "Tool_NoteHint", vm.NoteCommand, keys: "Shift+F2", label: "Tool_Note", big: true),
                Rows(
                    Row(Tool(Ui.Glyph(0xE76B), "Tool_NoteBefore", vm.NextNoteCommand, -1), Tool(Ui.Glyph(0xE76C), "Tool_NoteNext", vm.NextNoteCommand, 1), Tool(Ui.Lines(BoxIcon), "Tool_BoxHint", vm.BoxesCommand, label: "Tool_Box")),
                    Tool(Ui.Glyph(0xE71B), "Tool_LinkHint", vm.LinkCommand, keys: "Ctrl+K", label: "Tool_Link"))));
    }

    private WrapPanel Formulas()
    {
        var vm = _vm;
        return Groups(
            Row(Tool(Ui.Letters("fx"), "Tool_Functions", vm.FunctionsCommand, keys: "Shift+F3", label: "Tool_Functions", big: true)),
            Rows(
                Row(Tool(Ui.Letters("Σ"), "Sum_SUM", vm.SumCommand, "SUM", "Alt+=", "Sum_SUM"), Tool(Ui.Letters("x̄"), "Sum_AVERAGE", vm.SumCommand, "AVERAGE", label: "Sum_AVERAGE")),
                Row(Tool(Ui.Letters("123"), "Sum_COUNT", vm.SumCommand, "COUNT", label: "Sum_COUNT"), Tool(Ui.Letters("↑"), "Sum_MAX", vm.SumCommand, "MAX", label: "Sum_MAX"), Tool(Ui.Letters("↓"), "Sum_MIN", vm.SumCommand, "MIN", label: "Sum_MIN"))),
            Row(
                Tool(Ui.Lines(TraceIcon), "Tool_TraceHint", vm.TraceCommand, label: "Tool_Trace", big: true),
                Rows(
                    Tool(Ui.Lines(StepsIcon), "Tool_StepsHint", vm.StepsCommand, label: "Tool_Steps"),
                    Menu(Ui.Lines(WhatIfIcon), "Tool_WhatIfHint", () =>
                    [
                        Ui.Item("Menu_Goal", vm.GoalCommand, icon: Ui.Lines(GoalIcon)), Ui.Item("Menu_Cases", vm.CasesCommand, icon: Ui.Lines(CasesIcon)),
                        Ui.Item("Menu_WhatIfTable", vm.WhatIfTableCommand, icon: Ui.Lines(WhatIfTableIcon)), null, Ui.Item("Menu_Forecast", vm.ForecastCommand, icon: Ui.Lines(ForecastIcon)),
                    ], label: "Tool_WhatIf"))),
            Rows(
                Tool(Ui.Lines(SuspectIcon), "Tool_SuspectsHint", vm.SuspectsCommand, keys: "F8", label: "Tool_Suspects"),
                Tool(Ui.Lines(FormulasIcon), "Tool_ShowFormulasHint", vm.ShowFormulasCommand, keys: "Ctrl+Shift+K", label: "Tool_ShowFormulas", on: nameof(vm.ShowsFormulas))),
            Rows(
                Tool(Ui.Lines(GatherIcon), "Tool_GatherHint", vm.GatherCommand, label: "Tool_Gather"),
                Tool(Ui.Lines(OthersIcon), "Tool_OthersHint", vm.OthersCommand, label: "Tool_Others")),
            // As many as there are, their names have to be short: with one more, none of them would have any on a laptop.
            Rows(
                Row(Tool(Ui.Glyph(0xE8EC), "Tool_NamesHint", vm.NamesCommand, keys: "Ctrl+F3", label: "Tool_Names"), Tool(Ui.Glyph(0xE73E), "Tool_CompareHint", vm.CompareCommand, label: "Tool_Compare")),
                Tool(Ui.Glyph(0xE72C), "Tool_Recalculate", vm.RecalculateCommand, keys: "F9", label: "Tool_Recalculate")));
    }

    private WrapPanel Data()
    {
        var vm = _vm;
        // The fullest tab: the labels are short enough for all of it to fit in one row on a laptop, with the full names in the hints.
        return Groups(
            Row(
                Tool(Ui.Glyph(0xE8CB), "Tool_SortPanel", vm.SortPanelCommand, label: "Sort_Title2", big: true),
                Rows(
                    Tool(Ui.Lines("M7,4 V20 M3.5,16.5 L7,20 L10.5,16.5 M14,6 H16.5 M14,11 H18.5 M14,16 H21"), "Tool_SortUp", vm.SortCommand, "up", label: "Tool_Ascending"),
                    Tool(Ui.Lines("M7,4 V20 M3.5,16.5 L7,20 L10.5,16.5 M14,6 H21 M14,11 H18.5 M14,16 H16.5"), "Tool_SortDown", vm.SortCommand, "down", label: "Tool_Descending"))),
            Row(
                Tool(Ui.Glyph(0xE71C), "Tool_Filter", vm.ToggleFilterCommand, keys: "Ctrl+Shift+L", label: "Tool_Filter", on: nameof(vm.IsFiltered), big: true),
                Rows(
                    Tool(Ui.Glyph(0xE894), "Tool_ShowAll", vm.ShowAllCommand, label: "Tool_AllRows"),
                    Tool(Ui.Glyph(0xE72C), "Tool_Refilter", vm.RefilterCommand, label: "Tool_Again"))),
            Row(
                Tool(Ui.Lines(TableIcon), "Tool_TableHint", vm.TableCommand, keys: "Ctrl+T", label: "Tool_Table", on: nameof(vm.IsInTable), big: true),
                Tool(Ui.Lines(RuleIcon), "Tool_RulesHint", vm.RulesCommand, label: "Tool_Rules", big: true),
                Tool(Ui.Lines(CheckIcon), "Tool_ChecksHint", vm.ChecksCommand, label: "Tool_Checks", big: true)),
            Row(
                Tool(Ui.Lines("M17,5 H6 L12,12 L6,19 H17"), "Tool_SummaryHint", vm.SummaryCommand, label: "Tool_Summary", big: true),
                Rows(
                    Tool(Ui.Lines("M4,5 H20 M4,9 H20 M9,14 H20 M4,14 H5.5 M4,19 H20"), "Tool_SubtotalHint", vm.SubtotalCommand, label: "Tool_Subtotal"),
                    Menu(Ui.Lines("M9,6 H21 M13,11 H21 M13,16 H21 M9,20.5 H21 M2.5,3.5 H7 V8 H2.5 Z M4.75,8 V18 H9"), "Tool_GroupHint", GroupItems, label: "Tool_Group"))),
            Rows(
                Tool(Ui.Lines("M4,4 H15 V9 H4 Z M9,14 H20 V19 H9 Z M4,14 H6 M4,19 H6"), "Tool_RepeatsHint", vm.RepeatsCommand, label: "Tool_Repeats"),
                Tool(Ui.Lines("M12,3.5 V20.5 M9,12 H3 M5.5,9.5 L3,12 L5.5,14.5 M15,12 H21 M18.5,9.5 L21,12 L18.5,14.5"), "Tool_SplitHint", vm.SplitCommand, label: "Tool_Split")),
            Rows(
                Tool(Ui.Lines("M12,3 V14 M7.5,9.5 L12,14 L16.5,9.5 M4,14 V20 H20 V14"), "Tool_ImportHint", vm.ImportCommand, label: "Tool_Import"),
                Menu(Ui.Lines("M4,4 H20 V9 H4 Z M12,12 V21 M8.5,17.5 L12,21 L15.5,17.5"), "Tool_FillCellsHint", () =>
                [
                    Ui.Item("Tool_FillDown", vm.FillDownCommand, keys: "Ctrl+D"), Ui.Item("Tool_FillRight", vm.FillRightCommand, keys: "Ctrl+R"), null,
                    Ui.Item("Tool_GoOnDown", vm.GoOnCommand, "down"), Ui.Item("Tool_GoOnRight", vm.GoOnCommand, "right"), null,
                    Ui.Item("Tool_GoOnWeekdays", vm.GoOnCommand, "weekdays"), Ui.Item("Tool_GoOnMonths", vm.GoOnCommand, "months"), Ui.Item("Tool_GoOnYears", vm.GoOnCommand, "years"), null,
                    Ui.Item("Tool_Flash", vm.FlashCommand, keys: "Ctrl+E"), Ui.Item("Tool_FlashPanel", vm.FlashPanelCommand), Ui.Item("Tool_OwnLists", vm.OwnListsCommand),
                ], label: "Tool_FillCells")),
            Rows(
                Tool(Ui.Glyph(0xE721), "Tool_Find", vm.FindCommand, keys: "Ctrl+F", label: "Tool_Find"),
                Tool(Ui.Lines("M4,8 H18 M14.5,4.5 L18,8 L14.5,11.5 M20,16 H6 M9.5,12.5 L6,16 L9.5,19.5"), "Tool_Replace", vm.ReplaceCommand, keys: "Ctrl+H", label: "Tool_Replace")));
    }

    private IEnumerable<Control?> GroupItems() =>
    [
        Ui.Item("Group_Rows", _vm.GroupCommand, "rows", "Alt+Shift+→"), Ui.Item("Group_Cols", _vm.GroupCommand, "cols"), Ui.Item("Group_Remove", _vm.UngroupCommand, keys: "Alt+Shift+←"), null,
        Ui.Item("Group_Fold", _vm.FoldCommand, true), Ui.Item("Group_Unfold", _vm.FoldCommand, false), null,
        Ui.Item("Group_FoldAll", _vm.FoldAllCommand, true), Ui.Item("Group_UnfoldAll", _vm.FoldAllCommand, false),
    ];

    private WrapPanel View()
    {
        var vm = _vm;
        return Groups(
            Rows(
                Menu(Ui.Lines("M3.5,3.5 H20.5 V20.5 H3.5 Z M3.5,9 H20.5 M9,3.5 V20.5 M3.5,3.5 L9,9 M9,3.5 L3.5,9"), "Tool_Freeze", () =>
                [
                    Ui.Item("Freeze_Row", vm.FreezeCommand, "row"), Ui.Item("Freeze_Col", vm.FreezeCommand, "col"), Ui.Item("Freeze_AtCell", vm.FreezeCommand, "here"), null, Ui.Item("Freeze_None", vm.FreezeCommand, "none"),
                ], label: "Tool_Freeze"),
                Menu(Ui.Lines("M3.5,3.5 H20.5 V20.5 H3.5 Z M3.5,10.5 H20.5 M3.5,13.5 H20.5"), "Tool_CutHint", CutItems, label: "Tool_CutWindow")),
            Rows(
                Tool(Ui.Lines(Grids), "Tool_GridLines", vm.GridLinesCommand, label: "Tool_GridLines", on: nameof(vm.HasGridLines)),
                Menu(Ui.Glyph(0xED1A), "Tool_Hide", HideItems, label: "Tool_Hide")),
            Rows(
                Tool(Ui.Lines(TogetherIcon), "Tool_TogetherHint", vm.TogetherCommand, label: "Tool_Together", on: nameof(vm.IsTogether)),
                Tool(Ui.Glyph(0xE740), "Tool_FullScreenHint", vm.Shell.FullScreenCommand, keys: "F11", label: "Tool_FullScreen")),
            Row(
                Menu(Ui.Glyph(0xE72E), "Tool_ProtectHint", ProtectItems, label: "Tool_Protect", big: true),
                Tool(Ui.Lines(SpellingIcon), "Tool_SpellingHint", vm.SpellingCommand, keys: "F7", label: "Tool_Spelling", big: true)),
            Row(
                Rows(
                    Tool(Ui.Glyph(0xE8A3), "Tool_ZoomIn", vm.ZoomCommand, 1, label: "Tool_ZoomIn"),
                    Tool(Ui.Glyph(0xE71F), "Tool_ZoomOut", vm.ZoomCommand, -1, label: "Tool_ZoomOut")),
                Tool(Ui.Letters("100%"), "Tool_ZoomNormal", vm.ZoomCommand, 0, "Ctrl+0", "Tool_ZoomNormal", big: true)),
            Row(
                Tool(Ui.Glyph(0xE749), "Tool_Print", vm.Shell.PrintCommand, keys: "Ctrl+P", label: "Tool_Print", big: true),
                Rows(
                    Tool(Ui.Lines("M4,4 H20 V20 H4 Z M8,8 H16 V16 H8 Z"), "Tool_SetPrintArea", vm.PrintAreaCommand, true, label: "Tool_PrintAreaShort"),
                    Tool(Ui.Glyph(0xE711), "Tool_ClearPrintArea", vm.PrintAreaCommand, false, label: "Tool_PrintAllShort")),
                Rows(
                    Menu(Ui.Lines("M5,3 V9 H19 V3 M5,21 V15 H19 V21 M2.5,12 H5.5 M9,12 H11 M13,12 H15 M18.5,12 H21.5"), "Tool_Breaks", () =>
                    [
                        Ui.Item("Tool_BreaksView", vm.LookAtCommand, ViewKind.Breaks, on: vm.ShowsBreaks, icon: Ui.Lines(BreaksIcon)), Ui.Item("Breaks_Open", vm.BreaksCommand), Ui.Item("Tool_ShowPages", vm.ShowPagesCommand, on: vm.ShowsPages), null,
                        Ui.Item("Break_Row", vm.BreakCommand, "row"), Ui.Item("Break_Col", vm.BreakCommand, "col"), Ui.Item("Break_None", vm.BreakCommand, "none"), Ui.Item("Break_Clear", vm.BreakCommand, "clear"),
                    ], label: "Tool_Breaks"),
                    Tool(Ui.Lines(PaperIcon), "Tool_PaperViewHint", vm.LookAtCommand, ViewKind.Pages, label: "Tool_PaperView", on: nameof(vm.ShowsPaper)))));
    }

    /// <summary>Two sheets of paper below each other, and the line between them with an arrow in both directions.</summary>
    private const string BreaksIcon = "M5,2.5 V8 H19 V2.5 M5,21.5 V16 H19 V21.5 M2.5,12 H9 M15,12 H21.5 M12,9.5 V14.5 M10.2,11 L12,9.3 L13.8,11 M10.2,13 L12,14.7 L13.8,13";

    /// <summary>A sheet of paper with a header, some lines and a footer.</summary>
    private const string PaperIcon = "M5,2.5 H19 V21.5 H5 Z M9.5,5 H14.5 M8,9 H16 M8,12 H16 M8,15 H16 M11,19 H13";

    private IEnumerable<Control?> CutItems()
    {
        var cut = _vm.Sheet.Cut;
        yield return Ui.Item("Cut_Rows", _vm.CutWindowCommand, "rows", on: cut is { Down: > 0, Across: 0 });
        yield return Ui.Item("Cut_Cols", _vm.CutWindowCommand, "cols", on: cut is { Down: 0, Across: > 0 });
        yield return Ui.Item("Cut_Both", _vm.CutWindowCommand, "both", on: cut is { Down: > 0, Across: > 0 });
        yield return null;
        if (cut is { Down: > 0 })
        {
            yield return Ui.Item("Cut_Up", _vm.CutWindowCommand, "up", icon: Ui.Glyph(0xE74A));
            yield return Ui.Item("Cut_Down", _vm.CutWindowCommand, "down", icon: Ui.Glyph(0xE74B));
        }
        if (cut is { Across: > 0 })
        {
            yield return Ui.Item("Cut_Left", _vm.CutWindowCommand, "left", icon: Ui.Glyph(0xE72B));
            yield return Ui.Item("Cut_Right", _vm.CutWindowCommand, "right", icon: Ui.Glyph(0xE72A));
        }
        yield return Ui.Item("Cut_NoneHint", _vm.CutWindowCommand, "none", icon: Ui.Glyph(0xE711));
    }

    /// <summary>What can be done with a break between two pages.</summary>
    public static ContextMenu BreakMenu(WorkbookViewModel vm, bool rows, int line)
    {
        RelayCommand.MadeFor(vm.Shell);
        var menu = new ContextMenu();
        Fill(menu,
        [
            Ui.Item(rows ? "Breaks_Up" : "Breaks_Left", new RelayCommand(() => vm.MoveBreak(rows, line, vm.NextLine(rows, line, -1))), icon: Ui.Glyph(rows ? 0xE74A : 0xE72B)),
            Ui.Item(rows ? "Breaks_Down" : "Breaks_Right", new RelayCommand(() => vm.MoveBreak(rows, line, vm.NextLine(rows, line, 1))), icon: Ui.Glyph(rows ? 0xE74B : 0xE72A)),
            Ui.Item("Breaks_Drop", new RelayCommand(() => vm.DropBreak(rows, line), () => vm.PagesNow(vm.Sheet) is { } edges && (rows ? edges.SetRows : edges.SetCols).Contains(line)), icon: Ui.Glyph(0xE74D)), null,
            Ui.Item("Breaks_Open", vm.BreaksCommand),
        ]);
        return menu;
    }

    private IEnumerable<Control?> ProtectItems() =>
    [
        Ui.Item(_vm.IsProtected ? "Menu_Unprotect" : "Menu_Protect", _vm.ProtectCommand, icon: Ui.Glyph(_vm.IsProtected ? 0xE785 : 0xE72E)),
        Ui.Item("Menu_OpenCells", _vm.OpenCellsCommand, on: _vm.AreCellsOpen), null,
        Ui.Item(_vm.Book.IsStructureLocked ? "Menu_UnprotectBook" : "Menu_ProtectBook", _vm.ProtectBookCommand), null,
        Ui.Item("Menu_FilePassword", _vm.Shell.PasswordCommand),
    ];

    private WrapPanel Macros()
    {
        var vm = _vm;
        return Groups(
            Row(
                Tool(new Symbol { Glyph = char.ConvertFromUtf32(0xE7C8), Foreground = new SolidColorBrush(Color.FromRgb(0xE0, 0x3A, 0x3A)) }, "Tool_RecordHint", vm.RecordCommand, label: "Tool_Record", on: nameof(vm.IsRecording), big: true),
                Tool(Ui.Glyph(0xE71A), "Tool_StopHint", vm.StopRecordingCommand, label: "Record_Stop", big: true)),
            Row(
                Menu(Ui.Glyph(0xE768), "Tool_PlayHint", () => Recordings(vm.PlayCommand), label: "Record_Play", big: true),
                Tool(Ui.Glyph(0xE8FD), "Tool_RecordingsHint", vm.RecordingsCommand, label: "Tool_Recordings", big: true)),
            Row(Tool(Ui.Glyph(0xE943), "Tool_MacroHint", vm.NewMacroCommand, label: "Tool_Macro", big: true)),
            Row(Menu(Ui.Lines("M3,7.5 H21 V16.5 H3 Z M8,12 H16"), "Tool_ButtonHint", () => Recordings(vm.LayButtonCommand), label: "Tool_Button", big: true)),
            Row(Tool(Ui.Lines("M5,3 H14 L19,8 V21 H5 Z M14,3 V8 H19 M9,12 L7,14.5 L9,17 M15,12 L17,14.5 L15,17"), "Tool_VbaHint", vm.VbaCommand, label: "Tool_Vba", big: true)));
    }

    /// <summary>The recordings to choose from.</summary>
    private IEnumerable<Control?> Recordings(ICommand command)
    {
        const int Most = 25;
        var all = _vm.Book.Recordings.Where(r => r.Digest is not null).ToList();
        foreach (var r in all.Take(Most))
        {
            yield return Ui.Said(r.Name, command, r);
        }
        if (all.Count == 0)
        {
            var none = Ui.Item("Record_None", _vm.RecordingsCommand);
            none.IsEnabled = false;
            yield return none;
        }
        yield return null;
        yield return all.Count > Most ? Ui.Item("Record_More", _vm.RecordingsCommand) : Ui.Item("Record_New", _vm.RecordCommand);
    }

    // ---- Menus opened with the right button ----

    /// <summary>What can be done about a word that looks wrong: what it may have been meant to be comes first.</summary>
    /// <param name="vm">The workbook.</param>
    /// <param name="word">The word.</param>
    /// <param name="replace">Writes something else in its place.</param>
    internal static IEnumerable<Control?> WordItems(WorkbookViewModel vm, string word, Action<string> replace)
    {
        RelayCommand.MadeFor(vm.Shell);
        var suggestions = vm.SuggestionsFor(word);
        foreach (var s in suggestions ?? [])
        {
            var item = Ui.Said(Loc.F("Words_FixTo", s), new RelayCommand(() => replace(s)));
            item.FontWeight = FontWeights.Bold;
            item.Icon = s == suggestions![0] ? Ui.Lines(SpellingIcon) : null;
            yield return item;
        }
        if (suggestions is null or { Count: 0 })
        {
            var none = Ui.Said(Loc.F(suggestions is null ? "Words_Busy" : "Words_None", word), vm.SpellingCommand);
            none.IsEnabled = false;
            yield return none;
        }
        yield return Ui.Said(Loc.F("Words_Keep", word), new RelayCommand(() => vm.KeepWord(word)));
        yield return Ui.Item("Words_Options", vm.SpellingOptionsCommand);
    }

    /// <param name="vm">The workbook.</param>
    /// <param name="word">A word of a cell that looks wrong and is meant.</param>
    public static ContextMenu CellMenu(WorkbookViewModel vm, WordSpot? word = null)
    {
        var a = vm.Place.Area;
        var menu = new ContextMenu();
        var items = new List<Control?>
        {
            Ui.Item("Tool_Cut", vm.CutCommand, keys: "Ctrl+X", icon: Ui.Glyph(0xE8C6)), Ui.Item("Tool_Copy", vm.CopyCommand, keys: "Ctrl+C", icon: Ui.Glyph(0xE8C8)),
            Ui.Item("Tool_Paste", vm.PasteCommand, keys: "Ctrl+V", icon: Ui.Glyph(0xE77F)), Ui.Item("Paste_Values", vm.PasteValuesCommand, keys: "Ctrl+Shift+V"), Ui.Item("Paste_More", vm.PastePanelCommand), null,
        };
        if (vm.ShownAs == ViewKind.Breaks)
        {
            // That is what one is here for.
            items.InsertRange(0, [Ui.Item("Break_Row", vm.BreakCommand, "row"), Ui.Item("Break_Col", vm.BreakCommand, "col"), Ui.Item("Break_None", vm.BreakCommand, "none"), Ui.Item("Breaks_Open", vm.BreaksCommand), null]);
        }
        if (vm.CanPasteChart)
        {
            items.Insert(items.Count - 3, Ui.Item("Paste_AsPicture", vm.PastePictureCommand));
        }
        if (vm.HasChoices)
        {
            items.InsertRange(0, [Ui.Item("Menu_Choose", vm.ChooseCommand, keys: "Alt+↓", icon: Ui.Lines(CheckIcon)), null]);
        }
        if (vm.ActiveSuspect is not null)
        {
            items.InsertRange(0, [Ui.Item("Menu_Suspect", vm.SuspectsCommand, keys: "F8", icon: Ui.Lines(SuspectIcon)), Ui.Item("Menu_Quiet", vm.QuietCommand), null]);
        }
        if (word is not null)
        {
            var sheet = vm.Sheet;
            items.InsertRange(0, [.. WordItems(vm, word.Word, with => vm.PutRight(sheet, word, with)), null]);
        }
        if (vm.CorrectionAt(word?.At ?? vm.Place.Active) is { } corrected)
        {
            // What the program has done by itself can be had back, also when other things have been typed since.
            RelayCommand.MadeFor(vm.Shell);
            items.InsertRange(0, [Ui.Said(Loc.F("Words_TakeBack", string.Join(", ", corrected.Changes.Take(3).Select(c => c.From))), new RelayCommand(() => vm.TakeBack(corrected))), null]);
        }
        if (vm.IsInPivot)
        {
            // Its cells are worked out: these are what can be done with it.
            if (vm.PivotFoldAt(vm.Place.Active.Row, vm.Place.Active.Col) is { } group)
            {
                items.AddRange([Ui.Item(group.Folded ? "Menu_PivotUnfold" : "Menu_PivotFold", vm.PivotFoldCommand, icon: Ui.Glyph(group.Folded ? 0xE710 : 0xE738)), Ui.Item("Menu_PivotFoldAll", vm.PivotFoldCommand, "all"), Ui.Item("Menu_PivotUnfoldAll", vm.PivotFoldCommand, "none"), null]);
            }
            items.AddRange([Ui.Item("Menu_PivotRefresh", vm.PivotRefreshCommand, icon: Ui.Glyph(0xE72C)), Ui.Item("Menu_Pivot", vm.PivotCommand, icon: Ui.Lines(PivotIcon)), Ui.Item("Menu_PivotGroups", vm.PivotGroupsCommand), Ui.Item("Menu_PivotFields", vm.PivotFieldsCommand), Ui.Item("Menu_PivotChoose", vm.PivotChooseCommand, icon: Ui.Glyph(0xE71C)), Ui.Item("Menu_PivotChart", vm.PivotChartCommand, icon: Ui.Lines(ChartIcon)), Ui.Item("Menu_Slicer", vm.SlicerCommand, icon: Ui.Lines(SlicerIcon)), Ui.Item("Menu_PivotDelete", vm.PivotDeleteCommand, icon: Ui.Glyph(0xE74D)), null]);
        }
        if (vm.AreTableRows)
        {
            items.Add(Ui.Item("Menu_TableAbove", vm.TableRowsCommand, "above", icon: Ui.Lines(TableIcon)));
            if (a.Row2 == vm.CurrentTable!.DataArea.Row2)
            {
                items.Add(Ui.Item("Menu_TableBelow", vm.TableRowsCommand, "below"));
            }
            items.Add(Ui.Item("Menu_TableDelete", vm.TableRowsCommand, "delete"));
            items.AddRange([null, Ui.Item("Menu_Form", vm.FormCommand, icon: Ui.Lines(FormIcon)), Ui.Item("Menu_FormSearch", vm.FormSearchCommand, icon: Ui.Glyph(0xE721)), Ui.Item("Menu_Relations", vm.RelationsCommand, icon: Ui.Lines(RelationsIcon)), Ui.Item("Menu_Query", vm.QueryCommand, icon: Ui.Lines(QueryIcon)), Ui.Item("Menu_Slicer", vm.SlicerCommand, icon: Ui.Lines(SlicerIcon))]);
        }
        else if (!a.IsWholeCols)
        {
            items.AddRange([Ui.Item("Menu_InsertRows", vm.InsertRowsCommand), Ui.Item("Menu_DeleteRows", vm.DeleteRowsCommand)]);
        }
        if (!a.IsWholeRows)
        {
            items.AddRange([Ui.Item("Menu_InsertCols", vm.InsertColsCommand), Ui.Item("Menu_DeleteCols", vm.DeleteColsCommand)]);
        }
        if (!a.IsWholeRows && !a.IsWholeCols)
        {
            var cells = new MenuItem();
            cells.SetBinding(HeaderedItemsControl.HeaderProperty, Ui.Text("Menu_Cells"));
            foreach (var i in (MenuItem[])[Ui.Item("Menu_CellsDown", vm.InsertCellsCommand, true), Ui.Item("Menu_CellsRight", vm.InsertCellsCommand, false), Ui.Item("Menu_CellsUp", vm.DeleteCellsCommand, true), Ui.Item("Menu_CellsLeft", vm.DeleteCellsCommand, false)])
            {
                cells.Items.Add(i);
            }
            items.Add(cells);
        }
        items.AddRange([Ui.Item("Menu_ClearContents", vm.ClearCommand, keys: "Delete"), null]);
        if (!a.IsWholeRows && !a.IsWholeCols)
        {
            if (vm.CurrentLink is not null)
            {
                items.Add(Ui.Item("Menu_OpenLink", vm.OpenLinkCommand, icon: Ui.Glyph(0xE71B)));
            }
            items.Add(Ui.Item(vm.CurrentLink is null ? "Menu_AddLink" : "Menu_ChangeLink", vm.LinkCommand, keys: "Ctrl+K", icon: vm.CurrentLink is null ? Ui.Glyph(0xE71B) : null));
            items.Add(Ui.Item(vm.CurrentNote is null ? "Menu_AddNote" : "Menu_ShowNote", vm.NoteCommand, keys: "Shift+F2", icon: Ui.Lines(NoteIcon)));
            if (vm.CurrentNote is not null)
            {
                items.Add(Ui.Item("Menu_DeleteNote", vm.DeleteNoteCommand));
            }
            items.Add(null);
            if (Matrix.Sheets.Editing.Editor.FormulaOf(vm.Sheet, vm.Place.Active) is not null)
            {
                items.AddRange([Ui.Item("Menu_Trace", vm.TraceCommand, icon: Ui.Lines(TraceIcon)), Ui.Item("Menu_Steps", vm.StepsCommand, icon: Ui.Lines(StepsIcon)), null]);
            }
        }
        if (a.IsWholeRows && !a.IsWholeCols)
        {
            items.AddRange([Ui.Item("Menu_RowHeight", vm.SizeCommand, "rows"), Ui.Item("Menu_AutoHeight", vm.AutoSizeCommand, "rows"), Ui.Item("Menu_HideRows", vm.HideCommand, "hideRows"), Ui.Item("Menu_ShowRows", vm.HideCommand, "showRows"), null, Ui.Item("Group_Rows", vm.GroupCommand, "rows", "Alt+Shift+→")]);
            if (vm.Sheet.RowOutline.Depth > 0)
            {
                items.Add(Ui.Item("Group_Remove", vm.UngroupCommand, "rows", "Alt+Shift+←"));
            }
        }
        else if (a.IsWholeCols)
        {
            items.AddRange([Ui.Item("Menu_ColWidth", vm.SizeCommand, "cols"), Ui.Item("Menu_AutoWidth", vm.AutoSizeCommand, "cols"), Ui.Item("Menu_HideCols", vm.HideCommand, "hideCols"), Ui.Item("Menu_ShowCols", vm.HideCommand, "showCols"), null, Ui.Item("Group_Cols", vm.GroupCommand, "cols", "Alt+Shift+→")]);
            if (vm.Sheet.ColumnOutline.Depth > 0)
            {
                items.Add(Ui.Item("Group_Remove", vm.UngroupCommand, "cols", "Alt+Shift+←"));
            }
        }
        else
        {
            items.AddRange([Ui.Item("Tool_SortUp", vm.SortCommand, "up"), Ui.Item("Tool_SortDown", vm.SortCommand, "down"), Ui.Item("Tool_Filter", vm.ToggleFilterCommand, on: vm.IsFiltered)]);
        }
        if (vm.HasSparks)
        {
            items.AddRange([null, Ui.Item("Menu_Spark", vm.SparkCommand, icon: Ui.Lines(SparkIcon)), Ui.Item("Menu_DeleteSpark", vm.DeleteSparkCommand)]);
        }
        if (vm.PicturesOf(vm.Sheet).Count > 0)
        {
            // Without a mouse this is how one gets to them.
            items.AddRange([null, Ui.Item("Tool_Pictures", vm.PicturesCommand)]);
        }
        items.AddRange([null, Ui.Item("Menu_FormatCells", vm.FormatCellsCommand, keys: "Ctrl+1"), Ui.Item("Menu_Styles", vm.StylesCommand), Ui.Item("Menu_Letters", vm.LettersCommand), Ui.Item("Menu_Rules", vm.RulesCommand), Ui.Item("Menu_Checks", vm.ChecksCommand), vm.IsInPivot ? null : Ui.Item(vm.IsInTable ? "Menu_Table" : "Menu_MakeTable", vm.TableCommand, keys: "Ctrl+T")]);
        Fill(menu, items);
        return menu;
    }

    public static ContextMenu PictureMenu(WorkbookViewModel vm)
    {
        var menu = new ContextMenu();
        var isChart = vm.ChosenPicture is { Chart: not null };
        if (vm.ChosenPicture is { IsButton: true })
        {
            Fill(menu,
            [
                Ui.Item("Button_Press", vm.PressButtonCommand, "once", "Enter", icon: Ui.Glyph(0xE768)), Ui.Item("Button_Steps", vm.ButtonStepsCommand, icon: Ui.Glyph(0xE8FD)), null,
                Ui.Item("Picture_Larger", vm.SizePictureCommand, 1, "+"), Ui.Item("Picture_Smaller", vm.SizePictureCommand, -1, "−"), Ui.Item("Button_Place", vm.PicturesCommand, keys: "F2"), null,
                Ui.Item("Button_Delete", vm.DeletePictureCommand, keys: "Delete", icon: Ui.Glyph(0xE74D)),
            ]);
            return menu;
        }
        if (vm.ChosenPicture is { Slicer: { } slicer })
        {
            Fill(menu,
            [
                Ui.Item("Slicer_Clear", vm.ClearSlicerCommand, icon: Ui.Glyph(0xE71C)), Ui.Item("Menu_SlicerSet", vm.SlicerCommand, keys: "Enter", icon: Ui.Glyph(0xE713)), null,
                Ui.Item("Picture_Larger", vm.SizePictureCommand, 1, "+"), Ui.Item("Picture_Smaller", vm.SizePictureCommand, -1, "−"), null,
                Ui.Item(slicer.Slicer.IsTimeline ? "Slicer_DeleteTime" : "Slicer_Delete", vm.DeletePictureCommand, keys: "Delete", icon: Ui.Glyph(0xE74D)),
            ]);
            return menu;
        }
        if (vm.ChosenPicture is { IsShape: true } shape)
        {
            var order = new MenuItem();
            order.SetBinding(HeaderedItemsControl.HeaderProperty, Ui.Text("Shape_Order"));
            foreach (var way in Enum.GetValues<LayerMove>())
            {
                order.Items.Add(Ui.Item("Shape_Order" + way, vm.OrderCommand, way.ToString()));
            }
            Fill(menu,
            [
                Ui.Item(shape.IsDiagram ? "Diagram_Menu" : "Shape_Change", vm.ShapeCommand, keys: "Enter", icon: Ui.Glyph(0xE70F)), .. shape.IsDiagram ? (Control?[])[Ui.Item("Diagram_Look", vm.ShapeLookCommand)] : [], .. shape.Drawing.Link is null ? (Control?[])[] : [Ui.Item("Menu_OpenLink", vm.OpenShapeLinkCommand, icon: Ui.Glyph(0xE71B))], null,
                Ui.Item("Tool_Cut", vm.CopyPictureCommand, true, "Ctrl+X", icon: Ui.Glyph(0xE8C6)), Ui.Item("Tool_Copy", vm.CopyPictureCommand, false, "Ctrl+C", icon: Ui.Glyph(0xE8C8)), Ui.Item("Tool_Paste", vm.PasteCommand, keys: "Ctrl+V", icon: Ui.Glyph(0xE77F)), null,
                .. shape.Shape!.Part.IsLine ? (Control?[])[] : [Ui.Item("Connect_Menu", vm.ConnectCommand, icon: Ui.Lines("M4,20 L20,4 M12.5,4 H20 V11.5")), Ui.Item("Shape_TurnRight", vm.TurnCommand, 90.0), Ui.Item("Shape_TurnLeft", vm.TurnCommand, -90.0)], order, Ui.Item("Joined_Menu", vm.JoinShapesCommand),
                .. shape.Shape!.Part.Children is null ? (Control?[])[] : [Ui.Item("Joined_TakeApart", vm.TakeApartCommand)], null,
                Ui.Item("Picture_Larger", vm.SizePictureCommand, 1, "+"), Ui.Item("Picture_Smaller", vm.SizePictureCommand, -1, "−"), Ui.Item("Picture_Describe", vm.PicturesCommand), null,
                Ui.Item("Shape_Delete", vm.DeletePictureCommand, keys: "Delete", icon: Ui.Glyph(0xE74D)),
            ]);
            return menu;
        }
        Fill(menu,
        [
            .. vm.ChosenPicture is { Chart.Levers.Count: > 0 } ? (Control?[])[Ui.Item("Menu_PivotChoose", vm.PivotChooseCommand, keys: "Alt+↓", icon: Ui.Glyph(0xE71C))] : [],
            .. isChart ? (Control?[])
            [
                Ui.Item("Chart_Change", vm.EditChartCommand, keys: "F2", icon: Ui.Glyph(0xE70F)), Ui.Item("Chart_Enlarge", vm.EnlargeCommand, keys: "Enter", icon: Ui.Glyph(0xE8A3)), null,
                Ui.Item("Chart_Save", vm.SaveChartCommand, icon: Ui.Glyph(0xE74E)), null,
                Ui.Item("Tool_Cut", vm.CopyPictureCommand, true, "Ctrl+X", icon: Ui.Glyph(0xE8C6)), Ui.Item("Tool_Copy", vm.CopyPictureCommand, false, "Ctrl+C", icon: Ui.Glyph(0xE8C8)), Ui.Item("Tool_Paste", vm.PasteCommand, keys: "Ctrl+V", icon: Ui.Glyph(0xE77F)), null,
            ] : vm.ChosenPicture is { IsSmartArt: true } ? [Ui.Item("Diagram_ForeignTitle", vm.DiagramCommand, keys: "Enter", icon: Ui.Glyph(0xE946)), null]
                : [Ui.Item("Tool_Cut", vm.CopyPictureCommand, true, "Ctrl+X", icon: Ui.Glyph(0xE8C6)), Ui.Item("Tool_Copy", vm.CopyPictureCommand, false, "Ctrl+C", icon: Ui.Glyph(0xE8C8)), Ui.Item("Joined_Menu", vm.JoinShapesCommand), null],
            Ui.Item("Picture_Larger", vm.SizePictureCommand, 1, "+"), Ui.Item("Picture_Smaller", vm.SizePictureCommand, -1, "−"), Ui.Item("Picture_Describe", vm.PicturesCommand, keys: isChart ? null : "Enter"), null,
            Ui.Item("Picture_Delete", vm.DeletePictureCommand, keys: "Delete", icon: Ui.Glyph(0xE74D)),
        ]);
        return menu;
    }

    public static ContextMenu SheetMenu(WorkbookViewModel vm)
    {
        var menu = new ContextMenu();
        var items = new List<Control?>
        {
            Ui.Item("Menu_AddSheet", vm.AddSheetCommand), Ui.Item("Menu_RenameSheet", vm.SheetCommand, "rename"), Ui.Item("Menu_CopySheet", vm.SheetCommand, "copy"), Ui.Item("Menu_DeleteSheet", vm.SheetCommand, "delete"), null,
            vm.IsTogether ? Ui.Item("Menu_Apart", vm.ApartCommand, keys: "Esc", icon: Ui.Glyph(0xE711)) : Ui.Item("Menu_Together", vm.TogetherCommand, icon: Ui.Lines(TogetherIcon)), Ui.Item("Menu_Gather", vm.GatherCommand, icon: Ui.Lines(GatherIcon)), null,
            Ui.Item("Menu_SheetLeft", vm.SheetCommand, "left"), Ui.Item("Menu_SheetRight", vm.SheetCommand, "right"), Ui.Item("Menu_HideSheet", vm.SheetCommand, "hide"), null,
            Ui.Item(vm.IsProtected ? "Menu_Unprotect" : "Menu_Protect", vm.ProtectCommand, icon: Ui.Glyph(vm.IsProtected ? 0xE785 : 0xE72E)),
        };
        if (vm.HiddenSheets is { Count: > 0 } hidden)
        {
            var show = new MenuItem();
            show.SetBinding(HeaderedItemsControl.HeaderProperty, Ui.Text("Menu_ShowSheet"));
            foreach (var s in hidden)
            {
                show.Items.Add(Ui.Said(s.Name, new RelayCommand(() => vm.Unhide(s))));
            }
            items.Add(show);
        }
        Fill(menu, items);
        return menu;
    }
}
