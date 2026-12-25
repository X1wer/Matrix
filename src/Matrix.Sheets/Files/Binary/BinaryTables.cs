// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Sheets.Files.Old;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;
using static Matrix.Sheets.Files.Binary.Make;

namespace Matrix.Sheets.Files.Binary;

/// <summary>Reads the smaller parts of a binary workbook: tables, notes, other workbooks, texts, slicers and queries.</summary>
internal static class BinaryTables
{
    // ---- Tables ----

    /// <summary>What formulas have to know of a table before the sheets are read: its number, its name and its columns.</summary>
    public static (uint Id, string Name, List<string> Columns)? Names(byte[] part)
    {
        var r = new BinaryPart(part);
        (uint, string)? table = null;
        var columns = new List<string>();
        try
        {
            while (r.Next())
            {
                if (r.Kind == 343)
                {
                    r.Skip(20);
                    var id = r.UInt();
                    r.Skip(40);
                    var name = r.TextOrNull();
                    table = (id, r.TextOrNull() ?? name ?? "");
                }
                else if (r.Kind == 347)
                {
                    r.Skip(24);
                    var name = r.TextOrNull();
                    columns.Add(r.TextOrNull() ?? name ?? "");
                }
            }
        }
        catch (ShortRecordException)
        {
            return null;
        }
        return table is var (number, called) && called.Length > 0 && columns.Count > 0 ? (number, called, columns) : null;
    }

    /// <summary>The style of a table, or of a pivot table.</summary>
    public static XElement Style(BinaryPart r, bool isPivot)
    {
        var flags = r.Short();
        XAttribute Say(string name, int bit) => new(name, (flags >> bit & 1) != 0 ? 1 : 0);
        var name = IfAny("name", r.TextOrNull());
        return isPivot ? E("pivotTableStyleInfo", name, Say("showRowHeaders", 4), Say("showColHeaders", 5), Say("showRowStripes", 2), Say("showColStripes", 3), Say("showLastColumn", 1))
            : E("tableStyleInfo", name, Say("showFirstColumn", 0), Say("showLastColumn", 1), Say("showRowStripes", 2), Say("showColumnStripes", 3));
    }

