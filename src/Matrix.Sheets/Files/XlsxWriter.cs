// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Matrix.Common.Editing;
using Matrix.Common.Files;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Charts;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Files;

public enum XlsxKind { Workbook, MacroWorkbook, Template, MacroTemplate }

/// <summary>
/// Writes the workbook as an Excel file. It starts from the parts of the file that was opened; only what has changed is
/// written anew. Writing changes nothing in the workbook, so it can be done at any time (automatic saving does).
/// </summary>
public sealed class XlsxWriter
{
    public const string Application = "Matrix";
    private const string Types = "application/vnd.openxmlformats-officedocument.spreadsheetml.";
    internal const string SheetType = Types + "worksheet+xml";
    private const string Office = OoxmlPackage.OfficeRel + "/";

    private readonly Workbook _book;
    private readonly OoxmlPackage _package;
    private readonly SharedStrings _strings;
    private readonly string _main;
    private int _dynamicMark;

    /// <summary>Sheets that go into the file as they were; the texts of their cells must not be dropped.</summary>
    private readonly List<Sheet> _kept = [];

    /// <summary>Some sheets are only made while the file is put together, and until then nobody knows which texts there are.</summary>
    private bool _isLater;

    /// <summary>Sheets with more cells are never in memory as XML, only as they are written.</summary>
    private const int ManyCells = 50_000;

    private XlsxWriter(Workbook book)
    {
        _book = book;
        _package = book.Package?.Clone() ?? NewPackage();
        _main = _package.MainPart!;
        _strings = book.Strings?.ForWriting() ?? new SharedStrings();
    }

    public static XlsxKind KindOf(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".xlsm" => XlsxKind.MacroWorkbook,
        ".xltx" => XlsxKind.Template,
        ".xltm" => XlsxKind.MacroTemplate,
        _ => XlsxKind.Workbook,
    };

    public static bool HasMacros(Workbook book) => book.Package is { MainPart: { } main } p && p.RelOfKind(main, "vbaProject") is not null;

    /// <param name="book">The workbook.</param>
    /// <param name="kind">Follows from the name of the file; kinds without macros lose the macros.</param>
    /// <param name="active">The sheet shown when the file is opened.</param>
    public static byte[] Write(Workbook book, XlsxKind kind = XlsxKind.Workbook, Sheet? active = null, string? folder = null) => Prepare(book, kind, active, folder: folder)();

    /// <summary>
    /// Gets everything ready that needs the workbook as a whole. The function that comes back puts the file together: it takes most
    /// of the time and only reads, so it can run while others read the workbook, too. Nobody may change it until then.
    /// </summary>
    /// <param name="book">The workbook.</param>
    /// <param name="kind">The kind of file.</param>
    /// <param name="active">The sheet in front.</param>
    /// <param name="stop">Breaks it off.</param>
    /// <param name="folder">Where the file is going to lie; null when it is the folder it comes from, or nobody knows.</param>
    public static Func<byte[]> Prepare(Workbook book, XlsxKind kind = XlsxKind.Workbook, Sheet? active = null, CancellationToken stop = default, string? folder = null)
    {
        var writer = new XlsxWriter(book) { _stop = stop };
        writer.Write(kind, active);
        writer.MoveLinks(folder);
        return () => writer._package.ToBytes(stop);
    }

    /// <summary>Other workbooks that are named by their place beside this one are still the same ones when it is saved into another folder.</summary>
    private void MoveLinks(string? folder)
    {
        if (folder is null || _book.HomeFolder is not { } home)
        {
            return;
        }
        foreach (var part in _book.Others.All.OfType<OtherBook>().Select(o => o.Part).Distinct().Where(_package.Has))
        {
            // One whose place Excel has not known either ("xlPathMissing") says only its name.
            var rels = _package.Rels(part).Select(r => r.External && !r.Type.EndsWith("Missing", StringComparison.Ordinal) && LocalPlaces.Moved(r.Target, home, folder) is { } moved ? r with { Target = moved } : r).ToList();
            if (!rels.SequenceEqual(_package.Rels(part)))
            {
                _package.SetRels(part, rels);
            }
        }
    }

    private CancellationToken _stop;

    /// <summary>A copy that is made on the side is broken off by its token, a file being saved by the user.</summary>
    private void MayGoOn()
    {
        _stop.ThrowIfCancellationRequested();
        StopSign.Look();
    }

    /// <summary>Reads written bytes back and compares every cell; throws <see cref="SaveCheckException"/> when something is missing.</summary>
    public static void Verify(Workbook book, byte[] bytes)
    {
        Workbook copy;
        var compared = true;
        try
        {
            if (XlsxReader.Compare(bytes, book) is { } rest)
            {
                copy = rest;
            }
            else
            {
                copy = XlsxReader.Read(bytes, book.Culture);
                compared = false;
            }
        }
        catch (Exception e) when (e is not SaveCheckException)
        {
            throw new SaveCheckException("the written file cannot be read: " + e.Message);
        }
        if (copy.Sheets.Count != book.Sheets.Count)
        {
            throw new SaveCheckException("sheets are missing");
        }
        for (var i = 0; i < book.Sheets.Count; i++)
        {
            Sheet a = book.Sheets[i], b = copy.Sheets[i];
            if (a.Name != b.Name || a.IsWorksheet != b.IsWorksheet || !a.Merges.SequenceEqual(b.Merges))
            {
                throw new SaveCheckException("sheet \"" + a.Name + "\" differs");
            }
            if (!a.IsWorksheet)
            {
                continue;
            }
            if (!compared)
            {
                CompareCells(a, b);
            }
            if (!a.Notes.All.Select(n => (n.At, n.AllText)).SequenceEqual(b.Notes.All.Select(n => (n.At, n.AllText))))
            {
                throw new SaveCheckException("the notes of \"" + a.Name + "\" differ");
            }
            if (!compared && a.Spills.Keys.FirstOrDefault(k => !SameValue(a.ValueAt((int)(k >> 14), (int)(k & 16383)), b.ValueAt((int)(k >> 14), (int)(k & 16383))), -1) is >= 0 and var spilled)
            {
                throw new SaveCheckException($"the result in {a.Name}!{A1.Cell((int)(spilled >> 14), (int)(spilled & 16383))} differs");
            }
            if (!a.Links.All.SequenceEqual(b.Links.All))
            {
                throw new SaveCheckException("the links of \"" + a.Name + "\" differ");
            }
            if (Drawing.Of(a).Count != Drawing.Of(b).Count)
            {
                throw new SaveCheckException("pictures of \"" + a.Name + "\" are missing");
            }
        }
        if (!copy.Recordings.Select(r => (r.Id, r.Name, r.Digest)).SequenceEqual(book.Recordings.Select(r => (r.Id, r.Name, r.Digest))))
        {
            throw new SaveCheckException("the recordings differ");
        }
        if (!Named(copy).SequenceEqual(Named(book)))
        {
            throw new SaveCheckException("the names differ");
        }
        if (copy.Tables.Count != book.Tables.Count)
        {
            throw new SaveCheckException("tables are missing");
        }
        foreach (var t in book.Tables)
        {
            if (copy.FindTable(t.Name) is not { } same || same.Sheet.Name != t.Sheet.Name || same.Area != t.Area || same.HeaderRows != t.HeaderRows || same.TotalsRows != t.TotalsRows || !same.Columns.SequenceEqual(t.Columns))
            {
                throw new SaveCheckException("table \"" + t.Name + "\" differs");
            }
        }
    }

