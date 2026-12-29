// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Matrix.Shell.Views;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI.Grid;

namespace Matrix.Sheets.UI;

/// <summary>What Enter does in a field, where that is something else than what the panel is for: a field with a button of its own under it presses that one.</summary>
public static class OnEnter
{
    public static readonly DependencyProperty CommandProperty = DependencyProperty.RegisterAttached("Command", typeof(ICommand), typeof(OnEnter));

    public static ICommand? GetCommand(DependencyObject field) => (ICommand?)field.GetValue(CommandProperty);

    public static void SetCommand(DependencyObject field, ICommand? value) => field.SetValue(CommandProperty, value);
}

/// <summary>The colours to choose from, as a part of a panel or of a popup.</summary>
public sealed class PaletteBox : ContentControl
{
    public static readonly DependencyProperty CommandProperty = DependencyProperty.Register(nameof(Command), typeof(ICommand), typeof(PaletteBox), new PropertyMetadata(null, (d, _) => ((PaletteBox)d).Build()));

    public PaletteBox() => Focusable = false;

    public ICommand? Command { get => (ICommand?)GetValue(CommandProperty); set => SetValue(CommandProperty, value); }

    /// <summary>Key of the text that says what gets the colour, for who hears the colours only: "Filling: red". Where a panel has several of these boxes, each has one.</summary>
    public string ForKey
    {
        get;
        set
        {
            field = value;
            Build();
        }
    } = "";

    /// <summary>Key of the text for "no colour".</summary>
    public string NoneKey
    {
        get;
        set
        {
            field = value;
            Build();
        }
    } = "";

    private void Build() => Content = Command is { } c && NoneKey.Length > 0 ? new Viewbox { StretchDirection = StretchDirection.DownOnly, Child = Ui.Palette(c, NoneKey, keys: true, ForKey) } : null;
}

/// <summary>A workbook on the screen: toolbar, bar with the content of the cell, sheet, panel, tabs.</summary>
public partial class WorkbookView : UserControl
{
    private const double Narrow = 820;
    private const double Low = 520;

    /// <summary>The largest letters in a small window: tabs, content, sheets and scroll bar together would leave no row to be seen.</summary>
    private const double Tiny = 240;

    private readonly WorkbookViewModel _vm;
    private readonly Ribbon _ribbon;
    private readonly KeyWalk _barWalk;
    private readonly KeyWalk _bottomWalk;
    private bool _scrolling;

