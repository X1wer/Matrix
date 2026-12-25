// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Matrix.Sheets.Vba.Forms;

namespace Matrix.Sheets.UI.Writing;

/// <summary>
/// A picture of a window made by the author of the macros. It is drawn, not made: there is nothing on it that could be pressed or typed into, and nothing of
/// the macros behind it is started. Pressing something only marks it; pressing a tab shows its page.
/// </summary>
public sealed class FormPicture : FrameworkElement
{
    /// <summary>Points to the units WPF draws in.</summary>
    private const double Point = 96.0 / 72;

    /// <summary>The frame of the window around it, in points: only so much that it can be seen to be a window.</summary>
    private const double Title = 22, Edge = 1.5;

    /// <summary>Longer texts are not seen on a control anyway.</summary>
    private const int MostLetters = 2_000;

    /// <summary>Of all of them together: a file can hold more than anybody could draw. What comes later stays empty.</summary>
    private const int MostDrawn = 200_000;
    private const long MostDots = 60_000_000;

    /// <summary>What is not seen is not drawn, but sizes can be anything.</summary>
    private const double Most = 4_000;

    private static readonly Color Light = Colors.White, Shadow = Color.FromRgb(0xA0, 0xA0, 0xA0), Dark = Color.FromRgb(0x69, 0x69, 0x69), Pale = Color.FromRgb(0xE3, 0xE3, 0xE3), Gray = Color.FromRgb(0x6D, 0x6D, 0x6D), Face = Color.FromRgb(0xF0, 0xF0, 0xF0);

    private readonly VbaForm _form;
    private readonly Dictionary<uint, Brush> _brushes = [];
    private readonly Dictionary<VbaControl, (byte[] Of, (ImageSource Image, Size Size)? Seen)> _images = [];
    private readonly Dictionary<VbaControl, double[]> _widths = [];
    private readonly Dictionary<VbaControl, int> _front = [];
    private readonly Dictionary<VbaControl, Rect> _places = [];
    private readonly List<(VbaControl Of, int Tab, Rect Place)> _tabs = [];
    private readonly Dictionary<VbaControl, VbaControl> _on = [];
    private double _scale = 1;
    private long _dots;
    private int _drawn;
    private VbaControl? _marked;

    public FormPicture(VbaForm form)
    {
        _form = form;
        foreach (var c in form.Window.All)
        {
            foreach (var inside in c.Children)
            {
                _on[inside] = c;
            }
        }
        SnapsToDevicePixels = true;
        Cursor = Cursors.Arrow;
        MouseLeftButtonDown += (_, e) => Press(e.GetPosition(this));
    }

    /// <summary>Something on it was pressed with the mouse.</summary>
    public event Action<VbaControl>? Pressed;

    /// <summary>How many times as large as in Excel.</summary>
    public double Scale
    {
        get => _scale;
        set
        {
            _scale = Math.Clamp(value, 0.2, 6);
            InvalidateMeasure();
            InvalidateVisual();
        }
    }

    /// <summary>What is marked with a frame; it is also shown when it cannot be seen otherwise, and its page comes to the front.</summary>
    public VbaControl? Marked
    {
        get => _marked;
        set
        {
            _marked = value;
            for (var c = value; c is not null && _on.TryGetValue(c, out var on); c = on)
            {
                if (on.Kind == VbaControlKind.MultiPage)
                {
                    _front[on] = on.Children.ToList().IndexOf(c);
                }
            }
            Arrange();
            InvalidateVisual();
        }
    }

    /// <summary>The size of all of it at 1, in units of WPF.</summary>
    public Size Natural => new((Width1 + 2 * Edge) * Point, (Height1 + Title + Edge) * Point);

    private double Width1 => Math.Clamp(_form.Window.Width, 40, Most);

    private double Height1 => Math.Clamp(_form.Window.Height, 20, Most);

    /// <summary>Where something is on the picture; null when it is on a page that is not in front.</summary>
    public Rect? PlaceOf(VbaControl c)
    {
        Arrange();
        return _places.TryGetValue(c, out var r) ? new Rect(r.X * Point * _scale, r.Y * Point * _scale, r.Width * Point * _scale, r.Height * Point * _scale) : null;
    }

    /// <summary>The page that is in front.</summary>
    public int FrontOf(VbaControl pages) => _front.TryGetValue(pages, out var n) ? n : Math.Clamp(pages.SelectedTab, 0, Math.Max(0, pages.Children.Count - 1));

