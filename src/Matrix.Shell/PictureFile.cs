// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Matrix.Shell;

/// <summary>A picture ready to be put into a document: a PNG or JPEG file the right way up, and its natural size in units of 1/96 inch.</summary>
public sealed record PictureFile(byte[] Bytes, Size Size)
{
    public const int MaxLength = 50 << 20;

    private const int MaxPixels = 100_000_000;

    public static readonly string[] Endings = [".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff"];

    public static bool HasEnding(string path) => Endings.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    /// <summary>Null when it is not a picture, is damaged or too large.</summary>
    public static PictureFile? Read(byte[] bytes)
    {
        if (bytes.Length is 0 or > MaxLength)
        {
            return null;
        }
        try
        {
            var decoder = BitmapDecoder.Create(new MemoryStream(bytes), BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
            BitmapSource image = decoder.Frames[0];
            if ((long)image.PixelWidth * image.PixelHeight is < 1 or > MaxPixels)
            {
                return null;
            }
            var turn = Turn(decoder.Frames[0].Metadata as BitmapMetadata);
            var isJpeg = decoder is JpegBitmapDecoder;
            if (turn != System.Windows.Media.Matrix.Identity || !isJpeg && decoder is not PngBitmapDecoder)
            {
                // Phones store a photo lying and only note which side is up; other programs would show it lying.
                image = turn == System.Windows.Media.Matrix.Identity ? image : new TransformedBitmap(image, new MatrixTransform(turn));
                BitmapEncoder encoder = isJpeg ? new JpegBitmapEncoder { QualityLevel = 92 } : new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(image));
                using var file = new MemoryStream();
                encoder.Save(file);
                bytes = file.ToArray();
            }
            else
            {
                // Only what can be drawn is let in.
                image.CopyPixels(new Int32Rect(0, 0, 1, 1), new byte[16], 16, 0);
            }
            static double Natural(int pixels, double dpi) => pixels * 96 / (dpi is >= 30 and <= 2400 ? dpi : 96);
            return new PictureFile(bytes, new Size(Natural(image.PixelWidth, image.DpiX), Natural(image.PixelHeight, image.DpiY)));
        }
        catch (Exception e) when (e is NotSupportedException or FileFormatException or ArgumentException or InvalidOperationException or IOException or COMException or OverflowException or OutOfMemoryException)
        {
            return null;
        }
    }

    private static System.Windows.Media.Matrix Turn(BitmapMetadata? about)
    {
        try
        {
            var way = about?.GetQuery("/app1/ifd/{ushort=274}") is ushort w ? w : 1;
            var m = System.Windows.Media.Matrix.Identity;
            if (way is 2 or 4 or 5 or 7)
            {
                m.Scale(-1, 1);
            }
            m.Rotate(way switch { 3 or 4 => 180, 5 or 8 => 270, 6 or 7 => 90, _ => 0 });
            return m;
        }
        catch (Exception e) when (e is NotSupportedException or InvalidOperationException or ArgumentException or COMException)
        {
            return System.Windows.Media.Matrix.Identity;
        }
    }
}
