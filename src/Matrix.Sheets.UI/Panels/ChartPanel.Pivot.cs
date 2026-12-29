// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows.Input;
using Matrix.Sheets.Charts;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Model;
using Matrix.Sheets.Pivots;

namespace Matrix.Sheets.UI.Panels;

/// <summary>What the panel says and does when the chart shows a pivot table: which numbers there are is decided in the table, everything else here as for any other chart.</summary>
public sealed partial class ChartPanel
{
    protected override bool IsOfPivot => Chart is { IsTied: true };

    public bool IsTied => IsOfPivot;

    /// <summary>It shows cells, which can be chosen here.</summary>
    public bool IsOfCells => HasChart && !IsTied;

    private PivotTable? Tie => Chart?.Pivot;

    public bool HasTable => Tie is not null;

    /// <summary>Which table it shows; or that it has lost it.</summary>
    public string? TieText => !IsTied ? null : Tie is { } t ? Loc.F(t.IsUnderstood ? "Chart_Tied" : "Chart_TiedStill", t.Sheet.Name, A1.Range(t.Full)) : Loc.Get("Chart_TieLost");

    /// <summary>Why it does not follow the table at the moment.</summary>
    public string? TieProblem => Tie is { IsUnderstood: false } t ? Loc.Get("Chart_TieStill") + (Editor.PivotProblem(t) is { } e ? " " + Loc.F(e.Key, e.Args) : "") : null;

    public IReadOnlyList<LeverItem> Levers { get; private set; } = [];

    public bool HasLevers => Levers.Count > 0;

    /// <summary>The buttons stand on the chart as well.</summary>
    public bool HasButtons
    {
        get => Chart is { Buttons: var b } && (b.Filters || b.Points || b.Series);
        set
        {
            if (value != HasButtons)
            {
                Change((s, d) => Editor.SetChartButtons(s, d, value));
            }
        }
    }

    /// <summary>A pie shows one series only, and of a table that is always the first one.</summary>
    public string? TiePie => IsTied && Chart!.Groups[0].Kind == ChartKind.Pie && _info?.Chart is { Data.Series: { Count: > 1 } series } ? Loc.F("Chart_TiedPie", series[0].Name) : null;

    public ICommand TableCommand => field ??= new RelayCommand(() =>
    {
        if (Tie is { } t)
        {
            Book.OpenTable(t);
        }
    }, () => Tie is not null);

    /// <summary>What goes down goes across, and the other way round; in the table as well, for the two always show the same.</summary>
    public ICommand TurnTableCommand => field ??= new RelayCommand(() =>
    {
        PivotDone? done = null;
        var table = Tie!;
        Change((_, _) =>
        {
            var plan = Editor.PlanOf(table, Editor.SourceOf(table), out var why) ?? throw why!;
            done = Editor.ChangePivot(table, plan with { Rows = plan.Columns, Columns = plan.Rows });
        });
        if (done is not null)
        {
            Book.AfterPivot(done);
        }
    }, () => CanTurnTable);

    public bool CanTurnTable { get; private set; }

    private void ReadTie()
    {
        var all = Tie is { IsUnderstood: true } table ? Editor.LeversOf(table) : [];
        Levers = [.. all.Select(l => new LeverItem(l.Field + (l.IsFiltered ? " " + Loc.Get("Pivot_Filtered") : ""), Grid.LeverBar.Say(l), l.IsFiltered, new RelayCommand(() => Book.Open(new PivotChoicePanel(Book, Tie!, l.Field, _info)))))];
        CanTurnTable = all.Any(l => l.Place == PivotLeverPlace.Across) && all.Any(l => l.Place == PivotLeverPlace.Down);
    }
}
