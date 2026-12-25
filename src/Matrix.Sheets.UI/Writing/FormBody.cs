// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Matrix.Sheets.Model;
using Matrix.Sheets.Vba.Forms;
using GridPanel = System.Windows.Controls.Grid;

namespace Matrix.Sheets.UI.Writing;

/// <summary>
/// The inside of a window of a macro, with real things to press and to type into, in points, each where its author has put it. What is in them is always what the running macro says
/// (<see cref="LiveForm"/>); what the user does is told to the <see cref="FormStage"/>, and comes back from there.
/// </summary>
internal sealed class FormBody : Canvas
{
    private readonly Dictionary<LiveControl, FormPiece> _pieces = [];
    private readonly Dictionary<Color, Brush> _brushes = [];
    private readonly ScrollViewer? _scroll;
    private readonly Canvas _canvas = new() { ClipToBounds = true };
    private long _seen = -1;

    public FormBody(FormStage stage, LiveForm form)
    {
        (Stage, Form, Draws) = (stage, form, new FormPicture(form.Design));
        ClipToBounds = true;
        // The window itself hears that it is pressed where nothing stands on it.
        _canvas.Background = Brushes.Transparent;
        Listen(_canvas, form.Window);
        if (form.Window.Look.ScrollBars != 0)
        {
            _scroll = Scrolled(form.Window, _canvas);
            Children.Add(_scroll);
        }
        else
        {
            Children.Add(_canvas);
        }
        AutomationProperties.SetAutomationId(this, form.Name);
    }

    public FormStage Stage { get; }

    public LiveForm Form { get; }

    /// <summary>What knows how pages and frames are laid out, and draws the pictures.</summary>
    public FormPicture Draws { get; }

    public FormPiece? Of(LiveControl c) => _pieces.GetValueOrDefault(c);

    /// <summary>Words and pictures with a macro behind them. In Excel only the mouse gets there; here Tab does as well, behind everything else.</summary>
    public List<LiveControl> Extras => [.. Form.All.Where(c => c.Kind is VbaControlKind.Label or VbaControlKind.Image && c.IsUsable && Stage.Hears(c, "Click"))];

