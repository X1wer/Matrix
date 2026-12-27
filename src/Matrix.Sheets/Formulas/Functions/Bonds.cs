// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Formats;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Formulas;

/// <summary>
/// Bonds, treasury bills and the French ways of writing off. The rules were worked out from what Excel 2024 gives for some twenty thousand formulas, not from its
/// description, which leaves open what matters here: how days are counted at the end of February, and on which day a coupon falls due when the month is shorter.
/// The day counts ("basis"): 0 months of 30 days (American), 1 the days as they are, 2 the same in a year of 360 days, 3 of 365, 4 months of 30 days (European).
/// </summary>
public static partial class FunctionTable
{
    /// <summary>More coupons than this no bond has: every quarter up to the year 9999.</summary>
    private const int MostCoupons = 40_000;

    private static void AddBonds()
    {
        // ---- Dates of coupons: settlement, maturity, coupons a year, basis ----
        Coupon("COUPPCD", "UTOLSÓ.SZELVÉNYDÁTUM", (e, c) => Out(e, Math.Max(0, c.Before)));
        Coupon("COUPNCD", "ELSŐ.SZELVÉNYDÁTUM", (e, c) => Out(e, c.After));
        Coupon("COUPNUM", "SZELVÉNYSZÁM", (_, c) => c.Before < 0 ? ErrorCode.Num : c.Count);
        Coupon("COUPDAYBS", "SZELVÉNYIDŐ.KEZDETTŐL", (_, c) => Days(Math.Max(0, c.Before), c.Settlement, c.Basis));
        Coupon("COUPDAYS", "SZELVÉNYIDŐ", (_, c) => c.Length);
        Coupon("COUPDAYSNC", "SZELVÉNYIDŐ.KIFIZETÉSTŐL", (_, c) => c.Basis == 0 ? c.Length - c.Gone30 : Days(c.Settlement, c.After, c.Basis));

        // ---- With coupons ----
        Bond("PRICE", "ÁR", 6, 7, (_, a) => Coupons.Of(a[0], a[1], a[5], a[6]) is { Before: >= 0 } c && a[2] >= 0 && a[3] >= 0 && a[4] > 0 ? Price(c, a[2], a[3], a[4]) : ErrorCode.Num, "ddnnnnn");
        Bond("YIELD", "HOZAM", 6, 7, (_, a) => Coupons.Of(a[0], a[1], a[5], a[6]) is { Before: >= 0 } c && a[2] >= 0 && a[3] > 0 && a[4] > 0 ? Yield(c, a[2], a[3], a[4]) : ErrorCode.Num, "ddnnnnn");
        Bond("DURATION", "KAMATÉRZ", 5, 6, (_, a) => Coupons.Of(a[0], a[1], a[4], a[5]) is { Before: >= 0 } c && a[2] >= 0 && a[3] >= 0 ? Duration(c, a[2], a[3]) : ErrorCode.Num, "ddnnnn");
        Bond("MDURATION", "MKAMATÉRZ", 5, 6, (_, a) => Coupons.Of(a[0], a[1], a[4], a[5]) is { Before: >= 0 } c && a[2] >= 0 && a[3] >= 0 ? Duration(c, a[2], a[3]) / (1 + (a[3] / c.Yearly)) : ErrorCode.Num, "ddnnnn");
        Bond("ACCRINT", "IDŐSZAKI.KAMAT", 6, 8, (_, a) => Whole(a[5]) is 1 or 2 or 4 && IsBasis(a[6]) && a[3] > 0 && a[4] > 0 && a[0] < a[2]
            && Accrued(a[0], a[1], a[2], Whole(a[5]), Whole(a[6]), a[7] != 0) is { } periods ? a[4] * a[3] / Whole(a[5]) * periods : ErrorCode.Num, "dddnonnb", 0, 1);
        Bond("ODDFPRICE", "ELTÉRŐ.EÁR", 8, 9, (_, a) => OddFirst.Of(a) is { } o && a[4] >= 0 && a[5] >= 0 && a[6] > 0 ? o.Price(a[4], a[5], a[6]) : ErrorCode.Num, "ddddnnnnn");
        Bond("ODDFYIELD", "ELTÉRŐ.EHOZAM", 8, 9, (_, a) => OddFirst.Of(a) is { } o && a[4] >= 0 && a[5] > 0 && a[6] > 0 ? Falling(y => o.Price(a[4], y, a[6]) - a[5], -o.Yearly, a[4]) ?? (CellValue)ErrorCode.Num : ErrorCode.Num, "ddddnnnnn");
        Bond("ODDLPRICE", "ELTÉRŐ.UÁR", 7, 8, (_, a) => OddLast(a) is var (all, before, left) && a[3] >= 0 && a[4] >= 0 && a[5] > 0
            ? ((a[5] + (all * 100 * a[3] / Whole(a[6]))) / (1 + (left * a[4] / Whole(a[6])))) - (before * 100 * a[3] / Whole(a[6])) : ErrorCode.Num, "dddnnnnn");
        Bond("ODDLYIELD", "ELTÉRŐ.UHOZAM", 7, 8, (_, a) => OddLast(a) is var (all, before, left) && a[3] >= 0 && a[4] > 0 && a[5] > 0
            ? (a[5] + (all * 100 * a[3] / Whole(a[6])) - a[4] - (before * 100 * a[3] / Whole(a[6]))) / (a[4] + (before * 100 * a[3] / Whole(a[6]))) * Whole(a[6]) / left : ErrorCode.Num, "dddnnnnn");

        // ---- Without coupons: everything is paid at the end ----
        Bond("PRICEDISC", "ÁR.LESZÁM", 4, 5, Once((t, a) => a[2] > 0 && a[3] > 0 ? a[3] - (a[2] * a[3] * t) : ErrorCode.Num), "ddnnn");
        Bond("YIELDDISC", "HOZAM.LESZÁM", 4, 5, Once((t, a) => a[2] > 0 && a[3] > 0 ? (a[3] - a[2]) / a[2] / t : ErrorCode.Num), "ddnnn");
        Bond("DISC", "LESZÁM", 4, 5, Once((t, a) => a[2] > 0 && a[3] > 0 ? (a[3] - a[2]) / a[3] / t : ErrorCode.Num), "ddnnn");
        Bond("INTRATE", "KAMATRÁTA", 4, 5, Once((t, a) => a[2] > 0 && a[3] > 0 ? (a[3] - a[2]) / a[2] / t : ErrorCode.Num), "ddnnn");
        Bond("RECEIVED", "KAPOTT", 4, 5, Once((t, a) => a[2] > 0 && a[3] > 0 && 1 - (a[3] * t) is > 0 and var rest ? a[2] / rest : ErrorCode.Num), "ddnnn");
        Bond("ACCRINTM", "LEJÁRATI.KAMAT", 4, 5, (_, a) => a[0] <= a[1] && IsBasis(a[4]) && a[2] > 0 && a[3] > 0 ? a[3] * a[2] * Share(a[0], a[1], Whole(a[4])) : ErrorCode.Num, "ddnon");
        Bond("PRICEMAT", "ÁR.LEJÁRAT", 5, 6, (_, a) => AtMaturity(a) is var (issued, whole, left) && a[3] >= 0 && a[4] >= 0 ? ((100 + (whole * a[3] * 100)) / (1 + (left * a[4]))) - (issued * a[3] * 100) : ErrorCode.Num, "dddnnn");
        Bond("YIELDMAT", "HOZAM.LEJÁRAT", 5, 6, (_, a) => AtMaturity(a) is var (issued, whole, left) && a[3] >= 0 && a[4] > 0 ? (((1 + (whole * a[3])) / ((a[4] / 100) + (issued * a[3]))) - 1) / left : ErrorCode.Num, "dddnnn");
        Bond("TBILLPRICE", "KJEGY.ÁR", 3, 3, (_, a) => Bill(a) is { } d && 100 * (1 - (a[2] * d / 360)) is > 0 and var price ? price : ErrorCode.Num, "ddn");
        Bond("TBILLYIELD", "KJEGY.HOZAM", 3, 3, (_, a) => Bill(a) is { } d ? (100 - a[2]) / a[2] * 360 / d : ErrorCode.Num, "ddn");
        Bond("TBILLEQ", "KJEGY.EGYENÉRT", 3, 3, (_, a) =>
        {
            if (Bill(a) is not { } d)
            {
                return ErrorCode.Num;
            }
            if (d <= 182)
            {
                return 360 - (a[2] * d) is > 0 and var rest ? 365 * a[2] / rest : ErrorCode.Num;
            }
            // Longer than half a year it is compared with a bond that has paid a coupon meanwhile.
            double price = 1 - (a[2] * d / 360), t = d / (d == 366 ? 366 : 365);
            return price <= 0 ? ErrorCode.Num : ((-2 * t) + (2 * Math.Sqrt((t * t) - (((2 * t) - 1) * (1 - (1 / price)))))) / ((2 * t) - 1);
        }, "ddn");

        // ---- Writing off the French way ----
        Bond("AMORLINC", "ÉRTÉKCSÖKK", 6, 7, (_, a) =>
        {
            if (FirstYear(a) is not { } year)
            {
                return ErrorCode.Num;
            }
            double cost = a[0], rest = cost - a[3], one = cost * a[5], first = Math.Min(one * year, rest);
            // The years after the first one are full ones; what is left at the end goes in the last.
            return rest == 0 ? 0 : a[4] == 0 ? first : Math.Max(0, Math.Min(one, rest - first - (one * (Math.Max(1, Math.Floor(a[4])) - 1))));
        }, "nddnnnn");
        Bond("AMORDEGRC", "ÉRTÉKCSÖKK.TÉNYEZŐVEL", 6, 7, (_, a) =>
        {
            if (FirstYear(a) is not { } year || a[5] >= 0.5)
            {
                return ErrorCode.Num;
            }
            // Bought on the last day of the first period: that counts as a whole year then, and is one of those it lasts.
            double value = a[0], life = Math.Ceiling((1 / a[5]) - 1e-9) - (a[1] == a[2] ? 1 : 0), period = a[4] == 0 ? 0 : Math.Max(1, Math.Floor(a[4]));
            var rate = a[5] * (1 / a[5] < 5 ? 1.5 : 1 / a[5] <= 6 ? 2 : 2.5);
            if (value == a[3])
            {
                return 0;
            }
            var part = Math.Floor(Math.Min(year * rate * value, value - a[3]) + 0.5);
            if (period == 0 || period >= life && life > 2 || period > MostTerms)
            {
                return period == 0 ? part : 0;
            }
            value -= part;
            for (var k = 1; k <= period; k++)
            {
                WorkGuard.Tick();
                if (value < a[3])
                {
                    return 0;
                }
                if (k == life - 1 && k > 1)
                {
                    return Math.Floor(value + 0.5);
                }
                // Half of what is left in the last year but one, and all of it in the last.
                part = value * (k == life - 2 ? 0.5 : rate);
                value -= part;
            }
            return Math.Floor(part + 0.5);
        }, "nddnnnn");

        static void Coupon(string name, string hungarian, Func<Eval, Coupons, CellValue> f) =>
            Bond(name, hungarian, 3, 4, (e, a) => Coupons.Of(a[0], a[1], a[2], a[3]) is { } c ? f(e, c) : ErrorCode.Num, "ddnn");

        static Func<Eval, double[], CellValue> Once(Func<double, double[], CellValue> f) => (_, a) => a[0] < a[1] && IsBasis(a[4]) ? f(Share(a[0], a[1], Whole(a[4])), a) : ErrorCode.Num;
    }

