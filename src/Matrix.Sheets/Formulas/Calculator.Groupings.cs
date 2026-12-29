// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using Matrix.Common.Editing;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Formulas;

public sealed partial class Calculator
{
    /// <summary>
    /// The formulas that group a list (GROUPBY, PIVOTBY), those that look through XML with a path (FILTERXML), and those that do something again and again (REDUCE, MAP…): one of them can take
    /// longer than everything else together, with a function somebody has written, or by the ill will of whoever has made the file.
    /// </summary>
    private readonly HashSet<Formula> _groupings = [];

    /// <summary>Runs while one of them is worked out; all of them together have <see cref="MostForTables"/>.</summary>
    private readonly Stopwatch _groupingClock = new();

    /// <summary>Formulas with functions only the newest Excel has.</summary>
    private readonly HashSet<Formula> _newest = [];

    internal bool HasNewestFunctions => _newest.Count > 0;

    internal static bool IsGrouping(CallNode c) => c.Name is "GROUPBY" or "PIVOTBY";

    private static bool IsWatched(CallNode c) => c.Name is "GROUPBY" or "PIVOTBY" or "FILTERXML" or "REDUCE" or "SCAN" or "MAP" or "MAKEARRAY" or "BYROW" or "BYCOL";

    /// <summary>What one of them may hold in memory: on a small computer less than on a large one.</summary>
    private static readonly long s_mostBytes = (long)Math.Clamp(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes * 0.4, 500_000_000, 4_000_000_000);

    /// <summary>
    /// The guard for one of these: it is broken off when the time is up, or when the user calls off what they have asked for (<see cref="CatchUp"/>). Null for all others,
    /// and where somebody watches already: a macro has limits of its own.
    /// </summary>
    private WorkGuard? Watched(Formula f)
    {
        if (_groupings.Count == 0 || WorkGuard.IsOn || !_groupings.Contains(f))
        {
            return null;
        }
        var most = MostForTables;
        if (_isTrying)
        {
            // A "what if" table has its time for all it tries together. Whoever else tries something waits for the answer, or calls it off.
            most = _tableClock is null ? TimeSpan.MaxValue : most == TimeSpan.MaxValue ? most : most - _tableClock.Elapsed;
        }
        else if (f.IsGivenUp && !_isAskedFor)
        {
            // One that was too slow once waits until somebody asks for it: it would take the same time after every number typed.
            most = TimeSpan.Zero;
        }
        else
        {
            most = (MostAtOnce is { } atOnce && atOnce < most ? atOnce : most) - _groupingClock.Elapsed;
        }
        return new WorkGuard
        {
            IsOfFormula = true,
            MostTime = most,
            MostStepTime = TimeSpan.MaxValue,
            MostBytes = s_mostBytes,
            // While a step that was called off is taken back everything is worked out to the end, tables too.
            IsOver = _canEnd || _isTrying && _tableClock is null ? () => StopSign.IsWanted : null,
        };
    }

    /// <summary>The window stands still while they are worked out: after so long they are broken off, and whoever has the window goes on with them on the side (<see cref="GoOn"/>). Null: nobody waits.</summary>
    public TimeSpan? MostAtOnce { get; set; }

    /// <summary>Those that were given up are to be worked out now.</summary>
    private bool _isAskedFor;

    /// <summary>What was broken off since this was asked for the last time: nothing, formulas that still show what they gave before, or one that has nothing to show yet.</summary>
    public Unfinished TakeUnfinished()
    {
        var had = _unfinished;
        _unfinished = Unfinished.Nothing;
        return had;
    }

    private Unfinished _unfinished;

    /// <summary>It was broken off: the results from before stay, and say that they are old. One that never had any must not look as if there were nothing.</summary>
    private void GiveUp(Formula f)
    {
        if (_isTrying)
        {
            _isBroken = true;
            Show(f, ErrorCode.NA);
            return;
        }
        var isNew = f.Results is null && f.Aside is null && (f.Result.IsEmpty || f.IsGivenUp && f.Result is { IsError: true, Error: ErrorCode.NA });
        if (!f.IsGivenUp || _isAskedFor)
        {
            _unfinished = isNew || _unfinished == Unfinished.New ? Unfinished.New : Unfinished.Old;
        }
        f.IsGivenUp = true;
        if (isNew)
        {
            Show(f, ErrorCode.NA);
        }
        Stay(f);
    }

