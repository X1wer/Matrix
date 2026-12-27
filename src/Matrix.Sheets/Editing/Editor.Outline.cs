// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Xml.Linq;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Editing;

/// <summary>Groups of rows and columns that can be folded up.</summary>
public sealed partial class Editor
{
    /// <summary>Rows or columns alike, so that everything about groups has to be said only once.</summary>
    private readonly record struct Lines(Workbook Book, Sheet Sheet, bool Rows)
    {
        public Outline Outline => Rows ? Sheet.RowOutline : Sheet.ColumnOutline;

        public Area Of(int first, int last) => Rows ? new Area(first, 0, last, A1.MaxCols - 1) : new Area(0, first, A1.MaxRows - 1, last);

        public (int Level, bool Hidden, bool Collapsed) this[int i]
        {
            get
            {
                if (Rows)
                {
                    var p = Sheet.Cells.Props(i);
                    return (p.Outline, p.Hidden, p.Collapsed);
                }
                return Sheet.ColumnAt(i) is { } c ? (c.Outline, c.Hidden, c.Collapsed) : default;
            }
        }

        public void Put(int first, int last, Func<int, int>? level = null, bool? hidden = null, bool? collapsed = null)
        {
            if (!Rows)
            {
                Book.PutColumns(Sheet, first, last, c => (c with { Outline = level?.Invoke(c.Outline) ?? c.Outline, Hidden = hidden ?? c.Hidden }).WithCollapsed(collapsed ?? c.Collapsed));
                return;
            }
            for (var i = first; i <= last; i++)
            {
                var p = Sheet.Cells.Props(i);
                Book.PutRow(Sheet, i, (p with { Outline = level?.Invoke(p.Outline) ?? p.Outline, Hidden = hidden ?? p.Hidden }).WithCollapsed(collapsed ?? p.Collapsed));
            }
        }
    }

    /// <param name="sheet">The sheet.</param>
    /// <param name="rows">Rows, not columns.</param>
    /// <param name="folds">They are only hidden or shown.</param>
    private Lines LinesOf(Sheet sheet, bool rows, bool folds = false)
    {
        if (folds)
        {
            CheckMay(sheet, rows ? Permissions.Rows : Permissions.Columns);
        }
        else
        {
            CheckOpen(sheet);
        }
        return new Lines(Book, sheet, rows);
    }

    /// <summary>The groups a row is in, for one row after the other: there may be very many of both.</summary>
    /// <param name="groups">In the order of their first rows, as an outline gives them.</param>
    private sealed class GroupsAround(IReadOnlyList<OutlineGroup> groups)
    {
        private readonly List<OutlineGroup> _now = [];
        private int _next;

        /// <summary>To be asked from the top to the bottom only.</summary>
        public List<OutlineGroup> At(int row)
        {
            for (; _next < groups.Count && groups[_next].First <= row; _next++)
            {
                _now.Add(groups[_next]);
            }
            _now.RemoveAll(g => g.Last < row);
            return _now;
        }
    }

    /// <summary>Puts rows or columns into a group; inside another one it becomes a group within the group.</summary>
    public void Group(Sheet sheet, bool rows, int first, int last)
    {
        var lines = LinesOf(sheet, rows);
        using var note = Note(sheet, lines.Of(first, last), () => new GroupStep(rows, true));
        var deepest = lines.Outline.Groups.Where(g => g.First <= last && g.Last >= first).Select(g => g.Level).DefaultIfEmpty(0).Max();
        if (deepest >= Outline.MaxLevel)
        {
            throw new EditRefusedException("refused.outlineDeep");
        }
        Do("undo.group", sheet, lines.Of(first, last), () => lines.Put(first, last, level => level + 1));
    }

    /// <summary>Takes rows or columns out of their innermost group; what was folded up can be seen again.</summary>
    public void Ungroup(Sheet sheet, bool rows, int first, int last)
    {
        var lines = LinesOf(sheet, rows);
        using var note = Note(sheet, lines.Of(first, last), () => new GroupStep(rows, false));
        var touched = lines.Outline.Groups.Where(g => g.First <= last && g.Last >= first).ToList();
        if (touched.Count == 0)
        {
            throw new EditRefusedException("refused.noGroup");
        }
        Do("undo.ungroup", sheet, lines.Of(first, last), () =>
        {
            var hides = FilterHides(sheet, rows);
            var around = new GroupsAround(touched);
            foreach (var (from, to) in touched.Where(g => g.Level == 1).Select(g => (Math.Max(g.First, first), Math.Min(g.Last, last))))
            {
                for (var i = from; i <= to; i++)
                {
                    var line = lines[i];
                    var folded = around.At(i).Where(g => g.IsFolded).Select(g => g.Level).ToList();
                    // Hidden it stays when a group around it is folded up, or when it was not a group that hid it.
                    lines.Put(i, i, level => level - 1, hidden: line.Hidden && (folded.Count == 0 || folded.Min() < line.Level || hides(i)));
                }
            }
            ForgetMarks(lines, touched);
        });
    }

