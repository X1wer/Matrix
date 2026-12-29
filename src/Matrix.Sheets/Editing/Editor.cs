// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Editing;

public enum BorderKind { None, All, Outline, ThickOutline, Top, Bottom, Left, Right, Inside, TopAndBottom }

/// <summary>What the user can do with a workbook, each as one step that can be undone.</summary>
public sealed partial class Editor(Workbook book)
{
    public Workbook Book { get; } = book;

    public FormulaSyntax Syntax => Book.Syntax;

    private bool Hungarian => Book.Culture.TwoLetterISOLanguageName == "hu";

    /// <summary>The place an edit belongs to, so undoing it can show the user what has changed.</summary>
    public sealed record Place(Sheet Sheet, Area Area)
    {
        /// <summary>The picture or chart it is about, if it is not about cells.</summary>
        public (int Index, string Name)? Drawing { get; init; }
    }

    // ---- What may be changed ----

    /// <summary>Why the content of an area cannot be changed; null when it can.</summary>
    public EditRefusedException? Refusal(Sheet sheet, Area area)
    {
        try
        {
            CheckCells(sheet, area);
            return null;
        }
        catch (EditRefusedException e)
        {
            return e;
        }
    }

    /// <param name="sheet">The sheet.</param>
    /// <param name="area">The cells.</param>
    /// <param name="contents">False: only their looks change.</param>
    private void CheckCells(Sheet sheet, Area area, bool contents = true)
    {
        if (!sheet.IsWorksheet)
        {
            throw new EditRefusedException("refused.notWorksheet");
        }
        if (IsGuarded(sheet) && (contents ? HasLocked(sheet, area) : !sheet.Lock.May.HasFlag(Permissions.Cells)))
        {
            throw Shut(sheet);
        }
        if (!contents)
        {
            return;
        }
        CheckPivots(sheet, area);
        CheckArrays(sheet, area);
    }

    private static void CheckArrays(Sheet sheet, Area area)
    {
        foreach (var f in ArraysIn(sheet, area))
        {
            if (f.ArrayArea is { } a && !area.Contains(a))
            {
                throw new EditRefusedException(f.Kind == FormulaKind.DataTable ? "refused.dataTable" : "refused.array", A1.Range(a));
            }
        }
        foreach (var (row, col, cell) in sheet.Cells.In(area))
        {
            if (cell.Formula is { Kind: FormulaKind.DataTable, Tree: null })
            {
                throw new EditRefusedException("refused.dataTable", A1.Cell(row, col));
            }
            // The first one of a group of formulas has the text of them all; those that cannot be read here would have none any more.
            if (cell.Formula is { Tree: null, Attributes: { Count: > 0 } about } && about.FirstOrDefault(a => a.Name.LocalName == "ref") is { } group && A1.TryRange(group.Value, out var all) && !area.Contains(all))
            {
                throw new EditRefusedException("refused.unreadable", A1.Cell(row, col));
            }
        }
    }

    /// <summary>The array formulas (of the old kind, with a fixed area) and the "what if" tables that touch an area.</summary>
    private static IEnumerable<Formula> ArraysIn(Sheet sheet, Area area)
    {
        var owners = sheet.Cells.In(area).Select(c => c.Cell.Formula).OfType<Formula>().Where(HasPlace);
        return sheet.Spills.Count == 0 ? owners : owners.Concat(sheet.Spills.Where(s => HasPlace(s.Value) && area.Contains((int)(s.Key >> 14), (int)(s.Key & 16383))).Select(s => s.Value)).Distinct();
    }

    private static bool HasPlace(Formula f) => f.Kind == FormulaKind.Array || f is { Kind: FormulaKind.DataTable, Tree: not null };

    // ---- Typing ----

    /// <summary>What the editing line shows for a cell: the formula, or the value as it could be typed.</summary>
    public string EditText(Sheet sheet, int row, int col)
    {
        var cell = sheet.Cells.Get(row, col);
        if (cell?.Formula is { } f)
        {
            return IsFormulaHidden(sheet, row, col) ? "" : f.Display(row, col, Syntax);
        }
        if (cell is null || cell.Constant.IsEmpty)
        {
            return sheet.Spills.TryGetValue(Sheet.Key(row, col), out var owner) && !IsFormulaHidden(sheet, owner.Row, owner.Col) && !IsFormulaHidden(sheet, row, col) ? owner.Display(owner.Row, owner.Col, Syntax) : "";
        }
        return InputText(cell.Constant, Book.Styles[cell.Style]);
    }

    /// <summary>A value as it could be typed into a cell with this format.</summary>
    private string InputText(CellValue v, CellStyle style)
    {
        var format = NumberFormat.For(style.Format);
        switch (v.Kind)
        {
            case ValueKind.Text:
                return !format.IsText && (style.QuotePrefix || NeedsQuote(v.Text)) ? "'" + v.Text : v.Text;
            case ValueKind.Number when format.IsPercent:
                return NumberFormat.General((double)((decimal)Math.Clamp(v.Number, -1e20, 1e20) * 100), Book.Culture) + "%";
            case ValueKind.Number when format.IsDate && v.Number is >= 0 and < Serial.Max:
                var n = v.Number;
                var time = NumberFormat.For(format.Code.Contains("[h", StringComparison.OrdinalIgnoreCase) ? "[h]:mm:ss" : "h:mm:ss").Format(n < 1 || format.Code.Contains("[h", StringComparison.OrdinalIgnoreCase) ? n : n - Math.Floor(n), Book.Culture).Text;
                return n < 1 || format.Code.Contains("[h", StringComparison.OrdinalIgnoreCase) ? time
                    : NumberFormat.For(BuiltInFormats.ShortDate).Format(Math.Floor(n), Book.Culture, Book.Date1904).Text + (n == Math.Floor(n) ? "" : " " + time);
            case ValueKind.Number:
                return NumberFormat.General(v.Number, Book.Culture);
            default:
                return NumberFormat.For("General").Format(v, Book.Culture).Text;
        }
    }

