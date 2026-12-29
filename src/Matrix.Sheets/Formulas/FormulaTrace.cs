// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Runtime.CompilerServices;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Formulas;

/// <summary>Cells a formula reads.</summary>
/// <param name="Sheet">Where they are.</param>
/// <param name="Area">Which.</param>
/// <param name="Name">What the formula calls them: a name or a table; null when it says the address.</param>
public sealed record TraceSource(Sheet Sheet, Area Area, string? Name = null);

/// <summary>Where a number comes from, and what is worked out from it: one step at a time, as one follows it from cell to cell.</summary>
public static class FormulaTrace
{
    /// <summary>More places than this no list shows.</summary>
    public const int MostSources = 200;

    private const int MostNames = 20;

    /// <summary>
    /// The cells a formula reads, in the order in which it names them, each once. Places that are worked out (INDIRECT, OFFSET) are where they are now. What it takes from
    /// other workbooks is not among them; <paramref name="elsewhere"/> says that there is such.
    /// </summary>
    public static IReadOnlyList<TraceSource> Sources(Workbook book, Sheet sheet, int row, int col, out bool elsewhere)
    {
        var found = new List<TraceSource>();
        var outside = false;
        if (OwnerOf(sheet, row, col) is { Tree: { } tree } f)
        {
            var eval = new Eval(book, sheet, f.Row, f.Col);
            // A name says the same wherever it stands: names that are made of names would be gone through millions of times otherwise.
            var names = new HashSet<DefinedName>(ReferenceEqualityComparer.Instance);
            if (f is { Kind: FormulaKind.DataTable, ArrayArea: { } results })
            {
                // Each result of a "what if" table has a formula and a value, or two, of its own.
                foreach (var at in DataTables.HeadOf(f, results, row, col))
                {
                    Add(sheet, Area.Of(at.Row, at.Col), null);
                }
            }
            Walk(tree, null, 0, []);

            void Add(Sheet s, Area a, string? name)
            {
                if (found.Count < MostSources && !found.Exists(x => x.Sheet == s && x.Area == a))
                {
                    found.Add(new TraceSource(s, a, name));
                }
            }

            void Reached(Node node, string? name)
            {
                try
                {
                    foreach (var (s, a) in eval.Run(node, true).Ref?.Areas ?? [])
                    {
                        Add(s, a, name);
                    }
                }
                catch (Exception e) when (e is InsufficientExecutionStackException or FormulaLimitException)
                {
                    // Then only this one is left out.
                }
            }

            void Walk(Node node, string? name, int depth, HashSet<string> own)
            {
                if (!RuntimeHelpers.TryEnsureSufficientExecutionStack() || found.Count >= MostSources)
                {
                    return;
                }
                // A sum of hundreds of cells is as many levels deep, all of them to the left.
                if (node is BinaryNode { Op: not (Op.Range or Op.Intersect) } chain)
                {
                    var open = new Stack<Node>();
                    Node first = chain;
                    while (first is BinaryNode { Op: not (Op.Range or Op.Intersect) } next)
                    {
                        open.Push(next.Right);
                        first = next.Left;
                    }
                    Walk(first, name, depth, own);
                    while (open.TryPop(out var right))
                    {
                        Walk(right, name, depth, own);
                    }
                    return;
                }
                switch (node)
                {
                    case AreaNode { Sheet.Book: not null } or NameNode { Sheet.Book: not null }:
                        outside = true;
                        break;
                    case AreaNode or BinaryNode or SpillNode:
                        Reached(node, name);
                        break;
                    case TableNode t:
                        Reached(t, name ?? (t.Table.Length > 0 ? t.Table : null));
                        break;
                    case NameNode n when n.Sheet is null && own.Contains(n.Name):
                        break;
                    case NameNode n:
                        if (book.FindName(n.Name, n.Sheet is null ? sheet : book.FindSheet(n.Sheet.Name)) is not { } known)
                        {
                            Reached(n, n.Name);
                        }
                        else if (known.Tree is { } meant && depth < MostNames && names.Add(known))
                        {
                            Walk(meant, name ?? n.Name, depth + 1, []);
                        }
                        break;
                    case ParenNode p:
                        Walk(p.Arg, name, depth, own);
                        break;
                    case UnaryNode u:
                        Walk(u.Arg, name, depth, own);
                        break;
                    case PercentNode p:
                        Walk(p.Arg, name, depth, own);
                        break;
                    case SingleNode s:
                        Walk(s.Arg, name, depth, own);
                        break;
                    case CallNode c:
                        if (c.Name is "INDIRECT" or "OFFSET")
                        {
                            Reached(c, name);
                        }
                        if (c.Name is "LET" or "LAMBDA")
                        {
                            own = new HashSet<string>(own.Concat(c.Args.OfType<NameNode>().Where(a => a.Sheet is null).Select(a => a.Name)), StringComparer.OrdinalIgnoreCase);
                        }
                        else if (c.Function is null && c.Sheet is null && !own.Contains(c.Name) && book.FindName(c.Name, sheet) is { Tree: { } body } called && depth < MostNames && names.Add(called))
                        {
                            Walk(body, name ?? c.Name, depth + 1, []);
                        }
                        outside |= c.Sheet?.Book is not null;
                        foreach (var a in c.Args)
                        {
                            Walk(a, name, depth, own);
                        }
                        break;
                    case InvokeNode i:
                        Walk(i.Target, name, depth, own);
                        foreach (var a in i.Args)
                        {
                            Walk(a, name, depth, own);
                        }
                        break;
                }
            }
        }
        elsewhere = outside;
        return found;
    }

