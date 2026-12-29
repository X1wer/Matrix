// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Charts;

/// <summary>Surfaces: numbers over two rows of names, as hills seen from the side, or from above with lines of the same height, as on a map.</summary>
public sealed partial class ChartLayout
{
    /// <summary>More places than this in one direction could not be told apart; of longer lists every second one is drawn, or every third…</summary>
    private const int MostFromSide = 30, MostFromAbove = 60;

    /// <summary>A place on the surface: along, into the depth, and how high it is.</summary>
    private readonly record struct Peak(double X, double Z, double V)
    {
        public static Peak Between(Peak a, Peak b, double part) => new(a.X + ((b.X - a.X) * part), a.Z + ((b.Z - a.Z) * part), a.V + ((b.V - a.V) * part));
    }

    /// <summary>The axis of the heights; its steps are the colours, so they are the same in every size of the picture.</summary>
    internal static ValueScale ScaleOf(Chart chart, ChartData data)
    {
        List<double> all = [.. data.Series.SelectMany(s => s.Values).OfType<double>().Where(double.IsFinite)];
        var axis = chart.AxesOf(chart.Groups[0])!.Value.Value;
        return ValueScale.For(all.DefaultIfEmpty(double.NaN).Min(), all.DefaultIfEmpty(double.NaN).Max(), axis, false, 7, tight: true);
    }

    /// <summary>From where to where each colour goes, from below.</summary>
    internal static List<(double From, double To)> BandsOf(ValueScale scale)
    {
        List<double> ticks = [.. scale.Ticks];
        if (ticks.Count == 0 || ticks[^1] < scale.Max - (scale.Step * 1e-6))
        {
            ticks.Add(scale.Max);
        }
        return [.. ticks.Zip(ticks.Skip(1))];
    }

    /// <summary>The colours of a surface with what they stand for, for a list to choose from.</summary>
    public static IReadOnlyList<(int Number, string Text, Rgb? Color)> BandsOf(Chart chart, ChartData data)
    {
        var layout = new ChartLayout(chart, data, 1, 1, 1, (_, _) => (0, 0));
        return [.. BandsOf(ScaleOf(chart, data)).Select((b, i) => (i, layout.BandText(b), layout.BandColor(i).Value))];
    }

    private string BandText((double From, double To) band) => $"{HeightText(band.From)} – {HeightText(band.To)}";

    private string HeightText(double v)
    {
        var axis = _chart.AxesOf(_chart.Groups[0])!.Value.Value;
        return _data.Text(v / axis.Unit, axis.FormatLinked ? _data.Series.Count > 0 ? _data.Series[0].Items.Format : "General" : axis.Format ?? "General");
    }

    private ChartColor BandColor(int band) => (_chart.Groups[0].Bands.TryGetValue(band, out var own) ? own.Fill.Or(own.Line.Color) : default).Or(_chart.Automatic(band));

    private static List<int> Thinned(int count, int most)
    {
        var every = Math.Max(1, (int)Math.Ceiling((count - 1) / (double)most));
        List<int> all = [.. Enumerable.Range(0, count).Where(i => i % every == 0)];
        if (all[^1] != count - 1)
        {
            all.Add(count - 1);
        }
        return all;
    }

    private void Surface(Frame room)
    {
        _plot = room;
        var group = _chart.Groups[0];
        var points = _data.Series.Count == 0 ? 0 : _data.Series.Max(s => s.Values.Count);
        if (_data.Series.Count < 2 || points < 2)
        {
            return;
        }
        var scale = _heights = ScaleOf(_chart, _data);
        if (group.Kind == ChartKind.Contour)
        {
            FromAbove(room, scale, points);
        }
        else
        {
            FromTheSide(room, scale, points);
        }
    }

    private double HeightAt(int series, int point) => Even(point < _data.Series[series].Values.Count && _data.Series[series].Values[point] is { } v && double.IsFinite(v) ? v : 0);

    private ValueScale _heights = new(0, 1, 1);

    /// <summary>On an axis of powers heights are counted in powers: what is flat between two values is flat in the picture.</summary>
    private double Even(double v) => _heights.LogBase is null ? v : Math.Log(Math.Max(v, _heights.Min));

