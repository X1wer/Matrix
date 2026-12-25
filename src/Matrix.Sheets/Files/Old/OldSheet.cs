// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Runtime.InteropServices;
using System.Xml;
using System.Xml.Linq;
using Matrix.Common.Files;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Files.Old;

/// <summary>
/// Reads one sheet of an old workbook and writes it as a part of the new one. What it finds there and cannot take along is noted in
/// <see cref="OldBook.Lost"/>.
/// </summary>
internal sealed partial class OldSheet(OldBook book, OldLooks looks, OoxmlPackage package, string part, int number)
{
    private static readonly XNamespace N = Sheet.Ns;

    private enum Holds : byte { Nothing, Number, CommonText, Text, Bool, Error, Formula }

    /// <summary>A cell; what its number or object means follows from what it holds.</summary>
    private readonly record struct OldCell(int Col, int Look, Holds Holds, double Number, object? Other);

    /// <summary>A formula and its last result.</summary>
    private sealed class OldResult(OldFormula formula)
    {
        public readonly OldFormula Formula = formula;
        public Holds Holds = Holds.Nothing;
        public double Number;
        public string Text = "";
    }

    private sealed class OldRow
    {
        public readonly List<OldCell> Cells = [];
        public XAttribute[] Attributes = [];
        public int Outline;
    }

    /// <summary>A formula that belongs to several cells.</summary>
    private sealed class Common
    {
        public required Area Area { get; init; }

        public OldFormula? Formula { get; init; }

        /// <summary>The attributes of a table of values.</summary>
        public XAttribute[]? Table { get; init; }

        public bool IsArray { get; init; }

        /// <summary>Its number in the new sheet, once the first cell has it; -1 before.</summary>
        public int Number { get; set; } = -1;

        public (int Row, int Col) First { get; set; }
    }

    private readonly SortedDictionary<int, OldRow> _rows = [];
    private readonly Dictionary<(int, int), Common> _common = [];
    private readonly List<XElement> _cols = [];
    private readonly List<Area> _merges = [];
    private readonly List<XElement> _selections = [];
    private readonly List<XElement> _rowBreaks = [];
    private readonly List<XElement> _colBreaks = [];
    private readonly Dictionary<string, double> _margins = [];
    private readonly Dictionary<string, string> _headers = [];
    private OldResult? _last;
    private (int Row, int Col) _lastAt;
    private bool _isEnded;

    private int _view = 0xB6;
    private (int Row, int Col) _top;
    private int _gridColor = 64;
    private int _zoom;
    private int _zoomNormal;
    private int _zoomBreaks;
    private XElement? _pane;
    private int _settings = 0xC1;
    private (int Flags, int Height) _rowHeight = (0, 255);
    private int? _colLetters;
    private double? _colWidth;
    private XElement? _setup;
    private int _headerFlags;
    private bool _printsHeads, _printsGrid, _centersAcross, _centersDown;
    private bool _isLocked, _locksObjects, _locksScenarios;
    private int _password;
    private uint? _allowed;
    private XElement? _tab;
    private string? _codeName;
    private readonly Dictionary<string, string> _calculation = [];

    /// <summary>How this sheet is worked out (Excel keeps the settings of the workbook with every sheet).</summary>
    public IReadOnlyDictionary<string, string> Calculation => _calculation;

    private void Lose(string what) => book.Lost.Add(what);

    /// <summary>Goes through the records of the sheet.</summary>
    public void Read(byte[] stream, int start)
    {
        var r = new RecordReader(stream, start);
        if (!r.Next() || r.Kind != 0x809)
        {
            Lose("damaged");
            return;
        }
        // Charts lie inside the sheet, with a beginning and an end of their own; so do the settings of other views.
        var (inside, isView) = (0, false);
        while (r.Next())
        {
            if (r.Kind == 0x809)
            {
                inside++;
            }
            else if (r.Kind == 0x0A)
            {
                if (inside-- == 0)
                {
                    _isEnded = true;
                    break;
                }
            }
            else if (r.Kind is 0x1AA or 0x1AB)
            {
                isView = r.Kind == 0x1AA;
                Lose("views");
            }
            else if (inside == 0 && !isView)
            {
                try
                {
                    if (!TakeCell(r) && !TakeSetting(r) && !TakeRule(r))
                    {
                        TakeObject(r);
                    }
                }
                catch (ShortRecordException)
                {
                    Lose("damaged");
                }
            }
        }
        if (!_isEnded || r.IsCut)
        {
            Lose("damaged");
        }
        book.HaveRead((r.Kind < 0 ? stream.Length : r.Start) - start, stream.Length);
    }

    // ---- Cells ----

