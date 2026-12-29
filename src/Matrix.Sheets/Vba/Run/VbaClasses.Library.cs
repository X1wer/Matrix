// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;

namespace Matrix.Sheets.Vba.Run;

/// <summary>The functions of the language itself.</summary>
internal static partial class VbaClasses
{
    private const int MaxText = VbaConvert.MaxText;

    private static readonly int[] QuickColors = [0, 8388608, 32768, 8421376, 128, 8388736, 32896, 12632256, 8421504, 16711680, 65280, 16776960, 255, 16711935, 65535, 16777215];

    private static bool IsLeft(object? value) => value is VbaMissing;

    /// <summary>What is Null stays so; everything else is worked on as a text.</summary>
    private static object? OnText(VbaRunner r, object? value, Func<string, object?> change)
    {
        var v = r.Plain(value);
        return v is VbaNull ? v : change(Long(r.Convert.ToText(v)));
    }

    /// <summary>A text another one is made of, about as long: before that it is counted whether there is room for it.</summary>
    private static string Long(string text)
    {
        Room(text.Length);
        return text;
    }

    /// <summary>A text of so many letters is about to be made.</summary>
    private static int Room(int letters)
    {
        Formulas.WorkGuard.Need(letters * 2L);
        Formulas.WorkGuard.Tick(1 + letters / 32);
        return letters;
    }

    /// <summary>Str writes in the American way, whatever the language is.</summary>
    private static readonly VbaConvert s_plain = new(CultureInfo.InvariantCulture);

    /// <summary>Excel does not turn that often.</summary>
    private static bool Turn(double angle) => Math.Abs(angle) < 9.2233720368547758e18;

    private static object? OnNumber(VbaRunner r, object? value, Func<double, double> change)
    {
        var d = change(r.Number(value));
        return double.IsFinite(d) ? d : throw new VbaError(5);
    }

    private static int Length(VbaRunner r, object? value) => r.Int(value) is >= 0 and var n ? n : throw new VbaError(5);

    /// <summary>Whether capital and small letters are the same; without a word about it, as the module says at its beginning.</summary>
    private static bool AsText(VbaRunner r, object? how, bool takesTwo = false) => IsLeft(how) ? r.ComparesText : r.Int(how) switch { 0 => false, 1 or > 2 => true, 2 when takesTwo => true, _ => throw new VbaError(5) };

    private static VbaSearch Search(VbaRunner r, string text, string what, bool asText) => new(text, what, asText ? r.Convert.Culture : null);

    private static VbaArray Listed<T>(VbaType type, IReadOnlyList<T> items, int from = 0)
    {
        var a = new VbaArray(type, [(from, from + items.Count - 1)]);
        for (var i = 0; i < items.Count; i++)
        {
            a.Put(i, items[i] is VbaArray inner ? inner.Clone() : items[i]);
        }
        return a;
    }

    private static VbaArray ArrayOf(VbaRunner r, object? value) => r.Plain(value) as VbaArray ?? throw new VbaError(13);

    /// <summary>Part of a text gets another one in its place: Mid(x, 2, 1) = "y".</summary>
    public static readonly VbaMember PutMid = Call("Mid text start length with", (r, _, a) =>
    {
        var text = r.Text(a[0]);
        var start = r.Int(a[1]);
        var with = r.Text(a[3]);
        if (start < 1 || start > text.Length)
        {
            throw new VbaError(5);
        }
        var count = Math.Min(Math.Min(text.Length - start + 1, with.Length), IsLeft(a[2]) ? int.MaxValue : Length(r, a[2]));
        Room(text.Length);
        return string.Concat(text.AsSpan(0, start - 1), with.AsSpan(0, count), text.AsSpan(start - 1 + count));
    }, VbaType.String);

    /// <summary>LSet and RSet: a text in the room another one has.</summary>
    public static readonly VbaMember PutLeft = Call("LSet room text", (r, _, a) => Aligned(r, a, false), VbaType.String);

    public static readonly VbaMember PutRight = Call("RSet room text", (r, _, a) => Aligned(r, a, true), VbaType.String);

    private static string Aligned(VbaRunner r, object?[] a, bool toRight)
    {
        var (room, text) = (Room(r.Text(a[0]).Length), r.Text(a[1]));
        return text.Length > room ? text[..room] : toRight ? text.PadLeft(room) : text.PadRight(room);
    }

    /// <summary>With the name of the library before it the function begins with 0, whatever the module says.</summary>
    public static readonly VbaMember PlainArray = Call("Array items*", (_, _, a) => Listed(VbaType.Variant, a));

