// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Matrix.Common.Files;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Files.Old;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;
using static Matrix.Sheets.Files.Binary.Make;

namespace Matrix.Sheets.Files.Foreign;

/// <summary>A text of a cell or a note; the runs say from which letter on it looks different (a null look is that of the cell).</summary>
internal readonly record struct NewText(string Letters, IReadOnlyList<(int At, NewFont? Font)>? Runs = null)
{
    public bool IsPlain => Runs is null || Runs.All(r => r.Font is null);

    /// <summary>The element "si", "is" or "text" for it.</summary>
    public XElement Xml(string name)
    {
        if (IsPlain || Letters.Length == 0)
        {
            return E(name, T(Letters));
        }
        var parts = new List<XElement>();
        for (var i = -1; i < Runs!.Count; i++)
        {
            var from = i < 0 ? 0 : Math.Min(Runs[i].At, Letters.Length);
            var to = i + 1 < Runs.Count ? Math.Min(Runs[i + 1].At, Letters.Length) : Letters.Length;
            if (to > from)
            {
                parts.Add(E("r", i >= 0 && Runs[i].Font is { } f ? Any(E("rPr", NewLooks.FontParts(f, "rFont"))) : null, T(Letters[from..to])));
            }
        }
        return E(name, parts);
    }

    private static XElement T(string s) => E("t", s.Length > 0 && (char.IsWhiteSpace(s[0]) || char.IsWhiteSpace(s[^1]) || s.Contains('\n')) ? new XAttribute(XNamespace.Xml + "space", "preserve") : null, XText.Encode(s));
}

/// <summary>
/// A workbook that is put together in memory from a file of another program: it becomes the parts of a new workbook, and those are
/// opened like any other. The limits hold for every such file, however much it says it holds in a few letters (a row that is
/// repeated a million times).
/// </summary>
internal sealed class NewBook
{
    /// <summary>More cells no such file may have, and only so many may come from cells that are said to be repeated.</summary>
    public const long MostCells = 20_000_000, MostRepeated = 3_000_000;

    private const long MostLetters = 400_000_000;
    private const int MostSheets = 2000;
    private const string Office = OoxmlPackage.OfficeRel + "/", Types = "application/vnd.openxmlformats-officedocument.spreadsheetml.", Main = "xl/workbook.xml";

    private readonly Dictionary<string, int> _plain = new(StringComparer.Ordinal);
    private readonly List<(string Plain, XElement? Rich)> _texts = [];
    private readonly Dictionary<string, string> _names = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<XElement> _defined = [];
    private readonly HashSet<(string, int)> _definedNames = [];
    private long _cells;
    private long _repeated;
    private long _letters;

    /// <param name="plain">What cells look like that say nothing.</param>
    public NewBook(NewLook plain) => Looks = new NewLooks(plain);

    public OoxmlPackage Package { get; } = XlsxWriter.NewPackage();

    public NewLooks Looks { get; }

    public List<NewSheet> Sheets { get; } = [];

    /// <summary>What is not in the new workbook, as the ends of the keys of its texts ("Old_…").</summary>
    public HashSet<string> Lost { get; } = [];

    public int LostFormulas { get; private set; }

    public bool Date1904 { get; set; }

    public int ActiveSheet { get; set; }

    public bool LocksStructure { get; set; }

    // ---- Limits ----

    public void CountCells(long count, bool repeated)
    {
        _cells += count;
        _repeated += repeated ? count : 0;
        if (_cells > MostCells || _repeated > MostRepeated)
        {
            throw new FileOpenException(OpenProblem.TooLarge, "too many cells");
        }
    }

    public string Room(string text)
    {
        _letters += text.Length;
        return _letters <= MostLetters ? text : throw new FileOpenException(OpenProblem.TooLarge, "too many formulas");
    }

    // ---- Sheets ----

