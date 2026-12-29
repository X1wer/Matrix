// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Xml.Linq;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Editing;

/// <summary>What a column of a table shows in the row of totals.</summary>
public enum TotalKind { None, Sum, Average, Count, CountNumbers, Max, Min, StdDev, Var, Custom }

/// <summary>How a table looks: the name of its style (null for none) and what of it is shown.</summary>
public sealed record TableDress(string? Style, bool RowStripes = true, bool ColumnStripes = false, bool FirstColumn = false, bool LastColumn = false)
{
    public static TableDress Of(TableInfo t) => new(t.StyleName, t.RowStripes, t.ColumnStripes, t.FirstColumn, t.LastColumn);
}

public sealed partial class Editor
{
    private const int MostTableCells = 3_000_000;

    /// <summary>Something happened with an entry that its author may not expect: the key of a text and what stands in it.</summary>
    public event Action<string, object[]>? Said;

    // ---- Making a table and taking it back ----

    /// <summary>The cells a table would be made of: the selection, or the list around a single cell.</summary>
    public Area TableAreaFor(Sheet sheet, Area selection) => selection.IsSingle || sheet.MergeAt(selection.Row1, selection.Col1) == selection ? ListRegion(sheet, selection)
        : selection.IsWholeCols || selection.IsWholeRows ? selection.Intersect(sheet.UsedArea) ?? Area.Of(selection.Row1, selection.Col1) : selection;

    /// <summary>
    /// Makes a table of a list. Without a header the columns get names in the free row above, or in a new row when
    /// there is none.
    /// </summary>
    public TableInfo MakeTable(Sheet sheet, Area selection, bool header, TableDress? dress = null)
    {
        CheckOpen(sheet);
        var area = TableAreaFor(sheet, selection);
        using var note = Note(sheet, area, () => new TableStep(header, dress, ""));
        if (area.IsSingle && sheet.IsFreeAt(area.Row1, area.Col1))
        {
            throw new EditRefusedException("refused.tableEmpty");
        }
        if (area.Count > MostTableCells)
        {
            throw new EditRefusedException("refused.tooMany");
        }
        if (header && area.Rows == 1)
        {
            // Under the header there is always a row to type into.
            area = area with { Row2 = area.Row2 + 1 };
        }
        CheckRoom(sheet, area, null);
        if (SubtotalRows(new ListPlace(sheet, area, header)).Count > 0)
        {
            throw new EditRefusedException("refused.hasSubtotals");
        }
        var part = FreeTablePart();
        Do("undo.table", sheet, area, () =>
        {
            if (!header)
            {
                var above = area with { Row1 = area.Row1 - 1, Row2 = area.Row1 - 1 };
                if (area.Row1 > 0 && IsFree(sheet, above) && !Book.Tables.Any(t => t.Sheet == sheet && t.Area.Overlaps(above)))
                {
                    area = area with { Row1 = area.Row1 - 1 };
                }
                else
                {
                    Restructure(RowEdit(sheet, area, area.Row1, 1), "undo.table");
                    foreach (var (r, c, _) in sheet.Cells.In(area with { Row2 = area.Row1 }).ToList())
                    {
                        // The new row took over the look of what stands above it.
                        Book.Put(sheet, r, c, null);
                    }
                    area = area with { Row2 = area.Row2 + 1 };
                }
            }
            var names = new List<string>();
            for (var c = area.Col1; c <= area.Col2; c++)
            {
                var text = header ? Shown(sheet, area.Row1, c) : "";
                var name = text.Trim().Length == 0 ? FreeColumn(names, names.Count + 1) : Unique(text, names);
                names.Add(name);
                if (sheet.Cells.Get(area.Row1, c) is not { Formula: null, Constant.IsText: true } old || old.Constant.Text != name)
                {
                    Book.Put(sheet, area.Row1, c, new Cell(name, null, sheet.StyleAt(area.Row1, c)));
                }
            }
            var n = Sheet.Ns;
            var filter = new XElement(n + "autoFilter", new XAttribute("ref", A1.Range(area)));
            if (sheet.FilterArea is { } own && own.Overlaps(area))
            {
                if (own.Row1 == area.Row1 && own.Col1 == area.Col1 && own.Col2 == area.Col2)
                {
                    // The list was filtered already: the table goes on with that.
                    filter.Add(sheet.Element("autoFilter")!.Elements().Where(e => e.Name.LocalName == "filterColumn"));
                }
                else
                {
                    ShowRows(sheet, own);
                }
                PutFilter(sheet, null, null);
            }
            dress ??= new TableDress(Book.Styles.DefaultTableStyle);
            var name1 = FreeTableName(Hungarian ? "Táblázat" : "Table", 1);
            var xml = new XElement(n + "table", new XAttribute("id", Book.Tables.Select(t => t.Id).DefaultIfEmpty(0).Max() + 1), new XAttribute("name", name1), new XAttribute("displayName", name1),
                new XAttribute("ref", A1.Range(area)), new XAttribute("totalsRowShown", 0), filter,
                new XElement(n + "tableColumns", new XAttribute("count", names.Count), names.Select((x, i) => new XElement(n + "tableColumn", new XAttribute("id", i + 1), new XAttribute("name", TableInfo.Escape(x))))));
            Dress(xml, dress);
            var made = new TableInfo(part, sheet, xml) { Changed = true };
            Book.SetTables([.. Book.Tables, made]);
            for (var i = 0; i < names.Count; i++)
            {
                if (ColumnFormula(made, i, made.DataArea, all: true) is { } f)
                {
                    NoteFormula(part, i, f.Tree!);
                }
            }
        });
        note?.Add<TableStep>(s => s with { Made = Table(part).Name });
        return Table(part);
    }

    /// <summary>The table as it is now; the parts stay the same while everything else may change.</summary>
    private TableInfo Table(string part) => Book.Tables.First(t => t.Part == part);

    private void Change(string part, Action<XElement> change)
    {
        var xml = new XElement(Table(part).Xml);
        change(xml);
        Book.SetTables([.. Book.Tables.Select(t => t.Part == part ? t.WithXml(xml) : t)]);
    }

    private string FreeTablePart()
    {
        for (var i = 1; ; i++)
        {
            var part = $"xl/tables/table{i}.xml";
            if (Book.Package?.Has(part) != true && !Book.Tables.Any(t => string.Equals(t.Part, part, StringComparison.OrdinalIgnoreCase)))
            {
                return part;
            }
        }
    }

    private bool IsTaken(string name) => Book.FindTable(name) is not null || Book.Names.Any(n => string.Equals(n.Name, name, StringComparison.OrdinalIgnoreCase));

    private string FreeTableName(string stem, int from)
    {
        if (!IsValidName(stem + from))
        {
            // "Jan" with a number is the address of a cell.
            stem += "_";
        }
        while (IsTaken(stem + from))
        {
            from++;
        }
        return stem + from;
    }

    private static string Unique(string text, List<string> names)
    {
        var free = text;
        for (var n = 2; names.Contains(free, StringComparer.OrdinalIgnoreCase); n++)
        {
            free = text + n;
        }
        return free;
    }

    /// <summary>A name for a column that has none: "Column4".</summary>
    private string FreeColumn(List<string> names, int from = 0)
    {
        var number = from > 0 ? from : names.Count + 1;
        while (names.Contains((Hungarian ? "Oszlop" : "Column") + number, StringComparer.OrdinalIgnoreCase))
        {
            number++;
        }
        return (Hungarian ? "Oszlop" : "Column") + number;
    }

