// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.UI.Grid;

/// <summary>Mouse and keyboard on the sheet.</summary>
public sealed partial class SheetGrid
{
    private enum Zone { None, Cell, ColHead, RowHead, Corner, ColEdge, RowEdge, Filter, Handle, Arrow, Why, Outline, Fold, Frame, Box, Break }

    private enum Drag { Cells, Cols, Rows, ColWidth, RowHeight, Fill, Point, Picture, PictureSize, Button, Slice, Move, Break }

    private sealed class DragState(Drag kind)
    {
        public Drag Kind { get; } = kind;
        public int Index;
        public double Start;
        public double Size;

        /// <summary>For moved cells: where the mouse took them, and which keys were held then.</summary>
        public CellPos From;
        public ModifierKeys Keys;

        /// <summary>For a break between pages: it is one of rows.</summary>
        public bool IsRows;
    }

    private DragState? _drag;
    private Area? _fillTarget;

    /// <summary>Where dragged cells would get to, and whether they would be copied.</summary>
    private (Area Area, bool Copy)? _moveTarget;
    private double? _resizeLine;
    private bool _resizeRows;
    private readonly DispatcherTimer _scrollTimer = new() { Interval = TimeSpan.FromMilliseconds(60) };
    private bool _scrollTimerReady;
    private int? _tabStart;

    // ---- What is under the mouse ----

    private (Zone Zone, int Row, int Col) Hit(Point p)
    {
        if (_rows.Count == 0 || _cols.Count == 0)
        {
            return (Zone.None, 0, 0);
        }
        const double Near = 5;
        if (p.X < _rowStrip || p.Y < _colStrip)
        {
            return (Zone.Outline, 0, 0);
        }
        if (p.Y < _colHead && p.X < _rowHead)
        {
            return (Zone.Corner, 0, 0);
        }
        if (p.Y < _colHead)
        {
            for (var i = _cols.Count - 1; i >= 0; i--)
            {
                if (Math.Abs(p.X - _cols[i].End) <= Near && IsSeen(_over, i))
                {
                    return (Zone.ColEdge, 0, _cols[i].Index);
                }
            }
            return (Zone.ColHead, 0, _cols[_over.Nearest(p.X)].Index);
        }
        if (p.X < _rowHead)
        {
            for (var i = _rows.Count - 1; i >= 0; i--)
            {
                if (Math.Abs(p.Y - _rows[i].End) <= Math.Min(Near, _rows[i].Size / 3) && IsSeen(_down, i))
                {
                    return (Zone.RowEdge, _rows[i].Index, 0);
                }
            }
            return (Zone.RowHead, _rows[_down.Nearest(p.Y)].Index, 0);
        }
        if (!IsAmongCells(p) && (_plan is not null || _down.IsCut || _over.IsCut))
        {
            // The margin of a page, the desk below it, a bar between two parts: no cell is meant.
            return (Zone.None, 0, 0);
        }
        if (ChoiceArrow is { } arrow && arrow.Contains(p))
        {
            return (Zone.Arrow, Place.Active.Row, Place.Active.Col);
        }
        if (WhyButton is { } why && why.Contains(p))
        {
            return (Zone.Why, Place.Active.Row, Place.Active.Col);
        }
        var (r, c) = (_rows[_down.Nearest(p.Y)], _cols[_over.Nearest(p.X)]);
        var (row, col) = (r.Index, c.Index);
        if (BreakAt(p) is var (rows, line))
        {
            return (Zone.Break, rows ? line : -1, rows ? -1 : line);
        }
        if (_editor.Session is null && FillHandle is { } h)
        {
            h.Inflate(4, 4);
            if (h.Contains(p))
            {
                return (Zone.Handle, row, col);
            }
        }
        if (Matrix.Sheets.Editing.Editor.FilterAt(Sheet, row, col) is not null)
        {
            if (FilterButton(r, c).Contains(p))
            {
                return (Zone.Filter, row, col);
            }
        }
        if (_vm!.PivotFoldAt(row, col) is not null && FilterButton(r, c).Contains(p))
        {
            return (Zone.Fold, row, col);
        }
        if (_editor.Session is null && IsOnBox(p, row, col))
        {
            return (Zone.Box, row, col);
        }
        return (IsOnFrame(p) ? Zone.Frame : Zone.Cell, row, col);
    }

    /// <summary>On the check box of a cell, or so near to it that it is meant.</summary>
    private bool IsOnBox(Point p, int row, int col)
    {
        if (Sheet.MergeAt(row, col) is { } m)
        {
            (row, col) = (m.Row1, m.Col1);
        }
        if (Sheet.BoxAt(row, col) is null || RectOf(row, col) is not { } cell || Sheet.Rules.At(row, col)?.HidesValue == true)
        {
            return false;
        }
        var box = CellPainter.BoxAt(Sheet.LookAt(row, col), cell, Metrics.Pixel, CellZoom);
        box.Inflate(4, 4);
        return box.Contains(p);
    }

