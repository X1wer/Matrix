// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Formulas;

public static partial class FunctionTable
{
    private static void AddMath()
    {
        const FunctionCategory M = FunctionCategory.Math;
        const FunctionCategory G = FunctionCategory.Engineering;
        const int Many = 255;

        Add("SUM", "SZUM", 1, Many, "r", M, (e, a) =>
        {
            var list = new List<double>();
            return Numbers(e, a, list) is { } error ? error : Sum(list);
        });
        Add("SUMIF", "SZUMHA", 2, 3, "rar", M, (e, a) => PerCriterion(e, a, 1, c => SumIfs(e, a.Length > 2 && Has(a, 2) ? a[2] : a[0], [a[0], c], 0)));
        Add("SUMIFS", "SZUMHATÖBB", 3, Many, "r|ra", M, (e, a) => a.Length % 2 == 0 ? ErrorCode.Value : PerCriteria(e, a, 1, b => SumIfs(e, b[0], b, 1)));
        Add("SUMPRODUCT", "SZORZATÖSSZEG", 1, Many, "a", M, (e, a) =>
        {
            var arrays = a.Select(e.ToArray).ToList();
            long Rows(int i) => a[i].Ref is { IsSimple: true } r ? r.Area.Rows : arrays[i].Rows;
            long Cols(int i) => a[i].Ref is { IsSimple: true } r ? r.Area.Cols : arrays[i].Cols;
            for (var i = 1; i < a.Length; i++)
            {
                if (Rows(i) != Rows(0) || Cols(i) != Cols(0))
                {
                    return ErrorCode.Value;
                }
            }
            int rows = arrays.Min(x => x.Rows), cols = arrays.Min(x => x.Cols);
            var list = new List<double>(rows * cols);
            for (var r = 0; r < rows; r++)
            {
                for (var c = 0; c < cols; c++)
                {
                    var p = 1.0;
                    foreach (var x in arrays)
                    {
                        var v = x[r, c];
                        if (v.IsError)
                        {
                            return v;
                        }
                        p *= v.IsNumber ? v.Number : 0;
                    }
                    list.Add(p);
                }
            }
            return Sum(list);
        });
        Add("SUMSQ", "NÉGYZETÖSSZEG", 1, Many, "r", M, Stat(l => Sum(l.Select(x => x * x))));
        Add("SUMX2MY2", "SZUMX2BŐLY2", 2, 2, "aa", M, Pair((x, y) => Sum(x.Zip(y, (p, q) => p * p - q * q))));
        Add("SUMX2PY2", "SZUMX2MEGY2", 2, 2, "aa", M, Pair((x, y) => Sum(x.Zip(y, (p, q) => p * p + q * q))));
        Add("SUMXMY2", "SZUMXBŐLY2", 2, 2, "aa", M, Pair((x, y) => Sum(x.Zip(y, (p, q) => (p - q) * (p - q)))));
        Add("PRODUCT", "SZORZAT", 1, Many, "r", M, Stat(l => l.Count == 0 ? 0 : l.Aggregate(1.0, (p, x) => p * x)));
        Add("SUBTOTAL", "RÉSZÖSSZEG", 2, Many, "n|r", M, (e, a) => I(a, 0) is (>= 1 and <= 11) or (>= 101 and <= 111) ? Subtotal(e, I(a, 0) % 100, a[1..], I(a, 0) > 100, false, true) : ErrorCode.Value);
        Add("AGGREGATE", "ÖSSZESÍT", 3, Many, "nn|r", M, (e, a) =>
        {
            var option = I(a, 1);
            var f = I(a, 0);
            if (option is < 0 or > 7 || f is < 1 or > 19)
            {
                return ErrorCode.Value;
            }
            double? k = f >= 14 ? a.Length > 3 && e.ToNumber(e.One(a[3])) is { IsNumber: true } n ? n.Number : null : null;
            return f >= 14 && k is null ? ErrorCode.Value : Subtotal(e, f, f >= 14 ? a[2..3] : a[2..], option is 1 or 3 or 5 or 7, option is 2 or 3 or 6 or 7, option < 4, k ?? 0);
        });

        Add("ROUND", "KEREKÍTÉS", 2, 2, "nn", M, Fn((x, d) => Round(x, d, MidpointRounding.AwayFromZero)));
        Add("ROUNDDOWN", "KEREK.LE", 2, 2, "nn", M, Fn((x, d) => Round(x, d, MidpointRounding.ToZero)));
        Add("ROUNDUP", "KEREK.FEL", 2, 2, "nn", M, Fn((x, d) => RoundUp(x, d)));
        Add("TRUNC", "CSONK", 1, 2, "nn", M, (_, a) => Round(N(a, 0), N(a, 1), MidpointRounding.ToZero));
        Add("INT", "INT", 1, 1, "n", M, Fn(x => Math.Floor(x)));
        Add("MROUND", "TÖBBSZ.KEREKÍT", 2, 2, "nn", M, Fn((x, m) => m == 0 ? 0.0 : x * m < 0 ? ErrorCode.Num : Clean(Math.Round(Clean(x / m), MidpointRounding.AwayFromZero) * m)));
        Add("CEILING", "PLAFON", 2, 2, "nn", M, Fn((x, m) => m == 0 ? 0.0 : x > 0 && m < 0 ? ErrorCode.Num : Clean(Math.Ceiling(Clean(x / m)) * m)));
        Add("FLOOR", "PADLÓ", 2, 2, "nn", M, Fn((x, m) => m == 0 ? x == 0 ? 0.0 : ErrorCode.Div0 : x > 0 && m < 0 ? ErrorCode.Num : Clean(Math.Floor(Clean(x / m)) * m)));
        FunctionBody up = (_, a) => N(a, 1, 1) is var m && m == 0 ? 0.0 : Clean(Math.Ceiling(Clean(N(a, 0) / Math.Abs(m))) * Math.Abs(m));
        FunctionBody down = (_, a) => N(a, 1, 1) is var m && m == 0 ? 0.0 : Clean(Math.Floor(Clean(N(a, 0) / Math.Abs(m))) * Math.Abs(m));
        Add("CEILING.PRECISE", "PLAFON.PONTOS", 1, 2, "nn", M, up);
        Add("ISO.CEILING", "ISO.PLAFON", 1, 2, "nn", M, up);
        Add("FLOOR.PRECISE", "PADLÓ.PONTOS", 1, 2, "nn", M, down);
        Add("CEILING.MATH", "PLAFON.MAT", 1, 3, "nnn", M, (e, a) => N(a, 0) < 0 && N(a, 2) != 0 && N(a, 1, 1) is var m ? m == 0 ? 0.0 : -Clean(Math.Ceiling(Clean(-N(a, 0) / Math.Abs(m))) * Math.Abs(m)) : up(e, a[..Math.Min(2, a.Length)]));
        Add("FLOOR.MATH", "PADLÓ.MAT", 1, 3, "nnn", M, (e, a) => N(a, 0) < 0 && N(a, 2) != 0 && N(a, 1, 1) is var m ? m == 0 ? 0.0 : -Clean(Math.Floor(Clean(-N(a, 0) / Math.Abs(m))) * Math.Abs(m)) : down(e, a[..Math.Min(2, a.Length)]));
        Add("EVEN", "PÁROS", 1, 1, "n", M, Fn(x => Math.Sign(x) * Math.Ceiling(Math.Abs(x) / 2) * 2));
        Add("ODD", "PÁRATLAN", 1, 1, "n", M, Fn(x => x == 0 ? 1 : Math.Sign(x) * (Math.Ceiling((Math.Abs(x) - 1) / 2) * 2 + 1)));

        Add("ABS", "ABS", 1, 1, "n", M, Fn(Math.Abs));
        Add("SIGN", "ELŐJEL", 1, 1, "n", M, Fn(x => Math.Sign(x)));
        Add("MOD", "MARADÉK", 2, 2, "nn", M, Fn((x, y) => y == 0 ? ErrorCode.Div0 : Modulo(x, y)));
        Add("QUOTIENT", "KVÓCIENS", 2, 2, "nn", M, Fn((x, y) => y == 0 ? ErrorCode.Div0 : Math.Truncate(x / y)));
        Add("POWER", "HATVÁNY", 2, 2, "nn", M, Fn(Eval.Power));
        Add("SQRT", "GYÖK", 1, 1, "n", M, Fn(Math.Sqrt));
        Add("SQRTPI", "GYÖKPI", 1, 1, "n", M, Fn(x => Math.Sqrt(x * Math.PI)));
        Add("EXP", "KITEVŐ", 1, 1, "n", M, Fn(Math.Exp));
        Add("LN", "LN", 1, 1, "n", M, (_, a) => N(a, 0) <= 0 ? ErrorCode.Num : Math.Log(N(a, 0)));
        Add("LOG10", "LOG10", 1, 1, "n", M, (_, a) => N(a, 0) <= 0 ? ErrorCode.Num : Math.Log10(N(a, 0)));
        Add("LOG", "LOG", 1, 2, "nn", M, (_, a) => N(a, 1, 10) is var b && (N(a, 0) <= 0 || b <= 0) ? ErrorCode.Num : b == 1 ? ErrorCode.Div0 : b == 10 ? Math.Log10(N(a, 0)) : Clean(Math.Log(N(a, 0)) / Math.Log(b)));
        Add("PI", "PI", 0, 0, "", M, (_, _) => Math.PI);

        Add("SIN", "SIN", 1, 1, "n", M, Fn(OldTrig.Sin));
        Add("COS", "COS", 1, 1, "n", M, Fn(OldTrig.Cos));
        Add("TAN", "TAN", 1, 1, "n", M, Fn(OldTrig.Tan));
        Add("ASIN", "ARCSIN", 1, 1, "n", M, Fn(Math.Asin));
        Add("ACOS", "ARCCOS", 1, 1, "n", M, Fn(Math.Acos));
        Add("ATAN", "ARCTAN", 1, 1, "n", M, Fn(Math.Atan));
        Add("ATAN2", "ARCTAN2", 2, 2, "nn", M, Fn((x, y) => x == 0 && y == 0 ? ErrorCode.Div0 : Math.Atan2(y, x)));
        Add("SINH", "SINH", 1, 1, "n", M, Fn(Math.Sinh));
        Add("COSH", "COSH", 1, 1, "n", M, Fn(Math.Cosh));
        Add("TANH", "TANH", 1, 1, "n", M, Fn(Math.Tanh));
        Add("ASINH", "ASINH", 1, 1, "n", M, Fn(Math.Asinh));
        Add("ACOSH", "ACOSH", 1, 1, "n", M, Fn(Math.Acosh));
        Add("ATANH", "ATANH", 1, 1, "n", M, Fn(Math.Atanh));
        Add("COT", "COT", 1, 1, "n", M, Inverse(OldTrig.Tan));
        Add("SEC", "SEC", 1, 1, "n", M, Inverse(OldTrig.Cos));
        Add("CSC", "CSC", 1, 1, "n", M, Inverse(OldTrig.Sin));
        Add("COTH", "COTH", 1, 1, "n", M, Inverse(Math.Tanh));
        Add("SECH", "SECH", 1, 1, "n", M, Inverse(Math.Cosh));
        Add("CSCH", "CSCH", 1, 1, "n", M, Inverse(Math.Sinh));
        Add("ACOT", "ARCCOT", 1, 1, "n", M, Fn(x => Math.PI / 2 - Math.Atan(x)));
        Add("ACOTH", "ACOTH", 1, 1, "n", M, Fn(x => Math.Atanh(1 / x)));
        Add("DEGREES", "FOK", 1, 1, "n", M, Fn(x => x * 180 / Math.PI));
        Add("RADIANS", "RADIÁN", 1, 1, "n", M, Fn(x => x * Math.PI / 180));

        Add("FACT", "FAKT", 1, 1, "n", M, Fn(x => x < 0 ? double.NaN : Factorial(Math.Truncate(x))));
        Add("FACTDOUBLE", "FAKTDUPLA", 1, 1, "n", M, Fn(x =>
        {
            x = Math.Truncate(x);
            if (x < -1 || x > 300)
            {
                return double.NaN;
            }
            var p = 1.0;
            for (; x > 1; x -= 2)
            {
                p *= x;
            }
            return p;
        }));
        Add("COMBIN", "KOMBINÁCIÓK", 2, 2, "nn", M, Fn((n, k) => Combinations(Math.Truncate(n), Math.Truncate(k))));
        Add("COMBINA", "KOMBINÁCIÓK.ISM", 2, 2, "nn", M, Fn((n, k) => (n, k) is (0, 0) ? 1.0 : Combinations(Math.Truncate(n) + Math.Truncate(k) - 1, Math.Truncate(k))));
        Add("MULTINOMIAL", "SZORHÁNYFAKT", 1, Many, "r", M, StrictStat(l => l.Exists(x => x < 0) ? ErrorCode.Num : Math.Round(Factorial(l.Sum(Math.Truncate)) / l.Aggregate(1.0, (p, x) => p * Factorial(Math.Truncate(x))))));
        Add("GCD", "LKO", 1, Many, "r", M, StrictStat(l => l.Exists(x => x < 0 || x > 9e15) ? ErrorCode.Num : l.Aggregate(0.0, (g, x) => Gcd(g, Math.Truncate(x)))));
        Add("LCM", "LKT", 1, Many, "r", M, (e, a) =>
        {
            var l = new List<double>();
            if (OnlyNumbers(e, a, l) is { } error)
            {
                return error;
            }
            if (l.Exists(x => x < 0 || x > 9e15))
            {
                return ErrorCode.Num;
            }
            // An empty cell among several counts as 0, and then so does all of it.
            if (l.Exists(x => x < 1) || a.Any(x => x.Ref is { IsSingle: false } r ? e.Cells(r).Count(v => !v.IsEmpty) < r.Areas.Sum(i => i.Area.Count) : x.Ref is null && e.Values(x).Any(v => v.IsEmpty)))
            {
                return 0.0;
            }
            return l.Aggregate(1.0, (m, x) => m / Gcd(m, Math.Truncate(x)) * Math.Truncate(x)) is var m && m < 1L << 53 ? m : ErrorCode.Num;
        });
        Add("SERIESSUM", "SORÖSSZEG", 4, 4, "nnnr", M, (e, a) =>
        {
            var c = new List<double>();
            return OnlyNumbers(e, [a[3]], c) is { } error ? error : c.Select((k, i) => k * Math.Pow(N(a, 0), N(a, 1) + i * N(a, 2))).Sum();
        });

        Add("RAND", "VÉL", 0, 0, "", M, (_, _) => Random.Shared.NextDouble(), isVolatile: true);
        Add("RANDBETWEEN", "VÉLETLEN.KÖZÖTT", 2, 2, "nn", M, Fn((a, b) => Math.Ceiling(a) > Math.Floor(b) ? ErrorCode.Num : Math.Ceiling(a) + Math.Floor(Random.Shared.NextDouble() * (Math.Floor(b) - Math.Ceiling(a) + 1))), isVolatile: true);
        Add("RANDARRAY", "VÉLETLENTÖMB", 0, 5, "nnnnb", M, (_, a) =>
        {
            int rows = I(a, 0, 1), cols = I(a, 1, 1);
            double low = N(a, 2), high = N(a, 3, 1);
            if (rows < 1 || cols < 1 || low > high)
            {
                return ErrorCode.Value;
            }
            var r = new ArrayVal(rows, cols);
            for (var i = 0; i < r.Data.Length; i++)
            {
                r.Data[i] = B(a, 4, false) ? Math.Ceiling(low) + Math.Floor(Random.Shared.NextDouble() * (Math.Floor(high) - Math.Ceiling(low) + 1)) : low + Random.Shared.NextDouble() * (high - low);
            }
            return r;
        }, isVolatile: true, array: true);

        Add("MMULT", "MSZORZAT", 2, 2, "aa", M, (e, a) =>
        {
            if (Matrix(e, a[0]) is not { } x || Matrix(e, a[1]) is not { } y || x.GetLength(1) != y.GetLength(0))
            {
                return ErrorCode.Value;
            }
            var m = new double[x.GetLength(0), y.GetLength(1)];
            for (var i = 0; i < m.GetLength(0); i++)
            {
                for (var j = 0; j < m.GetLength(1); j++)
                {
                    WorkGuard.Tick(x.GetLength(1));
                    for (var k = 0; k < x.GetLength(1); k++)
                    {
                        m[i, j] += x[i, k] * y[k, j];
                    }
                }
            }
            return Matrix(m);
        }, array: true);
        Add("MDETERM", "MDETERM", 1, 1, "a", M, (e, a) => Matrix(e, a[0]) is { } x && x.GetLength(0) == x.GetLength(1) ? Clean(Invert(x, out var det) is null ? 0 : det) : ErrorCode.Value);
        Add("MINVERSE", "INVERZ.MÁTRIX", 1, 1, "a", M, (e, a) => Matrix(e, a[0]) is { } x && x.GetLength(0) == x.GetLength(1) ? Invert(x, out _) is { } inv ? Matrix(inv) : ErrorCode.Num : ErrorCode.Value, array: true);
        Add("MUNIT", "MMÁTRIX", 1, 1, "n", M, (_, a) =>
        {
            if (I(a, 0) < 1)
            {
                return ErrorCode.Value;
            }
            var r = new ArrayVal(I(a, 0), I(a, 0));
            for (var i = 0; i < r.Data.Length; i++)
            {
                r.Data[i] = i % (r.Cols + 1) == 0 ? 1.0 : 0.0;
            }
            return r;
        }, array: true);

        Add("ROMAN", "RÓMAI", 1, 2, "nv", M, (e, a) =>
        {
            // TRUE is the ordinary way, FALSE the shortest; from 0 to 4 it becomes shorter and shorter.
            var how = !Has(a, 1) ? 0.0 : a[1].Single.IsBool ? a[1].Single.Bool ? 0 : 4 : e.ToNumber(a[1].Single);
            return !how.IsNumber || I(a, 0) is < 0 or > 3999 || Math.Truncate(how.Number) is < 0 or > 4 ? ErrorCode.Value : Roman(I(a, 0), (int)how.Number);
        });
        Add("ARABIC", "ARAB", 1, 1, "s", M, (_, a) => Arabic(S(a, 0)));
        Add("BASE", "ALAP", 2, 3, "nnn", M, (_, a) => N(a, 0) < 0 || N(a, 0) >= 1L << 53 || I(a, 1) is < 2 or > 36 || I(a, 2) is < 0 or > 255 ? ErrorCode.Num : ToBase((long)N(a, 0), I(a, 1)).PadLeft(I(a, 2), '0'));
        Add("DECIMAL", "TIZEDES", 2, 2, "sn", M, (_, a) => I(a, 1) is < 2 or > 36 ? ErrorCode.Num : FromBase(S(a, 0).Trim(), I(a, 1)) is { } v ? v : ErrorCode.Num);

        // ---- Engineering ----
        Add("DELTA", "DELTA", 1, 2, "nn", G, (_, a) => N(a, 0) == N(a, 1) ? 1.0 : 0.0);
        Add("GESTEP", "KÜSZÖBNÉL.NAGYOBB", 1, 2, "nn", G, (_, a) => N(a, 0) >= N(a, 1) ? 1.0 : 0.0);
        Add("ERF", "HIBAF", 1, 2, "nn", G, (_, a) => Has(a, 1) ? Distributions.Erf(N(a, 1)) - Distributions.Erf(N(a, 0)) : Distributions.Erf(N(a, 0)));
        Add("ERF.PRECISE", "HIBAF.PONTOS", 1, 1, "n", G, Fn(Distributions.Erf));
        Add("ERFC", "HIBAF.KOMPLEMENTER", 1, 1, "n", G, Fn(Distributions.Erfc));
        Add("ERFC.PRECISE", "HIBAFKOMPLEMENTER.PONTOS", 1, 1, "n", G, Fn(Distributions.Erfc));
        Bits("BITAND", "BIT.ÉS", (x, y) => x & y);
        Bits("BITOR", "BIT.VAGY", (x, y) => x | y);
        Bits("BITXOR", "BIT.XVAGY", (x, y) => x ^ y);
        Add("BITLSHIFT", "BIT.BAL.ELTOL", 2, 2, "nn", G, Fn((x, n) => ShiftBits(x, n)));
        Add("BITRSHIFT", "BIT.JOBB.ELTOL", 2, 2, "nn", G, Fn((x, n) => ShiftBits(x, -n)));
        (string Code, string Hu, int Base)[] systems = [("BIN", "BIN", 2), ("OCT", "OKT", 8), ("DEC", "DEC", 10), ("HEX", "HEX", 16)];
        foreach (var from in systems)
        {
            foreach (var to in systems)
            {
                if (from.Base != to.Base)
                {
                    Add($"{from.Code}2{to.Code}", $"{from.Hu}.{to.Hu}", 1, to.Base == 10 ? 1 : 2, from.Base == 10 ? "nn" : "sn", G, (_, a) => ChangeBase(a, from.Base, to.Base));
                }
            }
        }
        Add("CONVERT", "KONVERTÁLÁS", 3, 3, "nss", G, (_, a) => Units.Convert(N(a, 0), S(a, 1), S(a, 2)) is { } v ? v : ErrorCode.NA);

        static void Bits(string name, string hungarian, Func<long, long, long> f) => Add(name, hungarian, 2, 2, "nn", G, Fn((x, y) =>
            x < 0 || y < 0 || x >= 1L << 48 || y >= 1L << 48 || x != Math.Truncate(x) || y != Math.Truncate(y) ? ErrorCode.Num : (double)f((long)x, (long)y)));
        static CellValue ShiftBits(double x, double by)
        {
            if (x < 0 || x >= 1L << 48 || x != Math.Truncate(x) || Math.Abs(by) > 53)
            {
                return ErrorCode.Num;
            }
            var r = Math.Floor(x * Math.Pow(2, Math.Truncate(by)));
            return r >= 1L << 48 ? ErrorCode.Num : r;
        }
        static FunctionBody Inverse(Func<double, double> f) => (_, a) => f(N(a, 0)) is var x && x == 0 ? ErrorCode.Div0 : 1 / x;
    }

