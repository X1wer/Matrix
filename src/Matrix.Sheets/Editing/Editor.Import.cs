// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Editing;

public sealed partial class Editor
{
    /// <summary>Reads a text file into a new sheet at the end.</summary>
    public Sheet Import(TextImport import, ImportPlan plan, string sheetName)
    {
        CheckStructure();
        var sheet = new Sheet(Book, FreeName(sheetName)) { SheetId = NextSheetId, Changed = true };
        Do("undo.import", sheet, Area.Of(0, 0), () =>
        {
            Book.InsertSheet(Book.Sheets.Count, sheet);
            Pour(sheet, import, plan);
        });
        return sheet;
    }

    /// <summary>Reads the file into its sheet once more, in another way; whatever is on the sheet makes room for it.</summary>
    public void ImportAgain(Sheet sheet, TextImport import, ImportPlan plan)
    {
        CheckCells(sheet, Area.Whole);
        Do("undo.import", sheet, Area.Of(0, 0), () =>
        {
            foreach (var (row, col, _) in sheet.Cells.In(Area.Whole).ToList())
            {
                Book.Put(sheet, row, col, null);
            }
            if (import.IsPage)
            {
                foreach (var row in sheet.Cells.Rows().Where(r => r.Data.Props.Hidden).Select(r => r.Row).ToList())
                {
                    Book.PutRow(sheet, row, sheet.Cells.Props(row).WithHidden(false));
                }
                Book.SetMerges(sheet, []);
            }
            Pour(sheet, import, plan);
        });
    }

    private void Pour(Sheet sheet, TextImport import, ImportPlan plan)
    {
        foreach (var (row, col, cell) in import.Cells(Book, plan))
        {
            Book.Put(sheet, row, col, cell);
        }
        if (sheet.Columns.Count > 0)
        {
            Book.PutColumns(sheet, 0, A1.MaxCols - 1, c => c with { Width = null, CustomWidth = false, Hidden = false });
        }
        var (merges, hidden, columns) = import.Shape(plan);
        if (merges.Count > 0)
        {
            Book.SetMerges(sheet, merges);
        }
        foreach (var row in hidden)
        {
            Book.PutRow(sheet, row, sheet.Cells.Props(row).WithHidden(true));
        }
        foreach (var span in Csv.Columns(Csv.Widths(Book, sheet), columns))
        {
            Book.PutColumns(sheet, span.First, span.Last, c => c with { Width = span.Width, Hidden = span.Hidden });
        }
    }
}
