// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Buffers;
using System.Globalization;
using System.Text;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Editing;

public sealed record FindOptions(string Text)
{
    public bool MatchCase { get; init; }

    public bool WholeCell { get; init; }

    /// <summary>Looks into the formulas instead of what the cells show.</summary>
    public bool InFormulas { get; init; }

    public bool AllSheets { get; init; }
}

public sealed partial class Editor
{
    /// <summary>
    /// Every match, row by row. * and ? stand for any letters, unless the text is found as it is typed; without
    /// accents "arviz" finds "árvíz" too.
    /// </summary>
    public IEnumerable<(Sheet Sheet, int Row, int Col)> FindAll(Sheet sheet, FindOptions o)
    {
        if (o.Text.Length == 0)
        {
            yield break;
        }
        var quick = QuickFind.For(o);
        var formats = new Dictionary<int, bool>();
        var typed = quick?.CanBeIn("EAMP") ?? true;
        foreach (var s in o.AllSheets ? Book.Sheets.Where(x => x.IsWorksheet && x.State == SheetState.Visible) : [sheet])
        {
            if (!s.IsWorksheet)
            {
                continue;
            }
            foreach (var (r, c, v) in Book.Calculator.ValuesIn(s, s.UsedArea))
            {
                if (quick is not null && v.IsNumber && !o.InFormulas && !typed && !CanShow(s.StyleAt(r, c)))
                {
                    continue;
                }
                if (Fits(o.InFormulas ? EditText(s, r, c) : v.IsText ? v.Text : Shown(s, r, c)) || !o.InFormulas && v.IsNumber && Fits(EditText(s, r, c)) && s.Cells.Get(r, c)?.Formula is null)
                {
                    yield return (s, r, c);
                }
            }
        }

        bool Fits(string text) => quick?.IsIn(text) ?? Matches(o, text);

        // Of letters a number shows only those that stand in its format, but for the names of months and days, and AM or PM.
        // (Typed into a cell it has none at all, but for E and again AM or PM.)
        bool CanShow(int style)
        {
            if (!formats.TryGetValue(style, out var can))
            {
                var format = Book.Styles[style].Format;
                var bare = QuickFind.Bare(format);
                string[] words = ["mmm", "ddd", "aaa", "am/pm", "a/p", "g", "[$-"];
                // A letter such as the German sharp s counts as two others.
                formats[style] = can = format != "General" && (words.Any(w => format.Contains(w, StringComparison.OrdinalIgnoreCase)) || bare.Any(c => char.IsLetter(c) && !char.IsAsciiLetter(c))) || quick!.CanBeIn("E" + bare);
            }
            return can;
        }
    }

    /// <summary>
    /// The usual search is for a few plain letters. In a text of plain letters a simple comparison finds the same as the one that knows
    /// all languages, and in a long list it takes a fraction of the time.
    /// </summary>
    private sealed class QuickFind
    {
        private static readonly SearchValues<char> Plain = SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789 .,:;/%+()=");

        private readonly FindOptions _o;
        private readonly string? _text;
        private readonly string _letters;

        private QuickFind(FindOptions o, string bare, bool isAccented)
        {
            _o = o;
            // Where accents count, a plain text cannot have what is looked for.
            _text = isAccented && o.MatchCase ? null : bare;
            _letters = string.Concat(bare.Where(char.IsAsciiLetter));
        }

        /// <summary>Whether all letters looked for are among these.</summary>
        public bool CanBeIn(string letters) => _letters.All(c => letters.Contains(c, StringComparison.OrdinalIgnoreCase));

        /// <summary>Without accents.</summary>
        public static string Bare(string text) => string.Concat(text.Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark));

        /// <summary>Null when only the thorough comparison will do.</summary>
        public static QuickFind? For(FindOptions o)
        {
            if (!o.Text.AsSpan().ContainsAnyExcept(Plain))
            {
                return new QuickFind(o, o.Text, false);
            }
            if (o.Text.Any(c => !char.IsLetter(c) && !Plain.Contains(c)))
            {
                return null;
            }
            var bare = Bare(o.Text);
            return bare.AsSpan().ContainsAnyExcept(Plain) ? null : new QuickFind(o, bare, true);
        }

