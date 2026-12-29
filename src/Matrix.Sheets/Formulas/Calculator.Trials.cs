// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Common.Editing;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Formulas;

/// <summary>Questions to the network of formulas that change nothing: who reads a cell, and what would come out if something else stood in it.</summary>
public sealed partial class Calculator
{
    /// <summary>The formulas that read a cell, each once, in no order. What they reach with INDIRECT and OFFSET is not known here.</summary>
    internal IReadOnlyCollection<Formula> UsersOf(Sheet s, int row, int col)
    {
        if (_rebuild)
        {
            Recalculate();
        }
        var users = new HashSet<Formula>();
        if (!_index.TryGetValue(s, out var index))
        {
            return users;
        }
        if (index.Cells.TryGetValue(Sheet.Key(row, col), out var one))
        {
            users.UnionWith(one.Users);
        }
        if (index.Tiles.TryGetValue(Tile(row, col), out var list))
        {
            foreach (var n in list.Where(n => n.Area.Contains(row, col)))
            {
                users.UnionWith(n.Users);
            }
        }
        foreach (var n in index.Wide.Where(n => n.Area.Contains(row, col)))
        {
            users.UnionWith(n.Users);
        }
        return users;
    }

    /// <summary>The same, one after the other, for somebody who only wants to see a few of what may be a million; one may come twice.</summary>
    internal IEnumerable<Formula> SomeUsersOf(Sheet s, int row, int col)
    {
        if (_rebuild)
        {
            Recalculate();
        }
        if (!_index.TryGetValue(s, out var index))
        {
            yield break;
        }
        IEnumerable<RangeNode> ranges = index.Cells.TryGetValue(Sheet.Key(row, col), out var one) ? [one] : [];
        ranges = ranges.Concat(index.Tiles.TryGetValue(Tile(row, col), out var list) ? list.Where(n => n.Area.Contains(row, col)) : []).Concat(index.Wide.Where(n => n.Area.Contains(row, col)));
        foreach (var f in ranges.SelectMany(n => n.Users))
        {
            yield return f;
        }
    }

    /// <summary>What one cell would show if another one held something else; see <see cref="Try"/>.</summary>
    /// <param name="at">The cell that gets another value: no formula, and no part of the result of one.</param>
    /// <param name="value">What it holds meanwhile.</param>
    /// <param name="target">The cell that is asked for.</param>
    /// <param name="matters">Whether the one depends on the other at all.</param>
    internal CellValue WhatIf((Sheet Sheet, int Row, int Col) at, CellValue value, (Sheet Sheet, int Row, int Col) target, out bool matters)
    {
        if (_rebuild || _dirty.Count > 0 || _late.Count > 0)
        {
            Recalculate();
        }
        return Try([at], [[value]], [target], out matters)[0][0];
    }

    /// <summary>What some cells would show if others held something else, all of them at once.</summary>
    internal CellValue[] WhatIf(IReadOnlyList<((Sheet Sheet, int Row, int Col) At, CellValue Value)> instead, IReadOnlyList<(Sheet Sheet, int Row, int Col)> targets)
    {
        if (_rebuild || _dirty.Count > 0 || _late.Count > 0)
        {
            Recalculate();
        }
        return instead.Count == 0 ? [.. targets.Select(t => ValueAt(t.Sheet, t.Row, t.Col))] : Try([.. instead.Select(i => i.At)], [[.. instead.Select(i => i.Value)]], targets, out _)[0];
    }

    /// <summary>Something is being tried: "what if" tables keep the results they have, as they do in Excel.</summary>
    private bool _isTrying;

    /// <summary>What the formulas a trial has come across were like before it.</summary>
    private Dictionary<Formula, (CellValue Result, ArrayVal? Results, Area? Filled, ArrayVal? Aside, bool CanCalculate, bool IsBehind)>? _touched;

    /// <summary>A formula that takes long was broken off in the middle of a trial: what the trial has found is worth nothing.</summary>
    private bool _isBroken;

