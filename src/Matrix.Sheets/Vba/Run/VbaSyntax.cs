// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
namespace Matrix.Sheets.Vba.Run;

/// <summary>A place in the text of a module.</summary>
internal readonly record struct VbaSpot(int Line, int Start, int Length)
{
    public static VbaSpot Of(VbaToken t) => new(t.Line, t.Start, t.Length);

    public VbaSpot To(VbaToken t) => t.Line == Line ? this with { Length = Math.Max(Length, t.Start + t.Length - Start) } : this;
}

// ---- What stands for a value ----

internal abstract record VbaExpr(VbaSpot At);

internal sealed record VbaLiteral(VbaSpot At, object? Value) : VbaExpr(At);

/// <summary>A word: a variable, a constant, a procedure, something of Excel.</summary>
internal sealed record VbaName(VbaSpot At, string Name) : VbaExpr(At);

/// <summary>x.Name; without the x it is the one of "With".</summary>
internal sealed record VbaDot(VbaSpot At, VbaExpr? Of, string Name) : VbaExpr(At);

/// <summary>x(1, 2): an item, or a call.</summary>
internal sealed record VbaApply(VbaSpot At, VbaExpr Of, IReadOnlyList<VbaArg> Args) : VbaExpr(At);

/// <summary>-x, Not x.</summary>
internal sealed record VbaUnary(VbaSpot At, bool IsNot, VbaExpr Of) : VbaExpr(At);

internal sealed record VbaBinary(VbaSpot At, VbaOperator Op, VbaExpr Left, VbaExpr Right) : VbaExpr(At);

/// <summary>(x): the value of it, not the thing itself.</summary>
internal sealed record VbaParen(VbaSpot At, VbaExpr Of) : VbaExpr(At);

internal sealed record VbaNew(VbaSpot At, string Name) : VbaExpr(At);

/// <summary>TypeOf x Is Name.</summary>
internal sealed record VbaTypeTest(VbaSpot At, VbaExpr Of, string Name) : VbaExpr(At);

/// <summary>[A1].</summary>
internal sealed record VbaBracket(VbaSpot At, string Text) : VbaExpr(At);

/// <summary>What is given to a call. Without a value it was left out.</summary>
internal sealed record VbaArg(string? Name, VbaExpr? Value);

// ---- Declarations ----

/// <summary>A variable, as "Dim" says it.</summary>
/// <param name="At">Where.</param>
/// <param name="Name">Its name.</param>
/// <param name="Type">What it holds; for everything that is not a type of the language itself: Object.</param>
/// <param name="Said">The words of its type, when it is not one of the language itself: a class, a list of constants, a "Type".</param>
/// <param name="Bounds">For arrays: from (null when it is not said) and to; none for one that gets its size later. Null when it is no array.</param>
internal sealed record VbaVariable(VbaSpot At, string Name, VbaType Type, string? Said, IReadOnlyList<(VbaExpr? Low, VbaExpr High)>? Bounds)
{
    /// <summary>"As New Collection": it is made when it is first used.</summary>
    public bool IsNew { get; init; }

    /// <summary>String * 10: always as long.</summary>
    public VbaExpr? Length { get; init; }

    /// <summary>"WithEvents": what the thing in it tells is heard.</summary>
    public bool Hears { get; init; }

    /// <summary>"Static": it keeps its value from one call to the next.</summary>
    public bool IsStatic { get; init; }

    /// <summary>Its type was said.</summary>
    public bool HasType { get; init; }
}

/// <summary>"Type … End Type": several values under one name.</summary>
internal sealed record VbaTypeText(VbaSpot At, string Name, IReadOnlyList<VbaVariable> Fields, bool IsPublic);

/// <summary>"Event Name(…)" of a class.</summary>
internal sealed record VbaEventText(VbaSpot At, string Name, IReadOnlyList<VbaParameter> Parameters);

internal sealed record VbaParameter(VbaVariable Variable, bool ByVal, bool Optional, bool Rest, VbaExpr? Default);

// ---- Statements ----

internal abstract record VbaStatement(VbaSpot At);

internal sealed record VbaDim(VbaSpot At, IReadOnlyList<VbaVariable> Variables) : VbaStatement(At);

internal sealed record VbaReDim(VbaSpot At, bool Preserve, IReadOnlyList<(VbaExpr Target, VbaVariable As)> Items) : VbaStatement(At);

internal sealed record VbaErase(VbaSpot At, IReadOnlyList<VbaExpr> Items) : VbaStatement(At);

internal sealed record VbaConstant(VbaSpot At, IReadOnlyList<(VbaVariable As, VbaExpr Value)> Items) : VbaStatement(At);

internal sealed record VbaLet(VbaSpot At, VbaExpr Target, VbaExpr Value, bool IsSet) : VbaStatement(At);

