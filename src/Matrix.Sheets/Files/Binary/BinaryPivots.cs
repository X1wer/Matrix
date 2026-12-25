// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Files.Old;
using Matrix.Sheets.Model;
using static Matrix.Sheets.Files.Binary.Make;

namespace Matrix.Sheets.Files.Binary;

/// <summary>Something in a pivot table that is not known here. Such a table is left out as a whole: half of it would show wrong numbers.</summary>
internal sealed class UnknownPivotException(string what) : Exception(what)
{
    /// <summary>What an end belongs to; there may be one without its beginning.</summary>
    public static T Begun<T>(T? it)
        where T : class => it ?? throw new UnknownPivotException("an end without its beginning");
}

/// <summary>
/// Reads pivot tables and the copies of the data they are made from. The records follow the elements of a new file closely; nested ones have
/// a record for the beginning and one for the end.
/// </summary>
internal sealed class BinaryPivots(BinaryBook book)
{
    private static readonly string[] Functions = ["sum", "count", "average", "max", "min", "product", "countNums", "stdDev", "stdDevp", "var", "varp"];
    private static readonly string[] Subtotals = ["default", "sum", "countA", "avg", "max", "min", "product", "count", "stdDev", "stdDevP", "var", "varP"];
    private static readonly string[] Items = ["data", .. Subtotals, "grand", "blank"];

    /// <summary>A field of the copied data: how its values stand in the lines.</summary>
    private readonly record struct Field(int Items, bool IsNumber, bool IsDate, bool IsOfData);

    private readonly List<Field> _fields = [];

    /// <summary>A number that can only be a count, or the place of something in a list.</summary>
    private static int Counted(int v) => v >= 0 ? v : throw new UnknownPivotException("a count below nothing");

    private static UnknownPivotException Unknown(BinaryPart r) => new("record " + r.Kind.ToString(CultureInfo.InvariantCulture));

    // ---- Values ----

    private static string Date(BinaryPart r)
    {
        int year = r.Short(), month = r.Short(), day = r.Byte(), hour = r.Byte(), minute = r.Byte(), second = r.Byte();
        // The day before the first one is that of times alone.
        return day == 0 ? $"1899-12-30T{hour:00}:{minute:00}:{second:00}" : $"{year:0000}-{month:00}-{day:00}T{hour:00}:{minute:00}:{second:00}";
    }

