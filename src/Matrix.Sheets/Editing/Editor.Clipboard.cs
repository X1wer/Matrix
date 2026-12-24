// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text;
using System.Xml.Linq;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Editing;

/// <summary>Cells put on the clipboard, as they were at that moment.</summary>
public sealed class Clip
{
    internal Clip(Sheet sheet, Area area, bool cut)
    {
        Sheet = sheet;
        Xml = sheet.Xml;
        Area = area;
        IsCut = cut;
        var used = Eval.Trim(sheet, area);
        Filled = used;
        Hidden = cut || !area.IsWholeCols && area.Rows > 1 ? [.. sheet.Cells.Rows(used.Row1, used.Row2).Where(r => r.Data.Props.Hidden && sheet.IsFilteredRow(r.Row)).Select(r => r.Row)] : [];
        if (!cut && Hidden.Count == area.Rows)
        {
            // Nothing of it is to be seen; then it is wanted as it is, like a single hidden cell.
            Hidden.Clear();
        }
        foreach (var (r, c, cell) in sheet.Cells.In(used))
        {
            Cells[new CellPos(r - area.Row1, c - area.Col1)] = cell;
        }
        Values = sheet.Book.Calculator.ValuesIn(sheet, used).ToDictionary(v => new CellPos(v.Row - area.Row1, v.Col - area.Col1), v => v.Value);
        Merges = [.. sheet.Merges.Where(area.Contains).Select(m => m.Move(-area.Row1, -area.Col1))];
        Arrays = [.. sheet.Cells.In(used).Where(c => c.Cell.Formula is { Kind: FormulaKind.Array }).Select(c => c.Cell.Formula!)];
        Notes = [.. Editor.TakeNotes(sheet, area).Select(n => (new CellPos(n.At.Row - area.Row1, n.At.Col - area.Col1), n.Note, sheet.Notes.At(n.At.Row, n.At.Col)!))];
        Links = [.. sheet.Links.All.Where(l => area.Contains(l.Area)).Select(l => l with { Area = l.Area.Move(-area.Row1, -area.Col1) })];
    }

    /// <summary>
    /// The same cells for another workbook: the formats are written out in full, and formulas that refer to other sheets,
    /// names or tables, which mean nothing there, become their results.
    /// </summary>
    private Clip(Clip other, Workbook book)
    {
        Sheet = other.Sheet;
        Xml = other.Xml;
        Filled = other.Filled;
        Area = other.Area.IsWholeCols || other.Area.IsWholeRows ? other.Filled : other.Area;
        int down = Area.Row1 - other.Area.Row1, right = Area.Col1 - other.Area.Col1;
        Hidden = other.Hidden;
        var styles = new Dictionary<int, int>();
        foreach (var (p, cell) in other.Cells)
        {
            var at = new CellPos(p.Row - down, p.Col - right);
            var value = other.Values.GetValueOrDefault(p);
            if (!value.IsEmpty)
            {
                Values[at] = value;
            }
            if (!styles.TryGetValue(cell.Style, out var style))
            {
                styles[cell.Style] = style = cell.Style == 0 ? 0 : book.Styles.With(0, StyleChange.Of(Sheet.Book.Styles[cell.Style]));
            }
            var keep = cell.Formula is { Tree: { } tree, Kind: FormulaKind.Normal or FormulaKind.Dynamic } && !Rewriter.Any(tree, n => n is NameNode or TableNode or AreaNode { Sheet: not null });
            Cells[at] = new Cell(cell.Formula is null ? cell.Constant : keep ? CellValue.Empty : value, keep ? cell.Formula!.With(cell.Formula.Tree, null, false) : null, style,
                cell.Extra?.Rich is { } rich ? new CellExtra { Rich = rich } : null);
        }
        Merges = other.Merges;
        Arrays = [];
        Notes = [.. other.Notes.Select(n => (new CellPos(n.At.Row - down, n.At.Col - right), Editor.Plain(n.Note, n.Read), n.Read)).Where(n => n.Item1 is { Row: >= 0, Col: >= 0 })];
        // A place in the workbook it came from means nothing in this one.
        Links = [.. other.Links.Where(l => l.Address is not null).Select(l => l with { Area = l.Area.Move(-down, -right) }).Where(l => l.Area is { Row1: >= 0, Col1: >= 0 })];
    }

