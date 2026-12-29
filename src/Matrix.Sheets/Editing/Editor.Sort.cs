// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Matrix.Sheets.Pivots;

namespace Matrix.Sheets.Editing;

/// <summary>What is looked at when sorting: what stands in the cells, or their colour.</summary>
public enum SortOn { Values, Fill, Text }

/// <summary>A column to sort by, counted from the first column of the sorted area (a row, when its columns are put in order).</summary>
public readonly record struct SortKey(int Column, bool Descending)
{
    public SortOn On { get; init; }

    /// <summary>When sorting by colours: the one that comes first (last, when descending); null for cells without a colour.</summary>
    public Rgb? Color { get; init; }

    /// <summary>An order of one's own: "small, medium, large". What is not in it comes behind it in the usual order.</summary>
    public IReadOnlyList<string>? Order { get; init; }

    /// <summary>Small letters come before large ones.</summary>
    public bool MatchCase { get; init; }

    /// <summary>Texts that look like numbers count as numbers.</summary>
    public bool TextAsNumbers { get; init; }
}

public sealed partial class Editor
{
    /// <summary>The block of filled cells around a cell, as sorting and filtering take it when nothing else is selected.</summary>
    public Area Region(Sheet sheet, Area start)
    {
        if (Book.TableAt(sheet, start.Row1, start.Col1) is { } table)
        {
            return table.Area with { Row2 = table.Area.Row2 - table.TotalsRows };
        }
        var used = sheet.UsedArea;
        var a = start.IsWholeCols || start.IsWholeRows ? start.Intersect(used) ?? Area.Of(0, 0) : start;
        bool Any(Area x) => x.Row1 >= 0 && x.Col1 >= 0 && x.Row2 < A1.MaxRows && x.Col2 < A1.MaxCols && Book.Calculator.AnyIn(sheet, x);
        while (true)
        {
            var old = a;
            // As far as it goes in each direction in turn, corners included; the result is the same in any order.
            while (a.Row1 > 0 && Any(new Area(a.Row1 - 1, Math.Max(0, a.Col1 - 1), a.Row1 - 1, Math.Min(A1.MaxCols - 1, a.Col2 + 1))))
            {
                a = a with { Row1 = a.Row1 - 1 };
            }
            while (a.Row2 < used.Row2 && Any(new Area(a.Row2 + 1, Math.Max(0, a.Col1 - 1), a.Row2 + 1, Math.Min(A1.MaxCols - 1, a.Col2 + 1))))
            {
                a = a with { Row2 = a.Row2 + 1 };
            }
            while (a.Col1 > 0 && Any(new Area(Math.Max(0, a.Row1 - 1), a.Col1 - 1, Math.Min(A1.MaxRows - 1, a.Row2 + 1), a.Col1 - 1)))
            {
                a = a with { Col1 = a.Col1 - 1 };
            }
            while (a.Col2 < used.Col2 && Any(new Area(Math.Max(0, a.Row1 - 1), a.Col2 + 1, Math.Min(A1.MaxRows - 1, a.Row2 + 1), a.Col2 + 1)))
            {
                a = a with { Col2 = a.Col2 + 1 };
            }
            if (a == old)
            {
                // Empty edges the search started from are left out.
                while (a.Rows > 1 && !Any(a with { Row2 = a.Row1 }))
                {
                    a = a with { Row1 = a.Row1 + 1 };
                }
                while (a.Cols > 1 && !Any(a with { Col2 = a.Col1 }))
                {
                    a = a with { Col1 = a.Col1 + 1 };
                }
                return a;
            }
        }
    }

    /// <summary>Whether the first row of an area looks like a header: texts above something else, or a different look.</summary>
    public bool LooksLikeHeader(Sheet sheet, Area a)
    {
        if (Book.Tables.Any(t => t.Sheet == sheet && t.HeaderRows > 0 && t.Area.Row1 == a.Row1 && t.Area.Overlaps(a)))
        {
            return true;
        }
        if (a.Rows < 2)
        {
            return false;
        }
        int texts = 0, filled = 0, differs = 0, looks = 0;
        for (var c = a.Col1; c <= Math.Min(a.Col2, a.Col1 + 100); c++)
        {
            CellValue first = sheet.ValueAt(a.Row1, c), second = sheet.ValueAt(a.Row1 + 1, c);
            filled += first.IsEmpty ? 0 : 1;
            texts += first.IsText ? 1 : 0;
            differs += first.IsText && !second.IsText && !second.IsEmpty ? 1 : 0;
            CellStyle x = Book.Styles[sheet.StyleAt(a.Row1, c)], y = Book.Styles[sheet.StyleAt(a.Row1 + 1, c)];
            looks += x.Bold != y.Bold || x.Fill != y.Fill ? 1 : 0;
        }
        return texts > 0 && texts == filled && (differs > 0 || looks > 0);
    }

