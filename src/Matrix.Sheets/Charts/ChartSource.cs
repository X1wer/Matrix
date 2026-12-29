// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Charts;

/// <summary>
/// The cells a chart takes its data from, as rows and columns of one sheet, and what they are for. The first rows may be
/// headings and the first columns names; the rest are numbers.
/// </summary>
/// <param name="Sheet">The sheet they are on.</param>
/// <param name="Rows">The rows, headings first.</param>
/// <param name="Cols">The columns, names first.</param>
/// <param name="Top">How many of the rows are headings.</param>
/// <param name="Left">How many of the columns are names.</param>
/// <param name="InRows">Every row is a series; otherwise every column is one.</param>
public sealed record ChartSource(Sheet Sheet, IReadOnlyList<int> Rows, IReadOnlyList<int> Cols, int Top, int Left, bool InRows)
{
    /// <summary>More series than this no chart can have.</summary>
    public const int MaxSeries = 255;

    /// <summary>All columns of names there are, the outermost first, where only one of them is among the labels: a treemap has use for all of them.</summary>
    public IReadOnlyList<int> Levels { get; init; } = [];

    /// <summary>A text standing alone above the list: what it is about.</summary>
    public string Caption { get; init; } = "";

    /// <summary>The columns (or rows) that are drawn, each of them a series.</summary>
    public IReadOnlyList<int> Lines => InRows ? [.. Rows.Skip(Top)] : [.. Cols.Skip(Left)];

    /// <summary>The rows (or columns) a series has its values in.</summary>
    public IReadOnlyList<int> Points => InRows ? [.. Cols.Skip(Left)] : [.. Rows.Skip(Top)];

    /// <summary>The rows (or columns) with the names of the series.</summary>
    public IReadOnlyList<int> Names => InRows ? [.. Cols.Take(Left)] : [.. Rows.Take(Top)];

    /// <summary>The columns (or rows) with the names of the points.</summary>
    public IReadOnlyList<int> Labels => InRows ? [.. Rows.Take(Top)] : [.. Cols.Take(Left)];

    /// <summary>The same cells with other series drawn.</summary>
    public ChartSource Only(IEnumerable<int> lines) => InRows ? this with { Rows = [.. Rows.Take(Top), .. lines] } : this with { Cols = [.. Cols.Take(Left), .. lines] };

    /// <summary>The same cells with the series in the other direction.</summary>
    public ChartSource Turned => this with { InRows = !InRows };

    /// <summary>The beginning of it: enough to see what a kind of chart looks like.</summary>
    public ChartSource Small(int lines, int points)
    {
        IEnumerable<int> l = Lines.Take(lines), p = Points.Take(points);
        return InRows ? this with { Rows = [.. Labels, .. l], Cols = [.. Names, .. p] } : this with { Rows = [.. Names, .. p], Cols = [.. Labels, .. l] };
    }

    /// <summary>What a kind of chart makes of it: points in both directions need numbers for the one across, too.</summary>
    public ChartSource For(ChartForm form)
    {
        if (form.IsTree && !InRows && Levels.Count > Left)
        {
            return this with { Cols = [.. Levels, .. Lines], Left = Levels.Count };
        }
        if (form.Kind == ChartKind.Stock)
        {
            return Lines.Count < 3 ? this : Only(Prices.Select(p => p.Line));
        }
        if (form.IsSurface && Labels.Count == 0 && Lines.Count > form.Least && IsRising(Lines[0]))
        {
            // Hours, years or sizes in the first column are the names of the places, not heights.
            return InRows ? this with { Top = 1 } : this with { Left = 1 };
        }
        // Of bubbles there have to be a height and a size left when the first line goes across.
        if (!form.IsPoints || Lines.Count < (form.Kind == ChartKind.Bubble ? 3 : 2) || Labels.Count > 0 && LabelsAreNumbers)
        {
            return this;
        }
        return InRows ? this with { Rows = [.. Lines], Top = 1 } : this with { Cols = [.. Lines], Left = 1 };
    }

    /// <summary>The series a kind of chart makes of the lines: of bubbles two lines are one series, the second one says how large they are.</summary>
    public IReadOnlyList<(int Line, int? Size)> SeriesFor(ChartKind kind) => kind == ChartKind.Bubble ? [.. Lines.Chunk(2).Select(p => (p[0], p.Length > 1 ? p[1] : (int?)null))] : [.. Lines.Select(l => (l, (int?)null))];