    // ---- Rounding ----

    /// <summary>Takes away the noise in the last binary digits: 2.675*100 is meant to be 267.5.</summary>
    private static double Clean(double x)
    {
        if (x == 0 || !double.IsFinite(x) || Math.Abs(x) >= 1e15 || x == Math.Truncate(x))
        {
            return x;
        }
        return Math.Abs(x) < 7.9e27 && Math.Abs(x) > 1e-10 ? (double)(decimal)x : x;
    }

    private static double Round(double x, double digits, MidpointRounding how)
    {
        var d = (int)Math.Clamp(Math.Truncate(digits), -400, 400);
        if (Math.Abs(x) < 7.9e27 && d is >= 0 and <= 28 && Math.Abs(x) > 1e-20)
        {
            // Decimal numbers round the way people see them.
            return (double)Math.Round((decimal)x, d, how);
        }
        if (d > 28)
        {
            return x;
        }
        var p = Math.Pow(10, -d);
        return double.IsInfinity(p) ? 0 : Math.Round(Clean(x / p), how) * p;
    }

    private static double RoundUp(double x, double digits)
    {
        var down = Round(x, digits, MidpointRounding.ToZero);
        return down == x || Clean(Math.Abs(x) - Math.Abs(down)) <= Math.Abs(x) * 1e-15 ? down : Round(down + Math.Sign(x) * Math.Pow(10, -Math.Truncate(digits)), digits, MidpointRounding.AwayFromZero);
    }

