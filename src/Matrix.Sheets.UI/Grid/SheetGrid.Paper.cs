// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI.Printing;

namespace Matrix.Sheets.UI.Grid;

/// <summary>The sheet as it is going to be printed: sheets of paper with their headers and footers, or the cells with the places where pages begin, which can be moved.</summary>
public sealed partial class SheetGrid
{
    /// <summary>A break that is being moved: from which row or column, and to which.</summary>
    private (bool Rows, int From, int To)? _movedBreak;

    private Typeface Bold => new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

    private FormattedText Words(string text, double size, Brush brush) =>
        new(text, Loc.Instance.Texts.Culture, FlowDirection.LeftToRight, Bold, size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    // ---- Sheets of paper ----

    /// <summary>The paper under the cells, with what stands above and below them on every page, and which page it is.</summary>
    private void DrawPaper(DrawingContext dc)
    {
        if (_plan is not { } plan)
        {
            return;
        }
        var (pixel, zoom) = (Metrics.Pixel, Place.Zoom);
        var (sheet, ink) = (Appearance.Brush("MxSheetBrush"), Appearance.Brush("MxSheetTextBrush"));
        var edge = new Pen(Appearance.Brush("MxBorderBrush"), pixel);
        foreach (var r in _down.Papers)
        {
            foreach (var c in _over.Papers)
            {
                if (!plan.Has(r.Page, c.Page))
                {
                    continue;
                }
                var part = new Rect(_over.From[c.Part], _down.From[r.Part], Math.Max(0, _over.To[c.Part] - _over.From[c.Part]), Math.Max(0, _down.To[r.Part] - _down.From[r.Part]));
                var paper = new Rect(c.From, r.From, Math.Max(1, c.To - c.From), Math.Max(1, r.To - r.From));
                var number = plan.NumberOf(r.Page, c.Page);
                dc.PushClip(new RectangleGeometry(part));
                dc.DrawRectangle(sheet, edge, paper);
                if (number is { } n)
                {
                    dc.PushTransform(new MatrixTransform(zoom, 0, 0, zoom, paper.X, paper.Y));
                    plan.DrawEnds(dc, n, ink);
                    dc.Pop();
                    if (plan.Settings.Headings)
                    {
                        DrawPrintedHeads(dc, r, c, ink);
                    }
                }
                var name = Words(number is { } i ? Loc.F("Paper_Page", i + 1) : Loc.Get("Paper_Empty"), Math.Clamp(15 * zoom, 14, 22), Appearance.Brush("MxTextBrush"));
                // Above the paper, where that is seen; it goes along sideways as long as any of the paper does.
                dc.DrawText(name, new Point(Math.Max(paper.X, part.X) + 4, paper.Y - name.Height - 2));
                dc.Pop();
            }
        }
    }

    /// <summary>The column letters and row numbers that are printed together with the cells of a page.</summary>
    private void DrawPrintedHeads(DrawingContext dc, Paper r, Paper c, Brush ink)
    {
        double high = _plan!.HeadOf(true) * Place.Zoom, wide = _plan.HeadOf(false) * Place.Zoom;
        var pen = new Pen(Appearance.Brush("MxBorderBrush"), Metrics.Pixel);
        var face = new Typeface("Segoe UI");
        void Label(string text, Rect at)
        {
            var t = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, Math.Max(1, 12 * CellZoom), ink, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.DrawRectangle(null, pen, at);
            dc.DrawText(t, new Point(at.X + ((at.Width - t.Width) / 2), at.Y + ((at.Height - t.Height) / 2)));
        }
        static IEnumerable<Strip> On(Way way, Paper paper) => way.Runs.Where(x => x.Page == paper.Page && x.Part == paper.Part).SelectMany(x => way.Strips.Skip(x.First).Take(x.Count));
        foreach (var s in On(_over, c))
        {
            Label(A1.Col(s.Index), new Rect(s.At, r.Start - high, s.Size, high));
        }
        foreach (var s in On(_down, r))
        {
            Label((s.Index + 1).ToString(CultureInfo.InvariantCulture), new Rect(c.Start - wide, s.At, wide, s.Size));
        }
    }

    // ---- Cells with the breaks between pages ----

    /// <summary>What is not printed lies in the shade, every page says which one it is, and where one ends there is a line.</summary>
    private void DrawBreaks(DrawingContext dc, Pane p)
    {
        if (_vm!.EdgesOf(Sheet) is not { Pages: { Count: > 0 } pages } edges)
        {
            return;
        }
        var pixel = Metrics.Pixel;
        var ink = Appearance.Brush("MxAccentBrush");
        var set = new Pen(ink, 4 * pixel);
        var full = new Pen(ink, 3 * pixel) { DashStyle = new DashStyle([4, 2], 0), DashCap = PenLineCap.Flat };
        int top = _rows[p.Rows].Index, bottom = _rows[p.Rows + p.RowCount - 1].Index, left = _cols[p.Cols].Index, right = _cols[p.Cols + p.ColCount - 1].Index;
        var printed = new GeometryGroup { FillRule = FillRule.Nonzero };
        List<(int Number, Rect At)> seen = [];
        for (var i = 0; i < pages.Count; i++)
        {
            if (pages[i] is var a && a.Row1 <= bottom && a.Row2 >= top && a.Col1 <= right && a.Col2 >= left && _drawer.RectIn(p, new Area(a.Row1, a.Col1, a.Row2, a.Col2)) is { Width: > 0, Height: > 0 } at)
            {
                printed.Children.Add(new RectangleGeometry(at));
                seen.Add((i, at));
            }
        }
        var shade = Appearance.ColorOf("MxOutsideBrush");
        dc.DrawGeometry(new SolidColorBrush(shade) { Opacity = 0.72 }, null, new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(p.Clip), printed));
        var pale = Appearance.ColorOf("MxAccentBrush");
        foreach (var (number, at) in seen)
        {
            var inside = Rect.Intersect(at, p.Clip);
            if (inside.IsEmpty || inside.Width < 24 || inside.Height < 14)
            {
                continue;
            }
            // In the middle of what is seen of the page: it can be read wherever one scrolls to.
            var name = Words(Loc.F("Paper_Page", number + 1), Math.Clamp(Math.Min(inside.Height * 0.4, inside.Width * 0.14), 12, 64), new SolidColorBrush(pale) { Opacity = 0.26 });
            dc.DrawText(name, new Point(inside.X + ((inside.Width - name.Width) / 2), inside.Y + ((inside.Height - name.Height) / 2)));
        }
        foreach (var (_, at) in seen)
        {
            // Around everything that is printed the line is whole; between the pages it depends on who has made the break.
            void Line(bool rows, int line, Point from, Point to) => dc.DrawLine((rows ? edges.MovableRows : edges.MovableCols).Contains(line) && !(rows ? edges.SetRows : edges.SetCols).Contains(line) ? full : set, from, to);
            var page = pages[seen.First(s => s.At == at).Number];
            Line(true, page.Row1, at.TopLeft, at.TopRight);
            Line(true, page.Row2 + 1, at.BottomLeft, at.BottomRight);
            Line(false, page.Col1, at.TopLeft, at.BottomLeft);
            Line(false, page.Col2 + 1, at.TopRight, at.BottomRight);
        }
    }

