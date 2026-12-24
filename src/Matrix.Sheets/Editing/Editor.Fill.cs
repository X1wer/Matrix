// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text.RegularExpressions;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Editing;

public sealed partial class Editor
{
    /// <summary>
    /// Fills an area from the cells it was dragged out of: numbers and dates go on in their steps, "Week 1" becomes
    /// "Week 2", months and days follow each other, formulas are copied.
    /// </summary>
    /// <param name="sheet">The sheet.</param>
    /// <param name="source">The cells given.</param>
    /// <param name="target">The larger area, the source included.</param>
    /// <param name="copyOnly">Repeats the cells as they are.</param>
    public void Fill(Sheet sheet, Area source, Area target, bool copyOnly = false)
    {
        if (source == target)
        {
            return;
        }
        using var note = Note(sheet, target, () => new FillStep(source, copyOnly));
        var down = target.Row2 > source.Row2;
        var up = target.Row1 < source.Row1;
        var right = target.Col2 > source.Col2;
        var vertical = down || up;
        var area = down ? target with { Row1 = source.Row2 + 1 } : up ? target with { Row2 = source.Row1 - 1 } : right ? target with { Col1 = source.Col2 + 1 } : target with { Col2 = source.Col1 - 1 };
        CheckCells(sheet, area);
        if (area.Count > 3_000_000)
        {
            throw new EditRefusedException("refused.tooMany");
        }
        var backwards = up || !vertical && !right;
        Do("undo.fill", sheet, target, () =>
        {
            GrowFor(sheet, area);
            // What a filter hides keeps what it has; the series goes on with the next row that is to be seen.
            var shown = WithoutFiltered(sheet, [area]);
            var skipped = shown.Count == 1 && shown[0] == area ? null : Enumerable.Range(area.Row1, area.Rows).Except(shown.SelectMany(a => Enumerable.Range(a.Row1, a.Rows))).ToHashSet();
            for (var line = vertical ? source.Col1 : source.Row1; line <= (vertical ? source.Col2 : source.Row2); line++)
            {
                var n = vertical ? source.Rows : source.Cols;
                var given = Enumerable.Range(0, n).Select(i => vertical ? (Row: source.Row1 + i, Col: line) : (Row: line, Col: source.Col1 + i)).Select(p => (p.Row, p.Col, Cell: sheet.Cells.Get(p.Row, p.Col), Style: sheet.StyleAt(p.Row, p.Col))).ToArray();
                var series = copyOnly ? null : Series([.. given.Select(g => g.Cell)]);
                var count = vertical ? area.Rows : area.Cols;
                if (!vertical && skipped?.Contains(line) == true)
                {
                    continue;
                }
                var left = 0;
                for (var k = 0; k < count; k++)
                {
                    // Counted from the first given cell on; before it the numbers are negative.
                    var place = backwards ? -1 - k : n + k;
                    var (row, col) = vertical ? (source.Row1 + place, line) : (line, source.Col1 + place);
                    if (vertical && skipped?.Contains(row) == true)
                    {
                        left++;
                        continue;
                    }
                    var index = backwards ? place + left : place - left;
                    var from = given[(index % n + n) % n];
                    Book.Put(sheet, row, col, Copy(from.Cell, from.Style, sheet) is var copy && series?.Invoke(index) is { } v ? new Cell(v, null, from.Style) : copy);
                }
                if (vertical)
                {
                    for (var k = 0; k < count; k++)
                    {
                        var index = backwards ? -1 - k : n + k;
                        Refit(sheet, source.Row1 + index, sheet.Cells.Get(source.Row1 + index, line));
                    }
                }
            }
            FillRules(sheet, source, area);
            FillChecks(sheet, source, area);
            // Merged cells in the source are repeated as well.
            var merges = sheet.Merges.Where(source.Contains).ToList();
            if (merges.Count > 0)
            {
                var more = new List<Area>(sheet.Merges.Where(m => !m.Overlaps(area)));
                int step = vertical ? source.Rows : source.Cols, times = (vertical ? area.Rows : area.Cols) / step;
                for (var t = 1; t <= times; t++)
                {
                    more.AddRange(merges.Select(m => m.Move(vertical ? (backwards ? -t : t) * step : 0, vertical ? 0 : (backwards ? -t : t) * step)).Where(m => !IsInTable(sheet, m)));
                }
                Book.SetMerges(sheet, more);
            }
        });
    }