    /// <summary>On the line around the selected cells: there they can be taken hold of. Not where cells are being picked, or a format is carried to them.</summary>
    private bool IsOnFrame(Point p)
    {
        if (_editor.Session is not null || Place.Areas.Count != 1 || Place.Area == Area.Whole || _vm is null or { ChosenPicture: not null } or { IsPainting: true } or { Panel: Panels.IPicksCells { IsPicking: true } })
        {
            return false;
        }
        foreach (var pane in Panes().Where(x => x.Clip.Contains(p)))
        {
            var r = _drawer.RectIn(pane, Place.Area);
            // In small cells most of the cell still means the cell.
            double x = Math.Min(4, r.Width / 5), y = Math.Min(4, r.Height / 5);
            var across = p.X >= r.Left - x && p.X <= r.Right + x;
            var down = p.Y >= r.Top - y && p.Y <= r.Bottom + y;
            // The line of a whole column lies at its sides, that of a whole row above and below.
            if (down && !Place.Area.IsWholeRows && (Math.Abs(p.X - r.Left) <= x || Math.Abs(p.X - r.Right) <= x) || across && !Place.Area.IsWholeCols && (Math.Abs(p.Y - r.Top) <= y || Math.Abs(p.Y - r.Bottom) <= y))
            {
                // Empty cells cannot be taken anywhere: there a press begins a new selection.
                return Sheet.Book.Calculator.ValuesIn(Sheet, Place.Area).Any();
            }
        }
        return false;
    }

    /// <summary>The end of a row or column is in sight: that of the last one before a cut may be behind the bar.</summary>
    private static bool IsSeen(Way way, int strip) => way.Runs.Exists(r => strip >= r.First && strip < r.First + r.Count && way.Strips[strip].End <= r.To + 1);

