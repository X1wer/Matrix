// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Drawing = Matrix.Sheets.Files.Drawing;

namespace Matrix.Sheets.UI.Grid;

/// <summary>A part of the sheet as it is drawn: which of the rows and columns laid out, and where.</summary>
public readonly record struct Pane(int Rows, int RowCount, int Cols, int ColCount, Rect Clip);

/// <summary>A text of a cell as it was drawn.</summary>
/// <param name="Pane">In which part of the sheet.</param>
/// <param name="Row">The row.</param>
/// <param name="Col">The column.</param>
/// <param name="Text">The text.</param>
/// <param name="Style">Its look.</param>
/// <param name="Cell">Its cell.</param>
/// <param name="Clip">What it can be seen in.</param>
public sealed record PlacedText(Pane Pane, int Row, int Col, ReadyText Text, CellStyle Style, Rect Cell, Rect Clip)
{
    /// <summary>The lines under its words, once they have been laid out.</summary>
    public WordLinesDrawn? Marks { get; set; }
}

/// <summary>The lines under some words of a text, and where each of the words is.</summary>
public sealed record WordLinesDrawn(IReadOnlyList<WordMark> Words, DrawingGroup Picture, Rect[] Places);

/// <param name="Lines">Null when no grid lines are drawn.</param>
/// <param name="Card">Background of the box standing for a drawing that cannot be shown.</param>
public sealed record PaneColors(Brush Paper, Brush? Lines, Brush Card, Brush Border, Brush Label);

/// <summary>Draws the cells and pictures of a part of a sheet, on the screen and on paper alike.</summary>
public sealed class PaneDrawer(CellPainter painter, Metrics m, double zoom, List<Strip> rows, List<Strip> cols, PaneColors colors, double pixel, bool onPaper = false)
{
    private readonly Sheet sheet = m.Sheet;

    /// <summary>The colouring rules; null when there are none, so nothing is asked for in vain.</summary>
    private readonly SheetRules? rules = m.Sheet.Rules is { IsEmpty: false } r ? r : null;

    /// <summary>What the styles of tables give; null when no table has one.</summary>
    private readonly TableLooks? tables = m.Sheet.TableLooks is { IsEmpty: false } t ? t : null;

    private CellLook? RuleAt(int row, int col) => rules?.At(row, col);

    private CellStyle StyleOf(int row, int col) => RuleAt(row, col) is { } look ? CellPainter.StyleOf(look) : tables is null ? sheet.Book.Styles[sheet.StyleAt(row, col)] : sheet.BaseLook(row, col);

    /// <summary>The style of a cell where it has one, of its own, by a rule or by its table; plain cells need no drawing.</summary>
    private CellStyle? StyleOrNone(int row, int col)
    {
        if (RuleAt(row, col) is { } look)
        {
            return CellPainter.StyleOf(look);
        }
        var id = sheet.StyleAt(row, col);
        return id == 0 && tables?.At(row, col) is null ? null : tables is null ? sheet.Book.Styles[id] : sheet.BaseLook(row, col);
    }

    /// <summary>Where a row or column begins in a pane; what is scrolled out lies just outside.</summary>
    private static double Edge(List<Strip> list, int from, int count, int index, double before, double after)
    {
        if (count == 0 || index < list[from].Index)
        {
            return before;
        }
        int lo = from, hi = from + count - 1;
        if (index > list[hi].Index)
        {
            return index == list[hi].Index + 1 ? list[hi].End : after;
        }
        while (lo < hi)
        {
            var mid = (lo + hi) / 2;
            if (list[mid].Index < index)
            {
                lo = mid + 1;
            }
            else
            {
                hi = mid;
            }
        }
        return list[lo].At;
    }

    public Rect RectIn(Pane p, Area a)
    {
        const double Outside = 40;
        var x1 = Edge(cols, p.Cols, p.ColCount, a.Col1, p.Clip.Left - Outside, p.Clip.Right + Outside);
        var x2 = Edge(cols, p.Cols, p.ColCount, a.Col2 + 1, p.Clip.Left - Outside, p.Clip.Right + Outside);
        var y1 = Edge(rows, p.Rows, p.RowCount, a.Row1, p.Clip.Top - Outside, p.Clip.Bottom + Outside);
        var y2 = Edge(rows, p.Rows, p.RowCount, a.Row2 + 1, p.Clip.Top - Outside, p.Clip.Bottom + Outside);
        return new Rect(x1, y1, Math.Max(0, x2 - x1), Math.Max(0, y2 - y1));
    }

