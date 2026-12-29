// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Charts;

/// <summary>What stands for the values: bars, lines, areas, points and slices.</summary>
public sealed partial class ChartLayout
{
    private void Bars(Rails r, ChartGroup group, List<Row> rows, bool flat, List<Action> labels)
    {
        var slots = r.Slots!;
        var count = group.Stacking == Stacking.None ? Math.Max(1, rows.Count) : 1;
        var overlap = group.Overlap / 100;
        var gap = group.Gap / 100;
        // The widths of the bars and of the room between the categories fill the place exactly.
        var wide = 1 / (count - ((count - 1) * overlap) + gap);
        var length = flat ? _plot.W : _plot.H;
        var way = slots.Reversed ? -1 : 1;
        // Of bars thinner than a point only those are drawn that stick out from behind the ones already there.
        var crowded = slots.Count > length * 2 ? new Dictionary<(int, int), (double Low, double High)>() : null;
        foreach (var row in rows)
        {
            var start = ((gap / 2) + (group.Stacking == Stacking.None ? row.Order * (1 - overlap) : 0)) * wide;
            // The end of the bar before, from where a waterfall goes on.
            (double Along, double Value)? joint = null;
            for (var i = 0; i < row.To.Length; i++)
            {
                if (row.To[i] is not { } to || r.At(row, i) is not { } middle || r.Value.LogBase is not null && to <= 0)
                {
                    continue;
                }
                var from = row.From[i] ?? r.Scale.Base;
                double u0 = r.Scale.At(from), u1 = r.Scale.At(to);
                if (u0 < 0 && u1 < 0 || u0 > 1 && u1 > 1)
                {
                    continue;
                }
                (u0, u1) = (Math.Clamp(u0, 0, 1), Math.Clamp(u1, 0, 1));
                var t = middle + (way * (start - 0.5) * slots.Slot);
                if (group.IsJoined)
                {
                    if (joint is { } j)
                    {
                        _shapes.Add(new LineShape(ShapeRole.Axis, [Place(j.Along, j.Value, flat), Place(t, j.Value, flat)]) { Width = Units(0.75) });
                    }
                    joint = (t + (way * wide * slots.Slot), u1);
                }
                if (crowded is not null)
                {
                    var key = (row.Number, (int)(t * length));
                    var (low, high) = (Math.Min(u0, u1), Math.Max(u0, u1));
                    if (crowded.TryGetValue(key, out var was) && was.Low <= low && was.High >= high)
                    {
                        continue;
                    }
                    crowded[key] = was == default ? (low, high) : (Math.Min(low, was.Low), Math.Max(high, was.High));
                }
                var box = Frame.Between(Place(t, u0, flat), Place(t + (way * wide * slots.Slot), u1, flat));
                // Even the smallest value leaves a trace, and so does a bar among thousands.
                if (to != from)
                {
                    box = flat ? box with { H = Math.Max(box.H, _zoom), Y = u1 >= u0 ? box.Bottom - Math.Max(box.H, _zoom) : box.Y, W = Math.Max(box.W, 0.7) } : box with { W = Math.Max(box.W, _zoom), X = u1 >= u0 ? box.X : box.Right - Math.Max(box.W, _zoom), H = Math.Max(box.H, 0.7) };
                }
                var look = Filled(row.Data, i);
                _shapes.Add(Painted(new BoxShape(ShapeRole.Mark, box), look) with { Apart = look.Line.Color.IsAuto && Math.Min(box.W, box.H) > 5 * _zoom });
                _hits.Add(new ChartHit(row.Number, i, flat ? new Spot(box.Center.X, u1 >= u0 ? box.Y : box.Bottom) : new Spot(u1 >= u0 ? box.Right : box.X, box.Center.Y)) { Box = box, Share = ShareOf(group, rows, row, i) });
                if (row.Data.Series.Labels is { } l && LabelText(row.Data, i, CategoryOf(row.Data, i), null) is { Length: > 0 } text)
                {
                    labels.Add(() => BarLabel(text, l, box, look.Fill, flat, u1 >= u0, group.Stacking != Stacking.None));
                }
            }
        }
    }

