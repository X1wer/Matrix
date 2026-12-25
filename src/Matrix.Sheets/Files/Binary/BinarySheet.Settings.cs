// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Security.AccessControl;
using System.Xml.Linq;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Files.Old;
using Matrix.Sheets.Model;
using static Matrix.Sheets.Files.Binary.Make;

namespace Matrix.Sheets.Files.Binary;

/// <summary>What a sheet says about itself, and what lies on it.</summary>
internal sealed partial class BinarySheet
{
    private readonly List<XElement> _columns = [];
    private readonly List<XElement> _links = [];
    private readonly List<XElement> _tableParts = [];
    private readonly List<XElement> _ranges = [];
    private readonly List<XElement> _ignored = [];
    private readonly List<XElement> _watches = [];
    private readonly List<XElement> _embedded = [];
    private readonly List<XElement> _controls = [];
    private readonly List<Area> _taken = [];
    private XElement? _view;
    private XElement? _breaks;
    private XElement? _scenarios;
    private XElement? _consolidation;
    private XAttribute?[]? _rangeHash;
    private bool _isLocked, _isOtherView;

    /// <summary>Which version of Excel has brought the records that follow (14: 2010, 15: 2013).</summary>
    private int _version;

    private static string? PaneName(int pane) => pane switch { 0 => "bottomRight", 1 => "topRight", 2 => "bottomLeft", _ => null };

