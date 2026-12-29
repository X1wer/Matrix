// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Formulas;

/// <summary>
/// Letters of the East in their wide and narrow forms, and the reading aids of Japanese texts. An Excel set up for another part of the world gives such texts back unchanged, or an
/// error; what is done here is what Microsoft describes for those that are set up for them.
/// </summary>
internal static class EasternText
{
    /// <summary>The wide forms of U+FF61 to U+FF9F, in their order.</summary>
    private const string Kana = "。「」、・ヲァィゥェォャュョッーアイウエオカキクケコサシスセソタチツテトナニヌネノハヒフヘホマミムメモヤユヨラリルレロワン゛゜";

    private const string WithoutMark = "ウカキクケコサシスセソタチツテトハヒフヘホワヲハヒフヘホ";

    private const string WithMark = "ヴガギグゲゴザジズゼゾダヂヅデドバビブベボヷヺパピプペポ";

    /// <summary>The first of the letters with a ring instead of two strokes.</summary>
    private const int Rings = 23;

    /// <summary>Signs with a wide form that is not in the row of the others.</summary>
    private const string Narrow = "¢£¬¯¦¥₩", Wide = "￠￡￢￣￤￥￦";

    private const char FirstKana = (char)0xFF61, Strokes = (char)0xFF9E, Ring = (char)0xFF9F, WideSpace = (char)0x3000, FirstWide = (char)0xFF01, LastWide = (char)0xFF5E;

    public static string ToNarrow(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s)
        {
            if (c == WideSpace)
            {
                sb.Append(' ');
            }
            else if (c is >= FirstWide and <= LastWide)
            {
                sb.Append((char)(c - FirstWide + '!'));
            }
            else if (Kana.IndexOf(c, StringComparison.Ordinal) is >= 0 and var plain)
            {
                sb.Append((char)(FirstKana + plain));
            }
            else if (WithMark.IndexOf(c, StringComparison.Ordinal) is >= 0 and var marked)
            {
                sb.Append((char)(FirstKana + Kana.IndexOf(WithoutMark[marked], StringComparison.Ordinal))).Append(marked < Rings ? Strokes : Ring);
            }
            else
            {
                sb.Append(Wide.IndexOf(c, StringComparison.Ordinal) is >= 0 and var sign ? Narrow[sign] : c);
            }
        }
        return sb.ToString();
    }

    public static string ToWide(string s)
    {
        var sb = new StringBuilder(s.Length);
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            if (c == ' ')
            {
                sb.Append(WideSpace);
            }
            else if (c is >= '!' and <= '~')
            {
                sb.Append((char)(c - '!' + FirstWide));
            }
            else if (c is >= FirstKana and <= Ring)
            {
                var letter = Kana[c - FirstKana];
                var mark = i + 1 < s.Length ? s[i + 1] : ' ';
                var at = mark == Strokes ? WithoutMark.IndexOf(letter, StringComparison.Ordinal) : mark == Ring ? WithoutMark.IndexOf(letter, Rings) : -1;
                sb.Append(at >= 0 ? WithMark[at] : letter);
                i += at >= 0 ? 1 : 0;
            }
            else
            {
                sb.Append(Narrow.IndexOf(c, StringComparison.Ordinal) is >= 0 and var sign ? Wide[sign] : c);
            }
        }
        return sb.ToString();
    }

    /// <summary>Hiragana and katakana are the same letters, a fixed distance apart.</summary>
    private const int Apart = 'ァ' - 'ぁ';

    private static string ToKatakana(string s) => string.Concat(s.Select(c => c is >= 'ぁ' and <= 'ゖ' ? (char)(c + Apart) : c));

    private static string ToHiragana(string s) => string.Concat(s.Select(c => c is >= 'ァ' and <= 'ヶ' ? (char)(c - Apart) : c));

    /// <summary>How a cell is read: the hints of the file in the place of the letters they belong to, in the letters the cell wants them in. Without hints it is the text itself.</summary>
    public static string Reading(Cell cell)
    {
        var text = cell.Value.IsText ? cell.Value.Text : "";
        if (cell.Extra?.Rich is not { } rich)
        {
            return text;
        }
        var ns = rich.Name.Namespace;
        var kind = (string?)rich.Element(ns + "phoneticPr")?.Attribute("type");
        string Shown(string s) => kind switch
        {
            "noConversion" => s,
            "Hiragana" => ToHiragana(ToWide(s)),
            "halfwidthKatakana" => ToNarrow(ToKatakana(s)),
            _ => ToKatakana(ToWide(s)),
        };
        var sb = new StringBuilder();
        var at = 0;
        foreach (var hint in rich.Elements(ns + "rPh"))
        {
            WorkGuard.Tick(32);
            if (!int.TryParse((string?)hint.Attribute("sb"), NumberStyles.None, CultureInfo.InvariantCulture, out var from) || !int.TryParse((string?)hint.Attribute("eb"), NumberStyles.None, CultureInfo.InvariantCulture, out var to)
                || from < at || to <= from || to > text.Length)
            {
                continue;
            }
            sb.Append(text, at, from - at).Append(Shown(string.Concat(hint.Elements(ns + "t").Select(t => t.Value))));
            at = to;
        }
        return sb.Append(text, at, text.Length - at).ToString();
    }

    // ---- Thai ----

    private static readonly string[] Digits = ["", "หนึ่ง", "สอง", "สาม", "สี่", "ห้า", "หก", "เจ็ด", "แปด", "เก้า"];

    private static readonly string[] Places = ["แสน", "หมื่น", "พัน", "ร้อย", "สิบ", ""];

    private const string Million = "ล้าน", FinalOne = "เอ็ด";

    /// <summary>An amount of money in Thai words.</summary>
    public static string Baht(double amount)
    {
        var a = Math.Abs(amount);
        // Rounded as people do it; beyond 15 digits there is nothing but noughts.
        var all = a < 1e13 ? Math.Round((decimal)a, 2, MidpointRounding.AwayFromZero) : 0;
        var whole = a < 1e13 ? decimal.Truncate(all).ToString(CultureInfo.InvariantCulture) : Formats.NumberFormat.General(a, CultureInfo.InvariantCulture, 400);
        var satang = (int)((all - decimal.Truncate(all)) * 100);
        var baht = Words(whole);
        return (amount < 0 ? "ลบ" : "") + (baht.Length > 0 ? baht + "บาท" : satang > 0 ? "" : "ศูนย์บาท") + (satang > 0 ? Words(satang.ToString(CultureInfo.InvariantCulture)) + "สตางค์" : "ถ้วน");
    }

    /// <summary>Six digits at a time, with "million" between them.</summary>
    private static string Words(string digits)
    {
        digits = digits.TrimStart('0');
        digits = digits.PadLeft((digits.Length + 5) / 6 * 6, '0');
        var sb = new StringBuilder();
        for (var i = 0; i < digits.Length; i++)
        {
            var (digit, place) = (digits[i] - '0', i % 6);
            if (digit > 0)
            {
                // Twenty has a word of its own, ten needs no "one", and a one behind anything larger is said in another way.
                sb.Append((place, digit) switch
                {
                    (4, 1) => "",
                    (4, 2) => "ยี่",
                    (5, 1) when sb.Length > 0 => FinalOne,
                    _ => Digits[digit],
                }).Append(Places[place]);
            }
            if (place == 5 && i + 1 < digits.Length)
            {
                sb.Append(Million);
            }
        }
        return sb.ToString();
    }
}

