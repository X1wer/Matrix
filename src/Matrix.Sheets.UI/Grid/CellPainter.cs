// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Media;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.UI.Grid;

/// <summary>What a cell shows.</summary>
public readonly record struct CellText(string Text, HAlign Align, bool IsNumber, Rgb? Color = null, int FillAt = -1, char FillChar = ' ', RichText? Rich = null)
{
    public bool IsEmpty => Text.Length == 0;
}

/// <summary>A text ready to be drawn, and how wide it is.</summary>
public sealed record ReadyText(CellText Cell, FormattedText Text, double Width, bool Wraps)
{
    /// <summary>The same text with letters above or below its line, when it has any: then this is what is drawn.</summary>
    public RaisedText? Raised { get; init; }

    public double Height => Raised?.Height ?? Text.Height;

    internal double LetterWidth => Raised?.Width ?? Text.Width;

    internal double FullWidth => Raised?.FullWidth ?? Text.WidthIncludingTrailingWhitespace;

    /// <summary>Where some of its letters are when it is drawn at a point: a rectangle for each line they are in.</summary>
    internal List<Rect> PlacesOf(int start, int length, Point at)
    {
        if (Raised is { } raised)
        {
            return [.. raised.PlacesOf(start, length).Select(r => Rect.Offset(r, at.X, at.Y))];
        }
        if (Text.BuildHighlightGeometry(at, start, length) is not { } shape || shape.IsEmpty())
        {
            return [];
        }
        if (!Wraps)
        {
            return shape.Bounds is { Width: > 0 } all ? [all] : [];
        }
        return [.. shape.GetFlattenedPathGeometry().Figures.Select(f => new PathGeometry([f]).Bounds).Where(r => r is { IsEmpty: false, Width: > 0 })];
    }

    internal void Draw(DrawingContext dc, Point at)
    {
        if (Raised is { } raised)
        {
            raised.Draw(dc, at);
        }
        else
        {
            dc.DrawText(Text, at);
        }
    }
}

/// <summary>A word that gets a line; "IsRight": it was put right.</summary>
public readonly record struct WordMark(int Start, int Length, bool IsRight = false);

/// <summary>Draws the content of cells: on the screen and on paper alike.</summary>
public sealed class CellPainter(TextMaker text, Color paper, Color ink, bool adapt)
{
    public const double IndentWidth = 9;
    private const double Padding = 2.5;

    private readonly Dictionary<int, SolidColorBrush> _brushes = [];
    private readonly Dictionary<(Color, LineStyle, double), Pen?> _pens = [];

    public TextMaker Texts { get; } = text;

    /// <summary>For paper: no backgrounds, and everything written in black.</summary>
    public bool Plain { get; init; }

    /// <summary>For paper: what stands in place of errors.</summary>
    public Editing.ErrorsOnPaper InsteadOfErrors { get; init; }

    /// <summary>What a cell shows in place of its result; null for all that show what they always do. Only the window has this, paper never.</summary>
    public Func<Sheet, int, int, string?>? Instead { get; init; }

    /// <summary>The colour of what is shown instead.</summary>
    public Color InsteadInk { get; init; }

    /// <summary>Draws the charts of the sheet in the same colours.</summary>
    public ChartPainter Charts => field ??= new ChartPainter(Texts, paper, ink, adapt);

    /// <summary>Draws slicers and timelines in the same colours.</summary>
    public ShapePainter Shapes => field ??= new ShapePainter(Texts, paper, adapt);

    internal SlicerPainter Slicers => field ??= new SlicerPainter(Texts, paper, ink, adapt);

    // ---- Colours ----

    private static int Pack(Color c) => (c.R << 16) | (c.G << 8) | c.B;

    public static Color ToColor(Rgb c) => Color.FromRgb(c.R, c.G, c.B);

    public SolidColorBrush Brush(Color c)
    {
        if (!_brushes.TryGetValue(Pack(c), out var b))
        {
            _brushes[Pack(c)] = b = new SolidColorBrush(c);
            b.Freeze();
        }
        return b;
    }

    private static double Light(Color c) => new Rgb(Pack(c)).Light;

    public static double Contrast(Color a, Color b) => Rgb.Contrast(new Rgb(Pack(a)), new Rgb(Pack(b)));

