// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows.Threading;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI.Printing;

namespace Matrix.Sheets.UI;

/// <summary>Where pages begin on the sheet: the breaks somebody has set, and if wanted, all others.</summary>
/// <param name="Rows">The rows a page begins with.</param>
/// <param name="Cols">The columns a page begins with.</param>
/// <param name="Set">The breaks set by hand.</param>
/// <param name="Around">The cells that are printed; null when only the breaks set by hand are known.</param>
public sealed record PageEdges(IReadOnlySet<int> Rows, IReadOnlySet<int> Cols, PageBreaks Set, IReadOnlyList<Area>? Around)
{
    public bool IsEmpty => Rows.Count + Cols.Count + Set.Count == 0;

    /// <summary>The pages in their order; null when only the breaks set by hand are known.</summary>
    public IReadOnlyList<PageCells>? Pages => Source?.Pages;

    /// <summary>What has divided the sheet.</summary>
    internal SheetPages? Source { get; init; }

    /// <summary>The sheets of paper; only while the sheet is shown as such.</summary>
    internal PaperPlan? Plan { get; init; }

    /// <summary>The rows a page begins with that follows another one: such a break can be moved.</summary>
    public IReadOnlySet<int> MovableRows { get; init; } = new HashSet<int>();

    public IReadOnlySet<int> MovableCols { get; init; } = new HashSet<int>();

    /// <summary>The breaks of rows that somebody has set.</summary>
    public IReadOnlySet<int> SetRows { get; } = Set.Rows.ToHashSet();

    public IReadOnlySet<int> SetCols { get; } = Set.Cols.ToHashSet();
}

public sealed partial class WorkbookViewModel
{
    /// <summary>In longer lists it would take too long after every change.</summary>
    private const int MostRowsWithPages = 60_000;

    private bool _showsPages;
    private (Sheet Sheet, long Position, bool All, PageEdges Edges)? _edges;
    private DispatcherTimer? _edgesDue;

    /// <summary>The edges of the pages are drawn on the sheet.</summary>
    public bool ShowsPages
    {
        get => _showsPages;
        set
        {
            if (value && _sheet.UsedArea.Rows > MostRowsWithPages)
            {
                Shell.ShowToast(Loc.F("Pages_TooLong", MostRowsWithPages));
                value = false;
            }
            if (value != _showsPages)
            {
                _showsPages = value;
                _edges = null;
                ContentChanged?.Invoke();
            }
            Raise(nameof(ShowsPages));
        }
    }