    // ---- Mouse ----

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        if (_vm is not { Shell.IsAway: false } || e.ChangedButton is not (MouseButton.Left or MouseButton.Right))
        {
            return;
        }
        var p = e.GetPosition(this);
        Press(p, e.ChangedButton == MouseButton.Right, e.ClickCount, Keyboard.Modifiers);
        e.Handled = true;
        if (_drag is not null && e.ButtonState == MouseButtonState.Released)
        {
            // What had been typed took long to enter, and the button was let go meanwhile.
            _drag = null;
        }
        if (_drag is not null)
        {
            CaptureMouse();
        }
    }

    /// <summary>The mouse button goes down (tests call it as well).</summary>
    internal void Press(Point p, bool right, int clicks, ModifierKeys keys)
    {
        var (zone, row, col) = Hit(p);
        var shift = keys.HasFlag(ModifierKeys.Shift);
        var ctrl = keys.HasFlag(ModifierKeys.Control);
        if (zone == Zone.Box && (right || shift || ctrl || _vm!.IsPainting || _vm.Panel is Panels.IPicksCells { IsPicking: true }))
        {
            zone = Zone.Cell;
        }
        if (zone == Zone.Frame && (right || shift || clicks > 1))
        {
            // Only a plain press takes hold of the cells.
            zone = Zone.Cell;
        }
        if (zone == Zone.None)
        {
            if (clicks == 2 && _plan is not null && p.X >= _rowHead && p.Y >= _colHead)
            {
                // The header, the footer, the margins: all of that is set on the page for printing.
                _vm!.ShowPrintPage();
                return;
            }
            if (_editor.Session is null || _editor.Finish())
            {
                Focus();
            }
            return;
        }
        if (zone == Zone.Break)
        {
            if (right)
            {
                Focus();
                _vm!.ShowBreakMenu(this, col < 0, col < 0 ? row : col);
                return;
            }
            Focus();
            _drag = new DragState(Drag.Break) { IsRows = col < 0, Index = col < 0 ? row : col, Start = col < 0 ? p.Y : p.X };
            return;
        }
        if (zone == Zone.Arrow && !right)
        {
            Focus();
            _editor.OpenChoices();
            return;
        }
        if (zone == Zone.Why)
        {
            Focus();
            _vm!.SuspectsCommand.Execute(null);
            return;
        }
        if (zone == Zone.ColEdge && !right && _vm!.ShowsFormulas)
        {
            // What is seen now is not how wide the column is.
            _vm.Shell.ShowToast(Loc.Get("Formulas_NoWidth"));
            return;
        }
        if (_editor.Session is not null && zone is Zone.Cell or Zone.Handle or Zone.Filter or Zone.Fold && !right && _editor.CanPoint)
        {
            // A formula is being typed: a click puts the cell's address into it.
            _editor.PointTo(new CellPos(row, col), extend: shift);
            _drag = new DragState(Drag.Point);
            return;
        }
        if (_editor.Session is not null && zone != Zone.None && !_editor.Finish())
        {
            return;
        }
        Focus();
        EnterPart(_down.PartAt(p.Y) == 1, _over.PartAt(p.X) == 1);
        _tabStart = null;
        Hover(null);
        if (zone is Zone.Cell or Zone.Handle or Zone.Filter or Zone.Fold or Zone.Frame or Zone.Box)
        {
            if (PressPicture(p, right, clicks, keys))
            {
                return;
            }
        }
        else
        {
            _vm!.ChoosePicture(null);
        }
        if (right)
        {
            if (zone is Zone.Cell or Zone.Handle or Zone.Filter or Zone.Fold && !Place.Areas.Any(a => a.Contains(row, col)))
            {
                Place.Go(row, col);
            }
            else if (zone is Zone.ColHead or Zone.ColEdge && !Place.Areas.Any(a => a.IsWholeCols && a.Contains(0, col)))
            {
                SelectCols(col, col);
            }
            else if (zone is Zone.RowHead or Zone.RowEdge && !Place.Areas.Any(a => a.IsWholeRows && a.Contains(row, 0)))
            {
                SelectRows(row, row);
            }
            if (zone != Zone.Outline)
            {
                _vm!.ShowCellMenu(this, word: zone is Zone.Cell or Zone.Handle ? WordAt(p) : null);
            }
            return;
        }
        switch (zone)
        {
            case Zone.Outline:
                PressOutline(p);
                break;
            case Zone.Corner:
                Place.Select(Area.Whole, Place.Active);
                break;
            case Zone.ColEdge when clicks == 2:
                _vm!.AutoWidth(ColsToSize(col));
                break;
            case Zone.RowEdge when clicks == 2:
                _vm!.AutoHeight(RowsToSize(row));
                break;
            case Zone.ColEdge:
                _drag = new DragState(Drag.ColWidth) { Index = col, Start = p.X, Size = Metrics.ColWidth(col) };
                break;
            case Zone.RowEdge:
                _drag = new DragState(Drag.RowHeight) { Index = row, Start = p.Y, Size = Metrics.RowHeight(row) };
                break;
            case Zone.ColHead:
                if (shift)
                {
                    Place.ExtendLine(false, col);
                }
                else
                {
                    SelectCols(col, col, ctrl);
                }
                _drag = new DragState(Drag.Cols);
                break;
            case Zone.RowHead:
                if (shift)
                {
                    Place.ExtendLine(true, row);
                }
                else
                {
                    SelectRows(row, row, ctrl);
                }
                _drag = new DragState(Drag.Rows);
                break;
            case Zone.Filter:
                Place.Go(row, col);
                _vm!.ShowFilter(row, col);
                break;
            case Zone.Fold:
            case Zone.Cell when clicks == 2 && _vm!.PivotFoldAt(row, col) is not null:
                Place.Go(row, col);
                _vm!.FoldPivot(row, col);
                break;
            case Zone.Handle:
                _drag = new DragState(Drag.Fill);
                break;
            case Zone.Box:
                // One press ticks; the second one of a double click is another one.
                Place.Go(row, col);
                _vm!.Tick([Area.Of(Place.Active.Row, Place.Active.Col)], Sheet.BoxAt(Place.Active.Row, Place.Active.Col) == false);
                break;
            case Zone.Frame:
                _drag = new DragState(Drag.Move) { From = new CellPos(row, col), Keys = keys };
                break;
            case Zone.Cell when ctrl && !shift && _vm!.Editor.LinkAt(Sheet, new CellPos(row, col)) is not null:
                Place.Go(row, col);
                ShellHost.Watch(_vm.FollowLinkAsync());
                break;
            case Zone.Cell when clicks == 2:
                _editor.Begin(null, enterMode: false);
                break;
            case Zone.Cell:
                if (shift)
                {
                    Place.ExtendTo(row, col);
                }
                else
                {
                    Place.Go(row, col, ctrl);
                }
                _drag = new DragState(Drag.Cells);
                break;
        }
    }

    private void SelectCols(int from, int to, bool add = false) => Place.Select(new Area(0, from, A1.MaxRows - 1, to), new CellPos(Math.Min(Place.Top, FirstRow), from), add);

    private void SelectRows(int from, int to, bool add = false) => Place.Select(new Area(from, 0, to, A1.MaxCols - 1), new CellPos(from, _cols.Count > 0 ? _cols[0].Index : 0), add);

    private int FirstRow => _rows.Count > 0 ? _rows[0].Index : 0;

    /// <summary>Dragging the edge of one of several selected columns sizes all of them.</summary>
    private (int, int) ColsToSize(int col) => Place.Areas.FirstOrDefault(a => a.IsWholeCols && a.Contains(0, col)) is { Cols: > 0 } a && a.IsWholeCols ? (a.Col1, a.Col2) : (col, col);

    private (int, int) RowsToSize(int row) => Place.Areas.FirstOrDefault(a => a.IsWholeRows && a.Contains(row, 0)) is { Rows: > 0 } a && a.IsWholeRows ? (a.Row1, a.Row2) : (row, row);

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_vm is not { Shell.IsAway: false })
        {
            return;
        }
        var p = e.GetPosition(this);
        if (_drag is null)
        {
            var (zone, row, col) = Hit(p);
            var handle = HandleAt(p);
            var picture = handle >= 0 || zone is Zone.Cell or Zone.Handle or Zone.Filter or Zone.Fold or Zone.Frame or Zone.Box && PictureAt(p) is not null;
            Hover(zone is Zone.Cell or Zone.Frame or Zone.Box && !picture && _editor.Session is null ? new CellPos(row, col) : null, picture && handle < 0 ? p : null);
            Cursor = zone switch
            {
                _ when handle >= 0 && _vm.ChosenPicture is { IsShape: true, Turn: 0, Shape.Part.IsLine: true } => Cursors.Cross,
                _ when handle >= 0 => handle % 2 == 0 ? Cursors.SizeNWSE : Cursors.SizeNESW,
                Zone.Break when !picture => col < 0 ? Cursors.SizeNS : Cursors.SizeWE,
                _ when _pointed is { OnButton: true } => Cursors.Hand,
                _ when picture && (SliceAt(p) is not null || LeverAt(p) is not null) => Cursors.Hand,
                _ when picture && PictureAt(p) is { Picture: { IsButton: true } button } && !IsChosen(button) => Cursors.Hand,
                _ when picture => Cursors.SizeAll,
                Zone.Cell when Keyboard.Modifiers == ModifierKeys.Control && _vm.Editor.LinkAt(Sheet, new CellPos(row, col)) is not null => Cursors.Hand,
                Zone.ColEdge => Cursors.SizeWE,
                Zone.RowEdge => Cursors.SizeNS,
                Zone.ColHead => Cursors.Arrow,
                Zone.RowHead => Cursors.Arrow,
                Zone.Filter or Zone.Arrow or Zone.Why or Zone.Box => Cursors.Hand,
                Zone.Outline => OutlineAt(p) is null ? Cursors.Arrow : Cursors.Hand,
                Zone.Corner => Cursors.Arrow,
                Zone.Handle => Cursors.SizeNWSE,
                Zone.Frame => Cursors.SizeAll,
                _ => Cursors.Cross,
            };
            return;
        }
        Move(p);
        // Outside the window the sheet scrolls by itself.
        var outside = p.X < _rowHead || p.Y < _colHead || p.X > RenderSize.Width || p.Y > RenderSize.Height;
        if (!_scrollTimerReady)
        {
            _scrollTimerReady = true;
            _scrollTimer.Tick += (_, _) => ScrollWhileDragging();
        }
        _scrollTimer.IsEnabled = outside && _drag.Kind is Drag.Cells or Drag.Cols or Drag.Rows or Drag.Fill or Drag.Point or Drag.Move or Drag.Break;
    }

    private void ScrollWhileDragging()
    {
        if (_drag is null || Mouse.LeftButton != MouseButtonState.Pressed)
        {
            _scrollTimer.Stop();
            return;
        }
        var p = Mouse.GetPosition(this);
        var down = p.Y > RenderSize.Height ? 1 : p.Y < _colHead ? -1 : 0;
        var right = p.X > RenderSize.Width ? 1 : p.X < _rowHead ? -1 : 0;
        if (down == 0 && right == 0)
        {
            _scrollTimer.Stop();
            return;
        }
        ScrollTo(Math.Max(0, Place.Top + down), Math.Max(0, Place.Left + right));
        Dispatcher.BeginInvoke(() => Move(p), DispatcherPriority.Background);
    }

    internal void Move(Point p)
    {
        if (_drag is not { } d)
        {
            return;
        }
        var inside = new Point(Math.Clamp(p.X, _rowHead, Math.Max(_rowHead, RenderSize.Width - 1)), Math.Clamp(p.Y, _colHead, Math.Max(_colHead, RenderSize.Height - 1)));
        if (_rows.Count == 0 || _cols.Count == 0)
        {
            return;
        }
        int row = _rows[_down.Nearest(inside.Y)].Index, col = _cols[_over.Nearest(inside.X)].Index;
        switch (d.Kind)
        {
            case Drag.Cells when Place.Lead != new CellPos(row, col):
                Place.ExtendTo(row, col);
                break;
            case Drag.Cols when Place.Lead.Col != col:
                Place.ExtendLine(false, col);
                break;
            case Drag.Rows when Place.Lead.Row != row:
                Place.ExtendLine(true, row);
                break;
            case Drag.Point:
                _editor.PointTo(new CellPos(row, col), extend: true);
                break;
            case Drag.ColWidth:
                (_resizeLine, _resizeRows) = (Math.Max(p.X, d.Start - d.Size), false);
                RedrawOverlay();
                break;
            case Drag.RowHeight:
                (_resizeLine, _resizeRows) = (Math.Max(p.Y, d.Start - d.Size), true);
                RedrawOverlay();
                break;
            case Drag.Fill:
                _fillTarget = FillTarget(row, col);
                RedrawOverlay();
                break;
            case Drag.Move:
                _moveTarget = MoveTarget(d, row, col, (Keyboard.Modifiers | d.Keys).HasFlag(ModifierKeys.Control));
                RedrawOverlay();
                break;
            case Drag.Break when Math.Abs((d.IsRows ? p.Y : p.X) - d.Start) > 3 || _movedBreak is not null:
                DragBreak(d, inside);
                break;
            case Drag.Button:
                DragButton(p);
                break;
            case Drag.Slice:
                DragSlice(p);
                break;
            case Drag.Picture or Drag.PictureSize:
                DragPicture(p, d.Kind == Drag.PictureSize);
                break;
        }
    }

    /// <summary>The filled area grows in one direction: the one in which the mouse has gone further.</summary>
    private Area FillTarget(int row, int col)
    {
        var a = Place.Area;
        if (a.Contains(row, col))
        {
            return a;
        }
        var down = Math.Max(row - a.Row2, a.Row1 - row);
        var right = Math.Max(col - a.Col2, a.Col1 - col);
        return down >= right
            ? row > a.Row2 ? a with { Row2 = row } : a with { Row1 = row }
            : col > a.Col2 ? a with { Col2 = col } : a with { Col1 = col };
    }

    /// <summary>As far from their place as the mouse has gone, but not over the edge of the sheet; whole columns only go sideways.</summary>
    private (Area, bool)? MoveTarget(DragState d, int row, int col, bool copy)
    {
        var a = Place.Area;
        var down = a.IsWholeCols ? 0 : Math.Clamp(row - d.From.Row, -a.Row1, A1.MaxRows - 1 - a.Row2);
        var right = a.IsWholeRows ? 0 : Math.Clamp(col - d.From.Col, -a.Col1, A1.MaxCols - 1 - a.Col2);
        return down == 0 && right == 0 ? null : (a.Move(down, right), copy);
    }

    /// <summary>Something is being pulled about with the mouse: cells, a line between columns, a picture. (Selecting cells is no such thing.)</summary>
    private bool IsPulling => _cutDrag is not null || _drag is not null and not { Kind: Drag.Cells or Drag.Rows or Drag.Cols };

    /// <summary>Escape puts back what is being dragged.</summary>
    internal bool LetGo()
    {
        if (!IsPulling)
        {
            return false;
        }
        EndCutDrag(false);
        _cutDown?.ReleaseMouseCapture();
        _cutOver?.ReleaseMouseCapture();
        ReleaseMouseCapture();
        // Without the mouse (or when it was lost already) nobody else tells.
        Forget();
        return true;
    }

    /// <summary>What was being dragged stays where it was.</summary>
    private void Forget()
    {
        if (_drag is null)
        {
            return;
        }
        _drag = null;
        _fillTarget = null;
        _moveTarget = null;
        _pictureTarget = null;
        _lineTarget = null;
        ForgetTie();
        _resizeLine = null;
        _movedBreak = null;
        _scrollTimer.Stop();
        LoseButton();
        LoseSlice();
        RedrawOverlay();
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (_drag is not null && e.ChangedButton == MouseButton.Left)
        {
            Release(e.GetPosition(this), Keyboard.Modifiers.HasFlag(ModifierKeys.Control));
            ReleaseMouseCapture();
            e.Handled = true;
        }
    }

    internal void Release(Point p, bool ctrl = false)
    {
        if (_drag is not { } d)
        {
            return;
        }
        _drag = null;
        _scrollTimer.Stop();
        _resizeLine = null;
        var target = _fillTarget;
        _fillTarget = null;
        var moved = _moveTarget;
        _moveTarget = null;
        var broken = _movedBreak;
        _movedBreak = null;
        switch (d.Kind)
        {
            case Drag.ColWidth when Math.Abs(p.X - d.Start) > 1:
                _vm!.SetWidth(ColsToSize(d.Index), Metrics.WidthFor(Math.Max(0, d.Size + p.X - d.Start)));
                break;
            case Drag.RowHeight when Math.Abs(p.Y - d.Start) > 1:
                _vm!.SetHeight(RowsToSize(d.Index), Metrics.HeightFor(Math.Max(0, d.Size + p.Y - d.Start)));
                break;
            case Drag.Fill when target is { } t && t != Place.Area:
                _vm!.FillTo(t, ctrl);
                break;
            case Drag.Move when moved is { } to:
                ShellHost.Watch(_vm!.MoveCellsAsync(Place.Area, to.Area, ctrl || to.Copy && d.Keys.HasFlag(ModifierKeys.Control)));
                break;
            case Drag.Move:
                // It was only a click after all, on a cell that lies at the line.
                Place.Go(d.From.Row, d.From.Col, d.Keys.HasFlag(ModifierKeys.Control));
                break;
            case Drag.Cells or Drag.Rows or Drag.Cols:
                _vm!.SelectionMade();
                break;
            case Drag.Break when broken is var (rows, from, to) && to != from:
                _vm!.MoveBreak(rows, from, to);
                break;
            case Drag.Button:
                DragButton(p);
                DropButton();
                break;
            case Drag.Slice:
                DropSlice();
                break;
            case Drag.Picture or Drag.PictureSize:
                DropPicture(d.Kind == Drag.PictureSize);
                break;
        }
        _pictureTarget = null;
        _lineTarget = null;
        ForgetTie();
        RedrawOverlay();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        Forget();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_vm is not { Shell.IsAway: false })
        {
            return;
        }
        var steps = Math.Max(1, Math.Abs(e.Delta) / 120) * Math.Sign(e.Delta);
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            _vm.Zoom = Math.Round((_vm.Zoom + (steps * 0.1)) * 10) / 10;
        }
        else if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            var part = _over.PartAt(e.GetPosition(this).X);
            ScrollPart(false, part, Math.Max(0, Place.First(false, part) - (steps * 2)));
        }
        else if (!TurnSlicer(e.GetPosition(this), -steps))
        {
            // The part under the mouse, whichever has the keyboard.
            ScrollRows(-steps * 3, _down.PartAt(e.GetPosition(this).Y));
        }
        e.Handled = true;
    }

    /// <summary>Scrolls over visible rows, so hidden ones do not make the sheet stand still.</summary>
    /// <param name="by">How many; upwards below zero.</param>
    /// <param name="part">The part of a cut window; null for the one that has the keyboard.</param>
    public void ScrollRows(int by, int? part = null)
    {
        var which = part ?? ActivePart(true);
        var top = Place.First(true, which);
        for (var left = Math.Abs(by); left > 0 && Beside(true, top, Math.Sign(by)) is { } next && next >= _down.Least; left--)
        {
            top = next;
        }
        ScrollPart(true, which, top);
    }

    // ---- Keyboard ----

    protected override void OnTextInput(TextCompositionEventArgs e)
    {
        base.OnTextInput(e);
        if (IsOnCutBar(e.OriginalSource))
        {
            return;
        }
        if (_vm is { Shell.IsBusy: false } && _editor.Session is null && e.Text.Length > 0 && !char.IsControl(e.Text[0]))
        {
            if (!_vm.TypeOnShape(e.Text))
            {
                _editor.Begin(e.Text, enterMode: true);
            }
            e.Handled = true;
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (IsOnCutBar(e.OriginalSource))
        {
            // The keys go about among the buttons there.
            return;
        }
        if (_vm is { Shell.IsBusy: false } && !e.Handled)
        {
            if (e.IsRepeat && e.Key is (Key.Enter or Key.Space) && _vm.ChosenPicture is { IsButton: true })
            {
                // Held down, it presses a button once.
                e.Handled = true;
                return;
            }
            e.Handled = Press(e.Key == Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers);
        }
    }

    private bool IsOnCutBar(object source) => source is Visual v && (_cutDown?.IsAncestorOf(v) == true || _cutOver?.IsAncestorOf(v) == true);

    /// <summary>A key on the sheet, nothing being typed (tests call it as well).</summary>
    internal bool Press(Key key, ModifierKeys keys)
    {
        var vm = _vm!;
        var shift = keys.HasFlag(ModifierKeys.Shift);
        var ctrl = keys.HasFlag(ModifierKeys.Control);
        var alt = keys.HasFlag(ModifierKeys.Alt);
        if (IsPulling)
        {
            // Another cell, another sheet, another picture in the middle of it: letting go would move something nobody has taken hold of.
            if (key == Key.Escape)
            {
                LetGo();
            }
            return key is not (Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt);
        }
        Hover(null);
        if (key == Key.Enter && !ctrl && !alt && vm.SheetView.EndPicking(true))
        {
            return true;
        }
        if (PressOnPicture(key, ctrl, shift, alt))
        {
            return true;
        }
        if (alt)
        {
            switch (key)
            {
                case Key.PageDown: ScrollPage(0, 1, shift); return true;
                case Key.PageUp: ScrollPage(0, -1, shift); return true;
                case Key.Down when Matrix.Sheets.Editing.Editor.FilterAt(Sheet, Place.Active.Row, Place.Active.Col) is not null: vm.ShowFilter(Place.Active.Row, Place.Active.Col); return true;
                case Key.Down when vm.HasChoices: _editor.OpenChoices(); return true;
                case Key.OemPlus: vm.SumCommand.Execute(null); return true;
                case Key.F1: vm.NewChartCommand.Execute(null); return true;
                case Key.Left or Key.Right when shift && vm.PivotFoldAt(Place.Active.Row, Place.Active.Col) is { } fold:
                    if (fold.Folded == (key == Key.Right))
                    {
                        vm.PivotFoldCommand.Execute(null);
                    }
                    return true;
                case Key.Right when shift: vm.GroupCommand.Execute(null); return true;
                case Key.Left when shift: vm.UngroupCommand.Execute(null); return true;
            }
            return false;
        }
        switch (key)
        {
            case Key.Up: Step(-1, 0, shift, ctrl); return true;
            case Key.Down: Step(1, 0, shift, ctrl); return true;
            case Key.Left: Step(0, -1, shift, ctrl); return true;
            case Key.Right: Step(0, 1, shift, ctrl); return true;
            case Key.PageDown when ctrl && shift: vm.JoinNext(1); return true;
            case Key.PageUp when ctrl && shift: vm.JoinNext(-1); return true;
            case Key.PageDown when ctrl: vm.NextSheet(1); return true;
            case Key.PageUp when ctrl: vm.NextSheet(-1); return true;
            case Key.PageDown: ScrollPage(1, 0, shift); return true;
            case Key.PageUp: ScrollPage(-1, 0, shift); return true;
            case Key.Home when ctrl: MoveTo(_down.Least, _over.Least, shift); return true;
            case Key.Home: MoveTo(shift ? Place.Lead.Row : Place.Active.Row, 0, shift, right: -1); return true;
            case Key.End when ctrl:
                var used = Sheet.UsedArea;
                MoveTo(used.Row2, used.Col2, shift);
                return true;
            case Key.End:
                var data = Sheet.Cells.Row(Place.Active.Row);
                MoveTo(shift ? Place.Lead.Row : Place.Active.Row, Math.Max(0, data?.LastCol ?? 0), shift);
                return true;
            case Key.Enter when ctrl: return true;
            case Key.Enter: AfterEntry(down: true, back: shift); return true;
            case Key.Tab: AfterEntry(down: false, back: shift); return true;
            case Key.F2 when shift: vm.NoteCommand.Execute(null); return true;
            case Key.F2: _editor.Begin(null, enterMode: false); return true;
            case Key.F3 when shift: vm.FunctionsCommand.Execute(null); return true;
            case Key.F3 when ctrl: vm.NamesCommand.Execute(null); return true;
            case Key.Back: _editor.Begin("", enterMode: true); return true;
            case Key.Delete when vm.DeleteBoxes(): return true;
            case Key.Delete: vm.ClearCommand.Execute(null); return true;
            case Key.Space when !ctrl && !shift && vm.TickBoxes(): return true;
            case Key.Escape when _editor.CloseNote(): return true;
            case Key.Escape when vm.IsTogether && vm.CopiedArea is null: vm.Leave(); return true;
            case Key.Escape when vm.CopiedArea is null && vm.Shell.IsFullScreen: vm.Shell.IsFullScreen = false; return true;
            case Key.Escape: vm.ForgetCopy(); return true;
            case Key.F7: vm.SpellingCommand.Execute(null); return true;
            case Key.F9: vm.RecalculateCommand.Execute(null); return true;
            case Key.F8 when vm.SuspectsCommand.CanExecute(null): vm.SuspectsCommand.Execute(null); return true;
            case Key.F10 when shift: vm.ShowCellMenu(this, atCell: true); return true;
            case Key.Apps: vm.ShowCellMenu(this, atCell: true); return true;
            case Key.Space when ctrl && shift: Place.Select(Area.Whole, Place.Active); return true;
            case Key.Space when ctrl: Place.Select(new Area(0, Place.Area.Col1, A1.MaxRows - 1, Place.Area.Col2), Place.Active); return true;
            case Key.Space when shift: Place.Select(new Area(Place.Area.Row1, 0, Place.Area.Row2, A1.MaxCols - 1), Place.Active); return true;
        }
        if (!ctrl)
        {
            return false;
        }
        switch (key)
        {
            case Key.A:
                var region = vm.Editor.Region(Sheet, Area.Of(Place.Active.Row, Place.Active.Col));
                Place.Select(Place.Area == region || region.IsSingle ? Area.Whole : region, Place.Active);
                return true;
            case Key.K when shift: vm.ShowFormulasCommand.Execute(null); return true;
            case Key.C or Key.Insert: vm.CopyCommand.Execute(null); return true;
            case Key.X: vm.CutCommand.Execute(null); return true;
            case Key.V when shift: vm.PasteValuesCommand.Execute(null); return true;
            case Key.V: vm.PasteCommand.Execute(null); return true;
            case Key.B: vm.BoldCommand.Execute(null); return true;
            case Key.I: vm.ItalicCommand.Execute(null); return true;
            case Key.U: vm.UnderlineCommand.Execute(null); return true;
            case Key.D5: vm.StrikeCommand.Execute(null); return true;
            case Key.D: vm.FillDownCommand.Execute(null); return true;
            case Key.R: vm.FillRightCommand.Execute(null); return true;
            case Key.E: vm.FlashCommand.Execute(null); return true;
            case Key.D1 or Key.NumPad1: vm.FormatCellsCommand.Execute(null); return true;
            case Key.T when !shift: vm.TableCommand.Execute(null); return true;
            case Key.K: vm.LinkCommand.Execute(null); return true;
            case Key.L when shift: vm.ToggleFilterCommand.Execute(null); return true;
            case Key.OemComma when shift: _editor.Begin(DateTime.Now.ToString("t", Sheet.Book.Culture), enterMode: true); return true;
            case Key.OemComma: _editor.Begin(DateTime.Now.ToString("d", Sheet.Book.Culture), enterMode: true); return true;
            case Key.Add or Key.OemPlus: vm.InsertCommand.Execute(null); return true;
            case Key.Subtract or Key.OemMinus: vm.DeleteCommand.Execute(null); return true;
            case Key.D0 or Key.NumPad0: vm.Zoom = 1; return true;
        }
        return false;
    }

    /// <param name="row">Where to.</param>
    /// <param name="col">Where to.</param>
    /// <param name="extend">The selection grows up to there.</param>
    /// <param name="down">The way that leads there, for finding a cell that can be seen: upwards below zero.</param>
    /// <param name="right">The same sideways.</param>
    /// <param name="leaps">Where the sheets of paper end, it goes on to those further on in that direction.</param>
    private void MoveTo(int row, int col, bool extend, int down = 0, int right = 0, bool leaps = false)
    {
        _tabStart = null;
        if (!extend)
        {
            // Nobody is to type where he sees nothing.
            Settle();
            var to = Reach(new CellPos(row, col), down, right);
            if (leaps && (Sheet.MergeAt(to.Row, to.Col)?.TopLeft ?? to) == Place.Active)
            {
                to = NextPaper(to, down, right) ?? to;
            }
            (row, col) = (to.Row, to.Col);
        }
        if (extend)
        {
            Place.ExtendTo(row, col);
            BringIntoView(Place.Lead.Row, Place.Lead.Col);
        }
        else
        {
            Place.Go(row, col);
            BringIntoView(Place.Active.Row, Place.Active.Col);
        }
        Announce();
    }

    /// <param name="down">Downwards 1, upwards -1.</param>
    /// <param name="right">To the right 1, to the left -1.</param>
    /// <param name="extend">The selection grows.</param>
    /// <param name="jump">To the edge of the filled cells.</param>
    /// <param name="isEntry">Something has been typed, and what comes next is typed beside it: nobody wants to be taken to the next sheet of paper with it.</param>
    internal void Step(int down, int right, bool extend, bool jump, bool isEntry = false)
    {
        Settle();
        var from = extend ? Place.Lead : Place.Active;
        var (row, col) = (from.Row, from.Col);
        if (!extend && Sheet.MergeAt(row, col) is { } m)
        {
            // Out of a merged cell on the other side.
            row = down > 0 ? m.Row2 : m.Row1;
            col = right > 0 ? m.Col2 : m.Col1;
        }
        if (jump)
        {
            (row, col) = Jump(row, col, down, right);
        }
        else
        {
            if (NextStep(row, col, down, right) is not { } next)
            {
                // There is nothing more to be seen straight on. Whoever stands where nothing can be seen at all gets out of there.
                if (!extend)
                {
                    var before = Place.Active;
                    MoveTo(row, col, false, down, right, leaps: !isEntry);
                    if (isEntry && Place.Active == before && _plan is { GoesOn: false })
                    {
                        // What is typed next would take the place of what has just been typed.
                        _vm!.Shell.ShowToast(Loc.Get("View_PaperEnds"));
                    }
                }
                return;
            }
            (row, col) = (next.Row, next.Col);
        }
        MoveTo(row, col, extend, down, right, leaps: true);
    }

    /// <summary>The next cell in a direction that can be seen; null when there is none.</summary>
    private CellPos? NextStep(int row, int col, int down, int right)
    {
        var (rows, line, by) = (down != 0, down != 0 ? row : col, down + right);
        CellPos At(int i) => rows ? new CellPos(i, col) : new CellPos(row, i);
        if (by > 0)
        {
            // On paper there is nothing after the last page.
            var last = _plan is { GoesOn: false } plan ? LastOf(rows ? plan.Rows : plan.Cols) : Most(rows) - 1;
            return Lines(rows, line + 1).TakeWhile(i => i <= last).Where(i => SizeOf(rows, i) > 0 && !IsNowhere(At(i))).Select(i => (CellPos?)At(i)).FirstOrDefault();
        }
        for (var i = line - 1; i >= 0; i--)
        {
            if (SizeOf(rows, i) > 0 && !IsNowhere(At(i)))
            {
                return At(i);
            }
        }
        return null;
    }

    /// <summary>Ctrl + arrow: to the edge of the filled cells, or over the empty ones to the next filled one.</summary>
    private (int, int) Jump(int row, int col, int down, int right)
    {
        var used = Sheet.UsedArea;
        bool Filled(int r, int c) => !Sheet.ValueAt(r, c).IsEmpty;
        bool Inside(int r, int c) => r >= 0 && c >= 0 && r <= used.Row2 && c <= used.Col2;
        int r = row + down, c = col + right;
        if (r < 0 || c < 0 || r >= A1.MaxRows || c >= A1.MaxCols)
        {
            return (row, col);
        }
        if (Filled(row, col) && Inside(r, c) && Filled(r, c))
        {
            while (Inside(r + down, c + right) && Filled(r + down, c + right))
            {
                (r, c) = (r + down, c + right);
            }
            return (r, c);
        }
        while (Inside(r, c) && !Filled(r, c))
        {
            (r, c) = (r + down, c + right);
        }
        if (Inside(r, c))
        {
            return (r, c);
        }
        return down < 0 ? (0, col) : right < 0 ? (row, 0) : down > 0 ? (A1.MaxRows - 1, col) : (row, A1.MaxCols - 1);
    }

    private void ScrollPage(int down, int right, bool extend)
    {
        var (rows, cols) = Page;
        var from = extend ? Place.Lead : Place.Active;
        var row = Math.Clamp(from.Row + (down * rows), 0, A1.MaxRows - 1);
        var col = Math.Clamp(from.Col + (right * cols), 0, A1.MaxCols - 1);
        ScrollTo(Math.Max(_down.Least, Place.Top + (down * rows)), Math.Max(_over.Least, Place.Left + (right * cols)));
        MoveTo(row, col, extend, down, right, leaps: true);
    }

    /// <summary>Enter and Tab: to the next cell, or on inside the selection. After Tabs, Enter goes back to where they began.</summary>
    internal void AfterEntry(bool down, bool back)
    {
        if (Place.Step(down, back))
        {
            BringIntoView(Place.Active.Row, Place.Active.Col);
            Announce();
            return;
        }
        if (down)
        {
            var col = _tabStart ?? Place.Active.Col;
            if (_tabStart is not null && col != Place.Active.Col)
            {
                Place.Go(Place.Active.Row, col);
            }
            Step(back ? -1 : 1, 0, false, false, isEntry: true);
            return;
        }
        if (TabInTable(back))
        {
            return;
        }
        var start = _tabStart ?? Place.Active.Col;
        Step(0, back ? -1 : 1, false, false, isEntry: true);
        _tabStart = start;
    }

    /// <summary>In a table Tab goes on in the next row after the last column; after the last cell a new row begins.</summary>
    private bool TabInTable(bool back)
    {
        var (row, col) = (Place.Active.Row, Place.Active.Col);
        if (ViewModel.CurrentTable is not { } t || !t.DataArea.Contains(row, col) || col != (back ? t.Area.Col1 : t.Area.Col2))
        {
            return false;
        }
        var data = t.DataArea;
        var next = row + (back ? -1 : 1);
        while (next >= data.Row1 && next <= data.Row2 && (SizeOf(true, next) <= 0 || IsNowhere(new CellPos(next, col))))
        {
            next += back ? -1 : 1;
        }
        if (next >= data.Row1 && next <= data.Row2)
        {
            MoveTo(next, back ? t.Area.Col2 : t.Area.Col1, false);
            return true;
        }
        // One empty row at the end is enough.
        if (back || !Sheet.Cells.In(data with { Row1 = data.Row2 }).Any(c => c.Cell.Formula is null && !c.Cell.IsBlank))
        {
            return false;
        }
        ViewModel.AddTableRow();
        _tabStart = null;
        return true;
    }
}
