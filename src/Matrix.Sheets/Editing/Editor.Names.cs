// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Xml.Linq;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Editing;

/// <summary>
/// Names for cells, numbers and formulas. As in Excel the protection of sheets and of the workbook does not concern them: a name changes no cell and shows no formula of one.
/// </summary>
public sealed partial class Editor
{
    /// <summary>What a name can be called. S, O and S1O1 are for a Hungarian Excel what R, C and R1C1 are for an English one, and a file has to be good for both.</summary>
    public static bool IsValidName(string name) => name.Length is > 0 and < 256 && (char.IsLetter(name[0]) || name[0] is '_' or '\\') && name.All(c => char.IsLetterOrDigit(c) || c is '_' or '.' or '\\' or '?')
        && !A1.TryCell(name, out _, out _) && ExcelRules.IsName(name) && !(name[0] is 'S' or 's' or 'O' or 'o' && OtherPlace().IsMatch(name)) && name.ToUpperInvariant() is not ("TRUE" or "FALSE" or "IGAZ" or "HAMIS")
        && !name.StartsWith("_xl", StringComparison.OrdinalIgnoreCase) && !(name.Length == 2 && name[0] == '\\' && char.IsLetterOrDigit(name[1]));

    [System.Text.RegularExpressions.GeneratedRegex("^[Ss]?[0-9]*[Oo]?[0-9]*$")]
    private static partial System.Text.RegularExpressions.Regex OtherPlace();