    /// <summary>
    /// A function of these. Excel took them over from an add-in, and they are stricter than the others: truth values are refused, so are ranges, and what has to be given
    /// cannot be left empty. The kinds: d a day (1900 to 9999, without its hour), n a number, b true or false, o an amount that is 1000 when it is left out.
    /// </summary>
    /// <param name="missing">What the arguments mean that can be left out: the one after the last that must be there, and so on.</param>
    private static void Bond(string name, string hungarian, int min, int max, Func<Eval, double[], CellValue> f, string kinds, params double[] missing) =>
        Add(name, hungarian, min, max, kinds.Replace('d', 'p').Replace('n', 'p').Replace('b', 'q'), FunctionCategory.Finance, (e, a) =>
        {
            var numbers = new double[max];
            for (var i = 0; i < max; i++)
            {
                numbers[i] = N(a, i, kinds[i] == 'o' ? 1000 : i >= min && i - min < missing.Length ? missing[i - min] : 0);
                if (kinds[i] == 'd')
                {
                    numbers[i] = Math.Floor(In(e, numbers[i]));
                    if (IsNoDay(numbers[i]))
                    {
                        return ErrorCode.Num;
                    }
                }
            }
            return f(e, numbers);
        });

    private static int Whole(double n) => (int)Math.Clamp(Math.Floor(n), -1, 100);

