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
            var arrays = a[..^1].Select(e.ToArray).ToList();
            var result = new ArrayVal(arrays.Max(x => x.Rows), arrays.Max(x => x.Cols));
            for (var r = 0; r < result.Rows; r++)
            {
                for (var c = 0; c < result.Cols; c++)
                {
                    result[r, c] = Alone(e, e.Invoke(f, [.. arrays.Select(x => (Val)x.Spread(r, c))], true));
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
            foreach (var v in e.ToArray(a[1]).Data)
            {
                sum = e.Invoke(f, [sum, v], true);
            }
            return sum;
        });
        Add("SCAN", "SCAN", 3, 3, "a", L, (e, a) =>
        {
            if (a[2].Lambda is not { } f)
            {
                return ErrorCode.Value;
            }
            var source = e.ToArray(a[1]);
            var result = new ArrayVal(source.Rows, source.Cols);
            var sum = a[0];
            for (var i = 0; i < source.Data.Length; i++)
            {
                sum = e.Invoke(f, [sum, source.Data[i]], true);
                result.Data[i] = Alone(e, sum);
            }
            return result;
        }, array: true);
        Add("BYROW", "BYROW", 2, 2, "a", L, (e, a) => a[1].Lambda is not { } f ? ErrorCode.Value
            : ArrayVal.Column([.. RowsOf(e.ToArray(a[0])).Select(r => Alone(e, e.Invoke(f, [ArrayVal.Row(r)], true)))]), array: true);
        Add("BYCOL", "BYCOL", 2, 2, "a", L, (e, a) => a[1].Lambda is not { } f ? ErrorCode.Value
            : ArrayVal.Row([.. RowsOf(e.ToArray(a[0]).Transpose()).Select(r => Alone(e, e.Invoke(f, [ArrayVal.Column(r)], true)))]), array: true);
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
    private static CellValue Alone(Eval e, Val v)
    {
        if (v.Lambda is not null)
        {
            return ErrorCode.Calc;
        }
        var a = e.ToArray(v);
        return a.Rows == 1 && a.Cols == 1 ? a[0, 0] : ErrorCode.Calc;
    }

    private static IEnumerable<CellValue[]> RowsOf(ArrayVal a) => Enumerable.Range(0, a.Rows).Select(r => a.Data.AsSpan(r * a.Cols, a.Cols).ToArray());

    private static (CellValue? Error, int True, int False) Bools(Eval e, Val[] args)
    {
        int yes = 0, no = 0;
        foreach (var a in args)
        {
            foreach (var v in e.Values(a))
            {
                var b = v;
                if (a.IsSingle)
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
