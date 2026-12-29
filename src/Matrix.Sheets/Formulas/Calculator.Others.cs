// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Matrix.Common.Editing;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Formulas;

/// <summary>Formulas that read other workbooks: they are worked out with the values the file has kept of those (<see cref="OtherBook"/>).</summary>
public sealed partial class Calculator
{
    private readonly HashSet<Formula> _outside = [];

    /// <summary>So many formulas of a file are tried out, and for so long (in milliseconds), to see whether what it has kept gives the results that stand in it.</summary>
    private const int MostTried = 20_000, LongestTrial = 3000;

    /// <summary>The formulas that read other workbooks, in no order.</summary>
    internal IReadOnlyCollection<Formula> Outside
    {
        get
        {
            if (_rebuild)
            {
                Recalculate();
            }
            return _outside;
        }
    }

    /// <summary>Another number whenever one has come or gone.</summary>
    public int OutsideVersion { get; private set; }

    /// <summary>Where they stand on a sheet.</summary>
    public IEnumerable<CellPos> OutsideOn(Sheet sheet) => Outside.Where(f => f.Sheet == sheet).Select(f => new CellPos(f.Row, f.Col));

    /// <summary>Tells everything a formula asks of other workbooks; names of this one are looked through.</summary>
    internal void WishesOf(Formula f, Action<string, OtherWish> tell)
    {
        if (f is { Tree: { } tree, Sheet: { } home })
        {
            Wishes(tree, home, f.Row, f.Col, tell);
        }
    }

    /// <summary>The same for a formula that stands anywhere, in a name for example.</summary>
    internal void Wishes(Node tree, Sheet? home, int row, int col, Action<string, OtherWish> tell)
    {
        Go(tree, new HashSet<DefinedName>(ReferenceEqualityComparer.Instance));

        void Go(Node node, HashSet<DefinedName> seen)
        {
            while (node is BinaryNode chain)
            {
                Go(chain.Right, seen);
                node = chain.Left;
            }
            if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
            {
                return;
            }
            switch (node)
            {
                case AreaNode { Sheet: { Book: { } mark } spec } a:
                    if (a.At(row, col) is { } area)
                    {
                        tell(mark, new OtherWish(spec.Name, spec.Last, area));
                    }
                    break;
                case NameNode { Sheet: { Book: { } mark } spec } n:
                    tell(mark, new OtherWish(spec.Name, null, null, n.Name));
                    break;
                case NameNode n:
                    if (book.FindName(n.Name, n.Sheet is null ? home : book.FindSheet(n.Sheet.Name)) is { Tree: { } meant } name && seen.Add(name))
                    {
                        Go(meant, seen);
                    }
                    break;
                case ParenNode p: Go(p.Arg, seen); break;
                case UnaryNode u: Go(u.Arg, seen); break;
                case PercentNode p: Go(p.Arg, seen); break;
                case SingleNode s: Go(s.Arg, seen); break;
                case SpillNode s: Go(s.Arg, seen); break;
                case CallNode c:
                    if (c is { Name: "SUMIF" or "AVERAGEIF", Args: [AreaNode tested, _, AreaNode { Sheet: { Book: { } from } on } added] } && tested.At(row, col) is { } shape && added.At(row, col) is { } start)
                    {
                        // As many cells are added as are tested, however few are named.
                        tell(from, new OtherWish(on.Name, on.Last, new Area(start.Row1, start.Col1, Math.Min(A1.MaxRows - 1, start.Row1 + shape.Rows - 1), Math.Min(A1.MaxCols - 1, start.Col1 + shape.Cols - 1))));
                    }
                    if (c.Sheet?.Book is { } library)
                    {
                        tell(library, new OtherWish(c.Sheet.Name, null, null, c.Name + "()"));
                    }
                    if (c.Function is null && c.Sheet is null && book.FindName(c.Name, home) is { Tree: { } body } called && seen.Add(called))
                    {
                        Go(body, seen);
                    }
                    foreach (var a in c.Args)
                    {
                        Go(a, seen);
                    }
                    break;
                case InvokeNode i:
                    Go(i.Target, seen);
                    foreach (var a in i.Args)
                    {
                        Go(a, seen);
                    }
                    break;
            }
        }
    }

