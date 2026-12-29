// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Model;
using Matrix.Sheets.Shapes;

namespace Matrix.Sheets.UI.Grid;

/// <summary>What is on the sheet besides the cells: the marks of notes, what notes and links say under the mouse, and pictures to be moved about.</summary>
public sealed partial class SheetGrid
{
    private const double HandleSize = 14;

    // ---- Notes and links under the mouse ----

    private readonly Border _card = new() { Visibility = Visibility.Collapsed, IsHitTestVisible = false, CornerRadius = new CornerRadius(6), Padding = new Thickness(12, 8, 12, 9), BorderThickness = new Thickness(2), ClipToBounds = true };
    private readonly StackPanel _cardLines = new();
    private readonly DispatcherTimer _cardTimer = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private CellPos? _cardAt;

    private void MakeCard()
    {
        _card.SetResourceReference(Border.BackgroundProperty, "MxCardBrush");
        _card.SetResourceReference(Border.BorderBrushProperty, "MxAccentBrush");
        _card.Child = _cardLines;
        _top.Children.Add(_card);
        _cardTimer.Tick += (_, _) =>
        {
            _cardTimer.Stop();
            if (_vm is { Shell.IsBusy: false })
            {
                ShowCard();
            }
        };
    }

    /// <summary>What the note or link under the mouse says; empty when nothing is shown.</summary>
    public string Card => _card.Visibility == Visibility.Visible ? string.Join("\n", _cardLines.Children.OfType<TextBlock>().Select(t => t.Text)) : "";

    public FrameworkElement CardBox => _card;

