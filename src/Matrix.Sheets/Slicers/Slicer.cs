// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Model;
using Matrix.Sheets.Pivots;

namespace Matrix.Sheets.Slicers;

/// <summary>Where the items stand that have nothing to show under the filters of the other columns.</summary>
public enum SliceEmpties { Last, InPlace, NotTold }

/// <summary>How the time is divided on a timeline; the numbers are those of the file.</summary>
public enum TimeLevel { Years, Quarters, Months, Days }

/// <summary>An item to choose, in the order in which it is shown.</summary>
/// <param name="Name">As it is written in the slicer; empty for empty cells.</param>
/// <param name="IsOn">It is let through.</param>
/// <param name="HasData">The filters of the other columns leave something of it.</param>
/// <param name="Place">Its place among the items of the field of a pivot table; -1 for a table.</param>
public sealed record SliceItem(string Name, bool IsOn, bool HasData, int Place = -1)
{
    /// <summary>No row has it any more.</summary>
    public bool IsGone { get; init; }

    /// <summary>It stands for the empty cells.</summary>
    public bool IsBlank { get; init; }
}

/// <summary>
/// What a slicer or a timeline filters, and what is chosen in it. It works on a column of a table, whose filter it only
/// shows, or on a field of one or more pivot tables that share their data.
/// </summary>
public sealed class SlicerCache
{
    internal static readonly XNamespace X14 = "http://schemas.microsoft.com/office/spreadsheetml/2009/9/main", X15 = "http://schemas.microsoft.com/office/spreadsheetml/2010/11/main";

    private readonly Workbook _book;

    internal SlicerCache(Workbook book, string part, XElement xml)
    {
        (_book, Part, Xml) = (book, part, xml);
        Name = (string?)xml.Attribute("name") ?? "";
        Field = TableInfo.Unescape((string?)xml.Attribute("sourceName") ?? "");
        IsTimeline = xml.Name.LocalName == "timelineCacheDefinition";
        PivotNames = [.. Find("pivotTables")?.Elements().Select(e => (PivotSetup.Number(e, "tabId") ?? -1, (string?)e.Attribute("name") ?? "")) ?? []];
        TableXml = Find("tableSlicerCache");
        Data = Find("tabular");
        State = Find("state");
        var order = TableXml ?? Data;
        IsFalling = (string?)order?.Attribute("sortOrder") == "descending";
        UsesLists = Sheet.Flag(order, "customListSort", true);
        ShowsGone = Sheet.Flag(order, "showMissing", true);
        Empties = (string?)order?.Attribute("crossFilter") switch { "none" => SliceEmpties.NotTold, "showItemsWithNoData" => SliceEmpties.InPlace, _ => SliceEmpties.Last };
        HidesEmpties = Find("slicerCacheHideItemsWithNoData") is not null;
    }

    public string Part { get; }

    /// <summary>Never changed in place.</summary>
    internal XElement Xml { get; }

    public string Name { get; }

    /// <summary>The name of the column.</summary>
    public string Field { get; }

    public bool IsTimeline { get; }

    /// <summary>The pivot tables by the numbers of their sheets and their names.</summary>
    internal IReadOnlyList<(int Sheet, string Name)> PivotNames { get; }

    internal XElement? TableXml { get; }

    internal XElement? Data { get; }

    internal XElement? State { get; }

    public bool IsFalling { get; }

    /// <summary>Months and the days of the week stand in the order of the year and the week.</summary>
    internal bool UsesLists { get; }

    /// <summary>Items are shown as well that no row has any more.</summary>
    public bool ShowsGone { get; }

    public SliceEmpties Empties { get; }

    /// <summary>What has nothing to show is not shown.</summary>
    public bool HidesEmpties { get; }

    private XElement? Find(string name) => Xml.Descendants().FirstOrDefault(e => e.Name.LocalName == name);

    /// <summary>The pivot tables it filters that are there.</summary>
    public IReadOnlyList<PivotTable> Pivots => [.. PivotNames.Select(p => _book.Sheets.FirstOrDefault(s => s.SheetId == p.Sheet)?.Pivots.All.FirstOrDefault(t => string.Equals(t.Name, p.Name, StringComparison.OrdinalIgnoreCase))).OfType<PivotTable>()];

