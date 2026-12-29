// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using Matrix.Common.Files;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formulas;
using XText = Matrix.Sheets.Files.XText;

namespace Matrix.Sheets.Model;

/// <summary>Something formulas ask of another workbook: cells of one of its sheets (or of all from one to another), or what one of its names stands for.</summary>
/// <param name="Sheet">The name of the sheet; with a name it is the one the name belongs to, or empty.</param>
/// <param name="Last">The last one of several sheets; null for one alone.</param>
/// <param name="Area">The cells; null when it is a name.</param>
/// <param name="Name">The name, or a part of a table ("Table1[Price]"); null when it is cells.</param>
public sealed record OtherWish(string Sheet, string? Last, Area? Area, string? Name = null);

/// <summary>
/// Another workbook that formulas of this one read. The file holds the values it had when they were read last, and with those the formulas are worked out: nothing here knows how to
/// open a file, and nothing here ever does.
/// </summary>
public sealed class OtherBook
{
    /// <summary>More sheets than this no list of a file has.</summary>
    private const int MostSheets = 20_000;

    /// <summary>So many cells of others are kept at the most.</summary>
    internal const int MostCells = 2_000_000;

    /// <summary>A file says in two or three ways where another one is.</summary>
    private const int MostAddresses = 8;

    /// <summary>So many cells are looked at one by one to see whether the file has all of them.</summary>
    private const int MostCounted = 2000;

    private readonly Workbook _store;
    private readonly List<string> _sheets = [];
    private readonly Dictionary<string, int> _places = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<int, Sheet> _cells = [];
    private readonly List<(string Name, int? Sheet, Node? Tree)> _names = [];
    private ILookup<string, (string Name, int? Sheet, Node? Tree)>? _byName;

    /// <summary>What was asked for when it was read last, from one sheet to another; those of more than one cell once more in a list.</summary>
    private readonly HashSet<Span> _covered = [];
    private readonly List<Span> _wide = [];

    /// <summary>Sheets of which the file itself says that they were not there any more when it was read.</summary>
    private readonly HashSet<int> _doubtful = [];

    /// <summary>There were more cells than are kept.</summary>
    private bool _isCut;

    /// <summary>Hidden rows (without a column) and cells that are sums of others themselves; both count in another way for SUBTOTAL. Only known of a workbook that has just been read.</summary>
    private readonly Dictionary<int, HashSet<(int Row, int Col)>> _uneven = [];

    /// <summary>Areas SUBTOTAL has given the right result for.</summary>
    private readonly HashSet<Span> _even = [];

    /// <summary>Tables of the other workbook have no place in the file: where they were is only known until it is closed.</summary>
    private readonly Dictionary<string, (int Sheet, Area Area)> _tables = new(StringComparer.OrdinalIgnoreCase);

    internal OtherBook(OoxmlPackage package, string part, CultureInfo culture)
    {
        Part = part;
        _store = new Workbook(culture);
        try
        {
            using var reader = package.Reader(part);
            if (reader is not null)
            {
                Read(reader, package.Rels(part));
            }
        }
        catch (Exception e) when (e is XmlException or FileOpenException)
        {
            // Damaged: then only the last results are there, as if it held nothing.
            _cells.Clear();
            IsDamaged = true;
        }
    }

    /// <summary>Cells of one sheet, or of all from one to another.</summary>
    internal readonly record struct Span(int First, int Last, Area Area);

    internal string Part { get; }

    /// <summary>It is a workbook; otherwise something another program is asked for while it runs, which is never done here.</summary>
    public bool IsBook { get; private set; }

    /// <summary>What the file has kept of it cannot be read.</summary>
    public bool IsDamaged { get; private set; }

    /// <summary>It has been read since this workbook was opened: then it is certain what was asked for, and what was empty.</summary>
    internal bool IsFresh { get; set; }

    /// <summary>While the formulas of a file are tried out: whatever they ask for is taken for what the file has kept, all of it.</summary>
    internal bool IsTried { get; set; }

    /// <summary>Where it is, as the file says it, the one that counts first. Nothing has been looked for.</summary>
    public IReadOnlyList<string> Addresses { get; private set; } = [];

    /// <summary>What it is called.</summary>
    public string Name => Addresses.Count == 0 ? "" : NameOf(Addresses[0]);

    public IReadOnlyList<string> SheetNames => _sheets;

    /// <summary>The names in it that are known.</summary>
    internal IReadOnlyList<(string Name, int? Sheet, Node? Tree)> Names => _names;

    /// <summary>The end of an address: the name of the file.</summary>
    public static string NameOf(string address)
    {
        var plain = Plain(address);
        return plain[(plain.LastIndexOfAny(['/', '\\', ':']) + 1)..];
    }