    private OldRow RowAt(int row)
    {
        if (!_rows.TryGetValue(row, out var known))
        {
            _rows[row] = known = new OldRow();
        }
        return known;
    }

    private void Put(int row, int col, int look, Holds holds, double value = 0, object? other = null)
    {
        if (col < A1.MaxCols)
        {
            RowAt(row).Cells.Add(new OldCell(col, look, holds, value, other));
        }
    }

    /// <summary>A number in four bytes: a whole one or the upper half of another one, perhaps a hundred times too large.</summary>
    internal static double Short(uint v)
    {
        var number = (v & 2) != 0 ? (int)v >> 2 : BitConverter.Int64BitsToDouble((long)(v & 0xFFFFFFFC) << 32);
        return (v & 1) != 0 ? number / 100 : number;
    }

    private bool TakeCell(RecordReader r)
    {
        switch (r.Kind)
        {
            case 0x203: // NUMBER
                Put(r.Short(), r.Short(), r.Short(), Holds.Number, r.Double());
                break;
            case 0x27E: // RK
                Put(r.Short(), r.Short(), r.Short(), Holds.Number, Short(r.Int()));
                break;
            case 0xBD: // MULRK
                for (int row = r.Short(), col = r.Short(); r.Left >= 8; col++)
                {
                    Put(row, col, r.Short(), Holds.Number, Short(r.Int()));
                }
                break;
            case 0x201: // BLANK
                Put(r.Short(), r.Short(), r.Short(), Holds.Nothing);
                break;
            case 0xBE: // MULBLANK
                for (int row = r.Short(), col = r.Short(); r.Left >= 4; col++)
                {
                    Put(row, col, r.Short(), Holds.Nothing);
                }
                break;
            case 0xFD: // LABELSST
                Put(r.Short(), r.Short(), r.Short(), Holds.CommonText, r.Int());
                break;
            case 0x204 or 0xD6: // LABEL, RSTRING: texts that stand in the cell itself
                {
                    int row = r.Short(), col = r.Short(), look = r.Short();
                    var text = r.Rich(r.Short());
                    Put(row, col, look, Holds.Text, 0, r.Kind == 0xD6 && r.Left >= 2 ? text with { Runs = r.Runs(r.Short()) } : text);
                    break;
                }
            case 0x205: // BOOLERR
                {
                    int row = r.Short(), col = r.Short(), look = r.Short(), value = r.Byte();
                    Put(row, col, look, r.Byte() == 0 ? Holds.Bool : Holds.Error, value);
                    break;
                }
            case 0x06: // FORMULA
                TakeFormula(r);
                break;
            case 0x207: // STRING: the result of the formula before
                if (_last is not null)
                {
                    _last.Text = r.Text();
                    _last.Holds = Holds.Text;
                }
                break;
            case 0x4BC: // SHRFMLA
                {
                    var area = new Area(r.Short(), 0, r.Short(), 0) with { Col1 = r.Byte(), Col2 = r.Byte() };
                    r.Skip(2);
                    var tokens = r.Bytes(Math.Min((int)r.Short(), r.Left));
                    Share(new Common { Area = area, Formula = new OldFormula(tokens, r.Rest(), book, OldPlace.Shared) });
                    break;
                }
            case 0x221: // ARRAY
                {
                    var area = new Area(r.Short(), 0, r.Short(), 0) with { Col1 = r.Byte(), Col2 = r.Byte() };
                    r.Skip(6);
                    var tokens = r.Bytes(Math.Min((int)r.Short(), r.Left));
                    Share(new Common { Area = area, IsArray = true, Formula = new OldFormula(tokens, r.Rest(), book, OldPlace.Cell) });
                    break;
                }
            case 0x236: // TABLE
                {
                    var area = new Area(r.Short(), 0, r.Short(), 0) with { Col1 = r.Byte(), Col2 = r.Byte() };
                    int flags = r.Short(), row1 = r.Short(), col1 = r.Short(), row2 = r.Short(), col2 = r.Short();
                    bool two = (flags & 8) != 0, gone1 = (flags & 0x10) != 0, gone2 = (flags & 0x20) != 0;
                    Share(new Common
                    {
                        Area = area,
                        Table =
                        [
                            .. two ? (XAttribute[])[new("dt2D", 1)] : [], .. (flags & 4) != 0 ? (XAttribute[])[new("dtr", 1)] : [], .. gone1 ? (XAttribute[])[new("del1", 1)] : [], .. two && gone2 ? (XAttribute[])[new("del2", 1)] : [],
                            new("r1", gone1 ? "A1" : A1.Cell(row1, col1 & 0xFF)), .. two ? (XAttribute[])[new("r2", gone2 ? "A1" : A1.Cell(row2, col2 & 0xFF))] : [],
                        ],
                    });
                    break;
                }
            case 0x208: // ROW
                TakeRow(r);
                break;
            default:
                return false;
        }
        return true;
    }

