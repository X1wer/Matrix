// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Xml.Linq;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Model;
using XText = Matrix.Sheets.Files.XText;

namespace Matrix.Sheets.UI.Grid;

/// <summary>Makes the texts of cells ready for drawing, and measures them.</summary>
public sealed class TextMaker(double pixelsPerDip, FontWeight baseWeight)
{
    private readonly Dictionary<(string, bool, bool), Typeface> _faces = [];
    private readonly Dictionary<string, double> _digits = [];

    /// <summary>Points to the units WPF draws in.</summary>
    public const double Point = 96.0 / 72;

    public double PixelsPerDip => pixelsPerDip;

    public Typeface Face(string name, bool bold, bool italic)
    {
        if (!_faces.TryGetValue((name, bold, italic), out var face))
        {
            // Files made with Office's fonts are shown with a similar one where those are missing.
            _faces[(name, bold, italic)] = face = new Typeface(new FontFamily(name + ", Calibri, Carlito, Segoe UI"), italic ? FontStyles.Italic : FontStyles.Normal,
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

    /// <summary>Applies the different fonts inside one text ("rich text").</summary>
    public static void ApplyRich(FormattedText ft, XElement rich, double zoom, Palette colors, Func<Rgb, Brush> brush)
    {
        var at = 0;
        foreach (var r in rich.Elements().Where(e => e.Name.LocalName == "r"))
        {
            var length = XText.Decode(r.Elements().FirstOrDefault(e => e.Name.LocalName == "t")?.Value ?? "").Length;
            if (at + length > ft.Text.Length)
            {
                return;
            }
            if (length > 0 && r.Elements().FirstOrDefault(e => e.Name.LocalName == "rPr") is { } p)
            {
                var underline = Underline.None;
                var strike = false;
                foreach (var e in p.Elements())
                {
                    var value = (string?)e.Attribute("val");
                    var on = value is not ("0" or "false" or "none");
                    switch (e.Name.LocalName)
                    {
                        case "b": ft.SetFontWeight(on ? FontWeights.Bold : FontWeights.Normal, at, length); break;
                        case "i": ft.SetFontStyle(on ? FontStyles.Italic : FontStyles.Normal, at, length); break;
                        case "u": underline = !on ? Underline.None : value is "double" or "doubleAccounting" ? Underline.Double : Underline.Single; break;
                        case "strike": strike = on; break;
                        case "sz" when double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var size) && size is > 0 and < 410:
                            ft.SetFontSize(size * Point * zoom, at, length);
                            break;
                        case "rFont" when value is not null: ft.SetFontFamily(value + ", Calibri, Carlito, Segoe UI", at, length); break;
                        case "color" when colors.Read(e) is { } c: ft.SetForegroundBrush(brush(c), at, length); break;
                    }
                }
                ft.SetTextDecorations(underline != Underline.None || strike ? Lines(underline, strike) : null, at, length);
            }
            at += length;
        }
    }

    /// <summary>The width of the widest digit of a font at normal zoom, in whole pixels: column widths are given in it.</summary>
    public double DigitWidth(CellStyle normal)
    {
        var key = normal.FontName + normal.FontSize.ToString(CultureInfo.InvariantCulture);
        if (!_digits.TryGetValue(key, out var w))
        {
            var face = new Typeface(new FontFamily(normal.FontName + ", Calibri, Carlito, Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            w = "0123456789".Max(c => new FormattedText(c.ToString(), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, normal.FontSize * Point, Brushes.Black, 1).Width);
            _digits[key] = w = Math.Max(1, Math.Round(w));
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
    private readonly double _px;
    private readonly double _digit;
    private readonly double _defaultHeight;
    private readonly HashSet<long> _merged = [];

    public Metrics(Sheet sheet, double zoom, double pixels, TextMaker text)
    {
        Sheet = sheet;
        Zoom = zoom;
        _px = pixels;
        _text = text;
        _digit = text.DigitWidth(sheet.Book.Styles[0]);
        _defaultHeight = sheet.DefaultRowHeight * TextMaker.Point;
        foreach (var m in sheet.Merges)
        {
            _merged.Add(((long)m.Row1 << 14) | (uint)m.Col1);
        }
    }

    public Sheet Sheet { get; }

    public double Zoom { get; }

    public double Snap(double v) => Math.Round(v * _px) / _px;

    /// <summary>One pixel of the screen.</summary>
    public double Pixel => 1 / _px;

    public static double PixelsOf(double width, double digit) => width <= 0 ? 0 : Math.Truncate(((256 * width) + Math.Truncate(128 / digit)) / 256 * digit);

    public double ColWidth(int col)
    {
        var span = Sheet.ColumnAt(col);
        return span is { Hidden: true } ? 0 : Snap(PixelsOf(span?.Width ?? Sheet.DefaultColWidth, _digit) * Zoom);
    }

    /// <summary>The column width, as files give it, for a width on the screen.</summary>
    public double WidthFor(double size) => Math.Clamp(Math.Truncate(size / Zoom / _digit * 256) / 256, 0, 255);

    public double HeightFor(double size) => Math.Clamp(Math.Round(size / Zoom / TextMaker.Point * 4) / 4, 0, 409);

    public double RowHeight(int row)
    {
        var data = Sheet.Cells.Row(row);
        if (data is null)
        {
            return Sheet.RowsHiddenByDefault ? 0 : Snap(_defaultHeight * Zoom);
        }
        if (data.Props.Hidden)
        {
            return 0;
        }
        if (data.Props.Height is { } h)
        {
            return Snap(h * TextMaker.Point * Zoom);
        }
        if (!_auto.TryGetValue(row, out var auto))
        {
            _auto[row] = auto = AutoHeight(row, data);
        }
        return Snap(auto * Zoom);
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
                var text = CellPainter.TextOf(Sheet, row, col, s, 255).Text;
                if (text.Length == 0)
                {
                    continue;
                }
                var ft = _text.Make(text, s, 1, Brushes.Black, Sheet.Book.Culture);
                if (s.Rotation is not 0)
                {
                    var angle = s.Rotation == 255 ? 90 : Math.Abs(s.Rotation);
                    height = Math.Max(height, (ft.Width * Math.Sin(angle * Math.PI / 180)) + (ft.Height * Math.Cos(angle * Math.PI / 180)) + 4);
                    continue;
                }
                ft.MaxTextWidth = Math.Max(8, PixelsOf(Sheet.ColumnAt(col)?.Width ?? Sheet.DefaultColWidth, _digit) - 5 - (s.Indent * CellPainter.IndentWidth));
                height = Math.Max(height, Math.Ceiling(ft.Height) + 2);
            }
            else if (s.FontSize > normal)
            {
                height = Math.Max(height, Math.Ceiling(_text.LineHeight(s)) + 2);
            }
        }
        return Math.Min(height, 409 * TextMaker.Point);
    }

    /// <summary>The width a column needs so that its numbers are not shown as ####; null when they fit. Looks at "most" numbers at the most.</summary>
    public double? WidthForNumbers(int col, int firstRow, int lastRow, ref int most)
    {
        var inner = PixelsOf(Sheet.ColumnAt(col)?.Width ?? Sheet.DefaultColWidth, _digit) - 5;
        double widest = 0;
        foreach (var (row, data) in Sheet.Cells.Rows(firstRow, lastRow))
        {
            if (data.Get(col) is not { IsBlank: false } cell || data.Props.Hidden || !Sheet.ValueAt(row, col).IsNumber || _merged.Contains(((long)row << 14) | (uint)col))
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
        return needed <= PixelsOf(Sheet.ColumnAt(col)?.Width ?? Sheet.DefaultColWidth, _digit) - 5 ? null : Math.Truncate((needed + 7) / _digit * 256) / 256;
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
            var text = CellPainter.TextOf(Sheet, row, col, s, 11).Text;
            text = text.Length > 4000 ? text[..4000] : text;
            Matrix.Sheets.Formulas.WorkGuard.Tick(text.Length + 40);
            var ft = _text.Make(text, s, 1, Brushes.Black, Sheet.Book.Culture);
            widest = Math.Max(widest, (s.Rotation is not 0 ? ft.Height : ft.Width) + (s.Indent * CellPainter.IndentWidth) + icon);
        }
        return widest == 0 ? null : Math.Min(255, Math.Truncate((widest + 7) / _digit * 256) / 256);
    }
}
