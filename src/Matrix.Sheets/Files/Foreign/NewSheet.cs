// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Matrix.Common.Editing;
using Matrix.Common.Files;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Model;
using static Matrix.Sheets.Files.Binary.Make;

namespace Matrix.Sheets.Files.Foreign;

internal enum NewHolds : byte { Nothing, Number, Text, Bool, Error }

/// <summary>What is in a cell: its value, or the formula with its last result.</summary>
internal readonly record struct NewCell(NewHolds Holds, double Number = 0, string? Text = null)
{
    /// <summary>The number of a text in the common list; only for cells without a formula.</summary>
    public int Common { get; init; } = -1;

    /// <summary>What <see cref="NewBook.Formula"/> has given.</summary>
    public string? Formula { get; init; }

    /// <summary>The cells an array formula fills.</summary>
    public Area? Array { get; init; }

    public bool IsEmpty => Holds == NewHolds.Nothing && Formula is null;
}

/// <summary>A row without its cells.</summary>
/// <param name="Height">In points; null for the usual one.</param>
/// <param name="IsOwn">The user has set the height.</param>
/// <param name="IsHidden">It is not to be seen.</param>
/// <param name="Level">How many groups it is in.</param>
/// <param name="IsFolded">The group beside it is folded up.</param>
/// <param name="Look">What its empty cells look like; 0 for nothing of its own.</param>
internal readonly record struct NewRow(double? Height, bool IsOwn, bool IsHidden, int Level, bool IsFolded, int Look)
{
    public bool IsPlain => Height is null && !IsHidden && Level == 0 && !IsFolded && Look == 0;
}

/// <summary>A note beside a cell.</summary>
internal sealed record NewNote(CellPos At, NewText Text, string Author, bool IsShown);

/// <summary>A picture that lies on the sheet; distances in EMU, from a cell or, without one, from the corner of the sheet.</summary>
internal sealed record NewPicture(byte[] Bytes, string Extension, string Type, CellPos? From, (double X, double Y) Offset, (double Width, double Height) Size, string Name, string Description);

/// <summary>A sheet of a workbook that is being put together. The rows are written as they come, from the top to the bottom.</summary>
internal sealed class NewSheet
{
    private const string Office = OoxmlPackage.OfficeRel + "/";
    private static readonly XNamespace Draw = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing", Main = "http://schemas.openxmlformats.org/drawingml/2006/main";

    private readonly NewBook _book;
    private readonly int _number;
    private readonly MemoryStream _rows = new();
    private readonly StringBuilder _line = new();
    private int _row = -1;
    private int _col = -1;
    private int _deepest;

    public NewSheet(NewBook book, string name, int number)
    {
        (_book, Name, _number) = (book, name, number);
    }

    public string Name { get; }

    /// <summary>"hidden", "veryHidden" or null.</summary>
    public string? State { get; set; }

    /// <summary>In points.</summary>
    public double UsualHeight { get; set; } = 15;

    /// <summary>In letters; null for that of the program.</summary>
    public double? UsualWidth { get; set => field = value is > 0 and <= 255 ? value : null; }

    public int? TabColor { get; set; }

    public bool HidesGrid { get; set; }

    public bool HidesHeads { get; set; }

    public bool HidesZeros { get; set; }

    public bool IsRightToLeft { get; set; }

    public int Zoom { get; set; } = 100;

    /// <summary>How many rows and columns stay in sight.</summary>
    public (int Rows, int Cols) Frozen { get; set; }

    public CellPos? Active { get; set; }

    /// <summary>The sums of a group stand above it, or left of it.</summary>
    public (bool Rows, bool Cols) SumsFirst { get; set; }

    public bool FitsToPages { get; set; }

    public List<Area> Merges { get; } = [];

    /// <summary>"cfRule" elements with the cells they are for, the most important first.</summary>
    public List<(IReadOnlyList<Area> Cells, XElement Rule)> Rules { get; } = [];

    public List<XElement> Checks { get; } = [];

    public List<XElement> Links { get; } = [];

    public List<NewNote> Notes { get; } = [];

    public List<NewPicture> Pictures { get; } = [];

    /// <summary>The filter over a list: "autoFilter".</summary>
    public XElement? Filter { get; set; }

