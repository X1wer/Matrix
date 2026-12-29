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
/// Pivot tables made and arranged by a plan. A plan says everything about a table this program can work out, so that whatever is changed, the
/// rest stays: what the user has put together by hand or calculates goes along, whether the table shows it or not.
/// </summary>
public sealed partial class Editor
{
    /// <summary>What a copy of the data has in it: the columns of the list, and beside them what is put together or calculated.</summary>
    private sealed record PivotStock(PivotSource Source, PivotData Data, List<PivotCacheField> Cache)
    {
        /// <summary>Where each part of the plan stands.</summary>
        public Dictionary<PivotBy, int> Numbers { get; } = [];

        /// <summary>Where the fields of the old copy are now; one that does not mean the same any more is not among them.</summary>
        public Dictionary<int, int> Fields { get; } = [];

        /// <summary>Where the columns of the old copy are now. What is added up of a column is the same, whether its days are put together by month or not.</summary>
        public Dictionary<int, int> Columns { get; } = [];
    }

    /// <summary>Something else about a table than its arrangement is changed with it: its groups, or what it calculates.</summary>
    /// <param name="Edit">The table as if it had been like that before; its fields keep their numbers, new ones come last.</param>
    private sealed record PivotChange(Func<PivotCase, PivotCase> Edit)
    {
        /// <summary>The numbers of fields that go.</summary>
        public IReadOnlySet<int> Gone { get; init; } = new HashSet<int>();

        /// <summary>Where the items of a field whose groups are others now went, by its number; for each table by itself.</summary>
        public Dictionary<(string Part, int Field), int[]> Places { get; } = [];
    }

    private sealed record PivotArranged(PivotDraft Draft, PivotData Data, List<PivotCacheField> Fields, PivotSource Source, IReadOnlyList<string> Unfiltered, IReadOnlyDictionary<int, int> Columns);

    // ---- The copy of the data ----

    /// <summary>From the smallest to the largest: that is how they follow each other.</summary>
    private static int SizeOf(PivotUnit? unit) => unit switch { null => 0, PivotUnit.Seconds => 1, PivotUnit.Minutes => 2, PivotUnit.Hours => 3, PivotUnit.Days => 4, PivotUnit.Months => 5, PivotUnit.Quarters => 6, PivotUnit.Years => 7, _ => 8 };

    private static bool IsOf(PivotField f, PivotBy by) => f.Group is not { } g ? by is { Unit: null, Hand: null } : g.ByHand ? string.Equals(by.Hand, f.Source, StringComparison.OrdinalIgnoreCase) : by.Hand is null && g.Unit == by.Unit && (by.Step == 0 ? g.Step == 1 : g.Step == by.Step);

    private static List<XElement> CacheFieldsOf(PivotCase known) => [.. PivotData.Child(known.Table.Cache, "cacheFields")!.Elements()];

    /// <summary>The items of a column that are worked out from others, by their numbers.</summary>
    private static HashSet<int> CalculatedIn(XElement? field) => [.. (PivotData.Child(field, "sharedItems")?.Elements() ?? []).Select((x, i) => (x, i)).Where(p => Sheet.Flag(p.x, "f", false)).Select(p => p.i)];

