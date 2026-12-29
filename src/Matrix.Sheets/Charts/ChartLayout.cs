// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Formats;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Charts;

/// <summary>
/// Puts a chart together for a given size: decides where everything stands and how the axes are divided. It knows nothing
/// of the screen or of a printer; texts are measured by whoever draws them.
/// </summary>
/// <remarks>
/// Places the file gives for the title, the legend and the plot are not followed: they were measured for other fonts, and
/// here every text has a readable size. What does not fit is left out in this order: titles of the axes, legend, title.
/// </remarks>
public sealed partial class ChartLayout
{
    /// <summary>Nothing is written smaller than this, whatever the file says.</summary>
    public const double MinPoints = 9;

    private const string Ellipsis = "…";

    private readonly Chart _chart;
    private readonly ChartData _data;
    private readonly double _w;
    private readonly double _h;
    private readonly double _zoom;
    private readonly Measure _measure;
    private readonly List<ChartShape> _shapes = [];
    private readonly List<ChartHit> _hits = [];
    private readonly List<Frame> _labels = [];
    private Frame _plot;

    /// <summary>The table below has no room here.</summary>
    private bool _leftOut;

    /// <summary>What is left beside the title and the legend; labels stay inside.</summary>
    private Frame _room;

    private ChartLayout(Chart chart, ChartData data, double width, double height, double zoom, Measure measure)
    {
        (_chart, _data, _w, _h, _zoom, _measure) = (chart, data, width, height, zoom, measure);
    }

    /// <param name="chart">The chart.</param>
    /// <param name="data">Its values.</param>
    /// <param name="width">The width of the picture in units.</param>
    /// <param name="height">Its height.</param>
    /// <param name="zoom">The enlargement of texts and lines.</param>
    /// <param name="measure">Measures texts.</param>
    public static ChartPicture Of(Chart chart, ChartData data, double width, double height, double zoom, Measure measure)
    {
        ChartLayout layout = null!;
        for (var left = 0; left <= 3; left++)
        {
            layout = new ChartLayout(chart, data, width, height, zoom, measure);
            layout.Arrange(axisTitles: left < 1, legend: left < 2, title: left < 3);
            if (layout._plot.W >= width * 0.4 && layout._plot.H >= height * 0.4)
            {
                break;
            }
        }
        return new ChartPicture(width, height, layout._shapes, layout._hits) { Plot = layout._plot, HasNoRoomForTable = layout._leftOut, IsEmpty = !data.Series.Any(s => s.Values.Any(v => v is not null)) || layout._hits.Count == 0 && data.Series[0].Group is { Kind: ChartKind.Funnel or ChartKind.Pie or ChartKind.Ring } or { IsTree: true } or { IsSurface: true } };
    }

    /// <summary>Points as units, enlarged.</summary>
    private double Units(double points) => points * 96 / 72 * _zoom;

    private void Arrange(bool axisTitles, bool legend, bool title)
    {
        _shapes.Add(new BoxShape(ShapeRole.Paper, new Frame(0, 0, _w, _h)) { Fill = _chart.Look.Fill, Line = _chart.Look.Line.Color, Width = Units(_chart.Look.Line.Width ?? 0.75), Dash = _chart.Look.Line.Dash });
        var pad = Math.Min(8 * _zoom, Math.Min(_w, _h) / 10);
        var room = new Frame(pad, pad, Math.Max(1, _w - (2 * pad)), Math.Max(1, _h - (2 * pad)));
        if (title && _data.Title.Length > 0)
        {
            var font = (_chart.Title?.Font ?? ChartFont.Auto).Over(new ChartFont(14, true)).Over(_chart.Font);
            var look = Look(font);
            var y = room.Y;
            foreach (var line in Wrap(_data.Title, look, room.W, 3))
            {
                var (w, h) = _measure(line, look);
                Text(line, look, font.Color, new Frame(room.X + ((room.W - w) / 2), y, w, h));
                y += h;
            }
            room = Below(room, y + (4 * _zoom));
        }
        if (legend && _chart.Legend is { } l)
        {
            room = PlaceLegend(l, room);
        }
        _room = room;
        if (_chart.Groups[0].Kind is ChartKind.Pie or ChartKind.Ring)
        {
            Round(room);
        }
        else if (_chart.Groups[0].Kind == ChartKind.Radar)
        {
            Web(room);
        }
        else if (_chart.Groups[0].Kind == ChartKind.Funnel)
        {
            Narrowing(room);
        }
        else if (_chart.Groups[0].IsTree)
        {
            Tree(room);
        }
        else if (_chart.Groups[0].IsSurface)
        {
            Surface(room);
        }
        else
        {
            Upright(room, axisTitles);
        }
    }

