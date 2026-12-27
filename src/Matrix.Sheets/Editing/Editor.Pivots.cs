// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Matrix.Sheets.Pivots;

namespace Matrix.Sheets.Editing;

/// <summary>
/// Pivot tables. They are real ones, with a definition and a copy of the data in the file, so Excel takes them for its
/// own. One that comes with a file is only worked out anew when this program understands every setting of it and gets the
/// very same picture from the old data (<see cref="PivotCase"/>); otherwise it stays as it is and the reason is told.
/// </summary>
public sealed partial class Editor
{
    /// <summary>A table worked out, before anything of it is written.</summary>
    private sealed record PivotDraft(PivotSetup Setup, PivotLayout Layout, PivotCase? Before)
    {
        /// <summary>Where the fields and items of the old table are now; null when all of them are new.</summary>
        public Dictionary<int, int>? Fields { get; init; }

        public Dictionary<int, int[]> Moved { get; } = [];
    }

    // ---- What there is ----

    private static PivotCase Understand(PivotTable table) => table.Understand();

    /// <summary>Why a pivot table cannot be worked out anew; null when it can.</summary>
    public EditRefusedException? PivotProblem(PivotTable table)
    {
        try
        {
            foreach (var t in Sharing(table))
            {
                Understand(t);
            }
            SourceOf(table);
            return null;
        }
        catch (EditRefusedException e)
        {
            return e;
        }
    }

    /// <summary>The pivot tables that show the same copy of the data; they are only ever worked out together.</summary>
    private List<PivotTable> Sharing(PivotTable table) => [.. Book.Sheets.SelectMany(s => s.Pivots.All).Where(t => string.Equals(t.CachePart, table.CachePart, StringComparison.OrdinalIgnoreCase) && (t.CachePart is not null || t.Part == table.Part))];

    // ---- The list behind it ----

    /// <summary>A list as the source of a new pivot table; its columns must have names.</summary>
    public PivotSource PivotSourceOf(ListPlace list)
    {
        var sheet = list.Sheet;
        if (!sheet.IsWorksheet)
        {
            throw new EditRefusedException("refused.notWorksheet");
        }
        if (sheet.Pivots.All.Any(p => p.Overlaps(list.Area)))
        {
            throw new EditRefusedException("pivot.fromPivot");
        }
        if (!list.Header)
        {
            throw new EditRefusedException(list.Area.Rows < 2 ? "pivot.empty" : "pivot.noHeader");
        }
        if (SubtotalRows(list).Count > 0)
        {
            throw new EditRefusedException("pivot.subtotals");
        }
        var table = Book.Tables.FirstOrDefault(t => t.Sheet == sheet && t.HeaderRows > 0 && t.Area.Contains(list.Area));
        var area = table is null ? list.Area : table.Area with { Row2 = table.DataArea.Row2 };
        var names = PivotData.NamesOf(this, sheet, area);
        var end = LastFilled(sheet, area);
        if (end == area.Row1)
        {
            throw new EditRefusedException("pivot.empty");
        }
        // Rows of a template that wait for data would stand in the way of months and years.
        table = end == area.Row2 ? table : null;
        area = area with { Row2 = end };
        return new PivotSource(sheet, area, names, table) { Xml = SourceXml(Sheet.Ns, sheet, area, table) };
    }

    private static XElement SourceXml(XNamespace n, Sheet sheet, Area area, TableInfo? table) => table is not null
        ? new XElement(n + "worksheetSource", new XAttribute("name", table.Name)) : new XElement(n + "worksheetSource", new XAttribute("ref", A1.Range(area)), new XAttribute("sheet", sheet.Name));

    /// <summary>The last row of an area with anything in it; its first one when there is nothing.</summary>
    private int LastFilled(Sheet sheet, Area area)
    {
        var last = area.Row1;
        foreach (var (row, _, _) in Book.Calculator.ValuesIn(sheet, area))
        {
            last = Math.Max(last, row);
        }
        return last;
    }

    /// <summary>The list a pivot table was made from, with the rows added below it since.</summary>
    public PivotSource SourceOf(PivotTable table)
    {
        var xml = PivotData.Child(PivotData.Child(table.Cache, "cacheSource"), "worksheetSource") ?? throw new EditRefusedException("pivot.cannot.outside");
        var home = (string?)xml.Attribute("sheet") is { } name ? Book.FindSheet(name) : null;
        if ((string?)xml.Attribute("name") is { Length: > 0 } named)
        {
            if (Book.FindTable(named) is { } list)
            {
                if (list.HeaderRows == 0)
                {
                    throw new EditRefusedException("pivot.cannot.sourceGone", named);
                }
                var whole = list.Area with { Row2 = list.DataArea.Row2 };
                return new PivotSource(list.Sheet, whole, PivotData.NamesOf(this, list.Sheet, whole), list) { Xml = new XElement(xml) };
            }
            if (Book.FindName(named, home)?.Tree is AreaNode { Sheet: { } where } node && Book.FindSheet(where.Name) is { IsWorksheet: true } at && node.At(0, 0) is { } area)
            {
                return new PivotSource(at, area, PivotData.NamesOf(this, at, area), null) { Xml = new XElement(xml) };
            }
            throw new EditRefusedException("pivot.cannot.sourceGone", named);
        }
        if (!A1.TryRange((string?)xml.Attribute("ref") ?? "", out var place) || home is not { IsWorksheet: true } || home.Pivots.All.Any(p => p.Overlaps(place)))
        {
            throw new EditRefusedException("pivot.cannot.sourceGone", (string?)xml.Attribute("sheet") ?? (string?)xml.Attribute("ref") ?? "");
        }
        // What was written right below the list since belongs to it.
        var grown = 0;
        if (!place.IsWholeCols && place.Row2 < A1.MaxRows - 1 && ListAt(home, Area.Of(place.Row1, place.Col1)) is { Header: true } around && around.Area.Row1 == place.Row1 && around.Area.Col1 == place.Col1 && around.Area.Col2 >= place.Col2)
        {
            var end = LastFilled(home, place with { Row2 = Math.Max(place.Row2, around.Area.Row2) });
            if (end > place.Row2)
            {
                (grown, place) = (end - place.Row2, place with { Row2 = end });
                xml = new XElement(xml);
                xml.SetAttributeValue("ref", A1.Range(place));
            }
        }
        return new PivotSource(home, place, PivotData.NamesOf(this, home, place), null) { Xml = new XElement(xml), Grown = grown };
    }

    /// <summary>The data in the list is not what the pivot table was worked out from.</summary>
    public bool IsPivotOld(PivotTable table)
    {
        try
        {
            var (known, source) = (Understand(table), SourceOf(table));
            if (source.Grown > 0)
            {
                return true;
            }
            var now = PivotData.From(source.Sheet, source.Area, source.Names);
            var before = known.Data;
            // The empty rows below a list, as those of whole columns, are not counted the same way by every program.
            var count = now.FilledRows;
            var used = UsedColumns(known.Setup);
            foreach (var c in used)
            {
                var at = IndexOf(source.Names, before.Columns[c].Name);
                if (at < 0)
                {
                    return false;
                }
                if (count != before.FilledRows)
                {
                    return true;
                }
                for (var r = 0; r < count; r++)
                {
                    PivotItem x = now.Columns[at].At(r), y = before.Columns[c].At(r);
                    if (!x.Equals(y) && !(x.Value.IsNumber && y.Value.IsNumber && PivotCase.Same(x.Value, y.Value, 0)))
                    {
                        return true;
                    }
                }
            }
            return false;
        }
        catch (EditRefusedException)
        {
            return false;
        }
    }

    /// <summary>What the table shows depends on the field: it stands somewhere, or a slicer or a timeline leaves some of it out.</summary>
    private static bool IsUsed(PivotSetup s, PivotField f) => s.Rows.Contains(f.Number) || s.Columns.Contains(f.Number) || s.Pages.Any(p => p.Field == f.Number) || s.Values.Any(v => v.Field == f.Number)
        || f.Column >= 0 && f.Entries.Any(e => e.Hidden) || s.Filters.Any(x => x.Field == f.Number);

    /// <summary>The columns of the data the table is worked out from, those in the formulas of calculated fields among them.</summary>
    private static List<int> UsedColumns(PivotSetup s)
    {
        var used = new HashSet<int>();
        var seen = new HashSet<int>();
        void Add(PivotField f)
        {
            if (f.Column >= 0)
            {
                used.Add(f.Column);
            }
            else if (seen.Add(f.Number))
            {
                foreach (var part in s.Fields.Where(x => f.Formula?.Names.Any(n => string.Equals(n.Field, x.Source, StringComparison.OrdinalIgnoreCase)) == true))
                {
                    Add(part);
                }
            }
        }
        foreach (var f in s.Fields.Where(f => IsUsed(s, f)))
        {
            Add(f);
        }
        return [.. used.Order()];
    }