    /// <summary>"sheetProtection".</summary>
    public XElement? Lock { get; set; }

    /// <summary>"printOptions", "pageMargins", "pageSetup" and "headerFooter", those there are.</summary>
    public List<XElement> Page { get; } = [];

    /// <summary>A new page begins with these.</summary>
    public SortedSet<int> RowBreaks { get; } = [];

    public SortedSet<int> ColBreaks { get; } = [];

    // ---- Columns ----

    private readonly List<XElement> _cols = [];
    private int _lastCol = -1;

    /// <summary>Describes columns, from left to right.</summary>
    /// <param name="first">The first one.</param>
    /// <param name="last">The last one.</param>
    /// <param name="width">In letters; null for the usual one.</param>
    /// <param name="own">The user has set it.</param>
    /// <param name="hidden">They are not to be seen.</param>
    /// <param name="level">How many groups they are in.</param>
    /// <param name="folded">The group beside them is folded up.</param>
    /// <param name="look">What their empty cells look like.</param>
    public void Cols(int first, int last, double? width, bool own, bool hidden, int level, bool folded, int look)
    {
        first = Math.Max(first, _lastCol + 1);
        last = Math.Min(last, A1.MaxCols - 1);
        if (last < first)
        {
            return;
        }
        _lastCol = last;
        width = width is >= 0 and <= 255 ? width : width > 255 ? 255 : null;
        if (width is null && !hidden && level == 0 && !folded && look == 0)
        {
            return;
        }
        _cols.Add(E("col", new XAttribute("min", first + 1), new XAttribute("max", last + 1), new XAttribute("width", Number(Math.Round(width ?? UsualWidth ?? 9.140625, 8))), look > 0 ? new XAttribute("style", look) : null,
            On("hidden", hidden), On("customWidth", own), level > 0 ? new XAttribute("outlineLevel", Math.Min(level, 7)) : null, On("collapsed", folded)));
    }

    // ---- Rows ----

    /// <summary>Begins a row; false when it cannot stand there (beyond the edge, or not below the last one).</summary>
    public bool Begin(int row, in NewRow about)
    {
        if (row <= _row || row >= A1.MaxRows)
        {
            return false;
        }
        (_row, _col) = (row, -1);
        StopSign.Look();
        _arrays.To(row);
        _line.Clear().Append("<row r=\"").Append(row + 1).Append('"');
        if (about.Look > 0)
        {
            _line.Append(" s=\"").Append(about.Look).Append("\" customFormat=\"1\"");
        }
        if (about.Height is >= 0 and <= 409.5 and var height)
        {
            _line.Append(" ht=\"").Append(Number(Math.Round(height, 2))).Append('"').Append(about.IsOwn ? " customHeight=\"1\"" : "");
        }
        _line.Append(about.IsHidden ? " hidden=\"1\"" : "");
        if (about.Level > 0)
        {
            _deepest = Math.Max(_deepest, Math.Min(about.Level, 7));
            _line.Append(" outlineLevel=\"").Append(Math.Min(about.Level, 7)).Append('"');
        }
        _line.Append(about.IsFolded ? " collapsed=\"1\"" : "").Append('>');
        return true;
    }

    /// <summary>The cells of array formulas that reach into this row, or stand in it.</summary>
    private readonly Lanes _arrays = new();

    private readonly List<Area> _allArrays = [];

    /// <summary>
    /// Array formulas must not reach into each other, and no other formula may stand among their results: such a file nobody could open. What comes later is
    /// left with its last result.
    /// </summary>
    private NewCell Fitting(int col, in NewCell cell)
    {
        if (cell.Formula is null)
        {
            return cell;
        }
        var place = cell.Array ?? Area.Of(_row, col);
        if (place.Count <= 1_000_000 && place.Row1 == _row && _arrays.IsFree(place.Col1, place.Col2))
        {
            if (cell.Array is { } area)
            {
                _arrays.Add(area, _allArrays.Count);
                _allArrays.Add(area);
            }
            return cell;
        }
        _book.LoseFormula();
        return cell with { Formula = null, Array = null, Common = cell.Holds == NewHolds.Text ? _book.Text(new NewText(cell.Text ?? "")) : -1 };
    }

