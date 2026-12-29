// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Formats;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Formulas;

/// <summary>
/// Sine and cosine as the arithmetic unit of older processors gave them, which is what Excel still says: it took π for 66 binary digits long, so SIN(PI()) is
/// 1.22515E-16 and not 1.22465E-16. Only the last digits differ, but those are what is seen where the result should be nothing.
/// </summary>
internal static class OldTrig
{
    private const double HalfPi = Math.PI / 2;

    /// <summary>What is missing from <see cref="HalfPi"/>, for a π of 66 digits.</summary>
    private const double Rest = 6.1257422745431001e-17;

    /// <summary>Excel's own functions refuse larger angles.</summary>
    public const double Most = 134217728;

    /// <summary>The angle within an eighth of the circle, in two parts, and how many quarters were taken off.</summary>
    private static (double R, double Tail, int Quarter) Reduce(double x)
    {
        if (!(Math.Abs(x) < 1e9))
        {
            return (x, 0, -1);
        }
        var k = Math.Round(x / HalfPi);
        var first = Math.FusedMultiplyAdd(-k, HalfPi, x);
        var less = k * Rest;
        var r = first - less;
        return (r, first - r - less, (int)((long)k & 3));
    }

    // The well-known polynomials for small angles (Taylor's, balanced over the whole eighth), so put together that hardly anything is lost by rounding.

    private static double SmallSin(double x, double tail)
    {
        double z = x * x, v = z * x;
        var r = 8.33333333332248946124e-03 + z * (-1.98412698298579493134e-04 + z * (2.75573137070700676789e-06 + z * (-2.50507602534068634195e-08 + z * 1.58969099521155010221e-10)));
        return x - (z * (0.5 * tail - v * r) - tail - v * -1.66666666666666324348e-01);
    }

    private static double SmallCos(double x, double tail)
    {
        var z = x * x;
        var r = z * (4.16666666666666019037e-02 + z * (-1.38888888888741095749e-03 + z * (2.48015872894767294178e-05 + z * (-2.75573143513906633035e-07 + z * (2.08757232129817482790e-09 + z * -1.13596475577881948265e-11)))));
        var half = 0.5 * z;
        var w = 1 - half;
        return w + (1 - w - half + (z * r - x * tail));
    }

    public static double Sin(double x) => Reduce(x) switch
    {
        (var r, var t, 0) => SmallSin(r, t),
        (var r, var t, 1) => SmallCos(r, t),
        (var r, var t, 2) => -SmallSin(r, t),
        (var r, var t, 3) => -SmallCos(r, t),
        _ => Math.Sin(x),
    };

    public static double Cos(double x) => Reduce(x) switch
    {
        (var r, var t, 0) => SmallCos(r, t),
        (var r, var t, 1) => -SmallSin(r, t),
        (var r, var t, 2) => -SmallCos(r, t),
        (var r, var t, 3) => SmallSin(r, t),
        _ => Math.Cos(x),
    };

    public static double Tan(double x) => Reduce(x).Quarter < 0 ? Math.Tan(x) : Sin(x) / Cos(x);
}