    /// <summary>The break at a point, that is the row or column a page begins with there; null when none can be taken hold of.</summary>
    private (bool Rows, int Line)? BreakAt(Point p)
    {
        const double Near = 7;
        if (_kind != ViewKind.Breaks || _editor.Session is not null || _vm!.IsTogether || _vm.EdgesOf(Sheet) is not { Pages: { } pages } edges || !IsAmongCells(p))
        {
            return null;
        }
        var (row, col) = (_down.At(p.Y), _over.At(p.X));
        if (row < 0 || col < 0)
        {
            return null;
        }
        // The nearer edge of the cell; in small cells most of the cell still means the cell.
        foreach (var rows in (bool[])[true, false])
        {
            var (way, i, at, movable) = rows ? (_down, row, p.Y, edges.MovableRows) : (_over, col, p.X, edges.MovableCols);
            var s = way.Strips[i];
            var near = Math.Min(Near, s.Size * 0.34);
            var (after, line) = at - s.At <= near ? (LineBeside(rows, s.Index, -1), s.Index) : s.End - at <= near ? (s.Index, LineBeside(rows, s.Index, 1)) : (-1, -1);
            // It may be at a hidden row: it is seen between the two beside those.
            line = line > 0 ? movable.Where(m => m > after && m <= line).DefaultIfEmpty(-1).Max() : -1;
            if (line > 0 && pages.Any(a => rows ? _cols[col].Index >= a.Col1 && _cols[col].Index <= a.Col2 : _rows[row].Index >= a.Row1 && _rows[row].Index <= a.Row2))
            {
                return (rows, line);
            }
        }
        return null;
    }