    /// <summary>The value at such a height.</summary>
    private double Back(double height) => _heights.LogBase is null ? height : Math.Exp(height);

    /// <summary>Where a point and a series stand along the ground, from 0 to 1; their axes may run the other way round.</summary>
    private double Along(int point, int points) => _chart.AxesOf(_chart.Groups[0])!.Value.Along.Reversed ? 1 - (point / (double)(points - 1)) : point / (double)(points - 1);

    private double DeepAt(int series) => _chart.Axes.FirstOrDefault(a => a.Kind == AxisKind.Series) is { Reversed: true } ? 1 - (series / (double)(_data.Series.Count - 1)) : series / (double)(_data.Series.Count - 1);

    /// <summary>Every square of four values, cut into triangles around its middle.</summary>
    private IEnumerable<(Peak[] Corners, Peak Middle)> Squares(int points, int most)
    {
        List<int> along = Thinned(points, most), deep = Thinned(_data.Series.Count, most);
        Peak At(int s, int p) => new(Along(p, points), DeepAt(s), HeightAt(s, p));
        for (var j = 0; j + 1 < deep.Count; j++)
        {
            for (var i = 0; i + 1 < along.Count; i++)
            {
                Peak[] corners = [At(deep[j], along[i]), At(deep[j], along[i + 1]), At(deep[j + 1], along[i + 1]), At(deep[j + 1], along[i])];
                yield return (corners, new Peak(corners.Average(c => c.X), corners.Average(c => c.Z), (corners[0].V / 4) + (corners[1].V / 4) + (corners[2].V / 4) + (corners[3].V / 4)));
            }
        }
    }

    /// <summary>The part of a flat piece between two heights.</summary>
    private static List<Peak> Cut(List<Peak> piece, double from, double to)
    {
        static List<Peak> Half(List<Peak> p, double at, bool above)
        {
            var kept = new List<Peak>();
            for (var i = 0; i < p.Count; i++)
            {
                Peak a = p[i], b = p[(i + 1) % p.Count];
                bool ina = above ? a.V >= at : a.V <= at, inb = above ? b.V >= at : b.V <= at;
                if (ina)
                {
                    kept.Add(a);
                }
                if (ina != inb && a.V != b.V)
                {
                    kept.Add(Peak.Between(a, b, (at - a.V) / (b.V - a.V)));
                }
            }
            return kept;
        }
        return Half(Half(piece, from, true), to, false);
    }

    /// <summary>The triangles of a square, each cut where one colour ends and the next one begins.</summary>
    private static IEnumerable<(int Band, List<Peak> Piece, int Side)> Pieces(Peak[] corners, Peak middle, List<(double From, double To)> bands)
    {
        for (var k = 0; k < corners.Length; k++)
        {
            List<Peak> triangle = [corners[k], corners[(k + 1) % corners.Length], middle];
            double low = triangle.Min(p => p.V), high = triangle.Max(p => p.V);
            for (var b = 0; b < bands.Count; b++)
            {
                // What the ends of the axis cut off has the colour of the last step.
                double from = b == 0 ? double.NegativeInfinity : bands[b].From, to = b == bands.Count - 1 ? double.PositiveInfinity : bands[b].To;
                // What only touches the border from below belongs to the step below it, once.
                if (high <= from && b > 0 || low > to || low == to && high > to)
                {
                    continue;
                }
                var piece = low >= from && high <= to ? triangle : Cut(triangle, double.IsInfinity(from) ? low : from, double.IsInfinity(to) ? high : to);
                if (piece.Count > 2)
                {
                    yield return (b, piece, k);
                }
            }
        }
    }

    // ---- From above ----

