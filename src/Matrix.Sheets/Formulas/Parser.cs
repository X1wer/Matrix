// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Formulas;

/// <summary>Reads a formula (without its "=" sign) into a tree.</summary>
public sealed class Parser
{
    private const int MaxDepth = 200;

    private readonly string _s;
    private readonly FormulaSyntax _syntax;
    private readonly int _row;
    private readonly int _col;
    private int _i;
    private int _depth;

    private Parser(string text, FormulaSyntax syntax, int hostRow, int hostCol)
    {
        _s = text;
        _syntax = syntax;
        _row = hostRow;
        _col = hostCol;
    }

    public static Node Parse(string text, FormulaSyntax syntax, int hostRow = 0, int hostCol = 0)
    {
        var p = new Parser(text, syntax, hostRow, hostCol);
        var node = p.Expression();
        p.Space();
        if (p._i < text.Length)
        {
            throw p.Bad("unexpected text");
        }
        // 1+1+1+… is one level deeper with every sign. Everything that goes through a formula later does so level by level.
        return text.Length > MaxHeight && Rewriter.Height(node) > MaxHeight ? throw p.Bad("too deep") : node;
    }

    /// <summary>What can stand inside of something else, counted in all; the program would run out of its stack with several thousand.</summary>
    private const int MaxHeight = 1000;

    public static bool TryParse(string text, FormulaSyntax syntax, int hostRow, int hostCol, out Node? node)
    {
        try
        {
            node = Parse(text, syntax, hostRow, hostCol);
            return true;
        }
        catch (FormulaException)
        {
            node = null;
            return false;
        }
    }

    private FormulaException Bad(string what) => new(what, _i);

    private char Now => _i < _s.Length ? _s[_i] : '\0';

    private char Next(int n = 1) => _i + n < _s.Length ? _s[_i + n] : '\0';

    private bool Space()
    {
        var start = _i;
        while (_i < _s.Length && (char.IsWhiteSpace(_s[_i]) || _s[_i] == 0xA0))
        {
            _i++;
        }
        return _i > start;
    }

    // Comparison is weakest, then &, + -, * /, ^, %, the sign, and the reference operators.

    private Node Expression()
    {
        if (++_depth > MaxDepth)
        {
            throw Bad("too deep");
        }
        var left = Concat();
        while (true)
        {
            Space();
            Op op;
            if (Now == '=') { op = Op.Eq; _i++; }
            else if (Now == '<' && Next() == '>') { op = Op.Ne; _i += 2; }
            else if (Now == '<' && Next() == '=') { op = Op.Le; _i += 2; }
            else if (Now == '>' && Next() == '=') { op = Op.Ge; _i += 2; }
            else if (Now == '<') { op = Op.Lt; _i++; }
            else if (Now == '>') { op = Op.Gt; _i++; }
            else
            {
                _depth--;
                return left;
            }
            left = new BinaryNode(op, left, Concat());
        }
    }

    private Node Concat()
    {
        var left = Sum();
        while (true)
        {
            Space();
            if (Now != '&')
            {
                return left;
            }
            _i++;
            left = new BinaryNode(Op.Concat, left, Sum());
        }
    }

    private Node Sum()
    {
        var left = Product();
        while (true)
        {
            Space();
            if (Now is not ('+' or '-'))
            {
                return left;
            }
            var op = Now == '+' ? Op.Add : Op.Sub;
            _i++;
            left = new BinaryNode(op, left, Product());
        }
    }

    private Node Product()
    {
        var left = Power();
        while (true)
        {
            Space();
            if (Now is not ('*' or '/'))
            {
                return left;
            }
            var op = Now == '*' ? Op.Mul : Op.Div;
            _i++;
            left = new BinaryNode(op, left, Power());
        }
    }

    private Node Power()
    {
        var left = Signed();
        while (true)
        {
            Space();
            if (Now != '^')
            {
                return left;
            }
            _i++;
            left = new BinaryNode(Op.Pow, left, Signed());
        }
    }

