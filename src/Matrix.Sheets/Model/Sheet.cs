// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Sheets.Formulas;

namespace Matrix.Sheets.Model;

public enum SheetState { Visible, Hidden, VeryHidden }

/// <summary>
/// One sheet. The cells, columns and merged areas are objects of their own; everything else the file says about the sheet
/// stays in <see cref="Xml"/>, known or not, and goes back into the file. Changes go through <see cref="Workbook"/>,
/// so they can be undone.
/// </summary>
public sealed class Sheet
{
    public static readonly XNamespace Ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    public static readonly XNamespace RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    // The order Excel requires for the children of a worksheet.
    private static readonly string[] Order =
    [
        "sheetPr", "dimension", "sheetViews", "sheetFormatPr", "cols", "sheetData", "sheetCalcPr", "sheetProtection", "protectedRanges", "scenarios", "autoFilter",
        "sortState", "dataConsolidate", "customSheetViews", "mergeCells", "phoneticPr", "conditionalFormatting", "dataValidations", "hyperlinks", "printOptions",
        "pageMargins", "pageSetup", "headerFooter", "rowBreaks", "colBreaks", "customProperties", "cellWatches", "ignoredErrors", "smartTags", "drawing", "legacyDrawing",
        "legacyDrawingHF", "drawingHF", "picture", "oleObjects", "controls", "webPublishItems", "tableParts", "extLst",
    ];

    private (int Row, int Col)? _last;

    internal Sheet(Workbook book, string name, bool isWorksheet = true)
    {
        Book = book;
        Name = name;
        IsWorksheet = isWorksheet;
        Xml = new XElement(Ns + "worksheet", new XAttribute(XNamespace.Xmlns + "r", RelNs.NamespaceName),
            new XElement(Ns + "sheetViews", new XElement(Ns + "sheetView", new XAttribute("workbookViewId", 0))),
            new XElement(Ns + "sheetFormatPr", new XAttribute("defaultRowHeight", 15)),
            new XElement(Ns + "sheetData"),
            new XElement(Ns + "pageMargins", new XAttribute("left", 0.7), new XAttribute("right", 0.7), new XAttribute("top", 0.75), new XAttribute("bottom", 0.75), new XAttribute("header", 0.3), new XAttribute("footer", 0.3)));
    }

    public Workbook Book { get; }

    public string Name { get; internal set; }

    public SheetState State { get; internal set; }

    /// <summary>False for chart sheets and other kinds this program only keeps.</summary>
    public bool IsWorksheet { get; }

    public CellStore Cells
    {
        get
        {
            Book.Seen();
            return field;
        }
    } = new();

    public IReadOnlyList<ColSpan> Columns { get; internal set; } = [];

    public IReadOnlyList<Area> Merges { get; internal set; } = [];

    /// <summary>The sheet's XML with an empty "sheetData"; never changed in place, only replaced (<see cref="Workbook.SetXml"/>).</summary>
    public XElement Xml
    {
        get
        {
            Book.Seen();
            return field;
        }
        internal set;
    }

    /// <summary>The part of the file; null for a sheet that has not been saved yet.</summary>
    public string? Part { get; internal set; }

    /// <summary>The sheet's number in the file (it never changes).</summary>
    public int SheetId { get; internal set; }

    /// <summary>Must be written anew when saving.</summary>
    public bool Changed { get; internal set; }

    /// <summary>Cells that show a result of an array formula standing in another cell.</summary>
    internal Dictionary<long, Formula> Spills { get; } = [];

    /// <summary>Dynamic formulas that cannot spread out because something is in the way.</summary>
    internal HashSet<Formula> Blocked { get; } = [];

    /// <summary>Results of array formulas are shown in cells other than those of the formulas.</summary>
    public bool HasSpills => Spills.Count > 0;

    /// <summary>Nothing is in the cell and nothing is shown there.</summary>
    public bool IsFreeAt(int row, int col) => Cells.Get(row, col) is null or { IsBlank: true } && !Spills.ContainsKey(Key(row, col));

