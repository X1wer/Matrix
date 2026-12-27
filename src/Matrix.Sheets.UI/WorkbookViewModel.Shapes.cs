// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Matrix.Sheets.Shapes;
using Matrix.Sheets.UI.Grid;
using Matrix.Sheets.UI.Panels;

namespace Matrix.Sheets.UI;

/// <summary>Shapes, lines, arrows and boxes with words.</summary>
public sealed partial class WorkbookViewModel
{
    /// <summary>Changes the chosen shape, or offers new ones.</summary>
    public ICommand ShapeCommand { get; private set; } = null!;

    public ICommand NewShapeCommand { get; private set; } = null!;

    /// <summary>Lays the chosen thing over or under the others.</summary>
    public ICommand OrderCommand { get; private set; } = null!;

    /// <summary>Turns the chosen shape by so many degrees.</summary>
    public ICommand TurnCommand { get; private set; } = null!;

    /// <summary>"x" changes left and right over, "y" above and below.</summary>
    public ICommand FlipCommand { get; private set; } = null!;

    public ICommand OpenShapeLinkCommand { get; private set; } = null!;

    /// <summary>The chosen drawing, when it is a shape that can be changed.</summary>
    public PictureInfo? ChosenShape => ChosenPicture is { IsShape: true } p ? p : null;

    private void MakeShapeCommands()
    {
        ShapeCommand = new RelayCommand(() => Open(new ShapePanel(this)), () => IsWorksheet);
        NewShapeCommand = new RelayCommand(() =>
        {
            ChoosePicture(null);
            Open(new ShapePanel(this));
        }, () => IsWorksheet);
        OrderCommand = new RelayCommand(way => Order(Enum.Parse<LayerMove>((string)way!)), _ => ChosenPicture is not null);
        TurnCommand = new RelayCommand(by => TurnShape(((ChosenPicture!.Turn + (double)by!) % 360 + 360) % 360), _ => ChosenPicture is { CanTurn: true });
        FlipCommand = new RelayCommand(way => FlipShape((string)way! == "x"), _ => ChosenPicture is { CanTurn: true });
        OpenShapeLinkCommand = new AsyncCommand(FollowShapeLinkAsync, () => ChosenPicture?.Drawing.Link is not null);
    }

    /// <summary>The size a new shape gets, at normal zoom.</summary>
    internal static Size SizeOfNew(string kind) => kind switch
    {
        ShapeKinds.TextBox => new Size(240, 84),
        "straightConnector1" or "line" => new Size(190, 0),
        "bentConnector3" or "curvedConnector3" => new Size(170, 80),
        "rightArrow" or "leftArrow" or "leftRightArrow" or "homePlate" or "chevron" or "stripedRightArrow" or "notchedRightArrow" => new Size(170, 90),
        "upArrow" or "downArrow" or "upDownArrow" => new Size(90, 150),
        "ellipse" or "star5" or "star8" or "heart" or "smileyFace" or "sun" or "moon" or "noSmoking" or "donut" or "mathPlus" or "mathMultiply" or "octagon" => new Size(120, 120),
        "leftBrace" or "rightBrace" => new Size(36, 130),
        _ => new Size(180, 100),
    };

    /// <summary>Lays a new shape at the active cell and chooses it.</summary>
    internal bool AddShape(string kind, string text, ShapeDress look)
    {
        var room = SheetView.Grid.Room;
        var corner = room.At(Place.Area.Row1, Place.Area.Col1) + new Vector(6, 6);
        var size = SizeOfNew(kind);
        // Not exactly over one that lies there already: nobody would see that there are two.
        while (PicturesOf(_sheet).Any(p => (room.RectOf(p.Drawing).TopLeft - corner).Length < 4))
        {
            corner += new Vector(20, 20);
        }
        var index = -1;
        if (!Do(() => index = Editor.AddShape(Sheet, kind, room.PlaceOf(new Rect(corner, size)), text, look)))
        {
            return false;
        }
        ChoosePicture(PicturesOf(_sheet).FirstOrDefault(p => p.Drawing.Index == index));
        if (text.Length > 0)
        {
            FitShape();
        }
        ShowWhole();
        return true;
    }

