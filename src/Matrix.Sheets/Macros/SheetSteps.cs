// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Editing;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Macros;

/// <summary>Whole rows or columns put in or taken out; <see cref="MacroStep.At"/> says which.</summary>
public sealed record InsertLinesStep(bool Rows, bool Insert) : MacroStep
{
    internal override void Play(Player p)
    {
        var (sheet, areas) = p.Places(this);
        if (areas is [var a])
        {
            switch (Rows, Insert)
            {
                case (true, true): p.Editor.InsertRows(sheet, a.Row1, a.Rows); break;
                case (true, false): p.Editor.DeleteRows(sheet, a.Row1, a.Rows); break;
                case (false, true): p.Editor.InsertCols(sheet, a.Col1, a.Cols); break;
                default: p.Editor.DeleteCols(sheet, a.Col1, a.Cols); break;
            }
            return;
        }
        // Several rows that do not stand together are meant as they were numbered before.
        p.Editor.EditRows(sheet, [.. areas.SelectMany(x => Enumerable.Range(x.Row1, x.Rows)).Distinct().Order()], Insert);
    }

    internal override bool IsSound() => base.IsSound() && At.All(a => Rows ? a.IsWholeRows && !a.IsWholeCols : a.IsWholeCols && !a.IsWholeRows) && (Rows || At.Count == 1);
}

/// <summary>Cells put in or taken out; the ones behind them move up and down, or to the side.</summary>
public sealed record InsertCellsStep(bool Insert, bool Vertical) : MacroStep
{
    internal override void Play(Player p)
    {
        var (sheet, area) = p.Place(this);
        if (Insert)
        {
            p.Editor.InsertCells(sheet, area, Vertical);
        }
        else
        {
            p.Editor.DeleteCells(sheet, area, Vertical);
        }
    }
}

public sealed record GroupStep(bool Rows, bool Group) : MacroStep
{
    internal override void Play(Player p)
    {
        var (sheet, area) = p.Place(this);
        var (first, last) = Rows ? (area.Row1, area.Row2) : (area.Col1, area.Col2);
        if (Group)
        {
            p.Editor.Group(sheet, Rows, first, last);
        }
        else
        {
            p.Editor.Ungroup(sheet, Rows, first, last);
        }
    }
}

/// <summary>One group folded up or out.</summary>
public sealed record FoldStep(bool Rows, int Level, bool Fold) : MacroStep
{
    internal override void Play(Player p)
    {
        var (sheet, area) = p.Place(this);
        var (first, last) = Rows ? (area.Row1, area.Row2) : (area.Col1, area.Col2);
        var groups = (Rows ? sheet.RowOutline : sheet.ColumnOutline).Groups.Where(g => g.Level == Level).ToList();
        var group = groups.Find(g => g.First == first && g.Last == last) ?? groups.Find(g => g.First <= last && g.Last >= first) ?? throw new EditRefusedException("refused.noGroup");
        p.Editor.Fold(sheet, group, Fold);
    }

    internal override bool IsSound() => base.IsSound() && Level is >= 1 and <= Outline.MaxLevel;
}

/// <summary>All groups folded up to a level; 0 opens every one of them.</summary>
public sealed record FoldLevelStep(bool Rows, int Level) : MacroStep
{
    internal override bool NeedsPlace => false;

    internal override void Play(Player p)
    {
        var sheet = p.Sheet(this);
        p.Editor.ShowLevel(sheet, Rows, Level > 0 ? Level : (Rows ? sheet.RowOutline : sheet.ColumnOutline).Depth + 1);
    }

    internal override bool IsSound() => base.IsSound() && Level is >= 0 and <= Outline.MaxLevel + 1;
}

public sealed record PageStep(PageSettings Page) : MacroStep
{
    internal override bool NeedsPlace => false;

    // Several areas stay where they are.
    internal override IEnumerable<(string On, Area Area)> Sources() => Page.PrintArea is { } a && Page.PrintAreas is null ? [(On, a)] : [];

    internal override void Play(Player p) => p.Editor.SetPage(p.Sheet(this), Page.PrintArea is { } a && Page.PrintAreas is null ? Page with { PrintArea = p.Place(this, On, a).Area } : Page);