    /// <summary>The page would begin with the line at whose edge the mouse is.</summary>
    private void DragBreak(DragState d, Point p)
    {
        var rows = d.IsRows;
        var (way, at) = rows ? (_down, p.Y) : (_over, p.X);
        var i = way.Nearest(at);
        if (i < 0)
        {
            return;
        }
        var s = way.Strips[i];
        var to = at < s.At + (s.Size / 2) ? s.Index : LineBeside(rows, s.Index, 1);
        if (_movedBreak is not { } now || now.To != to)
        {
            _movedBreak = (rows, d.Index, to);
            RedrawOverlay();
        }
    }

    /// <summary>The line where the page is going to end, and beside it in words what that means.</summary>
    private void DrawMovedBreak(DrawingContext dc)
    {
        if (_movedBreak is not var (rows, from, to))
        {
            return;
        }
        var way = rows ? _down : _over;
        var pen = new Pen(Appearance.Brush("MxCautionBrush"), 5 * Metrics.Pixel);
        foreach (var run in way.Runs)
        {
            for (var i = run.First; i < run.First + run.Count; i++)
            {
                var s = way.Strips[i];
                if (s.Index != to && !(i == run.First + run.Count - 1 && s.Index < to && s.End <= run.To + 1))
                {
                    continue;
                }
                var at = s.Index == to ? s.At : s.End;
                dc.DrawLine(pen, rows ? new Point(_rowHead, at) : new Point(at, _colHead), rows ? new Point(RenderSize.Width, at) : new Point(at, RenderSize.Height));
                var text = Words(_vm!.SayBreak(rows, from, to), Math.Clamp(16 * Place.Zoom, 15, 28), Appearance.Brush("MxOnAccentBrush"));
                var size = new Size(text.Width + 16, text.Height + 8);
                var place = rows
                    ? new Point(Math.Max(_rowHead + 4, Math.Min(_rowHead + 40, RenderSize.Width - size.Width - 4)), at + 6 + size.Height <= RenderSize.Height ? at + 6 : at - size.Height - 6)
                    : new Point(at + 6 + size.Width <= RenderSize.Width ? at + 6 : Math.Max(_rowHead + 4, at - size.Width - 6), Math.Min(_colHead + 30, Math.Max(_colHead, RenderSize.Height - size.Height)));
                dc.DrawRoundedRectangle(Appearance.Brush("MxAccentBrush"), null, new Rect(place, size), 5, 5);
                dc.DrawText(text, new Point(place.X + 8, place.Y + 4));
                return;
            }
        }
    }

    /// <summary>For tests: where a break lies on this element.</summary>
    internal Point? PlaceOfBreak(bool rows, int line)
    {
        var way = rows ? _down : _over;
        return way.Strips.FindIndex(s => s.Index == line) is >= 0 and var i ? rows ? new Point(_cols[_over.Runs[^1].First].At + 12, way.Strips[i].At + 1) : new Point(way.Strips[i].At + 1, _rows[_down.Runs[^1].First].At + 8) : null;
    }

    /// <summary>For tests: what is seen where on paper.</summary>
    internal IReadOnlyList<(int? Number, Rect Paper)> PapersSeen => _plan is not { } plan ? [] : [.. from r in _down.Papers from c in _over.Papers where plan.Has(r.Page, c.Page) select (plan.NumberOf(r.Page, c.Page), new Rect(c.From, r.From, Math.Max(1, c.To - c.From), Math.Max(1, r.To - r.From)))];

    /// <summary>For tests: with the part of the window it is seen in.</summary>
    internal IReadOnlyList<(int? Number, Rect Paper, Rect Part)> PapersInParts => _plan is not { } plan ? [] : [.. from r in _down.Papers from c in _over.Papers where plan.Has(r.Page, c.Page) select (plan.NumberOf(r.Page, c.Page), new Rect(c.From, r.From, Math.Max(1, c.To - c.From), Math.Max(1, r.To - r.From)), new Rect(_over.From[c.Part], _down.From[r.Part], Math.Max(0, _over.To[c.Part] - _over.From[c.Part]), Math.Max(0, _down.To[r.Part] - _down.From[r.Part])))];
}
