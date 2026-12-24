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

/// <summary>How the days of a column are put together.</summary>
public enum PivotUnit { Months, Quarters, Years }

public enum PivotOrder { Manual, Ascending, Descending }

/// <summary>Days put together by month, quarter or year. The first and the last item are for days before and after the limits.</summary>
internal sealed class PivotGroup
{
    public required PivotUnit Unit { get; init; }

    /// <summary>The cache field with the days.</summary>
    public required int Base { get; init; }

    public required IReadOnlyList<string> Captions { get; init; }

    /// <summary>The first and the last day, as numbers.</summary>
    public required double Start { get; init; }

    public required double End { get; init; }

    public bool AutoStart { get; init; } = true;

    public bool AutoEnd { get; init; } = true;

    /// <summary>Which of the captions a day belongs to.</summary>
    public int Of(double day, bool date1904)
    {
        if (day < Start)
        {
            return 0;
        }
        if (day > End)
        {
            return Captions.Count - 1;
        }
        var (year, month, _) = Serial.Date(day + (date1904 ? Serial.Offset1904 : 0));
        if (Unit != PivotUnit.Years)
        {
            return Unit == PivotUnit.Months ? month : (month + 2) / 3;
        }
        var name = year.ToString(CultureInfo.InvariantCulture);
        for (var i = 1; i < Captions.Count - 1; i++)
        {
            if (Captions[i] == name)
            {
                return i;
            }
        }
        throw new EditRefusedException("pivot.cannot.groups");
    }

    /// <summary>The captions for data that reaches from one day to another.</summary>
    public static PivotGroup Make(PivotUnit unit, int field, double first, double last, bool date1904, CultureInfo culture, PivotGroup? before = null)
    {
        double start = before is { AutoStart: false } ? before.Start : Math.Floor(first), end = before is { AutoEnd: false } ? before.End : Math.Floor(last) + 1;
        var by = date1904 ? Serial.Offset1904 : 0;
        string Day(double serial) => NumberFormat.For(BuiltInFormats.ShortDate).Format(Math.Floor(serial), culture, date1904).Text;
        var middle = unit switch
        {
            // Those the file has are kept, whatever language they are in.
            PivotUnit.Months => before is { Unit: PivotUnit.Months } ? before.Captions.Skip(1).SkipLast(1) : Enumerable.Range(1, 12).Select(m => culture.DateTimeFormat.GetMonthName(m)),
            PivotUnit.Quarters => before is { Unit: PivotUnit.Quarters } ? before.Captions.Skip(1).SkipLast(1) : Enumerable.Range(1, 4).Select(q => culture.TwoLetterISOLanguageName == "hu" ? $"{q}. negyedév" : $"Qtr{q}"),
            _ => Years(Serial.Date(start + by).Year, Serial.Date((before is { AutoEnd: false } ? end : Math.Floor(last)) + by).Year),
        };
        return new PivotGroup { Unit = unit, Base = field, Captions = ["<" + Day(start), .. middle, ">" + Day(end)], Start = start, End = end, AutoStart = before?.AutoStart ?? true, AutoEnd = before?.AutoEnd ?? true };

        static IEnumerable<string> Years(int from, int to) => Enumerable.Range(from, Math.Max(1, to - from + 1)).Select(y => y.ToString(CultureInfo.InvariantCulture));
    }
}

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
}

/// <summary>A field: a column of the data, or its days put together.</summary>
internal sealed record PivotField
{
    /// <summary>Its number among the fields.</summary>
    public required int Number { get; init; }

    /// <summary>The name of the column.</summary>
    public required string Source { get; init; }

    /// <summary>What it is called in the table.</summary>
    public required string Name { get; init; }

    /// <summary>The column of the data; for days put together that of the days.</summary>
    public required int Column { get; init; }

    public PivotGroup? Group { get; init; }

    public bool Compact { get; init; } = true;

    public bool Outline { get; init; } = true;

    public bool SubtotalTop { get; init; } = true;

