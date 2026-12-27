// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Matrix.Common.Files;

namespace Matrix.Common.Ooxml;

/// <summary>A relationship of a part. <see cref="Target"/> is the full name of the part it points to, unless it is external.</summary>
public sealed record PartRel(string Id, string Type, string Target, bool External)
{
    /// <summary>The last word of the type, e.g. "worksheet", "chart" (the same for the transitional and the strict form).</summary>
    public string Kind => Type[(Type.LastIndexOf('/') + 1)..];

    /// <summary>It leads to a place in the same workbook ("#Sheet2!A1"), as a link of a picture may: that is no part.</summary>
    public bool IsPlace => !External && Target.StartsWith('#');
}

/// <summary>
/// An Office file (a ZIP of parts), held in memory with every part it has, known or unknown. Parts that nobody replaces are
/// written back byte for byte: this is what keeps charts, pivot tables, macros and everything newer than this program.
/// Large parts stay packed until somebody reads them.
/// Reading has limits, so a damaged or hostile file cannot exhaust the memory; links to the outside are never followed.
/// </summary>
public sealed class OoxmlPackage
{
    public const int MaxParts = 20_000;
    public const long MaxPartBytes = 1L << 30;
    public const long MaxTotalBytes = 2L << 30;

    public static readonly XNamespace RelNs = "http://schemas.openxmlformats.org/package/2006/relationships";
    public static readonly XNamespace TypesNs = "http://schemas.openxmlformats.org/package/2006/content-types";
    public const string OfficeRel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    private const string TypesPart = "[Content_Types].xml";

    private static readonly XmlReaderSettings Safe = new() { CloseInput = true, DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreProcessingInstructions = false };

    // The names keep the spelling of the file; looking them up ignores case, as Office does.
    private readonly List<string> _order = [];
    private readonly Dictionary<string, PartContent> _parts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<PartRel>> _rels = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The same by their ids, for parts with very many of them.</summary>
    private readonly Dictionary<string, Dictionary<string, PartRel>> _relsById = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _changedRels = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _defaults = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _overrides = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _zipNames = new(StringComparer.OrdinalIgnoreCase);
    private bool _typesChanged;

    private OoxmlPackage()
    {
    }

    public IReadOnlyList<string> PartNames => _order;

    /// <summary>An empty package with the usual default types.</summary>
    public static OoxmlPackage Create()
    {
        var p = new OoxmlPackage { _typesChanged = true };
        p._defaults["rels"] = "application/vnd.openxmlformats-package.relationships+xml";
        p._defaults["xml"] = "application/xml";
        return p;
    }

