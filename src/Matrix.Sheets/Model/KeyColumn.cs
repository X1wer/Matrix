// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;

namespace Matrix.Sheets.Model;

/// <summary>
/// How often each thing stands in a column of a table. Read once; from then on it goes along with every cell that changes,
/// so an edit need not look through fifty thousand rows to find out whether something is referred to.
/// </summary>
internal sealed class KeyColumn
{
    private readonly Dictionary<string, int> _counts = new(StringComparer.OrdinalIgnoreCase);
    private readonly int _version;
    private Dictionary<string, int>? _delta;
    private Dictionary<int, (string? Old, string? New)>? _rows;

    public KeyColumn(TableInfo table, int column)
    {
        var data = table.DataArea;
        (Sheet, Col, Row1, Row2) = (table.Sheet, data.Col1 + column, data.Row1, data.Row2);
        _version = Sheet.Book.Calculator.Version;
        Read(Row1, Row2, 1);
    }

    public Sheet Sheet { get; }

    public int Col { get; }

    public int Row1 { get; }

    public int Row2 { get; private set; }

    /// <summary>Some of it is worked out by formulas, so it may change without any of its cells being touched.</summary>
    public bool HasFormulas { get; private set; }

    /// <summary>It has to be read again before anything new is asked of it.</summary>
    public bool IsStale { get; private set; }

    public bool IsCurrent => !IsStale && (!HasFormulas || _version == Sheet.Book.Calculator.Version);

    /// <summary>What is compared: a text without the spaces around it and whatever its letters are like, or a number; null when there is nothing to refer to.</summary>
    public static string? KeyOf(CellValue v) => v.Kind switch
    {
        // "0012" is something else than 12, but 12 written as a text is the same.
        ValueKind.Number => v.Number.ToString("G15", CultureInfo.InvariantCulture),
        ValueKind.Text => v.Text.Trim() is { Length: > 0 } text ? text : null,
        ValueKind.Bool => v.Bool ? "TRUE" : "FALSE",
        _ => null,
    };

    public int Count(string key) => _counts.GetValueOrDefault(key);

    public IEnumerable<KeyValuePair<string, int>> All => _counts;

    /// <summary>The first row something stands in; -1 when there is none.</summary>
    public int Find(string key, int except = -1)
    {
        for (var r = Row1; r <= Row2; r++)
        {
            if (r != except && Is(KeyAt(r), key))
            {
                return r;
            }
        }
        return -1;
    }

    public string? KeyAt(int row) => KeyOf(Sheet.Cells.Get(row, Col)?.Value ?? CellValue.Empty);

    public static bool Is(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private void Read(int from, int to, int sign)
    {
        foreach (var (_, data) in Sheet.Cells.Rows(from, to))
        {
            if (data.Get(Col) is { } cell)
            {
                HasFormulas = HasFormulas || cell.Formula is not null;
                Add(KeyOf(cell.Value), sign);
            }
        }
    }

    private void Add(string? key, int by)
    {
        if (key is null)
        {
            return;
        }
        var now = _counts.GetValueOrDefault(key) + by;
        if (now > 0)
        {
            _counts[key] = now;
        }
        else
        {
            _counts.Remove(key);
        }
        if (_delta is not null)
        {
            _delta[key] = _delta.GetValueOrDefault(key) + by;
        }
    }

    public void CellChanged(int row, Cell? from, Cell? to)
    {
        if (_rows is not null && (Held(from), Held(to)) is var (was, new_) && !string.Equals(was, new_, StringComparison.Ordinal))
        {
            _rows[row] = (_rows.TryGetValue(row, out var known) ? known.Old : was, new_);
        }
        if (IsStale)
        {
            return;
        }
        if (HasFormulas || from?.Formula is not null || to?.Formula is not null)
        {
            // What a formula gives is known later.
            IsStale = true;
            return;
        }
        var (old, now) = (KeyOf(from?.Constant ?? CellValue.Empty), KeyOf(to?.Constant ?? CellValue.Empty));
        if (string.Equals(old, now, StringComparison.Ordinal))
        {
            return;
        }
        Add(old, -1);
        Add(now, 1);
    }

    /// <summary>What a cell holds; a formula counts as something, whatever it is going to give.</summary>
    private static string? Held(Cell? cell) => cell?.Formula is null ? KeyOf(cell?.Constant ?? CellValue.Empty) : KeyOf(cell.Value) ?? "=";

    /// <summary>The table has become longer or shorter at its end.</summary>
    public void SetEnd(int row2)
    {
        if (row2 > Row2)
        {
            Read(Row2 + 1, row2, 1);
        }
        else if (row2 < Row2)
        {
            Read(row2 + 1, Row2, -1);
        }
        Row2 = row2;
    }

    // ---- What an edit does to it ----

    /// <summary>From now on it remembers what it was like.</summary>
    public void Track() => (_delta, _rows) = (new(StringComparer.OrdinalIgnoreCase), []);

    public void Untrack() => (_delta, _rows) = (null, null);

    /// <summary>How often something stood in it when <see cref="Track"/> was called.</summary>
    public int CountBefore(string key) => Count(key) - (_delta?.GetValueOrDefault(key) ?? 0);

    /// <summary>Everything that stood in it then.</summary>
    public IEnumerable<string> KeysBefore => _delta is null || _delta.Count == 0 ? _counts.Keys : _counts.Keys.Concat(_delta.Keys.Where(k => !_counts.ContainsKey(k))).Where(k => CountBefore(k) > 0);

    /// <summary>What stands in it more or less often since then.</summary>
    public IEnumerable<string> Touched => _delta?.Where(d => d.Value != 0).Select(d => d.Key) ?? [];

    /// <summary>How many more of its cells are filled in than then. With formulas only the cells that were changed themselves count.</summary>
    public int Net => IsStale ? Rows.Values.Sum(r => (r.New is null ? 0 : 1) - (r.Old is null ? 0 : 1)) : _delta?.Values.Sum() ?? 0;

    /// <summary>The rows whose cells were changed one by one, with what stood there and what stands there now.</summary>
    public IReadOnlyDictionary<int, (string? Old, string? New)> Rows => _rows ?? [];
}
