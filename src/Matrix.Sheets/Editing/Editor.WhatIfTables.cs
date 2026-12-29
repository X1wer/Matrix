// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Editing;

/// <summary>A result that is shown in a "what if" table.</summary>
/// <param name="On">Its sheet; null for the one with the table.</param>
/// <param name="At">The cell.</param>
/// <param name="Label">What it is called.</param>
public sealed record WhatIfResult(string? On, CellPos At, string Label);

/// <summary>A cell that gets one value after the other.</summary>
/// <param name="At">The cell, on the sheet of the table.</param>
/// <param name="Label">What it is called.</param>
/// <param name="Values">The values.</param>
public sealed record WhatIfInput(CellPos At, string Label, IReadOnlyList<double> Values);

/// <summary>A "what if" table to be made.</summary>
/// <param name="Results">What is to be seen; with two cells only one.</param>
/// <param name="First">The cell whose values stand below each other.</param>
/// <param name="Second">The one whose values stand beside each other, if there is one.</param>
/// <param name="At">The first cell of all of it.</param>
public sealed record WhatIfTable(IReadOnlyList<WhatIfResult> Results, WhatIfInput First, WhatIfInput? Second, CellPos At)
{
    public const int MostRows = 1000, MostColumns = 100, MostResults = 10;

    internal static bool IsCell(CellPos p) => p is { Row: >= 0 and < A1.MaxRows, Col: >= 0 and < A1.MaxCols };

    /// <summary>Its cells: a row that says what they are, a row with the formulas or values, and the results.</summary>
    public Area Area => new(At.Row, At.Col, At.Row + 1 + First.Values.Count, At.Col + (Second?.Values.Count ?? Results.Count));

    internal bool IsSound() => Results is { Count: > 0 and <= MostResults } && Results.All(r => r is { Label.Length: <= 255 } && IsCell(r.At) && r.On is not { Length: 0 or > 31 }) && (Second is null || Results.Count == 1)
        && Of(First, MostRows) && (Second is null || Of(Second, MostColumns));

    private static bool Of(WhatIfInput? i, int most) => i is { Values: { Count: > 0 } v, Label.Length: <= 255 } && v.Count <= most && v.All(double.IsFinite) && IsCell(i.At);
}

/// <summary>"What if" tables: how a result changes with one number, or with two.</summary>
public sealed partial class Editor
{
    /// <summary>
    /// Numbers from one to another in equal steps, the last one included when a step ends there; with as many digits as were typed, not with those a computer adds up. Null when the step leads nowhere, or
    /// there would be too many.
    /// </summary>
    public static IReadOnlyList<double>? Series(double from, double to, double step, int most)
    {
        if (!double.IsFinite(from) || !double.IsFinite(to) || !double.IsFinite(step) || Math.Max(Math.Abs(from), Math.Abs(to)) > 1e20 || Math.Abs(step) is 0 or > 1e20)
        {
            return from == to && double.IsFinite(from) ? [from] : null;
        }
        step = to < from ? -Math.Abs(step) : Math.Abs(step);
        var many = Math.Floor(((to - from) / step) + 1e-9) + 1;
        return many > most ? null : [.. Enumerable.Range(0, (int)many).Select(i => (double)((decimal)from + (i * (decimal)step)))];
    }

    /// <summary>Whether a result changes at all with a number.</summary>
    public bool Matters(Sheet sheet, CellPos input, Sheet on, CellPos result)
    {
        (input, result) = (First(sheet, input), First(on, result));
        var now = sheet.ValueAt(input.Row, input.Col);
        Book.Calculator.WhatIf((sheet, input.Row, input.Col), now.IsNumber ? now.Number + 1 : 1.0, (on, result.Row, result.Col), out var matters);
        return matters;
    }