    private static int IndexOf(IReadOnlyList<string> names, string name)
    {
        for (var i = 0; i < names.Count; i++)
        {
            if (string.Equals(names[i], name, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }
        return -1;
    }

    /// <summary>
    /// Days can only be put together when there is a day in every row, and numbers by ranges when there is a number. Empty rows at
    /// the end of the list are left out; anything else is shown to the user.
    /// </summary>
    private PivotSource CheckGroups(PivotSource source, IEnumerable<(int Column, bool Days)> columns)
    {
        foreach (var (c, days) in columns.Distinct())
        {
            var data = PivotData.From(source.Sheet, source.Area, source.Names);
            var column = data.Columns[c];
            var bad = Array.FindIndex(column.Rows, i => days ? !column.Items[i].IsDate : !column.Items[i].Value.IsNumber || column.Items[i].IsDate);
            if (bad < 0)
            {
                continue;
            }
            if (bad > 0 && Enumerable.Range(bad, data.Count - bad).All(r => data.Columns.All(x => x.At(r).Value.IsEmpty)))
            {
                var area = source.Area with { Row2 = source.Area.Row1 + bad };
                source = source with { Area = area, Table = null, Xml = SourceXml(source.Xml!.Name.Namespace, source.Sheet, area, null) };
                continue;
            }
            throw new EditRefusedException(days ? "pivot.notDay" : "pivot.notNumber", source.Names[c], A1.Cell(source.Area.Row1 + 1 + bad, source.Area.Col1 + c));
        }
        return source;
    }

    private PivotGroup GroupOf(PivotData data, int column, int field, PivotUnit unit, double step, PivotGroup? before)
    {
        var numbers = data.Columns[column].Used() is var used ? data.Columns[column].Items.Where((_, i) => used[i]).Select(i => i.Value.Number).ToList() : [];
        var whole = step == Math.Floor(step) && numbers.All(n => n == Math.Floor(n)) && (before is not { AutoStart: false } || before.Start == Math.Floor(before.Start));
        if (numbers.Count == 0)
        {
            throw new EditRefusedException("pivot.empty");
        }
        double first = numbers.Min(), last = numbers.Max();
        if (unit == PivotUnit.Ranges && before is null)
        {
            // From a round number on: 0-100, 100-200, and not 37-137.
            before = new PivotGroup { Unit = unit, Base = field, Items = [], Start = (double)(Math.Floor((decimal)first / (decimal)step) * (decimal)step), AutoStart = false };
        }
        return PivotGroup.Make(unit, step > 0 ? step : 1, field, first, last, whole, Book.Date1904, Book.Culture, before);
    }

    // ---- Working out ----

    /// <summary>The fields one entry of the plan stands for: months always come with their years.</summary>
    private static IEnumerable<PivotBy> Parts(PivotBy by) => by.Unit is PivotUnit.Months or PivotUnit.Quarters ? [by with { Unit = PivotUnit.Years }, by] : [by];

    private static bool IsOf(PivotField f, PivotBy by) => f.Group is { } g ? !g.ByHand && g.Unit == by.Unit && (by.Step == 0 ? g.Step == 1 : g.Step == by.Step) : by.Unit is null;

    private string UnitName(PivotUnit unit) => (unit, Hungarian) switch
    {
        (PivotUnit.Months, true) => "Hónap",
        (PivotUnit.Months, _) => "Month",
        (PivotUnit.Quarters, true) => "Negyedév",
        (PivotUnit.Quarters, _) => "Quarter",
        (PivotUnit.Days, true) => "Hét",
        (PivotUnit.Days, _) => "Week",
        (_, true) => "Év",
        _ => "Year",
    };

    private string FunctionName(PivotFunction f, string column) => (f, Hungarian) switch
    {
        (PivotFunction.Count or PivotFunction.CountNums, true) => "Darab / " + column,
        (PivotFunction.Average, true) => "Átlag / " + column,
        (PivotFunction.Max, true) => "Legnagyobb / " + column,
        (PivotFunction.Min, true) => "Legkisebb / " + column,
        (_, true) => "Összeg / " + column,
        (PivotFunction.Count or PivotFunction.CountNums, _) => "Count of " + column,
        (PivotFunction.Average, _) => "Average of " + column,
        (PivotFunction.Max, _) => "Max of " + column,
        (PivotFunction.Min, _) => "Min of " + column,
        _ => "Sum of " + column,
    };

    /// <summary>What follows the name of a value that is not shown as it is.</summary>
    private string ShowName(PivotShow show) => show switch
    {
        PivotShow.Plain => "",
        PivotShow.RunningTotal => Hungarian ? ", gyűjtve" : ", running",
        PivotShow.PercentOfRunningTotal => Hungarian ? ", gyűjtve %" : ", running %",
        PivotShow.RankAscending or PivotShow.RankDescending => Hungarian ? ", helyezés" : ", rank",
        PivotShow.DifferenceFrom => Hungarian ? ", változás" : ", change",
        PivotShow.PercentDifferenceFrom => Hungarian ? ", változás %" : ", change %",
        PivotShow.Index => Hungarian ? ", index" : ", index",
        _ => " %",
    };

    private static string FreeAmong(HashSet<string> taken, string name)
    {
        var free = name;
        for (var i = 2; !taken.Add(free); i++)
        {
            free = name + i.ToString(CultureInfo.InvariantCulture);
        }
        return free;
    }

    /// <summary>The format of the first number of a column.</summary>
    private string? SourceFormat(PivotSource source, int column)
    {
        foreach (var (row, col, v) in Book.Calculator.ValuesIn(source.Sheet, new Area(source.Area.Row1 + 1, source.Area.Col1 + column, source.Area.Row2, source.Area.Col1 + column)))
        {
            if (v.IsNumber)
            {
                return Book.Styles[source.Sheet.StyleAt(row, col)].Format;
            }
        }
        return null;
    }

    /// <summary>How the results of a value are shown: as the numbers they come from, or else easy to read.</summary>
    private string ResultFormat(PivotSource source, PivotData data, PivotAsk ask)
    {
        switch (ask.Show)
        {
            case PivotShow.RankAscending or PivotShow.RankDescending:
                return "0";
            case PivotShow.Index:
                return "0.00";
            case not (PivotShow.Plain or PivotShow.RunningTotal or PivotShow.DifferenceFrom):
                return "0.0%";
        }
        if (ask.Function is PivotFunction.Count or PivotFunction.CountNums)
        {
            return "#,##0";
        }
        var format = SourceFormat(source, ask.Column) ?? "General";
        var known = NumberFormat.For(format);
        if (!known.IsGeneral && !known.IsText)
        {
            return format;
        }
        return ask.Function == PivotFunction.Average || data.Columns[ask.Column].Items.Any(i => i.Value.IsNumber && i.Value.Number != Math.Floor(i.Value.Number)) ? "#,##0.00" : "#,##0";
    }

    /// <summary>Works out a plan. Items a table had before keep their places and names.</summary>
    private (PivotDraft Draft, PivotData Data, List<PivotCacheField> Fields, PivotSource Source) Draft(PivotSource source, PivotPlan plan, PivotCase? before)
    {
        var bys = plan.Rows.Concat(plan.Columns).Concat(plan.Filters).ToList();
        if (plan.Rows.Count == 0 || plan.Values.Count == 0)
        {
            throw new EditRefusedException(plan.Rows.Count == 0 ? "pivot.noRows" : "pivot.noValues");
        }
        if (bys.Select(b => b.Column).Distinct().Count() != bys.Count)
        {
            throw new EditRefusedException("pivot.twice", source.Names[bys.GroupBy(b => b.Column).First(g => g.Count() > 1).Key]);
        }
        if (bys.Any(b => !b.IsSound) || plan.Top is { Count: < 1 })
        {
            throw new EditRefusedException("pivot.cannot.groups");
        }
        // What slicers and timelines go by stays, whether it is shown now or not.
        var sliced = before is null ? [] : SlicedFields(before);
        var stays = sliced.Select(f => (Field: f, Column: IndexOf(source.Names, before!.Data.Columns[f.Column].Name))).Where(f => f.Column >= 0).ToList();
        source = CheckGroups(source, bys.Where(b => b.Unit is not null).Select(b => (b.Column, b.Unit != PivotUnit.Ranges)).Concat(stays.Where(s => s.Field.Group is not null).Select(s => (s.Column, s.Field.Group!.OfDays))));
        PivotField? Old(string name, PivotBy by) => before?.Setup.Fields.FirstOrDefault(f => f.Column >= 0 && (IsUsed(before.Setup, f) || sliced.Contains(f)) && IsOf(f, by) && string.Equals(before.Data.Columns[f.Column].Name, name, StringComparison.OrdinalIgnoreCase));
        bool KeepsDays(int column) => stays.Exists(s => s.Column == column && s.Field.Group is null);
        var data = PivotData.From(source.Sheet, source.Area, source.Names, c => Old(source.Names[c], new PivotBy(c)) is { Entries.Count: > 0 } f && (KeepsDays(c) || bys.Any(b => b.Column == c && b.Unit is null)) ? before!.Data.Columns[f.Column].Items : null);

        // First the columns of the list, then the years that belong to months.
        var taken = source.Names.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var cache = source.Names.Select((n, i) => new PivotCacheField(n, i) { Listed = bys.Any(b => b.Column == i), NumberFormat = SourceFormat(source, i) is { } f ? Book.Styles.FormatNumber(f) : 0 }).ToList();
        var numbers = new Dictionary<PivotBy, int>();
        foreach (var by in bys)
        {
            foreach (var part in Parts(by))
            {
                var derived = part != by || part.Unit is not null && KeepsDays(by.Column);
                var number = derived ? cache.Count : by.Column;
                numbers[part] = number;
                if (part.Unit is not { } unit)
                {
                    continue;
                }
                var group = GroupOf(data, by.Column, by.Column, unit, part.Step, Old(source.Names[by.Column], part)?.Group);
                if (derived)
                {
                    cache.Add(new PivotCacheField(FreeAmong(taken, UnitName(unit)), by.Column, false) { Group = group });
                    cache[by.Column] = cache[by.Column] with { Parent = cache[by.Column].Parent ?? number };
                }
                else
                {
                    cache[number] = cache[number] with { Group = group };
                }
            }
        }
        var beside = new Dictionary<int, int>();
        foreach (var (f, column) in stays.Where(s => !numbers.Keys.Any(b => b.Column == s.Column && IsOf(s.Field, b))))
        {
            beside[f.Number] = f.Group is null ? column : cache.Count;
            if (f.Group is { } g)
            {
                cache.Add(new PivotCacheField(FreeAmong(taken, f.Source), column, false) { Group = GroupOf(data, column, column, g.Unit!.Value, g.Step, g) });
                cache[column] = cache[column] with { Parent = cache[column].Parent ?? cache.Count - 1 };
            }
            cache[column] = cache[column] with { Listed = true };
        }

        var order = PivotEntries.UsualOrder(Book);
        var form = before?.Setup.Fields[before.Setup.Rows[0]];
        var fields = cache.Select((c, i) => new PivotField { Number = i, Source = c.Name, Name = c.Name, Column = c.Column, Group = c.Group, Compact = form?.Compact ?? false, Outline = form?.Outline ?? false, SubtotalTop = form?.SubtotalTop ?? true }).ToList();
        var draft = new PivotDraft(null!, null!, before) { Fields = before is null ? null : [] };
        var words = before?.Words ?? new PivotWords(Hungarian);
        var formats = new Dictionary<int, string>();
        foreach (var (by, number) in numbers)
        {
            var old = Old(source.Names[by.Column], by);
            var f = fields[number] with
            {
                // Asked to sort ranges and weeks, Excel would sort their names as texts: 10-19 before 5-9. They stand in their order already.
                Order = old is { Sort: null } ? old.Order : by.Unit is PivotUnit.Ranges or PivotUnit.Days ? PivotOrder.Manual : PivotOrder.Ascending, HidesNew = old?.HidesNew ?? false, Entries = old?.Entries ?? [], Format = SourceFormat(source, by.Column),
                Subtotals = old?.Subtotals ?? PivotField.UsualSubtotal, SubtotalCaption = old?.SubtotalCaption, BlankLine = old?.BlankLine ?? false, Repeats = old?.Repeats ?? false, ShowsAll = old?.ShowsAll ?? false,
            };
            var (entries, moved) = PivotEntries.Update(old is null ? f : f with { Group = old.Group }, data.Columns[f.Column], f.Group, order, Book.Culture);
            f = f with { Entries = entries };
            if (old is not null)
            {
                draft.Fields![old.Number] = number;
                draft.Moved[old.Number] = moved;
                // A name of the user's own stays.
                f = f with { Name = old.Name == old.Source ? f.Name : old.Name };
            }
            if (by.Unit is not (null or PivotUnit.Ranges) && by.Unit is { } unit && cache[number].Own && f.Name == f.Source)
            {
                f = f with { Name = FreeAmong(taken, UnitName(unit)) };
            }
            if (plan.LargestFirst && plan.Rows.Contains(by) && by.Unit is null)
            {
                f = f with { Order = PivotOrder.Descending, Sort = new PivotSort(0, []) };
            }
            fields[number] = f;
            formats[number] = by.Unit is not null ? "General" : old is null ? f.Format ?? "General" : before!.FormatOf(old.Number);
        }

        foreach (var (was, number) in beside)
        {
            var old = before!.Setup.Fields[was];
            var (entries, moved) = PivotEntries.Update(old, data.Columns[fields[number].Column], fields[number].Group, order, Book.Culture);
            fields[number] = fields[number] with { Entries = NotAllGone(before, old, entries), HidesNew = old.HidesNew, Format = SourceFormat(source, fields[number].Column) };
            draft.Fields![was] = number;
            draft.Moved[was] = moved;
            formats[number] = old.Group is null ? before.FormatOf(was) : "General";
        }

        // What is left out; and rows with nothing in them at all are no group of their own.
        var pages = new List<PivotPage>();
        foreach (var (by, number) in numbers)
        {
            var f = fields[number];
            string Name(PivotEntry e) => e.Caption ?? (f.Group is { } g ? g.TextOf(e.Item) : data.Columns[f.Column].Items[e.Item].Value is { IsEmpty: false } v ? v.IsText ? v.Text : NumberFormat.For(formats[number]).Format(v, Book.Culture, Book.Date1904).Text : words[PivotWord.Blank]);
            var had = Old(source.Names[by.Column], by);
            var known = had is not null ? had.Entries.Select(e => e.Item).ToHashSet() : [];
            var hidden = plan.Hidden.GetValueOrDefault(by);
            // What a slicer leaves out of a column that comes into the table only now stays left out: the plan does not speak of it.
            var stayed = hidden is null && had is not null && !IsPlaced(before!.Setup, had.Number);
            f = f with
            {
                Entries = [.. f.Entries.Select(e => e with
                {
                    Hidden = hidden?.Contains(Name(e)) == true || stayed && e.Hidden || f.Group is null && !known.Contains(e.Item) && data.Columns[f.Column].Items[e.Item].Value.IsEmpty && OnlyEmptyRows(data, f.Column, e.Item),
                })],
            };
            if (plan.Filters.Any(x => x.Column == by.Column))
            {
                var shown = Enumerable.Range(0, f.Entries.Count).Where(i => !f.Entries[i].Hidden && !f.Entries[i].Missing).ToList();
                int? one = shown.Count == 1 && f.Entries.Count(e => !e.Missing) > 1 ? shown[0] : null;
                f = one is null ? f : f with { Entries = [.. f.Entries.Select(e => e with { Hidden = false })] };
                pages.Add(new PivotPage(number, one));
            }
            if (f.Entries.All(e => e.Hidden || e.Missing))
            {
                throw new EditRefusedException("pivot.allHidden", f.Name);
            }
            fields[number] = f;
        }
        taken.UnionWith(fields.Select(f => f.Name));
        List<int> rows = [.. plan.Rows.SelectMany(Parts).Select(b => numbers[b])], columns = [.. plan.Columns.SelectMany(Parts).Select(b => numbers[b])];
        var values = plan.Values.Select(a =>
        {
            if (before?.Setup.Values.FirstOrDefault(v => v.Function == a.Function && v.Show == a.Show && before.Setup.Fields[v.Field].Column >= 0 && string.Equals(before.Data.Columns[before.Setup.Fields[v.Field].Column].Name, source.Names[a.Column], StringComparison.OrdinalIgnoreCase)) is { } same)
            {
                return same with { Field = a.Column, Name = FreeAmong(taken, same.Name), BaseField = same.HasBase ? rows[^1] : 0, BaseItem = same.HasBaseItem ? PivotValue.Previous : 0 };
            }
            var value = new PivotValue(a.Column, FreeAmong(taken, FunctionName(a.Function, source.Names[a.Column]) + ShowName(a.Show)), a.Function, ResultFormat(source, data, a)) { Show = a.Show };
            // What goes from item to item goes along the last field down.
            return value with { BaseField = value.HasBase ? rows[^1] : 0, BaseItem = value.HasBaseItem ? PivotValue.Previous : 0 };
        }).ToList();
        var setup = new PivotSetup
        {
            Fields = fields, Rows = rows, Columns = columns, Pages = pages, Values = values, ValuesAt = columns.Count, Filters = [.. (before?.Setup.Filters ?? []).Where(f => f.IsOfDays && draft.Fields!.ContainsKey(f.Field)).Select(f => f with { Field = draft.Fields![f.Field] }), .. plan.Top is { } top ? [PivotFilter.Largest(rows[0], top.Count, !top.Smallest)] : Array.Empty<PivotFilter>()],
            Compact = before?.Setup.Compact ?? false, ValuesCompact = before?.Setup.ValuesCompact ?? false, ValuesOutline = before?.Setup.ValuesOutline ?? false, Headings = before?.Setup.Headings ?? true, Classic = before?.Setup.Classic ?? false,
            TotalColumn = before?.Setup.TotalColumn ?? true, TotalRow = before?.Setup.TotalRow ?? true, ValuesRow = before?.Setup.ValuesRow == true && values.Count > 1 && plan.Columns.Count == 0,
            Missing = before?.Setup.Missing ?? CellValue.Empty, ErrorText = before?.Setup.ErrorText,
        };
        CheckSize(setup, data);
        var layout = new PivotLayout(setup, data, words, f => formats.GetValueOrDefault(f, "General"), Book);
        if (stays.Count == 0 && layout.Rows.All(r => r.Kind == PivotLineKind.Grand))
        {
            throw new EditRefusedException("pivot.nothingLeft");
        }
        return (draft with { Setup = setup, Layout = layout }, data, cache, source);
    }

    private static bool OnlyEmptyRows(PivotData data, int column, int item)
    {
        var rows = data.Columns[column].Rows;
        for (var r = 0; r < rows.Length; r++)
        {
            if (rows[r] == item && data.Columns.Any(c => !c.At(r).Value.IsEmpty))
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>A column with a different value in each row put across would need more columns than there are.</summary>
    private static void CheckSize(PivotSetup setup, PivotData data)
    {
        double across = setup.Values.Count;
        foreach (var f in setup.Columns)
        {
            across *= setup.Fields[f].Entries.Count(e => !e.Hidden && !e.Missing);
        }
        if (setup.Columns.Count == 1 && across > MostPivotColumns)
        {
            throw new EditRefusedException("pivot.tooWide", setup.Fields[setup.Columns[0]].Name, across);
        }
        if ((double)data.Count * setup.Values.Count > MostPivotData)
        {
            throw new EditRefusedException("pivot.tooLarge");
        }
    }

    private const int MostPivotColumns = 1000;
    private const double MostPivotData = 5_000_000;

    // ---- What the user asks for ----

    /// <summary>The smallest and the largest number of a column and how many different ones there are; null when anything else stands in it.</summary>
    public (double Least, double Most, int Different)? PivotRange(PivotSource source, int column)
    {
        var (least, most) = (double.MaxValue, double.MinValue);
        var seen = new HashSet<double>();
        foreach (var (row, col, v) in Book.Calculator.ValuesIn(source.Sheet, new Area(source.Area.Row1 + 1, source.Area.Col1 + column, source.Area.Row2, source.Area.Col1 + column)))
        {
            if (!v.IsNumber || seen.Count == 0 && PivotData.IsDateFormat(Book.Styles[source.Sheet.StyleAt(row, col)].Format))
            {
                return null;
            }
            (least, most) = (Math.Min(least, v.Number), Math.Max(most, v.Number));
            if (seen.Count < 1000)
            {
                seen.Add(v.Number);
            }
        }
        return seen.Count == 0 ? null : (least, most, seen.Count);
    }

    /// <summary>What a pivot table on the list would look like.</summary>
    public PivotPreview PreviewPivot(PivotSource source, PivotPlan plan, int rows = 8, int columns = 5)
    {
        var layout = Draft(source, plan, null).Draft.Layout;
        int height = Math.Min(rows, layout.Height), width = Math.Min(columns, layout.Width);
        var preview = new PivotPreview(new string[height, width], new bool[height, width], new bool[height], layout.Height, layout.Width);
        for (var r = 0; r < height; r++)
        {
            preview.Strong[r] = r < layout.HeadingRows || layout.Rows[r - layout.HeadingRows].Kind != PivotLineKind.Item;
            for (var c = 0; c < width; c++)
            {
                var cell = layout.At(r, c);
                preview.Cells[r, c] = NumberFormat.For(FormatFor(layout, cell)).Format(cell.Value, Book.Culture, Book.Date1904).Text;
                preview.Numbers[r, c] = cell.Role is PivotRole.Value || c >= layout.LabelColumns;
            }
        }
        return preview;
    }

    /// <summary>The items of a column to choose from, for a new table.</summary>
    public IReadOnlyList<PivotChoice> PivotChoices(PivotSource source, PivotPlan plan, PivotBy by) => Choices(Draft(source, plan, null).Draft, source.Names[by.Column], by);

    /// <summary>The items of a column of a table, in its order; null when the table is not arranged by it.</summary>
    public IReadOnlyList<PivotChoice>? PivotChoices(PivotTable table, string column, PivotUnit? unit, double step = 0)
    {
        var known = Understand(table);
        return Choices(new PivotDraft(known.Setup, known.Layout, known), column, new PivotBy(0, unit, step));
    }

    private static List<PivotChoice> Choices(PivotDraft draft, string column, PivotBy by)
    {
        var (setup, layout) = (draft.Setup, draft.Layout);
        var field = setup.Fields.FirstOrDefault(f => IsUsed(setup, f) && f.Entries.Count > 0 && f.Column >= 0 && IsOf(f, by) && string.Equals(setup.Fields[f.Group?.Base ?? f.Number].Source, column, StringComparison.OrdinalIgnoreCase));
        if (field is null)
        {
            return [];
        }
        var one = setup.Pages.FirstOrDefault(p => p.Field == field.Number)?.Entry;
        var seen = field.Group is null ? null : layout.GroupsWithData(field);
        return [.. Enumerable.Range(0, field.Entries.Count).Where(i => !field.Entries[i].Missing && (seen is null || seen.Contains(i))).Select(i => new PivotChoice(layout.NameOf(field, i), one is { } o ? i != o : field.Entries[i].Hidden))];
    }

    /// <summary>What a pivot table shows, in the words of the panel; null when it is arranged in a way the panel cannot say.</summary>
    public PivotPlan? PlanOf(PivotTable table, PivotSource source)
    {
        var known = Understand(table);
        var setup = known.Setup;
        var hidden = new Dictionary<PivotBy, IReadOnlySet<string>>();
        List<PivotBy>? Read(IEnumerable<int> numbers)
        {
            var bys = new List<PivotBy>();
            foreach (var f in numbers.Select(n => setup.Fields[n]))
            {
                var at = IndexOf(source.Names, known.Data.Columns[f.Column].Name);
                var by = f.Group is { } g ? new PivotBy(at, g.Unit, g.Unit == PivotUnit.Ranges || g.Step > 1 ? g.Step : 0) : new PivotBy(at);
                if (at < 0 || f.Group?.ByHand == true || !by.IsSound)
                {
                    return null;
                }
                if (by.Unit is PivotUnit.Months or PivotUnit.Quarters)
                {
                    // Months are always those of a year, which stands right before them.
                    if (bys.Count == 0 || bys[^1] != by with { Unit = PivotUnit.Years })
                    {
                        return null;
                    }
                    bys.RemoveAt(bys.Count - 1);
                }
                bys.Add(by);
                var one = setup.Pages.FirstOrDefault(p => p.Field == f.Number)?.Entry;
                if (Enumerable.Range(0, f.Entries.Count).Where(i => one is { } o ? i != o : f.Entries[i].Hidden).Select(i => known.Layout.NameOf(f, i)).ToHashSet() is { Count: > 0 } names)
                {
                    hidden[by] = names;
                }
            }
            return bys;
        }
        // What is calculated or put together by hand would be lost, even where the table does not show it at the moment. Totals of another kind beside
        // a new order or filter come out differently in Excel.
        if (setup.Rows.Count == 0 || PivotData.Child(table.Cache, "calculatedItems") is not null || setup.Fields.Any(f => f.Formula is not null || f.Group?.ByHand == true || f.HasOwnSubtotals && IsUsed(setup, f)) || setup.Several && (setup.ValuesDown || setup.ValuesAt != setup.Columns.Count)
            || Read(setup.Rows) is not { } rows || Read(setup.Columns) is not { } columns || Read(setup.Pages.Select(p => p.Field)) is not { } filters)
        {
            return null;
        }
        // What the panel has no words for must not get lost when something else is changed with it.
        PivotSort? Sorted(int f) => setup.Fields[f] is { Sort: { } sort, Order: not PivotOrder.Manual } ? sort : null;
        var largestFirst = Sorted(setup.Rows[^1]) is { Value: 0, At.Count: 0 } && setup.Fields[setup.Rows[^1]].Order == PivotOrder.Descending;
        // A timeline has a window of its own to say what it lets through.
        var lines = SlicedFields(known).Select(f => f.Number).ToHashSet();
        var filtersHere = setup.Filters.Where(f => !(f.IsOfDays && lines.Contains(f.Field))).ToList();
        var top = filtersHere is [{ IsCount: true, Measure: 0 } only] && only.Field == setup.Rows[0] && only.Low == Math.Floor(only.Low) && only.Low is >= 1 and < 100_000 ? new PivotTop((int)only.Low, !only.Top) : null;
        if (setup.Columns.Any(f => Sorted(f) is not null) || setup.Rows.Any(f => setup.Fields[f].Group is null ? Sorted(f) is not null != largestFirst || largestFirst && (Sorted(f) is not { Value: 0, At.Count: 0 } || setup.Fields[f].Order != PivotOrder.Descending) : Sorted(f) is not null)
            || filtersHere.Count > 0 && top is null || setup.Values.Any(v => v.HasBase && v.BaseField != setup.Rows[^1] || v.HasBaseItem && v.BaseItem != PivotValue.Previous))
        {
            return null;
        }
        var values = setup.Values.Select(v => new PivotAsk(IndexOf(source.Names, known.Data.Columns[setup.Fields[v.Field].Column].Name), v.Function, v.Show)).ToList();
        var plan = new PivotPlan { Rows = rows, Columns = columns, Filters = filters, Values = values, Hidden = hidden, LargestFirst = largestFirst, Top = top };
        return values.Any(v => v.Column < 0) || rows.Concat(columns).Concat(filters).Select(b => b.Column).Distinct().Count() != rows.Count + columns.Count + filters.Count || values.Distinct().Count() != values.Count ? null : plan;
    }

    /// <summary>Makes a pivot table on a sheet of its own, right behind that of the list, or in cells that are free.</summary>
    /// <param name="to">The first cell of the table with its filters; null for a new sheet.</param>
    public PivotDone AddPivot(PivotSource from, PivotPlan plan, string sheetName, (Sheet Sheet, CellPos Cell)? to = null)
    {
        if (to is null)
        {
            CheckStructure();
        }
        else if (!to.Value.Sheet.IsWorksheet)
        {
            throw new EditRefusedException("refused.notWorksheet");
        }
        var (draft, data, fields, source) = Draft(from, plan, null);
        var sheet = to?.Sheet ?? new Sheet(Book, FreeName(sheetName)) { SheetId = NextSheetId, Changed = true };
        var above = draft.Setup.Pages.Count > 0 ? draft.Setup.Pages.Count + 1 : 0;
        // With room for one filter above it, so it need not move when one is added.
        var (top, left) = to is { Cell: var cell } ? (cell.Row + above, cell.Col) : (Math.Max(2, above), 0);
        var body = new Area(top, left, top + draft.Layout.Height - 1, left + draft.Layout.Width - 1);
        CheckPlace(sheet, draft, body, null, []);
        using var note = Note(source.Sheet, source.Area, () => new PivotStep(PivotSpec.Of(plan, source.Names), sheetName, sheet.Name) { To = to is { } t ? A1.Cell(t.Cell.Row, t.Cell.Col) : null });
        var part = "";
        Do("undo.pivot", sheet, to is null ? Area.Of(0, 0) : body, () =>
        {
            if (to is null)
            {
                Book.InsertSheet(Book.Sheets.IndexOf(source.Sheet) + 1, sheet);
            }
            var home = HomePart(sheet);
            var package = Book.Package!.Clone();
            var (cache, id) = NewCache(package, fields, data, source, null, null);
            part = package.FreeName("xl/pivotTables/pivotTable{0}.xml");
            package.Set(part, PivotWriter.Table(draft.Layout, body, FreePivotName(), id, null, null, null, Book.Styles.FormatNumber), PivotWriter.TableType);
            package.AddRel(part, Office + "pivotCacheDefinition", cache);
            package.AddRel(home, Office + "pivotTable", part);
            Book.SetPackage(package);
            PutPivot(sheet, draft, body, null);
            FitColumns(sheet, draft, body, to is null);
        });
        return new PivotDone(sheet.Pivots.All.First(p => p.Part == part), 0);
    }

    /// <summary>The first row of a table that is worked out anew: where it was, or lower when its filters need the room.</summary>
    private int TopAfter(PivotDraft draft)
    {
        var (old, filters) = (draft.Before!.Table, draft.Setup.Pages.Count);
        var row = old.Body.Row1;
        if (filters == 0)
        {
            return row;
        }
        var first = row - filters - 1;
        return first >= 0 && Book.Calculator.ValuesIn(old.Sheet, new Area(first, old.Body.Col1, row - 1, old.Body.Col1 + 1)).All(v => old.Has(v.Row, v.Col)) ? row : old.Full.Row1 + filters + 1;
    }

    private string FreePivotName()
    {
        var taken = Book.Sheets.SelectMany(s => s.Pivots.All).Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var i = 1; ; i++)
        {
            if ((Hungarian ? "Kimutatás" : "PivotTable") + i.ToString(CultureInfo.InvariantCulture) is var name && !taken.Contains(name))
            {
                return name;
            }
        }
    }

    /// <summary>Puts a new copy of the data into the file and enters it in the workbook's list.</summary>
    private (string Part, int Id) NewCache(OoxmlPackage package, List<PivotCacheField> fields, PivotData data, PivotSource source, XElement? before, Dictionary<int, int>? places)
    {
        var part = package.FreeName("xl/pivotCache/pivotCacheDefinition{0}.xml");
        var records = package.FreeName("xl/pivotCache/pivotCacheRecords{0}.xml");
        var xml = PivotWriter.Cache(fields, data, source.Xml!, before, places, Serial.From(Book.Now()), Book.Date1904);
        package.Set(part, [], PivotWriter.CacheType);
        package.Set(records, PivotWriter.Records(fields, data, xml.Name.Namespace, Book.Date1904), PivotWriter.RecordsType);
        xml.SetAttributeValue(Sheet.RelNs + "id", package.AddRel(part, Office + "pivotCacheRecords", records));
        package.Set(part, xml);
        var book = new XElement(Book.Xml ?? package.Xml(package.MainPart!)!);
        var n = book.Name.Namespace;
        var list = book.Element(n + "pivotCaches");
        var id = (list?.Elements() ?? []).Select(e => int.TryParse((string?)e.Attribute("cacheId"), out var i) ? i : 0).DefaultIfEmpty(0).Max() + 1;
        var entry = new XElement(n + "pivotCache", new XAttribute("cacheId", id), new XAttribute(Sheet.RelNs + "id", package.AddRel(package.MainPart!, Office + "pivotCacheDefinition", part)));
        if (list is null)
        {
            Files.XlsxWriter.Place(book, new XElement(n + "pivotCaches", entry));
        }
        else
        {
            list.Add(entry);
        }
        Book.SetBookXml(book);
        return (part, id);
    }

    /// <summary>Works a pivot table out anew from the list as it is now, and those that share its data with it.</summary>
    public PivotDone RefreshPivot(PivotTable table)
    {
        using var note = Note(table.Sheet, table.Full, () => new RefreshPivotsStep());
        return Refreshed("undo.pivotRefresh", table, null);
    }

    /// <param name="name">The name of the step.</param>
    /// <param name="table">The table.</param>
    /// <param name="listed">A column whose items the table has to list, because a slicer is going to choose from them.</param>
    private PivotDone Refreshed(string name, PivotTable table, string? listed)
    {
        var tables = Sharing(table);
        var cases = tables.Select(Understand).ToList();
        var source = SourceOf(table);
        var old = cases[0].Table.Cache!;
        var n = old.Name.Namespace;
        var had = PivotData.Child(old, "cacheFields")!.Elements().ToList();
        // Where the fields are now: those of the columns by their names, then the years beside months.
        var own = cases[0].Setup.Fields;
        var fields = new Dictionary<int, int>();
        foreach (var f in own.Where(f => Sheet.Flag(had[f.Number], "databaseField", true)))
        {
            var at = IndexOf(source.Names, TableInfo.Unescape((string?)had[f.Number].Attribute("name") ?? ""));
            if (at >= 0)
            {
                fields[f.Number] = at;
            }
            else if (cases.Any(c => IsUsed(c.Setup, c.Setup.Fields[f.Number]) || UsedColumns(c.Setup).Contains(f.Column)) || own.Any(x => x.Group?.Base == f.Number) || cases[0].Setup.CalculatedItems.Any(i => i.Field == f.Number))
            {
                throw new EditRefusedException("pivot.cannot.columnGone", f.Source);
            }
        }
        var count = source.Names.Count;
        foreach (var f in own.Where(f => !fields.ContainsKey(f.Number) && !Sheet.Flag(had[f.Number], "databaseField", true)))
        {
            if (IndexOf(source.Names, f.Source) >= 0)
            {
                // By now the list has a column of the same name as a calculated field.
                throw new EditRefusedException("pivot.cannot.items");
            }
            fields[f.Number] = count++;
        }
        foreach (var r in old.Elements().Where(e => e.Name.LocalName == "calculatedItems").Descendants().Where(e => e.Name.LocalName == "reference"))
        {
            if (PivotSetup.Number(r, "field") is { } f && !fields.ContainsKey(f))
            {
                throw new EditRefusedException("pivot.cannot.columnGone", f < own.Count ? own[f].Source : "");
            }
        }
        source = CheckGroups(source, own.Where(f => f.Group is { ByHand: false }).Select(f => (fields[f.Group!.Base], f.Group.OfDays)));
        var from = fields.ToDictionary(p => p.Value, p => p.Key);
        bool Listed(int f) => string.Equals(own[f].Source, listed, StringComparison.OrdinalIgnoreCase) || PivotData.Child(had[f], "sharedItems")?.HasElements == true || own.Any(x => x.Group?.Base == f) || cases.Any(c => c.Setup.Fields[f].Entries.Count > 0 && IsUsed(c.Setup, c.Setup.Fields[f]));
        // Of days that are only put together by month nobody needs those that have gone; items the tables show or put together by hand keep their numbers.
        bool Kept(int f) => own.All(x => x.Group?.Base != f) || own.Any(x => x.Group is { ByHand: true } g && g.Base == f) || cases.Any(c => c.Setup.Fields[f] is { Group: null, Entries.Count: > 0 });
        var data = PivotData.From(source.Sheet, source.Area, source.Names, c => from.TryGetValue(c, out var f) && Listed(f) && Kept(f) ? cases[0].Data.Columns[own[f].Column].Items : null);
        var cache = new List<PivotCacheField>();
        for (var i = 0; i < count; i++)
        {
            if (!from.TryGetValue(i, out var f))
            {
                cache.Add(new PivotCacheField(source.Names[i], i));
                continue;
            }
            var at = own[f].Formula is not null ? -1 : own[f].Group is { } b ? fields[b.Base] : i;
            var group = own[f].Group is not { } g ? null : g.ByHand ? g.With(at, data.Columns[at]) : GroupOf(data, at, at, g.Unit!.Value, g.Step, g);
            var parent = int.TryParse((string?)PivotData.Child(had[f], "fieldGroup")?.Attribute("par"), out var par) && fields.TryGetValue(par, out var now) ? now : (int?)null;
            var made = (PivotData.Child(had[f], "sharedItems")?.Elements() ?? []).Select((x, n) => (x, n)).Where(p => Sheet.Flag(p.x, "f", false)).Select(p => p.n).ToHashSet();
            if (made.Count > 0 && data.Columns[at].Used() is var there && made.Any(n => there[n]))
            {
                // By now the list has an entry of the same name as the calculated one.
                throw new EditRefusedException("pivot.cannot.items");
            }
            cache.Add(new PivotCacheField(i < source.Names.Count ? source.Names[i] : own[f].Source, at, i < source.Names.Count) { Group = group, Parent = parent, Listed = Listed(f), Calculated = made, Xml = had[f] });
        }

        var drafts = Agreed(cases.Select(c => Renewed(c, fields, cache, source, data, listed)).ToList(), data);
        var unseen = cases.SelectMany((c, i) => NewButHidden(c, drafts[i], data)).ToList();
        Rewrite(name, table, drafts, package =>
        {
            var xml = PivotWriter.Cache(cache, data, source.Xml!, old, fields, Serial.From(Book.Now()), Book.Date1904);
            package.Set(table.CachePart!, xml);
            package.Set(package.RelOfKind(table.CachePart!, "pivotCacheRecords")!.Target, PivotWriter.Records(cache, data, n, Book.Date1904));
            return (table.CachePart!, null);
        });
        return new PivotDone(table.Sheet.Pivots.All.First(p => p.Part == table.Part), source.Grown) { Unseen = [.. unseen.Distinct()] };
    }

    /// <summary>A table worked out from new data. Items it had keep their places and names.</summary>
    /// <param name="c">The table as it was.</param>
    /// <param name="fields">Where each of its fields is in the new copy of the data.</param>
    /// <param name="cache">The fields of the new copy.</param>
    /// <param name="listed">A field whose items it has to list, whether it shows them or not.</param>
    private PivotDraft Renewed(PivotCase c, Dictionary<int, int> fields, List<PivotCacheField> cache, PivotSource source, PivotData data, string? listed)
    {
        var from = fields.ToDictionary(p => p.Value, p => p.Key);
        var order = PivotEntries.UsualOrder(Book);
        var today = Serial.From(Book.Now());
        var draft = new PivotDraft(null!, null!, c) { Fields = fields };
        var made = new List<PivotField>();
        for (var i = 0; i < cache.Count; i++)
        {
            if (!from.TryGetValue(i, out var f))
            {
                made.Add(new PivotField { Number = i, Source = cache[i].Name, Name = cache[i].Name, Column = cache[i].Column, Group = cache[i].Group, Compact = c.Setup.Fields[0].Compact, Outline = c.Setup.Fields[0].Outline });
                continue;
            }
            var was = c.Setup.Fields[f];
            var field = was with { Number = i, Source = cache[i].Name, Name = was.Name == was.Source ? cache[i].Name : was.Name, Column = cache[i].Column, Group = cache[i].Group };
            if (was.Entries.Count > 0 || string.Equals(was.Source, listed, StringComparison.OrdinalIgnoreCase))
            {
                var (entries, moved) = PivotEntries.Update(was, data.Columns[field.Column], field.Group, order, Book.Culture);
                if (was.Entries.Count == 0 && field.Group is null)
                {
                    // All of its items are listed, those that have gone from the list as well.
                    var there = entries.Select(e => e.Item).ToHashSet();
                    entries = [.. entries, .. Enumerable.Range(0, data.Columns[field.Column].Items.Count).Where(n => !there.Contains(n)).Select(n => new PivotEntry(n) { Missing = true })];
                }
                field = field with { Entries = NotAllGone(c, was, WithoutEmptyRows(was, entries, data, field)) };
                draft.Moved[f] = moved;
            }
            made.Add(field);
        }
        int Place(int field, int place) => draft.Moved.GetValueOrDefault(field) is { } places && place >= 0 && place < places.Length ? places[place] : place;
        for (var i = 0; i < made.Count; i++)
        {
            if (made[i].Sort is { At.Count: > 0 } sort)
            {
                made[i] = made[i] with { Sort = sort with { At = [.. sort.At.Select(a => (fields.GetValueOrDefault(a.Field, -1), Place(a.Field, a.Place)))] } };
            }
        }
        // Nothing in a table may be called like a column of its list, which may have got that name just now.
        var columns = source.Names.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var called = made.Select(f => f.Name).Concat(c.Setup.Values.Select(v => v.Name)).Concat(source.Names).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < made.Count; i++)
        {
            if (made[i].Name != made[i].Source && columns.Contains(made[i].Name))
            {
                made[i] = made[i] with { Name = FreeAmong(called, made[i].Name) };
            }
        }
        var setup = c.Setup with
        {
            Fields = made, Rows = [.. c.Setup.Rows.Select(f => fields[f])], Columns = [.. c.Setup.Columns.Select(f => fields[f])],
            Values = [.. c.Setup.Values.Select(v => v with { Name = columns.Contains(v.Name) ? FreeAmong(called, v.Name) : v.Name, Field = fields[v.Field], BaseField = fields.GetValueOrDefault(v.BaseField, -1), BaseItem = v.HasBaseItem && v.BaseItem < PivotValue.Previous ? Place(v.BaseField, v.BaseItem) : v.BaseItem })],
            Pages = [.. c.Setup.Pages.Select(p => new PivotPage(fields[p.Field], p.Entry is { } e ? draft.Moved[p.Field][e] is >= 0 and var at ? at : throw new EditRefusedException("pivot.cannot.filterGone", c.Setup.Fields[p.Field].Name) : null))],
            Filters = [.. c.Setup.Filters.Select(f => (f with { Field = fields[f.Field] }).On(today))], CalculatedItems = [.. c.Setup.CalculatedItems.Select(i => i with { Field = fields[i.Field] })],
        };
        CheckSize(setup, data);
        return draft with { Setup = setup, Layout = new PivotLayout(setup, data, c.Words, f => from.TryGetValue(f, out var o) ? c.FormatOf(o) : "General", Book) };
    }

    /// <summary>Tables that one slicer filters leave out the same: an item that is new in the list, and left out by one of them, is left out by all.</summary>
    private List<PivotDraft> Agreed(List<PivotDraft> drafts, PivotData data)
    {
        foreach (var cache in Book.Slicers.Caches.Where(s => !s.IsOfTable && !s.IsTimeline && s.Pivots.Count > 1))
        {
            var of = new List<(int At, int Field)>();
            for (var i = 0; i < drafts.Count; i++)
            {
                if (cache.Pivots.Any(p => p.Part == drafts[i].Before!.Table.Part) && FieldOf(drafts[i].Before!, cache.Field) is { } old && drafts[i].Fields!.TryGetValue(old.Number, out var field) && drafts[i].Setup.Pages.All(p => p.Field != field))
                {
                    of.Add((i, field));
                }
            }
            var hidden = of.SelectMany(o => drafts[o.At].Setup.Fields[o.Field].Entries).Where(e => e is { Hidden: true, Missing: false }).Select(e => e.Item).ToHashSet();
            if (of.Count < 2 || of.Exists(o => drafts[o.At].Setup.Fields[o.Field].Entries.All(e => e.Missing || hidden.Contains(e.Item))))
            {
                continue;
            }
            foreach (var (at, field) in of)
            {
                var d = drafts[at];
                if (d.Setup.Fields[field].Entries.All(e => e.Missing || e.Hidden == hidden.Contains(e.Item)))
                {
                    continue;
                }
                var from = d.Fields!.ToDictionary(p => p.Value, p => p.Key);
                var setup = d.Setup with { Fields = [.. d.Setup.Fields.Select(f => f.Number != field ? f : f with { Entries = [.. f.Entries.Select(e => e.Missing ? e : e with { Hidden = hidden.Contains(e.Item) })] })] };
                drafts[at] = d with { Setup = setup, Layout = new PivotLayout(setup, data, d.Before!.Words, f => from.TryGetValue(f, out var o) ? d.Before.FormatOf(o) : "General", Book) };
            }
        }
        return drafts;
    }

    /// <summary>The names of items that are new in the list but left out, because the table shows chosen ones only.</summary>
    private static IEnumerable<string> NewButHidden(PivotCase c, PivotDraft now, PivotData data)
    {
        foreach (var was in c.Setup.Fields.Where(f => IsUsed(c.Setup, f) && now.Fields!.ContainsKey(f.Number)))
        {
            var field = now.Setup.Fields[now.Fields![was.Number]];
            var known = was.Entries.Where(e => !e.Missing).Select(e => e.Item).ToHashSet();
            for (var i = 0; i < field.Entries.Count && field.Group is null; i++)
            {
                if (field.Entries[i] is { Hidden: true, Missing: false } e && !known.Contains(e.Item) && !data.Columns[field.Column].Items[e.Item].Value.IsEmpty)
                {
                    yield return now.Layout.NameOf(field, i);
                }
            }
        }
    }

    /// <summary>In a slicer something is always chosen: when none of the chosen items is there any more, all others are shown again.</summary>
    private IReadOnlyList<PivotEntry> NotAllGone(PivotCase known, PivotField was, IReadOnlyList<PivotEntry> entries) => Book.Slicers.Of(known.Table).Any(s => !s.IsTimeline && string.Equals(s.Field, was.Source, StringComparison.OrdinalIgnoreCase)) && was.Entries.Any(e => !e.Hidden && !e.Missing) && entries.Any(e => !e.Missing) && entries.All(e => e.Hidden || e.Missing) ? [.. entries.Select(e => e with { Hidden = false })] : entries;

    /// <summary>Rows with nothing in them at all are left out where new groups are shown; with data in them they come back.</summary>
    private static IReadOnlyList<PivotEntry> WithoutEmptyRows(PivotField was, IReadOnlyList<PivotEntry> entries, PivotData data, PivotField field)
    {
        if (field.Group is not null || field.Column < 0 || was.HidesNew)
        {
            return entries;
        }
        var known = was.Entries.ToDictionary(e => e.Item);
        return [.. entries.Select(e => e.Calculated || !data.Columns[field.Column].Items[e.Item].Value.IsEmpty || e.Missing || known.TryGetValue(e.Item, out var old) && !old.Missing && !old.Hidden ? e : e with { Hidden = OnlyEmptyRows(data, field.Column, e.Item) })];
    }

    /// <summary>Arranges a pivot table in another way, with the data as it is now.</summary>
    public PivotDone ChangePivot(PivotTable table, PivotPlan plan)
    {
        var known = Understand(table);
        if (PlanOf(table, SourceOf(table)) is null)
        {
            throw new EditRefusedException("pivot.cannot.arrange");
        }
        var (draft, data, fields, source) = Draft(SourceOf(table), plan, known);
        var alone = Sharing(table).Count == 1;
        using var note = Note(table.Sheet, table.Full, () => new ChangePivotStep(PivotSpec.Of(plan, source.Names)));
        // A slicer works on tables that share their data: one that is arranged anew has to come back to the others.
        var others = alone ? [] : Book.Slicers.Of(table).SelectMany(c => c.Pivots).Where(p => p.Part != table.Part).DistinctBy(p => p.Part).ToList();
        void Arrange() => Rewrite("undo.pivotChange", table, [draft], package =>
        {
            if (!alone)
            {
                // The others go on showing the data they have.
                var xml = new XElement(known.Table.Cache!);
                xml.Elements().Where(e => e.Name.LocalName == "extLst").Remove();
                return NewCache(package, fields, data, source, xml, draft.Fields);
            }
            var cache = PivotWriter.Cache(fields, data, source.Xml!, known.Table.Cache, draft.Fields, Serial.From(Book.Now()), Book.Date1904);
            package.Set(table.CachePart!, cache);
            package.Set(package.RelOfKind(table.CachePart!, "pivotCacheRecords")!.Target, PivotWriter.Records(fields, data, cache.Name.Namespace, Book.Date1904));
            return (table.CachePart!, null);
        });
        if (others.Count == 0)
        {
            Arrange();
        }
        else
        {
            Do("undo.pivotChange", table.Sheet, table.Full, () =>
            {
                Arrange();
                ShareCache([table, others[0]]);
                // What was chosen in the panel for one of them counts for all that a slicer goes by together.
                foreach (var cache in Book.Slicers.Of(table.Sheet.Pivots.All.First(p => p.Part == table.Part)).Where(s => s.Pivots.Count > 1).ToList())
                {
                    var first = cache.Pivots.First(p => p.Part == table.Part);
                    var (field, change) = ChosenIn(first, cache);
                    if (field is not null && cache.Pivots.Where(p => p.Part != table.Part).ToList() is var rest && rest.Exists(p => !Agrees(p, first, cache)))
                    {
                        Resliced("undo.pivotChange", rest, change);
                    }
                }
            });
        }
        return new PivotDone(table.Sheet.Pivots.All.First(p => p.Part == table.Part), source.Grown);
    }

    // ---- Folding away ----

    /// <summary>The group whose name stands in a cell of a pivot table; null where there is none, or nothing below it to fold away.</summary>
    public PivotFold? PivotFoldAt(PivotTable table, int row, int col)
    {
        try
        {
            var (known, body) = (Understand(table), table.Body);
            if (!body.Contains(row, col))
            {
                return null;
            }
            var layout = known.Layout;
            var (r, c) = (row - body.Row1, col - body.Col1);
            var isDown = r >= layout.HeadingRows;
            if (isDown == c >= layout.LabelColumns)
            {
                return null;
            }
            var cell = layout.At(r, c);
            var line = isDown ? layout.Rows[r - layout.HeadingRows] : layout.Columns[c - layout.LabelColumns];
            var fields = isDown ? known.Setup.Rows : known.Setup.Columns;
            if (cell.Role is not (PivotRole.RowLabel or PivotRole.ColumnLabel) || line.Kind != PivotLineKind.Item || cell.Field < 0 || cell.Value.IsEmpty || fields.Count < 2 || cell.Field == fields[^1])
            {
                return null;
            }
            var field = known.Setup.Fields[cell.Field];
            var place = field.Entries.ToList().FindIndex(e => e.Item == cell.Item);
            return new PivotFold(field.Name, layout.NameOf(field, place), field.Entries[place].Folded);
        }
        catch (EditRefusedException)
        {
            return null;
        }
    }

    /// <summary>
    /// Folds the parts of a group away or shows them again; without a name those of all groups of the field. The numbers stay as they
    /// are, even when the list has changed since: only a refresh changes these.
    /// </summary>
    public PivotDone FoldPivot(PivotTable table, string field, string? item, bool folded)
    {
        var known = Understand(table);
        var (setup, layout) = (known.Setup, known.Layout);
        var number = setup.Rows.Concat(setup.Columns).FirstOrDefault(f => string.Equals(setup.Fields[f].Name, field, StringComparison.CurrentCultureIgnoreCase), -1);
        var places = number < 0 ? [] : Enumerable.Range(0, setup.Fields[number].Entries.Count).Where(p => item is null || string.Equals(layout.NameOf(setup.Fields[number], p), item, StringComparison.CurrentCultureIgnoreCase)).ToHashSet();
        if (places.Count == 0 || number == setup.Rows.LastOrDefault(-1) || number == setup.Columns.LastOrDefault(-1))
        {
            throw new EditRefusedException("pivot.noGroup", item ?? field);
        }
        using var note = Note(table.Sheet, table.Full, () => new FoldPivotStep(field, item, folded));
        var now = setup with { Fields = [.. setup.Fields.Select(f => f.Number == number ? f with { Entries = [.. f.Entries.Select((e, p) => places.Contains(p) ? e with { Folded = folded } : e)] } : f)] };
        var draft = new PivotDraft(now, new PivotLayout(now, known.Data, known.Words, known.FormatOf, Book), known);
        Rewrite(folded ? "undo.pivotFold" : "undo.pivotUnfold", table, [draft], _ => (table.CachePart!, null));
        return new PivotDone(table.Sheet.Pivots.All.First(p => p.Part == table.Part), 0);
    }

    // ---- Writing down ----

    private void Rewrite(string name, PivotTable first, List<PivotDraft> drafts, Func<OoxmlPackage, (string Cache, int? Id)> writeCache)
    {
        var places = drafts.Select(d =>
        {
            var top = TopAfter(d);
            return new Area(top, d.Before!.Table.Body.Col1, top + d.Layout.Height - 1, d.Before.Table.Body.Col1 + d.Layout.Width - 1);
        }).ToList();
        for (var i = 0; i < drafts.Count; i++)
        {
            CheckPlace(drafts[i].Before!.Table.Sheet, drafts[i], places[i], drafts[i].Before!.Table, [.. Enumerable.Range(0, drafts.Count).Where(j => j != i && drafts[j].Before!.Table.Sheet == drafts[i].Before!.Table.Sheet).Select(j => places[j])]);
        }
        var main = drafts.FindIndex(d => d.Before!.Table.Part == first.Part);
        var charts = drafts.Select((d, i) => ChartsAfter(d, places[i])).ToList();
        Do(name, first.Sheet, places[main], () =>
        {
            // The formats are looked at before anything is written over.
            var formats = drafts.Select(d => new PivotFormats(d.Before!)).ToList();
            var package = Book.Package!.Clone();
            var (cache, id) = writeCache(package);
            var definitions = new List<XElement>();
            for (var i = 0; i < drafts.Count; i++)
            {
                var (d, table) = (drafts[i], drafts[i].Before!.Table);
                var number = id ?? (int.TryParse((string?)table.Xml.Attribute("cacheId"), out var known) ? known : 0);
                var xml = PivotWriter.Table(d.Layout, places[i], table.Name, number, table.Xml, d.Fields, d.Moved, Book.Styles.FormatNumber);
                PivotColours.Tidy(xml, d.Layout, places[i]);
                definitions.Add(xml);
                package.Set(table.Part, xml);
                if (!string.Equals(cache, table.CachePart, StringComparison.OrdinalIgnoreCase))
                {
                    package.RemoveRel(table.Part, package.RelOfKind(table.Part, "pivotCacheDefinition")!.Id);
                    package.AddRel(table.Part, Office + "pivotCacheDefinition", cache);
                }
                foreach (var (part, chart) in charts[i])
                {
                    package.Set(part, chart);
                }
            }
            TellSlicers(package, drafts, cache);
            Book.SetPackage(package);
            for (var i = 0; i < drafts.Count; i++)
            {
                PutPivot(drafts[i].Before!.Table.Sheet, drafts[i], places[i], formats[i]);
                FitColumns(drafts[i].Before!.Table.Sheet, drafts[i], places[i], false);
                PivotColours.Put(Book, drafts[i].Before!.Table.Sheet, drafts[i].Before!.Table.Xml, definitions[i], drafts[i].Layout, places[i]);
            }
        });
    }

    /// <summary>The filters above a table: a row for each, with an empty row below them.</summary>
    private static Area? PagesOf(PivotDraft draft, Area body) => draft.Setup.Pages.Count == 0 ? null : new Area(body.Row1 - draft.Setup.Pages.Count - 1, body.Col1, body.Row1 - 2, body.Col1 + 1);

    private static Area FullOf(PivotDraft draft, Area body) => PagesOf(draft, body) is { } pages ? body.Union(pages) : body;

    /// <summary>
    /// Nothing is written over that does not belong to the table itself. What stands beside its filters or in the row
    /// below them is the user's: it stays.
    /// </summary>
    private void CheckPlace(Sheet sheet, PivotDraft draft, Area body, PivotTable? old, List<Area> others)
    {
        if (body.Row2 >= A1.MaxRows || body.Col2 >= A1.MaxCols)
        {
            throw new EditRefusedException("pivot.tooLarge");
        }
        var full = FullOf(draft, body);
        if (IsGuarded(sheet) && !sheet.Lock.May.HasFlag(Permissions.Pivots) && HasLocked(sheet, old is null ? full : full.Union(old.Full)))
        {
            throw Shut(sheet);
        }
        Area[] needed = PagesOf(draft, body) is { } pages ? [pages, body] : [body];
        foreach (var (row, col, _) in needed.SelectMany(a => Book.Calculator.ValuesIn(sheet, a)))
        {
            if (old?.Has(row, col) != true)
            {
                throw new EditRefusedException("pivot.noRoom", A1.Cell(row, col), full.Rows, full.Cols);
            }
        }
        if (sheet.Pivots.All.FirstOrDefault(p => p.Part != old?.Part && needed.Any(p.Overlaps)) is { } other)
        {
            throw new EditRefusedException("pivot.noRoom", A1.Cell(other.Full.Row1, other.Full.Col1), full.Rows, full.Cols);
        }
        if (others.Any(a => a.Overlaps(full)))
        {
            throw new EditRefusedException("pivot.noRoomOther");
        }
        if (Book.Tables.FirstOrDefault(t => t.Sheet == sheet && needed.Any(t.Area.Overlaps)) is { } table)
        {
            throw new EditRefusedException("pivot.noRoom", A1.Cell(table.Area.Row1, table.Area.Col1), full.Rows, full.Cols);
        }
        if (sheet.Merges.Where(m => needed.Any(m.Overlaps)).Take(1).ToList() is [var merge])
        {
            throw new EditRefusedException("pivot.noRoom", A1.Cell(merge.Row1, merge.Col1), full.Rows, full.Cols);
        }
    }

    /// <summary>How a cell of the table is to be shown when it has no format yet.</summary>
    private static string FormatFor(PivotLayout layout, in PivotCell cell) => cell.Role switch
    {
        PivotRole.Value when cell.Field >= 0 => layout.Setup.Values[cell.Field].Format ?? "General",
        PivotRole.RowLabel or PivotRole.ColumnLabel or PivotRole.PageValue when cell.Field >= 0 && cell.Value.IsNumber => layout.Formats(cell.Field),
        _ => "General",
    };

    private void PutPivot(Sheet sheet, PivotDraft draft, Area body, PivotFormats? formats)
    {
        var layout = draft.Layout;
        var made = new Dictionary<(int Style, string Format, bool Left, int Indent), int>();
        int Style(int from, string format, bool left, int indent)
        {
            if (!made.TryGetValue((from, format, left, indent), out var style))
            {
                made[(from, format, left, indent)] = style = Book.Styles.With(from, new StyleChange { Format = format, HAlign = left ? HAlign.Left : null, Indent = indent > 0 ? indent : null });
            }
            return style;
        }
        void Put(int row, int col, CellValue value, int style)
        {
            if (sheet.Cells.Get(row, col) is { Formula: null, Extra: null } same && same.Constant == value && same.Style == style)
            {
                return;
            }
            Book.Put(sheet, row, col, new Cell(value, null, style));
        }
        if (draft.Before?.Table is { } old)
        {
            var pages = PagesOf(draft, body);
            foreach (var (row, col, _) in sheet.Cells.In(old.Full).ToList())
            {
                if (old.Has(row, col) && !body.Contains(row, col) && pages?.Contains(row, col) != true)
                {
                    Book.Put(sheet, row, col, null);
                }
            }
        }
        for (var r = 0; r < layout.Height; r++)
        {
            for (var c = 0; c < layout.Width; c++)
            {
                var cell = layout.At(r, c);
                var exact = false;
                var style = formats?.At(layout, r, c, cell, out exact) ?? 0;
                if (!exact)
                {
                    var label = cell.Role == PivotRole.RowLabel && cell.Field >= 0;
                    var inside = label && formats is null && cell.Word != PivotWord.Total && cell.Level > 0 && !layout.Setup.ValuesDown && layout.Setup.Fields[layout.Setup.Rows[cell.Level - 1]].SharesColumn ? cell.Level : 0;
                    style = Style(style, FormatFor(layout, cell), cell.Value.IsNumber && cell.Role is PivotRole.RowLabel or PivotRole.ColumnLabel, inside);
                }
                Put(body.Row1 + r, body.Col1 + c, cell.Value, style);
            }
        }
        for (var p = 0; p < draft.Setup.Pages.Count; p++)
        {
            var (name, choice) = layout.Page(p);
            var row = body.Row1 - draft.Setup.Pages.Count - 1 + p;
            var source = draft.Setup.Fields[name.Field].Source;
            Put(row, body.Col1, name.Value, formats?.Pages.GetValueOrDefault((PivotRole.PageName, source)) ?? 0);
            var style = formats?.Pages.GetValueOrDefault((PivotRole.PageValue, source)) ?? 0;
            Put(row, body.Col1 + 1, choice.Value, choice.Value.IsNumber ? Style(style, FormatFor(layout, choice), true, 0) : style);
        }
    }

    /// <summary>The button that folds a group away stands behind its name.</summary>
    private static bool IsFoldable(PivotDraft draft, Area body, int row, int col)
    {
        var layout = draft.Layout;
        var (r, c) = (row - body.Row1, col - body.Col1);
        var isDown = r >= layout.HeadingRows;
        var fields = isDown ? draft.Setup.Rows : draft.Setup.Columns;
        return fields.Count > 1 && r >= 0 && isDown == c < layout.LabelColumns && layout.At(r, c) is { Role: PivotRole.RowLabel or PivotRole.ColumnLabel, Word: PivotWord.None or PivotWord.Blank, Field: >= 0 } cell && cell.Field != fields[^1];
    }

    /// <summary>Makes columns wide enough for what stands in them; they are never made narrower.</summary>
    private void FitColumns(Sheet sheet, PivotDraft draft, Area body, bool isNew)
    {
        var full = FullOf(draft, body);
        var pages = PagesOf(draft, body);
        for (var c = full.Col1; c <= Math.Min(full.Col2, full.Col1 + 200); c++)
        {
            double longest = 0;
            for (var r = full.Row1; r <= Math.Min(full.Row2, full.Row1 + 2000); r++)
            {
                var cell = sheet.Cells.Get(r, c);
                if (cell is null || cell.Constant.IsEmpty || !body.Contains(r, c) && pages?.Contains(r, c) != true)
                {
                    continue;
                }
                var text = NumberFormat.For(Book.Styles[cell.Style].Format).Format(cell.Constant, Book.Culture, Book.Date1904).Text;
                // Headings and totals are bold.
                longest = Math.Max(longest, text.Length * 1.12 + (IsFoldable(draft, body, r, c) ? 3.5 : 0));
            }
            var width = Math.Min(longest + 2.5, 45);
            var now = sheet.ColumnAt(c)?.Width ?? sheet.DefaultColWidth;
            if (width > now && sheet.ColumnAt(c)?.Hidden != true)
            {
                Book.PutColumns(sheet, c, c, x => x with { Width = Math.Round(isNew ? Math.Max(width, 12) : width, 2), CustomWidth = true });
            }
        }
    }

    // ---- Charts made from a pivot table ----

    /// <summary>A pivot table has got other columns, and a chart made from it still shows the cells where they were. Whoever has asked sets it back.</summary>
    public bool LeftCharts { get; set; }

    /// <summary>
    /// A chart names the cells it shows. When rows are added to or taken from the table, those of its items change with
    /// it. A chart that Excel ties to the table must fit it exactly, or the table is left alone.
    /// </summary>
    private List<(string Part, XElement Xml)> ChartsAfter(PivotDraft draft, Area body)
    {
        var changed = new List<(string, XElement)>();
        var (old, table) = (draft.Before!, draft.Before!.Table);
        var package = Book.Package!;
        if (table.Body == body)
        {
            return changed;
        }
        // With other columns than before a chart would have to have other series: that is said, not done.
        LeftCharts |= body.Cols != table.Body.Cols && package.PartNames.Any(p => package.TypeOf(p)?.Contains("drawingml.chart+xml", StringComparison.Ordinal) == true && package.Xml(p)!.Descendants().Where(e => e.Name.LocalName == "f" && !e.HasElements)
            .Any(f => TryTree(f.Value) is AreaNode { Sheet: { } on } node && string.Equals(on.Name, table.Sheet.Name, StringComparison.OrdinalIgnoreCase) && node.At(0, 0) is { } at && table.Body.Overlaps(at)));
        (int First, int Last) Items(PivotLayout l, Area at) => (at.Row1 + l.HeadingRows, at.Row1 + l.HeadingRows + l.Rows.Count(x => x.Kind != PivotLineKind.Grand) - 1);
        var (before, now) = (Items(old.Layout, table.Body), Items(draft.Layout, body));
        var steady = body.Cols == table.Body.Cols && body.Row1 == table.Body.Row1 && draft.Layout.HeadingRows == old.Layout.HeadingRows;
        foreach (var part in package.PartNames.Where(p => package.TypeOf(p)?.Contains("drawingml.chart+xml", StringComparison.Ordinal) == true).ToList())
        {
            if (package.Xml(part) is not { } xml)
            {
                continue;
            }
            var tied = xml.Descendants().FirstOrDefault(e => e.Name.LocalName == "pivotSource")?.Elements().FirstOrDefault(e => e.Name.LocalName == "name")?.Value is { } name
                && name.EndsWith("!" + table.Name, StringComparison.OrdinalIgnoreCase) && name.Contains(table.Sheet.Name, StringComparison.OrdinalIgnoreCase);
            var moved = false;
            foreach (var f in xml.Descendants().Where(e => e.Name.LocalName == "f" && !e.HasElements).ToList())
            {
                if (TryTree(f.Value) is not AreaNode { Sheet: { } where } node || !string.Equals(where.Name, table.Sheet.Name, StringComparison.OrdinalIgnoreCase) || node.At(0, 0) is not { } area || !table.Body.Overlaps(area))
                {
                    continue;
                }
                if (steady && area.Row2 < before.First)
                {
                    continue;
                }
                if (steady && now.Last < now.First && !tied)
                {
                    // Nothing is left in it just now: the chart waits where it is.
                    continue;
                }
                if (steady && area.Row1 == before.First && area.Row2 == before.Last && table.Body.Contains(area))
                {
                    f.Value = Printer.SheetPrefix(new SheetSpec(table.Sheet.Name)) + A1.AbsRange(new Area(now.First, area.Col1, now.Last, area.Col2));
                    moved = true;
                }
                else if (tied)
                {
                    throw new EditRefusedException("pivot.cannot.chart");
                }
            }
            if (moved)
            {
                changed.Add((part, xml));
            }
        }
        return changed;
    }

    private static Node? TryTree(string formula)
    {
        try
        {
            return Parser.Parse(formula, FormulaSyntax.InFile, 0, 0);
        }
        catch (FormulaException)
        {
            return null;
        }
    }

    // ---- Taking it away ----

    /// <summary>Takes the definition out of the file, and the copy of the data when no other table shows it. The cells stay.</summary>
    /// <param name="keepColours">Whether the cells go on being coloured by what is in them.</param>
    private void ForgetPivot(PivotTable table, bool keepColours = false)
    {
        if (table.Element("conditionalFormats") is { } colours)
        {
            var edit = new RuleEdit(Book, table.Sheet);
            edit.ForgetPivot(colours.Elements().Select(e => PivotSetup.Number(e, "priority") ?? -1), keepColours);
            edit.Save();
        }
        var package = Book.Package!.Clone();
        var home = table.Sheet.Part!;
        var alone = Sharing(table).Count <= 1;
        var main = package.MainPart!;
        if (alone && table.CachePart is { } cache && package.Rels(main).FirstOrDefault(r => string.Equals(r.Target, cache, StringComparison.OrdinalIgnoreCase)) is { } rel
            && !IsSliced(package, cache))
        {
            var book = new XElement(Book.Xml ?? package.Xml(main)!);
            var list = book.Element(book.Name.Namespace + "pivotCaches");
            list?.Elements().Where(e => (string?)e.Attribute(Sheet.RelNs + "id") == rel.Id).Remove();
            if (list?.HasElements == false)
            {
                list.Remove();
            }
            Book.SetBookXml(book);
            package.RemoveRel(main, rel.Id);
        }
        if (package.Rels(home).FirstOrDefault(r => string.Equals(r.Target, table.Part, StringComparison.OrdinalIgnoreCase)) is { } own)
        {
            Unlink(package, home, own.Id);
        }
        if (alone && table.CachePart is { } gone && !package.Reachable().Contains(gone) && package.Has(gone))
        {
            foreach (var r in package.Rels(gone).Where(r => !r.External).ToList())
            {
                package.Remove(r.Target);
            }
            package.Remove(gone);
        }
        Book.SetPackage(package);
    }

    /// <summary>The copy of a sheet gets pivot tables of its own; they show the same copy of the data.</summary>
    private void CopyPivots(Sheet from, Sheet to)
    {
        if (from.Pivots.IsEmpty)
        {
            return;
        }
        // The slicers stay behind. What one of them leaves out of a table without its column being shown could not be seen on the copy, so there nothing is left out.
        var sliced = from.Pivots.All.Where(t => t.IsUnderstood).SelectMany(t => Book.Slicers.Of(t).Where(c => FieldOf(Understand(t), c.Field) is not null).Select(c => (c.Part, t.Name))).ToList();
        var tables = from.Pivots.All;
        var home = HomePart(to);
        var package = Book.Package!.Clone();
        foreach (var t in tables)
        {
            var xml = new XElement(t.Xml);
            xml.DescendantsAndSelf().Attributes().Where(a => a.Name.LocalName == "uid" && a.Name.NamespaceName.Length > 0).Remove();
            var part = package.FreeName("xl/pivotTables/pivotTable{0}.xml");
            package.Set(part, xml, PivotWriter.TableType);
            foreach (var r in package.Rels(t.Part))
            {
                package.AddRel(part, r.Type, r.Target, r.External);
            }
            package.AddRel(home, Office + "pivotTable", part);
        }
        Book.SetPackage(package);
        foreach (var of in sliced.GroupBy(s => s.Part, StringComparer.OrdinalIgnoreCase))
        {
            // For a moment they belong to the slicer: only so can they be understood.
            void Change(Action<XElement> how)
            {
                var now = Book.Package!.Clone();
                var xml = now.Xml(of.Key)!;
                how(xml);
                now.Set(of.Key, xml);
                Book.SetPackage(now);
            }
            Change(xml =>
            {
                var list = xml.Descendants().First(e => e.Name.LocalName == "pivotTables");
                list.Add(of.Select(s => new XElement(list.Name.Namespace + "pivotTable", new XAttribute("tabId", to.SheetId), new XAttribute("name", s.Name))));
            });
            if (Book.Slicers.Caches.FirstOrDefault(c => c.Part == of.Key) is { } cache && Freed(cache, cache.Pivots.Where(p => p.Sheet == to)) is { Count: > 0 } freed)
            {
                Rewrite("undo.copySheet", freed[0].Before!.Table, freed, _ => (freed[0].Before!.Table.CachePart!, null));
            }
            Change(xml =>
            {
                foreach (var t in to.Pivots.All.Where(t => of.Any(s => s.Name == t.Name)))
                {
                    Disconnect(xml, t);
                }
            });
        }
    }

    private void CheckPivotGoes(PivotTable table)
    {
        if (IsGuarded(table.Sheet) && !table.Sheet.Lock.May.HasFlag(Permissions.Pivots) && HasLocked(table.Sheet, table.Full))
        {
            throw Shut(table.Sheet);
        }
    }

    /// <summary>Deletes a pivot table with its cells; the list it was made from is not touched.</summary>
    public void DeletePivot(PivotTable table)
    {
        using var note = Note(table.Sheet, table.Full, () => new DeletePivotStep());
        CheckPivotGoes(table);
        Do("undo.pivotDelete", table.Sheet, table.Full, () =>
        {
            ForgetPivot(table);
            foreach (var (row, col, _) in table.Sheet.Cells.In(table.Full).Where(x => table.Has(x.Row, x.Col)).ToList())
            {
                Book.Put(table.Sheet, row, col, null);
            }
        });
    }

    /// <summary>Makes ordinary cells of a pivot table; they look as before.</summary>
    public void MakePivotPlain(PivotTable table)
    {
        using var note = Note(table.Sheet, table.Full, () => new PlainPivotStep());
        CheckPivotGoes(table);
        var sheet = table.Sheet;
        Do("undo.pivotPlain", sheet, table.Full, () =>
        {
            if (table.Full.Count <= MostTableCells)
            {
                BakeLook(sheet, table.Full);
            }
            ForgetPivot(table, true);
        });
    }

    /// <summary>The cells of pivot tables cannot be changed by hand: at the next refresh the change would be lost, and until then it would be a lie.</summary>
    private void CheckPivots(Sheet sheet, Area area)
    {
        if (sheet.Pivots.All.FirstOrDefault(p => p.Overlaps(area)) is { } pivot)
        {
            throw new EditRefusedException("refused.pivotCells", A1.Range(pivot.Full));
        }
    }
}
