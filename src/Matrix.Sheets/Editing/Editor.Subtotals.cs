// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Editing;

/// <summary>Rows of subtotals the user asks for.</summary>
/// <param name="GroupBy">The column (counted from the first one of the list) whose equal values make a group.</param>
/// <param name="Kind">What is worked out for each group.</param>
/// <param name="Columns">The columns it is worked out in.</param>
public sealed record SubtotalPlan(int GroupBy, TotalKind Kind, IReadOnlyList<int> Columns)
{
    public GroupUnit Unit { get; init; }

    /// <summary>The list is put in order first, so that each group is in one place.</summary>
    public bool Sort { get; init; } = true;
}

/// <summary>What came of it.</summary>
/// <param name="Groups">How many groups there are.</param>
/// <param name="List">The list with its new rows.</param>
/// <param name="Doubled">A formula that adds these rows up as well, and so counts everything twice.</param>
public sealed record SubtotalResult(int Groups, ListPlace List, (Sheet Sheet, CellPos At)? Doubled);

public sealed partial class Editor
{
    private static readonly (TotalKind Kind, int Number)[] SubtotalNumbers = [(TotalKind.Sum, 9), (TotalKind.Average, 1), (TotalKind.CountNumbers, 2), (TotalKind.Count, 3), (TotalKind.Max, 4), (TotalKind.Min, 5)];

    /// <summary>What subtotals can show.</summary>
    public static IReadOnlyList<TotalKind> SubtotalKinds { get; } = [TotalKind.Sum, TotalKind.Average, TotalKind.Count, TotalKind.Max, TotalKind.Min];

    private string SubtotalName(TotalKind kind, string? group) => (kind, Hungarian) switch
    {
        (TotalKind.Average, true) => group is null ? "Átlag az egészben" : group + " – átlag",
        (TotalKind.Average, _) => group is null ? "Overall average" : group + " – average",
        (TotalKind.Count or TotalKind.CountNumbers, true) => group is null ? "Darab összesen" : group + " – darab",
        (TotalKind.Count or TotalKind.CountNumbers, _) => group is null ? "Overall count" : group + " – count",
        (TotalKind.Max, true) => group is null ? "Legnagyobb az egészben" : group + " – legnagyobb",
        (TotalKind.Max, _) => group is null ? "Overall maximum" : group + " – maximum",
        (TotalKind.Min, true) => group is null ? "Legkisebb az egészben" : group + " – legkisebb",
        (TotalKind.Min, _) => group is null ? "Overall minimum" : group + " – minimum",
        (_, true) => group is null ? "Végösszeg" : group + " összesen",
        _ => group is null ? "Grand total" : group + " total",
    };

    /// <summary>The rows of a list that hold subtotals (Excel's own as well): in them the rows above are worked out with SUBTOTAL.</summary>
    public IReadOnlyList<int> SubtotalRows(ListPlace list)
    {
        var rows = new SortedSet<int>();
        foreach (var (row, col, cell) in list.Sheet.Cells.In(list.Data))
        {
            WorkGuard.Tick();
            if (cell.Formula?.Tree is CallNode { Name: "SUBTOTAL", Args: [_, AreaNode { Sheet: null } a] } && a.At(row, col) is { } sum && sum.Col1 == col && sum.Col2 == col && sum.Row2 < row && sum.Row1 >= list.Data.Row1)
            {
                rows.Add(row);
            }
        }
        return [.. rows];
    }

    /// <summary>Whether the rows of each group already stand together.</summary>
    public bool IsGrouped(ListPlace list, int column, GroupUnit unit)
    {
        var before = SubtotalRows(list).ToHashSet();
        var seen = new HashSet<string>();
        string? last = null;
        for (var r = list.Data.Row1; r <= list.Data.Row2; r++)
        {
            WorkGuard.Tick();
            if (before.Contains(r))
            {
                continue;
            }
            var key = GroupOf(list.Sheet, r, list.Area.Col1 + column, unit).Key;
            if (key != last && !seen.Add(key))
            {
                return false;
            }
            last = key;
        }
        return true;
    }