    private bool TakeSetting(BinaryPart r)
    {
        if (_isOtherView)
        {
            // Custom views have settings of their own inside.
            _isOtherView = r.Kind != 425;
            return true;
        }
        switch (r.Kind)
        {
            case 129 or 148 or 133 or 134 or 138 or 390 or 391: break; // beginnings and ends that say nothing, and how large the sheet is
            case 147: // BrtWsProp
                if (Properties(r) is { } properties)
                {
                    _before.Add(properties);
                }
                break;
            case 137: View(r); break; // BrtBeginWsView
            case 151 when _view is not null: // BrtPane
                {
                    double x = r.Double(), y = r.Double();
                    int row = r.Int(), col = r.Int(), active = r.Int(), flags = r.Byte();
                    if ((x > 0 || y > 0) && double.IsFinite(x) && double.IsFinite(y) && row >= 0 && row < A1.MaxRows && col >= 0 && col < A1.MaxCols)
                    {
                        _view.Add(E("pane", x > 0 ? new XAttribute("xSplit", Number(x)) : null, y > 0 ? new XAttribute("ySplit", Number(y)) : null, new XAttribute("topLeftCell", A1.Cell(row, col)), PaneName(active) is { } name ? new XAttribute("activePane", name) : null,
                            (flags & 3) switch { 0 => null, 1 => new XAttribute("state", "frozenSplit"), _ => new XAttribute("state", "frozen") }));
                    }
                    break;
                }
            case 152 when _view is not null: // BrtSel
                {
                    int pane = r.Int(), row = r.Int(), col = r.Int(), which = r.Int();
                    var areas = r.Areas();
                    if (areas.Count > 0 && areas.Count <= 8192 && row >= 0 && row < A1.MaxRows && col >= 0 && col < A1.MaxCols && _view.Elements(N + "selection").Count() < 4)
                    {
                        // The first cell is where the cursor stands when nothing is said.
                        var isFirst = row == 0 && col == 0 && areas is [{ Rows: 1, Cols: 1, Row1: 0, Col1: 0 }];
                        if (Any(E("selection", PaneName(pane) is { } name ? new XAttribute("pane", name) : null, isFirst ? null : new XAttribute("activeCell", A1.Cell(row, col)), which > 0 && which < areas.Count ? new XAttribute("activeCellId", which) : null, isFirst ? null : new XAttribute("sqref", Ranges(areas)))) is { } selection)
                        {
                            _view.Add(selection);
                        }
                    }
                    break;
                }
            case 485: Format(r); break; // BrtWsFmtInfo
            case 60: Column(r); break; // BrtColInfo
            case 663: Put(E("sheetCalcPr", On("fullCalcOnLoad", (r.Byte() & 1) != 0))); break; // BrtSheetCalcProp
            case 535 or 678: Lock(r); break; // BrtSheetProtection, BrtSheetProtectionIso
            case 680: // BrtRangeProtectionIso
                {
                    var spin = r.UInt();
                    r.Areas();
                    r.Text();
                    r.Skip(r.Int());
                    _rangeHash = BinaryBook.Hash("", r, spin);
                    break;
                }
            case 536: Range(r, r.Short(), null); break; // BrtRangeProtection
            case 1103: // BrtRangeProtection14
                {
                    var areas = r.Head(book, OldPlace.Cell).Areas;
                    Range(r, r.Short(), areas);
                    break;
                }
            case 1104: Lose("newer"); break;
            case 500: // BrtBeginScenMan
                {
                    int current = r.Short(), shown = r.Short();
                    var results = r.Areas();
                    _scenarios = E("scenarios", current != 0xFFFF ? new XAttribute("current", current) : null, shown != 0xFFFF ? new XAttribute("show", shown) : null, results.Count > 0 ? new XAttribute("sqref", Ranges(results)) : null);
                    break;
                }
            case 502 when _scenarios is not null: // BrtBeginSct
                {
                    r.Short();
                    bool locked = r.Flag(), hidden = r.Flag();
                    string name = r.Text(), comment = r.Text(), user = r.Text();
                    _scenarios.Add(E("scenario", If("name", name), On("locked", locked), On("hidden", hidden), IfAny("user", user), IfAny("comment", comment)));
                    break;
                }
            case 504 when _scenarios?.LastNode is XElement scenario: // BrtSlc
                {
                    int row = r.Int(), col = r.Int();
                    r.Int();
                    r.Int();
                    var format = r.Short();
                    if (row >= 0 && row < A1.MaxRows && col >= 0 && col < A1.MaxCols)
                    {
                        scenario.Add(E("inputCells", new XAttribute("r", A1.Cell(row, col)), format > 0 ? new XAttribute("numFmtId", format) : null, If("val", r.Text())));
                    }
                    break;
                }
            case 503: break;
            case 501: // BrtEndScenMan
                foreach (var s in _scenarios?.Elements().ToList() ?? [])
                {
                    s.SetAttributeValue("count", s.Elements().Count());
                    if (!s.HasElements)
                    {
                        s.Remove();
                    }
                }
                Put(_scenarios?.HasElements == true ? _scenarios : null);
                break;
            case 495: // BrtBeginDCon
                {
                    int function = r.Byte(), flags = r.Byte();
                    string[] names = ["average", "countNums", "count", "max", "min", "product", "stdDev", "stdDevp", "sum", "var", "varp"];
                    _consolidation = E("dataConsolidate", function < names.Length && names[function] != "sum" ? new XAttribute("function", names[function]) : null, On("leftLabels", (flags & 1) != 0), On("topLabels", (flags & 2) != 0), On("link", (flags & 4) != 0));
                    break;
                }
            case 496: Put(_consolidation); break; // BrtEndDCon
            case 497 or 498: break;
            case 499: Lose("newer"); break; // BrtDRef: where the numbers came from
            case 422: // BrtBeginUserShViews
                Lose("views");
                _isOtherView = true;
                break;
            case 176: // BrtMergeCell
                if (r.Area() is { } merged && (merged.Rows > 1 || merged.Cols > 1))
                {
                    _taken.Add(merged);
                }
                break;
            case 177: break;
            case 178: Put(List("mergeCells", Merged())); break;
            case 537: // BrtPhoneticInfo
                {
                    int font = r.Short(), kind = r.Int(), place = r.Int();
                    Put(BinaryLooks.Hint(font, kind, place));
                    break;
                }
            case 494: Link(r); break; // BrtHLink
            case 477: // BrtPrintOptions
                {
                    var flags = r.Short();
                    Put(Any(E("printOptions", On("horizontalCentered", (flags & 1) != 0), On("verticalCentered", (flags & 2) != 0), On("headings", (flags & 4) != 0), On("gridLines", (flags & 8) != 0))));
                    break;
                }
            case 476: Put(Margins(r)); break; // BrtMargins
            case 478: Put(PageSetup(r)); break; // BrtPageSetup
            case 479: Put(Any(Headers(r))); break; // BrtBeginHeaderFooter
            case 480: break;
            case 392 or 394: _breaks = E(r.Kind == 392 ? "rowBreaks" : "colBreaks"); break;
            case 396 when _breaks is not null: // BrtBrk
                {
                    int at = r.Int(), from = r.Int(), to = r.Int();
                    bool own = r.Flag(), pivot = r.Flag();
                    if (at <= 0 || to < from)
                    {
                        break;
                    }
                    _breaks.Add(E("brk", new XAttribute("id", at), from > 0 ? new XAttribute("min", from) : null, new XAttribute("max", to), On("man", own), On("pt", pivot)));
                    break;
                }
            case 393 or 395:
                if (_breaks is { HasElements: true })
                {
                    _breaks.Add(new XAttribute("count", _breaks.Elements().Count()), new XAttribute("manualBreakCount", _breaks.Elements().Count(b => b.Attribute("man") is not null)));
                    Put(_breaks);
                }
                _breaks = null;
                break;
            case 605 or 606 or 648 or 650 or 1169 or 1170: break;
            case 607: // BrtCellWatch
                {
                    int row = r.Int(), col = r.Int();
                    if (row >= 0 && row < A1.MaxRows && col >= 0 && col < A1.MaxCols)
                    {
                        _watches.Add(E("cellWatch", new XAttribute("r", A1.Cell(row, col))));
                    }
                    break;
                }
            case 649: // BrtCellIgnoreEC
                {
                    var flags = r.Int();
                    Ignore(flags, r.Areas());
                    break;
                }
            case 1105: // BrtCellIgnoreEC14
                {
                    var areas = r.Head(book, OldPlace.Cell).Areas;
                    Ignore(r.Int(), areas);
                    break;
                }
            case >= 589 and <= 595: break; // smart tags, which Excel itself does not show any more
            case 554 or 555 or 556 or 557: break; // what was published on the web, and where
            case 35: // BrtFRTBegin
                _version = r.Short() >> 8;
                break;
            case 1045 or 3072 or 1024 or 36 or 37 or 38: break;
            default:
                return false;
        }
        return true;
    }

