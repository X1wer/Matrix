// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Formulas;

/// <summary>A condition of COUNTIF and its relatives: "&gt;=5", "alma*", "&lt;&gt;".</summary>
public sealed class Criterion
{
    private readonly Eval _eval;
    private readonly string _op;
    private readonly CellValue _value;
    private readonly bool _pattern;

    public Criterion(Eval eval, CellValue condition)
    {
        _eval = eval;
        _op = "=";
        if (!condition.IsText)
        {
            _value = condition.IsEmpty ? 0.0 : condition;
            return;
        }
        var s = condition.Text;
        var given = false;
        foreach (var op in (ReadOnlySpan<string>)["<=", ">=", "<>", "<", ">", "="])
        {
            if (s.StartsWith(op, StringComparison.Ordinal))
            {
                _op = op;
                s = s[op.Length..];
                given = true;
                break;
            }
        }
        if (s.Length == 0)
        {
            // "=" and "<>" ask for (non-)empty cells, "" also accepts empty texts.
            _value = given ? CellValue.Empty : CellValue.EmptyText;
            return;
        }
        _value = Eval.ToBool(s) is { IsBool: true } b ? b : Errors.TryParse(s, out var e) ? e : InputParser.TryNumber(s, eval.Culture, eval.Book.Date1904, out var n) ? n : s;
        _pattern = _value.IsText && _op is "=" or "<>" && s.IndexOfAny(['*', '?', '~']) >= 0;
    }

    /// <summary>Empty cells meet the condition too.</summary>
    public bool MatchesEmpty => Matches(CellValue.Empty);

    public bool Matches(CellValue v)
    {
        switch (_op)
        {
            case "=":
                return Same(v);
            case "<>":
                return !Same(v);
        }
        if (v.IsEmpty || v.IsError || v.Kind != _value.Kind)
        {
            return false;
        }
        var d = _eval.Compare(v, _value);
        return _op switch { "<" => d < 0, "<=" => d <= 0, ">" => d > 0, _ => d >= 0 };
    }

    private bool Same(CellValue v)
    {
        if (_value.IsEmpty)
        {
            return v.IsEmpty;
        }
        if (_value.IsText)
        {
            return _value.Text.Length == 0 ? v.IsEmpty || v.IsText && v.Text.Length == 0 : v.IsText && (_pattern ? Wildcard.IsMatch(v.Text, _value.Text) : _eval.CompareText(v.Text, _value.Text) == 0);
        }
        if (_value.IsNumber)
        {
            return v.IsNumber ? Eval.CompareNumbers(v.Number, _value.Number) == 0
                : v.IsText && InputParser.TryNumber(v.Text, _eval.Culture, _eval.Book.Date1904, out var n) && Eval.CompareNumbers(n, _value.Number) == 0;
        }
        return v == _value;
    }
}

/// <summary>The * and ? of searches; ~ takes their meaning away.</summary>
public static class Wildcard
{
    public static bool IsMatch(string text, string pattern)
    {
        WorkGuard.Tick(text.Length);
        return Match(text, 0, pattern, true) >= 0;
    }

    /// <summary>The first place where the pattern fits; its length is in <paramref name="length"/>.</summary>
    public static int Find(string text, string pattern, int from, out int length)
    {
        for (var i = from; i <= text.Length; i++)
        {
            WorkGuard.Tick(text.Length - i);
            var end = Match(text, i, pattern, false);
            if (end >= 0)
            {
                length = end - i;
                return i;
            }
        }
        length = 0;
        return -1;
    }

    /// <summary>Where the match ends, or -1.</summary>
    private static int Match(string s, int i, string p, bool whole)
    {
        int j = 0, star = -1, back = 0;
        while (true)
        {
            if (j == p.Length && (!whole || i == s.Length))
            {
                return i;
            }
            if (j < p.Length && p[j] == '*')
            {
                star = ++j;
                back = i;
                continue;
            }
            if (i < s.Length && j < p.Length)
            {
                var escaped = p[j] == '~' && j + 1 < p.Length && p[j + 1] is '*' or '?' or '~';
                var c = escaped ? p[j + 1] : p[j];
                if (!escaped && c == '?' || Same(s[i], c))
                {
                    i++;
                    j += escaped ? 2 : 1;
                    continue;
                }
            }
            if (star < 0 || back >= s.Length)
            {
                return -1;
            }
            i = ++back;
            j = star;
        }
    }

