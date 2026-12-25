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

/// <summary>A column to sort by, counted from the first column of the sorted area.</summary>
public readonly record struct SortKey(int Column, bool Descending);

/// <summary>A condition such as "greater than 5" or "begins with A".</summary>
public sealed record FilterRule(string Operator, string Value);

/// <summary>What a filtered column shows: chosen texts, or up to two conditions.</summary>
public sealed record FilterChoice
{
    /// <summary>The texts shown (as they are displayed); null when rules are used.</summary>
    public IReadOnlyCollection<string>? Values { get; init; }

    /// <summary>With <see cref="Values"/>: the empty cells are shown as well.</summary>
    public bool Blanks { get; init; }

    public IReadOnlyList<FilterRule> Rules { get; init; } = [];

    /// <summary>Both rules must hold (otherwise one is enough).</summary>
    public bool And { get; init; } = true;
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

    public void Sort(Sheet sheet, Area area, IReadOnlyList<SortKey> keys, bool header)
    {
        if (area.IsWholeCols || area.IsWholeRows)
        {
            area = area.Intersect(sheet.UsedArea) ?? Area.Of(0, 0);
        }
        var data = header ? area with { Row1 = area.Row1 + 1 } : area;
        if (data.Rows < 2 || keys.Count == 0)
        {
            return;
        }
        using var note = Note(sheet, area, () => new SortStep([.. keys.Select(k => new SortBy(RefOf(new ListPlace(sheet, area, header), k.Column), k.Descending))], header));
        CheckCells(sheet, data);
        if (SubtotalRows(new ListPlace(sheet, area, header)).Count > 0)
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
        // Rows a filter hides stay where they are.
        var rows = Enumerable.Range(data.Row1, data.Rows).Where(r => !(sheet.Cells.Props(r).Hidden && sheet.IsFilteredRow(r))).ToList();
        var eval = new Eval(Book, sheet, 0, 0);
        var values = rows.Select(r => keys.Select(k => sheet.ValueAt(r, data.Col1 + k.Column)).ToArray()).ToList();
        var order = Enumerable.Range(0, rows.Count).ToList();
        order.Sort((x, y) =>
        {
            for (var i = 0; i < keys.Count; i++)
            {
                var d = FunctionTable.SortOrder(eval, values[x][i], values[y][i], keys[i].Descending);
                if (d != 0)
                {
                    return d;
                }
            }
            return x.CompareTo(y);
        });
        if (order.Select((o, i) => o == i).All(same => same))
        {
            note?.Keep();
            return;
        }
        Do("undo.sort", sheet, area, () =>
        {
            var old = rows.Select(r => Enumerable.Range(data.Col1, data.Cols).Select(c => sheet.Cells.Get(r, c)).ToArray()).ToList();
            var place = new Dictionary<int, int>();
            for (var i = 0; i < rows.Count; i++)
            {
                var from = order[i];
                place[rows[from]] = rows[i];
                if (from == i)
                {
                    continue;
                }
                for (var c = 0; c < data.Cols; c++)
                {
                    var cell = old[from][c];
                    if (cell?.Formula is { Kind: FormulaKind.Normal, CanCalculate: true } moved && cell.Extra is null && old[i][c] is { Formula: { Kind: FormulaKind.Normal, CanCalculate: true } here, Extra: null } there
                        && there.Style == cell.Style && moved.Attributes is null && here.Attributes is null
                        && ReferenceEquals(moved.Tree, here.Tree) && ReferenceEquals(SortedTree(moved.Tree, sheet, rows[from], rows[i], data.Col1 + c), here.Tree))
                    {
                        // Every row of a list has the same formula: the one that stands there already does just as well.
                        continue;
                    }
                    Book.Put(sheet, rows[i], data.Col1 + c, cell?.Formula is { } f
                        ? new Cell(cell.Constant, f.With(SortedTree(f.Tree, sheet, rows[from], rows[i], data.Col1 + c), f.Kind == FormulaKind.Array ? Area.Of(rows[i], data.Col1 + c) : f.ArrayArea, false), cell.Style, cell.Extra) : cell);
                }
            }
            MoveNotes(sheet, p => data.Contains(p) && place.TryGetValue(p.Row, out var now) ? p with { Row = now } : p);
        });
    }