    private static bool IsBasis(double basis) => Whole(basis) is >= 0 and <= 4;

    // ---- Counting days ----

    private static bool EndsMonth(double day)
    {
        var (y, m, d) = Serial.Date(day);
        return d == DateTime.DaysInMonth(y, m);
    }

    private static bool EndsFebruary(double day) => Serial.Date(day).Month == 2 && EndsMonth(day);

    private static double Months30(double from, double to, int day1, int day2)
    {
        var (y1, m1, _) = Serial.Date(from);
        var (y2, m2, _) = Serial.Date(to);
        return ((y2 - y1) * 360) + ((m2 - m1) * 30) + day2 - day1;
    }

    /// <summary>Months of 30 days, the American way. A 31st as the end counts as the 30th only when the beginning is the 30th or 31st, and not when it is the end of February.</summary>
    private static double Nasd(double from, double to)
    {
        int d1 = Serial.Date(from).Day, d2 = Serial.Date(to).Day;
        d2 = d2 == 31 && d1 >= 30 ? 30 : d2;
        d1 = Math.Min(d1, 30);
        return EndsFebruary(from) ? Months30(from, to, 30, EndsFebruary(to) ? 30 : d2) : Months30(from, to, d1, d2);
    }

    /// <summary>The same with the last day of every month counted as the 30th on both sides: the length of the odd periods is measured like that.</summary>
    private static double Even30(double from, double to)
    {
        static int Day(double day) => Serial.Date(day).Day is 31 || EndsFebruary(day) ? 30 : Serial.Date(day).Day;
        return Months30(from, to, Day(from), Day(to));
    }

