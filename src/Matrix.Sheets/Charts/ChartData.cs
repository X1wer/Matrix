// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Charts;

/// <summary>A row of values with the number format of each.</summary>
/// <param name="Values">The values; an empty one is an empty cell.</param>
/// <param name="Formats">The format codes, one for every value.</param>
/// <param name="FromCells">They are what the cells hold now, not what the file remembered.</param>
public sealed record ChartItems(IReadOnlyList<CellValue> Values, IReadOnlyList<string> Formats, bool FromCells)
{
    public static readonly ChartItems None = new([], [], false);

    /// <summary>Categories in groups: the names of the groups, the innermost first; an empty value continues the group before it.</summary>
    public IReadOnlyList<IReadOnlyList<CellValue>> Outer { get; init; } = [];

    /// <summary>They stand beside each other in one row.</summary>
    public bool IsAcross { get; init; }

    /// <summary>They are the filled part of whole columns or rows, or the first ones of too many.</summary>
    public bool IsPartial { get; init; }

    public int Count => Values.Count;

    public string Format => Formats.Count > 0 ? Formats[0] : "General";
}

/// <summary>One row of data ready to be drawn.</summary>
public sealed record SeriesData(ChartGroup Group, ChartSeries Series, string Name)
{
    /// <summary>The name comes from the file, not from this program.</summary>
    public bool HasName { get; init; }

    /// <summary>Null where there is nothing to draw.</summary>
    public IReadOnlyList<double?> Values { get; init; } = [];

    /// <summary>For points and bubbles only.</summary>
    public IReadOnlyList<double?> X { get; init; } = [];

    /// <summary>The sizes of bubbles; empty when they are all alike.</summary>
    public IReadOnlyList<double?> Sizes { get; init; } = [];

    /// <summary>The number formats of the sizes.</summary>
    public ChartItems SizeItems { get; init; } = ChartItems.None;

    /// <summary>The steps of a histogram: from where to where each of them goes; an end that is open is infinite.</summary>
    public IReadOnlyList<(double From, double To)> Steps { get; init; } = [];

    /// <summary>The boxes of a box chart, one for every name; null where a name has no values.</summary>
    public IReadOnlyList<BoxStats?> Boxes { get; init; } = [];

    /// <summary>The groups and items of a treemap or a sunburst.</summary>
    public ChartTree? Tree { get; init; }

    /// <summary>How far the values may be off.</summary>
    public IReadOnlyList<ErrorBars> Errors { get; init; } = [];

    /// <summary>In kinds where only what is above zero can be seen: how many cells hold something else, a number below zero or a text.</summary>
    public int Unseen { get; init; }

    /// <summary>Places a line passes over instead of breaking: the "not available" error means this.</summary>
    public IReadOnlySet<int> Passed { get; init; } = new HashSet<int>();

    public ChartItems Categories { get; init; } = ChartItems.None;

    public ChartItems Items { get; init; } = ChartItems.None;

    public string FormatAt(int i) => i < Items.Formats.Count ? Items.Formats[i] : Items.Format;
}

/// <summary>What a chart shows: the values of the cells it points to, as they are now.</summary>
public sealed class ChartData
{
    /// <summary>More than any chart can show; protects from a chart of whole columns.</summary>
    private const int MaxItems = 200_000;

    /// <summary>The name of a series or a heading is put together from so many cells at most.</summary>
    private const int MostNames = 100;

    /// <summary>The same for all series together: a small file may name a whole column hundreds of times.</summary>
    internal const long MostInAll = 2_000_000;

    private ChartData(Workbook book) => Book = book;

    public Workbook Book { get; }

    public CultureInfo Culture => Book.Culture;

    internal bool IsHungarian => Culture.TwoLetterISOLanguageName == "hu";

    /// <summary>What the bars of a waterfall are called.</summary>
    public string NameOf(ChartChange change) => change switch { ChartChange.Up => IsHungarian ? "Növekedés" : "Increase", ChartChange.Down => IsHungarian ? "Csökkenés" : "Decrease", _ => IsHungarian ? "Végösszeg" : "Total" };

    /// <summary>In the order in which they are drawn and listed.</summary>
    public IReadOnlyList<SeriesData> Series { get; private set; } = [];

    /// <summary>The heading; empty when there is none.</summary>
    public string Title { get; private set; } = "";

