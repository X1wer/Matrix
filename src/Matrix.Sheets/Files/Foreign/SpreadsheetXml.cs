// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using Matrix.Common.Files;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;
using Matrix.Sheets.Vba.Run;
using static Matrix.Sheets.Files.Binary.Make;

namespace Matrix.Sheets.Files.Foreign;

/// <summary>
/// Opens the XML workbooks of Excel 2003 ("XML Spreadsheet"). Excel itself hardly writes them any more, but accounting programs and web pages do: it is
/// the easiest way to make a file Excel opens, and they usually call it .xls. They are only read; what is saved is a new workbook.
/// </summary>
public static class SpreadsheetXml
{
    internal const string Name = "urn:schemas-microsoft-com:office:spreadsheet";

    private static readonly XNamespace S = Name, X = "urn:schemas-microsoft-com:office:excel", O = "urn:schemas-microsoft-com:office:office", H = "http://www.w3.org/TR/REC-html40";

    /// <exception cref="FileOpenException">It is damaged, or too large.</exception>
    public static Workbook Read(byte[] file, CultureInfo culture) => Foreign.Safely(() => new Reading(file, culture).Run());

    /// <summary>An attribute; some programs forget that it has a namespace.</summary>
    private static string? A(XElement e, string name) => (string?)(e.Attribute(S + name) ?? e.Attribute(name));

    private static string? Ax(XElement e, string name) => (string?)(e.Attribute(X + name) ?? e.Attribute(name));

    private static bool Is(string? value) => value is "1" || string.Equals(value, "True", StringComparison.OrdinalIgnoreCase);

    private sealed class Reading(byte[] file, CultureInfo culture)
    {
        private readonly Dictionary<string, NewLook> _looks = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _numbers = new(StringComparer.Ordinal);
        private NewBook _book = null!;

