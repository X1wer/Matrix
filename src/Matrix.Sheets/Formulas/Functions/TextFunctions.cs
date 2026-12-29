// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Formulas;

public static partial class FunctionTable
{
    private static void AddText()
    {
        const FunctionCategory T = FunctionCategory.Text;
        const int Many = 255;

        FunctionBody left = (_, a) => I(a, 1, 1) is var n && N(a, 1) < 0 ? ErrorCode.Value : S(a, 0)[..Math.Min(n, S(a, 0).Length)];
        FunctionBody right = (_, a) => I(a, 1, 1) is var n && N(a, 1) < 0 ? ErrorCode.Value : S(a, 0)[^Math.Min(n, S(a, 0).Length)..];
        FunctionBody mid = (_, a) =>
        {
            var s = S(a, 0);
            int from = I(a, 1) - 1, n = I(a, 2);
            return from < 0 || N(a, 2) < 0 ? ErrorCode.Value : from >= s.Length ? "" : s.Substring(from, Math.Min(n, s.Length - from));
        };
        FunctionBody len = (_, a) => (double)S(a, 0).Length;
        FunctionBody replace = (_, a) =>
        {
            var s = S(a, 0);
            int from = I(a, 1) - 1, n = I(a, 2);
            if (from < 0 || n < 0)
            {
                return ErrorCode.Value;
            }
            from = Math.Min(from, s.Length);
            return s[..from] + S(a, 3) + s[Math.Min(s.Length, from + n)..];
        };
        FunctionBody find = (_, a) =>
        {
            var from = I(a, 2, 1) - 1;
            return from < 0 || from > S(a, 1).Length ? ErrorCode.Value : S(a, 1).IndexOf(S(a, 0), from, StringComparison.Ordinal) is >= 0 and var i ? i + 1.0 : ErrorCode.Value;
        };
        FunctionBody search = (e, a) =>
        {
            var from = I(a, 2, 1) - 1;
            return from < 0 || from > S(a, 1).Length ? ErrorCode.Value : Wildcard.Find(S(a, 1), S(a, 0), from, out var _) is >= 0 and var i ? i + 1.0 : ErrorCode.Value;
        };
        Twice("LEFT", "BAL", "LEFTB", "BAL2", 1, 2, "sn", left);
        Twice("RIGHT", "JOBB", "RIGHTB", "JOBB2", 1, 2, "sn", right);
        Twice("MID", "KÖZÉP", "MIDB", "KÖZÉP2", 3, 3, "snn", mid);
        Twice("LEN", "HOSSZ", "LENB", "HOSSZ2", 1, 1, "s", len);
        Twice("REPLACE", "CSERE", "REPLACEB", "CSERE2", 4, 4, "snns", replace);
        Twice("FIND", "SZÖVEG.TALÁL", "FINDB", "SZÖVEG.TALÁL2", 2, 3, "ssn", find);
        Twice("SEARCH", "SZÖVEG.KERES", "SEARCHB", "SZÖVEG.KERES2", 2, 3, "ssn", search);

        Add("LOWER", "KISBETŰ/KISBETŰS", 1, 1, "s", T, (e, a) => S(a, 0).ToLower(e.Culture));
        Add("UPPER", "NAGYBETŰS/NAGYBETŰ", 1, 1, "s", T, (e, a) => S(a, 0).ToUpper(e.Culture));
        Add("PROPER", "TNÉV", 1, 1, "s", T, (e, a) =>
        {
            var sb = new StringBuilder();
            var start = true;
            foreach (var c in S(a, 0))
            {
                sb.Append(start ? char.ToUpper(c, e.Culture) : char.ToLower(c, e.Culture));
                start = !char.IsLetter(c);
            }
            return sb.ToString();
        });
        Add("TRIM", "KIMETSZ", 1, 1, "s", T, (_, a) => string.Join(' ', S(a, 0).Split(' ', StringSplitOptions.RemoveEmptyEntries)));
        Add("CLEAN", "TISZTÍT", 1, 1, "s", T, (_, a) => string.Concat(S(a, 0).Where(c => c >= 32)));
        Add("SUBSTITUTE", "HELYETTE", 3, 4, "sssn", T, (_, a) =>
        {
            string s = S(a, 0), old = S(a, 1), now = S(a, 2);
            if (old.Length == 0)
            {
                return s;
            }
            if (!Has(a, 3))
            {
                return Replaced(s, old, now);
            }
            if (I(a, 3) < 1)
            {
                return ErrorCode.Value;
            }
            var at = -1;
            for (var n = I(a, 3); n > 0; n--)
            {
                at = s.IndexOf(old, at < 0 ? 0 : at + old.Length, StringComparison.Ordinal);
                if (at < 0)
                {
                    return s;
                }
            }
            return s[..at] + now + s[(at + old.Length)..];
        });
        Add("REPT", "SOKSZOR", 2, 2, "sn", T, (_, a) => N(a, 1) < 0 || (long)I(a, 1) * S(a, 0).Length > 32767 ? ErrorCode.Value : new StringBuilder().Insert(0, S(a, 0), I(a, 1)).ToString());
        Add("EXACT", "AZONOS", 2, 2, "ss", T, (_, a) => string.Equals(S(a, 0), S(a, 1), StringComparison.Ordinal));
        Add("CONCATENATE", "ÖSSZEFŰZ", 1, Many, "s", T, (_, a) => string.Concat(a.Select((_, i) => S(a, i))));
        Add("CONCAT", "FŰZ", 1, Many, "r", T, (e, a) =>
        {
            var sb = new StringBuilder();
            foreach (var v in a.SelectMany(e.Values))
            {
                var t = e.ToText(v);
                if (t.IsError)
                {
                    return t;
                }
                Appended(sb, t.Text);
            }
            return sb.ToString();
        });
        Add("TEXTJOIN", "SZÖVEGÖSSZEFŰZÉS", 3, Many, "rb|r", T, (e, a) =>
        {
            var between = e.ToArray(a[0]).Data;
            if (Array.Find(between, v => v.IsError) is { IsError: true } bad)
            {
                return bad;
            }
            var separators = between.Select(v => e.ToText(v).Text).ToArray();
            var skip = B(a, 1, true);
            var sb = new StringBuilder();
            var n = 0;
            foreach (var v in a.Skip(2).SelectMany(x => skip || x.Ref is null ? e.Values(x) : e.ToArray(x).Data))
            {
                var t = e.ToText(v);
                if (t.IsError)
                {
                    return t;
                }
                if (skip && t.Text.Length == 0)
                {
                    continue;
                }
                Appended(sb, n > 0 ? separators[(n - 1) % separators.Length] : "");
                Appended(sb, t.Text);
                n++;
            }
            return sb.ToString();
        });
        Add("TEXTSPLIT", "SZÖVEGFELOSZTÁS", 2, 6, "sssbnv", T, (e, a) =>
        {
            if (I(a, 4) is not (0 or 1))
            {
                return ErrorCode.Value;
            }
            var how = I(a, 4) == 1 ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            string[] Pieces(string s, string by) => by.Length == 0 ? [s] : Regex.Split(s, Regex.Escape(by), how == StringComparison.OrdinalIgnoreCase ? RegexOptions.IgnoreCase : RegexOptions.None);
            var rows = (Has(a, 2) ? Pieces(S(a, 0), S(a, 2)) : [S(a, 0)]).Select(r => Has(a, 1) ? Pieces(r, S(a, 1)) : [r]).ToList();
            if (B(a, 3, false))
            {
                rows = [.. rows.Select(r => r.Where(x => x.Length > 0).ToArray()).Where(r => r.Length > 0)];
            }
            if (rows.Count == 0)
            {
                return ErrorCode.Calc;
            }
            var result = new ArrayVal(rows.Count, rows.Max(r => r.Length));
            Array.Fill(result.Data, Has(a, 5) ? a[5].Single : ErrorCode.NA);
            for (var r = 0; r < rows.Count; r++)
            {
                for (var c = 0; c < rows[r].Length; c++)
                {
                    result[r, c] = rows[r][c];
                }
            }
            return result;
        }, array: true);
        Add("TEXTBEFORE", "SZÖVEGELŐTTE/ELŐTTELÉVŐSZÖVEG", 2, 6, "ssnnnv", T, (_, a) => Around(a, true));
        Add("TEXTAFTER", "SZÖVEGUTÁNA/UTÁNALÉVŐSZÖVEG", 2, 6, "ssnnnv", T, (_, a) => Around(a, false));

        Add("CHAR", "KARAKTER", 1, 1, "n", T, (e, a) => I(a, 0) is < 1 or > 255 ? ErrorCode.Value : Ansi(e).GetString([(byte)I(a, 0)]));
        Add("CODE", "KÓD", 1, 1, "s", T, (e, a) => S(a, 0).Length == 0 ? ErrorCode.Value : (double)Ansi(e).GetBytes(S(a, 0)[..1])[0]);
        Add("UNICHAR", "UNIKARAKTER", 1, 1, "n", T, (_, a) => I(a, 0) is < 1 or > 0x10FFFF or (>= 0xD800 and < 0xE000) ? ErrorCode.Value : char.ConvertFromUtf32(I(a, 0)));
        Add("UNICODE", "UNICODE", 1, 1, "s", T, (_, a) => S(a, 0).Length == 0 ? ErrorCode.Value : (double)Rune.GetRuneAt(S(a, 0), 0).Value);
        Add("T", "T", 1, 1, "v", T, (_, a) => a[0].Single is var v && v.IsText || v.IsError ? v : "");
        Add("VALUE", "ÉRTÉK", 1, 1, "v", T, (e, a) => a[0].Single.IsBool ? ErrorCode.Value : e.ToNumber(a[0].Single));
        Add("NUMBERVALUE", "SZÁMÉRTÉK", 1, 3, "sss", T, (e, a) =>
        {
            var point = S(a, 1, e.Culture.NumberFormat.NumberDecimalSeparator)[..1];
            var group = S(a, 2, e.Culture.NumberFormat.NumberGroupSeparator)[..1];
            var s = string.Concat(S(a, 0).Where(c => !char.IsWhiteSpace(c)));
            var percents = s.Length - s.TrimEnd('%').Length;
            s = s.TrimEnd('%');
            var at = s.IndexOf(point, StringComparison.Ordinal);
            s = (at < 0 ? s : s[..at]).Replace(group, "", StringComparison.Ordinal) + (at < 0 ? "" : "." + s[(at + 1)..]);
            return s.Length == 0 ? 0.0 : double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n / Math.Pow(100, percents) : ErrorCode.Value;
        });
        Add("TEXT", "SZÖVEG", 2, 2, "vs", T, (e, a) =>
        {
            var v = a[0].Single;
            if (v.IsText && e.ToNumber(v) is { IsNumber: true } n)
            {
                v = n;
            }
            var code = LocalFormat.ToFile(S(a, 1), e.Culture);
            return code.Length == 0 ? v.IsText ? v : "" : v.IsBool ? e.ToText(v) : NumberFormat.For(code).Format(v.IsEmpty ? 0.0 : v, e.Culture, e.Book.Date1904).Text;
        });
        Add("FIXED", "FIX", 1, 3, "nnb", T, (e, a) =>
        {
            var d = I(a, 1, 2);
            if (d > MostDecimals)
            {
                return ErrorCode.Value;
            }
            var x = Round(N(a, 0), d, MidpointRounding.AwayFromZero);
            return NumberFormat.For((B(a, 2, false) ? "0" : "#,##0") + (d > 0 ? "." + new string('0', d) : "")).Format(x, e.Culture).Text;
        });
        FunctionBody money = (e, a) =>
        {
            // Left out it is 2, but left empty 0.
            var d = a.Length < 2 ? 2 : I(a, 1);
            if (d > MostDecimals)
            {
                return ErrorCode.Value;
            }
            var x = Round(N(a, 0), d, MidpointRounding.AwayFromZero);
            var digits = "#,##0" + (d > 0 ? "." + new string('0', d) : "");
            return NumberFormat.For(e.Culture.TwoLetterISOLanguageName == "hu" ? digits + "\\ \"Ft\"" : $"\"$\"{digits};(\"$\"{digits})").Format(x, e.Culture).Text;
        };
        Add("DOLLAR", "FORINT", 1, 2, "nn", T, money);
        // Once the name of the same where DOLLAR meant yen.
        Add("USDOLLAR", "USDOLLAR", 1, 2, "nn", T, money);
        Add("VALUETOTEXT", "ÉRTÉK.SZÖVEGGÉ", 1, 2, "!vn", T, (e, a) => I(a, 1) is not (0 or 1) ? ErrorCode.Value : Shown(e, a[0].Single, I(a, 1) == 1));
        Add("ARRAYTOTEXT", "TÖMB.SZÖVEGGÉ", 1, 2, "an", T, (e, a) =>
        {
            var x = e.ToArray(a[0]);
            if (I(a, 1) is not (0 or 1))
            {
                return ErrorCode.Value;
            }
            if (!a[0].IsListed && x.Data.Length == 1 && (x.Data[0].IsError || x.Data[0].IsEmpty))
            {
                return x.Data[0].IsError ? x.Data[0] : ErrorCode.Value;
            }
            var strict = I(a, 1) == 1;
            // With the signs of the user's language: {1,5\2;3\4} in Hungarian.
            var signs = FormulaSyntax.For(e.Culture.TwoLetterISOLanguageName);
            var text = string.Join(strict ? signs.ArrayRow.ToString() : signs.Argument + " ", RowsOf(x).Select(r => string.Join(strict ? signs.ArrayColumn.ToString() : signs.Argument + " ", r.Select(v => Shown(e, v, strict)))));
            return strict ? "{" + text + "}" : text;
        });
        Add("ENCODEURL", "URL.KÓDOL", 1, 1, "s", T, (_, a) => Uri.EscapeDataString(S(a, 0)));

        Add("REGEXTEST", "REGKIFPRÓBA", 2, 3, "ssn", T, (_, a) => Expression(a, 1, I(a, 2) == 1) is { } r ? r.IsMatch(S(a, 0)) : ErrorCode.Value);
        Add("REGEXREPLACE", "REGKIFCSERE", 3, 5, "sssnn", T, (_, a) =>
        {
            if (Expression(a, 1, I(a, 4) == 1) is not { } r)
            {
                return ErrorCode.Value;
            }
            var which = I(a, 3);
            if (which == 0)
            {
                return Replaced(r, S(a, 0), S(a, 2));
            }
            var matches = r.Matches(S(a, 0));
            var i = which > 0 ? which - 1 : matches.Count + which;
            return i < 0 || i >= matches.Count ? S(a, 0) : S(a, 0)[..matches[i].Index] + ResultOf(matches[i], S(a, 0), S(a, 2)) + S(a, 0)[(matches[i].Index + matches[i].Length)..];
        });
        Add("REGEXEXTRACT", "REGKIFKIVONÁS/REGIKIFFÉLE", 2, 4, "ssnn", T, (_, a) =>
        {
            if (Expression(a, 1, I(a, 3) == 1) is not { } r)
            {
                return ErrorCode.Value;
            }
            var m = r.Matches(S(a, 0));
            return m.Count == 0 ? ErrorCode.NA : I(a, 2) switch
            {
                1 => ArrayVal.Column([.. m.Select(x => (CellValue)x.Value)]),
                2 => m[0].Groups.Count > 1 ? ArrayVal.Row([.. m[0].Groups.Values.Skip(1).Select(g => (CellValue)g.Value)]) : m[0].Value,
                _ => m[0].Value,
            };
        }, array: true);

        static void Twice(string name, string hungarian, string bytes, string bytesHungarian, int min, int max, string signature, FunctionBody body)
        {
            Add(name, hungarian, min, max, signature, FunctionCategory.Text, body);
            Add(bytes, bytesHungarian, min, max, signature, FunctionCategory.Text, body);
        }
    }

