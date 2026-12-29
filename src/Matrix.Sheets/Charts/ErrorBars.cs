// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Charts;

/// <summary>Error bars worked out for the values of a series.</summary>
/// <param name="Errors">What the file says of them.</param>
/// <param name="Ends">From where to where each of them goes, counted from the value itself; null where there is none.</param>
public sealed record ErrorBars(ChartErrors Errors, IReadOnlyList<(double From, double To)?> Ends)
{
    /// <summary>At which of its ends each of them has a short line: not where it begins.</summary>
    public IReadOnlyList<(bool From, bool To)> Caps { get; private init; } = [];

    /// <summary>
    /// As Excel does it (measured on 2026-12-28): deviations are taken around the average, not around each value; both they and the standard
    /// error are those of a sample. A percent is one of the value with its sign.
    /// </summary>
    /// <param name="errors">What the file says of them.</param>
    /// <param name="values">The values they belong to: the heights, or what lies across.</param>
    /// <param name="own">Reads the numbers of their own.</param>
    internal static ErrorBars Of(ChartErrors errors, IReadOnlyList<double?> values, Func<System.Xml.Linq.XElement?, IReadOnlyList<double?>> own)
    {
        List<double> known = [.. values.OfType<double>().Where(double.IsFinite)];
        double mean = known.Count > 0 ? known.Average() : 0, spread = known.Count > 1 ? Math.Sqrt(known.Sum(v => (v - mean) * (v - mean)) / (known.Count - 1)) : 0;
        var plus = errors.Kind == ErrorKind.Custom && errors.Plus ? own(errors.PlusXml) : [];
        var minus = errors.Kind == ErrorKind.Custom && errors.Minus ? own(errors.MinusXml) : [];
        // One number stands for all of them.
        static double At(IReadOnlyList<double?> list, int i) => list.Count == 1 ? list[0] ?? 0 : i < list.Count ? list[i] ?? 0 : 0;
        var ends = new (double, double)?[values.Count];
        var caps = new (bool, bool)[values.Count];
        for (var i = 0; i < ends.Length; i++)
        {
            if (values[i] is not { } v || !double.IsFinite(v))
            {
                continue;
            }
            var (middle, up, down) = errors.Kind switch
            {
                // Below zero "more" is further down.
                ErrorKind.Percent => (0, v * errors.Amount / 100, v * errors.Amount / 100),
                ErrorKind.Deviation => (mean - v, spread * errors.Amount, spread * errors.Amount),
                ErrorKind.Standard => (0, spread / Math.Sqrt(Math.Max(1, known.Count)), spread / Math.Sqrt(Math.Max(1, known.Count))),
                ErrorKind.Custom => (0, At(plus, i), At(minus, i)),
                _ => (0, errors.Amount, errors.Amount),
            };
            var (one, other) = (errors.Minus ? middle - down : middle, errors.Plus ? middle + up : middle);
            // Both begin in the middle: with a number below zero one of them goes the other way.
            var (from, to) = (Math.Min(middle, Math.Min(one, other)), Math.Max(middle, Math.Max(one, other)));
            if ((from != to) && double.IsFinite(from) && double.IsFinite(to))
            {
                ends[i] = (from, to);
                caps[i] = (from < middle, to > middle);
            }
        }
        return new ErrorBars(errors, ends) { Caps = caps };
    }

    /// <summary>How long the bar of a value is, below it and above it.</summary>
    public (double Down, double Up)? At(int i) => i >= 0 && i < Ends.Count && Ends[i] is var (from, to) ? (-from, to) : null;

    /// <summary>The numbers the cells hold, for bars with lengths of their own; those of rows that are hidden are passed over together with the values beside them, as in Excel (measured on 2026-12-28).</summary>
    internal static IReadOnlyList<double?> Read(System.Xml.Linq.XElement? holder, Sheet home, bool visibleOnly) => [.. ChartData.Read(holder, home, visibleOnly).Values.Take(100_000).Select(v => v.IsNumber && double.IsFinite(v.Number) ? v.Number : (double?)null)];
}