    private static CellValue Modulo(double x, double y)
    {
        var r = Math.Abs(x) < 7.9e27 && Math.Abs(y) < 7.9e27 && Math.Abs(y) > 1e-20 ? (double)((decimal)x - (decimal)y * Math.Floor((decimal)x / (decimal)y)) : x - y * Math.Floor(x / y);
        return r;
    }

    // ---- Whole numbers ----

    private static double Factorial(double n)
    {
        if (n is < 0 or > 170)
        {
            return double.NaN;
        }
        var p = 1.0;
        for (var i = 2; i <= n; i++)
        {
            p *= i;
        }
        return p;
    }

    private static CellValue Combinations(double n, double k)
    {
        if (n < 0 || k < 0 || k > n)
        {
            return ErrorCode.Num;
        }
        k = Math.Min(k, n - k);
        if (k > 1e6)
        {
            return ErrorCode.Num;
        }
        var p = 1.0;
        for (var i = 1; i <= k; i++)
        {
            p = p * (n - k + i) / i;
        }
        return p < 1e15 ? Math.Round(p) : p;
    }

    private static double Gcd(double a, double b)
    {
        while (b != 0)
        {
            (a, b) = (b, a % b);
        }
        return a;
    }

    /// <param name="n">Up to 3999.</param>
    /// <param name="shorter">How many steps further down the letter put in front may stand: 499 is CDXCIX, LDVLIV, XDIX, VDIV, ID.</param>
    private static string Roman(int n, int shorter)
    {
        const string Letters = "MDCLXVI";
        ReadOnlySpan<int> worth = [1000, 500, 100, 50, 10, 5, 1];
        var sb = new StringBuilder();
        for (var i = 0; i < worth.Length; i += 2)
        {
            var digit = n / worth[i];
            if (digit % 5 != 4)
            {
                sb.Append(digit > 4 ? Letters[i - 1].ToString() : "").Append(Letters[i], digit % 5);
                n %= worth[i];
                continue;
            }
            var (large, small) = (digit == 4 ? i - 1 : i - 2, i);
            for (var step = 0; step < shorter && small < worth.Length - 1 && worth[large] - worth[small + 1] <= n; step++)
            {
                small++;
            }
            sb.Append(Letters[small]).Append(Letters[large]);
            n += worth[small] - worth[large];
        }
        return sb.ToString();
    }

