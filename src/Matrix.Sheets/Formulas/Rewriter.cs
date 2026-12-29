// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Editing;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Formulas;

/// <summary>Where a formula stands: a relative reference means something only together with this.</summary>
public readonly record struct Host(Sheet? Sheet, int Row, int Col);

/// <summary>Rebuilds formulas with some of their parts changed. What does not change stays the same object.</summary>
public static class Rewriter
{
    /// <summary>Asks for every node, from the leaves up, what should stand in its place (the same node: no change).</summary>
    public static Node Rewrite(Node node, Func<Node, Node> f)
    {
        IReadOnlyList<Node> List(IReadOnlyList<Node> args)
        {
            Node[]? changed = null;
            for (var i = 0; i < args.Count; i++)
            {
                var a = Rewrite(args[i], f);
                if (!ReferenceEquals(a, args[i]))
                {
                    changed ??= [.. args];
                    changed[i] = a;
                }
            }
            return changed ?? args;
        }
        Node One(Node arg, Func<Node, Node> make)
        {
            var a = Rewrite(arg, f);
            return ReferenceEquals(a, arg) ? node : make(a);
        }
        var result = node switch
        {
            ParenNode p => One(p.Arg, a => new ParenNode(a)),
            UnaryNode u => One(u.Arg, a => new UnaryNode(u.Op, a)),
            PercentNode p => One(p.Arg, a => new PercentNode(a)),
            SpillNode s => One(s.Arg, a => new SpillNode(a)),
            SingleNode s => One(s.Arg, a => new SingleNode(a)),
            BinaryNode b => (Rewrite(b.Left, f), Rewrite(b.Right, f)) is var (l, r) && ReferenceEquals(l, b.Left) && ReferenceEquals(r, b.Right) ? b : new BinaryNode(b.Op, l, r),
            CallNode c => List(c.Args) is var args && ReferenceEquals(args, c.Args) ? c : c with { Args = args },
            InvokeNode i => (Rewrite(i.Target, f), List(i.Args)) is var (t, args) && ReferenceEquals(t, i.Target) && ReferenceEquals(args, i.Args) ? i : new InvokeNode(t, args),
            PlaceNode p => p with { Col = p.Col is null ? null : Rewrite(p.Col, f), Row = Rewrite(p.Row, f), LastRow = p.LastRow is null ? null : Rewrite(p.LastRow, f) },
            OnSheetNode o => new OnSheetNode(Rewrite(o.Sheet, f), Rewrite(o.Area, f)),
            _ => node,
        };
        return f(result);
    }

    /// <summary>
    /// The formula for a new place, still meaning the same cells, those that moved included. The map says where the
    /// cells of an area are now (null: they are gone).
    /// </summary>
    /// <param name="tree">The formula.</param>
    /// <param name="book">The workbook.</param>
    /// <param name="from">Where it stood.</param>
    /// <param name="to">Where it stands now.</param>
    /// <param name="map">Where cells have gone.</param>
    /// <param name="over">For cells of several sheets (January:March!B4): the sheet whose cells tell where all of them have gone; null when they stay as they are written.</param>
    public static Node Follow(Node tree, Workbook book, Host from, Host to, Func<Sheet, Area, (Sheet Sheet, Area Area)?> map, Func<SheetSpec, Sheet?>? over = null) => Rewrite(tree, node =>
    {
        if (node is not AreaNode a || a.Sheet?.IsDeleted == true)
        {
            return node;
        }
        if (a.At(from.Row, from.Col) is not { } area)
        {
            return from == to ? node : new ErrorNode(ErrorCode.Ref);
        }
        var target = a.Sheet is null ? from.Sheet : a.Sheet is { Book: null, Last: null } ? book.FindSheet(a.Sheet.Name) : a.Sheet is { Book: null } span ? over?.Invoke(span) : null;
        var spec = a.Sheet;
        var now = area;
        if (target is not null)
        {
            if (map(target, area) is not { } moved)
            {
                return new ErrorNode(ErrorCode.Ref);
            }
            now = moved.Area;
            spec = a.Sheet is not null ? moved.Sheet == target ? a.Sheet : new SheetSpec(moved.Sheet.Name) : moved.Sheet == to.Sheet ? null : new SheetSpec(moved.Sheet.Name);
        }
        if (now == area && spec == a.Sheet && from.Row == to.Row && from.Col == to.Col)
        {
            return node;
        }
        // The corners may have been written in any order.
        bool swapRows = a.Row1.At(from.Row) > a.Row2.At(from.Row), swapCols = a.Col1.At(from.Col) > a.Col2.At(from.Col);
        var abs = (swapRows ? a.Row2.Abs : a.Row1.Abs, swapCols ? a.Col2.Abs : a.Col1.Abs, swapRows ? a.Row1.Abs : a.Row2.Abs, swapCols ? a.Col1.Abs : a.Col2.Abs);
        var result = AreaNode.From(spec, now, a.Shape, abs, to.Row, to.Col);
        return result == a ? node : result;
    });

