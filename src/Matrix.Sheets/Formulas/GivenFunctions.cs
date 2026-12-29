// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.RegularExpressions;

namespace Matrix.Sheets.Formulas;

/// <summary>
/// Finds the names of functions that somebody has typed without parentheses, for another function to call: GROUPBY(A1:A9,B1:B9,SUM). Only where a function is wanted,
/// and only when nothing in the workbook has that name: "Day" and "N" are good names for cells, too.
/// </summary>
public static class GivenFunctions
{
    /// <summary>Whether this argument of a function (from 0) is another function, written by its name alone.</summary>
    public static bool IsWantedAt(FunctionInfo f, int argument) => f.Name != "MAP" && Slot(f.Name, 0) == argument;

    /// <summary>Which argument is a function that is called; -1 for none.</summary>
    private static int Slot(CallNode c) => Slot(c.Function?.Name, c.Args.Count);

    private static int Slot(string? name, int count) => name switch
    {
        "BYROW" or "BYCOL" => 1,
        "REDUCE" or "SCAN" or "MAKEARRAY" or "GROUPBY" => 2,
        "PIVOTBY" => 3,
        "MAP" => count - 1,
        _ => -1,
    };

    internal static Node In(Node tree, Func<string, bool> isTaken, bool hungarian)
    {
        // The names LET and LAMBDA give are the first to count: LET(n,5,…).
        var own = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Rewriter.Any(tree, n =>
        {
            if (n is CallNode { Name: "LET" or "LAMBDA" } c)
            {
                own.UnionWith(FormulaTrace.OwnNames(c));
            }
            return false;
        });
        Node Function(Node n) => n switch
        {
            NameNode { Sheet: null } name when !own.Contains(name.Name) && !isTaken(name.Name) && FunctionTable.Find(name.Name, hungarian) is { } f => new FunctionNode(f),
            ParenNode p => Function(p.Arg) is var inner && ReferenceEquals(inner, p.Arg) ? p : new ParenNode(inner),
            CallNode { Function.Name: "HSTACK" or "VSTACK" } c => With(c, (a, _) => Function(a)),
            _ => n,
        };
        static CallNode With(CallNode c, Func<Node, int, Node> change)
        {
            var args = c.Args.Select(change).ToList();
            return args.SequenceEqual(c.Args, ReferenceEqualityComparer.Instance) ? c : c with { Args = args };
        }
        return Rewriter.Rewrite(tree, n => n switch
        {
            CallNode c when Slot(c) is >= 0 and var at => With(c, (a, i) => i == at ? Function(a) : a),
            // LET(f,SUM,…): the values, not the names.
            CallNode { Name: "LET" } c => With(c, (a, i) => i % 2 == 1 && i < c.Args.Count - 1 ? Function(a) : a),
            _ => n,
        });
    }
}

/// <summary>A1.:.C9, A:.A and 1.:9 are short for TRIMRANGE: a dot beside the colon takes the empty cells of that side away. Typed like that, it is written out.</summary>
internal static partial class TrimSigns
{
    [GeneratedRegex("""(?<![\p{L}\p{N}_.!'"])(?<sheet>(?:'(?:[^']|'')+'|[\p{L}_][\p{L}\p{N}_.]*)!)?(?<a>\$?[A-Za-z]{1,3}\$?\d{1,7}|\$?[A-Za-z]{1,3}|\$?\d{1,7})(?<before>\.)?:(?<after>\.)?(?<b>\$?[A-Za-z]{1,3}\$?\d{1,7}|\$?[A-Za-z]{1,3}|\$?\d{1,7})(?![\p{L}\p{N}_.!(])""", RegexOptions.CultureInvariant)]
    private static partial Regex Range();

    public static string Spelled(string formula, FormulaSyntax syntax)
    {
        if (!formula.Contains(".:", StringComparison.Ordinal) && !formula.Contains(":.", StringComparison.Ordinal))
        {
            return formula;
        }
        // Nothing inside of quotation marks: every other piece is a text.
        var pieces = formula.Split('"');
        for (var i = 0; i < pieces.Length; i += 2)
        {
            pieces[i] = Range().Replace(pieces[i], m => (m.Groups["before"].Success, m.Groups["after"].Success) switch
            {
                (false, false) => m.Value,
                (var first, var last) => $"TRIMRANGE({m.Groups["sheet"].Value}{m.Groups["a"].Value}:{m.Groups["b"].Value}{syntax.Argument}{(first ? 1 : 0) + (last ? 2 : 0)}{syntax.Argument}{(first ? 1 : 0) + (last ? 2 : 0)})",
            });
        }
        return string.Join('"', pieces);
    }
}
