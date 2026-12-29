// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows.Input;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI.Panels;
using Matrix.Sheets.UI.Writing;

namespace Matrix.Sheets.UI;

/// <summary>Macros the user has written: opening them, running them, and looking at what a trial has done.</summary>
public sealed partial class WorkbookViewModel
{
    private MacroPage? _macroPage;
    private (MacroPage Page, long Position, Sheet Sheet, string Name)? _trial;

    public ICommand NewMacroCommand { get; private set; } = null!;

    public ICommand KeepTrialCommand { get; private set; } = null!;

    public ICommand EndTrialCommand { get; private set; } = null!;

    private void MakeWrittenCommands()
    {
        MakeVbaCommands();
        MakeFormCommands();
        NewMacroCommand = new RelayCommand(() => WriteMacro(null), () => !IsRecording);
        KeepTrialCommand = new RelayCommand(() =>
        {
            var name = _trial?.Name;
            ForgetTrial();
            BackToSheet();
            Shell.ShowToast(Loc.F("Macro_Done", name) + " " + Loc.Get("Play_Undo"));
        }, () => IsTrial);
        EndTrialCommand = new RelayCommand(EndTrial, () => IsTrial);
    }

    // ---- Writing ----

    /// <summary>The page a macro is being written on.</summary>
    public MacroPage? MacroPage => _macroPage;

    /// <summary>Opens the page of a macro.</summary>
    /// <param name="stored">Which one; null for a new one.</param>
    /// <param name="problem">What to show there.</param>
    internal void WriteMacro(StoredRecording? stored, MacroProblem? problem = null)
    {
        if (Shell.HasDialog || Shell.IsBusy || _isPlaying || !FinishTyping())
        {
            return;
        }
        if (IsRecording)
        {
            Shell.ShowToast(Loc.Get("Macro_WhileRecording"));
            return;
        }
        if (stored is null && Book.Recordings.Count >= RecordingStore.Most)
        {
            Shell.ShowToast(Loc.F("Record_TooMany", RecordingStore.Most));
            return;
        }
        ForgetTrial();
        _macroPage = new MacroPage(this, stored, problem);
        Shell.Show(_macroPage);
    }

    /// <summary>Shows what a recording or a macro consists of.</summary>
    internal void OpenStored(string id)
    {
        if (Book.Recordings.FirstOrDefault(r => r.Id == id) is { Macro: not null } stored)
        {
            WriteMacro(stored);
        }
        else
        {
            Open(new RecordingPanel(this, id));
        }
    }

    internal void LeftMacro(MacroPage page)
    {
        if (_macroPage == page)
        {
            _macroPage = null;
        }
    }

    // ---- A trial ----

    /// <summary>What a trial has done is on the sheet, and nothing else has been done since.</summary>
    public bool IsTrial => _trial is { } t && Book.History.Position == t.Position;

    public string? TrialText => IsTrial ? Loc.F("Macro_Trial", _trial!.Value.Name) : null;

    private void ForgetTrial()
    {
        if (_trial is not null)
        {
            _trial = null;
            TellTrial();
        }
    }

