// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Formats;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Formulas;

public static partial class FunctionTable
{
    private static void AddDates()
    {
        const FunctionCategory D = FunctionCategory.Date;

        Add("TODAY", "MA", 0, 0, "", D, (e, _) => Out(e, Serial.From(e.Book.Now().Date)), isVolatile: true);
        Add("NOW", "MOST", 0, 0, "", D, (e, _) => Out(e, Serial.From(e.Book.Now())), isVolatile: true);
        Add("DATE", "DÁTUM", 3, 3, "nnn", D, (e, a) =>
        {
            var y = I(a, 0);
            // Excel's oldest habit: DATE(108;1;2) is in 2008.
            y += y is >= 0 and < 1900 ? e.Book.Date1904 && y < 1904 ? 1904 : 1900 : 0;
            // It counts with small numbers: later days are all the 32767th, and so many months are too many.
            var (month, day) = (Down(a, 1), Down(a, 2) is >= short.MinValue and <= short.MaxValue and var few ? few : short.MaxValue);
            return y > 9999 || month is <= short.MinValue or >= short.MaxValue || Serial.From(y, month, day) is not { } s || Out(e, s) < 0 ? ErrorCode.Num : Out(e, s);
        });
        Add("DATEVALUE", "DÁTUMÉRTÉK", 1, 1, "s", D, (e, a) => InputParser.Parse(S(a, 0), e.Culture, e.Book.Date1904, e.Book.Now()) is { Value.IsNumber: true, Format: { } f } p && NumberFormat.For(f).IsDate && p.Value.Number >= 1 ? Math.Floor(p.Value.Number) : ErrorCode.Value);
        Add("TIMEVALUE", "IDŐÉRTÉK", 1, 1, "s", D, (e, a) => InputParser.Parse(S(a, 0), e.Culture, e.Book.Date1904, e.Book.Now()) is { Value.IsNumber: true, Format: { } f } p && NumberFormat.For(f).IsDate ? p.Value.Number - Math.Floor(p.Value.Number) : ErrorCode.Value);
        Add("TIME", "IDŐ", 3, 3, "nnn", D, (_, a) => a.Any(x => x.Single.Number is >= short.MaxValue + 1 or <= short.MinValue - 1) ? ErrorCode.Num : (Math.Floor(N(a, 0)) * 3600 + Math.Floor(N(a, 1)) * 60 + Math.Floor(N(a, 2))) / 86400 is var t && t < 0 ? ErrorCode.Num : t - Math.Floor(t));
        Add("YEAR", "ÉV", 1, 1, "n", D, Day((s, _) => Serial.Date(s).Year));
        Add("MONTH", "HÓNAP", 1, 1, "n", D, Day((s, _) => Serial.Date(s).Month));
        Add("DAY", "NAP", 1, 1, "n", D, Day((s, _) => Serial.Date(s).Day));
        Add("HOUR", "ÓRA", 1, 1, "n", D, Day((s, _) => Math.Floor(Seconds(s) / 3600)));
        Add("MINUTE", "PERCEK/PERC", 1, 1, "n", D, Day((s, _) => Math.Floor(Seconds(s) / 60) % 60));
        Add("SECOND", "MPERC", 1, 1, "n", D, Day((s, _) => Seconds(s) % 60));
        Add("WEEKDAY", "HÉT.NAPJA", 1, 2, "nn", D, Day((s, a) =>
        {
            var day = Serial.DayOfWeek(s);
            return I(a, 1, 1) switch
            {
                1 => day + 1,
                2 => (day + 6) % 7 + 1,
                3 => (day + 6) % 7,
                >= 11 and <= 17 and var t => (day + 7 - (t - 10) % 7) % 7 + 1,
                _ => ErrorCode.Num,
            };
        }));
        Add("WEEKNUM", "HÉT.SZÁMA", 1, 2, "nn", D, Day((s, a) =>
        {
            var type = I(a, 1, 1);
            if (type == 21)
            {
                return IsoWeek(s);
            }
            var first = type switch { 1 or 17 => 0, 2 or 11 => 1, >= 12 and <= 16 => type - 10, _ => -1 };
            if (first < 0)
            {
                return ErrorCode.Num;
            }
            var start = Serial.From(Serial.Date(s).Year, 1, 1)!.Value;
            return Math.Floor((Math.Floor(s) - start + (Serial.DayOfWeek(start) - first + 7) % 7) / 7) + 1;
        }));
        Add("ISOWEEKNUM", "ISO.HÉT.SZÁMA", 1, 1, "n", D, Day((s, _) => IsoWeek(s)));
        Add("EDATE", "KALK.DÁTUM", 2, 2, "nn", D, Day((s, a) =>
        {
            var (y, m, d) = Serial.Date(s);
            var month = (y * 12L) + m - 1 + I(a, 1);
            var (ny, nm) = ((int)(month / 12), (int)(month % 12) + 1);
            return month < 0 || ny is < 1900 or > 9999 ? ErrorCode.Num : Serial.From(ny, nm, Math.Min(d, DateTime.DaysInMonth(ny, nm)))!.Value;
        }, true));
        Add("EOMONTH", "HÓNAP.UTOLSÓ.NAP", 2, 2, "nn", D, Day((s, a) => Serial.Date(s) is var (y, m, _) && Serial.From(y, m + I(a, 1) + 1, 0) is { } r ? r : ErrorCode.Num, true));
        Add("DAYS", "NAPOK", 2, 2, "vv", D, (e, a) =>
        {
            var x = e.ToNumber(a[0].Single);
            var y = e.ToNumber(a[1].Single);
            return x.IsError ? x : y.IsError ? y : IsNoDay(In(e, x.Number)) || IsNoDay(In(e, y.Number)) ? ErrorCode.Num : Math.Floor(x.Number) - Math.Floor(y.Number);
        });
        Add("DAYS360", "NAP360", 2, 3, "nnb", D, (e, a) => IsNoDay(In(e, N(a, 0))) || IsNoDay(In(e, N(a, 1))) ? ErrorCode.Num : Days360(In(e, N(a, 0)), In(e, N(a, 1)), B(a, 2, false)));
        Add("DATEDIF", "DÁTUMTÓLIG", 3, 3, "nns", D, (e, a) =>
        {
            double from = Math.Floor(In(e, N(a, 0))), to = Math.Floor(In(e, N(a, 1)));
            if (from < 0 || from > to || IsNoDay(to))
            {
                return ErrorCode.Num;
            }
            var (y1, m1, d1) = Serial.Date(from);
            var (y2, m2, d2) = Serial.Date(to);
            var months = (y2 - y1) * 12 + m2 - m1 - (d2 < d1 ? 1 : 0);
            switch (S(a, 2).ToUpperInvariant())
            {
                case "D": return to - from;
                case "M": return months;
                case "Y": return Math.Floor(months / 12.0);
                case "YM": return months % 12;
                case "MD": return d2 >= d1 ? d2 - d1 : to - Serial.From(y2, m2 - 1, Math.Min(d1, m2 == 1 ? 31 : DateTime.DaysInMonth(y2, m2 - 1)))!.Value;
                case "YD":
                    var start = Serial.From(y2, m1, d1)!.Value;
                    return start <= to ? to - start : to - Serial.From(y2 - 1, m1, d1)!.Value;
                default: return ErrorCode.Num;
            }
        });
        Add("YEARFRAC", "TÖRTÉV", 2, 3, "nnn", D, (e, a) => IsNoDay(In(e, N(a, 0))) || IsNoDay(In(e, N(a, 1))) ? ErrorCode.Num : YearFraction(Math.Floor(In(e, N(a, 0))), Math.Floor(In(e, N(a, 1))), I(a, 2)) is { } f ? f : ErrorCode.Num);

        Add("NETWORKDAYS", "ÖSSZ.MUNKANAP", 2, 3, "nnr", D, (e, a) => WorkDays(e, a, "0000011", 2));
        Add("NETWORKDAYS.INTL", "ÖSSZ.MUNKANAP.INTL", 2, 4, "nnvr", D, (e, a) => Weekend(a) is { } w ? WorkDays(e, a, w, 3) : ErrorCode.Value);
        Add("WORKDAY", "KALK.MUNKANAP", 2, 3, "nnr", D, (e, a) => WorkDay(e, a, "0000011", 2));
        Add("WORKDAY.INTL", "KALK.MUNKANAP.INTL", 2, 4, "nnvr", D, (e, a) => Weekend(a) is { } w && w != "1111111" ? WorkDay(e, a, w, 3) : ErrorCode.Value);

        // The number of a day is the first argument; workbooks from 1904 count from another day.
        static FunctionBody Day(Func<double, Val[], CellValue> f, bool givesDate = false) => (e, a) =>
        {
            var s = In(e, N(a, 0));
            if (IsNoDay(s))
            {
                return ErrorCode.Num;
            }
            var v = f(s, a);
            return givesDate && v.IsNumber ? Out(e, v.Number) : v;
        };
    }