        public Workbook Run()
        {
            // The names of all sheets have to be known before a formula is read.
            var sheets = new List<string>();
            var rest = new Dictionary<string, XElement>(StringComparer.Ordinal);
            using (var r = Foreign.Reader(file))
            {
                r.MoveToContent();
                if (r.LocalName != "Workbook" || r.NamespaceURI != Name)
                {
                    throw new FileOpenException(OpenProblem.NotKnown, "another kind of XML");
                }
                if (Foreign.Enter(r))
                {
                    while (Foreign.Next(r))
                    {
                        if (r.LocalName == "Worksheet")
                        {
                            sheets.Add(r.GetAttribute("Name", Name) ?? r.GetAttribute("Name") ?? "");
                            r.Skip();
                        }
                        else
                        {
                            rest.TryAdd(r.LocalName, OoxmlPackage.Element(r));
                        }
                    }
                }
            }
            ReadStyles(rest.GetValueOrDefault("Styles"));
            _book = new NewBook(_looks.GetValueOrDefault("Default") ?? new NewLook { Font = new NewFont { Name = "Calibri", Size = 11 } });
            _book.Name(sheets);
            var about = rest.GetValueOrDefault("DocumentProperties");
            string? Word(string name) => (string?)about?.Element(O + name);
            _book.About(Word("Title"), Word("Subject"), Word("Author"), Word("Keywords"), Word("Description"), DateTime.TryParse(Word("Created"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var made) ? made : null);
            var settings = rest.GetValueOrDefault("ExcelWorkbook");
            _book.Date1904 = settings?.Element(X + "Date1904") is not null;
            _book.ActiveSheet = Foreign.Whole((string?)settings?.Element(X + "ActiveSheet")) ?? 0;
            _book.LocksStructure = Is((string?)settings?.Element(X + "ProtectStructure"));
            Names(rest.GetValueOrDefault("Names"), -1);

            using (var r = Foreign.Reader(file))
            {
                r.MoveToContent();
                if (Foreign.Enter(r))
                {
                    for (var number = 0; Foreign.Next(r);)
                    {
                        if (r.LocalName == "Worksheet")
                        {
                            new SheetReading(this, number++).Read(r);
                        }
                        else
                        {
                            r.Skip();
                        }
                    }
                }
            }
            return _book.Open(culture, BookSource.Xml);
        }

        // ---- Styles ----

        private void ReadStyles(XElement? styles)
        {
            var all = new Dictionary<string, XElement>(StringComparer.Ordinal);
            foreach (var e in styles?.Elements(S + "Style") ?? [])
            {
                if (A(e, "ID") is { } id)
                {
                    all.TryAdd(id, e);
                }
            }
            NewLook Of(string id, int depth)
            {
                if (_looks.TryGetValue(id, out var known))
                {
                    return known;
                }
                var e = all[id];
                var under = A(e, "Parent") is { } parent && parent != id && depth < 20 && all.ContainsKey(parent) ? Of(parent, depth + 1) : id != "Default" && all.ContainsKey("Default") ? Of("Default", 20) : null;
                return _looks[id] = under is null ? Look(e) : Look(e).Over(under);
            }
            foreach (var id in all.Keys)
            {
                Of(id, 0);
            }
        }

        private NewLook Look(XElement style)
        {
            var look = new NewLook();
            if (style.Element(S + "Alignment") is { } align)
            {
                look = look with
                {
                    Across = A(align, "Horizontal") switch { "Left" => "left", "Center" => "center", "Right" => "right", "Fill" => "fill", "Justify" => "justify", "CenterAcrossSelection" => "centerContinuous", "Distributed" or "JustifyDistributed" => "distributed", "Automatic" => "general", _ => null },
                    Down = A(align, "Vertical") switch { "Top" => "top", "Center" => "center", "Justify" => "justify", "Distributed" or "JustifyDistributed" => "distributed", "Bottom" or "Automatic" => "bottom", _ => null },
                    Turn = Is(A(align, "VerticalText")) ? 255 : Foreign.Whole(A(align, "Rotate")) is >= -90 and <= 90 and var turn ? turn < 0 ? 90 - turn : turn : null,
                    Wraps = A(align, "WrapText") is { } wrap ? Is(wrap) : null, Shrinks = A(align, "ShrinkToFit") is { } shrink ? Is(shrink) : null, Indent = Foreign.Whole(A(align, "Indent")),
                    Direction = A(align, "ReadingOrder") switch { "LeftToRight" => 1, "RightToLeft" => 2, _ => null },
                };
            }
            if (style.Element(S + "Borders") is { } borders)
            {
                // Those that are not named have no line, whatever the style behind it has.
                var none = new NewEdge("none", null);
                look = look with { Left = none, Right = none, Top = none, Bottom = none, Rising = none, Falling = none };
                foreach (var b in borders.Elements(S + "Border"))
                {
                    var edge = new NewEdge(LineOf(A(b, "LineStyle"), Foreign.Whole(A(b, "Weight")) ?? 0), Foreign.Color(A(b, "Color")) is >= 0 and var c ? c : null);
                    look = A(b, "Position") switch
                    {
                        "Left" => look with { Left = edge }, "Right" => look with { Right = edge }, "Top" => look with { Top = edge }, "Bottom" => look with { Bottom = edge },
                        "DiagonalLeft" => look with { Falling = edge }, "DiagonalRight" => look with { Rising = edge }, _ => look,
                    };
                }
            }
            if (style.Element(S + "Font") is { } font)
            {
                look = look with
                {
                    Font = new NewFont
                    {
                        Name = A(font, "FontName"), Size = Foreign.Real(A(font, "Size")), Bold = Is(A(font, "Bold")), Italic = Is(A(font, "Italic")), Strike = Is(A(font, "StrikeThrough")), Color = Foreign.Color(A(font, "Color")) ?? -1,
                        Underline = A(font, "Underline") switch { "Single" => "single", "Double" => "double", "SingleAccounting" => "singleAccounting", "DoubleAccounting" => "doubleAccounting", _ => "none" },
                        Raised = A(font, "VerticalAlign") switch { "Superscript" => "superscript", "Subscript" => "subscript", _ => "baseline" },
                    },
                };
            }
            if (style.Element(S + "Interior") is { } ground)
            {
                var pattern = A(ground, "Pattern") switch
                {
                    null or "Solid" => "solid", "None" => "none", "Gray75" => "darkGray", "Gray50" => "mediumGray", "Gray25" => "lightGray", "Gray125" => "gray125", "Gray0625" => "gray0625", "HorzStripe" => "darkHorizontal", "VertStripe" => "darkVertical",
                    "ReverseDiagStripe" => "darkDown", "DiagStripe" => "darkUp", "DiagCross" => "darkGrid", "ThickDiagCross" => "darkTrellis", "ThinHorzStripe" => "lightHorizontal", "ThinVertStripe" => "lightVertical",
                    "ThinReverseDiagStripe" => "lightDown", "ThinDiagStripe" => "lightUp", "ThinHorzCross" => "lightGrid", "ThinDiagCross" => "lightTrellis", _ => "solid",
                };
                // A colour without a pattern is not shown by Excel, but it was meant to be.
                look = look with { Pattern = pattern, Fill = pattern == "none" ? -1 : Foreign.Color(A(ground, "Color")) ?? -1, PatternColor = Foreign.Color(A(ground, "PatternColor")) };
            }
            if (style.Element(S + "NumberFormat") is { } number)
            {
                look = look with { Format = Code(A(number, "Format") ?? "") };
            }
            if (style.Element(S + "Protection") is { } lockOf)
            {
                look = look with { IsOpen = A(lockOf, "Protected") is { } locked ? !Is(locked) : null, HidesFormula = Ax(lockOf, "HideFormula") is { } hide ? Is(hide) : null };
            }
            return look;
        }

        private static string LineOf(string? style, int weight) => style switch
        {
            "Continuous" => weight switch { <= 0 => "hair", 1 => "thin", 2 => "medium", _ => "thick" }, "Double" => "double", "Dot" => "dotted", "Dash" => weight >= 2 ? "mediumDashed" : "dashed", "DashDot" => weight >= 2 ? "mediumDashDot" : "dashDot",
            "DashDotDot" => weight >= 2 ? "mediumDashDotDot" : "dashDotDot", "SlantDashDot" => "slantDashDot", _ => "none",
        };

        /// <summary>A format may have a name instead of a code.</summary>
        private string Code(string format) => format switch
        {
            "" or "General" or "General Number" => "General", "General Date" => BuiltInFormats.ShortDateTime, "Short Date" => BuiltInFormats.ShortDate, "Medium Date" => "d-mmm-yy", "Long Date" => "[$-F800]dddd, mmmm dd, yyyy",
            "Long Time" => "[$-F400]h:mm:ss AM/PM", "Medium Time" => "h:mm AM/PM", "Short Time" => "h:mm", "Fixed" => "0.00", "Standard" => "#,##0.00", "Percent" => "0.00%", "Scientific" => "0.00E+00",
            "Currency" => culture.TwoLetterISOLanguageName == "hu" ? "#,##0.00\\ \"Ft\";[Red]\\-#,##0.00\\ \"Ft\"" : "\"$\"#,##0.00_);[Red]\\(\"$\"#,##0.00\\)", "Euro Currency" => "[$€-2]\\ #,##0.00_);[Red]\\([$€-2]\\ #,##0.00\\)",
            "Yes/No" => "\"Yes\";\"Yes\";\"No\"", "True/False" => "\"True\";\"True\";\"False\"", "On/Off" => "\"On\";\"On\";\"Off\"",
            _ => format,
        };

        public NewLook? LookOf(string? id) => id is not null && _looks.TryGetValue(id, out var look) ? look : null;

        public int NumberOf(string? id)
        {
            if (id is null || LookOf(id) is not { } look)
            {
                return 0;
            }
            return _numbers.TryGetValue(id, out var known) ? known : _numbers[id] = _book.Looks.Cell(look);
        }

        // ---- Names and formulas ----

        public void Names(XElement? names, int sheet)
        {
            foreach (var e in names?.Elements(S + "NamedRange") ?? [])
            {
                var name = A(e, "Name") ?? "";
                if (name.StartsWith("_xl", StringComparison.OrdinalIgnoreCase) || name is "_FilterDatabase")
                {
                    continue;
                }
                var isOwn = sheet >= 0 && name is "Print_Area" or "Print_Titles";
                _book.Define(isOwn ? "_xlnm." + name : name, sheet, Formula(A(e, "RefersTo"), 0, 0), Is(A(e, "Hidden")));
            }
        }

        /// <summary>A formula as the file has it, "=SUM(R[-3]C:R[-1]C)", for the cell it stands in; null when it cannot be taken over.</summary>
        public string? Formula(string? text, int row, int col) => text is null ? null : _book.Formula((text.StartsWith('=') ? VbaFormulas.Plain(text, row, col) : VbaFormulas.Plain("=" + text, row, col))?[1..], row, col);

        /// <summary>Cells written like "R2C2:R41C2,R5C5"; the relative ones count from the given cell.</summary>
        public static List<Area> Cells(string? text, int row = 0, int col = 0) => text is null ? [] : [.. text.Split(',').Take(10_000).Select(t => VbaFormulas.Plain(t.Trim(), row, col)?.Replace("$", "") is { } plain && A1.TryRange(plain, out var area) ? area : (Area?)null).OfType<Area>()];

        public NewBook Book => _book;

        public bool Date1904 => _book.Date1904;
    }

