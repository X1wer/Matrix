// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.UI.Grid;

/// <summary>The lines and buttons of groups, left of the row numbers and above the letters of the columns.</summary>
public sealed partial class SheetGrid
{
    /// <summary>The room for the groups of rows; 0 when there are none.</summary>
    private double _rowStrip;

    private double _colStrip;

    /// <summary>One level: wide enough to be hit without aiming.</summary>
    private double _levelSize;

    private void LayOutStrips()
    {
        // With large letters in a small window they must leave room for the cells.
        var room = Sheet.IsWorksheet ? RenderSize.Height * 0.25 / (Sheet.ColumnOutline.Depth + 1) : 0;
        _levelSize = Metrics.Snap(Math.Clamp(Math.Min(22 * Place.Zoom, room), 20, 44));
        // One more than there are levels: the last one is for showing everything.
        _rowStrip = Sheet.IsWorksheet && Sheet.RowOutline.Depth is > 0 and var rows ? (rows + 1) * _levelSize : 0;
        _colStrip = Sheet.IsWorksheet && Sheet.ColumnOutline.Depth is > 0 and var cols ? (cols + 1) * _levelSize : 0;
    }

    private Outline OutlineOf(bool rows) => rows ? Sheet.RowOutline : Sheet.ColumnOutline;

    /// <summary>The place of the button that folds a group up or out; null when it cannot be seen.</summary>
    internal Rect? FoldButton(OutlineGroup g) => FoldButtons(g).Cast<Rect?>().FirstOrDefault();

    /// <summary>Everywhere it is seen: in a window that is cut that may be in both parts.</summary>
    internal IEnumerable<Rect> FoldButtons(OutlineGroup g)
    {
        foreach (var s in g.Rows ? _rows : _cols)
        {
            if (s.Index == g.Summary)
            {
                var size = Math.Min(_levelSize - 2, s.Size);
                var (level, at) = (((g.Level - 1) * _levelSize) + ((_levelSize - size) / 2), s.At + ((s.Size - size) / 2));
                yield return g.Rows ? new Rect(level, at, size, size) : new Rect(at, level, size, size);
            }
        }
    }

    /// <summary>The button that shows everything down to a level.</summary>
    internal Rect LevelButton(bool rows, int level) => rows
        ? new Rect((level - 1) * _levelSize, _colStrip, _levelSize, _colHead - _colStrip)
        : new Rect(_rowStrip, (level - 1) * _levelSize, _rowHead - _rowStrip, _levelSize);

    /// <summary>What of the groups is at a point: a button for a level (group null), or a group by its button or its line.</summary>
    private (bool Rows, int Level, OutlineGroup? Group)? OutlineAt(Point p)
    {
        foreach (var rows in (bool[])[true, false])
        {
            var (across, along, strip, head) = rows ? (p.X, p.Y, _rowStrip, _colHead) : (p.Y, p.X, _colStrip, _rowHead);
            if (across < 0 || across >= strip)
            {
                continue;
            }
            var level = (int)(across / _levelSize) + 1;
            if (along < head)
            {
                return LevelButton(rows, level).Contains(p) ? (rows, level, null) : null;
            }
            var way = rows ? _down : _over;
            var index = way.Strips[way.Nearest(along)].Index;
            var groups = OutlineOf(rows).Groups.Where(g => g.Level == level).ToList();
            return groups.Find(g => g.Summary == index) is { } summed ? (rows, level, summed)
                : groups.Find(g => index >= g.First && index <= g.Last) is { } inside ? (rows, level, inside) : null;
        }
        return null;
    }

    private void PressOutline(Point p)
    {
        if (OutlineAt(p) is not { } hit)
        {
            return;
        }
        if (hit.Group is { } group)
        {
            _vm!.Fold(group, !group.IsFolded);
        }
        else
        {
            _vm!.ShowLevel(hit.Rows, hit.Level);
        }
    }