    /// <summary>Lines from the end of each bar to the end of the next one, where they stand on top of each other.</summary>
    private void Joints(Rails r, ChartGroup group, List<Row> rows)
    {
        if (group.Joins is not { Color.IsNone: false } line || group.Stacking == Stacking.None || r.Slots is not { } slots)
        {
            return;
        }
        var way = slots.Reversed ? -1 : 1;
        foreach (var row in rows)
        {
            var (_, wide) = PlaceIn(group, rows.Count, row.Order);
            for (var i = 0; i + 1 < row.To.Length; i++)
            {
                if (row.To[i] is { } a && row.To[i + 1] is { } b && r.At(row, i) is { } t && r.At(row, i + 1) is { } next)
                {
                    _shapes.Add(new LineShape(ShapeRole.Mark, [Place(t + (way * wide * slots.Slot / 2), r.Scale.At(a), r.Flat), Place(next - (way * wide * slots.Slot / 2), r.Scale.At(b), r.Flat)]) { Line = line.Color, Width = Units(Math.Max(1, line.Width ?? 1)), Dash = line.Dash, Clipped = true });
                }
            }
        }
    }

    private double? ShareOf(ChartGroup group, List<Row> rows, Row row, int i) => group.Stacking == Stacking.Full && WholeOf(group, rows.Select(r => r.Data), i) is > 0 and var whole ? (row.Data.Values[i] ?? 0) / whole : null;

    private readonly Dictionary<ChartGroup, double[]> _wholes = new(ReferenceEqualityComparer.Instance);

    /// <summary>What the values of all series of a group add up to in one place; added up once, for there may be hundreds of series.</summary>
    private double WholeOf(ChartGroup group, IEnumerable<SeriesData> series, int i)
    {
        if (!_wholes.TryGetValue(group, out var all))
        {
            List<SeriesData> list = [.. series];
            all = new double[list.Select(s => s.Values.Count).DefaultIfEmpty(0).Max()];
            foreach (var values in list.Select(s => s.Values))
            {
                for (var k = 0; k < values.Count; k++)
                {
                    all[k] += Math.Abs(values[k] ?? 0);
                }
            }
            _wholes[group] = all;
        }
        return i < all.Length ? all[i] : 0;
    }

    private void BarLabel(string text, ChartLabels labels, Frame bar, ChartColor fill, bool flat, bool up, bool stacked)
    {
        var gap = 2 * _zoom;
        Frame Outside(double w, double h) => flat ? new Frame(bar.Center.X - (w / 2), up ? bar.Y - h - gap : bar.Bottom + gap, w, h) : new Frame(up ? bar.Right + (2 * gap) : bar.X - w - (2 * gap), bar.Center.Y - (h / 2), w, h);
        var place = labels.Place ?? (stacked ? "ctr" : "outEnd");
        if (place != "outEnd")
        {
            Frame Inside(double w, double h)
            {
                // At which end of the bar: 0 is the foot, 1 the end.
                var t = place switch { "inBase" => 0.0, "inEnd" => 1.0, _ => 0.5 };
                t = up ? t : 1 - t;
                return flat ? new Frame(bar.Center.X - (w / 2), bar.Bottom - gap - h - (t * (bar.H - h - (2 * gap))), w, h) : new Frame(bar.X + (2 * gap) + (t * (bar.W - w - (4 * gap))), bar.Center.Y - (h / 2), w, h);
            }
            if (TryLabel(text, labels, Inside, fill, f => bar.Grown(1).Contains(f.X, f.Y) && bar.Grown(1).Contains(f.Right, f.Bottom)) || stacked)
            {
                return;
            }
        }
        // A label larger than its bar stands beside it, where it can be read.
        TryLabel(text, labels, Outside, ChartColor.None);
    }

    // ---- Bubbles ----

