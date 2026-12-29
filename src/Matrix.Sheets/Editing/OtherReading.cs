// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Charts;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;
using XText = Matrix.Sheets.Files.XText;

namespace Matrix.Sheets.Editing;

/// <summary>
/// What the formulas of one workbook ask of another one, taken out of it: values, and nothing else. The other workbook has been read already by somebody else; it is only looked at here, and
/// whatever it holds besides (macros, links, pictures) stays where it is.
/// </summary>
public sealed class OtherReading
{
    /// <summary>One can go through so many cells before it takes too long.</summary>
    private const long MostLooked = 60_000_000;

    private readonly List<string> _sheets = [];
    private readonly SortedDictionary<int, Dictionary<long, CellValue>> _cells = [];
    private readonly Dictionary<int, HashSet<Area>> _asked = [];
    private readonly List<(string Name, int? Sheet, string Text)> _names = [];
    private readonly List<(string Text, int Sheet, Area Area)> _tables = [];
    private readonly HashSet<int> _old = [];

    /// <summary>Hidden rows, and cells that are sums of others themselves.</summary>
    private readonly HashSet<(int Sheet, int Row, int Col)> _uneven = [];

    private OtherReading()
    {
    }

    /// <summary>The sheets formulas ask for that the other workbook has no longer: their old values stay.</summary>
    public IReadOnlyList<string> Missing { get; private set; } = [];

    /// <summary>It counts its days from another year: they come over four years away from where they were (in Excel as well).</summary>
    public bool HasOtherDays { get; private init; }

    /// <summary>So many cells were taken over.</summary>
    public int Count => _cells.Where(s => !_old.Contains(s.Key)).Sum(s => s.Value.Count);

    /// <summary>What formulas ask of another workbook, each thing once.</summary>
    public static IReadOnlyList<OtherWish> WishesFor(Workbook book, OtherBook other)
    {
        var all = new HashSet<OtherWish>();
        void Add(string mark, OtherWish wish)
        {
            if (book.Others.Of(mark) == other)
            {
                all.Add(wish);
            }
        }
        foreach (var f in book.Calculator.Outside)
        {
            book.Calculator.WishesOf(f, Add);
        }
        foreach (var n in book.Names.Where(n => n.Tree is not null))
        {
            book.Calculator.Wishes(n.Tree!, n.Scope, 0, 0, Add);
        }
        foreach (var (tree, sheet) in OfCharts(book))
        {
            book.Calculator.Wishes(tree, sheet, 0, 0, Add);
        }
        return [.. all];
    }

    /// <summary>What charts read directly out of other workbooks, the small ones in cells included.</summary>
    private static IEnumerable<(Node Tree, Sheet Sheet)> OfCharts(Workbook book)
    {
        foreach (var sheet in book.Sheets)
        {
            var texts = sheet.Sparks.All.SelectMany(s => new[] { s.Source, s.Group.Dates });
            if (book.Package is { } package && sheet.Part is { } part && package.Has(part))
            {
                texts = texts.Concat(package.Rels(part).Where(r => r is { Kind: "drawing", External: false }).SelectMany(d => package.Rels(d.Target)).Where(r => r is { Kind: "chart", External: false })
                    .SelectMany(c => Chart.Space(package, c.Target)?.Descendants().Where(e => e.Name.LocalName == "f").Select(e => e.Value) ?? []));
            }
            foreach (var text in texts.Where(t => t.Contains('[')).Distinct())
            {
                WorkGuard.Tick();
                if (Parser.TryParse(text.Trim().Replace("[0]!", "", StringComparison.Ordinal), FormulaSyntax.InFile, 0, 0, out var tree))
                {
                    yield return (tree!, sheet);
                }
            }
        }
    }