    /// <summary>
    /// The cell's own background; null when it is the paper. White cells of a file are paper as well, and the pale stripes
    /// of a table become dark ones on a dark sheet.
    /// </summary>
    public Color? Fill(CellStyle s) => Plain || s.Fill is not { } f || adapt && f == Rgb.White ? null : ToColor(adapt && s.FillOfTable ? f.OnDark() : f);

    /// <summary>
    /// The colour of a text. Files are made for white paper: on a dark sheet a colour that could not be read is made
    /// lighter, and text without a colour of its own is black or white, whichever suits the cell's background.
    /// </summary>
    public Color Ink(Rgb? wanted, CellStyle s)
    {
        if (Plain)
        {
            return ink;
        }
        var back = Fill(s) ?? paper;
        if (wanted is not { } w)
        {
            return Fill(s) is null ? ink : !adapt ? Colors.Black : Light(back) > 0.3 ? Colors.Black : Colors.White;
        }
        var c = ToColor(w);
        // On the paper every text gets the contrast that is easy to read; inside a coloured cell the file's own choice counts more.
        // A text in the very colour of its cell is hidden on purpose.
        return !adapt || Contrast(c, back) >= (Fill(s) is null ? 4.5 : 3) || Fill(s) == c ? c : Readable(c, back);
    }

    /// <summary>The same colour, only as much lighter or darker as it takes to read it on a background, or to see a shape there.</summary>
    internal static Color Readable(Color c, Color back, double least = 4.5)
    {
        var target = Light(back) > 0.3 ? Colors.Black : Colors.White;
        for (var part = 0.2; part < 1; part += 0.1)
        {
            var mixed = Mix(c, target, part);
            if (Contrast(mixed, back) >= least)
            {
                return mixed;
            }
        }
        return target;
    }

    /// <summary>
    /// The style a cell with rules is drawn in. The white of a colour scale has to stay white beside the other colours,
    /// although white cells are taken for paper; and where the background comes from one rule and the colour of the text
    /// from another one, the text must still be readable (unless they are the same: that is how texts are hidden).
    /// </summary>
    public static CellStyle StyleOf(CellLook look)
    {
        var s = look.Style;
        if (look.Scaled && s.Fill == Rgb.White)
        {
            s = s with { Fill = new Rgb(0xFEFEFE) };
        }
        if (look.Mixed && s.Fill is { } fill && (s.Color is { } own ? ToColor(own) : Colors.Black) is var c && c != ToColor(fill) && Contrast(c, ToColor(fill)) < 3)
        {
            var better = Readable(c, ToColor(fill));
            s = s with { Color = new Rgb(Pack(better)) };
        }
        return s;
    }

    // ---- Texts ----

    /// <summary>What a cell shows, before anything is drawn. "width" is how many digits fit in it.</summary>
    public static CellText TextOf(Sheet sheet, int row, int col, CellStyle s, int width)
    {
        var v = sheet.ValueAt(row, col);
        if (v.IsEmpty || v.IsNumber && v.Number == 0 && !sheet.ShowZeros)
        {
            return new CellText("", s.HAlign, false);
        }
        var hu = sheet.Book.Culture.TwoLetterISOLanguageName == "hu";
        switch (v.Kind)
        {
            case ValueKind.Error:
                return new CellText(Errors.Name(v.Error, hu), s.HAlign == HAlign.General ? HAlign.Center : s.HAlign, false);
            case ValueKind.Bool:
                return new CellText(hu ? v.Bool ? "IGAZ" : "HAMIS" : v.Bool ? "TRUE" : "FALSE", s.HAlign == HAlign.General ? HAlign.Center : s.HAlign, false);
        }
        var f = NumberFormat.For(s.Format).Format(v, sheet.Book.Culture, sheet.Book.Date1904, Math.Clamp(width, 1, 255));
        var align = s.HAlign != HAlign.General ? s.HAlign : v.IsNumber && !NumberFormat.For(s.Format).IsText ? HAlign.Right : HAlign.Left;
        return new CellText(f.Text, align, v.IsNumber, f.Color, f.FillAt, f.FillChar, v.IsText && sheet.Cells.Get(row, col) is { Extra.Rich: not null } cell && f.Text == v.Text ? RichText.Of(sheet.Book.Styles, cell) : null);
    }