    /// <summary>An address without the signs that stand for others ("%20").</summary>
    public static string Plain(string address) => address.Contains('%') ? Uri.UnescapeDataString(address) : address;

    // ---- Out of the file ----

    private void Read(XmlReader reader, IReadOnlyList<PartRel> rels)
    {
        var first = new List<string>();
        Sheet? sheet = null;
        int row = -1, col = -1, count = 0, passed = 0;
        string? type = null;
        void Address(string? id)
        {
            if (id is not null && first.Count < MostAddresses && rels.FirstOrDefault(r => r.Id == id) is { External: true, Target.Length: > 0 } rel && !first.Contains(rel.Target))
            {
                first.Add(rel.Target);
            }
        }
        while (reader.Read())
        {
            if ((++passed & 1023) == 0)
            {
                WorkGuard.Tick();
            }
            if (reader.NodeType != XmlNodeType.Element)
            {
                continue;
            }
            switch (reader.LocalName)
            {
                case "externalBook":
                    IsBook = true;
                    Address(reader.GetAttribute("id", Sheet.RelNs.NamespaceName));
                    break;
                case "absoluteUrl" or "relativeUrl":
                    Address(reader.GetAttribute("id", Sheet.RelNs.NamespaceName));
                    break;
                case "sheetName" when _sheets.Count < MostSheets:
                    var called = XText.Decode(reader.GetAttribute("val") ?? "");
                    _places.TryAdd(called, _sheets.Count);
                    _sheets.Add(called);
                    break;
                case "definedName" when reader.GetAttribute("name") is { Length: > 0 } name && _names.Count < MostSheets:
                    var text = (reader.GetAttribute("refersTo") ?? "").TrimStart('=');
                    Parser.TryParse(text, FormulaSyntax.InFile, 0, 0, out var tree);
                    _names.Add((XText.Decode(name), int.TryParse(reader.GetAttribute("sheetId"), NumberStyles.None, CultureInfo.InvariantCulture, out var of) ? of : null, tree is AreaNode { Sheet: { Book: null, Last: null } } or NumberNode or TextNode or BoolNode ? tree : null));
                    break;
                case "sheetData":
                    sheet = int.TryParse(reader.GetAttribute("sheetId"), NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number < _sheets.Count && !_cells.ContainsKey(number) ? _cells[number] = new Sheet(_store, _sheets[number]) : null;
                    if (sheet is not null && reader.GetAttribute("refreshError") is "1" or "true")
                    {
                        _doubtful.Add(number);
                    }
                    row = col = -1;
                    break;
                case "row":
                    row = int.TryParse(reader.GetAttribute("r"), NumberStyles.None, CultureInfo.InvariantCulture, out var r) && r <= A1.MaxRows ? r - 1 : row + 1;
                    col = -1;
                    break;
                case "cell":
                    (row, col) = A1.TryCell(reader.GetAttribute("r"), out var at, out var column) ? (at, column) : (row, col + 1);
                    type = reader.GetAttribute("t");
                    if (type == "str" && reader.IsEmptyElement)
                    {
                        Put(CellValue.EmptyText);
                    }
                    break;
                case "v":
                    if (reader.IsEmptyElement)
                    {
                        Put(type == "str" ? CellValue.EmptyText : CellValue.Empty);
                        break;
                    }
                    var value = Text(reader);
                    Put(type switch
                    {
                        "str" or "inlineStr" => XText.Decode(value),
                        "b" => value.Trim() is "1" or "true",
                        "e" => Errors.TryParse(value.Trim(), out var error) ? error : ErrorCode.Value,
                        _ => double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && double.IsFinite(n) ? n : CellValue.Empty,
                    });
                    break;
            }
        }
        Addresses = first;

        void Put(CellValue v)
        {
            if (sheet is null || row is < 0 or >= A1.MaxRows || col is < 0 or >= A1.MaxCols || v.IsEmpty)
            {
                return;
            }
            if (++count > MostCells)
            {
                _isCut = true;
                return;
            }
            sheet.Cells.Set(row, col, new Cell(v, null, 0));
        }

        static string Text(XmlReader reader)
        {
            // What stands in the element, without going on to the next one.
            var text = "";
            var depth = reader.Depth;
            while (reader.Read() && !(reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth))
            {
                if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.SignificantWhitespace or XmlNodeType.Whitespace)
                {
                    text += reader.Value;
                }
            }
            return text;
        }
    }

    // ---- What is known of its cells ----

