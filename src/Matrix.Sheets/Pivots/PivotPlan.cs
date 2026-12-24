// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Xml.Linq;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Pivots;

/// <summary>A column the results are arranged by; days may be put together by month (of each year) or by year.</summary>
/// <param name="Column">Its number in the list, from 0.</param>
public sealed record PivotBy(int Column, PivotUnit? Unit = null);

/// <summary>What is worked out: the sum of a column, the number of its entries…</summary>
public sealed record PivotAsk(int Column, PivotFunction Function = PivotFunction.Sum);

/// <summary>What the user wants a pivot table to show.</summary>
public sealed record PivotPlan
{
    public IReadOnlyList<PivotBy> Rows { get; init; } = [];

    public IReadOnlyList<PivotBy> Columns { get; init; } = [];

    /// <summary>The filters above the table.</summary>
    public IReadOnlyList<PivotBy> Filters { get; init; } = [];

    public IReadOnlyList<PivotAsk> Values { get; init; } = [];

    /// <summary>What is left out, by the names of the items; the years of a column by month are named by the unit years.</summary>
    public IReadOnlyDictionary<PivotBy, IReadOnlySet<string>> Hidden { get; init; } = new Dictionary<PivotBy, IReadOnlySet<string>>();

    /// <summary>The rows with the largest results come first.</summary>
    public bool LargestFirst { get; init; }

    public bool Uses(int column) => Rows.Concat(Columns).Concat(Filters).Any(b => b.Column == column);
}

/// <summary>An item to choose from, as the table names it.</summary>
public sealed record PivotChoice(string Name, bool Hidden);

/// <summary>A pivot table before it is made: the texts of its first cells.</summary>
/// <param name="Cells">Row by row; null where nothing stands.</param>
/// <param name="Numbers">Which of them are results.</param>
/// <param name="Rows">How many rows there are in all.</param>
/// <param name="Columns">How many columns there are in all.</param>
public sealed record PivotPreview(string[,] Cells, bool[,] Numbers, bool[] Strong, int Rows, int Columns);

/// <summary>The list a pivot table is made from.</summary>
/// <param name="Xml">How the cache names it.</param>
public sealed record PivotSource(Sheet Sheet, Area Area, IReadOnlyList<string> Names, TableInfo? Table)
{
    internal XElement? Xml { get; init; }

    /// <summary>So many rows have been added below the ones the pivot table knew of.</summary>
    public int Grown { get; init; }

    public string Place => Table?.Name ?? A1.Range(Area);
}

/// <summary>What has been done: where the table is now, and by how many rows its list has grown.</summary>
public sealed record PivotDone(PivotTable Table, int Grown)
{
    /// <summary>Items that are new in the list but left out, because the table shows chosen ones only and is set to stay so.</summary>
    public IReadOnlyList<string> Unseen { get; init; } = [];
}
