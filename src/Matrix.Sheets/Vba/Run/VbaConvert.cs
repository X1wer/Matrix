// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using Matrix.Sheets.Formats;

namespace Matrix.Sheets.Vba.Run;

/// <summary>Turns values into other kinds of them, the way VBA does it. Numbers and days in texts are read and written as in the language of the workbook.</summary>
internal sealed partial class VbaConvert(CultureInfo culture, Func<DateTime>? now = null)
{
    /// <summary>A text grows no longer than this.</summary>
    public const int MaxText = 20_000_000;

    public CultureInfo Culture { get; } = culture;

    private Encoding? _ansi;

    /// <summary>The letters of Windows for this language, 256 of them: in Hungarian 245 is an o with two strokes.</summary>
    private Encoding Ansi
    {
        get
        {
            if (_ansi is null)
            {
                Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
                _ansi = Encoding.GetEncoding(Culture.TextInfo.ANSICodePage is > 0 and var page ? page : 1252);
            }
            return _ansi;
        }
    }

    /// <summary>Chr: the letter with this number, from 0 to 255.</summary>
    public char Letter(int number) => number < 128 ? (char)number : Ansi.GetString([(byte)number]) is [var one, ..] ? one : (char)number;

    /// <summary>Asc: the number of a letter; that of a question mark when it has none.</summary>
    public int NumberOf(char letter) => letter < 128 ? letter : Ansi.GetBytes([letter]) is [var one] ? one : '?';

    // ---- What is in a new variable ----

    private static readonly object s_false = false, s_byte = (byte)0, s_integer = (short)0, s_long = 0, s_longLong = 0L, s_single = 0f, s_double = 0d, s_currency = new VbaCurrency(0), s_decimal = 0m, s_date = new VbaDate(0);

    public static object? Default(VbaType type) => type switch
    {
        VbaType.Boolean => s_false,
        VbaType.Byte => s_byte,
        VbaType.Integer => s_integer,
        VbaType.Long => s_long,
        VbaType.LongLong => s_longLong,
        VbaType.Single => s_single,
        VbaType.Double => s_double,
        VbaType.Currency => s_currency,
        VbaType.Decimal => s_decimal,
        VbaType.Date => s_date,
        VbaType.String => "",
        VbaType.Object => VbaObject.Nothing,
        _ => null,
    };

    /// <summary>Puts a value into the form a variable of this type holds.</summary>
    public object? To(object? value, VbaType type)
    {
        switch (type)
        {
            case VbaType.Variant:
                return value;
            case VbaType.Object:
                return value is VbaObject ? value : throw new VbaError(424);
            case VbaType.Boolean:
                return value as bool? ?? ToBool(value);
            case VbaType.String:
                return value as string ?? ToText(value);
            case VbaType.Double:
                return value as double? ?? ToDouble(value);
            case VbaType.Long:
                return value as int? ?? (int)ToWhole(value, int.MinValue, int.MaxValue);
            case VbaType.Integer:
                return value as short? ?? (short)ToWhole(value, short.MinValue, short.MaxValue);
            case VbaType.Byte:
                // Yes is every bit of it.
                return value is bool yes ? yes ? (byte)255 : (byte)0 : value as byte? ?? (byte)ToWhole(value, 0, 255);
            case VbaType.LongLong:
                return value as long? ?? ToWhole(value, long.MinValue, long.MaxValue);
            case VbaType.Single:
                var single = value as float? ?? (float)ToDouble(value);
                return float.IsFinite(single) ? single : throw new VbaError(6);
            case VbaType.Currency:
                return value as VbaCurrency? ?? new VbaCurrency(Money(ToDecimal(value)));
            case VbaType.Decimal:
                return ToDecimal(value);
            default:
                return value as VbaDate? ?? ToDate(value);
        }
    }

    // ---- Numbers ----

