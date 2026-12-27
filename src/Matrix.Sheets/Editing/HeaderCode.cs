// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;

namespace Matrix.Sheets.Editing;

/// <summary>What a piece of a header or footer stands for.</summary>
public enum HeaderField { Text, Page, Pages, Date, Time, Sheet, File, Folder, Picture }

/// <summary>How a piece is written; null and 0 stand for the font of the workbook.</summary>
public sealed record HeaderLook(string? Font = null, double Size = 0, bool Bold = false, bool Italic = false, bool Underline = false, bool Strike = false)
{
    public static readonly HeaderLook Usual = new();

    public bool DoubleUnderline { get; init; }

    /// <summary>1 raised, -1 lowered.</summary>
    public int Raised { get; init; }

    /// <summary>"FF0000", or a colour of the theme and how much lighter or darker: "04+040".</summary>
    public string? Color { get; init; }
}

/// <param name="Field">What it stands for.</param>
/// <param name="Text">The words; empty for everything but <see cref="HeaderField.Text"/>.</param>
/// <param name="Look">How it is written.</param>
/// <param name="Add">Added to the number of the page, or of the pages.</param>
public sealed record HeaderPiece(HeaderField Field, string Text, HeaderLook Look, int Add = 0);

/// <summary>
/// The texts above and below a page as the file has them: "&amp;L…&amp;C…&amp;R…" with signs for page numbers, dates and fonts. People see
/// them as words with names in brackets: "[Page] / [Pages]".
/// </summary>
public static class HeaderCode
{
    /// <summary>Excel takes a file with a longer one for damaged.</summary>
    public const int MaxLength = 255;

    private const string Letters = "\0PNDTAFZG";

    /// <summary>The left, middle and right part, as the file has them.</summary>
    public static string[] Split(string code)
    {
        var parts = new StringBuilder[] { new(), new(), new() };
        var at = 1;
        for (var i = 0; i < code.Length; i++)
        {
            if (code[i] != '&' || i + 1 >= code.Length)
            {
                parts[at].Append(code[i]);
                continue;
            }
            var end = i + 1;
            switch (code[end])
            {
                case 'L' or 'l': at = 0; break;
                case 'C' or 'c': at = 1; break;
                case 'R' or 'r': at = 2; break;
                case '"' when code.IndexOf('"', end + 1) is > 0 and var quote:
                    // There may be an "&" in the name of a font.
                    end = quote;
                    parts[at].Append(code, i, end + 1 - i);
                    break;
                default: parts[at].Append(code, i, 2); break;
            }
            i = end;
        }
        return [.. parts.Select(p => p.ToString())];
    }

    public static string Join(IReadOnlyList<string> parts)
    {
        var code = new StringBuilder();
        for (var i = 0; i < 3; i++)
        {
            if (parts[i].Length > 0)
            {
                code.Append('&').Append("LCR"[i]).Append(parts[i]);
            }
        }
        return code.ToString();
    }

    /// <summary>What one of the parts is made of.</summary>
    public static IReadOnlyList<HeaderPiece> Read(string part)
    {
        var pieces = new List<HeaderPiece>();
        var look = HeaderLook.Usual;
        var text = new StringBuilder();
        void Flush()
        {
            if (text.Length > 0)
            {
                pieces.Add(new HeaderPiece(HeaderField.Text, text.ToString(), look));
                text.Clear();
            }
        }
        int Number(ref int i, int most)
        {
            var n = 0;
            for (; i < part.Length && char.IsAsciiDigit(part[i]) && n < most; i++)
            {
                n = (n * 10) + (part[i] - '0');
            }
            return n;
        }
        for (var i = 0; i < part.Length; i++)
        {
            if (part[i] != '&' || i + 1 >= part.Length)
            {
                text.Append(part[i]);
                continue;
            }
            var sign = char.ToUpperInvariant(part[++i]);
            if (sign == '&')
            {
                text.Append('&');
                continue;
            }
            Flush();
            switch (sign)
            {
                case 'P' or 'N' or 'D' or 'T' or 'A' or 'F' or 'Z' or 'G':
                    var add = 0;
                    if (sign is 'P' or 'N' && i + 2 < part.Length && part[i + 1] is '+' or '-' && char.IsAsciiDigit(part[i + 2]))
                    {
                        // "&P+3" counts on from three.
                        var minus = part[i + 1] == '-';
                        i += 2;
                        add = Number(ref i, 100_000) * (minus ? -1 : 1);
                        i--;
                    }
                    pieces.Add(new HeaderPiece((HeaderField)Letters.IndexOf(sign), "", look, add));
                    break;
                case 'B': look = look with { Bold = !look.Bold }; break;
                case 'I': look = look with { Italic = !look.Italic }; break;
                case 'U': look = look with { Underline = !look.Underline }; break;
                case 'E': look = look with { DoubleUnderline = !look.DoubleUnderline }; break;
                case 'S': look = look with { Strike = !look.Strike }; break;
                case 'X': look = look with { Raised = look.Raised > 0 ? 0 : 1 }; break;
                case 'Y': look = look with { Raised = look.Raised < 0 ? 0 : -1 }; break;
                case 'K':
                    // A colour: six digits, or two of the theme and a sign with three more.
                    if (i + 6 < part.Length && part.Substring(i + 1, 6) is var color && (color.All(char.IsAsciiHexDigit) || color[2] is '+' or '-' && color.Remove(2, 1).All(char.IsAsciiDigit)))
                    {
                        look = look with { Color = color.ToUpperInvariant() };
                        i += 6;
                    }
                    break;
                case '"':
                    if (part.IndexOf('"', i + 1) is > 0 and var end)
                    {
                        var f = part[(i + 1)..end].Split(',');
                        var style = f.Length > 1 ? f[1] : "";
                        bool Has(params string[] names) => names.Any(n => style.Contains(n, StringComparison.OrdinalIgnoreCase));
                        look = look with { Font = f[0] is "-" or "" ? look.Font : f[0], Bold = Has("Bold", "Félkövér"), Italic = Has("Italic", "Dőlt", "Oblique") };
                        i = end;
                    }
                    break;
                case >= '0' and <= '9':
                    look = look with { Size = Math.Clamp(Number(ref i, 1000), 1, 409) };
                    i--;
                    break;
            }
        }
        Flush();
        return pieces;
    }