    private static double Days(double from, double to, int basis) => basis switch { 0 => Nasd(from, to), 4 => Days360(from, to, true), _ => to - from };

    /// <summary>A part of a year.</summary>
    private static double Share(double from, double to, int basis) => basis is 1 or 3 ? YearFraction(from, to, basis)!.Value : Days(from, to, basis) / 360;

    /// <summary>So many months later (or earlier): the same day, or the last one of a shorter month; with <paramref name="end"/> always the last. May lie before 1900.</summary>
    private static double Later(double day, int months, bool end)
    {
        var (y, m, d) = Serial.Date(day);
        var month = (y * 12) + m - 1 + months;
        (y, m) = (month / 12, (month % 12) + 1);
        if (y > 9999)
        {
            return Serial.Max + 1;
        }
        var last = DateTime.DaysInMonth(y, m);
        var days = (new DateTime(y, m, end ? last : Math.Min(Math.Max(d, 1), last)) - new DateTime(1899, 12, 30)).Days;
        return days < 61 ? days - 1 : days;
    }

    // ---- Coupons ----

    /// <summary>Where a day lies among the coupons of a bond. They are counted back from its maturity; one due at the end of a month always has them at the end of a month.</summary>
    private sealed record Coupons(double Settlement, double Maturity, int Yearly, int Basis, double Before, double After, int Count)
    {
        public static Coupons? Of(double settlement, double maturity, double yearly, double basis)
        {
            if (settlement >= maturity || Whole(yearly) is not (1 or 2 or 4) || !IsBasis(basis))
            {
                return null;
            }
            var (step, end) = (12 / Whole(yearly), EndsMonth(maturity));
            var (y1, m1, _) = Serial.Date(settlement);
            var (y2, m2, _) = Serial.Date(maturity);
            // No more than one too few: the last steps are looked at one by one.
            var n = Math.Max(1, (((y2 - y1) * 12) + m2 - m1) / step);
            while (Later(maturity, -step * n, end) > settlement)
            {
                n++;
            }
            while (n > 1 && Later(maturity, -step * (n - 1), end) <= settlement)
            {
                n--;
            }
            return new Coupons(settlement, maturity, Whole(yearly), Whole(basis), Later(maturity, -step * n, end), n == 1 ? maturity : Later(maturity, -step * (n - 1), end), n);
        }

        /// <summary>The days of the period, as the basis counts them.</summary>
        public double Length => Basis switch { 1 => After - Before, 3 => 365.0 / Yearly, _ => 360.0 / Yearly };

