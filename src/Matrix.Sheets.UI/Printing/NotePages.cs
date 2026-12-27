// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI.Grid;

namespace Matrix.Sheets.UI.Printing;

/// <summary>The notes of a sheet in a list, on pages of their own after it: the cell on the left, what is written there on the right.</summary>
internal sealed class NotePages
{
    private const double Size = 11 * TextMaker.Point, Space = 10, Beside = 70;

    private readonly CultureInfo _culture;
    private readonly Typeface _plain;
    private readonly Typeface _bold;
    private readonly List<List<(Point At, string Text, bool Bold)>> _pages = [];

    public NotePages(Sheet sheet, Size room)
    {
        _culture = sheet.Book.Culture;
        var family = FontNames.Family(sheet.Book.Styles[0].FontName);
        _plain = new Typeface(family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        _bold = new Typeface(family, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
        if (sheet.Notes.IsEmpty)
        {
            return;
        }
        var line = Make("Ég", false).Height;
        var y = 0.0;
        List<(Point, string, bool)> page = [];
        _pages.Add(page);
        void Write(double x, string text, bool bold) => page.Add((new Point(x, y), text, bold));
        void Down(double by)
        {
            y += by;
            if (y + line > room.Height + 0.01)
            {
                _pages.Add(page = []);
                y = 0;
            }
        }
        Write(0, Loc.F("Print_NotesTitle", sheet.Name), true);
        Down(line + Space);
        var isFirst = true;
        foreach (var note in sheet.Notes.All)
        {
            if (!isFirst)
            {
                Down(line + Space);
            }
            isFirst = false;
            Write(0, note.At.ToString(), true);
            var began = false;
            foreach (var text in Lines(note.AllText, Math.Max(40, room.Width - Beside)))
            {
                if (_pages.Count > SheetPages.MostPages)
                {
                    return;
                }
                if (began)
                {
                    Down(line);
                }
                began = true;
                Write(Beside, text, false);
            }
        }
        if (page.Count == 0)
        {
            _pages.RemoveAt(_pages.Count - 1);
        }
    }

    public int Count => _pages.Count;

    public void Draw(DrawingContext dc, int number, Point at)
    {
        foreach (var (p, text, bold) in _pages[number])
        {
            dc.DrawText(Make(text, bold), new Point(at.X + p.X, at.Y + p.Y));
        }
    }

    private FormattedText Make(string text, bool bold) => new(text, _culture, FlowDirection.LeftToRight, bold ? _bold : _plain, Size, Brushes.Black, 1);

    /// <summary>The text in lines of this width, so that a long note can go on on the next page.</summary>
    private IEnumerable<string> Lines(string text, double width)
    {
        foreach (var paragraph in text.ReplaceLineEndings("\n").Split('\n'))
        {
            var all = paragraph.Replace('\t', ' ');
            // A line has about as many letters as the one before it: there is no need to measure thousands of them for each.
            for (int at = 0, about = 200; ; )
            {
                // As much of it as fits: first by halving, then back to the end of a word.
                var most = Math.Min(all.Length - at, about);
                while (most < all.Length - at && most < 4000 && Make(all.Substring(at, most), false).WidthIncludingTrailingWhitespace <= width)
                {
                    most = Math.Min(all.Length - at, most * 2);
                }
                var rest = all.Substring(at, most);
                var fits = 0;
                var isLast = at + most == all.Length;
                if (Make(rest[..most], false).WidthIncludingTrailingWhitespace <= width)
                {
                    fits = most;
                }
                else
                {
                    for (int lo = 1, hi = most; lo <= hi;)
                    {
                        var middle = (lo + hi) / 2;
                        if (Make(rest[..middle], false).WidthIncludingTrailingWhitespace <= width)
                        {
                            (fits, lo) = (middle, middle + 1);
                        }
                        else
                        {
                            hi = middle - 1;
                        }
                    }
                }
                if (fits >= rest.Length && isLast)
                {
                    yield return rest;
                    break;
                }
                fits = Math.Max(1, fits);
                var word = rest.LastIndexOf(' ', Math.Min(fits, rest.Length - 1));
                var cut = word > 0 ? word : fits > 1 && fits < rest.Length && char.IsLowSurrogate(rest[fits]) ? fits - 1 : fits;
                yield return rest[..cut];
                about = Math.Clamp((cut * 5 / 4) + 20, 40, 4000);
                for (at += cut; at < all.Length && all[at] == ' '; at++)
                {
                }
                if (at >= all.Length)
                {
                    break;
                }
            }
        }
    }
}