    /// <summary>The part of a table; null when it cannot be read.</summary>
    public static XElement? Table(byte[] part, BinaryBook book, bool hasQueries)
    {
        XElement? table = null, columns = null, column = null, style = null, more = null;
        (int Row, int Col) home = default;
        var width = 0;
        var filters = new BinaryFilters(what => book.Lost.Add(what), book.Looks.Rules);
        var r = new BinaryPart(part);
        XAttribute? Look(string name, int number) => number >= 0 && number < book.Looks.Rules ? new XAttribute(name, number) : null;
        while (r.Next())
        {
            if (filters.Take(r))
            {
                continue;
            }
            switch (r.Kind)
            {
                case 343: // BrtBeginList
                    {
                        if (r.Area() is not { } area)
                        {
                            return null;
                        }
                        (home, width) = ((area.Row1, area.Col1), area.Cols);
                        int kind = r.Int(), id = r.Int(), heads = r.Int(), totals = r.Int(), flags = r.Int();
                        int[] looks = [r.Int(), r.Int(), r.Int(), r.Int(), r.Int(), r.Int()];
                        var connection = r.Int();
                        string? name = r.TextOrNull(), shown = r.TextOrNull(), comment = r.TextOrNull(), head = r.TextOrNull(), data = r.TextOrNull(), total = r.TextOrNull();
                        if ((shown ?? name) is not { Length: > 0 } called || (flags & 2) != 0 || id <= 0 || !ExcelRules.IsName(called) || heads is not (0 or 1) || totals is not (0 or 1) || heads + totals >= area.Rows)
                        {
                            return null;
                        }
                        table = E("table", new XAttribute("id", id), If("name", name ?? called), If("displayName", called), IfAny("comment", comment), new XAttribute("ref", A1.Range(area)), kind == 3 && hasQueries ? new XAttribute("tableType", "queryTable") : null, heads == 1 ? null : new XAttribute("headerRowCount", heads),
                            On("insertRow", (flags & 4) != 0), On("insertRowShift", (flags & 8) != 0), totals > 0 ? new XAttribute("totalsRowCount", totals) : null, totals > 0 ? null : Off("totalsRowShown", (flags & 1) == 0), On("published", (flags & 16) != 0), Look("headerRowDxfId", looks[0]), Look("dataDxfId", looks[1]), Look("totalsRowDxfId", looks[2]),
                            Look("headerRowBorderDxfId", looks[4]), Look("tableBorderDxfId", looks[3]), Look("totalsRowBorderDxfId", looks[5]), IfAny("headerRowCellStyle", head), IfAny("dataCellStyle", data), IfAny("totalsRowCellStyle", total), kind == 2 && connection > 0 ? new XAttribute("connectionId", connection) : null);
                        if (kind == 2)
                        {
                            // The map it belongs to is another part, and what ties the columns to it is only half known.
                            book.Lost.Add("xmlMaps");
                            table.SetAttributeValue("connectionId", null);
                        }
                        break;
                    }
                case 345: columns = E("tableColumns", new XAttribute("count", r.Int())); break;
                case 347: // BrtBeginListCol
                    {
                        int id = r.Int(), sum = r.Int(), headLook = r.Int(), dataLook = r.Int(), totalLook = r.Int(), query = r.Int();
                        string? unique = r.TextOrNull(), name = r.TextOrNull(), total = r.TextOrNull(), head = r.TextOrNull(), data = r.TextOrNull(), last = r.TextOrNull();
                        string[] functions = ["", "average", "count", "countNums", "max", "min", "sum", "stdDev", "var", "custom"];
                        column = E("tableColumn", new XAttribute("id", id), hasQueries && unique is not null ? new XAttribute("uniqueName", TableInfo.Escape(unique)) : null, new XAttribute("name", TableInfo.Escape(name ?? unique ?? "")), sum > 0 && sum < functions.Length ? new XAttribute("totalsRowFunction", functions[sum]) : null,
                            total is null ? null : new XAttribute("totalsRowLabel", TableInfo.Escape(total)), hasQueries && query > 0 ? new XAttribute("queryTableFieldId", query) : null, Look("headerRowDxfId", headLook), Look("dataDxfId", dataLook), Look("totalsRowDxfId", totalLook), IfAny("headerRowCellStyle", head), IfAny("dataCellStyle", data), IfAny("totalsRowCellStyle", last));
                        columns?.Add(column);
                        break;
                    }
                case 351 or 352: // BrtListCCFmla, BrtListTrFmla
                    {
                        var isArray = (r.Byte() & 2) != 0;
                        if (book.Room(r.Formula(book, OldPlace.Cell).Text(home.Row, home.Col)) is { Length: > 0 } text)
                        {
                            column?.Add(E(r.Kind == 351 ? "calculatedColumnFormula" : "totalsRowFormula", On("array", isArray), text));
                        }
                        else if (r.Kind == 352)
                        {
                            column?.SetAttributeValue("totalsRowFunction", null);
                        }
                        break;
                    }
                case 513: style = Style(r, isPivot: false); break;
                case 1111: // BrtList14
                    r.Int();
                    more = Any(new XElement(X14 + "table", IfAny("altText", r.TextOrNull()), IfAny("altTextSummary", r.TextOrNull())));
                    break;
            }
        }
        var ids = columns?.Elements().Select(c => (int)c.Attribute("id")!).ToList() ?? [];
        if (table is null || columns is null || ids.Count != width || ids.Exists(i => i <= 0) || ids.Distinct().Count() < ids.Count)
        {
            // Excel would find the whole file damaged.
            return null;
        }
        columns.SetAttributeValue("count", columns.Elements().Count());
        table.Add(filters.Filter, filters.Sort, columns, style, more is null ? null : E("extLst", Ext("{504A1905-F514-4f6f-8877-14C23A59335A}", X14, "x14", more)));
        return table;
    }

