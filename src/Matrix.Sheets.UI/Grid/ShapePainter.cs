// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Model;
using Matrix.Sheets.Shapes;

namespace Matrix.Sheets.UI.Grid;

/// <summary>A shape, or a group of them, that can be drawn; words that come from a cell are those the cell has at the moment.</summary>
public sealed class ShapeInfo(ShapePart part, Sheet home)
{
    private readonly Dictionary<string, (Sheet Sheet, CellPos At)?> _cells = [];

    public ShapePart Part => part;

    public Sheet Home => home;

    /// <summary>What stands on a shape instead of its own words; null when it has its own.</summary>
    public string? CellText(ShapePart shape)
    {
        if (shape.Cell is not { } cell)
        {
            return null;
        }
        if (!_cells.TryGetValue(cell, out var place))
        {
            _cells[cell] = place = ShapePicture.CellOf(home, cell);
        }
        // Of a cell that is gone, or in another workbook, what the file remembers is shown.
        return place is { } p && home.Book.Sheets.Contains(p.Sheet) ? NumberFormat.For(home.Book.Styles[p.Sheet.StyleAt(p.At.Row, p.At.Col)].Format).Format(p.Sheet.ValueAt(p.At.Row, p.At.Col), home.Book.Culture, home.Book.Date1904).Text : null;
    }

    /// <summary>All words on it, for those who cannot see them.</summary>
    public string Words => string.Join(" ", part.In(new ShapeBox(0, 0, 1, 1)).Select(p => CellText(p.Part) ?? p.Part.Text?.Plain.Replace('\n', ' ') ?? "").Where(t => t.Length > 0)).Trim();

    /// <summary>The words of one shape in a group, by the number the file has for it; empty when it has none.</summary>
    public string WordsOf(int id) => part.In(new ShapeBox(0, 0, 1, 1)).FirstOrDefault(p => p.Part.Id == id) is { } p ? (CellText(p.Part) ?? p.Part.Text?.Plain.Replace('\n', ' ') ?? "").Trim() : "";

    /// <summary>The numbers of all shapes in it, by which lines are tied to them.</summary>
    public IEnumerable<int> Ids => part.In(new ShapeBox(0, 0, 1, 1)).Select(p => p.Part.Id).Where(id => id > 0);

    private (Size Size, Rect Reach)? _reach;

    /// <summary>What can be seen of it, on the sheet: it may look out of its box, turned, with a thick line, or as a speech bubble whose tip lies far away.</summary>
    internal Rect ReachAt(Rect at)
    {
        if (_reach is not { } known || Math.Abs(known.Size.Width - at.Width) > 0.01 || Math.Abs(known.Size.Height - at.Height) > 0.01)
        {
            _reach = known = (at.Size, ShapePainter.ReachOf(part, at.Size));
        }
        var all = known.Reach;
        all.Offset(at.X, at.Y);
        // Lines, heads of arrows and shadows look out a little further still.
        var far = Math.Max(at.Width, at.Height) + 40;
        all.Union(Rect.Inflate(at, far, far));
        return all;
    }

    internal string Now => string.Join("\n", part.In(new ShapeBox(0, 0, 1, 1)).Where(p => p.Part.Cell is not null).Select(p => CellText(p.Part)));
}

/// <summary>Draws shapes, lines and boxes with words: on the screen, on paper and into PDF files alike.</summary>
/// <param name="texts">Finds letters.</param>
/// <param name="paper">The colour of the sheet.</param>
/// <param name="adapt">The sheet is dark: what lies on it without a filling of its own is changed as far as it takes to see it.</param>
public sealed class ShapePainter(TextMaker texts, Color paper, bool adapt)
{
    /// <summary>No shape is drawn larger: a file may claim any size, and a sheet is not larger than some millions of points either.</summary>
    internal const double Most = 3_000_000;

    /// <summary>A line of more dashes than this is drawn whole; nobody can see all of them, and Windows would work on them for minutes.</summary>
    private const double MostDashes = 20_000;

    private const double Point = TextMaker.Point;

    private static Size Within(Size size) => new(Math.Min(size.Width, Most), Math.Min(size.Height, Most));

    private readonly ConditionalWeakTable<ShapeInfo, Ready> _ready = [];
    private readonly ConditionalWeakTable<byte[], ImageSource> _images = [];
    private readonly Dictionary<(Color, double), SolidColorBrush> _brushes = [];