    /// <summary>What cannot be a number at all: nothing known, an error, an array, a thing.</summary>
    private static VbaError NoNumber(object? value) => value switch
    {
        VbaNull => new VbaError(94),
        VbaMissing => new VbaError(448),
        VbaObject { IsNothing: true } => new VbaError(91),
        _ => new VbaError(13),
    };

    public double ToDouble(object? value) => value switch
    {
        double d => d,
        int i => i,
        short s => s,
        null => 0,
        bool b => b ? -1 : 0,
        byte b => b,
        long l => l,
        float f => f,
        decimal m => (double)m,
        VbaCurrency c => (double)c.Amount,
        VbaDate d => d.Days,
        string s => TryNumber(s, out var n) ? n : throw new VbaError(13),
        _ => throw NoNumber(value),
    };

    public decimal ToDecimal(object? value)
    {
        switch (value)
        {
            case decimal m:
                return m;
            case VbaCurrency c:
                return c.Amount;
            case int or short or byte or long:
                return System.Convert.ToDecimal(value, CultureInfo.InvariantCulture);
            case float f when Math.Abs(f) < 7.9e28f:
                // With the seven digits it has, not with those of the Double it would be.
                return (decimal)f;
            case string s when TryNumber(s, out _, out var exact) && exact is not null:
                return exact.Value;
            default:
                var n = ToDouble(value);
                return Math.Abs(n) < 7.9e28 ? (decimal)n : throw new VbaError(6);
        }
    }

    private static decimal Money(decimal amount) => Math.Abs(amount) <= 922_337_203_685_477.5807m ? Math.Round(amount, 4, MidpointRounding.ToEven) : throw new VbaError(6);

    /// <summary>A whole number; halves go to the even one.</summary>
    public long ToWhole(object? value, long low, long high)
    {
        long n;
        switch (value)
        {
            case int i:
                n = i;
                break;
            case short s:
                n = s;
                break;
            case byte b:
                n = b;
                break;
            case long l:
                n = l;
                break;
            case string s when TryBits(s.Trim(), out var bits):
                // "&HFFFF" is what fits: -1 as an Integer, 65535 as anything larger.
                n = bits <= ushort.MaxValue ? low == short.MinValue ? unchecked((short)bits) : (long)bits : bits <= uint.MaxValue && low != long.MinValue ? unchecked((int)(uint)bits) : unchecked((long)bits);
                break;
            case string s when TryNumber(s, out _, out var exact) && exact is not null:
                n = Math.Round(exact.Value, MidpointRounding.ToEven) is >= long.MinValue and <= long.MaxValue and var x ? (long)x : throw new VbaError(6);
                break;
            case decimal or VbaCurrency:
                var m = Math.Round(ToDecimal(value), MidpointRounding.ToEven);
                n = m >= long.MinValue && m <= long.MaxValue ? (long)m : throw new VbaError(6);
                break;
            default:
                var d = Math.Round(ToDouble(value), MidpointRounding.ToEven);
                n = d >= -9.2233720368547748e18 && d <= 9.2233720368547748e18 ? (long)d : throw new VbaError(6);
                break;
        }
        return n >= low && n <= high ? n : throw new VbaError(6);
    }

    public int ToInt(object? value) => value is int i ? i : (int)ToWhole(value, int.MinValue, int.MaxValue);

    public bool ToBool(object? value) => value switch
    {
        bool b => b,
        string s => s.Trim() switch
        {
            var t when t.Equals("True", StringComparison.OrdinalIgnoreCase) || t.Equals("#TRUE#", StringComparison.OrdinalIgnoreCase) => true,
            var t when t.Equals("False", StringComparison.OrdinalIgnoreCase) || t.Equals("#FALSE#", StringComparison.OrdinalIgnoreCase) => false,
            _ => ToDouble(s) != 0,
        },
        _ => ToDouble(value) != 0,
    };

