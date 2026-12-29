// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Matrix.Sheets.Charts;
using Matrix.Sheets.UI.Grid;

namespace Matrix.Sheets.UI.Charts;

/// <summary>
/// A chart as large as there is room for, with larger letters. It tells the exact value under the mouse, or the one
/// chosen with the arrow keys: left and right go from value to value, up and down to the other series.
/// </summary>
public sealed class ChartView : FrameworkElement
{
    /// <summary>The size a chart is thought to be made for where the file does not say it, or says that of a whole page.</summary>
    public static readonly Size Usual = new(640, 400);

    private readonly VisualCollection _children;
    private readonly DrawingVisual _drawing = new();
    private readonly DrawingVisual _over = new();
    private ChartPainter? _painter;
    private (int Series, int Point)? _chosen;

    /// <summary>It was chosen with the keyboard, and stays when the mouse leaves.</summary>
    private bool _byKey;
    private bool _due;

    public ChartView()
    {
        _children = new VisualCollection(this) { _drawing, _over };
        Focusable = true;
        ClipToBounds = true;
        FocusVisualStyle = null;
        Loaded += (_, _) =>
        {
            Appearance.Changed -= OnAppearance;
            Appearance.Changed += OnAppearance;
            OnAppearance();
        };
        Unloaded += (_, _) => Appearance.Changed -= OnAppearance;
        IsVisibleChanged += (_, _) => Redraw();
    }

    /// <summary>The chart shown; null for none.</summary>
    public ChartInfo? Chart { get; private set; }

    /// <summary>How large the chart is at normal size: its letters grow as much as the picture does.</summary>
    public Size Natural { get; private set; } = Usual;

    /// <summary>Larger or smaller letters than that.</summary>
    public double Zoom { get; private set; } = 1;

    /// <summary>Shows a chart, or the same one with its present values.</summary>
    public void Show(ChartInfo? chart, Size natural, double zoom = 1)
    {
        if (chart?.Home != Chart?.Home || chart?.Data.Series.Count != Chart?.Data.Series.Count)
        {
            _chosen = null;
        }
        (Chart, Natural, Zoom) = (chart, natural is { Width: > 1, Height: > 1 } ? natural : Usual, zoom);
        Redraw();
    }

    /// <summary>How much letters and lines grow when a chart is drawn in another size; never less than they are.</summary>
    internal static double ZoomFor(Size room, Size natural) => Math.Clamp(Math.Min(room.Width / natural.Width, room.Height / natural.Height), 1, 4);

    private double Enlargement => ZoomFor(RenderSize, Natural) * Zoom;

    /// <summary>The value marked at the moment, in words; empty when there is none.</summary>
    public string Said => Chosen is { } hit ? Chart!.Say(hit) : "";

    /// <summary>The chart as it is laid out now; null before it has been drawn.</summary>
    public ChartPicture? Picture { get; private set; }

    public bool IsDrawn => !_due;

    private ChartHit? Chosen => _chosen is { } c ? Picture?.Hits.FirstOrDefault(h => h.Series == c.Series && h.Point == c.Point) : null;

    protected override int VisualChildrenCount => _children.Count;

    protected override Visual GetVisualChild(int index) => _children[index];

    private void OnAppearance()
    {
        _painter = null;
        Redraw();
    }

