// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Matrix.Common.Files;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Charts;
using Matrix.Sheets.Files.Binary;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;
using Matrix.Sheets.Shapes;

namespace Matrix.Sheets.Files;

/// <summary>
/// Opens Excel's files (.xlsx, .xlsm, .xltx, .xltm). Cells, columns, merged areas, formats, names and tables become objects;
/// everything else stays XML or bytes and goes back into the file untouched.
/// </summary>
public sealed class XlsxReader
{
    private const string StrictBase = "http://purl.oclc.org/ooxml/";

    private readonly OoxmlPackage _package;
    private readonly Workbook _book;
    private readonly HashSet<string> _notices = [];
    private readonly List<Formula> _withoutResult = [];
    private readonly Dictionary<string, IReadOnlyList<XAttribute>> _attributes = [];
    private readonly Dictionary<int, Cell> _blanks = [];

    // Long lists say the same thing again and again: what repeats is kept in memory once. The cells of the row being read
    // are collected here and put in together; the lines of a list have the same columns, too.
    private Cell?[] _textCells = [];
    private readonly Cell?[] _numberCells = new Cell?[4096];
    private Node?[] _trees = [];
    private int[] _rowCols = new int[16];
    private Cell[] _rowCells = new Cell[16];
    private int _inRow;
    private int[] _sameCols = [];
    private SharedStrings _strings = new();
    private HashSet<int> _dynamic = [];

    /// <summary>Set when a written file is only compared with the workbook it was made from.</summary>
    private readonly SheetCheck? _against;

    private XlsxReader(OoxmlPackage package, CultureInfo culture, SheetCheck? against = null)
    {
        _package = package;
        _against = against;
        _book = new Workbook(culture) { Package = package };
    }

    public static Workbook Read(byte[] bytes, CultureInfo culture) => Read(OoxmlPackage.Read(bytes), culture);

    /// <summary>
    /// Compares the cells of a written file with those of the workbook it was made from, and returns what else is in it: a
    /// workbook without cells. Null when the cells stand in the file in a way that cannot be compared in passing.
    /// </summary>
    internal static Workbook? Compare(byte[] bytes, Workbook book)
    {
        try
        {
            return new XlsxReader(OoxmlPackage.Read(bytes), book.Culture, new SheetCheck(book)).Read();
        }
        catch (UnusualSheetException)
        {
            return null;
        }
    }

    internal static Workbook Read(OoxmlPackage package, CultureInfo culture)
    {
        if (BinaryWorkbook.IsOne(package))
        {
            return BinaryWorkbook.Read(package, culture);
        }
        try
        {
            return new XlsxReader(package, culture).Read();
        }
        catch (Exception e) when (e is XmlException or FormatException or OverflowException or InvalidCastException)
        {
            throw new FileOpenException(OpenProblem.Damaged, e.Message, e);
        }
    }

