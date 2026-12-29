// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Model;
using static Matrix.Sheets.Formulas.Distributions;

namespace Matrix.Sheets.Formulas;

public static partial class FunctionTable
{
    private static double Mean(List<double> l) => Sum(l) / l.Count;

    private static void AddStatistics()
    {
        const FunctionCategory C = FunctionCategory.Statistics;
        const int Many = 255;

        Add("AVERAGE", "ÁTLAG", 1, Many, "r", C, Stat(l => Mean(l), ErrorCode.Div0));
        Add("AVERAGEA", "ÁTLAGA", 1, Many, "r", C, (e, a) =>
        {
            var list = new List<double>();
            if (Numbers(e, a, list, true) is { } error)
            {
                return error;
            }
            // The only one of its kind that counts the texts of a list that was worked out, too.
            var count = list.Count + a.Where(x => x.Ref is null && (!x.IsSingle || x.IsListed)).Sum(x => e.Values(x).Count(v => v.IsText));
            return count == 0 ? ErrorCode.Div0 : Sum(list) / count;
        });
        Add("AVERAGEIF", "ÁTLAGHA", 2, 3, "rar", C, (e, a) => PerCriterion(e, a, 1, c => PickIfs(e, Has(a, 2) ? a[2] : a[0], [a[0], c], 0, l => l.Count == 0 ? ErrorCode.Div0 : Mean(l))));
        Add("AVERAGEIFS", "ÁTLAGHATÖBB", 3, Many, "r|ra", C, (e, a) => a.Length % 2 == 0 ? ErrorCode.Value : PerCriteria(e, a, 1, b => PickIfs(e, b[0], b, 1, l => l.Count == 0 ? ErrorCode.Div0 : Mean(l))));
        Add("MAXIFS", "MAXHA", 3, Many, "r|ra", C, (e, a) => a.Length % 2 == 0 ? ErrorCode.Value : PerCriteria(e, a, 1, b => PickIfs(e, b[0], b, 1, l => l.Count == 0 ? 0 : l.Max())));
        Add("MINIFS", "MINHA", 3, Many, "r|ra", C, (e, a) => a.Length % 2 == 0 ? ErrorCode.Value : PerCriteria(e, a, 1, b => PickIfs(e, b[0], b, 1, l => l.Count == 0 ? 0 : l.Min())));
        Add("COUNT", "DARAB", 1, Many, "r", C, (e, a) => (double)a.Sum(x => x.IsSingle && !x.IsListed ? e.ToNumber(x.Single).IsNumber ? 1 : 0 : e.Values(x).Count(v => v.IsNumber)));
        // An empty item of a list that was worked out counts, though an empty cell does not: COUNTA(VSTACK(A1:A9)) is always 9.
        Add("COUNTA", "DARAB2", 1, Many, "r", C, (e, a) => (double)a.Sum(x => x.Ref is { } cells ? e.Cells(cells).Count(v => !v.IsEmpty) : x.Array is { } list ? list.Data.Length : 1));
        Add("COUNTBLANK", "DARABÜRES", 1, 1, "r", C, (e, a) => a[0].Ref is not { IsSimple: true } r ? ErrorCode.Value : r.Area.Count - (double)e.Cells(r).Count(v => !(v.IsText && v.Text.Length == 0)));
        Add("COUNTIF", "DARABTELI", 2, 2, "ra", C, (e, a) => PerCriterion(e, a, 1, c =>
        {
            if (a[0].Ref is not { } r)
            {
                return ErrorCode.Value;
            }
            var criterion = new Criterion(e, e.One(c));
            double met = 0, filled = 0;
            foreach (var v in e.Cells(r))
            {
                filled++;
                met += criterion.Matches(v) ? 1 : 0;
            }
            return met + (criterion.MatchesEmpty ? r.Areas.Sum(x => (double)x.Area.Count) - filled : 0);
        }));
        Add("COUNTIFS", "DARABHATÖBB", 2, Many, "|ra", C, (e, a) => a.Length % 2 == 1 ? ErrorCode.Value : PerCriteria(e, a, 0, b =>
        {
            double n = 0;
            return Filtered(e, null, b, 0, _ => n++, rest => n += rest) ?? n;
        }));

        Add("MAX", "MAX", 1, Many, "r", C, Stat(l => l.Count == 0 ? 0 : l.Max()));
        Add("MIN", "MIN", 1, Many, "r", C, Stat(l => l.Count == 0 ? 0 : l.Min()));
        Add("MAXA", "MAXA", 1, Many, "r", C, Stat(l => l.Count == 0 ? 0 : l.Max(), null, true));
        Add("MINA", "MIN2", 1, Many, "r", C, Stat(l => l.Count == 0 ? 0 : l.Min(), null, true));
        Add("MEDIAN", "MEDIÁN", 1, Many, "r", C, Stat(l => Percentile(l, 0.5, true), ErrorCode.Num));
        // What is typed right into it is a list of one: a text or TRUE does not count.
        var mode = Stat(Mode, ErrorCode.NA);
        Both("MODE", "MÓDUSZ", "MODE.SNGL", "MÓDUSZ.EGY", 1, Many, "r", (e, a) => mode(e, [.. a.Select(Listed)]));
        Add("MODE.MULT", "MÓDUSZ.TÖBB", 1, Many, "r", C, (e, a) =>
        {
            var l = new List<double>();
            if (Numbers(e, a.Select(Listed), l) is { } error)
            {
                return error;
            }
            var groups = l.GroupBy(x => x).Select(g => (g.Key, Count: g.Count())).ToList();
            var most = groups.Count == 0 ? 0 : groups.Max(g => g.Count);
            return most < 2 ? ErrorCode.NA : ArrayVal.Column([.. groups.Where(g => g.Count == most).Select(g => (CellValue)g.Key)]);
        }, array: true);
        Add("LARGE", "NAGY", 2, 2, "rn", C, (e, a) => Ranked(e, a, (l, k) => Nth(l, k, true)));
        Add("SMALL", "KICSI", 2, 2, "rn", C, (e, a) => Ranked(e, a, (l, k) => Nth(l, k, false)));
        Both("PERCENTILE", "PERCENTILIS", "PERCENTILE.INC", "PERCENTILIS.TARTALMAZ", 2, 2, "rn", (e, a) => Ranked(e, a, (l, k) => Percentile(l, k, true)));
        Add("PERCENTILE.EXC", "PERCENTILIS.KIZÁR", 2, 2, "rn", C, (e, a) => Ranked(e, a, (l, k) => Percentile(l, k, false)));
        Both("QUARTILE", "KVARTILIS", "QUARTILE.INC", "KVARTILIS.TARTALMAZ", 2, 2, "rn", (e, a) => Ranked(e, a, (l, k) => Percentile(l, Math.Truncate(k) / 4, true)));
        Add("QUARTILE.EXC", "KVARTILIS.KIZÁR", 2, 2, "rn", C, (e, a) => Ranked(e, a, (l, k) => Percentile(l, Math.Truncate(k) / 4, false)));
        Both("PERCENTRANK", "SZÁZALÉKRANG", "PERCENTRANK.INC", "SZÁZALÉKRANG.TARTALMAZ", 2, 3, "rnn", (e, a) => Ranked(e, a, (l, x) => PercentRank(l, x, I(a, 2, 3), true)));
        Add("PERCENTRANK.EXC", "SZÁZALÉKRANG.KIZÁR", 2, 3, "rnn", C, (e, a) => Ranked(e, a, (l, x) => PercentRank(l, x, I(a, 2, 3), false)));
        Both("RANK", "SORSZÁM", "RANK.EQ", "RANG.EGY", 2, 3, "nrn", (e, a) => Rank(e, a, false));
        Add("RANK.AVG", "RANG.ÁTL", 2, 3, "nrn", C, (e, a) => Rank(e, a, true));
        Add("FREQUENCY", "GYAKORISÁG", 2, 2, "rr", C, (e, a) =>
        {
            List<double> data = [], bins = [];
            if ((Numbers(e, [a[0]], data) ?? Numbers(e, [a[1]], bins)) is { } error)
            {
                return error;
            }
            var sorted = bins.Order().ToList();
            var counts = new double[sorted.Count + 1];
            foreach (var x in data)
            {
                var i = sorted.FindIndex(b => x <= b);
                counts[i < 0 ? sorted.Count : i]++;
            }
            var given = new List<CellValue>();
            var used = new HashSet<int>();
            foreach (var b in bins)
            {
                var i = sorted.IndexOf(b);
                given.Add(used.Add(i) ? counts[i] : 0.0);
            }
            given.Add(counts[^1]);
            return ArrayVal.Column(given);
        }, array: true);

        Both("STDEV", "SZÓRÁS", "STDEV.S", "SZÓR.M", 1, Many, "r", Stat(l => l.Count < 2 ? ErrorCode.Div0 : Math.Sqrt(SumSquares(l, Mean(l)) / (l.Count - 1))));
        Both("STDEVP", "SZÓRÁSP", "STDEV.P", "SZÓR.S", 1, Many, "r", Stat(l => Math.Sqrt(SumSquares(l, Mean(l)) / l.Count), ErrorCode.Div0));
        Both("VAR", "VAR", "VAR.S", "VAR.M", 1, Many, "r", Stat(l => l.Count < 2 ? ErrorCode.Div0 : SumSquares(l, Mean(l)) / (l.Count - 1)));
        Both("VARP", "VARP", "VAR.P", "VAR.S", 1, Many, "r", Stat(l => SumSquares(l, Mean(l)) / l.Count, ErrorCode.Div0));
        Add("STDEVA", "SZÓRÁSA", 1, Many, "r", C, Stat(l => l.Count < 2 ? ErrorCode.Div0 : Math.Sqrt(SumSquares(l, Mean(l)) / (l.Count - 1)), null, true));
        Add("STDEVPA", "SZÓRÁSPA", 1, Many, "r", C, Stat(l => Math.Sqrt(SumSquares(l, Mean(l)) / l.Count), ErrorCode.Div0, true));
        Add("VARA", "VARA", 1, Many, "r", C, Stat(l => l.Count < 2 ? ErrorCode.Div0 : SumSquares(l, Mean(l)) / (l.Count - 1), null, true));
        Add("VARPA", "VARPA", 1, Many, "r", C, Stat(l => SumSquares(l, Mean(l)) / l.Count, ErrorCode.Div0, true));
        Add("AVEDEV", "ÁTL.ELTÉRÉS", 1, Many, "r", C, Stat(l => Mean(l) is var m ? Sum(l.Select(x => Math.Abs(x - m))) / l.Count : 0, ErrorCode.Num));
        Add("DEVSQ", "SQ", 1, Many, "r", C, Stat(l => SumSquares(l, Mean(l)), ErrorCode.Num));
        Add("GEOMEAN", "MÉRTANI.KÖZÉP", 1, Many, "r", C, Stat(l => l.Exists(x => x <= 0) ? ErrorCode.Num : Math.Exp(Sum(l.Select(x => Math.Log(x))) / l.Count), ErrorCode.Num));
        Add("HARMEAN", "HARM.KÖZÉP", 1, Many, "r", C, Stat(l => l.Exists(x => x <= 0) ? ErrorCode.Num : l.Count / Sum(l.Select(x => 1 / x)), ErrorCode.NA));
        Add("TRIMMEAN", "RÉSZÁTLAG", 2, 2, "rn", C, (e, a) => Ranked(e, a, (l, p) =>
        {
            if (p is < 0 or >= 1)
            {
                return ErrorCode.Num;
            }
            var cut = (int)Math.Floor(l.Count * p / 2);
            return Mean([.. l.Order().Skip(cut).Take(l.Count - 2 * cut)]);
        }));
        Add("SKEW", "FERDESÉG", 1, Many, "r", C, Stat(l =>
        {
            double n = l.Count;
            if (n < 3)
            {
                return ErrorCode.Div0;
            }
            var m = Mean(l);
            var s = Math.Sqrt(SumSquares(l, m) / (n - 1));
            return s == 0 ? ErrorCode.Div0 : n / ((n - 1) * (n - 2)) * Sum(l.Select(x => Math.Pow((x - m) / s, 3)));
        }));
        Add("SKEW.P", "FERDESÉG.P", 1, Many, "r", C, Stat(l =>
        {
            if (l.Count < 3)
            {
                return ErrorCode.Div0;
            }
            var m = Mean(l);
            var s = Math.Sqrt(SumSquares(l, m) / l.Count);
            return s == 0 ? ErrorCode.Div0 : Sum(l.Select(x => Math.Pow((x - m) / s, 3))) / l.Count;
        }));
        Add("KURT", "CSÚCSOSSÁG", 1, Many, "r", C, Stat(l =>
        {
            double n = l.Count;
            if (n < 4)
            {
                return ErrorCode.Div0;
            }
            var m = Mean(l);
            var s = Math.Sqrt(SumSquares(l, m) / (n - 1));
            return s == 0 ? ErrorCode.Div0 : n * (n + 1) / ((n - 1) * (n - 2) * (n - 3)) * Sum(l.Select(x => Math.Pow((x - m) / s, 4))) - 3 * (n - 1) * (n - 1) / ((n - 2) * (n - 3));
        }));
        Add("STANDARDIZE", "NORMALIZÁLÁS", 3, 3, "nnn", C, (_, a) => N(a, 2) <= 0 ? ErrorCode.Num : (N(a, 0) - N(a, 1)) / N(a, 2));
        Add("PERMUT", "VARIÁCIÓK", 2, 2, "nn", C, Fn((n, k) => n < 0 || k < 0 || k > n ? ErrorCode.Num : Enumerable.Range(0, (int)Math.Min(1000, k)).Aggregate(1.0, (p, i) => p * (Math.Truncate(n) - i))));
        Add("PERMUTATIONA", "VARIÁCIÓK.ISM", 2, 2, "nn", C, Fn((n, k) => n < 0 || k < 0 ? ErrorCode.Num : Math.Pow(Math.Truncate(n), Math.Truncate(k))));

        // ---- Two series ----
        Add("CORREL", "KORREL", 2, 2, "aa", C, Pair(Correlation));
        Add("PEARSON", "PEARSON", 2, 2, "aa", C, Pair(Correlation));
        Add("RSQ", "RNÉGYZET", 2, 2, "aa", C, Pair((y, x) => Correlation(x, y) is { IsNumber: true } r ? r.Number * r.Number : ErrorCode.Div0));
        Both("COVAR", "KOVAR", "COVARIANCE.P", "KOVARIANCIA.S", 2, 2, "aa", Pair((x, y) => Cross(x, y) / x.Count));
        Add("COVARIANCE.S", "KOVARIANCIA.M", 2, 2, "aa", C, Pair((x, y) => x.Count < 2 ? ErrorCode.Div0 : Cross(x, y) / (x.Count - 1)));
        Add("SLOPE", "MEREDEKSÉG", 2, 2, "aa", C, Pair((y, x) => Slope(x, y)));
        Add("INTERCEPT", "METSZ", 2, 2, "aa", C, Pair((y, x) => Slope(x, y) is { IsNumber: true } b ? Mean(y) - b.Number * Mean(x) : ErrorCode.Div0));
        Add("STEYX", "STHIBAYX", 2, 2, "aa", C, Pair((y, x) => x.Count < 3 || SumSquares(x, Mean(x)) is 0 ? ErrorCode.Div0
            : Math.Sqrt(Math.Max(0, SumSquares(y, Mean(y)) - Cross(x, y) * Cross(x, y) / SumSquares(x, Mean(x))) / (x.Count - 2))));
        Both("FORECAST", "ELŐREJELZÉS", "FORECAST.LINEAR", "FORECAST.LINEAR/ELŐREJELZÉS.LINEÁRIS", 3, 3, "naa", (e, a) =>
        {
            List<double> x = [], y = [];
            return Pairs(e, a[1], a[2], y, x) is { } error ? error : x.Count == 0 ? ErrorCode.Div0 : Slope(x, y) is { IsNumber: true } b ? Mean(y) + b.Number * (N(a, 0) - Mean(x)) : ErrorCode.Div0;
        });
        Add("LINEST", "LIN.ILL", 1, 4, "aabb", C, (e, a) => Regression(e, a, false), array: true);
        Add("LOGEST", "LOG.ILL", 1, 4, "aabb", C, (e, a) => Regression(e, a, true), array: true);
        Add("TREND", "TREND", 1, 4, "aaab", C, (e, a) => Trend(e, a, false), array: true);
        Add("GROWTH", "NÖV", 1, 4, "aaab", C, (e, a) => Trend(e, a, true), array: true);
        Add("PROB", "VALÓSZÍNŰSÉG", 3, 4, "aann", C, (e, a) =>
        {
            List<double> x = [], p = [];
            if (Pairs(e, a[0], a[1], x, p) is { } error)
            {
                return error;
            }
            var (low, high) = (N(a, 2), N(a, 3, N(a, 2)));
            return p.Exists(v => v is <= 0 or > 1) || Math.Abs(Sum(p) - 1) > 1e-9 ? ErrorCode.Num : Sum(x.Zip(p).Where(v => v.First >= low && v.First <= high).Select(v => v.Second));
        });

        // ---- Distributions ----
        Both("NORMDIST", "NORM.ELOSZL", "NORM.DIST", "NORM.ELOSZLÁS", 4, 4, "nnnb", (_, a) => N(a, 2) <= 0 ? ErrorCode.Num
            : (N(a, 0) - N(a, 1)) / N(a, 2) is var z && B(a, 3, false) ? Normal(z) : NormalDensity(z) / N(a, 2));
        Both("NORMINV", "INVERZ.NORM", "NORM.INV", "NORM.INVERZ", 3, 3, "nnn", (_, a) => N(a, 2) <= 0 ? ErrorCode.Num : N(a, 1) + N(a, 2) * NormalInverse(N(a, 0)));
        Add("NORMSDIST", "STNORMELOSZL", 1, 1, "n", C, Fn(Normal));
        Add("NORM.S.DIST", "NORM.S.ELOSZLÁS", 2, 2, "nb", C, (_, a) => B(a, 1, false) ? Normal(N(a, 0)) : NormalDensity(N(a, 0)));
        Both("NORMSINV", "INVERZ.STNORM", "NORM.S.INV", "NORM.S.INVERZ", 1, 1, "n", Fn(NormalInverse));
        Add("PHI", "FI", 1, 1, "n", C, Fn(NormalDensity));
        Add("GAUSS", "GAUSS", 1, 1, "n", C, Fn(z => Normal(z) - 0.5));
        Both("LOGNORMDIST", "LOG.ELOSZLÁS", null, null, 3, 3, "nnn", (_, a) => N(a, 0) <= 0 || N(a, 2) <= 0 ? ErrorCode.Num : Normal((Math.Log(N(a, 0)) - N(a, 1)) / N(a, 2)));
        Add("LOGNORM.DIST", "LOGNORM.ELOSZLÁS", 4, 4, "nnnb", C, (_, a) => N(a, 0) <= 0 || N(a, 2) <= 0 ? ErrorCode.Num
            : (Math.Log(N(a, 0)) - N(a, 1)) / N(a, 2) is var z && B(a, 3, false) ? Normal(z) : NormalDensity(z) / (N(a, 0) * N(a, 2)));
        Both("LOGINV", "INVERZ.LOG.ELOSZLÁS", "LOGNORM.INV", "LOGNORM.INVERZ", 3, 3, "nnn", (_, a) => N(a, 2) <= 0 ? ErrorCode.Num : Math.Exp(N(a, 1) + N(a, 2) * NormalInverse(N(a, 0))));

        Both("BINOMDIST", "BINOM.ELOSZLÁS", "BINOM.DIST", "BINOM.ELOSZL", 4, 4, "nnnb", (_, a) =>
        {
            double k = Math.Truncate(N(a, 0)), n = Math.Truncate(N(a, 1)), p = N(a, 2);
            return k < 0 || k > n || p is < 0 or > 1 ? ErrorCode.Num : B(a, 3, false) ? SumOf(0, k, i => Binomial(i, n, p)) : Binomial(k, n, p);
        });
        Add("BINOM.DIST.RANGE", "BINOM.ELOSZL.TART", 3, 4, "nnnn", C, (_, a) =>
        {
            double n = Math.Truncate(N(a, 0)), p = N(a, 1), from = Math.Truncate(N(a, 2)), to = Math.Truncate(N(a, 3, from));
            return n < 0 || p is < 0 or > 1 || from < 0 || from > n || to < from || to > n ? ErrorCode.Num : SumOf(from, to, i => Binomial(i, n, p));
        });
        Both("CRITBINOM", "KRITBINOM", "BINOM.INV", "BINOM.INVERZ", 3, 3, "nnn", (_, a) =>
        {
            double n = Math.Truncate(N(a, 0)), p = N(a, 1), alpha = N(a, 2), sum = 0;
            if (n < 0 || p is <= 0 or >= 1 || alpha is <= 0 or >= 1)
            {
                return ErrorCode.Num;
            }
            if (n > MostTerms)
            {
                return ErrorCode.Num;
            }
            for (var k = 0; k <= n; k++)
            {
                WorkGuard.Tick(32);
                sum += Binomial(k, n, p);
                if (sum >= alpha)
                {
                    return k;
                }
            }
            return n;
        });
        Add("NEGBINOMDIST", "NEGBINOM.ELOSZL", 3, 3, "nnn", C, (_, a) => N(a, 0) < 0 || N(a, 1) < 1 || N(a, 2) is <= 0 or >= 1 ? ErrorCode.Num
            : Math.Exp(LnCombinations(Math.Truncate(N(a, 0)) + Math.Truncate(N(a, 1)) - 1, Math.Truncate(N(a, 1)) - 1)) * Math.Pow(N(a, 2), Math.Truncate(N(a, 1))) * Math.Pow(1 - N(a, 2), Math.Truncate(N(a, 0))));
        Add("NEGBINOM.DIST", "NEGBINOM.ELOSZLÁS", 4, 4, "nnnb", C, (_, a) => N(a, 0) < 0 || N(a, 1) < 1 || N(a, 2) is <= 0 or >= 1 ? ErrorCode.Num
            : B(a, 3, false) ? BetaI(N(a, 2), Math.Truncate(N(a, 1)), Math.Truncate(N(a, 0)) + 1)
            : Math.Exp(LnCombinations(Math.Truncate(N(a, 0)) + Math.Truncate(N(a, 1)) - 1, Math.Truncate(N(a, 1)) - 1)) * Math.Pow(N(a, 2), Math.Truncate(N(a, 1))) * Math.Pow(1 - N(a, 2), Math.Truncate(N(a, 0))));
        FunctionBody hypergeometric = (_, a) =>
        {
            double k = Math.Truncate(N(a, 0)), n = Math.Truncate(N(a, 1)), good = Math.Truncate(N(a, 2)), all = Math.Truncate(N(a, 3));
            if (k < 0 || n < 0 || n > all || good < 0 || good > all)
            {
                return ErrorCode.Num;
            }
            double One(double i) => i < Math.Max(0, n - all + good) || i > Math.Min(n, good) ? 0 : Math.Exp(LnCombinations(good, i) + LnCombinations(all - good, n - i) - LnCombinations(all, n));
            return B(a, 4, false) ? Enumerable.Range(0, (int)Math.Min(k, Math.Min(n, good)) + 1).Sum(i => One(i)) : One(k);
        };
        Add("HYPGEOMDIST", "HIPERGEOM.ELOSZLÁS", 4, 4, "nnnn", C, hypergeometric);
        Add("HYPGEOM.DIST", "HIPGEOM.ELOSZLÁS", 5, 5, "nnnnb", C, hypergeometric);
        Both("POISSON", "POISSON", "POISSON.DIST", "POISSON.ELOSZLÁS", 3, 3, "nnb", (_, a) => N(a, 0) < 0 || N(a, 1) < 0 ? ErrorCode.Num : B(a, 2, false) ? GammaQ(Math.Truncate(N(a, 0)) + 1, N(a, 1)) : Poisson(Math.Truncate(N(a, 0)), N(a, 1)));
        Both("EXPONDIST", "EXP.ELOSZLÁS", "EXPON.DIST", "EXP.ELOSZL", 3, 3, "nnb", (_, a) => N(a, 0) < 0 || N(a, 1) <= 0 ? ErrorCode.Num : B(a, 2, false) ? 1 - Math.Exp(-N(a, 1) * N(a, 0)) : N(a, 1) * Math.Exp(-N(a, 1) * N(a, 0)));
        Both("WEIBULL", "WEIBULL", "WEIBULL.DIST", "WEIBULL.ELOSZLÁS", 4, 4, "nnnb", (_, a) => N(a, 0) < 0 || N(a, 1) <= 0 || N(a, 2) <= 0 ? ErrorCode.Num
            : Math.Exp(-Math.Pow(N(a, 0) / N(a, 2), N(a, 1))) is var x && B(a, 3, false) ? 1 - x : N(a, 0) == 0 ? 0 : N(a, 1) / Math.Pow(N(a, 2), N(a, 1)) * Math.Pow(N(a, 0), N(a, 1) - 1) * x);

        Add("GAMMA", "GAMMA", 1, 1, "n", C, Fn(Gamma));
        Both("GAMMALN", "GAMMALN", "GAMMALN.PRECISE", "GAMMALN.PONTOS", 1, 1, "n", Fn(GammaLn));
        Both("GAMMADIST", "GAMMA.ELOSZLÁS", "GAMMA.DIST", "GAMMA.ELOSZL", 4, 4, "nnnb", (_, a) => N(a, 0) < 0 || N(a, 1) <= 0 || N(a, 2) <= 0 ? ErrorCode.Num
            : B(a, 3, false) ? GammaP(N(a, 1), N(a, 0) / N(a, 2)) : Math.Exp((N(a, 1) - 1) * Math.Log(N(a, 0)) - N(a, 0) / N(a, 2) - N(a, 1) * Math.Log(N(a, 2)) - GammaLn(N(a, 1))));
        Both("GAMMAINV", "INVERZ.GAMMA", "GAMMA.INV", "GAMMA.INVERZ", 3, 3, "nnn", (_, a) => N(a, 0) is < 0 or >= 1 || N(a, 1) <= 0 || N(a, 2) <= 0 ? ErrorCode.Num : N(a, 0) == 0 ? 0 : N(a, 2) * Solve(x => GammaP(N(a, 1), x), N(a, 0), 0, double.PositiveInfinity));
        Add("CHIDIST", "KHI.ELOSZLÁS", 2, 2, "nn", C, Fn((x, d) => x < 0 || d < 1 ? ErrorCode.Num : GammaQ(Math.Truncate(d) / 2, x / 2)));
        Add("CHISQ.DIST.RT", "KHINÉGYZET.ELOSZLÁS.JOBB", 2, 2, "nn", C, Fn((x, d) => x < 0 || d < 1 ? ErrorCode.Num : GammaQ(Math.Truncate(d) / 2, x / 2)));
        Add("CHISQ.DIST", "KHINÉGYZET.ELOSZLÁS", 3, 3, "nnb", C, (_, a) => N(a, 0) < 0 || N(a, 1) < 1 ? ErrorCode.Num
            : Math.Truncate(N(a, 1)) / 2 is var k && B(a, 2, false) ? GammaP(k, N(a, 0) / 2) : (N(a, 0), k) is (0, 1) ? 0.5 : Math.Exp((k - 1) * Math.Log(N(a, 0)) - N(a, 0) / 2 - k * Math.Log(2) - GammaLn(k)));
        Add("CHIINV", "INVERZ.KHI", 2, 2, "nn", C, Fn(ChiInverse));
        Add("CHISQ.INV.RT", "KHINÉGYZET.INVERZ.JOBB", 2, 2, "nn", C, Fn(ChiInverse));
        Add("CHISQ.INV", "KHINÉGYZET.INVERZ", 2, 2, "nn", C, Fn((p, d) => p is < 0 or >= 1 || d < 1 ? ErrorCode.Num : p == 0 ? 0 : 2 * Solve(x => GammaP(Math.Truncate(d) / 2, x), p, 0, double.PositiveInfinity)));
        Both("CHITEST", "KHI.PRÓBA", "CHISQ.TEST", "KHINÉGYZET.PRÓBA", 2, 2, "aa", (e, a) =>
        {
            var x = e.ToArray(a[0]);
            var y = e.ToArray(a[1]);
            if (x.Data.Length != y.Data.Length)
            {
                return ErrorCode.NA;
            }
            var sum = 0.0;
            for (var i = 0; i < x.Data.Length; i++)
            {
                if ((x.Data[i], y.Data[i]) is var (seen, meant) && (seen.IsError || meant.IsError))
                {
                    return seen.IsError ? seen : meant;
                }
                if (!seen.IsNumber || !meant.IsNumber)
                {
                    continue;
                }
                if (meant.Number <= 0)
                {
                    return meant.Number == 0 ? ErrorCode.Div0 : ErrorCode.Num;
                }
                sum += Math.Pow(x.Data[i].Number - y.Data[i].Number, 2) / y.Data[i].Number;
            }
            var df = x.Rows > 1 && x.Cols > 1 ? (x.Rows - 1) * (x.Cols - 1) : x.Data.Length - 1;
            return df < 1 ? ErrorCode.NA : GammaQ(df / 2.0, sum / 2);
        });
        Add("BETADIST", "BÉTA.ELOSZLÁS", 3, 5, "nnnnn", C, (_, a) => (N(a, 0) - N(a, 3)) / (N(a, 4, 1) - N(a, 3)) is var x && x is < 0 or > 1 || N(a, 3) >= N(a, 4, 1) || N(a, 1) <= 0 || N(a, 2) <= 0 ? ErrorCode.Num : BetaI(x, N(a, 1), N(a, 2)));
        Add("BETA.DIST", "BÉTA.ELOSZL", 4, 6, "nnnbnn", C, (_, a) =>
        {
            double low = N(a, 4), high = N(a, 5, 1), p = N(a, 1), q = N(a, 2), x = (N(a, 0) - low) / (high - low);
            return x is < 0 or > 1 || low >= high || p <= 0 || q <= 0 ? ErrorCode.Num : B(a, 3, false) ? BetaI(x, p, q)
                : Math.Exp(GammaLn(p + q) - GammaLn(p) - GammaLn(q) + (p - 1) * Math.Log(x) + (q - 1) * Math.Log(1 - x)) / (high - low);
        });
        Both("BETAINV", "INVERZ.BÉTA", "BETA.INV", "BÉTA.INVERZ", 3, 5, "nnnnn", (_, a) => N(a, 0) is <= 0 or >= 1 || N(a, 1) <= 0 || N(a, 2) <= 0 ? ErrorCode.Num
            : N(a, 3) + (N(a, 4, 1) - N(a, 3)) * Solve(x => BetaI(x, N(a, 1), N(a, 2)), N(a, 0), 0, 1));

        Add("TDIST", "T.ELOSZLÁS", 3, 3, "nnn", C, (_, a) => N(a, 0) < 0 || N(a, 1) < 1 || I(a, 2) is < 1 or > 2 ? ErrorCode.Num : I(a, 2) * TailT(N(a, 0), Math.Truncate(N(a, 1))));
        Add("T.DIST", "T.ELOSZL", 3, 3, "nnb", C, (_, a) =>
        {
            double t = N(a, 0), d = Math.Truncate(N(a, 1));
            return d < 1 ? ErrorCode.Num : B(a, 2, false) ? Distributions.T(t, d) : Math.Exp(GammaLn((d + 1) / 2) - GammaLn(d / 2)) / Math.Sqrt(d * Math.PI) * Math.Pow(1 + t * t / d, -(d + 1) / 2);
        });
        Add("T.DIST.RT", "T.ELOSZLÁS.JOBB", 2, 2, "nn", C, Fn((t, d) => d < 1 ? ErrorCode.Num : 1 - Distributions.T(t, Math.Truncate(d))));
        Add("T.DIST.2T", "T.ELOSZLÁS.2SZ", 2, 2, "nn", C, Fn((t, d) => t < 0 || d < 1 ? ErrorCode.Num : 2 * TailT(t, Math.Truncate(d))));
        Both("TINV", "INVERZ.T", "T.INV.2T", "T.INVERZ.2SZ", 2, 2, "nn", Fn((p, d) => p is <= 0 or > 1 || d < 1 ? ErrorCode.Num : TInverse2(p, Math.Truncate(d))));
        Add("T.INV", "T.INVERZ", 2, 2, "nn", C, Fn((p, d) => p is <= 0 or >= 1 || d < 1 ? ErrorCode.Num : p == 0.5 ? 0 : p < 0.5 ? -TInverse2(2 * p, Math.Truncate(d)) : TInverse2(2 * (1 - p), Math.Truncate(d))));
        Both("TTEST", "T.PRÓBA", "T.TEST", "T.PRÓB", 4, 4, "aann", TTest);
        Add("FDIST", "F.ELOSZLÁS", 3, 3, "nnn", C, (_, a) => N(a, 0) < 0 || N(a, 1) < 1 || N(a, 2) < 1 ? ErrorCode.Num : FTail(N(a, 0), Math.Truncate(N(a, 1)), Math.Truncate(N(a, 2))));
        Add("F.DIST.RT", "F.ELOSZLÁS.JOBB", 3, 3, "nnn", C, (_, a) => N(a, 0) < 0 || N(a, 1) < 1 || N(a, 2) < 1 ? ErrorCode.Num : FTail(N(a, 0), Math.Truncate(N(a, 1)), Math.Truncate(N(a, 2))));
        Add("F.DIST", "F.ELOSZL", 4, 4, "nnnb", C, (_, a) =>
        {
            double x = N(a, 0), m = Math.Truncate(N(a, 1)), n = Math.Truncate(N(a, 2));
            return x < 0 || m < 1 || n < 1 ? ErrorCode.Num : B(a, 3, false) ? Distributions.F(x, m, n) : (x, m) is (0, 2) ? 1.0
                : Math.Exp(GammaLn((m + n) / 2) - GammaLn(m / 2) - GammaLn(n / 2) + m / 2 * Math.Log(m / n) + (m / 2 - 1) * Math.Log(x) - (m + n) / 2 * Math.Log(1 + m * x / n));
        });
        FunctionBody fTailInverse = (_, a) => N(a, 0) is <= 0 or > 1 || N(a, 1) < 1 || N(a, 2) < 1 ? ErrorCode.Num : Solve(x => 1 - FTail(x, Math.Truncate(N(a, 1)), Math.Truncate(N(a, 2))), 1 - N(a, 0), 0, double.PositiveInfinity);
        Add("FINV", "INVERZ.F", 3, 3, "nnn", C, fTailInverse);
        Add("F.INV.RT", "F.INVERZ.JOBB", 3, 3, "nnn", C, fTailInverse);
        Add("F.INV", "F.INVERZ", 3, 3, "nnn", C, (_, a) => N(a, 0) is < 0 or >= 1 || N(a, 1) < 1 || N(a, 2) < 1 ? ErrorCode.Num : Solve(x => Distributions.F(x, Math.Truncate(N(a, 1)), Math.Truncate(N(a, 2))), N(a, 0), 0, double.PositiveInfinity));
        Both("FTEST", "F.PRÓBA", "F.TEST", "F.PRÓB", 2, 2, "aa", (e, a) =>
        {
            List<double> x = [], y = [];
            if ((Numbers(e, [a[0]], x) ?? Numbers(e, [a[1]], y)) is { } error)
            {
                return error;
            }
            if (x.Count < 2 || y.Count < 2)
            {
                return ErrorCode.Div0;
            }
            double v = SumSquares(x, Mean(x)) / (x.Count - 1), w = SumSquares(y, Mean(y)) / (y.Count - 1);
            if (v == 0 || w == 0)
            {
                return ErrorCode.Div0;
            }
            var p = FTail(v / w, x.Count - 1, y.Count - 1);
            return 2 * Math.Min(p, 1 - p);
        });
        Both("ZTEST", "Z.PRÓBA", "Z.TEST", "Z.PRÓB", 2, 3, "rnn", (e, a) =>
        {
            var l = new List<double>();
            if (Numbers(e, [a[0]], l) is { } error)
            {
                return error;
            }
            if (l.Count < 2)
            {
                return ErrorCode.Div0;
            }
            var m = Mean(l);
            var spread = N(a, 2, Math.Sqrt(SumSquares(l, m) / (l.Count - 1)));
            return Has(a, 2) && N(a, 2) <= 0 ? ErrorCode.Num : spread == 0 ? ErrorCode.Div0 : 1 - Normal((m - N(a, 1)) / (spread / Math.Sqrt(l.Count)));
        });
        Both("CONFIDENCE", "MEGBÍZHATÓSÁG", "CONFIDENCE.NORM", "MEGBÍZHATÓSÁG.NORM", 3, 3, "nnn", (_, a) => N(a, 0) is <= 0 or >= 1 || N(a, 1) <= 0 || N(a, 2) < 1 ? ErrorCode.Num : -NormalInverse(N(a, 0) / 2) * N(a, 1) / Math.Sqrt(Math.Truncate(N(a, 2))));
        Add("CONFIDENCE.T", "MEGBÍZHATÓSÁG.T", 3, 3, "nnn", C, (_, a) => N(a, 0) is <= 0 or >= 1 || N(a, 1) <= 0 || N(a, 2) < 2 ? ErrorCode.Num : TInverse2(N(a, 0), Math.Truncate(N(a, 2)) - 1) * N(a, 1) / Math.Sqrt(Math.Truncate(N(a, 2))));
        Add("FISHER", "FISHER", 1, 1, "n", C, Fn(Math.Atanh));
        Add("FISHERINV", "INVERZ.FISHER", 1, 1, "n", C, Fn(Math.Tanh));

        // Most of these have an old name and, since Excel 2010, a new one.
        static void Both(string old, string oldHungarian, string? now, string? nowHungarian, int min, int max, string signature, FunctionBody body)
        {
            Add(old, oldHungarian, min, max, signature, FunctionCategory.Statistics, body);
            if (now is not null)
            {
                Add(now, nowHungarian!, min, max, signature, FunctionCategory.Statistics, body);
            }
        }
    }

