// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Matrix.Shell.Pdf;

/// <summary>
/// Turns what WPF has drawn into the drawing commands of a page. What the format has no word for (brushes made of pictures, for
/// instance) goes in as a picture of itself, so nothing is ever left out.
/// </summary>
internal sealed class PdfCanvas(PdfDocument document)
{
    private readonly StringBuilder _b = new();
    private readonly SortedDictionary<string, int> _fonts = new(StringComparer.Ordinal);
    private readonly SortedDictionary<string, int> _images = new(StringComparer.Ordinal);
    private readonly SortedDictionary<string, int> _states = new(StringComparer.Ordinal);
    private readonly SortedDictionary<string, int> _shadings = new(StringComparer.Ordinal);
    private readonly Stack<Now> _saved = new();
    private Now _now = Now.Start;
    private double _opacity = 1;

    /// <summary>What can be seen of what is drawn now, in its own measure.</summary>
    private Rect _seen = new(-1e9, -1e9, 2e9, 2e9);

    /// <summary>What the page is set to at this point; only changes are written.</summary>
    private readonly record struct Now(string Fill, string Line, string Width, string Dash, int Cap, int Join, string Miter, string State)
    {
        public static readonly Now Start = new("0 0 0", "0 0 0", "1", "[] 0", 0, 0, "10", "");
    }

    public string Content => _b.ToString();

    public string Resources
    {
        get
        {
            static string Of(string kind, SortedDictionary<string, int> all) => all.Count == 0 ? "" : $"/{kind} << {string.Join(' ', all.Select(a => $"/{a.Key} {a.Value} 0 R"))} >> ";
            return Of("Font", _fonts) + Of("XObject", _images) + Of("ExtGState", _states) + Of("Shading", _shadings);
        }
    }

    public void Draw(Drawing? d)
    {
        switch (d)
        {
            case DrawingGroup g:
                Group(g);
                break;
            case GeometryDrawing { Geometry: { } shape } g when Knows(g.Brush, shape) && Knows(g.Pen?.Brush, null):
                Shape(shape, g.Brush, g.Pen);
                break;
            case GlyphRunDrawing { GlyphRun: { } run } g when g.ForegroundBrush is SolidColorBrush solid:
                Letters(run, solid);
                break;
            case GlyphRunDrawing { GlyphRun: { } run } g when g.ForegroundBrush is { } brush:
                Draw(new GeometryDrawing(brush, null, run.BuildGeometry()));
                break;
            case ImageDrawing { ImageSource: { } source } i when source is BitmapSource && document.ImageOf(source) is { } image:
                Save();
                State(_opacity, _opacity);
                // Pictures of the format stand on their feet, but the page is counted from the top.
                Line($"{N(i.Rect.Width)} 0 0 {N(-i.Rect.Height)} {N(i.Rect.X)} {N(i.Rect.Bottom)} cm /{image.Name} Do");
                _images[image.Name] = image.Id;
                Restore();
                break;
            case null or GeometryDrawing { Geometry: null } or GlyphRunDrawing { GlyphRun: null } or GlyphRunDrawing { ForegroundBrush: null }:
                break;
            default:
                Picture(d);
                break;
        }
    }

    private void Group(DrawingGroup g)
    {
        if (g.Children.Count == 0 || g.Opacity <= 0)
        {
            return;
        }
        if (g.OpacityMask is not null)
        {
            Picture(g);
            return;
        }
        var turned = g.Transform is { } t && !t.Value.IsIdentity;
        if (!turned && g.ClipGeometry is null && g.Opacity >= 1)
        {
            foreach (var c in g.Children)
            {
                Draw(c);
            }
            return;
        }
        var (before, seen) = (_opacity, _seen);
        _opacity *= Math.Min(1, g.Opacity);
        Save();
        if (g.ClipGeometry is { } clip)
        {
            _seen = Rect.Intersect(_seen, clip.Bounds);
            Line(Way(clip, false) is { Length: > 0 } way ? $"{way}{(IsEvenOdd(clip) ? "W*" : "W")} n" : "0 0 0 0 re W n");
        }
        if (turned)
        {
            var m = g.Transform.Value;
            if (m.HasInverse && !_seen.IsEmpty)
            {
                var back = m;
                back.Invert();
                _seen = Rect.Transform(_seen, back);
            }
            Line($"{Fine(m.M11)} {Fine(m.M12)} {Fine(m.M21)} {Fine(m.M22)} {N(m.OffsetX)} {N(m.OffsetY)} cm");
        }
        foreach (var c in g.Children)
        {
            Draw(c);
        }
        Restore();
        (_opacity, _seen) = (before, seen);
    }