    private Workbook Read()
    {
        if (_package.MainPart is not { } main || !_package.Has(main))
        {
            throw new FileOpenException(OpenProblem.NotKnown, "no main part");
        }
        var type = _package.TypeOf(main) ?? "";
        if (!type.Contains("spreadsheet", StringComparison.OrdinalIgnoreCase) && !type.Contains("ms-excel", StringComparison.OrdinalIgnoreCase))
        {
            throw new FileOpenException(OpenProblem.NotKnown, "not a workbook: " + type);
        }
        if (_package.Xml(main)!.Name.NamespaceName.StartsWith(StrictBase, StringComparison.Ordinal))
        {
            _notices.Add("strict");
            MakeTransitional();
        }
        var xml = _package.Xml(main)!;
        _book.Xml = xml;
        var n = xml.Name.Namespace;
        _book.Date1904 = Sheet.Flag(xml.Element(n + "workbookPr"), "date1904", false);
        _strings = SharedStrings.Read(_package, _package.RelOfKind(main, "sharedStrings")?.Target);
        _book.Strings = _strings;
        _book.Styles = new StyleTable(Optional(main, "styles"), Optional(main, "theme"), Optional(main, "FeaturePropertyBag"));
        _dynamic = DynamicMarks(Optional(main, "sheetMetadata"));

        foreach (var e in xml.Element(n + "sheets")?.Elements() ?? [])
        {
            var rel = _package.Rel(main, (string?)e.Attribute(Sheet.RelNs + "id"));
            var worksheet = rel?.Kind == "worksheet";
            var sheet = new Sheet(_book, (string?)e.Attribute("name") ?? "Sheet" + (_book.Sheets.Count + 1), worksheet)
            {
                SheetId = (int?)e.Attribute("sheetId") ?? 0,
                State = (string?)e.Attribute("state") switch { "hidden" => SheetState.Hidden, "veryHidden" => SheetState.VeryHidden, _ => SheetState.Visible },
                Part = rel?.Target,
            };
            _book.Sheets.Add(sheet);
        }
        if (_book.Sheets.Count == 0)
        {
            throw new FileOpenException(OpenProblem.Damaged, "no sheets");
        }
        ReadNames(xml.Element(n + "definedNames"));
        foreach (var sheet in _book.Sheets)
        {
            if (sheet.Part is null || !_package.Has(sheet.Part))
            {
                throw new FileOpenException(OpenProblem.Damaged, "the sheet \"" + sheet.Name + "\" is missing from the file");
            }
            if (!sheet.IsWorksheet)
            {
                sheet.Xml = _package.Xml(sheet.Part)!;
                if (sheet.Xml.Name.LocalName != "chartsheet")
                {
                    _notices.Add("otherSheets");
                }
                continue;
            }
            ReadSheet(sheet);
            _against?.End();
        }
        var tables = new List<TableInfo>();
        foreach (var sheet in _book.Sheets.Where(s => s.IsWorksheet))
        {
            foreach (var rel in _package.Rels(sheet.Part!).Where(r => r.Kind == "table" && !r.External))
            {
                if (_package.Xml(rel.Target) is { } table)
                {
                    tables.Add(new TableInfo(rel.Target, sheet, table));
                }
            }
        }
        _book.Tables = tables;
        if (_against is not null)
        {
            return _book;
        }
        Look(main);

        _book.Calculator.IsBeingRead = true;
        var full = Sheet.Flag(xml.Element(n + "calcPr"), "fullCalcOnLoad", false);
        if (full && !IsOwn())
        {
            if (!_book.Others.IsEmpty || _hasGroupings)
            {
                // Before anything is worked out: the results that stand in the file show whether it has kept enough of the other workbooks, and how its Excel groups.
                _book.Calculator.Load(_withoutResult, IsOwn());
                _book.Calculator.LearnOthers();
                _book.Calculator.LearnGroupings();
            }
            // Written by a program that asks for working everything out.
            _book.Calculator.RecalculateAll();
        }
        else
        {
            _book.Calculator.Load(_withoutResult, IsOwn());
            _book.Calculator.LearnOthers();
            _book.Calculator.LearnGroupings();
            _book.Calculator.Recalculate();
        }
        _book.Calculator.IsBeingRead = false;
        _book.Notices = [.. _notices];
        return _book;
    }

    private XElement? Optional(string main, string kind) => _package.RelOfKind(main, kind) is { } r ? _package.Xml(r.Target) : null;

    /// <summary>This program asks Excel to recalculate; its own results need no second working out.</summary>
    private bool IsOwn() => _package.RelOfKind("", "extended-properties") is { } r && (string?)_package.Xml(r.Target)?.Elements().FirstOrDefault(e => e.Name.LocalName == "Application") == XlsxWriter.Application;

    /// <summary>The numbers of the cell marks that mean "a dynamic array".</summary>
    internal static HashSet<int> DynamicMarks(XElement? metadata)
    {
        var marks = new HashSet<int>();
        if (metadata is null)
        {
            return marks;
        }
        var n = metadata.Name.Namespace;
        var types = metadata.Element(n + "metadataTypes")?.Elements().Select(e => (string?)e.Attribute("name")).ToList() ?? [];
        var i = 0;
        foreach (var bk in metadata.Element(n + "cellMetadata")?.Elements() ?? [])
        {
            i++;
            if (bk.Elements().Any(rc => (int?)rc.Attribute("t") is { } t && t >= 1 && t <= types.Count && types[t - 1] == "XLDAPR"))
            {
                marks.Add(i);
            }
        }
        return marks;
    }

    private void ReadNames(XElement? names)
    {
        var list = new List<DefinedName>();
        foreach (var e in names?.Elements() ?? [])
        {
            var scope = (int?)e.Attribute("localSheetId") is { } i && i >= 0 && i < _book.Sheets.Count ? _book.Sheets[i] : null;
            list.Add(DefinedName.From((string?)e.Attribute("name") ?? "", scope, e.Value) with { Attributes = [.. e.Attributes().Where(a => a.Name.LocalName is not ("name" or "localSheetId"))] });
        }
        _book.Names = list;
    }

    // ---- A sheet ----

    private void ReadSheet(Sheet sheet)
    {
        var before = _withoutResult.Count;
        _against?.Begin(sheet);
        try
        {
            var rows = new RowReader(this, sheet);
            using var r = OoxmlPackage.Reader(new SheetScanner(_package.Open(sheet.Part!)!, rows));
            ReadSheet(sheet, r, rows);
            if (rows.IsTaken)
            {
                return;
            }
        }
        catch (UnusualSheetException)
        {
        }
        // The quick way does not know everything a file may hold; what it has read so far is thrown away.
        _withoutResult.RemoveRange(before, _withoutResult.Count - before);
        sheet.Cells.Clear();
        _against?.Begin(sheet);
        _inRow = 0;
        using var all = _package.Reader(sheet.Part!)!;
        ReadSheet(sheet, all, new RowReader(this, sheet));
    }

