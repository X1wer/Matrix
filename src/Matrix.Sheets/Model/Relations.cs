// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Common.Forms;

namespace Matrix.Sheets.Model;

/// <summary>A link whose tables are both there.</summary>
/// <param name="Link">What the file says.</param>
/// <param name="Child">The table that refers: each of its rows to one row of the other.</param>
/// <param name="ChildColumn">The column that refers.</param>
/// <param name="Parent">The table that is referred to.</param>
/// <param name="ParentColumn">The column it is known by.</param>
public sealed record LiveLink(TableLink Link, TableInfo Child, int ChildColumn, TableInfo Parent, int ParentColumn)
{
    public string ChildColumnName => Child.Columns[ChildColumn];

    public string ParentColumnName => Parent.Columns[ParentColumn];
}

/// <summary>A rule whose column is there.</summary>
public sealed record LiveRule(ColumnRule Rule, TableInfo Table, int Column);

/// <summary>A cell of a table something is wrong with.</summary>
public readonly record struct Flaw(int Row, int Column, FlawKind Kind);

/// <summary>
/// The links between the tables of a workbook and the rules of their columns, together with what stands in those columns.
/// What the file says about tables that are not there (another program may have deleted them) stays in the file and has no effect.
/// </summary>
public sealed class Relations
{
    private readonly Workbook _book;
    private readonly Files.OwnData<TableRelations> _file = new(Forms.RelationStore.Read);
    private readonly Dictionary<(string Part, string Column), KeyColumn> _columns = [];
    private (TableRelations? All, IReadOnlyList<TableInfo>? Tables) _from;
    private IReadOnlyList<LiveLink> _links = [];
    private IReadOnlyList<LiveRule> _rules = [];

    internal Relations(Workbook book) => _book = book;

    /// <summary>What the file says.</summary>
    public TableRelations All => _file.In(_book.Package) is [var all, ..] ? all : TableRelations.None;

    public IReadOnlyList<LiveLink> Links
    {
        get
        {
            Refresh();
            return _links;
        }
    }

    public IReadOnlyList<LiveRule> Rules
    {
        get
        {
            Refresh();
            return _rules;
        }
    }

    public bool IsEmpty => Links.Count == 0 && Rules.Count == 0;

    private void Refresh()
    {
        var all = All;
        if (ReferenceEquals(all, _from.All) && ReferenceEquals(_book.Tables, _from.Tables))
        {
            return;
        }
        _from = (all, _book.Tables);
        _links = [.. from l in all.Links let child = Find(l.From) let parent = Find(l.To) where child is not null && parent is not null && (child.Value.Table != parent.Value.Table || child.Value.Column != parent.Value.Column)
                     select new LiveLink(l, child.Value.Table, child.Value.Column, parent.Value.Table, parent.Value.Column)];
        _rules = [.. from r in all.Rules let at = Find(r.Column) where at is not null select new LiveRule(r, at.Value.Table, at.Value.Column)];
        if (all.IsEmpty)
        {
            _columns.Clear();
        }
    }

    /// <summary>By name, or by number when another program has given it another name.</summary>
    private (TableInfo Table, int Column)? Find(ColumnKey key)
    {
        var table = _book.FindTable(key.Table) ?? (key.TableId > 0 ? _book.Tables.FirstOrDefault(t => t.Id == key.TableId && (t.ColumnIndex(key.Column) >= 0 || IndexOf(t, key.ColumnId) >= 0)) : null);
        if (table is null)
        {
            return null;
        }
        var column = table.ColumnIndex(key.Column) is >= 0 and var named ? named : IndexOf(table, key.ColumnId);
        return column < 0 ? null : (table, column);
    }

    /// <summary>The column with a number; -1 when there is none.</summary>
    internal static int IndexOf(TableInfo table, int id)
    {
        if (id > 0)
        {
            var columns = table.NumberedColumns;
            for (var i = 0; i < columns.Count; i++)
            {
                if (columns[i].Id == id)
                {
                    return i;
                }
            }
        }
        return -1;
    }

