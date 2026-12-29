// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Formats;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Editing;

/// <summary>Putting words right, in cells and in notes.</summary>
public sealed partial class Editor
{
    /// <summary>The name of the steps in which the program has put something right by itself.</summary>
    public const string AutoCorrectStep = "undo.autoCorrect";

    /// <summary>
    /// Writes another text into a cell that has one. It goes in as if it had been typed, but a text stays a text: put right, "márcc 5" would be a day, and "=almma" a formula.
    /// </summary>
    /// <param name="sheet">The sheet.</param>
    /// <param name="at">The cell.</param>
    /// <param name="text">What is to stand there.</param>
    /// <param name="step">What the step is called.</param>
    internal void WriteWords(Sheet sheet, CellPos at, string text, string step = "undo.spelling")
    {
        if (sheet.Cells.Get(at.Row, at.Col) is not { Formula: null, Constant: { IsText: true, Text: var old } })
        {
            return;
        }
        var typed = EditText(sheet, at.Row, at.Col);
        // The sign that makes a text of it is there from the beginning: entered as a day first, it would leave the format of a day behind.
        var sign = typed.Length > old.Length && typed.EndsWith(old, StringComparison.Ordinal) ? typed[..^old.Length] : StaysText(sheet, at, text) ? "" : "'";
        // Not an edit made of others: a recording has what is typed, and nothing it could not play.
        Book.History.Run(step, () =>
        {
            SetInput(sheet, at.Row, at.Col, sign + text);
            if (sheet.Cells.Get(at.Row, at.Col) is not { Formula: null, Constant.IsText: true } && text.Length > 0)
            {
                SetInput(sheet, at.Row, at.Col, "'" + text);
            }
        }, new Place(sheet, Area.Of(at.Row, at.Col)));
    }

    /// <summary>Typed into the cell, this is a text and nothing else: no number, no day, no formula.</summary>
    private bool StaysText(Sheet sheet, CellPos at, string text) => text.Length == 0 || !IsFormula(text) && text[0] != '\''
        && (NumberFormat.For(Book.Styles[sheet.StyleAt(at.Row, at.Col)].Format).IsText || InputParser.Parse(text, Book.Culture, Book.Date1904, Book.Now()) is { Quoted: false, Value.IsText: true });

    /// <summary>A word of this cell could be put right: nothing locks it, and it is not worked out by a pivot table. Asked for every cell that is drawn, so it does without an exception.</summary>
    public bool MayPutRight(Sheet sheet, CellPos at) => !(IsGuarded(sheet) && HasLocked(sheet, Area.Of(at.Row, at.Col))) && !sheet.Pivots.All.Any(p => p.Full.Contains(at.Row, at.Col));

    /// <summary>Puts one word of a cell right, if it still stands there.</summary>
    public bool PutRight(Sheet sheet, CellPos at, string text, int start, string word, string with)
    {
        if (sheet.Cells.Get(at.Row, at.Col) is not { Formula: null, Constant.IsText: true } cell || cell.Constant.Text != text || start + word.Length > text.Length || !text.AsSpan(start, word.Length).SequenceEqual(word))
        {
            return false;
        }
        WriteWords(sheet, at, text[..start] + with + text[(start + word.Length)..]);
        return true;
    }

    /// <summary>
    /// What would become of a text that has just been typed into a cell if its slips were put right; null when nothing should be. Whatever is more than a plain text is left alone: a number, a
    /// day, a formula, something a rule of the cell has let in, and what has become a text only by the sign before it.
    /// </summary>
    /// <param name="sheet">The sheet.</param>
    /// <param name="at">The cell, with the text in it.</param>
    /// <param name="typed">What was typed.</param>
    /// <param name="before">What stood there before.</param>
    /// <param name="rules">What is put right.</param>
    public CorrectedText? CorrectionFor(Sheet sheet, CellPos at, string typed, string before, AutoCorrect rules)
    {
        at = Owner(sheet, at);
        if (typed.Length == 0 || typed[0] is '=' or '+' or '-' or '@' or '\'' || sheet.Cells.Get(at.Row, at.Col) is not { Formula: null, Constant.IsText: true } cell || cell.Constant.Text != typed
            || sheet.Checks.At(at.Row, at.Col) is not null || rules.Of(typed, before) is not { } corrected)
        {
            return null;
        }
        if (!StaysText(sheet, at, corrected.Text) || corrected.Text[0] is '+' or '-' or '@')
        {
            // "jaunár 5" is a text, "január 5" a day: the user has to say that himself.
            return null;
        }
        if (Book.TableAt(sheet, at.Row, at.Col) is { } t)
        {
            // Under a list "Összesne" has made another row of it; "Összesen" would have been its end.
            var isEnd = at.Row == t.Area.Row2 && Closing.Contains(corrected.Text.Trim().TrimEnd(':', '.'));
            // Two columns of a table cannot have the same name: it would become "Összeg2".
            var isTaken = t.HeaderRows > 0 && at.Row == t.Area.Row1 && t.Columns.Contains(corrected.Text, StringComparer.OrdinalIgnoreCase);
            return isEnd || isTaken ? null : corrected;
        }
        return corrected;
    }

    /// <summary>Puts right by itself what has just been typed: a step of its own, so that taking it back leaves what was typed.</summary>
    /// <param name="sheet">The sheet.</param>
    /// <param name="at">The cell.</param>
    /// <param name="areas">The cells it was typed into with one press; null for the one.</param>
    /// <param name="corrected">What is to stand there.</param>
    public void CorrectTyped(Sheet sheet, CellPos at, IReadOnlyList<Area>? areas, string corrected) => Book.History.Run(AutoCorrectStep, () =>
    {
        if (areas is null)
        {
            SetInput(sheet, at.Row, at.Col, corrected);
        }
        else
        {
            SetInputs(sheet, areas, at, corrected);
        }
    }, new Place(sheet, areas is null ? Area.Of(at.Row, at.Col) : areas[^1]));

    /// <summary>The same for a note.</summary>
    public void CorrectNote(Sheet sheet, CellPos at, string corrected) =>
        Book.History.Run(AutoCorrectStep, () => SetNote(sheet, at, corrected), new Place(sheet, Area.Of(at.Row, at.Col)));
}