    private void ReadSheet(Sheet sheet, XmlReader r, RowReader rows)
    {
        r.MoveToContent();
        var root = new XElement(XName.Get(r.LocalName, r.NamespaceURI));
        if (r.MoveToFirstAttribute())
        {
            do
            {
                root.Add(Attribute(r));
            }
            while (r.MoveToNextAttribute());
            r.MoveToElement();
        }
        sheet.Xml = root;
        if (r.IsEmptyElement)
        {
            return;
        }
        r.Read();
        while (!r.EOF && r.NodeType != XmlNodeType.EndElement)
        {
            if (r.NodeType != XmlNodeType.Element)
            {
                r.Read();
                continue;
            }
            if (r.NamespaceURI == root.Name.NamespaceName)
            {
                switch (r.LocalName)
                {
                    case "sheetData":
                        root.Add(new XElement(root.Name.Namespace + "sheetData"));
                        rows.Read(r);
                        continue;
                    case "cols":
                        sheet.Columns = ReadColumns(OoxmlPackage.Element(r));
                        continue;
                    case "mergeCells":
                        sheet.Merges = ReadMerges(OoxmlPackage.Element(r));
                        continue;
                    case "dimension":
                        r.Skip();
                        continue;
                }
            }
            root.Add(r.NodeType == XmlNodeType.Element ? OoxmlPackage.Element(r) : XNode.ReadFrom(r));
        }
        if (root.Element(root.Name.Namespace + "sheetData") is null)
        {
            sheet.Xml = Sheet.With(root, "sheetData", new XElement(root.Name.Namespace + "sheetData"));
        }
    }

    private static XAttribute Attribute(XmlReader r) =>
        r.Prefix == "xmlns" ? new XAttribute(XNamespace.Xmlns + r.LocalName, r.Value) : r.Prefix.Length == 0 && r.LocalName == "xmlns" ? new XAttribute("xmlns", r.Value) : new XAttribute(XName.Get(r.LocalName, r.NamespaceURI), r.Value);

    private static List<ColSpan> ReadColumns(XElement cols)
    {
        var list = new List<ColSpan>();
        foreach (var c in cols.Elements())
        {
            int first = ((int?)c.Attribute("min") ?? 1) - 1, last = ((int?)c.Attribute("max") ?? 1) - 1;
            last = Math.Min(last, A1.MaxCols - 1);
            if (first < 0 || last < first || list.Count > 0 && list[^1].Last >= first)
            {
                continue;
            }
            var rest = c.Attributes().Where(a => a.Name.LocalName is not ("min" or "max" or "width" or "style" or "hidden" or "outlineLevel" or "customWidth")).ToList();
            list.Add(new ColSpan(first, last)
            {
                Width = Number((string?)c.Attribute("width")),
                Style = (int?)c.Attribute("style") is > 0 and var s ? s : null,
                Hidden = Sheet.Flag(c, "hidden", false),
                CustomWidth = Sheet.Flag(c, "customWidth", false),
                Outline = (int?)c.Attribute("outlineLevel") ?? 0,
                Attributes = rest.Count > 0 ? rest : null,
            });
        }
        return list;
    }

    private static List<Area> ReadMerges(XElement merges)
    {
        var list = new List<Area>();
        foreach (var m in merges.Elements())
        {
            if (A1.TryRange((string?)m.Attribute("ref") ?? "", out var a) && !a.IsSingle)
            {
                list.Add(a);
            }
        }
        return list;
    }

