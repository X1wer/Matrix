// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI.Grid;

namespace Matrix.Sheets.UI.Printing;

/// <summary>What one sheet of paper holds.</summary>
public sealed record PageCells(int Row1, int Row2, int Col1, int Col2);

/// <summary>What there is to be printed of a sheet; null for an empty one.</summary>
public sealed record PrintExtent(Area? Area)
{
    /// <summary>How far the last text of a row runs over the empty cells after it, where it does: to measure every one of them once more takes seconds in a long list.</summary>
    internal IReadOnlyDictionary<int, int> Reach { get; init; } = new Dictionary<int, int>();
}

/// <summary>
/// A sheet divided into pages: always black on white, whatever the colours on the screen are. A sheet that consists of
/// a chart is one page, filled by the chart.
/// </summary>
public sealed class SheetPages : DocumentPaginator
{
    private const double Inch = 96;

    private readonly Sheet _sheet;
    private readonly PageSettings _page;
    private readonly IReadOnlyList<PictureInfo> _pictures;
    private readonly CellPainter _painter;
    private readonly Metrics _metrics;
    private readonly DateTime _now;
    private readonly string _path;
    private readonly List<PageCells> _cells = [];
    private readonly double _headWidth;
    private readonly double _headHeight;
    private readonly PaneColors _colors;
    private readonly ChartInfo? _chart;
    private readonly NotePages? _notes;
    private readonly IReadOnlyList<ShownNote> _shown = [];
    private readonly Dictionary<string, (ImageSource Image, Size Size)> _headPictures = [];
    private readonly PageBreaks _breaks;
    private Size _size;

    /// <param name="sheet">The sheet.</param>
    /// <param name="page">How it is printed.</param>
    /// <param name="pictures">What lies on it.</param>
    /// <param name="path">The file, for the header.</param>
    /// <param name="now">The time, for the header.</param>
    /// <param name="only">Prints these areas instead of the sheet's print area.</param>
    /// <param name="extent">What <see cref="Extent"/> said about the sheet before, when that is known.</param>
    public SheetPages(Sheet sheet, PageSettings page, IReadOnlyList<PictureInfo> pictures, string path, DateTime now, IReadOnlyList<Area>? only = null, PrintExtent? extent = null)
    {
        _sheet = sheet;
        _page = page;
        // Buttons are for the screen.
        _pictures = [.. pictures.Where(p => p.Drawing.Prints)];
        _path = path;
        _now = now;
        _painter = new CellPainter(new TextMaker(1, FontWeights.Normal, PaperRatio.Fine), Colors.White, Colors.Black, false) { Plain = page.Plain, InsteadOfErrors = page.Errors };
        var rows = PaperRatio.OfRows(sheet);
        _metrics = new Metrics(sheet, 1, PaperRatio.Fine, _painter.Texts, rows.Ratio, rows.Usual);
        _breaks = PageBreaks.Of(sheet);
        _colors = new PaneColors(Brushes.White, page.GridLines ? Brushes.DarkGray : null, Brushes.White, Brushes.Gray, Brushes.DimGray);
        _size = new Size(page.Size.Width * Inch, page.Size.Height * Inch);
        foreach (var (place, picture) in PaperParts.PicturesOf(sheet))
        {
            if (WorkbookViewModel.Decode(picture.Image) is { } image)
            {
                _headPictures[place] = (image, new Size(picture.Width * 96 / 72, picture.Height * 96 / 72));
            }
        }
        if (!sheet.IsWorksheet)
        {
            _chart = pictures.FirstOrDefault(p => p.Chart is not null)?.Chart;
            if (_chart is not null)
            {
                _cells.Add(default!);
            }
            return;
        }
        if (page.Headings)
        {
            _headHeight = Math.Max(16, rows.Usual * TextMaker.Point);
            var last = extent?.Area?.Row2 ?? sheet.UsedArea.Row2;
            _headWidth = Math.Max(28, (_painter.Texts.DigitWidth(sheet.Book.Styles[0]) * (last + 1).ToString(CultureInfo.InvariantCulture).Length) + 8);
        }
        Extent = extent ?? (only is null && page.PrintArea is null ? Used() : new PrintExtent(null));
        IReadOnlyList<Area> areas = only ?? (page.PrintArea is null ? Extent.Area is { } all ? [all] : [] : page.AllAreas);
        Divide(areas);
        if (only is null && page.PrintArea is null)
        {
            LeaveOutBlankEnd();
        }
        if (page.Notes == NotesOnPaper.AsShown)
        {
            _shown = PaperParts.NotesOf(sheet);
        }
        if (page.Notes == NotesOnPaper.AtEnd && only is null)
        {
            _notes = new NotePages(sheet, new Size(RoomWidth, RoomHeight));
        }
    }

