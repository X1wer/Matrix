// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;
using static Matrix.Sheets.Files.Binary.Make;

namespace Matrix.Sheets.Files.Foreign;

/// <summary>Reads a sheet of a document, row by row.</summary>
internal sealed partial class OpenSheet(OpenReading reading, int number, XElement? view)
{
    /// <summary>So many empty rows or cells with a look of their own are written one by one; a longer stretch is no work of anybody.</summary>
    private const int MostEmpty = 200_000;

    /// <summary>A cell takes no more.</summary>
    private const int MostLetters = 32_767;

    private readonly NewBook _book = reading.Book;
    private readonly NewSheet _sheet = reading.Book.Sheets[number];

    /// <summary>The columns with the look of their empty cells and its number.</summary>
    private readonly List<(int First, int Last, string? Style, int Look)> _cols = [];

    /// <summary>Which cells have a style that asks for a colouring rule, or ask for something to be typed.</summary>
    private readonly Dictionary<string, List<Area>> _ruled = new(StringComparer.Ordinal), _checked = new(StringComparer.Ordinal);

    private readonly List<(int First, int Last, bool Wide)> _heads = [];
    private readonly List<(int First, int Last, double? Width, bool Own, bool Hidden, int Level, bool Folded, int Look)> _colsRead = [];
    private int _col;
    private int _row;
    private bool _foldedCol;
    private bool _foldedRow;

    private static string? T(XmlReader r, string name) => r.GetAttribute(name, Odf.Table.NamespaceName);

    private static string? T(XElement e, string name) => (string?)e.Attribute(Odf.Table + name);

    private static int Times(string? text) => Math.Clamp(Foreign.Whole(text) ?? 1, 1, A1.MaxRows);

    public void Read(XmlReader r)
    {
        var style = T(r, "style-name");
        var about = reading.Styles.Properties("table", style);
        _sheet.State = Odf.Get(about, Odf.Table + "display") == "false" ? "hidden" : null;
        _sheet.IsRightToLeft = Odf.Get(about, Odf.Style + "writing-mode")?.StartsWith("rl", StringComparison.Ordinal) == true;
        _sheet.TabColor = about?.Attributes().FirstOrDefault(a => a.Name.LocalName == "tab-color")?.Value is { } tab && Foreign.Color(tab) is >= 0 and var c ? c : null;
        var isLocked = T(r, "protected") == "true";
        var hasPassword = T(r, "protection-key") is { Length: > 0 };
        var areas = T(r, "print-ranges");
        View();
        Page(Odf.Get(reading.Styles.Find("table", style), Odf.Style + "master-page-name"));
        XElement? allowed = null;
        if (Foreign.Enter(r))
        {
            while (Foreign.Next(r))
            {
                if (r.NamespaceURI != Odf.Table.NamespaceName && r.LocalName is not ("conditional-formats" or "forms" or "sparkline-groups" or "table-protection"))
                {
                    r.Skip();
                    continue;
                }
                switch (r.LocalName)
                {
                    case "table-column" or "table-columns" or "table-header-columns" or "table-column-group":
                        Columns(r, 0, false);
                        break;
                    case "table-row" or "table-rows" or "table-header-rows" or "table-row-group":
                        ColumnsAreDone();
                        Rows(r, 0, false);
                        break;
                    case "shapes":
                        foreach (var shape in OoxmlPackage.Element(r).Elements())
                        {
                            Shape(shape, null);
                        }
                        break;
                    case "forms":
                        if (OoxmlPackage.Element(r).Descendants().Any(e => e.Name.LocalName is "button" or "checkbox" or "radio" or "listbox" or "combobox" or "text" or "textarea" or "value-range" or "date" or "number"))
                        {
                            _book.Lost.Add("controls");
                        }
                        break;
                    case "table-source" or "dde-source":
                        // The cells are what was last seen in the other file.
                        _book.Lost.Add("queries");
                        r.Skip();
                        break;
                    case "scenario":
                        _book.Lost.Add("scenarios");
                        r.Skip();
                        break;
                    case "named-expressions":
                        reading.Names(OoxmlPackage.Element(r), number);
                        break;
                    case "conditional-formats":
                        OwnRules(OoxmlPackage.Element(r));
                        break;
                    case "sparkline-groups":
                        _book.Lost.Add("sparklines");
                        r.Skip();
                        break;
                    case "table-protection":
                        allowed = OoxmlPackage.Element(r);
                        break;
                    default:
                        r.Skip();
                        break;
                }
            }
            Foreign.Leave(r);
        }
        ColumnsAreDone();
        StyledRules();
        Checked();
        if (isLocked)
        {
            if (hasPassword)
            {
                _book.Lost.Add("sheetPassword");
            }
            bool May(string what) => allowed?.Attributes().Any(a => a.Name.LocalName == what && a.Value == "true") == true;
            _sheet.Lock = E("sheetProtection", new XAttribute("sheet", 1), new XAttribute("objects", 1), new XAttribute("scenarios", 1), Off("insertColumns", May("insert-columns")), Off("insertRows", May("insert-rows")), Off("deleteColumns", May("delete-columns")), Off("deleteRows", May("delete-rows")),
                Off("autoFilter", May("use-autofilter")), Off("pivotTables", May("use-pivot")), On("selectLockedCells", allowed is not null && !May("select-protected-cells")), On("selectUnlockedCells", allowed is not null && !May("select-unprotected-cells")));
        }
        if (areas is not null)
        {
            reading.Paper(number, "Print_Area", OpenFormula.Cells(areas, _book, number).Where(a => a.Sheet == number).Select(a => a.Area));
        }
        var (rows, cols) = (_heads.Where(h => !h.Wide).ToList(), _heads.Where(h => h.Wide).ToList());
        if (_heads.Count > 0)
        {
            // Columns first, as Excel writes it.
            reading.Paper(number, "Print_Titles", [.. cols.Take(1).Select(h => new Area(0, h.First, A1.MaxRows - 1, h.Last)), .. rows.Take(1).Select(h => new Area(h.First, 0, h.Last, A1.MaxCols - 1))]);
        }
    }

    // ---- The view and the paper ----

    private void View()
    {
        string? Of(string name) => OpenReading.Setting(view, name);
        int Number(string name) => Foreign.Whole(Of(name)) ?? 0;
        _sheet.HidesGrid = Of("ShowGrid") == "false";
        _sheet.HidesHeads = Of("HasColumnRowHeaders") == "false";
        _sheet.HidesZeros = Of("ShowZeroValues") == "false";
        _sheet.Zoom = Of("ZoomType") is null or "0" ? Foreign.Whole(Of("ZoomValue")) ?? 100 : 100;
        // 2: the part above or beside the line stands still; 1: both parts can be scrolled.
        _sheet.Frozen = (Number("VerticalSplitMode") == 2 ? Number("VerticalSplitPosition") : 0, Number("HorizontalSplitMode") == 2 ? Number("HorizontalSplitPosition") : 0);
        _sheet.Active = view is null ? null : new CellPos(Math.Clamp(Number("CursorPositionY"), 0, A1.MaxRows - 1), Math.Clamp(Number("CursorPositionX"), 0, A1.MaxCols - 1));
    }