    /// <summary>
    /// After reading a file: its formulas are worked out with what it has kept, and held against the results that stand in it. Where they agree, the file has kept what they ask for, and what is not
    /// there was empty. A formula that would give another result keeps the one it has, whatever changes around it, until the other workbook is read again: the file has not kept enough then, or
    /// something this program does not do the same way.
    /// </summary>
    internal void LearnOthers()
    {
        if (book.Others.IsEmpty)
        {
            return;
        }
        List<Formula> right = [], unknown = [];
        var doubted = new HashSet<OtherBook>();
        var (tried, clock) = (0, Stopwatch.StartNew());
        var all = book.Others.All.OfType<OtherBook>().Distinct().ToList();
        all.ForEach(o => o.IsTried = true);
        try
        {
            foreach (var f in _outside.ToList())
            {
                WorkGuard.Tick();
                if (!f.HasStoredResult || ++tried > MostTried || clock.ElapsedMilliseconds > LongestTrial)
                {
                    unknown.Add(f);
                    continue;
                }
                if (GivesTheSame(f, out var isUnsupported))
                {
                    right.Add(f);
                }
                else if (f.Volatile)
                {
                    // It may be another day.
                    unknown.Add(f);
                }
                else
                {
                    (f.KeepsLast, f.CanCalculate) = (true, false);
                    if (!isUnsupported)
                    {
                        WishesOf(f, (mark, _) =>
                        {
                            if (book.Others.Of(mark) is { } other)
                            {
                                doubted.Add(other);
                            }
                        });
                    }
                }
            }
        }
        finally
        {
            all.ForEach(o => o.IsTried = false);
        }
        foreach (var f in right)
        {
            WorkGuard.Tick();
            var isEven = Rewriter.Any(f.Tree!, n => n is CallNode { Name: "SUBTOTAL" or "AGGREGATE" });
            WishesOf(f, (mark, wish) =>
            {
                if (book.Others.Of(mark) is { } other)
                {
                    other.Cover(wish);
                    if (isEven)
                    {
                        other.Even(wish);
                    }
                }
            });
        }
        foreach (var f in unknown)
        {
            // Nothing speaks against the file: it is taken at its word. Once it has been wrong, only what stands in it counts.
            WorkGuard.Tick();
            WishesOf(f, (mark, wish) =>
            {
                if (book.Others.Of(mark) is { } other && !doubted.Contains(other))
                {
                    other.Cover(wish);
                }
            });
        }
    }

    private bool GivesTheSame(Formula f, out bool isUnsupported)
    {
        isUnsupported = true;
        var e = new Eval(book, f.Sheet!, f.Row, f.Col);
        CellValue own;
        try
        {
            var v = e.Run(f.Tree!, f.Kind != FormulaKind.Normal);
            var all = f.Kind == FormulaKind.Normal ? null : e.ToArray(v);
            own = all?[0, 0] ?? e.One(v);
            if (all is not null && f.Results is { } there && Differs(all, there))
            {
                isUnsupported = e.Unsupported;
                return false;
            }
        }
        catch (Exception x) when (x is InsufficientExecutionStackException or FormulaLimitException)
        {
            return false;
        }
        own = own.IsEmpty ? 0.0 : own;
        isUnsupported = e.Unsupported;
        return !e.Unsupported && (own == f.Result || own.IsNumber && f.Result.IsNumber && Math.Abs(own.Number - f.Result.Number) <= 1e-9 * Math.Max(1, Math.Abs(f.Result.Number)));
    }

    /// <summary>Whether a list gives something else than what stands in the file, in any of its cells.</summary>
    private static bool Differs(ArrayVal own, ArrayVal there)
    {
        for (var r = 0; r < there.Rows; r++)
        {
            for (var c = 0; c < there.Cols; c++)
            {
                WorkGuard.Tick();
                var (x, y) = (own.Spread(r, c) is { IsEmpty: false } v ? v : 0.0, there[r, c] is { IsEmpty: false } w ? w : 0.0);
                if (x != y && !Files.XlsxWriter.SameValue(x, y) && !(x.IsNumber && y.IsNumber && Math.Abs(x.Number - y.Number) <= 1e-9 * Math.Max(1, Math.Abs(y.Number))))
                {
                    return true;
                }
            }
        }
        return false;
    }

    // ---- When another workbook has been read again ----

    /// <summary>What a formula showed before.</summary>
    internal sealed record Before(Formula Formula, CellValue Result, ArrayVal? Results, Area? Filled, bool CanCalculate, bool KeepsLast, bool HasStored);

    internal IReadOnlyList<Before> OthersNow() => [.. Outside.Select(f => new Before(f, f.Result, f.Results, f.Filled, f.CanCalculate, f.KeepsLast, f.HasStoredResult))];

    /// <summary>The formulas that read these are worked out with what is known now.</summary>
    internal void OthersChanged(Func<OtherBook, bool> isNew)
    {
        if (_rebuild)
        {
            // A change of the structure before it in the same step: everything is worked out after it.
            Build(dirty: true);
        }
        foreach (var f in _outside)
        {
            var (any, all) = (false, true);
            WishesOf(f, (mark, _) =>
            {
                var other = book.Others.Of(mark);
                (any, all) = (any || other is not null && isNew(other), all && other is { IsFresh: true });
            });
            if (any)
            {
                // Where the values of another one that has not been read so far did not fit, they still do not.
                f.KeepsLast &= !all;
                // Should it turn out that it cannot be worked out any more, the number it shows is still the last one that was right.
                f.HasStoredResult |= f.CanCalculate;
                MakeDirty(f);
                _changed.Enqueue((f.Sheet!, f.Row, f.Col));
            }
        }
    }

    /// <summary>Back to what stood there before, to the last digit: results only Excel can work out would not come back otherwise.</summary>
    internal void OthersBack(IReadOnlyList<Before> before)
    {
        foreach (var b in before)
        {
            var f = b.Formula;
            if (f.Sheet is null)
            {
                continue;
            }
            (f.CanCalculate, f.KeepsLast, f.HasStoredResult) = (b.CanCalculate, b.KeepsLast, b.HasStored);
            if (f.Kind != FormulaKind.Normal)
            {
                Publish(f, b.Results, b.Filled);
            }
            if (f.Result != b.Result)
            {
                Show(f, b.Result);
                _changed.Enqueue((f.Sheet, f.Row, f.Col));
            }
        }
    }
}
