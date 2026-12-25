// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Files.Old;
using Matrix.Sheets.Model;
using static Matrix.Sheets.Files.Binary.Make;

namespace Matrix.Sheets.Files.Binary;

/// <summary>
/// Reads one sheet of a binary workbook and writes it as a part of the new one. The records come in the order of the elements of a new
/// file, so the cells are written while they are read; all the rest is put in its place at the end.
/// </summary>
internal sealed partial class BinarySheet(BinaryBook book, Func<string, bool> hasRel)
{
    private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    /// <summary>A formula that belongs to several cells.</summary>
    private sealed class Common(Area area, OldFormula formula)
    {
        public Area Area { get; } = area;

        public OldFormula Formula { get; } = formula;

        /// <summary>Its number in the new sheet, once a cell has it; -1 before.</summary>
        public int Number { get; set; } = -1;

        public (int Row, int Col) First { get; set; }
    }

    private enum Holds : byte { Nothing, Number, CommonText, Text, Bool, Error }

    /// <summary>A cell that waits for what follows: the record behind it may say more about its formula.</summary>
    private struct Cell
    {
        public int Row, Col, Look, Mark, ValueMark;
        public Holds Holds;
        public double Number;
        public string? Text;
        public (string, (int, int)[], (string, int, int, int, int)[])? Rich;
        public OldFormula? Formula;
        public bool Always, IsShown;
        public (Area Area, OldFormula Formula, bool Always)? Array;
        public Common? Common;
    }

    private readonly List<XElement> _before = [];
    private readonly List<XElement> _after = [];
    private readonly Dictionary<(int, int), Common> _common = [];
    private readonly Dictionary<(int, int), (Area Area, (string, string)[] Attributes)> _tables = [];
    private readonly List<Area> _arrays = [];
    private readonly StringBuilder _digits = new();
    private Cell _cell;
    private bool _hasCell;
    private bool _isRowOpen;
    private int _row = -1, _col = -1;
    private int _mark, _valueMark;
    private int _shared;
    private int _usualHeight = 300;

    private void Lose(string what) => book.Lost.Add(what);

    private void Put(XElement? e)
    {
        if (e is not null)
        {
            _after.Add(e);
        }
    }

    /// <summary>Reads the part of a worksheet and makes that of the new file.</summary>
    public byte[] Read(byte[] part)
    {
        using var ms = new MemoryStream();
        using (var w = XmlWriter.Create(ms, new XmlWriterSettings { Encoding = new UTF8Encoding(false), NewLineHandling = NewLineHandling.Entitize }))
        {
            w.WriteStartDocument(true);
            w.WriteStartElement("worksheet", Main);
            w.WriteAttributeString("xmlns", "r", null, Sheet.RelNs.NamespaceName);
            var r = new BinaryPart(part);
            bool isInside = false, hasCells = false, isEnded = false;
            while (r.Next())
            {
                try
                {
                    switch (r.Kind)
                    {
                        case 145 when !hasCells: // BrtBeginSheetData
                            WriteBefore(w);
                            (isInside, hasCells) = (true, true);
                            break;
                        case 146 when isInside: // BrtEndSheetData
                            EndRow(w);
                            w.WriteEndElement();
                            isInside = false;
                            break;
                        case 130: // BrtEndSheet
                            isEnded = true;
                            break;
                        default:
                            if (isInside)
                            {
                                TakeCell(r, w);
                            }
                            else if (!TakeSetting(r) && !TakeRule(r))
                            {
                                TakeObject(r);
                            }
                            break;
                    }
                }
                catch (ShortRecordException)
                {
                    Lose("damaged");
                }
            }
            if (!hasCells)
            {
                WriteBefore(w);
                isInside = true;
            }
            if (isInside)
            {
                EndRow(w);
                w.WriteEndElement();
            }
            if (r.IsCut || !isEnded)
            {
                Lose("damaged");
            }
            var all = new XElement(N + "worksheet");
            XElement? last = null;
            foreach (var e in _after.Concat(Collected()))
            {
                if (last?.Name.LocalName == e.Name.LocalName)
                {
                    // There may be thousands of blocks of rules, one after the other.
                    last.AddAfterSelf(e);
                }
                else
                {
                    Sheet.Insert(all, e);
                }
                last = e.Parent == all ? e : null;
            }
            foreach (var e in all.Elements())
            {
                OoxmlPackage.Proper(e).WriteTo(w);
            }
            w.WriteEndElement();
        }
        return ms.ToArray();
    }