    /// <summary>
    /// Decides which fields the copy of the data has for a plan, and reads the list. Beside the columns of the list stay: what the user has put together by hand or calculates, what slicers and
    /// timelines go by, and what other tables that show the same copy need.
    /// </summary>
    private PivotStock Stock(PivotSource source, IReadOnlyList<PivotBy> parts, PivotCase? before, IReadOnlyList<PivotCase> others, IReadOnlySet<int> gone)
    {
        var names = source.Names;
        var old = (before?.Setup.Fields ?? []).Where(f => !gone.Contains(f.Number)).ToList();
        var had = before is null ? [] : CacheFieldsOf(before);
        int Home(PivotField f) => f.Column < 0 ? -1 : IndexOf(names, before!.Data.Columns[f.Column].Name);
        IEnumerable<PivotCase> all = before is null ? [] : others.Prepend(before);
        bool IsByHand(PivotField f) => f.Group?.ByHand == true;
        var needed = all.SelectMany(SlicedFields).Select(f => f.Number).Concat(others.SelectMany(c => c.Setup.Fields.Where(f => IsUsed(c.Setup, f)).Select(f => f.Number))).Concat(old.Where(IsByHand).Select(f => f.Number)).ToHashSet();
        var calculated = old.Where(f => !f.IsBeside && f.Number < had.Count).Select(f => (Field: f, Items: CalculatedIn(had[f.Number]))).Where(p => p.Items.Count > 0).ToDictionary(p => p.Field.Number, p => p.Items);
        var formulas = others.SelectMany(c => UsedColumns(c.Setup)).ToHashSet();
        foreach (var f in old.Where(f => f.Column >= 0 && Home(f) < 0))
        {
            if (needed.Contains(f.Number) || calculated.ContainsKey(f.Number) || !f.IsBeside && formulas.Contains(f.Column))
            {
                throw new EditRefusedException("pivot.cannot.columnGone", f.Source);
            }
        }

        foreach (var (f, name) in old.Where(f => f.Formula is not null).SelectMany(f => f.Formula!.Names.Select(n => (f, n.Field))))
        {
            if (IndexOf(names, name) < 0 && !old.Exists(o => o.Formula is not null && string.Equals(o.Source, name, StringComparison.OrdinalIgnoreCase)))
            {
                // Nobody could tell any more what it stood for.
                throw new EditRefusedException("pivot.cannot.fieldColumnGone", f.Source, name);
            }
        }

        // The entries themselves have to be there for what is put together of them by hand; Excel puts nothing together where an item is calculated.
        var plain = new bool[names.Count];
        foreach (var f in old.Where(f => Home(f) >= 0 && (needed.Contains(f.Number) && f.Group is null || IsByHand(f) || calculated.ContainsKey(f.Number))))
        {
            plain[Home(f)] = true;
        }
        // Calculated fields work with the numbers themselves: of a column that is put together by range or month in its own place Excel would take 0 for them. A table that has come like that stays so.
        foreach (var f in old.Where(f => f.Formula is not null))
        {
            foreach (var c in f.Formula!.Names.Select(n => IndexOf(names, n.Field)).Where(c => c >= 0))
            {
                plain[c] |= before!.Setup.Fields.All(o => o.Number >= had.Count || o.IsBeside || o.Group is null || Home(o) != c) || f.Number >= had.Count || had[f.Number] is var x && TableInfo.Unescape((string?)x.Attribute("formula") ?? "") != f.Formula.Text;
            }
        }
        // One that is not shown any more keeps the names the user has given to its items, as in Excel, unless its days or numbers are put together now.
        foreach (var f in old.Where(f => f is { Group: null, IsBeside: false } && Home(f) >= 0 && f.Entries.Any(e => e.Caption is not null) && !parts.Any(p => p.Unit is not null && p.Column == Home(f))))
        {
            plain[Home(f)] = true;
        }
        foreach (var by in parts)
        {
            plain[by.Column] |= by.Unit is null;
            if (by.Unit is not null && old.Find(f => IsByHand(f) && Home(f) == by.Column) is not null)
            {
                throw new EditRefusedException("pivot.handAndUnit", names[by.Column]);
            }
            if ((by.Unit ?? (by.Hand is null ? null : PivotUnit.Ranges)) is not null && calculated.Count > 0 && !old.Exists(f => f.Number < had.Count && Home(f) == by.Column && IsOf(f, by)))
            {
                // Excel refreshes no table with calculated items in which anything is put together, by whichever column.
                throw new EditRefusedException("pivot.itemsAndGroups", before!.Setup.Fields[calculated.Keys.First()].Source);
            }
        }

        // Which field stands for which part. A column has groups of its own only where nobody needs its entries: then the smallest ones, as Excel does.
        var known = new Dictionary<PivotBy, PivotField>();
        foreach (var by in parts)
        {
            var fits = old.Where(f => Home(f) == by.Column && IsOf(f, by)).ToList();
            if ((fits.Find(f => needed.Contains(f.Number)) ?? fits.FirstOrDefault()) is { } f)
            {
                known[by] = f;
            }
            else if (by.Hand is { } hand)
            {
                throw new EditRefusedException("pivot.noHand", hand);
            }
        }
        var stays = needed.Concat(known.Values.Select(f => f.Number)).ToHashSet();
        if (old.Find(f => IsByHand(f) && old.Exists(o => stays.Contains(o.Number) && o.Group is { ByHand: false } && Home(o) == Home(f))) is { } both)
        {
            // Another table on the same data has the months of these days.
            throw new EditRefusedException("pivot.unitsElsewhere", names[Home(both)]);
        }
        var own = new PivotBy?[names.Count];
        var ownOld = new PivotField?[names.Count];
        for (var c = 0; c < names.Count; c++)
        {
            if (plain[c])
            {
                continue;
            }
            ownOld[c] = old.Find(f => !f.IsBeside && f.Group is not null && Home(f) == c && stays.Contains(f.Number));
            if (ownOld[c] is { } years && parts.Any(p => p.Column == c && p.Unit is not null && SizeOf(p.Unit) < SizeOf(years.Group!.Unit)))
            {
                // Months that come beside years take their place in the column: Excel takes a file for damaged where the larger ones stand there.
                ownOld[c] = null;
            }
            own[c] = ownOld[c] is null ? parts.Where(p => p.Column == c && p.Unit is not null && !known.ContainsKey(p)).OrderBy(p => SizeOf(p.Unit)).FirstOrDefault() : null;
            if (own[c] is { } largest && old.Exists(f => f.IsBeside && f.Group is { ByHand: false } g && Home(f) == c && stays.Contains(f.Number) && SizeOf(g.Unit) < SizeOf(largest.Unit)))
            {
                // Smaller ones stand beside the column already, so these come beside it as well.
                own[c] = null;
            }
            if (own[c] is null && ownOld[c] is null && old.Exists(f => !f.IsBeside && f.Group is not null && Home(f) == c && stays.Contains(f.Number)))
            {
                // Those that are beside already stay there.
                ownOld[c] = old.Find(f => !f.IsBeside && f.Group is not null && Home(f) == c);
            }
        }

        var wayOf = parts.Where(p => p.Unit is not null).Select(p => (p.Column, Days: p.Unit != PivotUnit.Ranges)).Concat(old.Where(f => stays.Contains(f.Number) && f.Group is { ByHand: false }).Select(f => (Home(f), f.Group!.OfDays)));
        source = CheckGroups(source, wayOf);
        PivotField? Column(int c) => old.Find(f => !f.IsBeside && Home(f) == c);
        // Items keep their numbers where anything names them by these.
        bool Kept(int c) => (plain[c] || own[c] is null && ownOld[c] is null) && Column(c) is { } f && (all.Any(k => k.Setup.Fields[f.Number] is { Group: null, Entries.Count: > 0 }) || calculated.ContainsKey(f.Number) || old.Exists(h => IsByHand(h) && Home(h) == c));
        var data = PivotData.From(source.Sheet, source.Area, names, c => Kept(c) ? before!.Data.Columns[Column(c)!.Column].Items : null);

        var stock = new PivotStock(source, data, []);
        var cache = stock.Cache;
        for (var c = 0; c < names.Count; c++)
        {
            var f = Column(c);
            var isSame = f is not null && (ownOld[c] is not null || f.Group is null && own[c] is null);
            var items = f is null ? [] : calculated.GetValueOrDefault(f.Number) ?? [];
            if (items.Count > 0 && data.Columns[c].Used() is var there && items.Any(i => there[i]))
            {
                // By now the list has an entry of the same name as the calculated one.
                throw new EditRefusedException("pivot.cannot.items");
            }
            cache.Add(new PivotCacheField(names[c], c)
            {
                Listed = parts.Any(p => p.Column == c) || Kept(c) || old.Exists(o => stays.Contains(o.Number) && Home(o) == c), NumberFormat = SourceFormat(source, c) is { } format ? Book.Styles.FormatNumber(format) : 0, Calculated = items,
                Group = ownOld[c] is { } o ? GroupOf(data, c, c, o.Group!.Unit!.Value, o.Group.Step, o.Group) : own[c] is { } by ? GroupOf(data, c, c, by.Unit!.Value, by.Step, null) : null, Xml = isSame && f!.Number < had.Count ? had[f.Number] : null,
            });
            if (isSame)
            {
                stock.Fields[f!.Number] = c;
            }
            if (f is not null)
            {
                stock.Columns[f.Number] = c;
            }
            if (own[c] is { } part)
            {
                stock.Numbers[part] = c;
            }
        }
        // A name that some field goes by in the table is taken as well.
        var taken = names.Concat(old.Where(f => f.Name != f.Source).Select(f => f.Name)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var f in old.Where(f => f.Formula is not null || stays.Contains(f.Number) && f.Group is not null && !stock.Fields.ContainsKey(f.Number)))
        {
            stock.Fields[f.Number] = cache.Count;
            if (f.Formula is not null)
            {
                cache.Add(new PivotCacheField(taken.Add(f.Source) ? f.Source : throw new EditRefusedException("pivot.cannot.items"), -1, false) { Formula = f.Formula.Text, Xml = f.Number < had.Count ? had[f.Number] : null });
                continue;
            }
            var (home, group) = (Home(f), f.Group!);
            // One that stood in the column itself is called after the column: here it needs a name of its own.
            var name = f.IsBeside ? f.Source : UnitName(group.Unit!.Value, group.Step);
            cache.Add(new PivotCacheField(FreeAmong(taken, name), home, false) { Group = group.ByHand ? group.With(home, data.Columns[home]) : GroupOf(data, home, home, group.Unit!.Value, group.Step, group), Xml = f.IsBeside && f.Number < had.Count ? had[f.Number] : null });
        }
        foreach (var by in parts)
        {
            if (known.TryGetValue(by, out var f))
            {
                stock.Numbers[by] = stock.Fields[f.Number];
            }
            else if (!stock.Numbers.ContainsKey(by))
            {
                stock.Numbers[by] = by.Unit is null ? by.Column : cache.Count;
                if (by.Unit is { } unit)
                {
                    cache.Add(new PivotCacheField(FreeAmong(taken, UnitName(unit, by.Step)), by.Column, false) { Group = GroupOf(data, by.Column, by.Column, unit, by.Step, null) });
                }
            }
        }
        // A column names the largest groups made of it. Groups made by hand go from level to level, the larger ones made of the smaller.
        for (var c = 0; c < names.Count; c++)
        {
            var beside = Enumerable.Range(names.Count, cache.Count - names.Count).Where(i => cache[i] is { Group: not null } x && x.Column == c).ToList();
            var levels = beside.Where(i => cache[i].Group!.ByHand).OrderByDescending(i => cache[i].Group!.Parts!.Distinct().Count()).ToList();
            var last = levels.Count > 0 ? levels[0] : beside.OrderByDescending(i => SizeOf(cache[i].Group!.Unit)).FirstOrDefault(-1);
            cache[c] = cache[c] with { Parent = last < 0 ? null : last };
            for (var i = 0; i < levels.Count; i++)
            {
                cache[levels[i]] = cache[levels[i]] with { Parent = i + 1 < levels.Count ? levels[i + 1] : null };
            }
        }
        return stock;
    }