    /// <summary>The clip for pasting into this workbook, which may be another one than it was copied from.</summary>
    public Clip For(Workbook book) => book == Sheet.Book ? this : new Clip(this, book);

    public Sheet Sheet { get; }

    /// <summary>The rest of the sheet at that moment; the colouring rules and checks of the cells are in it.</summary>
    internal XElement Xml { get; }

    public Area Area { get; }

    public bool IsCut { get; }

    internal Area Filled { get; }

    internal HashSet<int> Hidden { get; }

    internal Dictionary<CellPos, Cell> Cells { get; } = [];

    internal Dictionary<CellPos, CellValue> Values { get; } = [];

    internal List<Area> Merges { get; }

    internal List<Formula> Arrays { get; }

    internal List<(CellPos At, CellNote Note, Note Read)> Notes { get; }

    internal List<Link> Links { get; }
}

public enum PasteWhat { All, Values, Formulas, Formats }

public sealed partial class Editor
{
    public Clip Copy(Sheet sheet, Area area) => new(sheet, area, false);

    public Clip Cut(Sheet sheet, Area area)
    {
        CheckCells(sheet, area);
        return new Clip(sheet, area, true);
    }

    /// <summary>The cells as other programs take them: columns divided by tabs, rows by line ends, as shown on the screen.</summary>
    public string CopyText(Sheet sheet, Area area)
    {
        var used = area.Intersect(sheet.UsedArea) is { } u ? area.IsWholeCols || area.IsWholeRows ? u : area : area;
        if (used.Count > 5_000_000)
        {
            throw new EditRefusedException("refused.tooMany");
        }
        var sb = new StringBuilder();
        var whole = sheet.IsAllFiltered(used);
        for (var r = used.Row1; r <= used.Row2; r++)
        {
            if (!whole && sheet.Cells.Props(r).Hidden && sheet.IsFilteredRow(r))
            {
                continue;
            }
            for (var c = used.Col1; c <= used.Col2; c++)
            {
                sb.Append(c > used.Col1 ? "\t" : "");
                var t = Shown(sheet, r, c);
                sb.Append(t.IndexOfAny(['\t', '\n', '\r', '"']) >= 0 && (t.IndexOfAny(['\t', '\n', '\r']) >= 0 || t[0] == '"') ? "\"" + t.Replace("\"", "\"\"") + "\"" : t);
            }
            sb.Append("\r\n");
        }
        return sb.ToString();
    }

    /// <summary>A cell's value in its format, as the user sees it when there is room enough.</summary>
    public string Shown(Sheet sheet, int row, int col) =>
        NumberFormat.For(Book.Styles[sheet.StyleAt(row, col)].Format).Format(sheet.ValueAt(row, col), Book.Culture, Book.Date1904).Text;