    private sealed class SheetReading(Reading reading, int number)
    {
        private readonly NewSheet _sheet = reading.Book.Sheets[number];

        /// <summary>The look of the empty cells of each column that has one, and the names of those looks.</summary>
        private readonly List<(int First, int Last, string Style)> _colStyles = [];

        /// <summary>What merged cells cover in the rows to come, from left to right.</summary>
        private readonly List<Area> _reaching = [];

        private string? _style;
        private int _left;

        public void Read(XmlReader r)
        {
            _sheet.IsRightToLeft = Is(r.GetAttribute("RightToLeft", Name));
            var isLocked = Is(r.GetAttribute("Protected", Name));
            if (!Foreign.Enter(r))
            {
                return;
            }
            while (Foreign.Next(r))
            {
                switch (r.LocalName)
                {
                    case "Table" when r.NamespaceURI == Name:
                        ReadTable(r);
                        break;
                    case "Names":
                        reading.Names(OoxmlPackage.Element(r), number);
                        break;
                    case "WorksheetOptions":
                        var options = OoxmlPackage.Element(r);
                        Options(options);
                        break;
                    case "AutoFilter":
                        Filter(OoxmlPackage.Element(r));
                        break;
                    case "ConditionalFormatting":
                        Rules(OoxmlPackage.Element(r));
                        break;
                    case "DataValidation":
                        Check(OoxmlPackage.Element(r));
                        break;
                    case "PageBreaks":
                        var breaks = OoxmlPackage.Element(r);
                        _sheet.RowBreaks.UnionWith(breaks.Descendants(X + "Row").Select(e => Foreign.Whole(e.Value) ?? 0));
                        _sheet.ColBreaks.UnionWith(breaks.Descendants(X + "Column").Select(e => Foreign.Whole(e.Value) ?? 0));
                        break;
                    case "PivotTable":
                        reading.Book.Lost.Add("pivots");
                        r.Skip();
                        break;
                    case "Scenarios":
                        reading.Book.Lost.Add("scenarios");
                        r.Skip();
                        break;
                    case "QueryTable" or "MapInfo":
                        reading.Book.Lost.Add(r.LocalName == "MapInfo" ? "xmlMaps" : "queries");
                        r.Skip();
                        break;
                    default:
                        r.Skip();
                        break;
                }
            }
            Foreign.Leave(r);
            if (isLocked)
            {
                // The file never says the password.
                _sheet.Lock = E("sheetProtection", new XAttribute("sheet", 1), new XAttribute("objects", 1), new XAttribute("scenarios", 1));
            }
        }

