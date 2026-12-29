// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.UI.Grid;

/// <summary>Makes the texts of cells ready for drawing, and measures them.</summary>
/// <param name="pixelsPerDip">How fine the letters of the screen are.</param>
/// <param name="baseWeight">The weight of what is not bold.</param>
/// <param name="fine">Dots in a unit: 1 on the screen, more on paper (<see cref="Printing.PaperRatio"/>).</param>
public sealed class TextMaker(double pixelsPerDip, FontWeight baseWeight, double fine = 1)
{
    private readonly Dictionary<(string, bool, bool), Typeface> _faces = [];
    private readonly Dictionary<string, double> _digits = [];

    /// <summary>Points to the units WPF draws in.</summary>
    public const double Point = 96.0 / 72;

    public double PixelsPerDip => pixelsPerDip;

    public double Fine => fine;

    public Typeface Face(string name, bool bold, bool italic)
    {
        if (!_faces.TryGetValue((name, bold, italic), out var face))
        {
            _faces[(name, bold, italic)] = face = new Typeface(FontNames.Family(name), italic ? FontStyles.Italic : FontStyles.Normal,
                bold ? FontWeights.Bold : baseWeight, FontStretches.Normal);
        }
        return face;
    }

    public FormattedText Make(string text, CellStyle s, double zoom, Brush brush, CultureInfo culture)
    {
        var ft = new FormattedText(text, culture, FlowDirection.LeftToRight, Face(s.FontName, s.Bold, s.Italic), Math.Max(1, s.FontSize * Point * zoom), brush, pixelsPerDip);
        if (s.Strike || s.Underline != Underline.None)
        {
            ft.SetTextDecorations(Lines(s.Underline, s.Strike));
        }
        return ft;
    }

    private static TextDecorationCollection Lines(Underline underline, bool strike)
    {
        var all = new TextDecorationCollection();
        if (underline != Underline.None)
        {
            all.Add(new TextDecoration { Location = TextDecorationLocation.Underline });
        }
        if (underline == Underline.Double)
        {
            all.Add(new TextDecoration { Location = TextDecorationLocation.Underline, PenOffset = 2.2, PenOffsetUnit = TextDecorationUnit.Pixel });
        }
        if (strike)
        {
            all.Add(new TextDecoration { Location = TextDecorationLocation.Strikethrough });
        }
        return all;
    }

    /// <summary>Gives the parts of a text their own looks.</summary>
    /// <param name="ft">The text.</param>
    /// <param name="parts">What its letters look like.</param>
    /// <param name="cell">What the cell looks like.</param>
    /// <param name="zoom">1 = 100%.</param>
    /// <param name="brush">For a colour; null is the automatic one.</param>
    public void Dress(FormattedText ft, RichText parts, CellStyle cell, double zoom, Func<Rgb?, Brush> brush)
    {
        foreach (var (start, length, look) in parts.Parts(cell))
        {
            if (start + length > ft.Text.Length)
            {
                return;
            }
            ft.SetFontTypeface(Face(look.FontName, look.Bold, look.Italic), start, length);
            ft.SetFontSize(Math.Max(1, look.FontSize * Point * zoom), start, length);
            ft.SetForegroundBrush(brush(look.Color), start, length);
            ft.SetTextDecorations(look.Strike || look.Underline != Underline.None ? Lines(look.Underline, look.Strike) : null, start, length);
        }
    }

    /// <summary>The same for a text with raised letters; null when there are none.</summary>
    /// <param name="text">The text.</param>
    /// <param name="parts">What its letters look like; null when all of them are like the cell.</param>
    /// <param name="cell">What the cell looks like.</param>
    /// <param name="zoom">1 = 100%.</param>
    /// <param name="brush">For a colour; null is the automatic one.</param>
    /// <param name="width">Where lines end; null when there is no end.</param>
    /// <param name="align">How the lines stand in that width.</param>
    /// <param name="culture">The language.</param>
    public RaisedText? Raised(string text, RichText? parts, CellStyle cell, double zoom, Func<Rgb?, Brush> brush, double? width, TextAlignment align, CultureInfo culture)
    {
        var all = (parts?.Parts(cell) ?? [(0, text.Length, cell)]).ToList();
        if (!all.Exists(p => p.Look.Raise != Raise.None))
        {
            return null;
        }
        LetterPart Of(int start, int length, CellStyle s) => new(start, length, Face(s.FontName, s.Bold, s.Italic), Math.Max(1, s.FontSize * Point * zoom), brush(s.Color), s.Strike || s.Underline != Underline.None ? Lines(s.Underline, s.Strike) : null, s.Raise);
        return new RaisedText(text, [.. all.Select(p => Of(p.Start, p.Length, p.Look))], Of(0, 0, cell), width, align, culture, pixelsPerDip);
    }