    public VbaDate ToDate(object? value)
    {
        if (value is VbaDate d)
        {
            return d;
        }
        if (value is string s)
        {
            return TryDate(s, out var date) ? date : IsNumeric(s, out var number) && number is > -657435 and < 2958466 ? new VbaDate(number) : throw new VbaError(13);
        }
        return Day(ToDouble(value));

        static VbaDate Day(double days) => days is > -657435 and < 2958466 ? new VbaDate(days) : throw new VbaError(6);
    }

    /// <summary>A number written the way of the language: with its decimal sign, spaces or points between the thousands, a sign of money.</summary>
    public bool TryNumber(string text, out double number) => TryNumber(text, out number, out _);

    /// <summary>The same, and no error when it is too large.</summary>
    public bool IsNumeric(string text, out double number)
    {
        try
        {
            return TryNumber(text, out number, out _);
        }
        catch (VbaError)
        {
            number = 0;
            return false;
        }
    }

    /// <param name="text">The text.</param>
    /// <param name="number">The number in it.</param>
    /// <param name="exact">With all of its digits, when that is possible.</param>
    private bool TryNumber(string text, out double number, out decimal? exact)
    {
        number = 0;
        exact = null;
        var s = text.Trim();
        if (s.Length is 0 or > 400)
        {
            return false;
        }
        if (s.Length > 1 && s[0] == '&')
        {
            if (!TryBits(s, out var bits))
            {
                return false;
            }
            // 16 bits are a number without a sign, 32 and 64 have one.
            number = bits <= ushort.MaxValue ? bits : bits <= uint.MaxValue ? unchecked((int)(uint)bits) : unchecked((long)bits);
            return true;
        }
        if (Culture.NumberFormat.NumberGroupSeparator is [{ } group] && char.IsWhiteSpace(group))
        {
            // Whichever space it is.
            s = string.Create(s.Length, (s, group), (to, x) =>
            {
                for (var i = 0; i < to.Length; i++)
                {
                    to[i] = char.IsWhiteSpace(x.s[i]) ? x.group : x.s[i];
                }
            });
        }
        s = Usual(s);
        if (!double.TryParse(s, NumberStyles.Any, Culture, out number))
        {
            return false;
        }
        exact = decimal.TryParse(s, NumberStyles.Any, Culture, out var all) ? all : null;
        return double.IsFinite(number) ? true : throw new VbaError(6);
    }

    /// <summary>What Excel takes for a number as well: "- 12", "Ft 12", "1d3".</summary>
    private string Usual(string s)
    {
        if (s.Length > 1 && s[0] is '-' or '+' && char.IsWhiteSpace(s[1]))
        {
            s = s[0] + s[1..].TrimStart();
        }
        var sign = s.Length > 0 && s[0] is '-' or '+' or '(' ? 1 : 0;
        if (Culture.NumberFormat.CurrencySymbol is { Length: > 0 } money && s.AsSpan(sign).StartsWith(money, StringComparison.OrdinalIgnoreCase) && s.Length > money.Length + sign)
        {
            s = s[..sign] + s[(sign + money.Length)..].TrimStart();
        }
        var at = s.IndexOfAny(['d', 'D']);
        return at > 0 && at + 1 < s.Length && char.IsAsciiDigit(s[at - 1]) && (char.IsAsciiDigit(s[at + 1]) || s[at + 1] is '+' or '-') ? s[..at] + "E" + s[(at + 1)..] : s;
    }

    /// <summary>The bits behind "&amp;H", "&amp;O" or "&amp;" in a text; 64 of them at most.</summary>
    public static bool TryBits(string text, out ulong bits)
    {
        bits = 0;
        var isHex = text.Length > 1 && text[1] is 'h' or 'H';
        var from = isHex || text.Length > 1 && text[1] is 'o' or 'O' ? 2 : 1;
        if (text.Length <= from || text[0] != '&')
        {
            return false;
        }
        foreach (var c in text.AsSpan(from))
        {
            if (!(isHex ? char.IsAsciiHexDigit(c) : c is >= '0' and <= '7') || bits >> (isHex ? 60 : 61) != 0)
            {
                return false;
            }
            bits = isHex ? bits << 4 | (uint)System.Convert.ToInt32(c.ToString(), 16) : bits << 3 | (uint)(c - '0');
        }
        return true;
    }

