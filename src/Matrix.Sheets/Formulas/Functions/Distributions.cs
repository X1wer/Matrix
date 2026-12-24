// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
namespace Matrix.Sheets.Formulas;

/// <summary>Probability distributions, built on the incomplete gamma and beta functions; NaN where they are not defined.</summary>
internal static class Distributions
{
    private static readonly double[] Lanczos =
        [0.99999999999980993, 676.5203681218851, -1259.1392167224028, 771.32342877765313, -176.61502916214059, 12.507343278686905, -0.13857109526572012, 9.9843695780195716e-6, 1.5056327351493116e-7];

    public static double GammaLn(double x)
    {
        if (x <= 0)
        {
            return double.NaN;
        }
        if (x < 0.5)
        {
            return Math.Log(Math.PI / Math.Sin(Math.PI * x)) - GammaLn(1 - x);
        }
        if (x > 1e5)
        {
            return (x - 0.5) * Math.Log(x) - x + 0.5 * Math.Log(2 * Math.PI) + 1 / (12 * x);
        }
        x--;
        var a = Lanczos[0];
        var t = x + 7.5;
        for (var i = 1; i < 9; i++)
        {
            a += Lanczos[i] / (x + i);
        }
        return 0.5 * Math.Log(2 * Math.PI) + (x + 0.5) * Math.Log(t) - t + Math.Log(a);
    }

    public static double Gamma(double x)
    {
        if (x == Math.Truncate(x))
        {
            if (x is <= 0 or > 171)
            {
                return double.NaN;
            }
            var p = 1.0;
            for (var i = 2; i < x; i++)
            {
                p *= i;
            }
            return p;
        }
        return x < 0.5 ? Math.PI / (Math.Sin(Math.PI * x) * Gamma(1 - x)) : Math.Exp(GammaLn(x));
    }

    /// <summary>The lower regularized incomplete gamma function P(a, x).</summary>
    public static double GammaP(double a, double x)
    {
        if (x <= 0)
        {
            return 0;
        }
        if (double.IsInfinity(x))
        {
            return 1;
        }
        return x < a + 1 ? Series(a, x) : 1 - Fraction(a, x);
    }

    public static double GammaQ(double a, double x) => x <= 0 ? 1 : x < a + 1 ? 1 - Series(a, x) : Fraction(a, x);

    private static double Series(double a, double x)
    {
        double sum = 1 / a, term = sum;
        for (var n = 1; n < 100000; n++)
        {
            term *= x / (a + n);
            sum += term;
            if (Math.Abs(term) < Math.Abs(sum) * 1e-17)
            {
                break;
            }
        }
        return sum * Math.Exp(-x + a * Math.Log(x) - GammaLn(a));
    }

    private static double Fraction(double a, double x)
    {
        const double tiny = 1e-300;
        double b = x + 1 - a, c = 1 / tiny, d = 1 / b, h = d;
        for (var i = 1; i < 100000; i++)
        {
            var an = -i * (i - a);
            b += 2;
            d = an * d + b;
            d = Math.Abs(d) < tiny ? tiny : d;
            c = b + an / c;
            c = Math.Abs(c) < tiny ? tiny : c;
            d = 1 / d;
            var del = d * c;
            h *= del;
            if (Math.Abs(del - 1) < 1e-16)
            {
                break;
            }
        }
        return Math.Exp(-x + a * Math.Log(x) - GammaLn(a)) * h;
    }

    /// <summary>The regularized incomplete beta function I_x(a, b).</summary>
    public static double BetaI(double x, double a, double b)
    {
        if (x <= 0)
        {
            return 0;
        }
        if (x >= 1)
        {
            return 1;
        }
        var front = Math.Exp(GammaLn(a + b) - GammaLn(a) - GammaLn(b) + a * Math.Log(x) + b * Math.Log(1 - x));
        return x < (a + 1) / (a + b + 2) ? front * BetaFraction(x, a, b) / a : 1 - front * BetaFraction(1 - x, b, a) / b;
    }

