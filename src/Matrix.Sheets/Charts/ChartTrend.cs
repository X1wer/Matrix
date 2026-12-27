// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;

namespace Matrix.Sheets.Charts;

public enum TrendKind { Linear, Polynomial, Exponential, Logarithmic, Power, Average }

/// <summary>A line that shows where the values of a series are going.</summary>
public sealed record ChartTrend(TrendKind Kind)
{
    /// <summary>A name of its own; null for one made of its kind and the name of the series.</summary>
    public string? Name { get; init; }

    /// <summary>The highest power of a curve.</summary>
    public int Order { get; init; } = 2;

    /// <summary>How many values an average is taken of.</summary>
    public int Period { get; init; } = 2;

    /// <summary>How far it goes on beyond the last value, and before the first one.</summary>
    public double Forward { get; init; }

    public double Backward { get; init; }

    /// <summary>Where it is made to cross the axis; null where it does by itself.</summary>
    public double? Intercept { get; init; }

    public bool ShowsEquation { get; init; }

    /// <summary>How well it fits, as a number from 0 to 1.</summary>
    public bool ShowsFit { get; init; }

    public ChartLine Line { get; init; } = ChartLine.Auto;

    /// <summary>The look and the number format of the equation.</summary>
    public ChartFont Font { get; init; } = ChartFont.Auto;

    public string? Format { get; init; }

    /// <summary>What it is called when it has no name of its own.</summary>
    public string NameFor(string series, bool hungarian) => Name is { Length: > 0 } own ? own : $"{(Kind, hungarian) switch
    {
        (TrendKind.Linear, true) => "Lineáris", (TrendKind.Linear, _) => "Linear", (TrendKind.Polynomial, true) => "Polinom.", (TrendKind.Polynomial, _) => "Poly.",
        (TrendKind.Exponential, _) => "Expon.", (TrendKind.Logarithmic, _) => "Log.", (TrendKind.Power, true) => "Hatvány", (TrendKind.Power, _) => "Power",
        (_, true) => Period.ToString(CultureInfo.InvariantCulture) + " pontos mozgóátlag", _ => Period.ToString(CultureInfo.InvariantCulture) + " per. mov. avg.",
    }} ({series})";
}

/// <summary>
/// A trend line worked out from the values, the way Excel does it: the least squares of the distances (for the exponential
/// curve and the power curve: of the logarithms).
/// </summary>
public sealed class TrendFit
{
    private readonly Func<double, double>? _at;

    private TrendFit(ChartTrend trend, Func<double, double>? at)
    {
        (Trend, _at) = (trend, at);
    }

    public ChartTrend Trend { get; }

    /// <summary>How well it fits; null for an average.</summary>
    public double? Fit { get; private set; }

    /// <summary>The numbers of the equation, the one without x first; for the curves with two numbers the factor and the other one.</summary>
    public IReadOnlyList<double> Numbers { get; private set; } = [];

    /// <summary>From where to where it goes.</summary>
    public (double From, double To) Range { get; private set; }

    /// <summary>The points an average goes through.</summary>
    public IReadOnlyList<(double X, double Y)> Points { get; private set; } = [];

    /// <summary>The curve as a row of points: two for a straight line.</summary>
    /// <param name="pieces">Into how many pieces a curve is cut.</param>
    public IReadOnlyList<(double X, double Y)> Curve(int pieces = 120)
    {
        if (_at is not { } at)
        {
            return Points;
        }
        var (from, to) = Range;
        var n = Trend.Kind == TrendKind.Linear || !(to > from) ? 1 : pieces;
        List<(double, double)> all = [.. Enumerable.Range(0, n + 1).Select(i => from + ((to - from) * i / n)).Select(x => (x, at(x))).Where(p => double.IsFinite(p.Item2))];
        return all;
    }

