// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI.Printing;

namespace Matrix.Sheets.UI.Grid;

/// <summary>
/// What is where. In each direction the window has one or two parts: the frozen rows and what scrolls below them, or what is above a cut and what is below it.
/// A part shows one run of rows, or one for every sheet of paper that can be seen of it. Where a run of rows and one of columns meet, there are cells: a pane.
/// </summary>
public sealed partial class SheetGrid
{
    /// <summary>Rows or columns that lie one after the other.</summary>
    /// <param name="First">Which of the strips is the first one.</param>
    /// <param name="Count">How many there are.</param>
    /// <param name="Part">0: frozen, or above (left of) the cut; 1: the rest.</param>
    /// <param name="Page">The page they are on; -1 where no paper is shown.</param>
    /// <param name="From">Where they begin to be seen.</param>
    /// <param name="To">Where that ends.</param>
    /// <param name="IsTitle">They are repeated on this page, and belong to another one.</param>
    private readonly record struct Run(int First, int Count, int Part, int Page, double From, double To, bool IsTitle = false);

    /// <summary>A sheet of paper, in one direction.</summary>
    /// <param name="Page">Its number in that direction.</param>
    /// <param name="Part">The part of the window it is seen in.</param>
    /// <param name="From">Where the paper begins; it may be scrolled out.</param>
    /// <param name="To">Where it ends.</param>
    /// <param name="Start">Where the first cell begins on it.</param>
    private readonly record struct Paper(int Page, int Part, double From, double To, double Start);

    /// <summary>One direction: the rows from top to bottom, or the columns from left to right.</summary>
    private sealed class Way(List<Strip> strips)
    {
        public List<Strip> Strips { get; } = strips;

        public List<Run> Runs { get; } = [];

        public List<Paper> Papers { get; } = [];

        /// <summary>Where the parts begin and end; the first one is empty when there is only one.</summary>
        public double[] From { get; } = new double[2];

        public double[] To { get; } = new double[2];

        /// <summary>The first line that scrolls: what is frozen comes before it.</summary>
        public int Least { get; set; }

        /// <summary>How many lines are frozen.</summary>
        public int Held { get; set; }

        public bool IsCut { get; set; }

        /// <summary>The part at a place; between the parts and outside the nearer one.</summary>
        public int PartAt(double at) => To[0] > From[0] && at < (To[0] + From[1]) / 2 ? 0 : 1;

        /// <summary>The strip at a place, or the nearest one of that part: a drag may go out of the window.</summary>
        public int Nearest(double at)
        {
            var part = PartAt(at);
            var best = -1;
            foreach (var run in Runs)
            {
                if (run.Part != part && best >= 0 && Runs.Exists(r => r.Part == part))
                {
                    continue;
                }
                for (var i = run.First; i < run.First + run.Count; i++)
                {
                    best = i;
                    if (at < Strips[i].End && run.Part == part)
                    {
                        return i;
                    }
                }
            }
            return best;
        }

        /// <summary>The strip that is seen at a place; -1 for none.</summary>
        public int At(double at)
        {
            foreach (var run in Runs)
            {
                if (at < run.From || at >= run.To)
                {
                    continue;
                }
                for (var i = run.First; i < run.First + run.Count; i++)
                {
                    if (at >= Strips[i].At && at < Strips[i].End)
                    {
                        return i;
                    }
                }
            }
            return -1;
        }
    }

    private readonly Way _down;
    private readonly Way _over;
    private PaneDrawer _drawer = null!;

    /// <summary>How the sheet is shown at the moment. A file may ask for paper where that would take too long, or formulas are shown in place of the results: then it is the usual way.</summary>
    private ViewKind _kind;

    /// <summary>The sheets of paper, while they are shown.</summary>
    private PaperPlan? _plan;

    /// <summary>The zoom of what is in the cells: on paper that may be printed smaller, it is smaller than the zoom of the paper.</summary>
    internal double CellZoom => Place.Zoom * (_plan?.Scale ?? 1);

    /// <summary>The room between two parts: it holds the buttons with which the cut is moved and taken away.</summary>
    internal double CutBand => RenderSize.Height < 260 ? 34 : 40;

    /// <summary>Between two sheets of paper.</summary>
    private double Gap => Metrics.Snap(Math.Clamp(30 * Place.Zoom, 22, 40));

    /// <summary>The least that has to be seen of each part: about two rows.</summary>
    private const double LeastPart = 44;

