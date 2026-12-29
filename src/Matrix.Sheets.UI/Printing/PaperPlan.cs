// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Media;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.UI.Printing;

/// <summary>The rows (or columns) that are together on a page, for one page after the other. Those after the printed ones are worked out when somebody goes there.</summary>
/// <param name="first">The first ones.</param>
/// <param name="next">What follows after a line; null at the end of the sheet. Without it there are no more than the first ones.</param>
public sealed class Bands(IEnumerable<(int From, int To)> first, Func<int, (int From, int To)?>? next)
{
    private readonly List<(int From, int To)> _all = [.. first];
    private bool _isWhole = next is null;

    public (int From, int To)? At(int index)
    {
        while (index >= _all.Count && Grow())
        {
        }
        return index >= 0 && index < _all.Count ? _all[index] : null;
    }

    private bool Grow()
    {
        if (_isWhole || next!(_all.Count == 0 ? 0 : _all[^1].To + 1) is not { } more)
        {
            _isWhole = true;
            return false;
        }
        _all.Add(more);
        return true;
    }

    /// <summary>The page a line is on; for one that is on none the next, or -1 when there is no next one either.</summary>
    public int Of(int line)
    {
        while (_all.Count == 0 || _all[^1].To < line)
        {
            if (!Grow())
            {
                return -1;
            }
        }
        int low = 0, high = _all.Count - 1;
        while (low < high)
        {
            var middle = (low + high) / 2;
            (low, high) = _all[middle].To < line ? (middle + 1, high) : (low, middle);
        }
        return low;
    }

    public bool Holds(int line) => Of(line) is >= 0 and var i && _all[i].From <= line;
}

/// <summary>A sheet as sheets of paper lying beside and below each other, for showing it on the screen: the same pages as those that are printed, and empty ones after them to go on writing on.</summary>
public sealed class PaperPlan
{
    private readonly SheetPages _pages;
    private readonly Dictionary<(int Row, int Col), int> _numbers = [];

    internal PaperPlan(SheetPages pages, Bands rows, Bands cols, bool goesOn)
    {
        (_pages, Rows, Cols, GoesOn) = (pages, rows, cols, goesOn);
        for (var i = 0; i < pages.Pages.Count; i++)
        {
            _numbers.TryAdd((pages.Pages[i].Row1, pages.Pages[i].Col1), i);
        }
    }

    public Bands Rows { get; }

    public Bands Cols { get; }

    /// <summary>There is more paper after the printed one. Not where only some cells are to be printed: the others are on no page.</summary>
    public bool GoesOn { get; }

    public PageSettings Settings => _pages.Settings;

    /// <summary>What the cells are multiplied with to be printed.</summary>
    public double Scale => _pages.Scale;

    /// <summary>The number of a printed page, from zero; null for one that is not printed.</summary>
    public int? NumberOf(int rowBand, int colBand) => Rows.At(rowBand) is { } r && Cols.At(colBand) is { } c && _numbers.TryGetValue((r.From, c.From), out var n) ? n : null;

    /// <summary>There is such a page, printed or empty. With several areas to be printed not every combination of their rows and columns is one.</summary>
    public bool Has(int rowBand, int colBand) => GoesOn || NumberOf(rowBand, colBand) is not null;

    /// <summary>The height of a row on paper, or the width of a column, in 1/96 inch.</summary>
    public double SizeOf(bool rows, int line) => _pages.SizeOf(rows, line);

    /// <summary>The rows (or columns) that are repeated on a page that begins with this one.</summary>
    public (int First, int Last)? TitlesBefore(bool rows, int from) => (rows ? Settings.TitleRows : Settings.TitleCols) is { } t && from > t.Last ? (t.First, Math.Min(t.Last, t.First + SheetPages.MaxTitles)) : null;

    /// <summary>The paper: how long it is, where the cells begin on it, and how much room there is for them, in 1/96 inch.</summary>
    public (double Whole, double Before, double Room, bool IsCentered) Along(bool rows)
    {
        const double Inch = 96;
        var p = Settings;
        var head = HeadOf(rows);
        return rows ? (p.Size.Height * Inch, (p.Top * Inch) + head, Math.Max(20, (p.Size.Height - p.Top - p.Bottom) * Inch) - head, p.CenterDown) : (p.Size.Width * Inch, (p.Left * Inch) + head, Math.Max(20, (p.Size.Width - p.Left - p.Right) * Inch) - head, p.Center);
    }

    /// <summary>How high the column letters that are printed above the cells are (or how wide the row numbers beside them); 0 when they are not printed.</summary>
    public double HeadOf(bool rows) => _pages.HeadOf(rows) * Scale;

    /// <summary>Header and footer of a page, in the units of the paper.</summary>
    public void DrawEnds(DrawingContext dc, int number, Brush? ink) => _pages.DrawEnds(dc, number, Settings.EndsScale ? Scale : 1, ink);

    /// <summary>All the sizes of the sheet on paper.</summary>
    internal Grid.Metrics MetricsFor(double zoom, double pixels) => _pages.MetricsFor(zoom, pixels);
}
