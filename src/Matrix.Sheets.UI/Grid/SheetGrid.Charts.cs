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
    private (int Index, int Series, int Point, bool OnButton, int Lever)? _pointed;

    /// <summary>Where that chart lies: it may be seen on two pages, or in both parts of the window.</summary>
    private Rect _pointedAt;

    private Rect? PointedRect(PictureInfo info) => Panes().Select(p => _drawer.PictureRect(info.Drawing, p)).Any(r => r == _pointedAt) ? _pointedAt : RectOf(info);

    /// <summary>The mouse is on none of the buttons of a chart.</summary>
    private const int NoLever = int.MinValue;

    /// <summary>The value under the mouse in words; empty when there is none.</summary>
    internal string PointedValue => _pointed is { Series: >= 0 } p && ChartWithIndex(p.Index) is { Chart: { } chart } info && PictureOf(info)?.Hits.FirstOrDefault(h => h.Series == p.Series && h.Point == p.Point) is { } hit ? chart.Say(hit) : "";

    private PictureInfo? ChartWithIndex(int index) => _vm!.PicturesOf(Sheet).FirstOrDefault(p => p.Drawing.Index == index && p.Chart is not null);

    /// <summary>A visible chart as it is laid out on the sheet.</summary>
    internal ChartPicture? PictureOf(PictureInfo info) => RectOf(info) is { } r ? Painter.Charts.PictureOf(info.Chart!, _drawer.RoomOf(info.Chart!, r).Chart.Size, CellZoom, Metrics.Pixel) : null;

    /// <summary>The buttons under a chart of a pivot table, where they are on this element; none when the chart cannot be seen, or is too small for them.</summary>
    internal IReadOnlyList<LeverBox> LeversOf(PictureInfo info) => info.Chart is { } chart && RectOf(info) is { } r ? _drawer.RoomOf(chart, r).Boxes : [];

    private (PictureInfo Picture, LeverBox Box)? LeverAt(Point p) => _editor.Session is null && PictureAt(p) is { Picture: { Chart: { } chart } info, Rect: var r } && _drawer.RoomOf(chart, r).Boxes.FirstOrDefault(b => b.Place.Contains(p)) is { } box ? (info, box) : null;

    /// <summary>A press on a button of a chart; false when it is not on one.</summary>
    private bool PressLever(Point p)
    {
        if (LeverAt(p) is not var (info, box))
        {
            return false;
        }
        _vm!.OpenLever(info, box.Index);
        return true;
    }

    private void PointAtChart(Point? at)
    {
        (int, int, int, bool, int)? now = null;
        if (at is { } p && _editor.Session is null && PictureAt(p) is { Picture: { Chart: { } chart } info, Rect: var r })
        {
            var onButton = ZoomButtonAt(p) is not null;
            var (place, boxes) = _drawer.RoomOf(chart, r);
            var lever = onButton ? null : boxes.FirstOrDefault(b => b.Place.Contains(p));
            var hit = onButton || lever is not null || place.Width < 4 || place.Height < 4 ? null : Painter.Charts.PictureOf(chart, place.Size, CellZoom, Metrics.Pixel).HitAt(p.X - place.X, p.Y - place.Y, 12);
            _pointedAt = r;
            now = (info.Drawing.Index, hit?.Series ?? -1, hit?.Point ?? -1, onButton, lever?.Index ?? NoLever);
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
        var size = Math.Clamp(34 * CellZoom, 32, 56);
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

    /// <summary>The button of a chart under the mouse stands out.</summary>
    private void DrawPointedLever(DrawingContext dc)
    {
        if (_drag is null && _pointed is { Lever: not NoLever } p && ChartWithIndex(p.Index) is { } info && PointedRect(info) is { } r && _drawer.RoomOf(info.Chart!, r).Boxes.FirstOrDefault(b => b.Index == p.Lever) is { } box)
        {
            LeverBar.Draw(dc, box, true, Painter.Texts.PixelsPerDip);
        }
    }

    private void DrawPointedValue(DrawingContext dc)
    {
        if (_drag is null && _editor.Session is null && _pointed is { Series: >= 0 } p && ChartWithIndex(p.Index) is { } info && PointedRect(info) is { } r && PictureOf(info) is { } picture
            && picture.Hits.FirstOrDefault(h => h.Series == p.Series && h.Point == p.Point) is { } hit)
        {
            ChartTip.Draw(dc, info.Chart!, picture, hit, _drawer.RoomOf(info.Chart!, r).Chart, new Rect(_rowHead, _colHead, Math.Max(0, RenderSize.Width - _rowHead), Math.Max(0, RenderSize.Height - _colHead)), 1, Painter.Texts.PixelsPerDip);
        }
    }
}
