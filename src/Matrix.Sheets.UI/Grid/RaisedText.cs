// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.TextFormatting;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.UI.Grid;

/// <summary>A part of a text with a look of its own, ready to be drawn.</summary>
public sealed record LetterPart(int Start, int Length, Typeface Face, double Size, Brush Brush, TextDecorationCollection? Lines, Raise Raise);

/// <summary>
/// A text with letters above or below its line (m², H₂O), which the ordinary <see cref="FormattedText"/> has no way for. It is laid out once and then drawn
/// wherever it is wanted.
/// </summary>
public sealed class RaisedText
{
    /// <summary>As large as the others, a raised letter would run into the line above.</summary>
    public const double Share = 0.66;

    /// <summary>How much higher a row gets by them; measured with Excel (15 points become 16.5 and 18).</summary>
    public const double RoomAbove = 1.1, RoomBelow = 1.2;

    /// <summary>How far they are moved, in parts of the size of the letters beside them.</summary>
    private const double Up = 0.34, Down = 0.16;

    private readonly DrawingGroup _picture = new();
    private readonly double _down;
    private readonly Source _source;
    private readonly Paragraph _paragraph;
    private readonly double _width;

    /// <param name="text">The text.</param>
    /// <param name="parts">Its parts, one after the other.</param>
    /// <param name="usual">How letters look of which nothing is said.</param>
    /// <param name="width">Where lines end; null when there is no end.</param>
    /// <param name="align">How the lines stand in that width.</param>
    /// <param name="culture">The language.</param>
    /// <param name="pixelsPerDip">How fine the screen is.</param>
    public RaisedText(string text, IReadOnlyList<LetterPart> parts, LetterPart usual, double? width, TextAlignment align, CultureInfo culture, double pixelsPerDip)
    {
        _source = new Source(text, parts, usual, culture, pixelsPerDip);
        _paragraph = new Paragraph(_source.Usual, width is null ? TextAlignment.Left : align, width is null ? TextWrapping.NoWrap : TextWrapping.Wrap);
        _width = width ?? 0;
        using var dc = _picture.Open();
        double? baseline = null;
        Lay((line, _, top) =>
        {
            line.Draw(dc, new Point(0, top), InvertAxes.None);
            Width = Math.Max(Width, line.Width);
            FullWidth = Math.Max(FullWidth, line.WidthIncludingTrailingWhitespace);
            Height += line.Height;
            baseline ??= line.Baseline;
        });
        // Where nothing stands on the line itself, they are still above or below the place where it would be.
        _down = Math.Max(0, (usual.Face.FontFamily.Baseline * usual.Size) - (baseline ?? 0));
        Height = Math.Max(Height + _down, usual.Face.FontFamily.LineSpacing * usual.Size);
    }

    /// <summary>Goes through the lines: each with its first letter and its top.</summary>
    private void Lay(Action<TextLine, int, double> act)
    {
        using var formatter = TextFormatter.Create();
        TextLineBreak? before = null;
        var top = 0.0;
        for (var at = 0; at <= _source.Length;)
        {
            using var line = formatter.FormatLine(_source, at, _width, _paragraph, before);
            act(line, at, top);
            top += line.Height;
            before = line.GetTextLineBreak();
            if (line.Length == 0)
            {
                break;
            }
            at += line.Length;
        }
    }

    /// <summary>Where some of the letters are, line by line.</summary>
    public List<Rect> PlacesOf(int start, int length)
    {
        var all = new List<Rect>();
        Lay((line, at, top) =>
        {
            int from = Math.Max(start, at), to = Math.Min(start + length, at + line.Length);
            if (to > from)
            {
                var r = line.GetTextBounds(from, to - from).Select(b => b.Rectangle).Aggregate(Rect.Union);
                all.Add(new Rect(r.Left, top + _down, r.Width, line.Height));
            }
        });
        return all;
    }

    public double Width { get; private set; }

    /// <summary>With the spaces at the end.</summary>
    public double FullWidth { get; private set; }

