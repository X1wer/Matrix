// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Editing;

public sealed partial class Editor
{
    public void InsertRows(Sheet sheet, int at, int count)
    {
        using var note = Note(sheet, RowsOf(at, at + count - 1), () => new InsertLinesStep(true, true));
        Restructure(new StructureEdit(sheet, true, at, count), "undo.insertRows");
    }

    public void DeleteRows(Sheet sheet, int at, int count)
    {
        using var note = Note(sheet, RowsOf(at, at + count - 1), () => new InsertLinesStep(true, false));
        Restructure(Deleting(sheet, at, count), "undo.deleteRows");
    }

    /// <summary>What deleting rows takes out: those a filter hides stay.</summary>
    internal static StructureEdit Deleting(Sheet sheet, int at, int count) =>
        WithoutFiltered(sheet, [RowsOf(at, at + count - 1)]) is var shown && shown.Count == 1 && shown[0].Rows == count ? new StructureEdit(sheet, true, at, -count) : OnlyThese(sheet, shown);

    /// <summary>Takes out rows that are not next to each other.</summary>
    private static StructureEdit OnlyThese(Sheet sheet, IReadOnlyList<Area> areas)
    {
        var rows = areas.SelectMany(a => Enumerable.Range(a.Row1, a.Rows)).ToList();
        return new StructureEdit(sheet, true, rows[0], -rows.Count) { Each = rows };
    }

    /// <summary>
    /// The rows a filter hides are not meant by what is done to the rows around them: whoever clears or deletes what is to be
    /// seen must not lose what is not. When nothing of an area is to be seen, it is meant as it is.
    /// </summary>
    internal static IReadOnlyList<Area> WithoutFiltered(Sheet sheet, IReadOnlyList<Area> areas)
    {
        var filters = sheet.Filters.Where(f => f.Filter.Elements().Any(e => e.Name.LocalName == "filterColumn")).Select(f => (First: f.Area.Row1 + 1, Last: f.Area.Row2)).OrderBy(f => f.First).ToList();
        if (filters.Count == 0)
        {
            return areas;
        }
        var parts = new List<Area>();
        foreach (var a in areas)
        {
            var hidden = filters.SelectMany(f => sheet.Cells.Rows(Math.Max(f.First, a.Row1), Math.Min(f.Last, a.Row2)).Where(r => r.Data.Props.Hidden).Select(r => r.Row)).Distinct().Order().ToList();
            if (hidden.Count == 0 || hidden.Count == a.Rows)
            {
                parts.Add(a);
                continue;
            }
            var from = a.Row1;
            foreach (var r in hidden.Append(a.Row2 + 1))
            {
                if (r > from)
                {
                    parts.Add(a with { Row1 = from, Row2 = r - 1 });
                }
                from = r + 1;
            }
        }
        return parts;
    }

    public void InsertCols(Sheet sheet, int at, int count)
    {
        using var note = Note(sheet, ColsOf(at, at + count - 1), () => new InsertLinesStep(false, true));
        Restructure(new StructureEdit(sheet, false, at, count), "undo.insertCols");
    }

    public void DeleteCols(Sheet sheet, int at, int count)
    {
        using var note = Note(sheet, ColsOf(at, at + count - 1), () => new InsertLinesStep(false, false));
        Restructure(new StructureEdit(sheet, false, at, -count), "undo.deleteCols");
    }

    /// <summary>Puts an empty row in before each of the rows named, or takes those rows out, all at once.</summary>
    public void EditRows(Sheet sheet, IReadOnlyList<int> rows, bool insert)
    {
        using var note = Note(sheet, [.. Span.Of(rows).Select(s => RowsOf(s.First, s.Last))], () => new InsertLinesStep(true, insert));
        Restructure(new StructureEdit(sheet, true, rows[0], insert ? rows.Count : -rows.Count) { Each = rows }, insert ? "undo.insertRows" : "undo.deleteRows");
    }

    /// <summary>Puts empty cells in the place of an area; what was there, and everything behind it, moves down or to the right.</summary>
    public void InsertCells(Sheet sheet, Area area, bool down) => ShiftCells(sheet, area, down, true);

    /// <summary>Takes cells out; what is below them moves up, or what is beside them to the left.</summary>
    public void DeleteCells(Sheet sheet, Area area, bool up) => ShiftCells(sheet, area, up, false);

