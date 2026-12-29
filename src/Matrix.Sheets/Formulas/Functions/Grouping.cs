// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Formulas;

/// <summary>
/// What GROUPBY and PIVOTBY do where Microsoft's description leaves it open. No Excel that knows these functions was at hand, so a file is asked instead: what it holds as the results of such a
/// formula shows which of the ways its Excel goes (<see cref="Calculator.LearnGroupings"/>).
/// </summary>
/// <param name="Hungarian">The language of the words it adds ("Total").</param>
/// <param name="ShowsLevels">Headings that were found, but not asked for, are shown when there are several fields side by side.</param>
/// <param name="HasSubtotals">Totals of the larger groups are there without being asked for as well, not only that of everything.</param>
public sealed record GroupingWay(bool Hungarian, bool ShowsLevels, bool HasSubtotals)
{
    public string Total => Hungarian ? "Összeg" : "Total";

    public string GrandTotal => Hungarian ? "Végösszeg" : "Grand Total";

    public string RowField(int n) => Hungarian ? $"Sormező {n}" : $"Row Field {n}";

    public string ColumnField(int n) => Hungarian ? $"Oszlopmező {n}" : $"Column Field {n}";

    public string Value(int n) => Hungarian ? $"Érték {n}" : $"Value {n}";

    /// <summary>Stands above the results of a LAMBDA, which has no name.</summary>
    public string Custom => Hungarian ? "EGYÉNI" : "CUSTOM";
}

/// <summary>GROUPBY and PIVOTBY: a list grouped by some of its columns along one or two edges, with a result of every group.</summary>
internal sealed class Grouping
{
    private const int MostLevels = 100;

    private readonly Eval _e;
    private readonly ArrayVal _values;

    /// <summary>The lines of the list that count, from the top.</summary>
    private readonly List<int> _lines = [];

    private readonly List<(LambdaVal Function, CellValue? Label)> _functions = [];

    /// <summary>The functions stand below each other, not side by side.</summary>
    private bool _isUpright;

    private readonly int _relativeTo;

    private int Across => _isUpright ? 1 : _functions.Count;

    private bool HasNames => _functions.Count > 1 || _functions[0].Label is not null;

    /// <summary>A group along an edge: which level it belongs to (0 is everything), and its number there.</summary>
    private readonly record struct Line(int Level, int Group);

    /// <summary>One edge: the columns it is grouped by.</summary>
    private sealed class Edge(ArrayVal? keys)
    {
        public ArrayVal? Keys { get; } = keys;

        public int Levels { get; } = keys?.Cols ?? 0;

        /// <summary>By level and line of the list: the group it belongs to.</summary>
        public int[]?[] GroupOf { get; } = new int[]?[(keys?.Cols ?? 0) + 1];

        /// <summary>By level and group: the first line of the list that has it.</summary>
        public List<int>[] First { get; } = new List<int>[(keys?.Cols ?? 0) + 1];

        public List<Line> Lines { get; } = [];

        /// <summary>The numbers among the keys, line by line (<see cref="NumbersOf"/>).</summary>
        public double[]? Numbers { get; set; }

        /// <summary>There are totals of smaller groups as well, so the last one is called the grand total.</summary>
        public bool HasSubtotals { get; set; }
    }

    private Grouping(Eval e, ArrayVal values, int relativeTo)
    {
        _e = e;
        _values = values;
        _relativeTo = relativeTo;
    }

    /// <param name="Headers">0: the list has no headings; 1: it has, and they are not shown; 2: it has none, and some are made up; 3: it has, and they are shown; null: find out.</param>
    internal sealed record Wish(ArrayVal? Rows, ArrayVal? Cols, ArrayVal Values, Val Function, int? Headers, int? RowTotals, ArrayVal? RowSort, int? ColTotals, ArrayVal? ColSort, ArrayVal? Filter, bool IsTable, int RelativeTo);

