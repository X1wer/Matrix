// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Charts;

/// <summary>Lays out the small charts in cells: a line, columns or gains and losses, without axes and texts.</summary>
public static class SparkPicture
{
    /// <param name="g">Its look.</param>
    /// <param name="v">Its values.</param>
    /// <param name="width">The width of the cell in units.</param>
    /// <param name="height">Its height.</param>
    /// <param name="zoom">The enlargement of lines and dots.</param>
    public static IReadOnlyList<ChartShape> Of(SparkGroup g, SparkValues v, double width, double height, double zoom)
    {
        var shapes = new List<ChartShape>();
        var pad = Math.Min(3 * zoom, Math.Min(width, height) / 6);
        var room = new Frame(pad, pad, width - (2 * pad), height - (2 * pad));
        var values = v.Values;
        if (room.W < 1 || room.H < 1 || values.Count == 0)
        {
            return shapes;
        }
        var places = Places(v, g.RightToLeft);
        var real = Enumerable.Range(0, values.Count).Where(i => values[i] is not null).ToList();
        double most = real.Max(i => values[i]!.Value), least = real.Min(i => values[i]!.Value);
        // What stands out more counts: the largest and smallest value, then the ends, then what is below zero.
        Rgb? Special(int i) => values[i] == most && g.High is { } high ? high : values[i] == least && g.Low is { } low ? low
            : i == real[0] && g.First is { } first ? first : i == real[^1] && g.Last is { } last ? last : values[i] < 0 ? g.Negative : null;

        if (g.Kind == SparkKind.Line)
        {
            var width1 = g.Weight * 96 / 72 * zoom;
            var dot = Math.Min(Math.Max(4 * zoom, width1 * 2.2), room.H / 2);
            var hasDots = g.Markers is not null || real.Exists(i => Special(i) is not null) || real.Count == 1;
            room = room.Grown(-(hasDots ? dot : width1) / 2);
            var (min, max) = v.Max > v.Min ? (v.Min, v.Max) : (v.Min - 1, v.Min + 1);
            Spot At(int i) => new(room.X + (places[i].Middle * room.W), room.Bottom - (Math.Clamp((values[i]!.Value - min) / (max - min), 0, 1) * room.H));
            Zero(min, max);
            var line = new List<Spot>();
            void End()
            {
                if (line.Count > 1)
                {
                    shapes.Add(new LineShape(ShapeRole.Mark, line) { Line = g.Color, Width = width1 });
                }
                line = [];
            }
            foreach (var i in Enumerable.Range(0, values.Count))
            {
                if (values[i] is not null)
                {
                    line.Add(At(i));
                }
                else if (g.Missing != Missing.Span)
                {
                    End();
                }
            }
            End();
            foreach (var i in real)
            {
                // A value between two gaps would not be seen without a dot.
                var alone = (i == 0 || values[i - 1] is null) && (i == values.Count - 1 || values[i + 1] is null) && (g.Missing == Missing.Gap || real.Count == 1);
                if ((Special(i) ?? g.Markers ?? (alone ? g.Color : (Rgb?)null)) is { } color)
                {
                    shapes.Add(new PointShape(At(i), MarkShape.Circle, dot) { Fill = color });
                }
            }
            return shapes;
        }
        var (bottom, top) = g.Kind == SparkKind.WinLoss ? (-1.0, 1.0) : (v.Min, Math.Max(v.Max, v.Min));
        // Where the columns begin: at zero when it is in between, otherwise at the end nearer to it.
        var from = g.Kind == SparkKind.WinLoss ? 0 : Math.Clamp(0, bottom, top);
        double Y(double value) => top > bottom ? room.Bottom - (Math.Clamp((value - bottom) / (top - bottom), 0, 1) * room.H) : value < 0 ? room.Bottom : room.Y;
        var start = top > bottom ? Y(from) : from < 0 || most < 0 ? room.Y : room.Bottom;
        foreach (var i in real)
        {
            var value = g.Kind == SparkKind.WinLoss ? Math.Sign(values[i]!.Value) : values[i]!.Value;
            if (value == 0 && from == 0)
            {
                continue;
            }
            var end = Y(value);
            var down = value < from || value == from && value < 0;
            // The smallest one is still seen.
            var length = Math.Max(Math.Abs(end - start), Math.Min(2 * zoom, room.H / 6));
            length = g.Kind == SparkKind.WinLoss ? Math.Max(1, length - (zoom / 2)) : length;
            var (left, wide) = (room.X + (places[i].From * room.W), places[i].Width * room.W);
            shapes.Add(new BoxShape(ShapeRole.Mark, new Frame(left, down ? start : start - length, wide, length)) { Fill = Special(i) ?? g.Color });
        }
        Zero(bottom, top);
        return shapes;

        void Zero(double min, double max)
        {
            if (g.Axis is { } color && min < 0 && max > 0)
            {
                var y = room.Bottom - ((0 - min) / (max - min) * room.H);
                shapes.Add(new LineShape(ShapeRole.Axis, [new Spot(room.X, y), new Spot(room.Right, y)]) { Line = color, Width = zoom });
            }
        }
    }

    /// <summary>The place of every value along the cell, from 0 to 1: side by side, or as far from each other as their dates.</summary>
    private static List<(double From, double Width, double Middle)> Places(SparkValues v, bool backwards)
    {
        var n = v.Values.Count;
        var places = new List<(double From, double Width, double Middle)>(n);
        if (v.Dates.Count >= n && v.Dates.Take(n).All(d => d is not null) && v.Dates.Take(n).Max() > v.Dates.Take(n).Min())
        {
            var dates = v.Dates.Take(n).Select(d => d!.Value).ToList();
            double first = dates.Min(), last = dates.Max();
            var sorted = dates.Distinct().Order().ToList();
            var step = sorted.Zip(sorted.Skip(1), (a, b) => b - a).Min();
            var whole = last - first + step;
            places.AddRange(dates.Select(d => ((d - first + (step * 0.1)) / whole, Math.Max(step * 0.8 / whole, 0.004), (d - first) / (last - first))));
        }
        else
        {
            places.AddRange(Enumerable.Range(0, n).Select(i => ((i + 0.1) / n, 0.8 / n, n == 1 ? 0.5 : i / (n - 1.0))));
        }
        return backwards ? [.. places.Select(p => (1 - p.From - p.Width, p.Width, 1 - p.Middle))] : places;
    }
}
