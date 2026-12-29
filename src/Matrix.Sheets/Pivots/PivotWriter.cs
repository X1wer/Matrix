// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Security;
using System.Text;
using System.Xml.Linq;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Pivots;

/// <summary>A field of the cache: a column of the data, or (<see cref="Own"/> false) its days by year beside those by month, or one that is calculated.</summary>
internal sealed record PivotCacheField(string Name, int Column, bool Own = true)
{
    public PivotGroup? Group { get; init; }

    /// <summary>The field with the years that belong to these months.</summary>
    public int? Parent { get; init; }

    /// <summary>Its different values stand in a list and the rows only name their numbers.</summary>
    public bool Listed { get; init; }

    public int NumberFormat { get; init; }

    /// <summary>The numbers of those of its values that are worked out from others.</summary>
    public IReadOnlySet<int> Calculated { get; init; } = new HashSet<int>();

    /// <summary>As the file had it.</summary>
    public XElement? Xml { get; init; }

    /// <summary>What a calculated field is worked out from, as it stands in the file.</summary>
    public string? Formula { get; init; }
}

/// <summary>Writes pivot tables and their caches the way Excel does. What is not worked out anew stays as it was.</summary>
internal static class PivotWriter
{
    public const string TableType = "application/vnd.openxmlformats-officedocument.spreadsheetml.pivotTable+xml";
    public const string CacheType = "application/vnd.openxmlformats-officedocument.spreadsheetml.pivotCacheDefinition+xml";
    public const string RecordsType = "application/vnd.openxmlformats-officedocument.spreadsheetml.pivotCacheRecords+xml";

    private const uint ValuesField = 4294967294;

    private static readonly string[] Order =
    [
        "location", "pivotFields", "rowFields", "rowItems", "colFields", "colItems", "pageFields", "dataFields", "formats", "conditionalFormats", "chartFormats", "pivotHierarchies", "pivotTableStyleInfo", "filters",
        "rowHierarchiesUsage", "colHierarchiesUsage", "extLst",
    ];

    private static string Text(double n) => n.ToString("R", CultureInfo.InvariantCulture);

    private static XElement Counted(XName name, IEnumerable<XElement> items)
    {
        var e = new XElement(name, items);
        e.SetAttributeValue("count", e.Elements().Count());
        return e;
    }

    // ---- The table ----

