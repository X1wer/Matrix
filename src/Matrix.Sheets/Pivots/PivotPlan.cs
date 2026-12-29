// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Xml.Linq;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Pivots;

/// <summary>A column the results are arranged by; days may be put together by month (of each year), by week or by year, numbers by ranges.</summary>
/// <param name="Column">Its number in the list, from 0.</param>
/// <param name="Step">How much belongs to one range, or how many days to one group (7: weeks); 0 for all others.</param>
public sealed record PivotBy(int Column, PivotUnit? Unit = null, double Step = 0)
{
    /// <summary>The name of a field with groups the user has put together from the entries of the column; null for the entries themselves.</summary>
    public string? Hand { get; init; }

    /// <summary>Months or quarters without their years: the Januaries of all years are one.</summary>
    public bool Alone { get; init; }

    internal bool IsSound => Hand is not null ? Unit is null && Step == 0 && !Alone && Hand.Length > 0 : (!Alone || Unit is PivotUnit.Months or PivotUnit.Quarters) && Unit switch
    {
        PivotUnit.Days => Step == 0 || Step is >= 2 and <= 100_000 && Step == Math.Floor(Step), PivotUnit.Ranges => Step is > 0 and < 1e15, _ => Step == 0,
    };

    /// <summary>What stands in the file for it: months and quarters are always those of their year, unless they stand alone.</summary>
    internal IEnumerable<PivotBy> Parts => Unit is PivotUnit.Months or PivotUnit.Quarters && !Alone ? [this with { Unit = PivotUnit.Years }, this] : [this];
}

/// <summary>What is worked out: the sum of a column, the number of its entries…</summary>
/// <param name="Column">Its number in the list; -1 for a calculated field.</param>
/// <param name="Show">How it is shown: as it is, or for example as a part of the whole. What goes from item to item goes along the last field down.</param>
public sealed record PivotAsk(int Column, PivotFunction Function = PivotFunction.Sum, PivotShow Show = PivotShow.Plain)
{
    /// <summary>The name of a calculated field.</summary>
    public string? Own { get; init; }

    /// <summary>What it is held against, when that is not the usual (the line before, along the last field down).</summary>
    public PivotBase? Base { get; init; }
}

/// <summary>What a result is held against: along which field, and which of its items.</summary>
/// <param name="Item">The name of the item; null for the one before, or the next one.</param>
public sealed record PivotBase(PivotBy Along, string? Item = null, bool Next = false);

/// <summary>Only so many of the first field down, by the first result: the largest or the smallest ones.</summary>
public sealed record PivotTop(int Count, bool Smallest = false);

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

    public PivotTop? Top { get; init; }

    /// <summary>The names of several results stand one below the other, not side by side.</summary>
    public bool ValuesDown { get; init; }

    /// <summary>How many of the fields (those of the years among them) stand before the names of the results; null: all of them.</summary>
    public int? ValuesAt { get; init; }

    /// <summary>
    /// What stands under each group of a field, where it is not the usual total: nothing, or totals of their own kinds. Null leaves all as it is; the years of a column by month are named by the unit
    /// years.
    /// </summary>
    public IReadOnlyDictionary<PivotBy, IReadOnlyList<PivotFunction>>? Totals { get; init; }

    /// <summary>The table has an order <see cref="LargestFirst"/> cannot say; it stays.</summary>
    public bool KeepsOrder { get; init; }

    /// <summary>The table has conditions <see cref="Top"/> cannot say ("begins with F", "above 1000"); they stay as long as what they are about is there.</summary>
    public bool KeepsFilters { get; init; }

    /// <summary>What the panel has no words for and a macro asks for; null when nobody has.</summary>
    internal PivotLook? Look { get; init; }

    public bool Uses(int column) => Rows.Concat(Columns).Concat(Filters).Any(b => b.Column == column);
}

/// <summary>A group the user has put together, with the names of its items.</summary>
public sealed record PivotParty(string Name, IReadOnlyList<string> Items);

