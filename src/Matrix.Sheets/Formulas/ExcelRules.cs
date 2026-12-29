// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.RegularExpressions;

namespace Matrix.Sheets.Formulas;

/// <summary>
/// What Excel asks of a formula beyond being readable. This matters more than it seems: Excel does not mark such a formula as wrong, it takes
/// the whole file for damaged. Found out with Excel 2024 itself (the tests of ExcelFiles), function by function, not from a description.
/// </summary>
public static partial class ExcelRules
{
    /// <summary>Larger numbers cannot stand in a formula. (In a cell, and as a result, they can.)</summary>
    private const double Largest = 1E308;

    /// <summary>Like a reference of the other style: R1C1, C5, RC, C.</summary>
    [GeneratedRegex("^[Rr]?[Cc]?([0-9]|$)")]
    private static partial Regex OtherStyle();

    /// <summary>It can be the name of cells, of a table or of a value.</summary>
    public static bool IsName(string word) =>
        word.Length > 0 && (char.IsLetter(word[0]) || word[0] is '_' or '\\') && !word.Contains('$') && !OtherStyle().IsMatch(word);

    /// <summary>A sheet called like that needs apostrophes in a formula, though all its characters are plain ones: C3PO, R2D2.</summary>
    internal static bool LooksLikeOtherStyle(string sheet) => OtherStyle().IsMatch(sheet);

    /// <summary>Goes through a formula the user has typed; throws <see cref="FormulaException"/> with the reason when Excel could not read it.</summary>
    public static void Check(Node tree) => Walk(tree, []);

    private static FormulaException Wrong(string key, params object[] args) => new(key, 0) { Key = key, Args = args };

    private static void Walk(Node node, HashSet<string> own)
    {
        switch (node)
        {
            case NumberNode n when Math.Abs(n.Value) >= Largest:
                throw Wrong("Typing_TooLarge");
            case TextNode { Value.Length: > 255 }:
                throw Wrong("Typing_LongText");
            case NameNode { Sheet: null or { Book: null } } n when !(n.Sheet is null && own.Contains(n.Name)) && (!IsName(n.Name) || n.Sheet is not null && n.Name.ToUpperInvariant() is "TRUE" or "FALSE"):
                throw Wrong("Typing_NotAName", n.Name);
            case ParenNode p:
                Walk(p.Arg, own);
                break;
            case UnaryNode u:
                Walk(u.Arg, own);
                break;
            case PercentNode p:
                Walk(p.Arg, own);
                break;
            case SpillNode s:
                Walk(s.Arg, own);
                break;
            case SingleNode s:
                Walk(s.Arg, own);
                break;
            case BinaryNode b:
                Walk(b.Left, own);
                Walk(b.Right, own);
                break;
            case InvokeNode { Target: CallNode { Function: { Name: not "LAMBDA" } } plain } when !CanBeCells(plain):
                // SUM(A1)(3): a sign is missing between the two.
                throw Wrong("Typing_Wrong");
            case InvokeNode i:
                Walk(i.Target, own);
                i.Args.ToList().ForEach(a => Walk(a, own));
                break;
            case CallNode { Name: "LET" or "LAMBDA" } c:
                Introduce(c, own);
                break;
            case CallNode { Function: null, Sheet: null } u when !own.Contains(u.Name) && (!IsName(u.Name) || u.Name.Contains('?')):
                throw Wrong("Typing_NotAName", u.Name);
            case CallNode c:
                if (c.Function is { } f)
                {
                    Arguments(c, f);
                }
                foreach (var a in c.Args)
                {
                    Walk(a, own);
                }
                break;
        }
    }

    /// <summary>LET and LAMBDA: pairs of names and values, or names, and what is worked out with them at the end.</summary>
    private static void Introduce(CallNode c, HashSet<string> own)
    {
        var isLet = c.Name == "LET";
        if (isLet && c.Args.Count % 2 == 0 || !isLet && c.Args is [] or [_, .., MissingNode])
        {
            throw Wrong("Typing_LetAsks", c.Function!);
        }
        var known = new HashSet<string>(own, own.Comparer);
        var here = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < c.Args.Count - 1; i++)
        {
            if (isLet && i % 2 == 1)
            {
                Walk(c.Args[i], known);
                continue;
            }
            var name = c.Args[i] switch
            {
                NameNode { Sheet: null } n => n.Name,
                // [x]: one that can be left out.
                TableNode { Table: "", FirstColumn: { } x } t when !isLet && t.LastColumn == x => x,
                _ => throw Wrong("Typing_LetAsks", c.Function!),
            };
            if (!here.Add(name))
            {
                throw Wrong("Typing_LetAsks", c.Function!);
            }
            known = new HashSet<string>(known, StringComparer.OrdinalIgnoreCase) { name };
        }
        if (c.Args.Count > 0)
        {
            Walk(c.Args[^1], known);
        }
    }

    private static void Arguments(CallNode c, FunctionInfo f)
    {
        var n = c.Args.Count;
        var fits = f.Name switch
        {
            "SUMIFS" or "AVERAGEIFS" or "MAXIFS" or "MINIFS" => n % 2 == 1,
            "COUNTIFS" or "IFS" or "GETPIVOTDATA" => n % 2 == 0,
            "SORTBY" => n <= 3 || n % 2 == 1,
            _ => true,
        };
        if (!fits)
        {
            throw Wrong("Typing_Pairs", f);
        }
        for (var i = 0; i < n; i++)
        {
            if (WantsCells(f.Name, i, n) && !CanBeCells(c.Args[i]))
            {
                throw Wrong("Typing_NeedsCells", f, i + 1);
            }
        }
    }

    /// <summary>Only cells will do for this argument, not a number, a list, or something worked out.</summary>
    private static bool WantsCells(string function, int i, int count) => function switch
    {
        "ROW" or "COLUMN" or "AREAS" or "COUNTBLANK" or "OFFSET" or "ISFORMULA" or "FORMULATEXT" or "PHONETIC" or "COUNTIF" => i == 0,
        "SUMIF" or "AVERAGEIF" => i is 0 or 2,
        "SUMIFS" or "AVERAGEIFS" or "MAXIFS" or "MINIFS" => i == 0 || i % 2 == 1,
        "COUNTIFS" => i % 2 == 0,
        "RANK" or "RANK.EQ" or "RANK.AVG" or "CELL" => i == 1,
        "DAVERAGE" or "DCOUNT" or "DCOUNTA" or "DGET" or "DMAX" or "DMIN" or "DPRODUCT" or "DSTDEV" or "DSTDEVP" or "DSUM" or "DVAR" or "DVARP" => i == 0,
        "SUBTOTAL" => i >= 1,
        "AGGREGATE" => count > 4 && i >= 4,
        _ => false,
    };

    /// <summary>Excel takes it for cells as it stands, whatever it gives in the end.</summary>
    private static bool CanBeCells(Node n) => n switch
    {
        AreaNode or NameNode or TableNode or SpillNode or SingleNode or InvokeNode or ErrorNode { Code: Model.ErrorCode.Ref } => true,
        BinaryNode { Op: Op.Range or Op.Union or Op.Intersect } => true,
        ParenNode p => CanBeCells(p.Arg),
        CallNode { Function: null } => true,
        CallNode c => c.Name is "IF" or "IFS" or "CHOOSE" or "SWITCH" or "INDEX" or "INDIRECT" or "OFFSET" or "XLOOKUP" or "TAKE" or "DROP" or "TRIMRANGE" or "REDUCE" or "LET",
        _ => false,
    };
}