/// <summary>A complex number as the functions beginning with IM know it: a text like "3+4i" or "3-4j". The letter goes with the number.</summary>
internal readonly record struct ComplexNumber(double Re, double Im, char Letter = '\0')
{
    public double Abs => double.Hypot(Re, Im);

    /// <summary>The same for working on: what is too large or too small to be squared gives no number, as in Excel.</summary>
    private double Length => Math.Sqrt(Re * Re + Im * Im);

    public double Angle => Math.Atan2(Im, Re);

    /// <summary>Reads a value; the parts are numbers the way the workbook's language writes them, and whatever else counts as a number there.</summary>
    public static ComplexNumber? Of(Eval e, CellValue v)
    {
        if (!v.IsText)
        {
            return v.IsBool || v.IsError ? null : new ComplexNumber(v.Number, 0);
        }
        var s = v.Text.Trim(' ');
        double? Number(string t) => InputParser.TryNumber(t, e.Culture, e.Book.Date1904, out var n) && Math.Abs(n) < 1e308 ? n : null;
        if (s.Length == 0 || s[^1] is not ('i' or 'j'))
        {
            return Number(s) is { } plain ? new ComplexNumber(plain, 0) : null;
        }
        var letter = s[^1];
        s = s[..^1].TrimEnd(' ');
        // The sign between the two parts: the first one that neither begins the number nor belongs to an exponent.
        var at = -1;
        for (var i = 1; i < s.Length && at < 0; i++)
        {
            at = s[i] is '+' or '-' && !(s[i - 1] is 'E' or 'e' && i > 1 && (char.IsAsciiDigit(s[i - 2]) || s[i - 2] is ',' or '.')) ? i : at;
        }
        var (first, second) = at < 0 ? ("0", s) : (s[..at], s[at..]);
        var sign = second.Length > 0 && second[0] is '+' or '-' ? second[0] == '-' ? -1 : 1 : 0;
        var rest = sign == 0 ? second : second[1..].TrimStart(' ');
        // "++i" and "3+-i" say nothing; "3+-4i" does.
        var im = rest.Length == 0 ? 1 : Number(rest);
        return Number(first) is { } re && im is { } value && first[^1] is not ('+' or '-') ? new ComplexNumber(re, sign < 0 ? -value : value, letter) : null;
    }

    /// <summary>As a cell shows it: 1 in front of the letter is left out, and so is a part that is nothing.</summary>
    public CellValue Said(Eval e)
    {
        if (!double.IsFinite(Re) || !double.IsFinite(Im))
        {
            return ErrorCode.Num;
        }
        string Part(double x) => NumberFormat.General(x, e.Culture, 21);
        if (Im == 0)
        {
            return Part(Re);
        }
        var letter = Letter == '\0' ? 'i' : Letter;
        var im = Im == 1 ? letter.ToString() : Im == -1 ? "-" + letter : Part(Im) + letter;
        return Re == 0 ? im : Part(Re) + (Im > 0 ? "+" : "") + im;
    }

    public static ComplexNumber operator *(ComplexNumber a, ComplexNumber b) => new(a.Re * b.Re - a.Im * b.Im, a.Re * b.Im + a.Im * b.Re, One(a, b));

    public static ComplexNumber operator +(ComplexNumber a, ComplexNumber b) => new(a.Re + b.Re, a.Im + b.Im, One(a, b));

    public static ComplexNumber operator -(ComplexNumber a, ComplexNumber b) => new(a.Re - b.Re, a.Im - b.Im, One(a, b));

    public static ComplexNumber operator /(ComplexNumber a, ComplexNumber b)
    {
        // Divided by the larger part first, so that nothing large is squared.
        var (scale, letter) = (Math.Max(Math.Abs(b.Re), Math.Abs(b.Im)), One(a, b));
        double c = b.Re / scale, d = b.Im / scale, all = (c * c + d * d) * scale;
        return new((a.Re * c + a.Im * d) / all, (a.Im * c - a.Re * d) / all, letter);
    }

    /// <summary>1/z.</summary>
    public ComplexNumber Inverse => new ComplexNumber(1, 0) / this;

    public bool Fits(ComplexNumber other) => Letter == '\0' || other.Letter == '\0' || Letter == other.Letter;

    private static char One(ComplexNumber a, ComplexNumber b) => a.Letter == '\0' ? b.Letter : a.Letter;

    /// <summary>With this length and angle.</summary>
    public ComplexNumber Polar(double length, double angle) => new(length * OldTrig.Cos(angle), length * OldTrig.Sin(angle), Letter);

    public ComplexNumber Power(double n) => Polar(Math.Pow(Length, n), n * Angle);

    public ComplexNumber Exp => Polar(Math.Exp(Re), Im);

    public ComplexNumber Ln => new(Math.Log(Length), Angle, Letter);

    // Put together from exponentials, as in Excel: near 0 that costs digits, and those are seen in its results.
    private static double SinhOf(double x) => (Math.Exp(x) - Math.Exp(-x)) / 2;

    private static double CoshOf(double x) => (Math.Exp(x) + Math.Exp(-x)) / 2;

    public ComplexNumber Sin => new(OldTrig.Sin(Re) * CoshOf(Im), OldTrig.Cos(Re) * SinhOf(Im), Letter);

    public ComplexNumber Cos => new(OldTrig.Cos(Re) * CoshOf(Im), -OldTrig.Sin(Re) * SinhOf(Im), Letter);

    public ComplexNumber Sinh => new(SinhOf(Re) * OldTrig.Cos(Im), CoshOf(Re) * OldTrig.Sin(Im), Letter);

    public ComplexNumber Cosh => new(CoshOf(Re) * OldTrig.Cos(Im), SinhOf(Re) * OldTrig.Sin(Im), Letter);

    /// <summary>Beyond this the hyperbolic functions leave no room for their squares, and the tangent is ±i to the last digit.</summary>
    private const double Far = 300;

    public ComplexNumber Tan => Math.Abs(Im) > Far ? new(0, Math.Sign(Im), Letter) : Over(OldTrig.Sin(2 * Re), SinhOf(2 * Im), OldTrig.Cos(2 * Re) + CoshOf(2 * Im));

    public ComplexNumber Cot => Math.Abs(Im) > Far ? new(0, -Math.Sign(Im), Letter) : Over(OldTrig.Sin(2 * Re), -SinhOf(2 * Im), CoshOf(2 * Im) - OldTrig.Cos(2 * Re));

    private ComplexNumber Over(double re, double im, double by) => new(re / by, im / by, Letter);
}