    /// <summary>LoadPicture(""): no picture. For anything else a file would have to be read.</summary>
    public static readonly VbaMember LoadPicture = Call("LoadPicture FileName?", (r, _, a) => IsLeft(a[0]) || r.Text(a[0]).Length == 0 ? VbaObject.Nothing : throw new Macros.MacroRefusedException("macro.vba.outside", "LoadPicture"), VbaType.Object);

    public static readonly VbaClass Library = new VbaClass("VBA").With(
    [
        // ---- Texts ----
        Call("Len text", (r, _, a) => OnText(r, a[0], s => s.Length)),
        Call("Left text length", (r, _, a) => r.Plain(a[0]) is VbaNull unknown ? unknown : Length(r, a[1]) is var n ? OnText(r, a[0], s => s.Length <= n ? s : s[..n]) : null),
        Call("Right text length", (r, _, a) => r.Plain(a[0]) is VbaNull unknown ? unknown : Length(r, a[1]) is var n ? OnText(r, a[0], s => s.Length <= n ? s : s[^n..]) : null),
        Call("Mid text start length?", (r, _, a) =>
        {
            var start = r.Int(a[1]);
            if (r.Plain(a[0]) is VbaNull unknown)
            {
                return unknown;
            }
            var count = IsLeft(a[2]) ? int.MaxValue : Length(r, a[2]);
            return start < 1 ? throw new VbaError(5) : OnText(r, a[0], s => start > s.Length ? "" : s.Substring(start - 1, Math.Min(count, s.Length - start + 1)));
        }),
        Call("Trim text", (r, _, a) => OnText(r, a[0], s => s.Trim(' '))),
        Call("LTrim text", (r, _, a) => OnText(r, a[0], s => s.TrimStart(' '))),
        Call("RTrim text", (r, _, a) => OnText(r, a[0], s => s.TrimEnd(' '))),
        Call("UCase text", (r, _, a) => OnText(r, a[0], s => s.ToUpper(r.Convert.Culture))),
        Call("LCase text", (r, _, a) => OnText(r, a[0], s => s.ToLower(r.Convert.Culture))),
        Call("InStr a b? c? compare?", (r, _, a) =>
        {
            // The first one is a number when a third one is there.
            var hasStart = !IsLeft(a[2]);
            var start = hasStart ? r.Int(a[0]) : 1;
            object? text = r.Plain(hasStart ? a[1] : a[0]), sought = IsLeft(a[1]) ? throw new VbaError(449) : r.Plain(hasStart ? a[2] : a[1]);
            if (text is VbaNull || sought is VbaNull)
            {
                return VbaNull.Value;
            }
            string s = r.Convert.ToText(text), what = r.Convert.ToText(sought);
            return what.Length == 0 && s.Length > 0 ? start : start < 1 ? throw new VbaError(5) : start > s.Length ? 0 : what.Length == 0 ? start : Search(r, s, what, AsText(r, a[3])).Next(start - 1) + 1;
        }),
        Call("InStrRev text what start? compare?", (r, _, a) =>
        {
            string s = r.Text(a[0]), what = r.Text(a[1]);
            var start = IsLeft(a[2]) || r.Int(a[2]) == -1 ? s.Length : r.Int(a[2]);
            if (start < 1 && (s.Length > 0 || !IsLeft(a[2]) && start != 0 || !IsLeft(a[2]) && r.Int(a[2]) == 0))
            {
                throw new VbaError(5);
            }
            if (start > s.Length || s.Length == 0)
            {
                return 0;
            }
            s = Long(s)[..start];
            return what.Length == 0 ? start : Search(r, s, what, AsText(r, a[3], true)).Last() + 1;
        }, VbaType.Long),
        Call("Replace text what with start? count? compare?", (r, _, a) =>
        {
            string s = r.Text(a[0]), what = r.Text(a[1]), with = r.Text(a[2]);
            int start = IsLeft(a[3]) ? 1 : r.Int(a[3]), count = IsLeft(a[4]) ? -1 : r.Int(a[4]);
            if (start < 1 || count < -1)
            {
                throw new VbaError(5);
            }
            if (start > s.Length)
            {
                return "";
            }
            s = Long(s)[(start - 1)..];
            if (what.Length == 0 || count == 0)
            {
                return s;
            }
            var search = Search(r, s, what, AsText(r, a[5], true));
            var sb = new StringBuilder();
            var at = 0;
            while (count-- != 0 && search.Next(at) is >= 0 and var next)
            {
                sb.Append(s, at, next - at).Append(with);
                at = next + what.Length;
                if (sb.Length > MaxText)
                {
                    throw new VbaError(7);
                }
            }
            Room(sb.Length + s.Length - at);
            return sb.Append(s, at, s.Length - at).ToString();
        }, VbaType.String),
        Call("Split text delimiter? limit? compare?", (r, _, a) =>
        {
            string s = Long(r.Text(a[0])), by = IsLeft(a[1]) ? " " : r.Text(a[1]);
            var limit = IsLeft(a[2]) ? -1 : r.Int(a[2]);
            if (limit < -1)
            {
                throw new VbaError(5);
            }
            var parts = new List<string>();
            var at = 0;
            var search = Search(r, s, by, AsText(r, a[3], true));
            while (by.Length > 0 && (limit < 0 || parts.Count < limit - 1) && search.Next(at) is >= 0 and var next)
            {
                parts.Add(s[at..next]);
                at = next + by.Length;
                Formulas.WorkGuard.Tick(4);
            }
            if ((s.Length > 0 || by.Length == 0) && limit != 0)
            {
                parts.Add(s[at..]);
            }
            return Listed(VbaType.String, parts);
        }),
        Call("Join list delimiter?", (r, _, a) =>
        {
            var list = ArrayOf(r, a[0]);
            var by = IsLeft(a[1]) ? " " : r.Text(a[1]);
            var sb = new StringBuilder();
            for (var i = 0; i < list.Data.Length; i++)
            {
                var part = r.Text(list.At(i));
                Formulas.WorkGuard.Need((sb.Length + (long)part.Length) * 2);
                Formulas.WorkGuard.Tick(1 + part.Length / 32);
                sb.Append(i > 0 ? by : "").Append(part);
                if (sb.Length > MaxText)
                {
                    throw new VbaError(7);
                }
            }
            Room(sb.Length);
            return list.Bounds.Length == 1 ? sb.ToString() : throw new VbaError(5);
        }, VbaType.String),
        Call("Filter list what include? compare?", (r, _, a) =>
        {
            var list = ArrayOf(r, a[0]);
            var what = r.Text(a[1]);
            var include = IsLeft(a[2]) || r.Bool(a[2]);
            var asText = AsText(r, a[3]);
            return Listed(VbaType.String, Enumerable.Range(0, list.Data.Length).Select(i => r.Text(list.At(i))).Where(s => (what.Length == 0 || Search(r, s, what, asText).Next(0) >= 0) == include).ToList());
        }),
        Call("StrComp a b compare?", (r, _, a) => r.Plain(a[0]) is VbaNull || r.Plain(a[1]) is VbaNull ? VbaNull.Value : (short)Math.Sign(r.Convert.CompareTexts(r.Text(a[0]), r.Text(a[1]), AsText(r, a[2])))),
        Call("StrConv text conversion locale?", (r, _, a) => r.Int(a[1]) switch
        {
            1 => OnText(r, a[0], s => s.ToUpper(r.Convert.Culture)),
            2 => OnText(r, a[0], s => s.ToLower(r.Convert.Culture)),
            3 => OnText(r, a[0], s => Capitals(s, r.Convert.Culture)),
            _ => throw VbaRunner.Unsupported("StrConv"),
        }),
        Call("StrReverse text", (r, _, a) =>
        {
            var letters = Long(r.Text(a[0])).ToCharArray();
            Array.Reverse(letters);
            return new string(letters);
        }, VbaType.String),
        Call("Space count", (r, _, a) => Length(r, a[0]) is var n and <= MaxText ? new string(' ', Room(n)) : throw new VbaError(7), VbaType.String),
        Call("String count letter", (r, _, a) => r.Int(a[0]) is var _ && r.Plain(a[1]) is VbaNull unknown ? unknown : r.Plain(a[1]) is var c && Length(r, a[0]) is var n and <= MaxText
            ? new string(c is string s ? s.Length > 0 ? s[0] : throw new VbaError(5) : r.Convert.Letter(r.Convert.ToInt(c) & 0xFF), Room(n)) : throw new VbaError(7)),
        Call("Chr code", (r, _, a) => r.Convert.Letter(Code(r, a[0], 0, 255)).ToString(), VbaType.String),
        Call("ChrW code", (r, _, a) => ((char)(Code(r, a[0], -32768, 65535) & 0xFFFF)).ToString(), VbaType.String),
        Call("Asc text", (r, _, a) => (short)r.Convert.NumberOf((char)FirstOf(r, a[0])), VbaType.Integer),
        Call("AscW text", (r, _, a) => unchecked((short)FirstOf(r, a[0])), VbaType.Integer),
        Call("Format value format? firstday? firstweek?", (r, _, a) => VbaFormat.Format(r.Convert, r.Plain(a[0]), IsLeft(a[1]) ? "" : r.Text(a[1]), FirstDay(r, a[2]), FirstWeek(r, a[3])), VbaType.String),
        Call("FormatNumber value digits? leading? parens? group?", (r, _, a) => Grouped(r, a, false, false), VbaType.String),
        Call("FormatPercent value digits? leading? parens? group?", (r, _, a) => Grouped(r, a, false, true), VbaType.String),
        Call("FormatCurrency value digits? leading? parens? group?", (r, _, a) => Grouped(r, a, true, false), VbaType.String),
        Call("FormatDateTime value format?", (r, _, a) => (IsLeft(a[1]) ? 0 : r.Int(a[1])) switch { 0 => "General Date", 1 => "Long Date", 2 => "Short Date", 3 => "Long Time", 4 => "Short Time", _ => throw new VbaError(5) } is var way && r.Plain(a[0]) is null or VbaNull ? "" : VbaFormat.Format(r.Convert, r.Convert.ToDate(r.Plain(a[0])), way), VbaType.String),

        // ---- From one type into another ----
        Call("CStr value", (r, _, a) => r.Plain(a[0]) is VbaErrorValue e ? "Error " + e.Number.ToString(CultureInfo.InvariantCulture) : r.Convert.To(r.Plain(a[0]), VbaType.String), VbaType.String),
        Call("CInt value", (r, _, a) => r.Convert.To(OrNumber(r.Plain(a[0])), VbaType.Integer), VbaType.Integer),
        Call("CLng value", (r, _, a) => r.Convert.To(OrNumber(r.Plain(a[0])), VbaType.Long), VbaType.Long),
        Call("CLngLng value", (r, _, a) => r.Convert.To(OrNumber(r.Plain(a[0])), VbaType.LongLong), VbaType.LongLong),
        Call("CByte value", (r, _, a) => r.Convert.To(OrNumber(r.Plain(a[0])), VbaType.Byte), VbaType.Byte),
        Call("CDbl value", (r, _, a) => r.Convert.To(OrNumber(r.Plain(a[0])), VbaType.Double), VbaType.Double),
        Call("CSng value", (r, _, a) => r.Convert.To(OrNumber(r.Plain(a[0])), VbaType.Single), VbaType.Single),
        Call("CCur value", (r, _, a) => r.Convert.To(OrNumber(r.Plain(a[0])), VbaType.Currency), VbaType.Currency),
        Call("CDec value", (r, _, a) => r.Convert.To(OrNumber(r.Plain(a[0])), VbaType.Decimal)),
        Call("CBool value", (r, _, a) => r.Convert.To(OrNumber(r.Plain(a[0])), VbaType.Boolean), VbaType.Boolean),
        Call("CDate value", (r, _, a) => r.Convert.To(r.Plain(a[0]), VbaType.Date), VbaType.Date),
        Call("CVar value", (r, _, a) => r.Plain(a[0])),
        Call("CVErr number", (r, _, a) => new VbaErrorValue(Code(r, a[0], 0, 65535))),
        Call("Val text", (r, _, a) => VbaFormat.Val(r.Text(a[0])), VbaType.Double),
        Call("Str number", (r, _, a) => s_plain.ToText(r.Plain(a[0]) is var v && v is float or decimal or VbaCurrency ? v : r.Number(a[0])) is var s
            ? s.StartsWith("0.", StringComparison.Ordinal) ? " " + s[1..] : s.StartsWith("-0.", StringComparison.Ordinal) ? "-" + s[2..] : s[0] == '-' ? s : " " + s : null, VbaType.String),
        Call("Hex number", (r, _, a) => InBase(r, a[0], 16)),
        Call("Oct number", (r, _, a) => InBase(r, a[0], 8)),

        // ---- Numbers ----
        Call("Abs number", (r, _, a) => r.Plain(a[0]) is var v && v is VbaNull ? v : v switch
        {
            null => (short)0,
            bool b => b ? (short)1 : (short)0,
            long l => l == long.MinValue ? throw new VbaError(6) : Math.Abs(l),
            VbaDate d => new VbaDate(Math.Abs(d.Days)),
            short s => s == short.MinValue ? throw new VbaError(6) : Math.Abs(s),
            int i => i == int.MinValue ? throw new VbaError(6) : Math.Abs(i),
            float f => Math.Abs(f),
            decimal m => Math.Abs(m),
            VbaCurrency c => new VbaCurrency(Math.Abs(c.Amount)),
            byte => v,
            _ => (object)Math.Abs(r.Convert.ToDouble(v)),
        }),
        Call("Sgn number", (r, _, a) => (short)Math.Sign(r.Number(a[0])), VbaType.Integer),
        Call("Int number", (r, _, a) => Whole(r, a[0], Math.Floor, decimal.Floor)),
        Call("Fix number", (r, _, a) => Whole(r, a[0], Math.Truncate, decimal.Truncate)),
        Call("Sqr number", (r, _, a) => OnNumber(r, a[0], Math.Sqrt), VbaType.Double),
        Call("Exp number", (r, _, a) => Math.Exp(r.Number(a[0])) is var d && double.IsFinite(d) ? d : throw new VbaError(6), VbaType.Double),
        Call("Log number", (r, _, a) => OnNumber(r, a[0], d => d > 0 ? Math.Log(d) : double.NaN), VbaType.Double),
        Call("Sin number", (r, _, a) => OnNumber(r, a[0], d => Turn(d) ? Math.Sin(d) : double.NaN), VbaType.Double),
        Call("Cos number", (r, _, a) => OnNumber(r, a[0], d => Turn(d) ? Math.Cos(d) : double.NaN), VbaType.Double),
        Call("Tan number", (r, _, a) => OnNumber(r, a[0], d => Turn(d) ? Math.Tan(d) : double.NaN), VbaType.Double),
        Call("Atn number", (r, _, a) => OnNumber(r, a[0], Math.Atan), VbaType.Double),
        Call("Round number digits?", (r, _, a) =>
        {
            var digits = IsLeft(a[1]) ? 0 : r.Int(a[1]);
            var v = r.Plain(a[0]);
            if (digits < 0 || digits > 22 && v is not (null or bool or byte or short or int or long or decimal or VbaCurrency))
            {
                throw new VbaError(5);
            }
            // Halves go to the even neighbour; in the way they are written, not as they are kept.
            return v switch
            {
                VbaNull => v,
                null or byte or short or int or long => v ?? (short)0,
                bool b => b ? (short)-1 : (short)0,
                float f => Math.Abs(f) < 7e27f && digits <= 15 ? (float)((double)Math.Round((decimal)(double)f, digits) + 0.0) : f,
                VbaDate d => new VbaDate(digits <= 15 ? (double)Math.Round((decimal)d.Days, digits) : d.Days),
                decimal m => Math.Round(m, Math.Min(28, digits)),
                VbaCurrency c => new VbaCurrency(Math.Round(c.Amount, Math.Min(4, digits))),
                _ => r.Convert.ToDouble(v) is var d && Math.Abs(d) < 7e27 && digits <= 15 ? (double)Math.Round((decimal)d, digits) + 0.0 : d,
            };
        }),
        Call("Rnd number?", (r, _, a) => r.Dice.Next(IsLeft(a[0]) ? 1 : r.Number(a[0])), VbaType.Single),
        Do("Randomize number?", (r, _, a) => r.Dice.Shuffle(IsLeft(a[0]) ? r.Book.Now().TimeOfDay.TotalSeconds : r.Number(a[0]))),
        Call("RGB red green blue", (r, _, a) => Length(r, a[0]) is var red && Length(r, a[1]) is var green && Length(r, a[2]) is var blue ? Math.Min(red, 255) | Math.Min(green, 255) << 8 | Math.Min(blue, 255) << 16 : 0, VbaType.Long),
        Call("QBColor number", (r, _, a) => QuickColors[Code(r, a[0], 0, 15)], VbaType.Long),

        // ---- Days and times ----
        Get("Now", (r, _) => VbaConvert.DateOf(r.Book.Now()), VbaType.Date),
        Get("Date", (r, _) => VbaConvert.DateOf(r.Book.Now().Date), VbaType.Date),
        Get("Time", (r, _) => new VbaDate(Math.Floor(r.Book.Now().TimeOfDay.TotalSeconds) / 86400), VbaType.Date),
        Get("Timer", (r, _) => (float)r.Book.Now().TimeOfDay.TotalSeconds, VbaType.Single),
        Call("Year date", (r, _, a) => OnDate(r, a[0], d => d.Year)),
        Call("Month date", (r, _, a) => OnDate(r, a[0], d => d.Month)),
        Call("Day date", (r, _, a) => OnDate(r, a[0], d => d.Day)),
        Call("Hour date", (r, _, a) => OnDate(r, a[0], d => d.Hour)),
        Call("Minute date", (r, _, a) => OnDate(r, a[0], d => d.Minute)),
        Call("Second date", (r, _, a) => OnDate(r, a[0], d => d.Second)),
        Call("Weekday date firstday?", (r, _, a) => OnDate(r, a[0], d => VbaFormat.Weekday(d, FirstDay(r, a[1])))),
        Call("WeekdayName weekday abbreviate? firstday?", (r, _, a) =>
        {
            var day = (DayOfWeek)((Code(r, a[0], 1, 7) - 1 + (IsLeft(a[2]) || r.Int(a[2]) == 0 ? (int)r.Convert.Culture.DateTimeFormat.FirstDayOfWeek : FirstDay(r, a[2]) - 1)) % 7);
            var names = r.Convert.Culture.DateTimeFormat;
            return !IsLeft(a[1]) && r.Bool(a[1]) ? names.GetAbbreviatedDayName(day) : names.GetDayName(day);
        }, VbaType.String),
        Call("MonthName month abbreviate?", (r, _, a) => Code(r, a[0], 1, 12) is var m && !IsLeft(a[1]) && r.Bool(a[1]) ? VbaFormat.ShortMonth(r.Convert.Culture.DateTimeFormat, m) : r.Convert.Culture.DateTimeFormat.GetMonthName(m), VbaType.String),
        Call("DateSerial year month day", (r, _, a) => VbaFormat.Day(r.Int(a[0]), r.Int(a[1]), r.Int(a[2]), r.Convert.Culture), VbaType.Date),
        Call("TimeSerial hour minute second", (r, _, a) => new VbaDate((r.Int(a[0]) * 3600.0 + r.Int(a[1]) * 60.0 + r.Int(a[2])) / 86400), VbaType.Date),
        Call("DateValue date", (r, _, a) => new VbaDate(Math.Truncate(Written(r, a[0]).Days)), VbaType.Date),
        Call("TimeValue time", (r, _, a) => Written(r, a[0]).Days is var d ? new VbaDate(Math.Abs(d - Math.Truncate(d))) : null, VbaType.Date),
        Call("DateAdd interval number date", (r, _, a) => VbaFormat.Add(r.Text(a[0]), r.Number(a[1]), r.Convert.ToDate(r.Plain(a[2]))), VbaType.Date),
        Call("DateDiff interval date1 date2 firstday? firstweek?", (r, _, a) => VbaFormat.Difference(r.Text(a[0]), r.Convert.ToDate(r.Plain(a[1])), r.Convert.ToDate(r.Plain(a[2])), FirstDay(r, a[3]))),
        Call("DatePart interval date firstday? firstweek?", (r, _, a) => (short)VbaFormat.Part(r.Text(a[0]), VbaConvert.Moment(r.Convert.ToDate(r.Plain(a[1]))), FirstDay(r, a[2]), FirstWeek(r, a[3])), VbaType.Integer),

        // ---- What something is ----
        Call("IsEmpty value", (r, _, a) => (a[0] is VbaObject ? r.Plain(a[0]) : a[0]) is null, VbaType.Boolean),
        Call("IsNull value", (r, _, a) => (a[0] is VbaObject ? r.Plain(a[0]) : a[0]) is VbaNull, VbaType.Boolean),
        Call("IsNumeric value", (r, _, a) => (a[0] is VbaObject ? r.Plain(a[0]) : a[0]) is var v && (v is null or bool || VbaConvert.IsNumber(v) || v is string s && r.Convert.IsNumeric(s, out double _)), VbaType.Boolean),
        Call("IsDate value", (r, _, a) => (a[0] is VbaObject ? r.Plain(a[0]) : a[0]) is var v && (v is VbaDate || v is string s && r.Convert.TryDate(s, out var _)), VbaType.Boolean),
        Call("IsArray value", (r, _, a) => (a[0] is VbaObject { IsNothing: false } o && o.Class.Default is not null ? r.Plain(o) : a[0]) is VbaArray, VbaType.Boolean),
        Call("IsError value", (r, _, a) => (a[0] is VbaObject { IsNothing: false } o && o.Class.Default is not null ? r.Plain(o) : a[0]) is VbaErrorValue, VbaType.Boolean),
        Call("IsObject value", (_, _, a) => a[0] is VbaObject, VbaType.Boolean),
        Call("IsMissing value?", (_, _, a) => a[0] is VbaMissing, VbaType.Boolean),
        Call("TypeName value", (r, _, a) => a[0] is VbaDrawn d ? r.TypeNameOf(d) : VbaConvert.NameOf(a[0]), VbaType.String),
        Call("VarType value", (r, _, a) => VbaConvert.KindOf(a[0] is VbaObject { IsNothing: false } o && o.Class.Default is not null ? r.Plain(o) : a[0]), VbaType.Long),
        Call("LBound list dimension?", (r, _, a) => Bound(r, a).Low, VbaType.Long),
        Call("UBound list dimension?", (r, _, a) => Bound(r, a).High, VbaType.Long),
        Call("Array items*", (r, _, a) => Listed(VbaType.Variant, a, r.Base)),
        Call("IIf condition yes no", (r, _, a) => r.Plain(a[0]) is not VbaNull and var c && r.Convert.ToBool(c) ? a[1] : a[2]),
        Call("Choose items*", (r, _, a) => a.Length == 0 ? throw new VbaError(449) : Math.Truncate(r.Number(a[0])) is >= 1 and < int.MaxValue and var place && (int)place is var i && i < a.Length ? a[i] : VbaNull.Value),
        Call("Switch items*", (r, _, a) =>
        {
            for (var i = 0; i + 1 < a.Length; i += 2)
            {
                if (r.Plain(a[i]) is not VbaNull and var c && r.Convert.ToBool(c))
                {
                    return a[i + 1];
                }
            }
            return VbaNull.Value;
        }),

        Call("Error errornumber?", (r, _, a) => (IsLeft(a[0]) ? r.Err.Number : r.Int(a[0])) is var n && n is < 0 or > 65535 ? throw new VbaError(n < 0 ? 5 : 6) : n == 0 ? "" : IsLeft(a[0]) ? r.Err.Description : VbaErrors.Text(n, r.IsHungarian), VbaType.String),

        // ---- Windows ----
        Do("Load Object", (_, _, a) =>
        {
            // To be named is enough: it is there by now.
            if (VbaRunner.Thing(a[0]) is not VbaInstance { Window: not null })
            {
                throw new VbaError(361);
            }
        }),
        Do("Unload Object", (r, _, a) => r.Unload(a[0])),
        Get("UserForms", (_, _) => One(ref s_forms, UserForms!), gives: "UserForms"),
        Get("DoEvents", (r, _) => (short)r.Windows.Count, VbaType.Integer),
        LoadPicture,

        // ---- Talking to the user ----
        Call("MsgBox prompt buttons? title? helpfile? context?", (r, _, a) =>
        {
            var how = IsLeft(a[1]) ? 0 : r.Int(a[1]);
            int[] buttons = (how & 7) switch { 0 => [1], 1 => [1, 2], 2 => [3, 4, 5], 3 => [6, 7, 2], 4 => [6, 7], 5 => [4, 2], _ => throw new VbaError(5) };
            return r.Ask(new VbaQuestion(Shortened(r.Text(a[0])), IsLeft(a[2]) ? "" : Shortened(r.Text(a[2]), 200), buttons, buttons[Math.Min(how >> 8 & 3, buttons.Length - 1)], how & 0x70, ""));
        }, VbaType.Long),
        Call("InputBox prompt title? default? xpos? ypos? helpfile? context?", (r, _, a) => r.Ask(new VbaQuestion(Shortened(r.Text(a[0])), IsLeft(a[1]) ? "" : Shortened(r.Text(a[1]), 200), [], 0, 0, IsLeft(a[2]) ? "" : Shortened(r.Text(a[2]), 1024))), VbaType.String),
    ]);