    public static bool Wraps(CellStyle s) => s.Wrap || s.HAlign is HAlign.Justify or HAlign.Distributed || s.VAlign is VAlign.Justify or VAlign.Distributed;

    /// <summary>Prepares the text of a cell of this width; null when it shows nothing.</summary>
    public ReadyText? Prepare(Sheet sheet, int row, int col, CellStyle s, double width, double zoom, double digit)
    {
        var inner = Math.Max(0, width - (2 * Padding * zoom) - (s.Indent * IndentWidth * zoom));
        if (Instead?.Invoke(sheet, row, col) is { } instead)
        {
            var back = Fill(s) ?? paper;
            var line = Texts.Make(instead.ReplaceLineEndings(" "), s, zoom, Brush(Contrast(InsteadInk, back) >= 4.5 ? InsteadInk : Readable(InsteadInk, back)), sheet.Book.Culture);
            return new ReadyText(new CellText(line.Text, HAlign.Left, false), line, line.WidthIncludingTrailingWhitespace + (2 * Padding * zoom) + (s.Indent * IndentWidth * zoom), false);
        }
        var cell = TextOf(sheet, row, col, s, (int)(inner / Math.Max(1, digit * zoom * s.FontSize / sheet.Book.Styles[0].FontSize)));
        if (InsteadOfErrors != Editing.ErrorsOnPaper.Shown && sheet.ValueAt(row, col).Kind == ValueKind.Error)
        {
            cell = cell with { Text = InsteadOfErrors switch { Editing.ErrorsOnPaper.Dash => "--", Editing.ErrorsOnPaper.NotAvailable => Model.Errors.Name(ErrorCode.NA, sheet.Book.Culture.TwoLetterISOLanguageName == "hu"), _ => "" } };
        }
        if (cell.IsEmpty)
        {
            return null;
        }
        var wraps = Wraps(s) && !cell.IsNumber;
        var brush = Brush(Ink(cell.Color ?? s.Color, s));
        var shown = wraps ? cell.Text : cell.Text.Replace("\r", "").Replace('\n', ' ');
        var ft = Texts.Make(shown, s, zoom, brush, sheet.Book.Culture);
        var rich = shown.Length == cell.Text.Length ? cell.Rich : null;
        Brush InkOf(Rgb? c) => c is null ? brush : Brush(Ink(c, s));
        if (rich is not null)
        {
            Texts.Dress(ft, rich, s, zoom, InkOf);
        }
        if (wraps)
        {
            ft.MaxTextWidth = Math.Max(4, inner);
            ft.TextAlignment = cell.Align switch { HAlign.Center or HAlign.CenterAcross or HAlign.Distributed => TextAlignment.Center, HAlign.Right => TextAlignment.Right, HAlign.Justify => TextAlignment.Justify, _ => TextAlignment.Left };
            return new ReadyText(cell, ft, inner, true) { Raised = Texts.Raised(shown, rich, s, zoom, InkOf, ft.MaxTextWidth, ft.TextAlignment, sheet.Book.Culture) };
        }
        if (!cell.IsNumber && Texts.Raised(shown, rich, s, zoom, InkOf, null, TextAlignment.Left, sheet.Book.Culture) is { } raised)
        {
            return new ReadyText(cell, ft, raised.FullWidth + (2 * Padding * zoom) + (s.Indent * IndentWidth * zoom), false) { Raised = raised };
        }
        if (ft.Width > inner && s.Rotation == 0)
        {
            if (sheet.ValueAt(row, col).Kind is ValueKind.Error or ValueKind.Bool)
            {
                // Stays inside its cell, and its beginning can be read.
                return new ReadyText(cell with { Align = HAlign.Left }, ft, width, false);
            }
            if (cell.IsNumber)
            {
                // A number that does not fit must not look like another number.
                var one = Texts.Make("#", s, zoom, brush, sheet.Book.Culture);
                var count = Math.Max(1, (int)(inner / Math.Max(1, one.Width)));
                ft = Texts.Make(new string('#', count), s, zoom, brush, sheet.Book.Culture);
                return new ReadyText(cell with { Text = ft.Text, FillAt = -1 }, ft, ft.Width, false);
            }
            if (s.Shrink && ft.Width > 0)
            {
                ft.SetFontSize(Math.Max(1, s.FontSize * TextMaker.Point * zoom * inner / ft.Width));
            }
        }
        return new ReadyText(cell, ft, ft.WidthIncludingTrailingWhitespace + (2 * Padding * zoom) + (s.Indent * IndentWidth * zoom), false);
    }

