// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Pivots;

/// <summary>What a cell of a pivot table is.</summary>
internal enum PivotRole : byte { Nothing, ValueHeading, RowHeading, ColumnHeading, RowLabel, ColumnLabel, Value, PageName, PageValue }

/// <summary>The words Excel puts into a pivot table itself; in files they stand in the language of the program that wrote them.</summary>
internal enum PivotWord : byte { None, Rows, Columns, Values, Grand, GrandOf, Total, Blank, All, Several }

internal enum PivotLineKind : byte { Item, Subtotal, Grand }

/// <summary>The words as this table has them; {0} stands for the name of an item or a value.</summary>
internal sealed class PivotWords(bool hungarian)
{
    private readonly Dictionary<PivotWord, string> _own = [];

    public string this[PivotWord word] => _own.TryGetValue(word, out var own) ? own : (word, hungarian) switch
    {
        (PivotWord.Rows, true) => "Sorcímkék",
        (PivotWord.Rows, _) => "Row Labels",
        (PivotWord.Columns, true) => "Oszlopcímkék",
        (PivotWord.Columns, _) => "Column Labels",
        (PivotWord.Values, true) => "Értékek",
        (PivotWord.Values, _) => "Values",
        (PivotWord.Grand, true) => "Végösszeg",
        (PivotWord.Grand, _) => "Grand Total",
        (PivotWord.GrandOf, true) => "Összesen {0}",
        (PivotWord.GrandOf, _) => "Total {0}",
        (PivotWord.Total, true) => "{0} összesen",
        (PivotWord.Total, _) => "{0} Total",
        (PivotWord.Blank, true) => "(üres)",
        (PivotWord.Blank, _) => "(blank)",
        (PivotWord.All, true) => "(Mind)",
        (PivotWord.All, _) => "(All)",
        (PivotWord.Several, true) => "(Több elem)",
        (PivotWord.Several, _) => "(Multiple Items)",
        _ => "",
    };

    public bool Knows(PivotWord word) => _own.ContainsKey(word);

    public void Set(PivotWord word, string text) => _own[word] = text;

    public string Of(PivotWord word, string? argument) => argument is null ? this[word] : this[word].Replace("{0}", argument, StringComparison.Ordinal);

    /// <summary>
    /// Learns a word from what stands in a cell; false when the cell says something else than others of its kind.
    /// </summary>
    public bool Learn(PivotWord word, string? argument, string stored)
    {
        if (Knows(word))
        {
            return Of(word, argument) == stored;
        }
        if (argument is null)
        {
            if (stored.Length == 0)
            {
                return false;
            }
            Set(word, stored);
            return true;
        }
        var at = argument.Length == 0 ? -1 : stored.IndexOf(argument, StringComparison.Ordinal);
        if (at < 0 || stored.Length == argument.Length || stored.Contains("{0}", StringComparison.Ordinal))
        {
            return false;
        }
        Set(word, stored[..at] + "{0}" + stored[(at + argument.Length)..]);
        return true;
    }
}

/// <summary>A row or a column of the table behind its headings.</summary>
/// <param name="Path">Which item of each field, by its place among the entries; for a total only the fields it belongs to.</param>
/// <param name="Repeat">So many of them are the same as in the line before and are not written again.</param>
/// <param name="Filled">False for the line of a group whose total stands below it.</param>
/// <param name="Value">Which value, where the columns stand for several.</param>
internal sealed record PivotLine(PivotLineKind Kind, int[] Path, int Repeat, bool Filled, int Value, int Node)
{
    public int Level => Path.Length - 1;
}

/// <param name="Word">The word of the program in it, with <paramref name="Argument"/> put into it.</param>
/// <param name="Field">The field a label belongs to; the value of a result.</param>
internal readonly record struct PivotCell(PivotRole Role, CellValue Value, int Field = -1, int Item = -1, PivotWord Word = PivotWord.None, string? Argument = null, int Level = 0);

/// <summary>
/// Works out a pivot table: which rows and columns it has and what stands in each cell. It knows nothing of sheets, so
/// the same is used to check the picture a file has and to make the new one.
/// </summary>
internal sealed class PivotLayout
{
    /// <summary>What comes together in a cell.</summary>
    private struct Sums
    {
        public long Count, Numbers;
        public double Sum, Rest, Min, Max, Product, Mean, Square;
        public bool HasError;
        public ErrorCode Error;