    private void Share(Common common)
    {
        // The cells name the one whose formula stood before this record; that is nearly always the first of the area.
        if (_last is not null)
        {
            _common.TryAdd(_lastAt, common);
        }
        _common.TryAdd((common.Area.Row1, common.Area.Col1), common);
    }

    private void TakeFormula(RecordReader r)
    {
        int row = r.Short(), col = r.Short(), look = r.Short();
        var value = r.Bytes(8);
        r.Skip(6);
        var tokens = r.Bytes(Math.Min((int)r.Short(), r.Left));
        var result = new OldResult(new OldFormula(tokens, r.Rest(), book, OldPlace.Cell));
        if (value[6] == 0xFF && value[7] == 0xFF)
        {
            // A text follows in a record of its own, unless it is empty.
            result.Holds = value[0] switch { 1 => Holds.Bool, 2 => Holds.Error, _ => Holds.Text };
            result.Number = value[2];
        }
        else
        {
            (result.Holds, result.Number) = (Holds.Number, BitConverter.ToDouble(value));
        }
        (_last, _lastAt) = (result, (row, col));
        Put(row, col, look, Holds.Formula, 0, result);
    }

    private void TakeRow(RecordReader r)
    {
        int row = r.Short();
        r.Skip(4);
        int height = r.Short();
        r.Skip(4);
        int flags = r.Short(), look = r.Short();
        bool isHidden = (flags & 0x20) != 0, isCustom = (flags & 0x40) != 0, hasLook = (flags & 0x80) != 0;
        var at = RowAt(row);
        at.Outline = flags & 7;
        List<XAttribute> all = [];
        if (hasLook)
        {
            all.Add(new XAttribute("s", looks.Cell(look & 0xFFF)));
            all.Add(new XAttribute("customFormat", 1));
        }
        // The highest bit says that the row has the usual height; Excel is confused by one that is told all the same.
        if ((height & 0x7FFF) is > 0 and <= 8190 and var h && ((height & 0x8000) == 0 && h != _rowHeight.Height || isCustom))
        {
            all.Add(new XAttribute("ht", (h / 20.0).ToString("R", CultureInfo.InvariantCulture)));
        }
        void Flag(string name, bool on)
        {
            if (on)
            {
                all.Add(new XAttribute(name, 1));
            }
        }
        Flag("hidden", isHidden);
        Flag("customHeight", isCustom);
        if (at.Outline > 0)
        {
            all.Add(new XAttribute("outlineLevel", at.Outline));
        }
        Flag("collapsed", (flags & 0x10) != 0);
        Flag("thickTop", (look & 0x1000) != 0);
        Flag("thickBot", (look & 0x2000) != 0);
        at.Attributes = [.. all];
    }

    // ---- Settings ----

    private static XAttribute? On(string name, bool on) => on ? new XAttribute(name, 1) : null;

    private static XAttribute? Off(string name, bool off) => off ? new XAttribute(name, 0) : null;

    private static string Text(double v) => v.ToString("R", CultureInfo.InvariantCulture);