    private bool NeedsQuote(string text) => text.Length > 0 && (text[0] is '=' or '\'' || !InputParser.Parse(text, Book.Culture, Book.Date1904).Value.IsText);

    /// <summary>
    /// A macro or a recording is at work. Whatever way a formula comes from it, it is looked at right before it gets into the
    /// workbook, as it is going to stand there: it may not reach out of it.
    /// </summary>
    internal bool IsFenced { get; set; }

    /// <summary>A macro of another workbook works with this one, and the user has only let it read.</summary>
    internal bool IsOnlyRead { get; set; }

    private void CheckFence(Node? tree, Sheet sheet)
    {
        if (IsFenced && tree is not null && MacroFence.Find(tree, Book, sheet, _ => false) is { } barrier)
        {
            throw new EditRefusedException("refused.outside", barrier.Inner is null ? barrier.What : barrier.What + ": " + barrier.Inner);
        }
    }

    /// <summary>Whether a typed text is a formula.</summary>
    public static bool IsFormula(string text) => text.Length > 1 && text[0] == '=';

    /// <summary>
    /// Enters what the user typed into a cell; throws <see cref="FormulaException"/> when it is a wrong formula, and
    /// <see cref="CheckFailedException"/> when it does not suit the check of the cell and is not to be accepted all the same.
    /// </summary>
    public void SetInput(Sheet sheet, int row, int col, string text, bool accept = false)
    {
        if (sheet.MergeAt(row, col) is { } m)
        {
            (row, col) = (m.Row1, m.Col1);
        }
        using var note = Note(sheet, Area.Of(row, col), () => new TypeStep(text) { Accept = accept });
        if (text == EditText(sheet, row, col))
        {
            note?.Keep();
            Tell(sheet, [Area.Of(row, col)]);
            return;
        }
        var array = ArraysIn(sheet, Area.Of(row, col)).FirstOrDefault();
        if (array is { Kind: FormulaKind.Array, ArrayArea: { } a } && IsFormula(text))
        {
            // Typed over any cell of an array formula: the whole array gets the new formula.
            CheckCells(sheet, a);
            var formula = Named(sheet, Typed.Read(Book, sheet, text, Syntax, a.Row1, a.Col1), Book.TableAt(sheet, a.Row1, a.Col1));
            Do("undo.type", sheet, a, () =>
            {
                Tell(sheet, [a]);
                Book.Put(sheet, a.Row1, a.Col1, new Cell(CellValue.Empty, new Formula(formula.Tree, null, FormulaKind.Array, a), sheet.StyleAt(a.Row1, a.Col1)));
            });
            return;
        }
        CheckCells(sheet, Area.Of(row, col));
        var grows = GrowthFor(sheet, row, col, text);
        var cell = grows is not { } g ? AsInList(sheet, row, col, Read(sheet, row, col, text, true))
            // What gets into a new row is understood as it would be in the one above: 5 means 5% in a column of percents.
            : g.Down ? AsInList(sheet, row - 1, col, Read(sheet, row, col, text, true, sheet.StyleAt(row - 1, col), g.Table))
            : Read(sheet, row, col, text, true, LikeLeft(sheet, row, col - 1, row == g.Table.Area.Row1 && g.Table.HeaderRows > 0), g.Table);
        if (grows is { Down: true } && cell.Formula is not null)
        {
            // Under a list a formula sums it up; it is no more of it.
            (grows, cell) = (null, Read(sheet, row, col, text, true));
        }
        var filled = false;
        DoChecked("undo.type", sheet, Area.Of(row, col), [new CellPos(row, col)], accept, () =>
        {
            Tell(sheet, [Area.Of(row, col)]);
            if (grows is { Down: true, Table: var longer })
            {
                AddRows(longer, 1);
            }
            else if (grows is { Table: var wider })
            {
                AddColumns(wider, 1);
            }
            if (cell.Formula is { Kind: FormulaKind.Normal } && MayFillColumn(sheet) && FillsColumn(sheet, row, col) is var (table, column))
            {
                _hasFilledColumn = _isOnEach;
                Book.Put(sheet, row, col, cell);
                FillColumn(table, column, cell);
                filled = table.DataArea.Rows > 1;
                return;
            }
            Book.Put(sheet, row, col, WithLettersOf(sheet.Cells.Get(row, col), cell));
            HearAgain(sheet, [Area.Of(row, col)]);
            Refit(sheet, row, cell);
        }, grows is not null);
        if (filled)
        {
            Said?.Invoke("note.columnFilled", []);
        }
    }

    /// <summary>The same text into every cell of the selection (Ctrl+Enter).</summary>
    public void SetInputs(Sheet sheet, IReadOnlyList<Area> areas, CellPos active, string text, bool accept = false)
    {
        using var note = Note(sheet, areas, () => new TypeStep(text) { Accept = accept, Active = active });
        foreach (var a in areas)
        {
            CheckCells(sheet, a);
            CheckMerges(sheet, a);
        }
        if (areas.Sum(a => a.Count) > 2_000_000)
        {
            throw new EditRefusedException("refused.tooMany");
        }
        var first = AsInList(sheet, active.Row, active.Col, Read(sheet, active.Row, active.Col, text, true));
        var shown = WithoutFiltered(sheet, areas);
        // Of very many cells the first ones are looked at: they all get the same thing.
        var looked = from a in shown from c in sheet.Checks.All from x in c.Areas let part = x.Intersect(a) where part is not null from i in Enumerable.Range(0, (int)Math.Min(part.Value.Count, 1000)) select new CellPos(part.Value.Row1 + i / part.Value.Cols, part.Value.Col1 + i % part.Value.Cols);
        DoChecked("undo.type", sheet, areas[0], looked, accept, () =>
        {
            Tell(sheet, areas);
            foreach (var a in areas)
            {
                if (first is { Formula: null, IsBlank: false } && !Closing.Contains(text.Trim().TrimEnd(':', '.')))
                {
                    GrowFor(sheet, a);
                }
            }
            foreach (var a in shown)
            {
                var isMerged = sheet.Merges.Any(m => m.Overlaps(a));
                for (var r = a.Row1; r <= a.Row2; r++)
                {
                    for (var c = a.Col1; c <= a.Col2; c++)
                    {
                        if (isMerged && sheet.MergeAt(r, c) is { } m && m.TopLeft != new CellPos(r, c))
                        {
                            // Nobody would see it, but sums would count it.
                            continue;
                        }
                        Book.Put(sheet, r, c, first.Formula is { } f ? new Cell(CellValue.Empty, f.Copy(f.Tree!, null), first.Style) : new Cell(first.Constant, null, first.Style));
                    }
                }
            }
            HearAgain(sheet, [.. shown]);
        });
    }