    /// <summary>Shows everything as it is now.</summary>
    public void Sync()
    {
        var look = Form.Window.Look;
        if (_seen != Form.Window.Version)
        {
            _seen = Form.Window.Version;
            (Width, Height) = (Math.Clamp(look.Width, 40, 4000), Math.Clamp(look.Height, 20, 4000));
            Background = Ground(look);
            (((FrameworkElement?)_scroll ?? _canvas).Width, ((FrameworkElement?)_scroll ?? _canvas).Height) = (Width, Height);
            if (_scroll is not null)
            {
                (_canvas.Width, _canvas.Height) = (Math.Max(look.ScrollWidth, Width), Math.Max(look.ScrollHeight, Height));
                _scroll.ScrollToVerticalOffset(look.ScrollTop);
                _scroll.ScrollToHorizontalOffset(look.ScrollLeft);
            }
            _canvas.LayoutTransform = look.Zoom == 100 ? Transform.Identity : new ScaleTransform(look.Zoom / 100.0, look.Zoom / 100.0);
            _canvas.Background = look.Picture is null ? Brushes.Transparent : new DrawingBrush(Drawn(look, Width, Height)) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top, ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, Width, Height), ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, Width, Height) };
        }
        Fill(Form.Window, _canvas);
        foreach (var gone in _pieces.Keys.Where(c => !IsThere(c)).ToList())
        {
            _pieces.Remove(gone);
        }
    }

    private bool IsThere(LiveControl c)
    {
        for (var x = c; x.On is { } on; x = on)
        {
            if (!on.Children.Contains(x))
            {
                return false;
            }
        }
        return true;
    }

    private DrawingGroup Drawn(VbaControl look, double width, double height)
    {
        var made = new DrawingGroup();
        using (var dc = made.Open())
        {
            Draws.Fill(dc, look, new Rect(0, 0, width, height));
        }
        return made;
    }

    /// <summary>Puts what stands on something onto its canvas: the first one at the bottom.</summary>
    public void Fill(LiveControl on, Canvas into)
    {
        var wanted = on.Children.Where(c => c.Kind != VbaControlKind.Other).ToList();
        for (var i = 0; i < wanted.Count; i++)
        {
            if (!_pieces.TryGetValue(wanted[i], out var piece))
            {
                _pieces[wanted[i]] = piece = FormPiece.For(this, wanted[i]);
            }
            if (i >= into.Children.Count || into.Children[i] != piece.Element)
            {
                into.Children.Remove(piece.Element);
                into.Children.Insert(i, piece.Element);
            }
            piece.Sync();
        }
        if (into.Children.Count > wanted.Count)
        {
            into.Children.RemoveRange(wanted.Count, into.Children.Count - wanted.Count);
        }
    }

    /// <summary>A mouse over a part of the window: some macros want to know everything about it.</summary>
    public void Listen(FrameworkElement element, LiveControl c)
    {
        _heard[element] = c;
        void Tell(string name, MouseEventArgs e, int button)
        {
            if (Stage.Hears(c, name) && IsFor(c, e))
            {
                var at = e.GetPosition(element);
                Stage.Act(r => r.Mouse(c, name, button, FormStage.Shift(Keyboard.Modifiers), at.X, at.Y));
            }
        }
        element.PreviewMouseDown += (_, e) => Tell("MouseDown", e, ButtonOf(e.ChangedButton));
        element.PreviewMouseUp += (_, e) => Tell("MouseUp", e, ButtonOf(e.ChangedButton));
        element.MouseMove += (_, e) => Tell("MouseMove", e, (e.LeftButton == MouseButtonState.Pressed ? 1 : 0) | (e.RightButton == MouseButtonState.Pressed ? 2 : 0) | (e.MiddleButton == MouseButtonState.Pressed ? 4 : 0));
        if (c.Kind is VbaControlKind.Form or VbaControlKind.Frame)
        {
            element.MouseLeftButtonUp += (_, e) =>
            {
                if (Stage.Hears(c, "Click") && IsFor(c, e))
                {
                    Stage.Act(r => r.Press(c));
                }
            };
        }
        if (c.Kind is not (VbaControlKind.CommandButton or VbaControlKind.CheckBox or VbaControlKind.OptionButton or VbaControlKind.ToggleButton or VbaControlKind.Label or VbaControlKind.Image))
        {
            element.MouseLeftButtonDown += (_, e) => Twice(e);
            element.PreviewMouseLeftButtonDown += (_, e) =>
            {
                // Boxes for texts and lists keep it for themselves.
                if (c.Kind is VbaControlKind.TextBox or VbaControlKind.ComboBox or VbaControlKind.ListBox)
                {
                    Twice(e);
                }
            };
        }

        void Twice(MouseButtonEventArgs e)
        {
            if (e.ClickCount == 2 && Stage.Hears(c, "DblClick") && IsFor(c, e))
            {
                // The line under the mouse is chosen first.
                Dispatcher.BeginInvoke(() => Stage.Act(r => r.PressTwice(c)), System.Windows.Threading.DispatcherPriority.Input);
            }
        }
    }

    /// <summary>What shows a control, and which one it is.</summary>
    private readonly Dictionary<object, LiveControl> _heard = new(ReferenceEqualityComparer.Instance);

    /// <summary>Only what is right under the mouse hears of it, not what that stands on.</summary>
    private bool IsFor(LiveControl c, RoutedEventArgs e)
    {
        for (var at = e.OriginalSource as DependencyObject; at is not null; at = at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at))
        {
            if (_heard.TryGetValue(at, out var nearest))
            {
                return nearest == c;
            }
        }
        return true;
    }

    private static int ButtonOf(MouseButton b) => b switch { MouseButton.Left => 1, MouseButton.Right => 2, MouseButton.Middle => 4, _ => 0 };

    /// <summary>Something with bars at its edges.</summary>
    public static ScrollViewer Scrolled(LiveControl c, Canvas canvas) => new()
    {
        Content = canvas, Focusable = false, HorizontalScrollBarVisibility = (c.Look.ScrollBars & 1) != 0 ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = (c.Look.ScrollBars & 2) != 0 ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled,
    };

    // ---- Colours: the usual ones of Windows are those of this program, so a window is dark when the program is; what its author has chosen stays, as long as it can be read ----

    private static string KeyOf(uint color, string otherwise) => (color & 0xFF) switch { 5 => "MxCardBrush", 0x0F or 0x04 or 0x16 => "MxWindowBrush", 8 or 0x12 or 7 or 9 => "MxTextBrush", 0x0D or 2 => "MxAccentBrush", 0x0E => "MxOnAccentBrush", 0x11 => "MxSubtleTextBrush", 6 or 0x10 or 0x15 => "MxBorderBrush", _ => otherwise };

    private static Color ColorOf(uint color, string otherwise)
    {
        if ((color & 0x80000000) != 0)
        {
            return Appearance.ColorOf(KeyOf(color, otherwise));
        }
        var (red, green, blue) = VbaColors.Of(color);
        return Color.FromRgb(red, green, blue);
    }

    private Brush Of(Color color)
    {
        if (!_brushes.TryGetValue(color, out var brush))
        {
            _brushes[color] = brush = new SolidColorBrush(color);
            brush.Freeze();
        }
        return brush;
    }

    public Brush Ground(VbaControl look) => look.IsTransparent ? Brushes.Transparent : Of(ColorOf(look.BackColor, "MxWindowBrush"));

    public Brush Line(VbaControl look) => Of(ColorOf(look.BorderColor, "MxBorderBrush"));

    /// <summary>The colour of words, on what is behind them.</summary>
    public Brush Ink(LiveControl c)
    {
        var ground = c;
        while (ground.Look.IsTransparent && ground.On is { } on)
        {
            ground = on;
        }
        var (ink, behind) = (ColorOf(c.Look.ForeColor, "MxTextBrush"), ColorOf(ground.Look.BackColor, "MxWindowBrush"));
        static Rgb R(Color x) => new(x.R << 16 | x.G << 8 | x.B);
        // Words in the colour of their ground are meant not to be seen.
        return Of(ink == behind || Rgb.Contrast(R(ink), R(behind)) >= 4.5 ? ink : Rgb.Contrast(Rgb.White, R(behind)) > Rgb.Contrast(Rgb.Black, R(behind)) ? Colors.White : Colors.Black);
    }

    // ---- What is read aloud ----

    /// <summary>What something is called for those who hear the window: its own words, or those that stand beside it or above it.</summary>
    public static string NameOf(LiveControl c)
    {
        if (c.Look.Caption.Length > 0)
        {
            return c.Look.Caption.ReplaceLineEndings(" ");
        }
        var (near, words) = (double.MaxValue, "");
        foreach (var label in c.On?.Children.Where(x => x is { Kind: VbaControlKind.Label, Look: { IsVisible: true, Caption.Length: > 0 } }) ?? [])
        {
            var (l, me) = (label.Look, c.Look);
            var isBeside = l.Left + l.Width <= me.Left + 6 && l.Top < me.Top + me.Height && l.Top + l.Height > me.Top;
            var isAbove = l.Top + l.Height <= me.Top + 6 && l.Left < me.Left + me.Width && l.Left + l.Width > me.Left;
            var far = isBeside ? me.Left - l.Left - l.Width : isAbove ? me.Top - l.Top - l.Height + 4 : double.MaxValue;
            if (far < near && far < 90)
            {
                (near, words) = (far, l.Caption);
            }
        }
        return words.Length > 0 ? words.ReplaceLineEndings(" ").Trim().TrimEnd(':') : c.Look.Tip.Length > 0 ? c.Look.Tip : Loc.Get("VbaControl_" + c.Kind) + " " + c.Name;
    }
}

/// <summary>One thing on an open window.</summary>
internal abstract class FormPiece(FormBody body, LiveControl of)
{
    private long _seen = -1;

    protected FormBody Body => body;

    internal FormStage Stage => body.Stage;

    public LiveControl C => of;

    protected VbaControl Look => of.Look;

    /// <summary>What stands on the window.</summary>
    public abstract FrameworkElement Element { get; }

    /// <summary>What the keyboard goes to.</summary>
    public virtual FrameworkElement Keys => Element;

