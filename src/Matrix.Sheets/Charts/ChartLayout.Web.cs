// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Charts;

/// <summary>Radar charts: the names stand around, each with an axis of its own from the middle outwards.</summary>
public sealed partial class ChartLayout
{
    private void Web(Frame room)
    {
        _plot = room;
        var group = _chart.Groups[0];
        var (along, value) = _chart.AxesOf(group)!.Value;
        List<(SeriesData Data, int Number)> series = [.. _data.Series.Select((s, i) => (s, i))];
        var count = Math.Min(series.Select(s => s.Data.Values.Count).DefaultIfEmpty(0).Max(), 360);
        if (count == 0)
        {
            return;
        }
        double? ValueAt(SeriesData s, int i) => i < s.Values.Count ? s.Values[i] ?? (_chart.Missing == Missing.Zero && !(i < s.Items.Count && s.Items.Values[i].IsError) ? 0 : null) : null;
        List<double> all = [.. series.SelectMany(s => Enumerable.Range(0, count).Select(i => ValueAt(s.Data, i))).OfType<double>().Where(v => value.LogBase is null || v > 0)];

        // The names around it: as many as there is room for, the longer ones in two lines.
        var (look, color) = Font(along.Font);
        var line = HeightOf(look);
        var gap = Gap;
        var most = room.W * 0.26;
        var isNamed = along is { IsHidden: false, Labels: not AxisLabels.None };
        var every = isNamed ? Math.Max(1, (int)Math.Ceiling(count * line * 1.2 / Math.Max(1, Math.PI * Math.Min(room.W, room.H) * 0.7))) : 1;
        List<(int Point, IReadOnlyList<string> Lines, double W, double H)> names = isNamed ? [.. Enumerable.Range(0, count).Where(i => i % every == 0).Select(i => (i, Wrap(CategoryOf(series[0].Data, i, along), look, most, 2))).Select(n => (n.i, (IReadOnlyList<string>)n.Item2, n.Item2.Max(l => WidthOf(l, look)), n.Item2.Count * line))] : [];
        static (double Sin, double Cos) Way(double turn) => Math.SinCos(turn * 2 * Math.PI);
        var (numbers, numbersColor) = Font(value.Font);
        var hasNumbers = value is { IsHidden: false, Labels: not AxisLabels.None };
        // Under the name at the top the last number of the axis needs its place.
        double Beyond(int i) => i == 0 && hasNumbers ? gap + (HeightOf(numbers) / 2) : gap;

        // The largest circle whose names all stay inside, up and down of its middle on their own.
        double radius = Math.Min(room.W, room.H) / 2, up = 0, down = 0;
        for (var pass = 0; pass < 3; pass++)
        {
            (up, down) = (0, 0);
            var wide = room.W / 2;
            foreach (var (i, _, w, h) in names)
            {
                var (sin, cos) = Way(i / (double)count);
                up = Math.Max(up, cos > 0 ? (cos * (radius + Beyond(i))) + (h * (1 + cos) / 2) - radius : 0);
                down = Math.Max(down, cos < 0 ? (-cos * (radius + gap)) + (h * (1 - cos) / 2) - radius : 0);
                if (Math.Abs(sin) > 0.01)
                {
                    wide = Math.Min(wide, ((room.W / 2) - (w * (1 + Math.Abs(sin)) / 2)) / Math.Abs(sin) - gap);
                }
            }
            radius = Math.Max(8 * _zoom, Math.Min(wide, (room.H - up - down) / 2));
        }
        var center = new Spot(room.Center.X, room.Y + up + ((room.H - up - down) / 2));
        _plot = new Frame(center.X - radius, center.Y - radius, 2 * radius, 2 * radius) is var circle && circle.W >= Math.Min(room.W, room.H) * 0.4 ? room : circle;

        var scale = ValueScale.For(all.DefaultIfEmpty(double.NaN).Min(), all.DefaultIfEmpty(double.NaN).Max(), value with { Reversed = false }, false, (int)Math.Clamp(radius / (hasNumbers ? HeightOf(numbers) * 1.3 : 9 * _zoom), 1, 10), tight: true);
        Spot At(double turn, double v)
        {
            var (sin, cos) = Way(turn);
            var far = Math.Clamp(scale.At(v), 0, 1) * radius;
            return new Spot(center.X + (sin * far), center.Y - (cos * far));
        }
        var ticks = scale.Ticks.ToList();
        if (value.Grid is { } grid && !grid.Color.IsNone)
        {
            foreach (var t in ticks.Where(t => t > scale.Min))
            {
                _shapes.Add(new LineShape(ShapeRole.Grid, [.. Enumerable.Range(0, count + 1).Select(i => At(i % count / (double)count, t))]) { Line = grid.Color, Width = Units(grid.Width ?? 0.75), Dash = grid.Dash });
            }
        }
        // More of them than this would only be a dark spot in the middle.
        if (count <= 60)
        {
            for (var i = 0; i < count; i++)
            {
                _shapes.Add(new LineShape(ShapeRole.Grid, [center, At(i / (double)count, scale.Max)]) { Line = along.Grid?.Color ?? default, Width = Units(0.75) });
            }
        }

        var labels = new List<Action>();
        // Surfaces first, the lines of the others over them.
        foreach (var (s, number) in series)
        {
            var places = Enumerable.Range(0, count).Select(i => ValueAt(s, i) is { } v && (value.LogBase is null || v > 0) ? At(i / (double)count, v) : (Spot?)null).ToList();
            if (s.Group.IsFilled)
            {
                _shapes.Add(Painted(new AreaShape(ShapeRole.Mark, [.. places.Select(p => p ?? center)]), Filled(s, -1), clipped: false) with { Apart = false });
            }
            else if (!s.Series.Look.Line.Color.IsNone)
            {
                foreach (var part in Parts(places, s))
                {
                    _shapes.Add(new LineShape(ShapeRole.Mark, part) { Line = LineColor(s), Width = LineWidth(s), Dash = s.Series.Look.Line.Dash });
                }
            }
            var crowded = count > 120;
            for (var i = 0; i < count; i++)
            {
                if (places[i] is not { } at)
                {
                    continue;
                }
                var mark = crowded || s.Group.IsFilled ? null : MarkOf(s, i, at);
                if (mark is null && !s.Group.IsFilled && Alone(places, i, s))
                {
                    mark = new PointShape(at, MarkShape.Circle, LineWidth(s) * 1.8) { Fill = LineColor(s) };
                }
                if (mark is not null)
                {
                    _shapes.Add(mark with { Apart = mark.Line.IsNone });
                }
                _hits.Add(new ChartHit(number, i, at));
                if (s.Series.Labels is { } l && !crowded && LabelText(s, i, CategoryOf(s, i), null) is { Length: > 0 } text)
                {
                    // Away from the middle, where the lines are farther from each other.
                    var (sin, cos) = Way(i / (double)count);
                    var far = ((mark?.Size ?? 0) / 2) + (2 * _zoom);
                    labels.Add(() => TryLabel(text, l, (w, h) => new Frame(at.X + (sin * (far + (w / 2))) - (w / 2), at.Y - (cos * (far + (h / 2))) - (h / 2), w, h), ChartColor.None));
                }
            }
        }

        foreach (var (i, lines, w, h) in names)
        {
            var (sin, cos) = Way(i / (double)count);
            var (x, y) = (center.X + (sin * (radius + gap)) + (sin * w / 2), center.Y - (cos * (radius + Beyond(i))) - (cos * h / 2));
            var box = new Frame(Math.Clamp(x - (w / 2), room.X, Math.Max(room.X, room.Right - w)), Math.Clamp(y - (h / 2), room.Y, Math.Max(room.Y, room.Bottom - h)), w, h);
            _labels.Add(box);
            for (var k = 0; k < lines.Count; k++)
            {
                var own = WidthOf(lines[k], look);
                Text(lines[k], look, color, new Frame(box.X + ((w - own) / 2), box.Y + (k * line), own, line));
            }
        }
        if (hasNumbers)
        {
            // Beside the axis that goes straight up.
            foreach (var t in ticks)
            {
                var text = _data.Text(t / value.Unit, value.FormatLinked ? series[0].Data.Items.Format : value.Format ?? "General");
                var (w, h) = _measure(text, numbers);
                var box = new Frame(center.X - w - (3 * _zoom), center.Y - (Math.Clamp(scale.At(t), 0, 1) * radius) - (h / 2), w, h);
                if (!_labels.Exists(l => l.Overlaps(box)))
                {
                    _labels.Add(box);
                    Text(text, numbers, numbersColor, box);
                }
            }
        }
        labels.ForEach(l => l());
    }

