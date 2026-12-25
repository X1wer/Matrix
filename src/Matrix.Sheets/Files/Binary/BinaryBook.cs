// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Common.Files;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Files.Old;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;
using static Matrix.Sheets.Files.Binary.Make;

namespace Matrix.Sheets.Files.Binary;

/// <summary>What a binary workbook says about itself as a whole, and what the numbers in its formulas stand for.</summary>
internal sealed class BinaryBook : IOldNames
{
    private const int MostSheets = 5_000;

    /// <param name="Name">Its name.</param>
    /// <param name="Id">The number it keeps for ever.</param>
    /// <param name="Rel">The relationship that leads to its part.</param>
    /// <param name="State">0 can be seen, 1 is hidden, 2 is hidden from the list of hidden ones, too.</param>
    public sealed record SheetEntry(string Name, int Id, string? Rel, int State);

    private sealed record NameEntry(string Name, int Flags, int Sheet, OldFormula Formula, string? Comment)
    {
        /// <summary>A macro, or a function written as one.</summary>
        public bool IsMacro => (Flags & 0x0E) != 0;

        /// <summary>Only a mark for a function that came after the kind of file.</summary>
        public bool IsMark => (Flags & 0x20000) != 0;
    }

    /// <summary>Where references out of a sheet lead.</summary>
    private sealed class Source
    {
        public bool IsOwn { get; init; }

        public bool IsAddIn { get; init; }

        /// <summary>The relationship that leads to the part about another workbook.</summary>
        public string? Rel { get; init; }

        /// <summary>Its number among the other workbooks, from 1; 0 when it is something else.</summary>
        public int Number { get; set; }

        public List<string> Sheets { get; set; } = [];

        public List<string> Names { get; set; } = [];
    }

    private readonly List<NameEntry> _names = [];
    private readonly List<Source> _sources = [];
    private readonly HashSet<int> _cacheIds = [];
    private int _others;
    private readonly List<(uint Source, int First, int Last)> _references = [];
    private readonly Dictionary<uint, (string Name, IReadOnlyList<string> Columns)> _tables = [];
    private readonly List<XElement?> _settings = [];
    private readonly List<XElement> _views = [];
    private readonly List<XElement> _caches = [];
    private readonly List<XElement> _extensions = [];
    private XElement? _calculation;
    private XElement? _protection;

    public List<SheetEntry> Sheets { get; } = [];

    /// <summary>What the sheets are called in the new file; null for those that are left out.</summary>
    public string?[] NewNames { get; private set; } = [];

    /// <summary>The numbers of the sheets in the new file; -1 for those that are left out.</summary>
    public int[] NewNumbers { get; private set; } = [];

    public BinaryLooks Looks { get; set; } = null!;

    /// <summary>How many common texts there are.</summary>
    public int Texts { get; set; }

    /// <summary>How many descriptions of cells and of values the part "metadata" has.</summary>
    public (int Cells, int Values) Marks { get; set; }

    /// <summary>The end of the part was there.</summary>
    public bool IsWhole { get; private set; }

    /// <summary>What does not go into the new file.</summary>
    public HashSet<string> Lost { get; } = [];

    /// <summary>How many formulas could not be taken along; their last results are there instead.</summary>
    public int LostFormulas { get; private set; }

    private long _letters;

    /// <summary>All formulas together must not grow without end: a small file can make a very large text.</summary>
    public string? Room(string? formula)
    {
        const long Most = 1_000_000_000;
        _letters += formula?.Length ?? 0;
        return _letters <= Most ? formula : throw new FileOpenException(OpenProblem.TooLarge, "too many formulas");
    }

    /// <summary>The formula of a cell, which leaves its last result when it cannot be said.</summary>
    public string? Formula(OldFormula formula, int row, int col)
    {
        if (Room(formula.Text(row, col)) is { Length: > 0 } text)
        {
            return text;
        }
        LoseFormula();
        return null;
    }

    public void LoseFormula()
    {
        Lost.Add("formulas");
        LostFormulas++;
    }

    // ---- Reading ----

