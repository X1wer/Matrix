// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Matrix.Sheets.Pivots;
using Matrix.Sheets.Slicers;

namespace Matrix.Sheets.Editing;

/// <summary>What can be set about the window of a slicer or a timeline; null leaves a thing as it is.</summary>
public sealed record SlicerLook
{
    public string? Caption { get; init; }

    public int? Columns { get; init; }

    /// <summary>The name of a style; an empty one means the usual style.</summary>
    public string? Style { get; init; }

    /// <summary>The height of an item, in EMU.</summary>
    public double? RowHeight { get; init; }

    public bool? IsFalling { get; init; }

    /// <summary>What has nothing to show under the other filters is not shown at all.</summary>
    public bool? HidesEmpties { get; init; }

    public TimeLevel? Level { get; init; }
}

/// <summary>
/// Slicers and timelines: windows on a sheet with buttons that filter. On a table they set its ordinary filter; on pivot tables they
/// hide items of a field, or let only some days through, without reading the list anew.
/// </summary>
public sealed partial class Editor
{
    private const string Ms2007 = "http://schemas.microsoft.com/office/2007/relationships/", Ms2011 = "http://schemas.microsoft.com/office/2011/relationships/";
    private static readonly XNamespace X14 = SlicerCache.X14, X15 = SlicerCache.X15;

    // ---- What there is to choose ----

    /// <summary>Why nothing can be chosen in it; null when it works.</summary>
    public EditRefusedException? SliceProblem(SlicerCache cache)
    {
        if (!cache.HasSource)
        {
            return new EditRefusedException("slicer.noSource");
        }
        if (cache.IsOfTable)
        {
            return IsShut(cache.Table!.Sheet, Permissions.Filter) ? Shut(cache.Table.Sheet) : null;
        }
        try
        {
            foreach (var t in cache.Pivots)
            {
                if (FieldOf(Understand(t), cache.Field) is null)
                {
                    return new EditRefusedException("slicer.noSource");
                }
                if (IsShut(t.Sheet, Permissions.Pivots))
                {
                    return Shut(t.Sheet);
                }
            }
            return null;
        }
        catch (EditRefusedException e)
        {
            return e;
        }
    }

