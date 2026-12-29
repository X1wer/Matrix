// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Formats;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Formulas;

/// <summary>
/// Looking ahead (FORECAST.ETS and its relatives). Microsoft does not say how these are worked out; the rules here come from what Excel 2024 gives for some three thousand lists,
/// and give the same digits wherever the length of the season is known. Only finding that length by itself is not always the same as in Excel (see <see cref="Smoothing.FindSeason"/>).
/// </summary>
public static partial class FunctionTable
{
    private static void AddForecasts()
    {
        const FunctionCategory c = FunctionCategory.Statistics;
        // A Hungarian Excel has no names of its own for these. The ones of its description are understood.
        Add("FORECAST.ETS", "FORECAST.ETS/ELŐREJELZÉS.ESIM", 3, 6, "naannn", c, (e, a) => Smoothed(e, a, 1, 3, s => s.At(N(a, 0))));
        Add("FORECAST.ETS.CONFINT", "FORECAST.ETS.CONFINT/ELŐREJELZÉS.ESIM.KONFINT", 3, 7, "naannnn", c, (e, a) => Smoothed(e, a, 1, 4, s => s.Range(N(a, 0), N(a, 3, .95))));
        Add("FORECAST.ETS.SEASONALITY", "FORECAST.ETS.SEASONALITY/ELŐREJELZÉS.ESIM.SZEZONALITÁS", 2, 4, "aann", c, (e, a) => Smoothed(e, a, 0, -1, s => s.Found));
        Add("FORECAST.ETS.STAT", "FORECAST.ETS.STAT/ELŐREJELZÉS.ESIM.STAT", 3, 6, "aannnn", c, (e, a) => Smoothed(e, a, 0, 3, s => s.Stat(N(a, 2))));
    }

    /// <param name="e">Where it is asked.</param>
    /// <param name="a">The arguments.</param>
    /// <param name="values">Which of them holds the values; the times come after it.</param>
    /// <param name="season">Which one tells the length of the season, before how gaps are filled and how values of the same time are put together; -1: it is what is asked for.</param>
    /// <param name="answer">What is wanted of it.</param>
    private static Val Smoothed(Eval e, Val[] a, int values, int season, Func<Smoothing, CellValue> answer)
    {
        var length = season < 0 ? 1 : N(a, season, 1);
        var after = season < 0 ? 2 : season + 1;
        var (fill, together) = (N(a, after, 1), N(a, after + 1, 1));
        return Smoothing.Of(e.ToArray(a[values]), e.ToArray(a[values + 1]), length, fill, together, e.Book.Date1904, out var wrong) is { } s ? answer(s) : wrong;
    }
}

/// <summary>
/// A list of values at equal distances, smoothed exponentially with a trend and, where there is one, a season (what statisticians call ETS AAA and AAN), so that it can be carried on.
/// </summary>
/// <remarks>
/// What was found out about Excel: the first value is met exactly; the trend at the beginning is the slope of a straight line through all values, less the season; the season comes from the
/// distance of the values from the mean of two seasons beginning about there; the three weights are not searched for but picked from a short list, the ones with the smallest squares of errors one step ahead
/// in the first part of the list and many steps ahead in the last part. When the trend was unsteady lately, Excel does not trust it and goes on straight from the last value.
/// </remarks>
public sealed class Smoothing
{
    /// <summary>The longest season Excel knows: the hours of a leap year.</summary>
    public const int LongestSeason = 8784;

    private static readonly (double A, double B, double C)[] Plain =
    [
        (.9, .001, 0), (.002, .001, 0), (.1, .001, 0), (.126, .001, 0), (.25, .001, 0), (.5, .001, 0), (.75, .001, 0), (.1, .099, 0), (.126, .125, 0), (.25, .249, 0), (.5, .499, 0), (.75, .749, 0), (.9, .899, 0),
        (.998, .099, 0), (.998, .249, 0), (.998, .499, 0), (.998, .749, 0), (.998, .899, 0), (.5, .25, 0), (.166667, .0833333, 0), (.333333, .166667, 0), (.666667, .166667, 0), (.666667, .5, 0), (.833333, .0833333, 0), (.833333, .75, 0),
    ];