    /// <summary>A cell's content for another place: relative references move along.</summary>
    private static Cell? Copy(Cell? cell, int style, Sheet target)
    {
        _ = target;
        return cell is null ? style == 0 ? null : new Cell(CellValue.Empty, null, style)
            : cell.Formula is not { } f ? new Cell(cell.Constant, null, style, cell.Extra)
            : f.Tree is null || f.Kind == FormulaKind.DataTable || f.Kind == FormulaKind.Array && f.ArrayArea is { IsSingle: false } ? new Cell(f.Result, null, style)
            : new Cell(CellValue.Empty, f.With(f.Tree, f.Kind == FormulaKind.Array ? null : f.ArrayArea, false), style);
    }

    /// <summary>How the values go on, by their place counted from the first; null when they do not (then they repeat).</summary>
    private Func<int, CellValue?>? Series(Cell?[] cells)
    {
        if (cells.Any(c => c is null || c.Formula is not null || c.Constant.IsEmpty))
        {
            return null;
        }
        var values = cells.Select(c => c!.Constant).ToArray();
        if (values.All(v => v.IsNumber))
        {
            var date = NumberFormat.For(Book.Styles[cells[0]!.Style].Format).IsDate;
            if (values.Length == 1)
            {
                // One number repeats, one date goes on by a day, one time by an hour.
                var step = date ? values[0].Number < 1 ? 1.0 / 24 : 1 : 0;
                return step == 0 ? null : i => values[0].Number + i * step;
            }
            if (date && MonthStep(values) is { } months)
            {
                return i => AddMonths(values[0].Number, i * months.Step, months.Last);
            }
            // The straight line through the given numbers.
            double n = values.Length, mean = (n - 1) / 2, average = values.Average(v => v.Number);
            var slope = values.Select((v, i) => (i - mean) * (v.Number - average)).Sum() / values.Select((_, i) => (i - mean) * (i - mean)).Sum();
            var start = average - slope * mean;
            var exact = Enumerable.Range(1, values.Length - 1).All(i => Math.Abs(values[i].Number - values[i - 1].Number - (values[1].Number - values[0].Number)) <= 1e-9 * Math.Max(1, Math.Abs(values[i].Number)));
            return i => exact ? Tidy(values[0].Number + i * (values[1].Number - values[0].Number)) : Tidy(start + i * slope);
        }
        if (!values.All(v => v.IsText))
        {
            return null;
        }
        var texts = values.Select(v => v.Text).ToArray();
        foreach (var list in Lists())
        {
            var places = texts.Select(t => Array.FindIndex(list, x => x.Equals(t, StringComparison.CurrentCultureIgnoreCase))).ToArray();
            if (places.All(p => p >= 0))
            {
                var step = places.Length == 1 ? 1 : (places[1] - places[0] + list.Length) % list.Length;
                if (places.Length > 1 && (step == 0 || !Enumerable.Range(1, places.Length - 1).All(i => (places[i] - places[i - 1] + list.Length) % list.Length == step)))
                {
                    return null;
                }
                return i => Like(texts[0], list[((places[0] + i * step) % list.Length + list.Length) % list.Length]);
            }
        }
        // A text that ends with a number: "Room 7", "Room 8".
        var parts = texts.Select(t => Regex.Match(t, @"^(.*?)(\d{1,15})(\.?)$", RegexOptions.Singleline)).ToArray();
        if (parts.All(p => p.Success && p.Groups[1].Value == parts[0].Groups[1].Value && p.Groups[3].Value == parts[0].Groups[3].Value))
        {
            var numbers = parts.Select(p => long.Parse(p.Groups[2].Value, CultureInfo.InvariantCulture)).ToArray();
            var step = numbers.Length == 1 ? 1 : numbers[1] - numbers[0];
            if (!Enumerable.Range(1, numbers.Length - 1).All(i => numbers[i] - numbers[i - 1] == step))
            {
                return null;
            }
            var width = parts[0].Groups[2].Value.StartsWith('0') ? parts[0].Groups[2].Value.Length : 1;
            return i => parts[0].Groups[1].Value + Math.Abs(numbers[0] + i * step).ToString(CultureInfo.InvariantCulture).PadLeft(width, '0') + parts[0].Groups[3].Value;
        }
        return null;

        static double Tidy(double x) => Math.Abs(x) < 1e15 ? (double)Math.Round((decimal)x, 12) : x;
        static string Like(string sample, string word) => sample.Length > 1 && sample.All(c => !char.IsLetter(c) || char.IsUpper(c)) ? word.ToUpper(CultureInfo.CurrentCulture) : char.IsUpper(sample[0]) ? char.ToUpper(word[0], CultureInfo.CurrentCulture) + word[1..] : word;
    }