    /// <param name="before">The definition the file had; null for a new table.</param>
    /// <param name="fields">Where each of its old fields is now; null when they are where they were.</param>
    /// <param name="moved">For each old field where its items are now.</param>
    /// <param name="cacheId">The number of the cache in the workbook.</param>
    public static XElement Table(PivotLayout layout, Area body, string name, int cacheId, XElement? before, IReadOnlyDictionary<int, int>? fields, IReadOnlyDictionary<int, int[]>? moved, Func<string, int> formatNumber)
    {
        var setup = layout.Setup;
        var n = before?.Name.Namespace ?? Sheet.Ns;
        var xml = before is null ? NewTable(layout, name) : new XElement(before);
        xml.SetAttributeValue("name", name);
        xml.SetAttributeValue("cacheId", cacheId);
        void Put(string part, XElement? e)
        {
            xml.Elements(n + part).Remove();
            if (e is not null)
            {
                PivotWriter.Put(xml, e);
            }
        }

        var several = setup.Values.Count > 1;
        var place = xml.Element(n + "location") is { } old ? new XElement(old) : new XElement(n + "location");
        place.SetAttributeValue("ref", A1.Range(body));
        // Without a row for headings there is no first one below them either: Excel takes 1 for damaged then.
        place.SetAttributeValue("firstHeaderRow", Math.Min(layout.HeadingRows, setup.Columns.Count > 0 || setup.ValuesDown || setup.ValuesRow ? 1 : several ? 0 : layout.HeadingRows));
        place.SetAttributeValue("firstDataRow", layout.HeadingRows);
        place.SetAttributeValue("firstDataCol", layout.LabelColumns);
        place.SetAttributeValue("rowPageCount", setup.Pages.Count > 0 ? setup.Pages.Count : null);
        place.SetAttributeValue("colPageCount", setup.Pages.Count > 0 ? 1 : null);
        Put("location", place);
        // The totals and the form of the table itself; what is said already, or is the usual thing, is left as it is.
        foreach (var (name2, on, usual) in new[] { ("rowGrandTotals", setup.TotalColumn, true), ("colGrandTotals", setup.TotalRow, true), ("compact", setup.Compact, true), ("compactData", setup.ValuesCompact, true), ("outlineData", setup.ValuesOutline, false) })
        {
            if (Sheet.Flag(xml, name2, usual) != on)
            {
                xml.SetAttributeValue(name2, on ? 1 : 0);
            }
        }
        // Where the names of the values stand is told twice. What a table of one value says about it is left as it is.
        if (several)
        {
            var (isDown, at) = (Sheet.Flag(xml, "dataOnRows", false), setup.ValuesAt < (setup.ValuesDown ? setup.Rows : setup.Columns).Count ? setup.ValuesAt : (int?)null);
            if (isDown != setup.ValuesDown)
            {
                xml.SetAttributeValue("dataOnRows", setup.ValuesDown ? 1 : null);
            }
            if (PivotSetup.Number(xml, "dataPosition") != at)
            {
                xml.SetAttributeValue("dataPosition", at);
            }
        }

        // Formats and orders name the values by their places as well; one that stays may stand somewhere else now.
        var hadValues = before?.Element(n + "dataFields")?.Elements().ToList() ?? [];
        var values = Enumerable.Range(0, hadValues.Count).ToDictionary(i => i, i => setup.Values.ToList().FindIndex(v => ReferenceEquals(v.Xml, hadValues[i])));
        var had = before?.Element(n + "pivotFields")?.Elements().ToList() ?? [];
        var from = Enumerable.Range(0, had.Count).Where(i => fields is null || fields.ContainsKey(i)).ToDictionary(i => fields is null ? i : fields[i], i => had[i]);
        Put("pivotFields", Counted(n + "pivotFields", setup.Fields.Select(f => Field(n, setup, f, from.GetValueOrDefault(f.Number), fields, moved, values, formatNumber))));
        XElement? Axis(string part, bool down) => setup.Axis(down) is { Count: > 0 } levels ? Counted(n + part, levels.Select(f => new XElement(n + "field", new XAttribute("x", f)))) : null;
        Put("rowFields", Axis("rowFields", true));
        // Without any line, when the filters have left nothing and there are no totals, there is no list of them.
        XElement? Lines(string part, IReadOnlyList<PivotLine> lines) => lines.Count == 0 ? null : Counted(n + part, lines.Select(l => Line(n, l)));
        Put("rowItems", Lines("rowItems", layout.Rows));
        Put("colFields", Axis("colFields", false));
        Put("colItems", Lines("colItems", layout.Columns));
        Put("pageFields", setup.Pages.Count == 0 ? null : Counted(n + "pageFields", setup.Pages.Select(p =>
        {
            var e = before?.Element(n + "pageFields")?.Elements().FirstOrDefault(x => int.TryParse((string?)x.Attribute("fld"), out var f) && (fields?.GetValueOrDefault(f, -1) ?? f) == p.Field) is { } known ? new XElement(known) : new XElement(n + "pageField", new XAttribute("fld", p.Field), new XAttribute("hier", -1));
            e.SetAttributeValue("fld", p.Field);
            e.SetAttributeValue("item", p.Entry);
            return e;
        })));
        Put("dataFields", Counted(n + "dataFields", setup.Values.Select(v => Value(n, v, formatNumber))));
        var used = setup.Filters.Select(f => PivotSetup.Number(f.Xml, "id") ?? 0).DefaultIfEmpty(0).Max();
        // Where there were filters and none is left, or the other way round, the rest of the definition does not mind.
        Put("filters", setup.Filters.Count == 0 ? null : Counted(n + "filters", setup.Filters.Select((f, i) => f.Write(n, used + i + 1))));
        foreach (var part in new[] { "formats", "conditionalFormats", "chartFormats" })
        {
            if (xml.Element(n + part) is { } list)
            {
                Put(part, Areas(list, setup, fields, moved, values));
            }
        }
        return xml;
    }

