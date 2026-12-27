// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Editing;

/// <summary>What filling by example is going to do.</summary>
/// <param name="Sheet">The sheet.</param>
/// <param name="Column">The column with the examples.</param>
/// <param name="Examples">The rows of the examples.</param>
/// <param name="Pieces">How the results are put together.</param>
/// <param name="Rows">The rows that get a result, with it.</param>
/// <param name="Missing">How many rows there is no answer for; they stay empty.</param>
/// <param name="Names">What the columns are called that are used.</param>
public sealed record ExamplePlan(Sheet Sheet, int Column, IReadOnlyList<int> Examples, IReadOnlyList<ExamplePiece> Pieces, IReadOnlyList<(int Row, string Text)> Rows, int Missing, IReadOnlyDictionary<int, string> Names);

public sealed partial class Editor
{
    /// <summary>
    /// Works out how the empty cells of a column go on after the examples typed into it, out of the cells beside them. Nothing is changed.
    /// </summary>
    /// <param name="sheet">The sheet.</param>
    /// <param name="at">A cell of the column.</param>
    /// <param name="filled">What an earlier filling has put there: as long as it is unchanged, it is no example but is filled anew.</param>
    public ExamplePlan PlanExamples(Sheet sheet, CellPos at, IReadOnlyDictionary<int, string>? filled = null)
    {
        at = Owner(sheet, at);
        // From a cell below the examples the column is the same: its last filled cell says which list it is about.
        var row = at.Row;
        while (row > 0 && sheet.IsFreeAt(row, at.Col) && IsAlone(sheet, row, at.Col))
        {
            row--;
        }
        var list = ListAt(sheet, Area.Of(row, at.Col));
        var data = list.Data;
        if (at.Col < list.Area.Col1 || at.Col > list.Area.Col2)
        {
            throw new EditRefusedException("refused.flashPlace");
        }
        if (list.Area.Cols < 2 || data.Rows < 2)
        {
            throw new EditRefusedException("refused.flashNothing");
        }
        var examples = new List<int>();
        var empty = new List<int>();
        foreach (var a in WithoutFiltered(sheet, [data with { Col1 = at.Col, Col2 = at.Col }]))
        {
            for (var r = a.Row1; r <= a.Row2; r++)
            {
                var cell = sheet.Cells.Get(r, at.Col);
                if (cell?.Formula is not null || cell is null && !sheet.IsFreeAt(r, at.Col))
                {
                    throw new EditRefusedException("refused.flashFormula", A1.Cell(r, at.Col));
                }
                if (cell is null || cell.Constant.IsEmpty)
                {
                    empty.Add(r);
                }
                else if (filled is not null && filled.TryGetValue(r, out var before) && before == Shown(sheet, r, at.Col))
                {
                    empty.Add(r);
                }
                else
                {
                    examples.Add(r);
                }
            }
        }
        if (examples.Count == 0)
        {
            throw new EditRefusedException("refused.flashNoExample");
        }
        if (empty.Count == 0)
        {
            throw new EditRefusedException("refused.flashFull");
        }
        // The nearest columns first: to the left of the results, then to the right.
        var columns = Enumerable.Range(list.Area.Col1, list.Area.Cols).Where(c => c != at.Col).OrderBy(c => c < at.Col ? at.Col - c : 1000 + c - at.Col).Take(40).ToList();
        ExampleRow Row(int r) => new((c, view) => ViewOf(sheet, r, c, view));
        var hasHeader = list.Header;
        var step = Math.Max(1, empty.Count / 400);
        var some = empty.Where((_, i) => i % step == 0).Select(Row).ToList();
        // Those next to the empty cells are the ones that count when there are many.
        IReadOnlyList<ExamplePiece>? Rule() => ExampleFill.Find([.. (examples.Count <= 200 ? examples : examples.TakeLast(200)).Select(r => (Row(r), Shown(sheet, r, at.Col)))], columns, some);
        var pieces = Rule();
        if (pieces is null && !hasHeader && examples.Count > 1 && examples[0] == data.Row1)
        {
            // Where everything is words, the names above them cannot be told from the rest. If they do not fit the rule, that is what they are.
            examples.RemoveAt(0);
            hasHeader = true;
            pieces = Rule();
        }
        if (pieces is null)
        {
            throw new EditRefusedException(examples.Count == 1 ? "refused.flashNoRule1" : "refused.flashNoRule");
        }
        var rows = new List<(int, string)>();
        foreach (var r in empty)
        {
            WorkGuard.Tick();
            if (ExampleFill.Of(pieces, Row(r)) is { Length: > 0 and <= 32_767 } text)
            {
                rows.Add((r, text));
            }
        }
        if (rows.Count == 0)
        {
            throw new EditRefusedException("refused.flashNoRule1");
        }
        var names = pieces.OfType<TakenPiece>().Select(p => p.Column).Distinct().ToDictionary(c => c, c => hasHeader && Shown(sheet, list.Area.Row1, c).Trim() is { Length: > 0 } name ? name.ReplaceLineEndings(" ") : A1.Col(c));
        return new ExamplePlan(sheet, at.Col, examples, pieces, rows, empty.Count - rows.Count, names);
    }