    /// <summary>Refuses a place for a table where something stands that does not go together with one.</summary>
    private void CheckRoom(Sheet sheet, Area area, TableInfo? own)
    {
        if (area.Row2 >= A1.MaxRows || area.Col2 >= A1.MaxCols)
        {
            throw new EditRefusedException("refused.full");
        }
        if (Book.Tables.FirstOrDefault(t => t.Sheet == sheet && t.Part != own?.Part && t.Area.Overlaps(area)) is { } other)
        {
            throw new EditRefusedException("refused.tableOverlap", other.Name);
        }
        if (sheet.Merges.Any(m => m.Overlaps(area)))
        {
            throw new EditRefusedException("refused.tableMerged");
        }
        foreach (var p in PivotAreas(sheet))
        {
            if (p.Overlaps(area))
            {
                throw new EditRefusedException("refused.pivot", A1.Range(p));
            }
        }
        if (sheet.Cells.In(area).Any(c => c.Cell.Formula is { Kind: FormulaKind.Array or FormulaKind.DataTable }) || sheet.Spills.Any(s => area.Contains((int)(s.Key >> 14), (int)(s.Key & 16383))))
        {
            throw new EditRefusedException("refused.tableArray");
        }
    }

    /// <summary>Writes what a table's style gives into the formats of the cells, so they look the same without the table.</summary>
    private void BakeLook(Sheet sheet, Area area)
    {
        var made = new Dictionary<(StyleChange, int), int>();
        EachStyle(sheet, area, (r, c, style) =>
        {
            if (sheet.TableLooks.At(r, c) is not { } look)
            {
                return style;
            }
            if (!made.TryGetValue((look, style), out var now))
            {
                CellStyle own = Book.Styles[style], all = own.Over(look);
                made[(look, style)] = now = Book.Styles.With(style, new StyleChange
                {
                    Fill = own.Fill == all.Fill ? null : all.Fill?.Value, Color = own.Color == all.Color ? null : all.Color?.Value, Bold = own.Bold == all.Bold ? null : all.Bold, Italic = own.Italic == all.Italic ? null : all.Italic,
                    Underline = own.Underline == all.Underline ? null : all.Underline, Strike = own.Strike == all.Strike ? null : all.Strike,
                    Left = own.Left == all.Left ? null : all.Left, Right = own.Right == all.Right ? null : all.Right, Top = own.Top == all.Top ? null : all.Top, Bottom = own.Bottom == all.Bottom ? null : all.Bottom,
                });
            }
            return now;
        });
    }

    private void CheckTable(TableInfo t)
    {
        CheckOpen(t.Sheet);
        if (Book.Tables.FirstOrDefault(x => x.Part == t.Part)?.Area != t.Area)
        {
            // It has been changed since somebody has looked at it: what is meant by its rows are other ones now.
            throw new EditRefusedException("refused.tableMoved", t.Name);
        }
        if (t.IsQuery)
        {
            throw new EditRefusedException("refused.tableQuery", "");
        }
    }

    private static bool IsFree(Sheet sheet, Area area) => !sheet.Cells.In(area).Any(c => !c.Cell.IsBlank) && !sheet.Spills.Any(s => area.Contains((int)(s.Key >> 14), (int)(s.Key & 16383))) && !sheet.Merges.Any(m => m.Overlaps(area));

    private static void Dress(XElement xml, TableDress d)
    {
        var n = xml.Name.Namespace;
        var info = new XElement(n + "tableStyleInfo", d.Style is null ? null : new XAttribute("name", d.Style), new XAttribute("showFirstColumn", d.FirstColumn ? 1 : 0), new XAttribute("showLastColumn", d.LastColumn ? 1 : 0),
            new XAttribute("showRowStripes", d.RowStripes ? 1 : 0), new XAttribute("showColumnStripes", d.ColumnStripes ? 1 : 0));
        if (xml.Element(n + "tableStyleInfo") is { } old)
        {
            old.ReplaceWith(info);
        }
        else if (xml.Element(n + "tableColumns") is { } columns)
        {
            columns.AddAfterSelf(info);
        }
    }

    /// <summary>
    /// Takes a table back to plain cells. Formulas that spoke of it by name mean the same cells by their places, and
    /// when asked for, the colours of its style stay as formats of the cells.
    /// </summary>
    public void MakePlain(TableInfo table, bool keepLook)
    {
        using var note = Note(table.Sheet, table.Area, () => new PlainTableStep(keepLook));
        CheckTable(table);
        var sheet = table.Sheet;
        Do("undo.tablePlain", sheet, table.Area, () =>
        {
            if (table.Filter is not null)
            {
                // First, because the stripes are counted by the rows that can be seen.
                ShowRows(sheet, table.Area);
                Book.Settle();
            }
            if (keepLook && table.Area.Count <= MostTableCells)
            {
                BakeLook(sheet, table.Area);
            }
            Everywhere((node, from, _) => Rewriter.Rewrite(node, x =>
            {
                if (Meant(x, from) is not { } t || !Is(t, from, table))
                {
                    return x;
                }
                if (Book.Resolve(t, from.Sheet ?? sheet, from.Row, from.Col) is not { } cells)
                {
                    return new ErrorNode(ErrorCode.Ref);
                }
                var area = cells.Areas[0].Area;
                var moves = t.Items == TableItems.ThisRow;
                // Names belong to no cell, so they need the sheet's name; for a cell of the sheet it does no harm.
                var here = from.Sheet == sheet && (from.Row > 0 || from.Col > 0);
                return AreaNode.From(here ? null : new SheetSpec(sheet.Name), area, area.IsSingle ? AreaShape.Cell : AreaShape.Range, (!moves, true, !moves, true), from.Row, from.Col);
            }), null, name => string.Equals(name, table.Name, StringComparison.OrdinalIgnoreCase) ? (null, sheet, table.Area with { Row2 = table.Area.Row2 - table.TotalsRows }) : null);
            DropRelations(table);
            RemoveTable(Table(table.Part));
        });
    }

    /// <summary>A part of a formula as a reference to a table: the bare name of a table means its rows.</summary>
    private TableNode? Meant(Node node, Host here) => node switch
    {
        TableNode t => t,
        NameNode { Sheet: null } n when Book.FindTable(n.Name) is not null && Book.FindName(n.Name, here.Sheet) is null => new TableNode(n.Name, TableItems.Data, null, null),
        _ => null,
    };

    private bool Is(TableNode node, Host here, TableInfo table) =>
        node.Table.Length > 0 ? string.Equals(node.Table, table.Name, StringComparison.OrdinalIgnoreCase) : here.Sheet == table.Sheet && table.Area.Contains(here.Row, here.Col);

    // ---- Name, look, header ----

    public void RenameTable(TableInfo table, string name)
    {
        name = name.Trim();
        if (name == table.Name)
        {
            return;
        }
        using var note = Note(table.Sheet, table.Area, () => new RenameTableStep(name));
        CheckOpen(table.Sheet);
        if (!IsValidName(name))
        {
            throw new EditRefusedException("refused.name", name);
        }
        if (!string.Equals(name, table.Name, StringComparison.OrdinalIgnoreCase) && IsTaken(name))
        {
            throw new EditRefusedException("refused.nameTaken", name);
        }
        CheckReadable(null, table.Name);
        Do("undo.tableName", table.Sheet, table.Area, () =>
        {
            Everywhere((node, from, _) => Rewriter.Rewrite(node, x => Meant(x, from) is { Table.Length: > 0 } t && Is(t, from, table) ? x is NameNode n ? n with { Name = name } : t with { Table = name } : x), null,
                old => string.Equals(old, table.Name, StringComparison.OrdinalIgnoreCase) ? (name, table.Sheet, table.Area) : null);
            Change(table.Part, xml =>
            {
                xml.SetAttributeValue("name", name);
                xml.SetAttributeValue("displayName", name);
            });
        });
    }

