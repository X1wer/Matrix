// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;

namespace Matrix.Sheets.Formats;

public enum FormatKind { General, Number, Currency, Accounting, Date, Time, Percent, Fraction, Scientific, Text, Custom }

/// <summary>A number format as the user chooses it, instead of a code.</summary>
public sealed record FormatChoice(FormatKind Kind)
{
    public int Decimals { get; init; } = 2;

    /// <summary>1 234 instead of 1234.</summary>
    public bool Grouping { get; init; }

    public bool RedNegative { get; init; }

    public string Symbol { get; init; } = "Ft";

    /// <summary>For dates, times and custom formats: the code itself.</summary>
    public string Code { get; init; } = "General";
}

/// <summary>Makes format codes from choices, tells what kind a code is, and changes the number of decimals.</summary>
public static class FormatEdit
{
    /// <summary>Signs that stand before the amount; the others follow it.</summary>
    private static readonly string[] InFront = ["$", "£", "¥", "₹", "₪", "₩", "R$", "₺", "₴"];

    public static readonly IReadOnlyList<string> Symbols = ["Ft", "€", "$", "£", "CHF", "Kč", "zł", "RON", "¥"];

    public static readonly IReadOnlyList<string> DateCodes =
    [
        BuiltInFormats.ShortDate, "yyyy\\-mm\\-dd", "yyyy\\.\\ mmmm\\ d\\.", "[$-40E]yyyy\\.\\ mmm\\ d\\.", "mmmm\\ d\\.", "yyyy\\.\\ mmmm", "dddd", "yyyy\\.\\ mmmm\\ d\\.,\\ dddd", "dd\\.mm\\.yyyy", "d/m/yyyy", "m/d/yyyy", BuiltInFormats.ShortDateTime,
    ];

    public static readonly IReadOnlyList<string> TimeCodes = ["h:mm", "h:mm:ss", "h:mm AM/PM", "[h]:mm", "[h]:mm:ss", "mm:ss.0"];

    /// <summary>The currency of a language's country and how many decimals it is written with.</summary>
    public static (string Symbol, int Decimals) Currency(CultureInfo culture) => culture.TwoLetterISOLanguageName == "hu" ? ("Ft", 0) : ("$", 2);

    public static string Build(FormatChoice c)
    {
        var digits = c.Decimals > 0 ? "0." + new string('0', Math.Min(c.Decimals, 15)) : "0";
        var grouped = "#,##" + digits;
        string Signed(string positive, string negative) => c.RedNegative ? $"{positive};[Red]{negative}" : positive;
        switch (c.Kind)
        {
            case FormatKind.Number:
                var n = c.Grouping ? grouped : digits;
                return Signed(n, "\\-" + n);
            case FormatKind.Currency:
                var money = WithSymbol(grouped, c.Symbol);
                return Signed(money, "\\-" + money);
            case FormatKind.Accounting:
                var dash = c.Decimals > 0 ? "\"-\"" + new string('?', c.Decimals) : "\"-\"";
                var symbol = c.Symbol.Length == 0 ? "" : "\\ " + Quote(c.Symbol);
                return InFront.Contains(c.Symbol)
                    ? $"_-{Quote(c.Symbol)}* {grouped}_-;\\-{Quote(c.Symbol)}* {grouped}_-;_-{Quote(c.Symbol)}* {dash}_-;_-@_-"
                    : $"_-* {grouped}{symbol}_-;\\-* {grouped}{symbol}_-;_-* {dash}{symbol}_-;_-@_-";
            case FormatKind.Percent:
                return digits + "%";
            case FormatKind.Scientific:
                return digits + "E+00";
            case FormatKind.Fraction:
                return c.Decimals switch { <= 1 => "# ?/?", 2 => "# ??/??", _ => "# ???/???" };
            case FormatKind.Text:
                return "@";
            case FormatKind.General:
                return "General";
            default:
                return c.Code;
        }
    }

    private static string Quote(string s) => s.Length == 1 && "$€£¥".Contains(s[0]) ? s : "\"" + s.Replace("\"", "") + "\"";

    private static string WithSymbol(string number, string symbol) => symbol.Length == 0 ? number : InFront.Contains(symbol) ? Quote(symbol) + number : number + "\\ " + Quote(symbol);

    /// <summary>What kind of format a code is; anything unusual is "custom".</summary>
    public static FormatChoice Read(string code)
    {
        if (code.Equals("General", StringComparison.OrdinalIgnoreCase) || code.Length == 0)
        {
            return new FormatChoice(FormatKind.General);
        }
        if (code == "@")
        {
            return new FormatChoice(FormatKind.Text);
        }
        var f = NumberFormat.For(code);
        if (f.IsDate)
        {
            var kind = DateCodes.Contains(code) || code.IndexOfAny(['y', 'Y', 'd', 'D']) >= 0 ? FormatKind.Date : FormatKind.Time;
            return new FormatChoice(kind) { Code = code };
        }
        // Whatever can be built is recognised by building it.
        var decimals = Decimals(Sections(code)[0]);
        foreach (var kind in new[] { FormatKind.Number, FormatKind.Percent, FormatKind.Scientific, FormatKind.Fraction, FormatKind.Currency, FormatKind.Accounting })
        {
            foreach (var red in new[] { false, true })
            {
                foreach (var grouping in kind == FormatKind.Number ? new[] { false, true } : [true])
                {
                    foreach (var symbol in kind is FormatKind.Currency or FormatKind.Accounting ? Symbols : ["Ft"])
                    {
                        for (var d = kind == FormatKind.Fraction ? 1 : decimals; d <= (kind == FormatKind.Fraction ? 3 : decimals); d++)
                        {
                            var c = new FormatChoice(kind) { Decimals = d, Grouping = grouping, RedNegative = red, Symbol = symbol, Code = code };
                            if (Same(Build(c), code))
                            {
                                return c;
                            }
                        }
                    }
                }
            }
        }
        // Money written in one of the many other ways files have it.
        if (f.Code.Contains("[$", StringComparison.Ordinal) || Symbols.Any(s => code.Contains(s, StringComparison.Ordinal)))
        {
            var symbol = Symbols.FirstOrDefault(s => code.Contains(s, StringComparison.Ordinal)) ?? "";
            return new FormatChoice(code.Contains("* ", StringComparison.Ordinal) ? FormatKind.Accounting : FormatKind.Currency) { Decimals = decimals, Symbol = symbol, RedNegative = code.Contains("[Red]", StringComparison.OrdinalIgnoreCase), Grouping = true, Code = code };
        }
        return new FormatChoice(code.Contains('%') ? FormatKind.Percent : FormatKind.Custom) { Decimals = decimals, Code = code };
    }