    /// <summary>
    /// A sorted formula keeps looking at its own row; references to other sheets or to other rows stay on the cells they
    /// meant (Excel lets those slip, a well-known trap).
    /// </summary>
    private Node? SortedTree(Node? tree, Sheet sheet, int from, int to, int col) => tree is null ? null : Rewriter.Rewrite(tree, n =>
    {
        if (n is not AreaNode a || a.Shape == AreaShape.Cols || a.Row1.Abs && a.Row2.Abs || a.At(from, col) is not { } area)
        {
            return n;
        }
        var own = a.Sheet is null || Book.FindSheet(a.Sheet.Name) == sheet;
        return own && area.Row1 == from && area.Row2 == from ? n : AreaNode.From(a.Sheet, area, a.Shape, (a.Row1.Abs, a.Col1.Abs, a.Row2.Abs, a.Col2.Abs), to, col);
    });

    // ---- Filter ----

    /// <summary>Puts filter buttons on the first row of an area, or takes them (and the filtering) away.</summary>
    public void ToggleFilter(Sheet sheet, Area selection)
    {
        CheckFilter(sheet);
        var table = Book.TableAt(sheet, selection.Row1, selection.Col1);
        using var note = Note(sheet, selection, () => new FilterButtonsStep(!sheet.Filters.Any(f => f.Table?.Part == table?.Part)));
        // In a table its own filter is meant, elsewhere the one of the sheet.
        if (sheet.Filters.FirstOrDefault(f => f.Table?.Part == table?.Part) is { Filter: not null } f)
        {
            Do("undo.filter", sheet, f.Area, () =>
            {
                PutFilter(sheet, f.Table, null);
                ShowRows(sheet, f.Area);
            });
            return;
        }
        if (table is { HeaderRows: 0 })
        {
            throw new EditRefusedException("refused.tableNoHeader");
        }
        var area = table is not null ? table.Area with { Row2 = table.Area.Row2 - table.TotalsRows } : selection.IsSingle || selection.IsWholeCols || selection.IsWholeRows ? ListRegion(sheet, selection) : selection;
        if (!Book.Calculator.ValuesIn(sheet, area).Any())
        {
            throw new EditRefusedException("refused.filterEmpty");
        }
        if (table is null && Book.Tables.FirstOrDefault(t => t.Sheet == sheet && t.Area.Overlaps(area)) is { } near)
        {
            // Tables have filters of their own. With another one over them the file is damaged for Excel.
            throw new EditRefusedException("refused.filterTable", near.Name);
        }
        // It would hide rows of the results, totals among them; a pivot table has filters of its own.
        CheckPivots(sheet, area);
        Do("undo.filter", sheet, area, () => PutFilter(sheet, table, new XElement(Sheet.Ns + "autoFilter", new XAttribute("ref", A1.Range(area)))));
    }

    private static void CheckFilter(Sheet sheet)
    {
        if (!sheet.IsWorksheet)
        {
            throw new EditRefusedException("refused.notWorksheet");
        }
        if (sheet.IsProtected)
        {
            throw new EditRefusedException("refused.protected");
        }
    }

    private void PutFilter(Sheet sheet, TableInfo? table, XElement? filter)
    {
        if (table is null)
        {
            Book.SetXml(sheet, "autoFilter", filter);
            SetBuiltIn(sheet, "_xlnm._FilterDatabase", filter is null ? null : Printer.SheetPrefix(new SheetSpec(sheet.Name)) + A1.AbsRange(A1.Ranges((string?)filter.Attribute("ref"))[0]), true);
            return;
        }
        var xml = new XElement(table.Xml);
        var n = xml.Name.Namespace;
        xml.Element(n + "autoFilter")?.Remove();
        if (filter is not null)
        {
            xml.AddFirst(filter);
        }
        Book.SetTables([.. Book.Tables.Select(t => t.Part == table.Part ? t.WithXml(xml) : t)]);
    }

    private void ShowRows(Sheet sheet, Area area)
    {
        foreach (var r in sheet.Cells.Rows(area.Row1 + 1, area.Row2).Where(x => x.Data.Props.Hidden).Select(x => x.Row).ToList())
        {
            Book.PutRow(sheet, r, sheet.Cells.Props(r).WithHidden(false));
        }
    }