    private void LayOut()
    {
        var kind = _vm!.ShownAs;
        var plan = kind == ViewKind.Pages ? _vm.EdgesOf(Sheet).Plan : null;
        var isOther = !ReferenceEquals(plan, _plan);
        if (kind != _kind || isOther)
        {
            if (kind == ViewKind.Pages != (_kind == ViewKind.Pages))
            {
                _painter = null;
            }
            (_kind, _plan, _metrics) = (kind, plan, null);
        }
        var m = Metrics;
        _drawer = new PaneDrawer(Painter, m, CellZoom, _rows, _cols, new PaneColors(Appearance.Brush("MxSheetBrush"), Sheet.ShowGridLines ? Appearance.Brush("MxGridLineBrush") : null, Appearance.Brush("MxCardBrush"), Appearance.Brush("MxBorderBrush"), Appearance.Brush("MxSubtleTextBrush")), m.Pixel) { KeepsTexts = true };
        var cut = Sheet.IsWorksheet ? Sheet.Cut : null;
        var isNew = Place.Follow(cut);
        LayOutStrips();
        _colHead = _colStrip + m.Snap(Math.Clamp(24 * Place.Zoom, 18, 60));
        if (_cutDrag is var (rows, _, size) && cut is not null)
        {
            cut = rows ? cut with { Down = size } : cut with { Across = size };
        }
        LayOutAlong(true, cut?.Down ?? 0, isNew.Down, _colHead, RenderSize.Height);
        var last = _rows.Count > 0 ? _rows.Max(r => r.Index) + 1 : 1;
        var digits = Math.Max(3, last.ToString(CultureInfo.InvariantCulture).Length);
        _rowHead = _rowStrip + m.Snap(((digits * 8.2) + 14) * Math.Clamp(Place.Zoom, 0.8, 2.5));
        LayOutAlong(false, cut?.Across ?? 0, isNew.Across, _rowHead, RenderSize.Width);
        if (isOther && _plan is { GoesOn: false } && !Panes().Any() && _vm.EdgesOf(Sheet).Pages is { Count: > 0 } pages)
        {
            // Other cells are printed than before, and none of them where one was: the nearest page is shown.
            var page = pages.MinBy(p => ((long)Off(Place.Top, p.Row1, p.Row2) << 24) + Off(Place.Left, p.Col1, p.Col2))!;
            (Place.Top, Place.Left) = (page.Row1, page.Col1);
            LayOutAlong(true, cut?.Down ?? 0, false, _colHead, RenderSize.Height);
            LayOutAlong(false, cut?.Across ?? 0, false, _rowHead, RenderSize.Width);
        }
    }

    /// <param name="rows">Rows, not columns.</param>
    /// <param name="cut">How much there is before the cut, at 100%; 0 for no cut.</param>
    /// <param name="isNew">The cut is new: what is behind it goes on where the part before it ends.</param>
    /// <param name="start">Where the first part begins.</param>
    /// <param name="end">Where the last one ends.</param>
    private void LayOutAlong(bool rows, double cut, bool isNew, double start, double end)
    {
        var way = rows ? _down : _over;
        way.Strips.Clear();
        way.Runs.Clear();
        way.Papers.Clear();
        (way.From[0], way.To[0]) = (start, start);
        var (held, first) = _kind == ViewKind.Pages || !Sheet.IsWorksheet ? (0, 0) : rows ? (Math.Min(Sheet.FrozenRows, 200), Sheet.FrozenFrom.Row) : (Math.Min(Sheet.FrozenCols, 100), Sheet.FrozenFrom.Col);
        // A file may say that they are at the very end of the sheet: something has to be left that scrolls.
        held = Math.Clamp(held, 0, Math.Max(0, Most(rows) - 1 - first));
        (way.Held, way.Least) = (held, held > 0 ? first + held : 0);
        way.IsCut = false;
        var at = start;
        if (held > 0)
        {
            for (var i = first; i < first + held; i++)
            {
                Add(way.Strips, i, ref at, SizeOf(rows, i));
            }
            if (way.Strips.Count > 0)
            {
                way.Runs.Add(new Run(0, way.Strips.Count, 0, -1, start, at));
            }
            way.To[0] = at;
        }
        else if (cut > 0 && SizeOfCut(rows, cut, end - start) is { } size)
        {
            way.IsCut = true;
            way.To[0] = start + size;
            Fill(rows, 0, Place.First(rows, 0), start, start + size);
            at = start + size + CutBand;
            if (isNew)
            {
                Place.Scroll(rows, 1, way.Runs.Count > 0 && way.Strips.FindLast(s => s.At < start + size - 1) is { Size: > 0 } seen ? Math.Min(seen.Index + (seen.End > start + size + 1 ? 0 : 1), Most(rows) - 1) : Place.First(rows, 0));
            }
        }
        (way.From[1], way.To[1]) = (at, Math.Max(at, end));
        Place.Scroll(rows, 1, Math.Max(Place.First(rows, 1), way.Least));
        Fill(rows, 1, Place.First(rows, 1), at, end);
    }

    private static int Most(bool rows) => rows ? A1.MaxRows : A1.MaxCols;

    private double SizeOf(bool rows, int line) => rows ? Metrics.RowHeight(line) : Metrics.ColWidth(line);

    /// <summary>How much room the part before a cut gets in a window of this size; null where there is none for two parts.</summary>
    private double? SizeOfCut(bool rows, double cut, double room)
    {
        room -= CutBand;
        return room < 2 * LeastPart ? null : Metrics.Snap(Math.Clamp(cut * Place.Zoom, LeastPart, room - LeastPart));
    }

    /// <summary>Lays out what is seen of one part.</summary>
    private void Fill(bool rows, int part, int first, double from, double to)
    {
        var way = rows ? _down : _over;
        if (_plan is not null)
        {
            FillWithPaper(rows, part, first, from, to);
            return;
        }
        var begin = way.Strips.Count;
        var at = from;
        foreach (var i in Lines(rows, first))
        {
            if (at >= to)
            {
                break;
            }
            Add(way.Strips, i, ref at, SizeOf(rows, i));
        }
        if (way.Strips.Count > begin)
        {
            way.Runs.Add(new Run(begin, way.Strips.Count - begin, part, -1, from, to));
        }
    }

