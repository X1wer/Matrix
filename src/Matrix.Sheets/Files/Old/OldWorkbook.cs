// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using Matrix.Common.Files;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;
using Matrix.Sheets.Vba;

namespace Matrix.Sheets.Files.Old;

/// <summary>
/// Opens the workbooks of Excel 97 to 2003 (.xls, .xlt; MS-XLS). They are only read: what is in them is written as the parts of a new
/// workbook in memory, and that is opened like any other. So everything the program can do with an xlsx it can do with an old workbook,
/// and what it is saved as is what has been seen. What has no place in the new one is listed (<see cref="Workbook.Lost"/>).
/// </summary>
public static class OldWorkbook
{
    private const string Office = OoxmlPackage.OfficeRel + "/", Types = "application/vnd.openxmlformats-officedocument.spreadsheetml.";
    private const string MacroFolder = "_VBA_PROJECT_CUR/";

    /// <summary>
    /// True for an old workbook, also for one that is too old to be read here. Others kinds of files in the same container (texts, slides,
    /// workbooks with a password) are not.
    /// </summary>
    public static bool IsOne(byte[] file)
    {
        if (IsBare(file))
        {
            return true;
        }
        if (file.Length < 512 || !file.AsSpan(0, 8).SequenceEqual((ReadOnlySpan<byte>)[0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1]))
        {
            return false;
        }
        try
        {
            var box = CompoundFile.Read(file);
            return box.Find("Workbook") is not null || box.Find("Book") is not null;
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

    /// <summary>Before Excel 5 there was no container: the records stand in the file as they are.</summary>
    private static bool IsBare(byte[] file) => file.Length >= 8 && file[0] == 9 && file[1] is 0 or 2 or 4 or 8 && file[2] is 4 or 6 or 8 or 16 && file[3] == 0;

    /// <exception cref="FileOpenException">It is damaged, or older than Excel 97.</exception>
    public static Workbook Read(byte[] file, CultureInfo culture)
    {
        byte[] stream;
        CompoundFile? box = null;
        if (IsBare(file))
        {
            stream = file;
        }
        else
        {
            try
            {
                box = CompoundFile.Read(file);
            }
            catch (InvalidDataException e)
            {
                throw new FileOpenException(OpenProblem.Damaged, "the container", e);
            }
            // A file for Excel 95 and 97 at once has both; the newer one is meant to be read.
            if ((box.Find("Workbook") ?? box.Find("Book")) is not { } entry)
            {
                throw new FileOpenException(OpenProblem.NotKnown, "no workbook in it");
            }
            stream = box.Bytes(entry, int.MaxValue, out var isWhole);
            if (!isWhole)
            {
                throw new FileOpenException(OpenProblem.Damaged, "the workbook is cut off");
            }
        }
        var version = stream.Length >= 8 && stream[0] == 9 ? stream[1] == 8 ? BinaryPrimitives.ReadUInt16LittleEndian(stream.AsSpan(4)) : 0x400 : -1;
        if (version < 0)
        {
            throw new FileOpenException(OpenProblem.Damaged, "no beginning");
        }
        if (version < 0x600)
        {
            throw new FileOpenException(OpenProblem.OldFormat, "BIFF " + version.ToString("x", CultureInfo.InvariantCulture));
        }
        try
        {
            var (package, lost, formulas) = Convert(stream, box);
            var book = XlsxReader.Read(package, culture);
            book.Source = BookSource.Old;
            book.Lost = lost;
            book.LostFormulas = formulas;
            return book;
        }
        catch (Exception e) when (e is ArgumentException or OverflowException or IndexOutOfRangeException or IOException)
        {
            throw new FileOpenException(e is IOException ? OpenProblem.TooLarge : OpenProblem.Damaged, e.Message, e);
        }
    }

    /// <summary>Makes the parts of a new workbook.</summary>
    internal static (OoxmlPackage Package, IReadOnlyList<string> Lost, int Formulas) Convert(byte[] stream, CompoundFile? box)
    {
        var old = OldBook.Read(stream);
        if (!old.IsWhole || old.Sheets.Count == 0)
        {
            throw new FileOpenException(OpenProblem.Damaged, "the description of the workbook is cut off");
        }
        // Charts, macro sheets and modules have no counterpart here. A workbook has one sheet at least.
        var taken = old.Sheets.Select(s => s.Kind == 0).ToArray();
        foreach (var s in old.Sheets.Where(s => s.Kind != 0))
        {
            old.Lost.Add(s.Kind == 2 ? "charts" : "oldMacros");
        }
        var isEmpty = !taken.Contains(true);
        taken[0] |= isEmpty;
        old.Settle(taken, SheetNames(old));

        var package = XlsxWriter.NewPackage();
        const string main = "xl/workbook.xml";
        Theme(package, old);
        var looks = new OldLooks(old);
        var sheets = new XElement(Sheet.Ns + "sheets");
        IReadOnlyDictionary<string, string>? calculation = null;
        for (var i = 0; i < old.Sheets.Count; i++)
        {
            if (!taken[i])
            {
                continue;
            }
            var part = package.FreeName("xl/worksheets/sheet{0}.xml");
            package.Set(part, [], XlsxWriter.SheetType);
            old.At = i;
            var sheet = new OldSheet(old, looks, package, part, i);
            if (!isEmpty)
            {
                sheet.Read(stream, old.Sheets[i].Start);
            }
            sheet.Write();
            calculation ??= sheet.Calculation;
            sheets.Add(new XElement(Sheet.Ns + "sheet", new XAttribute("name", XText.Encode(old.NewNames[i]!)), new XAttribute("sheetId", sheets.Elements().Count() + 1),
                old.Sheets[i].State switch { 1 => new XAttribute("state", "hidden"), 2 => new XAttribute("state", "veryHidden"), _ => null }, new XAttribute(Sheet.RelNs + "id", package.AddRel(main, Office + "worksheet", part))));
        }
        old.At = -1;
        if (sheets.Elements().All(s => s.Attribute("state") is not null))
        {
            sheets.Elements().First().SetAttributeValue("state", null);
        }

        package.Set("xl/sharedStrings.xml", Texts(old, looks), Types + "sharedStrings+xml");
        package.AddRel(main, Office + "sharedStrings", "xl/sharedStrings.xml");
        package.Set("xl/styles.xml", looks.Xml(), Types + "styles+xml");
        package.AddRel(main, Office + "styles", "xl/styles.xml");
        var links = Links(package, main, old);
        var hasMacros = Macros(package, main, box);
        package.Set(main, Book(old, sheets, links, calculation), hasMacros ? "application/vnd.ms-excel.sheet.macroEnabled.main+xml" : Types + "sheet.main+xml");
        if (box is not null)
        {
            if (box.Entries.Any(e => e.Name is "_signatures" or "_xmlsignatures"))
            {
                old.Lost.Add("signature");
            }
            if (box.Entries.Any(e => e.Name is "Revision Log"))
            {
                old.Lost.Add("sharing");
            }
            OldProperties.Write(package, box);
        }
        return (package, [.. old.Lost.Order(StringComparer.Ordinal)], old.LostFormulas);
    }

    /// <summary>Names a new workbook takes: none is empty, too long or there twice, and none has a sign that is not allowed.</summary>
    private static string[] SheetNames(OldBook old)
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return [.. old.Sheets.Select((s, i) =>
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

    private static XElement Book(OldBook old, XElement sheets, XElement? links, IReadOnlyDictionary<string, string>? calculation)
    {
        var n = Sheet.Ns;
        XAttribute? On(string name, bool on) => on ? new XAttribute(name, 1) : null;
        var active = old.ActiveSheet < old.NewNumbers.Length ? Math.Max(0, old.NewNumbers[old.ActiveSheet]) : 0;
        var first = old.FirstTab < old.NewNumbers.Length ? Math.Max(0, old.NewNumbers[old.FirstTab]) : 0;
        var calc = new XElement(n + "calcPr", (calculation ?? new Dictionary<string, string>()).Where(c => c switch
        {
            { Key: "calcMode", Value: "auto" } or { Key: "refMode", Value: "A1" } or { Key: "iterate", Value: "0" } or { Key: "iterateCount", Value: "100" } or { Key: "iterateDelta", Value: "0.001" } => false,
            _ => true,
        }).Select(c => new XAttribute(c.Key, c.Value)), old.AsShown ? new XAttribute("fullPrecision", 0) : null);
        var names = Names(old).ToList();
        return new XElement(n + "workbook", new XAttribute(XNamespace.Xmlns + "r", Sheet.RelNs),
            old.IsReadOnlyAdvised || old.WriteLock != 0 ? new XElement(n + "fileSharing", On("readOnlyRecommended", old.IsReadOnlyAdvised), old.WriteLock != 0 ? new XAttribute("reservationPassword", old.WriteLock.ToString("X4", CultureInfo.InvariantCulture)) : null) : null,
            new XElement(n + "workbookPr", On("date1904", old.Date1904), old.CodeName is { Length: > 0 } code ? new XAttribute("codeName", code) : null),
            old.LocksStructure || old.LocksWindows ? new XElement(n + "workbookProtection", old.Password != 0 ? new XAttribute("workbookPassword", old.Password.ToString("X4", CultureInfo.InvariantCulture)) : null, On("lockStructure", old.LocksStructure), On("lockWindows", old.LocksWindows)) : null,
            new XElement(n + "bookViews", new XElement(n + "workbookView", old.HidesTabs ? new XAttribute("showSheetTabs", 0) : null, old.TabRatio is not 600 and > 0 and <= 1000 ? new XAttribute("tabRatio", old.TabRatio) : null, first > 0 ? new XAttribute("firstSheet", first) : null, active > 0 ? new XAttribute("activeTab", active) : null)),
            sheets, links, names.Count > 0 ? new XElement(n + "definedNames", names) : null, calc);
    }

    private static IEnumerable<XElement> Names(OldBook old)
    {
        var used = new HashSet<(string, int)>();
        foreach (var name in old.Names)
        {
            // Marks of newer functions are no names, and macros are not called by a name of the workbook any more.
            if (name.Name.StartsWith("_xl", StringComparison.OrdinalIgnoreCase) && !name.Name.StartsWith("_xlnm.", StringComparison.Ordinal) || name.Name == "_xlnm.Unknown" || name.IsMacro || name.Tokens.Length == 0)
            {
                continue;
            }
            var home = name.Sheet < 0 ? -1 : name.Sheet < old.NewNumbers.Length ? old.NewNumbers[name.Sheet] : -2;
            if (home < -1 || name.Sheet >= 0 && home < 0 || !name.Name.StartsWith("_xlnm.", StringComparison.Ordinal) && !ExcelRules.IsName(name.Name) || !used.Add((name.Name.ToUpperInvariant(), home)))
            {
                continue;
            }
            if (old.Room(new OldFormula(name.Tokens, name.More, old, OldPlace.Name).Text(0, 0)) is not { } text)
            {
                old.Lost.Add("names");
                continue;
            }
            yield return new XElement(Sheet.Ns + "definedName", new XAttribute("name", name.Name), home >= 0 ? new XAttribute("localSheetId", home) : null, name.IsHidden ? new XAttribute("hidden", 1) : null, text);
        }
    }

    private static byte[] Texts(OldBook old, OldLooks looks)
    {
        using var ms = new MemoryStream();
        using (var w = System.Xml.XmlWriter.Create(ms, new System.Xml.XmlWriterSettings { Encoding = new UTF8Encoding(false), NewLineHandling = System.Xml.NewLineHandling.Entitize }))
        {
            w.WriteStartDocument(true);
            w.WriteStartElement("sst", Sheet.Ns.NamespaceName);
            w.WriteAttributeString("uniqueCount", old.Texts.Count.ToString(CultureInfo.InvariantCulture));
            foreach (var t in old.Texts)
            {
                if (t.Runs is { Length: > 0 })
                {
                    looks.Text("si", t).WriteTo(w);
                    continue;
                }
                w.WriteStartElement("si", Sheet.Ns.NamespaceName);
                SharedStrings.WriteText(w, "t", XText.Encode(t.Letters));
                w.WriteEndElement();
            }
            w.WriteEndElement();
        }
        return ms.ToArray();
    }

    // ---- The rest of the file ----

    /// <summary>The colours of Excel 2007, which are meant when a file names a colour of the theme and has none.</summary>
    private static readonly (string New, string Old)[] EarlierColors =
    [
        ("44546A", "1F497D"), ("E7E6E6", "EEECE1"), ("4472C4", "4F81BD"), ("ED7D31", "C0504D"), ("A5A5A5", "9BBB59"), ("FFC000", "8064A2"), ("5B9BD5", "4BACC6"), ("70AD47", "F79646"), ("0563C1", "0000FF"), ("954F72", "800080"),
    ];

    private static void Theme(OoxmlPackage package, OldBook old)
    {
        const string part = "xl/theme/theme1.xml";
        if (old.Theme is { Length: > 0 } bytes)
        {
            try
            {
                using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
                if (zip.Entries.FirstOrDefault(e => e.FullName.EndsWith("theme/theme1.xml", StringComparison.OrdinalIgnoreCase)) is { Length: < 10_000_000 } entry)
                {
                    using var s = entry.Open();
                    using var r = OoxmlPackage.Reader(s);
                    var xml = XElement.Load(r);
                    // Pictures of the theme lie in the old one, and nothing leads there.
                    if (xml.Name.LocalName == "theme" && !xml.DescendantsAndSelf().Attributes().Any(a => a.Name.Namespace == Sheet.RelNs))
                    {
                        package.Set(part, xml);
                        return;
                    }
                }
            }
            catch (Exception e) when (e is InvalidDataException or System.Xml.XmlException or NotSupportedException)
            {
            }
        }
        var theme = Encoding.UTF8.GetString(package.Bytes(part)!);
        foreach (var (now, then) in EarlierColors)
        {
            theme = theme.Replace($"srgbClr val=\"{now}\"", $"srgbClr val=\"{then}\"", StringComparison.Ordinal);
        }
        package.Set(part, Encoding.UTF8.GetBytes(theme));
    }

    /// <summary>
    /// The macros lie in a folder of the old file; in a new one the same folder is a file of its own. Their bytes stay as they are.
    /// </summary>
    private static bool Macros(OoxmlPackage package, string main, CompoundFile? box)
    {
        if (box is null)
        {
            return false;
        }
        var room = 500_000_000;
        var streams = new List<(string, byte[])>();
        foreach (var e in box.Entries.Where(e => !e.IsStorage && e.Path.StartsWith(MacroFolder, StringComparison.OrdinalIgnoreCase)))
        {
            var bytes = box.Bytes(e, room, out _);
            room -= bytes.Length;
            streams.Add((e.Path[MacroFolder.Length..], bytes));
        }
        if (!streams.Exists(s => s.Item1.Equals("VBA/dir", StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }
        // Frames and pages of windows are folders that say whose they are; Excel finds its way without that as well, but nothing is to be lost.
        var classes = box.Entries.Where(e => e.IsStorage && e.Class != default && e.Path.StartsWith(MacroFolder, StringComparison.OrdinalIgnoreCase)).ToDictionary(e => e.Path[MacroFolder.Length..], e => e.Class);
        package.Set("xl/vbaProject.bin", CompoundWriter.Write(streams, classes), "application/vnd.ms-office.vbaProject");
        package.AddRel(main, "http://schemas.microsoft.com/office/2006/relationships/vbaProject", "xl/vbaProject.bin");
        return true;
    }

    /// <summary>Other workbooks the formulas refer to, with what was last seen there.</summary>
    private static XElement? Links(OoxmlPackage package, string main, OldBook old)
    {
        var n = Sheet.Ns;
        var all = new XElement(n + "externalReferences");
        foreach (var s in old.Sources.Where(s => s.Number > 0).OrderBy(s => s.Number))
        {
            var part = package.FreeName("xl/externalLinks/externalLink{0}.xml");
            package.Set(part, [], Types + "externalLink+xml");
            var id = package.AddRel(part, Office + "externalLinkPath", OldSheet.Uri(s.Path!), external: true);
            // In a formula of another workbook the sheets are counted there.
            var names = s.Names.Where(x => x.Name.Length > 0).DistinctBy(x => (x.Name.ToUpperInvariant(), x.Sheet)).Select(x => new XElement(n + "definedName", new XAttribute("name", x.Name),
                Meaning(s, x.Tokens) is { } text ? new XAttribute("refersTo", "=" + text) : null, x.Sheet > 0 && x.Sheet <= s.Sheets.Count ? new XAttribute("sheetId", x.Sheet - 1) : null)).ToList();
            var cells = s.Cells.Where(c => c.Sheet < s.Sheets.Count).GroupBy(c => c.Sheet).OrderBy(g => g.Key).Select(g => new XElement(n + "sheetData", new XAttribute("sheetId", g.Key),
                g.GroupBy(c => c.Row).OrderBy(r => r.Key).Select(r => new XElement(n + "row", new XAttribute("r", r.Key + 1), r.DistinctBy(c => c.Col).OrderBy(c => c.Col).Select(c => new XElement(n + "cell", new XAttribute("r", A1.Cell(c.Row, c.Col)),
                    c.Value switch { string => new XAttribute("t", "str"), bool => new XAttribute("t", "b"), ErrorCode => new XAttribute("t", "e"), _ => null },
                    new XElement(n + "v", c.Value switch { string t => XText.Encode(t), bool b => b ? "1" : "0", ErrorCode e => Errors.Name(e), double v => OldFormula.NumberText(v), _ => "" }))))))).ToList();
            package.Set(part, new XElement(n + "externalLink", new XElement(n + "externalBook", new XAttribute(XNamespace.Xmlns + "r", Sheet.RelNs), new XAttribute(Sheet.RelNs + "id", id),
                s.Sheets.Count > 0 ? new XElement(n + "sheetNames", s.Sheets.Select(x => new XElement(n + "sheetName", new XAttribute("val", XText.Encode(x))))) : null,
                names.Count > 0 ? new XElement(n + "definedNames", names) : null, cells.Count > 0 ? new XElement(n + "sheetDataSet", cells) : null)));
            all.Add(new XElement(n + "externalReference", new XAttribute(Sheet.RelNs + "id", package.AddRel(main, Office + "externalLink", part))));
        }
        return all.HasElements ? all : null;
    }

    /// <summary>
    /// What a name of another workbook means there; null when that is not a cell or an area. Its reference has another form than any other: the
    /// first and the last sheet stand in it.
    /// </summary>
    private static string? Meaning(OldSource source, byte[] tokens)
    {
        if (tokens.Length < 9 || tokens[0] is not (0x3A or 0x5A or 0x7A or 0x3B or 0x5B or 0x7B))
        {
            return null;
        }
        int Short(int at) => BinaryPrimitives.ReadUInt16LittleEndian(tokens.AsSpan(at));
        int first = Short(1), last = Short(3);
        if (first >= source.Sheets.Count || last >= source.Sheets.Count)
        {
            return null;
        }
        var isArea = (tokens[0] & 0x1F) == 0x1B;
        if (isArea && tokens.Length < 13)
        {
            return null;
        }
        var area = isArea ? OldBook.Grown(Short(5), Short(7), Short(9), Short(11)) : Area.Of(Short(5), Short(7) & 0xFF);
        return Printer.SheetPrefix(new SheetSpec(source.Sheets[first], first == last ? null : source.Sheets[last])) + A1.AbsRange(area);
    }
}

/// <summary>What the file says about itself: its title, its author and so on (MS-OLEPS). They go into the new file as they are.</summary>
internal static class OldProperties
{
    public static void Write(OoxmlPackage package, CompoundFile box)
    {
        var all = Read(box, "\x0005SummaryInformation");
        var more = Read(box, "\x0005DocumentSummaryInformation");
        if (package.RelOfKind("", "core-properties")?.Target is not { } part || package.Xml(part) is not { } xml)
        {
            return;
        }
        XNamespace cp = "http://schemas.openxmlformats.org/package/2006/metadata/core-properties", dc = "http://purl.org/dc/elements/1.1/", terms = "http://purl.org/dc/terms/", xsi = "http://www.w3.org/2001/XMLSchema-instance";
        xml.SetAttributeValue(XNamespace.Xmlns + "dc", dc.NamespaceName);
        xml.RemoveNodes();
        void Words(XName name, object? value)
        {
            if (value is string { Length: > 0 } text)
            {
                xml.Add(new XElement(name, XText.Encode(text)));
            }
        }
        void Time(string name, object? value)
        {
            if (value is DateTime time)
            {
                xml.Add(new XElement(terms + name, new XAttribute(xsi + "type", "dcterms:W3CDTF"), time.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture)));
            }
        }
        Words(dc + "title", all.GetValueOrDefault(2));
        Words(dc + "subject", all.GetValueOrDefault(3));
        Words(dc + "creator", all.GetValueOrDefault(4));
        Words(cp + "keywords", all.GetValueOrDefault(5));
        Words(dc + "description", all.GetValueOrDefault(6));
        Words(cp + "lastModifiedBy", all.GetValueOrDefault(8));
        Time("created", all.GetValueOrDefault(12));
        Time("modified", all.GetValueOrDefault(13));
        Words(cp + "category", more.GetValueOrDefault(2));
        package.Set(part, xml);
    }

    private static Dictionary<int, object> Read(CompoundFile box, string stream)
    {
        var all = new Dictionary<int, object>();
        if (box.Find(stream) is not { } entry)
        {
            return all;
        }
        var bytes = box.Bytes(entry, 1 << 20, out _);
        try
        {
            uint Int(long at) => BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(checked((int)at)));
            long from = Int(44);
            var count = Math.Min(Int(from + 4), 200);
            var encoding = Encoding.Latin1;
            for (var i = 0; i < count; i++)
            {
                var id = (int)Int(from + 8 + (i * 8));
                var at = from + Int(from + 12 + (i * 8));
                switch (Int(at) & 0xFFFF)
                {
                    case 2 when id == 1:
                        encoding = VbaProject.EncodingOf((ushort)Int(at + 4));
                        break;
                    case 30:
                        all[id] = encoding.GetString(bytes, checked((int)at + 8), checked((int)Int(at + 4))).Split('\0')[0];
                        break;
                    case 31:
                        all[id] = Encoding.Unicode.GetString(bytes, checked((int)at + 8), checked((int)Int(at + 4) * 2)).Split('\0')[0];
                        break;
                    case 64 when (Int(at + 4) | ((long)Int(at + 8) << 32)) is > 0 and var ticks && ticks < DateTime.MaxValue.ToFileTimeUtc():
                        all[id] = DateTime.FromFileTimeUtc(ticks);
                        break;
                }
            }
        }
        catch (Exception e) when (e is ArgumentException or OverflowException)
        {
            // What can be read of it is enough.
        }
        return all;
    }
}
