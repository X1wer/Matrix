// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Common.Forms;
using Matrix.Sheets.Forms;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Editing;

/// <summary>
/// Tables that refer to each other. Whatever is done to the workbook, one place looks after it (<see cref="KeepRelations"/>):
/// what others refer to cannot get lost, another name of it reaches those who refer to it, and the rules of the columns hold.
/// </summary>
public sealed partial class Editor
{
    /// <summary>What the user should be told once the edit is finished.</summary>
    private (string Key, object[] Args)? _toSay;

    // ---- Making and changing ----

    /// <summary>
    /// From now on a column of a table refers to a column of another one. Its cells get the list of what there is to choose
    /// from, in place of any other check they had: a check of the kind Excel has, so the list is there in Excel as well.
    /// </summary>
    /// <param name="child">The table that refers.</param>
    /// <param name="childColumn">Its column.</param>
    /// <param name="parent">The table that is referred to; it may be the same one.</param>
    /// <param name="parentColumn">The column each of its rows is known by.</param>
    /// <param name="protects">What is referred to cannot be deleted.</param>
    /// <param name="problemTitle">Said when something else is typed.</param>
    /// <param name="problem">The same in full.</param>
    public void SetLink(TableInfo child, int childColumn, TableInfo parent, int parentColumn, bool protects = true, string problemTitle = "", string problem = "")
    {
        var relations = Book.Relations;
        var link = new TableLink(Relations.KeyOf(child, childColumn), Relations.KeyOf(parent, parentColumn)) { Protects = protects };
        if (link.From.Is(link.To))
        {
            throw new EditRefusedException("refused.linkSelf");
        }
        if (relations.From(parent, parentColumn) is { } back && back.Child.Part == parent.Part && back.Parent.Part == child.Part && back.ParentColumn == childColumn)
        {
            throw new EditRefusedException("refused.linkBack", OneLine(parent.Name), OneLine(child.Name));
        }
        if (relations.Repeated(parent, parentColumn, 1) is [var twice, ..])
        {
            throw new EditRefusedException("refused.linkTwice", OneLine(parent.Columns[parentColumn]), OneLine(ShownKey(relations.Keys(parent, parentColumn), twice)));
        }
        if (child.IsQuery)
        {
            CheckTable(child);
        }
        var cells = ColumnArea(child, childColumn);
        CheckCells(child.Sheet, cells, false);
        var check = Write(child.Sheet, new CheckDraft(CheckKind.List) { First = SourceText(parent, parentColumn), ProblemTitle = problemTitle, Problem = problem }, new CellPos(cells.Row1, cells.Col1), null);
        Do("undo.relation", child.Sheet, cells, () =>
        {
            HomePart(child.Sheet);
            PutRelations(relations.All.With(link));
            var edit = new CheckEdit(Book, child.Sheet);
            edit.Put(check, [cells]);
            edit.Save();
        });
    }

    /// <summary>What is referred to can (or cannot) be deleted from now on.</summary>
    public void SetLinkProtection(TableLink link, bool protects)
    {
        if (link.Protects != protects && Live(link) is { } live)
        {
            Do("undo.relation", live.Child.Sheet, ColumnArea(live.Child, live.ChildColumn), () => PutRelations(Book.Relations.All.With(link with { Protects = protects })));
        }
    }

    /// <summary>The tables have nothing to do with each other any more; what stands in them stays, only the list to choose from goes.</summary>
    public void RemoveLink(TableLink link)
    {
        if (Live(link) is not { } live)
        {
            return;
        }
        var (sheet, cells) = (live.Child.Sheet, ColumnArea(live.Child, live.ChildColumn));
        var source = SourceOf(live);
        if (source is not null)
        {
            CheckCells(sheet, cells, false);
        }
        Do("undo.relationDelete", sheet, cells, () =>
        {
            PutRelations(Without(Book.Relations.All, link));
            if (source is not null)
            {
                var edit = new CheckEdit(Book, sheet);
                edit.Clear(cells);
                edit.Save();
            }
        });
    }

    /// <summary>What a column asks for: to be filled in, and nothing twice. What is wrong already stays and is only shown.</summary>
    public void SetColumnRule(TableInfo table, int column, bool required, bool unique)
    {
        var old = Book.Relations.RuleOf(table, column);
        var rule = new ColumnRule(Relations.KeyOf(table, column)) { IsRequired = required, IsUnique = unique };
        if ((old?.IsRequired ?? false, old?.IsUnique ?? false) == (required, unique))
        {
            return;
        }
        Do("undo.columnRule", table.Sheet, ColumnArea(table, column), () =>
        {
            HomePart(table.Sheet);
            PutRelations(Book.Relations.All.With(rule));
        });
    }