    /// <summary>The rows (or columns) from one on that may be seen: where a file hides all it does not name, only those it names. There can be a million others.</summary>
    private IEnumerable<int> Lines(bool rows, int from) =>
        rows && Sheet.RowsHiddenByDefault ? Sheet.Cells.Rows(from, A1.MaxRows - 1).Select(r => r.Row) : Enumerable.Range(from, Math.Max(0, Most(rows) - from));

    /// <summary>The same with sheets of paper: between the last row of one page and the first one of the next are the margins and the gap between them.</summary>
    private void FillWithPaper(bool rows, int part, int first, double from, double to)
    {
        var (way, plan, m) = (rows ? _down : _over, _plan!, Metrics);
        var bands = rows ? plan.Rows : plan.Cols;
        var (whole, before, _, _) = plan.Along(rows);
        if (!plan.GoesOn && bands.Of(first) < 0 && bands.At(0) is not null)
        {
            // The areas that are printed have changed, and end before what was seen: the last page is the nearest one there is.
            first = bands.At(bands.Of(LastOf(bands)))!.Value.From;
            Place.Scroll(rows, part, first);
        }
        var zoom = Place.Zoom;
        var at = from;
        for (var b = bands.Of(first); b >= 0 && at < to && bands.At(b) is { } band; b++)
        {
            var isFirst = at == from;
            var begins = !isFirst || first <= band.From;
            var titles = plan.TitlesBefore(rows, band.From);
            var repeated = titles is { } t ? Length(rows, t.First, t.Last) : 0;
            // Where the cells begin on the paper, although they may be scrolled out.
            var start = isFirst ? from + (begins ? Above(rows, band.From, to - from) : -Length(rows, band.From, first - 1)) - repeated : at + Gap + (before * zoom) + Middle(rows, b);
            var paper = start - (before * zoom) - Middle(rows, b);
            var begin = way.Strips.Count;
            var y = start;
            if (titles is { } head)
            {
                for (var i = head.First; i <= head.Last; i++)
                {
                    AddExact(way.Strips, i, ref y, SizeOf(rows, i), m, from);
                }
                AddRun(way, begin, part, b, from, to, isTitle: true);
                begin = way.Strips.Count;
            }
            foreach (var i in Lines(rows, band.From))
            {
                if (i > band.To || y >= to)
                {
                    break;
                }
                AddExact(way.Strips, i, ref y, SizeOf(rows, i), m, from);
            }
            AddRun(way, begin, part, b, from, to, isTitle: false);
            var end = Math.Max(paper + (whole * zoom), y + (0.2 * before * zoom));
            way.Papers.Add(new Paper(b, part, m.Snap(paper), m.Snap(end), m.Snap(start)));
            at = Math.Max(m.Snap(end), from + 1);
        }
    }

    private static void AddRun(Way way, int begin, int part, int page, double from, double to, bool isTitle)
    {
        if (way.Strips.Count > begin && Math.Max(from, way.Strips[begin].At) is var first && Math.Min(to, way.Strips[^1].End) is var last && last > first)
        {
            way.Runs.Add(new Run(begin, way.Strips.Count - begin, part, page, first, last, isTitle));
        }
    }

    private double Length(bool rows, int first, int last)
    {
        double sum = 0;
        foreach (var i in Lines(rows, first))
        {
            if (i > last)
            {
                break;
            }
            sum += SizeOf(rows, i);
        }
        return sum;
    }

    /// <summary>How far the cells are moved to be in the middle of the paper, when they are printed so.</summary>
    private double Middle(bool rows, int page)
    {
        var plan = _plan!;
        var (_, _, room, isCentered) = plan.Along(rows);
        if (!isCentered || (rows ? plan.Rows : plan.Cols).At(page) is not { } band)
        {
            return 0;
        }
        var last = band.To;
        if (_vm!.EdgesOf(Sheet).Pages is { } pages && pages.FirstOrDefault(p => (rows ? p.Row1 : p.Col1) == band.From) is { } printed)
        {
            last = rows ? printed.Row2 : printed.Col2;
        }
        return Math.Max(0, ((room * Place.Zoom) - Length(rows, band.From, last) - (plan.TitlesBefore(rows, band.From) is { } t ? Length(rows, t.First, t.Last) : 0)) / 2);
    }

    /// <summary>What is seen above the first row of a page at the top of the window: its margin with the header, but not where that would leave no room for the rows.</summary>
    private double Lead(bool rows, double room) => Math.Min(Gap + (_plan!.Along(rows).Before * Place.Zoom), room * 0.35);

    private static void Add(List<Strip> list, int index, ref double at, double size)
    {
        if (size > 0)
        {
            list.Add(new Strip(index, at, size));
            at += size;
        }
    }

    private static void AddExact(List<Strip> list, int index, ref double at, double size, Metrics m, double from)
    {
        if (size > 0)
        {
            double begin = m.Snap(at), end = m.Snap(at + size);
            at += size;
            if (end > from + 0.01)
            {
                list.Add(new Strip(index, begin, end - begin));
            }
        }
    }

    /// <summary>The parts of the window with cells in them; those with the frozen rows and columns, or before the cut, come first.</summary>
    private IEnumerable<Pane> Panes()
    {
        foreach (var r in _down.Runs)
        {
            foreach (var c in _over.Runs)
            {
                if (r.To > r.From && c.To > c.From && (_plan is not { } plan || plan.Has(r.Page, c.Page)))
                {
                    yield return new Pane(r.First, r.Count, c.First, c.Count, new Rect(c.From, r.From, c.To - c.From, r.To - r.From));
                }
            }
        }
    }