    /// <summary>
    /// Which line is which price of a stock, in the order Excel wants them. The headings tell it; without telling headings the usual order counts:
    /// opening, highest, lowest, closing price, before them how many were sold. Empty when there are fewer than three lines.
    /// </summary>
    public IReadOnlyList<(PriceRole Role, int Line)> Prices
    {
        get
        {
            if (Lines.Count < 3)
            {
                return [];
            }
            var (found, told) = (NamedPrices, ToldPrices);
            if (found.Count == 0)
            {
                double Size(int line) => Points.Take(1000).Select(p => At(line, p)).Where(v => v.IsNumber).Select(v => Math.Abs(v.Number)).DefaultIfEmpty(0).Average();
                List<int> all = [.. Lines];
                // How many were sold are quite other numbers than what they cost.
                var hasVolume = all.Count > 4 || all.Count == 4 && (Size(all[0]) > 5 * Size(all[1]) || Size(all[0]) < Size(all[1]) / 5);
                PriceRole[] order = all.Count switch { 3 => [PriceRole.High, PriceRole.Low, PriceRole.Close], 4 when hasVolume => [PriceRole.Volume, PriceRole.High, PriceRole.Low, PriceRole.Close], 4 => [PriceRole.Open, PriceRole.High, PriceRole.Low, PriceRole.Close], _ => [PriceRole.Volume, PriceRole.Open, PriceRole.High, PriceRole.Low, PriceRole.Close] };
                found = order.Zip(all).ToDictionary(p => p.First, p => p.Second);
                if (Size(found[PriceRole.High]) < Size(found[PriceRole.Low]))
                {
                    (found[PriceRole.High], found[PriceRole.Low]) = (found[PriceRole.Low], found[PriceRole.High]);
                }
                if (found.Any(p => told.Any(t => t.Value == p.Value && t.Key != p.Key)))
                {
                    // The opening price or how many were sold is not the highest price, however few columns there are.
                    return [];
                }
            }
            return [.. found.OrderBy(p => p.Key).Select(p => (p.Key, p.Value))];
        }
    }

    /// <summary>The prices the headings tell; empty when they do not tell the highest, the lowest and the closing one.</summary>
    private Dictionary<PriceRole, int> NamedPrices => ToldPrices is var found && found.ContainsKey(PriceRole.High) && found.ContainsKey(PriceRole.Low) && found.ContainsKey(PriceRole.Close) ? found : [];

    /// <summary>What the headings tell, be it enough or not.</summary>
    private Dictionary<PriceRole, int> ToldPrices
    {
        get
        {
            var free = Lines.Take(MaxSeries).Select(l => (Line: l, Name: (TitleOf(l) ?? "").ToLowerInvariant())).ToList();
            var found = new Dictionary<PriceRole, int>();
            foreach (var (role, words) in PriceWords)
            {
                if (free.FindIndex(l => words.Any(w => l.Name.Contains(w, StringComparison.Ordinal))) is >= 0 and var i)
                {
                    found[role] = free[i].Line;
                    free.RemoveAt(i);
                }
            }
            return found;
        }
    }

    /// <summary>The headings tell that these are the prices of a stock.</summary>
    public bool IsOfPrices => Lines.Count >= 3 && NamedPrices.Count > 0;

    /// <summary>How headings name the prices, in Hungarian and English; the ones that could be mistaken for another come first.</summary>
    private static readonly (PriceRole Role, string[] Words)[] PriceWords =
    [
        (PriceRole.Volume, ["forgalom", "volume", "darab", "kötés"]), (PriceRole.Close, ["záró", "zár", "close", "utolsó", "last"]), (PriceRole.Open, ["nyitó", "nyit", "open"]),
        (PriceRole.High, ["legmagas", "maximum", "max", "high", "csúcs", "legnagyobb", "legdrág"]), (PriceRole.Low, ["legalacsony", "minimum", "min", "low", "mély", "legkisebb", "legolcs"]),
    ];

    /// <summary>The points are named by numbers or dates.</summary>
    public bool LabelsAreNumbers => Labels.Count == 1 && !Points.Take(1000).Any(p => At(Labels[0], p).IsText) && Points.Take(1000).Any(p => At(Labels[0], p).IsNumber);

    private bool IsRising(int line)
    {
        List<CellValue> all = [.. Points.Take(1000).Select(p => At(line, p))];
        return all.Count > 1 && all.TrueForAll(v => v.IsNumber) && all.Zip(all.Skip(1)).All(p => p.Second.Number > p.First.Number);
    }

    private CellValue At(int line, int point) => InRows ? Sheet.ValueAt(line, point) : Sheet.ValueAt(point, line);

    // ---- As it is written into a chart ----

    internal string ValuesOf(int line) => Write(Areas([line], Points));

    internal string? NameOf(int line) => Names.Count > 0 ? Write(Areas([line], Names)) : null;

