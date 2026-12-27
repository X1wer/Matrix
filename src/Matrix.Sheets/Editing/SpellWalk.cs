// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Matrix.Sheets.Shapes;

namespace Matrix.Sheets.Editing;

/// <summary>A word that may be wrong, and where it stands: in a cell, or on a shape.</summary>
/// <param name="Text">All of the text it stands in.</param>
/// <param name="Start">Where it begins there.</param>
/// <param name="Word">The word.</param>
public sealed record SpellHit(CellPos? Cell, Drawing? Shape, string Text, int Start, string Word);

/// <summary>
/// Goes through the words of a sheet, or of some of its cells, one wrong word after the other. Only what people have typed is looked at: no formulas, no numbers.
/// Every text is asked about when it is reached, so it does not matter what has been changed meanwhile.
/// </summary>
public sealed class SpellWalk
{
    private const int MostKept = 20_000;

    private readonly Editor _editor;
    private readonly Func<string, IReadOnlyList<(int Start, int Length)>> _check;
    private readonly Func<string, bool> _isKnown;
    private readonly HashSet<string> _skipped = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IReadOnlyList<(int Start, int Length)>> _checked = [];
    private readonly IReadOnlyList<Area> _where;
    private readonly bool _withShapes;
    private readonly List<CellPos> _cells;
    private int _next;
    private int _shape;
    private int _from;

    /// <param name="editor">The workbook.</param>
    /// <param name="sheet">The sheet.</param>
    /// <param name="where">Only these cells; null for the whole sheet with its shapes.</param>
    /// <param name="check">Finds the wrong places of a text.</param>
    /// <param name="isKnown">The user has said that this word is right.</param>
    public SpellWalk(Editor editor, Sheet sheet, IReadOnlyList<Area>? where, Func<string, IReadOnlyList<(int Start, int Length)>> check, Func<string, bool> isKnown)
    {
        (_editor, Sheet, _check, _isKnown, _withShapes) = (editor, sheet, check, isKnown, where is null);
        _where = where ?? [Area.Whole];
        _cells = [.. _where.SelectMany(a => sheet.Cells.In(a)).Where(x => x.Cell is { Formula: null, Constant.IsText: true }).Select(x => new CellPos(x.Row, x.Col)).Distinct()];
    }

    public Sheet Sheet { get; }

    /// <summary>The word that is asked about; null before the first and after the last one.</summary>
    public SpellHit? Current { get; private set; }

    /// <summary>How far it is, from 0 to 1.</summary>
    public double Share => _cells.Count == 0 ? 1 : Math.Min(1, _next / (double)_cells.Count);

    /// <summary>Looks at some more texts; true while neither a wrong word nor the end is reached.</summary>
    public bool Piece()
    {
        for (var i = 0; i < 40; i++)
        {
            if (_next < _cells.Count)
            {
                var at = _cells[_next];
                if (Sheet.Cells.Get(at.Row, at.Col) is { Formula: null, Constant.IsText: true } cell && Find(cell.Constant.Text) is var (start, length))
                {
                    Current = new SpellHit(at, null, cell.Constant.Text, start, cell.Constant.Text.Substring(start, length));
                    return false;
                }
                (_next, _from) = (_next + 1, 0);
                continue;
            }
            if (!_withShapes || Shapes() is not { } shapes || _shape >= shapes.Count)
            {
                Current = null;
                return false;
            }
            var (drawing, text) = shapes[_shape];
            if (Find(text) is var (begin, long_))
            {
                Current = new SpellHit(null, drawing, text, begin, text.Substring(begin, long_));
                return false;
            }
            (_shape, _from) = (_shape + 1, 0);
        }
        return true;
    }

    /// <summary>Goes on to the next wrong word at once.</summary>
    public SpellHit? Next()
    {
        while (Piece())
        {
        }
        return Current;
    }

    /// <summary>The shapes with words of their own.</summary>
    private List<(Drawing Drawing, string Text)> Shapes()
    {
        var all = Drawing.Of(Sheet);
        var shapes = ShapePicture.Of(Sheet, all);
        return [.. all.Where(d => d is { Kind: DrawingKind.Shape, CanChange: true, Button: null } && shapes.GetValueOrDefault(d.Index) is { Children: null, IsLine: false, Cell: null, Text.Paragraphs.Count: > 0 }).Select(d => (d, shapes[d.Index].Text!.Plain))];
    }

    private (int Start, int Length)? Find(string text)
    {
        if (!_checked.TryGetValue(text, out var wrong))
        {
            if (_checked.Count >= MostKept)
            {
                // The same words come again soon or never: a million different texts are not worth keeping.
                _checked.Clear();
            }
            _checked[text] = wrong = [.. _check(text).Where(w => w.Start >= 0 && w.Length > 0 && w.Start + w.Length <= text.Length && IsWord(text, w.Start, w.Length))];
        }
        foreach (var (start, length) in wrong)
        {
            if (start >= _from && text.Substring(start, length) is var word && !_skipped.Contains(word) && !_isKnown(word))
            {
                return (start, length);
            }
        }
        return null;
    }

