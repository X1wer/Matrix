// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Shapes;

namespace Matrix.Sheets.Macros;

/// <summary>A new shape, line or box with words on the sheet.</summary>
/// <param name="Kind">What files call it, or "textBox".</param>
/// <param name="Text">What stands on it.</param>
/// <param name="Look">How it differs from a usual one.</param>
/// <param name="Made">The name it got.</param>
public sealed record ShapeStep(string Kind, string Text, ShapeDress Look, DrawingPlace Place, bool FlipX, bool FlipY, string Made) : MacroStep
{
    internal override bool NeedsPlace => false;

    internal override void Play(Player p)
    {
        var sheet = p.Sheet(this);
        var index = p.Editor.AddShape(sheet, Kind, p.PlaceNow(this, Place, true), Text, Look, FlipX, FlipY);
        p.MadeObject(sheet, Made, Drawing.Of(sheet).FirstOrDefault(d => d.Index == index)?.Name);
    }

    internal override bool IsSound() => base.IsSound() && ShapeKinds.CanMake(Kind) && Text.Length <= MaxText && Look.IsSound && ObjectStep.IsSound(Place) && Made.Length <= 255;
}

public sealed record DressShapeStep(string Name, ShapeDress Look) : ObjectStep(Name)
{
    internal override void Play(Player p) => p.Editor.DressShape(p.Sheet(this), p.Object(this), Look);

    internal override bool IsSound() => base.IsSound() && Look.IsSound;
}

public sealed record ShapeTextStep(string Name, string Text) : ObjectStep(Name)
{
    internal override void Play(Player p) => p.Editor.SetShapeText(p.Sheet(this), p.Object(this), Text);

    internal override bool IsSound() => base.IsSound() && Text.Length <= MaxText;
}

public sealed record ShapeKindStep(string Name, string Kind) : ObjectStep(Name)
{
    internal override void Play(Player p) => p.Editor.SetShapeKind(p.Sheet(this), p.Object(this), Kind);

    internal override bool IsSound() => base.IsSound() && ShapeGeometry.Knows(Kind);
}

/// <summary>Turned, or seen in a mirror.</summary>
public sealed record TurnObjectStep(string Name, double Turn, bool FlipX, bool FlipY, DrawingPlace Place) : ObjectStep(Name)
{
    internal override void Play(Player p) => p.Editor.TurnDrawing(p.Sheet(this), p.Object(this), Turn, FlipX, FlipY, p.PlaceNow(this, Place, true));

    internal override bool IsSound() => base.IsSound() && Turn is >= 0 and < 360 && IsSound(Place);
}

/// <summary>Something is laid over or under the others.</summary>
public sealed record OrderObjectStep(string Name, LayerMove Way) : ObjectStep(Name)
{
    internal override void Play(Player p) => p.Editor.OrderDrawing(p.Sheet(this), p.Object(this), Way);

    internal override bool IsSound() => base.IsSound() && Enum.IsDefined(Way);
}

/// <summary>A copied shape laid on a sheet, or one that was cut and moves there.</summary>
public sealed record PasteShapeStep(string Name, string From, bool Cut, DrawingPlace Place, string Made) : ObjectStep(Name)
{
    internal override void Play(Player p)
    {
        var (source, sheet) = (p.Object(From, Name), p.Sheet(this));
        var index = p.Editor.PasteShape(p.Editor.CopyShape(source.Sheet, source.Drawing, Cut), sheet, p.PlaceNow(this, Place, true));
        p.MadeObject(sheet, Made, Drawing.Of(sheet).FirstOrDefault(d => d.Index == index)?.Name);
    }

    internal override bool IsSound() => base.IsSound() && From.Length is > 0 and <= 31 && Made.Length <= 255 && IsSound(Place);
}
