// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Formulas;

public static partial class FunctionTable
{
    private static void AddLogic()
    {
        const FunctionCategory L = FunctionCategory.Logic;
        const int Many = 255;
        // The ones without a body work out only the arguments they need; see Eval.Special.
        Add("IF", "HA", 2, 3, "vvv", L, null);
        Add("IFS", "HAELSŐIGAZ", 2, Many, "v", L, null);
        Add("SWITCH", "ÁTVÁLT", 3, Many, "v", L, null);
        Add("IFERROR", "HAHIBA", 2, 2, "vv", L, null);
        Add("IFNA", "HAHIÁNYZIK", 2, 2, "vv", L, null);
        Add("LET", "LET", 3, Many, "v", L, null);
        Add("LAMBDA", "LAMBDA", 1, Many, "v", L, null);
        Add("TRUE", "IGAZ", 0, 0, "", L, (_, _) => true);
        Add("FALSE", "HAMIS", 0, 0, "", L, (_, _) => false);
        Add("NOT", "NEM", 1, 1, "b", L, (_, a) => !a[0].Single.Bool);
        Add("AND", "ÉS", 1, Many, "r", L, (e, a) => Bools(e, a) is var (error, t, f) && error is { } x ? x : t + f == 0 ? ErrorCode.Value : f == 0);
        Add("OR", "VAGY", 1, Many, "r", L, (e, a) => Bools(e, a) is var (error, t, f) && error is { } x ? x : t + f == 0 ? ErrorCode.Value : t > 0);
        Add("XOR", "XVAGY", 1, Many, "r", L, (e, a) => Bools(e, a) is var (error, t, f) && error is { } x ? x : t + f == 0 ? ErrorCode.Value : t % 2 == 1);

        Add("ISOMITTED", "ISOMITTED", 1, 1, "v", L, (_, a) => a[0].IsSingle && a[0].Single.IsEmpty);
        Add("MAP", "TÉRKÉP/MAP", 2, Many, "a", L, (e, a) =>
        {
            if (a[^1].Lambda is not { } f)
            {
                return ErrorCode.Value;
            }
            var arrays = a[..^1].Select(x => Items(e, x)).ToList();
            var result = new ArrayVal(arrays.Max(x => x.Rows), arrays.Max(x => x.Cols));
            for (var r = 0; r < result.Rows; r++)
            {
                for (var c = 0; c < result.Cols; c++)
                {
                    result[r, c] = Alone(e, e.Invoke(f, [.. arrays.Select(x => x.At(r, c))], true));
                }
            }
            return result;
        }, array: true);
        Add("REDUCE", "REDUCE", 3, 3, "a", L, (e, a) =>
        {
            if (a[2].Lambda is not { } f)
            {
                return ErrorCode.Value;
            }
            var sum = a[0];
            var items = Items(e, a[1]);
            for (var i = 0; i < items.Rows * items.Cols; i++)
            {
                sum = e.Invoke(f, [sum, items.At(i / items.Cols, i % items.Cols)], true);
            }
            return sum;
        });
        Add("SCAN", "SCAN", 3, 3, "a", L, (e, a) =>
        {
            if (a[2].Lambda is not { } f)
            {
                return ErrorCode.Value;
            }
            var source = Items(e, a[1]);
            var result = new ArrayVal(source.Rows, source.Cols);
            var sum = a[0];
            for (var i = 0; i < result.Data.Length; i++)
            {
                sum = e.Invoke(f, [sum, source.At(i / source.Cols, i % source.Cols)], true);
                result.Data[i] = Alone(e, sum);
            }
            return result;
        }, array: true);
        Add("BYROW", "BYROW", 2, 2, "a", L, (e, a) => a[1].Lambda is not { } f ? ErrorCode.Value
            : ArrayVal.Column([.. Rows(e, a[0]).Select(r => Alone(e, e.Invoke(f, [r], true)))]), array: true);
        Add("BYCOL", "BYCOL", 2, 2, "a", L, (e, a) => a[1].Lambda is not { } f ? ErrorCode.Value
            : ArrayVal.Row([.. Cols(e, a[0]).Select(r => Alone(e, e.Invoke(f, [r], true)))]), array: true);
        Add("MAKEARRAY", "MAKEARRAY", 3, 3, "nna", L, (e, a) =>
        {
            if (a[2].Lambda is not { } f || I(a, 0) < 1 || I(a, 1) < 1)
            {
                return ErrorCode.Value;
            }
            var result = new ArrayVal(I(a, 0), I(a, 1));
            for (var r = 0; r < result.Rows; r++)
            {
                for (var c = 0; c < result.Cols; c++)
                {
                    result[r, c] = Alone(e, e.Invoke(f, [r + 1.0, c + 1.0], true));
                }
            }
            return result;
        }, array: true);
    }