    /// <summary>A row that said "the group before me is folded up" says it only as long as there is such a group.</summary>
    private static void ForgetMarks(Lines lines, IEnumerable<OutlineGroup> before)
    {
        var now = lines.Outline.Groups.Where(g => g.IsFolded).Select(g => g.Summary).ToHashSet();
        foreach (var i in before.Select(g => g.Summary).Distinct().Where(i => lines[i].Collapsed && !now.Contains(i)))
        {
            lines.Put(i, i, collapsed: false);
        }
    }

    /// <summary>Folds a group up or out. Groups within it that were folded up themselves stay so.</summary>
    public void Fold(Sheet sheet, OutlineGroup group, bool fold)
    {
        var lines = LinesOf(sheet, group.Rows, true);
        using var note = Note(sheet, lines.Of(group.First, group.Last), () => new FoldStep(group.Rows, group.Level, fold));
        Do(fold ? "undo.fold" : "undo.unfold", sheet, lines.Of(group.First, group.Last), () =>
        {
            if (fold)
            {
                lines.Put(group.First, group.Last, hidden: true);
            }
            else
            {
                var hides = FilterHides(sheet, group.Rows);
                var inner = lines.Outline.Groups.Where(g => g.Level > group.Level && g.First >= group.First && g.Last <= group.Last && lines[g.Summary].Collapsed && !(g.Summary == group.Summary && g.Last == group.Last)).ToList();
                var around = new GroupsAround(inner);
                for (var i = group.First; i <= group.Last; i++)
                {
                    if (around.At(i).Count == 0 && lines[i].Hidden && !hides(i))
                    {
                        lines.Put(i, i, hidden: false);
                    }
                }
            }
            // At the edge of the sheet there is no row beside the group to remember it.
            if (group.Summary < group.First || group.Summary > group.Last)
            {
                lines.Put(group.Summary, group.Summary, collapsed: fold);
            }
        });
    }

    /// <summary>Shows the rows or columns up to a level: 1 leaves only what is in no group.</summary>
    public void ShowLevel(Sheet sheet, bool rows, int level)
    {
        var lines = LinesOf(sheet, rows, true);
        var groups = lines.Outline.Groups;
        using var note = Note(sheet, [], () => new FoldLevelStep(rows, level > lines.Outline.Depth ? 0 : level));
        if (groups.Count == 0)
        {
            throw new EditRefusedException("refused.noGroup");
        }
        Do(level > lines.Outline.Depth ? "undo.unfold" : "undo.fold", sheet, lines.Of(groups[0].First, groups[^1].Last), () =>
        {
            var hides = FilterHides(sheet, rows);
            foreach (var g in groups.Where(g => g.Level == 1))
            {
                for (var i = g.First; i <= g.Last; i++)
                {
                    var hidden = lines[i].Level >= level || hides(i);
                    if (lines[i].Hidden != hidden)
                    {
                        lines.Put(i, i, hidden: hidden);
                    }
                }
            }
            foreach (var at in groups.Where(g => g.Summary < g.First || g.Summary > g.Last).GroupBy(g => g.Summary))
            {
                var folded = at.Any(g => g.Level >= level);
                if (lines[at.Key].Collapsed != folded)
                {
                    lines.Put(at.Key, at.Key, collapsed: folded);
                }
            }
        });
    }

    /// <summary>Whether a filter hides a row: that is no business of the groups.</summary>
    private Func<int, bool> FilterHides(Sheet sheet, bool rows)
    {
        var tests = !rows ? [] : sheet.Filters.Select(f => (f.Area, Tests: Conditions(sheet, f.Area, f.Filter))).Where(f => f.Tests.Count > 0).ToList();
        return row => tests.Exists(f => row > f.Area.Row1 && row <= f.Area.Row2 && f.Tests.Exists(t => t.Known ? !t.Test(row) : sheet.Cells.Props(row).Hidden));
    }

    /// <summary>Says that what sums the groups of rows up stands below them, where a file says otherwise.</summary>
    private void SummaryBelow(Sheet sheet)
    {
        if (sheet.RowOutline.SummaryAfter)
        {
            return;
        }
        var properties = new XElement(sheet.Element("sheetPr")!);
        properties.Element(sheet.N + "outlinePr")!.SetAttributeValue("summaryBelow", null);
        Book.SetXml(sheet, "sheetPr", properties);
    }
}