    public static Val Make(Eval e, Wish w)
    {
        var height = w.Values.Rows;
        if (w.Rows is null || w.Rows.Rows != height || w.Cols is { } c && c.Rows != height || w.Filter is { } f && (f.Cols != 1 || f.Rows != height)
            || w.Headers is not (null or (>= 0 and <= 3)) || w.RelativeTo is < 0 or > 4 || w.Rows.Cols > MostLevels || w.Cols?.Cols > MostLevels)
        {
            return ErrorCode.Value;
        }
        var g = new Grouping(e, w.Values, w.RelativeTo);
        if (!g.Take(w.Function))
        {
            return ErrorCode.Value;
        }
        var way = e.Book.GroupingWay;
        var found = height > 1 && w.Values[0, 0].IsText && w.Values[1, 0].IsNumber;
        var hasHeaders = w.Headers is 1 or 3 || w.Headers is null && found;
        var shows = w.Headers is 2 or 3 || w.Headers is null && found && way.ShowsLevels && (w.Rows.Cols > 1 || w.Cols?.Cols > 1);
        for (var i = hasHeaders ? 1 : 0; i < height; i++)
        {
            if (w.Filter is { } filter)
            {
                var keep = filter[i, 0];
                if (keep.IsError || keep.IsText)
                {
                    return keep.IsError ? keep : ErrorCode.Value;
                }
                if (!Eval.ToBool(keep).Bool)
                {
                    continue;
                }
            }
            g._lines.Add(i);
        }
        if (g._lines.Count == 0)
        {
            return ErrorCode.Calc;
        }
        Edge rows = new(w.Rows), cols = new(w.Cols);
        if ((g.Arrange(rows, w.RowTotals, w.RowSort, w.IsTable, cols, true) ?? g.Arrange(cols, w.ColTotals, w.ColSort, false, rows, false)) is { } wrong)
        {
            return wrong;
        }
        return g.Write(rows, cols, hasHeaders ? 0 : -1, shows, way);
    }

    /// <summary>The functions out of the third argument: one, several side by side or below each other, and names for them on the other side of them. False when it is something else.</summary>
    private bool Take(Val v)
    {
        if (v.Lambda is { } one)
        {
            _functions.Add((one, null));
            return true;
        }
        if (v.Functions is not { } all)
        {
            return false;
        }
        bool IsRow(int r) => Enumerable.Range(0, all.Cols).All(c => all[r, c].Function is not null);
        bool IsCol(int c) => Enumerable.Range(0, all.Rows).All(r => all[r, c].Function is not null);
        if (all.Rows <= 2 && IsRow(0) && (all.Rows == 1 || Enumerable.Range(0, all.Cols).All(c => all[1, c].Function is null)))
        {
            _functions.AddRange(Enumerable.Range(0, all.Cols).Select(c => (all[0, c].Function!, all.Rows > 1 ? all[1, c].Value : (CellValue?)null)));
        }
        else if (all.Cols <= 2 && IsCol(0) && (all.Cols == 1 || Enumerable.Range(0, all.Rows).All(r => all[r, 1].Function is null)))
        {
            _isUpright = true;
            _functions.AddRange(Enumerable.Range(0, all.Rows).Select(r => (all[r, 0].Function!, all.Cols > 1 ? all[r, 1].Value : (CellValue?)null)));
        }
        return _functions.Count > 0;
    }

    // ---- Groups ----

    /// <summary>Lines of the list are the same when their first columns are: texts whatever their letters, an empty cell only like another one.</summary>
    private sealed class SameKeys(ArrayVal keys, double[] numbers, int levels) : IEqualityComparer<int>
    {
        public bool Equals(int a, int b)
        {
            for (var c = 0; c < levels; c++)
            {
                var (x, y) = (keys[a, c], keys[b, c]);
                if (x.Kind != y.Kind || !(x.IsText ? string.Equals(x.Text, y.Text, StringComparison.OrdinalIgnoreCase) : x.IsNumber ? numbers[a * keys.Cols + c] == numbers[b * keys.Cols + c] : x == y))
                {
                    return false;
                }
            }
            return true;
        }

        public int GetHashCode(int a)
        {
            var hash = new HashCode();
            for (var c = 0; c < levels; c++)
            {
                var x = keys[a, c];
                hash.Add(x.Kind);
                hash.Add(x.IsText ? StringComparer.OrdinalIgnoreCase.GetHashCode(x.Text) : x.IsNumber ? numbers[a * keys.Cols + c].GetHashCode() : x.GetHashCode());
            }
            return hash.ToHashCode();
        }
    }

