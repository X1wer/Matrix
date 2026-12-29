// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Model;
using Drawing = Matrix.Sheets.Files.Drawing;

namespace Matrix.Sheets.UI.Grid;

/// <summary>
/// Where the drawings of a sheet lie at normal size, counted from its corner in units of 1/96 inch; and back again to
/// cells and distances in them, the way files say it.
/// </summary>
/// <param name="m">The sizes of the sheet at normal zoom.</param>
public sealed class DrawingRoom(Metrics m)
{
    private const double Emu = 9525;

    public Rect RectOf(Drawing d)
    {
        double x = d.FromOffset.X / Emu, y = d.FromOffset.Y / Emu;
        if (!d.IsAbsolute)
        {
            x = Before(d.From.Col, m.ColWidth) + Math.Min(x, m.ColWidth(d.From.Col));
            y = Before(d.From.Row, m.RowHeight) + Math.Min(y, m.RowHeight(d.From.Row));
        }
        if (d.To is not { } to)
        {
            return new Rect(x, y, d.Size.X / Emu, d.Size.Y / Emu);
        }
        var right = Before(to.Col, m.ColWidth) + Math.Min(d.ToOffset.X / Emu, m.ColWidth(to.Col));
        var bottom = Before(to.Row, m.RowHeight) + Math.Min(d.ToOffset.Y / Emu, m.RowHeight(to.Row));
        return new Rect(x, y, Math.Max(0, right - x), Math.Max(0, bottom - y));
    }

    /// <param name="r">Where it is to lie.</param>
    /// <param name="mayLookOut">A turned shape may look out of the sheet at its upper and left edge, and stays as it is: otherwise it is put back onto it.</param>
    public DrawingPlace PlaceOf(Rect r, bool mayLookOut = false)
    {
        if (!mayLookOut)
        {
            r.X = Math.Max(0, r.X);
            r.Y = Math.Max(0, r.Y);
        }
        // At the end of the sheet it keeps its size, and comes back so far that it is all there.
        r.X = Math.Min(r.X, Math.Max(0, r.X - Beyond(r.Right, A1.MaxCols, m.ColWidth)));
        r.Y = Math.Min(r.Y, Math.Max(0, r.Y - Beyond(r.Bottom, A1.MaxRows, m.RowHeight)));
        var (col, x) = Find(r.Left, A1.MaxCols, m.ColWidth);
        var (row, y) = Find(r.Top, A1.MaxRows, m.RowHeight);
        var (toCol, toX) = Find(r.Right, A1.MaxCols, m.ColWidth);
        var (toRow, toY) = Find(r.Bottom, A1.MaxRows, m.RowHeight);
        return new DrawingPlace(new CellPos(row, col), (x * Emu, y * Emu), new CellPos(toRow, toCol), (toX * Emu, toY * Emu), (r.X * Emu, r.Y * Emu), (r.Width * Emu, r.Height * Emu));
    }

    /// <summary>Where a cell begins.</summary>
    public Point At(int row, int col) => new(Before(col, m.ColWidth), Before(row, m.RowHeight));

    private static double Before(int index, Func<int, double> size)
    {
        double sum = 0;
        for (var i = 0; i < index; i++)
        {
            sum += size(i);
        }
        return sum;
    }

    /// <summary>How far it is from the end of the sheet to a place behind it.</summary>
    private static double Beyond(double at, int count, Func<int, double> size)
    {
        for (var i = 0; i < count; i++)
        {
            at -= size(i);
            if (at <= 0)
            {
                return 0;
            }
        }
        return at;
    }

    private static (int Index, double Within) Find(double at, int count, Func<int, double> size)
    {
        for (var i = 0; i < count; i++)
        {
            var s = size(i);
            if (at < s)
            {
                return (i, at);
            }
            at -= s;
        }
        return (count - 1, size(count - 1));
    }
}