    /// <summary>For tests: how many shapes could not be drawn.</summary>
    internal static int Failures { get; private set; }

    /// <summary>The outlines of lines that cross each other are worked on for long: a scribble gets a plain shadow and a plain line.</summary>
    private static bool IsTangled(IReadOnlyList<PenStroke> strokes) => strokes.Count > 1000 || strokes.Count > 60 && ShapeTangle.Of(strokes) > 500;

    private sealed record Ready(double Width, double Height, double Zoom, string Words, DrawingGroup Drawing);

    public void Draw(DrawingContext dc, ShapeInfo shape, Rect at, double zoom)
    {
        dc.PushTransform(new TranslateTransform(at.X, at.Y));
        dc.DrawDrawing(Of(shape, Within(at.Size), zoom));
        dc.Pop();
    }

    /// <summary>Drawn only once as long as nothing changes, so scrolling stays quick.</summary>
    private DrawingGroup Of(ShapeInfo shape, Size size, double zoom)
    {
        var words = shape.Now;
        if (_ready.TryGetValue(shape, out var r) && Math.Abs(r.Width - size.Width) < 0.01 && Math.Abs(r.Height - size.Height) < 0.01 && r.Zoom == zoom && r.Words == words)
        {
            return r.Drawing;
        }
        var drawing = new DrawingGroup();
        try
        {
            using var dc = drawing.Open();
            foreach (var p in shape.Part.In(BoxOf(shape.Part, size)))
            {
                Draw(dc, p, shape.CellText(p.Part), zoom);
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // One shape that Windows cannot draw must not keep the others, and the cells around it, from being seen.
            Failures++;
            ShellHost.Log("shape: " + e);
            drawing = new DrawingGroup();
            using var dc = drawing.Open();
            dc.DrawRectangle(null, new Pen(Brushes.Gray, 2) { DashStyle = DashStyles.Dash }, new Rect(size));
        }
        drawing.Freeze();
        _ready.AddOrUpdate(shape, new Ready(size.Width, size.Height, zoom, words, drawing));
        return drawing;
    }

    /// <summary>The box of a shape in the place its anchor gives it.</summary>
    private static ShapeBox BoxOf(ShapePart part, Size size) => ShapePart.LiesAcross(part.Turn) ? ShapeBox.Around(new Spot(size.Width / 2, size.Height / 2), size.Height, size.Width) : new ShapeBox(0, 0, size.Width, size.Height);

    /// <summary>Whether a point lies on a shape: on what is filled, on its words, or close to its lines.</summary>
    /// <param name="shape">The shape.</param>
    /// <param name="at">Where its anchor lies.</param>
    /// <param name="point">The point.</param>
    /// <param name="zoom">The enlargement.</param>
    internal bool Hits(ShapeInfo shape, Rect at, Point point, double zoom)
    {
        const double near = 8;
        if (!shape.ReachAt(at).Contains(point))
        {
            return false;
        }
        foreach (var p in shape.Part.In(BoxOf(shape.Part, Within(at.Size))))
        {
            double w = p.Box.Width, h = p.Box.Height, back = -p.Turn * Math.PI / 180;
            if (p.Part.FormIn(Math.Max(w, 0.01), Math.Max(h, 0.01)) is not { } form)
            {
                continue;
            }
            // Counted from the middle of the shape, as if it were not turned.
            double x = point.X - at.X - p.Box.Middle.X, y = point.Y - at.Y - p.Box.Middle.Y;
            var local = new Point((x * Math.Cos(back)) - (y * Math.Sin(back)), (x * Math.Sin(back)) + (y * Math.Cos(back)));
            Point To(Spot s) => new((s.X - (w / 2)) * (p.FlipX ? -1 : 1), (s.Y - (h / 2)) * (p.FlipY ? -1 : 1));
            if ((p.Part.Text?.Plain.Length > 0 || p.Part.Cell is not null) && new Rect(-w / 2, -h / 2, w, h).Contains(local))
            {
                return true;
            }
            foreach (var way in form.Ways)
            {
                if (way.Strokes.Count == 0)
                {
                    continue;
                }
                var g = Geometry(way.Strokes, To, true);
                if (p.Part.Fill is not null && way.Shade != WayShade.None && g.FillContains(local) || p.Part.Line is { } line && way.HasLine && g.StrokeContains(new Pen(Brushes.Black, Math.Max(near * 2, line.Width * Point * zoom)), local))
                {
                    return true;
                }
            }
        }
        return false;
    }

    /// <summary>Everything that can be seen of a shape, counted from the corner of its anchor: the tip of a speech bubble may lie far away.</summary>
    internal static Rect ReachOf(ShapePart part, Size size)
    {
        size = Within(size);
        var all = new Rect(size);
        foreach (var p in part.In(BoxOf(part, size)))
        {
            double w = p.Box.Width, h = p.Box.Height, cos = Math.Cos(p.Turn * Math.PI / 180), sin = Math.Sin(p.Turn * Math.PI / 180);
            var middle = p.Box.Middle;
            Point To(Spot s) => ((s.X - (w / 2)) * (p.FlipX ? -1 : 1), (s.Y - (h / 2)) * (p.FlipY ? -1 : 1)) is var (x, y) ? new Point(middle.X + (x * cos) - (y * sin), middle.Y + (x * sin) + (y * cos)) : default;
            foreach (var way in p.Part.FormIn(Math.Max(w, 0.01), Math.Max(h, 0.01))?.Ways ?? [])
            {
                if (way.Strokes.Count > 0 && Geometry(way.Strokes, To, true).Bounds is { IsEmpty: false } box)
                {
                    all.Union(box);
                }
            }
        }
        return all;
    }

    // ---- One shape ----

    private void Draw(DrawingContext dc, PlacedShape p, string? cellText, double zoom)
    {
        var part = p.Part;
        double w = p.Box.Width, h = p.Box.Height;
        if (part.FormIn(Math.Max(w, 0.01), Math.Max(h, 0.01)) is not { } form)
        {
            return;
        }
        var middle = p.Box.Middle;
        dc.PushTransform(new TranslateTransform(middle.X, middle.Y));
        var turned = Math.Abs(p.Turn % 360) > 1e-9;
        if (turned)
        {
            dc.PushTransform(new RotateTransform(p.Turn));
        }
        double fx = p.FlipX ? -1 : 1, fy = p.FlipY ? -1 : 1;
        Point To(Spot s) => new((s.X - (w / 2)) * fx, (s.Y - (h / 2)) * fy);
        if (part is { Shadow: { } shadow, Fill: not null } && form.Ways.Where(x => x.Shade == WayShade.Usual).SelectMany(x => x.Strokes).ToList() is { Count: > 0 } whole)
        {
            Shadow(dc, shadow, Geometry(whole, To, true), p, zoom, IsTangled(whole));
        }
        foreach (var way in form.Ways)
        {
            if (way.Strokes.Count == 0)
            {
                continue;
            }
            var geometry = way.Shade != WayShade.None && part.Fill is not null ? Geometry(way.Strokes, To, true) : null;
            if (geometry is not null)
            {
                Fill(dc, geometry, part.Fill!, way.Shade, new Rect(-w / 2, -h / 2, w, h), p);
            }
            if (way.HasLine && part.Line is { Width: >= 0 } line)
            {
                Line(dc, line, way.Strokes, To, geometry, zoom, part.IsLine);
            }
        }
        if (part.Text is { } text && (cellText is not null || text.Paragraphs.Any(x => x.Runs.Count > 0)))
        {
            var box = new Rect(To(new Spot(form.TextLeft, form.TextTop)), To(new Spot(form.TextRight, form.TextBottom)));
            double turn = p.FlipY ? 180 : 0;
            if (part.TextBox is { } own && part.Box is { Width: > 0, Height: > 0 } all)
            {
                double sx = w / all.Width, sy = h / all.Height;
                var at = To(new Spot((own.Box.Middle.X - all.X) * sx, (own.Box.Middle.Y - all.Y) * sy));
                box = new Rect(at.X - (own.Box.Width * sx / 2), at.Y - (own.Box.Height * sy / 2), own.Box.Width * sx, own.Box.Height * sy);
                turn += own.Turn - part.Turn;
            }
            if (text.Upright)
            {
                turn -= p.Turn;
            }
            var back = part.Fill switch { PlainFill { Ink: { Alpha: > 0.5 } ink } => ToColor(ink.Color), GradientFill { Stops: [var first, ..] } => ToColor(first.Ink.Color), PictureFill or PatternFill => Colors.White, _ => paper };
            Words(dc, text, cellText, box, turn + text.Turn, back, zoom);
        }
        if (turned)
        {
            dc.Pop();
        }
        dc.Pop();
    }

    internal static StreamGeometry Geometry(IReadOnlyList<PenStroke> strokes, Func<Spot, Point> to, bool filled)
    {
        var g = new StreamGeometry { FillRule = FillRule.EvenOdd };
        using (var c = g.Open())
        {
            var open = false;
            for (var i = 0; i < strokes.Count; i++)
            {
                var s = strokes[i];
                if (s.Move == PenMove.To || !open)
                {
                    // Closed or not is to be said at the beginning.
                    var closed = false;
                    for (var j = i + 1; j < strokes.Count && strokes[j].Move != PenMove.To; j++)
                    {
                        if (strokes[j].Move == PenMove.Close)
                        {
                            closed = true;
                            break;
                        }
                    }
                    c.BeginFigure(to(s.End), filled, closed);
                    open = true;
                    if (s.Move == PenMove.To)
                    {
                        continue;
                    }
                }
                switch (s.Move)
                {
                    case PenMove.Line: c.LineTo(to(s.End), true, true); break;
                    case PenMove.Curve: c.BezierTo(to(s.First), to(s.Second), to(s.End), true, true); break;
                    case PenMove.Close: open = false; break;
                }
            }
        }
        g.Freeze();
        return g;
    }

    // ---- Filling ----

    private static Color ToColor(Rgb c) => CellPainter.ToColor(c);

    private SolidColorBrush Brush(Color c, double alpha)
    {
        if (!_brushes.TryGetValue((c, alpha), out var b))
        {
            _brushes[(c, alpha)] = b = new SolidColorBrush(c) { Opacity = Math.Clamp(alpha, 0, 1) };
            b.Freeze();
        }
        return b;
    }

    /// <summary>The sides of a cube and the like: a fifth or two fifths of the way to black or white (measured).</summary>
    private static Color Shaded(Rgb c, WayShade shade)
    {
        var (to, part) = shade switch { WayShade.Darker => (0, 0.2), WayShade.Darken => (0, 0.4), WayShade.Lighter => (255, 0.2), WayShade.Lighten => (255, 0.4), _ => (0, 0.0) };
        byte Of(int v) => (byte)Math.Round(v + ((to - v) * part));
        return Color.FromRgb(Of(c.R), Of(c.G), Of(c.B));
    }

    private void Fill(DrawingContext dc, Geometry shape, ShapeFill fill, WayShade shade, Rect box, PlacedShape p)
    {
        switch (fill)
        {
            case PlainFill { Ink: var ink }:
                dc.DrawGeometry(Brush(Shaded(ink.Color, shade), ink.Alpha), null, shape);
                break;
            case GradientFill g:
                dc.DrawGeometry(Passage(g, shade, box, p), null, shape);
                break;
            case PatternFill { Kind: var kind, Front: var front, Back: var back }:
                // As it looks from far away: so much of the one colour, the rest of the other.
                var part = kind.StartsWith("pct", StringComparison.Ordinal) && int.TryParse(kind.AsSpan(3), out var percent) ? percent / 100.0 : kind.StartsWith("dk", StringComparison.Ordinal) ? 0.5 : kind.StartsWith("lt", StringComparison.Ordinal) ? 0.25 : 0.35;
                dc.DrawGeometry(Brush(Shaded(StyleMix(front.Color, back.Color, part), shade), (front.Alpha * part) + (back.Alpha * (1 - part))), null, shape);
                break;
            case PictureFill { Image: var bytes, Alpha: var alpha, Cut: var cut }:
                if (!_images.TryGetValue(bytes, out var image))
                {
                    if (WorkbookViewModel.Decode(bytes) is not { } read)
                    {
                        break;
                    }
                    _images.AddOrUpdate(bytes, image = read);
                }
                dc.PushClip(shape);
                dc.PushOpacity(alpha);
                // The whole picture is larger than the box by what is cut off.
                double wide = box.Width / (1 - cut.Left - cut.Right), high = box.Height / (1 - cut.Top - cut.Bottom);
                var mirrored = p.FlipX || p.FlipY;
                if (mirrored)
                {
                    dc.PushTransform(new ScaleTransform(p.FlipX ? -1 : 1, p.FlipY ? -1 : 1));
                }
                dc.DrawImage(image, new Rect(box.X - (cut.Left * wide), box.Y - (cut.Top * high), wide, high));
                if (mirrored)
                {
                    dc.Pop();
                }
                dc.Pop();
                dc.Pop();
                break;
        }
    }

    /// <summary>A shadow with a soft edge: some of them over each other, from a little larger than the shape to a little smaller, so that the darkness grows as it does in Excel (measured).</summary>
    private void Shadow(DrawingContext dc, ShapeShadow shadow, Geometry shape, PlacedShape p, double zoom, bool plain)
    {
        double by = Point * zoom, x = shadow.X * by, y = shadow.Y * by, soft = plain ? 0 : shadow.Blur * by * 0.75;
        if (!shadow.Turns)
        {
            var back = -p.Turn * Math.PI / 180;
            (x, y) = ((x * Math.Cos(back)) - (y * Math.Sin(back)), (x * Math.Sin(back)) + (y * Math.Cos(back)));
        }
        dc.PushTransform(new TranslateTransform(x, y));
        if (soft < 0.3)
        {
            dc.DrawGeometry(Brush(ToColor(shadow.Ink.Color), shadow.Ink.Alpha), null, shape);
        }
        else
        {
            const int layers = 9;
            var before = 0.0;
            for (var i = 0; i < layers; i++)
            {
                double t = (i + 1) / (double)layers, until = shadow.Ink.Alpha * t * t * (3 - (2 * t)), far = soft * (1 - (2 * (i + 0.5) / layers));
                var brush = Brush(ToColor(shadow.Ink.Color), before >= 1 ? 1 : (until - before) / (1 - before));
                before = until;
                var edge = Math.Abs(far) < 0.05 ? null : shape.GetWidenedPathGeometry(new Pen(brush, 2 * Math.Abs(far)) { LineJoin = PenLineJoin.Round });
                var layer = edge is null ? shape : new CombinedGeometry(far > 0 ? GeometryCombineMode.Union : GeometryCombineMode.Exclude, shape, edge).GetFlattenedPathGeometry(0.1, ToleranceType.Absolute);
                layer.Freeze();
                dc.DrawGeometry(brush, null, layer);
            }
        }
        dc.Pop();
    }

    private static Rgb StyleMix(Rgb a, Rgb b, double part)
    {
        int Of(int x, int y) => (int)Math.Round((x * part) + (y * (1 - part)));
        return new Rgb((Of(a.R, b.R) << 16) | (Of(a.G, b.G) << 8) | Of(a.B, b.B));
    }

    private static Brush Passage(GradientFill g, WayShade shade, Rect box, PlacedShape p)
    {
        var stops = new GradientStopCollection(g.Steps.Select(s => new GradientStop(Color.FromArgb((byte)Math.Round(s.Ink.Alpha * 255), Shaded(s.Ink.Color, shade).R, Shaded(s.Ink.Color, shade).G, Shaded(s.Ink.Color, shade).B), s.At)));
        Brush brush;
        if (g.Angle is { } angle)
        {
            angle *= Math.PI / 180;
            double dx = Math.Cos(angle), dy = Math.Sin(angle);
            if (g.Scaled)
            {
                // Places of the same colour run along the other diagonal of the box.
                (dx, dy) = (dx * box.Height, dy * box.Width);
                var l = Math.Sqrt((dx * dx) + (dy * dy));
                (dx, dy) = l > 0 ? (dx / l, dy / l) : (1, 0);
            }
            if (!g.Turns)
            {
                var back = -p.Turn * Math.PI / 180;
                (dx, dy) = ((dx * Math.Cos(back)) - (dy * Math.Sin(back)), (dx * Math.Sin(back)) + (dy * Math.Cos(back)));
            }
            else
            {
                (dx, dy) = (p.FlipX ? -dx : dx, p.FlipY ? -dy : dy);
            }
            // The first and the last colour are reached in the corners.
            var half = ((Math.Abs(dx) * box.Width) + (Math.Abs(dy) * box.Height)) / 2;
            brush = new LinearGradientBrush(stops, new Point(-dx * half, -dy * half), new Point(dx * half, dy * half)) { MappingMode = BrushMappingMode.Absolute };
        }
        else
        {
            var focus = new Point(box.X + (box.Width * (p.FlipX ? 1 - g.Focus.X : g.Focus.X)), box.Y + (box.Height * (p.FlipY ? 1 - g.Focus.Y : g.Focus.Y)));
            brush = new RadialGradientBrush(stops) { MappingMode = BrushMappingMode.Absolute, Center = focus, GradientOrigin = focus, RadiusX = Math.Max(0.1, box.Width * Math.Max(g.Focus.X, 1 - g.Focus.X) * 1.2), RadiusY = Math.Max(0.1, box.Height * Math.Max(g.Focus.Y, 1 - g.Focus.Y) * 1.2) };
        }
        brush.Freeze();
        return brush;
    }

    // ---- Lines ----

    /// <summary>The patterns of lines, in the thickness of the line (measured). With round or square ends the dashes are shorter by as much as the ends add.</summary>
    private static double[] DashesOf(string dash) => dash switch
    {
        "dot" => [1, 3], "dash" => [4, 3], "lgDash" => [8, 3], "dashDot" => [4, 3, 1, 3], "lgDashDot" => [8, 3, 1, 3], "lgDashDotDot" => [8, 3, 1, 3, 1, 3], "sysDash" => [3, 1], "sysDot" => [1, 1], "sysDashDot" => [3, 1, 1, 1], "sysDashDotDot" => [3, 1, 1, 1, 1, 1], _ => [],
    };

    /// <summary>A colour for something that lies on the bare sheet.</summary>
    private Color Seen(Rgb c, double least) => ToColor(c) is var own && adapt && CellPainter.Contrast(own, paper) < least ? CellPainter.Readable(own, paper, least) : own;

    private void Line(DrawingContext dc, ShapeLine line, IReadOnlyList<PenStroke> strokes, Func<Spot, Point> to, Geometry? ready, double zoom, bool isLine)
    {
        // No line is thinner than what can be seen: zero means the thinnest there is.
        var width = Math.Max(0.5, line.Width * Point * zoom);
        var brush = Brush(Seen(line.Ink.Color, isLine ? 3 : 1.6), line.Ink.Alpha);
        var hasHeads = (line.Begin is not null || line.End is not null) && strokes.All(s => s.Move != PenMove.Close) && strokes.Count > 1;
        if (hasHeads)
        {
            var points = strokes.Select(s => new PenStroke(s.Move, Back(to(s.End)), Back(to(s.First)), Back(to(s.Second)))).ToList();
            static Spot Back(Point p) => new(p.X, p.Y);
            // Heads are not smaller than those of a line of two points.
            var size = Math.Max(width, 2 * Point * zoom);
            var last = points.Count - 1;
            if (line.End is { } end && points[last].Move != PenMove.To)
            {
                if (points[last].Move == PenMove.Curve)
                {
                    var bent = new Bend(points[last - 1].End, points[last].First, points[last].Second, points[last].End);
                    points[last] = Tipped(dc, end, bent, size, width, brush) is var b ? new PenStroke(PenMove.Curve, b.To, b.First, b.Second) : default;
                }
                else
                {
                    points[last] = points[last] with { End = Head(dc, end, points[last - 1].End, points[last].End, size, width, brush) };
                }
            }
            if (line.Begin is { } begin && points[0].Move == PenMove.To && points[1].Move != PenMove.To)
            {
                if (points[1].Move == PenMove.Curve)
                {
                    var b = Tipped(dc, begin, new Bend(points[1].End, points[1].Second, points[1].First, points[0].End), size, width, brush);
                    (points[0], points[1]) = (points[0] with { End = b.To }, new PenStroke(PenMove.Curve, b.From, b.Second, b.First));
                }
                else
                {
                    points[0] = points[0] with { End = Head(dc, begin, points[1].End, points[0].End, size, width, brush) };
                }
            }
            (strokes, to, ready) = (points, s => new Point(s.X, s.Y), null);
        }
        var shape = ready ?? Geometry(strokes, to, false);
        var join = line.Join switch { "miter" => PenLineJoin.Miter, "bevel" => PenLineJoin.Bevel, _ => PenLineJoin.Round };
        var cap = line.Cap switch { "rnd" => PenLineCap.Round, "sq" => PenLineCap.Square, _ => PenLineCap.Flat };
        var pen = new Pen(brush, width) { LineJoin = join, MiterLimit = 8, StartLineCap = cap, EndLineCap = cap, DashCap = cap };
        if (DashesOf(line.Dash) is { Length: > 0 } dashes && shape.Bounds is { IsEmpty: false } bounds && (bounds.Width + bounds.Height) * 2 / (width * dashes.Sum()) < MostDashes)
        {
            pen.DashStyle = new DashStyle(cap == PenLineCap.Flat ? dashes : dashes.Select((d, i) => i % 2 == 0 ? Math.Max(0, d - 1) : d + 1), 0);
        }
        pen.Freeze();
        if (line.Lines is "dbl" or "thickThin" or "thinThick" or "tri" && line.Dash.Length == 0 && line.Width >= 1.5 && !IsTangled(strokes))
        {
            // Several lines beside each other are one with the room between them taken out.
            var whole = shape.GetWidenedPathGeometry(pen);
            Geometry Within(double part) => shape.GetWidenedPathGeometry(new Pen(brush, width * part) { LineJoin = join, MiterLimit = 8, StartLineCap = PenLineCap.Square, EndLineCap = PenLineCap.Square });
            var left = line.Lines == "tri" ? new CombinedGeometry(GeometryCombineMode.Union, new CombinedGeometry(GeometryCombineMode.Exclude, whole, Within(2 / 3.0)), new CombinedGeometry(GeometryCombineMode.Intersect, whole, Within(1 / 3.0))) : new CombinedGeometry(GeometryCombineMode.Exclude, whole, Within(1 / 3.0));
            var flat = left.GetFlattenedPathGeometry(0.02, ToleranceType.Absolute);
            flat.Freeze();
            dc.DrawGeometry(brush, null, flat);
            return;
        }
        dc.DrawGeometry(null, pen, shape);
    }

    /// <summary>A curve with the two points that pull at it.</summary>
    private readonly record struct Bend(Spot From, Spot First, Spot Second, Spot To)
    {
        public Spot At(double t)
        {
            var u = 1 - t;
            double a = u * u * u, b = 3 * u * u * t, c = 3 * u * t * t, d = t * t * t;
            return new Spot((a * From.X) + (b * First.X) + (c * Second.X) + (d * To.X), (a * From.Y) + (b * First.Y) + (c * Second.Y) + (d * To.Y));
        }

        /// <summary>The same curve, only up to a part of its way.</summary>
        public Bend Until(double t)
        {
            Spot Mix(Spot a, Spot b) => new(a.X + ((b.X - a.X) * t), a.Y + ((b.Y - a.Y) * t));
            Spot a = Mix(From, First), b = Mix(First, Second), c = Mix(Second, To), d = Mix(a, b), e = Mix(b, c);
            return new Bend(From, a, d, Mix(d, e));
        }
    }

    /// <summary>Draws the head at the end of a curve, and says what is left of the curve. The head points the way from where its base lies on the curve to the tip (seen in Excel), which is not where the curve itself goes at its very end.</summary>
    private static Bend Tipped(DrawingContext dc, LineHead head, Bend bend, double size, double width, Brush brush)
    {
        static double Far(Spot a, Spot b) => Math.Sqrt(((a.X - b.X) * (a.X - b.X)) + ((a.Y - b.Y) * (a.Y - b.Y)));
        // The last place on the curve that is as far from the tip as something.
        double Back(double far)
        {
            double near = 1, off = 1;
            while (off > 0 && Far(bend.At(off), bend.To) < far)
            {
                (near, off) = (off, off - 0.02);
            }
            off = Math.Max(0, off);
            for (var i = 0; i < 24; i++)
            {
                var middle = (near + off) / 2;
                (near, off) = Far(bend.At(middle), bend.To) < far ? (middle, off) : (near, middle);
            }
            return off;
        }
        var from = bend.At(Back(new double[] { 2, 3, 5 }[head.Length] * size));
        if (Far(from, bend.To) < 1e-6)
        {
            return bend;
        }
        var end = Head(dc, head, from, bend.To, size, width, brush);
        return Far(end, bend.To) is > 1e-6 and var cut ? bend.Until(Back(cut)) with { To = end } : bend;
    }

    /// <summary>Draws the head of an arrow, and says where the line has to end so that it does not look out of it (all measured).</summary>
    private static Spot Head(DrawingContext dc, LineHead head, Spot from, Spot tip, double size, double width, Brush brush)
    {
        double dx = tip.X - from.X, dy = tip.Y - from.Y, l = Math.Sqrt((dx * dx) + (dy * dy));
        if (l < 1e-6)
        {
            return tip;
        }
        (dx, dy) = (dx / l, dy / l);
        double[] times = [2, 3, 5];
        double wide = times[head.Width] * size, length = times[head.Length] * size;
        // Along the line, counted back from the tip, and across it.
        Point At(double back, double side) => new(tip.X - (dx * back) - (dy * side), tip.Y - (dy * back) + (dx * side));
        Spot End(double back) => At(Math.Min(back, l), 0) is var p ? new Spot(p.X, p.Y) : tip;
        void Fill(params Point[] points)
        {
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(points[0], true, true);
                c.PolyLineTo(points[1..], true, false);
            }
            g.Freeze();
            dc.DrawGeometry(brush, null, g);
        }
        switch (head.Kind)
        {
            case "triangle":
                Fill(At(0, 0), At(length, wide / 2), At(length, -wide / 2));
                return End(length - (width / 2));
            case "stealth":
                Fill(At(0, 0), At(length, wide / 2), At(length * 2 / 3, 0), At(length, -wide / 2));
                return End(length * 2 / 3);
            case "diamond":
                Fill(At(-length / 2, 0), At(0, wide / 2), At(length / 2, 0), At(0, -wide / 2));
                return tip;
            case "oval":
                dc.PushTransform(new RotateTransform(Math.Atan2(dy, dx) * 180 / Math.PI, tip.X, tip.Y));
                dc.DrawEllipse(brush, null, new Point(tip.X, tip.Y), length / 2, wide / 2);
                dc.Pop();
                return tip;
            case "arrow":
                double[] open = [2.5, 3.5, 5], along = [2, 3, 4.5];
                double half = open[head.Width] * size / 2, long_ = along[head.Length] * size, sharp = width / 2 / Math.Sin(Math.Atan2(half, long_));
                var way = new StreamGeometry();
                using (var c = way.Open())
                {
                    c.BeginFigure(At(sharp + long_, half), false, false);
                    c.LineTo(At(sharp, 0), true, false);
                    c.LineTo(At(sharp + long_, -half), true, false);
                }
                way.Freeze();
                dc.DrawGeometry(null, new Pen(brush, width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Miter, MiterLimit = 20 }, way);
                return End(sharp);
            default:
                return tip;
        }
    }