    private static Frame Below(Frame f, double y) => new(f.X, y, f.W, Math.Max(1, f.Bottom - y));

    // ---- Texts ----

    private TextLook Look(ChartFont font) => new(Units(Math.Clamp(font.Size ?? 10, MinPoints, 96)), font.Bold ?? false, font.Italic ?? false, font.Name);

    private (TextLook Look, Rgb? Color) Font(ChartFont own, double size = 10, bool bold = false)
    {
        var font = own.Over(_chart.Font).Over(new ChartFont(size, bold));
        return (Look(font), font.Color);
    }

    private void Text(string text, TextLook look, Rgb? color, Frame box, double angle = 0, Spot? pivot = null, ChartColor? on = null) =>
        _shapes.Add(new TextShape(text, box, look, color, angle, pivot ?? new Spot(box.X, box.Y), on ?? ChartColor.None));

    private double WidthOf(string text, TextLook look) => _measure(text, look).W;

    private double HeightOf(TextLook look) => _measure("Ág", look).H;

    /// <summary>Breaks a text at its spaces; what does not fit into the lines ends in three dots.</summary>
    private List<string> Wrap(string text, TextLook look, double width, int lines)
    {
        var result = new List<string>();
        foreach (var paragraph in text.Split('\n'))
        {
            var line = "";
            foreach (var word in paragraph.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var longer = line.Length == 0 ? word : line + " " + word;
                if (line.Length > 0 && WidthOf(longer, look) > width)
                {
                    result.Add(line);
                    line = word;
                }
                else
                {
                    line = longer;
                }
                if (result.Count > lines)
                {
                    break;
                }
            }
            result.Add(line);
        }
        if (result.Count > lines)
        {
            var next = result[lines];
            result.RemoveRange(lines, result.Count - lines);
            // A number or a day may stand on two lines, but none of it stays when the rest is missing.
            while (result.Count > 0 && result[^1].Length > 0 && next.Length > 0 && $"{result[^1]} {next}" is var whole && IsFigure(whole, result[^1].Length - 1) && IsFigure(whole, result[^1].Length))
            {
                var from = result[^1].Length;
                while (from > 0 && IsFigure(whole, from - 1))
                {
                    from--;
                }
                next = result[^1][from..];
                result[^1] = result[^1][..from].TrimEnd();
                if (from > 0 || result.Count == 1)
                {
                    break;
                }
                result.RemoveAt(result.Count - 1);
            }
            result[^1] = result[^1].Length > 0 ? result[^1] + " " + Ellipsis : "";
        }
        for (var i = 0; i < result.Count; i++)
        {
            result[i] = Shorten(result[i], look, width);
        }
        return result;
    }

    /// <summary>A text that fits, with dots at its end where something is missing. Never within a number: cut off, 123456 would look like 123.</summary>
    private string Shorten(string text, TextLook look, double width)
    {
        if (WidthOf(text, look) <= width + 0.01)
        {
            return text;
        }
        int lo = 0, hi = text.Length;
        while (lo < hi)
        {
            var mid = (lo + hi + 1) / 2;
            if (WidthOf(text[..mid].TrimEnd() + Ellipsis, look) <= width)
            {
                lo = mid;
            }
            else
            {
                hi = mid - 1;
            }
        }
        if (lo > 0 && lo < text.Length && IsFigure(text, lo - 1) && IsFigure(text, lo))
        {
            while (lo > 0 && IsFigure(text, lo - 1))
            {
                lo--;
            }
        }
        // Never half of a character made of two.
        if (lo > 0 && char.IsHighSurrogate(text[lo - 1]))
        {
            lo--;
        }
        return text[..lo].TrimEnd().TrimEnd('…') is { Length: > 0 } rest ? rest + Ellipsis : "";
    }

