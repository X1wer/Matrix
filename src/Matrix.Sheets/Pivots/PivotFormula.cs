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

    private PivotFormula(Node tree, IReadOnlyList<PivotName> names, string text) => (_tree, Names, Text) = (tree, names, text);

    public IReadOnlyList<PivotName> Names { get; }

    /// <summary>As it stands in the file.</summary>
    public string Text { get; }

    // ---- As the user types it ----

    /// <summary>
    /// Functions that are not offered here: Excel does not take them (tried with Excel 2024, all that this program has), because they ask for cells where only sums are to be had; or it takes them, but
    /// there is nothing for them to look at.
    /// </summary>
    private static readonly HashSet<string> NotHere =
    [
        "AGGREGATE", "AREAS", "AVERAGEIF", "AVERAGEIFS", "COLUMN", "COLUMNS", "COUNTBLANK", "COUNTIF", "COUNTIFS", "DAVERAGE", "DCOUNT", "DCOUNTA", "DGET", "DMAX", "DMIN", "DPRODUCT", "DSTDEV", "DSTDEVP", "DSUM", "DVAR", "DVARP", "HLOOKUP",
        "HYPERLINK", "INFO", "ISOMITTED", "LOOKUP", "MATCH", "MAXIFS", "MINIFS", "RANK", "RANK.AVG", "RANK.EQ", "REGEXREPLACE", "REGEXTEST", "ROW", "ROWS", "SHEET", "SHEETS", "SUBTOTAL", "SUMIF", "SUMIFS", "VLOOKUP", "XMATCH",
    ];

    /// <summary>These may give cells or several values, but with sums they give one.</summary>
    private static readonly HashSet<string> Here = ["IF", "IFERROR", "IFNA", "IFS", "CHOOSE", "SWITCH"];

    private static bool IsHere(FunctionInfo f) => Here.Contains(f.Name) || f is { Body: not null, Volatile: false, ReturnsArray: false, ReturnsReference: false } && !NotHere.Contains(f.Name);

    /// <summary>Nothing is in it that the program would not let the user type.</summary>
    public bool IsOffered => !Rewriter.Any(_tree, n => n is CallNode { Function: { } f } && !IsHere(f));

    /// <summary>Reads what the user has typed: names of fields may stand there as they are ("Net price * 2"), or in apostrophes.</summary>
    /// <param name="fields">The names of all fields there are.</param>
    /// <exception cref="EditRefusedException">It cannot be worked out; the reason is told.</exception>
    public static PivotFormula Typed(string text, IReadOnlyList<string> fields, FormulaSyntax syntax)
    {
        static EditRefusedException Wrong(string key, params object[] args) => new("pivot.formula." + key, args);
        text = text.Trim();
        text = text.StartsWith('=') ? text[1..].Trim() : text;
        if (text.Length == 0)
        {
            throw Wrong("none");
        }
        if (text.Length > 4000 || text.Contains(Stem, StringComparison.OrdinalIgnoreCase))
        {
            throw Wrong("wrong");
        }
        var byLength = fields.OrderByDescending(f => f.Length).ToList();
        var names = new List<PivotName>();
        var sb = new StringBuilder();
        void Name(string field)
        {
            var at = names.FindIndex(n => string.Equals(n.Field, field, StringComparison.OrdinalIgnoreCase));
            if (at < 0)
            {
                at = names.Count;
                names.Add(new PivotName(field, null));
            }
            sb.Append(Stem).Append(at.ToString(CultureInfo.InvariantCulture)).Append('x');
        }
        static bool IsInWord(char c) => char.IsLetterOrDigit(c) || c == '_';
        for (var i = 0; i < text.Length;)
        {
            var from = i;
            if (text[i] == '"')
            {
                for (i++; i < text.Length && (text[i] != '"' || i + 1 < text.Length && text[i + 1] == '"'); i += text[i] == '"' ? 2 : 1)
                {
                }
                i++;
                sb.Append(i > text.Length ? throw Wrong("wrong") : text[from..i]);
                continue;
            }
            if (text[i] == '\'')
            {
                var name = new StringBuilder();
                for (i++; i < text.Length && (text[i] != '\'' || i + 1 < text.Length && text[i + 1] == '\''); i += text[i] == '\'' ? 2 : 1)
                {
                    name.Append(text[i]);
                }
                i++;
                Name(i > text.Length ? throw Wrong("wrong") : byLength.Find(f => string.Equals(f, name.ToString(), StringComparison.OrdinalIgnoreCase)) ?? throw Wrong("noField", name.ToString()));
                continue;
            }
            // The longest name that stands here, unless it is only the beginning of a word, or the name of a function.
            var isStart = i == 0 || !IsInWord(text[i - 1]) || !IsInWord(text[i]);
            // One that begins with something else than a letter or a digit has to stand in apostrophes: a column may be called "%".
            var here = !isStart || !IsInWord(text[i]) ? null : byLength.Find(f => string.Compare(text, i, f, 0, f.Length, StringComparison.OrdinalIgnoreCase) == 0 && i + f.Length <= text.Length && (i + f.Length == text.Length || !IsInWord(f[^1]) || !IsInWord(text[i + f.Length])));
            if (here is not null && !(text[(i + here.Length)..].TrimStart().StartsWith('(') && FunctionTable.Find(here, syntax.Hungarian) is not null) && !(char.IsAsciiDigit(here[0]) && here.All(char.IsAsciiDigit)))
            {
                Name(here);
                i += here.Length;
                continue;
            }
            if (char.IsLetter(text[i]) || text[i] == '_')
            {
                while (i < text.Length && (IsInWord(text[i]) || text[i] == '.'))
                {
                    i++;
                }
                var word = text[from..i];
                if (!text[i..].TrimStart().StartsWith('(') && word.ToUpperInvariant() is not ("TRUE" or "FALSE" or "IGAZ" or "HAMIS"))
                {
                    throw Wrong("noField", word);
                }
                sb.Append(word);
                continue;
            }
            if (char.IsAsciiDigit(text[i]))
            {
                while (i < text.Length && (char.IsAsciiDigit(text[i]) || text[i] == syntax.Decimal && i + 1 < text.Length && char.IsAsciiDigit(text[i + 1])))
                {
                    i++;
                }
                if (syntax.Decimal != '.' && i + 1 < text.Length && text[i] == '.' && char.IsAsciiDigit(text[i + 1]))
                {
                    throw Wrong("point");
                }
                sb.Append(text, from, i - from);
                continue;
            }
            sb.Append(text[i++]);
        }
        Node tree;
        try
        {
            tree = Parser.Parse(sb.ToString(), syntax, 0, 0);
        }
        catch (FormulaException e)
        {
            throw e.Function is { } f ? Wrong("arguments", syntax.Hungarian ? f.Hungarian : f.Name) : Wrong("wrong");
        }
        FunctionInfo? not = null;
        if (Rewriter.Any(tree, n => n is CallNode { Function: { } f } && !IsHere(f) && (not = f) is not null))
        {
            throw Wrong("function", syntax.Hungarian ? not!.Hungarian : not!.Name);
        }
        if (IsForeign(tree))
        {
            throw Wrong("wrong");
        }
        var made = new PivotFormula(tree, names, "");
        // What is going to stand in the file has to say the same to whoever reads it.
        return Read(made.Write(FormulaSyntax.InFile), n => fields.Contains(n, StringComparer.OrdinalIgnoreCase)) is { } read && read.Names.Select(n => n.Field).SequenceEqual(names.Select(n => n.Field), StringComparer.OrdinalIgnoreCase) ? read : throw Wrong("wrong");
    }

    /// <summary>The text of the formula in the way of a file or of a language.</summary>
    /// <param name="fields">All fields there are, for a text the user may change: "Price/Pieces" is one name where a column is called like that.</param>
    public string Write(FormulaSyntax syntax, IReadOnlyList<string>? fields = null)
    {
        string Text(bool always)
        {
            var text = Printer.Print(_tree, syntax, 0, 0);
            for (var i = Names.Count - 1; i >= 0; i--)
            {
                text = text.Replace(Stem + i.ToString(CultureInfo.InvariantCulture) + "x", Quoted(Names[i], syntax, always), StringComparison.Ordinal);
            }
            return text;
        }
        var made = Text(false);
        return fields is null || syntax.File || Says(made, fields, syntax) ? made : Text(true);
    }

    /// <summary>Whether a text means this formula, should it be typed.</summary>
    private bool Says(string text, IReadOnlyList<string> fields, FormulaSyntax syntax)
    {
        try
        {
            return string.Equals(Typed(text, fields, syntax).Text, Write(FormulaSyntax.InFile), StringComparison.OrdinalIgnoreCase);
        }
        catch (EditRefusedException)
        {
            return false;
        }
    }

    private static string Quoted(PivotName name, FormulaSyntax syntax, bool always)
    {
        // A name that could be read as something else stands in apostrophes; on the screen words with letters of any language go without.
        static bool IsLetter(char c, bool any) => any ? char.IsLetter(c) : char.IsAsciiLetter(c);
        bool Plain(string s) => !always && IsLetter(s[0], !syntax.File) && s.All(c => IsLetter(c, !syntax.File) || char.IsAsciiDigit(c) || c == '_') && s.ToUpperInvariant() is not ("TRUE" or "FALSE" or "IGAZ" or "HAMIS");
        string One(string s) => s.Length > 0 && Plain(s) ? s : "'" + s.Replace("'", "''", StringComparison.Ordinal) + "'";
        return name.Item is { } item ? One(name.Field) + "[" + One(item) + "]" : One(name.Field);
    }

    /// <summary>The same formula after a field it stands on has got another name.</summary>
    public PivotFormula Renamed(string old, string name)
    {
        var made = new PivotFormula(_tree, [.. Names.Select(n => string.Equals(n.Field, old, StringComparison.OrdinalIgnoreCase) ? n with { Field = name } : n)], "");
        return new PivotFormula(made._tree, made.Names, made.Write(FormulaSyntax.InFile));
    }

    /// <summary>Its results will hardly be whole numbers.</summary>
    public bool Divides => Rewriter.Any(_tree, n => n is BinaryNode { Op: Op.Div } or PercentNode || n is NumberNode x && x.Value != Math.Floor(x.Value));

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
        return IsForeign(tree) ? null : new PivotFormula(tree, names, text);
    }

    /// <summary>There is more in it than numbers, the names found, and what can be worked out from them: cells, for example, or names of the workbook.</summary>
    private static bool IsForeign(Node tree) => Rewriter.Any(tree, n => n switch
    {
        BinaryNode b => b.Op is Op.Range or Op.Intersect or Op.Union,
        NumberNode or TextNode or BoolNode or ErrorNode or MissingNode or ParenNode or UnaryNode or PercentNode => false,
        NameNode name => name.Sheet is not null || !name.Name.StartsWith(Stem, StringComparison.Ordinal),
        CallNode call => call.Function is null || call.Args.Count < call.Function.Min || call.Args.Count > call.Function.Max,
        _ => true,
    });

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
