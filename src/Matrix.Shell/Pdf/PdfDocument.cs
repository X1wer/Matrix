// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Matrix.Shell.Pdf;

/// <summary>
/// Writes pages into a PDF file as they are drawn for the preview and the printer: texts stay texts, lines stay lines, and photographs go
/// in as they are. There is nothing about the user or the computer in the file.
/// </summary>
public sealed class PdfDocument
{
    /// <summary>Units of WPF to points.</summary>
    internal const double Point = 0.75;

    private readonly PdfFile _file;
    private readonly string _title;
    private readonly string _language;
    private readonly int _pages;
    private readonly List<int> _kids = [];
    private readonly List<(string Name, int Page)> _marks = [];
    private readonly Dictionary<GlyphTypeface, PdfFont?> _fonts = [];
    private readonly Dictionary<ImageSource, (string Name, int Id)> _images = [];
    private readonly Dictionary<(int, int), (string Name, int Id)> _states = [];

    /// <param name="to">Where the file goes; it is only written, never read.</param>
    /// <param name="title">What the document is called.</param>
    /// <param name="language">The language of its texts, such as "hu-HU".</param>
    public PdfDocument(Stream to, string title, string language)
    {
        _file = new PdfFile(to);
        (_title, _language) = (title, language);
        _pages = _file.Reserve();
    }

    public int PageCount => _kids.Count;

    internal PdfFile File => _file;

