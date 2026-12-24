// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Model;

namespace Matrix.Sheets.UI.Grid;

/// <summary>Where the user is on a sheet: the selection, what is scrolled to the top left, and the zoom.</summary>
public sealed class SheetPlace
{
    public SheetPlace(Sheet sheet)
    {
        Sheet = sheet;
        Zoom = sheet.IsWorksheet ? sheet.Zoom : 1;
        Active = sheet.IsWorksheet ? sheet.ActiveCell : default;
        Areas = [WithMerge(Active)];
        Anchor = Lead = Active;
        var first = sheet.IsWorksheet ? sheet.ViewTopLeft : default;
        Top = Math.Max(first.Row, sheet.FrozenRows);
        Left = Math.Max(first.Col, sheet.FrozenCols);
    }

    public Sheet Sheet { get; }

    /// <summary>The cell typing goes into.</summary>
    public CellPos Active { get; private set; }

    /// <summary>Selected areas; the last one is being changed by Shift.</summary>
    public IReadOnlyList<Area> Areas { get; private set; }

    public CellPos Anchor { get; private set; }

    /// <summary>The corner opposite to the anchor: it moves when the selection grows.</summary>
    public CellPos Lead { get; private set; }

    /// <summary>First row and column under and beside the frozen ones.</summary>
    public int Top { get; set; }

    public int Left { get; set; }

    public double Zoom { get; set; }

    public Area Area => Areas[^1];

    public event Action? Changed;

    private Area WithMerge(CellPos p) => Sheet.MergeAt(p.Row, p.Col) ?? Area.Of(p.Row, p.Col);

    /// <summary>Makes an area large enough to hold every merged cell it touches.</summary>
    public Area Grow(Area a)
    {
        if (a.IsWholeCols || a.IsWholeRows)
        {
            return a;
        }
        for (var again = true; again;)
        {
            again = false;
            foreach (var m in Sheet.Merges)
            {
                if (m.Overlaps(a) && !a.Contains(m))
                {
                    a = a.Union(m);
                    again = true;
                }
            }
        }
        return a;
    }

    /// <summary>Selects one cell (with "add": besides what is selected already).</summary>
    public void Go(int row, int col, bool add = false)
    {
        var p = new CellPos(Math.Clamp(row, 0, A1.MaxRows - 1), Math.Clamp(col, 0, A1.MaxCols - 1));
        if (Sheet.MergeAt(p.Row, p.Col) is { } m)
        {
            p = m.TopLeft;
        }
        Active = Anchor = Lead = p;
        Areas = add ? [.. Areas, WithMerge(p)] : [WithMerge(p)];
        Changed?.Invoke();
    }

    /// <summary>Selects an area; the active cell is its first, unless given.</summary>
    public void Select(Area area, CellPos? active = null, bool add = false)
    {
        Active = active ?? area.TopLeft;
        Anchor = Active;
        Lead = new CellPos(Active.Row == area.Row2 ? area.Row1 : area.Row2, Active.Col == area.Col2 ? area.Col1 : area.Col2);
        var grown = Grow(area);
        Areas = add ? [.. Areas, grown] : [grown];
        Changed?.Invoke();
    }

    /// <summary>Stretches the last area from its anchor to a cell.</summary>
    public void ExtendTo(int row, int col)
    {
        Lead = new CellPos(Math.Clamp(row, 0, A1.MaxRows - 1), Math.Clamp(col, 0, A1.MaxCols - 1));
        var a = Area.Between(Anchor, Lead);
        var last = Area;
        if (last.IsWholeRows)
        {
            a = a with { Col1 = 0, Col2 = A1.MaxCols - 1 };
        }
        else if (last.IsWholeCols)
        {
            a = a with { Row1 = 0, Row2 = A1.MaxRows - 1 };
        }
        Areas = [.. Areas.Take(Areas.Count - 1), Grow(a)];
        Changed?.Invoke();
    }

    /// <summary>Whole columns or rows from the anchor to this one.</summary>
    public void ExtendLine(bool rows, int to)
    {
        Lead = rows ? new CellPos(to, A1.MaxCols - 1) : new CellPos(A1.MaxRows - 1, to);
        var a = rows ? new Area(Math.Min(Anchor.Row, to), 0, Math.Max(Anchor.Row, to), A1.MaxCols - 1) : new Area(0, Math.Min(Anchor.Col, to), A1.MaxRows - 1, Math.Max(Anchor.Col, to));
        Areas = [.. Areas.Take(Areas.Count - 1), a];
        Changed?.Invoke();
    }

    /// <summary>Moves the active cell inside the selection (Enter and Tab); false when the selection is one cell.</summary>
    public bool Step(bool down, bool back)
    {
        var total = Areas.Sum(a => a.Count);
        if (Areas.Count == 1 && WithMerge(Areas[0].TopLeft) == Areas[0])
        {
            return false;
        }
        for (var tries = 0; tries < Math.Min(total, 5000); tries++)
        {
            var i = Areas.ToList().FindIndex(x => x.Contains(Active));
            var a = Areas[Math.Max(0, i)];
            var (r, c) = (Active.Row, Active.Col);
            var by = back ? -1 : 1;
            if (down)
            {
                r += by;
                if (r > a.Row2 || r < a.Row1)
                {
                    r = back ? a.Row2 : a.Row1;
                    c += by;
                }
            }
            else
            {
                c += by;
                if (c > a.Col2 || c < a.Col1)
                {
                    c = back ? a.Col2 : a.Col1;
                    r += by;
                }
            }
            if (!a.Contains(r, c))
            {
                a = Areas[(i + by + Areas.Count) % Areas.Count];
                (r, c) = back ? (a.Row2, a.Col2) : (a.Row1, a.Col1);
            }
            Active = new CellPos(r, c);
            if ((Sheet.MergeAt(r, c) is not { } m || m.TopLeft == Active) && !Sheet.Cells.Props(r).Hidden && Sheet.ColumnAt(c)?.Hidden != true)
            {
                break;
            }
        }
        Changed?.Invoke();
        return true;
    }

    /// <summary>After rows or cells have gone: the selection stays, but merged cells may be different.</summary>
    public void Refresh()
    {
        if (Areas.Count == 1 && Areas[0].Count <= 1 || Areas.Count == 1 && Areas[0].TopLeft == Active && Areas[0] != WithMerge(Active) && Anchor == Lead)
        {
            Areas = [WithMerge(Active)];
        }
        Changed?.Invoke();
    }
}
