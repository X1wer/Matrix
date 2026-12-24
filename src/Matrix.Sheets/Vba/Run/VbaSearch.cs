// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using Matrix.Sheets.Formulas;

namespace Matrix.Sheets.Vba.Run;

/// <summary>
/// Looks for one text in another. The time it takes grows with their lengths and never with one times the other: a macro may
/// well look for eight million letters in sixteen million others that are nearly the same everywhere.
/// </summary>
internal readonly struct VbaSearch
{
    /// <summary>For anything shorter the usual way is quick enough.</summary>
    private const int Long = 64;

    private readonly string _text, _what;

    /// <summary>For every beginning of a long text: how much of its own beginning it ends with.</summary>
    private readonly int[]? _again;

    /// <param name="text">Where to look.</param>
    /// <param name="what">What to look for; not empty.</param>
    /// <param name="ignoreCase">The culture whose capital letters count as the small ones; null when they are different.</param>
    public VbaSearch(string text, string what, CultureInfo? ignoreCase)
    {
        WorkGuard.Tick(1 + (text.Length + what.Length) / 32);
        if (ignoreCase is not null)
        {
            // Letter by letter, so that every place stays where it was.
            WorkGuard.Need((text.Length + (long)what.Length) * 2);
            (text, what) = (ignoreCase.TextInfo.ToUpper(text), ignoreCase.TextInfo.ToUpper(what));
        }
        (_text, _what) = (text, what);
        if (what.Length < Long || what.Length > text.Length)
        {
            return;
        }
        WorkGuard.Need(what.Length * 4L);
        _again = new int[what.Length];
        for (int i = 1, same = 0; i < what.Length; i++)
        {
            if ((i & 0xFFF) == 0)
            {
                WorkGuard.Tick(0xFFF);
            }
            while (same > 0 && what[i] != what[same])
            {
                same = _again[same - 1];
            }
            _again[i] = same += what[i] == what[same] ? 1 : 0;
        }
    }

    /// <summary>Where it is for the first time, from here on; -1 when it is nowhere.</summary>
    public int Next(int from)
    {
        if (_what.Length > _text.Length - from)
        {
            return -1;
        }
        if (_again is null)
        {
            var found = _text.IndexOf(_what, from, StringComparison.Ordinal);
            WorkGuard.Tick(1 + ((found < 0 ? _text.Length : found) - from) / 16);
            return found;
        }
        return Walk(from, last: false);
    }

    /// <summary>Where it is for the last time; -1 when it is nowhere.</summary>
    public int Last()
    {
        if (_what.Length > _text.Length)
        {
            return -1;
        }
        return _again is null ? _text.LastIndexOf(_what, StringComparison.Ordinal) : Walk(0, last: true);
    }

    private int Walk(int from, bool last)
    {
        var found = -1;
        for (int i = from, same = 0; i < _text.Length; i++)
        {
            if ((i & 0xFFF) == 0)
            {
                WorkGuard.Tick(0xFFF);
            }
            while (same > 0 && _text[i] != _what[same])
            {
                same = _again![same - 1];
            }
            same += _text[i] == _what[same] ? 1 : 0;
            if (same == _what.Length)
            {
                found = i - same + 1;
                if (!last)
                {
                    return found;
                }
                same = _again![same - 1];
            }
        }
        return found;
    }
}
