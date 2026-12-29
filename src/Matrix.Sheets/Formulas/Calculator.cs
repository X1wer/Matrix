// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Common.Editing;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Formulas;

/// <summary>An area some formulas read; formulas reading the same area share it.</summary>
internal sealed class RangeNode(Sheet sheet, Area area)
{
    /// <summary>The formulas: usually it is one alone, then a list, then a set.</summary>
    private object? _users;

    public Sheet Sheet { get; } = sheet;

    public Area Area { get; } = area;

    /// <summary>The formulas in the area that are not worked out yet, as long as the round they were looked up in goes on.</summary>
    public sealed class Work(int pass)
    {
        public readonly int Pass = pass;
        public List<Formula> Waiting = [];
    }

    public Work? Now;

    /// <summary>The number of the round in which everything that reads the area was marked.</summary>
    public int Marked;

    public IEnumerable<Formula> Users => _users switch { null => [], Formula one => [one], var some => (IEnumerable<Formula>)some };

    /// <summary>The only formula reading the area; null when there are several, or none.</summary>
    public Formula? User => _users as Formula;

    public bool IsUnused => _users is null or List<Formula> { Count: 0 } or HashSet<Formula> { Count: 0 };

    public void Add(Formula f)
    {
        switch (_users)
        {
            case null:
                _users = f;
                break;
            case Formula one:
                _users = new List<Formula> { one, f };
                break;
            case List<Formula> { Count: < 24 } few:
                few.Add(f);
                break;
            case List<Formula> few:
                _users = new HashSet<Formula>(few) { f };
                break;
            case HashSet<Formula> many:
                many.Add(f);
                break;
        }
    }

    public void Remove(Formula f)
    {
        switch (_users)
        {
            case Formula one when one == f:
                _users = null;
                break;
            case List<Formula> few:
                few.Remove(f);
                break;
            case HashSet<Formula> many:
                many.Remove(f);
                break;
        }
    }
}

/// <summary>
/// Keeps the results of the formulas up to date. It knows which formula reads which cells; after a change only the
/// formulas that depend on it are worked out again, each after the ones it needs.
/// </summary>
public sealed partial class Calculator(Workbook book)
{
    private const int TileRows = 128;
    private const int TileCols = 16;
    private const int MaxTiles = 64;

    /// <summary>The areas read on one sheet, arranged so that those containing a cell are found quickly.</summary>
    private sealed class Index
    {
        public readonly Dictionary<long, RangeNode> Cells = [];
        public readonly Dictionary<Area, RangeNode> Ranges = [];
        public readonly Dictionary<long, List<RangeNode>> Tiles = [];
        public readonly List<RangeNode> Wide = [];
    }

    private readonly Dictionary<Sheet, Index> _index = [];
    private readonly HashSet<Formula> _volatile = [];
    private readonly HashSet<Formula> _seesHidden = [];

    /// <summary>Formulas that find their cells while they are worked out (INDIRECT, OFFSET, a range between two places): nobody tells them that something has spilled there.</summary>
    private readonly HashSet<Formula> _byPlace = [];

    /// <summary>Results have come to lie on other cells, or have left some, in this round.</summary>
    private bool _hasMoved;

    /// <summary>Formulas that spread over what they read themselves: found in a circle once, and twice, since the calculation began.</summary>
    private readonly HashSet<Formula> _once = [], _over = [];

    /// <summary>Those that show the error of a circle: whoever takes part in it may do so without being among what they read, so nobody would tell them when it is broken.</summary>
    private readonly HashSet<Formula> _told = [];

    internal bool IsInCircle(Formula f) => _told.Contains(f);
    private readonly List<Formula> _dirty = [];
    private readonly Queue<(Sheet Sheet, int Row, int Col)> _changed = new();
    private readonly List<RangeNode> _looked = [];
    private int _pass;
    private bool _rebuild;

    /// <summary>Formulas whose stored result is shown because the program cannot calculate them.</summary>
    public int CountOfUncalculated
    {
        get
        {
            if (_uncalculated is not { } known || known.Version != Version)
            {
                _uncalculated = known = (Version, book.Sheets.Where(s => s.IsWorksheet).Sum(s => s.Cells.In(Area.Whole).Count(c => c.Cell.Formula is { CanCalculate: false })));
            }
            return known.Count;
        }
    }

    private (int Version, int Count)? _uncalculated;

    // ---- Reading ----

    public CellValue ValueAt(Sheet s, int row, int col)
    {
        var cell = s.Cells.Get(row, col);
        if (cell is not null)
        {
            if (cell.Formula is { } f)
            {
                return Fresh(f) ? f.Result : ErrorCode.Circular;
            }
            if (!cell.Constant.IsEmpty)
            {
                return cell.Constant;
            }
        }
        return s.Spills.Count > 0 && s.Spills.TryGetValue(Sheet.Key(row, col), out var owner) ? SpillValue(owner, row, col) : CellValue.Empty;
    }

    private CellValue SpillValue(Formula owner, int row, int col)
    {
        if (!Fresh(owner))
        {
            return ErrorCode.Circular;
        }
        return owner.Results is { } r && owner.Filled is { } a && a.Contains(row, col) ? r.Spread(row - a.Row1, col - a.Col1) is { IsEmpty: false } v ? v : 0.0 : CellValue.Empty;
    }

    /// <summary>The cells of an area that hold something, row by row, results of array formulas included.</summary>
    public IEnumerable<(int Row, int Col, CellValue Value)> ValuesIn(Sheet s, Area a)
    {
        if (s.Spills.Count > 0)
        {
            var spilled = s.Spills.Keys.Where(k => a.Contains((int)(k >> 14), (int)(k & 16383))).ToList();
            if (spilled.Count > 0)
            {
                var keys = new SortedSet<long>(spilled);
                foreach (var (row, col, _) in s.Cells.In(a))
                {
                    keys.Add(Sheet.Key(row, col));
                }
                foreach (var k in keys)
                {
                    var (row, col) = ((int)(k >> 14), (int)(k & 16383));
                    if (ValueAt(s, row, col) is { IsEmpty: false } v)
                    {
                        yield return (row, col, v);
                    }
                }
                yield break;
            }
        }
        foreach (var (row, col, cell) in s.Cells.In(a))
        {
            WorkGuard.Tick();
            if (cell.Formula is { } f)
            {
                yield return (row, col, Fresh(f) ? f.Result : ErrorCode.Circular);
            }
            else if (!cell.Constant.IsEmpty)
            {
                yield return (row, col, cell.Constant);
            }
        }
    }