    /// <summary>Draws a prepared text into its cell; "clip" is larger than the cell when the text runs over its neighbours.</summary>
    public void Draw(DrawingContext dc, ReadyText t, CellStyle s, Rect cell, Rect clip, double zoom)
    {
        if (clip.Width <= 0 || clip.Height <= 0)
        {
            return;
        }
        dc.PushClip(new RectangleGeometry(clip));
        if (s.Rotation is not 0)
        {
            DrawTurned(dc, t, s, cell, zoom);
            dc.Pop();
            return;
        }
        var at = OriginOf(t, s, cell, zoom);
        if (!t.Wraps && t.Cell.FillAt >= 0 && t.Cell.FillAt <= t.Text.Text.Length)
        {
            DrawFilled(dc, t, s, cell, at.Y, zoom);
            dc.Pop();
            return;
        }
        t.Draw(dc, at);
        dc.Pop();
    }

    /// <summary>Where a text that is not turned begins in its cell.</summary>
    private static Point OriginOf(ReadyText t, CellStyle s, Rect cell, double zoom)
    {
        var pad = Padding * zoom;
        var indent = s.Indent * IndentWidth * zoom;
        var y = s.VAlign switch
        {
            VAlign.Top or VAlign.Justify => cell.Top + Math.Min(1, zoom),
            VAlign.Center or VAlign.Distributed => cell.Top + ((cell.Height - t.Height) / 2),
            _ => cell.Bottom - t.Height - Math.Min(1, zoom),
        };
        if (t.Wraps && t.Height > cell.Height)
        {
            // What does not fit is cut off at the bottom, so the beginning can be read.
            y = cell.Top + Math.Min(1, zoom);
        }
        var x = t.Wraps
            ? cell.Left + pad + (t.Cell.Align == HAlign.Right ? 0 : indent)
            : t.Cell.Align switch
            {
                HAlign.Right => cell.Right - pad - indent - t.FullWidth,
                HAlign.Center or HAlign.CenterAcross => cell.Left + ((cell.Width - t.LetterWidth) / 2),
                _ => cell.Left + pad + indent,
            };
        return new Point(x, y);
    }

    /// <summary>Lays out lines under some words of a text: wavy ones under those that look wrong, straight ones under those that were put right.</summary>
    /// <param name="t">The text.</param>
    /// <param name="s">The look of its cell.</param>
    /// <param name="cell">Its cell.</param>
    /// <param name="clip">What the text can be seen in.</param>
    /// <param name="zoom">1 = 100%.</param>
    /// <param name="words">The words.</param>
    /// <returns>The picture, and where each of the words is; empty for one that cannot be seen.</returns>
    public WordLinesDrawn MarkWords(ReadyText t, CellStyle s, Rect cell, Rect clip, double zoom, IReadOnlyList<WordMark> words)
    {
        var places = new Rect[words.Count];
        Array.Fill(places, Rect.Empty);
        var picture = new DrawingGroup();
        if (clip.Width <= 0 || clip.Height <= 0 || s.Rotation == 255 || t.Cell.FillAt >= 0)
        {
            // Letters one below the other have no line to be put under.
            return new WordLinesDrawn(words, picture, places);
        }
        using var dc = picture.Open();
        var turned = s.Rotation == 0 ? null : TurnOf(t, s, cell);
        var at = turned is null ? OriginOf(t, s, cell, zoom) : default;
        var back = Fill(s) ?? paper;
        Brush InkOf(string key) => Appearance.ColorOf(key) is var c && Contrast(c, back) >= 3 ? Brush(c) : Brush(Readable(c, back, 3));
        var family = FontNames.Family(s.FontName);
        dc.PushClip(new RectangleGeometry(clip));
        if (turned is not null)
        {
            dc.PushTransform(turned);
        }
        for (var i = 0; i < words.Count; i++)
        {
            var (start, length, isRight) = words[i];
            if (start + length > t.Text.Text.Length)
            {
                continue;
            }
            foreach (var r in t.PlacesOf(start, length, at))
            {
                if (turned is null && !r.IntersectsWith(clip))
                {
                    // Cut off by the cell beside it.
                    continue;
                }
                var size = Math.Clamp(r.Height / family.LineSpacing / (11 * TextMaker.Point), 0.5, 12);
                var y = r.Top + (r.Height * family.Baseline / family.LineSpacing) + (2.6 * size);
                if (turned is null)
                {
                    // In a low row it lies on the letters rather than nowhere.
                    y = Math.Min(y, clip.Bottom - (2.1 * size));
                }
                if (isRight)
                {
                    dc.DrawRectangle(InkOf("MxAccentBrush"), null, new Rect(r.Left, y - size, r.Width, 2.2 * size));
                }
                else
                {
                    WordLines.Wave(dc, InkOf("MxCriticalBrush"), r.Left, r.Right, y, size);
                }
                var seen = Rect.Intersect(turned?.TransformBounds(r) ?? r, clip);
                places[i] = places[i].IsEmpty ? seen : seen.IsEmpty ? places[i] : Rect.Union(places[i], seen);
            }
        }
        if (turned is not null)
        {
            dc.Pop();
        }
        dc.Pop();
        return new WordLinesDrawn(words, picture, places);
    }