    private static double? Number(string? s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : null;

    private sealed class SharedFormula
    {
        public Node? Tree;
        public string Text = "";
    }

    /// <summary>What an "f" element says beside its text.</summary>
    private struct FormulaHead()
    {
        public string Type = "normal";
        public string Number = "";
        public Area? Area;
        public List<XAttribute>? Rest;
        public List<XAttribute>? All;

        public void Add(string name, string value, Func<XAttribute> attribute)
        {
            (All ??= []).Add(attribute());
            switch (name)
            {
                case "t":
                    Type = value;
                    break;
                case "ref":
                    Area = A1.TryRange(value, out var a) ? a : null;
                    break;
                case "si":
                    Number = value;
                    break;
                case "space":
                    break;
                default:
                    (Rest ??= []).Add(attribute());
                    break;
            }
        }
    }

    /// <summary>What a "row" element says beside its number.</summary>
    private struct RowHead
    {
        public double? Height;
        public bool Custom, Hidden, Format;
        public int? Style;
        public int Outline;
        public List<XAttribute>? Rest;

        public readonly bool IsPlain => Height is null && !Custom && !Hidden && !Format && Outline == 0 && Rest is null;
    }

    /// <summary>The rows of one sheet, whichever way they are read.</summary>
    private sealed class RowReader(XlsxReader reader, Sheet sheet) : SheetScanner.IReceiver
    {
        private readonly Dictionary<string, SharedFormula> _shared = [];
        private readonly List<(int Row, int Col, Formula Formula)> _arrays = [];
        private int _row = -1;
        private int _col = -1;

        private static readonly List<ScannedAttribute> None = [];

        /// <summary>The list of rows was where it belongs.</summary>
        public bool IsTaken { get; private set; }

        // ---- From the scanner ----

        void SheetScanner.IReceiver.Row(int number, List<ScannedAttribute> attributes)
        {
            var head = default(RowHead);
            foreach (var (name, value) in attributes)
            {
                Head(ref head, name, value, () => new XAttribute(name, value));
            }
            Begin(number >= 0 ? number : _row + 1, head);
        }

        void SheetScanner.IReceiver.Cell(in ScannedCell c)
        {
            if (c.Row >= 0 && c.Row != _row)
            {
                throw new UnusualSheetException();
            }
            _col = c.Col >= 0 ? c.Col : _col + 1;
            if (_col >= A1.MaxCols)
            {
                throw new UnusualSheetException();
            }
            var style = c.Style < reader._book.Styles.Count ? c.Style : 0;
            if (c is { HasFormula: false, HasInline: false, Rest: null })
            {
                // Nearly every cell is one of these.
                if (c.Value.Length == 0 && (c.Type.Length == 0 || !c.HasValue))
                {
                    reader.Put(_col, reader.Blank(style));
                    return;
                }
                if ((c.Type.Length == 0 || c.Type.SequenceEqual("n"u8)) && double.TryParse(c.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number))
                {
                    reader.Put(_col, reader.Of(number, style));
                    return;
                }
                if (c.Type.SequenceEqual("s"u8) && int.TryParse(c.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var index) && reader._strings[index] is { Rich: null } common)
                {
                    reader.Put(_col, reader.OfText(index, common.Text, style));
                    return;
                }
            }
            var dynamic = false;
            List<XAttribute>? rest = null;
            foreach (var (name, value) in c.Rest ?? None)
            {
                if (name == "cm" && reader.IsDynamic(value))
                {
                    dynamic = true;
                }
                else
                {
                    (rest ??= []).Add(new XAttribute(name, value));
                }
            }
            Formula? formula = null;
            if (c.HasFormula)
            {
                var head = new FormulaHead();
                foreach (var (name, value) in c.FormulaAttributes ?? None)
                {
                    var space = name == "xml:space";
                    head.Add(space ? "space" : name, value, () => space ? new XAttribute(XNamespace.Xml + "space", value) : new XAttribute(name, value));
                }
                formula = Make(head, SheetScanner.Text(c.Formula), dynamic);
            }
            Finish(c.Type.Length == 0 ? "n" : SheetScanner.Text(c.Type), c.HasValue ? SheetScanner.Text(c.Value) : null, style, formula,
                c.HasInline ? new XElement(Sheet.Ns + "is", new XElement(Sheet.Ns + "t", SheetScanner.Text(c.Inline))) : null, rest, null);
        }

        void SheetScanner.IReceiver.EndRow() => reader.EndRow(sheet, _row);

        // ---- From the XML reader ----

        /// <summary>Reads the list of rows; it is empty when the scanner has gone ahead.</summary>
        public void Read(XmlReader r)
        {
            IsTaken = true;
            if (r.IsEmptyElement)
            {
                r.Read();
                return;
            }
            r.Read();
            while (!r.EOF && r.NodeType != XmlNodeType.EndElement)
            {
                Common.Editing.StopSign.Look();
                if (r.NodeType != XmlNodeType.Element || r.LocalName != "row")
                {
                    r.Skip();
                    continue;
                }
                ReadRow(r);
            }
            r.Read();
            // Cells that only show results of an array formula are not contents of their own.
            foreach (var (top, left, f) in reader._against is null ? _arrays : [])
            {
                if (f.ArrayArea is not { IsSingle: false } a || a.Row1 != top || a.Col1 != left || a.Count > ArrayVal.MaxCells)
                {
                    continue;
                }
                var results = new ArrayVal(a.Rows, a.Cols);
                foreach (var (x, y, cell) in sheet.Cells.In(a).ToList())
                {
                    if (x == top && y == left)
                    {
                        results[0, 0] = f.Result;
                    }
                    else if (cell.Formula is null)
                    {
                        results[x - top, y - left] = cell.Constant;
                        sheet.Cells.Set(x, y, cell.Style == 0 ? null : reader.Blank(cell.Style));
                    }
                }
                f.Results = results;
            }
        }

        private void ReadRow(XmlReader r)
        {
            var head = default(RowHead);
            var number = _row + 1;
            if (r.MoveToFirstAttribute())
            {
                do
                {
                    if (r.LocalName == "r" && r.Prefix.Length == 0)
                    {
                        number = int.Parse(r.Value, NumberStyles.None, CultureInfo.InvariantCulture) - 1;
                    }
                    else
                    {
                        Head(ref head, r.LocalName, r.Value, () => Attribute(r));
                    }
                }
                while (r.MoveToNextAttribute());
                r.MoveToElement();
            }
            Begin(number, head);
            if (r.IsEmptyElement)
            {
                r.Read();
                return;
            }
            r.Read();
            while (!r.EOF && r.NodeType != XmlNodeType.EndElement)
            {
                if (r.NodeType != XmlNodeType.Element || r.LocalName != "c")
                {
                    r.Skip();
                    continue;
                }
                ReadCell(r);
            }
            r.Read();
            reader.EndRow(sheet, _row);
        }

        private void ReadCell(XmlReader r)
        {
            string type = "n";
            string? value = null;
            var style = 0;
            var dynamic = false;
            List<XAttribute>? rest = null;
            List<XElement>? children = null;
            XElement? inline = null;
            Formula? formula = null;
            _col++;
            if (r.MoveToFirstAttribute())
            {
                do
                {
                    switch (r.LocalName)
                    {
                        case "r" when r.Prefix.Length == 0:
                            if (!A1.TryCell(r.Value, out var atRow, out _col) || atRow != _row)
                            {
                                throw new FileOpenException(OpenProblem.Damaged, "cell " + r.Value);
                            }
                            break;
                        case "s":
                            style = reader.Style(r.Value);
                            break;
                        case "t":
                            type = r.Value;
                            break;
                        case "cm" when reader.IsDynamic(r.Value):
                            dynamic = true;
                            break;
                        default:
                            (rest ??= []).Add(Attribute(r));
                            break;
                    }
                }
                while (r.MoveToNextAttribute());
                r.MoveToElement();
            }
            if (_col >= A1.MaxCols)
            {
                throw new FileOpenException(OpenProblem.Damaged, "too many columns");
            }
            if (r.IsEmptyElement)
            {
                r.Read();
            }
            else
            {
                r.Read();
                while (!r.EOF && r.NodeType != XmlNodeType.EndElement)
                {
                    if (r.NodeType != XmlNodeType.Element)
                    {
                        r.Read();
                        continue;
                    }
                    switch (r.LocalName)
                    {
                        case "v":
                            value = r.ReadElementContentAsString();
                            break;
                        case "f":
                            var head = new FormulaHead();
                            if (r.MoveToFirstAttribute())
                            {
                                do
                                {
                                    head.Add(r.LocalName, r.Value, () => Attribute(r));
                                }
                                while (r.MoveToNextAttribute());
                                r.MoveToElement();
                            }
                            formula = Make(head, r.ReadElementContentAsString(), dynamic);
                            break;
                        case "is":
                            inline = OoxmlPackage.Element(r);
                            break;
                        default:
                            (children ??= []).Add(OoxmlPackage.Element(r));
                            break;
                    }
                }
                r.Read();
            }
            Finish(type, value, style, formula, inline, rest, children);
        }

        // ---- Whichever way ----

        private void Head(ref RowHead head, string name, string value, Func<XAttribute> attribute)
        {
            switch (name)
            {
                case "spans" or "dyDescent":
                    break;
                case "ht":
                    head.Height = Number(value);
                    break;
                case "customHeight":
                    head.Custom = value is "1" or "true";
                    break;
                case "hidden":
                    head.Hidden = value is "1" or "true";
                    break;
                case "customFormat":
                    head.Format = value is "1" or "true";
                    break;
                case "s":
                    head.Style = reader.Style(value);
                    break;
                case "outlineLevel":
                    head.Outline = int.Parse(value, NumberStyles.None, CultureInfo.InvariantCulture);
                    break;
                default:
                    (head.Rest ??= []).Add(attribute());
                    break;
            }
        }

        private void Begin(int number, in RowHead head)
        {
            _row = number;
            _col = -1;
            if (_row is < 0 or >= A1.MaxRows)
            {
                throw new FileOpenException(OpenProblem.Damaged, "row " + (_row + 1));
            }
            if (!head.IsPlain && reader._against is null)
            {
                sheet.Cells.SetProps(_row, new RowProps { Height = head.Height, CustomHeight = head.Custom, Hidden = head.Hidden, Style = head.Format ? head.Style ?? 0 : null, Outline = head.Outline, Attributes = reader.Shared(head.Rest) });
            }
        }

        private void Finish(string type, string? value, int style, Formula? formula, XElement? inline, List<XAttribute>? rest, List<XElement>? children) =>
            reader.Finish(_col, type, value, style, formula, inline, rest, children);

        private Formula Make(in FormulaHead head, string text, bool dynamic) => reader.MakeFormula(_row, _col, head, text, dynamic, _shared, _arrays);
    }

    private bool IsDynamic(string mark) => int.TryParse(mark, NumberStyles.None, CultureInfo.InvariantCulture, out var i) && _dynamic.Contains(i);

    private Cell Blank(int style)
    {
        if (!_blanks.TryGetValue(style, out var cell))
        {
            _blanks[style] = cell = new Cell(CellValue.Empty, null, style);
        }
        return cell;
    }

    private void Put(int col, Cell cell)
    {
        if (_inRow == _rowCols.Length)
        {
            Array.Resize(ref _rowCols, _inRow * 2);
            Array.Resize(ref _rowCells, _inRow * 2);
        }
        _rowCols[_inRow] = col;
        _rowCells[_inRow++] = cell;
    }

    private void EndRow(Sheet sheet, int row)
    {
        if (_against is not null)
        {
            _against.Row(row, _rowCols.AsSpan(0, _inRow), _rowCells.AsSpan(0, _inRow));
            _inRow = 0;
            return;
        }
        var cols = _rowCols.AsSpan(0, _inRow);
        var cells = _rowCells.AsSpan(0, _inRow);
        _inRow = 0;
        if (cols.Length == 0)
        {
            return;
        }
        var inOrder = sheet.Cells.Row(row) is not { Count: > 0 };
        for (var i = 1; i < cols.Length && inOrder; i++)
        {
            inOrder = cols[i] > cols[i - 1];
        }
        if (inOrder)
        {
            if (!cols.SequenceEqual(_sameCols))
            {
                _sameCols = cols.ToArray();
            }
            sheet.Cells.FillRow(row, _sameCols, cells);
        }
        else
        {
            for (var i = 0; i < cols.Length; i++)
            {
                sheet.Cells.Set(row, cols[i], cells[i]);
            }
        }
        cells.Clear();
    }

    /// <summary>A cell with a number; the same number in the same format is the same object, if it was read not long ago.</summary>
    private Cell Of(double number, int style)
    {
        ref var known = ref _numberCells[HashCode.Combine(number, style) & (_numberCells.Length - 1)];
        // The sign of a zero is no difference here: a cell does not keep it either.
        return known is { Constant: { IsNumber: true } v } && v.Number == number && known.Style == style ? known : known = new Cell(number, null, style);
    }

    /// <summary>A cell with a common text of the workbook.</summary>
    private Cell OfText(int index, string text, int style)
    {
        if ((uint)index >= (uint)_strings.Count)
        {
            return new Cell(text, null, style);
        }
        if (_textCells.Length == 0)
        {
            _textCells = new Cell?[_strings.Count];
        }
        ref var known = ref _textCells[index];
        return known?.Style == style ? known : known = new Cell(text, null, style);
    }

    /// <summary>Formulas filled down differ only in their place: they share the tree of the one above.</summary>
    private Node? Shared(int col, Node? tree)
    {
        if (tree is null || (uint)col >= A1.MaxCols)
        {
            return tree;
        }
        if (col >= _trees.Length)
        {
            Array.Resize(ref _trees, Math.Min(A1.MaxCols, Math.Max(col + 1, _trees.Length * 2)));
        }
        ref var above = ref _trees[col];
        return Node.Same(above, tree) ? above : above = tree;
    }

    private int Style(string s) => int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out var i) && i < _book.Styles.Count ? i : 0;

