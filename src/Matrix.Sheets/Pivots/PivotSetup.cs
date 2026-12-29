// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Pivots;

/// <summary>What is worked out from the values of a group; the names are those of the file.</summary>
public enum PivotFunction { Sum, Count, Average, Max, Min, Product, CountNums, StdDev, StdDevp, Var, Varp }

/// <summary>In what way a result is shown: as it is, or beside other results of the table.</summary>
public enum PivotShow
{
    Plain, PercentOfTotal, PercentOfColumn, PercentOfRow, PercentOfParentRow, PercentOfParentColumn, PercentOfParent, DifferenceFrom, PercentOf, PercentDifferenceFrom, RunningTotal, PercentOfRunningTotal, RankAscending, RankDescending, Index,
}

public enum PivotOrder { Manual, Ascending, Descending }

/// <summary>An item of a field in the order the table shows them; <see cref="Item"/> is its number among the values.</summary>
internal sealed record PivotEntry(int Item)
{
    public bool Hidden { get; init; }

    /// <summary>No row has it any more; it is kept because it may come back.</summary>
    public bool Missing { get; init; }

    /// <summary>What belongs to it is folded away.</summary>
    public bool Folded { get; init; }

    /// <summary>What the user calls it.</summary>
    public string? Caption { get; init; }

    /// <summary>Worked out from other items; no row of the data has it.</summary>
    public bool Calculated { get; init; }
}

/// <summary>By which results the items of a field are sorted: those of a value, in the total or in one column (or row) only.</summary>
/// <param name="At">The fields across and the places of their items on the way to that column.</param>
internal sealed record PivotSort(int Value, IReadOnlyList<(int Field, int Place)> At);

/// <summary>An item worked out from others of its field.</summary>
/// <param name="Item">Its number among the values of the field.</param>
/// <param name="Parts">For each name in the formula the number of the item it means.</param>
internal sealed record PivotCalculatedItem(int Field, int Item, PivotFormula Formula, IReadOnlyList<int> Parts);

/// <summary>A field: a column of the data, or its days put together.</summary>
internal sealed record PivotField
{
    /// <summary>Its number among the fields.</summary>
    public required int Number { get; init; }

    /// <summary>The name of the column.</summary>
    public required string Source { get; init; }

    /// <summary>What it is called in the table.</summary>
    public required string Name { get; init; }

    /// <summary>The column of the data; for days put together that of the days, for a calculated field -1.</summary>
    public required int Column { get; init; }

    /// <summary>It stands beside the columns of the list: days or items of one of them put together, or a calculated field.</summary>
    public bool IsBeside { get; init; }

    /// <summary>What a calculated field is worked out from.</summary>
    public PivotFormula? Formula { get; init; }

    public PivotGroup? Group { get; init; }

    public bool Compact { get; init; } = true;

    public bool Outline { get; init; } = true;

    public bool SubtotalTop { get; init; } = true;

    /// <summary>The usual one: the total that is worked out as the results are.</summary>
    internal static readonly IReadOnlyList<PivotFunction?> UsualSubtotal = [null];

    /// <summary>What stands under each group of the field; null is the usual total.</summary>
    public IReadOnlyList<PivotFunction?> Subtotals { get; init; } = UsualSubtotal;

    public bool Subtotal => Subtotals.Count > 0;

    public bool HasOwnSubtotals => Subtotals.Any(f => f is not null);

    /// <summary>What the total is called; a "?" in it stands for the name of the group.</summary>
    public string? SubtotalCaption { get; init; }

    /// <summary>An empty line follows each group.</summary>
    public bool BlankLine { get; init; }

    /// <summary>The name of the group stands in each of its lines.</summary>
    public bool Repeats { get; init; }

    /// <summary>Items without data are shown as well.</summary>
    public bool ShowsAll { get; init; }

    public PivotOrder Order { get; init; }

    /// <summary>Sorted by results, not by the names.</summary>
    public PivotSort? Sort { get; init; }

    /// <summary>With some items hidden, new ones are hidden as well.</summary>
    public bool HidesNew { get; init; }

    public IReadOnlyList<PivotEntry> Entries { get; init; } = [];

    /// <summary>How the days or numbers of a new field are written.</summary>
    public string? Format { get; init; }

    /// <summary>The number of that format in the file, for one that comes from there.</summary>
    public int? FormatNumber { get; init; }

    /// <summary>The next field goes into the same column, a little to the right.</summary>
    public bool SharesColumn => Compact && Outline;
}

internal sealed record PivotValue(int Field, string Name, PivotFunction Function, string? Format)
{
    /// <summary>The item before or after the one that is looked at.</summary>
    public const int Previous = 1048828, Next = 1048829;

    public XElement? Xml { get; init; }

    /// <summary>It has got another number format than the file says.</summary>
    public bool IsReformatted { get; init; }

    public PivotShow Show { get; init; }

    /// <summary>The field along which it is compared or added up.</summary>
    public int BaseField { get; init; }

    /// <summary>The place of the item it is compared with, or <see cref="Previous"/> or <see cref="Next"/>.</summary>
    public int BaseItem { get; init; }

