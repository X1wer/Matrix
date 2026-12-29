// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Editing;

/// <summary>
/// Rows or columns put in (a positive count) or taken out (a negative one). With <see cref="Within"/> only some cells
/// move: down or up in those columns, or (when columns are edited) to the right or left in those rows.
/// </summary>
internal readonly record struct StructureEdit(Sheet Sheet, bool Rows, int At, int Count)
{
    /// <summary>The columns in which cells move down or up, or the rows in which they move sideways; what stands beside them stays. Null for whole rows and columns.</summary>
    public (int First, int Last)? Within { get; init; }

    /// <summary>
    /// When not a run of rows but many single ones go or come: their numbers in order, <see cref="At"/> being the first and
    /// <see cref="Count"/> (with its sign) how many there are. New rows come before the rows named; one named twice gets two.
    /// </summary>
    public IReadOnlyList<int>? Each { get; init; }

    /// <summary>How many of the single rows are above this one.</summary>
    private int Above(int i)
    {
        int lo = 0, hi = Each!.Count;
        while (lo < hi)
        {
            var mid = (lo + hi) / 2;
            (lo, hi) = Each[mid] < i ? (mid + 1, hi) : (lo, mid);
        }
        return lo;
    }

    private (int First, int Last) Across(Area a) => Rows ? (a.Col1, a.Col2) : (a.Row1, a.Row2);

    private (int First, int Last) Along(Area a) => Rows ? (a.Row1, a.Row2) : (a.Col1, a.Col2);

    /// <summary>The whole area is among what may move.</summary>
    private bool Moves(Area a) => Within is not { } w || Across(a) is var (first, last) && first >= w.First && last <= w.Last;

    /// <summary>A part of the area would move away from the rest of it.</summary>
    public bool Tears(Area a) => Within is { } w && Across(a) is var (first, last) && first <= w.Last && last >= w.First && !Moves(a) && Along(a).Last >= At;

    /// <summary>The cells that go or come.</summary>
    public Area Span
    {
        get
        {
            var last = Each is { } each && Count < 0 ? each[^1] : At + Math.Abs(Count) - 1;
            return Rows ? new Area(At, Within?.First ?? 0, last, Within?.Last ?? A1.MaxCols - 1) : new Area(Within?.First ?? 0, At, Within?.Last ?? A1.MaxRows - 1, last);
        }
    }

    /// <summary>Every cell that moves or goes.</summary>
    public Area Reach => Rows ? Span with { Row2 = A1.MaxRows - 1 } : Span with { Col2 = A1.MaxCols - 1 };

    /// <summary>Where a row or column is afterwards; null when it has been taken out.</summary>
    public int? Index(int i) => i < At ? i : Each is null ? Count > 0 ? i + Count : i < At - Count ? null : i + Count : Count > 0 ? i + Above(i + 1) : Above(i + 1) > Above(i) ? null : i - Above(i);

    /// <summary>The same, and for one that has been taken out the place where the next one is now.</summary>
    public int Nearest(int i) => Index(i) ?? (Each is null ? At : i - Above(i));

    private (int, int)? Range(int a, int b, int max)
    {
        if (Each is not null)
        {
            var (from, to) = Count > 0 ? (a + Above(a + 1), Math.Min(b + Above(b + 1), max - 1)) : (a - Above(a), b - Above(b + 1));
            return from <= to ? (from, to) : null;
        }
        if (Count > 0)
        {
            return (a >= At ? a + Count : a, Math.Min(b >= At ? b + Count : b, max - 1)) is var (x, y) && x <= y ? (x, y) : null;
        }
        int gone = At - Count - 1;
        var first = a < At ? a : a > gone ? a + Count : At;
        var last = b < At ? b : b > gone ? b + Count : At - 1;
        return first <= last ? (first, last) : null;
    }

    public Area? Map(Area a)
    {
        if (Rows)
        {
            return a.IsWholeCols || !Moves(a) ? a : Range(a.Row1, a.Row2, A1.MaxRows) is var (r1, r2) ? a with { Row1 = r1, Row2 = r2 } : null;
        }
        return a.IsWholeRows || !Moves(a) ? a : Range(a.Col1, a.Col2, A1.MaxCols) is var (c1, c2) ? a with { Col1 = c1, Col2 = c2 } : null;
    }

    /// <summary>
    /// Where the cells of an area are afterwards when it is a list of cells rather than one block (a colouring rule, a
    /// check): the part that moves is taken apart from the parts that stay.
    /// </summary>
    public IEnumerable<Area> Split(Area a)
    {
        if (!Tears(a) || (Rows ? a.IsWholeCols : a.IsWholeRows))
        {
            return Map(a) is { } now ? [now] : [];
        }
        var (first, last) = Within!.Value;
        var (from, to) = Across(a);
        var down = Rows;
        Area Part(int x, int y) => down ? a with { Col1 = x, Col2 = y } : a with { Row1 = x, Row2 = y };
        var parts = new List<Area>();
        if (from < first)
        {
            parts.Add(Part(from, first - 1));
        }
        if (Map(Part(Math.Max(from, first), Math.Min(to, last))) is { } moved)
        {
            parts.Add(moved);
        }
        if (to > last)
        {
            parts.Add(Part(last + 1, to));
        }
        return parts;
    }

    public CellPos? Map(CellPos p) => !Moves(Area.Of(p.Row, p.Col)) ? p : Index(Rows ? p.Row : p.Col) is { } i ? Rows ? p with { Row = i } : p with { Col = i } : null;

    /// <summary>The edit goes through the inside of an area, so that it would be torn or lose a part.</summary>
    public bool CutsInto(Area a)
    {
        if (!Moves(a))
        {
            return Tears(a);
        }
        var (first, last) = Along(a);
        if (Each is not null)
        {
            var inside = Above(last + 1) - Above(Count > 0 ? first + 1 : first);
            return inside > 0 && (Count > 0 || inside <= last - first);
        }
        return Count > 0 ? At > first && At <= last : !(At > last || At - Count - 1 < first) && !(At <= first && At - Count - 1 >= last);
    }

    public bool Swallows(Area a)
    {
        var (first, last) = Along(a);
        return Count < 0 && Moves(a) && (Each is null ? At <= first && At - Count - 1 >= last : Above(last + 1) - Above(first) == last - first + 1);
    }
}

