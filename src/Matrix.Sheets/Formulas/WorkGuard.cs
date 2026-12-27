// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;

namespace Matrix.Sheets.Formulas;

/// <summary>What ran out.</summary>
public enum WorkLimit { Time, StepTime, Memory }

/// <summary>Work of someone else's making has taken too much and was broken off.</summary>
public sealed class WorkStoppedException(WorkLimit limit) : Exception("the work took too much: " + limit)
{
    public WorkLimit Limit { get; } = limit;
}

/// <summary>
/// Keeps an eye on what a macro has worked out: whoever wrote it may ask for a thousand million sums, or for texts that fill
/// the memory. The formulas tell how much they do (<see cref="Tick"/>), and the guard breaks them off when it becomes too
/// much. It watches one thread, and only between <see cref="Enter"/> and <see cref="Leave"/>.
/// </summary>
internal sealed class WorkGuard(WorkGuard? before = null)
{
    /// <summary>After so much work the clock is looked at: a fraction of a thousandth of a second.</summary>
    private const int Often = 4096;

    /// <summary>So many new bytes, and it is counted how much is really held.</summary>
    private const long Much = 64_000_000;

    [ThreadStatic]
    private static WorkGuard? s_current;

    /// <summary>From one turn to the next the memory is counted from the first one on.</summary>
    private readonly long _bytesAtStart = before?._bytesAtStart ?? GC.GetTotalMemory(false);
    private readonly Stopwatch _all = new();
    private readonly Stopwatch _step = new();
    private int _ticks;
    private long _allocated;

    /// <summary>For everything together, as long as the guard is on watch.</summary>
    public TimeSpan MostTime { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>For one step: as long as it lasts, the program does not answer.</summary>
    public TimeSpan MostStepTime { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>What may be held more than at the start.</summary>
    public long MostBytes { get; init; } = 1_000_000_000;

    /// <summary>Why it was broken off; from then on nothing goes through any more.</summary>
    public WorkLimit? Over { get; private set; }

    public TimeSpan Elapsed => _all.Elapsed;

    /// <summary>From now on the formulas on this thread are watched.</summary>
    public void Enter()
    {
        if (s_current is not null)
        {
            throw new InvalidOperationException("There is a guard already.");
        }
        s_current = this;
        _allocated = GC.GetAllocatedBytesForCurrentThread();
        _step.Restart();
        _all.Start();
    }

    public void Leave()
    {
        _all.Stop();
        s_current = null;
    }

    /// <summary>The next step has begun: it has its own time.</summary>
    public void NextStep()
    {
        _step.Restart();
        Tick(64);
    }

    /// <summary>So much work is done, in units of about a sum or a comparison. It is also where the user can call off what takes long.</summary>
    public static void Tick(int work = 1)
    {
        Common.Editing.StopSign.Look();
        if (s_current is { } guard && (guard._ticks += Math.Clamp(work, 0, Often)) >= Often)
        {
            guard.Look();
        }
    }

    /// <summary>So much memory is about to be taken in one piece.</summary>
    public static void Need(long bytes)
    {
        if (s_current is { } guard && bytes > 1_000_000)
        {
            guard.Look(bytes);
        }
    }

    private void Look(long bytes = 0)
    {
        _ticks = 0;
        if (Over is null)
        {
            if (_all.Elapsed > MostTime)
            {
                Over = WorkLimit.Time;
            }
            else if (_step.Elapsed > MostStepTime)
            {
                Over = WorkLimit.StepTime;
            }
            else if (bytes > 0 || GC.GetAllocatedBytesForCurrentThread() - _allocated > Much)
            {
                _allocated = GC.GetAllocatedBytesForCurrentThread();
                if (GC.GetTotalMemory(false) - _bytesAtStart + bytes > MostBytes && GC.GetTotalMemory(true) - _bytesAtStart + bytes > MostBytes)
                {
                    Over = WorkLimit.Memory;
                }
            }
        }
        if (Over is { } limit)
        {
            throw new WorkStoppedException(limit);
        }
    }

    /// <summary>Sorting wraps whatever its comparisons throw.</summary>
    public static bool IsStop(Exception e) => e is WorkStoppedException || e is InvalidOperationException { InnerException: WorkStoppedException };
}