    /// <summary>
    /// Gives a name another name wherever it is meant; what LET and LAMBDA call the same is not. Refused where one of theirs is called like the new one: the formula would
    /// mean that then.
    /// </summary>
    internal static Node RenameNames(Node tree, Func<string, SheetSpec?, bool> isMeant, string now)
    {
        return Walk(tree, []);

        Node Walk(Node node, HashSet<string> own)
        {
            if (node is BinaryNode)
            {
                var chain = new Stack<BinaryNode>();
                while (node is BinaryNode b)
                {
                    chain.Push(b);
                    node = b.Left;
                }
                node = Walk(node, own);
                while (chain.TryPop(out var b))
                {
                    var right = Walk(b.Right, own);
                    node = ReferenceEquals(node, b.Left) && ReferenceEquals(right, b.Right) ? b : new BinaryNode(b.Op, node, right);
                }
                return node;
            }
            Node One(Node arg, Func<Node, Node> make) => Walk(arg, own) is var a && ReferenceEquals(a, arg) ? node : make(a);
            IReadOnlyList<Node> List(IReadOnlyList<Node> args)
            {
                var changed = args.Select(a => Walk(a, own)).ToList();
                return changed.SequenceEqual(args, ReferenceEqualityComparer.Instance) ? args : changed;
            }
            bool Is(string name, SheetSpec? spec) => !(spec is null && own.Contains(name)) && isMeant(name, spec) && (spec is null && own.Contains(now) ? throw new EditRefusedException("refused.nameTaken", now) : true);
            switch (node)
            {
                case NameNode n:
                    return Is(n.Name, n.Sheet) ? n with { Name = now } : n;
                case ParenNode p:
                    return One(p.Arg, a => new ParenNode(a));
                case UnaryNode u:
                    return One(u.Arg, a => new UnaryNode(u.Op, a));
                case PercentNode p:
                    return One(p.Arg, a => new PercentNode(a));
                case SpillNode s:
                    return One(s.Arg, a => new SpillNode(a));
                case SingleNode s:
                    return One(s.Arg, a => new SingleNode(a));
                case InvokeNode i:
                    return (Walk(i.Target, own), List(i.Args)) is var (target, args) && ReferenceEquals(target, i.Target) && ReferenceEquals(args, i.Args) ? i : new InvokeNode(target, args);
                case CallNode c:
                    if (c.Name is "LET" or "LAMBDA")
                    {
                        own = new HashSet<string>(own, StringComparer.OrdinalIgnoreCase);
                        own.UnionWith(FormulaTrace.OwnNames(c));
                    }
                    var called = c.Function is null && Is(c.Name, c.Sheet) ? c with { Name = now } : c;
                    return List(c.Args) is var all && ReferenceEquals(all, c.Args) ? called : called with { Args = all };
                default:
                    return node;
            }
        }
    }

    /// <summary>How many levels a formula has. This alone may be asked of one that is too deep for the rest.</summary>
    internal static int Height(Node tree)
    {
        var most = 0;
        var open = new Stack<(Node Node, int Level)>([(tree, 1)]);
        while (open.TryPop(out var next))
        {
            var (node, level) = (next.Node, next.Level + 1);
            most = Math.Max(most, next.Level);
            void Add(Node? n)
            {
                if (n is not null)
                {
                    open.Push((n, level));
                }
            }
            switch (node)
            {
                case ParenNode p:
                    Add(p.Arg);
                    break;
                case UnaryNode u:
                    Add(u.Arg);
                    break;
                case PercentNode p:
                    Add(p.Arg);
                    break;
                case SpillNode s:
                    Add(s.Arg);
                    break;
                case SingleNode s:
                    Add(s.Arg);
                    break;
                case BinaryNode b:
                    Add(b.Left);
                    Add(b.Right);
                    break;
                case CallNode c:
                    foreach (var a in c.Args)
                    {
                        Add(a);
                    }
                    break;
                case InvokeNode i:
                    Add(i.Target);
                    foreach (var a in i.Args)
                    {
                        Add(a);
                    }
                    break;
                case PlaceNode p:
                    Add(p.Col);
                    Add(p.Row);
                    Add(p.LastRow);
                    break;
                case OnSheetNode o:
                    Add(o.Sheet);
                    Add(o.Area);
                    break;
            }
        }
        return most;
    }