/// <summary>
/// Carries a change of places or names through the XML this program does not model: conditional formats, validations,
/// links, page breaks, drawings, charts, comments, pivot tables. Formulas are rewritten by <paramref name="formula"/>;
/// places on the edited sheet by <paramref name="edit"/> (null when only names change). A pivot table may name a table as
/// the place its rows come from: <paramref name="tables"/> says what stands there now (another name, or cells).
/// </summary>
internal sealed class XmlReferences(Workbook book, StructureEdit? edit, Func<Node, Host, Host, Node> formula, Func<string, (string? Name, Sheet Sheet, Area Area)?>? tables = null)
{
    private static readonly XNamespace Xdr = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";

    private bool _changed;

    /// <summary>Of a sheet only the colouring rules and the checks are concerned; links and sparklines are somebody else's business.</summary>
    public bool RulesOnly { get; init; }

    // ---- Formulas in texts ----

    private string Formula(string text, Host from, Host to)
    {
        if (!Parser.TryParse(text, FormulaSyntax.InFile, from.Row, from.Col, out var tree) || tree is null)
        {
            return text;
        }
        var now = formula(tree, from, to);
        if (ReferenceEquals(now, tree) && from.Row == to.Row && from.Col == to.Col)
        {
            return text;
        }
        _changed = true;
        return Printer.Print(now, FormulaSyntax.InFile, to.Row, to.Col);
    }

    private void Text(XElement e, Host from, Host to)
    {
        var now = Formula(e.Value, from, to);
        if (now != e.Value)
        {
            e.Value = now;
        }
    }

    // ---- Places ----

    /// <param name="list">Areas with spaces between them.</param>
    /// <param name="split">They only list cells, so one of which a part moves may become several.</param>
    private string? Places(string list, bool split = false)
    {
        var areas = A1.Ranges(list);
        var now = (split ? areas.SelectMany(a => edit!.Value.Split(a)) : areas.Select(a => edit!.Value.Map(a)).OfType<Area>()).ToList();
        if (now.Count == areas.Count && now.SequenceEqual(areas))
        {
            return list;
        }
        _changed = true;
        return now.Count == 0 ? null : string.Join(' ', now.Select(A1.Range));
    }

    private static CellPos TopLeft(string? list)
    {
        var areas = A1.Ranges(list);
        return areas.Count == 0 ? default : new CellPos(areas.Min(a => a.Row1), areas.Min(a => a.Col1));
    }