    public static BinaryBook Read(byte[] part)
    {
        var book = new BinaryBook();
        var r = new BinaryPart(part);
        while (r.Next())
        {
            try
            {
                if (r.Kind == 132)
                {
                    book.IsWhole = true;
                    break;
                }
                book.Take(r);
            }
            catch (ShortRecordException)
            {
                book.Lost.Add("damaged");
            }
        }
        if (r.IsCut)
        {
            book.Lost.Add("damaged");
        }
        return book;
    }

    private void Take(BinaryPart r)
    {
        switch (r.Kind)
        {
            case 128: // BrtFileVersion
                {
                    var id = new Guid(r.Bytes(16));
                    string app = r.Text(), last = r.Text(), lowest = r.Text(), build = r.Text();
                    _settings.Add(Any(E("fileVersion", IfAny("appName", app), IfAny("lastEdited", last), IfAny("lowestEdited", lowest), IfAny("rupBuild", build), id == Guid.Empty ? null : new XAttribute("codeName", id.ToString("B").ToUpperInvariant()))));
                    break;
                }
            case 548: // BrtFileSharing
                {
                    int readOnly = r.Short(), password = r.Short();
                    _settings.Add(Any(E("fileSharing", On("readOnlyRecommended", readOnly != 0), IfAny("userName", r.TextOrNull()), password == 0 ? null : new XAttribute("reservationPassword", password.ToString("X4", CultureInfo.InvariantCulture)))));
                    break;
                }
            case 676: // BrtFileSharingIso
                Lost.Add("writeLock");
                break;
            case 153: // BrtWbProp
                {
                    var flags = r.Int();
                    var theme = r.Int();
                    XAttribute? Bit(string name, int bit) => On(name, (flags >> bit & 1) != 0);
                    _settings.Add(E("workbookPr", Bit("date1904", 0), (flags >> 13 & 3) switch { 1 => new XAttribute("showObjects", "placeholders"), 2 => new XAttribute("showObjects", "none"), _ => null }, Off("showBorderUnselectedTables", (flags >> 2 & 1) != 0),
                        Bit("filterPrivacy", 3), Bit("promptedSolutions", 4), Off("showInkAnnotation", (flags >> 5 & 1) == 0), Bit("backupFile", 6), Off("saveExternalLinkValues", (flags >> 7 & 1) != 0),
                        (flags >> 8 & 3) switch { 1 => new XAttribute("updateLinks", "never"), 2 => new XAttribute("updateLinks", "always"), _ => null }, IfAny("codeName", r.Text()), Bit("hidePivotFieldList", 10), Bit("showPivotChartFilter", 15),
                        Bit("publishItems", 11), Bit("checkCompatibility", 12), Off("autoCompressPictures", (flags >> 16 & 1) == 0), Bit("refreshAllConnections", 18), theme > 0 ? new XAttribute("defaultThemeVersion", theme) : null));
                    break;
                }
            case 677: // BrtBookProtectionIso
                {
                    uint spin = r.UInt(), changes = r.UInt();
                    var locks = Locks(r.Short());
                    var own = Hash("workbook", r, spin);
                    _protection = E("workbookProtection", own, Hash("revisions", r, changes), locks);
                    break;
                }
            case 534 when _protection is null: // BrtBookProtection
                {
                    int password = r.Short(), changes = r.Short();
                    _protection = E("workbookProtection", password == 0 ? null : new XAttribute("workbookPassword", password.ToString("X4", CultureInfo.InvariantCulture)), changes == 0 ? null : new XAttribute("revisionsPassword", changes.ToString("X4", CultureInfo.InvariantCulture)), Locks(r.Short()));
                    break;
                }
            case 158: // BrtBookView
                {
                    int x = r.Int(), y = r.Int(), width = r.Int(), height = r.Int(), ratio = r.Int(), first = r.Int(), active = r.Int(), flags = r.Byte();
                    _views.Add(E("workbookView", (flags & 2) != 0 ? new XAttribute("visibility", "veryHidden") : (flags & 1) != 0 ? new XAttribute("visibility", "hidden") : null, On("minimized", (flags & 4) != 0), Off("showHorizontalScroll", (flags & 8) == 0),
                        Off("showVerticalScroll", (flags & 0x10) == 0), Off("showSheetTabs", (flags & 0x20) == 0), new XAttribute("xWindow", x), new XAttribute("yWindow", y), width > 0 ? new XAttribute("windowWidth", width) : null, height > 0 ? new XAttribute("windowHeight", height) : null,
                        ratio is >= 0 and <= 1000 and not 600 ? new XAttribute("tabRatio", ratio) : null, new XAttribute("firstSheet", first), new XAttribute("activeTab", active), Off("autoFilterDateGrouping", (flags & 0x40) == 0)));
                    break;
                }
            case 156 when Sheets.Count == MostSheets:
                throw new FileOpenException(OpenProblem.TooLarge, "too many sheets");
            case 156: // BrtBundleSh
                {
                    int state = r.Int(), id = r.Int();
                    Sheets.Add(new SheetEntry("", id, r.TextOrNull(), state));
                    Sheets[^1] = Sheets[^1] with { Name = r.Text() };
                    break;
                }
            case 39: // BrtName
                {
                    var flags = r.Int();
                    r.Byte();
                    var sheet = r.Int();
                    var name = r.Text();
                    var formula = r.Formula(this, OldPlace.Name);
                    _names.Add(new NameEntry((flags & 0x20) != 0 ? "_xlnm." + name : name, flags, sheet, formula, r.Left >= 4 ? r.TextOrNull() : null));
                    break;
                }
            case 157: // BrtCalcProp
                {
                    int id = r.Int(), mode = r.Int(), count = r.Int();
                    var delta = r.Double();
                    int threads = r.Int(), flags = r.Short();
                    _calculation = E("calcPr", new XAttribute("calcId", id), mode switch { 0 => new XAttribute("calcMode", "manual"), 2 => new XAttribute("calcMode", "autoNoTable"), _ => null }, On("fullCalcOnLoad", (flags & 1) != 0),
                        (flags & 2) == 0 ? new XAttribute("refMode", "R1C1") : null, On("iterate", (flags & 4) != 0), count is > 0 and not 100 ? new XAttribute("iterateCount", count) : null, delta is > 0 and not 0.001 && double.IsFinite(delta) ? new XAttribute("iterateDelta", Number(delta)) : null,
                        Off("fullPrecision", (flags & 8) == 0), Off("calcCompleted", (flags & 0x10) != 0), Off("calcOnSave", (flags & 0x20) == 0), Off("concurrentCalc", (flags & 0x40) == 0), (flags & 0x80) != 0 && threads is > 0 and <= 1024 ? new XAttribute("concurrentManualCount", threads) : null, On("forceFullCalc", (flags & 0x100) != 0));
                    break;
                }
            case 386: // BrtBeginPivotCacheID
                {
                    var id = r.Int();
                    if (r.Text() is var rel && id >= 0 && _cacheIds.Add(id))
                    {
                        _caches.Add(E("pivotCache", new XAttribute("cacheId", id), Rel(rel)));
                    }
                    break;
                }
            case 355: _sources.Add(new Source { Rel = r.Text() }); break; // BrtSupBookSrc
            case 357 or 358: _sources.Add(new Source { IsOwn = true }); break; // BrtSupSelf, BrtSupSame
            case 667: _sources.Add(new Source { IsAddIn = true }); break; // BrtSupAddin
            case 361 when _sources.Count > 0: _sources[^1].Names.Add(r.Text()); break; // BrtPlaceholderName
            case 362: // BrtExternSheet
                for (int i = 0, n = r.Int(); i < n; i++)
                {
                    _references.Add((r.UInt(), r.Int(), r.Int()));
                }
                break;
            case 397: Lost.Add("views"); break; // BrtUserBookView
            case 1072: TakePart(r, "{BBE1A952-AA13-448e-AADC-164F8A28A991}", X14, "x14", "slicerCaches", X14 + "slicerCache"); break; // BrtBeginSlicerCacheID
            case 2076: TakePart(r, "{46BE6895-7355-4a93-B00E-2C351335B9C9}", X15, "x15", "slicerCaches", X14 + "slicerCache"); break; // BrtTableSlicerCacheID
            case 2085: TakePart(r, "{D0CA8CA8-9F24-4464-BF8E-62219DCF47F9}", X15, "x15", "timelineCacheRefs", X15 + "timelineCacheRef"); break; // BrtBeginTimelineCacheID
            case 1117: // BrtWbProp14
                {
                    r.Int();
                    int flags = r.Byte(), dpi = r.Int();
                    _extensions.Add(Ext("{79F54976-1DA5-4618-B147-4CDE4B953A38}", X14, "x14", new XElement(X14 + "workbookPr", Unless("defaultImageDpi", dpi, 220), On("discardImageEditData", (flags & 1) != 0))));
                    break;
                }
            case 2091: // BrtWorkBookPr15
                _extensions.Add(Ext("{140A7094-0E35-4892-8432-C4D2E57EDEB5}", X15, "x15", new XElement(X15 + "workbookPr", On("chartTrackingRefBase", (r.Byte() & 1) != 0))));
                break;
            case 2121: Lost.Add("dataModel"); break; // BrtBeginDataModel
            case 5097: // BrtCalcFeature
                {
                    XNamespace n = "http://schemas.microsoft.com/office/spreadsheetml/2018/calcfeatures";
                    r.Int();
                    if (_extensions.Find(e => (string?)e.Attribute("uri") == "{B58B0392-4F1F-4190-BB64-5DF3571DCE5F}") is not { } list)
                    {
                        _extensions.Add(list = Ext("{B58B0392-4F1F-4190-BB64-5DF3571DCE5F}", n, "xcalcf", new XElement(n + "calcFeatures")));
                    }
                    list.Elements().First().Add(new XElement(n + "feature", If("name", r.Text())));
                    break;
                }
        }
    }