    /// <summary>Puts copied cells into the selection; a selection some times larger is filled with repetitions.</summary>
    /// <returns>The area that got new content.</returns>
    public Area Paste(Clip clip, Sheet sheet, Area selection, PasteWhat what = PasteWhat.All, bool transpose = false)
    {
        // The step takes the cells from where they are: what is not there (any more) cannot be recorded.
        using var note = Note(sheet, selection, () => IsStillThere(clip) ? new PasteStep(clip.Sheet.Name, clip.Area, clip.IsCut, what, transpose) : new SkippedStep("record.paste"));
        var source = clip.Area;
        if (source.IsWholeCols != (selection.IsWholeCols && !transpose) && source.IsWholeCols && selection.Row1 != 0 || source.IsWholeRows && selection.Col1 != 0)
        {
            throw new EditRefusedException("refused.pasteWhole");
        }
        // Rows hidden by a filter are left out of the copy, so the rest closes up.
        var rows = clip.Hidden.Count == 0 || clip.IsCut ? null : Enumerable.Range(source.Row1, source.Rows).Where(r => !clip.Hidden.Contains(r)).Select(r => r - source.Row1).ToList();
        int height = rows?.Count ?? source.Rows, width = source.Cols;
        (int down, int across) = transpose ? (width, height) : (height, width);
        int times = !clip.IsCut && selection.Rows % down == 0 && selection.Rows > down ? selection.Rows / down : 1, beside = !clip.IsCut && selection.Cols % across == 0 && selection.Cols > across ? selection.Cols / across : 1;
        if (selection.Row1 + (long)down * times > A1.MaxRows || selection.Col1 + (long)across * beside > A1.MaxCols)
        {
            throw new EditRefusedException("refused.pasteEdge");
        }
        var target = new Area(selection.Row1, selection.Col1, selection.Row1 + down * times - 1, selection.Col1 + across * beside - 1);
        if (Math.Min(target.Count, (long)clip.Filled.Count * times * beside) > 3_000_000)
        {
            throw new EditRefusedException("refused.tooMany");
        }
        CheckCells(sheet, target, what != PasteWhat.Formats);
        if (sheet.Merges.Any(m => m.Overlaps(target) && !target.Contains(m)))
        {
            throw new EditRefusedException("refused.mergeOverlap");
        }
        if (clip.IsCut)
        {
            Move(clip, sheet, target);
            return target;
        }
        Do("undo.paste", sheet, target, () =>
        {
            if (what != PasteWhat.Formats)
            {
                GrowFor(sheet, target);
            }
            if (what == PasteWhat.All && sheet.Merges.Any(target.Contains))
            {
                Book.SetMerges(sheet, [.. sheet.Merges.Where(m => !target.Contains(m))]);
            }
            var filledRows = rows is null ? Enumerable.Range(0, Math.Min(height, clip.Filled.Rows)).ToList() : rows.Where(r => r < clip.Filled.Rows).ToList();
            var columns = Math.Min(width, clip.Filled.Cols);
            for (var t = 0; t < times; t++)
            {
                for (var b = 0; b < beside; b++)
                {
                    int top = target.Row1 + t * down, left = target.Col1 + b * across;
                    // What is in the way beyond the copied content (empty cells of the copy) goes, too.
                    if (what != PasteWhat.Formats)
                    {
                        foreach (var (r, c, old) in sheet.Cells.In(new Area(top, left, top + down - 1, left + across - 1)).ToList())
                        {
                            Book.Put(sheet, r, c, what == PasteWhat.All ? null : new Cell(CellValue.Empty, null, old.Style));
                        }
                    }
                    for (var i = 0; i < filledRows.Count; i++)
                    {
                        for (var c = 0; c < columns; c++)
                        {
                            var from = new CellPos(filledRows[i], c);
                            var (row, col) = transpose ? (top + c, left + i) : (top + i, left + c);
                            PasteOne(clip, from, sheet, row, col, what, transpose);
                        }
                    }
                    if (what == PasteWhat.All && rows is null)
                    {
                        PasteArrays(clip, sheet, top - source.Row1, left - source.Col1, transpose);
                    }
                }
            }
            if (what == PasteWhat.All && clip.Merges.Count > 0 && rows is null)
            {
                var more = sheet.Merges.ToList();
                for (var t = 0; t < times; t++)
                {
                    for (var b = 0; b < beside; b++)
                    {
                        more.AddRange(clip.Merges.Select(m => (transpose ? new Area(m.Col1, m.Row1, m.Col2, m.Row2) : m).Move(target.Row1 + t * down, target.Col1 + b * across)).Where(m => !IsInTable(sheet, m)));
                    }
                }
                Book.SetMerges(sheet, more);
            }
            if (what == PasteWhat.All)
            {
                PasteNotes(clip, sheet, target, at =>
                {
                    var row = rows is null ? at.Row : rows.IndexOf(at.Row);
                    return row < 0 ? [] : Enumerable.Range(0, times).SelectMany(t => Enumerable.Range(0, beside).Select(b => new CellPos(target.Row1 + t * down + (transpose ? at.Col : row), target.Col1 + b * across + (transpose ? row : at.Col))));
                });
            }
            if (what is PasteWhat.All or PasteWhat.Formats)
            {
                PasteRules(clip, sheet, target, down, across, rows, transpose, what == PasteWhat.All);
            }
            if (what == PasteWhat.All && source.IsWholeCols && !transpose)
            {
                for (var c = 0; c < width; c++)
                {
                    var from = clip.Sheet.ColumnAt(source.Col1 + c);
                    Book.PutColumns(sheet, target.Col1 + c, target.Col1 + c, x => (from ?? new ColSpan(0, 0)) with { First = x.First, Last = x.Last });
                }
            }
            else if (what == PasteWhat.All && source.IsWholeRows && !transpose && rows is null)
            {
                for (var r = 0; r < height; r++)
                {
                    Book.PutRow(sheet, target.Row1 + r, clip.Sheet.Cells.Props(source.Row1 + r) with { Attributes = null });
                }
            }
        });
        return target;
    }

