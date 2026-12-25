// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Matrix.Sheets.Pivots;
using Matrix.Sheets.Slicers;
using Matrix.Sheets.UI.Grid;
using Matrix.Sheets.UI.Panels;

namespace Matrix.Sheets.UI;

/// <summary>Slicers and timelines: pressing their items, making new ones, setting them up.</summary>
public sealed partial class WorkbookViewModel
{
    private readonly Dictionary<(Sheet, string), SlicerState> _slicerStates = [];

    /// <summary>Opens the panel: for the chosen slicer, or for a new one.</summary>
    public ICommand SlicerCommand { get; private set; } = null!;

    /// <summary>Everything is shown again by the chosen slicer.</summary>
    public ICommand ClearSlicerCommand { get; private set; } = null!;

    private void MakeSlicerCommands()
    {
        SlicerCommand = new RelayCommand(() => Open(new SlicerPanel(this)), () => IsWorksheet);
        ClearSlicerCommand = new RelayCommand(() => ClearSlicer(ChosenPicture!.Slicer!), () => ChosenPicture?.Slicer is { Info.Filters: true });
    }

    /// <summary>The slicer whose window a drawing is, with what is known about how it is used.</summary>
    private SlicerView? ViewOf(Sheet sheet, Drawing drawing)
    {
        if (drawing.Slicer is not { } name || Book.Slicers.Named(sheet, name) is not { } slicer)
        {
            return null;
        }
        if (!_slicerStates.TryGetValue((sheet, name), out var state))
        {
            _slicerStates[(sheet, name)] = state = new SlicerState();
        }
        return new SlicerView(Editor, slicer, state);
    }

    /// <summary>The slicer as it is now: every edit makes new objects of them.</summary>
    internal SlicerView? Current(SlicerView? view) => view is null ? null : PicturesOf(view.Slicer.Sheet).FirstOrDefault(p => p.Slicer?.Slicer.Name == view.Slicer.Name)?.Slicer;

    /// <summary>The items between two have been pressed.</summary>
    /// <param name="view">The slicer.</param>
    /// <param name="from">The one that was pressed.</param>
    /// <param name="to">The one where the mouse was let go.</param>
    /// <param name="add">They are added to those chosen; a single one that is chosen already is taken away.</param>
    /// <param name="extend">On a timeline: everything between them and what is chosen, too.</param>
    internal void PressSlice(SlicerView view, int from, int to, bool add, bool extend)
    {
        var info = view.Info;
        (from, to) = (Math.Clamp(Math.Min(from, to), 0, Math.Max(0, info.Count - 1)), Math.Clamp(Math.Max(from, to), 0, Math.Max(0, info.Count - 1)));
        if (info.Count == 0)
        {
            return;
        }
        if (info.IsTimeline)
        {
            var days = (From: info.Time[from].From, To: info.Time[to].To);
            if ((extend || add) && view.Slicer.Cache.Chosen is { } had)
            {
                days = (Math.Min(days.From, had.From), Math.Max(days.To, had.To));
            }
            ChooseDays(view, days);
            return;
        }
        var pressed = info.Items.Skip(from).Take(to - from + 1).Select(i => i.Name).ToList();
        if (!add)
        {
            ChooseItems(view, pressed);
            return;
        }
        // As long as everything is shown the first one that is pressed is the first one chosen, not one that is left out as in Excel.
        var chosen = (info.Filters ? view.All.Where(i => i.IsOn).Select(i => i.Name) : []).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        if (pressed is [var one] && chosen.Contains(one))
        {
            chosen.Remove(one);
        }
        else
        {
            chosen.UnionWith(pressed);
        }
        ChooseItems(view, chosen.Count == 0 ? null : chosen);
    }

    internal void ClearSlicer(SlicerView view)
    {
        if (view.Slicer.IsTimeline)
        {
            ChooseDays(view, null);
        }
        else
        {
            ChooseItems(view, null);
        }
    }

    internal bool ChooseItems(SlicerView view, IReadOnlyCollection<string>? names) => Sliced(view, () => Editor.Slice(view.Slicer, names));

    internal bool ChooseDays(SlicerView view, (double From, double To)? days) => Sliced(view, () => Editor.SliceDays(view.Slicer, days));

