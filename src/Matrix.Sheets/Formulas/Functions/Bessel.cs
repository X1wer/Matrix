// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Formulas;

/// <summary>
/// Bessel functions of whole orders, worked out the way Excel does: the orders 0 and 1 by the approximations of Abramowitz and Stegun (9.4, 9.8; seven or eight digits are right), the others from
/// those by recurrence. There are better ways, but the numbers are to be those of Excel, its last digits included. That goes for its slips as well: three constants of J from 8 on
/// are not those of the book (found by fitting what Excel gives; with them all of its digits come out).
/// </summary>
internal static class Bessel
{
    /// <summary>How far above the wanted order the recurrence downwards begins, and where its numbers are made smaller.</summary>
    private const double Accuracy = 40, Large = 1e10, Small = 1e-10;

    private static double Poly(double y, params ReadOnlySpan<double> c)
    {
        double sum = 0;
        for (var i = c.Length - 1; i >= 0; i--)
        {
            sum = sum * y + c[i];
        }
        return sum;
    }

    private const double TwoOverPi = 0.636619772;

    private static double J0(double x)
    {
        var ax = Math.Abs(x);
        if (ax < 8)
        {
            var y = x * x;
            return Poly(y, 57568490574.0, -13362590354.0, 651619640.7, -11214424.18, 77392.33017, -184.9052456) / Poly(y, 57568490411.0, 1029532985.0, 9494680.718, 59272.64853, 267.8532712, 1);
        }
        var y2 = 64 / (ax * ax);
        // -0.1098628627e-2 and -0.934945152e-7 in the book, and for Y.
        var (p, q) = (Poly(y2, 1, -0.1098628267e-2, 0.2734510407e-4, -0.2073370639e-5, 0.2093887211e-6), Poly(y2, -0.1562499995e-1, 0.1430488765e-3, -0.6911147651e-5, 0.7621095161e-6, -0.934935152e-7));
        var t = ax - 0.785398164;
        return Math.Sqrt(TwoOverPi / ax) * (Math.Cos(t) * p - 8 / ax * Math.Sin(t) * q);
    }

    private static (double P, double Q) Far0(double ax)
    {
        var y = 64 / (ax * ax);
        return (Poly(y, 1, -0.1098628627e-2, 0.2734510407e-4, -0.2073370639e-5, 0.2093887211e-6), Poly(y, -0.1562499995e-1, 0.1430488765e-3, -0.6911147651e-5, 0.7621095161e-6, -0.934945152e-7));
    }

    private static double J1(double x)
    {
        var ax = Math.Abs(x);
        if (ax < 8)
        {
            var y = x * x;
            return x * Poly(y, 72362614232.0, -7895059235.0, 242396853.1, -2972611.439, 15704.48260, -30.16036606) / Poly(y, 144725228442.0, 2300535178.0, 18583304.74, 99447.43394, 376.9991397, 1);
        }
        var y2 = 64 / (ax * ax);
        var (_, q) = Far1(ax);
        // The third constant stands there twice, which moves the others up.
        var p = Poly(y2, 1, 0.183105e-2, -0.3516396496e-4, -0.3516396496e-4, 0.2457520174e-5, -0.240337019e-6);
        var t = ax - 2.356194491;
        var v = Math.Sqrt(TwoOverPi / ax) * (Math.Cos(t) * p - 8 / ax * Math.Sin(t) * q);
        return x < 0 ? -v : v;
    }

    private static (double P, double Q) Far1(double ax)
    {
        var y = 64 / (ax * ax);
        return (Poly(y, 1, 0.183105e-2, -0.3516396496e-4, 0.2457520174e-5, -0.240337019e-6), Poly(y, 0.04687499995, -0.2002690873e-3, 0.8449199096e-5, -0.88228987e-6, 0.105787412e-6));
    }

    private static double Y0(double x)
    {
        if (x < 8)
        {
            var y = x * x;
            return Poly(y, -2957821389.0, 7062834065.0, -512359803.6, 10879881.29, -86327.92757, 228.4622733) / Poly(y, 40076544269.0, 745249964.8, 7189466.438, 47447.26470, 226.1030244, 1) + TwoOverPi * J0(x) * Math.Log(x);
        }
        var (p, q) = Far0(x);
        var t = x - 0.785398164;
        return Math.Sqrt(TwoOverPi / x) * (Math.Sin(t) * p + 8 / x * Math.Cos(t) * q);
    }

    private static double Y1(double x)
    {
        if (x < 8)
        {
            var y = x * x;
            return x * Poly(y, -0.4900604943e13, 0.1275274390e13, -0.5153438139e11, 0.7349264551e9, -0.4237922726e7, 0.8511937935e4)
                / Poly(y, 0.2499580570e14, 0.4244419664e12, 0.3733650367e10, 0.2245904002e8, 0.1020426050e6, 0.3549632885e3, 1) + TwoOverPi * (J1(x) * Math.Log(x) - 1 / x);
        }
        var (p, q) = Far1(x);
        var t = x - 2.356194491;
        return Math.Sqrt(TwoOverPi / x) * (Math.Sin(t) * p + 8 / x * Math.Cos(t) * q);
    }

    private static double I0(double x)
    {
        var ax = Math.Abs(x);
        if (ax < 3.75)
        {
            var y = x / 3.75;
            return Poly(y * y, 1, 3.5156229, 3.0899424, 1.2067492, 0.2659732, 0.360768e-1, 0.45813e-2);
        }
        return Math.Exp(ax) / Math.Sqrt(ax) * Poly(3.75 / ax, 0.39894228, 0.1328592e-1, 0.225319e-2, -0.157565e-2, 0.916281e-2, -0.2057706e-1, 0.2635537e-1, -0.1647633e-1, 0.392377e-2);
    }