    private void WriteBefore(XmlWriter w)
    {
        var all = new XElement(N + "worksheet");
        if (_columns.Count > 0)
        {
            _before.Add(E("cols", Apart(_columns)));
        }
        if (!_before.Exists(e => e.Name.LocalName == "sheetViews"))
        {
            _before.Add(E("sheetViews", E("sheetView", new XAttribute("workbookViewId", 0))));
        }
        foreach (var e in _before)
        {
            Sheet.Insert(all, e);
        }
        foreach (var e in all.Elements())
        {
            OoxmlPackage.Proper(e).WriteTo(w);
        }
        w.WriteStartElement("sheetData", Main);
    }

    /// <summary>Descriptions of columns must not overlap.</summary>
    private static IEnumerable<XElement> Apart(List<XElement> columns)
    {
        var last = 0;
        foreach (var c in columns.OrderBy(c => (int)c.Attribute("min")!))
        {
            if ((int)c.Attribute("min")! > last)
            {
                last = (int)c.Attribute("max")!;
                yield return c;
            }
        }
    }

    // ---- Cells ----

    private void TakeCell(BinaryPart r, XmlWriter w)
    {
        switch (r.Kind)
        {
            case 0: // BrtRowHdr
                StartRow(r, w);
                break;
            case >= 1 and <= 18 or 62:
                // Short ones leave out the column: it is the next one.
                var isShort = r.Kind is >= 12 and <= 18;
                Flush(w);
                var col = isShort ? _col + 1 : r.Int();
                var look = r.UInt();
                if (!_isRowOpen || col <= _col || col >= A1.MaxCols)
                {
                    // Out of order: Excel would take the whole file for a damaged one.
                    Lose("damaged");
                    (_mark, _valueMark) = (0, 0);
                    break;
                }
                _col = col;
                _cell = new Cell { Row = _row, Col = col, Look = (int)(look & 0xFFFFFF), IsShown = (look & 0x1000000) != 0, Mark = _mark, ValueMark = _valueMark };
                (_mark, _valueMark, _hasCell) = (0, 0, true);
                TakeValue(r, isShort ? r.Kind - 11 : r.Kind);
                break;
            case 49: _mark = r.Int(); break; // BrtCellMeta
            case 50: _valueMark = r.Int(); break; // BrtValueMeta
            case 426 when _hasCell: // BrtArrFmla
                {
                    var area = r.Area();
                    var isAlways = (r.Byte() & 1) != 0;
                    var formula = r.Formula(book, OldPlace.Cell);
                    if (area is { } a)
                    {
                        _cell.Array = (a, formula, isAlways);
                    }
                    break;
                }
            case 427: // BrtShrFmla
                {
                    var area = r.Area();
                    var formula = r.Formula(book, OldPlace.Shared);
                    if (area is { } a)
                    {
                        // The cells name the first row of the area and the column of the first of them.
                        var common = new Common(a, formula);
                        if (_hasCell && _cell.Formula?.PointsTo is { } to)
                        {
                            _common[to] = common;
                            // The corner may be the first cell of another one, where one was filled over the other.
                            _common.TryAdd((a.Row1, a.Col1), common);
                        }
                        else
                        {
                            _common[(a.Row1, a.Col1)] = common;
                        }
                    }
                    break;
                }
            case 428: // BrtTable: stands before the first of its cells
                {
                    var area = r.Area();
                    int row1 = r.Int(), col1 = r.Int(), row2 = r.Int(), col2 = r.Int(), flags = r.Byte();
                    bool isTwo = (flags & 2) != 0, gone1 = (flags & 4) != 0, gone2 = (flags & 8) != 0;
                    static string Place(int row, int col) => row >= 0 && row < A1.MaxRows && col >= 0 && col < A1.MaxCols ? A1.Cell(row, col) : "A1";
                    if (area is { } a)
                    {
                        List<(string, string)> all = [("t", "dataTable"), ("ref", A1.Range(a))];
                        void Say(string name, bool on)
                        {
                            if (on)
                            {
                                all.Add((name, "1"));
                            }
                        }
                        Say("dt2D", isTwo);
                        Say("dtr", (flags & 1) != 0);
                        Say("del1", gone1);
                        Say("del2", isTwo && gone2);
                        all.Add(("r1", gone1 ? "A1" : Place(row1, col1)));
                        if (isTwo)
                        {
                            all.Add(("r2", gone2 ? "A1" : Place(row2, col2)));
                        }
                        Say("ca", (flags & 0x10) != 0);
                        _tables[(a.Row1, a.Col1)] = (a, [.. all]);
                    }
                    break;
                }
            case 40 or 37 or 38 or 1024 or 35 or 36: // places for finding rows, and how low letters hang
                break;
            case >= 589 and <= 595: // smart tags, which Excel itself does not show any more
                break;
            default:
                Lose("newer");
                break;
        }
    }