    // ---- Shapes ----

    private static bool Knows(Brush? brush, Geometry? shape) => brush switch
    {
        null or SolidColorBrush => true,
        LinearGradientBrush g => shape is not null && g.SpreadMethod == GradientSpreadMethod.Pad && g.GradientStops.Count > 1 && g.GradientStops.All(s => s.Color.A == 255) && g.Transform.Value.IsIdentity && g.RelativeTransform.Value.IsIdentity,
        _ => false,
    };

    private void Shape(Geometry shape, Brush? brush, Pen? pen)
    {
        if (brush is LinearGradientBrush gradient)
        {
            if (shape.Bounds is { IsEmpty: false, Width: > 0, Height: > 0 } box && Way(shape, false) is { Length: > 0 } room)
            {
                Save();
                Line($"{room}{(IsEvenOdd(shape) ? "W*" : "W")} n");
                State(_opacity * gradient.Opacity, 1);
                var name = "S" + _shadings.Count.ToString(CultureInfo.InvariantCulture);
                _shadings[name] = Shading(gradient, box);
                Line($"/{name} sh");
                Restore();
            }
            brush = null;
        }
        var fill = brush as SolidColorBrush;
        var line = pen is { Thickness: > 0, Brush: SolidColorBrush } ? pen : null;
        double inside = fill is null ? 0 : Alpha(fill), around = line is null ? 0 : Alpha((SolidColorBrush)line.Brush);
        if (inside <= 0 && around <= 0)
        {
            return;
        }
        State(inside > 0 ? inside : 1, around > 0 ? around : 1);
        // Where a part of the edge is not to be drawn, filling and drawing the edge take two ways.
        var apart = inside > 0 && around > 0 && shape is not (RectangleGeometry or EllipseGeometry or LineGeometry);
        if (inside > 0)
        {
            Set(ref _now, _now with { Fill = Rgb(fill!.Color) }, n => n.Fill + " rg");
        }
        if (around > 0)
        {
            Use(line!);
        }
        var paint = IsEvenOdd(shape) ? "*" : "";
        if (inside > 0 && (around <= 0 || apart))
        {
            Paint(Way(shape, false), "f" + paint);
        }
        if (around > 0)
        {
            Paint(Way(shape, true), inside > 0 && !apart ? "B" + paint : "S");
        }
    }

    private void Paint(string way, string how)
    {
        if (way.Length > 0)
        {
            Line(way + how);
        }
    }

    private void Use(Pen pen)
    {
        var dashes = pen.DashStyle?.Dashes is { Count: > 0 } d && d.Any(x => x > 0) ? d : null;
        static int Cap(PenLineCap c) => c switch { PenLineCap.Round => 1, PenLineCap.Square => 2, _ => 0 };
        var to = _now with
        {
            Line = Rgb(((SolidColorBrush)pen.Brush).Color),
            Width = N(pen.Thickness),
            // Dashes are counted in the thickness of the line.
            Dash = dashes is null ? "[] 0" : $"[{string.Join(' ', (dashes.Count % 2 == 1 ? dashes.Concat(dashes) : dashes).Select(x => N(Math.Max(0, x) * pen.Thickness)))}] {N(pen.DashStyle!.Offset * pen.Thickness)}",
            Cap = Cap(dashes is null ? pen.StartLineCap : pen.DashCap),
            Join = pen.LineJoin switch { PenLineJoin.Round => 1, PenLineJoin.Bevel => 2, _ => 0 },
            Miter = N(Math.Max(1, pen.MiterLimit)),
        };
        if (to.Line != _now.Line)
        {
            Line(to.Line + " RG");
        }
        if (to.Width != _now.Width)
        {
            Line(to.Width + " w");
        }
        if (to.Dash != _now.Dash)
        {
            Line(to.Dash + " d");
        }
        if (to.Cap != _now.Cap)
        {
            Line(to.Cap + " J");
        }
        if (to.Join != _now.Join)
        {
            Line(to.Join + " j");
        }
        if (to.Miter != _now.Miter)
        {
            Line(to.Miter + " M");
        }
        _now = to;
    }

