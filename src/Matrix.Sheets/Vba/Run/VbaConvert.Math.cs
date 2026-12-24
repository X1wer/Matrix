// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;

namespace Matrix.Sheets.Vba.Run;

internal enum VbaOperator : byte { Add, Sub, Mul, Div, IntDiv, Mod, Pow, Concat, Eq, Ne, Lt, Le, Gt, Ge, Like, Is, And, Or, Xor, Eqv, Imp }

/// <summary>Sums and comparisons. What kind of number comes out depends on what went in, and that decides when there is an overflow.</summary>
internal sealed partial class VbaConvert
{
    // In the order in which one takes the other along.
    private enum Rank : byte { Byte, Integer, Long, LongLong, Single, Double, Currency, Decimal }

    private static Rank RankOf(object? value) => value switch
    {
        byte => Rank.Byte,
        null or bool or short => Rank.Integer,
        int => Rank.Long,
        long => Rank.LongLong,
        float => Rank.Single,
        double or VbaDate or string => Rank.Double,
        VbaCurrency => Rank.Currency,
        decimal => Rank.Decimal,
        _ => throw NoNumber(value),
    };

    private static object Boxed(double d) => double.IsFinite(d) ? d : throw new VbaError(6);

    /// <summary>A sum, a product and so on.</summary>
    /// <param name="op">Which.</param>
    /// <param name="a">The first one.</param>
    /// <param name="b">The second one.</param>
    /// <param name="strict">Both have a type of their own: the result does not go over into a larger one.</param>
    public object? Calculate(VbaOperator op, object? a, object? b, bool strict)
    {
        if (op == VbaOperator.Concat)
        {
            return a is VbaNull && b is VbaNull ? VbaNull.Value : Join(a is VbaNull ? "" : ToText(a), b is VbaNull ? "" : ToText(b));
        }
        // The two most usual ones, without any detours.
        if (a is double x && b is double y && op <= VbaOperator.Div)
        {
            return op switch
            {
                VbaOperator.Add => Boxed(x + y),
                VbaOperator.Sub => Boxed(x - y),
                VbaOperator.Mul => Boxed(x * y),
                _ => y == 0 ? throw new VbaError(x == 0 ? 6 : 11) : Boxed(x / y),
            };
        }
        if (a is VbaNull || b is VbaNull)
        {
            return VbaNull.Value;
        }
        switch (op)
        {
            case VbaOperator.Add when a is string s && b is string t:
                return Join(s, t);
            case VbaOperator.Add when a is string && b is null || a is null && b is string:
                return ToText(a) + ToText(b);
            case VbaOperator.Pow:
                var (n, power) = (ToDouble(a), ToDouble(b));
                if (n == 0 && power < 0 || n < 0 && power != Math.Floor(power))
                {
                    throw new VbaError(5);
                }
                return Boxed(Math.Pow(n, power));
            case VbaOperator.IntDiv or VbaOperator.Mod:
                return Whole(op, a, b);
            case VbaOperator.Div:
                return Divide(a, b);
        }
        Rank left = RankOf(a), right = RankOf(b);
        var rank = left > right ? left : right;
        if (rank == Rank.Single && (left is Rank.Long or Rank.LongLong || right is Rank.Long or Rank.LongLong))
        {
            rank = Rank.Double;
        }
        if (rank == Rank.Currency && op == VbaOperator.Mul && (left is Rank.Double or Rank.Single || right is Rank.Double or Rank.Single))
        {
            rank = Rank.Double;
        }
        var days = op != VbaOperator.Mul && (a is VbaDate) != (b is VbaDate) || op == VbaOperator.Add && a is VbaDate && b is VbaDate;
        switch (rank)
        {
            case Rank.Decimal or Rank.Currency when !days:
                try
                {
                    var (m, k) = (ToDecimal(a), ToDecimal(b));
                    var made = op == VbaOperator.Add ? m + k : op == VbaOperator.Sub ? m - k : m * k;
                    return rank == Rank.Decimal ? made : new VbaCurrency(Money(made));
                }
                catch (OverflowException)
                {
                    throw new VbaError(6);
                }
            case Rank.Single or Rank.Double or Rank.Currency or Rank.Decimal:
                var (p, q) = (ToDouble(a), ToDouble(b));
                var d = op == VbaOperator.Add ? p + q : op == VbaOperator.Sub ? p - q : p * q;
                if (days)
                {
                    return ToDate(d);
                }
                return rank == Rank.Single ? float.IsFinite((float)d) ? (object)(float)d : throw new VbaError(6) : Boxed(d);
            default:
                var (i, j) = (ToWhole(a, long.MinValue, long.MaxValue), ToWhole(b, long.MinValue, long.MaxValue));
                try
                {
                    return Fit(checked(op == VbaOperator.Add ? i + j : op == VbaOperator.Sub ? i - j : i * j), rank, strict);
                }
                catch (OverflowException)
                {
                    return rank == Rank.LongLong ? throw new VbaError(6) : throw new VbaError(6);
                }
        }
    }