    /// <summary>A whole number; -2.5 months are three months back, as in Excel.</summary>
    private static int Down(Val[] a, int i) => (int)Math.Clamp(Math.Floor(N(a, i)), int.MinValue, int.MaxValue);

    /// <summary>Before 1900 or after 9999.</summary>
    private static bool IsNoDay(double serial) => serial is < 0 or >= Serial.Max + 1;

    private static double In(Eval e, double serial) => e.Book.Date1904 ? serial + Serial.Offset1904 : serial;

    private static double Out(Eval e, double serial) => e.Book.Date1904 ? serial - Serial.Offset1904 : serial;

    private static double Seconds(double s) => Math.Round((s - Math.Floor(s)) * 86400) % 86400;

    private static double IsoWeek(double s)
    {
        var thursday = Math.Floor(s) - (Serial.DayOfWeek(s) + 6) % 7 + 3;
        if (thursday < 1)
        {
            // Still a week of 1899.
            return 52;
        }
        return Math.Floor((thursday - Serial.From(Serial.Date(thursday).Year, 1, 1)!.Value) / 7) + 1;
    }

    private static double Days360(double from, double to, bool european)
    {
        var (y1, m1, d1) = Serial.Date(Math.Floor(from));
        var (y2, m2, d2) = Serial.Date(Math.Floor(to));
        if (european)
        {
            d1 = Math.Min(d1, 30);
            d2 = Math.Min(d2, 30);
        }
        else
        {
            d1 = d1 == DateTime.DaysInMonth(y1, m1) ? 30 : d1;
            if (d2 == DateTime.DaysInMonth(y2, m2) && d1 < 30)
            {
                (d2, m2) = (1, m2 + 1);
            }
            else
            {
                d2 = Math.Min(d2, 30);
            }
        }
        return (y2 - y1) * 360 + (m2 - m1) * 30 + d2 - d1;
    }

