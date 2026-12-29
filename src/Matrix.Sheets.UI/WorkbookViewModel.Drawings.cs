// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Input;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Matrix.Sheets.Shapes;
using Matrix.Sheets.UI.Grid;
using Matrix.Sheets.UI.Panels;

namespace Matrix.Sheets.UI;

/// <summary>Lines between shapes, shapes put together, icons, and diagrams made of a list of words.</summary>
public sealed partial class WorkbookViewModel
{
    /// <summary>Lays a line between two shapes, from the chosen one if there is one.</summary>
    public ICommand ConnectCommand { get; private set; } = null!;

    /// <summary>Makes a group of several shapes; which ones is ticked in a panel.</summary>
    public ICommand JoinShapesCommand { get; private set; } = null!;

    /// <summary>Takes the chosen group apart.</summary>
    public ICommand TakeApartCommand { get; private set; } = null!;

    public ICommand IconCommand { get; private set; } = null!;

    /// <summary>Changes the chosen diagram of words, or offers a new one.</summary>
    public ICommand DiagramCommand { get; private set; } = null!;

    public ICommand NewDiagramCommand { get; private set; } = null!;

    /// <summary>Colours, lines and turning of the chosen shape, also when it is a diagram.</summary>
    public ICommand ShapeLookCommand { get; private set; } = null!;

    private void MakeDrawingCommands()
    {
        ConnectCommand = new RelayCommand(() => Open(new ConnectPanel(this)), () => IsWorksheet);
        JoinShapesCommand = new RelayCommand(() => Open(new TogetherShapesPanel(this, ChosenPicture is { } p ? [p] : [])), () => IsWorksheet);
        TakeApartCommand = new RelayCommand(TakeApart, () => ChosenShape is { Shape.Part.Children: not null });
        IconCommand = new RelayCommand(() => Open(new IconPanel(this)), () => IsWorksheet);
        DiagramCommand = new RelayCommand(() => Open(new DiagramPanel(this)), () => IsWorksheet);
        NewDiagramCommand = new RelayCommand(() =>
        {
            ChoosePicture(null);
            Open(new DiagramPanel(this));
        }, () => IsWorksheet);
        ShapeLookCommand = new RelayCommand(() => Open(new ShapePanel(this)), () => IsWorksheet);
    }

    // ---- Several at once ----

    /// <summary>What a panel means besides the chosen one: a frame is drawn around each.</summary>
    public IReadOnlyList<int> Marked { get; private set; } = [];

    internal void Mark(IReadOnlyList<int> drawings)
    {
        if (!drawings.SequenceEqual(Marked))
        {
            Marked = drawings;
            _view?.Grid.RedrawOverlay();
        }
    }

    /// <summary>One more shape is pressed with Ctrl or Shift: it is ticked beside the one that is chosen.</summary>
    internal void PickAlso(PictureInfo picture)
    {
        if (Panel is TogetherShapesPanel panel)
        {
            panel.Toggle(picture);
            return;
        }
        Open(new TogetherShapesPanel(this, ChosenPicture is { } first && first.Drawing.Index != picture.Drawing.Index ? [first, picture] : [picture]));
    }

    internal bool GroupShapes(IReadOnlyList<Drawing> drawings)
    {
        var index = -1;
        if (!Do(() => index = Editor.GroupShapes(Sheet, drawings)))
        {
            return false;
        }
        ChoosePicture(PicturesOf(_sheet).FirstOrDefault(p => p.Drawing.Index == index));
        Shell.ShowToast(Loc.Get("Joined_Done"));
        return true;
    }

    private void TakeApart()
    {
        if (ChosenShape is not { } group || !FinishTyping())
        {
            return;
        }
        var count = 0;
        ChoosePicture(null);
        if (Do(() => count = Editor.UngroupShape(Sheet, group.Drawing).Count))
        {
            Shell.ShowToast(Loc.F("Joined_Apart", count));
            return;
        }
        ChoosePicture(PicturesOf(_sheet).FirstOrDefault(p => p.Drawing.Index == group.Drawing.Index && p.Name == group.Name));
    }

    // ---- Lines ----

    /// <summary>What lines can be tied to, with the words that say which one is meant.</summary>
    internal IReadOnlyList<(TieTarget Target, string Text)> TieTargets() =>
        FindOut(() => Editor.TieTargets(Sheet)) is { } all ? [.. Distinct(all.Select(t => (t, WordsOf(t))).ToList())] : [];

