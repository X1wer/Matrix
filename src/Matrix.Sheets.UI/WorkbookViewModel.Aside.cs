// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using System.Windows.Input;
using Matrix.Common.Editing;
using Matrix.Sheets.UI.Grid;

namespace Matrix.Sheets.UI;

/// <summary>
/// Edits of large workbooks are done on another thread, so that the window does not stop. Small ones are done where they always were: they are over
/// before anybody could notice.
/// </summary>
public sealed partial class WorkbookViewModel
{
    /// <summary>An edit that took so long (in milliseconds) shows that the next one may as well: a few rows with heavy formulas are enough for that.</summary>
    private const int Noticed = 300;

    /// <summary>Every edit goes the way of the long ones: for tests, which would need a million rows for each of them otherwise.</summary>
    public static bool AlwaysAside { get; set; } = Environment.GetEnvironmentVariable("MATRIX_ASIDE") == "1";

    private bool _isSlow;

    /// <summary>What texts are measured with; looked up before an edit begins, because the thread that does it cannot ask the window.</summary>
    private TextMaker? _texts;

    /// <summary>
    /// The window may go on by itself meanwhile. Not while something else is waited for (a file is being saved: there is one notice at a time), and not while a question, a window of a macro
    /// or a macro itself could go on in the middle of it: they change the workbook, too.
    /// </summary>
    private bool MayGoAside => !Shell.IsBusy && !Shell.HasDialog && !Shell.IsCovered && !_isPlaying;

    /// <param name="cells">So many cells are about to be written.</param>
    private bool MayTakeLong(long cells) =>
        AlwaysAside || _isSlow || cells > Matrix.Sheets.Model.Workbook.Many || Place.Areas.Sum(a => a.Count) > Matrix.Sheets.Model.Workbook.Many || Book.IsLarge;

    /// <summary>
    /// Changes the workbook, here or on another thread, whichever is better, and is done when this returns. There is no difference for the caller, except that
    /// what is done must not touch the window: see <see cref="ShellViewModel.OnScreen"/>.
    /// </summary>
    /// <param name="work">What is done.</param>
    /// <param name="text">What it is called while it goes on; null for the name of its step.</param>
    /// <param name="canStop">It is one step, and can be called off until that is finished.</param>
    /// <param name="cells">So many cells are about to be written.</param>
    /// <param name="patience">How long the window waits without a word; null for the usual time.</param>
    /// <exception cref="CalledOffException">The user has called it off.</exception>
    private T Work<T>(Func<T> work, string? text = null, bool canStop = true, long cells = 0, int? patience = null)
    {
        if (ShellViewModel.IsAside)
        {
            // A part of something that is being done there already.
            return work();
        }
        if (Shell.IsAway)
        {
            // Nobody may get as far as this: two threads would change the workbook at once.
            throw new InvalidOperationException("The workbook is being changed already.");
        }
        if (!MayGoAside || !MayTakeLong(cells))
        {
            var clock = Stopwatch.StartNew();
            var done = work();
            _isSlow |= clock.ElapsedMilliseconds > Noticed;
            return done;
        }
        _texts = _view is null ? null : SheetView.Grid.Texts;
        var last = Book.History.LastNumber;
        var result = Shell.Aside(() => Held(work), sign => Tell(sign, text, canStop), canStop, patience, CatchUpUnlessPlaying);
        if (Book.History.Next(false) is { } step && step.Number > last)
        {
            // A list of a million rows may have become a short one by it.
            step.IsLong = true;
        }
        return result;
    }

    /// <summary>
    /// Finds something out for a panel, which changes nothing: a list of a million rows is gone through on another thread, too. When the user calls it off, the
    /// panel is closed, because it has nothing to show.
    /// </summary>
    /// <param name="question">What is asked. It must not touch the window.</param>
    /// <param name="patience">How long the window waits without a word.</param>
    /// <returns>The answer; "default" when it was called off.</returns>
    internal T? FindOut<T>(Func<T> question, int? patience = null)
    {
        if (Shell.IsAway && !ShellViewModel.IsAside || _isOff)
        {
            return default;
        }
        try
        {
            return Work(question, Loc.Get("Busy_Look"), patience: patience);
        }
        catch (CalledOffException)
        {
            Shell.ShowToast(Loc.Get("Busy_LookOff"));
            // Whatever the panel was about to do with the answer is not done either: it may have more questions, or an edit to begin.
            _isOff = true;
            SheetView.Dispatcher.BeginInvoke(() =>
            {
                _isOff = false;
                ClosePanel();
            });
            return default;
        }
    }

    /// <summary>The user has called off a question of a panel, and what has asked it is not through yet.</summary>
    private bool _isOff;

    /// <summary>The workbook belongs to this thread alone as long as the work goes on.</summary>
    private T Held<T>(Func<T> work)
    {
        // Whoever is reading it (a copy for the worst case is being made) comes to an end first.
        Book.History.BeforeChanging();
        Book.Hold();
        try
        {
            return work();
        }
        finally
        {
            Book.LetGo();
        }
    }

    private void CatchUpUnlessPlaying()
    {
        if (!_isPlaying)
        {
            CatchUp();
        }
    }

    /// <summary>What is said while something goes on. It is asked for by the window, so it looks at nothing but what may be read from there.</summary>
    private string Tell(StopSign sign, string? text, bool canStop)
    {
        if (sign.IsAsked || Book.History.IsTakenBack)
        {
            return Loc.Get("Busy_Back");
        }
        var what = text ?? (Book.History.RunningName is { } name ? Loc.F("Busy_Step", Loc.Get(name)) : Loc.Get("Busy_Edit"));
        return canStop && sign.IsShut ? what + "\n" + Loc.Get("Busy_Results") : what;
    }

    /// <summary>
    /// The pieces of something that goes on for long, with what each of them has to have done before the workbook can be shown. On another thread when
    /// one of them may take long itself.
    /// </summary>
    private Task<bool> InPiecesAsync(Func<bool> piece, Func<string> text)
    {
        if (!MayTakeLong(0))
        {
            return Shell.InPiecesAsync(piece, text, CatchUp);
        }
        _texts = _view is null ? null : SheetView.Grid.Texts;
        // What is told is asked for between two pieces, when the workbook is back.
        return Shell.InPiecesAsync(() => Held(piece), text, CatchUp, aside: true);
    }

    Step? IDocument.Step(bool forward)
    {
        var name = forward ? Book.History.RedoName : Book.History.UndoName;
        return Work(() => forward ? Book.History.Redo() : Book.History.Undo(), name is null ? null : Loc.F(forward ? "Busy_Redo" : "Busy_Undo", Loc.Get(name)), canStop: false, cells: Book.History.Next(forward) is { IsLong: true } ? long.MaxValue : 0);
    }
}