    /// <summary>Codes, addresses and abbreviations in capitals are no words.</summary>
    private static bool IsWord(string text, int start, int length)
    {
        var word = text.AsSpan(start, length);
        if (word.IndexOfAnyInRange('0', '9') >= 0 || length > 1 && word.IndexOfAnyExcept(word[0]) >= 0 && !Any(word, char.IsLower))
        {
            return false;
        }
        int from = start, end = start + length;
        while (from > 0 && !char.IsWhiteSpace(text[from - 1]))
        {
            from--;
        }
        while (end < text.Length && !char.IsWhiteSpace(text[end]))
        {
            end++;
        }
        var around = text.AsSpan(from, end - from);
        return around.IndexOfAny('@', '\\') < 0 && !around.Contains("://", StringComparison.Ordinal) && !around.StartsWith("www.", StringComparison.OrdinalIgnoreCase);

        static bool Any(ReadOnlySpan<char> s, Func<char, bool> test)
        {
            foreach (var c in s)
            {
                if (test(c))
                {
                    return true;
                }
            }
            return false;
        }
    }

    /// <summary>This one stays as it is.</summary>
    public void Skip()
    {
        if (Current is { } hit)
        {
            _from = hit.Start + hit.Word.Length;
        }
        Current = null;
    }

    /// <summary>The same word is not asked about again.</summary>
    public void SkipAll()
    {
        if (Current is { } hit)
        {
            _skipped.Add(hit.Word);
        }
        Current = null;
    }

    /// <summary>Writes something else in the place of the word.</summary>
    public void Fix(string with)
    {
        if (Current is not { } hit)
        {
            return;
        }
        if (IsThere(hit))
        {
            Write(hit, hit.Text[..hit.Start] + with + hit.Text[(hit.Start + hit.Word.Length)..]);
        }
        _from = hit.Start + with.Length;
        Current = null;
    }

    private bool IsThere(SpellHit hit) => hit.Cell is { } at ? Sheet.Cells.Get(at.Row, at.Col) is { Formula: null, Constant.IsText: true } cell && cell.Constant.Text == hit.Text : Shapes().Any(s => s.Drawing.Index == hit.Shape!.Index && s.Text == hit.Text);

    /// <summary>Puts right the same word wherever it stands in what is gone through, as one step.</summary>
    /// <returns>In how many places.</returns>
    public int FixAll(string with)
    {
        if (Current is not { } hit)
        {
            return 0;
        }
        var count = 0;
        _editor.Book.History.Run("undo.spelling", () =>
        {
            foreach (var at in _cells)
            {
                if (Sheet.Cells.Get(at.Row, at.Col) is { Formula: null, Constant.IsText: true } cell && Replaced(cell.Constant.Text, hit.Word, with, ref count) is { } text)
                {
                    Write(new SpellHit(at, null, cell.Constant.Text, 0, ""), text);
                }
            }
            if (_withShapes)
            {
                foreach (var (drawing, words) in Shapes())
                {
                    if (Replaced(words, hit.Word, with, ref count) is { } text)
                    {
                        Write(new SpellHit(null, drawing, words, 0, ""), text);
                    }
                }
            }
        });
        _from = hit.Start + with.Length;
        Current = null;
        return count;
    }

    /// <summary>Only whole words of the same letters; null when there is none.</summary>
    private static string? Replaced(string text, string word, string with, ref int count)
    {
        string? now = null;
        for (var at = text.IndexOf(word, StringComparison.Ordinal); at >= 0; at = text.IndexOf(word, at, StringComparison.Ordinal))
        {
            var end = at + word.Length;
            if (at > 0 && char.IsLetterOrDigit(text[at - 1]) || end < text.Length && char.IsLetterOrDigit(text[end]))
            {
                at = end;
            }
            else
            {
                now = text = text[..at] + with + text[end..];
                at += with.Length;
                count++;
            }
            if (at >= text.Length)
            {
                break;
            }
        }
        return now;
    }

    private void Write(SpellHit hit, string text)
    {
        if (hit.Cell is { } at)
        {
            // As it would be typed: what is a text stays one, with the sign before it that says so.
            var typed = _editor.EditText(Sheet, at.Row, at.Col);
            var sign = typed.Length > hit.Text.Length && typed.EndsWith(hit.Text, StringComparison.Ordinal) ? typed[..^hit.Text.Length] : Editor.IsFormula(text) || text.StartsWith('\'') ? "'" : "";
            _editor.Book.History.Run("undo.spelling", () =>
            {
                _editor.SetInput(Sheet, at.Row, at.Col, sign + text);
                if (Sheet.Cells.Get(at.Row, at.Col) is not { Formula: null, Constant.IsText: true } && text.Length > 0)
                {
                    // Put right, "márcc 5" would be a day: words stay words.
                    _editor.SetInput(Sheet, at.Row, at.Col, "'" + text);
                }
            });
        }
        else
        {
            _editor.SetShapeText(Sheet, hit.Shape!, text);
        }
    }
}