    /// <summary>More than this does not fit into a message in Excel, either.</summary>
    private static string Shortened(string text, int most = 1024) => (text.Length > most ? text[..most] + "…" : text).Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Replace("\0", "", StringComparison.Ordinal);

    /// <summary>When it is asked for in words, an error counts as its number.</summary>
    private static object? OrNumber(object? value) => value is VbaErrorValue e ? e.Number : value;

    private static int Code(VbaRunner r, object? value, int low, int high) => r.Int(value) is var n && n >= low && n <= high ? n : throw new VbaError(5);

    private static int FirstOf(VbaRunner r, object? value) => r.Text(value) is { Length: > 0 } s ? s[0] : throw new VbaError(5);

    /// <summary>Which week is the first one of a year; 0 asks for the way of the language.</summary>
    private static int FirstWeek(VbaRunner r, object? value) => (IsLeft(value) ? 1 : Code(r, value, 0, 3)) switch
    {
        0 => r.Convert.Culture.DateTimeFormat.CalendarWeekRule switch { CalendarWeekRule.FirstFourDayWeek => 2, CalendarWeekRule.FirstFullWeek => 3, _ => 1 },
        var n => n,
    };

    /// <summary>Only what stands between blanks is a word: "Kovács-nagy", "3rd".</summary>
    private static string Capitals(string s, CultureInfo culture)
    {
        var letters = s.ToLower(culture).ToCharArray();
        for (var i = 0; i < letters.Length; i++)
        {
            if (i == 0 || letters[i - 1] is '\0' or ' ' or (>= '\t' and <= '\r'))
            {
                letters[i] = char.ToUpper(letters[i], culture);
            }
        }
        return new string(letters);
    }