    private bool TakeSetting(RecordReader r)
    {
        switch (r.Kind)
        {
            case 0x7D: // COLINFO
                TakeColumns(r);
                break;
            case 0x225: // DEFAULTROWHEIGHT
                _rowHeight = (r.Short(), r.Short());
                break;
            case 0x55:
                _colLetters = r.Short();
                break;
            case 0x99:
                _colWidth = r.Short() / 256.0;
                break;
            case 0xE5: // MERGEDCELLS
                for (int i = 0, n = r.Short(); i < n; i++)
                {
                    int row1 = r.Short(), row2 = r.Short(), col1 = r.Short(), col2 = r.Short();
                    if (row1 <= row2 && col1 <= col2 && col2 < OldFormula.Cols && (row1 != row2 || col1 != col2))
                    {
                        _merges.Add(OldBook.Grown(row1, row2, col1, col2));
                    }
                }
                break;
            case 0x81: // WSBOOL
                _settings = r.Short();
                break;
            case 0x23E: // WINDOW2
                _view = r.Short();
                _top = (r.Short(), r.Short());
                _gridColor = r.Short();
                r.Short();
                if (r.Left >= 4)
                {
                    (_zoomBreaks, _zoomNormal) = (r.Short(), r.Short());
                }
                break;
            case 0xA0: // SCL
                int above = r.Short(), below = r.Short();
                _zoom = below > 0 ? (int)Math.Round(above * 100.0 / below) : 0;
                break;
            case 0x41: // PANE
                {
                    int x = r.Short(), y = r.Short(), row = r.Short(), col = r.Short(), active = r.Byte();
                    var isFrozen = (_view & 8) != 0;
                    if (x > 0 || y > 0)
                    {
                        _pane = new XElement(N + "pane", x > 0 ? new XAttribute("xSplit", x) : null, y > 0 ? new XAttribute("ySplit", y) : null, new XAttribute("topLeftCell", A1.Cell(y > 0 ? row : 0, x > 0 ? Math.Min(col, 255) : 0)),
                            PaneName(active) is { } name ? new XAttribute("activePane", name) : null, isFrozen ? new XAttribute("state", (_view & 0x100) != 0 ? "frozen" : "frozenSplit") : null);
                    }
                    break;
                }
            case 0x1D: // SELECTION
                {
                    int pane = r.Byte(), row = r.Short(), col = r.Short(), which = r.Short(), count = r.Short();
                    var areas = new List<string>();
                    for (var i = 0; i < count && r.Left >= 6; i++)
                    {
                        areas.Add(Address(r.Short(), r.Short(), r.Byte(), r.Byte()));
                    }
                    if (areas.Count > 0 && _selections.Count < 4)
                    {
                        _selections.Add(new XElement(N + "selection", PaneName(pane) is { } name ? new XAttribute("pane", name) : null, new XAttribute("activeCell", A1.Cell(row, col & 0xFF)), which > 0 ? new XAttribute("activeCellId", which) : null, new XAttribute("sqref", string.Join(' ', areas))));
                    }
                    break;
                }
            case 0x862: // SHEETEXT
                r.Skip(12);
                var length = r.Int();
                var color = (int)(r.Int() & 0x7F);
                if (color is >= 8 and < 64 || length >= 0x28)
                {
                    NewColor? better = null;
                    if (r.Left >= 20)
                    {
                        r.Int();
                        better = LongColor(r);
                    }
                    _tab = color is >= 8 and < 64 || better?.Kind is 2 or 3 ? looks.Color("tabColor", color, better) : null;
                }
                break;
            case 0x1BA:
                _codeName = r.Text();
                break;
            case 0x26 or 0x27 or 0x28 or 0x29:
                _margins[r.Kind switch { 0x26 => "left", 0x27 => "right", 0x28 => "top", _ => "bottom" }] = r.Double();
                break;
            case 0x14 or 0x15:
                if (r.Left > 0)
                {
                    _headers[r.Kind == 0x14 ? "oddHeader" : "oddFooter"] = r.Text();
                }
                break;
            case 0x89C: // HEADERFOOTER
                r.Skip(28);
                _headerFlags = r.Short();
                r.Skip(8);
                foreach (var name in (string[])["evenHeader", "evenFooter", "firstHeader", "firstFooter"])
                {
                    if (r.Left >= 3)
                    {
                        _headers[name] = r.Text();
                    }
                }
                break;
            case 0xA1: // SETUP
                TakeSetup(r);
                break;
            case 0x1B or 0x1A: // breaks between pages
                for (int i = 0, n = r.Short(); i < n; i++)
                {
                    int at = r.Short(), from = r.Short(), to = r.Short();
                    var isRow = r.Kind == 0x1B;
                    if (at == 0 || to < from)
                    {
                        // Before the first row there is nothing to break.
                        continue;
                    }
                    (isRow ? _rowBreaks : _colBreaks).Add(new XElement(N + "brk", new XAttribute("id", at), from > 0 ? new XAttribute("min", from) : null, new XAttribute("max", isRow ? to >= 255 ? A1.MaxCols - 1 : to : to >= 65_535 ? A1.MaxRows - 1 : to), new XAttribute("man", 1)));
                }
                break;
            case 0x2A: _printsHeads = r.Short() != 0; break;
            case 0x2B: _printsGrid = r.Short() != 0; break;
            case 0x83: _centersAcross = r.Short() != 0; break;
            case 0x84: _centersDown = r.Short() != 0; break;
            case 0x12: _isLocked = r.Short() != 0; break;
            case 0x63: _locksObjects = r.Short() != 0; break;
            case 0xDD: _locksScenarios = r.Short() != 0; break;
            case 0x13: _password = r.Short(); break;
            case 0x868: // FEAT
                r.Skip(12);
                if (r.Short() == 2)
                {
                    Lose("editRanges");
                }
                break;
            case 0x867: // FEATHEADR
                r.Skip(12);
                if (r.Short() == 2)
                {
                    r.Skip(5);
                    _allowed = r.Left >= 4 ? r.Int() : null;
                }
                break;
            case 0x0D:
                _calculation["calcMode"] = (short)r.Short() switch { 0 => "manual", -1 or 2 => "autoNoTable", _ => "auto" };
                break;
            case 0x0C: _calculation["iterateCount"] = r.Short().ToString(CultureInfo.InvariantCulture); break;
            case 0x11: _calculation["iterate"] = r.Short() != 0 ? "1" : "0"; break;
            case 0x10: _calculation["iterateDelta"] = Text(r.Double()); break;
            case 0x0F: _calculation["refMode"] = r.Short() == 0 ? "R1C1" : "A1"; break;
            case 0xE9: Lose("background"); break;
            case 0xAE or 0xAF: Lose("scenarios"); break;
            case 0xB0: Lose("pivots"); break;
            case 0x1AD: Lose("queries"); break;
            case 0x866: Lose("headerPictures"); break;
            default:
                return false;
        }
        return true;
    }