    /// <summary>Notes and links come along with whole cells and take the place of those that were there.</summary>
    private void PasteNotes(Clip clip, Sheet sheet, Area target, Func<CellPos, IEnumerable<CellPos>> places)
    {
        DropNotes(sheet, target.Contains);
        DropLinks(sheet, [target]);
        PutNotes(sheet, [.. clip.Notes.SelectMany(n => places(n.At).Select(p => (p, n.Note)))]);
        PutLinks(sheet, [.. clip.Links.SelectMany(l => places(l.Area.TopLeft).Select(p => l with { Area = l.Area.IsSingle || clip.Hidden.Count > 0 ? Area.Of(p.Row, p.Col) : new Area(p.Row, p.Col, p.Row + l.Area.Rows - 1, p.Col + l.Area.Cols - 1) }))
            .Where(l => target.Contains(l.Area))]);
    }

    private void PasteOne(Clip clip, CellPos from, Sheet sheet, int row, int col, PasteWhat what, bool transpose)
    {
        var cell = clip.Cells.GetValueOrDefault(from);
        var here = sheet.StyleAt(row, col);
        if (what == PasteWhat.Formats)
        {
            var style = cell?.Style ?? 0;
            if (style != here)
            {
                Book.Put(sheet, row, col, sheet.Cells.Get(row, col)?.WithStyle(style) ?? new Cell(CellValue.Empty, null, style));
            }
            return;
        }
        var value = clip.Values.GetValueOrDefault(from);
        if (what == PasteWhat.Values)
        {
            Book.Put(sheet, row, col, new Cell(value, null, here));
            return;
        }
        if (cell is null)
        {
            // A cell showing a part of an array result; the array itself is pasted whole when it can be.
            if (!value.IsEmpty && what == PasteWhat.Formulas)
            {
                Book.Put(sheet, row, col, new Cell(value, null, here));
            }
            return;
        }
        var look = what == PasteWhat.All ? cell.Style : here;
        if (cell.Formula is not { Tree: { } tree } f)
        {
            Book.Put(sheet, row, col, new Cell(cell.Formula is null ? cell.Constant : value, null, look, what == PasteWhat.All ? cell.Extra : null));
            return;
        }
        if (f.Kind is FormulaKind.Array or FormulaKind.DataTable && f.ArrayArea is not { IsSingle: true })
        {
            Book.Put(sheet, row, col, new Cell(value, null, look));
            return;
        }
        if (transpose)
        {
            tree = TurnOver(tree);
        }
        Book.Put(sheet, row, col, new Cell(CellValue.Empty, f.With(tree, f.Kind == FormulaKind.Array ? Area.Of(row, col) : null, false), look, what == PasteWhat.All ? cell.Extra : null));
    }