    /// <summary>Null when there is no such line: too few values, or some below zero where logarithms are needed.</summary>
    /// <param name="trend">What is wanted.</param>
    /// <param name="points">The values in the order of the cells; an empty one counts for the average only.</param>
    public static TrendFit? Of(ChartTrend trend, IReadOnlyList<(double X, double? Y)> points)
    {
        if (trend.Kind == TrendKind.Average)
        {
            return Average(trend, points);
        }
        List<(double X, double Y)> p = [.. points.Where(v => v.Y is { } y && double.IsFinite(y) && double.IsFinite(v.X)).Select(v => (v.X, v.Y!.Value))];
        if (p.Count < 2 || p.TrueForAll(v => v.X == p[0].X))
        {
            return null;
        }
        var (logX, logY) = (trend.Kind is TrendKind.Logarithmic or TrendKind.Power, trend.Kind is TrendKind.Exponential or TrendKind.Power);
        if (logX && p.Exists(v => v.X <= 0) || logY && p.Exists(v => v.Y <= 0))
        {
            return null;
        }
        // Only these three can be made to cross the axis somewhere; the exponential curve only above zero.
        var fixedAt = trend.Kind is TrendKind.Linear or TrendKind.Polynomial ? trend.Intercept : trend is { Kind: TrendKind.Exponential, Intercept: > 0 and var above } ? Math.Log(above) : null;
        var different = p.Select(v => v.X).Distinct().Count();
        var order = trend.Kind == TrendKind.Polynomial ? Math.Clamp(trend.Order, 1, Math.Max(1, Math.Min(6, fixedAt is null ? different - 1 : different))) : 1;
        double[] xs = [.. p.Select(v => logX ? Math.Log(v.X) : v.X)], ys = [.. p.Select(v => logY ? Math.Log(v.Y) : v.Y)];
        if (Solve(xs, ys, order, fixedAt) is not var (middle, size, own))
        {
            return null;
        }
        double Inner(double x)
        {
            var u = (x - middle) / size;
            var sum = 0.0;
            for (var i = own.Length - 1; i >= 0; i--)
            {
                sum = (sum * u) + own[i];
            }
            return sum;
        }
        Func<double, double> at = trend.Kind switch
        {
            TrendKind.Exponential => x => Math.Exp(Inner(x)), TrendKind.Power => x => x > 0 ? Math.Exp(Inner(Math.Log(x))) : double.NaN, TrendKind.Logarithmic => x => x > 0 ? Inner(Math.Log(x)) : double.NaN, _ => Inner,
        };
        var numbers = Plain(own, middle, size);
        if (logY)
        {
            numbers[0] = Math.Exp(numbers[0]);
        }
        var (first, last) = (p.Min(v => v.X) - Math.Max(0, trend.Backward), p.Max(v => v.X) + Math.Max(0, trend.Forward));
        return new TrendFit(trend, at)
        {
            Numbers = numbers,
            Range = (logX && first <= 0 ? p.Min(v => v.X) : first, last),
            Fit = FitOf(p, at, trend is { Kind: TrendKind.Linear, Intercept: 0 }),
        };
    }

    /// <summary>Averages stand at the last of the values they are taken of. Empty places are left out of an average, and it goes on over them.</summary>
    private static TrendFit? Average(ChartTrend trend, IReadOnlyList<(double X, double? Y)> points)
    {
        var period = Math.Clamp(trend.Period, 2, 255);
        var all = new List<(double X, double Y)>();
        for (var i = period - 1; i < points.Count; i++)
        {
            var (sum, count) = (0.0, 0);
            for (var k = i - period + 1; k <= i; k++)
            {
                if (points[k].Y is { } y && double.IsFinite(y))
                {
                    (sum, count) = (sum + y, count + 1);
                }
            }
            if (count > 0 && double.IsFinite(points[i].X) && double.IsFinite(sum))
            {
                all.Add((points[i].X, sum / count));
            }
        }
        return all.Count == 0 ? null : new TrendFit(trend, null) { Points = all, Range = (all.Min(p => p.X), all.Max(p => p.X)) };
    }

    /// <summary>
    /// Excel tells how well the values and those of the curve go together (the square of their correlation), except for a straight
    /// line made to go through zero: there it compares with zero, not with the average.
    /// </summary>
    private static double? FitOf(List<(double X, double Y)> points, Func<double, double> at, bool throughZero)
    {
        double[] y = [.. points.Select(p => p.Y)], f = [.. points.Select(p => at(p.X))];
        if (Array.Exists(f, v => !double.IsFinite(v)))
        {
            return null;
        }
        if (throughZero)
        {
            var whole = y.Sum(v => v * v);
            return whole > 0 ? 1 - (y.Zip(f, (a, b) => (a - b) * (a - b)).Sum() / whole) : null;
        }
        double my = y.Average(), mf = f.Average(), yy = 0, ff = 0, yf = 0;
        for (var i = 0; i < y.Length; i++)
        {
            yy += (y[i] - my) * (y[i] - my);
            ff += (f[i] - mf) * (f[i] - mf);
            yf += (y[i] - my) * (f[i] - mf);
        }
        // Values that are all the same are met exactly.
        return yy <= 0 ? 1 : ff <= 0 || !double.IsFinite(yf) ? 0 : Math.Clamp(yf / yy * (yf / ff), 0, 1);
    }