    public bool IsOfTable => TableXml is not null;

    /// <summary>The table it filters.</summary>
    public TableInfo? Table => PivotSetup.Number(TableXml, "tableId") is { } id ? _book.Tables.FirstOrDefault(t => t.Id == id) : null;

    /// <summary>The place of the column in the table; -1 when it is not there.</summary>
    public int Column => Table is { } t && PivotSetup.Number(TableXml, "column") is { } id ? t.NumberedColumns.ToList().FindIndex(c => c.Id == id) : -1;

    /// <summary>There is something it can filter.</summary>
    public bool HasSource => IsOfTable ? Column >= 0 && !IsTimeline : IsSound && Pivots.Count > 0;

    /// <summary>It has the part that says what is chosen; without it nothing can be written there either.</summary>
    internal bool IsSound => IsTimeline ? State is not null : Data is not null;

    // ---- Timelines ----

    private static double? DayOf(XElement? e, string name) => DateTime.TryParse((string?)e?.Attribute(name), CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) && d.Year >= 1900 ? Serial.From(d) : null;

    /// <summary>The first and the last chosen day, counted from 1900; null when all of them are.</summary>
    public (double From, double To)? Chosen => State is { } s && PivotData.Child(s, "selection") is { } e && DayOf(e, "startDate") is { } from && DayOf(e, "endDate") is { } to && from <= to ? (Math.Floor(from), Math.Floor(to)) : null;

    /// <summary>The years with data: from the first day of the first one up to the last day of the last one.</summary>
    public (double From, double To)? Bounds
    {
        get
        {
            if (State is not { } s || PivotData.Child(s, "bounds") is not { } e || DayOf(e, "startDate") is not { } from || DayOf(e, "endDate") is not { } to || to <= from)
            {
                return null;
            }
            // The end no longer belongs to them.
            return (Math.Floor(from), Math.Max(Math.Floor(from), Math.Floor(to) - 1));
        }
    }
}

/// <summary>The window of a slicer or a timeline on a sheet. Where it lies is said by the drawing of the same name.</summary>
public sealed class Slicer
{
    internal Slicer(Sheet sheet, string part, XElement xml, SlicerCache cache)
    {
        (Sheet, Part, Xml, Cache) = (sheet, part, xml, cache);
        Name = (string?)xml.Attribute("name") ?? "";
        Caption = TableInfo.Unescape((string?)xml.Attribute("caption") ?? cache.Field);
        IsLocked = Sheet.Flag(xml, "lockedPosition", false);
        Style = (string?)xml.Attribute("style");
        Columns = Math.Clamp(PivotSetup.Number(xml, "columnCount") ?? 1, 1, 200);
        RowHeight = Math.Clamp(PivotSetup.Real(xml, "rowHeight") ?? UsualRowHeight, 50_000, 5_000_000);
        ShowsHeader = Sheet.Flag(xml, cache.IsTimeline ? "showHeader" : "showCaption", true);
        ShowsChoice = Sheet.Flag(xml, "showSelectionLabel", true);
        ShowsLevel = Sheet.Flag(xml, "showTimeLevel", true);
        Level = (TimeLevel)Math.Clamp(PivotSetup.Number(xml, "level") ?? 2, 0, 3);
    }

    /// <summary>What Excel gives an item, in EMU.</summary>
    internal const double UsualRowHeight = 257_175;

    /// <summary>The sheet it lies on; what it filters may stand on another one.</summary>
    public Sheet Sheet { get; }

    internal string Part { get; }

    internal XElement Xml { get; }

    public SlicerCache Cache { get; }

    public string Name { get; }

    /// <summary>What stands above the items.</summary>
    public string Caption { get; }

    public bool IsTimeline => Cache.IsTimeline;

    public bool IsLocked { get; }

    /// <summary>One of the styles of Excel, or one of the file; null for the usual one.</summary>
    public string? Style { get; }

    public int Columns { get; }

    /// <summary>The height of an item, in EMU.</summary>
    public double RowHeight { get; }

    public bool ShowsHeader { get; }

    /// <summary>On a timeline: the words that say which days are chosen.</summary>
    public bool ShowsChoice { get; }