    /// <summary>The same, but the part that has the keyboard first: a cell may be seen twice, and is typed into there.</summary>
    private IEnumerable<Pane> PanesFromActive()
    {
        if (!_down.IsCut && !_over.IsCut)
        {
            return Panes();
        }
        var (row, col) = (Place.IsLow || !_down.IsCut ? 1 : 0, Place.IsRight || !_over.IsCut ? 1 : 0);
        return Panes().OrderBy(p => (_down.PartAt(p.Clip.Top + 1) == row ? 0 : 1) + (_over.PartAt(p.Clip.Left + 1) == col ? 0 : 1));
    }

    /// <summary>The visible place of a cell (with those merged into it); null when it cannot be seen.</summary>
    public Rect? RectOf(int row, int col)
    {
        var a = Sheet.MergeAt(row, col) ?? Area.Of(row, col);
        foreach (var p in PanesFromActive())
        {
            var r = _drawer.TrueRect(a, p);
            if (r is { Width: > 0, Height: > 0 } && r.IntersectsWith(p.Clip) && Rect.Intersect(r, p.Clip) is { Width: > 0.5, Height: > 0.5 })
            {
                return r;
            }
        }
        return null;
    }

    // ---- For tests: what is seen where ----

    /// <summary>The cell at a point; null where there is none.</summary>
    internal CellPos? CellAt(Point p) => IsAmongCells(p) && _down.At(p.Y) is >= 0 and var r && _over.At(p.X) is >= 0 and var c ? new CellPos(_rows[r].Index, _cols[c].Index) : null;

    /// <summary>Everywhere a cell is seen: in a window that is cut that may be in several parts.</summary>
    internal IReadOnlyList<Rect> PlacesOf(int row, int col) => [.. Panes().Select(p => Rect.Intersect(_drawer.TrueRect(Area.Of(row, col), p), p.Clip)).Where(r => r is { IsEmpty: false, Width: > 1, Height: > 1 })];

    internal IReadOnlyList<Rect> PlacesOf(PictureInfo picture) => [.. Panes().Where(p => _drawer.PictureRect(picture.Drawing, p).IntersectsWith(p.Clip)).Select(p => _drawer.PictureRect(picture.Drawing, p))];

    internal int PlacesSeen => Panes().Count();

    /// <summary>Where the last row (or column) that is seen whole in a part ends.</summary>
    internal double StripEnd(bool rows, int part) => (rows ? _down : _over) is var way ? way.Runs.Where(r => r.Part == part).SelectMany(r => way.Strips.Skip(r.First).Take(r.Count)).Select(s => s.End).Where(e => e <= way.To[part] + 0.5).DefaultIfEmpty(0).Max() : 0;

    /// <summary>The middle of the filter button of a header cell.</summary>
    internal Point? FilterButtonAt(int part, int row, int col)
    {
        foreach (var r in _down.Runs.Where(r => r.Part == part))
        {
            if (_rows.FindIndex(r.First, r.Count, s => s.Index == row) is >= 0 and var i && _cols.FindIndex(s => s.Index == col) is >= 0 and var j)
            {
                var b = FilterButton(_rows[i], _cols[j]);
                return new Point(b.X + (b.Width / 2), b.Y + (b.Height / 2));
            }
        }
        return null;
    }

    /// <summary>A place where cells are, not one of the bars between the parts, or the space beside the paper.</summary>
    private bool IsAmongCells(Point p) => Panes().Any(x => x.Clip.Contains(p));

    // ---- Scrolling ----

    /// <summary>The part of the window that has the keyboard, in one direction.</summary>
    private int ActivePart(bool rows) => rows ? _down.IsCut && !Place.IsLow ? 0 : 1 : _over.IsCut && !Place.IsRight ? 0 : 1;

    /// <summary>How many rows and columns fit into the part that has the keyboard, those cut off at the edge not counted.</summary>
    public (int Rows, int Cols) Page => (PageOf(true, ActivePart(true)), PageOf(false, ActivePart(false)));

    /// <summary>The same for one of the parts.</summary>
    internal int PageOf(bool rows, int part)
    {
        var way = rows ? _down : _over;
        return Math.Max(1, way.Runs.Where(r => r.Part == part && !r.IsTitle).Sum(r => way.Strips.Skip(r.First).Take(r.Count).Count(s => s.End <= way.To[part] + 0.5)));
    }

    /// <summary>Where the parts of the window are: the scroll bars stand beside them.</summary>
    internal (double From, double To) PlaceOf(bool rows, int part) => rows ? (_down.From[part], _down.To[part]) : (_over.From[part], _over.To[part]);

    /// <summary>The window has two parts in this direction.</summary>
    internal bool IsCut(bool rows) => (rows ? _down : _over).IsCut;

    /// <summary>The first line that scrolls.</summary>
    internal int LeastOf(bool rows) => (rows ? _down : _over).Least;

    /// <summary>Scrolls the part that has the keyboard.</summary>
    public void ScrollTo(int top, int left)
    {
        ScrollPart(true, ActivePart(true), top);
        ScrollPart(false, ActivePart(false), left);
    }