    /// <summary>As the library's own, but the length is known before the memory is taken: a letter can become thirty thousand.</summary>
    private static Val Replaced(string s, string old, string now)
    {
        var length = (long)s.Length;
        for (var at = s.IndexOf(old, StringComparison.Ordinal); at >= 0; at = s.IndexOf(old, at + old.Length, StringComparison.Ordinal))
        {
            length += now.Length - old.Length;
        }
        return length > MaxText ? ErrorCode.Value : s.Replace(old, now, StringComparison.Ordinal);
    }

    private static Val Replaced(Regex r, string s, string now)
    {
        long length = 0;
        return r.Replace(s, m =>
        {
            WorkGuard.Tick(64);
            var result = ResultOf(m, s, now);
            return (length += result.Length) > 2 * MaxText ? throw new FormulaLimitException() : result;
        });
    }

    /// <summary>What stands in the place of a match. Each "$" may put the whole text in once more.</summary>
    private static string ResultOf(Match m, string s, string now) => now.Length + (long)now.Count(c => c == '$') * s.Length > 1000L * MaxText ? throw new FormulaLimitException() : m.Result(now);

    private static Regex? Expression(Val[] a, int at, bool ignoreCase)
    {
        try
        {
            return new Regex(S(a, at), ignoreCase ? RegexOptions.IgnoreCase : RegexOptions.None, TimeSpan.FromSeconds(1));
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>The Windows code page of the language: 1250 for Hungarian.</summary>
    private static Encoding Ansi(Eval e)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(e.Culture.TextInfo.ANSICodePage is > 0 and var page ? page : 1252);
    }

    /// <summary>So many decimals FIXED and DOLLAR write at most.</summary>
    private const int MostDecimals = 127;

    private static string Shown(Eval e, CellValue v, bool strict) => v.IsText && strict ? "\"" + v.Text.Replace("\"", "\"\"") + "\"" : v.IsError ? Errors.Name(v.Error, e.Culture.TwoLetterISOLanguageName == "hu") : e.ToText(v).Text;

    private static Val Around(Val[] a, bool before)
    {
        string s = S(a, 0), mark = S(a, 1);
        var which = I(a, 2, 1);
        var how = I(a, 3) == 1 ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (which == 0 || I(a, 3) is not (0 or 1) || I(a, 4) is not (0 or 1))
        {
            return ErrorCode.Value;
        }
        if (mark.Length == 0)
        {
            return before == which > 0 ? "" : s;
        }
        var places = new List<int>();
        for (var i = s.IndexOf(mark, how); i >= 0; i = s.IndexOf(mark, i + mark.Length, how))
        {
            places.Add(i);
        }
        var n = which > 0 ? which - 1 : places.Count + which;
        if (n < 0 || n >= places.Count)
        {
            // The end of the text may count as a mark, too.
            return I(a, 4) == 1 && Math.Abs(which) == places.Count + 1 ? before == which > 0 ? s : "" : Has(a, 5) ? a[5] : ErrorCode.NA;
        }
        return before ? s[..places[n]] : s[(places[n] + mark.Length)..];
    }
}
