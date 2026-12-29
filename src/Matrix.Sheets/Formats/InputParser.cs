// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text.RegularExpressions;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Formats;

/// <summary>What the user typed, understood: the value and the format that goes with the way it was written.</summary>
public readonly record struct Parsed(CellValue Value, string? Format = null, bool Quoted = false);

/// <summary>Turns typed text into numbers, dates, times, percents and amounts of money, in the way of the user's language.</summary>
public static partial class InputParser
{
    public static Parsed Parse(string input, CultureInfo culture, bool date1904 = false, DateTime? today = null)
    {
        if (input.StartsWith('\''))
        {
            return new Parsed(input[1..], null, true);
        }
        var s = input.Trim();
        if (s.Length == 0)
        {
            return new Parsed(input.Length == 0 ? CellValue.Empty : input);
        }
        var hu = culture.TwoLetterISOLanguageName == "hu";
        if (s.Equals("TRUE", StringComparison.OrdinalIgnoreCase) || hu && s.Equals("IGAZ", StringComparison.OrdinalIgnoreCase))
        {
            return new Parsed(true);
        }
        if (s.Equals("FALSE", StringComparison.OrdinalIgnoreCase) || hu && s.Equals("HAMIS", StringComparison.OrdinalIgnoreCase))
        {
            return new Parsed(false);
        }
        if (s[0] == '#' && Errors.TryParse(s, out var error))
        {
            return new Parsed(error);
        }
        if (!s.Any(char.IsAsciiDigit) || s.Length > 60)
        {
            return new Parsed(input);
        }
        if (Number(s, culture) is { } n)
        {
            return n;
        }
        if (DateOrTime(s, culture, today ?? DateTime.Today) is { } d)
        {
            return date1904 && d.Value.Number >= Serial.Offset1904 ? d with { Value = d.Value.Number - Serial.Offset1904 } : d;
        }
        return new Parsed(input);
    }

    /// <summary>A text used where a number is needed: "12", "5%" and "2026-01-31" are numbers, "alma" is not.</summary>
    public static bool TryNumber(string text, CultureInfo culture, bool date1904, out double number)
    {
        var v = text.StartsWith('\'') ? CellValue.Empty : Parse(text, culture, date1904).Value;
        number = v.Number;
        return v.IsNumber;
    }

    // Money: the mark, and the format it gives without and with decimals.
    private static readonly (string Mark, string Whole, string Decimals)[] Money =
    [
        ("Ft", "#,##0\\ \"Ft\"", "#,##0.00\\ \"Ft\""),
        ("HUF", "#,##0\\ \"HUF\"", "#,##0.00\\ \"HUF\""),
        ("EUR", "#,##0\\ \"EUR\"", "#,##0.00\\ \"EUR\""),
        ("USD", "#,##0\\ \"USD\"", "#,##0.00\\ \"USD\""),
        ("€", "#,##0\\ \"€\"", "#,##0.00\\ \"€\""),
        ("$", "\"$\"#,##0", "\"$\"#,##0.00"),
        ("£", "\"£\"#,##0", "\"£\"#,##0.00"),
    ];

    private static Parsed? Number(string s, CultureInfo culture)
    {
        var negative = false;
        if (s.StartsWith('(') && s.EndsWith(')'))
        {
            negative = true;
            s = s[1..^1].Trim();
        }
        string? whole = null, decimals = null;
        foreach (var m in Money)
        {
            var mark = s.EndsWith(m.Mark, StringComparison.OrdinalIgnoreCase) ? s[..^m.Mark.Length] : s.StartsWith(m.Mark, StringComparison.OrdinalIgnoreCase) ? s[m.Mark.Length..]
                : s.StartsWith("-" + m.Mark, StringComparison.OrdinalIgnoreCase) ? "-" + s[(m.Mark.Length + 1)..] : null;
            if (mark is not null)
            {
                s = mark.Trim();
                (whole, decimals) = (m.Whole, m.Decimals);
                break;
            }
        }
        var percent = false;
        if (whole is null && (s.EndsWith('%') || s.StartsWith('%')))
        {
            percent = true;
            s = s.Trim('%').Trim();
        }
        if (s.Length == 0)
        {
            return null;
        }
        if (s[0] is '-' or '+' || s[0] == 0x2212)
        {
            negative ^= s[0] != '+';
            s = s[1..].Trim();
        }
        var mixed = MixedFraction().Match(s);
        if (mixed.Success && !percent && whole is null && int.TryParse(mixed.Groups[3].Value, out var den) && den > 0)
        {
            var v = double.Parse(mixed.Groups[1].Value, CultureInfo.InvariantCulture) + double.Parse(mixed.Groups[2].Value, CultureInfo.InvariantCulture) / den;
            return new Parsed(negative ? -v : v, den < 10 ? "# ?/?" : "# ??/??");
        }
        var hu = culture.TwoLetterISOLanguageName == "hu";
        var match = (hu ? HungarianNumber() : EnglishNumber()).Match(s);
        if (!match.Success)
        {
            // A decimal point is understood in Hungarian too, as long as it cannot be anything else.
            match = hu ? PointNumber().Match(s) : match;
            if (!match.Success)
            {
                return null;
            }
        }
        var digits = match.Groups["w"].Value;
        if (digits.Length == 0 && match.Groups["f"].Length == 0)
        {
            // "E12" and "e5" are codes; a number has a digit before its exponent.
            return null;
        }
        var grouped = digits.Any(c => !char.IsAsciiDigit(c));
        digits = string.Concat(digits.Where(char.IsAsciiDigit));
        var fraction = match.Groups["f"].Value;
        var exponent = match.Groups["e"].Value;
        if (!double.TryParse($"{(digits.Length == 0 ? "0" : digits)}.{(fraction.Length == 0 ? "0" : fraction)}{exponent}", NumberStyles.Float, CultureInfo.InvariantCulture, out var n) || !double.IsFinite(n))
        {
            return null;
        }
        n = negative ? -n : n;
        if (percent)
        {
            return new Parsed(Percent(n), fraction.Length > 0 ? "0.00%" : "0%");
        }
        var format = whole is not null ? fraction.Length > 0 ? decimals : whole : exponent.Length > 0 ? "0.00E+00" : grouped ? fraction.Length > 0 ? "#,##0.00" : "#,##0" : null;
        return new Parsed(n, format);
    }