    /// <summary>Turned over, a reference to the row beside becomes one to the column above.</summary>
    private static Node TurnOver(Node tree)
    {
        return Rewriter.Rewrite(tree, n => n is AreaNode { Shape: AreaShape.Cell or AreaShape.Range } a && (!a.Row1.Abs || !a.Col1.Abs)
            ? a with { Row1 = a.Row1.Abs ? a.Row1 : Turn(a.Col1, a.Row1), Col1 = a.Col1.Abs ? a.Col1 : Turn(a.Row1, a.Col1), Row2 = a.Row2.Abs ? a.Row2 : Turn(a.Col2, a.Row2), Col2 = a.Col2.Abs ? a.Col2 : Turn(a.Row2, a.Col2) } : n);

        static Coord Turn(Coord other, Coord own) => other.Abs ? own : new Coord(other.Value, false);
    }

    /// <summary>Array formulas copied whole stay array formulas.</summary>
    private void PasteArrays(Clip clip, Sheet sheet, int down, int right, bool transpose)
    {
        if (transpose)
        {
            return;
        }
        foreach (var f in clip.Arrays)
        {
            if (f.Tree is null || f.ArrayArea is not { } a || !clip.Area.Contains(a) || a.IsSingle)
            {
                continue;
            }
            var to = a.Move(down, right);
            for (var r = to.Row1; r <= to.Row2; r++)
            {
                for (var c = to.Col1; c <= to.Col2; c++)
                {
                    var style = sheet.StyleAt(r, c);
                    Book.Put(sheet, r, c, r == to.Row1 && c == to.Col1 ? new Cell(CellValue.Empty, f.With(f.Tree, to, false), style) : new Cell(CellValue.Empty, null, style));
                }
            }
        }
    }

    /// <summary>The cells a clip was made of are in this workbook, just as they were then.</summary>
    private bool IsStillThere(Clip clip)
    {
        if (clip.Sheet.Book != Book || !Book.Sheets.Contains(clip.Sheet))
        {
            return false;
        }
        var now = clip.Sheet.Cells.In(clip.Filled).ToList();
        return now.Count == clip.Cells.Count && now.TrueForAll(c => clip.Cells.TryGetValue(new CellPos(c.Row - clip.Area.Row1, c.Col - clip.Area.Col1), out var then) && ReferenceEquals(then, c.Cell));
    }

