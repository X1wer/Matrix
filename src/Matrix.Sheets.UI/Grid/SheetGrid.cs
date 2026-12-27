// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.UI.Grid;

/// <summary>One visible row or column: its number and where it is.</summary>
public readonly record struct Strip(int Index, double At, double Size)
{
    public double End => At + Size;
}

/// <summary>
/// The sheet on the screen. Everything is drawn by hand, only what can be seen: cells on one layer, the selection on
/// another, so moving about does not draw the cells again. The box for typing is a real text box on top.
/// </summary>
public sealed partial class SheetGrid : FrameworkElement
{
    private readonly DrawingVisual _cells = new();
    private readonly DrawingVisual _overlay = new();
    private readonly VisualCollection _children;
    private readonly Canvas _top = new();
    private readonly CellEditor _editor;
    private bool _cellsDue;
    private bool _overlayDue;
    private WorkbookViewModel? _vm;
    private CellPainter? _painter;
    private Metrics? _metrics;
    private double _px = 1;
    private double _rowHead;
    private double _colHead;
    private readonly List<Strip> _rows = [];
    private readonly List<Strip> _cols = [];
    private int _frozenRows;
    private int _frozenCols;

    public SheetGrid()
    {
        _children = new VisualCollection(this) { _cells, _overlay, _top };
        ClipToBounds = true;
        Focusable = true;
        FocusVisualStyle = null;
        Cursor = System.Windows.Input.Cursors.Cross;
        _editor = new CellEditor(this);
        _top.Children.Add(_editor.Box);
        foreach (var e in _editor.Extras)
        {
            _top.Children.Add(e);
        }
        MakeCard();
        Appearance.Changed += OnAppearance;
        // Another theme takes the content out of the window for a moment. What could not be drawn meanwhile is drawn afterwards.
        PresentationSource.AddSourceChangedHandler(this, (_, e) =>
        {
            if (e.NewSource is not null && _cellsDue)
            {
                RedrawOverlay();
            }
        });
        Unloaded += (_, _) => _drag = null;
    }

    public CellEditor Editor => _editor;

    public WorkbookViewModel ViewModel
    {
        get => _vm!;
        set
        {
            _vm = value;
            _vm.ContentChanged += Redraw;
            _vm.PlaceChanged += RedrawOverlay;
            _vm.SheetSwitched += Redraw;
            Redraw();
        }
    }

    private SheetPlace Place => _vm!.Place;

    private Sheet Sheet => _vm!.Sheet;

    public Metrics Metrics => _metrics ??= new Metrics(Sheet, Place.Zoom, _px, Painter.Texts);

    internal CellPainter Painter => _painter ??= new CellPainter(
        new TextMaker(VisualTreeHelper.GetDpi(this).PixelsPerDip, (FontWeight)Application.Current.Resources["MxBodyWeight"]),
        Appearance.ColorOf("MxSheetBrush"), Appearance.ColorOf("MxSheetTextBrush"), Appearance.IsDark);

    protected override int VisualChildrenCount => _children.Count;

    protected override Visual GetVisualChild(int index) => _children[index];

    public void Detach() => Appearance.Changed -= OnAppearance;

    private void OnAppearance()
    {
        _painter = null;
        Redraw();
    }

    /// <summary>The content or the look has changed.</summary>
    public void Redraw()
    {
        _metrics = null;
        _cellsDue = true;
        RedrawOverlay();
    }