    private static CellValue Arabic(string s)
    {
        s = s.Trim().ToUpperInvariant();
        var negative = s.StartsWith('-');
        s = s.TrimStart('-');
        double sum = 0;
        for (var i = 0; i < s.Length; i++)
        {
            int V(int k) => k < s.Length ? s[k] switch { 'I' => 1, 'V' => 5, 'X' => 10, 'L' => 50, 'C' => 100, 'D' => 500, 'M' => 1000, _ => -1 } : 0;
            if (V(i) < 0)
            {
                return ErrorCode.Value;
            }
            sum += V(i) < V(i + 1) ? -V(i) : V(i);
        }
        return negative ? -sum : sum;
    }

    private const string Digits36 = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";

    private static string ToBase(long n, int b)
    {
        if (n == 0)
        {
            return "0";
        }
        var sb = new StringBuilder();
        for (; n > 0; n /= b)
        {
            sb.Insert(0, Digits36[(int)(n % b)]);
        }
        return sb.ToString();
    }

    private static double? FromBase(string s, int b)
    {
        double n = 0;
        foreach (var c in s.ToUpperInvariant())
        {
            var d = Digits36.IndexOf(c, StringComparison.Ordinal);
            if (d < 0 || d >= b)
            {
                return null;
            }
            n = n * b + d;
        }
        return n;
    }