    /// <summary>What there is to be printed of the whole sheet; to look for it again takes time in a long list.</summary>
    public PrintExtent Extent { get; } = new(null);

    public Sheet Sheet => _sheet;

    public PageSettings Settings => _page;

    /// <summary>The numbers of the first and the last page in all that is printed, and the number the first one bears.</summary>
    private (int Index, int All, int Number) _place = (0, 0, 1);

    /// <summary>Tells these pages where they are among those of other sheets.</summary>
    internal void Among(int index, int all, int number) => _place = (index, all, number);

    /// <summary>From 1: what the sheet is multiplied with to fit.</summary>
    public double Scale { get; private set; } = 1;

    public IReadOnlyList<PageCells> Pages => _cells;

    /// <summary>The areas that are printed, each of which begins a page.</summary>
    public IReadOnlyList<Area> Areas { get; private set; } = [];

    /// <summary>
    /// The pages cannot lie beside and below each other as the cells do: areas are printed that share some of their rows (or columns), but not all of them. On the screen a row could then
    /// not be in one place.
    /// </summary>
    public bool IsRagged
    {
        get
        {
            static bool Overlap(IEnumerable<(int From, int To)> of)
            {
                var last = -1;
                foreach (var (from, to) in of.Distinct().Order())
                {
                    if (from <= last)
                    {
                        return true;
                    }
                    last = to;
                }
                return false;
            }
            return _ragged ??= Areas.Count > 1 && (Overlap(_cells.Select(p => (p.Row1, p.Row2))) || Overlap(_cells.Select(p => (p.Col1, p.Col2))));
        }
    }

    private bool? _ragged;

    /// <summary>The file as the header names it.</summary>
    internal string FileName => _path;

    /// <summary>The room of the printed column letters (or row numbers), before anything is made smaller.</summary>
    internal double HeadOf(bool rows) => rows ? _headHeight : _headWidth;

    /// <summary>The same pages for the screen, where the sheet goes on after the last filled one.</summary>
    public PaperPlan ForScreen()
    {
        var all = Areas.Select(a => (Rows: RowsOf(a), Cols: ColsOf(a))).ToList();
        if (_page.PrintArea is null)
        {
            // From the first cell on as many as there are; the last printed one has room for more than what is on it now.
            return new PaperPlan(this, new Bands([], from => Next(true, from)), new Bands([], from => Next(false, from)), true);
        }
        static IEnumerable<(int, int)> Bands(IEnumerable<(int From, int To)> of) => of.Distinct().OrderBy(b => b.From).ThenBy(b => b.To);
        return new PaperPlan(this, new Bands(Bands(all.SelectMany(a => a.Rows)), null), new Bands(Bands(all.SelectMany(a => a.Cols)), null), false);
    }

    /// <summary>What is on the page that begins with this row or column, whether it is filled or not; null when nothing is seen from here to the end of the sheet.</summary>
    private (int From, int To)? Next(bool rows, int from)
    {
        var (last, room, size, breaks, repeated) = rows ? (A1.MaxRows, RoomForRows, (Func<int, double>)_metrics.RowHeight, BreaksIn(true), (Func<int, double>)TitlesAbove) : (A1.MaxCols, RoomForCols, _metrics.ColWidth, BreaksIn(false), TitlesBeside);
        double sum = 0, left = room - repeated(from) + Slack;
        var i = from;
        for (; i < last; i++)
        {
            var s = size(i);
            if (sum > 0 && (sum + s > left || breaks.Contains(i)))
            {
                break;
            }
            if (sum == 0 && breaks.Contains(i))
            {
                (from, left) = (i, room - repeated(i) + Slack);
            }
            sum += s;
        }
        return sum > 0 ? (from, i - 1) : null;
    }

    internal double SizeOf(bool rows, int line) => (rows ? _metrics.RowHeight(line) : _metrics.ColWidth(line)) * Scale;

    /// <summary>The sizes of rows and columns on this paper, for a screen: not in its pixels, whoever draws them puts them there.</summary>
    internal Metrics MetricsFor(double zoom, double pixels) => new(_sheet, zoom, pixels, _painter.Texts, PaperRatio.OfRows(_sheet).Ratio, PaperRatio.OfRows(_sheet).Usual) { IsExact = true, PaperDots = PaperRatio.Fine * Scale };