    private static double BetaFraction(double x, double a, double b)
    {
        const double tiny = 1e-300;
        double c = 1, d = 1 - (a + b) * x / (a + 1);
        d = 1 / (Math.Abs(d) < tiny ? tiny : d);
        var h = d;
        for (var m = 1; m < 100000; m++)
        {
            var aa = m * (b - m) * x / ((a + 2 * m - 1) * (a + 2 * m));
            d = 1 + aa * d;
            d = 1 / (Math.Abs(d) < tiny ? tiny : d);
            c = 1 + aa / c;
            c = Math.Abs(c) < tiny ? tiny : c;
            h *= d * c;
            aa = -(a + m) * (a + b + m) * x / ((a + 2 * m) * (a + 2 * m + 1));
            d = 1 + aa * d;
            d = 1 / (Math.Abs(d) < tiny ? tiny : d);
            c = 1 + aa / c;
            c = Math.Abs(c) < tiny ? tiny : c;
            var del = d * c;
            h *= del;
            if (Math.Abs(del - 1) < 1e-16)
            {
                break;
            }
        }
        return h;
    }

    public static double Erf(double x) => x < 0 ? -Erf(-x) : GammaP(0.5, x * x);

    public static double Erfc(double x) => x < 0 ? 2 - Erfc(-x) : GammaQ(0.5, x * x);

    public static double NormalDensity(double z) => Math.Exp(-z * z / 2) / Math.Sqrt(2 * Math.PI);

    public static double Normal(double z) => z < 0 ? Erfc(-z / Math.Sqrt(2)) / 2 : 1 - Erfc(z / Math.Sqrt(2)) / 2;

    public static double NormalInverse(double p)
    {
        if (p is <= 0 or >= 1)
        {
            return double.NaN;
        }
        if (p == 0.5)
        {
            return 0;
        }
        if (p > 0.5)
        {
            return -NormalInverse(1 - p);
        }
        // A rough start, then Newton's steps.
        var t = Math.Sqrt(-2 * Math.Log(p));
        var z = -(t - (2.515517 + 0.802853 * t + 0.010328 * t * t) / (1 + 1.432788 * t + 0.189269 * t * t + 0.001308 * t * t * t));
        for (var i = 0; i < 20; i++)
        {
            var step = (Normal(z) - p) / NormalDensity(z);
            z -= step;
            if (Math.Abs(step) < 1e-15 * Math.Max(1, Math.Abs(z)))
            {
                break;
            }
        }
        return z;
    }

    /// <summary>Solves f(x) = p for a rising f on [low, …) or [low, high].</summary>
    public static double Solve(Func<double, double> f, double p, double low, double high)
    {
        if (double.IsInfinity(high))
        {
            high = Math.Max(1, low * 2);
            while (f(high) < p && high < 1e300)
            {
                low = high;
                high *= 2;
            }
        }
        for (var i = 0; i < 400; i++)
        {
            var mid = (low + high) / 2;
            if (mid <= low || mid >= high)
            {
                break;
            }
            if (f(mid) < p)
            {
                low = mid;
            }
            else
            {
                high = mid;
            }
        }
        return (low + high) / 2;
    }

    /// <summary>Student's t: the chance of being further out than |t| on one side.</summary>
    public static double TailT(double t, double df) => BetaI(df / (df + t * t), df / 2, 0.5) / 2;

    public static double T(double t, double df) => t < 0 ? TailT(t, df) : 1 - TailT(t, df);

    /// <summary>The t that both tails together exceed with the chance p.</summary>
    public static double TInverse2(double p, double df) => p >= 1 ? 0 : Solve(t => 1 - 2 * TailT(t, df), 1 - p, 0, double.PositiveInfinity);

    public static double F(double x, double d1, double d2) => x <= 0 ? 0 : BetaI(d1 * x / (d1 * x + d2), d1 / 2, d2 / 2);

    public static double FTail(double x, double d1, double d2) => x <= 0 ? 1 : BetaI(d2 / (d1 * x + d2), d2 / 2, d1 / 2);

    public static double LnCombinations(double n, double k) => GammaLn(n + 1) - GammaLn(k + 1) - GammaLn(n - k + 1);

    public static double Binomial(double k, double n, double p) => k < 0 || k > n ? 0 : p == 0 ? k == 0 ? 1 : 0 : p == 1 ? k == n ? 1 : 0 : Math.Exp(LnCombinations(n, k) + k * Math.Log(p) + (n - k) * Math.Log(1 - p));

    public static double Poisson(double k, double mean) => mean == 0 ? k == 0 ? 1 : 0 : Math.Exp(k * Math.Log(mean) - mean - GammaLn(k + 1));
}
