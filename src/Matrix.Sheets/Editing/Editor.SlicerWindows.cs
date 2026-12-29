// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Files;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Matrix.Sheets.Pivots;
using Matrix.Sheets.Slicers;

namespace Matrix.Sheets.Editing;

/// <summary>A column a slicer can go by.</summary>
/// <param name="Name">Its name in the list or table.</param>
/// <param name="HasDays">Nothing but days stand in it, so a pivot table can have a timeline for it.</param>
/// <param name="Different">How many different entries there are.</param>
public sealed record SliceField(string Name, bool HasDays, int Different);

/// <summary>Making, setting up and taking away the windows of slicers and timelines, and the parts of the file they are made of.</summary>
public sealed partial class Editor
{
    private const string SlicerType = "application/vnd.ms-excel.slicer+xml", SlicerCacheType = "application/vnd.ms-excel.slicerCache+xml", TimelineType = "application/vnd.ms-excel.timeline+xml", TimelineCacheType = "application/vnd.ms-excel.timelineCache+xml";
    private static readonly XNamespace Sle = "http://schemas.microsoft.com/office/drawing/2010/slicer", Tsle = "http://schemas.microsoft.com/office/drawing/2012/timeslicer", Mc = "http://schemas.openxmlformats.org/markup-compatibility/2006";

    /// <summary>What a slicer of a table could go by.</summary>
    public IReadOnlyList<SliceField> SliceFields(TableInfo table)
    {
        var area = table.DataArea;
        var seen = table.Columns.Select(_ => new HashSet<string>(StringComparer.CurrentCultureIgnoreCase)).ToList();
        foreach (var (row, col, v) in Book.Calculator.ValuesIn(table.Sheet, area))
        {
            if (seen[col - area.Col1] is { Count: < 1000 } column)
            {
                column.Add(Shown(table.Sheet, row, col));
            }
        }
        return [.. table.Columns.Select((c, i) => new SliceField(c, false, seen[i].Count))];
    }

    /// <summary>What a slicer or a timeline of a pivot table could go by.</summary>
    /// <exception cref="EditRefusedException">The program does not understand the table.</exception>
    public IReadOnlyList<SliceField> SliceFields(PivotTable table)
    {
        var known = Understand(table);
        return [.. known.Setup.Fields.Where(f => f.Column >= 0).Select(f =>
        {
            var column = known.Data.Columns[f.Column];
            var used = column.Used();
            var items = column.Items.Where((_, i) => used[i]).ToList();
            // Days put together by month in the field of the days itself are parted from them when a timeline is made.
            return new SliceField(f.Source, items.Count > 0 && items.TrueForAll(i => i.IsDate) && (f.Group is null || IsOwnGroup(known, f)), f.Group?.Items.Count ?? items.Count);
        })];
    }

    private static bool IsOwnGroup(PivotCase known, PivotField f) => f.Group is { OfDays: true, ByHand: false } && string.Equals(f.Source, known.Data.Columns[f.Column].Name, StringComparison.OrdinalIgnoreCase);

    /// <summary>Puts a slicer for a column of a table on its sheet.</summary>
    /// <returns>Its name.</returns>
    public string AddSlicer(TableInfo table, string column, DrawingPlace place)
    {
        CheckObjects(table.Sheet);
        CheckOpen(table.Sheet);
        if (table.HeaderRows == 0)
        {
            throw new EditRefusedException("refused.tableNoHeader");
        }
        if (table.ColumnIndex(column) is not (>= 0 and var at))
        {
            throw new EditRefusedException("slicer.noSource");
        }
        var id = table.NumberedColumns[at].Id;
        return AddWindow(table.Sheet, table.Area, place, table.Columns[at], false, made => new AddSlicerStep(column, false, place, made), () => (new XElement(X14 + "extLst", new XElement(Sheet.Ns + "ext", new XAttribute(XNamespace.Xmlns + "x", Sheet.Ns), new XAttribute("uri", "{2F2917AC-EB37-4324-AD4E-5DD8C200BD13}"),
            new XAttribute(XNamespace.Xmlns + "x15", X15), new XElement(X15 + "tableSlicerCache", new XAttribute("tableId", table.Id), new XAttribute("column", id)))), true));
    }

