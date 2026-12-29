// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Runtime.CompilerServices;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Formulas;

/// <summary>What there is to say about a step besides its result.</summary>
public enum StepNote { None, BranchTrue, BranchFalse, NoError, InsteadOfError, Unknown }

/// <summary>One part of a formula worked out.</summary>
/// <param name="Text">The formula before the step, without the "=" sign.</param>
/// <param name="Start">Where the part begins in it.</param>
/// <param name="Length">How long it is.</param>
/// <param name="Part">The part.</param>
/// <param name="Result">What it gives, as it stands in the formula from now on.</param>
public sealed record FormulaStep(string Text, int Start, int Length, string Part, string Result)
{
    public StepNote Note { get; init; }

    /// <summary>The function of this step.</summary>
    public FunctionInfo? Function { get; init; }

    /// <summary>The one cell this step only looks at.</summary>
    public (Sheet Sheet, int Row, int Col)? Cell { get; init; }

    public bool IsError { get; init; }
}

/// <summary>
/// A formula worked out the way one would do it on paper: a part at a time, from the inside out, each replaced by what it gives. What an IF does not need is not worked out. The
/// parts are given to the same machine that works out the cell, so that in the end its result stands there.
/// </summary>
public sealed class FormulaSteps
{
    /// <summary>Longer ones end with everything that is left in one step.</summary>
    public const int MostSteps = 300;

    private readonly Workbook _book;
    private readonly Sheet _sheet;
    private readonly int _row;
    private readonly int _col;
    private readonly bool _array;
    private readonly FormulaSyntax _syntax;
    private readonly List<FormulaStep> _steps = [];
    private Node _tree;

    /// <summary>For the formula whose result the cell shows; there has to be one that can be read.</summary>
    public FormulaSteps(Workbook book, Sheet sheet, int row, int col)
    {
        var f = FormulaTrace.OwnerOf(sheet, row, col) is { Tree: not null } known ? known : throw new ArgumentException("no formula", nameof(row));
        (_book, _sheet, _row, _col, _tree) = (book, sheet, f.Row, f.Col, f.Tree!);
        _array = f.Kind != FormulaKind.Normal;
        _syntax = book.Syntax;
        Formula = Printer.Print(_tree, _syntax, _row, _col);
    }

    /// <summary>The whole formula, without the "=" sign.</summary>
    public string Formula { get; }

    /// <summary>The steps made so far.</summary>
    public IReadOnlyList<FormulaStep> Steps => _steps;

    public bool IsDone { get; private set; }

    /// <summary>What stands there now.</summary>
    public string Text => Printer.Print(_tree, _syntax, _row, _col);

    /// <summary>What the formula gives; only at the end.</summary>
    public CellValue Result
    {
        get
        {
            var e = new Eval(_book, _sheet, _row, _col);
            var v = e.Run(_tree, _array);
            var one = _array ? e.ToArray(v)[0, 0] : e.One(v);
            return one.IsEmpty ? 0.0 : one;
        }
    }

    /// <summary>Makes all of the steps.</summary>
    public FormulaSteps All()
    {
        while (Next())
        {
        }
        return this;
    }

    /// <summary>Makes the next step; false when nothing is left to be worked out.</summary>
    public bool Next()
    {
        if (IsDone)
        {
            return false;
        }
        WorkGuard.Tick(64);
        var part = _steps.Count >= MostSteps - 1 ? IsFinal(_tree, Cells.None) ? null : new Part(_tree, _array, Cells.None) : Find(_tree, _array, Cells.None);
        if (part is null)
        {
            IsDone = true;
            return false;
        }
        var (text, start, length) = Printer.Print(_tree, _syntax, _row, _col, part.Node);
        var (now, note) = Worked(part);
        _tree = Replace(_tree, part.Node, now);
        _steps.Add(new FormulaStep(text, start, length, text.Substring(start, length), Printer.Print(now, _syntax, _row, _col))
        {
            Note = note,
            Function = (part.Node as CallNode)?.Function,
            Cell = part.Node is AreaNode or NameNode or TableNode && Reference(part.Node) is { IsSingle: true } r ? (r.Sheet, r.Area.Row1, r.Area.Col1) : null,
            IsError = now is ErrorNode or KnownNode { Value: { IsSingle: true, Single.IsError: true } },
        });
        return true;
    }

