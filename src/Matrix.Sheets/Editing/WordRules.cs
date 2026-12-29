// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
namespace Matrix.Sheets.Editing;

/// <summary>What in a text is a word somebody may have mistyped, and what is something else: a code, an address, a name.</summary>
public static class WordRules
{
    /// <summary>Shorter ones are units and abbreviations more often than words: kg, db, Ft.</summary>
    private const int ShortestMarked = 3;

    private const string Before = "\"'„”»«‚’‘“([{‹›<";
    private const string After = "\"'„”»«‚’‘“)]}‹›>.,;:!?…";

    /// <summary>Codes, addresses and abbreviations in capitals are no words.</summary>
    public static bool IsWord(string text, int start, int length)
    {
        var word = text.AsSpan(start, length);
        if (word.IndexOfAnyInRange('0', '9') >= 0 || length > 1 && word.IndexOfAnyExcept(word[0]) >= 0 && !HasLower(word))
        {
            return false;
        }
        var (from, end) = Around(text, start, length);
        var around = text.AsSpan(from, end - from);
        return around.IndexOfAny('@', '\\') < 0 && !around.Contains("://", StringComparison.Ordinal) && !around.StartsWith("www.", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// A word the dictionary does not know may get a line under it while somebody types. It rather gets none than a wrong one: a list of names all in red would teach the user not to look at
    /// the lines any more. Whoever wants every word to be asked about goes through the sheet.
    /// </summary>
    /// <param name="text">All of the text.</param>
    /// <param name="start">Where the word begins.</param>
    /// <param name="length">How long it is.</param>
    /// <param name="language">In German every noun has a capital: there it says nothing about names.</param>
    public static bool IsMarked(string text, int start, int length, string language)
    {
        if (length < ShortestMarked || !IsWord(text, start, length))
        {
            return false;
        }
        var word = text.AsSpan(start, length);
        if (HasUpper(word[1..]))
        {
            // iPhone, LibreOffice.
            return false;
        }
        var (from, end) = Core(text, start, length);
        var around = text.AsSpan(from, end - from);
        if (around.IndexOfAnyInRange('0', '9') >= 0 || around.IndexOfAny("_/#=+*%&|~^$€<>.:") >= 0)
        {
            // peldda.hu, AB-12, almma/körrte: parts of a code.
            return false;
        }
        return !IsName(text, start, length, language);
    }

    /// <summary>A capital in the middle of a sentence, or two words with a capital one after the other. In German every noun has one: there it says nothing.</summary>
    internal static bool IsName(string text, int start, int length, string language) =>
        char.IsUpper(text[start]) && !language.StartsWith("de", StringComparison.OrdinalIgnoreCase) && !(BeginsSentence(text, start) && !IsFollowedByCapital(text, start + length));

    /// <summary>How many words a text has that could get a line.</summary>
    public static int Count(string text)
    {
        var count = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var from = i;
            while (i < text.Length && char.IsLetter(text[i]))
            {
                i++;
            }
            count += i - from >= ShortestMarked ? 1 : 0;
        }
        return count;
    }

    /// <summary>The first word, or one after the end of a sentence, a colon, a line or the sign before an item of a list.</summary>
    private static bool BeginsSentence(string text, int start)
    {
        for (var i = start - 1; i >= 0; i--)
        {
            var c = text[i];
            if (c == '\n')
            {
                return true;
            }
            if (char.IsWhiteSpace(c) || Before.Contains(c))
            {
                continue;
            }
            // "Nagy-Kovács": a sign that belongs to the word is no sign before an item.
            return c is '.' or '!' or '?' or ':' or '•' || c is '-' or '–' or '—' or '*' && i + 1 < start && char.IsWhiteSpace(text[i + 1]);
        }
        return true;
    }

    /// <summary>Kovács János, Nagy-Kovács: two words with a capital are a name.</summary>
    private static bool IsFollowedByCapital(string text, int end)
    {
        while (end < text.Length && (text[end] is ' ' or '-' or (char)160))
        {
            end++;
        }
        return end < text.Length && char.IsUpper(text[end]);
    }

    /// <summary>All that is written together with something.</summary>
    private static (int From, int End) Around(string text, int start, int length)
    {
        int from = start, end = start + length;
        while (from > 0 && !char.IsWhiteSpace(text[from - 1]))
        {
            from--;
        }
        while (end < text.Length && !char.IsWhiteSpace(text[end]))
        {
            end++;
        }
        return (from, end);
    }

    /// <summary>The same without the quotes, brackets and punctuation around it.</summary>
    internal static (int From, int End) Core(string text, int start, int length)
    {
        var (from, end) = Around(text, start, length);
        while (from < end && Before.Contains(text[from]))
        {
            from++;
        }
        while (end > from && After.Contains(text[end - 1]))
        {
            end--;
        }
        return (from, end);
    }

    internal static bool HasLower(ReadOnlySpan<char> s)
    {
        foreach (var c in s)
        {
            if (char.IsLower(c))
            {
                return true;
            }
        }
        return false;
    }

    internal static bool HasUpper(ReadOnlySpan<char> s)
    {
        foreach (var c in s)
        {
            if (char.IsUpper(c))
            {
                return true;
            }
        }
        return false;
    }
}
