// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
namespace Matrix.Sheets.Model;

/// <summary>
/// One row: its properties and its cells in the order of the columns. The rows of a long list have the same columns: they share
/// the list of them until one of them changes.
/// </summary>
public sealed class RowData
{
    private int[] _cols = [];
    private Cell[] _cells = [];
    private bool _shared;

    public RowProps Props { get; set; } = RowProps.Default;

    public int Count { get; private set; }

    public bool IsEmpty => Count == 0 && Props == RowProps.Default;

    public int LastCol => Count == 0 ? -1 : _cols[Count - 1];

    private int Find(int col) => Count > 0 && _cols[Count - 1] < col ? ~Count : Array.BinarySearch(_cols, 0, Count, col);

    public Cell? Get(int col)
    {
        var i = Find(col);
        return i >= 0 ? _cells[i] : null;
    }

    public Cell? Set(int col, Cell? cell)
    {
        var i = Find(col);
        if (i >= 0)
        {
            var old = _cells[i];
            if (cell is null)
            {
                Own();
                Count--;
                Array.Copy(_cols, i + 1, _cols, i, Count - i);
                Array.Copy(_cells, i + 1, _cells, i, Count - i);
                _cells[Count] = null!;
            }
            else
            {
                _cells[i] = cell;
            }
            return old;
        }
        if (cell is null)
        {
            return null;
        }
        i = ~i;
        if (Count == _cells.Length)
        {
            // Many rows have just one cell: a column filled down.
            var size = Count == 0 ? 1 : Math.Max(4, Count * 2);
            Array.Resize(ref _cols, size);
            Array.Resize(ref _cells, size);
            _shared = false;
        }
        Own();
        Array.Copy(_cols, i, _cols, i + 1, Count - i);
        Array.Copy(_cells, i, _cells, i + 1, Count - i);
        _cols[i] = col;
        _cells[i] = cell;
        Count++;
        return null;
    }

    private void Own()
    {
        if (_shared)
        {
            _cols = [.. _cols];
            _shared = false;
        }
    }

    /// <summary>Puts all cells in at once. The list of columns stays with the caller, who gives it to other rows, too.</summary>
    internal void Fill(int[] cols, ReadOnlySpan<Cell> cells)
    {
        _cols = cols;
        _shared = true;
        _cells = cells.ToArray();
        Count = cells.Length;
    }

    public int ColAt(int index) => _cols[index];

    public Cell CellAt(int index) => _cells[index];

    /// <summary>The index of the first cell at or after a column.</summary>
    public int IndexFrom(int col)
    {
        var i = Find(col);
        return i >= 0 ? i : ~i;
    }

    /// <summary>Moves every cell from a column on (undone by the opposite move).</summary>
    public void Shift(int fromCol, int by)
    {
        var first = IndexFrom(fromCol);
        if (first < Count)
        {
            Own();
        }
        for (var i = first; i < Count; i++)
        {
            _cols[i] += by;
        }
    }
}

/// <summary>The cells of a sheet: rows in pages, so empty regions cost nothing and rows are found at once.</summary>
public sealed class CellStore
{
    private const int PageBits = 10;
    private const int PageSize = 1 << PageBits;

    private readonly RowData?[]?[] _pages = new RowData?[]?[A1.MaxRows >> PageBits];
    private int _lastPage = -1;

    /// <summary>No row behind this one holds anything.</summary>
    public int End => ((_lastPage + 1) << PageBits) - 1;

    public RowData? Row(int row)
    {
        var page = _pages[row >> PageBits];
        return page?[row & (PageSize - 1)];
    }

    private RowData MakeRow(int row)
    {
        var p = row >> PageBits;
        var page = _pages[p] ??= new RowData?[PageSize];
        _lastPage = Math.Max(_lastPage, p);
        return page[row & (PageSize - 1)] ??= new RowData();
    }

    private void PutRow(int row, RowData? data)
    {
        if (data is null)
        {
            if (_pages[row >> PageBits] is { } page)
            {
                page[row & (PageSize - 1)] = null;
            }
            return;
        }
        MakeRow(row);
        _pages[row >> PageBits]![row & (PageSize - 1)] = data;
    }

    /// <summary>The cells of a row that has none yet, in the order of the columns (see <see cref="RowData.Fill"/>).</summary>
    internal void FillRow(int row, int[] cols, ReadOnlySpan<Cell> cells) => MakeRow(row).Fill(cols, cells);

    public Cell? Get(int row, int col) => Row(row)?.Get(col);

