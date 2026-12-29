// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Runtime.CompilerServices;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Formulas;

/// <summary>Works out one formula standing in one cell.</summary>
public sealed class Eval(Workbook book, Sheet sheet, int row, int col)
{
    public Workbook Book { get; } = book;

    public Sheet Sheet { get; } = sheet;

    public int Row { get; } = row;

    public int Col { get; } = col;

    /// <summary>Set when something in the formula cannot be calculated by this program.</summary>
    public bool Unsupported { get; private set; }

    /// <summary>The sheet a worked out place was to be on and that is not there; "" when there is no such row or column.</summary>
    internal string? Lost { get; private set; }

    /// <summary>For what only Excel can work out: the result the file has is kept.</summary>
    internal CellValue Keep()
    {
        Unsupported = true;
        return ErrorCode.Ref;
    }

    /// <summary>The cells are those of another workbook. Only the ones formulas name are known, so nobody may go on from there to others, or ask what else there is about them.</summary>
    internal bool IsElsewhere(RefVal r) => r.Areas.Any(a => a.Sheet.Book != Book);

    /// <summary>Cells of another workbook have neither hidden rows nor sums of others among them.</summary>
    internal bool IsEven(Sheet sheet, Area area) => Book.Others.All.Any(o => o?.IsEven(sheet, area) == true);

    /// <summary>What stands in these cells is known: always here, of another workbook only where it has been read.</summary>
    internal bool Knows(Sheet sheet, Area area) => sheet.Book == Book || Book.Others.All.Any(o => o?.Knows(sheet, area) == true);

    /// <summary>The function being worked out may give an array (array and dynamic formulas).</summary>
    public bool WantsArray { get; private set; }

    public CultureInfo Culture => Book.Culture;

    // ---- Values of cells ----

    public CellValue At(Sheet s, int r, int c) => Book.Calculator.ValueAt(s, r, c);

    /// <summary>The part of an area that can hold anything (whole columns end at the last used row).</summary>
    public static Area Trim(Sheet s, Area a)
    {
        var used = s.UsedArea;
        return new Area(a.Row1, a.Col1, Math.Max(a.Row1, Math.Min(a.Row2, used.Row2)), Math.Max(a.Col1, Math.Min(a.Col2, used.Col2)));
    }

    /// <summary>The filled cells of a reference, row by row.</summary>
    public IEnumerable<CellValue> Cells(RefVal reference)
    {
        foreach (var (s, a) in reference.Areas)
        {
            foreach (var (_, _, v) in Book.Calculator.ValuesIn(s, a))
            {
                yield return v;
            }
        }
    }

    /// <summary>Every value of an argument: the filled cells of a reference, all items of an array, or the one value.</summary>
    public IEnumerable<CellValue> Values(Val v)
    {
        if (v.Ref is { } r)
        {
            return Cells(r);
        }
        return v.Array is { } a ? a.Data : [v.Single];
    }

    public ArrayVal ToArray(Val v)
    {
        if (v.Array is { } a)
        {
            return a;
        }
        if (v.Ref is not { } r)
        {
            if (v.Functions is { } functions)
            {
                var texts = new ArrayVal(functions.Rows, functions.Cols);
                for (var i = 0; i < texts.Data.Length; i++)
                {
                    texts.Data[i] = functions[i / texts.Cols, i % texts.Cols] is { Function: null } plain ? plain.Value : ErrorCode.Calc;
                }
                return texts;
            }
            return new ArrayVal(1, 1, [v.Lambda is null ? v.Single : ErrorCode.Calc]);
        }
        if (!r.IsSimple)
        {
            return new ArrayVal(1, 1, [ErrorCode.Value]);
        }
        var area = Bounded(r.Sheet, r.Area);
        var result = new ArrayVal(area.Rows, area.Cols);
        Book.Calculator.Fill(r.Sheet, area, result.Data);
        return result;
    }

    /// <summary>Whole columns end where the content of all sheets does, so those of different sheets fit together.</summary>
    private Area Bounded(Sheet sheet, Area area)
    {
        if (!area.IsWholeCols && !area.IsWholeRows && area.Count <= 1_000_000)
        {
            return area;
        }
        var used = Book.Sheets.Where(s => s.IsWorksheet).Append(sheet).Select(s => s.UsedArea).ToList();
        return new Area(area.Row1, area.Col1, Math.Max(area.Row1, Math.Min(area.Row2, used.Max(u => u.Row2))), Math.Max(area.Col1, Math.Min(area.Col2, used.Max(u => u.Col2))));
    }

    /// <summary>The list a lookup goes through; long ones in the cells are kept for the next one that asks. Nobody may write into it.</summary>
    internal (ArrayVal Values, KnownRange? Known) ToList(Val v)
    {
        if (v.Ref is { IsSimple: true } r && Bounded(r.Sheet, r.Area) is var area && area.Count >= KnownRange.Worthwhile)
        {
            var known = Book.Calculator.Known(r.Sheet, area);
            return (new ArrayVal(area.Rows, area.Cols, known.Data), known);
        }
        return (ToArray(v), null);
    }