    /// <param name="Node">What is worked out next.</param>
    /// <param name="Array">Ranges are worked with cell by cell there.</param>
    /// <param name="Stay">Which cells may stay cells there.</param>
    private sealed record Part(Node Node, bool Array, Cells Stay);

    /// <summary>Cells that need not be looked at before they are used: none, a row or a table of them (they are worked with one by one), or all (a function takes them as they are).</summary>
    private enum Cells { None, Many, All }

    private RefVal? Reference(Node node)
    {
        try
        {
            return new Eval(_book, _sheet, _row, _col).Run(node, true).Ref;
        }
        catch (Exception e) when (e is InsufficientExecutionStackException or FormulaLimitException)
        {
            return null;
        }
    }

    /// <summary>Nothing is to be worked out there.</summary>
    private static bool IsFinal(Node node, Cells stay) => node switch
    {
        NumberNode or TextNode or BoolNode or ErrorNode or MissingNode or ArrayNode => true,
        UnaryNode { Arg: NumberNode } or PercentNode { Arg: NumberNode } => true,
        KnownNode k => stay != Cells.None || k.Value.Ref is null,
        AreaNode a when a.Sheet?.Book is null => stay == Cells.All || stay == Cells.Many && a.Shape != AreaShape.Cell,
        TableNode t => stay == Cells.All || stay == Cells.Many && t.Items != TableItems.ThisRow,
        ParenNode p => IsFinal(p.Arg, stay),
        _ => false,
    };

    /// <summary>The first part that can be worked out; null when there is none.</summary>
    private static Part? Find(Node node, bool array, Cells stay)
    {
        if (IsFinal(node, stay))
        {
            return null;
        }
        var whole = new Part(node, array, stay);
        var operands = array ? Cells.Many : Cells.None;
        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
        {
            return whole;
        }
        switch (node)
        {
            case ParenNode p:
                return Find(p.Arg, array, stay) ?? whole;
            case UnaryNode u:
                return Find(u.Arg, array, operands) ?? whole;
            case PercentNode p:
                return Find(p.Arg, array, operands) ?? whole;
            case BinaryNode { Op: Op.Range or Op.Union or Op.Intersect }:
                return whole;
            case BinaryNode b:
            {
                // Hundreds of sums in a row are as many levels deep, all of them to the left: the innermost comes first.
                var chain = new Stack<BinaryNode>([b]);
                while (chain.Peek().Left is BinaryNode { Op: not (Op.Range or Op.Union or Op.Intersect) } left)
                {
                    chain.Push(left);
                }
                var inner = chain.Pop();
                return Find(inner.Left, array, operands) ?? Find(inner.Right, array, operands) ?? new Part(inner, array, ReferenceEquals(inner, b) ? stay : operands);
            }
            case CallNode c:
                return InCall(c, array) ?? whole;
            default:
                return whole;
        }
    }

    private static Part? InCall(CallNode c, bool array)
    {
        if (c.Function is not { } f || c.Args.Count < f.Min || c.Args.Count > f.Max || c.Args.Any(HasOwnNames))
        {
            return null;
        }
        switch (c.Name)
        {
            // Of these only what they look at first; the branch that counts takes their place then.
            case "IF" or "IFERROR" or "IFNA" or "CHOOSE":
                return Find(c.Args[0], array, array ? Cells.Many : Cells.None);
            case "IFS" or "SWITCH" or "LET" or "LAMBDA" or "ISREF" or "FORMULATEXT" or "ISFORMULA" or "INDIRECT" or "OFFSET" or "CELL":
                return null;
        }
        for (var i = 0; i < c.Args.Count; i++)
        {
            var kind = f.Kind(i);
            if (Find(c.Args[i], array || kind == 'a', kind is 'r' or 'a' || f.TakesFirst ? Cells.All : array ? Cells.Many : Cells.None) is { } part)
            {
                return part;
            }
        }
        return null;
    }

    /// <summary>With names of its own in it a part can only be worked out as a whole.</summary>
    private static bool HasOwnNames(Node node) => Rewriter.Any(node, n => n is CallNode { Name: "LET" or "LAMBDA" } or InvokeNode);

