// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Formats;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Matrix.Sheets.Pivots;

namespace Matrix.Sheets.Editing;

/// <summary>What a calculated field can be worked out from, and what a formula comes to for the whole list.</summary>
public sealed class PivotDesk
{
    private readonly Workbook _book;
    private readonly FormulaSyntax _syntax;
    private readonly IReadOnlyDictionary<string, CellValue> _sums;
    private readonly IReadOnlyDictionary<string, PivotFormula> _own;

    internal PivotDesk(Workbook book, FormulaSyntax syntax, IReadOnlyDictionary<string, CellValue> sums, IReadOnlyDictionary<string, PivotFormula> own, IReadOnlyList<string> numbers) => (_book, _syntax, _sums, _own, Numbers) = (book, syntax, sums, own, numbers);

    /// <summary>The columns with numbers, and the other calculated fields: what is worth to be offered.</summary>
    public IReadOnlyList<string> Numbers { get; }

    /// <summary>Reads what has been typed.</summary>
    /// <returns>The formula as it stands in the file, and its result for all rows together.</returns>
    /// <exception cref="EditRefusedException">It cannot be worked out; the reason is told.</exception>
    public (string Formula, CellValue Total) Try(string typed)
    {
        var made = PivotFormula.Typed(typed, [.. _sums.Keys, .. _own.Keys], _syntax);
        return (made.Text, Work(made, 0));
    }

    /// <summary>A formula of the file the way the user would type it.</summary>
    public string Shown(string formula) => PivotFormula.Read(formula, n => _sums.ContainsKey(n) || _own.ContainsKey(n))?.Write(_syntax, [.. _sums.Keys, .. _own.Keys]) ?? formula;

    private CellValue Work(PivotFormula formula, int depth) => depth > 50 ? throw new EditRefusedException("pivot.formula.circle")
        : formula.Work(_book, i => _own.TryGetValue(formula.Names[i].Field, out var own) ? Work(own, depth + 1) : _sums.GetValueOrDefault(formula.Names[i].Field));
}

/// <summary>What the user adds to a pivot table that is not in its list: groups of entries put together by hand, and fields that are calculated.</summary>
public sealed partial class Editor
{
    // ---- What a recording may hold ----

    internal static bool IsPivotColumn(ColumnRef c) => c.At is >= 0 and < A1.MaxCols && c.Name is not { Length: 0 or > 32_767 };

    internal static bool AreNames(params string?[] names) => names.All(n => n is { Length: > 0 and <= 32_767 });

    internal static bool AreItems(IReadOnlyList<string>? items) => items is { Count: > 0 and <= 100_000 } && items.All(i => i is { Length: <= 32_767 });

    // ---- Groups ----

    /// <summary>The longest name of a group or a field.</summary>
    private const int MostPivotName = 200;

    /// <summary>The entries of a column, and which of them belong together.</summary>
    private sealed class Parties(string[] names, bool[] there)
    {
        /// <summary>A group: its name, the number it has in the file (if any), and whether it has just got its name.</summary>
        public sealed class Party(string name, int? old)
        {
            public string Name { get; set; } = name;

            public int? Old { get; } = old;

            public bool IsRenamed { get; set; }
        }

        /// <summary>What the table calls each entry.</summary>
        public string[] Names { get; } = names;

        /// <summary>Which of them the list has.</summary>
        public bool[] There { get; } = there;

        /// <summary>The group of each; null for one that stands alone.</summary>
        public Party?[] Of { get; } = new Party?[names.Length];

        public IEnumerable<Party> All => Of.OfType<Party>().Distinct();