    /// <summary>Notes a part that belongs to the workbook, in the list of those of its kind.</summary>
    private void TakePart(BinaryPart r, string uri, XNamespace ns, string prefix, string list, XName name)
    {
        if (r.Head(this, OldPlace.Cell).Rel is not { } rel)
        {
            return;
        }
        if (_extensions.Find(e => (string?)e.Attribute("uri") == uri) is not { } known)
        {
            _extensions.Add(known = Ext(uri, ns, prefix, new XElement(ns + list, ns == X14 ? null : new XAttribute(XNamespace.Xmlns + "x14", X14.NamespaceName))));
        }
        known.Elements().First().Add(new XElement(name, Rel(rel)));
    }

    private static XAttribute?[] Locks(int flags) => [On("lockStructure", (flags & 1) != 0), On("lockWindows", (flags & 2) != 0), On("lockRevision", (flags & 4) != 0)];

    /// <summary>What a password is checked with; nothing when there is none.</summary>
    /// <param name="whose">What stands before the names of the attributes; empty for those of sheets.</param>
    /// <param name="r">Stands at the hash.</param>
    /// <param name="spin">How often it has been worked out.</param>
    public static XAttribute?[] Hash(string whose, BinaryPart r, uint spin)
    {
        byte[] hash = r.Bytes(r.Int()), salt = r.Bytes(r.Int());
        var name = r.TextOrNull();
        string Of(string s) => whose.Length == 0 ? char.ToLowerInvariant(s[0]) + s[1..] : whose + s;
        return hash.Length == 0 || name is null or "" ? [] : [new(Of("AlgorithmName"), name), new(Of("HashValue"), Convert.ToBase64String(hash)), new(Of("SaltValue"), Convert.ToBase64String(salt)), new(Of("SpinCount"), spin)];
    }