    /// <summary>On a timeline: the button for years, quarters, months or days.</summary>
    public bool ShowsLevel { get; }

    public TimeLevel Level { get; }
}

/// <summary>All slicers and timelines of a workbook, as they are in the package.</summary>
public sealed class BookSlicers
{
    private readonly Dictionary<string, List<Slicer>> _on = new(StringComparer.OrdinalIgnoreCase);

    internal BookSlicers(Workbook book)
    {
        Package = book.Package;
        SheetParts = [.. book.Sheets.Select(s => s.Part)];
        if (Package is not { MainPart: { } main } package)
        {
            return;
        }
        var caches = new List<SlicerCache>();
        foreach (var rel in package.Rels(main).Where(r => r.Kind is "slicerCache" or "timelineCache" && !r.External).Take(2000))
        {
            if (package.Xml(rel.Target) is { } xml && xml.Name.LocalName is "slicerCacheDefinition" or "timelineCacheDefinition")
            {
                caches.Add(new SlicerCache(book, rel.Target, xml));
            }
        }
        Caches = caches;
        if (caches.Count == 0)
        {
            return;
        }
        foreach (var sheet in book.Sheets.Where(s => s.Part is not null && package.Has(s.Part)))
        {
            var windows = new List<Slicer>();
            foreach (var rel in package.Rels(sheet.Part!).Where(r => r.Kind is "slicer" or "timeline" && !r.External))
            {
                foreach (var e in package.Xml(rel.Target)?.Elements().Take(2000) ?? [])
                {
                    if (caches.Find(c => string.Equals(c.Name, (string?)e.Attribute("cache"), StringComparison.OrdinalIgnoreCase)) is { } cache)
                    {
                        windows.Add(new Slicer(sheet, rel.Target, e, cache));
                    }
                }
            }
            if (windows.Count > 0)
            {
                _on[sheet.Part!] = windows;
            }
        }
    }

    internal OoxmlPackage? Package { get; }

    internal IReadOnlyList<string?> SheetParts { get; }

    public IReadOnlyList<SlicerCache> Caches { get; } = [];

    public IEnumerable<Slicer> All => _on.Values.SelectMany(w => w);

    /// <summary>Those that lie on a sheet.</summary>
    public IReadOnlyList<Slicer> On(Sheet sheet) => sheet.Part is { } part && _on.TryGetValue(part, out var all) ? all : [];

    public Slicer? Named(Sheet sheet, string name) => On(sheet).FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The fields of a pivot table that slicers and timelines of the same file go by. What a field that is not shown leaves out only counts as long
    /// as there is one: Excel forgets to take the marks out of the file when a slicer is deleted.
    /// </summary>
    internal static (HashSet<string> ByItem, HashSet<string> ByDay) FieldsOf(OoxmlPackage package, int sheet, string table)
    {
        var fields = (new HashSet<string>(StringComparer.OrdinalIgnoreCase), new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        foreach (var rel in package.MainPart is { } main ? package.Rels(main).Where(r => r.Kind is "slicerCache" or "timelineCache" && !r.External).Take(2000) : [])
        {
            if (package.Xml(rel.Target) is { } xml && xml.Descendants().Any(e => e.Name.LocalName == "pivotTable" && PivotSetup.Number(e, "tabId") == sheet && string.Equals((string?)e.Attribute("name"), table, StringComparison.OrdinalIgnoreCase)))
            {
                (rel.Kind == "slicerCache" ? fields.Item1 : fields.Item2).Add(TableInfo.Unescape((string?)xml.Attribute("sourceName") ?? ""));
            }
        }
        return fields;
    }

    /// <summary>Those that filter a pivot table.</summary>
    public IEnumerable<SlicerCache> Of(PivotTable table) => Caches.Where(c => c.PivotNames.Any(p => p.Sheet == table.Sheet.SheetId && string.Equals(p.Name, table.Name, StringComparison.OrdinalIgnoreCase)));

    public IEnumerable<SlicerCache> Of(TableInfo table) => Caches.Where(c => c.IsOfTable && PivotSetup.Number(c.TableXml, "tableId") == table.Id);
}