    private void DrawOutline(DrawingContext dc)
    {
        if (_rowStrip == 0 && _colStrip == 0)
        {
            return;
        }
        var pixel = Metrics.Pixel;
        var ink = Appearance.Brush("MxHeadTextBrush");
        var line = new Pen(ink, Math.Max(1, Math.Round(2 * Math.Clamp(Place.Zoom, 1, 2) / pixel)) * pixel);
        foreach (var rows in (bool[])[true, false])
        {
            var (strip, head, end) = rows ? (_rowStrip, _colHead, RenderSize.Height) : (_colStrip, _rowHead, RenderSize.Width);
            if (strip == 0)
            {
                continue;
            }
            dc.PushClip(new RectangleGeometry(rows ? new Rect(0, head, strip, Math.Max(0, end - head)) : new Rect(head, 0, Math.Max(0, end - head), strip)));
            var outline = OutlineOf(rows);
            foreach (var g in outline.Groups)
            {
                var across = ((g.Level - 0.5) * _levelSize) + (pixel / 2);
                double? from = null, to = null;
                foreach (var s in rows ? _rows : _cols)
                {
                    if (s.Index >= g.First && s.Index <= g.Last)
                    {
                        dc.DrawLine(line, rows ? new Point(across, s.At) : new Point(s.At, across), rows ? new Point(across, s.End) : new Point(s.End, across));
                        from ??= s.Index == g.First ? s.At : null;
                        to = s.Index == g.Last ? s.End : to;
                    }
                }
                // A hook at the end that is away from the button.
                if ((outline.SummaryAfter ? from + (line.Thickness / 2) : to - (line.Thickness / 2)) is { } tip)
                {
                    var hook = _levelSize * 0.3;
                    dc.DrawLine(line, rows ? new Point(across, tip) : new Point(tip, across), rows ? new Point(across + hook, tip) : new Point(tip, across + hook));
                }
            }
            foreach (var g in outline.Groups)
            {
                foreach (var r in FoldButtons(g))
                {
                    DrawSign(dc, r, g.IsFolded);
                }
            }
            dc.Pop();
            for (var level = 1; level <= outline.Depth + 1; level++)
            {
                var r = LevelButton(rows, level);
                var frame = Rect.Inflate(r, -Math.Min(2, r.Width / 6), -Math.Min(2, r.Height / 6));
                dc.DrawRoundedRectangle(Appearance.Brush("MxCardBrush"), new Pen(Appearance.Brush("MxBorderBrush"), pixel), frame, 3, 3);
                var text = new FormattedText(level.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal), Math.Max(9, Math.Min(frame.Height, frame.Width) * 0.72), Appearance.Brush("MxTextBrush"), VisualTreeHelper.GetDpi(this).PixelsPerDip);
                dc.DrawText(text, new Point(frame.Left + ((frame.Width - text.Width) / 2), frame.Top + ((frame.Height - text.Height) / 2)));
            }
        }
    }

    /// <summary>A plus or a minus in a box.</summary>
    private static void DrawSign(DrawingContext dc, Rect r, bool plus)
    {
        var box = Rect.Inflate(r, -Math.Min(1.5, r.Width / 8), -Math.Min(1.5, r.Height / 8));
        dc.DrawRoundedRectangle(Appearance.Brush(plus ? "MxAccentBrush" : "MxCardBrush"), new Pen(Appearance.Brush("MxBorderBrush"), 1), box, 3, 3);
        var pen = new Pen(Appearance.Brush(plus ? "MxOnAccentBrush" : "MxTextBrush"), Math.Max(1.5, box.Height * 0.12));
        var (x, y, arm) = (box.Left + (box.Width / 2), box.Top + (box.Height / 2), Math.Min(box.Width, box.Height) * 0.28);
        dc.DrawLine(pen, new Point(x - arm, y), new Point(x + arm, y));
        if (plus)
        {
            dc.DrawLine(pen, new Point(x, y - arm), new Point(x, y + arm));
        }
    }
}