    /// <summary>A whole number as one of its kind; one with no type of its own goes over into the next larger one.</summary>
    private static object Fit(long n, Rank rank, bool strict)
    {
        switch (rank)
        {
            case Rank.Byte when n is >= 0 and <= 255:
                return (byte)n;
            case Rank.Byte or Rank.Integer when n is >= short.MinValue and <= short.MaxValue && !(strict && rank == Rank.Byte):
                return (short)n;
            case Rank.Byte or Rank.Integer or Rank.Long when n is >= int.MinValue and <= int.MaxValue && !(strict && rank != Rank.Long):
                return (int)n;
            case Rank.LongLong:
                return n;
            default:
                return strict ? throw new VbaError(6) : (double)n;
        }
    }

    private object? Divide(object? a, object? b)
    {
        if (a is decimal || b is decimal)
        {
            var (m, k) = (ToDecimal(a), ToDecimal(b));
            try
            {
                return k == 0 ? throw new VbaError(m == 0 ? 6 : 11) : m / k;
            }
            catch (OverflowException)
            {
                throw new VbaError(6);
            }
        }
        var (x, y) = (ToDouble(a), ToDouble(b));
        if (y == 0)
        {
            throw new VbaError(x == 0 ? 6 : 11);
        }
        return (a is float || b is float) && RankOf(a) is <= Rank.Integer or Rank.Single && RankOf(b) is <= Rank.Integer or Rank.Single ? To(x / y, VbaType.Single) : Boxed(x / y);
    }

    private object? Whole(VbaOperator op, object? a, object? b)
    {
        Rank left = RankOf(a), right = RankOf(b);
        var isLong = left == Rank.LongLong || right == Rank.LongLong;
        var (low, high) = isLong ? (long.MinValue, long.MaxValue) : (int.MinValue, int.MaxValue);
        var (i, j) = (ToWhole(a, low, high), ToWhole(b, low, high));
        if (j == 0)
        {
            throw new VbaError(11);
        }
        var n = j == -1 ? op == VbaOperator.Mod ? 0 : i == long.MinValue ? throw new VbaError(6) : -i : op == VbaOperator.Mod ? i % j : i / j;
        return isLong ? (object)n : left <= Rank.Integer && right <= Rank.Integer ? Fit(n, left > right ? left : right, false) : n is >= int.MinValue and <= int.MaxValue ? (int)n : throw new VbaError(6);
    }

    public string Join(string a, string b)
    {
        if (a.Length + (long)b.Length > MaxText)
        {
            throw new VbaError(14);
        }
        Formulas.WorkGuard.Need((a.Length + (long)b.Length) * 2);
        Formulas.WorkGuard.Tick((a.Length + b.Length) / 64);
        return a + b;
    }

    public object? Negate(object? a, bool strict) => a switch
    {
        VbaNull => a,
        double d => -d,
        float f => -f,
        VbaCurrency c => new VbaCurrency(-c.Amount),
        decimal m => -m,
        VbaDate d => new VbaDate(-d.Days),
        string => -ToDouble(a),
        byte b => (short)-b,
        _ => Calculate(VbaOperator.Sub, (short)0, a, strict),
    };

    // ---- And, or, not ----

    public object? Not(object? a) => a switch
    {
        VbaNull => a,
        bool b => !b,
        byte b => (byte)~b,
        null or short => (short)~(short)ToWhole(a, short.MinValue, short.MaxValue),
        long l => ~l,
        _ => ~ToInt(a),
    };