    /// <summary>Whether <see cref="ValuesIn"/> gives anything. Finding the edge of a long list asks this for every row.</summary>
    internal bool AnyIn(Sheet s, Area a)
    {
        if (s.Spills.Count > 0)
        {
            return ValuesIn(s, a).Any();
        }
        var last = Math.Min(a.Row2, s.Cells.End);
        for (var row = a.Row1; row <= last; row++)
        {
            WorkGuard.Tick();
            if (s.Cells.Row(row) is not { } data)
            {
                continue;
            }
            for (var i = data.IndexFrom(a.Col1); i < data.Count && data.ColAt(i) <= a.Col2; i++)
            {
                if (data.CellAt(i) is { Formula: not null } or { Constant.IsEmpty: false })
                {
                    return true;
                }
            }
        }
        return false;
    }

    /// <summary>Makes sure a formula's result is current; false when that would need the formula itself.</summary>
    private bool Fresh(Formula f)
    {
        // A "what if" table is never dirty: it is worked out when everything else is done, and what reads it then once more.
        if (!f.Dirty)
        {
            return true;
        }
        switch (f.Mark)
        {
            case Unvisited:
                using (Whole())
                {
                    // Broken off in the middle, it would leave a result behind that is none.
                    Work(f);
                }
                return true;
            case InCircle:
                using (Whole())
                {
                    Evaluate(f);
                }
                return true;
            default:
                // It waits for the formula that is reading it now.
                if (_path.LastIndexOf(f) is >= 0 and var i)
                {
                    _circular.UnionWith(_path.Skip(i));
                }
                return false;
        }
    }

    // ---- Which formula reads what ----

    /// <summary>The values of areas that several formulas read, as long as nothing in them changes.</summary>
    private readonly List<KnownRange> _known = [];

    /// <summary>A sum over twelve sheets asks for three columns of each in turn: if fewer were kept, none would be there when it is asked for again.</summary>
    private const int MostKnown = 128;

    /// <summary>The values of an area, taken out of the cells once for all who ask before something in it changes. Nobody may write into them.</summary>
    internal KnownRange Known(Sheet s, Area a)
    {
        foreach (var k in _known)
        {
            if (k.Area == a && k.Sheet == s)
            {
                return k;
            }
        }
        var values = new ArrayVal(a.Rows, a.Cols);
        var known = new KnownRange(s, a, values.Data);
        if (Fill(s, a, values.Data))
        {
            // Together they may hold no more than one area of the greatest size.
            while (_known.Count == MostKnown || _known.Count > 0 && _known.Sum(k => k.Area.Count) + a.Count > ArrayVal.MaxCells)
            {
                _known.RemoveAt(0);
            }
            _known.Add(known);
        }
        return known;
    }

    /// <summary>Puts the values of an area into a list, row by row; false when one of them needs the formula that is being worked out.</summary>
    internal bool Fill(Sheet s, Area a, CellValue[] into)
    {
        if (s.Spills.Count > 0)
        {
            var whole = true;
            foreach (var (row, col, value) in ValuesIn(s, a))
            {
                into[((row - a.Row1) * a.Cols) + col - a.Col1] = value;
                whole &= value is not { IsError: true, Error: ErrorCode.Circular };
            }
            return whole;
        }
        var all = true;
        var last = Math.Min(a.Row2, s.Cells.End);
        for (var row = a.Row1; row <= last; row++)
        {
            if (s.Cells.Row(row) is not { } data)
            {
                continue;
            }
            WorkGuard.Tick(a.Cols == 1 ? 1 : data.Count);
            for (var i = data.IndexFrom(a.Col1); i < data.Count && data.ColAt(i) is var col && col <= a.Col2; i++)
            {
                var cell = data.CellAt(i);
                var value = cell.Constant;
                if (cell.Formula is { } f)
                {
                    var fresh = Fresh(f);
                    all &= fresh;
                    value = fresh ? f.Result : ErrorCode.Circular;
                }
                into[((row - a.Row1) * a.Cols) + col - a.Col1] = value;
            }
        }
        return all;
    }

    /// <summary>
    /// The numbers of an area, in order; what else is there is passed over ("all": texts count as 0, TRUE as 1). An error in it
    /// is given back at once.
    /// </summary>
    internal CellValue? Numbers(Sheet s, Area a, List<double> into, bool all)
    {
        if (s.Spills.Count > 0)
        {
            foreach (var (_, _, v) in ValuesIn(s, a))
            {
                if (Take(v) is { } wrong)
                {
                    return wrong;
                }
            }
            return null;
        }
        var last = Math.Min(a.Row2, s.Cells.End);
        for (var row = a.Row1; row <= last; row++)
        {
            if (s.Cells.Row(row) is not { } data)
            {
                continue;
            }
            for (var i = data.IndexFrom(a.Col1); i < data.Count && data.ColAt(i) <= a.Col2; i++)
            {
                WorkGuard.Tick();
                var cell = data.CellAt(i);
                if (Take(cell.Formula is not { } f ? cell.Constant : Fresh(f) ? f.Result : ErrorCode.Circular) is { } wrong)
                {
                    return wrong;
                }
            }
        }
        return null;

        CellValue? Take(CellValue v)
        {
            if (v.IsNumber)
            {
                into.Add(v.Number);
            }
            else if (v.IsError)
            {
                return v;
            }
            else if (all && !v.IsEmpty)
            {
                into.Add(v.IsBool ? v.Number : 0);
            }
            return null;
        }
    }

    /// <summary>A cell has, or will have, another value.</summary>
    private void Forget(Sheet s, int row, int col)
    {
        for (var i = _known.Count - 1; i >= 0; i--)
        {
            if (_known[i].Sheet == s && _known[i].Area.Contains(row, col))
            {
                _known.RemoveAt(i);
            }
        }
    }

    private Index Of(Sheet s)
    {
        if (!_index.TryGetValue(s, out var i))
        {
            _index[s] = i = new Index();
        }
        return i;
    }

    private RangeNode NodeFor(Sheet s, Area a)
    {
        var index = Of(s);
        RangeNode? node;
        if (a.IsSingle)
        {
            var key = Sheet.Key(a.Row1, a.Col1);
            if (!index.Cells.TryGetValue(key, out node))
            {
                index.Cells[key] = node = new RangeNode(s, a);
            }
            return node;
        }
        if (!index.Ranges.TryGetValue(a, out node))
        {
            index.Ranges[a] = node = new RangeNode(s, a);
            if (Tiles(a) is { } tiles)
            {
                foreach (var t in tiles)
                {
                    if (!index.Tiles.TryGetValue(t, out var list))
                    {
                        index.Tiles[t] = list = [];
                    }
                    list.Add(node);
                }
            }
            else
            {
                index.Wide.Add(node);
            }
        }
        return node;
    }