    /// <summary>The sheet's XML after the change, or the same one when nothing in it is concerned.</summary>
    public XElement Map(Sheet sheet)
    {
        _changed = false;
        var xml = new XElement(sheet.Xml);
        var here = edit?.Sheet == sheet;
        foreach (var e in xml.Descendants().ToList())
        {
            if (e.Parent is null)
            {
                continue;
            }
            if (!RulesOnly && e.Name.LocalName == "hyperlink" && (string?)e.Attribute("location") is { Length: > 0 } place && e.Attribute(Sheet.RelNs + "id") is null)
            {
                // A link to a place in the workbook goes where its cells go.
                e.SetAttributeValue("location", Formula(place, default, default));
            }
            switch (e.Name.LocalName)
            {
                case "conditionalFormatting" or "dataValidation":
                    WithFormulas(e, sheet, here);
                    break;
                case "selection" when here:
                    if ((string?)e.Attribute("sqref") is { } selected && Places(selected) is { } still)
                    {
                        e.SetAttributeValue("sqref", still);
                        if (A1.TryRange((string?)e.Attribute("activeCell") ?? "", out var active) && !A1.Ranges(still).Exists(a => a.Contains(active)))
                        {
                            e.SetAttributeValue("activeCell", A1.Ranges(still)[0].TopLeft.ToString());
                        }
                    }
                    break;
                case "protectedRange" or "ignoredError" when here:
                    if ((string?)e.Attribute("sqref") is { } sqref)
                    {
                        Put(e, "sqref", Places(sqref, true));
                    }
                    break;
                case "scenarios" when here && !RulesOnly:
                    if ((string?)e.Attribute("sqref") is { } results)
                    {
                        e.SetAttributeValue("sqref", Places(results, true));
                    }
                    break;
                case "hyperlink" or "autoFilter" or "sortState" or "sortCondition" when here:
                    if ((string?)e.Attribute("ref") is { } r)
                    {
                        if (e.Name.LocalName == "autoFilter")
                        {
                            FilterColumns(e, r);
                        }
                        Put(e, "ref", Places(r));
                    }
                    break;
                case "inputCells" or "cellWatch" or "cellSmartTags" when here:
                    if ((string?)e.Attribute("r") is { } cell)
                    {
                        Put(e, "r", Places(cell));
                    }
                    break;
                case "brk" when here && edit!.Value.Within is null && e.Parent.Name.LocalName == (edit.Value.Rows ? "rowBreaks" : "colBreaks"):
                    // "id" counts the rows above the break; what is put in right there comes behind it.
                    if (int.TryParse((string?)e.Attribute("id"), out var id) && id > 0 && (edit.Value.Count < 0 ? edit.Value.Index(id) : edit.Value.Index(id - 1) + 1) is var now && now != id)
                    {
                        _changed = true;
                        // Above the first row there is nothing to break off.
                        if (now is { } n and > 0)
                        {
                            e.SetAttributeValue("id", n);
                        }
                        else
                        {
                            e.Remove();
                        }
                    }
                    break;
                case "from" or "to" when here && edit!.Value.Within is null && e.Name.Namespace == Xdr:
                    Anchor(e);
                    break;
                case "f" when !RulesOnly && e.Parent.Name.LocalName is not ("formula1" or "formula2" or "cfRule" or "cfvo"):
                    // Sparklines and the like name their cells in full.
                    Text(e, new Host(sheet, 0, 0), new Host(sheet, 0, 0));
                    break;
                case "sqref" when here && e.Parent.Name.LocalName is not ("conditionalFormatting" or "dataValidation"):
                    if (Places(e.Value, true) is { } moved)
                    {
                        e.Value = moved;
                    }
                    else
                    {
                        e.Parent.Remove();
                    }
                    break;
            }
        }
        if (_changed && here && xml.Element(xml.Name.Namespace + "scenarios") is { } cases)
        {
            TidyCases(cases);
        }
        foreach (var name in new[] { "conditionalFormattings", "dataValidations", "hyperlinks", "protectedRanges", "ignoredErrors", "rowBreaks", "colBreaks", "cellWatches", "sparklines", "sparklineGroup", "sparklineGroups", "ext", "extLst" })
        {
            foreach (var e in xml.Descendants().Where(x => x.Name.LocalName == name).ToList())
            {
                if (_changed && (!e.HasElements || name == "sparklineGroup" && !e.Elements().Any(x => x.Name.LocalName == "sparklines")))
                {
                    e.Remove();
                }
                else if (e.Attribute("count") is { } count && name is "dataValidations" or "rowBreaks" or "colBreaks")
                {
                    e.SetAttributeValue("count", e.Elements().Count());
                    if (e.Attribute("manualBreakCount") is not null)
                    {
                        e.SetAttributeValue("manualBreakCount", e.Elements().Count(b => Sheet.Flag(b, "man", false)));
                    }
                }
            }
        }
        return _changed ? xml : sheet.Xml;

        void Put(XElement e, string name, string? value)
        {
            if (value is null)
            {
                e.Remove();
            }
            else
            {
                e.SetAttributeValue(name, value);
            }
        }
    }

