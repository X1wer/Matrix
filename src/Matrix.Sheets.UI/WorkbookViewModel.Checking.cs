// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows.Input;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI.Panels;

namespace Matrix.Sheets.UI;

/// <summary>Looking whether the numbers are right: cells that look like a slip, formulas in place of their results, and numbers out of other workbooks.</summary>
public sealed partial class WorkbookViewModel
{
    /// <summary>What is wrong with the active cell, and where else there is something like that.</summary>
    public ICommand SuspectsCommand { get; private set; } = null!;

    /// <summary>The active cell is all right as it is.</summary>
    public ICommand QuietCommand { get; private set; } = null!;

    public ICommand ShowFormulasCommand { get; private set; } = null!;

    /// <summary>The other workbooks this one takes numbers from.</summary>
    public ICommand OthersCommand { get; private set; } = null!;

    private void MakeCheckingCommands()
    {
        SuspectsCommand = new RelayCommand(() =>
        {
            var panel = new SuspectPanel(this);
            Open(panel);
            if (Panel == panel)
            {
                panel.Begin();
            }
        }, () => IsWorksheet);
        QuietCommand = new RelayCommand(() =>
        {
            if (ActiveSuspect is { } s)
            {
                Quieten(_sheet, s, true);
            }
        }, () => ActiveSuspect is not null);
        ShowFormulasCommand = new RelayCommand(() => ShowsFormulas = !ShowsFormulas, () => ShowsFormulas || IsWorksheet);
        OthersCommand = new RelayCommand(() => Open(new OthersPanel(this)));
    }

    // ---- Cells that look like a slip ----

    /// <summary>The marks are shown at all.</summary>
    public bool MarksSuspects => SheetsModule.Settings.MarksSuspects;

    internal void MarkSuspects(bool on)
    {
        if (on != MarksSuspects)
        {
            SheetsModule.ChangeSettings(s => s.MarksSuspects = on);
            // Every open workbook follows.
            foreach (var other in Shell.Host.Windows.Select(w => w.ViewModel.Document).OfType<WorkbookViewModel>())
            {
                other.ContentChanged?.Invoke();
            }
        }
    }

    /// <summary>What may be wrong with a cell of the sheet in front, when it is marked.</summary>
    internal Suspect? SuspectAt(int row, int col) => MarksSuspects && IsWorksheet && !Shell.IsAway ? _sheet.Suspects.At(row, col) : null;

    internal Suspect? ActiveSuspect => SuspectAt(Place.Active.Row, Place.Active.Col);

    internal bool Quieten(Sheet sheet, Suspect s, bool isQuiet)
    {
        if (!Do(() => Editor.SetQuiet(sheet, [Area.Of(s.At.Row, s.At.Col)], s.Kind, isQuiet)))
        {
            return false;
        }
        Shell.ShowToast(Loc.F(isQuiet ? "Suspect_QuietNow" : "Suspect_LoudNow", s.At));
        return true;
    }

    // ---- Formulas in place of results ----

    /// <summary>The formulas are shown where their results are otherwise. It is only a way to look at the workbook: nothing in it changes, and it is not saved.</summary>
    public bool ShowsFormulas
    {
        get;
        set
        {
            // Among sheets that are together one sees only the one in front: what is typed goes to all of them, so its content is what should be seen.
            if (value == field || value && (Shell.IsBusy || !FinishTyping() || IsOnlyForOne()))
            {
                return;
            }
            field = value;
            ChoosePicture(null);
            _view?.Grid.ShowOther();
            Raise();
            TellView();
            PlaceChanged?.Invoke();
            Reveal?.Invoke();
        }
    }

    /// <summary>What a cell shows meanwhile; null when that is what it always shows: a value, or the result of a formula that must not be seen.</summary>
    internal string? FormulaShown(Sheet sheet, int row, int col) =>
        sheet.Cells.Get(row, col)?.Formula is not null && Editor.EditText(sheet, row, col) is { Length: > 0 } text ? text : null;

    // ---- Other workbooks ----

    /// <summary>The folder of the file of this workbook; null as long as it has none.</summary>
    internal string? OwnFolder => (Shell.FilePath ?? OpenedFrom) is { } path && Path.IsPathRooted(path) ? Path.GetDirectoryName(path) : null;

    /// <summary>There are formulas that read other workbooks, or were some in the file.</summary>
    public bool HasOthers => !Book.Others.IsEmpty;

    /// <summary>The notice above the sheet tells of them.</summary>
    public bool HasOthersNotice => Notice is not null && HasOthers;

    /// <summary>What has just been read has to fit into its columns.</summary>
    internal void WidenOthers()
    {
        var areas = Book.Calculator.OutsideOn(_sheet).Take(2000).Select(at => Area.Of(at.Row, at.Col)).ToList();
        GrowColumns(areas);
    }
}
