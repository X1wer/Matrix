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

/// <summary>A field of the cache: a column of the data, or (<see cref="Own"/> false) its days by year beside those by month.</summary>
internal sealed record PivotCacheField(string Name, int Column, bool Own = true)
{
    public PivotGroup? Group { get; init; }

    /// <summary>The field with the years that belong to these months.</summary>
    public int? Parent { get; init; }

    /// <summary>Its different values stand in a list and the rows only name their numbers.</summary>
    public bool Listed { get; init; }

    public int NumberFormat { get; init; }

    /// <summary>As the file had it.</summary>
    public XElement? Xml { get; init; }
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
            if (e is null)
            {
                return;
            }
            var place = Array.IndexOf(Order, part);
            if (xml.Elements().LastOrDefault(x => Array.IndexOf(Order, x.Name.LocalName) is var i && i >= 0 && i < place) is { } after)
            {
                after.AddAfterSelf(e);
            }
            else
            {
                xml.AddFirst(e);
            }
        }

        var several = setup.Values.Count > 1;
        var place = xml.Element(n + "location") is { } old ? new XElement(old) : new XElement(n + "location");
        place.SetAttributeValue("ref", A1.Range(body));
        place.SetAttributeValue("firstHeaderRow", setup.Columns.Count == 0 && several && !setup.ValuesRow ? 0 : 1);
        place.SetAttributeValue("firstDataRow", layout.HeadingRows);
        place.SetAttributeValue("firstDataCol", layout.LabelColumns);
        place.SetAttributeValue("rowPageCount", setup.Pages.Count > 0 ? setup.Pages.Count : null);
        place.SetAttributeValue("colPageCount", setup.Pages.Count > 0 ? 1 : null);
        Put("location", place);

        var had = before?.Element(n + "pivotFields")?.Elements().ToList() ?? [];
        var from = Enumerable.Range(0, had.Count).Where(i => fields is null || fields.ContainsKey(i)).ToDictionary(i => fields is null ? i : fields[i], i => had[i]);
        Put("pivotFields", Counted(n + "pivotFields", setup.Fields.Select(f => Field(n, setup, f, from.GetValueOrDefault(f.Number), formatNumber))));
        Put("rowFields", Counted(n + "rowFields", setup.Rows.Select(f => new XElement(n + "field", new XAttribute("x", f)))));
        Put("rowItems", Counted(n + "rowItems", layout.Rows.Select(l => Line(n, l, setup.Rows.Count, false))));
        List<int> across = [.. setup.Columns, .. several ? [PivotTable.Values] : Array.Empty<int>()];
        Put("colFields", across.Count == 0 ? null : Counted(n + "colFields", across.Select(f => new XElement(n + "field", new XAttribute("x", f)))));
        Put("colItems", Counted(n + "colItems", layout.Columns.Select(l => setup.Columns.Count == 0 && !several ? new XElement(n + "i") : Line(n, l, setup.Columns.Count, several))));
        Put("pageFields", setup.Pages.Count == 0 ? null : Counted(n + "pageFields", setup.Pages.Select(p =>
        {
            var e = before?.Element(n + "pageFields")?.Elements().FirstOrDefault(x => int.TryParse((string?)x.Attribute("fld"), out var f) && (fields?.GetValueOrDefault(f, -1) ?? f) == p.Field) is { } known ? new XElement(known) : new XElement(n + "pageField", new XAttribute("fld", p.Field), new XAttribute("hier", -1));
            e.SetAttributeValue("fld", p.Field);
            e.SetAttributeValue("item", p.Entry);
            return e;
        })));
        Put("dataFields", Counted(n + "dataFields", setup.Values.Select(v => Value(n, v, formatNumber))));
        foreach (var part in new[] { "formats", "chartFormats" })
        {
            if (xml.Element(n + part) is { } list)
            {
                Put(part, Areas(list, setup, fields, moved));
            }
        }
        return xml;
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

    private static XElement Field(XNamespace n, PivotSetup setup, PivotField f, XElement? before, Func<string, int> formatNumber)
    {
        var e = before is null ? new XElement(n + "pivotField") : new XElement(before);
        var page = setup.Pages.Any(p => p.Field == f.Number);
        var axis = setup.Rows.Contains(f.Number) ? "axisRow" : setup.Columns.Contains(f.Number) ? "axisCol" : page ? "axisPage" : null;
        var had = (string?)e.Attribute("axis");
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
        }
        if (axis is null)
        {
            if (had is not null)
            {
                e.Elements().Where(x => x.Name.LocalName is "items" or "autoSortScope").Remove();
                foreach (var name in new[] { "sortType", "multipleItemSelectionAllowed", "includeNewItemsInFilter" })
                {
                    e.SetAttributeValue(name, null);
                }
            }
            return e;
        }
        Flag("showAll", false, true);
        Flag("subtotalTop", f.SubtotalTop, true);
        Flag("defaultSubtotal", f.Subtotal, true);
        Set("sortType", f.Order switch { PivotOrder.Ascending => "ascending", PivotOrder.Descending => "descending", _ => null });
        Flag("includeNewItemsInFilter", !f.HidesNew, false);
        if (page && had != "axisPage" || page && f.Entries.Any(x => x.Hidden))
        {
            Flag("multipleItemSelectionAllowed", f.Entries.Any(x => x.Hidden), false);
        }
        var items = f.Entries.Select(x =>
        {
            var item = new XElement(n + "item");
            item.SetAttributeValue("n", x.Caption is { } own ? TableInfo.Escape(own) : null);
            item.SetAttributeValue("h", x.Hidden ? 1 : null);
            item.SetAttributeValue("sd", x.Folded ? 0 : null);
            item.SetAttributeValue("m", x.Missing ? 1 : null);
            item.SetAttributeValue("x", x.Item);
            return item;
        }).ToList();
        if (f.Subtotal)
        {
            items.Add(new XElement(n + "item", new XAttribute("t", "default")));
        }
        e.Elements(n + "items").Remove();
        e.AddFirst(Counted(n + "items", items));
        if (f.ByValue is { } by)
        {
            if (before?.Element(n + "autoSortScope") is null)
            {
                e.Elements(n + "autoSortScope").Remove();
                e.Element(n + "items")!.AddAfterSelf(new XElement(n + "autoSortScope", new XElement(n + "pivotArea", new XAttribute("dataOnly", 0), new XAttribute("outline", 0), new XAttribute("fieldPosition", 0),
                    new XElement(n + "references", new XAttribute("count", 1), new XElement(n + "reference", new XAttribute("field", ValuesField), new XAttribute("count", 1), new XAttribute("selected", 0), new XElement(n + "x", new XAttribute("v", by)))))));
            }
        }
        else
        {
            e.Elements(n + "autoSortScope").Remove();
        }
        return e;
    }

    private static XElement Line(XNamespace n, PivotLine line, int fields, bool several)
    {
        var e = new XElement(n + "i");
        XElement X(int v) => v == 0 ? new XElement(n + "x") : new XElement(n + "x", new XAttribute("v", v));
        if (line.Kind != PivotLineKind.Item)
        {
            e.SetAttributeValue("t", line.Kind == PivotLineKind.Grand ? "grand" : "default");
            e.SetAttributeValue("r", line.Kind == PivotLineKind.Subtotal && line.Level > 0 ? line.Level : null);
            e.SetAttributeValue("i", line.Value > 0 ? line.Value : null);
            e.Add(X(line.Kind == PivotLineKind.Grand ? 0 : line.Path[^1]));
            return e;
        }
        e.SetAttributeValue("r", line.Repeat > 0 ? line.Repeat : null);
        e.SetAttributeValue("i", line.Value > 0 ? line.Value : null);
        for (var i = line.Repeat; i <= line.Level; i++)
        {
            e.Add(X(line.Path[i]));
        }
        if (several)
        {
            e.Add(X(line.Value));
        }
        return e;
    }

    private static XElement Value(XNamespace n, PivotValue v, Func<string, int> formatNumber)
    {
        var e = v.Xml is { } known ? new XElement(known) : new XElement(n + "dataField", new XAttribute("name", ""), new XAttribute("fld", 0), new XAttribute("baseField", 0), new XAttribute("baseItem", 0));
        e.SetAttributeValue("name", TableInfo.Escape(v.Name));
        e.SetAttributeValue("fld", v.Field);
        if (v.Xml is null)
        {
            var name = v.Function.ToString();
            e.SetAttributeValue("subtotal", v.Function == PivotFunction.Sum ? null : char.ToLowerInvariant(name[0]) + name[1..]);
            e.SetAttributeValue("numFmtId", v.Format is { } f && f != "General" ? formatNumber(f) : null);
        }
        return e;
    }

    /// <summary>Formats and colours of a chart name fields and items by their places; those that no longer mean anything are dropped.</summary>
    private static XElement? Areas(XElement list, PivotSetup setup, IReadOnlyDictionary<int, int>? fields, IReadOnlyDictionary<int, int[]>? moved)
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
                    // The values themselves: the place among them must still exist.
                    keep &= e.Name.LocalName != "reference" || e.Elements().Where(x => x.Name.LocalName == "x").All(x => !int.TryParse((string?)x.Attribute("v"), out var v) || v < setup.Values.Count);
                    continue;
                }
                var field = (int)number;
                var now = fields is null ? field : fields.GetValueOrDefault(field, -1);
                keep &= now >= 0 && used.Contains(now);
                if (!keep)
                {
                    break;
                }
                e.SetAttributeValue("field", now);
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
    public static XElement Cache(IReadOnlyList<PivotCacheField> fields, PivotData data, XElement source, XElement? before, double now, bool date1904)
    {
        var n = before?.Name.Namespace ?? Sheet.Ns;
        var xml = before is null
            ? new XElement(n + "pivotCacheDefinition", new XAttribute(XNamespace.Xmlns + "r", Sheet.RelNs), new XAttribute("refreshOnLoad", 1), new XAttribute("createdVersion", 6), new XAttribute("refreshedVersion", 6), new XAttribute("minRefreshableVersion", 3))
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
        xml.Element(n + "cacheSource")!.AddAfterSelf(Counted(n + "cacheFields", fields.Select((f, i) => CacheField(n, f, i, data, date1904))));
        return xml;
    }

    private static XElement CacheField(XNamespace n, PivotCacheField f, int number, PivotData data, bool date1904)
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
        if (f.Own)
        {
            e.Add(Shared(n, data.Columns[f.Column], f.Listed, date1904));
        }
        else
        {
            e.SetAttributeValue("databaseField", 0);
        }
        if (f.Group is { } g)
        {
            var by = date1904 ? Serial.Offset1904 : 0;
            e.Add(new XElement(n + "fieldGroup", f.Parent is { } parent ? new XAttribute("par", parent) : null, new XAttribute("base", g.Base),
                new XElement(n + "rangePr", g.AutoStart ? null : new XAttribute("autoStart", 0), g.AutoEnd ? null : new XAttribute("autoEnd", 0), new XAttribute("groupBy", g.Unit.ToString().ToLowerInvariant()),
                    new XAttribute("startDate", PivotData.WriteDate(g.Start + by)), new XAttribute("endDate", PivotData.WriteDate(g.End + by))),
                Counted(n + "groupItems", g.Captions.Select(c => new XElement(n + "s", new XAttribute("v", TableInfo.Escape(c)))))));
        }
        if (f.Xml?.Elements().FirstOrDefault(x => x.Name.LocalName == "extLst") is { } ext)
        {
            e.Add(new XElement(ext));
        }
        return e;
    }

    /// <summary>What kinds of values there are in a column, said the way Excel says it (much of it by leaving out what is usual).</summary>
    private static XElement Shared(XNamespace n, PivotColumn column, bool listed, bool date1904)
    {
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
        if ((text ? 1 : 0) + (date ? 1 : 0) + (number ? 1 : 0) + (other ? 1 : 0) > 1)
        {
            Say("containsMixedTypes", true);
        }
        if (number)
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
                e.Add(new XElement(n + kind, v is null ? null : new XAttribute("v", v), used[i] ? null : new XAttribute("u", 1)));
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
