// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Common.Files;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Files;

/// <summary>
/// Compares a written file with the workbook it was made from while it is read back: cell by cell, so that no second workbook has
/// to stand beside the first one in memory.
/// </summary>
internal sealed class SheetCheck(Workbook book)
{
    private Sheet _sheet = null!;
    private StyleTable _written = null!;
    private IEnumerator<(int Row, RowData Data)> _rows = null!;
    private bool _isLeft;
    private int _last;

    /// <summary>For the formats of the written file: the one of the workbook it was found equal to last.</summary>
    private int[] _equal = [];

    /// <summary>The next sheet is read, or the same one once more.</summary>
    public void Begin(Sheet copy)
    {
        var at = copy.Book.Sheets.IndexOf(copy);
        if (at >= book.Sheets.Count || book.Sheets[at] is not { IsWorksheet: true } sheet || sheet.Name != copy.Name)
        {
            throw new SaveCheckException("sheet \"" + copy.Name + "\" differs");
        }
        _sheet = sheet;
        _written = copy.Book.Styles;
        if (_equal.Length != _written.Count)
        {
            _equal = new int[_written.Count];
            Array.Fill(_equal, -1);
        }
        _rows = sheet.Cells.Rows().Where(r => r.Data.Count > 0).GetEnumerator();
        _isLeft = _rows.MoveNext();
        _last = -1;
    }

    /// <summary>The cells of the next row of the file.</summary>
    public void Row(int row, ReadOnlySpan<int> cols, ReadOnlySpan<Cell> cells)
    {
        Common.Editing.StopSign.Look();
        if (cols.Length == 0)
        {
            return;
        }
        if (row <= _last)
        {
            // Allowed, but then they cannot be compared in passing.
            throw new UnusualSheetException();
        }
        _last = row;
        if (_isLeft && _rows.Current.Row < row)
        {
            throw Differs(_rows.Current.Row, _rows.Current.Data.ColAt(0), "is missing");
        }
        RowData? own = null;
        if (_isLeft && _rows.Current.Row == row)
        {
            own = _rows.Current.Data;
            _isLeft = _rows.MoveNext();
        }
        var next = 0;
        for (var i = 0; i < cols.Length; i++)
        {
            var col = cols[i];
            if (i > 0 && col <= cols[i - 1])
            {
                throw new UnusualSheetException();
            }
            if (own is not null && next < own.Count && own.ColAt(next) < col)
            {
                throw Differs(row, own.ColAt(next), "is missing");
            }
            var cell = own is not null && next < own.Count && own.ColAt(next) == col ? own.CellAt(next++) : null;
            if (cell is null or { IsBlank: true } && _sheet.Spills.Count > 0 && _sheet.Spills.ContainsKey(Sheet.Key(row, col)))
            {
                // It shows a result of an array formula that stands in another cell. A file may leave the result out (then it was so before, too).
                if (!Same(cell?.Style ?? 0, cells[i].Style) || !cells[i].Constant.IsEmpty && !XlsxWriter.SameValue(_sheet.ValueAt(row, col), cells[i].Constant))
                {
                    throw Differs(row, col, "differs");
                }
                continue;
            }
            if (cell is null)
            {
                throw Differs(row, col, "is new");
            }
            if (!Same(cell, cells[i], row, col))
            {
                throw Differs(row, col, "differs");
            }
        }
        if (own is not null && next < own.Count)
        {
            throw Differs(row, own.ColAt(next), "is missing");
        }
    }

    /// <summary>The sheet is at its end.</summary>
    public void End()
    {
        if (_isLeft)
        {
            throw Differs(_rows.Current.Row, _rows.Current.Data.ColAt(0), "is missing");
        }
    }

    private SaveCheckException Differs(int row, int col, string how) => new($"cell {_sheet.Name}!{A1.Cell(row, col)} {how}");

    private bool Same(int own, int written)
    {
        ref var known = ref _equal[written];
        if (known == own)
        {
            return true;
        }
        if (book.Styles[own] != _written[written])
        {
            return false;
        }
        known = own;
        return true;
    }

    private bool Same(Cell a, Cell b, int row, int col)
    {
        if (!Same(a.Style, b.Style) || a.Formula is null != b.Formula is null)
        {
            return false;
        }
        if (a.Formula is { } f)
        {
            return f.Kind == b.Formula!.Kind && f.FileText(row, col) == b.Formula.FileText(row, col);
        }
        return XlsxWriter.SameValue(a.Constant, b.Constant);
    }
}