    /// <summary>Puts a part into the definition of a table where it belongs, in place of the one of its kind.</summary>
    internal static void Put(XElement xml, XElement e)
    {
        xml.Elements(e.Name).Remove();
        var place = Array.IndexOf(Order, e.Name.LocalName);
        if (xml.Elements().LastOrDefault(x => Array.IndexOf(Order, x.Name.LocalName) is var i && i >= 0 && i < place) is { } after)
        {
            after.AddAfterSelf(e);
        }
        else
        {
            xml.AddFirst(e);
        }
    }

    private static XElement NewTable(PivotLayout layout, string name)
    {
        XNamespace n = Sheet.Ns, x14 = "http://schemas.microsoft.com/office/spreadsheetml/2009/9/main";
        return new XElement(n + "pivotTableDefinition", new XAttribute("name", name), new XAttribute("cacheId", 0), new XAttribute("applyNumberFormats", 0), new XAttribute("applyBorderFormats", 0), new XAttribute("applyFontFormats", 0),
            new XAttribute("applyPatternFormats", 0), new XAttribute("applyAlignmentFormats", 0), new XAttribute("applyWidthHeightFormats", 1), new XAttribute("dataCaption", layout.Words[PivotWord.Values]), new XAttribute("updatedVersion", 6),
            new XAttribute("minRefreshableVersion", 3), new XAttribute("useAutoFormatting", 1), new XAttribute("itemPrintTitles", 1), new XAttribute("createdVersion", 6), new XAttribute("indent", 0), new XAttribute("compact", 0),
            new XAttribute("compactData", 0), new XAttribute("multipleFieldFilters", 0),
            new XElement(n + "pivotTableStyleInfo", new XAttribute("name", "PivotStyleLight16"), new XAttribute("showRowHeaders", 1), new XAttribute("showColHeaders", 1), new XAttribute("showRowStripes", 0), new XAttribute("showColStripes", 0), new XAttribute("showLastColumn", 1)),
            new XElement(n + "extLst", new XElement(n + "ext", new XAttribute("uri", "{962EF5D1-5CA2-4c93-8EF4-DBF5C05439D2}"), new XAttribute(XNamespace.Xmlns + "x14", x14), new XElement(x14 + "pivotTableDefinition", new XAttribute("hideValuesRow", 1)))));
    }

