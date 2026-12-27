// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Formats;

/// <summary>A value as text. <see cref="FillAt"/>: here the text is stretched with <see cref="FillChar"/> to the width of the cell.</summary>
public readonly record struct Formatted(string Text, Rgb? Color = null, int FillAt = -1, char FillChar = ' ');

/// <summary>Excel's number formats ("#,##0.00", "yyyy. mm. dd.", "[Red]-0%"…), taken apart once and then used again.</summary>
public sealed partial class NumberFormat
{
    private enum Part : byte { Literal, Digit, Point, Group, Percent, Exponent, Slash, Year, Month, Minute, Day, Hour, Second, Fraction, AmPm, ElapsedHour, ElapsedMinute, ElapsedSecond, Text, General, Fill, DateSeparator }

    private readonly record struct Token(Part Part, string Text, int Count = 0);

    private sealed class Section
    {
        public readonly List<Token> Tokens = [];
        public Rgb? Color;
        public (string Op, double Value)? Condition;
        public CultureInfo? Culture;
        public bool IsDate;
        public bool HasText;
        public bool HasDigits;
        public bool HasSlash;
        public int Percents;
        public int Scale;
        public bool Grouping;
        public bool TwelveHours;
        public int SecondDigits;
    }

    private static readonly ConcurrentDictionary<string, NumberFormat> Known = new();