        /// <summary>In months of 30 days, how much of the period has gone for the one who counts what is left: the coupon counts from the day it is due on in a long month, and from the 30th when the next one comes at the end of February.</summary>
        public double Gone30
        {
            get
            {
                var due = EndsMonth(Maturity) || EndsFebruary(After) ? 30 : Math.Min(30, Serial.Date(Maturity).Day);
                var day = Serial.Date(Settlement).Day;
                return Months30(Before, Settlement, due, day == 31 && Serial.Date(Before).Day >= 30 || EndsFebruary(Before) && EndsFebruary(Settlement) ? 30 : day);
            }
        }

        /// <summary>The part of the period that has gone, and what is left of it.</summary>
        public (double Gone, double Left) Shares
        {
            get
            {
                var gone = Days(Before, Settlement, Basis) / Length;
                return (gone, 1 - gone);
            }
        }
    }

    private static double Price(Coupons c, double rate, double yield, double redemption)
    {
        var (gone, left) = c.Shares;
        double coupon = 100 * rate / c.Yearly, y = yield / c.Yearly;
        if (c.Count == 1)
        {
            return ((redemption + coupon) / (1 + (left * y))) - (coupon * gone);
        }
        var sum = redemption / Math.Pow(1 + y, c.Count - 1 + left);
        for (var k = 0; k < c.Count; k++)
        {
            WorkGuard.Tick(4);
            sum += coupon / Math.Pow(1 + y, k + left);
        }
        return sum - (coupon * gone);
    }

    private static CellValue Yield(Coupons c, double rate, double price, double redemption)
    {
        if (c.Count > 1)
        {
            return Falling(y => Price(c, rate, y, redemption) - price, -c.Yearly, rate) is { } found ? found : ErrorCode.Num;
        }
        // Within the last period there is a formula for it, and its days are counted for themselves.
        var length = c.Basis is 0 or 4 ? 360.0 / c.Yearly : c.After - c.Before;
        double gone = Days(c.Before, c.Settlement, c.Basis) / length, left = Days(c.Settlement, c.Maturity, c.Basis) / length, coupon = rate / c.Yearly;
        var paid = (price / 100) + (gone * coupon);
        return left == 0 ? ErrorCode.Num : ((redemption / 100) + coupon - paid) / paid * c.Yearly / left;
    }

    /// <summary>The time until the payments come, each as heavy as it is worth today.</summary>
    private static double Duration(Coupons c, double rate, double yield)
    {
        var (_, left) = c.Shares;
        double y = yield / c.Yearly, worth = 0, waited = 0;
        for (var k = 0; k < c.Count; k++)
        {
            WorkGuard.Tick(4);
            var now = ((100 * rate / c.Yearly) + (k == c.Count - 1 ? 100 : 0)) / Math.Pow(1 + y, k + left);
            worth += now;
            waited += now * (k + left) / c.Yearly;
        }
        return waited / worth;
    }

    /// <summary>
    /// Where a function that only ever falls, from beyond all bounds at <paramref name="least"/>, passes zero: Newton's steps, and halving wherever one of them would
    /// lead out of what is known. It always comes to an end.
    /// </summary>
    private static double? Falling(Func<double, double> f, double least, double guess)
    {
        double low = least, high = double.PositiveInfinity, x = Math.Max(guess, least + 0.5);
        for (var i = 0; i < 300; i++)
        {
            WorkGuard.Tick(16);
            var y = f(x);
            if (double.IsNaN(y))
            {
                return null;
            }
            if (y == 0)
            {
                return x;
            }
            (low, high) = y > 0 ? (x, high) : (low, x);
            var h = Math.Max(Math.Abs(x), 1e-3) * 1e-6;
            var slope = (f(x + h) - f(x - h)) / (2 * h);
            var next = x - (y / slope);
            if (!double.IsFinite(next) || next <= low || next >= high)
            {
                next = double.IsPositiveInfinity(high) ? ((x - least) * 2) + least + 1 : (low + high) / 2;
            }
            if (next > 1e9)
            {
                return null;
            }
            if (Math.Abs(next - x) <= 1e-14 * Math.Max(1, Math.Abs(next)))
            {
                return next;
            }
            x = next;
        }
        return high - low < 1e-9 * Math.Max(1, Math.Abs(x)) ? x : null;
    }