    private static double I1(double x)
    {
        var ax = Math.Abs(x);
        double v;
        if (ax < 3.75)
        {
            var y = x / 3.75;
            v = ax * Poly(y * y, 0.5, 0.87890594, 0.51498869, 0.15084934, 0.2658733e-1, 0.301532e-2, 0.32411e-3);
        }
        else
        {
            v = Math.Exp(ax) / Math.Sqrt(ax) * Poly(3.75 / ax, 0.39894228, -0.3988024e-1, -0.362018e-2, 0.163801e-2, -0.1031555e-1, 0.2282967e-1, -0.2895312e-1, 0.1787654e-1, -0.420059e-2);
        }
        return x < 0 ? -v : v;
    }

    private static double K0(double x) => x <= 2
        ? -Math.Log(x / 2) * I0(x) + Poly(x * x / 4, -0.57721566, 0.42278420, 0.23069756, 0.3488590e-1, 0.262698e-2, 0.10750e-3, 0.74e-5)
        : Math.Exp(-x) / Math.Sqrt(x) * Poly(2 / x, 1.25331414, -0.7832358e-1, 0.2189568e-1, -0.1062446e-1, 0.587872e-2, -0.251540e-2, 0.53208e-3);

    private static double K1(double x) => x <= 2
        ? Math.Log(x / 2) * I1(x) + 1 / x * Poly(x * x / 4, 1, 0.15443144, -0.67278579, -0.18156897, -0.1919402e-1, -0.110404e-2, -0.4686e-4)
        : Math.Exp(-x) / Math.Sqrt(x) * Poly(2 / x, 1.25331414, 0.23498619, -0.3655620e-1, 0.1504268e-1, -0.780353e-2, 0.325614e-2, -0.68245e-3);

    /// <summary>So far above x that nothing is left of the function: no reason to go down from there.</summary>
    private static bool IsNothing(double x, int n) => n > 100_000 && n > 4 * Math.Abs(x);

    public static double J(double x, int n)
    {
        if (n < 2)
        {
            return n == 0 ? J0(x) : J1(x);
        }
        var ax = Math.Abs(x);
        if (ax == 0 || IsNothing(x, n))
        {
            return 0;
        }
        double v;
        if (ax > n)
        {
            v = Up(J0(ax), J1(ax), 2 / ax, n, -1);
        }
        else
        {
            double after = 0, now = 1, sum = 0, found = 0;
            var take = false;
            for (var j = 2 * ((n + (int)Math.Sqrt(Accuracy * n)) / 2); j > 0; j--)
            {
                WorkGuard.Tick();
                (after, now) = (now, j * (2 / ax) * now - after);
                if (Math.Abs(now) > Large)
                {
                    (now, after, found, sum) = (now * Small, after * Small, found * Small, sum * Small);
                }
                sum += take ? now : 0;
                take = !take;
                found = j == n ? after : found;
            }
            v = found / (2 * sum - now);
        }
        return x < 0 && n % 2 == 1 ? -v : v;
    }

    public static double I(double x, int n)
    {
        if (n < 2)
        {
            return n == 0 ? I0(x) : I1(x);
        }
        if (x == 0 || IsNothing(x, n))
        {
            return 0;
        }
        double after = 0, now = 1, found = 0;
        for (var j = 2 * (n + (int)Math.Sqrt(Accuracy * n)); j > 0; j--)
        {
            WorkGuard.Tick();
            (after, now) = (now, after + j * (2 / Math.Abs(x)) * now);
            if (Math.Abs(now) > Large)
            {
                (now, after, found) = (now * Small, after * Small, found * Small);
            }
            found = j == n ? after : found;
        }
        var v = found * (I0(x) / now);
        return x < 0 && n % 2 == 1 ? -v : v;
    }

    public static double Y(double x, int n) => n == 0 ? Y0(x) : Up(Y0(x), Y1(x), 2 / x, n, -1);

    public static double K(double x, int n) => n == 0 ? K0(x) : Up(K0(x), K1(x), 2 / x, n, 1);

    /// <summary>From the orders 0 and 1 up to n, as long as there is a number.</summary>
    private static double Up(double before, double now, double twice, int n, int sign)
    {
        for (var j = 1; j < n && double.IsFinite(now); j++)
        {
            WorkGuard.Tick();
            (before, now) = (now, j * twice * now + sign * before);
        }
        return now;
    }
}

public static partial class FunctionTable
{
    private static void AddBessel()
    {
        // From here on the angle is not known well enough: as for SIN.
        Bessels("BESSELJ", (x, n) => Math.Abs(x) < OldTrig.Most ? Bessel.J(x, n) : double.NaN, false);
        Bessels("BESSELY", (x, n) => x < OldTrig.Most ? Bessel.Y(x, n) : double.NaN, true);
        Bessels("BESSELI", (x, n) => Bessel.I(x, n), false);
        Bessels("BESSELK", (x, n) => Bessel.K(x, n), true);

        static void Bessels(string name, Func<double, int, double> f, bool above) => Add(name, name, 2, 2, "pp", FunctionCategory.Engineering, (_, a) =>
            N(a, 1) < 0 || N(a, 1) > int.MaxValue || above && N(a, 0) <= 0 ? ErrorCode.Num : f(N(a, 0), (int)N(a, 1)));
    }
}