    // ---- Notes ----

    public static XElement Notes(byte[] part, BinaryBook book)
    {
        XElement authors = E("authors"), list = E("commentList");
        XElement? note = null;
        var taken = new HashSet<(int, int)>();
        var r = new BinaryPart(part);
        while (r.Next())
        {
            try
            {
                switch (r.Kind)
                {
                    case 632: authors.Add(E("author", XText.Encode(r.Text()))); break; // BrtCommentAuthor
                    case 635: // BrtBeginComment
                        {
                            var author = r.Int();
                            note = r.Area() is { } area && taken.Add((area.Row1, area.Col1)) ? E("comment", new XAttribute("ref", A1.Cell(area.Row1, area.Col1)), new XAttribute("authorId", Math.Max(0, author)), new XAttribute("shapeId", 0)) : null;
                            break;
                        }
                    case 637 when note is not null: // BrtCommentText
                        note.Add(book.Looks.Text("text", r.Rich()));
                        list.Add(note);
                        note = null;
                        break;
                }
            }
            catch (ShortRecordException)
            {
                book.Lost.Add("damaged");
            }
        }
        if (!authors.HasElements)
        {
            authors.Add(E("author"));
        }
        foreach (var id in list.Elements().Select(e => e.Attribute("authorId")!).Where(a => (int)a >= authors.Elements().Count()))
        {
            id.Value = "0";
        }
        return E("comments", authors, list);
    }

    // ---- Other workbooks ----

    /// <summary>What is known of another workbook; null when it is something else (another program, an object).</summary>
    public static (XElement Xml, List<string> Sheets, List<string> Names)? OtherBook(byte[] part)
    {
        var r = new BinaryPart(part);
        XElement? book = null, name = null, data = null, row = null;
        XElement names = E("definedNames"), cells = E("sheetDataSet");
        List<string> sheets = [], called = [];
        var last = -1;
        while (r.Next())
        {
            switch (r.Kind)
            {
                case 360: // BrtBeginSupBook
                    if (r.Short() != 0)
                    {
                        return null;
                    }
                    book = E("externalBook", new XAttribute(XNamespace.Xmlns + "r", Sheet.RelNs), Rel(r.Text()));
                    break;
                case 359: // BrtSupTabs
                    for (int i = 0, n = r.Int(); i < n; i++)
                    {
                        sheets.Add(r.Text());
                    }
                    break;
                case 577: // BrtSupNameStart
                    called.Add(r.Text());
                    names.Add(name = E("definedName", If("name", called[^1])));
                    break;
                case 585 when name is not null: // BrtSupNameFmla
                    if (r.Int() > 0 && Meaning(r, sheets) is { } text)
                    {
                        name.Add(new XAttribute("refersTo", "=" + text));
                    }
                    break;
                case 586 when name is not null: // BrtSupNameBits
                    {
                        var isOwn = (r.Short() & 1) != 0;
                        var sheet = r.Int();
                        if (isOwn)
                        {
                            called[^1] = "_xlnm." + called[^1];
                            name.SetAttributeValue("name", XText.Encode(called[^1]));
                        }
                        if (sheet > 0 && sheet <= sheets.Count)
                        {
                            name.Add(new XAttribute("sheetId", sheet - 1));
                        }
                        break;
                    }
                case 363: // BrtExternTableStart
                    cells.Add(data = E("sheetData", new XAttribute("sheetId", r.Int()), On("refreshError", (r.Byte() & 1) != 0)));
                    (row, last) = (null, -1);
                    break;
                case 366: // BrtExternRowHdr
                    {
                        var at = r.Int();
                        row = at > last && at < A1.MaxRows ? E("row", new XAttribute("r", at + 1)) : null;
                        last = Math.Max(last, at);
                        data?.Add(row);
                        break;
                    }
                case >= 367 and <= 371 when row is not null: // a cell as it was last seen
                    {
                        var col = r.Int();
                        if (col < 0 || col >= A1.MaxCols)
                        {
                            break;
                        }
                        var number = (string)row.Attribute("r")!;
                        var (type, value) = r.Kind switch { 368 => (null, Number(r.Double())), 369 => ("b", r.Byte() != 0 ? "1" : "0"), 370 => ("e", OldFormula.ErrorText(r.Byte()) ?? "#VALUE!"), 371 => ("str", XText.Encode(r.Text())), _ => ((string?)null, (string?)null) };
                        row.Add(E("cell", new XAttribute("r", A1.Col(col) + number), type is null ? null : new XAttribute("t", type), value is null ? null : E("v", value)));
                        break;
                    }
            }
        }
        if (book is null)
        {
            return null;
        }
        book.Add(sheets.Count > 0 ? E("sheetNames", sheets.Select(s => E("sheetName", If("val", s)))) : null, names.HasElements ? names : null, cells.HasElements ? cells : null);
        return (E("externalLink", book), sheets, called);
    }

