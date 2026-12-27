// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;

namespace Matrix.Sheets.Vba.Run;

/// <summary>
/// Days and times written in a text, read as the macros of Excel read them: "15/3", "1.5" (five past one) and "12a" are some, and in Hungarian
/// "2024.03.15" is none, for there a blank follows the point. Up to six numbers and the name of a month are taken out of the text, with what stands
/// between them; which one is the year, the month and the day is tried in several orders. The rules were found by asking the function of Windows
/// that Excel calls; VbaDayTextTests still compare the two. Nothing a macro does calls Windows itself.
/// </summary>
internal static class VbaDayText
{
    /// <summary>What stands behind a number: blanks only, something that goes with days, something that goes with times, or nothing any more.</summary>
    private enum Gap : byte { Blank, Day, Time }

    private enum Half : byte { None, Morning, Afternoon }

    private readonly record struct Piece(int Number, bool IsMonth, Gap After);

    public static bool TryRead(string text, CultureInfo culture, int thisYear, out double days)
    {
        days = 0;
        // Nothing longer can be one.
        if (text.Length > 200)
        {
            return false;
        }
        var names = culture.DateTimeFormat;
        var order = OrderOf(names);
        // "." belongs to the days in German, only with a blank behind it in Hungarian, and to the times in English.
        var isPoint = names.DateSeparator == ".";
        var isPointed = names.DateSeparator.StartsWith('.') && !isPoint;
        var pieces = new List<Piece>(6);
        var (half, noonAt, isOpen) = (Half.None, -1, false);
        var i = 0;
        while (i < text.Length && char.IsWhiteSpace(text[i]))
        {
            i++;
        }
        var isAhead = false;
        if (i + 2 < text.Length && text[i] is 'a' or 'A' or 'p' or 'P' && text[i + 1] is 'm' or 'M' && char.IsWhiteSpace(text[i + 2]))
        {
            // "PM 5:30"; what follows the numbers counts more. "du. 5:30" is none.
            (half, isAhead) = (text[i] is 'a' or 'A' ? Half.Morning : Half.Afternoon, true);
            i += 2;
            while (i < text.Length && char.IsWhiteSpace(text[i]))
            {
                i++;
            }
            if (i < text.Length && !char.IsAsciiDigit(text[i]))
            {
                return false;
            }
        }
        while (i < text.Length)
        {
            int number;
            var isMonth = false;
            if (char.IsAsciiDigit(text[i]))
            {
                long n = 0;
                while (i < text.Length && char.IsAsciiDigit(text[i]))
                {
                    n = Math.Min(n * 10 + (text[i++] - '0'), 1_000_000);
                }
                number = (int)n;
            }
            else if (Month(text, ref i, names) is > 0 and var month && !pieces.Exists(p => p.IsMonth))
            {
                (number, isMonth) = (month, true);
            }
            else
            {
                return false;
            }
            var blanks = i;
            while (i < text.Length && char.IsWhiteSpace(text[i]))
            {
                i++;
            }
            if (!isMonth && i < text.Length && char.IsLetter(text[i]) && Noon(text, ref i, names) is not Half.None and var noon)
            {
                if (half != Half.None && !isAhead)
                {
                    return false;
                }
                (half, noonAt, isAhead) = (noon, pieces.Count, false);
                while (i < text.Length && char.IsWhiteSpace(text[i]))
                {
                    i++;
                }
                if (i < text.Length && !char.IsAsciiDigit(text[i]) && !char.IsLetter(text[i]))
                {
                    return false;
                }
                pieces.Add(new Piece(number, false, Gap.Blank));
                continue;
            }
            var gap = Gap.Blank;
            if (i < text.Length && text[i] is '.' or ':' or '/' or '-' or ',')
            {
                var c = text[i++];
                var isWide = i == text.Length || char.IsWhiteSpace(text[i]);
                gap = c == ':' || c == '.' && !isPoint && !(isPointed && isWide) ? Gap.Time : Gap.Day;
                while (i < text.Length && char.IsWhiteSpace(text[i]))
                {
                    i++;
                }
                isOpen = i == text.Length;
            }
            else if (i == blanks && i < text.Length)
            {
                // Letters right behind a number, or numbers behind letters.
                return false;
            }
            pieces.Add(new Piece(number, isMonth, gap));
        }
        return Put(pieces, order, half, noonAt, isOpen, culture, thisYear, out days);
    }

    /// <summary>What comes first in the short date of a language.</summary>
    private static char OrderOf(DateTimeFormatInfo names)
    {
        var pattern = names.ShortDatePattern;
        int y = pattern.IndexOf('y', StringComparison.Ordinal), m = pattern.IndexOf('M', StringComparison.Ordinal), d = pattern.IndexOf('d', StringComparison.Ordinal);
        return y < m ? 'y' : m < d ? 'm' : 'd';
    }

