// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO;
using System.Windows;
using Matrix.Sheets.UI.Writing;
using Matrix.Sheets.Vba;
using Matrix.Sheets.Vba.Run;

namespace Matrix.Sheets.UI;

/// <summary>
/// A macro that wants another workbook. It only gets one that is open already, that it calls by its name, and that the user has lent to the macros of this file: who has agreed to the
/// macros of one file has not given away what is in the window beside it. That is kept as long as both are open, and nowhere else.
/// </summary>
public sealed partial class WorkbookViewModel
{
    /// <summary>A workbook the macros of this one may use.</summary>
    private sealed record Lent(WorkbookViewModel Other, string Name, bool MayWrite);

    private readonly List<Lent> _lent = [];

    /// <summary>What a macro is told as the name of the workbook, and calls another one by: that of the file, as the title of the window has it.</summary>
    internal string NameForMacros => Shell.FilePath is { } path ? Path.GetFileName(path) : ((Matrix.Shell.IDocument)this).SuggestedName;

    /// <summary>The names of the workbooks the user has lent to the macros of this one.</summary>
    internal IReadOnlyList<string> LentNames
    {
        get
        {
            _lent.RemoveAll(l => l.Other._isClosed || l.Name != l.Other.NameForMacros);
            return [.. _lent.Select(l => l.Name)];
        }
    }

    internal void TakeLentBack()
    {
        _lent.Clear();
        StartsChanged?.Invoke();
        Shell.ShowToast(Loc.Get("VbaOther_TakenBack"));
    }

    /// <summary>The macros of another workbook can have this one now: nothing is going on in it.</summary>
    private bool IsFree => !_isClosed && !Shell.HasDialog && !Shell.IsBusy && !Shell.IsAway && !Shell.IsCovered && !_isPlaying && !IsRecording && !IsTogether && !Book.History.IsRunning && !Shell.Host.IsPicking && FinishTyping();

    /// <summary>Somebody is typing in it just now: nothing is taken out of their hands.</summary>
    private bool IsInUse => IsTyping && _view is not null && Window.GetWindow(_view) is { IsActive: true } || DateTime.UtcNow - Shell.LastInput < TimeSpan.FromSeconds(IsTyping ? 2 : 0.7);

    /// <summary>Gives the macro the workbook it has asked for, once the user has agreed; false when it is to be stopped.</summary>
    private async Task<bool> LendAsync(VbaRunner runner, string macro, List<Lent> lent, Series? series)
    {
        var name = runner.Wish!.Name;
        List<WorkbookViewModel> Open() => [.. Shell.Host.Windows.Select(w => w.ViewModel.Document).OfType<WorkbookViewModel>().Where(o => o != this && !o._isClosed && o.NameForMacros.Equals(name, StringComparison.OrdinalIgnoreCase))];
        switch (Open())
        {
            case []:
                // As in Excel, where it is not open either.
                runner.HasNone();
                return true;
            case [_, _, ..]:
                Follow(runner);
                await Shell.TellAsync(Loc.Get("VbaOther_TwoTitle"), Loc.F("VbaOther_TwoText", name));
                return false;
            case var open:
                var other = open[0];
                _ = LentNames;
                if (_lent.Find(l => l.Other == other) is not { } one)
                {
                    Follow(runner);
                    var text = Loc.F("VbaOther_Text", NameForMacros, macro, other.NameForMacros);
                    if (other.SelfStarts?.HearsChanges == true)
                    {
                        text += "\n\n" + Loc.F("VbaOther_Events", other.NameForMacros);
                    }
                    if (Vba?.Verdict == VbaVerdict.Alarm)
                    {
                        text += "\n\n" + Loc.Get("Vba_AskAlarm");
                    }
                    var (answer, _) = await Shell.AskAsync(new DialogQuestion(Loc.F("VbaOther_Title", other.NameForMacros), text, [Loc.Get("VbaOther_Read"), Loc.Get("VbaOther_Write")], Loc.Get("VbaOther_No"), null) { Usual = -1 });
                    if (answer is not (0 or 1) || runner.IsOver)
                    {
                        return false;
                    }
                    one = new Lent(other, other.NameForMacros, answer == 1);
                    if (Open() is [var still] && still == other)
                    {
                        _lent.Add(one);
                        StartsChanged?.Invoke();
                    }
                }
                if (series?.Held.Exists(l => l.Other == other) == true && !other._isClosed)
                {
                    // One of the macros before has had it, and it has been kept for those that follow.
                    runner.Give(other.Editor, other.NameForMacros, other._sheet, other.Place.Areas, one.MayWrite);
                    lent.Add(one);
                    return true;
                }
                if (!await Shell.WaitForAsync(() => other._isClosed || !other.IsInUse, Loc.F("VbaOther_Waits", other.NameForMacros)))
                {
                    return false;
                }
                // What was entered there last comes to its end first. When that waits for this workbook, it never would.
                var settled = other.SettleAsync();
                ShellHost.Watch(settled);
                _waitsFor = other;
                try
                {
                    if (!await Shell.WaitForAsync(() => settled.IsCompleted || other._isClosed || WaitsForThis(other), Loc.F("VbaOther_Waits", other.NameForMacros)))
                    {
                        return false;
                    }
                }
                finally
                {
                    _waitsFor = null;
                }
                if (runner.IsOver)
                {
                    return false;
                }
                if (Open() is not [var there] || there != other || !settled.IsCompleted || !other.IsFree)
                {
                    await Shell.TellAsync(Loc.Get("VbaOther_BusyTitle"), Loc.F("VbaOther_BusyText", other.NameForMacros));
                    return false;
                }
                other._isPlaying = true;
                other.Shell.ShowToast("");
                other._interrupt = Interrupt;
                other.Shell.Cover = new LentCover(Loc.F(one.MayWrite ? "VbaOther_Cover" : "VbaOther_CoverRead", NameForMacros, macro), StopFromElsewhere);
                lent.Add(one);
                series?.Held.Add(one);
                series?.Uses(other);
                other._heldForm = other.Shell.Page is Matrix.Shell.Forms.RecordPage form ? (form, form.Session.Mark()) : null;
                runner.Give(other.Editor, other.NameForMacros, other._sheet, other.Place.Areas, one.MayWrite);
                return true;
        }
    }