        public void Add(CellValue v)
        {
            if (v.IsEmpty)
            {
                return;
            }
            Count++;
            if (v.IsError)
            {
                (HasError, Error) = (true, HasError ? Error : v.Error);
            }
            if (!v.IsNumber)
            {
                return;
            }
            var n = v.Number;
            // Added up so that the small ends of many amounts are not lost.
            var t = Sum + n;
            Rest += Math.Abs(Sum) >= Math.Abs(n) ? Sum - t + n : n - t + Sum;
            Sum = t;
            (Min, Max, Product) = Numbers == 0 ? (n, n, n) : (Math.Min(Min, n), Math.Max(Max, n), Product * n);
            Numbers++;
            var d = n - Mean;
            Mean += d / Numbers;
            Square += d * (n - Mean);
        }

        public readonly CellValue Result(PivotFunction f)
        {
            // Where there is nothing at all, nothing is shown.
            if (Count == 0)
            {
                return CellValue.Empty;
            }
            if (f == PivotFunction.Count)
            {
                return (double)Count;
            }
            if (f == PivotFunction.CountNums)
            {
                return (double)Numbers;
            }
            if (HasError)
            {
                return Error;
            }
            var total = Sum + Rest;
            return f switch
            {
                PivotFunction.Sum => total,
                PivotFunction.Average => Numbers == 0 ? ErrorCode.Div0 : total / Numbers,
                PivotFunction.Max => Numbers == 0 ? 0.0 : Max,
                PivotFunction.Min => Numbers == 0 ? 0.0 : Min,
                PivotFunction.Product => Numbers == 0 ? 0.0 : Product,
                PivotFunction.Var => Numbers < 2 ? ErrorCode.Div0 : Square / (Numbers - 1),
                PivotFunction.StdDev => Numbers < 2 ? ErrorCode.Div0 : Math.Sqrt(Square / (Numbers - 1)),
                PivotFunction.Varp => Numbers < 1 ? ErrorCode.Div0 : Square / Numbers,
                _ => Numbers < 1 ? ErrorCode.Div0 : Math.Sqrt(Square / Numbers),
            };
        }
    }

    /// <summary>A group of the rows or columns: the items on the way to it.</summary>
    private sealed class Node
    {
        public int Id;
        public Dictionary<int, Node>? Children;
    }

    private readonly PivotSetup _setup;
    private readonly PivotData _data;
    private readonly bool _date1904;
    private readonly CultureInfo _culture;
    private readonly Dictionary<long, Sums[]> _sums = [];
    private readonly Node _rowRoot = new(), _colRoot = new();
    private readonly int[] _labelColumn;
    private readonly int _levels;
    private int _rowNodes = 1, _colNodes = 1;

    /// <param name="formats">In which format the items of a field are shown, by its number.</param>
    public PivotLayout(PivotSetup setup, PivotData data, PivotWords words, Func<int, string> formats, CultureInfo culture, bool date1904)
    {
        (_setup, _data, Words, Formats, _culture, _date1904) = (setup, data, words, formats, culture, date1904);
        _labelColumn = new int[setup.Rows.Count];
        for (var i = 1; i < _labelColumn.Length; i++)
        {
            _labelColumn[i] = _labelColumn[i - 1] + (Row(i - 1).SharesColumn ? 0 : 1);
        }
        LabelColumns = _labelColumn[^1] + 1;
        var several = setup.Values.Count > 1;
        _levels = setup.Columns.Count + (several ? 1 : 0);
        HeadingRows = setup.Columns.Count > 0 ? 1 + _levels : setup.ValuesRow ? 2 : 1;
        Collect();
        Rows = Lines(true);
        Columns = Lines(false);
    }

    public PivotWords Words { get; }

    public Func<int, string> Formats { get; }

    public PivotSetup Setup => _setup;

    public int HeadingRows { get; }

    public int LabelColumns { get; }

    public IReadOnlyList<PivotLine> Rows { get; }

    public IReadOnlyList<PivotLine> Columns { get; }

    public int Height => HeadingRows + Rows.Count;

    public int Width => LabelColumns + Columns.Count;

    /// <summary>The sum of the sizes of the numbers of each value: what the last digits of a total can be off by.</summary>
    public double[] Sizes { get; private set; } = [];

    private PivotField Row(int level) => _setup.Fields[_setup.Rows[level]];