    /// <summary>Says which sheets there are, before any formula that refers to one of them is read.</summary>
    public void Name(IReadOnlyList<string> sheets)
    {
        if (sheets.Count > MostSheets)
        {
            throw new FileOpenException(OpenProblem.TooLarge, "too many sheets");
        }
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var old in sheets)
        {
            var name = new string([.. old.Select(c => @"\/?*[]:".Contains(c) || c < ' ' ? '_' : c)]).Trim('\'');
            name = name.Length is 0 ? "Sheet" + (Sheets.Count + 1).ToString(CultureInfo.InvariantCulture) : Cut(name, 31);
            for (var n = 2; !used.Add(name); n++)
            {
                var end = " (" + n.ToString(CultureInfo.InvariantCulture) + ")";
                name = Cut(name, 31 - end.Length) + end;
            }
            _names.TryAdd(old, name);
            Sheets.Add(new NewSheet(this, name, Sheets.Count));
        }
    }

    /// <summary>Not through the middle of a letter that is made of two.</summary>
    private static string Cut(string text, int length) => text.Length <= length ? text : text[..(char.IsHighSurrogate(text[length - 1]) ? length - 1 : length)];

    /// <summary>What a sheet is called here; null when there is none of that name.</summary>
    public string? NameOf(string sheet) => _names.GetValueOrDefault(sheet);

    // ---- Texts ----

    /// <summary>The number of a text in the common list.</summary>
    public int Text(NewText text)
    {
        var letters = text.Letters.Length > 32_767 ? text.Letters[..32_767] : text.Letters;
        if (!text.IsPlain)
        {
            _texts.Add((letters, (text with { Letters = letters }).Xml("si")));
            return _texts.Count - 1;
        }
        if (!_plain.TryGetValue(letters, out var at))
        {
            _plain[letters] = at = _texts.Count;
            _texts.Add((letters, null));
        }
        return at;
    }

    private void Texts(Stream target)
    {
        using var w = System.Xml.XmlWriter.Create(target, new System.Xml.XmlWriterSettings { Encoding = new UTF8Encoding(false), NewLineHandling = System.Xml.NewLineHandling.Entitize });
        w.WriteStartDocument(true);
        w.WriteStartElement("sst", Sheet.Ns.NamespaceName);
        w.WriteAttributeString("uniqueCount", _texts.Count.ToString(CultureInfo.InvariantCulture));
        foreach (var (plain, rich) in _texts)
        {
            if (rich is not null)
            {
                rich.WriteTo(w);
                continue;
            }
            w.WriteStartElement("si", Sheet.Ns.NamespaceName);
            SharedStrings.WriteText(w, "t", XText.Encode(plain));
            w.WriteEndElement();
        }
        w.WriteEndElement();
    }

    // ---- Formulas ----

    /// <summary>All functions a new Excel knows, also those this program does not.</summary>
    private static readonly HashSet<string> Known = new(OldFunctions.Names, StringComparer.OrdinalIgnoreCase);

    public static bool IsKnown(string function) => FunctionTable.Find(function, false) is not null || Known.Contains(function) || FunctionTable.FileNameOfUnknown(function) != function;

    /// <summary>
    /// The formula as a new file has it; null for one Excel could not read, one that leads to another workbook or to a sheet that is not there,
    /// and one with functions only the other program has. A single one of them would make Excel take the whole file for a damaged one.
    /// </summary>
    /// <param name="text">In the English way, without the "=" sign.</param>
    /// <param name="row">The place it is for.</param>
    /// <param name="col">The place it is for.</param>
    public string? Formula(string? text, int row, int col)
    {
        if (text is not { Length: > 0 and <= 8192 } || !Parser.TryParse(text, FormulaSyntax.InFile, row, col, out var tree) || tree is null)
        {
            return null;
        }
        try
        {
            ExcelRules.Check(tree);
        }
        catch (FormulaException)
        {
            return null;
        }
        // Names LET and LAMBDA introduce are called like functions, too: LET(f, LAMBDA(x, x), f(1)).
        var own = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Rewriter.Any(tree, n =>
        {
            if (n is CallNode { Name: "LET" or "LAMBDA" } c)
            {
                own.UnionWith(c.Args.OfType<NameNode>().Where(a => a.Sheet is null).Select(a => a.Name));
            }
            return false;
        });
        bool IsStrange(SheetSpec? sheet) => sheet is not null && (sheet.Book is not null || !sheet.IsDeleted && (!Has(sheet.Name) || sheet.Last is { } last && !Has(last)));
        var isStrange = Rewriter.Any(tree, n => n switch
        {
            AreaNode a => IsStrange(a.Sheet),
            NameNode x => IsStrange(x.Sheet),
            // The files read here have no tables with a name.
            TableNode => true,
            CallNode { Function: null } c => c.Sheet is not null || !own.Contains(c.Name) && !IsKnown(c.Name),
            _ => false,
        });
        var written = isStrange ? null : Printer.Print(tree, FormulaSyntax.InFile, row, col);
        return written is { Length: <= 8192 } ? Room(written) : null;
    }

    private HashSet<string>? _here;

    private bool Has(string sheet) => (_here ??= new HashSet<string>(Sheets.Select(s => s.Name), StringComparer.OrdinalIgnoreCase)).Contains(sheet);

    public void LoseFormula()
    {
        Lost.Add("formulas");
        LostFormulas++;
    }

    // ---- Names ----

    /// <summary>Defines a name; one that cannot be taken over is counted as lost.</summary>
    /// <param name="name">The name; those Excel has made itself begin with "_xlnm.".</param>
    /// <param name="sheet">The sheet it is for; -1 for all of them.</param>
    /// <param name="formula">What <see cref="Formula"/> has given.</param>
    /// <param name="hidden">It is not to be seen in lists.</param>
    public void Define(string name, int sheet, string? formula, bool hidden = false)
    {
        if (formula is null || !name.StartsWith("_xlnm.", StringComparison.Ordinal) && (name.Length > 255 || !ExcelRules.IsName(name) || !name.All(c => char.IsLetterOrDigit(c) || c is '_' or '.' or '\\' or '?')
            || A1.TryRange(name.ToUpperInvariant(), out _) || name.ToUpperInvariant() is "TRUE" or "FALSE") || _defined.Count >= 60_000)
        {
            Lost.Add("names");
            return;
        }
        if (_definedNames.Add((name.ToUpperInvariant(), sheet)))
        {
            _defined.Add(E("definedName", new XAttribute("name", name), sheet >= 0 ? new XAttribute("localSheetId", sheet) : null, On("hidden", hidden), formula));
        }
    }

    // ---- About the file ----

    /// <summary>What the file says about itself; its author stays with it, as when Excel opens it.</summary>
    public void About(string? title, string? subject, string? author, string? keywords, string? description, DateTime? created)
    {
        if (Package.RelOfKind("", "core-properties")?.Target is not { } part || Package.Xml(part) is not { } xml)
        {
            return;
        }
        XNamespace cp = "http://schemas.openxmlformats.org/package/2006/metadata/core-properties", dc = "http://purl.org/dc/elements/1.1/", terms = "http://purl.org/dc/terms/", xsi = "http://www.w3.org/2001/XMLSchema-instance";
        void Words(XName name, string? value)
        {
            if (value?.Trim() is { Length: > 0 and < 10_000 } text)
            {
                xml.Add(new XElement(name, XText.Encode(text)));
            }
        }
        xml.SetAttributeValue(XNamespace.Xmlns + "dc", dc.NamespaceName);
        xml.RemoveNodes();
        Words(dc + "title", title);
        Words(dc + "subject", subject);
        Words(dc + "creator", author);
        Words(cp + "keywords", keywords);
        Words(dc + "description", description);
        xml.Add(new XElement(terms + "created", new XAttribute(xsi + "type", "dcterms:W3CDTF"), (created ?? DateTime.UtcNow).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture)));
        Package.Set(part, xml);
    }

    // ---- The end ----

    /// <summary>Puts the parts together and opens them.</summary>
    public Workbook Open(CultureInfo culture, BookSource source)
    {
        if (Sheets.Count == 0)
        {
            throw new FileOpenException(OpenProblem.Damaged, "no sheets");
        }
        if (Sheets.TrueForAll(s => s.State is not null))
        {
            Sheets[0].State = null;
        }
        // Excel does not open a file whose sheet in front is a hidden one.
        ActiveSheet = ActiveSheet >= 0 && ActiveSheet < Sheets.Count && Sheets[ActiveSheet].State is null ? ActiveSheet : Sheets.FindIndex(s => s.State is null);
        var list = E("sheets");
        foreach (var sheet in Sheets)
        {
            var part = Package.FreeName("xl/worksheets/sheet{0}.xml");
            Package.Set(part, sheet.Finish(part), XlsxWriter.SheetType);
            list.Add(E("sheet", new XAttribute("name", XText.Encode(sheet.Name)), new XAttribute("sheetId", list.Elements().Count() + 1), sheet.State is { } state ? new XAttribute("state", state) : null, Rel(Package.AddRel(Main, Office + "worksheet", part))));
        }
        using (var ms = new MemoryStream())
        {
            Texts(ms);
            Package.Set("xl/sharedStrings.xml", ms.ToArray(), Types + "sharedStrings+xml");
        }
        Package.AddRel(Main, Office + "sharedStrings", "xl/sharedStrings.xml");
        Package.Set("xl/styles.xml", Looks.Xml(), Types + "styles+xml");
        Package.AddRel(Main, Office + "styles", "xl/styles.xml");
        Package.Set(Main, E("workbook", new XAttribute(XNamespace.Xmlns + "r", Sheet.RelNs), E("workbookPr", On("date1904", Date1904)), LocksStructure ? E("workbookProtection", new XAttribute("lockStructure", 1)) : null,
            E("bookViews", E("workbookView", ActiveSheet > 0 ? new XAttribute("activeTab", ActiveSheet) : null)), list, _defined.Count > 0 ? E("definedNames", _defined) : null, E("calcPr")), Types + "sheet.main+xml");
        var book = XlsxReader.Read(Package, culture);
        book.Source = source;
        book.Lost = [.. Lost.Order(StringComparer.Ordinal)];
        book.LostFormulas = LostFormulas;
        return book;
    }
}
