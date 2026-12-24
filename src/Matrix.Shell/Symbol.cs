// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace Matrix.Shell;

/// <summary>
/// The picture on a button: a sign of Windows' symbol font, lines drawn in a 24 × 24 box, or a few letters; under it, if
/// wanted, a bar in a colour (the colour a button would apply).
/// </summary>
public sealed class Symbol : FrameworkElement
{
    private const FrameworkPropertyMetadataOptions Both = FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender;

    public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register(nameof(Glyph), typeof(string), typeof(Symbol), new FrameworkPropertyMetadata(null, Both));
    public static readonly DependencyProperty DataProperty = DependencyProperty.Register(nameof(Data), typeof(Geometry), typeof(Symbol), new FrameworkPropertyMetadata(null, Both));
    public static readonly DependencyProperty LettersProperty = DependencyProperty.Register(nameof(Letters), typeof(string), typeof(Symbol), new FrameworkPropertyMetadata(null, Both));
    public static readonly DependencyProperty BarProperty = DependencyProperty.Register(nameof(Bar), typeof(Brush), typeof(Symbol), new FrameworkPropertyMetadata(null, Both));
    public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(nameof(Size), typeof(double), typeof(Symbol), new FrameworkPropertyMetadata(22.0, Both));
    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(typeof(Symbol), new FrameworkPropertyMetadata(Brushes.Black, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.Inherits));