    private void ShiftCells(Sheet sheet, Area area, bool rows, bool insert)
    {
        using var note = Note(sheet, area, () => new InsertCellsStep(insert, rows));
        // Whole rows can only go down and up, whole columns only sideways.
        rows = area.IsWholeRows || !area.IsWholeCols && rows;
        var whole = area.IsWholeRows || area.IsWholeCols;
        var edit = new StructureEdit(sheet, rows, rows ? area.Row1 : area.Col1, (insert ? 1 : -1) * (rows ? area.Rows : area.Cols)) { Within = whole ? null : rows ? (area.Col1, area.Col2) : (area.Row1, area.Row2) };
        if (!whole)
        {
            CheckTorn(edit);
        }
        if (rows && !insert && WithoutFiltered(sheet, [area]) is var shown && (shown.Count > 1 || shown[0] != area))
        {
            if (!whole)
            {
                throw new EditRefusedException("refused.cellsFilter");
            }
            edit = OnlyThese(sheet, shown);
        }
        Restructure(edit, (whole, insert, rows) switch
        {
            (true, true, true) => "undo.insertRows",
            (true, true, false) => "undo.insertCols",
            (true, false, true) => "undo.deleteRows",
            (true, false, false) => "undo.deleteCols",
            (_, true, _) => "undo.insertCells",
            _ => "undo.deleteCells",
        });
    }

    /// <summary>When only some cells move, nothing that belongs together may be torn by it.</summary>
    private void CheckTorn(StructureEdit edit)
    {
        var sheet = edit.Sheet;
        if (sheet.Merges.Where(edit.Tears).Take(1).ToList() is [var merge])
        {
            throw new EditRefusedException("refused.cellsMerge", A1.Range(merge));
        }
        if (Book.Tables.FirstOrDefault(t => t.Sheet == sheet && edit.Tears(t.Area)) is { } table)
        {
            throw new EditRefusedException("refused.cellsTable", table.Name);
        }
        if (sheet.FilterArea is { } list && edit.Tears(list))
        {
            throw new EditRefusedException("refused.cellsFilter");
        }
    }

    /// <summary>The table whose rows are put in or taken out by moving only its own cells.</summary>
    private TableInfo? GrownBy(StructureEdit edit) =>
        edit is not { Rows: true, Within: { } w } ? null : Book.Tables.FirstOrDefault(t => t.Sheet == edit.Sheet && t.Area.Col1 == w.First && t.Area.Col2 == w.Last && edit.At > t.Area.Row1 && edit.At <= t.DataArea.Row2 + 1);

    /// <summary>
    /// A filter hides whole rows. When cells go to other rows, but the rows themselves stay, wrong ones would be hidden;
    /// only for the table that grows or shrinks this is put right (<see cref="MoveHidden"/>).
    /// </summary>
    private void CheckFilters(StructureEdit edit)
    {
        if (edit is { Rows: true, Within: not null } && GrownBy(edit) is var own
            && edit.Sheet.Filters.Any(f => (f.Table is null || f.Table.Part != own?.Part) && f.Area.Overlaps(edit.Reach) && f.Filter.Elements().Any(e => e.Name.LocalName == "filterColumn")))
        {
            throw new EditRefusedException("refused.cellsFilter");
        }
    }

    [GeneratedRegex(@"\$?\b[A-Za-z]{1,3}\$?\d{1,7}\b|\$?\b[A-Za-z]{1,3}:\$?[A-Za-z]{1,3}\b|\b\d+:\$?\d+\b|\[")]
    private static partial Regex Cellish();

    /// <summary>
    /// A formula this program cannot read stays as it is, so what it refers to must not move away from under it: it would go
    /// on working, with other cells.
    /// </summary>
    /// <param name="sheet">Its formulas may mean cells of their own sheet; null when only a name is concerned.</param>
    /// <param name="name">The formulas of other sheets mean it by this name.</param>
    private void CheckReadable(Sheet? sheet, string name)
    {
        foreach (var s in Book.Sheets.Where(s => s.IsWorksheet))
        {
            foreach (var (row, col, cell) in s.Cells.In(Area.Whole))
            {
                WorkGuard.Tick();
                if (cell.Formula is { Tree: null, Kind: not FormulaKind.DataTable } f && f.FileText(row, col) is var text
                    && (s == sheet && (text.Length == 0 || Cellish().IsMatch(text)) || text.Contains(name, StringComparison.OrdinalIgnoreCase)))
                {
                    throw new EditRefusedException("refused.unreadable", (s == sheet ? "" : s.Name + "!") + A1.Cell(row, col));
                }
            }
        }
    }