    /// <summary>What is made of several records, and belongs to the new sheet when the old one has ended.</summary>
    private IEnumerable<XElement> Collected()
    {
        XElement?[] all =
        [
            _ranges.Count > 0 ? E("protectedRanges", _ranges) : null, _links.Count > 0 ? E("hyperlinks", _links) : null, _watches.Count > 0 ? E("cellWatches", _watches) : null, _ignored.Count > 0 ? E("ignoredErrors", _ignored) : null,
            _embedded.Count > 0 ? E("oleObjects", _embedded) : null, _controls.Count > 0 ? E("controls", _controls) : null, List("tableParts", _tableParts), .. Ruled(),
        ];
        return all.OfType<XElement>();
    }

    private static XElement? Properties(BinaryPart r)
    {
        int flags = r.Short() | r.Byte() << 16;
        bool Is(int bit) => (flags >> bit & 1) != 0;
        var color = BinaryLooks.Color(r);
        r.Int();
        r.Int();
        return Any(E("sheetPr", On("syncHorizontal", Is(11)), On("syncVertical", Is(12)), On("transitionEvaluation", Is(13)), On("transitionEntry", Is(14)), Off("published", !Is(3)), IfAny("codeName", r.Text()), On("filterMode", Is(16)), Off("enableFormatConditionsCalculation", !Is(17)),
            color is [] or [{ Name.LocalName: "auto" }] or [{ Name.LocalName: "indexed", Value: "64" }] ? null : E("tabColor", color),
            Any(E("outlinePr", On("applyStyles", Is(5)), Off("summaryBelow", !Is(6)), Off("summaryRight", !Is(7)), Off("showOutlineSymbols", !Is(10)))), Any(E("pageSetUpPr", Off("autoPageBreaks", !Is(0)), On("fitToPage", Is(8))))));
    }

    private readonly HashSet<int> _windows = [];