    /// <summary>The hundredth part of a number, without the last digit going astray (7% is 0.07); very large ones do not fit into a decimal.</summary>
    internal static double Percent(double n) => Math.Abs(n) < 1e15 ? (double)((decimal)n / 100) : n / 100;

    [GeneratedRegex(@"^(?<w>\d{1,3}(?:\p{Zs}\d{3})+|\d*)(?:,(?<f>\d*))?(?<e>[eE][+-]?\d{1,3})?$")]
    private static partial Regex HungarianNumber();

    [GeneratedRegex(@"^(?<w>\d+)\.(?<f>\d+)(?<e>[eE][+-]?\d{1,3})?$")]
    private static partial Regex PointNumber();

    [GeneratedRegex(@"^(?<w>\d{1,3}(?:,\d{3})+|\d*)(?:\.(?<f>\d*))?(?<e>[eE][+-]?\d{1,3})?$")]
    private static partial Regex EnglishNumber();

    [GeneratedRegex(@"^(\d+) (\d{1,4})/(\d{1,4})$")]
    private static partial Regex MixedFraction();

    [GeneratedRegex(@"^(?<h>\d{1,4}):(?<m>\d{1,2})(?::(?<s>\d{1,2})(?:[.,](?<f>\d{1,3}))?)?(?:\s*(?<ap>am|pm|de\.?|du\.?|a|p))?$", RegexOptions.IgnoreCase)]
    private static partial Regex Time();

    [GeneratedRegex(@"^(?<y>\d{4})\s*(?<sep>[.\-/])\s*(?<m>\d{1,2})\s*\k<sep>\s*(?<d>\d{1,2})\.?$")]
    private static partial Regex YearFirst();

    [GeneratedRegex(@"^(?<m>\d{1,2})\s*\.\s*(?<d>\d{1,2})\s*\.$")]
    private static partial Regex HungarianShort();

    [GeneratedRegex(@"^(?<m>\d{1,2})[/\-](?<d>\d{1,2})(?:[/\-](?<y>\d{4}|\d{2}))?$")]
    private static partial Regex MonthFirst();

    [GeneratedRegex(@"^(?:(?<y>\d{4})\.?\s*)?(?<n>\p{L}{3,})\.?\s*(?<d>\d{1,2})\.?(?:,?\s*(?<y>\d{4}))?$")]
    private static partial Regex NameFirst();

    [GeneratedRegex(@"^(?<d>\d{1,2})[\s\-](?<n>\p{L}{3,})\.?(?:[\s\-](?<y>\d{4}|\d{2}))?$")]
    private static partial Regex DayFirst();

    [GeneratedRegex(@"^(?<y>\d{4})\.?\s*(?<n>\p{L}{3,})\.?$")]
    private static partial Regex YearAndName();

    private static Parsed? DateOrTime(string s, CultureInfo culture, DateTime today)
    {
        if (TimeOf(s) is { } t)
        {
            return t;
        }
        // Date and time: the time is after the last space (or before "AM").
        for (var i = s.IndexOf(' '); i > 0; i = s.IndexOf(' ', i + 1))
        {
            if (DateOf(s[..i].Trim(), culture, today) is { } d && TimeOf(s[(i + 1)..].Trim()) is { } t2 && t2.Value.Number < 1)
            {
                return new Parsed(d.Value.Number + t2.Value.Number, BuiltInFormats.ShortDateTime);
            }
        }
        return DateOf(s, culture, today);
    }