    /// <summary>What a typed text gives for a cell.</summary>
    /// <param name="sheet">The sheet.</param>
    /// <param name="row">The row.</param>
    /// <param name="col">The column.</param>
    /// <param name="text">The text.</param>
    /// <param name="formulas">It may be a formula.</param>
    /// <param name="like">The format the cell is going to have; null: the one it has.</param>
    /// <param name="table">The table the cell is going to be in; null: the one it is in.</param>
    private Cell Read(Sheet sheet, int row, int col, string text, bool formulas, int? like = null, TableInfo? table = null)
    {
        var style = like ?? sheet.StyleAt(row, col);
        var look = Book.Styles[style];
        var format = NumberFormat.For(look.Format);
        if (text.Length == 0)
        {
            return new Cell(CellValue.Empty, null, style);
        }
        if (look.QuotePrefix)
        {
            style = Book.Styles.With(style, new StyleChange { QuotePrefix = false });
        }
        if (format.IsText && !(formulas && IsFormula(text) && sheet.Cells.Get(row, col)?.Formula is not null))
        {
            return new Cell(text.StartsWith('\'') ? text[1..] : text, null, style);
        }
        if (formulas && IsFormula(text))
        {
            return FormulaCell(sheet, row, col, Named(sheet, Typed.Read(Book, sheet, text, Syntax, row, col), table ?? Book.TableAt(sheet, row, col)), style, format);
        }
        var p = InputParser.Parse(text, Book.Culture, Book.Date1904, Book.Now());
        if (p.Quoted)
        {
            return new Cell(p.Value, null, Book.Styles.With(style, new StyleChange { QuotePrefix = true }));
        }
        if (formulas && p.Value.IsText && text[0] is '+' or '-' && text.Length > 1)
        {
            try
            {
                var f = Named(sheet, Typed.Read(Book, sheet, text[0] == '+' ? text[1..] : text, Syntax, row, col), table ?? Book.TableAt(sheet, row, col));
                if (Rewriter.Any(f.Tree!, n => n is AreaNode or CallNode or TableNode))
                {
                    return FormulaCell(sheet, row, col, f, style, format);
                }
            }
            catch (Exception e) when (e is FormulaException or EditRefusedException { Key: not "refused.outside" })
            {
                // Then it is just a text with a dash in front.
            }
        }
        var value = p.Value;
        if (value.IsNumber && format.IsPercent && p.Format is null && Math.Abs(value.Number) >= 1)
        {
            // In a cell for percents 5 means 5%.
            value = InputParser.Percent(value.Number);
        }
        if (p.Format is { } typed && format.IsGeneral)
        {
            style = Book.Styles.With(style, new StyleChange { Format = typed });
        }
        if (value.IsText && value.Text.Contains('\n') && !look.Wrap)
        {
            style = Book.Styles.With(style, new StyleChange { Wrap = true });
        }
        return new Cell(value, null, style);
    }

    private Cell FormulaCell(Sheet sheet, int row, int col, Formula f, int style, NumberFormat format)
    {
        if (format.IsGeneral && FormatOf(f.Tree!, sheet, row, col) is { } code)
        {
            style = Book.Styles.With(style, new StyleChange { Format = code });
        }
        return new Cell(CellValue.Empty, f, style);
    }

