// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Editing;

/// <summary>"How much in each category": what is asked about a list.</summary>
/// <param name="GroupBy">The column with the categories (or with days, by month or year).</param>
/// <param name="Unit">For a column of days.</param>
/// <param name="Values">The column added up; null when only the rows are counted.</param>
/// <param name="Kind">Sum, average or count.</param>
public sealed record SummaryPlan(int GroupBy, GroupUnit Unit, int? Values, TotalKind Kind);

/// <summary>One category with its result.</summary>
public sealed record SummaryRow(string Name, CellValue Group, double Result, int Rows);

/// <summary>The results of a selection of cells, as they are asked for most often.</summary>
public sealed record SelectionTotals(int Filled, int Numbers, double Sum, double Min, double Max)
{
    public double Average => Numbers == 0 ? 0 : Sum / Numbers;
}

public sealed partial class Editor
{
    /// <summary>Sum, average and count of the cells; rows a filter hides are left out, as everywhere.</summary>
    public SelectionTotals TotalsOf(Sheet sheet, IReadOnlyList<Area> areas)
    {
        int filled = 0, numbers = 0;
        double sum = 0, rest = 0, min = double.MaxValue, max = double.MinValue;
        var seen = areas.Count > 1 ? new HashSet<long>() : null;
        foreach (var a in areas)
        {
            foreach (var (row, col, v) in Book.Calculator.ValuesIn(sheet, a))
            {
                if (seen?.Add(Sheet.Key(row, col)) == false || sheet.Cells.Props(row).Hidden && sheet.IsFilteredRow(row))
                {
                    continue;
                }
                filled++;
                if (!v.IsNumber)
                {
                    continue;
                }
                numbers++;
                // Added up so that the small ends of many amounts are not lost.
                var y = v.Number - rest;
                var t = sum + y;
                rest = t - sum - y;
                sum = t;
                (min, max) = (Math.Min(min, v.Number), Math.Max(max, v.Number));
            }
        }
        return new SelectionTotals(filled, numbers, sum, numbers == 0 ? 0 : min, numbers == 0 ? 0 : max);
    }

    private sealed class SummaryGroup(string name, CellValue value)
    {
        public string Name { get; } = name;

        public CellValue Value { get; } = value;

        /// <summary>The texts of the cells as they are written.</summary>
        public HashSet<string> Written { get; } = new(StringComparer.Ordinal);

        public List<double> Numbers { get; } = [];

        public int Rows { get; set; }
    }

    private List<SummaryGroup> SummaryGroups(ListPlace list, SummaryPlan plan)
    {
        var (sheet, col) = (list.Sheet, list.Area.Col1 + plan.GroupBy);
        var skip = SubtotalRows(list).ToHashSet();
        var found = new Dictionary<string, SummaryGroup>();
        var filled = Book.Calculator.ValuesIn(sheet, list.Data).Select(v => v.Row).ToHashSet();
        for (var r = list.Data.Row1; r <= list.Data.Row2; r++)
        {
            WorkGuard.Tick();
            if (skip.Contains(r) || !filled.Contains(r))
            {
                continue;
            }
            var (key, name, value) = GroupOf(sheet, r, col, plan.Unit);
            if (key.Length == 0 || key[0] != 'd' || plan.Unit == GroupUnit.Value)
            {
                // Two numbers that only look the same are different for a formula.
                (key, name) = value.IsNumber ? ("n" + value.Number.ToString("R", CultureInfo.InvariantCulture), name)
                    : value.IsError ? ("e", Hungarian ? "(hiba)" : "(error)") : ((value.IsBool ? "b" : "t") + OneSpace(key), name);
            }
            if (!found.TryGetValue(key, out var group))
            {
                found[key] = group = new SummaryGroup(name, value.IsText ? value.Text.Trim() is { Length: > 0 } text ? OneSpace(text) : CellValue.Empty : value);
            }
            group.Rows++;
            group.Written.Add(sheet.ValueAt(r, col) is { IsText: true } t ? t.Text : "");
            if (plan.Values is { } c && sheet.ValueAt(r, list.Area.Col1 + c) is { IsNumber: true } v)
            {
                group.Numbers.Add(v.Number);
            }
        }
        var eval = new Eval(Book, sheet, 0, 0);
        return [.. found.Values.OrderBy(g => g.Value.IsEmpty).ThenBy(g => g.Value, Comparer<CellValue>.Create((x, y) => FunctionTable.SortOrder(eval, x, y, false)))];
    }