    private static XElement Field(XNamespace n, PivotSetup setup, PivotField f, XElement? before, IReadOnlyDictionary<int, int>? fields, IReadOnlyDictionary<int, int[]>? moved, IReadOnlyDictionary<int, int> values, Func<string, int> formatNumber)
    {
        var page = setup.Pages.Any(p => p.Field == f.Number);
        var axis = setup.Rows.Contains(f.Number) ? "axisRow" : setup.Columns.Contains(f.Number) ? "axisCol" : page ? "axisPage" : null;
        var had = (string?)before?.Attribute("axis");
        if (before is not null && axis is not null && had is null)
        {
            // What a field says that is not shown was never looked at: only what is known to be harmless goes along.
            before = new XElement(before.Name, before.Attributes().Where(a => a.Name.LocalName is "numFmtId" or "showAll" or "dataField"));
            before.SetAttributeValue("showAll", 0);
        }
        var e = before is null ? new XElement(n + "pivotField") : new XElement(before);
        // The attributes come in an order of their own only for the eye; the ones that say nothing new are left as they are.
        void Set(string name, object? value)
        {
            if ((string?)e.Attribute(name) != Convert.ToString(value, CultureInfo.InvariantCulture) || value is null)
            {
                e.SetAttributeValue(name, value);
            }
        }
        void Flag(string name, bool value, bool usual)
        {
            if (value != Sheet.Flag(e, name, usual))
            {
                e.SetAttributeValue(name, value == usual ? null : value ? 1 : 0);
            }
        }
        Set("name", f.Name == f.Source ? null : TableInfo.Escape(f.Name));
        Set("axis", axis);
        Flag("dataField", setup.Values.Any(v => v.Field == f.Number), false);
        Flag("compact", f.Compact, true);
        Flag("outline", f.Outline, true);
        if (before is null)
        {
            e.SetAttributeValue("showAll", 0);
            e.SetAttributeValue("numFmtId", axis is not null && f.Group is null && f.Format is { } format && format != "General" ? formatNumber(format) : null);
            if (f.Formula is not null)
            {
                // It can only be a result.
                foreach (var way in new[] { "dragToRow", "dragToCol", "dragToPage", "defaultSubtotal" })
                {
                    e.SetAttributeValue(way, 0);
                }
            }
        }
        void PutItems()
        {
            // With all groups of a field closed at once Excel says so of the total as well.
            var isClosed = f.Entries.All(x => x.Folded) && e.Element(n + "items")?.Elements().Any(x => x.Attribute("t") is not null && !Sheet.Flag(x, "sd", true)) == true;
            e.Elements(n + "items").Remove();
            e.AddFirst(Counted(n + "items", f.Entries.Select(x =>
            {
                var item = new XElement(n + "item");
                item.SetAttributeValue("n", x.Caption is { } own ? TableInfo.Escape(own) : null);
                item.SetAttributeValue("h", x.Hidden ? 1 : null);
                item.SetAttributeValue("sd", x.Folded ? 0 : null);
                item.SetAttributeValue("f", x.Calculated ? 1 : null);
                item.SetAttributeValue("m", x.Missing && f.Group is null ? 1 : null);
                item.SetAttributeValue("x", x.Item);
                return item;
            }).Concat(f.Subtotals.Select(t => new XElement(n + "item", new XAttribute("t", PivotSetup.SubtotalName(t)), isClosed ? new XAttribute("sd", 0) : null)))));
        }
        if (axis is null)
        {
            // A slicer or a timeline may still go by it.
            if (f.Entries.Count > 0)
            {
                PutItems();
            }
            else
            {
                // Items of a field that is not shown any more could not be the ones the data has by now.
                e.Elements(n + "items").Remove();
            }
            if (had is not null)
            {
                e.Elements(n + "autoSortScope").Remove();
                foreach (var name in new[] { "sortType", "multipleItemSelectionAllowed", "includeNewItemsInFilter" })
                {
                    e.SetAttributeValue(name, null);
                }
            }
            Flag("includeNewItemsInFilter", f.Entries.Any(x => x.Hidden) && !f.HidesNew, false);
            return e;
        }
        Flag("showAll", f.ShowsAll, true);
        Flag("subtotalTop", f.SubtotalTop, true);
        // One with totals of its own does not say that it has none of the usual kind.
        Flag("defaultSubtotal", f.HasOwnSubtotals ? Sheet.Flag(e, "defaultSubtotal", true) : f.Subtotal, true);
        foreach (var function in Enum.GetValues<PivotFunction>())
        {
            Flag(PivotSetup.SubtotalName(function) + "Subtotal", f.Subtotals.Contains(function), false);
        }
        Flag("insertBlankRow", f.BlankLine, false);
        Flag("measureFilter", setup.Filters.Any(x => x.Field == f.Number && x.IsOfResults), false);
        Set("sortType", f.Order switch { PivotOrder.Ascending => "ascending", PivotOrder.Descending => "descending", _ => null });
        Flag("includeNewItemsInFilter", !f.HidesNew, false);
        // Several can be chosen, or one is: Excel takes a file that says both for damaged.
        if (page && (had != "axisPage" || f.Entries.Any(x => x.Hidden) || setup.Pages.Any(p => p.Field == f.Number && p.Entry is not null)))
        {
            Flag("multipleItemSelectionAllowed", f.Entries.Any(x => x.Hidden), false);
        }
        PutItems();
        if (f.Sort is { } sort)
        {
            var known = e.Element(n + "autoSortScope");
            // It may be sorted by something else than before.
            (long, int)[] by = [(ValuesField, sort.Value), .. sort.At.Select(a => ((long)a.Field, a.Place))];
            static (long, int) Said(XElement r) => (long.TryParse((string?)r.Attribute("field"), out var f) ? f == PivotTable.Values ? ValuesField : f : -1, PivotSetup.Number(r.Elements().FirstOrDefault(), "v") ?? 0);
            if (known is null || Areas(new XElement(n + "x", known), setup, fields, moved, values)?.Elements().First() is not { } now || !now.Descendants().Where(x => x.Name.LocalName == "reference" && x.HasElements).Select(Said).ToHashSet().SetEquals(by))
            {
                now = new XElement(n + "autoSortScope", new XElement(n + "pivotArea", new XAttribute("dataOnly", 0), new XAttribute("outline", 0), new XAttribute("fieldPosition", 0), new XElement(n + "references", new XAttribute("count", 1 + sort.At.Count),
                    by.Select(r => new XElement(n + "reference", new XAttribute("field", r.Item1), new XAttribute("count", 1), new XAttribute("selected", 0), new XElement(n + "x", new XAttribute("v", r.Item2)))))));
            }
            known?.Remove();
            e.Element(n + "items")!.AddAfterSelf(now);
        }
        else
        {
            e.Elements(n + "autoSortScope").Remove();
        }
        return e;
    }