    private static IEnumerable<string> Named(Workbook book) => book.Names.Select(n => $"{n.Scope?.Name}!{n.Name}={n.Text}").Order(StringComparer.Ordinal);

    /// <summary>The newer errors have no name in the file; every other value has to come back as it was.</summary>
    internal static bool SameValue(CellValue a, CellValue b) => a.IsError ? b.IsError && (a.Error > ErrorCode.GettingData || a.Error == b.Error) || a.Error == ErrorCode.Circular && b.IsNumber && b.Number == 0
        : a.Kind == b.Kind && (a.IsText ? a.Text == b.Text : a.Number.Equals(b.Number));

    private static void CompareCells(Sheet a, Sheet b)
    {
        using var there = b.Cells.In(Area.Whole).GetEnumerator();
        foreach (var (r, c, cell) in a.Cells.In(Area.Whole))
        {
            if (!there.MoveNext() || there.Current.Row != r || there.Current.Col != c || !Same(cell, there.Current.Cell, r, c, a.Book.Styles, b.Book.Styles))
            {
                throw new SaveCheckException($"cell {a.Name}!{A1.Cell(r, c)} differs");
            }
        }
        if (there.MoveNext())
        {
            throw new SaveCheckException($"cell {a.Name}!{A1.Cell(there.Current.Row, there.Current.Col)} is new");
        }
    }

    private static bool Same(Cell a, Cell b, int row, int col, StyleTable x, StyleTable y)
    {
        if (a.Formula is null != b.Formula is null || x[a.Style] != y[b.Style])
        {
            return false;
        }
        return a.Formula is { } f ? f.FileText(row, col) == b.Formula!.FileText(row, col) && f.Kind == b.Formula.Kind : SameValue(a.Constant, b.Constant);
    }

    // ---- The file ----