    private static long Tile(int row, int col) => ((long)(row / TileRows) << 12) | (uint)(col / TileCols);

    private static List<long>? Tiles(Area a)
    {
        int r1 = a.Row1 / TileRows, r2 = a.Row2 / TileRows, c1 = a.Col1 / TileCols, c2 = a.Col2 / TileCols;
        if ((long)(r2 - r1 + 1) * (c2 - c1 + 1) > MaxTiles)
        {
            return null;
        }
        var list = new List<long>();
        for (var r = r1; r <= r2; r++)
        {
            for (var c = c1; c <= c2; c++)
            {
                list.Add(((long)r << 12) | (uint)c);
            }
        }
        return list;
    }

    private void Drop(RangeNode node)
    {
        var index = Of(node.Sheet);
        if (node.Area.IsSingle)
        {
            index.Cells.Remove(Sheet.Key(node.Area.Row1, node.Area.Col1));
            return;
        }
        index.Ranges.Remove(node.Area);
        if (Tiles(node.Area) is { } tiles)
        {
            foreach (var t in tiles)
            {
                if (index.Tiles.TryGetValue(t, out var list))
                {
                    list.Remove(node);
                }
            }
        }
        else
        {
            index.Wide.Remove(node);
        }
    }

    private void Register(Formula f, Sheet s, int row, int col)
    {
        f.Sheet = s;
        f.Row = row;
        f.Col = col;
        f.Volatile = false;
        f.Mark = 0;
        if (f.Tree is null)
        {
            f.CanCalculate = false;
            f.Inputs = [];
            return;
        }
        _inputs.Clear();
        _names.Clear();
        _network++;
        Collect(f.Tree, f, s, _inputs, 0);
        if (f is { Kind: FormulaKind.DataTable, ArrayArea: { } results })
        {
            _tables.Add(f);
            var (above, left) = HeadsOf(results);
            _inputs.Add(NodeFor(s, above));
            _inputs.Add(NodeFor(s, left));
        }
        f.Inputs = _inputs.Count < 8 ? Different(_inputs) : [.. _inputs.Distinct()];
        foreach (var n in f.Inputs)
        {
            n.Add(f);
        }
        if (f.Volatile)
        {
            _volatile.Add(f);
        }
    }

    /// <summary>Holds what one formula reads while it is looked through; there are too many formulas for a list each.</summary>
    private readonly List<RangeNode> _inputs = [];

    /// <summary>The names in it that have been looked through: made of each other, they would be gone through millions of times.</summary>
    private readonly HashSet<DefinedName> _names = new(ReferenceEqualityComparer.Instance);

    private static RangeNode[] Different(List<RangeNode> list)
    {
        for (var i = list.Count - 1; i > 0; i--)
        {
            if (list.IndexOf(list[i]) < i)
            {
                list.RemoveAt(i);
            }
        }
        return [.. list];
    }

    private void Unregister(Formula f)
    {
        foreach (var n in f.Inputs)
        {
            n.Remove(f);
            if (n.IsUnused)
            {
                Drop(n);
            }
        }
        f.Inputs = [];
        _network++;
        _tables.Remove(f);
        _plain.Remove(f);
        _late.Remove(f);
        _volatile.Remove(f);
        _seesHidden.Remove(f);
        _byPlace.Remove(f);
        _told.Remove(f);
        _groupings.Remove(f);
        _newest.Remove(f);
        OutsideVersion += _outside.Remove(f) ? 1 : 0;
        f.Sheet?.Blocked.Remove(f);
        Fill(f, null);
        // It may still stand in the list of waiting formulas; without a sheet it is passed over there.
        f.Dirty = false;
        f.Sheet = null;
    }

    private void Collect(Node node, Formula f, Sheet home, List<RangeNode> inputs, int depth)
    {
        if (!System.Runtime.CompilerServices.RuntimeHelpers.TryEnsureSufficientExecutionStack())
        {
            // Too deep to look through (names within names): then it is worked out every time.
            f.Volatile = true;
            return;
        }
        // A sum of hundreds of cells is as many levels deep, all of them to the left.
        while (node is BinaryNode { Left: BinaryNode } chain)
        {
            Collect(chain.Right, f, home, inputs, depth);
            if (chain.Op == Op.Range)
            {
                f.Volatile = true;
                _byPlace.Add(f);
            }
            node = chain.Left;
        }
        switch (node)
        {
            case AreaNode { Sheet.Book: not null } or NameNode { Sheet.Book: not null }:
                OutsideVersion += _outside.Add(f) ? 1 : 0;
                break;
            case AreaNode a:
                if (a.At(f.Row, f.Col) is { } area && a.Sheet?.IsDeleted != true)
                {
                    foreach (var s in SheetsOf(a.Sheet, home))
                    {
                        inputs.Add(NodeFor(s, area));
                    }
                }
                break;
            case NameNode n:
                if (book.FindName(n.Name, n.Sheet is null ? home : book.FindSheet(n.Sheet.Name)) is { Tree: { } tree } name)
                {
                    if (_names.Add(name))
                    {
                        Collect(tree, f, home, inputs, depth + 1);
                    }
                }
                else if (book.FindTable(n.Name) is { } table)
                {
                    inputs.Add(NodeFor(table.Sheet, table.DataArea));
                }
                break;
            case TableNode t:
                if (book.Resolve(t, home, f.Row, f.Col) is { } r)
                {
                    foreach (var (s, a) in r.Areas)
                    {
                        inputs.Add(NodeFor(s, a));
                    }
                }
                break;
            case ParenNode p: Collect(p.Arg, f, home, inputs, depth); break;
            case UnaryNode u: Collect(u.Arg, f, home, inputs, depth); break;
            case PercentNode p: Collect(p.Arg, f, home, inputs, depth); break;
            case SingleNode s: Collect(s.Arg, f, home, inputs, depth); break;
            case SpillNode s:
                Collect(s.Arg, f, home, inputs, depth);
                break;
            case BinaryNode b:
                Collect(b.Left, f, home, inputs, depth);
                Collect(b.Right, f, home, inputs, depth);
                if (b.Op == Op.Range)
                {
                    // What lies between two computed corners is not known in advance.
                    f.Volatile = true;
                    _byPlace.Add(f);
                }
                break;
            case CallNode c:
                f.Volatile |= c.Function?.Volatile == true;
                if (c.Name is "INDIRECT" or "OFFSET")
                {
                    _byPlace.Add(f);
                }
                if (c.Name is "SUBTOTAL" or "AGGREGATE")
                {
                    _seesHidden.Add(f);
                }
                if (IsWatched(c))
                {
                    _groupings.Add(f);
                }
                if (c.Function is { IsNewest: true })
                {
                    _newest.Add(f);
                }
                if (c.Sheet?.Book is not null)
                {
                    OutsideVersion += _outside.Add(f) ? 1 : 0;
                }
                for (var i = 0; i < c.Args.Count; i++)
                {
                    // ROW(A1) needs to know where A1 is, not what is in it: it may even stand in A1 itself.
                    var onlyPlace = c.Name is "ROW" or "COLUMN" or "ROWS" or "COLUMNS" or "ISREF" or "SHEET" or "AREAS" || c.Name == "OFFSET" && i == 0;
                    if (!(onlyPlace && c.Args[i] is AreaNode { Sheet: null or { Book: null } } or TableNode && onlyPlace))
                    {
                        Collect(c.Args[i], f, home, inputs, depth);
                    }
                }
                if (c.Function is null && book.FindName(c.Name, home) is { Tree: { } body } called && _names.Add(called))
                {
                    Collect(body, f, home, inputs, depth + 1);
                }
                break;
            case FunctionNode n:
                f.Volatile |= n.Function.Volatile;
                _newest.Add(f);
                break;
            case InvokeNode i:
                Collect(i.Target, f, home, inputs, depth);
                foreach (var a in i.Args)
                {
                    Collect(a, f, home, inputs, depth);
                }
                break;
        }
    }