    /// <summary>How much there is in each category, worked out at once.</summary>
    public IReadOnlyList<SummaryRow> Summarize(ListPlace list, SummaryPlan plan) => [.. SummaryGroups(list, plan).Select(g => new SummaryRow(g.Name, g.Value,
        plan.Kind switch { TotalKind.Sum => g.Numbers.Sum(), TotalKind.Average => g.Numbers.Count == 0 ? 0 : g.Numbers.Sum() / g.Numbers.Count, _ => g.Rows }, g.Rows))];

    /// <summary>
    /// Puts "how much in each category" on a new sheet, with formulas that look at the list: when an amount changes, so
    /// does the result.
    /// </summary>
    public Sheet AddSummary(ListPlace list, SummaryPlan plan, string sheetName)
    {
        CheckStructure();
        CheckOpen(list.Sheet);
        var groups = list.HasRows ? SummaryGroups(list, plan) : [];
        if (groups.Count == 0)
        {
            throw new EditRefusedException("refused.listEmpty");
        }
        var from = list.Sheet;
        var sheet = new Sheet(Book, FreeName(sheetName)) { SheetId = NextSheetId, Changed = true };
        var table = Book.Tables.FirstOrDefault(t => t.Sheet == from && t.Area.Contains(list.Area) && t.HeaderRows > 0);
        var skip = SubtotalRows(list).Count > 0;
        var counts = plan.Kind is not (TotalKind.Sum or TotalKind.Average);
        using var note = Note(from, list.Area, () => new SummaryStep(RefOf(list, plan.GroupBy), plan.Unit, plan.Values is { } v ? RefOf(list, v) : null, plan.Kind, list.Header, sheetName, sheet.Name));
        Do("undo.summary", sheet, Area.Of(0, 0), () =>
        {
            Book.InsertSheet(Book.Sheets.IndexOf(from) + 1, sheet);
            // The cells of a column of the list, as formulas on the new sheet name them.
            string Cells(int column)
            {
                if (table is not null)
                {
                    return Printer.Print(new TableNode(table.Name, TableItems.Data, table.Columns[list.Area.Col1 + column - table.Area.Col1], table.Columns[list.Area.Col1 + column - table.Area.Col1]), FormulaSyntax.InFile, 0, 0);
                }
                return Printer.SheetPrefix(new SheetSpec(from.Name)) + A1.AbsRange(list.Column(column));
            }
            var keys = Cells(plan.GroupBy);
            var values = plan.Values is { } c ? Cells(c) : keys;
            // Rows of subtotals in the list have the name of no category, but a blank one could be mistaken for theirs.
            string Formula(SummaryGroup g, string cell)
            {
                // To a condition the text "007" is the number 7 as well.
                var alike = g.Value.IsNumber && groups.Exists(o => o.Value.IsText && InputParser.TryNumber(o.Value.Text, Book.Culture, Book.Date1904, out _));
                if (plan.Unit != GroupUnit.Value && g.Value.IsNumber && g.Name.Length > 0 && NumberFormat.For(FormatOf(plan.Unit)).Format(g.Value.Number, Book.Culture, Book.Date1904).Text == g.Name)
                {
                    var next = $"\"<\"&EDATE({cell},{(plan.Unit == GroupUnit.Year ? 12 : 1)})";
                    return plan.Kind switch
                    {
                        TotalKind.Sum => $"SUMIFS({values},{keys},\">=\"&{cell},{keys},{next})",
                        TotalKind.Average => $"IFERROR(AVERAGEIFS({values},{keys},\">=\"&{cell},{keys},{next}),0)",
                        _ => $"COUNTIFS({keys},\">=\"&{cell},{keys},{next})",
                    };
                }
                if (g.Value.IsText ? IsPlainCriterion(g) : g.Value.IsNumber && !alike)
                {
                    return plan.Kind switch
                    {
                        TotalKind.Sum => $"SUMIFS({values},{keys},{cell})",
                        TotalKind.Average => $"IFERROR(AVERAGEIFS({values},{keys},{cell}),0)",
                        _ => $"COUNTIFS({keys},{cell})",
                    };
                }
                // Compared letter by letter: signs that mean something else in a condition, spaces at the ends, empty cells.
                var test = g.Value.IsError ? $"--ISERROR({keys})" : g.Value.IsEmpty ? $"--(TRIM({keys})=\"\")" : g.Value.IsText ? $"--ISTEXT({keys}),--(TRIM({keys})=TRIM({cell}))" : $"--({keys}={cell})";
                return plan.Kind switch
                {
                    TotalKind.Sum => $"SUMPRODUCT({test},{values})",
                    TotalKind.Average => $"IFERROR(SUMPRODUCT({test},{values})/SUMPRODUCT({test},--ISNUMBER({values})),0)",
                    _ => g.Value.IsEmpty ? $"SUMPRODUCT({test},--({Any()}))" : $"SUMPRODUCT({test})",
                };
            }
            // Rows with nothing in them at all are none.
            string Any() => string.Join("+", Enumerable.Range(0, list.Area.Cols).Where(x => x != plan.GroupBy).Select(x => $"({Cells(x)}<>\"\")").DefaultIfEmpty("0")) + ">0";

            var data = list.Data;
            int look(int column) => from.StyleAt(data.Row1, data.Col1 + column);
            var format = counts || plan.Values is null ? "#,##0" : Book.Styles[look(plan.Values.Value)].Format is var f && NumberFormat.For(f) is { IsText: false, IsGeneral: false } ? f : plan.Kind == TotalKind.Average ? "#,##0.00" : "General";
            var head = Book.Styles.With(0, new StyleChange { Bold = true, Fill = 0xD9E2F3, Bottom = new Edge(LineStyle.Thin, null), Wrap = true, VAlign = VAlign.Center });
            var number = Book.Styles.With(0, new StyleChange { Format = format });
            var bold = Book.Styles.With(0, new StyleChange { Bold = true, Top = new Edge(LineStyle.Thin, null) });
            var name = plan.Unit == GroupUnit.Value ? ColumnName(list, plan.GroupBy) : plan.Unit == GroupUnit.Year ? Hungarian ? "Év" : "Year" : Hungarian ? "Hónap" : "Month";
            var what = plan.Values is { } vc ? ColumnName(list, vc) : "";
            Book.Put(sheet, 0, 0, new Cell(name, null, head));
            Book.Put(sheet, 0, 1, new Cell((plan.Kind, Hungarian) switch
            {
                (TotalKind.Sum, true) => what + " összesen",
                (TotalKind.Sum, _) => what + " total",
                (TotalKind.Average, true) => what + " átlaga",
                (TotalKind.Average, _) => what + " average",
                (_, true) => "Sorok száma",
                _ => "Number of rows",
            }, null, Book.Styles.With(head, new StyleChange { HAlign = HAlign.Right })));
            for (var i = 0; i < groups.Count; i++)
            {
                var g = groups[i];
                var row = i + 1;
                var style = plan.Unit != GroupUnit.Value && g.Value.IsNumber ? Book.Styles.With(0, new StyleChange { Format = FormatOf(plan.Unit), HAlign = HAlign.Left })
                    : g.Value.IsNumber ? Book.Styles.With(0, new StyleChange { Format = Book.Styles[look(plan.GroupBy)].Format, HAlign = HAlign.Left }) : 0;
                Book.Put(sheet, row, 0, new Cell(g.Value.IsEmpty || g.Value.IsError ? g.Name : g.Value, null, style));
                var cell = "$A" + (row + 1).ToString(CultureInfo.InvariantCulture);
                Book.Put(sheet, row, 1, new Cell(CellValue.Empty, new Formula(Parser.Parse(Formula(g, cell), FormulaSyntax.InFile, row, 1), null), number));
            }
            var end = groups.Count + 1;
            Book.Put(sheet, end, 0, new Cell(plan.Kind == TotalKind.Average ? Hungarian ? "Átlag az egészben" : "Overall average" : Hungarian ? "Összesen" : "Total", null, bold));
            var all = plan.Kind == TotalKind.Average ? $"IFERROR({(skip ? "SUBTOTAL(1," : "AVERAGE(")}{values}),0)" : $"SUM(B2:B{end})";
            Book.Put(sheet, end, 1, new Cell(CellValue.Empty, new Formula(Parser.Parse(all, FormulaSyntax.InFile, end, 1), null), Book.Styles.With(bold, new StyleChange { Format = format })));
            Book.PutColumns(sheet, 0, 0, x => x with { Width = Math.Clamp(groups.Max(g => g.Name.Length) + 4, 18, 50), CustomWidth = true });
            Book.PutColumns(sheet, 1, 1, x => x with { Width = 20, CustomWidth = true });
        });
        return sheet;
    }

    /// <summary>What TRIM makes of a text: single spaces between the words.</summary>
    private static string OneSpace(string text) => text.Contains("  ", StringComparison.Ordinal) ? string.Join(' ', text.Split(' ', StringSplitOptions.RemoveEmptyEntries)) : text;

    /// <summary>Whether a category can be named in a condition as it is.</summary>
    private bool IsPlainCriterion(SummaryGroup g)
    {
        var text = g.Value.Text;
        return text.Length > 0 && text[0] is not ('=' or '<' or '>') && text.IndexOfAny(['*', '?', '~']) < 0 && text.Length < 250
            && g.Written.All(w => w == OneSpace(w.Trim())) && !InputParser.TryNumber(text, Book.Culture, Book.Date1904, out _) && !InputParser.Parse(text, Book.Culture, Book.Date1904).Value.IsBool;
    }
}
