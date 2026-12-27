// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows.Input;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI.Panels;

namespace Matrix.Sheets.UI;

/// <summary>Filling after an example, lists of one's own, and spelling.</summary>
public sealed partial class WorkbookViewModel
{
    /// <summary>Fills the column of the active cell after the examples in it, at once.</summary>
    public ICommand FlashCommand { get; private set; } = null!;

    public ICommand FlashPanelCommand { get; private set; } = null!;

    public ICommand OwnListsCommand { get; private set; } = null!;

    public ICommand SpellingCommand { get; private set; } = null!;

    private void MakeWordCommands()
    {
        FlashCommand = new RelayCommand(() => FillByExample(), () => IsWorksheet);
        FlashPanelCommand = new RelayCommand(() => Open(new FlashPanel(this)), () => IsWorksheet);
        OwnListsCommand = new RelayCommand(() => Open(new OwnListsPanel(this)), () => IsWorksheet);
        SpellingCommand = new RelayCommand(() => Open(new SpellingPanel(this)), () => IsWorksheet);
        TakeOwnLists();
    }

    /// <summary>Lists made in another window count at once, too.</summary>
    internal void TakeOwnLists() => Editor.OwnLists = [.. SheetsModule.Settings.FillLists.Select(l => l.Split('\n')).Where(l => l.Length > 1)];

    /// <summary>What the last filling has put into a column: as long as it is there unchanged, it is no example.</summary>
    private (Sheet Sheet, int Column, Dictionary<int, string> Rows)? _flashed;

    internal IReadOnlyDictionary<int, string>? FlashedIn(Sheet sheet, int column) => _flashed is { } f && f.Sheet == sheet && f.Column == column ? f.Rows : null;

    /// <summary>Fills by example; when that cannot be, the reason is told below the sheet.</summary>
    internal ExamplePlan? FillByExample()
    {
        if (!FinishTyping())
        {
            return null;
        }
        ExamplePlan? plan = null;
        // After Enter the cell below the example is the active one: it is the same column.
        var at = Place.Active;
        var known = FlashedIn(Sheet, at.Col);
        if (!Do(() => plan = Editor.FillByExample(Sheet, at, known)) || plan is null)
        {
            return null;
        }
        var rows = known is null ? [] : new Dictionary<int, string>(known.Where(k => Editor.Shown(Sheet, k.Key, at.Col) == k.Value));
        foreach (var (row, _) in plan.Rows)
        {
            rows[row] = Editor.Shown(Sheet, row, at.Col);
        }
        _flashed = (Sheet, at.Col, rows);
        Shell.ShowToast(plan.Missing > 0 ? Loc.F("Flash_DoneSome", plan.Rows.Count, plan.Missing) : Loc.F("Flash_Done", plan.Rows.Count));
        return plan;
    }
}