    private static readonly (double A, double B, double C)[] Seasonal =
    [
        (.751, .001, .001), (.002, .001, .125), (.002, .001, .25), (.002, .001, .5), (.002, .001, .75), (.1, .001, .899), (.1, .099, .899), (.126, .001, .001), (.126, .125, .001), (.166667, .0833333, .0833333), (.25, .001, .749),
        (.25, .249, .749), (.251, .001, .001), (.251, .001, .25), (.251, .25, .001), (.251, .25, .25), (.333333, .166667, .166667), (.5, .001, .499), (.5, .25, .001), (.5, .25, .25), (.5, .499, .499), (.501, .001, .001), (.501, .5, .001),
        (.666667, .166667, .166667), (.666667, .5, .166667), (.75, .001, .249), (.75, .749, .249), (.751, .75, .001), (.833333, .75, .0833333), (.833333, .0833333, .0833333), (.9, .001, .099), (.9, .899, .099), (.998, .099, .001), (.998, .249, .001),
        (.998, .499, .001), (.998, .749, .001), (.998, .899, .001),
    ];

    [ThreadStatic]
    private static List<Smoothing>? s_last;

    /// <summary>For tests: what this thread has worked out is worked out once more.</summary>
    internal static void Forget() => s_last = null;

    private readonly double[] _y;
    private readonly Timeline _times;
    private readonly int _season;
    private readonly (double A, double B, double C) _weights;
    private readonly double[] _errors;
    private readonly double _level, _trend;
    private readonly double[] _seasons;
    private readonly double _deviation;

    // What it was made from, so that the next cell that asks the same gets the same.
    private (double[] Y, double[] T, double Season, double Fill, double Together, bool Is1904) _from;

    /// <summary>The length of the season it finds by itself; 0 when there is none.</summary>
    public int Found { get; }

    /// <summary>How many values there are, those of the gaps included.</summary>
    public int Count => _y.Length;

    /// <summary>The length of the season it goes by; 1 when there is none.</summary>
    public int Season => _season;

    /// <summary>The trend was too unsteady to be trusted: it goes on straight from the last value.</summary>
    public bool IsStraight { get; }

    /// <summary>How far the values were from what was expected one step before, usually.</summary>
    public double Deviation => _deviation;

    internal Timeline Times => _times;

    // ---- Making one ----

    /// <summary>Null when it cannot be done, for the reason Excel gives.</summary>
    /// <param name="values">The values.</param>
    /// <param name="times">Their times: numbers or days, in any order.</param>
    /// <param name="season">1: it is to be found; 0: there is none; or its length.</param>
    /// <param name="fill">1: gaps are filled from their neighbours; 0: with zeros.</param>
    /// <param name="together">How values of the same time become one: 1 mean, 2 and 3 their count, 4 largest, 5 median, 6 smallest, 7 sum.</param>
    /// <param name="is1904">How the workbook counts days.</param>
    /// <param name="wrong">The reason.</param>
    internal static Smoothing? Of(ArrayVal values, ArrayVal times, double season, double fill, double together, bool is1904, out ErrorCode wrong)
    {
        wrong = ErrorCode.NA;
        if (values.Data.Length != times.Data.Length)
        {
            return null;
        }
        double[] y = new double[values.Data.Length], t = new double[y.Length];
        var n = 0;
        for (var i = 0; i < y.Length; i++)
        {
            CellValue v = values.Data[i], at = times.Data[i];
            if (v.IsError || at.IsError)
            {
                wrong = v.IsError ? v.Error : at.Error;
                return null;
            }
            // What has no time is left out. An empty cell with a time is a gap, and so is a text.
            if (at.IsNumber)
            {
                (y[n], t[n]) = (v.IsNumber ? v.Number : double.NaN, at.Number);
                n++;
            }
        }
        return Of(y[..n], t[..n], season, fill, together, is1904, out wrong);
    }