    private Node Signed()
    {
        Space();
        if (Now is '-' or '+')
        {
            var op = Now;
            _i++;
            if (++_depth > MaxDepth)
            {
                throw Bad("too deep");
            }
            var arg = Signed();
            _depth--;
            return new UnaryNode(op, arg);
        }
        var node = Intersection();
        while (true)
        {
            var back = _i;
            Space();
            if (Now != '%')
            {
                _i = back;
                return node;
            }
            _i++;
            node = new PercentNode(node);
        }
    }

    private Node Intersection()
    {
        var left = RangeOf();
        while (true)
        {
            // A space between two references means the cells they share.
            var back = _i;
            if (!Space() || !IsReference(left) || !StartsReference())
            {
                _i = back;
                return left;
            }
            var right = RangeOf();
            if (!IsReference(right))
            {
                throw Bad("no reference after a space");
            }
            left = new BinaryNode(Op.Intersect, left, right);
        }
    }

    private static bool IsReference(Node n) => n switch
    {
        AreaNode or NameNode or TableNode or SpillNode or PlaceNode or OnSheetNode => true,
        BinaryNode { Op: Op.Range or Op.Intersect or Op.Union } => true,
        ParenNode p => IsReference(p.Arg),
        CallNode c => c.Function?.ReturnsReference == true,
        _ => false,
    };

    private bool StartsReference() => char.IsLetter(Now) || Now is '$' or '\'' or '_' or '(' or '[' or '\\' || Now == '{' && _syntax.Places;

    private Node RangeOf()
    {
        var left = Postfix();
        while (Now == ':')
        {
            _i++;
            var right = Postfix();
            if (left is AreaNode { Shape: AreaShape.Cell } a && right is AreaNode { Shape: AreaShape.Cell, Sheet: null } b)
            {
                left = Ordered(a, b);
            }
            else if (left is OnSheetNode named && IsReference(right))
            {
                left = new OnSheetNode(named.Sheet, new BinaryNode(Op.Range, named.Area, right));
            }
            else if (IsCorner(left) && IsCorner(right))
            {
                // The sheet stands in front of the first corner only.
                left = new BinaryNode(Op.Range, left, _syntax.Places ? On(left, right) : right);
            }
            else
            {
                throw Bad("no reference around ':'");
            }
        }
        return left;
    }

    /// <summary>What can stand beside a colon; of the errors only the one for a deleted cell.</summary>
    private static bool IsCorner(Node n) => IsReference(n) || n is CallNode { Name: "IF" or "CHOOSE" } or ErrorNode { Code: ErrorCode.Ref };

    private static Node On(Node first, Node second) => (first is AreaNode a ? a.Sheet : first is PlaceNode p ? p.Sheet : null) is not { } sheet ? second : second switch
    {
        AreaNode { Sheet: null } b => b with { Sheet = sheet },
        PlaceNode { Sheet: null } b => b with { Sheet = sheet },
        _ => second,
    };

    // ---- References with parts that are worked out ----

