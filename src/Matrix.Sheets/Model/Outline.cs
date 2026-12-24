// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Xml.Linq;

namespace Matrix.Sheets.Model;

/// <summary>Rows or columns next to each other that can be folded up.</summary>
/// <param name="Rows">Rows, not columns.</param>
/// <param name="Level">1 for the outermost groups.</param>
/// <param name="First">The first one of the group.</param>
/// <param name="Last">The last one.</param>
/// <param name="Summary">The row or column that stays when the group is folded up; the button stands beside it.</param>
/// <param name="IsFolded">Nothing of the group can be seen.</param>
public sealed record OutlineGroup(bool Rows, int Level, int First, int Last, int Summary, bool IsFolded);

/// <summary>
/// The groups of a sheet's rows or columns. The file only knows how deep each row is; a group is a run of rows that are
/// at least that deep. The row after it (or before it, if the sheet says so) remembers whether it is folded up.
/// </summary>
public sealed class Outline
{
    /// <summary>As deep as the file format goes.</summary>
    public const int MaxLevel = 7;

    private static readonly XAttribute[] JustCollapsed = [new("collapsed", 1)];

    private Outline(Sheet sheet, bool rows)
    {
        SummaryAfter = Sheet.Flag(sheet.Element("sheetPr")?.Element(sheet.N + "outlinePr"), rows ? "summaryBelow" : "summaryRight", true);
        var max = rows ? A1.MaxRows : A1.MaxCols;
        var groups = new List<OutlineGroup>();
        var start = Enumerable.Repeat(-1, MaxLevel + 1).ToArray();
        var hidden = new bool[MaxLevel + 1];
        var next = -1;
        void Close(int from, int last)
        {
            for (var l = from; l <= MaxLevel && start[l] >= 0; l++)
            {
                groups.Add(new OutlineGroup(rows, l, start[l], last, SummaryAfter ? Math.Min(last + 1, max - 1) : Math.Max(start[l] - 1, 0), hidden[l]));
                start[l] = -1;
            }
        }
        foreach (var (first, last, level, isHidden) in rows
            ? sheet.Cells.Rows().Where(r => r.Data.Props.Outline > 0).Select(r => (r.Row, r.Row, r.Data.Props.Outline, r.Data.Props.Hidden))
            : sheet.Columns.Where(c => c.Outline > 0).Select(c => (c.First, c.Last, c.Outline, c.Hidden)))
        {
            if (first != next)
            {
                Close(1, next - 1);
            }
            var deep = Math.Min(level, MaxLevel);
            Close(deep + 1, first - 1);
            for (var l = 1; l <= deep; l++)
            {
                if (start[l] < 0)
                {
                    (start[l], hidden[l]) = (first, true);
                }
                hidden[l] &= isHidden;
            }
            Depth = Math.Max(Depth, deep);
            next = last + 1;
        }
        Close(1, next - 1);
        Groups = [.. groups.OrderBy(g => g.First).ThenBy(g => g.Level)];
    }

    internal static Outline Of(Sheet sheet, bool rows) => new(sheet, rows);

    public IReadOnlyList<OutlineGroup> Groups { get; }

    /// <summary>The level of the innermost group; 0 when there is none.</summary>
    public int Depth { get; }

    /// <summary>What sums a group up stands below it, or to its right.</summary>
    public bool SummaryAfter { get; }

    /// <summary>The innermost group a row or column is in; failing that, the outermost one it sums up.</summary>
    public OutlineGroup? At(int index) =>
        Groups.Where(g => index >= g.First && index <= g.Last).MaxBy(g => g.Level) ?? Groups.Where(g => g.Summary == index).MinBy(g => g.Level);

    internal static bool IsCollapsed(IReadOnlyList<XAttribute>? attributes)
    {
        for (var i = 0; i < (attributes?.Count ?? 0); i++)
        {
            if (attributes![i] is { Name: { LocalName: "collapsed", NamespaceName: "" }, Value: "1" or "true" or "on" })
            {
                return true;
            }
        }
        return false;
    }

    internal static IReadOnlyList<XAttribute>? Collapsed(IReadOnlyList<XAttribute>? attributes, bool on)
    {
        var others = attributes?.Where(a => a.Name != "collapsed").ToList() ?? [];
        return others.Count == 0 ? on ? JustCollapsed : null : on ? [.. others, JustCollapsed[0]] : others;
    }
}