    /// <summary>"Ft      1 200": a format may ask for its middle to be stretched.</summary>
    private void DrawFilled(DrawingContext dc, ReadyText t, CellStyle s, Rect cell, double y, double zoom)
    {
        var brush = Brush(Ink(t.Cell.Color ?? s.Color, s));
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        var left = Texts.Make(t.Text.Text[..t.Cell.FillAt], s, zoom, brush, culture);
        var right = Texts.Make(t.Text.Text[t.Cell.FillAt..], s, zoom, brush, culture);
        var pad = Padding * zoom;
        dc.DrawText(left, new Point(cell.Left + pad, y));
        var x = Math.Max(cell.Left + pad + left.WidthIncludingTrailingWhitespace, cell.Right - pad - right.WidthIncludingTrailingWhitespace);
        dc.DrawText(right, new Point(x, y));
        if (t.Cell.FillChar != ' ')
        {
            var one = Texts.Make(t.Cell.FillChar.ToString(), s, zoom, brush, culture);
            var room = x - cell.Left - pad - left.WidthIncludingTrailingWhitespace;
            var count = Math.Min(500, (int)(room / Math.Max(1, one.WidthIncludingTrailingWhitespace)));
            if (count > 0)
            {
                dc.DrawText(Texts.Make(new string(t.Cell.FillChar, count), s, zoom, brush, culture), new Point(cell.Left + pad + left.WidthIncludingTrailingWhitespace, y));
            }
        }
    }

    private void DrawTurned(DrawingContext dc, ReadyText t, CellStyle s, Rect cell, double zoom)
    {
        var ft = t.Text;
        if (s.Rotation == 255)
        {
            // Letters under each other.
            ft = Texts.Make(string.Join('\n', t.Text.Text.EnumerateRunes()), s, zoom, Brush(Ink(t.Cell.Color ?? s.Color, s)), System.Globalization.CultureInfo.InvariantCulture);
            ft.TextAlignment = TextAlignment.Center;
            dc.DrawText(ft, new Point(cell.Left + (cell.Width / 2), s.VAlign == VAlign.Top ? cell.Top + 1 : s.VAlign == VAlign.Center ? cell.Top + ((cell.Height - ft.Height) / 2) : cell.Bottom - ft.Height - 1));
            return;
        }
        dc.PushTransform(TurnOf(t, s, cell));
        t.Draw(dc, default);
        dc.Pop();
    }