    private IEnumerable<string[]> Lists()
    {
        foreach (var c in new[] { Book.Culture, CultureInfo.GetCultureInfo("en-US") })
        {
            yield return c.DateTimeFormat.MonthNames[..12];
            yield return [.. c.DateTimeFormat.AbbreviatedMonthNames[..12].Select(m => m)];
            yield return c.DateTimeFormat.DayNames;
            yield return c.DateTimeFormat.AbbreviatedDayNames;
        }
    }

    /// <summary>Dates on the same day of different months ("1 January, 1 February") go on by months.</summary>
    private static (int Step, bool Last)? MonthStep(CellValue[] values)
    {
        var dates = values.Select(v => Serial.Date(v.Number)).ToArray();
        bool last = dates.All(d => d.Year >= 1900 && d.Day == DateTime.DaysInMonth(d.Year, d.Month));
        if (!last && dates.Any(d => d.Day != dates[0].Day) || values.Any(v => v.Number != Math.Floor(v.Number)))
        {
            return null;
        }
        var months = dates.Select(d => d.Year * 12 + d.Month).ToArray();
        var step = months[1] - months[0];
        return step != 0 && Enumerable.Range(1, months.Length - 1).All(i => months[i] - months[i - 1] == step) ? (step, last) : null;
    }

    private static CellValue AddMonths(double serial, int months, bool last)
    {
        var (y, m, d) = Serial.Date(serial);
        var total = y * 12 + m - 1 + months;
        var (ny, nm) = (total / 12, total % 12 + 1);
        return ny is < 1900 or > 9999 ? ErrorCode.Num : Serial.From(ny, nm, last ? DateTime.DaysInMonth(ny, nm) : Math.Min(d, DateTime.DaysInMonth(ny, nm))) ?? serial;
    }

    // ---- Quick sums ----

    /// <summary>The formula the Σ button offers for a cell: the sum of the numbers right above it, or to its left.</summary>
    public string? SumFormula(Sheet sheet, int row, int col, string function = "SUM")
    {
        bool Number(int r, int c) => sheet.ValueAt(r, c).IsNumber;
        Area? area = null;
        var r0 = row - 1;
        while (r0 >= 0 && sheet.ValueAt(r0, col).IsEmpty && row - r0 < 3)
        {
            r0--;
        }
        if (r0 >= 0 && Number(r0, col))
        {
            var top = r0;
            while (top > 0 && Number(top - 1, col))
            {
                top--;
            }
            area = new Area(top, col, row - 1, col);
        }
        else if (col > 0 && Number(row, col - 1))
        {
            var left = col - 1;
            while (left > 0 && Number(row, left - 1))
            {
                left--;
            }
            area = new Area(row, left, row, col - 1);
        }
        if (area is not { } a)
        {
            return null;
        }
        var name = FunctionTable.Find(function, false)!;
        return $"={(Hungarian ? name.Hungarian : name.Name)}({A1.Range(a)})";
    }
}
