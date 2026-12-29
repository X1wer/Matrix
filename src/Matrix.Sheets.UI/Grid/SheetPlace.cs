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
        if (sheet.IsWorksheet)
        {
            foreach (var kind in Enum.GetValues<ViewKind>())
            {
                if (sheet.ZoomIn(kind) is { } zoom)
                {
                    _zooms[kind] = zoom;
                }
            }
        }
        Active = sheet.IsWorksheet ? sheet.ActiveCell : default;
        Areas = [WithMerge(Active)];
        Anchor = Lead = Active;
        if (sheet.IsWorksheet)
        {
            _cut = sheet.Cut;
            var (first, then) = (sheet.ViewTopLeft, sheet.ScrolledTo);
            (_tops[0], _lefts[0], _tops[1], _lefts[1]) = (first.Row, first.Col, then.Row, then.Col);
            (IsLow, IsRight) = _cut is null ? (true, true) : sheet.ActivePart;
        }
    }

    public Sheet Sheet { get; }

    /// <summary>The cell typing goes into.</summary>
    public CellPos Active { get; private set; }

    /// <summary>Selected areas; the last one is being changed by Shift.</summary>
    public IReadOnlyList<Area> Areas { get; private set; }

    public CellPos Anchor { get; private set; }

    /// <summary>The corner opposite to the anchor: it moves when the selection grows.</summary>
    public CellPos Lead { get; private set; }

    /// <summary>What is scrolled to, above a cut (0) and below it (1); without a cut only the second one counts.</summary>
    private readonly int[] _tops = new int[2];

    private readonly int[] _lefts = new int[2];

    private readonly Dictionary<ViewKind, double> _zooms = [];

    /// <summary>The cut as it was when it was looked at last.</summary>
    private WindowCut? _cut;

    /// <summary>The part of a cut window that has the keyboard is the one below; without a cut there is no other.</summary>
    public bool IsLow { get; private set; } = true;

    /// <summary>It is the one at the right.</summary>
    public bool IsRight { get; private set; } = true;

    /// <summary>First row under the frozen ones, in the part that has the keyboard.</summary>
    public int Top { get => _tops[PartOf(true)]; set => _tops[PartOf(true)] = value; }

    /// <summary>First column beside the frozen ones, in the part that has the keyboard.</summary>
    public int Left { get => _lefts[PartOf(false)]; set => _lefts[PartOf(false)] = value; }

    private int PartOf(bool rows) => rows ? _cut is { Down: > 0 } && !IsLow ? 0 : 1 : _cut is { Across: > 0 } && !IsRight ? 0 : 1;

    /// <summary>The first row (or column) that is seen in a part: 0 above or left of a cut, 1 below or right of it, where everything is that is not cut.</summary>
    public int First(bool rows, int part) => rows ? _tops[part] : _lefts[part];

    public void Scroll(bool rows, int part, int to) => (rows ? _tops : _lefts)[part] = to;

    /// <summary>The active cell of every part, as it was when the keyboard left it.</summary>
    private readonly Dictionary<(bool Low, bool Right), CellPos> _left = [];

    /// <summary>Where the user was in a part before; null when never.</summary>
    public CellPos? LeftAt(bool low, bool right) => _left.TryGetValue((low, right), out var at) ? at : null;

    /// <summary>Another part gets the keyboard.</summary>
    /// <returns>Whether it is another one than before.</returns>
    public bool Enter(bool low, bool right)
    {
        (low, right) = (low || _cut is not { Down: > 0 }, right || _cut is not { Across: > 0 });
        var isOther = (low, right) != (IsLow, IsRight);
        if (isOther)
        {
            _left[(IsLow, IsRight)] = Active;
        }
        (IsLow, IsRight) = (low, right);
        return isOther;
    }

    /// <summary>The window has been cut elsewhere, or is whole again (by a button, or because that was undone): every part begins where it is wanted.</summary>
    /// <returns>For which directions the part below has yet to be told where it begins.</returns>
    public (bool Down, bool Across) Follow(WindowCut? cut)
    {
        var before = _cut;
        var (down, across) = (cut is { Down: > 0 } && before is not { Down: > 0 }, cut is { Across: > 0 } && before is not { Across: > 0 });
        // Whole again it goes on where the user was.
        if (before is { Down: > 0 } && cut is not { Down: > 0 })
        {
            _tops[1] = _tops[IsLow ? 1 : 0];
        }
        if (before is { Across: > 0 } && cut is not { Across: > 0 })
        {
            _lefts[1] = _lefts[IsRight ? 1 : 0];
        }
        if (down)
        {
            _tops[0] = _tops[1];
        }
        if (across)
        {
            _lefts[0] = _lefts[1];
        }
        _cut = cut;
        Enter(IsLow, IsRight);
        return (down, across);
    }

    /// <summary>The zoom of the way the sheet is looked at now; every one has its own.</summary>
    public double Zoom { get => ZoomIn(Kind); set => _zooms[Kind] = value; }

    private ViewKind Kind => Sheet.IsWorksheet ? Sheet.ViewAs : ViewKind.Normal;

    private double ZoomIn(ViewKind kind) => _zooms.GetValueOrDefault(kind, kind == ViewKind.Breaks ? 0.6 : 1);

    /// <summary>Somebody has chosen a zoom for this way of looking at the sheet, or a file has.</summary>
    public bool HasZoom(ViewKind kind) => _zooms.ContainsKey(kind);

    /// <summary>All of it as it goes into the file.</summary>
    internal SheetView AsView() => new(Active, Area, new CellPos(_tops[1], _lefts[1]), Zoom)
    {
        First = new CellPos(_tops[_cut is { Down: > 0 } ? 0 : 1], _lefts[_cut is { Across: > 0 } ? 0 : 1]), IsLow = IsLow, IsRight = IsRight, Zooms = new Dictionary<ViewKind, double>(_zooms),
    };

    public Area Area => Areas[^1];

    public event Action? Changed;

    /// <summary>The same cells as on another sheet, and the same part of the sheet in sight; nobody is told.</summary>
    internal void Follow(SheetPlace other)
    {
        var single = other.Areas.Count == 1 && other.Areas[0].Count == 1;
        Active = Sheet.MergeAt(other.Active.Row, other.Active.Col)?.TopLeft ?? other.Active;
        Areas = single ? [WithMerge(Active)] : [.. other.Areas.Select(Grow)];
        (Anchor, Lead) = single ? (Active, Active) : (other.Anchor, other.Lead);
        (Top, Left) = (Math.Max(other.Top, Sheet.FrozenFrom.Row + Sheet.FrozenRows), Math.Max(other.Left, Sheet.FrozenFrom.Col + Sheet.FrozenCols));
    }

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
        var (total, before, found) = (Areas.Sum(a => a.Count), Active, false);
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
                found = true;
                break;
            }
        }
        if (!found)
        {
            // All that is selected is hidden: there is nothing to go on to in it.
            Active = before;
            return false;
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