    public static OoxmlPackage Read(byte[] file)
    {
        if (file.Length == 0)
        {
            throw new FileOpenException(OpenProblem.Empty, "empty file");
        }
        if (file.Length >= 8 && file[0] == 0xD0 && file[1] == 0xCF && file[2] == 0x11 && file[3] == 0xE0)
        {
            // Old Office files and password-protected new ones are both OLE compound files; the protected ones hold a
            // stream called "EncryptedPackage" (UTF-16 in the directory). An old workbook does not come here (OldWorkbook reads it).
            var mark = Encoding.Unicode.GetBytes("EncryptedPackage");
            throw new FileOpenException(file.AsSpan().IndexOf(mark) >= 0 ? OpenProblem.Encrypted : OpenProblem.NotKnown, "OLE compound file");
        }
        if (file.Length < 4 || file[0] != 'P' || file[1] != 'K')
        {
            throw new FileOpenException(OpenProblem.NotKnown, "not a ZIP file");
        }
        var package = new OoxmlPackage();
        try
        {
            using var zip = new ZipArchive(new MemoryStream(file, writable: false), ZipArchiveMode.Read);
            if (zip.Entries.Count > MaxParts)
            {
                throw new FileOpenException(OpenProblem.TooLarge, "too many parts");
            }
            long total = 0;
            var buffer = new byte[1 << 17];
            for (var i = 0; i < zip.Entries.Count; i++)
            {
                var entry = zip.Entries[i];
                if (entry.FullName.EndsWith('/'))
                {
                    continue;
                }
                using var s = entry.Open();
                using var ms = new MemoryStream((int)Math.Clamp(entry.Length, 0, PartContent.Large));
                long length = 0;
                for (int n; (n = s.Read(buffer)) > 0;)
                {
                    length += n;
                    total += n;
                    if (length > MaxPartBytes || total > MaxTotalBytes)
                    {
                        throw new FileOpenException(OpenProblem.TooLarge, "part too large: " + entry.FullName);
                    }
                    // A large one is only gone through here, so that a damaged file is noticed now and not when it is saved.
                    if (length <= PartContent.Large)
                    {
                        ms.Write(buffer, 0, n);
                    }
                }
                var name = Unescape(Clean(entry.FullName));
                if (name != entry.FullName)
                {
                    package._zipNames[name] = entry.FullName;
                }
                package.Store(name, length <= PartContent.Large ? new PlainContent(ms.ToArray()) : new PackedContent(file, i, length));
            }
        }
        catch (InvalidDataException e)
        {
            throw new FileOpenException(OpenProblem.Damaged, "damaged ZIP", e);
        }
        if (!package._parts.ContainsKey(TypesPart))
        {
            throw new FileOpenException(OpenProblem.NotKnown, "a ZIP file, but not an Office one");
        }
        var types = package.Xml(TypesPart)!;
        foreach (var e in types.Elements())
        {
            var type = (string?)e.Attribute("ContentType") ?? "";
            if (e.Name.LocalName == "Default")
            {
                package._defaults[(string?)e.Attribute("Extension") ?? ""] = type;
            }
            else if (e.Name.LocalName == "Override")
            {
                package._overrides[Unescape(Clean((string?)e.Attribute("PartName") ?? ""))] = type;
            }
        }
        return package;
    }

    private static string Unescape(string name) => name.Contains('%') ? Uri.UnescapeDataString(name) : name;

    private static string Clean(string name) => name.Replace('\\', '/').TrimStart('/');

    private void Store(string name, PartContent content)
    {
        if (!_parts.ContainsKey(name))
        {
            _order.Add(name);
        }
        _parts[name] = content;
    }

    public bool Has(string part) => _parts.ContainsKey(Clean(part));

    /// <summary>All of a part. Large ones are unpacked every time: whoever can do with less asks <see cref="Open"/>.</summary>
    public byte[]? Bytes(string part) => _parts.GetValueOrDefault(Clean(part))?.Bytes();

    /// <summary>How long a part is; null when it does not exist (or is still to be made).</summary>
    public long? Length(string part) => _parts.GetValueOrDefault(Clean(part))?.Length;

    /// <summary>Another object as soon as a part has another content; null when it does not exist.</summary>
    public object? Identity(string part) => _parts.GetValueOrDefault(Clean(part));

    /// <summary>Opens what the part holds now, also after it has been replaced.</summary>
    public Func<Stream>? Content(string part) => _parts.GetValueOrDefault(Clean(part)) is { } content ? content.Open : null;

    public Stream? Open(string part) => _parts.GetValueOrDefault(Clean(part))?.Open();

    public XmlReader? Reader(string part) => Open(part) is { } stream ? Reader(stream) : null;

    /// <summary>Reads XML with the limits that hold for all files; the stream is closed with it.</summary>
    public static XmlReader Reader(Stream stream) => XmlReader.Create(stream, Safe);

    /// <summary>A part as XML; null when it does not exist.</summary>
    public XElement? Xml(string part)
    {
        using var reader = Reader(part);
        if (reader is null)
        {
            return null;
        }
        try
        {
            return NotTooDeep(XElement.Load(reader, LoadOptions.PreserveWhitespace));
        }
        catch (XmlException e)
        {
            throw new FileOpenException(OpenProblem.Damaged, "damaged part: " + part, e);
        }
    }

    /// <summary>The element the reader stands on, with everything in it.</summary>
    public static XElement Element(XmlReader reader) => NotTooDeep((XElement)XNode.ReadFrom(reader));