    private static NewColor LongColor(RecordReader r)
    {
        int kind = (int)r.Int();
        var value = r.Int();
        return new NewColor(kind, value, r.Double() is var tint && double.IsFinite(tint) ? Math.Clamp(tint, -1, 1) : 0);
    }

    private static string? PaneName(int pane) => pane switch { 0 => "bottomRight", 1 => "topRight", 2 => "bottomLeft", _ => null };

    private static string Address(int row1, int row2, int col1, int col2) => A1.Range(OldBook.Grown(row1, row2, col1, col2));

    private void TakeColumns(RecordReader r)
    {
        int first = r.Short(), last = r.Short(), width = r.Short(), look = r.Short(), flags = r.Short();
        if (first >= OldFormula.Cols || last < first || _cols.Count > 4 * OldFormula.Cols)
        {
            return;
        }
        last = last >= OldFormula.Cols - 1 ? A1.MaxCols - 1 : last;
        var style = looks.Cell(look);
        var outline = (flags >> 8) & 7;
        _cols.Add(new XElement(N + "col", new XAttribute("min", first + 1), new XAttribute("max", last + 1), new XAttribute("width", Text(width / 256.0)), style > 0 ? new XAttribute("style", style) : null, On("hidden", (flags & 1) != 0),
            On("bestFit", (flags & 4) != 0), On("customWidth", (flags & 2) != 0), outline > 0 ? new XAttribute("outlineLevel", outline) : null, On("collapsed", (flags & 0x1000) != 0)));
    }

    private void TakeSetup(RecordReader r)
    {
        int paper = r.Short(), scale = r.Short(), first = (short)r.Short(), wide = r.Short(), tall = r.Short(), flags = r.Short(), across = r.Short(), down = r.Short();
        (_margins["header"], _margins["footer"]) = (r.Double(), r.Double());
        int copies = r.Left >= 2 ? r.Short() : 1;
        // Without a printer the paper, the scale and the direction mean nothing.
        var isKnown = (flags & 4) == 0;
        XAttribute? Of(string name, int value, bool isSaid) => isSaid ? new XAttribute(name, value) : null;
        _setup = new XElement(N + "pageSetup", Of("paperSize", paper, isKnown && paper is > 0 and < 256), Of("scale", scale, isKnown && scale is >= 10 and <= 400 && scale != 100), Of("firstPageNumber", first, (flags & 0x80) != 0 && first >= 0),
            Of("fitToWidth", wide, wide != 1), Of("fitToHeight", tall, tall != 1), (flags & 1) != 0 ? new XAttribute("pageOrder", "overThenDown") : null,
            isKnown && (flags & 0x40) == 0 ? new XAttribute("orientation", (flags & 2) != 0 ? "portrait" : "landscape") : null,
            On("blackAndWhite", (flags & 8) != 0), On("draft", (flags & 0x10) != 0), (flags & 0x20) != 0 ? new XAttribute("cellComments", (flags & 0x200) != 0 ? "atEnd" : "asDisplayed") : null, On("useFirstPageNumber", (flags & 0x80) != 0 && first >= 0),
            ((flags >> 10) & 3) is > 0 and var errors ? new XAttribute("errors", errors switch { 1 => "blank", 2 => "dash", _ => "NA" }) : null,
            Of("horizontalDpi", across, isKnown && across is > 0 and < 5000), Of("verticalDpi", down, isKnown && down is > 0 and < 5000), Of("copies", copies, isKnown && copies is > 1 and < 1000));
    }

    // ---- The new sheet ----

