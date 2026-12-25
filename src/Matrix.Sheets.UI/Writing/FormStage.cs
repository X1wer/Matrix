// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Matrix.Sheets.Vba.Forms;
using Matrix.Sheets.Vba.Run;
using GridPanel = System.Windows.Controls.Grid;

namespace Matrix.Sheets.UI.Writing;

/// <summary>
/// Where the windows of a macro are shown: over the sheet, in this window, with a line around them that says whose they are, and a button that always puts an end to it. It is no window of
/// Windows of its own, so it has the letters, the enlargement and the colours of the program, and a macro cannot make one that looks like something else.
/// What the user does is told to the runner at once, and what comes of it is shown before the next key; only when that takes longer, or something is asked, the one who runs the macro goes on.
/// </summary>
internal sealed class FormStage : UserControl, ICover
{
    /// <summary>So long everything else waits for what a key has set off.</summary>
    internal static TimeSpan Patience { get; set; } = TimeSpan.FromMilliseconds(120);

    private readonly VbaRunner _runner;
    private readonly Dictionary<LiveForm, FormBody> _bodies = [];
    private readonly Border _card = new();
    private readonly DockPanel _all = new();
    private readonly TextBlock _title = new() { FontSize = 20, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _whose = new() { FontSize = 15, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _busy = new() { FontSize = 17, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 12, 0), TextWrapping = TextWrapping.Wrap };
    private readonly WrapPanel _others = new();
    private readonly ScrollViewer _scroll = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
    private readonly Canvas _over = new() { ClipToBounds = false };
    private readonly GridPanel _room = new();
    private readonly Border _drop = new() { Visibility = Visibility.Collapsed, BorderThickness = new Thickness(2) };
    private readonly ListBox _dropList = new();
    private readonly List<Button> _tools = [];
    private readonly Stopwatch _working = new();
    private TaskCompletionSource<bool>? _waiting;
    private ComboPiece? _open;
    private LiveControl? _focused, _refused;
    private FormBody? _shown;
    private double _larger = 1;
    private int _syncing;
    private bool _isActing;

    /// <param name="runner">What runs the macro.</param>
    /// <param name="macro">Its name.</param>
    public FormStage(VbaRunner runner, string macro)
    {
        _runner = runner;
        Resources = new ResourceDictionary { Source = new Uri("/Matrix.Sheets.UI;component/Writing/FormParts.xaml", UriKind.Relative) };
        Focusable = false;
        // Whatever moves the keyboard, it does not come to what lies behind.
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
        KeyboardNavigation.SetDirectionalNavigation(this, KeyboardNavigationMode.Contained);
        KeyboardNavigation.SetControlTabNavigation(this, KeyboardNavigationMode.Cycle);
        _room.SetResourceReference(Panel.BackgroundProperty, "MxOverlayBrush");
        _card.SetResourceReference(StyleProperty, "Card");
        (_card.Padding, _card.Margin, _card.HorizontalAlignment, _card.VerticalAlignment) = (new Thickness(14, 10, 14, 12), new Thickness(12), HorizontalAlignment.Center, VerticalAlignment.Center);
        _title.SetResourceReference(TextBlock.FontWeightProperty, "MxHeadingWeight");
        _title.SetResourceReference(TextBlock.ForegroundProperty, "MxTextBrush");
        _whose.SetResourceReference(TextBlock.ForegroundProperty, "MxSubtleTextBrush");
        _busy.SetResourceReference(TextBlock.ForegroundProperty, "MxTextBrush");
        Live.SetSetting(_title, AutomationLiveSetting.Polite);
        Live.SetSetting(_busy, AutomationLiveSetting.Polite);
        _whose.Text = Loc.F("VbaForm_Whose", macro);

        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var tools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
        DockPanel.SetDock(tools, Dock.Right);
        tools.Children.Add(Tool((char)0xE71F, "VbaForm_Smaller", () => Enlarge(1 / 1.2)));
        tools.Children.Add(Tool((char)0xE8A3, "VbaForm_Larger", () => Enlarge(1.2)));
        tools.Children.Add(Tool((char)0xE711, "VbaForm_Close", AskToClose));
        head.Children.Add(tools);
        head.Children.Add(new StackPanel { Children = { _title, _whose }, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 12, 0) });
        DockPanel.SetDock(head, Dock.Top);

        var foot = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        StopButton = new Button { Content = new TextBlock { Text = Loc.Get("Vba_Stop"), FontSize = 17 }, MinHeight = 42, Margin = new Thickness(0), ToolTip = Loc.Get("VbaForm_StopHint") };
        StopButton.SetResourceReference(StyleProperty, "SecondaryButton");
        StopButton.Click += (_, _) => Stop();
        _tools.Add(StopButton);
        DockPanel.SetDock(StopButton, Dock.Right);
        foot.Children.Add(StopButton);
        DockPanel.SetDock(_others, Dock.Left);
        foot.Children.Add(_others);
        foot.Children.Add(_busy);
        DockPanel.SetDock(foot, Dock.Bottom);

        _all.Children.Add(head);
        _all.Children.Add(foot);
        _all.Children.Add(_scroll);
        _card.Child = _all;
        _dropList.Style = (Style)Resources["FormList"];
        _drop.SetResourceReference(Border.BorderBrushProperty, "MxAccentBrush");
        _drop.Child = _dropList;
        _over.Children.Add(_drop);
        _room.Children.Add(_card);
        _room.Children.Add(_over);
        Content = _room;
        _dropList.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (ItemsControl.ContainerFromElement(_dropList, (DependencyObject)e.OriginalSource) is ListBoxItem { DataContext: FormRow row })
            {
                e.Handled = true;
                Choose(row.Index);
            }
        };
        PreviewMouseDown += OnPress;
        PreviewTextInput += OnLetters;
        // The commands of the program stay out of it. Ctrl and Alt together are AltGr, and that is how "@" and "€" are typed.
        KeyDown += (_, e) => e.Handled |= Keyboard.Modifiers.HasFlag(ModifierKeys.Control) != Keyboard.Modifiers.HasFlag(ModifierKeys.Alt) || e.Key is >= Key.F1 and <= Key.F24;
        PreviewKeyUp += OnKeyUp;
        _room.SizeChanged += (_, _) => Fit();
    }

    /// <summary>Puts an end to the macro.</summary>
    public Button StopButton { get; }

    /// <summary>Everything around the windows that can be pressed.</summary>
    public IReadOnlyList<Button> Tools => _tools;

    /// <summary>The inside of the window in front.</summary>
    public FormBody? Shown => _shown;

    public string Title => _title.Text;

    /// <summary>The list of a box, while it is open.</summary>
    public ListBox DropList => _dropList;

    public bool HasDrop => _open is not null;

    public double Scale { get; private set; } = 1;

    /// <summary>The macro could not go on.</summary>
    public VbaStoppedException? Failed { get; private set; }

    /// <summary>What was done is there to stay, and it is up to the user again.</summary>
    public event Action? Rested;

    /// <summary>The macro is at work for longer than a moment: nothing on the window can be used.</summary>
    public bool IsWorking
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                _busy.Text = value ? Loc.Get("VbaForm_Busy") : "";
                Cursor = value ? Cursors.AppStarting : null;
            }
        }
    }

    // ---- Together with the one who runs the macro ----

    /// <summary>Waits until something is to be done that cannot be done here: a question, a longer piece of work, the end. False when the user has stopped it.</summary>
    public Task<bool> WaitAsync()
    {
        if (Failed is not null || !_runner.IsListening)
        {
            return Task.FromResult(!IsStopped);
        }
        _waiting = new TaskCompletionSource<bool>();
        var task = _waiting.Task;
        if (_later.Count > 0)
        {
            Dispatcher.BeginInvoke(Repeat, DispatcherPriority.Input);
        }
        return task;
    }

    /// <summary>The user has had enough of it.</summary>
    public bool IsStopped { get; private set; }

    public void Stop()
    {
        IsStopped = true;
        Wake();
    }

    /// <summary>Whoever waits goes on.</summary>
    public void Wake()
    {
        var waiting = _waiting;
        _waiting = null;
        waiting?.TrySetResult(!IsStopped);
    }

    /// <summary>
    /// The user has done something. It is told to the macro, which works at it for a moment; mostly that is all, and everything is as the macro wants it when this returns, before the key or
    /// the mouse does anything else.
    /// </summary>
    /// <param name="say">Tells the runner; false when that does not take it.</param>
    /// <param name="undone">Called when it was not taken: something on the screen may have to go back to what it was.</param>
    public bool Act(Func<VbaRunner, bool> say, Action? undone = null)
    {
        if (_syncing > 0)
        {
            return false;
        }
        if (_isActing || IsStopped || Failed is not null || !say(_runner))
        {
            if (undone is not null)
            {
                Quietly(undone);
            }
            return false;
        }
        if (_waiting is null)
        {
            // It is at work already, and only takes notice: "DoEvents".
            return true;
        }
        _isActing = true;
        try
        {
            var clock = Stopwatch.StartNew();
            while (_runner.Work(TimeSpan.FromMilliseconds(20)) && _runner.Question is null && !_runner.IsListening && clock.Elapsed < Patience)
            {
            }
        }
        catch (VbaStoppedException e)
        {
            Failed = e;
        }
        finally
        {
            _isActing = false;
        }
        Sync();
        if (Failed is null && _runner.IsListening && _runner.Windows.Count > 0)
        {
            Rested?.Invoke();
            Complain();
        }
        else
        {
            Wake();
        }
        return true;
    }

    /// <summary>A box that only takes what is in its list does not let the user go.</summary>
    private void Complain()
    {
        if (_runner.TakeComplaint() is { } box)
        {
            _busy.Text = Loc.F("VbaForm_NotInList", box.Text);
            _focused = null;
            Sync();
        }
        else if (!IsWorking)
        {
            _busy.Text = "";
        }
    }

    public bool Hears(LiveControl c, string name) => _runner.Hears(c, name);

    public void Marked(LiveControl c, int start, int length)
    {
        if (_syncing == 0)
        {
            _runner.Marked(c, start, length);
        }
    }

    private void Quietly(Action what)
    {
        _syncing++;
        try
        {
            what();
        }
        finally
        {
            _syncing--;
        }
    }

    /// <summary>Shows everything as the macro has it now.</summary>
    public void Sync()
    {
        if (_runner.Windows is not [.., var front])
        {
            CloseList(false);
            return;
        }
        Quietly(() =>
        {
            foreach (var gone in _bodies.Keys.Where(f => !_runner.Windows.Contains(f)).ToList())
            {
                _bodies.Remove(gone);
            }
            if (!_bodies.TryGetValue(front, out var body))
            {
                _bodies[front] = body = new FormBody(this, front);
            }
            if (_shown != body)
            {
                CloseList(false);
                (_shown, _focused, _scroll.Content) = (body, null, body);
            }
            body.Sync();
            var title = front.Window.Look.Caption.Length > 0 ? front.Window.Look.Caption : front.Name;
            if (_title.Text != title)
            {
                _title.Text = title;
                AutomationProperties.SetName(_card, title);
            }
            ShowOthers();
            Fit();
            Settle(front);
        });
    }

    /// <summary>Several can be open that do not wait for an answer: the others are only a button away.</summary>
    private void ShowOthers()
    {
        var others = _runner.Windows.Where(f => f != _shown!.Form && _runner.Takes(f)).ToList();
        if (_others.Children.OfType<Button>().Select(b => b.Tag).SequenceEqual(others))
        {
            return;
        }
        _others.Children.Clear();
        foreach (var f in others)
        {
            var button = new Button { Tag = f, Content = new TextBlock { Text = f.Window.Look.Caption.Length > 0 ? f.Window.Look.Caption : f.Name, FontSize = 16 }, MinHeight = 42, Margin = new Thickness(0, 0, 8, 4) };
            button.SetResourceReference(StyleProperty, "SecondaryButton");
            button.Click += (_, _) => Act(r => r.Front(f));
            _others.Children.Add(button);
        }
    }

    // ---- The keyboard ----

    /// <summary>The keyboard goes to where the macro says it is.</summary>
    private void Settle(LiveForm front)
    {
        var focus = front.Focus;
        if (IsWorking && focus == _focused && ReferenceEquals(Focused, StopButton))
        {
            return;
        }
        if (focus is null ? _focused is null && IsInside() : focus == _focused && IsInside() && (IsShut || IsAt(focus)))
        {
            return;
        }
        _focused = focus;
        if (focus is null || _shown!.Of(focus) is not { } piece)
        {
            // Nothing on it takes the keyboard: then the button that closes it does.
            UpdateLayout();
            if (!_tools[2].Focus())
            {
                FocusManager.SetFocusedElement(FocusManager.GetFocusScope(_tools[2]), _tools[2]);
            }
            return;
        }
        UpdateLayout();
        var to = piece.Keys;
        if (to is ListBox { SelectedItem: { } chosen } list && list.ItemContainerGenerator.ContainerFromItem(chosen) is ListBoxItem line)
        {
            to = line;
        }
        if (!to.Focus())
        {
            FocusManager.SetFocusedElement(FocusManager.GetFocusScope(to), to);
        }
        if (to is TextBox { AcceptsReturn: false, IsReadOnly: false } box && Mouse.LeftButton != MouseButtonState.Pressed && focus.SelLength == 0 && focus.Text.Length > 0)
        {
            // Come to with a key, all of it is marked, as Excel does it.
            box.SelectAll();
            _runner.Marked(focus, box.SelectionStart, box.SelectionLength);
        }
    }

    private IInputElement? Focused => FocusManager.GetFocusedElement(FocusManager.GetFocusScope(this));

    /// <summary>The keyboard is where the macro thinks it is, or at words that can be pressed: the macro knows nothing of that.</summary>
    private bool IsAt(LiveControl c) => Focused is FormWords || _shown!.Of(c) is { } piece && Focused is Visual v && (ReferenceEquals(v, piece.Keys) || ReferenceEquals(v, piece.Element) || piece.Element.IsAncestorOf(v));

    private bool IsInside() => Focused is Visual v && _shown is not null && _shown.IsAncestorOf(v);

    /// <summary>The keyboard has come to something, whoever has brought it there: the macro decides whether it may.</summary>
    public void Came(LiveControl c)
    {
        if (_syncing > 0 || c == c.Form.Focus)
        {
            return;
        }
        if (c.Kind is VbaControlKind.Label or VbaControlKind.Image)
        {
            // In Excel these never have it, and nothing hears of it.
            return;
        }
        if (WillPause)
        {
            // A button is being pressed: the keyboard comes to it with the press, in the next pause.
            return;
        }
        Act(r => r.Go(c));
        if (c.Form.Focus != c && _shown?.Form == c.Form)
        {
            // It has to stay where it was; and what was pressed there is not pressed. While the macro is still asking something, that is done afterwards.
            (_refused, _focused) = (c, null);
            if (_waiting is not null)
            {
                Quietly(() => Settle(c.Form));
            }
        }
    }

    /// <summary>The user has pressed something the keyboard was not allowed to go to.</summary>
    public bool WasRefused(LiveControl c) => _refused == c;

    public static int Shift(ModifierKeys keys) => (keys.HasFlag(ModifierKeys.Shift) ? 1 : 0) | (keys.HasFlag(ModifierKeys.Control) ? 2 : 0) | (keys.HasFlag(ModifierKeys.Alt) ? 4 : 0);

    /// <summary>Nothing can be used just now.</summary>
    private bool IsShut => _waiting is null && !_runner.IsPausing || IsStopped;

    /// <summary>The macro is not at work, and nothing waits to be told to it.</summary>
    public bool IsFree => !IsShut && _later.Count == 0;

    // ---- What is typed while the macro is at work ----

    // Somebody who types quickly is faster than some macros. In Excel the keys wait until the macro is ready for them, and so they do here: they come in the same order, one after the other.

    private const int MostKept = 200;

    private readonly Queue<Action> _later = new();
    private bool _isRepeating, _isMissed;
    private Key _last;

    /// <summary>The keyboard is at a place for writing, or in a list that is gone through with letters.</summary>
    private bool IsForText => _shown?.Form.Focus is { Kind: VbaControlKind.TextBox or VbaControlKind.ComboBox or VbaControlKind.ListBox };

    private bool IsLate => !_isRepeating && (IsShut || _later.Count > 0);

    private void Keep(Action what)
    {
        if (!_isMissed && !IsStopped && _later.Count < MostKept)
        {
            _later.Enqueue(what);
        }
    }

    /// <summary>A key for later; false when it is a letter, which comes by itself.</summary>
    private bool KeepKey(Key key, ModifierKeys mods)
    {
        if (IsLetter(key, mods))
        {
            if (_shown?.Form is { } form && Hears(form.Focus ?? form.Window, "KeyDown"))
            {
                // The macro is asked about the key when it has time, and then comes the letter.
                Keep(() => _isDropped = Press(key, mods));
            }
            return false;
        }
        if (key == _last && (key is Key.Enter or Key.Escape || key == Key.Space && !IsForText))
        {
            // Many people press again when nothing seems to happen: that is not to be done twice.
            return true;
        }
        _last = key;
        if (mods is not (ModifierKeys.None or ModifierKeys.Alt) && key != Key.Tab)
        {
            // It cannot be said again as it was, and what comes after it would mean something else without it.
            _isMissed = true;
        }
        Keep(() => PressAgain(key, mods));
        return true;
    }

    private void PressAgain(Key key, ModifierKeys mods)
    {
        if (!Press(key, mods) && mods == ModifierKeys.None)
        {
            Usual(key);
        }
    }

    /// <summary>What Windows would do with a key, had it come just now.</summary>
    private void Usual(Key key)
    {
        if (_shown is not { } body)
        {
            return;
        }
        if (key == Key.Space)
        {
            if (IsForText)
            {
                TypeAgain(" ");
            }
            else if (body.Form.Focus is { } c)
            {
                Act(r => r.Press(c));
            }
            return;
        }
        if (Focused is UIElement at && PresentationSource.FromVisual(this) is { } source)
        {
            at.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key) { RoutedEvent = Keyboard.KeyDownEvent });
        }
    }

    private void TypeAgain(string letters)
    {
        if (Focused is { } at)
        {
            TextCompositionManager.StartComposition(new TextComposition(InputManager.Current, at, letters));
        }
    }

    /// <summary>What was typed meanwhile has its turn, as far as the macro does not go to work again.</summary>
    public void Repeat()
    {
        while (!_isRepeating && !IsShut && _undecided is null or { IsDone: true } && _later.TryDequeue(out var what))
        {
            _undecided = null;
            _isRepeating = true;
            try
            {
                what();
            }
            finally
            {
                _isRepeating = false;
            }
        }
    }

    /// <summary>The macro asks something: what was typed before was not meant for that.</summary>
    public void Forget()
    {
        _later.Clear();
        (_kept, _undecided, _isDropped) = (null, null, false);
    }

    /// <summary>The key a macro has not decided about yet.</summary>
    private VbaKey? _undecided;

    /// <summary>The next letter is not to be typed: the macro did not want its key. And: it has been asked about this letter already.</summary>
    private bool _isDropped, _isAsked;

    private LiveControl? _kept;

    /// <summary>The macro is at work, but looks now and then whether something was pressed ("DoEvents"): a button that puts an end to it, for example.</summary>
    private bool WillPause => IsShut && !IsStopped && _runner.HasPaused;

    /// <summary>A button was pressed. With a macro that makes pauses the press waits for the next one, as in Excel.</summary>
    public void PressOn(LiveControl c)
    {
        if (_isRepeating || !WillPause)
        {
            Act(r => r.Press(c));
        }
        else if (_kept != c)
        {
            _kept = c;
            Keep(() =>
            {
                _kept = null;
                Act(r => r.Press(c));
            });
        }
    }

    public void OnKey(KeyEventArgs e)
    {
        var key = e.Key switch { Key.System => e.SystemKey, Key.ImeProcessed => e.ImeProcessedKey, Key.DeadCharProcessed => e.DeadCharProcessedKey, var k => k };
        e.Handled = Press(key, Keyboard.Modifiers, e.IsRepeat);
    }

    /// <summary>A key, wherever the keyboard is; true when it was all that was to come of it.</summary>
    public bool Press(Key key, ModifierKeys mods, bool isRepeat = false)
    {
        if (key is Key.LeftShift or Key.RightShift or Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin or Key.CapsLock or Key.NumLock)
        {
            return false;
        }
        if (key == Key.Cancel || key == Key.Pause && mods == ModifierKeys.Control || key == Key.Escape && IsWorking)
        {
            Stop();
            return true;
        }
        if (key == Key.F4 && mods == ModifierKeys.Alt)
        {
            // Windows closes the window with it, and that comes to "AskToClose".
            return false;
        }
        if (_shown is not { } body || IsStopped)
        {
            return true;
        }
        if (IsWorking && IsShut && (key == Key.F6 || ReferenceEquals(Focused, StopButton)))
        {
            // While it is at work the button that stops it can be pressed with the keys, too.
            StopButton.Focus();
            return key is not (Key.Enter or Key.Space);
        }
        if (IsLate)
        {
            return KeepKey(key, mods);
        }
        (_last, _isMissed) = (key, false);
        _refused = null;
        if (_open is not null && InList(key))
        {
            return true;
        }
        var isAround = Focused is Visual v && !body.IsAncestorOf(v);
        // There are windows with nothing on them for the keyboard, only words or pictures.
        var isEmpty = body.Form.Focus is null;
        if (key == Key.F6 || isAround && key == Key.Escape && !isEmpty)
        {
            // Between the window and what is around it.
            if (isAround && !(isEmpty && !ReferenceEquals(Focused, StopButton)))
            {
                _focused = null;
                Quietly(() => Settle(body.Form));
            }
            else
            {
                StopButton.Focus();
            }
            return true;
        }
        if (isAround && !isEmpty)
        {
            // Buttons of this program: the keys do what they always do.
            return key is not (Key.Tab or Key.Enter or Key.Space or Key.Left or Key.Right or Key.Up or Key.Down);
        }
        var c = body.Form.Focus ?? body.Form.Window;
        if (Hears(c, "KeyDown"))
        {
            var code = KeyInterop.VirtualKeyFromKey(key);
            VbaKey? asked = null;
            Act(r => (asked = r.Key(c, "KeyDown", code, Shift(mods))) is not null);
            if (asked is null)
            {
                return true;
            }
            if (!asked.IsDone)
            {
                if (IsLetter(key, mods))
                {
                    // The letter comes by itself, and waits behind this.
                    Decide(asked, () => _isDropped = Heard(false));
                    return false;
                }
                Decide(asked, () =>
                {
                    if (!Heard(isRepeat) && mods == ModifierKeys.None)
                    {
                        Usual(key);
                    }
                });
                return true;
            }
            return _waiting is null || Heard(isRepeat);

            // What the macro has said about it; false when Windows is to do what it does with such a key.
            bool Heard(bool again)
            {
                if (asked.Code == 0 || body.Form.IsGone || body.Form.Focus != c && c.On is not null)
                {
                    return true;
                }
                if (asked.Code != code)
                {
                    // The macro has made another key of it.
                    Native(body, c, KeyInterop.KeyFromVirtualKey(asked.Code), mods, false);
                    return true;
                }
                return Usually(again);
            }
        }
        return Usually(isRepeat);

        // Buttons around the window do with a key what buttons always do, when nothing on it has the keyboard.
        bool Usually(bool again)
        {
            switch (isAround && !(key == Key.Tab && body.Extras.Count > 0) ? key : Key.None)
            {
                case Key.Tab or Key.Enter or Key.Space or Key.Left or Key.Right or Key.Up or Key.Down:
                    return false;
                case Key.PageUp:
                    _scroll.PageUp();
                    return true;
                case Key.PageDown:
                    _scroll.PageDown();
                    return true;
                default:
                    return Native(body, c, key, mods, again);
            }
        }
    }

    private static bool IsLetter(Key key, ModifierKeys mods) => mods is ModifierKeys.None or ModifierKeys.Shift or (ModifierKeys.Control | ModifierKeys.Alt) && KeyInterop.VirtualKeyFromKey(key) is >= 0x30 and <= 0x5A or >= 0x60 and <= 0x6F or >= 0xBA and <= 0xE2;

    /// <summary>A macro is still thinking about a key: what comes of it is done when it has decided, before everything that was typed after it.</summary>
    private void Decide(VbaKey asked, Action what)
    {
        var rest = _later.ToArray();
        _later.Clear();
        _later.Enqueue(what);
        foreach (var next in rest)
        {
            _later.Enqueue(next);
        }
        _undecided = asked;
    }

    /// <summary>What a key does on a window when no macro has anything against it; false when Windows does it.</summary>
    private bool Native(FormBody body, LiveControl c, Key key, ModifierKeys mods, bool isRepeat)
    {
        var form = body.Form;
        var extra = Focused is FormWords { IsPressable: true } ? body.Extras.Find(x => ReferenceEquals(body.Of(x)?.Keys, Focused)) : null;
        var (isPlain, isBack) = ((mods & ~ModifierKeys.Shift) == 0, mods.HasFlag(ModifierKeys.Shift));
        if (mods == ModifierKeys.Alt && key is not (Key.Up or Key.Down))
        {
            // A letter with a line under it.
            var letter = KeyInterop.VirtualKeyFromKey(key) is >= 48 and <= 90 and var code ? ((char)code).ToString() : "";
            if (letter.Length > 0 && ByLetter(form, letter) is { } led)
            {
                led();
            }
            return true;
        }
        switch (key)
        {
            case Key.Tab when mods == ModifierKeys.Control || mods == (ModifierKeys.Control | ModifierKeys.Shift):
                for (var on = c; on is not null; on = on.On)
                {
                    if (on.Kind == VbaControlKind.MultiPage && Beside(on, isBack ? -1 : 1, true) is { } page)
                    {
                        Act(r => r.Turn(on, page, false));
                        break;
                    }
                }
                return true;
            case Key.Tab when c is { Kind: VbaControlKind.TextBox, Look: { TakesTab: true, HasLines: true, IsLocked: false } } && !isBack && isPlain && extra is null:
                Insert(c, "\t");
                return true;
            case Key.Tab:
                Step(body, extra, isBack);
                return true;
            case Key.Enter when isRepeat:
                return true;
            case Key.Enter when extra is not null:
                Act(r => r.Press(extra));
                return true;
            case Key.Enter when c is { Kind: VbaControlKind.TextBox, Look.HasLines: true } && (c.Look.TakesEnter || mods == ModifierKeys.Control):
                if (mods == ModifierKeys.None)
                {
                    return false;
                }
                Insert(c, "\r\n");
                return true;
            case Key.Enter when c.Kind == VbaControlKind.ListBox && c.Row >= 0 && Hears(c, "DblClick") && !form.HasDefault:
                // There has to be a way without a mouse to what two clicks do.
                Act(r => r.PressTwice(c));
                return true;
            case Key.Enter:
                Act(r => r.Enter(form));
                return true;
            case Key.Escape:
                Act(r => r.Escape(form));
                return true;
            case Key.F4 when c.Kind == VbaControlKind.ComboBox && isPlain:
            case Key.Up or Key.Down when c.Kind == VbaControlKind.ComboBox && mods == ModifierKeys.Alt:
                Toggle((ComboPiece)body.Of(c)!);
                return true;
        }
        if (!isPlain || extra is not null)
        {
            return false;
        }
        var step = key switch { Key.Up or Key.Left => -1, Key.Down or Key.Right => 1, _ => 0 };
        switch (c.Kind)
        {
            case VbaControlKind.ComboBox when key is Key.Up or Key.Down or Key.PageUp or Key.PageDown:
                Act(r => r.Choose(c, Math.Clamp(c.Row + (key switch { Key.Up => -1, Key.Down => 1, Key.PageUp => -8, _ => 8 }), 0, Math.Max(0, c.RowCount - 1))));
                return true;
            case VbaControlKind.SpinButton when step != 0:
                Act(r => r.Spin(c, key is Key.Up or Key.Right));
                return true;
            case VbaControlKind.ScrollBar when step != 0 || key is Key.PageUp or Key.PageDown or Key.Home or Key.End:
                var (low, way) = (c.Look.Min, c.Look.Max >= c.Look.Min ? 1 : -1);
                var to = key switch { Key.Home => low, Key.End => c.Look.Max, Key.PageUp => c.Number - (long)way * c.Look.LargeChange, Key.PageDown => c.Number + (long)way * c.Look.LargeChange, _ => c.Number + (long)step * way * c.Look.SmallChange };
                Act(r => r.Slide(c, (int)Math.Clamp(to, int.MinValue, int.MaxValue), false));
                return true;
            case VbaControlKind.OptionButton when step != 0:
                // Among those that belong together, and the one that is come to is chosen.
                var all = LiveForm.Ordered(c.On!).Where(x => x.Kind == VbaControlKind.OptionButton && x.TakesKeys && x.Look.GroupName.Equals(c.Look.GroupName, StringComparison.OrdinalIgnoreCase)).ToList();
                if (all.Count > 1)
                {
                    Act(r => r.Press(all[(all.IndexOf(c) + step + all.Count) % all.Count]));
                }
                return true;
            case VbaControlKind.CommandButton or VbaControlKind.CheckBox or VbaControlKind.ToggleButton when step != 0:
                Act(r => r.Step(form, step < 0));
                return true;
            case VbaControlKind.MultiPage or VbaControlKind.TabStrip when step != 0:
                if (Beside(c, step, false) is { } beside)
                {
                    Act(r => r.Turn(c, beside, false));
                }
                return true;
        }
        return false;
    }

    /// <summary>The next tab that can be used.</summary>
    private static int? Beside(LiveControl c, int step, bool turns)
    {
        var count = c.Look.Tabs.Count;
        for (var n = 1; n < count; n++)
        {
            var at = c.Number + n * step;
            if (!turns && (at < 0 || at >= count))
            {
                return null;
            }
            at = (at % count + count) % count;
            if (c.Look.Tabs[at] is { IsVisible: true, IsEnabled: true })
            {
                return at;
            }
        }
        return null;
    }

    /// <summary>Tab: in the order the author has given, then what only the mouse gets to in Excel, and from the beginning again.</summary>
    private void Step(FormBody body, LiveControl? extra, bool back)
    {
        var extras = body.Extras;
        var at = extra is null ? -1 : extras.IndexOf(extra);
        if (at < 0)
        {
            var next = body.Form.Next(body.Form.Focus, back, out var turned);
            if (extras.Count == 0 || next is not null && !turned)
            {
                Act(r => r.Step(body.Form, back));
                return;
            }
            at = back ? extras.Count - 1 : 0;
        }
        else
        {
            at += back ? -1 : 1;
        }
        if (at >= 0 && at < extras.Count)
        {
            body.Of(extras[at])?.Keys.Focus();
            return;
        }
        if (body.Form.Next(null, back) is { } first)
        {
            _focused = null;
            if (first == body.Form.Focus)
            {
                Quietly(() => Settle(body.Form));
            }
            else
            {
                Act(r => r.Go(first));
            }
        }
    }

    private Action? ByLetter(LiveForm form, string letter)
    {
        if (form.ByLetter(letter) is { } c)
        {
            return c.Kind is VbaControlKind.CommandButton or VbaControlKind.CheckBox or VbaControlKind.OptionButton or VbaControlKind.ToggleButton ? () => Act(r => r.Press(c)) : () => Act(r => r.Go(c));
        }
        foreach (var tabs in form.All.Where(x => x.Kind is VbaControlKind.MultiPage or VbaControlKind.TabStrip && x.IsUsable))
        {
            var at = tabs.Look.Tabs.ToList().FindIndex(t => t.Accelerator.Equals(letter, StringComparison.CurrentCultureIgnoreCase));
            if (at >= 0)
            {
                return () => Act(r => r.Turn(tabs, at, true));
            }
        }
        return null;
    }

    /// <summary>Letters that were not typed as they are: a macro has changed them, or they stand for a key.</summary>
    private void Insert(LiveControl c, string letters)
    {
        if (c.Look.IsLocked || c.Look.MaxLength > 0 && c.Text.Length - c.SelLength + letters.Length > c.Look.MaxLength)
        {
            return;
        }
        var (start, end) = (Math.Clamp(c.SelStart, 0, c.Text.Length), Math.Clamp(c.SelStart + c.SelLength, 0, c.Text.Length));
        Act(r => r.Write(c, c.Text[..start] + letters + c.Text[end..], start + letters.Length, 0));
    }

    private void OnLetters(object sender, TextCompositionEventArgs e)
    {
        if (IsStopped || _shown?.Form.Focus is not { } c || !IsInside())
        {
            e.Handled |= IsInside();
            return;
        }
        if (e.Text.Length == 0 || char.IsControl(e.Text[0]))
        {
            return;
        }
        if (IsLate)
        {
            var letters = e.Text;
            _last = Key.None;
            Keep(() =>
            {
                if (!_isDropped)
                {
                    TypeAgain(letters);
                }
                _isDropped = false;
            });
            e.Handled = true;
            return;
        }
        _last = Key.None;
        e.Handled = Type(c, e.Text);
    }

    /// <summary>Letters are typed; true when Windows has nothing more to do with them.</summary>
    public bool Type(LiveControl c, string letters)
    {
        if (Hears(c, "KeyPress") && !_isAsked)
        {
            var code = _runner.NumberOf(letters[0]);
            VbaKey? asked = null;
            Act(r => (asked = r.Key(c, "KeyPress", code)) is not null);
            if (asked is { IsDone: false })
            {
                Decide(asked, () =>
                {
                    if (asked.Code != 0 && c.Form.Focus == c)
                    {
                        _isAsked = true;
                        try
                        {
                            TypeAgain(asked.Code == code ? letters : _runner.LetterOf(asked.Code).ToString());
                        }
                        finally
                        {
                            _isAsked = false;
                        }
                    }
                });
                return true;
            }
            if (asked is null || asked.Code == 0 || _waiting is null || c.Form.Focus != c)
            {
                return true;
            }
            if (asked.Code != code)
            {
                letters = _runner.LetterOf(asked.Code).ToString();
                if (c.Kind == VbaControlKind.TextBox || c is { Kind: VbaControlKind.ComboBox, Look.OnlyChooses: false })
                {
                    Insert(c, letters);
                    return true;
                }
            }
        }
        if (c.Kind == VbaControlKind.ListBox && letters != " " || c is { Kind: VbaControlKind.ComboBox, Look.OnlyChooses: true })
        {
            var isQuick = Environment.TickCount64 - _soughtAt < 900 && _sought.Length > 0 && !letters.Equals(_sought, StringComparison.CurrentCultureIgnoreCase);
            (_sought, _soughtAt) = (isQuick ? _sought + letters : letters, Environment.TickCount64);
            Act(r => r.Seek(c, _sought));
            return true;
        }
        return false;
    }

    private string _sought = "";
    private long _soughtAt;

    private void OnKeyUp(object sender, KeyEventArgs e)
    {
        if (!IsShut && _shown?.Form is { } form && (form.Focus ?? form.Window) is var c && Hears(c, "KeyUp") && IsInside())
        {
            Act(r => r.Key(c, "KeyUp", KeyInterop.VirtualKeyFromKey(e.Key == Key.System ? e.SystemKey : e.Key), Shift(Keyboard.Modifiers)) is not null);
        }
    }

    private void OnPress(object sender, MouseButtonEventArgs e)
    {
        _refused = null;
        var source = e.OriginalSource as DependencyObject;
        if (_open is { } open && !IsPart(source, _drop) && !IsPart(source, open.Element))
        {
            CloseList(true);
        }
        if (IsShut && !_tools.Exists(t => IsPart(source, t)) && !(WillPause && _shown is { } body && body.Form.All.Any(c => c.Kind is VbaControlKind.CommandButton && body.Of(c) is { } piece && IsPart(source, piece.Element))))
        {
            // What is pressed while the macro is at work does not count, and is not kept for later: many people press again when nothing seems to happen. What is typed after it was meant for
            // another place then.
            e.Handled = _isMissed = true;
        }
    }

    private static bool IsPart(DependencyObject? of, Visual whole) => of is Visual v && (ReferenceEquals(v, whole) || whole.IsAncestorOf(v)) || of is FrameworkContentElement { Parent: { } parent } && IsPart(parent, whole);

    // ---- The list of a box ----

    public bool IsOpen(ComboPiece box) => _open == box;

    public void Toggle(ComboPiece box)
    {
        if (_syncing > 0 || IsShut)
        {
            return;
        }
        if (_open == box)
        {
            CloseList(true);
            return;
        }
        if (box.C.Form.Focus != box.C)
        {
            Act(r => r.Go(box.C));
        }
        if (box.C.Form.Focus != box.C || !box.C.IsUsable || box.C.Look.IsLocked)
        {
            return;
        }
        // Some macros only fill the list now.
        Act(r => r.Drop(box.C));
        Open(box);
    }

    public void Open(ComboPiece box)
    {
        if (_open == box || _shown is null)
        {
            return;
        }
        CloseList(false);
        if (!_room.IsAncestorOf(box.Element))
        {
            // Its page has just come to the front, and is not there yet.
            UpdateLayout();
        }
        if (!_room.IsAncestorOf(box.Element))
        {
            return;
        }
        var (c, look) = (box.C, box.C.Look);
        _open = box;
        Quietly(() =>
        {
            var width = Math.Clamp(look.ListWidth > 0 ? look.ListWidth : look.Width, 20, 2_000);
            var widths = FormRow.Widths(c, width - 14);
            _dropList.ItemTemplate = FormRow.Template(widths, 1);
            (_dropList.FontFamily, _dropList.FontSize, _dropList.FontWeight) = (FontNames.Family(look.Font.Name), Math.Clamp(look.Font.Size, 1, 400), look.Font.IsBold ? FontWeights.Bold : FontWeights.Normal);
            (_dropList.Background, _dropList.Foreground) = (_shown.Ground(look) is SolidColorBrush { Color.A: 255 } ground ? ground : Appearance.Brush("MxCardBrush"), _shown.Ink(c));
            _dropList.BorderThickness = new Thickness(0);
            _dropList.ItemsSource = FormRow.All(c);
            _dropList.SelectedIndex = c.Row < c.RowCount ? c.Row : -1;
            AutomationProperties.SetName(_dropList, FormBody.NameOf(c));
            _drop.Visibility = Visibility.Visible;
            _drop.LayoutTransform = new ScaleTransform(Scale, Scale);
            _drop.Width = width;
            var place = box.Element.TransformToVisual(_over).TransformBounds(new Rect(box.Element.RenderSize));
            var (below, above) = (_over.ActualHeight - place.Bottom - 4, place.Top - 4);
            _drop.MaxHeight = Math.Max(30, Math.Min(Math.Clamp(look.ListRows, 1, 40) * (look.Font.Size * 1.35 + 4) + 4, Math.Max(below, above) / Scale));
            _drop.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var height = _drop.DesiredSize.Height;
            Canvas.SetLeft(_drop, Math.Max(0, Math.Min(place.Left, _over.ActualWidth - width * Scale)));
            Canvas.SetTop(_drop, height <= below || below >= above ? place.Bottom : place.Top - height);
            if (_dropList.SelectedItem is { } item)
            {
                _dropList.ScrollIntoView(item);
            }
        });
    }

    private void CloseList(bool tells)
    {
        if (_open is not { } box)
        {
            return;
        }
        _open = null;
        _drop.Visibility = Visibility.Collapsed;
        _dropList.ItemsSource = null;
        if (tells)
        {
            Act(r => r.Drop(box.C));
        }
    }

    private void Choose(int row)
    {
        if (_open is { } box)
        {
            var c = box.C;
            Act(r => r.Choose(c, row));
            CloseList(true);
        }
    }

    /// <summary>While the list is open the keys go through it; nothing is chosen before Enter.</summary>
    private bool InList(Key key)
    {
        var count = _dropList.Items.Count;
        switch (key)
        {
            case Key.Up or Key.Down or Key.PageUp or Key.PageDown or Key.Home or Key.End when count > 0:
                var now = _dropList.SelectedIndex;
                _dropList.SelectedIndex = Math.Clamp(key switch { Key.Up => now - 1, Key.Down => now + 1, Key.PageUp => now - 8, Key.PageDown => now + 8, Key.Home => 0, _ => count - 1 }, 0, count - 1);
                _dropList.ScrollIntoView(_dropList.SelectedItem);
                Live.SetSetting(_whose, AutomationLiveSetting.Off);
                return true;
            case Key.Enter or Key.Tab:
                var row = _dropList.SelectedIndex;
                if (row >= 0 && row != _open!.C.Row)
                {
                    Choose(row);
                }
                else
                {
                    CloseList(true);
                }
                // With Tab it goes on to the next one, too.
                return key == Key.Enter;
            case Key.Escape or Key.F4:
                CloseList(true);
                return true;
            default:
                return false;
        }
    }

    // ---- How large ----

    private Button Tool(char glyph, string name, Action press)
    {
        var button = new Button { Content = new Symbol { Glyph = glyph.ToString(), Size = 20 }, ToolTip = Loc.Get(name), MinWidth = 46, MinHeight = 42, Margin = new Thickness(4, 0, 0, 0), Padding = new Thickness(6, 2, 6, 2) };
        button.SetResourceReference(StyleProperty, "SecondaryButton");
        AutomationProperties.SetName(button, Loc.Get(name));
        button.Click += (_, _) => press();
        _tools.Add(button);
        return button;
    }

    private void Enlarge(double by)
    {
        CloseList(false);
        _larger = Math.Clamp(_larger * by, 0.5, 4);
        Fit();
    }

    /// <summary>As large as there is room for, though not larger than the rest of the program; never smaller than in Excel, then it is scrolled.</summary>
    private void Fit()
    {
        if (_shown is not { } body || _room.ActualWidth < 50 || _room.ActualHeight < 50)
        {
            return;
        }
        var (width, height) = (Math.Max(100, _room.ActualWidth - 60), Math.Max(80, _room.ActualHeight - 24 - 22 - 60 - 62));
        var fit = Math.Min(width / body.Width, height / body.Height);
        Scale = Math.Clamp(fit, 96.0 / 72, 2.4) * _larger;
        if (body.LayoutTransform is not ScaleTransform t || t.ScaleX != Scale)
        {
            body.LayoutTransform = new ScaleTransform(Scale, Scale);
        }
        (_scroll.MaxWidth, _scroll.MaxHeight) = (_room.ActualWidth - 56, height);
        _title.MaxWidth = _whose.MaxWidth = Math.Max(150, Math.Min(width - 170, Math.Max(260, body.Width * Scale - 170)));
    }

    /// <summary>The window of the program is to be closed, or the button at the corner was pressed: first the macro is asked, as in Excel.</summary>
    public void AskToClose()
    {
        if (_shown is not { } body)
        {
            return;
        }
        if (!IsShut)
        {
            CloseList(false);
            Act(r => r.Close(body.Form));
        }
        else if (WillPause && _kept != body.Form.Window)
        {
            // Like any other button: with the next pause of the macro.
            _kept = body.Form.Window;
            Keep(() =>
            {
                _kept = null;
                CloseList(false);
                Act(r => r.Close(body.Form));
            });
        }
    }
}