    /// <summary>Makes a "what if" table with its values, headings and formats.</summary>
    /// <param name="sheet">The sheet it stands on; the cells it changes have to stand there, too.</param>
    /// <param name="plan">What it shows.</param>
    /// <param name="overwrite">The user knows that something stands there.</param>
    public void MakeWhatIfTable(Sheet sheet, WhatIfTable plan, bool overwrite = false)
    {
        plan = plan with { Results = [.. plan.Results.Select(r => r with { On = r.On is null || string.Equals(r.On, sheet.Name, StringComparison.OrdinalIgnoreCase) ? null : r.On })] };
        using var note = Note(sheet, Area.Of(plan.At.Row, plan.At.Col), () => new WhatIfTableStep(plan.Results, plan.First, plan.Second));
        if (!sheet.IsWorksheet)
        {
            throw new EditRefusedException("refused.notWorksheet");
        }
        if (!plan.IsSound())
        {
            throw new EditRefusedException("refused.tooMany");
        }
        CellPos first = First(sheet, plan.First.At), second = plan.Second is { } s ? First(sheet, s.At) : default;
        if (plan.Second is not null && first == second)
        {
            throw new EditRefusedException("refused.whatSame");
        }
        var area = plan.Area;
        if (area.Row2 >= A1.MaxRows || area.Col2 >= A1.MaxCols)
        {
            throw new EditRefusedException("refused.pasteEdge");
        }
        CheckCells(sheet, area);
        if (area.Contains(first) || plan.Second is not null && area.Contains(second))
        {
            throw new EditRefusedException("refused.whatInside", plan.Second is not null && area.Contains(second) ? second : first);
        }
        var results = plan.Results.Select(r =>
        {
            var on = r.On is null ? sheet : Book.FindSheet(r.On) ?? throw new EditRefusedException("refused.noSheet", r.On);
            var at = First(on, r.At);
            if (FormulaTrace.OwnerOf(on, at.Row, at.Col) is null)
            {
                throw new EditRefusedException("refused.goalNoFormula", at);
            }
            if (on == sheet && area.Contains(at))
            {
                throw new EditRefusedException("refused.whatInside", at);
            }
            return (On: on, At: at, r.Label);
        }).ToList();
        IReadOnlyList<CellPos> inputs = plan.Second is null ? [first] : [first, second];
        if (results.Select(r => (Result: r, Reads: Book.Calculator.Reads([(r.On, r.At.Row, r.At.Col)], sheet, area, inputs))).FirstOrDefault(r => r.Reads) is { Reads: true, Result.At: var circle })
        {
            // Its own results would be added up in it.
            throw new EditRefusedException("refused.whatCircle", circle, A1.Range(area));
        }
        if (sheet.Merges.Any(m => m.Overlaps(area)))
        {
            throw new EditRefusedException("refused.gatherMerged", A1.Range(area));
        }
        if (Book.Tables.Any(t => t.Sheet == sheet && t.Area.Overlaps(area)))
        {
            throw new EditRefusedException("refused.gatherTable", A1.Range(area));
        }
        if (!overwrite && FilledIn(sheet, area) > 0)
        {
            throw new EditRefusedException("refused.gatherTaken", A1.Range(area));
        }
        const int Grey = 0xE8EEF4;
        var (top, left) = (plan.At.Row, plan.At.Col);
        int Of(int style, bool isHead) => Book.Styles.With(style, isHead ? new StyleChange { Bold = true, Fill = Grey } : new StyleChange());
        var head = Book.Styles.With(0, new StyleChange { Bold = true, Fill = Grey, HAlign = HAlign.Center, Wrap = true });
        Node Link(Sheet on, CellPos at, int row, int col) => AreaNode.From(on == sheet ? null : new SheetSpec(on.Name), Area.Of(at.Row, at.Col), AreaShape.Cell, (true, true, true, true), row, col);
        Do("undo.whatIf", sheet, area, () =>
        {
            foreach (var (r, c, _) in sheet.Cells.In(area).ToList())
            {
                Book.Put(sheet, r, c, null);
            }
            DropLinks(sheet, [area]);
            void Put(int row, int col, CellValue v, int style) => Book.Put(sheet, row, col, new Cell(v, null, style));
            void PutLink(int row, int col, Sheet on, CellPos at, int style) => Book.Put(sheet, row, col, new Cell(CellValue.Empty, new Formula(Link(on, at, row, col), null), style));
            int inputStyle = StyleFor(sheet, first), rows = plan.First.Values.Count;
            var numbers = new List<int>();
            if (plan.Second is { } across)
            {
                var (on, at, label) = results[0];
                Put(top, left, plan.First.Label.Length > 0 ? plan.First.Label : A1.Cell(first.Row, first.Col), head);
                for (var c = 1; c <= across.Values.Count; c++)
                {
                    // Told once, and coloured as far as the values go.
                    Put(top, left + c, c > 1 ? CellValue.Empty : across.Label.Length > 0 ? across.Label : A1.Cell(second.Row, second.Col), Book.Styles.With(0, new StyleChange { Bold = true, Fill = Grey }));
                    Put(top + 1, left + c, across.Values[c - 1], Of(StyleFor(sheet, second), true));
                }
                PutLink(top + 1, left, on, at, Of(StyleFor(on, at), true));
                numbers.AddRange(Enumerable.Repeat(StyleFor(on, at), across.Values.Count));
            }
            else
            {
                Put(top, left, plan.First.Label.Length > 0 ? plan.First.Label : A1.Cell(first.Row, first.Col), head);
                // The first line shows how it is now.
                PutLink(top + 1, left, sheet, first, Of(inputStyle, true));
                for (var c = 0; c < results.Count; c++)
                {
                    var (on, at, label) = results[c];
                    Put(top, left + 1 + c, label.Length > 0 ? label : A1.Cell(at.Row, at.Col), head);
                    PutLink(top + 1, left + 1 + c, on, at, Of(StyleFor(on, at), true));
                    numbers.Add(StyleFor(on, at));
                }
            }
            for (var r = 0; r < rows; r++)
            {
                WorkGuard.Tick();
                Put(top + 2 + r, left, plan.First.Values[r], Of(inputStyle, true));
                for (var c = 0; c < numbers.Count; c++)
                {
                    if (numbers[c] != 0)
                    {
                        Put(top + 2 + r, left + 1 + c, CellValue.Empty, numbers[c]);
                    }
                }
            }
            var cells = new Area(top + 2, left + 1, top + 1 + rows, left + numbers.Count);
            Book.Put(sheet, cells.Row1, cells.Col1, new Cell(CellValue.Empty, DataTables.Make(cells, plan.Second is null ? null : second, first), numbers[0]));
        });
    }

