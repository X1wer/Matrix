// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Editing;

/// <summary>How a search for a value has ended.</summary>
public enum GoalEnd
{
    /// <summary>It is still going on.</summary>
    None,

    /// <summary>With this value the result is the wanted one.</summary>
    Found,

    /// <summary>The result is the wanted one as it is.</summary>
    Already,

    /// <summary>No value gives exactly that: this is the nearest found.</summary>
    Nearest,

    /// <summary>The result does not depend on that cell at all.</summary>
    NoEffect,

    /// <summary>Whatever was tried, the result was no number.</summary>
    NoNumber,

    /// <summary>It has taken as long as it may: this is the nearest until then.</summary>
    OutOfTime,
}

/// <summary>
/// Looks for the value of one cell with which the formula in another gives what is wanted (Excel's "Goal Seek"). It tries one value after the other without changing the workbook,
/// a try with each <see cref="Next"/>, so that it can be broken off between any two of them; and it ends by itself, after <see cref="MostTries"/> tries or
/// <see cref="MostTime"/> at the latest. First by the slope, as Excel does; when that leads nowhere it looks around, further and further away, for a place where the result passes
/// the goal, and closes in on it by halves. So it also finds what Excel does not, and more exactly: Excel is content with a thousandth.
/// </summary>
public sealed class GoalSearch
{
    public const int MostTries = 600;

    private readonly Workbook _book;
    private readonly IEnumerator<bool> _work;
    private readonly Stopwatch _clock = new();
    private readonly SortedList<double, double> _tried = [];
    private readonly HashSet<double> _jumps = [];
    private readonly long _position;
    private readonly double _start;
    private double _best = double.PositiveInfinity;
    private double _scale;
    private bool _matters;

    /// <summary>The place where the goal is passed has been closed in on as far as it goes.</summary>
    private bool _closed;

    internal GoalSearch(Workbook book, Sheet sheet, CellPos target, double goal, Sheet on, CellPos changing)
    {
        (_book, Sheet, Target, Goal, On, Changing) = (book, sheet, target, goal, on, changing);
        Before = on.Cells.Get(changing.Row, changing.Col)?.Constant ?? CellValue.Empty;
        _start = Before.IsNumber ? Before.Number : 0;
        _position = book.History.Position;
        _work = Work().GetEnumerator();
    }

    /// <summary>Where the result stands.</summary>
    public Sheet Sheet { get; }

    public CellPos Target { get; }

    /// <summary>What it is to be.</summary>
    public double Goal { get; }

    /// <summary>Where the value stands that may change.</summary>
    public Sheet On { get; }

    public CellPos Changing { get; }

    /// <summary>What stood there before.</summary>
    public CellValue Before { get; }

    /// <summary>The value found, or the nearest until now; null as long as nothing has given a number.</summary>
    public double? Value { get; private set; }

    /// <summary>What the formula gives with it.</summary>
    public double Result { get; private set; }

    public GoalEnd End { get; private set; }

    public int Tries { get; private set; }

    /// <summary>However many tries there are, it takes no longer than this and one try.</summary>
    public TimeSpan MostTime { get; init; } = TimeSpan.FromMinutes(1);

    /// <summary>The workbook has been changed since the search began: what was found out until then says nothing about it.</summary>
    public bool IsOutdated => _book.History.Position != _position;

    /// <summary>Makes one try more; false when the search is over.</summary>
    public bool Next()
    {
        if (End != GoalEnd.None)
        {
            return false;
        }
        // Someone may be reading the workbook in the background: for a moment another value stands in it.
        _book.History.BeforeChanging();
        _clock.Start();
        var goesOn = _work.MoveNext();
        _clock.Stop();
        if (!goesOn)
        {
            End = End != GoalEnd.None ? End : !_matters ? GoalEnd.NoEffect : Value is null ? GoalEnd.NoNumber : GoalEnd.Nearest;
        }
        else if (Tries >= MostTries || _clock.Elapsed > MostTime)
        {
            End = Value is null ? GoalEnd.NoNumber : GoalEnd.OutOfTime;
        }
        return End == GoalEnd.None;
    }

    /// <summary>Goes on until the end.</summary>
    public GoalSearch Run()
    {
        while (Next())
        {
            WorkGuard.Tick(4096);
        }
        return this;
    }

    // ---- The search ----

    private double? _last;

