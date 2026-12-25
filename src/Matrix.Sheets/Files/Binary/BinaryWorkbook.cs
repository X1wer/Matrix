// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Matrix.Common.Files;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Files.Old;
using Matrix.Sheets.Model;
using static Matrix.Sheets.Files.Binary.Make;

namespace Matrix.Sheets.Files.Binary;

/// <summary>
/// Opens binary workbooks (.xlsb; MS-XLSB). The file is the same package as that of an xlsx, but its sheets, styles, texts and tables are lists of
/// records instead of XML. They are only read: from each such part the one of an xlsx is made in memory, the others (charts, pictures,
/// macros) are taken as they are, and the whole is opened like any other. What has no place in the new one is listed (<see cref="Workbook.Lost"/>).
/// </summary>
public static class BinaryWorkbook
{
    private const string Types = "application/vnd.openxmlformats-officedocument.spreadsheetml.", MsTypes = "application/vnd.ms-excel.", MacroMain = "application/vnd.ms-excel.sheet.macroEnabled.main+xml";

    /// <summary>What becomes of each kind of binary part: its type in the new file; null for one that is not needed there.</summary>
    private static readonly Dictionary<string, string?> Kinds = new(StringComparer.OrdinalIgnoreCase)
    {
        [MsTypes + "sheet.binary.macroEnabled.main"] = Types + "sheet.main+xml",
        [MsTypes + "worksheet"] = XlsxWriter.SheetType,
        [MsTypes + "chartsheet"] = Types + "chartsheet+xml",
        [MsTypes + "sharedStrings"] = Types + "sharedStrings+xml",
        [MsTypes + "styles"] = Types + "styles+xml",
        [MsTypes + "table"] = Types + "table+xml",
        [MsTypes + "comments"] = Types + "comments+xml",
        [MsTypes + "externalLink"] = Types + "externalLink+xml",
        [MsTypes + "sheetMetadata"] = Types + "sheetMetadata+xml",
        [MsTypes + "connections"] = Types + "connections+xml",
        [MsTypes + "queryTable"] = Types + "queryTable+xml",
        [MsTypes + "pivotCacheDefinition"] = Types + "pivotCacheDefinition+xml",
        [MsTypes + "pivotCacheRecords"] = Types + "pivotCacheRecords+xml",
        [MsTypes + "pivotTable"] = Types + "pivotTable+xml",
        [MsTypes + "slicerCache"] = "application/vnd.ms-excel.slicerCache+xml",
        [MsTypes + "slicer"] = "application/vnd.ms-excel.slicer+xml",
        // The order of working out and the places of rows are only there to be quick; the rest has no counterpart.
        [MsTypes + "calcChain"] = null,
        [MsTypes + "binIndexWs"] = null,
        [MsTypes + "binIndexMs"] = null,
        [MsTypes + "volatileDependencies"] = null,
        [MsTypes + "macrosheet"] = null,
        [MsTypes + "intlmacrosheet"] = null,
        [MsTypes + "dialogsheet"] = null,
        [MsTypes + "tableSingleCells"] = null,
        [MsTypes + "userNames"] = null,
        [MsTypes + "revisionHeaders"] = null,
        [MsTypes + "revisionLog"] = null,
    };

    /// <summary>Whether the main part of a package is a binary workbook.</summary>
    internal static bool IsOne(OoxmlPackage package) => package.MainPart is { } main && Is(package, main, "sheet.binary.macroEnabled.main");

    private static bool Is(OoxmlPackage package, string part, string kind) => string.Equals(package.TypeOf(part), MsTypes + kind, StringComparison.OrdinalIgnoreCase);

    /// <exception cref="FileOpenException">It is damaged.</exception>
    internal static Workbook Read(OoxmlPackage package, CultureInfo culture)
    {
        try
        {
            var (made, lost, formulas) = Convert(package);
            var book = XlsxReader.Read(made, culture);
            book.IsOld = book.IsBinary = true;
            book.Lost = lost;
            book.LostFormulas = formulas;
            return book;
        }
        catch (Exception e) when (e is ArgumentException or OverflowException or IndexOutOfRangeException or InvalidOperationException or ShortRecordException or XmlException or IOException)
        {
            throw new FileOpenException(e is IOException ? OpenProblem.TooLarge : OpenProblem.Damaged, e.Message, e);
        }
    }

