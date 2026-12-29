// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Charts;

/// <summary>Boxes, prices of a stock, error bars, and the lines and bars between several series.</summary>
public sealed partial class ChartLayout
{
    /// <summary>Where a bar of a group begins in its place and how wide it is; both are parts of the place.</summary>
    private static (double Start, double Wide) PlaceIn(ChartGroup group, int count, int order)
    {
        double overlap = group.Overlap / 100, gap = group.Gap / 100;
        var bars = group.Stacking == Stacking.None ? Math.Max(1, count) : 1;
        var wide = 1 / (bars - ((bars - 1) * overlap) + gap);
        return (((gap / 2) + (group.Stacking == Stacking.None ? order * (1 - overlap) : 0)) * wide, wide);
    }

    /// <summary>The middle of a mark along the axis: a bar among several stands beside the middle of its place.</summary>
    private static double? MiddleOf(Rails r, ChartGroup group, List<Row> rows, Row row, int i)
    {
        if (r.At(row, i) is not { } t || group.Kind is not (ChartKind.Column or ChartKind.Bar) || r.Slots is not { } slots)
        {
            return r.At(row, i);
        }
        var (start, wide) = PlaceIn(group, rows.Count, row.Order);
        return t + ((slots.Reversed ? -1 : 1) * (start + (wide / 2) - 0.5) * slots.Slot);
    }

    /// <summary>A line that is seen on any mark: one in the colour of the ground is under it.</summary>
    private void Clear(IReadOnlyList<Spot> points, ChartLine line, double least)
    {
        var width = Units(Math.Max(least, line.Width ?? least));
        _shapes.Add(new LineShape(ShapeRole.Ground, points) { Width = width + Units(1.5), Clipped = true });
        _shapes.Add(new LineShape(ShapeRole.Mark, points) { Line = line.Color, Width = width, Dash = line.Dash, Clipped = true });
    }

    // ---- Error bars ----

    /// <param name="r">The axes.</param>
    /// <param name="lines">Those of lines and points, which lie over them; otherwise those of all other marks, which would hide them.</param>
    private void Errors(Rails r, bool lines)
    {
        foreach (var (group, rows) in r.Groups.Where(g => g.Group.Kind is ChartKind.Line or ChartKind.Scatter == lines))
        {
            foreach (var row in rows)
            {
                foreach (var (bars, ends) in row.Errors)
                {
                    if (bars.Errors.Line.Color.IsNone)
                    {
                        continue;
                    }
                    var crowded = ends.Count * 5 * _zoom > (r.Flat ? _plot.W : _plot.H);
                    // Of thousands of them only those are drawn that reach further than the ones already there.
                    var drawn = ends.Count > 2 * (r.Flat ? _plot.W : _plot.H) && !bars.Errors.Across ? new Dictionary<int, (double Low, double High)>() : null;
                    for (var i = 0; i < ends.Count; i++)
                    {
                        if (ends[i] is not var (from, to) || i >= row.To.Length || row.To[i] is not { } value)
                        {
                            continue;
                        }
                        double On(ValueScale scale, double v) => Math.Clamp(scale.LogBase is not null && v <= 0 ? scale.At(scale.Min) : scale.At(v), -0.02, 1.02);
                        var across = bars.Errors.Across;
                        if (across && r.Across is null && r.Slots is null || !across && MiddleOf(r, group, rows, row, i) is null)
                        {
                            continue;
                        }
                        Spot At(double end) => across ? Place(r.Across is { } x ? On(x, end) : Math.Clamp(r.AtNumber(end), -0.02, 1.02), On(r.Scale, value), r.Flat) : Place(MiddleOf(r, group, rows, row, i) ?? 0, On(r.Scale, end), r.Flat);
                        Spot a = At(from), b = At(to);
                        if (across ? On(r.Scale, value) is < 0 or > 1 : MiddleOf(r, group, rows, row, i) is not (>= 0 and <= 1))
                        {
                            continue;
                        }
                        if (drawn is not null)
                        {
                            var place = (int)(r.Flat ? a.X : a.Y);
                            var (low, high) = (Math.Min(from, to), Math.Max(from, to));
                            if (drawn.TryGetValue(place, out var was) && was.Low <= low && was.High >= high)
                            {
                                continue;
                            }
                            drawn[place] = was == default ? (low, high) : (Math.Min(low, was.Low), Math.Max(high, was.High));
                        }
                        var upright = Math.Abs(a.X - b.X) < 0.001;
                        var cap = Units(3.5);
                        Clear([a, b], bars.Errors.Line, 1.25);
                        if (bars.Errors.IsOpen || crowded)
                        {
                            continue;
                        }
                        foreach (var (end, there) in ((Spot, bool)[])[(a, bars.Caps[i].From), (b, bars.Caps[i].To)])
                        {
                            if (there)
                            {
                                Clear(upright ? [new(end.X - cap, end.Y), new(end.X + cap, end.Y)] : [new(end.X, end.Y - cap), new(end.X, end.Y + cap)], bars.Errors.Line, 1.25);
                            }
                        }
                    }
                }
            }
        }
    }