    /// <summary>A figure, or what stands between the figures of a number, a date or a time.</summary>
    private static bool IsFigure(string text, int i)
    {
        static bool Joins(char c) => c is '.' or ',' or ':' or '-' or '/' or ' ' or (char)160 or (char)0x202F;
        if (char.IsDigit(text[i]))
        {
            return true;
        }
        // Between the parts of a day there may be a point and a space.
        int before = i > 0 && Joins(text[i - 1]) ? i - 2 : i - 1, after = i + 1 < text.Length && Joins(text[i + 1]) ? i + 2 : i + 1;
        return Joins(text[i]) && after - before <= 3 && before >= 0 && after < text.Length && char.IsDigit(text[before]) && char.IsDigit(text[after]);
    }

    /// <summary>A name that is a number or a date: it has to stand there as a whole, or not at all.</summary>
    private static bool IsNumber(string text) => text.Any(char.IsDigit) && !text.Any(char.IsLetter);

    // ---- Colours ----

    private bool Varies(ChartGroup g) => _chart.Varies(g);

    /// <summary>How a filled mark looks; the point's own look comes before that of its series.</summary>
    private ChartLook Filled(SeriesData s, int point)
    {
        var own = point >= 0 && s.Series.Points.TryGetValue(point, out var p) ? p.Look : ChartLook.Auto;
        ChartColor automatic = _chart.Automatic(s.Group.Kind == ChartKind.Waterfall ? (int)Chart.ChangeAt(s, point) : Varies(s.Group) && point >= 0 ? point : s.Series.Index);
        return new ChartLook(own.Fill.Or(s.Series.Look.Fill).Or(automatic), own.Line.Color.IsAuto && own.Line.Width is null ? s.Series.Look.Line : own.Line);
    }

    private ChartColor LineColor(SeriesData s) => s.Series.Look.Line.Color.Or(_chart.Automatic(s.Series.Index));

    private ChartShape Painted(ChartShape shape, ChartLook look, bool clipped = true) => shape with
    {
        Fill = look.Fill, Line = look.Line.Color.IsAuto ? ChartColor.None : look.Line.Color, Width = Units(look.Line.Width ?? 0.75), Dash = look.Line.Dash, Clipped = clipped, Apart = look.Line.Color.IsAuto,
    };

    private static readonly MarkShape[] AutoShapes = [MarkShape.Diamond, MarkShape.Square, MarkShape.Triangle, MarkShape.Circle, MarkShape.Cross, MarkShape.Star, MarkShape.Plus];

    /// <summary>The mark of a point; null when it has none.</summary>
    private PointShape? MarkOf(SeriesData s, int point, Spot at)
    {
        if (!s.Group.HasMarks)
        {
            return null;
        }
        var own = point >= 0 && s.Series.Points.TryGetValue(point, out var p) ? p : null;
        var mark = own?.Mark ?? s.Series.Mark ?? new ChartMark(MarkShape.Auto, 5, ChartLook.Auto);
        if (mark.Shape == MarkShape.None)
        {
            return null;
        }
        var shape = mark.Shape == MarkShape.Auto ? AutoShapes[s.Series.Index % AutoShapes.Length] : mark.Shape;
        var automatic = (own?.Look.Fill ?? default).Or(s.Series.Look.Line.Color.IsNone ? default : s.Series.Look.Line.Color).Or(_chart.Automatic(s.Series.Index));
        var look = mark.Look;
        // Points without a line between them are all there is to see.
        var isAlone = !s.Group.HasLines || s.Series.Look.Line.Color.IsNone;
        return new PointShape(at, shape, Units(Math.Max(isAlone && s.Values.Count <= 300 ? 7.5 : 5, mark.Size)))
        {
            Fill = look.Fill.Or(automatic), Line = look.Line.Color.Or(shape is MarkShape.Cross or MarkShape.Plus or MarkShape.Star or MarkShape.Dash ? automatic : ChartColor.None), Width = Units(look.Line.Width ?? 1), Clipped = false,
        };
    }

    // ---- Legend ----

    /// <param name="Text">What it says.</param>
    /// <param name="Series">The series it is about.</param>
    /// <param name="Point">The point of the series; negative for all of it.</param>
    /// <param name="Trend">The trend line it is about.</param>
    private sealed record Entry(string Text, SeriesData Series, int Point, ChartTrend? Trend = null)
    {
        /// <summary>A look that is not simply that of the series: a group of a treemap, a step of a surface, the bars of a stock chart.</summary>
        public ChartLook? Look { get; init; }
    }

