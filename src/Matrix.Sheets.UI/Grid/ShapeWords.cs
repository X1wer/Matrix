// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.TextFormatting;
using Matrix.Sheets.Model;
using Matrix.Sheets.Shapes;

namespace Matrix.Sheets.UI.Grid;

/// <summary>The words of a shape, laid out line by line in a room of a certain size.</summary>
internal sealed class ShapeWords
{
    /// <summary>More lines than this nobody reads on a shape.</summary>
    private const int MostLines = 3000;

    private readonly record struct Placed(DrawingGroup Drawing, double X, double Y, double Height);

    private readonly List<Placed> _lines = [];

    /// <param name="text">What stands there and how.</param>
    /// <param name="cellText">Words of a cell that take its place.</param>
    /// <param name="room">The room inside the edges.</param>
    /// <param name="zoom">The enlargement.</param>
    /// <param name="texts">Finds letters.</param>
    /// <param name="brush">Gives the brush for letters.</param>
    /// <param name="plain">Gives the brush for a colour.</param>
    public ShapeWords(ShapeText text, string? cellText, Size room, double zoom, TextMaker texts, Func<ShapeRun, Brush> brush, Func<Ink, Brush> plain)
    {
        // A file may claim any size; Windows lays out no longer lines than some millions of points.
        room = new Size(Math.Clamp(room.Width, 0, ShapePainter.Most), Math.Clamp(room.Height, 0, ShapePainter.Most));
        var by = TextMaker.Point * zoom;
        var columns = Math.Max(1, text.Columns);
        var gap = text.ColumnGap * by;
        var width = columns > 1 ? Math.Max(1, (room.Width - (gap * (columns - 1))) / columns) : room.Width;
        var paragraphs = text.Paragraphs;
        if (cellText is not null)
        {
            var first = paragraphs.FirstOrDefault();
            var look = first?.Runs.FirstOrDefault() ?? first?.End ?? new ShapeRun("", 11, false, false, Underline.None, false, new Ink(Rgb.Black), "Calibri", Raise.None);
            paragraphs = [(first ?? new ShapeParagraph([], TextSide.Left) { End = look }) with { Runs = [look with { Text = cellText.ReplaceLineEndings("\n") }] }];
        }
        if (text.Stacked)
        {
            Stack(paragraphs, room, by, text, texts, brush);
            IsEmpty = _lines.Count == 0;
            return;
        }
        var all = new List<(double X, double Width)>();
        using var formatter = TextFormatter.Create();
        double y = 0;
        foreach (var p in paragraphs)
        {
            if (all.Count > MostLines)
            {
                break;
            }
            Paragraph(p, ReferenceEquals(p, paragraphs[0]));
        }
        Height = y;
        IsEmpty = _lines.Count == 0;
        // Everything stands together at the top, in the middle or at the bottom; what is too high looks out on the other side. Lines
        // that are left out because they do not fit do not count (measured), but the first one is always there.
        var high = Height;
        if (text.Clips && columns == 1 && Height > room.Height + 0.5)
        {
            high = _lines.TakeWhile((l, i) => i == 0 || l.Y + l.Height <= room.Height + 0.5).Select(l => l.Y + l.Height).LastOrDefault();
        }
        var down = text.Anchor switch { VAlign.Center => (room.Height - high) / 2, VAlign.Bottom => room.Height - high, _ => 0 };
        var side = 0.0;
        if (text.Centered || !text.Wraps)
        {
            Width = all.Select(l => l.X + l.Width).DefaultIfEmpty(0).Max();
            side = text.Centered ? (room.Width - Width) / 2 : 0;
        }
        for (var i = 0; i < _lines.Count; i++)
        {
            _lines[i] = _lines[i] with { X = _lines[i].X + side, Y = _lines[i].Y + down };
            if (text.Backwards)
            {
                // Mongolian words are turned like others, but their lines follow each other from left to right.
                _lines[i] = _lines[i] with { Y = room.Height - _lines[i].Y - _lines[i].Height };
            }
        }

        void Paragraph(ShapeParagraph p, bool isFirst)
        {
            var content = string.Concat(p.Runs.Select(r => r.Text));
            var letters = new List<LetterPart>();
            var at = 0;
            LetterPart Letters(ShapeRun r, int start, string t) => new(start, t.Length, texts.Face(r.Font, r.Bold, r.Italic), Em(r.Size * text.Scale * by), brush(r), LinesOf(r), r.Raise);
            foreach (var r in p.Runs)
            {
                letters.Add(Letters(r, at, r.Text));
                at += r.Text.Length;
            }
            var usual = Letters(p.Runs.Count > 0 ? p.Runs[0] with { Raise = Raise.None } : p.End, 0, "");
            var source = new RaisedText.Source(content, letters, usual, CultureInfo.CurrentUICulture, texts.PixelsPerDip);
            double margin = p.Margin * by, indent = p.Bullet.Length > 0 ? 0 : p.Indent * by;
            var usualHeight = usual.Face.FontFamily.LineSpacing * usual.Size;
            double Room(double v) => v < 0 ? -v * usualHeight : v * by;
            y += isFirst ? 0 : Room(p.Before);
            var side = p.Side;
            TextLineBreak? before = null;
            for (var i = 0; i <= content.Length && all.Count <= MostLines;)
            {
                var isBegin = i == 0;
                var left = Math.Max(0, margin + (isBegin ? indent : 0));
                var room2 = Math.Max(1, width - left);
                var paragraph = new RaisedText.Paragraph(source.Usual, side == TextSide.Justify && text.Wraps ? TextAlignment.Justify : TextAlignment.Left, text.Wraps ? TextWrapping.Wrap : TextWrapping.NoWrap);
                using var line = formatter.FormatLine(source, i, text.Wraps ? room2 : 0, paragraph, before);
                var high = line.Height;
                var height = p.Line < 0 ? -p.Line * by : high * Math.Max(0.1, p.Line - text.LineCut);
                var x = left + (side switch { TextSide.Center => (room2 - line.Width) / 2, TextSide.Right => room2 - line.Width, _ => 0 });
                var column = columns > 1 && all.Count > 0 ? ColumnFor(height) : (int?)null;
                var drawing = new DrawingGroup();
                using (var dc = drawing.Open())
                {
                    // Of the additional room between lines further apart, so much lies above the letters as they rise above the line (measured).
                    var above = p.Line < 0 ? (height - high) * line.Baseline / high : line.Baseline * ((height / high) - 1);
                    line.Draw(dc, new Point(0, above), InvertAxes.None);
                    if (isBegin && p.Bullet.Length > 0 && content.Length > 0)
                    {
                        var mark = p.Runs[0] with { Font = p.BulletFont is { Length: > 0 } f && f[0] != '+' ? f : p.Runs[0].Font, Underline = Underline.None, Strike = false, Raise = Raise.None };
                        var bullet = new FormattedText(p.Bullet, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, texts.Face(mark.Font, mark.Bold, mark.Italic), Em(mark.Size * p.BulletSize * text.Scale * by), p.BulletInk is { } own ? plain(own) : brush(mark), texts.PixelsPerDip);
                        dc.DrawText(bullet, new Point((p.Indent * by) - (x - left), above + line.Baseline - bullet.Baseline));
                    }
                }
                drawing.Freeze();
                all.Add((x, line.Width));
                _lines.Add(new Placed(drawing, x + (_column * (width + gap)), y - _columnTop, height));
                y += height;
                before = line.GetTextLineBreak();
                if (line.Length == 0)
                {
                    break;
                }
                i += line.Length;
            }
            y += Room(p.After);
        }

        int ColumnFor(double height)
        {
            if (y - _columnTop + height > room.Height + 0.01 && _column < columns - 1)
            {
                (_column, _columnTop) = (_column + 1, y);
            }
            return _column;
        }
    }