    /// <summary>The numbers among the keys. Of those that count as equal (0.1+0.2 and 0.3) each is the first one that was met.</summary>
    private static double[] NumbersOf(ArrayVal keys)
    {
        var numbers = new double[keys.Data.Length];
        var known = new Dictionary<double, double>();
        var near = new Dictionary<long, List<double>>();
        for (var i = 0; i < numbers.Length; i++)
        {
            WorkGuard.Tick();
            if (!keys.Data[i].IsNumber)
            {
                continue;
            }
            var x = keys.Data[i].Number + 0.0;
            if (!known.TryGetValue(x, out var first))
            {
                // Numbers side by side have marks side by side, except around zero, where nothing but zero itself is equal.
                var place = BitConverter.DoubleToInt64Bits(x) >> 6;
                first = x;
                for (var p = place - 1; p <= place + 1 && first == x; p++)
                {
                    if (near.TryGetValue(p, out var there) && there.FindIndex(y => Eval.CompareNumbers(x, y) == 0) is >= 0 and var at)
                    {
                        first = there[at];
                    }
                }
                if (first == x)
                {
                    (near.TryGetValue(place, out var list) ? list : near[place] = []).Add(x);
                }
                known[x] = first;
            }
            numbers[i] = first;
        }
        return numbers;
    }

    private static void Group(Edge edge, int level, List<int> lines)
    {
        if (edge.GroupOf[level] is not null)
        {
            return;
        }
        var groups = new int[lines.Count];
        var first = new List<int>();
        if (level > 0)
        {
            var known = new Dictionary<int, int>(new SameKeys(edge.Keys!, edge.Numbers ??= NumbersOf(edge.Keys!), level));
            for (var i = 0; i < lines.Count; i++)
            {
                WorkGuard.Tick(8 * level);
                if (!known.TryGetValue(lines[i], out var g))
                {
                    known.Add(lines[i], g = first.Count);
                    first.Add(lines[i]);
                }
                groups[i] = g;
            }
        }
        else
        {
            first.Add(lines[0]);
        }
        (edge.GroupOf[level], edge.First[level]) = (groups, first);
    }

    // ---- What a group gives ----

    /// <summary>For two groups, one along each edge: the lines of the list that belong to both. Worked out for all groups of two levels at once.</summary>
    private readonly Dictionary<(int RowLevel, int ColLevel), Dictionary<long, List<int>>> _members = [];

    private List<int>? Members(Edge rows, Line row, Edge cols, Line col)
    {
        if (!_members.TryGetValue((row.Level, col.Level), out var all))
        {
            Group(rows, row.Level, _lines);
            Group(cols, col.Level, _lines);
            var (r, c) = (rows.GroupOf[row.Level]!, cols.GroupOf[col.Level]!);
            all = [];
            for (var i = 0; i < _lines.Count; i++)
            {
                WorkGuard.Tick(4);
                var key = (long)r[i] << 32 | (uint)c[i];
                if (!all.TryGetValue(key, out var list))
                {
                    all.Add(key, list = []);
                }
                list.Add(_lines[i]);
            }
            _members.Add((row.Level, col.Level), all);
        }
        return all.GetValueOrDefault((long)row.Group << 32 | (uint)col.Group);
    }

    private readonly Dictionary<(Line Row, Line Col, int Value), Val> _wholes = [];

    /// <summary>What they add up to: a thousand groups held against all of a long list would add that up a thousand times.</summary>
    private readonly Dictionary<(Line Row, Line Col, int Value), (double Sum, Val? Error)> _sums = [];

    private Val Column(List<int> lines, int value)
    {
        var data = new ArrayVal(lines.Count, 1);
        WorkGuard.Tick(lines.Count);
        for (var i = 0; i < lines.Count; i++)
        {
            data.Data[i] = _values[lines[i], value];
        }
        return data;
    }

    private Line Above(Edge edge, Line line)
    {
        if (line.Level == 0)
        {
            return line;
        }
        Group(edge, line.Level - 1, _lines);
        // Any line of the group will do: they all have the same group above them.
        var one = edge.First[line.Level][line.Group];
        return new Line(line.Level - 1, edge.GroupOf[line.Level - 1]![_lines.BinarySearch(one)]);
    }