    private List<Entry> Entries(ChartLegend legend)
    {
        var all = new List<Entry>();
        if (_data.Series is [var first, ..] && Varies(first.Group))
        {
            all.AddRange(Enumerable.Range(0, Math.Min(first.Values.Count, 1000)).Select(i => new Entry(CategoryOf(first, i), first, i)));
        }
        else if (_data.Series is [{ Group.Kind: ChartKind.Waterfall } falls, ..])
        {
            // The kinds of the bars that there are, not the series: up, down, and sums.
            all.AddRange(Enumerable.Range(0, falls.Values.Count).Where(i => falls.Values[i] is not null).Select(i => (Kind: Chart.ChangeAt(falls, i), Point: i)).GroupBy(p => p.Kind).OrderBy(g => g.Key).Select(g => new Entry(_data.NameOf(g.Key), falls, g.First().Point)));
        }
        else if (_data.Series is [{ Tree: { } tree } trunk, ..])
        {
            all.AddRange(tree.Top.Parts.Where(b => b.Sum > 0).Select(b => new Entry(b.Name, trunk, b.Number) { Look = LookOf(trunk, b) }));
        }
        else if (_data.Series is [var ground, ..] && ground.Group.IsSurface)
        {
            all.AddRange(BandsOf(ScaleOf(_chart, _data)).Select((b, i) => new Entry(BandText(b), ground, i) { Look = new ChartLook(BandColor(i), new ChartLine(ChartColor.None)) }));
        }
        else
        {
            foreach (var s in _data.Series)
            {
                if (s.Group.Kind != ChartKind.Stock || !s.Series.Look.Line.Color.IsNone)
                {
                    all.Add(new Entry(s.Name, s, -1));
                }
                else if (s.Group.UpDown is { } bars && s.Series == s.Group.Series[0])
                {
                    // The names of four prices without a colour would explain nothing.
                    all.Add(new Entry(_data.IsHungarian ? "Emelkedett" : "Up", s, -1) { Look = LookOf(bars, true) });
                    all.Add(new Entry(_data.IsHungarian ? "Csökkent" : "Down", s, -1) { Look = LookOf(bars, false) });
                }
                else if (s.Group.UpDown is null && s.Series.Mark is { Shape: not MarkShape.None })
                {
                    all.Add(new Entry(s.Name, s, -1));
                }
            }
            all.AddRange(_data.Series.Where(s => s.Group.CanHaveTrend).SelectMany(s => s.Series.Trends.Select(t => new Entry(t.NameFor(s.Name, _data.IsHungarian), s, -1, t))));
        }
        return [.. all.Where((_, i) => !legend.Gone.Contains(i))];
    }