    /// <summary>The format a formula's result asks for: dates for TODAY(), forints for the sum of forints.</summary>
    /// <param name="node">The formula or a part of it.</param>
    /// <param name="sheet">Where it stands.</param>
    /// <param name="row">The row.</param>
    /// <param name="col">The column.</param>
    /// <param name="named">What is known of names that are none of the workbook: the variables of a macro.</param>
    private string? FormatOf(Node node, Sheet sheet, int row, int col, Func<string, string?>? named = null)
    {
        string? Of(AreaNode a)
        {
            var target = a.Sheet is null ? sheet : a.Sheet.Book is null ? Book.FindSheet(a.Sheet.Name) : null;
            return target is null || a.At(row, col) is not { } area ? null : FormatAt(target, area.Row1, area.Col1);
        }
        if (!System.Runtime.CompilerServices.RuntimeHelpers.TryEnsureSufficientExecutionStack())
        {
            // A formula hundreds of levels deep: what it gives is shown as a plain number.
            return null;
        }
        switch (node)
        {
            case NameNode { Sheet: null } n when named is not null:
                return named(n.Name);
            case AreaNode a:
                return Of(a);
            case TableNode { Items: TableItems.Data or TableItems.ThisRow } t when Book.Resolve(t with { Items = TableItems.Data }, sheet, row, col) is { Areas: [var cells, ..] }:
                return Of(AreaNode.From(new SheetSpec(cells.Sheet.Name), Area.Of(cells.Area.Row1, cells.Area.Col1), AreaShape.Cell, (true, true, true, true), row, col));
            case ParenNode p:
                return FormatOf(p.Arg, sheet, row, col, named);
            case UnaryNode u:
                return FormatOf(u.Arg, sheet, row, col, named);
            case PercentNode:
                return "0%";
            case BinaryNode { Op: Op.Add or Op.Sub } b:
                var (left, right) = (FormatOf(b.Left, sheet, row, col, named), FormatOf(b.Right, sheet, row, col, named));
                // The days between two dates are a plain number.
                return b.Op == Op.Sub && left is not null && right is not null && NumberFormat.For(left).IsDate && NumberFormat.For(right).IsDate ? null : left ?? right;
            case BinaryNode { Op: Op.Mul or Op.Div } b:
                var (l, r) = (FormatOf(b.Left, sheet, row, col, named), FormatOf(b.Right, sheet, row, col, named));
                bool Money(string? f) => f is not null && NumberFormat.For(f) is { IsDate: false, IsPercent: false };
                return Money(l) && Money(r) && b.Op == Op.Div ? null : Money(l) ? l : Money(r) && b.Op == Op.Mul ? r : null;
            case CallNode { Name: "TODAY" or "DATE" or "EDATE" or "EOMONTH" or "WORKDAY" or "WORKDAY.INTL" or "DATEVALUE" }:
                return BuiltInFormats.ShortDate;
            case CallNode { Name: "NOW" }:
                return BuiltInFormats.ShortDateTime;
            case CallNode { Name: "TIME" or "TIMEVALUE" }:
                return "h:mm";
            case CallNode { Name: "SUM" or "AVERAGE" or "MIN" or "MAX" or "MEDIAN" or "ROUND" or "ROUNDUP" or "ROUNDDOWN" or "ABS" or "SUBTOTAL" or "SUMIF" or "SUMIFS" or "AVERAGEIF" or "AVERAGEIFS" or "MINIFS" or "MAXIFS" or "LARGE" or "SMALL" or "INT" or "TRUNC" or "VLOOKUP" or "XLOOKUP" or "INDEX" } c:
                var source = c.Name switch
                {
                    "SUBTOTAL" when c.Args.Count > 1 && c.Args[0] is not NumberNode { Value: 2 or 3 or 102 or 103 } => c.Args[1],
                    "SUBTOTAL" => null,
                    "SUMIF" or "AVERAGEIF" => c.Args.Count > 2 ? c.Args[2] : c.Args.Count > 0 ? c.Args[0] : null,
                    "XLOOKUP" => c.Args.Count > 2 ? c.Args[2] : null,
                    "VLOOKUP" => c.Args.Count > 2 && c.Args[1] is AreaNode t && c.Args[2] is NumberNode { Value: >= 1 and < 1000 } k && t.At(row, col) is { } x && (t.Sheet is null || t.Sheet.Book is null)
                        ? AreaNode.From(t.Sheet, Area.Of(x.Row1 + 1, Math.Min(A1.MaxCols - 1, x.Col1 + (int)k.Value - 1)), AreaShape.Cell, (false, false, false, false), row, col) : null,
                    _ => c.Args.Count > 0 ? c.Args[0] : null,
                };
                return source is AreaNode or TableNode or BinaryNode or CallNode or ParenNode || named is not null && source is NameNode ? FormatOf(source, sheet, row, col, named) : null;
            default:
                return null;
        }
    }

    /// <summary>A row whose height follows its text is measured again when that may have changed.</summary>
    private void Refit(Sheet sheet, int row, Cell? cell)
    {
        var p = sheet.Cells.Props(row);
        if (p is { Height: not null, CustomHeight: false } && cell is not null && (Book.Styles[cell.Style].Wrap || cell.Constant.Text.Contains('\n')))
        {
            Book.PutRow(sheet, row, p with { Height = null });
        }
    }

    // ---- Clearing ----

    public void Clear(Sheet sheet, IReadOnlyList<Area> areas, bool contents = true, bool formats = false)
    {
        using var note = Note(sheet, areas, () => new ClearStep(contents, formats));
        // Cleared as a whole, a pivot table is deleted.
        var pivots = contents ? sheet.Pivots.All.Where(p => areas.Any(a => a.Contains(p.Full))).ToList() : [];
        foreach (var a in areas)
        {
            if (pivots.Count == 0 || sheet.Pivots.All.Any(p => p.Overlaps(a) && !pivots.Contains(p)))
            {
                CheckCells(sheet, a, contents);
            }
            else
            {
                CheckCells(sheet, a, false);
                CheckArrays(sheet, a);
            }
        }
        if (IsGuarded(sheet) && formats)
        {
            // What it was meant for would be lost with the lock: a cell to write into has to stay one.
            formats = sheet.Lock.May.HasFlag(Permissions.Cells);
        }
        Do(contents ? "undo.clear" : "undo.clearFormats", sheet, areas[0], () =>
        {
            Tell(sheet, areas);
            var locks = formats ? LocksOf(sheet, areas) : null;
            foreach (var p in pivots)
            {
                ForgetPivot(p);
            }
            var shown = WithoutFiltered(sheet, areas);
            foreach (var a in shown)
            {
                foreach (var (r, c, cell) in sheet.Cells.In(a).ToList())
                {
                    var style = formats ? 0 : cell.Style;
                    Book.Put(sheet, r, c, contents ? new Cell(CellValue.Empty, null, style) : cell.WithStyle(style));
                }
            }
            if (contents)
            {
                // Without its text a link would be a trap: nothing to see, but a click leads somewhere.
                DropLinks(sheet, shown);
            }
            foreach (var a in areas)
            {
                if (formats)
                {
                    WholeLines(sheet, a, 0);
                    ClearRules(sheet, a);
                    if (contents)
                    {
                        ClearChecks(sheet, a);
                        ClearSparks(sheet, p => a.Contains(p.Row, p.Col));
                    }
                    if (sheet.Merges.Any(m => a.Contains(m)))
                    {
                        Book.SetMerges(sheet, [.. sheet.Merges.Where(m => !a.Contains(m))]);
                    }
                }
                KeepColumnFormulas(sheet, a);
            }
            locks?.Invoke();
        });
    }