    private void Remember(Formula f) => _touched?.TryAdd(f, (f.Result, f.Results, f.Filled, f.Aside, f.CanCalculate, f.IsBehind));

    /// <summary>
    /// Puts other values into some cells, one set after the other, and says what others show then. Only what lies between them is worked out, and afterwards everything is as it was, to the last
    /// digit: results a file has brought along included. To be asked where the workbook is changed (nobody else may be reading it), and only when nothing waits to be worked out.
    /// </summary>
    /// <param name="at">The cells that get other values. A formula in them is set aside meanwhile.</param>
    /// <param name="trials">For each trial what they hold, in the same order.</param>
    /// <param name="targets">The cells that are asked for.</param>
    /// <param name="matters">Whether any of them depends on the cells at all.</param>
    /// <param name="goOn">Asked before every trial but the first; false ends it. With it fewer results may come back than were asked for.</param>
    /// <exception cref="CalledOffException">Without it: the user has called it off in the middle of a formula that takes long.</exception>
    private List<CellValue[]> Try(IReadOnlyList<(Sheet Sheet, int Row, int Col)> at, IReadOnlyList<IReadOnlyList<CellValue>> trials, IReadOnlyList<(Sheet Sheet, int Row, int Col)> targets, out bool matters, Func<bool>? goOn = null)
    {
        using var pause = StopSign.Hold();
        var asked = targets.Select(t => t.Sheet.Cells.Get(t.Row, t.Col)?.Formula ?? t.Sheet.Spills.GetValueOrDefault(Sheet.Key(t.Row, t.Col))).Distinct().OfType<Formula>().Where(f => f.Kind != FormulaKind.DataTable).ToList();
        var changed = book.Sheets.ConvertAll(x => (Sheet: x, x.Changed));
        var old = at.Select(c => c.Sheet.Cells.Get(c.Row, c.Col)).ToList();
        List<(Sheet Sheet, List<Formula> Blocked)>? blocked = null;
        var results = new List<CellValue[]>(trials.Count);
        matters = false;
        (_isTrying, _isBroken, _touched) = (true, false, []);
        try
        {
            Put(trials[0]);
            foreach (var f in _volatile)
            {
                MakeDirty(f);
            }
            Spread();
            // A formula that stands in one of the cells is not asked for anything meanwhile.
            var concerned = _dirty.Where(f => !at.Any(c => c.Sheet == f.Sheet && c.Row == f.Row && c.Col == f.Col)).ToList();
            var plain = _dirty.TrueForAll(f => f.Kind is FormulaKind.Normal);
            _wasPlain = plain;
            matters = asked.Exists(f => f.Dirty);
            if (!plain)
            {
                blocked = [.. book.Sheets.Where(s => s.IsWorksheet).Select(s => (s, s.Blocked.ToList()))];
            }
            for (var i = 0; i < trials.Count; i++)
            {
                if (i > 0)
                {
                    if (goOn?.Invoke() == false)
                    {
                        break;
                    }
                    if (!plain)
                    {
                        // Results that spread over cells begin where they were, and not where the trial before has left them.
                        Clean();
                        Restore();
                        Put(trials[i]);
                        foreach (var f in _volatile)
                        {
                            MakeDirty(f);
                        }
                        Spread();
                    }
                    else
                    {
                        Put(trials[i]);
                        _changed.Clear();
                        _dirty.Clear();
                        _dirty.AddRange(concerned);
                        foreach (var f in concerned)
                        {
                            f.Dirty = true;
                            f.Mark = Unvisited;
                        }
                    }
                }
                if (!plain)
                {
                    // Results that spread over cells can move others about: then all of it is worked out.
                    Rounds();
                }
                else
                {
                    _pass++;
                    foreach (var f in asked)
                    {
                        if (f.Dirty)
                        {
                            Work(f);
                        }
                    }
                    if (i == 0 && !concerned.Exists(f => f.Volatile))
                    {
                        // What none of them needs is left alone from now on.
                        foreach (var f in concerned)
                        {
                            f.Mark = Unvisited;
                        }
                        concerned.RemoveAll(f => f.Dirty);
                    }
                }
                if (_isBroken)
                {
                    return goOn is not null ? results : throw new CalledOffException();
                }
                results.Add([.. targets.Select(t => ValueAt(t.Sheet, t.Row, t.Col))]);
            }
            return results;
        }
        finally
        {
            Clean();
            for (var i = at.Count - 1; i >= 0; i--)
            {
                at[i].Sheet.Cells.Set(at[i].Row, at[i].Col, old[i]);
                at[i].Sheet.ForgetExtent();
            }
            Restore();
            foreach (var (sheet, was) in changed)
            {
                sheet.Changed = was;
            }
            (_isTrying, _touched) = (false, null);
        }

        // Everything the trial has come across is as it was, also what was moved out of the way.
        void Restore()
        {
            var moved = false;
            foreach (var (f, was) in _touched!)
            {
                if (f.Filled != was.Filled)
                {
                    Fill(f, null);
                    moved = true;
                }
            }
            foreach (var (f, was) in _touched)
            {
                if (f.Filled != was.Filled)
                {
                    Fill(f, was.Filled);
                }
                (f.Result, f.Results, f.Aside, f.CanCalculate, f.IsBehind) = (was.Result, was.Results, was.Aside, was.CanCalculate, was.IsBehind);
                f.Dirty = false;
                f.Mark = Unvisited;
            }
            foreach (var (sheet, waiting) in blocked ?? [])
            {
                sheet.Blocked.Clear();
                sheet.Blocked.UnionWith(waiting);
                if (moved)
                {
                    sheet.ForgetExtent();
                }
            }
        }

        void Put(IReadOnlyList<CellValue> values)
        {
            for (var i = 0; i < at.Count; i++)
            {
                var (s, row, col) = at[i];
                s.Cells.Set(row, col, new Cell(values[i], null, old[i]?.Style ?? s.StyleAt(row, col)));
                s.ForgetExtent();
                _changed.Enqueue(at[i]);
            }
            _known.Clear();
        }

        void Clean()
        {
            foreach (var f in _dirty)
            {
                f.Dirty = false;
                f.Mark = Unvisited;
            }
            _dirty.Clear();
            _changed.Clear();
            _known.Clear();
            _path.Clear();
            _circular.Clear();
            foreach (var n in _looked)
            {
                n.Now = null;
            }
            _looked.Clear();
        }
    }

