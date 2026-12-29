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
internal enum PivotWord : byte
{
    None, Rows, Columns, Values, Grand, GrandOf, Total, Blank, All, Several, Result,

    /// <summary>In the order of <see cref="PivotFunction"/>.</summary>
    OfSum, OfCount, OfAverage, OfMax, OfMin, OfProduct, OfCountNums, OfStdDev, OfStdDevp, OfVar, OfVarp,
}

internal enum PivotLineKind : byte { Item, Subtotal, Grand, Blank }

/// <summary>The words as this table has them; {0} stands for the name of an item or a value.</summary>
internal sealed class PivotWords(bool hungarian)
{
    private readonly Dictionary<PivotWord, string> _own = [];

    /// <summary>The same words, with Excel's own one for the total of a group, unless the table shows another already.</summary>
    public PivotWords AsExcel()
    {
        var words = new PivotWords(hungarian);
        foreach (var (word, text) in _own)
        {
            words._own[word] = text;
        }
        words._own.TryAdd(PivotWord.Total, this[PivotWord.OfSum] is var sum && hungarian ? sum : this[PivotWord.Total]);
        return words;
    }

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
        (PivotWord.Several, true) => "(Több tétel)",
        (PivotWord.Several, _) => "(Multiple Items)",
        (PivotWord.Result, true) => "Összeg",
        (PivotWord.Result, _) => "Total",
        (PivotWord.OfSum, true) => "{0} Összeg",
        (PivotWord.OfSum, _) => "{0} Sum",
        (PivotWord.OfCount or PivotWord.OfCountNums, true) => "{0} Mennyiség",
        (PivotWord.OfCount or PivotWord.OfCountNums, _) => "{0} Count",
        (PivotWord.OfAverage, true) => "{0} Átlag",
        (PivotWord.OfAverage, _) => "{0} Average",
        (PivotWord.OfMax, true) => "{0} Maximum",
        (PivotWord.OfMax, _) => "{0} Max",
        (PivotWord.OfMin, true) => "{0} Minimum",
        (PivotWord.OfMin, _) => "{0} Min",
        (PivotWord.OfProduct, true) => "{0} Szorzat",
        (PivotWord.OfProduct, _) => "{0} Product",
        (PivotWord.OfStdDev, true) => "{0} Szórás",
        (PivotWord.OfStdDev, _) => "{0} StdDev",
        (PivotWord.OfStdDevp, true) => "{0} Szórásp",
        (PivotWord.OfStdDevp, _) => "{0} StdDevp",
        (PivotWord.OfVar, true) => "{0} Variancia",
        (PivotWord.OfVar, _) => "{0} Var",
        (PivotWord.OfVarp, true) => "{0} Varp",
        (PivotWord.OfVarp, _) => "{0} Varp",
        _ => "",
    };

    /// <summary>The word for a total of its own kind under a group.</summary>
    public static PivotWord For(PivotFunction f) => (PivotWord)((int)PivotWord.OfSum + (int)f);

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

    /// <summary>Whether a text says this about anything at all: "… total".</summary>
    public bool Fits(PivotWord word, string stored) => this[word].Split("{0}") is [var before, var after] && stored.Length > before.Length + after.Length && stored.StartsWith(before, StringComparison.Ordinal) && stored.EndsWith(after, StringComparison.Ordinal);
}

/// <summary>A group of the rows or columns: the items on the way to it.</summary>
/// <param name="place">Its item, by its place among the entries of the field.</param>
internal sealed class PivotNode(int id, PivotNode? parent, int place)
{
    public int Id { get; } = id;

    public PivotNode? Parent { get; } = parent;

    public int Place { get; } = place;

    /// <summary>How many items lead to it.</summary>
    public int Depth { get; } = parent is null ? 0 : parent.Depth + 1;

    public Dictionary<int, PivotNode>? Children { get; set; }

    /// <summary>When the data was gone through last, something belonged to it.</summary>
    public int Seen { get; set; }

    /// <summary>A filter leaves it out.</summary>
    public bool IsOut { get; set; }
}

/// <summary>A row or a column of the table behind its headings.</summary>
/// <param name="Path">Which item of each field, by its place among the entries, and which of the values, where their names stand among the fields; for a total only the fields it belongs to.</param>
/// <param name="Repeat">So many of them are the same as in the line before and are not written again.</param>
/// <param name="Filled">False for the line of a group whose total stands below it.</param>
/// <param name="Value">Which value, where the lines stand for several.</param>
/// <param name="Function">For a total worked out in a way of its own.</param>
internal sealed record PivotLine(PivotLineKind Kind, int[] Path, int Repeat, bool Filled, int Value, PivotNode Node, PivotFunction? Function = null)
{
    /// <summary>Stands in a path for a field whose items are folded away, or that a total is not about.</summary>
    public const int Skipped = -1;

    public int Level => Path.Length - 1;
}

