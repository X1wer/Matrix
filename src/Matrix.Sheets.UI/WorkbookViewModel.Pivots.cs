// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows.Input;
using Matrix.Sheets.Pivots;
using Matrix.Sheets.UI.Panels;

namespace Matrix.Sheets.UI;

/// <summary>Pivot tables: the panel, and working them out anew when their list has changed.</summary>
public sealed partial class WorkbookViewModel
{
    /// <summary>The tables the user has been told of and did not want to refresh.</summary>
    private readonly HashSet<string> _leftOld = [];

    public ICommand PivotCommand { get; private set; } = null!;

    /// <summary>Works out the table at the active cell.</summary>
    public ICommand PivotRefreshCommand { get; private set; } = null!;

    public ICommand PivotDeleteCommand { get; private set; } = null!;

    /// <summary>Works out those of the sheet that show old data.</summary>
    public ICommand RefreshOldCommand { get; private set; } = null!;

    public ICommand LeaveOldCommand { get; private set; } = null!;

    private void MakePivotCommands()
    {
        PivotCommand = new RelayCommand(() => Open(new PivotPanel(this)), () => IsWorksheet);
        PivotRefreshCommand = new RelayCommand(() => RefreshPivots([CurrentPivot!]), () => CurrentPivot is not null);
        PivotDeleteCommand = new RelayCommand(() => DeletePivot(CurrentPivot!), () => CurrentPivot is not null);
        RefreshOldCommand = new RelayCommand(() => RefreshPivots(OldPivots()));
        LeaveOldCommand = new RelayCommand(() =>
        {
            _leftOld.UnionWith(OldPivots().Select(p => p.Part));
            OldPivotText = null;
        });
    }

    public PivotTable? CurrentPivot => IsWorksheet ? _sheet.Pivots.At(Place.Active.Row, Place.Active.Col) : null;

    public bool IsInPivot => CurrentPivot is not null;

    /// <summary>Said above the sheet when a table on it shows data that has changed since.</summary>
    public string? OldPivotText
    {
        get;
        private set => Set(ref field, value);
    }

    private List<PivotTable> OldPivots() => IsWorksheet ? [.. _sheet.Pivots.All.Where(Editor.IsPivotOld)] : [];

    private void CheckPivots() => OldPivotText = IsWorksheet && !_sheet.Pivots.IsEmpty && OldPivots().Any(p => !_leftOld.Contains(p.Part)) ? Loc.Get("Pivot_Old") : null;

    internal void RefreshPivots(IReadOnlyList<PivotTable> tables)
    {
        var grown = 0;
        List<string> unseen = [];
        var sheet = _sheet;
        bool RefreshAll()
        {
            foreach (var part in tables.Select(t => (t.Sheet, t.Part)).ToList())
            {
                // One that shares its data with an earlier one has been worked out with it.
                if (part.Sheet.Pivots.All.FirstOrDefault(p => p.Part == part.Part) is { } table && (tables.Count == 1 || Editor.IsPivotOld(table)))
                {
                    var done = Editor.RefreshPivot(table);
                    grown = Math.Max(grown, done.Grown);
                    unseen.AddRange(done.Unseen);
                    _leftOld.Remove(part.Part);
                }
            }
            return true;
        }
        if (tables.Count == 0 || !Do(() => Book.History.Run("undo.pivotRefresh", () => RefreshAll(), new Sheets.Editing.Editor.Place(sheet, Place.Area))))
        {
            return;
        }
        WidenFor(tables.Select(t => t.Part));
        Panel?.ContentChanged();
        CheckPivots();
        var said = grown > 0 ? Loc.F("Pivot_RefreshedMore", grown) : Loc.Get("Pivot_Refreshed");
        Shell.ShowToast(unseen.Count > 0 ? said + " " + Loc.F("Pivot_Unseen", string.Join(", ", unseen.Distinct().Take(5)) + (unseen.Count > 5 ? "…" : "")) : said);
    }

    /// <summary>Results that have become longer than their columns make them wider, as in any other cell.</summary>
    internal void WidenFor(IEnumerable<string> parts) => GrowColumns([.. _sheet.Pivots.All.Where(p => parts.Contains(p.Part)).Select(p => p.Full)]);

    internal void DeletePivot(PivotTable table)
    {
        if (Do(() => Editor.DeletePivot(table)))
        {
            if (Panel is PivotPanel)
            {
                ClosePanel();
            }
            Shell.ShowToast(Loc.Get("Pivot_Deleted"));
        }
    }
}
