// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;

namespace Matrix.Sheets.Vba.Run;

/// <summary>
/// Numbers in a format of "Format". It looks like the formats of cells and is not the same: "?", "_" and "/" mean nothing in it, commas behind the
/// decimal sign neither, and "##0E+0" always has three digits. All of it is as Excel was measured to do it.
/// </summary>
internal static partial class VbaFormat
{
    /// <summary>The digits of a number that are certain, without zeros at either end: 0.DIGITS times ten to the power.</summary>
    private static (string Digits, int Power) DigitsOf(double d)
    {
        if (d == 0 || !double.IsFinite(d))
        {
            return ("", 0);
        }
        var s = Math.Abs(d).ToString("E14", CultureInfo.InvariantCulture);
        return ((s[0] + s[2..16]).TrimEnd('0'), int.Parse(s.AsSpan(17), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture) + 1);
    }

    /// <summary>With no more than so many digits; halves go away from 0.</summary>
    private static (string Digits, int Power) Rounded((string Digits, int Power) n, int most)
    {
        if (most < 0 || n.Digits.Length <= most)
        {
            return most < 0 ? ("", 0) : n;
        }
        if (n.Digits[most] < '5')
        {
            var less = n.Digits[..most].TrimEnd('0');
            return (less, less.Length == 0 ? 0 : n.Power);
        }
        var up = n.Digits[..most].TrimEnd('9');
        return up.Length == 0 ? ("1", n.Power + 1) : (up[..^1] + (char)(up[^1] + 1), n.Power);
    }

    /// <summary>What stands before the decimal sign (nothing for 0) and behind it, with so many places.</summary>
    private static (string Whole, string Part) Placed(double d, int places)
    {
        var n = DigitsOf(d);
        n = Rounded(n, n.Power + places);
        var all = n.Digits;
        if (n.Power <= 0)
        {
            return ("", all.Length == 0 ? new string('0', places) : (new string('0', -n.Power) + all).PadRight(places, '0'));
        }
        return all.Length <= n.Power ? (all.PadRight(n.Power, '0'), new string('0', places)) : (all[..n.Power], all[n.Power..].PadRight(places, '0'));
    }

    /// <summary>A number with so many places, as "Fixed", "Standard" and "Currency" write it; without its sign.</summary>
    /// <param name="d">The number.</param>
    /// <param name="places">Digits behind the decimal sign.</param>
    /// <param name="grouped">With something between the thousands.</param>
    /// <param name="c">The language.</param>
    /// <param name="isZero">Nothing is left of it.</param>
    /// <param name="leading">A 0 before the decimal sign.</param>
    internal static string Plain(double d, int places, bool grouped, NumberFormatInfo c, out bool isZero, bool leading = true)
    {
        var (whole, part) = Placed(d, places);
        isZero = whole.Length == 0 && part.All(x => x == '0');
        var sb = new StringBuilder();
        for (var i = 0; i < whole.Length; i++)
        {
            if (grouped && i > 0 && (whole.Length - i) % 3 == 0)
            {
                sb.Append(c.NumberGroupSeparator);
            }
            sb.Append(whole[i]);
        }
        if (whole.Length == 0 && leading)
        {
            sb.Append('0');
        }
        return places > 0 ? sb.Append(c.NumberDecimalSeparator).Append(part).ToString() : sb.ToString();
    }

    private enum Piece : byte { Zero, Digit, Point, Text, Power }

    /// <summary>One of the parts between the semicolons.</summary>
    private sealed class Section
    {
        public List<(Piece Kind, string Text)> Pieces { get; } = [];

        /// <summary>Places before the decimal sign and behind it, those for the power of ten.</summary>
        public int Wholes, Parts, Powers;

        /// <summary>Tens to multiply with: three less for every comma at the end.</summary>
        public int Shift;

        public int Percents;

        public bool IsGrouped, HasPoint, HasPower, ShowsPlus;

        public bool IsEmpty => Pieces.Count == 0;
    }

    private static List<Section> SectionsOf(string format)
    {
        var all = new List<Section> { new() };
        var commas = 0;
        void EndOfWholes(Section s)
        {
            // Behind the last place they divide by a thousand, between two places they part the thousands.
            s.Shift -= 3 * commas;
            commas = 0;
        }
        for (var i = 0; i < format.Length;)
        {
            var s = all[^1];
            var text = new StringBuilder();
            if (Literal(format, i, text) is var next && next != i)
            {
                s.Pieces.Add((Piece.Text, text.ToString()));
                i = next;
                continue;
            }
            var c = format[i++];
            switch (c)
            {
                case ';':
                    EndOfWholes(s);
                    all.Add(new Section());
                    break;
                case '0' or '#':
                    if (s.HasPower)
                    {
                        s.Powers++;
                        break;
                    }
                    if (!s.HasPoint)
                    {
                        s.Wholes++;
                        s.IsGrouped |= commas > 0;
                        commas = 0;
                    }
                    else
                    {
                        s.Parts++;
                    }
                    s.Pieces.Add((c == '0' ? Piece.Zero : Piece.Digit, ""));
                    break;
                case '.' when !s.HasPoint && !s.HasPower:
                    EndOfWholes(s);
                    s.HasPoint = true;
                    s.Pieces.Add((Piece.Point, ""));
                    break;
                case ',':
                    if (s is { HasPoint: false, HasPower: false, Wholes: > 0 })
                    {
                        commas++;
                    }
                    else if (all.TrueForAll(x => x.Wholes + x.Parts == 0))
                    {
                        // Before the very first place it is a comma like any other letter.
                        s.Pieces.Add((Piece.Text, ","));
                    }
                    break;
                case '%':
                    s.Percents++;
                    s.Pieces.Add((Piece.Text, "%"));
                    break;
                case 'E' or 'e' when !s.HasPower && s.Wholes + s.Parts > 0 && i + 1 < format.Length && format[i] is '+' or '-' && format[i + 1] is '0' or '#':
                    EndOfWholes(s);
                    (s.HasPower, s.ShowsPlus) = (true, format[i] == '+');
                    s.Pieces.Add((Piece.Power, c.ToString()));
                    i++;
                    break;
                case '[' when format.IndexOf(']', i) is >= 0 and var end:
                    i = end + 1;
                    break;
                case '*':
                    i++;
                    break;
                default:
                    s.Pieces.Add((Piece.Text, c.ToString()));
                    break;
            }
        }
        EndOfWholes(all[^1]);
        return all;
    }