    public void SetTableDress(TableInfo table, TableDress dress)
    {
        CheckOpen(table.Sheet);
        using var note = Note(table.Sheet, table.Area, () => new DressTableStep(dress));
        note?.Keep();
        if (dress != TableDress.Of(table))
        {
            Do("undo.tableStyle", table.Sheet, table.Area, () => Change(table.Part, xml => Dress(xml, dress)));
        }
    }

    // ---- The row of totals ----

    private static readonly (TotalKind Kind, string Name, int Number)[] Totals =
    [
        (TotalKind.Sum, "sum", 109), (TotalKind.Average, "average", 101), (TotalKind.CountNumbers, "countNums", 102), (TotalKind.Count, "count", 103), (TotalKind.Max, "max", 104), (TotalKind.Min, "min", 105),
        (TotalKind.StdDev, "stdDev", 107), (TotalKind.Var, "var", 110),
    ];

    /// <summary>Puts the row of totals under a table, or takes it away. What it held before comes back.</summary>
    public void SetTotalsRow(TableInfo table, bool on)
    {
        CheckTable(table);
        using var note = Note(table.Sheet, table.Area, () => new TotalsRowStep(on));
        if (on == table.TotalsRows > 0)
        {
            note?.Keep();
            return;
        }
        var sheet = table.Sheet;
        if (!on)
        {
            var row = table.Area with { Row1 = table.Area.Row2 };
            CheckCells(sheet, row);
            Do("undo.tableTotals", sheet, row, () =>
            {
                foreach (var (r, c, _) in sheet.Cells.In(row).ToList())
                {
                    Book.Put(sheet, r, c, null);
                }
                // Whoever looked at the totals must see that they are gone, not a zero.
                Everywhere((node, from, to) => Rewriter.Follow(node, Book, from, to, (s, a) => s == sheet && row.Contains(a) ? null : (s, a)));
                Change(table.Part, xml =>
                {
                    xml.SetAttributeValue("ref", A1.Range(table.Area with { Row2 = table.Area.Row2 - 1 }));
                    xml.SetAttributeValue("totalsRowCount", null);
                    // The functions stay in the columns for the next time.
                    xml.SetAttributeValue("totalsRowShown", null);
                });
            });
            return;
        }
        var below = table.Area with { Row1 = table.Area.Row2 + 1, Row2 = table.Area.Row2 + 1 };
        Do("undo.tableTotals", sheet, below, () =>
        {
            MakeRoomBelow(table, 1);
            CheckRoom(sheet, below, null);
            Change(table.Part, xml =>
            {
                xml.SetAttributeValue("ref", A1.Range(table.Area with { Row2 = below.Row2 }));
                xml.SetAttributeValue("totalsRowShown", null);
                xml.SetAttributeValue("totalsRowCount", 1);
            });
            var now = Table(table.Part);
            var columns = now.ColumnXml;
            var remembered = columns.Any(c => c.Attribute("totalsRowFunction") is not null || c.Attribute("totalsRowLabel") is not null);
            for (var i = 0; i < columns.Count; i++)
            {
                if (remembered)
                {
                    Recall(now, i, columns[i]);
                }
            }
            if (!remembered)
            {
                // The usual ones: a word at the front, and the sum of the last column that has numbers.
                var numbers = Enumerable.Range(1, Math.Max(0, columns.Count - 1)).LastOrDefault(i => IsNumeric(now, i), -1);
                Book.Put(sheet, below.Row1, below.Col1, new Cell(Hungarian ? "Összesen" : "Total", null, 0));
                if (columns.Count > 1 || IsNumeric(now, 0))
                {
                    PutTotal(now, numbers >= 0 ? numbers : columns.Count - 1, numbers >= 0 || columns.Count == 1 ? TotalKind.Sum : TotalKind.Count);
                }
            }
        });
    }

    private void Recall(TableInfo t, int column, XElement xml)
    {
        int row = t.Area.Row2, col = t.Area.Col1 + column;
        if ((string?)xml.Attribute("totalsRowLabel") is { } label)
        {
            Book.Put(t.Sheet, row, col, new Cell(TableInfo.Unescape(label), null, 0));
        }
        else if ((string?)xml.Attribute("totalsRowFunction") is { } function)
        {
            if (function == "custom" && xml.Element(xml.Name.Namespace + "totalsRowFormula") is { } own && Parser.TryParse(own.Value, FormulaSyntax.InFile, row, col, out var tree) && tree is not null)
            {
                Book.Put(t.Sheet, row, col, FormulaCell(t.Sheet, row, col, new Formula(tree, null), 0, NumberFormat.For("General")));
            }
            else if (Totals.FirstOrDefault(x => x.Name == function) is { Name: not null } known)
            {
                PutTotal(t, column, known.Kind);
            }
        }
    }

    /// <summary>Whether a column holds numbers that can be added up; days and times are none.</summary>
    private bool IsNumeric(TableInfo t, int column)
    {
        var col = t.Area.Col1 + column;
        var first = Book.Calculator.ValuesIn(t.Sheet, t.DataArea with { Col1 = col, Col2 = col }).Take(20).ToList();
        return first.Count > 0 && first.TrueForAll(v => v.Value.IsNumber) && !NumberFormat.For(Book.Styles[t.Sheet.StyleAt(t.DataArea.Row1, col)].Format).IsDate;
    }

    /// <summary>What a column shows in the row of totals.</summary>
    public TotalKind TotalOf(TableInfo t, int column)
    {
        if (t.TotalsRows == 0 || t.Sheet.Cells.Get(t.Area.Row2, t.Area.Col1 + column) is not { Formula: { } f })
        {
            return TotalKind.None;
        }
        return f.Tree is CallNode { Name: "SUBTOTAL", Args: [NumberNode n, TableNode { Items: TableItems.Data } r] } && r.FirstColumn == r.LastColumn && r.FirstColumn is { } name && t.ColumnIndex(name) == column
            && (r.Table.Length == 0 || string.Equals(r.Table, t.Name, StringComparison.OrdinalIgnoreCase)) && Totals.FirstOrDefault(x => x.Number == n.Value) is { Name: not null } known ? known.Kind : TotalKind.Custom;
    }

    /// <summary>Chooses what a column shows in the row of totals.</summary>
    public void SetTotal(TableInfo table, int column, TotalKind kind)
    {
        CheckTable(table);
        if (table.TotalsRows == 0 || kind == TotalKind.Custom)
        {
            return;
        }
        var cell = Area.Of(table.Area.Row2, table.Area.Col1 + column);
        using var note = Note(table.Sheet, table.Area, () => new TotalStep(new ColumnRef(column, table.HeaderRows > 0 ? table.Columns[column] : null), kind));
        CheckCells(table.Sheet, cell);
        Do("undo.tableTotals", table.Sheet, cell, () => PutTotal(table, column, kind));
    }