    private void Write(XlsxKind kind, Sheet? active)
    {
        var before = _package.Reachable();
        active = active is not null && _book.Sheets.Contains(active) && active.State == SheetState.Visible ? active : _book.Sheets.First(s => s.State == SheetState.Visible);
        _dynamicMark = _book.Sheets.Any(s => s.IsWorksheet && (s.Changed || s.Part is null) && s.Cells.In(Area.Whole).Any(c => c.Cell.Formula is { Kind: FormulaKind.Dynamic })) ? DynamicMark() : 0;

        var ids = new Dictionary<Sheet, string>();
        foreach (var s in _book.Sheets)
        {
            if (!s.IsWorksheet)
            {
                Select(s.Part!, s == active);
                ids[s] = _package.Rels(_main).First(r => r.Target == s.Part).Id;
                continue;
            }
            // Tables made since the file was opened have no part yet, and the sheet has to name them.
            var made = _book.Tables.Where(t => t.Sheet == s && !_package.Has(t.Part)).ToList();
            if (s.Changed || s.Part is null || made.Count > 0)
            {
                var part = s.Part;
                if (part is null)
                {
                    part = _package.FreeName("xl/worksheets/sheet{0}.xml");
                    _package.Set(part, [], SheetType);
                    ids[s] = _package.AddRel(_main, Office + "worksheet", part);
                }
                var write = SheetWriter(s, made.Count > 0 ? WithTables(s, part, made) : s.Xml, s == active);
                if (s.Cells.Count > ManyCells)
                {
                    _isLater = true;
                    _package.Set(part, write);
                }
                else
                {
                    using var ms = new MemoryStream();
                    write(ms);
                    _package.Set(part, ms.ToArray());
                }
                if (s.Part is null)
                {
                    continue;
                }
            }
            else
            {
                _kept.Add(s);
                _isLater |= s.Cells.Count > ManyCells;
                Select(s.Part, s == active);
            }
            ids[s] = _package.Rels(_main).First(r => r.Target == s.Part).Id;
        }
        foreach (var t in _book.Tables.Where(t => t.Changed))
        {
            _package.Set(t.Part, t.Xml, _package.Has(t.Part) ? null : Types + "table+xml");
        }
        if (_book.Sheets.Any(s => s.Changed))
        {
            ChartCache.Refresh(_book, _package);
        }
        WriteWorkbook(kind, active, ids);
        WriteStrings();
        if (_book.Styles.Changed || _package.RelOfKind(_main, "styles") is null)
        {
            var part = _package.RelOfKind(_main, "styles")?.Target;
            if (part is null)
            {
                part = "xl/styles.xml";
                _package.AddRel(_main, Office + "styles", part);
            }
            _package.Set(part, _book.Styles.Xml, _package.TypeOf(part)?.Contains("styles", StringComparison.Ordinal) == true ? null : Types + "styles+xml");
        }
        if (_book.Styles.Boxes.ToWrite() is { } bags)
        {
            var part = _package.RelOfKind(_main, "FeaturePropertyBag")?.Target;
            if (part is null)
            {
                part = BoxMarks.Part;
                _package.AddRel(_main, BoxMarks.Relationship, part);
            }
            _package.Set(part, bags, _package.Has(part) ? null : BoxMarks.ContentType);
        }
        // The order of calculation is Excel's own note; it makes a new one when there is none.
        Drop("calcChain");
        if (kind is XlsxKind.Workbook or XlsxKind.Template)
        {
            Drop("vbaProject");
        }
        foreach (var r in _package.Rels("").Where(r => r.Type.Contains("digital-signature", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            // A signature only fits the exact bytes it was made for.
            _package.RemoveRel("", r.Id);
        }
        Properties();
        // Parts of deleted sheets and the like must not stay hidden in the file.
        var after = _package.Reachable();
        foreach (var part in before.Where(p => !after.Contains(p)))
        {
            _package.Remove(part);
        }
    }

    /// <summary>The sheet's XML with its new tables in the list, and the list of parts to go with it.</summary>
    private XElement WithTables(Sheet s, string part, List<TableInfo> made)
    {
        var list = s.Element("tableParts") is { } old ? new XElement(old) : new XElement(s.N + "tableParts");
        foreach (var t in made)
        {
            list.Add(new XElement(s.N + "tablePart", new XAttribute(Sheet.RelNs + "id", _package.AddRel(part, Office + "table", t.Part))));
        }
        list.SetAttributeValue("count", list.Elements().Count());
        return Sheet.With(s.Xml, "tableParts", list);
    }

    private void Drop(string kind)
    {
        foreach (var r in _package.Rels(_main).Where(r => r.Kind == kind).ToList())
        {
            _package.RemoveRel(_main, r.Id);
        }
    }

    private void WriteWorkbook(XlsxKind kind, Sheet active, Dictionary<Sheet, string> ids)
    {
        var xml = new XElement(_book.Xml ?? _package.Xml(_main)!);
        var n = xml.Name.Namespace;
        var gone = false;
        var old = xml.Element(n + "sheets")?.Elements().ToDictionary(e => (string?)e.Attribute(Sheet.RelNs + "id") ?? "", e => e) ?? [];
        var sheets = new XElement(n + "sheets");
        foreach (var s in _book.Sheets)
        {
            var e = old.Remove(ids[s], out var known) ? new XElement(known) : new XElement(n + "sheet");
            e.SetAttributeValue("name", s.Name);
            e.SetAttributeValue("sheetId", s.SheetId);
            e.SetAttributeValue("state", s.State switch { SheetState.Hidden => "hidden", SheetState.VeryHidden => "veryHidden", _ => null });
            e.SetAttributeValue(Sheet.RelNs + "id", ids[s]);
            sheets.Add(e);
        }
        foreach (var id in old.Keys)
        {
            _package.RemoveRel(_main, id);
            gone = true;
        }
        // A sheet made and deleted again since the file was opened may have had a part of its own.
        foreach (var r in _package.Rels(_main).Where(r => r.Kind == "worksheet" && !ids.ContainsValue(r.Id)).ToList())
        {
            _package.RemoveRel(_main, r.Id);
            gone = true;
        }
        Place(xml, sheets);
        var names = _book.Names.Select(d => new XElement(n + "definedName", new XAttribute("name", d.Name), d.Scope is { } scope ? new XAttribute("localSheetId", _book.Sheets.IndexOf(scope)) : null, d.Attributes, d.Text)).ToList();
        Place(xml, names.Count > 0 ? new XElement(n + "definedNames", names) : null, "definedNames");

        var views = xml.Element(n + "bookViews") is { } v ? new XElement(v) : new XElement(n + "bookViews", new XElement(n + "workbookView"));
        foreach (var view in views.Elements())
        {
            var at = _book.Sheets.IndexOf(active);
            view.SetAttributeValue("activeTab", at == 0 ? null : at);
            if ((int?)view.Attribute("firstSheet") is { } first && (first > at || first >= _book.Sheets.Count))
            {
                view.SetAttributeValue("firstSheet", null);
            }
        }
        Place(xml, views);
        // Excel works everything out again when it opens the file: should a result differ, its own one counts there.
        var calc = xml.Element(n + "calcPr") is { } c ? new XElement(c) : new XElement(n + "calcPr");
        // Not where formulas read other workbooks: SUMIF, COUNTIF and others give an error in Excel while the other one is shut, and the number that stood there would be gone.
        // Nor where a formula has a function only the Excel of Microsoft 365 knows: any other one would put #NAME? in the place of its result.
        calc.SetAttributeValue("fullCalcOnLoad", _book.Others.IsEmpty && !_book.Calculator.HasNewestFunctions ? 1 : null);
        if (_book.Calculator.HasNewestFunctions)
        {
            SayWhoCalculated(xml, calc);
        }
        Place(xml, calc);

        if (gone && xml.Element(n + "pivotCaches") is { } caches)
        {
            DropUnusedCaches(caches);
        }
        _package.Set(_main, xml);
        _package.SetType(_main, kind switch
        {
            XlsxKind.MacroWorkbook => "application/vnd.ms-excel.sheet.macroEnabled.main+xml",
            XlsxKind.Template => Types + "template.main+xml",
            XlsxKind.MacroTemplate => "application/vnd.ms-excel.template.macroEnabled.main+xml",
            _ => Types + "sheet.main+xml",
        });
    }

    /// <summary>The data copied for a pivot table goes with the sheet of the last pivot table that used it.</summary>
    private void DropUnusedCaches(XElement caches)
    {
        var used = _package.Rels(_main).Where(r => r.Kind == "worksheet").SelectMany(s => _package.Rels(s.Target)).Where(r => r.Kind == "pivotTable")
            .SelectMany(p => _package.Rels(p.Target)).Where(r => r.Kind == "pivotCacheDefinition").Select(r => r.Target).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // A slicer that filters nothing at the moment still shows the items of such a copy.
        if (_package.Rels(_main).Any(r => r.Kind is "slicerCache" or "timelineCache" && !r.External && _package.Xml(r.Target) is { } slicer && slicer.Descendants().Any(e => e.Name.LocalName is "tabular" or "state") && !slicer.Descendants().Any(e => e.Name.LocalName == "pivotTable")))
        {
            return;
        }
        foreach (var e in caches.Elements().ToList())
        {
            if (_package.Rel(_main, (string?)e.Attribute(Sheet.RelNs + "id")) is { } rel && !used.Contains(rel.Target))
            {
                e.Remove();
                _package.RemoveRel(_main, rel.Id);
            }
        }
        if (!caches.HasElements)
        {
            caches.Remove();
        }
    }

    private static readonly string[] Order =
    [
        "fileVersion", "fileSharing", "workbookPr", "AlternateContent", "revisionPtr", "workbookProtection", "bookViews", "sheets", "functionGroups", "externalReferences", "definedNames", "calcPr",
        "oleSize", "customWorkbookViews", "pivotCaches", "smartTagPr", "smartTagTypes", "webPublishing", "fileRecoveryPr", "webPublishObjects", "extLst",
    ];

    /// <summary>Puts a child of the workbook where Excel wants it, in place of the old one.</summary>
    internal static void Place(XElement xml, XElement? element, string? name = null)
    {
        name ??= element!.Name.LocalName;
        var old = xml.Element(xml.Name.Namespace + name);
        if (old is not null)
        {
            if (element is null)
            {
                old.Remove();
            }
            else
            {
                old.ReplaceWith(element);
            }
            return;
        }
        if (element is null)
        {
            return;
        }
        var place = Array.IndexOf(Order, name);
        var after = xml.Elements().LastOrDefault(e => Array.IndexOf(Order, e.Name.LocalName) is var i && i >= 0 && i < place);
        if (after is null)
        {
            xml.AddFirst(element);
        }
        else
        {
            after.AddAfterSelf(element);
        }
    }

    private void WriteStrings()
    {
        var part = _package.RelOfKind(_main, "sharedStrings")?.Target;
        // Macro sheets and dialogs of old workbooks may use common texts this program does not see.
        var all = _book.Sheets.All(s => s.IsWorksheet || s.Xml.Name.LocalName == "chartsheet");
        if (part is null)
        {
            if (_strings.Count == 0 && !(_isLater && _book.Sheets.Any(s => s.Spills.Count > 0 || s.Cells.Rows().Any(r => HasText(r.Data)))))
            {
                return;
            }
            part = _package.FreeName("xl/sharedStrings.xml");
            _package.AddRel(_main, Office + "sharedStrings", part);
        }
        var type = _package.TypeOf(part)?.Contains("sharedStrings", StringComparison.Ordinal) == true ? null : Types + "sharedStrings+xml";
        if (_isLater)
        {
            _package.Set(part, Write, type, last: true);
            return;
        }
        using var ms = new MemoryStream();
        Write(ms);
        _package.Set(part, ms.ToArray(), type);

        void Write(Stream target)
        {
            foreach (var s in all ? _kept : [])
            {
                foreach (var (_, data) in s.Cells.Rows())
                {
                    MayGoOn();
                    for (var i = 0; i < data.Count; i++)
                    {
                        if (data.CellAt(i) is { Value: { IsText: true } text } cell)
                        {
                            _strings.Use(text.Text, cell.Extra?.Rich);
                        }
                    }
                }
                // The results of array formulas on the cells beside them stand among these texts, too.
                foreach (var owner in s.Spills.Values.Distinct())
                {
                    foreach (var value in owner.Results?.Data ?? [])
                    {
                        if (value.IsText)
                        {
                            _strings.Use(value.Text, null);
                        }
                    }
                }
            }
            _strings.Write(target, all);
        }
    }

    private static bool HasText(RowData data)
    {
        for (var i = 0; i < data.Count; i++)
        {
            if (data.CellAt(i) is { Formula: null, Constant.IsText: true })
            {
                return true;
            }
        }
        return false;
    }

    private void Properties()
    {
        if (_package.RelOfKind("", "core-properties") is { } core && _package.Xml(core.Target) is { } xml)
        {
            XNamespace terms = "http://purl.org/dc/terms/", xsi = "http://www.w3.org/2001/XMLSchema-instance";
            xml.Elements(terms + "modified").Remove();
            xml.Add(new XElement(terms + "modified", new XAttribute(xsi + "type", (xml.GetPrefixOfNamespace(terms) ?? "dcterms") + ":W3CDTF"), DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture)));
            _package.Set(core.Target, xml);
        }
        if (_package.RelOfKind("", "extended-properties") is { } app && _package.Xml(app.Target) is { } a)
        {
            var n = a.Name.Namespace;
            // The list of the sheets' names would be out of date; it is optional.
            a.Elements(n + "HeadingPairs").Remove();
            a.Elements(n + "TitlesOfParts").Remove();
            if (a.Element(n + "Application") is { } name)
            {
                name.Value = Application;
            }
            a.Elements(n + "AppVersion").Remove();
            _package.Set(app.Target, a);
        }
    }

    // ---- Sheets ----

    /// <summary>Only the shown sheet may be marked as selected: with two marked, Excel would edit both at once.</summary>
    private void Select(string part, bool selected)
    {
        var isLarge = _package.Length(part) > 1 << 20;
        var bytes = isLarge ? Head(part) : _package.Bytes(part)!;
        var head = Encoding.UTF8.GetString(bytes, 0, Math.Min(bytes.Length, 1 << 16));
        var views = Regex.Matches(head, @"<(?:\w+:)?sheetView\b[^>]*>");
        if (views.Count == 0 || views.All(v => Regex.IsMatch(v.Value, @"\btabSelected\s*=\s*[""'](1|true)[""']") == selected))
        {
            return;
        }
        var changed = Regex.Replace(head, @"(<(?:\w+:)?sheetView\b)([^>]*>)", m => m.Groups[1].Value + (selected ? " tabSelected=\"1\"" : "") + Regex.Replace(m.Groups[2].Value, @"\s+tabSelected\s*=\s*[""'][^""']*[""']", ""));
        // The part of the file that was not looked at follows as it is (a letter cut in two at the border included).
        var length = Encoding.UTF8.GetByteCount(head);
        if (isLarge || bytes.Length > 1 << 16)
        {
            var last = head.LastIndexOf('>') + 1;
            length = Encoding.UTF8.GetByteCount(head.AsSpan(0, last));
            changed = changed[..(changed.LastIndexOf('>') + 1)];
        }
        if (!isLarge)
        {
            _package.Set(part, [.. Encoding.UTF8.GetBytes(changed), .. bytes.AsSpan(length)]);
            return;
        }
        var before = _package.Content(part)!;
        _package.Set(part, target =>
        {
            target.Write(Encoding.UTF8.GetBytes(changed));
            using var s = before();
            var buffer = new byte[1 << 17];
            s.ReadExactly(buffer.AsSpan(0, length));
            for (int n; (n = s.Read(buffer)) > 0;)
            {
                MayGoOn();
                target.Write(buffer, 0, n);
            }
        });
    }

    private byte[] Head(string part)
    {
        var bytes = new byte[1 << 16];
        using var s = _package.Open(part)!;
        return bytes[..s.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false)];
    }