    private static double? YearFraction(double from, double to, int basis)
    {
        if (from < 0 || to < 0 || basis is < 0 or > 4)
        {
            return null;
        }
        if (from > to)
        {
            (from, to) = (to, from);
        }
        var (y1, m1, d1) = Serial.Date(from);
        var (y2, m2, d2) = Serial.Date(to);
        switch (basis)
        {
            case 0:
                bool feb1 = m1 == 2 && d1 == DateTime.DaysInMonth(y1, 2), feb2 = m2 == 2 && d2 == DateTime.DaysInMonth(y2, 2);
                d2 = feb1 && feb2 ? 30 : d2;
                d1 = feb1 ? 30 : d1;
                d2 = d2 == 31 && d1 >= 30 ? 30 : d2;
                d1 = Math.Min(d1, 30);
                return ((y2 - y1) * 360 + (m2 - m1) * 30 + d2 - d1) / 360.0;
            case 1:
                double year;
                if (y1 == y2)
                {
                    year = DateTime.IsLeapYear(y1) ? 366 : 365;
                }
                else if (y2 == y1 + 1 && (m1 > m2 || m1 == m2 && d1 >= d2))
                {
                    // Within one year: 366 days when a 29 February lies between.
                    year = DateTime.IsLeapYear(y1) && from <= Serial.From(y1, 2, 29) || DateTime.IsLeapYear(y2) && to >= Serial.From(y2, 2, 29) ? 366 : 365;
                }
                else
                {
                    year = Enumerable.Range(y1, y2 - y1 + 1).Average(y => DateTime.IsLeapYear(y) ? 366 : 365);
                }
                return (to - from) / year;
            case 2:
                return (to - from) / 360;
            case 3:
                return (to - from) / 365;
            default:
                return Days360(from, to, true) / 360;
        }
    }