    private static bool Same(char a, char b) => a == b || char.ToUpperInvariant(a) == char.ToUpperInvariant(b);
}

public static partial class FunctionTable
{
    /// <summary>
    /// The numbers of the arguments as SUM and most others take them: in ranges and arrays only real numbers count, a
    /// number typed right into the formula may also be a text or TRUE. The first error stops it.
    /// </summary>
    private static CellValue? Numbers(Eval e, IEnumerable<Val> args, List<double> into, bool all = false)
    {
        foreach (var a in args)
        {
            if (a.IsSingle && !a.IsListed)
            {
                var n = e.ToNumber(a.Single);
                if (!n.IsNumber)
                {
                    return n;
                }
                into.Add(n.Number);
                continue;
            }
            if (a.Ref is { } cells)
            {
                foreach (var (sheet, area) in cells.Areas)
                {
                    if (e.Book.Calculator.Numbers(sheet, area, into, all) is { } error)
                    {
                        return error;
                    }
                }
                continue;
            }
            foreach (var v in e.Values(a))
            {
                if (v.IsNumber)
                {
                    into.Add(v.Number);
                }
                else if (v.IsError)
                {
                    return v;
                }
                // In a list that was worked out or written into the formula, texts, TRUE and FALSE do not count, not even for the "A" functions.
            }
        }
        return null;
    }

    /// <summary>For functions that take whatever they get for a list.</summary>
    private static Val Listed(Val v) => v.IsSingle && !v.Single.IsError ? new Val(new ArrayVal(1, 1, [v.Single])) : v;

    /// <summary>For functions that want numbers only: anything else is an error, empty cells do not count.</summary>
    private static CellValue? OnlyNumbers(Eval e, IEnumerable<Val> args, List<double> into)
    {
        foreach (var v in args.SelectMany(e.Values))
        {
            if (v.IsEmpty)
            {
                continue;
            }
            var n = v.IsBool ? ErrorCode.Value : e.ToNumber(v);
            if (!n.IsNumber)
            {
                return n;
            }
            into.Add(n.Number);
        }
        return null;
    }

    private static FunctionBody StrictStat(Func<List<double>, CellValue> f) => (e, a) =>
    {
        var list = new List<double>();
        return OnlyNumbers(e, a, list) is { } error ? error : f(list);
    };

    /// <summary>A function of a list of numbers; an empty list gives the error (null: the function deals with it).</summary>
    private static FunctionBody Stat(Func<List<double>, CellValue> f, ErrorCode? whenEmpty = null, bool all = false) => (e, a) =>
    {
        var list = new List<double>();
        return Numbers(e, a, list, all) is { } error ? error : list.Count == 0 && whenEmpty is { } code ? code : f(list);
    };

    /// <summary>Two ranges of the same size, number by number; pairs with an empty cell or a text are left out.</summary>
    private static CellValue? Pairs(Eval e, Val first, Val second, List<double> xs, List<double> ys)
    {
        var a = e.ToArray(first);
        var b = e.ToArray(second);
        long Full(Val v, ArrayVal x) => v.Ref is { IsSimple: true } r ? r.Area.Count : x.Data.Length;
        if (Full(first, a) != Full(second, b))
        {
            return ErrorCode.NA;
        }
        var same = a.Rows == b.Rows && a.Cols == b.Cols;
        for (var i = 0; i < Math.Max(a.Data.Length, b.Data.Length); i++)
        {
            CellValue x, y;
            if (same || a.Data.Length == b.Data.Length)
            {
                (x, y) = (a.Data[i], b.Data[i]);
            }
            else
            {
                // Trimmed differently: what is beyond the end is empty.
                var (r, c) = (i / Math.Max(a.Cols, b.Cols), i % Math.Max(a.Cols, b.Cols));
                x = r < a.Rows && c < a.Cols ? a[r, c] : CellValue.Empty;
                y = r < b.Rows && c < b.Cols ? b[r, c] : CellValue.Empty;
            }
            if (x.IsError || y.IsError)
            {
                return x.IsError ? x : y;
            }
            if (x.IsNumber && y.IsNumber)
            {
                xs.Add(x.Number);
                ys.Add(y.Number);
            }
        }
        return null;
    }