    /// <summary>Adds a page.</summary>
    /// <param name="drawn">What is on it.</param>
    /// <param name="size">Its size.</param>
    /// <param name="mark">What the list at the side of the reader calls it; null when it is not in it.</param>
    /// <param name="links">Places that lead to an address on the web; only such addresses, or those for mail, are taken.</param>
    public void Add(Visual drawn, Size size, string? mark = null, IEnumerable<(Rect At, string Address)>? links = null)
    {
        var canvas = new PdfCanvas(this);
        canvas.Draw(VisualTreeHelper.GetDrawing(drawn));
        double w = size.Width * Point, h = size.Height * Point;
        // What is drawn counts from the top, a page of the file from the bottom.
        var content = _file.AddData("", Encoding.Latin1.GetBytes($"{PdfFile.N(Point)} 0 0 -{PdfFile.N(Point)} 0 {PdfFile.N(h)} cm\n{canvas.Content}"));
        var annotations = new StringBuilder();
        foreach (var (at, address) in links ?? [])
        {
            if (Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" or "mailto")
            {
                annotations.Append($"<< /Type /Annot /Subtype /Link /F 4 /Border [0 0 0] /Rect [{PdfFile.N(at.Left * Point)} {PdfFile.N(h - (at.Bottom * Point))} {PdfFile.N(at.Right * Point)} {PdfFile.N(h - (at.Top * Point))}] /A << /S /URI /URI {PdfFile.Plain(uri.AbsoluteUri)} >> >>\n");
            }
        }
        var page = _file.Add($"<< /Type /Page /Parent {_pages} 0 R /MediaBox [0 0 {PdfFile.N(w)} {PdfFile.N(h)}] /Resources << {canvas.Resources} >> /Contents {content} 0 R{(annotations.Length > 0 ? $" /Annots [{annotations}]" : "")} >>");
        _kids.Add(page);
        if (mark is not null)
        {
            _marks.Add((mark, page));
        }
    }

    /// <summary>Writes what all pages have in common; without it the file cannot be read.</summary>
    public void Finish()
    {
        var number = 0;
        foreach (var font in _fonts.Values.OfType<PdfFont>())
        {
            font.Write(_file, number++);
        }
        _file.Write(_pages, $"<< /Type /Pages /Count {_kids.Count} /Kids [{string.Join(' ', _kids.Select(k => $"{k} 0 R"))}] >>");
        var outline = "";
        if (_marks.Count > 1)
        {
            var all = _file.Reserve();
            var ids = _marks.Select(_ => _file.Reserve()).ToList();
            for (var i = 0; i < ids.Count; i++)
            {
                _file.Write(ids[i], $"<< /Title {PdfFile.Text(_marks[i].Name)} /Parent {all} 0 R /Dest [{_marks[i].Page} 0 R /Fit]{(i > 0 ? $" /Prev {ids[i - 1]} 0 R" : "")}{(i + 1 < ids.Count ? $" /Next {ids[i + 1]} 0 R" : "")} >>");
            }
            _file.Write(all, $"<< /Type /Outlines /First {ids[0]} 0 R /Last {ids[^1]} 0 R /Count {ids.Count} >>");
            outline = $" /Outlines {all} 0 R /PageMode /UseOutlines";
        }
        var root = _file.Add($"<< /Type /Catalog /Pages {_pages} 0 R /Lang {PdfFile.Plain(_language)} /ViewerPreferences << /DisplayDocTitle true >>{outline} >>");
        var now = DateTimeOffset.Now;
        var zone = now.Offset.ToString((now.Offset < TimeSpan.Zero ? "'-'" : "'+'") + "hh\\'mm\\'", CultureInfo.InvariantCulture);
        var info = _file.Add($"<< /Title {PdfFile.Text(_title)} /Producer {PdfFile.Text("Mátrix")} /CreationDate (D:{now.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture)}{zone}) >>");
        _file.End(root, info);
    }

    // ---- What pages share ----

    /// <summary>The font as it stands in the file; null when it cannot, or must not, be taken along.</summary>
    internal PdfFont? FontOf(GlyphTypeface face)
    {
        if (!_fonts.TryGetValue(face, out var font))
        {
            _fonts[face] = font = PdfFont.Fits(face) ? new PdfFont(face, _file.Reserve(), "F" + _fonts.Count.ToString(CultureInfo.InvariantCulture)) : null;
        }
        return font;
    }

    /// <summary>How much of what lies below shines through, in thousandths.</summary>
    internal (string Name, int Id) StateOf(double fill, double line)
    {
        var key = ((int)Math.Round(Math.Clamp(fill, 0, 1) * 1000), (int)Math.Round(Math.Clamp(line, 0, 1) * 1000));
        if (!_states.TryGetValue(key, out var state))
        {
            _states[key] = state = ("G" + _states.Count.ToString(CultureInfo.InvariantCulture), _file.Add($"<< /Type /ExtGState /ca {PdfFile.N(key.Item1 / 1000.0)} /CA {PdfFile.N(key.Item2 / 1000.0)} >>"));
        }
        return state;
    }

    internal (string Name, int Id)? ImageOf(ImageSource source)
    {
        if (!_images.TryGetValue(source, out var image))
        {
            if (source is not BitmapSource bitmap || Write(bitmap) is not { } id)
            {
                return null;
            }
            _images[source] = image = ("I" + _images.Count.ToString(CultureInfo.InvariantCulture), id);
        }
        return image;
    }

    private int? Write(BitmapSource bitmap)
    {
        if (bitmap is BitmapImage { StreamSource: MemoryStream kept } && Jpeg.Read(kept.ToArray()) is { } about)
        {
            return _file.AddData($"/Type /XObject /Subtype /Image /Width {about.Width} /Height {about.Height} /ColorSpace /Device{(about.Colors == 1 ? "Gray" : "RGB")} /BitsPerComponent 8 /Interpolate true /Filter /DCTDecode", about.Bare, pack: false);
        }
        return Write(bitmap, new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0));
    }