    // ---- Working out ----

    /// <summary>Works out a plan. Items a table had before keep their places and names.</summary>
    /// <param name="others">Tables that go on sharing the copy of the data with it.</param>
    private PivotArranged Draft(PivotSource from, PivotPlan plan, PivotCase? before, IReadOnlyList<PivotCase>? others = null, IReadOnlySet<int>? gone = null)
    {
        var bys = plan.Rows.Concat(plan.Columns).Concat(plan.Filters).ToList();
        if (plan.Rows.Count == 0 && before?.Setup.Rows.Count is not 0 && plan.Look is not { MayLackRows: true } || plan.Values.Count == 0)
        {
            throw new EditRefusedException(plan.Values.Count > 0 ? "pivot.noRows" : "pivot.noValues");
        }
        if (bys.Any(b => !b.IsSound) || plan.Top is { Count: < 1 })
        {
            throw new EditRefusedException("pivot.cannot.groups");
        }
        var parts = bys.SelectMany(b => b.Parts).ToList();
        // Months with and without their years are the same field.
        if (parts.GroupBy(b => b with { Alone = false }).FirstOrDefault(g => g.Count() > 1) is { } twice)
        {
            throw new EditRefusedException("pivot.twice", from.Names[twice.Key.Column]);
        }
        var stock = Stock(from, parts, before, others ?? [], gone ?? new HashSet<int>());
        var (source, data, cache) = (stock.Source, stock.Data, stock.Cache);
        var sources = stock.Fields.ToDictionary(p => p.Value, p => p.Key);
        PivotField? Was(int number) => sources.TryGetValue(number, out var o) ? before!.Setup.Fields[o] : null;
        PivotField? Listed(int number) => Was(number) is { Entries.Count: > 0 } f ? f : null;

        var order = PivotEntries.UsualOrder(Book);
        var form = before is { Setup.Rows: [var top, ..] } ? before.Setup.Fields[top] : null;
        bool compact = form?.Compact ?? before?.Setup.Compact ?? false, outline = form?.Outline ?? before?.Setup.Compact ?? false;
        var fields = cache.Select((c, i) => Was(i) is { } was
            ? was with { Number = i, Source = c.Name, Name = was.Name == was.Source ? c.Name : was.Name, Column = c.Column, Group = c.Group, IsBeside = !c.Own, Entries = [], Sort = null, Compact = IsUsed(before!.Setup, was) ? was.Compact : compact, Outline = IsUsed(before.Setup, was) ? was.Outline : outline }
            : new PivotField { Number = i, Source = c.Name, Name = c.Name, Column = c.Column, Group = c.Group, IsBeside = !c.Own, Compact = compact, Outline = outline, SubtotalTop = form?.SubtotalTop ?? true }).ToList();
        var draft = new PivotDraft(null!, null!, before) { Fields = before is null ? null : stock.Fields };
        var words = before?.Words ?? new PivotWords(Hungarian);
        words = plan.Look is { SaysAsExcel: true } ? words.AsExcel() : words;
        var formats = new Dictionary<int, string>();
        // Items that are new in the list, by their places.
        var fresh = new Dictionary<int, HashSet<int>>();
        // Names the table uses may be neither those of the columns nor come twice.
        var taken = source.Names.Concat(cache.Select(c => c.Name)).Concat(fields.Select(f => f.Name)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < fields.Count; i++)
        {
            // By now the list may have a column of that name.
            if (fields[i].Name != fields[i].Source && cache.Exists(c => string.Equals(c.Name, fields[i].Name, StringComparison.OrdinalIgnoreCase)))
            {
                fields[i] = fields[i] with { Name = FreeAmong(taken, fields[i].Name) };
            }
        }
        foreach (var by in parts)
        {
            var number = stock.Numbers[by];
            var old = Listed(number);
            var f = fields[number];
            f = f with
            {
                // Asked to sort ranges and weeks, Excel would sort their names as texts: 10-19 before 5-9. They stand in their order already.
                Order = plan.Look is { } asked && asked.Sorts.TryGetValue(by, out var way2) ? way2.Order : old is { Sort: null } ? old.Order : by.Unit is null or PivotUnit.Months or PivotUnit.Quarters or PivotUnit.Years ? PivotOrder.Ascending : PivotOrder.Manual, HidesNew = old?.HidesNew ?? false, Entries = old?.Entries ?? [], Format = SourceFormat(source, by.Column),
                Subtotals = plan.Totals is { } totals ? totals.TryGetValue(by, out var kinds) ? [.. kinds.Distinct().Order().Select(k => (PivotFunction?)k)] : PivotField.UsualSubtotal : old?.Subtotals ?? PivotField.UsualSubtotal,
                SubtotalCaption = old?.SubtotalCaption, BlankLine = old?.BlankLine ?? false, Repeats = old?.Repeats ?? false, ShowsAll = old?.ShowsAll ?? false,
            };
            var (entries, moved) = Entered(f, old, data, order, cache[number]);
            if (old is not null && old.Order != f.Order && plan.Look is { } wanted && wanted.Sorts.TryGetValue(by, out var turned) && turned is { Value: null, Order: not PivotOrder.Manual })
            {
                (entries, moved) = Turned(f, entries, moved, data, order);
            }
            f = f with { Entries = old is null && f.Group is { ByHand: false } g ? [.. entries.Select(e => e with { Caption = g.NameFor(e.Item) })] : entries };
            if (old is not null)
            {
                draft.Moved[sources[number]] = moved;
                fresh[number] = [.. Enumerable.Range(0, entries.Count).Except(moved)];
            }
            if (by.Unit is not (null or PivotUnit.Ranges) && by.Unit is { } unit && cache[number].Own && f.Name == f.Source)
            {
                f = f with { Name = FreeAmong(taken, UnitName(unit, by.Step)) };
            }
            if (plan.LargestFirst && !plan.KeepsOrder && by.Unit is null && plan.Rows.Contains(by))
            {
                f = f with { Order = PivotOrder.Descending, Sort = new PivotSort(0, []) };
            }
            fields[number] = f;
            formats[number] = f.Group is { ByHand: false } ? "General" : old is not null ? before!.FormatOf(sources[number]) : f.Group is not null ? "General" : f.Format ?? "General";
        }
        PivotRunsOn(plan, stock, fields, n => Was(n) is { } f && IsPlaced(before!.Setup, f.Number));

        // What the table does not show, but a slicer goes by or has names of its own, goes on listing its items.
        var sliced = before is null ? [] : SlicedFields(before).Select(f => f.Number).ToHashSet();
        var placed = stock.Numbers.Values.ToHashSet();
        foreach (var (was, number) in stock.Fields.Where(p => !placed.Contains(p.Value)))
        {
            var old = before!.Setup.Fields[was];
            if (fields[number].Formula is not null || !sliced.Contains(was) && (old.Entries.Count == 0 || !old.Entries.Any(e => e.Caption is not null || e.Calculated) && old.Group?.ByHand != true && !fields.Exists(f => f.Group is { ByHand: true } g && g.Base == number)))
            {
                continue;
            }
            var (entries, moved) = Entered(fields[number] with { Entries = old.Entries }, old.Entries.Count > 0 ? old : null, data, order, cache[number]);
            fields[number] = fields[number] with { Entries = sliced.Contains(was) ? NotAllGone(before, old, entries) : [.. entries.Select(e => e with { Hidden = false })], HidesNew = old.HidesNew, Format = SourceFormat(source, fields[number].Column) };
            draft.Moved[was] = moved;
            formats[number] = old.Group is not { ByHand: false } ? before.FormatOf(was) : "General";
        }

        // What is left out; and rows with nothing in them at all are no group of their own.
        var pages = new List<PivotPage>();
        foreach (var by in parts)
        {
            var number = stock.Numbers[by];
            var f = fields[number];
            string Name(PivotEntry e) => e.Caption ?? (f.Group is { } g ? NameIn(g.Items[e.Item]) : NameIn(data.Columns[f.Column].Items[e.Item]));
            string NameIn(PivotItem i) => PivotLayout.NameOf(i, formats[number], f.Group?.ByHand == true, false, Book.Culture, Book.Date1904, words[PivotWord.Blank]);
            var had = Listed(number);
            var known = had is not null ? had.Entries.Select(e => e.Item).ToHashSet() : [];
            var hidden = plan.Hidden.GetValueOrDefault(by);
            // What a slicer leaves out of a column that comes into the table only now stays left out: the plan does not speak of it.
            var stayed = hidden is null && had is not null && !IsPlaced(before!.Setup, had.Number);
            // An item that is new in the list stays out of sight where only chosen ones are shown, or a single one above the table, just as when the table is refreshed.
            // The first and the last range are called by where the numbers begin and end: another name by now, but the same one.
            var called = hidden is { Count: > 0 } && had is { Group.ByHand: false } ? draft.Moved[had.Number].Select((now, was) => (now, was)).Where(p => p.now >= 0 && hidden.Contains(before!.Layout.NameOf(had, p.was))).Select(p => p.now).ToHashSet() : [];
            // Rows with nothing in them were left out by the program; with data in them they come back.
            var wereEmpty = had is { Group: null, HidesNew: false } && WereEmptyRows(before!, had);
            var chosen = had is null ? null : before!.Setup.Pages.FirstOrDefault(p => p.Field == had.Number)?.Entry;
            var isChosen = hidden is { Count: > 0 } && chosen is not null;
            // Two times of a day may look the same, and only one of them be left out.
            bool WasHidden(int place) => chosen is { } one ? place != one : had!.Entries[place].Hidden;
            var twins = had is null || hidden is not { Count: > 0 } ? [] : Enumerable.Range(0, had.Entries.Count).Where(p => !had.Entries[p].Missing).GroupBy(p => before!.Layout.NameOf(had, p)).Where(g => hidden.Contains(g.Key) && g.Any(WasHidden) && !g.All(WasHidden)).SelectMany(g => g).Where(p => !WasHidden(p)).Select(p => draft.Moved[had.Number][p]).ToHashSet();
            f = f with
            {
                Entries = [.. f.Entries.Select((e, i) => e with
                {
                    Hidden = wereEmpty && !e.Missing && !e.Calculated && data.Columns[f.Column].Items[e.Item].Value.IsEmpty && known.Contains(e.Item) && had!.Entries.Any(o => o.Item == e.Item && o.Hidden) ? OnlyEmptyRows(data, f.Column, e.Item) : hidden?.Contains(Name(e)) == true && !twins.Contains(i) || called.Contains(i) || stayed && e.Hidden || hidden is { Count: > 0 } && !e.Missing && fresh.GetValueOrDefault(number)?.Contains(i) == true && (e.Hidden || isChosen)
                        || f.Group is null && !e.Calculated && !known.Contains(e.Item) && data.Columns[f.Column].Items[e.Item].Value.IsEmpty && OnlyEmptyRows(data, f.Column, e.Item),
                })],
            };
            if (plan.Filters.Any(x => x.Parts.Contains(by)))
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
        List<int> rows = [.. plan.Rows.SelectMany(b => b.Parts).Select(b => stock.Numbers[b])], columns = [.. plan.Columns.SelectMany(b => b.Parts).Select(b => stock.Numbers[b])];

        // What is worked out. A value the table had keeps its name, its format, and what it is held against.
        var usual = rows.Count > 0 ? rows[^1] : columns.Count > 0 ? columns[^1] : 0;
        var valueOf = new Dictionary<PivotValue, int>();
        var values = new List<PivotValue>();
        foreach (var a in plan.Values)
        {
            var field = a.Own is not { } called ? a.Column : fields.Find(f => f.Formula is not null && string.Equals(f.Source, called, StringComparison.OrdinalIgnoreCase))?.Number ?? throw new EditRefusedException("pivot.noField", called);
            bool Fits(PivotValue v) => !valueOf.ContainsKey(v) && v.Function == a.Function && v.Show == a.Show && (stock.Columns.TryGetValue(v.Field, out var now) ? now : stock.Fields.GetValueOrDefault(v.Field, -1)) == field;
            var same = before?.Setup.Values.FirstOrDefault(v => Fits(v) && BaseOf(before, v, source.Names) == a.Base) ?? before?.Setup.Values.FirstOrDefault(Fits);
            var value = same is not null ? same with { Name = FreeAmong(taken, same.Name) }
                : a.Own is not null ? new PivotValue(field, FreeAmong(taken, OwnValueName(a.Own) + ShowName(a.Show)), a.Function, OwnFormat(source, a, fields)) { Show = a.Show }
                : new PivotValue(field, FreeAmong(taken, FunctionName(a.Function, source.Names[field]) + ShowName(a.Show)), a.Function, ResultFormat(source, data, a)) { Show = a.Show };
            var (along, at) = (usual, PivotValue.Previous);
            if (a.Base is { } b)
            {
                along = stock.Numbers.TryGetValue(b.Along, out var known) ? known : b.Along is { Unit: null, Hand: null } ? b.Along.Column : usual;
                at = b.Next ? PivotValue.Next : b.Item is not { } item ? PivotValue.Previous : Enumerable.Range(0, fields[along].Entries.Count).FirstOrDefault(i => string.Equals(NameOfEntry(fields[along], i), item, StringComparison.CurrentCultureIgnoreCase), -1) is >= 0 and var place ? place : throw new EditRefusedException("pivot.baseGone", item);
            }
            // What goes from item to item goes along the last field down, if nothing else was asked for.
            value = value with { Field = field, BaseField = value.HasBase ? along : 0, BaseItem = value.HasBaseItem ? at : 0 };
            if (same is not null)
            {
                valueOf[same] = values.Count;
            }
            values.Add(value);
        }
        string NameOfEntry(PivotField f, int i) => f.Entries[i].Caption ?? ((f.Group is { } g ? g.Items[f.Entries[i].Item] : data.Columns[f.Column].Items[f.Entries[i].Item]).Value is { IsEmpty: false } v ? v.IsText ? v.Text : NumberFormat.For(formats.GetValueOrDefault(f.Number, "General")).Format(v, Book.Culture, Book.Date1904).Text : words[PivotWord.Blank]);
        int? ValueNow(int v) => before!.Setup.Values.ElementAtOrDefault(v) is { } had && valueOf.TryGetValue(had, out var now) ? now : null;
        int PlaceNow(int field, int place) => draft.Moved.GetValueOrDefault(field) is { } places && place >= 0 && place < places.Length ? places[place] : -1;

        if (plan.KeepsOrder && before is not null)
        {
            foreach (var by in parts)
            {
                if (Was(stock.Numbers[by]) is { Sort: { } sort, Order: var way } && ValueNow(sort.Value) is { } value && stock.Numbers[by] is var number && (rows.Contains(number) || columns.Contains(number)))
                {
                    var at = sort.At.Select(a => (Field: stock.Fields.GetValueOrDefault(a.Field, -1), Place: PlaceNow(a.Field, a.Place))).ToList();
                    var across = rows.Contains(number) ? columns : rows;
                    // By the results of one column, as long as that is there.
                    if (at.TrueForAll(a => a.Place >= 0 && across.Take(at.Count).Contains(a.Field)))
                    {
                        fields[number] = fields[number] with { Order = way, Sort = new PivotSort(value, at) };
                    }
                }
            }
        }
        var today = Serial.From(Book.Now());
        var filters = new List<PivotFilter>();
        var unfiltered = new List<string>();
        foreach (var f in before?.Setup.Filters ?? [])
        {
            var number = stock.Fields.GetValueOrDefault(f.Field, -1);
            if (f.IsOfDays && sliced.Contains(f.Field) && number >= 0)
            {
                filters.Add(f with { Field = number });
            }
            else if (plan.KeepsFilters)
            {
                if (number >= 0 && (rows.Contains(number) || columns.Contains(number)) && (f.Measure is not { } m || ValueNow(m) is not null))
                {
                    filters.Add((f with { Field = number, Measure = f.Measure is { } measure ? ValueNow(measure) : null }).On(today));
                }
                else
                {
                    unfiltered.Add(before!.Setup.Fields[f.Field].Name);
                }
            }
        }
        if (plan.Top is { } most && !plan.KeepsFilters && rows.Count > 0)
        {
            filters.Add(PivotFilter.Largest(rows[0], most.Count, !most.Smallest));
        }

        var isDown = plan.ValuesDown && values.Count > 1;
        var setup = new PivotSetup
        {
            Fields = fields, Rows = rows, Columns = columns, Pages = pages, Values = values, ValuesDown = isDown, ValuesAt = Math.Clamp(plan.ValuesAt ?? int.MaxValue, 0, (isDown ? rows : columns).Count), Filters = filters, CalculatedItems = ItemsNow(before, stock, rows, columns, pages, fields),
            Compact = before?.Setup.Compact ?? false, ValuesCompact = before?.Setup.ValuesCompact ?? false, ValuesOutline = before?.Setup.ValuesOutline ?? false, Headings = before?.Setup.Headings ?? true, Classic = before?.Setup.Classic ?? false,
            TotalColumn = before?.Setup.TotalColumn ?? true, TotalRow = before?.Setup.TotalRow ?? true, ValuesRow = before is { Setup: { ValuesRow: true } or { Classic: true } } && values.Count > 1 && columns.Count == 0 && !isDown,
            Missing = before?.Setup.Missing ?? CellValue.Empty, MissingIsNought = before?.Setup.MissingIsNought ?? false, ErrorText = before?.Setup.ErrorText,
        };
        if (plan.Look is { } look)
        {
            setup = Looking(setup, look, by => stock.Numbers.GetValueOrDefault(by, -1), taken);
            (fields, values) = ([.. setup.Fields], [.. setup.Values]);
        }
        if (PivotSetup.AreOddTotals(fields, values, rows, columns))
        {
            throw new EditRefusedException("pivot.totalsAndFields");
        }
        var hasItems = cache.Exists(c => c.Calculated.Count > 0);
        if (hasItems && PivotSetup.AreOddItems(setup, [new PivotCalculatedItem(0, 0, null!, [])]) && !(before is not null && setup.CalculatedItems.Count == 0 && PivotSetup.AreOddItems(before.Setup, [new PivotCalculatedItem(0, 0, null!, [])])))
        {
            throw new EditRefusedException("pivot.itemsBeside");
        }
        if (PivotSetup.Oddities(setup, hasItems).Except(before is null ? [] : PivotSetup.Oddities(before.Setup, hasItems)).FirstOrDefault() is { } odd)
        {
            throw new EditRefusedException(odd.Split('|')[0]);
        }
        CheckSize(setup, data);
        var layout = new PivotLayout(setup, data, words, f => formats.GetValueOrDefault(f, "General"), Book);
        if (sliced.Count == 0 && rows.Count > 0 && layout.Rows.All(r => r.Kind == PivotLineKind.Grand))
        {
            throw new EditRefusedException("pivot.nothingLeft");
        }
        return new PivotArranged(draft with { Setup = setup, Layout = layout }, data, cache, source, unfiltered, stock.Columns);
    }

    /// <summary>What a macro asks for besides the arrangement itself.</summary>
    private static PivotSetup Looking(PivotSetup setup, PivotLook look, Func<PivotBy, int> numberOf, HashSet<string> taken)
    {
        var values = setup.Values.ToList();
        foreach (var (i, (name, format)) in look.Values)
        {
            if (i < 0 || i >= values.Count)
            {
                continue;
            }
            if (name is not null && name != values[i].Name)
            {
                // The names of the columns are taken, and every value has one of its own.
                if (setup.Fields.Any(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)) || values.Where((v, k) => k != i && !look.Values.ContainsKey(k)).Any(v => string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase)))
                {
                    throw new EditRefusedException("pivot.nameTaken", name);
                }
                taken.Add(name);
                values[i] = values[i] with { Name = name };
            }
            if (format is not null && format != values[i].Format)
            {
                values[i] = values[i] with { Format = format, IsReformatted = true };
            }
        }
        if (values.Select(v => v.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() < values.Count)
        {
            throw new EditRefusedException("pivot.nameTaken", values.GroupBy(v => v.Name, StringComparer.OrdinalIgnoreCase).First(g => g.Count() > 1).Key);
        }
        var fields = setup.Fields.ToList();
        if (look.Form is var (compact, outline))
        {
            fields = [.. fields.Select(f => f with { Compact = compact, Outline = outline })];
            setup = setup with { Compact = compact, ValuesCompact = compact, ValuesOutline = outline };
        }
        foreach (var (by, (order, value)) in look.Sorts)
        {
            if (numberOf(by) is >= 0 and var number && (value is null || value < values.Count))
            {
                fields[number] = fields[number] with { Order = order, Sort = value is { } v && order != PivotOrder.Manual ? new PivotSort(v, []) : null };
            }
        }
        return setup with { Fields = fields, Values = values, TotalRow = look.TotalRow ?? setup.TotalRow, TotalColumn = look.TotalColumn ?? setup.TotalColumn };
    }