    internal void ScrollPart(bool rows, int part, int to)
    {
        if (_vm is { Shell.IsAway: true })
        {
            // Where the pages are cannot be asked now; and the picture stays as it was anyway.
            return;
        }
        to = Math.Clamp(to, (rows ? _down : _over).Least, Most(rows) - 1);
        var now = Place.First(rows, part);
        if (_plan is { GoesOn: false } plan && (rows ? plan.Rows : plan.Cols) is var bands)
        {
            // There is nothing after the last page; and what lies between two pages is passed over, whichever way one goes.
            to = bands.Of(to) is not (>= 0 and var b) ? LastOf(bands) : bands.At(b)!.Value.From is var begin && begin <= to ? to : to < now && b > 0 ? bands.At(b - 1)!.Value.To : begin;
        }
        if (to != now)
        {
            Hover(null);
            Place.Scroll(rows, part, to);
            _cellsDue = true;
            RedrawOverlay();
        }
    }

    private static int LastOf(Bands bands)
    {
        var i = 0;
        while (bands.At(i + 1) is not null)
        {
            i++;
        }
        return bands.At(i)?.To ?? 0;
    }

    // ---- Where one can go ----

    /// <summary>The cell is on one of the sheets of paper that are shown; where there is no paper every cell counts as such.</summary>
    private bool IsOnPaper(int row, int col)
    {
        if (_plan is not { GoesOn: false } plan)
        {
            return true;
        }
        // Its own page, or the one that is scrolled to for it, when its row (or column) is repeated there. Repeated on others only, it would not be found: scrolling goes to its own.
        static int On(Bands bands, (int First, int Last)? titles, int line) =>
            bands.Of(line) is >= 0 and var b && bands.At(b)!.Value.From is var from && (from <= line || titles is { } t && line >= t.First && line <= t.Last && from > t.Last) ? b : -1;
        return On(plan.Rows, plan.Settings.TitleRows, row) is >= 0 and var r && On(plan.Cols, plan.Settings.TitleCols, col) is >= 0 and var c && plan.Has(r, c);
    }

    /// <summary>Nobody gets to see this cell, however far he scrolls: it lies before the frozen rows or columns, or is on none of the pages that are shown.</summary>
    internal bool IsNowhere(CellPos at) => _vm is not null && Sheet.IsWorksheet && (at.Row < _down.Least - _down.Held || at.Col < _over.Least - _over.Held || !IsOnPaper(at.Row, at.Col));

    /// <summary>What is about to be asked goes by the window as it is now.</summary>
    private void Settle()
    {
        if (RenderSize.Width >= 1 && _vm is not null && (_cellsDue || _metrics is null))
        {
            LayOut();
        }
    }

    /// <summary>Of all these cells not one can be seen, however far somebody scrolls.</summary>
    internal bool IsNowhere(IReadOnlyList<Area> areas)
    {
        Settle();
        if (!Sheet.IsWorksheet)
        {
            return false;
        }
        var pages = _plan is { GoesOn: false } ? _vm!.EdgesOf(Sheet).Pages : null;
        return areas.All(a => a.Row2 < _down.Least - _down.Held || a.Col2 < _over.Least - _over.Held
            || pages is not null && !pages.Any(p => a.Overlaps(new Area(p.Row1, p.Col1, p.Row2, p.Col2))) && !IsOnPaper(a.Row1, a.Col1));
    }

    /// <summary>Nobody sees what would be typed.</summary>
    internal bool IsActiveNowhere()
    {
        Settle();
        return IsNowhere(Place.Active);
    }

    /// <summary>After another way of looking at the sheet: the active cell is one that can be seen.</summary>
    internal void LeaveNowhere()
    {
        if (RenderSize.Width < 1)
        {
            return;
        }
        LayOut();
        if (IsNowhere(Place.Active))
        {
            var to = Reach(Place.Active, 1, 1);
            Place.Go(to.Row, to.Col);
        }
    }

    /// <summary>The active cell has been hidden: the next one that can be seen takes its place.</summary>
    internal void LeaveHidden()
    {
        if (RenderSize.Width < 1)
        {
            return;
        }
        _metrics = null;
        LayOut();
        var at = Place.Active;
        if (SizeOf(true, at.Row) <= 0 || SizeOf(false, at.Col) <= 0)
        {
            var to = Reach(at, 0, 0);
            Place.Go(to.Row, to.Col);
        }
    }

    /// <summary>The cell one gets to on the way to another: that one, if it can be seen; otherwise the nearest that can.</summary>
    /// <param name="to">Where the way leads.</param>
    /// <param name="down">Upwards below zero, sideways zero.</param>
    /// <param name="right">To the left below zero.</param>
    internal CellPos Reach(CellPos to, int down, int right)
    {
        var (row, col) = (Math.Clamp(to.Row, _down.Least - _down.Held, A1.MaxRows - 1), Math.Clamp(to.Col, _over.Least - _over.Held, A1.MaxCols - 1));
        var (top, bottom, left, end) = (_down.Least - _down.Held, A1.MaxRows - 1, _over.Least - _over.Held, A1.MaxCols - 1);
        if (_plan is { GoesOn: false } && _vm!.EdgesOf(Sheet).Pages is { Count: > 0 } pages)
        {
            // Who goes up or down stays in his column if he can, who goes sideways in his row.
            var page = pages.MinBy(p => (Off(row, p.Row1, p.Row2), Off(col, p.Col1, p.Col2)) is var (r, c) && down != 0 && right == 0 ? ((long)c << 24) + r : ((long)r << 24) + c)!;
            if (!IsOnPaper(row, col) || Off(row, page.Row1, page.Row2) + Off(col, page.Col1, page.Col2) == 0)
            {
                // Also from a hidden cell of a page: the nearest one that is not hidden may be on no page.
                (row, col) = (Math.Clamp(row, page.Row1, page.Row2), Math.Clamp(col, page.Col1, page.Col2));
                (top, bottom, left, end) = (page.Row1, page.Row2, page.Col1, page.Col2);
            }
        }
        return new CellPos(Seen(true, row, down < 0, top, bottom), Seen(false, col, right < 0, left, end));
    }

