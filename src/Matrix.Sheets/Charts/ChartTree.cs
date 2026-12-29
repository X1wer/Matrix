// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Charts;

/// <summary>A group or an item of a treemap or a sunburst.</summary>
public sealed class ChartBranch
{
    private readonly List<ChartBranch> _parts = [];

    internal ChartBranch(ChartBranch? parent, string name)
    {
        (Parent, Name, Place) = (parent, name, parent?._parts.Count ?? 0);
        parent?._parts.Add(this);
    }

    public ChartBranch? Parent { get; }

    public string Name { get; }

    /// <summary>Which one it is among the parts of its group.</summary>
    public int Place { get; }

    /// <summary>In the order in which they stand in the cells.</summary>
    public IReadOnlyList<ChartBranch> Parts => _parts;

    /// <summary>A number of its own: that of an item, or of a group with nothing in it at first.</summary>
    public double Own { get; internal set; }

    /// <summary>Its number together with those of its parts.</summary>
    public double Sum { get; internal set; }

    /// <summary>Which one it is, counted from 0 as Excel does: every group before its parts.</summary>
    public int Number { get; internal set; }

    /// <summary>1 for the outermost groups.</summary>
    public int Depth => Parent is null ? 0 : Parent.Depth + 1;

    /// <summary>The outermost group it belongs to, itself perhaps.</summary>
    public ChartBranch Root => Parent is null or { Parent: null } ? this : Parent.Root;

    /// <summary>Its name with those of its groups before it.</summary>
    public string Path => Parent is null or { Parent: null } ? Name : Parent.Path + " › " + Name;
}

/// <summary>Items in groups, put together from the names beside the numbers the way Excel does it (measured on 2026-12-28).</summary>
public sealed class ChartTree
{
    /// <summary>No chart reads more rows than this.</summary>
    internal const int Most = 200_000;

    private ChartTree(ChartBranch top, List<ChartBranch> all) => (Top, All, Depth) = (top, all, all.Count == 0 ? 0 : all.Max(b => b.Depth));

    /// <summary>What holds everything; it has no name.</summary>
    public ChartBranch Top { get; }

    /// <summary>Every group and item by its number.</summary>
    public IReadOnlyList<ChartBranch> All { get; }

    /// <summary>How many rows have a number that is not shown: Excel leaves it out, too, where a group has parts already.</summary>
    public int LeftOut { get; private init; }

    /// <summary>How many levels of groups and items there are.</summary>
    public int Depth { get; }

    /// <summary>
    /// A name that is missing, or the same as in the row before, goes on with the group of that row; two groups of the same name that do
    /// not follow each other are two. A number without a name of its own is that of its group, as long as the group has no parts.
    /// </summary>
    /// <param name="levels">The names, the outermost first.</param>
    /// <param name="values">The numbers; only those above zero can be seen.</param>
    internal static ChartTree Of(IReadOnlyList<IReadOnlyList<string>> levels, IReadOnlyList<double?> values)
    {
        var top = new ChartBranch(null, "");
        var path = new ChartBranch?[Math.Max(0, levels.Count - 1)];
        var left = 0;
        string At(int level, int i) => i < levels[level].Count ? levels[level][i].Trim() : "";
        for (var i = 0; i < Math.Min(values.Count, Most); i++)
        {
            var (parent, isNew) = (top, false);
            for (var l = 0; l < path.Length; l++)
            {
                var name = At(l, i);
                if (name.Length == 0 || !isNew && path[l] is { } same && same.Name == name)
                {
                    parent = !isNew && path[l] is { } known ? known : parent;
                    continue;
                }
                parent = path[l] = new ChartBranch(parent, name);
                isNew = true;
                Array.Clear(path, l + 1, path.Length - l - 1);
            }
            var own = values[i] is { } v && v > 0 && double.IsFinite(v) ? v : 0;
            var leaf = levels.Count > 0 ? At(levels.Count - 1, i) : "";
            if (leaf.Length > 0 || parent == top)
            {
                _ = new ChartBranch(parent, leaf) { Own = own };
            }
            else if (parent.Parts.Count == 0 && parent.Own == 0)
            {
                parent.Own = own;
            }
            else if (own > 0)
            {
                left++;
            }
        }
        var all = new List<ChartBranch>();
        Count(top, all);
        return new ChartTree(top, all) { LeftOut = left };
    }

    private static void Count(ChartBranch b, List<ChartBranch> all)
    {
        // No deeper than there are columns of names.
        if (b.Parent is not null)
        {
            b.Number = all.Count;
            all.Add(b);
        }
        b.Sum = b.Own;
        foreach (var p in b.Parts)
        {
            Count(p, all);
            b.Sum += p.Sum;
        }
    }

    /// <summary>The series with its groups and items in the place of the values, numbered as in the tree.</summary>
    internal static SeriesData Of(SeriesData s, ChartData data)
    {
        List<IReadOnlyList<string>> levels = [.. s.Categories.Outer.Reverse().Select(l => (IReadOnlyList<string>)[.. l.Select(v => data.Text(v, "General"))])];
        if (s.Categories.Count > 0)
        {
            levels.Add([.. s.Categories.Values.Select((v, i) => data.Text(v, s.Categories.Formats[i]))]);
        }
        if (levels.TrueForAll(l => l.All(n => n.Trim().Length == 0)))
        {
            // Nothing is called anything: they are numbered.
            levels = [[.. Enumerable.Range(1, s.Values.Count).Select(i => i.ToString(data.Culture))]];
        }
        var tree = Of(levels, s.Values);
        var format = s.Items.Values.Select((v, i) => (v, i)).FirstOrDefault(p => p.v.IsNumber) is { v.IsNumber: true, i: var known } ? s.FormatAt(known) : "General";
        return s with
        {
            Tree = tree,
            Values = [.. tree.All.Select(b => b.Sum > 0 ? b.Sum : (double?)null)],
            Items = new ChartItems([.. tree.All.Select(b => (CellValue)b.Sum)], [.. tree.All.Select(_ => format)], true),
            Passed = new HashSet<int>(),
            Categories = new ChartItems([.. tree.All.Select(b => (CellValue)b.Path)], [.. tree.All.Select(_ => "General")], true),
        };
    }
}