    /// <summary>Stands for an item where a line has none.</summary>
    private const int NoItem = 1048832;

    private static XElement Line(XNamespace n, PivotLine line)
    {
        var e = new XElement(n + "i");
        XElement X(int v) => v == 0 ? new XElement(n + "x") : new XElement(n + "x", new XAttribute("v", v == PivotLine.Skipped ? NoItem : v));
        e.SetAttributeValue("t", line.Kind switch { PivotLineKind.Grand => "grand", PivotLineKind.Blank => "blank", PivotLineKind.Subtotal => PivotSetup.SubtotalName(line.Function), _ => null });
        // The total of a group only names the group itself; that of an item over all groups says that it has none.
        var same = line.Kind is PivotLineKind.Subtotal && line.Path[0] != PivotLine.Skipped || line.Kind == PivotLineKind.Blank ? line.Level : line.Repeat;
        e.SetAttributeValue("r", same > 0 ? same : null);
        e.SetAttributeValue("i", line.Value > 0 ? line.Value : null);
        if (line.Kind == PivotLineKind.Grand)
        {
            e.Add(X(0));
        }
        for (var i = same; i <= line.Level; i++)
        {
            e.Add(X(line.Path[i]));
        }
        return e;
    }

    private static XElement Value(XNamespace n, PivotValue v, Func<string, int> formatNumber)
    {
        var e = v.Xml is { } known ? new XElement(known) : new XElement(n + "dataField", new XAttribute("name", ""), new XAttribute("fld", 0), new XAttribute("baseField", 0), new XAttribute("baseItem", 0));
        e.SetAttributeValue("name", TableInfo.Escape(v.Name));
        e.SetAttributeValue("fld", v.Field);
        if (v.Xml is null || v.Show != PivotShow.Plain)
        {
            // Without a use the file still names some field.
            e.SetAttributeValue("baseField", Math.Max(0, v.BaseField));
            e.SetAttributeValue("baseItem", v.BaseItem);
        }
        if (v.Xml is null || v.IsReformatted)
        {
            e.SetAttributeValue("numFmtId", v.Format is { } f && f != "General" ? formatNumber(f) : null);
        }
        if (v.Xml is null)
        {
            var name = v.Function.ToString();
            e.SetAttributeValue("subtotal", v.Function == PivotFunction.Sum ? null : char.ToLowerInvariant(name[0]) + name[1..]);
            var (old, newer) = NameOf(v.Show);
            e.SetAttributeValue("showDataAs", old);
            if (newer is not null)
            {
                XNamespace x14 = "http://schemas.microsoft.com/office/spreadsheetml/2009/9/main";
                e.Add(new XElement(n + "extLst", new XElement(n + "ext", new XAttribute("uri", "{E15A36E0-9728-4e99-A89B-3F7291B0FE68}"), new XAttribute(XNamespace.Xmlns + "x14", x14), new XElement(x14 + "dataField", new XAttribute("pivotShowAs", newer)))));
            }
        }
        return e;
    }

