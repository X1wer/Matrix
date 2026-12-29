// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows.Input;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI.Writing;
using Matrix.Sheets.Vba;
using Matrix.Sheets.Vba.Run;

namespace Matrix.Sheets.UI;

/// <summary>
/// The macros of Excel that are in the file. They can be looked at, and one by one, after the user has agreed, be run by this
/// program's own interpreter. What would start by itself has an agreement of its own: see <see cref="AskStartsAsync"/>.
/// </summary>
public sealed partial class WorkbookViewModel
{
    public ICommand VbaCommand { get; private set; } = null!;

    /// <summary>What is to be said about them; null when there are none, or nothing in them.</summary>
    public VbaReport? Vba => VbaReport.Of(Book) is { IsEmpty: false } report ? report : null;

    public bool HasVba => Vba is not null;

    /// <summary>The notice about the file is about its macros as well.</summary>
    public bool HasVbaNotice => Notice is not null && HasVba;

    /// <summary>There is something suspicious in the file.</summary>
    public bool IsAlarm => Notice is not null && Vba?.Verdict == VbaVerdict.Alarm;

    private void MakeVbaCommands()
    {
        VbaCommand = new RelayCommand(() => ShowVba());
        MakeStartCommands();
    }

    /// <summary>Opens the page of the macros.</summary>
    /// <param name="module">The module to show there; null for the overview.</param>
    /// <param name="line">The line in it.</param>
    /// <param name="start">Where in the line something is to be marked.</param>
    /// <param name="length">How long that is.</param>
    internal void ShowVba(string? module = null, int line = 0, int start = 0, int length = 0)
    {
        if (Shell.HasDialog || Shell.IsBusy || _isPlaying || !FinishTyping())
        {
            return;
        }
        if (Vba is { } report)
        {
            // Where it is open already, it only goes to the place.
            var page = Shell.Page as VbaPage ?? new VbaPage(this, report);
            if (Shell.Page != page)
            {
                Shell.Show(page);
            }
            if (module is not null && report.Project?.Modules.FirstOrDefault(m => m.Name == module) is { } shown)
            {
                page.StartAt(shown, Math.Max(0, line), start, length);
            }
        }
        else
        {
            Shell.ShowToast(Loc.Get("Vba_None"));
        }
    }

    // ---- Running ----

    /// <summary>The macro a drawing on the sheet is for; null when there is none, or it cannot be found.</summary>
    private (VbaModule Module, VbaProcedure Procedure)? VbaOf(PictureInfo? drawing) => drawing?.Drawing.Macro is { } macro ? VbaProgram.Find(Book, macro) : null;

    private async Task PressVbaAsync(PictureInfo button)
    {
        if (Shell.HasDialog || Shell.IsBusy || _isPlaying || !FinishTyping())
        {
            return;
        }
        if (VbaOf(button) is var (module, procedure))
        {
            await RunVbaAsync(module, procedure);
        }
        else
        {
            await Shell.TellAsync(Loc.Get("Vba_GoneTitle"), Loc.F("Vba_GoneText", button.Drawing.Macro));
        }
    }

    /// <summary>What a message about a macro of Excel says, with the place when it is in another macro than the one that was started.</summary>
    internal string Explain(VbaProblem p, VbaProgram program, Exception? cause = null) => Explain(p, program.Module.Name, cause);

    /// <param name="p">What it is.</param>
    /// <param name="module">The module that needs no name.</param>
    /// <param name="cause">What has refused it.</param>
    private string Explain(VbaProblem p, string module, Exception? cause = null)
    {
        var why = p.Key switch
        {
            "macro.stop.refused" or "macro.stop.other" when cause is not null => Reason(cause),
            // Of some lines not even the wrong word can be told.
            "macro.vba.syntax" when p.Args is [""] => Loc.F(p.Key, LineOf(p)),
            _ => Loc.F(p.Key, p.Args),
        };
        return p.Line < 0 ? why : p.Module == module ? Loc.F("Macro_Line", p.Line + 1, why) : Loc.F("Vba_Place", p.Module, p.Line + 1, why);
    }