    /// <summary>The copied data of pivot tables: the number each has, and the relationship that leads to it.</summary>
    public IEnumerable<(int Id, string Rel)> Caches => _caches.Select(c => ((int)c.Attribute("cacheId")!, (string)c.Attribute(Sheet.RelNs + "id")!));

    // ---- What the numbers mean ----

    /// <summary>Decides which sheets go into the new file.</summary>
    /// <param name="isTaken">For each sheet, whether it goes there.</param>
    /// <param name="names">What the sheets are called.</param>
    public void Settle(bool[] isTaken, string[] names)
    {
        NewNumbers = new int[Sheets.Count];
        NewNames = new string?[Sheets.Count];
        var n = 0;
        for (var i = 0; i < Sheets.Count; i++)
        {
            NewNumbers[i] = isTaken[i] ? n++ : -1;
            NewNames[i] = isTaken[i] ? names[i] : null;
        }
    }

    /// <summary>The other workbooks, by the relationship that leads to what is known of each.</summary>
    public IEnumerable<string> OtherBooks => _sources.Select(s => s.Rel).OfType<string>();

    /// <summary>Notes what is known of another workbook; its number in formulas follows from the order.</summary>
    public void Know(string rel, List<string> sheets, List<string> names)
    {
        foreach (var s in _sources.Where(s => s.Rel == rel && s.Number == 0))
        {
            (s.Number, s.Sheets, s.Names) = (++_others, sheets, names);
        }
    }