    private void View(BinaryPart r)
    {
        int flags = r.Short(), kind = r.Int(), row = r.Int(), col = r.Int(), line = r.Byte();
        r.Skip(3);
        int zoom = r.Short(), normal = r.Short(), breaks = r.Short(), page = r.Short(), window = r.Left >= 4 ? r.Int() : 0;
        bool Is(int bit) => (flags >> bit & 1) != 0;
        XAttribute? Zoom(string name, int value) => value is >= 10 and <= 400 ? new XAttribute(name, value) : null;
        _view = E("sheetView", On("windowProtection", Is(0)), On("showFormulas", Is(1)), Off("showGridLines", !Is(2)), Off("showRowColHeaders", !Is(3)), Off("showZeros", !Is(4)), On("rightToLeft", Is(5)), On("tabSelected", Is(6)), Off("showRuler", !Is(7)),
            Off("showOutlineSymbols", !Is(8)), Off("defaultGridColor", !Is(9)), Off("showWhiteSpace", Is(10)), kind switch { 1 => new XAttribute("view", "pageBreakPreview"), 2 => new XAttribute("view", "pageLayout"), _ => null },
            (row, col) is not (0, 0) && row >= 0 && row < A1.MaxRows && col >= 0 && col < A1.MaxCols ? new XAttribute("topLeftCell", A1.Cell(row, col)) : null, !Is(9) ? new XAttribute("colorId", line) : null,
            zoom == 100 ? null : Zoom("zoomScale", zoom), Zoom("zoomScaleNormal", normal), Zoom("zoomScaleSheetLayoutView", breaks), Zoom("zoomScalePageLayoutView", page), new XAttribute("workbookViewId", window));
        if (window < 0 || window >= Math.Max(1, book.Windows) || !_windows.Add(window))
        {
            // Of a window there is not, or for the second time.
            return;
        }
        if (_before.Find(e => e.Name.LocalName == "sheetViews") is { } views)
        {
            views.Add(_view);
        }
        else
        {
            _before.Add(E("sheetViews", _view));
        }
    }

    private void Format(BinaryPart r)
    {
        int width = r.Int(), letters = r.Short(), height = r.Short(), flags = r.Short(), rows = r.Byte(), cols = r.Byte();
        _usualHeight = height;
        _before.Add(E("sheetFormatPr", letters is not 8 and <= 255 ? new XAttribute("baseColWidth", letters) : null, width is >= 0 and <= 255 * 256 ? new XAttribute("defaultColWidth", Number(width / 256.0)) : null, new XAttribute("defaultRowHeight", Number(height is > 0 and <= 8190 ? height / 20.0 : 15)),
            On("customHeight", (flags & 1) != 0), On("zeroHeight", (flags & 2) != 0), On("thickTop", (flags & 4) != 0), On("thickBottom", (flags & 8) != 0), rows is > 0 and <= 7 ? new XAttribute("outlineLevelRow", rows) : null, cols is > 0 and <= 7 ? new XAttribute("outlineLevelCol", cols) : null));
    }

    private void Column(BinaryPart r)
    {
        int first = r.Int(), last = r.Int(), width = r.Int(), look = r.Int(), flags = r.Short();
        if (first < 0 || last < first || last >= A1.MaxCols || _columns.Count >= A1.MaxCols)
        {
            return;
        }
        var outline = (flags >> 8) & 7;
        _columns.Add(E("col", new XAttribute("min", first + 1), new XAttribute("max", last + 1), new XAttribute("width", Number(Math.Clamp(width, 0, 255 * 256) / 256.0)), look > 0 && look < book.Looks.Count ? new XAttribute("style", look) : null, On("hidden", (flags & 1) != 0), On("bestFit", (flags & 4) != 0),
            On("customWidth", (flags & 2) != 0), On("phonetic", (flags & 8) != 0), outline > 0 ? new XAttribute("outlineLevel", outline) : null, On("collapsed", (flags & 0x1000) != 0)));
    }

    private void Lock(BinaryPart r)
    {
        var isNew = r.Kind == 678;
        uint first = isNew ? r.UInt() : (uint)r.Short();
        string[] names = ["sheet", "objects", "scenarios", "formatCells", "formatColumns", "formatRows", "insertColumns", "insertRows", "insertHyperlinks", "deleteColumns", "deleteRows", "selectLockedCells", "sort", "autoFilter", "pivotTables", "selectUnlockedCells"];
        var allowed = names.Select(_ => r.Flag()).ToArray();
        if (!allowed[0] || _isLocked)
        {
            // The older kind follows the newer one, and says the same.
            return;
        }
        _isLocked = true;
        Put(E("sheetProtection", isNew ? BinaryBook.Hash("", r, first) : first > 0 ? new XAttribute("password", first.ToString("X4", CultureInfo.InvariantCulture)) : null, new XAttribute("sheet", 1),
            names.Select((name, i) => i switch { 0 => null, 1 or 2 or 11 or 15 => On(name, !allowed[i]), _ => Off(name, allowed[i]) })));
    }