    private void Page(string? master)
    {
        if (master is null || !reading.Styles.Masters.TryGetValue(master, out var page))
        {
            return;
        }
        var layout = Odf.Get(page, Odf.Style + "page-layout-name") is { } name ? reading.Styles.Pages.GetValueOrDefault(name) : null;
        var p = layout?.Element(Odf.Style + "page-layout-properties");
        string? Fo(string of) => Odf.Get(p, Odf.Fo + of);
        string? St(string of) => Odf.Get(p, Odf.Style + of);
        double Margin(string side, double usual) => (Odf.Points(Fo("margin-" + side)) ?? Odf.Points(Fo("margin"))) / 72 ?? usual;
        // The margin of the page ends at the header here, and at the cells in a new file.
        double Room(string which)
        {
            var part = page.Element(Odf.Style + which);
            if (part is null || Odf.Get(part, Odf.Style + "display") == "false")
            {
                return 0;
            }
            var space = layout?.Element(Odf.Style + which + "-style")?.Element(Odf.Style + "header-footer-properties");
            return ((Odf.Points(Odf.Get(space, Odf.Svg + "height")) ?? Odf.Points(Odf.Get(space, Odf.Fo + "min-height")) ?? 0) + (Odf.Points(Odf.Get(space, Odf.Fo + (which == "header" ? "margin-bottom" : "margin-top"))) ?? 0)) / 72;
        }
        double top = Margin("top", 0.75), bottom = Margin("bottom", 0.75);
        _sheet.Page.Add(Foreign.Margins(Margin("left", 0.7), Margin("right", 0.7), top + Room("header"), bottom + Room("footer"), top, bottom));
        var center = St("table-centering");
        var printed = St("print") ?? "";
        _sheet.Page.Add(E("printOptions", On("horizontalCentered", center is "both" or "horizontal"), On("verticalCentered", center is "both" or "vertical"), On("headings", printed.Contains("headers", StringComparison.Ordinal)), On("gridLines", printed.Contains("grid", StringComparison.Ordinal))));

        double? wide = Odf.Points(Fo("page-width")), high = Odf.Points(Fo("page-height"));
        var isLying = St("print-orientation") is { } way ? way == "landscape" : wide > high;
        int? Many(string of) => Foreign.Whole(St(of)) is >= 0 and <= 1000 and var n ? n : null;
        int? pages = Many("scale-to-pages"), across = Many("scale-to-X"), down = Many("scale-to-Y");
        var fits = pages is > 0 || across is > 0 || down is > 0;
        _sheet.FitsToPages = fits;
        // All of it on so many pages, whichever way: the nearest is so many down.
        (across, down) = across is null && down is null && pages is > 0 ? (1, pages) : (across, down);
        var scale = Foreign.Real(St("scale-to")?.TrimEnd('%'));
        var first = Foreign.Whole(St("first-page-number"));
        _sheet.Page.Add(E("pageSetup", new XAttribute("paperSize", PaperSize(wide, high) ?? 9), !fits && scale is >= 10 and <= 400 and not 100 ? new XAttribute("scale", (int)Math.Round(scale.Value)) : null, first is > 0 ? new XAttribute("firstPageNumber", first) : null,
            fits && across != 1 ? new XAttribute("fitToWidth", across ?? 0) : null, fits && down != 1 ? new XAttribute("fitToHeight", down ?? 0) : null, St("print-page-order") == "ltr" ? new XAttribute("pageOrder", "overThenDown") : null,
            new XAttribute("orientation", isLying ? "landscape" : "portrait"), printed.Contains("annotations", StringComparison.Ordinal) ? new XAttribute("cellComments", "atEnd") : null, On("useFirstPageNumber", first is > 0)));

        string? Words(string which)
        {
            var part = page.Element(Odf.Style + which);
            return part is null || Odf.Get(part, Odf.Style + "display") == "false" ? null : HeaderCode(part) is { Length: > 0 and <= 255 } code ? code : null;
        }
        string? header = Words("header"), footer = Words("footer"), evenHeader = Words("header-left"), evenFooter = Words("footer-left"), firstHeader = Words("header-first"), firstFooter = Words("footer-first");
        bool isEven = evenHeader is not null || evenFooter is not null, isFirst = firstHeader is not null || firstFooter is not null;
        XElement? One(string of, string? code) => code is null ? null : E(of, XText.Encode(code));
        _sheet.Page.Add(E("headerFooter", On("differentOddEven", isEven), On("differentFirst", isFirst), One("oddHeader", header), One("oddFooter", footer), isEven ? One("evenHeader", evenHeader ?? header) : null, isEven ? One("evenFooter", evenFooter ?? footer) : null,
            isFirst ? One("firstHeader", firstHeader) : null, isFirst ? One("firstFooter", firstFooter) : null));
    }

    /// <summary>The number Excel gives to a size of paper, in points; the two sides may come in any order.</summary>
    private static int? PaperSize(double? a, double? b)
    {
        if (a is not { } x || b is not { } y)
        {
            // A4, unless it says something else.
            return null;
        }
        var (small, large) = (Math.Min(x, y), Math.Max(x, y));
        (int Number, double Small, double Large)[] known = [(9, 595.3, 841.9), (8, 841.9, 1190.6), (11, 419.5, 595.3), (70, 297.6, 419.5), (1, 612, 792), (5, 612, 1008), (3, 792, 1224), (7, 522, 756), (12, 728.5, 1031.8), (13, 515.9, 728.5)];
        return known.Where(k => Math.Abs(k.Small - small) < 5 && Math.Abs(k.Large - large) < 5).Select(k => (int?)k.Number).FirstOrDefault();
    }

