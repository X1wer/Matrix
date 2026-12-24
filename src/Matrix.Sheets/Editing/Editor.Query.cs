// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Common.Forms;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Editing;

/// <summary>"Show those where…": the rows of a table that meet some conditions, with columns of the tables it refers to.</summary>
public sealed partial class Editor
{
    /// <summary>Where the values of a column of a question stand; null when a row refers to nothing there is.</summary>
    private sealed record AskedColumn(TableInfo Table, int Column, Func<int, int> RowOf)
    {
        public int Col => Table.Area.Col1 + Column;

        public CellValue At(int row) => RowOf(row) is >= 0 and var r ? Table.Sheet.ValueAt(r, Col) : CellValue.Empty;
    }

    private AskedColumn Asked(TableInfo table, QueryField field, Dictionary<string, Func<int, int>> ways)
    {
        if (field.Through.Length == 0)
        {
            return table.ColumnIndex(field.Column) is >= 0 and var own ? new AskedColumn(table, own, r => r) : throw new EditRefusedException("refused.macroColumn", field.Column);
        }
        var through = table.ColumnIndex(field.Through);
        var link = through < 0 ? null : Book.Relations.From(table, through);
        if (link is null || link.Parent.ColumnIndex(field.Column) is not (>= 0 and var column))
        {
            throw new EditRefusedException(link is null ? "refused.queryLink" : "refused.macroColumn", link is null ? field.Through : field.Column);
        }
        if (!ways.TryGetValue(field.Through.ToUpperInvariant(), out var way))
        {
            // The first row counts when something stands there twice.
            var rows = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var keys = ColumnArea(link.Parent, link.ParentColumn);
            for (var r = keys.Row1; r <= keys.Row2; r++)
            {
                if (KeyColumn.KeyOf(link.Parent.Sheet.ValueAt(r, keys.Col1)) is { } key)
                {
                    rows.TryAdd(key, r);
                }
            }
            var col = table.Area.Col1 + through;
            ways[field.Through.ToUpperInvariant()] = way = row => KeyColumn.KeyOf(table.Sheet.ValueAt(row, col)) is { } key && rows.TryGetValue(key, out var r) ? r : -1;
        }
        return new AskedColumn(link.Parent, column, way);
    }

    /// <summary>The rows of the sheet that are meant, in order; rows with nothing in them never are.</summary>
    public IReadOnlyList<int> Ask(TableInfo table, RecordQuery query) => Ask(table, query, []);

    private List<int> Ask(TableInfo table, RecordQuery query, Dictionary<string, Func<int, int>> ways)
    {
        var eval = new Eval(Book, table.Sheet, 0, 0);
        var tests = query.Conditions.Select(c => TestOf(eval, Asked(table, c.Field, ways), c)).ToList();
        var rows = new List<int>();
        for (var r = table.DataArea.Row1; r <= table.DataArea.Row2; r++)
        {
            if (!table.IsBlankRow(r) && (tests.Count == 0 || (query.IsAny ? tests.Exists(t => t(r)) : tests.TrueForAll(t => t(r)))))
            {
                rows.Add(r);
            }
        }
        return rows;
    }