    public void RedrawOverlay()
    {
        if (!_overlayDue)
        {
            _overlayDue = true;
            Dispatcher.BeginInvoke(Render, DispatcherPriority.Render);
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        _top.Measure(availableSize);
        return new Size(double.IsInfinity(availableSize.Width) ? 400 : availableSize.Width, double.IsInfinity(availableSize.Height) ? 300 : availableSize.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        _top.Arrange(new Rect(finalSize));
        if (finalSize != RenderSize)
        {
            Redraw();
        }
        return finalSize;
    }

    private void Render()
    {
        if (_vm is { Shell.IsAway: true })
        {
            // Another thread is changing the workbook: the picture of it as it was stays until it is through.
            _vm.Shell.WhenBack(Render);
            return;
        }
        _overlayDue = false;
        if (_vm is null || RenderSize.Width < 1 || PixelsPerUnit(this) is not { } scale)
        {
            return;
        }
        if (Math.Abs(scale - _px) > 0.0001)
        {
            _px = scale;
            _metrics = null;
            _cellsDue = true;
        }
        if (_cellsDue)
        {
            _cellsDue = false;
            LayOut();
            using var dc = _cells.RenderOpen();
            DrawCells(dc);
        }
        using (var dc = _overlay.RenderOpen())
        {
            DrawOverlay(dc);
        }
        _editor.Arrange();
        _editor.ArrangeNote();
        Drawn?.Invoke();
    }

    /// <summary>How many pixels of the screen one unit has: Windows' own zoom times the text size setting. Null for what is not in a window.</summary>
    internal static double? PixelsPerUnit(Visual visual) => PresentationSource.FromVisual(visual) is { CompositionTarget: { } target, RootVisual: { } root }
        ? visual.TransformToAncestor(root).TransformBounds(new Rect(0, 0, 100, 100)).Width / 100 * target.TransformToDevice.M11 : null;

    /// <summary>The window shows the sheet as it is now.</summary>
    public bool IsDrawn => !_cellsDue && !_overlayDue;

    /// <summary>After every drawing (the scroll bars follow).</summary>
    public event Action? Drawn;

    // ---- What is where ----

    private void LayOut()
    {
        var m = Metrics;
        var zoom = Place.Zoom;
        _drawer = new PaneDrawer(Painter, m, zoom, _rows, _cols, new PaneColors(Appearance.Brush("MxSheetBrush"), Sheet.ShowGridLines ? Appearance.Brush("MxGridLineBrush") : null, Appearance.Brush("MxCardBrush"), Appearance.Brush("MxBorderBrush"), Appearance.Brush("MxSubtleTextBrush")), m.Pixel);
        _frozenRows = Math.Min(Sheet.FrozenRows, 200);
        _frozenCols = Math.Min(Sheet.FrozenCols, 100);
        Place.Top = Math.Max(Place.Top, _frozenRows);
        Place.Left = Math.Max(Place.Left, _frozenCols);
        LayOutStrips();
        _colHead = _colStrip + m.Snap(Math.Clamp(24 * zoom, 18, 60));
        _rows.Clear();
        var y = _colHead;
        for (var r = 0; r < _frozenRows; r++)
        {
            Add(_rows, r, ref y, m.RowHeight(r));
        }
        _frozenRowCount = _rows.Count;
        _frozenBottom = y;
        for (var r = Place.Top; r < A1.MaxRows && y < RenderSize.Height; r++)
        {
            Add(_rows, r, ref y, m.RowHeight(r));
        }
        var last = _rows.Count > 0 ? _rows[^1].Index + 1 : 1;
        var digits = Math.Max(3, last.ToString(CultureInfo.InvariantCulture).Length);
        _rowHead = _rowStrip + m.Snap(((digits * 8.2) + 14) * Math.Clamp(zoom, 0.8, 2.5));
        _cols.Clear();
        var x = _rowHead;
        for (var c = 0; c < _frozenCols; c++)
        {
            Add(_cols, c, ref x, m.ColWidth(c));
        }
        _frozenColCount = _cols.Count;
        _frozenRight = x;
        for (var c = Place.Left; c < A1.MaxCols && x < RenderSize.Width; c++)
        {
            Add(_cols, c, ref x, m.ColWidth(c));
        }
    }

    private PaneDrawer _drawer = null!;
    private int _frozenRowCount;
    private int _frozenColCount;
    private double _frozenBottom;
    private double _frozenRight;

    private static void Add(List<Strip> list, int index, ref double at, double size)
    {
        if (size > 0)
        {
            list.Add(new Strip(index, at, size));
            at += size;
        }
    }

    /// <summary>The parts of the window that scroll differently: frozen or not, in both directions.</summary>
    private IEnumerable<Pane> Panes()
    {
        var (w, h) = (RenderSize.Width, RenderSize.Height);
        for (var i = 0; i < 2; i++)
        {
            var (r, rn, top, bottom) = i == 0 ? (0, _frozenRowCount, _colHead, _frozenBottom) : (_frozenRowCount, _rows.Count - _frozenRowCount, _frozenBottom, h);
            for (var j = 0; j < 2; j++)
            {
                var (c, cn, left, right) = j == 0 ? (0, _frozenColCount, _rowHead, _frozenRight) : (_frozenColCount, _cols.Count - _frozenColCount, _frozenRight, w);
                if (rn > 0 && cn > 0 && right > left && bottom > top)
                {
                    yield return new Pane(r, rn, c, cn, new Rect(left, top, right - left, bottom - top));
                }
            }
        }
    }

    /// <summary>The visible place of a cell (with those merged into it); null when it cannot be seen.</summary>
    public Rect? RectOf(int row, int col)
    {
        var a = Sheet.MergeAt(row, col) ?? Area.Of(row, col);
        foreach (var p in Panes())
        {
            var r = _drawer.TrueRect(a, p);
            if (r is { Width: > 0, Height: > 0 } && r.IntersectsWith(p.Clip) && Rect.Intersect(r, p.Clip) is { Width: > 0.5, Height: > 0.5 })
            {
                return r;
            }
        }
        return null;
    }

    // ---- Drawing the cells ----

    private void DrawCells(DrawingContext dc)
    {
        var size = RenderSize;
        dc.DrawRectangle(Appearance.Brush("MxOutsideBrush"), null, new Rect(size));
        var pictures = Sheet.IsWorksheet ? _vm!.PicturesOf(Sheet) : [];
        foreach (var p in Panes())
        {
            dc.PushClip(new RectangleGeometry(p.Clip));
            _drawer.Draw(dc, p);
            DrawFilterButtons(dc, p);
            DrawFoldButtons(dc, p);
            DrawNoteMarks(dc, p);
            _drawer.DrawPictures(dc, p, pictures, PressedButton);
            DrawPageEdges(dc, p);
            dc.Pop();
        }
        // The lines beside frozen rows and columns.
        var pen = new Pen(Appearance.Brush("MxBorderBrush"), 2 * Metrics.Pixel);
        if (_frozenRowCount > 0)
        {
            dc.DrawLine(pen, new Point(0, _frozenBottom), new Point(size.Width, _frozenBottom));
        }
        if (_frozenColCount > 0)
        {
            dc.DrawLine(pen, new Point(_frozenRight, 0), new Point(_frozenRight, size.Height));
        }
    }

    /// <summary>Where pages begin on paper: thick where somebody has set a break, thin where the paper is full.</summary>
    private void DrawPageEdges(DrawingContext dc, Pane p)
    {
        if (!Sheet.IsWorksheet || _vm!.EdgesOf(Sheet) is not { IsEmpty: false } edges)
        {
            return;
        }
        var pixel = Metrics.Pixel;
        var ink = Appearance.Brush("MxAccentBrush");
        var set = new Pen(ink, 3 * pixel) { DashStyle = new DashStyle([5, 2], 0), DashCap = PenLineCap.Flat };
        var full = new Pen(ink, 2 * pixel) { DashStyle = new DashStyle([2, 3], 0), DashCap = PenLineCap.Flat };
        double right = _cols[p.Cols + p.ColCount - 1].End, bottom = _rows[p.Rows + p.RowCount - 1].End;
        if (edges.Around is { } around)
        {
            foreach (var a in around)
            {
                var r = _drawer.RectIn(p, a);
                if (r.IntersectsWith(p.Clip))
                {
                    dc.DrawRectangle(null, full, r);
                }
            }
        }
        foreach (var strip in _rows.Skip(p.Rows).Take(p.RowCount).Where(s => edges.Set.Rows.Contains(s.Index)))
        {
            dc.DrawLine(set, new Point(p.Clip.Left, strip.At - (pixel / 2)), new Point(right, strip.At - (pixel / 2)));
        }
        foreach (var strip in _cols.Skip(p.Cols).Take(p.ColCount).Where(s => edges.Set.Cols.Contains(s.Index)))
        {
            dc.DrawLine(set, new Point(strip.At - (pixel / 2), p.Clip.Top), new Point(strip.At - (pixel / 2), bottom));
        }
    }

    private void DrawFilterButtons(DrawingContext dc, Pane p)
    {
        foreach (var f in Sheet.Filters)
        {
            if (FilterButtonRow(p, f.Area.Row1) is not { } strip)
            {
                continue;
            }
            for (var j = p.Cols; j < p.Cols + p.ColCount; j++)
            {
                if (_cols[j].Index >= f.Area.Col1 && _cols[j].Index <= f.Area.Col2)
                {
                    DrawFilterButton(dc, FilterButton(strip, _cols[j]), Matrix.Sheets.Editing.Editor.HasCondition(f.Filter, _cols[j].Index - f.Area.Col1));
                }
            }
        }
    }

    /// <summary>Beside the name of each group of a pivot table: a button that folds away what belongs to it.</summary>
    private void DrawFoldButtons(DrawingContext dc, Pane p)
    {
        foreach (var t in Sheet.Pivots.All.Where(t => t.IsUnderstood))
        {
            for (var i = p.Rows; i < p.Rows + p.RowCount; i++)
            {
                for (var j = p.Cols; j < p.Cols + p.ColCount; j++)
                {
                    if (t.Body.Contains(_rows[i].Index, _cols[j].Index) && _vm!.PivotFoldAt(_rows[i].Index, _cols[j].Index) is { } fold)
                    {
                        DrawFoldButton(dc, FilterButton(_rows[i], _cols[j]), fold.Folded);
                    }
                }
            }
        }
    }

    private static void DrawFoldButton(DrawingContext dc, Rect r, bool folded)
    {
        dc.DrawRoundedRectangle(Appearance.Brush("MxHeadBrush"), new Pen(Appearance.Brush("MxBorderBrush"), 1), r, 3, 3);
        var pen = new Pen(Appearance.Brush("MxHeadTextBrush"), Math.Max(1.5, r.Width * 0.11));
        var middle = new Point(r.Left + (r.Width / 2), r.Top + (r.Height / 2));
        var half = r.Width * 0.28;
        dc.DrawLine(pen, new Point(middle.X - half, middle.Y), new Point(middle.X + half, middle.Y));
        if (folded)
        {
            dc.DrawLine(pen, new Point(middle.X, middle.Y - half), new Point(middle.X, middle.Y + half));
        }
    }

    private Strip? FilterButtonRow(Pane p, int row)
    {
        for (var i = p.Rows; i < p.Rows + p.RowCount; i++)
        {
            if (_rows[i].Index == row)
            {
                return _rows[i];
            }
        }
        return null;
    }

    private Rect FilterButton(Strip row, Strip col)
    {
        var size = Math.Min(Math.Clamp(20 * Place.Zoom, 14, 44), Math.Max(4, Math.Min(row.Size, col.Size) - 2));
        return new Rect(col.End - size - 2, row.End - size - 2, size, size);
    }

    private static void DrawFilterButton(DrawingContext dc, Rect r, bool active)
    {
        dc.DrawRoundedRectangle(Appearance.Brush(active ? "MxAccentBrush" : "MxHeadBrush"), new Pen(Appearance.Brush("MxBorderBrush"), 1), r, 3, 3);
        var brush = Appearance.Brush(active ? "MxOnAccentBrush" : "MxHeadTextBrush");
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(new Point(r.Left + (r.Width * 0.22), r.Top + (r.Height * 0.36)), true, true);
            c.LineTo(new Point(r.Left + (r.Width * 0.78), r.Top + (r.Height * 0.36)), true, false);
            c.LineTo(new Point(r.Left + (r.Width * 0.5), r.Top + (r.Height * 0.72)), true, false);
        }
        dc.DrawGeometry(brush, null, g);
    }

    // ---- Selection, headers ----

    private void DrawOverlay(DrawingContext dc)
    {
        var place = Place;
        var pixel = Metrics.Pixel;
        var accent = Appearance.Brush("MxAccentBrush");
        var isHome = _editor.Session is not { } session || session.Sheet == Sheet;
        foreach (var p in Panes())
        {
            dc.PushClip(new RectangleGeometry(new Rect(p.Clip.Left - (2 * pixel), p.Clip.Top - (2 * pixel), p.Clip.Width + (2 * pixel), p.Clip.Height + (2 * pixel))));
            if (isHome)
            {
                var clips = BesideButtons(dc, p);
                var many = place.Areas.Count > 1;
                var active = Sheet.MergeAt(place.Active.Row, place.Active.Col) ?? Area.Of(place.Active.Row, place.Active.Col);
                foreach (var a in place.Areas)
                {
                    var r = _drawer.RectIn(p, a);
                    var hole = _drawer.RectIn(p, active);
                    if (a != active || many)
                    {
                        Geometry shape = new RectangleGeometry(r);
                        if (a.Contains(active))
                        {
                            shape = new CombinedGeometry(GeometryCombineMode.Exclude, shape, new RectangleGeometry(hole));
                        }
                        dc.DrawGeometry(Appearance.Brush("MxSelectionBrush"), null, shape);
                    }
                    if (!many)
                    {
                        Outline(dc, r, accent, 3, pixel);
                    }
                }
                if (many)
                {
                    Outline(dc, _drawer.RectIn(p, active), accent, 3, pixel);
                }
                if (FillHandle is { } h && _editor.Session is null && _vm!.ChosenPicture is null)
                {
                    dc.DrawRectangle(accent, new Pen(Appearance.Brush("MxSheetBrush"), 1.5), h);
                }
                if (clips)
                {
                    dc.Pop();
                }
            }
            if (_fillTarget is { } target)
            {
                Outline(dc, _drawer.RectIn(p, target), Appearance.Brush("MxCautionBrush"), 3, pixel);
            }
            if (_moveTarget is { } move)
            {
                var to = _drawer.RectIn(p, move.Area);
                dc.DrawRectangle(new SolidColorBrush(Appearance.ColorOf("MxAccentBrush")) { Opacity = 0.15 }, null, to);
                Outline(dc, to, accent, 3, pixel);
                DrawMoveSign(dc, p, to, move.Copy, move.Area);
            }
            if (_vm!.CopiedArea is { } copied && _vm.CopiedSheet == Sheet)
            {
                var r = _drawer.RectIn(p, copied);
                r.Inflate(-1, -1);
                dc.DrawRectangle(null, new Pen(Appearance.Brush("MxSheetTextBrush"), 2) { DashStyle = new DashStyle([4, 3], 0) }, r);
            }
            foreach (var (area, color) in _editor.References(Sheet))
            {
                var r = _drawer.RectIn(p, area);
                var brush = new SolidColorBrush(color) { Opacity = 0.14 };
                dc.DrawRectangle(brush, null, r);
                Outline(dc, r, new SolidColorBrush(color), 2.5, pixel);
            }
            foreach (var hit in _vm.Matches(Sheet))
            {
                Outline(dc, _drawer.RectIn(p, Area.Of(hit.Row, hit.Col)), Appearance.Brush("MxCautionBrush"), 2, pixel);
            }
            DrawChosenPicture(dc, p);
            DrawZoomButtons(dc, p);
            dc.Pop();
        }
        DrawTraces(dc);
        if (ChoiceArrow is { } arrow)
        {
            DrawFilterButton(dc, arrow, true);
        }
        DrawPointedValue(dc);
        DrawHeads(dc);
    }

    /// <summary>Beside dragged cells stands what is going to happen, and where: "Moves to D5:E8".</summary>
    private void DrawMoveSign(DrawingContext dc, Pane p, Rect to, bool copy, Area area)
    {
        var text = new FormattedText(Loc.F(copy ? "Move_SignCopy" : "Move_Sign", A1.Range(area)), Loc.Instance.Texts.Culture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
            Math.Clamp(15 * Place.Zoom, 14, 34), Appearance.Brush("MxOnAccentBrush"), VisualTreeHelper.GetDpi(this).PixelsPerDip);
        var size = new Size(text.Width + 16, text.Height + 8);
        // Under the cells, or above them where there is no room below.
        var top = to.Bottom + 6 + size.Height <= p.Clip.Bottom ? to.Bottom + 6 : Math.Max(p.Clip.Top, to.Top - 6 - size.Height);
        var left = Math.Max(p.Clip.Left, Math.Min(to.Left, p.Clip.Right - size.Width));
        dc.DrawRoundedRectangle(Appearance.Brush("MxAccentBrush"), null, new Rect(new Point(left, top), size), 5, 5);
        dc.DrawText(text, new Point(left + 8, top + 4));
    }

    /// <summary>Keeps the frame of the selected cells below the buttons on the sheet, so that what is written on them can be read.</summary>
    private bool BesideButtons(DrawingContext dc, Pane p)
    {
        var buttons = _vm!.PicturesOf(Sheet).Where(d => d.IsButton).Select(d => _drawer.PictureRect(d.Drawing, p)).Where(r => r.IntersectsWith(p.Clip)).ToList();
        if (buttons.Count == 0)
        {
            return false;
        }
        var all = p.Clip;
        all.Inflate(10, 10);
        var below = new GeometryGroup { FillRule = FillRule.Nonzero };
        buttons.ForEach(r => below.Children.Add(new RectangleGeometry(r)));
        dc.PushClip(new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(all), below));
        return true;
    }