/// <summary>A call whose result nobody wants.</summary>
internal sealed record VbaDo(VbaSpot At, VbaExpr Call) : VbaStatement(At);

internal sealed record VbaIf(VbaSpot At, IReadOnlyList<(VbaSpot At, VbaExpr Condition, IReadOnlyList<VbaStatement> Then)> Branches, IReadOnlyList<VbaStatement>? Else) : VbaStatement(At);

/// <summary>One of the things after "Case": a value, from one to another, or a comparison.</summary>
internal sealed record VbaCase(VbaExpr? Value, VbaExpr? High, VbaOperator Op);

internal sealed record VbaSelect(VbaSpot At, VbaExpr Value, IReadOnlyList<(VbaSpot At, IReadOnlyList<VbaCase>? Cases, IReadOnlyList<VbaStatement> Then)> Branches) : VbaStatement(At);

internal sealed record VbaFor(VbaSpot At, VbaExpr Counter, VbaExpr From, VbaExpr To, VbaExpr? Step, IReadOnlyList<VbaStatement> Body, VbaSpot End) : VbaStatement(At);

internal sealed record VbaForEach(VbaSpot At, VbaExpr Item, VbaExpr List, IReadOnlyList<VbaStatement> Body, VbaSpot End) : VbaStatement(At);

/// <summary>Do … Loop, in all its forms, and While … Wend.</summary>
internal sealed record VbaLoop(VbaSpot At, VbaExpr? Condition, bool IsUntil, bool AtEnd, IReadOnlyList<VbaStatement> Body, VbaSpot End, bool IsWend) : VbaStatement(At);

internal sealed record VbaWith(VbaSpot At, VbaExpr Of, IReadOnlyList<VbaStatement> Body) : VbaStatement(At);

internal enum VbaExitKind { Procedure, For, Do }

internal sealed record VbaExit(VbaSpot At, VbaExitKind Kind) : VbaStatement(At);

internal sealed record VbaLabel(VbaSpot At, string Name) : VbaStatement(At);

internal sealed record VbaGoTo(VbaSpot At, string Label) : VbaStatement(At);

/// <summary>Goes there, and comes back with "Return".</summary>
internal sealed record VbaGoSub(VbaSpot At, string Label) : VbaStatement(At);

/// <summary>"Return": back behind the last "GoSub".</summary>
internal sealed record VbaBack(VbaSpot At) : VbaStatement(At);

/// <summary>On x GoTo a, b, c: to the one with this number.</summary>
internal sealed record VbaOnGo(VbaSpot At, VbaExpr Number, bool ComesBack, IReadOnlyList<string> Labels) : VbaStatement(At);

/// <summary>RaiseEvent Name(…).</summary>
internal sealed record VbaTell(VbaSpot At, string Name, IReadOnlyList<VbaArg> Args) : VbaStatement(At);

/// <summary>Error 5: an error on purpose.</summary>
internal sealed record VbaThrow(VbaSpot At, VbaExpr Number) : VbaStatement(At);

/// <summary>LSet x = "a", RSet x = "a": the text stands at the left or the right, x stays as long as it is.</summary>
internal sealed record VbaAlign(VbaSpot At, VbaExpr Target, VbaExpr Value, bool ToRight) : VbaStatement(At);

internal enum VbaOnErrorKind { Stop, Next, GoTo, Forget }

internal sealed record VbaOnError(VbaSpot At, VbaOnErrorKind Kind, string? Label) : VbaStatement(At);

/// <summary>Resume: the same statement again (null), the next one ("") or a label.</summary>
internal sealed record VbaResume(VbaSpot At, string? Label) : VbaStatement(At);

/// <summary>"End": all of it is over.</summary>
internal sealed record VbaEnd(VbaSpot At) : VbaStatement(At);

/// <summary>Nothing of what it does can be seen in the workbook: Beep, and DoEvents, which gives the windows a turn.</summary>
internal sealed record VbaNothingDone(VbaSpot At, bool Yields) : VbaStatement(At);

/// <summary>What the program does not do. It is a reason not to start.</summary>
internal sealed record VbaRefused(VbaSpot At, string Key, params object[] Args) : VbaStatement(At);

/// <summary>A procedure, taken apart.</summary>
internal sealed record VbaRoutine(VbaSpot At, string Name, VbaProcedureKind Kind, VbaAccess Access, IReadOnlyList<VbaParameter> Parameters, VbaVariable? Result, IReadOnlyList<VbaStatement> Body)
{
    /// <summary>"Static Sub": all its variables keep their values.</summary>
    public bool IsStatic { get; init; }
}

/// <summary>The text of a module cannot be understood here.</summary>
internal sealed class VbaSyntaxException(VbaSpot at, string key, params object[] args) : Exception(key)
{
    public VbaSpot At { get; } = at;

    public string Key { get; } = key;

    public object[] Args { get; } = args;
}
