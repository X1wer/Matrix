// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Formulas;

public static partial class FunctionTable
{
    private static void AddFinance()
    {
        const FunctionCategory F = FunctionCategory.Finance;
        const int Many = 255;

        // The value of money: rate, number of periods, payment, present value, future value, type (1: paid at the start).
        Add("PMT", "RÉSZLET", 3, 5, "nnnnn", F, (_, a) => Payment(N(a, 0), N(a, 1), N(a, 2), N(a, 3), N(a, 4)));
        Add("FV", "JBÉ", 3, 5, "nnnnn", F, (_, a) => Future(N(a, 0), N(a, 1), N(a, 2), N(a, 3), N(a, 4)));
        Add("PV", "MÉ", 3, 5, "nnnnn", F, (_, a) =>
        {
            double r = N(a, 0), n = N(a, 1), p = N(a, 2), fv = N(a, 3);
            return r == 0 ? -fv - p * n : r == -1 ? ErrorCode.Div0 : -(fv + p * (1 + r * Start(N(a, 4))) * (Math.Pow(1 + r, n) - 1) / r) / Math.Pow(1 + r, n);
        });
        Add("NPER", "PER.SZÁM", 3, 5, "nnnnn", F, (_, a) =>
        {
            double r = N(a, 0), p = N(a, 1), pv = N(a, 2), fv = N(a, 3);
            if (r == 0)
            {
                return p == 0 ? ErrorCode.Div0 : -(pv + fv) / p;
            }
            var q = p * (1 + r * Start(N(a, 4))) / r;
            return r <= -1 ? ErrorCode.Num : Math.Log((q - fv) / (pv + q)) / Math.Log(1 + r);
        });
        Add("RATE", "RÁTA", 3, 6, "nnnnnn", F, (_, a) =>
        {
            double n = N(a, 0), p = N(a, 1), pv = N(a, 2), fv = N(a, 3), type = Start(N(a, 4));
            double Value(double r) => Math.Abs(r) < 1e-12 ? pv + p * n + fv : pv * Math.Pow(1 + r, n) + p * (1 + r * type) * Growth(r, n) / r + fv;
            return N(a, 5, 0.1) <= -1 ? ErrorCode.Value : n <= 0 ? ErrorCode.Num : Root(Value, N(a, 5, 0.1)) is { } r ? r : ErrorCode.Num;
        });
        Add("IPMT", "RRÉSZLET", 4, 6, "nnnnnn", F, (_, a) => Interest(N(a, 0), N(a, 1), N(a, 2), N(a, 3), N(a, 4), Start(N(a, 5))));
        Add("PPMT", "PRÉSZLET", 4, 6, "nnnnnn", F, (_, a) => Interest(N(a, 0), N(a, 1), N(a, 2), N(a, 3), N(a, 4), Start(N(a, 5))) is { IsNumber: true } i
            ? Payment(N(a, 0), N(a, 2), N(a, 3), N(a, 4), N(a, 5)).Number - i.Number : ErrorCode.Num);
        FunctionBody Cumulative(bool interest) => (_, a) =>
        {
            double r = N(a, 0), n = N(a, 1), pv = N(a, 2), from = Math.Ceiling(N(a, 3)), to = Math.Floor(N(a, 4)), type = N(a, 5);
            if (r <= 0 || n <= 0 || pv <= 0 || N(a, 3) < 1 || N(a, 4) < N(a, 3) || N(a, 4) > n || type is not (0 or 1))
            {
                return ErrorCode.Num;
            }
            var pay = Payment(r, n, pv, 0, type).Number;
            return SumOf(from, to, k => Interest(r, k, n, pv, 0, type).Number is var i && interest ? i : pay - i);
        };
        Add("CUMIPMT", "ÖSSZES.KAMAT", 6, 6, "pppppp", F, Cumulative(true));
        Add("CUMPRINC", "ÖSSZES.TŐKERÉSZ", 6, 6, "pppppp", F, Cumulative(false));
        Add("ISPMT", "LRÉSZLETKAMAT/ISPMT", 4, 4, "nnnn", F, (_, a) => N(a, 2) == 0 ? ErrorCode.Div0 : N(a, 3) * N(a, 0) * (N(a, 1) / N(a, 2) - 1));
        Add("EFFECT", "TÉNYLEGES", 2, 2, "pp", F, Fn((r, n) => r <= 0 || n < 1 ? ErrorCode.Num : Math.Pow(1 + r / Math.Truncate(n), Math.Truncate(n)) - 1));
        Add("NOMINAL", "NÉVLEGES", 2, 2, "pp", F, Fn((r, n) => r <= 0 || n < 1 ? ErrorCode.Num : (Math.Pow(1 + r, 1 / Math.Truncate(n)) - 1) * Math.Truncate(n)));
        Add("RRI", "MR/RRI", 3, 3, "nnn", F, (_, a) => N(a, 0) <= 0 || N(a, 1) == 0 || N(a, 2) / N(a, 1) < 0 ? ErrorCode.Num : Math.Pow(N(a, 2) / N(a, 1), 1 / N(a, 0)) - 1);
        Add("PDURATION", "KAMATÉRZ.PER", 3, 3, "nnn", F, (_, a) => N(a, 0) <= 0 || N(a, 1) <= 0 || N(a, 2) <= 0 ? ErrorCode.Num : Math.Log(N(a, 2) / N(a, 1)) / Math.Log(1 + N(a, 0)));
        Add("FVSCHEDULE", "KJÉ", 2, 2, "pr", F, (e, a) =>
        {
            var l = new List<double>();
            return OnlyNumbers(e, [a[1]], l) is { } error ? error : l.Aggregate(N(a, 0), (v, r) => v * (1 + r));
        });

        Add("NPV", "NMÉ", 2, Many, "n|r", F, (e, a) =>
        {
            var l = new List<double>();
            return Numbers(e, a.Skip(1), l) is { } error ? error : N(a, 0) == -1 ? ErrorCode.Div0 : l.Select((v, i) => v / Math.Pow(1 + N(a, 0), i + 1)).Sum();
        });
        Add("IRR", "BMR", 1, 2, "rn", F, (e, a) =>
        {
            var l = new List<double>();
            if (Numbers(e, [a[0]], l) is { } error)
            {
                return error;
            }
            if (N(a, 1, 0.1) <= -1)
            {
                return ErrorCode.Value;
            }
            if (!l.Exists(v => v > 0) || !l.Exists(v => v < 0))
            {
                return ErrorCode.Num;
            }
            return Root(r => l.Select((v, i) => v / Math.Pow(1 + r, i)).Sum(), N(a, 1, 0.1)) is { } root ? root : ErrorCode.Num;
        });
        Add("MIRR", "MEGTÉRÜLÉS", 3, 3, "rnn", F, (e, a) =>
        {
            var l = new List<double>();
            if (Numbers(e, [a[0]], l) is { } error)
            {
                return error;
            }
            double n = l.Count, finance = N(a, 1), reinvest = N(a, 2);
            var spent = l.Select((v, i) => v < 0 ? v / Math.Pow(1 + finance, i) : 0).Sum();
            var earned = l.Select((v, i) => v > 0 ? v * Math.Pow(1 + reinvest, n - 1 - i) : 0).Sum();
            return spent == 0 || double.IsInfinity(spent) || reinvest == -1 || n == 1 ? ErrorCode.Div0 : Math.Pow(earned / -spent, 1 / (n - 1)) - 1;
        });
        Add("XNPV", "XNJÉ", 3, 3, "paa", F, (e, a) =>
        {
            List<double> v = [], d = [];
            if (Pairs(e, a[1], a[2], v, d) is { } error)
            {
                return error;
            }
            return v.Count == 0 || N(a, 0) <= 0 || d.Exists(x => x < d[0]) ? ErrorCode.Num : v.Select((x, i) => x / Math.Pow(1 + N(a, 0), (Math.Floor(d[i]) - Math.Floor(d[0])) / 365)).Sum();
        });
        Add("XIRR", "XBMR", 2, 3, "aap", F, (e, a) =>
        {
            List<double> v = [], d = [];
            if (Pairs(e, a[0], a[1], v, d) is { } error)
            {
                return error;
            }
            if (!v.Exists(x => x > 0) || !v.Exists(x => x < 0) || d.Exists(x => x < d[0]) || N(a, 2, 0.1) <= -1)
            {
                return ErrorCode.Num;
            }
            return Root(r => v.Select((x, i) => x / Math.Pow(1 + r, (Math.Floor(d[i]) - Math.Floor(d[0])) / 365)).Sum(), N(a, 2, 0.1)) is { } root ? root : ErrorCode.Num;
        });

        // ---- Depreciation ----
        Add("SLN", "LCSA", 3, 3, "nnn", F, (_, a) => N(a, 2) == 0 ? ErrorCode.Div0 : (N(a, 0) - N(a, 1)) / N(a, 2));
        Add("SYD", "ÉSZÖ", 4, 4, "nnnn", F, (_, a) => N(a, 2) <= 0 || N(a, 3) <= 0 || N(a, 3) > N(a, 2) ? ErrorCode.Num : (N(a, 0) - N(a, 1)) * (N(a, 2) - N(a, 3) + 1) * 2 / (N(a, 2) * (N(a, 2) + 1)));
        Add("DB", "KCS2", 4, 5, "nnnnn", F, (_, a) =>
        {
            double cost = N(a, 0), salvage = N(a, 1), life = N(a, 2), period = N(a, 3), months = Math.Truncate(N(a, 4, 12));
            if (cost < 0 || salvage < 0 || life <= 0 || period <= 0 || months is < 1 or > 12 || period > life + (months < 12 ? 1 : 0) || period > MostTerms)
            {
                return ErrorCode.Num;
            }
            if (cost == 0)
            {
                return 0;
            }
            var rate = Math.Round(1 - Math.Pow(salvage / cost, 1 / life), 3, MidpointRounding.AwayFromZero);
            double total = 0, d = 0;
            for (var k = 1; k <= Math.Max(1, Math.Truncate(period)); k++)
            {
                WorkGuard.Tick();
                d = k == 1 ? cost * rate * months / 12 : k > life ? (cost - total) * rate * (12 - months) / 12 : (cost - total) * rate;
                total += d;
            }
            return d;
        });
        Add("DDB", "KCSA", 4, 5, "nnnnn", F, (_, a) =>
        {
            double cost = N(a, 0), salvage = N(a, 1), life = N(a, 2), period = N(a, 3), factor = N(a, 4, 2);
            return cost < 0 || salvage < 0 || life <= 0 || period <= 0 || period > life || factor <= 0 ? ErrorCode.Num : Declining(cost, salvage, life, period, factor);
        });
        Add("VDB", "ÉCSRI", 5, 7, "nnnnnnb", F, (_, a) =>
        {
            double cost = N(a, 0), salvage = N(a, 1), life = N(a, 2), from = N(a, 3), to = N(a, 4), factor = N(a, 5, 2);
            if (cost < 0 || salvage < 0 || life <= 0 || from < 0 || to < from || to > life || factor <= 0 || to > MostTerms)
            {
                return ErrorCode.Num;
            }
            double value = cost, at = 0, sum = 0;
            if (B(a, 6, false))
            {
                // Never straight: of every year the part that lies between the two dates.
                for (; at < to; at++)
                {
                    WorkGuard.Tick();
                    var d = Math.Min(value * factor / life, Math.Max(0, value - salvage));
                    sum += d * Math.Max(0, Math.Min(to, at + 1) - Math.Max(from, at));
                    value -= d;
                }
                return sum;
            }
            foreach (var end in new[] { from, to })
            {
                // Otherwise the years are counted anew from the first of the two dates on, and written off evenly as soon as that is more.
                for (sum = 0; at < end; at++)
                {
                    WorkGuard.Tick();
                    double d = value * factor / life, even = Math.Max(0, value - salvage) / (life - at);
                    d = even > d && (salvage == 0 || at != from) ? even : Math.Min(Math.Max(d, even), Math.Max(0, value - salvage));
                    d *= Math.Min(1, end - at);
                    sum += d;
                    value -= d;
                }
                at = end;
            }
            return sum;
        });
        Add("DOLLARDE", "FORINT.DEC", 2, 2, "pp", F, Fn((x, f) => f < 0 ? ErrorCode.Num : Math.Truncate(f) == 0 ? ErrorCode.Div0
            : Math.Truncate(x) + Clean((x - Math.Truncate(x)) * Math.Pow(10, Math.Ceiling(Math.Log10(Math.Truncate(f))))) / Math.Truncate(f)));
        Add("DOLLARFR", "FORINT.TÖRT", 2, 2, "pp", F, Fn((x, f) => f < 0 ? ErrorCode.Num : Math.Truncate(f) == 0 ? ErrorCode.Div0
            : Math.Truncate(x) + Clean((x - Math.Truncate(x)) * Math.Truncate(f)) / Math.Pow(10, Math.Ceiling(Math.Log10(Math.Truncate(f))))));
    }

