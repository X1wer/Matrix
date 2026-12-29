// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Formulas;

/// <summary>
/// A formula, taken apart. Relative references hold their distance from the formula's own cell, so a formula that is
/// filled down or copied shares the same tree, and only its place differs.
/// </summary>
public abstract record Node
{
    /// <summary>
    /// Whether two trees say the same. (Comparing them with == stops at the arguments of a function, which are lists.) Formulas
    /// that are the same, line after line, then need only one tree.
    /// </summary>
    internal static bool Same(Node? a, Node? b)
    {
        // A sum of hundreds of cells is as many levels deep, all of them to the left.
        while (a is BinaryNode x && b is BinaryNode y)
        {
            if (x.Op != y.Op || !Same(x.Right, y.Right))
            {
                return false;
            }
            (a, b) = (x.Left, y.Left);
        }
        if (ReferenceEquals(a, b))
        {
            return true;
        }
        if (a is null || b is null || a.GetType() != b.GetType() || !System.Runtime.CompilerServices.RuntimeHelpers.TryEnsureSufficientExecutionStack())
        {
            return false;
        }
        return (a, b) switch
        {
            (CallNode c, CallNode d) => c.Name == d.Name && c.Function == d.Function && Same(c.Args, d.Args),
            (UnaryNode c, UnaryNode d) => c.Op == d.Op && Same(c.Arg, d.Arg),
            (PercentNode c, PercentNode d) => Same(c.Arg, d.Arg),
            (ParenNode c, ParenNode d) => Same(c.Arg, d.Arg),
            (SingleNode c, SingleNode d) => Same(c.Arg, d.Arg),
            (SpillNode c, SpillNode d) => Same(c.Arg, d.Arg),
            (InvokeNode c, InvokeNode d) => Same(c.Target, d.Target) && Same(c.Args, d.Args),
            (FunctionNode c, FunctionNode d) => ReferenceEquals(c.Function, d.Function),
            // Those without parts of their own; the others are compared by their lists and do not share.
            (NumberNode or TextNode or BoolNode or ErrorNode or MissingNode or AreaNode or NameNode or TableNode, _) => a.Equals(b),
            _ => false,
        };
    }

    private static bool Same(IReadOnlyList<Node> a, IReadOnlyList<Node> b)
    {
        if (a.Count != b.Count)
        {
            return false;
        }
        for (var i = 0; i < a.Count; i++)
        {
            if (!Same(a[i], b[i]))
            {
                return false;
            }
        }
        return true;
    }
}

public sealed record NumberNode(double Value, string? Source = null) : Node;

public sealed record TextNode(string Value) : Node;

public sealed record BoolNode(bool Value) : Node;

public sealed record ErrorNode(ErrorCode Code) : Node;

/// <summary>An argument left out: IF(A1,,2).</summary>
public sealed record MissingNode : Node
{
    public static readonly MissingNode Instance = new();
}

/// <summary>{1,2;3,4}.</summary>
public sealed record ArrayNode(CellValue[,] Values) : Node;

/// <summary>The sheet in front of a reference; <see cref="Last"/> for Sheet1:Sheet3!A1, <see cref="Book"/> for other workbooks.</summary>
public sealed record SheetSpec(string Name, string? Last = null, string? Book = null)
{
    public static readonly SheetSpec Deleted = new("#REF");

    public bool IsDeleted => ReferenceEquals(this, Deleted) || Name == "#REF";
}

/// <summary>One coordinate: the row or column itself when absolute ($), otherwise the distance from the formula's cell.</summary>
public readonly record struct Coord(int Value, bool Abs)
{
    public int At(int host) => Abs ? Value : Value + host;

    public static Coord From(int index, bool abs, int host) => new(abs ? index : index - host, abs);
}

public enum AreaShape : byte { Cell, Range, Cols, Rows }

