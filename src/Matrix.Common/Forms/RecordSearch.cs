// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Buffers;
using System.Text;

namespace Matrix.Common.Forms;

/// <summary>Texts as they are compared when something is searched: neither capitals nor accents matter, "kovacs" is "Kovács".</summary>
public static class PlainText
{
    // Every letter stands for one letter, so what is found in the plain text is at the same place in the original.
    private static readonly char[] Table = [.. Enumerable.Range(0, 0x250).Select(i => Make((char)i))];

    private static char Make(char c)
    {
        var bare = c.ToString().Normalize(NormalizationForm.FormD);
        var letter = bare.Length > 1 && char.IsLetter(bare[0]) ? bare[0] : c;
        return char.ToLowerInvariant(letter);
    }

    public static char Of(char c) => c < Table.Length ? Table[c] : char.ToLowerInvariant(c);

    public static string Of(string text) => string.Create(text.Length, text, static (to, from) =>
    {
        for (var i = 0; i < to.Length; i++)
        {
            to[i] = Of(from[i]);
        }
    });
}

/// <summary>A piece of a text; <paramref name="IsHit"/>: it is what was searched.</summary>
public readonly record struct TextPiece(string Text, bool IsHit);

/// <summary>Something of a record, as a line in the list of what was found.</summary>
public sealed record FoundField(string Label, IReadOnlyList<TextPiece> Text);

/// <summary>
/// Searches all fields of all records. Every word has to be somewhere in the record, in any of its fields. The records are read
/// once, a few at a time, so that a hundred thousand of them do not stop the window; searching what has been read takes no time.
/// </summary>
public sealed class RecordSearch(IRecordSource source)
{
    /// <summary>Stands between two fields: nobody types it, so nothing is found across them.</summary>
    private const char Between = (char)1;

    private static readonly SearchValues<char> Blanks = SearchValues.Create([' ', '\t', '\r', '\n', (char)0xA0, (char)0x202F, (char)0x2009]);

    private readonly List<string> _texts = [];
    private readonly List<int> _hits = [];
    private string[] _words = [];
    private string _query = "";
    private long _version = -1;
    private int _searched;

    public IRecordSource Source { get; } = source;

    /// <summary>What is searched.</summary>
    public string Query
    {
        get => _query;
        set
        {
            if (value != _query)
            {
                _query = value;
                _words = WordsOf(value);
                _hits.Clear();
                _searched = 0;
            }
        }
    }

    public bool IsEmpty => _words.Length == 0;

    /// <summary>The records found so far, in their order.</summary>
    public IReadOnlyList<int> Hits => _hits;

    public bool IsDone => _version == Source.Version && _searched >= Source.Count;

    /// <summary>Goes on for about so many milliseconds.</summary>
    /// <returns>False when everything has been searched.</returns>
    public bool Go(int milliseconds)
    {
        if (_version != Source.Version)
        {
            _version = Source.Version;
            _texts.Clear();
            _hits.Clear();
            _searched = 0;
        }
        if (IsEmpty)
        {
            return false;
        }
        var end = Environment.TickCount64 + milliseconds;
        var count = Source.Count;
        while (_searched < count)
        {
            if (_searched == _texts.Count)
            {
                _texts.Add(TextOf(_searched));
            }
            if (Suits(_texts[_searched]))
            {
                _hits.Add(_searched);
            }
            _searched++;
            if (_searched % 64 == 0 && Environment.TickCount64 >= end)
            {
                return _searched < count;
            }
        }
        return false;
    }

    private bool Suits(string text)
    {
        foreach (var w in _words)
        {
            if (!text.Contains(w, StringComparison.Ordinal))
            {
                return false;
            }
        }
        return true;
    }

    private static string[] WordsOf(string query) => [.. PlainText.Of(query).Split(default(char[]), StringSplitOptions.RemoveEmptyEntries).Distinct().Take(20)];

    private string TextOf(int record)
    {
        var all = new StringBuilder();
        for (var i = 0; i < Source.Fields.Count; i++)
        {
            var v = Source.Read(record, i);
            if (v.Shown.Length == 0)
            {
                continue;
            }
            all.Append(PlainText.Of(v.Shown)).Append(Between);
            // A number is found the way it is typed as well: 1250 is "1 250 Ft".
            if (v.Typed.Length > 0 && v.Typed != v.Shown && v.Lock != FieldLock.Calculated)
            {
                all.Append(PlainText.Of(v.Typed)).Append(Between);
            }
            if (v.Shown.Any(char.IsAsciiDigit) && v.Shown.AsSpan().ContainsAny(Blanks))
            {
                all.Append(PlainText.Of(Tight(v.Shown))).Append(Between);
            }
        }
        return all.ToString();
    }

    private static string Tight(string text) => string.Concat(text.Where(c => !Blanks.Contains(c)));

    // ---- For the list ----

    /// <summary>What a found record is shown with: first the fields something was found in, then some others.</summary>
    public IReadOnlyList<FoundField> Describe(int record, string title, int most = 4)
    {
        var fields = Source.Fields;
        List<FoundField> hits = [], others = [];
        var skipped = false;
        for (var i = 0; i < fields.Count; i++)
        {
            var v = Source.Read(record, i);
            var shown = FieldLayout.OneLine(v.Shown);
            if (shown.Length == 0)
            {
                continue;
            }
            var pieces = Mark(shown);
            var isTitle = !skipped && !fields[i].IsHidden && shown == title;
            skipped |= isTitle;
            if (isTitle)
            {
                // It stands above already.
                continue;
            }
            if (pieces.Any(p => p.IsHit) || _words.Any(w => PlainText.Of(v.Typed).Contains(w, StringComparison.Ordinal) || PlainText.Of(Tight(v.Shown)).Contains(w, StringComparison.Ordinal)))
            {
                hits.Add(new FoundField(fields[i].Label, pieces));
            }
            else if (!fields[i].IsHidden && others.Count < most)
            {
                others.Add(new FoundField(fields[i].Label, pieces));
            }
        }
        return [.. hits.Concat(others).Take(Math.Max(most, Math.Min(hits.Count, most * 2)))];
    }

    /// <summary>A text cut where the searched words are in it.</summary>
    public IReadOnlyList<TextPiece> Mark(string text)
    {
        var plain = PlainText.Of(text);
        var hit = new bool[text.Length];
        foreach (var w in _words)
        {
            for (var at = plain.IndexOf(w, StringComparison.Ordinal); at >= 0; at = plain.IndexOf(w, at + w.Length, StringComparison.Ordinal))
            {
                hit.AsSpan(at, w.Length).Fill(true);
            }
        }
        var pieces = new List<TextPiece>();
        for (var from = 0; from < text.Length;)
        {
            var to = from + 1;
            while (to < text.Length && hit[to] == hit[from])
            {
                to++;
            }
            pieces.Add(new TextPiece(text[from..to], hit[from]));
            from = to;
        }
        return pieces;
    }
}
