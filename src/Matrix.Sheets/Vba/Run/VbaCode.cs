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

    /// <summary>What was worked out first in this statement comes to the top: the value, once it is known where it goes.</summary>
    Fetch,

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

    /// <summary>A member of a class of the macros, with A values; Data: a <see cref="VbaAsked"/>.</summary>
    Ask,

    /// <summary>The end of a procedure; what a function gives is in its first variable.</summary>
    Return,

    /// <summary>The thing of the class the procedure is working for.</summary>
    Me,

    /// <summary>Value number A of several under one name.</summary>
    Field,

    /// <summary>The place of it.</summary>
    FieldBox,

    /// <summary>Puts something into it; B: 1 for a thing.</summary>
    PutField,

    /// <summary>Remembers what is on the stack in variable A, as it is: for "With".</summary>
    Keep,

    /// <summary>To A, and back again with <see cref="Back"/>.</summary>
    GoSub, Back,

    /// <summary>A number says which of the A jumps behind it is taken; B: 1 when it comes back behind them.</summary>
    Choose,

    /// <summary>Data is the name of what happened, with A values; then everybody who hears it, one after the other.</summary>
    Tell, TellNext,

    /// <summary>An error with the number on the stack.</summary>
    Throw,

    Calculate, Compare, Like, Is, Logic, Not, Negate, TypeTest,

    /// <summary>The value of a thing in place of the thing.</summary>
    Plain,

    Jump, JumpIfNot,

    /// <summary>One of the values after "Case": jumps to A when it fits; B is where the value of "Select" is.</summary>
    Case,

    /// <summary>The same for "from To to".</summary>
    CaseRange,

    /// <summary>Jumps to A when the loop is over; B: counter, limit and step stand one after the other from here.</summary>
    ForKind, ForTest, ForNext,

    EachStart, EachNext,

    /// <summary>Makes a new thing of the class Data.</summary>
    New,

    ReDim, Erase, OnError, Resume,

    /// <summary>All of it is over.</summary>
    End,

    /// <summary>"DoEvents": whoever shows the windows has a turn.</summary>
    Yield,

    /// <summary>Sheet with the name in the project of macros (Data).</summary>
    Sheet,

    /// <summary>[A1].</summary>
    Bracket,
}

internal readonly record struct VbaCode(VbaOp Op, int A = 0, int B = 0, object? Data = null);

/// <summary>A statement in the code: where it stands in the text, where it begins, and where it goes on when it fails and is passed over (-1: that cannot be done).</summary>
internal readonly record struct VbaPlace(VbaSpot At, int From, int Next);

/// <summary>A variable of a procedure, as it is made each time the procedure begins.</summary>
/// <param name="Kind">What it holds.</param>
/// <param name="Bounds">For arrays: their size; empty for one that gets it later.</param>
/// <param name="IsNew">There is always something in it: a new one is made whenever it is used and empty.</param>
internal sealed record VbaSlot(VbaKind Kind, (int Low, int High)[]? Bounds = null, bool IsNew = false)
{
    public VbaType Type => Kind.Type;

    /// <summary>For a variable of a class: which one it is in the text. They go in this order, although only those that are used have a number.</summary>
    public int Rank { get; init; }

    /// <summary>It is the thing the name of a class or of a window stands for; a window that is unloaded leaves it empty.</summary>
    public bool IsStanding { get; init; }

    /// <summary>For one "WithEvents": the procedures that hear, by the names of what happens.</summary>
    public Dictionary<string, int>? Hears { get; init; }

    public VbaBox Make(VbaInstance? owner = null)
    {
        var first = Bounds is not null ? new VbaArray(Kind, Bounds, Bounds.Length > 0) : Kind.Empty();
        return Hears is { } hears ? new VbaEar(Kind, owner, hears) { Value = first } : new VbaBox(Kind) { IsArray = Bounds is not null, NewOf = IsNew ? Kind.Class : null, Value = first };
    }
}

/// <summary>What a procedure is given, for calls that only find it while the macro runs.</summary>
internal sealed record VbaGiven(string Name, VbaSlot Slot, bool ByVal, bool Optional, bool Rest, object? Default);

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

    /// <summary>The class it belongs to; null for those of ordinary modules.</summary>
    public VbaUserClass? Class { get; init; }

    public VbaGiven[] Given { get; set; } = [];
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