    /// <summary>Writes the sheet into the package.</summary>
    public void Write()
    {
        var before = Before();
        var after = After();
        using var ms = new MemoryStream();
        using (var w = XmlWriter.Create(ms, new XmlWriterSettings { Encoding = new System.Text.UTF8Encoding(false), NewLineHandling = NewLineHandling.Entitize }))
        {
            w.WriteStartDocument(true);
            w.WriteStartElement("worksheet", N.NamespaceName);
            w.WriteAttributeString("xmlns", "r", null, Sheet.RelNs.NamespaceName);
            foreach (var e in before)
            {
                e.WriteTo(w);
            }
            w.WriteStartElement("sheetData", N.NamespaceName);
            WriteRows(w);
            w.WriteEndElement();
            foreach (var e in after)
            {
                OoxmlPackage.Proper(e).WriteTo(w);
            }
            w.WriteEndElement();
        }
        package.Set(part, ms.ToArray(), XlsxWriter.SheetType);
    }

    private List<XElement> Before()
    {
        var all = new List<XElement?>();
        XElement? If(XElement e) => e.HasAttributes || e.HasElements ? e : null;
        all.Add(If(new XElement(N + "sheetPr", _codeName is { Length: > 0 } ? new XAttribute("codeName", _codeName) : null, On("filterMode", _isFiltered), _tab,
            If(new XElement(N + "outlinePr", On("applyStyles", (_settings & 0x20) != 0), Off("summaryBelow", (_settings & 0x40) == 0), Off("summaryRight", (_settings & 0x80) == 0))),
            If(new XElement(N + "pageSetUpPr", Off("autoPageBreaks", (_settings & 1) == 0), On("fitToPage", (_settings & 0x100) != 0))))));

        bool isBreaks = (_view & 0x800) != 0, isFrozen = (_view & 8) != 0;
        XAttribute? Zoom(string name, int value) => value is >= 10 and <= 400 && value != 100 ? new XAttribute(name, value) : null;
        // With a frozen head, what stands at the top left is that head.
        all.Add(new XElement(N + "sheetViews", new XElement(N + "sheetView", On("showFormulas", (_view & 1) != 0), Off("showGridLines", (_view & 2) == 0), Off("showRowColHeaders", (_view & 4) == 0), Off("showZeros", (_view & 0x10) == 0),
            On("rightToLeft", (_view & 0x40) != 0), On("tabSelected", (_view & 0x200) != 0), Off("showOutlineSymbols", (_view & 0x80) == 0), Off("defaultGridColor", (_view & 0x20) == 0), isBreaks ? new XAttribute("view", "pageBreakPreview") : null,
            _top is not (0, 0) ? new XAttribute("topLeftCell", A1.Cell(_top.Row, _top.Col & 0xFF)) : null, (_view & 0x20) == 0 && _gridColor is >= 0 and <= 64 ? new XAttribute("colorId", _gridColor) : null,
            Zoom("zoomScale", _zoom), Zoom("zoomScaleNormal", isBreaks ? _zoomNormal : _zoom), Zoom("zoomScaleSheetLayoutView", _zoomBreaks), new XAttribute("workbookViewId", 0),
            _pane, _pane is null ? _selections.Take(1).Select(s => new XElement(s.Name, s.Attributes().Where(a => a.Name != "pane"))) : _selections)));

        int rows = _rows.Values.Select(x => x.Outline).DefaultIfEmpty(0).Max(), cols = _cols.Select(c => (int?)c.Attribute("outlineLevel") ?? 0).DefaultIfEmpty(0).Max();
        var height = _rowHeight.Height is > 0 and <= 8190 ? _rowHeight.Height / 20.0 : 12.75;
        all.Add(new XElement(N + "sheetFormatPr", _colLetters is { } letters and not 8 and < 256 ? new XAttribute("baseColWidth", letters) : null, _colWidth is { } width ? new XAttribute("defaultColWidth", Text(width)) : null,
            new XAttribute("defaultRowHeight", Text(height)), On("customHeight", (_rowHeight.Flags & 1) != 0), On("zeroHeight", (_rowHeight.Flags & 2) != 0), On("thickTop", (_rowHeight.Flags & 4) != 0), On("thickBottom", (_rowHeight.Flags & 8) != 0),
            rows > 0 ? new XAttribute("outlineLevelRow", rows) : null, cols > 0 ? new XAttribute("outlineLevelCol", cols) : null));

        var sorted = _cols.OrderBy(c => (int)c.Attribute("min")!).ToList();
        for (var i = sorted.Count - 1; i > 0; i--)
        {
            // They must not overlap.
            if ((int)sorted[i].Attribute("min")! <= (int)sorted[i - 1].Attribute("max")!)
            {
                sorted.RemoveAt(i);
            }
        }
        all.Add(If(new XElement(N + "cols", sorted)));
        return [.. all.OfType<XElement>()];
    }