    /// <summary>The height a line needs for the largest of its letters, at normal zoom.</summary>
    public double LineHeight(CellStyle cell, RichText? parts) =>
        (parts?.Parts(cell).Select(p => p.Look) ?? [cell]).Append(cell).Max(s => LineHeight(s) * (s.Raise switch { Raise.Super => RaisedText.RoomAbove, Raise.Sub => RaisedText.RoomBelow, _ => 1 }));

    /// <summary>The width of the widest digit of a font at normal zoom, in whole pixels (or dots of a printer): column widths are given in it.</summary>
    public double DigitWidth(CellStyle normal)
    {
        var key = normal.FontName + normal.FontSize.ToString(CultureInfo.InvariantCulture);
        if (!_digits.TryGetValue(key, out var w))
        {
            var face = new Typeface(FontNames.Family(normal.FontName), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            // A printer has fonts of a whole number of dots, too.
            var size = fine > 1 ? Math.Round(normal.FontSize * Point * fine) / fine : normal.FontSize * Point;
            w = "0123456789".Max(c => new FormattedText(c.ToString(), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, Math.Max(1, size), Brushes.Black, 1).Width);
            _digits[key] = w = Math.Max(1, Math.Round(w * fine) / fine);
        }
        return w;
    }

    public double LineHeight(CellStyle s) => Face(s.FontName, s.Bold, s.Italic).FontFamily.LineSpacing * s.FontSize * Point;
}

/// <summary>Widths and heights of one sheet's columns and rows at a zoom, rounded to whole pixels of the screen.</summary>
public sealed class Metrics
{
    private readonly Dictionary<int, double> _auto = [];
    private readonly TextMaker _text;
    private double _px;
    private readonly double _digit;
    private readonly double _defaultHeight;
    private readonly HashSet<long> _merged = [];
    private readonly double _rows;
    private readonly double _usual;

    /// <param name="sheet">The sheet.</param>
    /// <param name="zoom">1 = 100%.</param>
    /// <param name="pixels">Pixels in a unit.</param>
    /// <param name="text">Measures the texts.</param>
    /// <param name="rows">How much higher the rows are on paper than the file says.</param>
    /// <param name="usual">In points: the height of rows of which the file says nothing; null for what it says about all of them.</param>
    public Metrics(Sheet sheet, double zoom, double pixels, TextMaker text, double rows = 1, double? usual = null)
    {
        Sheet = sheet;
        Zoom = zoom;
        _px = pixels;
        _text = text;
        _digit = text.DigitWidth(sheet.Book.Styles[0]);
        // As many digits as on the screen.
        _usual = sheet.ColWidthFor(text.Fine > 1 ? new TextMaker(1, FontWeights.Normal).DigitWidth(sheet.Book.Styles[0]) : _digit);
        _rows = rows;
        _defaultHeight = (usual ?? sheet.DefaultRowHeight) * TextMaker.Point;
        foreach (var m in sheet.Merges)
        {
            _merged.Add(((long)m.Row1 << 14) | (uint)m.Col1);
        }
    }

    public Sheet Sheet { get; }

    public double Zoom { get; }

    /// <summary>Sizes are given as they are: whoever draws puts them on the pixels, one after the other, so that what is lost by that does not add up.</summary>
    public bool IsExact { get; init; }

    // On paper a half goes up, as in Excel; what is a half is not left to the last digits of a number.
    public double Snap(double v) => _text.Fine > 1 ? Math.Floor((v * _px) + 0.5 + 1e-6) / _px : Math.Round(v * _px) / _px;

    /// <summary>One pixel of the screen.</summary>
    public double Pixel => 1 / _px;

    /// <summary>For paper, where a sheet is made smaller as a whole: the dots of the printer in one of its units.</summary>
    internal void SetDots(double inUnit) => _px = inUnit;

    public static double PixelsOf(double width, double digit) => width <= 0 ? 0 : Math.Truncate(((256 * width) + Math.Truncate(128 / digit)) / 256 * digit);