    /// <summary>Puts rows or columns in or out, and carries every reference to the moved cells along.</summary>
    private void Restructure(StructureEdit edit, string name)
    {
        var sheet = edit.Sheet;
        if (!sheet.IsWorksheet)
        {
            throw new EditRefusedException("refused.notWorksheet");
        }
        CheckLines(edit);
        if (edit.Count == 0)
        {
            return;
        }
        CheckFilters(edit);
        // What is at the end of the sheet would fall off.
        var end = edit.Rows ? edit.Reach with { Row1 = Math.Max(edit.At, A1.MaxRows - edit.Count) } : edit.Reach with { Col1 = Math.Max(edit.At, A1.MaxCols - edit.Count) };
        if (edit.Count > 0 && (edit.Rows ? edit.At + edit.Count > A1.MaxRows : edit.At + edit.Count > A1.MaxCols) || edit.Count > 0 && (sheet.Cells.In(end).Any() || sheet.Merges.Any(m => m.Overlaps(end))))
        {
            throw new EditRefusedException("refused.full");
        }
        foreach (var f in ArraysIn(sheet, Area.Whole))
        {
            if (f.ArrayArea is not { } a)
            {
                continue;
            }
            // A "what if" table has to stay in one piece with its values and the formulas above them.
            if (edit.CutsInto(f.Kind == FormulaKind.DataTable ? DataTables.Whole(a) : a))
            {
                throw new EditRefusedException(f.Kind == FormulaKind.DataTable ? "refused.dataTable" : "refused.array", A1.Range(a));
            }
        }
        if (sheet.Cells.In(Area.Whole).Select(c => c.Cell.Formula).FirstOrDefault(f => f is { Kind: FormulaKind.DataTable, Tree: null, ArrayArea: { } a } && (edit.CutsInto(a) || edit.Map(a) != a)) is { } unread)
        {
            throw new EditRefusedException("refused.dataTable", A1.Range(unread.ArrayArea!.Value));
        }
        foreach (var p in PivotAreas(sheet))
        {
            if (edit.CutsInto(p) || edit.Swallows(p))
            {
                throw new EditRefusedException("refused.pivot", A1.Range(p));
            }
        }
        CheckReadable(sheet, sheet.Name);
        var tables = Book.Tables.Where(t => t.Sheet == sheet).ToList();
        foreach (var t in tables.Where(t => !edit.Swallows(t.Area) && edit.Rows && edit.Count < 0))
        {
            if (t.HeaderRows > 0 && edit.Swallows(Area.Of(t.Area.Row1, t.Area.Col1)) || edit.Swallows(t.DataArea) || t.TotalsRows > 0 && edit.Swallows(Area.Of(t.Area.Row2, t.Area.Col1)))
            {
                throw new EditRefusedException("refused.tableRows", t.Name);
            }
        }
        if (tables.Exists(t => !edit.Rows && edit.CutsInto(t.Area) && t.IsQuery))
        {
            throw new EditRefusedException("refused.tableQuery", "");
        }
        Do(name, sheet, edit.Within is null || name is "undo.insertCells" or "undo.deleteCells" ? edit.Span : edit.Rows ? edit.Span with { Col1 = 0, Col2 = A1.MaxCols - 1 } : edit.Span with { Row1 = 0, Row2 = A1.MaxRows - 1 }, () =>
        {
            // How large everything is that lies there: before anything moves.
            _shifted.Add(sheet);
            Book.SizesChanging?.Invoke(sheet);
            (Sheet, Area)? Map(Sheet s, Area a) => s == sheet ? edit.Map(a) is { } now ? (s, now) : null : (s, a);
            var columns = ColumnsAfter(edit, tables);
            // Several sheets that change together: what means cells of all of them follows when the last one has changed.
            if (_isOnEach)
            {
                _shifts.Add((edit.Rows, edit.At, edit.Count, edit.Within, edit.Each is null));
            }
            var spans = _spans;
            Node Now(Node node, Host from, Host to) => Rewriter.Follow(columns(node, from), Book, from, to, Map, spans is null ? null : span => spans(span) ? sheet : null);

            // The formulas first, while everything still stands in its old place; they are put in after the move.
            var formulas = new List<(Sheet Sheet, int Row, int Col, Cell Cell)>();
            foreach (var s in Book.Sheets.Where(s => s.IsWorksheet))
            {
                foreach (var (r, c, cell) in s.Cells.In(Area.Whole))
                {
                    WorkGuard.Tick();
                    if (cell.Formula is not { } f)
                    {
                        continue;
                    }
                    var to = s == sheet ? edit.Map(new CellPos(r, c)) : new CellPos(r, c);
                    if (to is not { } p)
                    {
                        continue;
                    }
                    var tree = f.Tree is null ? null : Now(f.Tree, new Host(s, r, c), new Host(s, p.Row, p.Col));
                    var area = s == sheet && f.ArrayArea is { } a ? edit.Map(a) : f.ArrayArea;
                    var moved = p.Row != r || p.Col != c;
                    if (!ReferenceEquals(tree, f.Tree) || area != f.ArrayArea || moved && f.Tree is not null)
                    {
                        formulas.Add((s, p.Row, p.Col, new Cell(cell.Constant, f.With(tree, area, !moved), cell.Style, cell.Extra)));
                    }
                }
            }
            var names = Book.Names.Select(n => n.Tree is null ? n : n.WithTree(Now(n.Tree, new Host(n.Scope, 0, 0), new Host(n.Scope, 0, 0)))).ToList();
            var xml = new XmlReferences(Book, edit, Now);
            foreach (var s in Book.Sheets)
            {
                var now = xml.Map(s);
                if (!ReferenceEquals(now, s.Xml))
                {
                    Book.SetXml(s, now);
                }
            }
            if (Book.Package is { } package && xml.Map(package) is { } changed)
            {
                Book.SetPackage(changed);
            }
            if (!names.SequenceEqual(Book.Names, ReferenceEqualityComparer.Instance))
            {
                Book.SetNames(names);
            }
            RewriteTables((node, host) => Now(node, host, host));
            var newHeaders = MoveTables(edit, [.. Book.Tables.Where(t => t.Sheet == sheet)]);

            if (edit.Each is not null)
            {
                Book.ShiftEach(edit);
            }
            else if (edit.Within is { } within)
            {
                Book.ShiftCells(sheet, edit.Rows, within, edit.At, edit.Count);
            }
            else
            {
                Book.Shift(sheet, edit.Rows, edit.At, edit.Count);
            }
            foreach (var (s, r, c, cell) in formulas)
            {
                Book.Put(s, r, c, cell);
            }
            foreach (var (r, c, text) in newHeaders)
            {
                Book.Put(sheet, r, c, new Cell(text, null, sheet.StyleAt(r, c > 0 ? c - 1 : c)));
            }
            var merges = sheet.Merges.Select(edit.Map).OfType<Area>().Where(m => !m.IsSingle).ToList();
            if (!merges.SequenceEqual(sheet.Merges))
            {
                Book.SetMerges(sheet, merges);
            }
            if (!edit.Rows && edit.Within is null)
            {
                MoveColumns(edit);
            }
            // Whoever puts single rows in many places knows what they are to look like.
            if (edit.Count > 0 && edit.Each is null)
            {
                LikeTheOneBefore(edit);
                if (edit.Rows)
                {
                    FillNewRows(edit);
                }
            }
            if (edit is { Rows: true, Within: not null })
            {
                MoveHidden(edit);
            }
        });
    }