    private string LineOf(VbaProblem p)
    {
        var line = VbaProject.Of(Book)?.Modules.FirstOrDefault(m => m.Name == p.Module)?.Text.Split('\n').ElementAtOrDefault(p.Line)?.Trim() ?? "";
        return line.Length > 80 ? line[..80] + "…" : line;
    }

    /// <summary>
    /// Runs a macro of Excel. It has to be one this program understands from the first to the last word, and the user has to agree
    /// to each one; from then on it is known, as long as nothing in the macros of the file changes.
    /// </summary>
    internal async Task RunVbaAsync(VbaModule module, VbaProcedure procedure)
    {
        if (Shell.HasDialog || Shell.IsBusy || _isPlaying || !FinishTyping() || IsOnlyForOne())
        {
            return;
        }
        if (IsRecording)
        {
            Shell.ShowToast(Loc.Get("Macro_WhileRecording"));
            return;
        }
        // Those that the last entry has set off come first.
        await SettleAsync();
        if (Shell.HasDialog || Shell.IsBusy || _isPlaying || _isClosed)
        {
            return;
        }
        ForgetTrial();
        // What it changes starts others only when the user has agreed to those.
        var program = AreStartsOn && SelfStarts is { } starts ? starts.Read(module, procedure) : VbaProgram.Read(Book, module, procedure);
        if (program.Problems is [var wrong, ..])
        {
            if (await Shell.AskAsync(Loc.Get("Vba_CannotTitle"), Loc.F("Vba_CannotText", Explain(wrong, program)), wrong.Line < 0 ? [] : [Loc.Get("Macro_FailedLook")], Loc.Get("Common_Ok")) == 0)
            {
                ShowVba(wrong.Module, wrong.Line, wrong.Start, wrong.Length);
            }
            return;
        }
        if (!SheetsModule.Trusts(program.Digest))
        {
            var text = Loc.F("Vba_AskText", procedure.Name);
            if (program.HasWindows)
            {
                text += "\n\n" + Loc.Get("VbaForm_Ask");
            }
            if (Vba?.Verdict == VbaVerdict.Alarm)
            {
                text += "\n\n" + Loc.Get("Vba_AskAlarm");
            }
            if (!AreStartsOn && Vba?.Starts.Any(s => s.Kind == VbaStartKind.Event) == true)
            {
                text += "\n\n" + Loc.Get("Vba_AskEvents");
            }
            switch (await ConsentAsync(Loc.Get("Macro_AskTitle"), text, Shell.IsDocumentShown, "Macro_AskLook"))
            {
                case 0:
                    SheetsModule.Trust(program.Digest);
                    break;
                case 1:
                    ShowVba(module.Name, procedure.Line);
                    return;
                default:
                    return;
            }
        }
        await RunVbaAsync(program, null, null);
    }