    private static readonly Typeface SymbolFont = new(new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface LetterFont = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    public string? Glyph { get => (string?)GetValue(GlyphProperty); set => SetValue(GlyphProperty, value); }

    public Geometry? Data { get => (Geometry?)GetValue(DataProperty); set => SetValue(DataProperty, value); }

    public string? Letters { get => (string?)GetValue(LettersProperty); set => SetValue(LettersProperty, value); }

    public Brush? Bar { get => (Brush?)GetValue(BarProperty); set => SetValue(BarProperty, value); }

    public double Size { get => (double)GetValue(SizeProperty); set => SetValue(SizeProperty, value); }

    public Brush Foreground { get => (Brush)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }

    private double BarHeight => Bar is null ? 0 : Math.Round(Size * 0.27);

    private FormattedText Text() => new(Glyph ?? Letters ?? "", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
        Glyph is not null ? SymbolFont : LetterFont, Glyph is not null ? Size : Size * 0.82, Foreground, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    protected override Size MeasureOverride(Size availableSize) => new(Letters is null ? Size : Math.Max(Size, Text().Width), Size + BarHeight);

    protected override void OnRender(DrawingContext dc)
    {
        if (Data is { } data)
        {
            var scale = Size / 24;
            dc.PushTransform(new ScaleTransform(scale, scale));
            dc.DrawGeometry(null, new Pen(Foreground, 1.8) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, data);
            dc.Pop();
        }
        else
        {
            var text = Text();
            dc.DrawText(text, new Point((RenderSize.Width - text.Width) / 2, (Size - text.Height) / 2));
        }
        if (Bar is { } bar)
        {
            dc.DrawRoundedRectangle(bar, new Pen(Foreground, 0.8), new Rect(1, Size + 2, Math.Max(1, RenderSize.Width - 2), BarHeight - 3), 1.5, 1.5);
        }
    }
}

/// <summary>
/// A button that shows a state of the document. Pressing it only carries out its command; what the state is then, the
/// document says, and not the button (the command may have been refused, or may do something else this time).
/// </summary>
public sealed class StateButton : ToggleButton
{
    protected override void OnToggle()
    {
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(StateButton button) : ToggleButtonAutomationPeer(button), IToggleProvider
    {
        void IToggleProvider.Toggle()
        {
            if (!IsEnabled())
            {
                throw new ElementNotEnabledException();
            }
            button.OnClick();
        }
    }
}

/// <summary>
/// A button that opens and closes something beside or under it. In one of WPF a screen reader only turns the mark over, and nobody hears
/// of a click: here it is a click like any other.
/// </summary>
public sealed class OpenButton : ToggleButton
{
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(OpenButton button) : ToggleButtonAutomationPeer(button), IToggleProvider
    {
        void IToggleProvider.Toggle()
        {
            if (!IsEnabled())
            {
                throw new ElementNotEnabledException();
            }
            button.OnClick();
        }
    }
}

/// <summary>A button that opens a menu (or a palette) under itself.</summary>
public sealed class DropButton : ToggleButton
{
    public static readonly DependencyProperty DropContentProperty = DependencyProperty.Register(nameof(DropContent), typeof(FrameworkElement), typeof(DropButton));

    /// <summary>Something of what the button offers has been chosen.</summary>
    public static readonly RoutedEvent ChosenEvent = EventManager.RegisterRoutedEvent("Chosen", RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(DropButton));

    private Popup? _popup;
    private ContextMenu? _known;

    /// <summary>It was opened with the keyboard.</summary>
    private bool _byKeys;

    /// <summary>What the popup shows; a click on a button in it closes the popup.</summary>
    public FrameworkElement? DropContent { get => (FrameworkElement?)GetValue(DropContentProperty); set => SetValue(DropContentProperty, value); }

    /// <summary>Fills the menu just before it opens.</summary>
    public event EventHandler? Opening;

    protected override void OnChecked(RoutedEventArgs e)
    {
        base.OnChecked(e);
        Opening?.Invoke(this, EventArgs.Empty);
        if (ContextMenu is { } menu)
        {
            menu.PlacementTarget = this;
            menu.Placement = PlacementMode.Bottom;
            menu.Closed -= Closed;
            menu.Closed += Closed;
            if (_known != menu)
            {
                _known = menu;
                menu.AddHandler(MenuItem.ClickEvent, new RoutedEventHandler((_, _) => RaiseEvent(new RoutedEventArgs(ChosenEvent, this))));
            }
            menu.IsOpen = true;
            return;
        }
        if (DropContent is not { } content)
        {
            IsChecked = false;
            return;
        }
        if (_popup is null)
        {
            // With large letters it may be taller than Windows lets a box be.
            var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Content = content };
            var frame = new Border { BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(8), Padding = new Thickness(8), Child = scroll };
            frame.SetResourceReference(Border.BackgroundProperty, "MxCardBrush");
            frame.SetResourceReference(Border.BorderBrushProperty, "MxBorderBrush");
            frame.SetResourceReference(LayoutTransformProperty, "MxPopupScale");
            frame.SetResourceReference(TextElement.ForegroundProperty, "MxTextBrush");
            content.DataContext = DataContext;
            _popup = new Popup { PlacementTarget = this, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true, Child = frame };
            _popup.Closed += Closed;
            frame.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((_, _) =>
            {
                _popup.IsOpen = false;
                if (_byKeys)
                {
                    Focus();
                }
                RaiseEvent(new RoutedEventArgs(ChosenEvent, this));
            }));
            frame.PreviewKeyDown += (_, k) =>
            {
                if (k.Key == Key.Escape)
                {
                    _popup.IsOpen = false;
                    Focus();
                    k.Handled = true;
                }
                else if (k.Key == Key.F6)
                {
                    // On to the next part of the window, from here.
                    _popup.IsOpen = false;
                    Focus();
                }
            };
        }
        content.DataContext = DataContext;
        _byKeys = IsKeyboardFocused;
        _popup.IsOpen = true;
        _popup.Child.UpdateLayout();
        // What is in it takes the keyboard only from one who works with it.
        foreach (var b in KeyWalk.Below(_popup.Child))
        {
            b.Focusable = _byKeys;
        }
        if (_byKeys)
        {
            KeyboardNavigation.SetTabNavigation(_popup.Child, KeyboardNavigationMode.Cycle);
            KeyWalk.Below(_popup.Child).FirstOrDefault(b => b.IsVisible && b.IsEnabled)?.Focus();
        }
    }

    /// <summary>A right click must not open the menu at the mouse.</summary>
    protected override void OnContextMenuOpening(ContextMenuEventArgs e) => e.Handled = true;

    // The click that closes the menu lands on the button as well: it must not open the menu again.
    private void Closed(object? sender, EventArgs e) => Dispatcher.BeginInvoke(() => IsChecked = false, System.Windows.Threading.DispatcherPriority.Input);
}