    private IEnumerable<Sheet> SheetsOf(SheetSpec? spec, Sheet home)
    {
        if (spec is null)
        {
            return [home];
        }
        if (book.FindSheet(spec.Name) is not { } first)
        {
            return [];
        }
        if (spec.Last is null || book.FindSheet(spec.Last) is not { } last)
        {
            return [first];
        }
        var (i, j) = (book.Sheets.IndexOf(first), book.Sheets.IndexOf(last));
        return book.Sheets.Skip(Math.Min(i, j)).Take(Math.Abs(j - i) + 1).Where(s => s.IsWorksheet);
    }

    // ---- Changes ----

    /// <summary>A cell has got another content.</summary>
    internal void CellChanged(Sheet s, int row, int col, Cell? old, Cell? now)
    {
        if (_rebuild)
        {
            return;
        }
        if (ReferenceEquals(old?.Formula, now?.Formula) && (old?.Constant ?? CellValue.Empty) == (now?.Constant ?? CellValue.Empty))
        {
            // Only its looks have changed: no result depends on them, or none would be worked out anew in Excel either.
            return;
        }
        Forget(s, row, col);
        if (old?.Formula is { } gone)
        {
            if (gone.Filled is { } a)
            {
                // The cells its results were shown in are empty now.
                for (var r = a.Row1; r <= a.Row2; r++)
                {
                    for (var c = a.Col1; c <= a.Col2; c++)
                    {
                        _changed.Enqueue((s, r, c));
                    }
                }
            }
            Unregister(gone);
        }
        if (now?.Formula is { } f)
        {
            Register(f, s, row, col);
            MakeDirty(f);
        }
        if (s.Spills.TryGetValue(Sheet.Key(row, col), out var owner))
        {
            MakeDirty(owner);
        }
        foreach (var b in s.Blocked)
        {
            MakeDirty(b);
        }
        if (_tables.Count > 0 && (old?.IsBlank ?? true) != (now?.IsBlank ?? true))
        {
            _late.UnionWith(_tables.Where(t => !_plain.Contains(t) && t.Tree is not null));
        }
        _changed.Enqueue((s, row, col));
    }

    /// <summary>Rows were hidden or shown: SUBTOTAL and AGGREGATE leave the hidden ones out.</summary>
    internal void VisibilityChanged()
    {
        if (_rebuild)
        {
            return;
        }
        foreach (var f in _seesHidden)
        {
            // Thousands of rows fold up in one step; once is enough for all of them.
            if (!f.Dirty)
            {
                MakeDirty(f);
                _changed.Enqueue((f.Sheet!, f.Row, f.Col));
            }
        }
    }

    /// <summary>The sheet was protected or opened: formulas that are hidden then cannot be read by FORMULATEXT.</summary>
    internal void LockChanged(Sheet s)
    {
        if (_rebuild)
        {
            return;
        }
        var hides = new Dictionary<int, bool>();
        foreach (var (row, col, cell) in s.Cells.In(Area.Whole))
        {
            if (cell.Formula is null)
            {
                continue;
            }
            if (!hides.TryGetValue(cell.Style, out var hidden))
            {
                hides[cell.Style] = hidden = s.Book.Styles[cell.Style].HidesFormula;
            }
            if (hidden)
            {
                _changed.Enqueue((s, row, col));
            }
        }
    }

    /// <summary>Cells were merged or divided: results that take up several cells have no room on merged ones.</summary>
    internal void MergesChanged(Sheet sheet, IEnumerable<Area> areas)
    {
        if (_rebuild || sheet.Spills.Count == 0 && sheet.Blocked.Count == 0)
        {
            return;
        }
        var changed = areas.ToList();
        foreach (var f in sheet.Spills.Values.Distinct().Where(f => f.Kind == FormulaKind.Dynamic && f.Filled is { } filled && changed.Exists(filled.Overlaps)).Concat(sheet.Blocked).ToList())
        {
            if (!f.Dirty)
            {
                MakeDirty(f);
                _changed.Enqueue((sheet, f.Row, f.Col));
            }
        }
    }

    /// <summary>Rows, sheets, names or tables have changed: the whole network is built anew before the next calculation.</summary>
    internal void StructureChanged()
    {
        _rebuild = true;
        _known.Clear();
    }

    /// <summary>After reading a file: the formulas keep the results the file holds, except those without one.</summary>
    /// <param name="isOwn">This program has written the file.</param>
    internal void Load(IEnumerable<Formula> withoutResult, bool isOwn)
    {
        Build(dirty: false);
        // What had no room is tried again: only then does it know what it waits for.
        foreach (var f in _unsure.Where(f => f.Kind == FormulaKind.Dynamic || isOwn).ToList())
        {
            MakeDirty(f);
            _changed.Enqueue((f.Sheet!, f.Row, f.Col));
        }
        _unsure.Clear();
        // Files of earlier versions may have results in tables that must not be there.
        foreach (var f in withoutResult.Concat(book.Tables.SelectMany(t => t.Sheet.Spills.Values.Where(f => f.Kind == FormulaKind.Dynamic && f.Filled is { } filled && t.Area.Overlaps(filled)))).Distinct().ToList())
        {
            MakeDirty(f);
            _changed.Enqueue((f.Sheet!, f.Row, f.Col));
        }
        foreach (var f in _tables.Where(f => f.IsBehind))
        {
            // One that was behind when the file was saved is tried once more; when it still takes too long it says so again. Excel puts the same sign on tables that are all right.
            f.IsBehind = isOwn;
            if (isOwn)
            {
                _late.Add(f);
            }
        }
        if (isOwn)
        {
            GroupingsLoaded();
        }
    }