    private void PutTotal(TableInfo t, int column, TotalKind kind)
    {
        var sheet = t.Sheet;
        int row = t.Area.Row2, col = t.Area.Col1 + column;
        var style = sheet.StyleAt(row, col);
        if (kind == TotalKind.None)
        {
            Book.Put(sheet, row, col, new Cell(CellValue.Empty, null, style));
            return;
        }
        // The sum of prices is a price, but the number of days is no day.
        var counts = kind is TotalKind.Count or TotalKind.CountNumbers;
        var format = counts || kind == TotalKind.Var ? "General" : Book.Styles[sheet.StyleAt(t.DataArea.Row2, col)].Format;
        format = NumberFormat.For(format).IsText ? "General" : format;
        if (format != Book.Styles[style].Format)
        {
            style = Book.Styles.With(style, new StyleChange { Format = format });
        }
        var name = t.Columns[column];
        var call = new CallNode("SUBTOTAL", [new NumberNode(Totals.First(x => x.Kind == kind).Number), new TableNode(t.Name, TableItems.Data, name, name)]) { Function = FunctionTable.Find("SUBTOTAL", false) };
        Book.Put(sheet, row, col, new Cell(CellValue.Empty, new Formula(call, null), style));
    }

    /// <summary>The file repeats what stands in the row of totals in the description of the columns.</summary>
    private void KeepTotals(Sheet sheet)
    {
        foreach (var part in Book.Tables.Where(t => t.Sheet == sheet && t.TotalsRows > 0).Select(t => t.Part).ToList())
        {
            var t = Table(part);
            var columns = t.ColumnXml;
            var changes = new List<(int Column, string? Function, string? Label, string? Formula)>();
            for (var i = 0; i < Math.Min(columns.Count, t.Area.Cols); i++)
            {
                int row = t.Area.Row2, col = t.Area.Col1 + i;
                var cell = sheet.Cells.Get(row, col);
                if (cell is { Formula: null, Constant: { IsEmpty: false, IsText: false } plain })
                {
                    // Only words and formulas may stand in a row of totals, or the file is a damaged one for Excel, which makes a text of a number there. As a formula it stays a number.
                    Node tree = plain.IsNumber ? plain.Number < 0 ? new UnaryNode('-', new NumberNode(-plain.Number)) : new NumberNode(plain.Number) : plain.IsBool ? new BoolNode(plain.Bool) : new ErrorNode(plain.Error);
                    cell = new Cell(CellValue.Empty, new Formula(tree, null), cell.Style);
                    Book.Put(sheet, row, col, cell);
                }
                var kind = TotalOf(t, i);
                var function = kind is TotalKind.None ? null : kind == TotalKind.Custom ? "custom" : Totals.First(x => x.Kind == kind).Name;
                var label = cell is { Formula: null, Constant.IsText: true } && cell.Constant.Text.Length > 0 ? cell.Constant.Text : null;
                var formula = kind == TotalKind.Custom ? cell!.Formula!.FileText(row, col) : null;
                var old = (string?)columns[i].Attribute("totalsRowFunction") is { } f && f != "none" ? f : null;
                var noted = columns[i].Element(columns[i].Name.Namespace + "totalsRowFormula");
                if (old != function || (string?)columns[i].Attribute("totalsRowLabel") is var was && (was is null ? null : TableInfo.Unescape(was)) != label || noted?.Value != formula)
                {
                    changes.Add((i, function, label, formula));
                }
            }
            if (changes.Count == 0)
            {
                continue;
            }
            Change(part, xml =>
            {
                var n = xml.Name.Namespace;
                var all = xml.Element(n + "tableColumns")!.Elements().ToList();
                foreach (var (i, function, label, formula) in changes)
                {
                    all[i].SetAttributeValue("totalsRowFunction", function);
                    all[i].SetAttributeValue("totalsRowLabel", label is null ? null : TableInfo.Escape(label));
                    all[i].Element(n + "totalsRowFormula")?.Remove();
                    if (formula is not null)
                    {
                        var own = new XElement(n + "totalsRowFormula", formula);
                        if (all[i].Element(n + "calculatedColumnFormula") is { } before)
                        {
                            before.AddAfterSelf(own);
                        }
                        else
                        {
                            all[i].AddFirst(own);
                        }
                    }
                }
            });
        }
    }

    // ---- Formulas of whole columns ----

    /// <summary>
    /// The formula new rows get in a column: the one noted for the column, or the one its last rows agree on. Null when
    /// the column holds plain values.
    /// </summary>
    /// <param name="t">The table.</param>
    /// <param name="column">The number of the column.</param>
    /// <param name="rows">The rows that are looked at.</param>
    /// <param name="all">Every row has to have it.</param>
    private Formula? ColumnFormula(TableInfo t, int column, Area rows, bool all = false)
    {
        var col = t.Area.Col1 + column;
        var noted = t.ColumnXml.ElementAtOrDefault(column)?.Elements().FirstOrDefault(e => e.Name.LocalName == "calculatedColumnFormula");
        Node? tree = null;
        if (noted is not null && (Sheet.Flag(noted, "array", false) || !Parser.TryParse(noted.Value, FormulaSyntax.InFile, t.DataArea.Row1, col, out tree)))
        {
            return null;
        }
        Formula? last = null;
        var seen = 0;
        for (var r = rows.Row2; r >= rows.Row1; r--)
        {
            WorkGuard.Tick();
            var f = t.Sheet.Cells.Get(r, col)?.Formula;
            var usable = f is { Tree: not null, Kind: FormulaKind.Normal or FormulaKind.Dynamic };
            if (tree is not null)
            {
                if (usable && f!.FileText(r, col) == Printer.Print(tree, FormulaSyntax.InFile, r, col))
                {
                    return f;
                }
                last ??= usable ? f : null;
                if (++seen >= 50)
                {
                    break;
                }
                continue;
            }
            if (!usable || last is not null && !IsSame(f!, r, last, rows.Row2, col))
            {
                return null;
            }
            last ??= f;
            if (++seen >= 3 && !all)
            {
                break;
            }
        }
        return last ?? (tree is null ? null : new Formula(tree, null));
    }

    /// <summary>Whether a column is calculated: a new row at the end of the table gets a formula there.</summary>
    internal bool GetsFormula(TableInfo t, int column) => ColumnFormula(t, column, t.DataArea) is not null;

    /// <summary>Whether two formulas of a column are the same one, each seen from its own row.</summary>
    private static bool IsSame(Formula a, int rowA, Formula b, int rowB, int col) =>
        ReferenceEquals(a.Tree, b.Tree) || a.Tree is { } x && b.Tree is { } y && (rowA == rowB ? a.FileText(rowA, col) == b.FileText(rowB, col) : Printer.Print(x, FormulaSyntax.InFile, 1000, col) == Printer.Print(y, FormulaSyntax.InFile, 1000, col));

    /// <summary>Writes the formula of a column into its description (null: it has none any more).</summary>
    private void NoteFormula(string part, int column, Node? tree)
    {
        var t = Table(part);
        var text = tree is null ? null : Printer.Print(tree, FormulaSyntax.InFile, t.DataArea.Row1, t.Area.Col1 + column);
        if (t.ColumnXml[column].Elements().FirstOrDefault(e => e.Name.LocalName == "calculatedColumnFormula")?.Value == text)
        {
            return;
        }
        Change(part, xml =>
        {
            var n = xml.Name.Namespace;
            var c = xml.Element(n + "tableColumns")!.Elements().ElementAt(column);
            c.Element(n + "calculatedColumnFormula")?.Remove();
            if (text is not null)
            {
                c.AddFirst(new XElement(n + "calculatedColumnFormula", text));
            }
        });
    }

