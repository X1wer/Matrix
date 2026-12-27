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
        var all = _showsPages && sheet.UsedArea.Rows <= MostRowsWithPages;
        if (_edges is { } known && known.Sheet == sheet && known.All == all)
        {
            if (known.Position == Book.History.Position || !all)
            {
                return known.Position == Book.History.Position ? known.Edges : FindEdges(sheet, false);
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
                    ContentChanged?.Invoke();
                };
            }
            _edgesDue.Stop();
            _edgesDue.Start();
            return known.Edges;
        }
        return FindEdges(sheet, all);
    }

    private PageEdges FindEdges(Sheet sheet, bool all)
    {
        var set = PageBreaks.Of(sheet);
        HashSet<int> rows = [], cols = [];
        List<Area>? around = null;
        if (all)
        {
            var pages = new SheetPages(sheet, PageSettings.Of(sheet), PicturesOf(sheet), "", DateTime.Now);
            foreach (var p in pages.Pages)
            {
                rows.Add(p.Row1);
                rows.Add(p.Row2 + 1);
                cols.Add(p.Col1);
                cols.Add(p.Col2 + 1);
            }
            around = [.. pages.Pages.Select(p => new Area(p.Row1, p.Col1, p.Row2, p.Col2))];
        }
        var edges = new PageEdges(rows, cols, set, around);
        _edges = (sheet, Book.History.Position, all, edges);
        return edges;
    }

    private void BreakPage(string what)
    {
        Do(() =>
        {
            switch (what)
            {
                case "row":
                    Editor.BreakPage(Sheet, Place.Area, true, true);
                    break;
                case "col":
                    Editor.BreakPage(Sheet, Place.Area, false, true);
                    break;
                case "none":
                    var set = PageBreaks.Of(Sheet);
                    var a = Place.Area;
                    var (rows, cols) = (!a.IsWholeCols && set.Rows.Any(r => r >= a.Row1 && r <= a.Row2), !a.IsWholeRows && set.Cols.Any(c => c >= a.Col1 && c <= a.Col2));
                    if (!rows && !cols)
                    {
                        Shell.ShowToast(Loc.Get("Break_NoneHere"));
                    }
                    if (rows)
                    {
                        Editor.BreakPage(Sheet, a, true, false);
                    }
                    if (cols)
                    {
                        Editor.BreakPage(Sheet, a, false, false);
                    }
                    break;
                case "clear":
                    Editor.ClearBreaks(Sheet);
                    break;
            }
        });
        if (what is "row" or "col" && PageSettings.Of(Sheet) is var page && (what == "row" ? page.FitHeight : page.FitWidth) && !PageBreaks.Of(Sheet).IsEmpty)
        {
            Shell.ShowToast(Loc.Get("Break_Idle"));
        }
    }
}