    public void Redraw()
    {
        if (!_due)
        {
            _due = true;
            Dispatcher.BeginInvoke(Render, DispatcherPriority.Render);
        }
    }

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 400 : availableSize.Width, double.IsInfinity(availableSize.Height) ? 300 : availableSize.Height);

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (finalSize != RenderSize)
        {
            Redraw();
        }
        return finalSize;
    }

    private void Render()
    {
        if (Chart is { Home.Book.IsHeld: true })
        {
            // Another thread is changing the workbook; its picture stays until that is through.
            var later = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            later.Tick += (_, _) =>
            {
                later.Stop();
                Render();
            };
            later.Start();
            return;
        }
        _due = false;
        if (Chart is not { } chart || !IsVisible || RenderSize is not { Width: > 8, Height: > 8 } || SheetGrid.PixelsPerUnit(this) is not { } scale)
        {
            Picture = null;
            using var none = _drawing.RenderOpen();
            using var nothing = _over.RenderOpen();
            return;
        }
        _painter ??= new ChartPainter(new TextMaker(VisualTreeHelper.GetDpi(this).PixelsPerDip, (FontWeight)Application.Current.Resources["MxBodyWeight"]), Appearance.ColorOf("MxSheetBrush"), Appearance.ColorOf("MxSheetTextBrush"), Appearance.IsDark);
        var enlargement = Enlargement;
        Picture = _painter.PictureOf(chart, RenderSize, enlargement, 1 / scale);
        // Letters that have grown so much may leave no room for the table below: they grow less then, but are never smaller than usual.
        while (Picture.HasNoRoomForTable && enlargement > Zoom)
        {
            enlargement = Math.Max(Zoom, enlargement * 0.85);
            Picture = _painter.PictureOf(chart, RenderSize, enlargement, 1 / scale);
        }
        if (Picture.HasNoRoomForTable && enlargement < Enlargement)
        {
            enlargement = Enlargement;
            Picture = _painter.PictureOf(chart, RenderSize, enlargement, 1 / scale);
        }
        using (var dc = _drawing.RenderOpen())
        {
            // Below a chart without a ground of its own there is the sheet.
            dc.DrawRectangle(Appearance.Brush("MxSheetBrush"), null, new Rect(RenderSize));
            _painter.Draw(dc, chart, new Rect(RenderSize), enlargement, 1 / scale);
        }
        DrawOver();
    }

    private void DrawOver()
    {
        using var dc = _over.RenderOpen();
        if (Chart is not { } chart || Picture is not { } picture)
        {
            return;
        }
        if (Chosen is { } hit)
        {
            ChartTip.Draw(dc, chart, picture, hit, new Rect(RenderSize), new Rect(RenderSize), Math.Clamp(Math.Min(RenderSize.Width / 700, RenderSize.Height / 380), 0.7, 1.3), VisualTreeHelper.GetDpi(this).PixelsPerDip);
        }
        if (IsKeyboardFocused)
        {
            dc.DrawRectangle(null, new Pen(Appearance.Brush("MxAccentBrush"), 3), Rect.Inflate(new Rect(RenderSize), -1.5, -1.5));
        }
    }

    private void Choose((int, int)? value)
    {
        if (value == _chosen)
        {
            return;
        }
        _chosen = value;
        DrawOver();
        if (value is not null && AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged) && UIElementAutomationPeer.FromElement(this) is { } peer)
        {
            peer.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
    }

    // ---- Mouse and keyboard ----

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        PointAt(e.GetPosition(this));
    }

    /// <summary>The mouse is at a place (tests call it as well).</summary>
    internal void PointAt(Point p)
    {
        if (Picture?.HitAt(p.X, p.Y, 28) is { } hit)
        {
            _byKey = false;
            Choose((hit.Series, hit.Point));
        }
        else if (!_byKey)
        {
            Choose(null);
        }
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (!_byKey)
        {
            Choose(null);
        }
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        PointAt(e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        DrawOver();
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        DrawOver();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && Keyboard.Modifiers == ModifierKeys.None)
        {
            e.Handled = Press(e.Key);
        }
    }

    /// <summary>A key goes down (tests call it as well); false when it does nothing here.</summary>
    internal bool Press(Key key)
    {
        if (Picture is not { Hits.Count: > 0 } picture)
        {
            return false;
        }
        if (key == Key.Escape)
        {
            var had = _chosen is not null;
            Choose(null);
            return had;
        }
        if (key is not (Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End))
        {
            return false;
        }
        _byKey = true;
        if (Chosen is not { } now)
        {
            var start = picture.Hits.OrderBy(h => h.Series).ThenBy(h => h.Point).First();
            Choose((start.Series, start.Point));
            return true;
        }
        var own = picture.Hits.Where(h => h.Series == now.Series);
        var next = key switch
        {
            Key.Left => own.Where(h => h.Point < now.Point).MaxBy(h => h.Point),
            Key.Right => own.Where(h => h.Point > now.Point).MinBy(h => h.Point),
            Key.Home => own.MinBy(h => h.Point),
            Key.End => own.MaxBy(h => h.Point),
            // The same place of the series before or after it, or the nearest place that has a value there.
            Key.Up => picture.Hits.Where(h => h.Series < now.Series).OrderByDescending(h => h.Series).ThenBy(h => Math.Abs(h.Point - now.Point)).FirstOrDefault(),
            _ => picture.Hits.Where(h => h.Series > now.Series).OrderBy(h => h.Series).ThenBy(h => Math.Abs(h.Point - now.Point)).FirstOrDefault(),
        };
        if (next is not null)
        {
            Choose((next.Series, next.Point));
        }
        return true;
    }

    // ---- For screen readers ----

    /// <summary>What the chart shows, or the value chosen in it.</summary>
    public string Spoken => Chart is { Home.Book.IsHeld: true } ? _spoken : _spoken = Said is { Length: > 0 } said ? said : Chart is { } c ? Loc.F("Chart_Spoken", c.Name, string.Join(", ", c.Data.Series.Select(s => s.Name).Take(12))) : "";

    /// <summary>What it was the last time: while another thread is changing the workbook nobody looks into it, not even a screen reader.</summary>
    private string _spoken = "";

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(ChartView view) : FrameworkElementAutomationPeer(view)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Custom;

        protected override string GetClassNameCore() => nameof(ChartView);

        protected override string GetNameCore() => view.Spoken;

        protected override AutomationLiveSetting GetLiveSettingCore() => AutomationLiveSetting.Assertive;
    }
}