    private int? Write(BitmapSource bitmap, BitmapSource plain)
    {
        int w = bitmap.PixelWidth, h = bitmap.PixelHeight;
        if (w <= 0 || h <= 0 || (long)w * h > 200_000_000)
        {
            return null;
        }
        var colors = new byte[w * h * 3];
        var through = new byte[w * h];
        var line = new byte[w * 4];
        var isSolid = true;
        for (var y = 0; y < h; y++)
        {
            plain.CopyPixels(new Int32Rect(0, y, w, 1), line, line.Length, 0);
            for (int x = 0, at = y * w; x < w; x++, at++)
            {
                (colors[at * 3], colors[(at * 3) + 1], colors[(at * 3) + 2], through[at]) = (line[(x * 4) + 2], line[(x * 4) + 1], line[x * 4], line[(x * 4) + 3]);
                isSolid &= through[at] == 255;
            }
        }
        var mask = isSolid ? "" : $" /SMask {_file.AddData($"/Type /XObject /Subtype /Image /Width {w} /Height {h} /ColorSpace /DeviceGray /BitsPerComponent 8 /Interpolate true", through)} 0 R";
        return _file.AddData($"/Type /XObject /Subtype /Image /Width {w} /Height {h} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Interpolate true{mask}", colors);
    }
}

/// <summary>What has to be known of a photograph to take it along as it is.</summary>
internal static class Jpeg
{
    /// <summary>
    /// Null when it is something else, or of a kind that readers show in different ways. "Bare" is the photograph without what cameras write
    /// into it, such as where and when it was taken.
    /// </summary>
    public static (int Width, int Height, int Colors, byte[] Bare)? Read(byte[] file)
    {
        if (file.Length < 4 || file[0] != 0xFF || file[1] != 0xD8)
        {
            return null;
        }
        using var bare = new MemoryStream(file.Length);
        bare.Write(file, 0, 2);
        (int Width, int Height, int Colors)? size = null;
        var hasBegun = false;
        for (var i = 2; i + 4 <= file.Length || hasBegun && i + 2 <= file.Length;)
        {
            if (file[i] != 0xFF)
            {
                return null;
            }
            var mark = file[i + 1];
            if (mark == 0xFF)
            {
                i++;
                continue;
            }
            if (mark == 0xD9 && hasBegun)
            {
                // The end. Telephones hang a whole video on it, or the picture of a second camera, with all that is written into that: none of it belongs to the photograph.
                break;
            }
            if (i + 4 > file.Length)
            {
                break;
            }
            var length = 2 + (mark is 0x01 or (>= 0xD0 and <= 0xD7) ? 0 : (file[i + 2] << 8) | file[i + 3]);
            if (length < 2 || i + length > file.Length || mark == 0xD9)
            {
                return null;
            }
            // Those of the size are C0 to CF without the three that mean something else.
            if (mark is 0xC0 or 0xC1 or 0xC2 && length >= 10)
            {
                var (h, w, n, bits) = ((file[i + 5] << 8) | file[i + 6], (file[i + 7] << 8) | file[i + 8], file[i + 9], file[i + 4]);
                if (bits != 8 || w == 0 || h == 0 || n is not (1 or 3))
                {
                    return null;
                }
                size = (w, h, n);
            }
            else if (mark is >= 0xC3 and <= 0xCF and not (0xC4 or 0xC8 or 0xCC))
            {
                return null;
            }
            // Only what says how the colours are to be read stays: the first, the third and the fifteenth of the extras.
            if (mark is not (0xE1 or (>= 0xE3 and <= 0xED) or 0xEF or 0xFE))
            {
                bare.Write(file, i, length);
            }
            i += length;
            if (mark == 0xDA)
            {
                // The picture itself, up to the next sign that means something: a photograph may come in several goes, with tables between them.
                (hasBegun, var from) = (true, i);
                while (i + 1 < file.Length && (file[i] != 0xFF || file[i + 1] is 0x00 or 0xFF or (>= 0xD0 and <= 0xD7)))
                {
                    i++;
                }
                i = i + 1 < file.Length ? i : file.Length;
                bare.Write(file, from, i - from);
            }
        }
        if (!hasBegun || size is not { } s)
        {
            return null;
        }
        bare.Write([0xFF, 0xD9]);
        return (s.Width, s.Height, s.Colors, bare.ToArray());
    }
}
