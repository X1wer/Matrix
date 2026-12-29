// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Matrix.Sheets.Shapes;

namespace Matrix.Sheets.Macros;

/// <summary>One end of a line, as a recording knows it.</summary>
/// <param name="Shape">The name of the shape it is tied to; empty when it is loose.</param>
/// <param name="Site">Which place of the shape; -1 for the one that suits best.</param>
/// <param name="At">Where a loose end is: a place without a size.</param>
/// <param name="In">The name of the group the shape is in; empty when it lies on the sheet itself.</param>
public sealed record EndNote(string Shape, int Site, DrawingPlace? At, string In = "")
{
    internal bool IsSound => Shape is { Length: <= 255 } && In is { Length: <= 255 } && Site is >= -1 and < 1000 && (Shape.Length > 0 || At is not null && ObjectStep.IsSound(At));

    internal LineEnd Now(Player p, MacroStep step)
    {
        var sheet = p.Sheet(step);
        if (Shape.Length > 0)
        {
            var drawing = p.Find(sheet, In.Length > 0 ? In : Shape) ?? throw new EditRefusedException("refused.macroObject", In.Length > 0 ? In : Shape);
            return LineEnd.On(In.Length > 0 ? p.Editor.ShapeIn(sheet, drawing, Shape) : drawing.Id, Site);
        }
        var place = p.PlaceNow(step, At!, false);
        var (x, y) = (p.Layout ?? PlainLayout.Only).CornerOf(sheet, place.From.Row, place.From.Col);
        return LineEnd.Loose(x + place.FromOffset.X, y + place.FromOffset.Y);
    }
}

/// <summary>A new line between two shapes.</summary>
/// <param name="Made">The name it got.</param>
public sealed record ConnectStep(string Kind, ShapeDress Look, EndNote Begin, EndNote End, string Made) : MacroStep
{
    internal override bool NeedsPlace => false;

    internal override void Play(Player p)
    {
        var sheet = p.Sheet(this);
        var index = p.Editor.ConnectShapes(sheet, Kind, Begin.Now(p, this), End.Now(p, this), Look);
        p.MadeObject(sheet, Made, Drawing.Of(sheet).FirstOrDefault(d => d.Index == index)?.Name);
    }

    internal override bool IsSound() => base.IsSound() && ShapeKinds.IsLine(Kind) && ShapeKinds.CanMake(Kind) && Look.IsSound && Begin.IsSound && End.IsSound && Made.Length <= 255;
}

/// <summary>The ends of a line are tied to something else, or let go.</summary>
public sealed record TieStep(string Name, EndNote Begin, EndNote End) : ObjectStep(Name)
{
    internal override void Play(Player p) => p.Editor.TieLine(p.Sheet(this), p.Object(this), Begin.Now(p, this), End.Now(p, this));

    internal override bool IsSound() => base.IsSound() && Begin.IsSound && End.IsSound;
}

/// <summary>Several things on the sheet become one.</summary>
/// <param name="Names">What they are called.</param>
/// <param name="Made">The name the group got.</param>
public sealed record GroupShapesStep(IReadOnlyList<string> Names, string Made) : MacroStep
{
    internal override bool NeedsPlace => false;

    internal override void Play(Player p)
    {
        var sheet = p.Sheet(this);
        var index = p.Editor.GroupShapes(sheet, p.Objects(On, Names));
        p.MadeObject(sheet, Made, Drawing.Of(sheet).FirstOrDefault(d => d.Index == index)?.Name);
    }

    internal override bool IsSound() => base.IsSound() && Names.Count is >= 2 and <= 2000 && Names.All(n => n is { Length: > 0 and <= 255 }) && Made.Length <= 255;
}

/// <summary>A group is taken apart.</summary>
/// <param name="Made">What its parts are called then, in their order.</param>
public sealed record UngroupShapeStep(string Name, IReadOnlyList<string>? Made = null) : ObjectStep(Name)
{
    internal override void Play(Player p)
    {
        var sheet = p.Sheet(this);
        var parts = p.Editor.UngroupShape(sheet, p.Object(this));
        var all = Drawing.All(sheet).ToDictionary(d => d.Index, d => d.Name);
        foreach (var (name, index) in (Made ?? []).Zip(parts))
        {
            p.MadeObject(sheet, name, all.GetValueOrDefault(index));
        }
    }

    internal override bool IsSound() => base.IsSound() && Made is null or { Count: <= 2000 } && (Made ?? []).All(n => n is { Length: <= 255 });
}

/// <summary>One of the program's own icons on the sheet.</summary>
/// <param name="Icon">Its name in the table of icons.</param>
/// <param name="Words">What it shows, for those who cannot see it.</param>
/// <param name="Made">The name it got.</param>
public sealed record IconStep(string Icon, string Words, ShapeDress Look, DrawingPlace Place, string Made) : MacroStep
{
    internal override bool NeedsPlace => false;

    internal override void Play(Player p)
    {
        var sheet = p.Sheet(this);
        var index = p.Editor.AddIcon(sheet, Icon, p.PlaceNow(this, Place, true), Words, Look);
        p.MadeObject(sheet, Made, Drawing.Of(sheet).FirstOrDefault(d => d.Index == index)?.Name);
    }

    internal override bool IsSound() => base.IsSound() && ShapeIcons.Knows(Icon) && Words.Length <= 1000 && Look.IsSound && ObjectStep.IsSound(Place) && Made.Length <= 255;
}

/// <summary>A diagram made of a list.</summary>
/// <param name="List">The list as it was typed.</param>
/// <param name="Made">The name it got.</param>
public sealed record DiagramStep(DiagramForm Form, string List, DrawingPlace Place, string Made) : MacroStep
{
    internal override bool NeedsPlace => false;

    internal override void Play(Player p)
    {
        var sheet = p.Sheet(this);
        var index = p.Editor.AddDiagram(sheet, Form, List, p.PlaceNow(this, Place, true));
        p.MadeObject(sheet, Made, Drawing.Of(sheet).FirstOrDefault(d => d.Index == index)?.Name);
    }

    internal override bool IsSound() => base.IsSound() && Form.IsSound && List.Length <= MaxText && ObjectStep.IsSound(Place) && Made.Length <= 255;
}

/// <param name="Form">Null when it stays.</param>
/// <param name="List">Null when it stays.</param>
public sealed record ChangeDiagramStep(string Name, DiagramForm? Form, string? List) : ObjectStep(Name)
{
    internal override void Play(Player p) => p.Editor.ChangeDiagram(p.Sheet(this), p.Object(this), Form, List);

    internal override bool IsSound() => base.IsSound() && Form is null or { IsSound: true } && List is null or { Length: <= MaxText };
}