    private void WriteRows(XmlWriter w)
    {
        const string ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var shared = 0;
        foreach (var (row, at) in _rows)
        {
            if (at.Cells.Count == 0 && at.Attributes.Length == 0)
            {
                continue;
            }
            w.WriteStartElement("row", ns);
            w.WriteAttributeString("r", (row + 1).ToString(CultureInfo.InvariantCulture));
            foreach (var a in at.Attributes)
            {
                w.WriteAttributeString(a.Name.LocalName, a.Value);
            }
            var cells = CollectionsMarshal.AsSpan(at.Cells);
            for (var i = 1; i < cells.Length; i++)
            {
                if (cells[i].Col <= cells[i - 1].Col)
                {
                    // Out of order, or twice: the later one counts.
                    var kept = at.Cells.GroupBy(c => c.Col).Select(g => g.Last()).OrderBy(c => c.Col).ToList();
                    cells = CollectionsMarshal.AsSpan(kept);
                    break;
                }
            }
            foreach (ref readonly var c in cells)
            {
                WriteCell(w, ns, row, c, ref shared);
            }
            w.WriteEndElement();
        }
    }

    private void WriteCell(XmlWriter w, string ns, int row, in OldCell c, ref int shared)
    {
        w.WriteStartElement("c", ns);
        w.WriteAttributeString("r", A1.Cell(row, c.Col));
        if (looks.Cell(c.Look) is > 0 and var style)
        {
            w.WriteAttributeString("s", style.ToString(CultureInfo.InvariantCulture));
        }
        var (holds, number, text) = (c.Holds, c.Number, (string?)null);
        Action? formula = null;
        if (c.Other is OldResult result)
        {
            (holds, number, text) = (result.Holds, result.Number, result.Text);
            formula = Formula(w, ns, row, c.Col, result, ref shared);
        }
        if (holds == Holds.CommonText && number >= book.Texts.Count)
        {
            // For a cell with a text that is not there Excel takes the whole file for a damaged one.
            Lose("damaged");
            holds = Holds.Nothing;
        }
        var type = holds switch { Holds.CommonText => "s", Holds.Bool => "b", Holds.Error => "e", Holds.Text => formula is null ? "inlineStr" : "str", _ => null };
        if (type is not null)
        {
            w.WriteAttributeString("t", type);
        }
        formula?.Invoke();
        switch (holds)
        {
            case Holds.Number when double.IsFinite(number):
                w.WriteElementString("v", ns, Text(number));
                break;
            case Holds.CommonText or Holds.Bool:
                w.WriteElementString("v", ns, ((long)number).ToString(CultureInfo.InvariantCulture));
                break;
            case Holds.Error:
                w.WriteElementString("v", ns, OldFormula.ErrorText((int)number) ?? "#VALUE!");
                break;
            case Holds.Text when formula is null:
                looks.Text("is", c.Other is OldText own ? own : new OldText(text ?? "", null)).WriteTo(w);
                break;
            case Holds.Text:
                SharedStrings.WriteText(w, "v", XText.Encode(text ?? ""));
                break;
        }
        w.WriteEndElement();
    }

    /// <summary>What writes the formula of a cell; null when it has none in the new file, or none that can be said there: then its last result stays.</summary>
    private Action? Formula(XmlWriter w, string ns, int row, int col, OldResult result, ref int shared)
    {
        void Write(string? text, params ReadOnlySpan<(string Name, string Value)> attributes)
        {
            w.WriteStartElement("f", ns);
            foreach (var (name, value) in attributes)
            {
                w.WriteAttributeString(name, value);
            }
            if (text is not null)
            {
                w.WriteString(OoxmlPackage.Proper(text));
            }
            w.WriteEndElement();
        }
        if (result.Formula.PointsTo is not { } to)
        {
            if (book.Room(result.Formula.Text(row, col)) is not { } plain)
            {
                Lose("formulas");
                book.LostFormulas++;
                return null;
            }
            return () => Write(plain);
        }
        var common = _common.GetValueOrDefault(to) ?? (_common.Count < 5_000 ? _common.Values.FirstOrDefault(x => x.Area.Contains(row, col)) : null);
        if (common is null)
        {
            Lose("formulas");
            book.LostFormulas++;
            return null;
        }
        if (common.IsArray || common.Table is not null)
        {
            if (row != common.Area.Row1 || col != common.Area.Col1)
            {
                // A result of the array or of the table.
                return null;
            }
            if (common.Table is { } table)
            {
                return () => Write(null, [("t", "dataTable"), ("ref", A1.Range(common.Area)), .. table.Select(a => (a.Name.LocalName, a.Value))]);
            }
            if (book.Room(common.Formula!.Text(row, col)) is not { } array)
            {
                Lose("formulas");
                book.LostFormulas++;
                return null;
            }
            return () => Write(array, [("t", "array"), ("ref", A1.Range(common.Area))]);
        }
        if (common.Number >= 0 && common.Formula!.Fits(common.First.Row, common.First.Col, row, col))
        {
            var known = common.Number.ToString(CultureInfo.InvariantCulture);
            return () => Write(null, [("t", "shared"), ("si", known)]);
        }
        if (book.Room(common.Formula!.Text(row, col)) is not { } text)
        {
            Lose("formulas");
            book.LostFormulas++;
            return null;
        }
        if (common.Number >= 0 || !common.Area.Contains(row, col))
        {
            return () => Write(text);
        }
        (common.Number, common.First) = (shared++, (row, col));
        var id = common.Number.ToString(CultureInfo.InvariantCulture);
        var area = A1.Range(common.Area with { Row1 = row, Col1 = Math.Min(col, common.Area.Col1) });
        return () => Write(text, [("t", "shared"), ("ref", area), ("si", id)]);
    }