    /// <summary>No program nests elements hundreds of levels deep; copying such a tree would end this one.</summary>
    private static XElement NotTooDeep(XElement root)
    {
        const int most = 300;
        var depth = 1;
        var now = root;
        while (true)
        {
            if (now.HasElements)
            {
                now = now.Elements().First();
                if (++depth > most)
                {
                    throw new XmlException("nested too deeply");
                }
                continue;
            }
            while (now != root && now.ElementsAfterSelf().FirstOrDefault() is null)
            {
                now = now.Parent!;
                depth--;
            }
            if (now == root)
            {
                return root;
            }
            now = now.ElementsAfterSelf().First();
        }
    }

    public string? TypeOf(string part)
    {
        part = Clean(part);
        return _overrides.TryGetValue(part, out var type) || _defaults.TryGetValue(Path.GetExtension(part).TrimStart('.'), out type) ? type : null;
    }

    public void SetType(string part, string type)
    {
        part = Clean(part);
        if (TypeOf(part) != type)
        {
            _overrides[part] = type;
            _typesChanged = true;
        }
    }

    public void SetDefaultType(string extension, string type)
    {
        if (_defaults.TryAdd(extension, type))
        {
            _typesChanged = true;
        }
    }

    /// <summary>Adds or replaces a part. <paramref name="type"/> is needed for new parts whose extension does not tell it.</summary>
    public void Set(string part, byte[] bytes, string? type = null) => Set(part, new PlainContent(bytes), type);

    /// <summary>Adds or replaces a part that is only made while the file is written; it has to come out the same every time.</summary>
    /// <param name="part">Its name.</param>
    /// <param name="write">Makes it.</param>
    /// <param name="type">See above.</param>
    /// <param name="last">It is made after all others.</param>
    public void Set(string part, Action<Stream> write, string? type = null, bool last = false) => Set(part, new MadeContent(write, last), type);

    private void Set(string part, PartContent content, string? type)
    {
        part = Clean(part);
        Store(part, content);
        if (part.EndsWith(".rels", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var known in _rels.Keys.Where(k => string.Equals(RelsPart(k), part, StringComparison.OrdinalIgnoreCase)).ToList())
            {
                _rels.Remove(known);
                _relsById.Remove(known);
                _changedRels.Remove(known);
            }
        }
        if (type is not null)
        {
            SetType(part, type);
        }
    }

    public void Set(string part, XElement xml, string? type = null) => Set(part, ToBytes(xml), type);

    public static byte[] ToBytes(XElement xml)
    {
        using var ms = new MemoryStream();
        using (var w = XmlWriter.Create(ms, new XmlWriterSettings { Encoding = new UTF8Encoding(false), NewLineHandling = NewLineHandling.Entitize }))
        {
            w.WriteStartDocument(standalone: true);
            Proper(xml).WriteTo(w);
        }
        return ms.ToArray();
    }

    /// <summary>
    /// The same element without the characters no XML can hold (a bell, half of a letter made of two): one of them
    /// anywhere must never keep a workbook from being saved.
    /// </summary>
    public static XElement Proper(XElement xml)
    {
        if (xml.DescendantNodesAndSelf().All(n => n is XText t ? IsProper(t.Value) : n is not XElement e || e.Attributes().All(a => IsProper(a.Value))))
        {
            return xml;
        }
        var copy = new XElement(xml);
        foreach (var t in copy.DescendantNodes().OfType<XText>())
        {
            t.Value = Proper(t.Value);
        }
        foreach (var a in copy.DescendantsAndSelf().Attributes())
        {
            a.Value = Proper(a.Value);
        }
        return copy;
    }

    public static string Proper(string text) => IsProper(text) ? text : string.Concat(text.Where((_, i) => IsProper(text, i)));