    internal string? Categories => Labels.Count > 0 ? Write(Areas(Labels, Points)) : null;

    /// <summary>The cells of a line as one rectangle; null when they are apart.</summary>
    public Area? AreaOf(int line) => Areas([line], Points) is [var only] ? only : null;

    /// <summary>The rectangles in which some lines and some points meet.</summary>
    private IReadOnlyList<Area> Areas(IReadOnlyList<int> lines, IReadOnlyList<int> points) => InRows ? Rectangles(lines, points) : Rectangles(points, lines);

    private string Write(IReadOnlyList<Area> areas)
    {
        var sheet = Printer.SheetPrefix(new SheetSpec(Sheet.Name));
        return areas is [var only] ? sheet + A1.AbsRange(only) : "(" + string.Join(",", areas.Select(a => sheet + A1.AbsRange(a))) + ")";
    }

    // ---- As people read and write it ----

    /// <summary>All of its cells: "A1:D7", or "A1:A7; C1:C7".</summary>
    public string Address => string.Join("; ", Rectangles(Rows, Cols).Select(A1.Range));

    /// <summary>The rectangle around all of it.</summary>
    public Area Around => new(Rows.Min(), Cols.Min(), Rows.Max(), Cols.Max());

    public IReadOnlyList<Area> AllAreas => Rectangles(Rows, Cols);

    private static IReadOnlyList<Area> Rectangles(IReadOnlyList<int> rows, IReadOnlyList<int> cols) =>
        [.. from c in Runs(cols) from r in Runs(rows) select new Area(r.First, c.First, r.Last, c.Last)];

    private static List<(int First, int Last)> Runs(IReadOnlyList<int> numbers)
    {
        var runs = new List<(int First, int Last)>();
        foreach (var n in numbers)
        {
            if (runs.Count > 0 && runs[^1].Last == n - 1)
            {
                runs[^1] = (runs[^1].First, n);
            }
            else
            {
                runs.Add((n, n));
            }
        }
        return runs;
    }

    // ---- As it stands in a chart ----

    /// <summary>
    /// Where a chart has its data from; null when it is not a plain block of cells: names, other files, series from
    /// different places, a pivot table.
    /// </summary>
    public static ChartSource? Of(Chart chart, Sheet home)
    {
        var series = chart.Groups.SelectMany(g => g.Series).ToList();
        if (series.Count == 0 || chart.IsTied)
        {
            return null;
        }
        var values = series.Select(s => AreasOf(s.ValueXml, home)).ToList();
        if (values.Exists(v => v is null) || values.Exists(v => v!.Value.Sheet != values[0]!.Value.Sheet))
        {
            return null;
        }
        var sheet = values[0]!.Value.Sheet;
        var names = series.Select(s => AreasOf(s.NameXml, home)).ToList();
        var labels = series.Select(s => AreasOf(s.CategoryXml, home)).ToList();
        if (chart.Groups.Count > 1)
        {
            // Points over the names of columns have none of their own.
            var named = labels.Find(l => l is not null);
            labels = [.. labels.Zip(chart.Groups.SelectMany(g => g.Series.Select(_ => g.Kind)), (l, kind) => l is null && kind == ChartKind.Scatter ? named : l)];
        }
        // A series needs no name or categories, but what it has must be a place in the same sheet.
        if (series.Where((s, i) => s.NameXml is not null && names[i]?.Sheet != sheet || s.CategoryXml is not null && labels[i]?.Sheet != sheet).Any())
        {
            return null;
        }
        // The sizes of bubbles stand in lines of their own, each behind that of the heights.
        var sizes = series.Select(s => AreasOf(s.SizeXml, home)).ToList();
        if (series.Where((s, i) => s.SizeXml is not null && sizes[i]?.Sheet != sheet).Any() || sizes.Exists(s => s is null) && sizes.Exists(s => s is not null) && sizes.FindIndex(s => s is null) != sizes.Count - 1)
        {
            return null;
        }
        // One cell for every series tells nothing of the direction; then the names tell it.
        foreach (var inRows in (bool[])[false, true])
        {
            if (Of(sheet, inRows, [.. values.Select(v => v!.Value.Areas)], [.. names.Select(n => n?.Areas)], [.. labels.Select(l => l?.Areas)], [.. sizes.Select(s => s?.Areas)]) is { } found)
            {
                return found;
            }
        }
        return null;
    }