    /// <inheritdoc cref="Of(ArrayVal, ArrayVal, double, double, double, bool, out ErrorCode)"/>
    /// <param name="y">The values; no number (NaN) for a gap.</param>
    public static Smoothing? Of(double[] y, double[] t, double season, double fill, double together, bool is1904, out ErrorCode wrong)
    {
        wrong = ErrorCode.Num;
        var last = s_last ??= [];
        if (last.Find(s => s._from.Season == season && s._from.Fill == fill && s._from.Together == together && s._from.Is1904 == is1904 && s._from.T.AsSpan().SequenceEqual(t) && Alike(s._from.Y, y)) is { } known)
        {
            return known;
        }
        if (season < 0 || season > LongestSeason || season != Math.Floor(season) || fill is not (0 or 1) || together is not (>= 1 and <= 7) || together != Math.Floor(together))
        {
            return null;
        }
        if (Timeline.Of(y, t, fill == 0, (int)together, is1904, out var z, out wrong) is not { } times)
        {
            return null;
        }
        var made = new Smoothing(z, times, (int)season) { _from = (y, t, season, fill, together, is1904) };
        if (last.Count == 8)
        {
            last.RemoveAt(0);
        }
        last.Add(made);
        return made;

        // No number is not equal to itself.
        static bool Alike(double[] a, double[] b) => a.Length == b.Length && System.Runtime.InteropServices.MemoryMarshal.AsBytes(a.AsSpan()).SequenceEqual(System.Runtime.InteropServices.MemoryMarshal.AsBytes(b.AsSpan()));
    }

    private Smoothing(double[] y, Timeline times, int season)
    {
        (_y, _times) = (y, times);
        Found = FindSeason(y);
        var m = season == 1 ? Found : season;
        // Less than a season and a half says nothing about one.
        _season = m = m < 2 || y.Length <= (1.5 * m) + 1 ? 1 : m;
        var (z, trend, seasons) = Beginning(y, m);
        var list = m == 1 ? Plain : Seasonal;
        var tail = Tail(z.Length, m);
        var best = double.PositiveInfinity;
        var scale = z.Sum(v => v * v);
        foreach (var w in list)
        {
            WorkGuard.Tick(z.Length);
            var sum = Errors(z, m, w, trend, seasons, tail);
            // Without any errors the first one is as good as the others.
            if (sum < best * (1 - 1e-12) && !(best <= 1e-22 * scale))
            {
                (best, _weights) = (sum, w);
            }
        }
        _errors = new double[y.Length];
        var trends = new double[y.Length + 1];
        _seasons = [.. seasons];
        (_level, _trend) = Walk(y, m, _weights, trend, _seasons, _errors, trends);
        _deviation = Root(_errors);
        // How the trend was lately: when it went up and down more than it went anywhere, it is not trusted.
        var lately = trends.AsSpan(Math.Max(0, trends.Length - (y.Length >= 11 ? (int)((.43 * y.Length) + 1.25) : y.Length)));
        double mean = 0, spread = 0;
        foreach (var v in lately)
        {
            mean += v / lately.Length;
        }
        foreach (var v in lately)
        {
            spread += (v - mean) * (v - mean) / lately.Length;
        }
        if (Math.Sqrt(spread) > Math.Abs(mean) * (1 + 1e-12) && _deviation > 0)
        {
            IsStraight = true;
            (_level, _trend, _weights.B) = (y[^1] - _seasons[(y.Length - 1) % m], trend, .001);
        }
    }

    /// <summary>The slope of the straight line that lies nearest to every so many-th value.</summary>
    private static double Slope(double[] y, int first = 0, int step = 1)
    {
        var n = 0;
        double sum = 0;
        for (var i = first; i < y.Length; i += step)
        {
            sum += y[i];
            n++;
        }
        if (n < 2)
        {
            return 0;
        }
        double middle = (n - 1) / 2.0, mean = sum / n, up = 0, across = 0;
        for (var k = 0; k < n; k++)
        {
            up += (k - middle) * (y[first + (k * step)] - mean);
            across += (k - middle) * (k - middle);
        }
        return up / across;
    }