    /// <summary>Puts a cell into the row that has been begun; one that does not stand right of the last one is passed over.</summary>
    public void Put(int col, int look, in NewCell given)
    {
        if (col <= _col || col >= A1.MaxCols || look == 0 && given.IsEmpty)
        {
            return;
        }
        _col = col;
        var cell = Fitting(col, given);
        _line.Append("<c r=\"").Append(A1.Col(col)).Append(_row + 1).Append('"');
        if (look > 0)
        {
            _line.Append(" s=\"").Append(look).Append('"');
        }
        var isResult = cell.Formula is not null;
        var type = cell.Holds switch { NewHolds.Text => isResult ? "str" : "s", NewHolds.Bool => "b", NewHolds.Error => "e", _ => null };
        if (type is not null)
        {
            _line.Append(" t=\"").Append(type).Append('"');
        }
        if (cell.IsEmpty)
        {
            _line.Append("/>");
            return;
        }
        _line.Append('>');
        if (cell.Formula is { } formula)
        {
            _line.Append("<f");
            if (cell.Array is { } area)
            {
                _line.Append(" t=\"array\" ref=\"").Append(A1.Range(area)).Append('"');
            }
            _line.Append('>');
            Escaped(OoxmlPackage.Proper(formula));
            _line.Append("</f>");
        }
        switch (cell.Holds)
        {
            case NewHolds.Number when double.IsFinite(cell.Number):
                _line.Append("<v>").Append(Number(cell.Number)).Append("</v>");
                break;
            case NewHolds.Bool:
                _line.Append("<v>").Append(cell.Number != 0 ? '1' : '0').Append("</v>");
                break;
            case NewHolds.Error:
                _line.Append("<v>").Append(cell.Text).Append("</v>");
                break;
            case NewHolds.Text when !isResult:
                _line.Append("<v>").Append(cell.Common).Append("</v>");
                break;
            case NewHolds.Text:
                _line.Append(cell.Text is { Length: > 0 } t && (char.IsWhiteSpace(t[0]) || char.IsWhiteSpace(t[^1])) ? "<v xml:space=\"preserve\">" : "<v>");
                Escaped(XText.Encode(_book.Room(cell.Text ?? "")));
                _line.Append("</v>");
                break;
        }
        _line.Append("</c>");
    }

    private void Escaped(string text)
    {
        foreach (var c in text)
        {
            _ = c switch { '&' => _line.Append("&amp;"), '<' => _line.Append("&lt;"), '>' => _line.Append("&gt;"), '\r' => _line.Append("&#xD;"), _ => _line.Append(c) };
        }
    }

    public void End()
    {
        _line.Append("</row>");
        if (_rows.Length + _line.Length > OoxmlPackage.MaxPartBytes / 2)
        {
            throw new FileOpenException(OpenProblem.TooLarge, "the sheet is too large");
        }
        _rows.Write(Encoding.UTF8.GetBytes(_line.ToString()));
        if (_line.Capacity > 1 << 22)
        {
            _line.Clear().Capacity = 1 << 12;
        }
    }

    /// <summary>The row that was begun last.</summary>
    public int LastRow => _row;

    // ---- The part ----

    /// <summary>The bytes of the sheet, whose relations go to the package under this name.</summary>
    public byte[] Finish(string part)
    {
        using var ms = new MemoryStream((int)Math.Min(_rows.Length + 4096, int.MaxValue / 2));
        void Write(string text) => ms.Write(Encoding.UTF8.GetBytes(text));
        Write("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\r\n<worksheet xmlns=\"" + N.NamespaceName + "\" xmlns:r=\"" + Sheet.RelNs.NamespaceName + "\">");
        void All(IEnumerable<XElement?> elements)
        {
            foreach (var e in elements.OfType<XElement>())
            {
                Write(OoxmlPackage.Proper(e).ToString(SaveOptions.DisableFormatting));
            }
        }
        All(Before());
        Write("<sheetData>");
        _rows.WriteTo(ms);
        _rows.SetLength(0);
        Write("</sheetData>");
        All(After(part));
        Write("</worksheet>");
        return ms.ToArray();
    }