    /// <param name="program">What is run. The user has agreed to it.</param>
    /// <param name="told">The change because of which it starts.</param>
    /// <param name="series">What it belongs to when nobody has pressed anything for it: then all that is to be said is said by somebody else.</param>
    private async Task<Ending> RunVbaAsync(VbaProgram program, ToldCells? told, Series? series)
    {
        var name = program.Procedure.Name;
        var before = _sheet;
        if (series is null)
        {
            // What it asks is about the cells: they have to be seen. What has been told about an earlier one is over.
            Shell.Home();
            Shell.ShowToast("");
        }
        VbaRunner runner;
        try
        {
            runner = new VbaRunner(Editor, program, _sheet, Place.Areas, Editor.Layout, active: Place.Active, around: new VbaAround
            {
                Name = NameForMacros, Changed = told is null ? null : (told.Sheet, told.Areas), Memory = _agreed?.Memory, EventsAreOn = _agreed?.EventsAreOn ?? true,
            });
        }
        catch (EditRefusedException e)
        {
            Refuse(e);
            return new Ending(false);
        }
        var lent = new List<Lent>();
        VbaStoppedException? failed = null;
        bool finished = false, changed = false, wasRefused = false, hadSteps = false;
        _isBroken = false;
        string? stillLoaded = null;
        _isPlaying = true;
        // Only a macro with windows of its own needs a place for them.
        var stage = program.HasWindows ? new FormStage(runner, name) : null;
        _stage = stage;
        _interrupt = () =>
        {
            _isBroken = true;
            runner.Cancel();
            stage?.Wake();
        };
        if (stage is not null)
        {
            stage.Rested += () => Rest(runner, lent);
        }
        try
        {
            while (true)
            {
                // What was done on a window may have come to a question already.
                finished = (runner.IsAsking || await WorkAsync(runner, name, stage, series)) && !_isBroken;
                if (!finished)
                {
                    break;
                }
                Shell.Cover = stage is not null && runner.Windows.Count > 0 ? stage : null;
                if (runner.Wish is not null)
                {
                    stage?.Forget();
                    if (!(finished = await LendAsync(runner, name, lent, series) && !_isBroken))
                    {
                        wasRefused = !_isBroken;
                        break;
                    }
                }
                else if (runner.Question is not null)
                {
                    stage?.Forget();
                    if (!(finished = await AnswerAsync(runner, name) && !_isBroken))
                    {
                        break;
                    }
                }
                else if (runner.IsListening && stage is not null)
                {
                    Rest(runner, lent);
                    if (!(finished = await stage.WaitAsync() && !_isBroken))
                    {
                        break;
                    }
                    if (stage.Failed is { } stopped)
                    {
                        throw stopped;
                    }
                }
                else
                {
                    break;
                }
            }
            stillLoaded = runner.StillLoaded;
            // Afterwards its last piece counts as kept as well.
            hadSteps = runner.HasKept;
            changed = finished && runner.Finish();
        }
        catch (VbaStoppedException e)
        {
            failed = e;
        }
        finally
        {
            try
            {
                // Nothing happens here when it has been finished.
                runner.Cancel();
            }
            finally
            {
                _isPlaying = false;
                _interrupt = null;
                _stage = null;
                Shell.Cover = null;
                if (series is null)
                {
                    GiveBack(lent);
                }
                CatchUp();
            }
        }
        if (!finished || failed is not null)
        {
            // What was done before the last thing the user did on a window is there to stay.
            var hasKept = runner.HasKept;
            if (before.State == SheetState.Visible && !hasKept)
            {
                Show(before);
            }
            if (failed?.Problem.Key == "macro.vba.onlyRead")
            {
                // The next time the user can decide otherwise.
                _lent.RemoveAll(l => !l.MayWrite);
            }
            if (_isClosed)
            {
                return new Ending(false);
            }
            if (series is not null)
            {
                series.HasKept |= hasKept;
                return new Ending(false, failed, wasRefused);
            }
            if (failed is null)
            {
                Shell.ShowToast(Loc.Get(hasKept ? "VbaForm_Stopped" : wasRefused ? "VbaOther_Refused" : "Macro_Stopped"));
            }
            else if (await Shell.AskAsync(Loc.Get("Macro_FailedTitle"), Loc.F(hasKept ? "VbaForm_FailedText" : "Vba_FailedText", Explain(failed.Problem, program, failed.InnerException)), [Loc.Get("Macro_FailedLook")], Loc.Get("Common_Ok")) == 0)
            {
                ShowVba(failed.Problem.Module, failed.Problem.Line, failed.Problem.Start, failed.Problem.Length);
            }
            return new Ending(false);
        }
        Follow(runner);
        if (changed)
        {
            Grow(runner, lent);
        }
        var others = lent.Where(l => runner.ChangedOthers.Contains(l.Other.Editor)).ToList();
        if (series is not null)
        {
            series.HasKept |= hadSteps;
            others.ForEach(l => series.Changed[l.Other] = name);
            if (!series.HasKept)
            {
                // There may be a thousand of them, and so many steps are not kept.
                series.Join();
            }
        }
        foreach (var l in series is null ? others : [])
        {
            SayChanged(l.Other, name);
        }
        if (_agreed is { } agreed && agreed.EventsAreOn != runner.EventsAreOn)
        {
            agreed.EventsAreOn = runner.EventsAreOn;
            StartsChanged?.Invoke();
            if (!agreed.EventsAreOn)
            {
                Shell.ShowToast(Loc.F("VbaSelf_LeftOff", name));
                return new Ending(true);
            }
        }
        if (series is not null)
        {
            return new Ending(true);
        }
        // In Excel a window that was only hidden is still there the next time, with what was in it.
        Shell.ShowToast((changed ? Loc.F("Macro_Done", name) + " " + Loc.Get("Play_Undo") : Loc.F("Macro_Nothing", name)) + (others.Count == 0 ? "" : " " + Loc.F("VbaOther_Also", string.Join(", ", others.Select(o => o.Name)))) + (stillLoaded is null ? "" : " " + Loc.F("VbaForm_NotKept", stillLoaded)));
        return new Ending(true);
    }

