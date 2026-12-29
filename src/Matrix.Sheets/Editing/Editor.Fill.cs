// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Formats;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Editing;

public sealed partial class Editor
{
    /// <summary>The lists of words the user has made, for filling; they belong to the program and not to the workbook.</summary>
    public IReadOnlyList<string[]> OwnLists { get; set; } = [];

    /// <summary>The list of one's own that some cells go on in; null when they are something else.</summary>
    private string[]? OwnListOf(Sheet sheet, Area source)
    {
        if (OwnLists.Count == 0 || source.Count > 1000)
        {
            return null;
        }
        var words = sheet.Cells.In(source).Where(x => x.Cell is { Formula: null, Constant.IsText: true }).Select(x => x.Cell.Constant.Text).ToList();
        return words.Count == 0 ? null : OwnLists.FirstOrDefault(l => words.Exists(w => l.Contains(w, StringComparer.OrdinalIgnoreCase)));
    }

    /// <summary>
    /// Fills an area from the cells it was dragged out of: numbers and dates go on in their steps, "Week 1" becomes
    /// "Week 2", months and days follow each other, formulas are copied.
    /// </summary>
    /// <param name="sheet">The sheet.</param>
    /// <param name="source">The cells given.</param>
    /// <param name="target">The larger area, the source included.</param>
    /// <param name="copyOnly">Repeats the cells as they are.</param>
    public void Fill(Sheet sheet, Area source, Area target, bool copyOnly = false) => Fill(sheet, source, target, copyOnly ? FillHow.Copy : FillHow.Usual);

    /// <summary>Fills an area from some of its cells in one of many ways.</summary>
    /// <param name="sheet">The sheet.</param>
    /// <param name="source">The cells given.</param>
    /// <param name="target">The larger area, the source included.</param>
    /// <param name="how">How they go on.</param>
    /// <param name="overHidden">Rows a filter hides are filled like the others.</param>
    internal void Fill(Sheet sheet, Area source, Area target, FillHow how, bool overHidden)
    {
        if (source == target)
        {
            return;
        }
        using var note = Note(sheet, target, () => new FillStep(source, how == FillHow.Copy) { How = how is FillHow.Usual or FillHow.Copy ? null : how, Words = how is FillHow.Copy or FillHow.Formats ? null : OwnListOf(sheet, source) });
        var down = target.Row2 > source.Row2;
        var up = target.Row1 < source.Row1;
        var right = target.Col2 > source.Col2;
        var vertical = down || up;
        var area = down ? target with { Row1 = source.Row2 + 1 } : up ? target with { Row2 = source.Row1 - 1 } : right ? target with { Col1 = source.Col2 + 1 } : target with { Col2 = source.Col1 - 1 };
        CheckCells(sheet, area, how != FillHow.Formats);
        CheckMerges(sheet, area);
        if (area.Count > 3_000_000)
        {
            throw new EditRefusedException("refused.tooMany");
        }
        var backwards = up || !vertical && !right;
        Do("undo.fill", sheet, target, () =>
        {
            Tell(sheet, [area]);
            if (how != FillHow.Formats)
            {
                GrowFor(sheet, area);
            }
            var locks = LocksOf(sheet, [area]);
            // What a filter hides keeps what it has; the series goes on with the next row that is to be seen.
            var shown = overHidden ? [area] : WithoutFiltered(sheet, [area]);
            // Merged cells that are filled with copies of merged cells are parted first.
            var staysMerged = !sheet.Merges.Any(source.Contains);
            var skipped = shown.Count == 1 && shown[0] == area ? null : Enumerable.Range(area.Row1, area.Rows).Except(shown.SelectMany(a => Enumerable.Range(a.Row1, a.Rows))).ToHashSet();
            for (var line = vertical ? source.Col1 : source.Row1; line <= (vertical ? source.Col2 : source.Row2); line++)
            {
                var n = vertical ? source.Rows : source.Cols;
                var given = Enumerable.Range(0, n).Select(i => vertical ? (Row: source.Row1 + i, Col: line) : (Row: line, Col: source.Col1 + i)).Select(p => (p.Row, p.Col, Cell: Seen(sheet, p.Row, p.Col), Style: sheet.StyleAt(p.Row, p.Col))).ToArray();
                var series = how is FillHow.Copy or FillHow.Formats ? null : new FillSeries(Book, how, [.. given.Select(g => (g.Cell, g.Style))], OwnLists);
                var count = vertical ? area.Rows : area.Cols;
                if (!vertical && skipped?.Contains(line) == true)
                {
                    continue;
                }
                var left = 0;
                for (var k = 0; k < count; k++)
                {
                    // Counted from the first given cell on; before it the numbers are negative.
                    var place = backwards ? -1 - k : n + k;
                    var (row, col) = vertical ? (source.Row1 + place, line) : (line, source.Col1 + place);
                    if (vertical && skipped?.Contains(row) == true)
                    {
                        left++;
                        continue;
                    }
                    if (staysMerged && IsCovered(sheet, row, col))
                    {
                        continue;
                    }
                    var index = backwards ? place + left : place - left;
                    var from = given[(index % n + n) % n];
                    if (how == FillHow.Formats)
                    {
                        if (sheet.StyleAt(row, col) != from.Style)
                        {
                            Book.Put(sheet, row, col, sheet.Cells.Get(row, col) is { } there ? Restyled(there, from.Style) : new Cell(CellValue.Empty, null, from.Style));
                        }
                        continue;
                    }
                    var style = how == FillHow.Values ? sheet.StyleAt(row, col) : from.Style;
                    Book.Put(sheet, row, col, series?.At(index) is { } v ? new Cell(v, null, style) : Copy(from.Cell, style));
                }
                if (vertical && how != FillHow.Formats)
                {
                    for (var k = 0; k < count; k++)
                    {
                        var index = backwards ? -1 - k : n + k;
                        Refit(sheet, source.Row1 + index, sheet.Cells.Get(source.Row1 + index, line));
                    }
                }
            }
            if (locks is not null)
            {
                // Rules, lists to choose from and merged cells do not come along on a protected sheet.
                locks();
                return;
            }
            if (how == FillHow.Values)
            {
                return;
            }
            FillRules(sheet, source, area);
            if (how != FillHow.Formats)
            {
                FillChecks(sheet, source, area);
                CopySparks(sheet.Xml, source, sheet, p => RuleEdit.Repeat(new Area(p.Row - source.Row1, p.Col - source.Col1, p.Row - source.Row1, p.Col - source.Col1), source.Rows, source.Cols, source.TopLeft, area).Select(a => a.TopLeft), _ => false);
            }
            // Merged cells in the source are repeated as well.
            var merges = sheet.Merges.Where(source.Contains).ToList();
            if (merges.Count > 0)
            {
                var more = new List<Area>(sheet.Merges.Where(m => !m.Overlaps(area)));
                int step = vertical ? source.Rows : source.Cols, times = (vertical ? area.Rows : area.Cols) / step;
                for (var t = 1; t <= times; t++)
                {
                    more.AddRange(merges.Select(m => m.Move(vertical ? (backwards ? -t : t) * step : 0, vertical ? 0 : (backwards ? -t : t) * step)).Where(m => !IsInTable(sheet, m)));
                }
                Book.SetMerges(sheet, more);
            }
        });
    }