    public static FormPiece For(FormBody body, LiveControl c)
    {
        FormPiece made = c.Kind switch
        {
            VbaControlKind.TextBox => new TextPiece(body, c), VbaControlKind.ComboBox => new ComboPiece(body, c), VbaControlKind.ListBox => new ListPiece(body, c), VbaControlKind.CommandButton => new ButtonPiece(body, c, new Button()),
            VbaControlKind.CheckBox => new ButtonPiece(body, c, new CheckBox()), VbaControlKind.OptionButton => new ButtonPiece(body, c, new RadioButton { GroupName = Guid.NewGuid().ToString("N") }), VbaControlKind.ToggleButton => new ButtonPiece(body, c, new ToggleButton()),
            VbaControlKind.Frame => new FramePiece(body, c), VbaControlKind.MultiPage or VbaControlKind.TabStrip => new TabsPiece(body, c), VbaControlKind.ScrollBar => new BarPiece(body, c), VbaControlKind.SpinButton => new SpinPiece(body, c), _ => new WordsPiece(body, c),
        };
        body.Listen(made.Element, c);
        AutomationProperties.SetAutomationId(made.Keys, c.Name);
        made.Element.GotFocus += (_, e) =>
        {
            if (made.Element != e.OriginalSource && c.IsHolder && e.OriginalSource is not TabItem)
            {
                // Something on it will tell that itself.
                return;
            }
            body.Stage.Came(c);
        };
        return made;
    }

    public void Sync()
    {
        if (_seen != of.Version)
        {
            _seen = of.Version;
            var e = Element;
            Canvas.SetLeft(e, Look.Left);
            Canvas.SetTop(e, Look.Top);
            (e.Width, e.Height) = (Math.Clamp(Look.Width, 0, 4000), Math.Clamp(Look.Height, 0, 4000));
            e.Visibility = Look.IsVisible ? Visibility.Visible : Visibility.Collapsed;
            e.IsEnabled = Look.IsEnabled;
            e.ToolTip = Look.Tip.Length > 0 ? Look.Tip : null;
            Letters(Keys);
            AutomationProperties.SetName(Keys, FormBody.NameOf(of));
            AutomationProperties.SetHelpText(Keys, Look.Tip);
            Update();
        }
        SyncInside();
    }

    protected abstract void Update();

    /// <summary>What stands on it.</summary>
    protected virtual void SyncInside()
    {
    }

    protected void Letters(FrameworkElement e)
    {
        var f = Look.Font;
        e.SetValue(TextElement.FontFamilyProperty, FontNames.Family(f.Name));
        e.SetValue(TextElement.FontSizeProperty, Math.Clamp(f.Size, 1, 400));
        e.SetValue(TextElement.FontWeightProperty, f.IsBold ? FontWeights.Bold : FontWeights.Normal);
        e.SetValue(TextElement.FontStyleProperty, f.IsItalic ? FontStyles.Italic : FontStyles.Normal);
        e.SetValue(TextElement.ForegroundProperty, Body.Ink(of));
    }

    /// <summary>The words on something, with a line under the letter that leads to it, and its picture.</summary>
    protected UIElement Words(int align, string? caption = null, string? letter = null, object? shown = null)
    {
        // The same words go on with another text: what a macro counts on them stays on the screen meanwhile.
        var words = shown is TextBlock old && Look.Picture is null ? old : new TextBlock();
        words.Inlines.Clear();
        (words.TextWrapping, words.TextDecorations) = (Look.WrapsWords && caption is null ? TextWrapping.Wrap : TextWrapping.NoWrap, null);
        words.TextAlignment = align switch { 2 => TextAlignment.Center, 3 => TextAlignment.Right, _ => TextAlignment.Left };
        if (Look.Font.IsUnderlined || Look.Font.IsStruck)
        {
            words.TextDecorations = [.. Look.Font.IsUnderlined ? TextDecorations.Underline : [], .. Look.Font.IsStruck ? TextDecorations.Strikethrough : []];
        }
        var (text, key) = (caption ?? Look.Caption, letter ?? Look.Accelerator);
        text = text.Length > 10_000 ? text[..10_000] : text;
        var at = key.Length == 0 ? -1 : text.IndexOf(key, StringComparison.Ordinal) is >= 0 and var exact ? exact : text.IndexOf(key, StringComparison.OrdinalIgnoreCase);
        if (at < 0)
        {
            words.Text = text;
        }
        else
        {
            words.Inlines.Add(new Run(text[..at]));
            words.Inlines.Add(new System.Windows.Documents.Underline(new Run(text.Substring(at, 1))));
            words.Inlines.Add(new Run(text[(at + 1)..]));
        }
        if (caption is not null || Look.Picture is null || Body.Draws.PictureOf(Look) is not var (image, size))
        {
            return words;
        }
        var picture = new Image { Source = image, Width = size.Width, Height = size.Height, Stretch = Stretch.Fill };
        if (Look.Caption.Length == 0)
        {
            return picture;
        }
        words.VerticalAlignment = VerticalAlignment.Center;
        if (Look.PicturePosition >= 12)
        {
            return new GridPanel { Children = { picture, words } };
        }
        var both = new DockPanel();
        DockPanel.SetDock(picture, (Look.PicturePosition / 3) switch { 0 => Dock.Left, 1 => Dock.Right, 2 => Dock.Top, _ => Dock.Bottom });
        picture.Margin = new Thickness(1);
        both.Children.Add(picture);
        both.Children.Add(words);
        return both;
    }

    internal Style Style(string key) => (Style)Stage.Resources[key];
}

/// <summary>Words, or a picture. Those with a macro behind them can be pressed.</summary>
internal sealed class FormWords : ButtonBase
{
    public bool IsPressable
    {
        get;
        set => (field, Focusable, Cursor) = (value, value, value ? Cursors.Hand : null);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(FormWords words) : ButtonBaseAutomationPeer(words), IInvokeProvider
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => words.IsPressable ? AutomationControlType.Button : words.Content is TextBlock ? AutomationControlType.Text : AutomationControlType.Image;

        protected override string GetClassNameCore() => nameof(FormWords);

        public override object? GetPattern(PatternInterface patternInterface) => patternInterface == PatternInterface.Invoke && words.IsPressable ? this : base.GetPattern(patternInterface);

        public void Invoke() => words.Dispatcher.BeginInvoke(words.OnClick);
    }
}

internal sealed class WordsPiece : FormPiece
{
    private readonly FormWords _words = new();
    private bool _isTwice;