    private IEnumerable<XElement?> Before()
    {
        yield return Any(E("sheetPr", On("filterMode", Filter?.HasElements == true), TabColor is { } tab ? E("tabColor", new XAttribute("rgb", "FF" + (tab & 0xFFFFFF).ToString("X6", CultureInfo.InvariantCulture))) : null,
            SumsFirst != default ? E("outlinePr", Off("summaryBelow", SumsFirst.Rows), Off("summaryRight", SumsFirst.Cols)) : null, FitsToPages ? E("pageSetUpPr", new XAttribute("fitToPage", 1)) : null));
        var (rows, cols) = (Math.Clamp(Frozen.Rows, 0, A1.MaxRows - 1), Math.Clamp(Frozen.Cols, 0, A1.MaxCols - 1));
        var pane = rows > 0 && cols > 0 ? "bottomRight" : rows > 0 ? "bottomLeft" : "topRight";
        var zoom = Zoom is >= 10 and <= 400 ? Zoom : 100;
        yield return E("sheetViews", E("sheetView", Off("showGridLines", HidesGrid), Off("showRowColHeaders", HidesHeads), Off("showZeros", HidesZeros), On("rightToLeft", IsRightToLeft), On("tabSelected", _number == _book.ActiveSheet),
            zoom != 100 ? new XAttribute("zoomScale", zoom) : null, zoom != 100 ? new XAttribute("zoomScaleNormal", zoom) : null, new XAttribute("workbookViewId", 0),
            rows > 0 || cols > 0 ? E("pane", cols > 0 ? new XAttribute("xSplit", cols) : null, rows > 0 ? new XAttribute("ySplit", rows) : null, new XAttribute("topLeftCell", A1.Cell(rows, cols)), new XAttribute("activePane", pane), new XAttribute("state", "frozen")) : null,
            Active is { } at && at.Row < A1.MaxRows && at.Col < A1.MaxCols ? E("selection", rows > 0 || cols > 0 ? new XAttribute("pane", pane) : null, new XAttribute("activeCell", at.ToString()), new XAttribute("sqref", at.ToString())) : null));
        var deepest = _cols.Select(c => (int?)c.Attribute("outlineLevel") ?? 0).DefaultIfEmpty(0).Max();
        yield return E("sheetFormatPr", UsualWidth is { } width ? new XAttribute("defaultColWidth", Number(Math.Round(width, 8))) : null, new XAttribute("defaultRowHeight", Number(Math.Round(UsualHeight is > 0 and <= 409.5 ? UsualHeight : 15, 2))),
            _deepest > 0 ? new XAttribute("outlineLevelRow", _deepest) : null, deepest > 0 ? new XAttribute("outlineLevelCol", deepest) : null);
        yield return _cols.Count > 0 ? E("cols", _cols) : null;
    }

    private IEnumerable<XElement?> After(string part)
    {
        yield return Lock;
        yield return Filter;
        // Cells with an array formula cannot be merged.
        var merges = Apart(Merges, _allArrays);
        yield return merges.Count > 0 ? E("mergeCells", new XAttribute("count", merges.Count), merges.Select(m => E("mergeCell", new XAttribute("ref", A1.Range(m))))) : null;
        var priority = 0;
        var rules = Rules.Where(r => r.Cells.Count > 0).Take(60_000).ToList();
        for (var i = 0; i < rules.Count;)
        {
            // Rules for the same cells stand together: written once each, a list of thousands of cells would make gigabytes out of a small file.
            var cells = rules[i].Cells;
            var all = E("conditionalFormatting", new XAttribute("sqref", _book.Room(Ranges(cells))));
            for (; i < rules.Count && (ReferenceEquals(rules[i].Cells, cells) || rules[i].Cells.Count == cells.Count && rules[i].Cells.SequenceEqual(cells)); i++)
            {
                var one = new XElement(rules[i].Rule);
                one.SetAttributeValue("priority", ++priority);
                all.Add(one);
            }
            yield return all;
        }
        yield return Checks.Count > 0 ? E("dataValidations", new XAttribute("count", Math.Min(Checks.Count, 60_000)), Checks.Take(60_000)) : null;
        yield return Links.Count > 0 ? E("hyperlinks", Links.Select(l => Linked(l, part)).OfType<XElement>()) : null;
        string[] order = ["printOptions", "pageMargins", "pageSetup", "headerFooter"];
        foreach (var name in order)
        {
            yield return Page.Find(p => p.Name.LocalName == name) is { } own ? Any(own) : null;
        }
        yield return Breaks("rowBreaks", RowBreaks, A1.MaxRows, A1.MaxCols);
        yield return Breaks("colBreaks", ColBreaks, A1.MaxCols, A1.MaxRows);
        yield return Drawing(part);
        yield return Boxes(part);
    }

