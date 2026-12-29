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
    /// <param name="sheet">The sheet.</param>
    /// <param name="area">The cells.</param>
    /// <param name="cut">They are to be moved.</param>
    /// <param name="hides">Formulas that are not to be seen: only their results are taken.</param>
    internal Clip(Sheet sheet, Area area, bool cut, Func<int, int, bool>? hides = null)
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
            WorkGuard.Tick();
            Cells[new CellPos(r - area.Row1, c - area.Col1)] = cell.Formula is not null && hides?.Invoke(r, c) == true ? new Cell(cell.Value, null, cell.Style) : cell;
        }
        Values = sheet.Book.Calculator.ValuesIn(sheet, used).ToDictionary(v => new CellPos(v.Row - area.Row1, v.Col - area.Col1), v => v.Value);
        // Of a "what if" table only the numbers can be copied, as in Excel: it belongs to the values beside it. Cut, it moves.
        foreach (var a in cut ? [] : DataTables.In(sheet).Select(f => f.ArrayArea!.Value.Intersect(used)).OfType<Area>())
        {
            for (var r = a.Row1; r <= a.Row2; r++)
            {
                for (var c = a.Col1; c <= a.Col2; c++)
                {
                    var p = new CellPos(r - area.Row1, c - area.Col1);
                    Cells[p] = new Cell(Values.GetValueOrDefault(p), null, sheet.StyleAt(r, c));
                }
            }
        }
        Merges = [.. sheet.Merges.Where(area.Contains).Select(m => m.Move(-area.Row1, -area.Col1))];
        Arrays = [.. sheet.Cells.In(used).Where(c => c.Cell.Formula is { Kind: FormulaKind.Array } && hides?.Invoke(c.Row, c.Col) != true).Select(c => c.Cell.Formula!)];
        Notes = [.. Editor.TakeNotes(sheet, area).Select(n => (new CellPos(n.At.Row - area.Row1, n.At.Col - area.Col1), n.Note, sheet.Notes.At(n.At.Row, n.At.Col)!))];
        Links = [.. sheet.Links.All.Where(l => area.Contains(l.Area)).Select(l => l with { Area = l.Area.Move(-area.Row1, -area.Col1) })];
        Widths = [.. Enumerable.Range(area.Col1, Math.Min(area.Cols, MostWidths)).Select(c => sheet.ColumnAt(c)?.Width)];
    }

    /// <summary>More columns than this nobody copies for their widths.</summary>
    private const int MostWidths = 1000;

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
        (WereWholeCols, WereWholeRows) = (other.Area.IsWholeCols, other.Area.IsWholeRows);
        int down = Area.Row1 - other.Area.Row1, right = Area.Col1 - other.Area.Col1;
        Hidden = other.Hidden;
        Widths = other.Widths;
        var styles = new Dictionary<int, int>();
        foreach (var (p, cell) in other.Cells)
        {
            WorkGuard.Tick();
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
            Cells[at] = new Cell(cell.Formula is null ? cell.Constant : keep ? CellValue.Empty : value, keep ? cell.Formula!.Copy(cell.Formula.Tree!, null) : null, style,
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

    /// <summary>Whole columns or rows of another workbook, of which only the filled part is here: they are never repeated within a column or a row.</summary>
    internal bool WereWholeCols { get; }

    internal bool WereWholeRows { get; }

    internal Area Filled { get; }

    internal HashSet<int> Hidden { get; }

    internal Dictionary<CellPos, Cell> Cells { get; } = [];

    internal Dictionary<CellPos, CellValue> Values { get; } = [];

    internal List<Area> Merges { get; }

    internal List<Formula> Arrays { get; }

    internal List<(CellPos At, CellNote Note, Note Read)> Notes { get; }

    internal List<Link> Links { get; }

    /// <summary>How wide the columns were; null for the usual width.</summary>
    internal List<double?> Widths { get; }
}

/// <summary>What of the copied cells is wanted.</summary>
public enum PasteWhat { All, Values, Formulas, Formats, ButBorders, ValuesAndNumbers, FormulasAndNumbers, Widths, WithWidths, Notes, Checks }

/// <summary>What is to become of the numbers that are there already.</summary>
public enum PasteSum { None, Add, Subtract, Multiply, Divide }

/// <summary>How copied cells are put in.</summary>
public sealed record PasteHow(PasteWhat What = PasteWhat.All)
{
    /// <summary>Rows become columns.</summary>
    public bool Turned { get; init; }

    /// <summary>The copied numbers are added to those that are there (or taken away from them, …).</summary>
    public PasteSum Sum { get; init; }

    /// <summary>Where the copy is empty, what is there stays.</summary>
    public bool SkipBlanks { get; init; }

    /// <summary>Formulas that point to the copied cells, so that what changes there changes here as well.</summary>
    public bool Linked { get; init; }

    /// <summary>A single cell put into many of a filtered list gets into the rows nobody sees as well.</summary>
    internal bool OverHidden { get; init; }

    /// <summary>What number a copied text is; without it the texts are read in the language of the workbook.</summary>
    internal Func<string, double?>? NumberOf { get; init; }

    /// <summary>Something else than all of the cells as they are: cut cells can only be moved as a whole.</summary>
    public bool IsSpecial => What != PasteWhat.All || Turned || Sum != PasteSum.None || SkipBlanks || Linked;

    internal bool HasContents => What is not (PasteWhat.Formats or PasteWhat.Widths or PasteWhat.Notes or PasteWhat.Checks);

    internal bool HasFormulas => What is PasteWhat.All or PasteWhat.ButBorders or PasteWhat.WithWidths or PasteWhat.Formulas or PasteWhat.FormulasAndNumbers;

    /// <summary>The cells come as a whole, with their looks and all that belongs to them.</summary>
    internal bool IsWhole => What is PasteWhat.All or PasteWhat.ButBorders or PasteWhat.WithWidths;
}

public sealed partial class Editor
{
    public Clip Copy(Sheet sheet, Area area) => new(sheet, area, false, sheet.IsProtected ? (r, c) => IsFormulaHidden(sheet, r, c) : null);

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
            WorkGuard.Tick();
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
    public Area Paste(Clip clip, Sheet sheet, Area selection, PasteWhat what = PasteWhat.All, bool transpose = false) => Paste(clip, sheet, selection, new PasteHow(what) { Turned = transpose });

    /// <summary>Puts copied cells into the selection in one of many ways.</summary>
    /// <returns>The area that got new content.</returns>
    public Area Paste(Clip clip, Sheet sheet, Area selection, PasteHow how)
    {
        var (what, transpose) = (how.What, how.Turned && how is { Linked: false, What: not (PasteWhat.Widths or PasteWhat.WithWidths) });
        // The step takes the cells from where they are: what is not there (any more) cannot be recorded.
        using var note = Note(sheet, selection, () => IsStillThere(clip) ? new PasteStep(clip.Sheet.Name, clip.Area, clip.IsCut, what, transpose)
        {
            Sum = how.Sum == PasteSum.None ? null : how.Sum, SkipBlanks = how.SkipBlanks ? true : null, Linked = how.Linked ? true : null,
        } : new SkippedStep("record.paste"));
        var source = clip.Area;
        if (clip.IsCut && how.IsSpecial)
        {
            throw new EditRefusedException("refused.cutSpecial");
        }
        if (how.Linked && (clip.Sheet.Book != Book || !Book.Sheets.Contains(clip.Sheet)))
        {
            throw new EditRefusedException("refused.linkElsewhere");
        }
        if (source.IsWholeCols != (selection.IsWholeCols && !transpose) && source.IsWholeCols && selection.Row1 != 0 || source.IsWholeRows && selection.Col1 != 0)
        {
            throw new EditRefusedException("refused.pasteWhole");
        }
        // Rows hidden by a filter are left out of the copy, so the rest closes up. A formula points to its cell, wherever that is.
        var rows = clip.Hidden.Count == 0 || clip.IsCut || how.Linked ? null : Enumerable.Range(source.Row1, source.Rows).Where(r => !clip.Hidden.Contains(r)).Select(r => r - source.Row1).ToList();
        int height = rows?.Count ?? source.Rows, width = source.Cols;
        (int down, int across) = transpose ? (width, height) : (height, width);
        int times = !clip.IsCut && selection.Rows % down == 0 && selection.Rows > down ? selection.Rows / down : 1, beside = !clip.IsCut && selection.Cols % across == 0 && selection.Cols > across ? selection.Cols / across : 1;
        if (transpose ? clip.WereWholeRows : clip.WereWholeCols)
        {
            times = 1;
        }
        if (transpose ? clip.WereWholeCols : clip.WereWholeRows)
        {
            beside = 1;
        }
        if (selection.Row1 + (long)down * times > A1.MaxRows || selection.Col1 + (long)across * beside > A1.MaxCols)
        {
            throw new EditRefusedException("refused.pasteEdge");
        }
        var target = new Area(selection.Row1, selection.Col1, selection.Row1 + down * times - 1, selection.Col1 + across * beside - 1);
        if (Math.Min(target.Count, (long)clip.Filled.Count * times * beside) > 3_000_000)
        {
            throw new EditRefusedException("refused.tooMany");
        }
        if (!_locksAreKept && (IsGuarded(sheet) || clip.IsCut && Book.Sheets.Contains(clip.Sheet) && IsGuarded(clip.Sheet)))
        {
            PasteOnGuarded(clip, sheet, selection, target, how);
            return target;
        }
        if (what == PasteWhat.Widths)
        {
            CheckMay(sheet, Permissions.Columns);
            Do("undo.width", sheet, target, () => PasteWidths(clip, sheet, target, beside));
            return target;
        }
        // Of a whole column of another workbook only the filled part is here, but the rest of it is empty, and takes the place of what was there.
        var reach = clip is { WereWholeCols: false, WereWholeRows: false } || how is not { HasContents: true, SkipBlanks: false, Sum: PasteSum.None, Linked: false } ? target
            : clip.WereWholeCols != transpose ? target.Row1 == 0 ? target with { Row2 = A1.MaxRows - 1 } : target : target.Col1 == 0 ? target with { Col2 = A1.MaxCols - 1 } : target;
        CheckCells(sheet, reach, how.HasContents || how.Linked);
        if ((how.SkipBlanks || how.Sum != PasteSum.None) && how.HasContents && !how.Linked && ArraysIn(sheet, target).FirstOrDefault(f => f.ArrayArea is { IsSingle: false }) is { } block)
        {
            // Cells that are left out or added to would lie under the results, or take the formula of all of them for their own.
            throw new EditRefusedException(block.Kind == FormulaKind.DataTable ? "refused.dataTable" : "refused.array", A1.Range(block.ArrayArea!.Value));
        }
        if (sheet.Merges.Any(m => m.Overlaps(reach) && !reach.Contains(m)))
        {
            throw new EditRefusedException("refused.mergeOverlap");
        }
        if (clip.IsCut)
        {
            Move(clip, sheet, target);
            return target;
        }
        // One cell for many: those a filter hides are not meant, like when something is typed into all of them.
        if (clip.Area.IsSingle && !how.OverHidden && !target.IsSingle && WithoutFiltered(sheet, [target]) is { } shown && (shown.Count != 1 || shown[0] != target))
        {
            Do("undo.paste", sheet, target, () =>
            {
                foreach (var a in shown)
                {
                    Paste(clip, sheet, a, how with { OverHidden = true });
                }
            });
            return target;
        }
        if (how.Linked)
        {
            PasteLinks(clip, sheet, target, what == PasteWhat.ValuesAndNumbers);
            return target;
        }
        var filledRows = rows is null ? Enumerable.Range(0, Math.Min(height, clip.Filled.Rows)).ToList() : rows.Where(r => r < clip.Filled.Rows).ToList();
        var columns = Math.Min(width, clip.Filled.Cols);
        Do("undo.paste", sheet, target, () =>
        {
            if (how.HasContents)
            {
                GrowFor(sheet, target);
            }
            if (how is { IsWhole: true, SkipBlanks: false, Sum: PasteSum.None } && sheet.Merges.Any(reach.Contains))
            {
                Book.SetMerges(sheet, [.. sheet.Merges.Where(m => !reach.Contains(m))]);
            }
            if (reach != target)
            {
                foreach (var (r, c, old) in sheet.Cells.In(reach).Where(x => !target.Contains(x.Row, x.Col)).ToList())
                {
                    Book.Put(sheet, r, c, LookFor(null, old.Style, what) is var look && look == 0 && how.IsWhole ? null : new Cell(CellValue.Empty, null, look));
                }
            }
            for (var t = 0; t < times; t++)
            {
                for (var b = 0; b < beside; b++)
                {
                    int top = target.Row1 + t * down, left = target.Col1 + b * across;
                    var block = new Area(top, left, top + down - 1, left + across - 1);
                    if (how.Sum != PasteSum.None && how.HasContents)
                    {
                        PasteSums(clip, sheet, block, how, transpose, rows);
                        continue;
                    }
                    // What is in the way beyond the copied content (empty cells of the copy) goes, too.
                    if (how.HasContents && !how.SkipBlanks)
                    {
                        foreach (var (r, c, old) in sheet.Cells.In(block).ToList())
                        {
                            // Where the looks stay, so does the cell: without it that of its row or column would be seen.
                            Book.Put(sheet, r, c, LookFor(null, old.Style, what) is var look && look == 0 && how.IsWhole ? null : new Cell(CellValue.Empty, null, look));
                        }
                    }
                    for (var i = 0; i < filledRows.Count && what is not (PasteWhat.Notes or PasteWhat.Checks); i++)
                    {
                        for (var c = 0; c < columns; c++)
                        {
                            var from = new CellPos(filledRows[i], c);
                            if (how.SkipBlanks && IsBlank(clip, from))
                            {
                                continue;
                            }
                            var (row, col) = transpose ? (top + c, left + i) : (top + i, left + c);
                            PasteOne(clip, from, sheet, row, col, what, transpose);
                        }
                    }
                    if (how is { IsWhole: true, SkipBlanks: false } && rows is null)
                    {
                        PasteArrays(clip, sheet, top - source.Row1, left - source.Col1, transpose);
                    }
                }
            }
            if (how is { IsWhole: true, SkipBlanks: false, Sum: PasteSum.None } && clip.Merges.Count > 0 && rows is null)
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
            if (how.IsWhole || what == PasteWhat.Notes)
            {
                // Which cell of the copy gets to a place: where it is empty, notes and links can stay as well.
                CellPos From(CellPos p) => ((p.Row - target.Row1) % down, (p.Col - target.Col1) % across) is var (y, x) && transpose ? new CellPos(rows is null ? x : rows[x], y) : new CellPos(rows is null ? y : rows[y], x);
                PasteNotes(clip, sheet, target, at =>
                {
                    var row = rows is null ? at.Row : rows.IndexOf(at.Row);
                    return row < 0 || how.SkipBlanks && IsBlank(clip, at) ? [] : Enumerable.Range(0, times).SelectMany(t => Enumerable.Range(0, beside).Select(b => new CellPos(target.Row1 + t * down + (transpose ? at.Col : row), target.Col1 + b * across + (transpose ? row : at.Col))));
                }, p => target.Contains(p) && !(how.SkipBlanks && IsBlank(clip, From(p))), links: what != PasteWhat.Notes);
            }
            if (what == PasteWhat.Checks)
            {
                ClearChecks(sheet, target);
            }
            if ((how.IsWhole || what is PasteWhat.Formats or PasteWhat.Checks) && !how.SkipBlanks)
            {
                PasteRules(clip, sheet, target, down, across, rows, transpose, how.IsWhole || what == PasteWhat.Checks, what != PasteWhat.Checks);
            }
            if (how is { IsWhole: true, SkipBlanks: false, Sum: PasteSum.None } && clip.Sheet.Book == Book)
            {
                CopySparks(clip.Xml, source, sheet, at =>
                {
                    var (row, col) = (rows is null ? at.Row - source.Row1 : rows.IndexOf(at.Row - source.Row1), at.Col - source.Col1);
                    return row < 0 ? [] : Enumerable.Range(0, times).SelectMany(t => Enumerable.Range(0, beside).Select(b => new CellPos(target.Row1 + (t * down) + (transpose ? col : row), target.Col1 + (b * across) + (transpose ? row : col))));
                }, p => target.Contains(p.Row, p.Col));
            }
            if (what == PasteWhat.WithWidths)
            {
                PasteWidths(clip, sheet, target, beside);
            }
            if (how is { What: PasteWhat.All or PasteWhat.WithWidths, SkipBlanks: false, Sum: PasteSum.None } && source.IsWholeCols && !transpose)
            {
                for (var c = 0; c < width; c++)
                {
                    var from = clip.Sheet.ColumnAt(source.Col1 + c);
                    Book.PutColumns(sheet, target.Col1 + c, target.Col1 + c, x => (from ?? new ColSpan(0, 0)) with { First = x.First, Last = x.Last });
                }
            }
            else if (how is { What: PasteWhat.All or PasteWhat.WithWidths, SkipBlanks: false, Sum: PasteSum.None } && source.IsWholeRows && !transpose && rows is null)
            {
                for (var r = 0; r < height; r++)
                {
                    Book.PutRow(sheet, target.Row1 + r, clip.Sheet.Cells.Props(source.Row1 + r) with { Attributes = null });
                }
            }
        });
        return target;
    }

    private static bool IsBlank(Clip clip, CellPos at) => clip.Values.GetValueOrDefault(at).IsEmpty && clip.Cells.GetValueOrDefault(at) is null or { Formula: null, Constant.IsEmpty: true };

    /// <summary>The columns become as wide as those that were copied.</summary>
    private void PasteWidths(Clip clip, Sheet sheet, Area target, int times)
    {
        for (var c = 0; c < clip.Widths.Count * times && target.Col1 + c < A1.MaxCols; c++)
        {
            var width = clip.Widths[c % clip.Widths.Count];
            Book.PutColumns(sheet, target.Col1 + c, target.Col1 + c, x => x with { Width = width });
        }
    }

    /// <summary>Formulas that show what stands in the copied cells: "=A1", or "=$A$1" when it was only one.</summary>
    private void PasteLinks(Clip clip, Sheet sheet, Area target, bool numbers)
    {
        if (target.Count > 3_000_000)
        {
            throw new EditRefusedException("refused.tooMany");
        }
        var from = clip.Area;
        // Of whole columns only as much as there is.
        var part = target.IsWholeCols || target.IsWholeRows ? new Area(target.Row1, target.Col1, Math.Min(target.Row2, target.Row1 + clip.Filled.Rows - 1), Math.Min(target.Col2, target.Col1 + clip.Filled.Cols - 1)) : target;
        var on = clip.Sheet == sheet ? null : new SheetSpec(clip.Sheet.Name);
        Do("undo.paste", sheet, part, () =>
        {
            GrowFor(sheet, part);
            for (var r = part.Row1; r <= part.Row2; r++)
            {
                for (var c = part.Col1; c <= part.Col2; c++)
                {
                    WorkGuard.Tick(4);
                    if (IsCovered(sheet, r, c))
                    {
                        continue;
                    }
                    int row = from.IsSingle ? from.Row1 : from.Row1 + r - target.Row1, col = from.IsSingle ? from.Col1 : from.Col1 + c - target.Col1;
                    if (row >= A1.MaxRows || col >= A1.MaxCols)
                    {
                        continue;
                    }
                    var tree = AreaNode.From(on, Area.Of(row, col), AreaShape.Cell, (from.IsSingle, from.IsSingle, from.IsSingle, from.IsSingle), r, c);
                    var here = sheet.StyleAt(r, c);
                    // A day stays a day: without its format it would be a number nobody knows.
                    var look = numbers && Book.Styles[here].Format == "General" && Book.Styles[clip.Sheet.StyleAt(row, col)].Format is not "General" and var format ? Book.Styles.With(here, new StyleChange { Format = format }) : here;
                    Book.Put(sheet, r, c, new Cell(CellValue.Empty, new Formula(tree, null), look));
                }
            }
        });
    }

    /// <summary>
    /// The copied numbers are added to those that are there, and so on. Where one of the two is a formula, a formula comes of it: "=(B1*2)+5". An empty
    /// cell counts as 0; texts, TRUE and FALSE, and errors that were typed leave alone what is there, and stay themselves. All of it is as in Excel.
    /// </summary>
    private void PasteSums(Clip clip, Sheet sheet, Area block, PasteHow how, bool transpose, List<int>? rows)
    {
        // Whole columns are only gone through as far as something stands in them.
        var used = sheet.UsedArea;
        var (sourceDown, sourceAcross) = transpose ? (clip.Filled.Cols, rows?.Count ?? clip.Filled.Rows) : (rows?.Count ?? clip.Filled.Rows, clip.Filled.Cols);
        var part = new Area(block.Row1, block.Col1, Math.Min(block.Row2, Math.Max(used.Row2, block.Row1 + sourceDown - 1)), Math.Min(block.Col2, Math.Max(used.Col2, block.Col1 + sourceAcross - 1)));
        var read = how.NumberOf ?? (t => InputParser.TryNumber(t, Book.Culture, Book.Date1904, out var n) ? n : null);
        for (var r = part.Row1; r <= part.Row2; r++)
        {
            for (var c = part.Col1; c <= part.Col2; c++)
            {
                WorkGuard.Tick(4);
                var (down, across) = transpose ? (c - block.Col1, r - block.Row1) : (r - block.Row1, c - block.Col1);
                var from = new CellPos(rows is null ? down : rows[down], across);
                var blank = IsBlank(clip, from);
                if (blank && how.SkipBlanks || IsCovered(sheet, r, c))
                {
                    continue;
                }
                var cell = clip.Cells.GetValueOrDefault(from);
                var here = sheet.Cells.Get(r, c);
                var was = here?.Style ?? sheet.StyleAt(r, c);
                var look = LookFor(cell, was, how.What);
                var tree = how.HasFormulas ? cell?.Formula?.Tree : null;
                if (tree is not null && transpose)
                {
                    tree = TurnOver(tree);
                }
                var there = Operand(here?.Formula, here is null ? CellValue.Empty : here.Constant);
                var given = tree is not null ? new ParenNode(tree) : Operand(null, clip.Values.GetValueOrDefault(from));
                if (here?.Formula is { Tree: null })
                {
                    throw new EditRefusedException("refused.unreadable", A1.Cell(r, c));
                }
                if (there is null || given is null || blank && here is null or { Formula: null, Constant.IsEmpty: true })
                {
                    if (look != was)
                    {
                        Book.Put(sheet, r, c, here?.WithStyle(look) ?? new Cell(CellValue.Empty, null, look));
                    }
                    continue;
                }
                if (NumberIn(there) is { } a && NumberIn(given) is { } b)
                {
                    var result = how.Sum switch { PasteSum.Add => a + b, PasteSum.Subtract => a - b, PasteSum.Multiply => a * b, _ => b == 0 ? double.NaN : a / b };
                    Book.Put(sheet, r, c, new Cell(double.IsFinite(result) ? result : how.Sum == PasteSum.Divide && b == 0 ? ErrorCode.Div0 : ErrorCode.Num, null, look));
                    continue;
                }
                var sum = new BinaryNode(how.Sum switch { PasteSum.Add => Op.Add, PasteSum.Subtract => Op.Sub, PasteSum.Multiply => Op.Mul, _ => Op.Div }, there, given);
                Book.Put(sheet, r, c, new Cell(CellValue.Empty, new Formula(sum, null), look));
            }
        }

        // What a cell gives to a sum; null when it gives nothing.
        Node? Operand(Formula? formula, CellValue v) => formula?.Tree is { } tree ? new ParenNode(tree) : v.IsEmpty ? new NumberNode(0) : v.IsNumber ? Number(v.Number)
            : v.IsText && v.Text.Trim().Length > 0 && read(v.Text) is { } n ? Number(n) : null;
        static Node Number(double n) => n < 0 ? new UnaryNode('-', new NumberNode(-n)) : new NumberNode(n);
        static double? NumberIn(Node n) => n switch { NumberNode x => x.Value, UnaryNode { Op: '-', Arg: NumberNode x } => -x.Value, _ => null };
    }

    private bool _locksAreKept;

    /// <summary>
    /// Pasting where a protected sheet has a part in it. Only what may be changed comes along: without the permission for looks the contents alone, and the lock of a
    /// cell stays with its place.
    /// </summary>
    private void PasteOnGuarded(Clip clip, Sheet sheet, Area selection, Area target, PasteHow how)
    {
        CheckCells(sheet, target, how.HasContents || how.Linked);
        switch (how.What)
        {
            case PasteWhat.Widths: CheckMay(sheet, Permissions.Columns); break;
            case PasteWhat.Notes: CheckMay(sheet, Permissions.Objects); break;
            case PasteWhat.Checks: CheckOpen(sheet); break;
        }
        if (clip.IsCut)
        {
            CheckCells(clip.Sheet, clip.Area);
        }
        Do(clip.IsCut ? "undo.move" : how.What == PasteWhat.Widths ? "undo.width" : "undo.paste", sheet, target, () =>
        {
            var (there, here) = (clip.IsCut ? LocksOf(clip.Sheet, [clip.Area]) : null, LocksOf(sheet, [target]));
            _locksAreKept = true;
            try
            {
                if (clip.IsCut || !how.IsWhole || !IsGuarded(sheet))
                {
                    Paste(clip, sheet, selection, how);
                }
                else
                {
                    Paste(clip, sheet, selection, how with { What = PasteWhat.Formulas });
                    if (sheet.Lock.May.HasFlag(Permissions.Cells) && how is { Linked: false, Sum: PasteSum.None })
                    {
                        Paste(clip, sheet, selection, how with { What = PasteWhat.Formats });
                    }
                }
            }
            finally
            {
                _locksAreKept = false;
            }
            there?.Invoke();
            here?.Invoke();
        });
    }

    /// <summary>The look of a pasted cell, of the one that is copied and the one that is there.</summary>
    private int LookFor(Cell? cell, int here, PasteWhat what)
    {
        var given = cell?.Style ?? 0;
        switch (what)
        {
            case PasteWhat.All or PasteWhat.WithWidths or PasteWhat.Formats:
                return given;
            case PasteWhat.ButBorders:
                var old = Book.Styles[here];
                return Book.Styles.With(given, new StyleChange { Left = old.Left, Right = old.Right, Top = old.Top, Bottom = old.Bottom });
            case PasteWhat.ValuesAndNumbers or PasteWhat.FormulasAndNumbers:
                return Book.Styles[given].Format is var format && format != Book.Styles[here].Format ? Book.Styles.With(here, new StyleChange { Format = format }) : here;
            default:
                return here;
        }
    }

    /// <summary>Notes and links come along with whole cells and take the place of those that were there.</summary>
    private void PasteNotes(Clip clip, Sheet sheet, Area target, Func<CellPos, IEnumerable<CellPos>> places, Func<CellPos, bool> replaced, bool links)
    {
        DropNotes(sheet, replaced);
        PutNotes(sheet, [.. clip.Notes.SelectMany(n => places(n.At).Select(p => (p, n.Note)))]);
        if (links)
        {
            DropLinks(sheet, [.. sheet.Links.All.Where(l => target.Contains(l.Area) && replaced(l.Area.TopLeft)).Select(l => l.Area)]);
            PutLinks(sheet, [.. clip.Links.SelectMany(l => places(l.Area.TopLeft).Select(p => l with { Area = l.Area.IsSingle || clip.Hidden.Count > 0 ? Area.Of(p.Row, p.Col) : new Area(p.Row, p.Col, p.Row + l.Area.Rows - 1, p.Col + l.Area.Cols - 1) }))
                .Where(l => target.Contains(l.Area))]);
        }
    }

    private void PasteOne(Clip clip, CellPos from, Sheet sheet, int row, int col, PasteWhat what, bool transpose)
    {
        if (IsCovered(sheet, row, col))
        {
            return;
        }
        var cell = clip.Cells.GetValueOrDefault(from);
        var here = sheet.StyleAt(row, col);
        var look = LookFor(cell, here, what);
        if (what == PasteWhat.Formats)
        {
            if (look != here)
            {
                Book.Put(sheet, row, col, sheet.Cells.Get(row, col) is { } there ? Restyled(there, look) : new Cell(CellValue.Empty, null, look));
            }
            return;
        }
        var value = clip.Values.GetValueOrDefault(from);
        if (what is PasteWhat.Values or PasteWhat.ValuesAndNumbers)
        {
            Book.Put(sheet, row, col, new Cell(value, null, look));
            return;
        }
        var whole = what is PasteWhat.All or PasteWhat.ButBorders or PasteWhat.WithWidths;
        if (cell is null)
        {
            // A cell showing a part of an array result; the array itself is pasted whole when it can be.
            if (!value.IsEmpty && !whole)
            {
                Book.Put(sheet, row, col, new Cell(value, null, look));
            }
            else if (what == PasteWhat.ButBorders && look != here)
            {
                Book.Put(sheet, row, col, new Cell(CellValue.Empty, null, look));
            }
            return;
        }
        if (cell.Formula is not { Tree: { } tree } f)
        {
            Book.Put(sheet, row, col, new Cell(cell.Formula is null ? cell.Constant : value, null, look, whole ? cell.Extra : null));
            return;
        }
        if (f.Kind == FormulaKind.DataTable || f.Kind == FormulaKind.Array && f.ArrayArea is not { IsSingle: true })
        {
            Book.Put(sheet, row, col, new Cell(value, null, look));
            return;
        }
        if (transpose)
        {
            tree = TurnOver(tree);
        }
        Book.Put(sheet, row, col, new Cell(CellValue.Empty, f.Copy(tree, f.Kind == FormulaKind.Array ? Area.Of(row, col) : null), look, whole ? cell.Extra : null));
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
            if (IsInTable(sheet, to))
            {
                throw new EditRefusedException("refused.arrayInTable");
            }
            for (var r = to.Row1; r <= to.Row2; r++)
            {
                for (var c = to.Col1; c <= to.Col2; c++)
                {
                    var style = sheet.StyleAt(r, c);
                    Book.Put(sheet, r, c, r == to.Row1 && c == to.Col1 ? new Cell(CellValue.Empty, f.Copy(f.Tree, to), style) : new Cell(CellValue.Empty, null, style));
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
        // Whole columns and rows go as a whole: "=SUM(B:B)" follows them, and nothing that was below the last filled row of the other place stays behind.
        if (Book.Tables.Any(t => t.Sheet == from && t.HeaderRows > 0 && source.Overlaps(t.Area with { Row2 = t.Area.Row1 }) || t.Sheet == sheet && t.HeaderRows > 0 && target.Overlaps(t.Area with { Row2 = t.Area.Row1 })))
        {
            throw new EditRefusedException("refused.moveTable");
        }
        CheckCells(from, source);
        CheckReadable(from, from.Name);
        // The results of a "what if" table mean nothing without the values and formulas above them and to their left, and in the first row or column there is no room for those.
        if (DataTables.In(from).Select(f => f.ArrayArea!.Value).FirstOrDefault(a => source.Contains(a) && !source.Contains(DataTables.Whole(a))) is { Row1: > 0 } without)
        {
            throw new EditRefusedException("refused.dataTable", A1.Range(without));
        }
        int down = target.Row1 - source.Row1, right = target.Col1 - source.Col1;
        (Sheet, Area)? Map(Sheet s, Area a) => s == from && source.Contains(a) ? (sheet, a.Move(down, right)) : s == sheet && target.Contains(a) && !(s == from && source.Overlaps(a)) ? null : (s, a);
        Do("undo.move", sheet, target, () =>
        {
            Tell(from, [source]);
            Tell(sheet, [target]);
            var moved = new List<(int Row, int Col, Cell Cell)>();
            foreach (var (r, c, cell) in from.Cells.In(source).ToList())
            {
                int row = r + down, col = c + right;
                if (cell.Formula is { Kind: FormulaKind.Array, ArrayArea: { IsSingle: false } filled } && IsInTable(sheet, filled.Move(down, right)))
                {
                    throw new EditRefusedException("refused.arrayInTable");
                }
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
            // The print area and the like belong to their sheet: they do not go to another one with the cells.
            var names = Book.Names.Select(n => n.Tree is null || n.IsBuiltIn && from != sheet ? n : n.WithTree(Rewriter.Follow(n.Tree, Book, new Host(n.Scope, 0, 0), new Host(n.Scope, 0, 0), Map))).ToList();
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
            MoveCases(from, source, sheet, target, down, right);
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
        // Those that get to another sheet are put there in the end.
        var away = new List<(XElement Group, string Source, CellPos At)>();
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
                if (s == from && source.Contains(at))
                {
                    if (s == sheet)
                    {
                        place.Value = A1.Range(at.Move(target.Row1 - source.Row1, target.Col1 - source.Col1));
                    }
                    else
                    {
                        away.Add((SparkEdit.GroupOf(spark), SparkEdit.Source(spark), at.Move(target.Row1 - source.Row1, target.Col1 - source.Col1).TopLeft));
                        spark.Remove();
                    }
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
        if (away.Count > 0)
        {
            var edit = new SparkEdit(Book, sheet);
            foreach (var group in away.GroupBy(a => a.Group))
            {
                edit.AddLike(group.Key, group.Select(a => (a.Source, a.At)));
            }
            edit.Save();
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
        if (_isOnEach && sheet != _front && sheet.Merges.Any(m => m.Overlaps(target) && !target.Contains(m.Row1, m.Col1)))
        {
            throw new EditRefusedException("refused.mergeOverlap");
        }
        Do("undo.paste", sheet, target, () =>
        {
            var locks = LocksOf(sheet, [target]);
            GrowFor(sheet, target);
            for (var r = 0; r < rows.Count; r++)
            {
                for (var c = 0; c < rows[r].Count; c++)
                {
                    if (IsCovered(sheet, at.Row + r, at.Col + c))
                    {
                        continue;
                    }
                    // Pasted text is never taken for a formula: it may come from anywhere.
                    var cell = Read(sheet, at.Row + r, at.Col + c, rows[r][c], false);
                    Book.Put(sheet, at.Row + r, at.Col + c, cell);
                    Refit(sheet, at.Row + r, cell);
                }
            }
            locks?.Invoke();
        });
        return target;
    }
}
