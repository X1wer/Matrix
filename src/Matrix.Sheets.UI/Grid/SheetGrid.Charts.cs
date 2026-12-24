// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Matrix.Sheets.Charts;
using Matrix.Sheets.UI.Charts;

namespace Matrix.Sheets.UI.Grid;

/// <summary>Charts on the sheet: the button that enlarges one, and the exact value under the mouse.</summary>
public sealed partial class SheetGrid
{
    /// <summary>The chart under the mouse, the value in it, and whether the mouse is on its button.</summary>
    private (int Index, int Series, int Point, bool OnButton)? _pointed;

    /// <summary>The value under the mouse in words; empty when there is none.</summary>
    internal string PointedValue => _pointed is { Series: >= 0 } p && ChartWithIndex(p.Index) is { Chart: { } chart } info && PictureOf(info)?.Hits.FirstOrDefault(h => h.Series == p.Series && h.Point == p.Point) is { } hit ? chart.Say(hit) : "";

    private PictureInfo? ChartWithIndex(int index) => _vm!.PicturesOf(Sheet).FirstOrDefault(p => p.Drawing.Index == index && p.Chart is not null);

    /// <summary>A visible chart as it is laid out on the sheet.</summary>
    internal ChartPicture? PictureOf(PictureInfo info) => RectOf(info) is { } r ? Painter.Charts.PictureOf(info.Chart!, _drawer.OnPixels(r).Size, Place.Zoom, Metrics.Pixel) : null;

    private void PointAtChart(Point? at)
    {
        (int, int, int, bool)? now = null;
        if (at is { } p && _editor.Session is null && PictureAt(p) is { Picture: { Chart: { } chart } info, Rect: var r })
        {
            var onButton = ZoomButtonAt(p) is not null;
            var place = _drawer.OnPixels(r);
            var hit = onButton || place.Width < 4 || place.Height < 4 ? null : Painter.Charts.PictureOf(chart, place.Size, Place.Zoom, Metrics.Pixel).HitAt(p.X - place.X, p.Y - place.Y, 12);
            now = (info.Drawing.Index, hit?.Series ?? -1, hit?.Point ?? -1, onButton);
        }
        if (now != _pointed)
        {
            _pointed = now;
            RedrawOverlay();
        }
    }

    // ---- The button ----

    /// <summary>The button on a chart that enlarges it: at the upper right corner of what is seen of the chart. Null where there is no room for it.</summary>
    private Rect? ZoomButton(PictureInfo picture, Pane p)
    {
        var size = Math.Clamp(34 * Place.Zoom, 32, 56);
        // The handle for sizing at the corner stays free.
        const double Inset = HandleSize + 3;
        return picture.Chart is not null && Rect.Intersect(_drawer.PictureRect(picture.Drawing, p), p.Clip) is { IsEmpty: false } seen && seen.Width >= (2 * size) + Inset && seen.Height >= size + (2 * Inset)
            ? new Rect(Metrics.Snap(seen.Right - Inset - size), Metrics.Snap(seen.Top + Inset), size, size)
            : null;
    }

    /// <summary>The visible button of a chart; null when there is none.</summary>
    internal Rect? ZoomButtonOf(PictureInfo picture) => Panes().Select(p => ZoomButton(picture, p)).FirstOrDefault(r => r is not null);

    private PictureInfo? ZoomButtonAt(Point at) => _editor.Session is null && PictureAt(at) is { Picture: { Chart: not null } info } && Panes().Any(p => p.Clip.Contains(at) && ZoomButton(info, p) is { } r && r.Contains(at)) ? info : null;

    private void DrawZoomButtons(DrawingContext dc, Pane p)
    {
        if (_editor.Session is not null || _drag is not null)
        {
            return;
        }
        var pointed = _pointed is { } at ? ChartWithIndex(at.Index) : null;
        var chosen = _vm!.ChosenPicture;
        foreach (var info in new[] { pointed, chosen?.Drawing.Index == pointed?.Drawing.Index ? null : chosen })
        {
            if (info is null || ZoomButton(info, p) is not { } r)
            {
                continue;
            }
            var on = info == pointed && _pointed is { OnButton: true };
            var text = Appearance.Brush("MxOnAccentBrush");
            FormattedText Make(string what, FontFamily font, double size) => new(what, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(font, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), size, text, Painter.Texts.PixelsPerDip);
            var sign = Make(char.ConvertFromUtf32(0xE8A3), new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), r.Width * 0.56);
            // Under the mouse it says what it does.
            var word = on ? Make(Loc.Get("Chart_Enlarge"), new FontFamily("Segoe UI"), Math.Max(16, r.Height * 0.45)) : null;
            var all = r;
            if (word is not null && r.Left - word.Width - 16 > p.Clip.Left)
            {
                all = new Rect(r.Left - word.Width - 12, r.Top, r.Width + word.Width + 12, r.Height);
            }
            dc.DrawRoundedRectangle(Appearance.Brush(on ? "MxAccentHoverBrush" : "MxAccentBrush"), new Pen(Appearance.Brush("MxSheetBrush"), 2), all, 7, 7);
            dc.DrawText(sign, new Point(r.Left + ((r.Width - sign.Width) / 2), r.Top + ((r.Height - sign.Height) / 2)));
            if (word is not null && all != r)
            {
                dc.DrawText(word, new Point(all.Left + 12, r.Top + ((r.Height - word.Height) / 2)));
            }
        }
    }

    private void DrawPointedValue(DrawingContext dc)
    {
        if (_drag is null && _editor.Session is null && _pointed is { Series: >= 0 } p && ChartWithIndex(p.Index) is { } info && RectOf(info) is { } r && PictureOf(info) is { } picture
            && picture.Hits.FirstOrDefault(h => h.Series == p.Series && h.Point == p.Point) is { } hit)
        {
            ChartTip.Draw(dc, info.Chart!, picture, hit, _drawer.OnPixels(r), new Rect(_rowHead, _colHead, Math.Max(0, RenderSize.Width - _rowHead), Math.Max(0, RenderSize.Height - _colHead)), 1, Painter.Texts.PixelsPerDip);
        }
    }
}