    private static double Start(double type) => type != 0 ? 1 : 0;

    private static CellValue Payment(double r, double n, double pv, double fv, double type)
    {
        if (n == 0)
        {
            return ErrorCode.Num;
        }
        if (r == 0)
        {
            return -(pv + fv) / n;
        }
        var due = r / (1 + (r * Start(type)));
        // With a rate above zero from the end back: what has grown can be too large for any number.
        return r > 0 ? ((pv + (fv * Math.Pow(1 + r, -n))) * due) / Growth(r, -n) : -((pv * Math.Pow(1 + r, n)) + fv) * due / Growth(r, n);
    }

    private static CellValue Future(double r, double n, double p, double pv, double type) =>
        r == 0 ? -(pv + p * n) : -(pv * Math.Pow(1 + r, n) + p * (1 + r * Start(type)) * (Math.Pow(1 + r, n) - 1) / r);

    /// <summary>(1 + r)^n - 1, exact as well when it is next to nothing.</summary>
    private static double Growth(double r, double n)
    {
        if (r <= -1)
        {
            return Math.Pow(1 + r, n) - 1;
        }
        var x = n * Log1(r);
        if (Math.Abs(x) > 0.5)
        {
            return Math.Pow(1 + r, n) - 1;
        }
        var u = Math.Exp(x);
        return u == 1 ? x : (u - 1) * x / Math.Log(u);
    }