    /// <summary>Only a thousand and some may be set by hand.</summary>
    private static XElement? Breaks(string name, SortedSet<int> all, int most, int across) => all.Where(b => b > 0 && b < most).Take(1023).ToList() is { Count: > 0 } those
        ? E(name, new XAttribute("count", those.Count), new XAttribute("manualBreakCount", those.Count), those.Select(b => E("brk", new XAttribute("id", b), new XAttribute("max", across - 1), new XAttribute("man", 1)))) : null;

    /// <summary>Those that do not overlap: Excel does not open a file with others.</summary>
    internal static List<Area> Apart(IEnumerable<Area> all, IReadOnlyList<Area>? taken = null)
    {
        var kept = new List<Area>();
        var open = new Lanes();
        foreach (var m in all.Where(m => !m.IsSingle && m.Row1 >= 0 && m.Col1 >= 0 && m.Row2 < A1.MaxRows && m.Col2 < A1.MaxCols).OrderBy(m => m.Row1).ThenBy(m => m.Col1))
        {
            StopSign.Look();
            open.To(m.Row1);
            if (open.IsFree(m.Col1, m.Col2))
            {
                open.Add(m, kept.Count);
                kept.Add(m);
            }
        }
        if (taken is not { Count: > 0 } || kept.Count == 0)
        {
            return kept;
        }
        // Whichever begins further down finds the other one still open.
        var (merges, arrays, gone) = (new Lanes(), new Lanes(), new HashSet<int>());
        foreach (var (area, id, isTaken) in kept.Select((m, i) => (m, i, false)).Concat(taken.Where(a => !a.IsSingle).Select((a, i) => (a, i, true))).OrderBy(x => x.Item1.Row1))
        {
            merges.To(area.Row1);
            arrays.To(area.Row1);
            if (isTaken)
            {
                gone.UnionWith(merges.Over(area.Col1, area.Col2));
            }
            else if (!arrays.IsFree(area.Col1, area.Col2))
            {
                gone.Add(id);
            }
            (isTaken ? arrays : merges).Add(area, id);
        }
        return [.. kept.Where((_, i) => !gone.Contains(i))];
    }

    // ---- What lies on the sheet ----

    /// <summary>The address of a link; it only becomes a relationship when the part has its name. No link is followed here, and none is by itself later.</summary>
    internal static XElement Link(string area, string? address, string? place, string? hint) => E("hyperlink", new XAttribute("ref", area), IfAny("location", place), IfAny("tooltip", hint is { Length: > 255 } ? hint[..255] : hint), address is null ? null : new XAttribute("address", address));

    private XElement? Linked(XElement link, string part)
    {
        var made = new XElement(link);
        if (made.Attribute("address") is { } address)
        {
            made.SetAttributeValue("address", null);
            made.Add(Rel(_book.Package.AddRel(part, Office + "hyperlink", Old.OldSheet.Uri(address.Value), external: true)));
        }
        return made;
    }