    /// <summary>A column whose formulas have all been cleared or written over is an ordinary one again.</summary>
    private void KeepColumnFormulas(Sheet sheet, Area where)
    {
        foreach (var t in Book.Tables.Where(t => t.Sheet == sheet && t.Area.Overlaps(where)).ToList())
        {
            var data = t.DataArea;
            for (var i = Math.Max(0, where.Col1 - data.Col1); i <= Math.Min(data.Col2, where.Col2) - data.Col1 && i < t.ColumnXml.Count; i++)
            {
                var column = data with { Col1 = data.Col1 + i, Col2 = data.Col1 + i };
                if (where.Contains(column) && t.ColumnXml[i].Elements().Any(e => e.Name.LocalName == "calculatedColumnFormula") && !sheet.Cells.In(column).Any(c => c.Cell.Formula is not null))
                {
                    NoteFormula(t.Part, i, null);
                }
            }
        }
    }

    /// <summary>
    /// The rows of a column that get a formula typed into one of them: all, when the others are empty or have held the
    /// same formula as this one until now. Null when only this cell is meant.
    /// </summary>
    private (TableInfo Table, int Column)? FillsColumn(Sheet sheet, int row, int col)
    {
        if (IsGuarded(sheet) || Book.TableAt(sheet, row, col) is not { } t || !t.DataArea.Contains(row, col))
        {
            return null;
        }
        var column = t.DataArea with { Col1 = col, Col2 = col };
        var before = sheet.Cells.Get(row, col)?.Formula;
        var filled = 0;
        foreach (var (r, _, cell) in sheet.Cells.In(column))
        {
            if (r == row || cell.IsBlank)
            {
                continue;
            }
            filled++;
            if (cell.Formula is not { Kind: FormulaKind.Normal } f || before is null || !IsSame(f, r, before, row, col))
            {
                return null;
            }
        }
        return filled == 0 || filled == column.Rows - 1 ? (t, col - t.Area.Col1) : null;
    }

    private void FillColumn(TableInfo t, int column, Cell typed)
    {
        var sheet = t.Sheet;
        var col = t.Area.Col1 + column;
        var format = Book.Styles[typed.Style].Format;
        for (var r = t.DataArea.Row1; r <= t.DataArea.Row2; r++)
        {
            WorkGuard.Tick();
            var style = sheet.StyleAt(r, col);
            style = style != typed.Style && NumberFormat.For(Book.Styles[style].Format).IsGeneral ? Book.Styles.With(style, new StyleChange { Format = format }) : style;
            Book.Put(sheet, r, col, new Cell(CellValue.Empty, typed.Formula!.Copy(typed.Formula.Tree!, null), style));
        }
        NoteFormula(t.Part, column, typed.Formula!.Tree);
    }

    /// <summary>A formula may speak of a column of its own table without naming the table; the file has to name it.</summary>
    private Formula Named(Sheet sheet, Formula f, TableInfo? own)
    {
        CheckFence(f.Tree, sheet);
        if (f.Tree is null || !Rewriter.Any(f.Tree, n => n is TableNode { Table.Length: 0 }))
        {
            return f;
        }
        return own is null ? throw new EditRefusedException("refused.tableUnnamed") : new Formula(Rewriter.Rewrite(f.Tree, n => n is TableNode { Table.Length: 0 } t ? t with { Table = own.Name } : n), null, f.Kind, f.ArrayArea);
    }

    // ---- Growing ----

    // Rows people write under a list themselves: these are not more of the list.
    private static readonly HashSet<string> Closing = new(StringComparer.CurrentCultureIgnoreCase)
    {
        "összesen", "összeg", "össz", "mindösszesen", "végösszeg", "végösszesen", "részösszeg", "átlag", "átlagosan", "total", "totals", "grand total", "subtotal", "sum", "average",
    };

    /// <summary>The table that takes in what is typed right under it or beside it.</summary>
    private (TableInfo Table, bool Down)? GrowthFor(Sheet sheet, int row, int col, string text)
    {
        if (IsGuarded(sheet) || text.Trim().Length == 0)
        {
            return null;
        }
        foreach (var t in Book.Tables.Where(t => t.Sheet == sheet))
        {
            var a = t.Area;
            if (row == a.Row2 + 1 && col >= a.Col1 && col <= a.Col2)
            {
                return !IsFormula(text) && !Closing.Contains(text.Trim().TrimEnd(':', '.')) && MayGrowDown(t, 1) ? (t, true) : null;
            }
            if (col == a.Col2 + 1 && row >= a.Row1 && row <= a.Row2 - t.TotalsRows)
            {
                return MayGrowRight(t, 1) ? (t, false) : null;
            }
        }
        return null;
    }

    private bool MayGrowDown(TableInfo t, int rows) => t.TotalsRows == 0 && !t.IsQuery && IsRoom(t, t.Area with { Row1 = t.Area.Row2 + 1, Row2 = t.Area.Row2 + rows });

    private bool MayGrowRight(TableInfo t, int columns) => !t.IsQuery && IsRoom(t, t.Area with { Col1 = t.Area.Col2 + 1, Col2 = t.Area.Col2 + columns });

    private bool IsRoom(TableInfo t, Area area) => area.Row2 < A1.MaxRows && area.Col2 < A1.MaxCols && IsFree(t.Sheet, area) && !Book.Tables.Any(x => x.Sheet == t.Sheet && x.Area.Overlaps(area))
        && !PivotAreas(t.Sheet).Any(p => p.Overlaps(area)) && !(t.Sheet.FilterArea is { } f && f.Overlaps(area));

    /// <summary>Before cells are filled or pasted: a table they run over the end of takes the new rows or columns in.</summary>
    private void GrowFor(Sheet sheet, Area target)
    {
        if (IsGuarded(sheet) || target.IsWholeCols || target.IsWholeRows)
        {
            return;
        }
        foreach (var t in Book.Tables.Where(t => t.Sheet == sheet).ToList())
        {
            var a = t.Area;
            if (target.Row1 > a.Row1 && target.Row1 <= a.Row2 + 1 && target.Row2 > a.Row2 && target.Col1 >= a.Col1 && target.Col2 <= a.Col2)
            {
                if (MayGrowDown(t, target.Row2 - a.Row2))
                {
                    AddRows(t, target.Row2 - a.Row2);
                }
                return;
            }
            if (target.Col1 > a.Col1 && target.Col1 <= a.Col2 + 1 && target.Col2 > a.Col2 && target.Row1 >= a.Row1 && target.Row2 <= a.Row2 - t.TotalsRows)
            {
                if (MayGrowRight(t, target.Col2 - a.Col2))
                {
                    AddColumns(t, target.Col2 - a.Col2);
                }
                return;
            }
        }
    }

    /// <summary>
    /// Takes the free rows under a table without totals into it: they get the formats, formulas, colouring rules and
    /// checks of the last row, and whatever looked at the whole list looks at them, too.
    /// </summary>
    private void AddRows(TableInfo table, int count)
    {
        var old = table.DataArea;
        var added = old with { Row1 = old.Row2 + 1, Row2 = old.Row2 + count };
        SetTableArea(table.Part, table.Area with { Row2 = table.Area.Row2 + count });
        for (var c = old.Col1; c <= old.Col2; c++)
        {
            if (table.Sheet.StyleAt(old.Row2, c) is not 0 and var style)
            {
                for (var r = added.Row1; r <= added.Row2; r++)
                {
                    Book.Put(table.Sheet, r, c, new Cell(CellValue.Empty, null, style));
                }
            }
        }
        FillNew(Table(table.Part), added, old);
    }