    private static PivotField? FieldOf(PivotCase known, string name) => known.Setup.Fields.FirstOrDefault(f => f.Column >= 0 && string.Equals(f.Source, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>The fields of a pivot table that slicers and timelines go by, and those that leave something out without being shown.</summary>
    private List<PivotField> SlicedFields(PivotCase known)
    {
        var names = Book.Slicers.Of(known.Table).Select(c => c.Field).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. known.Setup.Fields.Where(f => f.Column >= 0 && (names.Contains(f.Source) || !IsPlaced(known.Setup, f.Number) && f.Entries.Any(e => e.Hidden)))];
    }

    private static bool IsPlaced(PivotSetup s, int field) => s.Rows.Contains(field) || s.Columns.Contains(field) || s.Pages.Any(p => p.Field == field);

    /// <summary>The items of a slicer in the order in which they are shown.</summary>
    public IReadOnlyList<SliceItem> SliceItems(SlicerCache cache)
    {
        if (cache.IsTimeline)
        {
            return [];
        }
        if (cache.IsOfTable)
        {
            return cache.Column >= 0 ? ColumnItems(cache.Table!, cache.Column, cache) : [];
        }
        var listed = PivotData.Child(cache.Data, "items")?.Elements().ToList() ?? [];
        List<SliceItem> Plain(XElement? data)
        {
            var names = PlainNames(data, cache.Field);
            return [.. listed.Select(e => (PivotSetup.Number(e, "x") ?? -1) is var x && x >= 0 && x < names.Count ? new SliceItem(names[x], PivotSetup.Flag(e, "s", false), !PivotSetup.Flag(e, "nd", false)) { IsBlank = names[x].Length == 0 } : null).OfType<SliceItem>()];
        }
        if (cache.Pivots is not [var first, ..])
        {
            // One that has been taken off its last table still names the copy of the data.
            return Book.Package is { } package && PivotSetup.Number(cache.Data, "pivotCacheId") is { } id ? Plain(package.PartNames.Where(p => package.TypeOf(p) == PivotWriter.CacheType).Select(package.Xml).FirstOrDefault(x => CacheNumber(x) == id)) : [];
        }
        try
        {
            var known = Understand(first);
            if (FieldOf(known, cache.Field) is { } field)
            {
                var places = field.Entries.Select((e, i) => (e.Item, i)).ToDictionary(p => p.Item, p => p.i);
                if (listed.Count == field.Entries.Count && listed.TrueForAll(e => places.ContainsKey(PivotSetup.Number(e, "x") ?? -1)))
                {
                    // Days that have gone would only pile up; Excel does not show them either.
                    bool IsPast(int place) => field.Entries[place].Missing && field.Group is null && known.Layout.ItemAt(field, place).IsDate;
                    return [.. listed.Where(e => !IsPast(places[PivotSetup.Number(e, "x")!.Value])).Select(e =>
                    {
                        var place = places[PivotSetup.Number(e, "x")!.Value];
                        return new SliceItem(SliceName(known.Layout, field, place), PivotSetup.Flag(e, "s", false), !PivotSetup.Flag(e, "nd", false), place) { IsGone = field.Entries[place].Missing, IsBlank = IsBlank(known.Layout, field, place) };
                    })];
                }
                // Not what the table has: it is told from the table.
                return Sliced(cache, [(known, known.Setup, known.Layout)], out _);
            }
        }
        catch (EditRefusedException)
        {
            // It is shown all the same, only nothing can be chosen.
        }
        return Plain(first.Cache);
    }

    /// <summary>The names of the items as the copy of the data has them, for a table this program does not understand.</summary>
    private List<string> PlainNames(XElement? data, string name)
    {
        var field = PivotData.Child(data, "cacheFields")?.Elements().FirstOrDefault(e => string.Equals(TableInfo.Unescape((string?)e.Attribute("name") ?? ""), name, StringComparison.OrdinalIgnoreCase));
        var items = field?.Descendants().FirstOrDefault(e => e.Name.LocalName == "groupItems") ?? PivotData.Child(field, "sharedItems");
        return [.. (items?.Elements() ?? []).Select(e => (string?)e.Attribute("v") is not { } v ? "" : e.Name.LocalName switch
        {
            "n" when double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) => NumberFormat.General(n, Book.Culture),
            "d" when DateTime.TryParse(v, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) => d.ToString("d", Book.Culture),
            "b" => NumberFormat.For("General").Format(v is "1" or "true", Book.Culture, Book.Date1904).Text,
            "e" when Errors.TryParse(v, out var error) => Errors.Name(error, Hungarian),
            _ => TableInfo.Unescape(v),
        })];
    }

    private static bool IsBlank(PivotLayout layout, PivotField field, int place) => field.Group is null && field.Entries[place].Caption is null && layout.ItemAt(field, place).Value.IsEmpty;

    /// <summary>What an item is called in a slicer: as in the table, or (where the table does not show the field) as in the list.</summary>
    private string SliceName(PivotLayout layout, PivotField field, int place)
    {
        if (IsBlank(layout, field, place))
        {
            return "";
        }
        if (field.Group is null && field.Entries[place].Caption is null && layout.ItemAt(field, place) is { Value.IsNumber: true } item)
        {
            // Days and numbers may stand in one column: each is called what it is, whatever the others are.
            var isAsDay = PivotData.IsDateFormat(layout.Formats(field.Number));
            if (item.IsDate && !(isAsDay && IsPlaced(layout.Setup, field.Number)))
            {
                return NumberFormat.For((field.FormatNumber is { } format ? Book.Styles.FormatOf(format) : null) ?? BuiltInFormats.ShortDate).Format(item.Value, Book.Culture, Book.Date1904).Text;
            }
            if (!item.IsDate && isAsDay)
            {
                return NumberFormat.General(item.Value.Number, Book.Culture);
            }
        }
        return layout.NameOf(field, place);
    }