    private CellValue Result(Edge rows, Line row, Edge cols, Line col, int value, int function)
    {
        if (Members(rows, row, cols, col) is not { } lines)
        {
            return CellValue.EmptyText;
        }
        var f = _functions[function].Function;
        WorkGuard.Tick(64);
        var part = Column(lines, value);
        if (!f.WantsTwo)
        {
            return FunctionTable.Alone(_e, _e.Invoke(f, [part], true));
        }
        var (r, c) = _relativeTo switch
        {
            0 => (default, col),
            1 => (row, default),
            2 => (default, default),
            3 => (row, Above(cols, col)),
            _ => (Above(rows, row), col),
        };
        if (f.Known is { Name: "PERCENTOF" })
        {
            if (!_sums.TryGetValue((r, c, value), out var sum))
            {
                _sums[(r, c, value)] = sum = FunctionTable.Added(_e, Column(Members(rows, r, cols, c)!, value));
            }
            return FunctionTable.Alone(_e, FunctionTable.Share(FunctionTable.Added(_e, part), sum));
        }
        if (!_wholes.TryGetValue((r, c, value), out var whole))
        {
            if (_wholes.Count > 256)
            {
                // Those of single rows are never asked for again.
                _wholes.Clear();
            }
            _wholes[(r, c, value)] = whole = Column(Members(rows, r, cols, c)!, value);
        }
        return FunctionTable.Alone(_e, _e.Invoke(f, [part, whole], true));
    }

    // ---- The order along an edge ----

    /// <summary>Finds the groups of an edge, sorts them and puts the totals between them. An error when something is asked for that cannot be.</summary>
    private Val? Arrange(Edge edge, int? wanted, ArrayVal? sort, bool isTable, Edge other, bool isRows)
    {
        var levels = edge.Levels;
        if (levels == 0)
        {
            edge.Lines.Add(default);
            return null;
        }
        var totals = wanted ?? (_e.Book.GroupingWay.HasSubtotals && !isTable ? Math.Min(2, levels) : 1);
        var depth = Math.Abs((long)totals);
        if (depth > levels || depth > 1 && isTable)
        {
            return ErrorCode.Value;
        }
        // The columns by which it is sorted, most important first, and which way; or a result.
        var down = new bool[levels];
        var order = new List<int>();
        int? byResult = null;
        var resultDown = false;
        foreach (var v in sort?.Data ?? [])
        {
            var n = _e.ToNumber(v);
            if (n.IsError)
            {
                return n;
            }
            var column = (int)Math.Min(1e6, Math.Truncate(Math.Abs(n.Number)));
            if (column < 1 || column > levels + _values.Cols * Across || column > levels && sort!.Data.Length > 1 || order.Contains(column - 1))
            {
                return ErrorCode.Value;
            }
            if (column > levels)
            {
                (byResult, resultDown) = (column - levels - 1, n.Number < 0);
                break;
            }
            order.Add(column - 1);
            down[column - 1] = n.Number < 0;
        }
        order.AddRange(Enumerable.Range(0, levels).Where(l => !order.Contains(l)));
        for (var l = 1; l <= levels; l++)
        {
            Group(edge, l, _lines);
        }
        var results = new Dictionary<Line, CellValue>();
        CellValue Total(Line line) => results.TryGetValue(line, out var known) ? known
            : results[line] = isRows ? Result(edge, line, other, default, byResult!.Value / Across, byResult.Value % Across) : Result(other, default, edge, line, byResult!.Value / Across, byResult.Value % Across);
        // By the last level and its groups: the groups above them.
        var first = edge.First[levels];
        var path = first.ConvertAll(line => _lines.BinarySearch(line)).ConvertAll(i => Enumerable.Range(1, levels).Select(l => edge.GroupOf[l]![i]).ToArray());
        int ByField(int a, int b, int l) => FunctionTable.ListOrder(_e, edge.Keys![first[a], l], edge.Keys[first[b], l], down[l]);
        int Compare(int a, int b)
        {
            WorkGuard.Tick(32);
            if (isTable)
            {
                if (byResult is not null && FunctionTable.ListOrder(_e, Total(new Line(levels, a)), Total(new Line(levels, b)), resultDown) is not 0 and var d)
                {
                    return d;
                }
                return order.Select(l => ByField(a, b, l)).FirstOrDefault(x => x != 0) is not 0 and var e ? e : a.CompareTo(b);
            }
            for (var l = 0; l < levels; l++)
            {
                if (path[a][l] == path[b][l])
                {
                    continue;
                }
                // Groups of the same larger one: by what they give, or by what they are called.
                var d = byResult is null ? 0 : FunctionTable.ListOrder(_e, Total(new Line(l + 1, path[a][l])), Total(new Line(l + 1, path[b][l])), resultDown);
                d = d != 0 ? d : ByField(a, b, l);
                return d != 0 ? d : path[a][l].CompareTo(path[b][l]);
            }
            return 0;
        }
        var sorted = Enumerable.Range(0, first.Count).ToList();
        sorted.Sort(Compare);
        var top = totals < 0;
        if (top)
        {
            edge.Lines.Add(default);
        }
        for (var i = 0; i < sorted.Count; i++)
        {
            bool Differs(int j, int level) => j < 0 || j >= sorted.Count || path[sorted[i]][level - 1] != path[sorted[j]][level - 1];
            for (var l = 1; top && l < depth; l++)
            {
                if (Differs(i - 1, l))
                {
                    edge.Lines.Add(new Line(l, path[sorted[i]][l - 1]));
                }
            }
            edge.Lines.Add(new Line(levels, sorted[i]));
            for (var l = (int)depth - 1; !top && l > 0; l--)
            {
                if (Differs(i + 1, l))
                {
                    edge.Lines.Add(new Line(l, path[sorted[i]][l - 1]));
                }
            }
        }
        if (totals > 0)
        {
            edge.Lines.Add(default);
        }
        edge.HasSubtotals = depth > 1;
        return null;
    }