    /// <summary>Cut cells move: they keep what they refer to, and whatever referred to them follows.</summary>
    private void Move(Clip clip, Sheet sheet, Area target)
    {
        var source = clip.Area;
        var from = clip.Sheet;
        if (from == sheet && source.TopLeft == target.TopLeft)
        {
            return;
        }
        if (source.IsWholeCols || source.IsWholeRows)
        {
            source = clip.Filled;
            target = new Area(target.Row1, target.Col1, target.Row1 + source.Rows - 1, target.Col1 + source.Cols - 1);
        }
        if (Book.Tables.Any(t => t.Sheet == from && t.HeaderRows > 0 && source.Overlaps(t.Area with { Row2 = t.Area.Row1 }) || t.Sheet == sheet && t.HeaderRows > 0 && target.Overlaps(t.Area with { Row2 = t.Area.Row1 })))
        {
            throw new EditRefusedException("refused.moveTable");
        }
        CheckCells(from, source);
        CheckReadable(from, from.Name);
        int down = target.Row1 - source.Row1, right = target.Col1 - source.Col1;
        (Sheet, Area)? Map(Sheet s, Area a) => s == from && source.Contains(a) ? (sheet, a.Move(down, right)) : s == sheet && target.Contains(a) && !(s == from && source.Overlaps(a)) ? null : (s, a);
        Do("undo.move", sheet, target, () =>
        {
            var moved = new List<(int Row, int Col, Cell Cell)>();
            foreach (var (r, c, cell) in from.Cells.In(source).ToList())
            {
                int row = r + down, col = c + right;
                moved.Add((row, col, cell.Formula is not { } f ? cell
                    : new Cell(cell.Constant, f.With(f.Tree is null ? null : Rewriter.Follow(f.Tree, Book, new Host(from, r, c), new Host(sheet, row, col), Map), f.ArrayArea?.Move(down, right), false), cell.Style, cell.Extra)));
            }
            // Every other formula: those pointing into the moved cells follow them.
            foreach (var s in Book.Sheets.Where(x => x.IsWorksheet))
            {
                foreach (var (r, c, cell) in s.Cells.In(Area.Whole).Where(x => x.Cell.Formula?.Tree is not null).ToList())
                {
                    if (s == from && source.Contains(r, c) || s == sheet && target.Contains(r, c))
                    {
                        continue;
                    }
                    var tree = Rewriter.Follow(cell.Formula!.Tree!, Book, new Host(s, r, c), new Host(s, r, c), Map);
                    if (!ReferenceEquals(tree, cell.Formula.Tree))
                    {
                        Book.Put(s, r, c, new Cell(cell.Constant, cell.Formula.With(tree, cell.Formula.ArrayArea, true), cell.Style, cell.Extra));
                    }
                }
            }
            var names = Book.Names.Select(n => n.Tree is null ? n : n.WithTree(Rewriter.Follow(n.Tree, Book, new Host(n.Scope, 0, 0), new Host(n.Scope, 0, 0), Map))).ToList();
            if (!names.SequenceEqual(Book.Names, ReferenceEqualityComparer.Instance))
            {
                Book.SetNames(names);
            }
            var merges = from.Merges.Where(source.Contains).ToList();
            foreach (var (r, c, _) in from.Cells.In(source).ToList())
            {
                Book.Put(from, r, c, null);
            }
            foreach (var (r, c, _) in sheet.Cells.In(target).ToList())
            {
                Book.Put(sheet, r, c, null);
            }
            foreach (var (r, c, cell) in moved)
            {
                Book.Put(sheet, r, c, cell);
            }
            if (merges.Count > 0 || sheet.Merges.Any(target.Contains))
            {
                Book.SetMerges(from, [.. from.Merges.Where(m => !source.Contains(m))]);
                Book.SetMerges(sheet, [.. sheet.Merges.Where(m => !target.Contains(m)), .. merges.Select(m => m.Move(down, right)).Where(m => !IsInTable(sheet, m))]);
            }
            MoveRules(from, source, sheet, target, Map);
            MoveSources(from, source, sheet, target, Map);
            if (from == sheet)
            {
                DropNotes(sheet, p => target.Contains(p) && !source.Contains(p));
                DropLinks(sheet, [.. RuleEdit.Without(target, source)]);
                MoveNotes(sheet, p => source.Contains(p) ? new CellPos(p.Row + down, p.Col + right) : p);
            }
            else
            {
                var notes = TakeNotes(from, source);
                var links = from.Links.All.Where(l => source.Contains(l.Area)).ToList();
                DropNotes(sheet, target.Contains);
                DropLinks(sheet, [target]);
                DropNotes(from, source.Contains);
                DropLinks(from, [source]);
                PutNotes(sheet, [.. notes.Select(n => (new CellPos(n.At.Row + down, n.At.Col + right), n.Note))]);
                PutLinks(sheet, [.. links.Select(l => l with { Area = l.Area.Move(down, right) })]);
            }
            // Links that led to the moved cells still do.
            foreach (var s in Book.Sheets.Where(s => s.Links.All.Any(l => l is { Address: null, Place: not null })).ToList())
            {
                var links = new XElement(s.Element("hyperlinks")!);
                var changed = false;
                foreach (var e in links.Elements().Where(e => e.Attribute(Sheet.RelNs + "id") is null && e.Attribute("location") is not null))
                {
                    if (Parser.TryParse((string)e.Attribute("location")!, FormulaSyntax.InFile, 0, 0, out var tree) && tree is AreaNode && Rewriter.Follow(tree, Book, default, default, Map) is var now && !ReferenceEquals(now, tree))
                    {
                        e.SetAttributeValue("location", Printer.Print(now, FormulaSyntax.InFile, 0, 0));
                        changed = true;
                    }
                }
                if (changed)
                {
                    Book.SetXml(s, "hyperlinks", links);
                }
            }
        });
    }

    /// <summary>A table has no merged cells: a file with some would count as damaged.</summary>
    private bool IsInTable(Sheet sheet, Area area) => Book.Tables.Any(t => t.Sheet == sheet && t.Area.Overlaps(area));