    /// <summary>The name of a month, or its beginning from three letters on; with the full stop of a short one, when a blank follows.</summary>
    private static int Month(string text, ref int i, DateTimeFormatInfo names)
    {
        var end = i;
        while (end < text.Length && char.IsLetter(text[end]))
        {
            end++;
        }
        var word = text[i..end];
        if (word.Length < 2)
        {
            return 0;
        }
        for (var m = 1; m <= 12; m++)
        {
            var (name, brief) = (names.GetMonthName(m), names.GetAbbreviatedMonthName(m));
            var isBrief = word.Equals(brief.TrimEnd('.'), StringComparison.OrdinalIgnoreCase);
            if (!isBrief && !(word.Length > 2 && name.StartsWith(word, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }
            i = end;
            if (i < text.Length && text[i] == '.' && (i + 1 == text.Length || char.IsWhiteSpace(text[i + 1])) && !names.DateSeparator.StartsWith('.'))
            {
                i++;
            }
            return m;
        }
        return 0;
    }

    private static Half Noon(string text, ref int i, DateTimeFormatInfo names)
    {
        foreach (var (word, half) in new[] { (names.AMDesignator, Half.Morning), (names.PMDesignator, Half.Afternoon), ("AM", Half.Morning), ("PM", Half.Afternoon), ("a", Half.Morning), ("p", Half.Afternoon) })
        {
            if (word.Length > 0 && string.Compare(text, i, word, 0, word.Length, StringComparison.OrdinalIgnoreCase) == 0 && (i + word.Length == text.Length || !char.IsLetter(text[i + word.Length])))
            {
                i += word.Length;
                return half;
            }
        }
        return Half.None;
    }

    private static bool Put(List<Piece> all, char order, Half half, int noonAt, bool isOpen, CultureInfo culture, int thisYear, out double days)
    {
        days = 0;
        if (isOpen)
        {
            // The last sign has nothing behind it: "15-3-5:" is a day all the same.
            all[^1] = all[^1] with { After = Gap.Blank };
        }
        // Numbers with ":" or "." between them are the time, or one with "PM" behind it.
        var first = all.FindIndex(p => p.After == Gap.Time);
        var last = first;
        while (last >= 0 && last < all.Count && all[last].After == Gap.Time)
        {
            last++;
        }
        if (first < 0 && noonAt >= 0)
        {
            first = last = noonAt;
        }
        if (first >= 0 && (last >= all.Count || last - first > 2 || noonAt >= 0 && noonAt != last || all.Skip(last).Any(p => p.After == Gap.Time)))
        {
            return false;
        }
        // In Hungarian a point stands behind the day, too: "2024. 3. 5."
        static bool IsWhole(List<Piece> p) => p is [_, _, { IsMonth: false }] && (p[1].After == Gap.Day || p[0].IsMonth || p[1].IsMonth);
        var (day, time) = (all, 0.0);
        if (first >= 0)
        {
            if (first > 0 && last < all.Count - 1 || all.Skip(first).Take(last - first + 1).Any(p => p.IsMonth) || last < all.Count - 1 && all[last].After != Gap.Blank
                || first > 0 && !(all[first - 1].After == Gap.Blank || order == 'y' && all[first - 1].After == Gap.Day && IsWhole(all.GetRange(0, first))))
            {
                return false;
            }
            int hour = all[first].Number, minute = last > first ? all[first + 1].Number : 0, second = last > first + 1 ? all[last].Number : 0;
            if (hour > 23 || minute > 59 || second > 59 || isOpen && last == all.Count - 1)
            {
                return false;
            }
            // "PM" in front of everything means nothing when a day of two numbers comes between it and the time.
            half = noonAt < 0 && first == 2 ? Half.None : half;
            hour = half == Half.Afternoon && hour < 12 ? hour + 12 : half == Half.Morning && hour == 12 ? 0 : hour;
            time = (hour * 3600 + minute * 60 + second) / 86400.0;
            day = first == 0 ? all.GetRange(last + 1, all.Count - last - 1) : all.GetRange(0, first);
            if (day.Count == 0)
            {
                days = time;
                return true;
            }
        }
        if (isOpen && !(order == 'y' && IsWhole(day)))
        {
            return false;
        }
        if (day.Count is not (2 or 3) || Day(day, order, culture, thisYear) is not { } date)
        {
            return false;
        }
        var whole = (date - new DateTime(1899, 12, 30)).TotalDays;
        days = whole < 0 ? whole - time : whole + time;
        return true;
    }

    private static DateTime? Day(List<Piece> p, char order, CultureInfo culture, int thisYear)
    {
        DateTime? Try(int year, int month, int day)
        {
            year = year < 100 ? culture.Calendar.ToFourDigitYear(year) : year;
            return year is >= 100 and <= 9999 && month is >= 1 and <= 12 && day >= 1 && day <= DateTime.DaysInMonth(year, month) ? new DateTime(year, month, day) : null;
        }
        if (p.FindIndex(x => x.IsMonth) is >= 0 and var at)
        {
            var month = p[at].Number;
            var rest = p.Where(x => !x.IsMonth).Select(x => x.Number).ToList();
            return rest is [var one] ? Try(thisYear, month, one) ?? Try(one, month, 1)
                : order == 'y' ? Try(rest[0], month, rest[1]) ?? Try(rest[1], month, rest[0]) : Try(rest[1], month, rest[0]) ?? Try(rest[0], month, rest[1]);
        }
        var (a, b) = (p[0].Number, p[1].Number);
        if (p.Count == 2)
        {
            return (order == 'd' ? Try(thisYear, b, a) ?? Try(thisYear, a, b) : Try(thisYear, a, b) ?? Try(thisYear, b, a)) ?? Try(a, b, 1) ?? Try(b, a, 1);
        }
        var c = p[2].Number;
        return order switch
        {
            'm' => Try(c, a, b) ?? Try(a, b, c) ?? Try(c, b, a),
            'd' => Try(c, b, a) ?? Try(a, b, c) ?? Try(c, a, b),
            _ => Try(a, b, c) ?? Try(c, a, b) ?? Try(c, b, a),
        };
    }
}