    internal static long Key(int row, int col) => ((long)row << 14) | (uint)col;

    internal void ForgetExtent() => _last = null;

    /// <summary>From A1 to the last cell with content or format.</summary>
    public Area UsedArea
    {
        get
        {
            _last ??= Cells.Last();
            var (row, col) = _last.Value;
            foreach (var f in Spills.Count > 0 ? Spills.Values.Distinct() : [])
            {
                if (f.Filled is { } a)
                {
                    row = Math.Max(row, a.Row2);
                    col = Math.Max(col, a.Col2);
                }
            }
            return new Area(0, 0, Math.Max(row, 0), Math.Max(col, 0));
        }
    }

    public bool IsEmpty => Cells.Last().Row < 0;

    /// <summary>The merged area a cell belongs to.</summary>
    public Area? MergeAt(int row, int col)
    {
        foreach (var m in Merges)
        {
            if (m.Contains(row, col))
            {
                return m;
            }
        }
        return null;
    }

    public ColSpan? ColumnAt(int col)
    {
        int lo = 0, hi = Columns.Count - 1;
        while (lo <= hi)
        {
            var mid = (lo + hi) / 2;
            var c = Columns[mid];
            if (col < c.First)
            {
                hi = mid - 1;
            }
            else if (col > c.Last)
            {
                lo = mid + 1;
            }
            else
            {
                return c;
            }
        }
        return null;
    }

    /// <summary>The format of a cell, also of one that does not exist (then the row's or the column's).</summary>
    public int StyleAt(int row, int col)
    {
        var data = Cells.Row(row);
        return data?.Get(col)?.Style ?? data?.Props.Style ?? ColumnAt(col)?.Style ?? 0;
    }

    /// <summary>What the cell shows, array results included.</summary>
    public CellValue ValueAt(int row, int col) => Book.Calculator.ValueAt(this, row, col);

    // ---- Colouring rules ----

    private SheetRules? _rules;

    /// <summary>The rules that colour cells by their values, and what they give.</summary>
    public SheetRules Rules => _rules is { } r && ReferenceEquals(r.Xml, Xml) ? r : _rules = new SheetRules(this);

    /// <summary>How the cell looks, with what the rules change on it.</summary>
    public CellStyle LookAt(int row, int col) => Rules.At(row, col)?.Style ?? BaseLook(row, col);

    /// <summary>Whether the box in a cell is ticked; null when it shows none. An empty cell made for a box shows one without a tick.</summary>
    public bool? BoxAt(int row, int col) => Cells.Get(row, col) is not { } cell || !Book.Styles[cell.Style].IsBox ? null : ValueAt(row, col) switch { { IsBool: true, Bool: var on } => on, { IsEmpty: true } => false, _ => null };

    // ---- Tables ----

    private Pivots.SheetPivots? _pivots;

    /// <summary>The pivot tables on the sheet, as the file's parts describe them.</summary>
    public Pivots.SheetPivots Pivots => _pivots is { } p && ReferenceEquals(p.Package, Book.Package) && p.Part == Part ? p : _pivots = new Pivots.SheetPivots(this, _pivots);

    private TableLooks? _tables;

    /// <summary>What the styles of the tables give to their cells.</summary>
    public TableLooks TableLooks => _tables is { IsCurrent: true } t ? t : _tables = new TableLooks(this);

    /// <summary>The cell's own format over what the style of its table gives; the rules come on top of this.</summary>
    public CellStyle BaseLook(int row, int col)
    {
        var id = StyleAt(row, col);
        return TableLooks is { IsEmpty: false } t && t.At(row, col, id) is { } look ? look : Book.Styles[id];
    }

    // ---- Small charts in cells ----

    private SheetSparks? _sparks;

    public SheetSparks Sparks => _sparks is { } s && ReferenceEquals(s.Xml, Xml) ? s : _sparks = new SheetSparks(this);

    // ---- Groups ----

    private Outline? _rowOutline;
    private Outline? _columnOutline;

    /// <summary>The groups of rows that can be folded up.</summary>
    public Outline RowOutline => _rowOutline ??= Outline.Of(this, true);

