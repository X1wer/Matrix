// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using Matrix.Common.Editing;
using Matrix.Sheets.Formulas;

namespace Matrix.Sheets.Model;

/// <summary>
/// The formulas of colouring and input rules are worked out while the sheet is drawn, cell by cell, where nobody could call them off: one that takes long (somebody else's workbook may ask for a
/// thousand million steps) would stop the window for good. What takes too long without leaving enough time for the rest is given up, with all its cells, until the user asks for everything to
/// be worked out anew. What people really write stays far below that, also when they leaf through a long list.
/// </summary>
public sealed class RuleTimes
{
    /// <summary>Seconds for one cell; for all cells of a rule in one go; and for all rules in one go. Every rule that has been given up halves the first two for the others: a file may bring thousands.</summary>
    private const double MostOnce = 2, MostInOneGo = 5, MostOfAll = 8, Least = 0.05;

    /// <summary>A pause makes up for so many times of its length.</summary>
    private const double Pause = 4;

    /// <summary>After so many, what is new is not even begun.</summary>
    private const int Many = 20;

    /// <summary>The memory a guard remembers from its start is only true for a while.</summary>
    private static readonly long GuardLasts = Stopwatch.Frequency;

    private sealed class Cost
    {
        public double Busy;
        public long End;
        public bool IsSlow;

        public void Begin(long now) => Busy = Math.Max(0, Busy - (Seconds(now - End) * Pause));

        public void Finish(long begin, long now) => (Busy, End) = (Busy + Seconds(now - begin), now);
    }

    private readonly Dictionary<string, Cost> _costs = new(StringComparer.Ordinal);
    private WorkGuard? _guard;
    private long _guardSince;
    private int _slow;
    private readonly Cost _all = new();

    /// <summary>Another one whenever a rule is given up, or all get another chance: what was worked out before counts no more.</summary>
    public int Version { get; private set; }

    /// <summary>A rule has just been given up. This may be told in the middle of drawing.</summary>
    public event Action? GivenUp;

    public bool HasSlow => _slow > 0;

    /// <summary>One of these formulas takes too long, so its rule counts as if it were not there.</summary>
    public bool IsSlow(IReadOnlyList<string> formulas)
    {
        if (_slow == 0)
        {
            return false;
        }
        foreach (var f in formulas)
        {
            if (_costs.TryGetValue(f, out var cost) && cost.IsSlow)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// The sheet is drawn once more, or the next page of a print: the user gets a word in between. Half of what was needed until now is forgotten, so what is much only because there is so much of
    /// it is not held against anybody, but what takes seconds every time soon is.
    /// </summary>
    public void Rest()
    {
        _all.Busy /= 2;
        foreach (var c in _costs.Values)
        {
            c.Busy /= 2;
        }
    }

    /// <summary>All rules are tried again.</summary>
    public void Forgive()
    {
        if (_slow > 0)
        {
            _costs.Clear();
            _slow = 0;
            Version++;
        }
    }

    /// <summary>Works a formula out for one cell; false when it has been given up.</summary>
    internal bool TryRun<T>(string formula, Func<T> work, out T? result)
    {
        result = default;
        if (_costs.TryGetValue(formula, out var cost) && cost.IsSlow)
        {
            return false;
        }
        if (WorkGuard.IsOn || StopSign.CanStop)
        {
            // Somebody else keeps an eye on it, or the user can call it off.
            result = work();
            return true;
        }
        if (cost is null)
        {
            if (_slow >= Many)
            {
                return false;
            }
            if (_costs.Count > 10_000)
            {
                Tidy();
            }
            _costs[formula] = cost = new Cost();
        }
        var begin = Stopwatch.GetTimestamp();
        cost.Begin(begin);
        _all.Begin(begin);
        if (_guard is null || begin - _guardSince > GuardLasts)
        {
            (_guard, _guardSince) = (new WorkGuard { IsOfFormula = true, MostTime = TimeSpan.MaxValue, MostStepTime = TimeSpan.FromSeconds(Share(MostOnce)) }, begin);
        }
        var isDone = false;
        _guard.Enter();
        try
        {
            result = work();
            isDone = true;
        }
        catch (Exception e) when (WorkGuard.IsStop(e))
        {
            _guard = null;
        }
        finally
        {
            // What the formula itself has asked of others may have changed which guard is on watch, but never leaves one behind.
            WorkGuard.LeaveAny();
            var end = Stopwatch.GetTimestamp();
            cost.Finish(begin, end);
            _all.Finish(begin, end);
        }
        if (!isDone || cost.Busy > Share(MostInOneGo))
        {
            GiveUp(cost);
        }
        else if (_all.Busy > MostOfAll)
        {
            // Together they are too much, though none is by itself: the one that takes the most goes.
            GiveUp(_costs.Values.Where(c => !c.IsSlow).MaxBy(c => c.Busy)!);
        }
        return isDone;
    }

    private void GiveUp(Cost cost)
    {
        _all.Busy = Math.Max(0, _all.Busy - cost.Busy);
        (cost.IsSlow, _guard) = (true, null);
        _slow++;
        Version++;
        GivenUp?.Invoke();
    }

    private double Share(double most) => Math.Max(Least, most / Math.Pow(2, Math.Min(_slow, 30)));

    /// <summary>Formulas that are long gone from the sheets.</summary>
    private void Tidy()
    {
        foreach (var f in _costs.Where(c => !c.Value.IsSlow).Select(c => c.Key).ToList())
        {
            _costs.Remove(f);
        }
    }

    private static double Seconds(long ticks) => (double)ticks / Stopwatch.Frequency;
}