    /// <summary>The weekend as seven digits from Monday on: 1 is a day off.</summary>
    private static string? Weekend(Val[] a)
    {
        if (!Has(a, 2))
        {
            return "0000011";
        }
        var v = a[2].Single;
        if (v.IsText)
        {
            return v.Text.Length == 7 && v.Text.All(c => c is '0' or '1') ? v.Text : null;
        }
        var n = (int)v.Number;
        if (n is >= 1 and <= 7)
        {
            var days = new char[7];
            Array.Fill(days, '0');
            days[(n + 4) % 7] = days[(n + 5) % 7] = '1';
            return new string(days);
        }
        if (n is >= 11 and <= 17)
        {
            var days = new char[7];
            Array.Fill(days, '0');
            days[(n - 11 + 6) % 7] = '1';
            return new string(days);
        }
        return null;
    }

    private static (HashSet<double> Days, CellValue? Error) Holidays(Eval e, Val[] a, int at)
    {
        var days = new HashSet<double>();
        if (!Has(a, at))
        {
            return (days, null);
        }
        foreach (var v in e.Values(a[at]))
        {
            var n = e.ToNumber(v);
            if (n.IsError)
            {
                return (days, n);
            }
            if (IsNoDay(In(e, n.Number)))
            {
                return (days, ErrorCode.Num);
            }
            days.Add(Math.Floor(In(e, n.Number)));
        }
        return (days, null);
    }

    private static bool IsFree(double day, string weekend, HashSet<double> holidays) => weekend[(Serial.DayOfWeek(day) + 6) % 7] == '1' || holidays.Contains(day);

    private static Val WorkDays(Eval e, Val[] a, string weekend, int holidaysAt)
    {
        var (holidays, error) = Holidays(e, a, holidaysAt);
        double from = Math.Floor(In(e, N(a, 0))), to = Math.Floor(In(e, N(a, 1)));
        if (error is { } bad || IsNoDay(from) || IsNoDay(to))
        {
            return error ?? ErrorCode.Num;
        }
        var sign = from <= to ? 1 : -1;
        if (sign < 0)
        {
            (from, to) = (to, from);
        }
        double n = 0;
        for (var d = from; d <= to; d++)
        {
            WorkGuard.Tick(4);
            n += IsFree(d, weekend, holidays) ? 0 : 1;
        }
        return sign * n;
    }

    private static Val WorkDay(Eval e, Val[] a, string weekend, int holidaysAt)
    {
        if (Down(a, 1) == 0)
        {
            return IsNoDay(In(e, N(a, 0))) ? ErrorCode.Num : Math.Floor(N(a, 0));
        }
        var (holidays, error) = Holidays(e, a, holidaysAt);
        if (error is { } bad)
        {
            return bad;
        }
        var d = Math.Floor(In(e, N(a, 0)));
        var n = Down(a, 1);
        for (var step = Math.Sign(n); n != 0;)
        {
            WorkGuard.Tick(4);
            d += step;
            if (d is < 0 or > Serial.Max)
            {
                return ErrorCode.Num;
            }
            n -= IsFree(d, weekend, holidays) ? 0 : step;
        }
        return Out(e, d);
    }
}