    /// <summary>The same as the file has it.</summary>
    public static string Write(IEnumerable<HeaderPiece> pieces)
    {
        var code = new StringBuilder();
        var now = HeaderLook.Usual;
        // The end of what has been written is a number that digits behind it would become a part of.
        var isNumber = false;
        foreach (var p in pieces)
        {
            var to = p.Look;
            var length = code.Length;
            if (to.Size != now.Size && to.Size > 0)
            {
                code.Append('&').Append(((int)Math.Round(to.Size)).ToString(CultureInfo.InvariantCulture));
                (isNumber, length) = (true, code.Length);
            }
            if (to.Color != now.Color)
            {
                code.Append("&K").Append(to.Color ?? "000000");
            }
            void Toggle(bool change, char sign)
            {
                if (change)
                {
                    code.Append('&').Append(sign);
                }
            }
            Toggle(to.Underline != now.Underline, 'U');
            Toggle(to.DoubleUnderline != now.DoubleUnderline, 'E');
            Toggle(to.Strike != now.Strike, 'S');
            // Either sign ends the other one.
            Toggle(to.Raised != now.Raised, (to.Raised != 0 ? to.Raised : now.Raised) > 0 ? 'X' : 'Y');
            // The digits of a text must not be taken for a part of the size before them, nor "+3" for something to be added to the page.
            var first = p.Text.Length > 0 ? p.Text[0] : ' ';
            isNumber &= code.Length == length;
            var apart = char.IsAsciiDigit(first) && isNumber || first is '+' or '-' && code.Length > 1 && code[^2] == '&' && code[^1] is 'P' or 'N';
            if (to.Font != now.Font || to.Bold != now.Bold || to.Italic != now.Italic || apart)
            {
                code.Append("&\"").Append((to.Font ?? "-").Replace("\"", "").Replace(",", "")).Append(',').Append((to.Bold, to.Italic) switch { (true, true) => "Bold Italic", (true, _) => "Bold", (_, true) => "Italic", _ => "Regular" }).Append('"');
            }
            now = to;
            isNumber = p.Add != 0;
            if (p.Field == HeaderField.Text)
            {
                code.Append(p.Text.Replace("&", "&&"));
                continue;
            }
            code.Append('&').Append(Letters[(int)p.Field]);
            if (p.Add != 0)
            {
                code.Append(p.Add.ToString("+0;-0", CultureInfo.InvariantCulture));
            }
        }
        return code.ToString();
    }

    /// <summary>For people: "[Page] / [Pages]".</summary>
    public static string Say(IEnumerable<HeaderPiece> pieces, Func<HeaderField, string> name) =>
        string.Concat(pieces.Select(p => p.Field == HeaderField.Text ? p.Text : $"[{name(p.Field)}{(p.Add == 0 ? "" : p.Add.ToString("+0;-0", CultureInfo.InvariantCulture))}]"));

    /// <summary>What somebody has written, with names in brackets, in one look.</summary>
    public static IReadOnlyList<HeaderPiece> Understand(string text, Func<HeaderField, string> name, HeaderLook look)
    {
        var pieces = new List<HeaderPiece>();
        var fields = Enum.GetValues<HeaderField>().Where(f => f != HeaderField.Text).OrderByDescending(f => name(f).Length).ToList();
        var from = 0;
        void Text(int to)
        {
            if (to > from)
            {
                pieces.Add(new HeaderPiece(HeaderField.Text, text[from..to], look));
            }
        }
        for (var i = text.IndexOf('['); i >= 0; i = text.IndexOf('[', i + 1))
        {
            var end = text.IndexOf(']', i);
            if (end < 0)
            {
                break;
            }
            var inside = text[(i + 1)..end].Trim();
            foreach (var f in fields)
            {
                var rest = inside.StartsWith(name(f), StringComparison.OrdinalIgnoreCase) ? inside[name(f).Length..].Replace(" ", "") : null;
                var add = 0;
                if (rest is null || rest.Length > 0 && !(f is HeaderField.Page or HeaderField.Pages && rest[0] is '+' or '-' && int.TryParse(rest, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out add) && Math.Abs(add) < 100_000))
                {
                    continue;
                }
                Text(i);
                pieces.Add(new HeaderPiece(f, "", look, add));
                from = end + 1;
                i = end;
                break;
            }
        }
        Text(text.Length);
        return pieces;
    }

    /// <summary>The look a part begins with: what is written into it anew is written like that.</summary>
    public static HeaderLook LookOf(IReadOnlyList<HeaderPiece> pieces) => pieces.Count > 0 ? pieces[0].Look : HeaderLook.Usual;

    /// <summary>The same parts with all their pieces in another look.</summary>
    public static string Dress(string code, Func<HeaderLook, HeaderLook> change) => Join([.. Split(code).Select(p => Write(Read(p).Select(x => x with { Look = change(x.Look) })))]);
}