    /// <summary>What a file cannot say: results that had no room are an error like any other there, and a circle is a zero.</summary>
    private readonly List<Formula> _unsure = [];

    // One array formula for several cells has a zero in each of them.
    private static bool IsUnsure(Formula f) => f is { Tree: not null, HasStoredResult: true } && (f.Results is null || f.Kind == FormulaKind.Array && Array.TrueForAll(f.Results.Data, v => v.IsEmpty || v is { IsNumber: true, Number: 0 })) && (f is { Kind: FormulaKind.Dynamic, Result.IsError: true }
        || f.Result is { IsNumber: true, Number: 0 } && f.Kind != FormulaKind.DataTable && f.Attributes?.Any(a => a.Name.LocalName == "ca" && a.Value is "1" or "true") == true);

    private void Build(bool dirty)
    {
        _unsure.Clear();
        _rebuild = false;
        _known.Clear();
        _index.Clear();
        _volatile.Clear();
        _seesHidden.Clear();
        _byPlace.Clear();
        _told.Clear();
        _groupings.Clear();
        _newest.Clear();
        _outside.Clear();
        _tables.Clear();
        _plain.Clear();
        _late.Clear();
        _dirty.Clear();
        _changed.Clear();
        foreach (var s in book.Sheets)
        {
            if (!s.IsWorksheet)
            {
                continue;
            }
            s.Spills.Clear();
            s.Blocked.Clear();
            s.ForgetExtent();
            foreach (var (row, col, cell) in s.Cells.In(Area.Whole))
            {
                if (cell.Formula is not { } f)
                {
                    continue;
                }
                f.Dirty = false;
                Register(f, s, row, col);
                if (!dirty && IsUnsure(f))
                {
                    _unsure.Add(f);
                }
                if (f.Results is not null || f.Kind is FormulaKind.Array)
                {
                    var area = f.Kind is FormulaKind.Array or FormulaKind.DataTable ? f.ArrayArea : f.Results is { } r ? new Area(row, col, row + r.Rows - 1, col + r.Cols - 1) : (Area?)null;
                    if (f.Kind == FormulaKind.Dynamic && area is { } wanted && IsTaken(s, wanted))
                    {
                        // Rows or columns between two results are gone, or a file says so: they would lie on each other. The one further up has the cells, as everywhere.
                        (f.Aside, f.Results, f.Filled) = (f.Results, null, null);
                        s.Blocked.Add(f);
                        if (!dirty)
                        {
                            _unsure.Add(f);
                        }
                    }
                    else
                    {
                        Fill(f, area);
                    }
                }
                if (dirty)
                {
                    MakeDirty(f);
                }
            }
        }
    }

    private static bool IsTaken(Sheet s, Area a)
    {
        if (s.Spills.Count == 0)
        {
            return false;
        }
        for (var r = a.Row1; r <= a.Row2; r++)
        {
            for (var c = a.Col1; c <= a.Col2; c++)
            {
                if (s.Spills.ContainsKey(Sheet.Key(r, c)))
                {
                    return true;
                }
            }
        }
        return false;
    }

    private void MakeDirty(Formula f)
    {
        if (f.Kind == FormulaKind.DataTable)
        {
            if (f.Tree is not null && !_isTrying)
            {
                _late.Add(f);
            }
            return;
        }
        if (!f.Dirty && f.Tree is not null)
        {
            Remember(f);
            f.Dirty = true;
            f.Mark = 0;
            _dirty.Add(f);
            if (_known.Count > 0)
            {
                Forget(f.Sheet!, f.Row, f.Col);
            }
        }
    }

    /// <summary>The workbook is being read: nobody has it yet, so nothing is lost when the user calls that off in the middle of a formula that takes for ever.</summary>
    internal bool IsBeingRead { get; set; }

    private StopSign.Pause Whole() => IsBeingRead ? default : StopSign.Hold();

    /// <summary>Works out everything again, as after opening a file from a program that stores no results.</summary>
    public void RecalculateAll()
    {
        using var pause = Whole();
        Build(dirty: true);
        Recalculate();
    }

    /// <summary>Another number after every change of the workbook; what is worked out from the cells is good as long as it stays.</summary>
    public int Version { get; private set; }

    /// <summary>Brings every result up to date after changes.</summary>
    public void Recalculate()
    {
        using var pause = Whole();
        Version++;
        _tableClock = null;
        _groupingClock.Reset();
        if (_rebuild)
        {
            Build(dirty: true);
        }
        foreach (var f in _volatile)
        {
            if (!f.Dirty)
            {
                MakeDirty(f);
                _changed.Enqueue((f.Sheet!, f.Row, f.Col));
            }
        }
        foreach (var f in _told)
        {
            if (!f.Dirty)
            {
                MakeDirty(f);
                _changed.Enqueue((f.Sheet!, f.Row, f.Col));
            }
        }
        Rounds();
        _changed.Clear();
        _isAskedFor = false;
        // Whoever tries something later has a time of his own.
        _tableClock = null;
        // They are large, and the next change makes most of them useless.
        _known.Clear();
        foreach (var n in _looked)
        {
            n.Now = null;
        }
        _looked.Clear();
        if (_dirty.Capacity > 100_000)
        {
            _dirty.Capacity = 0;
        }
    }

    private void Rounds()
    {
        _once.Clear();
        _over.Clear();
        (_hasMoved, _again) = (false, 0);
        // Array results may land on cells other formulas read: then those are worked out in another round.
        for (var round = 0; round < 40; round++)
        {
            if (round == 30 && !_isTrying && _late.Count > 0)
            {
                // Something goes round in a circle and never comes to rest: the tables do not wait for it any longer.
                _changed.Clear();
                WorkOutTables();
            }
            Spread();
            if (_dirty.Count == 0)
            {
                if (_isTrying || !WorkOutTables())
                {
                    break;
                }
                Again();
                continue;
            }
            _pass++;
            // Formulas can be added to the list while it is worked through.
            for (var i = 0; i < _dirty.Count; i++)
            {
                if (_dirty[i].Dirty && _dirty[i].Sheet is not null)
                {
                    Work(_dirty[i]);
                }
            }
            _dirty.Clear();
            Again();
            if (_changed.Count == 0 && _late.Count == 0 && _dirty.Count == 0)
            {
                break;
            }
        }
        if (!_isTrying)
        {
            // What is left are tables that depend on each other in turns: they stay as they are.
            _late.Clear();
        }
    }

