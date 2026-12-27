// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Formats;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Charts;

/// <summary>Counts how many of the values fall into each step of a histogram, with the steps Excel chooses.</summary>
internal static class ChartSteps
{
    /// <summary>More steps than this cannot be told apart in any picture.</summary>
    internal const int Most = 500;

    /// <summary>The series with a number of values for every step in the place of the values themselves.</summary>
    public static SeriesData Of(SeriesData s, ChartBins bins, ChartData data)
    {
        if (bins.ByName)
        {
            return ByName(s, bins, data);
        }
        List<double> values = [.. s.Items.Values.Where(v => v.IsNumber && double.IsFinite(v.Number)).Select(v => v.Number)];
        var steps = Steps(values, bins);
        var counts = new int[steps.Count];
        foreach (var v in values)
        {
            // The first step that reaches so far; the ones at the ends have both of their ends with them.
            int first = 0, last = steps.Count - 1;
            while (first < last)
            {
                var middle = (first + last) / 2;
                (first, last) = (bins.FromBelow ? v < steps[middle].To : v <= steps[middle].To) ? (first, middle) : (middle + 1, last);
            }
            counts[first]++;
        }
        var format = FormatFor(s, steps);
        List<int> order = [.. Enumerable.Range(0, steps.Count)];
        if (bins.Sorted)
        {
            order = [.. order.Where(i => counts[i] > 0).OrderByDescending(i => counts[i])];
        }
        string Written(double v) => data.Text(v, format);
        string Name((double From, double To) p) => p switch
        {
            { From: double.NegativeInfinity, To: double.PositiveInfinity } => "",
            { From: double.NegativeInfinity } => (bins.FromBelow ? "< " : "≤ ") + Written(p.To),
            { To: double.PositiveInfinity } => (bins.FromBelow ? "≥ " : "> ") + Written(p.From),
            _ => $"{Written(p.From)} – {Written(p.To)}",
        };
        return s with
        {
            Items = Numbers(order.Select(i => (double)counts[i])),
            Values = [.. order.Select(i => (double?)counts[i])],
            Passed = new HashSet<int>(),
            Categories = new ChartItems([.. order.Select(i => (CellValue)Name(steps[i]))], [.. order.Select(_ => "General")], true),
            Steps = [.. order.Select(i => steps[i])],
        };
    }

    private static ChartItems Numbers(IEnumerable<double> values)
    {
        List<CellValue> all = [.. values.Select(v => (CellValue)v)];
        return new ChartItems(all, [.. all.Select(_ => "General")], true);
    }

    /// <summary>The steps from the smallest value to the largest: of the size (or number) that is wanted, or as Scott's rule has it.</summary>
    internal static List<(double From, double To)> Steps(List<double> values, ChartBins bins)
    {
        if (values.Count == 0)
        {
            return [];
        }
        double low = values.Min(), high = values.Max();
        double? under = bins.Under, over = bins.Over;
        if (under >= over)
        {
            (under, over) = (null, null);
        }
        double from = under ?? low, to = over ?? high;
        var steps = new List<(double From, double To)>();
        if (under is { } u)
        {
            steps.Add((double.NegativeInfinity, u));
        }
        if (to > from || under is null && over is null)
        {
            var spread = Math.Max(0, to - from);
            // The open steps at the ends count, too.
            var wanted = bins.Count is { } n ? Math.Clamp(n - (under is null ? 0 : 1) - (over is null ? 0 : 1), 1, Most) : (int?)null;
            var width = bins.Width ?? (wanted is { } parts ? spread / parts : Automatic(values));
            if (!(width > 0) || !double.IsFinite(width))
            {
                width = spread > 0 ? spread : 5;
            }
            var count = wanted ?? (int)Math.Clamp(Math.Ceiling((spread / width) - 1e-9), 1, Most);
            if (wanted is null && spread / width > Most)
            {
                width = spread / Most;
            }
            // A step of a chosen size ends where the open step begins, whatever is left of it.
            double At(int i) => Clean(from + (i * width), width);
            for (var i = 0; i < count; i++)
            {
                steps.Add((At(i), i == count - 1 && (over is not null || wanted is not null) ? to : At(i + 1)));
            }
            if (steps[^1].To < to)
            {
                steps[^1] = (steps[^1].From, to);
            }
        }
        if (over is { } o)
        {
            steps.Add((o, double.PositiveInfinity));
        }
        return steps;
    }

