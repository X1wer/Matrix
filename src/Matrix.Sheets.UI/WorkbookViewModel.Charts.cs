// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Input;
using Matrix.Common.Platform;
using Matrix.Sheets.Charts;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI.Charts;
using Matrix.Sheets.UI.Grid;
using Matrix.Sheets.UI.Panels;

namespace Matrix.Sheets.UI;

/// <summary>Making charts, changing them and saving them as pictures.</summary>
public sealed partial class WorkbookViewModel
{
    /// <summary>The size a new chart gets: its words can be read, and there is room for the list beside it.</summary>
    private static readonly Size NewChart = new(560, 340);

    /// <summary>The button above the sheet: the chosen chart is changed, otherwise a new one is made.</summary>
    public ICommand ChartCommand { get; private set; } = null!;

    public ICommand NewChartCommand { get; private set; } = null!;

    public ICommand EditChartCommand { get; private set; } = null!;

    public ICommand SaveChartCommand { get; private set; } = null!;

    private void MakeChartCommands()
    {
        NewChartCommand = new RelayCommand(() => Open(new NewChartPanel(this)), () => IsWorksheet);
        EditChartCommand = new RelayCommand(() => Open(new ChartPanel(this)), () => CurrentChart is not null);
        ChartCommand = new RelayCommand(() => (CurrentChart is null ? NewChartCommand : EditChartCommand).Execute(null), () => IsWorksheet || CurrentChart is not null);
        SaveChartCommand = new RelayCommand(() =>
        {
            // First what is being typed, a new title perhaps: the picture shows the chart with it.
            if (FinishTyping() && CurrentChart is { } chart)
            {
                SaveChart(chart);
            }
        }, () => CurrentChart is not null);
    }

    /// <summary>The chart that has been clicked, or the one the sheet consists of.</summary>
    public PictureInfo? CurrentChart => _sheet.IsWorksheet ? ChosenPicture is { Chart: not null } chosen ? chosen : null : PicturesOf(_sheet).FirstOrDefault(p => p.Chart is not null);

    /// <summary>Makes a chart, lays it beside its data and chooses it.</summary>
    internal bool AddChart(ChartForm form, ChartSource source, string? title)
    {
        var index = -1;
        if (!Do(() => index = Editor.AddChart(Sheet, form, source, title, SheetView.Grid.Room.PlaceOf(FreePlace(source)))))
        {
            return false;
        }
        ChoosePicture(PicturesOf(_sheet).FirstOrDefault(p => p.Drawing.Index == index));
        ShowWhole();
        if (SheetView.IsCovered)
        {
            // The panel would hide what has just been made.
            ClosePanel();
        }
        else
        {
            Open(new ChartPanel(this));
        }
        return true;
    }

    /// <summary>Beside the data if there is nothing there, otherwise beside everything or below the data, whichever is nearer.</summary>
    private Rect FreePlace(ChartSource source)
    {
        const double Gap = 16;
        var room = SheetView.Grid.Room;
        var others = PicturesOf(_sheet).Select(p => room.RectOf(p.Drawing)).ToList();
        var (around, used) = (source.Around, _sheet.UsedArea);
        bool IsFree(Rect r)
        {
            var place = room.PlaceOf(r);
            for (var row = place.From.Row; row <= Math.Min(place.To.Row, used.Row2); row++)
            {
                for (var col = place.From.Col; col <= Math.Min(place.To.Col, used.Col2); col++)
                {
                    if (!_sheet.IsFreeAt(row, col))
                    {
                        return false;
                    }
                }
            }
            return !others.Exists(o => o.IntersectsWith(r));
        }
        Rect At(int row, int col, double right, double down) => new(room.At(row, col) + new Vector(right, down), NewChart);
        Rect beside = At(around.Row1, around.Col2 + 1, Gap, 0), below = At(around.Row2 + 1, around.Col1, 0, Gap), end = At(around.Row1, used.Col2 + 1, Gap, 0);
        // Past a few more columns it can still be seen together with its data.
        Rect[] places = end.X - beside.X < 400 ? [beside, end, below] : [beside, below, end];
        foreach (var r in places)
        {
            if (IsFree(r))
            {
                return r;
            }
        }
        // Below the charts that are beside the data already.
        var last = end;
        while (others.Exists(o => o.IntersectsWith(last)))
        {
            last.Y = others.Where(o => o.IntersectsWith(last)).Max(o => o.Bottom) + Gap;
        }
        return last;
    }

    /// <summary>Scrolls until the chosen drawing can be seen as a whole, if there is room for that.</summary>
    private void ShowWhole()
    {
        if (ChosenPicture is not { } p || _view is null)
        {
            return;
        }
        _view.UpdateLayout();
        if (_view.Grid.RectOf(p) is not { } r || r.Right > _view.Grid.ActualWidth || r.Bottom > _view.Grid.ActualHeight)
        {
            _view.Grid.ScrollTo(p.Drawing.From.Row, p.Drawing.From.Col);
        }
    }

    /// <summary>The size of a chart; one that is a sheet of its own has the usual one.</summary>
    private Size NaturalOf(PictureInfo chart) => _sheet.IsWorksheet && SizeOf(chart) is { Width: > 1, Height: > 1 } size ? size : ChartView.Usual;

    /// <summary>Saves a chart as a picture the user can put into a letter or send.</summary>
    internal void SaveChart(PictureInfo chart)
    {
        var folder = Shell.FilePath is { } own ? Path.GetDirectoryName(own)! : Shell.Host.Paths.Documents;
        var name = chart.Label.ReplaceLineEndings(" ");
        name = (name.Length > 60 ? name[..60] : name).Trim(' ', '.');
        var free = AppPaths.FreeName(folder, name.Length > 0 ? name : Loc.Get("Grid_Kind_Chart"), ".png");
        if (Shell.Host.Picker.Save(Loc.Get("Chart_PictureFile") + " (*.png)|*.png", 1, folder, Path.GetFileName(free)) is not { } path)
        {
            return;
        }
        if (!path.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
        {
            path += ".png";
        }
        try
        {
            File.WriteAllBytes(path, ChartImage.Png(chart.Chart!, NaturalOf(chart)));
            Shell.ShowToast(Loc.F("Chart_Saved", Path.GetFileName(path)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Shell.ShowToast(Loc.F("Chart_NotSaved", Path.GetFileName(path)));
        }
    }

    /// <summary>Puts a chart on the clipboard as a picture.</summary>
    private void CopyChart(PictureInfo chart)
    {
        var isDone = Shell.Host.Clipboard.SetPicture(ChartImage.Png(chart.Chart!, NaturalOf(chart)));
        if (isDone)
        {
            ForgetCopy();
        }
        Shell.ShowToast(Loc.Get(isDone ? "Chart_Copied" : "Copy_Held"));
    }
}