    private void Again()
    {
        if (_hasMoved && ++_again < 9)
        {
            foreach (var f in _byPlace)
            {
                MakeDirty(f);
            }
        }
        _hasMoved = false;
    }

    private int _again;

    /// <summary>Marks every formula that depends, directly or not, on a changed cell.</summary>
    private void Spread()
    {
        _spread++;
        var next = 0;
        while (true)
        {
            // Formulas marked before (new ones) pass the change on as well.
            for (; next < _dirty.Count; next++)
            {
                var f = _dirty[next];
                if (f.Sheet is null)
                {
                    continue;
                }
                _changed.Enqueue((f.Sheet, f.Row, f.Col));
                if (f.Filled is { } a)
                {
                    for (var r = a.Row1; r <= a.Row2; r++)
                    {
                        for (var c = a.Col1; c <= a.Col2; c++)
                        {
                            _changed.Enqueue((f.Sheet!, r, c));
                        }
                    }
                }
            }
            if (!_changed.TryDequeue(out var x))
            {
                return;
            }
            if (!_index.TryGetValue(x.Sheet, out var index))
            {
                continue;
            }
            if (index.Cells.TryGetValue(Sheet.Key(x.Row, x.Col), out var one))
            {
                MarkUsers(one);
            }
            if (index.Tiles.TryGetValue(Tile(x.Row, x.Col), out var list))
            {
                foreach (var n in list)
                {
                    if (n.Area.Contains(x.Row, x.Col))
                    {
                        MarkUsers(n);
                    }
                }
            }
            foreach (var n in index.Wide)
            {
                if (n.Marked != _spread && n.Area.Contains(x.Row, x.Col))
                {
                    MarkUsers(n);
                }
            }
        }
    }

    private int _spread;

    private void MarkUsers(RangeNode n)
    {
        if (n.Marked == _spread)
        {
            return;
        }
        n.Marked = _spread;
        if (n.User is { } one)
        {
            Mark(one);
            return;
        }
        foreach (var f in n.Users)
        {
            Mark(f);
        }

        void Mark(Formula f)
        {
            // A trial is over before anybody looks: the results are still those of now.
            f.IsBehind |= !_isTrying;
            MakeDirty(f);
        }
    }

    // ---- Working out ----

    // What Formula.Mark says about a formula that waits to be worked out.
    private const byte Unvisited = 0, Visited = 1, InCircle = 2, Running = 3;

    /// <summary>The formulas being worked out at the moment, each reading the next.</summary>
    private readonly List<Formula> _path = [];

    private readonly HashSet<Formula> _circular = [];

    private sealed class Frame(Formula formula, int order)
    {
        public readonly Formula Formula = formula;
        public readonly int Order = order;
        public int Low = order;
        public int Input;
        public int Next;
        public IReadOnlyList<Formula>? Waiting;
        public bool Left;
    }

    /// <summary>
    /// Works out a formula after those it needs, with a list of its own instead of recursion: chains can be long. Formulas
    /// that need each other in a circle are found on the way (Tarjan's method) and are worked out together, always in the
    /// same order, so the result does not depend on where the work was begun.
    /// </summary>
    private void Work(Formula start)
    {
        if (!NeedsOthers(start))
        {
            Evaluate(start);
            return;
        }
        var frames = new Stack<Frame>();
        var open = new List<Formula>();
        var orders = new Dictionary<Formula, int>(ReferenceEqualityComparer.Instance);
        void Enter(Formula f)
        {
            f.Mark = Visited;
            orders[f] = orders.Count;
            open.Add(f);
            frames.Push(new Frame(f, orders.Count - 1));
        }
        Enter(start);
        while (frames.TryPeek(out var frame))
        {
            if (NextInput(frame) is { } g)
            {
                if (g.Mark == Unvisited)
                {
                    Enter(g);
                }
                else if (orders.TryGetValue(g, out var order))
                {
                    frame.Low = Math.Min(frame.Low, order);
                }
                continue;
            }
            frames.Pop();
            if (frames.TryPeek(out var before))
            {
                before.Low = Math.Min(before.Low, frame.Low);
            }
            if (frame.Low != frame.Order)
            {
                continue;
            }
            // Everything from this formula on belongs together; usually it is this one alone.
            var at = open.LastIndexOf(frame.Formula);
            if (at == open.Count - 1)
            {
                open.RemoveAt(at);
                orders.Remove(frame.Formula);
                Evaluate(frame.Formula);
                continue;
            }
            var circle = open.GetRange(at, open.Count - at);
            open.RemoveRange(at, open.Count - at);
            foreach (var f in circle)
            {
                f.Mark = InCircle;
                orders.Remove(f);
            }
            circle.Sort((x, y) => x.Sheet == y.Sheet ? Sheet.Key(x.Row, x.Col).CompareTo(Sheet.Key(y.Row, y.Col)) : book.Sheets.IndexOf(x.Sheet!).CompareTo(book.Sheets.IndexOf(y.Sheet!)));
            foreach (var f in circle)
            {
                if (f.Dirty)
                {
                    Evaluate(f);
                }
            }
        }
    }

    /// <summary>Whether something a formula reads has to be worked out first. Mostly nothing has, and then all of the above is not needed.</summary>
    private bool NeedsOthers(Formula f)
    {
        foreach (var n in f.Inputs)
        {
            if (n.Area.IsSingle && n.Sheet.Spills.Count == 0)
            {
                if (n.Sheet.Cells.Get(n.Area.Row1, n.Area.Col1)?.Formula is { Dirty: true })
                {
                    return true;
                }
                continue;
            }
            var waiting = WaitingIn(n);
            foreach (var g in waiting)
            {
                if (g.Dirty)
                {
                    return true;
                }
            }
            if (waiting.Count > 8)
            {
                // The next formula that reads the same cells need not go through them again.
                n.Now = new RangeNode.Work(_pass);
            }
        }
        return false;
    }

    /// <summary>The next formula this one waits for; null when there are no more.</summary>
    private Formula? NextInput(Frame frame)
    {
        while (true)
        {
            if (frame.Waiting is null)
            {
                if (frame.Input == frame.Formula.Inputs.Length)
                {
                    return null;
                }
                frame.Waiting = WaitingIn(frame.Formula.Inputs[frame.Input]);
                frame.Next = 0;
                frame.Left = false;
            }
            while (frame.Next < frame.Waiting.Count)
            {
                var g = frame.Waiting[frame.Next++];
                if (g.Dirty)
                {
                    // Looked at once more afterwards, to know whether it is done.
                    frame.Left |= g.Mark != Unvisited;
                    return g;
                }
            }
            if (!frame.Left && frame.Waiting.Count > 8 && frame.Waiting.All(g => !g.Dirty))
            {
                // The next formula that reads the same cells need not go through them again.
                frame.Formula.Inputs[frame.Input].Now = new RangeNode.Work(_pass);
            }
            frame.Waiting = null;
            frame.Input++;
        }
    }