    private PivotField Column(int level) => _setup.Fields[_setup.Columns[level]];

    // ---- Putting the rows of the data together ----

    /// <summary>For each different value of a column the place of its item among the entries of the field; -1 when it has none.</summary>
    internal static int[] PlacesOf(PivotField field, PivotColumn column, bool date1904)
    {
        var place = new Dictionary<int, int>();
        for (var i = 0; i < field.Entries.Count; i++)
        {
            place.TryAdd(field.Entries[i].Item, i);
        }
        return [.. Enumerable.Range(0, column.Items.Count).Select(i => place.GetValueOrDefault(ItemOf(field, column, i, date1904), -1))];
    }

    /// <summary>The item of the field a value of the column belongs to: itself, or its month or year.</summary>
    internal static int ItemOf(PivotField field, PivotColumn column, int value, bool date1904)
    {
        if (field.Group is not { } group)
        {
            return value;
        }
        return column.Items[value] is { IsDate: true, Value.Number: var day } ? group.Of(day, date1904) : -1;
    }

    private void Collect()
    {
        var used = _setup.Rows.Concat(_setup.Columns).Concat(_setup.Pages.Select(p => p.Field)).Distinct().ToList();
        var places = used.ToDictionary(f => f, f => PlacesOf(_setup.Fields[f], _data.Columns[_setup.Fields[f].Column], _date1904));
        int[] Across(int f) => _data.Columns[_setup.Fields[f].Column].Rows;
        // What a filter leaves out, for each value of its column.
        var filters = new List<(int[] Rows, bool[] Out)>();
        foreach (var f in used)
        {
            var one = _setup.Pages.FirstOrDefault(p => p.Field == f)?.Entry;
            var hidden = places[f].Select(p => p >= 0 && (one is { } o ? p != o : _setup.Fields[f].Entries[p].Hidden)).ToArray();
            if (hidden.Any(h => h))
            {
                filters.Add((Across(f), hidden));
            }
        }
        var rows = _setup.Rows.Select(f => (Across(f), places[f])).ToArray();
        var columns = _setup.Columns.Select(f => (Across(f), places[f])).ToArray();
        var values = _setup.Values.Select(v => _data.Columns[_setup.Fields[v.Field].Column]).ToArray();
        Sizes = new double[values.Length];
        var down = new int[rows.Length + 1];
        var across = new int[columns.Length + 1];
        for (var r = 0; r < _data.Count; r++)
        {
            var left = false;
            foreach (var (of, hidden) in filters)
            {
                left |= hidden[of[r]];
            }
            if (left || !Walk(_rowRoot, rows, r, down, ref _rowNodes) || !Walk(_colRoot, columns, r, across, ref _colNodes))
            {
                continue;
            }
            for (var v = 0; v < values.Length; v++)
            {
                var value = values[v].At(r).Value;
                Sizes[v] += value.IsNumber ? Math.Abs(value.Number) : 0;
                foreach (var i in down)
                {
                    foreach (var j in across)
                    {
                        var key = ((long)i << 32) | (uint)j;
                        if (!_sums.TryGetValue(key, out var sums))
                        {
                            _sums[key] = sums = new Sums[values.Length];
                        }
                        sums[v].Add(value);
                    }
                }
            }
        }
    }

    /// <summary>Finds the groups of a row of the data, from all of them to the smallest.</summary>
    private static bool Walk(Node root, (int[] Rows, int[] Places)[] fields, int row, int[] ids, ref int count)
    {
        var node = root;
        ids[0] = 0;
        for (var i = 0; i < fields.Length; i++)
        {
            var place = fields[i].Places[fields[i].Rows[row]];
            if (place < 0)
            {
                throw new EditRefusedException("pivot.cannot.items");
            }
            if ((node.Children ??= []).TryGetValue(place, out var next))
            {
                node = next;
            }
            else
            {
                node.Children[place] = node = new Node { Id = count++ };
            }
            ids[i + 1] = node.Id;
        }
        return true;
    }

    /// <summary>The months or years that are there at all in the data, hidden ones included.</summary>
    public HashSet<int> GroupsWithData(PivotField field)
    {
        var column = _data.Columns[field.Column];
        var places = PlacesOf(field, column, _date1904);
        var used = column.Used();
        return [.. places.Where((p, i) => p >= 0 && used[i])];
    }