    /// <summary>The name of a way to show results, and of those Excel 2010 has brought.</summary>
    private static (string? Old, string? Newer) NameOf(PivotShow show) => show switch
    {
        PivotShow.PercentOfTotal => ("percentOfTotal", null), PivotShow.PercentOfColumn => ("percentOfCol", null), PivotShow.PercentOfRow => ("percentOfRow", null), PivotShow.DifferenceFrom => ("difference", null), PivotShow.PercentOf => ("percent", null),
        PivotShow.PercentDifferenceFrom => ("percentDiff", null), PivotShow.RunningTotal => ("runTotal", null), PivotShow.Index => ("index", null), PivotShow.PercentOfParentRow => (null, "percentOfParentRow"), PivotShow.PercentOfParentColumn => (null, "percentOfParentCol"),
        PivotShow.PercentOfParent => (null, "percentOfParent"), PivotShow.PercentOfRunningTotal => (null, "percentOfRunningTotal"), PivotShow.RankAscending => (null, "rankAscending"), PivotShow.RankDescending => (null, "rankDescending"), _ => (null, null),
    };

    /// <summary>Formats and colours of a chart name fields and items by their places; those that no longer mean anything are dropped.</summary>
    private static XElement? Areas(XElement list, PivotSetup setup, IReadOnlyDictionary<int, int>? fields, IReadOnlyDictionary<int, int[]>? moved, IReadOnlyDictionary<int, int> values)
    {
        var copy = new XElement(list);
        var used = setup.Rows.Concat(setup.Columns).Concat(setup.Pages.Select(p => p.Field)).ToHashSet();
        foreach (var one in copy.Elements().ToList())
        {
            var keep = true;
            foreach (var e in one.Descendants().Where(x => x.Name.LocalName is "reference" or "pivotArea").ToList())
            {
                if (!long.TryParse((string?)e.Attribute("field"), out var number) || number is < 0 or >= ValuesField)
                {
                    // The values themselves.
                    foreach (var x in e.Name.LocalName == "reference" ? e.Elements().Where(x => x.Name.LocalName == "x").ToList() : [])
                    {
                        // The first one may go without its number.
                        var (v, now) = (PivotSetup.Number(x, "v") ?? 0, values.GetValueOrDefault(PivotSetup.Number(x, "v") ?? 0, -1));
                        keep &= now >= 0;
                        if (now != v)
                        {
                            x.SetAttributeValue("v", now);
                        }
                    }
                    continue;
                }
                var field = (int)number;
                var place = fields is null ? field : fields.GetValueOrDefault(field, -1);
                keep &= place >= 0 && used.Contains(place);
                if (!keep)
                {
                    break;
                }
                e.SetAttributeValue("field", place);
                if (e.Name.LocalName == "reference" && moved?.GetValueOrDefault(field) is { } places)
                {
                    foreach (var x in e.Elements().Where(x => x.Name.LocalName == "x").ToList())
                    {
                        if (int.TryParse((string?)x.Attribute("v"), out var v) && v < places.Length)
                        {
                            keep &= places[v] >= 0;
                            x.SetAttributeValue("v", places[v]);
                        }
                    }
                }
            }
            if (!keep)
            {
                one.Remove();
            }
        }
        if (!copy.HasElements)
        {
            return null;
        }
        if (copy.Attribute("count") is not null)
        {
            copy.SetAttributeValue("count", copy.Elements().Count());
        }
        return copy;
    }

    // ---- The copy of the data ----