    /// <summary>Takes a turned text to its place in the cell.</summary>
    private static MatrixTransform TurnOf(ReadyText t, CellStyle s, Rect cell)
    {
        // A positive number of degrees rises, a negative one falls.
        var turn = new RotateTransform(-s.Rotation);
        var box = turn.TransformBounds(new Rect(0, 0, t.LetterWidth, t.Height));
        var x = t.Cell.Align switch
        {
            HAlign.Center or HAlign.CenterAcross => cell.Left + ((cell.Width - box.Width) / 2),
            HAlign.Left when s.HAlign != HAlign.General => cell.Left + 2,
            HAlign.Right => cell.Right - box.Width - 2,
            _ => cell.Left + 2,
        };
        var y = s.VAlign switch
        {
            VAlign.Top => cell.Top + 2,
            VAlign.Center => cell.Top + ((cell.Height - box.Height) / 2),
            _ => cell.Bottom - box.Height - 2,
        };
        var way = turn.Value;
        way.Translate(x - box.Left, y - box.Top);
        return new MatrixTransform(way);
    }

    // ---- Bars and icons of rules ----

    public static Color Mix(Color a, Color b, double part) => Color.FromRgb((byte)Math.Round(a.R + ((b.R - a.R) * part)), (byte)Math.Round(a.G + ((b.G - a.G) * part)), (byte)Math.Round(a.B + ((b.B - a.B) * part)));

    /// <summary>The room an icon takes from a cell at normal zoom, its distance from the text included.</summary>
    public static double IconRoom(CellStyle s) => IconSize(s) + 3;

    private static double IconSize(CellStyle s) => Math.Clamp(s.FontSize, 6, 60) * TextMaker.Point * 1.05;

    /// <summary>Draws the bar of a cell, under its text.</summary>
    public void DrawBar(DrawingContext dc, CellBar bar, CellStyle s, Rect cell, double pixel, double zoom)
    {
        var gap = Math.Max(1, Math.Round(zoom)) * pixel;
        // The last pixel of a cell is its grid line.
        var room = new Rect(cell.Left + gap, cell.Top + gap, Math.Max(0, cell.Width - pixel - (2 * gap)), Math.Max(0, cell.Height - pixel - (2 * gap)));
        if (room.Width < 2 * pixel || room.Height < 2 * pixel)
        {
            return;
        }
        double Snap(double v) => Math.Round(v / pixel) * pixel;
        double left = Snap(room.Left + (bar.From * room.Width)), right = Snap(room.Left + (bar.To * room.Width));
        var back = Fill(s) ?? paper;
        if (right > left)
        {
            var color = ToColor(bar.IsNegative ? bar.Look.Negative : bar.Look.Color);
            if (adapt)
            {
                // The text over the bar must stay easy to read.
                var over = Ink(s.Color, s);
                for (var i = 0; i < 9 && Contrast(over, color) < 4.5; i++)
                {
                    color = Mix(color, back, 0.2);
                }
            }
            Brush brush = Brush(color);
            if (bar.Look.Gradient)
            {
                // Strong where the bar begins, pale where it ends.
                var fromRight = bar.Look is { HasAxis: true, Axis: BarAxis.None } ? bar.Look.FromRight : bar.IsNegative != bar.Look.FromRight;
                brush = new LinearGradientBrush(fromRight ? Mix(color, back, 0.8) : color, fromRight ? color : Mix(color, back, 0.8), 0);
                brush.Freeze();
            }
            var rect = new Rect(left, room.Top, right - left, room.Height);
            dc.DrawRectangle(brush, null, rect);
            if ((bar.IsNegative ? bar.Look.NegativeBorder : bar.Look.Border) is { } border && rect.Width > pixel && rect.Height > pixel)
            {
                dc.DrawRectangle(null, new Pen(Brush(ToColor(border)), pixel), Rect.Inflate(rect, -pixel / 2, -pixel / 2));
            }
        }
        if (bar.Axis is { } axis && bar.Look.AxisColor is { } wanted)
        {
            var color = ToColor(wanted);
            if (Contrast(color, back) < 3)
            {
                color = Ink(null, s);
            }
            // Pale, so a minus sign on it can be seen.
            color = Mix(color, back, 0.55);
            var x = Snap(room.Left + (axis * room.Width)) - (pixel / 2);
            dc.DrawLine(new Pen(Brush(color), pixel) { DashStyle = new DashStyle([3, 2], 0), DashCap = PenLineCap.Flat }, new Point(x, cell.Top), new Point(x, cell.Bottom - pixel));
        }
    }