/// <param name="Word">The word of the program in it, with <paramref name="Argument"/> put into it.</param>
/// <param name="Field">The field a label belongs to; the value of a result.</param>
/// <param name="Tail">Follows the word.</param>
internal readonly record struct PivotCell(PivotRole Role, CellValue Value, int Field = -1, int Item = -1, PivotWord Word = PivotWord.None, string? Argument = null, int Level = 0, string? Tail = null);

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

        /// <summary>What calculated items add to a result; it can no longer be told from what it was worked out.</summary>
        public double Extra;
        public bool HasExtra;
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

        /// <summary>Takes in the result of a calculated item.</summary>
        public void AddResult(PivotFunction f, CellValue v)
        {
            if (v.IsError)
            {
                (HasError, Error, HasExtra) = (true, HasError ? Error : v.Error, true);
                return;
            }
            Extra = !HasExtra ? v.Number : f switch { PivotFunction.Max => Math.Max(Extra, v.Number), PivotFunction.Min => Math.Min(Extra, v.Number), _ => Extra + v.Number };
            HasExtra = true;
        }

        public readonly CellValue Result(PivotFunction f)
        {
            if (HasExtra)
            {
                if (HasError)
                {
                    return Error;
                }
                return f switch
                {
                    PivotFunction.Max => Numbers == 0 ? Extra : Math.Max(Max, Extra), PivotFunction.Min => Numbers == 0 ? Extra : Math.Min(Min, Extra), PivotFunction.Count => Count + Extra, PivotFunction.CountNums => Numbers + Extra, _ => Sum + Rest + Extra,
                };
            }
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

    /// <summary>The rows or the columns: their fields, and the groups found for them.</summary>
    private sealed class Axis(IReadOnlyList<int> levels, IReadOnlyList<int> fields, bool down, bool every)
    {
        public bool Down { get; } = down;

        /// <summary>The fields with the names of the values among them.</summary>
        public IReadOnlyList<int> Levels { get; } = levels;

        public IReadOnlyList<int> Fields { get; } = fields;

        /// <summary>Where the names of the values stand; -1 when they do not.</summary>
        public int ValuesAt { get; } = levels.Count == fields.Count ? -1 : levels.ToList().IndexOf(PivotTable.Values);

        public PivotNode Root { get; } = new(0, null, -1);

        /// <summary>The totals of the items of the last field over all groups, where the table has them at its end.</summary>
        public Dictionary<int, PivotNode>? Every { get; } = every ? [] : null;

        public int Nodes { get; set; } = 1;

        /// <summary>The groups the row of the data that is looked at belongs to, from all of them to the smallest.</summary>
        public PivotNode[] Path { get; } = new PivotNode[fields.Count + (every ? 2 : 1)];

        public PivotNode Child(PivotNode node, int place) => (node.Children ??= []).TryGetValue(place, out var next) ? next : node.Children[place] = new PivotNode(Nodes++, node, place);

        public PivotNode Whole(int place) => Every!.TryGetValue(place, out var known) ? known : Every[place] = new PivotNode(Nodes++, null, place);

        /// <summary>The same way as to a node, but with another item at one level; null when there is no such group.</summary>
        public static PivotNode? Swap(PivotNode node, int level, int place)
        {
            if (node.Depth <= level)
            {
                return null;
            }
            var rest = new Stack<int>();
            for (; node.Depth > level + 1; node = node.Parent!)
            {
                rest.Push(node.Place);
            }
            var at = node.Parent!.Children!.GetValueOrDefault(place);
            while (at is not null && rest.TryPop(out var next))
            {
                at = at.Children?.GetValueOrDefault(next);
            }
            return at;
        }
    }

    private readonly PivotSetup _setup;
    private readonly PivotData _data;
    private readonly Workbook _book;
    private readonly bool _date1904;
    private readonly CultureInfo _culture;
    private readonly Dictionary<long, Sums[]> _sums = [];
    private readonly Axis _down, _across;
    private readonly int[] _labelColumn;

    /// <summary>What is added up from the data: a column in some way. A calculated field needs the sums of several.</summary>
    private readonly List<(int Column, PivotFunction Function)> _measures = [];
    private readonly int[] _measureOf;
    private readonly Dictionary<int, int[]> _partsOf = [];

    /// <summary>For each field that is used the items that are left out.</summary>
    private readonly Dictionary<int, bool[]> _out = [];
    private int _pass;

    /// <param name="formats">In which format the items of a field are shown, by its number.</param>
    public PivotLayout(PivotSetup setup, PivotData data, PivotWords words, Func<int, string> formats, Workbook book)
    {
        (_setup, _data, Words, Formats, _book, _culture, _date1904) = (setup, data, words, formats, book, book.Culture, book.Date1904);
        // With the names of several values among them, a group closed, or only the largest shown, Excel leaves these totals out.
        bool Every(IReadOnlyList<int> fields) => fields.Count > 1 && setup.Fields[fields[^1]].HasOwnSubtotals && !(setup.Several && setup.ValuesDown == ReferenceEquals(fields, setup.Rows)) && !setup.Filters.Any(f => f.IsOfResults && fields.Contains(f.Field)) && !fields.SkipLast(1).Any(f => setup.Fields[f].Entries.Any(e => e.Folded));
        _down = new Axis(setup.Axis(true), setup.Rows, true, Every(setup.Rows));
        _across = new Axis(setup.Axis(false), setup.Columns, false, Every(setup.Columns));
        _labelColumn = new int[_down.Levels.Count];
        for (var i = 1; i < _labelColumn.Length; i++)
        {
            _labelColumn[i] = _labelColumn[i - 1] + (SharesColumn(_down, i - 1) ? 0 : 1);
        }
        // Without fields down the name of the only value stands there, as long as there are columns to tell from it.
        LabelColumns = _labelColumn.Length > 0 ? _labelColumn[^1] + 1 : setup.Columns.Count > 0 && !setup.Several ? 1 : 0;
        HeadingRows = setup.Columns.Count > 0 ? (IsHeadless ? 0 : 1) + _across.Levels.Count : setup.ValuesRow || IsClassicSingle ? 2 : setup is { Headings: false, Several: true, ValuesDown: true } ? 0 : 1;
        _measureOf = [.. setup.Values.Select((v, i) => Measure(v))];
        Work();
        Rows = Lines(_down);
        Columns = Lines(_across);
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

    /// <summary>In the form of Excel 2003 a single value has a heading of its own, and a word below it.</summary>
    private bool IsClassicSingle => _setup is { Classic: true, Several: false, Columns.Count: 0, Rows.Count: > 0 };

    /// <summary>The first row would be empty: the names of the fields are not shown, and several values have their names elsewhere.</summary>
    private bool IsHeadless => _setup is { Headings: false, Several: true, Columns.Count: > 0 };

    /// <summary>The sum of the sizes of the numbers of each value: what the last digits of a total can be off by.</summary>
    public double[] Sizes { get; private set; } = [];

    /// <summary>The field at a level; null for the names of the values.</summary>
    private PivotField? FieldAt(Axis axis, int level) => axis.Levels[level] is >= 0 and var f ? _setup.Fields[f] : null;

    private bool SharesColumn(Axis axis, int level) => FieldAt(axis, level) is { } f ? f.SharesColumn : _setup.ValuesCompact && _setup.ValuesOutline;

    // ---- Putting the rows of the data together ----

    private int MeasureOf(int column, PivotFunction function)
    {
        if (_measures.IndexOf((column, function)) is >= 0 and var known)
        {
            return known;
        }
        _measures.Add((column, function));
        return _measures.Count - 1;
    }

    private int Measure(PivotValue value)
    {
        var field = _setup.Fields[value.Field];
        if (field.Formula is null)
        {
            return MeasureOf(field.Column, value.Function);
        }
        Needs(field, 0);
        return -1;

        void Needs(PivotField f, int depth)
        {
            if (depth > 50)
            {
                throw new EditRefusedException("pivot.cannot.calculated");
            }
            if (_partsOf.ContainsKey(f.Number))
            {
                return;
            }
            // Always their sums, whatever is asked for. Other calculated fields are noted down as such.
            var parts = new int[f.Formula!.Names.Count];
            for (var i = 0; i < parts.Length; i++)
            {
                var other = _setup.Fields.FirstOrDefault(x => string.Equals(x.Source, f.Formula.Names[i].Field, StringComparison.OrdinalIgnoreCase)) ?? throw new EditRefusedException("pivot.cannot.columnGone", f.Formula.Names[i].Field);
                if (other.Formula is not null)
                {
                    Needs(other, depth + 1);
                    parts[i] = -1 - other.Number;
                }
                else
                {
                    parts[i] = MeasureOf(other.Column, PivotFunction.Sum);
                }
            }
            _partsOf[f.Number] = parts;
        }
    }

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

    /// <summary>The item of the field a value of the column belongs to: itself, or its month, its range, its group.</summary>
    internal static int ItemOf(PivotField field, PivotColumn column, int value, bool date1904) => field.Group is { } group ? group.Of(column.Items[value], value, date1904) : value;

    /// <summary>Filters work one after the other: a later one sees only what those before it have left.</summary>
    private void Work()
    {
        // A slicer leaves out items of fields that are not shown as well.
        var used = _setup.Rows.Concat(_setup.Columns).Concat(_setup.Pages.Select(p => p.Field)).Concat(_setup.Fields.Where(f => f.Column >= 0 && f.Entries.Any(e => e.Hidden)).Select(f => f.Number)).Distinct().ToList();
        foreach (var f in used)
        {
            var one = _setup.Pages.FirstOrDefault(p => p.Field == f)?.Entry;
            _out[f] = [.. _setup.Fields[f].Entries.Select((e, p) => one is { } o ? p != o : e.Hidden)];
        }
        // Hidden items of a field with calculated ones still count for these.
        var eval = new Eval(_book, _book.Sheets[0], 0, 0);
        foreach (var filter in _setup.Filters)
        {
            var field = _setup.Fields[filter.Field];
            if (filter.IsOfDays && (field.Group is not null || !_setup.Rows.Contains(filter.Field) && !_setup.Columns.Contains(filter.Field)))
            {
                // It goes by the days themselves, whether they are shown, put together by month, or not there at all.
                var column = _data.Columns[field.Column];
                _daysOut.Add((filter.Field, column.Rows, [.. column.Items.Select(i => !filter.Keeps(i, "", eval, _date1904))]));
                continue;
            }
            var gone = _out[filter.Field];
            if (!filter.IsOfResults)
            {
                for (var i = 0; i < gone.Length; i++)
                {
                    gone[i] |= !filter.Keeps(ItemAt(field, i), NameOf(field, i), eval, _date1904);
                }
                continue;
            }
            Collect();
            var axis = _setup.Rows.Contains(filter.Field) ? _down : _across;
            var level = axis.Fields.ToList().IndexOf(filter.Field);
            // What goes the other way stays, even if nothing of it is left.
            var other = axis.Down ? _across : _down;
            _kept.UnionWith(Enumerable.Range(1, other.Fields.Count).SelectMany(d => NodesAt(other.Root, d)).Select(n => (other, n)));
            foreach (var parent in NodesAt(axis.Root, level).ToList())
            {
                var children = Visible(parent).ToList();
                var stay = filter.Keeps([.. children.Select(c => axis.Down ? Raw(c, _across.Root, filter.Measure!.Value, null) : Raw(_down.Root, c, filter.Measure!.Value, null))]);
                for (var i = 0; i < children.Count; i++)
                {
                    children[i].IsOut |= !stay[i];
                }
            }
        }
        Collect();
    }

    private readonly HashSet<(Axis Axis, PivotNode Node)> _kept = [];

    /// <summary>What a timeline leaves out, for each value of a column of days.</summary>
    private readonly List<(int Field, int[] Rows, bool[] Out)> _daysOut = [];

    /// <summary>No filter leaves out the group or one it is a part of.</summary>
    private bool IsLeft(Axis axis, PivotNode node) => node.Parent is null || !node.IsOut && !_out[axis.Fields[node.Depth - 1]][node.Place] && IsLeft(axis, node.Parent);

    private IEnumerable<PivotNode> Visible(PivotNode node) => node.Children is null ? [] : node.Children.Values.Where(c => c.Seen == _pass);

    private IEnumerable<PivotNode> NodesAt(PivotNode node, int depth) => node.Depth == depth ? [node] : Visible(node).SelectMany(c => NodesAt(c, depth));

    private void Collect()
    {
        _pass++;
        _sums.Clear();
        _chains.Clear();
        var calculated = _setup.CalculatedItems.Select(c => c.Field).ToHashSet();
        var used = _out.Keys.ToList();
        var places = used.ToDictionary(f => f, f => PlacesOf(_setup.Fields[f], _data.Columns[_setup.Fields[f].Column], _date1904));
        int[] Across(int f) => _data.Columns[_setup.Fields[f].Column].Rows;
        // What a filter leaves out, for each value of its column.
        var filters = _daysOut.Select(d => (d.Rows, d.Out, IsPart: false)).ToList();
        foreach (var f in used)
        {
            var hidden = places[f].Select(p => p >= 0 && _out[f][p]).ToArray();
            if (hidden.Any(h => h))
            {
                filters.Add((Across(f), hidden, calculated.Contains(f)));
            }
        }
        var rows = _setup.Rows.Select(f => (Across(f), places[f])).ToArray();
        var columns = _setup.Columns.Select(f => (Across(f), places[f])).ToArray();
        var measures = _measures.Select(m => _data.Columns[m.Column]).ToArray();
        Sizes = new double[_setup.Values.Count];
        _down.Root.Seen = _across.Root.Seen = _pass;
        for (var r = 0; r < _data.Count; r++)
        {
            bool left = false, part = false;
            foreach (var (of, hidden, isPart) in filters)
            {
                if (hidden[of[r]])
                {
                    left |= !isPart;
                    part |= isPart;
                }
            }
            if (left || !Walk(_down, rows, r, !part) || !Walk(_across, columns, r, !part))
            {
                continue;
            }
            for (var m = 0; m < measures.Length; m++)
            {
                var value = measures[m].At(r).Value;
                if (part)
                {
                    // It is not shown, but a calculated item may be made of it.
                    At(_down.Path[_down.Fields.Count], _across.Path[_across.Fields.Count])[m].Add(value);
                    continue;
                }
                foreach (var i in _down.Path)
                {
                    foreach (var j in _across.Path)
                    {
                        At(i, j)[m].Add(value);
                    }
                }
            }
            for (var v = 0; v < _measureOf.Length && !part; v++)
            {
                Sizes[v] += _measureOf[v] >= 0 && measures[_measureOf[v]].At(r).Value is { IsNumber: true } n ? Math.Abs(n.Number) : 0;
            }
        }
        foreach (var (axis, node) in _kept)
        {
            node.Seen = IsLeft(axis, node) ? _pass : node.Seen;
        }
        foreach (var item in _setup.CalculatedItems)
        {
            Add(item);
        }
    }

    /// <summary>For each item of a field, whether the filters of all other fields leave anything of it; those that choose by results do not count.</summary>
    public bool[] HasData(int field)
    {
        var own = _setup.Fields[field];
        var place = PlacesOf(own, _data.Columns[own.Column], _date1904);
        var rows = _data.Columns[own.Column].Rows;
        var filters = _daysOut.Where(d => d.Field != field).Select(d => (d.Rows, d.Out)).ToList();
        foreach (var (f, gone) in _out.Where(o => o.Key != field && o.Value.Contains(true)))
        {
            var column = _data.Columns[_setup.Fields[f].Column];
            filters.Add((column.Rows, [.. PlacesOf(_setup.Fields[f], column, _date1904).Select(p => p >= 0 && gone[p])]));
        }
        var there = own.Entries.Select(e => e.Calculated).ToArray();
        for (var r = 0; r < _data.Count; r++)
        {
            if (place[rows[r]] is >= 0 and var p && !there[p] && !filters.Exists(f => f.Out[f.Rows[r]]))
            {
                there[p] = true;
            }
        }
        return there;
    }

    private Sums[] At(PivotNode row, PivotNode column)
    {
        var key = ((long)row.Id << 32) | (uint)column.Id;
        if (!_sums.TryGetValue(key, out var sums))
        {
            _sums[key] = sums = new Sums[_measures.Count];
        }
        return sums;
    }

    /// <summary>Finds the groups of a row of the data, from all of them to the smallest; false when a filter leaves one of them out.</summary>
    private bool Walk(Axis axis, (int[] Rows, int[] Places)[] fields, int row, bool isSeen)
    {
        var node = axis.Path[0] = axis.Root;
        for (var i = 0; i < fields.Length; i++)
        {
            var place = fields[i].Places[fields[i].Rows[row]];
            if (place < 0)
            {
                throw new EditRefusedException("pivot.cannot.items");
            }
            axis.Path[i + 1] = node = axis.Child(node, place);
            if (node.IsOut)
            {
                return false;
            }
        }
        if (isSeen)
        {
            for (var i = 1; i <= fields.Length; i++)
            {
                axis.Path[i].Seen = _pass;
            }
        }
        if (axis.Every is not null)
        {
            axis.Path[^1] = axis.Whole(node.Place);
            axis.Path[^1].Seen = _pass;
        }
        return true;
    }

    /// <summary>
    /// Works out an item from others of its field: for each combination of all other items by itself, and then into every total, as if
    /// the data had such rows.
    /// </summary>
    private void Add(PivotCalculatedItem item)
    {
        var field = _setup.Fields[item.Field];
        var own = field.Entries.ToList().FindIndex(e => e.Item == item.Item);
        if (own < 0)
        {
            return;
        }
        var isDown = _setup.Rows.Contains(item.Field);
        var (axis, other) = isDown ? (_down, _across) : (_across, _down);
        var level = axis.Fields.ToList().IndexOf(item.Field);
        var parts = item.Parts.Select(p => field.Entries.ToList().FindIndex(e => e.Item == p)).ToArray();
        // Every combination of the items of all other fields, whether the data has it or not.
        List<int[]> Ways(Axis a, int from, int to)
        {
            List<int[]> ways = [[]];
            for (var l = from; l < to; l++)
            {
                var items = NodesAt(a.Root, l + 1).Select(n => n.Place).Distinct().Order().ToList();
                if ((double)ways.Count * items.Count > 100_000)
                {
                    throw new EditRefusedException("pivot.tooLarge");
                }
                ways = [.. ways.SelectMany(w => items.Select(i => (int[])[.. w, i]))];
            }
            return ways;
        }
        PivotNode? Follow(Axis a, PivotNode node, int[] way)
        {
            foreach (var place in way)
            {
                node = a.Child(node, place);
                if (node.IsOut)
                {
                    return null;
                }
            }
            return node;
        }
        var above = Ways(axis, 0, level).Select(w => Follow(axis, axis.Root, w)).OfType<PivotNode>().ToList();
        var rests = Ways(axis, level + 1, axis.Fields.Count);
        var across = Ways(other, 0, other.Fields.Count).Select(w => Follow(other, other.Root, w)).OfType<PivotNode>().ToList();
        if ((double)rests.Count * above.Count * across.Count > 1_000_000)
        {
            throw new EditRefusedException("pivot.tooLarge");
        }
        foreach (var (parent, rest, beside) in above.SelectMany(a => rests.SelectMany(r => across.Select(b => (a, r, b)))))
        {
            var results = new CellValue[_measures.Count];
            for (var m = 0; m < results.Length; m++)
            {
                var measure = m;
                results[m] = item.Formula.Work(_book, i =>
                {
                    var node = parts[i] < 0 ? null : parent.Children?.GetValueOrDefault(parts[i]);
                    foreach (var place in rest)
                    {
                        node = node?.Children?.GetValueOrDefault(place);
                    }
                    return node is null || !_sums.TryGetValue(isDown ? ((long)node.Id << 32) | (uint)beside.Id : ((long)beside.Id << 32) | (uint)node.Id, out var sums) ? CellValue.Empty : sums[measure].Result(_measures[measure].Function);
                });
            }
            var made = axis.Child(parent, own);
            foreach (var place in rest)
            {
                made = axis.Child(made, place);
            }
            var isOut = _out[item.Field][own] || Line(made).Any(n => n.IsOut) || rest.Where((p, i) => _out[axis.Fields[level + 1 + i]][p]).Any() || Line(beside).Any(n => n.IsOut);
            foreach (var i in isOut ? [made] : Line(made))
            {
                foreach (var j in isOut ? [beside] : Line(beside))
                {
                    var sums = isDown ? At(i, j) : At(j, i);
                    for (var m = 0; m < results.Length; m++)
                    {
                        sums[m].AddResult(_measures[m].Function, results[m]);
                    }
                    if (!isOut)
                    {
                        i.Seen = j.Seen = _pass;
                    }
                }
            }
        }

        static List<PivotNode> Line(PivotNode n) => n.Parent is null ? [n] : [.. Line(n.Parent), n];
    }

    /// <summary>The months or years that are there at all in the data, hidden ones included.</summary>
    public HashSet<int> GroupsWithData(PivotField field)
    {
        var column = _data.Columns[field.Column];
        var places = PlacesOf(field, column, _date1904);
        var used = column.Used();
        return [.. places.Where((p, i) => p >= 0 && used[i])];
    }

    // ---- The results ----

    /// <summary>What a value comes to for a row and a column, before it is held against others.</summary>
    /// <param name="function">Another way to work it out than its own, for totals.</param>
    private CellValue Raw(PivotNode row, PivotNode column, int value, PivotFunction? function)
    {
        var sums = _sums.GetValueOrDefault(((long)row.Id << 32) | (uint)column.Id);
        return _measureOf[value] is >= 0 and var m ? sums is null ? CellValue.Empty : sums[m].Result(function ?? _measures[m].Function) : Calculated(_setup.Fields[_setup.Values[value].Field], sums);
    }

    private CellValue Calculated(PivotField field, Sums[]? sums)
    {
        var parts = _partsOf[field.Number];
        return field.Formula!.Work(_book, i => parts[i] < 0 ? Calculated(_setup.Fields[-1 - parts[i]], sums) : sums is null ? CellValue.Empty : sums[parts[i]].Result(PivotFunction.Sum));
    }

    /// <summary>A result the way the table shows it.</summary>
    /// <param name="downFunction">For a line with a total of its own kind.</param>
    /// <param name="acrossFunction">The same for a column. What a result is held against is another cell of the table: one in the same column, for example, is worked out the way of that column.</param>
    /// <param name="isTop">The total stands in the line of its group, above the items.</param>
    /// <param name="isNothing">There cannot be anything in the cell, whatever the data is: not even the word for missing results.</param>
    private CellValue Shown(PivotNode row, PivotNode column, int value, PivotFunction? downFunction, PivotFunction? acrossFunction, bool isTop, out bool isNothing)
    {
        isNothing = false;
        var v = _setup.Values[value];
        // Where something is shown as a part of the group above, totals beside the names of the groups are always the usual ones.
        var own = Raw(row, column, value, isTop && _setup.Values.Any(x => x.Show == PivotShow.PercentOfParentRow) ? acrossFunction : downFunction ?? acrossFunction);
        switch (v.Show)
        {
            case PivotShow.Plain:
                return own;
            case PivotShow.PercentOfTotal:
                return Share(own, Raw(_down.Root, _across.Root, value, null));
            case PivotShow.PercentOfColumn:
                return Share(own, Raw(_down.Root, column, value, acrossFunction));
            case PivotShow.PercentOfRow:
                return Share(own, Raw(row, _across.Root, value, downFunction));
            case PivotShow.PercentOfParentRow:
                var above = Raw(row.Parent ?? row, column, value, acrossFunction);
                // Where only the largest are shown, columns stay that have nothing any more: there each of the first groups is a part of what is not shown.
                return above.IsEmpty && row.Depth == 1 && column.Parent is not null && _setup.Filters.Any(f => f.IsOfResults && f.Field == _setup.Rows[0]) ? 0.0 : OfParent(own, above);
            case PivotShow.PercentOfParentColumn when _across.Fields.Count == 0:
                isNothing = true;
                return CellValue.Empty;
            case PivotShow.PercentOfParentColumn:
                return OfParent(own, Raw(row, column.Parent ?? column, value, downFunction));
            case PivotShow.Index:
                var (all, across, down) = (Raw(_down.Root, _across.Root, value, null), Raw(row, _across.Root, value, downFunction), Raw(_down.Root, column, value, acrossFunction));
                return own.IsError ? own : all.IsError ? all : across.IsError ? across : down.IsError ? down : across.Number * down.Number == 0 || all.Number == 0 ? ErrorCode.Div0 : own.IsEmpty ? 0.0 : own.Number * all.Number / (across.Number * down.Number);
        }
        // The rest goes from item to item of one field; what lies above that field shows nothing.
        var isDown = _setup.Rows.Contains(v.BaseField);
        if (!isDown && !_setup.Columns.Contains(v.BaseField) || v.HasBaseItem && v.BaseItem < PivotValue.Previous && v.BaseItem >= 0 && _out[v.BaseField].ElementAtOrDefault(v.BaseItem))
        {
            return ErrorCode.NA;
        }
        var axis = isDown ? _down : _across;
        var (here, level) = (isDown ? row : column, axis.Fields.ToList().IndexOf(v.BaseField));
        // From one total to the next of the same kind.
        var (kind, own1, other) = (downFunction ?? acrossFunction, isDown ? downFunction : acrossFunction, isDown ? acrossFunction : downFunction);
        CellValue Of(PivotNode n) => isDown ? Raw(n, column, value, kind) : Raw(row, n, value, kind);
        if (here.Depth <= level)
        {
            // Of what is folded away there is nothing to go through. Only with the names of the values below it a closed group is taken for a single item.
            var isClosed = here.Depth > 0 && _setup.Fields[axis.Fields[here.Depth - 1]].Entries[here.Place].Folded;
            if (isClosed && axis.ValuesAt > level)
            {
                return v.HasBaseItem && v.BaseItem < PivotValue.Previous ? ErrorCode.NA
                    : v.Show is PivotShow.DifferenceFrom or PivotShow.PercentDifferenceFrom || own.IsError && (v.Show is PivotShow.PercentOf or PivotShow.PercentOfParent) ? CellValue.Empty : own.IsError || own.IsEmpty || v.Show == PivotShow.RunningTotal ? own : 1.0;
            }
            isNothing = !isClosed || v.Show is PivotShow.PercentOfParent or PivotShow.RankAscending or PivotShow.RankDescending;
            // An error is told even there, where it goes by parts and places.
            if (isNothing && own.IsError && (v.Show is PivotShow.PercentOfRunningTotal or PivotShow.RankAscending or PivotShow.RankDescending))
            {
                isNothing = false;
                return own;
            }
            return isNothing ? CellValue.Empty : ErrorCode.NA;
        }
        if (v.HasBaseItem && v.BaseItem < PivotValue.Previous && !IsShown(v.BaseField, v.BaseItem))
        {
            return ErrorCode.NA;
        }
        var (step, rest) = (here, "");
        for (; step.Depth > level + 1; step = step.Parent!)
        {
            rest += " " + step.Place;
        }
        if (v.Show == PivotShow.PercentOfParent)
        {
            isNothing = here == step && kind is not null && !isTop;
            return isNothing || own.IsError ? CellValue.Empty : here == step && own.IsEmpty && isDown && axis.ValuesAt > level ? 1.0 : OfParent(own, Of(step));
        }
        var key = (step.Parent!, rest, isDown ? column : row, value, kind);
        if (!_chains.TryGetValue(key, out var chain))
        {
            // The other items of the field that have such a group, in the order of the table; those folded away are not there for Excel.
            var nodes = Ordered(step.Parent!, axis).Select(n => n.Depth == here.Depth ? n : Axis.Swap(here, level, n.Place)).Where(n => n?.Seen == _pass && !IsFoldedAway(axis, n)).Select(n => n!).ToList();
            // Of whole groups only those count that have such a total in the table; for their places those of all kinds count.
            var kinds = here.Depth == level + 1 && level < axis.Fields.Count - 1 ? _setup.Fields[v.BaseField].Subtotals : null;
            IReadOnlyList<PivotFunction?> KindsOf(PivotNode n) => _setup.Fields[v.BaseField].Entries[n.Place].Folded ? PivotField.UsualSubtotal : kinds!;
            var all = kinds is null || kinds is [null] ? null : nodes.SelectMany(n => KindsOf(n).Select(k => isDown ? Raw(n, column, value, k ?? other) : Raw(row, n, value, k ?? other))).ToList();
            nodes = kinds is null ? nodes : [.. nodes.Where(n => KindsOf(n).Contains(own1))];
            _chains[key] = chain = new Chain(nodes, [.. nodes.Select(Of)], all);
        }
        if (!chain.At.TryGetValue(here, out var at))
        {
            return ErrorCode.NA;
        }
        switch (v.Show)
        {
            case PivotShow.RunningTotal:
                return chain.Sums[at];
            case PivotShow.PercentOfRunningTotal:
                return OfParent(chain.Sums[at], here == step ? OfGroup(step.Parent!) : chain.Values.All(x => x.IsEmpty) ? CellValue.Empty : chain.Sums[^1]);
            case PivotShow.RankAscending or PivotShow.RankDescending:
                // Two of the same size have the same place, and the next one follows right behind.
                return !own.IsNumber ? own : Array.BinarySearch(chain.Sizes, own.Number) is var place && v.Show == PivotShow.RankAscending ? place + 1.0 : chain.Sizes.Length - place;
        }
        // The total of a group is the first one the table has for it; where it has none, that of the group around it. With the names of the values between them it is the usual one.
        CellValue OfGroup(PivotNode group)
        {
            if (axis.ValuesAt >= 0)
            {
                // What stands right below the names of the values is a part of everything.
                group = axis.ValuesAt == level ? axis.Root : group;
                return isDown ? Raw(group, column, value, other) : Raw(row, group, value, other);
            }
            while (group.Parent is not null && _setup.Fields[axis.Fields[group.Depth - 1]].Subtotals.Count == 0)
            {
                group = group.Parent;
            }
            var f = (group.Parent is null ? null : _setup.Fields[axis.Fields[group.Depth - 1]].Subtotals[0]) ?? other;
            return isDown ? Raw(group, column, value, f) : Raw(row, group, value, f);
        }

        var to = v.BaseItem == PivotValue.Previous ? Math.Max(0, at - 1) : v.BaseItem == PivotValue.Next ? Math.Min(chain.Nodes.Count - 1, at + 1) : v.BaseItem == step.Place ? at : chain.Nodes.FindIndex(n => PlaceAt(n, level) == v.BaseItem);
        if (to < 0)
        {
            return ErrorCode.NA;
        }
        if (to == at)
        {
            return v.Show == PivotShow.PercentOf && own.IsNumber ? own.Number == 0 ? ErrorCode.Div0 : 1.0 : CellValue.Empty;
        }
        var from = chain.Values[to];
        if (own.IsError || from.IsError)
        {
            return own.IsError ? own : from;
        }
        if (v.Show == PivotShow.DifferenceFrom)
        {
            return (own.IsEmpty ? 0 : own.Number) - (from.IsEmpty ? 0 : from.Number);
        }
        return own.IsEmpty ? ErrorCode.Null : from.IsEmpty ? CellValue.Empty : from.Number == 0 ? ErrorCode.Div0 : v.Show == PivotShow.PercentOf ? own.Number / from.Number : (own.Number - from.Number) / from.Number;

        static int PlaceAt(PivotNode n, int level)
        {
            while (n.Depth > level + 1)
            {
                n = n.Parent!;
            }
            return n.Place;
        }

        static CellValue Share(CellValue part, CellValue whole) => part.IsError ? part : whole.IsError ? whole : whole.IsEmpty || whole.Number == 0 ? ErrorCode.Div0 : (part.IsEmpty ? 0 : part.Number) / whole.Number;

        // Where the group it is a part of has nothing at all, or comes to 0, nothing is shown.
        static CellValue OfParent(CellValue part, CellValue whole) => whole.IsEmpty || !part.IsError && whole is { IsNumber: true, Number: 0 } ? CellValue.Empty : Share(part, whole);
    }

    /// <summary>The results of the items of a field one after the other, all else being the same.</summary>
    private sealed class Chain
    {
        /// <param name="all">All results a place is counted among, where these are more than the values.</param>
        public Chain(List<PivotNode> nodes, CellValue[] values, IReadOnlyList<CellValue>? all)
        {
            (Nodes, Values, Sums) = (nodes, values, new CellValue[values.Length]);
            CellValue sum = 0.0;
            for (var i = 0; i < values.Length; i++)
            {
                At[nodes[i]] = i;
                sum = sum.IsError ? sum : values[i].IsError ? values[i] : sum.Number + (values[i].IsNumber ? values[i].Number : 0);
                Sums[i] = sum;
            }
            Sizes = [.. (all ?? values).Where(v => v.IsNumber).Select(v => v.Number).Distinct().Order()];
        }

        public List<PivotNode> Nodes { get; }

        public Dictionary<PivotNode, int> At { get; } = [];

        public CellValue[] Values { get; }

        /// <summary>Each with all before it.</summary>
        public CellValue[] Sums { get; }

        /// <summary>Every different result once, the smallest first.</summary>
        public double[] Sizes { get; }
    }

    /// <summary>A group it is a part of is folded.</summary>
    private bool IsFoldedAway(Axis axis, PivotNode node) => node.Parent is { Parent: not null } above && (_setup.Fields[axis.Fields[above.Depth - 1]].Entries[above.Place].Folded || IsFoldedAway(axis, above));

    private readonly Dictionary<(PivotNode, string, PivotNode, int, PivotFunction?), Chain> _chains = [];
    private readonly Dictionary<(int, int), bool> _shown = [];

    /// <summary>Whether an item stands anywhere in the table.</summary>
    private bool IsShown(int field, int place)
    {
        if (!_shown.TryGetValue((field, place), out var yes))
        {
            var axis = _setup.Rows.Contains(field) ? _down : _across;
            _shown[(field, place)] = yes = NodesAt(axis.Root, axis.Fields.ToList().IndexOf(field) + 1).Any(n => n.Place == place);
        }
        return yes;
    }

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
            var field = _setup.Rows.Concat(_setup.Columns).Concat(_setup.Pages.Select(p => p.Field)).Select(f => _setup.Fields[f]).FirstOrDefault(f => Same(f.Name, name)) ?? _out.Keys.Select(f => _setup.Fields[f]).FirstOrDefault(f => Same(f.Source, name));
            var place = field is null ? -1 : Enumerable.Range(0, field.Entries.Count).FirstOrDefault(i => Same(NameOf(field, i), item.IsText ? item.Text : item.ToString())
                || field.Group is null && field.Column >= 0 && item.IsNumber && _data.Columns[field.Column].Items[field.Entries[i].Item].Value is { IsNumber: true } n && n.Number.Equals(item.Number), -1);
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
        static PivotNode? Way(PivotNode root, IReadOnlyList<int> fields, Dictionary<int, int> chosen)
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
        if (Way(_down.Root, _setup.Rows, chosen) is not { } row || Way(_across.Root, _setup.Columns, chosen) is not { } column || !Rows.Any(l => l.Node == row && l.Filled) || !Columns.Any(l => l.Node == column && l.Filled))
        {
            return null;
        }
        return Shown(row, column, number, null, null, false, out _) is { IsEmpty: false } result ? result : 0.0;
    }

    // ---- The lines ----

    private List<PivotLine> Lines(Axis axis)
    {
        var lines = new List<PivotLine>();
        var (last, values) = (axis.Levels.Count - 1, _setup.Values.Count);
        void Add(PivotLineKind kind, int[] path, int repeat, bool filled, int value, PivotNode node, PivotFunction? function = null) => lines.Add(new PivotLine(kind, path, repeat, filled, value, node, function));
        if (axis.Levels.Count == 0)
        {
            Add(PivotLineKind.Item, [], 0, true, 0, axis.Root);
            return lines;
        }
        void Walk(PivotNode node, int[] path, int repeat, int value)
        {
            var level = path.Length;
            if (level == axis.ValuesAt)
            {
                for (var v = 0; v < values; v++)
                {
                    int[] with = [.. path, v];
                    var before = v == 0 ? repeat : level;
                    if (level == last)
                    {
                        Add(PivotLineKind.Item, with, before, true, v, node);
                    }
                    else if (axis.Down && _setup.ValuesOutline)
                    {
                        Add(PivotLineKind.Item, with, before, false, v, node);
                        Walk(node, with, level + 1, v);
                    }
                    else
                    {
                        Walk(node, with, before, v);
                    }
                }
                return;
            }
            var field = FieldAt(axis, level)!;
            // The names of the values, if they come later on, have to be told in the totals.
            var several = axis.ValuesAt > level;
            var isInner = level == last || several && axis.ValuesAt == level + 1 && level + 1 == last;
            var outline = axis.Down && field.Outline;
            var first = true;
            foreach (var child in Ordered(node, axis))
            {
                int[] here = [.. path, child.Place];
                var same = first ? repeat : level;
                first = false;
                if (level == last)
                {
                    Add(PivotLineKind.Item, here, same, true, Math.Max(0, value), child);
                    continue;
                }
                if (field.Entries[child.Place].Folded && !isInner)
                {
                    if (!several)
                    {
                        Add(PivotLineKind.Item, here, same, true, Math.Max(0, value), child);
                    }
                    else
                    {
                        if (outline)
                        {
                            Add(PivotLineKind.Item, here, same, false, 0, child);
                        }
                        for (var v = 0; v < values; v++)
                        {
                            Add(PivotLineKind.Item, [.. here, .. Enumerable.Repeat(PivotLine.Skipped, axis.ValuesAt - level - 1), v], v == 0 && !outline ? same : axis.ValuesAt, true, v, child);
                        }
                    }
                }
                else
                {
                    var top = outline && !isInner && !several && field.SubtotalTop && field.Subtotals.Count == 1;
                    if (outline)
                    {
                        Add(PivotLineKind.Item, here, same, top, Math.Max(0, value), child, top ? field.Subtotals[0] : null);
                    }
                    Walk(child, here, outline ? level + 1 : same, value);
                    foreach (var f in isInner || top ? [] : field.Subtotals)
                    {
                        for (var v = 0; v < (several ? values : 1); v++)
                        {
                            Add(PivotLineKind.Subtotal, here, level, true, several ? v : Math.Max(0, value), child, f);
                        }
                    }
                }
                // Never two of them one after the other.
                if (field.BlankLine && axis.Down && level < last && lines[^1].Kind != PivotLineKind.Blank)
                {
                    Add(PivotLineKind.Blank, here, level, false, 0, child);
                }
            }
        }
        Walk(axis.Root, [], 0, -1);
        if (axis.Every is { } every)
        {
            // At the end the items of the last field once more, each over all groups.
            var field = FieldAt(axis, last)!;
            var first = true;
            foreach (var place in Enumerable.Range(0, field.Entries.Count).Where(p => every.TryGetValue(p, out var n) && n.Seen == _pass))
            {
                foreach (var f in field.Subtotals)
                {
                    Add(PivotLineKind.Subtotal, [.. Enumerable.Repeat(PivotLine.Skipped, last), place], first ? 0 : last, true, 0, every[place], f);
                    first = false;
                }
            }
        }
        if (axis.Fields.Count > 0 && (axis.Down ? _setup.TotalRow : _setup.TotalColumn))
        {
            for (var v = 0; v < (axis.ValuesAt >= 0 ? values : 1); v++)
            {
                Add(PivotLineKind.Grand, [], 0, true, v, axis.Root);
            }
        }
        return lines;
    }

    /// <summary>The groups below one, in the order of the table.</summary>
    private IEnumerable<PivotNode> Ordered(PivotNode node, Axis axis)
    {
        var field = _setup.Fields[axis.Fields[node.Depth]];
        // Where only the largest are shown, or those above some result, what has none is not among them.
        if (field.ShowsAll && !_setup.Filters.Any(f => f.IsOfResults && f.Field == field.Number))
        {
            // Those without data as well; below them there must not be anything that only stands where there is data.
            for (var p = 0; p < field.Entries.Count; p++)
            {
                if (!_out[field.Number][p] && axis.Child(node, p) is { IsOut: false } child && child.Seen != _pass)
                {
                    if (child.Depth < axis.Fields.Count && !_setup.Fields[axis.Fields[child.Depth]].ShowsAll)
                    {
                        throw new EditRefusedException("pivot.cannot.showAll", field.Name);
                    }
                    child.Seen = _pass;
                }
            }
        }
        var children = Visible(node).OrderBy(c => c.Place);
        if (field.Sort is not { } sort || field.Order == PivotOrder.Manual || _setup.IsUnsorted)
        {
            return children;
        }
        var other = axis.Down ? _across : _down;
        var at = other.Root;
        foreach (var f in other.Fields)
        {
            if (sort.At.Any(a => a.Field == f))
            {
                at = at?.Children?.GetValueOrDefault(sort.At.First(a => a.Field == f).Place);
            }
        }
        if (sort.At.Any(a => !other.Fields.Take(sort.At.Count).Contains(a.Field)))
        {
            throw new EditRefusedException("pivot.cannot.sorting");
        }
        CellValue Of(PivotNode n) => at is null ? CellValue.Empty : axis.Down ? Raw(n, at, sort.Value, null) : Raw(at, n, sort.Value, null);
        // The other way round it is the very same order backwards, so that of equal ones the last comes first. Where there is nothing at all there is nothing to sort.
        var line = children.Select(c => (Node: c, Value: Of(c))).ToList();
        if (line.TrueForAll(c => c.Value.IsEmpty))
        {
            return line.Select(c => c.Node);
        }
        line = [.. line.Select(c => c.Value.IsEmpty ? c with { Value = 0.0 } : c)];
        var sorted = line.Where(c => c.Value.IsNumber).OrderBy(c => c.Value.Number).Select(c => c.Node);
        return [.. field.Order == PivotOrder.Descending ? sorted.Reverse() : sorted, .. line.Where(c => !c.Value.IsNumber).Select(c => c.Node)];
    }

    /// <summary>The same with settings that do not change what it shows.</summary>
    internal PivotLayout With(PivotSetup setup) => new(setup, _data, Words, Formats, _book);

    // ---- The cells ----

    /// <summary>What stands in the column for an item, or what the group is called.</summary>
    internal CultureInfo Culture => _culture;

    internal bool IsFrom1904 => _date1904;

    internal PivotItem ItemAt(PivotField field, int place) => field.Group is { } g ? g.Items[field.Entries[place].Item] : _data.Columns[field.Column].Items[field.Entries[place].Item];

    /// <summary>The first and the last day in the column of a field, counted from 1900; null when there is none.</summary>
    internal (double First, double Last)? DaysOf(int field)
    {
        var column = _data.Columns[_setup.Fields[field].Column];
        var used = column.Used();
        var days = column.Items.Where((i, n) => used[n] && i.IsDate).Select(i => i.Value.Number + (_date1904 ? Serial.Offset1904 : 0)).ToList();
        return days.Count == 0 ? null : (Math.Floor(days.Min()), Math.Floor(days.Max()));
    }

    /// <summary>The name of an item as a text, as it stands before "Total".</summary>
    /// <param name="inChart">In a chart a day is a day, even where the table shows it as a mere number.</param>
    public string NameOf(PivotField field, int place, bool inChart = false) =>
        field.Entries[place].Caption ?? NameOf(ItemAt(field, place), Formats(field.Number), field.Group?.ByHand == true, inChart, _culture, _date1904, Words[PivotWord.Blank]);

    /// <summary>The same for an item that is in no layout yet.</summary>
    /// <param name="byHand">It stands beside groups put together by hand.</param>
    internal static string NameOf(PivotItem item, string format, bool byHand, bool inChart, CultureInfo culture, bool date1904, string blank)
    {
        format = FormatOf(item, format, byHand);
        if (inChart && item.IsDate && !PivotData.IsDateFormat(format))
        {
            format = item.Value.Number == Math.Floor(item.Value.Number) ? BuiltInFormats.ShortDate : BuiltInFormats.ShortDateTime;
        }
        if ((byHand || inChart) && item.IsDate && (format is BuiltInFormats.ShortDate or BuiltInFormats.ShortDateTime) && Serial.ToDateTime(item.Value.Number + (date1904 ? Serial.Offset1904 : 0) + 0.5 / 86400) is { } day)
        {
            // In a text Excel leaves the spaces out: 2026.01.05 and not 2026. 01. 05.
            var pattern = culture.DateTimeFormat.ShortDatePattern.Replace(" ", "", StringComparison.Ordinal).TrimEnd('.');
            return day.ToString(format == BuiltInFormats.ShortDate ? pattern : pattern + " H:mm", culture);
        }
        return item.Value.IsEmpty ? blank : item.Value.IsText ? item.Value.Text : NumberFormat.For(format).Format(item.Value, culture, date1904).Text;
    }

    /// <summary>How an item is shown. Days beside groups put together by hand are shown in the usual way of the language, and not in that of the column.</summary>
    internal string FormatOf(PivotField field, PivotItem item) => FormatOf(item, Formats(field.Number), field.Group?.ByHand == true);

    private static string FormatOf(PivotItem item, string format, bool byHand) => byHand && item.IsDate && (!PivotData.IsDateFormat(format) || format is BuiltInFormats.ShortDate or BuiltInFormats.ShortDateTime)
        ? item.Value.Number == Math.Floor(item.Value.Number) ? BuiltInFormats.ShortDate : BuiltInFormats.ShortDateTime : format;

    private PivotCell Label(PivotRole role, PivotField field, int place, int level)
    {
        var entry = field.Entries[place];
        if (entry.Caption is { } own)
        {
            return new PivotCell(role, own, field.Number, entry.Item, Level: level);
        }
        var value = ItemAt(field, place).Value;
        // True and false, and errors, stand there as words of the language, as Excel writes them.
        return value.IsEmpty ? Say(role, PivotWord.Blank, null, field.Number, entry.Item, level) : new PivotCell(role, value.IsBool || value.IsError ? NameOf(field, place) : value, field.Number, entry.Item, Level: level);
    }

    /// <summary>The name of an item or of a value, as it stands at a level.</summary>
    private PivotCell Label(PivotRole role, Axis axis, int place, int level) => place == PivotLine.Skipped ? new PivotCell(role, CellValue.Empty, Level: level)
        : FieldAt(axis, level) is { } f ? Label(role, f, place, level) : new PivotCell(PivotRole.ValueHeading, _setup.Values[place].Name, place, Level: level);

    /// <summary>What the total of a group is called; with several values, which of them it is.</summary>
    private PivotCell TotalLabel(PivotRole role, Axis axis, PivotLine line)
    {
        var (field, level) = (FieldAt(axis, line.Level)!, line.Level);
        var (name, item) = (NameOf(field, line.Path[^1]), field.Entries[line.Path[^1]].Item);
        var value = axis.ValuesAt > level ? _setup.Values[line.Value] : null;
        if (line.Function is { } f)
        {
            return Say(role, PivotWords.For(f), name, field.Number, item, level) is var said && value is null ? said : said with { Value = said.Value.Text + " / " + _setup.Fields[value!.Field].Source, Tail = " / " + _setup.Fields[value.Field].Source };
        }
        return value is not null ? new PivotCell(role, name + " " + value.Name, field.Number, item, Level: level)
            : field.SubtotalCaption is { } own ? new PivotCell(role, own.Replace("?", name, StringComparison.Ordinal), field.Number, item, Level: level) : Say(role, PivotWord.Total, name, field.Number, item, level);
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
            var value = _down.ValuesAt >= 0 ? line.Value : across.Value;
            if (!line.Filled || !across.Filled)
            {
                return new PivotCell(PivotRole.Value, CellValue.Empty, value);
            }
            var result = Shown(line.Node, across.Node, value, line.Function, across.Function, line.Kind == PivotLineKind.Item, out var isNothing);
            if (result.IsEmpty && _setup.MissingIsNought && !isNothing && _setup.Values[value] is { Show: PivotShow.Plain, Function: var f } && (line.Function ?? across.Function ?? f) is PivotFunction.Average or PivotFunction.StdDev or PivotFunction.StdDevp or PivotFunction.Var or PivotFunction.Varp)
            {
                // Told to show nothing special, Excel works out the average of no numbers.
                result = ErrorCode.Div0;
            }
            return new PivotCell(PivotRole.Value, isNothing ? CellValue.Empty : result.IsEmpty ? _setup.Missing : result.IsError && _setup.ErrorText is { } error ? error : result, value);
        }
        return column < LabelColumns ? Corner(row, column) : ColumnLabel(row, Columns[column - LabelColumns], column - LabelColumns);
    }

    private PivotCell Corner(int row, int column)
    {
        if (row == 0 && column == 0 && !_setup.Several && _setup.Rows.Count > 0 && (_setup.Columns.Count > 0 || IsClassicSingle))
        {
            return new PivotCell(PivotRole.ValueHeading, _setup.Values[0].Name, 0);
        }
        if (row != HeadingRows - 1 || _down.Levels.Count == 0)
        {
            return new PivotCell(PivotRole.Nothing, CellValue.Empty);
        }
        var level = Array.IndexOf(_labelColumn, column);
        var field = FieldAt(_down, level);
        if (!_setup.Headings)
        {
            return new PivotCell(PivotRole.RowHeading, CellValue.Empty, field?.Number ?? -1, Level: level);
        }
        // Only the first column has the word for all of them.
        return column == 0 && _setup.Compact && _setup.Rows.Count > 0 ? Say(PivotRole.RowHeading, PivotWord.Rows, null, field?.Number ?? -1, -1, level)
            : field is null ? Say(PivotRole.RowHeading, PivotWord.Values, null, -1, -1, level) : new PivotCell(PivotRole.RowHeading, field.Name, field.Number, Level: level);
    }

    private PivotCell RowLabel(PivotLine line, int column)
    {
        if (_down.Levels.Count == 0)
        {
            return new PivotCell(PivotRole.ValueHeading, _setup.Values[0].Name, 0);
        }
        if (line.Kind == PivotLineKind.Grand)
        {
            return column > 0 ? new PivotCell(PivotRole.RowLabel, CellValue.Empty) : _down.ValuesAt >= 0 ? Say(PivotRole.RowLabel, PivotWord.GrandOf, _setup.Values[line.Value].Name, -1, -1, 0) : Say(PivotRole.RowLabel, PivotWord.Grand, null, -1, -1, 0);
        }
        if (line.Kind == PivotLineKind.Subtotal && column == _labelColumn[line.Level])
        {
            return TotalLabel(PivotRole.RowLabel, _down, line);
        }
        for (var level = line.Repeat; line.Kind == PivotLineKind.Item && level <= line.Level; level++)
        {
            if (_labelColumn[level] == column)
            {
                return Label(PivotRole.RowLabel, _down, line.Path[level], level);
            }
        }
        // Names that are written again in each line.
        for (var level = 0; line.Kind != PivotLineKind.Blank && level < line.Level; level++)
        {
            if (_labelColumn[level] == column && FieldAt(_down, level)?.Repeats == true && line.Path[level] != PivotLine.Skipped)
            {
                return Label(PivotRole.RowLabel, _down, line.Path[level], level);
            }
        }
        return new PivotCell(PivotRole.RowLabel, CellValue.Empty, Level: line.Level);
    }

    private PivotCell ColumnLabel(int row, PivotLine line, int index)
    {
        if (_setup.Columns.Count == 0)
        {
            // Nothing but the values goes across.
            if (row < HeadingRows - 1)
            {
                return index == 0 && !IsClassicSingle ? Say(PivotRole.ColumnHeading, PivotWord.Values, null, -1, -1, 0) : new PivotCell(PivotRole.ColumnHeading, CellValue.Empty);
            }
            return IsClassicSingle ? Say(PivotRole.ColumnHeading, PivotWord.Result, null, -1, -1, 0)
                : _down.ValuesAt >= 0 ? _setup.Classic ? Say(PivotRole.ColumnHeading, PivotWord.Result, null, -1, -1, 0) : new PivotCell(PivotRole.ColumnHeading, CellValue.Empty) : new PivotCell(PivotRole.ValueHeading, _setup.Values[line.Value].Name, line.Value);
        }
        if (IsHeadless)
        {
            row++;
        }
        if (row == 0)
        {
            // The names of the fields across, or one word for all of them.
            if (_setup.Headings && index < _across.Levels.Count)
            {
                if (_setup.Compact)
                {
                    return index == 0 ? Say(PivotRole.ColumnHeading, PivotWord.Columns, null, FieldAt(_across, 0)?.Number ?? -1, -1, 0) : new PivotCell(PivotRole.ColumnHeading, CellValue.Empty);
                }
                return FieldAt(_across, index) is { } f ? new PivotCell(PivotRole.ColumnHeading, f.Name, f.Number, Level: index) : Say(PivotRole.ColumnHeading, PivotWord.Values, null, -1, -1, 0);
            }
            return new PivotCell(PivotRole.ColumnHeading, CellValue.Empty);
        }
        var level = row - 1;
        if (line.Kind == PivotLineKind.Grand)
        {
            return level > 0 ? new PivotCell(PivotRole.ColumnLabel, CellValue.Empty) : _across.ValuesAt >= 0 ? Say(PivotRole.ColumnLabel, PivotWord.GrandOf, _setup.Values[line.Value].Name, -1, -1, 0) : Say(PivotRole.ColumnLabel, PivotWord.Grand, null, -1, -1, 0);
        }
        if (line.Kind == PivotLineKind.Subtotal && level == line.Level)
        {
            return TotalLabel(PivotRole.ColumnLabel, _across, line);
        }
        return level <= line.Level && line.Path[level] != PivotLine.Skipped && (line.Kind == PivotLineKind.Item && level >= line.Repeat || level < line.Level && FieldAt(_across, level)?.Repeats == true)
            ? Label(PivotRole.ColumnLabel, _across, line.Path[level], level) : new PivotCell(PivotRole.ColumnLabel, CellValue.Empty, Level: level);
    }

    /// <summary>The filters above the table: name and choice.</summary>
    public (PivotCell Name, PivotCell Choice) Page(int index)
    {
        var page = _setup.Pages[index];
        var field = _setup.Fields[page.Field];
        var name = new PivotCell(PivotRole.PageName, field.Name, field.Number, Level: index);
        // Of several to choose from a slicer may have left a single one.
        var left = page.Entry is null && field.Entries.Any(e => e.Hidden) ? Enumerable.Range(0, field.Entries.Count).Where(i => field.Entries[i] is { Hidden: false, Missing: false }).Take(2).ToList() : [];
        return (name, page.Entry is { } one || left is [var last] && (one = last) >= 0 ? Label(PivotRole.PageValue, field, one, index)
            : Say(PivotRole.PageValue, field.Entries.Any(e => e.Hidden) ? PivotWord.Several : PivotWord.All, null, field.Number, -1, index));
    }
}