    /// <summary>The logarithm of 1 + x, exact as well when x is next to nothing.</summary>
    private static double Log1(double x)
    {
        var u = 1 + x;
        return u == 1 ? x : Math.Abs(x) > 0.5 ? Math.Log(u) : Math.Log(u) * x / (u - 1);
    }

    private static CellValue Interest(double r, double k, double n, double pv, double fv, double type)
    {
        if (k < 1 || k >= n + 1)
        {
            return ErrorCode.Num;
        }
        if (type == 1 && k == 1)
        {
            return 0;
        }
        if (r == 0)
        {
            return 0;
        }
        // What is still owed after k - 1 payments, put so that nothing large is taken from something as large.
        double owed;
        if (r > 0)
        {
            var all = Growth(r, -n);
            owed = ((-pv * Growth(r, k - 1 - n)) + (fv * Math.Pow(1 + r, k - 1 - n) * Growth(r, 1 - k))) / all;
        }
        else
        {
            owed = ((-pv * Math.Pow(1 + r, k - 1) * Growth(r, n - k + 1)) + (fv * Growth(r, k - 1))) / Growth(r, n);
        }
        return owed * r / (type != 0 ? 1 + r : 1);
    }

    private static double Declining(double cost, double salvage, double life, double period, double factor)
    {
        var rate = Math.Min(1, factor / life);
        double before = rate == 1 ? period <= 1 ? cost : 0 : cost * Math.Pow(1 - rate, period - 1), after = rate == 1 ? 0 : cost * Math.Pow(1 - rate, period);
        // In a period before the first one is over as much goes as in the whole of it.
        (before, after) = period < 1 ? (cost, cost * (1 - rate)) : (before, after);
        return Math.Max(0, before - Math.Max(after, salvage));
    }

