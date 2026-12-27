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

/// <summary>Filters: their buttons, what a column shows, and which rows that leaves.</summary>
public sealed partial class Editor
{
    /// <summary>Puts filter buttons on the first row of an area, or takes them (and the filtering) away.</summary>
    public void ToggleFilter(Sheet sheet, Area selection)
    {
        CheckOpen(sheet);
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

    // ---- What a column has, and what of it is shown ----

    /// <summary>The different texts of a filtered column in order, with whether each is shown; those other columns hide are left out.</summary>
    public (IReadOnlyList<(string Text, bool Shown)> Values, bool HasBlanks, bool BlanksShown) FilterValues(Sheet sheet, Area area, XElement filter, int column)
    {
        var c = Content(sheet, area, filter, column, false);
        return (c.Values, c.HasBlanks, c.BlanksShown);
    }

    /// <summary>What there is to choose in a filtered column: texts, days, colours.</summary>
    public FilterContent FilterContentOf(Sheet sheet, Area area, XElement filter, int column) => Content(sheet, area, filter, column, true);

    private FilterContent Content(Sheet sheet, Area area, XElement filter, int column, bool all)
    {
        var tests = Conditions(sheet, area, filter);
        var others = tests.Where(c => c.Column != column).ToList();
        var own = tests.Find(c => c.Column == column).Test;
        var found = new Dictionary<string, (CellValue Value, bool Shown)>(StringComparer.CurrentCultureIgnoreCase);
        // In a long list the same thing stands in many cells: what it looks like is worked out once. With too many different ones that is no help.
        const int MostKnown = 50_000;
        // Colours that come from rules have to be worked out cell by cell; a list this long shows all it has.
        const int MostRuled = 100_000;
        const int MostColors = 30;
        var known = new Dictionary<(CellValue Value, int Style), bool>();
        var days = new Dictionary<int, (bool Shown, bool Hidden)>();
        var styles = new Dictionary<int, int>();
        var colors = new Dictionary<ColorChoice, int>();
        var isDay = DayStyles();
        var col = area.Col1 + column;
        var ruled = all && sheet.Rules.All.Any(x => x.IsDrawn && x.Areas.Any(a => a.Col1 <= col && a.Col2 >= col && a.Row2 > area.Row1 && a.Row1 <= area.Row2));
        bool blanks = false, blanksShown = own is null, numbers = false;
        for (var r = area.Row1 + 1; r <= Math.Min(area.Row2, sheet.UsedArea.Row2); r++)
        {
            if (others.Count > 0 && others.Exists(o => !o.Test(r)))
            {
                continue;
            }
            var v = sheet.ValueAt(r, col);
            var key = (Value: v, Style: sheet.StyleAt(r, col));
            if (all)
            {
                if (ruled && r - area.Row1 <= MostRuled && sheet.Rules.At(r, col)?.Change is { } change && (change.Fill is not null || change.Color is not null))
                {
                    var (fill, ink) = ColorsAt(sheet, r, col);
                    Count(new ColorChoice(fill), 1, fill is null && ColorIsOdd(sheet, r, col));
                    Count(new ColorChoice(ink, true), 1, false);
                }
                else
                {
                    System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(styles, key.Style, out _)++;
                }
            }
            if (known.TryGetValue(key, out var wasShown) && (wasShown || own is null))
            {
                continue;
            }
            var shown = own is null || own(r);
            if (known.Count < MostKnown || known.ContainsKey(key))
            {
                known[key] = shown;
            }
            if (all && v.IsNumber)
            {
                if (DayOf(v, isDay(key.Style)) is { } serial)
                {
                    var day = days.GetValueOrDefault((int)serial);
                    days[(int)serial] = (day.Shown || shown, day.Hidden || !shown);
                    continue;
                }
                numbers = true;
            }
            var text = Shown(sheet, r, col);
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
        foreach (var (style, count) in styles)
        {
            var look = Book.Styles[style];
            Count(new ColorChoice(look.Fill), count, look.Patterned);
            Count(new ColorChoice(look.Color, true), count, false);
        }
        var eval = new Eval(Book, sheet, 0, 0);
        return new FilterContent
        {
            Values = [.. found.OrderBy(f => f.Value.Value, Comparer<CellValue>.Create((x, y) => FunctionTable.SortOrder(eval, x, y, false))).Select(f => (f.Key, f.Value.Shown))],
            Days = [.. days.OrderBy(d => d.Key).Select(d => new FilterDay(d.Key, d.Value is (true, true) ? null : d.Value.Shown))],
            HasBlanks = blanks, BlanksShown = blanksShown, HasNumbers = numbers,
            // Where everything looks the same there is nothing to choose.
            Colors = [.. colors.GroupBy(c => c.Key.OfText).OrderBy(g => g.Key).Where(g => g.Count() > 1).SelectMany(g => g.OrderBy(c => c.Key.Color is null).ThenByDescending(c => c.Value).ThenBy(c => c.Key.Color?.Value).Take(MostColors).Select(c => c.Key))],
        };

        void Count(ColorChoice color, int times, bool odd)
        {
            if (odd)
            {
                return;
            }
            // Of a scale of colours there can be a thousand: those that look the same are one.
            var same = colors.ContainsKey(color) || color.Color is not { } own || colors.Count > MostColors * 10 ? color : colors.Keys.FirstOrDefault(c => c.OfText == color.OfText && c.Color?.IsLike(own) == true) ?? color;
            colors[same] = colors.GetValueOrDefault(same) + times;
        }
    }

    /// <summary>Whether a number in a format is a day, asked for every row of long lists.</summary>
    private Func<int, bool> DayStyles()
    {
        var known = new Dictionary<int, bool>();
        return style => known.TryGetValue(style, out var yes) ? yes : known[style] = PivotData.IsDateFormat(Book.Styles[style].Format);
    }

    /// <summary>What to add to the numbers of days in a workbook that counts them from 1904.</summary>
    private int Before1904 => Book.Date1904 ? Serial.Offset1904 : 0;

    /// <summary>The number of a day with its time, counted from 1900; null for anything else.</summary>
    private double? DayOf(CellValue v, bool isDay) => isDay && v.IsNumber && v.Number + Before1904 is >= 1 and < Serial.Max + 1 and var serial ? serial : null;

    /// <summary>
    /// The colours of a cell and of its letters, null for none and for the usual one. The colouring rules count, the stripes of a table do not:
    /// it is the same in Excel.
    /// </summary>
    private (Rgb? Fill, Rgb? Ink) ColorsAt(Sheet sheet, int row, int col)
    {
        var look = Book.Styles[sheet.StyleAt(row, col)];
        var change = sheet.Rules.At(row, col)?.Change;
        static Rgb? Of(int? given, Rgb? own) => given is { } c ? c < 0 ? null : new Rgb(c) : own;
        return (Of(change?.Fill, look.Patterned ? null : look.Fill), Of(change?.Color, look.Color));
    }

    /// <summary>The cell has a pattern: neither a colour nor none.</summary>
    private bool ColorIsOdd(Sheet sheet, int row, int col) => Book.Styles[sheet.StyleAt(row, col)].Patterned && sheet.Rules.At(row, col)?.Change?.Fill is null;

    private Func<int, bool> HasColor(Sheet sheet, int col, ColorChoice choice) => r =>
    {
        var (fill, ink) = ColorsAt(sheet, r, col);
        return (choice.OfText ? ink : fill) is { } own ? choice.Color is { } wanted && own.IsLike(wanted) : choice.Color is null && (choice.OfText || !ColorIsOdd(sheet, r, col));
    };

    /// <summary>What a column has been told to show; null when that is everything. Of a kind this program has no words for it is only known that it is there.</summary>
    public (FilterChoice? Choice, bool IsKnown) FilterChoiceOf(XElement filter, int column)
    {
        if (filter.Elements().FirstOrDefault(e => e.Name.LocalName == "filterColumn" && (string?)e.Attribute("colId") == column.ToString(CultureInfo.InvariantCulture))?.Elements().FirstOrDefault() is not { } kind)
        {
            return (null, true);
        }
        string Text(XElement e) => (string?)e.Attribute("val") ?? "";
        FilterChoice? choice = kind.Name.LocalName switch
        {
            "filters" => new FilterChoice { Values = [.. kind.Elements().Where(e => e.Name.LocalName == "filter").Select(Text)], Days = [.. DaysIn(kind)], Blanks = Sheet.Flag(kind, "blank", false) },
            "customFilters" => new FilterChoice { Rules = [.. kind.Elements().Select(e => new FilterRule((string?)e.Attribute("operator") ?? "equal", LocalNumber(Text(e))))], And = Sheet.Flag(kind, "and", false) },
            "top10" when PivotSetup.Real(kind, "val") is >= 1 and <= TopChoice.Most and var many => new FilterChoice { Top = new TopChoice((int)many, !Sheet.Flag(kind, "top", true), Sheet.Flag(kind, "percent", false)) },
            "dynamicFilter" when FilterChoice.IsPeriod((string?)kind.Attribute("type")) => new FilterChoice { Period = (string?)kind.Attribute("type") },
            "colorFilter" => ColorIn(kind) is { } color ? new FilterChoice { Color = color } : null,
            _ => null,
        };
        return (choice, choice is not null);
    }

    private static IEnumerable<DayPart> DaysIn(XElement filters) => filters.Elements().Where(e => e.Name.LocalName == "dateGroupItem").Select(DayPart.Read).OfType<DayPart>();

    private ColorChoice? ColorIn(XElement colorFilter) => Book.Styles.FilterLook(int.TryParse((string?)colorFilter.Attribute("dxfId"), out var id) ? id : -1, !Sheet.Flag(colorFilter, "cellColor", true));

    /// <summary>In the file numbers have a decimal point whatever the language is.</summary>
    private string LocalNumber(string v) => double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number) ? NumberFormat.General(number, Book.Culture) : v;

    // ---- Filtering ----

    /// <summary>Sets what a column shows (null: everything) and hides the rows that do not fit.</summary>
    public void SetFilter(Sheet sheet, Area area, TableInfo? table, int column, FilterChoice? choice)
    {
        CheckMay(sheet, Permissions.Filter);
        if (sheet.Filters.FirstOrDefault(f => f.Area == area).Filter is not { } old)
        {
            return;
        }
        if (choice?.Top is { Count: < 1 or > TopChoice.Most })
        {
            throw new EditRefusedException("refused.filterCount", TopChoice.Most);
        }
        // An area whose list has grown since is filtered to its new end.
        var whole = Grown(sheet, area, table);
        if ((choice?.Top is not null || choice?.Period is FilterChoice.AboveAverage or FilterChoice.BelowAverage) && Numbers(sheet, whole, column).Count == 0)
        {
            throw new EditRefusedException("refused.filterNoNumbers");
        }
        using var note = Note(sheet, area, () => new FilterStep(RefOf(new ListPlace(sheet, area, true), column), choice));
        var filter = new XElement(old);
        var n = filter.Name.Namespace;
        filter.Elements(n + "filterColumn").Where(e => (string?)e.Attribute("colId") == column.ToString(CultureInfo.InvariantCulture)).Remove();
        if (choice is not null)
        {
            var e = new XElement(n + "filterColumn", new XAttribute("colId", column), Written(sheet, whole, column, choice, n));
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
        filter.SetAttributeValue("ref", A1.Range(whole));
        Do("undo.filter", sheet, whole, () =>
        {
            // Conditions this program cannot judge keep the rows as they are.
            var before = Conditions(sheet, area, old);
            PutFilter(sheet, table, filter);
            Apply(sheet, whole, table, filter, before);
        });
    }

    /// <summary>A choice as the file has it.</summary>
    private XElement Written(Sheet sheet, Area area, int column, FilterChoice choice, XNamespace n)
    {
        string RuleText(string v) => choice.IsPlain ? v : InputParser.TryNumber(v, Book.Culture, Book.Date1904, out var number) ? Invariant(number) : v;
        if (choice.Values is { } values)
        {
            return new XElement(n + "filters", choice.Blanks ? new XAttribute("blank", 1) : null, FilterItems(sheet, area with { Row1 = area.Row1 + 1 }, column, values, choice.Days ?? [], n));
        }
        if (choice.Color is { } color)
        {
            return new XElement(n + "colorFilter", new XAttribute("dxfId", Book.Styles.AddFilterLook(color)), color.OfText ? new XAttribute("cellColor", 0) : null);
        }
        var kind = choice.Top is { } top ? new XElement(n + "top10", top.Smallest ? new XAttribute("top", 0) : null, top.Percent ? new XAttribute("percent", 1) : null, new XAttribute("val", top.Count))
            : choice.Period is { } period ? new XElement(n + "dynamicFilter", new XAttribute("type", period))
            : new XElement(n + "customFilters", choice.And && choice.Rules.Count > 1 ? new XAttribute("and", 1) : null,
                choice.Rules.Take(2).Select(r => new XElement(n + "customFilter", r.Operator == "equal" ? null : new XAttribute("operator", r.Operator), new XAttribute("val", RuleText(r.Value)))));
        SetLimits(sheet, area, column, kind);
        return kind;
    }

    /// <summary>How far down a filter reaches: to the end of its list, should that have become longer since.</summary>
    private Area Grown(Sheet sheet, Area area, TableInfo? table)
    {
        if (table is not null || area.Row2 >= A1.MaxRows - 1)
        {
            return area;
        }
        var whole = area with { Row2 = Math.Max(area.Row2, ListRegion(sheet, area).Row2) };
        if (whole.Row2 > area.Row2)
        {
            // Not into a table or a pivot table below: those have filters of their own, and Excel takes a file with one over them for damaged.
            var added = whole with { Row1 = area.Row2 + 1 };
            foreach (var other in Book.Tables.Where(t => t.Sheet == sheet).Select(t => t.Area).Concat(PivotAreas(sheet)).Where(o => o.Overlaps(added)))
            {
                whole = whole with { Row2 = Math.Max(area.Row2, Math.Min(whole.Row2, other.Row1 - 1)) };
            }
        }
        return whole;
    }

    private List<double> Numbers(Sheet sheet, Area area, int column) =>
        [.. Book.Calculator.ValuesIn(sheet, new Area(area.Row1 + 1, area.Col1 + column, area.Row2, area.Col1 + column)).Where(v => v.Value.IsNumber).Select(v => v.Value.Number)];

    /// <summary>
    /// What "the ten largest", "above the average" or "last month" means just now is written beside it: the smallest one shown, the average, the first
    /// day and the one after the last. Other columns have no say in it, nor have hidden rows.
    /// </summary>
    private void SetLimits(Sheet sheet, Area area, int column, XElement kind)
    {
        if (kind.Name.LocalName == "top10")
        {
            kind.SetAttributeValue("filterVal", TopLimit(Numbers(sheet, area, column), PivotSetup.Real(kind, "val") ?? 10, Sheet.Flag(kind, "top", true), Sheet.Flag(kind, "percent", false)) is { } limit ? Invariant(limit) : null);
        }
        else if (kind.Name.LocalName == "dynamicFilter" && (string?)kind.Attribute("type") is { } type)
        {
            if (type is FilterChoice.AboveAverage or FilterChoice.BelowAverage)
            {
                kind.SetAttributeValue("val", Numbers(sheet, area, column) is { Count: > 0 } numbers ? Invariant(numbers.Average()) : null);
            }
            else if (DayPeriod.At(type, Serial.From(Book.Now())) is var (from, to))
            {
                kind.SetAttributeValue("val", Invariant(from - Before1904));
                kind.SetAttributeValue("maxVal", Invariant(to - Before1904));
            }
        }
    }

    private static double? TopLimit(List<double> numbers, double many, bool largest, bool percent)
    {
        if (numbers.Count == 0)
        {
            return null;
        }
        var count = (int)Math.Clamp(percent ? Math.Floor(numbers.Count * many / 100 + 1e-9) : many, 1, numbers.Count);
        numbers.Sort();
        return largest ? numbers[^count] : numbers[count - 1];
    }

    /// <summary>What a filter lets through, as Excel writes it: texts as they are shown, but days as days, for a day written as a text means nothing to Excel.</summary>
    private IEnumerable<XElement> FilterItems(Sheet sheet, Area area, int column, IReadOnlyCollection<string> values, IEnumerable<DayPart> parts, XNamespace n)
    {
        var wanted = values.ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        var days = new Dictionary<string, HashSet<DayPart>>(StringComparer.CurrentCultureIgnoreCase);
        var texts = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
        var isDay = DayStyles();
        var timed = new HashSet<(int, int, int)>();
        foreach (var (row, col, v) in wanted.Count == 0 ? [] : Book.Calculator.ValuesIn(sheet, new Area(area.Row1, area.Col1 + column, area.Row2, area.Col1 + column)))
        {
            if (v.IsNumber && DayOf(v, isDay(sheet.StyleAt(row, col))) is { } moment)
            {
                var (y, m, d) = Serial.Date(moment);
                var s = (int)Math.Round((moment - Math.Floor(moment)) * 86400) % 86400;
                if (Shown(sheet, row, col) is var text && wanted.Contains(text))
                {
                    (days.TryGetValue(text, out var known) ? known : days[text] = []).Add(s == 0 ? new DayPart(y, m, d) : new DayPart(y, m, d, s / 3600, s / 60 % 60, s % 60));
                }
                else if (s != 0)
                {
                    timed.Add((y, m, d));
                }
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
        // A day without a time does not mean the moments of the same day that were not chosen.
        foreach (var p in days.Values.SelectMany(d => d).Select(p => p is { Hour: null, Month: { } m, Day: { } d } && timed.Contains((p.Year, m, d)) ? p with { Hour = 0, Minute = 0, Second = 0 } : p).Concat(parts).Distinct().OrderBy(p => (p.Year, p.Month, p.Day, p.Hour, p.Minute, p.Second)))
        {
            yield return p.Write(n);
        }
    }

    /// <summary>Every row is seen again; the filter buttons stay.</summary>
    public void ShowAll(Sheet sheet)
    {
        CheckMay(sheet, Permissions.Filter);
        using var note = Note(sheet, [], () => new ShowAllStep());
        note?.Keep();
        Do("undo.filter", sheet, sheet.Filters.Select(f => f.Area).FirstOrDefault(), () =>
        {
            foreach (var f in sheet.Filters.ToList())
            {
                foreach (var column in f.Filter.Elements().Where(e => e.Name.LocalName == "filterColumn").Select(e => (int?)e.Attribute("colId") ?? 0).ToList())
                {
                    // After the first of them the list may reach further down.
                    var now = sheet.Filters.First(x => x.Table?.Part == f.Table?.Part);
                    SetFilter(sheet, now.Area, now.Table, column, null);
                }
            }
        });
    }

    /// <summary>Filters again, after the values have changed or days have passed.</summary>
    public void Refilter(Sheet sheet)
    {
        CheckMay(sheet, Permissions.Filter);
        using var note = Note(sheet, [], () => new RefilterStep());
        note?.Keep();
        var filters = sheet.Filters.Where(f => f.Filter.Elements().Any(e => e.Name.LocalName == "filterColumn")).ToList();
        if (filters.Count > 0)
        {
            Do("undo.filter", sheet, filters[0].Area, () =>
            {
                foreach (var f in filters)
                {
                    var whole = Grown(sheet, f.Area, f.Table);
                    var now = new XElement(f.Filter);
                    now.SetAttributeValue("ref", A1.Range(whole));
                    foreach (var e in now.Elements().Where(e => e.Name.LocalName == "filterColumn" && e.HasElements))
                    {
                        SetLimits(sheet, whole, (int?)e.Attribute("colId") ?? 0, e.Elements().First());
                    }
                    var before = Conditions(sheet, f.Area, f.Filter);
                    if (!XNode.DeepEquals(now, f.Filter))
                    {
                        PutFilter(sheet, f.Table, now);
                    }
                    Apply(sheet, whole, f.Table, now, before);
                }
            });
        }
    }

    private void Apply(Sheet sheet, Area area, TableInfo? table, XElement filter, List<(int Column, Func<int, bool> Test, bool Known)> before)
    {
        var tests = Conditions(sheet, area, filter);
        var unknown = tests.Exists(t => !t.Known) || before.Exists(t => !t.Known && tests.Exists(x => x.Column == t.Column));
        // Below everything that is written there is nothing to hide: an area may have been chosen down to the end of the sheet.
        var end = table is null ? Math.Min(area.Row2, sheet.UsedArea.Row2) : area.Row2;
        for (var r = area.Row1 + 1; r <= end; r++)
        {
            WorkGuard.Tick();
            var p = sheet.Cells.Props(r);
            var hidden = tests.Exists(t => t.Known && !t.Test(r)) || unknown && p.Hidden;
            if (p.Hidden != hidden)
            {
                Book.PutRow(sheet, r, p.WithHidden(hidden));
            }
        }
        foreach (var r in end < area.Row2 ? sheet.Cells.Rows(end + 1, area.Row2).Where(x => x.Data.Props.Hidden).Select(x => x.Row).ToList() : [])
        {
            Book.PutRow(sheet, r, sheet.Cells.Props(r).WithHidden(false));
        }
    }

    /// <summary>All texts that are to be seen in a column.</summary>
    private HashSet<string> Texts(Sheet sheet, Area area, int column) =>
        new(Book.Calculator.ValuesIn(sheet, new Area(area.Row1 + 1, area.Col1 + column, area.Row2, area.Col1 + column)).Select(v => Shown(sheet, v.Row, v.Col)), StringComparer.CurrentCultureIgnoreCase);

    /// <summary>
    /// Whether a value suits a condition. It is nearly as in COUNTIF, but a text that looks like a number is not that number for "not equal", and a cell with
    /// an empty text counts as empty.
    /// </summary>
    /// <param name="eval">For comparing.</param>
    /// <param name="operation">As the file has it.</param>
    /// <param name="text">As the file has it: numbers with a decimal point.</param>
    private static Func<CellValue, bool> RuleTest(Eval eval, string? operation, string text)
    {
        static bool Empty(CellValue v) => v.IsEmpty || v.IsText && v.Text.Length == 0;
        if (operation is null or "equal" or "notEqual" && text.Trim().Length == 0)
        {
            return operation == "notEqual" ? v => !Empty(v) : Empty;
        }
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) || !double.IsFinite(number))
        {
            if (InputParser.TryNumber(text, eval.Culture, eval.Book.Date1904, out _))
            {
                // Numbers and days stand in a file as plain numbers: something like "2024.01.15" is a text.
                return operation switch
                {
                    "greaterThan" => v => v.IsText && eval.CompareText(v.Text, text) > 0, "greaterThanOrEqual" => v => v.IsText && eval.CompareText(v.Text, text) >= 0,
                    "lessThan" => v => v.IsText && eval.CompareText(v.Text, text) < 0, "lessThanOrEqual" => v => v.IsText && eval.CompareText(v.Text, text) <= 0,
                    "notEqual" => v => !(v.IsText && eval.CompareText(v.Text, text) == 0), _ => v => v.IsText && eval.CompareText(v.Text, text) == 0,
                };
            }
        }
        else
        {
            text = NumberFormat.General(number, eval.Culture);
        }
        if (operation == "notEqual")
        {
            var other = new Criterion(eval, "=" + text);
            return InputParser.TryNumber(text, eval.Culture, eval.Book.Date1904, out _) ? v => !v.IsNumber || !other.Matches(v) : v => !other.Matches(v);
        }
        var rule = new Criterion(eval, (operation switch { "greaterThan" => ">", "greaterThanOrEqual" => ">=", "lessThan" => "<", "lessThanOrEqual" => "<=", _ => "=" }) + text);
        return rule.Matches;
    }

    /// <summary>The conditions of a filter as tests of a row; those of a kind this program does not judge are marked.</summary>
    private List<(int Column, Func<int, bool> Test, bool Known)> Conditions(Sheet sheet, Area area, XElement filter)
    {
        var list = new List<(int, Func<int, bool>, bool)>();
        var eval = new Eval(Book, sheet, 0, 0);
        var isDay = DayStyles();
        foreach (var column in filter.Elements().Where(e => e.Name.LocalName == "filterColumn"))
        {
            if (!int.TryParse((string?)column.Attribute("colId"), out var id) || column.Elements().FirstOrDefault() is not { } kind)
            {
                continue;
            }
            var col = area.Col1 + id;
            double? Day(int r) => DayOf(sheet.ValueAt(r, col), isDay(sheet.StyleAt(r, col)));
            Func<int, bool>? test = null;
            switch (kind.Name.LocalName)
            {
                case "filters":
                    var texts = new HashSet<string>(kind.Elements().Where(e => e.Name.LocalName == "filter").Select(e => (string?)e.Attribute("val") ?? ""), StringComparer.CurrentCultureIgnoreCase);
                    var dates = new DaySet(DaysIn(kind));
                    var blank = Sheet.Flag(kind, "blank", false);
                    // A file made in another language has its numbers in the way of that one: what no cell shows is taken for the number itself.
                    HashSet<string>? all = null;
                    bool IsShown(string text) => (all ??= Texts(sheet, area, id)).Contains(text);
                    test = r =>
                    {
                        if (!dates.IsEmpty && Day(r) is { } day && dates.Contains(day))
                        {
                            return true;
                        }
                        var v = sheet.ValueAt(r, col);
                        var text = Shown(sheet, r, col);
                        return text.Trim().Length == 0 ? blank : texts.Contains(text) || v.IsNumber && NumberFormat.General(v.Number, CultureInfo.InvariantCulture) is var plain && texts.Contains(plain) && !IsShown(plain);
                    };
                    break;
                case "customFilters":
                    var both = Sheet.Flag(kind, "and", false);
                    var rules = kind.Elements().Select(e => RuleTest(eval, (string?)e.Attribute("operator"), (string?)e.Attribute("val") ?? "")).ToList();
                    test = r => sheet.ValueAt(r, col) is var v && (both ? rules.TrueForAll(x => x(v)) : rules.Exists(x => x(v)));
                    break;
                case "top10":
                    var top = Sheet.Flag(kind, "top", true);
                    var limit = PivotSetup.Real(kind, "filterVal") ?? TopLimit(Numbers(sheet, area, id), PivotSetup.Real(kind, "val") ?? 10, top, Sheet.Flag(kind, "percent", false));
                    test = r => limit is { } l && sheet.ValueAt(r, col) is { IsNumber: true } v && (top ? v.Number >= l : v.Number <= l);
                    break;
                case "dynamicFilter" when (string?)kind.Attribute("type") is { } type:
                    if (type is FilterChoice.AboveAverage or FilterChoice.BelowAverage)
                    {
                        var average = PivotSetup.Real(kind, "val") ?? (Numbers(sheet, area, id) is { Count: > 0 } numbers ? numbers.Average() : null);
                        test = r => average is { } a && sheet.ValueAt(r, col) is { IsNumber: true } v && (type == FilterChoice.AboveAverage ? v.Number > a : v.Number < a);
                    }
                    else if (DayPeriod.Season(type) is var (first, last))
                    {
                        test = r => Day(r) is { } day && Serial.Date(day).Month is var m && m >= first && m <= last;
                    }
                    else if (DayPeriod.At(type, Serial.From(Book.Now())) is var (from, to))
                    {
                        // The days it meant when it was last applied stand beside it.
                        (from, to) = PivotSetup.Real(kind, "val") is { } x && PivotSetup.Real(kind, "maxVal") is { } y ? (x + Before1904, y + Before1904) : (from, to);
                        test = r => Day(r) is { } day && day >= from && day < to;
                    }
                    break;
                case "colorFilter" when ColorIn(kind) is { } color:
                    test = HasColor(sheet, col, color);
                    break;
                case "iconFilter" when (string?)kind.Attribute("iconSet") is { } set:
                    int? icon = int.TryParse((string?)kind.Attribute("iconId"), NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : null;
                    test = r => sheet.Rules.At(r, col)?.Icon is { } i ? i.Index == icon && i.Set == set : icon is null;
                    break;
            }
            list.Add((id, test ?? (r => !sheet.Cells.Props(r).Hidden), test is not null));
        }
        return list;
    }
}
