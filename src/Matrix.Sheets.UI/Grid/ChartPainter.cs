// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using Matrix.Sheets.Charts;
using Matrix.Sheets.Model;
using Matrix.Sheets.Pivots;

namespace Matrix.Sheets.UI.Grid;

/// <summary>A chart that can be drawn, with the values its cells have at the moment.</summary>
public sealed class ChartInfo(Chart chart, Sheet home)
{
    private ChartData? _data;
    private (int, CultureInfo?) _of;

    public Chart Chart => chart;

    public Sheet Home => home;

    private readonly int? _dress = chart.Pivot?.Dress;

    /// <summary>The cells of the pivot table it shows have got other formats since.</summary>
    public bool IsBehind => _dress is { } d && chart.Pivot!.Dress != d;

    /// <summary>Another object after every change of the workbook.</summary>
    public ChartData Data
    {
        get
        {
            var now = (home.Book.Calculator.Version, home.Book.Culture);
            if (_data is null || _of != now)
            {
                _data = ChartData.Of(chart, home);
                _of = now;
            }
            return _data;
        }
    }

    /// <summary>What can be chosen on the chart itself: the fields of the pivot table it shows, as far as the file has buttons for them.</summary>
    public IReadOnlyList<PivotLever> Levers => field ??= chart is { Pivot: { } table, Buttons: var b } && (b.Filters || b.Points || b.Series)
        ? [.. Matrix.Sheets.Editing.Editor.LeversOf(table).Where(l => l.Place switch { PivotLeverPlace.Above => b.Filters, PivotLeverPlace.Down => b.Points, _ => b.Series })] : [];

    /// <summary>The title, or the names of the series where there is none.</summary>
    public string Name => Data.Title.Length > 0 ? Data.Title.Replace('\n', ' ') : string.Join(", ", Data.Series.Where(s => s.HasName).Select(s => s.Name).Distinct().Take(6));

    /// <summary>What a point is called: its category.</summary>
    public string NameOfPoint(int series, int point) => ChartLayout.Words(chart, Data, new ChartHit(series, point, default)).Category.Replace('\n', ' ');

    /// <summary>The words along an axis; empty when there are none.</summary>
    public string TitleOf(ChartAxis axis) => axis.Title is { } t ? Data.TextOf(Chart.Child(t.Xml, "tx"), home) ?? "" : "";

    /// <summary>What a value is, in one line: "January, Income: 1 200".</summary>
    public string Say(ChartHit hit)
    {
        var w = ChartLayout.Words(chart, Data, hit);
        var what = string.Join(", ", ((string[])[w.Category, Data.Series.Count > 1 || Data.Series[hit.Series].HasName ? w.Series : ""]).Where(t => t.Length > 0));
        var kind = Data.Series[hit.Series].Group.Kind;
        var value = kind == ChartKind.Funnel && w.Percent.Length > 0 ? Loc.F("Chart_OfFirst", w.Value, w.Percent) : w.Percent.Length > 0 ? $"{w.Value} ({w.Percent})" : w.Size.Length > 0 ? $"{w.Value}, {Loc.F("Chart_BubbleSize", w.Size)}" : w.Value;
        var more = string.Join(", ", w.Details.Select(d => d.Key.Length > 0 ? Loc.F("ChartDetail_" + d.Key, d.Value) : $"{d.Name}: {d.Value}"));
        // Of a day all prices are told, of a box its quarters: the value alone would say too little.
        value = kind is ChartKind.Stock or ChartKind.Box ? more : more.Length > 0 ? $"{value}, {more}" : value;
        what = kind == ChartKind.Stock ? w.Category : what;
        return what.Length > 0 ? $"{what}: {value}" : value;
    }
}

/// <summary>Draws charts: on the screen and on paper alike.</summary>
/// <param name="texts">Makes and measures texts.</param>
/// <param name="paper">The colour of the sheet.</param>
/// <param name="ink">The colour of texts on it.</param>
/// <param name="adapt">The sheet is dark: colours chosen for white paper are changed as far as it takes to see them.</param>
public sealed class ChartPainter(TextMaker texts, Color paper, Color ink, bool adapt)
{
    private readonly ConditionalWeakTable<ChartInfo, Ready> _ready = [];
    private readonly Dictionary<Color, SolidColorBrush> _brushes = [];