    private static string HeaderCode(XElement part)
    {
        var sb = new StringBuilder();
        void Inline(XElement e, int depth)
        {
            foreach (var node in e.Nodes())
            {
                if (node is System.Xml.Linq.XText t)
                {
                    sb.Append(Foreign.Plain(Regex.Replace(t.Value, @"\s+", " ")));
                }
                else if (node is XElement x && depth < 20)
                {
                    switch (x.Name.LocalName)
                    {
                        case "page-number": sb.Append("&P"); break;
                        case "page-count": sb.Append("&N"); break;
                        case "date": sb.Append("&D"); break;
                        case "time": sb.Append("&T"); break;
                        case "sheet-name": sb.Append("&A"); break;
                        case "file-name": sb.Append(Odf.Get(x, Odf.Text + "display") is "path" or "full" ? "&Z&F" : "&F"); break;
                        case "s": sb.Append(' ', Math.Clamp(Foreign.Whole(Odf.Get(x, Odf.Text + "c")) ?? 1, 1, 100)); break;
                        case "line-break": sb.Append('\n'); break;
                        default: Inline(x, depth + 1); break;
                    }
                }
            }
        }
        void Lines(XElement e)
        {
            var isFirst = true;
            foreach (var p in e.Elements(Odf.Text + "p").Take(50))
            {
                sb.Append(isFirst ? "" : "\n");
                Inline(p, 0);
                isFirst = false;
            }
        }
        foreach (var (name, code) in new[] { ("region-left", "&L"), ("region-center", "&C"), ("region-right", "&R") })
        {
            if (part.Element(Odf.Style + name) is { } region && region.Value.Length + region.Descendants().Count() > 1)
            {
                sb.Append(code);
                Lines(region);
            }
        }
        if (sb.Length == 0 && part.Elements(Odf.Text + "p").Any(p => p.Nodes().Any()))
        {
            sb.Append("&C");
            Lines(part);
        }
        return sb.ToString();
    }

    // ---- Columns ----

    private int _depth;

    /// <summary>Groups lie within groups a few levels deep; a file with thousands would end the program.</summary>
    private static void NotTooDeep(int depth)
    {
        if (depth > 200)
        {
            throw new XmlException("nested too deeply");
        }
    }

    private void Columns(XmlReader r, int level, bool hidden)
    {
        if (r.LocalName == "table-column")
        {
            Column(OoxmlPackage.Element(r), level, hidden);
            return;
        }
        var (isGroup, isHead, from) = (r.LocalName == "table-column-group", r.LocalName == "table-header-columns", _col);
        var isFolded = isGroup && T(r, "display") == "false";
        if (!Foreign.Enter(r))
        {
            return;
        }
        while (Foreign.Next(r))
        {
            if (r.LocalName is "table-column" or "table-columns" or "table-header-columns" or "table-column-group")
            {
                NotTooDeep(++_depth);
                Columns(r, isGroup ? level + 1 : level, hidden || isFolded);
                _depth--;
            }
            else
            {
                r.Skip();
            }
        }
        Foreign.Leave(r);
        _foldedCol = isFolded;
        if (isHead && _col > from)
        {
            _heads.Add((from, Math.Min(_col, A1.MaxCols) - 1, true));
        }
    }

    private void Column(XElement e, int level, bool hidden)
    {
        var many = Times(T(e, "number-columns-repeated"));
        var last = (int)Math.Min((long)_col + many - 1, A1.MaxCols - 1);
        if (last < _col)
        {
            return;
        }
        var p = reading.Styles.Properties("table-column", T(e, "style-name"));
        var width = Odf.Points(Odf.Get(p, Odf.Style + "column-width"));
        var isAway = hidden || T(e, "visibility") is "collapse" or "filter";
        var style = T(e, "default-cell-style-name");
        var look = reading.NumberOf(style);
        if (Odf.Get(p, Odf.Fo + "break-before") == "page")
        {
            _sheet.ColBreaks.Add(_col);
        }
        _colsRead.Add((_col, last, width is > 0 ? Foreign.Letters(width.Value) : null, Odf.Get(p, Odf.Style + "use-optimal-column-width") != "true", isAway || width == 0, level, _foldedCol, look));
        _cols.Add((_col, last, style, look));
        _foldedCol = false;
        _col = last + 1;
    }

    private void ColumnsAreDone()
    {
        if (_colsRead.Count == 0)
        {
            return;
        }
        // The columns to the edge of the sheet, which nobody has touched, tell the usual width.
        if (_colsRead[^1] is { Hidden: false, Width: { } usual } rest && rest.Last - rest.First > 200 && Math.Abs(usual - 9.140625) > 0.01)
        {
            _sheet.UsualWidth = usual;
        }
        var plain = _sheet.UsualWidth ?? 9.140625;
        foreach (var c in _colsRead)
        {
            var isUsual = c.Width is null || Math.Abs(c.Width.Value - plain) < 0.01;
            _sheet.Cols(c.First, c.Last, isUsual ? null : c.Width, c.Own && !isUsual, c.Hidden, c.Level, c.Folded, c.Look);
        }
        _colsRead.Clear();
    }

    private int _at;

    /// <summary>The column a cell is in; the cells come from left to right.</summary>
    private (string? Style, int Look) ColumnOf(int col)
    {
        if (_at >= _cols.Count || _cols[_at].First > col)
        {
            _at = 0;
        }
        while (_at < _cols.Count && _cols[_at].Last < col)
        {
            _at++;
        }
        return _at < _cols.Count && _cols[_at].First <= col ? (_cols[_at].Style, _cols[_at].Look) : default;
    }

    // ---- Rows ----

    private void Rows(XmlReader r, int level, bool hidden)
    {
        if (r.LocalName == "table-row")
        {
            Row(OoxmlPackage.Element(r), level, hidden);
            return;
        }
        var (isGroup, isHead, from) = (r.LocalName == "table-row-group", r.LocalName == "table-header-rows", _row);
        var isFolded = isGroup && T(r, "display") == "false";
        if (!Foreign.Enter(r))
        {
            return;
        }
        while (Foreign.Next(r))
        {
            if (r.LocalName is "table-row" or "table-rows" or "table-header-rows" or "table-row-group")
            {
                NotTooDeep(++_depth);
                Rows(r, isGroup ? level + 1 : level, hidden || isFolded);
                _depth--;
            }
            else
            {
                r.Skip();
            }
        }
        Foreign.Leave(r);
        _foldedRow = isFolded;
        if (isHead && _row > from)
        {
            _heads.Add((from, Math.Min(_row, A1.MaxRows) - 1, false));
        }
    }

    private readonly List<(int Col, int Many, int Look, NewCell Cell)> _cells = [];