    /// <summary>The largest bubble is a quarter as wide as the shorter side of the plot, as in Excel; the others by their surface.</summary>
    private List<(Row Row, int Point, double X, double Y, double Radius)> BubblesOf(Rails r, Frame plot)
    {
        var all = new List<(Row Row, int Point, double X, double Y, double Radius)>();
        double SizeOf(Row row, int i) => row.Data.Sizes.Count == 0 ? 1 : i < row.Data.Sizes.Count ? row.Data.Sizes[i] ?? 0 : 0;
        // Those of all axes together: the same size means the same number.
        var largest = _data.Series.Where(s => s.Group.Kind == ChartKind.Bubble).Select(s => s.Sizes.Count == 0 ? 1 : s.Sizes.Max(v => Math.Abs(v ?? 0))).DefaultIfEmpty(0).Max();
        if (!(largest > 0))
        {
            return all;
        }
        foreach (var (group, rows) in r.Groups.Where(g => g.Group.Kind == ChartKind.Bubble))
        {
            var full = Math.Min(plot.W, plot.H) / 8 * group.BubbleScale / 100;
            foreach (var row in rows)
            {
                for (var i = 0; i < row.To.Length && i < row.Data.X.Count; i++)
                {
                    if (row.To[i] is { } y && row.Data.X[i] is { } x && SizeOf(row, i) is var size && (size > 0 || size < 0 && group.ShowsNegative))
                    {
                        var part = Math.Abs(size) / largest;
                        all.Add((row, i, x, y, Math.Max(1.5 * _zoom, full * (group.SizeIsWidth ? part : Math.Sqrt(part)))));
                    }
                }
            }
        }
        return all;
    }

    private void Bubbles(Rails r, ChartGroup group, List<Row> rows, List<Action> labels)
    {
        // The small ones over the large ones, so that none is hidden by another.
        foreach (var (row, i, x, y, radius) in BubblesOf(r, _plot).Where(b => rows.Contains(b.Row)).OrderByDescending(b => b.Radius))
        {
            if (r.Across is not { } along || along.LogBase is not null && x <= 0 || r.Value.LogBase is not null && y <= 0)
            {
                continue;
            }
            var at = Place(along.At(x), r.Scale.At(y), true);
            if (!_plot.Grown(radius).Contains(at.X, at.Y))
            {
                continue;
            }
            var s = row.Data;
            var look = Filled(s, i);
            var bubble = Painted(new PointShape(at, MarkShape.Circle, 2 * radius), look);
            // Below zero it is empty inside.
            var isNegative = i < s.Sizes.Count && s.Sizes[i] < 0;
            _shapes.Add(isNegative ? bubble with { Fill = ChartColor.None, Line = look.Line.Color.IsAuto ? look.Fill with { Alpha = 1 } : look.Line.Color, Width = Units(1.5), Apart = false } : bubble with { Apart = look.Line.Color.IsAuto && radius > 3 * _zoom });
            _hits.Add(new ChartHit(row.Number, i, at) { Radius = radius });
            if (s.Series.Labels is { } l && LabelText(s, i, PointName(s, i), null) is { Length: > 0 } text)
            {
                var far = radius + (2 * _zoom);
                labels.Add(() =>
                {
                    Frame Beside(string? place, double w, double h) => place switch
                    {
                        "l" => new Frame(at.X - far - w, at.Y - (h / 2), w, h), "t" => new Frame(at.X - (w / 2), at.Y - far - h, w, h), "b" => new Frame(at.X - (w / 2), at.Y + far, w, h), "ctr" => new Frame(at.X - (w / 2), at.Y - (h / 2), w, h), _ => new Frame(at.X + far, at.Y - (h / 2), w, h),
                    };
                    var inside = l.Place == "ctr" && !isNegative;
                    if (!TryLabel(text, l, (w, h) => Beside(l.Place, w, h), inside ? look.Fill : ChartColor.None, inside ? f => f.W <= 1.7 * radius && f.H <= 1.4 * radius : null) && inside)
                    {
                        TryLabel(text, l, (w, h) => Beside("r", w, h), ChartColor.None);
                    }
                });
            }
        }
    }

    // ---- Trend lines ----

    private double TrendWidth(ChartTrend t) => Units(Math.Max(1, t.Line.Width ?? 1.5));