    /// <summary>The whole rectangle of an area although its beginning may be scrolled out.</summary>
    public Rect TrueRect(Area a, Pane p)
    {
        // Larger than any window and any paper: what is further away does not matter.
        const double Enough = 40_000;
        const int Most = 3_000;
        static double At(List<Strip> list, int from, int count, int index, Func<int, double> size)
        {
            var (first, last) = (list[from], list[from + count - 1]);
            if (index < first.Index)
            {
                var at = first.At;
                for (var i = first.Index - 1; i >= index && i > first.Index - Most; i--)
                {
                    at -= size(i);
                }
                return at;
            }
            if (index > last.Index)
            {
                var at = last.End;
                for (var i = last.Index + 1; i < index && at < last.End + Enough; i++)
                {
                    at += size(i);
                }
                return at;
            }
            // Where it is drawn, and not where it would be if nothing had been put on whole pixels; a hidden one is where the next one begins.
            int lo = from, hi = from + count - 1;
            while (lo < hi)
            {
                var mid = (lo + hi) / 2;
                (lo, hi) = list[mid].Index < index ? (mid + 1, hi) : (lo, mid);
            }
            return list[lo].At;
        }
        var x = At(cols, p.Cols, p.ColCount, a.Col1, m.ColWidth);
        var y = At(rows, p.Rows, p.RowCount, a.Row1, m.RowHeight);
        return new Rect(x, y, Math.Clamp(At(cols, p.Cols, p.ColCount, a.Col2 + 1, m.ColWidth) - x, 0, 2 * Enough), Math.Clamp(At(rows, p.Rows, p.RowCount, a.Row2 + 1, m.RowHeight) - y, 0, 2 * Enough));
    }