    private void MoveColumns(StructureEdit edit)
    {
        var columns = new List<ColSpan>();
        foreach (var c in edit.Sheet.Columns)
        {
            if (edit.Count > 0 && c.First < edit.At && c.Last >= edit.At)
            {
                columns.Add(c with { Last = c.Last + edit.Count is var l && l < A1.MaxCols ? l : A1.MaxCols - 1 });
            }
            else if (edit.Map(new Area(0, c.First, 1, c.Last)) is { } a)
            {
                columns.Add(c with { First = a.Col1, Last = a.Col2 });
            }
        }
        Book.SetColumns(edit.Sheet, columns);
        if (edit.Count > 0 && edit.At > 0 && edit.Sheet.ColumnAt(edit.At - 1) is { } before && edit.Sheet.ColumnAt(edit.At) is null)
        {
            Book.PutColumns(edit.Sheet, edit.At, edit.At + edit.Count - 1, c => (before with { First = c.First, Last = c.Last, Hidden = false, Outline = Math.Min(before.Outline, edit.Sheet.ColumnAt(edit.At + edit.Count)?.Outline ?? 0) }).WithCollapsed(false));
        }
    }

    /// <summary>New rows and columns look like the one above or to the left.</summary>
    private void LikeTheOneBefore(StructureEdit edit)
    {
        if (edit.At == 0)
        {
            return;
        }
        var s = edit.Sheet;
        var line = edit.Rows ? edit.Span with { Row1 = edit.At - 1, Row2 = edit.At - 1 } : edit.Span with { Col1 = edit.At - 1, Col2 = edit.At - 1 };
        // Right under the header of a table the new rows look like the one below them, not like the header.
        var headers = edit.Rows ? Book.Tables.Where(t => t.Sheet == s && t.HeaderRows > 0 && t.DataArea.Row1 == edit.At).Select(t => t.Area).ToList() : [];
        var styled = s.Cells.In(line).Where(c => !headers.Exists(h => h.Contains(c.Row, c.Col)))
            .Concat(headers.SelectMany(h => edit.Tears(h) ? [] : s.Cells.In(h with { Row1 = edit.At + edit.Count, Row2 = edit.At + edit.Count }))).Where(c => c.Cell.Style != 0).Select(c => (c.Row, c.Col, c.Cell.Style)).ToList();
        if ((long)styled.Count * edit.Count > 500_000)
        {
            return;
        }
        // Between two rows of a group the new ones belong to it as well.
        var outline = edit is { Rows: true, Within: null } && edit.At + edit.Count < A1.MaxRows ? Math.Min(s.Cells.Props(edit.At - 1).Outline, s.Cells.Props(edit.At + edit.Count).Outline) : 0;
        for (var i = 0; i < edit.Count; i++)
        {
            if (edit is { Rows: true, Within: null } && (outline > 0 || s.Cells.Props(edit.At - 1).Style is not null))
            {
                Book.PutRow(s, edit.At + i, s.Cells.Props(edit.At + i) with { Style = s.Cells.Props(edit.At - 1).Style, Outline = outline });
            }
            foreach (var (r, c, style) in styled)
            {
                var (row, col) = edit.Rows ? (edit.At + i, c) : (r, edit.At + i);
                if (s.Cells.Get(row, col) is null)
                {
                    Book.Put(s, row, col, new Cell(CellValue.Empty, null, style));
                }
            }
        }
    }

    /// <summary>The cells of the pivot tables on a sheet, with the filters above them.</summary>
    private static IEnumerable<Area> PivotAreas(Sheet sheet) => sheet.Pivots.All.Select(p => p.Full);