    /// <summary>How far the result is from the goal with a value; null when it is no number.</summary>
    private double? Try(double x)
    {
        if (_tried.TryGetValue(x, out var known))
        {
            return _last = known;
        }
        Tries++;
        var v = _book.Calculator.WhatIf((On, Changing.Row, Changing.Col), x, (Sheet, Target.Row, Target.Col), out var matters);
        _matters |= matters;
        // A text of digits counts as its number, an empty result as 0.
        var number = v.IsNumber ? v.Number : v.IsEmpty ? 0 : v.IsText && Formats.InputParser.TryNumber(v.Text, _book.Culture, _book.Date1904, out var n) ? n : double.NaN;
        if (!double.IsFinite(number))
        {
            return _last = null;
        }
        var off = number - Goal;
        _tried[x] = off;
        if (Math.Abs(off) < _best || Math.Abs(off) == _best && Math.Abs(x - _start) < Math.Abs(Value!.Value - _start))
        {
            (_best, Value, Result) = (Math.Abs(off), x, number);
        }
        return _last = off;
    }

    /// <summary>As good as the goal: no other place need be looked for.</summary>
    private bool IsThere => _best <= 1e-10 * _scale;

    /// <summary>Nothing can be nearer: numbers have no more digits.</summary>
    private bool IsExact => _best <= 1e-15 * _scale;

    private IEnumerable<bool> Work()
    {
        var first = Try(_start);
        _scale = Math.Max(Math.Abs(Goal), first is { } f ? Math.Abs(f + Goal) : 0);
        _scale = _scale == 0 ? 1 : _scale;
        yield return true;
        if (!_matters)
        {
            yield break;
        }
        if (first is { } h && Math.Abs(h) <= 1e-12 * _scale)
        {
            End = GoalEnd.Already;
            yield break;
        }
        var step = _start == 0 ? 1 : Math.Abs(_start) * 0.01;
        foreach (var _ in BySlope(step))
        {
            yield return true;
        }
        foreach (var _ in ByHalves())
        {
            yield return true;
        }
        for (var k = 1; k <= 60 && !IsThere; k++)
        {
            // Further and further away, on both sides; and through the sizes numbers usually have.
            var far = step * Math.Pow(1.8, k - 3);
            foreach (var x in new[] { _start + far, _start - far, Math.Pow(10, (k / 3.0) - 7), -Math.Pow(10, (k / 3.0) - 7) }.Where(double.IsFinite))
            {
                if (_tried.ContainsKey(x))
                {
                    continue;
                }
                Try(x);
                yield return true;
                foreach (var _ in ByHalves())
                {
                    yield return true;
                }
                if (IsThere)
                {
                    break;
                }
            }
        }
        if (!IsThere)
        {
            foreach (var _ in ToTheTurn())
            {
                yield return true;
            }
        }
        if (IsThere || _best <= 1e-7 * _scale && !_jumps.Contains(Value!.Value))
        {
            foreach (var _ in Rounded())
            {
                yield return true;
            }
            End = GoalEnd.Found;
            yield break;
        }
        foreach (var _ in Plain())
        {
            yield return true;
        }
    }

    /// <summary>Follows the slope between the last two tries to where it reaches the goal. For whatever is in proportion that is the third try.</summary>
    private IEnumerable<bool> BySlope(double step)
    {
        double? a = _tried.TryGetValue(_start, out var known) ? known : null;
        var (x, y) = (_start, a);
        for (var i = 0; i < 12 && y is null; i++)
        {
            // The formula gives nothing there: the logarithm of 0. Then from the nearest place where it gives something.
            x = _start + ((i % 2 == 0 ? 1 : -1) * step * Math.Pow(2, i / 2));
            y = Try(x);
            yield return true;
        }
        if (y is null)
        {
            yield break;
        }
        var (next, before, off) = (x + step, x, y.Value);
        var idle = 0;
        for (var i = 0; i < 60 && !IsExact && idle < 3; i++)
        {
            var best = _best;
            var now = Try(next);
            yield return true;
            // Once it is there it goes on for as long as it still comes nearer.
            idle = IsThere && _best >= best ? idle + 1 : 0;
            for (var back = 0; back < 10 && now is null; back++)
            {
                next = (next + before) / 2;
                now = Try(next);
                yield return true;
            }
            if (now is null || next == before)
            {
                yield break;
            }
            var slope = (now.Value - off) / (next - before);
            var to = next - (now.Value / slope);
            // Where it is all but level the slope would lead beyond everything.
            var most = 1000 * Math.Max(step, Math.Max(Math.Abs(next), Math.Abs(before)));
            if (!double.IsFinite(to) || slope == 0)
            {
                yield break;
            }
            (before, off, next) = (next, now.Value, Math.Clamp(to, next - most, next + most));
        }
    }