        // ---- Cells ----

        private void ReadTable(XmlReader r)
        {
            string? Of(string name) => r.GetAttribute(name, Name);
            _style = Of("StyleID");
            _left = Math.Clamp((Foreign.Whole(Of("LeftCell")) ?? 1) - 1, 0, A1.MaxCols - 1);
            var row = Math.Clamp((Foreign.Whole(Of("TopCell")) ?? 1) - 1, 0, A1.MaxRows - 1);
            _sheet.UsualHeight = Foreign.Real(Of("DefaultRowHeight")) ?? 15;
            var usual = Foreign.Real(Of("DefaultColumnWidth")) ?? 48;
            if (usual is > 0 and < 2000 && Math.Abs(usual - 48) > 0.01)
            {
                _sheet.UsualWidth = Foreign.Letters(usual);
            }
            if (!Foreign.Enter(r))
            {
                return;
            }
            var col = _left;
            while (Foreign.Next(r))
            {
                if (r.LocalName == "Column")
                {
                    Column(OoxmlPackage.Element(r), ref col);
                }
                else if (r.LocalName == "Row")
                {
                    if (col >= 0)
                    {
                        // The rest of the columns looks like the table.
                        _sheet.Cols(col, A1.MaxCols - 1, null, false, false, 0, false, reading.NumberOf(_style));
                        col = -1;
                    }
                    Row(OoxmlPackage.Element(r), ref row);
                }
                else
                {
                    r.Skip();
                }
            }
            Foreign.Leave(r);
        }