    private static bool IsEvenOdd(Geometry g) => g switch
    {
        StreamGeometry s => s.FillRule == FillRule.EvenOdd,
        PathGeometry p => p.FillRule == FillRule.EvenOdd,
        GeometryGroup x => x.FillRule == FillRule.EvenOdd,
        _ => false,
    };

    /// <summary>The way around a shape.</summary>
    /// <param name="g">The shape.</param>
    /// <param name="edge">For drawing the edge: parts that have none are left out.</param>
    private static string Way(Geometry g, bool edge)
    {
        var b = new StringBuilder();
        var plain = g.Transform is null || g.Transform.Value.IsIdentity;
        switch (g)
        {
            case RectangleGeometry { Rect.IsEmpty: true }:
                return "";
            case RectangleGeometry { RadiusX: 0 } or RectangleGeometry { RadiusY: 0 } when plain:
                var r = ((RectangleGeometry)g).Rect;
                return $"{N(r.X)} {N(r.Y)} {N(r.Width)} {N(r.Height)} re ";
            case LineGeometry l when plain:
                return $"{At(l.StartPoint)} m {At(l.EndPoint)} l ";
        }
        var path = PathGeometry.CreateFromGeometry(g);
        if (path.Figures.Any(f => f.Segments.Any(s => s is ArcSegment)))
        {
            // Arcs are not known there; so many short lines that nobody sees them.
            path = path.GetFlattenedPathGeometry(0.005, ToleranceType.Absolute);
        }
        var m = path.Transform?.Value ?? System.Windows.Media.Matrix.Identity;
        string To(Point p) => At(m.Transform(p));
        foreach (var f in path.Figures)
        {
            if (!edge && !f.IsFilled)
            {
                continue;
            }
            b.Append(To(f.StartPoint)).Append(" m ");
            var at = f.StartPoint;
            foreach (var s in f.Segments)
            {
                var drawn = !edge || s.IsStroked;
                void Straight(Point p)
                {
                    b.Append(To(p)).Append(drawn ? " l " : " m ");
                    at = p;
                }
                void Curve(Point p, Point q, Point end)
                {
                    b.Append(drawn ? $"{To(p)} {To(q)} {To(end)} c " : To(end) + " m ");
                    at = end;
                }
                // The other kind of curve has one point to go by instead of two.
                void Simple(Point p, Point end) => Curve(at + ((p - at) * (2 / 3.0)), end + ((p - end) * (2 / 3.0)), end);
                switch (s)
                {
                    case LineSegment l:
                        Straight(l.Point);
                        break;
                    case PolyLineSegment l:
                        foreach (var p in l.Points)
                        {
                            Straight(p);
                        }
                        break;
                    case BezierSegment c:
                        Curve(c.Point1, c.Point2, c.Point3);
                        break;
                    case PolyBezierSegment c:
                        for (var i = 0; i + 2 < c.Points.Count; i += 3)
                        {
                            Curve(c.Points[i], c.Points[i + 1], c.Points[i + 2]);
                        }
                        break;
                    case QuadraticBezierSegment c:
                        Simple(c.Point1, c.Point2);
                        break;
                    case PolyQuadraticBezierSegment c:
                        for (var i = 0; i + 1 < c.Points.Count; i += 2)
                        {
                            Simple(c.Points[i], c.Points[i + 1]);
                        }
                        break;
                }
            }
            if (f.IsClosed)
            {
                b.Append("h ");
            }
        }
        return b.ToString();
    }