    private static FunctionBody Pair(Func<List<double>, List<double>, CellValue> f) => (e, a) =>
    {
        List<double> x = [], y = [];
        return Pairs(e, a[0], a[1], x, y) is { } error ? error : x.Count == 0 ? ErrorCode.Div0 : f(x, y);
    };

    private static FunctionBody Fn(Func<double, double> f) => (_, a) => f(a[0].Single.Number);

    private static FunctionBody Fn(Func<double, double, CellValue> f) => (_, a) => f(a[0].Single.Number, a[1].Single.Number);

    private static double Sum(IEnumerable<double> list)
    {
        // Kahan's way: the lost ends of the numbers are carried on.
        double sum = 0, lost = 0;
        foreach (var x in list)
        {
            var y = x - lost;
            var t = sum + y;
            lost = t - sum - y;
            sum = t;
        }
        return double.IsFinite(sum) ? sum : list.Sum();
    }

    private static double SumSquares(List<double> list, double mean) => Sum(list.Select(x => (x - mean) * (x - mean)));

    /// <summary>The rows and columns of the conditions of SUMIFS, COUNTIFS… all met; false when the ranges differ in size.</summary>
    private static CellValue? Filtered(Eval e, Val? values, Val[] a, int from, Action<CellValue> each, Action<long>? emptyRest = null)
    {
        var tests = new List<(RefVal Ref, Criterion Criterion)>();
        for (var i = from; i + 1 < a.Length; i += 2)
        {
            if (a[i].Ref is not { IsSimple: true } r)
            {
                return ErrorCode.Value;
            }
            tests.Add((r, new Criterion(e, e.One(a[i + 1]))));
        }
        var shape = tests[0].Ref.Area;
        var sum = values?.Ref;
        if (values is not null && sum is not { IsSimple: true } || tests.Exists(t => t.Ref.Area.Rows != shape.Rows || t.Ref.Area.Cols != shape.Cols))
        {
            return ErrorCode.Value;
        }
        if (from > 0 && sum is not null && (sum.Area.Rows != shape.Rows || sum.Area.Cols != shape.Cols))
        {
            // SUMIFS and the others with several conditions want the same size everywhere.
            return ErrorCode.Value;
        }
        // SUMIF adds a range as large as the tested one, starting where the given one starts.
        var sumArea = sum is null ? default : new Area(sum.Area.Row1, sum.Area.Col1, Math.Min(A1.MaxRows - 1, sum.Area.Row1 + shape.Rows - 1), Math.Min(A1.MaxCols - 1, sum.Area.Col1 + shape.Cols - 1));
        if (sum is not null && !e.Knows(sum.Sheet, sumArea))
        {
            return e.Keep();
        }
        int rows = 1, cols = 1;
        foreach (var (sheet, area) in tests.Select(t => (t.Ref.Sheet, t.Ref.Area)).Concat(sum is null ? [] : [(sum.Sheet, sumArea)]))
        {
            var t = Eval.Trim(sheet, area);
            rows = Math.Max(rows, t.Rows);
            cols = Math.Max(cols, t.Cols);
        }
        rows = Math.Min(rows, shape.Rows);
        cols = Math.Min(cols, shape.Cols);
        CellValue[] Load(RefVal r, Area x)
        {
            var part = new Area(x.Row1, x.Col1, x.Row1 + rows - 1, x.Col1 + cols - 1);
            if (part.Row2 < A1.MaxRows && part.Col2 < A1.MaxCols && part.Count >= KnownRange.Worthwhile)
            {
                return e.Book.Calculator.Known(r.Sheet, part).Data;
            }
            var data = new CellValue[rows * cols];
            foreach (var (row, col, v) in e.Book.Calculator.ValuesIn(r.Sheet, new Area(x.Row1, x.Col1, Math.Min(A1.MaxRows - 1, part.Row2), Math.Min(A1.MaxCols - 1, part.Col2))))
            {
                data[(row - x.Row1) * cols + col - x.Col1] = v;
            }
            return data;
        }
        var met = new bool[rows * cols];
        Array.Fill(met, true);
        foreach (var (r, criterion) in tests)
        {
            // The tested ranges have the shape of the first one, which ends on the sheet: so does the part of them that is looked at.
            var part = new Area(r.Area.Row1, r.Area.Col1, r.Area.Row1 + rows - 1, r.Area.Col1 + cols - 1);
            if (part.Count >= KnownRange.Worthwhile)
            {
                e.Book.Calculator.Known(r.Sheet, part).Keep(criterion, met);
                continue;
            }
            var data = Load(r, r.Area);
            WorkGuard.Tick(met.Length);
            for (var i = 0; i < met.Length; i++)
            {
                met[i] = met[i] && criterion.Matches(data[i]);
            }
        }
        var taken = sum is null ? null : Load(sum, sumArea);
        for (var i = 0; i < met.Length; i++)
        {
            if (met[i])
            {
                each(taken is null ? CellValue.Empty : taken[i]);
            }
        }
        if (tests.TrueForAll(t => t.Criterion.MatchesEmpty))
        {
            emptyRest?.Invoke(shape.Count - (long)rows * cols);
        }
        return null;
    }