    private void TakeValue(BinaryPart r, int kind)
    {
        ref var c = ref _cell;
        switch (kind)
        {
            case 1: break; // BrtCellBlank
            case 2: (c.Holds, c.Number) = (Holds.Number, OldSheet.Short(r.UInt())); break; // BrtCellRk
            case 3 or 11: (c.Holds, c.Number) = (Holds.Error, r.Byte()); break; // BrtCellError, BrtFmlaError
            case 4 or 10: (c.Holds, c.Number) = (Holds.Bool, r.Byte() != 0 ? 1 : 0); break; // BrtCellBool, BrtFmlaBool
            case 5 or 9: (c.Holds, c.Number) = (Holds.Number, r.Double()); break; // BrtCellReal, BrtFmlaNum
            case 6 or 8: (c.Holds, c.Text) = (Holds.Text, r.Text()); break; // BrtCellSt, BrtFmlaString
            case 7: (c.Holds, c.Number) = (Holds.CommonText, r.UInt()); break; // BrtCellIsst
            case 62: (c.Holds, c.Rich) = (Holds.Text, r.Rich()); break; // BrtCellRString
        }
        if (kind is >= 8 and <= 11)
        {
            c.Always = (r.Short() & 2) != 0;
            c.Formula = r.Formula(book, OldPlace.Cell);
        }
    }

    private void EndRow(XmlWriter w)
    {
        Flush(w);
        if (_isRowOpen)
        {
            w.WriteEndElement();
            _isRowOpen = false;
        }
    }

    private void StartRow(BinaryPart r, XmlWriter w)
    {
        EndRow(w);
        int row = r.Int(), look = r.Int(), height = r.Short(), thick = r.Byte(), flags = r.Byte(), more = r.Byte();
        if (row <= _row || row >= A1.MaxRows)
        {
            Lose("damaged");
            return;
        }
        (_row, _col, _isRowOpen) = (row, -1, true);
        _arrays.RemoveAll(a => a.Row2 < row);
        void Say(string name, string value) => w.WriteAttributeString(name, value);
        void Flag(string name, bool on)
        {
            if (on)
            {
                Say(name, "1");
            }
        }
        w.WriteStartElement("row", Main);
        Say("r", (row + 1).ToString(CultureInfo.InvariantCulture));
        if ((flags & 0x40) != 0 && look >= 0 && look < book.Looks.Count)
        {
            Say("s", look.ToString(CultureInfo.InvariantCulture));
            Say("customFormat", "1");
        }
        var isCustom = (flags & 0x20) != 0;
        if (height <= 8190 && (isCustom || height != _usualHeight && height > 0))
        {
            Say("ht", Number(height / 20.0));
        }
        Flag("hidden", (flags & 0x10) != 0);
        Flag("customHeight", isCustom);
        if ((flags & 7) is > 0 and var outline)
        {
            Say("outlineLevel", outline.ToString(CultureInfo.InvariantCulture));
        }
        Flag("collapsed", (flags & 8) != 0);
        Flag("thickTop", (thick & 1) != 0);
        Flag("thickBot", (thick & 2) != 0);
        Flag("ph", (more & 1) != 0);
    }