        private void Column(XElement e, ref int col)
        {
            col = col < 0 ? 0 : col;
            col = Foreign.Whole(A(e, "Index")) is > 0 and var index ? _left + index - 1 : col;
            var last = (int)Math.Min((long)col + Math.Max(0, Foreign.Whole(A(e, "Span")) ?? 0), A1.MaxCols - 1);
            var own = A(e, "StyleID");
            var width = Foreign.Real(A(e, "Width"));
            _sheet.Cols(col, last, width is { } points ? Foreign.Letters(points) : null, width is not null && A(e, "AutoFitWidth") == "0", Is(A(e, "Hidden")), 0, false, reading.NumberOf(own ?? _style));
            if (own is not null)
            {
                // The style of the whole table is only for its empty cells.
                _colStyles.Add((col, last, own));
            }
            col = last + 1;
        }

        private void Row(XElement e, ref int row)
        {
            row = Foreign.Whole(A(e, "Index")) is > 0 and var index ? index - 1 : row;
            var span = Math.Max(0, Foreign.Whole(A(e, "Span")) ?? 0);
            var style = A(e, "StyleID");
            var look = reading.NumberOf(style);
            var height = Foreign.Real(A(e, "Height"));
            var about = new NewRow(height, height is not null && A(e, "AutoFitHeight") == "0", Is(A(e, "Hidden")), 0, false, look);
            var now = row;
            _reaching.RemoveAll(a => a.Row2 < now);
            if (_sheet.Begin(row, about))
            {
                var col = _left;
                foreach (var cell in e.Elements(S + "Cell"))
                {
                    Cell(cell, row, style, ref col);
                }
                _sheet.End();
            }
            // Those that follow have no cells, only the same height.
            for (var i = 1; i <= span && row + i < A1.MaxRows && !about.IsPlain; i++)
            {
                reading.Book.CountCells(1, true);
                if (_sheet.Begin(row + i, about))
                {
                    _sheet.End();
                }
            }
            row = (int)Math.Min((long)row + span + 1, A1.MaxRows);
        }

        private void Cell(XElement e, int row, string? rowStyle, ref int col)
        {
            if (Foreign.Whole(A(e, "Index")) is > 0 and var index)
            {
                col = _left + index - 1;
            }
            else
            {
                // Excel does not open a file with a cell below one that reaches down; others mean the next free one.
                foreach (var a in _reaching)
                {
                    col = a.Contains(row, col) ? a.Col2 + 1 : col;
                }
            }
            if (col >= A1.MaxCols)
            {
                return;
            }
            int across = Math.Clamp(Foreign.Whole(A(e, "MergeAcross")) ?? 0, 0, A1.MaxCols - 1 - col), down = Math.Clamp(Foreign.Whole(A(e, "MergeDown")) ?? 0, 0, A1.MaxRows - 1 - row);
            var at = col;
            var style = A(e, "StyleID") ?? rowStyle ?? _colStyles.Find(c => at >= c.First && at <= c.Last).Style;
            var look = reading.NumberOf(style);
            reading.Book.CountCells(1, false);
            var data = e.Element(S + "Data");
            var value = Value(data);
            if (A(e, "Formula") is { } written)
            {
                if (reading.Formula(written, row, col) is { } formula)
                {
                    var area = A(e, "ArrayRange") is { } range && Reading.Cells(range, row, col) is [var whole] && whole.TopLeft == new CellPos(row, col) ? whole : (Area?)null;
                    value = value with { Formula = formula, Array = area };
                }
                else
                {
                    reading.Book.LoseFormula();
                }
            }
            if (value.Holds == NewHolds.Text && value.Formula is null)
            {
                value = value with { Common = reading.Book.Text(data is null ? new NewText(value.Text ?? "") : Rich(data, value.Text ?? "")) };
            }
            if (value.Holds == NewHolds.Number && (string?)A(data!, "Type") == "DateTime" && (reading.LookOf(style)?.Format ?? "General") == "General")
            {
                // A day nobody has given a format would be shown as 46380.
                look = reading.Book.Looks.Cell((reading.LookOf(style) ?? new NewLook()) with { Format = value.Number % 1 == 0 ? BuiltInFormats.ShortDate : value.Number < 1 ? "h:mm:ss" : BuiltInFormats.ShortDateTime });
            }
            _sheet.Put(col, look, value);
            if (across > 0 || down > 0)
            {
                _sheet.Merges.Add(new Area(row, col, row + down, col + across));
                if (down > 0 && _reaching.Count < 1000)
                {
                    var area = new Area(row + 1, col, row + down, col + across);
                    var place = _reaching.FindIndex(a => a.Col1 > area.Col1);
                    _reaching.Insert(place < 0 ? _reaching.Count : place, area);
                }
            }
            if (A(e, "HRef") is { Length: > 0 } link)
            {
                Link(link, Ax(e, "HRefScreenTip"), row, col);
            }
            if (e.Element(S + "Comment") is { } note && note.Element(S + "Data") is { } words)
            {
                _sheet.Notes.Add(new NewNote(new CellPos(row, col), Rich(words, words.Value), A(note, "Author") ?? "", Is(A(note, "ShowAlways"))));
            }
            for (var c = col + 1; c <= col + across && look > 0; c++)
            {
                // The lines around a merged cell stand on all that belong to it.
                _sheet.Put(c, look, default);
            }
            col += across + 1;
        }

