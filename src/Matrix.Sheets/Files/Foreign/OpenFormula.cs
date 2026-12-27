// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text;
using System.Text.RegularExpressions;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Files.Foreign;

/// <summary>
/// Formulas of OpenDocument (OpenFormula), said the way of a new workbook: references stand in brackets ([.A1], [$Sheet2.$B$3:.C4]), arguments
/// are divided by semicolons, and some functions have other names.
/// </summary>
internal static partial class OpenFormula
{
    /// <summary>Functions with the same meaning and arguments, but another name.</summary>
    private static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["LEGACY.CHIDIST"] = "CHIDIST", ["LEGACY.CHIINV"] = "CHIINV", ["LEGACY.CHITEST"] = "CHITEST", ["LEGACY.FDIST"] = "FDIST", ["LEGACY.FINV"] = "FINV", ["LEGACY.NORMSDIST"] = "NORMSDIST", ["LEGACY.NORMSINV"] = "NORMSINV", ["LEGACY.TDIST"] = "TDIST",
        ["CHISQINV"] = "CHISQ.INV", ["FDIST"] = "F.DIST", ["FINV"] = "F.INV", ["CHISQDIST"] = "CHISQ.DIST", ["B"] = "BINOM.DIST.RANGE", ["FORMULA"] = "FORMULATEXT", ["ERRORTYPE"] = "ERROR.TYPE",
        ["ORG.OPENOFFICE.ERRORTYPE"] = "ERROR.TYPE", ["ORG.LIBREOFFICE.CEILING.XCL"] = "CEILING", ["ORG.LIBREOFFICE.FLOOR.XCL"] = "FLOOR", ["ORG.LIBREOFFICE.WEEKNUM_EXCEL2003"] = "WEEKNUM", ["ORG.LIBREOFFICE.ERROR.TYPE"] = "ERROR.TYPE",
        ["ORG.LIBREOFFICE.RAND.NV"] = "RAND", ["ORG.LIBREOFFICE.RANDBETWEEN.NV"] = "RANDBETWEEN", ["USDOLLAR"] = "DOLLAR",
    };

    // These name the same as in Excel, but give something else as soon as an argument more is there that Excel does not know, or leaves out one it needs.
    private static readonly HashSet<string> NeedAll = new(StringComparer.OrdinalIgnoreCase) { "FDIST", "CHISQDIST" };

    /// <summary>A text of a formula, inside its quotation marks.</summary>
    [GeneratedRegex("\"(?:[^\"]|\"\")*\"")]
    private static partial Regex Quoted();

    /// <summary>"Sheet1.A1" or "$'My sheet'.$B$2:.C3": a reference that is only a text, which Excel would not understand.</summary>
    [GeneratedRegex(@"[\p{L}\p{N}_')$]\s*\.\s*\$?[A-Za-z]{0,3}")]
    private static partial Regex OtherReference();

    /// <summary>
    /// The formula in the English way of Excel, without the "=" sign; null when it leads out of the file or has something in it Excel does not know. The
    /// last result stays in the cell then.
    /// </summary>
    /// <param name="text">As the file has it, "of:=SUM([.A1:.A3])".</param>
    /// <param name="book">It knows what the sheets are called in the new file.</param>
    public static string? Read(string? text, NewBook book)
    {
        if (text is null || text.Length > 16_000)
        {
            return null;
        }
        // "msoxl" is Excel's own way of writing, "oooc" and nothing the one of the time before OpenFormula, with the same references.
        var colon = text.IndexOf(":=", StringComparison.Ordinal);
        var way = colon is > 0 and < 10 ? text[..colon] : "";
        var s = colon is > 0 and < 10 ? text[(colon + 2)..] : text.StartsWith('=') ? text[1..] : text;
        if (s.StartsWith('=') && way.Length > 0)
        {
            // "of:==A1": it is to be worked out anew every time; that is no part of the formula.
            s = s[1..];
        }
        if (way == "msoxl")
        {
            return s;
        }
        var sb = new StringBuilder(s.Length + 16);
        for (var i = 0; i < s.Length;)
        {
            var c = s[i];
            switch (c)
            {
                case '"':
                    var end = i + 1;
                    while (end < s.Length && (s[end] != '"' || end + 1 < s.Length && s[end + 1] == '"'))
                    {
                        end += s[end] == '"' ? 2 : 1;
                    }
                    end = Math.Min(end + 1, s.Length);
                    sb.Append(s, i, end - i);
                    i = end;
                    break;
                case '[':
                    var close = Close(s, i);
                    if (close < 0 || Reference(s[(i + 1)..close], book) is not { } reference)
                    {
                        return null;
                    }
                    sb.Append(reference);
                    i = close + 1;
                    break;
                case '{':
                    if (Array(s, ref i) is not { } array)
                    {
                        return null;
                    }
                    sb.Append(array);
                    break;
                case ';':
                    sb.Append(',');
                    i++;
                    break;
                case '~':
                    sb.Append(',');
                    i++;
                    break;
                case '!':
                    // The cells two areas have in common.
                    sb.Append(' ');
                    i++;
                    break;
                case '#':
                    // An error written out.
                    var error = i + 1;
                    while (error < s.Length && (char.IsAsciiLetterOrDigit(s[error]) || s[error] is '/' or '_') || error < s.Length && s[error] is '!' or '?')
                    {
                        if (s[error++] is '!' or '?')
                        {
                            break;
                        }
                    }
                    if (Foreign.Error(s[i..error]) is not { } known)
                    {
                        return null;
                    }
                    sb.Append(known);
                    i = error;
                    break;
                case '$' or '\'':
                    // $$Name: a name of the whole file; $Sheet1.Name one of a sheet; 'a name with blanks': the head of a column, which Excel has not.
                    if (s.AsSpan(i).StartsWith("$$"))
                    {
                        i += 2;
                        break;
                    }
                    return null;
                default:
                    if (!char.IsLetter(c) && c != '_')
                    {
                        if (char.IsAsciiDigit(c) || c == '.')
                        {
                            // 1E5 is a number, not a name.
                            var from = i;
                            while (i < s.Length && (char.IsAsciiLetterOrDigit(s[i]) || s[i] == '.' || s[i] is '+' or '-' && s[i - 1] is 'E' or 'e' && i > from))
                            {
                                i++;
                            }
                            sb.Append(s, from, i - from);
                            break;
                        }
                        sb.Append(c);
                        i++;
                        break;
                    }
                    var start = i;
                    while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] is '_' or '.' or '\\' or '?'))
                    {
                        i++;
                    }
                    var word = s[start..i];
                    var next = i;
                    while (next < s.Length && s[next] == ' ')
                    {
                        next++;
                    }
                    if (next < s.Length && s[next] == '(')
                    {
                        if (Function(word, s, next) is not { } name)
                        {
                            return null;
                        }
                        word = name;
                    }
                    sb.Append(word);
                    break;
            }
        }
        return sb.ToString();
    }

    /// <summary>The end of a reference; the name of a sheet in apostrophes may have a bracket in it.</summary>
    private static int Close(string s, int from)
    {
        var isQuoted = false;
        for (var i = from + 1; i < s.Length; i++)
        {
            if (s[i] == '\'')
            {
                isQuoted = !isQuoted;
            }
            else if (s[i] == ']' && !isQuoted)
            {
                return i;
            }
        }
        return -1;
    }

    private static string? Function(string name, string formula, int bracket)
    {
        if (name.StartsWith("COM.MICROSOFT.", StringComparison.OrdinalIgnoreCase))
        {
            // Excel writes its own newer functions like that, and others do as well.
            var own = name["COM.MICROSOFT.".Length..];
            return own.Equals("SINGLE", StringComparison.OrdinalIgnoreCase) ? "_xlfn.SINGLE" : own.Equals("ANCHORARRAY", StringComparison.OrdinalIgnoreCase) ? "_xlfn.ANCHORARRAY" : own;
        }
        if (name.Equals("INDIRECT", StringComparison.OrdinalIgnoreCase) && Quoted().Matches(formula).Any(m => OtherReference().IsMatch(m.Value)))
        {
            // INDIRECT("Sheet1.A1"): the address is put together as a text, the way of the other program.
            return null;
        }
        if (Names.TryGetValue(name, out var other))
        {
            return NeedAll.Contains(name) && Arguments(formula, bracket) < (name.StartsWith('F') ? 4 : 3) ? null : other;
        }
        if (name.Equals("CEILING", StringComparison.OrdinalIgnoreCase) || name.Equals("FLOOR", StringComparison.OrdinalIgnoreCase))
        {
            // With the third argument negative numbers are rounded in another way.
            return Arguments(formula, bracket) == 2 ? name : null;
        }
        return name.StartsWith("ORG.", StringComparison.OrdinalIgnoreCase) || name.StartsWith("COM.", StringComparison.OrdinalIgnoreCase) || name.StartsWith("LEGACY.", StringComparison.OrdinalIgnoreCase) ? null : name;
    }

    private static int Arguments(string s, int bracket)
    {
        var (deep, count, isQuoted, isEmpty) = (0, 1, false, true);
        for (var i = bracket; i < s.Length; i++)
        {
            var c = s[i];
            if (c == '"')
            {
                isQuoted = !isQuoted;
                isEmpty = false;
            }
            else if (!isQuoted && c is '(' or '[' or '{')
            {
                isEmpty &= deep++ == 0;
            }
            else if (!isQuoted && c is ')' or ']' or '}')
            {
                if (--deep == 0)
                {
                    return isEmpty ? 0 : count;
                }
            }
            else if (!isQuoted && c == ';' && deep == 1)
            {
                count++;
                isEmpty = false;
            }
            else if (c != ' ')
            {
                isEmpty = false;
            }
        }
        return count;
    }

    /// <summary>{1;2|3;4}: the columns are divided by semicolons, the rows by strokes.</summary>
    private static string? Array(string s, ref int i)
    {
        var sb = new StringBuilder();
        for (var isQuoted = false; i < s.Length; i++)
        {
            var c = s[i];
            if (c == '"')
            {
                isQuoted = !isQuoted;
            }
            sb.Append(isQuoted ? c : c switch { ';' => ',', '|' => ';', _ => c });
            if (c == '}' && !isQuoted)
            {
                i++;
                return sb.ToString();
            }
        }
        return null;
    }

    // ---- References ----

    [GeneratedRegex(@"\G(?:\$?(?<sheet>'(?:[^']|'')*'|[^.'\[\]#$:]*))?\.(?:(?<col>\$?[A-Za-z]{1,3})?(?<row>\$?\d{1,7})?)(?=$|:)", RegexOptions.CultureInvariant)]
    private static partial Regex Corner();

    /// <summary>".A1:.B2", "$'My sheet'.$A$1", "Sheet1.A1:Sheet3.B2". Null when it leads to another file, or is beyond the edge.</summary>
    internal static string? Reference(string text, NewBook book)
    {
        if (text.Contains("#REF!", StringComparison.OrdinalIgnoreCase))
        {
            return "#REF!";
        }
        if (Corner().Match(text) is not { Success: true, Length: > 1 } a)
        {
            return null;
        }
        Match? b = null;
        if (a.Length < text.Length)
        {
            b = Corner().Match(text, a.Length + 1);
            if (!b.Success || b.Index + b.Length != text.Length)
            {
                return null;
            }
        }
        var sheet = SheetOf(a, book, out var isGood);
        var last = b is null ? null : SheetOf(b, book, out isGood) is var second && !isGood ? null : second;
        if (!isGood || sheet is null && a.Groups["sheet"].Length > 0)
        {
            return null;
        }
        if (a.Groups["col"].Length == 0 && a.Groups["row"].Length == 0)
        {
            return null;
        }
        string Cell(Match m) => (m.Groups["col"].Value + m.Groups["row"].Value).ToUpperInvariant();
        var (from, to) = (Cell(a), b is null ? null : Cell(b));
        if (to is not null && (a.Groups["col"].Length > 0 != b!.Groups["col"].Length > 0 || a.Groups["row"].Length > 0 != b.Groups["row"].Length > 0))
        {
            return null;
        }
        if (a.Groups["col"].Length == 0 || a.Groups["row"].Length == 0)
        {
            // Whole columns or rows are always written with both ends.
            to ??= from;
        }
        if (!A1.TryRange((to is null ? from : from + ":" + to).Replace("$", "", StringComparison.Ordinal), out _))
        {
            return null;
        }
        var prefix = sheet is null ? "" : Printer.SheetPrefix(new SheetSpec(sheet, last is null || last == sheet ? null : last));
        return prefix + from + (to is null ? "" : ":" + to);
    }

    private static string? SheetOf(Match m, NewBook book, out bool isGood)
    {
        var name = m.Groups["sheet"].Value;
        isGood = true;
        if (name.Length == 0)
        {
            return null;
        }
        name = name.StartsWith('\'') ? name[1..^1].Replace("''", "'", StringComparison.Ordinal) : name;
        var known = book.NameOf(name);
        isGood = known is not null;
        return known;
    }

    /// <summary>Cells written like "Sheet1.A1:Sheet1.C5 Sheet1.E1"; the number of their sheet comes with them.</summary>
    public static List<(int Sheet, Area Area)> Cells(string? text, NewBook book, int home = -1)
    {
        var all = new List<(int, Area)>();
        foreach (var one in Apart(text ?? "").Take(20_000))
        {
            // A single cell, and in names also without a sheet: ".A1".
            if (Corner().Match(one) is not { Success: true, Length: > 1 } a)
            {
                continue;
            }
            var sheet = SheetOf(a, book, out var isGood);
            var number = sheet is null ? home : book.Sheets.FindIndex(s => s.Name == sheet);
            var b = a.Length < one.Length ? Corner().Match(one, a.Length + 1) : a;
            string Cell(Match m) => (m.Groups["col"].Value + m.Groups["row"].Value).Replace("$", "", StringComparison.Ordinal).ToUpperInvariant();
            if (isGood && number >= 0 && b.Success && A1.TryRange(Cell(a) + ":" + Cell(b), out var area))
            {
                all.Add((number, area));
            }
        }
        return all;
    }

    /// <summary>Divides a list at the blanks that do not stand in the name of a sheet.</summary>
    private static IEnumerable<string> Apart(string text)
    {
        var (from, isQuoted) = (0, false);
        for (var i = 0; i <= text.Length; i++)
        {
            if (i < text.Length && text[i] == '\'')
            {
                isQuoted = !isQuoted;
            }
            else if (i == text.Length || text[i] == ' ' && !isQuoted)
            {
                if (i > from)
                {
                    yield return text[from..i];
                }
                from = i + 1;
            }
        }
    }
}