    private sealed record Ready(ChartData Data, double Width, double Height, double Zoom, double Pixel, ChartPicture Picture, DrawingGroup Drawing);

    /// <summary>The chart laid out in this size; drawn only once as long as nothing changes, so scrolling stays quick.</summary>
    /// <param name="chart">The chart.</param>
    /// <param name="size">The size of the picture.</param>
    /// <param name="zoom">The enlargement of texts and lines.</param>
    /// <param name="pixel">The size of a pixel; 0 on paper.</param>
    public ChartPicture PictureOf(ChartInfo chart, Size size, double zoom, double pixel) => Of(chart, size, zoom, pixel).Picture;

    public void Draw(DrawingContext dc, ChartInfo chart, Rect at, double zoom, double pixel)
    {
        if (at.Width < 4 || at.Height < 4)
        {
            return;
        }
        dc.PushTransform(new TranslateTransform(at.X, at.Y));
        dc.DrawDrawing(Of(chart, at.Size, zoom, pixel).Drawing);
        dc.Pop();
    }

    /// <summary>A small chart in a cell.</summary>
    /// <param name="dc">Where to draw.</param>
    /// <param name="look">Its look.</param>
    /// <param name="values">Its values.</param>
    /// <param name="cell">The cell.</param>
    /// <param name="fill">The background of the cell; null for that of the sheet.</param>
    /// <param name="zoom">The enlargement of lines and dots.</param>
    /// <param name="pixel">The size of a pixel; 0 on paper.</param>
    public void DrawSpark(DrawingContext dc, SparkGroup look, SparkValues values, Rect cell, Color? fill, double zoom, double pixel)
    {
        var back = fill ?? paper;
        double X(double v) => pixel > 0 ? Math.Round((cell.X + v) / pixel) * pixel : cell.X + v;
        double Y(double v) => pixel > 0 ? Math.Round((cell.Y + v) / pixel) * pixel : cell.Y + v;
        foreach (var s in SparkPicture.Of(look, values, cell.Width - pixel, cell.Height - pixel, zoom))
        {
            switch (s)
            {
                case BoxShape b:
                    // Columns side by side are all of the same width, and there is a gap between them where there is room for one.
                    double left = X(b.Box.X), wide = Math.Max(pixel, pixel > 0 ? Math.Floor(b.Box.W / pixel) * pixel : b.Box.W), top = Y(b.Box.Y);
                    dc.DrawRectangle(Brush(Mark(b.Fill, back)), null, new Rect(left, top, wide, Math.Max(pixel, Y(b.Box.Bottom) - top)));
                    break;
                case LineShape { Role: ShapeRole.Axis, Points: [var p, var q] } l:
                    var width = Math.Max(pixel, l.Width);
                    dc.DrawRectangle(Brush(Mark(l.Line, back)), null, new Rect(X(p.X), Y(p.Y - (width / 2)), Math.Max(0, q.X - p.X), width));
                    break;
                case LineShape l:
                    var pen = new Pen(Brush(Mark(l.Line, back)), Math.Max(pixel, l.Width)) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                    pen.Freeze();
                    dc.DrawGeometry(null, pen, Way([.. l.Points.Select(p => new Spot(cell.X + p.X, cell.Y + p.Y))], false));
                    break;
                case PointShape p:
                    dc.DrawEllipse(Brush(Mark(p.Fill, back)), null, new Point(cell.X + p.Center.X, cell.Y + p.Center.Y), p.Size / 2, p.Size / 2);
                    break;
            }
        }
    }

