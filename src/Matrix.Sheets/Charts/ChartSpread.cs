// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Charts;

/// <summary>One box: how the values of a name are spread.</summary>
/// <param name="Count">How many values there are.</param>
/// <param name="Low">The end of the lower whisker: the smallest value that is not far from the others.</param>
/// <param name="First">A quarter of the values is below this.</param>
/// <param name="Middle">Half of them is.</param>
/// <param name="Third">Three quarters are.</param>
/// <param name="High">The end of the upper whisker.</param>
/// <param name="Mean">Their average.</param>
/// <param name="Far">Those farther from the box than one and a half times its height, from the smallest on.</param>
/// <param name="Near">All others.</param>
public sealed record BoxStats(int Count, double Low, double First, double Middle, double Third, double High, double Mean, IReadOnlyList<double> Far, IReadOnlyList<double> Near)
{
    public double Least => Math.Min(Low, Far.Count > 0 ? Far[0] : Low);

    public double Most => Math.Max(High, Far.Count > 0 ? Far[^1] : High);

    /// <param name="values">The values, in any order.</param>
    /// <param name="inclusive">As QUARTILE.INC does it, not as QUARTILE.EXC.</param>
    /// <returns>Null when there are none.</returns>
    public static BoxStats? Of(IEnumerable<double> values, bool inclusive)
    {
        List<double> all = [.. values.Where(double.IsFinite).Order()];
        if (all.Count == 0)
        {
            return null;
        }
        // Where there are too few for a quarter, Excel takes the smallest or the largest one (measured on 2026-12-28).
        double Quarter(int q)
        {
            var place = inclusive ? (q / 4.0 * (all.Count - 1)) + 1 : q / 4.0 * (all.Count + 1);
            var before = (int)Math.Floor(place);
            return before < 1 ? all[0] : before >= all.Count ? all[^1] : all[before - 1] + ((place - before) * (all[before] - all[before - 1]));
        }
        var (first, middle, third) = (Quarter(1), Quarter(2), Quarter(3));
        var reach = 1.5 * (third - first);
        bool IsFar(double v) => v < first - reach || v > third + reach;
        List<double> near = [.. all.Where(v => !IsFar(v))], far = [.. all.Where(IsFar)];
        var sum = all.Sum();
        // Numbers can be too large to be added up.
        var mean = double.IsFinite(sum) ? sum / all.Count : all.Sum(v => v / all.Count);
        return near.Count == 0 ? null : new BoxStats(all.Count, near[0], first, middle, third, near[^1], mean, far, near);
    }

    /// <summary>The series with a box for every name in the place of its values; the value of each is the one in the middle.</summary>
    /// <param name="s">The series as the cells have it.</param>
    /// <param name="names">All names there are, in the order in which they come first; empty when there are none: then everything is one box.</param>
    internal static SeriesData Of(SeriesData s, IReadOnlyList<CellValue> names)
    {
        var places = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < names.Count; i++)
        {
            places.TryAdd(names[i].ToString(), i);
        }
        var lists = new List<double>[Math.Max(1, names.Count)];
        var formats = new string?[names.Count];
        for (var i = 0; i < Math.Max(s.Items.Count, s.Categories.Count); i++)
        {
            var place = names.Count == 0 ? 0 : i < s.Categories.Count && places.TryGetValue(s.Categories.Values[i].ToString(), out var at) ? at : -1;
            if (place < 0)
            {
                continue;
            }
            if (names.Count > 0)
            {
                formats[place] ??= s.Categories.Formats[i];
            }
            if (i < s.Items.Count && s.Items.Values[i] is { IsNumber: true } v)
            {
                (lists[place] ??= []).Add(v.Number);
            }
        }
        List<BoxStats?> boxes = [.. lists.Select(l => l is null ? null : Of(l, s.Series.Box.Inclusive))];
        var format = s.Items.Values.Select((v, i) => (v, i)).FirstOrDefault(p => p.v.IsNumber) is { v.IsNumber: true, i: var known } ? s.FormatAt(known) : "General";
        return s with
        {
            Boxes = boxes,
            Values = [.. boxes.Select(b => b?.Middle)],
            Items = new ChartItems([.. boxes.Select(b => b is null ? CellValue.Empty : (CellValue)b.Middle)], [.. boxes.Select(_ => format)], true),
            Passed = new HashSet<int>(),
            Categories = names.Count == 0 ? ChartItems.None : new ChartItems(names, [.. formats.Select(f => f ?? "General")], true),
        };
    }

    /// <summary>The names of all series, each once.</summary>
    internal static List<CellValue> NamesOf(IEnumerable<SeriesData> series)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var names = new List<CellValue>();
        foreach (var v in series.SelectMany(s => s.Categories.Values.Take(s.Items.Count)))
        {
            if (seen.Add(v.ToString()) && names.Count < 200_000)
            {
                names.Add(v);
            }
        }
        // A column without a single name says nothing.
        return names.TrueForAll(n => n.IsEmpty) ? [] : names;
    }
}