    private CellValue Result(int row, int column, int value) =>
        _sums.TryGetValue(((long)row << 32) | (uint)column, out var sums) ? sums[value].Result(_setup.Values[value].Function) : CellValue.Empty;

    /// <summary>
    /// The result of a value for some items, as the table shows it; null when it does not show it.
    /// </summary>
    /// <param name="value">The name of the value, or of the column it comes from.</param>
    public CellValue? Find(string value, IReadOnlyList<(string Field, CellValue Item)> at)
    {
        static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.CurrentCultureIgnoreCase);
        var values = _setup.Values.ToList();
        var number = values.FindIndex(v => Same(v.Name, value));
        number = number >= 0 ? number : values.FindIndex(v => Same(_setup.Fields[v.Field].Source, value));
        if (number < 0)
        {
            return null;
        }
        var chosen = new Dictionary<int, int>();
        foreach (var (name, item) in at)
        {
            var field = _setup.Rows.Concat(_setup.Columns).Concat(_setup.Pages.Select(p => p.Field)).Select(f => _setup.Fields[f]).FirstOrDefault(f => Same(f.Name, name)) ?? _setup.Fields.FirstOrDefault(f => f.Entries.Count > 0 && Same(f.Source, name));
            var place = field is null ? -1 : Enumerable.Range(0, field.Entries.Count).FirstOrDefault(i => Same(NameOf(field, i), item.IsText ? item.Text : item.ToString())
                || field.Group is null && item.IsNumber && _data.Columns[field.Column].Items[field.Entries[i].Item].Value is { IsNumber: true } n && n.Number.Equals(item.Number), -1);
            if (place < 0 || !chosen.TryAdd(field!.Number, place))
            {
                return null;
            }
        }
        foreach (var p in _setup.Pages.Where(p => chosen.ContainsKey(p.Field)))
        {
            if (p.Entry != chosen[p.Field])
            {
                return null;
            }
        }
        // The way down the groups; what is not named must be the total of all of it.
        static Node? Way(Node root, IReadOnlyList<int> fields, Dictionary<int, int> chosen)
        {
            var node = root;
            var ended = false;
            foreach (var f in fields)
            {
                if (!chosen.TryGetValue(f, out var place))
                {
                    ended = true;
                }
                else if (ended || node.Children?.TryGetValue(place, out node!) != true)
                {
                    return null;
                }
            }
            return node;
        }
        if (Way(_rowRoot, _setup.Rows, chosen) is not { } row || Way(_colRoot, _setup.Columns, chosen) is not { } column || !Rows.Any(l => l.Node == row.Id && l.Filled) || !Columns.Any(l => l.Node == column.Id && l.Filled))
        {
            return null;
        }
        return Result(row.Id, column.Id, number) is { IsEmpty: false } result ? result : 0.0;
    }

    // ---- The lines ----

    private List<PivotLine> Lines(bool down)
    {
        var lines = new List<PivotLine>();
        var fields = down ? _setup.Rows : _setup.Columns;
        var values = !down && _setup.Values.Count > 1 ? _setup.Values.Count : 1;
        void Add(PivotLineKind kind, int[] path, int repeat, bool filled, int node)
        {
            for (var v = 0; v < values; v++)
            {
                // Behind the first value everything but the value is the same.
                lines.Add(new PivotLine(kind, path, v == 0 ? repeat : fields.Count, filled, v, node));
            }
        }
        void Walk(Node node, int[] path, int repeat)
        {
            var level = path.Length;
            var field = _setup.Fields[fields[level]];
            var first = true;
            foreach (var (place, child) in Ordered(node, field, down))
            {
                int[] here = [.. path, place];
                var same = first ? repeat : level;
                if (level == fields.Count - 1 || field.Entries[place].Folded)
                {
                    Add(PivotLineKind.Item, here, same, true, child.Id);
                }
                else if (down && field.Outline)
                {
                    Add(PivotLineKind.Item, here, same, field.Subtotal && field.SubtotalTop, child.Id);
                    Walk(child, here, level + 1);
                    if (field.Subtotal && !field.SubtotalTop)
                    {
                        Add(PivotLineKind.Subtotal, here, level, true, child.Id);
                    }
                }
                else
                {
                    Walk(child, here, same);
                    if (field.Subtotal)
                    {
                        Add(PivotLineKind.Subtotal, here, level, true, child.Id);
                    }
                }
                first = false;
            }
        }
        if (fields.Count > 0)
        {
            Walk(down ? _rowRoot : _colRoot, [], 0);
        }
        if (fields.Count == 0)
        {
            // Nothing goes across: the columns are those of the values.
            Add(PivotLineKind.Item, [], 0, true, 0);
        }
        else if (down ? _setup.TotalRow : _setup.TotalColumn)
        {
            Add(PivotLineKind.Grand, [], 0, true, 0);
        }
        return lines;
    }

    private IEnumerable<KeyValuePair<int, Node>> Ordered(Node node, PivotField field, bool down)
    {
        var children = (node.Children ?? []).OrderBy(c => c.Key);
        if (field.ByValue is not { } value || field.Order == PivotOrder.Manual || value >= _setup.Values.Count)
        {
            return children;
        }
        CellValue Of(Node n) => down ? Result(n.Id, 0, value) : Result(0, n.Id, value);
        var turn = field.Order == PivotOrder.Descending ? -1 : 1;
        return children.OrderBy(c => Of(c.Value), Comparer<CellValue>.Create((x, y) => x.IsNumber && y.IsNumber ? turn * x.Number.CompareTo(y.Number) : x.IsNumber ? -1 : y.IsNumber ? 1 : 0));
    }

    // ---- The cells ----

    /// <summary>The name of an item as a text, as it stands before "Total".</summary>
    public string NameOf(PivotField field, int place)
    {
        var entry = field.Entries[place];
        if (entry.Caption is { } own)
        {
            return own;
        }
        if (field.Group is { } group)
        {
            return group.Captions[entry.Item];
        }
        var item = _data.Columns[field.Column].Items[entry.Item];
        return item.Value.IsEmpty ? Words[PivotWord.Blank] : item.Value.IsText ? item.Value.Text : NumberFormat.For(Formats(field.Number)).Format(item.Value, _culture, _date1904).Text;
    }

    private PivotCell Label(PivotRole role, PivotField field, int place, int level)
    {
        var entry = field.Entries[place];
        if (entry.Caption is { } own)
        {
            return new PivotCell(role, own, field.Number, entry.Item, Level: level);
        }
        if (field.Group is { } group)
        {
            return new PivotCell(role, group.Captions[entry.Item], field.Number, entry.Item, Level: level);
        }
        var value = _data.Columns[field.Column].Items[entry.Item].Value;
        return value.IsEmpty ? Say(role, PivotWord.Blank, null, field.Number, entry.Item, level) : new PivotCell(role, value, field.Number, entry.Item, Level: level);
    }

    private PivotCell Say(PivotRole role, PivotWord word, string? argument, int field, int item, int level) => new(role, Words.Of(word, argument), field, item, word, argument, level);

    public PivotCell At(int row, int column)
    {
        if (row >= HeadingRows)
        {
            var line = Rows[row - HeadingRows];
            if (column < LabelColumns)
            {
                return RowLabel(line, column);
            }
            var across = Columns[column - LabelColumns];
            if (!line.Filled)
            {
                return new PivotCell(PivotRole.Value, CellValue.Empty, across.Value);
            }
            var result = Result(line.Node, across.Node, across.Value);
            return new PivotCell(PivotRole.Value, result.IsEmpty ? _setup.MissingText is { Length: > 0 } text ? text : result : result.IsError && _setup.ErrorText is { } error ? error : result, across.Value);
        }
        return column < LabelColumns ? Corner(row, column) : ColumnLabel(row, Columns[column - LabelColumns], column - LabelColumns);
    }

    private PivotCell Corner(int row, int column)
    {
        if (row == HeadingRows - 1)
        {
            var level = Array.IndexOf(_labelColumn, column);
            var field = Row(level);
            return field.Compact ? Say(PivotRole.RowHeading, PivotWord.Rows, null, field.Number, -1, level) : new PivotCell(PivotRole.RowHeading, field.Name, field.Number, Level: level);
        }
        return row == 0 && column == 0 && _setup.Values.Count == 1 && _setup.Columns.Count > 0 ? new PivotCell(PivotRole.ValueHeading, _setup.Values[0].Name, 0) : new PivotCell(PivotRole.Nothing, CellValue.Empty);
    }

    private PivotCell RowLabel(PivotLine line, int column)
    {
        if (line.Kind == PivotLineKind.Grand)
        {
            return column == 0 ? Say(PivotRole.RowLabel, PivotWord.Grand, null, -1, -1, 0) : new PivotCell(PivotRole.RowLabel, CellValue.Empty);
        }
        if (line.Kind == PivotLineKind.Subtotal)
        {
            return column == _labelColumn[line.Level] ? Say(PivotRole.RowLabel, PivotWord.Total, NameOf(Row(line.Level), line.Path[^1]), Row(line.Level).Number, Row(line.Level).Entries[line.Path[^1]].Item, line.Level)
                : new PivotCell(PivotRole.RowLabel, CellValue.Empty, Level: line.Level);
        }
        for (var level = line.Repeat; level <= line.Level; level++)
        {
            if (_labelColumn[level] == column)
            {
                return Label(PivotRole.RowLabel, Row(level), line.Path[level], level);
            }
        }
        return new PivotCell(PivotRole.RowLabel, CellValue.Empty, Level: line.Level);
    }

    private PivotCell ColumnLabel(int row, PivotLine line, int index)
    {
        var several = _setup.Values.Count > 1;
        if (_setup.Columns.Count == 0)
        {
            return row < HeadingRows - 1 ? index == 0 ? Say(PivotRole.ColumnHeading, PivotWord.Values, null, -1, -1, 0) : new PivotCell(PivotRole.ColumnHeading, CellValue.Empty)
                : new PivotCell(PivotRole.ValueHeading, _setup.Values[line.Value].Name, line.Value);
        }
        if (row == 0)
        {
            // The names of the fields across, or one word for all of them.
            var at = 0;
            for (var i = 0; i < _setup.Columns.Count; i++)
            {
                if (at == index)
                {
                    return Column(i).Compact ? Say(PivotRole.ColumnHeading, PivotWord.Columns, null, Column(i).Number, -1, i) : new PivotCell(PivotRole.ColumnHeading, Column(i).Name, Column(i).Number, Level: i);
                }
                while (i < _setup.Columns.Count - 1 && Column(i).SharesColumn)
                {
                    i++;
                }
                at++;
            }
            return several && at == index && !Column(_setup.Columns.Count - 1).Compact ? Say(PivotRole.ColumnHeading, PivotWord.Values, null, -1, -1, 0) : new PivotCell(PivotRole.ColumnHeading, CellValue.Empty);
        }
        var level = row - 1;
        if (line.Kind == PivotLineKind.Grand)
        {
            return level > 0 ? new PivotCell(PivotRole.ColumnLabel, CellValue.Empty) : several ? Say(PivotRole.ColumnLabel, PivotWord.GrandOf, _setup.Values[line.Value].Name, -1, -1, 0) : Say(PivotRole.ColumnLabel, PivotWord.Grand, null, -1, -1, 0);
        }
        if (line.Kind == PivotLineKind.Subtotal)
        {
            var field = Column(line.Level);
            return level != line.Level ? new PivotCell(PivotRole.ColumnLabel, CellValue.Empty, Level: level)
                : several ? new PivotCell(PivotRole.ColumnLabel, NameOf(field, line.Path[^1]) + " " + _setup.Values[line.Value].Name, field.Number, field.Entries[line.Path[^1]].Item, Level: level)
                : Say(PivotRole.ColumnLabel, PivotWord.Total, NameOf(field, line.Path[^1]), field.Number, field.Entries[line.Path[^1]].Item, level);
        }
        if (level >= _setup.Columns.Count)
        {
            return new PivotCell(PivotRole.ValueHeading, _setup.Values[line.Value].Name, line.Value, Level: level);
        }
        return level >= line.Repeat && level <= line.Level ? Label(PivotRole.ColumnLabel, Column(level), line.Path[level], level) : new PivotCell(PivotRole.ColumnLabel, CellValue.Empty, Level: level);
    }

    /// <summary>The filters above the table: name and choice.</summary>
    public (PivotCell Name, PivotCell Choice) Page(int index)
    {
        var page = _setup.Pages[index];
        var field = _setup.Fields[page.Field];
        var name = new PivotCell(PivotRole.PageName, field.Name, field.Number, Level: index);
        return (name, page.Entry is { } one ? Label(PivotRole.PageValue, field, one, index)
            : Say(PivotRole.PageValue, field.Entries.Any(e => e.Hidden) ? PivotWord.Several : PivotWord.All, null, field.Number, -1, index));
    }
}