    public static ChartData Of(Chart chart, Sheet home)
    {
        var data = new ChartData(home.Book);
        var series = new List<SeriesData>();
        long read = 0;
        ChartItems Next(XElement? holder)
        {
            var items = read > MostInAll ? ChartItems.None : Read(holder, home, chart.VisibleOnly, chart.IsTied);
            read += items.Count;
            return items;
        }
        foreach (var g in chart.Groups)
        {
            foreach (var s in g.Series)
            {
                var name = data.TextOf(s.NameXml, home, chart.IsTied);
                if (g.IsShare)
                {
                    if (series is [.., var bars])
                    {
                        series.Add(data.Shares(g, s, bars));
                    }
                    continue;
                }
                var values = Next(s.ValueXml);
                var categories = Levels(Next(s.CategoryXml), values.Count, values.IsAcross);
                var across = g.Kind is ChartKind.Scatter or ChartKind.Bubble;
                var sizes = g.Kind == ChartKind.Bubble ? Next(s.SizeXml) : ChartItems.None;
                var made = new SeriesData(g, s, name ?? (data.IsHungarian ? "Adatsor" : "Series") + (s.Index + 1).ToString(CultureInfo.InvariantCulture))
                {
                    HasName = name is not null,
                    Items = values,
                    Values = [.. values.Values.Select(Number)],
                    Passed = values.Values.Select((v, i) => (v, i)).Where(x => x.v.IsError && x.v.Error == ErrorCode.NA).Select(x => x.i).ToHashSet(),
                    Categories = categories,
                    X = across ? Across(categories, values.Count) : [],
                    // A text is no size, and one that is missing is none either.
                    Sizes = [.. sizes.Values.Select(v => v.IsNumber && double.IsFinite(v.Number) ? v.Number : (double?)null)],
                    SizeItems = sizes,
                    Unseen = g.IsTree || g.Kind == ChartKind.Funnel ? values.Values.Count(v => !v.IsEmpty && !(v.IsNumber && v.Number > 0)) : 0,
                };
                if (s.Errors.Count > 0 && g.CanHaveErrors)
                {
                    IReadOnlyList<double?> Own(XElement? holder)
                    {
                        var own = read > MostInAll ? [] : ErrorBars.Read(holder, home, chart.VisibleOnly);
                        read += own.Count;
                        return own;
                    }
                    made = made with { Errors = [.. s.Errors.Where(e => !e.Across || across).Select(e => ErrorBars.Of(e, e.Across ? made.X : made.Values, Own))] };
                }
                series.Add(g.Bins is { } bins ? ChartSteps.Of(made, bins, data) : g.IsTree ? ChartTree.Of(made, data) : made);
            }
            if (g.Kind == ChartKind.Box)
            {
                // The names of all of them together: every name has one place.
                var names = BoxStats.NamesOf(series);
                series = [.. series.Select(s => BoxStats.Of(s, names))];
            }
        }
        data.Series = series;
        data.Title = chart.Title is { } t && data.TextOf(Chart.Child(t.Xml, "tx"), home) is { } own ? own
            : !chart.NoTitle && series.Count == 1 && series[0].HasName ? series[0].Name : "";
        return data;
    }

    /// <summary>The line of a Pareto chart: how much of the whole the bars up to this one are.</summary>
    private SeriesData Shares(ChartGroup group, ChartSeries series, SeriesData bars)
    {
        var whole = bars.Values.Sum(v => Math.Max(0, v ?? 0));
        var sum = 0.0;
        List<double?> shares = [.. bars.Values.Select(v => whole > 0 ? (double?)Math.Min(1, (sum += Math.Max(0, v ?? 0)) / whole) : null)];
        return new SeriesData(group, series, IsHungarian ? "Együtt" : "Together")
        {
            HasName = true, Values = shares, Categories = bars.Categories, Items = new ChartItems([.. shares.Select(v => v is { } n ? (CellValue)n : CellValue.Empty)], [.. shares.Select(_ => "0%")], true),
        };
    }

    /// <summary>As charts take cells: a text counts as zero, an error is not drawn.</summary>
    private static double? Number(CellValue v) => v.Kind switch { ValueKind.Number or ValueKind.Bool => v.Number, ValueKind.Text => 0, _ => null };

    /// <summary>The x values; when any of them is a text, the points are simply numbered.</summary>
    private static List<double?> Across(ChartItems x, int count)
    {
        if (x.Count == 0 || x.Values.Any(v => v.IsText))
        {
            return [.. Enumerable.Range(1, count).Select(i => (double?)i)];
        }
        return [.. Enumerable.Range(0, count).Select(i => i < x.Count ? Number(x.Values[i]) : null)];
    }

    /// <summary>A value as its cell shows it.</summary>
    public string Text(CellValue v, string format) => v.Kind switch
    {
        ValueKind.Empty => "",
        ValueKind.Error => Errors.Name(v.Error, IsHungarian),
        _ => NumberFormat.For(format).Format(v, Culture, Book.Date1904).Text.Trim(),
    };

    /// <summary>A quarter, an average or an end of an error bar: as the cells show their numbers, but with the figures such a number has behind the point.</summary>
    public string SpreadText(SeriesData s, double v) => SpreadText(s.Items.Format, v);