    /// <summary>The button beside the active cell that opens its list; inside the cell where there is no room beside it.</summary>
    internal Rect? ChoiceArrow
    {
        get
        {
            var at = Place.Active;
            if (_editor.Session is not null && !_editor.IsOpened || !_vm!.HasChoices || RectOf(at.Row, at.Col) is not { } r)
            {
                return null;
            }
            var size = Math.Clamp(24 * Place.Zoom, 22, 52);
            var left = r.Right + 3 + size <= RenderSize.Width ? r.Right + 3 : Math.Min(r.Right, RenderSize.Width) - size - 2;
            var top = r.Height > size ? r.Bottom - size : r.Top + ((r.Height - size) / 2);
            return new Rect(Math.Max(_rowHead, left), Math.Max(_colHead, Math.Min(top, RenderSize.Height - size)), size, size);
        }
    }

    private static void Outline(DrawingContext dc, Rect r, Brush brush, double width, double pixel)
    {
        if (r.Width <= 0 || r.Height <= 0)
        {
            return;
        }
        var w = Math.Max(1, Math.Round(width / pixel)) * pixel;
        // Around the cell, half of the line outside.
        var o = Math.Floor(w / 2 / pixel) * pixel;
        double l = r.Left - o - pixel, t = r.Top - o - pixel, right = r.Right + o - pixel, b = r.Bottom + o - pixel;
        dc.DrawRectangle(brush, null, new Rect(l, t, Math.Max(0, right + w - o - l), w));
        dc.DrawRectangle(brush, null, new Rect(l, b - w + o + pixel, Math.Max(0, right + w - o - l), w));
        dc.DrawRectangle(brush, null, new Rect(l, t, w, Math.Max(0, b + o + pixel - t)));
        dc.DrawRectangle(brush, null, new Rect(right - w + o + pixel, t, w, Math.Max(0, b + o + pixel - t)));
    }

