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

    /// <summary>Whether it is to end before its time; asked now and then.</summary>
    public Func<bool>? IsOver { get; init; }

    /// <summary>It watches a single formula. What that has to wait for is not its own work, and is not broken off in its place (<see cref="Pause"/>).</summary>
    public bool IsOfFormula { get; init; }

    /// <summary>There is no time left at all.</summary>
    public bool IsUp => _all.Elapsed >= MostTime || IsOver?.Invoke() == true;

    /// <summary>This thread is watched.</summary>
    public static bool IsOn => s_current is not null;

    /// <summary>Another formula is worked out in between: the guard of the one that waits looks away. A macro's does not. Give what comes back to <see cref="Resume"/>.</summary>
    public static WorkGuard? Pause()
    {
        if (s_current is not { IsOfFormula: true } guard)
        {
            return null;
        }
        guard._all.Stop();
        guard._step.Stop();
        s_current = null;
        return guard;
    }

    public static void Resume(WorkGuard? guard)
    {
        if (guard is not null)
        {
            guard._allocated = GC.GetAllocatedBytesForCurrentThread();
            guard._all.Start();
            guard._step.Start();
            s_current = guard;
        }
    }

    /// <summary>Does something on a stack of its own, for work that goes deep, while this thread waits. The guard and the user's wish to end it count there as well.</summary>
    public static void OnOwnStack(Action work, int bytes)
    {
        var guard = s_current;
        var wish = Common.Editing.StopSign.HandOver();
        System.Runtime.ExceptionServices.ExceptionDispatchInfo? wrong = null;
        var isDone = false;
        var thread = new Thread(() =>
        {
            s_current = guard;
            guard?._allocated = GC.GetAllocatedBytesForCurrentThread();
            try
            {
                wish(work);
            }
            catch (Exception e)
            {
                wrong = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e);
            }
            finally
            {
                s_current = null;
                Volatile.Write(ref isDone, true);
            }
        }, bytes) { IsBackground = true };
        thread.Start();
        // Not with Join: on the thread of the window that lets messages in, in the middle of working out the workbook.
        var wait = new SpinWait();
        for (var i = 0; !Volatile.Read(ref isDone); i++)
        {
            if (i < 200)
            {
                wait.SpinOnce(-1);
            }
            else
            {
                Thread.Sleep(1);
            }
        }
        guard?._allocated = GC.GetAllocatedBytesForCurrentThread();
        wrong?.Throw();
    }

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

    /// <summary>Nothing is watched on this thread any more, whatever has happened in between.</summary>
    public static void LeaveAny() => s_current?.Leave();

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
            if (_all.Elapsed > MostTime || IsOver?.Invoke() == true)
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