    /// <summary>
    /// The least squares, worked out in x moved to its middle and made small: days are numbers like 46 000, and their powers would
    /// leave nothing of the differences. The columns are made independent of each other one after the other (Gram and Schmidt, twice).
    /// </summary>
    private static (double Middle, double Size, double[] Own)? Solve(double[] x, double[] y, int order, double? fixedAt)
    {
        // A curve that has to cross the axis at zero is counted from zero.
        var middle = fixedAt is null ? (x.Min() / 2) + (x.Max() / 2) : 0;
        var size = x.Max(v => Math.Abs(v - middle));
        if (!(size > 0) || !double.IsFinite(size))
        {
            return null;
        }
        var first = fixedAt is null ? 0 : 1;
        var n = order + 1 - first;
        var columns = Enumerable.Range(first, n).Select(k => x.Select(v => Math.Pow((v - middle) / size, k)).ToArray()).ToArray();
        double[] rest = [.. y.Select(v => v - (fixedAt ?? 0))];
        static double Dot(double[] a, double[] b) => a.Zip(b, (p, q) => p * q).Sum();
        var r = new double[n, n];
        var q = new double[n];
        for (var j = 0; j < n; j++)
        {
            for (var again = 0; again < 2; again++)
            {
                for (var i = 0; i < j; i++)
                {
                    var part = Dot(columns[i], columns[j]);
                    r[i, j] += part;
                    for (var k = 0; k < x.Length; k++)
                    {
                        columns[j][k] -= part * columns[i][k];
                    }
                }
            }
            var length = Math.Sqrt(Dot(columns[j], columns[j]));
            if (!(length > 1e-12) || !double.IsFinite(length))
            {
                return null;
            }
            r[j, j] = length;
            for (var k = 0; k < x.Length; k++)
            {
                columns[j][k] /= length;
            }
            q[j] = Dot(columns[j], rest);
            for (var k = 0; k < x.Length; k++)
            {
                rest[k] -= q[j] * columns[j][k];
            }
        }
        var own = new double[order + 1];
        own[0] = fixedAt ?? 0;
        for (var j = n - 1; j >= 0; j--)
        {
            var sum = q[j];
            for (var i = j + 1; i < n; i++)
            {
                sum -= r[j, i] * own[i + first];
            }
            own[j + first] = sum / r[j, j];
        }
        return Array.TrueForAll(own, double.IsFinite) ? (middle, size, own) : null;
    }

    /// <summary>The numbers of the same curve in x itself.</summary>
    private static double[] Plain(double[] own, double middle, double size)
    {
        var plain = new double[own.Length];
        // (…(a3·u + a2)·u + a1)·u + a0 with u = (x − middle) / size, multiplied out.
        for (var i = own.Length - 1; i >= 0; i--)
        {
            for (var k = own.Length - 1; k >= 0; k--)
            {
                plain[k] = ((k > 0 ? plain[k - 1] : 0) - (plain[k] * middle)) / size;
            }
            plain[0] += own[i];
        }
        return plain;
    }

    // ---- In words ----

    /// <summary>The equation, and how well it fits, each in a line of its own; empty when neither is wanted.</summary>
    /// <param name="number">Writes a number; null for the usual way.</param>
    /// <param name="culture">The language of the workbook.</param>
    public string Words(CultureInfo culture, Func<double, string>? number = null)
    {
        var write = number ?? (v => Short(v, culture));
        var lines = new List<string>();
        if (Trend.ShowsEquation && Numbers.Count > 1)
        {
            lines.Add("y = " + Trend.Kind switch
            {
                TrendKind.Exponential => $"{write(Numbers[0])}·e^({write(Numbers[1])}x)",
                TrendKind.Power => $"{write(Numbers[0])}·x^{(Numbers[1] < 0 ? $"({write(Numbers[1])})" : write(Numbers[1]))}",
                TrendKind.Logarithmic => Sum([(Numbers[1], "·ln(x)"), (Numbers[0], "")], write),
                _ => Sum([.. Numbers.Select((v, i) => (v, i switch { 0 => "", 1 => "x", _ => "x" + "²³⁴⁵⁶"[i - 2] })).Reverse()], write),
            });
        }
        if (Trend.ShowsFit && Fit is { } fit)
        {
            lines.Add("R² = " + write(fit));
        }
        return string.Join("\n", lines);
    }

    private static string Sum(IReadOnlyList<(double Number, string With)> parts, Func<double, string> write)
    {
        var text = "";
        foreach (var (v, with) in parts)
        {
            var size = write(Math.Abs(v));
            if (v == 0 && (text.Length > 0 || with.Length > 0))
            {
                continue;
            }
            text += text.Length == 0 ? (v < 0 ? "−" : "") + size + with : (v < 0 ? " − " : " + ") + size + with;
        }
        return text.Length > 0 ? text : "0";
    }

    /// <summary>Five figures are enough to be read; very small numbers in powers of ten.</summary>
    private static string Short(double v, CultureInfo culture)
    {
        var size = Math.Abs(v);
        return size > 0 && size < 0.0005 || size >= 1e9 ? v.ToString("0.###E+00", culture) : Math.Round(v, Math.Clamp(4 - (int)Math.Floor(Math.Log10(Math.Max(size, 0.1))), 0, 4)).ToString("0.####", culture);
    }
}