    /// <summary>Puts a slicer or a timeline for a pivot table on its sheet. The table is worked out from its list as it is now, since its copy of the data has to say more than before.</summary>
    /// <returns>Its name.</returns>
    public string AddSlicer(PivotTable table, string field, bool timeline, DrawingPlace place)
    {
        CheckObjects(table.Sheet);
        var known = FieldOf(Understand(table), field) ?? throw new EditRefusedException("slicer.noSource");
        if (timeline && SliceFields(table).FirstOrDefault(f => string.Equals(f.Name, known.Source, StringComparison.OrdinalIgnoreCase))?.HasDays != true)
        {
            throw new EditRefusedException("slicer.noDays", known.Source);
        }
        CheckAlone(table, known.Source, timeline, null);
        var part = table.Part;
        return AddWindow(table.Sheet, table.Full, place, known.Source, timeline, made => new AddSlicerStep(known.Source, timeline, place, made), () =>
        {
            if (timeline && known.Group is not null)
            {
                ShareCache([table]);
            }
            Refreshed("undo.addSlicer", table.Sheet.Pivots.All.First(p => p.Part == part), known.Source);
            var now = table.Sheet.Pivots.All.First(p => p.Part == part);
            if (FieldOf(Understand(now), known.Source) is null)
            {
                // The column has another name in the list by now.
                throw new EditRefusedException("slicer.noSource");
            }
            var package = Book.Package!.Clone();
            CacheNumber(package, now.CachePart!);
            if (timeline)
            {
                // Older programs than Excel 2013 would not know what lets the days through.
                var xml = new XElement(now.Xml);
                xml.SetAttributeValue("minRefreshableVersion", Math.Max(5, PivotSetup.Number(xml, "minRefreshableVersion") ?? 0));
                package.Set(part, xml);
            }
            Book.SetPackage(package);
            var pivots = new XElement((timeline ? X15 : X14) + "pivotTables", new XElement((timeline ? X15 : X14) + "pivotTable", new XAttribute("tabId", table.Sheet.SheetId), new XAttribute("name", table.Name)));
            var data = timeline ? new XElement(X15 + "state", new XAttribute("minimalRefreshVersion", 6), new XAttribute("lastRefreshVersion", 6), new XAttribute("pivotCacheId", 0), new XAttribute("filterType", "unknown"))
                : new XElement(X14 + "data", new XElement(X14 + "tabular", new XAttribute("pivotCacheId", 0)));
            return (new XElement("both", pivots, data), false);
        });
    }

    /// <summary>Two slicers that go by the same column would say different things as soon as one of them filters another table, too.</summary>
    private void CheckAlone(PivotTable table, string field, bool timeline, SlicerCache? own)
    {
        if (Book.Slicers.Of(table).Any(c => c.Part != own?.Part && c.IsTimeline == timeline && string.Equals(c.Field, field, StringComparison.OrdinalIgnoreCase)))
        {
            throw new EditRefusedException("slicer.already", table.Name, field);
        }
    }