    /// <summary>The filter that has its buttons in a cell's row, with the number of the column in it.</summary>
    public static (Area Area, XElement Filter, TableInfo? Table, int Column)? FilterAt(Sheet sheet, int row, int col)
    {
        foreach (var f in sheet.Filters)
        {
            if (row == f.Area.Row1 && col >= f.Area.Col1 && col <= f.Area.Col2)
            {
                return (f.Area, f.Filter, f.Table, col - f.Area.Col1);
            }
        }
        return null;
    }

    public static bool HasCondition(XElement filter, int column) => filter.Elements().Any(e => e.Name.LocalName == "filterColumn" && (string?)e.Attribute("colId") == column.ToString(CultureInfo.InvariantCulture));

    /// <summary>The different texts of a filtered column in order, with whether each is shown; those other columns hide are left out.</summary>
    public (List<(string Text, bool Shown)> Values, bool HasBlanks, bool BlanksShown) FilterValues(Sheet sheet, Area area, XElement filter, int column)
    {
        var others = Conditions(sheet, area, filter).Where(c => c.Column != column).ToList();
        var own = Conditions(sheet, area, filter).Find(c => c.Column == column).Test;
        var found = new Dictionary<string, (CellValue Value, bool Shown)>(StringComparer.CurrentCultureIgnoreCase);
        bool blanks = false, blanksShown = own is null;
        for (var r = area.Row1 + 1; r <= Math.Min(area.Row2, sheet.UsedArea.Row2); r++)
        {
            if (others.Exists(o => !o.Test(r)))
            {
                continue;
            }
            var v = sheet.ValueAt(r, area.Col1 + column);
            var text = Shown(sheet, r, area.Col1 + column);
            var shown = own is null || own(r);
            if (text.Trim().Length == 0)
            {
                blanks = true;
                blanksShown |= shown;
            }
            else if (!found.TryGetValue(text, out var x) || !x.Shown && shown)
            {
                found[text] = (v, shown);
            }
        }
        var eval = new Eval(Book, sheet, 0, 0);
        return ([.. found.OrderBy(f => f.Value.Value, Comparer<CellValue>.Create((x, y) => FunctionTable.SortOrder(eval, x, y, false))).Select(f => (f.Key, f.Value.Shown))], blanks, blanksShown);
    }

    /// <summary>Sets what a column shows (null: everything) and hides the rows that do not fit.</summary>
    public void SetFilter(Sheet sheet, Area area, TableInfo? table, int column, FilterChoice? choice)
    {
        CheckFilter(sheet);
        if (sheet.Filters.FirstOrDefault(f => f.Area == area).Filter is not { } old)
        {
            return;
        }
        using var note = Note(sheet, area, () => new FilterStep(RefOf(new ListPlace(sheet, area, true), column), choice));
        var filter = new XElement(old);
        var n = filter.Name.Namespace;
        filter.Elements(n + "filterColumn").Where(e => (string?)e.Attribute("colId") == column.ToString(CultureInfo.InvariantCulture)).Remove();
        if (choice is not null)
        {
            var e = new XElement(n + "filterColumn", new XAttribute("colId", column));
            if (choice.Values is { } values)
            {
                e.Add(new XElement(n + "filters", choice.Blanks ? new XAttribute("blank", 1) : null, FilterItems(sheet, area with { Row1 = area.Row1 + 1 }, column, values, n)));
            }
            else
            {
                e.Add(new XElement(n + "customFilters", choice.And && choice.Rules.Count > 1 ? new XAttribute("and", 1) : null,
                    choice.Rules.Take(2).Select(r => new XElement(n + "customFilter", r.Operator == "equal" ? null : new XAttribute("operator", r.Operator), new XAttribute("val", RuleText(r.Value))))));
            }
            var after = filter.Elements(n + "filterColumn").LastOrDefault(x => int.TryParse((string?)x.Attribute("colId"), out var id) && id < column);
            if (after is null)
            {
                filter.AddFirst(e);
            }
            else
            {
                after.AddAfterSelf(e);
            }
        }
        // An area whose list has grown since is filtered to its new end.
        var grown = table is null && area.Row2 < A1.MaxRows - 1 ? ListRegion(sheet, area) : area;
        var whole = table is null ? area with { Row2 = Math.Max(area.Row2, grown.Row2) } : area;
        if (whole.Row2 > area.Row2)
        {
            // Not into a table or a pivot table below: those have filters of their own, and Excel takes a file with one over them for damaged.
            var added = whole with { Row1 = area.Row2 + 1 };
            foreach (var other in Book.Tables.Where(t => t.Sheet == sheet).Select(t => t.Area).Concat(PivotAreas(sheet)).Where(o => o.Overlaps(added)))
            {
                whole = whole with { Row2 = Math.Max(area.Row2, Math.Min(whole.Row2, other.Row1 - 1)) };
            }
        }
        filter.SetAttributeValue("ref", A1.Range(whole));
        Do("undo.filter", sheet, whole, () =>
        {
            // Conditions this program cannot judge keep the rows as they are.
            var before = Conditions(sheet, area, old);
            PutFilter(sheet, table, filter);
            Apply(sheet, whole, filter, before);
        });

        string RuleText(string v) => InputParser.TryNumber(v, Book.Culture, Book.Date1904, out var number) ? Invariant(number) : v;
    }