/// <summary>A field with groups put together by hand.</summary>
/// <param name="Column">The name of the column whose entries are put together.</param>
/// <param name="Alone">The entries that are in no group.</param>
public sealed record PivotHand(string Name, string Column, IReadOnlyList<PivotParty> Groups, IReadOnlyList<string> Alone);

/// <summary>A field that is worked out from the sums of others.</summary>
/// <param name="Formula">As the user would type it.</param>
/// <param name="IsShown">The table shows it at the moment.</param>
public sealed record PivotOwnField(string Name, string Formula, bool IsShown);

/// <summary>An item to choose from, as the table names it.</summary>
public sealed record PivotChoice(string Name, bool Hidden)
{
    /// <summary>Which of the entries of its field it is; two of them may have the same name.</summary>
    public int Place { get; init; }
}

/// <summary>Where a field stands in a pivot table; in a chart of it these are the filters, the names of the points, and the series.</summary>
public enum PivotLeverPlace { Above, Down, Across }

/// <summary>A field of a pivot table whose items can be chosen.</summary>
/// <param name="Field">What the table calls it.</param>
/// <param name="Items">How many items there are.</param>
/// <param name="Hidden">How many of them are left out.</param>
public sealed record PivotLever(string Field, PivotLeverPlace Place, int Items, int Hidden)
{
    /// <summary>A condition ("only the largest") lets through some of them only.</summary>
    public bool HasCondition { get; init; }

    public bool IsFiltered => Hidden > 0 || HasCondition;
}

/// <summary>A group of a pivot table with something below it.</summary>
/// <param name="Field">What the table calls the field.</param>
/// <param name="Folded">What belongs to it is folded away.</param>
public sealed record PivotFold(string Field, string Item, bool Folded);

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

    /// <summary>The names of fields whose condition ("above 1000") has gone, because what it was about is not in the table any more.</summary>
    public IReadOnlyList<string> Unfiltered { get; init; } = [];
}

/// <summary>How a macro of Excel wants a pivot table to look, beyond what is in it. Each part that is null stays as it is.</summary>
internal sealed record PivotLook
{
    /// <summary>What the table is called; only for a new one.</summary>
    public string? Name { get; init; }

    /// <summary>A row, and a column, with the totals of everything.</summary>
    public bool? TotalRow { get; init; }

    public bool? TotalColumn { get; init; }

    /// <summary>All fields down share one column, or each group has a line of its own; neither: a column for each and no such lines.</summary>
    public (bool Compact, bool Outline)? Form { get; init; }

    /// <summary>Names and formats of the values, by their places in the plan.</summary>
    public IReadOnlyDictionary<int, (string? Name, string? Format)> Values { get; init; } = new Dictionary<int, (string?, string?)>();

    /// <summary>How the items of a field are sorted: which way, and by which of the values; null for their own names.</summary>
    public IReadOnlyDictionary<PivotBy, (PivotOrder Order, int? Value)> Sorts { get; init; } = new Dictionary<PivotBy, (PivotOrder, int?)>();

    /// <summary>Made by a macro: the totals of the groups are called as Excel calls them.</summary>
    public bool SaysAsExcel { get; init; }

    /// <summary>There need not be any field down.</summary>
    public bool MayLackRows { get; init; }

    /// <summary>What was asked for before and is still to come true, and what is asked for now.</summary>
    public PivotLook Then(PivotLook next) => new()
    {
        Name = next.Name ?? Name, TotalRow = next.TotalRow ?? TotalRow, TotalColumn = next.TotalColumn ?? TotalColumn, Form = next.Form ?? Form, MayLackRows = MayLackRows || next.MayLackRows, SaysAsExcel = SaysAsExcel || next.SaysAsExcel,
        Values = next.Values.Count > 0 ? next.Values : Values, Sorts = Both(Sorts, next.Sorts),
    };

    private static Dictionary<TKey, TValue> Both<TKey, TValue>(IReadOnlyDictionary<TKey, TValue> a, IReadOnlyDictionary<TKey, TValue> b)
        where TKey : notnull
    {
        var all = new Dictionary<TKey, TValue>(a);
        foreach (var (key, value) in b)
        {
            all[key] = value;
        }
        return all;
    }
}