    private string WordsOf(TieTarget t)
    {
        var picture = PicturesOf(_sheet).FirstOrDefault(p => p.Drawing.Index == t.Drawing.Index);
        // In a group each shape has words of its own.
        var words = picture?.Shape is { } shape && shape.Part.Children is not null ? shape.WordsOf(t.Id) : picture?.Label;
        var text = words is { Length: > 0 } ? words : t.Shape.Part.Name;
        return text.Length > 50 ? text[..50] + "…" : text;
    }

    /// <summary>Two that say the same get a number, or nobody could tell them apart.</summary>
    private static IEnumerable<(TieTarget Target, string Text)> Distinct(List<(TieTarget Target, string Text)> all)
    {
        var count = all.GroupBy(x => x.Text).ToDictionary(g => g.Key, g => g.Count());
        var seen = new Dictionary<string, int>();
        foreach (var (target, text) in all)
        {
            seen[text] = seen.GetValueOrDefault(text) + 1;
            yield return (target, count[text] > 1 ? $"{text} ({seen[text]})" : text);
        }
    }

    internal bool Connect(string kind, ShapeDress look, int from, int to)
    {
        var index = -1;
        return Do(() => index = Editor.ConnectShapes(Sheet, kind, LineEnd.On(from), LineEnd.On(to), look));
    }

    /// <summary>One end of a line was let go: at a place of a shape, or anywhere.</summary>
    /// <param name="line">The line.</param>
    /// <param name="isEnd">It is its end, not its beginning.</param>
    /// <param name="at">Where, at normal size.</param>
    /// <param name="tie">The place of a shape it was let go at.</param>
    internal void MoveLineEnd(PictureInfo line, bool isEnd, Point at, ShapeTie? tie)
    {
        var (begin, end) = EndsOf(line);
        var now = tie is { } t ? LineEnd.On(t.Shape, t.Site) : LineEnd.Loose(at.X * 9525, at.Y * 9525);
        TieLine(line, isEnd ? begin : now, isEnd ? now : end);
    }

    /// <summary>What the ends of a line are tied to, or where they are.</summary>
    internal (LineEnd Begin, LineEnd End) EndsOf(PictureInfo line) => FindOut(() => Editor.EndsOf(Sheet, line.Drawing));

    /// <summary>Where the ends of a line are, whatever they are tied to.</summary>
    internal (LineEnd Begin, LineEnd End) SpotsOf(PictureInfo line) => FindOut(() => Editor.SpotsOf(Sheet, line.Drawing));

    internal bool TieLine(PictureInfo line, LineEnd begin, LineEnd end)
    {
        if (!Do(() => Editor.TieLine(Sheet, line.Drawing, begin, end)))
        {
            return false;
        }
        _view?.Grid.RedrawOverlay();
        return true;
    }

    // ---- Icons and diagrams ----

    internal bool AddIcon(string icon, string words)
    {
        var room = SheetView.Grid.Room;
        var corner = FreeCorner(room);
        var index = -1;
        if (!Do(() => index = Editor.AddIcon(Sheet, icon, room.PlaceOf(new Rect(corner, new Size(96, 96))), words)))
        {
            return false;
        }
        ChoosePicture(PicturesOf(_sheet).FirstOrDefault(p => p.Drawing.Index == index));
        ShowWhole();
        return true;
    }

    /// <summary>Beside the active cell, and not exactly over something that lies there already.</summary>
    private Point FreeCorner(DrawingRoom room)
    {
        var corner = room.At(Place.Area.Row1, Place.Area.Col1) + new Vector(6, 6);
        while (PicturesOf(_sheet).Any(p => (room.RectOf(p.Drawing).TopLeft - corner).Length < 4))
        {
            corner += new Vector(20, 20);
        }
        return corner;
    }

    internal bool AddDiagram(DiagramForm form, string list)
    {
        var room = SheetView.Grid.Room;
        var place = room.PlaceOf(new Rect(FreeCorner(room), new Size(620, 340)));
        var index = -1;
        if (!Do(() => index = Editor.AddDiagram(Sheet, form, list, place)))
        {
            return false;
        }
        ChoosePicture(PicturesOf(_sheet).FirstOrDefault(p => p.Drawing.Index == index));
        ShowWhole();
        return true;
    }
}