    /// <summary>Makes the parts of a new workbook.</summary>
    internal static (OoxmlPackage Package, IReadOnlyList<string> Lost, int Formulas) Convert(OoxmlPackage old) => new Conversion(old).Run();

    /// <summary>The way from the parts of one file to those of the other.</summary>
    private sealed class Conversion(OoxmlPackage old)
    {
        private readonly OoxmlPackage _new = OoxmlPackage.Create();
        private readonly string _main = old.MainPart!;

        /// <summary>The name each part has in the new file; those that are not here are left out.</summary>
        private readonly Dictionary<string, string> _names = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Parts that are finished already: what they hold decides whether others are taken along.</summary>
        private readonly Dictionary<string, byte[]> _done = new(StringComparer.OrdinalIgnoreCase);

        private BinaryBook _book = null!;

        /// <summary>The parts with tables, and the number of each.</summary>
        private readonly Dictionary<string, uint> _tables = [];

        private void Lose(string what) => _book.Lost.Add(what);

        /// <summary>Whether a relationship of a part leads to something that is in the new file.</summary>
        private Func<string, bool> Leads(string part) => id => old.Rel(part, id) is { } rel && (rel.External || _names.ContainsKey(rel.Target));

        public (OoxmlPackage, IReadOnlyList<string>, int) Run()
        {
            _book = BinaryBook.Read(old.Bytes(_main)!);
            if (!_book.IsWhole || _book.Sheets.Count == 0)
            {
                throw new FileOpenException(OpenProblem.Damaged, "the description of the workbook is cut off");
            }
            Choose();
            Prepare();
            Pivots();
            Connections();
            Tables();

            foreach (var part in _names.Keys.ToList().Where(p => !_done.ContainsKey(p) && !p.Equals(_main, StringComparison.OrdinalIgnoreCase)))
            {
                Take(part);
            }
            var sheets = Sheets();
            var links = E("externalReferences", _book.OtherBooks.Distinct().Where(id => Leads(_main)(id)).Select(id => E("externalReference", Rel(id))));
            _done[_main] = OoxmlPackage.ToBytes(_book.Xml(sheets, links.HasElements ? links : null, Leads(_main)));
            Assemble();
            return (_new, [.. _book.Lost.Order(StringComparer.Ordinal)], _book.LostFormulas);
        }

        // ---- What goes into the new file ----

        private void Choose()
        {
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var part in old.Reachable())
            {
                var type = old.TypeOf(part) ?? "";
                if (type.Contains("digital-signature", StringComparison.OrdinalIgnoreCase) || type.EndsWith("model+data", StringComparison.OrdinalIgnoreCase))
                {
                    // It has signed other parts than those of the new file; and the data of a model are of no use without its description.
                    Lose(type.EndsWith("model+data", StringComparison.OrdinalIgnoreCase) ? "dataModel" : "signature");
                    continue;
                }
                if (Kinds.TryGetValue(type, out var now) && now is null)
                {
                    var kind = type[MsTypes.Length..];
                    if (kind is not ("calcChain" or "binIndexWs" or "binIndexMs" or "volatileDependencies"))
                    {
                        Lose(kind switch { "macrosheet" or "intlmacrosheet" or "dialogsheet" => "oldMacros", "tableSingleCells" => "xmlMaps", _ => "sharing" });
                    }
                    continue;
                }
                if (now is null && type.StartsWith(MsTypes, StringComparison.OrdinalIgnoreCase) && !type.EndsWith("+xml", StringComparison.OrdinalIgnoreCase) && part.EndsWith(".bin", StringComparison.OrdinalIgnoreCase) && !type.Contains("activeX", StringComparison.OrdinalIgnoreCase))
                {
                    // A list of records of a kind that came later.
                    Lose("newer");
                    continue;
                }
                var name = now is not null && part.EndsWith(".bin", StringComparison.OrdinalIgnoreCase) ? part[..^4] + ".xml" : part;
                for (var n = 2; !used.Add(name) || now is not null && name != part && old.Has(name); n++)
                {
                    name = $"{Path.ChangeExtension(part, null)}_{n.ToString(CultureInfo.InvariantCulture)}.xml".Replace('\\', '/');
                }
                _names[part] = name;
            }
            if (!_names.ContainsKey(_main))
            {
                throw new FileOpenException(OpenProblem.Damaged, "no main part");
            }
        }