    /// <summary>How far a line is from others.</summary>
    private static int Off(int at, int from, int to) => at < from ? from - at : at > to ? at - to : 0;

    /// <summary>The nearest cell on another sheet of paper further on in a direction: areas that are printed need not lie straight below or beside each other. Null when there is none.</summary>
    private CellPos? NextPaper(CellPos from, int down, int right)
    {
        if (_plan is not { GoesOn: false } || _vm!.EdgesOf(Sheet).Pages is not { } pages)
        {
            return null;
        }
        var (rows, isOn) = (down != 0, down + right > 0);
        int Ahead(PageCells p) => rows ? isOn ? p.Row1 - from.Row : from.Row - p.Row2 : isOn ? p.Col1 - from.Col : from.Col - p.Col2;
        if (pages.Where(p => Ahead(p) > 0).MinBy(p => ((long)Ahead(p) << 24) + (rows ? Off(from.Col, p.Col1, p.Col2) : Off(from.Row, p.Row1, p.Row2))) is not { } next)
        {
            return null;
        }
        var row = rows ? isOn ? next.Row1 : next.Row2 : Math.Clamp(from.Row, next.Row1, next.Row2);
        var col = !rows ? isOn ? next.Col1 : next.Col2 : Math.Clamp(from.Col, next.Col1, next.Col2);
        return new CellPos(Seen(true, row, !isOn, next.Row1, next.Row2), Seen(false, col, !isOn, next.Col1, next.Col2));
    }

    /// <summary>The nearest line that is not hidden, in one direction first, then in the other; the same one when all are.</summary>
    private int Seen(bool rows, int line, bool back, int least, int most)
    {
        if (SizeOf(rows, line) > 0)
        {
            return line;
        }
        int? On() => Lines(rows, line).TakeWhile(i => i <= most).Cast<int?>().FirstOrDefault(i => SizeOf(rows, i!.Value) > 0);
        int? Back()
        {
            for (var i = line - 1; i >= least; i--)
            {
                if (SizeOf(rows, i) > 0)
                {
                    return i;
                }
            }
            return null;
        }
        return (back ? Back() ?? On() : On() ?? Back()) ?? line;
    }

    /// <summary>Scrolls just as much as is needed to see a cell, in the part that has the keyboard.</summary>
    public void BringIntoView(int row, int col)
    {
        if (RenderSize.Width < 1 || _vm is null)
        {
            return;
        }
        if (_cellsDue || _metrics is null)
        {
            LayOut();
        }
        ScrollTo(Fit(true, row), Fit(false, col));
    }

    /// <summary>The first line to be seen, so that this one is seen as well.</summary>
    private int Fit(bool rows, int line)
    {
        var way = rows ? _down : _over;
        var part = ActivePart(rows);
        var first = Place.First(rows, part);
        if (line < way.Least)
        {
            return first;
        }
        if (line < first)
        {
            return line;
        }
        var room = way.To[part] - way.From[part];
        // From the wanted one backwards: the first one with which it still fits.
        var sum = SizeOf(rows, line);
        for (var i = line; ; i--)
        {
            if (Above(rows, i, room) + sum > room + 0.01)
            {
                // The wanted one may be larger than the window by itself.
                return Math.Min(line, i + 1);
            }
            if (i <= first || i - 1 < way.Least)
            {
                return i;
            }
            sum += Between(rows, i) + SizeOf(rows, i - 1);
        }
    }

    /// <summary>What is seen before a line that is the first one in its part: the margin of its page, and what is repeated on it. Where that would take most of the window, only the end of it is seen.</summary>
    private double Above(bool rows, int line, double room)
    {
        if (_plan is not { } plan || (rows ? plan.Rows : plan.Cols) is not { } bands || bands.Of(line) is not (>= 0 and var b) || bands.At(b)!.Value.From < line)
        {
            return 0;
        }
        var all = Lead(rows, room) + (plan.TitlesBefore(rows, line) is { } t ? Length(rows, t.First, t.Last) : 0);
        return all <= room * 0.65 ? all : room * 0.35;
    }

    /// <summary>The margins and the gap between a line and the one before it, where another page begins with it.</summary>
    private double Between(bool rows, int line)
    {
        if (_plan is not { } plan || (rows ? plan.Rows : plan.Cols) is not { } bands || bands.Of(line) is not (> 0 and var b) || bands.At(b)!.Value.From != line)
        {
            return 0;
        }
        var (whole, before, _, _) = plan.Along(rows);
        var last = bands.At(b - 1)!.Value;
        var used = Length(rows, last.From, last.To) + (plan.TitlesBefore(rows, last.From) is { } t ? Length(rows, t.First, t.Last) : 0);
        // As they are laid out: what is printed in the middle of the paper begins further down on it.
        return Math.Max(0.2 * before * Place.Zoom, ((whole - before) * Place.Zoom) - Middle(rows, b - 1) - used) + Gap + (before * Place.Zoom) + Middle(rows, b) + (plan.TitlesBefore(rows, line) is { } own ? Length(rows, own.First, own.Last) : 0);
    }

    // ---- The cut ----