    // ---- Between the series of a line or stock chart ----

    /// <summary>Lines from the highest to the lowest value, lines down to the axis, and bars from the first to the last series.</summary>
    private void Between(Rails r, ChartGroup group, List<Row> rows)
    {
        if (rows.Count == 0 || group is { HighLow: null, UpDown: null, Drops: null })
        {
            return;
        }
        var count = rows.Max(x => x.To.Length);
        var least = group.Kind == ChartKind.Stock ? 1.5 : 1;
        double U(double v) => Math.Clamp(r.Scale.At(v), 0, 1);
        void Upright(ChartLine line, double t, double from, double to)
        {
            if (!line.Color.IsNone && from != to)
            {
                _shapes.Add(new LineShape(ShapeRole.Mark, [Place(t, U(from), r.Flat), Place(t, U(to), r.Flat)]) { Line = line.Color, Width = Units(Math.Max(least, line.Width ?? least)), Dash = line.Dash, Clipped = true });
            }
        }
        void Draw(double t, double low, double high, double? first, double? last)
        {
            if (group.Drops is { } drops)
            {
                Upright(drops, t, high, r.Scale.Base);
            }
            if (group.HighLow is { } line)
            {
                Upright(line, t, low, high);
            }
            if (group.UpDown is { } bars && rows.Count > 1 && first is { } begin && last is { } end)
            {
                var wide = (r.Slots?.Slot ?? 1.0 / Math.Max(1, count)) / (1 + (bars.Gap / 100));
                var box = Frame.Between(Place(t - (wide / 2), U(begin), r.Flat), Place(t + (wide / 2), U(end), r.Flat));
                if (begin == end)
                {
                    // It ended where it had begun.
                    _shapes.Add(new LineShape(ShapeRole.Mark, [new(box.X, box.Y), new(box.Right, box.Bottom)]) { Width = Units(2), Clipped = true });
                    return;
                }
                var look = LookOf(bars, end >= begin);
                _shapes.Add(new BoxShape(ShapeRole.Mark, box) { Fill = look.Fill, Line = look.Line.Color, Width = Units(Math.Max(1, look.Line.Width ?? 1)), Dash = look.Line.Dash, Clipped = true });
            }
        }
        // Days that would stand on the same point of the picture are drawn as one: from the first to the last price of them, from the lowest to the highest.
        var length = r.Flat ? _plot.W : _plot.H;
        var crowd = count > length * 2 ? new SortedDictionary<int, (double At, double Low, double High, double? First, double? Last)>() : null;
        for (var i = 0; i < count; i++)
        {
            if (r.At(rows[0], i) is not { } t || t is < -0.0001 or > 1.0001)
            {
                continue;
            }
            List<double> values = [.. rows.Select(x => i < x.To.Length ? x.To[i] : null).OfType<double>().Where(v => r.Value.LogBase is null || v > 0)];
            if (values.Count == 0)
            {
                continue;
            }
            double? first = i < rows[0].To.Length ? rows[0].To[i] : null, last = i < rows[^1].To.Length ? rows[^1].To[i] : null;
            if (crowd is null)
            {
                Draw(t, values.Min(), values.Max(), first, last);
                continue;
            }
            var place = (int)(t * length);
            crowd[place] = crowd.TryGetValue(place, out var was) ? (was.At, Math.Min(was.Low, values.Min()), Math.Max(was.High, values.Max()), was.First ?? first, last ?? was.Last) : (t, values.Min(), values.Max(), first, last);
        }
        foreach (var (at, low, high, first, last) in crowd?.Values.AsEnumerable() ?? [])
        {
            Draw(at, low, high, first, last);
        }
    }