    /// <summary>
    /// Puts a cell in (null takes it out) and returns what was there. A row with nothing left goes too: a million of them, after a
    /// column has been filled and that undone, would slow down everything that follows.
    /// </summary>
    public Cell? Set(int row, int col, Cell? cell)
    {
        if (cell is not null)
        {
            return MakeRow(row).Set(col, cell);
        }
        if (Row(row) is not { } data)
        {
            return null;
        }
        var old = data.Set(col, null);
        if (data.IsEmpty)
        {
            PutRow(row, null);
        }
        return old;
    }

    /// <summary>Takes everything out.</summary>
    internal void Clear()
    {
        Array.Clear(_pages);
        _lastPage = -1;
    }

    /// <summary>How many cells there are.</summary>
    public int Count
    {
        get
        {
            var count = 0;
            for (var p = 0; p <= _lastPage; p++)
            {
                foreach (var row in _pages[p] ?? [])
                {
                    count += row?.Count ?? 0;
                }
            }
            return count;
        }
    }

    public RowProps Props(int row) => Row(row)?.Props ?? RowProps.Default;

    public void SetProps(int row, RowProps props)
    {
        if (props != RowProps.Default)
        {
            MakeRow(row).Props = props;
        }
        else if (Row(row) is { } data)
        {
            data.Props = props;
            if (data.IsEmpty)
            {
                PutRow(row, null);
            }
        }
    }

    /// <summary>The rows that exist, in order.</summary>
    public IEnumerable<(int Row, RowData Data)> Rows(int from = 0, int to = A1.MaxRows - 1)
    {
        for (var p = from >> PageBits; p <= Math.Min(to >> PageBits, _lastPage); p++)
        {
            if (_pages[p] is not { } page)
            {
                continue;
            }
            var first = p << PageBits;
            for (var i = Math.Max(0, from - first); i < PageSize && first + i <= to; i++)
            {
                if (page[i] is { } data)
                {
                    yield return (first + i, data);
                }
            }
        }
    }

    /// <summary>The existing cells of an area, row by row.</summary>
    public IEnumerable<(int Row, int Col, Cell Cell)> In(Area a)
    {
        foreach (var (row, data) in Rows(a.Row1, a.Row2))
        {
            for (var i = data.IndexFrom(a.Col1); i < data.Count && data.ColAt(i) <= a.Col2; i++)
            {
                yield return (row, data.ColAt(i), data.CellAt(i));
            }
        }
    }

    /// <summary>The last row and column with a cell in them; (-1, -1) for an empty sheet.</summary>
    public (int Row, int Col) Last()
    {
        int lastRow = -1, lastCol = -1;
        foreach (var (row, data) in Rows())
        {
            if (data.Count > 0)
            {
                lastRow = row;
                lastCol = Math.Max(lastCol, data.LastCol);
            }
        }
        return (lastRow, lastCol);
    }

    /// <summary>
    /// Makes room for rows: everything from a row on moves down. Rows that would go past the end of the sheet are taken out and
    /// given back: they have no cells (that is looked at before), but may have a height.
    /// </summary>
    public List<(int Row, RowData Data)> InsertRows(int at, int count)
    {
        var fallen = new List<(int Row, RowData Data)>();
        foreach (var (row, data) in Rows(at).Reverse().ToList())
        {
            PutRow(row, null);
            if (row + count < A1.MaxRows)
            {
                PutRow(row + count, data);
            }
            else
            {
                fallen.Add((row, data));
            }
        }
        return fallen;
    }

    /// <summary>Takes rows out and closes the gap; returns them, so they can be put back.</summary>
    public List<(int Row, RowData Data)> DeleteRows(int at, int count)
    {
        var removed = Rows(at, at + count - 1).ToList();
        foreach (var (row, _) in removed)
        {
            PutRow(row, null);
        }
        foreach (var (row, data) in Rows(at + count).ToList())
        {
            PutRow(row, null);
            PutRow(row - count, data);
        }
        return removed;
    }

    /// <summary>Takes out every row from one on and gives them back.</summary>
    public List<(int Row, RowData Data)> TakeRows(int from)
    {
        var all = Rows(from).ToList();
        foreach (var (row, _) in all)
        {
            PutRow(row, null);
        }
        return all;
    }

    public void PutBack(IEnumerable<(int Row, RowData Data)> rows)
    {
        foreach (var (row, data) in rows)
        {
            PutRow(row, data);
        }
    }

    public void InsertCols(int at, int count)
    {
        foreach (var (_, data) in Rows())
        {
            data.Shift(at, count);
        }
    }

    public List<(int Row, int Col, Cell Cell)> DeleteCols(int at, int count)
    {
        var removed = In(new Area(0, at, A1.MaxRows - 1, at + count - 1)).ToList();
        foreach (var (row, col, _) in removed)
        {
            Set(row, col, null);
        }
        foreach (var (_, data) in Rows())
        {
            data.Shift(at + count, -count);
        }
        return removed;
    }
}