    // ---- Interest that has gathered ----

    /// <summary>
    /// How many periods of interest have gathered between the issue and the settlement. The first one is as long as the issue makes it. Without "all", what lies between
    /// that one and the last full period before the first payment is left out, and so it is negative when the settlement comes long before: that is what Excel gives.
    /// </summary>
    private static double? Accrued(double issue, double first, double settlement, int yearly, int basis, bool all)
    {
        var (step, end) = (12 / yearly, EndsMonth(first));
        // The dates of the coupons back from the first one, until the issue is passed.
        List<double> dates = [first];
        while (dates[^1] > issue || dates.Count == 1)
        {
            WorkGuard.Tick(16);
            dates.Add(Later(dates[^1], -step, end));
        }
        if (dates[^1] < 0)
        {
            return null;
        }
        double Usual(double from, double to) => basis switch { 1 => to - from, 3 => 365.0 / yearly, _ => 360.0 / yearly };
        var usual = Usual(dates[1], first);
        var next = dates[^1] == issue ? issue : dates[^2];
        var part = dates[^1] == issue ? 0 : Days(issue, next, basis) / (basis switch { 0 or 2 => Even30(dates[^1], next), 4 => Days(dates[^1], next, 4), _ => Usual(dates[^1], next) });
        // Issued within the last period before the first payment there is nothing before it.
        var full = Math.Max(0, dates.Count - (dates[^1] == issue ? 2 : 3));
        double since = dates[1] <= issue ? next : dates[1];
        if (all && settlement > first)
        {
            var more = 0;
            while (Later(since, step * (more + 1), end) < settlement)
            {
                WorkGuard.Tick(16);
                more++;
            }
            return part + full + more + (Days(Later(since, step * more, end), settlement, basis) / usual);
        }
        return issue >= dates[1] ? Days(issue, settlement, basis) / usual : part + (all ? full : 0) + (Days(dates[1], settlement, basis) / usual);
    }

    /// <summary>Bonds that pay their interest with the redemption: the parts of a year from the issue to the settlement, to the maturity, and between the two.</summary>
    private static (double Issued, double Whole, double Left)? AtMaturity(double[] a)
    {
        double settlement = a[0], maturity = a[1], issue = a[2];
        if (settlement >= maturity || issue >= settlement || !IsBasis(a[5]))
        {
            return null;
        }
        var basis = Whole(a[5]);
        double gone = Days(issue, settlement, basis), all = Days(issue, maturity, basis);
        var year = basis switch { 1 => (settlement - issue) / YearFraction(issue, settlement, 1)!.Value, 3 => 365, _ => 360 };
        return (gone / year, all / year, (all - gone) / year);
    }

    /// <summary>The days of a treasury bill; it runs for a year at most.</summary>
    private static double? Bill(double[] a) => a[2] > 0 && a[0] < a[1] && a[1] <= Later(a[0], 12, false) ? a[1] - a[0] : null;

    // ---- Odd periods ----

    /// <summary>The last period is longer or shorter than the others: its parts, counted in usual periods, from the last payment to the maturity, to the settlement, and between the two.</summary>
    private static (double All, double Before, double Left)? OddLast(double[] a)
    {
        double settlement = a[0], maturity = a[1], last = a[2];
        if (last >= settlement || settlement >= maturity || Whole(a[6]) is not (1 or 2 or 4) || !IsBasis(a[7]) || Later(last, -12 / Whole(a[6]), false) < 0)
        {
            return null;
        }
        var (step, basis) = (12 / Whole(a[6]), Whole(a[7]));
        double Even(double from, double to) => basis == 0 ? Even30(from, to) : Days(from, to, basis);
        double all = 0, before = 0, left = 0;
        for (var from = last; from < maturity;)
        {
            WorkGuard.Tick(16);
            // One after the other: a day the months have been too short for once does not come back.
            var to = Later(from, step, false);
            var length = Even(from, to);
            all += to > maturity ? Even(from, maturity) / length : 1;
            before += settlement <= from ? 0 : settlement < to ? Days(from, settlement, basis) / length : 1;
            left += to <= settlement ? 0 : Days(Math.Max(from, settlement), Math.Min(to, maturity), basis) / length;
            from = to;
        }
        return (all, before, left);
    }