    /// <summary>B{row}, ${column}{row} or {first}:{last}, or a sheet {name}! in front of a reference; null when there is nothing like that here.</summary>
    private Node? Worked(SheetSpec? sheet)
    {
        var start = _i;
        var absCol = Now == '$';
        var at = _i + (absCol ? 1 : 0);
        char At(int i) => i < _s.Length ? _s[i] : '\0';
        Node? col = null;
        if (char.IsAsciiLetter(At(at)))
        {
            // The letters of a column, with a row in braces: "B{n}", "B${n}".
            var n = A1.ReadCol(_s.AsSpan(at), out var index, out _);
            var next = at + n + (At(at + n) == '$' ? 1 : 0);
            if (n == 0 || At(next) != '{')
            {
                return null;
            }
            (_i, col) = (at + n, new NumberNode(index + 1));
        }
        else
        {
            if (At(at) != '{' || Close(at) is not { } end)
            {
                return null;
            }
            var after = At(end + 1);
            if (after == '!' && !absCol && sheet is null)
            {
                _i = at;
                var name = Braces();
                _i++;
                return new OnSheetNode(name, Deeper(() => Worked(null)) ?? AfterSheet(new SheetSpec("")) switch { AreaNode a => a with { Sheet = null }, NameNode n => n with { Sheet = null }, var x => x });
            }
            if (after == ':' && (char.IsAsciiDigit(At(end + 2)) || At(end + 2) is '{' or '$'))
            {
                _i = at;
                return RowsFrom(sheet, Braces(), absCol);
            }
            // Otherwise it is an array: {1,2}.
            if (!(char.IsAsciiDigit(after) || after == '{' || after == '$' && (char.IsAsciiDigit(At(end + 2)) || At(end + 2) == '{')))
            {
                return null;
            }
            _i = at;
            col = Braces();
        }
        var absRow = Now == '$';
        _i += absRow ? 1 : 0;
        if (Now == '{')
        {
            return new PlaceNode(sheet, col, Braces(), null, (absCol, absRow));
        }
        var digits = A1.ReadRow(_s.AsSpan(_i), out var row, out _);
        if (digits == 0)
        {
            _i = start;
            return null;
        }
        _i += digits;
        return new PlaceNode(sheet, col, new NumberNode(row + 1), null, (absCol, absRow));
    }

    /// <summary>The second half of {first}:{last}; now stands on the colon.</summary>
    private PlaceNode RowsFrom(SheetSpec? sheet, Node first, bool abs)
    {
        _i++;
        _i += Now == '$' ? 1 : 0;
        if (Now == '{')
        {
            return new PlaceNode(sheet, null, first, Braces(), (true, abs));
        }
        var n = A1.ReadRow(_s.AsSpan(_i), out var row, out _);
        if (n == 0)
        {
            throw Bad("bad rows");
        }
        _i += n;
        return new PlaceNode(sheet, null, first, new NumberNode(row + 1), (true, abs));
    }

    private Node Braces()
    {
        _i++;
        var inner = Expression();
        Expect('}');
        return inner;
    }

    /// <summary>Where the brace that begins at a place ends.</summary>
    private int? Close(int at)
    {
        var depth = 0;
        for (var i = at; i < _s.Length; i++)
        {
            switch (_s[i])
            {
                case '{':
                    depth++;
                    break;
                case '}' when --depth == 0:
                    return i;
                case '"' or '\'':
                    var end = _s.IndexOf(_s[i], i + 1);
                    if (end < 0)
                    {
                        return null;
                    }
                    i = end;
                    break;
            }
        }
        return null;
    }

    /// <summary>A1:B2 from two corners given in any order; the $ signs go with their coordinate.</summary>
    private AreaNode Ordered(AreaNode a, AreaNode b)
    {
        var (r1, r2) = a.Row1.At(_row) <= b.Row1.At(_row) ? (a.Row1, b.Row1) : (b.Row1, a.Row1);
        var (c1, c2) = a.Col1.At(_col) <= b.Col1.At(_col) ? (a.Col1, b.Col1) : (b.Col1, a.Col1);
        return new AreaNode(a.Sheet, r1, c1, r2, c2, AreaShape.Range);
    }

    private Node Postfix()
    {
        var node = Primary();
        while (true)
        {
            if (Now == '#' && IsReference(node))
            {
                _i++;
                node = new SpillNode(node);
            }
            else if (Now == '(' && node is (CallNode or InvokeNode))
            {
                _i++;
                node = new InvokeNode(node, Arguments());
            }
            else
            {
                return node;
            }
        }
    }