        private NewCell Value(XElement? data)
        {
            if (data is null)
            {
                return default;
            }
            var text = data.Value;
            switch (A(data, "Type"))
            {
                case "Number" when Foreign.Real(text.Trim()) is { } n:
                    return new NewCell(NewHolds.Number, n);
                case "DateTime" when Foreign.Day(text, reading.Date1904) is { } day:
                    return new NewCell(NewHolds.Number, day);
                case "Boolean" when text.Trim() is "0" or "1" or "true" or "false" or "True" or "False":
                    return new NewCell(NewHolds.Bool, Is(text.Trim()) ? 1 : 0);
                case "Error" when Foreign.Error(text) is { } error:
                    return new NewCell(NewHolds.Error, 0, error);
                default:
                    return text.Length == 0 ? default : new NewCell(NewHolds.Text, 0, text);
            }
        }

        /// <summary>A text whose letters look different: the elements in it are those of web pages.</summary>
        private static NewText Rich(XElement data, string plain)
        {
            if (!data.HasElements)
            {
                return new NewText(plain);
            }
            var letters = new System.Text.StringBuilder();
            var runs = new List<(int, NewFont?)>();
            void Go(XElement e, NewFont font, int depth)
            {
                foreach (var node in e.Nodes())
                {
                    if (node is System.Xml.Linq.XText t)
                    {
                        if (t.Value.Length > 0)
                        {
                            runs.Add((letters.Length, font == new NewFont() ? null : font));
                            letters.Append(t.Value);
                        }
                    }
                    else if (node is XElement inner && depth < 50)
                    {
                        string? Html(string name) => (string?)(inner.Attribute(H + name) ?? inner.Attribute(name));
                        Go(inner, inner.Name.LocalName switch
                        {
                            "B" => font with { Bold = true }, "I" => font with { Italic = true }, "U" => font with { Underline = "single" }, "S" => font with { Strike = true }, "Sub" => font with { Raised = "subscript" }, "Sup" => font with { Raised = "superscript" },
                            "Font" => font with { Name = Html("Face") ?? font.Name, Size = Foreign.Real(Html("Size")) ?? font.Size, Color = Foreign.Color(Html("Color")) ?? font.Color },
                            _ => font,
                        }, depth + 1);
                    }
                }
            }
            Go(data, new NewFont(), 0);
            return new NewText(letters.ToString(), runs);
        }

        private void Link(string address, string? hint, int row, int col)
        {
            if (address.StartsWith('#'))
            {
                _sheet.Links.Add(NewSheet.Link(A1.Cell(row, col), null, address[1..], hint));
            }
            else if (Foreign.IsWeb(address))
            {
                _sheet.Links.Add(NewSheet.Link(A1.Cell(row, col), address, null, hint));
            }
            else
            {
                reading.Book.Lost.Add("links");
            }
        }

        // ---- What stands behind the cells ----

