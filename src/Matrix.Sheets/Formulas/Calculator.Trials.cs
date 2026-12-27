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

    /// <summary>
    /// What one cell would show if another one held something else. Only what lies between the two is worked out, and afterwards everything is as it was, to the last digit:
    /// results a file has brought along included. To be asked where the workbook is changed (nobody else may be reading it), and only between steps.
    /// </summary>
    /// <param name="at">The cell that gets another value: no formula, and no part of the result of one.</param>
    /// <param name="value">What it holds meanwhile.</param>
    /// <param name="target">The cell that is asked for.</param>
    /// <param name="matters">Whether the one depends on the other at all.</param>
    internal CellValue WhatIf((Sheet Sheet, int Row, int Col) at, CellValue value, (Sheet Sheet, int Row, int Col) target, out bool matters)
    {
        using var pause = StopSign.Hold();
        if (_rebuild || _dirty.Count > 0)
        {
            Recalculate();
        }
        var (s, row, col) = at;
        var asked = target.Sheet.Cells.Get(target.Row, target.Col)?.Formula ?? target.Sheet.Spills.GetValueOrDefault(Sheet.Key(target.Row, target.Col));
        var changed = book.Sheets.ConvertAll(x => (Sheet: x, x.Changed));
        var old = s.Cells.Get(row, col);
        var before = new List<(Formula Formula, CellValue Result, bool CanCalculate)>();
        var plain = true;
        matters = false;
        Put(new Cell(value, null, old?.Style ?? s.StyleAt(row, col)));
        try
        {
            foreach (var f in _volatile)
            {
                MakeDirty(f);
            }
            Spread();
            foreach (var f in _dirty)
            {
                before.Add((f, f.Result, f.CanCalculate));
                plain &= f.Kind is FormulaKind.Normal;
            }
            matters = asked is { Dirty: true };
            if (!plain)
            {
                // Results that spread over cells can move others about: then all of it is worked out.
                Rounds();
            }
            else if (asked is { Dirty: true })
            {
                _pass++;
                Work(asked);
            }
            return ValueAt(target.Sheet, target.Row, target.Col);
        }
        finally
        {
            Clean();
            Put(old);
            if (!plain)
            {
                foreach (var (f, _, _) in before)
                {
                    MakeDirty(f);
                }
                Rounds();
                Clean();
            }
            foreach (var (f, result, can) in before)
            {
                f.Result = result;
                f.CanCalculate = can;
            }
            foreach (var (sheet, was) in changed)
            {
                sheet.Changed = was;
            }
        }

        void Put(Cell? cell)
        {
            s.Cells.Set(row, col, cell);
            s.ForgetExtent();
            _known.Clear();
            _changed.Enqueue((s, row, col));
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
}