    public object? Logic(VbaOperator op, object? a, object? b)
    {
        if (a is VbaNull || b is VbaNull)
        {
            // What is not known does not always matter.
            var known = a is VbaNull ? b : a;
            var bit = known is VbaNull ? (bool?)null : known is bool k ? k : ToWhole(known, long.MinValue, long.MaxValue) is var n && n == 0 ? false : n == -1 ? true : null;
            return op switch
            {
                VbaOperator.And when bit == false => known is null ? (short)0 : known,
                VbaOperator.Or when bit == true => known,
                VbaOperator.Imp when bit == (a is VbaNull) => a is VbaNull ? known : Not(known),
                _ => VbaNull.Value,
            };
        }
        if (a is bool x && b is bool y)
        {
            return op switch
            {
                VbaOperator.And => x && y,
                VbaOperator.Or => x || y,
                VbaOperator.Xor => x != y,
                VbaOperator.Eqv => x == y,
                _ => !x || y,
            };
        }
        // Texts such as "True" are yes and no as well.
        Rank Of(object? v) => v is string ? Rank.Long : RankOf(v);
        long Bits(object? v) => v is string s && s.Trim() is var t && (t.Equals("True", StringComparison.OrdinalIgnoreCase) || t.Equals("False", StringComparison.OrdinalIgnoreCase)) ? ToBool(s) ? -1 : 0 : ToWhole(v, long.MinValue, long.MaxValue);
        Rank left = Of(a), right = Of(b);
        var isLong = left == Rank.LongLong || right == Rank.LongLong;
        var (i, j) = (Bits(a), Bits(b));
        if (!isLong && (i is < int.MinValue or > int.MaxValue || j is < int.MinValue or > int.MaxValue))
        {
            throw new VbaError(6);
        }
        var r = op switch
        {
            VbaOperator.And => i & j,
            VbaOperator.Or => i | j,
            VbaOperator.Xor => i ^ j,
            VbaOperator.Eqv => ~(i ^ j),
            _ => ~i | j,
        };
        return isLong ? (object)r : left == Rank.Byte && right == Rank.Byte && r is >= 0 and <= 255 ? (object)(byte)r : left <= Rank.Integer && right <= Rank.Integer ? (object)(short)r : (int)r;
    }

    // ---- Comparing ----

    /// <summary>Yes, no, or Null when one of the two is not known.</summary>
    /// <param name="op">How.</param>
    /// <param name="a">The first one.</param>
    /// <param name="b">The second one.</param>
    /// <param name="typedA">It has a type of its own: a number is then compared with a text as a number.</param>
    /// <param name="typedB">The same of the second one.</param>
    /// <param name="asText">Capital and small letters are the same ("Option Compare Text").</param>
    public object Compare(VbaOperator op, object? a, object? b, bool typedA, bool typedB, bool asText)
    {
        if (a is VbaNull || b is VbaNull)
        {
            return VbaNull.Value;
        }
        var order = Order(a, b, typedA, typedB, asText);
        return op switch
        {
            VbaOperator.Eq => order == 0,
            VbaOperator.Ne => order != 0,
            VbaOperator.Lt => order < 0,
            VbaOperator.Le => order <= 0,
            VbaOperator.Gt => order > 0,
            _ => order >= 0,
        };
    }

    public int Order(object? a, object? b, bool typedA, bool typedB, bool asText)
    {
        if (a is double x && b is double y)
        {
            return x.CompareTo(y);
        }
        if (a is string s && b is string t)
        {
            return CompareTexts(s, t, asText);
        }
        if (a is null && b is null)
        {
            return 0;
        }
        if (a is VbaErrorValue e && b is VbaErrorValue f)
        {
            return e.Number.CompareTo(f.Number);
        }
        if (a is null && b is string || a is string && b is null)
        {
            return CompareTexts(ToText(a), ToText(b), asText);
        }
        if (a is string != b is string)
        {
            var (number, text) = a is string ? (b, a) : (a, b);
            var (typedNumber, typedText) = a is string ? (typedB, typedA) : (typedA, typedB);
            RankOf(number);
            if (!typedNumber && !typedText)
            {
                // Neither has a type: every number is less than every text.
                return a is string ? 1 : -1;
            }
            if (!typedNumber)
            {
                return a is string ? CompareTexts((string)a, ToText(b), asText) : CompareTexts(ToText(a), (string)b!, asText);
            }
            if (number is bool)
            {
                var of = ToBool(text) ? -1 : 0;
                var other = (bool)number ? -1 : 0;
                return a is string ? of.CompareTo(other) : other.CompareTo(of);
            }
            if (number is VbaDate)
            {
                var day = ToDate(text).Days;
                return a is string ? day.CompareTo(((VbaDate)number).Days) : ((VbaDate)number).Days.CompareTo(day);
            }
        }
        if (RankOf(a) >= Rank.Currency || RankOf(b) >= Rank.Currency)
        {
            return a is double or float && Math.Abs(ToDouble(a)) > 7e28 || b is double or float && Math.Abs(ToDouble(b)) > 7e28 ? ToDouble(a).CompareTo(ToDouble(b)) : ToDecimal(a).CompareTo(ToDecimal(b));
        }
        // 0.1 as a Single is compared as the Single it is.
        return a is float && b is float ? ((float)a).CompareTo((float)b) : ToDouble(a).CompareTo(ToDouble(b));
    }