    private Ready Of(ChartInfo chart, Size size, double zoom, double pixel)
    {
        var data = chart.Data;
        if (_ready.TryGetValue(chart, out var r) && ReferenceEquals(r.Data, data) && Math.Abs(r.Width - size.Width) < 0.01 && Math.Abs(r.Height - size.Height) < 0.01 && r.Zoom == zoom && r.Pixel == pixel)
        {
            return r;
        }
        // A chart without a font of its own is written in the font of the workbook.
        var font = data.Book.Styles[0].FontName;
        var sizes = new Dictionary<(string, TextLook), (double, double)>();
        (double W, double H) Measure(string text, TextLook look)
        {
            if (!sizes.TryGetValue((text, look), out var known))
            {
                var t = Make(text, look, font, Brushes.Black);
                sizes[(text, look)] = known = (t.WidthIncludingTrailingWhitespace, t.Height);
            }
            return known;
        }
        var picture = ChartLayout.Of(chart.Chart, data, size.Width, size.Height, zoom, Measure);
        var drawing = new DrawingGroup();
        using (var dc = drawing.Open())
        {
            Paint(dc, picture, font, zoom, pixel);
        }
        drawing.Freeze();
        r = new Ready(data, size.Width, size.Height, zoom, pixel, picture, drawing);
        _ready.AddOrUpdate(chart, r);
        return r;
    }