        private void Options(XElement e)
        {
            string? Of(string name) => (string?)e.Element(X + name);
            bool Has(string name) => e.Element(X + name) is not null;
            _sheet.State = Of("Visible") switch { "SheetHidden" => "hidden", "SheetVeryHidden" => "veryHidden", _ => null };
            (_sheet.HidesGrid, _sheet.HidesHeads, _sheet.HidesZeros) = (Has("DoNotDisplayGridlines"), Has("DoNotDisplayHeadings"), Has("DoNotDisplayZeros"));
            _sheet.IsRightToLeft |= Has("DisplayRightToLeft");
            _sheet.Zoom = Foreign.Whole(Of("Zoom")) ?? 100;
            if (Has("FreezePanes"))
            {
                _sheet.Frozen = (Foreign.Whole(Of("SplitHorizontal")) ?? 0, Foreign.Whole(Of("SplitVertical")) ?? 0);
            }
            var pane = e.Element(X + "Panes")?.Elements(X + "Pane").LastOrDefault();
            if (pane is not null)
            {
                _sheet.Active = new CellPos(Math.Clamp(Foreign.Whole((string?)pane.Element(X + "ActiveRow")) ?? 0, 0, A1.MaxRows - 1), Math.Clamp(Foreign.Whole((string?)pane.Element(X + "ActiveCol")) ?? 0, 0, A1.MaxCols - 1));
            }
            _sheet.FitsToPages = Has("FitToPage");

            var setup = e.Element(X + "PageSetup");
            var layout = setup?.Element(X + "Layout");
            var margins = setup?.Element(X + "PageMargins");
            var print = e.Element(X + "Print");
            double Inches(XElement? of, string name, double usual) => of is not null && Foreign.Real(Ax(of, name)) is { } v ? v : usual;
            int? Printed(string name) => Foreign.Whole((string?)print?.Element(X + name));
            if (setup is not null)
            {
                _sheet.Page.Add(Foreign.Margins(Inches(margins, "Left", 0.7), Inches(margins, "Right", 0.7), Inches(margins, "Top", 0.75), Inches(margins, "Bottom", 0.75), Inches(setup.Element(X + "Header"), "Margin", 0.3), Inches(setup.Element(X + "Footer"), "Margin", 0.3)));
            }
            _sheet.Page.Add(E("printOptions", On("horizontalCentered", layout is not null && Is(Ax(layout, "CenterHorizontal"))), On("verticalCentered", layout is not null && Is(Ax(layout, "CenterVertical"))),
                On("headings", print?.Element(X + "RowColHeadings") is not null), On("gridLines", print?.Element(X + "Gridlines") is not null)));
            var start = layout is null ? null : Foreign.Whole(Ax(layout, "StartPageNumber"));
            var isKnown = print?.Element(X + "ValidPrinterInfo") is not null;
            _sheet.Page.Add(E("pageSetup", isKnown && Printed("PaperSizeIndex") is > 0 and < 256 and var paper ? new XAttribute("paperSize", paper) : isKnown ? null : new XAttribute("paperSize", 9), Printed("Scale") is >= 10 and <= 400 and not 100 and var scale ? new XAttribute("scale", scale) : null,
                start is >= 0 and var first ? new XAttribute("firstPageNumber", first) : null, Printed("FitWidth") is >= 0 and <= 32767 and not 1 and var wide ? new XAttribute("fitToWidth", wide) : null, Printed("FitHeight") is >= 0 and <= 32767 and not 1 and var tall ? new XAttribute("fitToHeight", tall) : null,
                print?.Element(X + "LeftToRight") is not null ? new XAttribute("pageOrder", "overThenDown") : null, new XAttribute("orientation", layout is not null && Ax(layout, "Orientation") == "Landscape" ? "landscape" : "portrait"),
                On("blackAndWhite", print?.Element(X + "BlackAndWhite") is not null), On("draft", print?.Element(X + "DraftQuality") is not null),
                (string?)print?.Element(X + "CommentsLayout") switch { "SheetEnd" => new XAttribute("cellComments", "atEnd"), "PrintInPlace" or "InPlace" => new XAttribute("cellComments", "asDisplayed"), _ => null }, On("useFirstPageNumber", start is >= 0)));
            string? Words(string name) => setup?.Element(X + name) is { } h && Ax(h, "Data") is { Length: > 0 and <= 255 } text ? text : null;
            _sheet.Page.Add(E("headerFooter", Words("Header") is { } above ? E("oddHeader", XText.Encode(above)) : null, Words("Footer") is { } below ? E("oddFooter", XText.Encode(below)) : null));
        }