    /// <summary>One value out of an argument; from a range the cell in the formula's own row or column.</summary>
    public CellValue One(Val v)
    {
        if (v.IsSingle)
        {
            return v.Single;
        }
        if (v.Array is { } a)
        {
            return a[0, 0];
        }
        if (v.Ref is { } r)
        {
            if (!r.IsSimple)
            {
                return ErrorCode.Value;
            }
            var area = r.Area;
            if (area.IsSingle)
            {
                return At(r.Sheet, area.Row1, area.Col1);
            }
            if (area.Cols == 1 && Row >= area.Row1 && Row <= area.Row2)
            {
                return At(r.Sheet, Row, area.Col1);
            }
            if (area.Rows == 1 && Col >= area.Col1 && Col <= area.Col2)
            {
                return At(r.Sheet, area.Row1, Col);
            }
            return ErrorCode.Value;
        }
        return ErrorCode.Calc;
    }

    // ---- Turning values into other kinds ----

    public CellValue ToNumber(CellValue v) => v.Kind switch
    {
        ValueKind.Number or ValueKind.Error => v,
        ValueKind.Empty => 0.0,
        ValueKind.Bool => v.Number,
        _ => InputParser.TryNumber(v.Text, Culture, Book.Date1904, out var n) ? n : ErrorCode.Value,
    };

    public CellValue ToText(CellValue v) => v.Kind switch
    {
        ValueKind.Text or ValueKind.Error => v,
        ValueKind.Empty => CellValue.EmptyText,
        ValueKind.Bool => Culture.TwoLetterISOLanguageName == "hu" ? v.Bool ? "IGAZ" : "HAMIS" : v.Bool ? "TRUE" : "FALSE",
        _ => NumberFormat.General(v.Number, Culture),
    };

    public static CellValue ToBool(CellValue v) => v.Kind switch
    {
        ValueKind.Bool or ValueKind.Error => v,
        ValueKind.Empty => false,
        ValueKind.Number => v.Number != 0,
        _ => v.Text.Equals("TRUE", StringComparison.OrdinalIgnoreCase) || v.Text.Equals("IGAZ", StringComparison.OrdinalIgnoreCase) ? true
            : v.Text.Equals("FALSE", StringComparison.OrdinalIgnoreCase) || v.Text.Equals("HAMIS", StringComparison.OrdinalIgnoreCase) ? false : ErrorCode.Value,
    };

    private CellValue Convert(CellValue v, char kind) => kind switch
    {
        'n' => ToNumber(v),
        'p' or 'o' => v.IsBool ? ErrorCode.Value : ToNumber(v),
        's' => ToText(v),
        'b' or 'q' => ToBool(v),
        'c' => v.IsBool ? ErrorCode.Value : v.IsText && ComplexNumber.Of(this, v) is null ? ErrorCode.Num : v,
        _ => v,
    };

    // ---- The tree ----

    /// <param name="node">The formula or a part of it.</param>
    /// <param name="array">Whether ranges are worked with cell by cell (array and dynamic formulas) instead of meaning one cell.</param>
    /// <param name="scope">The names of LET and LAMBDA around this part.</param>
    public Val Run(Node node, bool array, Scope? scope = null)
    {
        RuntimeHelpers.EnsureSufficientExecutionStack();
        WorkGuard.Tick(16);
        switch (node)
        {
            case NumberNode n:
                return n.Value;
            case TextNode t:
                return t.Value;
            case BoolNode b:
                return b.Value;
            case ErrorNode e:
                return e.Code;
            case MissingNode:
                return CellValue.Empty;
            case KnownNode k:
                return k.Value;
            case ParenNode p:
                return Run(p.Arg, array, scope);
            case ArrayNode a:
                return new ArrayVal(a.Values.GetLength(0), a.Values.GetLength(1), [.. a.Values.Cast<CellValue>()]);
            case AreaNode a:
                return Reference(a);
            case PlaceNode p:
                return Place(p, scope);
            case OnSheetNode o:
                return OnSheet(o, array, scope);
            case NameNode n:
                return Name(n, array, scope);
            case TableNode t:
                return Table(t);
            case PercentNode p:
                return Map(Run(p.Arg, array, scope), array, v => ToNumber(v) is { IsNumber: true } x ? x.Number / 100 : ToNumber(v));
            case UnaryNode u:
                return Map(Run(u.Arg, array, scope), array, v => u.Op == '+' ? v : ToNumber(v) is { IsNumber: true } x ? -x.Number : ToNumber(v));
            case BinaryNode b:
                return Binary(b, array, scope);
            case SingleNode s:
                return One(Run(s.Arg, false, scope));
            case SpillNode s:
                return Spill(Run(s.Arg, array, scope));
            case CallNode c:
                return Call(c, array, scope);
            case FunctionNode f:
                return new Val(new LambdaVal(f.Function));
            case InvokeNode i:
                var target = Run(i.Target, array, scope);
                return target.Lambda is { } lambda ? Invoke(lambda, [.. i.Args.Select(x => Run(x, array, scope))], array) : One(target) is { IsError: true } err ? err : ErrorCode.Value;
            default:
                return ErrorCode.Value;
        }
    }

