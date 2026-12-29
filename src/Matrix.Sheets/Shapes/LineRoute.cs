// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
namespace Matrix.Sheets.Shapes;

/// <summary>How a line lies between two places: which ready-made line it is, and how it is turned and mirrored so that it begins and ends there.</summary>
/// <param name="Kind">What files call it ("bentConnector3").</param>
/// <param name="Turn">In degrees.</param>
/// <param name="FlipX">Left and right are changed over.</param>
/// <param name="FlipY">Above and below are.</param>
/// <param name="Seen">The box from one end to the other.</param>
/// <param name="Handles">Where it bends; empty when all of it is as usual.</param>
public sealed record LineLie(string Kind, double Turn, bool FlipX, bool FlipY, ShapeBox Seen, IReadOnlyList<(string Name, double Value)> Handles)
{
    /// <summary>The same line, only longer or shorter.</summary>
    public bool IsLike(LineLie other) => (Kind, Turn, FlipX, FlipY) == (other.Kind, other.Turn, other.FlipX, other.FlipY);
}

/// <summary>
/// Finds the way of a line between two shapes. A straight one goes straight; one with corners leaves each shape the way its place looks out, goes around the shapes and has as few corners as it can.
/// The distances are those Excel keeps (18 points beside a shape, the middle between two); where Excel itself has several ways that are as good, it may take another one.
/// </summary>
public static class LineRoute
{
    /// <summary>How far a line goes straight on from a shape before it bends, in EMU: 18 points.</summary>
    private const double Room = 18 * 12_700;

    /// <summary>What a corner counts for: a way with one more has to be shorter by this.</summary>
    private const double Corner = Room * 3;

    /// <summary>A side of no length cannot have bends counted in shares of it: Excel makes it one point long.</summary>
    private const double Least = 12_700;

    /// <summary>"straight", "bent" or "curved".</summary>
    public static string FamilyOf(string kind) => kind.StartsWith("bent", StringComparison.Ordinal) ? "bent" : kind.StartsWith("curved", StringComparison.Ordinal) ? "curved" : "straight";

    /// <param name="kind">The line as it is; a bent one stays a bent one, with as many corners as it needs.</param>
    /// <param name="begin">Where it begins.</param>
    /// <param name="end">Where it ends.</param>
    /// <param name="first">The box of the shape it begins at, if it is tied.</param>
    /// <param name="last">The box of the shape it ends at.</param>
    public static LineLie Between(string kind, TieSpot begin, TieSpot end, ShapeBox? first, ShapeBox? last)
    {
        var (s, e) = (begin.At, end.At);
        var family = FamilyOf(kind);
        if (family == "straight")
        {
            return new LineLie(kind, 0, e.X < s.X, e.Y < s.Y, Box(s, e), []);
        }
        var corners = Corners(begin, end, first, last);
        // The first piece goes along the width of the box; when it goes up or down, the whole line is turned by a quarter.
        var upright = Math.Abs(corners[1].X - corners[0].X) < Math.Abs(corners[1].Y - corners[0].Y);
        var pieces = corners.Count - 1;
        double dx = e.X - s.X, dy = e.Y - s.Y;
        var handles = new List<(string, double)>();
        // Every corner but the last is a handle: the first one says how far along, the second how far across, the third along again.
        for (var i = 1; i < pieces - 1; i++)
        {
            var across = upright == (i % 2 == 1);
            double from = across ? s.Y : s.X, at = across ? corners[i].Y : corners[i].X, length = across ? dy : dx;
            if (Math.Abs(length) < Least)
            {
                length = length < 0 ? -Least : Least;
                (dx, dy) = across ? (dx, length) : (length, dy);
            }
            handles.Add(("adj" + i, Math.Round(Math.Clamp((at - from) / length, -20_000, 20_000) * 100_000)));
        }
        e = new Spot(s.X + dx, s.Y + dy);
        // The box begins at 0 on both sides at the least.
        e = new Spot(Math.Max(0, e.X), Math.Max(0, e.Y));
        if (handles is [(_, 50_000)])
        {
            handles.Clear();
        }
        // Turned to the right and upside down is turned to the left and in the mirror: Excel says it this way.
        var isLeft = upright && dy >= 0 && dx > 0;
        return new LineLie(family + "Connector" + pieces, isLeft ? 270 : upright ? 90 : 0, isLeft || (upright ? dy < 0 : dx < 0), !isLeft && (upright ? dx > 0 : dy < 0), Box(s, e), handles);
    }