    /// <summary>A case without any cells is none, and what is said of them by their number has to fit.</summary>
    internal static void TidyCases(XElement cases)
    {
        foreach (var e in cases.Elements().ToList())
        {
            var left = e.Elements().Count(c => c.Name.LocalName == "inputCells");
            if (left == 0)
            {
                e.Remove();
            }
            else
            {
                e.SetAttributeValue("count", left);
            }
        }
        var many = cases.Elements().Count();
        if (many == 0)
        {
            cases.Remove();
            return;
        }
        foreach (var name in new[] { "current", "show" })
        {
            if (cases.Attribute(name) is { } a && (!int.TryParse(a.Value, out var i) || i < 0 || i >= many))
            {
                a.Value = "0";
            }
        }
    }

    /// <summary>A conditional format or a validation: its formulas are counted from the top left cell of its area.</summary>
    private void WithFormulas(XElement e, Sheet sheet, bool here)
    {
        // Newer kinds keep the area in an element instead of an attribute.
        var inner = e.Elements().FirstOrDefault(x => x.Name.LocalName == "sqref");
        var old = (string?)e.Attribute("sqref") ?? inner?.Value;
        if (old is null)
        {
            return;
        }
        var now = here ? Places(old, true) : old;
        if (now is null)
        {
            e.Remove();
            return;
        }
        if (now != old)
        {
            if (inner is null)
            {
                e.SetAttributeValue("sqref", now);
            }
            else
            {
                inner.Value = now;
            }
        }
        CellPos p = TopLeft(old), q = TopLeft(now);
        Host from = new(sheet, p.Row, p.Col), to = new(sheet, q.Row, q.Col);
        foreach (var f in e.Descendants().ToList())
        {
            if (f.Name.LocalName is "formula" or "formula1" or "formula2" or "f" && !f.HasElements)
            {
                Text(f, from, to);
            }
            else if (f.Name.LocalName == "cfvo" && (string?)f.Attribute("val") is { } val && !double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
            {
                var text = Formula(val, from, to);
                if (text != val)
                {
                    f.SetAttributeValue("val", text);
                }
            }
        }
    }

    /// <summary>The filter of a table, which lives in the table's own part.</summary>
    public void Filter(XElement filter) => FilterColumns(filter, (string?)filter.Attribute("ref") ?? "");

    /// <summary>A filter names its columns by their distance from the first one.</summary>
    private void FilterColumns(XElement filter, string old)
    {
        if (edit!.Value.Rows || !A1.TryRange(old, out var a))
        {
            return;
        }
        if (edit.Value.Within is { } w && (a.Row1 < w.First || a.Row2 > w.Last))
        {
            return;
        }
        var first = edit.Value.Map(a)?.Col1 ?? 0;
        foreach (var c in filter.Elements().Where(x => x.Name.LocalName == "filterColumn").ToList())
        {
            if (int.TryParse((string?)c.Attribute("colId"), out var id))
            {
                if (edit.Value.Index(a.Col1 + id) is { } now)
                {
                    if (now - first != id)
                    {
                        _changed = true;
                        c.SetAttributeValue("colId", now - first);
                    }
                }
                else
                {
                    _changed = true;
                    c.Remove();
                }
            }
        }
    }

    /// <summary>
    /// What lies on the sheet goes with the cells under it, as it was told to: both corners, or only its place, or not at
    /// all. When only some cells move, it goes along if it lies over those alone.
    /// </summary>
    private void Anchored(XElement anchor)
    {
        if (anchor.Element(anchor.Name.Namespace + "from") is not { } from || (string?)anchor.Attribute("editAs") == "absolute")
        {
            return;
        }
        var to = anchor.Element(anchor.Name.Namespace + "to");
        var (along, across, offset) = edit!.Value.Rows ? ("row", "col", "colOff") : ("col", "row", "rowOff");
        int? At(XElement? corner, string name) => int.TryParse(corner?.Element(corner.Name.Namespace + name)?.Value, out var i) ? i : null;
        if (edit.Value.Within is { } w)
        {
            // A corner exactly on the line between two cells belongs to the one before it.
            var last = At(to, across) is { } end ? to!.Element(to.Name.Namespace + offset)?.Value.Trim() is "0" or null ? end - 1 : end : At(from, across);
            if (At(from, across) is not { } first || first < w.First || last > w.Last || At(from, along) is not { } start || start < edit.Value.At)
            {
                return;
            }
        }
        var before = At(from, along);
        Anchor(from);
        if (to is null)
        {
            return;
        }
        if ((string?)anchor.Attribute("editAs") == "oneCell" && to.Element(to.Name.Namespace + along) is { } edge && At(from, along) - before is { } by)
        {
            if (by != 0 && At(to, along) is { } old)
            {
                edge.Value = Math.Max(0, old + by).ToString(CultureInfo.InvariantCulture);
            }
            return;
        }
        Anchor(to);
    }

    /// <summary>A corner of a picture or chart moves with the cell under it.</summary>
    private void Anchor(XElement corner)
    {
        var (name, offset) = edit!.Value.Rows ? ("row", "rowOff") : ("col", "colOff");
        if (corner.Element(corner.Name.Namespace + name) is not { } e || !int.TryParse(e.Value, out var i))
        {
            return;
        }
        var now = edit.Value.Index(i);
        if (now == i)
        {
            return;
        }
        _changed = true;
        e.Value = edit.Value.Nearest(i).ToString(CultureInfo.InvariantCulture);
        if (now is null && corner.Element(corner.Name.Namespace + offset) is { } o)
        {
            o.Value = "0";
        }
    }

    // ---- The other parts of the file ----

    /// <summary>The parts of the package after the change; null when none is concerned.</summary>
    public OoxmlPackage? Map(OoxmlPackage package)
    {
        OoxmlPackage? result = null;
        void Set(string part, XElement xml)
        {
            result ??= package.Clone();
            result.Set(part, xml);
        }
        foreach (var sheet in book.Sheets)
        {
            if (sheet.Part is null || !package.Has(sheet.Part))
            {
                continue;
            }
            var here = edit?.Sheet == sheet;
            foreach (var rel in package.Rels(sheet.Part))
            {
                if (rel.External || !package.Has(rel.Target))
                {
                    continue;
                }
                switch (rel.Kind)
                {
                    case "drawing":
                        Drawing(rel.Target, sheet, here);
                        break;
                    case "comments" or "threadedComment" when here:
                        Comments(rel.Target);
                        break;
                    case "vmlDrawing" when here:
                        Vml(rel.Target);
                        break;
                    case "pivotTable" when here:
                        Pivot(rel.Target);
                        break;
                }
            }
        }
        foreach (var part in package.PartNames.Where(p => p.Contains("pivotCacheDefinition", StringComparison.OrdinalIgnoreCase) && !p.EndsWith(".rels", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            PivotSource(part);
        }
        return result;

        void Drawing(string part, Sheet sheet, bool here)
        {
            if (package.Xml(part) is not { } xml)
            {
                return;
            }
            _changed = false;
            if (here)
            {
                foreach (var anchor in xml.Descendants().Where(e => e.Name.NamespaceName.EndsWith("spreadsheetDrawing", StringComparison.OrdinalIgnoreCase) && e.Name.LocalName is "twoCellAnchor" or "oneCellAnchor").ToList())
                {
                    Anchored(anchor);
                }
            }
            foreach (var link in xml.Descendants().Attributes("textlink").Where(a => a.Value.Length > 0).ToList())
            {
                // A cell without a sheet is one of the sheet the shape lies on.
                link.Value = Formula(link.Value, new Host(sheet, 0, 0), new Host(sheet, 0, 0));
            }
            if (_changed)
            {
                Set(part, xml);
            }
            foreach (var rel in package.Rels(part).Where(r => !r.External && r.Kind is "chart" or "chartEx" && package.Has(r.Target)))
            {
                if (package.Xml(rel.Target) is not { } chart)
                {
                    continue;
                }
                _changed = false;
                foreach (var f in chart.Descendants().Where(e => e.Name.LocalName == "f" && !e.HasElements).ToList())
                {
                    Text(f, default, default);
                }
                if (_changed)
                {
                    Set(rel.Target, chart);
                }
            }
        }

        void Comments(string part)
        {
            if (package.Xml(part) is not { } xml)
            {
                return;
            }
            _changed = false;
            foreach (var e in xml.Descendants().Where(x => x.Name.LocalName is "comment" or "threadedComment").ToList())
            {
                if ((string?)e.Attribute("ref") is { } r)
                {
                    if (Places(r) is { } now)
                    {
                        e.SetAttributeValue("ref", now);
                    }
                    else
                    {
                        e.Remove();
                    }
                }
            }
            if (_changed)
            {
                Set(part, xml);
            }
        }

        void Vml(string part)
        {
            // Old drawings are not always proper XML, so they are handled as text.
            var text = System.Text.Encoding.UTF8.GetString((result ?? package).Bytes(part)!);
            var rows = edit!.Value.Rows;
            var now = Regex.Replace(text, @"<v:shape\b.*?</v:shape>", shape =>
            {
                var s = shape.Value;
                var place = Regex.Match(s, rows ? @"<x:Row>\s*(\d{1,7})\s*</x:Row>" : @"<x:Column>\s*(\d{1,7})\s*</x:Column>");
                if (edit.Value.Within is { } w && !(Regex.Match(s, rows ? @"<x:Column>\s*(\d{1,7})\s*</x:Column>" : @"<x:Row>\s*(\d{1,7})\s*</x:Row>") is { Success: true } across && int.Parse(across.Groups[1].Value, CultureInfo.InvariantCulture) is var c && c >= w.First && c <= w.Last))
                {
                    return s;
                }
                if (place.Success)
                {
                    var i = int.Parse(place.Groups[1].Value, CultureInfo.InvariantCulture);
                    if (edit.Value.Index(i) is not { } moved)
                    {
                        return "";
                    }
                    s = s.Remove(place.Groups[1].Index, place.Groups[1].Length).Insert(place.Groups[1].Index, moved.ToString(CultureInfo.InvariantCulture));
                }
                return Regex.Replace(s, @"(<x:Anchor>)([^<]*)(</x:Anchor>)", m =>
                {
                    // Left column, offset, top row, offset, right column, offset, bottom row, offset.
                    var n = m.Groups[2].Value.Split(',').Select(x => int.TryParse(x.Trim(), out var v) ? v : 0).ToArray();
                    if (n.Length != 8)
                    {
                        return m.Value;
                    }
                    foreach (var k in rows ? new[] { 2, 6 } : new[] { 0, 4 })
                    {
                        n[k] = edit.Value.Nearest(n[k]);
                    }
                    return m.Groups[1].Value + string.Join(", ", n) + m.Groups[3].Value;
                });
            }, RegexOptions.Singleline);
            if (now != text)
            {
                result ??= package.Clone();
                result.Set(part, System.Text.Encoding.UTF8.GetBytes(now));
            }
        }

        void Pivot(string part)
        {
            if (package.Xml(part) is not { } xml || xml.Elements().FirstOrDefault(e => e.Name.LocalName == "location") is not { } place || (string?)place.Attribute("ref") is not { } r)
            {
                return;
            }
            _changed = false;
            if (Places(r) is { } now && _changed)
            {
                place.SetAttributeValue("ref", now);
                Set(part, xml);
            }
        }

        void PivotSource(string part)
        {
            if (package.Xml(part) is not { } xml || xml.Descendants().FirstOrDefault(e => e.Name.LocalName == "worksheetSource") is not { } source)
            {
                return;
            }
            if (tables is not null && (string?)source.Attribute("name") is { } table && tables(table) is { } instead)
            {
                source.SetAttributeValue("name", instead.Name);
                if (instead.Name is null)
                {
                    source.SetAttributeValue("ref", A1.Range(instead.Area));
                    source.SetAttributeValue("sheet", instead.Sheet.Name);
                }
                Set(part, xml);
                return;
            }
            if ((string?)source.Attribute("sheet") is not { } name || source.Attributes().Any(a => a.Name.LocalName == "id"))
            {
                return;
            }
            _changed = false;
            // Written as a formula it goes the same way as every other reference.
            var place = (string?)source.Attribute("ref") ?? "A1";
            var now = Formula(Printer.SheetPrefix(new SheetSpec(name)) + place, default, default);
            if (!_changed || !Parser.TryParse(now, FormulaSyntax.InFile, 0, 0, out var node) || node is not AreaNode { Sheet: { } spec } a || a.At(0, 0) is not { } area)
            {
                return;
            }
            source.SetAttributeValue("sheet", spec.Name);
            if (source.Attribute("ref") is not null)
            {
                source.SetAttributeValue("ref", A1.Range(area));
            }
            Set(part, xml);
        }
    }
}