    /// <summary>What a filter lets through, as Excel writes it: texts as they are shown, but days as days, for a day written as a text means nothing to Excel.</summary>
    private IEnumerable<XElement> FilterItems(Sheet sheet, Area area, int column, IReadOnlyCollection<string> values, XNamespace n)
    {
        var wanted = values.ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        var days = new Dictionary<string, HashSet<(int Year, int Month, int Day, int Seconds)>>(StringComparer.CurrentCultureIgnoreCase);
        var texts = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
        foreach (var (row, col, v) in Book.Calculator.ValuesIn(sheet, new Area(area.Row1, area.Col1 + column, area.Row2, area.Col1 + column)))
        {
            if (v.IsNumber && PivotData.IsDateFormat(Book.Styles[sheet.StyleAt(row, col)].Format) && (Book.Date1904 ? v.Number + Serial.Offset1904 : v.Number) is >= 1 and < Serial.Max + 1 and var serial && Shown(sheet, row, col) is var text && wanted.Contains(text))
            {
                var (y, m, d) = Serial.Date(serial);
                (days.TryGetValue(text, out var known) ? known : days[text] = []).Add((y, m, d, (int)Math.Round((serial - Math.Floor(serial)) * 86400)));
            }
            else if (v.IsText && wanted.Contains(v.Text))
            {
                // The same day, but written as a text.
                texts.Add(v.Text);
            }
        }
        foreach (var v in values.Where(v => !days.ContainsKey(v) || texts.Contains(v)))
        {
            yield return new XElement(n + "filter", new XAttribute("val", v));
        }
        foreach (var (y, m, d, s) in days.Values.SelectMany(d => d).Distinct().Order())
        {
            yield return new XElement(n + "dateGroupItem", new XAttribute("year", y), new XAttribute("month", m), new XAttribute("day", d),
                s == 0 ? null : new object[] { new XAttribute("hour", s / 3600), new XAttribute("minute", s / 60 % 60), new XAttribute("second", s % 60) }, new XAttribute("dateTimeGrouping", s == 0 ? "day" : "second"));
        }
    }

    /// <summary>Every row is seen again; the filter buttons stay.</summary>
    public void ShowAll(Sheet sheet)
    {
        CheckFilter(sheet);
        using var note = Note(sheet, [], () => new ShowAllStep());
        note?.Keep();
        Do("undo.filter", sheet, sheet.Filters.Select(f => f.Area).FirstOrDefault(), () =>
        {
            foreach (var f in sheet.Filters.ToList())
            {
                foreach (var column in f.Filter.Elements().Where(e => e.Name.LocalName == "filterColumn").Select(e => (int?)e.Attribute("colId") ?? 0).ToList())
                {
                    SetFilter(sheet, f.Area, f.Table, column, null);
                }
            }
        });
    }

    /// <summary>Filters again, after the values have changed.</summary>
    public void Refilter(Sheet sheet)
    {
        CheckFilter(sheet);
        using var note = Note(sheet, [], () => new RefilterStep());
        note?.Keep();
        var filters = sheet.Filters.Where(f => f.Filter.Elements().Any(e => e.Name.LocalName == "filterColumn")).ToList();
        if (filters.Count > 0)
        {
            Do("undo.filter", sheet, filters[0].Area, () =>
            {
                foreach (var f in filters)
                {
                    Apply(sheet, f.Area, f.Filter, Conditions(sheet, f.Area, f.Filter));
                }
            });
        }
    }