    public double ColWidth(int col)
    {
        var span = Sheet.ColumnAt(col);
        return span is { Hidden: true } ? 0 : Sized(Math.Max(Wide(span?.Width ?? _usual), Wider?.Invoke(col) ?? 0) * Zoom);
    }

    /// <summary>For paper on the screen: the dots of the printer in one unit of the sheet. Every row and column is a whole number of them when it is printed, and what that makes adds up over a page.</summary>
    public double PaperDots { get; init; }

    private double Sized(double v) => !IsExact ? Snap(v) : PaperDots > 0 ? Math.Floor((v / Zoom * PaperDots) + 0.5 + 1e-6) / PaperDots * Zoom : v;

    /// <summary>How wide a column is at least while something else than its content is shown, at normal zoom. The width it has is another matter, and stays what it is.</summary>
    public Func<int, double>? Wider { get; init; }

    private double Wide(double width) => _text.Fine > 1 ? Math.Round(Math.Max(0, width) * _digit * _text.Fine) / _text.Fine : PixelsOf(width, _digit);

    /// <summary>The column width, as files give it, for a width on the screen.</summary>
    public double WidthFor(double size) => Math.Clamp(Math.Truncate(size / Zoom / _digit * 256) / 256, 0, 255);

    public double HeightFor(double size) => Math.Clamp(Math.Round(size / Zoom / TextMaker.Point / _rows * 4) / 4, 0, 409);

    public double RowHeight(int row)
    {
        var data = Sheet.Cells.Row(row);
        if (data is null)
        {
            return Sheet.RowsHiddenByDefault ? 0 : Sized(_defaultHeight * Zoom);
        }
        if (data.Props.Hidden)
        {
            return 0;
        }
        if (data.Props.Height is { } h)
        {
            return Sized(h * TextMaker.Point * _rows * Zoom);
        }
        if (!_auto.TryGetValue(row, out var auto))
        {
            _auto[row] = auto = AutoHeight(row, data);
        }
        return Sized(auto * Zoom);
    }

    /// <summary>The height a row needs for its content.</summary>
    private double AutoHeight(int row, RowData data)
    {
        var height = _defaultHeight;
        var normal = Sheet.Book.Styles[0].FontSize;
        for (var i = 0; i < data.Count; i++)
        {
            var cell = data.CellAt(i);
            var col = data.ColAt(i);
            var s = Sheet.BaseLook(row, col);
            if (cell.IsBlank || _merged.Contains(((long)row << 14) | (uint)col))
            {
                continue;
            }
            var wraps = s.Wrap || s.HAlign is HAlign.Justify or HAlign.Distributed;
            if (wraps || s.Rotation is not 0)
            {
                var shown = CellPainter.TextOf(Sheet, row, col, s, 255);
                var text = shown.Text;
                if (text.Length == 0)
                {
                    continue;
                }
                var ft = _text.Make(text, s, 1, Brushes.Black, Sheet.Book.Culture);
                if (shown.Rich is { } rich)
                {
                    _text.Dress(ft, rich, s, 1, _ => Brushes.Black);
                }
                if (s.Rotation is not 0)
                {
                    var angle = s.Rotation == 255 ? 90 : Math.Abs(s.Rotation);
                    height = Math.Max(height, (ft.Width * Math.Sin(angle * Math.PI / 180)) + (ft.Height * Math.Cos(angle * Math.PI / 180)) + 4);
                    continue;
                }
                ft.MaxTextWidth = Math.Max(8, Wide(Sheet.ColumnAt(col)?.Width ?? _usual) - 5 - (s.Indent * CellPainter.IndentWidth));
                // Raised letters need some room of their own, in one line as well as in many.
                var raised = _text.Raised(text, shown.Rich, s, 1, _ => Brushes.Black, ft.MaxTextWidth, TextAlignment.Left, Sheet.Book.Culture)?.Height + _text.LineHeight(s, shown.Rich) - _text.LineHeight(s, null);
                height = Math.Max(height, Math.Ceiling(raised ?? ft.Height) + 2);
            }
            else if (s.FontSize > normal || s.Raise != Raise.None || cell.Extra?.Rich is not null)
            {
                var rich = cell.Extra?.Rich is null ? null : RichText.Of(Sheet.Book.Styles, cell);
                if (s.FontSize > normal || s.Raise != Raise.None || rich?.Parts(s).Any(p => p.Look.FontSize > normal || p.Look.Raise != Raise.None) == true)
                {
                    height = Math.Max(height, Math.Ceiling(_text.LineHeight(s, rich)) + 2);
                }
            }
        }
        return Math.Min(height, 409 * TextMaker.Point);
    }