    /// <summary>FormatNumber and its relatives: a: value, digits, 0 before the point, parentheses for a minus, thousands apart.</summary>
    private static string Grouped(VbaRunner r, object?[] a, bool isMoney, bool isPercent)
    {
        // 0 is no, -1 yes, -2 the way of the language.
        int Said(int i) => IsLeft(a[i]) ? -2 : r.Int(a[i]);
        var c = r.Convert.Culture;
        var places = IsLeft(a[1]) || r.Int(a[1]) == -1 ? isMoney ? c.NumberFormat.CurrencyDecimalDigits : 2 : Code(r, a[1], 0, 99);
        if (r.Plain(a[0]) is null or VbaNull)
        {
            return "";
        }
        var n = r.Number(a[0]) * (isPercent ? 100 : 1);
        var (leading, grouped, parens) = (Said(2) != 0, Said(4) != 0, Said(3) switch { -1 => true, 0 => false, _ => (bool?)null });
        if (isMoney)
        {
            return VbaFormat.Money(n, places, c, parens, leading, grouped);
        }
        var text = VbaFormat.Plain(n, places, grouped, c.NumberFormat, out var isZero, leading) + (isPercent ? "%" : "");
        return n >= 0 || isZero ? text : parens == true ? "(" + text + ")" : "-" + text;
    }