    /// <summary>The items of a field brought up to date with the data. What the copy of the data lists has to be listed here as well, even if no row has it.</summary>
    private (IReadOnlyList<PivotEntry> Entries, int[] Moved) Entered(PivotField field, PivotField? old, PivotData data, IComparer<CellValue> order, PivotCacheField cache)
    {
        var (entries, moved) = PivotEntries.Update(old is null ? field : field with { Group = old.Group }, data.Columns[field.Column], field.Group, order, Book.Culture);
        if (old is not null || field.Group is not null)
        {
            return (entries, moved);
        }
        var there = entries.Select(e => e.Item).ToHashSet();
        return ([.. entries, .. Enumerable.Range(0, data.Columns[field.Column].Items.Count).Where(i => !there.Contains(i)).Select(i => cache.Calculated.Contains(i) ? new PivotEntry(i) { Calculated = true } : new PivotEntry(i) { Missing = true })], moved);
    }

    /// <summary>The items of a field in another order than they had: by their own names, up or down.</summary>
    private (IReadOnlyList<PivotEntry> Entries, int[] Moved) Turned(PivotField field, IReadOnlyList<PivotEntry> entries, int[] moved, PivotData data, IComparer<CellValue> order)
    {
        var places = PivotEntries.Update(field with { Entries = [] }, data.Columns[field.Column], field.Group, order, Book.Culture).Entries.Select((e, i) => (e.Item, i)).ToDictionary(p => p.Item, p => p.i);
        var now = Enumerable.Range(0, entries.Count).OrderBy(i => places.GetValueOrDefault(entries[i].Item, int.MaxValue)).ToList();
        var to = new int[entries.Count];
        for (var i = 0; i < now.Count; i++)
        {
            to[now[i]] = i;
        }
        return ([.. now.Select(i => entries[i])], [.. moved.Select(m => m < 0 ? m : to[m])]);
    }

