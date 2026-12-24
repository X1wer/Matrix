// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text;
using Matrix.Sheets.Macros;

namespace Matrix.Sheets.Vba;

public enum VbaTokenKind
{
    Word,

    /// <summary>[A1]: something Excel works out like a formula, or a name in brackets.</summary>
    Bracket,
    Text,
    Number,
    Date,
    Sign,
}

/// <summary>A piece of a line of VBA.</summary>
/// <param name="Kind">What it is.</param>
/// <param name="Text">What it says; of a text only what is between the quotes.</param>
/// <param name="Line">From 0.</param>
/// <param name="Start">Where in the line.</param>
/// <param name="Length">How long it is there.</param>
public readonly record struct VbaToken(VbaTokenKind Kind, string Text, int Line, int Start, int Length)
{
    public bool Is(string word) => Kind is VbaTokenKind.Word && string.Equals(Text, word, StringComparison.OrdinalIgnoreCase);

    public bool IsSign(char sign) => Kind == VbaTokenKind.Sign && Text.Length == 1 && Text[0] == sign;
}

/// <summary>
/// Cuts a VBA text into statements and these into pieces, one statement at a time, so that a large text takes no memory of its
/// own. It knows nothing of what they mean, and nothing can be so wrong that it stops.
/// </summary>
public sealed class VbaLexer(string text)
{
    /// <summary>The editor of Excel takes 24 lines of a thousand characters for one statement; what is longer is cut in pieces.</summary>
    public const int MostTokens = 20_000;

    /// <summary>So many lines can be joined with " _".</summary>
    public const int MostJoined = 25;

    private int _at;
    private int _line;
    private int _lineStart;

    /// <summary>Begins at a line, not at the top.</summary>
    /// <param name="text">The whole text.</param>
    /// <param name="line">The number of the line.</param>
    /// <param name="at">Where it begins in the text.</param>
    internal VbaLexer(string text, int line, int at) : this(text) => (_line, _lineStart, _at) = (line, at, at);

    /// <summary>The pieces of the statement, without comments.</summary>
    public List<VbaToken> Tokens { get; } = [];

    /// <summary>The statement is only a word with a colon: a place to jump to.</summary>
    public bool IsLabel { get; private set; }

    /// <summary>The statement stands in one line with the one before it, behind a colon: what comes after a "Then" goes on.</summary>
    public bool FollowsColon { get; private set; }

    private bool _afterColon;

    /// <summary>Goes to the next statement; false at the end.</summary>
    public bool Next()
    {
        Tokens.Clear();
        IsLabel = false;
        FollowsColon = _afterColon;
        _afterColon = false;
        while (_at < text.Length && Tokens.Count < MostTokens)
        {
            var c = text[_at];
            if (c == '\n')
            {
                NewLine();
                if (Tokens.Count > 0)
                {
                    return true;
                }
                FollowsColon = false;
            }
            else if (c is ' ' or '\t' || c < ' ')
            {
                _at++;
            }
            else if (c == '_' && IsJoin(_at))
            {
                _at = text.IndexOf('\n', _at);
                if (_at < 0)
                {
                    _at = text.Length;
                    break;
                }
                NewLine();
            }
            else if (c == '\'' || Tokens.Count == 0 && IsRem(text, _at))
            {
                SkipComment();
            }
            else if (c == ':' && (_at + 1 >= text.Length || text[_at + 1] != '='))
            {
                _at++;
                if (Tokens.Count > 0)
                {
                    IsLabel = Tokens is [{ Kind: VbaTokenKind.Word } word] && text.AsSpan(_lineStart, word.Start).IsWhiteSpace();
                    _afterColon = true;
                    return true;
                }
            }
            else
            {
                Take(c);
            }
        }
        return Tokens.Count > 0;
    }

    /// <summary>After a colon: whether anything follows it in the same line.</summary>
    internal bool GoesOn()
    {
        for (var i = _at; _afterColon && i < text.Length; i++)
        {
            if (text[i] is '\n' or '\'' || IsRem(text, i))
            {
                return false;
            }
            if (text[i] is not (' ' or '\t' or ':'))
            {
                return true;
            }
        }
        return false;
    }

    private void NewLine()
    {
        _at++;
        _line++;
        _lineStart = _at;
    }