    private void Evaluate(Formula f)
    {
        f.Mark = Running;
        _path.Add(f);
        Compute(f);
        _path.RemoveAt(_path.Count - 1);
        var isCircle = _circular.Remove(f);
        if (!_isTrying && (isCircle || _over.Contains(f) || _told.Count > 0))
        {
            _ = isCircle || _over.Contains(f) ? _told.Add(f) : _told.Remove(f);
        }
        if (isCircle)
        {
            if (f.Kind != FormulaKind.Normal && !_once.Add(f))
            {
                _over.Add(f);
            }
            if (f.Kind != FormulaKind.Normal)
            {
                f.Sheet!.Blocked.Remove(f);
                Publish(f, null, null);
            }
            Show(f, ErrorCode.Circular);
        }
        f.Dirty = false;
        f.Mark = Unvisited;
    }

    private void Show(Formula f, CellValue result)
    {
        if (f.Result != result)
        {
            Remember(f);
            f.Result = result;
            f.Sheet!.Changed = true;
            if (_known.Count > 0)
            {
                Forget(f.Sheet, f.Row, f.Col);
            }
        }
    }

    private IReadOnlyList<Formula> WaitingIn(RangeNode n)
    {
        var s = n.Sheet;
        if (n.Area.IsSingle)
        {
            if (s.Cells.Get(n.Area.Row1, n.Area.Col1)?.Formula is { } f)
            {
                return [f];
            }
            return s.Spills.Count > 0 && s.Spills.TryGetValue(Sheet.Key(n.Area.Row1, n.Area.Col1), out var owner) ? [owner] : [];
        }
        if (n.Now is { } known && known.Pass == _pass)
        {
            return known.Waiting;
        }
        n.Now = new RangeNode.Work(_pass);
        _looked.Add(n);
        var waiting = n.Now.Waiting;
        var area = Eval.Trim(s, n.Area);
        if (area.Count > _dirty.Count)
        {
            foreach (var f in _dirty)
            {
                if (f.Dirty && f.Sheet == s && (area.Contains(f.Row, f.Col) || f.Filled is { } filled && filled.Overlaps(area)))
                {
                    waiting.Add(f);
                }
            }
        }
        else
        {
            foreach (var (_, _, cell) in s.Cells.In(area))
            {
                if (cell.Formula is { Dirty: true } f)
                {
                    waiting.Add(f);
                }
            }
            if (s.Spills.Count > 0)
            {
                waiting.AddRange(s.Spills.Where(p => p.Value.Dirty && area.Contains((int)(p.Key >> 14), (int)(p.Key & 16383))).Select(p => p.Value).Distinct());
            }
        }
        return waiting;
    }

    /// <summary>
    /// The results of a formula stay as they are, because nobody here can work them out again (or not now). They still have to share the sheet with everything else: what somebody has typed
    /// into them has the right of way, and when that goes, or the formula comes back after it was deleted, they are there again.
    /// </summary>
    private void Stay(Formula f)
    {
        if (f.Kind != FormulaKind.Dynamic || (f.Results ?? f.Aside) is not { } r || r.Rows == 1 && r.Cols == 1)
        {
            return;
        }
        var s = f.Sheet!;
        var area = new Area(f.Row, f.Col, f.Row + r.Rows - 1, f.Col + r.Cols - 1);
        s.Blocked.Remove(f);
        if (!IsFree(s, area, f))
        {
            Remember(f);
            f.Aside = r;
            s.Blocked.Add(f);
            Publish(f, null, null);
            Show(f, ErrorCode.Spill);
        }
        else if (f.Filled is null)
        {
            Remember(f);
            f.Aside = null;
            MakeRoom(s, area, f);
            Publish(f, r, area);
            Show(f, r[0, 0] is { IsEmpty: false } first ? first : 0.0);
        }
    }

    /// <summary>Of two results that want the same cells the one further up (or to the left) gets them; <see cref="IsFree"/> has seen that the others stand further down.</summary>
    private void MakeRoom(Sheet s, Area area, Formula f)
    {
        foreach (var other in s.Spills.Where(p => p.Value != f && area.Contains((int)(p.Key >> 14), (int)(p.Key & 16383))).Select(p => p.Value).Distinct().ToList())
        {
            Remember(other);
            // One that is not worked out here has only these.
            other.Aside = other.CanCalculate && !other.IsGivenUp ? null : other.Results;
            Publish(other, null, null);
            s.Blocked.Add(other);
            Show(other, ErrorCode.Spill);
            _changed.Enqueue((s, other.Row, other.Col));
        }
    }

    private void Compute(Formula f)
    {
        // Another formula may have asked for this one while it was watched itself; its time is not that of this one.
        var (outer, ran) = (WorkGuard.Pause(), _groupingClock.IsRunning);
        _groupingClock.Stop();
        try
        {
            ComputeAlone(f);
        }
        finally
        {
            WorkGuard.Resume(outer);
            if (ran)
            {
                _groupingClock.Start();
            }
        }
    }