    /// <summary>How small everything has to be printed so that these rows (or columns) fit on one page, in percent: no larger than now. Null when that would be smaller than a tenth.</summary>
    public int? ScaleFor(bool rows, int from, int to)
    {
        var before = (int)Math.Round(Scale * 100);
        try
        {
            for (var percent = before; percent >= 10; percent--)
            {
                SetScale(percent);
                double sum = 0;
                for (var i = from; i <= to; i++)
                {
                    sum += rows ? _metrics.RowHeight(i) : _metrics.ColWidth(i);
                }
                if (sum <= (rows ? RoomForRows - TitlesAbove(from) : RoomForCols - TitlesBeside(from)) + Slack)
                {
                    return percent;
                }
            }
            return null;
        }
        finally
        {
            SetScale(before);
        }
    }

    private double RoomWidth => Math.Max(20, _size.Width - ((_page.Left + _page.Right) * Inch));

    private double RoomHeight => Math.Max(20, _size.Height - ((_page.Top + _page.Bottom) * Inch));

    private readonly Dictionary<int, bool> _seen = [];

    /// <summary>Something of a cell can be seen on paper: what is in it, or its border or colour.</summary>
    private bool IsSeen(Cell cell)
    {
        if (!cell.IsBlank)
        {
            return true;
        }
        if (!_seen.TryGetValue(cell.Style, out var seen))
        {
            var s = _sheet.Book.Styles[cell.Style];
            _seen[cell.Style] = seen = s.HasBorder || s.Fill is { } f && f != Rgb.White;
        }
        return seen;
    }

    /// <summary>
    /// Whole pages with nothing on them come out where the filled cells do not make a rectangle. In the middle they keep the others in their places; at the end they are only wasted paper. Excel
    /// leaves them out as well (but not when the sheet is fitted to a number of pages, or notes come after it).
    /// </summary>
    private void LeaveOutBlankEnd()
    {
        while (_cells.Count > 1 && IsBlankPage(_cells[^1]))
        {
            _cells.RemoveAt(_cells.Count - 1);
        }
    }

    private bool IsBlankPage(PageCells page)
    {
        // What is repeated on it counts, too.
        List<(int From, int To)> rows = [(page.Row1, page.Row2)], cols = [(page.Col1, page.Col2)];
        if (_page.TitleRows is { } above && page.Row1 > above.Last)
        {
            rows.Add((above.First, Math.Min(above.Last, above.First + MaxTitles)));
        }
        if (_page.TitleCols is { } beside && page.Col1 > beside.Last)
        {
            cols.Add((beside.First, Math.Min(beside.Last, beside.First + MaxTitles)));
        }
        return rows.All(r => cols.All(c => IsBlank(new Area(r.From, c.From, r.To, c.To))));
    }

    private bool IsBlank(Area a)
    {
        foreach (var (r, c, cell) in _sheet.Cells.In(a))
        {
            if (IsSeen(cell) && _metrics.RowHeight(r) > 0 && _metrics.ColWidth(c) > 0)
            {
                return false;
            }
        }
        if (_sheet.TableLooks.Areas.Any(t => t.Intersect(a) is not null) || _sheet.Sparks.All.Any(s => a.Contains(s.At.Row, s.At.Col)) || (_drawn ??= [.. _pictures.Select(PlaceOf)]).Any(d => d.Intersect(a) is not null))
        {
            return false;
        }
        // The words of a merged cell stand somewhere in it, by themselves at its lower end; and notes lie where they are shown.
        if (_sheet.Merges.Any(m => m.Intersect(a) is not null && _sheet.Cells.Get(m.Row1, m.Col1) is { } cell && IsSeen(cell))
            || _page.Notes == NotesOnPaper.AsShown && PaperParts.NotesOf(_sheet).Any(n => new Area(n.From.Row, n.From.Col, Math.Max(n.From.Row, n.To.Row), Math.Max(n.From.Col, n.To.Col)).Intersect(a) is not null))
        {
            return false;
        }
        for (var r = a.Row1; r <= a.Row2; r++)
        {
            // A long text that begins on the page before.
            if (Extent.Reach.TryGetValue(r, out var to) && to >= a.Col1)
            {
                return false;
            }
        }
        return true;
    }

    private List<Area>? _drawn;