    /// <summary>Cells anyone may change, or anyone who knows a password.</summary>
    private void Range(BinaryPart r, int password, List<Area>? areas)
    {
        areas ??= r.Areas();
        var name = r.Text();
        // Users of Windows who may do so without the password.
        var users = r.Int() is > 0 and var size ? Users(r.Bytes(size)) : null;
        if (areas.Count > 0 && name.Length > 0)
        {
            _ranges.Add(E("protectedRange", _rangeHash ?? (object?)(password == 0 ? null : new XAttribute("password", password.ToString("X4", CultureInfo.InvariantCulture))), new XAttribute("sqref", Ranges(areas)), If("name", name), If("securityDescriptor", users)));
        }
        _rangeHash = null;
    }

    /// <summary>The letters in which Windows writes who may do what.</summary>
    private static string? Users(byte[] descriptor)
    {
        try
        {
            return new RawSecurityDescriptor(descriptor, 0).GetSddlForm(AccessControlSections.All);
        }
        catch (Exception e) when (e is ArgumentException or OverflowException)
        {
            return null;
        }
    }

    private void Ignore(int flags, List<Area> areas)
    {
        string[] names = ["evalError", "emptyCellReference", "numberStoredAsText", "formulaRange", "formula", "twoDigitTextYear", "unlockedFormula", "listDataValidation", "calculatedColumn"];
        if (areas.Count > 0)
        {
            _ignored.Add(E("ignoredError", new XAttribute("sqref", Ranges(areas)), names.Select((n, i) => On(n, (flags >> i & 1) != 0))));
        }
    }

    /// <summary>The merged cells in the order of the file. They must not overlap: gone through from the top, only those that reach down to a row can.</summary>
    private List<XElement> Merged()
    {
        var open = new List<Area>();
        var bad = new HashSet<int>();
        foreach (var i in Enumerable.Range(0, _taken.Count).OrderBy(i => _taken[i].Row1).ThenBy(i => _taken[i].Col1).ThenBy(i => i))
        {
            var area = _taken[i];
            open.RemoveAll(o => o.Row2 < area.Row1);
            if (open.Exists(o => o.Overlaps(area)))
            {
                bad.Add(i);
                Lose("damaged");
            }
            else
            {
                open.Add(area);
            }
        }
        return [.. _taken.Where((_, i) => !bad.Contains(i)).Select(a => E("mergeCell", new XAttribute("ref", A1.Range(a))))];
    }

    private void Link(BinaryPart r)
    {
        var area = r.Area();
        string rel = r.Text(), place = r.Text(), tip = r.Text(), shown = r.Text();
        if (area is { } a && (rel.Length == 0 || hasRel(rel)))
        {
            _links.Add(E("hyperlink", new XAttribute("ref", A1.Range(a)), rel.Length > 0 ? Rel(rel) : null, IfAny("location", place), IfAny("tooltip", tip), IfAny("display", shown)));
        }
        else
        {
            Lose("links");
        }
    }

    // ---- Pages; the same for sheets and for sheets with a chart ----

    private static XElement Margins(BinaryPart r)
    {
        string[] names = ["left", "right", "top", "bottom", "header", "footer"];
        double[] usual = [0.7, 0.7, 0.75, 0.75, 0.3, 0.3];
        return E("pageMargins", names.Select((n, i) => new XAttribute(n, Number(r.Double() is var v && v is >= 0 and < 49 ? v : usual[i]))));
    }

    private XElement PageSetup(BinaryPart r)
    {
        int paper = r.Int(), scale = r.Int(), across = r.Int(), down = r.Int(), copies = r.Int(), first = r.Int(), wide = r.Int(), tall = r.Int(), flags = r.Short();
        bool Is(int bit) => (flags >> bit & 1) != 0;
        var rel = r.TextOrNull();
        return E("pageSetup", paper is > 1 and < 256 ? new XAttribute("paperSize", paper) : null, scale is >= 10 and <= 400 and not 100 ? new XAttribute("scale", scale) : null, Is(7) && first >= 0 ? new XAttribute("firstPageNumber", first) : null, wide is >= 0 and <= 32_767 and not 1 ? new XAttribute("fitToWidth", wide) : null,
            tall is >= 0 and <= 32_767 and not 1 ? new XAttribute("fitToHeight", tall) : null, Is(0) ? new XAttribute("pageOrder", "overThenDown") : null, Is(6) ? null : new XAttribute("orientation", Is(1) ? "landscape" : "portrait"), On("blackAndWhite", Is(3)), On("draft", Is(4)),
            Is(5) ? new XAttribute("cellComments", Is(8) ? "atEnd" : "asDisplayed") : null, On("useFirstPageNumber", Is(7)), (flags >> 9 & 3) switch { 1 => new XAttribute("errors", "blank"), 2 => new XAttribute("errors", "dash"), 3 => new XAttribute("errors", "NA"), _ => null },
            across is > 0 and not 600 ? new XAttribute("horizontalDpi", across) : null, down is > 0 and not 600 ? new XAttribute("verticalDpi", down) : null, copies is > 1 and <= 32_767 ? new XAttribute("copies", copies) : null, rel is { Length: > 0 } && hasRel(rel) ? Rel(rel) : null);
    }