    private static CellValue ChiInverse(double p, double d) => p is <= 0 or > 1 || d < 1 ? ErrorCode.Num : p == 1 ? 0 : 2 * Solve(x => 1 - GammaQ(Math.Truncate(d) / 2, x), 1 - p, 0, double.PositiveInfinity);

    private static CellValue PickIfs(Eval e, Val values, Val[] conditions, int from, Func<List<double>, CellValue> f)
    {
        var list = new List<double>();
        CellValue? error = null;
        var bad = Filtered(e, values, conditions, from, v =>
        {
            if (v.IsNumber)
            {
                list.Add(v.Number);
            }
            else if (v.IsError)
            {
                error ??= v;
            }
        });
        return bad ?? error ?? f(list);
    }

    private static Val Ranked(Eval e, Val[] a, Func<List<double>, double, CellValue> f)
    {
        var list = new List<double>();
        return Numbers(e, [a[0]], list) is { } error ? error : list.Count == 0 ? ErrorCode.Num : f(list, N(a, 1));
    }

    private static CellValue Nth(List<double> l, double k, bool largest)
    {
        // Excel rounds towards the smaller number in both cases: the largest but 1.5 is the second largest, the smallest but 1.5 the smallest.
        var n = (int)(largest ? Math.Ceiling(k) : Math.Floor(k));
        if (k < 1 || k > l.Count)
        {
            return ErrorCode.Num;
        }
        var sorted = l.Order().ToList();
        return largest ? sorted[^n] : sorted[n - 1];
    }