    private XElement? Drawing(string part)
    {
        if (Pictures.Count == 0)
        {
            return null;
        }
        var package = _book.Package;
        var file = package.FreeName("xl/drawings/drawing{0}.xml");
        package.Set(file, [], "application/vnd.openxmlformats-officedocument.drawing+xml");
        var root = new XElement(Draw + "wsDr", new XAttribute(XNamespace.Xmlns + "xdr", Draw), new XAttribute(XNamespace.Xmlns + "a", Main));
        var id = 1;
        foreach (var p in Pictures)
        {
            var target = package.FreeName("xl/media/image{0}." + p.Extension);
            package.SetDefaultType(p.Extension, p.Type);
            package.Set(target, p.Bytes);
            id++;
            static long Whole(double v) => (long)Math.Round(Math.Clamp(v, 0, 1e9));
            root.Add(new XElement(Draw + (p.From is null ? "absoluteAnchor" : "oneCellAnchor"),
                p.From is { } at ? new XElement(Draw + "from", new XElement(Draw + "col", at.Col), new XElement(Draw + "colOff", Whole(p.Offset.X)), new XElement(Draw + "row", at.Row), new XElement(Draw + "rowOff", Whole(p.Offset.Y)))
                    : new XElement(Draw + "pos", new XAttribute("x", Whole(p.Offset.X)), new XAttribute("y", Whole(p.Offset.Y))),
                new XElement(Draw + "ext", new XAttribute("cx", Whole(p.Size.Width)), new XAttribute("cy", Whole(p.Size.Height))),
                new XElement(Draw + "pic",
                    new XElement(Draw + "nvPicPr", new XElement(Draw + "cNvPr", new XAttribute("id", id), new XAttribute("name", p.Name.Length > 0 ? XText.Encode(p.Name) : "Picture " + (id - 1).ToString(CultureInfo.InvariantCulture)), IfAny("descr", p.Description)),
                        new XElement(Draw + "cNvPicPr", new XElement(Main + "picLocks", new XAttribute("noChangeAspect", 1)))),
                    new XElement(Draw + "blipFill", new XElement(Main + "blip", new XAttribute(XNamespace.Xmlns + "r", Sheet.RelNs), new XAttribute(Sheet.RelNs + "embed", package.AddRel(file, Office + "image", target))), new XElement(Main + "stretch", new XElement(Main + "fillRect"))),
                    new XElement(Draw + "spPr", new XElement(Main + "xfrm", new XElement(Main + "off", new XAttribute("x", 0), new XAttribute("y", 0)), new XElement(Main + "ext", new XAttribute("cx", Whole(p.Size.Width)), new XAttribute("cy", Whole(p.Size.Height)))),
                        new XElement(Main + "prstGeom", new XAttribute("prst", "rect"), new XElement(Main + "avLst")))),
                new XElement(Draw + "clientData")));
        }
        package.Set(file, root);
        return E("drawing", Rel(package.AddRel(part, Office + "drawing", file)));
    }

    /// <summary>The notes, with the boxes they are shown in.</summary>
    private XElement? Boxes(string part)
    {
        var notes = Notes.Where(n => n.At.Row < A1.MaxRows && n.At.Col < A1.MaxCols).DistinctBy(n => n.At).OrderBy(n => n.At.Row).ThenBy(n => n.At.Col).ToList();
        if (notes.Count == 0)
        {
            return null;
        }
        var package = _book.Package;
        var authors = notes.Select(n => n.Author).Distinct(StringComparer.Ordinal).ToList();
        var numbers = authors.Index().ToDictionary(a => a.Item, a => a.Index, StringComparer.Ordinal);
        var file = package.FreeName("xl/comments{0}.xml");
        package.Set(file, E("comments", E("authors", authors.Select(a => E("author", XText.Encode(a)))),
            E("commentList", notes.Select(n => E("comment", new XAttribute("ref", n.At.ToString()), new XAttribute("authorId", numbers[n.Author]), n.Text.Xml("text"))))), "application/vnd.openxmlformats-officedocument.spreadsheetml.comments+xml");
        package.AddRel(part, Office + "comments", file);
        List<(CellPos, string, string?)> Of(bool shown) => [.. notes.Where(n => n.IsShown == shown).Select(n => (n.At, n.Text.Letters, (string?)null))];
        // The boxes are made hidden; those that were always to be seen come first and are opened.
        var vml = Vml.WithNotes(Vml.New(_number + 1), Of(true)).Replace(";visibility:hidden", "", StringComparison.Ordinal).Replace("<x:Row>", "<x:Visible/><x:Row>", StringComparison.Ordinal);
        vml = Vml.WithNotes(vml, Of(false));
        var old = package.FreeName("xl/drawings/vmlDrawing{0}.vml");
        package.SetDefaultType("vml", Vml.ContentType);
        package.Set(old, Encoding.UTF8.GetBytes(vml));
        return E("legacyDrawing", Rel(package.AddRel(part, Office + "vmlDrawing", old)));
    }
}