    /// <summary>Tables move, grow and shrink with their cells; gives the header texts of new columns.</summary>
    private List<(int Row, int Col, string Text)> MoveTables(StructureEdit edit, List<TableInfo> tables)
    {
        var headers = new List<(int, int, string)>();
        foreach (var t in tables.Where(t => edit.Map(t.Area) is null))
        {
            RemoveTable(t);
        }
        var result = Book.Tables.ToList();
        foreach (var t in tables)
        {
            if (edit.Map(t.Area) is not { } area)
            {
                continue;
            }
            if (area == t.Area)
            {
                continue;
            }
            var xml = new XElement(t.Xml);
            var n = xml.Name.Namespace;
            xml.SetAttributeValue("ref", A1.Range(area));
            var mapper = new XmlReferences(Book, edit, (node, _, _) => node);
            if (xml.Element(n + "autoFilter") is { } filter)
            {
                mapper.Filter(filter);
                // Taken from the table: a row put in just above the totals is right behind the filter's own end.
                filter.SetAttributeValue("ref", A1.Range(area with { Row2 = area.Row2 - t.TotalsRows }));
            }
            if (xml.Element(n + "sortState") is { } sort)
            {
                sort.Remove();
            }
            if (!edit.Rows && edit.CutsInto(t.Area))
            {
                var columns = xml.Element(n + "tableColumns")!;
                if (edit.Count > 0)
                {
                    var names = t.Columns.ToList();
                    var id = columns.Elements().Max(c => (int?)c.Attribute("id") ?? 0);
                    var before = columns.Elements().ElementAt(edit.At - t.Area.Col1 - 1);
                    for (var i = 0; i < edit.Count; i++)
                    {
                        var name = FreeColumn(names);
                        names.Add(name);
                        var column = new XElement(n + "tableColumn", new XAttribute("id", ++id), new XAttribute("name", name));
                        before.AddAfterSelf(column);
                        before = column;
                        if (t.HeaderRows > 0)
                        {
                            headers.Add((t.Area.Row1, edit.At + i, name));
                        }
                    }
                }
                else
                {
                    foreach (var c in columns.Elements().Where((_, i) => edit.Index(t.Area.Col1 + i) is null).ToList())
                    {
                        c.Remove();
                    }
                }
                columns.SetAttributeValue("count", columns.Elements().Count());
            }
            result[result.IndexOf(t)] = t.WithXml(xml);
        }
        if (!result.SequenceEqual(Book.Tables))
        {
            Book.SetTables(result);
        }
        return headers;
    }

    /// <summary>The formulas a table remembers for its columns ("calculated column", totals) follow the edits like those in cells.</summary>
    private void RewriteTables(Func<Node, Host, Node> f)
    {
        var tables = Book.Tables.Select(t =>
        {
            XElement? copy = null;
            var i = -1;
            foreach (var column in t.Xml.Element(t.Xml.Name.Namespace + "tableColumns")?.Elements() ?? [])
            {
                i++;
                foreach (var e in column.Elements().Where(x => x.Name.LocalName is "calculatedColumnFormula" or "totalsRowFormula"))
                {
                    var here = new Host(t.Sheet, e.Name.LocalName == "totalsRowFormula" ? t.Area.Row2 : t.DataArea.Row1, t.Area.Col1 + i);
                    if (Parser.TryParse(e.Value, FormulaSyntax.InFile, here.Row, here.Col, out var tree) && f(tree!, here) is var now && !ReferenceEquals(now, tree))
                    {
                        copy ??= new XElement(t.Xml);
                        copy.Element(copy.Name.Namespace + "tableColumns")!.Elements().ElementAt(i).Element(e.Name)!.Value = Printer.Print(now, FormulaSyntax.InFile, here.Row, here.Col);
                    }
                }
            }
            return copy is null ? t : t.WithXml(copy);
        }).ToList();
        if (!tables.SequenceEqual(Book.Tables, ReferenceEqualityComparer.Instance))
        {
            Book.SetTables(tables);
        }
    }

    /// <summary>Takes a table out of the workbook; its cells stay. The formulas that name it are the caller's business.</summary>
    private void RemoveTable(TableInfo t)
    {
        Book.SetTables([.. Book.Tables.Where(x => x.Part != t.Part)]);
        // One made since the file was opened is not in there yet.
        if (Book.Package is not { } package || t.Sheet.Part is not { } part || !package.Has(t.Part))
        {
            return;
        }
        var changed = package.Clone();
        foreach (var rel in changed.Rels(part).Where(r => string.Equals(r.Target, t.Part, StringComparison.OrdinalIgnoreCase)).ToList())
        {
            changed.RemoveRel(part, rel.Id);
            if (t.Sheet.Element("tableParts") is { } parts)
            {
                var now = new XElement(parts);
                now.Elements().Where(e => (string?)e.Attribute(Sheet.RelNs + "id") == rel.Id).Remove();
                now.SetAttributeValue("count", now.Elements().Count());
                Book.SetXml(t.Sheet, "tableParts", now.HasElements ? now : null);
            }
        }
        changed.Remove(t.Part);
        Book.SetPackage(changed);
    }