    /// <summary>Draws the icon of a cell: at its left edge beside a value, by the cell's alignment when it stands alone.</summary>
    public void DrawIcon(DrawingContext dc, CellIcon icon, CellStyle s, Rect cell, bool alone, double pixel, double zoom)
    {
        if (CellIcons.Of(icon.Set, icon.Index, Light(Fill(s) ?? paper) < 0.3) is not { } picture)
        {
            return;
        }
        var pad = Padding * zoom;
        var size = Math.Min(IconSize(s) * zoom, Math.Min(cell.Height - (2 * pixel), cell.Width - pixel - (2 * Math.Min(pad, 1))));
        if (size < 3 * pixel)
        {
            return;
        }
        var x = !alone ? cell.Left + Math.Min(pad, (cell.Width - size) / 2) : s.HAlign switch
        {
            HAlign.Left => cell.Left + pad + (s.Indent * IndentWidth * zoom),
            HAlign.Center or HAlign.CenterAcross => cell.Left + ((cell.Width - size) / 2),
            _ => cell.Right - pad - size - (s.Indent * IndentWidth * zoom),
        };
        // Beside its text, where the text is.
        var line = Texts.LineHeight(s) * zoom;
        var y = s.VAlign switch
        {
            VAlign.Top or VAlign.Justify => cell.Top + Math.Max(pixel, (line - size) / 2),
            VAlign.Center or VAlign.Distributed => cell.Top + ((cell.Height - pixel - size) / 2),
            _ => cell.Bottom - Math.Max(size + (2 * pixel), ((line + size) / 2) + pixel),
        };
        dc.PushTransform(new MatrixTransform(size / CellIcons.Size, 0, 0, size / CellIcons.Size, Math.Max(cell.Left, x), Math.Max(cell.Top, y)));
        dc.DrawDrawing(picture);
        dc.Pop();
    }

    // ---- Check boxes ----

    /// <summary>The side of a box at normal zoom: as high as the letters beside it.</summary>
    public static double BoxSize(CellStyle s) => Math.Clamp(s.FontSize, 6, 96) * TextMaker.Point * 1.1;

    /// <summary>Where the box of a cell stands; in the middle, unless the cell says something else.</summary>
    public static Rect BoxAt(CellStyle s, Rect cell, double pixel, double zoom)
    {
        double pad = (Padding + 1) * zoom, indent = s.Indent * IndentWidth * zoom, side = Math.Max(4 * pixel, Math.Min(BoxSize(s) * zoom, Math.Min(cell.Width, cell.Height) - (3 * pixel)));
        double Snap(double v) => Math.Round(v / pixel) * pixel;
        side = Snap(side);
        var x = s.HAlign switch { HAlign.Left or HAlign.Justify or HAlign.Fill => cell.Left + pad + indent, HAlign.Right => cell.Right - pad - indent - side, _ => cell.Left + ((cell.Width - pixel - side) / 2) };
        var y = s.VAlign switch { VAlign.Top or VAlign.Justify => cell.Top + (2 * pixel), VAlign.Center or VAlign.Distributed => cell.Top + ((cell.Height - pixel - side) / 2), _ => cell.Bottom - side - Math.Max(2 * pixel, Math.Min(3 * zoom, (cell.Height - side) / 2)) };
        return new Rect(Snap(Math.Max(cell.Left + pixel, x)), Snap(Math.Max(cell.Top + pixel, y)), side, side);
    }