    /// <param name="like">The format of the numbers it was worked out from.</param>
    /// <param name="v">The number.</param>
    public string SpreadText(string like, double v)
    {
        var format = NumberFormat.For(like);
        return format.IsDate || v == Math.Floor(v) && like != "General" ? Text(v, like) : format.IsPercent ? Text(v, Math.Round(v * 100, 2) is var p && p == Math.Floor(p) ? "0%" : p * 10 == Math.Floor(p * 10) ? "0.0%" : "0.00%") : Text(Math.Abs(v) is > 0 and < 1 ? double.Parse(v.ToString("G3", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture) : Math.Round(v, 2), "General");
    }

    public string CategoryText(ChartItems items, int i) => i < items.Count ? Text(items.Values[i], items.Formats[i]) : (i + 1).ToString(Culture);

    /// <summary>A text typed for the chart or taken from cells; null when there is none.</summary>
    /// <param name="isTied">It belongs to a pivot table: what is remembered counts, not what the cells hold.</param>
    public string? TextOf(XElement? tx, Sheet home, bool isTied = false)
    {
        if (tx is null)
        {
            return null;
        }
        if (Chart.Child(tx, "rich") is { } rich)
        {
            var lines = rich.Elements().Where(e => e.Name.LocalName == "p").Select(p => string.Concat(p.Elements().Where(e => e.Name.LocalName is "r" or "fld" or "br").Select(r => r.Name.LocalName == "br" ? "\n" : Chart.Child(r, "t")?.Value ?? "")));
            return string.Join("\n", lines) is { } typed && !string.IsNullOrWhiteSpace(typed) ? typed.Trim() : null;
        }
        if (Chart.Child(tx, "txData") is { } typedNow)
        {
            // In the newer charts the text of a cell and a typed one stand in the same place.
            return Chart.Child(typedNow, "v") is { } shown && !string.IsNullOrWhiteSpace(shown.Value) ? Files.XText.Decode(shown.Value).Trim() : null;
        }
        if (Chart.Child(tx, "v") is { } v)
        {
            return Files.XText.Decode(v.Value);
        }
        // A name stands in a cell or two; a file that takes it from a whole column gets the beginning of it.
        var items = Read(tx, home, visibleOnly: false, isTied, MostNames);
        var text = string.Join(" ", items.Values.Select((x, i) => Text(x, items.Formats[i])).Where(s => s.Length > 0));
        return text.Length > 0 ? text : null;
    }

    // ---- Where the values are ----

    /// <summary>The element that holds the address and what the file remembers of the cells.</summary>
    internal static XElement? Source(XElement? holder) => holder?.Elements().FirstOrDefault(e => e.Name.LocalName is "numRef" or "strRef" or "multiLvlStrRef" or "numLit" or "strLit");

    /// <param name="isTied">Of a pivot table the file remembers the items and results, and the cells have totals between them.</param>
    internal static ChartItems Read(XElement? holder, Sheet home, bool visibleOnly, bool isTied = false, int most = MaxItems)
    {
        if (Source(holder) is not { } source)
        {
            return ChartItems.None;
        }
        if (isTied && source.Elements().Any(e => e.Name.LocalName is "numCache" or "strCache" or "multiLvlStrCache"))
        {
            // Also when it is nothing at all: then nothing is shown in the table.
            return Remembered(holder!);
        }
        if (Chart.Child(source, "f") is { } f && FromCells(f.Value, home, visibleOnly, most) is { } now)
        {
            return now;
        }
        return Remembered(holder!);
    }

    /// <summary>What the file remembers of the cells, or has instead of them.</summary>
    internal static ChartItems Remembered(XElement holder) => Source(holder) is not { } source ? ChartItems.None
        : Known(source.Name.LocalName is "numLit" or "strLit" ? source : source.Elements().FirstOrDefault(e => e.Name.LocalName is "numCache" or "strCache" or "multiLvlStrCache"));

    /// <summary>What the cells hold now; null when they are in another file or cannot be found any more.</summary>
    internal static ChartItems? FromCells(string formula, Sheet home, bool visibleOnly, int most = MaxItems)
    {
        formula = formula.Trim().Replace("[0]!", "", StringComparison.Ordinal);
        Val value;
        try
        {
            if (!Parser.TryParse(formula, FormulaSyntax.InFile, 0, 0, out var tree))
            {
                return null;
            }
            var eval = new Eval(home.Book, home, 0, 0);
            value = eval.Run(tree!, true);
            if (eval.Unsupported)
            {
                return null;
            }
        }
        catch (Exception e) when (e is InsufficientExecutionStackException or FormulaLimitException)
        {
            return null;
        }
        if (value.Ref is not { } reference)
        {
            var single = value.Array is null ? value.Single : default;
            return value.Array is { } a ? new ChartItems(a.Data, [.. a.Data.Select(_ => "General")], true) : single.IsError || single.IsEmpty ? null : new ChartItems([single], ["General"], true);
        }
        var values = new List<CellValue>();
        var formats = new List<string>();
        List<IReadOnlyList<CellValue>> outer = [];
        bool partial = false, isAcross = true;
        foreach (var (sheet, whole) in reference.Areas)
        {
            var area = Eval.Trim(sheet, whole);
            partial |= whole.IsWholeCols || whole.IsWholeRows;
            isAcross &= whole.Rows == 1 && (whole.Cols > 1 || reference.Areas.Count > 1);
            List<int> rows = [.. Enumerable.Range(area.Row1, area.Rows).Where(r => !visibleOnly || !sheet.Cells.Props(r).Hidden).Take(most)];
            List<int> cols = [.. Enumerable.Range(area.Col1, area.Cols).Where(c => !visibleOnly || sheet.ColumnAt(c) is not { Hidden: true })];
            foreach (var r in rows)
            {
                foreach (var c in cols)
                {
                    if (values.Count >= most)
                    {
                        break;
                    }
                    values.Add(sheet.ValueAt(r, c));
                    formats.Add(home.Book.Styles[sheet.StyleAt(r, c)].Format);
                }
            }
            if (reference.IsSimple && area.Rows > 1 && area.Cols > 1 && rows.Count > 0 && cols.Count > 0 && rows.Count * (long)cols.Count <= MaxItems)
            {
                outer = [new Grouped(rows.Count, cols.Count)];
            }
        }
        return new ChartItems(values, formats, true) { Outer = outer, IsAcross = isAcross, IsPartial = partial || values.Count >= MaxItems };
    }

    /// <summary>Marks values that came from an area of several rows and columns, until it is known in which direction the data goes.</summary>
    internal sealed class Grouped(int rows, int cols) : List<CellValue>
    {
        public int Rows { get; } = rows;

        public int Cols { get; } = cols;
    }

    private static ChartItems Known(XElement? cache)
    {
        if (cache is null)
        {
            return ChartItems.None;
        }
        var count = Math.Min(Chart.Whole(cache, "ptCount") ?? 0, MaxItems);
        if (cache.Name.LocalName == "multiLvlStrCache")
        {
            List<IReadOnlyList<CellValue>> levels = [.. cache.Elements().Where(e => e.Name.LocalName == "lvl").Take(8).Select(l => (IReadOnlyList<CellValue>)Points(l, count, numbers: false).Values)];
            return levels.Count == 0 ? ChartItems.None : new ChartItems(levels[0], [.. levels[0].Select(_ => "General")], false) { Outer = levels[1..] };
        }
        var (values, formats) = Points(cache, count, cache.Name.LocalName is "numCache" or "numLit");
        return new ChartItems(values, formats, false);
    }

    private static (CellValue[] Values, string[] Formats) Points(XElement cache, int count, bool numbers)
    {
        var values = new CellValue[count];
        var formats = new string[count];
        Array.Fill(formats, Chart.Child(cache, "formatCode")?.Value ?? "General");
        foreach (var p in cache.Elements().Where(e => e.Name.LocalName == "pt"))
        {
            if (int.TryParse((string?)p.Attribute("idx"), NumberStyles.None, CultureInfo.InvariantCulture, out var i) && i < count && Chart.Child(p, "v")?.Value is { } v)
            {
                values[i] = !numbers ? Files.XText.Decode(v) : double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : Errors.TryParse(v, out var error) ? error : CellValue.Empty;
                formats[i] = (string?)p.Attribute("formatCode") ?? formats[i];
            }
        }
        return (values, formats);
    }

    /// <summary>Categories standing in several columns (or rows): the last one names the points, the ones before it their groups.</summary>
    internal static ChartItems Levels(ChartItems items, int points, bool isAcross = false)
    {
        if (items.Outer is not [Grouped g])
        {
            return items;
        }
        var down = g.Rows == points && !(isAcross && g.Cols == points) || g.Cols != points && g.Rows >= g.Cols;
        var (count, levels) = down ? (g.Rows, g.Cols) : (g.Cols, g.Rows);
        CellValue At(int level, int i) => items.Values[down ? (i * g.Cols) + level : (level * g.Cols) + i];
        return new ChartItems([.. Enumerable.Range(0, count).Select(i => At(levels - 1, i))], [.. Enumerable.Range(0, count).Select(i => items.Formats[down ? (i * g.Cols) + levels - 1 : ((levels - 1) * g.Cols) + i])], items.FromCells)
        {
            Outer = [.. Enumerable.Range(0, levels - 1).Reverse().Select(l => (IReadOnlyList<CellValue>)[.. Enumerable.Range(0, count).Select(i => At(l, i))])],
        };
    }
}