    /// <summary>The trend and the season at the beginning. A short list is made longer for this: each season like the first one, with the trend.</summary>
    private static (double[] Longer, double Trend, double[] Seasons) Beginning(double[] y, int m)
    {
        double[] Longer(int length, int period, double by)
        {
            if (y.Length >= length)
            {
                return y;
            }
            var z = new double[length];
            y.CopyTo(z, 0);
            for (var i = y.Length; i < length; i++)
            {
                z[i] = y[i % period] + (by * (i - (i % period)));
            }
            return z;
        }

        if (m == 1)
        {
            var plain = Longer(7, 2, y.Length < 7 ? Slope(y) : 0);
            return (plain, Slope(plain), [0]);
        }
        var least = (3 * m) + ((m + 1) / 2);
        double rise = 0;
        if (y.Length < least)
        {
            for (var p = 0; p < m; p++)
            {
                rise += Slope(y, p, m) / m / m;
            }
        }
        var long1 = Longer(least, m, rise);
        var seasons = new double[m];
        var counts = new int[m];
        int off = (m / 2) - 1, many = Math.Min(long1.Length - (2 * m), 3 * m);
        double two = 0;
        for (var i = 0; i < 2 * m; i++)
        {
            two += long1[i];
        }
        for (var i = 0; i < many; i++)
        {
            seasons[(i + off) % m] += long1[i + off] - (two / (2 * m));
            counts[(i + off) % m]++;
            two += (i + (2 * m) < long1.Length ? long1[i + (2 * m)] : 0) - long1[i];
        }
        for (var p = 0; p < m; p++)
        {
            seasons[p] /= counts[p];
        }
        return (long1, Slope([.. long1.Select((v, i) => v - seasons[i % m])]), seasons);
    }

    /// <summary>So many values at the end are kept apart, to see how well many steps ahead can be told.</summary>
    private static int Tail(int n, int m) => n < 11 ? 0 : Math.Min((int)((.4 * n) + 1e-9), Math.Max(Math.Max(10, 2 * m), (int)Math.Ceiling((.2 * n) - 1e-9)));

    /// <summary>Goes through the values one by one.</summary>
    private static (double Level, double Trend) Walk(ReadOnlySpan<double> y, int m, (double A, double B, double C) w, double trend, double[] seasons, double[]? errors, double[]? trends)
    {
        double level = y[0] - trend - seasons[0], t = trend;
        if (trends is not null)
        {
            trends[0] = t;
        }
        for (int i = 0, p = 0; i < y.Length; i++)
        {
            var e = y[i] - level - t - seasons[p];
            level += t + (w.A * e);
            t += w.B * e;
            seasons[p] += w.C * e;
            p = p + 1 == m ? 0 : p + 1;
            if (errors is not null)
            {
                errors[i] = e;
            }
            if (trends is not null)
            {
                trends[i + 1] = t;
            }
        }
        return (level, t);
    }

    /// <summary>The squares of the errors, one step ahead until the tail begins, and from there for all of the tail.</summary>
    private static double Errors(double[] y, int m, (double A, double B, double C) w, double trend, double[] seasons, int tail)
    {
        var first = y.Length - tail;
        var errors = new double[first];
        var own = (double[])seasons.Clone();
        var (level, t) = Walk(y.AsSpan(0, first), m, w, trend, own, errors, null);
        double sum = 0;
        foreach (var e in errors)
        {
            sum += e * e;
        }
        for (var i = 0; i < tail; i++)
        {
            var e = y[first + i] - level - (t * (i + 1)) - own[(first + i) % m];
            sum += e * e;
        }
        return sum;
    }

    private static double Root(ReadOnlySpan<double> errors)
    {
        double sum = 0;
        foreach (var e in errors)
        {
            sum += e * e;
        }
        return Math.Sqrt(sum / errors.Length);
    }

    // ---- The season ----

    /// <summary>
    /// The length of the season in a list; 0 when there is none to be seen. How Excel does it could not be found out: for clear seasons both say the same, for faint ones or
    /// short lists they often differ. Whoever knows the length should say it.
    /// </summary>
    public static int FindSeason(double[] y)
    {
        var n = y.Length;
        double by = Slope(y), mean = y.Sum() / n, all = 0, size = 0;
        var x = new double[n];
        for (var i = 0; i < n; i++)
        {
            x[i] = y[i] - mean - (by * (i - ((n - 1) / 2.0)));
            all += x[i] * x[i];
            size += y[i] * y[i];
        }
        if (all <= 1e-20 * size)
        {
            return 0;
        }
        double Alike(int p)
        {
            if (p >= n)
            {
                return double.NegativeInfinity;
            }
            WorkGuard.Tick(n - p);
            double sum = 0;
            for (var i = p; i < n; i++)
            {
                sum += x[i] * x[i - p];
            }
            return sum / all * n / (n - p);
        }
        // The first length after which the values are more alike than after one more or one less.
        double before = Alike(1), here = Alike(2);
        var longest = Math.Min(LongestSeason, n / 3);
        for (var p = 2; p <= longest; p++)
        {
            var next = p < longest ? Alike(p + 1) : double.NegativeInfinity;
            if (here > .3 && here > before && here >= next)
            {
                return p;
            }
            (before, here) = (here, next);
        }
        return 0;
    }