    // ---- The table ----

    private Val Write(Edge rows, Edge cols, int headerLine, bool shows, GroupingWay way)
    {
        int values = _values.Cols, names = _isUpright && HasNames ? 1 : 0, left = rows.Levels + names, each = values * Across, below = _isUpright ? _functions.Count : 1;
        var top = (cols.Levels > 0 ? cols.Levels + (shows ? 1 : 0) : 0) + (HasNames && !_isUpright ? 1 : 0) + (shows ? 1 : 0);
        var width = left + (long)cols.Lines.Count * each;
        var height = top + (long)rows.Lines.Count * below;
        if (width > A1.MaxCols || height > A1.MaxRows)
        {
            return ErrorCode.Num;
        }
        var t = new ArrayVal((int)height, (int)width);
        Array.Fill(t.Data, CellValue.EmptyText);
        CellValue Heading(ArrayVal of, int column, Func<int, string> made) => headerLine < 0 ? made(column + 1) : of[headerLine, column] is { IsEmpty: false } v ? v : CellValue.EmptyText;
        CellValue Name(int f) => _functions[f].Label ?? _functions[f].Function.Known switch { { } known => way.Hungarian ? known.Hungarian : known.Name, _ => way.Custom };
        CellValue Key(Edge edge, Line line, int level) => line.Level == 0 ? level == 0 ? edge.HasSubtotals ? way.GrandTotal : way.Total : CellValue.EmptyText : level < line.Level ? edge.Keys![edge.First[line.Level][line.Group], level] : CellValue.EmptyText;
        var at = 0;
        if (cols.Levels > 0)
        {
            if (shows)
            {
                for (var l = 0; l < cols.Levels && left + l < t.Cols; l++)
                {
                    t[0, left + l] = Heading(cols.Keys!, l, way.ColumnField);
                }
                at++;
            }
            for (var l = 0; l < cols.Levels; l++, at++)
            {
                for (var c = left; c < t.Cols; c++)
                {
                    t[at, c] = Key(cols, cols.Lines[(c - left) / each], l);
                }
            }
        }
        if (HasNames && !_isUpright)
        {
            for (var c = left; c < t.Cols; c++)
            {
                t[at, c] = Name((c - left) % Across);
            }
            at++;
        }
        if (shows)
        {
            for (var l = 0; l < rows.Levels; l++)
            {
                t[at, l] = Heading(rows.Keys!, l, way.RowField);
            }
            for (var c = left; c < t.Cols; c++)
            {
                t[at, c] = Heading(_values, (c - left) % each / Across, way.Value);
            }
            at++;
        }
        foreach (var row in rows.Lines)
        {
            for (var f = 0; f < below; f++, at++)
            {
                for (var l = 0; l < rows.Levels; l++)
                {
                    t[at, l] = Key(rows, row, l);
                }
                if (names > 0)
                {
                    t[at, rows.Levels] = Name(f);
                }
                for (var c = left; c < t.Cols; c++)
                {
                    var part = (c - left) % each;
                    t[at, c] = Result(rows, row, cols, cols.Lines[(c - left) / each], part / Across, _isUpright ? f : part % Across);
                }
            }
        }
        return t;
    }
}

public static partial class FunctionTable
{
    /// <summary>The numbers of a list added up, or the first error among them.</summary>
    internal static (double Sum, Val? Error) Added(Eval e, Val list)
    {
        List<double> numbers = [];
        return Numbers(e, [Listed(list)], numbers) is { } error ? (0, error) : (Sum(numbers), null);
    }

    internal static Val Share((double Sum, Val? Error) part, (double Sum, Val? Error) whole) => part.Error ?? whole.Error ?? (whole.Sum != 0 ? part.Sum / whole.Sum : ErrorCode.Div0);