    private int Shading(LinearGradientBrush g, Rect box)
    {
        var relative = g.MappingMode == BrushMappingMode.RelativeToBoundingBox;
        Point Place(Point p) => relative ? new Point(box.X + (p.X * box.Width), box.Y + (p.Y * box.Height)) : p;
        var stops = g.GradientStops.OrderBy(s => s.Offset).Select(s => (At: Math.Clamp(s.Offset, 0, 1), s.Color)).ToList();
        if (stops[0].At > 0)
        {
            stops.Insert(0, (0, stops[0].Color));
        }
        if (stops[^1].At < 1)
        {
            stops.Add((1, stops[^1].Color));
        }
        var parts = stops.Zip(stops.Skip(1)).Where(p => p.Second.At > p.First.At).ToList();
        string Step((double At, Color Color) a, (double At, Color Color) z) => $"<< /FunctionType 2 /Domain [0 1] /C0 [{Rgb(a.Color)}] /C1 [{Rgb(z.Color)}] /N 1 >>";
        var function = parts.Count == 1 ? Step(parts[0].First, parts[0].Second)
            : $"<< /FunctionType 3 /Domain [0 1] /Functions [{string.Join(' ', parts.Select(p => Step(p.First, p.Second)))}] /Bounds [{string.Join(' ', parts.Skip(1).Select(p => N(p.First.At)))}] /Encode [{string.Join(' ', parts.Select(_ => "0 1"))}] >>";
        return document.File.Add($"<< /ShadingType 2 /ColorSpace /DeviceRGB /Coords [{At(Place(g.StartPoint))} {At(Place(g.EndPoint))}] /Function {function} /Extend [true true] >>");
    }

    // ---- Texts ----

    private void Letters(GlyphRun run, SolidColorBrush brush)
    {
        var alpha = Alpha(brush);
        var most = run.FontRenderingEmSize;
        if (alpha <= 0 || run.GlyphIndices.Count == 0 || _seen.IsEmpty || run.BaselineOrigin.Y - (2 * most) > _seen.Bottom || run.BaselineOrigin.Y + (2 * most) < _seen.Top)
        {
            return;
        }
        var face = run.GlyphTypeface;
        // Letters lying on their side are rare, and their places are counted in another way.
        if (run.IsSideways || document.FontOf(face) is not { } font)
        {
            Shape(run.BuildGeometry(), brush, null);
            return;
        }
        State(alpha, 1);
        Set(ref _now, _now with { Fill = Rgb(brush.Color) }, n => n.Fill + " rg");
        _fonts[font.Name] = font.Id;
        var size = run.FontRenderingEmSize;
        var fromRight = run.BidiLevel % 2 == 1;
        var lean = face.StyleSimulations.HasFlag(StyleSimulations.ItalicSimulation) ? 0.342 : 0;
        var isBold = face.StyleSimulations.HasFlag(StyleSimulations.BoldSimulation);
        if (isBold)
        {
            // A font without bold letters: their edges are drawn, too.
            Use(new Pen(new SolidColorBrush(brush.Color), size / 32) { LineJoin = PenLineJoin.Round });
            Line("2 Tr");
        }
        // Letters that are cut off are left out: nobody is to find more in the file than what is seen.
        var hides = new bool[run.GlyphIndices.Count];
        if (!run.GlyphOffsets?.Any(o => o != default) ?? true)
        {
            double start = run.BaselineOrigin.X, room = size / 4;
            for (var i = 0; i < hides.Length; i++)
            {
                var end = start + (fromRight ? -run.AdvanceWidths[i] : run.AdvanceWidths[i]);
                hides[i] = run.AdvanceWidths[i] > 0 && (Math.Max(start, end) + room < _seen.Left || Math.Min(start, end) - room > _seen.Right);
                start = end;
            }
        }
        Means(run, font, hides);
        _b.Append("BT /").Append(font.Name).Append(' ').Append(N(size)).Append(" Tf ");
        // Letters whose places follow from their widths go together; the rest is put right by hand.
        double x = run.BaselineOrigin.X, drift = 0;
        StringBuilder? line = null;
        void End()
        {
            if (line is not null)
            {
                _b.Append(line).Append(">] TJ ");
                line = null;
            }
        }
        for (var i = 0; i < run.GlyphIndices.Count; i++)
        {
            var glyph = run.GlyphIndices[i];
            var advance = run.AdvanceWidths[i];
            var offset = run.GlyphOffsets is { Count: > 0 } offsets ? offsets[i] : default;
            var stated = font.WidthOf(glyph) * size / 1000;
            if (fromRight)
            {
                x -= advance;
            }
            if (hides[i])
            {
                End();
                x += fromRight ? 0 : advance;
                continue;
            }
            if (line is null || offset != default || fromRight)
            {
                End();
                line = new StringBuilder($"1 0 {N(lean)} -1 {N(x + (fromRight ? -offset.X : offset.X))} {N(run.BaselineOrigin.Y - offset.Y)} Tm [<");
                drift = 0;
            }
            line.Append(glyph.ToString("X4", CultureInfo.InvariantCulture));
            if (offset != default || fromRight)
            {
                End();
                x += fromRight ? 0 : advance;
                continue;
            }
            x += advance;
            drift += advance - stated;
            var units = Math.Round(-drift * 1000 / size, 1);
            if (Math.Abs(units) >= 1)
            {
                line.Append('>').Append(N(units)).Append('<');
                drift += units * size / 1000;
            }
        }
        End();
        _b.Append("ET\n");
        if (isBold)
        {
            Line("0 Tr");
        }
    }

