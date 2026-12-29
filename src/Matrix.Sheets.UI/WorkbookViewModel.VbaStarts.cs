// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows.Input;
using System.Windows.Threading;
using Matrix.Common.Editing;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Model;
using Matrix.Sheets.Vba;
using Matrix.Sheets.Vba.Run;
using Matrix.Shell.Forms;

namespace Matrix.Sheets.UI;

/// <summary>
/// Macros that start by themselves: when the file is opened, and when cells are changed. None of them does before the user has agreed, and that has to be done anew each time the file is
/// opened: what is allowed is only known here, and written down nowhere. Closing, saving, printing and the like never start one, so no macro can be in the way of them.
/// </summary>
public sealed partial class WorkbookViewModel
{
    /// <summary>What the user has agreed to, as long as the file is open.</summary>
    private sealed class Agreed(string digest)
    {
        /// <summary>The texts the user was asked about.</summary>
        public string Digest => digest;

        /// <summary>What the variables of the modules hold from one macro to the next.</summary>
        public VbaMemory Memory { get; } = new();

        /// <summary>A macro can switch them off ("EnableEvents"), and they stay so.</summary>
        public bool EventsAreOn { get; set; } = true;
    }

    private Agreed? _agreed;
    private (long Position, string Sheets, VbaSelfStarts? Found)? _selfStarts;
    private bool _isClosed;

    /// <summary>What would start by itself; null when there is nothing. It is looked up anew when there are other sheets: one may be gone, and its macros with it.</summary>
    internal VbaSelfStarts? SelfStarts
    {
        get
        {
            if (!HasVba)
            {
                return null;
            }
            if (_selfStarts is var (position, before, known) && position == Book.History.Position)
            {
                return known;
            }
            var sheets = string.Join('|', Book.Sheets.Select(s => (string?)s.Element("sheetPr")?.Attribute("codeName") + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(s)));
            var found = _selfStarts is { Found: var same } && _selfStarts.Value.Sheets == sheets ? same : VbaSelfStarts.Of(Book);
            _selfStarts = (Book.History.Position, sheets, found);
            return found;
        }
    }

    /// <summary>The user has agreed, and nothing in the macros is different from what was agreed to.</summary>
    internal bool AreStartsOn => _agreed is not null;

    /// <summary>They are on, but a macro has switched them off for the time being.</summary>
    internal bool AreStartsPaused => _agreed is { EventsAreOn: false };

    /// <summary>The notice about the file is also about something that could start by itself.</summary>
    public bool HasStartsNotice => HasVbaNotice && !AreStartsOn && SelfStarts?.CanRun == true;

    public ICommand StartsCommand { get; private set; } = null!;

    private void MakeStartCommands() => StartsCommand = new AsyncCommand(AskStartsAsync);

    /// <summary>What the user is asked: which macros would start, and when; which never do here, and which cannot.</summary>
    internal string StartsText(VbaSelfStarts starts)
    {
        var parts = new List<string> { Loc.Get("VbaSelf_Intro") };
        if (Vba?.Verdict == VbaVerdict.Alarm)
        {
            parts.Add(Loc.Get("VbaSelf_Alarm"));
        }
        void Add(string key, IEnumerable<string> lines)
        {
            if (string.Join('\n', lines) is { Length: > 0 } text)
            {
                parts.Add(Loc.Get(key) + "\n" + text);
            }
        }
        Add("VbaSelf_Now", starts.Running.Where(s => s.Moment == VbaMoment.Opening).Select(s => Loc.F("VbaSelf_Line", s.Procedure.Name, s.Module.Name)));
        Add("VbaSelf_Change", starts.Running.Where(s => s.Moment == VbaMoment.Change).Select(s => s.Sheet is { } sheet ? Loc.F("VbaSelf_LineSheet", s.Procedure.Name, sheet.Name) : Loc.F("VbaSelf_LineBook", s.Procedure.Name)));
        Add("VbaSelf_Cannot", starts.All.Where(s => s.Problem is not null).Select(s => Loc.F("VbaSelf_LineWhy", s.Procedure.Name, s.Module.Name, Explain(s.Problem!, s.Module.Name))));
        Add("VbaSelf_Never", starts.All.Where(s => s.Moment is null).Select(s => Loc.F("VbaSelf_Line", s.Procedure.Name, s.Module.Name)));
        if (starts.CanRun)
        {
            if (starts.Running.Any(s => s.HasWindows))
            {
                parts.Add(Loc.Get("VbaForm_Ask"));
            }
            parts.Add(Loc.Get("VbaSelf_End"));
        }
        return string.Join("\n\n", parts);
    }