    /// <summary>The macro is to be stopped by a button in the window of another workbook, whatever it is waiting for in this one.</summary>
    private void StopFromElsewhere()
    {
        if (Shell.Dialog is { } question)
        {
            (question.StopCommand ?? question.CloseCommand).Execute(null);
        }
        else if (Shell.StopCommand is { } stop)
        {
            stop.Execute(null);
        }
        else
        {
            _stage?.Stop();
        }
    }

    /// <summary>The workbook a macro of this one is waiting for.</summary>
    private WorkbookViewModel? _waitsFor;

    private bool WaitsForThis(WorkbookViewModel other)
    {
        for (var next = other._waitsFor; next is not null; next = next._waitsFor)
        {
            if (next == this)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>The form that was in front when a macro of another workbook got this one, and what stood in its record.</summary>
    private (Matrix.Shell.Forms.RecordPage Page, (IReadOnlyList<string> Values, int Count)? Mark)? _heldForm;

    /// <summary>The macro is over: the other workbooks belong to the user again.</summary>
    private static void GiveBack(List<Lent> lent)
    {
        foreach (var (other, _, _) in lent)
        {
            (other._isPlaying, other._interrupt) = (false, null);
            other._isGivenBack = true;
            other.Shell.Cover = null;
            other._isGivenBack = false;
            if (!other._isClosed)
            {
                other.CatchUp();
                if (other._heldForm is var (page, mark) && other.Shell.Page == page && !page.Session.Follow(mark))
                {
                    other.Shell.ShowToast(Loc.Get("VbaSelf_OtherRecord"));
                    other._isOtherRecord = true;
                }
            }
            other._heldForm = null;
        }
    }

    /// <summary>The form shows somebody else since the macro has had this workbook: nothing that is said afterwards may hide that.</summary>
    private bool _isOtherRecord;

    /// <summary>A macro of this workbook has changed another one, which says so.</summary>
    private void SayChanged(WorkbookViewModel other, string name)
    {
        other.Shell.ShowToast((other._isOtherRecord ? Loc.Get("VbaSelf_OtherRecord") + " " : "") + Loc.F("VbaOther_Changed", NameForMacros, name) + " " + Loc.Get("Play_Undo"));
        other._isOtherRecord = false;
    }

    /// <summary>The window is not the one the user is working in: it must not come to the front by taking the keyboard.</summary>
    private bool _isGivenBack;
}