    /// <summary>Notes what the letters of a run stand for.</summary>
    private static void Means(GlyphRun run, PdfFont font, bool[] hides)
    {
        if (run.Characters is not { Count: > 0 } text)
        {
            for (var g = 0; g < hides.Length; g++)
            {
                if (!hides[g])
                {
                    font.Use(run.GlyphIndices[g], "");
                }
            }
            return;
        }
        var map = run.ClusterMap;
        for (var i = 0; i < text.Count;)
        {
            var glyph = map is { Count: > 0 } ? map[i] : i;
            var end = i + 1;
            while (end < text.Count && (map is { Count: > 0 } ? map[end] : end) == glyph)
            {
                end++;
            }
            var next = end < text.Count ? map is { Count: > 0 } ? map[end] : end : run.GlyphIndices.Count;
            // Several letters may be drawn as one, and one as several: then the first of them stands for all.
            for (var g = (int)glyph; g < next && g < run.GlyphIndices.Count; g++)
            {
                if (hides[g])
                {
                    continue;
                }
                font.Use(run.GlyphIndices[g], g == glyph ? new string([.. text.Skip(i).Take(end - i)]) : "");
            }
            i = end;
        }
    }

    // ---- What cannot be said in another way ----

    private void Picture(Drawing d)
    {
        var box = d.Bounds;
        if (box.IsEmpty || box.Width <= 0 || box.Height <= 0)
        {
            return;
        }
        // Three dots to a unit: 288 to an inch.
        var fine = Math.Min(3, 4000 / Math.Max(box.Width, box.Height));
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new MatrixTransform(fine, 0, 0, fine, -box.X * fine, -box.Y * fine));
            dc.DrawDrawing(d);
        }
        var bitmap = new RenderTargetBitmap(Math.Max(1, (int)Math.Ceiling(box.Width * fine)), Math.Max(1, (int)Math.Ceiling(box.Height * fine)), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        Draw(new ImageDrawing(bitmap, new Rect(box.X, box.Y, bitmap.PixelWidth / fine, bitmap.PixelHeight / fine)));
    }

    // ---- The state of the page ----

    private double Alpha(SolidColorBrush b) => b.Color.A / 255.0 * Math.Clamp(b.Opacity, 0, 1) * _opacity;

    private void State(double fill, double line)
    {
        if (fill >= 0.9995 && line >= 0.9995 && _now.State.Length == 0)
        {
            return;
        }
        var (name, id) = document.StateOf(fill, line);
        if (name != _now.State)
        {
            _states[name] = id;
            Line($"/{name} gs");
            _now = _now with { State = name };
        }
    }

    private void Set(ref Now now, Now to, Func<Now, string> say)
    {
        if (now != to)
        {
            Line(say(to));
            now = to;
        }
    }

    private void Save()
    {
        _saved.Push(_now);
        Line("q");
    }

    private void Restore()
    {
        _now = _saved.Pop();
        Line("Q");
    }

    private void Line(string text) => _b.Append(text).Append('\n');

    private static string N(double v) => PdfFile.N(v);

    private static string Fine(double v) => !double.IsFinite(v) || Math.Abs(v) < 0.0000005 ? "0" : v.ToString("0.#######", CultureInfo.InvariantCulture);

    private static string At(Point p) => $"{N(p.X)} {N(p.Y)}";

    private static string Rgb(Color c) => $"{N(c.R / 255.0)} {N(c.G / 255.0)} {N(c.B / 255.0)}";
}