    /// <summary>What new rows of a table get beyond their formats. "Before" are the rows that were there.</summary>
    private void FillNew(TableInfo t, Area added, Area before)
    {
        var sheet = t.Sheet;
        for (var i = 0; i < t.Area.Cols; i++)
        {
            if (ColumnFormula(t, i, before) is not { } f)
            {
                continue;
            }
            for (var r = added.Row1; r <= added.Row2; r++)
            {
                Book.Put(sheet, r, t.Area.Col1 + i, new Cell(CellValue.Empty, f.Copy(f.Tree!, null), sheet.StyleAt(r, t.Area.Col1 + i)));
            }
        }
        // A box in a new row is there to be ticked.
        foreach (var (r, c, cell) in sheet.Cells.In(added).Where(x => x.Cell.IsBlank && Book.Styles[x.Cell.Style].IsBox).ToList())
        {
            Book.Put(sheet, r, c, new Cell(false, null, cell.Style));
        }
        // Inside the list its rules have been stretched already; at its ends they have not.
        var end = added.Row1 > before.Row2 ? before.Row2 : added.Row2 < before.Row1 ? before.Row1 : -1;
        if (end < 0)
        {
            return;
        }
        var like = before with { Row1 = end, Row2 = end };
        FillRules(sheet, like, added);
        FillChecks(sheet, like, added);
        Stretch(t, before);
    }

    /// <summary>
    /// References to a whole column of the list, as in SUM(B2:B9) or in a chart, take the new rows in. A running total
    /// in the list itself (SUM(B$2:B9) in row 9) is no such thing.
    /// </summary>
    private void Stretch(TableInfo t, Area before)
    {
        var (sheet, data) = (t.Sheet, t.DataArea);
        var header = t.HeaderRows > 0 ? t.Area.Row1 : -1;
        Everywhere((node, from, _) => Rewriter.Rewrite(node, x =>
        {
            if (x is not AreaNode { Shape: AreaShape.Range } a || a.Sheet is { } s && (s.Book is not null || s.Last is not null || s.IsDeleted) || (a.Sheet is null ? from.Sheet : Book.FindSheet(a.Sheet.Name)) != sheet
                || a.At(from.Row, from.Col) is not { Rows: > 1 } area || area.Col1 < data.Col1 || area.Col2 > data.Col2 || area.Row2 != before.Row2 || area.Row1 != before.Row1 && area.Row1 != header
                || a.Row1.At(from.Row) > a.Row2.At(from.Row) || a.Col1.At(from.Col) > a.Col2.At(from.Col))
            {
                return x;
            }
            if (from.Sheet == sheet && data.Contains(from.Row, from.Col) && !(a.Row1.Abs && a.Row2.Abs))
            {
                return x;
            }
            return AreaNode.From(a.Sheet, area with { Row1 = area.Row1 == before.Row1 ? data.Row1 : header, Row2 = data.Row2 }, a.Shape, (a.Row1.Abs, a.Col1.Abs, a.Row2.Abs, a.Col2.Abs), from.Row, from.Col);
        }));
    }

    /// <summary>The area of a table and of its filter; the cells are the caller's business.</summary>
    private void SetTableArea(string part, Area area) => Change(part, xml =>
    {
        var totals = Table(part).TotalsRows;
        xml.SetAttributeValue("ref", A1.Range(area));
        xml.Element(xml.Name.Namespace + "autoFilter")?.SetAttributeValue("ref", A1.Range(area with { Row2 = area.Row2 - totals }));
        xml.Element(xml.Name.Namespace + "sortState")?.Remove();
    });

    /// <summary>Takes the free columns at the right of a table into it, with new names in the header.</summary>
    private void AddColumns(TableInfo table, int count)
    {
        var (sheet, area) = (table.Sheet, table.Area);
        var names = table.Columns.ToList();
        Change(table.Part, xml =>
        {
            var n = xml.Name.Namespace;
            var columns = xml.Element(n + "tableColumns")!;
            var id = columns.Elements().Max(c => (int?)c.Attribute("id") ?? 0);
            for (var i = 0; i < count; i++)
            {
                names.Add(FreeColumn(names));
                columns.Add(new XElement(n + "tableColumn", new XAttribute("id", ++id), new XAttribute("name", names[^1])));
            }
            columns.SetAttributeValue("count", names.Count);
        });
        SetTableArea(table.Part, area with { Col2 = area.Col2 + count });
        for (var r = area.Row1; r <= area.Row2; r++)
        {
            WorkGuard.Tick();
            var header = table.HeaderRows > 0 && r == area.Row1;
            var style = LikeLeft(sheet, r, area.Col2, header);
            for (var i = 0; i < count && (header || style != 0); i++)
            {
                Book.Put(sheet, r, area.Col2 + 1 + i, new Cell(header ? names[table.Columns.Count + i] : CellValue.Empty, null, style));
            }
        }
    }

    /// <summary>The look of the cell on the left, but not what kind of number it holds.</summary>
    private int LikeLeft(Sheet sheet, int row, int col, bool header) => sheet.StyleAt(row, col) is var style && (style == 0 || header || Book.Styles[style].Format == "General") ? style : Book.Styles.With(style, new StyleChange { Format = "General" });

    // ---- Rows inside a table ----

    /// <summary>Puts empty rows into a table; whatever stands beside it stays where it is.</summary>
    /// <param name="table">The table.</param>
    /// <param name="at">The row of the sheet the first new one gets; right after the last row of data they go to the end.</param>
    /// <param name="count">How many.</param>
    public void InsertTableRows(TableInfo table, int at, int count)
    {
        CheckTable(table);
        var data = table.DataArea;
        at = Math.Clamp(at, data.Row1, data.Row2 + 1);
        using var note = Note(table.Sheet, [table.Area, new Area(at, data.Col1, at + count - 1, data.Col2)], () => new TableRowsStep(true));
        Do("undo.insertRows", table.Sheet, new Area(at, data.Col1, at + count - 1, data.Col2), () =>
        {
            if (at <= data.Row2 || table.TotalsRows > 0)
            {
                Restructure(RowEdit(table.Sheet, table.Area, at, count), "undo.insertRows");
                return;
            }
            MakeRoomBelow(table, count);
            AddRows(table, count);
        });
    }

    /// <summary>Takes rows out of a table; what is below in its columns moves up. The last one is only emptied.</summary>
    public void DeleteTableRows(TableInfo table, int first, int last)
    {
        CheckTable(table);
        var data = table.DataArea;
        (first, last) = (Math.Max(first, data.Row1), Math.Min(last, data.Row2));
        if (first > last)
        {
            throw new EditRefusedException("refused.tableRows", table.Name);
        }
        using var note = Note(table.Sheet, [table.Area, new Area(first, data.Col1, last, data.Col2)], () => new TableRowsStep(false));
        var shown = WithoutFiltered(table.Sheet, [new Area(first, data.Col1, last, data.Col2)]);
        if (shown.Count > 1 || shown[0].Rows < last - first + 1)
        {
            DeleteShownRows(table, shown);
            return;
        }
        Do("undo.deleteRows", table.Sheet, new Area(first, data.Col1, first, data.Col2), () =>
        {
            if (first == data.Row1 && last == data.Row2)
            {
                foreach (var (r, c, cell) in table.Sheet.Cells.In(data with { Row2 = first }).ToList())
                {
                    if (cell.Formula is null)
                    {
                        Book.Put(table.Sheet, r, c, new Cell(CellValue.Empty, null, cell.Style));
                    }
                }
                DropNotes(table.Sheet, (data with { Row2 = first }).Contains);
                DropLinks(table.Sheet, [data with { Row2 = first }]);
                if (table.Sheet.Cells.Props(first) is { Hidden: true } p)
                {
                    Book.PutRow(table.Sheet, first, p with { Hidden = false });
                }
                first++;
            }
            if (first <= last)
            {
                Restructure(RowEdit(table.Sheet, table.Area, first, -(last - first + 1)), "undo.deleteRows");
            }
        });
    }