    /// <summary>Windows is being shut down.</summary>
    private bool _isBroken;

    /// <summary>The place where the windows of the running macro are shown; null when there is none.</summary>
    internal FormStage? Stage => _stage;

    private FormStage? _stage;

    /// <summary>Numbers that have come into the cells have to fit, also in the other workbooks.</summary>
    private void Grow(VbaRunner runner, IReadOnlyList<Lent> lent)
    {
        if (runner.TakeTouched() is not { Count: > 0 } touched)
        {
            return;
        }
        foreach (var one in lent.Where(l => runner.ChangedOthers.Contains(l.Other.Editor)).Select(l => l.Other).Prepend(this))
        {
            if (touched.Where(t => t.Sheet == one._sheet).Select(t => t.Area).ToList() is { Count: > 0 } areas || one == this && (areas = []) is not null)
            {
                one.GrowColumns(areas);
                one.MakeWay(one.Editor.TakeStood());
            }
        }
    }

    /// <summary>It is up to the user what happens next on a window of the macro: the sheet behind it shows what there is.</summary>
    private void Rest(VbaRunner runner, List<Lent> lent)
    {
        Follow(runner);
        if (runner.HasJustKept)
        {
            Grow(runner, lent);
            CatchUp();
            lent.ForEach(l => l.Other.CatchUp());
        }
    }