    public WordsPiece(FormBody body, LiveControl c) : base(body, c)
    {
        _words.Style = Style("FormWords");
        _words.PreviewMouseLeftButtonDown += (_, e) => _isTwice = e.ClickCount == 2;
        _words.Click += (_, _) =>
        {
            var twice = _isTwice && Stage.Hears(c, "DblClick");
            _isTwice = false;
            Stage.Act(r => twice ? r.PressTwice(c) : r.Press(c));
        };
    }

    public override FrameworkElement Element => _words;

    protected override void Update()
    {
        _words.Background = Body.Ground(Look);
        _words.BorderBrush = Look.SpecialEffect != 0 ? Appearance.Brush("MxBorderBrush") : Body.Line(Look);
        _words.BorderThickness = new Thickness(Look.HasBorder || Look.SpecialEffect != 0 ? 0.75 : 0);
        if (Look.SizesItself && C.Kind == VbaControlKind.Label)
        {
            // As large as its words are, as far as they are not broken into lines.
            (_words.Width, _words.Height) = (Look.WrapsWords ? _words.Width : double.NaN, double.NaN);
        }
        if (C.Kind == VbaControlKind.Image)
        {
            _words.Content = new Drawn(Body.Draws, Look);
        }
        else
        {
            _words.VerticalContentAlignment = VerticalAlignment.Top;
            _words.Content = Words(Look.TextAlign, shown: _words.Content);
        }
    }

    protected override void SyncInside() => _words.IsPressable = Stage.Hears(C, "Click");

    private sealed class Drawn(FormPicture draws, VbaControl look) : FrameworkElement
    {
        protected override void OnRender(DrawingContext dc) => draws.Fill(dc, look, new Rect(RenderSize));
    }
}

/// <summary>Buttons of all kinds, and boxes to tick.</summary>
internal sealed class ButtonPiece : FormPiece
{
    private readonly ButtonBase _button;
    private bool _isTwice;

    public ButtonPiece(FormBody body, LiveControl c, ButtonBase button) : base(body, c)
    {
        _button = button;
        _button.Style = Style(c.Kind switch { VbaControlKind.CheckBox => "FormCheck", VbaControlKind.OptionButton => "FormRadio", _ => "FormButton" });
        _button.PreviewMouseLeftButtonDown += (_, e) =>
        {
            _isTwice = e.ClickCount == 2;
            // One that leaves the keyboard where it is.
            _button.Focusable = Look.TakesFocus;
        };
        _button.PreviewMouseLeftButtonUp += (_, _) => _button.Dispatcher.BeginInvoke(() => _button.Focusable = true);
        _button.Click += (_, _) =>
        {
            // Many people press everything twice: in Excel, too, the second press of a button is not one more click.
            var isTwice = _isTwice;
            _isTwice = false;
            if (Stage.WasRefused(c))
            {
                // The macro has kept the keyboard where it was: then this is not pressed, either.
                Show();
                return;
            }
            if (isTwice)
            {
                Stage.Act(r => r.PressTwice(c));
            }
            if (c.Kind != VbaControlKind.CommandButton)
            {
                Stage.Act(r => r.Press(c));
            }
            else if (!isTwice)
            {
                Stage.PressOn(c);
            }
            Show();
        };
    }

    public override FrameworkElement Element => _button;

    protected override void Update()
    {
        var isBox = C.Kind is VbaControlKind.CheckBox or VbaControlKind.OptionButton;
        _button.Background = isBox ? Body.Ground(Look) : Look.BackColor == VbaControl.ButtonFace ? Appearance.Brush("MxCardBrush") : Body.Ground(Look);
        _button.Tag = isBox && Look.TextComesFirst ? "right" : null;
        if (!isBox)
        {
            _button.BorderThickness = new Thickness(Look.IsDefault ? 1.75 : 1);
        }
        _button.Content = Words(isBox ? Look.TextAlign : 2, shown: _button.Content);
        Show();
    }

    private void Show()
    {
        if (_button is ToggleButton t)
        {
            t.IsThreeState = true;
            t.IsChecked = C.IsOn;
        }
    }
}

internal sealed class TextPiece : FormPiece
{
    private readonly GridPanel _host = new();
    private TextBox? _box;
    private PasswordBox? _secret;
    private long _marks = -1;

    public TextPiece(FormBody body, LiveControl c) : base(body, c) => Make();

    public override FrameworkElement Element => _host;

    public override FrameworkElement Keys => (FrameworkElement?)_secret ?? _box!;

    private void Make()
    {
        _host.Children.Clear();
        (_box, _secret) = (null, null);
        if (Look.PasswordChar.Length > 0)
        {
            _secret = new PasswordBox { Style = Style("FormSecret") };
            _secret.PasswordChanged += (_, _) => Stage.Act(r => r.Write(C, _secret.Password, _secret.Password.Length, 0), () => Update());
        }
        else
        {
            _box = NewBox(this, () => Update());
        }
        _host.Children.Add(Keys);
        AutomationProperties.SetAutomationId(Keys, C.Name);
    }

    /// <summary>A place for writing that tells the macro what is written there.</summary>
    internal static TextBox NewBox(FormPiece piece, Action undone)
    {
        var (c, stage) = (piece.C, piece.Stage);
        var box = new TextBox { Style = piece.Style("FormBox"), IsReadOnlyCaretVisible = true };
        box.TextChanged += (_, _) => stage.Act(r => r.Write(c, box.Text, box.SelectionStart, box.SelectionLength), undone);
        box.SelectionChanged += (_, _) => stage.Marked(c, box.SelectionStart, box.SelectionLength);
        return box;
    }

    internal static void Show(TextBox box, LiveControl c, FormBody body, ref long marks)
    {
        box.Background = body.Ground(c.Look);
        box.BorderBrush = c.Look.HasBorder ? body.Line(c.Look) : Appearance.Brush("MxBorderBrush");
        box.BorderThickness = new Thickness(c.Look.HasBorder || c.Look.SpecialEffect != 0 ? 0.75 : 0);
        box.TextAlignment = c.Look.TextAlign switch { 2 => TextAlignment.Center, 3 => TextAlignment.Right, _ => TextAlignment.Left };
        box.IsReadOnly = c.Look.IsLocked;
        box.MaxLength = c.Look.MaxLength;
        if (box.Text != c.Text)
        {
            box.Text = c.Text;
        }
        if (marks != c.Marks)
        {
            marks = c.Marks;
            box.Select(Math.Min(c.SelStart, box.Text.Length), Math.Min(c.SelLength, Math.Max(0, box.Text.Length - c.SelStart)));
        }
    }