    /// <summary>
    /// Where the function is zero: Newton's steps from the guess. When they lead nowhere, or far away, the change of sign nearest to the guess is looked for, and a gain
    /// is preferred to a loss, as in Excel. It always comes to an end; null when there is none between -99% and a thousandfold.
    /// </summary>
    private static double? Root(Func<double, double> f, double guess)
    {
        double? far = null;
        double Away(double rate) => Math.Abs(Math.Log((1 + rate) / (1 + guess))) + (rate < 0 ? 2 : 0);
        var x = guess;
        for (var i = 0; i < 100; i++)
        {
            WorkGuard.Tick(16);
            var y = f(x);
            var h = Math.Max(1e-7, Math.Abs(x) * 1e-7);
            var slope = (f(x + h) - f(x - h)) / (2 * h);
            var next = x - (y / slope);
            if (!double.IsFinite(next) || next <= -1 || next > 1e9)
            {
                break;
            }
            if (Math.Abs(next - x) < 1e-13 * Math.Max(1, Math.Abs(next)))
            {
                if (Math.Abs(Math.Log((1 + next) / (1 + guess))) < 0.5)
                {
                    return next;
                }
                far = next;
                break;
            }
            x = next;
        }
        (double From, double To)? best = null;
        var (at, last) = (double.NaN, double.NaN);
        for (var r = -0.99; r < 1000; r = r < 1 ? r + 0.01 : r * 1.1)
        {
            WorkGuard.Tick(8);
            var y = f(r);
            if (double.IsFinite(y) && double.IsFinite(last) && Math.Sign(y) * Math.Sign(last) < 0 && (best is not { } b || Away((at + r) / 2) < Away((b.From + b.To) / 2)))
            {
                best = (at, r);
            }
            if (y != 0)
            {
                (at, last) = (r, y);
            }
        }
        if (best is not { } found || far is { } known && Away(known) <= Away((found.From + found.To) / 2))
        {
            return far;
        }
        var (low, high) = found;
        var below = Math.Sign(f(low));
        for (var i = 0; i < 200 && high - low > 1e-15 * Math.Max(1, high); i++)
        {
            var middle = (low + high) / 2;
            (low, high) = Math.Sign(f(middle)) == below ? (middle, high) : (low, middle);
        }
        return (low + high) / 2;
    }