    private static CellValue Percentile(List<double> l, double p, bool inclusive)
    {
        var n = l.Count;
        if (n == 0 || p < 0 || p > 1)
        {
            return ErrorCode.Num;
        }
        var sorted = l.Order().ToList();
        var at = inclusive ? p * (n - 1) : p * (n + 1) - 1;
        if (at < -1e-12 || at > n - 1 + 1e-12)
        {
            return ErrorCode.Num;
        }
        at = Math.Clamp(at, 0, n - 1);
        var i = (int)Math.Floor(at);
        return i + 1 < n ? sorted[i] + (at - i) * (sorted[i + 1] - sorted[i]) : sorted[i];
    }

    private static CellValue PercentRank(List<double> l, double x, int digits, bool inclusive)
    {
        var sorted = l.Order().ToList();
        if (x < sorted[0] || x > sorted[^1] || digits < 1)
        {
            return digits < 1 ? ErrorCode.Num : ErrorCode.NA;
        }
        var below = sorted.Count(v => v < x);
        double at = below;
        if (sorted[below] != x)
        {
            at = below - 1 + (x - sorted[below - 1]) / (sorted[below] - sorted[below - 1]);
        }
        var r = inclusive ? sorted.Count == 1 ? 1 : at / (sorted.Count - 1) : (at + 1) / (sorted.Count + 1);
        var p = Math.Pow(10, digits);
        return Math.Floor(Clean(r * p)) / p;
    }