    private void DrawHeads(DrawingContext dc)
    {
        var pixel = Metrics.Pixel;
        var (w, h) = (RenderSize.Width, RenderSize.Height);
        var back = Appearance.Brush("MxHeadBrush");
        var chosen = Appearance.Brush("MxHeadSelectedBrush");
        var ink = Appearance.Brush("MxHeadTextBrush");
        var line = new Pen(Appearance.Brush("MxSoftBorderBrush"), pixel);
        var size = Math.Clamp(14.5 * Place.Zoom, 11, 36);
        var ppd = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var bold = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
        var normal = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        dc.DrawRectangle(back, null, new Rect(0, 0, w, _colHead));
        dc.DrawRectangle(back, null, new Rect(0, 0, _rowHead, h));
        void Label(string text, Rect r, bool on)
        {
            dc.PushClip(new RectangleGeometry(r));
            if (on)
            {
                dc.DrawRectangle(chosen, null, r);
            }
            var ft = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, on ? bold : normal, size, ink, ppd);
            dc.DrawText(ft, new Point(r.Left + Math.Max(1, (r.Width - ft.Width) / 2), r.Top + ((r.Height - ft.Height) / 2)));
            dc.Pop();
        }
        foreach (var c in _cols)
        {
            var on = Place.Areas.Any(a => c.Index >= a.Col1 && c.Index <= a.Col2);
            Label(A1.Col(c.Index), new Rect(c.At, _colStrip, c.Size, _colHead - _colStrip), on);
            dc.DrawLine(line, new Point(c.End - (pixel / 2), _colStrip), new Point(c.End - (pixel / 2), _colHead));
        }
        foreach (var r in _rows)
        {
            var on = Place.Areas.Any(a => r.Index >= a.Row1 && r.Index <= a.Row2);
            Label((r.Index + 1).ToString(CultureInfo.InvariantCulture), new Rect(_rowStrip, r.At, _rowHead - _rowStrip, r.Size), on);
            dc.DrawLine(line, new Point(_rowStrip, r.End - (pixel / 2)), new Point(_rowHead, r.End - (pixel / 2)));
        }
        DrawHiddenMarks(dc);
        dc.DrawRectangle(back, null, new Rect(0, 0, _rowHead, _colHead));
        var corner = new StreamGeometry();
        using (var g = corner.Open())
        {
            g.BeginFigure(new Point(_rowHead - 5, _colHead - 5), true, true);
            var side = ((_colHead - _colStrip) * 0.65) - 5;
            g.LineTo(new Point(_rowHead - 5, _colHead - 5 - side), true, false);
            g.LineTo(new Point(_rowHead - 5 - side, _colHead - 5), true, false);
        }
        dc.DrawGeometry(Appearance.Brush("MxBorderBrush"), null, corner);
        DrawOutline(dc);
        var edge = new Pen(Appearance.Brush("MxBorderBrush"), pixel);
        dc.DrawLine(edge, new Point(0, _colHead - (pixel / 2)), new Point(w, _colHead - (pixel / 2)));
        dc.DrawLine(edge, new Point(_rowHead - (pixel / 2), 0), new Point(_rowHead - (pixel / 2), h));
        if (_resizeLine is { } at)
        {
            var guide = new Pen(Appearance.Brush("MxCautionBrush"), 2);
            dc.DrawLine(guide, _resizeRows ? new Point(0, at) : new Point(at, 0), _resizeRows ? new Point(w, at) : new Point(at, h));
        }
    }

    /// <summary>A double line where rows or columns are hidden, so it can be noticed.</summary>
    private void DrawHiddenMarks(DrawingContext dc)
    {
        var pen = new Pen(Appearance.Brush("MxAccentBrush"), 3);
        for (var i = 1; i < _cols.Count; i++)
        {
            if (_cols[i].Index != _cols[i - 1].Index + 1 && i != _frozenColCount)
            {
                dc.DrawLine(pen, new Point(_cols[i].At, _colStrip + 2), new Point(_cols[i].At, _colHead - 2));
            }
        }
        for (var i = 1; i < _rows.Count; i++)
        {
            if (_rows[i].Index != _rows[i - 1].Index + 1 && i != _frozenRowCount)
            {
                dc.DrawLine(pen, new Point(_rowStrip + 2, _rows[i].At), new Point(_rowHead - 2, _rows[i].At));
            }
        }
    }

    private Rect? FillHandle
    {
        get
        {
            if (Place.Areas.Count != 1 || Place.Area.IsWholeCols || Place.Area.IsWholeRows)
            {
                return null;
            }
            var a = Place.Area;
            foreach (var p in Panes())
            {
                var last = _cols[p.Cols + p.ColCount - 1].Index;
                if (a.Row2 >= _rows[p.Rows].Index && a.Row2 <= _rows[p.Rows + p.RowCount - 1].Index && a.Col2 >= _cols[p.Cols].Index && a.Col2 <= last)
                {
                    var r = _drawer.RectIn(p, a);
                    return new Rect(r.Right - 6, r.Bottom - 6, 10, 10);
                }
            }
            return null;
        }
    }

    // ---- Scrolling ----

    /// <summary>How many rows and columns fit on the screen, those cut off at the edge not counted.</summary>
    public (int Rows, int Cols) Page
    {
        get
        {
            var rows = _rows.Skip(_frozenRowCount).Count(r => r.End <= RenderSize.Height + 0.5);
            var cols = _cols.Skip(_frozenColCount).Count(c => c.End <= RenderSize.Width + 0.5);
            return (Math.Max(1, rows), Math.Max(1, cols));
        }
    }

    public void ScrollTo(int top, int left)
    {
        var t = Math.Clamp(top, _frozenRows, A1.MaxRows - 1);
        var l = Math.Clamp(left, _frozenCols, A1.MaxCols - 1);
        if (t != Place.Top || l != Place.Left)
        {
            Hover(null);
            Place.Top = t;
            Place.Left = l;
            _cellsDue = true;
            RedrawOverlay();
        }
    }

    /// <summary>Scrolls just as much as is needed to see a cell.</summary>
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
        int Fit(int index, int first, int frozen, double room, Func<int, double> size)
        {
            if (index < frozen)
            {
                return first;
            }
            if (index < first)
            {
                return index;
            }
            // From the wanted one backwards: the first one that still fits.
            var left = room - size(index);
            var i = index;
            while (i > first && i - 1 >= frozen && left - size(i - 1) >= 0)
            {
                i--;
                left -= size(i);
            }
            return i;
        }
        var top = Fit(row, Place.Top, _frozenRows, RenderSize.Height - _frozenBottom, Metrics.RowHeight);
        var l = Fit(col, Place.Left, _frozenCols, RenderSize.Width - _frozenRight, Metrics.ColWidth);
        ScrollTo(top, l);
    }
}