    private bool HasGivenUp => _groupings.Count > 0 && _groupings.Any(f => f.IsGivenUp);

    /// <summary>Goes on with those that were broken off, for as long as everything else may take that is done by itself; until the user calls it off.</summary>
    /// <exception cref="CalledOffException">Those that were not reached are as they were.</exception>
    internal void GoOn()
    {
        var most = MostAtOnce;
        MostAtOnce = null;
        (_canEnd, _isAskedFor) = (true, true);
        try
        {
            TryAgain();
            Recalculate();
        }
        finally
        {
            MostAtOnce = most;
            (_canEnd, _isAskedFor) = (false, false);
        }
        if (StopSign.IsWanted && HasGivenUp)
        {
            throw new CalledOffException();
        }
    }

    /// <summary>They are tried again.</summary>
    private void TryAgain()
    {
        foreach (var f in _groupings.Where(f => f.IsGivenUp))
        {
            MakeDirty(f);
            _changed.Enqueue((f.Sheet!, f.Row, f.Col));
        }
    }

    /// <summary>It keeps results of Excel, and what it reads has changed since.</summary>
    internal static bool IsKeptGrouping(Formula f) => f is { KeepsLast: true, IsBehind: true } && HasGrouping(f);

    internal static bool HasGrouping(Formula f) => f.Tree is { } tree && Rewriter.Any(tree, n => n is CallNode c && IsGrouping(c));

    /// <summary>In a file of this program such a formula says that its results were old when it was saved: its own ones, which are worked out now, or those of Excel, which stay until the user asks for others.</summary>
    private void GroupingsLoaded()
    {
        static bool IsOn(System.Xml.Linq.XAttribute a, string name) => a.Name.LocalName == name && a.Value is "1" or "true";
        foreach (var f in _groupings.Where(f => f.Attributes?.Any(a => IsOn(a, "ca")) == true))
        {
            var signs = f.Attributes!.ToList();
            if (!f.Volatile && f.HasStoredResult && !IsLoneError(f) && signs.FindIndex(a => IsOn(a, "aca")) > signs.FindIndex(a => IsOn(a, "ca")) && Rewriter.Any(f.Tree!, n => n is CallNode c && IsGrouping(c)))
            {
                (f.KeepsLast, f.IsBehind, f.CanCalculate) = (true, true, false);
                continue;
            }
            f.IsGivenUp = true;
        }
        _isAskedFor = true;
        TryAgain();
    }

    private static bool IsLoneError(Formula f) => f.Result.IsError && f.Results is null or { Rows: 1, Cols: 1 };

    /// <summary>
    /// After reading a file: what stands in it as the results of GROUPBY and PIVOTBY is held against what this program makes of the same cells. Microsoft's description leaves
    /// some things open, and no Excel that has these functions could be asked, so the file is: the way that gives what stands there is the way from now on. Where none does, the results
    /// of Excel stay, whatever changes around them, and only Excel works them out anew.
    /// </summary>
    internal void LearnGroupings()
    {
        // One that is to be worked out anyway (it had no room, or stood in a circle) says nothing: looked at now, it would change while it is looked at.
        var asked = _groupings.Where(f => Rewriter.Any(f.Tree!, n => n is CallNode c && IsGrouping(c)) && f is { HasStoredResult: true, Volatile: false, IsGivenUp: false, KeepsLast: false, Dirty: false }).ToList();
        foreach (var f in asked.Where(IsLoneError))
        {
            // Nothing to be learnt from, and nothing to be kept: there was no room for it, or its Excel does not know the function.
            MakeDirty(f);
            _changed.Enqueue((f.Sheet!, f.Row, f.Col));
        }
        asked.RemoveAll(IsLoneError);
        if (asked.Count == 0)
        {
            return;
        }
        var clock = Stopwatch.StartNew();
        var usual = book.GroupingWay;
        (GroupingWay Way, List<Formula> Wrong, bool IsSure) best = (usual, asked, false);
        foreach (var hungarian in new[] { usual.Hungarian, !usual.Hungarian })
        {
            foreach (var shows in new[] { usual.ShowsLevels, !usual.ShowsLevels })
            {
                foreach (var subtotals in new[] { usual.HasSubtotals, !usual.HasSubtotals })
                {
                    book.GroupingWay = new GroupingWay(hungarian, shows, subtotals);
                    var wrong = new List<Formula>();
                    foreach (var f in asked)
                    {
                        if (GivesAllTheSame(f, TimeSpan.FromMilliseconds(LongestTrial) - clock.Elapsed) is not { } same)
                        {
                            // It takes too long to find out: nothing speaks against this program.
                            book.GroupingWay = best.IsSure ? best.Way : usual;
                            Keep(best.IsSure ? best.Wrong : []);
                            return;
                        }
                        if (!same)
                        {
                            wrong.Add(f);
                        }
                    }
                    if (!best.IsSure || wrong.Count < best.Wrong.Count)
                    {
                        best = (book.GroupingWay, wrong, true);
                    }
                    if (wrong.Count == 0)
                    {
                        return;
                    }
                }
            }
        }
        book.GroupingWay = best.Way;
        Keep(best.Wrong);

        static void Keep(List<Formula> formulas) => formulas.ForEach(f => (f.KeepsLast, f.CanCalculate) = (true, false));
    }