    protected override void Update()
    {
        if (Look.PasswordChar.Length > 0 != _secret is not null)
        {
            Make();
            Letters(Keys);
            AutomationProperties.SetName(Keys, FormBody.NameOf(C));
        }
        if (_secret is { } secret)
        {
            (secret.Background, secret.BorderBrush, secret.PasswordChar, secret.MaxLength) = (Body.Ground(Look), Appearance.Brush("MxBorderBrush"), Look.PasswordChar[0], Look.MaxLength);
            if (secret.Password != C.Text)
            {
                secret.Password = C.Text;
            }
            return;
        }
        var box = _box!;
        (box.AcceptsReturn, box.TextWrapping, box.VerticalContentAlignment) = (Look.HasLines, Look.HasLines && Look.WrapsWords ? TextWrapping.Wrap : TextWrapping.NoWrap, Look.HasLines ? VerticalAlignment.Stretch : VerticalAlignment.Center);
        box.VerticalScrollBarVisibility = Look.HasLines && (Look.ScrollBars & 2) != 0 ? ScrollBarVisibility.Auto : ScrollBarVisibility.Hidden;
        box.HorizontalScrollBarVisibility = Look.HasLines && (Look.ScrollBars & 1) != 0 && !Look.WrapsWords ? ScrollBarVisibility.Auto : ScrollBarVisibility.Hidden;
        Show(box, C, Body, ref _marks);
    }
}

/// <summary>A line of a list: its words are only asked for when it is seen.</summary>
public sealed class FormRow
{
    private readonly LiveControl _of;

    internal FormRow(LiveControl of, int index) => (_of, Index) = (of, index);

    public int Index { get; }

    public string this[int column] => _of.Shown(Index, column);

    /// <summary>What is read aloud: the columns that can be seen.</summary>
    public override string ToString() => string.Join("; ", Enumerable.Range(0, Math.Clamp(_of.Columns, 1, 100)).Where(i => i >= _of.Look.ColumnWidths.Count || _of.Look.ColumnWidths[i] != 0).Select(i => this[i]).Where(s => s.Length > 0));

    internal static List<FormRow> All(LiveControl of) => [.. Enumerable.Range(0, of.RowCount).Select(i => new FormRow(of, i))];

    /// <summary>How wide the columns are; what is not said shares what is left, but nobody gets less than an inch.</summary>
    internal static double[] Widths(LiveControl of, double room)
    {
        var count = Math.Clamp(of.Columns, 1, 100);
        var given = Enumerable.Range(0, count).Select(i => i < of.Look.ColumnWidths.Count ? of.Look.ColumnWidths[i] : -1).ToArray();
        var open = given.Count(w => w < 0);
        var share = open == 0 ? 0 : count == 1 ? double.NaN : Math.Max(72, (room - given.Where(w => w > 0).Sum()) / open);
        return [.. given.Select(w => w < 0 ? share : w)];
    }

    /// <summary>How a line looks: its columns one beside the other.</summary>
    internal static DataTemplate Template(double[] widths, int align)
    {
        var all = new FrameworkElementFactory(typeof(StackPanel));
        all.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        for (var i = 0; i < widths.Length; i++)
        {
            if (widths[i] == 0)
            {
                continue;
            }
            var one = new FrameworkElementFactory(typeof(TextBlock));
            one.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding($"[{i}]") { Mode = System.Windows.Data.BindingMode.OneTime });
            one.SetValue(FrameworkElement.WidthProperty, widths[i]);
            one.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            one.SetValue(TextBlock.TextAlignmentProperty, align switch { 2 => TextAlignment.Center, 3 => TextAlignment.Right, _ => TextAlignment.Left });
            all.AppendChild(one);
        }
        return new DataTemplate { VisualTree = all };
    }
}

internal sealed class ListPiece : FormPiece
{
    private readonly DockPanel _all = new() { ClipToBounds = false };
    private readonly StackPanel _heads = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(3, 0, 0, 1) };
    private readonly Several _list = new();
    private bool _isMarking;
    private long _rows = -1;
    private string _how = "";

    public ListPiece(FormBody body, LiveControl c) : base(body, c)
    {
        _list.Style = Style("FormList");
        DockPanel.SetDock(_heads, Dock.Top);
        _all.Children.Add(_heads);
        _all.Children.Add(_list);
        _list.SelectionChanged += (_, e) =>
        {
            e.Handled = true;
            if (_isMarking)
            {
                // The macro has chosen these, not the user.
                return;
            }
            if (c.TakesSeveral)
            {
                var chosen = new bool[c.RowCount];
                foreach (var row in _list.SelectedItems.Cast<FormRow>())
                {
                    chosen[row.Index] = true;
                }
                var at = (e.AddedItems.Cast<FormRow>().LastOrDefault() ?? e.RemovedItems.Cast<FormRow>().LastOrDefault())?.Index ?? c.Row;
                Stage.Act(r => r.Choose(c, chosen, at), Select);
            }
            else if (_list.SelectedIndex >= 0)
            {
                Stage.Act(r => r.Choose(c, _list.SelectedIndex), Select);
            }
        };
    }

    public override FrameworkElement Element => _all;

    public override FrameworkElement Keys => _list;

    public ListBox List => _list;

    protected override void Update()
    {
        (_list.Background, _list.BorderBrush) = (Body.Ground(Look), Look.HasBorder ? Body.Line(Look) : Appearance.Brush("MxBorderBrush"));
        _list.SelectionMode = C.TakesSeveral ? Look.MultiSelect == 2 ? SelectionMode.Extended : SelectionMode.Multiple : SelectionMode.Single;
        _list.Tag = C.TakesSeveral || Look.ShowsOptions ? "boxes" : null;
        var widths = FormRow.Widths(C, Look.Width - 8);
        var how = string.Join(';', widths) + "|" + Look.TextAlign;
        if (_how != how)
        {
            _how = how;
            _list.ItemTemplate = FormRow.Template(widths, Look.TextAlign);
        }
        _heads.Children.Clear();
        if (Look.HasColumnHeads && C.Heads is { } heads)
        {
            for (var i = 0; i < widths.Length; i++)
            {
                if (widths[i] != 0)
                {
                    _heads.Children.Add(new TextBlock { Text = i < heads.Count ? heads[i] : "", Width = widths[i], TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = FontWeights.Bold, FontSize = Math.Clamp(Look.Font.Size, 1, 400), Foreground = Body.Ink(C.On!) });
                }
            }
        }
        if (_rows != C.RowsVersion)
        {
            _rows = C.RowsVersion;
            _list.ItemsSource = FormRow.All(C);
        }
        Select();
        if (C.TopRow >= 0 && C.TopRow < _list.Items.Count)
        {
            _list.ScrollIntoView(_list.Items[^1]);
            _list.UpdateLayout();
            _list.ScrollIntoView(_list.Items[C.TopRow]);
        }
    }

    /// <summary>Marks what the macro says is chosen.</summary>
    private void Select()
    {
        if (!C.TakesSeveral)
        {
            if (_list.SelectedIndex != C.Row)
            {
                _list.SelectedIndex = C.Row < _list.Items.Count ? C.Row : -1;
                if (C.Row >= 0 && C.Row < _list.Items.Count)
                {
                    _list.ScrollIntoView(_list.Items[C.Row]);
                }
            }
            return;
        }
        var wanted = _list.Items.Cast<FormRow>().Where(r => C.IsChosen(r.Index)).ToList();
        if (_list.SelectedItems.Count == wanted.Count && _list.SelectedItems.Cast<FormRow>().All(r => C.IsChosen(r.Index)))
        {
            return;
        }
        _isMarking = true;
        try
        {
            // All at once: one by one a list of ten thousand takes a quarter of a minute.
            _list.Mark(wanted);
        }
        finally
        {
            _isMarking = false;
        }
    }

    private sealed class Several : ListBox
    {
        public void Mark(IReadOnlyList<FormRow> rows) => SetSelectedItems(rows);
    }
}