    /// <summary>The items of a column of a table: what stands in it, in order, and what its filter lets through.</summary>
    private List<SliceItem> ColumnItems(TableInfo table, int column, SlicerCache cache)
    {
        var (sheet, area) = (table.Sheet, table.DataArea);
        var tests = table.Filter is { } filter ? Conditions(sheet, table.Area, filter) : [];
        var others = tests.Where(t => t.Column != column).Select(t => t.Test).ToList();
        var own = tests.Find(t => t.Column == column).Test;
        var found = new Dictionary<string, (CellValue Value, bool Shown, bool Data)>(StringComparer.CurrentCultureIgnoreCase);
        (bool Any, bool Shown, bool Data) blank = default;
        for (var r = area.Row1; r <= Math.Min(area.Row2, sheet.UsedArea.Row2); r++)
        {
            var text = Shown(sheet, r, area.Col1 + column);
            var (shown, data) = (own is null || own(r), others.TrueForAll(t => t(r)));
            if (text.Trim().Length == 0)
            {
                blank = (true, blank.Shown || shown, blank.Data || data);
            }
            else if (!found.TryGetValue(text, out var had))
            {
                found[text] = (sheet.ValueAt(r, area.Col1 + column), shown, data);
            }
            else if (shown && !had.Shown || data && !had.Data)
            {
                found[text] = (had.Value, had.Shown || shown, had.Data || data);
            }
        }
        var order = Order([.. found.Values.Select(f => f.Value)], cache.UsesLists);
        var sorted = found.OrderBy(f => f.Value.Value, cache.IsFalling ? Comparer<CellValue>.Create((x, y) => order.Compare(y, x)) : order).ThenBy(f => f.Key, StringComparer.CurrentCulture).Select(f => new SliceItem(f.Key, f.Value.Shown, f.Value.Data)).ToList();
        if (blank.Any)
        {
            sorted.Add(new SliceItem("", blank.Shown, blank.Data) { IsBlank = true });
        }
        return cache.Empties == SliceEmpties.Last ? [.. sorted.OrderBy(i => i.HasData ? 0 : 1)] : sorted;
    }

    private IComparer<CellValue> Order(IReadOnlyList<CellValue> values, bool usesLists) => PivotEntries.UsualOrder(Book) is var usual && usesLists ? PivotEntries.NamedOrder(values, usual, Book.Culture) : usual;

    /// <summary>The items as they come out of the tables: chosen are those the tables do not hide.</summary>
    /// <param name="numbers">The numbers of the items among the values of the field.</param>
    private List<SliceItem> Sliced(SlicerCache cache, IReadOnlyList<(PivotCase Known, PivotSetup Setup, PivotLayout Layout)> tables, out List<int> numbers, string? called = null)
    {
        var (_, setup, layout) = tables[0];
        numbers = [];
        if (setup.Fields.FirstOrDefault(f => f.Column >= 0 && string.Equals(f.Source, called ?? cache.Field, StringComparison.OrdinalIgnoreCase)) is not { } field)
        {
            return [];
        }
        var there = new HashSet<int>();
        foreach (var (_, s, l) in tables)
        {
            if (s.Fields.FirstOrDefault(f => f.Column >= 0 && string.Equals(f.Source, field.Source, StringComparison.OrdinalIgnoreCase)) is { } same)
            {
                var data = l.HasData(same.Number);
                there.UnionWith(same.Entries.Where((_, i) => data[i]).Select(e => e.Item));
            }
        }
        var one = setup.Pages.FirstOrDefault(p => p.Field == field.Number)?.Entry;
        var all = field.Entries.Select((e, i) => (Entry: e, Place: i, Value: e.Caption ?? (field.Group is null ? layout.ItemAt(field, i).Value : (CellValue)layout.NameOf(field, i)))).ToList();
        IEnumerable<(PivotEntry Entry, int Place, CellValue Value)> sorted;
        if (field.Group is null)
        {
            var order = Order([.. all.Select(a => a.Value)], cache.UsesLists);
            var way = cache.IsFalling ? -1 : 1;
            sorted = all.OrderBy(a => a.Value.IsEmpty).ThenBy(a => a.Value, Comparer<CellValue>.Create((x, y) => way * order.Compare(x, y)));
        }
        else if (field.Group.ByHand)
        {
            var way = cache.IsFalling ? -1 : 1;
            sorted = all.OrderBy(a => a.Value, Comparer<CellValue>.Create((x, y) => way * PivotEntries.UsualOrder(Book).Compare(x, y)));
        }
        else
        {
            sorted = cache.IsFalling ? all.OrderByDescending(a => a.Entry.Item) : all.OrderBy(a => a.Entry.Item);
        }
        var items = sorted.Select(a => (a.Entry.Item, New: new SliceItem(a.Value.IsEmpty ? "" : SliceName(layout, field, a.Place), one is { } o ? a.Place == o : !a.Entry.Hidden, there.Contains(a.Entry.Item), a.Place) { IsGone = a.Entry.Missing, IsBlank = a.Value.IsEmpty })).ToList();
        items = cache.Empties == SliceEmpties.Last ? [.. items.OrderBy(i => i.New.HasData ? 0 : 1)] : items;
        numbers = [.. items.Select(i => i.Item)];
        return [.. items.Select(i => i.New)];
    }