    /// <summary>Another part gets the keyboard; what is selected stays.</summary>
    internal void EnterPart(bool low, bool right)
    {
        if (Place.Enter(low, right))
        {
            PartEntered?.Invoke();
            RedrawOverlay();
        }
    }

    /// <summary>Another part of the window has the keyboard.</summary>
    internal event Action? PartEntered;

    /// <summary>The parts there are, in the order in which one goes through them.</summary>
    internal IReadOnlyList<(bool Low, bool Right)> Parts => (_down.IsCut, _over.IsCut) switch
    {
        (true, true) => [(false, false), (false, true), (true, false), (true, true)],
        (true, _) => [(false, true), (true, true)],
        (_, true) => [(true, false), (true, true)],
        _ => [(true, true)],
    };

    /// <summary>Goes to the next part of a cut window; false after the last one.</summary>
    internal bool NextPart(bool back)
    {
        var parts = Parts;
        var to = parts.ToList().IndexOf((Place.IsLow, Place.IsRight)) + (back ? -1 : 1);
        if (to < 0 || to >= parts.Count)
        {
            return false;
        }
        GoTo(parts[to]);
        return true;
    }

    /// <summary>With the keys one gets to a cell that is seen in that part, and none of the parts scrolls: they show what somebody wants to compare.</summary>
    private void GoTo((bool Low, bool Right) part)
    {
        var before = Place.Active;
        EnterPart(part.Low, part.Right);
        bool IsInPart(CellPos at) => Panes().Any(p => _down.PartAt(p.Clip.Top + 1) == ActivePart(true) && _over.PartAt(p.Clip.Left + 1) == ActivePart(false) && at.Row >= _rows[p.Rows].Index && at.Row <= _rows[p.Rows + p.RowCount - 1].Index && at.Col >= _cols[p.Cols].Index && at.Col <= _cols[p.Cols + p.ColCount - 1].Index);
        if (IsInPart(before))
        {
            SayPart();
            return;
        }
        var to = Place.LeftAt(part.Low, part.Right) is { } known && IsInPart(known) ? known : Reach(new CellPos(Place.Top, Place.Left), 1, 1);
        Place.Go(to.Row, to.Col);
        Announce();
        SayPart();
    }

    /// <summary>In which part one is, for who does not see the bar between them.</summary>
    private void SayPart()
    {
        var words = new List<string>();
        if (_down.IsCut)
        {
            words.Add(Loc.Get(Place.IsLow ? "Cut_Lower" : "Cut_Upper"));
        }
        if (_over.IsCut)
        {
            words.Add(Loc.Get(Place.IsRight ? "Cut_RightPart" : "Cut_LeftPart"));
        }
        SayOnce(string.Join(", ", words));
    }

    /// <summary>The keyboard comes to the sheet from another part of the program: to the first of its parts, or the last.</summary>
    internal void EnterFirstPart(bool last)
    {
        if (Parts.Count > 1)
        {
            GoTo(last ? Parts[^1] : Parts[0]);
        }
    }

    /// <summary>There is room for two parts.</summary>
    internal bool HasRoomForCut(bool rows)
    {
        if (_cellsDue || _metrics is null)
        {
            LayOut();
        }
        return (rows ? RenderSize.Height - _colHead : RenderSize.Width - _rowHead) - CutBand >= 2 * LeastPart;
    }

    /// <summary>After a cut the keyboard is in the part in which the active cell is seen.</summary>
    internal void EnterPartOfCell()
    {
        LayOut();
        var at = Place.Active;
        // A cut goes through what was seen: the cell is in one part only.
        EnterPart(!(_down.IsCut && at.Row < Place.First(true, 1) && at.Row >= Place.First(true, 0)), !(_over.IsCut && at.Col < Place.First(false, 1) && at.Col >= Place.First(false, 0)));
    }

    /// <summary>The zoom with which a sheet of paper fits into the width of the window; not larger than the usual one, and not so small that nobody could read it.</summary>
    internal double ZoomForPaper(double usual)
    {
        var width = PageSettings.Of(Sheet).Size.Width * 96;
        var room = RenderSize.Width - Math.Max(40, _rowHead) - 60;
        return RenderSize.Width < 1 ? usual : Math.Clamp(Math.Floor(Math.Min(usual, room / width) * 20) / 20, 0.5, 4);
    }

    /// <summary>Where the window would be cut in the middle, between two rows or columns, at 100%.</summary>
    internal double MiddleCut(bool rows)
    {
        if (_cellsDue || _metrics is null)
        {
            LayOut();
        }
        var way = rows ? _down : _over;
        return OnEdge(rows, ((way.To[1] - way.From[0]) - CutBand) / 2);
    }

    /// <summary>The nearest place for the cut that leaves whole rows (or columns) before it.</summary>
    /// <param name="rows">Rows, not columns.</param>
    /// <param name="size">How much there would be before it, on the screen.</param>
    private double OnEdge(bool rows, double size)
    {
        var way = rows ? _down : _over;
        // The frozen ones let go when the window is cut: what is seen before it begins at the same place.
        double at = 0, best = 0;
        foreach (var i in Lines(rows, way.IsCut ? Place.First(rows, 0) : Place.First(rows, 1)))
        {
            if (at >= size + 400)
            {
                break;
            }
            var next = at + SizeOf(rows, i);
            if (Math.Abs(next - size) < Math.Abs(best - size) || best == 0)
            {
                best = next;
            }
            at = next;
        }
        return Math.Max(LeastPart, best) / Place.Zoom;
    }