public static partial class FunctionTable
{
    private static void AddEastern()
    {
        const FunctionCategory T = FunctionCategory.Text;

        Add("FILTERXML", "XMLSZŰRÉS", 2, 2, "ss", T, (e, a) => XmlFilter.Find(e, S(a, 0), S(a, 1)), array: true);
        Add("ASC", "ASC", 1, 1, "s", T, (_, a) => EasternText.ToNarrow(S(a, 0)));
        Add("DBCS", "KBKK", 1, 1, "s", T, (_, a) => EasternText.ToWide(S(a, 0)));
        Add("BAHTTEXT", "BAHTSZÖVEG", 1, 1, "n", T, (_, a) => EasternText.Baht(N(a, 0)));
        Add("PHONETIC", "FONETIKUS", 1, 1, "r", T, (e, a) =>
        {
            if (a[0].Ref is not { } r)
            {
                return a[0].Single is { IsError: true } wrong ? wrong : ErrorCode.NA;
            }
            if (e.IsElsewhere(r))
            {
                return e.Keep();
            }
            // Of several cells beside each other the first one; places apart from each other have no reading.
            var v = r.IsSimple ? e.At(r.Sheet, r.Area.Row1, r.Area.Col1) : ErrorCode.NA;
            return v.IsError ? v : r.Sheet.Cells.Get(r.Area.Row1, r.Area.Col1) is { } cell ? EasternText.Reading(cell) : v.IsText ? v : "";
        });
    }
}