    private LiveLink? Live(TableLink link) => Book.Relations.Links.FirstOrDefault(l => l.Link.Equals(link));

    private static TableRelations Without(TableRelations all, TableLink link) => all with { Links = [.. all.Links.Where(l => !l.Equals(link))] };

    private void PutRelations(TableRelations relations)
    {
        var package = Book.Package!.Clone();
        RelationStore.Put(package, relations with { Rules = [.. relations.Rules.Where(r => !r.IsEmpty)] });
        Book.SetPackage(package);
    }

    private static string OneLine(string text) => FieldLayout.OneLine(text);

    /// <summary>The cells of a column between the header and the totals.</summary>
    public static Area ColumnArea(TableInfo table, int column) => table.DataArea with { Col1 = table.Area.Col1 + column, Col2 = table.Area.Col1 + column };

    // ---- The list to choose from ----

    private static string SourceText(TableInfo parent, int column) => "=" + Printer.SheetPrefix(new SheetSpec(parent.Sheet.Name)) + A1.AbsRange(ColumnArea(parent, column));

    /// <summary>The check that offers what a link refers to, and the cells it offers; null when the user has put something else there.</summary>
    private static (CellCheck Check, Area Cells)? SourceOf(LiveLink link)
    {
        var at = ColumnArea(link.Child, link.ChildColumn);
        if (link.Child.Sheet.Checks.At(at.Row1, at.Col1) is not { Kind: CheckKind.List, Items: null } check || check.Tree(0) is not AreaNode { Sheet: { Book: null, Last: null } or null } a || a.At(check.Origin.Row, check.Origin.Col) is not { } cells)
        {
            return null;
        }
        var named = a.Sheet?.Name ?? link.Child.Sheet.Name;
        return string.Equals(named, link.Parent.Sheet.Name, StringComparison.OrdinalIgnoreCase) && cells.Cols == 1 && cells.Col1 == link.Parent.Area.Col1 + link.ParentColumn && cells.Overlaps(link.Parent.Area) ? (check, cells) : null;
    }

    /// <summary>
    /// The lists offer all there is in the tables they come from. References mostly follow by themselves, but not when a table
    /// had only one row and gets a second one.
    /// </summary>
    private void KeepChoices()
    {
        foreach (var link in Book.Relations.Links)
        {
            if (SourceOf(link) is not { } source || source.Cells == ColumnArea(link.Parent, link.ParentColumn) || Draft(link.Child.Sheet, source.Check) is not { } draft)
            {
                continue;
            }
            var sheet = link.Child.Sheet;
            var check = Write(sheet, draft with { First = SourceText(link.Parent, link.ParentColumn) }, source.Check.Origin, null);
            var edit = new CheckEdit(Book, sheet);
            edit.Remove(IndexOf(sheet, source.Check));
            edit.Put(check, source.Check.Areas);
            edit.Save();
        }
    }

    // ---- After every edit ----

    /// <summary>A link and what has become of its two ends.</summary>
    private sealed record Kept(LiveLink Was, (TableInfo Table, int Column)? Child, (TableInfo Table, int Column)? Parent);

