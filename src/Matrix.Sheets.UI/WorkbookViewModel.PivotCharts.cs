// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows.Input;
using Matrix.Sheets.Charts;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Model;
using Matrix.Sheets.Pivots;
using Matrix.Sheets.UI.Grid;
using Matrix.Sheets.UI.Panels;

namespace Matrix.Sheets.UI;

/// <summary>A button for a field of the pivot table a chart shows.</summary>
/// <param name="Text">What stands on it.</param>
/// <param name="Spoken">What it says to those who cannot see that something is left out.</param>
public sealed record LeverItem(string Text, string Spoken, bool IsFiltered, ICommand Command)
{
    public string Glyph => char.ConvertFromUtf32(IsFiltered ? 0xE71C : 0xE70D);

    public override string ToString() => Spoken;
}

/// <summary>Charts that show a pivot table, and choosing what both of them show.</summary>
public sealed partial class WorkbookViewModel
{
    /// <summary>A chart of the pivot table at the active cell.</summary>
    public ICommand PivotChartCommand { get; private set; } = null!;

    /// <summary>What the pivot table at the active cell, or that of the chosen chart, is to show.</summary>
    public ICommand PivotChooseCommand { get; private set; } = null!;

    private void MakePivotChartCommands()
    {
        PivotChartCommand = new RelayCommand(() => Open(new NewChartPanel(this)), () => CurrentPivot is { IsUnderstood: true });
        PivotChooseCommand = new RelayCommand(() =>
        {
            if (CurrentChart?.Chart is { Chart.Pivot: { } shown })
            {
                Open(new PivotChoicePanel(this, shown, null, CurrentChart));
            }
            else if (CurrentPivot is { } table)
            {
                Open(new PivotChoicePanel(this, table, null, null));
            }
        }, () => CurrentChart?.Chart is { Chart.Pivot.IsUnderstood: true } || CurrentPivot is { IsUnderstood: true });
    }

    /// <summary>A button on a chart has been pressed: the panel beside it offers what can be chosen.</summary>
    /// <param name="lever">Which of its fields; below zero for all of them.</param>
    internal void OpenLever(PictureInfo picture, int lever)
    {
        if (FinishTyping() && picture.Chart is { } chart)
        {
            if (_sheet.IsWorksheet)
            {
                ChoosePicture(picture);
            }
            OpenLever(chart, lever);
        }
    }

    private void OpenLever(ChartInfo chart, int lever)
    {
        if (chart is { Chart.Pivot: { } table, Levers.Count: > 0 })
        {
            Open(new PivotChoicePanel(this, table, chart.Levers.ElementAtOrDefault(lever)?.Field, CurrentChart));
        }
    }

    /// <summary>The buttons of a chart that stands outside the sheet: enlarged, or on a sheet of its own.</summary>
    /// <param name="before">What has to be done first.</param>
    internal IReadOnlyList<LeverItem> LeversOf(PictureInfo? picture, Action? before = null) => picture?.Chart is not { } chart ? [] :
        [.. chart.Levers.Select((l, i) => new LeverItem(l.Field, LeverBar.Say(l), l.IsFiltered, new RelayCommand(() =>
        {
            before?.Invoke();
            OpenLever(picture, i);
        })))];

    /// <summary>Makes a chart of a pivot table beside it, and chooses it.</summary>
    internal bool AddPivotChart(PivotTable table, ChartForm form, string? title)
    {
        var index = -1;
        var place = SheetView.Grid.Room.PlaceOf(FreePlace(table.Full));
        return Do(() => index = Editor.AddPivotChart(table, form, title, place)) && ShowNewChart(index);
    }

    /// <summary>A table that has grown may have gone under its own chart. One that stood clear of it before goes beside it, in the same step; one that has been laid over the table stays there.</summary>
    /// <param name="tables">All that have been worked out, on whichever sheets, and where they were before.</param>
    private void MakeWay(IReadOnlyList<(PivotTable Table, Area Was)> tables)
    {
        if (_view is null || !Book.History.CanUndo)
        {
            return;
        }
        foreach (var (table, was) in tables.Where(t => !t.Was.Contains(t.Table.Full)))
        {
            var sheet = table.Sheet;
            if (sheet != _sheet && WiderOn(sheet, new Metrics(sheet, 1, 1, _view.Grid.Texts), [table.Full], null) is { Count: > 0 } wider)
            {
                // Those in front have been looked at already.
                Book.History.Extend(() =>
                {
                    foreach (var (c, w) in wider)
                    {
                        Editor.SetWidth(sheet, c, c, w, custom: false);
                    }
                });
            }
            MakeWay(table, was);
        }
    }

    private void MakeWay(PivotTable table, Area was)
    {
        var (sheet, room) = (table.Sheet, SheetView.Grid.RoomOf(table.Sheet));
        bool Lies(PictureInfo p, Area on) => room.PlaceOf(room.RectOf(p.Drawing)) is var at && on.Intersect(new Area(at.From.Row, at.From.Col, at.To.Row, at.To.Col)) is not null;
        foreach (var index in PicturesOf(sheet).Where(p => p.Chart?.Chart.Pivot?.Part == table.Part && !Lies(p, was) && Lies(p, table.Full)).Select(p => p.Drawing.Index).ToList())
        {
            var chart = PicturesOf(sheet).First(p => p.Drawing.Index == index);
            var place = room.PlaceOf(FreePlace(table.Full, chart, sheet));
            try
            {
                Book.History.Extend(() => Editor.PlaceDrawing(sheet, chart.Drawing, place, false, byItself: true));
            }
            catch (EditRefusedException)
            {
                // On a protected sheet it stays where it is.
            }
        }
    }

    /// <summary>To a pivot table and the panel with everything about it. One on a hidden sheet cannot be gone to: that is told.</summary>
    internal void OpenTable(PivotTable table)
    {
        if (table.Sheet.State != SheetState.Visible)
        {
            Shell.ShowToast(Loc.F("Lever_HiddenSheet", table.Sheet.Name));
            return;
        }
        Show(table.Sheet);
        ChoosePicture(null);
        if (!table.Has(Place.Active.Row, Place.Active.Col))
        {
            Place.Go(table.Body.Row1, table.Body.Col1);
        }
        Open(new PivotPanel(this));
    }

    /// <summary>After an edit of a table from the panel of its chart: columns that fit, a chart that is not in the way, and what there is to say.</summary>
    internal void AfterPivot(PivotDone done)
    {
        WidenFor([done.Table.Part]);
        TellOfPivot(done, null);
    }

    /// <summary>The chart that is made together with a pivot table: both are one step.</summary>
    internal void AddChartWith(PivotTable table)
    {
        var place = SheetView.Grid.Room.PlaceOf(FreePlace(table.Full));
        try
        {
            Book.History.Extend(() => Editor.AddPivotChart(table, ChartForm.Offered[0], null, place));
        }
        catch (EditRefusedException e)
        {
            Refuse(e);
        }
    }
}
