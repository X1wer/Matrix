// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows.Input;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI.Grid;
using Matrix.Sheets.UI.Panels;

namespace Matrix.Sheets.UI;

/// <summary>How the sheet is looked at: as usual, with the breaks between its pages, or as sheets of paper; whole or cut in two; in a window or on the whole screen.</summary>
public sealed partial class WorkbookViewModel
{
    /// <summary>What was frozen on a sheet before it was shown as paper: there nothing can stay in sight, and it comes back afterwards.</summary>
    private readonly Dictionary<Sheet, (int Rows, int Cols)> _heldBefore = [];

    public ICommand LookAtCommand { get; private set; } = null!;

    public ICommand CutWindowCommand { get; private set; } = null!;

    public ICommand BreaksCommand { get; private set; } = null!;

    private void MakeViewCommands()
    {
        LookAtCommand = new RelayCommand(kind => LookAt((ViewKind)kind!), _ => IsWorksheet);
        CutWindowCommand = new RelayCommand(what => CutWindow((string)what!), what => IsWorksheet && ((string?)what is not ("none" or "up" or "down" or "left" or "right") || IsWindowCut));
        BreaksCommand = new RelayCommand(() =>
        {
            if (IsTooLongForPages(_sheet))
            {
                Shell.ShowToast(Loc.F("View_TooLong", MostRowsWithPages));
                return;
            }
            if (ShownAs == ViewKind.Breaks || LookAt(ViewKind.Breaks))
            {
                Open(new BreaksPanel(this));
            }
        }, () => IsWorksheet);
    }

    // ---- Paper ----

    /// <summary>How the sheet in front is shown. A file may ask for sheets of paper where the pages cannot lie side by side.</summary>
    public ViewKind ShownAs => AskedAs is var kind && IsRagged(kind) ? ViewKind.Normal : kind;

    /// <summary>Areas are printed that lie beside each other, but not at the same height.</summary>
    private bool IsRagged(ViewKind kind) => kind == ViewKind.Pages && PageSettings.Of(_sheet) is { PrintArea: not null, AllAreas.Count: > 1 } && EdgesOf(_sheet).Source is { IsRagged: true };

    /// <summary>The same as far as it can be known without the pages. A file may ask for pages where that would take too long; and formulas in place of the results do not fit on paper.</summary>
    private ViewKind AskedAs => !_sheet.IsWorksheet || _sheet.ViewAs is not (var kind and not ViewKind.Normal) || IsTooLongForPages(_sheet) || ShowsFormulas && kind == ViewKind.Pages ? ViewKind.Normal : kind;

    /// <summary>
    /// What the bars and buttons say about the window. The window may ask at any time, when its size changes for example, and the workbook may belong to another thread just then: so it is
    /// noted down whenever the workbook has changed.
    /// </summary>
    private (ViewKind Kind, bool IsTooLong, bool IsCut, bool IsRagged) _told;

    public bool ShowsBreaks => _told.Kind == ViewKind.Breaks;

    public bool ShowsPaper => _told.Kind == ViewKind.Pages;

    private static bool IsTooLongForPages(Sheet sheet) => sheet.UsedArea.Rows > MostRowsWithPages;

    /// <summary>What the bar above the sheet says while it is not shown as usual; null otherwise.</summary>
    public string? ViewText => _told.Kind == ViewKind.Normal ? null : _told.IsTooLong ? Loc.F("View_TooLong", MostRowsWithPages) : Loc.Get(_told.IsRagged ? "View_Ragged" : ShowsBreaks ? "View_BreaksBar" : ShowsFormulas ? "View_PaperFormulas" : "View_PaperBar");

    public string? ViewMore => _told.Kind == ViewKind.Normal || _told.IsTooLong || _told.IsRagged || ShowsPaper && ShowsFormulas ? null : Loc.Get(ShowsBreaks ? "View_BreaksMore" : "View_PaperMore");