    private static Val Rank(Eval e, Val[] a, bool average)
    {
        var l = new List<double>();
        if (a[1].Ref is null || Numbers(e, [a[1]], l) is { } error && error.IsError)
        {
            return ErrorCode.NA;
        }
        var x = N(a, 0);
        var same = l.Count(v => Eval.CompareNumbers(v, x) == 0);
        if (same == 0)
        {
            return ErrorCode.NA;
        }
        var before = l.Count(v => N(a, 2) == 0 ? Eval.CompareNumbers(v, x) > 0 : Eval.CompareNumbers(v, x) < 0);
        return before + 1 + (average ? (same - 1) / 2.0 : 0);
    }

    private static CellValue Mode(List<double> l)
    {
        var counts = new Dictionary<double, int>();
        foreach (var x in l)
        {
            counts[x] = counts.GetValueOrDefault(x) + 1;
        }
        var most = counts.Count == 0 ? 0 : counts.Values.Max();
        return most < 2 ? ErrorCode.NA : l.First(x => counts[x] == most);
    }

    private static double Cross(List<double> x, List<double> y)
    {
        double mx = Mean(x), my = Mean(y);
        return Sum(x.Zip(y, (p, q) => (p - mx) * (q - my)));
    }

    private static CellValue Slope(List<double> x, List<double> y) => SumSquares(x, Mean(x)) is var s && s == 0 ? ErrorCode.Div0 : Cross(x, y) / s;