    /// <summary>BIN2HEX and the like: ten digits at most, the first bit is the sign.</summary>
    private static CellValue ChangeBase(Val[] a, int from, int to)
    {
        static double Half(int b) => Math.Pow(b, 10) / 2;
        double n;
        if (from == 10)
        {
            n = Math.Truncate(N(a, 0));
        }
        else
        {
            var s = S(a, 0).Trim();
            if (s.Length > 10 || FromBase(s, from) is not { } v)
            {
                return ErrorCode.Num;
            }
            n = v >= Half(from) ? v - 2 * Half(from) : v;
        }
        if (to == 10)
        {
            return n;
        }
        if (n < -Half(to) || n >= Half(to))
        {
            return ErrorCode.Num;
        }
        if (n < 0)
        {
            return ToBase((long)(n + 2 * Half(to)), to);
        }
        var text = ToBase((long)n, to);
        var places = I(a, 1);
        return Has(a, 1) && (places < text.Length || places > 10) ? ErrorCode.Num : text.PadLeft(places, '0');
    }

    /// <summary>Gauss-Jordan elimination; null when there is no inverse.</summary>
    private static double[,]? Invert(double[,] m, out double determinant)
    {
        var n = m.GetLength(0);
        var a = (double[,])m.Clone();
        var inv = new double[n, n];
        for (var i = 0; i < n; i++)
        {
            inv[i, i] = 1;
        }
        determinant = 1;
        for (var c = 0; c < n; c++)
        {
            var p = c;
            for (var r = c + 1; r < n; r++)
            {
                p = Math.Abs(a[r, c]) > Math.Abs(a[p, c]) ? r : p;
            }
            if (Math.Abs(a[p, c]) < 1e-14)
            {
                determinant = 0;
                return null;
            }
            if (p != c)
            {
                determinant = -determinant;
                for (var k = 0; k < n; k++)
                {
                    (a[p, k], a[c, k]) = (a[c, k], a[p, k]);
                    (inv[p, k], inv[c, k]) = (inv[c, k], inv[p, k]);
                }
            }
            var d = a[c, c];
            determinant *= d;
            for (var k = 0; k < n; k++)
            {
                a[c, k] /= d;
                inv[c, k] /= d;
            }
            for (var r = 0; r < n; r++)
            {
                var f = a[r, c];
                if (r == c || f == 0)
                {
                    continue;
                }
                WorkGuard.Tick(n * 2);
                for (var k = 0; k < n; k++)
                {
                    a[r, k] -= f * a[c, k];
                    inv[r, k] -= f * inv[c, k];
                }
            }
        }
        return inv;
    }