    private static ShapeBox Box(Spot a, Spot b) => new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y));

    private static (int X, int Y) Step(int way) => way switch { 0 => (1, 0), 1 => (0, 1), 2 => (-1, 0), _ => (0, -1) };

    /// <summary>All places where the line turns, with its two ends.</summary>
    private static List<Spot> Corners(TieSpot begin, TieSpot end, ShapeBox? first, ShapeBox? last)
    {
        var (s, e) = (begin.At, end.At);
        double dx = e.X - s.X, dy = e.Y - s.Y;
        if (begin.Way < 0 && end.Way < 0)
        {
            return [s, new Spot(s.X + (dx / 2), s.Y), new Spot(s.X + (dx / 2), e.Y), e];
        }
        List<Spot>? best = null;
        var least = double.MaxValue;
        foreach (var from in begin.Way >= 0 ? [begin.Way] : new[] { 0, 1, 2, 3 })
        {
            foreach (var to in end.Way >= 0 ? [end.Way] : new[] { 0, 1, 2, 3 })
            {
                foreach (var way in Ways(s, from, e, to, first, last))
                {
                    // No way with so many corners can be better than what there is, however short: they come with few corners first.
                    if (least < Math.Abs(dx) + Math.Abs(dy) + ((way.Count - 2) * Corner))
                    {
                        break;
                    }
                    var cost = Cost(way, from, to, first, last);
                    // A loose end goes on the way it has come, as far as it can.
                    cost += begin.Way < 0 && from % 2 != (Math.Abs(dx) >= Math.Abs(dy) ? 0 : 1) || end.Way < 0 && to % 2 != (Math.Abs(dx) >= Math.Abs(dy) ? 0 : 1) ? Least : 0;
                    if (cost < least - 1)
                    {
                        (best, least) = (way, cost);
                    }
                }
            }
        }
        return best ?? [s, new Spot(s.X + (dx / 2), s.Y), new Spot(s.X + (dx / 2), e.Y), e];
    }

    /// <summary>The ways there are from one place to the other, all of them along the sides of a sheet of squared paper.</summary>
    private static IEnumerable<List<Spot>> Ways(Spot s, int from, Spot e, int to, ShapeBox? first, ShapeBox? last)
    {
        var level = from % 2 == 0;
        double[] xs = Places(s.X, e.X, first is { } a ? (a.X, a.X + a.Width) : (s.X, s.X), last is { } b ? (b.X, b.X + b.Width) : (e.X, e.X));
        double[] ys = Places(s.Y, e.Y, first is { } c ? (c.Y, c.Y + c.Height) : (s.Y, s.Y), last is { } d ? (d.Y, d.Y + d.Height) : (e.Y, e.Y));
        // The first piece leaves the one shape, the last one comes to the other: what goes the wrong way need not be looked at.
        double[] Ahead(double[] all, double at, int way) => [.. all.Where(v => way is 0 or 1 ? v > at : v < at)];
        var firsts = Ahead(level ? xs : ys, level ? s.X : s.Y, from);
        var lasts = Ahead(to % 2 == 0 ? xs : ys, to % 2 == 0 ? e.X : e.Y, to);
        if (level != (to % 2 == 0))
        {
            yield return level ? [s, new Spot(e.X, s.Y), e] : [s, new Spot(s.X, e.Y), e];
            foreach (var x in level ? firsts : lasts)
            {
                foreach (var y in level ? lasts : firsts)
                {
                    yield return level ? [s, new Spot(x, s.Y), new Spot(x, y), new Spot(e.X, y), e] : [s, new Spot(s.X, y), new Spot(x, y), new Spot(x, e.Y), e];
                }
            }
            yield break;
        }
        foreach (var m in firsts)
        {
            yield return level ? [s, new Spot(m, s.Y), new Spot(m, e.Y), e] : [s, new Spot(s.X, m), new Spot(e.X, m), e];
        }
        foreach (var m in firsts)
        {
            foreach (var n in level ? ys : xs)
            {
                foreach (var o in lasts)
                {
                    yield return level ? [s, new Spot(m, s.Y), new Spot(m, n), new Spot(o, n), new Spot(o, e.Y), e] : [s, new Spot(s.X, m), new Spot(n, m), new Spot(n, o), new Spot(e.X, o), e];
                }
            }
        }
    }

    /// <summary>Where it may bend: in the middle between the two shapes, and beside both.</summary>
    private static double[] Places(double s, double e, (double Low, double High) a, (double Low, double High) b)
    {
        double low = Math.Min(a.Low, b.Low), high = Math.Max(a.High, b.High);
        var between = a.High < b.Low ? (a.High + b.Low) / 2 : b.High < a.Low ? (b.High + a.Low) / 2 : (s + e) / 2;
        return [.. new[] { between, (s + e) / 2, s - Room, s + Room, e - Room, e + Room, low - Room, high + Room, a.Low - Room, a.High + Room, b.Low - Room, b.High + Room }.Distinct()];
    }

    /// <summary>What speaks against a way: crossing a shape most of all, then corners, then its length.</summary>
    private static double Cost(List<Spot> way, int from, int to, ShapeBox? first, ShapeBox? last)
    {
        double length = 0, against = 0;
        for (var i = 1; i < way.Count; i++)
        {
            Spot a = way[i - 1], b = way[i];
            var piece = Math.Abs(b.X - a.X) + Math.Abs(b.Y - a.Y);
            length += piece;
            foreach (var box in new[] { first, last })
            {
                // Along its edge or up to it is not through it.
                if (box is { } k && Math.Max(a.X, b.X) > k.X + 1 && Math.Min(a.X, b.X) < k.X + k.Width - 1 && Math.Max(a.Y, b.Y) > k.Y + 1 && Math.Min(a.Y, b.Y) < k.Y + k.Height - 1)
                {
                    against += 1e9;
                }
            }
        }
        double Ahead(Spot a, Spot b, int step) => Step(step) is var (x, y) ? ((b.X - a.X) * x) + ((b.Y - a.Y) * y) : 0;
        foreach (var ahead in new[] { Ahead(way[0], way[1], from), Ahead(way[^1], way[^2], to) })
        {
            // The first piece leaves the shape, the last one comes to it; close to it is no way either, unless there is no room.
            against += ahead <= 0 ? 1e10 : Math.Max(0, Room - ahead);
        }
        for (var i = 2; i < way.Count; i++)
        {
            // Back over itself.
            Spot a = way[i - 2], b = way[i - 1], c = way[i];
            against += ((b.X - a.X) * (c.X - b.X)) + ((b.Y - a.Y) * (c.Y - b.Y)) < 0 ? 1e10 : 0;
        }
        return against + length + ((way.Count - 2) * Corner);
    }
}