    /// <summary>Takes out only those rows of a table that its filter shows.</summary>
    private void DeleteShownRows(TableInfo table, IReadOnlyList<Area> shown)
    {
        var whole = RowEdit(table.Sheet, table.Area, shown[0].Row1, -shown.Sum(a => a.Rows));
        if (whole.Within is not null && shown.Count > 200)
        {
            // Each part would have to move everything below it.
            throw new EditRefusedException("refused.listFiltered");
        }
        Do("undo.deleteRows", table.Sheet, shown[0] with { Row2 = shown[0].Row1 }, () =>
        {
            if (whole.Within is null)
            {
                Restructure(OnlyThese(table.Sheet, shown), "undo.deleteRows");
                return;
            }
            foreach (var a in shown.Reverse())
            {
                var now = Book.Tables.First(t => t.Part == table.Part);
                Restructure(RowEdit(table.Sheet, now.Area, a.Row1, -a.Rows), "undo.deleteRows");
            }
        });
    }

    /// <summary>Moves what is right below a table down, unless the rows are free.</summary>
    private void MakeRoomBelow(TableInfo t, int rows)
    {
        var below = t.Area with { Row1 = t.Area.Row2 + 1, Row2 = t.Area.Row2 + rows };
        if (below.Row2 < A1.MaxRows && IsRoom(t, below))
        {
            // Formats left there do not belong to the table.
            foreach (var (r, c, _) in t.Sheet.Cells.In(below).ToList())
            {
                Book.Put(t.Sheet, r, c, null);
            }
            return;
        }
        Restructure(RowEdit(t.Sheet, t.Area, below.Row1, rows), "undo.insertRows");
        foreach (var (r, c, _) in t.Sheet.Cells.In(below).ToList())
        {
            Book.Put(t.Sheet, r, c, null);
        }
    }

    /// <summary>
    /// How rows of a list are put in or taken out. With nothing beside it whole rows go, which carries heights, pictures
    /// and everything else along; otherwise only the cells in its columns, unless that would tear something below apart.
    /// </summary>
    private StructureEdit RowEdit(Sheet sheet, Area list, int at, int count)
    {
        var whole = new StructureEdit(sheet, true, at, count);
        var rows = list with { Col1 = 0, Col2 = A1.MaxCols - 1 };
        bool Beside(Area a) => a.Overlaps(rows) && !list.Contains(a with { Row1 = Math.Max(a.Row1, list.Row1), Row2 = Math.Min(a.Row2, list.Row2) });
        var alone = !sheet.Cells.In(rows).Any(c => !c.Cell.IsBlank && (c.Col < list.Col1 || c.Col > list.Col2)) && !sheet.Merges.Any(Beside) && !Book.Tables.Any(t => t.Sheet == sheet && Beside(t.Area)) && !PivotAreas(sheet).Any(Beside)
            && !Drawing.Of(sheet).Any(d => d.From.Row <= list.Row2 && (d.To ?? d.From).Row >= list.Row1);
        if (alone)
        {
            return whole;
        }
        var part = whole with { Within = (list.Col1, list.Col2) };
        var below = new Area(at, 0, A1.MaxRows - 1, A1.MaxCols - 1);
        bool Torn(Area a) => a.Row2 >= at && a.Overlaps(below with { Col1 = list.Col1, Col2 = list.Col2 }) && (a.Col1 < list.Col1 || a.Col2 > list.Col2);
        if (sheet.Merges.Any(Torn) || Book.Tables.Any(t => t.Sheet == sheet && Torn(t.Area)) || PivotAreas(sheet).Any(Torn) || sheet.FilterArea is { } f && Torn(f) || ArraysIn(sheet, Area.Whole).Any(x => x.ArrayArea is { } a && Torn(a)) || Crossing())
        {
            throw new EditRefusedException("refused.tableBeside");
        }
        return part;

        // A wider list further down would have some of its columns moved and the others not.
        bool Crossing()
        {
            foreach (var (r, data) in sheet.Cells.Rows(list.Row2 + 1, A1.MaxRows - 1))
            {
                bool Filled(int c) => c >= 0 && c < A1.MaxCols && data.Get(c) is { IsBlank: false };
                if (Filled(list.Col1) && Filled(list.Col1 - 1) || Filled(list.Col2) && Filled(list.Col2 + 1))
                {
                    return true;
                }
            }
            return false;
        }
    }

    /// <summary>After rows have been put in: where they are in a table, they get what its rows have.</summary>
    private void FillNewRows(StructureEdit edit)
    {
        foreach (var part in Book.Tables.Where(t => t.Sheet == edit.Sheet).Select(t => t.Part).ToList())
        {
            var t = Table(part);
            var data = t.DataArea;
            if (edit.Within is { } w && (data.Col1 < w.First || data.Col2 > w.Last) || edit.At < data.Row1 || edit.At + edit.Count - 1 > data.Row2 || edit.Count >= data.Rows)
            {
                continue;
            }
            var added = data with { Row1 = edit.At, Row2 = edit.At + edit.Count - 1 };
            FillNew(t, added, added.Row1 == data.Row1 ? data with { Row1 = added.Row2 + 1 } : added.Row2 == data.Row2 ? data with { Row2 = added.Row1 - 1 } : data);
        }
    }

    /// <summary>When only the cells of a table have moved, the rows have stayed: the ones its filter hides are others now.</summary>
    private void MoveHidden(StructureEdit edit)
    {
        var t = GrownBy(edit);
        if (t?.Filter?.Elements().Any(e => e.Name.LocalName == "filterColumn") != true)
        {
            return;
        }
        int last = t.DataArea.Row2, end = last + Math.Max(0, -edit.Count);
        // Rows that have just been put in can be seen, and so can those the table has left.
        var hidden = Enumerable.Range(edit.At, Math.Max(0, end - edit.At + 1)).ToDictionary(r => r, _ => false);
        for (var r = edit.At; r <= last - edit.Count; r++)
        {
            if (edit.Index(r) is { } to && hidden.ContainsKey(to))
            {
                hidden[to] = t.Sheet.Cells.Props(r).Hidden;
            }
        }
        foreach (var (r, now) in hidden)
        {
            if (t.Sheet.Cells.Props(r) is var p && p.Hidden != now)
            {
                Book.PutRow(t.Sheet, r, p with { Hidden = now });
            }
        }
    }

    // ---- Columns that go, another size ----