    /// <summary>The place of a sheet in the list; -1 when there is none of that name.</summary>
    internal int PlaceOf(string sheet) => _places.GetValueOrDefault(sheet, -1);

    /// <summary>The cells of a sheet as they were read last; null when nothing is known of it.</summary>
    internal Sheet? StoreOf(int sheet) => _cells.GetValueOrDefault(sheet);

    /// <summary>These cells have been asked for: what is not among those that are kept was empty.</summary>
    internal void Cover(int sheet, Area area) => Cover(new Span(sheet, sheet, area));

    private void Cover(Span span)
    {
        if (_covered.Add(span) && (span.First != span.Last || !span.Area.IsSingle))
        {
            _wide.Add(span);
        }
    }

    /// <summary>The same for what a formula of a file asks for, which the program that has written it has kept: but for what the file itself says is not so.</summary>
    internal void Cover(OtherWish wish)
    {
        if (!_isCut && SpanOf(wish) is { } span && !_doubtful.Any(d => d >= span.First && d <= span.Last))
        {
            Cover(span);
        }
    }

    /// <summary>The same for a formula that would have been wrong, had there been hidden rows or sums among these cells.</summary>
    internal void Even(OtherWish wish)
    {
        if (SpanOf(wish) is { } span)
        {
            _even.Add(span);
        }
    }

    internal void NoteUneven(int sheet, int row, int col = -1) => (_uneven.TryGetValue(sheet, out var all) ? all : _uneven[sheet] = []).Add((row, col));

    /// <summary>None of the rows is hidden, and none of the cells is a sum of others: SUBTOTAL is a sum like any other then. False when nobody knows.</summary>
    internal bool IsEven(Sheet store, Area area)
    {
        if (store.Book != _store || _cells.FirstOrDefault(c => c.Value == store) is not { Value: not null } its)
        {
            return false;
        }
        return IsTried || !IsFresh && _even.Any(e => e.First <= its.Key && e.Last >= its.Key && e.Area.Contains(area))
            || IsFresh && !(_uneven.GetValueOrDefault(its.Key)?.Any(u => u.Row >= area.Row1 && u.Row <= area.Row2 && (u.Col < 0 || u.Col >= area.Col1 && u.Col <= area.Col2)) ?? false);
    }

    /// <summary>What has been asked for of one sheet.</summary>
    internal IEnumerable<Area> CoveredOn(int sheet) => _covered.Where(c => c.First <= sheet && c.Last >= sheet).Select(c => c.Area);

    internal void NoteTable(string text, int sheet, Area area) => _tables[text] = (sheet, area);

    /// <summary>These cells of one of its sheets are known, the empty ones among them as well.</summary>
    internal bool Knows(Sheet store, Area area) => store.Book == _store && _cells.FirstOrDefault(c => c.Value == store) is { Value: not null } its && IsKnown(new Span(its.Key, its.Key, area));