    /// <summary>Puts the rows of an area in order, or its columns.</summary>
    /// <param name="sheet">The sheet.</param>
    /// <param name="area">The area.</param>
    /// <param name="keys">What to go by.</param>
    /// <param name="header">The first row (or column) stays where it is.</param>
    /// <param name="across">The columns are sorted, by what stands in some rows.</param>
    public void Sort(Sheet sheet, Area area, IReadOnlyList<SortKey> keys, bool header, bool across = false)
    {
        if (area.IsWholeCols || area.IsWholeRows)
        {
            area = area.Intersect(sheet.UsedArea) ?? Area.Of(0, 0);
        }
        var data = !header ? area : across ? area with { Col1 = area.Col1 + 1 } : area with { Row1 = area.Row1 + 1 };
        if ((across ? data.Cols : data.Rows) < 2 || keys.Count == 0)
        {
            return;
        }
        using var note = Note(sheet, area, () => new SortStep([.. keys.Select(k => new SortBy(across ? new ColumnRef(k.Column, null) : RefOf(new ListPlace(sheet, area, header), k.Column), k.Descending)
        {
            On = k.On == SortOn.Values ? null : k.On, Color = k.Color, Order = k.Order, MatchCase = k.MatchCase ? true : null, TextAsNumbers = k.TextAsNumbers ? true : null,
        })], header) { Across = across ? true : null });
        CheckMay(sheet, Permissions.Sort);
        CheckCells(sheet, data);
        if (across && Book.Tables.FirstOrDefault(t => t.Sheet == sheet && t.Area.Overlaps(data)) is { } table)
        {
            // Its columns have names, formats and formulas of their own.
            throw new EditRefusedException("refused.sortAcrossTable", table.Name);
        }
        if (!across && SubtotalRows(new ListPlace(sheet, area, header)).Count > 0)
        {
            throw new EditRefusedException("refused.hasSubtotals");
        }
        if (sheet.Merges.Any(m => m.Overlaps(data)))
        {
            throw new EditRefusedException("refused.sortMerged");
        }
        if (ArraysIn(sheet, data).Any(f => f.ArrayArea is { IsSingle: false }) || sheet.Spills.Any(s => data.Contains((int)(s.Key >> 14), (int)(s.Key & 16383))))
        {
            throw new EditRefusedException("refused.sortArray");
        }
        if (PivotAreas(sheet).Where(p => p.Overlaps(data)).Take(1).ToList() is [var pivot])
        {
            throw new EditRefusedException("refused.pivot", A1.Range(pivot));
        }
        if (sheet.Cells.In(data).FirstOrDefault(c => c.Cell.Formula is { Tree: null } f && f.FileText(c.Row, c.Col) is var text && (text.Length == 0 || Cellish().IsMatch(text))) is { Cell: not null } unread)
        {
            throw new EditRefusedException("refused.unreadable", A1.Cell(unread.Row, unread.Col));
        }
        // Hidden rows and columns stay where they are, whether a filter hides them or the user: nobody would see where they have gone.
        var lines = across ? Enumerable.Range(data.Col1, data.Cols).Where(c => sheet.ColumnAt(c) is not { Hidden: true }).ToList() : Enumerable.Range(data.Row1, data.Rows).Where(r => !sheet.Cells.Props(r).Hidden).ToList();
        var order = SortedLines(sheet, area, lines, keys, across);
        if (order.Select((o, i) => o == i).All(same => same))
        {
            note?.Keep();
            return;
        }
        int width = across ? data.Rows : data.Cols, first = across ? data.Row1 : data.Col1;
        (int Row, int Col) At(int line, int k) => across ? (first + k, line) : (line, first + k);
        Do("undo.sort", sheet, area, () =>
        {
            var old = new List<Cell?[]>(lines.Count);
            foreach (var line in lines)
            {
                WorkGuard.Tick(width);
                var cells = new Cell?[width];
                for (var k = 0; k < width; k++)
                {
                    var (r, c) = At(line, k);
                    cells[k] = sheet.Cells.Get(r, c);
                }
                old.Add(cells);
            }
            var place = new Dictionary<int, int>();
            for (var i = 0; i < lines.Count; i++)
            {
                WorkGuard.Tick();
                var from = order[i];
                place[lines[from]] = lines[i];
                if (from == i)
                {
                    continue;
                }
                for (var k = 0; k < width; k++)
                {
                    var cell = old[from][k];
                    var (row, col) = At(lines[i], k);
                    if (cell?.Formula is { Kind: FormulaKind.Normal, CanCalculate: true } moved && cell.Extra is null && old[i][k] is { Formula: { Kind: FormulaKind.Normal, CanCalculate: true } here, Extra: null } there
                        && there.Style == cell.Style && moved.Attributes is null && here.Attributes is null
                        && ReferenceEquals(moved.Tree, here.Tree) && ReferenceEquals(SortedTree(moved.Tree, sheet, lines[from], At(lines[from], k), (row, col), across), here.Tree))
                    {
                        // Every row of a list has the same formula: the one that stands there already does just as well.
                        continue;
                    }
                    Book.Put(sheet, row, col, cell?.Formula is { } f
                        ? new Cell(cell.Constant, f.With(SortedTree(f.Tree, sheet, lines[from], At(lines[from], k), (row, col), across), f.Kind == FormulaKind.Array ? Area.Of(row, col) : f.ArrayArea, false), cell.Style, cell.Extra) : cell);
                }
            }
            MoveNotes(sheet, p => data.Contains(p) && place.TryGetValue(across ? p.Col : p.Row, out var now) ? across ? p with { Col = now } : p with { Row = now } : p);
        });
    }

