// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Common.Editing;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Editing;

/// <summary>Cells that have got another content by one edit.</summary>
public sealed record ToldCells(Sheet Sheet, IReadOnlyList<Area> Areas)
{
    /// <summary>The number of the last step there was when it was told: all of one edit has the same one.</summary>
    public long Step { get; init; }
}

/// <summary>
/// Which cells the edits of the user have changed, for macros that start because of that. What counts, and which cells are named, was measured in Excel: clearing counts even where there was
/// nothing, and so does typing the same once more; sorting, merging, subtotals, notes and looks do not. Undoing does not either: it would only be done again. Nor does what is done inside of
/// a group of steps (a recording, a macro, several sheets at once).
/// </summary>
public sealed partial class Editor
{
    /// <summary>More than these are told at once.</summary>
    internal const int MostTold = 1000;

    private const int MostLookedAt = 200_000;

    private enum Telling
    {
        /// <summary>The edit says itself which cells it was about.</summary>
        Itself,

        /// <summary>All the cells of its place.</summary>
        Place,

        /// <summary>Those that have something else in them now.</summary>
        Written,

        /// <summary>The same, one after the other.</summary>
        Each,

        /// <summary>The whole pivot table, as it is afterwards.</summary>
        Pivot,

        /// <summary>It does not count.</summary>
        Not,
    }

    private static Telling HowTold(string step) => step switch
    {
        "undo.type" or "undo.clear" or "undo.clearFormats" or "undo.fill" or "undo.move" or "undo.spelling" => Telling.Itself,
        "undo.choose" or "undo.paste" or "undo.repeats" or "undo.insertRows" or "undo.insertCols" or "undo.insertCells" or "undo.deleteRows" or "undo.deleteCols" or "undo.deleteCells" => Telling.Place,
        "undo.goal" or "undo.flash" or "undo.numbers" or "undo.tick" or "undo.form" or "undo.newRecord" or "undo.record" or "undo.deleteRecord" or "undo.query" or "undo.import" or "undo.tableTotals" or "undo.tableSize" or "undo.addLink" => Telling.Written,
        "undo.replace" => Telling.Each,
        "undo.pivot" or "undo.pivotChange" or "undo.pivotChoose" or "undo.pivotField" or "undo.pivotFieldChange" or "undo.pivotFieldRemove" or "undo.pivotFold" or "undo.pivotUnfold" or "undo.pivotGroup" or "undo.pivotGroupChange" or "undo.pivotGroupName" or "undo.pivotUngroup" or "undo.pivotRefresh" => Telling.Pivot,
        _ => Telling.Not,
    };

    private readonly List<ToldCells> _told = [];
    private readonly List<ToldCells> _toBeTold = [];
    private long _lastTold;

    /// <summary>
    /// Somebody wants to know which cells are changed; called as soon as there is something to <see cref="TakeTold"/>, on the thread the edit is done on. Null, as at the beginning, when
    /// nobody does: then nothing is looked up either.
    /// </summary>
    public Action? WhenTold
    {
        get;
        set
        {
            if (value is null != field is null)
            {
                if (value is null)
                {
                    Book.History.Finished -= TellStep;
                }
                else
                {
                    Book.History.Finished += TellStep;
                }
                _told.Clear();
                _toBeTold.Clear();
            }
            field = value;
        }
    }

    /// <summary>There is something to <see cref="TakeTold"/>.</summary>
    public bool HasTold => _told.Count > 0;

    /// <summary>What has been changed since it was asked for last, in the order it was done.</summary>
    public IReadOnlyList<ToldCells> TakeTold()
    {
        ToldCells[] all = [.. _told];
        _told.Clear();
        return all;
    }

    /// <summary>An edit that knows best itself which cells it was about says so while it is being done. When it is taken back, nothing has been said.</summary>
    private void Tell(Sheet sheet, IReadOnlyList<Area> areas)
    {
        if (WhenTold is null || Book.History.IsGrouped || areas.Count == 0)
        {
            return;
        }
        _toBeTold.Add(new ToldCells(sheet, [.. areas]));
        if (!Book.History.IsRunning)
        {
            TellNow();
        }
    }