    /// <summary>The mouse is over a cell, over a drawing, or over none of them (tests call it as well).</summary>
    internal void Hover(CellPos? at, Point? onPicture = null)
    {
        PointAtChart(onPicture);
        if (at is { } p)
        {
            p = Matrix.Sheets.Editing.Editor.Owner(Sheet, p);
            at = Sheet.Notes.At(p.Row, p.Col) is not null || _vm!.Editor.LinkAt(Sheet, p) is not null || _vm.SuspectAt(p.Row, p.Col) is not null ? p : null;
        }
        if (at == _cardAt)
        {
            return;
        }
        _cardAt = at;
        _card.Visibility = Visibility.Collapsed;
        _cardTimer.Stop();
        if (at is not null)
        {
            _cardTimer.Start();
        }
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_vm is not null)
        {
            Hover(null);
        }
    }

    private void ShowCard()
    {
        if (_cardAt is not { } at || _drag is not null || RectOf(at.Row, at.Col) is not { } cell)
        {
            return;
        }
        _cardLines.Children.Clear();
        void Say(string text, bool bold = false, double size = 17, double above = 0)
        {
            var t = new TextBlock { Text = text.Length > 1200 ? text[..1200] + "…" : text, FontSize = size, FontWeight = bold ? FontWeights.Bold : FontWeights.Normal, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, above, 0, 0) };
            t.SetResourceReference(TextBlock.ForegroundProperty, "MxTextBrush");
            _cardLines.Children.Add(t);
        }
        if (_vm!.SuspectAt(at.Row, at.Col) is { } suspect)
        {
            Say(Panels.SuspectWords.Title(suspect), true, 16);
            Say(Panels.SuspectWords.Short(suspect), size: 16, above: 2);
        }
        if (Sheet.Notes.At(at.Row, at.Col) is { } note)
        {
            if (note.IsThread)
            {
                foreach (var r in note.Thread.Take(12))
                {
                    Say(_vm!.RemarkHead(r), true, 15, _cardLines.Children.Count > 0 ? 8 : 0);
                    Say(r.Text);
                }
            }
            else
            {
                if (note.Prefix.Length > 0)
                {
                    Say(note.Author, true, 15);
                }
                Say(note.Body);
            }
        }
        if (_vm.Editor.LinkAt(Sheet, at) is { } link)
        {
            var above = _cardLines.Children.Count > 0 ? 10 : 0;
            if (link.Tip is { Length: > 0 } tip)
            {
                Say(tip, above: above);
                above = 4;
            }
            // Where it really leads is always said, whatever the maker of the file has written beside it.
            Say(LinkTarget.Readable(link.Target, 300), true, 16, above);
            Say(Loc.Get("Link_CtrlClick"), size: 15, above: 2);
        }
        _card.Visibility = Visibility.Visible;
        var room = RenderSize;
        _card.MaxWidth = Math.Max(140, Math.Min(420, room.Width - 12));
        _card.MaxHeight = Math.Max(60, room.Height - 8);
        _card.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = _card.DesiredSize;
        var place = cell.Right + 10 + size.Width + 4 <= room.Width
            ? new Point(cell.Right + 10, Math.Max(4, Math.Min(cell.Top, room.Height - size.Height - 4)))
            : new Point(Math.Max(4, Math.Min(cell.Left, room.Width - size.Width - 4)), cell.Bottom + 8 + size.Height + 4 <= room.Height ? cell.Bottom + 8 : Math.Max(4, cell.Top - size.Height - 8));
        Canvas.SetLeft(_card, place.X);
        Canvas.SetTop(_card, place.Y);
    }

    /// <summary>A small triangle in the corner of every cell with a note.</summary>
    private void DrawNoteMarks(DrawingContext dc, Pane p)
    {
        if (Sheet.Notes.IsEmpty)
        {
            return;
        }
        var size = Math.Clamp(7 * CellZoom, 6, 20);
        var brush = Appearance.Brush("MxCriticalBrush");
        var edge = new Pen(Appearance.Brush("MxSheetBrush"), 1.2);
        int top = _rows[p.Rows].Index, bottom = _rows[p.Rows + p.RowCount - 1].Index, left = _cols[p.Cols].Index, right = _cols[p.Cols + p.ColCount - 1].Index;
        foreach (var note in Sheet.Notes.All)
        {
            var a = Sheet.MergeAt(note.At.Row, note.At.Col) ?? Area.Of(note.At.Row, note.At.Col);
            if (a.Row2 < top || a.Row1 > bottom || a.Col2 < left || a.Col1 > right)
            {
                continue;
            }
            var r = _drawer.TrueRect(a, p);
            var s = Math.Min(size, Math.Min(r.Width, r.Height) * 0.7);
            if (s < 2)
            {
                continue;
            }
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(new Point(r.Right - s, r.Top), true, true);
                c.LineTo(new Point(r.Right, r.Top), true, false);
                c.LineTo(new Point(r.Right, r.Top + s), true, false);
            }
            dc.DrawGeometry(brush, edge, g);
        }
    }

    // ---- Pictures ----

    private Rect? _pictureTarget;
    private Rect _pictureStart;
    private Point _grabbed;
    private int _corner;

    /// <summary>Places of drawings at normal size.</summary>
    public DrawingRoom Room => _plan is { } plan ? new(plan.MetricsFor(1, 1)) : RoomOf(Sheet);

    internal DrawingRoom RoomOf(Sheet sheet) => new(new Metrics(sheet, 1, 1, Texts));

    /// <summary>What lies on top at a point of the window.</summary>
    private (PictureInfo Picture, Rect Rect)? PictureAt(Point p)
    {
        var pictures = Pictures;
        if (pictures.Count == 0 || p.X < _rowHead || p.Y < _colHead)
        {
            return null;
        }
        foreach (var pane in Panes().Where(x => x.Clip.Contains(p)))
        {
            for (var i = pictures.Count - 1; i >= 0; i--)
            {
                var r = _drawer.PictureRect(pictures[i].Drawing, pane);
                // Beside a line, and inside a shape nothing fills, the cells below are meant.
                if (pictures[i] is { Shape: { } shape, Drawing.Button: null } ? Painter.Shapes.Hits(shape, r, p, CellZoom) : r.Contains(p))
                {
                    return (pictures[i], r);
                }
            }
        }
        return null;
    }

    /// <summary>The visible place of a drawing; null when it cannot be seen.</summary>
    public Rect? RectOf(PictureInfo picture)
    {
        foreach (var pane in PanesFromActive())
        {
            var r = _drawer.PictureRect(picture.Drawing, pane);
            // A line may have no height at all, and still be seen.
            if (Rect.Intersect(picture.Shape is null ? r : Rect.Inflate(r, 1, 1), pane.Clip) is { Width: > 0.5, Height: > 0.5 })
            {
                return r;
            }
        }
        return null;
    }

    private static Point CornerOf(Rect r, int corner) => corner switch { 0 => r.TopLeft, 1 => r.TopRight, 2 => r.BottomRight, _ => r.BottomLeft };

    /// <summary>The handle of the chosen drawing at a point: its number (clockwise from the upper left), or -1.</summary>
    private int HandleAt(Point p)
    {
        if (_vm!.ChosenPicture is not { } chosen || RectOf(chosen) is not { } r)
        {
            return -1;
        }
        if (LineEnds(chosen, r) is var (begin, end))
        {
            // A line has two ends: 0 is its beginning, 2 its end. The end first, should they lie together.
            bool Near(Point c) => Math.Abs(p.X - c.X) <= HandleSize && Math.Abs(p.Y - c.Y) <= HandleSize;
            return !chosen.Drawing.CanChange ? -1 : Near(end) ? 2 : Near(begin) ? 0 : -1;
        }
        // The lower right one first: a very small picture has to be able to grow.
        foreach (var i in (int[])[2, 1, 3, 0])
        {
            var c = CornerOf(r, i);
            if (Math.Abs(p.X - c.X) <= HandleSize && Math.Abs(p.Y - c.Y) <= HandleSize)
            {
                return i;
            }
        }
        return -1;
    }

    /// <summary>Where a line begins and where it ends; null for everything that is not a line. One with corners may lie turned by a quarter.</summary>
    private static (Point Begin, Point End)? LineEnds(PictureInfo picture, Rect r) => picture is { IsShape: true, Shape.Part: { IsLine: true } line } && line.SeenIn(new ShapeBox(r.X, r.Y, r.Width, r.Height)).First().Ends is var (a, b)
        ? (new Point(a.X, a.Y), new Point(b.X, b.Y)) : null;

    /// <summary>Where the ends of the chosen line are while one of them is dragged.</summary>
    private (Point Begin, Point End)? _lineTarget;

    // ---- Tying a line to a shape ----

    /// <summary>The shapes a line can be tied to, looked up when somebody takes hold of one of its ends.</summary>
    private IReadOnlyList<TieTarget> _tieTargets = [];

    /// <summary>The place the dragged end would be tied to if it were let go now, and the places of the shape it is near to.</summary>
    private (ShapeTie Tie, Point At)? _tieAt;

    private IReadOnlyList<Point> _tieSpots = [];

    /// <summary>The place of a shape near a point of the window; the shape itself is enough to see its places.</summary>
    private void LookForTie(Point p)
    {
        const double near = 18;
        (_tieAt, _tieSpots) = (null, []);
        var least = near;
        foreach (var t in Enumerable.Reverse(_tieTargets))
        {
            if (_vm!.ChosenPicture is { } own && own.Drawing.Index == t.Drawing.Index || Pictures.FirstOrDefault(x => x.Drawing.Index == t.Drawing.Index) is not { } picture)
            {
                continue;
            }
            foreach (var pane in Panes().Where(x => x.Clip.Contains(p)))
            {
                var r = _drawer.PictureRect(picture.Drawing, pane);
                if (!Rect.Inflate(r, near, near).Contains(p) || picture.Shape is not { } shape)
                {
                    continue;
                }
                // Worked out anew where it is seen: enlarged, and in the part of the window the mouse is in.
                var sites = shape.Part.SeenIn(new ShapeBox(r.X, r.Y, r.Width, r.Height)).FirstOrDefault(x => x.Part.Id == t.Id)?.Sites ?? [];
                var spots = sites.Select(s => new Point(s.At.X, s.At.Y)).ToList();
                _tieSpots = _tieSpots.Count == 0 ? spots : _tieSpots;
                for (var i = 0; i < spots.Count; i++)
                {
                    if ((spots[i] - p).Length < least)
                    {
                        (_tieAt, _tieSpots, least) = ((new ShapeTie(t.Id, i), spots[i]), spots, (spots[i] - p).Length);
                    }
                }
            }
        }
    }

    private void DragLineEnd(Point p, Point begin, Point end)
    {
        var still = _corner == 2 ? begin : end;
        p += (_corner == 2 ? end : begin) - _grabbed;
        LookForTie(p);
        if (_tieAt is var (_, spot))
        {
            _lineTarget = _corner == 2 ? (begin, spot) : (spot, end);
            RedrawOverlay();
            return;
        }
        // Nearly straight is meant to be straight.
        if (Math.Abs(p.Y - still.Y) < 7 && Math.Abs(p.X - still.X) > 14)
        {
            p.Y = still.Y;
        }
        else if (Math.Abs(p.X - still.X) < 7 && Math.Abs(p.Y - still.Y) > 14)
        {
            p.X = still.X;
        }
        _lineTarget = _corner == 2 ? (begin, p) : (p, end);
        RedrawOverlay();
    }

    /// <summary>A press on a drawing chooses it; false when there is none at that point.</summary>
    private bool PressPicture(Point p, bool right, int clicks, ModifierKeys keys)
    {
        var corner = right ? -1 : HandleAt(p);
        if (corner >= 0 && RectOf(_vm!.ChosenPicture!) is { } now)
        {
            (_corner, _pictureStart, _grabbed) = (corner, now, p);
            _tieTargets = _vm!.ChosenPicture is { Shape.Part.IsLine: true } ? _vm.FindOut(() => _vm.Editor.TieTargets(Sheet)) ?? [] : [];
            _drag = new DragState(Drag.PictureSize);
            return true;
        }
        if (PictureAt(p) is not { } hit)
        {
            _vm!.ChoosePicture(null);
            return false;
        }
        if (!right && hit.Picture.IsButton && !IsChosen(hit.Picture))
        {
            if (_vm!.Panel is Panels.IPicksCells { IsPicking: true })
            {
                // The cells below it are meant.
                return false;
            }
            if (clicks > 1)
            {
                // Many press twice where once is enough: that is still one wish.
                return true;
            }
            // It does what it is for when it is let go; to be moved it is chosen with the other button first.
            _vm.ChoosePicture(null);
            _pressed = hit.Picture;
            _isDown = true;
            _drag = new DragState(Drag.Button);
            InvalidateVisual();
            return true;
        }
        if (!right && _vm!.Panel is not Panels.IPicksCells { IsPicking: true } && (PressSlicer(p, clicks, keys) || PressLever(p)))
        {
            return true;
        }
        if (!right && keys is ModifierKeys.Control or ModifierKeys.Shift && (_vm!.Panel is Panels.TogetherShapesPanel || _vm.ChosenPicture is { } first && first.Drawing.Index != hit.Picture.Drawing.Index))
        {
            // Several are meant.
            _vm.PickAlso(hit.Picture);
            return true;
        }
        _vm!.ChoosePicture(hit.Picture);
        if (right)
        {
            _vm.ShowPictureMenu(this);
        }
        else if (hit.Picture.Chart is not null && (clicks == 2 || ZoomButtonAt(p) is not null))
        {
            _vm.EnlargeCommand.Execute(null);
        }
        else if (clicks == 2 && hit.Picture.Slicer is not null)
        {
            _vm.SlicerCommand.Execute(null);
        }
        else if (clicks == 2 && (hit.Picture.IsShape || hit.Picture.IsSmartArt))
        {
            _vm.ShapeCommand.Execute(null);
        }
        else if (clicks == 2)
        {
            _vm.PicturesCommand.Execute(null);
        }
        else
        {
            (_pictureStart, _grabbed) = (hit.Rect, p);
            _drag = new DragState(Drag.Picture);
        }
        return true;
    }

    private PictureInfo? _pressed;
    private bool _isDown;

    private bool IsChosen(PictureInfo picture) => _vm!.ChosenPicture is { } c && c.Drawing.Index == picture.Drawing.Index;

    /// <summary>The button on the sheet that is held down at the moment.</summary>
    private int PressedButton => _isDown && _pressed is { } b ? b.Drawing.Index : -1;

    private void DragButton(Point p)
    {
        var over = PictureAt(p) is { } hit && hit.Picture.Drawing.Index == _pressed?.Drawing.Index;
        if (over != _isDown)
        {
            _isDown = over;
            InvalidateVisual();
        }
    }

    private void LoseButton()
    {
        if (_pressed is not null)
        {
            (_pressed, _isDown) = (null, false);
            InvalidateVisual();
        }
    }

    private void DropButton()
    {
        var (button, down) = (_pressed, _isDown);
        LoseButton();
        if (down && button is not null)
        {
            ShellHost.Watch(_vm!.PressButtonAsync(button));
        }
    }

    private void DragPicture(Point p, bool size)
    {
        var r = _pictureStart;
        if (size && LineEnds(_vm!.ChosenPicture!, r) is var (begin, end))
        {
            DragLineEnd(p, begin, end);
            return;
        }
        if (!size)
        {
            r.Offset(p.X - _grabbed.X, p.Y - _grabbed.Y);
        }
        else
        {
            // The opposite corner stays where it is, and a picture keeps its shape.
            var still = CornerOf(r, (_corner + 2) % 4);
            var (dx, dy) = (Math.Abs(p.X + (CornerOf(r, _corner).X - _grabbed.X) - still.X), Math.Abs(p.Y + (CornerOf(r, _corner).Y - _grabbed.Y) - still.Y));
            if ((_vm!.ChosenPicture is { Kind: Files.DrawingKind.Picture } or { Drawing.KeepsRatio: true } || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) && r is { Width: > 1, Height: > 1 })
            {
                var by = Math.Max(dx / r.Width, dy / r.Height);
                (dx, dy) = (r.Width * by, r.Height * by);
            }
            (dx, dy) = (Math.Max(8, dx), Math.Max(8, dy));
            r = new Rect(_corner is 0 or 3 ? still.X - dx : still.X, _corner is 0 or 1 ? still.Y - dy : still.Y, dx, dy);
        }
        _pictureTarget = Math.Abs(p.X - _grabbed.X) + Math.Abs(p.Y - _grabbed.Y) < 4 ? null : r;
        RedrawOverlay();
    }

    private void DropPicture(bool size)
    {
        if (_lineTarget is var (begin, end) && _vm!.ChosenPicture is { } line)
        {
            var tie = _tieAt?.Tie;
            _lineTarget = null;
            ForgetTie();
            var corner = Room.RectOf(line.Drawing).TopLeft;
            Point To(Point x) => corner + ((x - _pictureStart.TopLeft) / CellZoom) + new Vector(Slip(false, _grabbed.X, x.X), Slip(true, _grabbed.Y, x.Y)) is var at ? new Point(Math.Max(0, at.X), Math.Max(0, at.Y)) : default;
            if ((begin - end).Length > 4)
            {
                _vm.MoveLineEnd(line, _corner == 2, To(_corner == 2 ? end : begin), tie);
            }
            RedrawOverlay();
            return;
        }
        if (_pictureTarget is not { } to || _vm!.ChosenPicture is not { } chosen)
        {
            return;
        }
        // Counted at normal size: only the difference comes from the screen, so nothing slips by rounding.
        var r = Room.RectOf(chosen.Drawing);
        var zoom = CellZoom;
        // Let go in another part of the window, or on another page, it gets to the cells that are seen there.
        var (slipX, slipY) = size ? (0, 0) : (Slip(false, _grabbed.X, _grabbed.X + to.X - _pictureStart.X), Slip(true, _grabbed.Y, _grabbed.Y + to.Y - _pictureStart.Y));
        r = new Rect(Math.Max(0, r.X + ((to.X - _pictureStart.X) / zoom) + slipX), Math.Max(0, r.Y + ((to.Y - _pictureStart.Y) / zoom) + slipY), size ? to.Width / zoom : r.Width, size ? to.Height / zoom : r.Height);
        _vm.PlacePicture(chosen, r, size);
    }

    /// <summary>Between two places of the window lies more (or less) of the sheet than it seems, when they are in different parts of it or on different pages: how much, at normal size.</summary>
    private double Slip(bool rows, double from, double to)
    {
        var way = rows ? _down : _over;
        int i = way.At(from), j = way.Nearest(to);
        if (i < 0 || j < 0 || way.Runs.FindIndex(r => i >= r.First && i < r.First + r.Count) == way.Runs.FindIndex(r => j >= r.First && j < r.First + r.Count))
        {
            return 0;
        }
        var (a, b) = (way.Strips[i], way.Strips[j]);
        var between = Length(rows, Math.Min(a.Index, b.Index), Math.Max(a.Index, b.Index) - 1) * (a.Index <= b.Index ? 1 : -1);
        return (between + (Math.Clamp(to, b.At, b.End) - b.At) - (from - a.At) - (to - from)) / CellZoom;
    }

    private void ForgetTie() => (_tieAt, _tieSpots) = (null, []);

    /// <summary>A frame around everything a panel means at the moment.</summary>
    private void DrawMarked(DrawingContext dc, Pane p)
    {
        if (_vm!.Marked.Count == 0)
        {
            return;
        }
        var pen = new Pen(Appearance.Brush("MxAccentBrush"), 3) { DashStyle = DashStyles.Dash };
        foreach (var picture in Pictures.Where(x => _vm.Marked.Contains(x.Drawing.Index)))
        {
            dc.DrawRectangle(null, pen, Rect.Inflate(_drawer.PictureRect(picture.Drawing, p), 5, 5));
        }
    }

    private void DrawChosenPicture(DrawingContext dc, Pane p)
    {
        DrawMarked(dc, p);
        if (_vm!.ChosenPicture is not { } chosen)
        {
            return;
        }
        var accent = Appearance.Brush("MxAccentBrush");
        var r = _pictureTarget ?? _drawer.PictureRect(chosen.Drawing, p);
        if ((_lineTarget ?? LineEnds(chosen, r)) is var (begin, end))
        {
            if (_lineTarget is not null || _pictureTarget is not null)
            {
                dc.DrawLine(new Pen(accent, 3), begin, end);
            }
            foreach (var s in _tieSpots)
            {
                dc.DrawEllipse(Appearance.Brush("MxSheetBrush"), new Pen(accent, 2.5), s, 5.5, 5.5);
            }
            if (_tieAt is var (_, there))
            {
                dc.DrawEllipse(null, new Pen(accent, 4), there, 13, 13);
            }
            foreach (var c in chosen.Drawing.CanChange ? new[] { begin, end } : [])
            {
                dc.DrawEllipse(accent, new Pen(Appearance.Brush("MxSheetBrush"), 2), c, HandleSize / 2, HandleSize / 2);
            }
            return;
        }
        dc.DrawRectangle(null, new Pen(accent, 3), r);
        if (!chosen.Drawing.CanChange)
        {
            return;
        }
        var edge = new Pen(Appearance.Brush("MxSheetBrush"), 2);
        for (var i = 0; i < 4; i++)
        {
            var c = CornerOf(r, i);
            dc.DrawRectangle(accent, edge, new Rect(c.X - (HandleSize / 2), c.Y - (HandleSize / 2), HandleSize, HandleSize));
        }
    }

    /// <summary>A key while a drawing is chosen; false when it is not for the drawing.</summary>
    private bool PressOnPicture(Key key, bool ctrl, bool shift, bool alt = false)
    {
        if (_vm!.ChosenPicture is not { } chosen || alt && key is not (Key.Left or Key.Right) && !(key == Key.Down && chosen.Chart is { Levers.Count: > 0 }))
        {
            return false;
        }
        double step = ctrl ? 1 : 10;
        switch (key)
        {
            case Key.Left or Key.Right when alt && chosen.CanTurn: _vm.TurnCommand.Execute(key == Key.Left ? -15.0 : 15.0); return true;
            case Key.Left or Key.Right or Key.Up or Key.Down when !alt:
                _vm.MovePicture(key == Key.Left ? -step : key == Key.Right ? step : 0, key == Key.Up ? -step : key == Key.Down ? step : 0);
                return true;
            case Key.Delete or Key.Back: _vm.DeletePictureCommand.Execute(null); return true;
            case Key.Escape: _vm.ChoosePicture(null); return true;
            case Key.Enter or Key.Space when chosen.IsButton: _vm.PressButtonCommand.Execute(null); return true;
            case Key.Enter or Key.F2 or Key.Space when chosen.Slicer is not null: _vm.SlicerCommand.Execute(null); return true;
            case Key.Down when alt: _vm.OpenLever(chosen, LeverBar.All); return true;
            case Key.Space when chosen.Chart is { Levers.Count: > 0 }: _vm.OpenLever(chosen, LeverBar.All); return true;
            case Key.Enter when chosen.Chart is not null: _vm.EnlargeCommand.Execute(null); return true;
            case Key.F2 when chosen.Chart is not null: _vm.EditChartCommand.Execute(null); return true;
            case Key.Enter or Key.F2 when chosen.IsShape || chosen.IsSmartArt: _vm.ShapeCommand.Execute(null); return true;
            case Key.Enter or Key.F2: _vm.PicturesCommand.Execute(null); return true;
            case Key.Add or Key.OemPlus: _vm.SizePictureCommand.Execute(1); return true;
            case Key.Subtract or Key.OemMinus: _vm.SizePictureCommand.Execute(-1); return true;
            case Key.C or Key.Insert when ctrl: _vm.CopyPicture(chosen, false); return true;
            case Key.X when ctrl: _vm.CopyPicture(chosen, true); return true;
            case Key.F10 when shift: _vm.ShowPictureMenu(this); return true;
            case Key.Apps: _vm.ShowPictureMenu(this); return true;
            case Key.Tab:
                var all = _vm.PicturesOf(Sheet);
                var at = all.ToList().FindIndex(x => x.Drawing.Index == chosen.Drawing.Index);
                _vm.ChoosePicture(all[(at + (shift ? all.Count - 1 : 1)) % all.Count]);
                _vm.RevealPicture();
                return true;
        }
        return false;
    }
}
