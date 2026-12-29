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

    /// <summary>Small charts in cells: makes them, or changes those of the active cell.</summary>
    public ICommand SparkCommand { get; private set; } = null!;

    public ICommand DeleteSparkCommand { get; private set; } = null!;

    /// <summary>Pastes a copied chart as its picture, which stays as it is whatever becomes of the numbers.</summary>
    public ICommand PastePictureCommand { get; private set; } = null!;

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
        SparkCommand = new RelayCommand(() => Open(new SparkPanel(this)), () => IsWorksheet);
        DeleteSparkCommand = new RelayCommand(() => Do(() => Editor.DeleteSparks(Sheet, Place.Areas)), () => HasSparks);
        MakePivotChartCommands();
        PastePictureCommand = new RelayCommand(() =>
        {
            if (FinishTyping() && Shell.Host.Clipboard.GetPicture() is { } picture)
            {
                AddPicture(picture);
            }
        }, () => IsWorksheet && CanPasteChart);
    }

    /// <summary>There is a small chart in one of the selected cells.</summary>
    public bool HasSparks => IsWorksheet && _sheet.Sparks.All.Any(s => Place.Areas.Any(a => a.Contains(s.At.Row, s.At.Col)));

    /// <summary>A small chart in words; empty when the cell has none.</summary>
    private string SpokenSpark(int row, int col)
    {
        if (_sheet.Sparks.At(row, col) is not { } spark || _sheet.Sparks.ValuesOf(spark) is not { } values)
        {
            return "";
        }
        string Said(double? v) => v?.ToString("G6", Book.Culture) ?? "";
        List<double> known = [.. values.Values.OfType<double>()];
        return Loc.F("Cell_Spark", Low(Loc.Get("Spark_" + spark.Group.Kind)), known.Count, Said(known.Min()), Said(known.Max()), Said(known[^1]));

        string Low(string s) => char.ToLower(s[0], Book.Culture) + s[1..];
    }

    /// <summary>The chart that has been clicked, or the one the sheet consists of.</summary>
    public PictureInfo? CurrentChart => _sheet.IsWorksheet ? ChosenPicture is { Chart: not null } chosen ? chosen : null : PicturesOf(_sheet).FirstOrDefault(p => p.Chart is not null);

    /// <summary>Makes a chart, lays it beside its data and chooses it.</summary>
    internal bool AddChart(ChartForm form, ChartSource source, string? title)
    {
        var index = -1;
        var place = SheetView.Grid.Room.PlaceOf(FreePlace(source.Around));
        return Do(() => index = Editor.AddChart(Sheet, form, source, title, place)) && ShowNewChart(index);
    }

    private bool ShowNewChart(int index)
    {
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
    /// <param name="around">Where the data are.</param>
    /// <param name="moved">A chart that is there already; null for a new one.</param>
    /// <param name="on">The sheet; null for the one in front.</param>
    private Rect FreePlace(Area around, PictureInfo? moved = null, Sheet? on = null)
    {
        var sheet = on ?? _sheet;
        const double Gap = 16;
        var room = SheetView.Grid.RoomOf(sheet);
        var others = PicturesOf(sheet).Where(p => p.Drawing.Index != moved?.Drawing.Index).Select(p => room.RectOf(p.Drawing)).ToList();
        var size = moved is null ? NewChart : room.RectOf(moved.Drawing).Size;
        var used = sheet.UsedArea;
        bool IsFree(Rect r)
        {
            var place = room.PlaceOf(r);
            for (var row = place.From.Row; row <= Math.Min(place.To.Row, used.Row2); row++)
            {
                for (var col = place.From.Col; col <= Math.Min(place.To.Col, used.Col2); col++)
                {
                    if (!sheet.IsFreeAt(row, col))
                    {
                        return false;
                    }
                }
            }
            return !others.Exists(o => o.IntersectsWith(r));
        }
        Rect At(int row, int col, double right, double down) => new(room.At(row, col) + new Vector(right, down), size);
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

    // ---- Copying ----

    /// <summary>The chart copied last, whichever window it was copied in, and the number the clipboard had then.</summary>
    private static (Matrix.Sheets.Editing.ChartClip Clip, uint Number)? _sharedChart;

    /// <summary>
    /// The drawings of the workbook when a chart or shape was copied or last looked at, and whether it was the only one of its name: of two with one name nobody could say later which it was.
    /// </summary>
    private static (Workbook Book, Common.Ooxml.OoxmlPackage? Package, bool IsOnly)? _sharedFrom;

    private void RememberShared(Drawing drawing) => _sharedFrom = (Book, Book.Package, PicturesOf(_sheet).Count(p => Sheets.Editing.Editor.IsSameName(p.Drawing.Name, drawing.Name) && p.Drawing.Kind == drawing.Kind) == 1);

    /// <summary>
    /// Something has changed since a chart or shape was copied or cut: it is pasted as it is now, with the cells where they are now. When it has been deleted meanwhile, it is only
    /// a copy any more: another one that has taken its name must not go in its place.
    /// </summary>
    private void FollowShared()
    {
        // Typing into cells changes no drawing, and something else may be on the clipboard by now.
        var number = Shell.Host.Clipboard.Number;
        if (_sharedFrom is not { } shared || shared.Book != Book || ReferenceEquals(shared.Package, Book.Package) || _sharedChart?.Number != number && _sharedShape?.Number != number)
        {
            return;
        }
        Drawing? Now(Sheet sheet, Drawing was) => shared.IsOnly && Book.Sheets.Contains(sheet) && PicturesOf(sheet).Select(p => p.Drawing).Where(d => Sheets.Editing.Editor.IsSameName(d.Name, was.Name) && d.Kind == was.Kind).ToList() is [var only] ? only : null;
        _sharedFrom = shared with { Package = Book.Package };
        if (_sharedChart is { Clip: { IsLive: true } chart } c && c.Number == number && chart.Sheet.Book == Book)
        {
            Matrix.Sheets.Editing.ChartClip clip;
            try
            {
                clip = Now(chart.Sheet, chart.Drawing) is { } now ? Editor.CopyChart(chart.Sheet, now, chart.IsCut) : chart.Loose();
            }
            catch (EditRefusedException)
            {
                clip = chart.Loose();
            }
            _sharedChart = (clip, c.Number);
        }
        if (_sharedShape is { Clip: { IsLive: true } shape } s && s.Number == number && shape.Sheet.Book == Book)
        {
            Matrix.Sheets.Editing.ShapeClip clip;
            try
            {
                clip = Now(shape.Sheet, shape.Drawing) is { } now ? Editor.CopyShape(shape.Sheet, now, shape.IsCut) : shape.Loose();
            }
            catch (EditRefusedException)
            {
                clip = shape.Loose();
            }
            _sharedShape = (clip, s.Number);
        }
    }

    /// <summary>What is on the clipboard is a chart of this workbook, and can be pasted as a chart.</summary>
    public bool CanPasteChart => _sharedChart is { } c && c.Number == Shell.Host.Clipboard.Number && c.Clip.Sheet.Book == Book && Book.Sheets.Contains(c.Clip.Sheet);

    /// <summary>
    /// Puts a chart on the clipboard: other programs get its picture; here it is pasted as a chart. One that is cut stays where it is until
    /// it is pasted, like cells that are cut, so it cannot get lost.
    /// </summary>
    private void CopyChart(PictureInfo chart, bool cut) => Do(() =>
    {
        var clip = Editor.CopyChart(_sheet, chart.Drawing, cut);
        if (!Shell.Host.Clipboard.SetPicture(ChartImage.Png(chart.Chart!, NaturalOf(chart))))
        {
            Shell.ShowToast(Loc.Get("Copy_Held"));
            return;
        }
        ForgetCopy();
        _sharedChart = (clip, Shell.Host.Clipboard.Number);
        RememberShared(chart.Drawing);
        Shell.ShowToast(Loc.Get(cut ? "Chart_Cut" : "Chart_Copied"));
    }, here: true);

    /// <summary>Lays the copied chart at the active cell, or a little beside the chart that is chosen, and chooses it.</summary>
    private bool PasteChart()
    {
        if (!CanPasteChart)
        {
            return false;
        }
        var clip = _sharedChart!.Value.Clip;
        var room = SheetView.Grid.Room;
        var size = clip.Sheet.IsWorksheet && clip.Drawing is { } d && SheetView.Grid.RoomOf(clip.Sheet).RectOf(d).Size is { Width: > 8, Height: > 8 } own ? own : NewChart;
        // Copied and pasted at once, the copy would lie exactly over the original.
        var corner = ChosenPicture is { } chosen ? room.RectOf(chosen.Drawing).TopLeft + new Vector(24, 24) : room.At(Place.Active.Row, Place.Active.Col);
        var index = Editor.PasteChart(clip, Sheet, room.PlaceOf(new Rect(corner, size)));
        if (clip.IsCut)
        {
            _sharedChart = null;
        }
        ChoosePicture(PicturesOf(_sheet).FirstOrDefault(p => p.Drawing.Index == index));
        ShowWhole();
        Shell.ShowToast(Loc.Get(clip.IsCut ? "Chart_Moved" : CurrentChart?.Chart?.Chart.Pivot is not null ? "Chart_PastedTied" : "Chart_Pasted"));
        return true;
    }
}
