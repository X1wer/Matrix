// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Editing;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Macros;

/// <summary>
/// Knows which cells were written since a recording (or its playing) began. A list the steps themselves are just making is
/// no list to be followed: "one, two, three" typed below each other goes into the same three cells again.
/// </summary>
internal sealed class FreshCells
{
    // Cells never change, they are only replaced; so each of them is known by itself, wherever it is moved to.
    private readonly HashSet<Cell> _fresh = new(ReferenceEqualityComparer.Instance);

    /// <summary>Whether what is written over counts for <see cref="Overwritten"/>.</summary>
    public bool Counts { get; set; }

    /// <summary>How many cells that held something of the user's hold something else now.</summary>
    public int Overwritten { get; private set; }

    public void Put(Cell? old, Cell? now)
    {
        var was = HasContent(old);
        if (old is not null && now is not null && ReferenceEquals(old.Formula, now.Formula) && old.Constant.Equals(now.Constant))
        {
            // Only the format is another one.
            if (_fresh.Contains(old))
            {
                _fresh.Add(now);
            }
            return;
        }
        // A formula that follows moved cells is still the same to the user.
        if (Counts && was && !_fresh.Contains(old!) && !(old!.Formula is not null && now?.Formula is not null))
        {
            Overwritten++;
        }
        if (now is not null && !(old?.Formula is not null && now.Formula is not null && !_fresh.Contains(old)))
        {
            _fresh.Add(now);
        }
    }

    private static bool HasContent(Cell? cell) => cell is not null && (cell.Formula is not null || !cell.Constant.IsEmpty);

    /// <summary>
    /// The list with (or right above) a cell, as far as something stands in it; null when there is none to speak of, or
    /// when all of it is new.
    /// </summary>
    public Area? ListAt(Editor editor, Sheet sheet, int row, int col)
    {
        if (!sheet.IsWorksheet || sheet.UsedArea is var used && (row > used.Row2 + 1 || col > used.Col2 + 1))
        {
            return null;
        }
        var area = editor.ListAt(sheet, Area.Of(row, col)).Area;
        bool Empty(Area a) => !editor.Book.Calculator.ValuesIn(sheet, a).Any();
        while (area.Rows > 1 && Empty(area with { Row1 = area.Row2 }))
        {
            area = area with { Row2 = area.Row2 - 1 };
        }
        while (area.Cols > 1 && Empty(area with { Col1 = area.Col2 }))
        {
            area = area with { Col2 = area.Col2 - 1 };
        }
        return area.Rows > 1 && sheet.Cells.In(area).Any(c => HasContent(c.Cell) && !_fresh.Contains(c.Cell)) ? area : null;
    }

    /// <summary>
    /// How cells follow a list that is so much longer (or shorter) and wider now: what ends where the list ends goes on
    /// to its new end, what stands below it stays below it, and what is as wide as the list stays so.
    /// </summary>
    public static (int Top, int Bottom, int Right) Follow(Area cells, Area list, int longer, int wider)
    {
        int top = 0, bottom = 0, right = 0;
        if (!cells.IsWholeCols && cells.Row1 >= list.Row1 && cells.Row1 <= list.Row2 + 1 && cells.Row2 >= list.Row2 && cells.Col1 <= list.Col2 && cells.Col2 >= list.Col1)
        {
            bottom = longer;
            top = cells.Row1 >= list.Row2 && cells.Row1 > list.Row1 ? longer : 0;
        }
        if (!cells.IsWholeRows && list.Cols > 1 && cells.Col1 == list.Col1 && cells.Col2 == list.Col2 && (cells.IsWholeCols || cells.Row1 >= list.Row1 && cells.Row1 <= list.Row2 + 1))
        {
            right = wider;
        }
        return (top, bottom, right);
    }

    /// <summary>Whether cells would go along with a list at all.</summary>
    public static bool Concerns(Area cells, Area list) => Follow(cells, list, 1, 1) != default;
}
