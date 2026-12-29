// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
namespace Matrix.Sheets.Formulas;

/// <summary>How formulas are written: in files always the English way, on the screen the way of the user's language.</summary>
public sealed record FormulaSyntax(char Decimal, char Argument, char ArrayColumn, char ArrayRow, bool Hungarian, bool File)
{
    /// <summary>The form in xlsx files (with the "_xlfn." marks of newer functions).</summary>
    public static readonly FormulaSyntax InFile = new('.', ',', ',', ';', false, true);

    public static readonly FormulaSyntax English = new('.', ',', ',', ';', false, false);

    /// <summary>SZUM(A1;1,5)</summary>
    public static readonly FormulaSyntax Magyar = new(',', ';', '\\', ';', true, false);

    public static FormulaSyntax For(string language) => language == "hu" ? Magyar : English;

    /// <summary>In a macro a reference may have parts in braces that are worked out: B{row}.</summary>
    public bool Places { get; init; }

    /// <summary>Functions there are besides those of the cells.</summary>
    public Func<string, FunctionInfo?>? Extra { get; init; }

    /// <summary>What another workbook is called for people, by the number files give it: "[1]" is "[Prices.xlsx]".</summary>
    public Func<string, string>? BookShown { get; init; }

    /// <summary>The number of another workbook by what somebody has typed; null when there is none like that.</summary>
    public Func<string, string?>? BookMeant { get; init; }
}

public sealed class FormulaException(string message, int position, FunctionInfo? function = null) : Exception(message)
{
    /// <summary>The function that got too few or too many arguments; null when something else is wrong.</summary>
    public FunctionInfo? Function { get; } = function;

    /// <summary>The reason in the texts of the window, with what is to be put into it; null when the formula cannot be read at all.</summary>
    public string? Key { get; init; }

    /// <inheritdoc cref="Key" />
    public object[] Args { get; init; } = [];

    /// <summary>Where in the text (without the "=" sign) the problem is.</summary>
    public int Position { get; } = position;
}
