// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
namespace Matrix.Sheets.Vba.Run;

/// <summary>What the runner can be told. Values wait on a stack until something uses them.</summary>
internal enum VbaOp : byte
{
    /// <summary>A statement begins: number A of its procedure.</summary>
    Line,

    Constant, Pop,

    /// <summary>The value of a variable (A: its number; B: 1 for one of a module).</summary>
    Load,

    /// <summary>The variable itself, for a procedure that may change it.</summary>
    LoadBox,

    /// <summary>A value on the stack becomes a variable of its own, for a procedure.</summary>
    MakeBox,

    /// <summary>x = value. With Data the value is copied, when it is an array.</summary>
    Store,

    /// <summary>Set x = thing.</summary>
    StoreThing,

    /// <summary>A place of an array as a variable: x(1, 2), with A numbers.</summary>
    ElementBox,

    /// <summary>x(1, 2) for whatever x is; A values, Data: their names.</summary>
    Apply,

    /// <summary>x(1, 2) = value.</summary>
    StoreAt,

    /// <summary>Set x(1, 2) = thing.</summary>
    StoreThingAt,

    /// <summary>x.Name(…), with A values.</summary>
    Member,

    /// <summary>x.Name(…) = value.</summary>
    PutMember,

    /// <summary>x = value, when x is a thing: its value is meant.</summary>
    PutDefault,

    /// <summary>A function of the language, with A values.</summary>
    Function,

    /// <summary>A procedure of the macros: number A, with B values.</summary>
    Call,

    /// <summary>The end of a procedure; what a function gives is in its first variable.</summary>
    Return,

    Calculate, Compare, Like, Is, Logic, Not, Negate, TypeTest,

    /// <summary>The value of a thing in place of the thing.</summary>
    Plain,

    Jump, JumpIfNot,

    /// <summary>One of the values after "Case": jumps to A when it fits; B is where the value of "Select" is.</summary>
    Case,

    /// <summary>The same for "from To to".</summary>
    CaseRange,

    /// <summary>Jumps to A when the loop is over; B: counter, limit and step stand one after the other from here.</summary>
    ForTest, ForNext,

    EachStart, EachNext,

    /// <summary>Makes a new thing of the kind Data.</summary>
    New,

    ReDim, Erase, OnError, Resume,

    /// <summary>All of it is over.</summary>
    End,

    /// <summary>Sheet with the name in the project of macros (Data).</summary>
    Sheet,

    /// <summary>[A1].</summary>
    Bracket,
}

internal readonly record struct VbaCode(VbaOp Op, int A = 0, int B = 0, object? Data = null);

/// <summary>A statement in the code: where it stands in the text, where it begins, and where it goes on when it fails and is passed over (-1: that cannot be done).</summary>
internal readonly record struct VbaPlace(VbaSpot At, int From, int Next);

/// <summary>A variable of a procedure, as it is made each time the procedure begins.</summary>
/// <param name="Type">What it holds.</param>
/// <param name="ClassName">For things: which.</param>
/// <param name="Bounds">For arrays: their size; empty for one that gets it later.</param>
/// <param name="IsNew">It is a new collection from the beginning.</param>
internal sealed record VbaSlot(VbaType Type, string? ClassName = null, (int Low, int High)[]? Bounds = null, bool IsNew = false)
{
    public VbaBox Make() => new(Type, ClassName)
    {
        IsArray = Bounds is not null,
        Value = Bounds is not null ? new VbaArray(Type, Bounds, ClassName, Bounds.Length > 0) : IsNew ? new VbaCollection() : VbaConvert.Default(Type),
    };
}

/// <summary>A procedure that can be run.</summary>
internal sealed class VbaRoutineCode
{
    public required string Name { get; init; }

    public required VbaModule Module { get; init; }

    /// <summary>Its values come first, then the result of a function, then its variables.</summary>
    public List<VbaSlot> Slots { get; } = [];

    public VbaCode[] Code { get; set; } = [];

    public List<VbaPlace> Places { get; } = [];

    /// <summary>Capital and small letters are the same when it compares texts.</summary>
    public bool ComparesText { get; init; }

    /// <summary>What "Array" begins to count with: 1 after "Option Base 1".</summary>
    public int Base { get; init; }

    /// <summary>The name of the sheet's module it stands in: "Range" is that of this sheet. Null in other modules.</summary>
    public string? SheetModule { get; init; }

    /// <summary>The number of the variable with the result; -1 when it gives none.</summary>
    public int Result { get; set; } = -1;
}

/// <summary>A reason why a macro does not start.</summary>
/// <param name="Module">The module.</param>
/// <param name="Line">The line in it, from 0; -1 when it is about all of the macro.</param>
/// <param name="Start">Where in the line.</param>
/// <param name="Length">How long.</param>
/// <param name="Key">The message.</param>
/// <param name="Args">What goes into it.</param>
public sealed record VbaProblem(string Module, int Line, int Start, int Length, string Key, params object[] Args);

/// <summary>The macro could not go on; everything it had done has been taken back.</summary>
public sealed class VbaStoppedException(VbaProblem problem, Exception? cause = null) : Exception($"{problem.Module}:{problem.Line + 1} {problem.Key} {string.Join(", ", problem.Args)}", cause)
{
    public VbaProblem Problem { get; } = problem;
}