/// <summary>A reference to cells: A1, $A$1:B2, A:C, 1:3, with or without a sheet.</summary>
public sealed record AreaNode(SheetSpec? Sheet, Coord Row1, Coord Col1, Coord Row2, Coord Col2, AreaShape Shape) : Node
{
    /// <summary>The cells for a formula standing at a place; null when it reaches over the edge of the sheet.</summary>
    public Area? At(int hostRow, int hostCol)
    {
        int r1 = Row1.At(hostRow), c1 = Col1.At(hostCol), r2 = Row2.At(hostRow), c2 = Col2.At(hostCol);
        if (r1 < 0 || r2 < 0 || c1 < 0 || c2 < 0 || r1 >= A1.MaxRows || r2 >= A1.MaxRows || c1 >= A1.MaxCols || c2 >= A1.MaxCols)
        {
            return null;
        }
        return Area.Between(new(r1, c1), new(r2, c2));
    }

    public static AreaNode From(SheetSpec? sheet, Area a, AreaShape shape, (bool R1, bool C1, bool R2, bool C2) abs, int hostRow, int hostCol) =>
        new(sheet, Coord.From(a.Row1, abs.R1, hostRow), Coord.From(a.Col1, abs.C1, hostCol), Coord.From(a.Row2, abs.R2, hostRow), Coord.From(a.Col2, abs.C2, hostCol), shape);
}

/// <summary>A defined name, or a parameter of LET and LAMBDA.</summary>
public sealed record NameNode(SheetSpec? Sheet, string Name) : Node;

[Flags]
public enum TableItems { None = 0, Data = 1, Headers = 2, Totals = 4, ThisRow = 8, All = 7 }

/// <summary>Table1[[#This Row],[Price]:[Total]]; an empty table name means the table the formula stands in.</summary>
public sealed record TableNode(string Table, TableItems Items, string? FirstColumn, string? LastColumn) : Node;

public sealed record UnaryNode(char Op, Node Arg) : Node;

public sealed record PercentNode(Node Arg) : Node;

public enum Op : byte { Add, Sub, Mul, Div, Pow, Concat, Eq, Ne, Lt, Le, Gt, Ge, Range, Intersect, Union }

public sealed record BinaryNode(Op Op, Node Left, Node Right) : Node;

/// <summary>The name of a function without parentheses, given on to another one that calls it: GROUPBY(A1:A9,B1:B9,SUM).</summary>
public sealed record FunctionNode(FunctionInfo Function) : Node;

public sealed record CallNode(string Name, IReadOnlyList<Node> Args) : Node
{
    /// <summary>Null for functions this program does not know.</summary>
    public FunctionInfo? Function { get; init; }

    /// <summary>What stood in front of the name of a function this program does not know ("_xlfn."): without it Excel would not know it either.</summary>
    public string Mark { get; init; } = "";

    /// <summary>For a function of an add-in or of another workbook: [1]!Interest(A5).</summary>
    public SheetSpec? Sheet { get; init; }
}

/// <summary>A formula called like a function: LAMBDA(x,x+1)(5).</summary>
public sealed record InvokeNode(Node Target, IReadOnlyList<Node> Args) : Node;

/// <summary>A1#: everything the array formula in A1 gives.</summary>
public sealed record SpillNode(Node Arg) : Node;

/// <summary>@A1:A9: the one cell in the formula's own row or column.</summary>
public sealed record SingleNode(Node Arg) : Node;

public sealed record ParenNode(Node Arg) : Node;

/// <summary>
/// B{row}, {column}{row} or {first}:{last}: a cell (or whole rows) whose place is worked out. Only macros have it; in a cell
/// it cannot stand.
/// </summary>
/// <param name="Sheet">The sheet in front of it.</param>
/// <param name="Col">Null for whole rows. A number, from 1, or the letters.</param>
/// <param name="Row">From 1.</param>
/// <param name="LastRow">For whole rows: up to this one.</param>
/// <param name="Abs">Whether the column and the row have a $ sign: that matters when a formula is written with it.</param>
public sealed record PlaceNode(SheetSpec? Sheet, Node? Col, Node Row, Node? LastRow, (bool Col, bool Row) Abs) : Node;

/// <summary>{name}!A1:B2: a reference on a sheet whose name is worked out. Only macros have it.</summary>
public sealed record OnSheetNode(Node Sheet, Node Area) : Node;

/// <summary>A part of a formula that has been worked out already, while one looks how the rest is. It stands in no cell.</summary>
public sealed record KnownNode(Val Value) : Node;