    /// <summary>A box in the colour of the letters; ticked, it is filled, so that it can be told from an empty one from afar.</summary>
    public void DrawBox(DrawingContext dc, bool ticked, CellStyle s, Rect cell, double pixel, double zoom)
    {
        var r = BoxAt(s, cell, pixel, zoom);
        if (cell.Width < 4 * pixel || cell.Height < 4 * pixel)
        {
            return;
        }
        // Unlike a text of the same colour as its cell, a box is never hidden on purpose.
        var back = Fill(s) ?? paper;
        var color = Ink(s.Color, s) is var wanted && Contrast(wanted, back) >= 3 ? wanted : Readable(wanted, back);
        double line = Math.Max(pixel, Math.Round(r.Width / 12 / pixel) * pixel), round = r.Width / 6;
        dc.PushClip(new RectangleGeometry(cell));
        dc.DrawRoundedRectangle(ticked ? Brush(color) : null, new Pen(Brush(color), line), Rect.Inflate(r, -line / 2, -line / 2), round, round);
        if (ticked)
        {
            var mark = new StreamGeometry();
            using (var g = mark.Open())
            {
                g.BeginFigure(new Point(r.Left + (r.Width * 0.22), r.Top + (r.Height * 0.52)), false, false);
                g.LineTo(new Point(r.Left + (r.Width * 0.43), r.Top + (r.Height * 0.73)), true, true);
                g.LineTo(new Point(r.Left + (r.Width * 0.79), r.Top + (r.Height * 0.29)), true, true);
            }
            mark.Freeze();
            dc.DrawGeometry(null, new Pen(Brush(back), Math.Max(pixel, r.Width / 8)) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, mark);
        }
        dc.Pop();
    }

    // ---- Borders ----

    private Pen? PenOf(Edge e, double pixel, double zoom)
    {
        var color = e.Color is { } c && !Plain ? ToColor(c) : ink;
        if (adapt && Contrast(color, paper) < 1.6)
        {
            color = ink;
        }
        if (!_pens.TryGetValue((color, e.Style, pixel * 1000 + zoom), out var pen))
        {
            var one = Math.Max(1, Math.Round(zoom)) * pixel;
            var (width, dashes) = e.Style switch
            {
                LineStyle.Medium => (2 * one, (double[]?)null),
                LineStyle.Thick => (3 * one, null),
                LineStyle.Hair => (one, [1, 1]),
                LineStyle.Dotted => (one, [1, 2]),
                LineStyle.Dashed => (one, [4, 2]),
                LineStyle.DashDot => (one, [6, 2, 1, 2]),
                LineStyle.DashDotDot => (one, [6, 2, 1, 2, 1, 2]),
                LineStyle.MediumDashed => (2 * one, [4, 2]),
                LineStyle.MediumDashDot or LineStyle.SlantDashDot => (2 * one, [4, 1.5, 1, 1.5]),
                LineStyle.MediumDashDotDot => (2 * one, [4, 1.5, 1, 1.5, 1, 1.5]),
                _ => (one, null),
            };
            pen = new Pen(Brush(color), width) { StartLineCap = PenLineCap.Flat, EndLineCap = PenLineCap.Flat, DashCap = PenLineCap.Flat };
            if (dashes is not null)
            {
                pen.DashStyle = new DashStyle(dashes, 0);
            }
            pen.Freeze();
            _pens[(color, e.Style, pixel * 1000 + zoom)] = pen;
        }
        return pen;
    }

    /// <summary>Draws a border line; the coordinates are cell edges. The line lies on the last pixel before the edge.</summary>
    public void Line(DrawingContext dc, Edge e, Point a, Point b, double pixel, double zoom)
    {
        if (!e.Visible || PenOf(e, pixel, zoom) is not { } pen)
        {
            return;
        }
        var level = a.Y == b.Y;
        var shift = e.Style == LineStyle.Double ? pixel / 2 : pixel - (pen.Thickness / 2) + (Math.Round(pen.Thickness / pixel) >= 2 ? pixel * Math.Floor(Math.Round(pen.Thickness / pixel) / 2) : 0);
        var d = level ? new Vector(0, -shift) : new Vector(-shift, 0);
        if (e.Style == LineStyle.Double)
        {
            var apart = level ? new Vector(0, pixel) : new Vector(pixel, 0);
            dc.DrawLine(pen, a + d - apart, b + d - apart);
            dc.DrawLine(pen, a + d + apart, b + d + apart);
            return;
        }
        dc.DrawLine(pen, a + d, b + d);
    }

    public void Diagonals(DrawingContext dc, CellStyle s, Rect cell, double pixel, double zoom)
    {
        if (s.DiagonalDown.Visible && PenOf(s.DiagonalDown, pixel, zoom) is { } down)
        {
            dc.DrawLine(down, cell.TopLeft, cell.BottomRight);
        }
        if (s.DiagonalUp.Visible && PenOf(s.DiagonalUp, pixel, zoom) is { } up)
        {
            dc.DrawLine(up, cell.BottomLeft, cell.TopRight);
        }
    }
}