    /// <summary>
    /// The name belongs to a slicer or a timeline: Excel keeps one for each, and formulas may use it. When it is called differently, stands for something else or is gone,
    /// the whole file is damaged for Excel. It goes when the slicer goes.
    /// </summary>
    public bool IsOfSlicer(DefinedName name) => name.Scope is null && Book.Slicers.Caches.Any(c => string.Equals(c.Name, name.Name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Gives an area a name, or changes what an existing name means.</summary>
    public void DefineName(string name, Sheet sheet, Area area)
    {
        using var note = Note(sheet, area, () => new NameStep(name));
        if (!IsValidName(name) || Book.FindTable(name) is not null)
        {
            throw new EditRefusedException(IsValidName(name) ? "refused.nameTaken" : "refused.name", name);
        }
        CheckSlicer(Book.FindName(name, null));
        Do("undo.name", sheet, area, () =>
        {
            var now = DefinedName.From(name, null, Printer.SheetPrefix(new SheetSpec(sheet.Name)) + A1.AbsRange(area));
            // It keeps what is written about it.
            now = Book.FindName(name, null) is { Scope: null } old ? now with { Attributes = old.Attributes } : now;
            Book.SetNames([.. Book.Names.Where(n => !(n.Scope is null && string.Equals(n.Name, name, StringComparison.OrdinalIgnoreCase))), now]);
        });
    }

    /// <summary>
    /// Makes a name for cells, for a number or for a formula; or changes one, which the formulas that use it follow when it is called differently.
    /// </summary>
    /// <param name="old">The name that is changed; null for a new one.</param>
    /// <param name="name">What it is called from now on.</param>
    /// <param name="text">What it stands for, as typed: "=B2:B9", "27%", "=B2*1,27". Null leaves that as it is.</param>
    /// <param name="sheet">The sheet cells without the name of one are on.</param>
    /// <param name="at">The cell that addresses without a $ sign are counted from, in a name that has such already. In any other they are taken as they are.</param>
    /// <param name="scope">The only sheet that knows it; null for all of them. One that is there keeps its own.</param>
    /// <param name="comment">What it is for; null leaves that as it is.</param>
    public void SetName(DefinedName? old, string name, string? text, Sheet sheet, CellPos at, Sheet? scope = null, string? comment = null)
    {
        name = name.Trim();
        scope = old is null ? scope : old.Scope;
        using var note = Note(sheet, Area.Of(at.Row, at.Col), () => new NameFormulaStep(name, text) { Old = old?.Name, Scope = scope?.Name, Comment = comment });
        if (!sheet.IsWorksheet)
        {
            throw new EditRefusedException("refused.notWorksheet");
        }
        CheckSlicer(old);
        if (!IsValidName(name))
        {
            throw new EditRefusedException("refused.name", name);
        }
        var isRenamed = old is not null && !string.Equals(old.Name, name, StringComparison.OrdinalIgnoreCase);
        if (Book.FindTable(name) is not null || Book.Names.Any(n => !ReferenceEquals(n, old) && string.Equals(n.Name, name, StringComparison.OrdinalIgnoreCase) && (n.Scope == scope || isRenamed)))
        {
            // Another one of the same name on another sheet is allowed, as in Excel; but a formula must not come to mean that one because of a new name.
            throw new EditRefusedException("refused.nameTaken", name);
        }
        var tree = text is null ? old?.Tree : NameTree(old, text, sheet, at);
        if (text is not null || isRenamed)
        {
            CheckCircle(old, name, scope, tree);
        }
        CheckFence(tree, sheet);
        if (comment?.Length > 255)
        {
            throw new EditRefusedException("refused.nameComment");
        }
        if (isRenamed)
        {
            CheckReadable(null, old!.Name);
        }
        Do("undo.name", sheet, Area.Of(at.Row, at.Col), () =>
        {
            var index = old is null ? -1 : Book.Names.ToList().FindIndex(n => ReferenceEquals(n, old));
            if (isRenamed)
            {
                Rename(old!, name);
            }
            // The formulas of other names may have been rewritten meanwhile.
            var known = index < 0 ? null : Book.Names[index];
            var now = tree is null ? known! with { Name = name } : new DefinedName(name, scope, "", null!).WithTree(isRenamed ? Renamed(tree, old!, name, scope) : tree) with { Attributes = known?.Attributes ?? [] };
            if (comment is not null)
            {
                now = now with { Attributes = [.. now.Attributes.Where(a => a.Name.LocalName != "comment"), .. comment.Trim() is { Length: > 0 } said ? (XAttribute[])[new XAttribute("comment", said)] : []] };
            }
            if (known is not null && now.Name == known.Name && now.Text == known.Text && now.Attributes.Select(a => a.ToString()).SequenceEqual(known.Attributes.Select(a => a.ToString())))
            {
                return;
            }
            Book.SetNames(index < 0 ? [.. Book.Names, now] : [.. Book.Names.Select((n, i) => i == index ? now : n)]);
        });
        note?.Keep();
    }

    private void CheckSlicer(DefinedName? name)
    {
        if (name is not null && IsOfSlicer(name))
        {
            throw new EditRefusedException("refused.nameOfSlicer", name.Name);
        }
    }

    /// <summary>What a typed definition means, as a formula.</summary>
    private Node NameTree(DefinedName? old, string text, Sheet sheet, CellPos at)
    {
        text = text.Trim();
        if (text.Length == 0)
        {
            throw new EditRefusedException("refused.nameEmpty");
        }
        var isMoving = old?.Tree is { } was && IsMoving(was);
        Node tree;
        if (text[0] == '=')
        {
            tree = Typed.Read(Book, sheet, text, Syntax, isMoving ? at.Row : 0, isMoving ? at.Col : 0).Tree!;
        }
        else
        {
            var value = InputParser.Parse(text, Book.Culture, Book.Date1904, Book.Now()).Value;
            // "27%" stays what it is, and a day becomes its number.
            tree = value.IsNumber && Parser.TryParse(text, Syntax, 0, 0, out var written) && written is NumberNode or PercentNode { Arg: NumberNode } or UnaryNode { Arg: NumberNode } ? written!
                : value.IsNumber ? new NumberNode(value.Number) : value.IsBool ? new BoolNode(value.Bool) : new TextNode(value.Text);
        }
        if (Rewriter.Any(tree, n => n is TableNode { Table: "" } or TextNode { Value.Length: > 255 }))
        {
            throw new EditRefusedException("refused.nameRow");
        }
        // Cells are meant for good, and those of this sheet: elsewhere the name is to say the same.
        var here = new SheetSpec(sheet.Name);
        tree = Rewriter.Rewrite(tree, n => n is not AreaNode a ? n
            : (isMoving ? a : a with { Row1 = a.Row1 with { Abs = true }, Col1 = a.Col1 with { Abs = true }, Row2 = a.Row2 with { Abs = true }, Col2 = a.Col2 with { Abs = true } }) with { Sheet = a.Sheet ?? here });
        return Printer.Print(tree, FormulaSyntax.InFile, 0, 0).Length > 8000 ? throw new EditRefusedException("refused.nameLong") : tree;
    }

    /// <summary>It has addresses without a $ sign: what it means depends on where it is used.</summary>
    public static bool IsMoving(Node tree) => Rewriter.Any(tree, n => n is AreaNode a && (a.Shape != AreaShape.Cols && !(a.Row1.Abs && a.Row2.Abs) || a.Shape != AreaShape.Rows && !(a.Col1.Abs && a.Col2.Abs)));

    /// <summary>A name must not be worked out from itself, over others or directly.</summary>
    private void CheckCircle(DefinedName? old, string name, Sheet? scope, Node? tree)
    {
        var open = new Stack<(Node? Tree, Sheet? Home)>([(tree, scope)]);
        var seen = new HashSet<DefinedName>(ReferenceEqualityComparer.Instance);
        while (open.TryPop(out var next))
        {
            if (next.Tree is null)
            {
                continue;
            }
            FormulaTrace.NamesIn(next.Tree, [], (used, spec) =>
            {
                var home = spec is null ? next.Home : spec.Book is null ? Book.FindSheet(spec.Name) : null;
                var meant = spec?.Book is null ? Book.FindName(used, home) : null;
                if (meant is null && string.Equals(used, name, StringComparison.OrdinalIgnoreCase) || meant is not null && ReferenceEquals(meant, old))
                {
                    throw new EditRefusedException("refused.nameCircle", name);
                }
                if (meant is not null && seen.Add(meant))
                {
                    open.Push((meant.Tree, meant.Scope));
                }
            });
        }
    }

    /// <summary>"[0]!Sales": a name of this very workbook, the way Excel writes it into charts.</summary>
    private static bool IsOwnBook(SheetSpec? spec) => spec is { Book: "[0]", Name.Length: 0 };

    private Node Renamed(Node tree, DefinedName old, string name, Sheet? home) => Rewriter.RenameNames(tree, (used, spec) => IsOwnBook(spec) ? ReferenceEquals(Book.FindName(used, null), old) : ReferenceEquals(Book.FindName(used, spec is null ? home : spec.Book is null ? Book.FindSheet(spec.Name) : null), old) && spec?.Book is null, name);

    /// <summary>Everything that uses the name says the new one.</summary>
    private void Rename(DefinedName old, string name)
    {
        // Looked up before anything changes: the names themselves are among what is rewritten.
        var all = Book.Names;
        bool IsMeant(string used, SheetSpec? spec, Sheet? home)
        {
            if (IsOwnBook(spec))
            {
                (spec, home) = (null, null);
            }
            if (spec?.Book is not null || !string.Equals(used, old.Name, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            var on = spec is null ? home : Book.FindSheet(spec.Name);
            return old.Scope is null ? on is null || !all.Any(n => n.Scope == on && string.Equals(n.Name, used, StringComparison.OrdinalIgnoreCase)) : old.Scope == on;
        }
        var area = old.Tree is AreaNode a && a.At(0, 0) is { } cells && (a.Sheet is null ? old.Scope : a.Sheet.Book is null ? Book.FindSheet(a.Sheet.Name) : null) is { } sheet ? (sheet, cells) : ((Sheet, Area)?)null;
        Everywhere((node, from, _) => Rewriter.RenameNames(node, (used, spec) => IsMeant(used, spec, from.Sheet), name), null,
            source => area is var (on, at) && IsMeant(source, null, null) ? (name, on, at) : null);
    }

    public void DeleteName(DefinedName name, Sheet sheet)
    {
        using var note = Note(sheet, [], () => new DeleteNameStep(name.Name) { Scope = name.Scope?.Name });
        CheckSlicer(name);
        Do("undo.name", sheet, Area.Of(0, 0), () => Book.SetNames([.. Book.Names.Where(n => !(n.Scope == name.Scope && string.Equals(n.Name, name.Name, StringComparison.OrdinalIgnoreCase)))]));
    }

    /// <summary>What a name stands for, as it can be typed again; the addresses in one that depends on its place are those for the given cell.</summary>
    public string NameText(DefinedName name, CellPos at) => name.Tree is not { } tree ? name.Text : tree switch
    {
        NumberNode or PercentNode { Arg: NumberNode } or UnaryNode { Arg: NumberNode } => Printer.Print(tree, Syntax, 0, 0),
        TextNode t when !IsFormula(t.Value) && InputParser.Parse(t.Value, Book.Culture, Book.Date1904, Book.Now()) is { Quoted: false, Value.IsText: true } => t.Value,
        _ => "=" + (IsMoving(tree) ? Printer.Print(tree, Syntax, at.Row, at.Col) : Printer.Print(tree, Syntax, 0, 0)),
    };

    /// <summary>What a name gives when it is used in a cell; null for cells, which are more than one value.</summary>
    public CellValue? NameValue(DefinedName name, Sheet sheet, CellPos at)
    {
        if (name.Tree is not { } tree || tree is AreaNode)
        {
            return null;
        }
        try
        {
            var e = new Eval(Book, name.Scope ?? sheet, at.Row, at.Col);
            var v = e.Run(tree, true);
            return v.Lambda is not null || v.Ref is not null || v.Array is not null || e.Unsupported ? default(CellValue?) : v.Single;
        }
        catch (Exception x) when (x is InsufficientExecutionStackException or FormulaLimitException)
        {
            return ErrorCode.Num;
        }
    }

    /// <summary>One of the names Excel itself uses for a sheet (print area, print titles, filter area); null removes it.</summary>
    private void SetBuiltIn(Sheet sheet, string name, string? text, bool hidden = false)
    {
        var rest = Book.Names.Where(n => !(n.Scope == sheet && string.Equals(n.Name, name, StringComparison.OrdinalIgnoreCase))).ToList();
        if (text is not null)
        {
            var now = DefinedName.From(name, sheet, text);
            rest.Add(hidden ? now with { Attributes = [new XAttribute("hidden", 1)] } : now);
        }
        else if (rest.Count == Book.Names.Count)
        {
            return;
        }
        Book.SetNames(rest);
    }
}