    /// <summary>
    /// The length of a season that makes a difference for a list, to be proposed to somebody: the one the calendar suggests (a year of months, a week of days) before one that is only seen in the numbers; 0 when none does.
    /// </summary>
    internal int SuggestSeason(bool areDays)
    {
        var calendar = _times.Months switch { 1 => 12, 2 => 6, 3 => 4, _ => areDays && _times.Distance == 1 ? 7 : 0 };
        var plain = new Smoothing(_y, _times, 0)._deviation;
        foreach (var (m, enough) in new[] { (calendar, .85), (Found, .85) })
        {
            if (m > 1 && _y.Length >= 2 * m && new Smoothing(_y, _times, m)._deviation < enough * plain)
            {
                return m;
            }
        }
        return 0;
    }

    // ---- Answers ----

    /// <summary>What is expected at a time; between two steps in proportion.</summary>
    public CellValue At(double time)
    {
        if (_times.Steps(time) is not { } exactly || Near(exactly) is var steps && steps <= -_y.Length)
        {
            return ErrorCode.Num;
        }
        // Between two of the known times Excel goes back from the later one, by as much as it is from there to the one after it.
        var whole = steps < 0 ? Math.Ceiling(steps) : Math.Floor(steps);
        if (whole > 1e9)
        {
            return ErrorCode.Num;
        }
        var part = steps - whole;
        var v = Step((long)whole);
        return part == 0 ? v : (v * (1 - part)) + (Step((long)whole + 1) * part);

        double Step(long k)
        {
            var p = (int)((((_y.Length - 1 + k) % _season) + _season) % _season);
            return _level + (_trend * k) + _seasons[p];
        }
    }

    /// <summary>A time that is less than a thousandth of a step away from one of the list is that one.</summary>
    private static double Near(double steps) => Math.Abs(steps - Math.Round(steps)) < 0.00099 ? Math.Round(steps) : steps;

    /// <summary>How far from the expected value the real one may be, to either side, with the given certainty.</summary>
    public CellValue Range(double time, double certainty)
    {
        if (certainty is not (>= 0 and < 1) || _times.Steps(time) is not { } exactly || Near(exactly) is var steps && steps is <= -1 or 0 or > 1_000_000)
        {
            return ErrorCode.Num;
        }
        if (steps < 0)
        {
            return 0.0;
        }
        var whole = (int)Math.Floor(steps);
        // The errors of every step before add up.
        double sum = 0, before = 0;
        for (var j = 0; j <= whole; j++)
        {
            before = sum;
            sum += j == 0 ? 1 : Square(_weights.A + (j * _weights.B) + (_season > 1 && j % _season == 0 ? _weights.C : 0));
        }
        return Distributions.NormalInverse(.5 + (certainty / 2)) * _deviation * Math.Sqrt(before + ((sum - before) * (steps - whole)));

        static double Square(double v) => v * v;
    }

    /// <summary>1 to 3 the weights of level, trend and season; 4 MASE, 5 SMAPE, 6 MAE, 7 RMSE of the last part; 8 the distance of the times.</summary>
    public CellValue Stat(double which)
    {
        var tail = Tail(_y.Length, _season) is > 0 and var t ? t : _y.Length;
        var e = _errors.AsSpan(_y.Length - tail);
        double mean = 0, relative = 0;
        for (var i = 0; i < e.Length; i++)
        {
            double size = Math.Abs(e[i]), y = _y[_y.Length - tail + i], both = Math.Abs(y) + Math.Abs(y - e[i]);
            mean += size / tail;
            relative += both > 0 ? 2 * size / both / tail : 0;
        }
        switch (which)
        {
            case 1: return _weights.A;
            case 2: return _weights.B;
            // What Excel says where there is no season: the smallest number that makes a difference.
            case 3: return _season > 1 ? _weights.C : 2.220446049250313E-16;
            case 4:
                var first = _y.Length - tail is > 1 and var q ? q : _y.Length;
                double steps = 0;
                for (var i = 1; i < first; i++)
                {
                    steps += Math.Abs(_y[i] - _y[i - 1]) / (first - 1);
                }
                return steps > 0 ? mean / steps : 0.0;
            case 5: return relative;
            case 6: return mean;
            case 7: return Root(e);
            case 8: return _times.Distance;
            default: return ErrorCode.Num;
        }
    }