    /// <summary>Scott's rule: three and a half times the standard deviation, divided by the cube root of the number of values; two figures of it.</summary>
    internal static double Automatic(List<double> values)
    {
        if (values.Count < 2)
        {
            return 5;
        }
        var middle = values.Average();
        var width = 3.5 * Math.Sqrt(values.Sum(v => (v - middle) * (v - middle)) / (values.Count - 1)) / Math.Cbrt(values.Count);
        if (!(width > 0) || !double.IsFinite(width))
        {
            return 5;
        }
        var power = Math.Pow(10, Math.Floor(Math.Log10(width)) - 1);
        return power > 0 && double.IsFinite(power) ? Clean(Math.Round(width / power) * power, power) : width;
    }

    /// <summary>0.30000000000000004 becomes 0.3.</summary>
    private static double Clean(double v, double step)
    {
        var digits = 6 - (int)Math.Floor(Math.Log10(step));
        return digits is >= 0 and <= 15 ? Math.Round(v, digits) : v;
    }

    /// <summary>The number format of the cells, unless it would write two ends in the same way.</summary>
    private static string FormatFor(SeriesData s, List<(double From, double To)> steps)
    {
        var own = s.Items.Values.Select((v, i) => (v, i)).FirstOrDefault(p => p.v.IsNumber) is { v.IsNumber: true, i: var first } ? s.FormatAt(first) : "General";
        var format = NumberFormat.For(own);
        List<double> ends = [.. steps.SelectMany(p => (double[])[p.From, p.To]).Where(double.IsFinite).Distinct()];
        string Written(double v) => format.Format(v, System.Globalization.CultureInfo.InvariantCulture).Text;
        return own == "General" || format.IsDate || ends.Select(Written).Distinct().Count() == ends.Count && ends.TrueForAll(e => format.IsPercent || Same(Written(e), e)) ? own : "General";
    }

    /// <summary>What is written is the number itself, not one rounded.</summary>
    private static bool Same(string text, double v)
    {
        var digits = new string([.. text.Where(c => char.IsAsciiDigit(c) || c is '.')]);
        return double.TryParse(digits, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n) && Math.Abs(n - Math.Abs(v)) <= Math.Abs(v) * 1e-9;
    }

    /// <summary>The values of each name added up, the names in the order in which they come first.</summary>
    private static SeriesData ByName(SeriesData s, ChartBins bins, ChartData data)
    {
        var sums = new List<(string Name, double Sum)>();
        var places = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < s.Items.Count; i++)
        {
            if (s.Items.Values[i] is not { IsNumber: true } v)
            {
                continue;
            }
            var name = data.CategoryText(s.Categories, i);
            if (!places.TryGetValue(name, out var at))
            {
                places[name] = at = sums.Count;
                sums.Add((name, 0));
            }
            sums[at] = (name, sums[at].Sum + v.Number);
        }
        if (bins.Sorted)
        {
            sums = [.. sums.OrderByDescending(p => p.Sum)];
        }
        var formats = s.Items.Format;
        return s with
        {
            Items = new ChartItems([.. sums.Select(p => (CellValue)p.Sum)], [.. sums.Select(_ => formats)], true),
            Values = [.. sums.Select(p => (double?)p.Sum)],
            Passed = new HashSet<int>(),
            Categories = new ChartItems([.. sums.Select(p => (CellValue)p.Name)], [.. sums.Select(_ => "General")], true),
        };
    }
}