    private void Trends(Rails r, bool flat, List<Action> labels)
    {
        foreach (var fit in r.Rows.SelectMany(row => row.Fits))
        {
            List<Spot> way = [.. fit.Curve().Where(p => r.Value.LogBase is null || p.Y > 0).Where(p => r.Across?.LogBase is null || p.X > 0).Select(p => Place(r.AtTrend(p.X), r.Scale.At(p.Y), flat))];
            if (way.Count > 1 && !fit.Trend.Line.Color.IsNone)
            {
                _shapes.Add(new LineShape(ShapeRole.Mark, Thinned(way)) { Line = fit.Trend.Line.Color, Width = TrendWidth(fit.Trend), Dash = fit.Trend.Line.Dash, Clipped = true });
            }
            if (fit.Words(_data.Culture, fit.Trend.Format is { } own ? v => _data.Text(v, own) : null) is { Length: > 0 } text && way.Exists(p => _plot.Contains(p.X, p.Y)))
            {
                var end = way.FindLast(p => _plot.Contains(p.X, p.Y));
                var font = new ChartLabels(true, false, false, false, null, null, null, fit.Trend.Font, new HashSet<int>());
                var gap = 4 * _zoom;
                labels.Add(() =>
                {
                    // Over the end of the line, or under it, or anywhere at the edge where nothing else is written.
                    foreach (var y in (Func<double, double>[])[h => end.Y - h - gap, h => end.Y + gap, _ => _plot.Y + gap, h => _plot.Bottom - h - gap])
                    {
                        if (TryLabel(text, font, (w, h) => new Frame(Math.Clamp(end.X - w, _plot.X + gap, Math.Max(_plot.X + gap, _plot.Right - w - gap)), y(h), w, h), ChartColor.None))
                        {
                            return;
                        }
                    }
                });
            }
        }
    }

    // ---- Lines, areas, points ----

    private void Curves(Rails r, ChartGroup group, List<Row> rows, List<Action> labels)
    {
        foreach (var row in rows)
        {
            var s = row.Data;
            var isArea = group.Kind == ChartKind.Area;
            IEnumerable<int> order = Enumerable.Range(0, row.To.Length);
            if (r.Slots is { IsDates: true, Places: { } places } && group.Kind != ChartKind.Scatter)
            {
                // Dates are joined in their own order, not in that of the cells.
                order = order.Where(i => i < places.Count).OrderBy(i => places[i]);
            }
            var parts = new List<List<(Spot To, Spot From, int Point)>> { new() };
            foreach (var i in order)
            {
                if (row.To[i] is not { } to || r.Value.LogBase is not null && to <= 0 || r.At(row, i) is not { } t)
                {
                    if (_chart.Missing != Missing.Span && !s.Passed.Contains(i) && parts[^1].Count > 0)
                    {
                        parts.Add([]);
                    }
                    continue;
                }
                parts[^1].Add((Place(t, r.Scale.At(to), r.Flat), Place(t, r.Scale.At(row.From[i] ?? r.Scale.Base), r.Flat), i));
            }
            var total = parts.Sum(p => p.Count);
            var line = s.Series.Look.Line;
            var hasLine = !isArea && group.HasLines && !line.Color.IsNone;
            // Marks that would run into each other hide the line instead of showing its points.
            var crowded = hasLine && total > _plot.W / (4 * _zoom);
            foreach (var part in parts.Where(p => p.Count > 0))
            {
                List<Spot> top = [.. part.Select(p => p.To)];
                if (isArea)
                {
                    if (part.Count == 1)
                    {
                        // A single value has no width; a thin bar shows it.
                        _shapes.Add(new LineShape(ShapeRole.Mark, [part[0].From, part[0].To]) { Line = Filled(s, -1).Fill, Width = Units(3), Clipped = true });
                    }
                    else
                    {
                        _shapes.Add(Painted(new AreaShape(ShapeRole.Mark, [.. Thinned(top), .. Enumerable.Reverse(Thinned([.. part.Select(p => p.From)]))]), Filled(s, -1)) with { Apart = false });
                    }
                }
                else if (hasLine && part.Count > 1)
                {
                    _shapes.Add(new LineShape(ShapeRole.Mark, s.Series.Smooth && part.Count <= 1000 ? Curved(top) : Thinned(top)) { Line = LineColor(s), Width = LineWidth(s), Dash = line.Dash, Clipped = true });
                }
                foreach (var (at, _, i) in part)
                {
                    if (!_plot.Grown(1).Contains(at.X, at.Y))
                    {
                        continue;
                    }
                    var mark = isArea || crowded ? null : MarkOf(s, i, at);
                    if (mark is null && hasLine && part.Count == 1)
                    {
                        // Alone it has no line to either side; it would not be seen at all.
                        mark = new PointShape(at, MarkShape.Circle, LineWidth(s) * 1.8) { Fill = LineColor(s) };
                    }
                    if (mark is not null)
                    {
                        _shapes.Add(mark with { Apart = mark.Line.IsNone });
                    }
                    _hits.Add(new ChartHit(row.Number, i, at) { Share = ShareOf(group, rows, row, i) });
                    if (s.Series.Labels is { } l && !crowded && LabelText(s, i, PointName(s, i), null) is { Length: > 0 } text)
                    {
                        var far = ((mark?.Size ?? LineWidth(s)) / 2) + (2 * _zoom);
                        labels.Add(() => TryLabel(text, l, (w, h) => (l.Place ?? (isArea ? "t" : "r")) switch
                        {
                            "l" => new Frame(at.X - far - w, at.Y - (h / 2), w, h),
                            "t" => new Frame(at.X - (w / 2), at.Y - far - h, w, h),
                            "b" => new Frame(at.X - (w / 2), at.Y + far, w, h),
                            "ctr" => new Frame(at.X - (w / 2), at.Y - (h / 2), w, h),
                            _ => new Frame(at.X + far, at.Y - (h / 2), w, h),
                        }, ChartColor.None));
                    }
                }
            }
        }
    }