    private Node Primary()
    {
        Space();
        var c = Now;
        if (c == '\0')
        {
            throw Bad("the formula ends too early");
        }
        if (_syntax.Places && (c is '{' or '$' || char.IsAsciiLetter(c)) && Worked(null) is { } worked)
        {
            return worked;
        }
        if (char.IsAsciiDigit(c) || c == _syntax.Decimal && char.IsAsciiDigit(Next()) || c == '.' && char.IsAsciiDigit(Next()))
        {
            return NumberOrRows();
        }
        switch (c)
        {
            case '"':
                return new TextNode(Quoted('"'));
            case '#':
                var n = Errors.Match(_s.AsSpan(_i), out var code);
                if (n == 0)
                {
                    throw Bad("unknown error value");
                }
                _i += n;
                // #REF!A1: a cell of a sheet that has been deleted.
                return code == ErrorCode.Ref && (Now == '$' || char.IsAsciiLetterOrDigit(Now)) ? Rows(SheetSpec.Deleted) ?? Cols(SheetSpec.Deleted) ?? CellAt(SheetSpec.Deleted) ?? throw Bad("no reference after #REF!") : new ErrorNode(code);
            case '{':
                return Array();
            case '@':
                _i++;
                return new SingleNode(Deeper(RangeOf));
            case '(':
                _i++;
                var inner = Expression();
                Space();
                while (Now == _syntax.Argument && IsReference(inner))
                {
                    _i++;
                    var right = Expression();
                    if (!IsReference(right))
                    {
                        throw Bad("no reference in a union");
                    }
                    inner = new BinaryNode(Op.Union, inner, right);
                    Space();
                }
                Expect(')');
                return new ParenNode(inner);
            case '\'':
                var name = Quoted('\'');
                if (Now != '!')
                {
                    throw Bad("no '!' after a sheet name");
                }
                _i++;
                return AfterSheet(SheetFrom(name));
            case '[':
                return BookOrTable();
        }
        if (char.IsLetter(c) || c is '_' or '\\' or '$')
        {
            return Word();
        }
        throw Bad("unexpected character");
    }

    /// <summary>What would otherwise go round without an end: the depth is what the stack has to bear.</summary>
    private T Deeper<T>(Func<T> read)
    {
        if (++_depth > MaxDepth)
        {
            throw Bad("too deep");
        }
        var node = read();
        _depth--;
        return node;
    }

    private void Expect(char c)
    {
        Space();
        if (Now != c)
        {
            throw Bad($"'{c}' is missing");
        }
        _i++;
    }

    private string Quoted(char quote)
    {
        var sb = new StringBuilder();
        for (_i++; ; _i++)
        {
            if (_i >= _s.Length)
            {
                throw Bad("a quotation mark is missing");
            }
            if (_s[_i] == quote)
            {
                if (Next() != quote)
                {
                    _i++;
                    return sb.ToString();
                }
                _i++;
            }
            sb.Append(_s[_i]);
        }
    }