    private void ComputeAlone(Formula f)
    {
        if (f.KeepsLast)
        {
            f.CanCalculate = false;
            Stay(f);
            return;
        }
        var s = f.Sheet!;
        var e = new Eval(book, s, f.Row, f.Col);
        CellValue result;
        ArrayVal? results = null;
        var guard = Watched(f);
        if (guard?.IsUp == true)
        {
            // Not even begun: a short one is not looked at before it is through, and there may be thousands of them.
            GiveUp(f);
            return;
        }
        try
        {
            if (guard is not null)
            {
                _groupingClock.Start();
                guard.Enter();
            }
            var v = e.Run(f.Tree!, f.Kind != FormulaKind.Normal);
            if (f.Kind == FormulaKind.Normal)
            {
                result = e.One(v);
            }
            else
            {
                results = e.ToArray(v);
                result = results[0, 0];
            }
        }
        catch (InsufficientExecutionStackException)
        {
            result = _path.Count > 1 ? ErrorCode.Circular : ErrorCode.Num;
        }
        catch (Exception x) when (guard is not null && guard.Over is WorkLimit.Time or WorkLimit.StepTime && WorkGuard.IsStop(x))
        {
            GiveUp(f);
            return;
        }
        catch (Exception x) when (x is FormulaLimitException || WorkGuard.IsStop(x))
        {
            // A macro that is broken off takes back everything it has done, this result included.
            result = ErrorCode.Num;
        }
        finally
        {
            if (guard is not null)
            {
                guard.Leave();
                _groupingClock.Stop();
            }
        }
        if (_circular.Contains(f) || _over.Contains(f))
        {
            // Its results would lie on what it reads: shown for a moment, they would begin the same round again and again.
            (result, results) = (ErrorCode.Circular, null);
        }
        if (e.Unsupported)
        {
            f.CanCalculate = false;
            if (f.HasStoredResult)
            {
                Stay(f);
                return;
            }
            results = null;
        }
        else
        {
            (f.CanCalculate, f.IsBehind) = (true, false);
            f.IsGivenUp &= _isTrying;
            f.Aside = _isTrying ? f.Aside : null;
        }
        if (result.IsEmpty)
        {
            result = 0.0;
        }
        if (f.Kind == FormulaKind.Dynamic)
        {
            s.Blocked.Remove(f);
            if (results is not null && (results.Rows > 1 || results.Cols > 1))
            {
                var area = new Area(f.Row, f.Col, f.Row + results.Rows - 1, f.Col + results.Cols - 1);
                if (IsFree(s, area, f))
                {
                    MakeRoom(s, area, f);
                    Publish(f, results, area);
                }
                else
                {
                    s.Blocked.Add(f);
                    result = ErrorCode.Spill;
                    Publish(f, null, null);
                }
            }
            else
            {
                Publish(f, null, null);
            }
        }
        else if (f.Kind == FormulaKind.Array)
        {
            Publish(f, results ?? new ArrayVal(1, 1, [result]), f.ArrayArea);
        }
        Show(f, result);
    }

    /// <summary>Puts array results on their cells; what reads those cells is told when something is different there.</summary>
    private void Publish(Formula f, ArrayVal? results, Area? area)
    {
        Remember(f);
        var old = f.Results;
        var oldArea = f.Filled;
        f.Results = results;
        if (area == oldArea && old is not null && results is not null && old.Rows == results.Rows && old.Cols == results.Cols && old.Data.AsSpan().SequenceEqual(results.Data))
        {
            return;
        }
        if (area is null && oldArea is null)
        {
            return;
        }
        Fill(f, area);
        _hasMoved = true;
        f.Sheet!.Changed = true;
        _known.RemoveAll(k => k.Sheet == f.Sheet);
        if (oldArea is not null)
        {
            // Room may have been made for others.
            foreach (var b in f.Sheet.Blocked)
            {
                if (b != f)
                {
                    MakeDirty(b);
                }
            }
        }
        foreach (var a in new[] { oldArea, area })
        {
            if (a is not { } cells)
            {
                continue;
            }
            for (var r = cells.Row1; r <= cells.Row2; r++)
            {
                for (var c = cells.Col1; c <= cells.Col2; c++)
                {
                    if (r != f.Row || c != f.Col)
                    {
                        _changed.Enqueue((f.Sheet!, r, c));
                    }
                }
            }
        }
    }

    private static bool IsFree(Sheet s, Area area, Formula f)
    {
        if (area.Row2 >= A1.MaxRows || area.Col2 >= A1.MaxCols || s.Merges.Any(m => m.Overlaps(area)))
        {
            return false;
        }
        if (s.Book.Tables.Any(t => t.Sheet == s && t.Area.Overlaps(area)))
        {
            // As in Excel, which takes the whole file for damaged when it finds such a result in a table.
            return false;
        }
        foreach (var (row, col, cell) in s.Cells.In(area))
        {
            if (!cell.IsBlank && (row != f.Row || col != f.Col))
            {
                return false;
            }
        }
        return s.Spills.Count == 0 || !s.Spills.Any(p => p.Value != f && (p.Value.Kind is FormulaKind.Array or FormulaKind.DataTable || Sheet.Key(p.Value.Row, p.Value.Col) < Sheet.Key(f.Row, f.Col)) && area.Contains((int)(p.Key >> 14), (int)(p.Key & 16383)));
    }

    private static void Fill(Formula f, Area? area)
    {
        var s = f.Sheet;
        if (s is null)
        {
            return;
        }
        if (f.Filled is { } old)
        {
            for (var r = old.Row1; r <= old.Row2; r++)
            {
                for (var c = old.Col1; c <= old.Col2; c++)
                {
                    if (s.Spills.TryGetValue(Sheet.Key(r, c), out var owner) && owner == f)
                    {
                        s.Spills.Remove(Sheet.Key(r, c));
                    }
                }
            }
        }
        f.Filled = area;
        if (area is { } a)
        {
            for (var r = a.Row1; r <= a.Row2; r++)
            {
                for (var c = a.Col1; c <= a.Col2; c++)
                {
                    if (r != f.Row || c != f.Col)
                    {
                        s.Spills[Sheet.Key(r, c)] = f;
                    }
                }
            }
        }
    }

    // ---- Checking itself ----

    /// <summary>
    /// Works out every formula and lists those whose result differs from the stored one (Excel's, right after opening a
    /// file). Nothing is changed.
    /// </summary>
    public List<(Sheet Sheet, int Row, int Col, CellValue Stored, CellValue Own)> Compare() => Compare(out _);

    /// <inheritdoc cref="Compare()"/>
    /// <param name="compared">How many formulas had a stored result to compare with.</param>
    public List<(Sheet Sheet, int Row, int Col, CellValue Stored, CellValue Own)> Compare(out int compared)
    {
        compared = 0;
        var differences = new List<(Sheet, int, int, CellValue, CellValue)>();
        foreach (var s in book.Sheets.Where(x => x.IsWorksheet))
        {
            foreach (var (row, col, cell) in s.Cells.In(Area.Whole))
            {
                if (cell.Formula is not { Tree: not null, Volatile: false, HasStoredResult: true } f || f.Kind == FormulaKind.DataTable)
                {
                    continue;
                }
                var e = new Eval(book, s, row, col);
                CellValue own;
                try
                {
                    var v = e.Run(f.Tree, f.Kind != FormulaKind.Normal);
                    own = f.Kind == FormulaKind.Normal ? e.One(v) : e.ToArray(v)[0, 0];
                }
                catch (Exception x) when (x is InsufficientExecutionStackException or FormulaLimitException)
                {
                    own = ErrorCode.Num;
                }
                own = own.IsEmpty ? 0.0 : own;
                var same = own == f.Result || own.IsNumber && f.Result.IsNumber && Math.Abs(own.Number - f.Result.Number) <= 1e-9 * Math.Max(1, Math.Abs(f.Result.Number));
                compared += e.Unsupported ? 0 : 1;
                if (!same && !e.Unsupported)
                {
                    differences.Add((s, row, col, f.Result, own));
                }
            }
        }
        return differences;
    }
}