    private void Row(XElement e, int level, bool hidden)
    {
        var many = (int)Math.Min(Times(T(e, "number-rows-repeated")), A1.MaxRows - (long)_row);
        if (many <= 0)
        {
            return;
        }
        var p = reading.Styles.Properties("table-row", T(e, "style-name"));
        var height = Odf.Points(Odf.Get(p, Odf.Style + "row-height"));
        var isOwn = height is not null && Odf.Get(p, Odf.Style + "use-optimal-row-height") == "false";
        if (Odf.Get(p, Odf.Fo + "break-before") == "page")
        {
            _sheet.RowBreaks.Add(_row);
        }
        var rowStyle = T(e, "default-cell-style-name");
        _cells.Clear();
        var (col, rowLook, hasContent) = (0, reading.NumberOf(rowStyle), false);
        foreach (var c in e.Elements().Where(c => c.Name == Odf.Table + "table-cell" || c.Name == Odf.Table + "covered-table-cell"))
        {
            var times = (int)Math.Min(Times(T(c, "number-columns-repeated")), A1.MaxCols - (long)col);
            if (times <= 0)
            {
                break;
            }
            var own = T(c, "style-name");
            var style = own ?? rowStyle ?? ColumnOf(col).Style;
            var look = reading.NumberOf(style);
            var cell = Cell(c, col, style, ref look);
            if (cell.IsEmpty)
            {
                // To the edge of the sheet: that is the row, not its cells.
                if (own is not null && col + times >= A1.MaxCols && look != ColumnOf(A1.MaxCols - 1).Look && times > 100)
                {
                    rowLook = look;
                }
                else if (own is not null)
                {
                    _cells.Add((col, Math.Min(times, 1024), look, cell));
                }
            }
            else
            {
                hasContent = true;
                _cells.Add((col, times, look, cell));
            }
            Marks(c, own, col, times, many);
            col += times;
        }
        var isAway = hidden || T(e, "visibility") is "collapse" or "filter";
        var about = new NewRow(height is { } h && (isOwn || Math.Abs(h - _sheet.UsualHeight) > 0.3) ? h : null, isOwn, isAway, level, _foldedRow, rowLook);
        _foldedRow = false;
        var width = _cells.Sum(c => (long)c.Many);
        // Of rows without anything in them only so many are worth writing down, and of none the plain ones.
        var written = hasContent ? many : about.IsPlain && _cells.TrueForAll(c => c.Look == ColumnOf(c.Col).Look) ? 0 : (int)Math.Min(many, MostEmpty / Math.Max(1, width));
        written = !hasContent && many > 100_000 && width == 0 ? 0 : written;
        _book.CountCells(width * Math.Min(written, 1), false);
        for (var i = 0; i < written; i++)
        {
            if (i > 0)
            {
                _book.CountCells(Math.Max(1, width), true);
            }
            if (!_sheet.Begin(_row + i, about))
            {
                break;
            }
            foreach (var (at, times, look, cell) in _cells)
            {
                if (cell.IsEmpty && rowLook == 0 && look == ColumnOf(at).Look && ColumnOf(at + times - 1).Look == look)
                {
                    continue;
                }
                if (times > 1 && !cell.IsEmpty)
                {
                    _book.CountCells(times - 1, true);
                }
                for (var k = 0; k < times; k++)
                {
                    _sheet.Put(at + k, look, cell.Formula is not null && cell.Array is not null && (i > 0 || k > 0) ? cell with { Formula = null, Array = null, Common = cell.Holds == NewHolds.Text ? _book.Text(new NewText(cell.Text ?? "")) : -1 } : cell);
                }
            }
            _sheet.End();
        }
        _row += many;
    }

    // ---- Cells ----

    private NewCell Cell(XElement e, int col, string? style, ref int look)
    {
        string? Of(string name) => (string?)e.Attribute(Odf.Office + name);
        if (!e.HasElements && !e.HasAttributes)
        {
            return default;
        }
        var kind = Of("value-type") ?? "";
        var words = e.HasElements ? Words(e) : default;
        // Newer files say of an error that it is one; the text is what is seen.
        var isError = kind == "error" || (string?)e.Attribute(Odf.Calc + "value-type") == "error";
        var error = isError ? Foreign.Error(Of("string-value") is { Length: > 0 } said ? said : words.Letters) ?? "#VALUE!" : null;
        NewCell value = kind switch
        {
            _ when error is not null => new NewCell(NewHolds.Error, 0, error),
            "float" or "currency" or "percentage" when Foreign.Real(Of("value")) is { } n => new NewCell(NewHolds.Number, n),
            "date" when Foreign.Day(Of("date-value"), _book.Date1904) is { } day => new NewCell(NewHolds.Number, day),
            "time" when Duration(Of("time-value")) is { } time => new NewCell(NewHolds.Number, time),
            "boolean" => new NewCell(NewHolds.Bool, Of("boolean-value") is "true" or "1" ? 1 : 0),
            _ => (words.Letters is { Length: > 0 } ? words.Letters : Of("string-value") ?? "") is { Length: > 0 } text ? new NewCell(NewHolds.Text, 0, text) : default,
        };
        if (value.Holds == NewHolds.Number && kind is "date" or "time" or "percentage" && (style is null ? null : reading.Styles.Look(style).Format) is null or "General")
        {
            // A day nobody has given a format would be shown as 46380.
            look = _book.Looks.Cell((style is null ? new NewLook() : reading.Styles.Look(style)) with { Format = kind switch { "percentage" => "0.00%", "time" => "h:mm:ss", _ => value.Number % 1 == 0 ? BuiltInFormats.ShortDate : BuiltInFormats.ShortDateTime } });
        }
        if (T(e, "formula") is { } written)
        {
            if (reading.Formula(written, _row, col) is { } formula)
            {
                var (rows, cols) = (Foreign.Whole(T(e, "number-matrix-rows-spanned")) ?? 0, Foreign.Whole(T(e, "number-matrix-columns-spanned")) ?? 0);
                value = value with { Formula = formula, Array = rows > 0 && cols > 0 ? new Area(_row, col, (int)Math.Min((long)_row + rows, A1.MaxRows) - 1, (int)Math.Min((long)col + cols, A1.MaxCols) - 1) : null };
            }
            else
            {
                _book.LoseFormula();
            }
        }
        if (value.Holds == NewHolds.Text && value.Formula is null)
        {
            value = value with { Common = _book.Text(words.Letters is { Length: > 0 } ? words : new NewText(value.Text!)) };
        }
        if (value.Holds == NewHolds.Text && value.Text!.Contains('\n') && style is not null && reading.Styles.Look(style).Wraps is null)
        {
            // Lines below each other are only seen in a cell that wraps.
            look = _book.Looks.Cell(reading.Styles.Look(style) with { Wraps = true });
        }
        return value;
    }