    /// <summary>" _" at the end of a line: the statement goes on in the next one.</summary>
    private bool IsJoin(int at)
    {
        if (at > _lineStart && text[at - 1] is not (' ' or '\t'))
        {
            return false;
        }
        for (var i = at + 1; i < text.Length && text[i] != '\n'; i++)
        {
            if (text[i] is not (' ' or '\t'))
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>The old word for a comment.</summary>
    internal static bool IsRem(string text, int at) => string.Compare(text, at, "rem", 0, 3, StringComparison.OrdinalIgnoreCase) == 0 && (at + 3 >= text.Length || text[at + 3] is ' ' or '\t' or '\n');

    private void SkipComment()
    {
        while (true)
        {
            var end = text.IndexOf('\n', _at);
            end = end < 0 ? text.Length : end;
            var goesOn = end - _at >= 2 && text[end - 1] == '_' && text[end - 2] is ' ' or '\t';
            _at = end;
            if (!goesOn || end == text.Length)
            {
                return;
            }
            NewLine();
        }
    }

    private void Take(char c)
    {
        var start = _at;
        string? said = null;
        VbaTokenKind kind;
        if (c == '"')
        {
            kind = VbaTokenKind.Text;
            said = Quoted();
        }
        else if (char.IsLetter(c) || c == '_')
        {
            kind = VbaTokenKind.Word;
            while (_at < text.Length && (char.IsLetterOrDigit(text[_at]) || text[_at] == '_'))
            {
                _at++;
            }
            said = text[start.._at];
            // "Chr$" is "Chr".
            if (_at < text.Length && (text[_at] == '$' || text[_at] is '%' or '@' && !IsNameAt(_at + 1)))
            {
                _at++;
            }
        }
        else if (char.IsAsciiDigit(c) || c == '.' && _at + 1 < text.Length && char.IsAsciiDigit(text[_at + 1]) && !IsAfterName())
        {
            kind = VbaTokenKind.Number;
            while (_at < text.Length && (char.IsAsciiDigit(text[_at]) || text[_at] == '.' || text[_at] is 'e' or 'E' && IsExponent(_at)))
            {
                _at += text[_at] is 'e' or 'E' ? 2 : 1;
            }
            said = text[start.._at];
            _at += _at < text.Length && text[_at] is '&' or '!' or '#' or '@' or '%' && !IsNameAt(_at + 1) ? 1 : 0;
        }
        else if (c == '&' && _at + 2 < text.Length && text[_at + 1] is 'H' or 'h' or 'O' or 'o' && char.IsAsciiHexDigit(text[_at + 2]))
        {
            kind = VbaTokenKind.Number;
            _at += 2;
            while (_at < text.Length && char.IsAsciiHexDigit(text[_at]))
            {
                _at++;
            }
            said = text[start.._at];
            _at += _at < text.Length && text[_at] == '&' ? 1 : 0;
        }
        else if (c == '[' && EndOnLine(']', _at + 1) is > 0 and var close)
        {
            // After a dot it is a name like any other: "VBA.[Shell]".
            said = text[(start + 1)..close];
            kind = Tokens is [.., { Kind: VbaTokenKind.Sign, Text: "." }] && !IsPlace(said) ? VbaTokenKind.Word : VbaTokenKind.Bracket;
            _at = close + 1;
        }
        else if (c == '#' && DateEnd() is > 0 and var last)
        {
            kind = VbaTokenKind.Date;
            said = text[(start + 1)..last];
            _at = last + 1;
        }
        else
        {
            kind = VbaTokenKind.Sign;
            _at++;
            if (_at < text.Length && (c is '<' or '>' or ':' && text[_at] == '=' || c == '<' && text[_at] == '>'))
            {
                _at++;
            }
        }
        Tokens.Add(new VbaToken(kind, said ?? text[start.._at], _line, start - _lineStart, _at - start));
    }

    private bool IsNameAt(int at) => at < text.Length && (char.IsLetterOrDigit(text[at]) || text[at] is '_' or '"');

    private bool IsAfterName() => Tokens is [.., { Kind: VbaTokenKind.Word or VbaTokenKind.Bracket } or { Text: ")" }];

    private bool IsExponent(int at) => at + 1 < text.Length && (char.IsAsciiDigit(text[at + 1]) || text[at + 1] is '+' or '-' && at + 2 < text.Length && char.IsAsciiDigit(text[at + 2]));

    /// <summary>"A1", "B2:C9": cells, and no name.</summary>
    private static bool IsPlace(string said)
    {
        var letters = 0;
        while (letters < said.Length && (char.IsAsciiLetter(said[letters]) || said[letters] == '$'))
        {
            letters++;
        }
        return letters is > 0 and < 6 && letters < said.Length && char.IsAsciiDigit(said[letters]) && said.All(c => char.IsAsciiLetterOrDigit(c) || c is '$' or ':');
    }

    // Up to here there is no closing bracket; a line of nothing but opening ones would take for ever otherwise.
    private int _without;

    /// <summary>Not looked for far away.</summary>
    private int EndOnLine(char sign, int from)
    {
        for (var i = Math.Max(from, _without); i < text.Length && i < from + 1000 && text[i] != '\n'; i++)
        {
            if (text[i] == sign)
            {
                return i;
            }
            _without = i + 1;
        }
        return -1;
    }

    private static readonly HashSet<string> InDates = new(
        "january february march april may june july august september october november december jan feb mar apr jun jul aug sep sept oct nov dec am pm a p".Split(' '), StringComparer.OrdinalIgnoreCase);

    /// <summary>#12/24/2026#, and not the number of a file: in "Close #1: Kill x: Close #2" there is no date.</summary>
    private int DateEnd()
    {
        var word = _at + 1;
        for (var i = _at + 1; i < text.Length && i < _at + 40; i++)
        {
            if (!char.IsAsciiLetter(text[i]))
            {
                if (i > word && !InDates.Contains(text[word..i]))
                {
                    return -1;
                }
                word = i + 1;
            }
            if (text[i] == '#')
            {
                return i > _at + 3 ? i : -1;
            }
            if (!char.IsAsciiLetterOrDigit(text[i]) && text[i] is not ('/' or ':' or '-' or ' ' or ','))
            {
                return -1;
            }
        }
        return -1;
    }

    private string Quoted()
    {
        var from = ++_at;
        StringBuilder? made = null;
        while (_at < text.Length && text[_at] != '\n')
        {
            if (text[_at] == '"')
            {
                if (_at + 1 < text.Length && text[_at + 1] == '"')
                {
                    // Two of them stand for one.
                    (made ??= new StringBuilder()).Append(text, from, _at + 1 - from);
                    _at += 2;
                    from = _at;
                    continue;
                }
                var end = _at++;
                return made is null ? text[from..end] : made.Append(text, from, end - from).ToString();
            }
            _at++;
        }
        return made is null ? text[from.._at] : made.Append(text, from, _at - from).ToString();
    }
}

/// <summary>The colours of a VBA text, for showing it.</summary>
public static class VbaScanner
{
    /// <summary>The parts of a line that have a colour, from left to right.</summary>
    /// <param name="line">The line.</param>
    /// <param name="before">Gives the lines before it: 1 is the one just above, null when there is none.</param>
    public static List<(int Start, int Length, MacroPart Part)> Parts(string line, Func<int, string?> before)
    {
        var parts = new List<(int, int, MacroPart)>();
        if (GoesOnInComment(before))
        {
            parts.Add((0, line.Length, MacroPart.Comment));
            return parts;
        }
        var lexer = new VbaLexer(line);
        var end = 0;
        while (lexer.Next())
        {
            for (var i = 0; i < lexer.Tokens.Count; i++)
            {
                var t = lexer.Tokens[i];
                end = t.Start + t.Length;
                MacroPart? part = t.Kind switch
                {
                    VbaTokenKind.Text => MacroPart.Text,
                    VbaTokenKind.Number or VbaTokenKind.Date => MacroPart.Number,
                    VbaTokenKind.Bracket => MacroPart.Place,
                    VbaTokenKind.Word when (i == 0 || !lexer.Tokens[i - 1].IsSign('.')) && VbaWords.IsKeyword(t.Text) => MacroPart.Command,
                    VbaTokenKind.Word when i + 1 < lexer.Tokens.Count && lexer.Tokens[i + 1].IsSign('(') => MacroPart.Function,
                    _ => null,
                };
                if (part is { } p)
                {
                    parts.Add((t.Start, t.Length, p));
                }
            }
        }
        // The lexer passes over comments: one begins at the first sign for it after the last piece.
        if (CommentAt(line, end) is >= 0 and var comment)
        {
            parts.Add((comment, line.Length - comment, MacroPart.Comment));
        }
        return parts;
    }

    private static int CommentAt(string line, int from)
    {
        for (var i = from; i < line.Length; i++)
        {
            if (line[i] == '\'' || VbaLexer.IsRem(line, i))
            {
                return i;
            }
        }
        return -1;
    }

    /// <summary>A comment that ends with " _" goes on in the next line, whatever stands there.</summary>
    private static bool GoesOnInComment(Func<int, string?> before)
    {
        static bool Joins(string? line) => line is not null && line.EndsWith(" _", StringComparison.Ordinal);
        var up = 0;
        while (up < VbaLexer.MostJoined && Joins(before(up + 1)))
        {
            up++;
        }
        for (; up > 0; up--)
        {
            var line = before(up)!;
            var lexer = new VbaLexer(line);
            var end = 0;
            while (lexer.Next())
            {
                end = lexer.Tokens[^1].Start + lexer.Tokens[^1].Length;
            }
            if (CommentAt(line, end) >= 0)
            {
                return true;
            }
        }
        return false;
    }
}