    /// <summary>The first period is longer or shorter than the others.</summary>
    /// <param name="Yearly">Coupons a year.</param>
    /// <param name="Later">The coupons after the first one.</param>
    /// <param name="First">The first one, in usual coupons.</param>
    /// <param name="Gone">What has gathered of it until the settlement.</param>
    /// <param name="Wait">The periods until it is paid.</param>
    private sealed record OddFirst(int Yearly, int Later, double First, double Gone, double Wait)
    {
        public static OddFirst? Of(double[] a)
        {
            double settlement = a[0], maturity = a[1], issue = a[2], first = a[3];
            if (issue >= settlement || settlement >= first || first >= maturity || Whole(a[7]) is not (1 or 2 or 4) || !IsBasis(a[8]))
            {
                return null;
            }
            var (step, basis, end) = (12 / Whole(a[7]), Whole(a[8]), EndsMonth(first));
            var (y1, m1, _) = Serial.Date(first);
            var (y2, m2, _) = Serial.Date(maturity);
            var months = ((y2 - y1) * 12) + m2 - m1;
            if (months % step != 0 || FunctionTable.Later(maturity, -months, EndsMonth(maturity)) != first)
            {
                // The first payment is no day of a coupon.
                return null;
            }
            double Usual(double from, double to) => basis switch { 1 => to - from, 3 => 365.0 / Whole(a[7]), _ => 360.0 / Whole(a[7]) };
            if (FunctionTable.Later(issue, -step, false) < 0)
            {
                return null;
            }
            var isLong = FunctionTable.Later(first, -step, false) >= issue;
            double all = 0, gone = 0;
            for (var to = first; to > issue;)
            {
                WorkGuard.Tick(16);
                var from = FunctionTable.Later(to, -step, !isLong && end);
                var length = Usual(from, to);
                all += from < issue ? Days(issue, to, basis) / length : 1;
                gone += settlement <= Math.Max(from, issue) ? 0 : Days(Math.Max(from, issue), Math.Min(settlement, to), basis) / length;
                to = from;
            }
            var c = Coupons.Of(settlement, first, a[7], basis)!;
            var left = basis == 4 && isLong ? c.Shares.Left : (basis == 0 && isLong ? Even30(settlement, c.After) : Days(settlement, c.After, basis)) / c.Length;
            var wait = c.Count - 1;
            if (isLong && end && !EndsMonth(settlement))
            {
                // Excel counts every month that has begun here, so that in the end it waits for a period more than there is.
                var (y, m, _) = Serial.Date(settlement);
                wait = Math.Max(1, (((y1 - y) * 12) + m1 - m + step - 1) / step);
            }
            return new OddFirst(Whole(a[7]), months / step, all, gone, wait + left);
        }

        public double Price(double rate, double yield, double redemption)
        {
            double y = 1 + (yield / Yearly), coupon = 100 * rate / Yearly;
            var sum = (redemption / Math.Pow(y, Later + Wait)) + (coupon * First / Math.Pow(y, Wait)) - (coupon * Gone);
            for (var k = 1; k <= Later; k++)
            {
                WorkGuard.Tick(4);
                sum += coupon / Math.Pow(y, k + Wait);
            }
            return sum;
        }
    }

    /// <summary>
    /// The part of the first year for writing off: cost, day of purchase, end of the first period, what is left at the end, period, rate, basis. Null when it cannot be.
    /// A 29 February counts as the 28th, and the year is as long as that of the purchase.
    /// </summary>
    private static double? FirstYear(double[] a)
    {
        double bought = a[1], end = a[2];
        if (a[0] <= 0 || a[3] < 0 || a[3] > a[0] || a[4] < 0 || a[5] <= 0 || bought > end || !IsBasis(a[6]) || Whole(a[6]) == 2)
        {
            return null;
        }
        static double NoLeap(double day) => Serial.Date(day) is (_, 2, 29) ? day - 1 : day;
        var part = Whole(a[6]) switch
        {
            1 => (NoLeap(end) - NoLeap(bought)) / (DateTime.IsLeapYear(Serial.Date(bought).Year) ? 366 : 365),
            3 => (NoLeap(end) - NoLeap(bought)) / 365,
            var basis => Days(bought, end, basis) / 360,
        };
        return part == 0 ? 1 : part;
    }
}