    /// <summary>Makes the chosen shape higher when its words do not fit; the step that has just been done takes it along.</summary>
    internal void FitShape()
    {
        if (ChosenShape is not { Shape: { } shape } p || p.Turn != 0 || shape.Part is not { Children: null, Text: { Turn: 0, Stacked: false, Columns: 1 } text })
        {
            return;
        }
        var room = SheetView.Grid.Room;
        var r = room.RectOf(p.Drawing);
        double height = r.Height, by = TextMaker.Point;
        for (var i = 0; i < 12; i++)
        {
            if (shape.Part.FormIn(r.Width, Math.Max(1, height)) is not { } form)
            {
                return;
            }
            var inside = new Size(Math.Max(1, form.TextRight - form.TextLeft - ((text.Left + text.Right) * by)), Math.Max(1, form.TextBottom - form.TextTop - ((text.Top + text.Bottom) * by)));
            // Paper has its rows a little closer together: with this much to spare the last line is seen there, too.
            var needed = SheetView.Grid.Painter.Shapes.Lay(text, shape.CellText(shape.Part), inside, 1, Colors.White).Height * 1.05;
            if (needed <= inside.Height + 0.5)
            {
                break;
            }
            height += (needed - inside.Height) * Math.Clamp(height / Math.Max(1, form.TextBottom - form.TextTop), 1, 3);
        }
        height = Math.Min(height, 4000);
        if (height > r.Height + 0.5)
        {
            var to = room.PlaceOf(r with { Height = height });
            try
            {
                Book.History.Extend(() => Editor.PlaceDrawing(Sheet, p.Drawing, to, true));
            }
            catch (EditRefusedException)
            {
                // Then it stays as high as it is.
            }
        }
    }

    internal bool DressShape(ShapeDress look) => ChosenShape is { } p && Do(() => Editor.DressShape(Sheet, p.Drawing, look));

    /// <summary>Turned around its middle: the box that is seen changes over when it lies across.</summary>
    internal void TurnShape(double turn) => Turn(turn, null, null);

    private void FlipShape(bool sideways)
    {
        if (ChosenPicture is { } p)
        {
            var (x, y) = p.Flips;
            // Seen in a mirror, what was turned to the right is turned to the left.
            Turn((360 - p.Turn) % 360, sideways ? !x : x, sideways ? y : !y);
        }
    }

    private void Turn(double turn, bool? flipX, bool? flipY)
    {
        if (ChosenPicture is not { CanTurn: true } p)
        {
            return;
        }
        turn = Math.Round(turn, 3) % 360;
        var room = SheetView.Grid.Room;
        var r = room.RectOf(p.Drawing);
        if (ShapePart.LiesAcross(p.Turn) != ShapePart.LiesAcross(turn))
        {
            var middle = new Point(r.X + (r.Width / 2), r.Y + (r.Height / 2));
            r = new Rect(Math.Max(0, middle.X - (r.Height / 2)), Math.Max(0, middle.Y - (r.Width / 2)), r.Height, r.Width);
        }
        if (Do(() => Editor.TurnDrawing(Sheet, p.Drawing, turn, flipX ?? p.Flips.X, flipY ?? p.Flips.Y, room.PlaceOf(r))))
        {
            _view?.Grid.RedrawOverlay();
        }
    }

    /// <summary>One end of a line is somewhere else now.</summary>
    internal void MoveLineEnd(PictureInfo line, Point begin, Point end)
    {
        var place = SheetView.Grid.Room.PlaceOf(new Rect(begin, end));
        if (Do(() => Editor.TurnDrawing(Sheet, line.Drawing, 0, end.X < begin.X, end.Y < begin.Y, place)))
        {
            _view?.Grid.RedrawOverlay();
        }
    }