    private static ChartSource? Of(Sheet sheet, bool inRows, List<IReadOnlyList<Area>> values, List<IReadOnlyList<Area>?> names, List<IReadOnlyList<Area>?> labels, List<IReadOnlyList<Area>?> sizes)
    {
        (List<int> Lines, List<int> Points)? Split(IReadOnlyList<Area> areas)
        {
            var (across, along) = (new List<int>(), new List<int>());
            foreach (var a in areas)
            {
                if ((inRows ? a.Cols : a.Rows) > 200_000)
                {
                    return null;
                }
                List<int> rows = [.. Enumerable.Range(a.Row1, a.Rows)], cols = [.. Enumerable.Range(a.Col1, a.Cols)];
                var (l, p) = inRows ? (rows, cols) : (cols, rows);
                if (across.Count == 0)
                {
                    across = l;
                }
                else if (!across.SequenceEqual(l))
                {
                    return null;
                }
                along.AddRange(p);
            }
            return (across, along);
        }
        var lines = new List<int>();
        List<int>? points = null, heads = null, sides = null;
        for (var i = 0; i < values.Count; i++)
        {
            if (Split(values[i]) is not ([var line], var own) || points is not null && !points.SequenceEqual(own))
            {
                return null;
            }
            points = own;
            lines.Add(line);
            if (sizes[i] is { } z)
            {
                if (Split(z) is not ([var size], var beside) || !beside.SequenceEqual(own))
                {
                    return null;
                }
                lines.Add(size);
            }
            var head = new List<int>();
            if (names[i] is { } n)
            {
                if (Split(n) is not ([var at], var beside) || at != line)
                {
                    return null;
                }
                head = beside;
            }
            var side = new List<int>();
            if (labels[i] is { } l)
            {
                if (Split(l) is not var (across, along) || !along.SequenceEqual(own))
                {
                    return null;
                }
                side = across;
            }
            if (heads is not null && !heads.SequenceEqual(head) || sides is not null && !sides.SequenceEqual(side))
            {
                return null;
            }
            (heads, sides) = (head, side);
        }
        return inRows ? new ChartSource(sheet, [.. sides!, .. lines], [.. heads!, .. points!], sides!.Count, heads!.Count, true)
            : new ChartSource(sheet, [.. heads!, .. points!], [.. sides!, .. lines], heads!.Count, sides!.Count, false);
    }

    /// <summary>The one rectangle of cells an element of a chart points to; null when it is anything else.</summary>
    public static (Sheet Sheet, Area Area)? CellsOf(XElement holder, Sheet home) => AreasOf(holder, home) is var (sheet, areas) && areas is [var only] ? (sheet, only) : null;

    /// <summary>The cells an element of a chart points to; null when it is anything but plain addresses.</summary>
    internal static (Sheet Sheet, IReadOnlyList<Area> Areas)? AreasOf(XElement? holder, Sheet home) =>
        ChartData.Source(holder) is { } source && Chart.Child(source, "f")?.Value is { } f && Parser.TryParse(f.Trim(), FormulaSyntax.InFile, 0, 0, out var tree) ? AreasOf(tree!, home) : null;

    private static (Sheet Sheet, IReadOnlyList<Area> Areas)? AreasOf(Node node, Sheet home)
    {
        switch (node)
        {
            case ParenNode p:
                return AreasOf(p.Arg, home);
            case BinaryNode { Op: Op.Union } both:
                return AreasOf(both.Left, home) is var (sheet, first) && AreasOf(both.Right, home) is var (other, second) && sheet == other ? (sheet, [.. first, .. second]) : null;
            case AreaNode { Sheet: null or { Book: null, Last: null } } a when a.At(0, 0) is { } area:
                return (a.Sheet is null ? home : home.Book.FindSheet(a.Sheet.Name)) is { IsWorksheet: true } at ? (at, [area]) : null;
            default:
                return null;
        }
    }

    // ---- Names for the panel ----

    /// <summary>What a series is called: the text of its heading cells, or null when there is none.</summary>
    public string? TitleOf(int line)
    {
        var parts = Names.Select(n => InRows ? (Row: line, Col: n) : (Row: n, Col: line)).Select(p => Formats.NumberFormat.For(Sheet.Book.Styles[Sheet.StyleAt(p.Row, p.Col)].Format).Format(Sheet.ValueAt(p.Row, p.Col), Sheet.Book.Culture, Sheet.Book.Date1904).Text.Trim()).Where(t => t.Length > 0);
        return string.Join(" ", parts) is { Length: > 0 } text ? text : null;
    }

    /// <summary>The letter of the column or the number of the row.</summary>
    public string PlaceOf(int line) => InRows ? (line + 1).ToString(CultureInfo.InvariantCulture) : A1.Col(line);
}

/// <summary>What a column of a stock chart is, in the order in which Excel wants them.</summary>
public enum PriceRole { Volume, Open, High, Low, Close }