    /// <summary>
    /// Puts a row under every group of a list that sums it up, and one for everything at the end; the groups can be folded
    /// up. Subtotals that are there already are replaced.
    /// </summary>
    public SubtotalResult AddSubtotals(ListPlace list, SubtotalPlan plan)
    {
        var sheet = list.Sheet;
        CheckSubtotals(list);
        if (plan.Columns.Count == 0 || plan.Columns.Contains(plan.GroupBy))
        {
            throw new EditRefusedException("refused.subtotalColumns");
        }
        if (Book.Tables.FirstOrDefault(t => t.Sheet == sheet && t.Area.Row1 <= list.Area.Row2 && t.Area.Row2 > list.Area.Row1) is { } beside)
        {
            throw new EditRefusedException("refused.subtotalBeside", beside.Name);
        }
        SubtotalResult? result = null;
        var asked = list;
        using var note = Note(sheet, list.Area, () => new SubtotalsStep(RefOf(asked, plan.GroupBy), plan.Unit, plan.Kind, [.. plan.Columns.Select(c => RefOf(asked, c))], plan.Sort, asked.Header));
        Do("undo.subtotal", sheet, list.Area, () =>
        {
            list = WithoutSubtotals(list);
            if (plan.Sort && !IsGrouped(list, plan.GroupBy, plan.Unit))
            {
                Sort(sheet, list.Area, [new SortKey(plan.GroupBy, false)], list.Header);
            }
            Book.Settle();
            var groups = new List<(int First, int Last, string Name)>();
            string? last = null;
            for (var r = list.Data.Row1; r <= list.Data.Row2; r++)
            {
                WorkGuard.Tick();
                var (key, name, _) = GroupOf(sheet, r, list.Area.Col1 + plan.GroupBy, plan.Unit);
                if (key == last)
                {
                    groups[^1] = groups[^1] with { Last = r };
                }
                else
                {
                    groups.Add((r, r, name));
                }
                last = key;
            }
            var deepest = sheet.RowOutline.Groups.Where(g => g.First <= list.Data.Row2 && g.Last >= list.Data.Row1).Select(g => g.Level).DefaultIfEmpty(0).Max();
            if (deepest + 2 > Outline.MaxLevel)
            {
                throw new EditRefusedException("refused.outlineDeep");
            }
            SummaryBelow(sheet);
            var data = list.Data;
            List<int> places = [.. groups.Select(g => g.Last + 1), data.Row2 + 1];
            Restructure(new StructureEdit(sheet, true, places[0], places.Count) { Each = places }, "undo.subtotal");

            var number = SubtotalNumbers.First(x => x.Kind == plan.Kind).Number;
            var styles = plan.Columns.Append(plan.GroupBy).ToDictionary(c => c, c => SubtotalStyle(sheet, data.Row1, data.Col1 + c, plan.Kind, c == plan.GroupBy));
            void Row(int row, int from, string name, int level)
            {
                for (var c = 0; c < list.Area.Cols; c++)
                {
                    var col = data.Col1 + c;
                    if (c == plan.GroupBy)
                    {
                        Book.Put(sheet, row, col, new Cell(name, null, styles[c]));
                    }
                    else if (plan.Columns.Contains(c))
                    {
                        var area = new Area(from, col, row - 1, col);
                        var call = new CallNode("SUBTOTAL", [new NumberNode(number), AreaNode.From(null, area, area.IsSingle ? AreaShape.Cell : AreaShape.Range, default, row, col)]) { Function = FunctionTable.Find("SUBTOTAL", false) };
                        Book.Put(sheet, row, col, new Cell(CellValue.Empty, new Formula(call, null), styles[c]));
                    }
                    else
                    {
                        Book.Put(sheet, row, col, new Cell(CellValue.Empty, null, SubtotalStyle(sheet, data.Row1, col, plan.Kind, true)));
                    }
                }
                if (level > 0)
                {
                    Book.PutRow(sheet, row, sheet.Cells.Props(row) with { Outline = level });
                }
            }
            for (var i = 0; i < groups.Count; i++)
            {
                var (first, end, name) = groups[i];
                for (var r = first + i; r <= end + i; r++)
                {
                    var p = sheet.Cells.Props(r);
                    Book.PutRow(sheet, r, p with { Outline = p.Outline + 2 });
                }
                Row(end + i + 1, first + i, SubtotalName(plan.Kind, name), 1);
            }
            var all = data.Row2 + places.Count;
            Row(all, data.Row1, SubtotalName(plan.Kind, null), 0);
            var now = list with { Area = list.Area with { Row2 = all } };
            result = new SubtotalResult(groups.Count, now, Doubling(now, places, plan));
        });
        return result!;
    }

    private void CheckSubtotals(ListPlace list)
    {
        var sheet = list.Sheet;
        CheckOpen(sheet);
        if (Book.Tables.FirstOrDefault(t => t.Sheet == sheet && t.Area.Overlaps(list.Area)) is { } table)
        {
            throw new EditRefusedException("refused.subtotalTable", table.Name);
        }
        if (!list.HasRows || !Book.Calculator.ValuesIn(sheet, list.Data).Any())
        {
            throw new EditRefusedException("refused.listEmpty");
        }
        if (sheet.Merges.Any(m => m.Overlaps(list.Area)))
        {
            throw new EditRefusedException("refused.listMerged");
        }
        CheckAllShown(list);
    }