    /// <summary>Gets ready to write a sheet; what is worked out from all of its cells is worked out now.</summary>
    private Action<Stream> SheetWriter(Sheet s, XElement xml, bool selected)
    {
        var extent = s.IsEmpty ? "A1" : A1.Range(Extent(s));
        // Cells that show results of array formulas have no cell object, but the file lists them.
        var spills = s.Spills.OrderBy(x => x.Key).Select(x => (Row: (int)(x.Key >> 14), Col: (int)(x.Key & 16383), Value: s.ValueAt((int)(x.Key >> 14), (int)(x.Key & 16383)))).ToList();
        return target => WriteSheet(target, s, xml, selected, extent, spills);
    }

    private void WriteSheet(Stream target, Sheet s, XElement xml, bool selected, string extent, List<(int Row, int Col, CellValue Value)> spills)
    {
        using (var w = XmlWriter.Create(target, new XmlWriterSettings { Encoding = new UTF8Encoding(false), NewLineHandling = NewLineHandling.Entitize }))
        {
            var ns = s.N.NamespaceName;
            w.WriteStartDocument(true);
            w.WriteStartElement(xml.Name.LocalName, ns);
            foreach (var a in xml.Attributes())
            {
                if (a.IsNamespaceDeclaration)
                {
                    if (a.Name.LocalName != "xmlns")
                    {
                        w.WriteAttributeString("xmlns", a.Name.LocalName, null, a.Value);
                    }
                }
                else
                {
                    w.WriteAttributeString(s.Xml.GetPrefixOfNamespace(a.Name.Namespace) ?? "", a.Name.LocalName, a.Name.NamespaceName, a.Value);
                }
            }
            var merged = false;
            var data = false;
            var dimension = false;
            foreach (var e in xml.Elements())
            {
                if (!dimension && e.Name.LocalName != "sheetPr")
                {
                    w.WriteStartElement("dimension", ns);
                    w.WriteAttributeString("ref", extent);
                    w.WriteEndElement();
                    dimension = true;
                }
                if (e.Name.LocalName == "sheetData")
                {
                    WriteColumns(w, s, ns);
                    WriteRows(w, s, ns, spills);
                    data = true;
                    continue;
                }
                if (data && !merged && Sheet.ComesAfter(Sheet.KindOf(e), "mergeCells"))
                {
                    WriteMerges(w, s, ns);
                    merged = true;
                }
                if (e.Name.LocalName == "sheetViews")
                {
                    var views = new XElement(e);
                    foreach (var v in views.Elements())
                    {
                        v.SetAttributeValue("tabSelected", selected ? 1 : null);
                    }
                    if (s.LastView is { } last && views.Elements().FirstOrDefault() is { } view)
                    {
                        SheetWindow.SetPlace(s, view, last);
                    }
                    views.WriteTo(w);
                    continue;
                }
                if (e.Name.LocalName == "sheetFormatPr")
                {
                    WriteFormat(w, s, e);
                    continue;
                }
                OoxmlPackage.Proper(e).WriteTo(w);
            }
            if (!merged)
            {
                WriteMerges(w, s, ns);
            }
            w.WriteEndElement();
        }
    }