    /// <summary>Sets the format of whole rows or columns, for the cells that do not exist yet.</summary>
    private void WholeLines(Sheet sheet, Area a, int? style, StyleChange? change = null)
    {
        int? Of(int? old) => style is not null ? style == 0 ? null : style : Book.Styles.With(old ?? 0, change!);
        if (a.IsWholeCols)
        {
            Book.PutColumns(sheet, a.Col1, a.Col2, c => c with { Style = Of(c.Style) });
        }
        else if (a.IsWholeRows)
        {
            for (var r = a.Row1; r <= a.Row2; r++)
            {
                var p = sheet.Cells.Props(r);
                Book.PutRow(sheet, r, p with { Style = Of(p.Style) });
            }
        }
    }

    // ---- Looks ----

    public void SetStyle(Sheet sheet, IReadOnlyList<Area> areas, StyleChange change)
    {
        if (change.Format is { } format && !FormatRules.IsTaken(format) && !Book.Styles.Knows(format))
        {
            // With such a format in it the saved file would be damaged for Excel.
            change = change with { Format = FormatRules.Mended(format) ?? throw new EditRefusedException("refused.format") };
        }
        using var note = Note(sheet, areas, () => new FormatStep(change));
        foreach (var a in areas)
        {
            CheckCells(sheet, a, false);
        }
        if (change.Locked is not null || change.HidesFormula is not null)
        {
            // Else the protection could be taken off without the password.
            CheckOpen(sheet);
        }
        if (areas.Where(a => a is { IsWholeCols: false, IsWholeRows: false }).Sum(a => a.Count) > 3_000_000)
        {
            throw new EditRefusedException("refused.tooMany");
        }
        _places = areas;
        Do("undo.format", sheet, areas[0], () =>
        {
            // Whole columns are coloured as a whole: what is put in later is to look like the rest.
            foreach (var a in areas.Any(a => a.IsWholeCols) ? areas : WithoutFiltered(sheet, areas))
            {
                EachStyle(sheet, a, (_, _, style) => Book.Styles.With(style, change), (cell, style) => Restyled(cell, style, change));
                if (a.IsWholeCols || a.IsWholeRows)
                {
                    WholeLines(sheet, a, null, change);
                }
                if (change.FontSize is not null || change.FontName is not null || change.Raise is not null || change.Wrap is not null || change.Rotation is not null)
                {
                    foreach (var (row, data) in sheet.Cells.Rows(a.Row1, a.Row2).ToList())
                    {
                        if (data.Props is { Height: not null, CustomHeight: false } p)
                        {
                            Book.PutRow(sheet, row, p with { Height = null });
                        }
                    }
                }
            }
        });
    }

    /// <summary>Changes the format of every cell of an area; of whole rows and columns only of those that exist.</summary>
    /// <param name="sheet">The sheet.</param>
    /// <param name="a">The cells.</param>
    /// <param name="style">Their new format, from their place and the old one.</param>
    /// <param name="dress">Gives a cell the format; null: nothing else changes on it.</param>
    private void EachStyle(Sheet sheet, Area a, Func<int, int, int, int> style, Func<Cell, int, Cell>? dress = null)
    {
        dress ??= (cell, now) => cell.WithStyle(now);
        if (a.IsWholeCols || a.IsWholeRows)
        {
            foreach (var (r, c, cell) in sheet.Cells.In(a).ToList())
            {
                Book.Put(sheet, r, c, dress(cell, style(r, c, cell.Style)));
            }
            if (a.IsWholeCols)
            {
                // Where a formatted row crosses the column the cell needs a format of its own.
                foreach (var (r, data) in sheet.Cells.Rows().Where(x => x.Data.Props.Style is not null).ToList())
                {
                    for (var c = a.Col1; c <= Math.Min(a.Col2, a.Col1 + 1000); c++)
                    {
                        if (data.Get(c) is null)
                        {
                            Book.Put(sheet, r, c, new Cell(CellValue.Empty, null, style(r, c, data.Props.Style!.Value)));
                        }
                    }
                }
            }
            else
            {
                foreach (var span in sheet.Columns.Where(x => x.Style is not null && x.Last - x.First < 1000))
                {
                    for (var r = a.Row1; r <= a.Row2; r++)
                    {
                        for (var c = span.First; c <= span.Last; c++)
                        {
                            if (sheet.Cells.Get(r, c) is null)
                            {
                                Book.Put(sheet, r, c, new Cell(CellValue.Empty, null, style(r, c, sheet.Cells.Props(r).Style ?? span.Style!.Value)));
                            }
                        }
                    }
                }
            }
            return;
        }
        for (var r = a.Row1; r <= a.Row2; r++)
        {
            WorkGuard.Tick(a.Cols);
            for (var c = a.Col1; c <= a.Col2; c++)
            {
                var cell = sheet.Cells.Get(r, c);
                var old = sheet.StyleAt(r, c);
                var now = style(r, c, old);
                // Letters with looks of their own may change though the cell does not.
                if (now != old || cell?.Extra?.Rich is not null)
                {
                    Book.Put(sheet, r, c, cell is null ? new Cell(CellValue.Empty, null, now) : dress(cell, now));
                }
            }
        }
    }