    public void Fill(Sheet sheet, Area source, Area target, FillHow how) => Fill(sheet, source, target, how, false);

    /// <summary>A cell's content for another place: relative references move along.</summary>
    private static Cell? Copy(Cell? cell, int style) =>
        cell is null ? style == 0 ? null : new Cell(CellValue.Empty, null, style)
            : cell.Formula is not { } f ? new Cell(cell.Constant, null, style, cell.Extra)
            : f.Tree is null || f.Kind == FormulaKind.DataTable || f.Kind == FormulaKind.Array && f.ArrayArea is { IsSingle: false } ? new Cell(f.Result, null, style)
            : new Cell(CellValue.Empty, f.Copy(f.Tree, f.Kind == FormulaKind.Array ? null : f.ArrayArea), style);

    // ---- Quick sums ----

    /// <summary>The formula the Σ button offers for a cell: the sum of the numbers right above it, or to its left.</summary>
    public string? SumFormula(Sheet sheet, int row, int col, string function = "SUM")
    {
        bool Number(int r, int c) => sheet.ValueAt(r, c).IsNumber;
        Area? area = null;
        var r0 = row - 1;
        while (r0 >= 0 && sheet.ValueAt(r0, col).IsEmpty && row - r0 < 3)
        {
            r0--;
        }
        if (r0 >= 0 && Number(r0, col))
        {
            var top = r0;
            while (top > 0 && Number(top - 1, col))
            {
                top--;
            }
            area = new Area(top, col, row - 1, col);
        }
        else if (col > 0 && Number(row, col - 1))
        {
            var left = col - 1;
            while (left > 0 && Number(row, left - 1))
            {
                left--;
            }
            area = new Area(row, left, row, col - 1);
        }
        if (area is not { } a)
        {
            return null;
        }
        var name = FunctionTable.Find(function, false)!;
        return $"={(Hungarian ? name.Hungarian : name.Name)}({A1.Range(a)})";
    }
}
