// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;

namespace Matrix.Sheets.Model;

/// <summary>The parts of a table a style can say something about, in the order they are laid over each other.</summary>
public enum TablePart
{
    WholeTable, FirstColumnStripe, SecondColumnStripe, FirstRowStripe, SecondRowStripe, LastColumn, FirstColumn, HeaderRow, TotalRow, FirstHeaderCell, LastHeaderCell, FirstTotalCell, LastTotalCell,
}

/// <summary>What a style says about a part of the table; its borders are those around the part.</summary>
/// <param name="Look">The colours, the font and the borders around the part.</param>
/// <param name="Vertical">The lines between the columns inside.</param>
/// <param name="Horizontal">The lines between the rows inside.</param>
/// <param name="Size">For stripes: how many rows or columns one of them has.</param>
public sealed record PartLook(StyleChange Look, Edge? Vertical = null, Edge? Horizontal = null, int Size = 1);

/// <summary>A table style: one of Excel's own, or one the file brings.</summary>
public sealed record TableStyle(string Name, IReadOnlyDictionary<TablePart, PartLook> Parts)
{
    public PartLook? this[TablePart part] => Parts.GetValueOrDefault(part);
}

/// <summary>
/// Excel's own table styles. A file only names them, so every program has to know how they look; these are made after
/// their description from the colours of the workbook's theme and come close to Excel's.
/// </summary>
public static class BuiltInTableStyles
{
    public const string Default = "TableStyleMedium2";

    private static readonly (string Group, int Count)[] Groups = [("Light", 21), ("Medium", 28), ("Dark", 11)];