    // ---- Sheets ----

    public static string? SheetNameProblem(Workbook book, string name, Sheet? own) =>
        name.Trim().Length == 0 ? "refused.sheetEmpty" : name.Length > 31 ? "refused.sheetLong"
        : name.IndexOfAny(['\\', '/', '?', '*', '[', ']', ':']) >= 0 || name.StartsWith('\'') || name.EndsWith('\'') || Matrix.Common.Ooxml.OoxmlPackage.Proper(name) != name ? "refused.sheetChars"
        : book.FindSheet(name) is { } other && other != own ? "refused.sheetExists" : name.Equals("History", StringComparison.OrdinalIgnoreCase) ? "refused.sheetChars" : null;

    private string FreeSheetName(string pattern)
    {
        for (var i = 1; ; i++)
        {
            var name = pattern + i;
            if (Book.FindSheet(name) is null)
            {
                return name;
            }
        }
    }

    private void CheckStructure()
    {
        if (Book.IsStructureLocked)
        {
            throw new EditRefusedException("refused.structure");
        }
    }

    private int NextSheetId => Book.Sheets.Select(s => s.SheetId).DefaultIfEmpty(0).Max() + 1;

    public Sheet AddSheet(int at, string? name = null)
    {
        CheckStructure();
        if (name is not null && SheetNameProblem(Book, name, null) is { } problem)
        {
            throw new EditRefusedException(problem);
        }
        var sheet = new Sheet(Book, name ?? FreeSheetName(Hungarian ? "Munka" : "Sheet")) { SheetId = NextSheetId, Changed = true };
        using var note = Note(Book.Sheets[Math.Clamp(at - 1, 0, Book.Sheets.Count - 1)], [], () => new AddSheetStep(name, sheet.Name));
        Do("undo.addSheet", sheet, Area.Of(0, 0), () => Book.InsertSheet(Math.Clamp(at, 0, Book.Sheets.Count), sheet));
        return sheet;
    }

    public void RenameSheet(Sheet sheet, string name)
    {
        name = name.Trim();
        if (name == sheet.Name)
        {
            return;
        }
        using var note = Note(sheet, [], () => new RenameSheetStep(name));
        CheckStructure();
        if (SheetNameProblem(Book, name, sheet) is { } problem)
        {
            throw new EditRefusedException(problem);
        }
        var old = sheet.Name;
        SheetSpec? Now(SheetSpec? s)
        {
            if (s is null || s.Book is not null)
            {
                return s;
            }
            bool first = string.Equals(s.Name, old, StringComparison.OrdinalIgnoreCase), second = s.Last is not null && string.Equals(s.Last, old, StringComparison.OrdinalIgnoreCase);
            return first || second ? new SheetSpec(first ? name : s.Name, second ? name : s.Last) : s;
        }
        Node Rename(Node node) => Rewriter.Rewrite(node, x => x switch
        {
            AreaNode a when Now(a.Sheet) != a.Sheet => a with { Sheet = Now(a.Sheet) },
            NameNode n when Now(n.Sheet) != n.Sheet => n with { Sheet = Now(n.Sheet) },
            CallNode c when Now(c.Sheet) != c.Sheet => c with { Sheet = Now(c.Sheet) },
            _ => x,
        });
        CheckReadable(null, old);
        var ties = Book.Package is null ? [] : sheet.Pivots.All.Select(t => (Table: t, Parts: TiedTo(t).Select(c => c.Part).ToList())).ToList();
        Do("undo.renameSheet", sheet, Area.Of(0, 0), () =>
        {
            EverywhereElse(Rename, (e, _) =>
            {
                // Links to places in the workbook carry the name as a text.
                if ((string?)e.Attribute("location") is { } place && place.LastIndexOf('!') is > 0 and var mark
                    && string.Equals(place[..mark].Trim('\'').Replace("''", "'"), old, StringComparison.OrdinalIgnoreCase))
                {
                    e.SetAttributeValue("location", Printer.SheetPrefix(new SheetSpec(name)) + place[(mark + 1)..]);
                    return true;
                }
                return false;
            });
            Book.RenameSheet(sheet, name);
            RenameTies(sheet, ties);
        });
    }

    /// <summary>Applies a change of names to every formula in cells, names, sheet XML and other parts.</summary>
    private void EverywhereElse(Func<Node, Node> change, Func<XElement, Sheet, bool>? links = null) => Everywhere((node, _, _) => change(node), links);