    public static bool Any(Node node, Func<Node, bool> test) => test(node) || node switch
    {
        ParenNode p => Any(p.Arg, test),
        UnaryNode u => Any(u.Arg, test),
        PercentNode p => Any(p.Arg, test),
        SpillNode s => Any(s.Arg, test),
        SingleNode s => Any(s.Arg, test),
        BinaryNode b => Any(b.Left, test) || Any(b.Right, test),
        CallNode c => c.Args.Any(a => Any(a, test)),
        InvokeNode i => Any(i.Target, test) || i.Args.Any(a => Any(a, test)),
        PlaceNode p => p.Col is not null && Any(p.Col, test) || Any(p.Row, test) || p.LastRow is not null && Any(p.LastRow, test),
        OnSheetNode o => Any(o.Sheet, test) || Any(o.Area, test),
        _ => false,
    };
}

/// <summary>Decides how a typed formula works: most give one value, some fill as many cells as they need.</summary>
public static class Typed
{
    /// <summary>Reads what the user typed (with the "=" sign); throws <see cref="FormulaException"/>.</summary>
    public static Formula Read(Workbook book, Sheet sheet, string text, FormulaSyntax syntax, int row, int col)
    {
        var body = text.StartsWith('=') ? text[1..] : text;
        var tree = GivenFunctions.In(Parser.Parse(syntax.File ? body : TrimSigns.Spelled(body, syntax), syntax, row, col), name => book.FindName(name, sheet) is not null || book.FindTable(name) is not null, syntax.Hungarian);
        Rewriter.Any(tree, n => n is CallNode { Function: { } f } c && (c.Args.Count < f.Min || c.Args.Count > f.Max) ? throw new FormulaException("wrong number of arguments", 0, f) : false);
        // Other workbooks may have any name (Excel looks for them when it opens the file), but a number stands for one the file has: with another one Excel takes all of it for damaged.
        Rewriter.Any(tree, n => (n switch { AreaNode a => a.Sheet, NameNode m => m.Sheet, CallNode c => c.Sheet, _ => null })?.Book is { } mark && mark.Length > 2 && mark.AsSpan(1, mark.Length - 2).IndexOfAnyExceptInRange('0', '9') < 0 && book.Others.Of(mark) is null ? throw new FormulaException("no such workbook", 0) { Key = "Typing_OtherBook", Args = [mark.Trim('[', ']')] } : false);
        ExcelRules.Check(tree);
        // A text written with a "+" or "-" at the start is a formula too, when it can be read as one.
        return new Formula(tree, null, NeedsArray(book, sheet, tree, row, col) ? FormulaKind.Dynamic : FormulaKind.Normal);
    }