    // ---- Words ----

    /// <summary>The words as they stand in a box of a certain size: also asked by who makes the box as high as its words.</summary>
    internal ShapeWords Lay(ShapeText text, string? cellText, Size room, double zoom, Color back)
    {
        // Letters on the bare sheet are changed on a dark one, those on a filling only where nobody could read them.
        Brush Of(Ink ink) => Brush(adapt && back == paper ? Seen(ink.Color, 4.5) : ToColor(ink.Color), ink.Alpha);
        // Hollow letters: where their filling is hardly seen, the line around them is what one reads.
        Brush Letters(ShapeRun r) => Of(r.Edge is { } edge && CellPainter.Contrast(ToColor(r.Ink.Color), back) < 1.6 ? edge : r.Ink);
        return new ShapeWords(text, cellText, room, zoom, texts, Letters, Of);
    }

    private void Words(DrawingContext dc, ShapeText text, string? cellText, Rect box, double turn, Color back, double zoom)
    {
        var by = Point * zoom;
        var inner = new Rect(box.X + (text.Left * by), box.Y + (text.Top * by), Math.Max(0, box.Width - ((text.Left + text.Right) * by)), Math.Max(0, box.Height - ((text.Top + text.Bottom) * by)));
        var across = text.Turn != 0;
        var middle = new Point(inner.X + (inner.Width / 2), inner.Y + (inner.Height / 2));
        var room = across ? new Size(inner.Height, inner.Width) : inner.Size;
        var words = Lay(text, cellText, room, zoom, back);
        if (words.IsEmpty)
        {
            return;
        }
        dc.PushTransform(new TranslateTransform(middle.X, middle.Y));
        var turned = Math.Abs(turn % 360) > 1e-9;
        if (turned)
        {
            dc.PushTransform(new RotateTransform(turn));
        }
        if (text.Clips)
        {
            // Excel leaves out the lines that do not fit into the shape, and cuts off what is too long.
            double left = (across ? text.Top : text.Left) * by, right = (across ? text.Bottom : text.Right) * by, above = (across ? text.Right : text.Top) * by, below = (across ? text.Left : text.Bottom) * by;
            dc.PushClip(new RectangleGeometry(new Rect((-room.Width / 2) - left, (-room.Height / 2) - above - 2, room.Width + left + right, room.Height + above + below + 4)));
            words.Draw(dc, new Point(-room.Width / 2, -room.Height / 2), 0, room.Height);
            dc.Pop();
        }
        else
        {
            words.Draw(dc, new Point(-room.Width / 2, -room.Height / 2), double.MinValue, double.MaxValue);
        }
        if (turned)
        {
            dc.Pop();
        }
        dc.Pop();
    }
}