    /// <summary>Shows the sheet in another way; the same one again leads back to the usual one.</summary>
    internal bool LookAt(ViewKind kind)
    {
        var (sheet, before) = (_sheet, _sheet.ViewAs);
        if (kind == before)
        {
            kind = ViewKind.Normal;
        }
        if (kind == before)
        {
            return true;
        }
        if (kind != ViewKind.Normal && IsTooLongForPages(sheet))
        {
            Shell.ShowToast(Loc.F("View_TooLong", MostRowsWithPages));
            return false;
        }
        if (kind == ViewKind.Pages && PageSettings.Of(sheet) is { PrintArea: not null, AllAreas.Count: > 1 } && PagesNow(sheet)?.Source is { IsRagged: true })
        {
            Shell.ShowToast(Loc.Get("View_Ragged"));
            return false;
        }
        var held = kind == ViewKind.Pages && IsFrozen ? (sheet.FrozenRows, sheet.FrozenCols) : default;
        // Only what begins with the first row can be frozen again.
        var again = kind != ViewKind.Pages && before == ViewKind.Pages && !IsFrozen && _heldBefore.TryGetValue(sheet, out var known) ? known : default;
        var whole = sheet.FrozenFrom == default;
        var usual = PlaceOf(sheet).Zoom;
        ChoosePicture(null);
        if (!Do(() => Editor.LookAt(sheet, kind, again.Rows, again.Cols), here: true))
        {
            return false;
        }
        if (kind == ViewKind.Pages)
        {
            // It stays known when one goes back: that may be undone, and gone back another time.
            _heldBefore.Remove(sheet);
            if (held != default && whole)
            {
                _heldBefore[sheet] = held;
            }
        }
        _edges = null;
        if (kind != ViewKind.Normal && !Place.HasZoom(kind))
        {
            Place.Zoom = SheetView.Grid.ZoomForPaper(usual);
        }
        // The active cell may not be among those that are printed: nobody would see where he types.
        SheetView.Grid.LeaveNowhere();
        ShowView();
        if (held != default)
        {
            Shell.ShowToast(Loc.Get(whole ? "View_Unfrozen" : "View_UnfrozenForGood"));
        }
        return true;
    }

    /// <summary>Whether what is about to be done would happen where nobody sees it: before the frozen rows, or beside the sheets of paper. Then it is said, and not done.</summary>
    /// <param name="all">It is about everything that is selected: with several cells it can be seen what is meant.</param>
    internal bool IsOutOfSight(bool all = false)
    {
        if (all ? _view?.Grid.IsNowhere(Place.Areas) != true : _view?.Grid.IsActiveNowhere() != true)
        {
            return false;
        }
        Shell.ShowToast(Loc.Get(ShownAs == ViewKind.Pages ? "Cell_OffPaper" : "Cell_BehindFrozen"));
        return true;
    }

    /// <summary>The window is another one: everything about it is told anew.</summary>
    private void ShowView()
    {
        TellView();
        ContentChanged?.Invoke();
        Reveal?.Invoke();
    }

    private void TellView()
    {
        _told = !_sheet.IsWorksheet ? default : (_sheet.ViewAs, _sheet.ViewAs != ViewKind.Normal && IsTooLongForPages(_sheet), _sheet.Cut is not null, IsRagged(AskedAs));
        foreach (var name in (string[])[nameof(Zoom), nameof(ZoomText), nameof(ShownAs), nameof(ShowsBreaks), nameof(ShowsPaper), nameof(ViewText), nameof(ViewMore), nameof(IsWindowCut), nameof(IsFrozen)])
        {
            Raise(name);
        }
    }

    /// <summary>The pages as they are now, whether they are drawn on the sheet or not; null where there are too many.</summary>
    internal PageEdges? PagesNow(Sheet sheet) => !sheet.IsWorksheet || IsTooLongForPages(sheet) ? null : _edges is { All: true } known && known.Sheet == sheet && known.Position == Book.History.Position ? known.Edges : FindEdges(sheet, true);

    /// <summary>No page begins there: it is before the first or after the last thing that is printed.</summary>
    private static bool IsBeyond(PageEdges edges, bool rows, int line) =>
        edges.Around is not { Count: > 0 } around || line <= around.Min(a => rows ? a.Row1 : a.Col1) || line > around.Max(a => rows ? a.Row2 : a.Col2);

    /// <summary>What letting go of a break here would do.</summary>
    internal string SayBreak(bool rows, int from, int to) =>
        PagesNow(_sheet) is { } edges && IsBeyond(edges, rows, to) ? Loc.Get((rows ? edges.SetRows : edges.SetCols).Contains(from) ? "Break_SignGone" : "Break_SignOwn")
        : rows ? Loc.F("Break_SignRow", to + 1) : Loc.F("Break_SignCol", A1.Col(to));