    /// <summary>"-" and "\-" mean the same, and so do a space with and without the backslash; a negative part that only repeats the first adds nothing.</summary>
    private static bool Same(string a, string b)
    {
        static string Plain(string s)
        {
            s = s.Replace("\\-", "-").Replace("\\ ", " ").Replace("\"-\"", "-");
            var parts = Sections(s);
            return parts.Count == 2 && parts[1] == "-" + parts[0] ? parts[0] : s;
        }
        return Plain(a) == Plain(b);
    }

    /// <summary>The parts of a code between semicolons.</summary>
    public static List<string> Sections(string code)
    {
        var parts = new List<string>();
        var sb = new StringBuilder();
        foreach (var (text, literal) in Pieces(code))
        {
            if (!literal && text == ";")
            {
                parts.Add(sb.ToString());
                sb.Clear();
                continue;
            }
            sb.Append(text);
        }
        parts.Add(sb.ToString());
        return parts;
    }

    /// <summary>Single signs, and the pieces that stand for themselves: "text", \x, _x, *x, [Red].</summary>
    private static IEnumerable<(string Text, bool Literal)> Pieces(string code)
    {
        for (var i = 0; i < code.Length;)
        {
            var length = code[i] switch
            {
                '"' => code.IndexOf('"', i + 1) is >= 0 and var q ? q - i + 1 : code.Length - i,
                '[' => code.IndexOf(']', i + 1) is >= 0 and var b ? b - i + 1 : code.Length - i,
                '\\' or '_' or '*' => Math.Min(2, code.Length - i),
                _ => 1,
            };
            yield return (code.Substring(i, length), code[i] is '"' or '[' or '\\' or '_' or '*');
            i += length;
        }
    }

    private static int Decimals(string section)
    {
        var point = false;
        var n = 0;
        foreach (var (text, literal) in Pieces(section))
        {
            if (literal)
            {
                continue;
            }
            if (text == ".")
            {
                point = true;
            }
            else if (text[0] is '0' or '#' or '?')
            {
                n += point ? 1 : 0;
            }
            else if (point)
            {
                break;
            }
        }
        return n;
    }

    /// <summary>The same format with one decimal more or fewer. "shown" is how a value looks now, for the general format.</summary>
    public static string ChangeDecimals(string code, int by, string shown, CultureInfo culture)
    {
        var f = NumberFormat.For(code);
        if (f.IsText || f.IsDate)
        {
            return code;
        }
        if (f.IsGeneral)
        {
            var at = shown.IndexOf(culture.NumberFormat.NumberDecimalSeparator, StringComparison.Ordinal);
            var now = at < 0 ? 0 : shown[(at + culture.NumberFormat.NumberDecimalSeparator.Length)..].TakeWhile(char.IsAsciiDigit).Count();
            var wanted = Math.Clamp(now + by, 0, 15);
            return wanted == 0 ? "0" : "0." + new string('0', wanted);
        }
        // An odd code stays as it is rather than becoming one Excel does not take.
        return string.Join(';', Sections(code).Select(s => Change(s, by))) is var made && FormatRules.IsTaken(made) ? made : code;
    }

    private static string Change(string section, int by)
    {
        var pieces = Pieces(section).ToList();
        bool Digit(int i) => !pieces[i].Literal && pieces[i].Text[0] is '0' or '#' or '?';
        var point = pieces.FindIndex(p => !p.Literal && p.Text == ".");
        if (pieces.Exists(p => !p.Literal && p.Text == "/"))
        {
            return section;
        }
        if (point < 0)
        {
            // After the last digit of the whole part (before an exponent).
            var exponent = pieces.FindIndex(p => !p.Literal && p.Text is "E" or "e");
            var last = -1;
            for (var i = 0; i < (exponent < 0 ? pieces.Count : exponent); i++)
            {
                last = Digit(i) ? i : last;
            }
            if (by < 0 || last < 0)
            {
                return section;
            }
            pieces.InsertRange(last + 1, [(".", false), ("0", false)]);
        }
        else
        {
            var end = point;
            while (end + 1 < pieces.Count && Digit(end + 1))
            {
                end++;
            }
            if (by > 0)
            {
                if (end - point >= 30)
                {
                    return section;
                }
                pieces.Insert(end + 1, ("0", false));
            }
            else
            {
                if (end > point)
                {
                    pieces.RemoveAt(end--);
                }
                if (end == point)
                {
                    pieces.RemoveAt(point);
                }
            }
        }
        return string.Concat(pieces.Select(p => p.Text));
    }
}