    /// <summary>What hangs on a cell besides its value: other cells it covers, a note, a link, pictures, an input rule.</summary>
    private void Marks(XElement e, string? style, int col, int times, int rows)
    {
        int down = Foreign.Whole(T(e, "number-rows-spanned")) ?? 1, across = Foreign.Whole(T(e, "number-columns-spanned")) ?? 1;
        if (down > 1 || across > 1)
        {
            _sheet.Merges.Add(new Area(_row, col, (int)Math.Min((long)_row + Math.Max(1, down), A1.MaxRows) - 1, (int)Math.Min((long)col + Math.Max(1, across), A1.MaxCols) - 1));
        }
        var place = new Area(_row, col, _row + rows - 1, col + times - 1);
        if (T(e, "content-validation-name") is { } check)
        {
            Mark(_checked, check, place);
        }
        if (style is not null && reading.Styles.Find("table-cell", style)?.Element(Odf.Style + "map") is not null)
        {
            Mark(_ruled, style, place);
        }
        if (!e.HasElements)
        {
            return;
        }
        var links = 0;
        foreach (var a in e.Elements(Odf.Text + "p").SelectMany(p => p.Descendants(Odf.Text + "a")))
        {
            // One link is all a cell has here.
            if (links++ > 0 || Odf.Get(a, Odf.Link + "href") is not { } address || !Link(address, col))
            {
                _book.Lost.Add("links");
            }
        }
        foreach (var x in e.Elements())
        {
            if (x.Name == Odf.Office + "annotation")
            {
                _sheet.Notes.Add(new NewNote(new CellPos(_row, col), Words(x), ((string?)x.Element(Odf.Dc + "creator") ?? "").Trim() is var by && by.Length > 200 ? by[..200] : by, Odf.Get(x, Odf.Office + "display") == "true"));
            }
            else if (x.Name.Namespace == Odf.Draw || x.Name.LocalName is "scene")
            {
                Shape(x, new CellPos(_row, col));
            }
        }
    }

    private bool Link(string address, int col)
    {
        var at = A1.Cell(_row, col);
        if (address.StartsWith('#'))
        {
            // "#Sheet2.A1", or a name.
            var place = address[1..];
            _sheet.Links.Add(NewSheet.Link(at, null, OpenFormula.Reference(place, _book) ?? (_book.NameOf(place) is { } sheet ? Printer.SheetPrefix(new SheetSpec(sheet)) + "A1" : place), null));
            return true;
        }
        if (!Foreign.IsWeb(address))
        {
            return false;
        }
        _sheet.Links.Add(NewSheet.Link(at, address, null, null));
        return true;
    }

    /// <summary>Adds cells to those of a name; those below others with the same name become one area with them.</summary>
    private void Mark(Dictionary<string, List<Area>> all, string name, Area place)
    {
        if (!all.TryGetValue(name, out var list))
        {
            all[name] = list = [];
        }
        for (var i = list.Count - 1; i >= Math.Max(0, list.Count - 300); i--)
        {
            var a = list[i];
            if (a.Row2 == place.Row1 - 1 && a.Col1 == place.Col1 && a.Col2 == place.Col2)
            {
                list[i] = a with { Row2 = place.Row2 };
                return;
            }
            if (a.Col2 == place.Col1 - 1 && a.Row1 == place.Row1 && a.Row2 == place.Row2)
            {
                list[i] = a with { Col2 = place.Col2 };
                // Now it may go on from the row above.
                if (list.FindLastIndex(b => b.Row2 == place.Row1 - 1 && b.Col1 == a.Col1 && b.Col2 == place.Col2) is >= 0 and var above)
                {
                    list[above] = list[above] with { Row2 = place.Row2 };
                    list.RemoveAt(i);
                }
                return;
            }
        }
        if (list.Count < 20_000)
        {
            list.Add(place);
        }
    }

    // ---- Texts ----

    /// <summary>The paragraphs of a cell or a note, with the looks of their letters.</summary>
    private NewText Words(XElement e)
    {
        var sb = new StringBuilder();
        var runs = new List<(int, NewFont?)>();
        var isFirst = true;
        foreach (var p in e.Elements().Where(p => p.Name == Odf.Text + "p" || p.Name == Odf.Text + "h"))
        {
            if (!isFirst)
            {
                sb.Append('\n');
            }
            isFirst = false;
            var from = sb.Length;
            Inline(p, null, sb, runs, from, 0);
        }
        // Blank lines at the end of a note or a cell are not seen.
        var letters = sb.ToString();
        return new NewText(letters, runs.Exists(r => r.Item2 is not null) ? runs : null);
    }

    private void Inline(XElement e, NewFont? font, StringBuilder sb, List<(int, NewFont?)> runs, int start, int depth)
    {
        void Add(string text)
        {
            if (text.Length == 0 || sb.Length > MostLetters)
            {
                return;
            }
            if (runs.Count == 0 ? font is not null : runs[^1].Item2 != font)
            {
                runs.Add((sb.Length, font));
            }
            sb.Append(text);
        }
        foreach (var node in e.Nodes())
        {
            if (node is System.Xml.Linq.XText t)
            {
                // Several blanks count as one, and none at the beginning; others are written as elements.
                var text = Blanks().Replace(t.Value, " ");
                Add(text.StartsWith(' ') && (sb.Length == start || sb[^1] == ' ' && !_isBlank) ? text[1..] : text);
                _isBlank = false;
            }
            else if (node is XElement x && depth < 50)
            {
                switch (x.Name.LocalName)
                {
                    case "s":
                        Add(sb.Length > MostLetters ? "" : new string(' ', Math.Clamp(Foreign.Whole(Odf.Get(x, Odf.Text + "c")) ?? 1, 1, 30_000)));
                        _isBlank = true;
                        break;
                    case "tab":
                        Add("\t");
                        break;
                    case "line-break":
                        Add("\n");
                        break;
                    case "annotation" or "annotation-end" or "ruby-text" or "note":
                        break;
                    case "span" when Odf.Get(x, Odf.Text + "style-name") is { } style && reading.Styles.Letters(style) is { } own:
                        Inline(x, font is null ? own : own.Over(font), sb, runs, start, depth + 1);
                        break;
                    default:
                        Inline(x, font, sb, runs, start, depth + 1);
                        break;
                }
            }
        }
    }

    private bool _isBlank;

    [GeneratedRegex("[ \t\r\n]+")]
    private static partial Regex Blanks();

    [GeneratedRegex(@"^\s*(-)?P(?:(\d{1,7})D)?(?:T(?:(\d{1,9})H)?(?:(\d{1,9})M)?(?:(\d{1,9}(?:[.,]\d{1,12})?)S)?)?\s*$")]
    private static partial Regex IsoTime();

    /// <summary>"PT18H30M00S" as a part of a day.</summary>
    internal static double? Duration(string? text)
    {
        if (text is null || text.Length > 80 || IsoTime().Match(text) is not { Success: true } m)
        {
            return null;
        }
        double At(int i) => m.Groups[i].Success ? double.Parse(m.Groups[i].Value.Replace(',', '.'), CultureInfo.InvariantCulture) : 0;
        var v = At(2) + (((((At(3) * 60) + At(4)) * 60) + At(5)) / 86400);
        return m.Groups[1].Success ? -v : v;
    }

    // ---- What lies on the sheet ----