    /// <summary>What else gets its values from the moved cells: charts, sparklines, pivot tables, and the formulas tables keep for new rows.</summary>
    private void MoveSources(Sheet from, Area source, Sheet sheet, Area target, Func<Sheet, Area, (Sheet, Area)?> map)
    {
        Node Now(Node tree, Host a, Host b) => Rewriter.Follow(tree, Book, a, b, map);
        if (Book.Package is { } package && new XmlReferences(Book, null, Now).Map(package) is { } changed)
        {
            Book.SetPackage(changed);
        }
        // The formula of a column is counted from its first row: only what is fixed means the same in every row.
        RewriteTables((tree, host) => Rewriter.Rewrite(tree, n => n is AreaNode a && (a is { Row1.Abs: true, Col1.Abs: true, Row2.Abs: true, Col2.Abs: true } || Book.Tables.Any(t => t.Sheet == host.Sheet && t.TotalsRows > 0 && t.Area.Row2 == host.Row && t.Area.Contains(host.Row, host.Col)))
            ? Now(n, host, host) : n));
        foreach (var s in Book.Sheets.Where(s => s.Xml.Descendants().Any(e => e.Name.LocalName == "sparkline")).ToList())
        {
            var xml = new XElement(s.Xml);
            var moved = false;
            foreach (var spark in xml.Descendants().Where(e => e.Name.LocalName == "sparkline").ToList())
            {
                if (spark.Elements().FirstOrDefault(e => e.Name.LocalName == "f") is { } f && Parser.TryParse(f.Value, FormulaSyntax.InFile, 0, 0, out var tree) && Now(tree!, new Host(s, 0, 0), new Host(s, 0, 0)) is var now && !ReferenceEquals(now, tree))
                {
                    f.Value = Printer.Print(now, FormulaSyntax.InFile, 0, 0);
                    moved = true;
                }
                // The small picture itself goes along on its own sheet, and gives way to what comes in its place.
                if (spark.Elements().FirstOrDefault(e => e.Name.LocalName == "sqref") is not { } place || !A1.TryRange(place.Value, out var at))
                {
                    continue;
                }
                if (s == from && s == sheet && source.Contains(at))
                {
                    place.Value = A1.Range(at.Move(target.Row1 - source.Row1, target.Col1 - source.Col1));
                    moved = true;
                }
                else if (s == sheet && target.Contains(at))
                {
                    spark.Remove();
                    moved = true;
                }
            }
            if (moved)
            {
                foreach (var name in (string[])["sparklines", "sparklineGroup", "sparklineGroups", "ext", "extLst"])
                {
                    xml.Descendants().Where(e => e.Name.LocalName == name && (!e.HasElements || name == "sparklineGroup" && !e.Elements().Any(x => x.Name.LocalName == "sparklines"))).ToList().ForEach(e => e.Remove());
                }
                Book.SetXml(s, xml);
            }
        }
    }

    /// <summary>Puts in text from another program: each line a row, tabs between the columns.</summary>
    public Area PasteText(Sheet sheet, CellPos at, string text)
    {
        var rows = Files.Csv.Split(text, '\t');
        if (rows.Count == 0)
        {
            return Area.Of(at.Row, at.Col);
        }
        var target = new Area(at.Row, at.Col, at.Row + rows.Count - 1, at.Col + Math.Max(1, rows.Max(r => r.Count)) - 1);
        if (target.Row2 >= A1.MaxRows || target.Col2 >= A1.MaxCols)
        {
            throw new EditRefusedException("refused.pasteEdge");
        }
        CheckCells(sheet, target);
        Do("undo.paste", sheet, target, () =>
        {
            GrowFor(sheet, target);
            for (var r = 0; r < rows.Count; r++)
            {
                for (var c = 0; c < rows[r].Count; c++)
                {
                    // Pasted text is never taken for a formula: it may come from anywhere.
                    var cell = Read(sheet, at.Row + r, at.Col + c, rows[r][c], false);
                    Book.Put(sheet, at.Row + r, at.Col + c, cell);
                    Refit(sheet, at.Row + r, cell);
                }
            }
        });
        return target;
    }
}