    internal static ColumnKey KeyOf(TableInfo table, int column) => new(table.Name, table.Id, table.Columns[column], table.NumberedColumns[column].Id);

    // ---- Asking ----

    /// <summary>What a column refers to; null when it refers to nothing.</summary>
    public LiveLink? From(TableInfo table, int column) => Links.FirstOrDefault(l => l.Child.Part == table.Part && l.ChildColumn == column);

    /// <summary>The links that refer to a table.</summary>
    public IEnumerable<LiveLink> To(TableInfo table) => Links.Where(l => l.Parent.Part == table.Part);

    public ColumnRule? RuleOf(TableInfo table, int column) => Rules.FirstOrDefault(r => r.Table.Part == table.Part && r.Column == column)?.Rule;

    /// <summary>Nothing may stand twice in it: by its rule, or because others refer to it.</summary>
    public bool IsUnique(TableInfo table, int column) => RuleOf(table, column)?.IsUnique == true || Links.Any(l => l.Parent.Part == table.Part && l.ParentColumn == column);

    /// <summary>How often something stands in a column.</summary>
    public int Count(TableInfo table, int column, CellValue value) => KeyColumn.KeyOf(value) is { } key ? Keys(table, column).Count(key) : 0;

    /// <summary>The first row of a table that holds something in a column; -1 when there is none.</summary>
    public int RowWith(TableInfo table, int column, CellValue value) => KeyColumn.KeyOf(value) is { } key && Keys(table, column) is var keys && keys.Count(key) > 0 ? keys.Find(key) : -1;

    /// <summary>The rows of a table that hold something in a column, in order.</summary>
    public IReadOnlyList<int> RowsWith(TableInfo table, int column, CellValue value, int limit = int.MaxValue)
    {
        var rows = new List<int>();
        if (KeyColumn.KeyOf(value) is { } key && Keys(table, column) is var keys)
        {
            var left = Math.Min(limit, keys.Count(key));
            for (var r = keys.Row1; left > 0 && r <= keys.Row2; r++)
            {
                if (KeyColumn.Is(keys.KeyAt(r), key))
                {
                    rows.Add(r);
                    left--;
                }
            }
        }
        return rows;
    }

    /// <summary>What stands more than once in a column although each thing should only once; at most so many.</summary>
    public IReadOnlyList<string> Repeated(TableInfo table, int column, int limit = 3) => [.. Keys(table, column).All.Where(k => k.Value > 1).Take(limit).Select(k => k.Key)];

    /// <summary>What is wrong with a cell; the worst thing when there are more.</summary>
    public FlawKind FlawAt(TableInfo table, int row, int column)
    {
        if (row < table.DataArea.Row1 || row > table.DataArea.Row2)
        {
            return FlawKind.None;
        }
        if (KeyColumn.KeyOf(table.Sheet.ValueAt(row, table.Area.Col1 + column)) is not { } key)
        {
            return RuleOf(table, column)?.IsRequired == true && IsMissing(table, row, column) ? FlawKind.Missing : FlawKind.None;
        }
        return From(table, column) is { } link && Keys(link.Parent, link.ParentColumn).Count(key) == 0 ? FlawKind.Orphan
            : IsUnique(table, column) && Keys(table, column).Count(key) > 1 ? FlawKind.Twice : FlawKind.None;
    }

    /// <summary>Nothing stands in the cell although the row has begun.</summary>
    internal static bool IsMissing(TableInfo table, int row, int column) => table.Sheet.ValueAt(row, table.Area.Col1 + column) is var v && (v.IsEmpty || v.IsText && v.Text.Trim().Length == 0) && !table.IsBlankRow(row);