    private static Parsed? TimeOf(string s)
    {
        var m = Time().Match(s);
        if (!m.Success)
        {
            return null;
        }
        int h = int.Parse(m.Groups["h"].Value, CultureInfo.InvariantCulture), min = int.Parse(m.Groups["m"].Value, CultureInfo.InvariantCulture);
        var sec = m.Groups["s"].Success ? int.Parse(m.Groups["s"].Value, CultureInfo.InvariantCulture) : 0;
        var frac = m.Groups["f"].Success ? double.Parse("0." + m.Groups["f"].Value, CultureInfo.InvariantCulture) : 0;
        if (min > 59 || sec > 59 || h > 9999)
        {
            return null;
        }
        var ap = m.Groups["ap"].Value.ToLowerInvariant();
        if (ap.Length > 0)
        {
            if (h is < 1 or > 12)
            {
                return null;
            }
            h = h % 12 + (ap[0] == 'p' || ap.StartsWith("du", StringComparison.Ordinal) ? 12 : 0);
        }
        var format = h > 24 ? "[h]:mm:ss" : ap.Length > 0 ? m.Groups["s"].Success ? "h:mm:ss AM/PM" : "h:mm AM/PM" : m.Groups["s"].Success ? "h:mm:ss" : "h:mm";
        return new Parsed((h * 3600 + min * 60 + sec + frac) / 86400.0, format);
    }

    private static Parsed? DateOf(string s, CultureInfo culture, DateTime today)
    {
        var hu = culture.TwoLetterISOLanguageName == "hu";
        static int Int(Group g) => int.Parse(g.Value, CultureInfo.InvariantCulture);
        static int Year(Group g, int missing) => !g.Success ? missing : g.Value.Length == 2 ? Int(g) + (Int(g) < 30 ? 2000 : 1900) : Int(g);
        Parsed? Make(int y, int m, int d, string format) =>
            m is >= 1 and <= 12 && y is >= 1900 and <= 9999 && d >= 1 && d <= DateTime.DaysInMonth(y, m) ? new Parsed(Serial.From(new DateTime(y, m, d)), format) : null;

        var x = YearFirst().Match(s);
        if (x.Success)
        {
            return Make(Int(x.Groups["y"]), Int(x.Groups["m"]), Int(x.Groups["d"]), BuiltInFormats.ShortDate);
        }
        x = HungarianShort().Match(s);
        if (x.Success && hu)
        {
            return Make(today.Year, Int(x.Groups["m"]), Int(x.Groups["d"]), "[$-40E]mmm\\ d\\.");
        }
        x = MonthFirst().Match(s);
        if (x.Success)
        {
            return Make(Year(x.Groups["y"], today.Year), Int(x.Groups["m"]), Int(x.Groups["d"]), x.Groups["y"].Success ? BuiltInFormats.ShortDate : hu ? "[$-40E]mmm\\ d\\." : "d-mmm");
        }
        x = NameFirst().Match(s);
        if (x.Success && MonthByName(x.Groups["n"].Value, culture) is { } m1)
        {
            return Make(Year(x.Groups["y"], today.Year), m1, Int(x.Groups["d"]), x.Groups["y"].Success ? BuiltInFormats.ShortDate : hu ? "[$-40E]mmm\\ d\\." : "d-mmm");
        }
        x = DayFirst().Match(s);
        if (x.Success && MonthByName(x.Groups["n"].Value, culture) is { } m2)
        {
            return Make(Year(x.Groups["y"], today.Year), m2, Int(x.Groups["d"]), x.Groups["y"].Success ? "d-mmm-yy" : "d-mmm");
        }
        x = YearAndName().Match(s);
        if (x.Success && MonthByName(x.Groups["n"].Value, culture) is { } m3)
        {
            return Make(Int(x.Groups["y"]), m3, 1, hu ? "yyyy\\.\\ mmmm" : "mmm-yy");
        }
        return null;
    }

    /// <summary>A month's full name or its usual short form, in the user's language or in English.</summary>
    private static int? MonthByName(string name, CultureInfo culture)
    {
        foreach (var c in new[] { culture, CultureInfo.GetCultureInfo("en-US") })
        {
            for (var m = 1; m <= 12; m++)
            {
                var full = c.DateTimeFormat.GetMonthName(m);
                var shortName = c.DateTimeFormat.GetAbbreviatedMonthName(m).TrimEnd('.');
                if (name.Equals(full, StringComparison.CurrentCultureIgnoreCase) || name.Equals(shortName, StringComparison.CurrentCultureIgnoreCase) || name.Length == 3 && full.StartsWith(name, StringComparison.CurrentCultureIgnoreCase))
                {
                    return m;
                }
            }
        }
        return null;
    }
}
