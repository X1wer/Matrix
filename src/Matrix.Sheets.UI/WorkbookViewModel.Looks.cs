// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows.Input;
using Matrix.Common.Editing;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI.Panels;
using Raised = Matrix.Sheets.Model.Raise;

namespace Matrix.Sheets.UI;

/// <summary>Protection, letters inside a cell, named styles and check boxes: what the buttons and keys do.</summary>
public sealed partial class WorkbookViewModel
{
    public ICommand ProtectCommand { get; private set; } = null!;

    public ICommand ProtectBookCommand { get; private set; } = null!;

    /// <summary>The selected cells can be written into on a protected sheet, or not any more.</summary>
    public ICommand OpenCellsCommand { get; private set; } = null!;

    public ICommand LettersCommand { get; private set; } = null!;

    /// <summary>Letters above or below the line; takes a <see cref="Raise"/>.</summary>
    public ICommand RaiseCommand { get; private set; } = null!;

    public ICommand StylesCommand { get; private set; } = null!;

    public ICommand BoxesCommand { get; private set; } = null!;

    private void MakeLookCommands()
    {
        RelayCommand On(Action a) => new(a, () => IsWorksheet);
        ProtectCommand = On(() => Open(new ProtectPanel(this)));
        ProtectBookCommand = new RelayCommand(() => Open(new ProtectBookPanel(this)));
        OpenCellsCommand = On(() => LockCells(AreCellsOpen));
        LettersCommand = On(OpenLetters);
        RaiseCommand = new RelayCommand(r => Style(new StyleChange { Raise = LetterLook.Raise == (Raised)r! ? Raised.None : (Raised)r! }), _ => IsWorksheet);
        StylesCommand = On(() => Open(new StylesPanel(this)));
        BoxesCommand = On(ToggleBoxes);
    }

    // ---- Protection ----

    public bool IsProtected => IsWorksheet && _sheet.IsProtected;

    /// <summary>The active cell can be written into although the sheet is protected.</summary>
    public bool AreCellsOpen => IsWorksheet && !Look.Locked;

    internal void LockCells(bool locked)
    {
        if (Do(() => Editor.SetStyle(Sheet, Place.Areas, new StyleChange { Locked = locked })))
        {
            Shell.ShowToast(Loc.F(locked ? "Protect_CellsShut" : "Protect_CellsOpen", A1.Range(Place.Area)));
        }
        ReadLook();
    }

    /// <summary>Before a step is undone or done again: when that would take a protection off that has a password, the password is asked for.</summary>
    bool IDocument.BeforeStep(bool forward)
    {
        if (!forward)
        {
            ForgetStartsOf(Book.History.Next(false));
        }
        if (!Book.NeedsPassword(forward))
        {
            return true;
        }
        Open(new UnlockPanel(this, forward));
        return false;
    }

    /// <summary>Goes back (or forth) over a protection with its password; false when that is not the right one.</summary>
    internal bool StepWith(bool forward, string password)
    {
        if (Work(() => Book.StepWith(forward, password), Loc.Get("Busy_Edit"), canStop: false) is not { } step)
        {
            return false;
        }
        ShowPlace(step);
        return true;
    }

    // ---- Letters ----

    /// <summary>What a button for looks begins from: the letters that are chosen in the cell being typed into, or else the cell.</summary>
    private CellStyle LetterLook => _view?.Grid.Editor.ChosenLetters is { } part && Editor.LettersOf(_sheet, Place.Active.Row, Place.Active.Col) is { } text && part.Start < text.Text.Length ? text.LookAt(part.Start) : Look;

