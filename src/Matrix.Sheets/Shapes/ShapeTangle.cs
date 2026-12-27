// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
namespace Matrix.Sheets.Shapes;

/// <summary>
/// How often the lines of a drawing cross themselves. Windows draws an outline of fifty thousand strokes at once, but works for minutes on a scribble of five thousand that cross each other
/// everywhere (measured: a hundred thousand crossings take a tenth of a second, two millions eight seconds); somebody else's file may hold any.
/// </summary>
public static class ShapeTangle
{
    /// <summary>What crosses itself more often than this is not drawn.</summary>
    public const long Most = 100_000;

    /// <summary>All shapes of a sheet together may have so many.</summary>
    public const long MostOnSheet = 2_000_000;

    /// <summary>Enough to be sure of what is far too many; it takes a fraction of a millisecond.</summary>
    private const int Tries = 20_000;

    /// <summary>Counted when there are few strokes, otherwise estimated from pairs taken at random.</summary>
    public static long Of(IReadOnlyList<PenStroke> strokes)
    {
        var lines = new List<(Spot A, Spot B)>(strokes.Count);
        Spot at = default, begin = default;
        foreach (var s in strokes)
        {
            switch (s.Move)
            {
                case PenMove.To:
                    begin = s.End;
                    break;
                case PenMove.Close:
                    lines.Add((at, begin));
                    at = begin;
                    continue;
                case PenMove.Curve:
                    lines.Add((at, s.First));
                    lines.Add((s.First, s.Second));
                    lines.Add((s.Second, s.End));
                    break;
                default:
                    lines.Add((at, s.End));
                    break;
            }
            at = s.End;
        }
        var n = lines.Count;
        long pairs = (long)n * (n - 1) / 2, found = 0;
        if (pairs <= Tries)
        {
            for (var i = 0; i < n; i++)
            {
                for (var j = i + 1; j < n; j++)
                {
                    found += Cross(lines[i], lines[j]) ? 1 : 0;
                }
            }
            return found;
        }
        var random = new Random(n);
        for (var i = 0; i < Tries; i++)
        {
            found += Cross(lines[random.Next(n)], lines[random.Next(n)]) ? 1 : 0;
        }
        return (long)((double)found / Tries * pairs);
    }

    private static bool Cross((Spot A, Spot B) x, (Spot A, Spot B) y)
    {
        static double Side(Spot a, Spot b, Spot p) => ((b.X - a.X) * (p.Y - a.Y)) - ((b.Y - a.Y) * (p.X - a.X));
        return Side(x.A, x.B, y.A) * Side(x.A, x.B, y.B) < 0 && Side(y.A, y.B, x.A) * Side(y.A, y.B, x.B) < 0;
    }
}