    /// <summary>The times of the values: all at the same distance, which may be a number of months.</summary>
    internal sealed class Timeline
    {
        private double _last;
        private bool _is1904;

        /// <summary>So many months from one to the next; 0 when it is just a number.</summary>
        public int Months { get; private set; }

        /// <summary>The distance as Excel tells it.</summary>
        public double Distance { get; private set; }

        /// <summary>Every time there is with its value, in order; no number (NaN) where it has none.</summary>
        public IReadOnlyList<(double Time, double Value)> Known { get; private set; } = [];

        /// <summary>So many values are missing in between.</summary>
        public int Gaps { get; private set; }

        /// <summary>So many values had the same time as another one.</summary>
        public int Repeats { get; private set; }

        /// <summary>The time so many steps after the last one.</summary>
        public double Later(int steps)
        {
            if (Months == 0)
            {
                // With as many digits as the times have.
                return Math.Round(_last + (steps * Distance), 9);
            }
            var (y, m, d) = DayOf(_last, _is1904)!.Value;
            var index = (y * 12) + m - 1 + (steps * Months);
            // At the end of the month, when the last one is.
            var day = d == DaysIn(y, m) && Known.All(k => DayOf(k.Time, _is1904) is var (a, b, c) && c == DaysIn(a, b)) ? 31 : d;
            return (Serial.From(index / 12, (index % 12) + 1, Math.Min(day, DaysIn(index / 12, (index % 12) + 1))) ?? _last) - (_is1904 ? Serial.Offset1904 : 0);
        }

        /// <summary>Puts the values in order, one for each time, and fills the gaps.</summary>
        public static Timeline? Of(double[] y, double[] t, bool zeros, int together, bool is1904, out double[] values, out ErrorCode wrong)
        {
            (values, wrong) = ([], ErrorCode.Num);
            if (t.Length < 2 || Array.TrueForAll(y, double.IsNaN))
            {
                wrong = ErrorCode.Div0;
                return null;
            }
            var order = Enumerable.Range(0, t.Length).OrderBy(i => t[i]).ToArray();
            List<double> times = [], sums = [];
            for (var i = 0; i < order.Length;)
            {
                var at = t[order[i]];
                var same = new List<double>();
                for (; i < order.Length && t[order[i]] == at; i++)
                {
                    if (!double.IsNaN(y[order[i]]))
                    {
                        same.Add(y[order[i]]);
                    }
                }
                times.Add(at);
                sums.Add(same.Count == 0 ? double.NaN : together switch { 2 or 3 => same.Count, 4 => same.Max(), 5 => Median(same), 6 => same.Min(), 7 => same.Sum(), _ => same.Sum() / same.Count });
            }
            if (times.Count < 2)
            {
                return null;
            }
            if (!zeros)
            {
                // Nothing at the beginning or at the end is no gap: the list is that much shorter.
                while (times.Count > 0 && double.IsNaN(sums[^1]))
                {
                    times.RemoveAt(times.Count - 1);
                    sums.RemoveAt(sums.Count - 1);
                }
                while (times.Count > 0 && double.IsNaN(sums[0]))
                {
                    times.RemoveAt(0);
                    sums.RemoveAt(0);
                }
                if (times.Count < 2)
                {
                    wrong = ErrorCode.Div0;
                    return null;
                }
            }
            var line = new Timeline { _last = times[^1], _is1904 = is1904, Months = MonthsBetween(times, is1904), Known = [.. times.Zip(sums)], Repeats = t.Length - t.Distinct().Count() };
            Func<double, double> place;
            if (line.Months > 0)
            {
                var from = MonthOf(times[0], is1904);
                place = v => (MonthOf(v, is1904) - from) / (double)line.Months;
                line.Distance = line.Months switch { 1 => 31, 3 => 90, 12 => 365, _ => Math.Round(line.Months * 30.4375) };
            }
            else
            {
                // The distance most of them have.
                var step = times.Zip(times.Skip(1), (a, b) => Math.Round(b - a, 9)).GroupBy(d => d).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).First().Key;
                if (step <= 0)
                {
                    return null;
                }
                (place, line.Distance) = (v => (v - times[0]) / step, step);
            }
            var end = Math.Round(place(times[^1]));
            // As in Excel: more than three of ten must not be missing.
            if (times.Count(v => !double.IsNaN(v)) < (.7 * (end + 1)) - 1e-9)
            {
                return null;
            }
            values = new double[(int)end + 1];
            Array.Fill(values, double.NaN);
            var known = new bool[values.Length];
            for (var i = 0; i < times.Count; i++)
            {
                double at = place(times[i]), near = Math.Round(at);
                if (Math.Abs(at - near) > .3 || known[(int)near])
                {
                    return null;
                }
                (known[(int)near], values[(int)near]) = (true, sums[i]);
            }
            line.Gaps = values.Count(double.IsNaN);
            Fill(values, zeros);
            return line;
        }