    /// <summary>Goes from item to item of a field.</summary>
    public bool HasBase => Show is PivotShow.PercentOfParent or PivotShow.DifferenceFrom or PivotShow.PercentOf or PivotShow.PercentDifferenceFrom or PivotShow.RunningTotal or PivotShow.PercentOfRunningTotal or PivotShow.RankAscending or PivotShow.RankDescending;

    /// <summary>Is held against one item.</summary>
    public bool HasBaseItem => Show is PivotShow.DifferenceFrom or PivotShow.PercentOf or PivotShow.PercentDifferenceFrom;
}

/// <summary>A filter above the table; <see cref="Entry"/> is the one item it lets through, by its place.</summary>
internal sealed record PivotPage(int Field, int? Entry);

/// <summary>
/// Everything a pivot table says about itself, as far as this program understands it. Reading refuses, with the reason,
/// whatever is not understood completely: such a table is shown and kept, but never worked out anew.
/// </summary>
internal sealed record PivotSetup
{
    public required IReadOnlyList<PivotField> Fields { get; init; }

    public required IReadOnlyList<int> Rows { get; init; }

    /// <summary>Without the one that stands for the values.</summary>
    public required IReadOnlyList<int> Columns { get; init; }

    public required IReadOnlyList<PivotPage> Pages { get; init; }

    public required IReadOnlyList<PivotValue> Values { get; init; }

    public IReadOnlyList<PivotFilter> Filters { get; init; } = [];

    public IReadOnlyList<PivotCalculatedItem> CalculatedItems { get; init; } = [];

    /// <summary>The names of the values stand down the side, not across.</summary>
    public bool ValuesDown { get; init; }

    /// <summary>Where the names of the values stand among the fields down or across; with one value they stand nowhere.</summary>
    public int ValuesAt { get; init; }

    /// <summary>The form of new fields, which tells how the first column is headed.</summary>
    public bool Compact { get; init; } = true;

    /// <summary>The names of the values take a line of their own, and share their column with what follows.</summary>
    public bool ValuesOutline { get; init; }

    public bool ValuesCompact { get; init; } = true;

    /// <summary>The names of the fields are shown.</summary>
    public bool Headings { get; init; } = true;

    /// <summary>The form of Excel 2003, with a line for fields across even when there are none.</summary>
    public bool Classic { get; init; }

    public bool Several => Values.Count > 1;

    /// <summary>What goes down or across, the names of the values (<see cref="PivotTable.Values"/>) among them.</summary>
    public IReadOnlyList<int> Axis(bool down)
    {
        var fields = down ? Rows : Columns;
        if (!Several || ValuesDown != down)
        {
            return fields;
        }
        var at = Math.Clamp(ValuesAt, 0, fields.Count);
        return [.. fields.Take(at), PivotTable.Values, .. fields.Skip(at)];
    }

    /// <summary>A column with the total of each row.</summary>
    public bool TotalColumn { get; init; } = true;

    /// <summary>A row with the total of each column.</summary>
    public bool TotalRow { get; init; } = true;

    /// <summary>With several values and no fields across: a row above their names that only says "Values".</summary>
    public bool ValuesRow { get; init; }

    /// <summary>Shown where a group has no data.</summary>
    public CellValue Missing { get; init; }

    /// <summary>What is missing is shown as if it were a result of nothing.</summary>
    public bool MissingIsNought { get; init; }

    /// <summary>Shown in place of errors.</summary>
    public string? ErrorText { get; init; }

    // ---- Reading ----

    private static readonly HashSet<string> TableAttributes =
    [
        "name", "cacheId", "applyNumberFormats", "applyBorderFormats", "applyFontFormats", "applyPatternFormats", "applyAlignmentFormats", "applyWidthHeightFormats", "autoFormatId", "dataCaption",
        "updatedVersion", "minRefreshableVersion", "createdVersion", "useAutoFormatting", "itemPrintTitles", "fieldPrintTitles", "indent", "outline", "outlineData", "compact", "compactData", "multipleFieldFilters",
        "rowHeaderCaption", "colHeaderCaption", "grandTotalCaption", "errorCaption", "showError", "missingCaption", "showMissing", "rowGrandTotals", "colGrandTotals", "dataPosition", "pageStyle", "pivotTableStyle",
        "vacatedStyle", "tag", "asteriskTotals", "showItems", "editData", "disableFieldList", "showCalcMbrs", "visualTotals", "showMultipleLabel", "showDataDropDown", "showDrill", "printDrill",
        "showMemberPropertyTips", "showDataTips", "enableWizard", "enableDrill", "enableFieldProperties", "preserveFormatting", "customListSort", "published", "immersive", "chartFormat", "showDropZones",
        "showEmptyRow", "showEmptyCol", "mdxSubqueries", "fieldListSortAscending", "dataOnRows", "gridDropZones", "showHeaders",
    ];

    // Settings that change the picture in a way this program does not do; the value is the one that is all right.
    private static readonly Dictionary<string, bool> TableFlags = new() { ["mergeItem"] = false, ["pageOverThenDown"] = false, ["subtotalHiddenItems"] = false };

