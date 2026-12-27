// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Matrix.Sheets.UI.Grid;

/// <summary>A shape as a picture, for letters and other programs.</summary>
public static class ShapeImage
{
    private const double Widest = 1600;

    /// <summary>As it is on a white sheet, with everything that looks out of its box.</summary>
    public static byte[] Png(ShapeInfo shape, Size size)
    {
        var all = ShapePainter.ReachOf(shape.Part, size);
        all.Inflate(12, 12);
        all.Width = Math.Clamp(all.Width, 8, 6000);
        all.Height = Math.Clamp(all.Height, 8, 6000);
        var by = Math.Clamp(Widest / Math.Max(all.Width, all.Height), 0.25, 3);
        int width = Math.Max(1, (int)Math.Ceiling(all.Width * by)), height = Math.Max(1, (int)Math.Ceiling(all.Height * by));
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, width / by, height / by));
            new ShapePainter(new TextMaker(by, FontWeights.Normal), Colors.White, false).Draw(dc, shape, new Rect(new Point(-all.X, -all.Y), size), 1);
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
