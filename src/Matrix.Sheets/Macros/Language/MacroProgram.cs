// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Macros;

/// <summary>A place in the program to go on from.</summary>
internal sealed class MacroMark
{
    public int At { get; set; } = -1;
}

/// <summary>One step of the program; it says where to go on, or null for the next one.</summary>
internal sealed record MacroStatement(int Line, int Start, int Length, Func<MacroRunner, MacroMark?> Do);

/// <summary>Something to be worked out while the macro runs.</summary>
/// <param name="Node">Taken apart as a formula in A1: references that are not fixed count from there.</param>
/// <param name="Line">Where it stands.</param>
/// <param name="Start">Where in the line.</param>
/// <param name="Length">How long.</param>
internal sealed record MacroExpression(Node Node, int Line, int Start, int Length)
{
    /// <summary>The names in it that LET and LAMBDA give to something of their own.</summary>
    public IReadOnlySet<string> Bound { get; init; } = new HashSet<string>();

    /// <summary>The sheets it names.</summary>
    public IReadOnlyList<string> Sheets { get; init; } = [];

    /// <summary>What it gives may depend on what is in the cells, so those have to be up to date.</summary>
    public bool ReadsCells { get; init; }

    /// <summary>A date or an amount of money may come of it, and the cell it goes to should show it so.</summary>
    public bool MayHaveFormat { get; init; }
}

/// <summary>A macro, understood. What is wrong with it is in <see cref="Problems"/>; it can only be run when nothing is.</summary>
public sealed class MacroProgram
{
    internal MacroProgram(string language, IReadOnlyList<MacroStatement> statements, IReadOnlyList<MacroProblem> problems, IReadOnlyList<string> variables, int loops, IReadOnlyList<string> plays)
    {
        (Language, Statements, Problems, Variables, Loops, Plays) = (language, statements, problems, variables, loops, plays);
        _numbers = variables.Select((v, i) => (v, i)).ToDictionary(x => x.v, x => x.i, StringComparer.OrdinalIgnoreCase);
    }

    public string Language { get; }

    public IReadOnlyList<MacroProblem> Problems { get; }

    public bool CanRun => Problems.Count == 0 && Statements.Count > 0;

    /// <summary>The recordings it plays: they have to be known to the user as well.</summary>
    public IReadOnlyList<string> Plays { get; }

    internal IReadOnlyList<MacroStatement> Statements { get; }

    internal IReadOnlyList<string> Variables { get; }

    internal int Loops { get; }

    private readonly Dictionary<string, int> _numbers;

    /// <summary>Which variable has this name; -1 for none.</summary>
    internal int IndexOf(string name) => _numbers.GetValueOrDefault(name, -1);

    /// <summary>Reads a macro. Nothing is done and nothing is changed by it.</summary>
    /// <param name="text">The lines.</param>
    /// <param name="language">"hu" or "en": the way its formulas are written.</param>
    /// <param name="book">The workbook, for the names defined in it.</param>
    public static MacroProgram Read(string text, string language, Workbook book) => new MacroReader(text, language, book).Read();

    /// <summary>How formulas are written in a macro.</summary>
    internal static FormulaSyntax SyntaxOf(string language) => language == "hu" ? Magyar : English;

    private static readonly FormulaSyntax Magyar = FormulaSyntax.Magyar with { Places = true, Extra = MacroFunctions.Find };

    private static readonly FormulaSyntax English = FormulaSyntax.English with { Places = true, Extra = MacroFunctions.Find };
}