/// <summary>A box that only takes what is in its list: the words that are chosen, and what screen readers have to know of it.</summary>
internal sealed class FormChoice : ButtonBase
{
    public Func<string> Value { get; init; } = () => "";

    public Func<bool> IsOpen { get; init; } = () => false;

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    /// <summary>Something else is chosen now.</summary>
    public void TellValue(string before)
    {
        if (before != Value() && UIElementAutomationPeer.FromElement(this) is { } peer)
        {
            peer.RaisePropertyChangedEvent(ValuePatternIdentifiers.ValueProperty, before, Value());
        }
    }

    private sealed class Peer(FormChoice of) : ButtonBaseAutomationPeer(of), IValueProvider, IExpandCollapseProvider
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ComboBox;

        protected override string GetClassNameCore() => nameof(FormChoice);

        public override object? GetPattern(PatternInterface patternInterface) => patternInterface is PatternInterface.Value or PatternInterface.ExpandCollapse ? this : base.GetPattern(patternInterface);

        public bool IsReadOnly => true;

        public string Value => of.Value();

        public void SetValue(string value) => throw new InvalidOperationException();

        public ExpandCollapseState ExpandCollapseState => of.IsOpen() ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed;

        public void Expand() => Turn(false);

        public void Collapse() => Turn(true);

        private void Turn(bool isOpen)
        {
            if (of.IsOpen() == isOpen)
            {
                of.Dispatcher.BeginInvoke(of.OnClick);
            }
        }
    }
}

internal sealed class ComboPiece : FormPiece
{
    private readonly GridPanel _host = new();
    private readonly Button _arrow = new() { Content = ((char)0xE70D).ToString() };
    private readonly TextBox _box;
    private readonly FormChoice _choice;
    private long _marks = -1, _drops;
    private string _said = "";

    public ComboPiece(FormBody body, LiveControl c) : base(body, c)
    {
        _box = TextPiece.NewBox(this, () => Update());
        _choice = new FormChoice { Style = Style("FormButton"), HorizontalContentAlignment = HorizontalAlignment.Left, Value = () => c.Text, IsOpen = () => Stage.IsOpen(this), Focusable = true };
        _choice.Click += (_, _) => Stage.Toggle(this);
        _arrow.Style = Style("FormArrow");
        _arrow.HorizontalAlignment = HorizontalAlignment.Right;
        _arrow.Click += (_, _) => Stage.Toggle(this);
        AutomationProperties.SetName(_arrow, Loc.Get("VbaForm_OpenList"));
        AutomationProperties.SetAutomationId(_choice, c.Name);
        _host.Children.Add(_box);
        _host.Children.Add(_choice);
        _host.Children.Add(_arrow);
        // Only what is done after it was made counts.
        _drops = c.Drops;
    }

    public override FrameworkElement Element => _host;

    public override FrameworkElement Keys => Look.OnlyChooses ? _choice : _box;

    protected override void Update()
    {
        var hasArrow = Look.ShowDropButton != 0;
        (_box.Visibility, _choice.Visibility, _arrow.Visibility) = (Look.OnlyChooses ? Visibility.Collapsed : Visibility.Visible, Look.OnlyChooses ? Visibility.Visible : Visibility.Collapsed, hasArrow ? Visibility.Visible : Visibility.Collapsed);
        _arrow.Width = Math.Clamp(Look.Height * 0.85, 10, 18);
        _box.Padding = new Thickness(1.5, 0.5, hasArrow ? _arrow.Width + 1 : 1.5, 0.5);
        _box.VerticalContentAlignment = VerticalAlignment.Center;
        TextPiece.Show(_box, C, Body, ref _marks);
        _choice.Background = Body.Ground(Look);
        _choice.Content = new TextBlock { Text = C.Text, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(1, 0, hasArrow ? _arrow.Width : 0, 0) };
        if (_said != C.Text)
        {
            var before = _said;
            _said = C.Text;
            _choice.TellValue(before);
        }
        AutomationProperties.SetHelpText(Keys, (Look.Tip + " " + Loc.Get("VbaForm_ListHint")).Trim());
        if (_drops != C.Drops)
        {
            _drops = C.Drops;
            Stage.Open(this);
        }
    }
}

