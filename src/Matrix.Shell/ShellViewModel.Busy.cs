// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Windows.Input;
using System.Windows.Threading;
using Matrix.Common.Editing;

namespace Matrix.Shell;

/// <summary>
/// What takes long. The window goes on meanwhile: it says what is being done and for how long, and offers a way to call it off
/// where that is safe. It takes no other input, so nothing can be begun, saved or closed in the middle of something.
/// </summary>
public sealed partial class ShellViewModel
{
    /// <summary>So long nothing is said (in milliseconds): most things are done by then, and a notice that only flashes up disturbs.</summary>
    public static int Patience { get; set; } = 400;

    /// <summary>The same for what somebody has typed: whoever goes on typing at once must not lose a letter to a notice.</summary>
    public static int TypingPatience { get; set; } = 1000;

    [ThreadStatic]
    private static bool s_isAside;

    /// <summary>This is the thread that is changing a document while its window goes on: nothing of the window may be touched here (<see cref="OnScreen"/>).</summary>
    public static bool IsAside => s_isAside;

    /// <summary>The document is in the hands of another thread. Until it is back, nobody here may look at it: they would see half of a change.</summary>
    public bool IsAway => _away is not null;

    private sealed record AwayWork(Task All, StopSign Sign);

    private AwayWork? _away;
    private readonly ConcurrentQueue<Action> _later = new();
    private volatile bool _stateIsNew;
    private string? _busy;
    private readonly Stopwatch _busyClock = new();
    private readonly DispatcherTimer _busyTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };

    /// <summary>What the program is busy with; the window takes no input meanwhile.</summary>
    public string? Busy
    {
        get => _busy;
        private set
        {
            var before = _busy;
            if (!Set(ref _busy, value))
            {
                return;
            }
            if (value is null)
            {
                _busyTimer.Stop();
                BusyTime = null;
            }
            else if (before is null)
            {
                _busyClock.Restart();
                _busyTimer.Start();
                BusySince = Environment.TickCount;
            }
            if (before is null || value is null)
            {
                Raise(nameof(IsBusy));
            }
        }
    }

    public bool IsBusy => _busy is not null;

    /// <summary>When the user was told so, on the clock Windows puts on the keys.</summary>
    internal int BusySince { get; private set; }

    /// <summary>How long it has been going on: a number that grows shows that the program is at work.</summary>
    public string? BusyTime { get; private set => Set(ref field, value); }

    private void TellTime() => BusyTime = _busyClock.Elapsed.TotalSeconds is >= 3 and var s ? Loc.F("Busy_Time", (int)s) : null;

    private bool _stop;

    /// <summary>Set while what the program is busy with can be stopped.</summary>
    public ICommand? StopCommand
    {
        get;
        private set
        {
            if (Set(ref field, value is null ? null : new RelayCommand(() =>
            {
                Stopped?.Invoke();
                value.Execute(null);
            })))
            {
                Raise(nameof(CanStop));
            }
        }
    }

    /// <summary>The user has called off what is going on.</summary>
    internal Action? Stopped { get; set; }

    public bool CanStop => StopCommand is not null;

    /// <summary>What the button for that says: "Cancel" when everything will be as before, "Stop" for what is going on by itself.</summary>
    public string StopText { get; private set => Set(ref field, value); } = "";

    /// <summary>The button takes no keyboard while everything else is shut: the key that does the same is written on it.</summary>
    private static string WithKey(string text) => Loc.Get(text) + " (Esc)";

    /// <summary>Runs something lengthy in the background while the window is blocked, so the document cannot change under it.</summary>
    public async Task<T> WhileBusyAsync<T>(string text, Func<T> work)
    {
        Busy = text;
        try
        {
            return await Task.Run(work);
        }
        finally
        {
            Busy = null;
        }
    }

    /// <summary>The same for something that can take very long: with a button to stop it, which ends it with an <see cref="OperationCanceledException"/>.</summary>
    private async Task<T> WhileBusyAsync<T>(string text, bool canStop, Func<CancellationToken, T> work)
    {
        using var stop = new CancellationTokenSource();
        StopText = WithKey("Common_Stop");
        StopCommand = canStop ? new RelayCommand(stop.Cancel) : null;
        try
        {
            return await WhileBusyAsync(text, () => work(stop.Token));
        }
        finally
        {
            StopCommand = null;
        }
    }

    /// <summary>
    /// The same for something that can be called off as long as its sign is not shut, and that has several things to tell on its way. It ends with a
    /// <see cref="CalledOffException"/> then.
    /// </summary>
    /// <param name="text">What it is doing, asked for again and again.</param>
    /// <param name="work">It is done on another thread, and only reads what others may read as well.</param>
    /// <param name="abandon">Nobody needs what it makes any more once it has been called off: it is not waited for.</param>
    private async Task<T> WhileBusyAsync<T>(Func<string> text, Func<T> work, bool abandon = false)
    {
        var sign = new StopSign();
        var off = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var show = Show(sign, () => sign.IsAsked ? Loc.Get("Busy_Stopping") : text(), off.SetResult);
        try
        {
            var all = Task.Run(() => sign.Watch(work));
            if (abandon && await Task.WhenAny(all, off.Task) != all)
            {
                // It ends at the next place where it asks; whatever comes of it is dropped.
                _ = all.ContinueWith(t => _ = t.Exception, TaskScheduler.Default);
                throw new CalledOffException();
            }
            return await all;
        }
        finally
        {
            Busy = null;
        }
    }

    /// <summary>Tells what is being done, and offers to call it off for as long as that can be; until it is disposed of.</summary>
    private Shown Show(StopSign sign, Func<string> text, Action? asked = null, Func<bool>? isDone = null)
    {
        var isOver = false;
        void Tell()
        {
            if (isOver)
            {
                // It has ended because of what the user has just pressed: the notice is gone, and must not come back.
                return;
            }
            if (sign.IsShut || sign.IsAsked || isDone?.Invoke() == true)
            {
                StopCommand = null;
            }
            Busy = text();
        }
        // What was said last would show through behind this.
        Toast = null;
        StopText = WithKey("Common_Cancel");
        StopCommand = sign.IsShut ? null : new RelayCommand(() =>
        {
            if (sign.Ask())
            {
                asked?.Invoke();
            }
            else if (IsAway)
            {
                // It was finished while the finger was on its way.
                _later.Enqueue(() => ShowToast(Loc.Get("Busy_TooLate")));
            }
            Tell();
        });
        var timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(100) };
        timer.Tick += (_, _) => Tell();
        Tell();
        timer.Start();
        return new Shown(() =>
        {
            isOver = true;
            timer.Stop();
            StopCommand = null;
        });
    }

    private sealed class Shown(Action end) : IDisposable
    {
        public void Dispose() => end();
    }

    // ---- Changing the document on another thread ----

    /// <summary>
    /// Changes the document on another thread, and comes back when that is done, as if it had been done here. For a moment the window just waits;
    /// when it takes longer it goes on (it can be moved, it is drawn, other windows can be used), says what is being done, and offers to call it off.
    /// The document belongs to the other thread alone until then.
    /// </summary>
    /// <param name="work">What is done there. It must not touch anything of the window; for what it has to say or show there is <see cref="OnScreen"/>.</param>
    /// <param name="text">What it is doing, asked for again and again on this thread: with whether it has been called off, and whether that is no longer possible.</param>
    /// <param name="canStop">It can be called off until its step is finished (<see cref="History"/> takes back what it has done).</param>
    /// <param name="patience">How long the window waits without a word; null for <see cref="Patience"/>.</param>
    /// <param name="back">Called when the document is back, before anything else is shown.</param>
    /// <exception cref="CalledOffException">The user has called it off, and everything is as it was.</exception>
    public T Aside<T>(Func<T> work, Func<StopSign, string> text, bool canStop, int? patience = null, Action? back = null)
    {
        if (IsAway || IsAside)
        {
            throw new InvalidOperationException("The document is being changed already.");
        }
        // What the window has still to draw or to read (a panel that has just opened) comes first: afterwards it could not ask the document.
        Settle();
        if (IsAway)
        {
            throw new InvalidOperationException("The document is being changed already.");
        }
        var sign = canStop ? new StopSign() : StopSign.None();
        var all = Begin(() => sign.Watch(work));
        _away = new AwayWork(all, sign);
        RelayCommand.Hold();
        var cursor = Mouse.OverrideCursor;
        try
        {
            if (Task.WaitAny([all], Left(patience ?? Patience)) < 0)
            {
                Mouse.OverrideCursor = Cursors.AppStarting;
                // Whatever still holds the mouse would keep it from the button that calls it off.
                Mouse.Capture(null);
                try
                {
                    // When another window has begun something meanwhile, this one has to wait until that is through as well.
                    using (Show(sign, () => all.IsCompleted ? Loc.Get("Busy_Other") : text(sign), isDone: () => all.IsCompleted))
                    {
                        GoOnUntil(all);
                    }
                }
                finally
                {
                    Busy = null;
                }
            }
            return all.GetAwaiter().GetResult();
        }
        finally
        {
            Mouse.OverrideCursor = cursor;
            IsBack(back);
        }
    }

    /// <summary>The document is here again: what has been put off meanwhile is made up for.</summary>
    private void IsBack(Action? first)
    {
        _away = null;
        RelayCommand.LetGo();
        if (first is not null)
        {
            Try(first);
        }
        if (_stateIsNew)
        {
            _stateIsNew = false;
            Try(StateChanged);
        }
        while (_later.TryDequeue(out var one))
        {
            Try(one);
        }

        // What goes wrong in one of them must neither keep back the others until some later step, nor hide what has become of this one.
        static void Try(Action act)
        {
            try
            {
                act();
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                ShellHost.ReportUnexpected(e);
            }
        }
    }

    /// <summary>A thread of its own: it may go on for long, and formulas inside each other need the room of a whole stack.</summary>
    private static Task<T> Begin<T>(Func<T> work) => Task.Factory.StartNew(() =>
    {
        s_isAside = true;
        try
        {
            return work();
        }
        finally
        {
            s_isAside = false;
            // Measuring a text makes one, with a hidden window that nobody would ever close.
            Dispatcher.FromThread(Thread.CurrentThread)?.InvokeShutdown();
        }
    }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    /// <summary>When the window began to wait; null once it has heard the user again.</summary>
    private long? _waits;

    /// <summary>How long it may still wait without a word. Several things one after the other (a panel asks three questions) have the time for one together.</summary>
    private int Left(int patience)
    {
        var now = Environment.TickCount64;
        if (_waits is not { } since)
        {
            _waits = since = now;
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Input, () => _waits = null);
        }
        return (int)Math.Clamp(patience - (now - since), 0, patience);
    }

    private static void Settle()
    {
        try
        {
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Loaded);
        }
        catch (InvalidOperationException)
        {
            // In the middle of laying out a window; then it is about to be drawn anyway.
        }
    }

    /// <summary>The window goes on as ever until something is done.</summary>
    private static void GoOnUntil(Task done)
    {
        var frame = new DispatcherFrame(exitWhenRequested: false);
        done.ContinueWith(_ => frame.Continue = false, TaskScheduler.Default);
        try
        {
            Dispatcher.PushFrame(frame);
        }
        catch (InvalidOperationException)
        {
            // In the middle of laying out a window nothing else can be done; then it is waited for as ever.
        }
        // The program may be ending: what has been begun is finished all the same.
        Task.WaitAny(done);
    }

    /// <summary>Does something with the window: at once, or, from the thread that is changing the document, as soon as that is done.</summary>
    public void OnScreen(Action act)
    {
        if (IsAside)
        {
            _later.Enqueue(act);
        }
        else
        {
            act();
        }
    }

    /// <summary>Does something on this thread as soon as the document is back; at once when it is not away.</summary>
    public void WhenBack(Action act)
    {
        if (IsAside || IsAway)
        {
            _later.Enqueue(act);
        }
        else
        {
            act();
        }
    }

    /// <summary>Windows is being shut down: what is going on is called off, or finished where that is no longer possible, and the document is back when this returns.</summary>
    public void EndAside()
    {
        if (_away is { } away)
        {
            away.Sign.Ask();
            Task.WaitAny(away.All);
            _away = null;
        }
    }

    // ---- Waiting for others ----

    /// <summary>Waits for something that is not up to this window, and says for what; false when the user has stopped it.</summary>
    public async Task<bool> WaitForAsync(Func<bool> isThere, string text)
    {
        if (isThere())
        {
            return true;
        }
        _stop = false;
        StopText = WithKey("Common_Stop");
        StopCommand = new RelayCommand(() => _stop = true);
        Busy = text;
        try
        {
            while (!isThere())
            {
                await Task.Delay(60);
                if (_stop)
                {
                    return false;
                }
            }
            return true;
        }
        finally
        {
            StopCommand = null;
            Busy = null;
        }
    }

    // ---- Piece by piece ----

    /// <summary>How long the window may wait for lengthy work without a word. One can serve several pieces of work that follow each other: together they are a long one as well.</summary>
    /// <param name="first">So many milliseconds until the first word; keys that are pressed before it are not lost.</param>
    public sealed class Waiting(int first)
    {
        /// <summary>From then on the window is drawn, and listens, about this often.</summary>
        private const int Often = 150;

        private readonly Stopwatch _all = Stopwatch.StartNew();
        private readonly Stopwatch _since = Stopwatch.StartNew();

        internal bool IsOver => _all.ElapsedMilliseconds >= first && _since.ElapsedMilliseconds >= Math.Min(first, Often);

        internal void Rest() => _since.Restart();
    }

    /// <summary>
    /// Does something lengthy that has to be done where the window is, piece by piece. Between the pieces the window shows how
    /// far it is, and the user can stop it; whatever else is pressed meanwhile does not count.
    /// </summary>
    /// <param name="piece">Does the next piece; false when there is none left.</param>
    /// <param name="text">What it is busy with, asked for whenever it is shown.</param>
    /// <param name="shown">Called before the window is drawn between two pieces.</param>
    /// <param name="aside">
    /// The pieces may take long themselves: they are done on another thread, one after the other, and the document belongs to that thread as long as one is
    /// going on. The user is heard between two pieces.
    /// </param>
    /// <returns>False when the user has stopped it.</returns>
    /// <param name="waiting">How long nothing is said; null for the usual time.</param>
    public async Task<bool> InPiecesAsync(Func<bool> piece, Func<string> text, Action? shown = null, bool aside = false, Waiting? waiting = null)
    {
        const long Often = 150;
        _stop = false;
        StopText = WithKey("Common_Stop");
        void Tell()
        {
            StopCommand ??= new RelayCommand(() =>
            {
                _stop = true;
                Busy = Loc.Get("Busy_Stopping");
            });
            Busy = _stop ? Loc.Get("Busy_Stopping") : text();
        }
        try
        {
            await UntilBackAsync();
            if (aside)
            {
                Tell();
                bool Pieces()
                {
                    var here = Stopwatch.StartNew();
                    while (piece())
                    {
                        if (here.ElapsedMilliseconds >= Often)
                        {
                            return true;
                        }
                    }
                    return false;
                }
                while (await PieceAsync(Pieces))
                {
                    Tell();
                    shown?.Invoke();
                    await Dispatcher.Yield(DispatcherPriority.Background);
                    await UntilBackAsync();
                    if (_stop)
                    {
                        return false;
                    }
                }
                return true;
            }
            waiting ??= new Waiting((int)Often);
            do
            {
                if (!waiting.IsOver)
                {
                    continue;
                }
                Tell();
                shown?.Invoke();
                // Drawing and input go before this; a click on "stop" is heard before the next piece begins.
                await Dispatcher.Yield(DispatcherPriority.Background);
                await UntilBackAsync();
                if (_stop)
                {
                    return false;
                }
                waiting.Rest();
            }
            while (piece());
            return true;
        }
        finally
        {
            StopCommand = null;
            Busy = null;
        }
    }

    /// <summary>Whoever goes on with a document by and by has to be sure that no other thread has it.</summary>
    public async Task UntilBackAsync()
    {
        while (IsAway)
        {
            await Task.Delay(15);
        }
    }

    private async Task<bool> PieceAsync(Func<bool> piece)
    {
        var all = Begin(piece);
        _away = new AwayWork(all, StopSign.None());
        RelayCommand.Hold();
        try
        {
            return await all;
        }
        finally
        {
            IsBack(null);
        }
    }
}