    private static void AddGrouping()
    {
        const FunctionCategory A = FunctionCategory.Array;

        // The Hungarian names are those in Microsoft's descriptions, which do not agree with each other; so the English ones are shown.
        Add("GROUPBY", "GROUPBY/CSOPORTOSÍTÁS.ALAP.SZERINT", 3, 8, "aaannaan", A, (e, a) => I(a, 7) is not (0 or 1) ? ErrorCode.Value
            : Grouping.Make(e, new Grouping.Wish(Given(e, a, 0), null, e.ToArray(a[1]), a[2], Way(a, 3), Way(a, 4), Given(e, a, 5), 0, null, Given(e, a, 6), I(a, 7) == 1, 0)), array: true);
        Add("PIVOTBY", "PIVOTBY/KIMUTATÁS.ALAP.SZERINT/KIMUTATÁS.SZERINT", 4, 11, "aaaannanaan", A, (e, a) =>
            Grouping.Make(e, new Grouping.Wish(Given(e, a, 0), Given(e, a, 1), e.ToArray(a[2]), a[3], Way(a, 4), Way(a, 5), Given(e, a, 6), Way(a, 7), Given(e, a, 8), Given(e, a, 9), false, I(a, 10))), array: true);
        Add("PERCENTOF", "PERCENTOF/SZÁZALÉK", 2, 2, "rr", FunctionCategory.Math, (e, a) => Share(Added(e, a[0]), Added(e, a[1])));
        Add("TRIMRANGE", "TRIMRANGE/KIMETSZ.TARTOMÁNY/KIMETSZÉSITARTOMÁNY", 1, 3, "ann", A, (e, a) =>
            I(a, 1, 3) is >= 0 and <= 3 and var rows && I(a, 2, 3) is >= 0 and <= 3 and var cols ? Trimmed(e, a[0], rows, cols) : ErrorCode.Value, reference: true, array: true);

        static ArrayVal? Given(Eval e, Val[] a, int i) => Has(a, i) ? e.ToArray(a[i]) : null;
        static int? Way(Val[] a, int i) => Has(a, i) ? I(a, i) : null;
    }

    /// <summary>Without the empty rows (1: before the first filled one, 2: after the last, 3: both) and columns around it. A cell with a formula is filled, whatever it gives.</summary>
    private static Val Trimmed(Eval e, Val v, int rows, int cols)
    {
        if (v.IsSingle && !v.IsListed && v.Ref is null)
        {
            return v.Single.IsError ? v : ErrorCode.Value;
        }
        int r1 = int.MaxValue, c1 = int.MaxValue, r2 = -1, c2 = -1;
        void Filled(int r, int c) => (r1, c1, r2, c2) = (Math.Min(r1, r), Math.Min(c1, c), Math.Max(r2, r), Math.Max(c2, c));
        if (v.Ref is { } cells)
        {
            if (!cells.IsSimple)
            {
                return ErrorCode.Value;
            }
            if (e.IsElsewhere(cells))
            {
                // Of another workbook only some cells are known.
                return e.Keep();
            }
            foreach (var (r, c, _) in e.Book.Calculator.ValuesIn(cells.Sheet, cells.Area))
            {
                WorkGuard.Tick();
                Filled(r, c);
            }
        }
        else
        {
            var a = e.ToArray(v);
            for (var i = 0; i < a.Data.Length; i++)
            {
                WorkGuard.Tick();
                if (!a.Data[i].IsEmpty)
                {
                    Filled(i / a.Cols, i % a.Cols);
                }
            }
        }
        if (r2 < 0)
        {
            return ErrorCode.Ref;
        }
        Area Within(Area all) => new((rows & 1) != 0 ? r1 : all.Row1, (cols & 1) != 0 ? c1 : all.Col1, (rows & 2) != 0 ? r2 : all.Row2, (cols & 2) != 0 ? c2 : all.Col2);
        if (v.Ref is { } still)
        {
            return new RefVal(still.Sheet, Within(still.Area));
        }
        var from = e.ToArray(v);
        var kept = Within(new Area(0, 0, from.Rows - 1, from.Cols - 1));
        return new ArrayVal(kept.Rows, kept.Cols, [.. Enumerable.Range(kept.Row1, kept.Rows).SelectMany(r => Enumerable.Range(kept.Col1, kept.Cols).Select(c => from[r, c]))]);
    }
}