        public bool IsIn(string text)
        {
            if (text.AsSpan().ContainsAnyExcept(Plain))
            {
                return Matches(_o, text);
            }
            var how = _o.MatchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            return _text is not null && (_o.WholeCell ? text.Equals(_text, how) : text.Contains(_text, how));
        }
    }

    /// <summary>The next match after a cell, going round at the end; null when there is none.</summary>
    public (Sheet Sheet, int Row, int Col)? FindNext(Sheet sheet, CellPos from, FindOptions o, bool backwards = false)
    {
        var all = FindAll(sheet, o).ToList();
        if (all.Count == 0)
        {
            return null;
        }
        long Order((Sheet Sheet, int Row, int Col) x) => ((long)Book.Sheets.IndexOf(x.Sheet) << 40) | Sheet.Key(x.Row, x.Col);
        var here = Order((sheet, from.Row, from.Col));
        return backwards ? all.FindLastIndex(x => Order(x) < here) is >= 0 and var i ? all[i] : all[^1] : all.FindIndex(x => Order(x) > here) is >= 0 and var j ? all[j] : all[0];
    }

    private static readonly System.Globalization.CompareInfo Compare = System.Globalization.CultureInfo.InvariantCulture.CompareInfo;

    private static bool Matches(FindOptions o, string text)
    {
        var flags = o.MatchCase ? System.Globalization.CompareOptions.None : System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace;
        if (o.WholeCell ? Compare.Compare(text, o.Text, flags) == 0 : Compare.IndexOf(text, o.Text, flags) >= 0)
        {
            return true;
        }
        return o.Text.IndexOfAny(['*', '?']) >= 0 && o.Text.Trim('*', '?').Length > 0 && Wildcard.IsMatch(text, o.WholeCell ? o.Text : "*" + o.Text + "*");
    }

    /// <summary>Replaces the text in one cell; false when it is not there (or the result would be a wrong formula).</summary>
    public bool Replace(Sheet sheet, int row, int col, FindOptions o, string with)
    {
        if (Replaced(sheet, row, col, o, with) is not { } text)
        {
            return false;
        }
        using var note = Note(sheet, Area.Of(row, col), () => new ReplaceStep(o, with));
        SetInput(sheet, row, col, text);
        return true;
    }

    /// <summary>Replaces every match in one step; gives how many cells changed and how many could not.</summary>
    public (int Changed, int Failed) ReplaceAll(Sheet sheet, FindOptions o, string with)
    {
        using var note = Note(sheet, [], () => new ReplaceStep(o, with));
        var places = FindAll(sheet, o with { InFormulas = true }).ToList();
        int changed = 0, failed = 0;
        if (places.Count == 0)
        {
            note?.Keep();
            return (0, 0);
        }
        Do("undo.replace", places[0].Sheet, Area.Of(places[0].Row, places[0].Col), () =>
        {
            foreach (var (s, r, c) in places)
            {
                try
                {
                    if (Replaced(s, r, c, o, with) is not { } text)
                    {
                        continue;
                    }
                    CheckCells(s, Area.Of(r, c));
                    Book.Put(s, r, c, WithLettersOf(s.Cells.Get(r, c), Read(s, r, c, text, true)));
                    changed++;
                }
                catch (Exception e) when (e is FormulaException or EditRefusedException { Key: not "refused.outside" })
                {
                    failed++;
                }
            }
            foreach (var s in places.Select(p => p.Sheet).Distinct().Where(s => s != places[0].Sheet))
            {
                KeepTableHeaders(s);
            }
        });
        return (changed, failed);
    }

    private string? Replaced(Sheet sheet, int row, int col, FindOptions o, string with)
    {
        if (sheet.Cells.Get(row, col) is null)
        {
            return null;
        }
        var text = EditText(sheet, row, col);
        if (!Matches(o, text))
        {
            return null;
        }
        if (o.WholeCell)
        {
            return with;
        }
        var flags = o.MatchCase ? System.Globalization.CompareOptions.None : System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace;
        var sb = new StringBuilder();
        var at = 0;
        while (at < text.Length && Compare.IndexOf(text.AsSpan(at), o.Text, flags, out var length) is >= 0 and var i && length > 0)
        {
            sb.Append(text, at, i).Append(with);
            at += i + length;
        }
        if (at == 0)
        {
            // Only the pattern fits.
            var end = Wildcard.Find(text, o.Text, 0, out var n);
            return end < 0 ? null : text[..end] + with + text[(end + n)..];
        }
        return sb.Append(text, at, text.Length - at).ToString();
    }
}