    // ---- Conditions and subtotals ----

    private static CellValue SumIfs(Eval e, Val sum, Val[] conditions, int from)
    {
        var list = new List<double>();
        CellValue? error = null;
        var bad = Filtered(e, sum, conditions, from, v =>
        {
            if (v.IsNumber)
            {
                list.Add(v.Number);
            }
            else if (v.IsError)
            {
                error ??= v;
            }
        });
        return bad ?? error ?? Sum(list);
    }

    /// <summary>A criterion may be an array (or a range in an array formula): then there is a result for each item.</summary>
    /// <summary>An error where a range should be: a deleted one, for example. Excel passes it on. (As what is looked for, an error is an error like any other value.)</summary>
    private static CellValue? Broken(Val range) => range is { Ref: null, IsSingle: true, Single.IsError: true } ? range.Single : (CellValue?)null;

    private static Val PerCriterion(Eval e, Val[] a, int at, Func<Val, CellValue> f)
    {
        if (a.Where((_, i) => i != at).Select(Broken).FirstOrDefault(b => b is not null) is { } broken)
        {
            return broken;
        }
        if (a[at].Array is { } many)
        {
            return new ArrayVal(many.Rows, many.Cols, [.. many.Data.Select(v => f(v))]);
        }
        if (a[at].Ref is { IsSingle: false })
        {
            var range = e.ToArray(a[at]);
            return e.WantsArray ? new ArrayVal(range.Rows, range.Cols, [.. range.Data.Select(v => f(v))]) : f(e.One(a[at]));
        }
        return f(a[at]);
    }

    private static Val PerCriteria(Eval e, Val[] a, int first, Func<Val[], CellValue> f)
    {
        if (a.Where((_, i) => i < first || (i - first) % 2 == 0).Select(Broken).FirstOrDefault(b => b is not null) is { } broken)
        {
            return broken;
        }
        int rows = 1, cols = 1;
        var arrays = new ArrayVal?[a.Length];
        for (var i = first + 1; i < a.Length; i += 2)
        {
            if (a[i].Array is not null || a[i].Ref is { IsSingle: false } && e.WantsArray)
            {
                arrays[i] = e.ToArray(a[i]);
                rows = Math.Max(rows, arrays[i]!.Rows);
                cols = Math.Max(cols, arrays[i]!.Cols);
            }
        }
        if (rows == 1 && cols == 1)
        {
            return f(a);
        }
        var result = new ArrayVal(rows, cols);
        for (var r = 0; r < rows; r++)
        {
            for (var c = 0; c < cols; c++)
            {
                result[r, c] = f([.. a.Select((v, i) => arrays[i] is { } x ? x.Spread(r, c) : v)]);
            }
        }
        return result;
    }