    public void SetBorders(Sheet sheet, IReadOnlyList<Area> areas, BorderKind kind, LineStyle line = LineStyle.Thin, Rgb? color = null)
    {
        using var note = Note(sheet, areas, () => new BorderStep(kind, line, color));
        foreach (var a in areas)
        {
            CheckCells(sheet, a, false);
        }
        if (areas.Where(a => a is { IsWholeCols: false, IsWholeRows: false }).Sum(a => a.Count) > 3_000_000)
        {
            throw new EditRefusedException("refused.tooMany");
        }
        var edge = new Edge(kind == BorderKind.ThickOutline ? LineStyle.Medium : line, color);
        Do("undo.border", sheet, areas[0], () =>
        {
            foreach (var given in areas)
            {
                // Lines around whole columns end where the content does.
                var a = given.IsWholeCols || given.IsWholeRows ? given.Intersect(sheet.UsedArea) ?? given with { Row2 = given.Row1, Col2 = given.Col1 } : given;
                EachStyle(sheet, a, (r, c, style) =>
                {
                    Edge? Side(bool outer, bool only) => kind switch
                    {
                        BorderKind.None => default(Edge),
                        BorderKind.All => edge,
                        BorderKind.Outline or BorderKind.ThickOutline => outer ? edge : null,
                        BorderKind.Inside => outer ? null : edge,
                        _ => only && outer ? edge : null,
                    };
                    return Book.Styles.With(style, new StyleChange
                    {
                        Top = Side(r == a.Row1, kind is BorderKind.Top or BorderKind.TopAndBottom),
                        Bottom = Side(r == a.Row2, kind is BorderKind.Bottom or BorderKind.TopAndBottom),
                        Left = Side(c == a.Col1, kind == BorderKind.Left),
                        Right = Side(c == a.Col2, kind == BorderKind.Right),
                    });
                });
                // The neighbours' own lines at the same edge would show otherwise.
                if (kind == BorderKind.None)
                {
                    Neighbours(a);
                }
            }
        });

        void Neighbours(Area a)
        {
            void One(int r, int c, StyleChange change)
            {
                if (r >= 0 && c >= 0 && sheet.Cells.Get(r, c) is { } cell)
                {
                    Book.Put(sheet, r, c, cell.WithStyle(Book.Styles.With(cell.Style, change)));
                }
            }
            for (var c = a.Col1; c <= a.Col2; c++)
            {
                One(a.Row1 - 1, c, new StyleChange { Bottom = default(Edge) });
                One(a.Row2 + 1, c, new StyleChange { Top = default(Edge) });
            }
            for (var r = a.Row1; r <= a.Row2; r++)
            {
                One(r, a.Col1 - 1, new StyleChange { Right = default(Edge) });
                One(r, a.Col2 + 1, new StyleChange { Left = default(Edge) });
            }
        }
    }

    // ---- Sizes ----

    /// <summary>In characters; null brings back the default.</summary>
    /// <param name="custom">The user has chosen this width; otherwise the column may still grow with its content.</param>
    public void SetWidth(Sheet sheet, int first, int last, double? width, bool custom = true)
    {
        if (custom)
        {
            CheckMay(sheet, Permissions.Columns);
        }
        // A column that grows with its content does so by itself when the content is put in again.
        using var note = Note(sheet, ColsOf(first, last), () => custom ? new WidthStep(width) : null);
        Do("undo.width", sheet, new Area(0, first, 0, last), () =>
            Book.PutColumns(sheet, first, last, c => c with { Width = width is { } w ? Math.Clamp(Math.Round(w, 7), 0, 255) : null, CustomWidth = custom && width is not null, Hidden = width == 0 }));
    }

    private static Area ColsOf(int first, int last) => new(0, first, A1.MaxRows - 1, last);

    private static Area RowsOf(int first, int last) => new(first, 0, last, A1.MaxCols - 1);

    /// <summary>Makes columns as wide as what is in them, as the screen measures it; they may still grow later.</summary>
    /// <param name="sheet">The sheet.</param>
    /// <param name="first">The first column.</param>
    /// <param name="last">The last one.</param>
    /// <param name="best">The width a column needs, in characters; null when it is empty.</param>
    public void FitWidth(Sheet sheet, int first, int last, Func<int, double?> best)
    {
        CheckMay(sheet, Permissions.Columns);
        using var note = Note(sheet, ColsOf(first, last), () => new FitWidthStep());
        Do("undo.width", sheet, new Area(0, first, 0, last), () =>
        {
            for (var c = first; c <= Math.Min(last, sheet.UsedArea.Col2); c++)
            {
                if (best(c) is { } w)
                {
                    // Room for the filter button beside a header.
                    SetWidth(sheet, c, c, Math.Min(255, w + (sheet.Filters.Any(f => c >= f.Area.Col1 && c <= f.Area.Col2) ? 3 : 0)), custom: false);
                }
            }
        });
    }

    /// <summary>In points; null makes the row follow its content.</summary>
    public void SetHeight(Sheet sheet, int first, int last, double? height)
    {
        CheckMay(sheet, Permissions.Rows);
        using var note = Note(sheet, RowsOf(first, last), () => new HeightStep(height));
        Do("undo.height", sheet, new Area(first, 0, last, 0), () =>
        {
            for (var r = first; r <= Math.Min(last, first + 200_000); r++)
            {
                var p = sheet.Cells.Props(r);
                Book.PutRow(sheet, r, p with { Height = height is { } h ? Math.Clamp(h, 0, 409) : null, CustomHeight = height is not null, Hidden = height == 0 });
            }
        });
    }

    public void HideRows(Sheet sheet, int first, int last, bool hidden)
    {
        CheckMay(sheet, Permissions.Rows);
        using var note = Note(sheet, RowsOf(first, last), () => new HideStep(true, hidden));
        Do(hidden ? "undo.hide" : "undo.show", sheet, RowsOf(first, last), () =>
        {
            // Showing everything needs to look only at the rows that exist.
            foreach (var r in hidden ? Enumerable.Range(first, last - first + 1) : sheet.Cells.Rows(first, last).Where(x => x.Data.Props.Hidden).Select(x => x.Row).ToList())
            {
                Book.PutRow(sheet, r, sheet.Cells.Props(r) is var p && !hidden && p.Height == 0 ? p with { Hidden = false, Height = null, CustomHeight = false } : p with { Hidden = hidden });
            }
        });
    }

    public void HideCols(Sheet sheet, int first, int last, bool hidden)
    {
        CheckMay(sheet, Permissions.Columns);
        using var note = Note(sheet, ColsOf(first, last), () => new HideStep(false, hidden));
        Do(hidden ? "undo.hide" : "undo.show", sheet, ColsOf(first, last), () =>
            Book.PutColumns(sheet, first, last, c => c with { Hidden = hidden, Width = !hidden && c.Width is 0 ? null : c.Width }));
    }

    // ---- Merged cells ----