public static partial class FunctionTable
{
    private static void AddComplex()
    {
        const FunctionCategory G = FunctionCategory.Engineering;
        const int Many = 255;

        Add("COMPLEX", "KOMPLEX", 2, 3, "pps", G, (e, a) => S(a, 2, "i") switch
        {
            "" or "i" => new ComplexNumber(N(a, 0), N(a, 1), 'i').Said(e),
            "j" => new ComplexNumber(N(a, 0), N(a, 1), 'j').Said(e),
            _ => ErrorCode.Value,
        });
        Part("IMREAL", "KÉPZ.VALÓS", z => z.Re);
        Part("IMAGINARY", "KÉPZETES", z => z.Im);
        Part("IMABS", "KÉPZ.ABSZ", z => z.Abs);
        Part("IMARGUMENT", "KÉPZ.ARGUMENT", z => z.Re == 0 && z.Im == 0 ? ErrorCode.Div0 : z.Angle);
        One("IMCONJUGATE", "KÉPZ.KONJUGÁLT", z => z with { Im = -z.Im });
        One("IMEXP", "KÉPZ.EXP", z => z.Exp);
        One("IMLN", "KÉPZ.LN", z => z.Ln);
        One("IMLOG10", "KÉPZ.LOG10", z => Over(z.Ln, Math.Log(10)));
        One("IMLOG2", "KÉPZ.LOG2", z => Over(z.Ln, Math.Log(2)));
        One("IMSQRT", "KÉPZ.GYÖK", z => z is { Re: 0, Im: 0 } ? z : z.Power(0.5));
        One("IMSIN", "KÉPZ.SIN", z => z.Sin);
        One("IMCOS", "KÉPZ.COS", z => z.Cos);
        One("IMTAN", "KÉPZ.TAN", z => z.Tan);
        One("IMCOT", "KÉPZ.COT", z => z.Cot);
        One("IMSEC", "KÉPZ.SEC", z => Under(z.Cos));
        One("IMCSC", "KÉPZ.CSC", z => Under(z.Sin));
        One("IMSINH", "KÉPZ.SINH", z => z.Sinh);
        One("IMCOSH", "KÉPZ.COSH", z => z.Cosh);
        One("IMSECH", "KÉPZ.SECH", z => Under(z.Cosh));
        One("IMCSCH", "KÉPZ.CSCH", z => Under(z.Sinh));
        Add("IMPOWER", "KÉPZ.HATV", 2, 2, "cp", G, (e, a) => ComplexNumber.Of(e, a[0].Single) is not { } z ? ErrorCode.Num
            : z is { Re: 0, Im: 0 } ? N(a, 1) > 0 ? z.Said(e) : ErrorCode.Num : z.Power(N(a, 1)).Said(e));
        Two("IMDIV", "KÉPZ.HÁNYAD", (x, y) => x / y);
        Two("IMSUB", "KÉPZ.KÜL", (x, y) => x - y);
        List("IMSUM", "KÉPZ.ÖSSZEG", new ComplexNumber(0, 0), (x, y) => x + y);
        List("IMPRODUCT", "KÉPZ.SZORZAT", new ComplexNumber(1, 0), (x, y) => x * y);

        static void Part(string name, string hungarian, Func<ComplexNumber, CellValue> f) =>
            Add(name, hungarian, 1, 1, "c", G, (e, a) => ComplexNumber.Of(e, a[0].Single) is { } z ? f(z) : ErrorCode.Num);

        static void One(string name, string hungarian, Func<ComplexNumber, ComplexNumber> f) =>
            Add(name, hungarian, 1, 1, "c", G, (e, a) => ComplexNumber.Of(e, a[0].Single) is { } z ? f(z).Said(e) : ErrorCode.Num);

        static void Two(string name, string hungarian, Func<ComplexNumber, ComplexNumber, ComplexNumber> f) =>
            Add(name, hungarian, 2, 2, "cc", G, (e, a) => ComplexNumber.Of(e, a[0].Single) is { } x && ComplexNumber.Of(e, a[1].Single) is { } y && x.Fits(y) ? f(x, y).Said(e) : ErrorCode.Num);

        // Any number of them, lists as well.
        static void List(string name, string hungarian, ComplexNumber start, Func<ComplexNumber, ComplexNumber, ComplexNumber> f) => Add(name, hungarian, 1, Many, "r", G, (e, a) =>
        {
            var (all, any) = (start, false);
            foreach (var x in a)
            {
                if (x is { Ref: null, IsSingle: true, IsListed: false, Single.IsEmpty: true })
                {
                    // An argument left out does not count, though an empty cell is 0.
                    continue;
                }
                foreach (var v in x.Ref is { } r && name == "IMPRODUCT" ? r.IsSimple ? e.ToArray(x).Data : e.Cells(r) : e.Values(x))
                {
                    WorkGuard.Tick(16);
                    if (v.IsError || v.IsBool)
                    {
                        return v.IsError ? v : ErrorCode.Value;
                    }
                    if (ComplexNumber.Of(e, v) is not { } z)
                    {
                        return ErrorCode.Num;
                    }
                    if (!all.Fits(z))
                    {
                        return ErrorCode.Value;
                    }
                    (all, any) = (f(all, z), true);
                }
            }
            return any ? all.Said(e) : "0";
        });

        static ComplexNumber Over(ComplexNumber z, double by) => new(z.Re / by, z.Im / by, z.Letter);

        // One over something so large that it is no number any more is nothing.
        static ComplexNumber Under(ComplexNumber z) => double.IsInfinity(z.Re) || double.IsInfinity(z.Im) ? new(0, 0) : z.Inverse;
    }
}