    /// <summary>"&amp;HFF", "&amp;O17" and "&amp;17". Short ones are whole numbers of the short kind, so &amp;HFFFF is -1.</summary>
    public static bool TryRadix(string text, out object value)
    {
        value = (short)0;
        if (text.Length > 1 && text[0] == '&' && text[1] is >= '0' and <= '7')
        {
            text = "&O" + text[1..];
        }
        if (text.Length < 3 || text[0] != '&' || text[1] is not ('h' or 'H' or 'o' or 'O'))
        {
            return false;
        }
        var by = text[1] is 'h' or 'H' ? 16 : 8;
        ulong n = 0;
        foreach (var c in text.AsSpan(2))
        {
            var digit = char.IsAsciiHexDigit(c) ? System.Convert.ToInt32(c.ToString(), 16) : 99;
            if (digit >= by || n > uint.MaxValue)
            {
                return false;
            }
            n = n * (ulong)by + (ulong)digit;
        }
        if (n > uint.MaxValue)
        {
            return false;
        }
        value = n <= ushort.MaxValue ? (object)unchecked((short)(ushort)n) : unchecked((int)(uint)n);
        return true;
    }

    /// <summary>A day or a time of day in a text, in the way of the language.</summary>
    public bool TryDate(string text, out VbaDate date)
    {
        var isDay = VbaDayText.TryRead(text, Culture, (now?.Invoke() ?? DateTime.Today).Year, out var days);
        date = new VbaDate(days);
        return isDay;
    }

    // ---- Texts ----

    public string ToText(object? value) => value switch
    {
        string s => s,
        null => "",
        bool b => b ? "True" : "False",
        double d => Number(d),
        float f => Written(f.ToString("E6", CultureInfo.InvariantCulture), 7),
        int i => i.ToString(CultureInfo.InvariantCulture),
        short i => i.ToString(CultureInfo.InvariantCulture),
        byte i => i.ToString(CultureInfo.InvariantCulture),
        long i => i.ToString(CultureInfo.InvariantCulture),
        decimal m => (m == 0 ? 0 : m / 1.0000000000000000000000000000m).ToString(Culture),
        VbaCurrency c => (c.Amount == 0 ? 0 : c.Amount / 1.0000000000000000000000000000m).ToString(Culture),
        VbaDate d => DateText(d),
        _ => throw NoNumber(value),
    };

    /// <summary>With no more digits than are certain.</summary>
    public string Number(double d) => Written(d.ToString("E14", CultureInfo.InvariantCulture), 15);