    private static bool IsProper(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (!IsProper(text, i))
            {
                return false;
            }
        }
        return true;
    }

    private static bool IsProper(string text, int i) => text[i] is var c && (c >= ' ' || c is '\t' or '\n' or '\r') && c < 0xFFFE
        && (!char.IsHighSurrogate(c) || i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) && (!char.IsLowSurrogate(c) || i > 0 && char.IsHighSurrogate(text[i - 1]));

    /// <summary>Removes a part with its own relationships (the relationships pointing to it are the caller's to remove).</summary>
    public void Remove(string part)
    {
        part = Clean(part);
        if (_parts.Remove(part))
        {
            _order.RemoveAll(n => string.Equals(n, part, StringComparison.OrdinalIgnoreCase));
        }
        var rels = RelsPart(part);
        if (_parts.Remove(rels))
        {
            _order.RemoveAll(n => string.Equals(n, rels, StringComparison.OrdinalIgnoreCase));
        }
        _rels.Remove(part);
        _relsById.Remove(part);
        _changedRels.Remove(part);
        if (_overrides.Remove(part))
        {
            _typesChanged = true;
        }
    }

    /// <summary>Every part that can be reached from the package over relationships.</summary>
    public HashSet<string> Reachable()
    {
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var next = new Queue<string>([""]);
        while (next.TryDequeue(out var part))
        {
            foreach (var r in RelList(part))
            {
                if (!r.External && Has(r.Target) && found.Add(r.Target))
                {
                    next.Enqueue(r.Target);
                }
            }
        }
        return found;
    }

    /// <summary>A free part name: "xl/worksheets/sheet{0}.xml" with the first number not in use.</summary>
    public string FreeName(string pattern)
    {
        for (var i = 1; ; i++)
        {
            var name = string.Format(System.Globalization.CultureInfo.InvariantCulture, pattern, i);
            if (!Has(name))
            {
                return name;
            }
        }
    }

    private static string RelsPart(string part)
    {
        var slash = part.LastIndexOf('/');
        return part.Length == 0 ? "_rels/.rels" : $"{part[..(slash + 1)]}_rels/{part[(slash + 1)..]}.rels";
    }

    /// <summary>The relationships of a part ("" for those of the package).</summary>
    public IReadOnlyList<PartRel> Rels(string part) => RelList(Clean(part));

    private List<PartRel> RelList(string part)
    {
        if (_rels.TryGetValue(part, out var list))
        {
            return list;
        }
        var folder = part.Contains('/') ? part[..part.LastIndexOf('/')] : "";
        list = [];
        foreach (var e in Xml(RelsPart(part))?.Elements() ?? [])
        {
            if (e.Name.LocalName != "Relationship" || (string?)e.Attribute("Id") is not { } id)
            {
                continue;
            }
            var external = string.Equals((string?)e.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase);
            var target = (string?)e.Attribute("Target") ?? "";
            list.Add(new PartRel(id, (string?)e.Attribute("Type") ?? "", external || target.StartsWith('#') ? target : Resolve(folder, target), external));
        }
        _rels[part] = list;
        return list;
    }

    public PartRel? Rel(string part, string? id)
    {
        if (id is null)
        {
            return null;
        }
        part = Clean(part);
        return RelList(part) is { Count: < 50 } few ? few.Find(r => r.Id == id) : ById(part).GetValueOrDefault(id);
    }

    private Dictionary<string, PartRel> ById(string part)
    {
        if (!_relsById.TryGetValue(part, out var all))
        {
            _relsById[part] = all = [];
            foreach (var r in RelList(part))
            {
                all.TryAdd(r.Id, r);
            }
        }
        return all;
    }

    public PartRel? RelOfKind(string part, string kind) => Rels(part).FirstOrDefault(r => r.Kind == kind && !r.External);

    public string AddRel(string part, string type, string target, bool external = false)
    {
        part = Clean(part);
        var list = RelList(part);
        // A sheet may have tens of thousands of links. Nearly always the number after the last one is free.
        var known = ById(part);
        var n = list.Count;
        string id;
        do
        {
            id = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"rId{++n}");
        }
        while (known.ContainsKey(id));
        list.Add(known[id] = new PartRel(id, type, external || target.StartsWith('#') ? target : Clean(target), external));
        _changedRels.Add(part);
        return id;
    }

    /// <summary>Gives a part these relationships instead of those it has, with the ids they come with.</summary>
    public void SetRels(string part, IEnumerable<PartRel> rels)
    {
        part = Clean(part);
        _rels[part] = [.. rels];
        _relsById.Remove(part);
        _changedRels.Add(part);
    }

    public void RemoveRel(string part, string id)
    {
        part = Clean(part);
        if (RelList(part).RemoveAll(r => r.Id == id) > 0)
        {
            _relsById.Remove(part);
            _changedRels.Add(part);
        }
    }

    public string? MainPart => RelOfKind("", "officeDocument")?.Target;

    /// <summary>The full name of a target that is written relative to a folder.</summary>
    public static string Resolve(string folder, string target)
    {
        var hash = target.IndexOf('#');
        var path = hash >= 0 ? target[..hash] : target;
        var parts = path.StartsWith('/') ? [] : new List<string>(folder.Split('/', StringSplitOptions.RemoveEmptyEntries));
        foreach (var piece in path.Split('/'))
        {
            if (piece == "..")
            {
                if (parts.Count > 0)
                {
                    parts.RemoveAt(parts.Count - 1);
                }
            }
            else if (piece is not "" and not ".")
            {
                parts.Add(Uri.UnescapeDataString(piece));
            }
        }
        return string.Join('/', parts);
    }

    /// <summary>A copy that can be changed without changing this one (the bytes of the parts are shared).</summary>
    public OoxmlPackage Clone()
    {
        var c = new OoxmlPackage { _typesChanged = _typesChanged };
        c._order.AddRange(_order);
        foreach (var (k, v) in _parts) { c._parts[k] = v; }
        foreach (var (k, v) in _rels) { c._rels[k] = [.. v]; }
        foreach (var (k, v) in _defaults) { c._defaults[k] = v; }
        foreach (var (k, v) in _overrides) { c._overrides[k] = v; }
        foreach (var (k, v) in _zipNames) { c._zipNames[k] = v; }
        c._changedRels.UnionWith(_changedRels);
        return c;
    }

    /// <param name="stop">Breaks it off; for copies that are made on the side.</param>
    public byte[] ToBytes(CancellationToken stop = default)
    {
        foreach (var part in _changedRels)
        {
            var list = _rels[part];
            var xml = new XElement(RelNs + "Relationships", list.Select(r => new XElement(RelNs + "Relationship",
                new XAttribute("Id", r.Id), new XAttribute("Type", r.Type), new XAttribute("Target", r.External || r.IsPlace ? r.Target : "/" + Escape(r.Target)),
                r.External ? new XAttribute("TargetMode", "External") : null)));
            Store(RelsPart(part), new PlainContent(ToBytes(xml)));
        }
        if (_typesChanged)
        {
            Store(TypesPart, new PlainContent(ToBytes(new XElement(TypesNs + "Types",
                _defaults.OrderBy(d => d.Key, StringComparer.Ordinal).Select(d => new XElement(TypesNs + "Default", new XAttribute("Extension", d.Key), new XAttribute("ContentType", d.Value))),
                _overrides.Where(o => Has(o.Key)).Select(o => new XElement(TypesNs + "Override", new XAttribute("PartName", "/" + Escape(o.Key)), new XAttribute("ContentType", o.Value)))))));
        }
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            // The list of types comes first, as Office writes it.
            foreach (var name in _order.OrderBy(n => n == TypesPart ? 0 : n == "_rels/.rels" ? 1 : _parts[n] is MadeContent { IsLast: true } ? 3 : 2))
            {
                var content = _parts[name];
                var entry = zip.CreateEntry(_zipNames.GetValueOrDefault(name, name), content.Length is null or > 1 << 20 ? CompressionLevel.Fastest : CompressionLevel.Optimal);
                entry.LastWriteTime = new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);
                using var s = entry.Open();
                content.WriteTo(s, stop);
            }
        }
        return ms.ToArray();
    }

    private static string Escape(string part) => string.Join('/', part.Split('/').Select(Uri.EscapeDataString)).Replace("%5BContent_Types%5D", "[Content_Types]");
}