    /// <summary>Rows usually repeat the same few attributes: one list serves them all.</summary>
    private IReadOnlyList<XAttribute>? Shared(List<XAttribute>? list)
    {
        if (list is null)
        {
            return null;
        }
        var key = string.Join('|', list.Select(a => a.ToString()));
        if (!_attributes.TryGetValue(key, out var known))
        {
            _attributes[key] = known = list;
        }
        return known;
    }

    /// <summary>Makes the cell of what stands in the file and puts it in the row.</summary>
    private void Finish(int col, string type, string? value, int style, Formula? formula, XElement? inline, List<XAttribute>? rest, List<XElement>? children)
    {
        XElement? rich = null;
        var result = CellValue.Empty;
        var common = -1;
        switch (type)
        {
            case "s" when value is not null:
                common = int.Parse(value, NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite, CultureInfo.InvariantCulture);
                (var text, rich) = _strings[common];
                result = text;
                break;
            case "inlineStr" when inline is not null:
                result = XText.TextOf(inline);
                rich = XText.IsRich(inline) ? inline : null;
                break;
            case "str" when value is not null:
                result = XText.Decode(value);
                break;
            case "b" when value is not null:
                result = value.Trim() is "1" or "true";
                break;
            case "e" when value is not null:
                result = Errors.TryParse(value, out var error) ? error : ErrorCode.Value;
                break;
            case "d" when value is not null:
                if (Date(value) is { } date)
                {
                    result = date;
                    if (NumberFormat.For(_book.Styles[style].Format).IsGeneral)
                    {
                        style = _book.Styles.With(style, new StyleChange { Format = date == Math.Floor(date) ? BuiltInFormats.ShortDate : BuiltInFormats.ShortDateTime });
                    }
                }
                else
                {
                    result = value;
                }
                break;
            default:
                if (value is { Length: > 0 })
                {
                    result = Number(value) is { } number ? number : value;
                }
                break;
        }
        var extra = rich is null && rest is null && children is null ? null : new CellExtra { Rich = formula is null ? rich : null, Attributes = Shared(rest), Elements = children };
        if (formula is not null)
        {
            if (value is null)
            {
                _withoutResult.Add(formula);
            }
            else
            {
                formula.Result = result;
                formula.HasStoredResult = true;
            }
            Put(col, new Cell(CellValue.Empty, formula, style, extra));
        }
        else if (extra is not null)
        {
            Put(col, new Cell(result, null, style, extra));
        }
        else
        {
            Put(col, result.IsEmpty ? Blank(style) : result.IsNumber ? Of(result.Number, style) : common >= 0 ? OfText(common, result.Text, style) : new Cell(result, null, style));
        }
    }

