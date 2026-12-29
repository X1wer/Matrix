// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Macros;

/// <summary>The functions only macros have, besides all those of the cells, and what no macro may use.</summary>
internal static class MacroFunctions
{
    /// <summary>By name, in both languages.</summary>
    public static readonly IReadOnlyList<FunctionInfo> All =
    [
        // The number of the last row (column) of an area with something in it; 0 when it is empty.
        new("LASTROW", "UTOLSÓSOR", 1, 1, "r", FunctionCategory.Lookup, (e, a) => Last(e, a[0], (row, _) => row)),
        new("LASTCOLUMN", "UTOLSÓOSZLOP", 1, 1, "r", FunctionCategory.Lookup, (e, a) => Last(e, a[0], (_, col) => col)),
        new("SHEETNAMES", "LAPNEVEK", 0, 0, "", FunctionCategory.Information, (e, _) => ArrayVal.Column([.. e.Book.Sheets.Where(s => s.IsWorksheet).Select(s => (CellValue)s.Name)])),
        new("SHEETNAME", "LAPNEVE", 0, 0, "", FunctionCategory.Information, (e, _) => e.Sheet.Name),
        new("HASSHEET", "VANLAP", 1, 1, "s", FunctionCategory.Information, (e, a) => e.Book.FindSheet(a[0].Single.Text) is not null),
    ];

    private static readonly Dictionary<string, FunctionInfo> ByName = All.SelectMany(f => new[] { (MacroWords.Fold(f.Name), f), (MacroWords.Fold(f.Hungarian), f) }).ToDictionary(x => x.Item1, x => x.f);

    public static FunctionInfo? Find(string name) => ByName.GetValueOrDefault(MacroWords.Fold(name));

    private static Val Last(Eval e, Val v, Func<int, int, int> which)
    {
        if (v.Ref is not { } r)
        {
            return ErrorCode.Value;
        }
        var last = 0;
        foreach (var (sheet, area) in r.Areas)
        {
            foreach (var (row, col, _) in e.Book.Calculator.ValuesIn(sheet, area.Intersect(sheet.UsedArea) ?? Area.Of(area.Row1, area.Col1)))
            {
                last = Math.Max(last, which(row, col) + 1);
            }
        }
        return last;
    }
}

/// <summary>
/// The fence around macros. What a macro works out or writes into a cell may only use the open workbook: no other file, no
/// address, no program. The functions of this program reach nothing else in the first place; but a formula stays in the
/// workbook, and another program may do more with it than this one.
/// </summary>
internal static class MacroFence
{
    /// <summary>Functions of other programs that reach out of the workbook, or make a link that does.</summary>
    private static readonly HashSet<string> Out = new(StringComparer.OrdinalIgnoreCase)
    {
        "WEBSERVICE", "WEBSZOLGÁLTATÁS", "IMAGE", "KÉP", "FILTERXML", "XMLSZŰRÉS", "RTD", "VIA", "DDE", "CALL", "REGISTER", "REGISTER.ID", "KÜLSŐ.AZONOSÍTÓ", "HYPERLINK", "HIPERHIVATKOZÁS", "SQL.REQUEST", "SQL.KÉRÉS",
        "STOCKHISTORY", "TRANSLATE", "DETECTLANGUAGE", "COPILOT", "PY", "EXEC", "FOPEN", "FILES", "EVALUATE", "GET.CELL", "GET.WORKBOOK", "RUN", "CUBEKPIMEMBER", "CUBEMEMBER", "CUBEMEMBERPROPERTY", "CUBERANKEDMEMBER", "CUBESET", "CUBESETCOUNT", "CUBEVALUE",
    };

    /// <summary>What in a formula leads out of the workbook; null when nothing does.</summary>
    /// <param name="tree">The formula.</param>
    /// <param name="book">The workbook, for the names in it.</param>
    /// <param name="home">The sheet it is meant for.</param>
    /// <param name="variables">Names that are no names of the workbook, whatever is defined there.</param>
    public static MacroBarrier? Find(Node tree, Workbook book, Sheet? home, Func<string, bool> variables)
    {
        var known = Harmless.GetValue(book, _ => new Known());
        if (!ReferenceEquals(known.Of, book.Names))
        {
            known.Names.Clear();
            known.Of = book.Names;
        }
        var seen = new HashSet<(DefinedName, Sheet?)>(SameName.Instance);
        // A name may mean a formula of its own, one that calls out among them, and so may the names in that.
        var open = new Queue<(Node Tree, Sheet? Home, Func<string, bool> Variables, string? Through)>([(tree, home, variables, null)]);
        while (open.TryDequeue(out var next))
        {
            // Before it is known where the macro is going to run, the names of every sheet are looked at.
            List<DefinedName> Defined(string name, SheetSpec? on)
            {
                var place = on is null ? next.Home : book.FindSheet(on.Name);
                return place is not null ? book.FindName(name, place) is { } one ? [one] : [] : [.. book.FindNames(name)];
            }
            string? Later(string name, List<DefinedName> all)
            {
                foreach (var defined in all.Where(n => !known.Names.Contains((n, next.Home)) && seen.Add((n, next.Home))))
                {
                    if (defined.Tree is not { } inner)
                    {
                        return "macro.nameUnknown";
                    }
                    open.Enqueue((inner, defined.Scope ?? next.Home, _ => false, next.Through ?? name));
                }
                return null;
            }
            var bound = BoundCalls(next.Tree);
            (string Key, string What)? found = null;
            Rewriter.Any(next.Tree, node =>
            {
                found = (node switch { AreaNode a => a.Sheet, NameNode n => n.Sheet, PlaceNode p => p.Sheet, CallNode c => c.Sheet, _ => null }) is { IsDeleted: false } sheet && Beyond(sheet, book, next.Home is not null) is { } beyond ? beyond : node switch
                {
                    NameNode n when n.Sheet is not null || !next.Variables(n.Name) => Later(n.Name, Defined(n.Name, n.Sheet)) is { } key ? (key, n.Name) : null,
                    CallNode c when Out.Contains(c.Name) || Out.Contains(c.Function?.Name ?? "") || c.Name.StartsWith("CUBE", StringComparison.OrdinalIgnoreCase) => ("macro.outside", c.Function?.Hungarian ?? c.Name),
                    // Given on by its name alone it does the same.
                    FunctionNode f when Out.Contains(f.Function.Name) => ("macro.outside", f.Function.Hungarian),
                    CallNode { Function: null } c when !next.Variables(c.Name) => Defined(c.Name, null) is { Count: > 0 } all ? Later(c.Name, all) is { } key ? (key, c.Name) : null : bound.Contains(c) ? null : ("macro.functionUnknown", c.Name),
                    _ => null,
                };
                return found is not null;
            });
            if (found is var (why, what))
            {
                return next.Through is { } through ? new MacroBarrier(why, through, what) : new MacroBarrier(why, what);
            }
        }
        // A file may have thousands of names, one made of the other: they are gone through once, not for every line of a macro.
        known.Names.UnionWith(seen);
        return null;
    }