    private bool Sliced(SlicerView view, Action choose)
    {
        if (!Do(choose))
        {
            return false;
        }
        WidenFor(view.Slicer.Cache.Pivots.Where(p => p.Sheet == _sheet).Select(p => p.Part));
        Panel?.ContentChanged();
        if (OfCharts() is { Length: > 0 } charts)
        {
            Shell.ShowToast(charts.Trim());
        }
        if (Current(view) is { } now)
        {
            _view?.Grid.SaySlicer(now);
        }
        return true;
    }

    /// <summary>The levels of a timeline to choose from, below its button.</summary>
    internal void ShowLevelMenu(SheetGrid grid, PictureInfo picture, Rect at)
    {
        var menu = new ContextMenu();
        foreach (var level in Enum.GetValues<TimeLevel>())
        {
            var item = Ui.Item("Slicer_" + level, new RelayCommand(() => SetTimeLevel(picture.Slicer!, level)));
            item.IsChecked = picture.Slicer!.Slicer.Level == level;
            menu.Items.Add(item);
        }
        menu.PlacementRectangle = at;
        WorkbookView.Open(menu, grid, PlacementMode.Bottom);
    }

    internal void SetTimeLevel(SlicerView view, TimeLevel level)
    {
        // What stands first now stays in sight.
        var day = view.Info is { Time: { Count: > 0 } time, First: var first } ? time[Math.Clamp(first, 0, time.Count - 1)].From : 0;
        if (!Do(() => Editor.SetSlicerLook(view.Slicer, new SlicerLook { Level = level })) || Current(view) is not { } now)
        {
            return;
        }
        now.State.First = null;
        if (day > 0 && now.Slicer.Cache.Chosen is null)
        {
            now.State.First = Math.Max(0, now.Info.Time.ToList().FindIndex(t => t.To >= day));
        }
        _view?.Grid.InvalidateVisual();
        Panel?.ContentChanged();
    }

    // ---- New ones ----

    /// <summary>Puts a slicer or a timeline beside a table; where another one is already, below or beside that.</summary>
    internal bool AddSlicer(TableInfo? table, PivotTable? pivot, string column, bool timeline)
    {
        var (sheet, area) = table is not null ? (table.Sheet, table.Area) : (pivot!.Sheet, pivot.Full);
        var size = timeline ? new Size(440, 152) : new Size(210, 268);
        var room = SheetView.Grid.Room;
        // Beside what can be seen of a long table.
        var top = Math.Max(area.Row1, Math.Min(Place.Top, area.Row2));
        var at = room.At(top, area.Col2 + 1) + new Vector(16, 4);
        // Neither over what lies there nor over the other tables of the sheet.
        Rect Cells(Area a) => new(room.At(a.Row1, a.Col1), room.At(a.Row2 + 1, a.Col2 + 1));
        var taken = PicturesOf(sheet).Select(p => room.RectOf(p.Drawing)).Concat(sheet.Pivots.All.Select(p => Cells(p.Full))).Concat(Book.Tables.Where(t => t.Sheet == sheet).Select(t => Cells(t.Area))).ToList();
        var place = new Rect(at, size);
        // Where it can be seen: another column of them is begun before the window ends.
        var most = Math.Max(size.Height, (SheetView.Grid.ActualHeight / Zoom) - 40);
        for (var i = 0; i < 60 && taken.Exists(t => t.IntersectsWith(place)); i++)
        {
            var under = taken.Where(t => t.IntersectsWith(place)).Max(t => t.Bottom) + 10;
            place = under + size.Height < at.Y + most ? new Rect(new Point(place.X, under), size) : new Rect(new Point(taken.Where(t => t.Right > place.X).Max(t => t.Right) + 12, at.Y), size);
        }
        var name = "";
        if (!Do(() => name = table is not null ? Editor.AddSlicer(table, column, room.PlaceOf(place)) : Editor.AddSlicer(pivot!, column, timeline, room.PlaceOf(place))))
        {
            return false;
        }
        if (pivot is not null)
        {
            WidenFor([pivot.Part]);
        }
        CheckPivots();
        ChoosePicture(PicturesOf(sheet).FirstOrDefault(p => p.Name == name));
        RevealPicture();
        Shell.ShowToast(Loc.Get(timeline ? "Slicer_AddedTimeline" : "Slicer_Added"));
        return true;
    }
}
