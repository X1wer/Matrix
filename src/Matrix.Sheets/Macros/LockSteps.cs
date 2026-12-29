// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Macros;

/// <summary>
/// The protection of a sheet put on, without a password. With one it is not recorded: a password belongs into no file, and a sheet protected without it would only look
/// as if it were the same.
/// </summary>
/// <param name="May">What it lets through, one by one.</param>
public sealed record ProtectStep(IReadOnlyList<Permissions> May) : MacroStep
{
    internal override bool NeedsPlace => false;

    internal override void Play(Player p) => p.Editor.Protect(p.Sheet(this), May.Aggregate(Permissions.None, (all, one) => all | one));

    internal override bool IsSound() => base.IsSound() && May.Count <= 20 && May.All(m => Enum.IsDefined(m));
}

/// <summary>Taken off again; one that has got a password since stays.</summary>
public sealed record UnprotectStep : MacroStep
{
    internal override bool NeedsPlace => false;

    internal override void Play(Player p) => p.Editor.Unprotect(p.Sheet(this));
}

/// <summary>The same for the sheets of the workbook: which there are, their names and their order.</summary>
public sealed record ProtectBookStep(bool Set) : MacroStep
{
    internal override bool NeedsPlace => false;

    internal override void Play(Player p)
    {
        if (Set)
        {
            p.Editor.ProtectBook();
        }
        else
        {
            p.Editor.UnprotectBook();
        }
    }
}

/// <summary>Some letters of one text get a look of their own; counted from 0.</summary>
public sealed record LettersStep(int Start, int Length, StyleChange Change) : MacroStep
{
    internal override void Play(Player p)
    {
        var (sheet, area) = p.Place(this);
        p.Editor.SetLetters(sheet, area.Row1, area.Col1, Start, Length, Change);
    }

    internal override bool IsSound() => base.IsSound() && Start is >= 0 and <= MaxText && Length is >= 0 and <= MaxText && FormatStep.IsSound(Change) && (Change.Raise is not { } raise || Enum.IsDefined(raise));
}

/// <summary>A named style: one of Excel's by its number, since each language has a name of its own for it, or one of the user's by its name.</summary>
public sealed record NamedStyleStep(string Name, int? BuiltIn) : MacroStep
{
    internal override void Play(Player p)
    {
        var (sheet, areas) = p.Places(this);
        p.Editor.ApplyStyle(sheet, areas, p.Editor.StyleNamed(Name, BuiltIn));
    }

    internal override bool IsSound() => base.IsSound() && Name.Length <= 255 && (BuiltIn is { } b ? BuiltInCellStyles.Find(b) is not null : Name.Length > 0);
}

/// <summary>A style of one's own made of the look of a cell.</summary>
public sealed record NewStyleStep(string Name) : MacroStep
{
    public bool? Replace { get; init; }

    internal override void Play(Player p)
    {
        var (sheet, area) = p.Place(this);
        // Played a second time it is there already: then it is made anew.
        p.Editor.KeepStyle(Name, sheet, area.Row1, area.Col1, Replace == true || p.Editor.CellStyles.Any(s => s.IsOwn && string.Equals(s.Name, Name, StringComparison.OrdinalIgnoreCase)));
    }

    internal override bool IsSound() => base.IsSound() && Name.Length is > 0 and <= 255;
}

public sealed record DeleteStyleStep(string Name) : MacroStep
{
    internal override bool NeedsPlace => false;

    internal override void Play(Player p) => p.Editor.DeleteStyle(Name, p.Sheet(this));

    internal override bool IsSound() => base.IsSound() && Name.Length is > 0 and <= 255;
}

/// <summary>Cells that look like a slip are said to be all right, or are not any more.</summary>
/// <param name="Kind">What they look like.</param>
/// <param name="Quiet">They are all right.</param>
public sealed record QuietStep(SuspectKind Kind, bool Quiet) : MacroStep
{
    internal override bool IsSound() => base.IsSound() && Enum.IsDefined(Kind);

    internal override void Play(Player p)
    {
        var (sheet, areas) = p.Places(this);
        p.Editor.SetQuiet(sheet, areas, Kind, Quiet);
    }
}

/// <summary>Texts that look like numbers become numbers.</summary>
public sealed record MakeNumbersStep : MacroStep
{
    internal override void Play(Player p)
    {
        var (sheet, areas) = p.Places(this);
        p.Editor.MakeNumbers(sheet, areas);
    }
}

/// <summary>Check boxes put into cells, or taken away.</summary>
public sealed record BoxStep(bool Set) : MacroStep
{
    internal override void Play(Player p)
    {
        var (sheet, areas) = p.Places(this);
        p.Editor.SetBoxes(sheet, areas, Set);
    }
}

/// <summary>Check boxes ticked, or not any more.</summary>
public sealed record TickStep(bool Ticked) : MacroStep
{
    internal override void Play(Player p)
    {
        var (sheet, areas) = p.Places(this);
        p.Editor.Tick(sheet, areas, Ticked);
    }
}