    /// <summary>White where it went up, dark where it went down, unless the file has colours for them: that can be seen without any colour.</summary>
    internal static ChartLook LookOf(ChartUpDown bars, bool up)
    {
        var own = up ? bars.Up : bars.Down;
        return own with { Fill = own.Fill.Or(up ? Rgb.White : new Rgb(0x404040)) };
    }

    // ---- Prices ----

    private void Prices(Rails r, ChartGroup group, List<Row> rows, List<Action> labels)
    {
        if (rows.Count == 0)
        {
            return;
        }
        Between(r, group, rows);
        var known = _hits.Count;
        Curves(r, group, [.. rows.Where(x => !x.Data.Series.Look.Line.Color.IsNone)], labels);
        _hits.RemoveRange(known, _hits.Count - known);
        var count = rows.Max(x => x.To.Length);
        var slot = (r.Slots?.Slot ?? 1.0 / Math.Max(1, count)) * (r.Flat ? _plot.W : _plot.H);
        for (var i = 0; i < count; i++)
        {
            List<double> values = [.. rows.Select(x => i < x.To.Length ? x.To[i] : null).OfType<double>().Where(v => r.Value.LogBase is null || v > 0)];
            if (values.Count == 0 || r.At(rows[0], i) is not { } t || t is < -0.0001 or > 1.0001)
            {
                continue;
            }
            Spot At(double v) => Place(t, Math.Clamp(r.Scale.At(v), 0, 1), r.Flat);
            var reach = Math.Clamp(slot * 0.32, 2 * _zoom, 9 * _zoom);
            foreach (var row in rows)
            {
                var own = row.Data.Series;
                // The usual one has a mark for the last price only: a short line to its right.
                if (i >= row.To.Length || row.To[i] is not { } v || !own.Look.Line.Color.IsNone || own.Mark is null or { Shape: MarkShape.None } || r.Value.LogBase is not null && v <= 0)
                {
                    continue;
                }
                var at = At(v);
                if (own.Mark.Shape is MarkShape.Dot or MarkShape.Dash or MarkShape.Auto)
                {
                    _shapes.Add(new LineShape(ShapeRole.Mark, r.Flat ? [at, new(at.X + reach, at.Y)] : [at, new(at.X, at.Y - reach)]) { Line = own.Mark.Look.Line.Color.Or(own.Mark.Look.Fill), Width = Units(2), Clipped = true });
                }
                else if (MarkOf(row.Data, i, at) is { } mark)
                {
                    _shapes.Add(mark with { Clipped = true });
                }
            }
            Spot top = At(values.Max()), bottom = At(values.Min());
            var half = Math.Max(4 * _zoom, slot / (group.UpDown is { } bars ? 2 * (1 + (bars.Gap / 100)) : 4));
            var box = Frame.Between(r.Flat ? new(top.X - half, top.Y) : new(top.X, top.Y - half), r.Flat ? new(bottom.X + half, bottom.Y) : new(bottom.X, bottom.Y + half));
            _hits.Add(new ChartHit(rows[^1].Number, i, top) { Box = box });
        }
    }

    // ---- Boxes ----