    /// <summary>What a name of another workbook means there; null when that is not a cell or an area.</summary>
    private static string? Meaning(BinaryPart r, List<string> sheets)
    {
        int kind = r.Byte();
        if (kind is not (0x3A or 0x3B))
        {
            return null;
        }
        int first = (short)r.Short(), last = (short)r.Short();
        if (first < 0 || last < first || last >= sheets.Count)
        {
            return null;
        }
        Area area;
        if (kind == 0x3A)
        {
            var row = r.Short();
            area = Area.Of(row, r.Short() & 0x3FFF);
        }
        else
        {
            int row1 = r.Short(), row2 = r.Short(), col1 = r.Short() & 0x3FFF, col2 = r.Short() & 0x3FFF;
            area = new Area(row1, col1, row2, col2);
        }
        return area.Row1 < 0 || area.Row2 < area.Row1 || area.Col2 < area.Col1 || area.Row2 >= A1.MaxRows ? null : Printer.SheetPrefix(new SheetSpec(sheets[first], first == last ? null : sheets[last])) + A1.AbsRange(area);
    }

    // ---- Descriptions of cells and values ----

    /// <summary>What the cells with results of several cells, and values with parts, are marked with.</summary>
    public static (XElement Xml, int Cells, int Values)? Marks(byte[] part)
    {
        XNamespace dynamic = "http://schemas.microsoft.com/office/spreadsheetml/2017/dynamicarray", rich = "http://schemas.microsoft.com/office/spreadsheetml/2017/richdata";
        XElement types = E("metadataTypes"), cells = E("cellMetadata"), values = E("valueMetadata"), all = E("metadata", types);
        XElement? later = null, block = null, list = null;
        var r = new BinaryPart(part);
        while (r.Next())
        {
            switch (r.Kind)
            {
                case 335: // BrtMdtinfo
                    {
                        int flags = r.Int(), version = r.Int();
                        string?[] names = ["ghostRow", "ghostCol", "edit", "delete", "copy", "pasteAll", "pasteFormulas", "pasteValues", "pasteFormats", "pasteComments", "pasteDataValidation", "pasteBorders", "pasteColWidths", "pasteNumberFormats", "merge", "splitFirst", "splitAll", "rowColShift", "clearAll", "clearFormats", "clearContents",
                            "clearComments", "assign", null, null, null, null, null, "coerce", "adjust", "cellMeta"];
                        types.Add(E("metadataType", If("name", r.Text()), new XAttribute("minSupportedVersion", version), names.Select((n, i) => n is null ? null : On(n, (flags >> i & 1) != 0))));
                        break;
                    }
                case 339: // BrtBeginEsfmd
                    {
                        var count = r.Int();
                        all.Add(later = E("futureMetadata", If("name", r.Text()), new XAttribute("count", count)));
                        break;
                    }
                case 52: later?.Add(block = E("bk")); break; // BrtBeginFmd
                case 4097: // BrtEndDynamicArrayPr
                    {
                        var flags = r.Short();
                        block?.Add(E("extLst", E("ext", new XAttribute("uri", "{bdbb8cdc-fa1e-496e-a857-3c3f30c029c3}"), new XElement(dynamic + "dynamicArrayProperties", new XAttribute(XNamespace.Xmlns + "xda", dynamic), new XAttribute("fDynamic", flags & 1), new XAttribute("fCollapsed", flags >> 1 & 1)))));
                        break;
                    }
                case 5003: // BrtEndRichValueBlock
                    r.Int();
                    block?.Add(E("extLst", E("ext", new XAttribute("uri", "{3e2802c4-a4d2-4d8b-9148-e3be6c30e623}"), new XElement(rich + "rvb", new XAttribute(XNamespace.Xmlns + "xlrd", rich), new XAttribute("i", r.Int())))));
                    break;
                case 337: // BrtBeginEsmdb
                    r.Int();
                    list = r.Flag() ? cells : values;
                    break;
                case 51: // BrtMdb
                    {
                        var one = E("bk");
                        for (int i = 0, n = r.Int(); i < n; i++)
                        {
                            one.Add(E("rc", new XAttribute("t", r.Int()), new XAttribute("v", r.Int())));
                        }
                        list?.Add(one);
                        break;
                    }
                case 332 or 333 or 334 or 336 or 338 or 340 or 53 or 4096 or 5002 or 35 or 36 or 37 or 38 or 3072: break;
                default: return null; // members of a cube and the like
            }
        }
        if (r.IsCut || !types.HasElements)
        {
            return null;
        }
        int marked = cells.Elements().Count(), valued = values.Elements().Count();
        types.Add(new XAttribute("count", types.Elements().Count()));
        cells.Add(new XAttribute("count", marked));
        values.Add(new XAttribute("count", valued));
        all.Add(marked > 0 ? cells : null, valued > 0 ? values : null);
        return (all, marked, valued);
    }