    public void Merge(Sheet sheet, Area area, bool center)
    {
        if (area.IsSingle)
        {
            return;
        }
        if (area.Count > 3_000_000)
        {
            throw new EditRefusedException("refused.tooMany");
        }
        using var note = Note(sheet, area, () => new MergeStep(true, center));
        CheckOpen(sheet);
        CheckCells(sheet, area);
        if (Book.Tables.Any(t => t.Sheet == sheet && t.Area.Overlaps(area)))
        {
            throw new EditRefusedException("refused.mergeTable");
        }
        if (sheet.Merges.Any(m => m.Overlaps(area) && !area.Contains(m)))
        {
            throw new EditRefusedException("refused.mergeOverlap");
        }
        Do("undo.merge", sheet, area, () =>
        {
            // The first value stays, moved into the top left cell.
            var first = sheet.Cells.In(area).FirstOrDefault(c => c.Cell.Formula is not null || !c.Cell.Constant.IsEmpty);
            var style = sheet.StyleAt(first.Cell is null ? area.Row1 : first.Row, first.Cell is null ? area.Col1 : first.Col);
            style = center ? Book.Styles.With(style, new StyleChange { HAlign = HAlign.Center }) : style;
            var kept = first.Cell is null ? new Cell(CellValue.Empty, null, style)
                : first.Cell.Formula is { } f ? new Cell(CellValue.Empty, f.With(Follow(f.Tree, new Host(sheet, first.Row, first.Col), new Host(sheet, area.Row1, area.Col1)), null, false), style)
                : new Cell(first.Cell.Constant, null, style, first.Cell.Extra);
            foreach (var (r, c, _) in sheet.Cells.In(area).ToList())
            {
                Book.Put(sheet, r, c, null);
            }
            for (var r = area.Row1; r <= area.Row2; r++)
            {
                for (var c = area.Col1; c <= area.Col2; c++)
                {
                    Book.Put(sheet, r, c, r == area.Row1 && c == area.Col1 ? kept : new Cell(CellValue.Empty, null, style));
                }
            }
            Book.SetMerges(sheet, [.. sheet.Merges.Where(m => !area.Contains(m)), area]);
        });
    }

    public void Unmerge(Sheet sheet, Area area)
    {
        CheckOpen(sheet);
        using var note = Note(sheet, area, () => new MergeStep(false, false));
        Do("undo.unmerge", sheet, area, () =>
        {
            if (sheet.Merges.Any(m => m.Overlaps(area)))
            {
                Book.SetMerges(sheet, [.. sheet.Merges.Where(m => !m.Overlaps(area))]);
            }
        });
    }

    private Node? Follow(Node? tree, Host from, Host to) => tree is null ? null : Rewriter.Follow(tree, Book, from, to, (s, a) => (s, a));

    // ---- View ----

    /// <summary>Keeps rows at the top and columns at the left in sight; zeros let everything scroll again.</summary>
    public void Freeze(Sheet sheet, int rows, int cols)
    {
        using var note = Note(sheet, [], () => new FreezeStep(rows, cols));
        ChangeView(sheet, "undo.freeze", view =>
        {
            var n = view.Name.Namespace;
            var top = sheet.ScrolledTo;
            if (rows == 0 && cols == 0)
            {
                SheetWindow.Join(view);
                return;
            }
            view.Elements(n + "pane").Remove();
            // The first rows and columns of the sheet are meant, wherever it is scrolled to: Excel would freeze those that are seen first.
            view.SetAttributeValue("topLeftCell", null);
            if (SheetWindow.KindOf(view) == ViewKind.Pages)
            {
                // There are no rows that stay in sight among sheets of paper.
                SheetWindow.SetKind(view, ViewKind.Normal);
            }
            var active = rows > 0 && cols > 0 ? "bottomRight" : rows > 0 ? "bottomLeft" : "topRight";
            var pane = new XElement(n + "pane");
            if (cols > 0)
            {
                pane.SetAttributeValue("xSplit", cols);
            }
            if (rows > 0)
            {
                pane.SetAttributeValue("ySplit", rows);
            }
            pane.SetAttributeValue("topLeftCell", A1.Cell(Math.Max(top.Row, rows), Math.Max(top.Col, cols)));
            pane.SetAttributeValue("activePane", active);
            pane.SetAttributeValue("state", "frozen");
            view.Elements(n + "selection").Remove();
            view.AddFirst(pane);
            var panes = rows > 0 && cols > 0 ? new[] { "topRight", "bottomLeft", "bottomRight" } : [active];
            pane.AddAfterSelf(panes.Select(p => new XElement(n + "selection", new XAttribute("pane", p))));
        });
    }

    /// <summary>Cuts the window of a sheet into two or four parts that scroll on their own, or makes it whole again. Rows and columns that stay in sight are let go for that.</summary>
    /// <param name="sheet">The sheet.</param>
    /// <param name="cut">Where; null for a whole one.</param>
    public void CutWindow(Sheet sheet, WindowCut? cut)
    {
        CheckWorksheet(sheet);
        cut = cut is { Down: > 0 } or { Across: > 0 } ? new WindowCut(Math.Clamp(cut.Down, 0, WindowCut.Most), Math.Clamp(cut.Across, 0, WindowCut.Most)) : null;
        using var note = Note(sheet, [], () => new CutWindowStep(cut?.Down ?? 0, cut?.Across ?? 0));
        if (WindowCut.IsSame(cut, sheet.Cut))
        {
            note?.Keep();
            return;
        }
        ChangeView(sheet, cut is null ? "undo.uncutWindow" : "undo.cutWindow", view => SheetWindow.SetCut(sheet, view, cut, sheet.Zoom));
    }