    private Frame PlaceLegend(ChartLegend legend, Frame room)
    {
        var entries = Entries(legend);
        if (entries.Count == 0)
        {
            return room;
        }
        var (look, color) = Font(legend.Font);
        var line = HeightOf(look);
        var key = 18 * _zoom;
        var gap = 6 * _zoom;
        void Put(Entry e, string text, double x, double y)
        {
            Key(e, new Frame(x, y, key, line));
            Text(text, look, color, new Frame(x + key + gap, y, WidthOf(text, look), line));
        }
        if (legend.Side is Side.Left or Side.Right)
        {
            var most = (room.W * 0.38) - key - gap;
            if (most < line * 2)
            {
                return room;
            }
            var width = Math.Min(entries.Max(e => WidthOf(e.Text, look)), most);
            var texts = entries.Select(e => Wrap(e.Text, look, width, 2)).ToList();
            var between = 4 * _zoom;
            var shown = 0;
            var height = 0.0;
            while (shown < entries.Count && height + (texts[shown].Count * line) <= room.H)
            {
                height += (texts[shown++].Count * line) + between;
            }
            var y = room.Y + Math.Max(0, (room.H - height + between) / 2);
            var used = key + gap + width;
            var x = legend.Side == Side.Left ? room.X : room.Right - used;
            for (var i = 0; i < shown; i++)
            {
                // The last one that fits tells that there are more.
                var more = i == shown - 1 && shown < entries.Count;
                Put(entries[i], more ? Ellipsis : texts[i][0], x, y);
                for (var j = 1; j < texts[i].Count && !more; j++)
                {
                    Text(texts[i][j], look, color, new Frame(x + key + gap, y + (j * line), WidthOf(texts[i][j], look), line));
                }
                y += (texts[i].Count * line) + between;
            }
            var taken = used + (12 * _zoom);
            return new Frame(legend.Side == Side.Left ? room.X + taken : room.X, room.Y, Math.Max(1, room.W - taken), room.H);
        }
        // Rows of entries, each row in the middle.
        var apart = 16 * _zoom;
        var rows = new List<List<(Entry Entry, string Text, double Width)>> { new() };
        var filled = 0.0;
        foreach (var e in entries)
        {
            var text = Shorten(e.Text, look, room.W - key - gap);
            var w = key + gap + WidthOf(text, look);
            if (filled > 0 && filled + apart + w > room.W)
            {
                rows.Add([]);
                filled = 0;
            }
            rows[^1].Add((e, text, w));
            filled += (filled > 0 ? apart : 0) + w;
        }
        var fitting = Math.Max(1, (int)(room.H * 0.3 / line));
        if (rows.Count > fitting)
        {
            rows.RemoveRange(fitting, rows.Count - fitting);
            rows[^1][^1] = (rows[^1][^1].Entry, Ellipsis, key + gap + WidthOf(Ellipsis, look));
        }
        var tall = rows.Count * line;
        var top = legend.Side == Side.Top ? room.Y : room.Bottom - tall;
        foreach (var row in rows)
        {
            var x = room.X + ((room.W - row.Sum(e => e.Width) - ((row.Count - 1) * apart)) / 2);
            foreach (var (e, text, w) in row)
            {
                Put(e, text, x, top);
                x += w + apart;
            }
            top += line;
        }
        var left = Math.Max(1, room.H - tall - (6 * _zoom));
        return new Frame(room.X, legend.Side == Side.Top ? room.Bottom - left : room.Y, room.W, left);
    }

    /// <summary>The little sample beside a name in the legend.</summary>
    private void Key(Entry e, Frame box)
    {
        var s = e.Series;
        var middle = box.Center;
        if (e.Trend is { } trend)
        {
            _shapes.Add(new LineShape(ShapeRole.Mark, [new(box.X, middle.Y), new(box.Right, middle.Y)]) { Line = trend.Line.Color, Width = TrendWidth(trend), Dash = trend.Line.Dash });
            return;
        }
        if (e.Look is { } own)
        {
            var side = Math.Min(box.H * 0.7, box.W);
            var isBar = s.Group.Kind == ChartKind.Stock;
            _shapes.Add(new BoxShape(ShapeRole.Mark, new Frame(box.X + ((box.W - side) / 2), middle.Y - (side / 2), side, side)) { Fill = own.Fill, Line = isBar ? own.Line.Color : ChartColor.None, Width = Units(1) });
            return;
        }
        if (s.Group.Kind == ChartKind.Stock && s.Series.Look.Line.Color.IsNone)
        {
            _shapes.Add(new LineShape(ShapeRole.Mark, [new(middle.X, box.Y + (box.H * 0.15)), new(middle.X, box.Bottom - (box.H * 0.15))]) { Width = Units(1.5) });
            if (s.Series.Mark is { Shape: not MarkShape.None } close)
            {
                _shapes.Add(new LineShape(ShapeRole.Mark, [middle, new(middle.X + (box.H * 0.4), middle.Y)]) { Line = close.Look.Line.Color.Or(close.Look.Fill), Width = Units(2) });
            }
            return;
        }
        if (s.Group.Kind is ChartKind.Line or ChartKind.Scatter or ChartKind.Stock || s.Group is { Kind: ChartKind.Radar, IsFilled: false })
        {
            if (s.Group.HasLines && !s.Series.Look.Line.Color.IsNone)
            {
                _shapes.Add(new LineShape(ShapeRole.Mark, [new(box.X, middle.Y), new(box.Right, middle.Y)]) { Line = LineColor(s), Width = LineWidth(s), Dash = s.Series.Look.Line.Dash });
            }
            if (MarkOf(s, -1, middle) is { } mark)
            {
                _shapes.Add(mark with { Size = Math.Min(mark.Size, box.H * 0.8) });
            }
            return;
        }
        var size = Math.Min(box.H * 0.7, box.W);
        if (s.Group.Kind == ChartKind.Bubble)
        {
            _shapes.Add(Painted(new PointShape(middle, MarkShape.Circle, size), Filled(s, e.Point), clipped: false) with { Apart = false });
            return;
        }
        _shapes.Add(Painted(new BoxShape(ShapeRole.Mark, new Frame(box.Right - size - (box.W - size) / 2, middle.Y - (size / 2), size, size)), Filled(s, e.Point), clipped: false));
    }