        private void Prepare()
        {
            // Sheets that are not taken along: macros from the time before VBA, dialogs, and those whose part is missing.
            var taken = _book.Sheets.Select(s => s.Rel is not null && old.Rel(_main, s.Rel) is { External: false } rel && _names.ContainsKey(rel.Target) && (Is(old, rel.Target, "worksheet") || Is(old, rel.Target, "chartsheet"))).ToArray();
            if (!taken.Contains(true))
            {
                throw new FileOpenException(OpenProblem.Damaged, "no sheet in it can be read");
            }
            if (_book.Sheets.Where((s, i) => !taken[i] && (s.Rel is null || old.Rel(_main, s.Rel) is not { } rel || !old.Has(rel.Target))).Any())
            {
                Lose("damaged");
            }
            _book.Settle(taken, SheetNames(_book));

            _book.Looks = BinaryLooks.Read(old.RelOfKind(_main, "styles") is { } styles ? old.Bytes(styles.Target) : null, _book.Lost);
            if (old.RelOfKind(_main, "sharedStrings") is { } texts && _names.ContainsKey(texts.Target))
            {
                _done[texts.Target] = Texts(old.Bytes(texts.Target)!);
            }
            foreach (var part in _names.Keys.Where(p => Is(old, p, "table")).ToList())
            {
                if (BinaryTables.Names(old.Bytes(part)!) is var (id, name, columns) && _book.Know(id, name, columns))
                {
                    _tables[part] = id;
                }
                else
                {
                    Lose("tables");
                    _names.Remove(part);
                }
            }
            foreach (var id in _book.OtherBooks.Distinct().ToList())
            {
                // In formulas the other workbooks are counted in this order.
                if (old.Rel(_main, id) is not { } rel || !_names.ContainsKey(rel.Target))
                {
                    continue;
                }
                if (Try(() => BinaryTables.OtherBook(old.Bytes(rel.Target)!)) is var (xml, sheets, names))
                {
                    _done[rel.Target] = OoxmlPackage.ToBytes(xml);
                    _book.Know(id, sheets, names);
                }
                else
                {
                    Lose("links");
                    _names.Remove(rel.Target);
                }
            }
            if (old.RelOfKind(_main, "sheetMetadata") is { } marks && _names.ContainsKey(marks.Target))
            {
                if (Is(old, marks.Target, "sheetMetadata") && Try(() => BinaryTables.Marks(old.Bytes(marks.Target)!)) is var (xml, cells, values))
                {
                    _done[marks.Target] = OoxmlPackage.ToBytes(xml);
                    _book.Marks = (cells, values);
                }
                else
                {
                    Lose("newer");
                    _names.Remove(marks.Target);
                }
            }
        }

        /// <summary>What a part gives; nothing when it is damaged.</summary>
        private static T? Try<T>(Func<T?> read)
        {
            try
            {
                return read();
            }
            catch (Exception e) when (e is ShortRecordException or UnknownPivotException or ArgumentException or InvalidOperationException or OverflowException or FormatException)
            {
                return default;
            }
        }

        /// <summary>Names a new workbook takes: none is empty, too long or there twice, and none has a sign that is not allowed.</summary>
        private static string[] SheetNames(BinaryBook book)
        {
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            return [.. book.Sheets.Select((s, i) =>
            {
                var name = new string([.. s.Name.Select(c => @"\/?*[]:".Contains(c) || c < ' ' ? '_' : c)]).Trim('\'');
                name = name.Length is 0 ? "Sheet" + (i + 1).ToString(CultureInfo.InvariantCulture) : name[..Math.Min(name.Length, 31)];
                for (var n = 2; !used.Add(name); n++)
                {
                    var end = " (" + n.ToString(CultureInfo.InvariantCulture) + ")";
                    name = name[..Math.Min(name.Length, 31 - end.Length)] + end;
                }
                return name;
            })];
        }

