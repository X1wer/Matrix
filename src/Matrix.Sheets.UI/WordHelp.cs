// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using WordSpot = Matrix.Sheets.UI.Grid.WordSpot;

namespace Matrix.Sheets.UI;

/// <summary>Tells the boxes of a workbook which of their words look wrong, and opens the menu for one of them.</summary>
public sealed class WordHelp : IWordHelp, IDisposable
{
    private readonly WorkbookViewModel _book;
    private readonly Func<string, bool> _takes;

    /// <param name="book">The workbook.</param>
    /// <param name="takes">Whether a text consists of words at all; it is never asked about an empty one.</param>
    internal WordHelp(WorkbookViewModel book, Func<string, bool> takes)
    {
        (_book, _takes) = (book, takes);
        book.Shell.Host.Words.Learned += Tell;
    }

    /// <summary>It is for the boxes one types into a cell with: when nobody is typing, the one above the sheet only shows what is in the cell.</summary>
    internal bool IsOfCell { get; init; }

    public event Action? Changed;

    /// <summary>Whoever shows words looks at them again.</summary>
    internal void Tell() => Changed?.Invoke();

    /// <summary>Line by line: while somebody writes a long note, only the line he is in is looked at anew.</summary>
    public IReadOnlyList<(int Start, int Length)>? Wrong(object who, string text)
    {
        if (text.Length == 0 || !_book.MarksWords || !_takes(text))
        {
            _book.AskAbout(who, []);
            return [];
        }
        List<(int, int)> all = [];
        List<string> unknown = [];
        for (var from = 0; from <= text.Length;)
        {
            var end = text.IndexOf('\n', from);
            end = end < 0 ? text.Length : end;
            if (end > from)
            {
                var line = text[from..end].TrimEnd('\r');
                all.AddRange(_book.WrongIn(line, out var isKnown).Select(w => (w.Start + from, w.Length)));
                if (!isKnown)
                {
                    unknown.Add(line);
                }
            }
            from = end + 1;
        }
        _book.AskAbout(who, unknown);
        return unknown.Count > 0 ? null : all;
    }

    public bool PutRight(string text, int start, string word, string with)
    {
        if (!IsOfCell || _book.SheetView.Grid.Editor.Session is not null)
        {
            return false;
        }
        var at = _book.Place.Active;
        if (_book.Sheet.Cells.Get(at.Row, at.Col) is { Formula: null, Constant: { IsText: true, Text: var cell } } && text.EndsWith(cell, StringComparison.Ordinal) && start >= text.Length - cell.Length)
        {
            // Before it there may be the sign that makes a text of it.
            _book.PutRight(_book.Sheet, new WordSpot(at, cell, start - (text.Length - cell.Length), word), with);
        }
        return true;
    }

    public void OpenMenu(TextBox box, string word, Rect? at, Action<string> replace)
    {
        var menu = new ContextMenu();
        Ribbon.Fill(menu, Ribbon.WordItems(_book, word, replace));
        if (at is { } place)
        {
            menu.PlacementRectangle = place;
        }
        // The boxes have none, so that nothing else opens: this one is only there for the word.
        menu.Closed += (_, _) =>
        {
            if (!IsOfCell || _book.SheetView.Grid.Editor.Session is not null)
            {
                box.Focus();
            }
            else
            {
                _book.SheetView.FocusSheet();
            }
        };
        WorkbookView.Open(menu, box, at is null ? PlacementMode.MousePoint : PlacementMode.Bottom);
    }

    public void Dispose() => _book.Shell.Host.Words.Learned -= Tell;
}
