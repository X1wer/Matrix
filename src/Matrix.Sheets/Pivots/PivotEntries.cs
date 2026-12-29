// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Pivots;

/// <summary>Brings the list of a field's items up to date with the data: new ones get a place, those that are gone stay out of sight.</summary>
internal static class PivotEntries
{
    /// <param name="field">The field as it was; <see cref="PivotField.Entries"/> may be empty when it is new.</param>
    /// <param name="column">Its column with the new data; the items it had keep their numbers.</param>
    /// <param name="group">The months or years of the new data, for a field with days put together.</param>
    /// <returns>The new items, and for each old place the new one (-1 for those that are gone).</returns>
    public static (IReadOnlyList<PivotEntry> Entries, int[] Moved) Update(PivotField field, PivotColumn column, PivotGroup? group, IComparer<CellValue> order, CultureInfo culture)
    {
        var old = field.Entries;
        var numbers = new int[old.Count];
        IComparer<int> by;
        List<int> all;
        bool[]? used = null;
        if (group is null)
        {
            used = column.Used();
            foreach (var e in old.Where(e => e.Calculated))
            {
                // No row has it, but it is worked out from others.
                used[e.Item] = true;
            }
            all = [.. Enumerable.Range(0, column.Items.Count).Where(i => used[i])];
            var items = ItemOrder(NamedOrder([.. column.Items.Select(i => i.Value)], order, culture), culture);
            by = Comparer<int>.Create((x, y) => items.Compare(column.Items[x], column.Items[y]));
            for (var i = 0; i < old.Count; i++)
            {
                numbers[i] = old[i].Item;
            }
        }
        else if (group.ByHand)
        {
            // Groups keep their numbers; those of new items follow them.
            used = Used(column, group);
            // What the copy of the data lists has to be listed here as well, even if no row has it.
            all = [.. Enumerable.Range(0, group.Items.Count)];
            var items = ItemOrder(order, culture);
            by = Comparer<int>.Create((x, y) => items.Compare(group.Items[x], group.Items[y]));
            for (var i = 0; i < old.Count; i++)
            {
                numbers[i] = old[i].Item;
            }
        }
        else
        {
            all = [.. Enumerable.Range(0, group.Items.Count)];
            by = Comparer<int>.Default;
            var names = field.Group is null ? null : group.Items.Select((n, i) => (n, i)).Skip(1).SkipLast(1).ToDictionary(p => p.n, p => p.i);
            for (var i = 0; i < old.Count; i++)
            {
                var item = old[i].Item;
                // The first and the last one are for the days before and after; the years between may be others now.
                numbers[i] = field.Group is not { } before ? item : item == 0 ? 0 : item == before.Items.Count - 1 ? group.Items.Count - 1 : names!.GetValueOrDefault(before.Items[item], -1);
            }
        }
        var entries = new List<PivotEntry>();
        var chosen = field.HidesNew && old.Any(e => e.Hidden);
        for (var i = 0; i < old.Count; i++)
        {
            if (numbers[i] >= 0)
            {
                // One that goes while only chosen ones are shown would be a new one like any other, should it come back.
                var gone = used is not null && !used[numbers[i]];
                entries.Add(old[i] with { Item = numbers[i], Missing = gone, Hidden = old[i].Hidden || gone && chosen });
            }
        }
        var known = entries.Select(e => e.Item).ToHashSet();
        var rises = InOrder(entries, by, 1);
        var falls = !rises && field.Order == PivotOrder.Descending && field.Sort is null && InOrder(entries, by, -1);
        if (entries.Count == 0)
        {
            falls = field.Order == PivotOrder.Descending && field.Sort is null;
            rises = !falls;
        }
        var hide = field.HidesNew && entries.Any(e => e.Hidden);
        PivotEntry Fresh(int i) => new(i) { Hidden = hide, Missing = used is not null && !used[i] };
        var fresh = all.Where(i => !known.Contains(i)).Order(by).ToList();
        if (rises || falls)
        {
            // Two lists in the same order put together.
            var joined = new List<PivotEntry>(entries.Count + fresh.Count);
            var next = 0;
            if (falls)
            {
                fresh.Reverse();
            }
            foreach (var i in fresh)
            {
                while (next < entries.Count && (rises ? 1 : -1) * by.Compare(entries[next].Item, i) < 0)
                {
                    joined.Add(entries[next++]);
                }
                joined.Add(Fresh(i));
            }
            joined.AddRange(entries.Skip(next));
            entries = joined;
        }
        else
        {
            entries.AddRange(fresh.Select(i => Fresh(i)));
        }
        var place = new Dictionary<int, int>();
        for (var i = 0; i < entries.Count; i++)
        {
            place[entries[i].Item] = i;
        }
        return (entries, [.. numbers.Select(n => n < 0 ? -1 : place.GetValueOrDefault(n, -1))]);
    }