    /// <summary>Takes a "what if" table out again, with its values and headings.</summary>
    public void DeleteWhatIfTable(Sheet sheet, Formula table)
    {
        Clear(sheet, [WhatIfTableArea(sheet, table)], formats: true);
    }

    /// <summary>All cells of a "what if" table: its values and formulas, and the row with their names when it is the one this program puts there.</summary>
    public Area WhatIfTableArea(Sheet sheet, Formula table)
    {
        var area = DataTables.Whole(table.ArrayArea!.Value);
        return area.Row1 > 0 && sheet.ValueAt(area.Row1 - 1, area.Col1).IsText && Book.Styles[sheet.StyleAt(area.Row1 - 1, area.Col1)] is { Bold: true, Fill: not null } ? area with { Row1 = area.Row1 - 1 } : area;
    }

    /// <summary>The "what if" table a cell belongs to; null when it belongs to none.</summary>
    public Formula? WhatIfTableAt(Sheet sheet, CellPos at) => sheet.IsWorksheet ? DataTables.In(sheet).FirstOrDefault(t => WhatIfTableArea(sheet, t).Contains(at.Row, at.Col)) : null;

    /// <summary>Some "what if" tables show numbers from before the last change, because they take long.</summary>
    public bool HasTablesBehind => Book.Calculator.HasTablesBehind;

    public static bool IsTableBehind(Formula table) => table.IsBehind;

    /// <summary>Works them out now, however long it takes.</summary>
    public void CatchUpTables()
    {
        Book.History.BeforeChanging();
        Book.Calculator.CatchUp();
    }

    /// <summary>Goes on with formulas that were broken off because the window would have stood still.</summary>
    public void GoOnWithFormulas()
    {
        Book.History.BeforeChanging();
        Book.Calculator.GoOn();
    }
}
