// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Matrix.Sheets.UI.Grid;

namespace Matrix.Sheets.UI.Charts;

/// <summary>A chart as a picture, for letters and other programs.</summary>
public static class ChartImage
{
    /// <summary>Wide enough to be printed sharply across half a page, and to be read on a large screen.</summary>
    private const double Widest = 1920;

    /// <summary>As the chart is on a white sheet, whatever the program looks like at the moment.</summary>
    /// <param name="chart">The chart.</param>
    /// <param name="size">Its size on the sheet.</param>
    public static byte[] Png(ChartInfo chart, Size size)
    {
        size = new Size(Math.Clamp(size.Width, 40, 6000), Math.Clamp(size.Height, 40, 6000));
        var by = Math.Clamp(Widest / Math.Max(size.Width, size.Height), 1, 6);
        int width = (int)Math.Round(size.Width * by), height = (int)Math.Round(size.Height * by);
        var painter = new ChartPainter(new TextMaker(by, FontWeights.Normal), Colors.White, Colors.Black, false);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var all = new Rect(0, 0, width / by, height / by);
            dc.DrawRectangle(Brushes.White, null, all);
            painter.Draw(dc, chart, all, 1, 1 / by);
        }
        var bitmap = new RenderTargetBitmap(width, height, 96 * by, 96 * by, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(bitmap, PixelFormats.Bgr24, null, 0)));
        using var file = new MemoryStream();
        encoder.Save(file);
        return file.ToArray();
    }
}