    /// <param name="sheet">Where it lies.</param>
    /// <param name="of">The cells of what it filters.</param>
    /// <param name="column">The name of the column.</param>
    /// <param name="step">For a recording; gets the name of the window.</param>
    /// <param name="make">Makes what the cache says; and whether it belongs to an ordinary table.</param>
    private string AddWindow(Sheet sheet, Area of, DrawingPlace place, string column, bool timeline, Func<string, AddSlicerStep> step, Func<(XElement Inside, bool IsOfTable)> make)
    {
        using var note = Note(sheet, of, () => step(""));
        var window = "";
        Do("undo.addSlicer", sheet, Area.Of(place.From.Row, place.From.Col), () =>
        {
            HomePart(sheet);
            var stem = (timeline ? Hungarian ? "NatívIdősor_" : "NativeTimeline_" : Hungarian ? "Szeletelő_" : "Slicer_") + string.Concat(column.Select(c => char.IsLetterOrDigit(c) ? c : '_'));
            stem = stem.Length > 200 ? stem[..200] : stem;
            var taken = Book.Slicers.Caches.Select(c => c.Name).Concat(Book.Names.Select(n => n.Name)).Concat(Book.Tables.Select(t => t.Name)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var name = FreeAmong(taken, stem);
            var (inside, isOfTable) = make();
            var package = Book.Package!.Clone();
            // The cache.
            var n = timeline ? X15 : X14;
            var cachePart = package.FreeName(timeline ? "xl/timelineCaches/timelineCache{0}.xml" : "xl/slicerCaches/slicerCache{0}.xml");
            var cache = new XElement(n + (timeline ? "timelineCacheDefinition" : "slicerCacheDefinition"), new XAttribute("name", name), new XAttribute("sourceName", TableInfo.Escape(column)), inside.Name.LocalName == "both" ? inside.Elements() : inside);
            package.Set(cachePart, cache, timeline ? TimelineCacheType : SlicerCacheType);
            var main = package.MainPart!;
            var rel = package.AddRel(main, timeline ? Ms2011 + "timelineCache" : Ms2007 + "slicerCache", cachePart);
            var book = new XElement(Book.Xml ?? package.Xml(main)!);
            ListIn(book, timeline ? "{D0CA8CA8-9F24-4464-BF8E-62219DCF47F9}" : isOfTable ? "{46BE6895-7355-4a93-B00E-2C351335B9C9}" : "{BBE1A952-AA13-448e-AADC-164F8A28A991}", timeline || isOfTable ? X15 : X14, timeline ? "timelineCacheRefs" : "slicerCaches", (timeline ? X15 : X14) + (timeline ? "timelineCacheRef" : "slicerCache"), rel);
            Book.SetBookXml(book);
            // Excel notes its name among those of the workbook, so that nothing else gets it.
            Book.SetNames([.. Book.Names, DefinedName.From(name, null, "#N/A")]);
            // The window.
            window = FreeAmong(Book.Sheets.SelectMany(s => Book.Slicers.On(s)).Select(s => s.Name).Concat(Drawing.Of(sheet).Select(d => d.Name)).ToHashSet(StringComparer.OrdinalIgnoreCase), column.Trim() is { Length: > 0 } c ? c : name);
            var home = sheet.Part!;
            // The slicers of tables stand in another list of the sheet than those of pivot tables, so they have a part of their own.
            var uri = timeline ? "{7E03D99C-DC04-49d9-9315-930204A7B6E9}" : isOfTable ? "{3A4CF648-6AED-40f4-86FF-DC5316D8AED3}" : "{A8765BA9-456A-4dab-B4F3-ACF838C121DE}";
            var known = sheet.Element("extLst")?.Elements().FirstOrDefault(e => string.Equals((string?)e.Attribute("uri"), uri, StringComparison.OrdinalIgnoreCase))?.Descendants().Select(e => (string?)e.Attribute(Sheet.RelNs + "id")).FirstOrDefault(id => id is not null);
            var windows = known is not null && package.Rel(home, known) is { External: false } there && package.Xml(there.Target) is not null ? there.Target : null;
            var list = windows is null ? new XElement(n + (timeline ? "timelines" : "slicers")) : package.Xml(windows)!;
            list.Add(timeline
                ? new XElement(n + "timeline", new XAttribute("name", window), new XAttribute("cache", name), new XAttribute("caption", TableInfo.Escape(column)), new XAttribute("level", 2), new XAttribute("selectionLevel", 2))
                : new XElement(n + "slicer", new XAttribute("name", window), new XAttribute("cache", name), new XAttribute("caption", TableInfo.Escape(column)), new XAttribute("rowHeight", NewRowHeight)));
            if (windows is null)
            {
                windows = package.FreeName(timeline ? "xl/timelines/timeline{0}.xml" : "xl/slicers/slicer{0}.xml");
                package.Set(windows, list, timeline ? TimelineType : SlicerType);
                var id = package.AddRel(home, timeline ? Ms2011 + "timeline" : Ms2007 + "slicer", windows);
                var copy = new XElement(sheet.Xml);
                ListIn(copy, uri, timeline || isOfTable ? X15 : X14, timeline ? "timelineRefs" : "slicerList", (timeline ? X15 : X14) + (timeline ? "timelineRef" : "slicer"), id);
                Book.SetXml(sheet, copy);
            }
            else
            {
                package.Set(windows, list);
            }
            Book.SetPackage(package);
            AddDrawing("undo.addSlicer", sheet, place, (_, _, number) => Frame(window, timeline, isOfTable, number, place));
            if (!isOfTable)
            {
                // Now that it is there it can be told what the table shows.
                var first = Book.Slicers.Caches.First(x => x.Part == cachePart).Pivots[0];
                Resliced("undo.addSlicer", [first], (_, setup) => setup);
            }
        });
        note?.Add<AddSlicerStep>(s => s with { Made = window });
        return window;
    }

    /// <summary>The height of an item in a new slicer, in EMU: 24 points, a little more than in Excel, so it is easier to hit.</summary>
    private const int NewRowHeight = 304_800;

    /// <summary>Adds an entry to a list among the extensions of a sheet or a workbook.</summary>
    private static void ListIn(XElement root, string uri, XNamespace of, string listName, XName entry, string id)
    {
        var n = root.Name.Namespace;
        var all = root.Element(n + "extLst");
        if (all is null)
        {
            root.Add(all = new XElement(n + "extLst"));
        }
        var ext = all.Elements().FirstOrDefault(e => string.Equals((string?)e.Attribute("uri"), uri, StringComparison.OrdinalIgnoreCase));
        if (ext is null)
        {
            all.Add(ext = new XElement(n + "ext", new XAttribute("uri", uri), new XAttribute(XNamespace.Xmlns + (of == X15 ? "x15" : "x14"), of)));
        }
        var list = ext.Elements().FirstOrDefault(e => e.Name.LocalName == listName);
        if (list is null)
        {
            ext.Add(list = new XElement(of + listName, entry.Namespace != of ? new XAttribute(XNamespace.Xmlns + "x14", X14) : null));
        }
        list.Add(new XElement(entry, new XAttribute(XNamespace.Xmlns + "r", Sheet.RelNs), new XAttribute(Sheet.RelNs + "id", id)));
    }

    /// <summary>Takes an entry out of the extensions again, and what is empty then.</summary>
    private static void Unlist(XElement root, string id)
    {
        foreach (var e in root.Elements().Where(e => e.Name.LocalName == "extLst").Descendants().Where(e => e.Name.LocalName is "slicer" or "slicerCache" or "timelineRef" or "timelineCacheRef" && (string?)e.Attribute(Sheet.RelNs + "id") == id).ToList())
        {
            var up = e;
            while (up.Parent is { } parent && parent != root && !up.ElementsAfterSelf().Any() && !up.ElementsBeforeSelf().Any())
            {
                up = parent;
            }
            up.Remove();
        }
    }

    /// <summary>What stands in the drawing: the frame of the window, and a box with a few words for programs that do not know such windows.</summary>
    private XElement Frame(string window, bool timeline, bool isOfTable, int number, DrawingPlace place)
    {
        XNamespace needs = timeline ? Tsle : isOfTable ? "http://schemas.microsoft.com/office/drawing/2012/slicer" : "http://schemas.microsoft.com/office/drawing/2010/main";
        var prefix = timeline ? "tsle" : isOfTable ? "sle15" : "a14";
        var inside = timeline ? new XElement(Tsle + "timeslicer", new XAttribute(XNamespace.Xmlns + "tsle", Tsle), new XAttribute("name", window)) : new XElement(Sle + "slicer", new XAttribute(XNamespace.Xmlns + "sle", Sle), new XAttribute("name", window));
        XElement Pair(string name, string a, object x, string b, object y) => new(Dml + name, new XAttribute(a, x), new XAttribute(b, y));
        var words = timeline ? Hungarian ? "Idősor: az Excel 2013-as és újabb változataiban működik." : "Timeline: works in Excel 2013 and later." : Hungarian ? "Szeletelő: az Excel 2010-es és újabb változataiban működik." : "Slicer: works in Excel 2010 and later.";
        return new XElement(Mc + "AlternateContent", new XAttribute(XNamespace.Xmlns + "mc", Mc),
            new XElement(Mc + "Choice", new XAttribute(XNamespace.Xmlns + prefix, needs), new XAttribute("Requires", prefix),
                new XElement(Xdr + "graphicFrame", new XAttribute("macro", ""),
                    new XElement(Xdr + "nvGraphicFramePr", new XElement(Xdr + "cNvPr", new XAttribute("id", number), new XAttribute("name", window)), new XElement(Xdr + "cNvGraphicFramePr")),
                    new XElement(Xdr + "xfrm", Pair("off", "x", 0, "y", 0), Pair("ext", "cx", 0, "cy", 0)),
                    new XElement(Dml + "graphic", new XElement(Dml + "graphicData", new XAttribute("uri", inside.Name.NamespaceName), inside)))),
            new XElement(Mc + "Fallback",
                new XElement(Xdr + "sp", new XAttribute("macro", ""), new XAttribute("textlink", ""),
                    new XElement(Xdr + "nvSpPr", new XElement(Xdr + "cNvPr", new XAttribute("id", 0), new XAttribute("name", "")), new XElement(Xdr + "cNvSpPr", new XElement(Dml + "spLocks", new XAttribute("noTextEdit", 1)))),
                    new XElement(Xdr + "spPr", new XElement(Dml + "xfrm", Pair("off", "x", Emu(place.Corner.X), "y", Emu(place.Corner.Y)), Pair("ext", "cx", Emu(place.Size.X), "cy", Emu(place.Size.Y))), new XElement(Dml + "prstGeom", new XAttribute("prst", "rect"), new XElement(Dml + "avLst")),
                        new XElement(Dml + "solidFill", new XElement(Dml + "prstClr", new XAttribute("val", "white"))), new XElement(Dml + "ln", new XAttribute("w", 1), new XElement(Dml + "solidFill", new XElement(Dml + "prstClr", new XAttribute("val", "green"))))),
                    new XElement(Xdr + "txBody", new XElement(Dml + "bodyPr", new XAttribute("vertOverflow", "clip"), new XAttribute("horzOverflow", "clip")), new XElement(Dml + "lstStyle"), new XElement(Dml + "p", new XElement(Dml + "r", new XElement(Dml + "rPr", new XAttribute("sz", 1100)), new XElement(Dml + "t", words)))))));
    }

    // ---- How it looks ----

    /// <summary>Changes the heading, the order or the look of a slicer.</summary>
    public void SetSlicerLook(Slicer slicer, SlicerLook look)
    {
        CheckObjects(slicer.Sheet);
        using var note = Note(slicer.Sheet, [], () => new SlicerLookStep(slicer.Name, look));
        var window = new XElement(slicer.Xml);
        if (look.Caption?.Trim() is { Length: > 0 } caption)
        {
            window.SetAttributeValue("caption", TableInfo.Escape(caption.Length > 255 ? caption[..255] : caption));
        }
        if (look.Columns is { } columns && !slicer.IsTimeline)
        {
            window.SetAttributeValue("columnCount", columns <= 1 ? null : Math.Min(columns, 20));
        }
        if (look.Style is { } style)
        {
            window.SetAttributeValue("style", style.Length == 0 ? null : style);
        }
        if (look.RowHeight is { } height && !slicer.IsTimeline)
        {
            window.SetAttributeValue("rowHeight", (long)Math.Clamp(height, 100_000, 2_000_000));
        }
        if (look.Level is { } level && slicer.IsTimeline)
        {
            window.SetAttributeValue("level", (int)level);
            window.SetAttributeValue("selectionLevel", (int)level);
        }
        var cache = new XElement(slicer.Cache.Xml);
        if ((look.IsFalling is not null || look.HidesEmpties is not null) && !slicer.IsTimeline && cache.Descendants().FirstOrDefault(e => e.Name.LocalName is "tableSlicerCache" or "tabular") is { } order)
        {
            if (look.IsFalling is { } falling)
            {
                order.SetAttributeValue("sortOrder", falling ? "descending" : null);
            }
            if (look.HidesEmpties is { } hides)
            {
                cache.Descendants().Where(e => e.Name.LocalName == "slicerCacheHideItemsWithNoData").Select(e => e.Parent!).ToList().ForEach(e => e.Remove());
                if (hides)
                {
                    order.SetAttributeValue("crossFilter", null);
                    var list = cache.Elements().FirstOrDefault(e => e.Name.LocalName == "extLst");
                    if (list is null)
                    {
                        cache.Add(list = new XElement(X14 + "extLst"));
                    }
                    list.Add(new XElement(Sheet.Ns + "ext", new XAttribute(XNamespace.Xmlns + "x", Sheet.Ns), new XAttribute("uri", "{470722E0-AACD-4C17-9CDC-17EF765DBC7E}"), new XAttribute(XNamespace.Xmlns + "x15", X15), new XElement(X15 + "slicerCacheHideItemsWithNoData")));
                }
                else if (cache.Elements().FirstOrDefault(e => e.Name.LocalName == "extLst") is { HasElements: false } empty)
                {
                    empty.Remove();
                }
            }
        }
        if (XNode.DeepEquals(window, slicer.Xml) && XNode.DeepEquals(cache, slicer.Cache.Xml))
        {
            note?.Keep();
            return;
        }
        var drawing = Drawing.Of(slicer.Sheet).FirstOrDefault(d => string.Equals(d.Slicer, slicer.Name, StringComparison.OrdinalIgnoreCase));
        Do("undo.slicerLook", slicer.Sheet, Area.Of(drawing?.From.Row ?? 0, drawing?.From.Col ?? 0), () =>
        {
            var package = Book.Package!.Clone();
            var windows = package.Xml(slicer.Part)!;
            windows.Elements().First(e => ((string?)e.Attribute("name") ?? "") == slicer.Name && (string?)e.Attribute("cache") == (string?)slicer.Xml.Attribute("cache")).ReplaceWith(window);
            package.Set(slicer.Part, windows);
            package.Set(slicer.Cache.Part, cache);
            Book.SetPackage(package);
            if (look.IsFalling is not null && slicer.Cache is { IsOfTable: false } && SliceProblem(slicer.Cache) is null)
            {
                Resliced("undo.slicerLook", Book.Slicers.Caches.First(c => c.Part == slicer.Cache.Part).Pivots, (_, setup) => setup);
            }
        }, drawing);
    }

    // ---- Several pivot tables ----

    /// <summary>The pivot tables a slicer could filter together with those it filters already: those made from the same list.</summary>
    public IReadOnlyList<(PivotTable Table, bool IsOn)> SliceTables(SlicerCache cache)
    {
        if (cache.IsOfTable || cache.Pivots is not [var first, ..])
        {
            return [];
        }
        string? Home(PivotTable t)
        {
            try
            {
                var s = SourceOf(t);
                Understand(t);
                return s.Sheet.Name + "!" + (s.Table?.Name ?? A1.Cell(s.Area.Row1, s.Area.Col1) + ":" + s.Area.Cols);
            }
            catch (EditRefusedException)
            {
                return null;
            }
        }
        var home = Home(first);
        var on = cache.Pivots.Select(p => p.Part).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return home is null ? [.. cache.Pivots.Select(p => (p, true))] : [.. Book.Sheets.SelectMany(s => s.Pivots.All).Where(t => on.Contains(t.Part) || Home(t) == home).Select(t => (t, on.Contains(t.Part)))];
    }

    /// <summary>Says which pivot tables a slicer or a timeline filters. Those that come new get what is chosen in it.</summary>
    public void ConnectSlicer(Slicer slicer, IReadOnlyList<PivotTable> tables)
    {
        var cache = slicer.Cache;
        if (cache.IsOfTable || tables.Count == 0)
        {
            throw new EditRefusedException("slicer.noTables");
        }
        var before = cache.Pivots;
        if (SliceProblem(cache) is { } problem)
        {
            throw problem;
        }
        using var note = Note(slicer.Sheet, [], () => new ConnectSlicerStep(slicer.Name, [.. tables.Select(t => t.Name)]));
        var fresh = tables.Where(t => before.All(b => b.Part != t.Part)).ToList();
        var gone = before.Where(b => tables.All(t => t.Part != b.Part)).ToList();
        if (fresh.Count == 0 && gone.Count == 0)
        {
            return;
        }
        fresh.ForEach(t => CheckAlone(t, cache.Field, cache.IsTimeline, cache));
        Do("undo.connectSlicer", before[0].Sheet, before[0].Full, () =>
        {
            PivotTable Now(PivotTable t) => t.Sheet.Pivots.All.First(p => p.Part == t.Part);
            var first = before[0];
            if (fresh.Count > 0)
            {
                if (fresh.Any(t => !string.Equals(t.CachePart, first.CachePart, StringComparison.OrdinalIgnoreCase)))
                {
                    ShareCache([first, .. fresh]);
                }
                Refreshed("undo.connectSlicer", Now(first), cache.Field);
            }
            var (_, change) = ChosenIn(Now(first), Book.Slicers.Caches.First(c => c.Part == cache.Part));
            // Which tables it is about is written first, so that it is told about all of them.
            var freed = Freed(cache, gone.Select(Now));
            var package = Book.Package!.Clone();
            var xml = package.Xml(cache.Part)!;
            var list = xml.Descendants().First(e => e.Name.LocalName == "pivotTables");
            foreach (var t in gone)
            {
                Disconnect(xml, t);
            }
            list.Add(fresh.Select(t => new XElement(list.Name.Namespace + "pivotTable", new XAttribute("tabId", t.Sheet.SheetId), new XAttribute("name", t.Name))));
            if (cache.IsTimeline)
            {
                foreach (var t in fresh.Select(Now))
                {
                    var table = new XElement(t.Xml);
                    table.SetAttributeValue("minRefreshableVersion", Math.Max(5, PivotSetup.Number(table, "minRefreshableVersion") ?? 0));
                    package.Set(t.Part, table);
                }
            }
            package.Set(cache.Part, xml);
            Book.SetPackage(package);
            if (freed.Count > 0)
            {
                Rewrite("undo.connectSlicer", freed[0].Before!.Table, freed, _ => (freed[0].Before!.Table.CachePart!, null));
            }
            Resliced("undo.connectSlicer", [.. tables.Select(Now)], change);
        });
    }

    private static HashSet<int> HiddenIn(PivotCase known, PivotField field) => field.Entries.Where((e, i) => known.Setup.Pages.FirstOrDefault(p => p.Field == field.Number)?.Entry is { } one ? i != one : e.Hidden).Select(e => e.Item).ToHashSet();

    /// <summary>What one table shows of the column a slicer goes by, as a change for the others that share its data.</summary>
    private static (PivotField? Field, Func<PivotCase, PivotSetup, PivotSetup> Change) ChosenIn(PivotTable first, SlicerCache cache)
    {
        var known = Understand(first);
        if (FieldOf(known, cache.Field) is not { } field)
        {
            return (null, (_, setup) => setup);
        }
        var hidden = HiddenIn(known, field);
        var days = known.Setup.Filters.FirstOrDefault(f => f.Field == field.Number && f.IsOfDays);
        return (field, (k, setup) =>
        {
            var f = FieldOf(k, field.Source)!;
            return setup with
            {
                Fields = [.. setup.Fields.Select(x => x.Number != f.Number || cache.IsTimeline ? x : x with { Entries = [.. x.Entries.Select(e => e with { Hidden = hidden.Contains(e.Item) })] })],
                Pages = [.. setup.Pages.Select(p => p.Field == f.Number && !cache.IsTimeline ? p with { Entry = null } : p)],
                Filters = !cache.IsTimeline ? setup.Filters : [.. days is null ? Array.Empty<PivotFilter>() : [days with { Field = f.Number, Xml = null }], .. setup.Filters.Where(x => x.Field != f.Number || !x.IsOfDays)],
            };
        });
    }

    /// <summary>Two tables leave out the same of the column a slicer goes by.</summary>
    private static bool Agrees(PivotTable one, PivotTable other, SlicerCache cache)
    {
        var (a, b) = (Understand(one), Understand(other));
        if (FieldOf(a, cache.Field) is not { } f || FieldOf(b, cache.Field) is not { } g)
        {
            return true;
        }
        static (double?, double?, string?) Days(PivotCase k, PivotField of) => k.Setup.Filters.FirstOrDefault(x => x.Field == of.Number && x.IsOfDays) is { } d ? (d.Low, d.High, d.Type) : default;
        return cache.IsTimeline ? Days(a, f) == Days(b, g) : HiddenIn(a, f).SetEquals(HiddenIn(b, g));
    }

    /// <summary>Lets pivot tables made from the same list share one copy of its data, together with all that share theirs already. They are worked out anew.</summary>
    private void ShareCache(IReadOnlyList<PivotTable> tables)
    {
        var all = tables.Select(t => t.Sheet.Pivots.All.First(p => p.Part == t.Part)).SelectMany(Sharing).DistinctBy(t => t.Part).ToList();
        var cases = all.Select(Understand).ToList();
        var source = SourceOf(all[0]);
        foreach (var c in cases)
        {
            var own = SourceOf(c.Table);
            if (own.Sheet != source.Sheet || own.Area.Row1 != source.Area.Row1 || own.Area.Col1 != source.Area.Col1 || own.Area.Cols != source.Area.Cols)
            {
                throw new EditRefusedException("slicer.otherList");
            }
            if (PivotData.Child(c.Table.Cache, "calculatedItems") is not null || c.Setup.Fields.Any(f => f.Formula is not null || f.Group?.ByHand == true))
            {
                throw new EditRefusedException("slicer.cannotShare", c.Table.Name);
            }
        }
        var names = source.Names;
        // Every way of putting days or numbers together that one of them has gets a field of its own beside the columns.
        var maps = cases.Select(_ => new Dictionary<int, int>()).ToList();
        var groups = new List<(int Column, PivotGroup Group, string Name)>();
        var taken = names.ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < cases.Count; i++)
        {
            var c = cases[i];
            foreach (var f in c.Setup.Fields)
            {
                var at = IndexOf(names, c.Data.Columns[f.Column].Name);
                if (at < 0)
                {
                    if (IsUsed(c.Setup, f))
                    {
                        throw new EditRefusedException("pivot.cannot.columnGone", f.Source);
                    }
                    continue;
                }
                if (f.Group is not { } g)
                {
                    maps[i][f.Number] = at;
                    continue;
                }
                var known = groups.FindIndex(x => x.Column == at && x.Group.Unit == g.Unit && x.Group.Step == g.Step && x.Group.Start == g.Start && x.Group.AutoStart == g.AutoStart && x.Group.AutoEnd == g.AutoEnd && (g.AutoEnd || x.Group.End == g.End));
                if (known < 0)
                {
                    known = groups.Count;
                    groups.Add((at, g, FreeAmong(taken, string.Equals(f.Source, names[at], StringComparison.OrdinalIgnoreCase) ? g.Unit is PivotUnit.Ranges ? f.Source + " " : UnitName(g.Unit!.Value, g.Step) : f.Source)));
                }
                maps[i][f.Number] = names.Count + known;
            }
        }
        source = CheckGroups(source, groups.Select(g => (g.Column, g.Group.OfDays)));
        var data = PivotData.From(source.Sheet, source.Area, source.Names);
        bool Lists(int column) => groups.Exists(g => g.Column == column) || Enumerable.Range(0, cases.Count).Any(i => maps[i].Any(m => m.Value == column && cases[i].Setup.Fields[m.Key].Entries.Count > 0));
        var cache = names.Select((n, i) => new PivotCacheField(n, i) { Listed = Lists(i), Parent = groups.FindIndex(g => g.Column == i) is >= 0 and var g ? names.Count + g : null, NumberFormat = SourceFormat(source, i) is { } format ? Book.Styles.FormatNumber(format) : 0 }).ToList();
        cache.AddRange(groups.Select(g => new PivotCacheField(g.Name, g.Column, false) { Group = GroupOf(data, g.Column, g.Column, g.Group.Unit!.Value, g.Group.Step, g.Group) }));
        // Items are found again by what they are, for each table had numbers of its own for them.
        var drafts = cases.Select((c, i) => Renewed(Renumbered(c, maps[i], data), maps[i], cache, source, data, null)).ToList();
        for (var i = 0; i < drafts.Count; i++)
        {
            drafts[i] = drafts[i] with { Before = cases[i] };
        }
        var old = all.Select(t => t.CachePart!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        Rewrite("undo.pivotRefresh", all[0], drafts, package => NewCache(package, cache, data, source, null, null));
        ForgetCaches(old);
    }

    /// <summary>The same table with the items of its fields numbered as in other data that has all of them; those it does not have are left out.</summary>
    private static PivotCase Renumbered(PivotCase c, Dictionary<int, int> fields, PivotData data) => c.With(c.Setup with
    {
        Fields = [.. c.Setup.Fields.Select(f =>
        {
            if (f.Group is not null || f.Entries.Count == 0 || !fields.TryGetValue(f.Number, out var now))
            {
                return f;
            }
            var column = data.Columns[now];
            var items = c.Data.Columns[f.Column].Items;
            // Every entry keeps its place; one that has gone is entered in the new data without a row.
            return f with { Entries = [.. f.Entries.Select(e => e with { Item = column.Add(items[e.Item]) })] };
        })],
    });

    /// <summary>Takes copies of data out of the file that no pivot table shows any more.</summary>
    private void ForgetCaches(IEnumerable<string> parts)
    {
        var package = Book.Package!.Clone();
        var main = package.MainPart!;
        var book = new XElement(Book.Xml ?? package.Xml(main)!);
        var used = Book.Sheets.SelectMany(s => s.Pivots.All).Select(t => t.CachePart).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var part in parts.Where(p => !used.Contains(p)))
        {
            if (package.Rels(main).FirstOrDefault(r => string.Equals(r.Target, part, StringComparison.OrdinalIgnoreCase)) is { } rel)
            {
                var list = book.Element(book.Name.Namespace + "pivotCaches");
                list?.Elements().Where(e => (string?)e.Attribute(Sheet.RelNs + "id") == rel.Id).Remove();
                if (list?.HasElements == false)
                {
                    list.Remove();
                }
                Unlink(package, main, rel.Id);
            }
        }
        Book.SetBookXml(book);
        Book.SetPackage(package);
    }