    /// <summary>Writes the cell that has been waiting.</summary>
    private void Flush(XmlWriter w)
    {
        if (!_hasCell)
        {
            return;
        }
        _hasCell = false;
        ref var c = ref _cell;
        var (text, attributes) = Formula(ref c);
        if (c.Holds == Holds.CommonText && c.Number >= book.Texts)
        {
            // For a cell with a text that is not there Excel takes the whole file for a damaged one.
            Lose("damaged");
            c.Holds = Holds.Nothing;
        }
        var hasFormula = text is not null || attributes is not null;
        w.WriteStartElement("c", Main);
        w.WriteAttributeString("r", Name(c.Row, c.Col));
        if (c.Look > 0 && c.Look < book.Looks.Count)
        {
            w.WriteAttributeString("s", c.Look.ToString(CultureInfo.InvariantCulture));
        }
        var type = c.Holds switch { Holds.CommonText => "s", Holds.Bool => "b", Holds.Error => "e", Holds.Text => c.Formula is null ? "inlineStr" : "str", _ => null };
        if (type is not null)
        {
            w.WriteAttributeString("t", type);
        }
        if (c.Mark > 0 && c.Mark <= book.Marks.Cells)
        {
            w.WriteAttributeString("cm", c.Mark.ToString(CultureInfo.InvariantCulture));
        }
        if (c.ValueMark > 0 && c.ValueMark <= book.Marks.Values)
        {
            w.WriteAttributeString("vm", c.ValueMark.ToString(CultureInfo.InvariantCulture));
        }
        if (c.IsShown)
        {
            w.WriteAttributeString("ph", "1");
        }
        if (hasFormula)
        {
            w.WriteStartElement("f", Main);
            foreach (var (name, value) in attributes ?? [])
            {
                w.WriteAttributeString(name, value);
            }
            if (text is not null)
            {
                w.WriteString(OoxmlPackage.Proper(text));
            }
            w.WriteEndElement();
        }
        switch (c.Holds)
        {
            case Holds.Number when double.IsFinite(c.Number):
                w.WriteElementString("v", Main, Number(c.Number));
                break;
            case Holds.CommonText or Holds.Bool:
                w.WriteElementString("v", Main, ((long)c.Number).ToString(CultureInfo.InvariantCulture));
                break;
            case Holds.Error:
                w.WriteElementString("v", Main, OldFormula.ErrorText((int)c.Number) ?? "#VALUE!");
                break;
            case Holds.Text when type == "inlineStr":
                book.Looks.Text("is", c.Rich ?? (c.Text ?? "", [], [])).WriteTo(w);
                break;
            case Holds.Text:
                SharedStrings.WriteText(w, "v", XText.Encode(c.Text ?? ""));
                break;
        }
        w.WriteEndElement();
    }

    private bool IsTaken(int row, int col)
    {
        foreach (var a in _arrays)
        {
            if (a.Contains(row, col))
            {
                return true;
            }
        }
        return false;
    }

    private string Name(int row, int col) => _digits.Clear().Append(A1.Col(col)).Append(CultureInfo.InvariantCulture, $"{row + 1}").ToString();

    /// <summary>The formula of a cell and what is said about it; nothing when it has none in the new file.</summary>
    private (string? Text, (string Name, string Value)[]? Attributes) Formula(ref Cell c)
    {
        if (_arrays.Count > 0 && IsTaken(c.Row, c.Col))
        {
            // A result of an array or of a table of values; Excel takes no formula there.
            return default;
        }
        if (_tables.Remove((c.Row, c.Col), out var table))
        {
            _arrays.Add(table.Area);
            return (null, table.Attributes);
        }
        if (c.Array is { } array)
        {
            if (array.Area.Row1 != c.Row || array.Area.Col1 != c.Col || book.Formula(array.Formula, c.Row, c.Col) is not { } text)
            {
                return default;
            }
            if (array.Area is not { Rows: 1, Cols: 1 })
            {
                _arrays.Add(array.Area);
            }
            return (text, [("t", "array"), .. array.Always ? [("aca", "1")] : ((string, string)[])[], ("ref", A1.Range(array.Area)), .. array.Always || c.Always ? [("ca", "1")] : ((string, string)[])[]]);
        }
        if (c.Formula is not { } formula)
        {
            return default;
        }
        var always = c.Always ? new (string, string)[] { ("ca", "1") } : null;
        if (formula.PointsTo is not { } to)
        {
            return book.Formula(formula, c.Row, c.Col) is { } plain ? (plain, always) : default;
        }
        if (!_common.TryGetValue(to, out var common))
        {
            // A result of an array: only its first cell has the formula. The first cell of a formula nobody has seen is no such thing.
            if (to == (c.Row, c.Col))
            {
                book.LoseFormula();
            }
            return default;
        }
        if (common.Number >= 0 && common.Formula.Fits(common.First.Row, common.First.Col, c.Row, c.Col))
        {
            return (null, [("t", "shared"), ("si", common.Number.ToString(CultureInfo.InvariantCulture)), .. always ?? []]);
        }
        if (book.Formula(common.Formula, c.Row, c.Col) is not { } first)
        {
            return default;
        }
        if (common.Number >= 0 || !common.Area.Contains(c.Row, c.Col))
        {
            return (first, always);
        }
        (common.Number, common.First) = (_shared++, (c.Row, c.Col));
        return (first, [("t", "shared"), ("ref", A1.Range(common.Area with { Row1 = c.Row })), ("si", common.Number.ToString(CultureInfo.InvariantCulture)), .. always ?? []]);
    }
}