    /// <summary>The line around, broken where a value is missing.</summary>
    private List<List<Spot>> Parts(List<Spot?> places, SeriesData s)
    {
        bool Goes(int i) => places[i] is null && (_chart.Missing == Missing.Span || s.Passed.Contains(i));
        List<Spot?> known = [.. places.Where((_, i) => !Goes(i))];
        if (known.Count < 2)
        {
            return [];
        }
        var first = known.FindIndex(p => p is null);
        if (first < 0)
        {
            return [[.. known.Select(p => p!.Value), known[0]!.Value]];
        }
        // Begun behind a gap, no part goes over the end of the list.
        var parts = new List<List<Spot>> { new() };
        for (var i = 1; i <= known.Count; i++)
        {
            if (known[(first + i) % known.Count] is { } p)
            {
                parts[^1].Add(p);
            }
            else if (parts[^1].Count > 0)
            {
                parts.Add([]);
            }
        }
        return [.. parts.Where(p => p.Count > 1)];
    }

    /// <summary>A value with nothing at either side has no line, and would not be seen.</summary>
    private bool Alone(List<Spot?> places, int i, SeriesData s) => places.Count < 2 || places[(i + 1) % places.Count] is null && places[(i + places.Count - 1) % places.Count] is null && _chart.Missing != Missing.Span && !s.Passed.Contains((i + 1) % places.Count);
}