    private static CellValue Correlation(List<double> x, List<double> y)
    {
        var d = Math.Sqrt(SumSquares(x, Mean(x)) * SumSquares(y, Mean(y)));
        return d == 0 ? ErrorCode.Div0 : Cross(x, y) / d;
    }

    private static Val TTest(Eval e, Val[] a)
    {
        int tails = I(a, 2), type = I(a, 3);
        if (tails is < 1 or > 2 || type is < 1 or > 3)
        {
            return ErrorCode.Num;
        }
        List<double> x = [], y = [];
        double t, df;
        if (type == 1)
        {
            if (Pairs(e, a[0], a[1], x, y) is { } error)
            {
                return error;
            }
            var d = x.Zip(y, (p, q) => p - q).ToList();
            if (d.Count < 2)
            {
                return ErrorCode.Div0;
            }
            var spread = SumSquares(d, Mean(d));
            if (spread == 0)
            {
                return ErrorCode.Div0;
            }
            t = Mean(d) / Math.Sqrt(spread / (d.Count - 1) / d.Count);
            df = d.Count - 1;
        }
        else
        {
            if ((Numbers(e, [a[0]], x) ?? Numbers(e, [a[1]], y)) is { } error)
            {
                return error;
            }
            if (x.Count < 2 || y.Count < 2)
            {
                return ErrorCode.Div0;
            }
            double sx = SumSquares(x, Mean(x)), sy = SumSquares(y, Mean(y)), n = x.Count, m = y.Count;
            if (sx + sy == 0)
            {
                return ErrorCode.Div0;
            }
            if (type == 2)
            {
                df = n + m - 2;
                t = (Mean(x) - Mean(y)) / Math.Sqrt((sx + sy) / df * (1 / n + 1 / m));
            }
            else
            {
                double vx = sx / (n - 1) / n, vy = sy / (m - 1) / m;
                t = (Mean(x) - Mean(y)) / Math.Sqrt(vx + vy);
                df = (vx + vy) * (vx + vy) / (vx * vx / (n - 1) + vy * vy / (m - 1));
            }
        }
        return tails * TailT(Math.Abs(t), df);
    }