    /// <summary>Lets a page begin with another row (or column) than now. Where more is to be on a page than there is room for, everything is printed smaller.</summary>
    /// <returns>The line the page begins with now; null when nothing was changed.</returns>
    internal int? MoveBreak(bool rows, int from, int to)
    {
        var sheet = _sheet;
        if (PagesNow(sheet) is not { Source: { } source } edges)
        {
            return null;
        }
        var page = source.Settings;
        if (rows ? page.FitHeight : page.FitWidth)
        {
            Shell.ShowToast(Loc.Get("Break_Idle"));
            return null;
        }
        var set = rows ? edges.SetRows : edges.SetCols;
        if (IsBeyond(edges, rows, to))
        {
            if (!set.Contains(from))
            {
                Shell.ShowToast(Loc.Get("Break_Own"));
                return null;
            }
            return DropBreak(rows, from) ? from : null;
        }
        int? scale = null;
        if (to > from)
        {
            // The page that ended there goes on up to the new place. Several areas may be printed there side by side, each with pages of its own.
            foreach (var a in page is { FitWidth: false, FitHeight: false } ? source.Areas : [])
            {
                var (first, last) = rows ? (a.Row1, a.Row2) : (a.Col1, a.Col2);
                if (first >= from || last < from)
                {
                    continue;
                }
                var begin = edges.Pages!.Where(p => a.Contains(p.Row1, p.Col1)).Select(p => rows ? p.Row1 : p.Col1).Where(i => i < from).DefaultIfEmpty(first).Max();
                if (source.ScaleFor(rows, begin, Math.Min(to - 1, last)) is not { } percent)
                {
                    Shell.ShowToast(Loc.Get("Break_TooMuch"));
                    return null;
                }
                scale = percent < (scale ?? page.Scale) ? percent : scale;
            }
        }
        if (!Do(() => Editor.MoveBreak(sheet, rows, from, to, scale), here: true))
        {
            return null;
        }
        _edges = null;
        ContentChanged?.Invoke();
        if (scale is { } smaller)
        {
            Shell.ShowToast(Loc.F("Break_Smaller", smaller));
        }
        else if (to > from && PagesNow(sheet) is { } after && after.Pages!.Any(p => (rows ? p.Row1 : p.Col1) is var i && i > from - 1 && i < to))
        {
            Shell.ShowToast(Loc.Get("Break_Full"));
        }
        return to;
    }

    /// <summary>Takes away a break that somebody has set.</summary>
    internal bool DropBreak(bool rows, int line)
    {
        var area = rows ? new Area(line, 0, line, A1.MaxCols - 1) : new Area(0, line, A1.MaxRows - 1, line);
        if (!Do(() => Editor.BreakPage(_sheet, area, rows, false), here: true))
        {
            return false;
        }
        _edges = null;
        ContentChanged?.Invoke();
        Shell.ShowToast(Loc.Get("Break_Gone"));
        return true;
    }

    /// <summary>Scrolls to a break.</summary>
    internal void ShowBreak(bool rows, int line)
    {
        var grid = SheetView.Grid;
        if (rows)
        {
            grid.BringIntoView(line, Place.Left);
            grid.BringIntoView(Math.Max(0, line - 1), Place.Left);
        }
        else
        {
            grid.BringIntoView(Place.Top, line);
            grid.BringIntoView(Place.Top, Math.Max(0, line - 1));
        }
    }

    internal int NextLine(bool rows, int line, int by) => SheetView.Grid.LineBeside(rows, line, by);

    /// <summary>What can be done with a break, for the right button.</summary>
    internal void ShowBreakMenu(SheetGrid grid, bool rows, int line) => WorkbookView.Open(Ribbon.BreakMenu(this, rows, line), grid, System.Windows.Controls.Primitives.PlacementMode.MousePoint);

    // ---- The window cut in two ----

    public bool IsWindowCut => _told.IsCut;

    private void CutWindow(string what)
    {
        var (grid, sheet, now, was) = (SheetView.Grid, _sheet, _sheet.Cut, IsFrozen);
        if (what is "up" or "down" or "left" or "right")
        {
            MoveCut(what is "up" or "down", what is "up" or "left" ? -3 : 3);
            return;
        }
        var (down, across) = (what is "rows" or "both", what is "cols" or "both");
        if (down && !grid.HasRoomForCut(true) || across && !grid.HasRoomForCut(false))
        {
            Shell.ShowToast(Loc.Get("Cut_NoRoom"));
            return;
        }
        var cut = !down && !across ? null : new WindowCut(!down ? 0 : now is { Down: > 0 } ? now.Down : grid.MiddleCut(true), !across ? 0 : now is { Across: > 0 } ? now.Across : grid.MiddleCut(false));
        if (WindowCut.IsSame(cut, now) || !Do(() => Editor.CutWindow(sheet, cut), here: true))
        {
            return;
        }
        // Before anything scrolls to the active cell: it is to be seen where it was.
        grid.EnterPartOfCell();
        ShowView();
        if (cut is not null && was)
        {
            Shell.ShowToast(Loc.Get("Cut_Unfrozen"));
        }
    }

    /// <summary>Moves the cut by some rows (or columns); it stays where it is when there is no more room.</summary>
    internal void MoveCut(bool rows, int by)
    {
        if (SheetView.Grid.NextCut(rows, by) is { } size)
        {
            PutCut(rows, size);
        }
    }

    /// <summary>Puts the cut somewhere else.</summary>
    /// <param name="rows">The one between rows.</param>
    /// <param name="size">How much there is before it, at 100%.</param>
    internal void PutCut(bool rows, double size)
    {
        if (_sheet.Cut is not { } now)
        {
            return;
        }
        var (sheet, cut) = (_sheet, rows ? now with { Down = size } : now with { Across = size });
        if (Do(() => Editor.CutWindow(sheet, cut), here: true))
        {
            ContentChanged?.Invoke();
        }
    }
}