    /// <summary>Of thousands of points only those that make a difference in the picture: the ends of every column of dots.</summary>
    private List<Spot> Thinned(List<Spot> points)
    {
        if (points.Count < _plot.W * 4)
        {
            return points;
        }
        var result = new List<Spot>();
        for (var i = 0; i < points.Count;)
        {
            var first = i;
            var (low, high) = (i, i);
            while (i < points.Count && Math.Floor(points[i].X) == Math.Floor(points[first].X))
            {
                low = points[i].Y < points[low].Y ? i : low;
                high = points[i].Y > points[high].Y ? i : high;
                i++;
            }
            foreach (var k in new SortedSet<int> { first, low, high, i - 1 })
            {
                result.Add(points[k]);
            }
        }
        return result;
    }

    /// <summary>A smooth curve through all points (Catmull–Rom), as a row of short lines.</summary>
    private static List<Spot> Curved(List<Spot> p)
    {
        const int Pieces = 12;
        if (p.Count < 3)
        {
            return p;
        }
        var result = new List<Spot> { p[0] };
        for (var i = 0; i < p.Count - 1; i++)
        {
            Spot a = p[Math.Max(0, i - 1)], b = p[i], c = p[i + 1], d = p[Math.Min(p.Count - 1, i + 2)];
            for (var k = 1; k <= Pieces; k++)
            {
                var t = k / (double)Pieces;
                double Mix(double w, double x, double y, double z) => 0.5 * ((2 * x) + ((y - w) * t) + (((2 * w) - (5 * x) + (4 * y) - z) * t * t) + (((3 * x) - w - (3 * y) + z) * t * t * t));
                result.Add(new Spot(Mix(a.X, b.X, c.X, d.X), Mix(a.Y, b.Y, c.Y, d.Y)));
            }
        }
        return result;
    }

    // ---- Round charts ----