    private static readonly HashSet<string> FieldAttributes =
    [
        "name", "axis", "dataField", "subtotalCaption", "showDropDowns", "hiddenLevel", "uniqueMemberProperty", "compact", "allDrilled", "numFmtId", "outline", "subtotalTop", "dragToRow", "dragToCol", "dragToPage", "dragToData",
        "dragOff", "multipleItemSelectionAllowed", "showAll", "insertPageBreak", "includeNewItemsInFilter", "itemPageCount", "sortType", "dataSourceSort", "nonAutoSortDefault", "defaultSubtotal", "showPropCell", "showPropTip",
        "showPropAsCaption", "defaultAttributeDrillState", "topAutoShow", "measureFilter", "insertBlankRow", "sumSubtotal", "countASubtotal", "avgSubtotal", "maxSubtotal", "minSubtotal", "productSubtotal", "countSubtotal", "stdDevSubtotal",
        "stdDevPSubtotal", "varSubtotal", "varPSubtotal",
        // By which result it was to be sorted, had Excel done it.
        "rankBy",
    ];

    private static readonly Dictionary<string, bool> FieldFlags = new() { ["autoShow"] = false, ["hideNewItems"] = false, ["serverField"] = false };

    /// <summary>The names of the subtotals in the file, in the order in which they stand under a group.</summary>
    private static readonly (string Name, PivotFunction Function)[] SubtotalNames =
    [
        ("sum", PivotFunction.Sum), ("countA", PivotFunction.Count), ("avg", PivotFunction.Average), ("max", PivotFunction.Max), ("min", PivotFunction.Min), ("product", PivotFunction.Product), ("count", PivotFunction.CountNums),
        ("stdDev", PivotFunction.StdDev), ("stdDevP", PivotFunction.StdDevp), ("var", PivotFunction.Var), ("varP", PivotFunction.Varp),
    ];

    internal static string SubtotalName(PivotFunction? f) => f is { } own ? SubtotalNames.First(n => n.Function == own).Name : "default";

    private static readonly HashSet<string> CacheAttributes =
    [
        "id", "invalid", "saveData", "refreshOnLoad", "optimizeMemory", "enableRefresh", "refreshedBy", "refreshedDate", "refreshedDateIso", "backgroundQuery", "missingItemsLimit", "createdVersion", "refreshedVersion",
        "minRefreshableVersion", "recordCount", "upgradeOnRefresh", "supportSubquery", "supportAdvancedDrill",
    ];

    internal static string Text(double n) => n.ToString("R", CultureInfo.InvariantCulture);

    internal static string? Text(XElement? e, string name) => e?.Attributes().FirstOrDefault(a => a.Name.LocalName == name && !a.IsNamespaceDeclaration)?.Value;