    /// <summary>The cells something lies on, with what looks out of its box.</summary>
    private Area PlaceOf(PictureInfo p)
    {
        var d = p.Drawing;
        var (row, col) = (d.From.Row, d.From.Col);
        if (d.To is { } to)
        {
            (row, col) = (to.Row, to.Col);
        }
        else
        {
            const double Emu = 9525;
            for (var left = (d.FromOffset.Y + d.Size.Y) / Emu; row < d.From.Row + 2000 && (left -= _metrics.RowHeight(row)) > 0; row++)
            {
            }
            for (var left = (d.FromOffset.X + d.Size.X) / Emu; col < d.From.Col + 500 && (left -= _metrics.ColWidth(col)) > 0; col++)
            {
            }
        }
        if (p.Shape is not null)
        {
            // What looks out of its box, like the tip of a speech bubble, is printed too.
            var room = new DrawingRoom(_metrics);
            var at = room.RectOf(d);
            var reach = ShapePainter.ReachOf(p.Shape.Part, at.Size);
            if (reach.Right > at.Width + 1 || reach.Bottom > at.Height + 1)
            {
                var end = room.PlaceOf(new Rect(at.X, at.Y, Math.Max(1, reach.Right), Math.Max(1, reach.Bottom))).To;
                (row, col) = (Math.Max(row, end.Row), Math.Max(col, end.Col));
            }
        }
        return new Area(Math.Min(d.From.Row, row), Math.Min(d.From.Col, col), row, col);
    }

    /// <summary>The filled cells and what lies on them, from the first cell on; null for an empty sheet.</summary>
    private PrintExtent Used()
    {
        int row = -1, col = -1, at = -1;
        var isRow = false;
        var widths = new Dictionary<int, bool>();
        var ends = new Dictionary<int, int>();
        foreach (var (r, c, cell) in _sheet.Cells.In(Area.Whole))
        {
            if (r != at)
            {
                (at, isRow) = (r, _metrics.RowHeight(r) > 0);
            }
            // What is hidden is not printed, and nothing is that lies before it.
            if (!isRow || !IsSeen(cell))
            {
                continue;
            }
            if (!widths.TryGetValue(c, out var isCol))
            {
                widths[c] = isCol = _metrics.ColWidth(c) > 0;
            }
            if (!isCol)
            {
                continue;
            }
            (row, col) = (Math.Max(row, r), Math.Max(col, c));
            if (!cell.IsBlank)
            {
                ends[r] = Math.Max(c, ends.GetValueOrDefault(r));
            }
        }
        foreach (var a in _sheet.TableLooks.Areas)
        {
            // The stripes of a table can be seen where its cells are empty, too.
            (row, col) = (Math.Max(row, a.Row2), Math.Max(col, a.Col2));
        }
        foreach (var s in _sheet.Sparks.All)
        {
            (row, col) = (Math.Max(row, s.At.Row), Math.Max(col, s.At.Col));
        }
        var filled = col;
        var reach = new Dictionary<int, int>();
        foreach (var (r, c) in ends)
        {
            var to = ReachOf(r, c, filled);
            col = Math.Max(col, to);
            // One in the middle of its cell runs over as well, but makes no page of its own.
            if (Math.Max(to, _sheet.LookAt(r, c).HAlign is HAlign.Center or HAlign.CenterAcross ? ReachOf(r, c, filled, isCentred: true) : c) is var far && far > c)
            {
                reach[r] = far;
            }
        }
        foreach (var m in _sheet.Merges.Where(m => m.Row1 <= row && m.Col1 <= col))
        {
            (row, col) = (Math.Max(row, m.Row2), Math.Max(col, m.Col2));
        }
        foreach (var a in _drawn = [.. _pictures.Select(PlaceOf)])
        {
            (row, col) = (Math.Max(row, a.Row2), Math.Max(col, a.Col2));
        }
        return new PrintExtent(row < 0 ? null : new Area(0, 0, row, col)) { Reach = reach };
    }

    /// <summary>The column up to which the last text of a row runs over the empty cells after it: that is printed too.</summary>
    private int ReachOf(int row, int col, int filled, bool isCentred = false)
    {
        var s = _sheet.LookAt(row, col);
        var v = _sheet.ValueAt(row, col);
        if (!v.IsText || v.Text.Length * s.FontSize * TextMaker.Point * 1.1 < _metrics.ColWidth(col) || CellPainter.Wraps(s) || s.Shrink || s.Rotation != 0 || s.HAlign is not (HAlign.General or HAlign.Left) && !(isCentred && s.HAlign is (HAlign.Center or HAlign.CenterAcross))
            || _metrics.RowHeight(row) <= 0 || _metrics.ColWidth(col) <= 0 || _sheet.MergeAt(row, col) is not null)
        {
            return col;
        }
        var digit = _painter.Texts.DigitWidth(_sheet.Book.Styles[0]);
        var width = _painter.Prepare(_sheet, row, col, s, _metrics.ColWidth(col), 1, digit)?.Width ?? 0;
        if (s.HAlign == HAlign.Center)
        {
            width = (width + _metrics.ColWidth(col)) / 2;
        }
        for (width -= _metrics.ColWidth(col); width > 0 && col < filled + 100 && col + 1 < A1.MaxCols; width -= _metrics.ColWidth(col))
        {
            col++;
        }
        return col;
    }