    /// <summary>In which order the lines have to stand: the numbers of those that come first, second…</summary>
    private List<int> SortedLines(Sheet sheet, Area area, List<int> lines, IReadOnlyList<SortKey> keys, bool across)
    {
        var eval = new Eval(Book, sheet, 0, 0);
        var english = CultureInfo.GetCultureInfo("en-US");
        // What a line has under a key: a value, or its place in an order given (or among the colours), where smaller ones come first.
        var values = new CellValue[keys.Count][];
        var ranks = new int[keys.Count][];
        for (var i = 0; i < keys.Count; i++)
        {
            var key = keys[i];
            values[i] = new CellValue[lines.Count];
            ranks[i] = new int[lines.Count];
            Dictionary<string, int>? places = null;
            if (key.Order is { } given)
            {
                places = new Dictionary<string, int>(StringComparer.CurrentCultureIgnoreCase);
                foreach (var word in given)
                {
                    places.TryAdd(word.Trim(), places.Count);
                }
            }
            var hasColor = key.On == SortOn.Values || across ? null : HasColor(sheet, area.Col1 + key.Column, new ColorChoice(key.Color, key.On == SortOn.Text));
            for (var l = 0; l < lines.Count; l++)
            {
                WorkGuard.Tick();
                var (row, col) = across ? (area.Row1 + key.Column, lines[l]) : (lines[l], area.Col1 + key.Column);
                if (key.On != SortOn.Values)
                {
                    ranks[i][l] = (hasColor ?? HasColor(sheet, col, new ColorChoice(key.Color, key.On == SortOn.Text)))(row) ? 0 : 1;
                    continue;
                }
                var v = sheet.ValueAt(row, col);
                if (places is not null)
                {
                    ranks[i][l] = !v.IsEmpty && !v.IsError && places.TryGetValue(v.IsText ? v.Text.Trim() : v.IsNumber ? NumberFormat.General(v.Number, Book.Culture) : v.ToString(), out var at) ? at : int.MaxValue;
                }
                values[i][l] = key.TextAsNumbers && v.IsText && InputParser.TryNumber(v.Text, english, Book.Date1904, out var number) ? number : v;
            }
        }
        var order = Enumerable.Range(0, lines.Count).ToList();
        order.Sort((x, y) =>
        {
            WorkGuard.Tick();
            for (var i = 0; i < keys.Count; i++)
            {
                var key = keys[i];
                var d = 0;
                CellValue a = values[i][x], b = values[i][y];
                // Empty cells come last in every order, whichever way it goes.
                if (key.On != SortOn.Values || key.Order is not null && !a.IsEmpty && !b.IsEmpty)
                {
                    d = ranks[i][x].CompareTo(ranks[i][y]);
                    d = key.Descending ? -d : d;
                }
                if (d == 0 && key.On == SortOn.Values)
                {
                    d = FunctionTable.SortOrder(eval, a, b, key.Descending);
                    if (d == 0 && key.MatchCase && a.IsText && b.IsText)
                    {
                        d = string.Compare(a.Text, b.Text, eval.Culture, CompareOptions.None);
                        d = key.Descending ? -d : d;
                    }
                }
                if (d != 0)
                {
                    return d;
                }
            }
            return x.CompareTo(y);
        });
        return order;
    }

    /// <summary>
    /// A sorted formula keeps looking at its own row (or column); references to other sheets or to other rows stay on the cells they
    /// meant (Excel lets those slip, a well-known trap).
    /// </summary>
    private Node? SortedTree(Node? tree, Sheet sheet, int line, (int Row, int Col) from, (int Row, int Col) to, bool across) => tree is null ? null : Rewriter.Rewrite(tree, n =>
    {
        if (n is not AreaNode a || (across ? a.Shape == AreaShape.Rows || a.Col1.Abs && a.Col2.Abs : a.Shape == AreaShape.Cols || a.Row1.Abs && a.Row2.Abs) || a.At(from.Row, from.Col) is not { } area)
        {
            return n;
        }
        var own = a.Sheet is null || a.Sheet.Book is null && Book.FindSheet(a.Sheet.Name) == sheet;
        return own && (across ? area.Col1 == line && area.Col2 == line : area.Row1 == line && area.Row2 == line) ? n : AreaNode.From(a.Sheet, area, a.Shape, (a.Row1.Abs, a.Col1.Abs, a.Row2.Abs, a.Col2.Abs), to.Row, to.Col);
    });
}