    private void TellTrial()
    {
        Raise(nameof(IsTrial));
        Raise(nameof(TrialText));
        CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>Takes back what the trial has done, and goes on with the text.</summary>
    private void EndTrial()
    {
        if (_trial is not { } trial || Shell.HasDialog || Shell.IsBusy || !FinishTyping())
        {
            return;
        }
        if (!IsTrial)
        {
            // What was just being typed has gone into the sheet.
            ForgetTrial();
            Shell.ShowToast(Loc.Get("Macro_TrialOver"));
            return;
        }
        _trial = null;
        Book.History.Undo();
        TellTrial();
        if (Book.Sheets.Contains(trial.Sheet) && trial.Sheet.State == SheetState.Visible)
        {
            Show(trial.Sheet);
        }
        _macroPage = trial.Page;
        Shell.Show(trial.Page);
        trial.Page.Resume();
    }

    // ---- Running ----

    /// <summary>What a message of the macro language says.</summary>
    internal string Explain(MacroProblem problem, Exception? cause) => problem.Key switch
    {
        "macro.stop.refused" when cause is not null => Reason(cause),
        "macro.stop.other" when cause is not null => Reason(cause),
        _ => Loc.F(problem.Key, problem.Args),
    };

    /// <summary>
    /// Runs a macro. One that was not written at this computer, or that plays a recording which was not made here, only runs
    /// after the user has agreed.
    /// </summary>
    /// <param name="stored">The macro.</param>
    /// <param name="page">The page it is tried from; null when it is run from the sheet.</param>
    internal async Task RunMacroAsync(StoredRecording stored, MacroPage? page)
    {
        if (Shell.HasDialog || Shell.IsBusy || _isPlaying || stored.Macro is not { } macro || IsOnlyForOne())
        {
            return;
        }
        var program = MacroProgram.Read(macro.Text, macro.Language, Book);
        if (program.Problems is [var wrong, ..])
        {
            if (page is not null)
            {
                page.GoTo(wrong);
                Shell.ShowToast(Loc.F("Macro_TryWrong", wrong.Line + 1));
            }
            else if (await Shell.AskAsync(Loc.Get("Macro_WrongTitle"), Loc.F("Macro_WrongText", wrong.Line + 1, Explain(wrong, null)), [Loc.Get("Macro_FailedLook")], Loc.Get("Common_Ok")) == 0)
            {
                WriteMacro(stored, wrong);
            }
            return;
        }
        if (!program.CanRun)
        {
            Shell.ShowToast(Loc.Get("Macro_Empty"));
            return;
        }
        // The recordings it plays are part of what it does.
        var foreign = program.Plays.Select(name => Book.Recordings.FirstOrDefault(r => string.Equals(r.Name, name, StringComparison.CurrentCultureIgnoreCase))?.Recording?.Digest).Prepend(macro.Digest)
            .OfType<string>().Distinct().Where(d => !SheetsModule.Trusts(d)).ToList();
        if (foreign.Count > 0)
        {
            var text = Loc.F("Macro_AskText", stored.Name);
            if (program.Plays.Where(name => Book.Recordings.Any(r => string.Equals(r.Name, name, StringComparison.CurrentCultureIgnoreCase) && r.Recording is { } played && foreign.Contains(played.Digest))).Distinct(StringComparer.CurrentCultureIgnoreCase).ToList() is { Count: > 0 } plays)
            {
                // The answer is about these as well.
                text += "\n\n" + Loc.F("Macro_AskPlays", string.Join(", ", plays.Take(10)) + (plays.Count > 10 ? "…" : ""));
            }
            var answer = await ConsentAsync(Loc.Get("Macro_AskTitle"), text, page is null, "Macro_AskLook");
            if (answer == 1)
            {
                WriteMacro(stored);
            }
            if (answer != 0)
            {
                return;
            }
            foreign.ForEach(d => SheetsModule.Trust(d));
            page?.BecomeKnown();
        }
        await RunAsync(stored, program, page);
    }

    private async Task RunAsync(StoredRecording stored, MacroProgram program, MacroPage? page)
    {
        var before = _sheet;
        MacroRunner runner;
        try
        {
            runner = new MacroRunner(Editor, program, _sheet, Place.Areas, Editor.Layout);
        }
        catch (EditRefusedException e)
        {
            Refuse(e);
            return;
        }
        MacroStoppedException? failed = null;
        bool finished = false, changed = false;
        var cursor = Mouse.OverrideCursor;
        Mouse.OverrideCursor = Cursors.AppStarting;
        _isPlaying = true;
        _interrupt = runner.Cancel;
        try
        {
            finished = await InPiecesAsync(() => runner.Work(TimeSpan.FromMilliseconds(60)), () => Loc.F("Macro_Busy", stored.Name));
            changed = finished && runner.Finish();
        }
        catch (MacroStoppedException e)
        {
            failed = e;
        }
        finally
        {
            // Nothing happens here when it has been finished.
            runner.Cancel();
            _isPlaying = false;
            _interrupt = null;
            Mouse.OverrideCursor = cursor;
            CatchUp();
        }
        if (failed is not null)
        {
            var why = Explain(failed.Problem, failed.InnerException);
            if (page is not null)
            {
                page.ShowFailure(failed.Problem, why);
            }
            else if (await Shell.AskAsync(Loc.Get("Macro_FailedTitle"), Loc.F("Macro_FailedText", failed.Problem.Line + 1, why), [Loc.Get("Macro_FailedLook")], Loc.Get("Common_Ok")) == 0)
            {
                WriteMacro(stored, failed.Problem);
            }
            return;
        }
        if (!finished)
        {
            Shell.ShowToast(Loc.Get("Macro_Stopped"));
            return;
        }
        if (changed)
        {
            if (page is not null)
            {
                Shell.Home();
            }
            if (runner.LastSheet is { State: SheetState.Visible } last)
            {
                Show(last);
            }
            GrowColumns([.. runner.Touched.Where(t => t.Sheet == _sheet).Select(t => t.Area)]);
            MakeWay(Editor.TakeStood());
            if (page is not null)
            {
                _trial = (page, Book.History.Position, before, stored.Name);
                TellTrial();
            }
        }
        if (runner.Messages.Count > 0)
        {
            await Shell.TellAsync(stored.Name, string.Join("\n", runner.Messages));
        }
        if (page is null || !changed)
        {
            Shell.ShowToast(changed ? Loc.F("Macro_Done", stored.Name) + " " + Loc.Get("Play_Undo") : Loc.F("Macro_Nothing", stored.Name));
        }
        if (page is not null && !changed)
        {
            page.Resume();
        }
    }
}