    private double? Date(string s) =>
        DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var d) && Serial.From(d.Year, d.Month, d.Day) is { } serial
            ? serial + d.TimeOfDay.TotalDays - (_book.Date1904 ? Serial.Offset1904 : 0) : null;

    /// <summary>All arrays of a workbook together may fill so many cells: each of these takes some memory, however small the file is.</summary>
    private const long MostOfArrays = 5_000_000;

    private long _ofArrays;
    private bool _hasGroupings;

    private Formula MakeFormula(int row, int col, in FormulaHead head, string text, bool dynamic, Dictionary<string, SharedFormula> shared, List<(int, int, Formula)> arrays)
    {
        var (number, area, rest, all) = (head.Number, head.Area, head.Rest, head.All);
        if (_against is not null && head.Type is not ("shared" or "dataTable"))
        {
            // Only the text is compared.
            return new Formula(null, text, head.Type == "array" ? dynamic ? FormulaKind.Dynamic : FormulaKind.Array : FormulaKind.Normal);
        }
        // Rare enough to look for them by their names; what they do is held against the file.
        _hasGroupings |= text.Contains("BY(", StringComparison.Ordinal) && (text.Contains("GROUPBY(", StringComparison.Ordinal) || text.Contains("PIVOTBY(", StringComparison.Ordinal));
        Formula formula;
        switch (head.Type)
        {
            case "shared":
                if (text.Length > 0 || !shared.TryGetValue(number, out var common))
                {
                    shared[number] = common = new SharedFormula { Text = text };
                    Parser.TryParse(text, FormulaSyntax.InFile, row, col, out common.Tree);
                    // One this program cannot read stays exactly as the file has it.
                    return common.Tree is null ? new Formula(null, text, FormulaKind.Normal, null, all) : new Formula(common.Tree, text, FormulaKind.Normal, null, rest);
                }
                return common.Tree is null ? new Formula(null, "", FormulaKind.Normal, null, all) : new Formula(common.Tree, null, FormulaKind.Normal, null, rest);
            case "dataTable" when (_ofArrays += Math.Min(area?.Count ?? 1, ArrayVal.MaxCells + 1)) <= MostOfArrays && text.Length == 0 && DataTables.Read(row, col, area, all) is { } table:
                arrays.Add((row, col, table));
                return table;
            case "dataTable":
                return new Formula(null, text, FormulaKind.DataTable, area, all);
            case "array" when (_ofArrays += Math.Min(area?.Count ?? 1, ArrayVal.MaxCells + 1)) > MostOfArrays:
                // More than can be worked out, or held; the file keeps what it has.
                return new Formula(null, text, FormulaKind.Normal, null, all);
            case "array":
                Parser.TryParse(text, FormulaSyntax.InFile, row, col, out var tree);
                formula = new Formula(tree, text, dynamic ? FormulaKind.Dynamic : FormulaKind.Array, area ?? Area.Of(row, col), rest);
                arrays.Add((row, col, formula));
                return formula;
            default:
                Parser.TryParse(text, FormulaSyntax.InFile, row, col, out var plain);
                return new Formula(Shared(col, plain), text, FormulaKind.Normal, null, rest);
        }
    }

    // ---- What else is in the file ----

    /// <summary>Notes what the file has that this program keeps but does not show or carry out.</summary>
    private void Look(string main)
    {
        foreach (var rel in _package.Rels(main))
        {
            switch (rel.Kind)
            {
                case "vbaProject": _notices.Add("macros"); break;
                case "externalLink": _notices.Add("externalLinks"); break;
                case "connections": _notices.Add("connections"); break;
            }
        }
        if (_package.Rels("").Any(r => r.Type.Contains("digital-signature", StringComparison.OrdinalIgnoreCase)))
        {
            _notices.Add("signature");
        }
        foreach (var s in _book.Sheets)
        {
            foreach (var d in Drawing.Of(s).Where(d => d.Kind == DrawingKind.Chart))
            {
                if (Chart.Of(s, d) is not { } chart)
                {
                    _notices.Add("charts");
                    continue;
                }
                if (chart.IsFlattened)
                {
                    _notices.Add("charts3d");
                }
                if (chart.HasMore)
                {
                    _notices.Add("chartParts");
                }
            }
            if (!s.IsWorksheet)
            {
                continue;
            }
            foreach (var rel in _package.Rels(s.Part!))
            {
                switch (rel.Kind)
                {
                    case "drawing":
                        // Shapes are drawn; it is told only when there is one nobody here knows.
                        if (Drawing.Of(s) is var drawings && ShapePicture.Of(s, drawings) is var drawn && drawings.Any(d => d.Kind == DrawingKind.Shape && d.Button is null && !drawn.ContainsKey(d.Index)))
                        {
                            _notices.Add("shapes");
                        }
                        break;
                    case "oleObject" or "control" or "ctrlProp": _notices.Add("controls"); break;
                }
            }
            if (s.Pivots.All.Any(p => !p.IsUnderstood))
            {
                _notices.Add("pivots");
            }
            if (s.Rules.All.Any(r => !r.IsDrawn))
            {
                _notices.Add("conditionalFormats");
            }
            if (s.Checks.All.Any(c => !c.IsKnown))
            {
                _notices.Add("validations");
            }
        }
    }

    // ---- The strict form of the format ----

    /// <summary>
    /// Excel can save the same content with other namespace names ("Strict Open XML"). They are changed to the usual ones,
    /// which this program and everything else understands; saving then writes the usual form.
    /// </summary>
    private void MakeTransitional()
    {
        (string, string)[] names =
        [
            (StrictBase + "spreadsheetml/main", Sheet.Ns.NamespaceName),
            (StrictBase + "officeDocument/relationships", OoxmlPackage.OfficeRel),
            (StrictBase + "officeDocument/customProperties", "http://schemas.openxmlformats.org/officeDocument/2006/custom-properties"),
            (StrictBase + "officeDocument/extendedProperties", "http://schemas.openxmlformats.org/officeDocument/2006/extended-properties"),
            (StrictBase + "officeDocument/docPropsVTypes", "http://schemas.openxmlformats.org/officeDocument/2006/docPropsVTypes"),
            (StrictBase + "officeDocument/customXml", "http://schemas.openxmlformats.org/officeDocument/2006/customXml"),
            (StrictBase + "officeDocument/math", "http://schemas.openxmlformats.org/officeDocument/2006/math"),
            (StrictBase + "drawingml/main", "http://schemas.openxmlformats.org/drawingml/2006/main"),
            (StrictBase + "drawingml/chartDrawing", "http://schemas.openxmlformats.org/drawingml/2006/chartDrawing"),
            (StrictBase + "drawingml/chart", "http://schemas.openxmlformats.org/drawingml/2006/chart"),
            (StrictBase + "drawingml/diagram", "http://schemas.openxmlformats.org/drawingml/2006/diagram"),
            (StrictBase + "drawingml/picture", "http://schemas.openxmlformats.org/drawingml/2006/picture"),
            (StrictBase + "drawingml/spreadsheetDrawing", "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing"),
            (StrictBase + "drawingml/lockedCanvas", "http://schemas.openxmlformats.org/drawingml/2006/lockedCanvas"),
        ];
        foreach (var part in _package.PartNames.ToList())
        {
            if (!part.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) && !part.EndsWith(".rels", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            var bytes = _package.Bytes(part)!;
            if (bytes.AsSpan().IndexOf("purl.oclc.org/ooxml"u8) < 0)
            {
                continue;
            }
            var text = Encoding.UTF8.GetString(bytes);
            foreach (var (from, to) in names)
            {
                text = text.Replace(from, to, StringComparison.Ordinal);
            }
            text = System.Text.RegularExpressions.Regex.Replace(text, "(<(?:\\w+:)?workbook\\b[^>]*?) conformance=\"strict\"", "$1");
            _package.Set(part, Encoding.UTF8.GetBytes(text));
        }
    }
}