    private (Node Now, StepNote Note) Worked(Part part)
    {
        var e = new Eval(_book, _sheet, _row, _col);
        try
        {
            if (part.Node is ParenNode p)
            {
                // Only the brackets are left.
                return (Of(e, e.Run(p.Arg, part.Array), part), StepNote.None);
            }
            if (part.Node is CallNode { Name: "IF" or "IFERROR" or "IFNA" or "CHOOSE" } c && c.Args.Count >= c.Function!.Min && !HasOwnNames(c) && e.Run(c.Args[0], part.Array) is var first && !first.IsListed && (first.IsSingle || first.Ref is { IsSingle: true } || !part.Array && first.Array is null))
            {
                var one = e.One(first);
                switch (c.Name)
                {
                    case "IF" when Eval.ToBool(one) is { IsError: false } test:
                        var branch = test.Bool ? c.Args[1] : c.Args.Count > 2 ? c.Args[2] : new BoolNode(false);
                        return (branch is MissingNode ? new NumberNode(0) : branch, test.Bool ? StepNote.BranchTrue : StepNote.BranchFalse);
                    case "IFERROR" or "IFNA":
                        var wrong = one.IsError && (c.Name == "IFERROR" || one.Error == ErrorCode.NA);
                        return (wrong ? c.Args[1] is MissingNode ? new NumberNode(0) : c.Args[1] : new KnownNode(one), wrong ? StepNote.InsteadOfError : StepNote.NoError);
                    case "CHOOSE" when e.ToNumber(one) is { IsNumber: true, Number: >= 1 } n && n.Number < c.Args.Count:
                        var chosen = c.Args[(int)n.Number];
                        return (chosen is MissingNode ? new NumberNode(0) : chosen, StepNote.None);
                }
            }
            var v = e.Run(part.Node, part.Array);
            return (Of(e, v, part), e.Unsupported ? StepNote.Unknown : StepNote.None);
        }
        catch (InsufficientExecutionStackException)
        {
            return (new ErrorNode(ErrorCode.Num), StepNote.None);
        }
        catch (Exception x) when (x is FormulaLimitException || WorkGuard.IsStop(x))
        {
            return (new ErrorNode(ErrorCode.Num), StepNote.None);
        }
    }

    private static KnownNode Of(Eval e, Val v, Part part)
    {
        if (part.Stay == Cells.All || v.IsSingle || v.Lambda is not null)
        {
            return new KnownNode(v);
        }
        if (v.Ref is { IsSingle: true })
        {
            // One cell is a value, not a list of one.
            return new KnownNode(e.One(v));
        }
        // Where one value is wanted a range means the cell in the formula's own row or column.
        return new KnownNode(part.Array || v.Array is not null ? v.Ref is { IsSimple: false } ? v : e.ToArray(v) : e.One(v));
    }

    /// <summary>Puts something in the place of one part: of that very object.</summary>
    private static Node Replace(Node node, Node part, Node now)
    {
        if (ReferenceEquals(node, part))
        {
            return now;
        }
        if (node is BinaryNode)
        {
            var chain = new Stack<BinaryNode>();
            var left = node;
            while (left is BinaryNode b && !ReferenceEquals(b, part))
            {
                chain.Push(b);
                left = b.Left;
            }
            left = Replace(left, part, now);
            while (chain.TryPop(out var b))
            {
                var right = Replace(b.Right, part, now);
                left = ReferenceEquals(left, b.Left) && ReferenceEquals(right, b.Right) ? b : new BinaryNode(b.Op, left, right);
            }
            return left;
        }
        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
        {
            return node;
        }
        Node One(Node arg, Func<Node, Node> make) => Replace(arg, part, now) is var a && ReferenceEquals(a, arg) ? node : make(a);
        IReadOnlyList<Node> List(IReadOnlyList<Node> args)
        {
            for (var i = 0; i < args.Count; i++)
            {
                if (Replace(args[i], part, now) is var a && !ReferenceEquals(a, args[i]))
                {
                    return [.. args.Take(i), a, .. args.Skip(i + 1)];
                }
            }
            return args;
        }
        switch (node)
        {
            case ParenNode p:
                // (5) is 5; brackets around what is still to be worked out stay.
                return One(p.Arg, a => IsFinal(a, Cells.All) ? a : new ParenNode(a));
            case UnaryNode u:
                return One(u.Arg, a => new UnaryNode(u.Op, a));
            case PercentNode p:
                return One(p.Arg, a => new PercentNode(a));
            case CallNode c:
                return List(c.Args) is var args && ReferenceEquals(args, c.Args) ? c : c with { Args = args };
            default:
                return node;
        }
    }
}