    public bool Subtotal { get; init; } = true;

    public PivotOrder Order { get; init; }

    /// <summary>Sorted by the results of one of the values, not by the names.</summary>
    public int? ByValue { get; init; }

    /// <summary>With some items hidden, new ones are hidden as well.</summary>
    public bool HidesNew { get; init; }

    public IReadOnlyList<PivotEntry> Entries { get; init; } = [];

    /// <summary>How the days or numbers of a new field are written.</summary>
    public string? Format { get; init; }

    /// <summary>The next field goes into the same column, a little to the right.</summary>
    public bool SharesColumn => Compact && Outline;
}

internal sealed record PivotValue(int Field, string Name, PivotFunction Function, string? Format)
{
    public XElement? Xml { get; init; }
}

/// <summary>A filter above the table; <see cref="Entry"/> is the one item it lets through, by its place.</summary>
internal sealed record PivotPage(int Field, int? Entry);

/// <summary>
/// Everything a pivot table says about itself, as far as this program understands it. Reading refuses, with the reason,
/// whatever is not understood completely: such a table is shown and kept, but never worked out anew.
/// </summary>
internal sealed class PivotSetup
{
    public required IReadOnlyList<PivotField> Fields { get; init; }

    public required IReadOnlyList<int> Rows { get; init; }

    /// <summary>Without the one that stands for the values.</summary>
    public required IReadOnlyList<int> Columns { get; init; }

    public required IReadOnlyList<PivotPage> Pages { get; init; }

    public required IReadOnlyList<PivotValue> Values { get; init; }

    /// <summary>A column with the total of each row.</summary>
    public bool TotalColumn { get; init; } = true;

    /// <summary>A row with the total of each column.</summary>
    public bool TotalRow { get; init; } = true;

    /// <summary>With several values and no fields across: a row above their names that only says "Values".</summary>
    public bool ValuesRow { get; init; }