    private static string DateOf(double days) => double.IsFinite(days) && days is >= 0 and < 2_958_466 ? DateTime.FromOADate(days < 60 && days >= 1 ? days + 1 : days).ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture) : "1900-01-01T00:00:00";

    private static string ErrorName(int code) => OldFormula.ErrorText(code) ?? "#VALUE!";

    /// <summary>A value among those a field can have.</summary>
    private static XElement Item(BinaryPart r)
    {
        XElement e = r.Kind switch
        {
            20 or 27 => E("m"),
            21 or 28 => E("n", new XAttribute("v", Number(r.Double()))),
            22 or 29 => E("b", new XAttribute("v", r.Byte() != 0 ? 1 : 0)),
            23 or 30 => E("e", new XAttribute("v", ErrorName(r.Byte()))),
            24 or 31 => E("s", Text(r.Text())),
            25 or 32 => E("d", new XAttribute("v", Date(r))),
            _ => throw Unknown(r),
        };
        if (r.Kind >= 27)
        {
            var flags = r.Short();
            e.Add(On("u", (flags & 1) != 0), On("f", (flags & 2) != 0), (flags & 4) != 0 ? If("c", r.TextOrNull()) : null);
            if (r.Int() != 0)
            {
                throw new UnknownPivotException("properties of members");
            }
        }
        return e;
    }

    private static XAttribute Text(string s) => new("v", TableInfo.Escape(s));

    /// <summary>Many values of the same kind in one record.</summary>
    private static IEnumerable<XElement> Run(BinaryPart r)
    {
        int kind = r.Short(), count = r.Int();
        for (var i = 0; i < count; i++)
        {
            yield return kind switch
            {
                1 => E("n", new XAttribute("v", Number(r.Double()))),
                2 => E("s", Text(r.Text())),
                0x10 => E("e", new XAttribute("v", ErrorName(r.Byte()))),
                0x20 => E("d", new XAttribute("v", Date(r))),
                _ => throw Unknown(r),
            };
        }
    }

    // ---- The copy of the data ----

    /// <summary>What the names in a formula of a pivot table mean: a field, or an item of one.</summary>
    private sealed class FieldName
    {
        public int Field { get; init; }

        public bool IsWrong { get; init; }

        public List<(int Field, int Item)> Items { get; } = [];
    }

    private static string Quoted(string name) => name.Length > 0 && (char.IsLetter(name[0]) || name[0] == '_') && name.All(c => char.IsLetterOrDigit(c) || c is '_' or '.') && !A1.TryCell(name, out _, out _) ? name : "'" + name.Replace("'", "''", StringComparison.Ordinal) + "'";

    /// <summary>Works out a formula once the names behind it have been read.</summary>
    private string Say(OldFormula formula, List<FieldName> names, XElement fields)
    {
        var all = fields.Elements().ToList();
        string NameOf(int i) => i >= 0 && i < all.Count ? (string)all[i].Attribute("name")! : throw new UnknownPivotException("a field that is not there");
        string ItemOf(int field, int item) => all[field].Element(N + "sharedItems")?.Elements().ElementAtOrDefault(item)?.Attribute("v")?.Value is { } v ? v : throw new UnknownPivotException("an item that is not there");
        book.Fields = [.. names.Select(n => n.IsWrong ? "#NAME?" : n.Items.Count switch
        {
            0 => Quoted(TableInfo.Unescape(NameOf(n.Field))),
            1 => Quoted(TableInfo.Unescape(NameOf(n.Items[0].Field))) + "[" + Quoted(TableInfo.Unescape(ItemOf(n.Items[0].Field, n.Items[0].Item))) + "]",
            _ => throw new UnknownPivotException("an item of several fields"),
        })];
        return formula.Text(0, 0) is { Length: > 0 } text ? text : throw new UnknownPivotException("a formula");
    }

    /// <summary>The description of the copied data, and whether its lines are in the file.</summary>
    /// <param name="part">The part.</param>
    /// <param name="hasRel">Whether a relationship leads to something that is there.</param>
    public XElement Cache(byte[] part, Func<string, bool> hasRel)
    {
        _fields.Clear();
        XElement cache = E("pivotCacheDefinition", new XAttribute(XNamespace.Xmlns + "r", Sheet.RelNs)), source = E("cacheSource"), fields = E("cacheFields"), calculated = E("calculatedItems"), extensions = E("extLst");
        XElement? field = null, shared = null, group = null, list = null, calculation = null;
        OldFormula? formula = null;
        List<FieldName> names = [];
        var areas = new Areas();
        var r = new BinaryPart(part);
        var isEnded = false;
        while (r.Next())
        {
            if (calculation is not null && areas.Take(r))
            {
                continue;
            }
            switch (r.Kind)
            {
                case 179: // BrtBeginPivotCacheDef
                    {
                        int refreshed = r.Byte(), least = r.Byte(), created = r.Byte(), flags = r.Byte(), kept = r.Int();
                        var when = r.Double();
                        int more = r.Byte(), records = r.Int();
                        bool Is(int bit) => (flags >> bit & 1) != 0;
                        var who = (more & 1) != 0 ? r.Text() : null;
                        var rel = (more & 2) != 0 ? r.Text() : null;
                        cache.Add(rel is not null && hasRel(rel) ? Rel(rel) : null, On("invalid", Is(1)), Off("saveData", !Is(0)), On("refreshOnLoad", Is(2)), On("optimizeMemory", Is(3)), Off("enableRefresh", !Is(4)), IfAny("refreshedBy", who), when > 0 && double.IsFinite(when) ? new XAttribute("refreshedDate", Number(when)) : null,
                            On("backgroundQuery", Is(5)), kept >= 0 ? new XAttribute("missingItemsLimit", kept) : null, new XAttribute("createdVersion", created), new XAttribute("refreshedVersion", refreshed), new XAttribute("minRefreshableVersion", least), records >= 0 ? new XAttribute("recordCount", records) : null,
                            On("upgradeOnRefresh", Is(6)), On("supportSubquery", (more & 4) != 0), On("supportAdvancedDrill", (more & 8) != 0));
                        break;
                    }
                case 185: // BrtBeginPCDSource
                    {
                        int kind = r.Int(), connection = r.Int();
                        source.Add(new XAttribute("type", kind switch { 0 => "worksheet", 1 => "external", 3 => "scenario", _ => throw new UnknownPivotException("a source of several areas") }), kind == 1 ? new XAttribute("connectionId", connection) : null);
                        break;
                    }
                case 187: // BrtBeginPCDSRange
                    {
                        bool isName = (r.Byte() & 1) != 0, isOwn = (r.Byte() & 1) != 0;
                        var flags = r.Byte();
                        var sheet = (flags & 2) != 0 ? r.Text() : null;
                        var rel = (flags & 1) != 0 ? r.Text() : null;
                        var name = isName ? r.Text() : null;
                        var area = isName ? null : r.Area();
                        if (isName ? name is null or "" : area is null)
                        {
                            throw new UnknownPivotException("no source");
                        }
                        source.Add(E("worksheetSource", area is { } a ? new XAttribute("ref", A1.Range(a)) : null, If("name", isOwn ? "_xlnm." + name : name), If("sheet", sheet), rel is { Length: > 0 } && hasRel(rel) ? Rel(rel) : null));
                        break;
                    }
                case 183: // BrtBeginPCDField
                    {
                        int flags = r.Short(), format = r.Int(), sql = r.Short(), hierarchy = r.Int(), level = r.Int(), mapped = r.Int();
                        bool Is(int bit) => (flags >> bit & 1) != 0;
                        var name = r.Text();
                        var caption = Is(3) ? r.Text() : null;
                        formula = Is(8) ? r.Formula(book, OldPlace.Name) : null;
                        if (mapped > 0 || Is(9))
                        {
                            throw new UnknownPivotException("properties of members");
                        }
                        field = E("cacheField", new XAttribute("name", TableInfo.Escape(name)), If("caption", caption), On("serverField", Is(0)), Off("uniqueList", Is(1)), new XAttribute("numFmtId", format < 0 ? 0 : format & 0xFFFF), sql != 0 ? new XAttribute("sqlType", (short)sql) : null,
                            hierarchy > 0 ? new XAttribute("hierarchy", hierarchy) : null, level > 0 ? new XAttribute("level", level) : null, Off("databaseField", !Is(2)), On("memberPropertyField", Is(4)));
                        fields.Add(field);
                        (shared, group, names) = (null, null, []);
                        _fields.Add(new Field(0, false, false, Is(2)));
                        break;
                    }
                case 184: // BrtEndPCDField
                    if (formula is not null)
                    {
                        UnknownPivotException.Begun(field).SetAttributeValue("formula", XText.Encode(Say(formula, names, fields)));
                        formula = null;
                    }
                    field = null;
                    break;
                case 189 when field is not null: // BrtBeginPCDFAtbl
                    {
                        int flags = r.Short(), count = r.Int();
                        bool Is(int bit) => (flags >> bit & 1) != 0;
                        shared = E("sharedItems", Off("containsSemiMixedTypes", !Is(0)), Off("containsNonDate", !Is(1)), On("containsDate", Is(2)), Off("containsString", !Is(3)), On("containsBlank", Is(4)), On("containsMixedTypes", Is(5)), On("containsNumber", Is(6)), On("containsInteger", Is(7)));
                        if (Is(8))
                        {
                            double one = r.Double(), other = r.Double(), least = Math.Min(one, other), most = Math.Max(one, other);
                            shared.Add(Is(2) ? new XAttribute("minDate", DateOf(least)) : new XAttribute("minValue", Number(least)), Is(2) ? new XAttribute("maxDate", DateOf(most)) : new XAttribute("maxValue", Number(most)));
                        }
                        shared.Add(count > 0 ? new XAttribute("count", count) : null, On("longText", Is(9)));
                        field.Add(shared);
                        _fields[^1] = new Field(Counted(count), Is(6), Is(2) && !Is(3), _fields[^1].IsOfData);
                        list = shared;
                        break;
                    }
                case 190:
                    if (_fields.Count > 0 && list == shared && shared is not null && shared.Elements().Count() != _fields[^1].Items)
                    {
                        throw new UnknownPivotException("values that are missing");
                    }
                    list = null;
                    break;
                case 191: list?.Add(Run(r)); break; // BrtBeginPCDIRun
                case 26: list?.Add(E("x", new XAttribute("v", r.Int()))); break; // BrtPCDIIndex
                case >= 20 and <= 32: list?.Add(Item(r)); break;
                case 219 when field is not null: // BrtBeginPCDFGroup
                    {
                        int parent = r.Int(), based = r.Int();
                        field.Add(group = E("fieldGroup", parent >= 0 ? new XAttribute("par", parent) : null, based >= 0 ? new XAttribute("base", based) : null));
                        break;
                    }
                case 223: // BrtBeginPCDFGRange
                    {
                        int by = r.Byte(), flags = r.Byte();
                        double from = r.Double(), to = r.Double(), step = r.Double();
                        string[] names2 = ["range", "seconds", "minutes", "hours", "days", "months", "quarters", "years"];
                        var isDate = (flags & 4) != 0;
                        group?.Add(E("rangePr", Off("autoStart", (flags & 1) == 0), Off("autoEnd", (flags & 2) == 0), by > 0 && by < names2.Length ? new XAttribute("groupBy", names2[by]) : null, isDate ? new XAttribute("startDate", DateOf(from)) : new XAttribute("startNum", Number(from)),
                            isDate ? new XAttribute("endDate", DateOf(to)) : new XAttribute("endNum", Number(to)), step != 1 ? new XAttribute("groupInterval", Number(step)) : null));
                        break;
                    }
                case 225 or 221: // BrtBeginPCDFGDiscrete, BrtBeginPCDFGItems
                    group?.Add(list = E(r.Kind == 225 ? "discretePr" : "groupItems", new XAttribute("count", r.Int())));
                    break;
                case 226 or 222: list = null; break;
                case 245: // BrtBeginPCDCalcItem
                    r.Int();
                    formula = r.Formula(book, OldPlace.Name);
                    calculated.Add(calculation = E("calculatedItem"));
                    names = [];
                    break;
                case 246 when calculation is not null: // BrtEndPCDCalcItem
                    calculation.Add(new XAttribute("formula", XText.Encode(Say(UnknownPivotException.Begun(formula), names, fields))), areas.Done);
                    (formula, calculation) = (null, null);
                    areas.Clear();
                    break;
                case 255: // BrtBeginPName
                    {
                        var of = r.Int();
                        r.Byte();
                        names.Add(new FieldName { Field = of, IsWrong = (r.Byte() & 1) != 0 });
                        break;
                    }
                case 259 when names.Count > 0: // BrtBeginPNPair
                    {
                        var flags = r.Byte();
                        names[^1].Items.Add((r.Int(), r.Int()));
                        if ((flags & 3) != 0)
                        {
                            throw new UnknownPivotException("an item told by its place");
                        }
                        break;
                    }
                case 1066: // BrtBeginPCD14
                    {
                        r.Int();
                        int flags = r.Byte(), id = r.Int();
                        extensions.Add(Ext("{725AE2AE-9491-48be-B2B4-4EB974FC3084}", X14, "x14", new XElement(X14 + "pivotCacheDefinition", On("slicerData", (flags & 1) != 0), id != 0 ? new XAttribute("pivotCacheId", id) : null, On("supportSubqueryCalcMem", (flags & 2) != 0), On("supportSubqueryNonVisual", (flags & 4) != 0), On("supportAddCalcMems", (flags & 8) != 0))));
                        break;
                    }
                case 180: isEnded = true; break;
                case 181 or 182 or 186 or 188 or 192 or 220 or 224 or 243 or 244 or 253 or 254 or 256 or 257 or 258 or 260 or 1067 or 1141 or 35 or 36 or 37 or 38 or 3072: break;
                case 2092 or 2135 or (>= 5100 and <= 5114) or 5132 or 5133 or 5146 or 5153: break; // which version has made it, and what else newer ones note
                default: throw Unknown(r);
            }
        }
        if (r.IsCut || !isEnded || !source.HasAttributes || !fields.HasElements)
        {
            throw new UnknownPivotException("cut off");
        }
        fields.Add(new XAttribute("count", fields.Elements().Count()));
        cache.Add(source, fields, calculated.HasElements ? calculated : null, extensions.HasElements ? extensions : null);
        calculated.SetAttributeValue("count", calculated.Elements().Count());
        return cache;
    }

    /// <summary>The lines of the copied data; the description has to be read before.</summary>
    public byte[] Records(byte[] part)
    {
        var fields = _fields.Where(f => f.IsOfData).ToList();
        using var ms = new MemoryStream();
        using (var w = XmlWriter.Create(ms, new XmlWriterSettings { Encoding = new UTF8Encoding(false), NewLineHandling = NewLineHandling.Entitize }))
        {
            var r = new BinaryPart(part);
            bool isOpen = false, isEnded = false;
            w.WriteStartDocument(true);
            w.WriteStartElement("pivotCacheRecords", N.NamespaceName);
            void One(string name, string? value)
            {
                w.WriteStartElement(name, N.NamespaceName);
                if (value is not null)
                {
                    w.WriteAttributeString("v", value);
                }
                w.WriteEndElement();
            }
            void Close()
            {
                if (isOpen)
                {
                    w.WriteEndElement();
                }
                isOpen = false;
            }
            while (r.Next())
            {
                switch (r.Kind)
                {
                    case 193: w.WriteAttributeString("count", Counted(r.Int()).ToString(CultureInfo.InvariantCulture)); break;
                    case 194:
                        Close();
                        isEnded = true;
                        break;
                    case 33: // BrtPCRRecord: a value for each field, without saying which kind it is
                        Close();
                        w.WriteStartElement("r", N.NamespaceName);
                        foreach (var f in fields)
                        {
                            if (f.Items > 0)
                            {
                                var item = r.Int();
                                One("x", item >= 0 && item < f.Items ? item.ToString(CultureInfo.InvariantCulture) : throw new UnknownPivotException("a value that is not there"));
                            }
                            else if (f.IsNumber)
                            {
                                One("n", Number(r.Double()));
                            }
                            else if (f.IsDate)
                            {
                                One("d", Date(r));
                            }
                            else
                            {
                                One("s", TableInfo.Escape(r.Text()));
                            }
                        }
                        w.WriteEndElement();
                        break;
                    case 34: // BrtPCRRecordDt: the values follow, each in a record
                        Close();
                        w.WriteStartElement("r", N.NamespaceName);
                        isOpen = true;
                        break;
                    case 26 when isOpen: One("x", Counted(r.Int()).ToString(CultureInfo.InvariantCulture)); break;
                    case >= 20 and <= 25 when isOpen: OoxmlPackage.Proper(Item(r)).WriteTo(w); break;
                    case 35 or 36 or 37 or 38 or 3072: break;
                    default: throw Unknown(r);
                }
            }
            if (r.IsCut || !isEnded)
            {
                throw new UnknownPivotException("cut off");
            }
            w.WriteEndElement();
        }
        return ms.ToArray();
    }

    // ---- The table ----

    /// <summary>Reads which cells of a pivot table something is about.</summary>
    private sealed class Areas
    {
        private XElement? _area, _references, _reference;

        /// <summary>The areas that are complete.</summary>
        public List<XElement> Done { get; } = [];

        public void Clear() => Done.Clear();

        public bool Take(BinaryPart r)
        {
            switch (r.Kind)
            {
                case 247: // BrtBeginPRule
                    {
                        int field = r.Int(), kind = r.Byte(), flags = r.Byte(), place = r.Short();
                        bool Is(int bit) => (flags >> bit & 1) != 0;
                        string[] kinds = ["none", "normal", "data", "all", "origin", "button", "topRight"];
                        var offset = Is(6) ? r.Area() : null;
                        _area = E("pivotArea", field != -1 ? new XAttribute("field", field) : null, kind != 1 && kind < kinds.Length ? new XAttribute("type", kinds[kind]) : null, Off("dataOnly", !Is(0)), On("labelOnly", Is(1)), On("grandRow", Is(2)), On("grandCol", Is(3)), On("cacheIndex", Is(4)), Off("outline", !Is(5)),
                            offset is { } o ? new XAttribute("offset", A1.Range(o)) : null, On("collapsedLevelsAreSubtotals", Is(7)), Axis(place & 15) is { } axis ? new XAttribute("axis", axis) : null, new XAttribute("fieldPosition", (place >> 4) & 0xFF));
                        Done.Add(_area);
                        return true;
                    }
                case 249: _references = E("references", new XAttribute("count", r.Int())); return true; // BrtBeginPRFilters
                case 251: // BrtBeginPRFilter
                    {
                        uint field = r.UInt();
                        int count = r.Int(), kinds = r.Short(), more = r.Byte();
                        if ((more & ~1) != 0 || kinds >> 13 != 0)
                        {
                            throw new UnknownPivotException("a kind of reference");
                        }
                        _reference = E("reference", new XAttribute("field", field), new XAttribute("count", count), Off("selected", (more & 1) == 0), Subtotals.Select((s, i) => On(s + "Subtotal", (kinds >> (i + 1) & 1) != 0)));
                        _references?.Add(_reference);
                        return true;
                    }
                case 382: _reference?.Add(E("x", new XAttribute("v", r.UInt()))); return true; // BrtBeginPRFItem
                case 250:
                    _area?.Add(_references);
                    _references = null;
                    return true;
                case 252 or 383 or 248: return true;
                default: return false;
            }
        }
    }

    private static string? Axis(int kind) => (kind & 15) switch { 1 => "axisRow", 2 => "axisCol", 4 => "axisPage", 8 => "axisValues", _ => null };

    /// <summary>How many fields the data read last have.</summary>
    public int Fields => _fields.Count;

    /// <param name="part">The part.</param>
    /// <param name="fields">How many fields the data have the table is made from.</param>
    /// <param name="cacheId">The number of these data in the workbook.</param>
    public XElement Table(byte[] part, int fields, int cacheId)
    {
        var table = E("pivotTableDefinition");
        var parts = new List<XElement?>();
        XElement? listed = null, field = null, items = null, lines = null, line = null, list = null, data = null, one = null, filters = null, filter = null, condition = null, format = null;
        BinaryFilters? inside = null;
        var extensions = E("extLst");
        var areas = new Areas();
        var r = new BinaryPart(part);
        var isEnded = false;
        while (r.Next())
        {
            if (areas.Take(r))
            {
                continue;
            }
            if (inside is not null && inside.Take(r))
            {
                continue;
            }
            switch (r.Kind)
            {
                case 280: table.Add(Settings(r)); break; // BrtBeginSXView
                case 314: // BrtBeginSXLocation
                    {
                        var area = r.Area() ?? throw new UnknownPivotException("no place");
                        int head = r.Int(), first = r.Int(), col = r.Int(), rows = r.Int(), cols = r.Int();
                        parts.Add(E("location", new XAttribute("ref", A1.Range(area)), new XAttribute("firstHeaderRow", Counted(head - area.Row1)), new XAttribute("firstDataRow", Counted(first - area.Row1)), new XAttribute("firstDataCol", Counted(col - area.Col1)), rows > 0 ? new XAttribute("rowPageCount", rows) : null, cols > 0 ? new XAttribute("colPageCount", cols) : null));
                        break;
                    }
                case 287: parts.Add(listed = E("pivotFields", new XAttribute("count", r.Int()))); break; // BrtBeginSXVDs
                case 285: listed?.Add(field = FieldOf(r)); break; // BrtBeginSXVD
                case 283: field?.Add(items = E("items", new XAttribute("count", r.Int()))); break; // BrtBeginSXVIs
                case 282: // BrtBeginSXVI
                    {
                        int kind = r.Byte(), flags = r.Short(), index = r.Int();
                        if ((flags & 0x1E0) != 0 || kind >= Items.Length)
                        {
                            throw new UnknownPivotException("members of a cube");
                        }
                        items?.Add(E("item", (flags & 0x10) != 0 ? If("n", r.Text()) : null, kind > 0 ? new XAttribute("t", Items[kind]) : null, On("h", (flags & 1) != 0), Off("sd", (flags & 2) != 0), On("f", (flags & 4) != 0), On("m", (flags & 8) != 0), index >= 0 ? new XAttribute("x", index) : null));
                        break;
                    }
                case 459: areas.Clear(); break; // BrtBeginAutoSortScope
                case 460: // BrtEndAutoSortScope
                    field?.Add(E("autoSortScope", areas.Done));
                    areas.Clear();
                    break;
                case 1061 when field is not null: // BrtSXVD14
                    {
                        r.Int();
                        bool fill = r.Flag(), ignorable = r.Flag();
                        if (fill || ignorable)
                        {
                            field.Add(E("extLst", Ext("{2946ED86-A175-432a-8AC1-64E0C546D7DE}", X14, "x14", new XElement(X14 + "pivotField", On("fillDownLabels", fill), On("ignore", ignorable)))));
                        }
                        break;
                    }
                case 309 or 311: // BrtBeginISXVDRws, BrtBeginISXVDCols
                    {
                        var count = r.Int();
                        var all = E(r.Kind == 309 ? "rowFields" : "colFields", new XAttribute("count", count));
                        for (var i = 0; i < count; i++)
                        {
                            all.Add(E("field", new XAttribute("x", r.Int())));
                        }
                        parts.Add(all);
                        break;
                    }
                case 299 or 301: parts.Add(lines = E(r.Kind == 299 ? "rowItems" : "colItems", new XAttribute("count", r.Int()))); break;
                case 297: // BrtBeginSXLI
                    {
                        int repeated = r.Short(), kind = r.Byte();
                        r.Byte();
                        r.Int();
                        var value = r.Int();
                        lines?.Add(line = E("i", kind > 0 && kind < Items.Length ? new XAttribute("t", Items[kind]) : null, repeated > 0 ? new XAttribute("r", repeated) : null, value > 0 ? new XAttribute("i", value) : null));
                        break;
                    }
                case 388: // BrtBeginISXVIs
                    while (r.Left >= 4)
                    {
                        var v = r.Int();
                        line?.Add(E("x", v != 0 ? new XAttribute("v", Counted(v)) : null));
                    }
                    break;
                case 291: parts.Add(list = E("pageFields", new XAttribute("count", r.Int()))); break; // BrtBeginSXPIs
                case 289: // BrtBeginSXPI
                    {
                        int of = r.Int(), item = r.Int(), hierarchy = r.Int(), flags = r.Byte();
                        list?.Add(E("pageField", new XAttribute("fld", Counted(of)), item is >= 0 and <= 0x100000 ? new XAttribute("item", item) : null, new XAttribute("hier", hierarchy), (flags & 1) != 0 ? If("name", r.Text()) : null, (flags & 2) != 0 ? If("cap", r.Text()) : null));
                        break;
                    }
                case 295: parts.Add(data = E("dataFields", new XAttribute("count", r.Int()))); break; // BrtBeginSXDIs
                case 293: // BrtBeginSXDI
                    {
                        int of = r.Int(), function = r.Int(), shown = r.Int(), based = r.Int(), item = r.Int(), number = r.Int() & 0xFFFF;
                        var name = r.Byte() != 0 ? r.Text() : null;
                        string[] ways = ["normal", "difference", "percent", "percentDiff", "runTotal", "percentOfRow", "percentOfCol", "percentOfTotal", "index"];
                        if (function < 0 || function >= Functions.Length || shown < 0 || shown >= ways.Length)
                        {
                            throw new UnknownPivotException("a way to sum up");
                        }
                        data?.Add(one = E("dataField", If("name", name), new XAttribute("fld", Counted(of)), function > 0 ? new XAttribute("subtotal", Functions[function]) : null, shown > 0 ? new XAttribute("showDataAs", ways[shown]) : null, new XAttribute("baseField", based), new XAttribute("baseItem", Counted(item)), number > 0 ? new XAttribute("numFmtId", number) : null));
                        break;
                    }
                case 1044 when one is not null: // BrtSXDI14
                    {
                        r.Int();
                        int shown = r.Int(), of = r.Int(), flags = r.Byte();
                        string[] ways = ["percentOfParentRow", "percentOfParentCol", "percentOfParent", "percentOfRunningTotal", "rankAscending", "rankDescending"];
                        var way = shown - 9 is >= 0 and var w && w < ways.Length ? new XAttribute("pivotShowAs", ways[w]) : null;
                        if (way is not null || of >= 0 || (flags & 1) != 0)
                        {
                            one.Add(E("extLst", Ext("{E15A36E0-9728-4e99-A89B-3F7291B0FE68}", X14, "x14", new XElement(X14 + "dataField", way, of >= 0 ? new XAttribute("sourceField", of) : null, (flags & 1) != 0 ? If("uniqueName", r.Text()) : null))));
                        }
                        break;
                    }
                case 305: // BrtBeginSXFormats
                    parts.Add(list = E("formats", new XAttribute("count", r.Int())));
                    areas.Clear();
                    break;
                case 303: // BrtBeginSXFormat
                    {
                        int kind = r.Short(), look = r.Int();
                        areas.Clear();
                        format = E("format", kind == 0 ? new XAttribute("action", "blank") : null, look >= 0 && look < book.Looks.Rules ? new XAttribute("dxfId", look) : null);
                        break;
                    }
                case 304:
                    UnknownPivotException.Begun(format).Add(areas.Done);
                    list?.Add(format);
                    areas.Clear();
                    break;
                case 560: parts.Add(list = E("conditionalFormats", new XAttribute("count", r.Int()))); break; // BrtBeginSXCondFmts
                case 558: // BrtBeginSXCondFmt
                    {
                        int scope = r.Int(), kind = r.Int(), priority = r.Int();
                        condition = E("conditionalFormat", scope switch { 1 => new XAttribute("scope", "data"), 2 => new XAttribute("scope", "field"), _ => null }, kind switch { 1 => new XAttribute("type", "all"), 2 => new XAttribute("type", "row"), 3 => new XAttribute("type", "column"), _ => null }, new XAttribute("priority", Counted(priority)));
                        areas.Clear();
                        break;
                    }
                case 559:
                    UnknownPivotException.Begun(condition).Add(E("pivotAreas", new XAttribute("count", areas.Done.Count), areas.Done));
                    list?.Add(condition);
                    areas.Clear();
                    break;
                case 483: parts.Add(list = E("chartFormats", new XAttribute("count", r.Int()))); break; // BrtBeginSXCrtFormats
                case 481: // BrtBeginSXCrtFormat
                    {
                        int chart = r.Int(), number = r.Int();
                        areas.Clear();
                        format = E("chartFormat", new XAttribute("chart", Counted(chart)), new XAttribute("format", Counted(number)), On("series", r.Flag()));
                        break;
                    }
                case 482:
                    UnknownPivotException.Begun(format).Add(areas.Done);
                    list?.Add(format);
                    areas.Clear();
                    break;
                case 513: parts.Add(BinaryTables.Style(r, isPivot: true)); break; // BrtTableStyleClient
                case 599: parts.Add(filters = E("filters", new XAttribute("count", r.Int()))); break; // BrtBeginSXFilters
                case 601: // BrtBeginSXFILTER
                    {
                        int of = r.Int(), property = r.Int(), kind = r.Int(), order = r.Int(), id = r.Int(), measure = r.Int(), hierarchy = r.Int(), flags = r.Short();
                        if (kind < 1 || kind > Filters.Length)
                        {
                            throw new UnknownPivotException("a kind of filter");
                        }
                        filter = E("filter", new XAttribute("fld", Counted(of)), property >= 0 ? new XAttribute("mpFld", property) : null, new XAttribute("type", Filters[kind - 1]), new XAttribute("evalOrder", order), new XAttribute("id", Counted(id)), hierarchy >= 0 ? new XAttribute("iMeasureHier", hierarchy) : null,
                            measure >= 0 ? new XAttribute("iMeasureFld", measure) : null, (flags & 1) != 0 ? If("name", r.Text()) : null, (flags & 2) != 0 ? If("description", r.Text()) : null, (flags & 4) != 0 ? If("stringValue1", r.Text()) : null, (flags & 8) != 0 ? If("stringValue2", r.Text()) : null);
                        inside = new BinaryFilters(what => throw new UnknownPivotException(what), book.Looks.Rules);
                        break;
                    }
                case 602: // BrtEndSXFilter
                    UnknownPivotException.Begun(filter).Add(inside?.Filter ?? throw new UnknownPivotException("a filter without conditions"));
                    filters?.Add(filter);
                    inside = null;
                    break;
                case 1062: // BrtBeginSxView14
                    {
                        r.Int();
                        int flags = r.Byte(), way = r.Int();
                        bool Is(int bit) => (flags >> bit & 1) != 0;
                        string? alt = r.TextOrNull(), summary = r.TextOrNull(), weight = r.TextOrNull();
                        extensions.Add(Ext("{962EF5D1-5CA2-4c93-8EF4-DBF5C05439D2}", X14, "x14", new XElement(X14 + "pivotTableDefinition", On("fillDownLabelsDefault", Is(0)), On("visualTotalsForSets", Is(1)), On("calculatedMembersInFilters", Is(5)), If("altText", alt), If("altTextSummary", summary), On("enableEdit", Is(2)), On("autoApply", Is(3)),
                            way switch { 1 => new XAttribute("allocationMethod", "equalIncrement"), 2 => new XAttribute("allocationMethod", "weightedAllocation"), 3 => new XAttribute("allocationMethod", "weightedIncrement"), _ => null }, If("weightExpression", weight), On("hideValuesRow", !Is(4)))));
                        break;
                    }
                case 5000: // what new tables are like: Excel writes it with this number, though the description of the format has another one
                    {
                        XNamespace n = "http://schemas.microsoft.com/office/spreadsheetml/2016/pivotdefaultlayout";
                        bool hasSubtotals = r.Byte() != 0, isOnTop = r.Byte() != 0, hasBlanks = r.Byte() != 0;
                        extensions.Add(Ext("{747A6164-185A-40DC-8AA5-F01512510D54}", n, "xpdl", new XElement(n + "pivotTableDefinition16", Off("EnabledSubtotalsDefault", !hasSubtotals), Off("SubtotalsOnTopDefault", !isOnTop), On("InsertBlankRowDefault", hasBlanks))));
                        break;
                    }
                case 315: isEnded = true; break;
                case 281 or 284 or 286 or 288 or 290 or 292 or 294 or 296 or 298 or 300 or 302 or 306 or 310 or 312 or 313 or 389 or 484 or 561 or 600 or 641 or 642 or 1063 or 1064 or 1065 or 5001 or 35 or 36 or 37 or 38 or 3072: break;
                case 5101 or 5103 or (>= 5109 and <= 5114) or 5131: break; // which version has made it
                default: throw Unknown(r);
            }
        }
        if (r.IsCut || !isEnded || !table.HasAttributes || parts.Find(p => p?.Name.LocalName == "location") is null)
        {
            throw new UnknownPivotException("cut off");
        }
        Settle(parts, fields);
        if ((int?)table.Attribute("cacheId") != cacheId)
        {
            throw new UnknownPivotException("other data");
        }
        string[] order2 = ["location", "pivotFields", "rowFields", "rowItems", "colFields", "colItems", "pageFields", "dataFields", "formats", "conditionalFormats", "chartFormats", "pivotHierarchies", "pivotTableStyleInfo", "filters"];
        table.Add(parts.OfType<XElement>().OrderBy(p => Array.IndexOf(order2, p.Name.LocalName)), extensions.HasElements ? extensions : null);
        return table;
    }

    /// <summary>The counts of lists follow what is in them, and nothing may point beyond the end of a list: Excel would find the whole file damaged.</summary>
    private static void Settle(List<XElement?> parts, int known)
    {
        XElement? Of(string name) => parts.Find(p => p?.Name.LocalName == name);
        foreach (var list in parts.OfType<XElement>().SelectMany(p => p.DescendantsAndSelf()).Where(e => e.Attribute("count") is not null && e.Name.LocalName != "reference").Reverse().ToList())
        {
            if (list.HasElements)
            {
                list.SetAttributeValue("count", list.Elements().Count());
            }
            else if (list.Parent is not null)
            {
                list.Remove();
            }
            else
            {
                parts.Remove(list);
            }
        }
        int fields = Of("pivotFields")?.Elements().Count() ?? 0, data = Of("dataFields")?.Elements().Count() ?? 0;
        bool IsField(XAttribute? a, bool canBeData) => (int?)a is not { } v || v < fields && (v >= 0 || canBeData && v == -2);
        if (fields != known || !parts.OfType<XElement>().Where(p => p.Name.LocalName is "rowFields" or "colFields").Elements().All(e => IsField(e.Attribute("x"), canBeData: true))
            || !parts.OfType<XElement>().Where(p => p.Name.LocalName is "pageFields" or "dataFields" or "filters").Elements().All(e => IsField(e.Attribute("fld"), canBeData: false))
            || !parts.OfType<XElement>().Where(p => p.Name.LocalName is "rowItems" or "colItems").Elements().All(e => (int?)e.Attribute("i") is not { } i || i < Math.Max(1, data)))
        {
            throw new UnknownPivotException("a field that is not there");
        }
    }

    private static readonly string[] Filters =
    [
        "count", "percent", "sum", "captionEqual", "captionNotEqual", "captionBeginsWith", "captionNotBeginsWith", "captionEndsWith", "captionNotEndsWith", "captionContains", "captionNotContains", "captionGreaterThan", "captionGreaterThanOrEqual", "captionLessThan", "captionLessThanOrEqual", "captionBetween",
        "captionNotBetween", "valueEqual", "valueNotEqual", "valueGreaterThan", "valueGreaterThanOrEqual", "valueLessThan", "valueLessThanOrEqual", "valueBetween", "valueNotBetween", "dateEqual", "dateOlderThan", "dateNewerThan", "dateBetween", "tomorrow", "today", "yesterday", "nextWeek", "thisWeek", "lastWeek",
        "nextMonth", "thisMonth", "lastMonth", "nextQuarter", "thisQuarter", "lastQuarter", "nextYear", "thisYear", "lastYear", "yearToDate", "Q1", "Q2", "Q3", "Q4", "M1", "M2", "M3", "M4", "M5", "M6", "M7", "M8", "M9", "M10", "M11", "M12", "dateNotEqual", "dateOlderThanOrEqual", "dateNewerThanOrEqual", "dateNotBetween",
    ];

    private static XAttribute?[] Settings(BinaryPart r)
    {
        int created = r.Byte();
        var bits = r.Bytes(11);
        bool Is(int bit) => (bits[bit >> 3] >> (bit & 7) & 1) != 0;
        int place = r.Byte(), wrap = r.Byte(), updated = r.Byte(), least = r.Byte(), position = r.Int(), auto = r.Short();
        r.Short();
        int charts = r.Int(), cache = r.Int(), indent = bits[2] & 0x7F;
        string? Next(int bit, bool isThere) => Is(bit) == isThere ? r.Text() : null;
        var name = r.Text();
        string? data = Next(43, true), grand = Next(44, true), error = Next(62, false), missing = Next(63, false), page = Next(45, true), style = Next(46, true), vacated = Next(47, true), tag = Next(54, true), cols = Next(67, true), rows = Next(66, true);
        return
        [
            If("name", name), new XAttribute("cacheId", Counted(cache)), On("dataOnRows", place == 1), position >= 0 ? new XAttribute("dataPosition", position) : null, auto is > 1 and <= 16 ? new XAttribute("autoFormatId", auto) : null,
            new XAttribute("applyNumberFormats", Is(48) ? 1 : 0), new XAttribute("applyBorderFormats", Is(51) ? 1 : 0), new XAttribute("applyFontFormats", Is(49) ? 1 : 0), new XAttribute("applyPatternFormats", Is(52) ? 1 : 0), new XAttribute("applyAlignmentFormats", Is(50) ? 1 : 0), new XAttribute("applyWidthHeightFormats", Is(53) ? 1 : 0),
            new XAttribute("dataCaption", XText.Encode(data ?? "")), If("grandTotalCaption", grand), If("errorCaption", error), On("showError", Is(33)), If("missingCaption", missing), Off("showMissing", !Is(34)), If("pageStyle", page), If("pivotTableStyle", style), If("vacatedStyle", vacated), If("tag", tag),
            new XAttribute("updatedVersion", updated), new XAttribute("minRefreshableVersion", least), On("asteriskTotals", Is(25)), Off("showItems", !Is(0)), On("editData", Is(1)), On("disableFieldList", Is(2)), Off("showCalcMbrs", Is(4)), Off("visualTotals", Is(5)), Off("showMultipleLabel", !Is(6)), Off("showDataDropDown", Is(8)), Off("showDrill", Is(12)),
            On("printDrill", Is(13)), Off("showMemberPropertyTips", !Is(14)), Off("showDataTips", Is(15)), Off("enableWizard", !Is(28)), Off("enableDrill", !Is(29)), Off("enableFieldProperties", !Is(30)), Off("preserveFormatting", !Is(31)), On("useAutoFormatting", Is(32)), wrap > 0 ? new XAttribute("pageWrap", wrap) : null, On("pageOverThenDown", Is(35)),
            On("subtotalHiddenItems", Is(36)), Off("rowGrandTotals", !Is(37)), Off("colGrandTotals", !Is(38)), On("fieldPrintTitles", Is(39)), On("itemPrintTitles", Is(41)), On("mergeItem", Is(42)), Off("showDropZones", Is(24)), new XAttribute("createdVersion", created), new XAttribute("indent", indent), On("showEmptyRow", Is(26)), On("showEmptyCol", Is(27)),
            Off("showHeaders", Is(23)), Off("compact", !Is(56)), On("outline", Is(57)), On("outlineData", Is(58)), Off("compactData", !Is(59)), On("published", Is(61)), On("gridDropZones", !Is(60)), Off("immersive", Is(64)), Off("multipleFieldFilters", Is(65)), charts > 0 ? new XAttribute("chartFormat", charts) : null,
            If("rowHeaderCaption", rows), If("colHeaderCaption", cols), On("fieldListSortAscending", Is(68)), Off("customListSort", Is(70)),
        ];
    }

    private static XElement FieldOf(BinaryPart r)
    {
        int place = r.Byte(), first = r.Short() | r.Byte() << 16, format = r.Int(), second = r.Int(), most = r.Int(), by = r.Int();
        bool One(int bit) => (first >> bit & 1) != 0;
        bool Is(int bit) => (second >> bit & 1) != 0;
        string? name = One(21) ? r.Text() : null, subtotal = One(22) ? r.Text() : null, unique = One(19) ? r.Text() : null;
        return E("pivotField", If("name", name), Axis(place & 7) is { } axis ? new XAttribute("axis", axis) : null, On("dataField", (place & 8) != 0), If("subtotalCaption", subtotal), Off("showDropDowns", One(17)), On("hiddenLevel", One(18)), If("uniqueMemberProperty", unique), Off("compact", !One(20)), On("allDrilled", One(16)),
            format is not (0 or -1) ? new XAttribute("numFmtId", format & 0xFFFF) : null, Off("outline", !Is(6)), Off("subtotalTop", !Is(8)), Off("dragToRow", !Is(0)), Off("dragToCol", !Is(1)), On("multipleItemSelectionAllowed", Is(19)), Off("dragToPage", !Is(2)), Off("dragToData", !Is(4)), Off("dragOff", !Is(3)), Off("showAll", !Is(5)), On("insertBlankRow", Is(7)), On("serverField", Is(9)),
            On("insertPageBreak", Is(11)), On("autoShow", Is(14)), Off("topAutoShow", !Is(15)), On("hideNewItems", Is(16)), On("measureFilter", Is(17)), On("includeNewItemsInFilter", !Is(18)), most is > 0 and not 10 ? new XAttribute("itemPageCount", most) : null, Is(12) ? new XAttribute("sortType", Is(13) ? "ascending" : "descending") : null, by >= 0 ? new XAttribute("rankBy", by) : null,
            Subtotals.Select((s, i) => i == 0 ? Off("defaultSubtotal", (first & 0xFFF) == 0) : On(s + "Subtotal", One(i))), On("showPropCell", Is(21)), On("showPropTip", Is(22)), On("showPropAsCaption", Is(23)), On("defaultAttributeDrillState", Is(24)));
    }
}