    /// <param name="before">As the file had it; null for a new one.</param>
    /// <param name="source">What the data comes from ("worksheetSource").</param>
    /// <param name="places">Where each of its old fields is now.</param>
    public static XElement Cache(IReadOnlyList<PivotCacheField> fields, PivotData data, XElement source, XElement? before, IReadOnlyDictionary<int, int>? places, double now, bool date1904)
    {
        var n = before?.Name.Namespace ?? Sheet.Ns;
        // Without refreshOnLoad: all of it is there, and Excel gets the same numbers from it. Asked to refresh a table while it opens the file,
        // Excel 2024 broke down now and then, with tables of its own as well.
        var xml = before is null
            ? new XElement(n + "pivotCacheDefinition", new XAttribute(XNamespace.Xmlns + "r", Sheet.RelNs), new XAttribute("createdVersion", 6), new XAttribute("refreshedVersion", 6), new XAttribute("minRefreshableVersion", 3))
            : new XElement(before);
        xml.SetAttributeValue("refreshedDate", Text(Math.Round(now, 6)));
        xml.SetAttributeValue("refreshedDateIso", null);
        xml.SetAttributeValue("recordCount", data.Count);
        xml.SetAttributeValue("invalid", null);
        var from = new XElement(n + "cacheSource", new XAttribute("type", "worksheet"), new XElement(source));
        if (xml.Element(n + "cacheSource") is { } had)
        {
            had.ReplaceWith(from);
        }
        else
        {
            xml.AddFirst(from);
        }
        xml.Elements(n + "cacheFields").Remove();
        xml.Element(n + "cacheSource")!.AddAfterSelf(Counted(n + "cacheFields", fields.Select(f => CacheField(n, f, data, date1904))));
        // The formulas of calculated items name their field by its number.
        foreach (var r in xml.Elements(n + "calculatedItems").Descendants(n + "reference"))
        {
            if (int.TryParse((string?)r.Attribute("field"), out var was) && places?.TryGetValue(was, out var place) == true)
            {
                r.SetAttributeValue("field", place);
            }
        }
        return xml;
    }

    private static XElement CacheField(XNamespace n, PivotCacheField f, PivotData data, bool date1904)
    {
        var e = new XElement(n + "cacheField", new XAttribute("name", TableInfo.Escape(f.Name)), new XAttribute("numFmtId", f.NumberFormat));
        if (f.Xml is { } known)
        {
            foreach (var a in known.Attributes().Where(a => a.Name.LocalName is not ("name" or "numFmtId")))
            {
                e.SetAttributeValue(a.Name, a.Value);
            }
            e.SetAttributeValue("numFmtId", (string?)known.Attribute("numFmtId") ?? "0");
        }
        if (f.Formula is not null)
        {
            e.SetAttributeValue("formula", TableInfo.Escape(f.Formula));
        }
        if (f.Own)
        {
            e.Add(Shared(n, data.Columns[f.Column], f, date1904));
        }
        else
        {
            e.SetAttributeValue("databaseField", 0);
        }
        if (f.Group is { } g)
        {
            e.Add(g.Write(n, f.Parent, date1904));
        }
        else if (f.Parent is { } parent)
        {
            // Its items are put together in another field.
            e.Add(new XElement(n + "fieldGroup", new XAttribute("par", parent)));
        }
        if (f.Xml?.Elements().FirstOrDefault(x => x.Name.LocalName == "extLst") is { } ext)
        {
            e.Add(new XElement(ext));
        }
        return e;
    }

