// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Matrix.Common.Files;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;
using static Matrix.Sheets.Files.Binary.Make;

namespace Matrix.Sheets.Files.Foreign;

/// <summary>
/// Opens the workbooks of LibreOffice, OpenOffice and others (.ods, .ots; OpenDocument, also as a single XML file, .fods). They are only read: a new workbook
/// is made of them in memory, and that is opened like any other. What has no place in it is listed (<see cref="Workbook.Lost"/>). Nothing a document
/// points to is ever fetched: pictures come only out of the file itself.
/// </summary>
public static class OpenDocument
{
    private const string Kind = "application/vnd.oasis.opendocument.";

    /// <summary>True for a packed document of any kind, texts and slides included.</summary>
    public static bool IsOne(byte[] file)
    {
        if (file.Length < 30 || file[0] != 'P' || file[1] != 'K')
        {
            return false;
        }
        // The kind stands at the very beginning, not packed.
        var head = Encoding.Latin1.GetString(file, 0, Math.Min(file.Length, 200));
        if (head.Contains("mimetype" + Kind, StringComparison.Ordinal))
        {
            return true;
        }
        try
        {
            using var zip = new ZipArchive(new MemoryStream(file, writable: false), ZipArchiveMode.Read);
            return zip.Entries.Count <= OoxmlPackage.MaxParts && zip.GetEntry("content.xml") is not null && zip.GetEntry("[Content_Types].xml") is null;
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

    /// <exception cref="FileOpenException">It is damaged, encrypted, too large, or no spreadsheet.</exception>
    public static Workbook Read(byte[] file, CultureInfo culture) => Foreign.Safely(() =>
    {
        using var parts = new Parts(file);
        var kind = parts.Bytes("mimetype", 200) is { } said ? Encoding.UTF8.GetString(said).Trim() : "";
        if (kind.Length > 0 && !kind.StartsWith(Kind + "spreadsheet", StringComparison.Ordinal))
        {
            throw new FileOpenException(OpenProblem.NotKnown, "another kind of document: " + kind);
        }
        if (parts.Has("encrypted-package") || parts.Xml("META-INF/manifest.xml")?.Descendants(Odf.Manifest + "encryption-data").Any() == true)
        {
            throw new FileOpenException(OpenProblem.Encrypted, "a document with a password");
        }
        if (!parts.Has("content.xml"))
        {
            throw new FileOpenException(OpenProblem.Damaged, "no content");
        }
        return new OpenReading(() => parts.Open("content.xml"), parts, culture).Run();
    });

    /// <summary>The same as a single XML file.</summary>
    public static Workbook ReadFlat(byte[] file, CultureInfo culture) => Foreign.Safely(() => new OpenReading(() => Foreign.Reader(file), null, culture).Run());

    /// <summary>The files in the package, with the limits that hold for a new workbook.</summary>
    internal sealed class Parts : IDisposable
    {
        private readonly ZipArchive _zip;
        private readonly Dictionary<string, ZipArchiveEntry> _all = new(StringComparer.Ordinal);
        private long _room = OoxmlPackage.MaxTotalBytes;

        public Parts(byte[] file)
        {
            _zip = new ZipArchive(new MemoryStream(file, writable: false), ZipArchiveMode.Read);
            if (_zip.Entries.Count > OoxmlPackage.MaxParts)
            {
                throw new FileOpenException(OpenProblem.TooLarge, "too many parts");
            }
            foreach (var e in _zip.Entries)
            {
                _all.TryAdd(e.FullName.Replace('\\', '/').TrimStart('/'), e);
            }
        }

        public bool Has(string name) => _all.ContainsKey(name);

        public XmlReader Open(string name) => OoxmlPackage.Reader(new Limited(_all[name].Open(), OoxmlPackage.MaxPartBytes));

        /// <summary>All of a part; null when it is not there, or longer than that.</summary>
        public byte[]? Bytes(string name, int most)
        {
            if (!_all.TryGetValue(name, out var entry))
            {
                return null;
            }
            using var s = entry.Open();
            using var ms = new MemoryStream();
            var buffer = new byte[1 << 16];
            for (int n; (n = s.Read(buffer)) > 0;)
            {
                _room -= n;
                if (_room < 0)
                {
                    throw new FileOpenException(OpenProblem.TooLarge, "too much in it");
                }
                if (ms.Length + n > most)
                {
                    return null;
                }
                ms.Write(buffer, 0, n);
            }
            return ms.ToArray();
        }

        /// <summary>A small part as XML; null when it is not there or cannot be read (it only says something about the rest).</summary>
        public XElement? Xml(string name)
        {
            if (Bytes(name, 100_000_000) is not { } bytes)
            {
                return null;
            }
            try
            {
                using var r = OoxmlPackage.Reader(new MemoryStream(bytes));
                r.MoveToContent();
                return OoxmlPackage.Element(r);
            }
            catch (XmlException)
            {
                return null;
            }
        }

        public void Dispose() => _zip.Dispose();
    }

    /// <summary>A stream that ends with a complaint when more comes out of it than any file should hold.</summary>
    private sealed class Limited(Stream source, long room) : Stream
    {
        private long _room = room;

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            var n = source.Read(buffer);
            _room -= n;
            return _room >= 0 ? n : throw new FileOpenException(OpenProblem.TooLarge, "part too large");
        }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                source.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}

/// <summary>The way from a document to a new workbook.</summary>
internal sealed class OpenReading(Func<XmlReader> open, OpenDocument.Parts? parts, CultureInfo culture)
{
    private readonly Dictionary<string, int> _numbers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, XElement> _views = new(StringComparer.Ordinal);

    public NewBook Book { get; private set; } = null!;

    public OpenStyles Styles { get; } = new();

    /// <summary>What the cells ask of what is typed into them, by name.</summary>
    public Dictionary<string, XElement> Checks { get; } = new(StringComparer.Ordinal);

    public Workbook Run()
    {
        var names = new List<string>();
        var rest = new Dictionary<XName, XElement>();
        using (var r = open())
        {
            r.MoveToContent();
            if (r.NamespaceURI != Odf.Office.NamespaceName || r.LocalName is not ("document-content" or "document"))
            {
                throw new FileOpenException(OpenProblem.NotKnown, "another kind of XML");
            }
            Body(r, e => rest.TryAdd(e.Name, e), () =>
            {
                names.Add(r.GetAttribute("name", Odf.Table.NamespaceName) ?? "");
                r.Skip();
            });
        }
        if (names.Count == 0)
        {
            throw new FileOpenException(OpenProblem.Damaged, "no sheets");
        }
        XElement Root(params string[] parts) => new(Odf.Office + "document-content", parts.Select(p => rest.GetValueOrDefault(Odf.Office + p)));
        Styles.Read(parts?.Xml("styles.xml"));
        Styles.Read(Root("font-face-decls", "styles", "automatic-styles", "master-styles"));

        Book = new NewBook(Styles.Plain);
        Book.Name(names);
        About((parts?.Xml("meta.xml") ?? Root("meta")).Descendants(Odf.Office + "meta").FirstOrDefault());
        var counting = rest.GetValueOrDefault(Odf.Table + "calculation-settings");
        Book.Date1904 = Odf.Get(counting?.Element(Odf.Table + "null-date"), Odf.Table + "date-value")?.StartsWith("1904", StringComparison.Ordinal) == true;
        Book.LocksStructure = _isLocked;
        Views((parts?.Xml("settings.xml") ?? Root("settings")).Descendants(Odf.Config + "config-item-set").FirstOrDefault(s => Odf.Get(s, Odf.Config + "name") is "ooo:view-settings" or "view-settings"));
        foreach (var c in rest.GetValueOrDefault(Odf.Table + "content-validations")?.Elements(Odf.Table + "content-validation") ?? [])
        {
            Checks.TryAdd(Odf.Get(c, Odf.Table + "name") ?? "", c);
        }
        if (rest.GetValueOrDefault(Odf.Office + "scripts")?.Descendants().Any(e => e.Name.LocalName is "script" or "library-embedded" or "libraries") == true || parts?.Has("Basic/script-lc.xml") == true)
        {
            Book.Lost.Add("otherMacros");
        }
        if (rest.GetValueOrDefault(Odf.Table + "data-pilot-tables")?.HasElements == true)
        {
            Book.Lost.Add("pivots");
        }
        if (rest.ContainsKey(Odf.Table + "dde-links"))
        {
            Book.Lost.Add("queries");
        }
        if (parts?.Has("META-INF/documentsignatures.xml") == true)
        {
            Book.Lost.Add("signature");
        }

        using (var r = open())
        {
            var number = 0;
            r.MoveToContent();
            Body(r, null, () => new OpenSheet(this, number, _views.GetValueOrDefault(names[number++])).Read(r));
        }
        Names(rest.GetValueOrDefault(Odf.Table + "named-expressions"), -1);
        Lists(rest.GetValueOrDefault(Odf.Table + "database-ranges"));
        return Book.Open(culture, BookSource.OpenDocument);
    }

    private bool _isLocked;

    /// <summary>Goes through the parts of the document: hands over what stands beside the sheets, and stops at each sheet.</summary>
    private void Body(XmlReader r, Action<XElement>? other, Action sheet)
    {
        void Take()
        {
            if (other is null)
            {
                r.Skip();
            }
            else
            {
                other(OoxmlPackage.Element(r));
            }
        }
        if (!Foreign.Enter(r))
        {
            return;
        }
        while (Foreign.Next(r))
        {
            if (r.LocalName != "body" || r.NamespaceURI != Odf.Office.NamespaceName)
            {
                Take();
                continue;
            }
            if (!Foreign.Enter(r))
            {
                continue;
            }
            while (Foreign.Next(r))
            {
                if (r.LocalName != "spreadsheet" || r.NamespaceURI != Odf.Office.NamespaceName)
                {
                    r.Skip();
                    continue;
                }
                _isLocked = r.GetAttribute("structure-protected", Odf.Table.NamespaceName) == "true";
                if (!Foreign.Enter(r))
                {
                    continue;
                }
                while (Foreign.Next(r))
                {
                    if (r.LocalName == "table" && r.NamespaceURI == Odf.Table.NamespaceName)
                    {
                        sheet();
                    }
                    else
                    {
                        Take();
                    }
                }
                Foreign.Leave(r);
            }
            Foreign.Leave(r);
        }
    }

    private void About(XElement? meta)
    {
        string? Word(XName name) => (string?)meta?.Element(name);
        Book.About(Word(Odf.Dc + "title"), Word(Odf.Dc + "subject"), Word(Odf.Meta + "initial-creator") ?? Word(Odf.Dc + "creator"), meta is null ? null : string.Join(", ", meta.Elements(Odf.Meta + "keyword").Take(100).Select(k => k.Value)), Word(Odf.Dc + "description"),
            DateTime.TryParse(Word(Odf.Meta + "creation-date"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var made) ? made : null);
    }

    /// <summary>Where the user was: the sheet in front, and for each sheet what stands still.</summary>
    private void Views(XElement? settings)
    {
        var view = settings?.Descendants(Odf.Config + "config-item-map-entry").FirstOrDefault();
        foreach (var e in view?.Elements(Odf.Config + "config-item-map-named").FirstOrDefault(m => Odf.Get(m, Odf.Config + "name") == "Tables")?.Elements(Odf.Config + "config-item-map-entry") ?? [])
        {
            _views.TryAdd(Odf.Get(e, Odf.Config + "name") ?? "", e);
        }
        if (Setting(view, "ActiveTable") is { } active && Book.NameOf(active) is { } name)
        {
            Book.ActiveSheet = Book.Sheets.FindIndex(s => s.Name == name);
        }
    }

    public static string? Setting(XElement? of, string name) => of?.Elements(Odf.Config + "config-item").FirstOrDefault(i => Odf.Get(i, Odf.Config + "name") == name)?.Value;

    // ---- Looks ----

    /// <summary>The number of the look with a name in the new file.</summary>
    public int NumberOf(string? style)
    {
        if (style is null)
        {
            return 0;
        }
        return _numbers.TryGetValue(style, out var known) ? known : _numbers[style] = Book.Looks.Cell(Styles.Look(style));
    }

    // ---- Names and lists ----

    public string? Formula(string? text, int row, int col) => Book.Formula(OpenFormula.Read(text, Book), row, col);

    public void Names(XElement? names, int sheet)
    {
        foreach (var e in names?.Elements() ?? [])
        {
            var name = Odf.Get(e, Odf.Table + "name") ?? "";
            if (e.Name.LocalName == "named-range" && Odf.Get(e, Odf.Table + "cell-range-address") is { } address)
            {
                if (sheet >= 0 && name is "Print_Area" or "Print_Titles" or "_FilterDatabase")
                {
                    if (name != "_FilterDatabase")
                    {
                        Paper(sheet, name, OpenFormula.Cells(address, Book, sheet).Select(c => c.Area));
                    }
                    continue;
                }
                Book.Define(name, sheet, Book.Formula(string.Join(',', address.Contains('\'') ? [Bracketed(address)] : address.Split(' ').Select(Bracketed)), 0, 0));
            }
            else if (e.Name.LocalName == "named-expression")
            {
                Book.Define(name, sheet, Formula(Odf.Get(e, Odf.Table + "expression"), 0, 0));
            }
        }
        string? Bracketed(string address) => OpenFormula.Reference(address, Book);
    }

    /// <summary>What of a sheet is printed ("Print_Area"), or on every page ("Print_Titles").</summary>
    public void Paper(int sheet, string name, IEnumerable<Area> cells)
    {
        var all = cells.Take(500).ToList();
        if (all.Count > 0)
        {
            var prefix = Printer.SheetPrefix(new SheetSpec(Book.Sheets[sheet].Name));
            Book.Define("_xlnm." + name, sheet, string.Join(',', all.Select(a => prefix + A1.AbsRange(a))));
        }
    }

    /// <summary>The filters over lists.</summary>
    private void Lists(XElement? ranges)
    {
        foreach (var e in ranges?.Elements(Odf.Table + "database-range") ?? [])
        {
            if (e.Elements().Any(x => x.Name.LocalName.StartsWith("database-source", StringComparison.Ordinal)))
            {
                Book.Lost.Add("queries");
            }
            if (Odf.Get(e, Odf.Table + "display-filter-buttons") != "true" || OpenFormula.Cells(Odf.Get(e, Odf.Table + "target-range-address"), Book) is not [var list])
            {
                continue;
            }
            if (Book.Sheets[list.Sheet].Filter is not null)
            {
                // A sheet has one filter here.
                Book.Lost.Add("filters");
                continue;
            }
            Foreign.Filter(Book, list.Sheet, list.Area, Conditions(e.Element(Odf.Table + "filter")));
        }
    }

    private List<(int, XElement)> Conditions(XElement? filter)
    {
        var all = new List<(int, XElement)>();
        // An "or" of conditions on one column, or an "and" of those on several, each of which may be an "or" itself.
        IEnumerable<(XElement Group, List<XElement> Those)> Groups(XElement? e, bool and) => (e?.Elements() ?? []).Where(x => x.Name.LocalName is "filter-and" or "filter-or").SelectMany(x => Groups(x, x.Name.LocalName == "filter-and"))
            .Concat(e is null ? [] : e.Elements(Odf.Table + "filter-condition").GroupBy(c => Odf.Get(c, Odf.Table + "field-number")).Select(g => (e, g.ToList())));
        foreach (var (group, those) in Groups(filter, true))
        {
            var column = Foreign.Whole(Odf.Get(those[0], Odf.Table + "field-number")) ?? -1;
            string Sign(XElement c) => Odf.Get(c, Odf.Table + "operator") ?? "=";
            string Value(XElement c) => Odf.Get(c, Odf.Table + "value") ?? "";
            // A whole choice from the list stands in one condition.
            var chosen = those.SelectMany(c => c.Elements(Odf.Table + "filter-set-item").Select(Value)).ToList();
            var condition = those is [var one] && Sign(one) is "top values" or "bottom values" or "top percent" or "bottom percent" ? Foreign.Real(Value(those[0])) is >= 1 and <= 500 and var many
                    ? E("top10", Off("top", Sign(those[0]).StartsWith("bottom", StringComparison.Ordinal)), On("percent", Sign(those[0]).EndsWith("percent", StringComparison.Ordinal)), new XAttribute("val", many)) : null
                : those is [var empty] && Sign(empty) is "empty" ? E("filters", new XAttribute("blank", 1))
                : those is [var full] && Sign(full) is "!empty" ? Foreign.Conditions([("notEqual", " ")], false)
                : those.TrueForAll(c => Sign(c) == "=") && (group.Name.LocalName != "filter-and" || those.Count == 1) ? E("filters", (chosen.Count > 0 ? chosen : those.Select(Value)).Take(10_000).Select(v => E("filter", new XAttribute("val", XText.Encode(v)))))
                : those.Count <= 2 && those.TrueForAll(c => Foreign.Comparison(Sign(c)) is not null) ? Foreign.Conditions([.. those.Select(c => (Foreign.Comparison(Sign(c))!, Value(c)))], group.Name.LocalName == "filter-and") : null;
            if (condition is null || column < 0)
            {
                // The rows it has hidden stay hidden.
                Book.Lost.Add("filters");
                continue;
            }
            all.Add((column, condition));
        }
        return all;
    }

    // ---- Pictures ----

    /// <summary>The bytes of a picture that lies in the file; null for any other. An address of another place is never opened.</summary>
    public byte[]? Picture(XElement image)
    {
        if (image.Element(Odf.Office + "binary-data") is { } data)
        {
            try
            {
                return data.Value.Length < 140_000_000 ? Convert.FromBase64String(data.Value) : null;
            }
            catch (FormatException)
            {
                return null;
            }
        }
        return Odf.Get(image, Odf.Link + "href") is { } address && parts is not null && !address.Contains(':') && !address.StartsWith('/') && !address.StartsWith('\\') ? parts.Bytes(address.StartsWith("./", StringComparison.Ordinal) ? address[2..] : address, 100_000_000) : null;
    }

    /// <summary>Whether an object in the file is a chart.</summary>
    public bool IsChart(XElement item) => item.Element(Odf.Office + "document") is { } own ? Odf.Get(own, Odf.Office + "mimetype")?.Contains("chart", StringComparison.Ordinal) == true
        : Odf.Get(item, Odf.Link + "href") is { } address && parts?.Bytes(address.Replace("./", "", StringComparison.Ordinal) + "/mimetype", 200) is { } kind ? Encoding.UTF8.GetString(kind).Contains("chart", StringComparison.Ordinal)
        : Odf.Get(item, Odf.Draw + "notify-on-update-of-ranges") is not null || item.Name.LocalName == "object";
}