    public void Draw(DrawingContext dc, Pane p)
    {
        var book = sheet.Book;
        var digit = painter.Texts.DigitWidth(book.Styles[0]);
        double right = cols[p.Cols + p.ColCount - 1].End, bottom = rows[p.Rows + p.RowCount - 1].End;
        dc.DrawRectangle(colors.Paper, null, new Rect(p.Clip.Left, p.Clip.Top, Math.Max(0, Math.Min(right, p.Clip.Right) - p.Clip.Left), Math.Max(0, Math.Min(bottom, p.Clip.Bottom) - p.Clip.Top)));
        if (colors.Lines is { } lines)
        {
            for (var i = p.Rows; i < p.Rows + p.RowCount; i++)
            {
                dc.DrawRectangle(lines, null, new Rect(p.Clip.Left, rows[i].End - pixel, right - p.Clip.Left, pixel));
            }
            for (var j = p.Cols; j < p.Cols + p.ColCount; j++)
            {
                dc.DrawRectangle(lines, null, new Rect(cols[j].End - pixel, p.Clip.Top, pixel, bottom - p.Clip.Top));
            }
        }
        var merges = sheet.Merges.Count == 0 ? [] : sheet.Merges.Where(x => x.Overlaps(new Area(rows[p.Rows].Index, cols[p.Cols].Index, rows[p.Rows + p.RowCount - 1].Index, cols[p.Cols + p.ColCount - 1].Index))).ToList();
        Area? MergeOf(int r, int c)
        {
            foreach (var x in merges)
            {
                if (x.Contains(r, c))
                {
                    return x;
                }
            }
            return null;
        }

        // Backgrounds.
        for (var i = p.Rows; i < p.Rows + p.RowCount; i++)
        {
            for (var j = p.Cols; j < p.Cols + p.ColCount; j++)
            {
                if (StyleOrNone(rows[i].Index, cols[j].Index) is { } s && painter.Fill(s) is { } fill && (merges.Count == 0 || MergeOf(rows[i].Index, cols[j].Index) is null))
                {
                    dc.DrawRectangle(painter.Brush(fill), null, new Rect(cols[j].At - pixel, rows[i].At - pixel, cols[j].Size + pixel, rows[i].Size + pixel));
                }
            }
        }
        foreach (var x in merges)
        {
            var rect = RectIn(p, x);
            var fill = painter.Fill(StyleOf(x.Row1, x.Col1));
            dc.DrawRectangle(fill is { } f ? painter.Brush(f) : colors.Paper, null, new Rect(rect.Left, rect.Top, Math.Max(0, rect.Width - pixel), Math.Max(0, rect.Height - pixel)));
        }

        // Bars, under the texts.
        if (rules is not null)
        {
            for (var i = p.Rows; i < p.Rows + p.RowCount; i++)
            {
                for (var j = p.Cols; j < p.Cols + p.ColCount; j++)
                {
                    if (RuleAt(rows[i].Index, cols[j].Index) is { Bar: { } bar } look && (merges.Count == 0 || MergeOf(rows[i].Index, cols[j].Index) is null))
                    {
                        painter.DrawBar(dc, bar, CellPainter.StyleOf(look), new Rect(cols[j].At, rows[i].At, cols[j].Size, rows[i].Size), pixel, zoom);
                    }
                }
            }
            foreach (var x in merges)
            {
                if (RuleAt(x.Row1, x.Col1) is { Bar: { } bar } look)
                {
                    painter.DrawBar(dc, bar, CellPainter.StyleOf(look), TrueRect(x, p), pixel, zoom);
                }
            }
        }

        // Small charts, under the texts, too.
        if (sheet.Sparks is { IsEmpty: false } sparks)
        {
            void Spark(int r, int c, Rect at)
            {
                if (sparks.At(r, c) is { } spark && sparks.ValuesOf(spark) is { } values)
                {
                    painter.Charts.DrawSpark(dc, spark.Group, values, at, painter.Fill(StyleOf(r, c)), zoom, pixel);
                }
            }
            for (var i = p.Rows; i < p.Rows + p.RowCount; i++)
            {
                for (var j = p.Cols; j < p.Cols + p.ColCount; j++)
                {
                    if (merges.Count == 0 || MergeOf(rows[i].Index, cols[j].Index) is null)
                    {
                        Spark(rows[i].Index, cols[j].Index, new Rect(cols[j].At, rows[i].At, cols[j].Size, rows[i].Size));
                    }
                }
            }
            foreach (var x in merges)
            {
                Spark(x.Row1, x.Col1, TrueRect(x, p));
            }
        }

        // Texts.
        for (var i = p.Rows; i < p.Rows + p.RowCount; i++)
        {
            var row = rows[i];
            var data = sheet.Cells.Row(row.Index);
            if (data is null && !sheet.HasSpills)
            {
                continue;
            }
            if (data is not null)
            {
                // A long text may begin to the left of what can be seen.
                var before = LastFilledBefore(data, cols[p.Cols].Index);
                if (before >= 0 && MergeOf(row.Index, before) is null)
                {
                    DrawText(dc, p, row, before, null);
                }
            }
            for (var j = p.Cols; j < p.Cols + p.ColCount; j++)
            {
                if (merges.Count == 0 || MergeOf(row.Index, cols[j].Index) is null)
                {
                    DrawText(dc, p, row, cols[j].Index, cols[j]);
                }
            }
        }
        foreach (var x in merges)
        {
            var s = StyleOf(x.Row1, x.Col1);
            var rect = TrueRect(x, p);
            if (!Icon(dc, x.Row1, x.Col1, s, ref rect))
            {
                continue;
            }
            if (sheet.BoxAt(x.Row1, x.Col1) is { } on && painter.Instead?.Invoke(sheet, x.Row1, x.Col1) is null)
            {
                painter.DrawBox(dc, on, s, rect, pixel, zoom);
                continue;
            }
            if (painter.Prepare(sheet, x.Row1, x.Col1, s, rect.Width, zoom, digit) is { } t)
            {
                var clip = new Rect(rect.Left, rect.Top, Math.Max(0, rect.Width - pixel), Math.Max(0, rect.Height - pixel));
                painter.Draw(dc, t, s, rect, clip, zoom);
                Keep(p, x.Row1, x.Col1, t, s, rect, clip);
            }
        }

        // Borders.
        for (var i = p.Rows; i < p.Rows + p.RowCount; i++)
        {
            for (var j = p.Cols; j < p.Cols + p.ColCount; j++)
            {
                if (StyleOrNone(rows[i].Index, cols[j].Index) is not { } s)
                {
                    continue;
                }
                if (!s.HasBorder && !s.DiagonalDown.Visible && !s.DiagonalUp.Visible)
                {
                    continue;
                }
                var rect = new Rect(cols[j].At, rows[i].At, cols[j].Size, rows[i].Size);
                var merge = merges.Count == 0 ? null : MergeOf(rows[i].Index, cols[j].Index);
                if (merge is null || merge.Value.Col1 == cols[j].Index)
                {
                    painter.Line(dc, s.Left, new Point(rect.Left, rect.Top - pixel), rect.BottomLeft, pixel, zoom);
                }
                if (merge is null || merge.Value.Col2 == cols[j].Index)
                {
                    painter.Line(dc, s.Right, new Point(rect.Right, rect.Top - pixel), rect.BottomRight, pixel, zoom);
                }
                if (merge is null || merge.Value.Row1 == rows[i].Index)
                {
                    painter.Line(dc, s.Top, new Point(rect.Left - pixel, rect.Top), rect.TopRight, pixel, zoom);
                }
                if (merge is null || merge.Value.Row2 == rows[i].Index)
                {
                    painter.Line(dc, s.Bottom, new Point(rect.Left - pixel, rect.Bottom), rect.BottomRight, pixel, zoom);
                }
                painter.Diagonals(dc, s, rect, pixel, zoom);
            }
        }
    }