    private bool IsKnown(Span span)
    {
        if (_covered.Contains(span) || IsTried && !_isCut && !_doubtful.Any(d => d >= span.First && d <= span.Last))
        {
            return true;
        }
        for (var i = span.First; i <= span.Last; i++)
        {
            WorkGuard.Tick();
            if (!_covered.Contains(new Span(i, i, span.Area)) && !_wide.Exists(w => w.First <= i && w.Last >= i && w.Area.Contains(span.Area)) && !HasAll(i, span.Area))
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>Something stands in each of these cells: then nobody has to know whether an empty one was asked for.</summary>
    private bool HasAll(int sheet, Area area) => area.Count <= MostCounted && _cells.TryGetValue(sheet, out var store) && store.Cells.In(area).Count(c => !c.Cell.IsBlank) == area.Count;

    /// <summary>The sheets and cells a wish means; null when one of them is not known.</summary>
    private Span? SpanOf(OtherWish wish)
    {
        if (wish.Area is not { } area)
        {
            return _tables.TryGetValue(wish.Name ?? "", out var table) ? new Span(table.Sheet, table.Sheet, table.Area)
                : Meant(wish) is AreaNode { Sheet: { } on } a && a.At(0, 0) is { } its && PlaceOf(on.Name) is >= 0 and var there ? new Span(there, there, its) : null;
        }
        int first = PlaceOf(wish.Sheet), last = wish.Last is null ? first : PlaceOf(wish.Last);
        return first < 0 || last < 0 ? null : new Span(Math.Min(first, last), Math.Max(first, last), area);
    }

    private Node? Meant(OtherWish wish)
    {
        var home = wish.Sheet.Length > 0 ? PlaceOf(wish.Sheet) : -1;
        _byName ??= _names.ToLookup(n => n.Name, StringComparer.OrdinalIgnoreCase);
        return _byName[wish.Name ?? ""].Where(n => n.Sheet is null || n.Sheet == home).OrderBy(n => n.Sheet is null).FirstOrDefault().Tree;
    }

    /// <summary>What is asked for, as it was read last; null when that is not known. Then only the last result of the formula is.</summary>
    internal Val? Answer(OtherWish wish)
    {
        if (!IsBook)
        {
            return null;
        }
        if (wish.Area is null && !_tables.ContainsKey(wish.Name ?? "") && Meant(wish) is { } plain and not AreaNode)
        {
            return plain switch { NumberNode n => n.Value, TextNode t => t.Value, BoolNode b => b.Value, _ => null };
        }
        if (SpanOf(wish) is not { } span)
        {
            return null;
        }
        for (var i = span.First; i <= span.Last; i++)
        {
            if (!_cells.ContainsKey(i))
            {
                return null;
            }
        }
        return IsKnown(span) ? new RefVal([.. Enumerable.Range(span.First, span.Last - span.First + 1).Select(i => (_cells[i], span.Area))]) : (Val?)null;
    }
}

/// <summary>The other workbooks of a file, by the numbers they have in its formulas: [1], [2]…</summary>
public sealed class OtherBooks
{
    private readonly Dictionary<string, OtherBook?> _byName = new(StringComparer.OrdinalIgnoreCase);

    internal OtherBooks(OoxmlPackage? package, XElement? xml, CultureInfo culture, Dictionary<object, OtherBook> known)
    {
        (Package, Xml) = (package, xml);
        var all = new List<OtherBook?>();
        if (package?.MainPart is { } main && xml is not null)
        {
            foreach (var e in (xml.Element(xml.Name.Namespace + "externalReferences")?.Elements() ?? []).Take(10_000))
            {
                if (package.Rel(main, (string?)e.Attribute(Sheet.RelNs + "id")) is not { External: false, Kind: "externalLink" } rel || package.Identity(rel.Target) is not { } identity)
                {
                    all.Add(null);
                    continue;
                }
                if (!known.TryGetValue(identity, out var book))
                {
                    known[identity] = book = new OtherBook(package, rel.Target, culture);
                }
                all.Add(book);
            }
        }
        All = all;
        foreach (var book in all.OfType<OtherBook>().Where(b => b.IsBook))
        {
            // Two of the same name cannot be told apart by it.
            _byName[book.Name] = _byName.ContainsKey(book.Name) ? null : book;
        }
    }

    internal OoxmlPackage? Package { get; }

    internal XElement? Xml { get; }

    /// <summary>In the order of their numbers; null where the file names one it does not have.</summary>
    public IReadOnlyList<OtherBook?> All { get; }

    public bool IsEmpty => All.Count == 0;

    /// <summary>The one a formula names; null when there is none.</summary>
    internal OtherBook? Of(string mark) => mark.Length > 2 && mark[0] == '[' && mark[^1] == ']' && int.TryParse(mark.AsSpan(1, mark.Length - 2), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n >= 1 && n <= All.Count ? All[n - 1] : null;

    // ---- What they are called where people read and write formulas ----

    /// <summary>"[1]" for people: "[Prices.xlsx]". What would not be understood again stays as it is.</summary>
    internal string Shown(string mark) => Of(mark) is { IsBook: true, Name: { Length: > 0 } name } book && name.IndexOfAny(['[', ']', '\'', '*', '?', '"', '<', '>', '|']) < 0 && !name.Any(char.IsControl) && !name.All(char.IsAsciiDigit) && _byName.GetValueOrDefault(name) == book ? "[" + name + "]" : mark;

    /// <summary>"[Prices.xlsx]" or "C:\Home\[Prices.xlsx]" as formulas have it; null when no formula has asked for that one so far.</summary>
    internal string? Meant(string typed)
    {
        if (Of(typed) is not null)
        {
            return typed;
        }
        var open = typed.IndexOf('[');
        return open < 0 || !typed.EndsWith(']') || _byName.GetValueOrDefault(typed[(open + 1)..^1]) is not { } book || open > 0 && !IsIn(book, typed[..open]) ? null : $"[{All.ToList().IndexOf(book) + 1}]";
    }

    /// <summary>A folder somebody has typed in front of the name has to be the right one.</summary>
    private static bool IsIn(OtherBook book, string folder)
    {
        static string Flat(string s) => s.Replace('/', '\\').TrimEnd('\\');
        return book.Addresses.Any(a => Flat(OtherBook.Plain(a)).EndsWith(Flat(folder) + "\\" + book.Name, StringComparison.OrdinalIgnoreCase));
    }
}