    /// <summary>What comes into the table below a field that shows items without data shows them, too: Excel would have empty groups there with nothing in them.</summary>
    /// <param name="wasThere">Whether the table has shown a field before; then it stays as it is.</param>
    private static void PivotRunsOn(PivotPlan plan, PivotStock stock, List<PivotField> fields, Func<int, bool> wasThere)
    {
        foreach (var axis in new[] { plan.Rows, plan.Columns })
        {
            var all = false;
            foreach (var number in axis.SelectMany(b => b.Parts).Select(b => stock.Numbers[b]))
            {
                all |= fields[number].ShowsAll;
                fields[number] = wasThere(number) ? fields[number] : fields[number] with { ShowsAll = all };
            }
        }
    }

    /// <summary>The calculated items of the fields the table shows now.</summary>
    private static List<PivotCalculatedItem> ItemsNow(PivotCase? before, PivotStock stock, List<int> rows, List<int> columns, List<PivotPage> pages, List<PivotField> fields)
    {
        if (before is null || PivotData.Child(before.Table.Cache, "calculatedItems") is not { } list)
        {
            return [];
        }
        var all = new List<PivotCalculatedItem>();
        foreach (var item in PivotSetup.FormulasOfItems(CacheFieldsOf(before), list.Elements()))
        {
            var number = stock.Fields.GetValueOrDefault(item.Field, -1);
            if (pages.Exists(p => p.Field == number))
            {
                throw new EditRefusedException("pivot.itemsBeside");
            }
            if (rows.Contains(number) || columns.Contains(number))
            {
                all.Add(item with { Field = number });
            }
        }
        return all;
    }

