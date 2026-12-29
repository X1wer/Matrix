// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
namespace Matrix.Common.Editing;

/// <summary>The user has called off what was being done. Everything is as it was before it began.</summary>
public sealed class CalledOffException() : OperationCanceledException("called off by the user");

/// <summary>
/// Lets the user call off what another thread is doing for them. Whoever works for long asks now and then
/// (<see cref="Look"/>); the exception ends the step, and <see cref="History"/> takes back what it has done so far.
/// </summary>
/// <remarks>
/// It can be called off only until the step is finished (<see cref="Shut"/>): what comes after that, the working out of the results,
/// would have to be done once more to take it back, and half of it must never be seen. Whoever is asked for something in between that
/// must not be broken off in the middle puts a <see cref="Pause"/> around it.
/// </remarks>
public sealed class StopSign
{
    [ThreadStatic]
    private static StopSign? s_current;

    private readonly Lock _lock = new();
    private volatile bool _isAsked;
    private volatile bool _isShut;
    private int _pauses;
    private long _left = long.MaxValue;

    /// <summary>For tests: it is called off when it is looked at for the so many-th time.</summary>
    public long AskedAt { init => _left = value; }

    /// <summary>For tests: how often it has been looked at.</summary>
    public long Looks { get; private set; }

    /// <summary>It is too late to call it off, or it never could be.</summary>
    public bool IsShut => _isShut;

    /// <summary>The user wants it to end.</summary>
    public bool IsAsked => _isAsked;

    /// <summary>For something that cannot be called off.</summary>
    public static StopSign None()
    {
        var sign = new StopSign();
        sign._isShut = true;
        return sign;
    }

    /// <summary>The user calls it off; false when it is too late for that.</summary>
    public bool Ask()
    {
        lock (_lock)
        {
            return _isAsked = _isAsked || !_isShut;
        }
    }

    /// <summary>Does something on this thread that listens to this sign.</summary>
    public T Watch<T>(Func<T> work)
    {
        var before = s_current;
        s_current = this;
        try
        {
            return work();
        }
        catch (Exception e) when (e is not CalledOffException && (IsStop(e) || _isAsked && !_isShut))
        {
            // Sorting wraps whatever its comparisons throw, and whoever reads a file takes any exception for damage.
            throw new CalledOffException();
        }
        finally
        {
            s_current = before;
        }
    }

    /// <summary>Asked by whoever works for long, at places where it can be broken off: ends it when the user wants that.</summary>
    public static void Look()
    {
        if (s_current is not { _pauses: 0 } sign)
        {
            return;
        }
        sign.Looks++;
        if (--sign._left == 0)
        {
            sign.Ask();
        }
        if (sign._isAsked)
        {
            throw new CalledOffException();
        }
    }

    /// <summary>The user could call off what this thread is doing.</summary>
    public static bool CanStop => s_current is { _isShut: false, _pauses: 0 };

    /// <summary>Whether the user wants to call off what this thread is doing. For whoever can stop only at places of his own, while nothing else may be broken off.</summary>
    public static bool IsWanted => s_current is { _isAsked: true };

    /// <summary>From now on it is carried through. When the user has called it off just before, it ends here instead.</summary>
    public static void Shut()
    {
        if (s_current is not { } sign)
        {
            return;
        }
        lock (sign._lock)
        {
            if (!sign._isAsked)
            {
                sign._isShut = true;
                return;
            }
        }
        throw new CalledOffException();
    }

    /// <summary>For another thread that does a part of the work of this one while this one waits: what is done with it there listens to the same sign.</summary>
    public static Action<Action> HandOver()
    {
        var sign = s_current;
        return work =>
        {
            s_current = sign;
            try
            {
                work();
            }
            finally
            {
                s_current = null;
            }
        };
    }

    /// <summary>Until it is disposed of, nothing is broken off on this thread.</summary>
    public static Pause Hold() => new(s_current);

    public static bool IsStop(Exception e) => e is CalledOffException || e is InvalidOperationException { InnerException: CalledOffException };

    public readonly ref struct Pause : IDisposable
    {
        private readonly StopSign? _sign;

        internal Pause(StopSign? sign)
        {
            _sign = sign;
            if (sign is not null)
            {
                sign._pauses++;
            }
        }

        public void Dispose()
        {
            if (_sign is not null)
            {
                _sign._pauses--;
            }
        }
    }
}