    private FormattedText Make(string text, TextLook look, string font, Brush brush) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, texts.Face(look.Name ?? font, look.Bold, look.Italic), Math.Max(1, look.Size), brush, texts.PixelsPerDip);

    // ---- Colours ----

    private SolidColorBrush Brush(Color c)
    {
        if (!_brushes.TryGetValue(c, out var b))
        {
            _brushes[c] = b = new SolidColorBrush(c);
            b.Freeze();
        }
        return b;
    }

    private static Color With(Color c, double alpha) => alpha >= 1 ? c : Color.FromArgb((byte)Math.Round(255 * Math.Clamp(alpha, 0, 1)), c.R, c.G, c.B);

    /// <summary>What is seen of a colour one can see through.</summary>
    private static Color Over(Color c, Color back) => c.A == 255 ? c : CellPainter.Mix(Color.FromRgb(c.R, c.G, c.B), back, 1 - (c.A / 255.0));

    /// <summary>The area behind everything: white is the sheet, and pale shades become dark ones on a dark sheet.</summary>
    private Color? Ground(ChartColor c, Color? automatic)
    {
        if (c.IsNone)
        {
            return null;
        }
        if (c.Value is not { } v)
        {
            return automatic;
        }
        return With(!adapt ? CellPainter.ToColor(v) : v == Rgb.White ? paper : CellPainter.ToColor(v.OnDark()), c.Alpha);
    }

    /// <summary>Lines of the grid and the axes stay in the background, but can be seen.</summary>
    private Color Thin(ChartColor c, Color back, double least, double automatic)
    {
        var usual = CellPainter.Mix(InkOn(back), back, automatic);
        if (c.Value is not { } v)
        {
            return usual;
        }
        if (!adapt)
        {
            return With(CellPainter.ToColor(v), c.Alpha);
        }
        var color = With(CellPainter.ToColor(v.OnDark()), c.Alpha);
        return CellPainter.Contrast(Over(color, back), back) < least ? usual : color;
    }

    /// <summary>A bar, a line or a slice: as in the file, only lighter where it could hardly be seen on a dark sheet.</summary>
    private Color Mark(ChartColor c, Color back) =>
        c.Value is not { } v ? InkOn(back) : With(!adapt || CellPainter.Contrast(CellPainter.ToColor(v), back) >= 3 ? CellPainter.ToColor(v) : CellPainter.Readable(CellPainter.ToColor(v), back, 3), c.Alpha);

    private Color InkOn(Color back) => back == paper ? ink : CellPainter.Contrast(Colors.Black, back) >= CellPainter.Contrast(Colors.White, back) ? Colors.Black : Colors.White;

    /// <summary>The file's own colour where it can be read, otherwise black or white: on the marks, and on a dark sheet everywhere.</summary>
    private Color Letters(TextShape t, Color back, bool isPlain)
    {
        if (t.Color is not { } wanted)
        {
            return InkOn(back);
        }
        var c = CellPainter.ToColor(wanted);
        return CellPainter.Contrast(c, back) >= (isPlain && !adapt ? 1 : isPlain ? 4.5 : 3) ? c : isPlain ? CellPainter.Readable(c, back, 4.5) : InkOn(back);
    }

    // ---- Shapes ----

    private void Paint(DrawingContext dc, ChartPicture picture, string font, double zoom, double pixel)
    {
        double Snap(double v) => pixel > 0 ? Math.Round(v / pixel) * pixel : v;
        double Thick(double v) => pixel > 0 ? Math.Max(1, Math.Round(v / pixel)) * pixel : v;
        // Lines one pixel wide lie between two borders of pixels.
        double Middle(double v, double width) => pixel > 0 ? Snap(v - (width / 2)) + (width / 2) : v;
        var whole = new RectangleGeometry(new Rect(0, 0, picture.Width, picture.Height));
        whole.Freeze();
        dc.PushClip(whole);
        var plot = new RectangleGeometry(Rect.Inflate(RectOf(picture.Plot), 2 * zoom, 2 * zoom));
        plot.Freeze();
        Color back = paper, ground = paper;
        var clipped = false;
        void Clip(bool on)
        {
            if (on == clipped)
            {
                return;
            }
            if (on)
            {
                dc.PushClip(plot);
            }
            else
            {
                dc.Pop();
            }
            clipped = on;
        }
        Pen? PenOf(ChartShape s, Color color, double width, bool round = false)
        {
            var pen = new Pen(Brush(color), width) { LineJoin = round ? PenLineJoin.Round : PenLineJoin.Miter };
            if (Dashes(s.Dash) is { } dash)
            {
                (pen.DashStyle, pen.DashCap) = (dash, PenLineCap.Flat);
            }
            else if (round)
            {
                pen.StartLineCap = pen.EndLineCap = PenLineCap.Round;
            }
            pen.Freeze();
            return pen;
        }
        // On a mark a line is black or white; elsewhere it has its own colour.
        Color Edged(ChartShape s) => s.Over.IsNone ? Mark(s.Line, back) : InkOn(Over(Mark(s.Over, back), back));
        Pen? Edge(ChartShape s) => s.Apart ? PenOf(s, back, Math.Max(1, 1.2 * zoom)) : s.Line.IsNone && s.Over.IsNone ? null : PenOf(s, Edged(s), s is AreaShape ? s.Width : Thick(s.Width));
        var isFirst = true;
        foreach (var s in picture.Shapes)
        {
            Clip(s.Clipped);
            switch (s)
            {
                case BoxShape { Role: ShapeRole.Paper } b:
                    var color = Ground(b.Fill, isFirst ? paper : null);
                    if (color is { } c)
                    {
                        back = Over(c, back);
                        ground = isFirst ? back : ground;
                    }
                    // The frame of the whole lies inside, so that nothing of it is cut off.
                    var width = Thick(b.Width);
                    var frame = b.Line.IsNone ? null : PenOf(b, Thin(b.Line, back, 1.3, isFirst ? 0.68 : 0.8), width);
                    var box = RectOf(b.Box);
                    dc.DrawRectangle(color is { } f ? Brush(f) : null, null, box);
                    if (frame is not null && box.Width > width && box.Height > width)
                    {
                        box = new Rect(new Point(Snap(box.Left) + (width / 2), Snap(box.Top) + (width / 2)), new Point(Snap(box.Right) - (width / 2), Snap(box.Bottom) - (width / 2)));
                        dc.DrawRectangle(null, frame, box);
                    }
                    isFirst = false;
                    break;
                case BoxShape b:
                    var bar = new Rect(new Point(Snap(b.Box.X), Snap(b.Box.Y)), new Point(Snap(b.Box.Right), Snap(b.Box.Bottom)));
                    if (bar.Width < pixel && b.Box.W > 0)
                    {
                        bar.Width = pixel;
                    }
                    if (bar.Height < pixel && b.Box.H > 0)
                    {
                        bar.Height = pixel;
                    }
                    dc.DrawRectangle(b.Fill.IsNone ? null : Brush(Mark(b.Fill, back)), Edge(b), bar);
                    break;
                case LineShape { Role: ShapeRole.Ground, Points.Count: > 1 } halo:
                    dc.DrawGeometry(null, PenOf(halo, back, Math.Max(pixel, halo.Width), true), Way(halo.Points, false));
                    break;
                case LineShape { Points: [var p, var q] } l when l.Role != ShapeRole.Mark && (p.X == q.X || p.Y == q.Y):
                    var thick = Thick(l.Width);
                    var pen = PenOf(l, l.Role == ShapeRole.Grid ? Thin(l.Line, back, 1.2, 0.84) : Thin(l.Line, back, 1.5, 0.5), thick)!;
                    dc.DrawLine(pen, p.X == q.X ? new Point(Middle(p.X, thick), p.Y) : new Point(p.X, Middle(p.Y, thick)), p.X == q.X ? new Point(Middle(q.X, thick), q.Y) : new Point(q.X, Middle(q.Y, thick)));
                    break;
                case LineShape { Points.Count: > 1 } l:
                    dc.DrawGeometry(null, PenOf(l, l.Role == ShapeRole.Mark ? Edged(l) : Thin(l.Line, back, l.Role == ShapeRole.Grid ? 1.2 : 1.5, l.Role == ShapeRole.Grid ? 0.84 : 0.5), Math.Max(pixel, l.Width), true), Way(l.Points, false));
                    break;
                case PatchShape { Pieces.Count: > 0 } patch:
                    dc.DrawGeometry(patch.Fill.IsNone ? null : Brush(Mark(patch.Fill, back)), patch.Line.IsNone && patch.Over.IsNone ? null : PenOf(patch, Edged(patch), Math.Max(pixel * 0.7, patch.Width), true), Ways(patch.Pieces));
                    break;
                case AreaShape { Points.Count: > 2 } a:
                    dc.DrawGeometry(a.Fill.IsNone ? null : Brush(Mark(a.Fill, back)), Edge(a), Way(a.Points, true));
                    break;
                case SliceShape { Outer: > 0 } slice:
                    dc.DrawGeometry(slice.Fill.IsNone ? null : Brush(Mark(slice.Fill, back)), Edge(slice), Slice(slice));
                    break;
                case PointShape p:
                    Point(dc, p, p.Fill.IsNone ? null : Brush(Mark(p.Fill, back)), Edge(p));
                    break;
                case TextShape t:
                    // Titles and names stand outside the plot, on the ground of the whole; the rest inside it or on a mark.
                    var isPlain = t.On.IsNone || t.On.IsAuto;
                    var under = isPlain ? picture.Plot.Contains(t.Box.Center.X, t.Box.Center.Y) ? back : ground : Over(Mark(t.On, back), back);
                    var text = Make(t.Text, t.Look, font, Brush(Letters(t, under, isPlain)));
                    if (t.Angle != 0)
                    {
                        dc.PushTransform(new RotateTransform(t.Angle, t.Pivot.X, t.Pivot.Y));
                    }
                    dc.DrawText(text, new Point(t.Box.X, t.Angle == 0 ? Snap(t.Box.Y) : t.Box.Y));
                    if (t.Angle != 0)
                    {
                        dc.Pop();
                    }
                    break;
            }
        }
        Clip(false);
        if (picture.IsEmpty)
        {
            var text = Make(Loc.Get("Chart_Empty"), new TextLook(Math.Min(12 * TextMaker.Point * zoom, picture.Height / 4), Bold: true), font, Brush(InkOn(back)));
            text.MaxTextWidth = Math.Max(10, picture.Width - (12 * zoom));
            text.TextAlignment = TextAlignment.Center;
            // On a ground of its own: there may be lines of the grid behind it.
            var place = new Rect(6 * zoom, (picture.Height - text.Height) / 2, text.MaxTextWidth, text.Height);
            var middle = place.Left + (place.Width / 2);
            dc.DrawRectangle(Brush(back), null, Rect.Inflate(new Rect(middle - (text.Width / 2), place.Top, text.Width, place.Height), 6 * zoom, 3 * zoom));
            dc.DrawText(text, place.TopLeft);
        }
        dc.Pop();
    }

    private static Rect RectOf(Frame f) => new(f.X, f.Y, Math.Max(0, f.W), Math.Max(0, f.H));

    private static DashStyle? Dashes(string name)
    {
        double[]? parts = name switch
        {
            "dash" => [4, 3],
            "sysDash" => [3, 1.5],
            "dot" => [1, 3],
            "sysDot" => [1, 1.5],
            "lgDash" => [8, 3],
            "dashDot" => [4, 3, 1, 3],
            "sysDashDot" => [3, 1.5, 1, 1.5],
            "lgDashDot" => [8, 3, 1, 3],
            "lgDashDotDot" => [8, 3, 1, 3, 1, 3],
            "sysDashDotDot" => [3, 1.5, 1, 1.5, 1, 1.5],
            _ => null,
        };
        if (parts is null)
        {
            return null;
        }
        var style = new DashStyle(parts, 0);
        style.Freeze();
        return style;
    }

    /// <summary>Many small areas, or many short lines, as one.</summary>
    private static StreamGeometry Ways(IReadOnlyList<IReadOnlyList<Spot>> pieces)
    {
        var g = new StreamGeometry { FillRule = FillRule.Nonzero };
        using (var c = g.Open())
        {
            foreach (var points in pieces.Where(p => p.Count > 1))
            {
                var closed = points.Count > 2;
                c.BeginFigure(new Point(points[0].X, points[0].Y), closed, closed);
                c.PolyLineTo([.. points.Skip(1).Select(p => new Point(p.X, p.Y))], true, true);
            }
        }
        g.Freeze();
        return g;
    }

    private static StreamGeometry Way(IReadOnlyList<Spot> points, bool closed)
    {
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(new Point(points[0].X, points[0].Y), closed, closed);
            c.PolyLineTo([.. points.Skip(1).Select(p => new Point(p.X, p.Y))], true, true);
        }
        g.Freeze();
        return g;
    }

    internal static Geometry Slice(SliceShape s)
    {
        Point At(double angle, double radius) => s.At(angle, radius) is var p ? new Point(p.X, p.Y) : default;
        if (s.Sweep >= 359.99)
        {
            var center = new Point(s.Center.X, s.Center.Y);
            Geometry full = new EllipseGeometry(center, s.Outer, s.Outer);
            full = s.Inner > 0 ? new CombinedGeometry(GeometryCombineMode.Exclude, full, new EllipseGeometry(center, s.Inner, s.Inner)) : full;
            full.Freeze();
            return full;
        }
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            var large = s.Sweep > 180;
            c.BeginFigure(s.Inner > 0 ? At(s.From, s.Inner) : new Point(s.Center.X, s.Center.Y), true, true);
            c.LineTo(At(s.From, s.Outer), true, true);
            c.ArcTo(At(s.From + s.Sweep, s.Outer), new Size(s.Outer, s.Outer), 0, large, SweepDirection.Clockwise, true, true);
            if (s.Inner > 0)
            {
                c.LineTo(At(s.From + s.Sweep, s.Inner), true, true);
                c.ArcTo(At(s.From, s.Inner), new Size(s.Inner, s.Inner), 0, large, SweepDirection.Counterclockwise, true, true);
            }
        }
        g.Freeze();
        return g;
    }

    private static void Point(DrawingContext dc, PointShape p, Brush? fill, Pen? edge)
    {
        double x = p.Center.X, y = p.Center.Y, r = p.Size / 2;
        void Stroke(double dx, double dy) => dc.DrawLine(edge, new Point(x - dx, y - dy), new Point(x + dx, y + dy));
        switch (p.Shape)
        {
            case MarkShape.Square: dc.DrawRectangle(fill, edge, new Rect(x - r, y - r, 2 * r, 2 * r)); break;
            case MarkShape.Diamond: dc.DrawGeometry(fill, edge, Way([new(x, y - r), new(x + r, y), new(x, y + r), new(x - r, y)], true)); break;
            case MarkShape.Triangle: dc.DrawGeometry(fill, edge, Way([new(x, y - r), new(x + r, y + r), new(x - r, y + r)], true)); break;
            case MarkShape.Dash: dc.DrawRectangle(fill, null, new Rect(x - r, y - (r / 4), 2 * r, r / 2)); break;
            case MarkShape.Dot: dc.DrawRectangle(fill, null, new Rect(x - (r / 2), y - (r / 4), r, r / 2)); break;
            case MarkShape.Cross or MarkShape.Plus or MarkShape.Star when edge is not null:
                if (p.Shape != MarkShape.Plus)
                {
                    Stroke(r, r);
                    Stroke(r, -r);
                }
                if (p.Shape != MarkShape.Cross)
                {
                    Stroke(0, r);
                }
                if (p.Shape == MarkShape.Plus)
                {
                    Stroke(r, 0);
                }
                break;
            case MarkShape.None or MarkShape.Cross or MarkShape.Plus or MarkShape.Star: break;
            default: dc.DrawEllipse(fill, edge, new Point(x, y), r, r); break;
        }
    }
}
