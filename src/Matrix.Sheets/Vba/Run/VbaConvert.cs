// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using Matrix.Sheets.Formats;

namespace Matrix.Sheets.Vba.Run;

/// <summary>Turns values into other kinds of them, the way VBA does it. Numbers and days in texts are read and written as in the language of the workbook.</summary>
internal sealed partial class VbaConvert(CultureInfo culture)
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
                return value as byte? ?? (byte)ToWhole(value, 0, 255);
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
            default:
                var n = ToDouble(value);
                return Math.Abs(n) < 7.9e28 ? (decimal)n : throw new VbaError(6);
        }
    }

    private static decimal Money(decimal amount) => Math.Abs(amount) < 922_337_203_685_477.58m ? Math.Round(amount, 4, MidpointRounding.ToEven) : throw new VbaError(6);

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
            return TryDate(s, out var date) ? date : TryNumber(s, out var number) ? Day(number) : throw new VbaError(13);
        }
        return Day(ToDouble(value));

        static VbaDate Day(double days) => days is > -657435 and < 2958466 ? new VbaDate(days) : throw new VbaError(6);
    }

    /// <summary>A number written the way of the language: with its decimal sign, spaces or points between the thousands, a sign of money.</summary>
    public bool TryNumber(string text, out double number)
    {
        number = 0;
        var s = text.Trim();
        if (s.Length is 0 or > 400)
        {
            return false;
        }
        if (s.Length > 2 && s[0] == '&' && s[1] is 'h' or 'H' or 'o' or 'O')
        {
            if (!TryRadix(s, out var whole))
            {
                return false;
            }
            number = System.Convert.ToDouble(whole, CultureInfo.InvariantCulture);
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
        if (!double.TryParse(s, NumberStyles.Any, Culture, out number))
        {
            return false;
        }
        return double.IsFinite(number) ? true : throw new VbaError(6);
    }

    /// <summary>"&amp;HFF" and "&amp;O17". Short ones are whole numbers of the short kind, so &amp;HFFFF is -1.</summary>
    public static bool TryRadix(string text, out object value)
    {
        value = (short)0;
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

    /// <summary>A day or a time of day written in the way of the language, or as 2026-12-24.</summary>
    public bool TryDate(string text, out VbaDate date)
    {
        date = default;
        var parsed = InputParser.Parse(text.StartsWith('\'') ? "" : text, Culture, false, DateTime.Today);
        if (!parsed.Value.IsNumber && text.Trim().Split('/', '-') is [var a, var b, { Length: 4 } year] && Culture.TwoLetterISOLanguageName != "hu" && int.TryParse(a, NumberStyles.None, CultureInfo.InvariantCulture, out var day) && day is > 12 and <= 31)
        {
            // 30/1/2020 can only be meant the other way round.
            parsed = InputParser.Parse(b + "/" + a + "/" + year, Culture, false, DateTime.Today);
        }
        if (!parsed.Value.IsNumber || parsed.Format is null || !NumberFormat.For(parsed.Format).IsDate)
        {
            return false;
        }
        var n = parsed.Value.Number;
        // In cells there is a 29 February 1900; before that the days are counted from another one.
        date = new VbaDate(n is >= 1 and < 60 ? n + 1 : n);
        return true;
    }

    // ---- Texts ----

    public string ToText(object? value) => value switch
    {
        string s => s,
        null => "",
        bool b => b ? "True" : "False",
        double d => Number(d),
        float f => f.ToString("G7", Culture),
        int i => i.ToString(CultureInfo.InvariantCulture),
        short i => i.ToString(CultureInfo.InvariantCulture),
        byte i => i.ToString(CultureInfo.InvariantCulture),
        long i => i.ToString(CultureInfo.InvariantCulture),
        decimal m => (m == 0 ? 0 : m / 1.0000000000000000000000000000m).ToString(Culture),
        VbaCurrency c => (c.Amount == 0 ? 0 : c.Amount / 1.0000000000000000000000000000m).ToString(Culture),
        VbaDate d => DateText(d),
        VbaErrorValue e => "Error " + e.Number.ToString(CultureInfo.InvariantCulture),
        _ => throw NoNumber(value),
    };

    /// <summary>With no more digits than are certain.</summary>
    public string Number(double d) => d == 0 ? "0" : d.ToString("G15", Culture);

    public string DateText(VbaDate d)
    {
        var day = Math.Truncate(d.Days);
        // The day 0 is only said when there is nothing else... and then it is the time: midnight.
        var time = d.Days != day || day == 0;
        var text = day != 0 ? Written(d, BuiltInFormats.ShortDate) : "";
        return time ? (text.Length > 0 ? text + " " : "") + OfTime(d) : text;
    }

    /// <summary>The time of day as people write it in this language, with ordinary spaces.</summary>
    private string OfTime(VbaDate d) => string.Concat(Moment(d).ToString("T", Culture).Select(c => char.IsWhiteSpace(c) ? ' ' : c));

    /// <summary>A day in one of the formats of the cells.</summary>
    private string Written(VbaDate d, string format)
    {
        // The formats of cells know no day before 1900.
        if (d.Days is >= 61 or (>= 0 and < 1))
        {
            return NumberFormat.For(format).Format(d.Days, Culture).Text;
        }
        var t = Moment(d);
        return format == BuiltInFormats.ShortDate ? t.ToString("d", Culture) : t.ToString("H:mm:ss", CultureInfo.InvariantCulture);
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