    // ---- Regression ----

    /// <summary>The series of LINEST and its relatives: the known ys, and the xs as columns.</summary>
    private static (double[] Y, double[][] X, bool ByRow, CellValue? Error) Series(Eval e, Val[] a, bool logarithm)
    {
        if (Matrix(e, a[0]) is not { } ys)
        {
            return ([], [], false, ErrorCode.Value);
        }
        var y = ys.Cast<double>().ToArray();
        if (logarithm)
        {
            if (y.Any(v => v <= 0))
            {
                return ([], [], false, ErrorCode.Num);
            }
            y = [.. y.Select(v => Math.Log(v))];
        }
        var byRow = ys.GetLength(0) == 1 && ys.GetLength(1) > 1;
        double[][] x;
        if (Has(a, 1))
        {
            if (Matrix(e, a[1]) is not { } xs)
            {
                return ([], [], false, ErrorCode.Value);
            }
            if (xs.Length == y.Length)
            {
                x = [[.. xs.Cast<double>()]];
            }
            else if (byRow && xs.GetLength(1) == y.Length)
            {
                x = [.. Enumerable.Range(0, xs.GetLength(0)).Select(r => Enumerable.Range(0, y.Length).Select(c => xs[r, c]).ToArray())];
            }
            else if (!byRow && xs.GetLength(0) == y.Length)
            {
                x = [.. Enumerable.Range(0, xs.GetLength(1)).Select(c => Enumerable.Range(0, y.Length).Select(r => xs[r, c]).ToArray())];
            }
            else
            {
                return ([], [], false, ErrorCode.Ref);
            }
        }
        else
        {
            x = [[.. Enumerable.Range(1, y.Length).Select(i => (double)i)]];
        }
        return (y, x, byRow, null);
    }