    /// <summary>With a window of the macro in front nothing lies over that: it shows itself how far it is.</summary>
    private async Task<bool> WorkOnStageAsync(VbaRunner runner, FormStage stage)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            while (runner.Work(TimeSpan.FromMilliseconds(60)) && !runner.IsAsking && !runner.IsListening && runner.Windows.Count > 0)
            {
                stage.Sync();
                stage.IsWorking = clock.ElapsedMilliseconds > 700;
                if (runner.IsPausing)
                {
                    stage.Repeat();
                }
                CatchUp();
                // Drawing and input go before this; with "DoEvents" what is pressed meanwhile counts, too.
                await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
                await Shell.UntilBackAsync();
                if (stage.IsStopped || runner.IsOver)
                {
                    return false;
                }
            }
            stage.Sync();
            return true;
        }
        finally
        {
            stage.IsWorking = false;
        }
    }

    /// <summary>Lets it work until it asks something, waits for the user on one of its windows, or is over; false when the user has stopped it.</summary>
    private async Task<bool> WorkAsync(VbaRunner runner, string name, FormStage? stage, Series? series)
    {
        while (true)
        {
            var hasWindows = runner.Windows.Count > 0;
            if (stage is not null)
            {
                Shell.Cover = hasWindows ? stage : null;
            }
            if (!await (hasWindows && stage is not null ? WorkOnStageAsync(runner, stage) : WorkAloneAsync(runner, name, series)))
            {
                return false;
            }
            if (runner.IsAsking || runner.Windows.Count > 0 == hasWindows || stage is null)
            {
                break;
            }
            // A window was opened, or the last one closed: the rest is done in the other way.
            if (runner.IsListening)
            {
                Shell.Cover = stage;
                stage.Sync();
                break;
            }
        }
        return true;
    }

    private async Task<bool> WorkAloneAsync(VbaRunner runner, string name, Series? series)
    {
        string Tell()
        {
            var what = series is { Count: > 2 } ? Loc.F("VbaSelf_Busy", name, series.Done + 1, series.Count) : Loc.F("Macro_Busy", name);
            return runner.Status is { Length: > 0 } status ? what + "\n" + status : what;
        }
        var cursor = Mouse.OverrideCursor;
        Mouse.OverrideCursor = Cursors.AppStarting;
        try
        {
            return await Shell.InPiecesAsync(() => runner.Work(TimeSpan.FromMilliseconds(60)) && !runner.IsAsking && runner.Windows.Count == 0, Tell, CatchUp, waiting: series?.Waiting);
        }
        finally
        {
            Mouse.OverrideCursor = cursor;
        }
    }

    /// <summary>The user goes along to where the macro is.</summary>
    private void Follow(VbaRunner runner)
    {
        CatchUp();
        if (runner.LastSheet is not { State: SheetState.Visible } sheet)
        {
            return;
        }
        Show(sheet);
        if (_sheet == sheet && runner.LastSelection is { Count: > 0 } areas && (runner.LastActive != Place.Active || !areas.Select(Place.Grow).SequenceEqual(Place.Areas)))
        {
            var active = runner.LastActive;
            for (var i = 0; i < Math.Min(areas.Count, 500); i++)
            {
                Place.Select(areas[i], areas.Count == 1 && areas[i].Contains(active) ? active : null, add: i > 0);
            }
            Reveal?.Invoke();
        }
    }

    /// <summary>Puts a question of the macro to the user, in this program's own words around it; false when the macro is to be stopped.</summary>
    private async Task<bool> AnswerAsync(VbaRunner runner, string name)
    {
        const int Ok = 1, Cancel = 2;
        var q = runner.Question!;
        Follow(runner);
        // It must not be taken for something this program says.
        var (title, text) = (Loc.F("Vba_From", name), q.Title.Length > 0 ? q.Title + "\n\n" + q.Text : q.Text);
        if (!q.WantsText)
        {
            var buttons = q.Buttons is [Ok] ? [] : q.Buttons.Where(b => b != Cancel).ToList();
            var close = q.Buttons.Contains(Cancel) ? Cancel : buttons.Count == 0 ? Ok : 0;
            var (answer, _) = await Shell.AskAsync(new DialogQuestion(title, text, [.. buttons.Select(b => Loc.Get("VbaAnswer_" + b))], close == 0 ? null : Loc.Get("VbaAnswer_" + close), Loc.Get("Vba_Stop")) { Usual = q.Chosen == close ? -1 : buttons.IndexOf(q.Chosen) });
            if (answer == DialogViewModel.Stopped || runner.IsOver)
            {
                return false;
            }
            runner.Answer(answer < 0 ? close : buttons[answer]);
            return true;
        }
        var (typed, wrong) = (q.Initial, (string?)null);
        while (true)
        {
            var (answer, given) = await Shell.AskAsync(new DialogQuestion(title, text, [Loc.Get("Common_Ok")], Loc.Get("Common_Cancel"), Loc.Get("Vba_Stop")) { Field = typed, Wrong = wrong });
            if (answer == DialogViewModel.Stopped || runner.IsOver)
            {
                return false;
            }
            if (runner.Answer(answer < 0 ? null : given))
            {
                return true;
            }
            (typed, wrong) = (given, Loc.Get(q.WantsNumber ? "Vba_NumberNeeded" : "Vba_YesNoNeeded"));
        }
    }
}