    private static void WriteFormat(XmlWriter w, Sheet s, XElement e)
    {
        var format = new XElement(e);
        int rows = s.Cells.Rows().Select(r => r.Data.Props.Outline).DefaultIfEmpty(0).Max(), cols = s.Columns.Select(c => c.Outline).DefaultIfEmpty(0).Max();
        format.SetAttributeValue("outlineLevelRow", rows > 0 ? rows : null);
        format.SetAttributeValue("outlineLevelCol", cols > 0 ? cols : null);
        format.WriteTo(w);
    }

    private static Area Extent(Sheet s)
    {
        int top = int.MaxValue, left = int.MaxValue;
        foreach (var (row, data) in s.Cells.Rows())
        {
            if (data.Count > 0)
            {
                top = Math.Min(top, row);
                left = Math.Min(left, data.ColAt(0));
            }
        }
        var used = s.UsedArea;
        return new Area(Math.Min(top, used.Row2), Math.Min(left, used.Col2), used.Row2, used.Col2);
    }

    private static void WriteColumns(XmlWriter w, Sheet s, string ns)
    {
        if (s.Columns.Count == 0)
        {
            return;
        }
        w.WriteStartElement("cols", ns);
        foreach (var c in s.Columns)
        {
            w.WriteStartElement("col", ns);
            w.WriteAttributeString("min", Text(c.First + 1));
            w.WriteAttributeString("max", Text(c.Last + 1));
            w.WriteAttributeString("width", (c.Width ?? s.DefaultColWidth).ToString("R", CultureInfo.InvariantCulture));
            if (c.Style is { } style)
            {
                w.WriteAttributeString("style", Text(style));
            }
            if (c.Hidden)
            {
                w.WriteAttributeString("hidden", "1");
            }
            if (c.Outline > 0)
            {
                w.WriteAttributeString("outlineLevel", Text(c.Outline));
            }
            if (c.CustomWidth)
            {
                w.WriteAttributeString("customWidth", "1");
            }
            Rest(w, s, c.Attributes);
            w.WriteEndElement();
        }
        w.WriteEndElement();
    }

    private static void WriteMerges(XmlWriter w, Sheet s, string ns)
    {
        if (s.Merges.Count == 0)
        {
            return;
        }
        w.WriteStartElement("mergeCells", ns);
        w.WriteAttributeString("count", Text(s.Merges.Count));
        foreach (var m in s.Merges)
        {
            w.WriteStartElement("mergeCell", ns);
            w.WriteAttributeString("ref", A1.Range(m));
            w.WriteEndElement();
        }
        w.WriteEndElement();
    }

    private static string Text(int n) => n.ToString(CultureInfo.InvariantCulture);