    /// <summary>A print area may take in the whole sheet, which would be a thousand million pages: nobody has so much paper, and no computer the memory for their list.</summary>
    internal const int MostPages = 100_000;

    private void Divide(IReadOnlyList<Area> areas)
    {
        var used = _sheet.UsedArea;
        var all = areas.Select(a => a with { Row2 = a.IsWholeCols ? Math.Max(a.Row1, used.Row2) : a.Row2, Col2 = a.IsWholeRows ? Math.Max(a.Col1, used.Col2) : a.Col2 }).ToList();
        Areas = all;
        if (all.Count == 0)
        {
            SetScale(Math.Clamp(_page.Scale, 10, 400));
            return;
        }
        // Whole percents, as in other programs: the same number stands in the file and in the settings.
        var percent = Math.Clamp(_page.Scale, 10, 400);
        if (_page.FitWidth || _page.FitHeight)
        {
            percent = 100;
            foreach (var a in all)
            {
                percent = Math.Min(percent, _page.FitWidth ? Guess(a.Col1, a.Col2, _metrics.ColWidth, RoomWidth, _headWidth, _page.Wide) : 100);
                percent = Math.Min(percent, _page.FitHeight ? Guess(a.Row1, a.Row2, _metrics.RowHeight, RoomHeight, _headHeight, _page.Tall) : 100);
            }
            // Smaller than a tenth nobody could read: then it takes more pages.
            for (; percent > 10; percent--)
            {
                SetScale(percent);
                if (all.All(a => (!_page.FitWidth || ColsOf(a, _page.Wide + 1).Count <= _page.Wide) && (!_page.FitHeight || RowsOf(a, _page.Tall + 1).Count <= _page.Tall)))
                {
                    break;
                }
            }
        }
        SetScale(percent);
        foreach (var a in all)
        {
            if (_cells.Count >= MostPages)
            {
                break;
            }
            List<(int From, int To)> rows = RowsOf(a), cols = ColsOf(a);
            if (_page.OverThenDown)
            {
                _cells.AddRange(rows.SelectMany(r => cols.Select(c => new PageCells(r.From, r.To, c.From, c.To))).Take(MostPages - _cells.Count));
            }
            else
            {
                _cells.AddRange(cols.SelectMany(c => rows.Select(r => new PageCells(r.From, r.To, c.From, c.To))).Take(MostPages - _cells.Count));
            }
        }
    }

    /// <summary>The largest scale at which so much may fit on so many pages; what is lost at their ends is not counted.</summary>
    private static int Guess(int from, int to, Func<int, double> size, double room, double head, int pages)
    {
        double sum = 0;
        for (var i = from; i <= to; i++)
        {
            sum += size(i);
        }
        return sum <= 0 ? 100 : Math.Clamp((int)Math.Ceiling(100 * pages * room / (sum + (pages * head))) + 1, 10, 100);
    }

    private void SetScale(int percent)
    {
        Scale = percent / 100.0;
        // Every row and column is a whole number of dots high and wide after it has been made smaller.
        _metrics.SetDots(PaperRatio.Fine * Scale);
    }

    private double Sum(int from, int to, Func<int, double> size)
    {
        double sum = 0;
        for (var i = from; i <= Math.Min(to, from + MaxTitles); i++)
        {
            sum += size(i);
        }
        return sum;
    }

    /// <summary>Excel leaves about a point at the bottom and at the right: 508 of the smallest rows are on a page, although there is room for 509.</summary>
    private const double Reserve = 10 / PaperRatio.Fine;

    /// <summary>More rows or columns are not repeated on every page.</summary>
    internal const int MaxTitles = 200;

    /// <summary>For what is lost in the last digits.</summary>
    private const double Slack = 0.01;

    private double RoomForRows => ((RoomHeight - Reserve) / Scale) - _headHeight;

    private double RoomForCols => ((RoomWidth - Reserve) / Scale) - _headWidth;

    private double TitlesAbove(int row) => _page.TitleRows is { } t && row > t.Last ? Sum(t.First, t.Last, _metrics.RowHeight) : 0;

    private double TitlesBeside(int col) => _page.TitleCols is { } t && col > t.Last ? Sum(t.First, t.Last, _metrics.ColWidth) : 0;