    /// <summary>Asks whether they may start; those that belong to the opening of the file do so then.</summary>
    internal async Task AskStartsAsync()
    {
        if (Shell.HasDialog || Shell.IsBusy || _isPlaying || AreStartsOn || !FinishTyping() || IsOnlyForOne() || SelfStarts is not { } starts)
        {
            return;
        }
        if (IsRecording)
        {
            Shell.ShowToast(Loc.Get("Macro_WhileRecording"));
            return;
        }
        ForgetTrial();
        if (!starts.CanRun)
        {
            await Shell.TellAsync(Loc.Get("VbaSelf_NoneTitle"), StartsText(starts));
            return;
        }
        var answer = await Shell.AskAsync(new DialogQuestion(Loc.Get("VbaSelf_Title"), StartsText(starts), [Loc.Get("VbaSelf_Go"), Loc.Get("VbaSelf_Look")], Loc.Get("VbaSelf_No"), null) { Usual = -1 });
        if (answer.Answer == 1)
        {
            var first = starts.Running.First();
            ShowVba(first.Module.Name, first.Procedure.Line);
            return;
        }
        if (answer.Answer != 0 || _isClosed)
        {
            return;
        }
        _agreed = new Agreed(starts.Digest);
        Editor.WhenTold = () => View.Dispatcher.BeginInvoke(DispatcherPriority.Normal, () => ShellHost.Watch(SettleAsync()));
        TellStarts();
        var done = true;
        foreach (var name in (string[])["Workbook_Open", "Auto_Open"])
        {
            // The one before may have switched them off, or have done something to the workbook.
            foreach (var start in SelfStarts?.Running.Where(s => s.Moment == VbaMoment.Opening && s.Procedure.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList() ?? [])
            {
                if (done && AreStartsOn && !_isClosed)
                {
                    var series = new Series(this, 1);
                    try
                    {
                        done = await StartAsync(start, null, series);
                    }
                    finally
                    {
                        series.GiveBack();
                    }
                    if (done)
                    {
                        EndSeries(series);
                    }
                }
            }
        }
        if (done && _agreed is { EventsAreOn: true } && !Shell.HasDialog)
        {
            Shell.ShowToast(Loc.Get(SelfStarts?.HearsChanges == true ? "VbaSelf_On" : "VbaSelf_Done"));
        }
    }

    /// <summary>From now on nothing starts by itself any more; the workbooks that were lent to the macros are asked for again as well.</summary>
    internal void StopStarts(bool say = true)
    {
        (_agreed, Editor.WhenTold) = (null, null);
        ForgetChanges();
        _lent.Clear();
        TellStarts();
        if (say)
        {
            Shell.ShowToast(Loc.Get("VbaSelf_Off"));
        }
    }

    /// <summary>A macro has halted them; the user wants them to start again.</summary>
    internal void GoOnWithStarts()
    {
        if (_agreed is { EventsAreOn: false } agreed)
        {
            agreed.EventsAreOn = true;
            StartsChanged?.Invoke();
            Shell.ShowToast(Loc.Get("VbaSelf_Again"));
        }
    }

    /// <summary>They are on or off now.</summary>
    internal event Action? StartsChanged;

    private void TellStarts()
    {
        Raise(nameof(HasStartsNotice));
        if (_notice is not null && !HasTextNotice)
        {
            Notice = NoticeText();
        }
        StartsChanged?.Invoke();
    }

    // ---- When it is their turn ----

    /// <summary>
    /// What is started because of one edit, or of the opening of the file. For the user it is one thing, however many macros there are, and however many cells they are started for: one step to
    /// undo, taken back as a whole when one of them cannot go on, and one time to wait.
    /// </summary>
    private sealed class Series(WorkbookViewModel book, int count)
    {
        private readonly long _since = book.Book.History.LastNumber;
        private readonly Dictionary<WorkbookViewModel, long> _others = [];

        public int Count => count;

        public int Done { get; set; }

        public ShellViewModel.Waiting Waiting { get; } = new(ShellViewModel.TypingPatience);

        /// <summary>Something was done in a window of a macro: the user has seen that, and it stays in steps of its own.</summary>
        public bool HasKept { get; set; }

        /// <summary>The other workbooks that have been changed, and by which macro.</summary>
        public Dictionary<WorkbookViewModel, string> Changed { get; } = [];

        public void Uses(WorkbookViewModel other) => _others.TryAdd(other, other.Book.History.LastNumber);

        /// <summary>The other workbooks it has got: they stay covered until all of it is through, or what the user does there in between would become a part of it.</summary>
        public List<Lent> Held { get; } = [];

        public void GiveBack()
        {
            WorkbookViewModel.GiveBack(Held);
            Held.Clear();
        }

        private IEnumerable<(WorkbookViewModel Of, long Since)> All => _others.Where(o => !o.Key._isClosed).Select(o => (o.Key, o.Value)).Prepend((book, _since));

        public void Join()
        {
            foreach (var (of, since) in HasKept ? [] : All)
            {
                of.Book.History.Join(since);
            }
        }

        public void TakeBack()
        {
            foreach (var (of, since) in HasKept ? [] : All)
            {
                of.Book.History.TakeBack(since);
            }
        }
    }

    /// <summary>How a macro has ended.</summary>
    /// <param name="IsDone">It has come to its end.</param>
    /// <param name="Failed">Why it could not go on; null when it was stopped.</param>
    /// <param name="IsRefused">It has not been given another workbook.</param>
    private sealed record Ending(bool IsDone, VbaStoppedException? Failed = null, bool IsRefused = false);

    private readonly List<ToldCells> _changes = [];
    private Task? _run;

    /// <summary>Cells have been changed, and what is to start because of that has not yet.</summary>
    private bool HasStarts => _agreed is not null && (_changes.Count > 0 || Editor.HasTold);

    private bool IsRunningStart => _run is { IsCompleted: false };

    /// <summary>The user is not in the middle of something.</summary>
    private bool MayStart => !Shell.IsAway && !Shell.HasDialog && !Shell.IsBusy && !Shell.IsCovered && !_isPlaying && !IsTyping;

    /// <summary>Everything that is to start because of what was changed is through when this is: at once when it is quick, before the next key.</summary>
    public async Task SettleAsync()
    {
        while (!_isClosed && (IsRunningStart || HasStarts))
        {
            if (IsRunningStart)
            {
                // Whoever has begun it is told when it fails.
                await Task.WhenAny(_run!);
            }
            else if (IsRecording)
            {
                // A recording and a macro cannot change the workbook at once; the user has been told.
                ForgetChanges();
            }
            else if (MayStart)
            {
                _run = RunStartsAsync();
                await _run;
            }
            else
            {
                await Task.Delay(30);
            }
        }
    }

    private void ForgetChanges()
    {
        _changes.Clear();
        _ = Editor.TakeTold();
    }

    /// <summary>
    /// Something is about to be done with cells that may be somewhere else once the macros have run that the last entry has set off. When those take longer, this is false, and "next" is
    /// done afterwards by itself.
    /// </summary>
    internal bool IsSettled(Action next)
    {
        if (!IsRunningStart && !HasStarts)
        {
            return true;
        }
        var run = SettleAsync();
        ShellHost.Watch(run);
        if (run.IsCompleted)
        {
            return true;
        }
        ShellHost.Watch(ThenAsync(run, next));
        return false;
    }

    private async Task ThenAsync(Task run, Action next)
    {
        await Task.WhenAny(run);
        if (!_isClosed && MayStart)
        {
            next();
        }
    }

    /// <summary>The same for an edit: the command it belongs to is begun anew, and where there is none, the user is told.</summary>
    private bool IsSettledForEdit()
    {
        if (!IsRunningStart && !HasStarts)
        {
            return true;
        }
        // What was asked for is about the cells the user was at. When the macro has gone somewhere else, or has moved them, it would reach others.
        var (sheet, areas, moves) = (_sheet, (IReadOnlyList<Area>)[.. Place.Areas], Book.Moves);
        bool IsAsItWas() => _sheet == sheet && Book.Moves == moves && Place.Areas.SequenceEqual(areas);
        void SayOnceMore() => Shell.ShowToast(Loc.Get("VbaSelf_OnceMore"));
        var run = SettleAsync();
        ShellHost.Watch(run);
        if (run.IsCompleted)
        {
            if (IsAsItWas())
            {
                return true;
            }
            SayOnceMore();
            return false;
        }
        if (!Shell.PutOff(run, IsAsItWas, SayOnceMore))
        {
            ShellHost.Watch(ThenAsync(run, SayOnceMore));
        }
        return false;
    }

    /// <summary>The last entry is about to be undone: nothing starts because of it any more.</summary>
    private void ForgetStartsOf(Step? undone)
    {
        if (undone is not null && _agreed is not null)
        {
            _changes.AddRange(Editor.TakeTold());
            _changes.RemoveAll(c => c.Step >= undone.Number);
        }
    }

    private async Task RunStartsAsync()
    {
        while (_agreed is { } agreed && !_isClosed && MayStart && !IsRecording)
        {
            _changes.AddRange(Editor.TakeTold());
            if (_changes.Count == 0)
            {
                return;
            }
            // All that one edit has changed.
            var these = _changes.TakeWhile(c => c.Step == _changes[0].Step).ToList();
            _changes.RemoveRange(0, these.Count);
            List<(ToldCells Told, VbaSelfStart Start)> all = [];
            foreach (var told in these)
            {
                foreach (var isOfSheet in (bool[])[true, false])
                {
                    if (SelfStarts?.Running.FirstOrDefault(s => s.Moment == VbaMoment.Change && (isOfSheet ? s.Sheet == told.Sheet : s.Sheet is null)) is { } start)
                    {
                        all.Add((told, start));
                    }
                }
            }
            if (all.Count == 0)
            {
                continue;
            }
            var form = Shell.Page as RecordPage;
            var record = form?.Session.Mark();
            var series = new Series(this, all.Count);
            var isDone = true;
            try
            {
                foreach (var (told, start) in all)
                {
                    if (_agreed != agreed || !agreed.EventsAreOn || _isClosed)
                    {
                        break;
                    }
                    // The one before may have taken the sheet away.
                    if (Book.Sheets.Contains(told.Sheet) && !(isDone = await StartAsync(start, told, series)))
                    {
                        break;
                    }
                    series.Done++;
                }
            }
            finally
            {
                // Whatever has ended it: the other workbooks must not stay covered.
                series.GiveBack();
            }
            if (isDone)
            {
                EndSeries(series);
            }
            else
            {
                // What waits was changed before the user was told: it would only stop once more.
                ForgetChanges();
            }
            if (form is not null && Shell.Page == form && !_isClosed && !form.Session.Follow(record))
            {
                Shell.ShowToast(Loc.Get("VbaSelf_OtherRecord"));
            }
        }
    }

    private void EndSeries(Series series)
    {
        series.Join();
        series.GiveBack();
        foreach (var (other, name) in series.Changed)
        {
            if (!other._isClosed)
            {
                SayChanged(other, name);
            }
        }
    }

    /// <summary>Starts one of them; false when it did not come to its end: then everything the series has done is taken back, and the user has been told.</summary>
    private async Task<bool> StartAsync(VbaSelfStart start, ToldCells? told, Series series)
    {
        if (_agreed is not { } agreed || SelfStarts is not { } starts)
        {
            return false;
        }
        if (starts.Digest != agreed.Digest)
        {
            // These are not the macros the user has been asked about.
            StopStarts();
            return false;
        }
        var program = starts.Read(start);
        if (!program.CanRun)
        {
            return true;
        }
        var ending = await RunVbaAsync(program, told, series);
        if (ending.IsDone)
        {
            return true;
        }
        series.TakeBack();
        series.GiveBack();
        if (!_isClosed && !_isBroken)
        {
            await TellStartFailedAsync(program, ending, told is null, series.HasKept);
        }
        return false;
    }

    /// <summary>One that has started by itself could not go on, or was stopped: it can be kept from starting again.</summary>
    private async Task TellStartFailedAsync(VbaProgram program, Ending ending, bool isOpening, bool hasKept)
    {
        var name = program.Procedure.Name;
        var end = Loc.Get(hasKept ? "VbaSelf_Kept" : isOpening ? "VbaSelf_AsBefore" : "VbaSelf_TypedStays");
        if (ending.Failed is not { } failed)
        {
            var text = Loc.F(ending.IsRefused ? "VbaSelf_StoppedRefused" : "VbaSelf_StoppedText", name) + "\n\n" + end + (isOpening ? "" : "\n\n" + Loc.Get("VbaSelf_StoppedNext"));
            if (await Shell.AskAsync(new DialogQuestion(Loc.Get("VbaSelf_StoppedTitle"), text, [Loc.Get("VbaSelf_SwitchAllOff")], Loc.Get("VbaSelf_StayOn"), null)) is (0, _))
            {
                StopStarts();
            }
            return;
        }
        switch (await Shell.AskAsync(Loc.Get("VbaSelf_FailedTitle"), Loc.F("VbaSelf_FailedText", name, Explain(failed.Problem, program, failed.InnerException)) + "\n\n" + end, [Loc.Get("Macro_FailedLook"), Loc.Get("VbaSelf_SwitchAllOff")], Loc.Get("Common_Ok")))
        {
            case 0:
                ShowVba(failed.Problem.Module, failed.Problem.Line, failed.Problem.Start, failed.Problem.Length);
                break;
            case 1:
                StopStarts();
                break;
        }
    }
}