    public WorkbookView(WorkbookViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;
        RibbonHost.Content = _ribbon = new Ribbon(vm);
        SheetGrid.ViewModel = vm;
        SheetGrid.Editor.UseBar(Bar);
        Over.Children.Add(SheetGrid.Editor.Pick);
        _barWalk = new KeyWalk(BarRow, FocusSheet);
        _bottomWalk = new KeyWalk(BottomRow, FocusSheet);
        ShowContent();

        vm.PlaceChanged += ShowContent;
        vm.ContentChanged += ShowContent;
        vm.ContentChanged += ShowSheetChart;
        vm.SheetSwitched += () =>
        {
            ShowSheetChart();
            Arrange();
        };
        ShowSheetChart();
        SheetChart.KeyDown += (_, e) =>
        {
            if (e.Key is Key.PageUp or Key.PageDown && Keyboard.Modifiers == ModifierKeys.Control)
            {
                vm.NextSheet(e.Key == Key.PageDown ? 1 : -1);
                FocusSheet();
                e.Handled = true;
            }
            else if (e.SystemKey == Key.Down && Keyboard.Modifiers == ModifierKeys.Alt)
            {
                e.Handled = SheetLevers.Press();
            }
        };
        vm.PlaceChanged += SheetGrid.Announce;
        // Something else is in the cell without going anywhere: after Delete, or something undone.
        vm.ContentChanged += SheetGrid.Announce;
        vm.Reveal += () => SheetGrid.BringIntoView(vm.Place.Active.Row, vm.Place.Active.Col);
        vm.SheetSwitched += () => Dispatcher.BeginInvoke(ShowCurrentTab, DispatcherPriority.Loaded);
        vm.TabsChanged += () => Dispatcher.BeginInvoke(ShowCurrentTab, DispatcherPriority.Loaded);
        vm.PropertyChanged += OnViewModelChanged;
        SheetGrid.Editor.SessionChanged += OnSession;
        SheetGrid.Drawn += FollowScroll;

        CancelButton.Click += (_, _) =>
        {
            SheetGrid.Editor.Cancel();
            FocusSheet();
        };
        AcceptButton.Click += (_, _) =>
        {
            if (vm.FinishTyping())
            {
                FocusSheet();
            }
        };
        (ZoomOut.CommandParameter, ZoomNormal.CommandParameter, ZoomIn.CommandParameter) = (-1, 0, 1);

        foreach (var (bar, rows, part) in new[] { (Down, true, 1), (DownFirst, true, 0), (Across, false, 1), (AcrossFirst, false, 0) })
        {
            bar.Scroll += (_, e) => SheetGrid.ScrollPart(rows, part, (int)Math.Round(e.NewValue));
        }
        ViewBack.CommandParameter = ViewKind.Normal;
        vm.Shell.PropertyChanged += OnShellChanged;
        Unloaded += (_, _) => vm.Shell.PropertyChanged -= OnShellChanged;
        Loaded += (_, _) =>
        {
            vm.Shell.PropertyChanged -= OnShellChanged;
            vm.Shell.PropertyChanged += OnShellChanged;
        };

        PlaceBox.PreviewKeyDown += OnPlaceKey;
        PlaceBox.GotKeyboardFocus += (_, _) => Dispatcher.BeginInvoke(PlaceBox.SelectAll, DispatcherPriority.Input);
        PlaceBox.LostKeyboardFocus += (_, _) => PlaceBox.GetBindingExpression(TextBox.TextProperty)?.UpdateTarget();
        BarRow.AddHandler(LostFocusEvent, new RoutedEventHandler((_, _) =>
        {
            if (_wantsBar && !HasKeyboard(BarRow))
            {
                _wantsBar = false;
                Arrange();
            }
        }));

        TabList.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((_, e) =>
        {
            if (e.OriginalSource is ToggleButton { DataContext: SheetTab tab })
            {
                _bottomWalk.Refresh();
                PressTab(tab.Sheet, Keyboard.Modifiers);
            }
        }));
        TabList.PreviewMouseRightButtonUp += (_, e) =>
        {
            if (TabAt(e.OriginalSource) is { } tab && ShowSheet(tab.Sheet))
            {
                Open(Ribbon.SheetMenu(vm), TabList, PlacementMode.MousePoint);
                e.Handled = true;
            }
        };
        TabList.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2 && TabAt(e.OriginalSource) is { } tab && ShowSheet(tab.Sheet))
            {
                vm.SheetCommand.Execute("rename");
                e.Handled = true;
            }
        };
        TabList.PreviewKeyDown += (_, e) =>
        {
            var menu = e.Key == Key.Apps || (e.Key == Key.System ? e.SystemKey : e.Key) == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift;
            if (menu && TabAt(e.OriginalSource) is { } tab && ShowSheet(tab.Sheet))
            {
                Open(Ribbon.SheetMenu(vm), TabList, PlacementMode.Top);
                e.Handled = true;
            }
        };
        TabsLeft.Click += (_, _) => TabScroll.ScrollToHorizontalOffset(TabScroll.HorizontalOffset - 160);
        TabsRight.Click += (_, _) => TabScroll.ScrollToHorizontalOffset(TabScroll.HorizontalOffset + 160);
        TabScroll.ScrollChanged += (_, _) =>
        {
            var more = TabScroll.ScrollableWidth > 1 ? Visibility.Visible : Visibility.Collapsed;
            if (TabsLeft.Visibility != more)
            {
                TabsLeft.Visibility = TabsRight.Visibility = more;
            }
        };

        // Its command has ended the picking by then, and the panel is there again.
        PickDone.Click += (_, _) => Dispatcher.BeginInvoke(AfterPicking, DispatcherPriority.Input);
        PanelHost.PreviewKeyDown += OnPanelKey;
        PanelHost.RequestBringIntoView += OnPanelScroll;
        PanelHost.LostKeyboardFocus += (_, e) =>
        {
            if (e.OriginalSource is TextBox)
            {
                vm.Panel?.FieldLeft();
            }
        };
        PanelKeys = new KeyKeeper(PanelHost, () => _vm.Panel is not (null or Panels.IPicksCells { IsPicking: true }) && Side.IsVisible && _vm.Shell is { IsDocumentShown: true, HasDialog: false, IsCovered: false, IsBusy: false });
        PreviewKeyDown += OnViewKey;
        // A button of these bars often takes its bar away with it; the keyboard must not go with them.
        Bars.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((_, e) => Dispatcher.BeginInvoke(() =>
        {
            if (e.OriginalSource is UIElement { IsVisible: false } && _vm.Shell.IsDocumentShown && !_vm.Shell.HasDialog)
            {
                BackToSheet();
            }
        }, DispatcherPriority.Input)));
        SizeChanged += (_, _) => Arrange();
        _ribbon.Switched += Arrange;
        SheetGrid.PreviewMouseDown += (_, _) => _ribbon.FoldAgain();
        SheetGrid.PreviewKeyDown += (_, _) => _ribbon.FoldAgain();
        Loaded += (_, _) =>
        {
            if (Window.GetWindow(this) is MainWindow window)
            {
                (window.LeaveHeader, window.NextFromHeader) = (FocusSheet, NextPart);
            }
            Arrange();
            FocusSheet();
        };
    }

    public SheetGrid Grid => SheetGrid;

    /// <summary>Takes the place of the cells on a sheet that consists of a chart.</summary>
    public Charts.ChartView ChartSheet => SheetChart;

    public Ribbon Ribbon => _ribbon;

    public TextBox FormulaBar => Bar;

    public FrameworkElement SidePanel => Side;

    private static SheetTab? TabAt(object source) => (source as FrameworkElement)?.DataContext as SheetTab;

    /// <summary>With Ctrl a sheet joins the one in front (or goes again), with Shift all up to it do; without them it is shown.</summary>
    internal void PressTab(Sheet sheet, ModifierKeys keys)
    {
        if (keys is not (ModifierKeys.Control or ModifierKeys.Shift))
        {
            ShowSheet(sheet);
            return;
        }
        if (keys == ModifierKeys.Control)
        {
            _vm.ToggleTogether(sheet);
        }
        else
        {
            _vm.JoinUpTo(sheet);
        }
        if (SheetGrid.Editor.Session is null)
        {
            FocusSheet();
        }
    }

    private bool ShowSheet(Sheet sheet)
    {
        // Clicking another sheet while a formula is typed picks cells from it.
        if (SheetGrid.Editor.Session is not null && SheetGrid.Editor.CanPoint && sheet.IsWorksheet || _vm.FinishTyping() && _vm.IsSettled(() => ShowSheet(sheet)))
        {
            _vm.Show(sheet);
            if (SheetGrid.Editor.Session is null)
            {
                FocusSheet();
            }
            return true;
        }
        return false;
    }

    /// <summary>In a small window (or with very large letters) the panel covers the sheet, and the buttons get less room.</summary>
    internal void Arrange()
    {
        var narrow = ActualWidth < Narrow;
        if (_vm.Panel is { } over)
        {
            over.IsOverSheet = narrow;
        }
        // Cells cannot be selected under a panel.
        var picking = narrow && _vm.Panel is Panels.IPicksCells { IsPicking: true };
        Side.Visibility = _vm.Panel is not null && !picking ? Visibility.Visible : Visibility.Collapsed;
        PickBar.DataContext = picking ? _vm.Panel : null;
        PickBar.Visibility = picking ? Visibility.Visible : Visibility.Collapsed;
        System.Windows.Controls.Grid.SetColumn(Side, narrow ? 0 : 1);
        System.Windows.Controls.Grid.SetColumnSpan(Side, narrow ? 2 : 1);
        Side.Width = narrow ? double.NaN : 400;
        Side.BorderThickness = new Thickness(narrow ? 0 : 2, 0, 0, 0);
        var low = ActualHeight < Low;
        _ribbon.Folds = low;
        // Two lines of what is to be known about the file, so that something is seen of the file as well.
        NoticeScroll.MaxHeight = low ? 44 : 86;
        NoticeBar.Padding = low ? new Thickness(14, 1, 14, 1) : new Thickness(14, 6, 14, 6);
        (WordsScroll.MaxHeight, WordsBar.Padding) = (NoticeScroll.MaxHeight, NoticeBar.Padding);
        RecordBar.Visibility = _vm.IsRecording && !low ? Visibility.Visible : Visibility.Collapsed;
        StopSmall.Visibility = _vm.IsRecording && low ? Visibility.Visible : Visibility.Collapsed;
        // While one looks for a button there, the content of the cell makes room for a second row of them.
        var looking = low && _ribbon.Shown >= 0 && SheetGrid.Editor.Session is null;
        _ribbon.MostHeight = low ? Math.Max(96, ActualHeight - (looking ? 108 : 165)) : Math.Max(196, ActualHeight * 0.36);
        ArrangeBottom();
        // With very large letters a panel covers the sheet, and needs the height of the bars above it too.
        var all = low && narrow && _vm.Panel is not null && SheetGrid.Editor.Session is null;
        // While the result of a trial is looked at, a low window leaves room for the sheet.
        var trial = low && _vm.IsTrial;
        TrialText.Visibility = low ? Visibility.Collapsed : Visibility.Visible;
        // The very lowest windows show only what is needed just now: the content of the cell while it is written, or when it is asked for (F5, F6); the names of the tabs while nothing is written; and
        // the names of the sheets when nothing has to be known about the file, which can be closed.
        var typing = SheetGrid.Editor.Session is not null;
        var tiny = ActualHeight < Tiny;
        var asked = typing || _wantsBar || _vm.IsRecording || _vm.Problem is not null;
        var bars = _vm.Notice is not null || _vm.WordsNotice is not null || _vm.OldPivotText is not null || _vm.IsTogether || _vm.ShowsFormulas || _vm.ViewText is not null;
        BarRow.Padding = tiny ? new Thickness(6, 1, 6, 1) : new Thickness(8, 5, 8, 5);
        BottomRow.Padding = tiny ? new Thickness(6, 0, 6, 0) : new Thickness(6, 3, 6, 3);
        RibbonHost.Visibility = all || picking || trial || tiny && asked && _ribbon.Shown < 0 || _vm.Shell.IsFullScreen ? Visibility.Collapsed : Visibility.Visible;
        // In the lowest windows there is no room for a cell under what is to be known about the file and the bar with its content together.
        var told = ActualHeight < 300 && (_vm.Notice is not null || _vm.WordsNotice is not null || _vm.IsTogether || _vm.ShowsFormulas || _vm.ViewText is not null) && SheetGrid.Editor.Session is null;
        // Which sheets are changed matters more there than where the file is from; the names of the sheets take one line, and what stands on them is left to the question.
        NoticeScroll.MaxHeight = low && _vm.IsTogether ? 22 : NoticeScroll.MaxHeight;
        TogetherNames.TextWrapping = low ? TextWrapping.NoWrap : TextWrapping.Wrap;
        TogetherNames.TextTrimming = low ? TextTrimming.CharacterEllipsis : TextTrimming.None;
        TogetherCells.TextWrapping = TogetherNames.TextWrapping;
        TogetherCells.TextTrimming = TogetherNames.TextTrimming;
        TogetherBar.Padding = low ? new Thickness(8, 0, 8, 0) : new Thickness(14, 6, 14, 6);
        FormulasBar.Padding = TogetherBar.Padding;
        FormulasMore.Visibility = low || narrow ? Visibility.Collapsed : Visibility.Visible;
        FormulasText.TextWrapping = TogetherNames.TextWrapping;
        FormulasText.TextTrimming = TogetherNames.TextTrimming;
        ViewBar.Padding = TogetherBar.Padding;
        ViewMore.Visibility = low || narrow || _vm.ViewMore is null ? Visibility.Collapsed : Visibility.Visible;
        (ViewWords.TextWrapping, ViewWords.TextTrimming) = (FormulasText.TextWrapping, FormulasText.TextTrimming);
        WhichButton.Visibility = TogetherMark.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
        // A sheet that is a chart has no cell to be named or written.
        BarRow.Visibility = all || picking || looking || trial || told && !_wantsBar || tiny && !asked || _vm.SheetChart is not null ? Visibility.Collapsed : Visibility.Visible;
        BottomRow.Visibility = all && !picking || tiny && (bars || _vm.Problem is not null) && _vm.IsWorksheet ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>In a window so low that the bar with the content of the cell is folded away, the user has asked for it.</summary>
    private bool _wantsBar;

    /// <summary>The keyboard comes to where one can say where to go, also when that is not to be seen just now.</summary>
    private void BeginBar()
    {
        if (!BarRow.IsVisible)
        {
            _wantsBar = true;
            Arrange();
            UpdateLayout();
        }
        if (!_barWalk.Begin(PlaceBox) && _wantsBar && !HasKeyboard(BarRow))
        {
            _wantsBar = false;
            Arrange();
        }
    }

    /// <summary>There is such a bar, though it may be folded away.</summary>
    private bool HasBar => BarRow.IsVisible && PlaceBox.IsVisible || SheetGrid.IsVisible && ActualHeight < 300 && !TrialBar.IsVisible && _ribbon.Shown < 0;

    /// <summary>With very large letters the sums take the place of the zoom, which is on a tab too: the names of the sheets stay in sight.</summary>
    private void ArrangeBottom()
    {
        const double Tight = 620, Tabs = 240;
        var tight = ActualWidth < Tight && _vm.Sums.Length > 0;
        SumsText.MaxWidth = Math.Max(120, tight ? ActualWidth - Tabs : ActualWidth * 0.45);
        var zoom = tight ? Visibility.Collapsed : Visibility.Visible;
        if (ZoomRow.Visibility != zoom)
        {
            ZoomRow.Visibility = zoom;
            Dispatcher.BeginInvoke(ShowCurrentTab, DispatcherPriority.Loaded);
        }
    }

    /// <summary>There is no room for sheet and panel beside each other.</summary>
    internal bool IsCovered => ActualWidth < Narrow;

    public void FocusSheet()
    {
        if (SheetGrid.Editor.Session is not null)
        {
            // A formula was begun before another page (the help, the menu) came in front: it goes on.
            SheetGrid.Editor.Resume();
        }
        else if (_vm.IsWorksheet)
        {
            SheetGrid.Focus();
        }
        else if (_vm.SheetChart is not null)
        {
            SheetChart.Focus();
        }
    }

    private void ShowSheetChart()
    {
        SheetChart.Show(_vm.SheetChart, Charts.ChartView.Usual, _vm.Zoom);
        SheetLevers.Show(_vm.IsWorksheet ? [] : _vm.LeversOf(_vm.CurrentChart));
    }

    /// <summary>After something in a panel that one goes on with in the sheet; not when the panel covers the sheet.</summary>
    internal void BackToSheet()
    {
        if (_vm.Panel is null || ActualWidth >= Narrow)
        {
            FocusSheet();
        }
    }

    private void ShowContent()
    {
        if (SheetGrid.Editor.Session is null)
        {
            Bar.Text = _vm.BarText;
        }
    }

    private void OnSession()
    {
        var typing = SheetGrid.Editor.Session is not null;
        if (typing)
        {
            _barWalk.End();
        }
        CancelButton.Visibility = AcceptButton.Visibility = typing ? Visibility.Visible : Visibility.Collapsed;
        ShowContent();
        Arrange();
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(WorkbookViewModel.Panel) or nameof(WorkbookViewModel.IsRecording) or nameof(WorkbookViewModel.IsTrial) or nameof(WorkbookViewModel.Notice) or nameof(WorkbookViewModel.WordsNotice) or nameof(WorkbookViewModel.IsTogether) or nameof(WorkbookViewModel.ShowsFormulas) or nameof(WorkbookViewModel.ViewText) or nameof(WorkbookViewModel.OldPivotText) or nameof(WorkbookViewModel.Problem))
        {
            Arrange();
        }
        if (e.PropertyName == nameof(WorkbookViewModel.Sums))
        {
            ArrangeBottom();
        }
        if (e.PropertyName == nameof(WorkbookViewModel.Panel) && _vm.Panel is { LeavesKeyboard: true } && ActualWidth >= Narrow)
        {
            FocusSheet();
        }
        else if (e.PropertyName == nameof(WorkbookViewModel.Panel) && _vm.Panel is not null)
        {
            Dispatcher.BeginInvoke(FocusPanel, DispatcherPriority.Input);
        }
    }

    /// <summary>What is pressed in a panel may take itself away; the keyboard stays there all the same.</summary>
    internal KeyKeeper PanelKeys { get; }

    private void FocusPanel()
    {
        PanelHost.UpdateLayout();
        if (_vm.Panel is not { } panel || First(PanelHost, !panel.StartsAtTop) is not { } first)
        {
            return;
        }
        first.Focus();
        if (panel.ShowsTop || first.TranslatePoint(new Point(0, first.RenderSize.Height), PanelHost).Y + PanelHost.Margin.Top <= SideScroll.ViewportHeight)
        {
            // Everything from the top of the panel down to it can be seen at once.
            SideScroll.ScrollToTop();
        }
        // A line is written anew more often than changed; a longer text is gone on with, and must not vanish at the first key.
        if (first is TextBox { AcceptsReturn: true } lines)
        {
            lines.CaretIndex = lines.Text.Length;
        }
        else
        {
            (first as TextBox)?.SelectAll();
        }
    }

    /// <summary>The keyboard is in the panel. To be asked before what has it is taken away or can no longer be pressed.</summary>
    internal bool IsInPanel => HasKeyboard(Side);

    /// <summary>The panel tells of something else now: that is seen from its beginning, and a keyboard that was in it stays in it.</summary>
    internal void PanelAnew(bool hadKeyboard)
    {
        SideScroll.ScrollToTop();
        if (hadKeyboard)
        {
            FocusPanel();
        }
    }

    /// <summary>While cells are selected for a panel: done with it, or not after all. The keyboard goes back to the panel.</summary>
    internal bool EndPicking(bool keep)
    {
        if (_vm.Panel is not Panels.IPicksCells { IsPicking: true } picking)
        {
            return false;
        }
        picking.EndPicking(keep);
        AfterPicking();
        return true;
    }

    private void AfterPicking()
    {
        if (_vm.Panel is Panels.IPicksCells { IsPicking: false })
        {
            FocusPanel();
        }
    }

    /// <summary>The keyboard is in this part of the window, or comes back to it when a menu closes or the window is used again.</summary>
    internal static bool HasKeyboard(FrameworkElement part) => KeyWalk.Holds(part);

    /// <summary>
    /// From the sheet to the panel beside it, to the buttons above it, to what the program tells about the file, to the address of the cell,
    /// to the sheets at the bottom, to the bar at the top of the window, and back to the sheet.
    /// </summary>
    internal void NextPart(bool back)
    {
        (bool IsThere, bool IsIn, Action Go)[] parts =
        [
            (!Side.IsVisible || !IsCovered, false, () =>
            {
                FocusSheet();
                SheetGrid.EnterFirstPart(back);
            }),
            (SheetGrid.CutBarFor(true) is { IsVisible: true }, SheetGrid.CutBarFor(true)?.Walk.HasKeyboard == true, () => SheetGrid.CutBarFor(true)!.Walk.Begin()),
            (SheetGrid.CutBarFor(false) is { IsVisible: true }, SheetGrid.CutBarFor(false)?.Walk.HasKeyboard == true, () => SheetGrid.CutBarFor(false)!.Walk.Begin()),
            (Side.IsVisible, HasKeyboard(Side), FocusPanel),
            (TrialBar.IsVisible, HasKeyboard(TrialBar), () => EndTrial.Focus()),
            (RibbonHost.IsVisible, HasKeyboard(_ribbon), _ribbon.FocusTools),
            (!TrialBar.IsVisible && First(Bars, false) is not null, !TrialBar.IsVisible && HasKeyboard(Bars), () => (StopRecording.IsVisible ? StopRecording : First(Bars, false))?.Focus()),
            (HasBar, _barWalk.HasKeyboard, BeginBar),
            (BottomRow.IsVisible, _bottomWalk.HasKeyboard, () => _bottomWalk.Begin(TabNow())),
            (Header is not null, Header?.HasKeyboard == true, () => Header?.Begin()),
        ];
        var now = Math.Max(0, Array.FindIndex(parts, p => p.IsIn));
        if (now == 0 && SheetGrid.IsKeyboardFocusWithin && SheetGrid.NextPart(back))
        {
            // Of a window that is cut the other part comes first.
            return;
        }
        for (var i = 1; i < parts.Length; i++)
        {
            var part = parts[(now + (back ? parts.Length - i : i)) % parts.Length];
            if (part.IsThere)
            {
                part.Go();
                return;
            }
        }
    }

    /// <summary>The bar at the top of the window; it is told where the keyboard goes from there.</summary>
    private KeyWalk? Header => (Window.GetWindow(this) as MainWindow)?.Header;

    /// <summary>The button of the sheet that is shown.</summary>
    private ToggleButton? TabNow() => KeyWalk.Below(TabList).OfType<ToggleButton>().FirstOrDefault(b => b.IsChecked == true);

    /// <summary>The field to type into (if that is wanted), or else the first thing that can be used.</summary>
    private static UIElement? First(DependencyObject root, bool field)
    {
        UIElement? any = null;
        var stack = new Stack<DependencyObject>([root]);
        while (stack.TryPop(out var at))
        {
            if (at is Control { IsVisible: true, IsEnabled: true, Focusable: true } box and (TextBox or PasswordBox))
            {
                if (field)
                {
                    return box;
                }
                any ??= box;
                continue;
            }
            if (at is Control { IsVisible: true, IsEnabled: true, Focusable: true } c and (ButtonBase or ComboBox or ListBox))
            {
                any ??= c;
                continue;
            }
            for (var i = VisualTreeHelper.GetChildrenCount(at) - 1; i >= 0; i--)
            {
                stack.Push(VisualTreeHelper.GetChild(at, i));
            }
        }
        return any;
    }

    private void OnPlaceKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            _vm.GoTo(PlaceBox.Text);
            FocusSheet();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            FocusSheet();
            e.Handled = true;
        }
    }

    /// <summary>A field comes into sight with the words above it that say what belongs there.</summary>
    private void OnPanelScroll(object sender, RequestBringIntoViewEventArgs e)
    {
        const double Words = 44;
        var at = e.TargetObject;
        while (at is not null and not (TextBox or ComboBox) && !ReferenceEquals(at, PanelHost))
        {
            at = at is Visual ? VisualTreeHelper.GetParent(at) : null;
        }
        if (at is not (TextBox or ComboBox) || SideScroll.ViewportHeight < 3 * Words)
        {
            return;
        }
        // The place of the caret is asked for as well, from inside the field: the whole field comes then, if there is room for it.
        var field = (Control)at;
        var whole = field.ActualHeight + Words + 4;
        if (ReferenceEquals(field, e.TargetObject) ? e.TargetRect.IsEmpty : whole <= SideScroll.ViewportHeight)
        {
            e.Handled = true;
            field.BringIntoView(new Rect(0, -Words, field.ActualWidth, Math.Min(whole, SideScroll.ViewportHeight)));
        }
    }

    private void OnPanelKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Keyboard.FocusedElement is TextBox { AcceptsReturn: false } or PasswordBox && (OnEnter.GetCommand((DependencyObject)Keyboard.FocusedElement) ?? _vm.Panel?.DefaultCommand) is { } command)
        {
            if (command.CanExecute(null))
            {
                command.Execute(null);
            }
            e.Handled = true;
        }
    }

    /// <summary>Keys that work wherever the keyboard is: in the toolbar, in a panel, in the sheet.</summary>
    private void OnViewKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F6 && Keyboard.Modifiers is ModifierKeys.None or ModifierKeys.Shift && SheetGrid.Editor.Session is null)
        {
            NextPart(back: Keyboard.Modifiers == ModifierKeys.Shift);
            e.Handled = true;
            return;
        }
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (SheetGrid.Editor.Session is null && (key == Key.F10 && Keyboard.Modifiers == ModifierKeys.None && RibbonHost.IsVisible || key == Key.G && Keyboard.Modifiers == ModifierKeys.Control || key == Key.F5 && Keyboard.Modifiers == ModifierKeys.None && HasBar))
        {
            // As in Excel: F10 leads to the buttons, F5 and Ctrl+G to where one can say where to go.
            if (key == Key.F10)
            {
                _ribbon.FocusTools();
            }
            else
            {
                BeginBar();
            }
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape && SheetGrid.LetGo())
        {
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape && HasKeyboard(_ribbon))
        {
            // A box with a list there puts back what it showed by itself.
            if (e.OriginalSource is ButtonBase)
            {
                FocusSheet();
                e.Handled = true;
            }
            return;
        }
        if (e.Key == Key.Escape && !TrialBar.IsVisible && HasKeyboard(Bars))
        {
            FocusSheet();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape && SheetGrid.Editor.Session is null && EndPicking(false))
        {
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape && _vm.Panel is not null && SheetGrid.Editor.Session is null && !(Keyboard.FocusedElement is ComboBox { IsDropDownOpen: true } or ComboBoxItem))
        {
            // In the sheet Escape first drops the frame around copied cells.
            if (SheetGrid.IsKeyboardFocused && _vm.CopiedArea is not null)
            {
                return;
            }
            _vm.ClosePanel();
            e.Handled = true;
            return;
        }
        if (Keyboard.Modifiers != ModifierKeys.Control || SheetGrid.IsKeyboardFocused)
        {
            return;
        }
        var command = e.Key switch { Key.F => _vm.FindCommand, Key.H => _vm.ReplaceCommand, _ => null };
        if (command?.CanExecute(null) == true)
        {
            command.Execute(null);
            e.Handled = true;
        }
    }

    // ---- Scroll bars ----

    private void FollowScroll()
    {
        if (_scrolling || !_vm.IsWorksheet)
        {
            return;
        }
        _scrolling = true;
        var used = _vm.Sheet.UsedArea;
        foreach (var (bar, first, rows) in new[] { (Down, DownFirst, true), (Across, AcrossFirst, false) })
        {
            var (last, most) = rows ? (Math.Max(used.Row2, _vm.Place.Active.Row), A1.MaxRows) : (Math.Max(used.Col2, _vm.Place.Active.Col), A1.MaxCols);
            var isCut = SheetGrid.IsCut(rows);
            first.Visibility = isCut ? Visibility.Visible : Visibility.Collapsed;
            if (isCut)
            {
                // Each stands beside what it scrolls.
                var ((_, end), (begin, _)) = (SheetGrid.PlaceOf(rows, 0), SheetGrid.PlaceOf(rows, 1));
                (first.Height, first.Width) = rows ? (end, double.NaN) : (double.NaN, end);
                Follow(first, _vm.Place.First(rows, 0), 0, last, SheetGrid.PageOf(rows, 0), most);
                bar.Margin = rows ? new Thickness(0, begin, 0, 0) : new Thickness(begin, 0, 0, 0);
            }
            else
            {
                bar.Margin = default;
            }
            Follow(bar, _vm.Place.First(rows, 1), SheetGrid.LeastOf(rows), last, SheetGrid.PageOf(rows, 1), most);
        }
        _scrolling = false;
    }

    private void OnShellChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ShellViewModel.IsFullScreen))
        {
            Arrange();
            if (_vm.Shell.IsDocumentShown && _vm.Panel is null)
            {
                FocusSheet();
            }
        }
    }

    /// <summary>The bar's length is what is used and a little more; it grows when the user goes on beyond that.</summary>
    private static void Follow(ScrollBar bar, int now, int least, int used, int page, int most)
    {
        bar.Minimum = least;
        bar.Maximum = Math.Min(most - 1, Math.Max(Math.Max(now, used - page + 3) , least + page));
        bar.ViewportSize = page;
        bar.LargeChange = Math.Max(1, page - 1);
        bar.SmallChange = 1;
        bar.Value = now;
    }

    private void ShowCurrentTab()
    {
        var i = _vm.Tabs.ToList().FindIndex(t => t.IsCurrent);
        if (i >= 0 && TabList.ItemContainerGenerator.ContainerFromIndex(i) is FrameworkElement tab)
        {
            tab.BringIntoView();
        }
    }

    // ---- Menus ----

    internal static void Open(ContextMenu menu, UIElement at, PlacementMode placement)
    {
        menu.PlacementTarget = at;
        menu.Placement = placement;
        menu.IsOpen = true;
    }
}