    public Outline ColumnOutline => _columnOutline ??= Outline.Of(this, false);

    /// <summary>Rows or columns have changed (or where the sums of their groups stand).</summary>
    internal void ForgetOutline() => (_rowOutline, _columnOutline) = (null, null);

    // ---- What may be typed ----

    private SheetChecks? _checks;

    /// <summary>The checks that say what may be typed where, and their lists to choose from.</summary>
    public SheetChecks Checks => _checks is { } c && ReferenceEquals(c.Xml, Xml) ? c : _checks = new SheetChecks(this);

    // ---- What looks like a slip ----

    private SheetCases? _cases;

    /// <summary>Values for some cells, kept under a name.</summary>
    public SheetCases Cases => _cases is { } c && ReferenceEquals(c.Xml, Xml) ? c : _cases = new SheetCases(this);

    private SheetSuspects? _suspects;

    /// <summary>The cells somebody should have a look at.</summary>
    public SheetSuspects Suspects => _suspects is { } s && ReferenceEquals(s.Xml, Xml) ? s : _suspects = new SheetSuspects(this);

    // ---- Notes and links ----

    private SheetNotes? _notes;
    private SheetLinks? _links;

    public SheetNotes Notes => _notes is { } n && ReferenceEquals(n.Package, Book.Package) && n.Part == Part ? n : _notes = new SheetNotes(Book.Package, Part);

    public SheetLinks Links => _links is { } l && ReferenceEquals(l.Xml, Xml) && ReferenceEquals(l.Package, Book.Package) ? l : _links = new SheetLinks(this);

    // ---- The rest of the XML ----

    public XElement? Element(string name) => Xml.Element(Xml.Name.Namespace + name);

    internal XNamespace N => Xml.Name.Namespace;

    /// <summary>A copy of the sheet's XML in which one element is replaced, added at its proper place, or (null) removed.</summary>
    internal static XElement With(XElement xml, string name, XElement? element)
    {
        var copy = new XElement(xml);
        var old = copy.Element(copy.Name.Namespace + name);
        if (element is null)
        {
            old?.Remove();
            return copy;
        }
        if (old is not null)
        {
            old.ReplaceWith(element);
            return copy;
        }
        Insert(copy, element);
        return copy;
    }

    /// <summary>Puts an element where it belongs among the others, behind those of its own kind.</summary>
    internal static void Insert(XElement xml, XElement element)
    {
        var place = Array.IndexOf(Order, element.Name.LocalName);
        var after = xml.Elements().LastOrDefault(e => Array.IndexOf(Order, KindOf(e)) is var i && i >= 0 && i <= place);
        if (after is null)
        {
            xml.AddFirst(element);
        }
        else
        {
            after.AddAfterSelf(element);
        }
    }

    /// <summary>The name of an element. Excel wraps some that older programs do not know, as those of form controls: then what is inside counts.</summary>
    internal static string KindOf(XElement e) => e.Name.LocalName == "AlternateContent" && e.Elements().Elements().FirstOrDefault() is { } inner ? inner.Name.LocalName : e.Name.LocalName;

    /// <summary>Whether an element stands behind another one in the file; unknown ones count as late ones.</summary>
    internal static bool ComesAfter(string name, string other) => Array.IndexOf(Order, name) is var i && (i < 0 || i > Array.IndexOf(Order, other));

    private XElement? View => Element("sheetViews")?.Elements().FirstOrDefault();

    private XElement? Pane => View?.Element(N + "pane") is { } p && SheetWindow.IsHeld(p) ? p : null;

