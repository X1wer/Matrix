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
    private readonly (double Header, double Footer) _hf;
    private readonly bool _middle;
    private readonly int _firstNumber = 1;
    private readonly ChartInfo? _chart;
    private Size _size;

    /// <param name="only">Prints this area instead of the sheet's print area.</param>
    public SheetPages(Sheet sheet, PageSettings page, IReadOnlyList<PictureInfo> pictures, string path, DateTime now, Area? only = null)
    {
        _sheet = sheet;
        _page = page;
        // Buttons are for the screen.
        _pictures = [.. pictures.Where(p => p.Drawing.Prints)];
        _path = path;
        _now = now;
        _painter = new CellPainter(new TextMaker(1, FontWeights.Normal), Colors.White, Colors.Black, false);
        _metrics = new Metrics(sheet, 1, 1, _painter.Texts);
        _colors = new PaneColors(Brushes.White, page.GridLines ? Brushes.DarkGray : null, Brushes.White, Brushes.Gray, Brushes.DimGray);
        _size = new Size(page.Size.Width * Inch, page.Size.Height * Inch);
        double Number(string part, string name, double missing) => double.TryParse((string?)sheet.Element(part)?.Attribute(name), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v is >= 0 and < 1e6 ? v : missing;
        _hf = (Number("pageMargins", "header", 0.3), Number("pageMargins", "footer", 0.3));
        _middle = Sheet.Flag(sheet.Element("printOptions"), "verticalCentered", false);
        if (Sheet.Flag(sheet.Element("pageSetup"), "useFirstPageNumber", false))
        {
            _firstNumber = (int)Number("pageSetup", "firstPageNumber", 1);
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
            _headWidth = 40;
            _headHeight = 20;
        }
        if ((only ?? page.PrintArea ?? Used()) is { } area)
        {
            Divide(area);
        }
    }

    /// <summary>From 1: what the sheet is multiplied with to fit.</summary>
    public double Scale { get; private set; } = 1;

    public IReadOnlyList<PageCells> Pages => _cells;

    private double RoomWidth => Math.Max(20, _size.Width - ((_page.Left + _page.Right) * Inch));

    private double RoomHeight => Math.Max(20, _size.Height - ((_page.Top + _page.Bottom) * Inch));

    /// <summary>The filled cells and what lies on them, from the first cell on; null for an empty sheet.</summary>
    private Area? Used()
    {
        int row = -1, col = -1;
        var visible = new Dictionary<int, bool>();
        var ends = new Dictionary<int, int>();
        foreach (var (r, c, cell) in _sheet.Cells.In(Area.Whole))
        {
            if (cell.IsBlank)
            {
                // Empty cells count when something can be seen of them.
                if (!visible.TryGetValue(cell.Style, out var seen))
                {
                    var s = _sheet.Book.Styles[cell.Style];
                    visible[cell.Style] = seen = s.HasBorder || s.Fill is { } f && f != Rgb.White;
                }
                if (!seen)
                {
                    continue;
                }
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
        foreach (var (r, c) in ends)
        {
            col = Math.Max(col, ReachOf(r, c, filled));
        }
        foreach (var m in _sheet.Merges.Where(m => m.Row1 <= row && m.Col1 <= col))
        {
            (row, col) = (Math.Max(row, m.Row2), Math.Max(col, m.Col2));
        }
        foreach (var d in _pictures.Select(p => p.Drawing))
        {
            if (d.To is { } to)
            {
                (row, col) = (Math.Max(row, to.Row), Math.Max(col, to.Col));
                continue;
            }
            const double Emu = 9525;
            var (r, c) = (d.From.Row, d.From.Col);
            for (var left = (d.FromOffset.Y + d.Size.Y) / Emu; r < d.From.Row + 2000 && (left -= _metrics.RowHeight(r)) > 0; r++)
            {
            }
            for (var left = (d.FromOffset.X + d.Size.X) / Emu; c < d.From.Col + 500 && (left -= _metrics.ColWidth(c)) > 0; c++)
            {
            }
            (row, col) = (Math.Max(row, r), Math.Max(col, c));
        }
        return row < 0 ? null : new Area(0, 0, row, col);
    }

    /// <summary>The column up to which the last text of a row runs over the empty cells after it: that is printed too.</summary>
    private int ReachOf(int row, int col, int filled)
    {
        var s = _sheet.LookAt(row, col);
        var v = _sheet.ValueAt(row, col);
        if (!v.IsText || v.Text.Length * s.FontSize * TextMaker.Point * 1.1 < _metrics.ColWidth(col) || CellPainter.Wraps(s) || s.Shrink || s.Rotation != 0 || s.HAlign is not (HAlign.General or HAlign.Left)
            || _metrics.RowHeight(row) <= 0 || _metrics.ColWidth(col) <= 0 || _sheet.MergeAt(row, col) is not null)
        {
            return col;
        }
        var digit = _painter.Texts.DigitWidth(_sheet.Book.Styles[0]);
        var width = _painter.Prepare(_sheet, row, col, s, _metrics.ColWidth(col), 1, digit)?.Width ?? 0;
        for (width -= _metrics.ColWidth(col); width > 0 && col < filled + 100 && col + 1 < A1.MaxCols; width -= _metrics.ColWidth(col))
        {
            col++;
        }
        return col;
    }

    private void Divide(Area a)
    {
        var used = _sheet.UsedArea;
        if (a.IsWholeCols)
        {
            a = a with { Row2 = Math.Max(a.Row1, used.Row2) };
        }
        if (a.IsWholeRows)
        {
            a = a with { Col2 = Math.Max(a.Col1, used.Col2) };
        }
        var fit = _page.FitWidth || _page.FitHeight;
        double Total(int from, int to, Func<int, double> size)
        {
            double sum = 0;
            for (var i = from; i <= to; i++)
            {
                sum += size(i);
            }
            return sum;
        }
        if (fit)
        {
            var scale = 1.0;
            if (_page.FitWidth)
            {
                scale = Math.Min(scale, RoomWidth / (Total(a.Col1, a.Col2, _metrics.ColWidth) + _headWidth));
            }
            if (_page.FitHeight)
            {
                scale = Math.Min(scale, RoomHeight / (Total(a.Row1, a.Row2, _metrics.RowHeight) + _headHeight));
            }
            // Smaller than a tenth nobody could read.
            Scale = Math.Clamp(Math.Floor(scale * 1000) / 1000, 0.1, 1);
        }
        else
        {
            Scale = Math.Clamp(_page.Scale / 100.0, 0.1, 4);
        }
        var titles = _page.TitleRows is { } t ? Total(t.First, Math.Min(t.Last, t.First + 200), _metrics.RowHeight) : 0;
        var rows = Split(a.Row1, a.Row2, RoomHeight / Scale - _headHeight, _metrics.RowHeight, fit ? [] : Breaks("rowBreaks"), r => _page.TitleRows is { } tr && r > tr.Last ? titles : 0);
        var cols = Split(a.Col1, a.Col2, RoomWidth / Scale - _headWidth, _metrics.ColWidth, fit ? [] : Breaks("colBreaks"), _ => 0);
        if ((string?)_sheet.Element("pageSetup")?.Attribute("pageOrder") == "overThenDown")
        {
            _cells.AddRange(rows.SelectMany(r => cols.Select(c => new PageCells(r.From, r.To, c.From, c.To))));
        }
        else
        {
            _cells.AddRange(cols.SelectMany(c => rows.Select(r => new PageCells(r.From, r.To, c.From, c.To))));
        }
    }

    /// <summary>Page breaks set by the user of the file: the row or column a new page begins with.</summary>
    private HashSet<int> Breaks(string name) => [.. _sheet.Element(name)?.Elements(_sheet.N + "brk").Select(b => (int?)b.Attribute("id") ?? 0).Where(i => i > 0) ?? []];

    private static List<(int From, int To)> Split(int first, int last, double room, Func<int, double> size, HashSet<int> breaks, Func<int, double> repeated)
    {
        var pages = new List<(int, int)>();
        var from = first;
        double sum = 0;
        for (var i = first; i <= last; i++)
        {
            var s = size(i);
            var full = sum + s > room - repeated(from) + 0.01 && sum > 0;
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
        if (sum > 0)
        {
            pages.Add((from, last));
        }
        return pages;
    }

    public override bool IsPageCountValid => true;

    public override int PageCount => _cells.Count;

    public override Size PageSize
    {
        get => _size;
        set => _size = value;
    }

    public override IDocumentPaginatorSource? Source => null;

    public override DocumentPage GetPage(int pageNumber)
    {
        if (pageNumber < 0 || pageNumber >= _cells.Count)
        {
            return DocumentPage.Missing;
        }
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            Draw(dc, pageNumber);
        }
        var all = new Rect(_size);
        return new DocumentPage(visual, _size, all, all);
    }

    private void Draw(DrawingContext dc, int number)
    {
        dc.DrawRectangle(Brushes.White, null, new Rect(_size));
        if (_chart is not null)
        {
            var room = new Size(RoomWidth, RoomHeight);
            _painter.Charts.Draw(dc, _chart, new Rect(new Point(_page.Left * Inch, _page.Top * Inch), room), UI.Charts.ChartView.ZoomFor(room, UI.Charts.ChartView.Usual), 0);
            DrawEnds(dc, number, 1);
            return;
        }
        var cells = _cells[number];
        var rows = new List<Strip>();
        var cols = new List<Strip>();
        var y = _headHeight;
        void Add(List<Strip> list, int from, int to, ref double at, Func<int, double> size)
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
        if (_page.TitleRows is { } t && cells.Row1 > t.Last)
        {
            Add(rows, t.First, Math.Min(t.Last, t.First + 200), ref y, _metrics.RowHeight);
        }
        var titled = rows.Count;
        var split = y;
        Add(rows, cells.Row1, cells.Row2, ref y, _metrics.RowHeight);
        var x = _headWidth;
        Add(cols, cells.Col1, cells.Col2, ref x, _metrics.ColWidth);

        var left = (_page.Left * Inch) + (_page.Center ? Math.Max(0, (RoomWidth - (x * Scale)) / 2) : 0);
        var top = (_page.Top * Inch) + (_middle ? Math.Max(0, (RoomHeight - (y * Scale)) / 2) : 0);
        dc.PushTransform(new MatrixTransform(Scale, 0, 0, Scale, left, top));
        const double Line = 0.75;
        var drawer = new PaneDrawer(_painter, _metrics, 1, rows, cols, _colors, Line, onPaper: true);
        void Part(int from, int count, double y1, double y2)
        {
            if (count == 0 || cols.Count == 0)
            {
                return;
            }
            // Border lines lie across the edge of a cell: half a line more room at every side.
            var pane = new Pane(from, count, 0, cols.Count, new Rect(_headWidth, y1, x - _headWidth, y2 - y1));
            dc.PushClip(new RectangleGeometry(new Rect(_headWidth - 2, y1 - 2, x - _headWidth + 4, y2 - y1 + 4)));
            drawer.Draw(dc, pane);
            drawer.DrawPictures(dc, pane, _pictures);
            dc.Pop();
        }
        Part(0, titled, _headHeight, split);
        Part(titled, rows.Count - titled, split, y);
        if (_page.GridLines && !_page.Headings)
        {
            dc.DrawRectangle(null, new Pen(Brushes.DarkGray, Line), new Rect(0, 0, x, y));
        }
        if (_page.Headings)
        {
            DrawHeads(dc, rows, cols, x, y, Line);
        }
        dc.Pop();
        DrawEnds(dc, number, Sheet.Flag(_sheet.Element("headerFooter"), "scaleWithDoc", true) ? Scale : 1);
    }

    /// <summary>What stands above and below the content of a page.</summary>
    private void DrawEnds(DrawingContext dc, int number, double ends)
    {
        var values = new HeaderText.Values(number + _firstNumber, _cells.Count, _now, _sheet.Name, Path.GetFileName(_path), Path.GetDirectoryName(_path) is { Length: > 0 } d ? d + "\\" : "", _sheet.Book.Culture);
        HeaderText.Draw(dc, HeaderText.Parse(_page.Header, values), _page.Left * Inch, RoomWidth, _hf.Header * Inch, false, ends);
        HeaderText.Draw(dc, HeaderText.Parse(_page.Footer, values), _page.Left * Inch, RoomWidth, _size.Height - (_hf.Footer * Inch), true, ends);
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