internal sealed class FramePiece : FormPiece
{
    private readonly GridPanel _all = new();
    private readonly Border _line = new() { CornerRadius = new CornerRadius(2) };
    private readonly TextBlock _words = new() { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(5, 0, 5, 0), Padding = new Thickness(1, 0, 1, 0), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Canvas _canvas = new() { ClipToBounds = true, Background = Brushes.Transparent };
    private readonly GroupBox _group = new();

    public FramePiece(FormBody body, LiveControl c) : base(body, c)
    {
        // A group for those who hear it; it is drawn here.
        _group.Template = new ControlTemplate(typeof(GroupBox)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) };
        _group.Focusable = false;
        _all.Children.Add(_line);
        _all.Children.Add(_words);
        _all.Children.Add(c.Look.ScrollBars != 0 ? FormBody.Scrolled(c, _canvas) : _canvas);
        _group.Content = _all;
        _canvas.MouseLeftButtonUp += (_, e) =>
        {
            if (ReferenceEquals(e.OriginalSource, _canvas) && Stage.Hears(c, "Click"))
            {
                Stage.Act(r => r.Press(c));
            }
        };
    }

    public override FrameworkElement Element => _group;

    protected override void Update()
    {
        var room = Body.Draws.RoomOf(Look, Look.Width, Look.Height);
        _all.Background = Body.Ground(Look);
        _words.Text = Look.Caption;
        _words.Visibility = Look.Caption.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _words.Background = Body.Ground(Look);
        _line.BorderBrush = Look.HasBorder ? Body.Line(Look) : Appearance.Brush("MxBorderBrush");
        _line.BorderThickness = new Thickness(Look.HasBorder || Look.SpecialEffect != 0 ? 0.75 : 0);
        _line.Margin = new Thickness(0, Look.Caption.Length > 0 ? Math.Max(0, room.Y - 0.75) : 0, 0, 0);
        var holder = _canvas.Parent is ScrollViewer s ? (FrameworkElement)s : _canvas;
        holder.Margin = new Thickness(room.X, room.Y, Math.Max(0, Look.Width - room.Right), Math.Max(0, Look.Height - room.Bottom));
        if (holder is ScrollViewer scroll)
        {
            (_canvas.Width, _canvas.Height) = (Math.Max(Look.ScrollWidth, 1), Math.Max(Look.ScrollHeight, 1));
            scroll.ScrollToVerticalOffset(Look.ScrollTop);
            scroll.ScrollToHorizontalOffset(Look.ScrollLeft);
        }
        _canvas.LayoutTransform = Look.Zoom == 100 ? Transform.Identity : new ScaleTransform(Look.Zoom / 100.0, Look.Zoom / 100.0);
    }

    protected override void SyncInside() => Body.Fill(C, _canvas);
}

internal sealed class TabsPiece : FormPiece
{
    private readonly TabControl _tabs = new();
    private bool _isPressed;

    public TabsPiece(FormBody body, LiveControl c) : base(body, c)
    {
        _tabs.Style = Style("FormTabs");
        _tabs.PreviewMouseLeftButtonDown += (_, e) =>
        {
            _isPressed = true;
            if (Owner(e.OriginalSource) is { IsSelected: true } same)
            {
                // The one in front is pressed once more.
                Stage.Act(r => r.Turn(c, _tabs.Items.IndexOf(same), true));
            }
        };
        _tabs.PreviewKeyDown += (_, _) => _isPressed = false;
        _tabs.SelectionChanged += (_, e) =>
        {
            if (!ReferenceEquals(e.OriginalSource, _tabs))
            {
                return;
            }
            e.Handled = true;
            Stage.Act(r => _tabs.SelectedIndex is >= 0 and var i && r.Turn(c, NumberOf(i), _isPressed), Select);
        };
    }

    public override FrameworkElement Element => _tabs;

    public override FrameworkElement Keys => _tabs.SelectedItem as TabItem ?? (FrameworkElement)_tabs;

    private static TabItem? Owner(object? source)
    {
        for (var e = source as DependencyObject; e is not null and not TabControl; e = e is Visual ? VisualTreeHelper.GetParent(e) : LogicalTreeHelper.GetParent(e))
        {
            if (e is TabItem item)
            {
                return item;
            }
        }
        return null;
    }

    private int NumberOf(int place) => _tabs.Items[place] is TabItem { Tag: int n } ? n : place;

    protected override void Update()
    {
        var room = Body.Draws.RoomOf(Look, Look.Width, Look.Height);
        _tabs.Background = Body.Ground(Look);
        _tabs.TabStripPlacement = Look.TabOrientation switch { 1 => Dock.Bottom, 2 => Dock.Left, 3 => Dock.Right, _ => Dock.Top };
        _tabs.Padding = new Thickness(Math.Max(0, room.X - 1.5), Math.Max(0, room.Y - 1.5), Math.Max(0, Look.Width - room.Right - 1.5), Math.Max(0, Look.Height - room.Bottom - 1.5));
        for (var i = 0; i < Look.Tabs.Count; i++)
        {
            var tab = Look.Tabs[i];
            var page = C.Kind == VbaControlKind.MultiPage ? C.Children[i] : null;
            var item = _tabs.Items.Cast<TabItem>().FirstOrDefault(t => page is not null ? t.DataContext == page : t.Tag is int n && n == i);
            if (item is null)
            {
                item = new TabItem { DataContext = page, Content = page is null ? null : new Canvas { ClipToBounds = true, Background = Brushes.Transparent }, Style = Style("FormTab") };
                _tabs.Items.Insert(Math.Min(i, _tabs.Items.Count), item);
            }
            item.Tag = i;
            Letters(item);
            // The one in front has a colour of its own.
            item.ClearValue(TextElement.ForegroundProperty);
            item.Header = Words(1, tab.Caption, tab.Accelerator);
            AutomationProperties.SetName(item, tab.Caption);
            (item.IsEnabled, item.Visibility, item.ToolTip, item.MinWidth) = (tab.IsEnabled, tab.IsVisible && Look.TabStyle != 2 ? Visibility.Visible : Visibility.Collapsed, tab.Tip.Length > 0 ? tab.Tip : null, Look.TabWidth);
            item.Height = Look.TabHeight > 0 ? Look.TabHeight : Look.TabOrientation is 0 or 1 ? Math.Max(1, (Look.TabOrientation == 0 ? room.Y : Look.Height - room.Bottom) - 1.5) : double.NaN;
        }
        foreach (var gone in _tabs.Items.Cast<TabItem>().Where(t => C.Kind == VbaControlKind.MultiPage ? !C.Children.Contains(t.DataContext) : (int)t.Tag >= Look.Tabs.Count).ToList())
        {
            _tabs.Items.Remove(gone);
        }
        Select();
    }