    private void Shape(XElement e, CellPos? at)
    {
        void Lose(string what) => _book.Lost.Add(what);
        switch (e.Name.LocalName)
        {
            case "control":
                Lose("controls");
                return;
            case "a":
                // A picture with a link.
                foreach (var inside in e.Elements())
                {
                    Shape(inside, at);
                }
                return;
            case "frame":
                break;
            case "g":
                Lose("shapes");
                return;
            default:
                Lose("shapes");
                return;
        }
        if (e.Elements().FirstOrDefault(x => x.Name.LocalName is "object" or "object-ole") is { } item)
        {
            Lose(reading.IsChart(item) ? "charts" : "otherObjects");
            return;
        }
        if (e.Element(Odf.Draw + "image") is null)
        {
            Lose("shapes");
            return;
        }
        // Of several forms of the same picture the first one that can be shown.
        foreach (var one in e.Elements(Odf.Draw + "image").Take(5))
        {
            if (_sheet.Pictures.Count < 2000 && reading.Picture(one) is { } bytes && Foreign.PictureKind(bytes) is var (extension, type))
            {
                double Emu(string name) => (Odf.Points(Odf.Get(e, Odf.Svg + name)) ?? 0) * 12_700;
                var size = (Emu("width") is > 0 and var w ? w : 1_000_000, Emu("height") is > 0 and var h ? h : 1_000_000);
                _sheet.Pictures.Add(new NewPicture(bytes, extension, type, at, (Emu("x"), Emu("y")), size, Odf.Get(e, Odf.Draw + "name") ?? "", (string?)e.Element(Odf.Svg + "desc") ?? (string?)e.Element(Odf.Svg + "title") ?? ""));
                return;
            }
        }
        Lose("pictures");
    }

    // ---- Colouring rules ----

    /// <summary>The rules that hang on the styles of cells; only when the sheet does not tell them itself.</summary>
    private void StyledRules()
    {
        if (_hasOwnRules)
        {
            return;
        }
        foreach (var (style, cells) in _ruled)
        {
            var corner = new CellPos(cells.Min(c => c.Row1), cells.Min(c => c.Col1));
            foreach (var m in reading.Styles.Find("table-cell", style)!.Elements(Odf.Style + "map").Take(100))
            {
                var at = OpenFormula.Cells(Odf.Get(m, Odf.Style + "base-cell-address"), _book, number) is [var b, ..] ? b.Area.TopLeft : corner;
                Condition(Odf.Get(m, Odf.Style + "condition") ?? "", out var type, out var comparison, out var first, out var second);
                if (type is not ("cell" or "custom") || !Rule(cells, at, corner, comparison, first, second, Odf.Get(m, Odf.Style + "apply-style-name")))
                {
                    _book.Lost.Add("rules");
                }
            }
        }
    }

    private bool _hasOwnRules;

    /// <summary>Formulas are said for the first of the cells: those of the file may be meant for another one.</summary>
    private bool Rule(IReadOnlyList<Area> cells, CellPos said, CellPos corner, string? comparison, string? first, string? second, string? style)
    {
        string? Moved(string? odf) => odf is null || _book.Formula(OpenFormula.Read("of:=" + odf, _book), said.Row, said.Col) is not { } text ? null
            : said == corner ? text : Parser.TryParse(text, FormulaSyntax.InFile, said.Row, said.Col, out var tree) && tree is not null ? Printer.Print(tree, FormulaSyntax.InFile, corner.Row, corner.Col) : null;
        if (Foreign.Rule(_book, comparison, Moved(first), Moved(second), reading.Styles.Changes(style)) is not { } rule)
        {
            return false;
        }
        _sheet.Rules.Add((cells, rule));
        return true;
    }

    /// <summary>The rules LibreOffice keeps with the sheet, with scales, bars and signs.</summary>
    private void OwnRules(XElement all)
    {
        foreach (var f in all.Elements().Where(e => e.Name.LocalName == "conditional-format").Take(20_000))
        {
            string? Of(XElement e, string name) => e.Attributes().FirstOrDefault(a => a.Name.LocalName == name)?.Value;
            var cells = OpenFormula.Cells(Of(f, "target-range-address"), _book, number).Where(c => c.Sheet == number).Select(c => c.Area).ToList();
            _hasOwnRules = true;
            if (cells.Count == 0)
            {
                continue;
            }
            var corner = new CellPos(cells.Min(c => c.Row1), cells.Min(c => c.Col1));
            foreach (var r in f.Elements())
            {
                var isKnown = r.Name.LocalName switch
                {
                    "condition" => OwnRule(cells, corner, Of(r, "value") ?? "", OpenFormula.Cells(Of(r, "base-cell-address"), _book, number) is [var b, ..] ? b.Area.TopLeft : corner, Of(r, "apply-style-name")),
                    "date-is" => Period(cells, corner, Of(r, "date"), Of(r, "style")),
                    "color-scale" => Add(cells, Scale(r)),
                    "data-bar" => Add(cells, Bar(r)),
                    "icon-set" => Add(cells, Signs(r)),
                    _ => false,
                };
                if (!isKnown)
                {
                    _book.Lost.Add("rules");
                }
            }
        }
    }

    private bool Add(IReadOnlyList<Area> cells, XElement? rule)
    {
        if (rule is null)
        {
            return false;
        }
        _sheet.Rules.Add((cells, rule));
        return true;
    }

