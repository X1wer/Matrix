// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Media;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.UI.Grid;

/// <summary>A word of a cell that looks wrong.</summary>
/// <param name="At">The cell.</param>
/// <param name="Text">All of its text.</param>
/// <param name="Start">Where the word begins.</param>
/// <param name="Word">The word.</param>
public sealed record WordSpot(CellPos At, string Text, int Start, string Word);

/// <summary>
/// The lines under wrong words, on the screen only. Drawing never waits for the dictionary: a text it has not seen yet is asked about, and gets its line a moment later. Only what can be seen is asked about, so a list of a
/// million rows is as fast to go through as without them.
/// </summary>
public sealed partial class SheetGrid
{
    /// <summary>So long (in milliseconds) lines are laid out before the user has his turn again; what is left follows when he rests. With the usual few wrong words it is done long before that.</summary>
    private const double Share = 6;

    private bool _wordsDue;

    /// <summary>The texts of the last drawing that nothing was known about.</summary>
    private List<string> _unknownTexts = [];

    private readonly System.Windows.Threading.DispatcherTimer _rest = new() { Interval = TimeSpan.FromMilliseconds(60) };

    /// <summary>The texts of the last drawing with their lines, and what they were drawn with: where nothing has changed, the lines are the same.</summary>
    private (List<PlacedText> Texts, CellPainter Painter, double Zoom)? _drawnTexts;

    /// <summary>Some of the lines are still to come.</summary>
    private bool _isResting;

    /// <summary>How often the lines have been drawn (for tests).</summary>
    internal int WordsDrawn { get; private set; }

    /// <summary>The words with a line, and where they are.</summary>
    private readonly List<(WordSpot Spot, Rect Place)> _spots = [];

    /// <summary>The words that have a line at the moment (for tests as well).</summary>
    public IReadOnlyList<WordSpot> Lined => [.. _spots.Select(s => s.Spot).Distinct()];

    /// <summary>Where such a word is on this element.</summary>
    public Rect PlaceOf(WordSpot spot) => _spots.First(s => s.Spot == spot).Place;

    /// <summary>More is known about the words, or others count as wrong now: the cells themselves need not be drawn again.</summary>
    internal void RedrawWords()
    {
        _wordsDue = true;
        RenderSoon();
    }

    /// <summary>The dictionary has something new to say. That is often about what somebody is typing just now, and none of the sheet's business.</summary>
    private void OnLearned()
    {
        if (_unknownTexts.Count > 0 && _vm!.IsAnyKnown(_unknownTexts))
        {
            RedrawWords();
        }
    }

    private void DrawWords(DrawingContext dc)
    {
        _spots.Clear();
        _rest.Stop();
        _isResting = false;
        WordsDrawn++;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var vm = _vm!;
        List<string> unknown = [];
        if (Sheet.IsWorksheet && (vm.MarksWords || vm.HasJustCorrected))
        {
            // The cell that is typed into shows what is being typed.
            var typed = _editor.Session is { } s && s.Sheet == Sheet ? new CellPos(s.Row, s.Col) : (CellPos?)null;
            var same = _drawnTexts is var (texts, painter, zoom) && texts != _drawer.Texts && painter == Painter && zoom == CellZoom ? texts.Where(t => t.Marks is not null).DistinctBy(KeyOf).ToDictionary(KeyOf) : [];
            foreach (var placed in _drawer.Texts)
            {
                var at = new CellPos(placed.Row, placed.Col);
                if (at == typed || Sheet.Cells.Get(at.Row, at.Col) is not { Formula: null, Constant: { IsText: true, Text: var text } })
                {
                    continue;
                }
                var wrong = vm.WrongIn(text, out var isKnown);
                if (!isKnown)
                {
                    unknown.Add(text);
                }
                else if (vm.MarksWords)
                {
                    vm.Saw(Sheet, text, wrong.Count);
                }
                var corrected = vm.JustCorrected(Sheet, at.Row, at.Col);
                if (wrong.Count == 0 && corrected is null || placed.Text.Text.Text.Length != text.Length)
                {
                    // Where the lengths differ, the format of the cell shows something else than what was typed.
                    continue;
                }
                var words = new List<WordMark>();
                if (wrong.Count > 0 && !vm.LooksForeign && vm.Editor.MayPutRight(Sheet, at))
                {
                    words.AddRange(wrong.Select(w => new WordMark(w.Start, w.Length)));
                }
                if (corrected is not null)
                {
                    words.AddRange(corrected.Select(c => new WordMark(c.Start, c.To.Length, true)));
                }
                if (words.Count == 0)
                {
                    continue;
                }
                if (placed.Marks is null && same.TryGetValue(KeyOf(placed), out var last) && last.Cell == placed.Cell && last.Clip == placed.Clip && last.Text.Cell == placed.Text.Cell && last.Style == placed.Style)
                {
                    placed.Marks = last.Marks;
                }
                if (placed.Marks is null || !placed.Marks.Words.SequenceEqual(words))
                {
                    if (clock.Elapsed.TotalMilliseconds > Share)
                    {
                        _isResting = true;
                        continue;
                    }
                    placed.Marks = Painter.MarkWords(placed.Text, placed.Style, placed.Cell, placed.Clip, CellZoom, words);
                }
                dc.PushClip(new RectangleGeometry(placed.Pane.Clip));
                dc.DrawDrawing(placed.Marks.Picture);
                dc.Pop();
                for (var i = 0; i < words.Count; i++)
                {
                    if (!words[i].IsRight && Rect.Intersect(placed.Marks.Places[i], placed.Pane.Clip) is { IsEmpty: false } seen)
                    {
                        _spots.Add((new WordSpot(at, text, words[i].Start, text.Substring(words[i].Start, words[i].Length)), seen));
                    }
                }
            }
            if (vm.LooksForeign && _spots.Count > 0)
            {
                // The last texts have shown that it is another language: the lines drawn before that go again.
                RedrawWords();
            }
        }
        _drawnTexts = (_drawer.Texts, Painter, CellZoom);
        _unknownTexts = unknown;
        vm.AskAbout(this, unknown);
        if (_isResting)
        {
            // What is laid out already is only drawn next time, so every turn gets further. While somebody scrolls, the turns wait.
            _rest.Start();
        }
    }

    private static (int Row, int Col, Rect Pane) KeyOf(PlacedText t) => (t.Row, t.Col, t.Pane.Clip);

    /// <summary>The wrong word at a point of this element: the one under it, or else the first one of the cell there.</summary>
    internal WordSpot? WordAt(Point p)
    {
        foreach (var (spot, place) in _spots)
        {
            if (place.Contains(p))
            {
                return spot;
            }
        }
        return PartAt(p) is { Kind: PartKind.Cell } key ? _vm!.FirstWrong(new CellPos(key.Row, key.Col)) : null;
    }
}