    private static XElement Headers(BinaryPart r)
    {
        var flags = r.Short();
        string[] order = ["oddHeader", "oddFooter", "evenHeader", "evenFooter", "firstHeader", "firstFooter"];
        var texts = order.Select(_ => r.Left >= 4 ? r.TextOrNull() : null).ToList();
        return E("headerFooter", On("differentOddEven", (flags & 1) != 0), On("differentFirst", (flags & 2) != 0), Off("scaleWithDoc", (flags & 4) == 0), Off("alignWithMargins", (flags & 8) == 0), order.Select((o, i) => texts[i] is { Length: > 0 } text ? E(o, XText.Encode(text)) : null));
    }

    // ---- Things on the sheet ----

    private void TakeObject(BinaryPart r)
    {
        switch (r.Kind)
        {
            case 550 or 551 or 552 or 562: // BrtDrawing, BrtLegacyDrawing, BrtLegacyDrawingHF, BrtBkHim
                if (r.Text() is var rel && hasRel(rel))
                {
                    Put(E(r.Kind switch { 550 => "drawing", 551 => "legacyDrawing", 552 => "legacyDrawingHF", _ => "picture" }, Rel(rel)));
                }
                break;
            case 638 or 640 or 643 or 645 or 660 or 662: break;
            case 639: // BrtOleObject
                {
                    int aspect = r.Int(), update = r.Int(), shape = r.Int(), flags = r.Short();
                    var program = r.Text();
                    if ((flags & 1) != 0)
                    {
                        Lose("objects");
                        break;
                    }
                    _embedded.Add(E("oleObject", IfAny("progId", program), aspect == 4 ? new XAttribute("dvAspect", "DVASPECT_ICON") : null, On("autoLoad", (flags & 2) != 0), new XAttribute("shapeId", shape), r.Text() is { Length: > 0 } to && hasRel(to) ? Rel(to) : null));
                    break;
                }
            case 644: // BrtActiveX
                {
                    var shape = r.Int();
                    string to = r.Text(), name = r.Text();
                    if (hasRel(to))
                    {
                        _controls.Add(E("control", new XAttribute("shapeId", shape), Rel(to), IfAny("name", name)));
                    }
                    break;
                }
            case 661: // BrtListPart
                if (r.Text() is var part && hasRel(part))
                {
                    _tableParts.Add(E("tablePart", Rel(part)));
                }
                break;
            case 1079 or 1080 or 1082 or 2087 or 2088 or 2090: break;
            case 1081: // BrtBeginSlicerEx: slicers of pivot tables came with Excel 2010, those of tables with 2013
                TakePart(r, _version < 15 ? "{A8765BA9-456A-4dab-B4F3-ACF838C121DE}" : "{3A4CF648-6AED-40f4-86FF-DC5316D8AED3}", X14, "x14", "slicerList", X14 + "slicer");
                break;
            case 2089: TakePart(r, "{7E03D99C-DC04-49d9-9315-930204A7B6E9}", X15, "x15", "timelineRefs", X15 + "timelineRef"); break; // BrtBeginTimelineEx
            default: Lose("newer"); break;
        }
    }

    private void TakePart(BinaryPart r, string uri, XNamespace ns, string prefix, string list, XName name)
    {
        if (r.Head(book, OldPlace.Cell).Rel is { } rel && hasRel(rel))
        {
            Extension(uri, ns, prefix, list).Add(new XElement(name, Rel(rel)));
        }
    }

    /// <summary>A list among the things newer versions put at the end of the sheet.</summary>
    private XElement Extension(string uri, XNamespace ns, string prefix, string list)
    {
        if (_extensions.Find(e => (string?)e.Attribute("uri") == uri) is not { } known)
        {
            _extensions.Add(known = Ext(uri, ns, prefix, new XElement(ns + list, list is "slicerList" or "timelineRefs" ? null : new XAttribute(XNamespace.Xmlns + "xm", Xm.NamespaceName))));
        }
        return known.Elements().First();
    }