    private static CellValue Subtotal(Eval e, int f, Val[] args, bool skipHidden, bool skipErrors, bool skipNested, double k = 0)
    {
        if (f is < 1 or > 19)
        {
            return ErrorCode.Value;
        }
        var numbers = new List<double>();
        double filled = 0;
        foreach (var a in args)
        {
            if (a.Ref is not { } reference)
            {
                if (f < 14)
                {
                    // Cells that are not there any more: #REF!
                    return a.IsSingle && a.Single.IsError ? a.Single : ErrorCode.Value;
                }
                foreach (var v in e.Values(a))
                {
                    if (v.IsError && !skipErrors)
                    {
                        return v;
                    }
                    if (v.IsNumber)
                    {
                        numbers.Add(v.Number);
                    }
                }
                continue;
            }
            if (e.IsElsewhere(reference) && !reference.Areas.All(x => e.IsEven(x.Sheet, x.Area)))
            {
                // Some of its rows are hidden, or some cells are such sums themselves; or nobody knows.
                return e.Keep();
            }
            foreach (var (sheet, area) in reference.Areas)
            {
                foreach (var (row, col, v) in e.Book.Calculator.ValuesIn(sheet, area))
                {
                    if (sheet.Cells.Props(row).Hidden && (skipHidden || sheet.IsFilteredRow(row)))
                    {
                        continue;
                    }
                    if (skipNested && sheet.Cells.Get(row, col)?.Formula?.Tree is CallNode { Name: "SUBTOTAL" or "AGGREGATE" })
                    {
                        continue;
                    }
                    if (v.IsError)
                    {
                        if (!skipErrors && f != 2 && f != 3)
                        {
                            return v;
                        }
                        filled += skipErrors ? 0 : 1;
                        continue;
                    }
                    filled++;
                    if (v.IsNumber)
                    {
                        numbers.Add(v.Number);
                    }
                }
            }
        }
        var mean = numbers.Count > 0 ? Sum(numbers) / numbers.Count : 0;
        switch (f)
        {
            case 1: return numbers.Count == 0 ? ErrorCode.Div0 : mean;
            case 2: return numbers.Count;
            case 3: return filled;
            case 4: return numbers.Count == 0 ? 0 : numbers.Max();
            case 5: return numbers.Count == 0 ? 0 : numbers.Min();
            case 6: return numbers.Count == 0 ? 0 : numbers.Aggregate(1.0, (p, x) => p * x);
            case 7: return numbers.Count < 2 ? ErrorCode.Div0 : Math.Sqrt(SumSquares(numbers, mean) / (numbers.Count - 1));
            case 8: return numbers.Count < 1 ? ErrorCode.Div0 : Math.Sqrt(SumSquares(numbers, mean) / numbers.Count);
            case 9: return Sum(numbers);
            case 10: return numbers.Count < 2 ? ErrorCode.Div0 : SumSquares(numbers, mean) / (numbers.Count - 1);
            case 11: return numbers.Count < 1 ? ErrorCode.Div0 : SumSquares(numbers, mean) / numbers.Count;
        }
        if (numbers.Count == 0)
        {
            return ErrorCode.Num;
        }
        return f switch
        {
            12 => Percentile(numbers, 0.5, true),
            13 => Mode(numbers),
            14 => Nth(numbers, k, true),
            15 => Nth(numbers, k, false),
            16 => Percentile(numbers, k, true),
            17 => Percentile(numbers, Math.Truncate(k) / 4, true),
            18 => Percentile(numbers, k, false),
            _ => Percentile(numbers, Math.Truncate(k) / 4, false),
        };
    }
}

/// <summary>The units of CONVERT.</summary>
internal static class Units
{
    private static readonly Dictionary<string, (string Kind, double Factor)> All = new(StringComparer.Ordinal)
    {
        ["g"] = ("mass", 1), ["sg"] = ("mass", 14593.9029372064), ["lbm"] = ("mass", 453.59237), ["u"] = ("mass", 1.66053100460465e-24), ["ozm"] = ("mass", 28.349523125), ["grain"] = ("mass", 0.06479891),
        ["cwt"] = ("mass", 45359.237), ["shweight"] = ("mass", 45359.237), ["uk_cwt"] = ("mass", 50802.34544), ["lcwt"] = ("mass", 50802.34544), ["stone"] = ("mass", 6350.29318), ["ton"] = ("mass", 907184.74), ["uk_ton"] = ("mass", 1016046.9088), ["LTON"] = ("mass", 1016046.9088),
        ["m"] = ("length", 1), ["mi"] = ("length", 1609.344), ["Nmi"] = ("length", 1852), ["in"] = ("length", 0.0254), ["ft"] = ("length", 0.3048), ["yd"] = ("length", 0.9144), ["ang"] = ("length", 1e-10),
        ["ell"] = ("length", 1.143), ["ly"] = ("length", 9460730472580800), ["parsec"] = ("length", 3.08567758128155e16), ["pc"] = ("length", 3.08567758128155e16), ["Pica"] = ("length", 0.0254 / 72), ["Picapt"] = ("length", 0.0254 / 72), ["pica"] = ("length", 0.0254 / 6), ["survey_mi"] = ("length", 1609.34721869444),
        ["yr"] = ("time", 31557600), ["day"] = ("time", 86400), ["d"] = ("time", 86400), ["hr"] = ("time", 3600), ["mn"] = ("time", 60), ["min"] = ("time", 60), ["sec"] = ("time", 1), ["s"] = ("time", 1),
        ["Pa"] = ("pressure", 1), ["p"] = ("pressure", 1), ["atm"] = ("pressure", 101325), ["at"] = ("pressure", 101325), ["mmHg"] = ("pressure", 133.322), ["psi"] = ("pressure", 6894.75729316836), ["Torr"] = ("pressure", 133.322368421053), ["bar"] = ("pressure", 100000),
        ["N"] = ("force", 1), ["dyn"] = ("force", 1e-5), ["dy"] = ("force", 1e-5), ["lbf"] = ("force", 4.4482216152605), ["pond"] = ("force", 0.00980665),
        ["J"] = ("energy", 1), ["e"] = ("energy", 1e-7), ["c"] = ("energy", 4.184), ["cal"] = ("energy", 4.1868), ["eV"] = ("energy", 1.602176487e-19), ["ev"] = ("energy", 1.602176487e-19), ["HPh"] = ("energy", 2684519.53769617), ["hh"] = ("energy", 2684519.53769617), ["Wh"] = ("energy", 3600), ["wh"] = ("energy", 3600), ["flb"] = ("energy", 1.3558179483314), ["BTU"] = ("energy", 1055.05585262), ["btu"] = ("energy", 1055.05585262),
        ["HP"] = ("power", 745.69987158227), ["h"] = ("power", 745.69987158227), ["PS"] = ("power", 735.49875), ["W"] = ("power", 1), ["w"] = ("power", 1),
        ["T"] = ("magnetism", 1), ["ga"] = ("magnetism", 1e-4),
        ["C"] = ("temperature", 1), ["cel"] = ("temperature", 1), ["F"] = ("temperature", 1), ["fah"] = ("temperature", 1), ["K"] = ("temperature", 1), ["kel"] = ("temperature", 1), ["Rank"] = ("temperature", 1), ["Reau"] = ("temperature", 1),
        ["l"] = ("volume", 0.001), ["L"] = ("volume", 0.001), ["lt"] = ("volume", 0.001), ["m3"] = ("volume", 1), ["m^3"] = ("volume", 1), ["tsp"] = ("volume", 4.92892159375e-6), ["tspm"] = ("volume", 5e-6), ["tbs"] = ("volume", 1.478676478125e-5), ["oz"] = ("volume", 2.95735295625e-5), ["cup"] = ("volume", 2.365882365e-4),
        ["pt"] = ("volume", 4.73176473e-4), ["us_pt"] = ("volume", 4.73176473e-4), ["uk_pt"] = ("volume", 5.6826125e-4), ["qt"] = ("volume", 9.46352946e-4), ["uk_qt"] = ("volume", 1.1365225e-3), ["gal"] = ("volume", 3.785411784e-3), ["uk_gal"] = ("volume", 4.54609e-3), ["barrel"] = ("volume", 0.158987294928), ["bushel"] = ("volume", 0.03523907016688),
        ["ft3"] = ("volume", 0.028316846592), ["ft^3"] = ("volume", 0.028316846592), ["in3"] = ("volume", 1.6387064e-5), ["in^3"] = ("volume", 1.6387064e-5), ["yd3"] = ("volume", 0.764554857984), ["yd^3"] = ("volume", 0.764554857984),
        ["m2"] = ("area", 1), ["m^2"] = ("area", 1), ["ha"] = ("area", 10000), ["ar"] = ("area", 100), ["Morgen"] = ("area", 2500), ["uk_acre"] = ("area", 4046.8564224), ["us_acre"] = ("area", 4046.87260987425), ["ft2"] = ("area", 0.09290304), ["ft^2"] = ("area", 0.09290304), ["in2"] = ("area", 0.00064516), ["in^2"] = ("area", 0.00064516), ["yd2"] = ("area", 0.83612736), ["yd^2"] = ("area", 0.83612736), ["mi2"] = ("area", 2589988.110336), ["mi^2"] = ("area", 2589988.110336),
        ["bit"] = ("data", 1), ["byte"] = ("data", 8),
        ["m/s"] = ("speed", 1), ["m/sec"] = ("speed", 1), ["m/h"] = ("speed", 1.0 / 3600), ["m/hr"] = ("speed", 1.0 / 3600), ["mph"] = ("speed", 0.44704), ["kn"] = ("speed", 0.514444444444444), ["admkn"] = ("speed", 0.514773333333333),
    };

