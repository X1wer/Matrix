// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Media;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI.Panels;

namespace Matrix.Sheets.UI.Grid;

/// <summary>Arrows from the cells a formula reads to its own, and on to those that read it.</summary>
public sealed partial class SheetGrid
{
    private void DrawTraces(DrawingContext dc)
    {
        if (_vm!.Panel is not ITraces traces || traces.MarksOn(Sheet) is not { Count: > 0 } marks || _editor.Session is not null)
        {
            return;
        }
        var panes = Panes().ToList();
        if (panes.Count == 0)
        {
            return;
        }
        var (source, user) = (Appearance.Brush("MxAccentBrush"), Appearance.Brush("MxCautionBrush"));
        foreach (var p in panes)
        {
            dc.PushClip(new RectangleGeometry(p.Clip));
            foreach (var m in marks)
            {
                var r = _drawer.RectIn(p, m.Area);
                if (r.IntersectsWith(p.Clip))
                {
                    if (m.IsSource)
                    {
                        dc.DrawRectangle(new SolidColorBrush(Appearance.ColorOf("MxAccentBrush")) { Opacity = 0.12 }, null, r);
                    }
                    Outline(dc, r, m.IsSource ? source : user, 2.5, Metrics.Pixel);
                }
            }
            dc.Pop();
        }
        if (traces is not TracePanel { Middle: var (sheet, at) } || sheet != Sheet)
        {
            return;
        }
        // An arrow may begin among the frozen rows and end in what is scrolled: they are drawn over all of it.
        dc.PushClip(new RectangleGeometry(new Rect(new Point(_rowHead, _colHead), new Point(Math.Max(_rowHead, RenderSize.Width), Math.Max(_colHead, RenderSize.Height)))));
        var own = Seen(panes, sheet.MergeAt(at.Row, at.Col) ?? Area.Of(at.Row, at.Col));
        foreach (var m in marks)
        {
            var other = Seen(panes, m.Area);
            Arrow(dc, m.IsSource ? other : own, m.IsSource ? own : other, m.IsSource ? source : user);
        }
        dc.Pop();
    }

    /// <summary>What can be seen of the cells; where nothing can, a place just outside in their direction.</summary>
    private Rect Seen(List<Pane> panes, Area area)
    {
        foreach (var p in panes)
        {
            if (Rect.Intersect(_drawer.RectIn(p, area), p.Clip) is { IsEmpty: false, Width: > 1, Height: > 1 } r)
            {
                return r;
            }
        }
        return _drawer.RectIn(panes[^1], area);
    }

    /// <summary>From the middle of one place to the edge of the other, so that what is written there can be read.</summary>
    private static void Arrow(DrawingContext dc, Rect from, Rect to, Brush brush)
    {
        Point start = Middle(from), end = Middle(to);
        var way = end - start;
        if (way.Length < 6)
        {
            return;
        }
        // How much of the way lies within the cell it leads to.
        var side = way.X > 0 ? end.X - to.Left : to.Right - end.X;
        var share = Math.Min(way.X == 0 ? 1 : side / Math.Abs(way.X), way.Y == 0 ? 1 : to.Height / 2 / Math.Abs(way.Y));
        end -= way * Math.Clamp(share, 0, 0.9);
        way = end - start;
        var length = way.Length;
        way.Normalize();
        var head = Math.Min(13, length * 0.6);
        var across = new Vector(-way.Y, way.X) * head * 0.45;
        var back = end - (way * head);
        dc.DrawLine(new Pen(brush, 2.5), start, back);
        dc.DrawEllipse(brush, null, start, 4.5, 4.5);
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(end, true, true);
            c.LineTo(back + across, true, false);
            c.LineTo(back - across, true, false);
        }
        dc.DrawGeometry(brush, null, g);
    }

    /// <summary>Numbers stand at the right of their cells: there the arrows would lie on their digits.</summary>
    private static Point Middle(Rect r) => new(r.Left + Math.Min(r.Width / 2, 14), r.Top + (r.Height / 2));
}