    private bool OwnRule(IReadOnlyList<Area> cells, CellPos corner, string value, CellPos said, string? style)
    {
        var bracket = value.IndexOf('(');
        var name = bracket > 0 ? value[..bracket] : value;
        var inside = bracket > 0 && value.EndsWith(')') ? value[(bracket + 1)..^1] : null;
        switch (name)
        {
            case "formula-is":
                return Rule(cells, said, corner, null, inside, null, style);
            case "between" or "not-between" when Apart(inside) is [var low, var high]:
                return Rule(cells, said, corner, name == "between" ? "between" : "notBetween", low, high, style);
        }
        var sign = value.StartsWith("<=", StringComparison.Ordinal) || value.StartsWith(">=", StringComparison.Ordinal) || value.StartsWith("!=", StringComparison.Ordinal) || value.StartsWith("<>", StringComparison.Ordinal) ? value[..2] : value.Length > 0 && value[0] is '=' or '<' or '>' ? value[..1] : null;
        if (sign is not null)
        {
            return Rule(cells, said, corner, Foreign.Comparison(sign), value[sign.Length..], null, style);
        }
        // The others compare the cells with each other, or look into their texts.
        var at = corner.ToString();
        var text = inside is not null && inside.Length > 1 && inside[0] == '"' && inside[^1] == '"' ? inside[1..^1].Replace("\"\"", "\"", StringComparison.Ordinal) : null;
        var quoted = text is null ? null : "\"" + text.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
        var many = Foreign.Whole(inside) is >= 1 and <= 1000 and var n ? n : (int?)null;
        object?[]? what = name switch
        {
            "duplicate" => [new XAttribute("type", "duplicateValues")],
            "unique" => [new XAttribute("type", "uniqueValues")],
            "top-elements" or "bottom-elements" or "top-percent" or "bottom-percent" when many is not null => [new XAttribute("type", "top10"), On("percent", name.EndsWith("percent", StringComparison.Ordinal)), On("bottom", name.StartsWith("bottom", StringComparison.Ordinal)), new XAttribute("rank", many)],
            "above-average" or "below-average" or "above-equal-average" or "below-equal-average" => [new XAttribute("type", "aboveAverage"), Off("aboveAverage", name.StartsWith("below", StringComparison.Ordinal)), On("equalAverage", name.Contains("equal", StringComparison.Ordinal))],
            "contains-text" when text is not null => [new XAttribute("type", "containsText"), new XAttribute("operator", "containsText"), new XAttribute("text", XText.Encode(text)), E("formula", $"NOT(ISERROR(SEARCH({quoted},{at})))")],
            "not-contains-text" when text is not null => [new XAttribute("type", "notContainsText"), new XAttribute("operator", "notContains"), new XAttribute("text", XText.Encode(text)), E("formula", $"ISERROR(SEARCH({quoted},{at}))")],
            "begins-with" when text is not null => [new XAttribute("type", "beginsWith"), new XAttribute("operator", "beginsWith"), new XAttribute("text", XText.Encode(text)), E("formula", $"LEFT({at},LEN({quoted}))={quoted}")],
            "ends-with" when text is not null => [new XAttribute("type", "endsWith"), new XAttribute("operator", "endsWith"), new XAttribute("text", XText.Encode(text)), E("formula", $"RIGHT({at},LEN({quoted}))={quoted}")],
            "is-error" => [new XAttribute("type", "containsErrors"), E("formula", $"ISERROR({at})")],
            "is-no-error" => [new XAttribute("type", "notContainsErrors"), E("formula", $"NOT(ISERROR({at}))")],
            _ => null,
        };
        return what is not null && Changing(cells, style, what);
    }

    private bool Changing(IReadOnlyList<Area> cells, string? style, params object?[] what)
    {
        if (_book.Looks.Rule(reading.Styles.Changes(style)) is not { } number)
        {
            return false;
        }
        return Add(cells, E("cfRule", [new XAttribute("dxfId", number), new XAttribute("priority", 1), new XAttribute("stopIfTrue", 1), .. what]));
    }

    private bool Period(IReadOnlyList<Area> cells, CellPos corner, string? date, string? style)
    {
        var at = corner.ToString();
        var (period, formula) = date switch
        {
            "today" => ("today", $"FLOOR({at},1)=TODAY()"), "yesterday" => ("yesterday", $"FLOOR({at},1)=TODAY()-1"), "tomorrow" => ("tomorrow", $"FLOOR({at},1)=TODAY()+1"), "last-7-days" => ("last7Days", $"AND(TODAY()-FLOOR({at},1)<=6,FLOOR({at},1)<=TODAY())"),
            "this-month" => ("thisMonth", $"AND(MONTH({at})=MONTH(TODAY()),YEAR({at})=YEAR(TODAY()))"), "last-month" => ("lastMonth", $"AND(MONTH({at})=MONTH(EDATE(TODAY(),0-1)),YEAR({at})=YEAR(EDATE(TODAY(),0-1)))"), "next-month" => ("nextMonth", $"AND(MONTH({at})=MONTH(EDATE(TODAY(),0+1)),YEAR({at})=YEAR(EDATE(TODAY(),0+1)))"),
            "this-week" => ("thisWeek", $"AND(TODAY()-ROUNDDOWN({at},0)<=WEEKDAY(TODAY())-1,ROUNDDOWN({at},0)-TODAY()<=7-WEEKDAY(TODAY()))"), "last-week" => ("lastWeek", $"AND(TODAY()-ROUNDDOWN({at},0)>=(WEEKDAY(TODAY())),TODAY()-ROUNDDOWN({at},0)<(WEEKDAY(TODAY())+7))"),
            "next-week" => ("nextWeek", $"AND(ROUNDDOWN({at},0)-TODAY()>(7-WEEKDAY(TODAY())),ROUNDDOWN({at},0)-TODAY()<(15-WEEKDAY(TODAY())))"),
            _ => default,
        };
        return period is not null && Changing(cells, style, new XAttribute("type", "timePeriod"), new XAttribute("timePeriod", period), E("formula", formula));
    }

    private static string? Own(XElement e, string name) => e.Attributes().FirstOrDefault(a => a.Name.LocalName == name)?.Value;

    /// <summary>Where a colour, an end of a bar or a sign begins.</summary>
    private static XElement? Limit(XElement e)
    {
        var value = Foreign.Real(Own(e, "value"));
        return Own(e, "type") switch
        {
            "minimum" or "auto-minimum" => E("cfvo", new XAttribute("type", "min")), "maximum" or "auto-maximum" => E("cfvo", new XAttribute("type", "max")),
            "percent" or "percentile" when value is >= 0 and <= 100 => E("cfvo", new XAttribute("type", Own(e, "type")!), new XAttribute("val", Number(value.Value))),
            "number" when value is not null => E("cfvo", new XAttribute("type", "num"), new XAttribute("val", Number(value.Value))),
            _ => null,
        };
    }

    private static XElement? Shade(string? color) => Foreign.Color(color) is >= 0 and var c ? E("color", new XAttribute("rgb", "FF" + c.ToString("X6", CultureInfo.InvariantCulture))) : null;

    private static XElement? Scale(XElement e)
    {
        var entries = e.Elements().Where(x => x.Name.LocalName == "color-scale-entry").ToList();
        var (limits, colors) = (entries.Select(Limit).OfType<XElement>().ToList(), entries.Select(x => Shade(Own(x, "color"))).OfType<XElement>().ToList());
        return entries.Count is 2 or 3 && limits.Count == entries.Count && colors.Count == entries.Count ? E("cfRule", new XAttribute("type", "colorScale"), new XAttribute("priority", 1), E("colorScale", limits, colors)) : null;
    }

    private static XElement? Bar(XElement e)
    {
        var limits = e.Elements().Where(x => x.Name.LocalName is "formatting-entry" or "data-bar-entry").Select(Limit).OfType<XElement>().ToList();
        return limits.Count == 2 && Shade(Own(e, "positive-color")) is { } color ? E("cfRule", new XAttribute("type", "dataBar"), new XAttribute("priority", 1), E("dataBar", Off("showValue", Own(e, "show-value") == "false"), limits, color)) : null;
    }

    private static readonly HashSet<string> SignSets = ["3Arrows", "3ArrowsGray", "3Flags", "3TrafficLights1", "3TrafficLights2", "3Signs", "3Symbols", "3Symbols2", "4Arrows", "4ArrowsGray", "4RedToBlack", "4Rating", "4TrafficLights", "5Arrows", "5ArrowsGray", "5Rating", "5Quarters"];

