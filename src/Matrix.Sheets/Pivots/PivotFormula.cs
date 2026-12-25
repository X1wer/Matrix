// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Pivots;

/// <summary>What a formula inside a pivot table stands on: a field, or one item of a field.</summary>
internal readonly record struct PivotName(string Field, string? Item);

/// <summary>
/// The formula of a calculated field ("Amount/Pieces") or item ("Group[Food]+Group[Rent]"). The names of fields and items are taken
/// out of it first, for they may hold anything; what is left is an ordinary formula that knows no cells.
/// </summary>
internal sealed class PivotFormula
{
    private const string Stem = "pivot_";

    private readonly Node _tree;

    private PivotFormula(Node tree, IReadOnlyList<PivotName> names) => (_tree, Names) = (tree, names);

    public IReadOnlyList<PivotName> Names { get; }

    /// <summary>Reads a formula; null when anything in it is not understood.</summary>
    /// <param name="isField">Whether there is a field of that name.</param>
    public static PivotFormula? Read(string text, Func<string, bool> isField)
    {
        var names = new List<PivotName>();
        var sb = new StringBuilder();
        if (text.Length is 0 or > 8192)
        {
            return null;
        }
        // 'It''s a name' or [item], up to the end; null when there is none.
        string? Quoted(ref int i, char end)
        {
            var name = new StringBuilder();
            for (i++; i < text.Length; i++)
            {
                if (text[i] != end)
                {
                    name.Append(text[i]);
                }
                else if (end == '\'' && i + 1 < text.Length && text[i + 1] == end)
                {
                    name.Append(text[i++]);
                }
                else
                {
                    i++;
                    return name.Length == 0 ? null : name.ToString();
                }
            }
            return null;
        }
        for (var i = 0; i < text.Length;)
        {
            var c = text[i];
            var from = i;
            if (c == '"')
            {
                for (i++; i < text.Length && (text[i] != '"' || i + 1 < text.Length && text[i + 1] == '"'); i += text[i] == '"' ? 2 : 1)
                {
                }
                i++;
                if (i > text.Length)
                {
                    return null;
                }
                sb.Append(text, from, i - from);
            }
            else if (char.IsAsciiDigit(c) || c == '.')
            {
                while (i < text.Length && (char.IsAsciiDigit(text[i]) || text[i] == '.'))
                {
                    i++;
                }
                if (i + 1 < text.Length && text[i] is 'e' or 'E' && (char.IsAsciiDigit(text[i + 1]) || i + 2 < text.Length && text[i + 1] is '+' or '-' && char.IsAsciiDigit(text[i + 2])))
                {
                    for (i += 2; i < text.Length && char.IsAsciiDigit(text[i]); i++)
                    {
                    }
                }
                sb.Append(text, from, i - from);
            }
            else if (c == '\'' || c == '_' || char.IsLetter(c))
            {
                string? name;
                if (c == '\'')
                {
                    name = Quoted(ref i, '\'');
                }
                else
                {
                    while (i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] is '_' or '.' or '?' or '\\'))
                    {
                        i++;
                    }
                    name = text[from..i];
                }
                if (name is null)
                {
                    return null;
                }
                string? item = null;
                if (i < text.Length && text[i] == '[')
                {
                    if (i + 1 < text.Length && text[i + 1] == '\'')
                    {
                        i++;
                        item = Quoted(ref i, '\'');
                        if (i >= text.Length || text[i] != ']')
                        {
                            return null;
                        }
                        i++;
                    }
                    else
                    {
                        item = Quoted(ref i, ']');
                        // By its place: Item[1] or Item[-1]; which one that is changes with the order.
                        if (item is null || double.TryParse(item, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
                        {
                            return null;
                        }
                    }
                    if (item is null)
                    {
                        return null;
                    }
                }
                else if (c != '\'' && (i < text.Length && text[i] == '(' || !isField(name) && name.ToUpperInvariant() is "TRUE" or "FALSE"))
                {
                    sb.Append(name);
                    continue;
                }
                if (!isField(name))
                {
                    return null;
                }
                var known = new PivotName(name, item);
                var at = names.FindIndex(n => string.Equals(n.Field, name, StringComparison.OrdinalIgnoreCase) && string.Equals(n.Item, item, StringComparison.OrdinalIgnoreCase));
                if (at < 0)
                {
                    at = names.Count;
                    names.Add(known);
                }
                sb.Append(Stem).Append(at.ToString(CultureInfo.InvariantCulture)).Append('x');
            }
            else
            {
                sb.Append(c);
                i++;
            }
        }
        if (!Parser.TryParse(sb.ToString(), FormulaSyntax.InFile, 0, 0, out var tree) || tree is null)
        {
            return null;
        }
        // Numbers, the names found above, and what can be worked out from them. Neither cells nor names of the workbook.
        var foreign = Rewriter.Any(tree, n => n switch
        {
            NumberNode or TextNode or BoolNode or ErrorNode or MissingNode or ParenNode or UnaryNode or PercentNode or BinaryNode => false,
            NameNode name => name.Sheet is not null || !name.Name.StartsWith(Stem, StringComparison.Ordinal),
            CallNode call => call.Function is null || call.Args.Count < call.Function.Min || call.Args.Count > call.Function.Max,
            _ => true,
        });
        return foreign ? null : new PivotFormula(tree, names);
    }

    /// <summary>The result as pivot tables give it: a number or an error.</summary>
    public CellValue Work(Workbook book, Func<int, CellValue> value)
    {
        Scope? scope = null;
        for (var i = 0; i < Names.Count; i++)
        {
            var v = value(i);
            scope = new Scope(Stem + i.ToString(CultureInfo.InvariantCulture) + "x", v.IsEmpty ? 0.0 : v, scope);
        }
        var eval = new Eval(book, book.Sheets[0], 0, 0);
        var result = eval.One(eval.Run(_tree, false, scope));
        if (eval.Unsupported)
        {
            throw new EditRefusedException("pivot.cannot.calculated");
        }
        return result.IsError ? result : eval.ToNumber(result) is var n && n.IsEmpty ? 0.0 : n;
    }
}