    private static void Rest(XmlWriter w, Sheet s, IReadOnlyList<XAttribute>? attributes)
    {
        foreach (var a in attributes ?? [])
        {
            w.WriteAttributeString(a.Name.NamespaceName.Length == 0 ? "" : s.Xml.GetPrefixOfNamespace(a.Name.Namespace) ?? "x0", a.Name.LocalName, a.Name.NamespaceName, a.Value);
        }
    }

    private void WriteRows(XmlWriter w, Sheet s, string ns, List<(int Row, int Col, CellValue Value)> spills)
    {
        w.WriteStartElement("sheetData", ns);
        var text = new CellText(w);
        var next = 0;
        foreach (var (row, data) in s.Cells.Rows())
        {
            while (next < spills.Count && spills[next].Row < row)
            {
                Row(spills[next].Row, null);
            }
            if (!data.IsEmpty || next < spills.Count && spills[next].Row == row)
            {
                Row(row, data);
            }
        }
        while (next < spills.Count)
        {
            Row(spills[next].Row, null);
        }
        text.Flush();
        w.WriteEndElement();

        void Row(int row, RowData? data)
        {
            MayGoOn();
            var p = data?.Props ?? RowProps.Default;
            if (p == RowProps.Default)
            {
                text.Add("<row r=\"").Add(row + 1).Add("\">");
                Cells(row, data);
                text.Add("</row>").Rest();
                return;
            }
            text.Flush();
            w.WriteStartElement("row", ns);
            w.WriteAttributeString("r", Text(row + 1));
            if (p.Style is { } style)
            {
                w.WriteAttributeString("s", Text(style));
                w.WriteAttributeString("customFormat", "1");
            }
            if (p.Height is { } height)
            {
                w.WriteAttributeString("ht", height.ToString("R", CultureInfo.InvariantCulture));
            }
            if (p.Hidden)
            {
                w.WriteAttributeString("hidden", "1");
            }
            if (p.CustomHeight)
            {
                w.WriteAttributeString("customHeight", "1");
            }
            if (p.Outline > 0)
            {
                w.WriteAttributeString("outlineLevel", Text(p.Outline));
            }
            Rest(w, s, p.Attributes);
            Cells(row, data);
            text.Flush();
            w.WriteEndElement();
        }

        void Cells(int row, RowData? data)
        {
            for (var i = 0; data is not null && i < data.Count; i++)
            {
                var col = data.ColAt(i);
                while (next < spills.Count && spills[next].Row == row && spills[next].Col < col)
                {
                    Spill(row, spills[next].Col, 0);
                }
                var cell = data.CellAt(i);
                if (next < spills.Count && spills[next].Row == row && spills[next].Col == col)
                {
                    Spill(row, col, cell.Style);
                    continue;
                }
                if (!WriteText(text, row, col, cell))
                {
                    text.Flush();
                    WriteCell(w, s, ns, row, col, cell);
                }
            }
            while (next < spills.Count && spills[next].Row == row)
            {
                Spill(row, spills[next].Col, 0);
            }
        }

        void Spill(int row, int col, int style)
        {
            text.Flush();
            w.WriteStartElement("c", ns);
            w.WriteAttributeString("r", A1.Cell(row, col));
            if (style > 0)
            {
                w.WriteAttributeString("s", Text(style));
            }
            WriteValue(w, ns, spills[next].Value, null, null);
            w.WriteEndElement();
            next++;
        }
    }

    /// <summary>Writes a cell when it is one of the usual kind; otherwise nothing at all.</summary>
    private bool WriteText(CellText text, int row, int col, Cell cell)
    {
        if (cell.Extra is not null)
        {
            return false;
        }
        var value = cell.Value;
        string? formula = null, result = null;
        if (cell.Formula is { } f)
        {
            if (f.Kind != FormulaKind.Normal || f.Attributes is not null || f.IsLeftToExcel || value is { IsError: true, Error: ErrorCode.Circular } || !CellText.IsPlain(formula = f.FileText(row, col)))
            {
                return false;
            }
            if (value.IsText && ((result = XText.Encode(value.Text)).Length == 0 || !CellText.IsPlain(result) || char.IsWhiteSpace(result[0]) || char.IsWhiteSpace(result[^1])))
            {
                return false;
            }
        }
        if (value.IsError)
        {
            return false;
        }
        text.Add("<c r=\"").Place(row, col);
        if (cell.Style > 0)
        {
            text.Add("\" s=\"").Add(cell.Style);
        }
        text.Add(value.Kind switch { ValueKind.Text => formula is null ? "\" t=\"s" : "\" t=\"str", ValueKind.Bool => "\" t=\"b", _ => "" });
        if (formula is null && value.IsEmpty)
        {
            text.Add("\" />");
            return true;
        }
        text.Add("\">");
        if (formula is not null)
        {
            text.Add("<f>").Add(formula).Add("</f>");
        }
        switch (value.Kind)
        {
            case ValueKind.Number:
                text.Add("<v>").Add(value.Number).Add("</v>");
                break;
            case ValueKind.Text when formula is not null:
                text.Add("<v>").Add(result).Add("</v>");
                break;
            case ValueKind.Text:
                text.Add("<v>").Add(_strings.Index(value.Text, null)).Add("</v>");
                break;
            case ValueKind.Bool:
                text.Add(value.Bool ? "<v>1</v>" : "<v>0</v>");
                break;
        }
        text.Add("</c>");
        return true;
    }

    private void WriteCell(XmlWriter w, Sheet s, string ns, int row, int col, Cell cell)
    {
        w.WriteStartElement("c", ns);
        w.WriteAttributeString("r", A1.Cell(row, col));
        if (cell.Style > 0)
        {
            w.WriteAttributeString("s", Text(cell.Style));
        }
        if (cell.Formula is { Kind: FormulaKind.Dynamic } && _dynamicMark > 0)
        {
            w.WriteAttributeString("cm", Text(_dynamicMark));
        }
        Rest(w, s, cell.Extra?.Attributes);
        WriteValue(w, ns, cell.Value, cell.Extra?.Rich, cell.Formula is { } f ? () => WriteFormula(w, s, ns, row, col, f, cell.Value) : null);
        foreach (var e in cell.Extra?.Elements ?? [])
        {
            e.WriteTo(w);
        }
        w.WriteEndElement();
    }