    /// <summary>Least squares; the last coefficient is the constant.</summary>
    private static (double[] Coefficients, double[,] Inverse)? Fit(double[] y, double[][] x, bool constant)
    {
        var columns = constant ? [.. x, [.. y.Select(_ => 1.0)]] : x;
        var k = columns.Length;
        var normal = new double[k, k];
        var right = new double[k];
        for (var i = 0; i < k; i++)
        {
            for (var j = 0; j < k; j++)
            {
                normal[i, j] = columns[i].Zip(columns[j], (p, q) => p * q).Sum();
            }
            right[i] = columns[i].Zip(y, (p, q) => p * q).Sum();
        }
        if (Invert(normal, out _) is not { } inverse)
        {
            return null;
        }
        var b = new double[k];
        for (var i = 0; i < k; i++)
        {
            for (var j = 0; j < k; j++)
            {
                b[i] += inverse[i, j] * right[j];
            }
        }
        return (constant ? b : [.. b, 0], inverse);
    }

    private static Val Regression(Eval e, Val[] a, bool logarithm)
    {
        var (y, x, _, error) = Series(e, a, logarithm);
        if (error is { } bad)
        {
            return bad;
        }
        var constant = B(a, 2, true);
        if (Fit(y, x, constant) is not { } fit)
        {
            return ErrorCode.Num;
        }
        var k = x.Length;
        var stats = B(a, 3, false);
        var result = new ArrayVal(stats ? 5 : 1, k + 1);
        Array.Fill(result.Data, ErrorCode.NA);
        for (var i = 0; i <= k; i++)
        {
            // The coefficients come backwards: the last x first, the constant at the end.
            var c = i < k ? fit.Coefficients[k - 1 - i] : fit.Coefficients[k];
            result[0, i] = logarithm ? Math.Exp(c) : c;
        }
        if (!stats)
        {
            return result;
        }
        var fitted = y.Select((_, i) => fit.Coefficients[k] + x.Select((c, j) => fit.Coefficients[j] * c[i]).Sum()).ToArray();
        var residual = y.Zip(fitted, (p, q) => (p - q) * (p - q)).Sum();
        var mean = constant ? y.Average() : 0;
        var total = y.Sum(v => (v - mean) * (v - mean));
        double df = y.Length - k - (constant ? 1 : 0);
        var variance = df > 0 ? residual / df : 0;
        for (var i = 0; i < k; i++)
        {
            result[1, i] = Math.Sqrt(variance * fit.Inverse[k - 1 - i, k - 1 - i]);
        }
        if (constant)
        {
            result[1, k] = Math.Sqrt(variance * fit.Inverse[k, k]);
        }
        result[2, 0] = total == 0 ? 1 : 1 - residual / total;
        result[2, 1] = Math.Sqrt(variance);
        result[3, 0] = residual == 0 ? ErrorCode.Num : (total - residual) / k / variance;
        result[3, 1] = df;
        result[4, 0] = total - residual;
        result[4, 1] = residual;
        return result;
    }