    private void Select() => _tabs.SelectedItem = _tabs.Items.Cast<TabItem>().FirstOrDefault(t => (int)t.Tag == C.Number);

    protected override void SyncInside()
    {
        foreach (var item in _tabs.Items.Cast<TabItem>())
        {
            if (item is { DataContext: LiveControl page, Content: Canvas canvas })
            {
                canvas.Background = page.Look.BackColor == VbaControl.ButtonFace ? Brushes.Transparent : Body.Ground(page.Look);
                Body.Fill(page, canvas);
            }
        }
    }
}

internal sealed class BarPiece : FormPiece
{
    private readonly ScrollBar _bar = new() { Focusable = true, MinWidth = 0, MinHeight = 0 };
    private bool _isMoving;

    public BarPiece(FormBody body, LiveControl c) : base(body, c)
    {
        _bar.PreviewMouseLeftButtonDown += (_, _) => _bar.Focus();
        _bar.Scroll += (_, e) =>
        {
            var value = ValueAt(e.NewValue);
            if (e.ScrollEventType == ScrollEventType.ThumbTrack)
            {
                _isMoving = true;
                Stage.Act(r => r.Slide(c, value, true), Update);
            }
            else if (e.ScrollEventType == ScrollEventType.EndScroll && _isMoving)
            {
                _isMoving = false;
                Stage.Act(r => r.Stopped(c), Update);
            }
            else if (e.ScrollEventType != ScrollEventType.EndScroll)
            {
                Stage.Act(r => r.Slide(c, value, false), Update);
            }
        };
    }

    public override FrameworkElement Element => _bar;

    /// <summary>The two ends can stand the other way round.</summary>
    private int ValueAt(double place) => (int)Math.Round(Look.Max >= Look.Min ? Look.Min + place : Look.Min - place);

    protected override void Update()
    {
        _bar.Orientation = Look.Orientation == 1 || Look.Orientation != 0 && Look.Width > Look.Height ? Orientation.Horizontal : Orientation.Vertical;
        (_bar.Width, _bar.Height) = (Look.Width, Look.Height);
        (_bar.Minimum, _bar.Maximum, _bar.SmallChange, _bar.LargeChange) = (0, Math.Abs((double)Look.Max - Look.Min), Math.Abs((double)Look.SmallChange), Math.Abs((double)Look.LargeChange));
        _bar.ViewportSize = Math.Max(1, _bar.Maximum / 8);
        _bar.Value = Math.Abs((double)C.Number - Look.Min);
    }
}

/// <summary>Two arrows that count up and down.</summary>
internal sealed class FormSpin : ContentControl
{
    public required LiveControl Of { get; init; }

    public required FormStage Stage { get; init; }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    public void TellValue(int before) => UIElementAutomationPeer.FromElement(this)?.RaisePropertyChangedEvent(RangeValuePatternIdentifiers.ValueProperty, (double)before, (double)Of.Number);

    private sealed class Peer(FormSpin spin) : FrameworkElementAutomationPeer(spin), IRangeValueProvider
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Spinner;

        protected override string GetClassNameCore() => nameof(FormSpin);

        public override object? GetPattern(PatternInterface patternInterface) => patternInterface == PatternInterface.RangeValue ? this : base.GetPattern(patternInterface);

        public bool IsReadOnly => false;

        public double Value => spin.Of.Number;

        public double Minimum => Math.Min(spin.Of.Look.Min, spin.Of.Look.Max);

        public double Maximum => Math.Max(spin.Of.Look.Min, spin.Of.Look.Max);

        public double SmallChange => Math.Abs((double)spin.Of.Look.SmallChange);

        public double LargeChange => SmallChange;

        public void SetValue(double value) => spin.Dispatcher.BeginInvoke(() => spin.Stage.Act(r => r.Slide(spin.Of, (int)Math.Round(value), false)));
    }
}

internal sealed class SpinPiece : FormPiece
{
    private readonly FormSpin _spin;
    private readonly UniformGrid _both = new();
    private readonly RepeatButton _one = new(), _two = new();
    private int _said;

    public SpinPiece(FormBody body, LiveControl c) : base(body, c)
    {
        _spin = new FormSpin { Of = c, Stage = body.Stage, Content = _both, Focusable = true, HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
        _spin.FocusVisualStyle = null;
        foreach (var button in new[] { _one, _two })
        {
            button.Style = Style("FormArrow");
            _both.Children.Add(button);
        }
        // The first one is up when they stand one above the other, and back when they stand side by side.
        _one.Click += (_, _) => Stage.Act(r => r.Spin(c, !IsAcross));
        _two.Click += (_, _) => Stage.Act(r => r.Spin(c, IsAcross));
        _spin.PreviewMouseLeftButtonDown += (_, _) => _spin.Focus();
        _spin.GotKeyboardFocus += (_, _) => Ring();
        _spin.LostKeyboardFocus += (_, _) => Ring();
        _said = c.Number;
    }

    private bool IsAcross => Look.Orientation == 1 || Look.Orientation != 0 && Look.Width > Look.Height;

    private static string Glyph(int code) => ((char)code).ToString();

    private void Ring() => _one.BorderBrush = _two.BorderBrush = Appearance.Brush(_spin.IsKeyboardFocused ? "MxTextBrush" : "MxBorderBrush");

    public override FrameworkElement Element => _spin;

    protected override void Update()
    {
        (_both.Rows, _both.Columns) = IsAcross ? (1, 2) : (2, 1);
        (_one.Content, _two.Content) = IsAcross ? (Glyph(0xE76B), Glyph(0xE76C)) : (Glyph(0xE70E), Glyph(0xE70D));
        AutomationProperties.SetName(_one, Loc.Get(IsAcross ? "VbaForm_Less" : "VbaForm_More"));
        AutomationProperties.SetName(_two, Loc.Get(IsAcross ? "VbaForm_More" : "VbaForm_Less"));
        if (_said != C.Number)
        {
            var before = _said;
            _said = C.Number;
            _spin.TellValue(before);
        }
    }
}
