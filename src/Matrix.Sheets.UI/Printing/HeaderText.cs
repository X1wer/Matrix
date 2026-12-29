// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.UI.Printing;

/// <summary>Draws headers and footers; what stands in them reads <see cref="HeaderCode"/>.</summary>
public static class HeaderText
{
    public sealed record Run(string Text, string Font, double Size, bool Bold, bool Italic, bool Underline, bool Strike)
    {
        public Color Color { get; init; } = Colors.Black;

        /// <summary>A picture stands here; it is drawn apart from the words.</summary>
        public bool IsPicture { get; init; }
    }

    /// <summary>What the signs stand for, and the font of what has none of its own: that of the workbook.</summary>
    public sealed record Values(int Page, int Pages, DateTime Now, string Sheet, string File, string Folder, CultureInfo Culture)
    {
        public string Font { get; init; } = "Calibri";

        public double Size { get; init; } = 11;

        /// <summary>For the colours of the theme.</summary>
        public Palette? Colors { get; init; }
    }

    /// <summary>The left, middle and right part.</summary>
    public static IReadOnlyList<Run>[] Parse(string code, Values v) => [.. HeaderCode.Split(code).Select(part => HeaderCode.Read(part).Select(p => RunOf(p, v)).Where(r => r.Text.Length > 0 || r.IsPicture).ToList())];

    private static Run RunOf(HeaderPiece p, Values v)
    {
        var text = p.Field switch
        {
            HeaderField.Text => p.Text,
            HeaderField.Page => (v.Page + p.Add).ToString(CultureInfo.InvariantCulture),
            HeaderField.Pages => (v.Pages + p.Add).ToString(CultureInfo.InvariantCulture),
            HeaderField.Date => v.Now.ToString("d", v.Culture),
            HeaderField.Time => v.Now.ToString("t", v.Culture),
            HeaderField.Sheet => v.Sheet,
            HeaderField.File => v.File,
            HeaderField.Folder => v.Folder,
            _ => "",
        };
        var look = p.Look;
        // Raised and lowered letters are smaller; their line stays the same.
        return new Run(text, look.Font ?? v.Font, (look.Size > 0 ? look.Size : v.Size) * (look.Raised != 0 ? 0.66 : 1), look.Bold, look.Italic, look.Underline || look.DoubleUnderline, look.Strike)
        {
            Color = ColorOf(look.Color, v.Colors), IsPicture = p.Field == HeaderField.Picture,
        };
    }

    /// <summary>"FF0000", or "04+040": the fifth colour of the theme, 40% lighter.</summary>
    private static Color ColorOf(string? code, Palette? colors)
    {
        if (code is not { Length: 6 })
        {
            return Colors.Black;
        }
        if (code[2] is '+' or '-')
        {
            return colors is not null && int.TryParse(code.AsSpan(0, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var theme) && int.TryParse(code.AsSpan(3), NumberStyles.None, CultureInfo.InvariantCulture, out var tint)
                && colors.Read(new System.Xml.Linq.XElement("color", new System.Xml.Linq.XAttribute("theme", theme), new System.Xml.Linq.XAttribute("tint", (code[2] == '-' ? -tint : tint) / 100.0))) is { } c ? Grid.CellPainter.ToColor(c) : Colors.Black;
        }
        return int.TryParse(code, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var rgb) ? Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb) : Colors.Black;
    }

    /// <param name="dc">Where to draw.</param>
    /// <param name="parts">The left, middle and right part.</param>
    /// <param name="left">The left edge.</param>
    /// <param name="width">From there to the right edge.</param>
    /// <param name="y">The top of a header, the bottom of a footer.</param>
    /// <param name="fromBottom">It is a footer.</param>
    /// <param name="scale">How much smaller everything becomes.</param>
    /// <param name="pictures">The picture of each part; null where there is none.</param>
    /// <param name="ink">For what has no colour of its own; null for black.</param>
    public static void Draw(DrawingContext dc, IReadOnlyList<Run>[] parts, double left, double width, double y, bool fromBottom, double scale, (ImageSource Image, Size Size)?[]? pictures = null, Brush? ink = null)
    {
        for (var i = 0; i < 3; i++)
        {
            double At(double wide) => i switch { 0 => left, 1 => left + ((width - wide) / 2), _ => left + width - wide };
            // Pictures lie under the words.
            if (pictures?[i] is { } picture && parts[i].Any(r => r.IsPicture))
            {
                var size = new Size(picture.Size.Width * scale, picture.Size.Height * scale);
                dc.DrawImage(picture.Image, new Rect(new Point(At(size.Width), fromBottom ? y - size.Height : y), size));
            }
            var words = parts[i].Where(r => !r.IsPicture).ToList();
            if (words.Count == 0)
            {
                continue;
            }
            var ft = new FormattedText(string.Concat(words.Select(r => r.Text)), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(FontNames.Family(words[0].Font), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), Math.Max(1, words[0].Size * 96 / 72 * scale), ink ?? Brushes.Black, 1)
            {
                MaxTextWidth = Math.Max(10, width), TextAlignment = i switch { 0 => TextAlignment.Left, 1 => TextAlignment.Center, _ => TextAlignment.Right },
            };
            var at = 0;
            foreach (var r in words)
            {
                ft.SetFontFamily(FontNames.Source(r.Font), at, r.Text.Length);
                ft.SetFontSize(Math.Max(1, r.Size * 96 / 72 * scale), at, r.Text.Length);
                ft.SetFontWeight(r.Bold ? FontWeights.Bold : FontWeights.Normal, at, r.Text.Length);
                ft.SetFontStyle(r.Italic ? FontStyles.Italic : FontStyles.Normal, at, r.Text.Length);
                if (r.Color != Colors.Black)
                {
                    ft.SetForegroundBrush(new SolidColorBrush(r.Color), at, r.Text.Length);
                }
                if (r.Underline || r.Strike)
                {
                    ft.SetTextDecorations([.. r.Underline ? TextDecorations.Underline : [], .. r.Strike ? TextDecorations.Strikethrough : []], at, r.Text.Length);
                }
                at += r.Text.Length;
            }
            dc.DrawText(ft, new Point(left, fromBottom ? y - ft.Height : y));
        }
    }
}
