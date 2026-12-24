// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Pivots;

/// <summary>The parts of a pivot table a style can say something about, in the order they are laid over each other.</summary>
internal enum PivotPart
{
    WholeTable, PageFieldLabels, PageFieldValues, FirstColumnStripe, SecondColumnStripe, FirstRowStripe, SecondRowStripe, FirstColumn, HeaderRow, FirstHeaderCell, FirstSubtotalColumn, SecondSubtotalColumn, ThirdSubtotalColumn,
    BlankRow, FirstSubtotalRow, SecondSubtotalRow, ThirdSubtotalRow, FirstColumnSubheading, SecondColumnSubheading, ThirdColumnSubheading, FirstRowSubheading, SecondRowSubheading, ThirdRowSubheading, LastColumn, TotalRow,
}

internal sealed record PivotStyle(IReadOnlyDictionary<PivotPart, PartLook> Parts)
{
    public PartLook? this[PivotPart part] => Parts.GetValueOrDefault(part);
}

/// <summary>
/// Excel's own styles for pivot tables. As with those for tables, a file only names them; these are made after their
/// description from the colours of the theme and come close to Excel's.
/// </summary>
internal static class BuiltInPivotStyles
{
    private static readonly StyleChange Bold = new() { Bold = true };

    public static PivotStyle? Find(string name, Palette colors)
    {
        foreach (var group in new[] { "Light", "Medium", "Dark" })
        {
            var stem = "PivotStyle" + group;
            if (name.StartsWith(stem, StringComparison.OrdinalIgnoreCase) && int.TryParse(name.AsSpan(stem.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n is >= 1 and <= 28)
            {
                var (row, tone) = ((n - 1) / 7, (n - 1) % 7);
                return new PivotStyle(group switch { "Light" => Light(row, tone, colors), "Medium" => Medium(row, tone, colors), _ => Dark(row, tone, colors) });
            }
        }
        return null;
    }

    private static Edge Line(Rgb color, LineStyle style = LineStyle.Thin) => new(style, color);

    /// <summary>A fill with a text on it that can be read.</summary>
    private static StyleChange Fill(Rgb back, Rgb? text = null, bool? bold = null) =>
        new() { Fill = back.Value, Color = (text is not { } t || Rgb.Contrast(t, back) >= 3 ? text : Rgb.Contrast(Rgb.Black, back) > Rgb.Contrast(Rgb.White, back) ? Rgb.Black : Rgb.White)?.Value, Bold = bold };

    private static Dictionary<PivotPart, PartLook> Make(StyleChange whole, StyleChange header, StyleChange total, StyleChange heading, StyleChange subtotal, StyleChange stripe, Edge? between = null)
    {
        var parts = new Dictionary<PivotPart, PartLook>
        {
            [PivotPart.WholeTable] = new(whole, null, between), [PivotPart.HeaderRow] = new(header), [PivotPart.TotalRow] = new(total), [PivotPart.LastColumn] = new(Bold), [PivotPart.FirstRowStripe] = new(stripe), [PivotPart.FirstColumnStripe] = new(stripe),
        };
        foreach (var part in new[] { PivotPart.FirstRowSubheading, PivotPart.SecondRowSubheading })
        {
            parts[part] = new(heading);
        }
        foreach (var part in new[] { PivotPart.FirstSubtotalRow, PivotPart.SecondSubtotalRow })
        {
            parts[part] = new(subtotal);
        }
        parts[PivotPart.FirstSubtotalColumn] = new(Bold);
        return parts;
    }

    private static Dictionary<PivotPart, PartLook> Light(int row, int tone, Palette colors)
    {
        Rgb k = BuiltInTableStyles.Tone(tone, colors), paper = colors.Theme(0);
        Rgb pale = tone == 0 ? paper.Tint(-0.15) : k.Tint(0.8), soft = tone == 0 ? paper.Tint(-0.35) : k.Tint(0.4);
        return row switch
        {
            0 => Make(new() { Top = Line(k), Bottom = Line(k) }, Bold with { Bottom = Line(k) }, Bold with { Top = Line(k) }, Bold, Bold, Fill(pale)),
            1 => Make(new() { Top = Line(k, LineStyle.Medium), Bottom = Line(k, LineStyle.Medium) }, Bold with { Bottom = Line(k) }, Bold with { Top = Line(k, LineStyle.Double) }, Bold with { Bottom = Line(soft) }, Bold with { Top = Line(soft) }, Fill(pale)),
            2 => Make(new(), Fill(pale, null, true) with { Bottom = Line(soft) }, Fill(pale, null, true) with { Top = Line(soft) }, Bold, Bold, new() { Top = Line(pale), Bottom = Line(pale) }),
            _ => Make(new() { Top = Line(soft), Bottom = Line(soft), Left = Line(soft), Right = Line(soft) }, Fill(pale, null, true) with { Bottom = Line(soft) }, Bold with { Top = Line(k, LineStyle.Double) }, Bold, Bold, Fill(pale), Line(pale)),
        };
    }

    private static Dictionary<PivotPart, PartLook> Medium(int row, int tone, Palette colors)
    {
        Rgb k = BuiltInTableStyles.Tone(tone, colors), paper = colors.Theme(0), ink = colors.Theme(1);
        Rgb pale = tone == 0 ? paper.Tint(-0.15) : k.Tint(0.8), deeper = tone == 0 ? paper.Tint(-0.35) : k.Tint(0.6), soft = tone == 0 ? k : k.Tint(0.4);
        var strong = Fill(k, paper, true);
        return row switch
        {
            0 => Make(new() { Top = Line(soft), Bottom = Line(soft) }, strong, Bold with { Top = Line(k, LineStyle.Double) }, Fill(pale, null, true), Bold with { Top = Line(soft) }, Fill(pale), Line(pale)),
            1 => Make(Fill(pale), strong with { Bottom = Line(paper, LineStyle.Medium) }, strong with { Top = Line(paper, LineStyle.Medium) }, Fill(deeper, null, true), Fill(deeper, null, true), Fill(deeper), Line(paper)),
            2 => Make(new() { Top = Line(ink, LineStyle.Medium), Bottom = Line(ink, LineStyle.Medium) }, strong with { Bottom = Line(ink) }, Bold with { Top = Line(ink, LineStyle.Double) }, Fill(paper.Tint(-0.15), null, true), Bold with { Top = Line(ink) }, Fill(paper.Tint(-0.15))),
            _ => Make(Fill(pale) with { Top = Line(soft), Bottom = Line(soft), Left = Line(soft), Right = Line(soft) }, Fill(deeper, null, true), Fill(deeper, null, true) with { Top = Line(k) }, Bold with { Bottom = Line(soft) }, Bold with { Top = Line(soft) }, Fill(deeper), Line(soft)),
        };
    }

    private static Dictionary<PivotPart, PartLook> Dark(int row, int tone, Palette colors)
    {
        Rgb k = BuiltInTableStyles.Tone(tone, colors), paper = colors.Theme(0), ink = colors.Theme(1);
        Rgb whole = tone == 0 ? k.Tint(0.45) : k.Tint(-0.25), last = tone == 0 ? k.Tint(0.15) : k.Tint(-0.5), stripe = tone == 0 ? k.Tint(0.25) : k;
        var line = Line(paper);
        return Make(Fill(whole, paper), Fill(row % 2 == 0 ? ink : last, paper, true) with { Bottom = line }, Fill(last, paper, true) with { Top = line }, Fill(last, paper, true), Fill(stripe, paper, true), Fill(stripe, paper), row < 2 ? null : line);
    }

    /// <summary>A style the file brings.</summary>
    public static PivotStyle Read(XElement own, StyleTable styles)
    {
        var parts = new Dictionary<PivotPart, PartLook>();
        foreach (var e in own.Elements())
        {
            var number = int.TryParse((string?)e.Attribute("dxfId"), NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : -1;
            if (Enum.TryParse<PivotPart>((string?)e.Attribute("type"), ignoreCase: true, out var part) && styles.PartOf(number, int.TryParse((string?)e.Attribute("size"), out var size) ? size : 1) is { } look)
            {
                parts[part] = look;
            }
        }
        return new PivotStyle(parts);
    }
}

/// <summary>What the style of a pivot table gives to its cells; which row is a total and which a heading the definition says.</summary>
internal sealed class PivotLooks
{
    private readonly List<Drawn> _all = [];

    public PivotLooks(Sheet sheet, IReadOnlyList<PivotTable> tables)
    {
        foreach (var t in tables)
        {
            if (sheet.Book.Styles.PivotStyle((string?)t.Element("pivotTableStyleInfo")?.Attribute("name")) is { Parts.Count: > 0 } style)
            {
                _all.Add(new Drawn(t, style));
            }
        }
    }

    public bool IsEmpty => _all.Count == 0;

    public IEnumerable<Area> Areas => _all.Select(d => d.Table.Full);

    public StyleChange? At(int row, int col)
    {
        foreach (var d in _all)
        {
            if (d.Table.Has(row, col))
            {
                return d.At(row, col);
            }
        }
        return null;
    }

    private enum Line : byte { Data, Header, Heading, Subtotal, Total, Blank, PageLabel, PageValue }

    private readonly record struct Spot(Line Row, int Level, int Stripe, Line Col, int ColLevel, int ColStripe, bool Label, bool Top, bool Bottom, bool Left, bool Right, bool UnderHeader);

    private sealed class Drawn
    {
        private readonly PivotStyle _style;
        private readonly int _headings, _labels;
        private readonly (Line Kind, int Level, int Stripe)[] _rows, _cols;
        private readonly bool _rowHeaders, _colHeaders, _rowStripes, _colStripes, _lastColumn;
        private readonly Dictionary<Spot, StyleChange?> _known = [];

        public Drawn(PivotTable table, PivotStyle style)
        {
            (Table, _style) = (table, style);
            int Number(XElement? e, string name, int missing) => int.TryParse((string?)e?.Attribute(name), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : missing;
            var place = table.Element("location");
            _headings = Math.Clamp(Number(place, "firstDataRow", 1), 0, table.Body.Rows);
            _labels = Math.Clamp(Number(place, "firstDataCol", 1), 0, table.Body.Cols);
            var info = table.Element("pivotTableStyleInfo");
            (_rowHeaders, _colHeaders) = (Sheet.Flag(info, "showRowHeaders", false), Sheet.Flag(info, "showColHeaders", false));
            (_rowStripes, _colStripes, _lastColumn) = (Sheet.Flag(info, "showRowStripes", false), Sheet.Flag(info, "showColStripes", false), Sheet.Flag(info, "showLastColumn", false));
            _rows = Lines("rowItems", "rowFields", table.Body.Rows - _headings);
            _cols = Lines("colItems", "colFields", table.Body.Cols - _labels);
        }

        public PivotTable Table { get; }

        private (Line, int, int)[] Lines(string items, string fields, int count)
        {
            var lines = new (Line, int, int)[count];
            var last = (Table.Element(fields)?.Elements().Count() ?? 1) - 1;
            var at = 0;
            var stripe = 0;
            foreach (var e in Table.Element(items)?.Elements() ?? [])
            {
                if (at >= count)
                {
                    break;
                }
                int.TryParse((string?)e.Attribute("r"), out var same);
                var level = Math.Max(0, same + e.Elements().Count(x => x.Name.LocalName == "x") - 1);
                var kind = (string?)e.Attribute("t") switch
                {
                    null or "data" => items == "rowItems" && level < last ? Line.Heading : Line.Data,
                    "grand" => Line.Total,
                    "blank" => Line.Blank,
                    _ => Line.Subtotal,
                };
                stripe = kind == Line.Data ? stripe + 1 : 0;
                lines[at++] = (kind, level, Math.Max(0, stripe - 1));
            }
            return lines;
        }

        private int Size(PivotPart stripe) => Math.Clamp(_style[stripe]?.Size ?? 1, 1, 9);

        public StyleChange? At(int row, int col)
        {
            var body = Table.Body;
            Spot spot;
            if (row < body.Row1)
            {
                var pages = Table.PageCells!.Value;
                spot = new Spot(col == pages.Col1 ? Line.PageLabel : Line.PageValue, 0, 0, Line.Data, 0, 0, false, row == pages.Row1, row == pages.Row2, true, true, false);
            }
            else
            {
                var (r, c) = (row - body.Row1 - _headings, col - body.Col1 - _labels);
                var line = r < 0 ? (Kind: Line.Header, Level: 0, Stripe: 0) : _rows[r];
                var across = c < 0 ? (Kind: Line.Data, Level: 0, Stripe: 0) : _cols[c];
                var (stripes, columns) = (Size(PivotPart.FirstRowStripe) + Size(PivotPart.SecondRowStripe), Size(PivotPart.FirstColumnStripe) + Size(PivotPart.SecondColumnStripe));
                spot = new Spot(line.Kind, line.Level, _rowStripes ? line.Stripe % stripes : 0, across.Kind, across.Level, _colStripes ? across.Stripe % columns : 0, c < 0, row == body.Row1, row == body.Row2, col == body.Col1, col == body.Col2, r == 0);
            }
            return _known.TryGetValue(spot, out var known) ? known : _known[spot] = Work(spot, col - body.Col1);
        }

        private StyleChange? Work(Spot s, int column)
        {
            var look = new StyleChange();
            void Lay(PivotPart part, bool top, bool bottom, bool left, bool right, bool inner = false)
            {
                if (_style[part] is not { } p)
                {
                    return;
                }
                look = (p.Look with
                {
                    Top = top ? p.Look.Top : inner ? p.Horizontal : null, Bottom = bottom ? p.Look.Bottom : null, Left = left ? p.Look.Left : inner ? p.Vertical : null, Right = right ? p.Look.Right : null,
                }).Before(look);
            }
            if (s.Row is Line.PageLabel or Line.PageValue)
            {
                Lay(s.Row == Line.PageLabel ? PivotPart.PageFieldLabels : PivotPart.PageFieldValues, true, true, true, true);
                return look == new StyleChange() ? null : look;
            }
            Lay(PivotPart.WholeTable, s.Top, s.Bottom, s.Left, s.Right, !s.UnderHeader && s.Row != Line.Header);
            if (s.Row == Line.Data && !s.Label && s.Col == Line.Data && _colStripes)
            {
                Lay(s.ColStripe < Size(PivotPart.FirstColumnStripe) ? PivotPart.FirstColumnStripe : PivotPart.SecondColumnStripe, false, false, true, true);
            }
            if (s.Row == Line.Data && _rowStripes)
            {
                Lay(s.Stripe < Size(PivotPart.FirstRowStripe) ? PivotPart.FirstRowStripe : PivotPart.SecondRowStripe, true, true, false, false);
            }
            if (s.Label && _rowHeaders && s.Row != Line.Header)
            {
                Lay(PivotPart.FirstColumn, false, false, s.Left, true);
            }
            if (s.Row == Line.Header && _colHeaders)
            {
                Lay(PivotPart.HeaderRow, s.Top, HeaderEnds(s), s.Left, s.Right);
                if (column == 0 && s.Top)
                {
                    Lay(PivotPart.FirstHeaderCell, true, true, true, true);
                }
            }
            static PivotPart Nth(PivotPart first, int level) => first + Math.Min(level, 2);
            if (s.Col == Line.Subtotal && s.Row != Line.Header)
            {
                Lay(Nth(PivotPart.FirstSubtotalColumn, s.ColLevel), false, false, true, true);
            }
            switch (s.Row)
            {
                case Line.Blank:
                    Lay(PivotPart.BlankRow, true, true, s.Left, s.Right);
                    break;
                case Line.Subtotal:
                    Lay(Nth(PivotPart.FirstSubtotalRow, s.Level), true, true, s.Left, s.Right);
                    break;
                case Line.Heading when _rowHeaders:
                    Lay(Nth(PivotPart.FirstRowSubheading, s.Level), true, true, s.Left, s.Right);
                    break;
            }
            if (s.Col == Line.Total && _lastColumn && _cols.Length > 1)
            {
                Lay(PivotPart.LastColumn, s.Top, s.Bottom, true, true);
            }
            if (s.Row == Line.Total)
            {
                Lay(PivotPart.TotalRow, true, true, s.Left, s.Right);
            }
            return look == new StyleChange() ? null : look;
        }

        /// <summary>The line under the header belongs under its last row only.</summary>
        private bool HeaderEnds(Spot s) => _headings == 1 || !s.Top && _headings == 2;
    }
}
