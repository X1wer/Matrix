// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Matrix.Sheets.Formats;

/// <summary>
/// Which number formats Excel takes. A file with one it does not take is damaged in its eyes, so every code from outside (typed by the user, out of a macro, a web page, an old file) has to pass here.
/// The rules were found by trying 13,000 codes in Excel (Samples/formats-by-excel.txt); a few odd ones it takes are refused here, but never the other way round.
/// </summary>
public static partial class FormatRules
{
    private enum Kind { Literal, Fill, Elapsed, Tag, Condition, Color, General, HalfDay, Exponent, Text, Zero, Digit, Number, Date, Point, Comma, Slash, Percent, Colon }

    [GeneratedRegex(@"^(<=|>=|<>|<|>|=)-?\d{1,15}(\.\d{1,10})?$", RegexOptions.CultureInvariant)]
    private static partial Regex Condition();

    [GeneratedRegex("^(black|blue|cyan|green|magenta|red|white|yellow|color ?([1-9]|[1-4][0-9]|5[0-6]))$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Color();

    /// <summary>Excel takes it as it is.</summary>
    public static bool IsTaken(string code)
    {
        if (code.Length is 0 or > 255 || Common.Ooxml.OoxmlPackage.Proper(code) != code)
        {
            return false;
        }
        var sections = new List<List<(Kind Kind, int Length)>> { new() };
        for (var i = 0; i < code.Length;)
        {
            if (code[i] == ';')
            {
                sections.Add([]);
                i++;
                continue;
            }
            if (Next(code, i) is not { } next)
            {
                return false;
            }
            sections[^1].Add(next);
            i += next.Length;
        }
        return sections.Count <= 4 && sections.Index().All(s => IsTaken(s.Item, s.Index, s.Index == sections.Count - 1));
    }

    private static (Kind Kind, int Length)? Next(string code, int i)
    {
        var rest = code.AsSpan(i);
        var c = rest[0];
        switch (c)
        {
            case '"':
                return code.IndexOf('"', i + 1) is >= 0 and var end ? (Kind.Literal, end - i + 1) : null;
            case '\\' or '_' or '*':
                return rest.Length > 1 ? (c == '*' ? Kind.Fill : Kind.Literal, 2) : null;
            case '[':
                if (code.IndexOf(']', i) is not (>= 0 and var close))
                {
                    return null;
                }
                var inside = code[(i + 1)..close];
                Kind? kind = inside.Length == 0 ? null : inside.All(x => x is 'h' or 'H') || inside.All(x => x is 'm' or 'M') || inside.All(x => x is 's' or 'S') ? Kind.Elapsed
                    : inside[0] == '$' && inside.Length <= 40 && inside.AsSpan(1).IndexOfAny('[', '"') < 0 ? Kind.Tag : inside is "DBNum1" or "DBNum2" or "DBNum3" or "DBNum4" ? Kind.Literal
                    : Condition().IsMatch(inside) ? Kind.Condition : Color().IsMatch(inside) ? Kind.Color : null;
                return kind is { } k ? (k, close - i + 1) : null;
            case '0':
                return (Kind.Zero, 1);
            case '#' or '?':
                return (Kind.Digit, 1);
            case >= '1' and <= '9':
                return (Kind.Number, 1);
            case '.':
                return (Kind.Point, 1);
            case ',':
                return (Kind.Comma, 1);
            case '/':
                return (Kind.Slash, 1);
            case '%':
                return (Kind.Percent, 1);
            case ':':
                return (Kind.Colon, 1);
            case '@':
                return (Kind.Text, 1);
            case 'E' when rest.Length > 1 && rest[1] is '+' or '-':
                return (Kind.Exponent, 2);
        }
        if (Word(rest) is > 0 and var n)
        {
            return (n == 7 ? Kind.General : Kind.HalfDay, n);
        }
        if (char.ToLowerInvariant(c) is 'y' or 'm' or 'd' or 'h' or 's')
        {
            return (Kind.Date, Run(rest));
        }
        if (c is 'b' or 'e' or 'g' && !(c == 'e' && rest.Length > 1 && rest[1] is '+' or '-'))
        {
            // Years as they are counted in Thailand, Taiwan and Japan ("bbbb", "e", "ggge"): Excel writes such formats there itself.
            return (Kind.Date, 1);
        }
        // These mean something to Excel in one place and nothing in another; letters beyond the first 127 change with its language.
        return char.ToLowerInvariant(c) is 'b' or 'e' or 'g' or 'n' || c < ' ' || c > '~' && char.IsLetter(c) ? null : (Kind.Literal, 1);
    }

    /// <summary>"General", or what stands for the half of a day: how long it is.</summary>
    private static int Word(ReadOnlySpan<char> rest) => rest.StartsWith("General", StringComparison.OrdinalIgnoreCase) ? 7 : rest.StartsWith("AM/PM", StringComparison.OrdinalIgnoreCase) ? 5 : rest.StartsWith("A/P", StringComparison.OrdinalIgnoreCase) ? 3 : 0;

    private static int Run(ReadOnlySpan<char> rest)
    {
        var n = 1;
        while (n < rest.Length && char.ToLowerInvariant(rest[n]) == char.ToLowerInvariant(rest[0]))
        {
            n++;
        }
        return n;
    }

    private static bool IsTaken(List<(Kind Kind, int Length)> parts, int index, bool isLast)
    {
        int Count(Kind kind) => parts.Count(p => p.Kind == kind);
        bool Has(Kind kind) => parts.Exists(p => p.Kind == kind);
        var digits = Has(Kind.Zero) || Has(Kind.Digit) || Has(Kind.Number);
        var dates = Has(Kind.Date) || Has(Kind.Elapsed) || Has(Kind.HalfDay);
        var (point, slash, exponent, percent) = (Has(Kind.Point), Has(Kind.Slash), Has(Kind.Exponent), Has(Kind.Percent));
        if (Count(Kind.Color) > 1 || Count(Kind.Condition) > (index > 1 ? 0 : 1) || Count(Kind.Tag) > 1 || Count(Kind.General) > 1 || Has(Kind.General) && (digits || exponent || slash || point))
        {
            return false;
        }
        if (index == 3 && (digits || dates || point || slash || exponent || percent))
        {
            // The fourth is for texts.
            return false;
        }
        if (Has(Kind.Text) && (!isLast || digits || dates || Has(Kind.General) || point || exponent || slash || percent || Has(Kind.Condition)))
        {
            return false;
        }
        if (dates)
        {
            return !exponent && !percent && AreDates(parts);
        }
        var figures = parts.Index().Where(p => p.Item.Kind is Kind.Zero or Kind.Digit or Kind.Number).Select(p => p.Index).ToList();
        if (slash)
        {
            // A fraction: "# ??/??" or "# ??/100".
            var at = parts.FindIndex(p => p.Kind == Kind.Slash);
            var below = figures.Where(f => f > at).Select(f => parts[f].Kind).ToList();
            if (Count(Kind.Slash) > 1 || point || exponent || Has(Kind.Comma) || Has(Kind.Colon) || below.Count == 0 || below.Contains(Kind.Number) && (below[0] != Kind.Number || below.Contains(Kind.Digit)) || !figures.Exists(f => f < at) || figures.Exists(f => f < at && parts[f].Kind == Kind.Number))
            {
                return false;
            }
        }
        if (exponent)
        {
            var at = parts.FindIndex(p => p.Kind == Kind.Exponent);
            if (Count(Kind.Exponent) > 1 || Count(Kind.Point) > 1 || Has(Kind.Colon) || !figures.Exists(f => f < at) || at + 1 >= parts.Count || parts[at + 1].Kind is not (Kind.Zero or Kind.Digit) || parts.FindIndex(at, p => p.Kind == Kind.Comma) >= 0)
            {
                return false;
            }
        }
        return !Has(Kind.Colon) || !figures.Exists(f => f > parts.FindIndex(p => p.Kind == Kind.Colon));
    }

    private static bool AreDates(List<(Kind Kind, int Length)> parts)
    {
        var all = parts.Where(p => p.Kind is Kind.Date or Kind.Elapsed or Kind.HalfDay).Select(p => p.Kind).ToList();
        if (all.Contains(Kind.Elapsed) && (all[0] != Kind.Elapsed || all.Count(k => k == Kind.Elapsed) > 1 || all.Contains(Kind.HalfDay)))
        {
            return false;
        }
        var seen = false;
        for (var i = 0; i < parts.Count; i++)
        {
            switch (parts[i].Kind)
            {
                case Kind.Date or Kind.Elapsed or Kind.HalfDay:
                    seen = true;
                    break;
                case Kind.Slash when !seen:
                    return false;
                case Kind.Point:
                    // Up to three digits of a second.
                    var zeros = parts.Skip(i + 1).TakeWhile(p => p.Kind == Kind.Zero).Count();
                    if (!seen || zeros > 3)
                    {
                        return false;
                    }
                    i += zeros;
                    break;
                case Kind.Zero or Kind.Digit or Kind.Number:
                    return false;
            }
        }
        return true;
    }

    // ---- What people type ----

    /// <summary>
    /// What the user has typed, as it goes into the file; null when Excel would not take it. Words need no quotation marks: "0 kg" is a number and "kg", though "g" and many other letters mean something to Excel,
    /// which only says that it cannot use such a format.
    /// </summary>
    public static string? FromUser(string typed, CultureInfo culture) => LocalFormat.ToFile(Quoted(typed, culture.TwoLetterISOLanguageName == "hu"), culture) is var code && IsTaken(code) ? code : null;

    /// <summary>A code out of a file of another program: as it is, with its words between quotation marks, or null.</summary>
    public static string? Mended(string code) => IsTaken(code) ? code : Quoted(code, false) is var quoted && IsTaken(quoted) ? quoted : null;

    /// <summary>
    /// A code out of a macro of Excel; null where Excel says error 1004. It takes letters with accents as they are, except for a few that stand for a year or a day in some language: here they get quotation marks.
    /// </summary>
    public static string? FromMacro(string code) => IsTaken(code) ? code : IsTaken(Plain(code)) ? Mended(code) : null;

    /// <summary>A code that comes along with cells of another workbook: one Excel would not take must not make this file a damaged one as well.</summary>
    public static string ForFile(string code) => IsTaken(Plain(code)) || IsOdd(code) ? code : Mended(code) ?? "General";

    /// <summary>What is not known here, but written by Excel itself in some countries: another calendar ("B2yyyy"), a line end, signs of the East outside of quotation marks.</summary>
    private static bool IsOdd(string code) => OtherCalendar().IsMatch(code) || code.Any(c => c is '\n' or '\r' || c >= 0x2E80 && c <= 0xD7FF);

    [GeneratedRegex(@"(^|[;\]])[bB][12]", RegexOptions.CultureInvariant)]
    private static partial Regex OtherCalendar();

    /// <summary>A file with this code is damaged for Excel, though it is known what was meant: versions before 0.4 have written what the user has typed.</summary>
    public static bool IsDamaged(string code) => !IsTaken(Plain(code)) && Mended(code) is not null;

    /// <summary>The code as it is, or with its words between quotation marks when Excel would not take it otherwise.</summary>
    public static string Healed(string code) => IsDamaged(code) ? Mended(code)! : code;

    private static string Plain(string code) => string.Concat(code.Select(c => c > '~' && char.IsLetter(c) && c is not ('é' or 'É' or 'đ' or 'Đ') ? 'x' : c));

    private static string Quoted(string code, bool isHungarian)
    {
        var result = new StringBuilder(code.Length + 8);
        var start = 0;
        for (var i = 0; i <= code.Length; i++)
        {
            if (i == code.Length || code[i] == ';')
            {
                Quote(code.AsSpan(start, i - start), isHungarian, result);
                if (i < code.Length)
                {
                    result.Append(';');
                }
                start = i + 1;
                continue;
            }
            i = PastLiteral(code, i);
        }
        return result.ToString();
    }

    /// <summary>The last sign of what is to be taken as it is ("…", \x, _x, *x, […]); the same place when nothing of that kind begins there.</summary>
    private static int PastLiteral(ReadOnlySpan<char> code, int i)
    {
        var end = code[i] switch
        {
            '"' => code[(i + 1)..].IndexOf('"') is >= 0 and var n ? i + 1 + n : code.Length - 1,
            '\\' or '_' or '*' => i + 1,
            '[' => code[i..].IndexOf(']') is >= 0 and var n ? i + n : i,
            _ => i,
        };
        return Math.Min(end, code.Length - 1);
    }

    private static void Quote(ReadOnlySpan<char> section, bool isHungarian, StringBuilder result)
    {
        var isNumber = IsNumber(section);
        // A "." or "," behind a word belongs to it: "0 db."
        var afterWord = false;
        for (var i = 0; i < section.Length; i++)
        {
            if (PastLiteral(section, i) is var last && last > i)
            {
                result.Append(section[i..(last + 1)]);
                i = last;
                afterWord = false;
                continue;
            }
            var c = section[i];
            var known = Known(section[i..], isHungarian);
            if (known > 0 || c is 'E' or 'e' && i > 0 && i + 1 < section.Length && section[i + 1] is '+' or '-' && !char.IsLetter(section[i - 1]) && isNumber)
            {
                known = Math.Max(known, 1);
                result.Append(known == 1 ? "E" : section.Slice(i, known).ToString());
                i += known - 1;
                afterWord = false;
                continue;
            }
            if (!char.IsLetter(c))
            {
                var isFigure = c is '0' or '#' or '?' or >= '1' and <= '9';
                var next = i + 1 < section.Length ? section[(i + 1)..].TrimStart(' ') : [];
                if (isNumber && (c == ':' || afterWord && c is '.' or ',' && (next.IsEmpty || next[0] is not ('0' or '#' or '?') || section[i + 1] == ' ') || c == '/' && (afterWord || next.IsEmpty || next[0] is not ('0' or '#' or '?' or >= '1' and <= '9'))))
                {
                    result.Append('\\');
                }
                result.Append(c);
                afterWord &= !isFigure && c == ' ';
                continue;
            }
            if (IsEastern(c))
            {
                // In a date they stand between the parts without any space, and Excel takes them as they are: "yyyy年m月d日".
                result.Append('"').Append(c).Append('"');
                afterWord = true;
                continue;
            }
            var n = 1;
            while (i + n < section.Length && char.IsLetter(section[i + n]) && !IsEastern(section[i + n]) && Known(section[(i + n)..], isHungarian) == 0)
            {
                n++;
            }
            var word = section.Slice(i, n);
            if (!isNumber && (IsDate(word, "ymdhs") || isHungarian && IsDate(word, "éhnópm")))
            {
                result.Append(word);
            }
            else
            {
                result.Append('"').Append(word).Append('"');
                afterWord = true;
            }
            i += n - 1;
        }
    }

    private static bool IsEastern(char c) => c is >= (char)0x2E80 and <= (char)0xD7FF && char.IsLetter(c);

    /// <summary>"General" in the languages people type it in, and what stands for the half of a day.</summary>
    private static int Known(ReadOnlySpan<char> rest, bool isHungarian) =>
        Word(rest) is > 0 and var n ? n : !isHungarian ? 0 : rest.StartsWith("Normál", StringComparison.OrdinalIgnoreCase) ? 6 : rest.StartsWith("Standard", StringComparison.OrdinalIgnoreCase) ? 8 : 0;

    private static bool IsDate(ReadOnlySpan<char> word, string letters)
    {
        // "yyyymmdd" is a date; "én" and "hó" are words, though each of their letters means a part of one.
        if (word.Length > 1 && Run(word) < word.Length && !HasPair(word))
        {
            return false;
        }
        foreach (var c in word)
        {
            if (!letters.Contains(char.ToLowerInvariant(c)))
            {
                return false;
            }
        }
        return true;
    }

    private static bool HasPair(ReadOnlySpan<char> word)
    {
        for (var i = 1; i < word.Length; i++)
        {
            if (char.ToLowerInvariant(word[i]) == char.ToLowerInvariant(word[i - 1]))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>There are places for digits in it that are not those of a part of a second ("ss.00").</summary>
    private static bool IsNumber(ReadOnlySpan<char> section)
    {
        for (var i = 0; i < section.Length; i++)
        {
            if (PastLiteral(section, i) is var last && last > i)
            {
                i = last;
                continue;
            }
            if (section[i] is '0' or '#' or '?')
            {
                var first = i;
                while (first > 0 && section[first - 1] is '0' or '#' or '?' or '.' or ',')
                {
                    first--;
                }
                if (first == i || first == 0 || !char.IsLetter(section[first - 1]) && section[first - 1] != ']')
                {
                    return true;
                }
            }
        }
        return false;
    }
}