    /// <summary>The look of a subtotal: the numbers as in the list, in bold, with a line above.</summary>
    private int SubtotalStyle(Sheet sheet, int row, int col, TotalKind kind, bool text)
    {
        var style = sheet.StyleAt(row, col);
        var format = text || kind is TotalKind.Count or TotalKind.CountNumbers ? "General" : Book.Styles[style].Format;
        return Book.Styles.With(style, new StyleChange { Bold = true, Fill = -1, Format = Formats.NumberFormat.For(format).IsText ? "General" : format, Top = new Edge(LineStyle.Thin, null), Wrap = false, QuotePrefix = false });
    }

    /// <summary>A formula that adds up a column of the list, next to it or in it, now adds up the subtotals, too.</summary>
    private (Sheet, CellPos)? Doubling(ListPlace list, List<int> places, SubtotalPlan plan)
    {
        if (plan.Kind != TotalKind.Sum)
        {
            return null;
        }
        var rows = places.Select((p, i) => p + i).ToList();
        var columns = plan.Columns.Select(c => list.Area.Col1 + c).ToHashSet();
        foreach (var s in Book.Sheets.Where(s => s.IsWorksheet))
        {
            foreach (var (r, c, cell) in s.Cells.In(Area.Whole))
            {
                WorkGuard.Tick();
                if (cell.Formula?.Tree is { } tree && Rewriter.Any(tree, n => n is CallNode { Name: "SUM" or "SUMIF" or "SUMIFS" or "SUMPRODUCT" } f && f.Args.Any(x => x is AreaNode a
                    && (a.Sheet is null ? s : a.Sheet.Book is null ? Book.FindSheet(a.Sheet.Name) : null) == list.Sheet && a.At(r, c) is { } area && columns.Any(col => col >= area.Col1 && col <= area.Col2) && rows.Exists(row => row >= area.Row1 && row <= area.Row2))))
                {
                    return (s, new CellPos(r, c));
                }
            }
        }
        return null;
    }

    /// <summary>Takes the rows of subtotals out again; what is left is the list as it was.</summary>
    public ListPlace RemoveSubtotals(ListPlace list)
    {
        CheckSubtotals(list);
        if (SubtotalRows(list).Count == 0)
        {
            throw new EditRefusedException("refused.noSubtotals");
        }
        var header = list.Header;
        using var note = Note(list.Sheet, list.Area, () => new RemoveSubtotalsStep(header));
        Do("undo.subtotalRemove", list.Sheet, list.Area, () => list = WithoutSubtotals(list));
        return list;
    }

    private ListPlace WithoutSubtotals(ListPlace list)
    {
        var rows = SubtotalRows(list);
        if (rows.Count == 0)
        {
            return list;
        }
        var sheet = list.Sheet;
        foreach (var row in rows)
        {
            // Whole rows go: something the user has put beside the list must not go with them.
            if (sheet.Cells.In(new Area(row, 0, row, A1.MaxCols - 1)).FirstOrDefault(c => !c.Cell.IsBlank && !list.Area.Contains(c.Row, c.Col)) is { Cell: not null } other)
            {
                throw new EditRefusedException("refused.subtotalOther", A1.Cell(other.Row, other.Col));
            }
        }
        var before = sheet.RowOutline;
        var inner = before.Groups.Where(g => g.First >= list.Data.Row1 && g.Last <= list.Data.Row2 && rows.Contains(g.Summary)).ToList();
        var gone = rows.ToHashSet();
        var around = new GroupsAround(inner);
        for (var r = list.Data.Row1; r <= list.Data.Row2; r++)
        {
            WorkGuard.Tick();
            // Each subtotal sums up one group: as many are taken from a row as there are subtotals for it, and one the user has made stays.
            if (!gone.Contains(r) && around.At(r) is { Count: > 0 } groups)
            {
                var p = sheet.Cells.Props(r);
                Book.PutRow(sheet, r, p with { Outline = Math.Max(0, p.Outline - groups.Select(g => g.Summary).Distinct().Count()), Hidden = p.Hidden && !groups.Exists(g => g.IsFolded) });
            }
        }
        Restructure(new StructureEdit(sheet, true, rows[0], -rows.Count) { Each = rows }, "undo.subtotalRemove");
        Book.Settle();
        return list with { Area = list.Area with { Row2 = list.Area.Row2 - rows.Count } };
    }
}