    private Func<int, bool> TestOf(Eval eval, AskedColumn at, QueryCondition c)
    {
        static bool Blank(CellValue v) => v.IsEmpty || v.IsText && v.Text.Trim().Length == 0;
        var text = c.Value.Trim();
        var close = Close(text);
        static string Close(string shown) => string.Concat(shown.Where(x => !char.IsWhiteSpace(x)));
        // What is seen is compared: "1950.03" is in 1950. 03. 04., and "12500" in 12 500 Ft; nobody types the spaces.
        bool Sees(int row, Func<string, string, bool> how)
        {
            var r = at.RowOf(row);
            var v = r < 0 ? CellValue.Empty : at.Table.Sheet.ValueAt(r, at.Col);
            return v.IsText ? how(v.Text.Trim(), text) : v.IsEmpty ? how("", text) : how(Close(Shown(at.Table.Sheet, r, at.Col)), close);
        }
        switch (c.Test)
        {
            case QueryTest.Empty:
                return r => Blank(at.At(r));
            case QueryTest.Filled:
                return r => !Blank(at.At(r));
            case QueryTest.Begins:
                return r => Sees(r, (a, b) => a.StartsWith(b, StringComparison.OrdinalIgnoreCase));
            case QueryTest.Ends:
                return r => Sees(r, (a, b) => a.EndsWith(b, StringComparison.OrdinalIgnoreCase));
            case QueryTest.Contains:
                return r => Sees(r, (a, b) => a.Contains(b, StringComparison.OrdinalIgnoreCase));
            case QueryTest.Lacks:
                return r => !Sees(r, (a, b) => a.Contains(b, StringComparison.OrdinalIgnoreCase));
        }
        var sign = c.Test switch { QueryTest.Equal => "=", QueryTest.NotEqual => "<>", QueryTest.Greater => ">", QueryTest.AtLeast => ">=", QueryTest.Less => "<", _ => "<=" };
        // Stars and question marks mean themselves.
        var plain = c.Test is QueryTest.Equal or QueryTest.NotEqual ? text.Replace("~", "~~", StringComparison.Ordinal).Replace("*", "~*", StringComparison.Ordinal).Replace("?", "~?", StringComparison.Ordinal) : text;
        var criterion = new Criterion(eval, sign + plain);
        return r => at.At(r) is var v && criterion.Matches(v.IsText ? v.Text.Trim() : v);
    }

    /// <summary>
    /// Puts the answer to a question on a new sheet, as a table of its own with a line above it that says what was asked. It is
    /// what was true at that moment: it does not change with the table.
    /// </summary>
    /// <param name="table">The table that is asked.</param>
    /// <param name="query">The question; at least one column is to be seen.</param>
    /// <param name="sheetName">What the new sheet is called.</param>
    /// <param name="title">The question in words.</param>
    public Sheet AddQuery(TableInfo table, RecordQuery query, string sheetName, string title)
    {
        CheckStructure();
        if (query.Fields.Count == 0)
        {
            throw new EditRefusedException("refused.queryColumns");
        }
        var ways = new Dictionary<string, Func<int, int>>();
        var columns = query.Fields.Select(f => Asked(table, f, ways)).ToList();
        var rows = Ask(table, query, ways);
        if (rows.Count == 0)
        {
            throw new EditRefusedException("refused.queryNone");
        }
        var from = table.Sheet;
        var sheet = new Sheet(Book, FreeName(sheetName)) { SheetId = NextSheetId, Changed = true };
        using var note = Note(from, table.Area, () => new QueryStep(query, sheetName, title, sheet.Name));
        Do("undo.query", sheet, Area.Of(0, 0), () =>
        {
            const int head = 2;
            Book.InsertSheet(Book.Sheets.IndexOf(from) + 1, sheet);
            Book.Put(sheet, 0, 0, new Cell(title, null, Book.Styles.With(0, new StyleChange { Bold = true })));
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var c = 0; c < columns.Count; c++)
            {
                var (at, field) = (columns[c], query.Fields[c]);
                var name = at.Table.Columns[at.Column];
                // Two tables may both have a column "Name"; the same column may be wanted twice.
                for (var n = 1; !names.Add(name); n++)
                {
                    name = at.Table.Columns[at.Column] + (field.Through.Length == 0 ? "" : $" ({at.Table.Name})") + (n > 1 || field.Through.Length == 0 ? $" {n + 1}" : "");
                }
                Book.Put(sheet, head, c, new Cell(name, null, Book.Styles.With(0, new StyleChange { Bold = true, Wrap = true, VAlign = VAlign.Center })));
                for (var i = 0; i < rows.Count; i++)
                {
                    if (at.RowOf(rows[i]) is >= 0 and var r && at.Table.Sheet.ValueAt(r, at.Col) is { IsEmpty: false } v)
                    {
                        Book.Put(sheet, head + 1 + i, c, new Cell(v, null, at.Table.Sheet.StyleAt(r, at.Col)));
                    }
                }
                CopyWidths(at.Table.Sheet, ColumnArea(at.Table, at.Column), sheet, c);
            }
            MakeTable(sheet, new Area(head, 0, head + rows.Count, columns.Count - 1), true);
        });
        return sheet;
    }
}