    /// <summary>How many formulas read each of them, and whether charts do. Formulas nobody is to see are not counted.</summary>
    public static IReadOnlyDictionary<OtherBook, (int Formulas, bool HasCharts)> UsersIn(Workbook book)
    {
        var all = new Dictionary<OtherBook, (int Formulas, bool HasCharts)>();
        var own = new HashSet<OtherBook>();
        void Add(string mark, OtherWish _)
        {
            if (book.Others.Of(mark) is { } other)
            {
                own.Add(other);
            }
        }
        foreach (var f in book.Calculator.Outside.Where(f => !Editor.IsHidden(f)))
        {
            own.Clear();
            book.Calculator.WishesOf(f, Add);
            foreach (var other in own)
            {
                all[other] = (all.GetValueOrDefault(other).Formulas + 1, false);
            }
        }
        own.Clear();
        foreach (var (tree, sheet) in OfCharts(book))
        {
            book.Calculator.Wishes(tree, sheet, 0, 0, Add);
        }
        foreach (var other in own)
        {
            all[other] = (all.GetValueOrDefault(other).Formulas, true);
        }
        return all;
    }

    /// <summary>Takes the values out of the other workbook.</summary>
    /// <param name="from">It, as it was read.</param>
    /// <param name="old">What is known of it so far.</param>
    /// <param name="wishes">What is asked for.</param>
    /// <param name="days">The workbook that asks counts its days from 1904.</param>
    /// <exception cref="EditRefusedException">It would be too much.</exception>
    public static OtherReading Take(Workbook from, OtherBook old, IReadOnlyList<OtherWish> wishes, bool days = false)
    {
        var taken = new OtherReading { HasOtherDays = from.Date1904 != days };
        taken._sheets.AddRange(from.Sheets.Select(s => s.Name));
        var places = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < taken._sheets.Count; i++)
        {
            places.TryAdd(taken._sheets[i], i);
        }
        var missing = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        void Ask(int sheet, Area area) => (taken._asked.TryGetValue(sheet, out var known) ? known : taken._asked[sheet] = []).Add(area);
        foreach (var wish in wishes)
        {
            if (wish.Name is { } name)
            {
                taken.TakeName(from, old, wish.Sheet.Length > 0 ? from.FindSheet(wish.Sheet) : null, name, Ask);
                continue;
            }
            int first = places.GetValueOrDefault(wish.Sheet, -1), last = wish.Last is null ? first : places.GetValueOrDefault(wish.Last, -1);
            if (first < 0 || last < 0)
            {
                missing.UnionWith(((string?[])[first < 0 ? wish.Sheet : null, last < 0 ? wish.Last : null]).OfType<string>());
                continue;
            }
            for (var i = Math.Min(first, last); i <= Math.Max(first, last); i++)
            {
                WorkGuard.Tick();
                Ask(i, wish.Area!.Value);
            }
        }
        taken.Missing = [.. missing];
        long looked = 0;
        var kept = 0;
        foreach (var (at, areas) in taken._asked)
        {
            var sheet = from.Sheets[at];
            var cells = taken._cells[at] = [];
            foreach (var area in sheet.IsWorksheet ? areas : [])
            {
                WorkGuard.Tick();
                foreach (var (row, col, value) in from.Calculator.ValuesIn(sheet, Eval.Trim(sheet, area)))
                {
                    if (cells.TryAdd(Sheet.Key(row, col), value))
                    {
                        kept++;
                        if (sheet.Cells.Props(row).Hidden)
                        {
                            taken._uneven.Add((at, row, -1));
                        }
                        if (sheet.Cells.Get(row, col)?.Formula?.Tree is CallNode { Name: "SUBTOTAL" or "AGGREGATE" })
                        {
                            taken._uneven.Add((at, row, col));
                        }
                    }
                    if (++looked > MostLooked || kept > OtherBook.MostCells)
                    {
                        throw new EditRefusedException("refused.othersTooMany");
                    }
                }
            }
        }
        for (var i = 0; i < taken._sheets.Count; i++)
        {
            // Other programs give their sheets names Excel would not have. Those nobody asks for only have to be counted.
            if (!taken._asked.ContainsKey(i) && Editor.SheetNameProblem(from, taken._sheets[i], from.Sheets[i]) is not null)
            {
                var called = $"Sheet {i + 1}";
                while (!places.TryAdd(called, i))
                {
                    called += "_";
                }
                taken._sheets[i] = called;
            }
        }
        foreach (var name in missing.Where(n => old.PlaceOf(n) >= 0))
        {
            // What was known of a sheet that is gone stays known: its formulas keep their last results.
            var (was, at) = (old.PlaceOf(name), taken._sheets.Count);
            taken._sheets.Add(name);
            if (old.StoreOf(was) is { } store)
            {
                taken._old.Add(at);
                taken._cells[at] = store.Cells.In(Area.Whole).ToDictionary(c => Sheet.Key(c.Row, c.Col), c => c.Cell.Constant);
                taken._asked[at] = [.. old.CoveredOn(was)];
            }
        }
        return taken;
    }

    /// <summary>Asked for in two ways ([1]!Key and [1]Prices!KEY) it is one name all the same.</summary>
    private void Name(string name, int? sheet, string text)
    {
        if (!_names.Exists(n => n.Sheet == sheet && string.Equals(n.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            _names.Add((name, sheet, text));
        }
    }

    private void TakeName(Workbook from, OtherBook old, Sheet? home, string name, Action<int, Area> ask)
    {
        int? on = home is null ? null : from.Sheets.IndexOf(home);
        if (from.FindName(name, home) is { Tree: { } tree } found)
        {
            // Relative places in names mean something else in every cell; that is for the program that has made them.
            if (tree is AreaNode { Sheet: { Book: null, Last: null } spec, Row1.Abs: true, Col1.Abs: true, Row2.Abs: true, Col2.Abs: true } a && from.FindSheet(spec.Name) is { } sheet && a.At(0, 0) is { } area)
            {
                ask(from.Sheets.IndexOf(sheet), area);
                Name(name, found.Scope is null ? null : on, "=" + Printer.Print(tree, FormulaSyntax.InFile, 0, 0));
            }
            else if (tree is NumberNode or TextNode or BoolNode)
            {
                Name(name, found.Scope is null ? null : on, "=" + Printer.Print(tree, FormulaSyntax.InFile, 0, 0));
            }
            return;
        }
        if (Parser.TryParse(name, FormulaSyntax.InFile, 0, 0, out var part) && part is TableNode { Table.Length: > 0 } or NameNode { Sheet: null } && (part is TableNode t ? from.Resolve(t, from.Sheets[0], -1, -1) : from.FindTable(name) is { } whole ? new RefVal(whole.Sheet, whole.DataArea) : null) is { IsSimple: true } r)
        {
            ask(from.Sheets.IndexOf(r.Sheet), r.Area);
            _tables.Add((name, from.Sheets.IndexOf(r.Sheet), r.Area));
        }
        else if (old.Names.FirstOrDefault(n => string.Equals(n.Name, name, StringComparison.OrdinalIgnoreCase)) is { Tree: { } was } before)
        {
            Name(name, null, "=" + Printer.Print(was, FormulaSyntax.InFile, 0, 0));
        }
    }

    // ---- Into the file ----

    /// <summary>The part of the file that tells of the other workbook, with the new values.</summary>
    /// <param name="root">The one there is.</param>
    /// <param name="id">The relationship that says where it is, when that is another one now; then nothing else says it.</param>
    internal byte[] ToPart(XElement root, string? id)
    {
        using var file = new MemoryStream();
        using (var w = XmlWriter.Create(file, new XmlWriterSettings { Encoding = new System.Text.UTF8Encoding(false), NewLineHandling = NewLineHandling.Entitize }))
        {
            var n = root.Name.Namespace.NamespaceName;
            void Open(XElement e)
            {
                w.WriteStartElement(e.GetPrefixOfNamespace(e.Name.Namespace) is { Length: > 0 } prefix ? prefix : "", e.Name.LocalName, e.Name.NamespaceName);
                foreach (var a in e.Attributes())
                {
                    if (a.IsNamespaceDeclaration)
                    {
                        w.WriteAttributeString(a.Name.LocalName == "xmlns" ? "" : "xmlns", a.Name.LocalName, "http://www.w3.org/2000/xmlns/", a.Value);
                    }
                    else
                    {
                        w.WriteAttributeString(e.GetPrefixOfNamespace(a.Name.Namespace) ?? "", a.Name.LocalName, a.Name.NamespaceName, id is not null && a.Name == Sheet.RelNs + "id" ? id : OoxmlPackage.Proper(a.Value));
                    }
                }
            }
            w.WriteStartDocument(standalone: true);
            Open(root);
            var book = root.Elements().First(e => e.Name.LocalName == "externalBook");
            Open(book);
            // Where else the file says it is; anything unknown would be repeated into a file that is ours now.
            foreach (var other in book.Elements().Where(e => id is null && e.Name.LocalName == "alternateUrls" && e.Name.Namespace != root.Name.Namespace && e.Descendants().All(d => d.Name.Namespace == e.Name.Namespace && !d.HasElements)
                && string.Join(' ', e.Elements().Select(d => d.Name.LocalName)) is "absoluteUrl relativeUrl" or "absoluteUrl" or "relativeUrl").Take(1))
            {
                other.WriteTo(w);
            }
            w.WriteStartElement("sheetNames", n);
            foreach (var s in _sheets)
            {
                w.WriteStartElement("sheetName", n);
                w.WriteAttributeString("val", XText.Encode(s));
                w.WriteEndElement();
            }
            w.WriteEndElement();
            if (_names.Count > 0)
            {
                w.WriteStartElement("definedNames", n);
                foreach (var (name, sheet, text) in _names)
                {
                    w.WriteStartElement("definedName", n);
                    w.WriteAttributeString("name", XText.Encode(name));
                    w.WriteAttributeString("refersTo", OoxmlPackage.Proper(text));
                    if (sheet is { } of)
                    {
                        w.WriteAttributeString("sheetId", of.ToString(CultureInfo.InvariantCulture));
                    }
                    w.WriteEndElement();
                }
                w.WriteEndElement();
            }
            if (_cells.Count > 0)
            {
                w.WriteStartElement("sheetDataSet", n);
                foreach (var (sheet, cells) in _cells)
                {
                    WriteSheet(w, n, sheet, cells);
                }
                w.WriteEndElement();
            }
            w.WriteEndDocument();
        }
        return file.ToArray();
    }

    private void WriteSheet(XmlWriter w, string n, int sheet, Dictionary<long, CellValue> cells)
    {
        w.WriteStartElement("sheetData", n);
        w.WriteAttributeString("sheetId", sheet.ToString(CultureInfo.InvariantCulture));
        if (_old.Contains(sheet))
        {
            w.WriteAttributeString("refreshError", "1");
        }
        var last = -1L;
        foreach (var key in cells.Keys.Order())
        {
            WorkGuard.Tick();
            var (row, col) = (key >> 14, (int)(key & 16383));
            if (row != last)
            {
                if (last >= 0)
                {
                    w.WriteEndElement();
                }
                last = row;
                w.WriteStartElement("row", n);
                w.WriteAttributeString("r", (row + 1).ToString(CultureInfo.InvariantCulture));
            }
            (string? type, var text) = cells[key] switch
            {
                { IsText: true } v => ("str", XText.Encode(v.Text)),
                { IsBool: true } v => ("b", v.Bool ? "1" : "0"),
                { IsError: true, Error: ErrorCode.Circular } => ((string?)null, "0"),
                { IsError: true, Error: <= ErrorCode.GettingData } v => ("e", Errors.Name(v.Error)),
                { IsError: true } => ("e", "#VALUE!"),
                var v => (null, v.Number.ToString("R", CultureInfo.InvariantCulture)),
            };
            w.WriteStartElement("cell", n);
            w.WriteAttributeString("r", A1.Cell((int)row, col));
            if (type is not null)
            {
                w.WriteAttributeString("t", type);
            }
            w.WriteElementString("v", n, text);
            w.WriteEndElement();
        }
        if (last >= 0)
        {
            w.WriteEndElement();
        }
        w.WriteEndElement();
    }

    /// <summary>What was asked for, and the places of tables, which the file has no words for.</summary>
    internal void Tell(OtherBook now)
    {
        now.IsFresh = true;
        foreach (var (sheet, areas) in _asked)
        {
            foreach (var a in areas)
            {
                now.Cover(sheet, a);
            }
        }
        foreach (var (text, sheet, area) in _tables)
        {
            now.NoteTable(text, sheet, area);
        }
        foreach (var (sheet, row, col) in _uneven)
        {
            now.NoteUneven(sheet, row, col);
        }
    }
}