    /// <summary>What was drawn is kept with its place, for the lines under words: nothing has to be laid out twice for them. Only the window needs that.</summary>
    public bool KeepsTexts { get; init; }

    /// <summary>The texts that were drawn, without numbers and formulas, pane by pane.</summary>
    public List<PlacedText> Texts { get; } = [];

    private void Keep(Pane p, int row, int col, ReadyText t, CellStyle s, Rect cell, Rect clip)
    {
        if (KeepsTexts && !t.Cell.IsNumber && sheet.Cells.Get(row, col) is { Formula: null, Constant.IsText: true })
        {
            Texts.Add(new PlacedText(p, row, col, t, s, cell, clip));
        }
    }

    private static int LastFilledBefore(RowData data, int col)
    {
        for (var i = data.IndexFrom(col) - 1; i >= 0; i--)
        {
            if (!data.CellAt(i).IsBlank)
            {
                return data.ColAt(i);
            }
        }
        return -1;
    }

    private bool IsFree(int row, int col) => col is >= 0 and < A1.MaxCols && sheet.IsFreeAt(row, col) && (sheet.Merges.Count == 0 || sheet.MergeAt(row, col) is null);

    /// <summary>Draws the icon a rule gives a cell, and leaves the rest of the cell to the text; false when the value is not shown.</summary>
    private bool Icon(DrawingContext dc, int row, int col, CellStyle s, ref Rect cell)
    {
        if (RuleAt(row, col) is not { } look || painter.Instead?.Invoke(sheet, row, col) is not null)
        {
            return true;
        }
        if (look.Icon is { } icon)
        {
            painter.DrawIcon(dc, icon, s, cell, look.HidesValue, pixel, zoom);
            var room = Math.Min(cell.Width, CellPainter.IconRoom(s) * zoom);
            cell = new Rect(cell.Left + room, cell.Top, cell.Width - room, cell.Height);
        }
        return !look.HidesValue;
    }