    private Val Reference(AreaNode a)
    {
        if (a.At(Row, Col) is not { } area || a.Sheet?.IsDeleted == true)
        {
            return ErrorCode.Ref;
        }
        if (a.Sheet is not { } spec)
        {
            return new RefVal(Sheet, area);
        }
        if (spec.Book is { } other)
        {
            // What the file has kept of the other workbook; without that only the result that was stored is known.
            return Book.Others.Of(other)?.Answer(new OtherWish(spec.Name, spec.Last, area)) ?? Keep();
        }
        if (Book.FindSheet(spec.Name) is not { } first)
        {
            return ErrorCode.Ref;
        }
        if (spec.Last is null)
        {
            return new RefVal(first, area);
        }
        if (Book.FindSheet(spec.Last) is not { } last)
        {
            return ErrorCode.Ref;
        }
        var (i, j) = (Book.Sheets.IndexOf(first), Book.Sheets.IndexOf(last));
        if (i > j)
        {
            (i, j) = (j, i);
        }
        return new RefVal([.. Book.Sheets.Skip(i).Take(j - i + 1).Where(s => s.IsWorksheet).Select(s => (s, area))]);
    }

    /// <summary>A reference put together from numbers; only macros have such.</summary>
    private Val Place(PlaceNode p, Scope? scope)
    {
        if ((p.Sheet is null ? Sheet : p.Sheet.Book is null ? Book.FindSheet(p.Sheet.Name) : null) is not { } sheet)
        {
            return ErrorCode.Ref;
        }
        int? Number(Node? node, int most)
        {
            if (node is null)
            {
                return null;
            }
            var v = One(Run(node, true, scope));
            var n = v.IsText ? A1.ReadCol(v.Text, out var letters, out _) == v.Text.Length && most == A1.MaxCols ? letters + 1 : -1 : ToNumber(v) is { IsNumber: true } x ? Math.Floor(x.Number) : -1;
            return n >= 1 && n <= most ? (int)n - 1 : -1;
        }
        int? row = Number(p.Row, A1.MaxRows), last = Number(p.LastRow, A1.MaxRows), col = Number(p.Col, A1.MaxCols);
        if (row is not >= 0 || last is < 0 || col is < 0)
        {
            Lost = "";
            return ErrorCode.Ref;
        }
        return new RefVal(sheet, col is { } c ? Area.Of(row.Value, c) : new Area(Math.Min(row.Value, last ?? row.Value), 0, Math.Max(row.Value, last ?? row.Value), A1.MaxCols - 1));
    }

    private Val OnSheet(OnSheetNode o, bool array, Scope? scope)
    {
        var name = ToText(One(Run(o.Sheet, true, scope)));
        if (!name.IsText || Book.FindSheet(name.Text) is not { } sheet)
        {
            Lost = name.IsText ? name.Text : "";
            return ErrorCode.Ref;
        }
        var there = new Eval(Book, sheet, Row, Col);
        var v = there.Run(o.Area, array, scope);
        Unsupported |= there.Unsupported;
        Lost ??= there.Lost;
        return v;
    }

    private Val Name(NameNode n, bool array, Scope? scope)
    {
        if (n.Sheet is null && Scope.TryGet(scope, n.Name, out var bound))
        {
            return bound;
        }
        if (n.Sheet?.Book is { } other)
        {
            return Book.Others.Of(other)?.Answer(new OtherWish(n.Sheet.Name, null, null, n.Name)) ?? Keep();
        }
        var home = n.Sheet is null ? Sheet : Book.FindSheet(n.Sheet.Name);
        if (Book.FindName(n.Name, home) is not { } name)
        {
            if (n.Name.StartsWith(FunctionTable.GivenOn, StringComparison.OrdinalIgnoreCase))
            {
                // A function this program does not know, given on to another one: only Excel can say what comes out.
                Unsupported = true;
                return ErrorCode.Name;
            }
            // A table's own name means its rows.
            return Book.FindTable(n.Name) is { } table ? new RefVal(table.Sheet, table.DataArea) : ErrorCode.Name;
        }
        if (name.Tree is not { } tree)
        {
            Unsupported = true;
            return ErrorCode.Name;
        }
        _meant ??= new(ReferenceEqualityComparer.Instance);
        if (_meant.TryGetValue(name, out var known))
        {
            // Null: it is being worked out, and asks for itself.
            return known ?? ErrorCode.Circular;
        }
        if (_meant.Count > 60 && _meant.Count(m => m.Value is null) > 60)
        {
            return ErrorCode.Circular;
        }
        _meant[name] = null;
        var v = Run(tree, true);
        if (Rewriter.Any(tree, x => x is CallNode { Function.Volatile: true }))
        {
            // Another random number every time.
            _meant.Remove(name);
        }
        else
        {
            _meant[name] = v;
        }
        return v;
    }

    /// <summary>What the names in this formula stand for: made of each other two at a time, they would be worked out a million times.</summary>
    private Dictionary<DefinedName, Val?>? _meant;

    private Val Table(TableNode t) => Book.Resolve(t, Sheet, Row, Col) is { } r ? r : ErrorCode.Ref;