    private void KeepRelations(Relations.Before? before)
    {
        if (before is null)
        {
            return;
        }
        var sameTables = ReferenceEquals(before.Tables, Book.Tables);
        var relations = Book.Relations;
        var settled = false;

        (TableInfo Table, int Column)? Now(TableInfo table, int column)
        {
            if (sameTables)
            {
                return (table, column);
            }
            if (Book.Tables.FirstOrDefault(t => t.Part == table.Part) is not { } now)
            {
                return null;
            }
            var (name, id) = table.NumberedColumns[column];
            var at = ReferenceEquals(now, table) ? column : id > 0 ? Relations.IndexOf(now, id) : now.ColumnIndex(name);
            return at < 0 ? null : (now, at);
        }

        KeyColumn Keys((TableInfo Table, int Column) at)
        {
            var keys = relations.Keys(at.Table, at.Column);
            if (keys.HasFormulas && !settled)
            {
                Book.Settle();
                settled = true;
                keys = relations.Keys(at.Table, at.Column);
            }
            return keys;
        }

        // What the edit itself has taken away is wanted that way.
        var all = relations.All;
        var links = before.Links.Where(l => all.Links.Contains(l.Link)).Select(l => new Kept(l, Now(l.Child, l.ChildColumn), Now(l.Parent, l.ParentColumn))).ToList();
        var rules = before.Rules.Where(r => all.Rules.Contains(r.Rule)).Select(r => (Was: r, At: Now(r.Table, r.Column))).ToList();

        void CheckTwice()
        {
            foreach (var (was, column, at) in links.Where(l => l.Parent is not null).Select(l => (l.Was.Parent, l.Was.ParentColumn, l.Parent!.Value)).Concat(rules.Where(r => r is { Was.Rule.IsUnique: true, At: not null }).Select(r => (r.Was.Table, r.Was.Column, r.At!.Value))))
            {
                var (old, now) = (before.Of(was, column), Keys(at));
                foreach (var key in ReferenceEquals(old, now) ? old.Touched : now.All.Where(k => k.Value > 1).Select(k => k.Key))
                {
                    if (now.Count(key) > 1 && now.Count(key) > old.CountBefore(key))
                    {
                        // The one that was there before is meant, if there was one.
                        var row = ReferenceEquals(old, now) ? Enumerable.Range(now.Row1, now.Row2 - now.Row1 + 1).FirstOrDefault(r => KeyColumn.Is(now.KeyAt(r), key) && !old.Rows.ContainsKey(r), -1) : -1;
                        throw new EditRefusedException("refused.twice", OneLine(ShownKey(now, key)), OneLine(at.Table.Columns[at.Column]), (row < 0 ? now.Find(key) : row) + 1);
                    }
                }
            }
        }

        CheckTwice();
        // Another name for the same thing: those who refer to it follow, and those who refer to them.
        var followed = 0;
        var who = "";
        for (var round = 0; round <= links.Count; round++)
        {
            var again = false;
            foreach (var l in links.Where(l => l is { Child: not null, Parent: not null }))
            {
                var n = Rename(before.Of(l.Was.Parent, l.Was.ParentColumn), Keys(l.Parent!.Value), Keys(l.Child!.Value));
                if (n > 0)
                {
                    (again, followed, who, settled) = (true, followed + n, l.Child.Value.Table.Name, false);
                }
            }
            if (!again)
            {
                break;
            }
        }
        if (followed > 0)
        {
            CheckTwice();
            _toSay = ("note.linkFollowed", [followed, OneLine(who)]);
        }

        var gone = new List<TableLink>();
        foreach (var l in links)
        {
            if (l.Child is not { } child)
            {
                gone.Add(l.Was.Link);
                continue;
            }
            var old = before.Of(l.Was.Parent, l.Was.ParentColumn);
            var now = l.Parent is { } parent ? Keys(parent) : null;
            var refers = Keys(child);
            var lost = (ReferenceEquals(old, now) ? old.Touched : old.KeysBefore).Where(k => refers.Count(k) > 0 && old.CountBefore(k) > 0 && (now is null || now.Count(k) == 0)).ToList();
            if (lost.Count > 0 && l.Was.Link.Protects)
            {
                var (name, table) = (OneLine(ShownKey(refers, lost[0])), OneLine(child.Table.Name));
                throw lost.Count == 1 ? new EditRefusedException("refused.linked", name, table, refers.Count(lost[0])) : new EditRefusedException("refused.linkedMany", name, table, lost.Count - 1);
            }
            if (now is null)
            {
                gone.Add(l.Was.Link);
                _toSay = ("note.linkGone", [OneLine(l.Was.Parent.Name), OneLine(child.Table.Name)]);
            }
            else if (lost.Count > 0)
            {
                _toSay = ("note.orphans", [lost.Sum(refers.Count), OneLine(child.Table.Name)]);
            }
        }

        foreach (var (was, at) in rules)
        {
            var old = before.Of(was.Table, was.Column);
            // Sorting takes a gap from one row to another; that is no new one.
            if (was.Rule.IsRequired && at is { } place && old.Net < 0 && (ReferenceEquals(old, Keys(place)) || old.IsStale && before.Moves == relations.Moves))
            {
                foreach (var (row, (filled, empty)) in old.Rows)
                {
                    if (filled is not null && empty is null && row <= place.Table.DataArea.Row2 && Relations.IsMissing(place.Table, row, place.Column))
                    {
                        throw new EditRefusedException("refused.required", OneLine(place.Table.Columns[place.Column]));
                    }
                }
            }
        }

        if (sameTables)
        {
            return;
        }
        var names = links.Where(l => l is { Child: not null, Parent: not null }).ToDictionary(l => l.Was.Link, l => (From: Relations.KeyOf(l.Child!.Value.Table, l.Child.Value.Column), To: Relations.KeyOf(l.Parent!.Value.Table, l.Parent.Value.Column)));
        var asked = rules.ToDictionary(r => r.Was.Rule, r => r.At is { } at ? Relations.KeyOf(at.Table, at.Column) : null);
        var result = new TableRelations(
            [.. all.Links.Where(l => !gone.Contains(l)).Select(l => names.TryGetValue(l, out var n) ? l with { From = n.From, To = n.To } : l)],
            [.. all.Rules.Select(r => !asked.TryGetValue(r, out var key) ? r : key is null ? null : r with { Column = key }).OfType<ColumnRule>()]);
        if (!result.Equals(all))
        {
            PutRelations(result);
        }
        KeepChoices();
    }