    public static bool NeedsArray(Workbook book, Sheet sheet, Node tree, int row, int col)
    {
        var need = false;
        var many = Many(tree, false, []);
        return need || many;

        // Whether a part can give several values; "need" is set where they meet something made for one.
        bool Many(Node node, bool array, HashSet<string> manyNames)
        {
            bool Single(bool m)
            {
                need |= m && !array;
                return m;
            }
            switch (node)
            {
                case AreaNode a:
                    return a.At(row, col) is { IsSingle: false };
                case ArrayNode a:
                    return a.Values.Length > 1;
                case TableNode t:
                    return book.Resolve(t, sheet, row, col) is { IsSingle: false };
                case NameNode n:
                    return manyNames.Contains(n.Name) || (book.FindName(n.Name, sheet)?.Tree is { } tree2 ? tree2 is not (AreaNode or NumberNode or TextNode or BoolNode) || Many(tree2, true, []) : book.FindTable(n.Name) is not null);
                case SpillNode:
                    return true;
                case SingleNode:
                    return false;
                case ParenNode p:
                    return Many(p.Arg, array, manyNames);
                case UnaryNode u:
                    return Single(Many(u.Arg, array, manyNames));
                case PercentNode p:
                    return Single(Many(p.Arg, array, manyNames));
                case BinaryNode { Op: Op.Range or Op.Union or Op.Intersect } b:
                    Many(b.Left, array, manyNames);
                    Many(b.Right, array, manyNames);
                    return true;
                case BinaryNode b:
                    return Single(Many(b.Left, array, manyNames) | Many(b.Right, array, manyNames));
                case InvokeNode:
                    return true;
                case CallNode c when c.Function is { } f:
                    return Call(c, f, array, manyNames);
                case CallNode c:
                    foreach (var a in c.Args)
                    {
                        Many(a, array, manyNames);
                    }
                    // A LAMBDA with a name; a function this program does not know is taken for a simple one.
                    return book.FindName(c.Name, sheet) is not null || manyNames.Contains(c.Name);
                default:
                    return false;
            }
        }

        bool Call(CallNode c, FunctionInfo f, bool array, HashSet<string> manyNames)
        {
            if (f.Name == "LET")
            {
                var names = new HashSet<string>(manyNames, StringComparer.OrdinalIgnoreCase);
                for (var i = 0; i + 1 < c.Args.Count; i += 2)
                {
                    if (Many(c.Args[i + 1], array, names) && c.Args[i] is NameNode n)
                    {
                        names.Add(n.Name);
                    }
                }
                return Many(c.Args[^1], array, names);
            }
            if (f.Name == "LAMBDA")
            {
                return true;
            }
            var result = f.ReturnsArray;
            for (var i = 0; i < c.Args.Count; i++)
            {
                var kind = f.Body is null && f.Name is "ISREF" or "ISFORMULA" or "FORMULATEXT" ? 'r' : f.Kind(i);
                var many = Many(c.Args[i], array || kind == 'a', manyNames) && !(f.TakesFirst && c.Args[i] is AreaNode or TableNode);
                if (many && kind is not ('r' or 'a'))
                {
                    need |= !array;
                    result = true;
                }
            }
            bool Zero(int i) => i < c.Args.Count && c.Args[i] is MissingNode or NumberNode { Value: 0 };
            switch (f.Name)
            {
                case "INDEX":
                    // With one number a whole row comes out of a list with several columns.
                    return result || Zero(1) || Zero(2) || c.Args.Count == 2 && (c.Args[0] is CallNode { Function.ReturnsArray: true } || c.Args[0] is ArrayNode { Values: var v } && v.GetLength(0) > 1 && v.GetLength(1) > 1);
                case "OFFSET":
                    return result || (c.Args.Count <= 3 ? Many(c.Args[0], true, manyNames) : !(c.Args[3] is NumberNode { Value: 1 } && (c.Args.Count < 5 || c.Args[4] is NumberNode { Value: 1 })));
                case "INDIRECT":
                    return result || c.Args[0] is not TextNode t || t.Value.Contains(':');
                case "XLOOKUP":
                    return result || !(c.Args[2] is AreaNode a && a.At(row, col) is { } x && (x.Cols == 1 || x.Rows == 1) && c.Args[1] is AreaNode k && k.At(row, col) is { } y && y.Rows == x.Rows && y.Cols == x.Cols);
                case "ROW" or "COLUMN":
                    // SUM(ROW(A1:A9)) adds up nine numbers, though SUM asks for no more than one.
                    var places = c.Args.Count > 0 && Many(c.Args[0], true, manyNames) && !(c.Args[0] is AreaNode one && one.At(row, col) is { } its && (f.Name == "ROW" ? its.Rows : its.Cols) == 1);
                    need |= places && !array;
                    return result || places;
                case "SUMIF" or "SUMIFS" or "COUNTIF" or "COUNTIFS" or "AVERAGEIF" or "AVERAGEIFS" or "MAXIFS" or "MINIFS":
                    // The condition may be a whole range: then there is a result for each item.
                    for (var i = 1; i < c.Args.Count; i++)
                    {
                        if (f.Kind(i) == 'a' && Many(c.Args[i], true, manyNames))
                        {
                            need |= !array && c.Args[i] is not ArrayNode;
                            result = true;
                        }
                    }
                    return result;
                case "FILTERXML":
                    // Excel counts it among the functions that give one value: in a plain formula even SUM gets no more than the first of them.
                    need |= !array;
                    return true;
                case "TRANSPOSE" or "MMULT" or "MINVERSE":
                    return true;
                case "REDUCE":
                    return Many(c.Args[0], true, manyNames) || c.Args[^1] is CallNode { Name: "LAMBDA", Args: [.., var body] } && Many(body, true, manyNames);
                default:
                    return result;
            }
        }
    }
}