    // ---- "What if" tables ----

    private readonly HashSet<Formula> _tables = [];

    /// <summary>Those over formulas with one result each. For all others it matters what stands anywhere: a list that is longer in a trial may have no room there.</summary>
    private readonly HashSet<Formula> _plain = [];

    private bool _wasPlain;

    /// <summary>The tables whose results have to be worked out anew.</summary>
    private readonly HashSet<Formula> _late = [];

    /// <summary>Another number whenever a formula comes or goes.</summary>
    private int _network;

    private readonly Dictionary<Formula, (int Network, bool IsCircle)> _circles = [];
    private System.Diagnostics.Stopwatch? _tableClock;

    /// <summary>
    /// So long all tables together may take after a change. What is not done by then keeps the numbers it has, and says so (<see cref="Formula.IsBehind"/>), until somebody asks for it
    /// (<see cref="CatchUp"/>): a table of a thousand rows over a large workbook would make every letter typed anywhere last for minutes.
    /// </summary>
    public TimeSpan MostForTables { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>The tables of a sheet, from the top.</summary>
    internal IReadOnlyList<Formula> TablesOf(Sheet sheet)
    {
        if (_rebuild)
        {
            Recalculate();
        }
        return _tables.Count == 0 ? [] : [.. _tables.Where(f => f.Sheet == sheet).OrderBy(f => Sheet.Key(f.Row, f.Col))];
    }

    /// <summary>A table shows numbers from before the last change, because working it out takes long.</summary>
    internal bool HasTablesBehind => _tables.Any(f => f.IsBehind) || HasGivenUp;

    /// <summary>The user may end it between two rows of a table: it keeps its old results then.</summary>
    private bool _canEnd;

    private bool IsOutOfTime => _tableClock is { } clock && clock.Elapsed > MostForTables || _canEnd && StopSign.IsWanted;

    /// <summary>Works out the tables that have fallen behind, however long it takes; until the user calls it off.</summary>
    /// <exception cref="CalledOffException">Those that were not reached are as they were.</exception>
    internal void CatchUp()
    {
        var limit = MostForTables;
        MostForTables = TimeSpan.MaxValue;
        var most = MostAtOnce;
        MostAtOnce = null;
        (_canEnd, _isAskedFor) = (true, true);
        try
        {
            _late.UnionWith(_tables.Where(f => f.IsBehind));
            TryAgain();
            Recalculate();
        }
        finally
        {
            (MostForTables, MostAtOnce) = (limit, most);
            (_canEnd, _isAskedFor) = (false, false);
        }
        if (StopSign.IsWanted && HasTablesBehind)
        {
            throw new CalledOffException();
        }
    }

    /// <summary>The cells above and to the left of the results; the corner belongs to those above.</summary>
    private static (Area Above, Area Left) HeadsOf(Area results) =>
        (new Area(results.Row1 - 1, results.Col1 - 1, results.Row1 - 1, results.Col2), new Area(results.Row1, results.Col1 - 1, results.Row2, results.Col1 - 1));

    /// <summary>Works out what waits; false when there is nothing.</summary>
    private bool WorkOutTables()
    {
        if (_late.Count == 0)
        {
            return false;
        }
        var waiting = _late.Where(f => f.Sheet is not null).OrderBy(f => book.Sheets.IndexOf(f.Sheet!)).ThenBy(f => Sheet.Key(f.Row, f.Col)).ToList();
        _late.Clear();
        _tableClock ??= System.Diagnostics.Stopwatch.StartNew();
        // First all of them, and then what they give: a trial begins and ends with nothing waiting to be worked out, so what one of them has changed would be forgotten by the next.
        foreach (var (f, found) in waiting.ConvertAll(f => (f, IsOutOfTime ? null : WorkOut(f))))
        {
            var results = found;
            f.CanCalculate = true;
            f.IsBehind = results is null;
            // One that never had any results must not look as if there were nothing.
            results ??= f.Results ?? Filled(f, ErrorCode.NA);
            Publish(f, results, f.ArrayArea);
            Show(f, results[0, 0]);
            _changed.Enqueue((f.Sheet!, f.Row, f.Col));
        }
        return true;
    }

    private static ArrayVal Filled(Formula f, CellValue with)
    {
        var all = new ArrayVal(f.ArrayArea!.Value.Rows, f.ArrayArea.Value.Cols);
        Array.Fill(all.Data, with);
        return all;
    }

    /// <summary>All results of a table; null when there was not enough time.</summary>
    private ArrayVal? WorkOut(Formula f)
    {
        var (s, a) = (f.Sheet!, f.ArrayArea!.Value);
        if (DataTables.IsBroken(f))
        {
            return Filled(f, ErrorCode.Ref);
        }
        if (IsCircle(f))
        {
            return Filled(f, ErrorCode.Circular);
        }
        var (rowInput, colInput) = DataTables.InputsOf(f);
        // The values are those of now, also where they are worked out from the very cell that is changed.
        CellValue[] above = [.. Enumerable.Range(a.Col1, a.Cols).Select(c => ValueAt(s, a.Row1 - 1, c))], left = [.. Enumerable.Range(a.Row1, a.Rows).Select(r => ValueAt(s, r, a.Col1 - 1))];
        var results = new ArrayVal(a.Rows, a.Cols);
        List<(Sheet, int, int)> at = [], heads = [];
        var trials = new List<IReadOnlyList<CellValue>>();
        if (rowInput is { } x)
        {
            at.Add((s, x.Row, x.Col));
        }
        if (colInput is { } y)
        {
            at.Add((s, y.Row, y.Col));
        }
        if (rowInput is not null && colInput is not null)
        {
            heads.Add((s, a.Row1 - 1, a.Col1 - 1));
            trials.AddRange(left.SelectMany(l => above.Select(b => (IReadOnlyList<CellValue>)[b, l])));
        }
        else if (rowInput is not null)
        {
            heads.AddRange(Enumerable.Range(a.Row1, a.Rows).Select(r => (s, r, a.Col1 - 1)));
            trials.AddRange(above.Select(b => (IReadOnlyList<CellValue>)[b]));
        }
        else
        {
            heads.AddRange(Enumerable.Range(a.Col1, a.Cols).Select(c => (s, a.Row1 - 1, c)));
            trials.AddRange(left.Select(l => (IReadOnlyList<CellValue>)[l]));
        }
        var found = Try(at, trials, heads, out _, () =>
        {
            WorkGuard.Tick();
            return !IsOutOfTime;
        });
        _ = _wasPlain ? _plain.Add(f) : _plain.Remove(f);
        if (found.Count < trials.Count)
        {
            return null;
        }
        for (var i = 0; i < found.Count; i++)
        {
            for (var k = 0; k < heads.Count; k++)
            {
                var v = found[i][k] is { IsEmpty: false } some ? some : 0.0;
                if (rowInput is not null && colInput is not null)
                {
                    results[i / a.Cols, i % a.Cols] = v;
                }
                else if (rowInput is not null)
                {
                    results[k, i] = v;
                }
                else
                {
                    results[i, k] = v;
                }
            }
        }
        return results;
    }

    /// <summary>Goes from some cells to every formula that reads them, by whatever way; to each once.</summary>
    /// <param name="sheet">Where it begins.</param>
    /// <param name="from">The cells.</param>
    /// <param name="goOn">Told of each formula and the cells it fills: whether those that read it are wanted as well; null ends it.</param>
    private void Follow(Sheet sheet, IEnumerable<Area> from, Func<Formula, Area, bool?> goOn)
    {
        var open = new Queue<(Sheet Sheet, Area Area)>(from.Select(a => (sheet, a)));
        var formulas = new HashSet<Formula>(ReferenceEqualityComparer.Instance);
        var nodes = new HashSet<RangeNode>(ReferenceEqualityComparer.Instance);
        // The large areas that were not come across yet: they are looked through for every cell.
        var wide = new Dictionary<Sheet, List<RangeNode>>();
        var isOver = false;
        while (!isOver && open.TryDequeue(out var x))
        {
            WorkGuard.Tick();
            if (!_index.TryGetValue(x.Sheet, out var index))
            {
                continue;
            }
            var a = x.Area;
            if (a.Count <= index.Cells.Count)
            {
                for (var r = a.Row1; r <= a.Row2; r++)
                {
                    for (var c = a.Col1; c <= a.Col2; c++)
                    {
                        if (index.Cells.TryGetValue(Sheet.Key(r, c), out var one))
                        {
                            Reached(one);
                        }
                    }
                }
            }
            else
            {
                foreach (var one in index.Cells.Values.Where(n => n.Area.Overlaps(a)).ToList())
                {
                    Reached(one);
                }
            }
            long tiles = ((a.Row2 / TileRows) - (a.Row1 / TileRows) + 1L) * ((a.Col2 / TileCols) - (a.Col1 / TileCols) + 1L);
            foreach (var list in tiles > index.Tiles.Count ? index.Tiles.Values : from r in Enumerable.Range(a.Row1 / TileRows, (a.Row2 / TileRows) - (a.Row1 / TileRows) + 1)
                from c in Enumerable.Range(a.Col1 / TileCols, (a.Col2 / TileCols) - (a.Col1 / TileCols) + 1) where index.Tiles.ContainsKey(Tile(r * TileRows, c * TileCols)) select index.Tiles[Tile(r * TileRows, c * TileCols)])
            {
                foreach (var n in list)
                {
                    if (n.Area.Overlaps(a))
                    {
                        Reached(n);
                    }
                }
            }
            if (!wide.TryGetValue(x.Sheet, out var rest))
            {
                wide[x.Sheet] = rest = [.. index.Wide];
            }
            rest.RemoveAll(n =>
            {
                if (!n.Area.Overlaps(a))
                {
                    return false;
                }
                Reached(n);
                return true;
            });
        }

        void Reached(RangeNode n)
        {
            if (isOver || !nodes.Add(n))
            {
                return;
            }
            foreach (var f in n.Users)
            {
                if (isOver || f.Sheet is not { } on || !formulas.Add(f))
                {
                    continue;
                }
                var filled = f.Filled ?? Area.Of(f.Row, f.Col);
                switch (goOn(f, filled))
                {
                    case null: isOver = true; break;
                    case true: open.Enqueue((on, filled)); break;
                }
            }
        }
    }

    private (int Version, HashSet<Formula> Formulas)? _afterTables;

    /// <summary>
    /// A cell shows a result of a "what if" table, or something that is worked out from one, by whatever way. During a trial tables keep their results, so nothing can be said about such a cell before.
    /// </summary>
    internal bool ReadsTables(Sheet sheet, int row, int col)
    {
        if (_rebuild)
        {
            Recalculate();
        }
        if (_tables.Count == 0 || (sheet.Cells.Get(row, col)?.Formula ?? sheet.Spills.GetValueOrDefault(Sheet.Key(row, col))) is not { } asked)
        {
            return false;
        }
        if (_afterTables is not { } known || known.Version != Version)
        {
            var all = new HashSet<Formula>(ReferenceEqualityComparer.Instance);
            foreach (var on in _tables.GroupBy(t => t.Sheet!))
            {
                Follow(on.Key, on.Select(t => t.ArrayArea!.Value), (f, _) => all.Add(f));
            }
            _afterTables = known = (Version, all);
        }
        return asked.Kind == FormulaKind.DataTable || known.Formulas.Contains(asked);
    }

    /// <summary>Whether one of the cells reads the area, by whatever way. What stands in the cells that are set aside does not count.</summary>
    internal bool Reads(IReadOnlyList<(Sheet Sheet, int Row, int Col)> cells, Sheet sheet, Area area, IReadOnlyList<CellPos> aside)
    {
        if (_rebuild)
        {
            Recalculate();
        }
        var found = false;
        Follow(sheet, [area], (f, filled) =>
        {
            if (f.Sheet == sheet && filled.IsSingle && aside.Contains(filled.TopLeft))
            {
                return false;
            }
            found = cells.Any(c => c.Sheet == f.Sheet && filled.Contains(c.Row, c.Col));
            return found ? null : true;
        });
        return found;
    }

    /// <summary>The formulas in the head read the results of the table, by whatever way.</summary>
    private bool IsCircle(Formula table)
    {
        if (_circles.TryGetValue(table, out var known) && known.Network == _network)
        {
            return known.IsCircle;
        }
        if (_circles.Count > _tables.Count + 100)
        {
            _circles.Clear();
        }
        var (rowInput, colInput) = DataTables.InputsOf(table);
        var (s, a) = (table.Sheet!, table.ArrayArea!.Value);
        var (above, left) = HeadsOf(a);
        var isCircle = false;
        Follow(s, [a], (f, filled) =>
        {
            // What stands in a cell that gets the values is set aside.
            if (f == table || f.Sheet == s && filled.IsSingle && (rowInput == filled.TopLeft || colInput == filled.TopLeft))
            {
                return false;
            }
            isCircle = f.Sheet == s && (filled.Overlaps(above) || filled.Overlaps(left));
            return isCircle ? null : true;
        });
        _circles[table] = (_network, isCircle);
        return isCircle;
    }
}
