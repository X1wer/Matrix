// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Charts;

/// <summary>A place in the picture; distances are counted in units of a ninety-sixth of an inch, as on the screen.</summary>
public readonly record struct Spot(double X, double Y);

public readonly record struct Frame(double X, double Y, double W, double H)
{
    public double Right => X + W;

    public double Bottom => Y + H;

    public Spot Center => new(X + (W / 2), Y + (H / 2));

    public bool Contains(double x, double y) => x >= X && x <= Right && y >= Y && y <= Bottom;

    public bool Overlaps(Frame f) => X < f.Right && f.X < Right && Y < f.Bottom && f.Y < Bottom;

    public Frame Grown(double by) => new(X - by, Y - by, Math.Max(0, W + (2 * by)), Math.Max(0, H + (2 * by)));

    public static Frame Between(Spot a, Spot b) => new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
}

/// <summary>What a shape is for: whoever draws it chooses colours by this that can be seen on the paper.</summary>
public enum ShapeRole
{
    Paper, Grid, Axis, Mark, Text,

    /// <summary>A line in the colour of the ground, under one that has to be seen on any mark.</summary>
    Ground,
}

/// <summary>How a text is written; the size is in units, already enlarged.</summary>
public readonly record struct TextLook(double Size, bool Bold = false, bool Italic = false, string? Name = null);

/// <summary>Tells the width and height of a line of text.</summary>
public delegate (double W, double H) Measure(string text, TextLook look);

/// <summary>A simple shape a chart is put together from.</summary>
public abstract record ChartShape(ShapeRole Role)
{
    public ChartColor Fill { get; init; } = ChartColor.None;

    public ChartColor Line { get; init; } = ChartColor.None;

    /// <summary>In units, already enlarged.</summary>
    public double Width { get; init; } = 1;

    public string Dash { get; init; } = "";

    /// <summary>Only what falls inside the plot is seen.</summary>
    public bool Clipped { get; init; }

    /// <summary>An outline in the colour of the paper keeps neighbours apart.</summary>
    public bool Apart { get; init; }

    /// <summary>The colour of the mark a line lies on: then the line is black or white, whichever is seen better there.</summary>
    public ChartColor Over { get; init; } = ChartColor.None;
}

public sealed record BoxShape(ShapeRole Role, Frame Box) : ChartShape(Role);

public sealed record LineShape(ShapeRole Role, IReadOnlyList<Spot> Points) : ChartShape(Role);

/// <summary>Many small areas of one colour that lie beside each other.</summary>
public sealed record PatchShape(ShapeRole Role, IReadOnlyList<IReadOnlyList<Spot>> Pieces) : ChartShape(Role);

public sealed record AreaShape(ShapeRole Role, IReadOnlyList<Spot> Points) : ChartShape(Role);

/// <summary>A slice of a round chart; angles in degrees, clockwise from the top.</summary>
public sealed record SliceShape(Spot Center, double Outer, double Inner, double From, double Sweep) : ChartShape(ShapeRole.Mark)
{
    public Spot At(double angle, double radius)
    {
        var (sin, cos) = Math.SinCos(angle * Math.PI / 180);
        return new Spot(Center.X + (radius * sin), Center.Y - (radius * cos));
    }

    public bool Contains(double x, double y)
    {
        double dx = x - Center.X, dy = y - Center.Y, d = Math.Sqrt((dx * dx) + (dy * dy));
        if (d > Outer || d < Inner)
        {
            return false;
        }
        var angle = (Math.Atan2(dx, -dy) * 180 / Math.PI) - From;
        angle -= Math.Floor(angle / 360) * 360;
        return angle <= Sweep;
    }
}

public sealed record PointShape(Spot Center, MarkShape Shape, double Size) : ChartShape(ShapeRole.Mark);

/// <summary>One line of text.</summary>
/// <param name="Text">The text.</param>
/// <param name="Box">Where it would stand without being turned.</param>
/// <param name="Look">Its size and weight.</param>
/// <param name="Color">The colour the file gives, if any.</param>
/// <param name="Angle">Turned clockwise around the pivot, in degrees.</param>
/// <param name="Pivot">The point that stays where it is.</param>
/// <param name="On">The colour of the mark it is written on; the paper when there is none.</param>
public sealed record TextShape(string Text, Frame Box, TextLook Look, Rgb? Color, double Angle, Spot Pivot, ChartColor On) : ChartShape(ShapeRole.Text)
{
    /// <summary>The frame it takes up as it stands.</summary>
    public Frame Bounds
    {
        get
        {
            if (Angle == 0)
            {
                return Box;
            }
            var (sin, cos) = Math.SinCos(Angle * Math.PI / 180);
            Spot Turned(double x, double y) => new(Pivot.X + ((x - Pivot.X) * cos) - ((y - Pivot.Y) * sin), Pivot.Y + ((x - Pivot.X) * sin) + ((y - Pivot.Y) * cos));
            Spot[] corners = [Turned(Box.X, Box.Y), Turned(Box.Right, Box.Y), Turned(Box.X, Box.Bottom), Turned(Box.Right, Box.Bottom)];
            var (x, y) = (corners.Min(c => c.X), corners.Min(c => c.Y));
            return new Frame(x, y, corners.Max(c => c.X) - x, corners.Max(c => c.Y) - y);
        }
    }
}

/// <summary>A value that can be pointed at; <see cref="ChartLayout.Words"/> tells what it is.</summary>
/// <param name="Series">Which series it belongs to.</param>
/// <param name="Point">Which point of the series it is.</param>
/// <param name="At">The end of the bar, the point itself or the middle of the slice.</param>
public sealed record ChartHit(int Series, int Point, Spot At)
{
    /// <summary>Its part of the whole, where that matters.</summary>
    public double? Share { get; init; }

    /// <summary>The bar; null for points and slices.</summary>
    public Frame? Box { get; init; }

    public SliceShape? Slice { get; init; }

    /// <summary>The radius of a bubble; 0 for a point.</summary>
    public double Radius { get; init; }
}

/// <summary>A chart laid out in a given size, ready to be drawn.</summary>
public sealed record ChartPicture(double Width, double Height, IReadOnlyList<ChartShape> Shapes, IReadOnlyList<ChartHit> Hits)
{
    /// <summary>The part between the axes.</summary>
    public Frame Plot { get; init; }

    /// <summary>There is not a single value to be drawn.</summary>
    public bool IsEmpty { get; init; }

    /// <summary>The table of the values is left out: in this size it could not be read.</summary>
    public bool HasNoRoomForTable { get; init; }

    /// <summary>What is at a place: the bar or slice under it, or the nearest point.</summary>
    public ChartHit? HitAt(double x, double y, double reach)
    {
        for (var i = Hits.Count - 1; i >= 0; i--)
        {
            if (Hits[i].Box is { } b && b.Contains(x, y) || Hits[i].Slice is { } s && s.Contains(x, y))
            {
                return Hits[i];
            }
        }
        // A bubble is pointed at anywhere inside; the smallest one there lies over the others.
        if (Hits.Where(h => h.Radius > 0 && Square(h) <= h.Radius * h.Radius).MinBy(h => h.Radius) is { } bubble)
        {
            return bubble;
        }
        double Square(ChartHit h) => ((h.At.X - x) * (h.At.X - x)) + ((h.At.Y - y) * (h.At.Y - y));
        ChartHit? best = null;
        var least = reach * reach;
        foreach (var h in Hits)
        {
            // A bar of no height, or a slice too thin to be pointed at, is found by the place where it ends.
            var d = Square(h);
            if (d <= least)
            {
                (best, least) = (h, d);
            }
        }
        return best;
    }
}