    /// <summary>Nothing stands beside an empty cell either.</summary>
    private static bool IsAlone(Sheet sheet, int row, int col) => (col == 0 || sheet.IsFreeAt(row, col - 1)) && (col >= A1.MaxCols - 1 || sheet.IsFreeAt(row, col + 1));

    private string? ViewOf(Sheet sheet, int row, int col, CellView view)
    {
        var v = sheet.ValueAt(row, col);
        if (v.IsEmpty || v.IsError)
        {
            return null;
        }
        var format = Book.Styles[sheet.StyleAt(row, col)].Format;
        if (view == CellView.Text)
        {
            return NumberFormat.For(format).Format(v, Book.Culture, Book.Date1904).Text.Trim();
        }
        if (!v.IsNumber)
        {
            return null;
        }
        var isDate = NumberFormat.For(format).IsDate;
        if (view == CellView.Number)
        {
            // Without the signs of its format: what "1 200 Ft" really is.
            var plain = NumberFormat.For("General").Format(v, Book.Culture, Book.Date1904).Text;
            return isDate || plain == NumberFormat.For(format).Format(v, Book.Culture, Book.Date1904).Text ? null : plain;
        }
        if (!isDate || v.Number < 1)
        {
            return null;
        }
        var code = view switch { CellView.Year => "yyyy", CellView.Month => "m", CellView.MonthTwo => "mm", CellView.MonthName => "mmmm", CellView.MonthShort => "mmm", CellView.Day => "d", CellView.DayTwo => "dd", CellView.Weekday => "dddd", _ => "ddd" };
        return NumberFormat.For(code).Format(v, Book.Culture, Book.Date1904).Text;
    }

    /// <summary>Fills the empty cells of a column after the examples typed into it.</summary>
    /// <inheritdoc cref="PlanExamples" />
    public ExamplePlan FillByExample(Sheet sheet, CellPos at, IReadOnlyDictionary<int, string>? filled = null)
    {
        var plan = PlanExamples(sheet, at, filled);
        var all = new Area(Math.Min(plan.Examples[0], plan.Rows[0].Row), plan.Column, Math.Max(plan.Examples[^1], plan.Rows[^1].Row), plan.Column);
        using var note = Note(sheet, all, () => new ExampleFillStep());
        CheckCells(sheet, all);
        // Numbers and days stay what they are when all examples are; the cells look like the last example.
        var model = sheet.Cells.Get(plan.Examples[^1], plan.Column)!;
        var isNumber = plan.Examples.TakeLast(200).All(r => sheet.Cells.Get(r, plan.Column)!.Constant.IsNumber);
        Do("undo.flash", sheet, all, () =>
        {
            foreach (var (row, text) in plan.Rows)
            {
                CellValue value = text;
                if (isNumber && InputParser.Parse(text, Book.Culture, Book.Date1904, Book.Now()) is { Value.IsNumber: true } parsed)
                {
                    value = parsed.Value;
                }
                Book.Put(sheet, row, plan.Column, new Cell(value, null, model.Style));
                Refit(sheet, row, sheet.Cells.Get(row, plan.Column));
            }
        });
        return plan;
    }
}