    /// <summary>Draws one cell's text; "col" is null for a cell scrolled out to the left whose text may reach into view.</summary>
    private void DrawText(DrawingContext dc, Pane p, Strip row, int index, Strip? col)
    {
        var s = StyleOf(row.Index, index);
        var width = col?.Size ?? m.ColWidth(index);
        if (width <= 0)
        {
            return;
        }
        var left = col?.At ?? TrueRect(Area.Of(row.Index, index), p).Left;
        var cell = new Rect(left, row.At, width, row.Size);
        if (!Icon(dc, row.Index, index, s, ref cell))
        {
            return;
        }
        if (sheet.BoxAt(row.Index, index) is { } on && painter.Instead?.Invoke(sheet, row.Index, index) is null)
        {
            if (col is not null)
            {
                painter.DrawBox(dc, on, s, cell, pixel, zoom);
            }
            return;
        }
        width = cell.Width;
        if (painter.Prepare(sheet, row.Index, index, s, width, zoom, painter.Texts.DigitWidth(sheet.Book.Styles[0])) is not { } t)
        {
            return;
        }
        double from = cell.Left, to = cell.Right;
        if (t.Cell.Align == HAlign.CenterAcross && !t.Cell.IsNumber)
        {
            for (var c = index + 1; IsFree(row.Index, c) && sheet.Book.Styles[sheet.StyleAt(row.Index, c)].HAlign == HAlign.CenterAcross && to < p.Clip.Right; c++)
            {
                to += m.ColWidth(c);
            }
            cell = new Rect(from, cell.Top, to - from, cell.Height);
        }
        else if (!t.Wraps && !t.Cell.IsNumber && t.Width > width && s.Rotation == 0 && t.Cell.Align != HAlign.Fill && (!s.Shrink || painter.Instead is not null))
        {
            // A long text runs over the empty cells beside it.
            var more = t.Width - width;
            double toRight = t.Cell.Align switch { HAlign.Right => 0, HAlign.Center => more / 2, _ => more }, toLeft = more - toRight;
            for (var c = index + 1; toRight > 0 && to < p.Clip.Right && IsFree(row.Index, c); c++)
            {
                var w = m.ColWidth(c);
                Cover(dc, to - pixel, row, StyleOf(row.Index, c - 1), pixel);
                to += w;
                toRight -= w;
            }
            for (var c = index - 1; toLeft > 0 && from > p.Clip.Left && IsFree(row.Index, c); c--)
            {
                var w = m.ColWidth(c);
                Cover(dc, from - pixel, row, StyleOf(row.Index, c), pixel);
                from -= w;
                toLeft -= w;
            }
        }
        if (to <= p.Clip.Left || from >= p.Clip.Right)
        {
            return;
        }
        var clip = new Rect(from, cell.Top, Math.Max(0, to - from - pixel), Math.Max(0, cell.Height - pixel));
        painter.Draw(dc, t, s, cell, clip, zoom);
        Keep(p, row.Index, index, t, s, cell, clip);
    }

    /// <summary>Hides the grid line a text runs across.</summary>
    private void Cover(DrawingContext dc, double x, Strip row, CellStyle style, double pixel)
    {
        if (colors.Lines is not null && painter.Fill(style) is null)
        {
            dc.DrawRectangle(colors.Paper, null, new Rect(x, row.At, pixel, row.Size - pixel));
        }
    }

    // ---- Pictures and charts; what cannot be drawn as a labelled box ----