        private static double Median(List<double> list)
        {
            list.Sort();
            return (list[(list.Count - 1) / 2] + list[list.Count / 2]) / 2;
        }

        private static void Fill(double[] values, bool zeros)
        {
            for (var i = 0; i < values.Length; i++)
            {
                if (!double.IsNaN(values[i]))
                {
                    continue;
                }
                var next = i;
                while (next < values.Length && double.IsNaN(values[next]))
                {
                    next++;
                }
                for (var k = i; k < next; k++)
                {
                    values[k] = zeros ? 0 : values[i - 1] + ((values[next] - values[i - 1]) * (k - i + 1) / (next - i + 1));
                }
                i = next;
            }
        }

        private static (int Year, int Month, int Day)? DayOf(double serial, bool is1904) => serial == Math.Floor(serial) && serial + (is1904 ? Serial.Offset1904 : 0) is >= 61 and < Serial.Max and var s ? Serial.Date(s) : null;

        private static int MonthOf(double serial, bool is1904) => DayOf(serial, is1904) is var (year, month, _) ? (year * 12) + month : 0;

        private static int DaysIn(int year, int month) => DateTime.DaysInMonth(Math.Clamp(year, 1, 9999), month);

        /// <summary>How many months are between the times, when all of them stand on the same day of the month, or at its end; else 0.</summary>
        private static int MonthsBetween(List<double> times, bool is1904)
        {
            var days = new List<(int Year, int Month, int Day)>(times.Count);
            foreach (var v in times)
            {
                if (DayOf(v, is1904) is not { } d)
                {
                    return 0;
                }
                days.Add(d);
            }
            var latest = days.Max(d => d.Day);
            if (days.Exists(d => d.Day != Math.Min(latest, DaysIn(d.Year, d.Month))))
            {
                return 0;
            }
            var steps = days.Zip(days.Skip(1), (a, b) => ((b.Year - a.Year) * 12) + b.Month - a.Month).ToList();
            return steps.Contains(0) ? 0 : steps.GroupBy(s => s).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).First().Key;
        }

        /// <summary>How many steps a time is after the last one; negative before it.</summary>
        public double? Steps(double time)
        {
            if (Months == 0)
            {
                return Tidy((time - _last) / Distance);
            }
            var whole = Math.Floor(time);
            if (DayOf(_last, _is1904) is not var (y, m, d) || DayOf(whole, _is1904) is not var (year, month, day))
            {
                return null;
            }
            // Whole months, and what is left of one.
            var count = ((year - y) * 12) + month - m - (day < d ? 1 : 0);
            var index = (y * 12) + m - 1 + count;
            var then = new DateTime(index / 12, (index % 12) + 1, Math.Min(d, DaysIn(index / 12, (index % 12) + 1)));
            return Tidy((count + ((new DateTime(year, month, day) - then).TotalDays + time - whole) / 31) / Months);
        }

        private static double Tidy(double steps) => Math.Abs(steps - Math.Round(steps)) < 1e-9 ? Math.Round(steps) : steps;
    }
}