    // ---- Choosing ----

    /// <summary>Lets only some items through; null or all of them: everything is shown. The numbers of a pivot table stay those of its last refresh.</summary>
    /// <param name="slicer">The slicer.</param>
    /// <param name="chosen">The names of the items; an empty name means the empty cells.</param>
    public void Slice(Slicer slicer, IReadOnlyCollection<string>? chosen)
    {
        var cache = slicer.Cache;
        if (SliceProblem(cache) is { } problem)
        {
            throw problem;
        }
        var names = chosen?.ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        var items = SliceItems(cache);
        if (names is not null && !items.Any(i => names.Contains(i.Name)))
        {
            throw new EditRefusedException("slicer.nothing", cache.Field);
        }
        if (names is not null && items.All(i => i.IsGone || names.Contains(i.Name)))
        {
            names = null;
        }
        if (cache.IsOfTable)
        {
            var (table, column) = (cache.Table!, cache.Column);
            using var step = Note(slicer.Sheet, [], () => new SliceStep(slicer.Name, names is null ? null : [.. names.Order(StringComparer.Ordinal)]));
            if (names is null && (table.Filter is null || !HasCondition(table.Filter, column)))
            {
                return;
            }
            Do("undo.slice", table.Sheet, table.Area, () =>
            {
                var area = table.Area with { Row2 = table.Area.Row2 - table.TotalsRows };
                if (table.Filter is null)
                {
                    PutFilter(table.Sheet, table, new XElement(table.Xml.Name.Namespace + "autoFilter", new XAttribute("ref", A1.Range(area))));
                }
                var now = Book.Tables.First(t => t.Part == table.Part);
                var filter = table.Sheet.Filters.First(f => f.Table?.Part == table.Part);
                SetFilter(table.Sheet, filter.Area, now, column, names is null ? null : new FilterChoice { Values = [.. items.Where(i => !i.IsBlank && names.Contains(i.Name)).Select(i => i.Name)], Blanks = names.Contains("") });
            });
            return;
        }
        var tables = cache.Pivots;
        using var note = Note(slicer.Sheet, [], () => new SliceStep(slicer.Name, names is null ? null : [.. names.Order(StringComparer.Ordinal)]));
        // The names are those the first table has for the items; another one may show them in another format.
        var (one, of) = (Understand(tables[0]), FieldOf(Understand(tables[0]), cache.Field)!);
        var shown = Enumerable.Range(0, of.Entries.Count).Where(i => names?.Contains(SliceName(one.Layout, of, i)) == true).Select(i => of.Entries[i].Item).ToHashSet();
        Resliced("undo.slice", tables, (known, setup) =>
        {
            var field = FieldOf(known, cache.Field)!;
            return setup with
            {
                Fields = [.. setup.Fields.Select(f => f.Number != field.Number ? f : f with { Entries = [.. f.Entries.Select(e => e with { Hidden = names is not null && !shown.Contains(e.Item) })] })],
                Pages = [.. setup.Pages.Select(p => p.Field == field.Number ? p with { Entry = null } : p)],
            };
        });
    }