    /// <summary>The style with a name such as "TableStyleMedium2"; null when Excel has none like that.</summary>
    public static TableStyle? Find(string name, Palette colors)
    {
        foreach (var (group, count) in Groups)
        {
            var stem = "TableStyle" + group;
            if (name.StartsWith(stem, StringComparison.OrdinalIgnoreCase) && int.TryParse(name.AsSpan(stem.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n >= 1 && n <= count)
            {
                return new TableStyle(name, group switch { "Light" => Light(n - 1, colors), "Medium" => Medium(n - 1, colors), _ => Dark(n - 1, colors) });
            }
        }
        return null;
    }

    private static Edge Line(Rgb color, LineStyle style = LineStyle.Thin) => new(style, color);

    /// <summary>
    /// A fill with the text on it. Excel writes white on its yellow and on its light grey, too; here the text of the
    /// built-in styles is one that can be read.
    /// </summary>
    private static StyleChange Fill(Rgb back, Rgb? text = null, bool? bold = null) =>
        new() { Fill = back.Value, Color = (text is not { } t || Rgb.Contrast(t, back) >= 3 ? text : Rgb.Contrast(Rgb.Black, back) > Rgb.Contrast(Rgb.White, back) ? Rgb.Black : Rgb.White)?.Value, Bold = bold };

    /// <summary>A colour for text, darkened until it can be read on a pale background.</summary>
    private static Rgb Ink(Rgb color, Rgb back)
    {
        for (var i = 0; i < 9 && Rgb.Contrast(color, back) < 4.5; i++)
        {
            color = color.Tint(-0.15);
        }
        return color;
    }

    private static StyleChange Box(StyleChange look, Edge edge) => look with { Left = edge, Right = edge, Top = edge, Bottom = edge };

    /// <summary>The colour of the seven styles of a group: the text colour of the theme, then its six accents.</summary>
    public static Rgb Tone(int i, Palette colors) => colors.Theme(i == 0 ? 1 : 3 + i);

    private static readonly StyleChange Bold = new() { Bold = true };

    private static Dictionary<TablePart, PartLook> Make(PartLook whole, PartLook header, PartLook total, PartLook column, PartLook rowStripe, PartLook columnStripe) => new()
    {
        [TablePart.WholeTable] = whole, [TablePart.HeaderRow] = header, [TablePart.TotalRow] = total, [TablePart.FirstColumn] = column, [TablePart.LastColumn] = column,
        [TablePart.FirstRowStripe] = rowStripe, [TablePart.FirstColumnStripe] = columnStripe,
    };

    private static Dictionary<TablePart, PartLook> Light(int n, Palette colors)
    {
        var (row, i) = (n / 7, n % 7);
        Rgb k = Tone(i, colors), paper = colors.Theme(0);
        var stripe = new PartLook(Fill(i == 0 ? paper.Tint(-0.15) : k.Tint(0.8)));
        switch (row)
        {
            case 0:
                var text = i == 0 ? new StyleChange() : new StyleChange { Color = Ink(k.Tint(-0.25), k.Tint(0.8)).Value };
                return Make(new(text with { Top = Line(k), Bottom = Line(k) }), new(Bold with { Bottom = Line(k) }), new(Bold with { Top = Line(k) }), new(Bold), stripe, stripe);
            case 1:
                return Make(new(Box(new StyleChange(), Line(k))), new(Fill(k, paper, true)), new(Bold with { Top = Line(k, LineStyle.Double) }), new(Bold),
                    new(new StyleChange { Top = Line(k), Bottom = Line(k) }), new(new StyleChange { Left = Line(k), Right = Line(k) }));
            default:
                return Make(new(Box(new StyleChange(), Line(k)), Line(k), Line(k)), new(Bold with { Bottom = Line(k, LineStyle.Medium) }), new(Bold with { Top = Line(k, LineStyle.Double) }), new(Bold), stripe, stripe);
        }
    }

    private static Dictionary<TablePart, PartLook> Medium(int n, Palette colors)
    {
        var (row, i) = (n / 7, n % 7);
        Rgb k = Tone(i, colors), paper = colors.Theme(0), ink = colors.Theme(1);
        Rgb pale = i == 0 ? paper.Tint(-0.15) : k.Tint(0.8), deeper = i == 0 ? paper.Tint(-0.35) : k.Tint(0.6), soft = i == 0 ? k : k.Tint(0.4);
        switch (row)
        {
            case 0:
                return Make(new(Box(new StyleChange(), Line(soft)), null, Line(soft)), new(Fill(k, paper, true)), new(Bold with { Top = Line(k, LineStyle.Double) }), new(Bold), new(Fill(pale)), new(Fill(pale)));
            case 1:
                var white = Line(paper);
                var strong = Fill(k, paper, true);
                return Make(new(Fill(pale), white, white), new(strong with { Bottom = Line(paper, LineStyle.Thick) }), new(strong with { Top = Line(paper, LineStyle.Thick) }), new(strong), new(Fill(deeper)), new(Fill(deeper)));
            case 2:
                var grey = new PartLook(Fill(paper.Tint(-0.15)));
                return Make(new(new StyleChange { Top = Line(ink, LineStyle.Medium), Bottom = Line(ink, LineStyle.Medium) }), new(Fill(k, paper, true) with { Bottom = Line(ink, LineStyle.Medium) }),
                    new(new StyleChange { Top = Line(ink, LineStyle.Double) }), new(Fill(k, paper, true)), grey, grey);
            default:
                return Make(new(Box(Fill(pale), Line(soft)), Line(soft), Line(soft)), new(Bold), new(Bold with { Top = Line(k, LineStyle.Medium) }), new(Bold), new(Fill(deeper)), new(Fill(deeper)));
        }
    }

    private static Dictionary<TablePart, PartLook> Dark(int n, Palette colors)
    {
        Rgb paper = colors.Theme(0), ink = colors.Theme(1);
        if (n < 7)
        {
            var k = Tone(n, colors);
            // Black gets lighter shades where the accents get darker ones.
            Rgb whole = n == 0 ? k.Tint(0.45) : k, stripe = n == 0 ? k.Tint(0.25) : k.Tint(-0.25), last = n == 0 ? k.Tint(0.15) : k.Tint(-0.5);
            var line = Line(paper, LineStyle.Medium);
            var parts = Make(new(Fill(whole, paper)), new(Fill(ink, paper, true) with { Bottom = line }), new(Fill(last, paper, true) with { Top = line }), new(Fill(stripe, paper, true)), new(Fill(stripe)), new(Fill(stripe)));
            parts[TablePart.FirstColumn] = new(Fill(stripe, paper, true) with { Right = line });
            parts[TablePart.LastColumn] = new(Fill(stripe, paper, true) with { Left = line });
            return parts;
        }
        // Two accents beside each other: one for the rows, one for the header.
        var pair = n - 7;
        Rgb rows = pair == 0 ? ink : colors.Theme(2 + (2 * pair)), head = pair == 0 ? ink : colors.Theme(3 + (2 * pair));
        var band = new PartLook(Fill(pair == 0 ? paper.Tint(-0.35) : rows.Tint(0.6)));
        return Make(new(Fill(pair == 0 ? paper.Tint(-0.15) : rows.Tint(0.8))), new(Fill(head, paper, true)), new(Bold with { Top = Line(ink, LineStyle.Double) }), new(Bold), band, band);
    }
}

/// <summary>
/// What the styles of its tables and pivot tables give to the cells of a sheet: header, stripes, totals. Rows that are hidden (by a
/// filter) are not counted, so the stripes alternate as they are seen.
/// </summary>
public sealed class TableLooks
{
    private readonly Sheet _sheet;
    private readonly IReadOnlyList<TableInfo> _all;
    private readonly int _version;
    private readonly List<Drawn> _tables = [];
    private readonly Pivots.SheetPivots _pivots;
    private readonly Dictionary<StyleChange, Given> _pivotLooks = [];

    internal TableLooks(Sheet sheet)
    {
        _sheet = sheet;
        _pivots = sheet.Pivots;
        _all = sheet.Book.Tables;
        _version = sheet.Book.Calculator.Version;
        foreach (var t in _all)
        {
            if (t.Sheet == sheet && sheet.Book.Styles.TableStyle(t.StyleName) is { Parts.Count: > 0 } style)
            {
                _tables.Add(new Drawn(sheet, t, style));
            }
        }
    }

    internal bool IsCurrent => ReferenceEquals(_all, _sheet.Book.Tables) && ReferenceEquals(_pivots, _sheet.Pivots) && _version == _sheet.Book.Calculator.Version;

    public bool IsEmpty => _tables.Count == 0 && _pivots.Looks.IsEmpty;

    // Only something to stand on: samples have no cells.
    private static readonly Lazy<Sheet> SampleSheet = new(() => Workbook.Create(CultureInfo.InvariantCulture, "x").Sheets[0]);

    /// <summary>What a style gives to the cells of a small table with a header, for showing how it looks.</summary>
    public static StyleChange?[,] Sample(TableStyle style, int rows, int cols, bool rowStripes, bool columnStripes, bool firstColumn, bool lastColumn)
    {
        var n = Sheet.Ns;
        static int On(bool b) => b ? 1 : 0;
        var table = new TableInfo("", SampleSheet.Value, new XElement(n + "table", new XAttribute("ref", A1.Range(new Area(0, 0, rows - 1, cols - 1))), new XElement(n + "tableStyleInfo", new XAttribute("showRowStripes", On(rowStripes)), new XAttribute("showColumnStripes", On(columnStripes)),
            new XAttribute("showFirstColumn", On(firstColumn)), new XAttribute("showLastColumn", On(lastColumn)))));
        var drawn = new Drawn(SampleSheet.Value, table, style);
        var looks = new StyleChange?[rows, cols];
        for (var r = 0; r < rows; r++)
        {
            for (var c = 0; c < cols; c++)
            {
                looks[r, c] = drawn.At(r, c)?.Look;
            }
        }
        return looks;
    }

    /// <summary>The areas that look different from plain cells.</summary>
    public IEnumerable<Area> Areas => _tables.Select(t => t.Table.Area).Concat(_pivots.Looks.Areas);

    /// <summary>What the table a cell is in gives to it; null outside tables.</summary>
    public StyleChange? At(int row, int col) => Find(row, col)?.Look;

    /// <summary>The look of a cell with a format of its own inside a table; null outside tables.</summary>
    internal CellStyle? At(int row, int col, int style)
    {
        if (Find(row, col) is not { } given)
        {
            return null;
        }
        if (!given.Made.TryGetValue(style, out var look))
        {
            given.Made[style] = look = _sheet.Book.Styles[style].Over(given.Look);
        }
        return look;
    }

    private Given? Find(int row, int col)
    {
        foreach (var t in _tables)
        {
            if (t.Table.Area.Contains(row, col))
            {
                return t.At(row, col);
            }
        }
        if (_pivots.Looks.IsEmpty || _pivots.Looks.At(row, col) is not { } look)
        {
            return null;
        }
        return _pivotLooks.TryGetValue(look, out var given) ? given : _pivotLooks[look] = new Given(look);
    }

    /// <summary>What a kind of cell gets, and the formats it has been joined with.</summary>
    private sealed record Given(StyleChange Look)
    {
        public Dictionary<int, CellStyle> Made { get; } = [];
    }

    /// <summary>A place in the table as the style sees it; "N" counts the visible rows of data.</summary>
    private readonly record struct Spot(TablePart Row, int N, bool First, bool Last, int Col);

    private sealed class Drawn
    {
        private const int Sides = 4;

        private readonly TableStyle _style;
        private readonly int _rowCycle;
        private readonly int _columnCycle;

        /// <summary>For each row of data its number among the visible ones; null when none is hidden.</summary>
        private readonly int[]? _numbers;
        private readonly int _visible;
        private readonly Dictionary<Spot, Given?> _known = [];

        public Drawn(Sheet sheet, TableInfo table, TableStyle style)
        {
            (Table, _style) = (table, style);
            _rowCycle = table.RowStripes ? Size(TablePart.FirstRowStripe) + Size(TablePart.SecondRowStripe) : 1;
            _columnCycle = table.ColumnStripes ? Size(TablePart.FirstColumnStripe) + Size(TablePart.SecondColumnStripe) : 1;
            var data = table.DataArea;
            _visible = data.Rows;
            if (sheet.Cells.Rows(data.Row1, data.Row2).Any(r => r.Data.Props.Hidden))
            {
                _numbers = new int[data.Rows];
                foreach (var (r, d) in sheet.Cells.Rows(data.Row1, data.Row2))
                {
                    _numbers[r - data.Row1] = d.Props.Hidden ? -1 : 0;
                }
                _visible = 0;
                for (var i = 0; i < _numbers.Length; i++)
                {
                    _visible += _numbers[i] = _numbers[i] < 0 ? 0 : 1;
                    _numbers[i] = Math.Max(0, _visible - 1);
                }
            }
        }

        public TableInfo Table { get; }

        private int Size(TablePart stripe) => Math.Clamp(_style[stripe]?.Size ?? 1, 1, 9);

        public Given? At(int row, int col)
        {
            var (area, data) = (Table.Area, Table.DataArea);
            var c = col - area.Col1;
            if (Table.HeaderRows > 0 && row == area.Row1)
            {
                return At(new Spot(TablePart.HeaderRow, 0, false, false, c));
            }
            if (row > data.Row2)
            {
                return At(new Spot(TablePart.TotalRow, 0, false, false, c));
            }
            return At(Data(_numbers?[row - data.Row1] ?? row - data.Row1, c));
        }

        /// <summary>Rows at the same place among the stripes look the same, except the first and the last one.</summary>
        private Spot Data(int n, int c) => new(TablePart.WholeTable, n % _rowCycle, n == 0, n >= _visible - 1, c);

        private Given? At(Spot s) => _known.TryGetValue(s, out var known) ? known : _known[s] = Work(s);

        private Given? Work(Spot s)
        {
            var edges = new (Edge? Edge, TablePart From)[Sides];
            var look = Raw(s, edges);
            // Where two cells meet, each may have a line for the other; the one of the part laid on top is drawn.
            var others = new (Edge? Edge, TablePart From)[Sides];
            for (var side = 0; side < Sides; side++)
            {
                if (Beside(s, side) is not { } next)
                {
                    continue;
                }
                Array.Clear(others);
                Raw(next, others);
                var (own, other) = (edges[side], others[side ^ 1]);
                if (other.Edge is { Visible: true } && own.Edge != other.Edge && (own.Edge is not { Visible: true } || other.From > own.From || other.From == own.From && side is 0 or 2))
                {
                    edges[side].Edge = null;
                }
            }
            look = look with { Top = edges[0].Edge, Bottom = edges[1].Edge, Left = edges[2].Edge, Right = edges[3].Edge };
            return look == new StyleChange() ? null : new Given(look);
        }

        /// <summary>The cell above, below, on the left or on the right; null outside the table.</summary>
        private Spot? Beside(Spot s, int side)
        {
            if (side >= 2)
            {
                var c = s.Col + (side == 2 ? -1 : 1);
                return c < 0 || c >= Table.Area.Cols ? null : s with { Col = c };
            }
            var last = Math.Max(0, _visible - 1);
            switch (s.Row)
            {
                case TablePart.HeaderRow:
                    return side == 0 ? null : Data(0, s.Col);
                case TablePart.TotalRow:
                    return side == 0 ? Data(last, s.Col) : null;
                default:
                    if (side == 0)
                    {
                        // Counted within the stripes the row above is one step back.
                        return !s.First ? new Spot(TablePart.WholeTable, (s.N + _rowCycle - 1) % _rowCycle, false, false, s.Col) : Table.HeaderRows > 0 ? new Spot(TablePart.HeaderRow, 0, false, false, s.Col) : null;
                    }
                    return !s.Last ? new Spot(TablePart.WholeTable, (s.N + 1) % _rowCycle, false, false, s.Col) : Table.TotalsRows > 0 ? new Spot(TablePart.TotalRow, 0, false, false, s.Col) : null;
            }
        }

        /// <summary>The parts of the style over each other; the borders are put into "edges" with the part each comes from.</summary>
        private StyleChange Raw(Spot s, (Edge? Edge, TablePart From)[] edges)
        {
            var look = new StyleChange();
            int cols = Table.Area.Cols, c = s.Col;
            var data = s.Row == TablePart.WholeTable;
            bool top = s.Row == TablePart.HeaderRow || data && s.First && Table.HeaderRows == 0, bottom = s.Row == TablePart.TotalRow || data && s.Last && Table.TotalsRows == 0;
            for (var part = TablePart.WholeTable; part <= TablePart.LastTotalCell; part++)
            {
                if (_style[part] is not { } p)
                {
                    continue;
                }
                bool first = c == 0, last = c == cols - 1;
                (bool Top, bool Bottom, bool Left, bool Right)? ends = part switch
                {
                    TablePart.WholeTable => (top, bottom, first, last),
                    TablePart.FirstColumnStripe or TablePart.SecondColumnStripe when data && Table.ColumnStripes => Stripe(part, c % _columnCycle, TablePart.FirstColumnStripe) is var (a, b) ? (s.First, s.Last, a, b || last) : null,
                    TablePart.FirstRowStripe or TablePart.SecondRowStripe when data && Table.RowStripes => Stripe(part, s.N, TablePart.FirstRowStripe) is var (a, b) ? (a, b || s.Last, first, last) : null,
                    TablePart.LastColumn when last && Table.LastColumn => (top, bottom, true, true),
                    TablePart.FirstColumn when first && Table.FirstColumn => (top, bottom, true, true),
                    TablePart.HeaderRow or TablePart.TotalRow when s.Row == part => (true, true, first, last),
                    TablePart.FirstHeaderCell when s.Row == TablePart.HeaderRow && first && Table.FirstColumn => (true, true, true, true),
                    TablePart.LastHeaderCell when s.Row == TablePart.HeaderRow && last && Table.LastColumn => (true, true, true, true),
                    TablePart.FirstTotalCell when s.Row == TablePart.TotalRow && first && Table.FirstColumn => (true, true, true, true),
                    TablePart.LastTotalCell when s.Row == TablePart.TotalRow && last && Table.LastColumn => (true, true, true, true),
                    _ => null,
                };
                if (ends is not var (t, u, l, r))
                {
                    continue;
                }
                look = (p.Look with { Top = null, Bottom = null, Left = null, Right = null }).Before(look);
                Put(0, t ? p.Look.Top : p.Horizontal);
                Put(1, u ? p.Look.Bottom : p.Horizontal);
                Put(2, l ? p.Look.Left : p.Vertical);
                Put(3, r ? p.Look.Right : p.Vertical);

                void Put(int side, Edge? edge)
                {
                    if (edge is not null)
                    {
                        edges[side] = (edge, part);
                    }
                }
            }
            return look;
        }

        /// <summary>Whether a row or column is in a stripe, and at which end of it.</summary>
        private (bool First, bool Last)? Stripe(TablePart part, int at, TablePart first)
        {
            var before = part == first ? 0 : Size(first);
            var size = Size(part);
            return at >= before && at < before + size ? (at == before, at == before + size - 1) : null;
        }
    }
}