    private void Round(Frame room)
    {
        var group = _chart.Groups[0];
        // A pie shows its first series only; a ring has one inside the other.
        List<(SeriesData Data, int Number)> series = [.. _data.Series.Select((s, i) => (s, i)).Take(group.Kind == ChartKind.Pie ? 1 : 50)];
        _plot = room;
        if (series.Count == 0)
        {
            return;
        }
        var center = room.Center;
        var radius = Math.Min(room.W, room.H) / 2;
        // Labels outside need their room.
        var widest = (W: 0.0, H: 0.0);
        List<(SeriesData Data, double Whole, int Number)> rings = [.. series.Select(s => (s.Data, s.Data.Values.Sum(v => Math.Abs(v ?? 0)), s.Number))];
        foreach (var (s, sum, _) in rings.Where(r => r.Whole > 0))
        {
            if (s.Series.Labels is { } l && (group.Kind == ChartKind.Ring || l.Place is null or "bestFit" or "outEnd"))
            {
                var (look, _) = Font(l.Font);
                foreach (var line in Enumerable.Range(0, Math.Min(s.Values.Count, 200)).SelectMany(i => LabelText(s, i, CategoryOf(s, i), Math.Abs(s.Values[i] ?? 0) / sum).Split('\n')))
                {
                    var (w, h) = _measure(line, look);
                    widest = (Math.Max(widest.W, w), Math.Max(widest.H, h));
                }
            }
        }
        if (group.Kind == ChartKind.Pie && widest.W > 0)
        {
            radius = Math.Max(radius * 0.55, Math.Min((room.W / 2) - widest.W - (6 * _zoom), (room.H / 2) - widest.H - (6 * _zoom)));
            radius = Math.Min(radius, Math.Min(room.W, room.H) / 2);
        }
        var pulled = rings.Max(r => Math.Max(r.Data.Series.Explosion, r.Data.Series.Points.Values.Select(p => p.Explosion ?? 0).DefaultIfEmpty(0).Max()));
        var pull = Math.Clamp(pulled, 0, 400) / 100;
        radius /= 1 + pull;
        _plot = new Frame(center.X - radius, center.Y - radius, 2 * radius, 2 * radius) is var circle && circle.W >= Math.Min(room.W, room.H) * 0.5 ? room : circle;
        // The hole gets smaller where the labels would not fit into the rings.
        var hole = group.Kind == ChartKind.Pie ? 0 : widest.W == 0 ? radius * group.Hole / 100 : Math.Min(radius * group.Hole / 100, Math.Max(radius * 0.15, radius - (rings.Count * (widest.W + (5 * _zoom)))));
        var thick = (radius - hole) / rings.Count;
        var labels = new List<Action>();
        for (var k = 0; k < rings.Count; k++)
        {
            var (s, whole, number) = rings[k];
            if (whole <= 0)
            {
                continue;
            }
            var angle = group.FirstAngle;
            for (var i = 0; i < s.Values.Count; i++)
            {
                var part = Math.Abs(s.Values[i] ?? 0) / whole;
                if (part <= 0)
                {
                    continue;
                }
                var sweep = part * 360;
                var away = (s.Series.Points.TryGetValue(i, out var p) ? p.Explosion : null) ?? s.Series.Explosion;
                var slice = new SliceShape(center, hole + ((k + 1) * thick), hole + (k * thick), angle, sweep);
                if (away > 0)
                {
                    slice = slice with { Center = slice.At(angle + (sweep / 2), Math.Min(away, 400) / 100 * radius) };
                }
                angle += sweep;
                var look = Filled(s, i);
                _shapes.Add(Painted(slice, look, clipped: false) with { Apart = look.Line.Color.IsAuto && part < 1 });
                _hits.Add(new ChartHit(number, i, slice.At(slice.From + (sweep / 2), (slice.Inner + slice.Outer) / 2)) { Slice = slice, Share = part });
                if (s.Series.Labels is { } l && LabelText(s, i, CategoryOf(s, i), part) is { Length: > 0 } text)
                {
                    labels.Add(() => SliceLabel(text, l, slice, look.Fill, group.Kind == ChartKind.Ring));
                }
            }
        }
        labels.ForEach(l => l());
    }

    private void SliceLabel(string text, ChartLabels labels, SliceShape slice, ChartColor fill, bool ring)
    {
        var middle = slice.From + (slice.Sweep / 2);
        if (ring || labels.Place != "outEnd")
        {
            // Inside when the whole text fits into the slice.
            foreach (var far in (ReadOnlySpan<double>)(ring ? [0.5] : labels.Place == "inEnd" ? [0.8, 0.7, 0.6] : [0.65, 0.75, 0.55]))
            {
                var at = slice.At(middle, slice.Inner + ((slice.Outer - slice.Inner) * far));
                if (TryLabel(text, labels, (w, h) => new Frame(at.X - (w / 2), at.Y - (h / 2), w, h), fill,
                    f => slice.Contains(f.X, f.Y) && slice.Contains(f.Right, f.Y) && slice.Contains(f.X, f.Bottom) && slice.Contains(f.Right, f.Bottom)))
                {
                    return;
                }
            }
            if (ring)
            {
                return;
            }
        }
        var edge = slice.At(middle, slice.Outer + (4 * _zoom));
        var (sin, cos) = Math.SinCos(middle * Math.PI / 180);
        TryLabel(text, labels, (w, h) => new Frame(edge.X - (w / 2) + (sin * w / 2), edge.Y - (h / 2) - (cos * h / 2), w, h), ChartColor.None);
    }