    /// <summary>The same for a change that depends on where a formula stands.</summary>
    private void Everywhere(Func<Node, Host, Host, Node> change, Func<XElement, Sheet, bool>? links = null, Func<string, (string? Name, Sheet Sheet, Area Area)?>? tables = null)
    {
        RewriteFormulas(change);
        RewriteTables((node, host) => change(node, host, host));
        var xml = new XmlReferences(Book, null, change, tables);
        foreach (var s in Book.Sheets)
        {
            var now = xml.Map(s);
            if (links is not null && s.Element("hyperlinks") is not null)
            {
                var copy = new XElement(now);
                if (copy.Descendants().Where(e => e.Name.LocalName == "hyperlink").ToList().Count(e => links(e, s)) > 0)
                {
                    now = copy;
                }
            }
            if (!ReferenceEquals(now, s.Xml))
            {
                Book.SetXml(s, now);
            }
        }
        if (Book.Package is { } package && xml.Map(package) is { } changed)
        {
            Book.SetPackage(changed);
        }
    }

    public void DeleteSheet(Sheet sheet)
    {
        using var note = Note(sheet, [], () => new DeleteSheetStep());
        CheckStructure();
        if (Book.Sheets.Count(s => s.State == SheetState.Visible && s != sheet) == 0)
        {
            throw new EditRefusedException("refused.lastSheet");
        }
        var name = sheet.Name;
        bool Is(string? s) => string.Equals(s, name, StringComparison.OrdinalIgnoreCase);
        var next = Book.Sheets[Math.Max(0, Book.Sheets.IndexOf(sheet) - 1)] is var b && b != sheet ? b : Book.Sheets.First(s => s != sheet);
        CheckReadable(null, name);
        Do("undo.deleteSheet", next, Area.Of(0, 0), () =>
        {
            if (!sheet.Pivots.IsEmpty)
            {
                // Charts of its pivot tables on other sheets keep the numbers they have.
                var package = Book.Package!.Clone();
                foreach (var t in sheet.Pivots.All)
                {
                    UntieCharts(package, t, false, sheet);
                }
                Book.SetPackage(package);
            }
            RememberCharts(sheet);
            EverywhereElse(node => Rewriter.Rewrite(node, x => x switch
            {
                AreaNode { Sheet: { Book: null, Last: null } s } when Is(s.Name) => new ErrorNode(ErrorCode.Ref),
                NameNode { Sheet: { Book: null } s } when Is(s.Name) => new ErrorNode(ErrorCode.Ref),
                TableNode t when Book.FindTable(t.Table)?.Sheet == sheet => new ErrorNode(ErrorCode.Ref),
                AreaNode { Sheet: { Book: null, Last: { } last } s } a when Is(s.Name) || Is(last) => Shrink(a, s, last),
                _ => x,
            }));
            if (Book.Tables.Any(t => t.Sheet == sheet))
            {
                Book.SetTables([.. Book.Tables.Where(t => t.Sheet != sheet)]);
            }
            Book.SetNames([.. Book.Names.Where(n => n.Scope != sheet)]);
            Book.RemoveSheet(sheet);
        });

        // SUM(January:March!A1) without March goes to February.
        Node Shrink(AreaNode a, SheetSpec s, string last)
        {
            int i = Book.Sheets.FindIndex(x => string.Equals(x.Name, s.Name, StringComparison.OrdinalIgnoreCase)), j = Book.Sheets.FindIndex(x => string.Equals(x.Name, last, StringComparison.OrdinalIgnoreCase));
            if (i < 0 || j < 0 || i == j)
            {
                return new ErrorNode(ErrorCode.Ref);
            }
            var step = Math.Sign(j - i);
            (i, j) = (Is(s.Name) ? i + step : i, Is(last) ? j - step : j);
            return a with { Sheet = i == j ? new SheetSpec(Book.Sheets[i].Name) : new SheetSpec(Book.Sheets[i].Name, Book.Sheets[j].Name) };
        }
    }

    public void MoveSheet(Sheet sheet, int to)
    {
        CheckStructure();
        to = Math.Clamp(to, 0, Book.Sheets.Count - 1);
        using var note = Note(sheet, [], () => new MoveSheetStep(to - Book.Sheets.IndexOf(sheet)));
        if (Book.Sheets.IndexOf(sheet) != to)
        {
            Do("undo.moveSheet", sheet, Area.Of(0, 0), () => Book.MoveSheet(sheet, to));
        }
    }

    public void SetSheetHidden(Sheet sheet, bool hidden)
    {
        using var note = Note(sheet, [], () => new HideSheetStep(hidden));
        CheckStructure();
        if (hidden && Book.Sheets.Count(s => s.State == SheetState.Visible && s != sheet) == 0)
        {
            throw new EditRefusedException("refused.lastSheet");
        }
        Do(hidden ? "undo.hideSheet" : "undo.showSheet", sheet, Area.Of(0, 0), () => Book.SetState(sheet, hidden ? SheetState.Hidden : SheetState.Visible));
    }

