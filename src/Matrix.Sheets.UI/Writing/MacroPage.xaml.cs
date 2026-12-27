// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.UI.Writing;

/// <summary>
/// Where a macro is written: its text in colours, what is wrong in it, and examples that can be put in. What is typed is
/// kept in the workbook by itself, right or wrong: when the page is left, before it is tried and before the file is saved.
/// </summary>
public partial class MacroPage : UserControl, IPage
{
    /// <summary>Room for the help beside the text.</summary>
    private const double Wide = 900;
    private const double Low = 430;

    private readonly WorkbookViewModel _book;
    private readonly string _id;
    private readonly string _language;
    private readonly DispatcherTimer _check;
    private readonly DispatcherTimer _keep;
    private string _name;
    private string _kept;
    private long _keptAt = -1;
    private string? _keptDigest;
    private bool _isKnown;
    private (MacroProblem Problem, string Text)? _failure;

    /// <param name="book">The workbook.</param>
    /// <param name="stored">The macro; null for a new one.</param>
    /// <param name="problem">What to show in it at the beginning.</param>
    public MacroPage(WorkbookViewModel book, StoredRecording? stored, MacroProblem? problem = null)
    {
        InitializeComponent();
        _book = book;
        var macro = stored?.Macro;
        (_id, _language) = (macro?.Id ?? Guid.NewGuid().ToString("N"), macro?.Language ?? (Loc.Instance.Texts.Language == "hu" ? "hu" : "en"));
        (_name, _kept) = (stored?.Name ?? book.FreeName("Macro_Name"), macro?.Text ?? "");
        // What is written here is the user's own; what came with a file stays foreign until the user agrees to it.
        _isKnown = macro is null || book.SheetsModule.Trusts(macro.Digest);
        NameBox.Text = _name;
        Code.Box.Text = _kept.Replace("\n", "\r\n", StringComparison.Ordinal);
        // What it was before cannot be undone away.
        Code.Box.IsUndoEnabled = false;
        Code.Box.IsUndoEnabled = true;

        _check = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(500) };
        _check.Tick += (_, _) =>
        {
            if (!_book.Shell.IsAway)
            {
                Check();
            }
        };
        // For the copy that is kept in case the program or the computer stops.
        _keep = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(15) };
        _keep.Tick += (_, _) =>
        {
            if (!_book.Shell.IsBusy && !_book.Shell.HasDialog)
            {
                Keep();
            }
        };
        Code.Box.TextChanged += (_, _) =>
        {
            _failure = null;
            _check.Stop();
            _check.Start();
        };
        NameBox.LostKeyboardFocus += (_, _) => Keep();
        TryButton.Click += (_, _) => ShellHost.Watch(TryAsync());
        LayButton.Click += (_, _) => Lay();
        HelpButton.Click += (_, _) => Arrange();
        PreviewKeyDown += OnKey;
        SizeChanged += (_, _) => Arrange();
        Loaded += (_, _) =>
        {
            _check.Start();
            _keep.Start();
            Arrange();
            if (!IsKeyboardFocusWithin)
            {
                Code.Box.Focus();
            }
        };
        MakeHelp();
        Code.Box.ContextMenu = MakeMenu();
        Check();
        if (problem is not null)
        {
            Dispatcher.BeginInvoke(() => GoTo(problem), DispatcherPriority.Input);
        }
    }

    public string Title => Loc.Get("Macro_Title");

    public CodeBox Editor => Code;

    public TextBox NameField => NameBox;

    /// <summary>The problems as they are listed below the text (tests read them).</summary>
    public IReadOnlyList<string> Said => [.. Status.Children.OfType<FrameworkElement>().Select(e => AutomationProperties.GetName(e) is { Length: > 0 } n ? n : (e as TextBlock)?.Text ?? "")];

    internal string Id => _id;

    /// <summary>It is shown again after the sheet was looked at.</summary>
    internal void Resume() => Dispatcher.BeginInvoke(() => Code.Box.Focus(), DispatcherPriority.Input);

    public void Leave()
    {
        Keep();
        _check.Stop();
        _keep.Stop();
        _book.LeftMacro(this);
    }

    // ---- Keeping ----

    /// <summary>
    /// Puts what is typed into the workbook. As long as nothing else has happened there, all of it is a single step of the
    /// history, however often it is kept.
    /// </summary>
    internal void Keep()
    {
        var text = Code.Text;
        var name = NameBox.Text.Trim();
        var isNew = !_book.Book.Recordings.Any(r => r.Id == _id);
        if (text == _kept && name == _name || isNew && string.IsNullOrWhiteSpace(text) || _book.Book.History.IsRunning)
        {
            return;
        }
        if (!Put(name, text) && name != _name)
        {
            // Only the name was not good: what is written must not be lost for that.
            NameBox.Text = _name;
            if (text != _kept)
            {
                Put(_name, text);
            }
        }
    }

    private bool Put(string name, string text)
    {
        var macro = new Macro(_id, name, _language, text);
        var history = _book.Book.History;
        var goesOn = history.CanUndo && history.Position == _keptAt;
        // Nobody comes back to what was there before: it is neither in a file nor a step of the history.
        var forget = goesOn && history.IsDirty ? _keptDigest : null;
        try
        {
            if (goesOn)
            {
                history.Extend(() => _book.Editor.KeepMacro(macro, _book.Sheet));
            }
            else
            {
                _book.Editor.KeepMacro(macro, _book.Sheet);
            }
        }
        catch (EditRefusedException e)
        {
            _book.Refuse(e);
            return false;
        }
        var stored = _book.Book.Recordings.First(r => r.Id == _id);
        (_name, _kept, _keptAt) = (stored.Name, text, history.Position);
        if (NameBox.Text != _name && !NameBox.IsKeyboardFocused)
        {
            NameBox.Text = _name;
        }
        if (_isKnown && stored.Digest is { } digest)
        {
            _book.SheetsModule.Trust(digest, forget == digest ? null : forget);
            _keptDigest = digest;
        }
        return true;
    }

    /// <summary>The user has agreed to run it: what is written from now on is known as well.</summary>
    internal void BecomeKnown() => _isKnown = true;

    // ---- What is wrong ----

    private void Check()
    {
        _check.Stop();
        var program = MacroProgram.Read(Code.Text, _language, _book.Book);
        Code.Mark(_failure is { } f ? [f.Problem] : program.Problems);
        Status.Children.Clear();
        if (_failure is { } failure)
        {
            Status.Children.Add(Line(failure.Problem, failure.Text));
            Status.Children.Add(Plain(Loc.Get("Macro_FailedHere"), "MxTextBrush"));
        }
        else if (program.Problems.Count > 0)
        {
            foreach (var p in program.Problems)
            {
                Status.Children.Add(Line(p, _book.Explain(p, null)));
            }
        }
        else if (program.CanRun)
        {
            Status.Children.Add(Plain(Loc.Get("Macro_Good"), "MxGoodBrush"));
        }
        else
        {
            Status.Children.Add(Plain(Loc.Get("Macro_Empty"), "MxSubtleTextBrush"));
        }
        StatusScroll.ScrollToTop();
    }

    private static TextBlock Plain(string text, string brush)
    {
        var t = new TextBlock { Text = text, FontSize = 17, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, 4, 4, 4) };
        t.SetResourceReference(TextBlock.ForegroundProperty, brush);
        Live.SetSetting(t, AutomationLiveSetting.Polite);
        return t;
    }

    /// <summary>One thing that is wrong. Pressing it goes there.</summary>
    private Button Line(MacroProblem p, string text)
    {
        var said = Loc.F("Macro_Line", p.Line + 1, text);
        var what = new TextBlock { Text = said, FontSize = 17, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        what.SetResourceReference(TextBlock.ForegroundProperty, "MxCriticalBrush");
        var symbol = Ui.Glyph(0xE783);
        symbol.Margin = new Thickness(0, 0, 10, 0);
        symbol.SetResourceReference(Symbol.ForegroundProperty, "MxCriticalBrush");
        DockPanel.SetDock(symbol, Dock.Left);
        var row = new Button { Content = new DockPanel { Children = { symbol, what } }, MinHeight = 36, Padding = new Thickness(4, 2, 4, 2), HorizontalAlignment = HorizontalAlignment.Left };
        row.SetResourceReference(StyleProperty, "Tool");
        row.Focusable = true;
        AutomationProperties.SetName(row, said);
        row.Click += (_, _) => GoTo(p);
        return row;
    }

    internal void GoTo(MacroProblem p)
    {
        if (Help.Visibility == Visibility.Visible && ActualWidth < Wide)
        {
            HelpButton.IsChecked = false;
            Arrange();
        }
        Code.GoTo(p.Line, p.Start, p.Length);
    }

    /// <summary>It was tried and stopped somewhere.</summary>
    internal void ShowFailure(MacroProblem p, string text)
    {
        _failure = (p, text);
        Check();
        GoTo(p);
    }

    // ---- Trying, and a button for it ----

    internal async Task TryAsync()
    {
        Keep();
        Check();
        if (_book.Book.Recordings.FirstOrDefault(r => r.Id == _id) is not { Macro: not null } stored || string.IsNullOrWhiteSpace(Code.Text))
        {
            _book.Shell.ShowToast(Loc.Get("Macro_Empty"));
            Code.Box.Focus();
            return;
        }
        _failure = null;
        await _book.RunMacroAsync(stored, this);
    }

    private void Lay()
    {
        Keep();
        if (_book.Book.Recordings.FirstOrDefault(r => r.Id == _id) is not { } stored)
        {
            _book.Shell.ShowToast(Loc.Get("Macro_Empty"));
            Code.Box.Focus();
            return;
        }
        if (_book.LayButtonCommand.CanExecute(stored))
        {
            _book.Shell.Home();
            _book.LayButtonCommand.Execute(stored);
        }
        else
        {
            _book.Shell.ShowToast(Loc.Get("refused.notWorksheet"));
        }
    }

    private void OnKey(object sender, KeyEventArgs e) => e.Handled = Press(e.Key, Keyboard.Modifiers, e.IsRepeat);

    /// <summary>The keys that mean something on the whole page.</summary>
    internal bool Press(Key key, ModifierKeys keys, bool held = false)
    {
        if (key == Key.F5 && keys == ModifierKeys.None)
        {
            if (!held)
            {
                ShellHost.Watch(TryAsync());
            }
            return true;
        }
        if (key == Key.F1 && keys == ModifierKeys.None)
        {
            HelpButton.IsChecked = HelpButton.IsChecked != true;
            Arrange();
            if (HelpButton.IsChecked == true)
            {
                HelpList.Children.OfType<ToggleButton>().FirstOrDefault()?.Focus();
            }
            else
            {
                Code.Box.Focus();
            }
            return true;
        }
        if (keys == ModifierKeys.Control && key is Key.Z or Key.Y || keys == (ModifierKeys.Control | ModifierKeys.Shift) && key == Key.Z)
        {
            // Here it is always about what is being written, never about the sheet, which is not in sight.
            var box = NameBox.IsKeyboardFocused ? NameBox : Code.Box;
            _ = key == Key.Z && keys == ModifierKeys.Control ? box.Undo() : box.Redo();
            return true;
        }
        return false;
    }

    private static ContextMenu MakeMenu()
    {
        var menu = new ContextMenu();
        menu.Items.Add(Ui.Item("Tool_Cut", ApplicationCommands.Cut, keys: "Ctrl+X", icon: Ui.Glyph(0xE8C6)));
        menu.Items.Add(Ui.Item("Tool_Copy", ApplicationCommands.Copy, keys: "Ctrl+C", icon: Ui.Glyph(0xE8C8)));
        menu.Items.Add(Ui.Item("Tool_Paste", ApplicationCommands.Paste, keys: "Ctrl+V", icon: Ui.Glyph(0xE77F)));
        return menu;
    }

    // ---- Help ----

    private void MakeHelp()
    {
        HelpList.Children.Add(Words("Macro_HelpIntro", 17, new Thickness(2, 0, 2, 10)));
        foreach (var example in MacroExamples.All)
        {
            var title = Words("MacroHelp_" + example.Name, 18, default);
            title.ClearValue(TextBlock.ForegroundProperty);
            var open = new OpenButton { Content = title, MinHeight = 44, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 0, 6), FontSize = 18 };
            open.SetResourceReference(StyleProperty, "OpenButton");
            open.SetBinding(AutomationProperties.NameProperty, Ui.Text("MacroHelp_" + example.Name));
            var lines = new TextBlock { FontFamily = new FontFamily(CodeBox.Font), FontSize = 16 };
            lines.SetResourceReference(TextBlock.ForegroundProperty, "MxTextBrush");
            var insert = new Button { MinHeight = 42, Padding = new Thickness(14, 2, 14, 2), Margin = new Thickness(0, 8, 0, 0), FontSize = 17, HorizontalAlignment = HorizontalAlignment.Left };
            insert.SetResourceReference(StyleProperty, "SecondaryButton");
            var label = new TextBlock();
            label.SetBinding(TextBlock.TextProperty, Ui.Text("Macro_Insert"));
            insert.Content = label;
            insert.Click += (_, _) =>
            {
                if (ActualWidth < Wide)
                {
                    HelpButton.IsChecked = false;
                    Arrange();
                }
                Code.Insert(example.For(_language));
                _book.Shell.ShowToast(Loc.Get("Macro_Inserted"));
            };
            var body = new StackPanel
            {
                Margin = new Thickness(6, 0, 6, 14), Visibility = Visibility.Collapsed,
                Children = { Words("MacroHelp_" + example.Name + "_Text", 17, new Thickness(0, 2, 0, 8)), new ScrollViewer { Content = lines, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false }, insert },
            };
            open.Click += (_, _) =>
            {
                body.Visibility = open.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
                if (open.IsChecked == true)
                {
                    // In the colours of now.
                    MacroColors.Write(lines, example.For(_language));
                    Dispatcher.BeginInvoke(() => body.BringIntoView(), DispatcherPriority.Loaded);
                }
            };
            HelpList.Children.Add(open);
            HelpList.Children.Add(body);
        }
        HelpList.Children.Add(Words("Macro_HelpLimits", 17, new Thickness(2, 8, 2, 4)));
    }

    private static TextBlock Words(string key, double size, Thickness margin)
    {
        var t = new TextBlock { FontSize = size, TextWrapping = TextWrapping.Wrap, Margin = margin };
        t.SetBinding(TextBlock.TextProperty, Ui.Text(key));
        t.SetResourceReference(TextBlock.ForegroundProperty, "MxTextBrush");
        return t;
    }

    /// <summary>The first time there is room for it, the help is open: nobody knows the words yet.</summary>
    private bool _arranged;

    /// <summary>With large letters or in a small window the help takes the place of the text, and the buttons have no words.</summary>
    internal void Arrange()
    {
        if (ActualWidth <= 0)
        {
            return;
        }
        var wide = ActualWidth >= Wide;
        if (!_arranged)
        {
            _arranged = true;
            HelpButton.IsChecked = wide;
        }
        var help = HelpButton.IsChecked == true;
        Help.Visibility = help ? Visibility.Visible : Visibility.Collapsed;
        Code.Visibility = help && !wide ? Visibility.Collapsed : Visibility.Visible;
        System.Windows.Controls.Grid.SetColumn(Help, wide ? 1 : 0);
        System.Windows.Controls.Grid.SetColumnSpan(Help, wide ? 1 : 2);
        Help.Width = wide ? 430 : double.NaN;
        Help.Margin = new Thickness(wide ? 12 : 0, 0, 0, 0);
        var low = ActualHeight < Low;
        NameLabel.Visibility = LayText.Visibility = HelpText.Visibility = low ? Visibility.Collapsed : Visibility.Visible;
        NameBox.Width = low ? 150 : 230;
        StatusScroll.MaxHeight = low ? 56 : 150;
        All.Margin = low ? new Thickness(8, 6, 8, 4) : new Thickness(14, 10, 14, 8);
    }
}