    /// <param name="dc">Where to.</param>
    /// <param name="p">The part of the sheet.</param>
    /// <param name="pictures">What lies on it.</param>
    /// <param name="pressed">The number of the button that is held down.</param>
    public void DrawPictures(DrawingContext dc, Pane p, IReadOnlyList<PictureInfo> pictures, int pressed = -1)
    {
        foreach (var d in pictures)
        {
            var r = PictureRect(d.Drawing, p);
            if (d.Shape is not null ? !d.Shape.ReachAt(r).IntersectsWith(p.Clip) : r.Width < 1 || r.Height < 1 || !r.IntersectsWith(p.Clip))
            {
                continue;
            }
            // A picture that is turned, mirrored or cropped is drawn like a shape that is filled with it.
            if (d.Image is { } image && d.Shape is null)
            {
                dc.DrawImage(image, r);
                continue;
            }
            if (d.Chart is { } chart)
            {
                var (at, boxes) = RoomOf(chart, r);
                if (boxes.Count > 0)
                {
                    LeverBar.DrawGround(dc, OnPixels(r));
                }
                painter.Charts.Draw(dc, chart, at, zoom, onPaper ? 0 : pixel);
                foreach (var box in boxes)
                {
                    LeverBar.Draw(dc, box, false, painter.Texts.PixelsPerDip);
                }
                continue;
            }
            if (d.Slicer is { } slicer)
            {
                painter.Slicers.Draw(dc, slicer.Info, OnPixels(r), zoom, onPaper ? 0 : pixel, onPaper);
                continue;
            }
            if (d.Shape is { } shape && !(d.IsButton && (d.Drawing.Button is not null || !d.IsSeen)))
            {
                painter.Shapes.Draw(dc, shape, r, zoom);
                continue;
            }
            if (d.IsButton)
            {
                DrawButton(dc, OnPixels(r), d.ButtonText, d.Drawing.Index == pressed);
                continue;
            }
            dc.DrawRoundedRectangle(colors.Card, new Pen(colors.Border, 2) { DashStyle = DashStyles.Dash }, r, 6, 6);
            var text = new FormattedText(Loc.F("Grid_Kept", d.Name, d.KindText), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), Math.Clamp(15 * zoom, 9, 40), colors.Label, painter.Texts.PixelsPerDip)
            {
                MaxTextWidth = Math.Max(10, r.Width - 16), MaxTextHeight = Math.Max(10, r.Height - 12), TextAlignment = TextAlignment.Center, Trimming = TextTrimming.CharacterEllipsis,
            };
            dc.DrawText(text, new Point(r.Left + 8, r.Top + Math.Max(6, (r.Height - text.Height) / 2)));
        }
    }

    /// <summary>A button as other programs show it, with an edge that says it can be pressed.</summary>
    private void DrawButton(DrawingContext dc, Rect r, string label, bool isDown)
    {
        var fill = CellPainter.ToColor(Matrix.Sheets.Editing.Editor.ButtonColor);
        var round = Math.Min(r.Height, r.Width) / 6;
        var edge = Math.Min(4 * zoom, r.Height / 6);
        dc.DrawRoundedRectangle(new SolidColorBrush(Darker(fill, 0.55)), null, r, round, round);
        var face = isDown ? new Rect(r.X, r.Y + edge, r.Width, r.Height - edge) : new Rect(r.X, r.Y, r.Width, r.Height - edge);
        dc.DrawRoundedRectangle(new SolidColorBrush(isDown ? Darker(fill, 0.8) : fill), null, face, round, round);
        var room = new Size(face.Width - (12 * zoom), face.Height - (4 * zoom));
        if (room.Width < 4 || room.Height < 4)
        {
            return;
        }
        var text = new FormattedText(label, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal), 16 * zoom, Brushes.White, painter.Texts.PixelsPerDip)
        {
            MaxTextWidth = room.Width, MaxTextHeight = room.Height, TextAlignment = TextAlignment.Center, Trimming = TextTrimming.CharacterEllipsis,
        };
        dc.DrawText(text, new Point(face.X + (6 * zoom), face.Y + Math.Max(0, (face.Height - text.Height) / 2)));
    }

    private static Color Darker(Color c, double by) => Color.FromRgb((byte)(c.R * by), (byte)(c.G * by), (byte)(c.B * by));

    /// <summary>Between whole pixels, so that the lines of a chart are sharp.</summary>
    public Rect OnPixels(Rect r) => onPaper ? r : new Rect(new Point(m.Snap(r.Left), m.Snap(r.Top)), new Point(m.Snap(r.Right), m.Snap(r.Bottom)));

    /// <summary>Where the picture of a chart is, and the buttons under it; on paper there are none.</summary>
    /// <param name="r">The place of all of it.</param>
    public (Rect Chart, IReadOnlyList<LeverBox> Boxes) RoomOf(ChartInfo chart, Rect r) => onPaper ? (OnPixels(r), []) : LeverBar.Split(chart, OnPixels(r), zoom, painter.Texts.PixelsPerDip);

    public Rect PictureRect(Drawing d, Pane p)
    {
        const double Emu = 9525;
        var start = TrueRect(Area.Of(d.From.Row, d.From.Col), p);
        double dx = d.FromOffset.X / Emu * zoom, dy = d.FromOffset.Y / Emu * zoom;
        // Within a cell a picture cannot begin beyond the cell's end (a narrowed column takes it along).
        var x = start.Left + (d.IsAbsolute ? dx : Math.Min(start.Width, dx));
        var y = start.Top + (d.IsAbsolute ? dy : Math.Min(start.Height, dy));
        if (d.To is { } to)
        {
            var end = TrueRect(Area.Of(to.Row, to.Col), p);
            return new Rect(x, y, Math.Max(0, end.Left + Math.Min(end.Width, d.ToOffset.X / Emu * zoom) - x), Math.Max(0, end.Top + Math.Min(end.Height, d.ToOffset.Y / Emu * zoom) - y));
        }
        return new Rect(x, y, Math.Max(0, d.Size.X / Emu * zoom), Math.Max(0, d.Size.Y / Emu * zoom));
    }
}
