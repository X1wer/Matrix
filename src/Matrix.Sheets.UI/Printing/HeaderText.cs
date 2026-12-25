// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Media;

namespace Matrix.Sheets.UI.Printing;

/// <summary>Header and footer texts in Excel's notation: "&amp;L…&amp;C…&amp;R…" with signs for page numbers, dates and fonts.</summary>
public static class HeaderText
{
    public sealed record Run(string Text, string Font, double Size, bool Bold, bool Italic, bool Underline, bool Strike);

    /// <summary>What the signs stand for.</summary>
    public sealed record Values(int Page, int Pages, DateTime Now, string Sheet, string File, string Folder, CultureInfo Culture);

    /// <summary>The left, middle and right part.</summary>
    public static IReadOnlyList<Run>[] Parse(string code, Values v)
    {
        var parts = new[] { new List<Run>(), new List<Run>(), new List<Run>() };
        var part = 1;
        var (font, size) = ("Calibri", 11.0);
        bool bold = false, italic = false, underline = false, strike = false;
        var text = new StringBuilder();
        void Flush()
        {
            if (text.Length > 0)
            {
                parts[part].Add(new Run(text.ToString(), font, size, bold, italic, underline, strike));
                text.Clear();
            }
        }
        void Part(int to)
        {
            Flush();
            part = to;
            (font, size, bold, italic, underline, strike) = ("Calibri", 11, false, false, false, false);
        }
        for (var i = 0; i < code.Length; i++)
        {
            if (code[i] != '&' || i + 1 >= code.Length)
            {
                text.Append(code[i]);
                continue;
            }
            var sign = code[++i];
            switch (char.ToUpperInvariant(sign))
            {
                case 'L': Part(0); break;
                case 'C': Part(1); break;
                case 'R': Part(2); break;
                case 'P':
                    // "&P+3" counts on from three.
                    var page = v.Page;
                    if (i + 2 < code.Length && code[i + 1] is '+' or '-' && char.IsAsciiDigit(code[i + 2]))
                    {
                        var minus = code[i + 1] == '-';
                        var n = 0;
                        for (i += 2; i < code.Length && char.IsAsciiDigit(code[i]) && n < 100000; i++)
                        {
                            n = (n * 10) + (code[i] - '0');
                        }
                        i--;
                        page += minus ? -n : n;
                    }
                    text.Append(page.ToString(CultureInfo.InvariantCulture));
                    break;
                case 'N': text.Append(v.Pages.ToString(CultureInfo.InvariantCulture)); break;
                case 'D': text.Append(v.Now.ToString("d", v.Culture)); break;
                case 'T': text.Append(v.Now.ToString("t", v.Culture)); break;
                case 'A': text.Append(v.Sheet); break;
                case 'F': text.Append(v.File); break;
                case 'Z': text.Append(v.Folder); break;
                case 'B': Flush(); bold = !bold; break;
                case 'I': Flush(); italic = !italic; break;
                case 'U' or 'E': Flush(); underline = !underline; break;
                case 'S': Flush(); strike = !strike; break;
                case 'G' or 'X' or 'Y' or 'O' or 'H': break;
                case 'K':
                    // A colour: six digits, or two of the theme and a sign with three more.
                    i = Math.Min(code.Length - 1, i + 6);
                    break;
                case '"':
                    var end = code.IndexOf('"', i + 1);
                    if (end > 0)
                    {
                        Flush();
                        var f = code[(i + 1)..end].Split(',');
                        font = f[0] is "-" or "" ? font : f[0];
                        var style = f.Length > 1 ? f[1] : "";
                        bold = style.Contains("Bold", StringComparison.OrdinalIgnoreCase) || style.Contains("Félkövér", StringComparison.OrdinalIgnoreCase);
                        italic = style.Contains("Italic", StringComparison.OrdinalIgnoreCase) || style.Contains("Dőlt", StringComparison.OrdinalIgnoreCase);
                        i = end;
                    }
                    break;
                case >= '0' and <= '9':
                    Flush();
                    var s = 0;
                    for (; i < code.Length && char.IsAsciiDigit(code[i]) && s < 1000; i++)
                    {
                        s = (s * 10) + (code[i] - '0');
                    }
                    i--;
                    size = Math.Clamp(s, 1, 409);
                    break;
                case '&': text.Append('&'); break;
            }
        }
        Flush();
        return parts;
    }

    public static void Draw(DrawingContext dc, IReadOnlyList<Run>[] parts, double left, double width, double y, bool fromBottom, double scale)
    {
        for (var i = 0; i < 3; i++)
        {
            if (parts[i].Count == 0)
            {
                continue;
            }
            var ft = new FormattedText(string.Concat(parts[i].Select(r => r.Text)), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Calibri"), 11 * 96 / 72.0, Brushes.Black, 1)
            {
                MaxTextWidth = Math.Max(10, width), TextAlignment = i switch { 0 => TextAlignment.Left, 1 => TextAlignment.Center, _ => TextAlignment.Right },
            };
            var at = 0;
            foreach (var r in parts[i])
            {
                ft.SetFontFamily(FontNames.Source(r.Font), at, r.Text.Length);
                ft.SetFontSize(r.Size * 96 / 72 * scale, at, r.Text.Length);
                ft.SetFontWeight(r.Bold ? FontWeights.Bold : FontWeights.Normal, at, r.Text.Length);
                ft.SetFontStyle(r.Italic ? FontStyles.Italic : FontStyles.Normal, at, r.Text.Length);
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
