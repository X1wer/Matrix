// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using Matrix.Common.Localization;
using Matrix.Sheets.Formulas;

namespace Matrix.Sheets.UI.Grid;

/// <summary>Names, arguments and one-sentence descriptions of functions, in the language of the program.</summary>
public static class FunctionHelp
{
    public static string NameOf(FunctionInfo f, bool hungarian) => hungarian ? f.Hungarian : f.Name;

    /// <summary>The arguments and what the function does; empty texts for the rarer ones.</summary>
    public static (string Arguments, string Text) Of(FunctionInfo f)
    {
        var key = "fn." + f.Name;
        var text = Loc.Get(key);
        return text != key && text.Split('|') is [var a, var t] ? (a, t) : (f.Max == 0 ? "" : "…", "");
    }

    public static Suggestion Describe(FunctionInfo f, bool hungarian)
    {
        var (arguments, text) = Of(f);
        var name = NameOf(f, hungarian);
        var other = hungarian ? f.Name : f.Hungarian;
        return new Suggestion(f, name, $"{name}({arguments})" + (hungarian && other != name ? "   " + other : ""), text.Length > 0 ? text : Loc.Get("FnCategory_" + f.Category));
    }

    private static bool Starts(string name, string word) =>
        name.Length >= word.Length && string.Compare(name, 0, word, 0, word.Length, CultureInfo.InvariantCulture, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) == 0;

    /// <summary>What is needed most often comes first in the list.</summary>
    private static readonly List<string> Everyday = ["SUM", "AVERAGE", "IF", "COUNT", "COUNTA", "MIN", "MAX", "ROUND", "SUMIF", "COUNTIF", "VLOOKUP", "XLOOKUP", "TODAY", "IFERROR", "SUMIFS", "COUNTIFS", "TEXT", "AND", "OR", "INDEX", "MATCH"];

    private static int Rank(string name) => Everyday.IndexOf(name) is >= 0 and var i ? i : Everyday.Count;

    /// <summary>Functions whose name begins like this; the well-known ones first. In Hungarian English names are found as well.</summary>
    public static List<Suggestion> Search(string word, bool hungarian, int most) =>
    [
        .. FunctionTable.All
            .Select(f => (F: f, Name: NameOf(f, hungarian)))
            .Where(x => Starts(x.Name, word) || hungarian && word.Length > 1 && Starts(x.F.Name, word))
            .OrderBy(x => string.Equals(x.Name, word, StringComparison.CurrentCultureIgnoreCase) ? 0 : 1)
            .ThenBy(x => Of(x.F).Text.Length > 0 ? 0 : 1)
            .ThenBy(x => Starts(x.Name, word) ? 0 : 1)
            .ThenBy(x => Rank(x.F.Name))
            .ThenBy(x => x.Name, StringComparer.CurrentCulture)
            .Take(most)
            .Select(x => Describe(x.F, hungarian)),
    ];

    /// <summary>For the browser: every function of a category that has the words in its name or description.</summary>
    public static List<Suggestion> Browse(string words, FunctionCategory? category, bool hungarian)
    {
        var compare = CultureInfo.InvariantCulture.CompareInfo;
        return [.. FunctionTable.All
            .Where(f => category is null || f.Category == category)
            .Select(f => Describe(f, hungarian))
            .Where(s => words.Length == 0 || compare.IndexOf(s.OtherName + " " + s.Function.Name + " " + s.Text, words, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0)
            .OrderBy(s => Of(s.Function).Text.Length > 0 ? 0 : 1).ThenBy(s => s.Name, StringComparer.CurrentCulture)];
    }

    /// <summary>The function whose arguments are being typed at the end of this text.</summary>
    public static string HintFor(string before, FormulaSyntax syntax) =>
        Around(before, syntax).Function is { } f && Of(f) is { Text.Length: > 0 } d ? $"{NameOf(f, syntax.Hungarian)}({d.Arguments})\n{d.Text}" : "";

    /// <summary>Whether the next thing to be typed is a function by its name alone, as in GROUPBY(A2:A9,C2:C9,SUM).</summary>
    public static bool WantsName(string before, FormulaSyntax syntax, FunctionInfo chosen) =>
        chosen.Name is not ("LAMBDA" or "LET" or "HSTACK" or "VSTACK") && Around(before, syntax) is ({ } f, var argument) && GivenFunctions.IsWantedAt(f, argument);

    /// <summary>The function whose parentheses are open at the end of this text, and which argument (from 0) is being typed.</summary>
    private static (FunctionInfo? Function, int Argument) Around(string before, FormulaSyntax syntax)
    {
        var (depth, argument) = (0, 0);
        var quoted = before.Count(c => c == '"') % 2 == 1;
        for (var i = before.Length - 1; i > 0; i--)
        {
            if (before[i] == '"')
            {
                quoted = !quoted;
            }
            if (quoted)
            {
                continue;
            }
            if (before[i] is ')' or '}')
            {
                depth++;
            }
            else if (before[i] == '{')
            {
                depth--;
            }
            else if (before[i] == syntax.Argument && depth == 0)
            {
                argument++;
            }
            else if (before[i] == '(' && --depth < 0)
            {
                var end = i;
                while (i > 0 && (char.IsLetterOrDigit(before[i - 1]) || before[i - 1] is '.' or '_'))
                {
                    i--;
                }
                if (i < end)
                {
                    return (FunctionTable.Find(before[i..end], syntax.Hungarian), argument);
                }
                (depth, argument) = (0, 0);
            }
        }
        return (null, 0);
    }
}