    /// <summary>False when there is one with that number.</summary>
    public bool Know(uint table, string name, IReadOnlyList<string> columns) => _tables.TryAdd(table, (name, columns));

    public void Forget(uint table) => _tables.Remove(table);

    /// <summary>How many windows the workbook has been open in.</summary>
    public int Windows => _views.Count;

    /// <summary>The sheet whose formulas are being read; -1 for none.</summary>
    public int At { get; set; } = -1;

    private HashSet<(string, int)>? _ofSheets;

    /// <summary>The sheet has a name of its own that is spelled the same: there the one of the workbook could not be told from it.</summary>
    private bool IsHidden(string name) => At >= 0 && (_ofSheets ??= [.. _names.Where(n => n.Sheet >= 0).Select(n => (n.Name.ToUpperInvariant(), n.Sheet))]).Contains((name.ToUpperInvariant(), At));

    string? IOldNames.Name(int number) => number >= 1 && number <= _names.Count && _names[number - 1] is var n && (!n.IsMark || n.Name.StartsWith("_xl", StringComparison.OrdinalIgnoreCase)) && n.Name.Length <= 255 && !(n.Sheet < 0 && IsHidden(n.Name)) ? n.Name : null;

    private (Source Source, int First, int Last)? Reference(int number) =>
        number < _references.Count && _references[number] is var (s, first, last) && s < _sources.Count ? (_sources[(int)s], first, last) : null;

    private static string Bracket(Source s) => "[" + s.Number.ToString(CultureInfo.InvariantCulture) + "]";

    string? IOldNames.Sheets(int number)
    {
        if (Reference(number) is not { } r)
        {
            return null;
        }
        IReadOnlyList<string?> names = r.Source.IsOwn ? NewNames : r.Source.Number > 0 ? r.Source.Sheets : [];
        if (r.First < 0 || r.Last < r.First || r.Last >= names.Count || names[r.First] is not { } first || names[r.Last] is not { } last)
        {
            return null;
        }
        return Printer.SheetPrefix(new SheetSpec(first) { Last = r.First == r.Last ? null : last, Book = r.Source.IsOwn ? null : Bracket(r.Source) });
    }

    string? IOldNames.NameElsewhere(int sheets, int number)
    {
        if (Reference(sheets) is not { } r)
        {
            return null;
        }
        if (r.Source.IsOwn)
        {
            if ((_names.ElementAtOrDefault(number - 1) is { Sheet: < 0 } wide && r.First >= 0 ? wide.IsMark || wide.Name.Length > 255 ? null : wide.Name : ((IOldNames)this).Name(number)) is not { } own)
            {
                return null;
            }
            var home = _names[number - 1].Sheet;
            home = home >= 0 ? home : r.First;
            return home < 0 ? own : home < NewNames.Length && NewNames[home] is { } sheet ? Printer.SheetPrefix(new SheetSpec(sheet)) + own : null;
        }
        if (number < 1 || number > r.Source.Names.Count)
        {
            return null;
        }
        var name = r.Source.Names[number - 1];
        return r.Source.IsAddIn ? OldFunctions.AddInName(name) : r.Source.Number == 0 ? null
            : (r.First >= 0 && r.First < r.Source.Sheets.Count ? Printer.SheetPrefix(new SheetSpec(r.Source.Sheets[r.First]) { Book = Bracket(r.Source) }) : Bracket(r.Source) + "!") + name;
    }