    private void Apply(Sheet sheet, Area area, XElement filter, List<(int Column, Func<int, bool> Test, bool Known)> before)
    {
        var tests = Conditions(sheet, area, filter);
        var unknown = tests.Exists(t => !t.Known) || before.Exists(t => !t.Known && tests.Exists(x => x.Column == t.Column));
        for (var r = area.Row1 + 1; r <= area.Row2; r++)
        {
            var p = sheet.Cells.Props(r);
            var hidden = tests.Exists(t => t.Known && !t.Test(r)) || unknown && p.Hidden;
            if (p.Hidden != hidden)
            {
                Book.PutRow(sheet, r, p.WithHidden(hidden));
            }
        }
    }

    /// <summary>The conditions of a filter as tests of a row; those of a kind this program does not judge are marked.</summary>
    private List<(int Column, Func<int, bool> Test, bool Known)> Conditions(Sheet sheet, Area area, XElement filter)
    {
        var list = new List<(int, Func<int, bool>, bool)>();
        var eval = new Eval(Book, sheet, 0, 0);
        foreach (var column in filter.Elements().Where(e => e.Name.LocalName == "filterColumn"))
        {
            if (!int.TryParse((string?)column.Attribute("colId"), out var id) || column.Elements().FirstOrDefault() is not { } kind)
            {
                continue;
            }
            var col = area.Col1 + id;
            switch (kind.Name.LocalName)
            {
                case "filters":
                    var texts = new HashSet<string>(kind.Elements().Where(e => e.Name.LocalName == "filter").Select(e => (string?)e.Attribute("val") ?? ""), StringComparer.CurrentCultureIgnoreCase);
                    var dates = kind.Elements().Where(e => e.Name.LocalName == "dateGroupItem").ToList();
                    var blank = Sheet.Flag(kind, "blank", false);
                    list.Add((id, r =>
                    {
                        var v = sheet.ValueAt(r, col);
                        var text = Shown(sheet, r, col);
                        return text.Trim().Length == 0 ? blank : texts.Contains(text) || v.IsNumber && (dates.Exists(d => InGroup(d, v.Number)) || texts.Contains(NumberFormat.General(v.Number, CultureInfo.InvariantCulture)));
                    }, true));
                    break;
                case "customFilters":
                    var all = Sheet.Flag(kind, "and", false);
                    var rules = kind.Elements().Select(e => new Criterion(eval, ((string?)e.Attribute("operator") switch
                    {
                        "greaterThan" => ">",
                        "greaterThanOrEqual" => ">=",
                        "lessThan" => "<",
                        "lessThanOrEqual" => "<=",
                        "notEqual" => "<>",
                        _ => "=",
                    }) + Local((string?)e.Attribute("val") ?? ""))).ToList();
                    list.Add((id, r => sheet.ValueAt(r, col) is var v && (all ? rules.TrueForAll(x => x.Matches(v)) : rules.Exists(x => x.Matches(v))), true));
                    break;
                case "top10" when double.TryParse((string?)kind.Attribute("filterVal") ?? (string?)kind.Attribute("val"), NumberStyles.Float, CultureInfo.InvariantCulture, out var limit) && kind.Attribute("filterVal") is not null:
                    var top = Sheet.Flag(kind, "top", true);
                    list.Add((id, r => sheet.ValueAt(r, col) is { IsNumber: true } v && (top ? v.Number >= limit : v.Number <= limit), true));
                    break;
                default:
                    list.Add((id, r => !sheet.Cells.Props(r).Hidden, false));
                    break;
            }
        }
        return list;

        // In the file numbers have a decimal point whatever the language is.
        string Local(string v) => double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? NumberFormat.General(number, Book.Culture) : v;
    }

    private bool InGroup(XElement group, double serial)
    {
        serial = Book.Date1904 ? serial + Serial.Offset1904 : serial;
        if (serial is < 0 or > Serial.Max)
        {
            return false;
        }
        var (y, m, d) = Serial.Date(serial);
        var seconds = (int)Math.Round((serial - Math.Floor(serial)) * 86400);
        bool Is(string name, int value) => group.Attribute(name) is not { } a || int.TryParse(a.Value, out var v) && v == value;
        return Is("year", y) && Is("month", m) && Is("day", d) && Is("hour", seconds / 3600) && Is("minute", seconds / 60 % 60) && Is("second", seconds % 60);
    }
}