    // ---- What a mark means ----

    private string PointName(SeriesData s, int i) => s.Group.Kind is ChartKind.Scatter or ChartKind.Bubble ? i < s.X.Count && s.X[i] is { } x ? _data.Text(x, s.Categories.Values.Any(v => v.IsText) ? "General" : s.Categories.Format) : "" : CategoryOf(s, i, _chart.AxesOf(s.Group)?.Along);

    /// <summary>The names and the value belonging to a mark, as the cells show them.</summary>
    public static ChartWords Words(Chart chart, ChartData data, ChartHit hit)
    {
        var layout = new ChartLayout(chart, data, 1, 1, 1, (_, _) => (0, 0));
        var s = data.Series[hit.Series];
        return new ChartWords(s.Name, layout.PointName(s, hit.Point), layout.ValueText(s, hit.Point), hit.Share is { } p ? layout.PercentText(p) : "") { Size = s.Group.Kind == ChartKind.Bubble ? layout.SizeText(s, hit.Point) : "", Details = layout.DetailsOf(s, hit.Point) };
    }

    /// <summary>What there is to be told besides the value itself.</summary>
    private IReadOnlyList<ChartDetail> DetailsOf(SeriesData s, int point)
    {
        var details = new List<ChartDetail>();
        if (s.Group.Kind == ChartKind.Stock)
        {
            // All prices of a day belong together.
            details.AddRange(_data.Series.Where(x => x.Group == s.Group).Select(x => new ChartDetail("", x.Name, ValueText(x, point))).Where(d => d.Value.Length > 0));
        }
        else if (point < s.Boxes.Count && s.Boxes[point] is { } b)
        {
            string N(double v) => _data.SpreadText(s, v);
            details.AddRange([new("Count", "", b.Count.ToString(_data.Culture)), new("Middle", "", N(b.Middle)), new("Quarters", "", $"{N(b.First)} – {N(b.Third)}"), new("Ends", "", $"{N(b.Low)} – {N(b.High)}"), new("Mean", "", N(b.Mean))]);
            if (b.Far.Count > 0)
            {
                details.Add(new("Far", "", string.Join("; ", b.Far.Take(8).Select(N)) + (b.Far.Count > 8 ? "; …" : "")));
            }
        }
        foreach (var e in s.Errors)
        {
            var values = e.Errors.Across ? s.X : s.Values;
            if (point < values.Count && values[point] is { } v && e.At(point) is var (down, up))
            {
                var like = e.Errors.Across && s.Categories.Count > 0 ? s.Categories.Format : e.Errors.Across ? "General" : s.Items.Format;
                details.Add(new(e.Errors.Across ? "ErrorAcross" : "Error", "", $"{_data.SpreadText(like, v - down)} – {_data.SpreadText(like, v + up)}"));
            }
        }
        if (details.Count == 0)
        {
            return [];
        }
        return details;
    }
}

/// <param name="Series">The name of the series.</param>
/// <param name="Category">The name of the category, or the x value.</param>
/// <param name="Value">The value.</param>
/// <param name="Percent">Its share where the whole matters; otherwise empty.</param>
public sealed record ChartWords(string Series, string Category, string Value, string Percent)
{
    /// <summary>The size of a bubble; otherwise empty.</summary>
    public string Size { get; init; } = "";

    /// <summary>What else there is to be told: the quarters of a box, the prices of a day, how far a value may be off.</summary>
    public IReadOnlyList<ChartDetail> Details { get; init; } = [];
}

/// <summary>Something more about a value.</summary>
/// <param name="Key">What it is, as the texts know it; empty when it has a name of its own.</param>
/// <param name="Name">The name of its own.</param>
/// <param name="Value">The number, or from where to where.</param>
public sealed record ChartDetail(string Key, string Name, string Value);