    private void WriteValue(XmlWriter w, string ns, CellValue v, XElement? rich, Action? formula)
    {
        string? type = null, text = null;
        switch (v.Kind)
        {
            case ValueKind.Number:
                text = v.Number.ToString("R", CultureInfo.InvariantCulture);
                break;
            case ValueKind.Text when formula is not null:
                (type, text) = ("str", XText.Encode(v.Text));
                break;
            case ValueKind.Text:
                (type, text) = ("s", Text(_strings.Index(v.Text, rich)));
                break;
            case ValueKind.Bool:
                (type, text) = ("b", v.Bool ? "1" : "0");
                break;
            case ValueKind.Error:
                // The newer errors have no name in the file format; Excel itself writes #VALUE! for them. A circular formula gives 0 there.
                (type, text) = v.Error switch
                {
                    ErrorCode.Circular => (null, "0"),
                    <= ErrorCode.GettingData => ("e", Errors.Name(v.Error)),
                    _ => ("e", "#VALUE!"),
                };
                break;
        }
        if (type is not null)
        {
            w.WriteAttributeString("t", type);
        }
        formula?.Invoke();
        if (text is not null)
        {
            w.WriteStartElement("v", ns);
            if (type == "str" && text.Length > 0 && (char.IsWhiteSpace(text[0]) || char.IsWhiteSpace(text[^1])))
            {
                w.WriteAttributeString("xml", "space", null, "preserve");
            }
            w.WriteString(text);
            w.WriteEndElement();
        }
    }

    /// <summary>What the Excel of 2024 can calculate with.</summary>
    private static readonly string[] CalculationFeatures = ["RD", "Single", "FV", "CNMTM", "LET_WF", "LAMBDA_WF", "ARRAYTEXT_WF"];

    /// <summary>
    /// Excel takes the results in a file as they are only when the file says that it was calculated the way this Excel does it: by the kind of file, the number of that way, and the list of what was known.
    /// Where one of them is missing it works everything out (measured: excel/newest.ps1), and one that does not know GROUPBY puts #NAME? in its place. The Excel of Microsoft 365 knows more than is
    /// listed here, and so works everything out itself. What has to be worked out in any case has the sign "ca" (<see cref="Formula.IsLeftToExcel"/>).
    /// </summary>
    private static void SayWhoCalculated(XElement workbook, XElement calc)
    {
        XNamespace n = Sheet.Ns, f = "http://schemas.microsoft.com/office/spreadsheetml/2018/calcfeatures";
        const string id = "{B58B0392-4F1F-4190-BB64-5DF3571DCE5F}";
        calc.SetAttributeValue("calcId", 191029);
        if (workbook.Element(n + "fileVersion") is null)
        {
            Place(workbook, new XElement(n + "fileVersion", new XAttribute("appName", "xl"), new XAttribute("lastEdited", 7), new XAttribute("lowestEdited", 7)));
        }
        var more = workbook.Element(n + "extLst") is { } there ? new XElement(there) : new XElement(n + "extLst");
        if (!more.Elements().Any(e => string.Equals((string?)e.Attribute("uri"), id, StringComparison.OrdinalIgnoreCase)))
        {
            more.Add(new XElement(n + "ext", new XAttribute("uri", id), new XAttribute(XNamespace.Xmlns + "xcalcf", f.NamespaceName),
                new XElement(f + "calcFeatures", CalculationFeatures.Select(x => new XElement(f + "feature", new XAttribute("name", "microsoft.com:" + x))))));
            Place(workbook, more);
        }
    }

    private static void WriteFormula(XmlWriter w, Sheet s, string ns, int row, int col, Formula f, CellValue value)
    {
        w.WriteStartElement("f", ns);
        if (f is { Kind: FormulaKind.DataTable, Tree: not null })
        {
            foreach (var (name, said) in DataTables.Attributes(f))
            {
                w.WriteAttributeString(name, said);
            }
            Rest(w, s, f.Attributes);
            w.WriteEndElement();
            return;
        }
        // What the signs of a grouping say of its results is told anew every time: those that stood in the file were about the results of then.
        var others = Calculator.HasGrouping(f) ? f.Attributes?.Where(a => a.Name.LocalName is not ("ca" or "aca")).ToList() : f.Attributes;
        var hasSigns = others?.Any(a => a.Name.LocalName is "ca" or "aca") == true;
        if (f.Kind is FormulaKind.Array or FormulaKind.Dynamic)
        {
            w.WriteAttributeString("t", "array");
            var area = f.Kind == FormulaKind.Array ? f.ArrayArea : f.Filled;
            w.WriteAttributeString("ref", A1.Range(area ?? Area.Of(row, col)));
            if (hasSigns)
            {
            }
            else if (Calculator.IsKeptGrouping(f))
            {
                Kept();
            }
            else if (f.IsLeftToExcel || value is { IsError: true, Error: ErrorCode.Spill or ErrorCode.Circular })
            {
                // As Excel itself writes a formula that has no room.
                w.WriteAttributeString("aca", "1");
                w.WriteAttributeString("ca", "1");
            }
        }
        else if (!hasSigns && Calculator.IsKeptGrouping(f))
        {
            Kept();
        }
        else if (!hasSigns && (f.IsLeftToExcel || value is { IsError: true, Error: ErrorCode.Circular }))
        {
            w.WriteAttributeString("ca", "1");
        }
        Rest(w, s, others);
        w.WriteString(OoxmlPackage.Proper(f.FileText(row, col)));
        w.WriteEndElement();

        // The same two signs the other way round: to Excel that is all the same, and this program knows by it that the results are those of Excel (Calculator.GroupingsLoaded).
        void Kept()
        {
            w.WriteAttributeString("ca", "1");
            w.WriteAttributeString("aca", "1");
        }
    }

    // ---- Dynamic arrays ----