    private void TellNow()
    {
        if (_toBeTold.Count > 0)
        {
            _told.AddRange(_toBeTold.Select(t => t with { Step = Book.History.LastNumber }));
            _toBeTold.Clear();
            WhenTold?.Invoke();
        }
    }

    private void TellStep(Step step, bool isDone)
    {
        if (!isDone || Book.History.IsGrouped)
        {
            _toBeTold.Clear();
            return;
        }
        // Columns are made wider as a part of the step before: it has been told already.
        if (step.Number > _lastTold)
        {
            _lastTold = step.Number;
            var how = HowTold(step.Name);
            if (how == Telling.Itself || how is Telling.Written or Telling.Each && _toBeTold.Count > 0)
            {
                TellNow();
                return;
            }
            _toBeTold.Clear();
            if (how != Telling.Not && step.Changes.Count > 0)
            {
                _toBeTold.AddRange(CellsOf(step, how));
            }
        }
        TellNow();
    }

    private static IEnumerable<ToldCells> CellsOf(Step step, Telling how)
    {
        switch (how)
        {
            case Telling.Place when step.Before is Place at:
                return [new ToldCells(at.Sheet, [at.Area])];
            case Telling.Pivot when step.Before is Place at && at.Sheet.Pivots.All.FirstOrDefault(p => p.Full.Overlaps(at.Area)) is { } pivot:
                return [new ToldCells(at.Sheet, [pivot.Full])];
            case Telling.Written:
                return Workbook.WrittenBy(step).Where(w => w.Cells.Count > 0).Select(w => new ToldCells(w.Sheet, Covering(w.Cells)));
            case Telling.Each:
                return Workbook.WrittenBy(step).Where(w => w.Cells.Count > 0).SelectMany(w => w.Cells.Count > MostTold ? [new ToldCells(w.Sheet, Covering(w.Cells))] : w.Cells.Order().Select(c => new ToldCells(w.Sheet, [Area.Of(c.Row, c.Col)])));
            default:
                return [];
        }
    }

    /// <summary>The areas these cells make up; one around all of them when they are too many, or lie too scattered.</summary>
    internal static IReadOnlyList<Area> Covering(IReadOnlyCollection<(int Row, int Col)> cells)
    {
        var whole = new Area(cells.Min(c => c.Row), cells.Min(c => c.Col), cells.Max(c => c.Row), cells.Max(c => c.Col));
        if (whole.Count == cells.Count || cells.Count > MostLookedAt)
        {
            return [whole];
        }
        var done = new List<Area>();
        // Runs in a column, and those beside each other that begin and end alike.
        var open = new Dictionary<(int Row1, int Row2), int>();
        var last = -2;
        foreach (var column in cells.GroupBy(c => c.Col).OrderBy(g => g.Key))
        {
            if (column.Key != last + 1)
            {
                open.Clear();
            }
            last = column.Key;
            var next = new Dictionary<(int Row1, int Row2), int>();
            foreach (var run in Runs(column.Select(c => c.Row).Order()))
            {
                if (open.TryGetValue(run, out var at))
                {
                    done[at] = done[at] with { Col2 = column.Key };
                }
                else
                {
                    at = done.Count;
                    done.Add(new Area(run.Row1, column.Key, run.Row2, column.Key));
                }
                next[run] = at;
            }
            open = next;
            if (done.Count > MostTold)
            {
                return [whole];
            }
        }
        return [.. done.OrderBy(a => a.Row1).ThenBy(a => a.Col1)];
    }

    private static IEnumerable<(int Row1, int Row2)> Runs(IEnumerable<int> rows)
    {
        var (first, last) = (-1, -2);
        foreach (var r in rows)
        {
            if (r != last + 1)
            {
                if (first >= 0)
                {
                    yield return (first, last);
                }
                first = r;
            }
            last = r;
        }
        if (first >= 0)
        {
            yield return (first, last);
        }
    }
}