        private byte[] Texts(byte[] part)
        {
            using var ms = new MemoryStream();
            using (var w = XmlWriter.Create(ms, new XmlWriterSettings { Encoding = new UTF8Encoding(false), NewLineHandling = NewLineHandling.Entitize }))
            {
                var r = new BinaryPart(part);
                w.WriteStartDocument(true);
                w.WriteStartElement("sst", N.NamespaceName);
                while (r.Next())
                {
                    if (r.Kind != 19)
                    {
                        continue;
                    }
                    (string Letters, (int, int)[] Runs, (string, int, int, int, int)[] Hints) text = ("", [], []);
                    try
                    {
                        text = r.Rich();
                    }
                    catch (ShortRecordException)
                    {
                        // The next ones have to keep their numbers.
                        Lose("damaged");
                    }
                    _book.Texts++;
                    if (text.Runs.Length > 0 || text.Hints.Length > 0)
                    {
                        OoxmlPackage.Proper(_book.Looks.Text("si", text)).WriteTo(w);
                        continue;
                    }
                    w.WriteStartElement("si", N.NamespaceName);
                    SharedStrings.WriteText(w, "t", XText.Encode(text.Letters));
                    w.WriteEndElement();
                }
                if (r.IsCut)
                {
                    Lose("damaged");
                }
                w.WriteEndElement();
            }
            return ms.ToArray();
        }

        // ---- Pivot tables and what hangs on them ----

        private void Pivots()
        {
            var reader = new BinaryPivots(_book);
            var known = new HashSet<int>();
            var caches = new Dictionary<string, (int Fields, int Id)>(StringComparer.OrdinalIgnoreCase);
            foreach (var part in _names.Keys.Where(p => Is(old, p, "pivotCacheDefinition")).ToList())
            {
                var records = old.RelOfKind(part, "pivotCacheRecords")?.Target;
                try
                {
                    var number = _book.Caches.FirstOrDefault(c => old.Rel(_main, c.Rel) is { External: false } rel && rel.Target.Equals(part, StringComparison.OrdinalIgnoreCase));
                    var cache = number.Rel is null ? throw new UnknownPivotException("data nobody names") : reader.Cache(old.Bytes(part)!, Leads(part));
                    caches[part] = (reader.Fields, number.Id);
                    var lines = records is not null && _names.ContainsKey(records) ? reader.Records(old.Bytes(records)!) : null;
                    _done[part] = OoxmlPackage.ToBytes(cache);
                    if (lines is not null)
                    {
                        _done[records!] = lines;
                    }
                    if ((int?)cache.Descendants(X14 + "pivotCacheDefinition").FirstOrDefault()?.Attribute("pivotCacheId") is { } id)
                    {
                        known.Add(id);
                    }
                }
                catch (Exception e) when (e is UnknownPivotException or ShortRecordException or ArgumentException or OverflowException or InvalidOperationException)
                {
                    Lose("pivots");
                    _names.Remove(part);
                    if (records is not null)
                    {
                        _names.Remove(records);
                    }
                }
            }
            foreach (var part in _names.Keys.Where(p => Is(old, p, "pivotTable")).ToList())
            {
                try
                {
                    _done[part] = old.RelOfKind(part, "pivotCacheDefinition") is { } cache && _names.ContainsKey(cache.Target) && caches.TryGetValue(cache.Target, out var data) ? OoxmlPackage.ToBytes(reader.Table(old.Bytes(part)!, data.Fields, data.Id)) : throw new UnknownPivotException("no data");
                }
                catch (Exception e) when (e is UnknownPivotException or ShortRecordException or ArgumentException or OverflowException or InvalidOperationException)
                {
                    Lose("pivots");
                    _names.Remove(part);
                }
            }
            Slicers(known);
        }