    public void Press(Point at)
    {
        Arrange();
        var p = new Point(at.X / Point / _scale, at.Y / Point / _scale);
        if (_tabs.FindLast(t => t.Place.Contains(p)) is { Of: { } pages } tab)
        {
            if (pages.Kind == VbaControlKind.MultiPage && tab.Tab < pages.Children.Count)
            {
                _front[pages] = tab.Tab;
                Arrange();
                InvalidateVisual();
                Pressed?.Invoke(pages.Children[tab.Tab]);
                return;
            }
            Pressed?.Invoke(pages);
            return;
        }
        // The last one drawn there is the one in front.
        if (_form.Window.All.LastOrDefault(c => c.IsVisible && _places.TryGetValue(c, out var r) && r.Contains(p)) is { } found)
        {
            Pressed?.Invoke(found);
        }
    }

    protected override Size MeasureOverride(Size availableSize) => new(Natural.Width * _scale, Natural.Height * _scale);

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(FormPicture picture) : FrameworkElementAutomationPeer(picture)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Image;

        protected override string GetNameCore() => AutomationProperties.GetName(picture);

        protected override bool IsControlElementCore() => true;

        protected override bool IsContentElementCore() => true;
    }

    // ---- Where everything is ----

    private void Arrange()
    {
        _places.Clear();
        _tabs.Clear();
        _places[_form.Window] = new Rect(Edge, Title, Width1, Height1);
        Arrange(_form.Window, new Rect(Edge, Title, Width1, Height1), 1, 0);
    }

    private static double Line(VbaFont font) => FontNames.Family(font.Name).LineSpacing * Math.Clamp(font.Size, 1, 400);

    /// <summary>The room inside of something, as Excel leaves it (measured there): behind its edge, and below its words or its tabs.</summary>
    private Rect Inside(VbaControl c, Rect r)
    {
        double left = 0, top = 0, right = 0, bottom = 0;
        switch (c.Kind)
        {
            case VbaControlKind.Frame:
                left = right = bottom = c.SpecialEffect != 0 ? 1.5 : c.HasBorder ? 0.75 : 0;
                top = c.Caption.Length == 0 ? left : c.SpecialEffect != 0 ? 1.5 + Line(c.Font) / 2 - 0.75 : left + Line(c.Font) / 2;
                break;
            case VbaControlKind.MultiPage or VbaControlKind.TabStrip:
                left = top = right = bottom = 1.5;
                if (c.TabStyle != 2 && c.Tabs.Count > 0)
                {
                    var upright = c.TabOrientation is 2 or 3;
                    var room = upright ? TabWidth(c, 0) : TabHeight(c) * Rows(c, r.Width);
                    room += c.TabStyle == 1 ? 1.5 : 0;
                    _ = c.TabOrientation switch { 0 => top += room, 1 => bottom += room, 2 => left += room, _ => right += room };
                }
                break;
        }
        return new Rect(r.X + left, r.Y + top, Math.Max(0, r.Width - left - right), Math.Max(0, r.Height - top - bottom));
    }

    private static double TabHeight(VbaControl c) => c.TabHeight > 0 ? c.TabHeight : Line(c.Font) + 4.35;

    private double TabWidth(VbaControl c, int n)
    {
        if (c.TabWidth > 0)
        {
            return c.TabWidth;
        }
        if (!_widths.TryGetValue(c, out var all))
        {
            all = [.. c.Tabs.Select(t => Make(t.Caption.Length > 200 ? t.Caption[..200] : t.Caption, c.Font, Brushes.Black).WidthIncludingTrailingWhitespace + 9)];
            if (c.TabOrientation is 2 or 3)
            {
                // One above the other they are all as wide as the widest.
                Array.Fill(all, all.Max());
            }
            _widths[c] = all;
        }
        return all[n];
    }

    private int Rows(VbaControl c, double width) => c.HasRowsOfTabs ? Rowed(c, width).Max(t => t.Row) + 1 : 1;

    private List<(int Row, double X, double Width)> Rowed(VbaControl c, double width)
    {
        var all = new List<(int, double, double)>();
        var (row, x) = (0, 0.0);
        for (var i = 0; i < c.Tabs.Count; i++)
        {
            // One that is not seen takes no room.
            var w = c.Tabs[i].IsVisible ? TabWidth(c, i) : 0;
            if (c.HasRowsOfTabs && x > 0 && x + w > width)
            {
                (row, x) = (row + 1, 0);
            }
            all.Add((row, x, w));
            x += w;
        }
        return all;
    }

    private void Arrange(VbaControl on, Rect inside, double zoom, int depth)
    {
        zoom *= on.Zoom / 100.0;
        foreach (var c in on.Children)
        {
            var r = on.Kind == VbaControlKind.MultiPage ? inside
                : new Rect(inside.X + (c.Left - on.ScrollLeft) * zoom, inside.Y + (c.Top - on.ScrollTop) * zoom, Math.Clamp(c.Width * zoom, 0, Most), Math.Clamp(c.Height * zoom, 0, Most));
            if (on.Kind == VbaControlKind.MultiPage && on.Children[FrontOf(on)] != c)
            {
                continue;
            }
            _places[c] = r;
            if (c.Kind is VbaControlKind.MultiPage or VbaControlKind.TabStrip && c.TabStyle != 2)
            {
                var upright = c.TabOrientation is 2 or 3;
                var height = TabHeight(c) * zoom;
                var rowed = upright ? [.. c.Tabs.Select((_, i) => (0, 0.0, TabWidth(c, 0)))] : Rowed(c, r.Width / zoom);
                var above = 0;
                for (var i = 0; i < c.Tabs.Count; i++)
                {
                    if (!c.Tabs[i].IsVisible)
                    {
                        continue;
                    }
                    var (row, x, w) = rowed[i];
                    var place = c.TabOrientation switch
                    {
                        0 => new Rect(r.X + x * zoom, r.Y + row * height, w * zoom, height),
                        1 => new Rect(r.X + x * zoom, r.Bottom - (row + 1) * height, w * zoom, height),
                        2 => new Rect(r.X, r.Y + above * height, w * zoom, height),
                        _ => new Rect(r.Right - w * zoom, r.Y + above * height, w * zoom, height),
                    };
                    above++;
                    place.Intersect(r);
                    if (!place.IsEmpty)
                    {
                        _tabs.Add((c, i, place));
                    }
                }
            }
            if (c.Children.Count > 0 && depth < 40)
            {
                Arrange(c, c.Kind == VbaControlKind.Page ? r : Inside(c, new Rect(r.X / zoom, r.Y / zoom, r.Width / zoom, r.Height / zoom)) is var room ? new Rect(room.X * zoom, room.Y * zoom, room.Width * zoom, room.Height * zoom) : r, zoom, depth + 1);
            }
        }
    }

    // ---- Drawing ----

    protected override void OnRender(DrawingContext dc)
    {
        Arrange();
        _drawn = 0;
        dc.PushTransform(new ScaleTransform(Point * _scale, Point * _scale));
        var all = new Rect(0, 0, Width1 + 2 * Edge, Height1 + Title + Edge);
        dc.DrawRectangle(Solid(Color.FromRgb(0xFF, 0xFF, 0xFF)), new Pen(Solid(Dark), 0.75), all);
        var close = new Rect(all.Right - 30, 1, 28, Title - 3);
        Words(dc, _form.Window.Caption, new Rect(8, 0, Math.Max(1, close.X - 12), Title), new VbaFont("Segoe UI", 9), Solid(Colors.Black), 1, middle: true, wraps: false);
        var cross = new Pen(Solid(Colors.Black), 0.9);
        var m = new Point(close.X + close.Width / 2, close.Y + close.Height / 2);
        dc.DrawLine(cross, new Point(m.X - 3.5, m.Y - 3.5), new Point(m.X + 3.5, m.Y + 3.5));
        dc.DrawLine(cross, new Point(m.X - 3.5, m.Y + 3.5), new Point(m.X + 3.5, m.Y - 3.5));
        var inside = _places[_form.Window];
        dc.DrawRectangle(Paint(_form.Window.BackColor), null, inside);
        dc.PushClip(new RectangleGeometry(inside));
        Background(dc, _form.Window, inside);
        On(dc, _form.Window, 1, false);
        Bars(dc, _form.Window, inside);
        if (_form.Window.SpecialEffect != 0)
        {
            Raise(dc, inside, _form.Window.SpecialEffect);
        }
        else if (_form.Window.HasBorder)
        {
            dc.DrawRectangle(null, new Pen(Paint(_form.Window.BorderColor), 0.75), Smaller(inside, 0.4));
        }
        dc.Pop();
        if (_marked is { } marked && _places.TryGetValue(marked, out var place))
        {
            // Two colours, so that it is seen on every ground.
            place.Inflate(2.2, 2.2);
            dc.DrawRectangle(null, new Pen(Solid(Colors.White), 4), place);
            dc.DrawRectangle(null, new Pen(Solid(Color.FromRgb(0xC5, 0x0F, 0x1F)), 2.4), place);
        }
        dc.Pop();
    }

    /// <summary>What stands on something, the first one at the bottom.</summary>
    private void On(DrawingContext dc, VbaControl on, double zoom, bool isShown)
    {
        zoom *= on.Zoom / 100.0;
        foreach (var c in on.Children)
        {
            // What the macros only bring to light later is not there yet, unless somebody has marked it or something on it.
            var isMarked = c == _marked || _marked is { } m && Holds(c, m);
            if (_places.TryGetValue(c, out var r) && (c.IsVisible || isShown || isMarked) && r is { Width: > 0, Height: > 0 })
            {
                Draw(dc, c, r, zoom, isShown || isMarked && !c.IsVisible);
            }
        }
    }

    private bool Holds(VbaControl on, VbaControl what)
    {
        for (var c = what; _on.TryGetValue(c, out var next); c = next)
        {
            if (next == on)
            {
                return true;
            }
        }
        return false;
    }

    private void Draw(DrawingContext dc, VbaControl c, Rect r, double zoom, bool isShown)
    {
        var font = c.Font with { Size = c.Font.Size * zoom };
        var letters = c.IsEnabled ? Paint(c.ForeColor) : Solid(Gray);
        switch (c.Kind)
        {
            case VbaControlKind.Label:
                Ground(dc, c, r);
                WithPicture(dc, c, Smaller(r, c.SpecialEffect != 0 || c.HasBorder ? 1.5 : 0), font, letters);
                break;
            case VbaControlKind.TextBox:
                Ground(dc, c, r);
                var said = c.PasswordChar.Length > 0 ? string.Concat(Enumerable.Repeat(c.PasswordChar, Math.Min(c.Value.Length, 100))) : c.Value;
                Words(dc, said, Smaller(r, 3), font, letters, c.TextAlign, middle: false, wraps: c.HasLines && c.WrapsWords);
                break;
            case VbaControlKind.CommandButton:
                dc.DrawRectangle(Paint(c.BackColor), c.IsDefault ? new Pen(Solid(Colors.Black), 1.2) : null, r);
                Raise(dc, Smaller(r, c.IsDefault ? 0.75 : 0), 1);
                WithPicture(dc, c, Smaller(r, 3), font, letters, 2);
                break;
            case VbaControlKind.ToggleButton:
                dc.DrawRectangle(Paint(c.BackColor), null, r);
                Raise(dc, r, c.Value == "1" ? 2 : 1);
                WithPicture(dc, c, Smaller(r, 3), font, letters, 2);
                break;
            case VbaControlKind.CheckBox or VbaControlKind.OptionButton:
                Ground(dc, c, r, effect: 0);
                Box(dc, c, r, font, letters, zoom);
                break;
            case VbaControlKind.ListBox:
                Ground(dc, c, r);
                break;
            case VbaControlKind.ComboBox:
                Ground(dc, c, r);
                var room = Smaller(r, 1.5);
                var drop = c.ShowDropButton == 0 ? 0 : Math.Min(13.5 * zoom, room.Width);
                Words(dc, c.Value, Smaller(new Rect(room.X, room.Y, Math.Max(0, room.Width - drop), room.Height), 1.5), font, letters, c.TextAlign, middle: true, wraps: false);
                if (drop > 0)
                {
                    Arrow(dc, new Rect(room.Right - drop, room.Y, drop, room.Height), 1, c.IsEnabled);
                }
                break;
            case VbaControlKind.Frame:
                Frame(dc, c, r, font, letters, zoom, isShown);
                break;
            case VbaControlKind.MultiPage or VbaControlKind.TabStrip:
                Pages(dc, c, r, font, letters, zoom, isShown);
                break;
            case VbaControlKind.ScrollBar:
                Bar(dc, c, r, c.Orientation == 1 || c.Orientation != 0 && r.Width > r.Height);
                break;
            case VbaControlKind.SpinButton:
                var isAcross = c.Orientation == 1 || c.Orientation != 0 && r.Width > r.Height;
                var (one, two) = isAcross ? (new Rect(r.X, r.Y, r.Width / 2, r.Height), new Rect(r.X + r.Width / 2, r.Y, r.Width / 2, r.Height)) : (new Rect(r.X, r.Y, r.Width, r.Height / 2), new Rect(r.X, r.Y + r.Height / 2, r.Width, r.Height / 2));
                Arrow(dc, one, isAcross ? 2 : 0, c.IsEnabled);
                Arrow(dc, two, isAcross ? 3 : 1, c.IsEnabled);
                break;
            case VbaControlKind.Image:
                Ground(dc, c, r);
                Background(dc, c, Smaller(r, c.SpecialEffect != 0 ? 1.5 : c.HasBorder ? 0.75 : 0));
                break;
            default:
                dc.DrawRectangle(Solid(Colors.White), new Pen(Solid(Gray), 0.75) { DashStyle = DashStyles.Dash }, r);
                Words(dc, c.Name, Smaller(r, 2), font with { Name = "Segoe UI" }, Solid(Gray), 2, middle: true, wraps: true);
                break;
        }
    }

    /// <summary>What is behind the words: its colour, and its edge.</summary>
    private void Ground(DrawingContext dc, VbaControl c, Rect r, int? effect = null)
    {
        if (!c.IsTransparent)
        {
            dc.DrawRectangle(Paint(c.BackColor), null, r);
        }
        if ((effect ?? c.SpecialEffect) is not 0 and var how)
        {
            Raise(dc, r, how);
        }
        else if (c.HasBorder)
        {
            dc.DrawRectangle(null, new Pen(Paint(c.BorderColor), 0.75), Smaller(r, 0.4));
        }
    }

    /// <summary>An edge that makes something stand out (1), lie deeper (2), or has a line cut into it (3) or laid on it (6).</summary>
    private void Raise(DrawingContext dc, Rect r, int how)
    {
        void Edge(Rect at, Color first, Color second)
        {
            if (at.Width < 1 || at.Height < 1)
            {
                return;
            }
            var (a, b) = (new Pen(Solid(first), 0.75), new Pen(Solid(second), 0.75));
            var s = Smaller(at, 0.375);
            dc.DrawLine(b, s.TopRight, s.BottomRight);
            dc.DrawLine(b, s.BottomLeft, s.BottomRight);
            dc.DrawLine(a, s.TopLeft, s.TopRight);
            dc.DrawLine(a, s.TopLeft, s.BottomLeft);
        }
        switch (how)
        {
            case 1:
                Edge(r, Light, Dark);
                Edge(Smaller(r, 0.75), Pale, Shadow);
                break;
            case 2:
                Edge(r, Shadow, Light);
                Edge(Smaller(r, 0.75), Dark, Pale);
                break;
            case 3:
                Edge(r, Shadow, Light);
                Edge(Smaller(r, 0.75), Light, Shadow);
                break;
            default:
                Edge(r, Light, Shadow);
                Edge(Smaller(r, 0.75), Shadow, Light);
                break;
        }
    }

    private void Box(DrawingContext dc, VbaControl c, Rect r, VbaFont font, Brush letters, double zoom)
    {
        var size = Math.Min(9.75 * zoom, Math.Max(1, Math.Min(r.Width, r.Height)));
        var box = new Rect(c.TextComesFirst ? r.Right - size : r.X, r.Y + (r.Height - size) / 2, size, size);
        var ink = c.IsEnabled ? Solid(Colors.Black) : Solid(Gray);
        var isUnsure = c.Kind == VbaControlKind.CheckBox && c.Value is not ("0" or "1");
        if (c.Kind == VbaControlKind.CheckBox)
        {
            dc.DrawRectangle(Solid(isUnsure ? Face : Colors.White), null, box);
            Raise(dc, box, 2);
            if (c.Value == "1" || isUnsure)
            {
                var tick = new StreamGeometry();
                using (var g = tick.Open())
                {
                    g.BeginFigure(new Point(box.X + size * 0.24, box.Y + size * 0.5), false, false);
                    g.LineTo(new Point(box.X + size * 0.42, box.Y + size * 0.7), true, false);
                    g.LineTo(new Point(box.X + size * 0.77, box.Y + size * 0.3), true, false);
                }
                dc.DrawGeometry(null, new Pen(isUnsure ? Solid(Shadow) : ink, size * 0.14), tick);
            }
        }
        else
        {
            var middle = new Point(box.X + size / 2, box.Y + size / 2);
            dc.DrawEllipse(Solid(Colors.White), new Pen(Solid(Dark), 0.9), middle, size / 2 - 0.5, size / 2 - 0.5);
            if (c.Value == "1")
            {
                dc.DrawEllipse(ink, null, middle, size * 0.2, size * 0.2);
            }
        }
        var gap = size + 3 * zoom;
        WithPicture(dc, c, new Rect(c.TextComesFirst ? r.X : r.X + gap, r.Y, Math.Max(0, r.Width - gap), r.Height), font, letters, c.TextAlign);
    }

    private void Frame(DrawingContext dc, VbaControl c, Rect r, VbaFont font, Brush letters, double zoom, bool isShown)
    {
        dc.DrawRectangle(Paint(c.BackColor), null, r);
        var half = c.Caption.Length > 0 ? Line(font) / 2 : 0;
        var line = new Rect(r.X, r.Y + half, r.Width, Math.Max(0, r.Height - half));
        Background(dc, c, line);
        if (c.SpecialEffect != 0)
        {
            Raise(dc, line, c.SpecialEffect);
        }
        else if (c.HasBorder)
        {
            dc.DrawRectangle(null, new Pen(Paint(c.BorderColor), 0.75), Smaller(line, 0.4));
        }
        if (c.Caption.Length > 0)
        {
            var words = Make(Short(c.Caption), font, letters);
            words.MaxLineCount = 1;
            words.MaxTextWidth = Math.Max(1, r.Width - 12 * zoom);
            dc.DrawRectangle(Paint(c.BackColor), null, new Rect(r.X + 5 * zoom, r.Y, words.Width + 2 * zoom, 2 * half));
            Underline(words, c);
            dc.DrawText(words, new Point(r.X + 6 * zoom, r.Y));
        }
        dc.PushClip(new RectangleGeometry(line));
        On(dc, c, zoom, isShown);
        Bars(dc, c, line);
        dc.Pop();
    }

    private void Pages(DrawingContext dc, VbaControl c, Rect r, VbaFont font, Brush letters, double zoom, bool isShown)
    {
        dc.DrawRectangle(Paint(c.BackColor), null, r);
        var inside = Inside(c, new Rect(r.X / zoom, r.Y / zoom, r.Width / zoom, r.Height / zoom));
        inside = new Rect(inside.X * zoom, inside.Y * zoom, inside.Width * zoom, inside.Height * zoom);
        var front = c.Kind == VbaControlKind.MultiPage ? FrontOf(c) : c.SelectedTab;
        if (c.TabStyle != 1)
        {
            var body = inside;
            body.Inflate(1.5, 1.5);
            body.Intersect(r);
            Raise(dc, body, 1);
        }
        foreach (var (_, i, place) in _tabs.Where(t => t.Of == c))
        {
            var tab = place;
            if (c.TabStyle == 0 && i != front)
            {
                // Those behind are a little lower.
                tab = c.TabOrientation switch { 0 => new Rect(tab.X, tab.Y + 1.5, tab.Width, Math.Max(0, tab.Height - 1.5)), 1 => new Rect(tab.X, tab.Y, tab.Width, Math.Max(0, tab.Height - 1.5)), _ => tab };
            }
            dc.DrawRectangle(Paint(c.BackColor), null, tab);
            Raise(dc, tab, c.TabStyle == 1 && i == front ? 2 : 1);
            if (c.TabStyle == 0 && i == front && c.TabOrientation is 0 or 1)
            {
                // The one in front has no edge towards its page.
                dc.DrawRectangle(Paint(c.BackColor), null, new Rect(tab.X + 1.5, c.TabOrientation == 0 ? tab.Bottom - 1 : tab.Y - 1, Math.Max(0, tab.Width - 3), 3.2));
            }
            Words(dc, c.Tabs[i].Caption, Smaller(tab, 1), font, c.Tabs[i].IsEnabled ? letters : Solid(Gray), 2, middle: true, wraps: false, accelerator: c.Tabs[i].Accelerator);
        }
        if (c.Children.Count > 0 && c.Children[front] is var page && _places.TryGetValue(page, out var on))
        {
            dc.DrawRectangle(Paint(page.BackColor), null, on);
            dc.PushClip(new RectangleGeometry(on));
            Background(dc, page, on);
            On(dc, page, zoom, isShown);
            Bars(dc, page, on);
            dc.Pop();
        }
    }

    private void Arrow(DrawingContext dc, Rect r, int way, bool works)
    {
        if (r.Width < 1 || r.Height < 1)
        {
            return;
        }
        dc.DrawRectangle(Solid(Face), null, r);
        Raise(dc, r, 1);
        var (m, s) = (new Point(r.X + r.Width / 2, r.Y + r.Height / 2), Math.Min(3.2, Math.Min(r.Width, r.Height) / 3));
        Point[] at = way switch
        {
            0 => [new(m.X - s, m.Y + s / 2), new(m.X, m.Y - s / 2), new(m.X + s, m.Y + s / 2)],
            1 => [new(m.X - s, m.Y - s / 2), new(m.X, m.Y + s / 2), new(m.X + s, m.Y - s / 2)],
            2 => [new(m.X + s / 2, m.Y - s), new(m.X - s / 2, m.Y), new(m.X + s / 2, m.Y + s)],
            _ => [new(m.X - s / 2, m.Y - s), new(m.X + s / 2, m.Y), new(m.X - s / 2, m.Y + s)],
        };
        var shape = new StreamGeometry();
        using (var g = shape.Open())
        {
            g.BeginFigure(at[0], true, true);
            g.PolyLineTo(at[1..], true, false);
        }
        dc.DrawGeometry(Solid(works ? Colors.Black : Shadow), null, shape);
    }

    private void Bar(DrawingContext dc, VbaControl c, Rect r, bool isAcross)
    {
        dc.DrawRectangle(Solid(Color.FromRgb(0xE8, 0xE8, 0xE8)), null, r);
        var (length, width) = isAcross ? (r.Width, r.Height) : (r.Height, r.Width);
        var end = Math.Min(width, length / 2);
        Rect Part(double from, double size) => isAcross ? new Rect(r.X + from, r.Y, Math.Max(0, size), r.Height) : new Rect(r.X, r.Y + from, r.Width, Math.Max(0, size));
        Arrow(dc, Part(0, end), isAcross ? 2 : 0, c.IsEnabled);
        Arrow(dc, Part(length - end, end), isAcross ? 3 : 1, c.IsEnabled);
        var room = length - 2 * end;
        if (c.IsEnabled && room > 6)
        {
            var thumb = Math.Clamp(room / 8, 4, 14);
            var share = c.Max == c.Min ? 0 : Math.Clamp(((double)c.Position - c.Min) / ((double)c.Max - c.Min), 0, 1);
            var at = Part(end + (room - thumb) * share, thumb);
            dc.DrawRectangle(Solid(Face), null, at);
            Raise(dc, at, 1);
        }
    }

    /// <summary>The bars of what can be scrolled.</summary>
    private void Bars(DrawingContext dc, VbaControl c, Rect r)
    {
        const double Wide = 13;
        var none = new VbaControl { Kind = VbaControlKind.ScrollBar, Name = "", IsEnabled = true, Max = 1 };
        var (across, upright) = ((c.ScrollBars & 1) != 0, (c.ScrollBars & 2) != 0);
        if (upright && r.Width > 2 * Wide)
        {
            Bar(dc, none, new Rect(r.Right - Wide, r.Y, Wide, Math.Max(0, r.Height - (across ? Wide : 0))), false);
        }
        if (across && r.Height > 2 * Wide)
        {
            Bar(dc, none, new Rect(r.X, r.Bottom - Wide, Math.Max(0, r.Width - (upright ? Wide : 0)), Wide), true);
        }
    }

    // ---- Words and pictures ----

    private static string Short(string text) => text.Length > MostLetters ? text[..MostLetters] : text;

    private static FormattedText Make(string text, VbaFont font, Brush ink)
    {
        var made = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(FontNames.Family(font.Name), font.IsItalic ? FontStyles.Italic : FontStyles.Normal, font.IsBold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal), Math.Clamp(font.Size, 1, 400), ink, 1);
        if (font.IsUnderlined || font.IsStruck)
        {
            made.SetTextDecorations([.. font.IsUnderlined ? TextDecorations.Underline : [], .. font.IsStruck ? TextDecorations.Strikethrough : []]);
        }
        return made;
    }

    /// <summary>The letter that leads to it together with Alt has a line under it.</summary>
    private static void Underline(FormattedText words, VbaControl c) => Underline(words, c.Accelerator);

    private static void Underline(FormattedText words, string letter)
    {
        if (letter.Length > 0 && words.Text.IndexOf(letter, StringComparison.Ordinal) is >= 0 and var at || letter.Length > 0 && (at = words.Text.IndexOf(letter, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            words.SetTextDecorations(TextDecorations.Underline, at, 1);
        }
    }

    private void Words(DrawingContext dc, string text, Rect r, VbaFont font, Brush ink, int align, bool middle, bool wraps, string accelerator = "")
    {
        if (text.Length == 0 || r.Width < 1 || r.Height < 1 || (_drawn += Math.Min(text.Length, MostLetters)) > MostDrawn)
        {
            return;
        }
        var made = Make(Short(text), font, ink);
        made.TextAlignment = align switch { 2 => TextAlignment.Center, 3 => TextAlignment.Right, _ => TextAlignment.Left };
        made.Trimming = TextTrimming.None;
        Underline(made, accelerator);
        dc.PushClip(new RectangleGeometry(r));
        // What does not wrap is cut at its edge, wherever that is.
        var width = wraps ? r.Width : Math.Max(r.Width, made.WidthIncludingTrailingWhitespace + 1);
        made.MaxTextWidth = width;
        var x = wraps || width <= r.Width ? r.X : align switch { 2 => r.X - (width - r.Width) / 2, 3 => r.Right - width, _ => r.X };
        dc.DrawText(made, new Point(x, middle ? r.Y + Math.Max(0, (r.Height - made.Height) / 2) : r.Y));
        dc.Pop();
    }

    /// <summary>Words with a picture beside them, above them or behind them.</summary>
    private void WithPicture(DrawingContext dc, VbaControl c, Rect r, VbaFont font, Brush ink, int? align = null)
    {
        if (r.Width < 1 || r.Height < 1)
        {
            return;
        }
        var how = align ?? c.TextAlign;
        var middle = c.Kind != VbaControlKind.Label;
        if (ImageOf(c) is var (image, size))
        {
            // 0 to 2 left of the words, 3 to 5 right, 6 to 8 above, 9 to 11 below; 12 behind them.
            var side = c.Caption.Length == 0 ? 4 : c.PicturePosition / 3;
            var at = side switch
            {
                0 => new Rect(r.X, r.Y + (r.Height - size.Height) / 2, size.Width, size.Height),
                1 => new Rect(r.Right - size.Width, r.Y + (r.Height - size.Height) / 2, size.Width, size.Height),
                2 => new Rect(r.X + (r.Width - size.Width) / 2, r.Y, size.Width, size.Height),
                3 => new Rect(r.X + (r.Width - size.Width) / 2, r.Bottom - size.Height, size.Width, size.Height),
                _ => new Rect(r.X + (r.Width - size.Width) / 2, r.Y + (r.Height - size.Height) / 2, size.Width, size.Height),
            };
            dc.PushClip(new RectangleGeometry(r));
            dc.DrawImage(image, at);
            dc.Pop();
            r = side switch
            {
                0 => new Rect(Math.Min(r.Right, at.Right + 2), r.Y, Math.Max(0, r.Right - at.Right - 2), r.Height),
                1 => new Rect(r.X, r.Y, Math.Max(0, at.X - 2 - r.X), r.Height),
                2 => new Rect(r.X, Math.Min(r.Bottom, at.Bottom + 1), r.Width, Math.Max(0, r.Bottom - at.Bottom - 1)),
                3 => new Rect(r.X, r.Y, r.Width, Math.Max(0, at.Y - 1 - r.Y)),
                _ => r,
            };
        }
        Words(dc, c.Caption, r, font, ink, how, middle, c.WrapsWords, c.Accelerator);
    }

    /// <summary>The picture a window, a frame or an image is filled with.</summary>
    private void Background(DrawingContext dc, VbaControl c, Rect r)
    {
        if (r.Width < 1 || r.Height < 1 || ImageOf(c) is not var (image, size))
        {
            return;
        }
        if (c.PictureSizeMode == 1)
        {
            size = r.Size;
        }
        else if (c.PictureSizeMode == 3)
        {
            var fit = Math.Min(r.Width / size.Width, r.Height / size.Height);
            size = new Size(size.Width * fit, size.Height * fit);
        }
        var x = c.PictureAlignment switch { 0 or 3 => r.X, 1 or 4 => r.Right - size.Width, _ => r.X + (r.Width - size.Width) / 2 };
        var y = c.PictureAlignment switch { 0 or 1 => r.Y, 3 or 4 => r.Bottom - size.Height, _ => r.Y + (r.Height - size.Height) / 2 };
        dc.PushClip(new RectangleGeometry(r));
        if (c.TilesPicture && size is { Width: >= 0.5, Height: >= 0.5 })
        {
            dc.DrawRectangle(new ImageBrush(image) { TileMode = TileMode.Tile, ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(x, y, size.Width, size.Height) }, null, r);
        }
        else
        {
            dc.DrawImage(image, new Rect(x, y, Math.Max(0.1, size.Width), Math.Max(0.1, size.Height)));
        }
        dc.Pop();
    }

    /// <summary>The picture, and its size in points: it has 96 dots to an inch, whatever it says itself.</summary>
    private (ImageSource Image, Size Size)? ImageOf(VbaControl c)
    {
        if (c.Picture is not { } bytes)
        {
            return null;
        }
        // A macro may have put another one into the same place.
        if (!_images.TryGetValue(c, out var image) || image.Of != bytes)
        {
            _images[c] = image = (bytes, Decode(bytes));
        }
        return image.Seen;
    }

    /// <summary>Drawings of the old Windows kinds (WMF, EMF) are not read; their place stays empty, as do those of pictures that are damaged or too much.</summary>
    private (ImageSource, Size)? Decode(byte[] bytes)
    {
        const int Wide = 2_000;
        try
        {
            var first = BitmapDecoder.Create(new MemoryStream(bytes), BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0];
            var (width, height) = (first.PixelWidth, first.PixelHeight);
            if (width < 1 || height < 1 || (_dots += (long)width * height) > MostDots)
            {
                return null;
            }
            var made = new BitmapImage();
            made.BeginInit();
            made.CacheOption = BitmapCacheOption.OnLoad;
            made.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            made.DecodePixelWidth = width > Wide ? Wide : 0;
            made.StreamSource = new MemoryStream(bytes);
            made.EndInit();
            made.Freeze();
            return (made, new Size(width / Point, height / Point));
        }
        catch (Exception e) when (e is NotSupportedException or FileFormatException or IOException or ArgumentException or System.Runtime.InteropServices.COMException or OverflowException or InvalidOperationException or OutOfMemoryException)
        {
            return null;
        }
    }

    /// <summary>For a window at work: the room inside of something of this size, from its own corner on, in points.</summary>
    internal Rect RoomOf(VbaControl c, double width, double height) => Inside(c, new Rect(0, 0, width, height));

    /// <summary>For a window at work: the picture something is filled with.</summary>
    internal void Fill(DrawingContext dc, VbaControl c, Rect r) => Background(dc, c, r);

    /// <summary>For a window at work: the picture beside the words of something.</summary>
    internal (ImageSource Image, Size Size)? PictureOf(VbaControl c) => ImageOf(c);

    /// <summary>There is a picture, and it can be shown.</summary>
    public bool Shows(VbaControl c) => ImageOf(c) is not null;

    // ---- Colours ----

    private Brush Paint(uint color)
    {
        var (red, green, blue) = VbaColors.Of(color);
        return Solid(Color.FromRgb(red, green, blue));
    }

    private Brush Solid(Color color)
    {
        var key = (uint)(color.R << 16 | color.G << 8 | color.B);
        if (!_brushes.TryGetValue(key, out var brush))
        {
            brush = new SolidColorBrush(color);
            brush.Freeze();
            _brushes[key] = brush;
        }
        return brush;
    }

    private static Rect Smaller(Rect r, double by) => new(r.X + by, r.Y + by, Math.Max(0, r.Width - 2 * by), Math.Max(0, r.Height - 2 * by));
}
