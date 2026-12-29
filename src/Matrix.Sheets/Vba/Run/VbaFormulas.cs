// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Vba.Run;

/// <summary>How a formula is written: in English, by row and column numbers, or in the language of the workbook.</summary>
internal enum VbaWay { English, Numbered, Local }

/// <summary>Formulas a macro writes. None of them gets into a cell without having been looked at: they may not reach out of the workbook.</summary>
internal static partial class VbaFormulas
{
    public static VbaWay WayOf(string member) => member.Contains("R1C1", StringComparison.OrdinalIgnoreCase) ? VbaWay.Numbered : member.Contains("Local", StringComparison.OrdinalIgnoreCase) ? VbaWay.Local : VbaWay.English;

    /// <summary>What leads out of the workbook in a formula; null when nothing does, or when it is no formula at all.</summary>
    public static MacroBarrier? Barrier(string text, VbaWay way, Workbook book) => Read(text, way, book, 0, 0) is { } tree ? MacroFence.Find(tree, book, null, _ => false) : OtherProgram().Match(text) is { Success: true } m ? new MacroBarrier("macro.outside", m.Groups[1].Value + "|") : null;

    /// <summary>A text that is a call to another program once it stands in a cell.</summary>
    public static bool AsksOtherProgram(string text) => OtherProgram().IsMatch(text);

    /// <summary>"=cmd|'/c calc'!A1" would ask another program for something. It is no formula here, and never comes that far.</summary>
    [GeneratedRegex(@"^=[\s+\-@(]*('[^'|]*|[\p{L}\p{N}_.]+)\|", RegexOptions.CultureInvariant)]
    private static partial Regex OtherProgram();

    /// <summary>The formula, understood for a cell; null when it is wrong.</summary>
    public static Node? Read(string text, VbaWay way, Workbook book, int row, int col)
    {
        if (Matrix.Common.Ooxml.OoxmlPackage.Proper(text) != text)
        {
            // Letters no file can hold: the workbook could not be saved any more.
            return null;
        }
        if (way == VbaWay.Numbered)
        {
            if (Plain(text, row, col) is not { } plain)
            {
                return null;
            }
            text = plain;
        }
        return Parser.TryParse(text[1..], way == VbaWay.Local ? FormulaSyntax.For(book.Culture.TwoLetterISOLanguageName) : FormulaSyntax.English, row, col, out var tree) ? tree : null;
    }

    [GeneratedRegex(@"\G(?:(?<r>[Rr])(?<row>\[-?\d{1,7}\]|\d{1,7})?)?(?:(?<c>[Cc])(?<col>\[-?\d{1,5}\]|\d{1,5})?)?(?![\p{L}\p{N}_.(\[!])", RegexOptions.CultureInvariant)]
    private static partial Regex Reference();

    /// <summary>R[-1]C2 as it is called in the cell it is meant for; null when that would be beyond the edge.</summary>
    public static string? Plain(string text, int row, int col)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < text.Length;)
        {
            var c = text[i];
            if (c is '"' or '\'')
            {
                var end = text.IndexOf(c, i + 1);
                end = end < 0 ? text.Length : end + 1;
                sb.Append(text, i, end - i);
                i = end;
                continue;
            }
            if (c == '[')
            {
                // The columns of a table.
                var deep = 0;
                var from = i;
                do
                {
                    deep += text[i] == '[' ? 1 : text[i] == ']' ? -1 : 0;
                    i++;
                }
                while (deep > 0 && i < text.Length);
                sb.Append(text, from, i - from);
                continue;
            }
            if (!char.IsLetter(c) && c is not ('_' or '\\'))
            {
                if (char.IsDigit(c))
                {
                    // 1E5 has no column in it.
                    while (i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] == '.'))
                    {
                        sb.Append(text[i++]);
                    }
                    continue;
                }
                sb.Append(c);
                i++;
                continue;
            }
            if (Reference().Match(text, i) is { Success: true, Length: > 0 } m)
            {
                i += m.Length;
                var (hasRow, hasCol) = (m.Groups["r"].Success, m.Groups["c"].Success);
                if (One(m.Groups["row"].Value, row, A1.MaxRows) is not { } r || One(m.Groups["col"].Value, col, A1.MaxCols) is not { } k)
                {
                    return null;
                }
                var name = hasRow && hasCol ? Col(k) + Row(r) : hasRow ? Row(r) : Col(k);
                sb.Append(name);
                if (!hasRow || !hasCol)
                {
                    // A whole row: "3:3", or "3:5" when another one follows.
                    if (i < text.Length && text[i] == ':' && Reference().Match(text, i + 1) is { Success: true, Length: > 0 } n && n.Groups["r"].Success == hasRow && n.Groups["c"].Success == hasCol)
                    {
                        i += n.Length + 1;
                        if (One(n.Groups["row"].Value, row, A1.MaxRows) is not { } r2 || One(n.Groups["col"].Value, col, A1.MaxCols) is not { } k2)
                        {
                            return null;
                        }
                        name = hasRow ? Row(r2) : Col(k2);
                    }
                    sb.Append(':').Append(name);
                }
                continue;
            }
            while (i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] is '_' or '.' or '\\' or '?'))
            {
                sb.Append(text[i++]);
            }
        }
        return sb.ToString();

        static string Row((int At, bool Fixed) r) => (r.Fixed ? "$" : "") + (r.At + 1).ToString(CultureInfo.InvariantCulture);
        static string Col((int At, bool Fixed) c) => (c.Fixed ? "$" : "") + A1.Col(c.At);
        static (int At, bool Fixed)? One(string written, int here, int most)
        {
            var isFixed = written.Length > 0 && written[0] != '[';
            var at = written.Length == 0 ? here : isFixed ? int.Parse(written, CultureInfo.InvariantCulture) - 1 : here + int.Parse(written.AsSpan(1, written.Length - 2), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            return at >= 0 && at < most ? (at, isFixed) : null;
        }
    }
}