    private static readonly Dictionary<string, double> Prefixes = new(StringComparer.Ordinal)
    {
        ["Y"] = 1e24, ["Z"] = 1e21, ["E"] = 1e18, ["P"] = 1e15, ["T"] = 1e12, ["G"] = 1e9, ["M"] = 1e6, ["k"] = 1e3, ["h"] = 1e2, ["da"] = 10, ["e"] = 10, ["d"] = 0.1, ["c"] = 0.01, ["m"] = 1e-3, ["u"] = 1e-6, ["n"] = 1e-9, ["p"] = 1e-12, ["f"] = 1e-15, ["a"] = 1e-18, ["z"] = 1e-21, ["y"] = 1e-24,
        ["ki"] = 1024, ["Mi"] = 1048576, ["Gi"] = 1073741824, ["Ti"] = 1099511627776,
    };

    // Units that take the prefixes (kilo, milli…).
    private static readonly HashSet<string> Metric = new(StringComparer.Ordinal)
        { "g", "u", "m", "ang", "ly", "parsec", "pc", "sec", "s", "Pa", "p", "atm", "at", "mmHg", "bar", "N", "dyn", "dy", "pond", "J", "e", "c", "cal", "eV", "ev", "Wh", "wh", "W", "w", "T", "ga", "K", "kel", "l", "L", "lt", "m2", "m^2", "m3", "m^3", "ar", "bit", "byte", "m/s", "m/sec", "m/h", "m/hr" };

    private static (string Kind, double Factor, string Unit)? Find(string unit)
    {
        if (All.TryGetValue(unit, out var u))
        {
            return (u.Kind, u.Factor, unit);
        }
        foreach (var n in (ReadOnlySpan<int>)[2, 1])
        {
            if (unit.Length > n && Prefixes.TryGetValue(unit[..n], out var p) && Metric.Contains(unit[n..]))
            {
                var rest = unit[n..];
                var power = rest.EndsWith('2') ? 2 : rest.EndsWith('3') ? 3 : 1;
                return (All[rest].Kind, All[rest].Factor * Math.Pow(p, power), rest);
            }
        }
        return null;
    }

    public static double? Convert(double x, string from, string to)
    {
        if (Find(from) is not { } a || Find(to) is not { } b || a.Kind != b.Kind)
        {
            return null;
        }
        if (a.Kind != "temperature")
        {
            return double.Parse((x * a.Factor / b.Factor).ToString("G15", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        }
        var kelvin = a.Unit switch { "C" or "cel" => x + 273.15, "F" or "fah" => (x + 459.67) * 5 / 9, "Rank" => x * 5 / 9, "Reau" => x * 1.25 + 273.15, _ => x * a.Factor };
        var result = b.Unit switch { "C" or "cel" => kelvin - 273.15, "F" or "fah" => kelvin * 9 / 5 - 459.67, "Rank" => kelvin * 9 / 5, "Reau" => (kelvin - 273.15) * 0.8, _ => kelvin / b.Factor };
        return Math.Round(result, 10);
    }
}