    private static string OfNumber(double d, string format, CultureInfo culture)
    {
        var sections = SectionsOf(format);
        if (sections.All(s => s.IsEmpty))
        {
            return "";
        }
        // By its sign first; when nothing is left of the number there, it is a 0.
        var first = sections[0];
        var own = d < 0 && sections.Count > 1 && !sections[1].IsEmpty ? sections[1] : first;
        var isZero = d == 0 || own.Wholes + own.Parts > 0 && Digits(d, own).Digits.Length == 0;
        own = isZero ? sections.Count > 2 && !sections[2].IsEmpty ? sections[2] : first : own;
        if (own.IsEmpty)
        {
            return "";
        }
        var isOther = own != first;
        var sb = new StringBuilder();
        if (d < 0 && !isZero && !isOther)
        {
            sb.Append('-');
        }
        Write(isZero ? 0 : d, own, culture.NumberFormat, sb);
        return sb.ToString();
    }

    private static (string Digits, int Power) Digits(double d, Section s)
    {
        var n = DigitsOf(d);
        n = n.Digits.Length == 0 ? n : (n.Digits, n.Power + s.Shift + (s.HasPower || s.Shift < 0 ? 0 : 2 * s.Percents));
        return s.HasPower ? Rounded(n, s.Wholes + s.Parts) : Rounded(n, n.Power + s.Parts);
    }

    private static void Write(double d, Section s, NumberFormatInfo c, StringBuilder sb)
    {
        var n = Digits(d, s);
        var power = 0;
        if (s.HasPower && n.Digits.Length > 0)
        {
            power = n.Power - s.Wholes;
            n.Power = s.Wholes;
        }
        // Digit number 0 stands before the decimal sign, 1 before that, -1 behind it.
        char At(int place) => n.Power - 1 - place is >= 0 and var i && i < n.Digits.Length ? n.Digits[i] : '0';
        int whole = 0, part = 0, place = s.Wholes, lastZero = 0;
        foreach (var (kind, _) in s.Pieces)
        {
            if (kind is Piece.Zero && whole < s.Wholes)
            {
                // From the first 0 on there is always a digit.
                lastZero = Math.Max(lastZero, s.Wholes - whole);
            }
            whole += kind is Piece.Zero or Piece.Digit && whole < s.Wholes ? 1 : 0;
        }
        var shown = s.HasPower ? s.Wholes : Math.Max(lastZero, n.Power);
        var parts = 0;
        var seen = 0;
        foreach (var (kind, _) in s.Pieces)
        {
            if (kind is Piece.Zero or Piece.Digit && seen++ >= s.Wholes)
            {
                part++;
                parts = kind == Piece.Zero ? part : parts;
            }
        }
        parts = Math.Max(parts, Math.Min(s.Parts, n.Digits.Length - n.Power));
        void Digit(int at)
        {
            sb.Append(At(at));
            if (s.IsGrouped && at > 0 && at % 3 == 0)
            {
                sb.Append(c.NumberGroupSeparator);
            }
        }
        part = 0;
        var isFirst = true;
        foreach (var (kind, text) in s.Pieces)
        {
            switch (kind)
            {
                case Piece.Zero or Piece.Digit when place > 0:
                    if (isFirst)
                    {
                        for (var i = shown - 1; i >= place; i--)
                        {
                            Digit(i);
                        }
                        isFirst = false;
                    }
                    place--;
                    if (place < shown)
                    {
                        Digit(place);
                    }
                    break;
                case Piece.Zero or Piece.Digit:
                    if (part++ < parts)
                    {
                        sb.Append(At(-part));
                    }
                    break;
                case Piece.Point:
                    if (s.Wholes == 0 && !s.HasPower)
                    {
                        // No place before the decimal sign: what is there is shown all the same.
                        for (var i = n.Power - 1; i >= 0; i--)
                        {
                            Digit(i);
                        }
                    }
                    sb.Append(c.NumberDecimalSeparator);
                    break;
                case Piece.Power:
                    sb.Append(text).Append(power < 0 ? "-" : s.ShowsPlus ? "+" : "").Append(Math.Abs(power).ToString(CultureInfo.InvariantCulture).PadLeft(s.Powers, '0'));
                    break;
                default:
                    sb.Append(text);
                    break;
            }
        }
    }
}