    /// <summary>Lets only the days from one to another through; null: all of them.</summary>
    /// <param name="slicer">The timeline.</param>
    /// <param name="days">The first and the last day, counted from 1900.</param>
    public void SliceDays(Slicer slicer, (double From, double To)? days)
    {
        var cache = slicer.Cache;
        if (SliceProblem(cache) is { } problem)
        {
            throw problem;
        }
        if (days is { } d)
        {
            days = (Math.Clamp(Math.Floor(Math.Min(d.From, d.To)), 1, Serial.Max), Math.Clamp(Math.Floor(Math.Max(d.From, d.To)), 1, Serial.Max));
        }
        var tables = cache.Pivots;
        using var note = Note(slicer.Sheet, [], () => new SliceDaysStep(slicer.Name, days?.From, days?.To));
        Resliced("undo.sliceDays", tables, (known, setup) =>
        {
            var field = FieldOf(known, cache.Field)!.Number;
            var rest = setup.Filters.Where(f => f.Field != field || !f.IsOfDays);
            return setup with { Filters = days is var (from, to) ? [PivotFilter.Days(field, from, to), .. rest] : [.. rest] };
        });
    }

    /// <summary>Works tables out again from the data they have, with other items left out.</summary>
    /// <param name="needsRows">Refuse it when nothing would be left.</param>
    private void Resliced(string name, IReadOnlyList<PivotTable> tables, Func<PivotCase, PivotSetup, PivotSetup> change, bool needsRows = false)
    {
        var drafts = tables.Select(t =>
        {
            var known = Understand(t);
            var now = change(known, known.Setup);
            return new PivotDraft(now, new PivotLayout(now, known.Data, known.Words, known.FormatOf, Book), known);
        }).ToList();
        if (needsRows && drafts[0] is { Setup.Rows.Count: > 0 } first && first.Layout.Rows.All(r => r.Kind == PivotLineKind.Grand))
        {
            throw new EditRefusedException("pivot.nothingLeft");
        }
        Rewrite(name, tables[0], drafts, _ => (tables[0].CachePart!, null));
    }

    /// <summary>After tables have been worked out anew their slicers and timelines say what is chosen and what has data now.</summary>
    private void TellSlicers(OoxmlPackage package, List<PivotDraft> drafts, string cachePart)
    {
        foreach (var cache in Book.Slicers.Caches.Where(c => c.PivotNames.Count > 0 && c.IsSound))
        {
            var of = drafts.Select(d => (Draft: d, Table: d.Before!.Table)).Where(d => cache.PivotNames.Any(p => p.Sheet == d.Table.Sheet.SheetId && string.Equals(p.Name, d.Table.Name, StringComparison.OrdinalIgnoreCase))).ToList();
            if (of.Count == 0)
            {
                continue;
            }
            var xml = new XElement(cache.Xml);
            // Where the field is now; one that went with a new arrangement can no longer be gone by.
            string? called = null;
            var tables = new List<(PivotCase, PivotSetup, PivotLayout)>();
            foreach (var (d, _) in of)
            {
                var old = FieldOf(d.Before!, cache.Field);
                var now = old is null ? null : d.Fields is null ? old.Number : d.Fields.TryGetValue(old.Number, out var n) ? n : (int?)null;
                if (now is { } number && d.Setup.Fields[number].Entries.Count > 0)
                {
                    called ??= d.Setup.Fields[number].Source;
                    tables.Add((d.Before!, d.Setup, d.Layout));
                }
                else
                {
                    Disconnect(xml, d.Before!.Table);
                }
            }
            // Those not worked out now still have a say in what has data.
            foreach (var t in cache.Pivots.Where(t => of.TrueForAll(o => o.Table.Part != t.Part)))
            {
                try
                {
                    var known = Understand(t);
                    tables.Add((known, known.Setup, known.Layout));
                }
                catch (EditRefusedException)
                {
                }
            }
            if (tables.Count > 0)
            {
                xml.SetAttributeValue("sourceName", TableInfo.Escape(called ?? cache.Field));
                Describe(xml, cache, tables, called, CacheNumber(package, cachePart));
            }
            package.Set(cache.Part, xml);
        }
    }

    private static void Disconnect(XElement xml, PivotTable table) => xml.Descendants().Where(e => e.Name.LocalName == "pivotTable" && PivotSetup.Number(e, "tabId") == table.Sheet.SheetId && string.Equals((string?)e.Attribute("name"), table.Name, StringComparison.OrdinalIgnoreCase)).Remove();