    private static XElement? Signs(XElement e)
    {
        var limits = e.Elements().Where(x => x.Name.LocalName == "formatting-entry").Select(Limit).OfType<XElement>().ToList();
        return Own(e, "icon-set-type") is { } set && SignSets.Contains(set) && limits.Count == set[0] - '0' ? E("cfRule", new XAttribute("type", "iconSet"), new XAttribute("priority", 1), E("iconSet", new XAttribute("iconSet", set), Off("showValue", Own(e, "show-value") == "false"), limits)) : null;
    }

    // ---- Input rules ----

    private void Checked()
    {
        foreach (var (name, cells) in _checked)
        {
            if (!reading.Checks.TryGetValue(name, out var c))
            {
                continue;
            }
            var corner = new CellPos(cells.Min(a => a.Row1), cells.Min(a => a.Col1));
            var said = OpenFormula.Cells(T(c, "base-cell-address"), _book, number) is [var b, ..] ? b.Area.TopLeft : corner;
            Condition(T(c, "condition") ?? "", out var type, out var comparison, out var first, out var second);
            string? Moved(string? odf) => odf is null || _book.Formula(OpenFormula.Read("of:=" + odf, _book), said.Row, said.Col) is not { } text ? null
                : Parser.TryParse(text, FormulaSyntax.InFile, said.Row, said.Col, out var tree) && tree is not null ? Printer.Print(tree, FormulaSyntax.InFile, corner.Row, corner.Col) : null;
            var help = c.Element(Odf.Table + "help-message");
            var error = c.Element(Odf.Table + "error-message");
            string? Text(XElement? of) => of is null ? null : Words(of).Letters;
            var formula = type == "list" ? List(first, Moved) : Moved(first);
            var made = type is null or "cell" ? null : Foreign.Check(cells, type, comparison, formula, Moved(second), new Foreign.CheckWords(T(c, "allow-empty-cell") != "false", T(c, "display-list") == "none",
                error is null ? null : T(error, "message-type"), help is not null && T(help, "display") != "false", help is null ? null : T(help, "title"), Text(help), error is null || T(error, "display") != "false", error is null ? null : T(error, "title"), Text(error)));
            if (made is null)
            {
                _book.Lost.Add("checks");
                continue;
            }
            _sheet.Checks.Add(made);
        }
    }

    /// <summary>"a";"b" becomes "a,b"; a single reference stays one.</summary>
    private static string? List(string? items, Func<string?, string?> formula)
    {
        var all = Apart(items);
        if (all.Count == 0 || !all.TrueForAll(i => i.Length > 1 && i[0] == '"' && i[^1] == '"'))
        {
            return all.Count == 1 ? formula(all[0]) : null;
        }
        var words = all.ConvertAll(i => i[1..^1].Replace("\"\"", "\"", StringComparison.Ordinal));
        // Excel divides the list at the commas itself, and takes no longer one.
        var joined = string.Join(',', words);
        return joined.Length <= 255 && (words.Count == 1 || !words.Exists(w => w.Contains(','))) ? "\"" + joined.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : null;
    }

    /// <summary>Divides arguments at the semicolons or commas that do not stand in a bracket or a text.</summary>
    private static List<string> Apart(string? text)
    {
        var all = new List<string>();
        var (from, deep, isQuoted) = (0, 0, false);
        for (var i = 0; i <= (text?.Length ?? -1); i++)
        {
            if (i == text!.Length || !isQuoted && deep == 0 && text[i] is ';' or ',')
            {
                all.Add(text[from..i].Trim());
                from = i + 1;
                continue;
            }
            isQuoted ^= text[i] == '"';
            deep += isQuoted ? 0 : text[i] is '(' or '[' or '{' ? 1 : text[i] is ')' or ']' or '}' ? -1 : 0;
        }
        return all;
    }

    [GeneratedRegex(@"^cell-content(?<length>-text-length)?\(\)\s*(?<sign><=|>=|!=|<>|=|<|>)\s*(?<value>.+)$", RegexOptions.Singleline)]
    private static partial Regex Compared();

    [GeneratedRegex(@"^cell-content(?<length>-text-length)?-is(?<not>-not)?-between\((?<inside>.*)\)$", RegexOptions.Singleline)]
    private static partial Regex Within();

    [GeneratedRegex(@"^cell-content-is-(?<kind>whole-number|decimal-number|date|time|text)\(\)(?:\s+and\s+(?<rest>.+))?$", RegexOptions.Singleline)]
    private static partial Regex OfKind();

    /// <summary>
    /// Takes a condition apart: "of:cell-content-is-whole-number() and cell-content-is-between(0,20000)". The type is that of an input rule, "cell" for a plain
    /// comparison, "custom" for a formula, and null for what is not known. The values stay as they are written.
    /// </summary>
    internal static void Condition(string text, out string? type, out string? comparison, out string? first, out string? second)
    {
        (type, comparison, first, second) = (null, null, null, null);
        text = text.Trim();
        var colon = text.IndexOf(':');
        text = (colon is > 0 and < 10 && text[..colon].All(char.IsAsciiLetter) ? text[(colon + 1)..] : text).Trim();
        if (text.Length == 0)
        {
            type = "none";
            return;
        }
        if (Bracket(text, "cell-content-is-in-list") is { } list)
        {
            (type, first) = ("list", list);
            return;
        }
        if (Bracket(text, "is-true-formula") is { } formula)
        {
            (type, first) = ("custom", formula);
            return;
        }
        if (OfKind().Match(text) is { Success: true } kind)
        {
            type = kind.Groups["kind"].Value switch { "whole-number" => "whole", "decimal-number" => "decimal", "date" => "date", "time" => "time", _ => null };
            if (type is null)
            {
                return;
            }
            if (!kind.Groups["rest"].Success)
            {
                // Any number at all.
                (comparison, first, second) = ("between", "-1E+300", "1E+300");
                return;
            }
            Condition(kind.Groups["rest"].Value, out var inner, out comparison, out first, out second);
            type = inner == "cell" ? type : null;
            return;
        }
        if (Compared().Match(text) is { Success: true } one)
        {
            (type, comparison, first) = (one.Groups["length"].Success ? "textLength" : "cell", Foreign.Comparison(one.Groups["sign"].Value), one.Groups["value"].Value);
            return;
        }
        if (Within().Match(text) is { Success: true } two && Apart(two.Groups["inside"].Value) is [var low, var high])
        {
            (type, comparison, first, second) = (two.Groups["length"].Success ? "textLength" : "cell", two.Groups["not"].Success ? "notBetween" : "between", low, high);
        }

        static string? Bracket(string s, string name) => s.StartsWith(name + "(", StringComparison.Ordinal) && s.EndsWith(')') ? s[(name.Length + 1)..^1] : null;
    }
}