    private sealed class Known
    {
        public IReadOnlyList<DefinedName>? Of { get; set; }

        public HashSet<(DefinedName, Sheet?)> Names { get; } = new(SameName.Instance);
    }

    /// <summary>The very same name: comparing what they stand for would go through whole formulas.</summary>
    private sealed class SameName : IEqualityComparer<(DefinedName Name, Sheet? Home)>
    {
        public static readonly SameName Instance = new();

        public bool Equals((DefinedName Name, Sheet? Home) a, (DefinedName Name, Sheet? Home) b) => ReferenceEquals(a.Name, b.Name) && ReferenceEquals(a.Home, b.Home);

        public int GetHashCode((DefinedName Name, Sheet? Home) x) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(x.Name);
    }

    /// <summary>The names of a workbook that lead nowhere, as long as it has the same ones.</summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Workbook, Known> Harmless = [];

    /// <summary>
    /// Another workbook, or a sheet that is not there: to another program "other.xlsx!name" is a way into a file, and
    /// "'\\\\server\\file.xlsx'!name" one to somewhere else. What no sheet can be called is found out before the macro has made its sheets.
    /// </summary>
    private static (string Key, string What)? Beyond(SheetSpec sheet, Workbook book, bool isNow)
    {
        if (sheet.Book is { } other)
        {
            return ("macro.otherBook", other);
        }
        foreach (var name in sheet.Last is { } last ? [sheet.Name, last] : (string[])[sheet.Name])
        {
            if (name.Length > 0 && (name.Length > 31 || name.IndexOfAny([':', '\\', '/', '?', '*', '[', ']', '|']) >= 0 || isNow && book.FindSheet(name) is null))
            {
                return ("refused.macroSheet", name);
            }
        }
        return null;
    }

    /// <summary>The calls of functions that LET and LAMBDA have given a name to, each only where that name holds.</summary>
    private static HashSet<CallNode> BoundCalls(Node tree)
    {
        var calls = new HashSet<CallNode>(ReferenceEqualityComparer.Instance);
        Rewriter.Any(tree, node =>
        {
            if (node is CallNode { Name: "LET" or "LAMBDA" } c && NamesOf(c).ToHashSet(StringComparer.OrdinalIgnoreCase) is { Count: > 0 } names)
            {
                WorkGuard.Tick(64);
                Rewriter.Any(c, inner =>
                {
                    // A name that is also one of a function, in whatever language and with or without its accents, would be that function when it is read again.
                    if (inner is CallNode { Function: null, Sheet: null } call && names.Contains(call.Name) && FunctionTable.Find(call.Name, true) is null)
                    {
                        calls.Add(call);
                    }
                    return false;
                });
            }
            return false;
        });
        return calls;
    }

    private static IEnumerable<string> NamesOf(CallNode c)
    {
        for (var i = 0; i < c.Args.Count - 1; i += c.Name == "LET" ? 2 : 1)
        {
            if (c.Args[i] is NameNode { Sheet: null } n)
            {
                yield return n.Name;
            }
        }
    }

    /// <summary>The names LET and LAMBDA give to something in a formula.</summary>
    public static IReadOnlySet<string> BoundIn(Node tree)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Rewriter.Any(tree, node =>
        {
            if (node is CallNode { Name: "LET" or "LAMBDA" } c)
            {
                names.UnionWith(NamesOf(c));
            }
            return false;
        });
        return names;
    }
}

/// <summary>What a macro may not do, and what in it would.</summary>
/// <param name="Key">The message.</param>
/// <param name="What">The function, the file or the name.</param>
/// <param name="Inner">When a name of the workbook stands for it: what is in that.</param>
internal sealed record MacroBarrier(string Key, string What, string? Inner = null);