    private double LineWidth(SeriesData s) => Units(Math.Max(1.5, s.Series.Look.Line.Width ?? 2.25));

    // ---- Values in words ----

    private string CategoryOf(SeriesData s, int i, ChartAxis? axis = null)
    {
        var items = SharedCategories(s);
        var text = axis is { FormatLinked: false, Format: { } own } && i < items.Count && items.Values[i].IsNumber ? _data.Text(items.Values[i], own) : _data.CategoryText(items, i);
        return text;
    }

    /// <summary>Series on the same axis have the categories of the first one that has any.</summary>
    private ChartItems SharedCategories(SeriesData s) =>
        s.Categories.Count > 0 && s.Group.IsRound ? s.Categories : (_data.Series.FirstOrDefault(x => x.Categories.Count > 0 && x.Group.AxisIds.SequenceEqual(s.Group.AxisIds)) ?? _data.Series.FirstOrDefault(x => x.Categories.Count > 0) ?? s).Categories;

    private string ValueText(SeriesData s, int i, string? format = null) => i < s.Items.Count ? _data.Text(s.Items.Values[i] is { IsText: true } ? 0.0 : s.Items.Values[i], format ?? s.FormatAt(i)) : "";

    private string SizeText(SeriesData s, int i, string? format = null) => i < s.SizeItems.Count ? _data.Text(s.SizeItems.Values[i], format ?? s.SizeItems.Formats[i]) : "";

    private string PercentText(double share) => NumberFormat.For(share is > 0 and < 0.01 ? "0.0%" : "0%").Format(share, _data.Culture).Text;

    /// <summary>The text beside a mark; empty when the series has none.</summary>
    private string LabelText(SeriesData s, int i, string category, double? share)
    {
        if (s.Series.Labels is not { } l || l.Gone.Contains(i))
        {
            return "";
        }
        var parts = new List<string>();
        if (l.Series)
        {
            parts.Add(s.Name);
        }
        if (l.Category)
        {
            parts.Add(category);
        }
        if (l.Value)
        {
            // A format of percents belongs to the share when that is written too.
            parts.Add(ValueText(s, i, l is { Percent: true, Format: { } f } && NumberFormat.For(f).IsPercent ? null : l.Format));
        }
        if (l.Size && i < s.SizeItems.Count)
        {
            parts.Add(SizeText(s, i, l.Format));
        }
        if (l.Percent && share is { } p)
        {
            parts.Add(l.Format is { } own && NumberFormat.For(own).IsPercent ? NumberFormat.For(own).Format(p, _data.Culture).Text : PercentText(p));
        }
        return string.Join(l.Separator is { Length: > 0 } sep ? sep : ", ", parts.Where(x => x.Length > 0));
    }

    /// <summary>Writes a label if it does not cover another one; its lines stand under each other in the frame.</summary>
    private bool TryLabel(string text, ChartLabels labels, Func<double, double, Frame> place, ChartColor on, Func<Frame, bool>? fits = null)
    {
        var (look, color) = Font(labels.Font);
        var lines = text.Split('\n');
        var line = HeightOf(look);
        var box = place(lines.Max(l => WidthOf(l, look)), lines.Length * line);
        box = box with { X = Math.Clamp(box.X, _room.X, Math.Max(_room.X, _room.Right - box.W)), Y = Math.Clamp(box.Y, _room.Y, Math.Max(_room.Y, _room.Bottom - box.H)) };
        if (box.W > _room.W || box.H > _room.H)
        {
            return false;
        }
        if (_labels.Any(l => l.Overlaps(box)) || fits?.Invoke(box) == false)
        {
            return false;
        }
        _labels.Add(box);
        for (var i = 0; i < lines.Length; i++)
        {
            var w = WidthOf(lines[i], look);
            Text(lines[i], look, color, new Frame(box.X + ((box.W - w) / 2), box.Y + (i * line), w, line), on: on);
        }
        return true;
    }
}
