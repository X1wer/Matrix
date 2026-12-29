// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Pivots;

namespace Matrix.Tests;

/// <summary>Ways to arrange the pivot tables of the samples (pivots.ps1) in another way; null where a way does not go with a table.</summary>
internal static class PivotArranging
{
    private static readonly PivotBy Group = new(1), Shop = new(2), Kind = new(5);
    private static readonly PivotAsk Pieces = new(4, PivotFunction.Average), Weight = new(6);

    private static PivotBy? Free(PivotPlan plan) => new[] { Kind, Shop, Group }.FirstOrDefault(b => !plan.Uses(b.Column));

    internal static readonly (string Way, Func<PivotPlan, PivotSource, PivotPlan?> Change)[] Ways =
    [
        ("same", (p, _) => p),
        ("changed", (p, _) => p),
        ("another row", (p, _) => Free(p) is { } b ? p with { Rows = [.. p.Rows, b] } : null),
        ("another above", (p, _) => Free(p) is { } b ? p with { Rows = [b, .. p.Rows] } : null),
        ("a row less", (p, _) => p.Rows.Count > 1 ? p with { Rows = [.. p.Rows.SkipLast(1)] } : null),
        ("across", (p, _) => p.Columns.Count == 0 ? Free(p) is { } b ? p with { Columns = [b] } : null : p with { Columns = [] }),
        ("turned", (p, _) => p.Columns.Count > 0 && p.Rows.Count > 0 ? p with { Rows = p.Columns, Columns = p.Rows } : null),
        ("filtered", (p, _) => Free(p) is { } b ? p with { Filters = [.. p.Filters, b], Hidden = new Dictionary<PivotBy, IReadOnlySet<string>>(p.Hidden) { [b] = new HashSet<string> { b == Kind ? "x" : b == Shop ? "Mall" : "Fun" } } } : null),
        ("another value", (p, _) => p with { Values = [.. p.Values, p.Values.Contains(Pieces) ? Weight : Pieces] }),
        ("values down", (p, _) => p.Values.Count == 1 ? p with { Values = [.. p.Values, Weight], ValuesDown = true } : p with { ValuesDown = !p.ValuesDown, ValuesAt = null }),
        ("values first", (p, _) => p with { Values = p.Values.Count == 1 ? [.. p.Values, Weight] : p.Values, ValuesDown = true, ValuesAt = 0 }),
        ("largest first", (p, _) => p with { LargestFirst = true, KeepsOrder = false }),
        ("only three", (p, _) => p.Rows.Count > 0 ? p with { Top = new PivotTop(3), KeepsFilters = false } : null),
        ("own totals", (p, _) => p.Rows.Count > 1 ? p with { Totals = p.Rows.SkipLast(1).SelectMany(b => b.Parts).ToDictionary(b => b, _ => (IReadOnlyList<PivotFunction>)[PivotFunction.Sum, PivotFunction.Average]) } : null),
        ("no totals", (p, _) => p.Rows.Count > 1 ? p with { Totals = p.Rows.SelectMany(b => b.Parts).ToDictionary(b => b, _ => (IReadOnlyList<PivotFunction>)[]) } : null),
        ("own totals sorted", (p, _) => p.Rows.Count > 1 ? p with { LargestFirst = true, KeepsOrder = false, Totals = new Dictionary<PivotBy, IReadOnlyList<PivotFunction>> { [p.Rows[0].Parts.First()] = [PivotFunction.Average] } } : null),
        ("own totals top", (p, _) => p.Rows.Count > 1 ? p with { Top = new PivotTop(2), KeepsFilters = false, Totals = new Dictionary<PivotBy, IReadOnlyList<PivotFunction>> { [p.Rows[0].Parts.First()] = [PivotFunction.Max, PivotFunction.Average] } } : null),
        ("shown", (p, _) => p with { Values = [.. p.Values, Weight with { Show = PivotShow.PercentOfTotal }, Weight with { Show = PivotShow.RunningTotal }] }),
    ];
}
