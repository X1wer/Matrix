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
/// another, so moving about does not draw the cells again. The lines under wrong words are between the cells and what lies on them, on a
/// layer of their own: they may come later. The box for typing is a real text box on top.
/// </summary>
public sealed partial class SheetGrid : FrameworkElement
{
    private readonly DrawingVisual _cells = new();
    private readonly DrawingVisual _words = new();
    private readonly DrawingVisual _above = new();
    private readonly DrawingVisual _overlay = new();
    private readonly VisualCollection _children;
    private readonly Canvas _top = new();
    private readonly CellEditor _editor;
    private bool _cellsDue;
    private bool _overlayDue;
    private bool _renderDue;
    private WorkbookViewModel? _vm;
    private CellPainter? _painter;
    private Metrics? _metrics;
    private double _px = 1;
    private double _rowHead;
    private double _colHead;
    private readonly List<Strip> _rows = [];
    private readonly List<Strip> _cols = [];

    public SheetGrid()
    {
        (_down, _over) = (new Way(_rows), new Way(_cols));
        _children = new VisualCollection(this) { _cells, _words, _above, _overlay, _top };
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
        _rest.Tick += (_, _) =>
        {
            _rest.Stop();
            RedrawWords();
        };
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
            _vm.WordsChanged += RedrawWords;
            _vm.Shell.Host.Words.Learned += OnLearned;
            foreach (var box in _editor.Boxes)
            {
                WordLines.SetHelp(box, _vm.CellWordHelp);
            }
            Redraw();
        }
    }

    private SheetPlace Place => _vm!.Place;

    private Sheet Sheet => _vm!.Sheet;

    public Metrics Metrics => _metrics ??= _plan?.MetricsFor(CellZoom, _px) ?? new Metrics(Sheet, Place.Zoom, _px, Texts) { Wider = _vm!.ShowsFormulas && Sheet.IsWorksheet ? RoomForFormulas : null };

    /// <summary>Measures and lays out texts for this screen.</summary>
    public TextMaker Texts => _texts ??= MakeTexts(1);

    private TextMaker? _texts;

    private TextMaker MakeTexts(double fine) => new(VisualTreeHelper.GetDpi(this).PixelsPerDip, (FontWeight)Application.Current.Resources["MxBodyWeight"], fine);

    // On sheets of paper a number has as much room as when it is printed.
    internal CellPainter Painter => _painter ??= new CellPainter(_plan is null ? Texts : MakeTexts(Printing.PaperRatio.Fine),
        Appearance.ColorOf("MxSheetBrush"), Appearance.ColorOf("MxSheetTextBrush"), Appearance.IsDark)
        { Instead = _vm?.ShowsFormulas == true ? _vm.FormulaShown : null, InsteadInk = Appearance.ColorOf("MxAccentBrush") };

    protected override int VisualChildrenCount => _children.Count;

    protected override Visual GetVisualChild(int index) => _children[index];

    public void Detach()
    {
        Appearance.Changed -= OnAppearance;
        if (_vm is not null)
        {
            _vm.WordsChanged -= RedrawWords;
            _vm.Shell.Host.Words.Learned -= OnLearned;
            _rest.Stop();
        }
    }

    private void OnAppearance()
    {
        (_painter, _texts) = (null, null);
        Redraw();
    }

    /// <summary>The formulas are shown in place of their results, or not any more.</summary>
    internal void ShowOther()
    {
        _painter = null;
        _roomForFormulas.Clear();
        Hover(null);
        Redraw();
    }

    private readonly Dictionary<(Sheet, int), (int Version, double Room)> _roomForFormulas = [];

    /// <summary>The width a column needs so that its formulas can be read; the longest ones run over what is beside them, or are cut off.</summary>
    private double RoomForFormulas(int col)
    {
        const int MostFormulas = 200, MostRows = 5000;
        const double Widest = 420;
        var version = Sheet.Book.Calculator.Version;
        if (_roomForFormulas.TryGetValue((Sheet, col), out var known) && known.Version == version)
        {
            return known.Room;
        }
        var (room, seen) = (0.0, 0);
        foreach (var (row, data) in Sheet.Cells.Rows(0, MostRows))
        {
            if (data.Get(col) is { Formula: not null } && _vm!.FormulaShown(Sheet, row, col) is { } text && (Sheet.Merges.Count == 0 || Sheet.MergeAt(row, col) is null))
            {
                room = Math.Max(room, Painter.Texts.Make(text.Length > 200 ? text[..200] : text, Sheet.BaseLook(row, col), 1, Brushes.Black, Sheet.Book.Culture).Width + 12);
                if (++seen == MostFormulas || room >= Widest)
                {
                    break;
                }
            }
        }
        room = Math.Min(room, Widest);
        _roomForFormulas[(Sheet, col)] = (version, room);
        return room;
    }

    /// <summary>What lies on the sheet. Among formulas it would only be in the way, and not where it belongs, because the columns are wider.</summary>
    private IReadOnlyList<PictureInfo> Pictures => _vm!.ShowsFormulas ? [] : _vm.PicturesOf(Sheet);

    /// <summary>The content or the look has changed.</summary>
    public void Redraw()
    {
        _metrics = null;
        _cellsDue = true;
        RedrawOverlay();
    }

    public void RedrawOverlay()
    {
        _overlayDue = true;
        RenderSoon();
    }

    private void RenderSoon()
    {
        if (!_renderDue)
        {
            _renderDue = true;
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
        var overlay = _overlayDue;
        (_overlayDue, _renderDue) = (false, false);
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
            (_cellsDue, _wordsDue) = (false, true);
            _vm.Book.RuleTimes.Rest();
            LayOut();
            using var dc = _cells.RenderOpen();
            using var above = _above.RenderOpen();
            DrawCells(dc, above);
        }
        if (_wordsDue)
        {
            _wordsDue = false;
            using var dc = _words.RenderOpen();
            DrawWords(dc);
        }
        if (!overlay)
        {
            // Only the lines under words have come.
            return;
        }
        using (var dc = _overlay.RenderOpen())
        {
            DrawOverlay(dc);
        }
        ArrangeCuts();
        _editor.Arrange();
        _editor.ArrangeNote();
        Drawn?.Invoke();
    }

    /// <summary>How many pixels of the screen one unit has: Windows' own zoom times the text size setting. Null for what is not in a window.</summary>
    internal static double? PixelsPerUnit(Visual visual) => PresentationSource.FromVisual(visual) is { CompositionTarget: { } target, RootVisual: { } root }
        ? visual.TransformToAncestor(root).TransformBounds(new Rect(0, 0, 100, 100)).Width / 100 * target.TransformToDevice.M11 : null;

    /// <summary>The window shows the sheet as it is now.</summary>
    public bool IsDrawn => !_cellsDue && !_wordsDue && !_overlayDue && !_isResting;

    /// <summary>After every drawing (the scroll bars follow).</summary>
    public event Action? Drawn;

    // ---- Drawing the cells ----

    /// <param name="dc">For the cells.</param>
    /// <param name="above">For what lies on them.</param>
    private void DrawCells(DrawingContext dc, DrawingContext above)
    {
        var size = RenderSize;
        dc.DrawRectangle(Appearance.Brush("MxOutsideBrush"), null, new Rect(size));
        DrawPaper(dc);
        var pictures = Sheet.IsWorksheet ? Pictures : [];
        foreach (var p in Panes())
        {
            dc.PushClip(new RectangleGeometry(p.Clip));
            _drawer.Draw(dc, p);
            dc.Pop();
            above.PushClip(new RectangleGeometry(p.Clip));
            DrawFilterButtons(above, p);
            DrawFoldButtons(above, p);
            DrawNoteMarks(above, p);
            DrawSuspectMarks(above, p);
            _drawer.DrawPictures(above, p, pictures, PressedButton);
            if (_kind == ViewKind.Breaks)
            {
                DrawBreaks(above, p);
            }
            else if (_kind == ViewKind.Normal)
            {
                DrawPageEdges(above, p);
            }
            above.Pop();
        }
        // The lines beside frozen rows and columns.
        var pen = new Pen(Appearance.Brush("MxBorderBrush"), 2 * Metrics.Pixel);
        if (_down.Held > 0)
        {
            above.DrawLine(pen, new Point(0, _down.To[0]), new Point(size.Width, _down.To[0]));
        }
        if (_over.Held > 0)
        {
            above.DrawLine(pen, new Point(_over.To[0], 0), new Point(_over.To[0], size.Height));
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
        var size = Math.Min(Math.Clamp(20 * CellZoom, 14, 44), Math.Max(4, Math.Min(row.Size, col.Size) - 2));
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
                    if (Rect.Intersect(r, p.Clip) is not { Width: > 0, Height: > 0 })
                    {
                        // It only touches this part from outside: its frame would look like one around something else.
                        continue;
                    }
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
                if (many && Rect.Intersect(_drawer.RectIn(p, active), p.Clip) is { Width: > 0, Height: > 0 })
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
        DrawMovedBreak(dc);
        DrawTraces(dc);
        if (ChoiceArrow is { } arrow)
        {
            DrawFilterButton(dc, arrow, true);
        }
        if (WhyButton is { } why)
        {
            DrawWhyButton(dc, why);
        }
        DrawPointedValue(dc);
        DrawPointedLever(dc);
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
        var buttons = Pictures.Where(d => d.IsButton).Select(d => _drawer.PictureRect(d.Drawing, p)).Where(r => r.IntersectsWith(p.Clip)).ToList();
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
            var size = Math.Clamp(24 * CellZoom, 22, 52);
            var left = r.Right + 3 + size <= RenderSize.Width ? r.Right + 3 : Math.Min(r.Right, RenderSize.Width) - size - 2;
            var top = r.Height > size ? r.Bottom - size : r.Top + ((r.Height - size) / 2);
            return new Rect(Math.Max(_rowHead, left), Math.Max(_colHead, Math.Min(top, RenderSize.Height - size)), size, size);
        }
    }

    // ---- Cells that look like a slip ----

    /// <summary>A small triangle in the upper left corner; notes have theirs on the other side.</summary>
    private void DrawSuspectMarks(DrawingContext dc, Pane p)
    {
        if (!_vm!.MarksSuspects || !Sheet.IsWorksheet)
        {
            return;
        }
        var size = Math.Clamp(11 * CellZoom, 10, 28);
        var (brush, edge) = (Appearance.Brush("MxCautionBrush"), new Pen(Appearance.Brush("MxSheetBrush"), 1.2));
        for (var i = p.Rows; i < p.Rows + p.RowCount; i++)
        {
            if (Sheet.Cells.Row(_rows[i].Index) is null)
            {
                continue;
            }
            for (var j = p.Cols; j < p.Cols + p.ColCount; j++)
            {
                if (Sheet.Suspects.At(_rows[i].Index, _cols[j].Index) is null)
                {
                    continue;
                }
                var s = Math.Min(size, Math.Min(_cols[j].Size, _rows[i].Size) * 0.7);
                var g = new StreamGeometry();
                using (var c = g.Open())
                {
                    c.BeginFigure(new Point(_cols[j].At, _rows[i].At), true, true);
                    c.LineTo(new Point(_cols[j].At + s, _rows[i].At), true, false);
                    c.LineTo(new Point(_cols[j].At, _rows[i].At + s), true, false);
                }
                dc.DrawGeometry(brush, edge, g);
            }
        }
    }

    /// <summary>Beside the active cell, when it has such a mark: what it is there for can be asked with one press.</summary>
    internal Rect? WhyButton
    {
        get
        {
            var at = Place.Active;
            if (_editor.Session is not null || _vm!.ActiveSuspect is null || _vm.Panel is Panels.SuspectPanel || RectOf(at.Row, at.Col) is not { } r)
            {
                return null;
            }
            var size = Math.Clamp(26 * CellZoom, 24, 54);
            var from = ChoiceArrow is { } arrow ? arrow.Right : r.Right;
            var left = from + 3 + size <= RenderSize.Width ? from + 3 : r.Left - 3 - size >= _rowHead ? r.Left - 3 - size : RenderSize.Width - size - 2;
            var top = r.Top + ((r.Height - size) / 2);
            return new Rect(Math.Max(_rowHead, left), Math.Max(_colHead, Math.Min(top, RenderSize.Height - size)), size, size);
        }
    }

    private void DrawWhyButton(DrawingContext dc, Rect r)
    {
        var middle = new Point(r.Left + (r.Width / 2), r.Top + (r.Height / 2));
        dc.DrawEllipse(Appearance.Brush("MxCautionBackBrush"), new Pen(Appearance.Brush("MxCautionBrush"), Math.Max(2, r.Width * 0.09)), middle, (r.Width / 2) - 1.5, (r.Height / 2) - 1.5);
        var sign = new FormattedText("?", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal), r.Height * 0.62, Appearance.Brush("MxTextBrush"), VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(sign, new Point(middle.X - (sign.Width / 2), middle.Y - (sign.Height / 2)));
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
        foreach (var run in _over.Runs)
        {
            dc.PushClip(new RectangleGeometry(new Rect(run.From, 0, Math.Max(0, run.To - run.From), _colHead)));
            for (var i = run.First; i < run.First + run.Count; i++)
            {
                var c = _cols[i];
                var on = Place.Areas.Any(a => c.Index >= a.Col1 && c.Index <= a.Col2);
                Label(A1.Col(c.Index), new Rect(c.At, _colStrip, c.Size, _colHead - _colStrip), on);
                dc.DrawLine(line, new Point(c.End - (pixel / 2), _colStrip), new Point(c.End - (pixel / 2), _colHead));
            }
            dc.Pop();
        }
        foreach (var run in _down.Runs)
        {
            dc.PushClip(new RectangleGeometry(new Rect(0, run.From, _rowHead, Math.Max(0, run.To - run.From))));
            for (var i = run.First; i < run.First + run.Count; i++)
            {
                var r = _rows[i];
                var on = Place.Areas.Any(a => r.Index >= a.Row1 && r.Index <= a.Row2);
                Label((r.Index + 1).ToString(CultureInfo.InvariantCulture), new Rect(_rowStrip, r.At, _rowHead - _rowStrip, r.Size), on);
                dc.DrawLine(line, new Point(_rowStrip, r.End - (pixel / 2)), new Point(_rowHead, r.End - (pixel / 2)));
            }
            dc.Pop();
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
        // Between two parts of the window, or two pages, something is always left out.
        bool IsBeginning(Way way, int i) => way.Runs.Exists(r => r.First == i);
        for (var i = 1; i < _cols.Count; i++)
        {
            if (_cols[i].Index != _cols[i - 1].Index + 1 && !IsBeginning(_over, i))
            {
                dc.DrawLine(pen, new Point(_cols[i].At, _colStrip + 2), new Point(_cols[i].At, _colHead - 2));
            }
        }
        for (var i = 1; i < _rows.Count; i++)
        {
            if (_rows[i].Index != _rows[i - 1].Index + 1 && !IsBeginning(_down, i))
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
            foreach (var p in PanesFromActive())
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
}