    /// <summary>The width a column needs so that its numbers are not shown as ####; null when they fit. Looks at "most" numbers at the most.</summary>
    public double? WidthForNumbers(int col, int firstRow, int lastRow, ref int most)
    {
        var inner = PixelsOf(Sheet.ColumnAt(col)?.Width ?? _usual, _digit) - 5;
        double widest = 0;
        foreach (var (row, data) in Sheet.Cells.Rows(firstRow, lastRow))
        {
            if (data.Get(col) is not { IsBlank: false } && !(Sheet.HasSpills && !Sheet.IsFreeAt(row, col)) || data.Props.Hidden || !Sheet.ValueAt(row, col).IsNumber || _merged.Contains(((long)row << 14) | (uint)col))
            {
                continue;
            }
            if (--most < 0)
            {
                break;
            }
            var look = Sheet.Rules.At(row, col);
            var s = look?.Style ?? Sheet.BaseLook(row, col);
            if (s.Rotation != 0 || s.Shrink || look?.HidesValue == true)
            {
                continue;
            }
            var indent = (s.Indent * CellPainter.IndentWidth) + (look?.Icon is null ? 0 : CellPainter.IconRoom(s));
            double Width(int digits) => _text.Make(CellPainter.TextOf(Sheet, row, col, s, digits).Text, s, 1, Brushes.Black, Sheet.Book.Culture).Width + indent;
            if (Width((int)((inner - indent) / _digit)) > inner)
            {
                widest = Math.Max(widest, Width(11));
            }
        }
        return widest == 0 ? null : Math.Min(255, Math.Truncate((widest + 7) / _digit * 256) / 256);
    }

    /// <summary>The width a column needs so that the filter button does not cover the name in its header; null when it has that.</summary>
    public double? WidthForHeader(int row, int col)
    {
        const double Button = 26, Most = 320;
        var s = Sheet.BaseLook(row, col);
        if (s.Rotation != 0 || s.Shrink || s.Wrap)
        {
            return null;
        }
        var needed = Math.Min(Most, _text.Make(CellPainter.TextOf(Sheet, row, col, s, 11).Text, s, 1, Brushes.Black, Sheet.Book.Culture).Width + Button);
        return needed <= PixelsOf(Sheet.ColumnAt(col)?.Width ?? _usual, _digit) - 5 ? null : Math.Truncate((needed + 7) / _digit * 256) / 256;
    }

    /// <summary>The width a column needs for the content of some rows, as files give it; null when there is nothing in it.</summary>
    public double? BestWidth(int col, int firstRow, int lastRow)
    {
        double widest = 0;
        foreach (var (row, data) in Sheet.Cells.Rows(firstRow, lastRow))
        {
            if (data.Get(col) is not { IsBlank: false } cell || data.Props.Hidden || _merged.Contains(((long)row << 14) | (uint)col))
            {
                continue;
            }
            var look = Sheet.Rules.At(row, col);
            var s = look?.Style ?? Sheet.BaseLook(row, col);
            var icon = look?.Icon is null ? 0 : CellPainter.IconRoom(s);
            if (look?.HidesValue == true)
            {
                widest = Math.Max(widest, icon);
                continue;
            }
            // The widest column takes 255 digits; the rest of a long text would only be measured for nothing.
            if (Sheet.BoxAt(row, col) is not null)
            {
                widest = Math.Max(widest, CellPainter.BoxSize(s) + 6);
                continue;
            }
            var shown = CellPainter.TextOf(Sheet, row, col, s, 11);
            var text = shown.Text;
            text = text.Length > 4000 ? text[..4000] : text;
            Matrix.Sheets.Formulas.WorkGuard.Tick(text.Length + 40);
            var ft = _text.Make(text, s, 1, Brushes.Black, Sheet.Book.Culture);
            if (shown.Rich is { } rich && text.Length == rich.Text.Length)
            {
                _text.Dress(ft, rich, s, 1, _ => Brushes.Black);
            }
            widest = Math.Max(widest, (s.Rotation is not 0 ? ft.Height : ft.Width) + (s.Indent * CellPainter.IndentWidth) + icon);
        }
        return widest == 0 ? null : Math.Min(255, Math.Truncate((widest + 7) / _digit * 256) / 256);
    }
}