    private List<XElement> After()
    {
        var all = new List<XElement?>();
        if (_isLocked)
        {
            // What is allowed has a bit for each; without the record nothing is but selecting.
            var allowed = _allowed ?? 0x4400;
            string[] names = ["formatCells", "formatColumns", "formatRows", "insertColumns", "insertRows", "insertHyperlinks", "deleteColumns", "deleteRows", "", "sort", "autoFilter", "pivotTables"];
            all.Add(new XElement(N + "sheetProtection", _password != 0 ? new XAttribute("password", _password.ToString("X4", CultureInfo.InvariantCulture)) : null, new XAttribute("sheet", 1), On("objects", _locksObjects), On("scenarios", _locksScenarios),
                names.Select((name, i) => name.Length > 0 && (allowed >> (i + 2) & 1) != 0 ? new XAttribute(name, 0) : null), On("selectLockedCells", (allowed & 0x400) == 0), On("selectUnlockedCells", (allowed & 0x4000) == 0)));
        }
        all.Add(Filter());
        if (_merges.Count > 0)
        {
            // They must not overlap. Those that reach down to the row lie beside each other, so there are never many of them.
            var kept = new List<Area>();
            var open = new List<Area>();
            foreach (var m in _merges.OrderBy(m => m.Row1).ThenBy(m => m.Col1))
            {
                open.RemoveAll(o => o.Row2 < m.Row1);
                if (!open.Exists(o => o.Overlaps(m)))
                {
                    open.Add(m);
                    kept.Add(m);
                }
            }
            all.Add(new XElement(N + "mergeCells", new XAttribute("count", kept.Count), kept.Select(m => new XElement(N + "mergeCell", new XAttribute("ref", A1.Range(m))))));
        }
        all.AddRange(Rules());
        all.Add(Checks());
        all.Add(Links());
        XElement? If(XElement e) => e.HasAttributes || e.HasElements ? e : null;
        all.Add(If(new XElement(N + "printOptions", On("horizontalCentered", _centersAcross), On("verticalCentered", _centersDown), On("headings", _printsHeads), On("gridLines", _printsGrid))));
        XAttribute Margin(string name, double usual) => new(name, Text(_margins.TryGetValue(name, out var v) && double.IsFinite(v) && v is >= 0 and < 49 ? v : usual));
        all.Add(new XElement(N + "pageMargins", Margin("left", 0.75), Margin("right", 0.75), Margin("top", 1), Margin("bottom", 1), Margin("header", 0.5), Margin("footer", 0.5)));
        all.Add(_setup is null ? null : If(_setup));
        string[] order = ["oddHeader", "oddFooter", "evenHeader", "evenFooter", "firstHeader", "firstFooter"];
        all.Add(If(new XElement(N + "headerFooter", On("differentOddEven", (_headerFlags & 1) != 0), On("differentFirst", (_headerFlags & 2) != 0), _headerFlags != 0 ? Off("scaleWithDoc", (_headerFlags & 4) == 0) : null, _headerFlags != 0 ? Off("alignWithMargins", (_headerFlags & 8) == 0) : null,
            order.Where(o => _headers.GetValueOrDefault(o) is { Length: > 0 }).Select(o => new XElement(N + o, XText.Encode(_headers[o]))))));
        all.Add(Breaks("rowBreaks", _rowBreaks));
        all.Add(Breaks("colBreaks", _colBreaks));
        all.AddRange(Objects());
        all.Add(Tables());
        return [.. all.OfType<XElement>()];
    }

    private static XElement? Breaks(string name, List<XElement> all) => all.Count == 0 ? null : new XElement(N + name, new XAttribute("count", all.Count), new XAttribute("manualBreakCount", all.Count), all);
}
