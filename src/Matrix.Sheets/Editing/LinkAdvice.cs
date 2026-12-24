// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Editing;

/// <summary>A link that would suit the tables as they are.</summary>
public sealed record LinkAdvice(int Column, TableInfo Parent, int ParentColumn)
{
    /// <summary>So many rows are looked at; the rest is hardly different.</summary>
    private const int Looked = 5000;

    private const int MostColumns = 100;

    /// <summary>
    /// The column of a table that looks most as if it named rows of another table: what stands in it stands there as well, and
    /// there each thing only once. Null when there is nothing like that.
    /// </summary>
    /// <param name="table">The table that would refer.</param>
    /// <param name="column">Only this column of it.</param>
    /// <param name="parent">Only to this table.</param>
    public static LinkAdvice? Best(TableInfo table, int? column = null, TableInfo? parent = null)
    {
        var book = table.Sheet.Book;
        var mine = Enumerable.Range(0, table.Columns.Count).Where(c => (column is null || c == column) && (column is not null || book.Relations.From(table, c) is null)).Take(MostColumns)
            .Select(c => (Column: c, Keys: KeysOf(table, c, out _))).Where(m => m.Keys.Count > 0).ToList();
        LinkAdvice? best = null;
        var most = 0.0;
        foreach (var other in mine.Count == 0 ? [] : book.Tables.Where(t => t.Part != table.Part && (parent is null || t.Part == parent.Part)))
        {
            for (var p = 0; p < Math.Min(other.Columns.Count, MostColumns); p++)
            {
                var theirs = KeysOf(other, p, out var repeated);
                if (repeated || theirs.Count == 0)
                {
                    continue;
                }
                foreach (var (c, keys) in mine)
                {
                    var share = keys.Count(theirs.Contains) / (double)keys.Count;
                    if (share < 0.5)
                    {
                        continue;
                    }
                    // Running numbers are found everywhere; texts and columns of the same name are no accident.
                    var worth = share + (keys.Any(k => k.Any(char.IsLetter)) ? 1 : 0) + (string.Equals(table.Columns[c].Trim(), other.Columns[p].Trim(), StringComparison.CurrentCultureIgnoreCase) ? 0.7 : 0)
                        + (IsAlike(table.Columns[c], other.Name) ? 0.7 : 0) - (p * 0.001) - (c * 0.0001);
                    // A bare number needs some other sign.
                    if (worth > most && worth >= 1.4)
                    {
                        (best, most) = (new LinkAdvice(c, other, p), worth);
                    }
                }
            }
        }
        return best;
    }

    /// <summary>"Vevő" and "Vevők", "customer" and "Customers".</summary>
    private static bool IsAlike(string column, string table) => column.Trim() is { Length: >= 3 } name && (table.StartsWith(name, StringComparison.CurrentCultureIgnoreCase) || name.StartsWith(table, StringComparison.CurrentCultureIgnoreCase) && table.Length >= 3);

    private static HashSet<string> KeysOf(TableInfo table, int column, out bool repeated)
    {
        var (keys, area) = (new HashSet<string>(StringComparer.OrdinalIgnoreCase), Editor.ColumnArea(table, column));
        repeated = false;
        for (var r = area.Row1; r <= area.Row2 && r - area.Row1 < Looked; r++)
        {
            if (KeyColumn.KeyOf(table.Sheet.ValueAt(r, area.Col1)) is { } key)
            {
                repeated |= !keys.Add(key);
            }
        }
        return keys;
    }
}

/// <summary>How far a column suits as a link to another one.</summary>
/// <param name="Filled">So many rows say something.</param>
/// <param name="Found">So many of them are in the other table.</param>
/// <param name="Lost">Some of those that are not, as they are shown.</param>
/// <param name="Repeated">Something that stands in the other table more than once; then there can be no link.</param>
public sealed record LinkReport(int Filled, int Found, IReadOnlyList<string> Lost, string? Repeated)
{
    public static LinkReport Of(Editor editor, TableInfo table, int column, TableInfo parent, int parentColumn)
    {
        var (there, seen) = (new HashSet<string>(StringComparer.OrdinalIgnoreCase), new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        string? repeated = null;
        var area = Editor.ColumnArea(parent, parentColumn);
        for (var r = area.Row1; r <= area.Row2; r++)
        {
            if (KeyColumn.KeyOf(parent.Sheet.ValueAt(r, area.Col1)) is { } key && !there.Add(key))
            {
                repeated ??= editor.Shown(parent.Sheet, r, area.Col1).Trim();
            }
        }
        var (filled, found, lost) = (0, 0, new List<string>());
        area = Editor.ColumnArea(table, column);
        for (var r = area.Row1; r <= area.Row2; r++)
        {
            if (KeyColumn.KeyOf(table.Sheet.ValueAt(r, area.Col1)) is not { } key)
            {
                continue;
            }
            filled++;
            if (there.Contains(key))
            {
                found++;
            }
            else if (lost.Count < 3 && seen.Add(key))
            {
                lost.Add(editor.Shown(table.Sheet, r, area.Col1).Trim());
            }
        }
        return new LinkReport(filled, found, lost, repeated);
    }
}