    /// <summary>Shown where a group has no data.</summary>
    public string? MissingText { get; init; }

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
        "showEmptyRow", "showEmptyCol", "mdxSubqueries", "fieldListSortAscending",
    ];

    // Settings that change the picture in a way this program does not do; the value is the one that is all right.
    private static readonly Dictionary<string, bool> TableFlags = new() { ["dataOnRows"] = false, ["gridDropZones"] = false, ["showHeaders"] = true, ["mergeItem"] = false, ["pageOverThenDown"] = false, ["subtotalHiddenItems"] = false };

    private static readonly HashSet<string> FieldAttributes =
    [
        "name", "axis", "dataField", "subtotalCaption", "showDropDowns", "hiddenLevel", "uniqueMemberProperty", "compact", "allDrilled", "numFmtId", "outline", "subtotalTop", "dragToRow", "dragToCol", "dragToPage", "dragToData",
        "dragOff", "multipleItemSelectionAllowed", "showAll", "insertPageBreak", "includeNewItemsInFilter", "itemPageCount", "sortType", "dataSourceSort", "nonAutoSortDefault", "defaultSubtotal", "showPropCell", "showPropTip",
        "showPropAsCaption", "defaultAttributeDrillState", "topAutoShow",
    ];

    private static readonly HashSet<string> FieldFlags =
    [
        "insertBlankRow", "autoShow", "hideNewItems", "measureFilter", "serverField", "sumSubtotal", "countASubtotal", "avgSubtotal", "maxSubtotal", "minSubtotal", "productSubtotal", "countSubtotal", "stdDevSubtotal", "stdDevPSubtotal",
        "varSubtotal", "varPSubtotal",
    ];

    private static readonly HashSet<string> CacheAttributes =
    [
        "id", "invalid", "saveData", "refreshOnLoad", "optimizeMemory", "enableRefresh", "refreshedBy", "refreshedDate", "refreshedDateIso", "backgroundQuery", "missingItemsLimit", "createdVersion", "refreshedVersion",
        "minRefreshableVersion", "recordCount", "upgradeOnRefresh", "supportSubquery", "supportAdvancedDrill",
    ];

    private static string? Text(XElement? e, string name) => e?.Attributes().FirstOrDefault(a => a.Name.LocalName == name && !a.IsNamespaceDeclaration)?.Value;

    private static int? Number(XElement? e, string name) => int.TryParse(Text(e, name), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n) ? n : null;

    private static bool Flag(XElement? e, string name, bool missing) => Text(e, name) is { } s ? s is "1" or "true" : missing;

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
        if (table.Package.MainPart is { } main && table.Package.Rels(main).Any(r => r.Kind is "slicerCache" or "timelineCache" && !r.External && table.Package.Xml(r.Target)?.Descendants().Any(e => e.Name.LocalName == "pivotTable" && Text(e, "name") == table.Name) == true))
        {
            throw Cannot("slicer");
        }
        Check(xml, TableAttributes, TableFlags);
        if (Number(xml, "pageWrap") is > 0)
        {
            throw Cannot("setting", "pageWrap");
        }
        foreach (var e in xml.Elements())
        {
            switch (e.Name.LocalName)
            {
                case "location" or "pivotFields" or "rowFields" or "rowItems" or "colFields" or "colItems" or "pageFields" or "dataFields" or "formats" or "chartFormats" or "pivotTableStyleInfo":
                    break;
                case "filters":
                    throw Cannot("filter");
                case "conditionalFormats":
                    throw Cannot("colours");
                case "extLst":
                    CheckExtensions(e, "pivotTableDefinition", ["hideValuesRow", "enableEdit", "fillDownLabelsDefault", "calculatedMembersInFilters", "autoUpdate", "altText", "altTextSummary"], "fillDownLabelsDefault", "enableEdit");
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
        var fields = new List<PivotField>();
        var column = 0;
        for (var i = 0; i < cached.Count; i++)
        {
            var own = Flag(cached[i], "databaseField", true);
            fields.Add(ReadField(table, i, described[i], cached, own ? column : -1));
            column += own ? 1 : 0;
        }
        // By their names they are found in the list again.
        if (cached.Where(c => Flag(c, "databaseField", true)).Select(c => TableInfo.Unescape(Text(c, "name") ?? "")).ToList() is var names && names.Distinct(StringComparer.OrdinalIgnoreCase).Count() != names.Count)
        {
            throw Cannot("items");
        }
        // Days put together belong to the column with the days.
        for (var i = 0; i < fields.Count; i++)
        {
            if (fields[i].Column < 0)
            {
                var f = fields[i];
                var from = f.Group is { } g && g.Base >= 0 && g.Base < fields.Count && fields[g.Base].Column >= 0 ? fields[g.Base].Column : throw Cannot("calculated");
                fields[i] = f with { Column = from };
            }
            else if (fields[i].Group is { } own && own.Base != i)
            {
                throw Cannot("items");
            }
        }

        List<int> Axis(string name) => [.. (table.Element(name)?.Elements() ?? []).Select(e => Number(e, "x") ?? 0)];
        List<int> rows = Axis("rowFields"), columns = Axis("colFields");
        var values = (table.Element("dataFields")?.Elements() ?? []).Select(e => ReadValue(table, e, fields)).ToList();
        if (rows.Contains(PivotTable.Values) || columns.IndexOf(PivotTable.Values) is >= 0 and var at && at != columns.Count - 1 || values.Count > 1 != columns.Contains(PivotTable.Values))
        {
            throw Cannot("valuesPlace");
        }
        columns.Remove(PivotTable.Values);
        if (rows.Count == 0 || values.Count == 0)
        {
            throw Cannot(rows.Count == 0 ? "noRows" : "noValues");
        }
        if (rows.Concat(columns).Any(f => f < 0 || f >= fields.Count || fields[f].Entries.Count == 0) || rows.Concat(columns).Distinct().Count() != rows.Count + columns.Count)
        {
            throw Cannot("setting", "rowFields");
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
        return new PivotSetup
        {
            Fields = fields, Rows = rows, Columns = columns, Pages = pages, Values = values,
            TotalColumn = Flag(xml, "rowGrandTotals", true), TotalRow = Flag(xml, "colGrandTotals", true), ValuesRow = values.Count > 1 && columns.Count == 0 && Number(place, "firstDataRow") == 2,
            MissingText = Flag(xml, "showMissing", true) ? Text(xml, "missingCaption") : null, ErrorText = Flag(xml, "showError", false) ? Text(xml, "errorCaption") ?? "" : null,
        };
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
            if (e.Name.LocalName is "calculatedItems" or "calculatedMembers")
            {
                throw Cannot("calculated");
            }
            if (e.Name.LocalName == "extLst")
            {
                CheckExtensions(e, "pivotCacheDefinition", ["pivotCacheId", "slicerData", "supportSubqueryNonVisual", "supportSubqueryCalcMem", "supportAddCalcMems"], "");
            }
            else if (e.Name.LocalName is not ("cacheSource" or "cacheFields"))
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
            if (e.Name.LocalName is "pivotTableDefinition16" or "pivotCacheDefinition16" or "pivotTableUISettings" or "pivotCacheRichInfo" or "pivotVersions" or "pivotCacheAutoRefresh")
            {
                continue;
            }
            if (e.Name.LocalName != element || e.HasElements || e.Attributes().Any(a => !a.IsNamespaceDeclaration && !known.Contains(a.Name.LocalName)) || mustBeOff.Any(m => Flag(e, m, false)))
            {
                throw Cannot("setting", e.Name.LocalName);
            }
        }
    }

    private static PivotField ReadField(PivotTable table, int number, XElement e, List<XElement> cached, int column)
    {
        var cache = cached[number];
        if (Text(cache, "formula") is not null)
        {
            throw Cannot("calculated");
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
        var group = PivotData.Child(cache, "fieldGroup") is { } g ? ReadGroup(g, number, table) : null;
        if (column < 0 && group is null)
        {
            throw Cannot("calculated");
        }
        var axis = Text(e, "axis");
        if (axis is null)
        {
            // Of a field that is not shown nothing matters, but for a filter that could still be at work.
            return new PivotField { Number = number, Source = source, Name = name, Column = column, Group = group, Compact = Flag(e, "compact", true), Outline = Flag(e, "outline", true) };
        }
        Check(e, FieldAttributes, FieldFlags.ToDictionary(f => f, _ => false));
        if (Flag(e, "showAll", true) && axis is "axisRow" or "axisCol")
        {
            throw Cannot("showAll", name);
        }
        int? byValue = null;
        foreach (var x in e.Elements())
        {
            switch (x.Name.LocalName)
            {
                case "items":
                    break;
                case "autoSortScope":
                    byValue = ReadSort(x);
                    break;
                case "extLst":
                    CheckExtensions(x, "pivotField", ["fillDownLabels", "ignore"], "fillDownLabels");
                    break;
                default:
                    throw Cannot("setting", x.Name.LocalName);
            }
        }
        var count = group?.Captions.Count ?? PivotData.Child(cache, "sharedItems")?.Elements().Count() ?? 0;
        var entries = new List<PivotEntry>();
        var last = false;
        foreach (var x in PivotData.Child(e, "items")?.Elements() ?? [])
        {
            if (Text(x, "t") is { } type && type != "data")
            {
                last = type == "default" ? true : throw Cannot("subtotals", name);
                continue;
            }
            var item = Number(x, "x");
            if (last || item is null && Text(x, "x") is not null || (item ?? -1) < 0 || item >= count || Flag(x, "f", false) || x.Attributes().Any(a => a.Name.LocalName is not ("n" or "t" or "h" or "s" or "sd" or "f" or "m" or "c" or "x" or "d" or "e")))
            {
                throw Cannot("setting", "items");
            }
            entries.Add(new PivotEntry(item!.Value) { Hidden = Flag(x, "h", false), Missing = Flag(x, "m", false), Folded = !Flag(x, "sd", true), Caption = Text(x, "n") is { } n ? TableInfo.Unescape(n) : null });
        }
        if (entries.Select(x => x.Item).Distinct().Count() != entries.Count)
        {
            throw Cannot("setting", "items");
        }
        return new PivotField
        {
            Number = number, Source = source, Name = name, Column = column, Group = group, Compact = Flag(e, "compact", true), Outline = Flag(e, "outline", true), SubtotalTop = Flag(e, "subtotalTop", true),
            Subtotal = Flag(e, "defaultSubtotal", true), Order = Text(e, "sortType") switch { "ascending" => PivotOrder.Ascending, "descending" => PivotOrder.Descending, _ => PivotOrder.Manual }, ByValue = byValue,
            HidesNew = !Flag(e, "includeNewItemsInFilter", false), Entries = entries,
        };
    }

    /// <summary>Sorted by the total of one of the values; by the results of a single column is not understood.</summary>
    private static int ReadSort(XElement scope)
    {
        var references = scope.Elements().FirstOrDefault(e => e.Name.LocalName == "pivotArea")?.Elements().FirstOrDefault(e => e.Name.LocalName == "references")?.Elements().ToList() ?? [];
        return references is [var one] && Text(one, "field") is "4294967294" or "-2" && one.Elements().Where(e => e.Name.LocalName == "x").ToList() is [var x] ? Number(x, "v") ?? 0 : throw Cannot("sorting");
    }

    private static PivotGroup ReadGroup(XElement e, int number, PivotTable table)
    {
        var range = PivotData.Child(e, "rangePr");
        var unit = Text(range, "groupBy") switch { "months" => PivotUnit.Months, "quarters" => PivotUnit.Quarters, "years" => PivotUnit.Years, _ => (PivotUnit?)null };
        var captions = (PivotData.Child(e, "groupItems")?.Elements() ?? []).Select(x => TableInfo.Unescape(Text(x, "v") ?? "")).ToList();
        if (captions.Skip(1).SkipLast(1).Distinct(StringComparer.Ordinal).Count() < captions.Count - 2)
        {
            // Two years of the same name could not be told apart once the table is worked out anew.
            throw Cannot("items");
        }
        if (unit is null || PivotData.Child(e, "discretePr") is not null || PivotData.ReadDate(Text(range, "startDate")) is not { } start || PivotData.ReadDate(Text(range, "endDate")) is not { } end
            || captions.Count < 3 || unit == PivotUnit.Months && captions.Count != 14 || unit == PivotUnit.Quarters && captions.Count != 6)
        {
            // A group the user has put together by hand, steps of numbers, days, hours.
            throw Cannot("groups");
        }
        var by = table.Sheet.Book.Date1904 ? Serial.Offset1904 : 0;
        return new PivotGroup { Unit = unit.Value, Base = Number(e, "base") ?? number, Captions = captions, Start = start - by, End = end - by, AutoStart = Flag(range, "autoStart", true), AutoEnd = Flag(range, "autoEnd", true) };
    }

    private static PivotValue ReadValue(PivotTable table, XElement e, List<PivotField> fields)
    {
        if (Number(e, "fld") is not { } f || f < 0 || f >= fields.Count || fields[f].Column < 0 || !Enum.TryParse<PivotFunction>(Text(e, "subtotal") ?? "sum", ignoreCase: true, out var function))
        {
            throw Cannot("setting", "dataFields");
        }
        if ((Text(e, "showDataAs") ?? "normal") != "normal" || e.Elements().Any(x => x.Name.LocalName != "extLst" || x.Descendants().Any(y => y.Name.LocalName == "dataField")))
        {
            throw Cannot("percent", Text(e, "name") ?? fields[f].Name);
        }
        return new PivotValue(f, TableInfo.Unescape(Text(e, "name") ?? fields[f].Name), function, Number(e, "numFmtId") is { } id ? table.Sheet.Book.Styles.FormatOf(id) : null) { Xml = e };
    }
}
