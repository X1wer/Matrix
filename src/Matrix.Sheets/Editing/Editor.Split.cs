// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Files;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Editing;

/// <summary>How the texts of a column are taken apart.</summary>
public sealed record SplitPlan
{
    /// <summary>Each of these letters divides.</summary>
    public string Marks { get; init; } = " ";

    /// <summary>A longer mark, such as " - ".</summary>
    public string Other { get; init; } = "";

    /// <summary>Several marks next to each other are taken for one.</summary>
    public bool Merge { get; init; } = true;

    /// <summary>Only the first mark divides: the family name and all the rest.</summary>
    public bool FirstOnly { get; init; }

    /// <summary>The parts of a text, without the spaces around them.</summary>
    public List<string> Parts(string text)
    {
        var parts = new List<string>();
        var start = 0;
        for (var i = 0; i < text.Length && !(FirstOnly && parts.Count > 0);)
        {
            var length = Other.Length > 0 && string.CompareOrdinal(text, i, Other, 0, Other.Length) == 0 ? Other.Length : Marks.Contains(text[i]) || text[i] == (char)160 && Marks.Contains(' ') ? 1 : 0;
            if (length == 0)
            {
                i++;
                continue;
            }
            var part = text[start..i].Trim();
            if (part.Length > 0 || !Merge)
            {
                parts.Add(part);
            }
            i += length;
            start = i;
        }
        var rest = text[start..].Trim();
        if (rest.Length > 0 || !Merge || parts.Count == 0)
        {
            parts.Add(rest);
        }
        return parts;
    }
}

/// <summary>What taking a column apart would give.</summary>
/// <param name="List">The list the column is in.</param>
/// <param name="Column">The cells with the texts.</param>
/// <param name="Rows">The parts of each row.</param>
/// <param name="Columns">How many columns they need.</param>
/// <param name="IsFree">The cells to the right are empty.</param>
public sealed record SplitResult(ListPlace List, Area Column, IReadOnlyList<List<string>> Rows, int Columns, bool IsFree);

public sealed partial class Editor
{
    /// <summary>The column whose texts are meant: the selected one, or the one the cell is in, as far as the list goes.</summary>
    public (ListPlace List, Area Column) SplitColumnFor(Sheet sheet, Area selection)
    {
        if (selection.Rows > 1 && !selection.IsWholeCols && sheet.MergeAt(selection.Row1, selection.Col1) != selection)
        {
            var one = selection with { Col2 = selection.Col1 };
            var whole = ListAt(sheet, Area.Of(selection.Row1, selection.Col1));
            // Of a list with its header the header is not taken apart.
            var header = whole.Header && one.Row1 == whole.Area.Row1;
            var list = new ListPlace(sheet, one with { Row1 = header ? one.Row1 : Math.Max(0, one.Row1) }, header);
            return (header ? list : list with { Header = false }, list.Data);
        }
        var around = ListAt(sheet, Area.Of(selection.IsWholeCols ? FirstFilled(sheet, selection.Col1) : selection.Row1, selection.Col1));
        return (around, around.Data with { Col1 = selection.Col1, Col2 = selection.Col1 });
    }

    private int FirstFilled(Sheet sheet, int col) => Book.Calculator.ValuesIn(sheet, new Area(0, col, A1.MaxRows - 1, col)).Select(v => v.Row).FirstOrDefault();

    public SplitResult PreviewSplit(ListPlace list, Area column, SplitPlan plan)
    {
        var sheet = list.Sheet;
        var rows = Enumerable.Range(column.Row1, column.Rows).Select(r => TextToSplit(sheet, r, column.Col1)).Select(t => t.Trim().Length == 0 ? [] : plan.Parts(t)).ToList();
        var columns = Math.Max(1, rows.Select(r => r.Count).DefaultIfEmpty(1).Max());
        var right = new Area(column.Row1 - (list.Header ? 1 : 0), column.Col1 + 1, column.Row2, Math.Min(A1.MaxCols - 1, column.Col1 + columns - 1));
        return new SplitResult(list, column, rows, columns, columns == 1 || column.Col1 + columns - 1 < A1.MaxCols && IsFree(sheet, right));
    }

    /// <summary>A number is taken as it is typed: the spaces and the "Ft" of its format are not in it.</summary>
    private string TextToSplit(Sheet sheet, int row, int col) => sheet.Cells.Get(row, col) is { Formula: null, Constant.IsNumber: true } ? EditText(sheet, row, col) : Shown(sheet, row, col);

    /// <summary>
    /// Takes the texts of a column apart: the first part stays in the cell, the others go to the right. Where something
    /// stands already, new columns are put in if that is asked for.
    /// </summary>
    public Area SplitText(ListPlace list, Area column, SplitPlan plan, bool insert)
    {
        var sheet = list.Sheet;
        using var note = Note(sheet, column, () => new SplitStep(plan, list.Area, list.Header, insert));
        CheckCells(sheet, column);
        var result = PreviewSplit(list, column, plan);
        if (result.Columns < 2)
        {
            throw new EditRefusedException("refused.splitNothing");
        }
        if (sheet.Cells.In(column).FirstOrDefault(c => c.Cell.Formula is not null) is { Cell: not null } formula)
        {
            throw new EditRefusedException("refused.splitFormula", A1.Cell(formula.Row, formula.Col));
        }
        if (sheet.Merges.Any(m => m.Overlaps(column)))
        {
            throw new EditRefusedException("refused.listMerged");
        }
        if (!result.IsFree && !insert)
        {
            throw new EditRefusedException("refused.splitRight");
        }
        var target = column with { Col2 = column.Col1 + result.Columns - 1 };
        if (target.Col2 >= A1.MaxCols)
        {
            throw new EditRefusedException("refused.pasteEdge");
        }
        Do("undo.split", sheet, target, () =>
        {
            if (!result.IsFree)
            {
                Restructure(new StructureEdit(sheet, false, column.Col1 + 1, result.Columns - 1), "undo.split");
            }
            var header = column.Row1 - 1;
            var name = list.Header ? Shown(sheet, header, column.Col1).Trim() : "";
            GrowFor(sheet, name.Length > 0 ? target with { Row1 = header } : target);
            for (var i = 0; i < result.Rows.Count; i++)
            {
                var parts = result.Rows[i];
                var row = column.Row1 + i;
                // The first part may get a format of its own; the others look like the cell they come from.
                var given = Book.Styles.With(sheet.StyleAt(row, column.Col1), new StyleChange { QuotePrefix = false });
                for (var c = 0; c < result.Columns && parts.Count > 0; c++)
                {
                    var here = sheet.Cells.Get(row, column.Col1 + c);
                    if (parts.Count == 1 && c == 0)
                    {
                        // Nothing to take apart here, so the cell stays as it is.
                        continue;
                    }
                    var look = c == 0 ? here?.Style ?? 0 : given;
                    Book.Put(sheet, row, column.Col1 + c, c < parts.Count ? TextValue.Cell(Book, parts[c], look) : new Cell(CellValue.Empty, null, look));
                }
            }
            for (var c = 1; c < result.Columns && name.Length > 0; c++)
            {
                Book.Put(sheet, header, column.Col1 + c, new Cell($"{name} {c + 1}", null, sheet.StyleAt(header, column.Col1)));
            }
        });
        return target;
    }
}