        public Party? Named(string name) => All.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.CurrentCultureIgnoreCase));

        /// <summary>Entries by their names; the name of a group stands for all that is in it.</summary>
        public List<int> Find(IEnumerable<string> items)
        {
            var wanted = items.ToHashSet(StringComparer.CurrentCultureIgnoreCase);
            var found = Enumerable.Range(0, Names.Length).Where(i => wanted.Contains(Names[i])).ToHashSet();
            var called = found.Select(i => Names[i]).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
            var rest = wanted.Where(w => !called.Contains(w)).ToList();
            foreach (var party in rest.Select(w => Named(w) ?? throw new EditRefusedException("pivot.noItem", w)))
            {
                found.UnionWith(Enumerable.Range(0, Of.Length).Where(i => Of[i] == party));
            }
            return [.. found.Order()];
        }

        /// <summary>Nothing else that stands beside it may be called the same.</summary>
        public void CheckName(string name, Party? own)
        {
            if (name.Length is 0 or > MostPivotName)
            {
                throw new EditRefusedException("pivot.groupName");
            }
            if (All.Any(p => p != own && string.Equals(p.Name, name, StringComparison.CurrentCultureIgnoreCase)) || Enumerable.Range(0, Of.Length).Any(i => Of[i] is null && string.Equals(Names[i], name, StringComparison.CurrentCultureIgnoreCase)))
            {
                throw new EditRefusedException("pivot.groupTaken", name);
            }
        }
    }

    private static PivotField? HandOf(PivotCase known, PivotField column, string? hand)
    {
        var all = known.Setup.Fields.Where(f => f.Group is { ByHand: true } g && g.Base == column.Number).ToList();
        // Of several levels the first one is made of the entries themselves.
        return hand is null ? all.MaxBy(f => f.Group!.Parts!.Distinct().Count()) : all.Find(f => string.Equals(f.Source, hand, StringComparison.OrdinalIgnoreCase)) ?? throw new EditRefusedException("pivot.noHand", hand);
    }

    /// <summary>The column whose entries can be put together; the reason when they cannot.</summary>
    private static PivotField ColumnToGroup(PivotCase known, string column)
    {
        var field = known.Setup.Fields.FirstOrDefault(f => !f.IsBeside && string.Equals(f.Source, column, StringComparison.OrdinalIgnoreCase)) ?? throw new EditRefusedException("pivot.cannot.columnGone", column);
        if (CalculatedIn(CacheFieldsOf(known)[field.Number]).Count > 0)
        {
            throw new EditRefusedException("pivot.itemsAndGroups", column);
        }
        return field.Group is null ? field : throw new EditRefusedException("pivot.unitsNotItems", column);
    }

    private Parties PartiesOf(PivotCase known, PivotField column, PivotField? hand)
    {
        var items = known.Data.Columns[column.Column].Items;
        var format = NumberFormat.For(known.FormatOf(column.Number));
        var captions = column.Entries.Where(e => e.Caption is not null).ToDictionary(e => e.Item, e => e.Caption!);
        var made = new Parties([.. items.Select((v, i) => captions.GetValueOrDefault(i) ?? (v.Value.IsEmpty ? known.Words[PivotWord.Blank] : v.Value.IsText ? v.Value.Text : format.Format(v.Value, Book.Culture, Book.Date1904).Text))], known.Data.Columns[column.Column].Used());
        if (hand?.Group is not { } group)
        {
            return made;
        }
        var parties = new Dictionary<int, Parties.Party?>();
        var sizes = group.Parts!.CountBy(p => p).ToDictionary();
        var given = hand.Entries.Where(e => e.Caption is not null).ToDictionary(e => e.Item, e => e.Caption);
        for (var i = 0; i < group.Parts!.Count && i < items.Count; i++)
        {
            var number = group.Parts[i];
            if (!parties.TryGetValue(number, out var party))
            {
                // One that has a group for itself which is called like itself is in no group.
                var isAlone = sizes[number] == 1 && group.Items[number].Equals(items[i]);
                parties[number] = party = isAlone ? null : new Parties.Party(given.GetValueOrDefault(number) ?? group.TextOf(number), number);
            }
            made.Of[i] = party;
        }
        return made;
    }

    /// <summary>The entries of a column of a pivot table, and the groups they have been put into by hand.</summary>
    /// <param name="column">The name of the column.</param>
    /// <param name="hand">The name of the field with the groups; null for the first one there is. Without one all entries stand alone, and the name in the answer is empty.</param>
    /// <exception cref="EditRefusedException">The entries cannot be put together; the reason is told.</exception>
    public PivotHand PivotPartiesOf(PivotTable table, string column, string? hand = null)
    {
        var known = Understand(table);
        var field = ColumnToGroup(known, column);
        var own = HandOf(known, field, hand);
        var parties = PartiesOf(known, field, own);
        IEnumerable<string> Names(IEnumerable<int> items) => items.Where(i => parties.There[i]).OrderBy(i => known.Data.Columns[field.Column].Items[i], PivotEntries.ItemOrder(PivotEntries.UsualOrder(Book), Book.Culture)).Select(i => parties.Names[i]).Distinct();
        return new PivotHand(own?.Source ?? "", field.Source, [.. parties.All.Select(p => new PivotParty(p.Name, [.. Names(Enumerable.Range(0, parties.Of.Length).Where(i => parties.Of[i] == p))])).Where(p => p.Items.Count > 0).OrderBy(p => p.Name, StringComparer.CurrentCulture)],
            [.. Names(Enumerable.Range(0, parties.Of.Length).Where(i => parties.Of[i] is null))]);
    }

    /// <summary>The fields with groups a pivot table has, and the columns they are made of.</summary>
    public IReadOnlyList<(string Name, string Column)> PivotHandNames(PivotTable table)
    {
        var fields = Understand(table).Setup.Fields;
        return [.. fields.Where(f => f.Group?.ByHand == true).Select(f => (f.Source, fields[f.Group!.Base].Source))];
    }

    /// <summary>The names of the columns whose entries can be put together: those the table is arranged by.</summary>
    public IReadOnlyList<string> PivotColumnsToGroup(PivotTable table)
    {
        var known = Understand(table);
        var calculated = CacheFieldsOf(known);
        return [.. known.Setup.Rows.Concat(known.Setup.Columns).Select(f => known.Setup.Fields[f]).Select(f => f.Group is { ByHand: true } g ? known.Setup.Fields[g.Base] : f).Where(f => !f.IsBeside && f.Group is null && CalculatedIn(calculated[f.Number]).Count == 0).Select(f => f.Source).Distinct()];
    }

    /// <summary>The entries of a pivot table whose names stand in some cells, when all are of one column: what the user has selected to put together.</summary>
    public (string Column, IReadOnlyList<string> Items)? PivotItemsAt(PivotTable table, IEnumerable<Area> areas)
    {
        if (!table.IsUnderstood)
        {
            return null;
        }
        var (known, body) = (Understand(table), table.Body);
        var (layout, setup) = (known.Layout, known.Setup);
        var items = new List<string>();
        var names = new Dictionary<(int Field, int Item), string>();
        string? column = null;
        foreach (var area in areas)
        {
            for (var row = Math.Max(area.Row1, body.Row1); row <= Math.Min(area.Row2, body.Row2); row++)
            {
                for (var col = Math.Max(area.Col1, body.Col1); col <= Math.Min(area.Col2, body.Col2); col++)
                {
                    var cell = layout.At(row - body.Row1, col - body.Col1);
                    if (cell.Role is not (PivotRole.RowLabel or PivotRole.ColumnLabel) || cell.Field < 0 || cell.Item < 0 || cell.Word is not (PivotWord.None or PivotWord.Blank))
                    {
                        continue;
                    }
                    var field = setup.Fields[cell.Field];
                    var of = field.Group is { ByHand: true } g ? setup.Fields[g.Base] : field;
                    if (of.Group is not null || of.IsBeside || column is not null && column != of.Source)
                    {
                        return null;
                    }
                    column = of.Source;
                    if (names.Count == 0 || !names.ContainsKey((cell.Field, cell.Item)))
                    {
                        for (var i = 0; i < field.Entries.Count; i++)
                        {
                            names[(cell.Field, field.Entries[i].Item)] = layout.NameOf(field, i);
                        }
                    }
                    items.Add(names[(cell.Field, cell.Item)]);
                }
            }
        }
        return column is null ? null : (column, [.. items.Distinct()]);
    }

    /// <summary>Puts entries of a column together under a name. A group of that name gets them as well; those that were in another group leave it.</summary>
    /// <param name="items">The names of the entries as the table has them; the name of a group stands for all in it.</param>
    /// <param name="old">A group that is there: from now on it has this name and just these entries.</param>
    public PivotDone GroupPivot(PivotTable table, string column, IReadOnlyList<string> items, string name, string? hand = null, string? old = null)
    {
        name = name.Trim();
        using var note = Note(table.Sheet, table.Full, () => new GroupPivotStep(column, items, name) { Hand = hand, Old = old });
        return Regroup(old is null ? "undo.pivotGroup" : "undo.pivotGroupChange", table, column, hand, old is null ? null : (old, name), all =>
        {
            var found = all.Find(items);
            if (found.Count == 0)
            {
                throw new EditRefusedException("pivot.noItems");
            }
            Parties.Party party;
            if (old is null)
            {
                party = all.Named(name) ?? new Parties.Party(name, null);
            }
            else
            {
                party = all.Named(old) ?? throw new EditRefusedException("pivot.noItem", old);
                // Those that have gone from the list stay: they may come back.
                for (var i = 0; i < all.Of.Length; i++)
                {
                    all.Of[i] = all.Of[i] == party && all.There[i] ? null : all.Of[i];
                }
                (party.IsRenamed, party.Name) = (party.IsRenamed || party.Name != name, name);
            }
            found.ForEach(i => all.Of[i] = party);
            all.CheckName(name, party);
            if (all.Of.Count(p => p == party) < 2)
            {
                throw new EditRefusedException("pivot.groupOfOne");
            }
        });
    }

    /// <summary>Takes entries out of their groups again, or a whole group apart; without a name all groups of the column.</summary>
    public PivotDone UngroupPivot(PivotTable table, string column, string? group, IReadOnlyList<string>? items = null, string? hand = null)
    {
        using var note = Note(table.Sheet, table.Full, () => new UngroupPivotStep(column) { Group = group, Items = items, Hand = hand });
        if (group is null && items is null && hand is null && PivotHandNames(table).Where(h => string.Equals(h.Column, column, StringComparison.OrdinalIgnoreCase)).ToList() is { Count: > 1 } levels)
        {
            // All of its levels, in one step.
            PivotDone? done = null;
            Do("undo.pivotUngroup", table.Sheet, table.Full, () =>
            {
                foreach (var level in levels)
                {
                    done = UngroupPivot(done?.Table ?? table, column, null, null, level.Name);
                }
            });
            return done!;
        }
        return Regroup("undo.pivotUngroup", table, column, hand, null, all =>
        {
            var party = group is null ? null : all.Named(group) ?? throw new EditRefusedException("pivot.noItem", group);
            var found = items is null ? null : all.Find(items);
            for (var i = 0; i < all.Of.Length; i++)
            {
                if ((party is null || all.Of[i] == party) && found?.Contains(i) != false)
                {
                    all.Of[i] = null;
                }
            }
        });
    }

    /// <summary>Gives a group another name.</summary>
    public PivotDone RenamePivotGroup(PivotTable table, string column, string group, string name, string? hand = null)
    {
        name = name.Trim();
        using var note = Note(table.Sheet, table.Full, () => new RenamePivotGroupStep(column, group, name) { Hand = hand });
        return Regroup("undo.pivotGroupName", table, column, hand, (group, name), all =>
        {
            var party = all.Named(group) ?? throw new EditRefusedException("pivot.noItem", group);
            all.CheckName(name, party);
            (party.Name, party.IsRenamed) = (name, true);
        });
    }

    private string HandName(string column) => Hungarian ? column + " csoportjai" : "Groups of " + column;

    /// <param name="renamed">A group that gets another name: what the plan says about it goes along.</param>
    /// <param name="edit">Puts the entries into other groups.</param>
    private PivotDone Regroup(string undo, PivotTable table, string column, string? hand, (string Old, string New)? renamed, Action<Parties> edit)
    {
        var known = Understand(table);
        var field = ColumnToGroup(known, column);
        var own = HandOf(known, field, hand);
        var parties = PartiesOf(known, field, own);
        // Excel forgets a field with groups when none of these has two entries. So one that is left with a single one is no group any more.
        Dictionary<Parties.Party, int> Sizes() => parties.Of.OfType<Parties.Party>().CountBy(p => p).ToDictionary();
        var before = Sizes();
        edit(parties);
        var sizes = Sizes();
        var isAny = sizes.Values.Any(n => n > 1);
        for (var i = 0; i < parties.Of.Length; i++)
        {
            if (parties.Of[i] is { } party && sizes[party] == 1 && (!isAny || before.GetValueOrDefault(party) > 1))
            {
                parties.Of[i] = null;
            }
        }
        foreach (var party in parties.All)
        {
            // What stands alone now may be called like a group that is still there.
            parties.CheckName(party.Name, party);
        }
        var items = known.Data.Columns[field.Column].Items;
        // First those that stand alone, then the groups, as Excel lists them.
        var names = new List<PivotItem>();
        var parts = new int[items.Count];
        var numbers = new Dictionary<Parties.Party, int>();
        var alone = new Dictionary<int, int>();
        for (var i = 0; i < items.Count; i++)
        {
            if (parties.Of[i] is null)
            {
                alone[i] = parts[i] = names.Count;
                names.Add(items[i]);
            }
        }
        foreach (var party in parties.All.ToList())
        {
            numbers[party] = names.Count;
            names.Add(new PivotItem(party.Name));
        }
        for (var i = 0; i < items.Count; i++)
        {
            parts[i] = parties.Of[i] is { } party ? numbers[party] : parts[i];
        }
        // Levels of groups go on fitting into each other.
        foreach (var other in own is null ? [] : known.Setup.Fields.Where(f => f.Number != own.Number && f.Group is { ByHand: true } g && g.Base == field.Number))
        {
            static bool Fits(IReadOnlyList<int> small, IReadOnlyList<int> large) => small.Zip(large).GroupBy(p => p.First).All(g => g.Select(p => p.Second).Distinct().Count() == 1);
            var there = other.Group!.Parts!;
            if (Fits(own!.Group!.Parts!, there) && !Fits(parts, there) || Fits(there, own.Group.Parts!) && !Fits(there, parts))
            {
                throw new EditRefusedException("pivot.handAcross", other.Name);
            }
        }

        var gone = numbers.Count == 0;
        var called = own?.Source ?? FreeAmong([.. known.Setup.Fields.SelectMany(f => new[] { f.Source, f.Name }).Concat(known.Setup.Values.Select(v => v.Name)).Concat(SourceOf(table).Names)], HandName(field.Source));
        if (gone && own is null)
        {
            // There was none, and there is none.
            return new PivotDone(table, 0);
        }
        var group = new PivotGroup { Unit = null, Base = field.Number, Items = names, Parts = parts };
        PivotChange? change = null;
        change = new PivotChange(c =>
        {
            var s = c.Setup;
            if (own is null)
            {
                return c.With(s with { Fields = [.. s.Fields, new PivotField { Number = s.Fields.Count, Source = called, Name = called, Column = field.Column, Group = group, IsBeside = true, Compact = s.Fields[field.Number].Compact, Outline = s.Fields[field.Number].Outline, Order = PivotOrder.Ascending }] });
            }
            if (gone)
            {
                return c;
            }
            var was = s.Fields[own.Number];
            var entries = new List<PivotEntry>();
            var places = new int[was.Entries.Count];
            var firsts = new Dictionary<int, int>();
            for (var i = 0; i < was.Group!.Parts!.Count; i++)
            {
                firsts.TryAdd(was.Group.Parts[i], i);
            }
            for (var p = 0; p < places.Length; p++)
            {
                var e = was.Entries[p];
                var party = numbers.Keys.FirstOrDefault(k => k.Old == e.Item);
                var item = firsts.GetValueOrDefault(e.Item, -1);
                var now = party is not null ? numbers[party] : item >= 0 && was.Group.Items[e.Item].Equals(items[item]) ? alone.GetValueOrDefault(item, -1) : -1;
                places[p] = now < 0 ? -1 : entries.Count;
                if (now >= 0)
                {
                    entries.Add(e with { Item = now, Caption = party?.IsRenamed == true ? null : e.Caption });
                }
            }
            if (was is { Order: PivotOrder.Ascending, Sort: null } && entries.TrueForAll(e => e.Caption is null))
            {
                // Sorted by their names: one with a new name goes where it belongs.
                var order = PivotEntries.ItemOrder(PivotEntries.UsualOrder(Book), Book.Culture);
                var sorted = entries.Select((e, i) => (e, i)).OrderBy(p => names[p.e.Item], order).ToList();
                var now = sorted.Select((s, at) => (s.i, at)).ToDictionary(s => s.i, s => s.at);
                (entries, places) = ([.. sorted.Select(p => p.e)], [.. places.Select(p => p < 0 ? -1 : now[p])]);
            }
            change!.Places[(c.Table.Part, own.Number)] = places;
            // Whatever goes by the place of an item goes by the new one.
            var isOther = c.Table.Part != table.Part;
            int Place(int place) => place >= 0 && place < places.Length ? places[place] : -1;
            int? Chosen(int place) => Place(place) is >= 0 and var now ? now : isOther ? throw new EditRefusedException("pivot.cannot.filterGone", was.Name) : null;
            return c.With(s with
            {
                Pages = [.. s.Pages.Select(p => p.Field == own.Number && p.Entry is { } one ? p with { Entry = Chosen(one) } : p)],
                Values = [.. s.Values.Select(v => v.HasBaseItem && v.BaseField == own.Number && v.BaseItem < PivotValue.Previous ? v with { BaseItem = Place(v.BaseItem) is >= 0 and var now ? now : isOther ? throw new EditRefusedException("pivot.baseGone", c.Layout.NameOf(was, v.BaseItem)) : PivotValue.Previous } : v)],
                Fields = [.. s.Fields.Select(f => f.Number == own.Number ? f with { Group = group, Entries = entries } : f).Select(f => f.Sort is not { } sort || sort.At.All(a => a.Field != own.Number) ? f
                    : sort.At.Any(a => a.Field == own.Number && Place(a.Place) < 0) ? f with { Sort = null, Order = PivotOrder.Manual } : f with { Sort = sort with { At = [.. sort.At.Select(a => a.Field == own.Number ? (a.Field, Place(a.Place)) : a)] } })],
            });
        }) { Gone = gone ? new HashSet<int> { own!.Number } : new HashSet<int>() };
        // Whether the names of the values stand somewhere below a part.
        static bool IsAbove(PivotPlan plan, PivotBy by) => (plan.ValuesDown ? plan.Rows : plan.Columns).SelectMany(b => b.Parts).ToList().IndexOf(by) is >= 0 and var i && i < plan.ValuesAt;
        return Arrange(undo, table, plan =>
        {
            var at = plan.Rows.Concat(plan.Columns).Concat(plan.Filters).FirstOrDefault(b => string.Equals(b.Hand, called, StringComparison.OrdinalIgnoreCase));
            var plain = new PivotBy(IndexOf(SourceOf(table).Names, field.Source));
            if (own is null)
            {
                // The groups come right before what is in them.
                var by = plain with { Hand = called };
                IReadOnlyList<PivotBy> With(IReadOnlyList<PivotBy> list) => list.Contains(plain) ? [.. list.SelectMany(b => b == plain ? (PivotBy[])[by, b] : [b])] : list;
                var isShown = plan.Rows.Contains(plain) || plan.Columns.Contains(plain);
                return plan with { Rows = isShown ? With(plan.Rows) : [.. plan.Rows, by], Columns = With(plan.Columns), ValuesAt = plan.ValuesAt + (IsAbove(plan, plain) ? 1 : 0) };
            }
            if (at is null)
            {
                return plan;
            }
            if (gone)
            {
                // Where only the groups were shown, their entries come back.
                var isShown = plan.Rows.Concat(plan.Columns).Concat(plan.Filters).Contains(plain);
                IReadOnlyList<PivotBy> Without(IReadOnlyList<PivotBy> list) => [.. list.SelectMany(b => b != at ? [b] : isShown ? (PivotBy[])[] : [plain])];
                return plan with
                {
                    ValuesAt = plan.ValuesAt - (isShown && IsAbove(plan, at) ? 1 : 0),
                    Rows = Without(plan.Rows), Columns = Without(plan.Columns), Filters = Without(plan.Filters), Hidden = plan.Hidden.Where(h => h.Key != at).ToDictionary(h => h.Key, h => h.Value), Totals = plan.Totals?.Where(t => t.Key != at).ToDictionary(t => t.Key, t => t.Value),
                    Values = [.. plan.Values.Select(v => v.Base?.Along != at ? v : v.Base.Item is { } item ? throw new EditRefusedException("pivot.baseGone", item) : v with { Base = null })],
                };
            }
            if (renamed is var (old, now))
            {
                string Named(string s) => string.Equals(s, old, StringComparison.CurrentCultureIgnoreCase) ? now : s;
                return plan with { Hidden = plan.Hidden.ToDictionary(h => h.Key, h => h.Key == at ? h.Value.Select(Named).ToHashSet() : h.Value), Values = [.. plan.Values.Select(v => v.Base is { Item: { } item } b && b.Along == at ? v with { Base = b with { Item = Named(item) } } : v)] };
            }
            return plan;
        }, change);
    }

    // ---- Calculated fields ----

    /// <summary>The fields of a pivot table that are worked out from others.</summary>
    public IReadOnlyList<PivotOwnField> PivotOwnFields(PivotTable table)
    {
        var known = Understand(table);
        var setup = known.Setup;
        List<string> names = [.. known.Data.Columns.Select(c => c.Name), .. setup.Fields.Where(f => f.Formula is not null).Select(f => f.Source)];
        return [.. setup.Fields.Where(f => f.Formula is not null).Select(f => new PivotOwnField(f.Source, f.Formula!.Write(Syntax, names), setup.Values.Any(v => v.Field == f.Number)))];
    }

    /// <summary>A formula of a calculated field the way the user would type it, whatever its fields are.</summary>
    public static string ShownPivotFormula(string formula, bool hungarian) => PivotFormula.Read(formula, _ => true)?.Write(hungarian ? FormulaSyntax.Magyar : FormulaSyntax.English) ?? formula;

    /// <summary>What a calculated field can be made from.</summary>
    /// <param name="but">The name of the field that is to be changed: it cannot stand on itself.</param>
    public PivotDesk PivotDeskOf(PivotTable table, string? but)
    {
        var (known, source) = (Understand(table), SourceOf(table));
        var sums = new Dictionary<string, CellValue>(StringComparer.OrdinalIgnoreCase);
        var numbers = new List<string>();
        for (var c = 0; c < source.Names.Count; c++)
        {
            var (sum, count, isDate) = (0.0, 0, false);
            CellValue? error = null;
            foreach (var (row, col, v) in Book.Calculator.ValuesIn(source.Sheet, new Area(source.Area.Row1 + 1, source.Area.Col1 + c, source.Area.Row2, source.Area.Col1 + c)))
            {
                if (v.IsNumber)
                {
                    isDate |= count == 0 && PivotData.IsDateFormat(Book.Styles[source.Sheet.StyleAt(row, col)].Format);
                    sum += v.Number;
                    count++;
                }
                error = v.IsError ? error ?? v : error;
            }
            sums[source.Names[c]] = error ?? sum;
            if (count > 0 && !isDate)
            {
                numbers.Add(source.Names[c]);
            }
        }
        var own = known.Setup.Fields.Where(f => f.Formula is not null && !Uses(known.Setup, f, but)).ToDictionary(f => f.Source, f => f.Formula!, StringComparer.OrdinalIgnoreCase);
        return new PivotDesk(Book, Syntax, sums, own, [.. numbers, .. own.Keys]);
    }

    /// <summary>A calculated field is another one, or is worked out from it.</summary>
    private static bool Uses(PivotSetup s, PivotField f, string? name)
    {
        // A file may have some that go round in a circle.
        var seen = new HashSet<int>();
        bool Has(PivotField f) => string.Equals(f.Source, name, StringComparison.OrdinalIgnoreCase) || seen.Add(f.Number) && f.Formula?.Names.Any(n => s.Fields.FirstOrDefault(x => x.Formula is not null && string.Equals(x.Source, n.Field, StringComparison.OrdinalIgnoreCase)) is { } part && Has(part)) == true;
        return name is not null && Has(f);
    }

    /// <summary>Adds a calculated field to a pivot table, which shows it at once; or changes one.</summary>
    /// <param name="old">The name of the one to be changed; null for a new one.</param>
    /// <param name="name">What it is called.</param>
    /// <param name="formula">As it stands in the file (<see cref="PivotDesk.Try"/>).</param>
    public PivotDone SetPivotField(PivotTable table, string? old, string name, string formula)
    {
        name = name.Trim();
        using var note = Note(table.Sheet, table.Full, () => new PivotFieldStep(old, name, formula));
        var (known, source) = (Understand(table), SourceOf(table));
        var own = old is null ? null : OwnField(known, old);
        if (name.Length is 0 or > MostPivotName)
        {
            throw new EditRefusedException("pivot.fieldName");
        }
        if (source.Names.Concat(known.Setup.Fields.Where(f => f != own).SelectMany(f => new[] { f.Source, f.Name })).Contains(name, StringComparer.OrdinalIgnoreCase))
        {
            throw new EditRefusedException("pivot.fieldTaken", name);
        }
        var made = PivotFormula.Read(formula, n => source.Names.Contains(n, StringComparer.OrdinalIgnoreCase) || known.Setup.Fields.Any(f => f.Formula is not null && string.Equals(f.Source, n, StringComparison.OrdinalIgnoreCase)));
        if (made is null || !made.IsOffered || made.Names.Any(n => n.Item is not null))
        {
            throw new EditRefusedException("pivot.formula.wrong");
        }
        if (own is not null && made.Names.Any(n => known.Setup.Fields.FirstOrDefault(f => f.Formula is not null && string.Equals(f.Source, n.Field, StringComparison.OrdinalIgnoreCase)) is { } part && Uses(known.Setup, part, own.Source)))
        {
            throw new EditRefusedException("pivot.formula.circle");
        }
        return Arrange(old is null ? "undo.pivotField" : "undo.pivotFieldChange", table, plan => own is null ? plan with { Values = [.. plan.Values, new PivotAsk(-1) { Own = name }] } : plan with { Values = [.. plan.Values.Select(v => string.Equals(v.Own, own.Source, StringComparison.OrdinalIgnoreCase) ? v with { Own = name } : v)] }, new PivotChange(c =>
        {
            var s = c.Setup;
            if (own is null)
            {
                return c.With(s with { Fields = [.. s.Fields, new PivotField { Number = s.Fields.Count, Source = name, Name = name, Column = -1, Formula = made, IsBeside = true, Compact = s.Fields[0].Compact, Outline = s.Fields[0].Outline }] });
            }
            var fields = s.Fields.Select(f => f.Number == own.Number ? f with { Source = name, Name = f.Name == f.Source ? name : f.Name, Formula = made } : f.Formula is { } other ? f with { Formula = other.Renamed(own.Source, name) } : f).ToList();
            var values = s.Values.Select(v => v.Field != own.Number ? v : v with
            {
                Name = v.Name == OwnValueName(own.Source) ? OwnValueName(name) : v.Name,
                // With a division in it that was not there before, whole numbers would hide most of the result.
                IsReformatted = made.Divides != own.Formula!.Divides && v.Show == PivotShow.Plain, Format = made.Divides != own.Formula.Divides && v.Show == PivotShow.Plain ? OwnFormat(source, new PivotAsk(-1) { Own = name }, fields) : v.Format,
            }).ToList();
            return c.With(s with { Fields = fields, Values = values });
        }));
    }

    private static PivotField OwnField(PivotCase known, string name) => known.Setup.Fields.FirstOrDefault(f => f.Formula is not null && string.Equals(f.Source, name, StringComparison.OrdinalIgnoreCase)) ?? throw new EditRefusedException("pivot.noField", name);

    /// <summary>Takes a calculated field away, out of the table as well.</summary>
    public PivotDone RemovePivotField(PivotTable table, string name)
    {
        using var note = Note(table.Sheet, table.Full, () => new RemovePivotFieldStep(name));
        var known = Understand(table);
        var own = OwnField(known, name);
        if (known.Setup.Fields.FirstOrDefault(f => f != own && Uses(known.Setup, f, own.Source)) is { } other)
        {
            throw new EditRefusedException("pivot.fieldUsed", own.Source, other.Source);
        }
        if (known.Setup.Values.All(v => v.Field == own.Number))
        {
            throw new EditRefusedException("pivot.fieldOnly", own.Source);
        }
        return Arrange("undo.pivotFieldRemove", table, plan => plan with { Values = [.. plan.Values.Where(v => !string.Equals(v.Own, own.Source, StringComparison.OrdinalIgnoreCase))] }, new PivotChange(c => c) { Gone = new HashSet<int> { own.Number } });
    }
}