    /// <summary>Copies cells, formats, sizes, tables, conditional formats, validations, notes, links, pictures, charts and shapes; slicers stay behind.</summary>
    /// <returns>The copy, and whether something could not be copied.</returns>
    public (Sheet Copy, bool Incomplete) DuplicateSheet(Sheet sheet)
    {
        CheckStructure();
        if (!sheet.IsWorksheet)
        {
            throw new EditRefusedException("refused.notWorksheet");
        }
        var stem = sheet.Name.Length > 26 ? sheet.Name[..26] : sheet.Name;
        var number = 2;
        while (Book.FindSheet($"{stem} ({number})") is not null)
        {
            number++;
        }
        var copy = new Sheet(Book, $"{stem} ({number})") { SheetId = NextSheetId, Changed = true };
        var xml = new XElement(sheet.Xml);
        string[] left = ["drawing", "legacyDrawing", "legacyDrawingHF", "drawingHF", "picture", "oleObjects", "controls", "tableParts", "webPublishItems", "customProperties", "customSheetViews", "hyperlinks"];
        var incomplete = xml.Elements().Select(Sheet.KindOf).Any(n => n is not ("tableParts" or "hyperlinks" or "legacyDrawing" or "drawing") && left.Contains(n));
        xml.Elements().Where(e => left.Contains(Sheet.KindOf(e))).Remove();
        foreach (var e in xml.DescendantsAndSelf())
        {
            // Identifiers must stay unique in the file, and relationships belong to the old part.
            e.Attributes().Where(a => a.Name.LocalName is "uid" or "codeName" || a.Name.Namespace == Sheet.RelNs).Remove();
        }
        xml.Descendants().Where(e => e.Name.LocalName is "sheetView").Attributes("tabSelected").Remove();
        // Slicers stay behind; an entry of one without its part would make the file damaged for Excel.
        xml.Elements().Where(e => e.Name.LocalName == "extLst").Elements().Where(e => e.Elements().Any(x => x.Name.LocalName is "slicerList" or "timelineRefs")).Remove();
        xml.Elements().Where(e => e.Name.LocalName == "extLst" && !e.HasElements).Remove();
        copy.Xml = xml;
        copy.Columns = sheet.Columns;
        copy.Merges = sheet.Merges;
        foreach (var (row, data) in sheet.Cells.Rows())
        {
            copy.Cells.SetProps(row, data.Props);
        }
        foreach (var (r, c, cell) in sheet.Cells.In(Area.Whole))
        {
            WorkGuard.Tick();
            copy.Cells.Set(r, c, cell.Formula is { } f ? new Cell(cell.Constant, f.With(f.Tree, f.ArrayArea, true), cell.Style, cell.Extra) : cell);
        }
        incomplete |= Book.Tables.Any(t => t.Sheet == sheet && t.IsQuery);
        using var note = Note(sheet, [], () => new CopySheetStep(copy.Name));
        Do("undo.copySheet", copy, Area.Of(0, 0), () =>
        {
            Book.InsertSheet(Book.Sheets.IndexOf(sheet) + 1, copy);
            CopyTables(sheet, copy);
            CopyPivots(sheet, copy);
            PutNotes(copy, TakeNotes(sheet, Area.Whole));
            // A link to a place on the sheet itself leads to the same place on the copy.
            PutLinks(copy, [.. sheet.Links.All.Select(l => l.Place is { } p && FindPlace(p, sheet) is { } at && at.Sheet == sheet && A1.TryRange(p[(p.LastIndexOf('!') + 1)..].Replace("$", ""), out _) ? l with { Place = PlaceText(copy, at.Area) } : l)]);
            incomplete |= !CopyDrawings(sheet, copy);
            ResettleSparks(sheet, copy);
            var own = Book.Names.Where(n => n.Scope == sheet).ToList();
            if (own.Count > 0)
            {
                // The print area and the other names of the sheet itself mean the copy there.
                Book.SetNames([.. Book.Names, .. own.Select(n => n with
                {
                    Scope = copy,
                    Tree = null,
                    Text = n.Tree is null ? n.Text : Printer.Print(Rewriter.Rewrite(n.Tree, x => x is AreaNode { Sheet: { } s } a && string.Equals(s.Name, sheet.Name, StringComparison.OrdinalIgnoreCase) ? a with { Sheet = new SheetSpec(copy.Name) } : x), FormulaSyntax.InFile, 0, 0),
                }).Select(n => DefinedName.From(n.Name, copy, n.Text) with { Attributes = n.Attributes })]);
            }
        });
        return (copy, incomplete);
    }

    /// <summary>The colour of the sheet's tab; null for none.</summary>
    public void SetTabColor(Sheet sheet, Rgb? color)
    {
        using var note = Note(sheet, [], () => new TabColorStep(color));
        CheckStructure();
        Do("undo.tabColor", sheet, Area.Of(0, 0), () =>
        {
            var n = sheet.Xml.Name.Namespace;
            var p = sheet.Element("sheetPr") is { } old ? new XElement(old) : new XElement(n + "sheetPr");
            p.Element(n + "tabColor")?.Remove();
            if (color is { } c)
            {
                p.AddFirst(new XElement(n + "tabColor", new XAttribute("rgb", "FF" + c.Hex)));
            }
            Book.SetXml(sheet, "sheetPr", p.HasElements || p.HasAttributes ? p : null);
        });
    }
}