    // ---- Slicers ----

    /// <summary>The windows of slicers on a sheet.</summary>
    public static XElement Slicers(byte[] part)
    {
        var all = new XElement(X14 + "slicers");
        var r = new BinaryPart(part);
        while (r.Next())
        {
            if (r.Kind == 1083) // BrtBeginSlicer
            {
                int flags = r.Byte(), start = r.Int(), columns = r.Int(), level = r.Int(), height = r.Int();
                string name = r.Text(), cache = r.Text();
                all.Add(new XElement(X14 + "slicer", If("name", name), If("cache", cache), (flags & 2) != 0 ? If("caption", r.Text()) : null, start > 0 ? new XAttribute("startItem", start) : null, columns > 1 ? new XAttribute("columnCount", columns) : null, Off("showCaption", (flags & 1) == 0),
                    level > 0 ? new XAttribute("level", level) : null, (flags & 4) != 0 ? If("style", r.Text()) : null, On("lockedPosition", (flags & 8) != 0), new XAttribute("rowHeight", height)));
            }
        }
        return all;
    }

    /// <summary>What a slicer chooses from; null when it belongs to a cube, or to pivot tables that are not taken along.</summary>
    /// <param name="part">The part.</param>
    /// <param name="hasCache">Whether the copied data with a number are there.</param>
    public static XElement? SlicerCache(byte[] part, Func<int, bool> hasCache)
    {
        XElement cache = new(X14 + "slicerCacheDefinition"), tables = new(X14 + "pivotTables"), extensions = new(X14 + "extLst");
        XElement? data = null;
        string[] orders = ["", "ascending", "descending"], filters = ["none", "showItemsWithDataAtTop", "showItemsWithNoData"];
        XAttribute? Order(int flags) => (flags & 3) == 2 ? new XAttribute("sortOrder", orders[2]) : null;
        XAttribute? Cross(int flags) => (flags >> 2 & 3) is var c and not 1 && c < 3 ? new XAttribute("crossFilter", filters[c]) : null;
        var r = new BinaryPart(part);
        while (r.Next())
        {
            switch (r.Kind)
            {
                case 1077: cache.Add(If("name", r.Text()), If("sourceName", r.Text())); break; // BrtBeginSlicerCacheDef
                case 1085: // BrtSlicerCachePivotTables
                    for (int i = 0, n = r.Int(); i < n; i++)
                    {
                        tables.Add(new XElement(X14 + "pivotTable", new XAttribute("tabId", r.UInt()), If("name", r.Text())));
                    }
                    break;
                case 1100: // BrtBeginSlicerCacheNative
                    {
                        r.Int();
                        int id = r.Int(), flags = r.Byte();
                        if (!hasCache(id))
                        {
                            return null;
                        }
                        data = new XElement(X14 + "tabular", new XAttribute("pivotCacheId", id), Order(flags), Off("customListSort", (flags & 0x10) == 0), Off("showMissing", (flags & 0x20) == 0), Cross(flags));
                        break;
                    }
                case 1102 when data is not null: // BrtSlicerCacheNativeItem
                    {
                        var count = r.Int();
                        var items = new XElement(X14 + "items", new XAttribute("count", count));
                        for (var i = 0; i < count; i++)
                        {
                            var index = r.Int();
                            var flags = r.Byte();
                            items.Add(new XElement(X14 + "i", new XAttribute("x", index), On("s", (flags & 1) != 0), On("nd", (flags & 2) != 0)));
                        }
                        data.Add(items);
                        break;
                    }
                case 2077: // BrtBeginTableSlicerCache
                    {
                        r.Int();
                        int column = r.Int(), table = r.Int(), flags = r.Byte();
                        extensions.Add(new XElement(N + "ext", new XAttribute(XNamespace.Xmlns + "x15", X15), new XAttribute("uri", "{2F2917AC-EB37-4324-AD4E-5DD8C200BD13}"),
                            new XElement(X15 + "tableSlicerCache", new XAttribute("tableId", table), new XAttribute("column", column), Order(flags), Off("customListSort", (flags & 0x10) == 0), Cross(flags))));
                        break;
                    }
                case 2105: // BrtSlicerCacheHideItemsWithNoData
                    r.Int();
                    if ((r.Int() & 1) != 0)
                    {
                        extensions.Add(new XElement(N + "ext", new XAttribute(XNamespace.Xmlns + "x15", X15), new XAttribute("uri", "{470722E0-AACD-4C17-9CDC-17EF765DBC7E}"), new XElement(X15 + "slicerCacheHideItemsWithNoData")));
                    }
                    break;
                case 1086 or 2054: return null; // for a cube, or for pivot tables without a sheet
            }
        }
        if (data is null && !extensions.HasElements || cache.Attribute("name") is null)
        {
            return null;
        }
        cache.Add(new XAttribute(XNamespace.Xmlns + "x", N.NamespaceName), tables.HasElements ? tables : null, data is null ? null : new XElement(X14 + "data", data), extensions.HasElements ? extensions : null);
        return cache;
    }