    private readonly List<XElement> _extensions = [];

    // ---- A sheet that is a chart ----

    /// <summary>Reads the part of a sheet with a chart; the chart itself is a part like any other.</summary>
    public XElement ReadChart(byte[] part)
    {
        var sheet = E("chartsheet", new XAttribute(XNamespace.Xmlns + "r", Sheet.RelNs));
        XElement? properties = null, views = null, locks = null, margins = null, setup = null, headers = null, drawing = null, old = null, oldHeaders = null, background = null;
        var r = new BinaryPart(part);
        while (r.Next())
        {
            try
            {
                switch (r.Kind)
                {
                    case 651: // BrtCsProp
                        {
                            var published = (r.Short() & 1) != 0;
                            var color = BinaryLooks.Color(r);
                            properties = Any(E("sheetPr", Off("published", !published), IfAny("codeName", r.Text()), color is [] or [{ Name.LocalName: "auto" }] or [{ Name.LocalName: "indexed", Value: "64" }] ? null : E("tabColor", color)));
                            break;
                        }
                    case 141: // BrtBeginCsView
                        {
                            int flags = r.Short(), zoom = r.Int();
                            (views ??= E("sheetViews")).Add(E("sheetView", On("tabSelected", (flags & 1) != 0), zoom is >= 10 and <= 400 and not 100 ? new XAttribute("zoomScale", zoom) : null, new XAttribute("workbookViewId", 0), On("zoomToFit", (flags & 2) != 0)));
                            break;
                        }
                    case 679: // BrtCsProtectionIso
                        {
                            var spin = r.UInt();
                            bool content = r.Flag(), objects = r.Flag();
                            locks = Any(E("sheetProtection", BinaryBook.Hash("", r, spin), On("content", content), On("objects", objects)));
                            break;
                        }
                    case 669 when locks is null: // BrtCsProtection
                        {
                            var password = r.Short();
                            bool content = r.Flag(), objects = r.Flag();
                            locks = Any(E("sheetProtection", password > 0 ? new XAttribute("password", password.ToString("X4", CultureInfo.InvariantCulture)) : null, On("content", content), On("objects", objects)));
                            break;
                        }
                    case 476: margins = Margins(r); break;
                    case 652: // BrtCsPageSetup
                        {
                            int paper = r.Int(), across = r.Int(), down = r.Int(), copies = r.Int(), first = r.Short(), flags = r.Short();
                            bool Is(int bit) => (flags >> bit & 1) != 0;
                            var rel = r.TextOrNull();
                            setup = E("pageSetup", paper is > 1 and < 256 ? new XAttribute("paperSize", paper) : null, Is(4) ? new XAttribute("firstPageNumber", first) : null, Is(3) ? null : new XAttribute("orientation", Is(0) ? "landscape" : "portrait"), On("blackAndWhite", Is(2)), On("draft", Is(5)),
                                On("useFirstPageNumber", Is(4)), across is > 0 and not 600 ? new XAttribute("horizontalDpi", across) : null, down is > 0 and not 600 ? new XAttribute("verticalDpi", down) : null, copies is > 1 and <= 32_767 ? new XAttribute("copies", copies) : null, rel is { Length: > 0 } && hasRel(rel) ? Rel(rel) : null);
                            break;
                        }
                    case 479: headers = Any(Headers(r)); break;
                    case 550 or 551 or 552 or 562:
                        if (r.Text() is var to && hasRel(to))
                        {
                            _ = r.Kind switch { 550 => drawing = E("drawing", Rel(to)), 551 => old = E("legacyDrawing", Rel(to)), 552 => oldHeaders = E("legacyDrawingHF", Rel(to)), _ => background = E("picture", Rel(to)) };
                        }
                        break;
                    case 653: Lose("views"); break; // BrtBeginUserCsViews
                }
            }
            catch (ShortRecordException)
            {
                Lose("damaged");
            }
        }
        if (r.IsCut)
        {
            Lose("damaged");
        }
        sheet.Add(properties, views ?? E("sheetViews", E("sheetView", new XAttribute("workbookViewId", 0))), locks, margins, setup, headers, drawing, old, oldHeaders, background);
        return sheet;
    }
}