    /// <summary>The number of the cell mark for dynamic arrays; the part that explains it is made when it is missing.</summary>
    private int DynamicMark()
    {
        XNamespace n = Sheet.Ns, xda = "http://schemas.microsoft.com/office/spreadsheetml/2017/dynamicarray";
        var part = _package.RelOfKind(_main, "sheetMetadata")?.Target;
        var xml = part is null ? null : _package.Xml(part);
        if (XlsxReader.DynamicMarks(xml) is { Count: > 0 } marks)
        {
            return marks.Min();
        }
        xml ??= new XElement(n + "metadata", new XAttribute(XNamespace.Xmlns + "xda", xda));
        XElement Group(string name, params string[] after)
        {
            if (xml.Elements(n + name).FirstOrDefault(e => name != "futureMetadata") is { } e)
            {
                return e;
            }
            e = new XElement(n + name);
            if (xml.Elements().LastOrDefault(x => after.Contains(x.Name.LocalName)) is { } last)
            {
                last.AddAfterSelf(e);
            }
            else
            {
                xml.AddFirst(e);
            }
            return e;
        }
        void Count(XElement e) => e.SetAttributeValue("count", e.Elements().Count());

        var types = Group("metadataTypes");
        types.Add(new XElement(n + "metadataType", new XAttribute("name", "XLDAPR"), new XAttribute("minSupportedVersion", 120000),
            new[] { "copy", "pasteAll", "pasteValues", "merge", "splitFirst", "rowColShift", "clearFormats", "clearComments", "assign", "coerce", "cellMeta" }.Select(a => new XAttribute(a, 1))));
        Count(types);
        var future = Group("futureMetadata", "metadataTypes", "metadataStrings", "mdxMetadata", "futureMetadata");
        future.SetAttributeValue("name", "XLDAPR");
        future.Add(new XElement(n + "bk", new XElement(n + "extLst", new XElement(n + "ext", new XAttribute("uri", "{bdbb8cdc-fa1e-496e-a857-3c3f30c029c3}"),
            new XElement(xda + "dynamicArrayProperties", new XAttribute(XNamespace.Xmlns + "xda", xda), new XAttribute("fDynamic", 1), new XAttribute("fCollapsed", 0))))));
        Count(future);
        var cells = Group("cellMetadata", "metadataTypes", "metadataStrings", "mdxMetadata", "futureMetadata");
        cells.Add(new XElement(n + "bk", new XElement(n + "rc", new XAttribute("t", types.Elements().Count()), new XAttribute("v", 0))));
        Count(cells);
        if (part is null)
        {
            part = "xl/metadata.xml";
            _package.AddRel(_main, Office + "sheetMetadata", part);
        }
        _package.Set(part, xml, Types + "sheetMetadata+xml");
        return cells.Elements().Count();
    }

    // ---- A new file ----

    internal static OoxmlPackage NewPackage()
    {
        var p = OoxmlPackage.Create();
        const string app = "http://schemas.openxmlformats.org/officeDocument/2006/extended-properties";
        XNamespace cp = "http://schemas.openxmlformats.org/package/2006/metadata/core-properties", terms = "http://purl.org/dc/terms/", xsi = "http://www.w3.org/2001/XMLSchema-instance";
        p.Set("xl/workbook.xml", new XElement(Sheet.Ns + "workbook", new XAttribute(XNamespace.Xmlns + "r", Sheet.RelNs)), Types + "sheet.main+xml");
        p.AddRel("", Office + "officeDocument", "xl/workbook.xml");
        p.Set("xl/theme/theme1.xml", Encoding.UTF8.GetBytes(OfficeTheme.Xml), "application/vnd.openxmlformats-officedocument.theme+xml");
        p.AddRel("xl/workbook.xml", Office + "theme", "xl/theme/theme1.xml");
        p.Set("docProps/core.xml", new XElement(cp + "coreProperties", new XAttribute(XNamespace.Xmlns + "cp", cp), new XAttribute(XNamespace.Xmlns + "dcterms", terms), new XAttribute(XNamespace.Xmlns + "xsi", xsi),
            new XElement(terms + "created", new XAttribute(xsi + "type", "dcterms:W3CDTF"), DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture))), "application/vnd.openxmlformats-package.core-properties+xml");
        p.AddRel("", "http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties", "docProps/core.xml");
        p.Set("docProps/app.xml", new XElement(XName.Get("Properties", app), new XElement(XName.Get("Application", app), Application)), "application/vnd.openxmlformats-officedocument.extended-properties+xml");
        p.AddRel("", Office + "extended-properties", "docProps/app.xml");
        return p;
    }
}

/// <summary>The colours and fonts new workbooks refer to; without this part Excel would fall back to the look of 2007.</summary>
internal static class OfficeTheme
{
    private static string Color(string name, string hex) => $"<a:{name}><a:srgbClr val=\"{hex}\"/></a:{name}>";

    private const string Fill = "<a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill>";

    public static readonly string Xml = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\r\n<a:theme xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" name=\"Office\"><a:themeElements><a:clrScheme name=\"Office\">"
        + "<a:dk1><a:sysClr val=\"windowText\" lastClr=\"000000\"/></a:dk1><a:lt1><a:sysClr val=\"window\" lastClr=\"FFFFFF\"/></a:lt1>"
        + Color("dk2", "44546A") + Color("lt2", "E7E6E6") + Color("accent1", "4472C4") + Color("accent2", "ED7D31") + Color("accent3", "A5A5A5") + Color("accent4", "FFC000") + Color("accent5", "5B9BD5") + Color("accent6", "70AD47")
        + Color("hlink", "0563C1") + Color("folHlink", "954F72") + "</a:clrScheme><a:fontScheme name=\"Office\"><a:majorFont><a:latin typeface=\"Calibri Light\"/><a:ea typeface=\"\"/><a:cs typeface=\"\"/></a:majorFont>"
        + "<a:minorFont><a:latin typeface=\"Calibri\"/><a:ea typeface=\"\"/><a:cs typeface=\"\"/></a:minorFont></a:fontScheme><a:fmtScheme name=\"Office\"><a:fillStyleLst>" + Fill + Fill + Fill + "</a:fillStyleLst><a:lnStyleLst>"
        + "<a:ln w=\"6350\">" + Fill + "</a:ln><a:ln w=\"12700\">" + Fill + "</a:ln><a:ln w=\"19050\">" + Fill + "</a:ln></a:lnStyleLst><a:effectStyleLst><a:effectStyle><a:effectLst/></a:effectStyle><a:effectStyle><a:effectLst/></a:effectStyle>"
        + "<a:effectStyle><a:effectLst/></a:effectStyle></a:effectStyleLst><a:bgFillStyleLst>" + Fill + Fill + Fill + "</a:bgFillStyleLst></a:fmtScheme></a:themeElements></a:theme>";
}