    private Val Spill(Val v)
    {
        if (v.Ref is not { IsSingle: true } r)
        {
            return One(v) is { IsError: true } e ? e : ErrorCode.Ref;
        }
        if (IsElsewhere(r))
        {
            return Keep();
        }
        _ = At(r.Sheet, r.Area.Row1, r.Area.Col1);
        return r.Sheet.Cells.Get(r.Area.Row1, r.Area.Col1)?.Formula is { Filled: { } filled } ? new RefVal(r.Sheet, filled) : ErrorCode.Ref;
    }

    // ---- Operators ----

    private Val Binary(BinaryNode b, bool array, Scope? scope)
    {
        if (b.Left is not BinaryNode)
        {
            return Both(b.Op, Run(b.Left, array, scope), Run(b.Right, array, scope), array);
        }
        // A sum of hundreds of cells is as many levels deep, all of them to the left: they are taken one after the other.
        var open = new Stack<BinaryNode>();
        Node first = b;
        while (first is BinaryNode next)
        {
            open.Push(next);
            first = next.Left;
        }
        var left = Run(first, array, scope);
        while (open.TryPop(out var now))
        {
            left = Both(now.Op, left, Run(now.Right, array, scope), array);
        }
        return left;
    }

    private Val Both(Op op, Val left, Val right, bool array)
    {
        switch (op)
        {
            case Op.Range:
                if (left.Ref is { IsSimple: true } x && right.Ref is { IsSimple: true } y)
                {
                    if (IsElsewhere(x))
                    {
                        return Keep();
                    }
                    return x.Sheet == y.Sheet ? new RefVal(x.Sheet, x.Area.Union(y.Area)) : ErrorCode.Value;
                }
                return NotReference(left, right);
            case Op.Union:
                return left.Ref is { } p && right.Ref is { } q ? new RefVal([.. p.Areas, .. q.Areas]) : NotReference(left, right);
            case Op.Intersect:
                if (left.Ref is not { } l || right.Ref is not { } r)
                {
                    return NotReference(left, right);
                }
                var shared = (from i in l.Areas from j in r.Areas where i.Sheet == j.Sheet let a = i.Area.Intersect(j.Area) where a is not null select (i.Sheet, a.Value)).ToList();
                return shared.Count > 0 ? new RefVal(shared) : ErrorCode.Null;
        }
        if (op >= Op.Eq && (IsMany(left, array) || left.IsListed) is var isList && (IsMany(right, array) || right.IsListed) != isList)
        {
            // A whole list against one text: the same few words come again and again, and a language takes its time to compare two of them.
            Dictionary<string, CellValue>? known = null;
            return Map2(left, right, array, (v, w) =>
            {
                if (!v.IsText || !w.IsText)
                {
                    return Apply(op, v, w);
                }
                var word = isList ? v.Text : w.Text;
                known ??= new(StringComparer.Ordinal);
                if (!known.TryGetValue(word, out var told))
                {
                    told = Apply(op, v, w);
                    if (known.Count < MostWords)
                    {
                        known[word] = told;
                    }
                }
                return told;
            });
        }
        return Map2(left, right, array, (v, w) => Apply(op, v, w));
    }

    // Of a list of nothing but different texts not each of them is worth keeping.
    private const int MostWords = 500;

    private Val NotReference(Val a, Val b) =>
        a.Ref is null && One(a) is { IsError: true } e ? e : b.Ref is null && One(b) is { IsError: true } f ? f : ErrorCode.Value;

    public CellValue Apply(Op op, CellValue a, CellValue b)
    {
        if (a.IsError)
        {
            return a;
        }
        if (b.IsError)
        {
            return b;
        }
        if (op == Op.Concat)
        {
            string s = ToText(a).Text, t = ToText(b).Text;
            // No cell holds more; without a limit a few of these would fill the memory.
            return s.Length + t.Length > FunctionTable.MaxText ? ErrorCode.Value : s + t;
        }
        if (op >= Op.Eq)
        {
            var d = Compare(a, b);
            return op switch
            {
                Op.Eq => d == 0,
                Op.Ne => d != 0,
                Op.Lt => d < 0,
                Op.Le => d <= 0,
                Op.Gt => d > 0,
                _ => d >= 0,
            };
        }
        a = ToNumber(a);
        b = ToNumber(b);
        if (a.IsError)
        {
            return a;
        }
        if (b.IsError)
        {
            return b;
        }
        double x = a.Number, y = b.Number;
        switch (op)
        {
            case Op.Add:
                return Snap(x + y, x);
            case Op.Sub:
                return Snap(x - y, x);
            case Op.Mul:
                return x * y;
            case Op.Div:
                return y == 0 ? ErrorCode.Div0 : x / y;
            default:
                return Power(x, y);
        }
    }

    /// <summary>1.1-1-0.1 is zero for people, though not for the machine: a result that is only rounding noise becomes 0.</summary>
    private static double Snap(double result, double operand) => Math.Abs(result) < Math.Abs(operand) * 1e-15 ? 0 : result;

    public static CellValue Power(double x, double y)
    {
        if (x == 0 && y == 0)
        {
            return ErrorCode.Num;
        }
        if (x == 0 && y < 0)
        {
            return ErrorCode.Div0;
        }
        if (x < 0 && y != Math.Truncate(y))
        {
            // The cube root of -8 is -2, though 1/3 is not exact.
            var n = Math.Round(1 / y);
            return Math.Abs(1 / y - n) < 1e-9 && n % 2 != 0 ? -Math.Pow(-x, y) : ErrorCode.Num;
        }
        return Math.Pow(x, y);
    }

