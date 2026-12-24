// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Buffers;
using System.Globalization;
using System.Xml;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Files;

/// <summary>
/// Puts the usual rows and cells together as text, hundreds at a time: a long list consists of nothing else, and an XML writer
/// takes several times as long for them, piece by piece. Whatever needs more than letters and numbers is left to the XML writer.
/// </summary>
internal sealed class CellText(XmlWriter target)
{
    private const int Full = 1 << 15;

    private char[] _text = new char[Full * 2];
    private int _length;

    /// <summary>What an XML writer would not write as it is.</summary>
    private static readonly SearchValues<char> Special = SearchValues.Create(['&', '<', '>', .. Enumerable.Range(0, 32).Select(c => (char)c)]);

    /// <summary>Whether a text can be written as it is.</summary>
    public static bool IsPlain(string s) => s.AsSpan().IndexOfAny(Special) < 0 && s.AsSpan().IndexOfAnyInRange((char)0xD800, (char)0xDFFF) < 0 && s.AsSpan().IndexOfAnyInRange((char)0xFFFE, (char)0xFFFF) < 0;

    public CellText Add(ReadOnlySpan<char> s)
    {
        if (_length + s.Length > _text.Length)
        {
            Flush();
            if (s.Length > _text.Length)
            {
                _text = new char[s.Length];
            }
        }
        s.CopyTo(_text.AsSpan(_length));
        _length += s.Length;
        return this;
    }

    public CellText Add(int number)
    {
        Span<char> s = stackalloc char[16];
        number.TryFormat(s, out var n, default, CultureInfo.InvariantCulture);
        return Add(s[..n]);
    }

    public CellText Add(double number)
    {
        Span<char> s = stackalloc char[40];
        return number.TryFormat(s, out var n, "R", CultureInfo.InvariantCulture) ? Add(s[..n]) : Add(number.ToString("R", CultureInfo.InvariantCulture));
    }

    public CellText Place(int row, int col)
    {
        Span<char> s = stackalloc char[4];
        var i = s.Length;
        for (var c = col + 1; c > 0; c = (c - 1) / 26)
        {
            s[--i] = (char)('A' + ((c - 1) % 26));
        }
        return Add(s[i..]).Add(row + 1);
    }

    /// <summary>Gives what has gathered to the XML writer when it is enough.</summary>
    public void Rest()
    {
        if (_length > Full)
        {
            Flush();
        }
    }

    public void Flush()
    {
        if (_length > 0)
        {
            target.WriteRaw(_text, 0, _length);
            _length = 0;
        }
    }
}
