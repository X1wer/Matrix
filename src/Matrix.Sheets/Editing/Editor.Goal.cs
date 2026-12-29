// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Editing;

/// <summary>Looking for the value with which a result becomes the wanted one, and looking into formulas.</summary>
public sealed partial class Editor
{
    /// <summary>A cell that is merged with others stands for all of them.</summary>
    private static CellPos First(Sheet sheet, CellPos at) => sheet.MergeAt(at.Row, at.Col) is { } m ? m.TopLeft : at;

    /// <summary>Begins to look for the value of one cell with which another gives a result. Nothing changes until <see cref="SetGoal"/>.</summary>
    public GoalSearch SeekGoal(Sheet sheet, CellPos target, double goal, Sheet on, CellPos changing)
    {
        (target, changing) = (First(sheet, target), First(on, changing));
        if (!sheet.IsWorksheet || !on.IsWorksheet)
        {
            throw new EditRefusedException("refused.notWorksheet");
        }
        if (FormulaTrace.OwnerOf(sheet, target.Row, target.Col) is null)
        {
            throw new EditRefusedException("refused.goalNoFormula", target);
        }
        if (FormulaTrace.OwnerOf(on, changing.Row, changing.Col) is not null)
        {
            throw new EditRefusedException("refused.goalFormula", changing);
        }
        if (on.Cells.Get(changing.Row, changing.Col)?.Constant is { IsEmpty: false, IsNumber: false })
        {
            throw new EditRefusedException("refused.goalText", changing);
        }
        CheckCells(on, Area.Of(changing.Row, changing.Col));
        if (!double.IsFinite(goal) || Math.Abs(goal) > 1e300)
        {
            throw new EditRefusedException("refused.goalNumber");
        }
        return new GoalSearch(Book, sheet, target, goal, on, changing);
    }

    /// <summary>Puts the value found into its cell.</summary>
    /// <param name="found">The search; it has to be over, and the workbook as it was.</param>
    /// <param name="accept">Even when it does not suit the check of the cell.</param>
    public void SetGoal(GoalSearch found, bool accept = false)
    {
        if (found.Value is not { } value || found.IsOutdated)
        {
            throw new EditRefusedException("refused.goalOld");
        }
        var (on, at) = (found.On, found.Changing);
        using var note = Note(found.Sheet, Area.Of(found.Target.Row, found.Target.Col), () => new GoalStep(found.Goal, on.Name, at) { Nearest = found.End is GoalEnd.Found or GoalEnd.Already ? null : true, Accept = accept ? true : null });
        if (value == found.Before.Number && found.Before.IsNumber)
        {
            note?.Keep();
            return;
        }
        CheckCells(on, Area.Of(at.Row, at.Col));
        DoChecked("undo.goal", on, Area.Of(at.Row, at.Col), [at], accept, () => Book.Put(on, at.Row, at.Col, new Cell(value, null, on.StyleAt(at.Row, at.Col))));
    }

    /// <summary>The cell can be written into, as far as protection goes.</summary>
    public bool MayWrite(Sheet sheet, CellPos at)
    {
        try
        {
            CheckCells(sheet, Area.Of(at.Row, at.Col));
            return true;
        }
        catch (EditRefusedException)
        {
            return false;
        }
    }

    // ---- Looking into formulas ----

    /// <summary>Where the formula stands whose result (or a part of it) the cell shows; null when there is none.</summary>
    public static CellPos? FormulaOf(Sheet sheet, CellPos at) => sheet.IsWorksheet && First(sheet, at) is var p && FormulaTrace.OwnerOf(sheet, p.Row, p.Col) is { } f ? new CellPos(f.Row, f.Col) : null;

    /// <summary>The formula of the cell, step by step; refused where it is not to be seen.</summary>
    public FormulaSteps StepsOf(Sheet sheet, int row, int col)
    {
        (row, col) = (First(sheet, new CellPos(row, col)).Row, First(sheet, new CellPos(row, col)).Col);
        return FormulaTrace.OwnerOf(sheet, row, col) is not { } f ? throw new EditRefusedException("refused.noFormula", A1.Cell(row, col))
            : IsFormulaHidden(sheet, f.Row, f.Col) || IsFormulaHidden(sheet, row, col) ? throw new EditRefusedException("refused.formulaHidden", A1.Cell(row, col))
            : f.Tree is null ? throw new EditRefusedException("refused.unreadable", A1.Cell(row, col))
            : f.Kind == FormulaKind.DataTable ? throw new EditRefusedException("refused.stepsTable", A1.Cell(row, col)) : new FormulaSteps(Book, sheet, row, col);
    }

    /// <summary>The cells whose formula must not be looked into, the ones that show a part of its result included.</summary>
    public bool IsHiddenAt(Sheet sheet, int row, int col) => FormulaTrace.OwnerOf(sheet, row, col) is { } f && (IsFormulaHidden(sheet, f.Row, f.Col) || IsFormulaHidden(sheet, row, col));

    /// <summary>
    /// The cells a formula reads. Of one that is hidden nothing is told, not even which cells it reads.
    /// </summary>
    public IReadOnlyList<TraceSource> SourcesOf(Sheet sheet, int row, int col, out bool elsewhere)
    {
        elsewhere = false;
        return !sheet.IsWorksheet || IsHiddenAt(sheet, row, col) ? [] : FormulaTrace.Sources(Book, sheet, row, col, out elsewhere);
    }

    /// <summary>The formulas that read a cell. Hidden ones are left out, also of the count: that there is one would already tell something about it.</summary>
    public (IReadOnlyList<(Sheet Sheet, int Row, int Col)> First, int Count) UsersOf(Sheet sheet, int row, int col, int most) =>
        sheet.IsWorksheet ? FormulaTrace.Users(Book, sheet, row, col, most, IsHiddenAt) : ([], 0);

    /// <summary>Where the error in a cell comes from; the way ends at a formula that is hidden. Null when it is the cell itself.</summary>
    public (Sheet Sheet, int Row, int Col)? OriginOfError(Sheet sheet, int row, int col) => sheet.IsWorksheet ? FormulaTrace.OriginOfError(Book, sheet, row, col, IsHiddenAt) : null;

    /// <summary>Numbers a result depends on, found without looking into hidden formulas.</summary>
    public IReadOnlyList<(Sheet Sheet, int Row, int Col)> InputsOf(Sheet sheet, int row, int col, int most) => sheet.IsWorksheet ? FormulaTrace.Inputs(Book, sheet, row, col, most, IsHiddenAt) : [];

    /// <summary>How many formulas that may be seen use each of the names.</summary>
    public IReadOnlyDictionary<DefinedName, int> UsesOfNames() => FormulaTrace.UsesOfNames(Book, IsHiddenAt);

    /// <summary>There are formulas somewhere that are not to be seen: whatever lists formulas says that it leaves them out.</summary>
    public bool HasHiddenFormulas => Book.Sheets.Any(s => s.IsWorksheet && IsGuarded(s) && s.Cells.In(Area.Whole).Any(c => c.Cell.Formula is not null && Book.Styles[c.Cell.Style].HidesFormula));
}