    private static double Read(XElement? e, string name, double missing) =>
        double.TryParse((string?)e?.Attribute(name), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : missing;

    internal static bool Flag(XElement? e, string name, bool missing) => (string?)e?.Attribute(name) is { } s ? s is "1" or "true" or "on" : missing;

    /// <summary>Rows that stay at the top when scrolling.</summary>
    public int FrozenRows => (int)Math.Clamp(Read(Pane, "ySplit", 0), 0, A1.MaxRows - 1);

    public int FrozenCols => (int)Math.Clamp(Read(Pane, "xSplit", 0), 0, A1.MaxCols - 1);

    /// <summary>The first cell in the upper left corner of the window.</summary>
    public CellPos ViewTopLeft => A1.TryCell((string?)View?.Attribute("topLeftCell") ?? "", out var r, out var c) ? new(r, c) : default;

    /// <summary>The first of the frozen rows and columns: a sheet that was frozen while it was scrolled keeps showing those, and nobody gets to the ones before. In a direction where nothing is frozen, zero.</summary>
    public CellPos FrozenFrom => new(FrozenRows > 0 ? ViewTopLeft.Row : 0, FrozenCols > 0 ? ViewTopLeft.Col : 0);

    /// <summary>The first cell of the part that scrolls; where the window is cut, of the one at the lower right.</summary>
    public CellPos ScrolledTo
    {
        get
        {
            var first = ViewTopLeft;
            if (View?.Element(N + "pane") is not { } pane)
            {
                return first;
            }
            var at = A1.TryCell((string?)pane.Attribute("topLeftCell") ?? "", out var r, out var c) ? new CellPos(r, c) : first;
            if (Pane is null)
            {
                return at;
            }
            if (View.Attribute("topLeftCell") is not null)
            {
                // Where nothing is frozen both parts scroll together, and Excel says how far for the view, not for the part (measured).
                at = new CellPos(FrozenRows > 0 ? at.Row : first.Row, FrozenCols > 0 ? at.Col : first.Col);
            }
            return BehindFrozen(at);
        }
    }

    /// <summary>The same cell, or the first one after the frozen rows and columns when it is not after them: a file may contradict itself.</summary>
    internal CellPos BehindFrozen(CellPos at) =>
        new(FrozenRows > 0 ? Math.Min(Math.Max(at.Row, FrozenFrom.Row + FrozenRows), A1.MaxRows - 1) : at.Row, FrozenCols > 0 ? Math.Min(Math.Max(at.Col, FrozenFrom.Col + FrozenCols), A1.MaxCols - 1) : at.Col);

    /// <summary>Where the window is cut into parts that scroll on their own; null when it is whole.</summary>
    public WindowCut? Cut => SheetWindow.CutOf(this, View, Zoom);

    /// <summary>The part of a cut window that has the keyboard: the one below, the one at the right.</summary>
    public (bool Low, bool Right) ActivePart => (string?)View?.Element(N + "pane")?.Attribute("activePane") switch { "bottomRight" => (true, true), "bottomLeft" => (true, false), "topRight" => (false, true), _ => (false, false) };

    /// <summary>How the sheet is looked at.</summary>
    public ViewKind ViewAs => SheetWindow.KindOf(View);

    /// <summary>The zoom of one of the views, 1 = 100%; null when the file does not say it.</summary>
    public double? ZoomIn(ViewKind kind) => SheetWindow.ZoomOf(View, kind);

    public bool ShowGridLines => Flag(View, "showGridLines", true);

    public bool ShowZeros => Flag(View, "showZeros", true);

    /// <summary>1 = 100%.</summary>
    public double Zoom => Math.Clamp(Read(View, "zoomScale", 100), 10, 400) / 100;

    public CellPos ActiveCell
    {
        get
        {
            var pane = View?.Element(N + "pane");
            var active = (string?)pane?.Attribute("activePane") ?? "topLeft";
            // Of a window with parts a file only says what is selected where that is not the first cell.
            var selection = View?.Elements(N + "selection").FirstOrDefault(s => ((string?)s.Attribute("pane") ?? "topLeft") == active) ?? (pane is null ? View?.Element(N + "selection") : null);
            return A1.TryCell((string?)selection?.Attribute("activeCell") ?? "", out var r, out var c) ? new(r, c) : default;
        }
    }

    /// <summary>
    /// Where the user is on the sheet. It goes into the file with a sheet that is written anew anyway; for looking around
    /// alone nothing is changed.
    /// </summary>
    public SheetView? LastView { get; set; }

    /// <summary>In characters; what a column without a width of its own has, with a font whose digits are 7 pixels wide.</summary>
    public double DefaultColWidth => ColWidthFor(7);

    /// <summary>
    /// The same for another font. When the file does not say it, there is room for eight digits and the margins, made up to a multiple
    /// of eight pixels.
    /// </summary>
    internal double ColWidthFor(double digit)
    {
        var f = Element("sheetFormatPr");
        var width = Read(f, "defaultColWidth", 0);
        return width > 0 ? width : Math.Truncate(Math.Ceiling(((Math.Clamp(Read(f, "baseColWidth", 8), 0, 255) * digit) + 5) / 8) * 8 / digit * 256) / 256;
    }

    /// <summary>In points.</summary>
    public double DefaultRowHeight => Math.Clamp(Read(Element("sheetFormatPr"), "defaultRowHeight", 15), 1, 409);

    public bool RowsHiddenByDefault => Flag(Element("sheetFormatPr"), "zeroHeight", false);

    public bool IsProtected => Lock.IsOn;

    private SheetLock? _lock;
    private XElement? _lockXml;

    /// <summary>The protection of the sheet: whether it is on, and what it lets through.</summary>
    public SheetLock Lock
    {
        get
        {
            if (_lock is null || !ReferenceEquals(_lockXml, Xml))
            {
                (_lock, _lockXml) = (new SheetLock(Element("sheetProtection"), Element("protectedRanges")), Xml);
            }
            return _lock;
        }
    }

    /// <summary>Macros of Excel may work on it although it is protected ("UserInterfaceOnly"). No file says so: it lasts as long as the workbook is open.</summary>
    internal bool IsOpenToMacros { get; set; }

    /// <summary>The protection that was taken off last, with the right password.</summary>
    internal XElement? LastLock { get; set; }

    /// <summary>The area with filter buttons (its first row is the header).</summary>
    public Area? FilterArea => A1.TryRange((string?)Element("autoFilter")?.Attribute("ref") ?? "", out var a) ? a : null;

    /// <summary>Every filter on the sheet: its own and those of its tables.</summary>
    public IEnumerable<(Area Area, XElement Filter, TableInfo? Table)> Filters
    {
        get
        {
            if (FilterArea is { } own)
            {
                yield return (own, Element("autoFilter")!, null);
            }
            foreach (var t in Book.Tables)
            {
                if (t.Sheet == this && t.Filter is { } f && A1.TryRange((string?)f.Attribute("ref") ?? "", out var a))
                {
                    yield return (a, f, t);
                }
            }
        }
    }

    /// <summary>Whether a filter with a condition decides about a row's visibility.</summary>
    public bool IsFilteredRow(int row) => Filters.Any(f => row > f.Area.Row1 && row <= f.Area.Row2 && f.Filter.Elements().Any(e => e.Name.LocalName == "filterColumn"));

    /// <summary>Whether a filter hides all of these rows. A copy leaves hidden ones out, but when nothing would be left it takes them all, like a single hidden cell.</summary>
    internal bool IsAllFiltered(Area area) => !Enumerable.Range(area.Row1, area.Rows).Any(r => !(Cells.Props(r).Hidden && IsFilteredRow(r)));

    public XElement? TabColor => Element("sheetPr")?.Element(N + "tabColor");

    public override string ToString() => Name;
}

/// <summary>The selection and what is seen of a sheet; "TopLeft" is the first cell under and beside the frozen ones, or below and beside a cut.</summary>
public sealed record SheetView(CellPos Active, Area Selection, CellPos TopLeft, double Zoom)
{
    /// <summary>Where the window is cut: the first cell of the part above and to the left.</summary>
    public CellPos First { get; init; }

    /// <summary>The part below the cut has the keyboard.</summary>
    public bool IsLow { get; init; }

    public bool IsRight { get; init; }

    /// <summary>The zoom of the other ways of looking at the sheet, as far as the user has seen them.</summary>
    public IReadOnlyDictionary<ViewKind, double>? Zooms { get; init; }
}