    /// <summary>The cells of a table something is wrong with, row by row; the first ones of very many.</summary>
    public IReadOnlyList<Flaw> Flaws(TableInfo table, int limit = 1000)
    {
        var columns = Links.Where(l => l.Child.Part == table.Part).Select(l => l.ChildColumn).Concat(Links.Where(l => l.Parent.Part == table.Part).Select(l => l.ParentColumn))
            .Concat(Rules.Where(r => r.Table.Part == table.Part).Select(r => r.Column)).Distinct().Order().ToList();
        var found = new List<Flaw>();
        var data = table.DataArea;
        for (var row = data.Row1; columns.Count > 0 && row <= data.Row2; row++)
        {
            foreach (var column in columns)
            {
                if (FlawAt(table, row, column) is not FlawKind.None and var kind)
                {
                    found.Add(new Flaw(row, column, kind));
                    if (found.Count == limit)
                    {
                        return found;
                    }
                }
            }
        }
        return found;
    }

    // ---- What stands in the columns ----

    private static (string, string) Name(TableInfo table, int column) => (table.Part, table.NumberedColumns[column] is var (name, id) && id > 0 ? "#" + id : name.ToUpperInvariant());

    internal KeyColumn Keys(TableInfo table, int column)
    {
        var name = Name(table, column);
        var data = table.DataArea;
        if (_columns.TryGetValue(name, out var keys) && keys.Sheet == table.Sheet && keys.Col == data.Col1 + column && keys.Row1 == data.Row1 && keys.IsCurrent)
        {
            if (keys.Row2 != data.Row2)
            {
                keys.SetEnd(data.Row2);
            }
            if (keys.IsCurrent)
            {
                return keys;
            }
        }
        return _columns[name] = new KeyColumn(table, column);
    }

    /// <summary>A cell gets something else; also when that is undone.</summary>
    internal void CellChanged(Sheet sheet, int row, int col, Cell? from, Cell? to)
    {
        if (_columns.Count == 0)
        {
            return;
        }
        foreach (var keys in _columns.Values)
        {
            if (keys.Col == col && keys.Sheet == sheet && row >= keys.Row1 && row <= keys.Row2)
            {
                keys.CellChanged(row, from, to);
            }
        }
    }

    /// <summary>Cells have moved: what is known about the columns holds no longer.</summary>
    internal void CellsMoved()
    {
        _columns.Clear();
        Moves++;
    }

    /// <summary>How often cells have moved so far.</summary>
    internal int Moves { get; private set; }

    // ---- What an edit does ----

    /// <summary>Remembers what everything is like before an edit; null when there is nothing to look after.</summary>
    internal Before? Begin()
    {
        if (All.IsEmpty)
        {
            return null;
        }
        var before = new Before(this, _book.Tables, Links, Rules);
        foreach (var keys in before.Columns)
        {
            keys.Track();
        }
        return before;
    }

    /// <summary>What everything was like before an edit.</summary>
    internal sealed class Before : IDisposable
    {
        private readonly Dictionary<(string, string), KeyColumn> _keys = [];

        public Before(Relations relations, IReadOnlyList<TableInfo> tables, IReadOnlyList<LiveLink> links, IReadOnlyList<LiveRule> rules)
        {
            (Tables, Links, Rules, Moves) = (tables, links, rules, relations.Moves);
            foreach (var (table, column) in links.SelectMany(l => ((TableInfo, int)[])[(l.Child, l.ChildColumn), (l.Parent, l.ParentColumn)]).Concat(rules.Select(r => (r.Table, r.Column))))
            {
                _keys[Name(table, column)] = relations.Keys(table, column);
            }
        }

        public IReadOnlyList<TableInfo> Tables { get; }

        public IReadOnlyList<LiveLink> Links { get; }

        public IReadOnlyList<LiveRule> Rules { get; }

        public int Moves { get; }

        public IEnumerable<KeyColumn> Columns => _keys.Values;

        public KeyColumn Of(TableInfo table, int column) => _keys[Name(table, column)];

        public void Dispose()
        {
            foreach (var keys in _keys.Values)
            {
                keys.Untrack();
            }
        }
    }
}