    /// <summary>One value of a result; an array inside an array is not possible.</summary>
    internal static CellValue Alone(Eval e, Val v)
    {
        if (v.Lambda is not null || v.Functions is not null)
        {
            return ErrorCode.Calc;
        }
        var a = e.ToArray(v);
        return a.Rows == 1 && a.Cols == 1 ? a[0, 0] : ErrorCode.Calc;
    }

    /// <summary>One item after the other; of cells each item is a cell again, so that ROW and COUNTA see what they would see in it.</summary>
    private static (int Rows, int Cols, Func<int, int, Val> At) Items(Eval e, Val v)
    {
        var a = e.ToArray(v);
        if (v.Ref is not { IsSimple: true } cells)
        {
            return (a.Rows, a.Cols, (r, c) => a.Spread(r, c));
        }
        return (a.Rows, a.Cols, (r, c) =>
        {
            (r, c) = (a.Rows == 1 ? 0 : r, a.Cols == 1 ? 0 : c);
            return r < a.Rows && c < a.Cols ? new RefVal(cells.Sheet, Area.Of(cells.Area.Row1 + r, cells.Area.Col1 + c)) : (Val)ErrorCode.NA;
        });
    }

    /// <summary>Line by line; of cells each line is cells again, so that COUNTA passes over the empty ones.</summary>
    private static IEnumerable<Val> Rows(Eval e, Val v) => v.Ref is { IsSimple: true } r
        ? Enumerable.Range(r.Area.Row1, e.ToArray(v).Rows).Select(i => (Val)new RefVal(r.Sheet, r.Area with { Row1 = i, Row2 = i })) : RowsOf(e.ToArray(v)).Select(x => (Val)ArrayVal.Row(x));

    /// <inheritdoc cref="Rows" />
    private static IEnumerable<Val> Cols(Eval e, Val v) => v.Ref is { IsSimple: true } r
        ? Enumerable.Range(r.Area.Col1, e.ToArray(v).Cols).Select(i => (Val)new RefVal(r.Sheet, r.Area with { Col1 = i, Col2 = i })) : RowsOf(e.ToArray(v).Transpose()).Select(x => (Val)ArrayVal.Column(x));

    private static IEnumerable<CellValue[]> RowsOf(ArrayVal a) => Enumerable.Range(0, a.Rows).Select(r => a.Data.AsSpan(r * a.Cols, a.Cols).ToArray());

    private static (CellValue? Error, int True, int False) Bools(Eval e, Val[] args)
    {
        int yes = 0, no = 0;
        foreach (var a in args)
        {
            foreach (var v in e.Values(a))
            {
                var b = v;
                if (a.IsSingle && !a.IsListed)
                {
                    b = Eval.ToBool(v);
                }
                if (b.IsError)
                {
                    return (b, 0, 0);
                }
                if (b.IsBool || b.IsNumber)
                {
                    _ = b.Bool ? yes++ : no++;
                }
            }
        }
        return (null, yes, no);
    }
}