    public double Height { get; private set; }

    public void Draw(DrawingContext dc, Point at)
    {
        dc.PushTransform(new TranslateTransform(at.X, at.Y + _down));
        dc.DrawDrawing(_picture);
        dc.Pop();
    }

    internal sealed class Source : System.Windows.Media.TextFormatting.TextSource
    {
        private readonly string _text;
        private readonly List<(int Start, int End, Letter Look)> _parts;
        private readonly CultureInfo _culture;

        public Source(string text, IReadOnlyList<LetterPart> parts, LetterPart usual, CultureInfo culture, double pixelsPerDip)
        {
            (_text, _culture, PixelsPerDip) = (text, culture, pixelsPerDip);
            _parts = [.. parts.Select(p => (p.Start, p.Start + p.Length, new Letter(p, culture, pixelsPerDip)))];
            Usual = new Letter(usual with { Raise = Raise.None }, culture, pixelsPerDip);
        }

        public Letter Usual { get; }

        public int Length => _text.Length;

        public override TextRun GetTextRun(int textSourceCharacterIndex)
        {
            var i = textSourceCharacterIndex;
            if (i >= _text.Length)
            {
                return new TextEndOfParagraph(1, Usual);
            }
            if (_text[i] == '\n')
            {
                return new TextEndOfLine(1, Usual);
            }
            var part = _parts.Find(p => i >= p.Start && i < p.End);
            var end = part.Look is null ? _parts.Where(p => p.Start > i).Select(p => p.Start).DefaultIfEmpty(_text.Length).Min() : Math.Min(part.End, _text.Length);
            var line = _text.IndexOf('\n', i, end - i);
            return new TextCharacters(_text, i, (line < 0 ? end : line) - i, part.Look ?? Usual);
        }

        public override TextSpan<CultureSpecificCharacterBufferRange> GetPrecedingText(int textSourceCharacterIndexLimit) =>
            new(0, new CultureSpecificCharacterBufferRange(_culture, CharacterBufferRange.Empty));

        public override int GetTextEffectCharacterIndexFromTextSourceCharacterIndex(int textSourceCharacterIndex) => textSourceCharacterIndex;
    }

    internal sealed class Letter : TextRunProperties
    {
        private readonly LetterPart _part;
        private readonly CultureInfo _culture;

        public Letter(LetterPart part, CultureInfo culture, double pixelsPerDip) => (_part, _culture, PixelsPerDip) = (part, culture, pixelsPerDip);

        public override Typeface Typeface => _part.Face;

        public override double FontRenderingEmSize => _part.Raise == Raise.None ? _part.Size : Math.Max(1, _part.Size * Share);

        public override double FontHintingEmSize => FontRenderingEmSize;

        public override TextDecorationCollection? TextDecorations => _part.Lines;

        public override Brush ForegroundBrush => _part.Brush;

        public override Brush? BackgroundBrush => null;

        public override CultureInfo CultureInfo => _culture;

        /// <summary>The way WPF raises letters puts them far above the others, and the lines apart; Excel moves them by a third of their size.</summary>
        public override TextEffectCollection? TextEffects => _part.Raise == Raise.None ? null : [new TextEffect(new TranslateTransform(0, _part.Size * (_part.Raise == Raise.Super ? -Up : Down)), null, null, _part.Start, _part.Length)];
    }

    internal sealed class Paragraph(TextRunProperties usual, TextAlignment align, TextWrapping wrapping) : TextParagraphProperties
    {
        public override FlowDirection FlowDirection => FlowDirection.LeftToRight;

        public override TextAlignment TextAlignment => align;

        public override double LineHeight => 0;

        public override bool FirstLineInParagraph => false;

        public override TextRunProperties DefaultTextRunProperties => usual;

        public override TextWrapping TextWrapping => wrapping;

        public override TextMarkerProperties? TextMarkerProperties => null;

        public override double Indent => 0;
    }
}