    /// <summary>
    /// While something is typed and some of its letters are chosen, a button for looks means those. What was typed goes into the cell first, so that the result can be
    /// seen: the box to type into shows all letters alike.
    /// </summary>
    private bool StyleLetters(StyleChange change)
    {
        if (!change.IsOfLetters || _view?.Grid.Editor is not { Session: { } session, ChosenLetters: { } part } typing)
        {
            return false;
        }
        var typed = typing.Text.Replace("\r\n", "\n");
        if (!FinishTyping())
        {
            return true;
        }
        var (sheet, row, col) = (session.Sheet, session.Row, session.Col);
        if (Editor.LettersOf(sheet, row, col) is not { } text)
        {
            // A number or a formula: all of it can look different, a part of it cannot.
            Shell.ShowToast(Loc.Get("Letters_OnlyTexts"));
            return true;
        }
        // The mark in front that makes a text of a number is not a part of it.
        var from = part.Start - (typed.Length == text.Text.Length + 1 && typed[0] == '\'' ? 1 : 0);
        if (Do(() => Editor.SetLetters(sheet, row, col, Math.Max(0, from), part.Length, change)))
        {
            Shell.ShowToast(Loc.Get("Letters_Done"));
        }
        ReadLook();
        return true;
    }

    private void OpenLetters()
    {
        var part = _view?.Grid.Editor.ChosenLetters;
        if (FinishTyping())
        {
            Open(new LettersPanel(this) { Chosen = part ?? default });
        }
    }

    // ---- Check boxes ----

    /// <summary>One press makes boxes of the selected cells; when all of them are boxes, it takes them away.</summary>
    private void ToggleBoxes()
    {
        if (!FinishTyping())
        {
            return;
        }
        var areas = Place.Areas;
        var on = !HasBoxes(areas, all: true);
        if (Do(() => Editor.SetBoxes(Sheet, areas, on)))
        {
            Shell.ShowToast(Loc.Get(on ? "Box_Made" : "Box_Gone"));
        }
        ReadLook();
    }

    /// <summary>The selected cells hold boxes: one of them, or nothing else.</summary>
    private bool HasBoxes(IReadOnlyList<Area> areas, bool all)
    {
        var boxes = Editor.Boxes(Sheet, areas).Take(all ? int.MaxValue : 1).Count();
        return boxes > 0 && (!all || boxes == areas.Sum(a => a.Intersect(Sheet.UsedArea) is { } used ? Sheet.Cells.In(used).Count(c => !c.Cell.IsBlank) : 0));
    }

    /// <summary>The space bar on a box: all boxes of the selection become what the active one becomes.</summary>
    internal bool TickBoxes()
    {
        if (!IsWorksheet || !HasBoxes(Place.Areas, all: false))
        {
            return false;
        }
        if (IsOutOfSight(all: true))
        {
            return true;
        }
        var active = Sheet.BoxAt(Place.Active.Row, Place.Active.Col) ?? Sheet.BoxAt(Editor.Boxes(Sheet, Place.Areas).First() is var (r, c, _) ? r : 0, c) ?? false;
        Tick(Place.Areas, !active);
        return true;
    }

    internal void Tick(IReadOnlyList<Area> areas, bool on)
    {
        try
        {
            if (Do(() => Editor.Tick(Sheet, areas, on)) && Editor.Boxes(Sheet, areas).All(b => b.Cell is { Formula: not null }))
            {
                Shell.ShowToast(Loc.Get("Box_Formula"));
            }
        }
        catch (CheckFailedException e)
        {
            Shell.ShowToast(CheckText.Problem(Editor, Sheet, e.Check, e.At, titled: false));
        }
    }

    /// <summary>The Delete key on boxes takes the ticks away first; pressed once more, the boxes go. So does Excel.</summary>
    internal bool DeleteBoxes()
    {
        if (!IsWorksheet || !HasBoxes(Place.Areas, all: true))
        {
            return false;
        }
        if (IsOutOfSight(all: true))
        {
            return true;
        }
        if (Editor.Boxes(Sheet, Place.Areas).Any(b => b.Cell is { Formula: null, Constant: { IsBool: true, Bool: true } }))
        {
            Tick(Place.Areas, false);
            return true;
        }
        Do(() => Editor.SetBoxes(Sheet, Place.Areas, false));
        return true;
    }
}