    private static Val Trend(Eval e, Val[] a, bool logarithm)
    {
        var (y, x, byRow, error) = Series(e, a, logarithm);
        if (error is { } bad)
        {
            return bad;
        }
        if (Fit(y, x, B(a, 3, true)) is not { } fit)
        {
            return ErrorCode.Num;
        }
        double[][] at;
        int rows, cols;
        if (Has(a, 2))
        {
            if (Matrix(e, a[2]) is not { } xs)
            {
                return ErrorCode.Value;
            }
            (rows, cols) = (xs.GetLength(0), xs.GetLength(1));
            if (x.Length == 1)
            {
                at = [[.. xs.Cast<double>()]];
            }
            else if (byRow ? rows == x.Length : cols == x.Length)
            {
                at = byRow ? [.. Enumerable.Range(0, rows).Select(r => Enumerable.Range(0, cols).Select(c => xs[r, c]).ToArray())]
                    : [.. Enumerable.Range(0, cols).Select(c => Enumerable.Range(0, rows).Select(r => xs[r, c]).ToArray())];
                (rows, cols) = byRow ? (1, cols) : (rows, 1);
            }
            else
            {
                return ErrorCode.Ref;
            }
        }
        else
        {
            at = x;
            (rows, cols) = byRow ? (1, y.Length) : (y.Length, 1);
        }
        var result = new ArrayVal(rows, cols);
        for (var i = 0; i < result.Data.Length; i++)
        {
            var v = fit.Coefficients[^1] + at.Select((c, j) => fit.Coefficients[j] * c[i]).Sum();
            result.Data[i] = logarithm ? Math.Exp(v) : v;
        }
        return result;
    }
}