    /// <summary>A day written in a text; anything else is written down first, so the number 45366 is none.</summary>
    private static VbaDate Written(VbaRunner r, object? value) => r.Plain(value) is var v && v is VbaDate d ? d : v is VbaNull ? throw new VbaError(94) : r.Convert.TryDate(r.Convert.ToText(v), out var date) ? date : throw new VbaError(13);

    private static int FirstDay(VbaRunner r, object? value) => IsLeft(value) ? 1 : Code(r, value, 0, 7) is var n && n == 0 ? (int)r.Convert.Culture.DateTimeFormat.FirstDayOfWeek + 1 : n;

    private static object? OnDate(VbaRunner r, object? value, Func<DateTime, int> part) => r.Plain(value) is var v && v is VbaNull ? v : (short)part(VbaConvert.Moment(r.Convert.ToDate(v)));

    private static object? Whole(VbaRunner r, object? value, Func<double, double> of, Func<decimal, decimal> ofDecimal) => r.Plain(value) switch
    {
        null => (short)0,
        VbaNull n => n,
        bool b => b ? (short)-1 : (short)0,
        decimal m => ofDecimal(m),
        VbaCurrency c => new VbaCurrency(ofDecimal(c.Amount)),
        VbaDate d => new VbaDate(of(d.Days)),
        float f => (float)of(f),
        var whole when whole is byte or short or int or long => whole,
        var other => of(r.Convert.ToDouble(other)),
    };