    /// <summary>What a calculated field is called among the results; the name of the field itself may not come twice.</summary>
    private string OwnValueName(string field) => field + (Hungarian ? " (számított)" : " (calculated)");

    /// <summary>How the results of a calculated field are shown: as the first column it stands on, unless that would hide what is behind the decimal point.</summary>
    private string OwnFormat(PivotSource source, PivotAsk ask, List<PivotField> fields)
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
        var formula = fields.Find(f => f.Formula is not null && string.Equals(f.Source, ask.Own, StringComparison.OrdinalIgnoreCase))!.Formula!;
        var plain = formula.Divides || fields.Exists(f => f.Formula is { Divides: true } && formula.Names.Any(n => string.Equals(n.Field, f.Source, StringComparison.OrdinalIgnoreCase))) ? "#,##0.00" : "#,##0";
        var first = formula.Names.Select(n => IndexOf(source.Names, n.Field)).FirstOrDefault(c => c >= 0, -1);
        return first >= 0 && SourceFormat(source, first) is { } format && NumberFormat.For(format) is { IsGeneral: false, IsText: false, IsDate: false } && (!formula.Divides || format.Contains('.')) ? format : plain;
    }

    // ---- What there is, as a plan ----

    /// <summary>What a pivot table shows, in the words of the panel; null when it is arranged in a way the panel cannot say.</summary>
    public PivotPlan? PlanOf(PivotTable table, PivotSource source) => PlanOf(table, source, out _);

    /// <param name="why">Why there is none.</param>
    /// <inheritdoc cref="PlanOf(PivotTable, PivotSource)" />
    public PivotPlan? PlanOf(PivotTable table, PivotSource source, out EditRefusedException? why)
    {
        var known = Understand(table);
        var setup = known.Setup;
        var names = source.Names;
        why = null;
        var hidden = new Dictionary<PivotBy, IReadOnlySet<string>>();
        var totals = new Dictionary<PivotBy, IReadOnlyList<PivotFunction>>();
        PivotBy? gone = null;
        List<PivotBy> Read(IEnumerable<int> numbers)
        {
            var bys = new List<PivotBy>();
            foreach (var f in numbers.Select(n => setup.Fields[n]))
            {
                if (PartOf(known, f, names) is not { IsSound: true } by)
                {
                    gone ??= new PivotBy(f.Number);
                    continue;
                }
                // Months are those of a year, when this stands right before them.
                if (by.Alone && bys.Count > 0 && bys[^1] == by with { Unit = PivotUnit.Years, Alone = false })
                {
                    by = by with { Alone = false };
                    bys.RemoveAt(bys.Count - 1);
                }
                bys.Add(by);
                var one = setup.Pages.FirstOrDefault(p => p.Field == f.Number)?.Entry;
                if (Enumerable.Range(0, f.Entries.Count).Where(i => one is { } o ? i != o : f.Entries[i].Hidden).Select(i => known.Layout.NameOf(f, i)).ToHashSet() is { Count: > 0 } left)
                {
                    hidden[by] = left;
                }
                if (f.Subtotals is not [null])
                {
                    totals[by] = [.. f.Subtotals.Select(t => t!.Value)];
                }
            }
            return bys;
        }
        List<PivotBy> rows = Read(setup.Rows), columns = Read(setup.Columns), pages = Read(setup.Pages.Select(p => p.Field));
        if (gone is not null)
        {
            var field = setup.Fields[gone.Column];
            why = IndexOf(names, known.Data.Columns[field.Column].Name) < 0 ? new EditRefusedException("pivot.cannot.columnGone", field.Source) : new EditRefusedException("pivot.cannot.groups");
            return null;
        }
        // An order or a condition the panel has no words for is kept as it is.
        PivotSort? Sorted(int f) => setup.Fields[f] is { Sort: { } sort, Order: not PivotOrder.Manual } ? sort : null;
        bool IsByUnit(int f) => setup.Fields[f].Group is { ByHand: false };
        bool IsLargest(int f) => Sorted(f) is { Value: 0, At.Count: 0 } && setup.Fields[f].Order == PivotOrder.Descending;
        var sortable = setup.Rows.Where(f => !IsByUnit(f)).ToList();
        var largestFirst = sortable.Count > 0 && sortable.TrueForAll(IsLargest);
        var keepsOrder = setup.Columns.Any(f => Sorted(f) is not null) || setup.Rows.Any(f => Sorted(f) is not null && (IsByUnit(f) || !largestFirst));
        // A timeline has a window of its own to say what it lets through.
        var lines = SlicedFields(known).Select(f => f.Number).ToHashSet();
        var filtersHere = setup.Filters.Where(f => !(f.IsOfDays && lines.Contains(f.Field))).ToList();
        var top = filtersHere is [{ IsCount: true, Measure: 0 } only] && setup.Rows.Count > 0 && only.Field == setup.Rows[0] && only.Low == Math.Floor(only.Low) && only.Low is >= 1 and < 100_000 ? new PivotTop((int)only.Low, !only.Top) : null;
        var values = setup.Values.Select(v => setup.Fields[v.Field] is { Formula: not null } own ? new PivotAsk(-1, v.Function, v.Show) { Own = own.Source, Base = BaseOf(known, v, names) }
            : new PivotAsk(IndexOf(names, known.Data.Columns[setup.Fields[v.Field].Column].Name), v.Function, v.Show) { Base = BaseOf(known, v, names) }).ToList();
        if (values.FindIndex(v => v is { Column: < 0, Own: null }) is >= 0 and var lost)
        {
            why = new EditRefusedException("pivot.cannot.columnGone", setup.Fields[setup.Values[lost].Field].Source);
            return null;
        }
        if (rows.Concat(columns).Concat(pages).SelectMany(b => b.Parts).GroupBy(b => b with { Alone = false }).Any(g => g.Count() > 1))
        {
            // The same column twice in the same way.
            why = new EditRefusedException("pivot.cannot.arrange");
            return null;
        }
        return new PivotPlan
        {
            Rows = rows, Columns = columns, Filters = pages, Values = values, Hidden = hidden, LargestFirst = largestFirst && !keepsOrder, KeepsOrder = keepsOrder, Top = top, KeepsFilters = filtersHere.Count > 0 && top is null, Totals = totals,
            ValuesDown = setup.Several && setup.ValuesDown, ValuesAt = setup.Several && setup.ValuesAt < (setup.ValuesDown ? setup.Rows : setup.Columns).Count ? setup.ValuesAt : null,
        };
    }

    /// <summary>What a field is in a plan; null when its column has gone from the list.</summary>
    private static PivotBy? PartOf(PivotCase known, PivotField f, IReadOnlyList<string> names) => f.Column < 0 || IndexOf(names, known.Data.Columns[f.Column].Name) is not (>= 0 and var at) ? null : f.Group is not { } g ? new PivotBy(at) : g.ByHand ? new PivotBy(at) { Hand = f.Source }
        : new PivotBy(at, g.Unit, g.Unit == PivotUnit.Ranges || g.Step > 1 ? g.Step : 0) { Alone = g.Unit is PivotUnit.Months or PivotUnit.Quarters };

    /// <summary>What a value is held against; null for the usual.</summary>
    private static PivotBase? BaseOf(PivotCase known, PivotValue v, IReadOnlyList<string> names)
    {
        var s = known.Setup;
        var usual = s.Rows.Count > 0 ? s.Rows[^1] : s.Columns.Count > 0 ? s.Columns[^1] : 0;
        if (!v.HasBase || v.BaseField == usual && (!v.HasBaseItem || v.BaseItem == PivotValue.Previous) || PartOf(known, s.Fields[v.BaseField], names) is not { } along)
        {
            return null;
        }
        // Months of a year are named as in the plan.
        var axis = s.Rows.Contains(v.BaseField) ? s.Rows : s.Columns;
        if (along.Alone && axis.ToList().IndexOf(v.BaseField) is > 0 and var i && s.Fields[axis[i - 1]] is { Group: { ByHand: false, Unit: PivotUnit.Years } } years && years.Column == s.Fields[v.BaseField].Column)
        {
            along = along with { Alone = false };
        }
        var field = s.Fields[v.BaseField];
        return new PivotBase(along, v.HasBaseItem && v.BaseItem < PivotValue.Previous && v.BaseItem >= 0 && v.BaseItem < field.Entries.Count ? known.Layout.NameOf(field, v.BaseItem) : null, v.HasBaseItem && v.BaseItem == PivotValue.Next);
    }

    // ---- Arranging ----

    /// <summary>Arranges a pivot table in another way, with the data as it is now.</summary>
    public PivotDone ChangePivot(PivotTable table, PivotPlan plan)
    {
        using var note = Note(table.Sheet, table.Full, () => new ChangePivotStep(PivotSpec.Of(plan, SourceOf(table).Names)));
        return Arrange("undo.pivotChange", table, _ => plan, null);
    }

    /// <summary>More than the first panels had words for: a table like that is first tried with the plan it has.</summary>
    private static bool IsUncommon(PivotCase known, PivotPlan plan) => plan is { KeepsOrder: true } or { KeepsFilters: true } or { ValuesDown: true } or { ValuesAt: not null } or { Rows.Count: 0 } || plan.Totals?.Values.Any(t => t.Count > 0) == true || plan.Values.Any(v => v.Own is not null || v.Base is not null)
        || plan.Rows.Concat(plan.Columns).Concat(plan.Filters).Any(b => b.Hand is not null || b.Alone || b.Unit is PivotUnit.Hours or PivotUnit.Minutes or PivotUnit.Seconds || b is { Unit: PivotUnit.Days, Step: not 7 }) || PivotData.Child(known.Table.Cache, "calculatedItems") is not null;

    /// <param name="undo">The name of the step.</param>
    /// <param name="table">The table.</param>
    /// <param name="plan">The new arrangement, made from the one it has.</param>
    /// <param name="change">What else is changed with it.</param>
    private PivotDone Arrange(string undo, PivotTable table, Func<PivotPlan, PivotPlan> plan, PivotChange? change)
    {
        var (known, source) = (Understand(table), SourceOf(table));
        var now = PlanOf(table, source, out var why) ?? throw why!;
        if (IsUncommon(known, now))
        {
            // What the plan says has to be the very table there is, or something would get lost without anybody noticing.
            var same = Draft(source, now, known, null, change?.Gone.Where(f => !IsUsed(known.Setup, known.Setup.Fields[f])).ToHashSet());
            var fresh = Renewed(known, same.Draft.Fields!, same.Fields, same.Source, same.Data, null, same.Columns);
            if (Difference(same.Draft.Layout, fresh.Layout) is { } other)
            {
                throw new EditRefusedException("pivot.cannot.arrange", other);
            }
        }
        // A slicer works on tables that share their data: those go on sharing it.
        var sharing = Sharing(table);
        var isLinked = sharing.Count > 1 && Book.Slicers.Of(table).SelectMany(c => c.Pivots).Any(p => p.Part != table.Part);
        var others = isLinked ? sharing.Where(t => t.Part != table.Part).Select(Understand).ToList() : [];
        foreach (var f in change?.Gone.Select(g => known.Setup.Fields[g]) ?? [])
        {
            // The others would lose what they show, and a slicer what it chooses from.
            if (others.Find(c => IsUsed(c.Setup, c.Setup.Fields[f.Number])) is { } another)
            {
                throw new EditRefusedException("pivot.fieldUsedIn", f.Source, another.Table.Sheet.Name);
            }
            if (others.Select(c => c.Table).Prepend(table).SelectMany(Book.Slicers.Of).Any(s => string.Equals(s.Field, f.Source, StringComparison.OrdinalIgnoreCase)))
            {
                throw new EditRefusedException("pivot.fieldSliced", f.Source);
            }
        }
        if (change is not null)
        {
            (known, others) = (change.Edit(known), [.. others.Select(change.Edit)]);
        }
        var made = Draft(source, plan(now), known, others, change?.Gone);
        var drafts = new List<PivotDraft> { made.Draft };
        drafts.AddRange(others.Select(c => Renewed(c, made.Draft.Fields!, made.Fields, made.Source, made.Data, null, made.Columns)));
        foreach (var ((part, field), places) in change?.Places ?? [])
        {
            // The file names items by the places they had before their groups were changed.
            if (drafts.Find(d => d.Before!.Table.Part == part) is { } of && of.Moved.GetValueOrDefault(field) is { } moved)
            {
                of.Moved[field] = [.. places.Select(p => p < 0 ? -1 : moved[p])];
            }
        }
        drafts = others.Count > 0 ? Agreed(drafts, made.Data) : drafts;
        var unseen = NewButHidden(known, drafts[0], made.Data).Distinct().ToList();
        Do(undo, table.Sheet, table.Full, () =>
        {
            Rewrite(undo, table, drafts, package =>
            {
                if (others.Count == 0 && sharing.Count > 1)
                {
                    // The others go on showing the data they have.
                    var xml = new XElement(table.Cache!);
                    xml.Elements().Where(e => e.Name.LocalName == "extLst").Remove();
                    return NewCache(package, made.Fields, made.Data, made.Source, xml, made.Draft.Fields);
                }
                var cache = PivotWriter.Cache(made.Fields, made.Data, made.Source.Xml!, table.Cache, made.Draft.Fields, Serial.From(Book.Now()), Book.Date1904);
                package.Set(table.CachePart!, cache);
                package.Set(package.RelOfKind(table.CachePart!, "pivotCacheRecords")!.Target, PivotWriter.Records(made.Fields, made.Data, cache.Name.Namespace, Book.Date1904));
                return (table.CachePart!, null);
            });
            if (others.Count > 0)
            {
                // What was chosen in the panel for one of them counts for all that a slicer goes by together.
                foreach (var cache in Book.Slicers.Of(table.Sheet.Pivots.All.First(p => p.Part == table.Part)).Where(s => s.Pivots.Count > 1).ToList())
                {
                    var first = cache.Pivots.First(p => p.Part == table.Part);
                    var (field, chosen) = ChosenIn(first, cache);
                    if (field is not null && cache.Pivots.Where(p => p.Part != table.Part).ToList() is var rest && rest.Exists(p => !Agrees(p, first, cache)))
                    {
                        Resliced(undo, rest, chosen);
                    }
                }
            }
            foreach (var of in drafts.Select(d => d.Before!.Table).Select(t => t.Sheet.Pivots.All.First(p => p.Part == t.Part)))
            {
                // Whoever arranges it once must be able to do so again: what comes out has to be understood as well as what went in.
                try
                {
                    Understand(of);
                }
                catch (EditRefusedException e)
                {
                    throw new EditRefusedException("pivot.cannot.arrange", e.Key, string.Join(", ", e.Args));
                }
            }
        });
        return new PivotDone(table.Sheet.Pivots.All.First(p => p.Part == table.Part), made.Source.Grown) { Unseen = unseen, Unfiltered = made.Unfiltered };
    }

    /// <summary>What two pictures of a table have not in common; null when they are the same.</summary>
    private static string? Difference(PivotLayout a, PivotLayout b)
    {
        if (a.Height != b.Height || a.Width != b.Width || a.Setup.Pages.Count != b.Setup.Pages.Count)
        {
            return $"{a.Height}x{a.Width}, {b.Height}x{b.Width}";
        }
        for (var r = 0; r < a.Height; r++)
        {
            WorkGuard.Tick();
            for (var c = 0; c < a.Width; c++)
            {
                PivotCell x = a.At(r, c), y = b.At(r, c);
                if (x.Role != y.Role || !PivotCase.Same(x.Value, y.Value, x.Role == PivotRole.Value && x.Field >= 0 && x.Field < a.Sizes.Length ? a.Sizes[x.Field] : 0))
                {
                    return $"{r},{c}: {x.Value}, {y.Value}";
                }
            }
        }
        return Enumerable.Range(0, a.Setup.Pages.Count).All(p => a.Page(p) is var (n, v) && b.Page(p) is var (m, w) && n.Value == m.Value && v.Value == w.Value) ? null : "page";
    }
}