    /// <summary>Shows a sheet in the usual way, with the breaks between its pages, or as sheets of paper.</summary>
    /// <param name="sheet">The sheet.</param>
    /// <param name="kind">How.</param>
    /// <param name="rows">Rows that stay at the top again, when it goes back to the usual way.</param>
    /// <param name="cols">Columns that stay at the left again.</param>
    public void LookAt(Sheet sheet, ViewKind kind, int rows = 0, int cols = 0)
    {
        CheckWorksheet(sheet);
        using var note = Note(sheet, [], () => new LookAtStep(kind) { Rows = rows > 0 ? rows : null, Cols = cols > 0 ? cols : null });
        if (sheet.ViewAs == kind)
        {
            note?.Keep();
            return;
        }
        Do("undo.view", sheet, Area.Of(0, 0), () =>
        {
            var cut = sheet.Cut;
            ChangeView(sheet, "undo.view", view =>
            {
                SheetWindow.SetKind(view, kind);
                if (cut is not null)
                {
                    // It is kept in the pixels of the screen: with the zoom of the other view the same rows need another place.
                    SheetWindow.SetCut(sheet, view, cut, SheetWindow.ZoomOf(view, kind)!.Value);
                }
            });
            if (kind != ViewKind.Pages && (rows > 0 || cols > 0) && sheet.Cut is null && sheet is { FrozenRows: 0, FrozenCols: 0 })
            {
                Freeze(sheet, rows, cols);
            }
        });
    }

    private static void CheckWorksheet(Sheet sheet)
    {
        if (!sheet.IsWorksheet)
        {
            throw new EditRefusedException("refused.notWorksheet");
        }
    }

    public void ShowGridLines(Sheet sheet, bool on)
    {
        using var note = Note(sheet, [], () => new GridLinesStep(on));
        ChangeView(sheet, "undo.view", v => v.SetAttributeValue("showGridLines", on ? null : 0));
    }

    private void ChangeView(Sheet sheet, string name, Action<XElement> change) => Do(name, sheet, Area.Of(0, 0), () =>
    {
        var n = sheet.Xml.Name.Namespace;
        var views = sheet.Element("sheetViews") is { } old ? new XElement(old) : new XElement(n + "sheetViews");
        if (views.Elements().FirstOrDefault() is not { } view)
        {
            views.Add(view = new XElement(n + "sheetView", new XAttribute("workbookViewId", 0)));
        }
        change(view);
        Book.SetXml(sheet, "sheetViews", views);
    });

    // ---- Tables ----

    /// <summary>The file must repeat the header cells of a table word for word, so changed headers are carried over.</summary>
    private void KeepTableHeaders(Sheet sheet)
    {
        // Each is looked up anew: renaming the columns of one table can change the formulas noted in another.
        foreach (var part in Book.Tables.Where(t => t.Sheet == sheet && t.HeaderRows > 0).Select(t => t.Part).ToList())
        {
            var t = Table(part);
            var names = new List<string>();
            var changed = false;
            for (var i = 0; i < t.Columns.Count; i++)
            {
                int row = t.Area.Row1, col = t.Area.Col1 + i;
                var v = sheet.Cells.Get(row, col)?.Value ?? CellValue.Empty;
                var text = v.IsText ? v.Text : NumberFormat.For(Book.Styles[sheet.StyleAt(row, col)].Format).Format(v, Book.Culture, Book.Date1904).Text;
                if (text.Length == 0)
                {
                    text = t.Columns[i].Length > 0 && !names.Contains(t.Columns[i], StringComparer.OrdinalIgnoreCase) ? t.Columns[i] : (Hungarian ? "Oszlop" : "Column") + (i + 1);
                }
                var free = text;
                for (var n = 2; names.Contains(free, StringComparer.OrdinalIgnoreCase); n++)
                {
                    free = text + n;
                }
                names.Add(free);
                if (!v.IsText || v.Text != free)
                {
                    Book.Put(sheet, row, col, new Cell(free, null, sheet.StyleAt(row, col)));
                }
                changed |= free != t.Columns[i];
            }
            if (!changed)
            {
                continue;
            }
            var xml = new XElement(t.Xml);
            var renamed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (c, i) in xml.Element(xml.Name.Namespace + "tableColumns")!.Elements().Select((c, i) => (c, i)))
            {
                c.SetAttributeValue("name", TableInfo.Escape(names[i]));
                if (names[i] != t.Columns[i])
                {
                    renamed.TryAdd(t.Columns[i], names[i]);
                }
            }
            Book.SetTables([.. Book.Tables.Select(x => x.Part == part ? x.WithXml(xml) : x)]);
            string? Now(string? column) => column is not null && renamed.TryGetValue(column, out var n) ? n : column;
            Node Rename(Node node, Host here) => Rewriter.Rewrite(node, x =>
                x is TableNode r && Is(r, here, t) && (Now(r.FirstColumn) != r.FirstColumn || Now(r.LastColumn) != r.LastColumn)
                    ? r with { FirstColumn = Now(r.FirstColumn), LastColumn = Now(r.LastColumn) } : x);
            RewriteFormulas((node, here, _) => Rename(node, here));
            RewriteTables(Rename);
        }
    }

    /// <summary>Rewrites the formulas of all cells and names.</summary>
    private void RewriteFormulas(Func<Node, Host, Host, Node> f)
    {
        foreach (var s in Book.Sheets.Where(s => s.IsWorksheet))
        {
            foreach (var (r, c, cell) in s.Cells.In(Area.Whole).Where(x => x.Cell.Formula?.Tree is not null).ToList())
            {
                var formula = cell.Formula!;
                var here = new Host(s, r, c);
                var tree = f(formula.Tree!, here, here);
                if (!ReferenceEquals(tree, formula.Tree))
                {
                    Book.Put(s, r, c, new Cell(cell.Constant, formula.With(tree, formula.ArrayArea, true), cell.Style, cell.Extra));
                }
            }
        }
        var names = Book.Names.Select(n => n.Tree is null ? n : n.WithTree(f(n.Tree, new Host(n.Scope, 0, 0), new Host(n.Scope, 0, 0)))).ToList();
        if (!names.SequenceEqual(Book.Names, ReferenceEqualityComparer.Instance))
        {
            Book.SetNames(names);
        }
    }

    internal static string Invariant(double v) => v.ToString("R", CultureInfo.InvariantCulture);
}
