// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Model;

namespace Matrix.Sheets.UI;

/// <summary>"What if": tables that take long, and room for new ones.</summary>
public sealed partial class WorkbookViewModel
{
    /// <summary>Works out the "what if" tables that have fallen behind; the user can call it off.</summary>
    internal bool CatchUpTables()
    {
        if (!Do(Editor.CatchUpTables, cells: Matrix.Sheets.Model.Workbook.Many + 1L))
        {
            return false;
        }
        ContentChanged?.Invoke();
        OnPlaceChanged();
        return true;
    }

    /// <summary>The first cell of a place beside everything a sheet holds, with an empty column in between; below it when there is no room to the right.</summary>
    internal CellPos PlaceBeside(Sheet sheet, int cols)
    {
        var used = sheet.UsedArea;
        var room = SheetView.Grid.RoomOf(sheet);
        // What lies over the cells, a chart for example, is something as well.
        var places = PicturesOf(sheet).Select(p => room.PlaceOf(room.RectOf(p.Drawing)).To).ToList();
        int right = places.Select(p => p.Col).Append(used.Col2).Max() + 2, below = places.Select(p => p.Row).Append(used.Row2).Max() + 2;
        return right + cols <= A1.MaxCols ? new CellPos(used.Row1, right) : new CellPos(Math.Min(below, A1.MaxRows - 1), used.Col1);
    }
}