    /// <summary>What kinds of values there are in a column, said the way Excel says it (much of it by leaving out what is usual).</summary>
    private static XElement Shared(XNamespace n, PivotColumn column, PivotCacheField field, bool date1904)
    {
        var listed = field.Listed;
        bool text = false, blank = false, date = false, number = false, whole = true, other = false, longer = false;
        double min = double.MaxValue, max = double.MinValue, first = double.MaxValue, last = double.MinValue;
        var used = column.Used();
        for (var i = 0; i < column.Items.Count; i++)
        {
            if (!listed && !used[i])
            {
                continue;
            }
            var v = column.Items[i];
            switch (v.Value.Kind)
            {
                case ValueKind.Empty:
                    blank = true;
                    break;
                case ValueKind.Text:
                    text = true;
                    longer |= v.Value.Text.Length > 255;
                    break;
                case ValueKind.Number when v.IsDate:
                    date = true;
                    (first, last) = (Math.Min(first, v.Value.Number), Math.Max(last, v.Value.Number));
                    break;
                case ValueKind.Number:
                    number = true;
                    whole &= v.Value.Number == Math.Floor(v.Value.Number);
                    (min, max) = (Math.Min(min, v.Value.Number), Math.Max(max, v.Value.Number));
                    break;
                default:
                    other = true;
                    break;
            }
        }
        var e = new XElement(n + "sharedItems");
        void Say(string name, bool value) => e.SetAttributeValue(name, value ? 1 : 0);
        if (!text && !other)
        {
            if (!blank && (number || date))
            {
                Say("containsSemiMixedTypes", false);
            }
            if (!number && (date || blank))
            {
                Say("containsNonDate", false);
            }
            if (date)
            {
                Say("containsDate", true);
            }
            if (number || date || blank)
            {
                Say("containsString", false);
            }
        }
        else if (date)
        {
            Say("containsDate", true);
        }
        if (blank)
        {
            Say("containsBlank", true);
        }
        // Word for word as Excel says it. Numbers beside days are not told of: with them the file is damaged for Excel.
        if ((date || number) && (text || other || date && number))
        {
            Say("containsMixedTypes", true);
        }
        if (number && !date)
        {
            Say("containsNumber", true);
            if (whole)
            {
                Say("containsInteger", true);
            }
            e.SetAttributeValue("minValue", Text(min));
            e.SetAttributeValue("maxValue", Text(max));
        }
        if (date)
        {
            var by = date1904 ? Serial.Offset1904 : 0;
            e.SetAttributeValue("minDate", PivotData.WriteDate(first + by));
            e.SetAttributeValue("maxDate", PivotData.WriteDate(Math.Min(Serial.Max, Math.Floor(last) + 1 + by)));
        }
        if (listed)
        {
            e.SetAttributeValue("count", column.Items.Count);
            if (longer)
            {
                Say("longText", true);
            }
            for (var i = 0; i < column.Items.Count; i++)
            {
                var (kind, v) = PivotData.Write(column.Items[i], date1904);
                e.Add(new XElement(n + kind, v is null ? null : new XAttribute("v", v), field.Calculated.Contains(i) ? new XAttribute("f", 1) : used[i] ? null : new XAttribute("u", 1)));
            }
        }
        else if (longer)
        {
            Say("longText", true);
        }
        return e;
    }

    /// <summary>The rows of the data, one element for each.</summary>
    public static byte[] Records(IReadOnlyList<PivotCacheField> fields, PivotData data, XNamespace n, bool date1904)
    {
        var own = fields.Where(f => f.Own).ToList();
        // Each different value is written down once and put in as often as it comes.
        var written = own.Select(f => data.Columns[f.Column].Items.Select((item, i) =>
        {
            if (f.Listed)
            {
                return $"<x v=\"{i.ToString(CultureInfo.InvariantCulture)}\"/>";
            }
            var (kind, v) = PivotData.Write(item, date1904);
            return v is null ? $"<{kind}/>" : $"<{kind} v=\"{SecurityElement.Escape(OoxmlPackage.Proper(v)).Replace("\r", "&#xD;", StringComparison.Ordinal)}\"/>";
        }).ToArray()).ToList();
        var rows = own.Select(f => data.Columns[f.Column].Rows).ToList();
        var sb = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\r\n");
        sb.Append(CultureInfo.InvariantCulture, $"<pivotCacheRecords xmlns=\"{n.NamespaceName}\" count=\"{data.Count}\">");
        for (var r = 0; r < data.Count; r++)
        {
            sb.Append("<r>");
            for (var c = 0; c < own.Count; c++)
            {
                sb.Append(written[c][rows[c][r]]);
            }
            sb.Append("</r>");
        }
        sb.Append("</pivotCacheRecords>");
        return Encoding.UTF8.GetBytes(sb.ToString());
    }
}