    private static string Upper(Eval e, string s) => s.ToUpper(e.Culture);

    private static ArrayVal Matrix(double[,] m)
    {
        var r = new ArrayVal(m.GetLength(0), m.GetLength(1));
        for (var i = 0; i < r.Rows; i++)
        {
            for (var j = 0; j < r.Cols; j++)
            {
                r[i, j] = m[i, j];
            }
        }
        return r;
    }

    /// <summary>An array of numbers only; null when something else is in it.</summary>
    private static double[,]? Matrix(Eval e, Val v)
    {
        var a = e.ToArray(v);
        if (v.Ref is { } r && r.Area.Count != a.Data.Length)
        {
            return null;
        }
        var m = new double[a.Rows, a.Cols];
        for (var i = 0; i < a.Rows; i++)
        {
            for (var j = 0; j < a.Cols; j++)
            {
                if (!a[i, j].IsNumber)
                {
                    return null;
                }
                m[i, j] = a[i, j].Number;
            }
        }
        return m;
    }

    private static CellValue? FirstError(IEnumerable<CellValue> values)
    {
        foreach (var v in values)
        {
            if (v.IsError)
            {
                return v;
            }
        }
        return null;
    }

    private static string Invariant(double v) => v.ToString("R", CultureInfo.InvariantCulture);

    /// <summary>As long as the text of a cell can be.</summary>
    internal const int MaxText = 32767;

    /// <summary>More terms than this are not added up one by one: it would take the user's time for nothing.</summary>
    private const double MostTerms = 10_000_000;

    private static StringBuilder Appended(StringBuilder sb, string s) => sb.Length + s.Length > MaxText ? throw new FormulaLimitException() : sb.Append(s);

    /// <summary>The sum of the terms with these numbers; #NUM! when there are too many of them.</summary>
    private static CellValue SumOf(double from, double to, Func<double, double> term)
    {
        if (to - from > MostTerms)
        {
            return ErrorCode.Num;
        }
        double sum = 0;
        for (var k = from; k <= to; k++)
        {
            WorkGuard.Tick(32);
            sum += term(k);
        }
        return sum;
    }
}