    /// <summary>The formula whose result a cell shows: its own, or that of one that fills several cells.</summary>
    internal static Formula? OwnerOf(Sheet sheet, int row, int col) => sheet.Cells.Get(row, col)?.Formula ?? sheet.Spills.GetValueOrDefault(Sheet.Key(row, col));

    /// <summary>The cells with formulas that read this one, sheet by sheet, from the top; and how many there are when there are more.</summary>
    public static (IReadOnlyList<(Sheet Sheet, int Row, int Col)> First, int Count) Users(Workbook book, Sheet sheet, int row, int col, int most, Func<Sheet, int, int, bool>? leaveOut = null)
    {
        var all = book.Calculator.UsersOf(sheet, row, col).Where(f => f.Sheet is not null && leaveOut?.Invoke(f.Sheet, f.Row, f.Col) != true).ToList();
        var order = book.Sheets.Select((s, i) => (s, i)).ToDictionary(x => x.s, x => x.i);
        return ([.. all.Select(f => (Sheet: f.Sheet!, f.Row, f.Col)).OrderBy(x => order.GetValueOrDefault(x.Sheet)).ThenBy(x => x.Row).ThenBy(x => x.Col).Take(most)], all.Count);
    }

    /// <summary>
    /// Where an error comes from: from cell to cell back to the first one that has it although nothing it reads has one. Null when that is the cell itself.
    /// </summary>
    /// <param name="stop">Cells one must not look into: their formulas are hidden. The way ends there.</param>
    public static (Sheet Sheet, int Row, int Col)? OriginOfError(Workbook book, Sheet sheet, int row, int col, Func<Sheet, int, int, bool>? stop = null)
    {
        const int MostSteps = 2000, MostCells = 200_000;
        var seen = new HashSet<(Sheet, int, int)> { (sheet, row, col) };
        var at = (Sheet: sheet, Row: row, Col: col);
        for (var step = 0; step < MostSteps && stop?.Invoke(at.Sheet, at.Row, at.Col) != true; step++)
        {
            (Sheet Sheet, int Row, int Col)? next = null;
            foreach (var source in Sources(book, at.Sheet, at.Row, at.Col, out _))
            {
                foreach (var (r, c, v) in book.Calculator.ValuesIn(source.Sheet, source.Area).Take(MostCells))
                {
                    if (v.IsError && seen.Add((source.Sheet, r, c)))
                    {
                        next = (source.Sheet, r, c);
                        break;
                    }
                }
                if (next is not null)
                {
                    break;
                }
            }
            if (next is not { } found)
            {
                break;
            }
            at = found;
        }
        return at == (sheet, row, col) ? null : at;
    }

    /// <summary>
    /// The cells that hold a number of their own and that a result depends on, the nearest first: what could be changed for the result to become another one.
    /// </summary>
    public static IReadOnlyList<(Sheet Sheet, int Row, int Col)> Inputs(Workbook book, Sheet sheet, int row, int col, int most, Func<Sheet, int, int, bool>? stop = null)
    {
        const int MostCells = 5000, FewCells = 60;
        var found = new List<(Sheet, int, int)>();
        var seen = new HashSet<(Sheet, int, int)> { (sheet, row, col) };
        var open = new Queue<(Sheet Sheet, int Row, int Col)>([(sheet, row, col)]);
        while (open.TryDequeue(out var at) && found.Count < most && seen.Count < MostCells)
        {
            if (stop?.Invoke(at.Sheet, at.Row, at.Col) == true)
            {
                continue;
            }
            // Of a long list no single number is what one would turn.
            foreach (var source in Sources(book, at.Sheet, at.Row, at.Col, out _).Where(s => s.Area.Count <= FewCells))
            {
                for (var r = source.Area.Row1; r <= source.Area.Row2; r++)
                {
                    for (var c = source.Area.Col1; c <= source.Area.Col2; c++)
                    {
                        if (!seen.Add((source.Sheet, r, c)))
                        {
                            continue;
                        }
                        if (OwnerOf(source.Sheet, r, c) is not null)
                        {
                            open.Enqueue((source.Sheet, r, c));
                        }
                        else if (source.Sheet.Cells.Get(r, c)?.Constant.IsNumber == true && found.Count < most)
                        {
                            found.Add((source.Sheet, r, c));
                        }
                    }
                }
            }
        }
        return found;
    }