    (string Name, IReadOnlyList<string> Columns)? IOldNames.Table(uint number) => _tables.TryGetValue(number, out var t) ? t : null;

    /// <summary>What the fields of the pivot table being read are called in its formulas.</summary>
    public IReadOnlyList<string> Fields { get; set; } = [];

    string? IOldNames.Field(uint number) => number < Fields.Count ? Fields[(int)number] : null;

    // ---- The part ----

    /// <param name="sheets">The list of sheets.</param>
    /// <param name="links">The other workbooks.</param>
    /// <param name="hasRel">Whether a relationship leads to something that is there.</param>
    public XElement Xml(XElement sheets, XElement? links, Func<string, bool> hasRel)
    {
        foreach (var view in _views)
        {
            foreach (var name in (string[])["firstSheet", "activeTab"])
            {
                var old = (int)view.Attribute(name)!;
                var now = old >= 0 && old < NewNumbers.Length ? Math.Max(0, NewNumbers[old]) : 0;
                view.SetAttributeValue(name, now > 0 ? now : null);
            }
        }
        if (_views.Count == 0)
        {
            _views.Add(E("workbookView"));
        }
        bool Leads(XElement e) => (string?)e.Attribute(Sheet.RelNs + "id") is { } id && hasRel(id);
        _caches.RemoveAll(c => !Leads(c));
        foreach (var list in _extensions.Elements().Where(e => e.Name.LocalName is "slicerCaches" or "timelineCacheRefs").ToList())
        {
            list.Elements().Where(e => !Leads(e)).Remove();
        }
        _extensions.RemoveAll(e => !e.HasElements || e.Elements().First() is { HasElements: false, HasAttributes: false } || e.Elements().First().Name.LocalName is "slicerCaches" or "timelineCacheRefs" && !e.Elements().First().HasElements);
        var names = Names().ToList();
        return E("workbook", new XAttribute(XNamespace.Xmlns + "r", Sheet.RelNs), _settings, _protection, E("bookViews", _views), sheets, links, names.Count > 0 ? E("definedNames", names) : null, _calculation,
            _caches.Count > 0 ? E("pivotCaches", _caches) : null, _extensions.Count > 0 ? E("extLst", _extensions) : null);
    }

    private IEnumerable<XElement> Names()
    {
        var used = new HashSet<(string, int)>();
        foreach (var name in _names)
        {
            var isOwn = name.Name.StartsWith("_xlnm.", StringComparison.Ordinal);
            // Marks of newer functions are no names, and macros are not called by a name of the workbook any more.
            if (name.IsMark || name.IsMacro || name.Name.StartsWith("_xl", StringComparison.OrdinalIgnoreCase) && !isOwn || name.Formula.IsEmpty)
            {
                continue;
            }
            var home = name.Sheet < 0 ? -1 : name.Sheet < NewNumbers.Length ? NewNumbers[name.Sheet] : -1;
            if (name.Sheet >= 0 && home < 0 || !isOwn && !ExcelRules.IsName(name.Name) || !used.Add((name.Name.ToUpperInvariant(), home)))
            {
                continue;
            }
            if (Room(name.Formula.Text(0, 0)) is not { } text)
            {
                Lost.Add("names");
                continue;
            }
            yield return E("definedName", new XAttribute("name", name.Name), IfAny("comment", name.Comment), home >= 0 ? new XAttribute("localSheetId", home) : null, On("hidden", (name.Flags & 1) != 0),
                On("publishToServer", (name.Flags & 0x8000) != 0), On("workbookParameter", (name.Flags & 0x10000) != 0), text);
        }
    }
}