    /// <summary>Which groups put together by hand have anything in them that some row has.</summary>
    internal static bool[] Used(PivotColumn column, PivotGroup group)
    {
        var used = new bool[group.Items.Count];
        var items = column.Used();
        for (var i = 0; i < items.Length && i < group.Parts!.Count; i++)
        {
            used[group.Parts[i]] |= items[i];
        }
        return used;
    }

    private static bool InOrder(List<PivotEntry> entries, IComparer<int> by, int way)
    {
        for (var i = 1; i < entries.Count; i++)
        {
            if (way * by.Compare(entries[i - 1].Item, entries[i].Item) > 0)
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>
    /// The order of items in a pivot table of Excel: numbers, texts, true and false, errors by their names, days, and what is empty; from the largest to the smallest it is the very same backwards.
    /// </summary>
    /// <param name="order">That of two of the same kind.</param>
    internal static IComparer<PivotItem> ItemOrder(IComparer<CellValue> order, CultureInfo culture)
    {
        static int Kind(PivotItem i) => i.Value.IsEmpty ? 5 : i.IsDate ? 4 : i.Value.IsError ? 3 : i.Value.IsBool ? 2 : i.Value.IsText ? 1 : 0;
        string Name(PivotItem i) => Errors.Name(i.Value.Error, culture.TwoLetterISOLanguageName == "hu");
        return Comparer<PivotItem>.Create((x, y) => Kind(x) is var kind && kind != Kind(y) ? kind - Kind(y) : kind == 3 ? string.Compare(Name(x), Name(y), StringComparison.CurrentCulture) : order.Compare(x.Value, y.Value));
    }

    /// <summary>January comes before April, and Monday before Friday, when a column holds nothing but such names.</summary>
    internal static IComparer<CellValue> NamedOrder(IReadOnlyList<CellValue> values, IComparer<CellValue> usual, CultureInfo culture)
    {
        var texts = values.Where(v => v.IsText).Select(v => v.Text.Trim()).Distinct(StringComparer.CurrentCultureIgnoreCase).ToList();
        if (texts.Count is < 2 or > 12)
        {
            return usual;
        }
        foreach (var c in new[] { culture, CultureInfo.GetCultureInfo("hu-HU"), CultureInfo.GetCultureInfo("en-US") })
        {
            var f = c.DateTimeFormat;
            var first = (int)f.FirstDayOfWeek;
            foreach (var list in new[] { f.MonthNames, f.AbbreviatedMonthNames, [.. f.DayNames.Skip(first), .. f.DayNames.Take(first)], [.. f.AbbreviatedDayNames.Skip(first), .. f.AbbreviatedDayNames.Take(first)] })
            {
                int At(string text) => Array.FindIndex(list, n => n.Length > 0 && string.Equals(n.TrimEnd('.'), text.TrimEnd('.'), StringComparison.CurrentCultureIgnoreCase));
                if (texts.All(t => At(t) >= 0))
                {
                    return Comparer<CellValue>.Create((x, y) => x.IsText && y.IsText ? At(x.Text.Trim()).CompareTo(At(y.Text.Trim())) : usual.Compare(x, y));
                }
            }
        }
        return usual;
    }

    /// <summary>The order of a sort: numbers, texts, true and false, errors, nothing.</summary>
    internal static IComparer<CellValue> UsualOrder(Workbook book)
    {
        var eval = new Eval(book, book.Sheets[0], 0, 0);
        return Comparer<CellValue>.Create((x, y) => FunctionTable.SortOrder(eval, x, y, false));
    }
}