    private void Boxes(Rails r, ChartGroup group, List<Row> rows, List<Action> labels)
    {
        var slots = r.Slots!;
        // Without names every series has a place of its own.
        var alone = rows.Count > 1 && rows.TrueForAll(x => x.Data.Categories.Count == 0);
        var count = alone ? 1 : rows.Count;
        var gap = group.Gap / 100;
        var share = 1 / (count + gap);
        var wide = share * (count == 1 ? 1 : 0.9);
        var way = slots.Reversed ? -1 : 1;
        foreach (var row in rows)
        {
            var s = row.Data;
            var show = s.Series.Box;
            var look = Filled(s, -1);
            var edge = look.Line.Color.IsAuto ? Darker(look.Fill) : look.Line.Color;
            var width = Units(Math.Max(1.5, look.Line.Width ?? 1.5));
            var means = new List<Spot>();
            var start = ((gap / 2) + (alone ? 0 : row.Order) + 0.5) * share;
            // Of thousands of boxes on the same point only a line can be seen, from the lowest to the highest value of all of them.
            var crowd = s.Boxes.Count > _plot.W * 2 ? new SortedDictionary<int, (double At, double Low, double High)>() : null;
            for (var i = 0; i < s.Boxes.Count; i++)
            {
                var place = alone ? row.Order : i;
                if (s.Boxes[i] is not { } b || place >= slots.Count)
                {
                    continue;
                }
                var t = slots.At(place) + (way * (start - 0.5) * slots.Slot);
                var half = wide * slots.Slot / 2;
                double U(double v) => Math.Clamp(r.Scale.At(v), 0, 1);
                Spot At(double v, double aside = 0) => Place(t + (aside * half), U(v), true);
                if (crowd is not null)
                {
                    var (least, most) = show.Outliers ? (b.Least, b.Most) : (b.Low, b.High);
                    crowd[(int)(t * _plot.W)] = crowd.TryGetValue((int)(t * _plot.W), out var was) ? (was.At, Math.Min(was.Low, least), Math.Max(was.High, most)) : (t, least, most);
                    _hits.Add(new ChartHit(row.Number, i, At(b.High)) { Box = Frame.Between(At(least), At(most)).Grown(3) });
                    continue;
                }
                void Line(Spot from, Spot to, double by = 1) => _shapes.Add(new LineShape(ShapeRole.Mark, [from, to]) { Line = edge, Width = width * by, Clipped = true });
                Line(At(b.Third), At(b.High));
                Line(At(b.First), At(b.Low));
                Line(At(b.High, -0.45), At(b.High, 0.45));
                Line(At(b.Low, -0.45), At(b.Low, 0.45));
                var box = Frame.Between(At(b.Third, -1), At(b.First, 1));
                _shapes.Add(new BoxShape(ShapeRole.Mark, box) { Fill = look.Fill, Line = edge, Width = width, Clipped = true });
                _shapes.Add(new LineShape(ShapeRole.Mark, [At(b.Middle, -1), At(b.Middle, 1)]) { Line = edge, Width = width * 1.6, Clipped = true, Over = box.H > width * 3 ? look.Fill : ChartColor.None });
                void Dots(IReadOnlyList<double> values, double size)
                {
                    var last = double.NaN;
                    foreach (var v in values)
                    {
                        // Those on the same place are one.
                        if (r.Value.LogBase is not null && v <= 0 || Math.Abs(U(v) - last) * _plot.H < 0.5)
                        {
                            continue;
                        }
                        last = U(v);
                        _shapes.Add(new PointShape(At(v), MarkShape.Circle, Units(size)) { Fill = look.Fill, Line = edge, Width = Units(1), Clipped = true });
                    }
                }
                if (show.Inner)
                {
                    Dots(b.Near, 4);
                }
                if (show.Outliers)
                {
                    Dots(b.Far, 6);
                }
                var mean = At(b.Mean);
                means.Add(mean);
                if (show.Mean)
                {
                    _shapes.Add(new PointShape(mean, MarkShape.Cross, Units(7)) { Line = edge, Width = Units(1.75), Clipped = true, Over = b.Mean >= b.First && b.Mean <= b.Third && box.H > Units(8) ? look.Fill : ChartColor.None });
                }
                Spot high = At(show.Outliers ? b.Most : b.High, 1), low = At(show.Outliers ? b.Least : b.Low, -1);
                _hits.Add(new ChartHit(row.Number, i, At(b.High)) { Box = Frame.Between(high, low) is { H: < 6 } flat ? flat.Grown(3) : Frame.Between(high, low) });
                if (s.Series.Labels is { } l && !l.Gone.Contains(i))
                {
                    foreach (var v in (double[])[b.Middle, b.Third, b.First, b.High, b.Low])
                    {
                        var (at, text) = (At(v, 1), l.Format is { } own ? _data.Text(v, own) : _data.SpreadText(s, v));
                        labels.Add(() => TryLabel(text, l, (w, h) => new Frame(at.X + (3 * _zoom), at.Y - (h / 2), w, h), ChartColor.None));
                    }
                }
            }
            foreach (var (at, low, high) in crowd?.Values.AsEnumerable() ?? [])
            {
                _shapes.Add(new LineShape(ShapeRole.Mark, [Place(at, r.Scale.At(low), true), Place(at, r.Scale.At(high), true)]) { Line = edge, Width = width, Clipped = true });
            }
            if (show.MeanLine && means.Count > 1)
            {
                Clear(means, new ChartLine(edge, 1.5), 1.5);
            }
        }
    }

    private static ChartColor Darker(ChartColor c) => c.Value is { } v ? new ChartColor(Hsl.Of(v).Light(0.6, 0).ToRgb(), 1) : c;
}
