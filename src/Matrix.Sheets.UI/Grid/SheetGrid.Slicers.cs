// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Input;
using Matrix.Sheets.Slicers;

namespace Matrix.Sheets.UI.Grid;

/// <summary>Slicers and timelines under the mouse: their items are pressed where they lie.</summary>
public sealed partial class SheetGrid
{
    /// <summary>The items that are being pressed: of which slicer, and where that lies. It may be seen on two pages, or in both parts of the window.</summary>
    private (PictureInfo Picture, Rect Place, int From, bool Add, bool Extend)? _slice;

    /// <summary>What a slicer looks like on the sheet at the moment, and where; null when it cannot be seen.</summary>
    internal (SlicerPicture Picture, Rect Place)? SlicerOf(PictureInfo info) => RectOf(info) is { } r ? SlicerIn(info, r) : null;

    private (SlicerPicture Picture, Rect Place)? SlicerIn(PictureInfo info, Rect r) => info.Slicer is { } s && r is { Width: > 1, Height: > 1 } && _drawer.OnPixels(r) is var place
        ? (s.Info.PictureFor(new Size(place.Width / CellZoom, place.Height / CellZoom)), place) : null;

    /// <summary>A place of a slicer on this element; null when it cannot be seen.</summary>
    internal Rect? RectOf(PictureInfo info, SliceBox box) => SlicerOf(info) is var (_, r) ? RectIn(r, box) : null;

    private Rect RectIn(Rect slicer, SliceBox box) => new(slicer.X + (box.X * CellZoom), slicer.Y + (box.Y * CellZoom), box.Width * CellZoom, box.Height * CellZoom);

    /// <summary>What can be pressed in a slicer at a point.</summary>
    private (PictureInfo Info, SliceBox Box, SlicerPicture Picture, Rect Place)? SliceAt(Point p) =>
        PictureAt(p) is { Picture: { Slicer: not null } info, Rect: var at } && SlicerIn(info, at) is var (picture, r) && picture.HitAt((p.X - r.X) / CellZoom, (p.Y - r.Y) / CellZoom) is { } box ? (info, box, picture, r) : null;

    /// <summary>A press in a slicer; false when it is not on something that can be pressed, so the window itself is meant.</summary>
    private bool PressSlicer(Point p, int clicks, ModifierKeys keys)
    {
        if (SliceAt(p) is not var (info, box, picture, place))
        {
            return false;
        }
        var state = info.Slicer!.State;
        switch (box.Part)
        {
            case SlicePart.Item when clicks > 1:
                // Many press twice where once is enough: that is still one wish.
                break;
            case SlicePart.Item:
                _slice = (info, place, box.Index, state.Several || keys.HasFlag(ModifierKeys.Control), keys.HasFlag(ModifierKeys.Shift));
                state.Drawn = (box.Index, box.Index);
                _drag = new DragState(Drag.Slice);
                break;
            case SlicePart.Back or SlicePart.On:
                Turn(info.Slicer, picture, box.Part == SlicePart.Back ? -1 : 1, picture.Seen);
                break;
            case SlicePart.Several:
                state.Several = !state.Several;
                break;
            case SlicePart.Clear:
                _vm!.ClearSlicer(info.Slicer);
                break;
            case SlicePart.Level:
                _vm!.ShowLevelMenu(this, info, RectIn(place, box));
                break;
        }
        InvalidateVisual();
        return true;
    }

    /// <summary>The same without a mouse, wherever the slicer lies: a part of it may be scrolled away.</summary>
    internal void PressSlice(PictureInfo info, SliceBox box)
    {
        var state = info.Slicer!.State;
        switch (box.Part)
        {
            case SlicePart.Item:
                _vm!.PressSlice(info.Slicer, box.Index, box.Index, state.Several, false);
                break;
            case SlicePart.Back or SlicePart.On when SlicerOf(info) is var (picture, _):
                Turn(info.Slicer, picture, box.Part == SlicePart.Back ? -1 : 1, picture.Seen);
                break;
            case SlicePart.Several:
                state.Several = !state.Several;
                break;
            case SlicePart.Clear:
                _vm!.ClearSlicer(info.Slicer);
                break;
            case SlicePart.Level:
                _vm!.ShowLevelMenu(this, info, RectOf(info, box) is { } at && at.IntersectsWith(new Rect(RenderSize)) ? at : new Rect(8, 8, 1, 1));
                break;
        }
        InvalidateVisual();
    }

    private void Turn(SlicerView slicer, SlicerPicture picture, int way, int by)
    {
        slicer.State.First = Math.Clamp(picture.First + (way * by), 0, Math.Max(0, picture.Count - picture.Seen));
        InvalidateVisual();
    }

    /// <summary>The wheel over a slicer that has more than it shows; false when the sheet is to be scrolled.</summary>
    internal bool TurnSlicer(Point p, int steps)
    {
        if (PictureAt(p) is not { Picture: { Slicer: { } slicer } info } || SlicerOf(info) is not var (picture, _) || !picture.Scrolls)
        {
            return false;
        }
        Turn(slicer, picture, Math.Sign(steps), Math.Max(1, Math.Abs(steps)) * picture.Columns * (slicer.Slicer.IsTimeline ? 2 : 1));
        return true;
    }

    private void DragSlice(Point p)
    {
        if (_slice is { Place: var r } s && SlicerOf(s.Picture) is var (picture, _) && picture.Nearest((p.X - r.X) / CellZoom, (p.Y - r.Y) / CellZoom) is >= 0 and var at && s.Picture.Slicer!.State.Drawn is var (from, to) && at != to)
        {
            s.Picture.Slicer.State.Drawn = (from, at);
            InvalidateVisual();
        }
    }

    private void LoseSlice()
    {
        if (_slice is { } s)
        {
            s.Picture.Slicer!.State.Drawn = null;
            _slice = null;
            InvalidateVisual();
        }
    }

    private void DropSlice()
    {
        if (_slice is not { } s || s.Picture.Slicer!.State.Drawn is not var (from, to))
        {
            return;
        }
        LoseSlice();
        _vm!.PressSlice(s.Picture.Slicer, from, to, s.Add, s.Extend);
    }
}
