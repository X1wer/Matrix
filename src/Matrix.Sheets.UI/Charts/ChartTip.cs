// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Matrix.Sheets.Charts;
using Matrix.Sheets.UI.Grid;

namespace Matrix.Sheets.UI.Charts;

/// <summary>Marks the value pointed at in a chart, and tells exactly how much it is.</summary>
internal static class ChartTip
{
    /// <param name="dc">Where to draw.</param>
    /// <param name="chart">The chart.</param>
    /// <param name="picture">The chart as it is laid out.</param>
    /// <param name="hit">The value.</param>
    /// <param name="at">Where the picture is.</param>
    /// <param name="room">The card stays inside this.</param>
    /// <param name="size">The enlargement of the letters.</param>
    /// <param name="pixelsPerDip">For the texts.</param>
    public static void Draw(DrawingContext dc, ChartInfo chart, ChartPicture picture, ChartHit hit, Rect at, Rect room, double size, double pixelsPerDip)
    {
        var halo = new Pen(Appearance.Brush("MxSheetBrush"), 6) { LineJoin = PenLineJoin.Round };
        var line = new Pen(Appearance.Brush("MxAccentBrush"), 3) { LineJoin = PenLineJoin.Round };
        var mark = new Rect(hit.At.X - 10, hit.At.Y - 10, 20, 20);
        dc.PushClip(new RectangleGeometry(Rect.Intersect(at, room)));
        dc.PushTransform(new TranslateTransform(at.X, at.Y));
        foreach (var pen in (Pen[])[halo, line])
        {
            if (hit.Slice is { } slice)
            {
                dc.DrawGeometry(null, pen, ChartPainter.Slice(slice));
            }
            else if (hit.Box is { } b)
            {
                // The part of a bar that is beyond the axis cannot be seen.
                var seen = Rect.Intersect(new Rect(b.X, b.Y, b.W, b.H), new Rect(picture.Plot.X, picture.Plot.Y, picture.Plot.W, picture.Plot.H));
                if (!seen.IsEmpty)
                {
                    mark = seen;
                    dc.DrawRectangle(null, pen, Rect.Inflate(seen, 1.5, 1.5));
                }
            }
            else
            {
                var radius = Math.Max(8, hit.Radius);
                mark = new Rect(hit.At.X - radius - 2, hit.At.Y - radius - 2, (2 * radius) + 4, (2 * radius) + 4);
                dc.DrawEllipse(null, pen, new Point(hit.At.X, hit.At.Y), radius, radius);
            }
        }
        dc.Pop();
        dc.Pop();
        mark.Offset(at.X, at.Y);
        Card(dc, chart, hit, mark, new Point(at.X + hit.At.X, at.Y + hit.At.Y), room, size, pixelsPerDip);
    }

    /// <param name="mark">What the card must not cover.</param>
    private static void Card(DrawingContext dc, ChartInfo chart, ChartHit hit, Rect mark, Point point, Rect room, double size, double pixelsPerDip)
    {
        const double Away = 8;
        double side = 12 * size, ends = 8 * size;
        var words = ChartLayout.Words(chart.Chart, chart.Data, hit);
        var ink = Appearance.Brush("MxTextBrush");
        // What is too long ends behind a word: cut within a number it would be another one.
        FormattedText Line(string text, double height, FontWeight weight) => new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, weight, FontStretches.Normal), height * size, ink, pixelsPerDip)
        {
            MaxTextWidth = Math.Max(40, Math.Min(360 * size, room.Width - (2 * side) - 8)), MaxLineCount = 3, Trimming = TextTrimming.WordEllipsis,
        };
        var lines = new List<FormattedText>();
        if (words.Category.Length > 0)
        {
            lines.Add(Line(words.Category, 16, FontWeights.SemiBold));
        }
        var kind = chart.Data.Series[hit.Series].Group.Kind;
        if (kind != ChartKind.Stock && (chart.Data.Series.Count > 1 || chart.Data.Series[hit.Series].HasName))
        {
            lines.Add(Line(words.Series, 16, FontWeights.Normal));
        }
        if (kind is not (ChartKind.Stock or ChartKind.Box))
        {
            lines.Add(Line(kind == ChartKind.Funnel && words.Percent.Length > 0 ? words.Value : words.Percent.Length > 0 ? $"{words.Value} ({words.Percent})" : words.Value, 22, FontWeights.Bold));
            if (kind == ChartKind.Funnel && words.Percent.Length > 0)
            {
                lines.Add(Line(Loc.F("Chart_OfFirstOnly", words.Percent), 16, FontWeights.Normal));
            }
        }
        foreach (var d in words.Details)
        {
            lines.Add(Line(d.Key.Length > 0 ? Loc.F("ChartDetail_" + d.Key, d.Value) : $"{d.Name}: {d.Value}", 18, kind == ChartKind.Stock || d.Key == "Middle" ? FontWeights.SemiBold : FontWeights.Normal));
        }
        if (words.Size.Length > 0)
        {
            lines.Add(Line(Loc.F("Chart_BubbleSize", words.Size), 16, FontWeights.Normal));
        }
        double w = lines.Max(l => l.Width) + (2 * side), h = lines.Sum(l => l.Height) + (2 * ends);
        // Beside the mark and a little higher than its end; over or under it where there is no room at either side.
        var isBeside = mark.Right + Away + w <= room.Right || mark.Left - Away - w >= room.Left;
        var x = mark.Right + Away + w <= room.Right ? mark.Right + Away : isBeside ? mark.Left - Away - w : point.X - (w / 2);
        var y = isBeside ? point.Y - (h * 0.75) : mark.Top - Away - h >= room.Top ? mark.Top - Away - h : mark.Bottom + Away;
        var card = new Rect(Math.Max(room.Left + 2, Math.Min(x, room.Right - w - 2)), Math.Max(room.Top + 2, Math.Min(y, room.Bottom - h - 2)), w, h);
        dc.DrawRoundedRectangle(Appearance.Brush("MxCardBrush"), new Pen(Appearance.Brush("MxAccentBrush"), 2), card, 6, 6);
        var top = card.Top + ends;
        foreach (var l in lines)
        {
            dc.DrawText(l, new Point(card.Left + side, top));
            top += l.Height;
        }
    }
}