    private void FromAbove(Frame room, ValueScale scale, int points)
    {
        var (along, _) = _chart.AxesOf(_chart.Groups[0])!.Value;
        var deep = _chart.Axes.FirstOrDefault(a => a.Kind == AxisKind.Series);
        var (look, color) = Font(along.Font);
        var (lookDeep, colorDeep) = Font(deep?.Font ?? ChartFont.Auto);
        double line = HeightOf(look), lineDeep = HeightOf(lookDeep);
        var count = _data.Series.Count;
        bool hasNames = along is { IsHidden: false, Labels: not AxisLabels.None }, hasDeep = deep is not { IsHidden: true } && deep?.Labels != AxisLabels.None;
        var left = hasDeep ? _data.Series.Max(s => WidthOf(Shorten(s.Name, lookDeep, room.W * 0.3), lookDeep)) + (2 * Gap) : 0;
        // The lowest name at the side reaches half a line below the plot.
        var under = Math.Max(Gap, hasDeep ? lineDeep * 0.6 : 0);
        var plot = new Frame(room.X + left, room.Y + (line / 2), Math.Max(1, room.W - left - (line / 2)), Math.Max(1, room.H - (line / 2) - (hasNames ? line + under + Gap : 0)));
        _plot = plot;
        Spot At(Peak p) => new(plot.X + (p.X * plot.W), plot.Bottom - (p.Z * plot.H));
        List<(double From, double To)> steps = BandsOf(scale), bands = [.. steps.Select(b => (Even(b.From), Even(b.To)))];
        var areas = new Dictionary<int, List<IReadOnlyList<Spot>>>();
        var lines = new Dictionary<int, List<IReadOnlyList<Spot>>>();
        foreach (var (corners, middle) in Squares(points, MostFromAbove))
        {
            foreach (var (band, piece, _) in Pieces(corners, middle, bands))
            {
                if (!areas.TryGetValue(band, out var list))
                {
                    areas[band] = list = [];
                }
                list.Add([.. piece.Select(At)]);
                // Where it ends and the next one begins.
                if (band < bands.Count - 1)
                {
                    List<Peak> edge = [.. piece.Where(p => Math.Abs(p.V - bands[band].To) <= (bands[band].To - bands[band].From) * 1e-9)];
                    // A corner that is exactly so high can be there twice.
                    if (edge.Count > 2)
                    {
                        edge = [edge[0], edge.MaxBy(p => ((p.X - edge[0].X) * (p.X - edge[0].X)) + ((p.Z - edge[0].Z) * (p.Z - edge[0].Z)))];
                    }
                    if (edge.Count == 2 && edge[0] != edge[1])
                    {
                        if (!lines.TryGetValue(band, out var way))
                        {
                            lines[band] = way = [];
                        }
                        way.Add([At(edge[0]), At(edge[1])]);
                    }
                }
            }
        }
        foreach (var (band, pieces) in areas.OrderBy(a => a.Key))
        {
            var fill = BandColor(band);
            _shapes.Add(_chart.Groups[0].IsWire ? new PatchShape(ShapeRole.Paper, pieces) : new PatchShape(ShapeRole.Mark, pieces) { Fill = fill, Line = fill, Width = 0.7 * _zoom });
        }
        foreach (var (band, way) in lines.OrderBy(a => a.Key))
        {
            var fill = BandColor(band);
            _shapes.Add(new PatchShape(ShapeRole.Mark, way) { Line = _chart.Groups[0].IsWire ? fill : default, Over = _chart.Groups[0].IsWire ? ChartColor.None : fill, Width = Units(1) });
        }
        // How high it is along a line, written where there is room; not in a small sample, which has no words.
        var written = new ChartLabels(true, false, false, false, null, null, null, along.Font, new HashSet<int>());
        foreach (var (band, way) in lines.OrderByDescending(a => a.Key).Where(_ => hasNames || hasDeep))
        {
            var text = HeightText(steps[band].To);
            var fill = _chart.Groups[0].IsWire ? ChartColor.None : BandColor(band);
            // A line around a small top is too short for a number.
            if (way.Sum(w => Math.Sqrt(((w[0].X - w[1].X) * (w[0].X - w[1].X)) + ((w[0].Y - w[1].Y) * (w[0].Y - w[1].Y)))) < 4 * WidthOf(text, look))
            {
                continue;
            }
            Spot? before = null;
            foreach (var part in way.OrderBy(w => Math.Abs(w[0].X - plot.Center.X)).Where((_, i) => i % Math.Max(1, way.Count / 24) == 0))
            {
                var at = new Spot((part[0].X + part[1].X) / 2, (part[0].Y + part[1].Y) / 2);
                if (before is { } b && Math.Abs(b.X - at.X) + Math.Abs(b.Y - at.Y) < (plot.W + plot.H) * 0.3)
                {
                    continue;
                }
                var place = _shapes.Count;
                if (TryLabel(text, written, (w, h) => new Frame(at.X - (w / 2), at.Y - (h / 2), w, h), fill, f => f.X >= plot.X && f.Right <= plot.Right && f.Y >= plot.Y && f.Bottom <= plot.Bottom))
                {
                    // The line makes room for its number, as on a map.
                    _shapes.Insert(place, new BoxShape(ShapeRole.Mark, _labels[^1].Grown(1.5 * _zoom)) { Fill = fill.IsNone ? _chart.PlotLook.Fill.IsAuto ? ChartColor.None : _chart.PlotLook.Fill : fill });
                    if (before is not null)
                    {
                        break;
                    }
                    before = at;
                }
            }
        }
        _labels.Clear();
        _shapes.Add(new BoxShape(ShapeRole.Mark, plot) { Line = ChartLine.Auto.Color, Width = Units(0.75) });
        var first = _data.Series[0];
        if (hasNames)
        {
            var last = double.NegativeInfinity;
            // Of thousands of names only as many are looked at as there is room for.
            var every = Math.Max(1, (int)(points * line / Math.Max(1, plot.W)));
            for (var k = 0; k < points; k += every)
            {
                var i = along.Reversed ? points - 1 - k : k;
                var x = plot.X + (Along(i, points) * plot.W);
                var text = Shorten(CategoryOf(first, i, along).Replace('\n', ' '), look, Math.Max(line * 4, plot.W / (points - 1)));
                var w = WidthOf(text, look);
                var start = Math.Clamp(x - (w / 2), room.X, Math.Max(room.X, room.Right - w));
                if (start > last + Gap)
                {
                    Text(text, look, color, new Frame(start, plot.Bottom + under, w, line));
                    last = start + w;
                }
            }
        }
        if (hasDeep)
        {
            var last = double.PositiveInfinity;
            for (var k = 0; k < count; k++)
            {
                var i = deep is { Reversed: true } ? count - 1 - k : k;
                var y = plot.Bottom - (DeepAt(i) * plot.H);
                if (y + (lineDeep / 2) > last)
                {
                    continue;
                }
                var text = Shorten(_data.Series[i].Name, lookDeep, room.W * 0.3);
                var w = WidthOf(text, lookDeep);
                Text(text, lookDeep, colorDeep, new Frame(plot.X - Gap - w, y - (lineDeep / 2), w, lineDeep));
                last = y - (lineDeep / 2);
            }
        }
        AddPeaks(points, At);
    }