    private Node NumberOrRows()
    {
        // 1:3 is three rows.
        var n = A1.ReadRow(_s.AsSpan(_i), out var top, out _);
        if (n > 0 && _syntax.Places && Next(n) == ':' && (Next(n + 1) == '{' || Next(n + 1) == '$' && Next(n + 2) == '{'))
        {
            _i += n;
            return RowsFrom(null, new NumberNode(top + 1), false);
        }
        if (n > 0 && Next(n) == ':' && (char.IsAsciiDigit(Next(n + 1)) || Next(n + 1) == '$'))
        {
            return Rows(null) ?? throw Bad("bad rows");
        }
        var start = _i;
        while (char.IsAsciiDigit(Now))
        {
            _i++;
        }
        if (Now == _syntax.Decimal)
        {
            _i++;
            while (char.IsAsciiDigit(Now))
            {
                _i++;
            }
        }
        if (Now is 'e' or 'E' && (char.IsAsciiDigit(Next()) || Next() is '+' or '-' && char.IsAsciiDigit(Next(2))))
        {
            _i += 2;
            while (char.IsAsciiDigit(Now))
            {
                _i++;
            }
        }
        var text = _s[start.._i].Replace(_syntax.Decimal, '.');
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || char.IsLetter(Now))
        {
            throw Bad("bad number");
        }
        return new NumberNode(value, text);
    }

    private AreaNode? Rows(SheetSpec? sheet)
    {
        var s = _s.AsSpan(_i);
        var n = A1.ReadRow(s, out var r1, out var abs1);
        if (n == 0 || n >= s.Length || s[n] != ':')
        {
            return null;
        }
        var m = A1.ReadRow(s[(n + 1)..], out var r2, out var abs2);
        if (m == 0)
        {
            return null;
        }
        _i += n + 1 + m;
        if (r1 > r2)
        {
            (r1, r2, abs1, abs2) = (r2, r1, abs2, abs1);
        }
        return new AreaNode(sheet, Coord.From(r1, abs1, _row), new Coord(0, true), Coord.From(r2, abs2, _row), new Coord(A1.MaxCols - 1, true), AreaShape.Rows);
    }

    private AreaNode? Cols(SheetSpec? sheet)
    {
        var s = _s.AsSpan(_i);
        var n = A1.ReadCol(s, out var c1, out var abs1);
        if (n == 0 || n >= s.Length || s[n] != ':')
        {
            return null;
        }
        var m = A1.ReadCol(s[(n + 1)..], out var c2, out var abs2);
        if (m == 0 || n + 1 + m < s.Length && (IsWordChar(s[n + 1 + m]) || s[n + 1 + m] is '!' or '('))
        {
            return null;
        }
        _i += n + 1 + m;
        if (c1 > c2)
        {
            (c1, c2, abs1, abs2) = (c2, c1, abs2, abs1);
        }
        return new AreaNode(sheet, new Coord(0, true), Coord.From(c1, abs1, _col), new Coord(A1.MaxRows - 1, true), Coord.From(c2, abs2, _col), AreaShape.Cols);
    }

    private AreaNode? CellAt(SheetSpec? sheet)
    {
        var s = _s.AsSpan(_i);
        var n = A1.ReadCol(s, out var col, out var absCol);
        if (n == 0)
        {
            return null;
        }
        var m = A1.ReadRow(s[n..], out var row, out var absRow);
        if (m == 0 || n + m < s.Length && (IsWordChar(s[n + m]) || s[n + m] is '(' or '!'))
        {
            return null;
        }
        _i += n + m;
        var r = Coord.From(row, absRow, _row);
        var c = Coord.From(col, absCol, _col);
        return new AreaNode(sheet, r, c, r, c, AreaShape.Cell);
    }

    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c is '_' or '.' or '\\' or '?' or '$' || char.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark;

    private SheetSpec SheetFrom(string text)
    {
        // [1]Sheet, [Book.xlsx]Sheet, C:\folder\[Book.xlsx]Sheet, First:Last
        string? book = null;
        var close = text.LastIndexOf(']');
        if (close >= 0)
        {
            book = text[..(close + 1)];
            book = _syntax.BookMeant?.Invoke(book) ?? book;
            text = text[(close + 1)..];
        }
        var colon = text.IndexOf(':');
        return colon > 0 ? new SheetSpec(text[..colon], text[(colon + 1)..], book) : new SheetSpec(text, null, book);
    }

    private Node AfterSheet(SheetSpec sheet)
    {
        if (Now == '#')
        {
            var n = Errors.Match(_s.AsSpan(_i), out var code);
            if (n == 0)
            {
                throw Bad("no reference after a sheet name");
            }
            _i += n;
            return new ErrorNode(code);
        }
        if (_syntax.Places)
        {
            var n = A1.ReadRow(_s.AsSpan(_i), out var top, out _);
            if (n > 0 && Next(n) == ':' && Next(n + 1) == '{')
            {
                _i += n;
                return RowsFrom(sheet, new NumberNode(top + 1), false);
            }
            if (Worked(sheet) is { } worked)
            {
                return worked;
            }
        }
        if (Rows(sheet) is { } rows)
        {
            return rows;
        }
        if (Cols(sheet) is { } cols)
        {
            return cols;
        }
        if (CellAt(sheet) is { } cell)
        {
            return cell;
        }
        var start = _i;
        while (_i < _s.Length && IsWordChar(Now))
        {
            _i++;
        }
        if (_i == start)
        {
            throw Bad("no reference after a sheet name");
        }
        var name = _s[start.._i];
        if (Now == '(' && (sheet.Book is not null || _syntax.File))
        {
            // A function of an add-in, or of the macros of another workbook. Its result is known only where it was worked out.
            _i++;
            return new CallNode(Named(name, sheet), Arguments()) { Sheet = sheet };
        }
        if (Now == '[' && sheet.Book is not null)
        {
            // [1]!Table[Column]: a table of another workbook; only the text of it means anything here.
            var from = _i;
            var depth = 0;
            do
            {
                depth += Now == '[' ? 1 : Now == ']' ? -1 : 0;
                _i += Now == '\'' ? 2 : 1;
            }
            while (depth > 0 && _i < _s.Length);
            name += depth == 0 && _i <= _s.Length ? _s[from.._i] : throw Bad("a bracket is missing");
        }
        return new NameNode(sheet, Named(name, sheet));
    }

    /// <summary>A name cannot begin with a digit, nor hold a dollar sign. What stands for another workbook is left as it is.</summary>
    private string Named(string word, SheetSpec? sheet = null) =>
        sheet?.Book is null && (word.Length == 0 || !(char.IsLetter(word[0]) || word[0] is '_' or '\\') || word.Contains('$')) ? throw Bad("not a name") : word;

    private Node Word()
    {
        if (Now == '$')
        {
            return Rows(null) ?? Cols(null) ?? CellAt(null) ?? throw Bad("bad reference");
        }
        var start = _i;
        var end = _i;
        while (end < _s.Length && IsWordChar(_s[end]))
        {
            end++;
        }
        var word = _s[start..end];
        var after = end < _s.Length ? _s[end] : '\0';
        if (after == '!')
        {
            _i = end + 1;
            return AfterSheet(new SheetSpec(word));
        }
        if (after == ':')
        {
            // First:Last!A1
            var e2 = end + 1;
            while (e2 < _s.Length && IsWordChar(_s[e2]))
            {
                e2++;
            }
            if (e2 < _s.Length && _s[e2] == '!' && e2 > end + 1)
            {
                var spec = new SheetSpec(word, _s[(end + 1)..e2]);
                _i = e2 + 1;
                return AfterSheet(spec);
            }
        }
        if (after == '(')
        {
            _i = end + 1;
            return Call(word);
        }
        if (after == '[')
        {
            _i = end;
            return Table(word);
        }
        if (Cols(null) is { } cols)
        {
            return cols;
        }
        if (CellAt(null) is { } cell)
        {
            return cell;
        }
        _i = end;
        if (word.Equals("TRUE", StringComparison.OrdinalIgnoreCase) || _syntax.Hungarian && word.Equals("IGAZ", StringComparison.OrdinalIgnoreCase))
        {
            return new BoolNode(true);
        }
        if (word.Equals("FALSE", StringComparison.OrdinalIgnoreCase) || _syntax.Hungarian && word.Equals("HAMIS", StringComparison.OrdinalIgnoreCase))
        {
            return new BoolNode(false);
        }
        if (word.StartsWith(FunctionTable.GivenOn, StringComparison.OrdinalIgnoreCase) && FunctionTable.Find(word[FunctionTable.GivenOn.Length..], false) is { } given)
        {
            return new FunctionNode(given);
        }
        return new NameNode(null, Named(word.StartsWith("_xlpm.", StringComparison.OrdinalIgnoreCase) && word.Length > 6 ? word[6..] : word));
    }

    private Node Call(string name)
    {
        var fn = _syntax.Extra?.Invoke(name) ?? FunctionTable.Find(name, _syntax.Hungarian);
        var args = Arguments();
        switch (FunctionTable.WithoutPrefix(name).ToUpperInvariant())
        {
            // How files write A1# and @A1:A9.
            case "ANCHORARRAY" when args.Count == 1:
                return new SpillNode(args[0]);
            case "SINGLE" when args.Count == 1:
                return new SingleNode(args[0]);
            // A1.:.C9, A1.:C9 and A1:.C9, which are short for this.
            case "_TRO_ALL" or "_TRO_LEADING" or "_TRO_TRAILING" when args.Count == 1 && FunctionTable.Find("TRIMRANGE", false) is { } trim:
                var sides = new NumberNode(name.EndsWith("ALL", StringComparison.OrdinalIgnoreCase) ? 3 : name.EndsWith("LEADING", StringComparison.OrdinalIgnoreCase) ? 1 : 2);
                return new CallNode(trim.Name, [args[0], sides, sides]) { Function = trim };
        }
        var plain = FunctionTable.WithoutPrefix(name);
        return new CallNode(fn?.Name ?? Named(plain).ToUpperInvariant(), args) { Function = fn, Mark = fn is null ? name[..^plain.Length] : "" };
    }

    /// <summary>The arguments after an opening parenthesis, with the closing one.</summary>
    private List<Node> Arguments()
    {
        var args = new List<Node>();
        Space();
        if (Now == ')')
        {
            _i++;
            return args;
        }
        while (true)
        {
            Space();
            if (Now == _syntax.Argument || Now == ')')
            {
                args.Add(MissingNode.Instance);
            }
            else
            {
                args.Add(Expression());
                Space();
            }
            if (Now == _syntax.Argument)
            {
                _i++;
                continue;
            }
            if (Now == ')')
            {
                _i++;
                return args;
            }
            throw Bad("a parenthesis or a separator is missing");
        }
    }

    private ArrayNode Array()
    {
        _i++;
        var rows = new List<List<CellValue>> { new() };
        while (true)
        {
            Space();
            rows[^1].Add(ArrayItem());
            Space();
            var c = Now;
            _i++;
            if (c == '}')
            {
                break;
            }
            if (c == _syntax.ArrayRow)
            {
                rows.Add([]);
            }
            else if (c != _syntax.ArrayColumn)
            {
                _i--;
                throw Bad("bad array");
            }
        }
        var width = rows[0].Count;
        if (rows.Any(r => r.Count != width))
        {
            throw Bad("the rows of the array differ in length");
        }
        var values = new CellValue[rows.Count, width];
        for (var r = 0; r < rows.Count; r++)
        {
            for (var c = 0; c < width; c++)
            {
                values[r, c] = rows[r][c];
            }
        }
        return new ArrayNode(values);
    }

    private CellValue ArrayItem()
    {
        if (Now == '"')
        {
            return Quoted('"');
        }
        if (Now == '#')
        {
            var n = Errors.Match(_s.AsSpan(_i), out var code);
            if (n == 0)
            {
                throw Bad("unknown error value");
            }
            _i += n;
            return code;
        }
        if (char.IsLetter(Now))
        {
            // Letters only: the "\" that parts the columns in Hungarian could be part of a name, too.
            var end = _i;
            while (end < _s.Length && char.IsLetter(_s[end]))
            {
                end++;
            }
            bool? truth = _s[_i..end].ToUpperInvariant() switch { "TRUE" => true, "FALSE" => false, "IGAZ" when _syntax.Hungarian => true, "HAMIS" when _syntax.Hungarian => false, _ => null };
            if (truth is null || end < _s.Length && (char.IsAsciiDigit(_s[end]) || _s[end] is '_' or '.' or '(' or '!'))
            {
                throw Bad("only constants can be in an array");
            }
            _i = end;
            return truth.Value;
        }
        var sign = 1;
        if (Now is '-' or '+')
        {
            sign = Now == '-' ? -1 : 1;
            _i++;
        }
        // (2:3 begins like a number, too, but means two rows.)
        return (char.IsAsciiDigit(Now) || Now == _syntax.Decimal) && NumberOrRows() is NumberNode number ? sign * number.Value : throw Bad("only constants can be in an array");
    }

    // ---- Tables and other workbooks ----

    private Node BookOrTable()
    {
        // [1]Sheet1!A1 and [Book.xlsx]Sheet1!A1, or a column of the table the formula stands in: [@Price]
        var close = _s.IndexOf(']', _i);
        if (close > 0)
        {
            var e = close + 1;
            while (e < _s.Length && (IsWordChar(_s[e]) || _s[e] == ':'))
            {
                e++;
            }
            if (e < _s.Length && _s[e] == '!')
            {
                var spec = SheetFrom(_s[_i..e]);
                _i = e + 1;
                return AfterSheet(spec);
            }
        }
        return Table("");
    }

    private TableNode Table(string name)
    {
        // Now stands on '['.
        var begin = ++_i;
        Space();
        var items = TableItems.None;
        string? first = null, last = null;
        if (Now == ']')
        {
            _i++;
            return new TableNode(name, TableItems.Data, null, null);
        }
        if (Now == '@')
        {
            _i++;
            items = TableItems.ThisRow;
            Space();
            if (Now == ']')
            {
                _i++;
                return new TableNode(name, items, null, null);
            }
        }
        if (Now != '[')
        {
            // The short form: Table[Price], Table[#All], [@Price]. A space before the name belongs to it, as in Excel.
            _i = items == TableItems.None && Now != '#' ? begin : _i;
            var text = Column(']');
            _i++;
            if (text.StartsWith('#') && Item(text) is var single and not TableItems.None)
            {
                return new TableNode(name, single, null, null);
            }
            return new TableNode(name, items == TableItems.None ? TableItems.Data : items, text, text);
        }
        while (true)
        {
            Space();
            if (Now != '[')
            {
                throw Bad("bad table reference");
            }
            _i++;
            var text = Column(']');
            _i++;
            if (text.StartsWith('#') && Item(text) is var item and not TableItems.None)
            {
                items |= item;
            }
            else
            {
                first = last = text;
                Space();
                if (Now == ':')
                {
                    _i++;
                    Space();
                    if (Now != '[')
                    {
                        throw Bad("bad table reference");
                    }
                    _i++;
                    last = Column(']');
                    _i++;
                }
            }
            Space();
            if (Now is ',' or ';')
            {
                _i++;
                continue;
            }
            if (Now != ']')
            {
                throw Bad("bad table reference");
            }
            _i++;
            return new TableNode(name, items == TableItems.None ? TableItems.Data : items, first, last);
        }
    }

    private static TableItems Item(string text) => text.ToUpperInvariant() switch
    {
        "#ALL" or "#MIND" => TableItems.All,
        "#DATA" or "#ADATOK" => TableItems.Data,
        "#HEADERS" or "#FEJLÉCEK" => TableItems.Headers,
        "#TOTALS" or "#ÖSSZEGEK" => TableItems.Totals,
        "#THIS ROW" or "#EZ A SOR" => TableItems.ThisRow,
        _ => TableItems.None,
    };

    /// <summary>A column's name up to the closing bracket; an apostrophe makes the next character ordinary.</summary>
    private string Column(char end)
    {
        var sb = new StringBuilder();
        for (; ; _i++)
        {
            if (_i >= _s.Length)
            {
                throw Bad("a bracket is missing");
            }
            if (_s[_i] == end)
            {
                return sb.ToString();
            }
            if (_s[_i] == '\'' && _i + 1 < _s.Length)
            {
                _i++;
            }
            sb.Append(_s[_i]);
        }
    }
}