        private void Filter(XElement e)
        {
            if (Reading.Cells(Ax(e, "Range")) is not [var list])
            {
                reading.Book.Lost.Add("filters");
                return;
            }
            var conditions = new List<(int, XElement)>();
            var next = 0;
            foreach (var c in e.Elements(X + "AutoFilterColumn"))
            {
                next = (Foreign.Whole(Ax(c, "Index")) ?? next + 1) - 1;
                var many = Foreign.Real(Ax(c, "Value"));
                var both = c.Element(X + "AutoFilterAnd");
                var those = (both ?? c.Element(X + "AutoFilterOr") ?? c).Elements(X + "AutoFilterCondition").Select(f => (Operator: Foreign.Comparison(Ax(f, "Operator")) ?? "equal", Value: Ax(f, "Value") ?? "")).ToList();
                var condition = Ax(c, "Type") switch
                {
                    "Top" or "TopPercent" or "Bottom" or "BottomPercent" when many is >= 1 and <= 500 => E("top10", Off("top", Ax(c, "Type")!.StartsWith('B')), On("percent", Ax(c, "Type")!.EndsWith("Percent", StringComparison.Ordinal)), new XAttribute("val", many)),
                    "Blanks" => E("filters", new XAttribute("blank", 1)),
                    "NonBlanks" => Foreign.Conditions([("notEqual", " ")], false),
                    "Custom" when those.Count is 1 or 2 => those.Count == 1 && those[0] is { Operator: "equal" } one && !one.Value.AsSpan().ContainsAny('*', '?') ? E("filters", E("filter", new XAttribute("val", XText.Encode(one.Value)))) : Foreign.Conditions(those, both is not null),
                    _ => null,
                };
                if (condition is not null)
                {
                    conditions.Add((next, condition));
                }
                else if (Ax(c, "Type") is not (null or "All"))
                {
                    reading.Book.Lost.Add("filters");
                }
            }
            Foreign.Filter(reading.Book, number, list, conditions);
        }

        private void Rules(XElement e)
        {
            var cells = Reading.Cells((string?)e.Element(X + "Range"));
            foreach (var c in cells.Count == 0 ? [] : e.Elements(X + "Condition"))
            {
                string? Of(string name) => (string?)c.Element(X + name) is { } text ? reading.Formula(text, cells[0].Row1, cells[0].Col1) : null;
                var look = (string?)c.Element(X + "Format")?.Attribute("Style") is { } css ? Foreign.Styled(css) : new NewLook();
                if (Foreign.Rule(reading.Book, Foreign.Comparison((string?)c.Element(X + "Qualifier")), Of("Value1"), Of("Value2"), look) is { } rule)
                {
                    _sheet.Rules.Add((cells, rule));
                }
                else
                {
                    reading.Book.Lost.Add("rules");
                }
            }
        }

        private void Check(XElement e)
        {
            string? Of(string name) => (string?)e.Element(X + name);
            bool Has(string name) => e.Element(X + name) is not null;
            var cells = Reading.Cells(Of("Range"));
            string? Formula(string name) => Of(name) is { } text && cells.Count > 0 ? reading.Formula(text, cells[0].Row1, cells[0].Col1) : null;
            var type = Of("Type") switch { "List" => "list", "Whole" => "whole", "Decimal" => "decimal", "Date" => "date", "Time" => "time", "TextLength" => "textLength", "Custom" => "custom", null or "Any" or "None" => "none", _ => null };
            var comparison = Foreign.Comparison(Of("Qualifier")) ?? "between";
            var (first, second) = comparison is "between" or "notBetween" && Has("Min") ? (Formula("Min"), Formula("Max")) : (Formula("Value"), (string?)null);
            comparison = type is "list" or "custom" or "none" ? "equal" : comparison;
            var made = type is null ? null : Foreign.Check(cells, type, comparison, first, second, new Foreign.CheckWords(!Has("UseBlank"), Has("ComboHide"), Of("ErrorStyle") switch { "Warn" => "warning", "Info" => "information", _ => null },
                !Has("InputHide"), Of("InputTitle"), Of("InputMessage"), !Has("ErrorHide"), Of("ErrorTitle"), Of("ErrorMessage")));
            if (made is null)
            {
                reading.Book.Lost.Add("checks");
                return;
            }
            _sheet.Checks.Add(made);
        }
    }
}