    /// <summary>Fitted to a number of pages, the breaks set by hand in that direction do not count.</summary>
    private HashSet<int> BreaksIn(bool rows) => (rows ? _page.FitHeight : _page.FitWidth) ? [] : rows ? _rowBreaks ??= [.. _breaks.Rows] : _colBreaks ??= [.. _breaks.Cols];

    private HashSet<int>? _rowBreaks;
    private HashSet<int>? _colBreaks;

    private List<(int From, int To)> RowsOf(Area a, int most = int.MaxValue)
    {
        var titles = _page.TitleRows is { } t ? TitlesAbove(t.Last + 1) : 0;
        return Split(a.Row1, a.Row2, RoomForRows, _metrics.RowHeight, BreaksIn(true), r => _page.TitleRows is { } x && r > x.Last ? titles : 0, most);
    }

    private List<(int From, int To)> ColsOf(Area a, int most = int.MaxValue)
    {
        var titles = _page.TitleCols is { } t ? TitlesBeside(t.Last + 1) : 0;
        return Split(a.Col1, a.Col2, RoomForCols, _metrics.ColWidth, BreaksIn(false), c => _page.TitleCols is { } x && c > x.Last ? titles : 0, most);
    }

    private static List<(int From, int To)> Split(int first, int last, double room, Func<int, double> size, HashSet<int> breaks, Func<int, double> repeated, int most)
    {
        var pages = new List<(int, int)>();
        var from = first;
        double sum = 0;
        for (var i = first; i <= last && pages.Count < most; i++)
        {
            var s = size(i);
            var full = sum + s > room - repeated(from) + Slack && sum > 0;
            if (i > from && (full || breaks.Contains(i)))
            {
                if (sum > 0)
                {
                    pages.Add((from, i - 1));
                }
                from = i;
                sum = 0;
            }
            sum += s;
        }
        if (sum > 0 && pages.Count < most)
        {
            pages.Add((from, last));
        }
        return pages;
    }

    public override bool IsPageCountValid => true;

    public override int PageCount => _cells.Count + (_notes?.Count ?? 0);

    public override Size PageSize
    {
        get => _size;
        set => _size = value;
    }

    public override IDocumentPaginatorSource? Source => null;