    /// <summary>How many formulas use each of the names, in cells and in other names. A name of one sheet and one of the workbook can be called the same.</summary>
    public static IReadOnlyDictionary<DefinedName, int> UsesOfNames(Workbook book, Func<Sheet, int, int, bool>? leaveOut = null)
    {
        var count = new Dictionary<DefinedName, int>(ReferenceEqualityComparer.Instance);
        // Formulas filled down share their tree: each is looked through once.
        var known = new Dictionary<Node, string[]>(ReferenceEqualityComparer.Instance);
        void Look(Node tree, Sheet? home)
        {
            if (!known.TryGetValue(tree, out var names))
            {
                var all = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                NamesIn(tree, [], (name, spec) => all.Add(spec is null ? name : spec.Book is null ? spec.Name + "!" + name : ""));
                known[tree] = names = [.. all.Where(n => n.Length > 0)];
            }
            foreach (var name in names)
            {
                var mark = name.LastIndexOf('!');
                if (book.FindName(name[(mark + 1)..], mark < 0 ? home : book.FindSheet(name[..mark])) is { } meant)
                {
                    count[meant] = count.GetValueOrDefault(meant) + 1;
                }
            }
        }
        if (book.Names.Count == 0)
        {
            return count;
        }
        foreach (var s in book.Sheets.Where(s => s.IsWorksheet))
        {
            foreach (var (r, c, cell) in s.Cells.In(Area.Whole))
            {
                if (cell.Formula?.Tree is { } tree && leaveOut?.Invoke(s, r, c) != true)
                {
                    Look(tree, s);
                }
            }
        }
        foreach (var n in book.Names.Where(n => n.Tree is not null))
        {
            Look(n.Tree!, n.Scope);
        }
        return count;
    }

    /// <summary>Tells the names in a formula, except those LET and LAMBDA give themselves.</summary>
    internal static void NamesIn(Node node, HashSet<string> own, Action<string, SheetSpec?> tell)
    {
        while (node is BinaryNode b)
        {
            NamesIn(b.Right, own, tell);
            node = b.Left;
        }
        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
        {
            return;
        }
        switch (node)
        {
            case NameNode n when n.Sheet is not null || !own.Contains(n.Name):
                tell(n.Name, n.Sheet);
                break;
            case ParenNode p:
                NamesIn(p.Arg, own, tell);
                break;
            case UnaryNode u:
                NamesIn(u.Arg, own, tell);
                break;
            case PercentNode p:
                NamesIn(p.Arg, own, tell);
                break;
            case SingleNode s:
                NamesIn(s.Arg, own, tell);
                break;
            case SpillNode s:
                NamesIn(s.Arg, own, tell);
                break;
            case InvokeNode i:
                NamesIn(i.Target, own, tell);
                foreach (var a in i.Args)
                {
                    NamesIn(a, own, tell);
                }
                break;
            case CallNode c:
                if (c.Name is "LET" or "LAMBDA")
                {
                    own = new HashSet<string>(own, StringComparer.OrdinalIgnoreCase);
                    own.UnionWith(OwnNames(c));
                }
                else if (c.Function is null && (c.Sheet is not null || !own.Contains(c.Name)))
                {
                    tell(c.Name, c.Sheet);
                }
                foreach (var a in c.Args)
                {
                    NamesIn(a, own, tell);
                }
                break;
        }
    }

    /// <summary>The names a LET or LAMBDA introduces.</summary>
    internal static IEnumerable<string> OwnNames(CallNode c)
    {
        for (var i = 0; i < c.Args.Count - 1; i += c.Name == "LET" ? 2 : 1)
        {
            if (c.Args[i] is NameNode { Sheet: null } n)
            {
                yield return n.Name;
            }
        }
    }
}