    /// <summary>The edges of the pages as they were found last; when something has changed since, they are looked for again as soon as there is time.</summary>
    public PageEdges EdgesOf(Sheet sheet)
    {
        var all = (_showsPages || sheet == _sheet && AskedAs != ViewKind.Normal) && sheet.UsedArea.Rows <= MostRowsWithPages;
        if (_edges is { } known && known.Sheet == sheet && known.All == all && (known.Edges.Plan is not null) == (all && sheet.ViewAs == ViewKind.Pages))
        {
            if (known.Position != Book.History.Position && all && (known.Edges.Source!.Settings != PageSettings.Of(sheet) || known.Edges.Source.FileName != NameOnPaper || PageBreaks.Of(sheet) is var b && !(b.Rows.SequenceEqual(known.Edges.Set.Rows) && b.Cols.SequenceEqual(known.Edges.Set.Cols))))
            {
                // It is about the pages themselves: that is to be seen at once.
                return FindEdges(sheet, true);
            }
            if (known.Position == Book.History.Position || !all)
            {
                // Saved under another name, the header says so.
                return known.Position == Book.History.Position && (known.Edges.Source is not { } made || made.FileName == NameOnPaper) ? known.Edges : FindEdges(sheet, all);
            }
            // Not while somebody is typing one number after the other.
            if (_edgesDue is null)
            {
                _edgesDue = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(400) };
                _edgesDue.Tick += (_, _) =>
                {
                    if (Shell.IsAway)
                    {
                        return;
                    }
                    _edgesDue!.Stop();
                    _edges = null;
                    TellView();
                    ContentChanged?.Invoke();
                };
            }
            _edgesDue.Stop();
            _edgesDue.Start();
            return known.Edges;
        }
        return FindEdges(sheet, all);
    }

    /// <summary>The file as headers and footers name it.</summary>
    private string NameOnPaper => Shell.FilePath ?? SuggestedName;

    private PageEdges FindEdges(Sheet sheet, bool all)
    {
        var set = PageBreaks.Of(sheet);
        HashSet<int> rows = [], cols = [];
        List<Area>? around = null;
        SheetPages? pages = null;
        HashSet<int> movableRows = [], movableCols = [];
        if (all)
        {
            pages = new SheetPages(sheet, PageSettings.Of(sheet), PicturesOf(sheet), NameOnPaper, DateTime.Now);
            // As when this sheet is printed by itself.
            pages.Among(0, pages.PageCount, pages.Settings.FirstNumber ?? 1);
            foreach (var p in pages.Pages)
            {
                rows.Add(p.Row1);
                rows.Add(p.Row2 + 1);
                cols.Add(p.Col1);
                cols.Add(p.Col2 + 1);
            }
            around = [.. pages.Pages.Select(p => new Area(p.Row1, p.Col1, p.Row2, p.Col2))];
            // Not where an area begins that is printed by itself: that is no break.
            foreach (var p in pages.Pages)
            {
                if (pages.Areas.Any(a => a.Row1 < p.Row1 && a.Row2 >= p.Row1 && a.Col1 <= p.Col1 && a.Col2 >= p.Col1))
                {
                    movableRows.Add(p.Row1);
                }
                if (pages.Areas.Any(a => a.Col1 < p.Col1 && a.Col2 >= p.Col1 && a.Row1 <= p.Row1 && a.Row2 >= p.Row1))
                {
                    movableCols.Add(p.Col1);
                }
            }
        }
        var edges = new PageEdges(rows, cols, set, around) { Source = pages, Plan = sheet.ViewAs == ViewKind.Pages ? pages?.ForScreen() : null, MovableRows = movableRows, MovableCols = movableCols };
        _edges = (sheet, Book.History.Position, all, edges);
        return edges;
    }

    private void BreakPage(string what)
    {
        var front = Sheet;
        DoEach(sheet =>
        {
            switch (what)
            {
                case "row":
                    Editor.BreakPage(sheet, Place.Area, true, true);
                    break;
                case "col":
                    Editor.BreakPage(sheet, Place.Area, false, true);
                    break;
                case "none":
                    var set = PageBreaks.Of(sheet);
                    var a = Place.Area;
                    var (rows, cols) = (!a.IsWholeCols && set.Rows.Any(r => r >= a.Row1 && r <= a.Row2), !a.IsWholeRows && set.Cols.Any(c => c >= a.Col1 && c <= a.Col2));
                    if (!rows && !cols && sheet == front)
                    {
                        Shell.ShowToast(Loc.Get("Break_NoneHere"));
                    }
                    void Take()
                    {
                        if (rows)
                        {
                            Editor.BreakPage(sheet, a, true, false);
                        }
                        if (cols)
                        {
                            Editor.BreakPage(sheet, a, false, false);
                        }
                    }
                    if (rows && cols)
                    {
                        // One press, one step.
                        Book.History.Run("undo.unbreak", Take, new Editor.Place(sheet, a));
                    }
                    else
                    {
                        Take();
                    }
                    break;
                case "clear":
                    Editor.ClearBreaks(sheet);
                    break;
            }
        });
        if (what is "row" or "col" && PageSettings.Of(Sheet) is var page && (what == "row" ? page.FitHeight : page.FitWidth) && !PageBreaks.Of(Sheet).IsEmpty)
        {
            Shell.ShowToast(Loc.Get("Break_Idle"));
        }
    }
}