    // ---- Queries ----

    /// <summary>Where data from outside come from; null when one of the connections is of a kind that is not known here.</summary>
    public static XElement? Connections(byte[] part)
    {
        var all = E("connections");
        XElement? one = null, text = null, fields = null;
        var r = new BinaryPart(part);
        while (r.Next())
        {
            switch (r.Kind)
            {
                case 201: // BrtBeginExtConnection
                    {
                        int refreshed = r.Byte(), least = r.Byte(), password = r.Byte();
                        r.Byte();
                        int minutes = r.Short(), flags = r.Short(), has = r.Short(), kind = r.Int(), again = r.Int(), id = r.Int(), credentials = r.Byte();
                        bool Is(int bit) => (flags >> bit & 1) != 0;
                        string? source = (has & 1) != 0 ? r.Text() : null, file = (has & 2) != 0 ? r.Text() : null, description = (has & 4) != 0 ? r.Text() : null;
                        var name = r.Text();
                        var application = (has & 0x10) != 0 ? r.Text() : null;
                        one = E("connection", new XAttribute("id", id), If("sourceFile", source), If("odcFile", file), On("keepAlive", Is(0)), minutes > 0 ? new XAttribute("interval", minutes) : null, If("name", name), If("description", description), kind > 0 ? new XAttribute("type", kind) : null,
                            again > 1 ? new XAttribute("reconnectionMethod", again) : null, new XAttribute("refreshedVersion", refreshed), least > 0 ? new XAttribute("minRefreshableVersion", least) : null, On("savePassword", password == 1), On("new", Is(1)), On("deleted", Is(2)), On("onlyUseConnectionFile", Is(3)), On("background", Is(4)),
                            On("refreshOnLoad", Is(5)), On("saveData", Is(6)), credentials switch { 1 => new XAttribute("credentials", "none"), 2 => new XAttribute("credentials", "stored"), _ => null }, If("singleSignOnId", application));
                        all.Add(one);
                        break;
                    }
                case 203: // BrtBeginECDbProps
                    {
                        int kind = r.Int(), has = r.Byte();
                        var connection = r.Text();
                        var command = (has & 2) != 0 ? r.Text() : null;
                        one?.Add(E("dbPr", If("connection", connection), If("command", command), (has & 1) != 0 ? If("serverCommand", r.Text()) : null, kind is > 0 and not 2 ? new XAttribute("commandType", kind) : null));
                        break;
                    }
                case 538: // BrtBeginECTxtWiz
                    {
                        int flags = r.Int(), own = r.Short(), first = r.Int();
                        char point = (char)r.Byte(), thousands = (char)r.Byte();
                        bool Is(int bit) => (flags >> bit & 1) != 0;
                        var file = r.Text();
                        text = E("textPr", Off("prompt", !Is(21)), (flags & 3) switch { 0 => new XAttribute("fileType", "mac"), 2 => new XAttribute("fileType", "dos"), _ => null }, first is > 1 ? new XAttribute("firstRow", first) : null, If("sourceFile", file), Off("delimited", !Is(12)),
                            point != '.' ? If("decimal", point.ToString()) : null, thousands != ',' ? If("thousands", thousands.ToString()) : null, Off("tab", !Is(13)), On("space", Is(14)), On("comma", Is(15)), On("semicolon", Is(16)), On("consecutive", Is(17)), Is(22) && own > 0 ? If("delimiter", ((char)own).ToString()) : null,
                            (flags >> 18 & 3) switch { 1 => new XAttribute("qualifier", "singleQuote"), 2 or 3 => new XAttribute("qualifier", "none"), _ => null });
                        one?.Add(text);
                        break;
                    }
                case 540: text?.Add(fields = E("textFields", new XAttribute("count", r.Int()))); break; // BrtBeginECTWFldInfoLst
                case 542: // BrtBeginECTwFldInfo
                    {
                        int kind = r.Int(), start = r.Int();
                        string[] kinds = ["general", "text", "MDY", "DMY", "YMD", "MYD", "DYM", "YDM", "skip", "EMD"];
                        fields?.Add(E("textField", kind > 0 && kind < kinds.Length ? new XAttribute("type", kinds[kind]) : null, start > 0 ? new XAttribute("position", start) : null));
                        break;
                    }
                case 202 or 204 or 429 or 430 or 539 or 541 or 35 or 36 or 37 or 38 or 3072: break;
                default: return null;
            }
        }
        return all.HasElements && !r.IsCut ? all : null;
    }