    /// <summary>What becomes of references to tables when cells are taken out: a column or table that is gone is an error.</summary>
    private Func<Node, Host, Node> ColumnsAfter(StructureEdit edit, List<TableInfo> tables)
    {
        var gone = edit.Count > 0 ? [] : tables.Where(t => edit.Swallows(t.Area)).ToList();
        var cut = edit.Count > 0 || edit.Rows ? [] : tables.Where(t => edit.CutsInto(t.Area)).ToList();
        if (gone.Count == 0 && cut.Count == 0)
        {
            return (node, _) => node;
        }
        return (node, here) => Rewriter.Rewrite(node, x =>
        {
            if (Meant(x, here) is not { } r)
            {
                return x;
            }
            if (gone.Exists(t => Is(r, here, t)))
            {
                return new ErrorNode(ErrorCode.Ref);
            }
            return cut.Find(t => Is(r, here, t)) is { } torn ? Remaining(x, r, torn, i => edit.Index(torn.Area.Col1 + i) is not null) : x;
        });
    }

    private static Node Remaining(Node node, TableNode r, TableInfo t, Func<int, bool> stays)
    {
        if (r.FirstColumn is null || t.ColumnIndex(r.FirstColumn) is not (>= 0 and var a) || t.ColumnIndex(r.LastColumn ?? r.FirstColumn) is not (>= 0 and var b))
        {
            return node;
        }
        (a, b) = (Math.Min(a, b), Math.Max(a, b));
        var left = Enumerable.Range(a, b - a + 1).Where(stays).ToList();
        return left.Count == 0 ? new ErrorNode(ErrorCode.Ref) : left[0] == a && left[^1] == b ? node : r with { FirstColumn = t.Columns[left[0]], LastColumn = t.Columns[left[^1]] };
    }

    /// <summary>Gives a table other rows and columns; its header stays in its row.</summary>
    public void ResizeTable(TableInfo table, Area area)
    {
        CheckTable(table);
        var (sheet, old) = (table.Sheet, table.Area);
        if (area == old)
        {
            return;
        }
        using var note = Note(sheet, [old, area], () => new ResizeTableStep());
        if (table.TotalsRows > 0)
        {
            throw new EditRefusedException("refused.tableResizeTotals");
        }
        if (area.IsWholeCols || area.IsWholeRows || area.Row1 != old.Row1 || area.Rows <= table.HeaderRows || !area.Overlaps(old))
        {
            throw new EditRefusedException("refused.tableResize", old.Row1 + 1);
        }
        CheckRoom(sheet, area, table);
        CheckOpen(sheet);
        CheckCells(sheet, area);
        Do("undo.tableSize", sheet, area, () =>
        {
            if (sheet.FilterArea is { } list && list.Overlaps(area))
            {
                // As when a table is made: the filter of the sheet cannot lie over it.
                ShowRows(sheet, list);
                PutFilter(sheet, null, null);
            }
            if (table.Filter is not null)
            {
                // Rows that leave the table must not stay hidden, and the others are filtered again below.
                ShowRows(sheet, old);
            }
            bool Stays(int i) => old.Col1 + i >= area.Col1 && old.Col1 + i <= area.Col2;
            if (area.Col1 > old.Col1 || area.Col2 < old.Col2)
            {
                Everywhere((node, from, _) => Rewriter.Rewrite(node, x => Meant(x, from) is { } r && Is(r, from, table) ? Remaining(x, r, table, Stays) : x));
            }
            Change(table.Part, xml =>
            {
                var n = xml.Name.Namespace;
                var columns = xml.Element(n + "tableColumns")!;
                var known = columns.Elements().ToList();
                var names = table.Columns.Where((_, i) => Stays(i)).ToList();
                var id = known.Max(c => (int?)c.Attribute("id") ?? 0);
                var now = new List<XElement>();
                for (var c = area.Col1; c <= area.Col2; c++)
                {
                    if (c >= old.Col1 && c <= old.Col2)
                    {
                        now.Add(known[c - old.Col1]);
                        continue;
                    }
                    var text = table.HeaderRows > 0 ? Shown(sheet, area.Row1, c) : "";
                    names.Add(text.Trim().Length == 0 ? FreeColumn(names) : Unique(text, names));
                    now.Add(new XElement(n + "tableColumn", new XAttribute("id", ++id), new XAttribute("name", TableInfo.Escape(names[^1]))));
                    if (table.HeaderRows > 0 && text != names[^1])
                    {
                        Book.Put(sheet, area.Row1, c, new Cell(names[^1], null, sheet.StyleAt(area.Row1, c)));
                    }
                }
                columns.ReplaceNodes(now);
                columns.SetAttributeValue("count", now.Count);
                foreach (var f in xml.Element(n + "autoFilter")?.Elements(n + "filterColumn").ToList() ?? [])
                {
                    if (int.TryParse((string?)f.Attribute("colId"), out var i) && Stays(i))
                    {
                        f.SetAttributeValue("colId", old.Col1 + i - area.Col1);
                    }
                    else
                    {
                        f.Remove();
                    }
                }
            });
            SetTableArea(table.Part, area);
            if (Table(table.Part) is { Filter: { } filter } filtered && filter.Elements().Any(e => e.Name.LocalName == "filterColumn"))
            {
                Apply(sheet, area, filtered, filtered.Filter, []);
            }
        });
    }

    // ---- Copies ----

    /// <summary>The copy of a sheet has tables of its own; its formulas speak of those.</summary>
    private void CopyTables(Sheet from, Sheet to)
    {
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var copies = new List<TableInfo>();
        var pairs = new List<(TableInfo From, TableInfo To)>();
        foreach (var t in Book.Tables.Where(t => t.Sheet == from && !t.IsQuery).ToList())
        {
            var stem = t.Name.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
            var name = FreeTableName(stem.Length > 0 ? stem : t.Name + "_", 1);
            names[t.Name] = name;
            var xml = new XElement(t.Xml);
            foreach (var e in xml.DescendantsAndSelf())
            {
                // Identifiers must stay unique in the file; formats are given for columns by the place in a list.
                e.Attributes().Where(a => a.Name.LocalName == "uid").Remove();
            }
            xml.SetAttributeValue("id", Book.Tables.Max(x => x.Id) + 1);
            xml.SetAttributeValue("name", name);
            xml.SetAttributeValue("displayName", name);
            var copy = new TableInfo(FreeTablePart(), to, xml) { Changed = true };
            copies.Add(copy);
            pairs.Add((t, copy));
            Book.SetTables([.. Book.Tables, copy]);
            if (Book.FormOf(t) is { } form)
            {
                PutForm(null, form with { Table = name, Id = copy.Id });
            }
        }
        if (copies.Count == 0)
        {
            return;
        }
        CopyRelations(pairs);
        Node Rename(Node node) => Rewriter.Rewrite(node, x => x is TableNode { Table.Length: > 0 } r && names.TryGetValue(r.Table, out var now) ? r with { Table = now } : x is NameNode { Sheet: null } n && names.TryGetValue(n.Name, out var other) ? n with { Name = other } : x);
        foreach (var (r, c, cell) in to.Cells.In(Area.Whole).Where(x => x.Cell.Formula?.Tree is not null).ToList())
        {
            var tree = Rename(cell.Formula!.Tree!);
            if (!ReferenceEquals(tree, cell.Formula.Tree))
            {
                Book.Put(to, r, c, new Cell(cell.Constant, cell.Formula.With(tree, cell.Formula.ArrayArea, true), cell.Style, cell.Extra));
            }
        }
        RewriteTables((node, host) => host.Sheet == to ? Rename(node) : node);
    }
}