    /// <summary>One whose results would lie in its own list has a zero in the file, whatever it would give: nothing can be learnt from that.</summary>
    private bool ReadsItself(Formula f, ArrayVal own)
    {
        // By now it may have been worked out already, as the circle it is.
        if (f.Results is not null || !(f.Result.IsNumber && f.Result.Number == 0 || f.Result is { IsError: true, Error: ErrorCode.Circular }))
        {
            return false;
        }
        var reads = false;
        Follow(f.Sheet!, [new Area(f.Row, f.Col, Math.Min(f.Row + own.Rows, A1.MaxRows) - 1, Math.Min(f.Col + own.Cols, A1.MaxCols) - 1)], (g, _) =>
        {
            reads |= g == f;
            return reads ? null : true;
        });
        return reads;
    }

    /// <summary>Whether a formula gives in all its cells what stands in them; null when there was no time to find out.</summary>
    private bool? GivesAllTheSame(Formula f, TimeSpan most)
    {
        if (most <= TimeSpan.Zero)
        {
            return null;
        }
        var guard = WorkGuard.IsOn ? null : new WorkGuard { IsOfFormula = true, MostTime = most, MostStepTime = TimeSpan.MaxValue, MostBytes = 4_000_000_000 };
        guard?.Enter();
        try
        {
            var e = new Eval(book, f.Sheet!, f.Row, f.Col);
            var own = e.Run(f.Tree!, f.Kind != FormulaKind.Normal) is var v && f.Kind == FormulaKind.Normal ? new ArrayVal(1, 1, [e.One(v)]) : e.ToArray(v);
            var there = f.Results ?? new ArrayVal(1, 1, [f.Result]);
            if (e.Unsupported || own.Rows != there.Rows || own.Cols != there.Cols)
            {
                return !e.Unsupported && ReadsItself(f, own);
            }
            for (var i = 0; i < own.Data.Length; i++)
            {
                WorkGuard.Tick();
                if (!IsAlike(own.Data[i], there.Data[i]))
                {
                    return ReadsItself(f, own);
                }
            }
            return true;
        }
        catch (Exception x) when (guard is not null && WorkGuard.IsStop(x))
        {
            return null;
        }
        catch (Exception x) when (x is InsufficientExecutionStackException or FormulaLimitException)
        {
            return false;
        }
        finally
        {
            guard?.Leave();
        }

        static CellValue Shown(CellValue x) => x.IsEmpty ? 0.0 : x;
        static bool IsAlike(CellValue a, CellValue b) => (Shown(a), Shown(b)) is var (x, y) && (x == y || Files.XlsxWriter.SameValue(x, y) || x.IsNumber && y.IsNumber && Math.Abs(x.Number - y.Number) <= 1e-9 * Math.Max(1, Math.Abs(y.Number)));
    }
}

/// <summary>What is left of formulas that were broken off because they take long.</summary>
public enum Unfinished
{
    Nothing,

    /// <summary>They still show what they gave before.</summary>
    Old,

    /// <summary>At least one has never been worked out.</summary>
    New,
}