    /// <summary>How the answer of a query lies on the sheet; null when it is of a kind that is not known here.</summary>
    public static XElement? Query(byte[] part)
    {
        XElement? all = null, refresh = null, fields = null, sort = null;
        var r = new BinaryPart(part);
        while (r.Next())
        {
            switch (r.Kind)
            {
                case 447: // BrtBeginQSI
                    {
                        int flags = r.Int(), auto = r.Short(), connection = r.Int();
                        bool Is(int bit) => (flags >> bit & 1) != 0;
                        XAttribute Say(string name, int bit) => new(name, Is(bit) ? 1 : 0);
                        all = E("queryTable", If("name", r.Text()), Off("headers", !Is(0)), On("rowNumbers", Is(1)), On("disableRefresh", Is(2)), Off("backgroundRefresh", !Is(3)), On("firstBackgroundRefresh", Is(4)), On("refreshOnLoad", Is(5)),
                            Is(7) ? new XAttribute("growShrinkType", "overwriteClear") : Is(6) ? null : new XAttribute("growShrinkType", "insertClear"), On("fillFormulas", Is(8)), On("removeDataOnSave", !Is(9)), On("disableEdit", Is(10)), Off("preserveFormatting", !Is(11)), Off("adjustColumnWidth", !Is(12)),
                            On("intermediate", Is(13)), new XAttribute("connectionId", connection), new XAttribute("autoFormatId", auto), Say("applyNumberFormats", 14), Say("applyBorderFormats", 17), Say("applyFontFormats", 15), Say("applyPatternFormats", 18), Say("applyAlignmentFormats", 16), Say("applyWidthHeightFormats", 19));
                        break;
                    }
                case 449: // BrtBeginQSIR
                    {
                        int flags = r.Short(), next = r.Int(), left = r.Short(), right = r.Short();
                        bool Is(int bit) => (flags >> bit & 1) != 0;
                        all?.Add(refresh = E("queryTableRefresh", Off("preserveSortFilterLayout", !Is(0)), On("fieldIdWrapped", Is(3)), Off("headersInLastRefresh", !Is(4)), (flags >> 5 & 31) is > 0 and var version ? new XAttribute("minimumVersion", version) : null, new XAttribute("nextId", next),
                            left > 0 ? new XAttribute("unboundColumnsLeft", left) : null, right > 0 ? new XAttribute("unboundColumnsRight", right) : null));
                        break;
                    }
                case 455: refresh?.Add(fields = E("queryTableFields", new XAttribute("count", r.Int()))); break; // BrtBeginQSIFs
                case 457: // BrtBeginQSIF
                    {
                        int flags = r.Int(), id = r.Int(), column = r.Int();
                        bool Is(int bit) => (flags >> bit & 1) != 0;
                        fields?.Add(E("queryTableField", new XAttribute("id", id), Is(4) ? If("name", r.Text()) : null, Off("dataBound", Is(0)), On("rowNumbers", Is(2)), On("fillFormulas", Is(1)), On("clipped", Is(3)), column > 0 ? new XAttribute("tableColumnId", column) : null));
                        break;
                    }
                case 453: // BrtBeginDeletedName
                    if (refresh is not null)
                    {
                        var gone = refresh.Element(N + "queryTableDeletedFields");
                        if (gone is null)
                        {
                            refresh.Add(gone = E("queryTableDeletedFields", new XAttribute("count", 0)));
                        }
                        gone.Add(E("deletedField", If("name", r.Text())));
                        gone.SetAttributeValue("count", gone.Elements().Count());
                    }
                    break;
                case 530 or 531 or 532 or 533: sort = E("sortState"); break;
                case 448 or 450 or 451 or 452 or 454 or 456 or 458 or 35 or 36 or 37 or 38 or 3072: break;
                default: return null;
            }
        }
        return sort is not null || r.IsCut ? null : all;
    }
}