    /// <summary>Between two tries on different sides of the goal it is passed, or jumped over. Halving finds the place in either case.</summary>
    private IEnumerable<bool> ByHalves()
    {
        while (!IsExact && Crossing() is var (low, high) && !(IsThere && _closed))
        {
            var below = Math.Sign(_tried[low]);
            for (var i = 0; i < 200 && !IsExact; i++)
            {
                double middle = (low + high) / 2, from = _tried[low], to = _tried[high];
                // Every other time where the straight line between the two passes the goal: that is much faster where it bends little.
                var guess = low - (from * (high - low) / (to - from));
                middle = i % 2 == 0 && guess > low && guess < high ? guess : middle;
                if (middle <= low || middle >= high)
                {
                    break;
                }
                var y = Try(middle);
                yield return true;
                if (y is null)
                {
                    // Nothing is defined there: from one side and the other no result comes near.
                    break;
                }
                if (y == 0)
                {
                    yield break;
                }
                (low, high) = Math.Sign(y.Value) == below ? (middle, high) : (low, middle);
            }
            if (IsThere)
            {
                _closed = true;
                yield break;
            }
            // As near as numbers can be, and still on both sides: it jumps from one to the other.
            _jumps.Add(low);
            _jumps.Add(high);
        }
    }

    /// <summary>The nearest pair of neighbours among the tries that have the goal between them.</summary>
    private (double Low, double High)? Crossing()
    {
        (double, double)? best = null;
        var nearest = double.PositiveInfinity;
        for (var i = 1; i < _tried.Count; i++)
        {
            var (low, high) = (_tried.GetKeyAtIndex(i - 1), _tried.GetKeyAtIndex(i));
            var away = Math.Min(Math.Abs(low - _start), Math.Abs(high - _start));
            if (away < nearest && Math.Sign(_tried.GetValueAtIndex(i - 1)) * Math.Sign(_tried.GetValueAtIndex(i)) < 0 && !(_jumps.Contains(low) && _jumps.Contains(high)))
            {
                (best, nearest) = ((low, high), away);
            }
        }
        return best;
    }

    /// <summary>A result that comes up to the goal and turns back there, like a square and 0: to the turning point beside the best try.</summary>
    private IEnumerable<bool> ToTheTurn()
    {
        if (Value is not { } best || _jumps.Contains(best))
        {
            yield break;
        }
        var i = _tried.IndexOfKey(best);
        if (i <= 0 || i >= _tried.Count - 1)
        {
            yield break;
        }
        const double Golden = 0.6180339887498949;
        var (low, high) = (_tried.GetKeyAtIndex(i - 1), _tried.GetKeyAtIndex(i + 1));
        double left = high - (Golden * (high - low)), right = low + (Golden * (high - low));
        double? a = Try(left);
        yield return true;
        double? b = Try(right);
        yield return true;
        for (var k = 0; k < 90 && a is not null && b is not null && !IsExact && high - low > 1e-15 * Math.Max(Math.Abs(low), Math.Abs(high)); k++)
        {
            if (Math.Abs(a.Value) < Math.Abs(b.Value))
            {
                (high, right, b) = (right, left, a);
                left = high - (Golden * (high - low));
                a = Try(left);
            }
            else
            {
                (low, left, a) = (left, right, b);
                right = low + (Golden * (high - low));
                b = Try(right);
            }
            yield return true;
        }
    }

    /// <summary>
    /// Where the result jumps, the best try may be the last number before the jump: 14.999999999999998 for INT, which Excel takes for 15. The one with the fewest digits
    /// that comes as near is the answer.
    /// </summary>
    private IEnumerable<bool> Plain()
    {
        if (Value is not { } value || value == _start || Math.Abs(value) > 1e15)
        {
            yield break;
        }
        var best = _best;
        for (var digits = 0; digits <= 10; digits++)
        {
            var unit = Math.Pow(10, digits);
            double below = Math.Floor(value * unit) / unit, above = Math.Ceiling(value * unit) / unit;
            foreach (var x in Math.Abs(below - _start) <= Math.Abs(above - _start) ? new[] { below, above } : [above, below])
            {
                var y = Try(x);
                yield return true;
                if (y is { } off && Math.Abs(off) <= best + (1e-15 * _scale))
                {
                    (Value, Result, _best) = (x, off + Goal, Math.Abs(off));
                    yield break;
                }
            }
        }
    }

    /// <summary>5 is a better answer than 4.99999999999, when it is as good.</summary>
    private IEnumerable<bool> Rounded()
    {
        var (value, off) = (Value!.Value, _best);
        for (var digits = 0; digits <= 10; digits++)
        {
            var round = Math.Abs(value) < 1e15 ? Math.Round(value, digits) : value;
            if (round == value)
            {
                yield break;
            }
            if (Math.Abs(round - value) > 1e-6 * Math.Max(1e-6, Math.Abs(value)))
            {
                continue;
            }
            var y = Try(round);
            yield return true;
            if (y is { } now && Math.Abs(now) <= Math.Max(off, 1e-15 * _scale))
            {
                (Value, Result, _best) = (round, now + Goal, Math.Abs(now));
                yield break;
            }
        }
        // A try that was no better has not changed anything.
    }
}