    /// <summary>Writes the items of a slicer, or the days of a timeline.</summary>
    private void Describe(XElement xml, SlicerCache cache, List<(PivotCase Known, PivotSetup Setup, PivotLayout Layout)> tables, string? called, int number)
    {
        if (!cache.IsTimeline)
        {
            var items = Sliced(cache, tables, out var numbers, called);
            var list = xml.Descendants().First(e => e.Name.LocalName == "tabular");
            list.SetAttributeValue("pivotCacheId", number);
            list.Elements().Where(e => e.Name.LocalName == "items").Remove();
            list.AddFirst(new XElement(X14 + "items", new XAttribute("count", items.Count), items.Select((i, n) => new XElement(X14 + "i", new XAttribute("x", numbers[n]), i.IsOn ? new XAttribute("s", 1) : null, i.HasData || cache.Empties == SliceEmpties.NotTold ? null : new XAttribute("nd", 1)))));
            return;
        }
        var (_, setup, layout) = tables[0];
        var field = setup.Fields.First(f => f.Column >= 0 && string.Equals(f.Source, called ?? cache.Field, StringComparison.OrdinalIgnoreCase));
        var state = xml.Descendants().First(e => e.Name.LocalName == "state");
        state.SetAttributeValue("pivotCacheId", number);
        var filter = setup.Filters.FirstOrDefault(f => f.Field == field.Number && f.IsOfDays);
        state.SetAttributeValue("filterType", filter?.Type is "dateEqual" or "dateBetween" ? filter.Type : "unknown");
        state.Elements().Where(e => e.Name.LocalName is "selection" or "bounds").Remove();
        XElement Span(string name, double from, double to) => new(X15 + name, new XAttribute("startDate", DayText(from)), new XAttribute("endDate", DayText(to)));
        var (first, last) = layout.DaysOf(field.Number) ?? (Serial.From(Book.Now()), Serial.From(Book.Now()));
        state.AddFirst(filter is { Type: "dateEqual" or "dateBetween" } f1 ? Span("selection", f1.Low, f1.Type == "dateEqual" ? f1.Low : f1.High) : null,
            Span("bounds", Serial.From(new DateTime(Serial.Date(first).Year, 1, 1)), Serial.From(new DateTime(Math.Min(9999, Serial.Date(last).Year + 1), 1, 1))));
    }

    private static string DayText(double serial) => (Serial.ToDateTime(Math.Floor(serial)) ?? new DateTime(1900, 1, 1)).ToString("yyyy-MM-dd'T'00:00:00", CultureInfo.InvariantCulture);

    private static XElement? Numbered(XElement? cache) => cache?.Elements().Where(e => e.Name.LocalName == "extLst").Descendants().FirstOrDefault(e => e.Name.LocalName == "pivotCacheDefinition");

    private static int? CacheNumber(XElement? cache) => PivotSetup.Number(Numbered(cache), "pivotCacheId");

    /// <summary>The number by which slicers know a copy of the data; it gets one when it has none.</summary>
    private static int CacheNumber(OoxmlPackage package, string part)
    {
        var xml = package.Xml(part)!;
        if (CacheNumber(xml) is { } known)
        {
            return known;
        }
        var number = 1 + package.PartNames.Where(p => package.TypeOf(p) == PivotWriter.CacheType).Select(p => CacheNumber(package.Xml(p)) ?? 0).DefaultIfEmpty(0).Max();
        if (Numbered(xml) is { } there)
        {
            there.SetAttributeValue("pivotCacheId", number);
        }
        else
        {
            var n = xml.Name.Namespace;
            var list = xml.Element(n + "extLst");
            if (list is null)
            {
                xml.Add(list = new XElement(n + "extLst"));
            }
            list.AddFirst(new XElement(n + "ext", new XAttribute("uri", "{725AE2AE-9491-48be-B2B4-4EB974FC3084}"), new XAttribute(XNamespace.Xmlns + "x14", X14), new XElement(X14 + "pivotCacheDefinition", new XAttribute("pivotCacheId", number))));
        }
        package.Set(part, xml);
        return number;
    }

    /// <summary>A slicer that filters nothing at the moment still shows the items of the copy of the data.</summary>
    private bool IsSliced(OoxmlPackage package, string part) => Book.Slicers.Caches.Any(c => c is { IsOfTable: false, PivotNames.Count: 0 }) && Book.Slicers.Caches.Any(c => c is { IsOfTable: false, PivotNames.Count: 0 } && PivotSetup.Number(c.Data ?? c.State, "pivotCacheId") == CacheNumber(package, part));
}