    internal static double? Real(XElement? e, string name) => double.TryParse(Text(e, name), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && double.IsFinite(n) ? n : null;

    internal static int? Number(XElement? e, string name) => int.TryParse(Text(e, name), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n) ? n : null;

    internal static bool Flag(XElement? e, string name, bool missing) => Text(e, name) is { } s ? s is "1" or "true" : missing;

    private static EditRefusedException Cannot(string why, params object[] args) => new("pivot.cannot." + why, args);

    /// <summary>An attribute that is neither harmless nor at its usual value.</summary>
    private static void Check(XElement e, HashSet<string> known, IReadOnlyDictionary<string, bool>? flags = null)
    {
        foreach (var a in e.Attributes())
        {
            // Other namespaces only carry numbers by which Office recognises its own elements.
            if (a.IsNamespaceDeclaration || a.Name.NamespaceName.Length > 0 && a.Name.LocalName is "uid" or "Ignorable" or "id")
            {
                continue;
            }
            if (!known.Contains(a.Name.LocalName) && !(flags?.TryGetValue(a.Name.LocalName, out var usual) == true && (a.Value is "1" or "true") == usual))
            {
                throw Cannot("setting", a.Name.LocalName);
            }
        }
    }

    public static PivotSetup Read(PivotTable table)
    {
        var xml = table.Xml;
        if (table is not { Cache: { } cache, CachePart: { } cachePart })
        {
            throw Cannot("noData");
        }
        CheckCache(cache);
        Check(xml, TableAttributes, TableFlags);
        if (Number(xml, "pageWrap") is > 0)
        {
            throw Cannot("setting", "pageWrap");
        }
        foreach (var e in xml.Elements())
        {
            switch (e.Name.LocalName)
            {
                case "location" or "pivotFields" or "rowFields" or "rowItems" or "colFields" or "colItems" or "pageFields" or "dataFields" or "formats" or "conditionalFormats" or "chartFormats" or "pivotTableStyleInfo" or "filters":
                    break;
                case "extLst":
                    CheckExtensions(e, "pivotTableDefinition", ["hideValuesRow", "enableEdit", "fillDownLabelsDefault", "calculatedMembersInFilters", "autoUpdate", "altText", "altTextSummary"], "enableEdit");
                    break;
                default:
                    throw Cannot("setting", e.Name.LocalName);
            }
        }

        var described = (table.Element("pivotFields")?.Elements() ?? []).ToList();
        var cached = (PivotData.Child(cache, "cacheFields")?.Elements() ?? []).ToList();
        if (described.Count != cached.Count || cached.Count == 0)
        {
            throw Cannot("setting", "pivotFields");
        }
        // Items that no row has: they are worked out from others.
        var calculated = (PivotData.Child(cache, "calculatedItems")?.Elements() ?? []).ToList();
        var fields = new List<PivotField>();
        var column = 0;
        for (var i = 0; i < cached.Count; i++)
        {
            var own = Flag(cached[i], "databaseField", true);
            fields.Add(ReadField(table, i, described[i], cached, own ? column : -1, calculated) with { IsBeside = !own });
            column += own ? 1 : 0;
        }
        // By their names they are found in the list again.
        if (cached.Where(c => Flag(c, "databaseField", true)).Select(c => TableInfo.Unescape(Text(c, "name") ?? "")).ToList() is var names && names.Distinct(StringComparer.OrdinalIgnoreCase).Count() != names.Count)
        {
            throw Cannot("items");
        }
        // Items put together belong to the column they stand in.
        for (var i = 0; i < fields.Count; i++)
        {
            var f = fields[i];
            if (f.Column < 0 && f.Formula is null)
            {
                var from = f.Group is { } g && g.Base >= 0 && g.Base < fields.Count && fields[g.Base] is { Column: >= 0 } b && Flag(cached[g.Base], "databaseField", true) && (g.ByHand ? b.Group is null : true) ? b.Column : throw Cannot("calculated");
                fields[i] = f with { Column = from };
            }
            else if (f.Group is { } own && own.Base != i)
            {
                throw Cannot("items");
            }
        }

        List<int> Axis(string name) => [.. (table.Element(name)?.Elements() ?? []).Select(e => Number(e, "x") ?? 0)];
        List<int> rows = Axis("rowFields"), columns = Axis("colFields");
        var values = (table.Element("dataFields")?.Elements() ?? []).Select(e => ReadValue(table, e, fields)).ToList();
        if (values.Count == 0)
        {
            throw Cannot("noValues");
        }
        // With several values their names stand somewhere, too.
        var down = rows.Contains(PivotTable.Values);
        var at = (down ? rows : columns).IndexOf(PivotTable.Values);
        if (down && columns.Contains(PivotTable.Values) || values.Count > 1 != at >= 0)
        {
            throw Cannot("valuesPlace");
        }
        (down ? rows : columns).Remove(PivotTable.Values);
        if (rows.Concat(columns).Any(f => f < 0 || f >= fields.Count || fields[f].Entries.Count == 0) || rows.Concat(columns).Distinct().Count() != rows.Count + columns.Count)
        {
            throw Cannot("setting", "rowFields");
        }
        if (AreOddTotals(fields, values, rows, columns))
        {
            throw Cannot("calculated");
        }
        var pages = new List<PivotPage>();
        foreach (var e in table.Element("pageFields")?.Elements() ?? [])
        {
            if (Number(e, "fld") is not { } f || f < 0 || f >= fields.Count || Number(e, "hier") is > 0 || Number(e, "item") is { } item && (item < 0 || item >= fields[f].Entries.Count) || e.Elements().Any(x => x.Name.LocalName != "extLst"))
            {
                throw Cannot("setting", "pageFields");
            }
            pages.Add(new PivotPage(f, Number(e, "item")));
        }
        var place = table.Element("location")!;
        var missing = Text(xml, "missingCaption");
        var setup = new PivotSetup
        {
            Fields = fields, Rows = rows, Columns = columns, Pages = pages, Values = values, ValuesDown = down, ValuesAt = Math.Max(0, at), Compact = Flag(xml, "compact", true), ValuesCompact = Flag(xml, "compactData", true), ValuesOutline = Flag(xml, "outlineData", false),
            Headings = Flag(xml, "showHeaders", true), Classic = Flag(xml, "gridDropZones", false),
            TotalColumn = Flag(xml, "rowGrandTotals", true), TotalRow = Flag(xml, "colGrandTotals", true), ValuesRow = values.Count > 1 && columns.Count == 0 && !down && Number(place, "firstDataRow") == 2,
            // Excel takes the text as if it were typed in: a dash alone is a nought.
            Missing = !Flag(xml, "showMissing", true) || missing == "-" ? 0.0 : missing is not { Length: > 0 } ? CellValue.Empty : double.TryParse(missing, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : TableInfo.Unescape(missing),
            MissingIsNought = !Flag(xml, "showMissing", true), ErrorText = Flag(xml, "showError", false) ? Text(xml, "errorCaption") ?? "" : null, Filters = [.. (table.Element("filters")?.Elements() ?? []).Select(PivotFilter.Read)],
        };
        foreach (var f in setup.Filters)
        {
            // Only a timeline works on a field that stands neither in the rows nor in the columns.
            if (f.Field < 0 || f.Field >= fields.Count || fields[f.Field].Column < 0 || !rows.Contains(f.Field) && !columns.Contains(f.Field) && !f.IsOfDays || f.Measure >= values.Count)
            {
                throw Cannot("filter");
            }
        }
        if (fields.Any(f => f.Sort is { } sort && sort.Value >= values.Count))
        {
            throw Cannot("sorting");
        }
        setup = OnlySliced(table, setup);
        return calculated.Count == 0 ? setup : setup with { CalculatedItems = ReadCalculatedItems(table, setup, cached, calculated) };
    }

    /// <summary>What fields leave out that are not shown only counts when a slicer or a timeline belongs to them.</summary>
    private static PivotSetup OnlySliced(PivotTable table, PivotSetup setup)
    {
        bool IsPlaced(int f) => setup.Rows.Contains(f) || setup.Columns.Contains(f) || setup.Pages.Any(p => p.Field == f);
        if (!setup.Fields.Any(f => !IsPlaced(f.Number) && f.Entries.Any(e => e.Hidden)) && setup.Filters.All(f => IsPlaced(f.Field)))
        {
            return setup;
        }
        var (byItem, byDay) = Slicers.BookSlicers.FieldsOf(table.Package, table.Sheet.SheetId, table.Name);
        return setup with
        {
            Fields = [.. setup.Fields.Select(f => IsPlaced(f.Number) || byItem.Contains(f.Source) || !f.Entries.Any(e => e.Hidden) ? f : f with { Entries = [.. f.Entries.Select(e => e with { Hidden = false })] })],
            Filters = [.. setup.Filters.Where(f => IsPlaced(f.Field) || byDay.Contains(setup.Fields[f.Field].Source))],
        };
    }

    /// <summary>Totals of their own kinds under calculated fields: Excel itself leaves half of them empty.</summary>
    internal static bool AreOddTotals(IReadOnlyList<PivotField> fields, IReadOnlyList<PivotValue> values, IReadOnlyList<int> rows, IReadOnlyList<int> columns) => values.Any(v => fields[v.Field].Formula is not null) && rows.Concat(columns).Any(f => fields[f].HasOwnSubtotals);

    /// <summary>The formulas of items that are worked out from others, in the order in which Excel works them out.</summary>
    private static List<PivotCalculatedItem> ReadCalculatedItems(PivotTable table, PivotSetup setup, List<XElement> cached, List<XElement> elements)
    {
        var all = new List<PivotCalculatedItem>();
        foreach (var made in FormulasOfItems(cached, elements))
        {
            // Where the table does not show the field, its items change nothing.
            if (setup.Rows.Contains(made.Field) || setup.Columns.Contains(made.Field))
            {
                all.Add(made);
            }
            else if (setup.Pages.Any(p => p.Field == made.Field) || setup.Fields.Any(f => f.Group is not null && f.Column == setup.Fields[made.Field].Column))
            {
                throw Cannot("calculated");
            }
        }
        return AreOddItems(setup, all) ? throw Cannot("calculated") : all;
    }

    /// <summary>Averages of such items would be anything but averages, and totals of their own were never seen with them.</summary>
    internal static bool AreOddItems(PivotSetup setup, IReadOnlyList<PivotCalculatedItem> items) => items.Count > 0
        && (setup.Values.Any(v => setup.Fields[v.Field].Formula is null && v.Function is not (PivotFunction.Sum or PivotFunction.Count or PivotFunction.CountNums or PivotFunction.Max or PivotFunction.Min)) || setup.Fields.Any(f => f.HasOwnSubtotals || f.ShowsAll));

    /// <summary>Where a result is held against the item before or after, Excel leaves all items in their usual order, whatever they should be sorted by.</summary>
    internal bool IsUnsorted => Values.Any(v => v.HasBaseItem && v.BaseItem >= PivotValue.Previous && (Rows.Contains(v.BaseField) || Columns.Contains(v.BaseField)));

    /// <summary>
    /// Settings that Excel does not work out sensibly, or not the same way twice, when they come together (measured with about 3500 tables): averages under groups turn into sums, results "from the line
    /// before" are held against the name of another value. A table that has come with such a thing is worked out as long as its cells say what is meant; a new one is not made.
    /// </summary>
    /// <param name="hasItems">The copy of the data has calculated items, shown or not.</param>
    /// <returns>The reasons, as the texts for them are called; what follows a "|" only tells them apart.</returns>
    internal static HashSet<string> Oddities(PivotSetup s, bool hasItems)
    {
        var odd = new HashSet<string>();
        var placed = s.Rows.Concat(s.Columns).Select(f => s.Fields[f]).ToList();
        var (isSorted, isFiltered) = (placed.Exists(f => f is { Sort: not null, Order: not PivotOrder.Manual }), s.Filters.Any(f => f.IsOfResults));
        if (hasItems)
        {
            // Each by itself: a table that has one of them does not get another.
            odd.UnionWith(new[] { (isSorted, "sorted " + string.Join(',', placed.Where(f => f.Sort is not null).Select(f => f.Source + s.Rows.Contains(f.Number)))), (isFiltered, "filtered"), (s.Values.GroupBy(v => v.Field).Any(g => g.Count() > 1), "twice"),
                (s.Values.Any(v => s.Fields[v.Field].Column is >= 0 and var c && placed.Concat(s.Pages.Select(p => s.Fields[p.Field])).Any(f => f.Column == c)), "both"),
                (s.CalculatedItems.Count > 0 && placed.Exists(f => f.Entries.Any(e => e.Hidden)), "hidden"),
                (s.Values.Any(v => s.Fields[v.Field].Formula is not null), "fields") }.Where(o => o.Item1).Select(o => "pivot.itemsBeside|" + o.Item2));
        }
        if (s.Rows.Any(f => s.Fields[f].HasOwnSubtotals) && s.Columns.Any(f => s.Fields[f].HasOwnSubtotals))
        {
            // Where a row and a column with totals of different kinds cross, it is anybody's guess which of them is meant.
            odd.Add("pivot.totalsAcross");
        }
        bool IsDeep(IReadOnlyList<int> fields, IReadOnlyList<int> others) => fields.Count > 1 && others.Count > 0 && s.Fields[fields[^1]].HasOwnSubtotals && fields.SkipLast(1).Any(f => s.Fields[f].HasOwnSubtotals);
        if (IsDeep(s.Rows, s.Columns) || IsDeep(s.Columns, s.Rows))
        {
            // The last column, that of all together, comes to nothing then.
            odd.Add("pivot.totalsDeep");
        }
        if (isSorted && isFiltered && (placed.Exists(f => f.HasOwnSubtotals) || s.Values.Any(v => v.Show == PivotShow.PercentOfRunningTotal) && placed.Exists(f => f.Subtotals.Count == 0)))
        {
            odd.Add("pivot.totalsBeside");
        }
        if (placed.Exists(f => f.Sort is { } sort && f.Order != PivotOrder.Manual && (s.Values[sort.Value].HasBaseItem || s.IsUnsorted)))
        {
            odd.Add("pivot.sortedByChange");
        }
        if (s is { Several: true, ValuesDown: true })
        {
            // From one line to the next Excel goes over the names of the values, too, unless it is the innermost field.
            if (s.Values.Any(v => v.Show == PivotShow.PercentOfParent || v.HasBase && s.Rows.Contains(v.BaseField) && (v.BaseField != s.Rows[^1] || v is { Show: PivotShow.PercentOfRunningTotal, Function: not (PivotFunction.Sum or PivotFunction.Count or PivotFunction.CountNums) })))
            {
                odd.Add("pivot.downAndChange");
            }
            if (s.Values.Any(v => v.Show == PivotShow.PercentOfParentRow) && s.Rows.Any(f => s.Fields[f].Entries.Any(e => e.Folded)))
            {
                odd.Add("pivot.downAndChange|folded");
            }
            var below = s.Rows.Skip(s.ValuesAt).ToHashSet();
            if (below.Any(f => s.Fields[f].HasOwnSubtotals || s.Filters.Any(x => x.IsOfResults && x.Field == f)))
            {
                odd.Add("pivot.namesFirst");
            }
        }
        return odd;
    }

    /// <summary>The items of a copy of the data that are worked out from others, whether a table shows them or not.</summary>
    internal static IEnumerable<PivotCalculatedItem> FormulasOfItems(IReadOnlyList<XElement> cached, IEnumerable<XElement> elements)
    {
        foreach (var e in elements)
        {
            if (Number(e, "field") is not null || e.Elements().ToList() is not [var area] || area.Elements().ToList() is not [var references] || references.Elements().ToList() is not [var reference] || reference.Elements().ToList() is not [var x]
                || Number(reference, "field") is not { } field || field < 0 || field >= cached.Count || Number(x, "v") is not { } item)
            {
                throw Cannot("calculated");
            }
            var names = (PivotData.Child(cached[field], "sharedItems")?.Elements() ?? []).Select(i => TableInfo.Unescape(Text(i, "v") ?? "")).ToList();
            var own = TableInfo.Unescape(Text(cached[field], "name") ?? "");
            var formula = PivotFormula.Read(TableInfo.Unescape(Text(e, "formula") ?? ""), n => string.Equals(n, own, StringComparison.OrdinalIgnoreCase));
            var parts = formula?.Names.Select(n => n.Item is null ? -1 : names.FindIndex(i => string.Equals(i, n.Item, StringComparison.OrdinalIgnoreCase))).ToList();
            if (parts is null || parts.Contains(-1) || item < 0 || item >= names.Count)
            {
                throw Cannot("calculated");
            }
            yield return new PivotCalculatedItem(field, item, formula!, parts);
        }
    }

    private static void CheckCache(XElement cache)
    {
        Check(cache, CacheAttributes, new Dictionary<string, bool> { ["tupleCache"] = false });
        if (!Flag(cache, "enableRefresh", true))
        {
            throw Cannot("disabled");
        }
        var source = PivotData.Child(cache, "cacheSource");
        if (Text(source, "type") != "worksheet" || PivotData.Child(source, "worksheetSource") is not { } from || from.Attributes().Any(a => a.Name.Namespace == Sheet.RelNs))
        {
            throw Cannot("outside");
        }
        foreach (var e in cache.Elements())
        {
            if (e.Name.LocalName == "calculatedMembers")
            {
                throw Cannot("calculated");
            }
            if (e.Name.LocalName == "extLst")
            {
                CheckExtensions(e, "pivotCacheDefinition", ["pivotCacheId", "slicerData", "supportSubqueryNonVisual", "supportSubqueryCalcMem", "supportAddCalcMems"], "");
            }
            else if (e.Name.LocalName is not ("cacheSource" or "cacheFields" or "calculatedItems"))
            {
                throw Cannot("setting", e.Name.LocalName);
            }
        }
    }

    /// <summary>What newer versions of Excel have added; some of it only looks after their own windows.</summary>
    private static void CheckExtensions(XElement list, string element, HashSet<string> known, params string[] mustBeOff)
    {
        foreach (var e in list.Elements().Elements())
        {
            // The newest ones describe the picture of the table once more (for its cached values and rich values).
            if (e.Name.LocalName is "pivotTableDefinition16" or "pivotCacheDefinition16" or "pivotTableUISettings" or "pivotCacheRichInfo" or "pivotVersions" or "pivotCacheAutoRefresh" or "cacheVersionInfo" or "dataSourceClean")
            {
                continue;
            }
            if (e.Name.LocalName != element || e.HasElements || e.Attributes().Any(a => !a.IsNamespaceDeclaration && !known.Contains(a.Name.LocalName)) || mustBeOff.Any(m => Flag(e, m, false)))
            {
                throw Cannot("setting", e.Name.LocalName);
            }
        }
    }

    private static PivotField ReadField(PivotTable table, int number, XElement e, List<XElement> cached, int column, List<XElement> calculated)
    {
        var cache = cached[number];
        PivotFormula? formula = null;
        if (Text(cache, "formula") is { } text)
        {
            bool IsField(string name) => cached.Any(c => string.Equals(TableInfo.Unescape(Text(c, "name") ?? ""), name, StringComparison.OrdinalIgnoreCase));
            formula = column < 0 && Text(e, "axis") is null ? PivotFormula.Read(TableInfo.Unescape(text), IsField) : null;
            if (formula is null || formula.Names.Any(n => n.Item is not null))
            {
                throw Cannot("calculated");
            }
        }
        foreach (var x in cache.Elements())
        {
            if (x.Name.LocalName is not ("sharedItems" or "fieldGroup" or "extLst"))
            {
                throw Cannot("setting", x.Name.LocalName);
            }
        }
        var source = TableInfo.Unescape(Text(cache, "name") ?? "");
        var name = Text(e, "name") is { Length: > 0 } own ? TableInfo.Unescape(own) : source;
        var group = PivotData.Child(cache, "fieldGroup") is { } g ? PivotGroup.Read(g, number, table, (Number(g, "base") ?? number) is >= 0 and var from && from < cached.Count ? PivotData.Child(cached[from], "sharedItems") : null) : null;
        if (column < 0 && group is null && formula is null)
        {
            throw Cannot("calculated");
        }
        var axis = Text(e, "axis");
        if (axis is null && PivotData.Child(e, "items") is null)
        {
            // Of a field that is not shown nothing matters. One that lists its items all the same has to go on listing all there are.
            return new PivotField { Number = number, Source = source, Name = name, Column = column, Group = group, Formula = formula, FormatNumber = Number(e, "numFmtId"), Compact = Flag(e, "compact", true), Outline = Flag(e, "outline", true) };
        }
        if (axis is not null)
        {
            Check(e, FieldAttributes, FieldFlags);
        }
        PivotSort? sort = null;
        var repeats = false;
        foreach (var x in e.Elements())
        {
            switch (x.Name.LocalName)
            {
                case "items":
                    break;
                case "autoSortScope" when axis is null:
                    break;
                case "autoSortScope":
                    sort = ReadSort(x, number);
                    break;
                case "extLst":
                    CheckExtensions(x, "pivotField", ["fillDownLabels", "ignore"], "ignore");
                    repeats = x.Descendants().Any(y => y.Name.LocalName == "pivotField" && Flag(y, "fillDownLabels", false));
                    break;
                default:
                    throw Cannot("setting", x.Name.LocalName);
            }
        }
        var count = group?.Items.Count ?? PivotData.Child(cache, "sharedItems")?.Elements().Count() ?? 0;
        // Marked in the cache, for all tables that share it.
        var made = group is not null || calculated.Count == 0 ? [] : (PivotData.Child(cache, "sharedItems")?.Elements() ?? []).Select((x, i) => (x, i)).Where(p => Flag(p.x, "f", false)).Select(p => p.i).ToHashSet();
        var subtotals = new List<PivotFunction?>();
        var entries = new List<PivotEntry>();
        foreach (var x in PivotData.Child(e, "items")?.Elements() ?? [])
        {
            if (Text(x, "t") is { } type && type != "data")
            {
                subtotals.Add(type == "default" ? null : SubtotalNames.Where(n => n.Name == type).Select(n => (PivotFunction?)n.Function).FirstOrDefault() ?? throw Cannot("subtotals", name));
                continue;
            }
            var item = Number(x, "x");
            if (subtotals.Count > 0 || item is null && Text(x, "x") is not null || (item ?? -1) < 0 || item >= count || Flag(x, "f", false) != made.Contains(item ?? -1) || x.Attributes().Any(a => a.Name.LocalName is not ("n" or "t" or "h" or "s" or "sd" or "f" or "m" or "c" or "x" or "d" or "e")))
            {
                throw Cannot("setting", "items");
            }
            entries.Add(new PivotEntry(item!.Value) { Hidden = Flag(x, "h", false), Missing = Flag(x, "m", false), Folded = !Flag(x, "sd", true), Caption = Text(x, "n") is { } n ? TableInfo.Unescape(n) : null, Calculated = made.Contains(item.Value) });
        }
        if (entries.Select(x => x.Item).Distinct().Count() != entries.Count)
        {
            throw Cannot("setting", "items");
        }
        // What the field says about its totals and what is listed among its items have to be the same.
        if (subtotals.Distinct().Count() != subtotals.Count || subtotals.Count > 1 && subtotals.Contains(null) || SubtotalNames.Any(n => Flag(e, n.Name + "Subtotal", false) != subtotals.Contains(n.Function)))
        {
            throw Cannot("subtotals", name);
        }
        return new PivotField
        {
            Number = number, Source = source, Name = name, Column = column, Group = group, Formula = formula, FormatNumber = Number(e, "numFmtId"), Compact = Flag(e, "compact", true), Outline = Flag(e, "outline", true), SubtotalTop = Flag(e, "subtotalTop", true),
            Subtotals = subtotals.Count == 0 && Flag(e, "defaultSubtotal", true) ? PivotField.UsualSubtotal : subtotals, SubtotalCaption = Text(e, "subtotalCaption") is { Length: > 0 } called ? TableInfo.Unescape(called) : null,
            BlankLine = Flag(e, "insertBlankRow", false), Repeats = repeats, ShowsAll = Flag(e, "showAll", true) && axis is "axisRow" or "axisCol",
            Order = Text(e, "sortType") switch { "ascending" => PivotOrder.Ascending, "descending" => PivotOrder.Descending, _ => PivotOrder.Manual }, Sort = sort,
            HidesNew = !Flag(e, "includeNewItemsInFilter", false), Entries = entries,
        };
    }

    /// <summary>Sorted by the results of one of the values: the totals, or those of one row or column.</summary>
    private static PivotSort ReadSort(XElement scope, int number)
    {
        int? value = null;
        var at = new List<(int, int)>();
        foreach (var r in PivotData.Child(PivotData.Child(scope, "pivotArea"), "references")?.Elements() ?? [])
        {
            var places = r.Elements().Where(e => e.Name.LocalName == "x").Select(e => Number(e, "v") ?? 0).ToList();
            if (Text(r, "field") is "4294967294" or "-2")
            {
                value = value is null && places is [var one] ? one : throw Cannot("sorting");
            }
            else if ((Number(r, "field") ?? throw Cannot("sorting")) is var field && field != number)
            {
                at.Add(places.Count == 1 && !Flag(r, "byPosition", false) && !Flag(r, "relative", false) ? (field, places[0]) : throw Cannot("sorting"));
            }
            else if (places.Count > 0)
            {
                throw Cannot("sorting");
            }
        }
        return new PivotSort(value is >= 0 ? value.Value : throw Cannot("sorting"), at);
    }

    private static PivotValue ReadValue(PivotTable table, XElement e, List<PivotField> fields)
    {
        if (Number(e, "fld") is not { } f || f < 0 || f >= fields.Count || fields[f].Column < 0 && fields[f].Formula is null || !Enum.TryParse<PivotFunction>(Text(e, "subtotal") ?? "sum", ignoreCase: true, out var function))
        {
            throw Cannot("setting", "dataFields");
        }
        // The newer ways of showing a result are told in an extension, for older versions would not know them.
        var newer = e.Elements().Where(x => x.Name.LocalName == "extLst").Descendants().Where(x => x.Name.LocalName == "dataField").ToList();
        var way = newer.Count == 0 ? Text(e, "showDataAs") : newer.Count == 1 && !newer[0].Attributes().Any(a => !a.IsNamespaceDeclaration && a.Name.LocalName != "pivotShowAs") ? Text(newer[0], "pivotShowAs") : "?";
        var show = way switch
        {
            null or "normal" => PivotShow.Plain, "difference" => PivotShow.DifferenceFrom, "percent" => PivotShow.PercentOf, "percentDiff" => PivotShow.PercentDifferenceFrom, "runTotal" => PivotShow.RunningTotal, "percentOfRow" => PivotShow.PercentOfRow, "percentOfCol" => PivotShow.PercentOfColumn,
            "percentOfTotal" => PivotShow.PercentOfTotal, "index" => PivotShow.Index, "percentOfParent" => PivotShow.PercentOfParent, "percentOfParentRow" => PivotShow.PercentOfParentRow, "percentOfParentCol" => PivotShow.PercentOfParentColumn, "percentOfRunningTotal" => PivotShow.PercentOfRunningTotal,
            "rankAscending" => PivotShow.RankAscending, "rankDescending" => PivotShow.RankDescending, _ => throw Cannot("percent", Text(e, "name") ?? fields[f].Name),
        };
        var value = new PivotValue(f, TableInfo.Unescape(Text(e, "name") ?? fields[f].Name), function, Number(e, "numFmtId") is { } id ? table.Sheet.Book.Styles.FormatOf(id) : null) { Xml = e, Show = show, BaseField = Number(e, "baseField") ?? -1, BaseItem = Number(e, "baseItem") ?? 0 };
        return value.HasBase && (value.BaseField < 0 || value.BaseField >= fields.Count) || e.Elements().Any(x => x.Name.LocalName != "extLst") ? throw Cannot("percent", value.Name) : value;
    }
}