    // ---- Database functions: a table with a header, and conditions laid out under the same headers ----

    private static void AddDatabase()
    {
        Db("DSUM", "AB.SZUM", l => Sum(l));
        Db("DAVERAGE", "AB.ÁTLAG", l => l.Count == 0 ? ErrorCode.Div0 : Mean(l));
        Db("DCOUNT", "AB.DARAB", l => l.Count);
        Db("DMAX", "AB.MAX", l => l.Count == 0 ? 0 : l.Max());
        Db("DMIN", "AB.MIN", l => l.Count == 0 ? 0 : l.Min());
        Db("DPRODUCT", "AB.SZORZAT", l => l.Count == 0 ? 0 : l.Aggregate(1.0, (p, x) => p * x));
        Db("DSTDEV", "AB.SZÓRÁS", l => l.Count < 2 ? ErrorCode.Div0 : Math.Sqrt(SumSquares(l, Mean(l)) / (l.Count - 1)));
        Db("DSTDEVP", "AB.SZÓRÁS2", l => l.Count < 1 ? ErrorCode.Div0 : Math.Sqrt(SumSquares(l, Mean(l)) / l.Count));
        Db("DVAR", "AB.VAR", l => l.Count < 2 ? ErrorCode.Div0 : SumSquares(l, Mean(l)) / (l.Count - 1));
        Db("DVARP", "AB.VAR2", l => l.Count < 1 ? ErrorCode.Div0 : SumSquares(l, Mean(l)) / l.Count);
        Add("DCOUNTA", "AB.DARAB2", 3, 3, "ava", FunctionCategory.Database, (e, a) => Records(e, a) is var (values, error) && error is { } x ? x : (double)values.Count(v => !v.IsEmpty));
        Add("DGET", "AB.MEZŐ", 3, 3, "ava", FunctionCategory.Database, (e, a) => Records(e, a) is var (values, error) && error is { } x ? x : values.Count == 0 ? ErrorCode.Value : values.Count > 1 ? ErrorCode.Num : Filled(values[0]));

        static void Db(string name, string hungarian, Func<List<double>, CellValue> f) => Add(name, hungarian, 3, 3, "ava", FunctionCategory.Database, (e, a) =>
        {
            var (values, error) = Records(e, a);
            return error ?? FirstError(values) ?? f([.. values.Where(v => v.IsNumber).Select(v => v.Number)]);
        });
    }

    private static (List<CellValue> Values, CellValue? Error) Records(Eval e, Val[] a)
    {
        var data = e.ToArray(a[0]);
        var conditions = e.ToArray(a[2]);
        int Column(CellValue name) => Array.FindIndex([.. Enumerable.Range(0, data.Cols).Select(c => data[0, c])], h => e.CompareText(e.ToText(h).Text, e.ToText(name).Text) == 0);
        var field = a[1].Single;
        var col = field.IsNumber ? (int)field.Number - 1 : field.IsEmpty ? 0 : Column(field);
        if (col < 0 || col >= data.Cols)
        {
            return ([], ErrorCode.Value);
        }
        // Conditions in one row must all be met, any of the rows is enough.
        var rows = new List<List<(int Col, Criterion Criterion)>>();
        for (var r = 1; r < conditions.Rows; r++)
        {
            var row = new List<(int, Criterion)>();
            for (var c = 0; c < conditions.Cols; c++)
            {
                var v = conditions[r, c];
                if (v.IsEmpty)
                {
                    continue;
                }
                var at = Column(conditions[0, c]);
                if (at < 0)
                {
                    return ([], ErrorCode.Value);
                }
                // Here a text means "begins with".
                row.Add((at, new Criterion(e, v.IsText && v.Text.Length > 0 && v.Text[0] is not ('=' or '<' or '>') && !e.ToNumber(v).IsNumber ? v.Text + "*" : v)));
            }
            rows.Add(row);
        }
        var result = new List<CellValue>();
        for (var r = 1; r < data.Rows; r++)
        {
            if (rows.Exists(x => x.TrueForAll(t => t.Criterion.Matches(data[r, t.Col]))))
            {
                result.Add(data[r, col]);
            }
        }
        return (result, null);
    }
}