    private static readonly Dictionary<string, int> ColorNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Black"] = 0, ["White"] = 0xFFFFFF, ["Red"] = 0xFF0000, ["Green"] = 0x00A000, ["Blue"] = 0x0000FF, ["Yellow"] = 0xFFFF00, ["Magenta"] = 0xFF00FF, ["Cyan"] = 0x00FFFF,
        ["Fekete"] = 0, ["Fehér"] = 0xFFFFFF, ["Piros"] = 0xFF0000, ["Zöld"] = 0x00A000, ["Kék"] = 0x0000FF, ["Sárga"] = 0xFFFF00, ["Bíbor"] = 0xFF00FF, ["Cián"] = 0x00FFFF,
    };

    private readonly List<Section> _sections = [];

    private NumberFormat(string code)
    {
        Code = code;
        foreach (var s in Split(code))
        {
            _sections.Add(Compile(s));
        }
    }

    public string Code { get; }

    public static NumberFormat For(string code) => Known.GetOrAdd(code, c => new NumberFormat(c));

    /// <summary>Shows dates or times.</summary>
    public bool IsDate => _sections[0].IsDate;

    /// <summary>Shows a day, a month or a year, and not only a time.</summary>
    public bool IsDay => IsDate && _sections[0].Tokens.Exists(t => t.Part is Part.Year or Part.Month or Part.Day);

    public bool IsGeneral => _sections.Count == 1 && _sections[0].Tokens is [{ Part: Part.General }];

    public bool IsPercent => _sections[0].Percents > 0;

    /// <summary>"@": what is typed into such a cell stays a text.</summary>
    public bool IsText => _sections.Count == 1 && _sections[0].HasText && !_sections[0].HasDigits;

    public int Decimals
    {
        get
        {
            var point = _sections[0].Tokens.FindIndex(t => t.Part == Part.Point);
            return point < 0 ? 0 : _sections[0].Tokens.Skip(point + 1).TakeWhile(t => t.Part is not Part.Exponent).Where(t => t.Part == Part.Digit).Sum(t => t.Text.Length);
        }
    }

    // ---- Taking apart ----

    private static List<string> Split(string code)
    {
        var parts = new List<string>();
        var start = 0;
        for (var i = 0; i < code.Length; i++)
        {
            switch (code[i])
            {
                case '"':
                    i = code.IndexOf('"', i + 1) is >= 0 and var end ? end : code.Length;
                    break;
                case '\\' or '_' or '*':
                    i++;
                    break;
                case '[':
                    i = code.IndexOf(']', i + 1) is >= 0 and var close ? close : i;
                    break;
                case ';':
                    parts.Add(code[start..i]);
                    start = i + 1;
                    break;
            }
        }
        parts.Add(start <= code.Length ? code[start..] : "");
        return parts;
    }

    /// <summary>
    /// A code from elsewhere may go into a file: spreadsheets take the whole file for damaged when they do not understand one.
    /// Stricter than what is shown here, where a wrong code does no harm.
    /// </summary>
    public static bool IsWellFormed(string code)
    {
        if (code.Length is 0 or > 255 || Split(code).Count > 4)
        {
            return false;
        }
        for (var i = 0; i < code.Length; i++)
        {
            var rest = code.AsSpan(i);
            switch (code[i])
            {
                case '"':
                    i = code.IndexOf('"', i + 1);
                    if (i < 0)
                    {
                        return false;
                    }
                    break;
                case '\\' or '_' or '*':
                    if (++i >= code.Length)
                    {
                        return false;
                    }
                    break;
                case '[':
                    var close = code.IndexOf(']', i);
                    if (close < 0 || !Bracket().IsMatch(code[(i + 1)..close]))
                    {
                        return false;
                    }
                    i = close;
                    break;
                case 'G' or 'g' when rest.StartsWith("General", StringComparison.OrdinalIgnoreCase):
                    i += 6;
                    break;
                case 'A' or 'a' when rest.StartsWith("AM/PM", StringComparison.OrdinalIgnoreCase):
                    i += 4;
                    break;
                case 'A' or 'a' when rest.StartsWith("A/P", StringComparison.OrdinalIgnoreCase):
                    i += 2;
                    break;
                case 'E' or 'e' when rest.Length > 1 && rest[1] is '+' or '-':
                    i++;
                    break;
                case var c when !(char.IsAsciiDigit(c) || "#?.,%/@ $-+():;yYmMdDhHsS".Contains(c) || c >= 160 && !char.IsLetter(c) && !char.IsControl(c)):
                    return false;
            }
        }
        return true;
    }

    [GeneratedRegex(@"^(h+|m+|s+|\$[^\[\]""]{0,20}|(<|>|=|<=|>=|<>)-?\d{1,15}(\.\d{1,10})?|black|blue|cyan|green|magenta|red|white|yellow|color ?([1-9]|[1-4]\d|5[0-6]))$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Bracket();

    private static Section Compile(string code)
    {
        var s = new Section();
        var literal = new StringBuilder();
        void Flush()
        {
            if (literal.Length > 0)
            {
                s.Tokens.Add(new Token(Part.Literal, literal.ToString()));
                literal.Clear();
            }
        }
        void Put(Part part, string text, int count = 0)
        {
            Flush();
            s.Tokens.Add(new Token(part, text, count));
        }
        static int Run(string t, int i)
        {
            var n = 1;
            while (i + n < t.Length && char.ToLowerInvariant(t[i + n]) == char.ToLowerInvariant(t[i]))
            {
                n++;
            }
            return n;
        }
        for (var i = 0; i < code.Length; i++)
        {
            var c = code[i];
            switch (c)
            {
                case '"':
                    var end = code.IndexOf('"', i + 1);
                    end = end < 0 ? code.Length : end;
                    literal.Append(code, i + 1, end - i - 1);
                    i = end;
                    continue;
                case '\\':
                    if (i + 1 < code.Length)
                    {
                        literal.Append(code[++i]);
                    }
                    continue;
                case '_':
                    i++;
                    literal.Append(' ');
                    continue;
                case '*':
                    if (i + 1 < code.Length)
                    {
                        Put(Part.Fill, code[++i].ToString());
                    }
                    continue;
                case '[':
                    var close = code.IndexOf(']', i);
                    if (close < 0)
                    {
                        literal.Append(c);
                        continue;
                    }
                    var inside = code[(i + 1)..close];
                    i = close;
                    if (inside.Length > 0 && inside.All(x => x is 'h' or 'H'))
                    {
                        Put(Part.ElapsedHour, inside, inside.Length);
                        s.IsDate = true;
                    }
                    else if (inside.Length > 0 && inside.All(x => x is 'm' or 'M'))
                    {
                        Put(Part.ElapsedMinute, inside, inside.Length);
                        s.IsDate = true;
                    }
                    else if (inside.Length > 0 && inside.All(x => x is 's' or 'S'))
                    {
                        Put(Part.ElapsedSecond, inside, inside.Length);
                        s.IsDate = true;
                    }
                    else if (inside.StartsWith('$'))
                    {
                        var dash = inside.LastIndexOf('-');
                        literal.Append(dash > 0 ? inside[1..dash] : inside[1..]);
                        if (dash > 0 && int.TryParse(inside[(dash + 1)..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var lcid) && (lcid & 0xFFFF) is > 0x400 and < 0xF000)
                        {
                            try
                            {
                                s.Culture = CultureInfo.GetCultureInfo(lcid & 0xFFFF);
                            }
                            catch (CultureNotFoundException)
                            {
                            }
                        }
                    }
                    else if (inside.Length > 1 && inside[0] is '<' or '>' or '=')
                    {
                        var n = inside.Length > 2 && inside[1] is '=' or '>' ? 2 : 1;
                        if (double.TryParse(inside[n..], NumberStyles.Float, CultureInfo.InvariantCulture, out var limit))
                        {
                            s.Condition = (inside[..n], limit);
                        }
                    }
                    else if (ColorNames.TryGetValue(inside, out var color))
                    {
                        s.Color = new Rgb(color);
                    }
                    else if (inside.StartsWith("Color", StringComparison.OrdinalIgnoreCase) && int.TryParse(inside[5..], out var number) && number is >= 1 and <= 56)
                    {
                        s.Color = new Palette().Read(new System.Xml.Linq.XElement("color", new System.Xml.Linq.XAttribute("indexed", number + 7)));
                    }
                    continue;
                case '0' or '#' or '?':
                    Put(Part.Digit, c.ToString());
                    s.HasDigits = true;
                    continue;
                case '.':
                    if (s.IsDate && s.Tokens.Count > 0 && i + 1 < code.Length && code[i + 1] == '0')
                    {
                        // Fractions of a second.
                        var zeros = Run(code, i + 1);
                        Put(Part.Fraction, "", zeros);
                        s.SecondDigits = zeros;
                        i += zeros;
                    }
                    else if (s.IsDate)
                    {
                        literal.Append('.');
                    }
                    else
                    {
                        Put(Part.Point, ".");
                    }
                    continue;
                case ',':
                    if (s.HasDigits)
                    {
                        Put(Part.Group, ",");
                    }
                    else
                    {
                        literal.Append(',');
                    }
                    continue;
                case '%':
                    Put(Part.Percent, "%");
                    s.Percents++;
                    continue;
                case '/':
                    if (s.HasDigits)
                    {
                        Put(Part.Slash, "/");
                        s.HasSlash = true;
                    }
                    else
                    {
                        Put(Part.DateSeparator, "/");
                    }
                    continue;
                case '@':
                    Put(Part.Text, "@");
                    s.HasText = true;
                    continue;
                case 'E' or 'e' when s.HasDigits && i + 1 < code.Length && code[i + 1] is '+' or '-':
                    Put(Part.Exponent, code.Substring(i, 2));
                    i++;
                    continue;
                case 'G' or 'g' when code.AsSpan(i).StartsWith("General", StringComparison.OrdinalIgnoreCase):
                    Put(Part.General, "");
                    i += 6;
                    continue;
                case 'y' or 'Y' or 'e':
                    Put(Part.Year, "", Run(code, i));
                    i += Run(code, i) - 1;
                    s.IsDate = true;
                    continue;
                case 'm' or 'M':
                    Put(Part.Month, "", Run(code, i));
                    i += Run(code, i) - 1;
                    s.IsDate = true;
                    continue;
                case 'd' or 'D':
                    Put(Part.Day, "", Run(code, i));
                    i += Run(code, i) - 1;
                    s.IsDate = true;
                    continue;
                case 'h' or 'H':
                    Put(Part.Hour, "", Run(code, i));
                    i += Run(code, i) - 1;
                    s.IsDate = true;
                    continue;
                case 's' or 'S':
                    Put(Part.Second, "", Run(code, i));
                    i += Run(code, i) - 1;
                    s.IsDate = true;
                    continue;
                case 'A' or 'a' when code.AsSpan(i).StartsWith("AM/PM", StringComparison.OrdinalIgnoreCase):
                    Put(Part.AmPm, "", 2);
                    s.TwelveHours = s.IsDate = true;
                    i += 4;
                    continue;
                case 'A' or 'a' when code.AsSpan(i).StartsWith("A/P", StringComparison.OrdinalIgnoreCase):
                    Put(Part.AmPm, "", 1);
                    s.TwelveHours = s.IsDate = true;
                    i += 2;
                    continue;
                default:
                    literal.Append(c);
                    continue;
            }
        }
        Flush();
        if (s.IsDate)
        {
            // "m" next to hours or seconds means minutes.
            for (var i = 0; i < s.Tokens.Count; i++)
            {
                if (s.Tokens[i].Part != Part.Month || s.Tokens[i].Count > 2)
                {
                    continue;
                }
                static bool Skips(Token t) => t.Part is Part.Literal or Part.DateSeparator or Part.AmPm;
                var before = s.Tokens.Take(i).LastOrDefault(t => !Skips(t));
                var after = s.Tokens.Skip(i + 1).FirstOrDefault(t => !Skips(t));
                if (i > 0 && before.Part is Part.Hour or Part.ElapsedHour || after.Part is Part.Second or Part.ElapsedSecond && i < s.Tokens.Count - 1)
                {
                    s.Tokens[i] = s.Tokens[i] with { Part = Part.Minute };
                }
            }
            // Digits in a date format are just characters.
            for (var i = 0; i < s.Tokens.Count; i++)
            {
                if (s.Tokens[i].Part is Part.Digit or Part.Point or Part.Group or Part.Slash or Part.Percent)
                {
                    s.Tokens[i] = new Token(s.Tokens[i].Part == Part.Slash ? Part.DateSeparator : Part.Literal, s.Tokens[i].Text);
                }
            }
            s.HasDigits = s.HasSlash = false;
            s.Percents = 0;
        }
        else
        {
            // A comma between digits groups them by thousands, one after the last digit divides by a thousand.
            var last = s.Tokens.FindLastIndex(t => t.Part is Part.Digit);
            var point = s.Tokens.FindIndex(t => t.Part == Part.Point);
            for (var i = s.Tokens.Count - 1; i >= 0; i--)
            {
                if (s.Tokens[i].Part != Part.Group)
                {
                    continue;
                }
                if (i > last || point >= 0 && i == point - 1)
                {
                    s.Scale++;
                }
                else
                {
                    s.Grouping = true;
                }
                s.Tokens.RemoveAt(i);
            }
        }
        return s;
    }

    // ---- Showing ----

    /// <param name="v">The value.</param>
    /// <param name="culture">Whose decimal sign, month names and dates to use.</param>
    /// <param name="date1904">The workbook counts days from 1904.</param>
    /// <param name="width">For General: about how many characters fit in the cell.</param>
    public Formatted Format(CellValue v, CultureInfo culture, bool date1904 = false, int width = 11)
    {
        switch (v.Kind)
        {
            case ValueKind.Empty:
                return new Formatted("");
            case ValueKind.Bool:
                return new Formatted(culture.TwoLetterISOLanguageName == "hu" ? v.Bool ? "IGAZ" : "HAMIS" : v.Bool ? "TRUE" : "FALSE");
            case ValueKind.Error:
                return new Formatted(Errors.Name(v.Error, culture.TwoLetterISOLanguageName == "hu"));
            case ValueKind.Text:
                var forText = _sections.Count >= 4 ? _sections[3] : _sections.Count == 1 && _sections[0].HasText ? _sections[0] : _sections.Count is 2 or 3 && _sections[^1].HasText ? _sections[^1] : null;
                return forText is null ? new Formatted(v.Text) : Build(forText, forText.Tokens.Select(t => t.Part == Part.Text ? new Token(Part.Literal, v.Text) : t));
        }
        var n = v.Number;
        var (s, signed) = Choose(n);
        if (s is null)
        {
            return new Formatted("########");
        }
        if (s.IsDate)
        {
            return Date(s, n + (date1904 ? Serial.Offset1904 : 0), culture);
        }
        if (!s.HasDigits)
        {
            var minus = signed && n < 0 ? "-" : "";
            var general = s.Tokens.Exists(t => t.Part is Part.General or Part.Text);
            var built = Build(s, s.Tokens.Select(t => t.Part is Part.General or Part.Text ? new Token(Part.Literal, GeneralCell(Math.Abs(n), culture, width - minus.Length)) : t));
            return general && minus.Length > 0 ? built with { Text = minus + built.Text, FillAt = built.FillAt < 0 ? -1 : built.FillAt + 1 } : built;
        }
        return s.HasSlash ? FractionOf(s, n, signed, culture) : Number(s, n, signed, culture);
    }

    /// <summary>The section for a number; the flag tells whether it still needs a minus sign.</summary>
    private (Section? Section, bool Signed) Choose(double n)
    {
        var count = Math.Min(3, _sections.Count(s => !(s.HasText && !s.HasDigits && !s.Tokens.Exists(t => t.Part == Part.General)) || _sections.Count == 1));
        count = Math.Max(1, count);
        if (_sections.Take(count).Any(s => s.Condition is not null))
        {
            for (var i = 0; i < count; i++)
            {
                var c = _sections[i].Condition ?? (i == 0 ? (">", 0) : i == 1 && count > 2 ? ("<", 0) : null);
                if (c is not { } x || Holds(n, x))
                {
                    return (_sections[i], true);
                }
            }
            return (null, false);
        }
        if (count == 1)
        {
            return (_sections[0], true);
        }
        if (n < 0)
        {
            // A negative number that rounds to zero is shown as the zero it looks like.
            return (_sections[1], false);
        }
        return n == 0 && count > 2 ? (_sections[2], false) : (_sections[0], false);
    }

    private static bool Holds(double n, (string Op, double Value) c) => c.Op switch
    {
        ">" => n > c.Value,
        ">=" => n >= c.Value,
        "<" => n < c.Value,
        "<=" => n <= c.Value,
        "<>" => n != c.Value,
        _ => n == c.Value,
    };

    private static Formatted Build(Section s, IEnumerable<Token> tokens)
    {
        var sb = new StringBuilder();
        var fillAt = -1;
        var fill = ' ';
        foreach (var t in tokens)
        {
            if (t.Part == Part.Fill)
            {
                fillAt = sb.Length;
                fill = t.Text[0];
            }
            else
            {
                sb.Append(t.Text);
            }
        }
        return new Formatted(sb.ToString(), s.Color, fillAt, fill);
    }

    /// <summary>Rounds as people do (halves away from zero), looking at 15 digits: 1.005 with two decimals is 1.01.</summary>
    private static string Digits(double n, int decimals)
    {
        n = Math.Abs(n);
        if (n < 7e27)
        {
            var d = (decimal)n;
            return Math.Round(d, Math.Min(decimals, 28), MidpointRounding.AwayFromZero).ToString("F" + Math.Min(decimals, 28), CultureInfo.InvariantCulture) + (decimals > 28 ? new string('0', decimals - 28) : "");
        }
        return n.ToString("F" + decimals, CultureInfo.InvariantCulture);
    }

    private static Formatted Number(Section s, double n, bool signed, CultureInfo culture)
    {
        n = Math.Abs(n) * Math.Pow(100, s.Percents) / Math.Pow(1000, s.Scale) * (n < 0 ? -1 : 1);
        var tokens = s.Tokens;
        var point = tokens.FindIndex(t => t.Part == Part.Point);
        var exponent = tokens.FindIndex(t => t.Part == Part.Exponent);
        var end = exponent < 0 ? tokens.Count : exponent;
        var whole = tokens.Take(point < 0 ? end : point).Count(t => t.Part == Part.Digit);
        var decimals = point < 0 ? 0 : tokens.Skip(point + 1).Take(end - point - 1).Count(t => t.Part == Part.Digit);
        var power = 0;
        var value = Math.Abs(n);
        if (exponent >= 0 && value != 0)
        {
            // With several places before the point ("##0.0E+0") the exponent goes in steps of that many.
            var step = Math.Max(1, whole);
            power = (int)Math.Floor(Math.Log10(value));
            power = step > 1 ? (int)Math.Floor((double)power / step) * step : power;
            value /= Math.Pow(10, power);
            if (Digits(value, decimals).Split('.')[0].Length > step)
            {
                power += step > 1 ? step : 1;
                value /= Math.Pow(10, step > 1 ? step : 1);
            }
        }
        var digits = Digits(value, decimals);
        var dot = digits.IndexOf('.');
        var left = (dot < 0 ? digits : digits[..dot]).TrimStart('0');
        var right = dot < 0 ? "" : digits[(dot + 1)..];
        var negative = signed && n < 0 && (left.Length > 0 || right.Any(c => c != '0'));

        var sb = new StringBuilder();
        var color = s.Color;
        var fillAt = -1;
        var fill = ' ';
        var first = true;
        var seen = 0;
        var group = culture.NumberFormat.NumberGroupSeparator;
        void PutWhole(char digit, int fromRight)
        {
            sb.Append(digit);
            if (s.Grouping && fromRight > 0 && fromRight % 3 == 0)
            {
                sb.Append(group);
            }
        }
        for (var i = 0; i < tokens.Count; i++)
        {
            var t = tokens[i];
            if (i >= end && exponent >= 0)
            {
                if (i == exponent)
                {
                    var places = tokens.Skip(i + 1).Count(x => x.Part == Part.Digit);
                    sb.Append('E').Append(power < 0 ? "-" : t.Text[1] == '+' ? "+" : "").Append(Math.Abs(power).ToString(CultureInfo.InvariantCulture).PadLeft(places, '0'));
                    continue;
                }
                if (t.Part == Part.Digit)
                {
                    continue;
                }
            }
            switch (t.Part)
            {
                case Part.Digit when point < 0 || i < point:
                    var place = whole - seen;
                    seen++;
                    if (first)
                    {
                        first = false;
                        // More digits than places: they all go to the first one.
                        for (var k = left.Length; k > whole; k--)
                        {
                            PutWhole(left[left.Length - k], k - 1);
                        }
                    }
                    if (place <= left.Length)
                    {
                        PutWhole(left[left.Length - place], place - 1);
                    }
                    else if (t.Text == "0")
                    {
                        PutWhole('0', place - 1);
                    }
                    else if (t.Text == "?")
                    {
                        sb.Append(' ');
                    }
                    break;
                case Part.Point:
                    if (whole == 0 && left.Length > 0)
                    {
                        sb.Append(left);
                    }
                    sb.Append(culture.NumberFormat.NumberDecimalSeparator);
                    seen = 0;
                    break;
                case Part.Digit:
                    var digit = right[seen];
                    var rest = right.AsSpan(seen).TrimEnd('0').Length;
                    seen++;
                    if (rest > 0 || t.Text == "0")
                    {
                        sb.Append(digit);
                    }
                    else if (t.Text == "?")
                    {
                        sb.Append(' ');
                    }
                    break;
                case Part.Fill:
                    fillAt = sb.Length;
                    fill = t.Text[0];
                    break;
                case Part.DateSeparator:
                    sb.Append('/');
                    break;
                default:
                    sb.Append(t.Text);
                    break;
            }
        }
        if (negative)
        {
            sb.Insert(0, '-');
            fillAt = fillAt < 0 ? -1 : fillAt + 1;
        }
        return new Formatted(sb.ToString(), color, fillAt, fill);
    }

    private static Formatted FractionOf(Section s, double n, bool signed, CultureInfo culture)
    {
        _ = culture;
        var slash = s.Tokens.FindIndex(t => t.Part == Part.Slash);
        // The places right before the slash are the numerator; those further left the whole number.
        var start = slash;
        while (start > 0 && s.Tokens[start - 1].Part == Part.Digit)
        {
            start--;
        }
        var hasWhole = s.Tokens.Take(start).Any(t => t.Part == Part.Digit);
        var fixedText = string.Concat(s.Tokens.Skip(slash + 1).TakeWhile(t => t.Part is Part.Digit or Part.Literal).Select(t => t.Text)).Trim();
        var places = s.Tokens.Skip(slash + 1).TakeWhile(t => t.Part == Part.Digit).Count();
        var value = Math.Abs(n);
        var whole = hasWhole ? Math.Floor(value) : 0;
        var rest = value - whole;
        long numerator, denominator;
        if (int.TryParse(fixedText, NumberStyles.None, CultureInfo.InvariantCulture, out var given) && given > 0)
        {
            denominator = given;
            numerator = (long)Math.Round(rest * given, MidpointRounding.AwayFromZero);
        }
        else
        {
            (numerator, denominator) = Nearest(rest, (int)Math.Pow(10, Math.Clamp(places, 1, 4)) - 1);
        }
        if (hasWhole && numerator == denominator)
        {
            whole++;
            numerator = 0;
        }
        var sb = new StringBuilder(signed && n < 0 && (whole > 0 || numerator > 0) ? "-" : "");
        var width = Math.Max(1, places);
        if (hasWhole && (whole > 0 || numerator == 0))
        {
            sb.Append(whole.ToString("F0", CultureInfo.InvariantCulture));
        }
        if (numerator != 0 || !hasWhole)
        {
            if (hasWhole && whole > 0)
            {
                sb.Append(' ');
            }
            sb.Append(numerator.ToString(CultureInfo.InvariantCulture).PadLeft(width)).Append('/').Append(denominator.ToString(CultureInfo.InvariantCulture).PadRight(width));
        }
        return new Formatted(hasWhole && whole == 0 ? sb.ToString().Trim() : sb.ToString(), s.Color);
    }

    private static (long, long) Nearest(double x, int most)
    {
        long bestN = (long)Math.Round(x), bestD = 1;
        var error = Math.Abs(x - bestN);
        for (var d = 2; d <= most && error > 1e-12; d++)
        {
            var n = (long)Math.Round(x * d);
            var e = Math.Abs(x - (double)n / d);
            if (e < error - 1e-12)
            {
                (bestN, bestD, error) = (n, d, e);
            }
        }
        return (bestN, bestD);
    }

    private Formatted Date(Section s, double serial, CultureInfo culture)
    {
        if (serial < 0 || serial >= Serial.Max + 1)
        {
            return new Formatted("########");
        }
        // The short date is written the way of the reader's country.
        if (Code is BuiltInFormats.ShortDate or BuiltInFormats.ShortDateTime)
        {
            var code = (culture.TwoLetterISOLanguageName == "hu" ? "yyyy\\.\\ mm\\.\\ dd\\." : "m/d/yyyy") + (Code == BuiltInFormats.ShortDateTime ? "\\ h:mm" : "");
            return For(code).Format(serial, culture);
        }
        var names = s.Culture ?? culture;
        var ownSeparator = s.Culture is null && culture.TwoLetterISOLanguageName == "hu" ? "." : "/";
        // Rounding to what is shown first: 59.9996 seconds must become the next minute, not "60".
        var unit = 86400 * Math.Pow(10, s.SecondDigits);
        var hasSeconds = s.Tokens.Exists(t => t.Part is Part.Second or Part.ElapsedSecond or Part.Fraction);
        var ticks = hasSeconds ? Math.Round(serial * unit) : Math.Floor(serial * unit + 0.5);
        var rounded = ticks / unit;
        var day = Math.Floor(rounded + 1e-9);
        var seconds = (ticks - day * unit) / Math.Pow(10, s.SecondDigits);
        var wholeSeconds = (long)Math.Floor(seconds + 1e-6);
        var (year, month, dayOfMonth) = Serial.Date(day);
        int hour = (int)(wholeSeconds / 3600), minute = (int)(wholeSeconds / 60 % 60), second = (int)(wholeSeconds % 60);
        var totalSeconds = (long)Math.Floor(ticks / Math.Pow(10, s.SecondDigits) + 1e-6);
        string Pad(long v, int n) => v.ToString(CultureInfo.InvariantCulture).PadLeft(Math.Min(n, 2), '0');
        return Build(s, s.Tokens.Select(t => t.Part switch
        {
            Part.Year => new Token(Part.Literal, t.Count <= 2 ? (year % 100).ToString("00", CultureInfo.InvariantCulture) : year.ToString("0000", CultureInfo.InvariantCulture)),
            Part.Month => new Token(Part.Literal, t.Count switch
            {
                <= 2 => Pad(month, t.Count),
                // Excel leaves out the full stop of "márc." unless the format names the language itself.
                3 => names.DateTimeFormat.GetAbbreviatedMonthName(month) is var brief && s.Culture is null ? brief.TrimEnd('.') : brief,
                5 => names.DateTimeFormat.GetMonthName(month)[..1].ToUpper(names),
                _ => names.DateTimeFormat.GetMonthName(month),
            }),
            Part.Day => new Token(Part.Literal, t.Count switch
            {
                <= 2 => Pad(dayOfMonth, t.Count),
                3 => names.DateTimeFormat.GetAbbreviatedDayName((DayOfWeek)Serial.DayOfWeek(day)),
                _ => names.DateTimeFormat.GetDayName((DayOfWeek)Serial.DayOfWeek(day)),
            }),
            Part.Hour => new Token(Part.Literal, Pad(s.TwelveHours ? (hour + 11) % 12 + 1 : hour, t.Count)),
            Part.Minute => new Token(Part.Literal, Pad(minute, t.Count)),
            Part.Second => new Token(Part.Literal, Pad(second, t.Count)),
            Part.Fraction => new Token(Part.Literal, culture.NumberFormat.NumberDecimalSeparator + ((long)Math.Round((seconds - wholeSeconds) * Math.Pow(10, t.Count))).ToString(CultureInfo.InvariantCulture).PadLeft(t.Count, '0')),
            Part.AmPm => new Token(Part.Literal, t.Count == 1 ? hour < 12 ? "A" : "P" : hour < 12 ? names.TwoLetterISOLanguageName == "hu" ? "de." : "AM" : names.TwoLetterISOLanguageName == "hu" ? "du." : "PM"),
            Part.ElapsedHour => new Token(Part.Literal, Elapsed(totalSeconds / 3600, t.Count)),
            Part.ElapsedMinute => new Token(Part.Literal, Elapsed(totalSeconds / 60, t.Count)),
            Part.ElapsedSecond => new Token(Part.Literal, Elapsed(totalSeconds, t.Count)),
            Part.DateSeparator => new Token(Part.Literal, ownSeparator),
            _ => t,
        }));
    }

    private static string Elapsed(long v, int n) => v.ToString(CultureInfo.InvariantCulture).PadLeft(n, '0');

    // ---- General ----

    /// <summary>A number as text joined to other texts sees it: up to 15 digits.</summary>
    public static string General(double n, CultureInfo culture)
    {
        if (n == 0)
        {
            return "0";
        }
        var a = Math.Abs(n);
        string s;
        if (a >= 1e21 || a < 1e-9)
        {
            s = Scientific(n, 14);
        }
        else
        {
            s = a < 7e27 ? ((decimal)n).ToString("0.####################", CultureInfo.InvariantCulture) : n.ToString("R", CultureInfo.InvariantCulture);
        }
        return s.Replace(".", culture.NumberFormat.NumberDecimalSeparator);
    }

    private static string Scientific(double n, int decimals)
    {
        var s = n.ToString("E" + decimals, CultureInfo.InvariantCulture);
        var e = s.IndexOf('E');
        var mantissa = s[..e].TrimEnd('0').TrimEnd('.');
        if (s[..e].IndexOf('.') < 0)
        {
            mantissa = s[..e];
        }
        var power = int.Parse(s[(e + 1)..], CultureInfo.InvariantCulture);
        return $"{mantissa}E{(power < 0 ? "-" : "+")}{Math.Abs(power).ToString("00", CultureInfo.InvariantCulture)}";
    }

    /// <summary>A number in a cell without a format: as many decimals as fit, at most 11 characters.</summary>
    public static string GeneralCell(double n, CultureInfo culture, int width = 11)
    {
        width = Math.Clamp(width, 1, 11);
        if (n == 0)
        {
            return "0";
        }
        var a = Math.Abs(n);
        var sign = n < 0 ? 1 : 0;
        string s;
        var whole = a >= 1 ? (int)Math.Floor(Math.Log10(a)) + 1 : 1;
        if (whole > 11 || a < 0.0001 && !Digits(a, 9).Equals(((decimal)a).ToString("F9", CultureInfo.InvariantCulture), StringComparison.Ordinal) || a < 1e-9 || a < 0.0001 && ((decimal)a).ToString("0.####################", CultureInfo.InvariantCulture).Length > width)
        {
            s = Scientific(n, Math.Clamp(width - sign - 6, 0, 5));
        }
        else
        {
            var decimals = Math.Clamp(width - whole - 1, 0, 9);
            s = Digits(a, decimals);
            if (s.Contains('.'))
            {
                s = s.TrimEnd('0').TrimEnd('.');
            }
            s = (n < 0 && s != "0" ? "-" : "") + s;
        }
        return s.Replace(".", culture.NumberFormat.NumberDecimalSeparator);
    }
}