    /// <summary>A small number is written out as long as there is room for its last digit, otherwise with a power of ten: 0,00001 and 1,23456789012346E-05.</summary>
    /// <param name="number">With a power of ten: 1.200E-005.</param>
    /// <param name="most">Digits it may have.</param>
    private string Written(string number, int most)
    {
        var less = number[0] == '-' ? "-" : "";
        var at = number.IndexOf('E', StringComparison.Ordinal);
        var digits = number[less.Length] + number[(less.Length + 2)..at].TrimEnd('0');
        var power = int.Parse(number.AsSpan(at + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        var point = Culture.NumberFormat.NumberDecimalSeparator;
        if (digits == "0")
        {
            return less + digits;
        }
        if (power >= 0 && power < most)
        {
            return less + (digits.Length <= power + 1 ? digits.PadRight(power + 1, '0') : digits[..(power + 1)] + point + digits[(power + 1)..]);
        }
        if (power < 0 && digits.Length - 1 - power <= most)
        {
            return less + "0" + point + new string('0', -power - 1) + digits;
        }
        return less + digits[0] + (digits.Length > 1 ? point + digits[1..] : "") + (power < 0 ? "E-" : "E+") + Math.Abs(power).ToString("00", CultureInfo.InvariantCulture);
    }

    /// <param name="d">The day.</param>
    /// <param name="full">A year has four digits always.</param>
    public string DateText(VbaDate d, bool full = false)
    {
        // To the second first: just before midnight is the next day.
        var t = Moment(d);
        // The day 0 is not said, and midnight only when there is nothing else.
        var text = t.Date != s_first ? Written(d, t, full) : "";
        return t.TimeOfDay == TimeSpan.Zero && text.Length > 0 ? text : (text.Length > 0 ? text + " " : "") + OfTime(t);
    }

    private static readonly DateTime s_first = new(1899, 12, 30);

    /// <summary>The time of day as people write it in this language, with ordinary spaces.</summary>
    private string OfTime(DateTime t) => string.Concat(t.ToString("T", Culture).Select(c => char.IsWhiteSpace(c) ? ' ' : c));

    /// <summary>The short date of the language.</summary>
    private string Written(VbaDate d, DateTime t, bool full)
    {
        // The formats of cells know no day before March 1900.
        if (d.Days >= 61)
        {
            return NumberFormat.For(BuiltInFormats.ShortDate).Format((t.Date - s_first).TotalDays, Culture).Text;
        }
        var text = t.ToString("d", Culture);
        return t.Year < 1000 && !full ? text.Replace(t.Year.ToString("0000", CultureInfo.InvariantCulture), t.Year.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal) : text;
    }

    /// <summary>The day and the time of day, to the second.</summary>
    public static DateTime Moment(VbaDate d)
    {
        // Before the first day the part behind the point still counts forwards.
        var day = Math.Truncate(d.Days);
        var seconds = Math.Round(Math.Abs(d.Days - day) * 86400);
        try
        {
            return new DateTime(1899, 12, 30).AddDays(day).AddSeconds(seconds);
        }
        catch (ArgumentOutOfRangeException)
        {
            throw new VbaError(5);
        }
    }

    public static VbaDate DateOf(DateTime t)
    {
        var days = (t.Date - new DateTime(1899, 12, 30)).TotalDays;
        var part = t.TimeOfDay.TotalSeconds / 86400;
        return new VbaDate(days < 0 ? days - part : days + part);
    }

    // ---- What it is ----

    public static bool IsNumber(object? value) => value is double or int or short or byte or long or float or decimal or VbaCurrency;

    /// <summary>As the function TypeName calls it.</summary>
    public static string NameOf(object? value) => value switch
    {
        null => "Empty",
        VbaNull => "Null",
        VbaMissing or VbaErrorValue => "Error",
        bool => "Boolean",
        byte => "Byte",
        short => "Integer",
        int => "Long",
        long => "LongLong",
        float => "Single",
        double => "Double",
        VbaCurrency => "Currency",
        decimal => "Decimal",
        VbaDate => "Date",
        string => "String",
        VbaArray a => (a.Type == VbaType.Object ? "Object" : a.Type.ToString()) + "()",
        VbaObject o => o.Class.Name,
        _ => "Unknown",
    };

    /// <summary>As the function VarType numbers it.</summary>
    public static int KindOf(object? value) => value switch
    {
        null => 0,
        VbaNull => 1,
        short => 2,
        int => 3,
        float => 4,
        double => 5,
        VbaCurrency => 6,
        VbaDate => 7,
        string => 8,
        VbaObject => 9,
        VbaErrorValue or VbaMissing => 10,
        bool => 11,
        decimal => 14,
        byte => 17,
        long => 20,
        VbaArray a => 8192 + (a.Type switch
        {
            VbaType.Boolean => 11, VbaType.Byte => 17, VbaType.Integer => 2, VbaType.Long => 3, VbaType.LongLong => 20, VbaType.Single => 4, VbaType.Double => 5, VbaType.Currency => 6, VbaType.Decimal => 14, VbaType.Date => 7, VbaType.String => 8, VbaType.Object => 9, _ => 12,
        }),
        _ => 13,
    };
}