        private void Slicers(HashSet<int> known)
        {
            HashSet<string> caches = new(StringComparer.OrdinalIgnoreCase), gone = new(StringComparer.OrdinalIgnoreCase);
            foreach (var part in _names.Keys.Where(p => Is(old, p, "slicerCache")).ToList())
            {
                if (Try(() => BinaryTables.SlicerCache(old.Bytes(part)!, known.Contains)) is { } cache)
                {
                    _done[part] = OoxmlPackage.ToBytes(cache);
                    caches.Add((string)cache.Attribute("name")!);
                }
                else
                {
                    Lose("slicers");
                    _names.Remove(part);
                }
            }
            foreach (var part in _names.Keys.Where(p => Is(old, p, "slicer")).ToList())
            {
                var slicers = Try(() => BinaryTables.Slicers(old.Bytes(part)!));
                foreach (var s in slicers?.Elements().Where(s => !caches.Contains((string?)s.Attribute("cache") ?? "")).ToList() ?? [])
                {
                    gone.Add((string?)s.Attribute("name") ?? "");
                    s.Remove();
                }
                if (slicers is { HasElements: true })
                {
                    _done[part] = OoxmlPackage.ToBytes(slicers);
                }
                else
                {
                    Lose("slicers");
                    _names.Remove(part);
                }
            }
            // Timelines are XML in both kinds of files; they need the data they choose from just the same.
            var times = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var part in _names.Keys.Where(p => (old.TypeOf(p) ?? "").EndsWith("timelineCache+xml", StringComparison.OrdinalIgnoreCase)).ToList())
            {
                var xml = Try(() => old.Xml(part));
                if (xml?.Descendants().FirstOrDefault(e => e.Name.LocalName == "state")?.Attribute("pivotCacheId") is { } id && int.TryParse(id.Value, out var number) && known.Contains(number))
                {
                    times.Add((string?)xml.Attribute("name") ?? "");
                    continue;
                }
                Lose("slicers");
                _names.Remove(part);
            }
            foreach (var part in _names.Keys.Where(p => (old.TypeOf(p) ?? "").EndsWith("timeline+xml", StringComparison.OrdinalIgnoreCase)).ToList())
            {
                var xml = Try(() => old.Xml(part));
                var copy = xml is null ? null : new XElement(xml);
                foreach (var s in copy?.Elements().Where(s => !times.Contains((string?)s.Attribute("cache") ?? "")).ToList() ?? [])
                {
                    gone.Add((string?)s.Attribute("name") ?? "");
                    s.Remove();
                }
                if (copy is { HasElements: true })
                {
                    _done[part] = OoxmlPackage.ToBytes(copy);
                }
                else
                {
                    _names.Remove(part);
                }
            }
            if (gone.Count > 0)
            {
                Unhang(gone);
            }
        }

        /// <summary>Takes the frames of slicers off the sheets that are not there any more: Excel would find the file damaged.</summary>
        private void Unhang(HashSet<string> slicers)
        {
            foreach (var part in _names.Keys.Where(p => (old.TypeOf(p) ?? "").EndsWith("drawing+xml", StringComparison.OrdinalIgnoreCase)).ToList())
            {
                if (Try(() => old.Xml(part)) is not { } xml)
                {
                    continue;
                }
                var copy = new XElement(xml);
                var frames = copy.Elements().Where(a => a.Descendants().Any(e => e.Name.LocalName is "slicer" or "timeslicer" && slicers.Contains((string?)e.Attribute("name") ?? ""))).ToList();
                if (frames.Count > 0)
                {
                    frames.ForEach(f => f.Remove());
                    _done[part] = OoxmlPackage.ToBytes(copy);
                }
            }
        }

        /// <summary>The tables come before the sheets: one that cannot be taken along must be gone before formulas speak of it, and before its sheet says it has one.</summary>
        private void Tables()
        {
            var isSettled = false;
            while (!isSettled)
            {
                isSettled = true;
                foreach (var (part, id) in _tables.ToList())
                {
                    if (Try(() => BinaryTables.Table(old.Bytes(part)!, _book, old.Rels(part).Any(r => r.Kind == "queryTable" && _names.ContainsKey(r.Target)))) is { } table)
                    {
                        _done[part] = OoxmlPackage.ToBytes(table);
                        continue;
                    }
                    Lose("tables");
                    _book.Forget(id);
                    _names.Remove(part);
                    _tables.Remove(part);
                    _done.Remove(part);
                    // The others may have spoken of it.
                    isSettled = false;
                }
            }
        }

        // ---- Data from outside ----

        private void Connections()
        {
            var part = _names.Keys.FirstOrDefault(p => Is(old, p, "connections"));
            var queries = _names.Keys.Where(p => Is(old, p, "queryTable")).ToList();
            var connections = part is null ? null : Try(() => BinaryTables.Connections(old.Bytes(part)!));
            var made = connections is null ? [] : queries.Select(q => (Part: q, Xml: Try(() => BinaryTables.Query(old.Bytes(q)!)))).ToList();
            if (part is not null && connections is not null && !made.Exists(m => m.Xml is null))
            {
                _done[part] = OoxmlPackage.ToBytes(connections);
                made.ForEach(m => _done[m.Part] = OoxmlPackage.ToBytes(m.Xml!));
                return;
            }
            if (part is not null || queries.Count > 0)
            {
                Lose("queries");
                queries.ForEach(q => _names.Remove(q));
                if (part is not null)
                {
                    _names.Remove(part);
                }
            }
        }

        // ---- The parts one by one ----

        private void Take(string part)
        {
            var type = old.TypeOf(part) ?? "";
            if (!Kinds.ContainsKey(type))
            {
                return;
            }
            var bytes = old.Bytes(part)!;
            switch (type[MsTypes.Length..].ToLowerInvariant())
            {
                case "worksheet":
                    _book.At = _book.Sheets.FindIndex(s => s.Rel is not null && old.Rel(_main, s.Rel) is { External: false } rel && rel.Target.Equals(part, StringComparison.OrdinalIgnoreCase));
                    _done[part] = new BinarySheet(_book, Leads(part)).Read(bytes);
                    _book.At = -1;
                    break;
                case "chartsheet": _done[part] = OoxmlPackage.ToBytes(new BinarySheet(_book, Leads(part)).ReadChart(bytes)); break;
                case "styles": break; // at the end
                case "comments": _done[part] = OoxmlPackage.ToBytes(BinaryTables.Notes(bytes, _book)); break;
                default:
                    // One that nothing in the workbook leads to.
                    _names.Remove(part);
                    break;
            }
        }

        private XElement Sheets()
        {
            var sheets = E("sheets");
            for (var i = 0; i < _book.Sheets.Count; i++)
            {
                var s = _book.Sheets[i];
                if (_book.NewNames[i] is { } name)
                {
                    sheets.Add(E("sheet", If("name", name), new XAttribute("sheetId", s.Id is > 0 and < 65_535 ? s.Id : i + 1), s.State switch { 1 => new XAttribute("state", "hidden"), 2 => new XAttribute("state", "veryHidden"), _ => null }, Rel(s.Rel!)));
                }
            }
            if (sheets.Elements().All(s => s.Attribute("state") is not null))
            {
                sheets.Elements().First().SetAttributeValue("state", null);
            }
            if (sheets.Elements().Select(s => (string)s.Attribute("sheetId")!).Distinct().Count() < sheets.Elements().Count())
            {
                var n = 0;
                foreach (var s in sheets.Elements())
                {
                    s.SetAttributeValue("sheetId", ++n);
                }
            }
            return sheets;
        }

        /// <summary>Puts the new package together: the parts under their new names, and the relationships between them.</summary>
        private void Assemble()
        {
            if (_names.Keys.FirstOrDefault(p => Is(old, p, "styles")) is { } styles)
            {
                _done[styles] = OoxmlPackage.ToBytes(_book.Looks.Xml());
            }
            var hasMacros = old.RelOfKind(_main, "vbaProject") is { } macros && _names.ContainsKey(macros.Target);
            foreach (var part in _names.Keys.OrderBy(p => p.Equals(_main, StringComparison.OrdinalIgnoreCase) ? 0 : 1).ToList())
            {
                var type = old.TypeOf(part) ?? "";
                var now = Kinds.GetValueOrDefault(type) ?? type;
                _new.Set(_names[part], _done.GetValueOrDefault(part) ?? old.Bytes(part)!, part.Equals(_main, StringComparison.OrdinalIgnoreCase) && hasMacros ? MacroMain : now.Length > 0 ? now : null);
            }
            foreach (var part in _names.Keys.Prepend("").ToList())
            {
                var rels = old.Rels(part).Where(r => r.External || _names.ContainsKey(r.Target)).Select(r => r.External ? r : r with { Target = _names[r.Target] }).ToList();
                if (rels.Count > 0)
                {
                    _new.SetRels(part.Length == 0 ? "" : _names[part], rels);
                }
            }
        }
    }
}