    private void AddPeaks(int points, Func<Peak, Spot> at)
    {
        for (var s = 0; s < _data.Series.Count && _hits.Count < 100_000; s++)
        {
            for (var p = 0; p < _data.Series[s].Values.Count; p++)
            {
                if (_data.Series[s].Values[p] is not null)
                {
                    _hits.Add(new ChartHit(s, p, at(new Peak(Along(p, points), DeepAt(s), HeightAt(s, p)))));
                }
            }
        }
    }

    // ---- From the side ----

    private void FromTheSide(Frame room, ValueScale scale, int points)
    {
        const double Height = 0.62, Deep = 0.8;
        var (along, value) = _chart.AxesOf(_chart.Groups[0])!.Value;
        var deep = _chart.Axes.FirstOrDefault(a => a.Kind == AxisKind.Series);
        var (numbers, _) = Font(value.Font);
        List<(double From, double To)> bands = [.. BandsOf(scale).Select(b => (Even(b.From), Even(b.To)))];
        double line = HeightOf(numbers), up = _chart.View.Up * Math.PI / 180, around = _chart.View.Around * Math.PI / 180;
        var (sinUp, cosUp) = Math.SinCos(up);
        var (sin, cos) = Math.SinCos(around);
        // Across the picture, up, and away from the eye.
        (double X, double Y, double Far) Seen(double x, double height, double z)
        {
            double cx = x - 0.5, cz = (z - 0.5) * Deep, far = (-cx * sin) + (cz * cos);
            return ((cx * cos) + (cz * sin), ((height - 0.5) * Height * cosUp) + (far * sinUp), far);
        }
        List<(double X, double Y, double Far)> corners = [.. from x in (int[])[0, 1] from h in (int[])[0, 1] from z in (int[])[0, 1] select Seen(x, h, z)];
        double left = corners.Min(c => c.X), right = corners.Max(c => c.X), low = corners.Min(c => c.Y), high = corners.Max(c => c.Y);
        bool hasNumbers = value is { IsHidden: false, Labels: not AxisLabels.None }, hasNames = along is { IsHidden: false, Labels: not AxisLabels.None }, hasDeep = deep is not { IsHidden: true } && deep?.Labels != AxisLabels.None;
        var ticks = scale.Ticks.ToList();
        var wide = hasNumbers ? ticks.Max(t => WidthOf(HeightText(t), numbers)) + (2 * Gap) : 0;
        var beside = hasDeep ? Math.Min(room.W * 0.25, _data.Series.Max(s => WidthOf(s.Name, Look((deep?.Font ?? ChartFont.Auto).Over(_chart.Font))))) + Gap : 0;
        var plot = new Frame(room.X + wide, room.Y + (line / 2), Math.Max(1, room.W - wide - beside), Math.Max(1, room.H - (line / 2) - (hasNames || hasDeep ? line * 1.5 : 0)));
        _plot = room;
        Spot Put((double X, double Y, double Far) p) => new(plot.X + ((p.X - left) / (right - left) * plot.W), plot.Bottom - ((p.Y - low) / Math.Max(high - low, 1e-9) * plot.H));
        Spot At(double x, double v, double z) => Put(Seen(x, Math.Clamp(scale.At(v), 0, 1), z));

        // The two walls behind it with the lines of the heights, and the ground.
        double wallX = sin >= 0 ? 0 : 1, wallZ = cos >= 0 ? 1 : 0;
        if (_chart.View.Up < 80)
        {
            var grid = value.Grid ?? new ChartLine(ChartColor.None);
            foreach (var t in ticks)
            {
                if (!grid.Color.IsNone || t == scale.Min)
                {
                    _shapes.Add(new LineShape(ShapeRole.Grid, [At(wallX, t, 1 - wallZ), At(wallX, t, wallZ), At(1 - wallX, t, wallZ)]) { Line = grid.Color.IsNone ? default : grid.Color, Width = Units(grid.Width ?? 0.75), Dash = grid.Dash });
                }
            }
            _shapes.Add(new LineShape(ShapeRole.Grid, [At(wallX, scale.Min, 1 - wallZ), At(1 - wallX, scale.Min, 1 - wallZ), At(1 - wallX, scale.Min, wallZ)]) { Width = Units(0.75) });
        }

        // The farthest squares first: what is nearer lies over them.
        var isWire = _chart.Groups[0].IsWire;
        double Far(Peak p) => Seen(p.X, 0, p.Z).Far;
        foreach (var (square, middle) in Squares(points, MostFromSide).OrderByDescending(s => Far(s.Middle)))
        {
            Spot Of(Peak p) => At(p.X, Back(p.V), p.Z);
            if (!isWire)
            {
                foreach (var (band, piece, side) in Pieces(square, middle, bands))
                {
                    var fill = Shaded(BandColor(band), square[side], square[(side + 1) % 4], middle, scale);
                    _shapes.Add(new AreaShape(ShapeRole.Mark, [.. piece.Select(Of)]) { Fill = fill, Line = fill, Width = 0.7 * _zoom });
                }
                _shapes.Add(new LineShape(ShapeRole.Mark, [.. square.Select(Of), Of(square[0])]) { Line = new ChartColor(Rgb.Black, 0.55), Width = Units(0.6), Over = ChartColor.None });
                continue;
            }
            for (var k = 0; k < 4; k++)
            {
                Peak a = square[k], b = square[(k + 1) % 4];
                for (var n = 0; n < bands.Count; n++)
                {
                    double from = n == 0 ? double.MinValue : bands[n].From, to = n == bands.Count - 1 ? double.MaxValue : bands[n].To;
                    if (Math.Max(a.V, b.V) < from || Math.Min(a.V, b.V) > to)
                    {
                        continue;
                    }
                    double Part(double v) => a.V == b.V ? 0 : Math.Clamp((v - a.V) / (b.V - a.V), 0, 1);
                    var (p, q) = a.V == b.V ? (0.0, 1.0) : a.V < b.V ? (Part(from), Part(to)) : (Part(to), Part(from));
                    if (q > p)
                    {
                        _shapes.Add(new LineShape(ShapeRole.Mark, [Of(Peak.Between(a, b, p)), Of(Peak.Between(a, b, q))]) { Line = BandColor(n), Width = Units(1.5) });
                    }
                }
            }
        }

        if (hasNumbers && _chart.View.Up < 80)
        {
            // At the end of a wall that lies farthest left.
            var (x, z) = At(wallX, scale.Min, 1 - wallZ).X <= At(1 - wallX, scale.Min, wallZ).X ? (wallX, 1 - wallZ) : (1 - wallX, wallZ);
            var own = new ChartLabels(true, false, false, false, null, null, null, value.Font, new HashSet<int>());
            foreach (var t in ticks)
            {
                var at = At(x, t, z);
                TryLabel(HeightText(t), own, (w, h) => new Frame(at.X - Gap - w, at.Y - (h / 2), w, h), ChartColor.None);
            }
        }
        if (hasNames)
        {
            var own = new ChartLabels(true, false, false, false, null, null, null, along.Font, new HashSet<int>());
            var turned = Math.Abs(cos) < 0.5;
            // Heights that go down have their names above them.
            var below = scale.At(scale.Min) < 0.5;
            for (var i = 0; i < points; i += Math.Max(1, (int)(points * line / Math.Max(1, plot.W))))
            {
                var at = At(Along(i, points), scale.Min, 1 - wallZ);
                TryLabel(CategoryOf(_data.Series[0], i, along).Replace('\n', ' '), own, (w, h) => new Frame(turned ? at.X < plot.Center.X ? at.X - Gap - w : at.X + Gap : at.X - (w / 2), below ? at.Y + (turned ? 0 : Gap) : at.Y - h - (turned ? 0 : Gap), w, h), ChartColor.None);
            }
        }
        if (hasDeep)
        {
            var own = new ChartLabels(true, false, false, false, null, null, null, deep?.Font ?? ChartFont.Auto, new HashSet<int>());
            for (var i = 0; i < _data.Series.Count; i++)
            {
                var at = At(1 - wallX, scale.Min, DeepAt(i));
                var toTheRight = Seen(1 - wallX, 0, 0.5).X >= 0;
                TryLabel(_data.Series[i].Name, own, (w, h) => new Frame(toTheRight ? at.X + Gap : at.X - Gap - w, at.Y - (h / 4), w, h), ChartColor.None);
            }
        }
        AddPeaks(points, p => At(p.X, Back(p.V), p.Z));
    }

    /// <summary>What rises towards the light, which comes from the left and from behind the eye, is lighter: so hills look like hills.</summary>
    private static ChartColor Shaded(ChartColor color, Peak a, Peak b, Peak c, ValueScale scale)
    {
        if (color.Value is not { } rgb)
        {
            return color;
        }
        // How steep the triangle is along and into the depth, the whole height of the axis over the whole width being 1.
        double x1 = b.X - a.X, z1 = b.Z - a.Z, v1 = b.V - a.V, x2 = c.X - a.X, z2 = c.Z - a.Z, v2 = c.V - a.V, area = (x1 * z2) - (x2 * z1), rise = scale.LogBase is null ? scale.Max - scale.Min : Math.Log(scale.Max / scale.Min);
        if (Math.Abs(area) < 1e-12 || !(rise > 0))
        {
            return color;
        }
        double along = ((v1 * z2) - (v2 * z1)) / area / rise, deep = ((x1 * v2) - (x2 * v1)) / area / rise;
        return color with { Value = Hsl.Of(rgb).Light(Math.Clamp(1 + (0.16 * along) + (0.08 * deep), 0.72, 1.24), 0).ToRgb() };
    }
}