    /// <summary>One thing got another name and nothing else has happened to its column: those who refer to it get the name, too.</summary>
    /// <returns>How many cells were changed.</returns>
    private int Rename(KeyColumn before, KeyColumn parent, KeyColumn child)
    {
        if (!ReferenceEquals(before, parent) || before.Rows.Where(r => !KeyColumn.Is(r.Value.Old, r.Value.New)).Take(2).ToList() is not [var (row, (old, now))] || old is null || now is null
            || parent.Count(old) != 0 || parent.Count(now) != 1 || before.CountBefore(old) == 0 || before.CountBefore(now) != 0 || child.Count(old) == 0)
        {
            return 0;
        }
        var value = parent.Sheet.Cells.Get(row, parent.Col)!.Constant;
        var cells = new List<(int Row, Cell Cell)>();
        for (var r = child.Row1; r <= child.Row2; r++)
        {
            if (child.Sheet.Cells.Get(r, child.Col) is { Formula: null } cell && KeyColumn.Is(KeyColumn.KeyOf(cell.Constant), old))
            {
                if (child.Sheet.IsProtected && Refusal(child.Sheet, Area.Of(r, child.Col)) is not null)
                {
                    return 0;
                }
                cells.Add((r, cell));
            }
        }
        foreach (var (r, cell) in cells)
        {
            Book.Put(child.Sheet, r, child.Col, new Cell(value, null, cell.Style));
        }
        return cells.Count;
    }

    /// <summary>Something that stands in a column as it is shown there.</summary>
    private string ShownKey(KeyColumn column, string key) => column.Find(key) is >= 0 and var row ? Shown(column.Sheet, row, column.Col) : key;

    // ---- Along with tables ----

    /// <summary>A table stops being one, and with it all it had to do with others.</summary>
    private void DropRelations(TableInfo table)
    {
        var relations = Book.Relations;
        var links = relations.Links.Where(l => l.Child.Part == table.Part || l.Parent.Part == table.Part).ToList();
        var rules = relations.Rules.Where(r => r.Table.Part == table.Part).ToList();
        if (links.Count == 0 && rules.Count == 0)
        {
            return;
        }
        foreach (var l in links)
        {
            if (l.Child.Part != table.Part && SourceOf(l) is not null)
            {
                // The list would go on offering cells nobody looks after.
                var edit = new CheckEdit(Book, l.Child.Sheet);
                edit.Clear(ColumnArea(l.Child, l.ChildColumn));
                edit.Save();
            }
        }
        var all = relations.All;
        PutRelations(new TableRelations([.. all.Links.Where(x => !links.Exists(l => l.Link.Equals(x)))], [.. all.Rules.Where(x => !rules.Exists(r => r.Rule.Equals(x)))]));
        if (links.Count > 0)
        {
            var other = links[0].Child.Part == table.Part ? links[0].Parent : links[0].Child;
            _toSay = ("note.linkGone", [OneLine(table.Name), OneLine(other.Name)]);
        }
    }

    /// <summary>The copy of a table refers to what the table refers to; when both were copied, the copies belong together.</summary>
    private void CopyRelations(IReadOnlyList<(TableInfo From, TableInfo To)> copies)
    {
        TableInfo? Copy(TableInfo t) => copies.FirstOrDefault(c => c.From.Part == t.Part).To;
        var relations = Book.Relations;
        var links = (from l in relations.Links let child = Copy(l.Child) where child is not null select l.Link with { Source = null, From = Relations.KeyOf(child, l.ChildColumn), To = Copy(l.Parent) is { } parent ? Relations.KeyOf(parent, l.ParentColumn) : l.Link.To }).ToList();
        var rules = (from r in relations.Rules let table = Copy(r.Table) where table is not null select r.Rule with { Source = null, Column = Relations.KeyOf(table, r.Column) }).ToList();
        if (links.Count + rules.Count > 0)
        {
            var all = relations.All;
            PutRelations(new TableRelations([.. all.Links, .. links], [.. all.Rules, .. rules]));
        }
    }
}