    // ---- Taking it away ----

    /// <summary>
    /// Pivot tables as they are without a slicer or a timeline: a column they show stays filtered, as in Excel; in one they do not show nothing is left out
    /// any more, since nobody could see that something is.
    /// </summary>
    private List<PivotDraft> Freed(SlicerCache cache, IEnumerable<PivotTable> tables)
    {
        var drafts = new List<PivotDraft>();
        foreach (var t in tables)
        {
            if (!t.IsUnderstood || FieldOf(Understand(t), cache.Field) is not { } field || Understand(t) is var known && IsPlaced(known.Setup, field.Number) || Book.Slicers.Of(t).Any(c => c.Part != cache.Part && c.IsTimeline == cache.IsTimeline && string.Equals(c.Field, cache.Field, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }
            var now = known.Setup with
            {
                Fields = cache.IsTimeline ? known.Setup.Fields : [.. known.Setup.Fields.Select(f => f.Number == field.Number ? f with { Entries = [.. f.Entries.Select(e => e with { Hidden = false })] } : f)],
                Filters = cache.IsTimeline ? [.. known.Setup.Filters.Where(f => f.Field != field.Number || !f.IsOfDays)] : known.Setup.Filters,
            };
            drafts.Add(new PivotDraft(now, new PivotLayout(now, known.Data, known.Words, known.FormatOf, Book), known));
        }
        return drafts;
    }

    /// <summary>Takes the window of a slicer off its sheet. The rows of a table stay filtered, as in Excel.</summary>
    public void DeleteSlicer(Slicer slicer)
    {
        CheckObjects(slicer.Sheet);
        var drawing = Drawing.Of(slicer.Sheet).FirstOrDefault(d => string.Equals(d.Slicer, slicer.Name, StringComparison.OrdinalIgnoreCase));
        using var note = Note(slicer.Sheet, [], () => new DeleteObjectStep(slicer.Name));
        Do("undo.deleteSlicer", slicer.Sheet, Area.Of(drawing?.From.Row ?? 0, drawing?.From.Col ?? 0), () =>
        {
            var freed = Book.Slicers.All.Count(w => w.Cache.Part == slicer.Cache.Part) == 1 ? Freed(slicer.Cache, slicer.Cache.Pivots) : [];
            if (freed.Count > 0)
            {
                Rewrite("undo.deleteSlicer", freed[0].Before!.Table, freed, _ => (freed[0].Before!.Table.CachePart!, null));
            }
            RemoveWindow(slicer);
        });
    }

    private void RemoveWindow(Slicer slicer)
    {
        var (sheet, package) = (slicer.Sheet, Book.Package!.Clone());
        var home = sheet.Part!;
        if (package.Xml(slicer.Part) is { } windows)
        {
            windows.Elements().Where(e => string.Equals((string?)e.Attribute("name"), slicer.Name, StringComparison.OrdinalIgnoreCase)).Remove();
            package.Set(slicer.Part, windows);
            if (!windows.HasElements && package.Rels(home).FirstOrDefault(r => string.Equals(r.Target, slicer.Part, StringComparison.OrdinalIgnoreCase)) is { } rel)
            {
                var copy = new XElement(sheet.Xml);
                Unlist(copy, rel.Id);
                Unlink(package, home, rel.Id);
                Book.SetXml(sheet, copy);
            }
        }
        if (DrawingPart(sheet, package) is { } part && package.Xml(part) is { } root)
        {
            foreach (var anchor in Drawing.Anchors(root).Where(a => a.Descendants().Any(e => e.Name.LocalName is "slicer" or "timeslicer" && string.Equals((string?)e.Attribute("name"), slicer.Name, StringComparison.OrdinalIgnoreCase))).ToList())
            {
                (anchor.Ancestors().LastOrDefault(e => e.Name.LocalName == "AlternateContent") ?? anchor).Remove();
            }
            package.Set(part, root);
            if (!root.HasElements)
            {
                foreach (var rel in package.Rels(home).Where(r => r.Kind == "drawing").ToList())
                {
                    Unlink(package, home, rel.Id);
                }
                Book.SetXml(sheet, "drawing", null);
            }
        }
        Book.SetPackage(package);
    }

    /// <summary>What every slicer had to filter before an edit; null when there are none.</summary>
    private List<(string Part, bool HadSource, bool HadWindow)>? SlicersNow() => Book.Slicers.Caches is { Count: > 0 } caches ? [.. caches.Select(c => (c.Part, c.HasSource, Book.Slicers.All.Any(w => w.Cache.Part == c.Part)))] : null;

    /// <summary>
    /// A slicer goes with the last table it filters, and what belongs to it goes with its last window. Another name of a column or
    /// fewer pivot tables get into its description.
    /// </summary>
    private void KeepSlicers(List<(string Part, bool HadSource, bool HadWindow)>? before)
    {
        if (before is null)
        {
            return;
        }
        foreach (var (part, hadSource, hadWindow) in before)
        {
            if (Book.Slicers.Caches.FirstOrDefault(c => c.Part == part) is not { } cache)
            {
                continue;
            }
            if (hadSource && !cache.HasSource)
            {
                foreach (var name in Book.Slicers.All.Where(w => w.Cache.Part == part).Select(w => (w.Sheet, w.Name)).ToList())
                {
                    if (Book.Slicers.Named(name.Sheet, name.Name) is { } window)
                    {
                        RemoveWindow(window);
                    }
                }
            }
            if (hadWindow && !Book.Slicers.All.Any(w => w.Cache.Part == part))
            {
                // Gone with its sheet, for example: tables on others it has left something out of show all of it again.
                if (Freed(cache, cache.Pivots) is { Count: > 0 } freed)
                {
                    Rewrite("undo.deleteSlicer", freed[0].Before!.Table, freed, _ => (freed[0].Before!.Table.CachePart!, null));
                }
                var package = Book.Package!.Clone();
                var main = package.MainPart!;
                var rel = package.Rels(main).First(r => string.Equals(r.Target, part, StringComparison.OrdinalIgnoreCase));
                var book = new XElement(Book.Xml ?? package.Xml(main)!);
                Unlist(book, rel.Id);
                Unlink(package, main, rel.Id);
                Book.SetBookXml(book);
                Book.SetPackage(package);
                Book.SetNames([.. Book.Names.Where(n => !(n.Scope is null && string.Equals(n.Name, cache.Name, StringComparison.OrdinalIgnoreCase) && n.Text == "#N/A"))]);
                continue;
            }
            XElement? xml = null;
            if (cache.IsOfTable && cache.Column >= 0 && cache.Table!.Columns[cache.Column] is var column && column != cache.Field)
            {
                (xml = new XElement(cache.Xml)).SetAttributeValue("sourceName", TableInfo.Escape(column));
            }
            if (!cache.IsOfTable && cache.Pivots.Count < cache.PivotNames.Count && hadSource)
            {
                xml = new XElement(cache.Xml);
                var there = cache.Pivots.Select(p => (p.Sheet.SheetId, p.Name)).ToHashSet();
                xml.Descendants().Where(e => e.Name.LocalName == "pivotTable" && !there.Contains((PivotSetup.Number(e, "tabId") ?? -1, (string?)e.Attribute("name") ?? ""))).Remove();
            }
            if (xml is not null)
            {
                var package = Book.Package!.Clone();
                package.Set(part, xml);
                Book.SetPackage(package);
            }
        }
    }
}