    private void Order(LayerMove way)
    {
        if (ChosenPicture is not { } p)
        {
            return;
        }
        var index = p.Drawing.Index;
        if (Do(() => index = Editor.OrderDrawing(Sheet, p.Drawing, way)))
        {
            // Its number among the others is another one now, but it is the same thing.
            ChoosePicture(PicturesOf(_sheet).FirstOrDefault(x => x.Drawing.Index == index));
            _view?.Grid.InvalidateVisual();
        }
    }

    /// <summary>Letters typed while a shape is chosen are meant for the shape. False when it has no words.</summary>
    internal bool TypeOnShape(string letters)
    {
        if (ChosenShape is not { HasWords: true, IsButton: false })
        {
            return false;
        }
        if (Panel is not ShapePanel)
        {
            Open(new ShapePanel(this));
        }
        if (Panel is ShapePanel panel)
        {
            panel.Type(letters);
        }
        return true;
    }

    /// <summary>A link of a shape leads somewhere only after the whole address has been shown and agreed to, like that of a cell.</summary>
    private async Task FollowShapeLinkAsync()
    {
        if (!FinishTyping() || ChosenPicture?.Drawing.Link is not { } link || Shell.HasDialog)
        {
            return;
        }
        if (link.StartsWith('#'))
        {
            if (Editor.FindPlace(link[1..], _sheet) is { } there)
            {
                GoTo(there.Sheet, there.Area);
            }
            else
            {
                Shell.ShowToast(Loc.F("Link_NoPlace", LinkTarget.Readable(link[1..], 80)));
            }
            return;
        }
        await FollowAsync(link);
    }

    // ---- Copying ----

    /// <summary>The shape copied last, whichever window it was copied in, and the number the clipboard had then.</summary>
    private static (ShapeClip Clip, uint Number)? _sharedShape;

    /// <summary>What is on the clipboard is a shape of this program, and can be pasted as one.</summary>
    public bool CanPasteShape => _sharedShape is { } c && c.Number == Shell.Host.Clipboard.Number && (!c.Clip.IsCut || c.Clip.Sheet.Book == Book);

    private void CopyShape(PictureInfo shape, bool cut) => Do(() =>
    {
        var clip = Editor.CopyShape(_sheet, shape.Drawing, cut);
        if (!Shell.Host.Clipboard.SetPicture(ShapeImage.Png(shape.Shape!, SizeOf(shape))))
        {
            Shell.ShowToast(Loc.Get("Copy_Held"));
            return;
        }
        ForgetCopy();
        _sharedShape = (clip, Shell.Host.Clipboard.Number);
        RememberShared(shape.Drawing);
        Shell.ShowToast(Loc.Get(cut ? "Shape_Cut" : "Shape_Copied"));
    }, here: true);

    /// <summary>Lays the copied shape at the active cell, or a little beside the one that is chosen, and chooses it.</summary>
    private bool PasteShape()
    {
        if (!CanPasteShape)
        {
            return false;
        }
        var clip = _sharedShape!.Value.Clip;
        if (clip.Sheet.Book != Book && clip.Sheet.Book.IsHeld)
        {
            // How large it is there cannot be asked now.
            Shell.ShowToast(Loc.Get("Paste_SourceBusy"));
            return true;
        }
        var room = SheetView.Grid.Room;
        var size = SheetView.Grid.RoomOf(clip.Sheet).RectOf(clip.Drawing).Size;
        // Copied and pasted at once, the copy would lie exactly over the original.
        var corner = ChosenPicture is { } chosen ? room.RectOf(chosen.Drawing).TopLeft + new Vector(24, 24) : room.At(Place.Active.Row, Place.Active.Col) + new Vector(6, 6);
        var index = Editor.PasteShape(clip, Sheet, room.PlaceOf(new Rect(corner, size)));
        if (clip.IsCut)
        {
            _sharedShape = null;
        }
        ChoosePicture(PicturesOf(_sheet).FirstOrDefault(p => p.Drawing.Index == index));
        ShowWhole();
        Shell.ShowToast(Loc.Get(clip.IsCut ? "Shape_Moved" : "Shape_Pasted"));
        return true;
    }
}
