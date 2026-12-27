// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Editing;

public sealed partial class Editor
{
    /// <summary>The cells with their formats for programs that take tables (Word, mail, Excel); null when there are too many.</summary>
    public string? CopyHtml(Sheet sheet, Area area)
    {
        var used = area.Intersect(sheet.UsedArea) is { } u ? area.IsWholeCols || area.IsWholeRows ? u : area : area;
        return HtmlTable.Write(sheet, used, (r, c) => Shown(sheet, r, c));
    }

    /// <summary>Puts in a table from another program or a page: texts, numbers and simple formats, never a formula.</summary>
    public Area PasteTable(Sheet sheet, CellPos at, HtmlTable table)
    {
        var target = new Area(at.Row, at.Col, at.Row + table.Rows - 1, at.Col + table.Cols - 1);
        if (target.Row2 >= A1.MaxRows || target.Col2 >= A1.MaxCols)
        {
            throw new EditRefusedException("refused.pasteEdge");
        }
        CheckCells(sheet, target);
        if (sheet.Merges.Any(m => m.Overlaps(target) && !target.Contains(m)))
        {
            throw new EditRefusedException("refused.mergeOverlap");
        }
        Do("undo.paste", sheet, target, () =>
        {
            var locks = LocksOf(sheet, [target]);
            GrowFor(sheet, target);
            var merges = sheet.Merges.Where(m => !target.Contains(m)).ToList();
            var taken = new List<Area>();
            DropLinks(sheet, [target]);
            foreach (var (r, c, old) in sheet.Cells.In(target).ToList())
            {
                Book.Put(sheet, r, c, null);
            }
            foreach (var cell in table.Cells)
            {
                int row = at.Row + cell.Row, col = at.Col + cell.Col;
                var now = CellFrom(sheet, row, col, cell);
                Book.Put(sheet, row, col, now);
                Refit(sheet, row, now);
                var area = new Area(row, col, Math.Min(row + cell.Rows - 1, target.Row2), Math.Min(col + cell.Cols - 1, target.Col2));
                if (!area.IsSingle && !taken.Exists(area.Overlaps) && !Book.Tables.Any(t => t.Sheet == sheet && t.Area.Overlaps(area)))
                {
                    taken.Add(area);
                }
            }
            if (!IsGuarded(sheet))
            {
                merges.AddRange(taken);
            }
            if (!merges.SequenceEqual(sheet.Merges))
            {
                Book.SetMerges(sheet, merges);
            }
            locks?.Invoke();
        });
        return target;
    }

    private Cell CellFrom(Sheet sheet, int row, int col, HtmlCell from)
    {
        Cell cell;
        var change = from.Style;
        if (change.Format == "@")
        {
            cell = new Cell(from.Text.Length == 0 ? CellValue.Empty : from.Text, null, sheet.StyleAt(row, col));
        }
        else
        {
            // Pasted text is never taken for a formula: it may come from anywhere.
            cell = Read(sheet, row, col, from.Text, false);
            if (from.Number is { } number && !Book.Styles[cell.Style].QuotePrefix)
            {
                cell = new Cell(number, null, cell.Style);
            }
            else if (!cell.Constant.IsNumber)
            {
                change = change with { Format = null };
            }
            else if (change.Format is not null && Book.Styles[cell.Style].Format != "General" && from.Number is null)
            {
                // The way it was written tells more here than a format meant for another language.
                change = change with { Format = null };
            }
        }
        // Numbers stand on the right, texts on the left, TRUE and FALSE in the middle by themselves.
        if (change.HAlign is { } align && align == (cell.Constant.IsNumber ? HAlign.Right : cell.Constant.IsText ? HAlign.Left : cell.Constant.IsEmpty ? align : HAlign.Center))
        {
            change = change with { HAlign = null };
        }
        return change == new StyleChange() ? cell : cell.WithStyle(Book.Styles.With(cell.Style, change));
    }
}