    /// <summary>Numbers come before texts, texts before FALSE and TRUE; an empty cell is 0, "" or FALSE, whichever fits.</summary>
    public int Compare(CellValue a, CellValue b)
    {
        if (a.IsEmpty)
        {
            a = b.Kind switch { ValueKind.Text => "", ValueKind.Bool => false, _ => 0.0 };
        }
        if (b.IsEmpty)
        {
            b = a.Kind switch { ValueKind.Text => "", ValueKind.Bool => false, _ => 0.0 };
        }
        if (a.Kind != b.Kind)
        {
            return a.Kind.CompareTo(b.Kind);
        }
        return a.IsText ? CompareText(a.Text, b.Text) : CompareNumbers(a.Number, b.Number);
    }

    public int CompareText(string a, string b)
    {
        WorkGuard.Tick(8);
        if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }
        if (a.AsSpan().IndexOfAny('-', '\'') < 0 && b.AsSpan().IndexOfAny('-', '\'') < 0)
        {
            return Culture.CompareInfo.Compare(a, b, CompareOptions.IgnoreCase);
        }
        // "co-op" stands beside "coop", behind it: hyphens and apostrophes only count when everything else is the same.
        static string Bare(string s) => s.Replace("-", "", StringComparison.Ordinal).Replace("'", "", StringComparison.Ordinal);
        return Culture.CompareInfo.Compare(Bare(a), Bare(b), CompareOptions.IgnoreCase) is not 0 and var d ? d : CompareMarks(a, b);
    }

    /// <summary>
    /// Two texts that are the same but for their hyphens and apostrophes: the first place where they differ decides, and there a hyphen comes after an apostrophe,
    /// and both after a letter (measured in Excel). "A-1-12" and "A-11-2" are two codes, not one.
    /// </summary>
    internal static int CompareMarks(string a, string b)
    {
        static int Rank(char c) => c switch { '-' => 2, '\'' => 1, _ => 0 };
        var least = Math.Min(a.Length, b.Length);
        for (var i = 0; i < least; i++)
        {
            if (Rank(a[i]) != Rank(b[i]))
            {
                return Rank(a[i]).CompareTo(Rank(b[i]));
            }
        }
        return a.AsSpan(least).IndexOfAny('-', '\'') >= 0 ? 1 : b.AsSpan(least).IndexOfAny('-', '\'') >= 0 ? -1 : 0;
    }

    /// <summary>Compares as Excel does, by the first 15 digits: 0.1+0.2 equals 0.3.</summary>
    public static int CompareNumbers(double a, double b) =>
        a == b || Math.Abs(a - b) <= Math.Max(Math.Abs(a), Math.Abs(b)) * 5e-16 ? 0 : a < b ? -1 : 1;

    // ---- Working cell by cell ----

    public Val Map(Val v, bool array, Func<CellValue, CellValue> f)
    {
        if (v.IsSingle)
        {
            return Val.Like(v, f(v.Single));
        }
        if (!array && v.Array is null)
        {
            return f(One(v));
        }
        var a = ToArray(v);
        var result = new ArrayVal(a.Rows, a.Cols);
        for (var i = 0; i < a.Data.Length; i++)
        {
            WorkGuard.Tick();
            result.Data[i] = f(a.Data[i]);
        }
        return result;
    }

    private Val Map2(Val v, Val w, bool array, Func<CellValue, CellValue, CellValue> f)
    {
        if (!array)
        {
            // In an ordinary formula ranges mean one cell; constant arrays are still arrays.
            v = v.Array is null && !v.IsListed ? One(v) : v;
            w = w.Array is null && !w.IsListed ? One(w) : w;
        }
        if (v.IsSingle && w.IsSingle)
        {
            return Val.Like(v.IsListed ? v : w, f(v.Single, w.Single));
        }
        // They are only read: a hundred formulas over the same long lists need not take them out of the cells a hundred times.
        var a = ToList(v).Values;
        var b = ToList(w).Values;
        var result = new ArrayVal(Math.Max(a.Rows, b.Rows), Math.Max(a.Cols, b.Cols));
        for (var r = 0; r < result.Rows; r++)
        {
            for (var c = 0; c < result.Cols; c++)
            {
                WorkGuard.Tick();
                result[r, c] = f(a.Spread(r, c), b.Spread(r, c));
            }
        }
        return result;
    }

    // ---- Functions ----

    /// <summary>
    /// What a function gives. Whatever goes wrong in one with odd arguments is an error in its cell; it must neither end the
    /// program nor leave the rest of the sheet without results.
    /// </summary>
    private Val Done(FunctionInfo f, Val[] args)
    {
        try
        {
            return f.Body!(this, args);
        }
        catch (Exception x) when (x is OverflowException or DivideByZeroException or NotFiniteNumberException)
        {
            return ErrorCode.Num;
        }
        catch (Exception x) when (x is ArgumentException or FormatException or IndexOutOfRangeException or InvalidCastException or NullReferenceException or NotSupportedException or System.Text.RegularExpressions.RegexMatchTimeoutException || x is InvalidOperationException && !WorkGuard.IsStop(x) && !Common.Editing.StopSign.IsStop(x))
        {
            return ErrorCode.Value;
        }
    }

    private Val Call(CallNode c, bool array, Scope? scope)
    {
        if (c.Function is not { } f)
        {
            if (c.Sheet is not null)
            {
                Unsupported = true;
                return ErrorCode.Name;
            }
            if (Scope.TryGet(scope, c.Name, out var local) && local.Lambda is { } l)
            {
                return Invoke(l, [.. c.Args.Select(a => Run(a, array, scope))], array);
            }
            if (Book.FindName(c.Name, Sheet)?.Tree is { } tree && Run(tree, true).Lambda is { } named)
            {
                return Invoke(named, [.. c.Args.Select(a => Run(a, array, scope))], array);
            }
            Unsupported = true;
            return ErrorCode.Name;
        }
        if (c.Args.Count < f.Min || c.Args.Count > f.Max)
        {
            return ErrorCode.Value;
        }
        if (f.Body is null)
        {
            return Special(c, array, scope);
        }
        var args = new Val[c.Args.Count];
        var (spread, listed) = (false, default(Val));
        for (var i = 0; i < args.Length; i++)
        {
            var kind = f.Kind(i);
            var v = Run(c.Args[i], array || kind == 'a', scope);
            if (kind is 'r' or 'a' || v.Lambda is not null || v.Functions is not null)
            {
                args[i] = v;
                continue;
            }
            if (c.Args[i] is MissingNode)
            {
                if (kind is 'p' or 'q' or 'c' && i < f.Min)
                {
                    return ErrorCode.NA;
                }
                args[i] = CellValue.Empty;
                continue;
            }
            if (kind is 'p' or 'q' or 'o' or 'c' && v.Ref is { IsSingle: false })
            {
                return ErrorCode.Value;
            }
            if (f.TakesFirst && v.Ref is { } cells)
            {
                v = At(cells.Sheet, cells.Area.Row1, cells.Area.Col1);
            }
            listed = v.IsListed ? v : listed;
            if (!v.IsSingle && (array && !(v.Ref?.IsSingle ?? false) || v.Array is not null))
            {
                args[i] = ToArray(v);
                spread |= !args[i].IsSingle;
                if (!args[i].IsSingle)
                {
                    continue;
                }
                v = args[i];
            }
            var one = Convert(One(v), kind);
            if (one.IsError && !f.SeesErrors)
            {
                return one;
            }
            args[i] = one;
        }
        WantsArray = array;
        if (!spread)
        {
            var given = Fitting(Done(f, args));
            return listed.IsListed && given.IsSingle ? Val.Like(listed, given.Single) : given;
        }
        // A function of single values got arrays: it is worked out for each of them.
        int rows = 1, cols = 1;
        for (var i = 0; i < args.Length; i++)
        {
            if (f.Kind(i) is not ('r' or 'a') && args[i].Array is { } a)
            {
                rows = Math.Max(rows, a.Rows);
                cols = Math.Max(cols, a.Cols);
            }
        }
        var result = new ArrayVal(rows, cols);
        var one2 = new Val[args.Length];
        for (var r = 0; r < rows; r++)
        {
            for (var k = 0; k < cols; k++)
            {
                CellValue? error = null;
                for (var i = 0; i < args.Length; i++)
                {
                    if (f.Kind(i) is not ('r' or 'a') && args[i].Array is { } a)
                    {
                        var v = Convert(a.Spread(r, k), f.Kind(i));
                        one2[i] = v;
                        if (v.IsError && !f.SeesErrors)
                        {
                            error ??= v;
                        }
                    }
                    else
                    {
                        one2[i] = args[i];
                    }
                }
                WorkGuard.Tick(256);
                result[r, k] = error ?? First(Fitting(Done(f, one2)));
            }
        }
        return result;
    }

    /// <summary>Where every place of a list has room for one value, the first of several is taken.</summary>
    private CellValue First(Val v) => v.Ref is { IsSimple: true } r ? At(r.Sheet, r.Area.Row1, r.Area.Col1) : One(v);

    /// <summary>A text longer than a cell can hold is no result.</summary>
    private static Val Fitting(Val v) => v.IsSingle && v.Single.IsText && v.Single.Text.Length > FunctionTable.MaxText ? ErrorCode.Value : v;

    public Val Invoke(LambdaVal l, Val[] args, bool array)
    {
        if (l.Known is { } f)
        {
            return Call(new CallNode(f.Name, [.. args.Select(a => new KnownNode(a))]) { Function = f }, array, null);
        }
        if (args.Length > l.Parameters.Count)
        {
            return ErrorCode.Value;
        }
        var scope = l.Scope;
        for (var i = 0; i < l.Parameters.Count; i++)
        {
            scope = new Scope(l.Parameters[i], i < args.Length ? args[i] : CellValue.Empty, scope);
        }
        return Run(l.Body, array, scope);
    }

    /// <summary>The functions that do not work out all of their arguments.</summary>
    private Val Special(CallNode c, bool array, Scope? scope)
    {
        var a = c.Args;
        switch (c.Name)
        {
            case "IF":
            {
                var test = Run(a[0], array, scope);
                if (IsMany(test, array) || test.IsListed)
                {
                    var tests = ToList(test).Values;
                    var yes = ToList(Run(a[1], array, scope)).Values;
                    var no = ToList(a.Count > 2 ? Run(a[2], array, scope) : false).Values;
                    var result = new ArrayVal(Math.Max(tests.Rows, Math.Max(yes.Rows, no.Rows)), Math.Max(tests.Cols, Math.Max(yes.Cols, no.Cols)));
                    for (var r = 0; r < result.Rows; r++)
                    {
                        WorkGuard.Tick(result.Cols);
                        for (var k = 0; k < result.Cols; k++)
                        {
                            var t = ToBool(tests.Spread(r, k));
                            var v = t.IsError ? t : (t.Bool ? yes : no).Spread(r, k);
                            result[r, k] = v.IsEmpty ? 0.0 : v;
                        }
                    }
                    return result;
                }
                var b = ToBool(One(test));
                if (b.IsError)
                {
                    return b;
                }
                return b.Bool ? Branch(a[1], array, scope) : a.Count > 2 ? Branch(a[2], array, scope) : false;
            }
            case "IFS":
                for (var i = 0; i + 1 < a.Count; i += 2)
                {
                    var test = Run(a[i], array, scope);
                    if (IsMany(test, array) || test.IsListed)
                    {
                        return IfsOfMany(a, i, test, array, scope);
                    }
                    var b = ToBool(One(test));
                    if (b.IsError || b.Bool)
                    {
                        return b.IsError ? b : Branch(a[i + 1], array, scope);
                    }
                }
                return ErrorCode.NA;
            case "SWITCH":
            {
                var given = Run(a[0], array, scope);
                if (IsMany(given, array) || given.IsListed)
                {
                    return SwitchOfMany(a, 1, given, null, array, scope);
                }
                var key = Zero(One(given));
                if (key.IsError)
                {
                    return key;
                }
                var i = 1;
                for (; i + 1 < a.Count; i += 2)
                {
                    var choice = Run(a[i], array, scope);
                    if (IsMany(choice, array) || choice.IsListed)
                    {
                        return SwitchOfMany(a, i, key, choice, array, scope);
                    }
                    var option = One(choice);
                    if (option.IsError)
                    {
                        return option;
                    }
                    if (Compare(key, option) == 0)
                    {
                        return Branch(a[i + 1], array, scope);
                    }
                }
                return i < a.Count ? Branch(a[i], array, scope) : ErrorCode.NA;
            }
            case "IFERROR":
            case "IFNA":
            {
                bool Wrong(CellValue v) => v.IsError && (c.Name == "IFERROR" || v.Error == ErrorCode.NA);
                var v = Run(a[0], array, scope);
                if (IsMany(v, array) || v.IsListed)
                {
                    var values = ToArray(v);
                    ArrayVal? other = null;
                    var result = new ArrayVal(values.Rows, values.Cols);
                    for (var r = 0; r < values.Rows; r++)
                    {
                        WorkGuard.Tick(values.Cols);
                        for (var k = 0; k < values.Cols; k++)
                        {
                            result[r, k] = Zero(Wrong(values[r, k]) ? (other ??= ToArray(Run(a[1], array, scope))).Spread(r, k) : values[r, k]);
                        }
                    }
                    return result;
                }
                var one = One(v);
                return Wrong(one) ? Branch(a[1], array, scope) : one;
            }
            case "CHOOSE":
            {
                var index = Run(a[0], array, scope);
                if (IsMany(index, array) || index.IsListed)
                {
                    // CHOOSE({1,2},A1:A9,C1:C9) puts columns beside each other.
                    var many = ToArray(index);
                    var choices = new ArrayVal?[a.Count];
                    ArrayVal? Choice(CellValue v) => ToNumber(v) is { IsNumber: true, Number: var n } && n >= 1 && n < a.Count ? choices[(int)n] ??= ToArray(Run(a[(int)n], array, scope)) : null;
                    var (rows, cols) = (many.Rows, many.Cols);
                    foreach (var v in many.Data)
                    {
                        (rows, cols) = Choice(v) is { } c1 ? (Math.Max(rows, c1.Rows), Math.Max(cols, c1.Cols)) : (rows, cols);
                    }
                    return Each(rows, cols, (r, k) => many.Spread(r, k) is var v && v.IsError ? v : Choice(v)?.Spread(r, k) ?? ErrorCode.Value);
                }
                var at = ToNumber(One(index));
                return at.IsError ? at : at.Number >= 1 && at.Number < a.Count ? Branch(a[(int)at.Number], array, scope) : ErrorCode.Value;
            }
            case "LET":
            {
                if (a.Count % 2 == 0)
                {
                    return ErrorCode.Value;
                }
                for (var i = 0; i + 1 < a.Count; i += 2)
                {
                    if (a[i] is not NameNode { Sheet: null } name)
                    {
                        return ErrorCode.Name;
                    }
                    scope = new Scope(name.Name, Run(a[i + 1], array, scope), scope);
                }
                return Run(a[^1], array, scope);
            }
            case "LAMBDA":
            {
                var names = new List<string>();
                foreach (var p in a.Take(a.Count - 1))
                {
                    if (p is not NameNode { Sheet: null } name)
                    {
                        return ErrorCode.Value;
                    }
                    names.Add(name.Name);
                }
                return new Val(new LambdaVal(names, a[^1], scope));
            }
            case "ISREF":
                return Run(a[0], true, scope).Ref is not null;
            case "FORMULATEXT":
            case "ISFORMULA":
            {
                if (Run(a[0], true, scope).Ref is not { } r)
                {
                    return ErrorCode.NA;
                }
                if (IsElsewhere(r))
                {
                    // Only the values of other workbooks are known, not how they come about.
                    return Keep();
                }
                var cell = r.Sheet.Cells.Get(r.Area.Row1, r.Area.Col1);
                // An array formula that was entered as one, and a "what if" table, stand in each of their cells; a result that has only spilled there does not.
                var f = cell?.Formula ?? (r.Sheet.Spills.GetValueOrDefault(Sheet.Key(r.Area.Row1, r.Area.Col1)) is { Kind: not FormulaKind.Dynamic } whole ? whole : null);
                if (c.Name == "ISFORMULA")
                {
                    return f is not null;
                }
                if (r.Sheet.IsProtected && cell is not null && r.Sheet.Book.Styles[cell.Style].HidesFormula)
                {
                    return ErrorCode.NA;
                }
                return f is null || r.Sheet.IsProtected && r.Sheet.Book.Styles[r.Sheet.StyleAt(f.Row, f.Col)].HidesFormula ? ErrorCode.NA : f.Display(f.Row, f.Col, Book.Syntax);
            }
            default:
                Unsupported = true;
                return ErrorCode.Name;
        }
    }

    // ---- The same for whole lists: every place has its own answer. An empty cell becomes 0 there. ----

    private static bool IsMany(Val v, bool array) => !v.IsSingle && v.Lambda is null && (array || v.Array is not null) && !(v.Ref?.IsSingle ?? false);

    private static CellValue Zero(CellValue v) => v.IsEmpty ? 0.0 : v;

    private static ArrayVal Each(int rows, int cols, Func<int, int, CellValue> f)
    {
        var result = new ArrayVal(rows, cols);
        for (var r = 0; r < rows; r++)
        {
            WorkGuard.Tick(cols * 4);
            for (var k = 0; k < cols; k++)
            {
                result[r, k] = Zero(f(r, k));
            }
        }
        return result;
    }

    /// <summary>IFS from the first test on that is a list.</summary>
    private Val IfsOfMany(IReadOnlyList<Node> a, int from, Val first, bool array, Scope? scope)
    {
        var parts = new List<(ArrayVal Test, ArrayVal Value)>();
        for (var i = from; i + 1 < a.Count; i += 2)
        {
            parts.Add((ToArray(i == from ? first : Run(a[i], array, scope)), ToArray(Branch(a[i + 1], array, scope))));
        }
        return Each(parts.Max(p => Math.Max(p.Test.Rows, p.Value.Rows)), parts.Max(p => Math.Max(p.Test.Cols, p.Value.Cols)), (r, k) =>
        {
            foreach (var (test, value) in parts)
            {
                var t = ToBool(test.Spread(r, k));
                if (t.IsError || t.Bool)
                {
                    return t.IsError ? t : value.Spread(r, k);
                }
            }
            return ErrorCode.NA;
        });
    }

    /// <summary>SWITCH where the value looked at or one of the choices is a list; the choices before <paramref name="from"/> have not been met.</summary>
    private Val SwitchOfMany(IReadOnlyList<Node> a, int from, Val key, Val? first, bool array, Scope? scope)
    {
        var keys = ToArray(key);
        var parts = new List<(ArrayVal Choice, ArrayVal Value)>();
        var i = from;
        for (; i + 1 < a.Count; i += 2)
        {
            parts.Add((ToArray(i == from && first is { } given ? given : Run(a[i], array, scope)), ToArray(Branch(a[i + 1], array, scope))));
        }
        var other = i < a.Count ? ToArray(Branch(a[i], array, scope)) : new ArrayVal(1, 1, [ErrorCode.NA]);
        return Each(Math.Max(Math.Max(keys.Rows, other.Rows), parts.Count == 0 ? 1 : parts.Max(p => Math.Max(p.Choice.Rows, p.Value.Rows))), Math.Max(Math.Max(keys.Cols, other.Cols), parts.Count == 0 ? 1 : parts.Max(p => Math.Max(p.Choice.Cols, p.Value.Cols))), (r, k) =>
        {
            var v = Zero(keys.Spread(r, k));
            if (v.IsError)
            {
                return v;
            }
            foreach (var (choice, value) in parts)
            {
                var c = choice.Spread(r, k);
                if (c.IsError || Compare(v, c) == 0)
                {
                    return c.IsError ? c : value.Spread(r, k);
                }
            }
            return other.Spread(r, k);
        });
    }

    /// <summary>The chosen branch; an argument left out counts as 0.</summary>
    private Val Branch(Node node, bool array, Scope? scope) => node is MissingNode ? 0.0 : Run(node, array, scope);
}