    private static object? InBase(VbaRunner r, object? value, int radix)
    {
        var plain = r.Plain(value);
        if (plain is VbaNull)
        {
            return plain;
        }
        var n = r.Convert.ToWhole(plain, long.MinValue, long.MaxValue);
        // A negative number is written as it is kept: in two bytes when it fits into them.
        return System.Convert.ToString(n >= 0 ? n : n >= short.MinValue && plain is short or bool ? (ushort)(short)n : n >= int.MinValue ? (uint)(int)n : n, radix).ToUpperInvariant();
    }

    private static (int Low, int High) Bound(VbaRunner r, object?[] a)
    {
        var list = ArrayOf(r, a[0]);
        var n = IsLeft(a[1]) ? 1 : r.Int(a[1]);
        return n >= 1 && n <= list.Bounds.Length ? list.Bounds[n - 1] : throw new VbaError(9);
    }
}

/// <summary>The random numbers of VBA: always the same ones, until "Randomize".</summary>
internal sealed class VbaDice
{
    private uint _seed = 327680;

    public float Next(double how)
    {
        if (how < 0)
        {
            var bits = BitConverter.SingleToUInt32Bits((float)how);
            _seed = (bits & 0xFFFFFF) + (bits >> 24) & 0xFFFFFF;
        }
        if (how != 0)
        {
            _seed = (uint)((_seed * 1140671485UL + 12820163) & 0xFFFFFF);
        }
        return _seed / 16777216f;
    }

    public void Shuffle(double with)
    {
        var bits = BitConverter.DoubleToUInt64Bits(with);
        var high = (uint)(bits >> 32);
        _seed = _seed & 0xFF | ((high ^ high >> 16) & 0xFFFF) << 8;
    }
}