    internal override bool IsSound() => base.IsSound() && Page.Paper is >= 1 and <= 200 && Page.Scale is >= 10 and <= 400 && new[] { Page.Left, Page.Right, Page.Top, Page.Bottom, Page.HeaderAt, Page.FooterAt }.All(m => m is >= 0 and <= 40)
        && new[] { Page.Header, Page.Footer, Page.FirstHeader, Page.FirstFooter, Page.EvenHeader, Page.EvenFooter }.All(t => t is { Length: <= 1000 })
        && (Page.TitleRows is not { } t || t.First >= 0 && t.First <= t.Last && t.Last < A1.MaxRows) && (Page.TitleCols is not { } c || c.First >= 0 && c.First <= c.Last && c.Last < A1.MaxCols)
        && Page.Wide is >= 1 and <= 32_767 && Page.Tall is >= 1 and <= 32_767 && Enum.IsDefined(Page.Notes) && Enum.IsDefined(Page.Errors) && Page.FirstNumber is null or (>= -32_768 and <= 32_767)
        && (Page.PrintAreas is not { } list || Page.PrintArea is not null && list.Length <= 1000 && list.Split(',').All(a => A1.TryRange(a, out _)));
}

/// <summary>A new page begins with the first row or column of the area, or not any more.</summary>
public sealed record PageBreakStep(bool Rows, bool Set) : MacroStep
{
    internal override void Play(Player p)
    {
        var (sheet, area) = p.Place(this);
        p.Editor.BreakPage(sheet, area, Rows, Set);
    }
}

public sealed record ClearBreaksStep : MacroStep
{
    internal override bool NeedsPlace => false;

    internal override void Play(Player p) => p.Editor.ClearBreaks(p.Sheet(this));
}

// ---- Sheets ----

/// <summary>A new sheet behind the one it is done on.</summary>
/// <param name="Name">The name it is to have; none for the next free one.</param>
/// <param name="Made">The name it got: later steps speak of it by that.</param>
public sealed record AddSheetStep(string? Name, string Made) : MacroStep
{
    internal override bool NeedsPlace => false;

    internal override void Play(Player p) => p.Made(Made, p.Editor.AddSheet(p.Book.Sheets.IndexOf(p.Sheet(this)) + 1, Name));

    internal override bool IsSound() => base.IsSound() && Made.Length is > 0 and <= 31 && Name is not { Length: 0 or > 31 };
}

public sealed record RenameSheetStep(string Name) : MacroStep
{
    internal override bool NeedsPlace => false;

    internal override void Play(Player p)
    {
        var sheet = p.Sheet(this);
        p.Editor.RenameSheet(sheet, Name);
        p.Made(Name, sheet);
    }

    internal override bool IsSound() => base.IsSound() && Name.Length is > 0 and <= 31;
}

public sealed record DeleteSheetStep : MacroStep
{
    internal override bool NeedsPlace => false;

    internal override void Play(Player p) => p.Editor.DeleteSheet(p.Sheet(this));
}

/// <summary>A sheet moved so many places to the right (or, below zero, to the left).</summary>
public sealed record MoveSheetStep(int By) : MacroStep
{
    internal override bool NeedsPlace => false;

    internal override void Play(Player p) => p.Editor.MoveSheet(p.Sheet(this), p.Book.Sheets.IndexOf(p.Sheet(this)) + By);

    internal override bool IsSound() => base.IsSound() && By is >= -10_000 and <= 10_000;
}

public sealed record HideSheetStep(bool Hidden) : MacroStep
{
    internal override bool NeedsPlace => false;

    internal override void Play(Player p) => p.Editor.SetSheetHidden(p.Sheet(this), Hidden);
}

public sealed record CopySheetStep(string Made) : MacroStep
{
    internal override bool NeedsPlace => false;

    internal override void Play(Player p) => p.Made(Made, p.Editor.DuplicateSheet(p.Sheet(this)).Copy);

    internal override bool IsSound() => base.IsSound() && Made.Length is > 0 and <= 31;
}

public sealed record TabColorStep(Rgb? Color) : MacroStep
{
    internal override bool NeedsPlace => false;

    internal override void Play(Player p) => p.Editor.SetTabColor(p.Sheet(this), Color);
}