    public int CompareTexts(string a, string b, bool asText)
    {
        Formulas.WorkGuard.Tick(Math.Min(a.Length, b.Length) / 64);
        return asText ? Culture.CompareInfo.Compare(a, b, CompareOptions.IgnoreCase | CompareOptions.IgnoreKanaType | CompareOptions.IgnoreWidth) : string.CompareOrdinal(a, b);
    }

    /// <summary>"Like": ? is any letter, * any number of them, # a digit, [a-z] one of these, [!a-z] none of them.</summary>
    public bool Like(string text, string pattern, bool asText)
    {
        Formulas.WorkGuard.Need((text.Length + pattern.Length * 8L) * 2);
        Formulas.WorkGuard.Tick((text.Length + pattern.Length) / 16);
        if (asText)
        {
            (text, pattern) = (text.ToLower(Culture), pattern.ToLower(Culture));
        }
        // Cut into its parts first: a wrong pattern is wrong whatever the text is.
        var parts = new List<(char Kind, char Letter, string Set)>();
        for (var i = 0; i < pattern.Length; i++)
        {
            switch (pattern[i])
            {
                case '*':
                    if (parts.Count == 0 || parts[^1].Kind != '*')
                    {
                        parts.Add(('*', default, ""));
                    }
                    break;
                case '?' or '#':
                    parts.Add((pattern[i], default, ""));
                    break;
                case '[':
                    var end = pattern.IndexOf(']', i + 1);
                    if (end < 0)
                    {
                        throw new VbaError(93);
                    }
                    var set = pattern[(i + 1)..end];
                    i = end;
                    if (set.Length > 0)
                    {
                        parts.Add(set[0] == '!' && set.Length > 1 ? ('!', default, set[1..]) : ('[', default, set));
                    }
                    break;
                default:
                    parts.Add(('=', pattern[i], ""));
                    break;
            }
        }
        bool Fits(char c, (char Kind, char Letter, string Set) p) => p.Kind switch
        {
            '=' => c == p.Letter,
            '?' => true,
            '#' => char.IsAsciiDigit(c),
            _ => InSet(c, p.Set) == (p.Kind == '['),
        };
        int at = 0, part = 0, star = -1, from = 0;
        while (at < text.Length)
        {
            Formulas.WorkGuard.Tick();
            if (part < parts.Count && parts[part].Kind != '*' && Fits(text[at], parts[part]))
            {
                at++;
                part++;
            }
            else if (part < parts.Count && parts[part].Kind == '*')
            {
                (star, from) = (part++, at);
            }
            else if (star >= 0)
            {
                (part, at) = (star + 1, ++from);
            }
            else
            {
                return false;
            }
        }
        while (part < parts.Count && parts[part].Kind == '*')
        {
            part++;
        }
        return part == parts.Count;
    }

    private static bool InSet(char c, string set)
    {
        Formulas.WorkGuard.Tick(set.Length / 4);
        for (var i = 0; i < set.Length; i++)
        {
            if (i + 2 < set.Length && set[i + 1] == '-')
            {
                if (set[i] > set[i + 2])
                {
                    throw new VbaError(93);
                }
                if (c >= set[i] && c <= set[i + 2])
                {
                    return true;
                }
                i += 2;
            }
            else if (set[i] == c)
            {
                return true;
            }
        }
        return false;
    }
}