    public override DocumentPage GetPage(int pageNumber)
    {
        if (pageNumber < 0 || pageNumber >= PageCount)
        {
            return DocumentPage.Missing;
        }
        _sheet.Book.RuleTimes.Rest();
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            Draw(dc, pageNumber);
        }
        var all = new Rect(_size);
        return new DocumentPage(visual, _size, all, all);
    }

    private double LeftEdge => _page.Left * Inch;

    private double TopEdge => _page.Top * Inch;

    private void Draw(DrawingContext dc, int number)
    {
        dc.DrawRectangle(Brushes.White, null, new Rect(_size));
        if (_chart is not null)
        {
            var room = new Size(RoomWidth, RoomHeight);
            _painter.Charts.Draw(dc, _chart, new Rect(new Point(LeftEdge, TopEdge), room), UI.Charts.ChartView.ZoomFor(room, UI.Charts.ChartView.Usual), 0);
            DrawEnds(dc, number, 1);
            return;
        }
        if (number >= _cells.Count)
        {
            _notes!.Draw(dc, number - _cells.Count, new Point(LeftEdge, TopEdge));
            DrawEnds(dc, number, 1);
            return;
        }
        var l = Lay(number);
        dc.PushTransform(new MatrixTransform(Scale, 0, 0, Scale, l.Left, l.Top));
        const double Line = 0.75;
        var drawer = new PaneDrawer(_painter, _metrics, 1, l.Rows, l.Cols, _colors, Line, onPaper: true);
        void Part(int row, int rows, int col, int cols)
        {
            if (rows == 0 || cols == 0)
            {
                return;
            }
            double x1 = l.Cols[col].At, y1 = l.Rows[row].At, w = l.Cols[col + cols - 1].End - x1, h = l.Rows[row + rows - 1].End - y1;
            // Border lines lie across the edge of a cell: half a line more room at every side.
            var pane = new Pane(row, rows, col, cols, new Rect(x1, y1, w, h));
            dc.PushClip(new RectangleGeometry(new Rect(x1 - 2, y1 - 2, w + 4, h + 4)));
            drawer.Draw(dc, pane);
            drawer.DrawPictures(dc, pane, _pictures);
            foreach (var n in _shown)
            {
                DrawNote(dc, n, drawer.TrueRect(Area.Of(n.From.Row, n.From.Col), pane), drawer.TrueRect(Area.Of(n.To.Row, n.To.Col), pane), pane.Clip);
            }
            dc.Pop();
        }
        var (tr, tc) = (l.TitleRows, l.TitleCols);
        Part(0, tr, 0, tc);
        Part(0, tr, tc, l.Cols.Count - tc);
        Part(tr, l.Rows.Count - tr, 0, tc);
        Part(tr, l.Rows.Count - tr, tc, l.Cols.Count - tc);
        if (_page.GridLines && !_page.Headings)
        {
            dc.DrawRectangle(null, new Pen(Brushes.DarkGray, Line), new Rect(0, 0, l.Width, l.Height));
        }
        if (_page.Headings)
        {
            DrawHeads(dc, l.Rows, l.Cols, l.Width, l.Height, Line);
        }
        dc.Pop();
        DrawEnds(dc, number, _page.EndsScale ? Scale : 1);
    }

    /// <summary>Where the rows and columns of a page lie, those repeated on every page first; and where the whole of it does, on the paper.</summary>
    private sealed record Layout(List<Strip> Rows, List<Strip> Cols, int TitleRows, int TitleCols, double Width, double Height, double Left, double Top);

    private Layout Lay(int number)
    {
        var cells = _cells[number];
        static void Add(List<Strip> list, int from, int to, ref double at, Func<int, double> size)
        {
            for (var i = from; i <= to; i++)
            {
                if (size(i) is > 0 and var s)
                {
                    list.Add(new Strip(i, at, s));
                    at += s;
                }
            }
        }
        List<Strip> rows = [], cols = [];
        double x = _headWidth, y = _headHeight;
        if (_page.TitleRows is { } t && cells.Row1 > t.Last)
        {
            Add(rows, t.First, Math.Min(t.Last, t.First + MaxTitles), ref y, _metrics.RowHeight);
        }
        var titleRows = rows.Count;
        Add(rows, cells.Row1, cells.Row2, ref y, _metrics.RowHeight);
        if (_page.TitleCols is { } c && cells.Col1 > c.Last)
        {
            Add(cols, c.First, Math.Min(c.Last, c.First + MaxTitles), ref x, _metrics.ColWidth);
        }
        var titleCols = cols.Count;
        Add(cols, cells.Col1, cells.Col2, ref x, _metrics.ColWidth);
        return new Layout(rows, cols, titleRows, titleCols, x, y, LeftEdge + (_page.Center ? Math.Max(0, (RoomWidth - (x * Scale)) / 2) : 0), TopEdge + (_page.CenterDown ? Math.Max(0, (RoomHeight - (y * Scale)) / 2) : 0));
    }

    /// <summary>For tests: the middle of the cells in the corners of a page, those that are repeated on it left out, on the paper.</summary>
    internal IEnumerable<(int Row, int Col, Point At)> CornersOn(int number)
    {
        var l = Lay(number);
        foreach (var r in new[] { l.TitleRows, (l.TitleRows + l.Rows.Count) / 2, l.Rows.Count - 1 }.Distinct())
        {
            foreach (var c in new[] { l.TitleCols, (l.TitleCols + l.Cols.Count) / 2, l.Cols.Count - 1 }.Distinct())
            {
                yield return (l.Rows[r].Index, l.Cols[c].Index, new Point(l.Left + ((l.Cols[c].At + (l.Cols[c].Size / 2)) * Scale), l.Top + ((l.Rows[r].At + (l.Rows[r].Size / 2)) * Scale)));
            }
        }
    }

    private List<Link>? _links;

    /// <summary>The links to other places in the world on a page, and where they lie on the paper.</summary>
    public IEnumerable<(Rect At, string Address)> LinksOn(int pageNumber)
    {
        if (_chart is not null || pageNumber < 0 || pageNumber >= _cells.Count || _sheet.Links.IsEmpty)
        {
            yield break;
        }
        var l = Lay(pageNumber);
        var rows = l.Rows.ToLookup(r => r.Index);
        var cols = l.Cols.ToLookup(c => c.Index);
        // What the program itself would not open ("https://bank.example@other.example") must not be clicked in the PDF by somebody else either.
        _links ??= [.. _sheet.Links.All.Where(k => k.Address is { Length: > 0 }).Take(100_000).Select(k => k with { Address = Matrix.Sheets.Editing.LinkTarget.From(k.Address)?.Address }).Where(k => k.Address is not null)];
        foreach (var link in _links)
        {
            var a = link.Area;
            foreach (var r in a.Row1 == a.Row2 ? rows[a.Row1] : l.Rows.Where(r => r.Index >= a.Row1 && r.Index <= a.Row2))
            {
                foreach (var c in a.Col1 == a.Col2 ? cols[a.Col1] : l.Cols.Where(c => c.Index >= a.Col1 && c.Index <= a.Col2))
                {
                    yield return (new Rect(l.Left + (c.At * Scale), l.Top + (r.At * Scale), c.Size * Scale, r.Size * Scale), link.Address!);
                }
            }
        }
    }

    /// <summary>A note as it is shown on the sheet: a yellow slip.</summary>
    private void DrawNote(DrawingContext dc, ShownNote n, Rect from, Rect to, Rect clip)
    {
        double x1 = from.Left + Math.Min(from.Width, n.FromOffset.X), y1 = from.Top + Math.Min(from.Height, n.FromOffset.Y), x2 = to.Left + Math.Min(to.Width, n.ToOffset.X), y2 = to.Top + Math.Min(to.Height, n.ToOffset.Y);
        if (x2 - x1 < 4 || y2 - y1 < 4 || !new Rect(x1, y1, x2 - x1, y2 - y1).IntersectsWith(clip))
        {
            return;
        }
        var box = new Rect(x1, y1, x2 - x1, y2 - y1);
        dc.DrawRectangle(_page.Plain ? Brushes.White : new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xE1)), new Pen(Brushes.Black, 0.75), box);
        var text = new FormattedText(n.Note.AllText, _sheet.Book.Culture, FlowDirection.LeftToRight, new Typeface(FontNames.Family("Tahoma"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), 9 * TextMaker.Point, Brushes.Black, 1)
        {
            MaxTextWidth = Math.Max(4, box.Width - 8), MaxTextHeight = Math.Max(4, box.Height - 4), Trimming = TextTrimming.WordEllipsis,
        };
        dc.DrawText(text, new Point(box.Left + 4, box.Top + 2));
    }

    /// <summary>What stands above and below the content of a page.</summary>
    /// <param name="dc">Where to.</param>
    /// <param name="number">The page.</param>
    /// <param name="ends">How much smaller header and footer become.</param>
    /// <param name="ink">For what has no colour of its own; null for black.</param>
    internal void DrawEnds(DrawingContext dc, int number, double ends, Brush? ink = null)
    {
        var index = _place.Index + number;
        var normal = _sheet.Book.Styles[0];
        var values = new HeaderText.Values(_place.Number + number, _place.All > 0 ? _place.All : PageCount, _now, _sheet.Name, Path.GetFileName(_path), Path.GetDirectoryName(_path) is { Length: > 0 } d ? d + "\\" : "", _sheet.Book.Culture)
        {
            Font = normal.FontName, Size = normal.FontSize, Colors = _sheet.Book.Styles.Colors,
        };
        // The first of all pages, and every second one, whatever numbers they bear.
        var (header, footer, which) = _page.OtherFirst && index == 0 ? (_page.FirstHeader, _page.FirstFooter, "FIRST") : _page.OtherEven && index % 2 == 1 ? (_page.EvenHeader, _page.EvenFooter, "EVEN") : (_page.Header, _page.Footer, "");
        const double Usual = 0.75;
        var left = (_page.EndsAlign ? _page.Left : Usual) * Inch;
        var width = Math.Max(20, _size.Width - left - ((_page.EndsAlign ? _page.Right : Usual) * Inch));
        (ImageSource, Size)?[] Pictures(char end) => [.. "LCR".Select(c => _headPictures.TryGetValue($"{c}{end}{which}", out var p) ? p : ((ImageSource, Size)?)null)];
        HeaderText.Draw(dc, HeaderText.Parse(header, values), left, width, _page.HeaderAt * Inch, false, ends, Pictures('H'), ink);
        HeaderText.Draw(dc, HeaderText.Parse(footer, values), left, width, _size.Height - (_page.FooterAt * Inch), true, ends, Pictures('F'), ink);
    }

    private void DrawHeads(DrawingContext dc, List<Strip> rows, List<Strip> cols, double right, double bottom, double line)
    {
        var pen = new Pen(Brushes.DarkGray, line);
        void Label(string text, Rect r)
        {
            var ft = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 12, Brushes.Black, 1);
            dc.DrawRectangle(null, pen, r);
            dc.DrawText(ft, new Point(r.Left + ((r.Width - ft.Width) / 2), r.Top + ((r.Height - ft.Height) / 2)));
        }
        foreach (var c in cols)
        {
            Label(A1.Col(c.Index), new Rect(c.At, 0, c.Size, _headHeight));
        }
        foreach (var r in rows)
        {
            Label((r.Index + 1).ToString(CultureInfo.InvariantCulture), new Rect(0, r.At, _headWidth, r.Size));
        }
        dc.DrawRectangle(null, pen, new Rect(0, 0, right, bottom));
    }
}
