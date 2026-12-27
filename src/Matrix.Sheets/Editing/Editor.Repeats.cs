// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Editing;

/// <summary>Rows of a list that say the same in the columns looked at. In each group the first one is the original.</summary>
public sealed record Repeats(ListPlace List, IReadOnlyList<int> Columns, IReadOnlyList<IReadOnlyList<int>> Groups)
{
    /// <summary>The rows that say something again.</summary>
    public IReadOnlyList<int> Extra { get; } = [.. Groups.SelectMany(g => g.Skip(1)).Order()];
}

public sealed partial class Editor
{
    /// <summary>
    /// Finds the rows that say the same as another one in the given columns (none given: in all of them). Capitals and
    /// spaces at the ends make no difference; rows with nothing in these columns are left out.
    /// </summary>
    public Repeats FindRepeats(ListPlace list, IReadOnlyList<int> columns)
    {
        if (columns.Count == 0)
        {
            columns = [.. Enumerable.Range(0, list.Area.Cols)];
        }
        var sheet = list.Sheet;
        var found = new Dictionary<string, List<int>>();
        var skip = SubtotalRows(list).ToHashSet();
        var sb = new StringBuilder();
        var rows = Book.Calculator.ValuesIn(sheet, list.Data).GroupBy(v => v.Row);
        foreach (var row in rows)
        {
            WorkGuard.Tick();
            if (skip.Contains(row.Key))
            {
                continue;
            }
            sb.Clear();
            var values = row.ToDictionary(v => v.Col - list.Area.Col1, v => v.Value);
            var filled = false;
            foreach (var c in columns)
            {
                var v = values.GetValueOrDefault(c);
                var text = v.Kind switch
                {
                    ValueKind.Number => "n" + v.Number.ToString("G15", CultureInfo.InvariantCulture),
                    ValueKind.Text => v.Text.Trim() is { Length: > 0 } t ? "t" + t.ToUpper(Book.Culture) : "",
                    ValueKind.Empty => "",
                    _ => "x" + v,
                };
                filled |= text.Length > 0;
                sb.Append(text.Length).Append(':').Append(text);
            }
            if (!filled)
            {
                continue;
            }
            var key = sb.ToString();
            if (!found.TryGetValue(key, out var same))
            {
                found[key] = same = [];
            }
            same.Add(row.Key);
        }
        return new Repeats(list, columns, [.. found.Values.Where(g => g.Count > 1).OrderBy(g => g[0])]);
    }

    /// <summary>Takes out the rows that say something again; of each group the first one stays. Returns how many went.</summary>
    public int RemoveRepeats(Repeats repeats)
    {
        var (list, rows) = (repeats.List, repeats.Extra);
        var sheet = list.Sheet;
        using var note = Note(sheet, list.Area, () => new RemoveRepeatsStep([.. repeats.Columns.Select(c => RefOf(list, c))], list.Header));
        CheckOpen(sheet);
        CheckPivots(sheet, list.Area);
        CheckAllShown(list);
        if (rows.Count == 0)
        {
            note?.Keep();
            return 0;
        }
        if (SubtotalRows(list).Count > 0)
        {
            throw new EditRefusedException("refused.hasSubtotals");
        }
        if (sheet.Merges.Any(m => m.Overlaps(list.Area)))
        {
            throw new EditRefusedException("refused.listMerged");
        }
        var table = Book.Tables.FirstOrDefault(t => t.Sheet == sheet && t.Area.Overlaps(list.Area));
        if (table is not null)
        {
            CheckTable(table);
            if (!table.Area.Contains(list.Area))
            {
                throw new EditRefusedException("refused.tableOverlap", table.Name);
            }
        }
        Do("undo.repeats", sheet, list.Area, () =>
        {
            StructureEdit edit;
            try
            {
                edit = RowEdit(sheet, table?.Area ?? list.Area, rows[0], -rows.Count);
            }
            catch (EditRefusedException e) when (e.Key == "refused.tableBeside" && table is null)
            {
                throw new EditRefusedException("refused.listBeside");
            }
            Restructure(edit with { Each = rows }, "undo.repeats");
        });
        return rows.Count;
    }

    /// <summary>Puts the list on a new sheet with every row only once; the list itself stays as it is.</summary>
    public Sheet CopyWithoutRepeats(Repeats repeats, string sheetName)
    {
        CheckStructure();
        var (list, extra) = (repeats.List, repeats.Extra.ToHashSet());
        var from = list.Sheet;
        var sheet = new Sheet(Book, FreeName(sheetName)) { SheetId = NextSheetId, Changed = true };
        using var note = Note(from, list.Area, () => new CopyUniqueStep([.. repeats.Columns.Select(c => RefOf(list, c))], list.Header, sheetName, sheet.Name));
        Do("undo.repeatsCopy", sheet, Area.Of(0, 0), () =>
        {
            Book.InsertSheet(Book.Sheets.IndexOf(from) + 1, sheet);
            var to = 0;
            for (var r = list.Area.Row1; r <= list.Area.Row2; r++)
            {
                WorkGuard.Tick();
                if (extra.Contains(r))
                {
                    continue;
                }
                for (var c = 0; c < list.Area.Cols; c++)
                {
                    var (row, col) = (r, list.Area.Col1 + c);
                    var style = from.StyleAt(row, col);
                    if (from.TableLooks.At(row, col) is { } look && r == list.Area.Row1 && list.Header)
                    {
                        // The header of a table gets its look from the table, which stays behind.
                        style = Book.Styles.With(style, new StyleChange { Bold = true, Fill = look.Fill, Color = look.Color });
                    }
                    if (from.ValueAt(row, col) is var v && (!v.IsEmpty || style != 0))
                    {
                        Book.Put(sheet, to, c, new Cell(v, null, style, from.Cells.Get(row, col) is { Formula: null, Extra.Rich: { } rich } ? new CellExtra { Rich = rich } : null));
                    }
                }
                to++;
            }
            CopyWidths(from, list.Area, sheet, 0);
        });
        return sheet;
    }

    /// <summary>The columns of a copy are as wide as those they came from.</summary>
    private void CopyWidths(Sheet from, Area area, Sheet to, int col)
    {
        for (var c = area.Col1; c <= area.Col2; c++)
        {
            if (from.ColumnAt(c) is { Width: { } width })
            {
                Book.PutColumns(to, col + c - area.Col1, col + c - area.Col1, x => x with { Width = width, CustomWidth = true });
            }
        }
    }

    /// <summary>The name, or with a number behind it when there is such a sheet already.</summary>
    private string FreeName(string name)
    {
        name = name.Length > 26 ? name[..26].TrimEnd() : name;
        for (var i = 1; ; i++)
        {
            var free = i == 1 ? name : $"{name} ({i})";
            var problem = SheetNameProblem(Book, free, null);
            if (problem != "refused.sheetExists")
            {
                return problem is null ? free : FreeSheetName(Hungarian ? "Munka" : "Sheet");
            }
        }
    }
}
