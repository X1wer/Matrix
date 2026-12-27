// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using Matrix.Sheets.Formats;

namespace Matrix.Sheets.Vba.Run;

/// <summary>"Format", and reckoning with days.</summary>
internal static partial class VbaFormat
{
    /// <summary>The number a text begins with; blanks in it do not count.</summary>
    public static double Val(string text)
    {
        var s = new string([.. text.Where(c => c is not (' ' or '\t' or '\n' or '\r'))]);
        if (s.StartsWith('&'))
        {
            var end = 2;
            if (s.Length > 1 && s[1] is >= '0' and <= '7')
            {
                s = "&O" + s[1..];
            }
            while (end < s.Length && (s[1] is 'h' or 'H' ? char.IsAsciiHexDigit(s[end]) : s[end] is >= '0' and <= '7'))
            {
                end++;
            }
            if (!VbaConvert.TryBits(s[..Math.Min(end, s.Length)], out var n))
            {
                return 0;
            }
            // Only 32 bits count here. With "&" behind it, it is a number of the long kind.
            return n is > 32767 and <= 65535 && !(end < s.Length && s[end] == '&') ? (double)unchecked((short)n) : unchecked((int)(uint)n);
        }
        var i = s.Length > 0 && s[0] is '+' or '-' ? 1 : 0;
        while (i < s.Length && (char.IsAsciiDigit(s[i]) || s[i] == '.' && !s.AsSpan(0, i).Contains('.')))
        {
            i++;
        }
        if (i < s.Length && s[i] is 'e' or 'E' or 'd' or 'D')
        {
            var j = i + 1 < s.Length && s[i + 1] is '+' or '-' ? i + 2 : i + 1;
            var from = j;
            while (j < s.Length && char.IsAsciiDigit(s[j]))
            {
                j++;
            }
            i = j > from ? j : i;
        }
        return double.TryParse(s.AsSpan(0, i).ToString().Replace('d', 'e').Replace('D', 'e'), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? double.IsFinite(d) ? d : throw new VbaError(6) : 0;
    }

    // ---- Format ----

    public static string Format(VbaConvert convert, object? value, string format, int firstDay = 1, int firstWeek = 1)
    {
        if (value is "")
        {
            return "";
        }
        if (value is null or VbaNull)
        {
            // Only a fourth part says something about nothing.
            return format.Contains(';', StringComparison.Ordinal) && SectionsOf(format) is { Count: > 3 } all ? string.Concat(all[3].Pieces.Select(p => p.Text)) : "";
        }
        if (value is VbaArray or VbaErrorValue)
        {
            throw new VbaError(13);
        }
        if (format.Length == 0)
        {
            return convert.ToText(value);
        }
        if (format.Length > 1000)
        {
            throw new VbaError(5);
        }
        var named = Named(convert, value, format.Trim().ToLowerInvariant());
        if (named is not null)
        {
            return named;
        }
        if (format.IndexOfAny(['@', '&', '<', '>', '!']) >= 0 && !HasDigits(format))
        {
            return OfText(convert.ToText(value), format, convert.Culture);
        }
        // A day has one way to be written; what follows a semicolon is for numbers.
        var only = FirstPart(format);
        var isDate = IsForDate(only);
        format = isDate ? only : format;
        if (value is string s)
        {
            // A text that is a number or a date is taken as one.
            value = isDate && convert.TryDate(s, out var date) ? date : convert.TryNumber(s, out var number) ? number : convert.TryDate(s, out date) ? date : value;
            if (value is string)
            {
                return s;
            }
        }
        if (isDate)
        {
            return OfDate(convert.ToDate(value), format, convert.Culture, firstDay, firstWeek);
        }
        return OfNumber(convert.ToDouble(value), format, convert.Culture);
    }

    private static string? Named(VbaConvert convert, object? value, string name)
    {
        var c = convert.Culture;
        if (name is not ("general number" or "currency" or "fixed" or "standard" or "percent" or "scientific" or "yes/no" or "true/false" or "on/off" or "general date" or "long date" or "medium date" or "short date" or "long time" or "medium time" or "short time"))
        {
            return null;
        }
        if (name == "general number" && value is not string)
        {
            return convert.Number(convert.ToDouble(value));
        }
        double number = 0;
        if (value is string s && !convert.TryNumber(s, out number))
        {
            if (!convert.TryDate(s, out var day))
            {
                return s;
            }
            number = day.Days;
        }
        number = value is string ? number : convert.ToDouble(value);
        DateTime When() => VbaConvert.Moment(convert.ToDate(number));
        string Said(double d, int places, bool grouped, string behind = "") => Plain(d, places, grouped, c.NumberFormat, out var isZero) is var text && d < 0 && !isZero ? "-" + text + behind : text + behind;
        return name switch
        {
            "general number" => convert.ToText(value),
            "currency" => Money(number, c.NumberFormat.CurrencyDecimalDigits, c),
            "fixed" => Said(number, 2, false),
            "standard" => Said(number, 2, true),
            "percent" => Said(number * 100, 2, false, "%"),
            "scientific" => OfNumber(number, "0.00E+00", c),
            "yes/no" => number != 0 ? Word("Yes", "Igen") : Word("No", "Nem"),
            "true/false" => number != 0 ? Word("True", "Igaz") : Word("False", "Hamis"),
            "on/off" => number != 0 ? Word("On", "Be") : Word("Off", "Ki"),
            "general date" => convert.DateText(convert.ToDate(number), true),
            "long date" => When().ToString("D", c),
            "medium date" => Medium(When()),
            "short date" => When().ToString("d", c),
            "long time" => When().ToString("T", c),
            "medium time" => When().ToString("hh:mm tt", c),
            _ => When().ToString("HH:mm", CultureInfo.InvariantCulture),
        };

        string Medium(DateTime t) => t.ToString("dd-", c) + ShortMonth(c.DateTimeFormat, t.Month) + t.ToString("-yy", c);
        string Word(string en, string hu) => c.TwoLetterISOLanguageName == "hu" ? hu : en;
    }

    /// <summary>With the sign of money, and halves going away from 0.</summary>
    /// <param name="d">The sum.</param>
    /// <param name="places">Digits behind the decimal sign.</param>
    /// <param name="c">The language.</param>
    /// <param name="parens">A minus as parentheses; null for the way of the language.</param>
    /// <param name="leading">A 0 before the decimal sign.</param>
    /// <param name="grouped">With something between the thousands.</param>
    internal static string Money(double d, int places, CultureInfo c, bool? parens = null, bool leading = true, bool grouped = true)
    {
        var way = (NumberFormatInfo)c.NumberFormat.Clone();
        (way.NumberDecimalSeparator, way.NumberGroupSeparator) = (way.CurrencyDecimalSeparator, way.CurrencyGroupSeparator);
        var text = Plain(d, places, grouped, way, out var isZero, leading);
        // The language says where its sign stands: asked with a number of one digit.
        way.CurrencyDecimalDigits = 0;
        var isLess = d < 0 && !isZero;
        var pattern = (isLess && parens != true ? -1 : 1).ToString("C", way);
        pattern = isLess && parens == false && pattern.Contains('(', StringComparison.Ordinal) ? "-" + 1.ToString("C", way) : pattern;
        var at = pattern.IndexOf('1', StringComparison.Ordinal);
        pattern = string.Concat(pattern.AsSpan(0, at), text, pattern.AsSpan(at + 1));
        return isLess && parens == true ? "(" + pattern + ")" : pattern;
    }

    /// <summary>What is written in the format as it is: after a backslash, or between quotes. Gives where it ends.</summary>
    private static int Literal(string format, int i, StringBuilder? into)
    {
        if (format[i] == '\\')
        {
            into?.Append(i + 1 < format.Length ? format[i + 1].ToString() : "");
            return i + 2;
        }
        if (format[i] == '"')
        {
            var end = format.IndexOf('"', i + 1);
            end = end < 0 ? format.Length : end;
            into?.Append(format, i + 1, end - i - 1);
            return end + 1;
        }
        return i;
    }

    private static bool HasDigits(string format)
    {
        for (var i = 0; i < format.Length;)
        {
            if (Literal(format, i, null) is var next && next != i)
            {
                i = next;
                continue;
            }
            if (format[i++] is '0' or '#')
            {
                return true;
            }
        }
        return false;
    }

    private static string FirstPart(string format)
    {
        for (var i = 0; i < format.Length;)
        {
            if (format[i] == ';')
            {
                return format[..i];
            }
            i = Literal(format, i, null) is var next && next != i ? next : i + 1;
        }
        return format;
    }

    private static bool IsForDate(string format)
    {
        for (var i = 0; i < format.Length;)
        {
            if (Literal(format, i, null) is var next && next != i)
            {
                i = next;
                continue;
            }
            switch (char.ToLowerInvariant(format[i++]))
            {
                case '0' or '#':
                    return false;
                case ':' or '/' or 'd' or 'm' or 'y' or 'h' or 'n' or 's' or 'q' or 'w' or 'c':
                case 't' when format.AsSpan(i - 1).StartsWith("ttttt", StringComparison.OrdinalIgnoreCase):
                    return true;
                case '[' when format.IndexOf(']', i) is >= 0 and var end:
                    i = end + 1;
                    break;
            }
        }
        return false;
    }

    private static string OfDate(VbaDate date, string format, CultureInfo culture, int firstDay = 1, int firstWeek = 1)
    {
        var t = VbaConvert.Moment(date);
        var names = culture.DateTimeFormat;
        var half = format.Contains("am/pm", StringComparison.OrdinalIgnoreCase) || format.Contains("a/p", StringComparison.OrdinalIgnoreCase) || format.Contains("ampm", StringComparison.OrdinalIgnoreCase);
        var sb = new StringBuilder();
        var afterHour = false;
        string Two(int n) => n.ToString("00", CultureInfo.InvariantCulture);
        string One(int n) => n.ToString(CultureInfo.InvariantCulture);
        for (var i = 0; i < format.Length;)
        {
            if (Literal(format, i, sb) is var next && next != i)
            {
                i = next;
                continue;
            }
            var c = char.ToLowerInvariant(format[i]);
            if (c == '[' && format.IndexOf(']', i) is >= 0 and var closed)
            {
                // Colours and the like mean something in cells only.
                i = closed + 1;
                continue;
            }
            if (c == '*')
            {
                i += 2;
                continue;
            }
            if (c == 'a')
            {
                var (length, am, pm) = format.AsSpan(i).StartsWith("am/pm", StringComparison.OrdinalIgnoreCase) ? (5, "AM", "PM") : format.AsSpan(i).StartsWith("ampm", StringComparison.OrdinalIgnoreCase) ? (4, names.AMDesignator, names.PMDesignator) : format.AsSpan(i).StartsWith("a/p", StringComparison.OrdinalIgnoreCase) ? (3, "A", "P") : (0, "", "");
                if (length > 0)
                {
                    var text = t.Hour < 12 ? am : pm;
                    sb.Append(char.IsLower(format[i]) ? text.ToLowerInvariant() : text);
                    i += length;
                    continue;
                }
            }
            var count = 1;
            while (i + count < format.Length && char.ToLowerInvariant(format[i + count]) == c)
            {
                count++;
            }
            i += count;
            var hour = half ? (t.Hour + 11) % 12 + 1 : t.Hour;
            switch (c)
            {
                case 'd':
                    sb.Append(count switch { 1 => One(t.Day), 2 => Two(t.Day), 3 => names.GetAbbreviatedDayName(t.DayOfWeek), 4 => names.GetDayName(t.DayOfWeek), 5 => t.ToString("d", culture), _ => t.ToString("D", culture) });
                    break;
                case 'm' when afterHour && count <= 2:
                    sb.Append(count == 1 ? One(t.Minute) : Two(t.Minute));
                    afterHour = false;
                    break;
                case 'm':
                    sb.Append(count switch { 1 => One(t.Month), 2 => Two(t.Month), 3 => ShortMonth(names, t.Month), _ => names.GetMonthName(t.Month) });
                    break;
                case 'y':
                    sb.Append(count switch { 1 => One(t.DayOfYear), 2 => Two(t.Year % 100), 3 => Two(t.Year % 100) + One(t.DayOfYear), _ => t.Year.ToString("0000", CultureInfo.InvariantCulture) });
                    break;
                case 'h':
                    sb.Append(count == 1 ? One(hour) : Two(hour));
                    afterHour = true;
                    break;
                case 'n':
                    sb.Append(count == 1 ? One(t.Minute) : Two(t.Minute));
                    break;
                case 's':
                    sb.Append(count == 1 ? One(t.Second) : Two(t.Second));
                    break;
                case 'q':
                    sb.Append(One((t.Month + 2) / 3));
                    break;
                case 'w':
                    sb.Append(One(count == 1 ? Weekday(t, firstDay) : Part("ww", t, firstDay, firstWeek)));
                    break;
                case 'c' when count == 1:
                    sb.Append(new VbaConvert(culture).DateText(date));
                    break;
                case 't' when count == 5:
                    sb.Append(t.ToString("T", culture));
                    break;
                case '/':
                    sb.Append(names.DateSeparator);
                    break;
                default:
                    sb.Append(format, i - count, count);
                    break;
            }
            afterHour &= c is 'h' or not (>= 'a' and <= 'z');
        }
        return sb.ToString();
    }

    private static string OfText(string text, string format, CultureInfo culture)
    {
        if (format.Contains('<', StringComparison.Ordinal))
        {
            text = text.ToLower(culture);
        }
        else if (format.Contains('>', StringComparison.Ordinal))
        {
            text = text.ToUpper(culture);
        }
        var places = 0;
        for (var i = 0; i < format.Length;)
        {
            i = Literal(format, i, null) is var next && next != i ? next : i + (format[i] is '@' or '&' && places++ >= 0 ? 1 : 1);
        }
        if (places == 0)
        {
            return text;
        }
        // The letters go into the places from the right; with "!" from the left. When there are more of them than places, the last place takes the rest, and with "!"
        // only the last ones are written.
        var fromLeft = format.Contains('!', StringComparison.Ordinal);
        var sb = new StringBuilder();
        var ahead = places - text.Length;
        if (fromLeft && ahead < 0)
        {
            text = text[^places..];
        }
        var left = places;
        var at = 0;
        var place = 0;
        for (var i = 0; i < format.Length;)
        {
            if (Literal(format, i, sb) is var next && next != i)
            {
                i = next;
                continue;
            }
            var c = format[i++];
            if (c is '@' or '&')
            {
                left--;
                var isFilled = fromLeft ? place < text.Length : place >= ahead;
                place++;
                sb.Append(isFilled ? text[at++].ToString() : c == '@' ? " " : "");
                if (left == 0 && at < text.Length)
                {
                    sb.Append(text, at, text.Length - at);
                    at = text.Length;
                }
            }
            else if (c is not ('<' or '>' or '!'))
            {
                sb.Append(c);
            }
        }
        return sb.ToString();
    }

    /// <summary>"jan", also where the language has a full stop behind it.</summary>
    internal static string ShortMonth(DateTimeFormatInfo names, int month) => names.GetAbbreviatedMonthName(month).TrimEnd('.');

    // ---- Days ----

    /// <summary>1 for the first day of the week.</summary>
    /// <param name="day">The day.</param>
    /// <param name="first">Which one that is: 1 for Sunday.</param>
    public static int Weekday(DateTime day, int first) => ((int)day.DayOfWeek - (first - 1) + 7) % 7 + 1;

    /// <summary>A day by its numbers; the 14th month is the second one of the next year.</summary>
    public static VbaDate Day(int year, int month, int day, CultureInfo culture)
    {
        try
        {
            // First the months, then what a year of two digits means, then the days.
            var months = checked(year * 12L + month - 1);
            var (y, m) = ((int)Math.Floor(months / 12.0), (int)(((months % 12) + 12) % 12));
            y = y is >= 0 and < 100 ? culture.Calendar.ToFourDigitYear(y) : y < 0 ? y + 2000 : y;
            var made = new DateTime(y, m + 1, 1).AddDays(day - 1.0);
            return made.Year >= 100 ? VbaConvert.DateOf(made) : throw new VbaError(5);
        }
        catch (Exception e) when (e is ArgumentOutOfRangeException or OverflowException)
        {
            throw new VbaError(5);
        }
    }

    public static VbaDate Add(string interval, double count, VbaDate to)
    {
        var t = VbaConvert.Moment(to);
        var n = Math.Truncate(count);
        try
        {
            return VbaConvert.DateOf(interval.ToLowerInvariant() switch
            {
                "yyyy" => t.AddMonths(checked((int)n * 12)),
                "q" => t.AddMonths(checked((int)n * 3)),
                "m" => t.AddMonths(checked((int)n)),
                "d" or "y" or "w" => t.AddDays(n),
                "ww" => t.AddDays(n * 7),
                "h" => t.AddSeconds(n * 3600),
                "n" => t.AddSeconds(n * 60),
                "s" => t.AddSeconds(n),
                _ => throw new VbaError(5),
            });
        }
        catch (Exception e) when (e is ArgumentOutOfRangeException or OverflowException)
        {
            throw new VbaError(5);
        }
    }

    public static object Difference(string interval, VbaDate from, VbaDate to, int firstDay)
    {
        DateTime a = VbaConvert.Moment(from), b = VbaConvert.Moment(to);
        long Seconds(DateTime t) => t.Ticks / TimeSpan.TicksPerSecond;
        long Week(DateTime t) => (t.Date.AddDays(1 - Weekday(t, firstDay)) - DateTime.MinValue).Days / 7;
        var n = interval.ToLowerInvariant() switch
        {
            "yyyy" => b.Year - a.Year,
            "q" => (b.Year * 4 + (b.Month - 1) / 3) - (a.Year * 4 + (a.Month - 1) / 3),
            "m" => (b.Year * 12 + b.Month) - (a.Year * 12 + a.Month),
            "d" or "y" => (b.Date - a.Date).Days,
            // Whole weeks between the two days.
            "w" => (b.Date - a.Date).Days / 7,
            // How often a new week begins between them.
            "ww" => Week(b) - Week(a),
            "h" => Seconds(b) / 3600 - Seconds(a) / 3600,
            "n" => Seconds(b) / 60 - Seconds(a) / 60,
            "s" => Seconds(b) - Seconds(a),
            _ => throw new VbaError(5),
        };
        return n is >= int.MinValue and <= int.MaxValue ? (object)(int)n : (double)n;
    }

    /// <param name="t">The day.</param>
    /// <param name="firstDay">With which day a week begins; 1 is Sunday.</param>
    /// <param name="firstWeek">The first week of a year is the one with 1 January (1), with four days in it (2), or the first whole one (3).</param>
    private static int Week(DateTime t, int firstDay, int firstWeek)
    {
        if (firstWeek is not (2 or 3))
        {
            return new GregorianCalendar().GetWeekOfYear(t, CalendarWeekRule.FirstDay, (DayOfWeek)(firstDay - 1));
        }
        // A week belongs to the year of its fourth day, or of its first one: measured in Excel for the turns of fifty years.
        var begin = t.Date.AddDays(-(Weekday(t, firstDay) - 1));
        var counts = begin.AddDays(firstWeek == 2 ? 3 : 0);
        return (counts.DayOfYear - 1) / 7 + 1;
    }

    public static int Part(string interval, DateTime t, int firstDay, int firstWeek) => interval.ToLowerInvariant() switch
    {
        "yyyy" => t.Year,
        "q" => (t.Month + 2) / 3,
        "m" => t.Month,
        "y" => t.DayOfYear,
        "d" => t.Day,
        "w" => Weekday(t, firstDay),
        "ww" => Week(t, firstDay, firstWeek),
        "h" => t.Hour,
        "n" => t.Minute,
        "s" => t.Second,
        _ => throw new VbaError(5),
    };
}