    /// <summary>Windows draws no letters larger than some 35 thousand points, whatever a file says.</summary>
    private static double Em(double size) => Math.Clamp(size, 0.5, 30_000);

    /// <summary>Letters below each other; a word that does not fit goes on in the next column.</summary>
    private void Stack(IReadOnlyList<ShapeParagraph> paragraphs, Size room, double by, ShapeText text, TextMaker texts, Func<ShapeRun, Brush> brush)
    {
        double x = 0, y = 0, wide = 0;
        foreach (var run in paragraphs.SelectMany(p => p.Runs.Append(p.End with { Text = "\n" })))
        {
            foreach (var letter in run.Text.EnumerateRunes())
            {
                if (_lines.Count > MostLines)
                {
                    return;
                }
                var sign = new FormattedText(letter.ToString(), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, texts.Face(run.Font, run.Bold, run.Italic), Em(run.Size * text.Scale * by), brush(run), texts.PixelsPerDip);
                var height = sign.Height * 1.15;
                wide = Math.Max(wide, run.Size * text.Scale * by * 1.95);
                if (letter.Value is '\n' or ' ' || y > 0 && y + height > room.Height)
                {
                    (x, y) = y > 0 ? (x + wide, 0) : (x, 0);
                }
                if (System.Text.Rune.IsWhiteSpace(letter))
                {
                    continue;
                }
                var drawing = new DrawingGroup();
                using (var dc = drawing.Open())
                {
                    dc.DrawText(sign, default);
                }
                drawing.Freeze();
                var at = x + ((run.Size * text.Scale * by * 1.4) - sign.Width) / 2;
                _lines.Add(new Placed(drawing, text.Backwards ? room.Width - at - sign.Width : at, y, sign.Height));
                y += height;
            }
        }
    }

    private int _column;
    private double _columnTop;

    public double Height { get; }

    public double Width { get; }

    public bool IsEmpty { get; }

    /// <param name="dc">Where to.</param>
    /// <param name="at">The corner of the room.</param>
    /// <param name="top">Lines that begin above this are left out,</param>
    /// <param name="bottom">and those that end below this.</param>
    public void Draw(DrawingContext dc, Point at, double top, double bottom)
    {
        for (var i = 0; i < _lines.Count; i++)
        {
            var l = _lines[i];
            // Something is always to be seen, also in a box that is too small for a single line.
            if (i > 0 && (l.Y < top - 0.5 || l.Y + l.Height > bottom + 0.5))
            {
                continue;
            }
            dc.PushTransform(new TranslateTransform(at.X + l.X, at.Y + l.Y));
            dc.DrawDrawing(l.Drawing);
            dc.Pop();
        }
    }

    private static TextDecorationCollection? LinesOf(ShapeRun r)
    {
        if (r.Underline == Underline.None && !r.Strike)
        {
            return null;
        }
        var all = new TextDecorationCollection();
        if (r.Underline != Underline.None)
        {
            all.Add(TextDecorations.Underline);
        }
        if (r.Underline == Underline.Double)
        {
            all.Add(new TextDecoration { Location = TextDecorationLocation.Underline, PenOffset = 0.12, PenOffsetUnit = TextDecorationUnit.FontRenderingEmSize });
        }
        if (r.Strike)
        {
            all.Add(TextDecorations.Strikethrough);
        }
        all.Freeze();
        return all;
    }
}