    /// <summary>The next row (or column) in one direction that can be seen; without one the one beside it.</summary>
    internal int LineBeside(bool rows, int line, int by) => Beside(rows, line, by) ?? line + Math.Sign(by);

    /// <summary>The next row (or column) in one direction that is not hidden; null when there is none.</summary>
    private int? Beside(bool rows, int line, int by)
    {
        if (by > 0)
        {
            return Lines(rows, line + 1).Cast<int?>().FirstOrDefault(i => SizeOf(rows, i!.Value) > 0);
        }
        for (var i = line - 1; i >= 0; i--)
        {
            if (SizeOf(rows, i) > 0)
            {
                return i;
            }
        }
        return null;
    }

    /// <summary>The cut as it would be this many rows (or columns) further down (or right); null where it cannot go on.</summary>
    internal double? NextCut(bool rows, int by)
    {
        var way = rows ? _down : _over;
        if (!way.IsCut)
        {
            return null;
        }
        var size = way.To[0] - way.From[0];
        var edges = new List<double>();
        double at = 0;
        foreach (var i in Lines(rows, Place.First(rows, 0)))
        {
            if (at >= size + 2000 || edges.Count >= 5000)
            {
                break;
            }
            if (SizeOf(rows, i) is > 0 and var s)
            {
                at += s;
                edges.Add(at);
            }
        }
        var most = way.To[1] - way.From[0] - CutBand - LeastPart;
        var wanted = by > 0 ? edges.FindIndex(e => e > size + 1) + by - 1 : edges.FindLastIndex(e => e < size - 1) + by + 1;
        var found = wanted >= 0 && wanted < edges.Count ? edges[wanted] : by > 0 ? most : LeastPart;
        found = Math.Clamp(found, LeastPart, most);
        return Math.Abs(found - size) < 1 ? null : found / Place.Zoom;
    }

    // ---- The bars between the parts ----

    private CutBar? _cutDown;
    private CutBar? _cutOver;

    /// <summary>A bar that is being dragged: in which direction, how far from its edge it was taken hold of, and how much is before it now, at 100%.</summary>
    private (bool Rows, double Grab, double Size)? _cutDrag;

    /// <summary>The bar between two parts; null while there is none.</summary>
    internal CutBar? CutBarFor(bool rows) => IsCut(rows) ? rows ? _cutDown : _cutOver : null;

    private void ArrangeCuts()
    {
        foreach (var rows in (bool[])[true, false])
        {
            var bar = rows ? _cutDown : _cutOver;
            if (CutBarOf(rows) is not { } at)
            {
                if (bar is { Visibility: Visibility.Visible })
                {
                    if (bar.Walk.IsOn)
                    {
                        bar.Walk.End();
                    }
                    bar.Visibility = Visibility.Collapsed;
                }
                continue;
            }
            if (bar is null)
            {
                bar = new CutBar(this, rows);
                (_cutDown, _cutOver) = rows ? (bar, _cutOver) : (_cutDown, bar);
                // Below what one types into.
                _top.Children.Insert(rows ? 0 : Math.Min(1, _top.Children.Count), bar);
            }
            bar.Visibility = Visibility.Visible;
            Canvas.SetLeft(bar, at.X);
            Canvas.SetTop(bar, at.Y);
            (bar.Width, bar.Height) = (at.Width, at.Height);
            bar.Fit();
        }
    }

    internal void BeginCutDrag(bool rows, double at)
    {
        var way = rows ? _down : _over;
        _cutDrag = (rows, at - way.To[0], (way.To[0] - way.From[0]) / Place.Zoom);
    }

    /// <summary>The parts follow the mouse at once; the workbook hears of it when the bar is let go.</summary>
    internal void DragCut(double at)
    {
        if (_cutDrag is not var (rows, grab, size) || _vm is { Shell.IsAway: true })
        {
            return;
        }
        var now = CutAt(rows, at - grab);
        if (Math.Abs(now - size) > 0.5)
        {
            _cutDrag = (rows, grab, now);
            _cellsDue = true;
            RedrawOverlay();
        }
    }

    internal void EndCutDrag(bool keep)
    {
        if (_cutDrag is not var (rows, _, size))
        {
            return;
        }
        var way = rows ? _down : _over;
        var before = Sheet.Cut is { } cut ? rows ? cut.Down : cut.Across : 0;
        _cutDrag = null;
        _cellsDue = true;
        RedrawOverlay();
        if (keep && way.IsCut && Math.Abs(before - size) > 0.5)
        {
            _vm!.PutCut(rows, size);
        }
    }

    /// <summary>Where the bar between the parts is; null when there is none.</summary>
    internal Rect? CutBarOf(bool rows) => rows
        ? _down.IsCut ? new Rect(0, _down.To[0], RenderSize.Width, _down.From[1] - _down.To[0]) : null
        : _over.IsCut ? new Rect(_over.To[0], 0, _over.From[1] - _over.To[0], RenderSize.Height) : null;

    /// <summary>The place of the cut for a place of the mouse, on the edge of a row or column, at 100%.</summary>
    internal double CutAt(bool rows, double at)
    {
        var way = rows ? _down : _over;
        var size = Math.Clamp(at - way.From[0], LeastPart, Math.Max(LeastPart, way.To[1] - way.From[0] - CutBand - LeastPart));
        return OnEdge(rows, size);
    }
}
