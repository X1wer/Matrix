// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;

namespace Matrix.Sheets.Formats;

/// <summary>
/// Format codes as people type them in Hungarian ("# ##0,00", "éééé.hh.nn", "óó:pp") and as files hold them
/// ("#,##0.00", "yyyy.mm.dd", "hh:mm"). TEXT() needs this too: its format is stored the way it was typed.
/// </summary>
public static class LocalFormat
{
    public static string ToFile(string code, CultureInfo culture)
    {
        if (culture.TwoLetterISOLanguageName != "hu" || code.Length == 0)
        {
            return code;
        }
        code = code.Replace("Normál", "General", StringComparison.OrdinalIgnoreCase).Replace("Standard", "General", StringComparison.OrdinalIgnoreCase);
        var bare = Bare(code);
        // "hh" is an hour in English and a month (hónap) in Hungarian: the letters around it decide.
        var english = bare.IndexOfAny(['y', 'd', 's']) >= 0 && bare.IndexOfAny(['é', 'n', 'ó', 'p']) < 0;
        var hungarian = !english && (bare.IndexOfAny(['é', 'n', 'ó', 'p']) >= 0 || bare.Contains('h') && !bare.Contains(':'));
        var englishNumber = bare.Contains("#,##0", StringComparison.Ordinal) || bare.Contains(',') && bare.LastIndexOf('.') > bare.LastIndexOf(',') && bare.Contains('0');
        return Walk(code, (c, before, after) => c switch
        {
            'é' or 'É' when hungarian => 'y',
            'h' or 'H' when hungarian => 'm',
            'n' or 'N' when hungarian => 'd',
            'ó' or 'Ó' when hungarian => 'h',
            'p' or 'P' when hungarian => 'm',
            'm' or 'M' when hungarian => 's',
            ',' when !englishNumber && !hungarian && !english => '.',
            // Parts of a second: "pp:mm,0".
            ',' when hungarian && before is 'm' or 'M' or ']' && after == '0' => '.',
            ' ' or (char)0xA0 when !englishNumber && before is '#' or '0' && after is '#' or '0' => ',',
            _ => c,
        });
    }

    public static string FromFile(string code, CultureInfo culture)
    {
        if (culture.TwoLetterISOLanguageName != "hu" || code.Length == 0)
        {
            return code;
        }
        if (code == BuiltInFormats.ShortDate)
        {
            return "éééé. hh. nn.";
        }
        var format = NumberFormat.For(code);
        if (format.IsGeneral)
        {
            return "Normál";
        }
        var date = format.IsDate;
        var lastHour = false;
        var letters = Bare(code);
        return Walk(code, (c, before, after) =>
        {
            if (!date)
            {
                return c switch { '.' => ',', ',' when before is '#' or '0' && after is '#' or '0' => ' ', _ => c };
            }
            switch (c)
            {
                case '.' when before is 's' or 'S' or ']' && after == '0': return ',';
                case 'y' or 'Y': return 'é';
                case 'd' or 'D': return 'n';
                case 'h' or 'H': lastHour = true; return 'ó';
                case 's' or 'S': return 'm';
                case 'm' or 'M': return lastHour || !letters.Contains('h') && letters.Contains('s') && !letters.Contains('y') ? 'p' : 'h';
                default: return c;
            }
        });
    }

    /// <summary>The code without quoted texts, escaped characters and brackets, in small letters.</summary>
    private static string Bare(string code)
    {
        var sb = new StringBuilder();
        Walk(code, (c, _, _) =>
        {
            sb.Append(char.ToLowerInvariant(c));
            return c;
        });
        return sb.ToString();
    }

    private static string Walk(string code, Func<char, char, char, char> map)
    {
        var sb = new StringBuilder(code.Length);
        for (var i = 0; i < code.Length; i++)
        {
            var c = code[i];
            var end = c switch
            {
                '"' => code.IndexOf('"', i + 1),
                '\\' or '_' or '*' => i + 1,
                '[' when i + 1 < code.Length && char.ToLowerInvariant(code[i + 1]) is not ('h' or 'm' or 's' or 'ó' or 'p') => code.IndexOf(']', i + 1),
                _ => -2,
            };
            if (end != -2)
            {
                end = end < 0 || end >= code.Length ? code.Length - 1 : end;
                sb.Append(code, i, end - i + 1);
                i = end;
                continue;
            }
            if (code.AsSpan(i).StartsWith("General", StringComparison.OrdinalIgnoreCase) || code.AsSpan(i).StartsWith("AM/PM", StringComparison.OrdinalIgnoreCase))
            {
                var n = code[i] is 'G' or 'g' ? 7 : 5;
                sb.Append(code, i, n);
                i += n - 1;
                continue;
            }
            sb.Append(map(c, i > 0 ? code[i - 1] : '\0', i + 1 < code.Length ? code[i + 1] : '\0'));
        }
        return sb.ToString();
    }
}
