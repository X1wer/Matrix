// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Formats;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Charts;

/// <summary>Charts with axes: how the axes are divided, where they stand and what is written beside them.</summary>
public sealed partial class ChartLayout
{
    /// <summary>One series with the ends of its marks, counted in the values of the axis.</summary>
    /// <param name="Data">The series.</param>
    /// <param name="Number">Which one it is in the chart.</param>
    /// <param name="Order">Which one it is in its group.</param>
    /// <param name="From">Where a mark begins; null: at the foot of the axis.</param>
    /// <param name="To">Where it ends; null: there is no mark.</param>
    private sealed record Row(SeriesData Data, int Number, int Order, double?[] From, double?[] To)
    {
        /// <summary>Its trend lines, counted in the numbers of the axes.</summary>
        public IReadOnlyList<TrendFit> Fits { get; set; } = [];

        /// <summary>Its error bars, up and down and across, from where to where on the axis.</summary>
        public IReadOnlyList<(ErrorBars Bars, IReadOnlyList<(double From, double To)?> Ends)> Errors { get; set; } = [];
    }

    /// <summary>A pair of axes with everything that is drawn between them.</summary>
    private sealed class Rails(ChartAxis along, ChartAxis value)
    {
        public ChartAxis Along { get; } = along;

        public ChartAxis Value { get; } = value;

        public List<(ChartGroup Group, List<Row> Rows)> Groups { get; } = [];

        public IEnumerable<Row> Rows => Groups.SelectMany(g => g.Rows);

        /// <summary>The values go up; where there are bars that lie, they go to the right.</summary>
        public bool Flat => !Groups.Exists(g => g.Group.Kind == ChartKind.Bar);

        /// <summary>The rows whose names stand along the axis; points have none of their own.</summary>
        public Row? Named => Rows.FirstOrDefault(r => r.Data.Group.Kind != ChartKind.Scatter) ?? Rows.FirstOrDefault();

        public bool IsFull => Groups.Count > 0 && Groups.All(g => g.Group.Stacking == Stacking.Full);

        /// <summary>The axis of names or dates; null in a scatter chart.</summary>
        public SlotScale? Slots { get; set; }

        /// <summary>The axis of the x values of a scatter chart.</summary>
        public ValueScale? Across { get; set; }

        public ValueScale Scale { get; set; } = new(0, 1, 1);

        /// <summary>The least and the greatest number on the axis of values.</summary>
        public double Low { get; set; }

        public double High { get; set; }

        /// <summary>The trend lines have been worked out; they are the same in any size.</summary>
        public bool IsFitted { get; set; }

        /// <summary>How many places the trend lines need before the first and behind the last value.</summary>
        public (int Before, int Behind) More { get; set; }

        /// <summary>What has to be taken from the x of a trend line to get its place on an axis of names (counted from 1) or dates.</summary>
        public double Shift => Slots is { IsDates: true } dates ? dates.First : 1;

        /// <summary>Where an x of a trend line stands along the axis, from 0 to 1.</summary>
        public double AtTrend(double x) => Across is { } a ? a.At(x) : Slots!.At(x - Shift + (Slots.IsDates ? 0 : More.Before));

        /// <summary>Where a number stands on an axis of names: 1 is the middle of the first place; on one of dates it is a date.</summary>
        public double AtNumber(double n) => Slots!.At(n - Shift);

        /// <summary>Where a point stands along the axis, from 0 to 1.</summary>
        public double? At(Row row, int i) => Across is { } x ? i < row.Data.X.Count && row.Data.X[i] is { } v ? x.At(v) : null
            : row.Data.Group.Kind == ChartKind.Scatter ? i < row.Data.X.Count && row.Data.X[i] is { } n && AtNumber(n) is >= -0.0001 and <= 1.0001 and var t ? t : null
            : Slots!.Places is var p && i < p.Count && p[i] >= 0 && p[i] <= Slots.Count - 1 ? Slots.At(p[i]) : null;
    }

    /// <summary>An axis as it is drawn at one side of the plot.</summary>
    private sealed class Ruler(ChartAxis axis, Side side, double cross, TextLook look, Rgb? color)
    {
        public ChartAxis Axis { get; } = axis;

        public Side Side { get; } = side;

        public bool IsVertical => Side is Side.Left or Side.Right;

        /// <summary>Where its line crosses the other axis, from 0 to 1.</summary>
        public double Cross { get; } = cross;

        public TextLook Look { get; } = look;

        public Rgb? Color { get; } = color;

        public List<(double At, IReadOnlyList<string> Lines)> Labels { get; set; } = [];

        public List<IReadOnlyList<(double From, double To, string Text)>> Groups { get; } = [];

        /// <summary>The labels are slanted, because they do not fit beside each other.</summary>
        public bool IsSlanted { get; set; }

        /// <summary>The room between the plot and the labels.</summary>
        public double Gap { get; set; }

        /// <summary>How far the labels reach from the plot.</summary>
        public double Room { get; set; }

        /// <summary>The labels alone, without the names of the groups under them.</summary>
        public double LabelRoom { get; set; }

        /// <summary>How far the first and the last label reach beyond the ends of the plot.</summary>
        public (double Before, double After) Over { get; set; }

        public string Title { get; set; } = "";

        public TextLook TitleLook { get; set; }

        public Rgb? TitleColor { get; set; }

        public double TitleRoom { get; set; }

        /// <summary>The room of other axes between this one and the plot.</summary>
        public double Start { get; set; }
    }

    private double Gap => 5 * _zoom;

    private void Upright(Frame room, bool axisTitles)
    {
        var rails = RailsOf();
        var plot = room;
        List<Ruler> rulers = [];
        TableRoom? table = null;
        for (var pass = 0; pass < 5; pass++)
        {
            Divide(rails, plot, room.W);
            rulers = RulersOf(rails, plot, room, axisTitles);
            Dictionary<Side, double> used = new() { [Side.Left] = 0, [Side.Top] = 0, [Side.Right] = 0, [Side.Bottom] = 0 };
            table = _chart.Table is { } wanted && !_leftOut ? TableOf(wanted, rails, plot.W) : null;
            foreach (var u in rulers)
            {
                if (table is { ReplacesNames: true } && u.Side == Side.Bottom && u.Axis.Kind != AxisKind.Value)
                {
                    // The names are the head of the table.
                    (u.Labels, u.Room, u.LabelRoom, u.Over) = ([], 0, 0, (0, 0));
                    u.Groups.Clear();
                }
                u.Start = used[u.Side];
                used[u.Side] += u.Room + u.TitleRoom;
            }
            if (table is { } below)
            {
                below.Start = used[Side.Bottom];
                used[Side.Bottom] += below.Height + (below.ReplacesNames ? 0 : Gap);
                used[Side.Left] = Math.Max(used[Side.Left], below.Names);
            }
            foreach (var u in rulers)
            {
                var (before, after) = u.IsVertical ? (Side.Bottom, Side.Top) : (Side.Left, Side.Right);
                used[before] = Math.Max(used[before], u.Over.Before);
                used[after] = Math.Max(used[after], u.Over.After);
            }
            var next = new Frame(room.X + used[Side.Left], room.Y + used[Side.Top], Math.Max(1, room.W - used[Side.Left] - used[Side.Right]), Math.Max(1, room.H - used[Side.Top] - used[Side.Bottom]));
            var settled = Math.Abs(next.W - plot.W) < 0.5 && Math.Abs(next.H - plot.H) < 0.5;
            plot = next;
            if (settled)
            {
                break;
            }
        }
        _plot = plot;
        _shapes.Add(new BoxShape(ShapeRole.Paper, plot) { Fill = _chart.PlotLook.Fill.IsAuto ? ChartColor.None : _chart.PlotLook.Fill, Line = _chart.PlotLook.Line.Color.IsAuto ? ChartColor.None : _chart.PlotLook.Line.Color, Width = Units(_chart.PlotLook.Line.Width ?? 0.75) });
        if (table is not null && (plot.H < room.H * 0.35 || plot.W < room.W * 0.35 || !Fits(table, plot.W)))
        {
            // What cannot be read is not written; the axes are laid out once more without it.
            _leftOut = true;
            _shapes.RemoveAt(_shapes.Count - 1);
            Upright(room, axisTitles);
            return;
        }
        foreach (var r in rails)
        {
            GridLines(r, r.Flat);
        }
        var labels = new List<Action>();
        // Areas lie at the back and lines in front, so that nothing is hidden by something larger.
        foreach (var kind in (ChartKind[])[ChartKind.Area, ChartKind.Column, ChartKind.Bar, ChartKind.Histogram, ChartKind.Waterfall, ChartKind.Bubble, ChartKind.Box, ChartKind.Stock, ChartKind.Line, ChartKind.Scatter])
        {
            if (kind == ChartKind.Line)
            {
                foreach (var lines in (bool[])[false, true])
                {
                    rails.ForEach(r => Errors(r, lines));
                }
            }
            foreach (var r in rails)
            {
                foreach (var (group, rows) in r.Groups.Where(g => g.Group.Kind == kind))
                {
                    if (kind is ChartKind.Column or ChartKind.Bar or ChartKind.Histogram or ChartKind.Waterfall)
                    {
                        Bars(r, group, rows, r.Flat, labels);
                        Joints(r, group, rows);
                    }
                    else if (kind == ChartKind.Box)
                    {
                        Boxes(r, group, rows, labels);
                    }
                    else if (kind == ChartKind.Stock)
                    {
                        Prices(r, group, rows, labels);
                    }
                    else if (kind == ChartKind.Bubble)
                    {
                        Bubbles(r, group, rows, labels);
                    }
                    else
                    {
                        Between(r, group, rows);
                        Curves(r, group, rows, labels);
                    }
                }
            }
        }
        foreach (var r in rails)
        {
            Trends(r, r.Flat, labels);
        }
        foreach (var u in rulers)
        {
            AxisOf(u);
        }
        if (table is not null)
        {
            Table(table);
        }
        labels.ForEach(l => l());
    }

    /// <summary>A place between the axes; both numbers go from 0 to 1.</summary>
    private Spot Place(double along, double value, bool flat) => flat ? new(_plot.X + (along * _plot.W), _plot.Bottom - (value * _plot.H)) : new(_plot.X + (value * _plot.W), _plot.Bottom - (along * _plot.H));

    // ---- What is drawn on which axes ----

    private List<Rails> RailsOf()
    {
        var all = new List<Rails>();
        var number = 0;
        foreach (var g in _chart.Groups)
        {
            var (along, value) = _chart.AxesOf(g)!.Value;
            var r = all.Find(x => x.Value.Id == value.Id);
            if (r is null)
            {
                all.Add(r = new Rails(along, value));
            }
            List<SeriesData> series = [.. _data.Series.Where(s => ReferenceEquals(s.Group, g))];
            r.Groups.Add((g, Stack(g, series, number)));
            number += series.Count;
        }
        return all;
    }

    private List<Row> Stack(ChartGroup g, List<SeriesData> series, int number)
    {
        var count = series.Count == 0 ? 0 : series.Max(s => s.Values.Count);
        var rows = series.Select((s, i) => new Row(s, number + i, i, new double?[count], new double?[count])).ToList();
        if (g.Kind == ChartKind.Waterfall)
        {
            rows.ForEach(Fall);
            return rows;
        }
        if (g.Kind == ChartKind.Box)
        {
            foreach (var row in rows)
            {
                for (var i = 0; i < row.Data.Boxes.Count; i++)
                {
                    if (row.Data.Boxes[i] is { } box)
                    {
                        // What is not shown needs no room: the axis of Excel ends at the whiskers then, too.
                        (row.From[i], row.To[i]) = row.Data.Series.Box.Outliers ? (box.Least, box.Most) : (box.Low, box.High);
                    }
                }
            }
            return rows;
        }
        for (var i = 0; i < count; i++)
        {
            double up = 0, down = 0;
            var whole = g.Stacking == Stacking.Full ? WholeOf(g, series, i) : 1;
            foreach (var row in rows)
            {
                var v = i < row.Data.Values.Count ? row.Data.Values[i] : null;
                var isEmpty = v is null && !(i < row.Data.Items.Count && row.Data.Items.Values[i].IsError);
                if (g.Stacking == Stacking.None)
                {
                    // An area has no gaps: it falls to its foot where there is nothing.
                    // How often something comes is counted from nothing, however close to each other the numbers are.
                    row.From[i] = g.Kind == ChartKind.Histogram ? 0 : null;
                    row.To[i] = v ?? (isEmpty && _chart.Missing != Missing.Span && i < row.Data.Values.Count && (_chart.Missing == Missing.Zero || g.Kind == ChartKind.Area) ? 0 : null);
                    continue;
                }
                if (whole <= 0)
                {
                    continue;
                }
                var part = (v ?? 0) / whole;
                if (g.Kind is ChartKind.Column or ChartKind.Bar)
                {
                    if (v is null)
                    {
                        continue;
                    }
                    ref var end = ref part >= 0 ? ref up : ref down;
                    row.From[i] = end;
                    row.To[i] = end += part;
                }
                else
                {
                    row.From[i] = up;
                    row.To[i] = up += part;
                }
            }
        }
        foreach (var row in rows.Where(r => r.Data.Errors.Count > 0))
        {
            // On top of each other they stand at the end of their own part, and are as much smaller as that is.
            double Whole(int i) => g.Stacking == Stacking.Full ? WholeOf(g, series, i) : 1;
            row.Errors = [.. row.Data.Errors.Select(e => (e, (IReadOnlyList<(double, double)?>)[.. e.Ends.Select((end, i) =>
                end is var (from, to) && (e.Errors.Across ? i < row.Data.X.Count ? row.Data.X[i] : null : i < row.To.Length ? row.To[i] : null) is { } at && Whole(i) is > 0 and var whole
                    ? (at + (from / whole), at + (to / whole)) : ((double, double)?)null)]))];
        }
        return rows;
    }

    /// <summary>In a waterfall each bar begins where the one before it ended; a sum begins at zero, and what follows it goes on from there.</summary>
    private static void Fall(Row row)
    {
        var level = 0.0;
        for (var i = 0; i < row.Data.Values.Count; i++)
        {
            if (row.Data.Values[i] is { } v)
            {
                var from = Chart.ChangeAt(row.Data, i) == ChartChange.Total ? 0 : level;
                (row.From[i], row.To[i]) = (from, level = from + v);
            }
        }
    }

    // ---- Dividing the axes ----

    /// <param name="rails">Everything that is drawn, axis by axis.</param>
    /// <param name="plot">The room between the axes.</param>
    /// <param name="wide">The width the plot shares with the labels beside it.</param>
    private void Divide(List<Rails> rails, Frame plot, double wide)
    {
        foreach (var r in rails.Where(r => !r.IsFitted))
        {
            var flat = r.Flat;
            // An axis that is only a formality takes its places from the one that is shown (see below).
            FitTrends(r, r.Along.IsHidden ? rails.Find(x => !x.Along.IsHidden && x.Flat == flat) : null, flat ? plot.W : plot.H, flat);
        }
        // Names stand over the same names of the other axis, so all of them have the same places.
        if (rails.Exists(r => r.More != default))
        {
            var more = (rails.Max(r => r.More.Before), rails.Max(r => r.More.Behind));
            rails.ForEach(r => r.More = more);
        }
        foreach (var r in rails)
        {
            var flat = r.Flat;
            var (low, high) = (double.MaxValue, double.MinValue);
            var log = r.Value.LogBase is not null;
            IEnumerable<double> Ends(Row row, bool across) => row.Errors.Where(e => e.Bars.Errors.Across == across).SelectMany(e => e.Ends).OfType<(double From, double To)>().SelectMany(e => (double[])[e.From, e.To]);
            foreach (var v in r.Rows.SelectMany(row => row.To.Concat(row.From)).Concat(r.Rows.SelectMany(row => Ends(row, false).Select(x => (double?)x))).Concat(r.Rows.SelectMany(row => row.Fits.SelectMany(f => f.Curve().Select(p => (double?)p.Y)))))
            {
                if (v is { } x && (!log || x > 0))
                {
                    low = Math.Min(low, x);
                    high = Math.Max(high, x);
                }
            }
            var length = flat ? plot.W : plot.H;
            if (r.Along.Kind == AxisKind.Value)
            {
                var xs = r.Rows.SelectMany(row => row.Data.X.Where((x, i) => x is not null && row.Data.Values[i] is not null)).Select(x => x!.Value).Concat(r.Rows.SelectMany(row => row.Fits.SelectMany(f => (double[])[f.Range.From, f.Range.To]))).Concat(r.Rows.SelectMany(row => Ends(row, true))).DefaultIfEmpty(double.NaN).ToList();
                var (left, right) = (xs.Min(), xs.Max());
                if (r.Rows.Any(row => row.Data.Group.Kind == ChartKind.Bubble))
                {
                    // Bubbles stay inside as a whole.
                    var bubbles = BubblesOf(r, plot);
                    (left, right) = Around(left, right, length, bubbles.Select(b => (b.X, b.Radius)));
                    (low, high) = Around(low, high, plot.H, bubbles.Select(b => (b.Y, b.Radius)));
                }
                r.Across = Fit(r, r.Along, left, right, false, length, flat ? wide : null);
            }
            else
            {
                r.Slots = SlotsOf(r, length, flat);
            }
            (r.Low, r.High) = (low, high);
            r.Scale = Fit(r, r.Value, low, high, r.IsFull, flat ? plot.H : plot.W, flat ? null : wide);
        }
        // When one of two axes of values is switched off, everything stands on the other one, as in Excel (measured on 2026-12-28); with both of them switched off, too.
        if (rails is [var one, var two] && one.Flat == two.Flat && (one.Value.IsHidden || two.Value.IsHidden))
        {
            var main = one.Value.IsHidden && !two.Value.IsHidden ? two : one;
            one.Scale = two.Scale = Fit(main, main.Value, Math.Min(one.Low, two.Low), Math.Max(one.High, two.High), one.IsFull && two.IsFull, main.Flat ? plot.H : plot.W, main.Flat ? null : wide);
        }
        // An axis of names that is not shown is only a formality of the file: its series stand over the names that are.
        foreach (var r in rails.Where(r => r.Along.IsHidden))
        {
            if (rails.Find(x => !x.Along.IsHidden && x.Flat == r.Flat) is { } shown)
            {
                if (r.Slots is not null && shown.Slots is { } places && r.Slots.Count <= places.Count)
                {
                    r.Slots = places;
                }
                else if (r.Across is not null && shown.Slots is not null)
                {
                    // Points over the names of columns, though the file gives them numbers of their own.
                    (r.Across, r.Slots) = (null, shown.Slots);
                }
                else if (r.Across is not null && shown.Across is not null)
                {
                    r.Across = shown.Across;
                }
            }
            else if (r.Across is not null && r.Flat && rails.Find(x => !x.Flat && !x.Value.IsHidden) is { } lying)
            {
                // Points among lying bars go by the numbers of the bars.
                r.Across = lying.Scale;
            }
        }
    }

    /// <summary>The trend lines of all series on these axes, and the places they need beyond the values.</summary>
    private void FitTrends(Rails r, Rails? shown, double length, bool flat)
    {
        r.IsFitted = true;
        if (!r.Rows.Any(row => row.Data.Series.Trends.Count > 0))
        {
            return;
        }
        var isNumbers = r.Along.Kind == AxisKind.Value;
        // Where the dates are does not depend on the size of the picture.
        r.Slots = isNumbers ? null : SlotsOf(r, length, flat);
        if (r.Slots is { } own && shown is { Across: null } && SlotsOf(shown, length, flat) is var theirs && own.Count <= theirs.Count)
        {
            r.Slots = theirs;
        }
        double before = 0, behind = 0;
        foreach (var row in r.Rows.Where(row => row.Data.Group.CanHaveTrend))
        {
            var byX = row.Data.Group.Kind is ChartKind.Scatter or ChartKind.Bubble;
            List<(double, double?)> points = [.. Enumerable.Range(0, Math.Min(row.Data.Values.Count, 100_000)).Where(i => byX ? i < row.Data.X.Count && row.Data.X[i] is not null : i < r.Slots!.Places.Count)
                .Select(i => (byX ? row.Data.X[i]!.Value : r.Slots!.Places[i] + r.Shift, row.Data.Values[i]))];
            row.Fits = [.. row.Data.Series.Trends.Select(t => TrendFit.Of(isNumbers ? t : t with { Forward = Math.Min(t.Forward, 1000), Backward = Math.Min(t.Backward, 1000) }, points)).OfType<TrendFit>()];
            foreach (var f in row.Fits.Where(f => f.Trend.Kind != TrendKind.Average))
            {
                (before, behind) = (Math.Max(before, f.Trend.Backward), Math.Max(behind, f.Trend.Forward));
            }
        }
        if (!isNumbers)
        {
            // Half of a place is there anyway where the marks stand between the lines.
            var free = r.Slots!.Between ? 0.5 : 0;
            r.More = ((int)Math.Ceiling(Math.Max(0, before - free)), (int)Math.Ceiling(Math.Max(0, behind - free)));
        }
    }

    /// <summary>The ends an axis needs for bubbles to be seen as a whole.</summary>
    private static (double Low, double High) Around(double low, double high, double length, IEnumerable<(double At, double Radius)> bubbles)
    {
        var all = bubbles.ToList();
        if (!(high > low) || all.Count == 0)
        {
            return (low, high);
        }
        var (from, to) = (low, high);
        for (var pass = 0; pass < 6; pass++)
        {
            // The more room beyond the ends, the smaller a unit becomes.
            var unit = Math.Min((to - from) / Math.Max(length, 1), (high - low) / Math.Max(length, 1) * 3);
            (from, to) = (Math.Min(low, all.Min(b => b.At - (b.Radius * unit))), Math.Max(high, all.Max(b => b.At + (b.Radius * unit))));
        }
        return double.IsFinite(from) && double.IsFinite(to) ? (from, to) : (low, high);
    }

    /// <summary>As many lines as can be labelled readably.</summary>
    /// <param name="r">What is drawn on the axis.</param>
    /// <param name="axis">What the file says of it.</param>
    /// <param name="low">The lowest value.</param>
    /// <param name="high">The highest value.</param>
    /// <param name="full">The values are parts of a whole.</param>
    /// <param name="length">The length of the axis.</param>
    /// <param name="wide">On an axis that lies: the width it shares with what stands beside it.</param>
    private ValueScale Fit(Rails r, ChartAxis axis, double low, double high, bool full, double length, double? wide)
    {
        var (look, _) = Font(axis.Font);
        // Without labels only the lines need room.
        var isBare = axis.IsHidden || axis.Labels == AxisLabels.None;
        var near = r.Rows.FirstOrDefault()?.Data.Group.Kind == ChartKind.Box;
        for (var n = 10; ; n--)
        {
            var scale = ValueScale.For(low, high, axis, full, n, near: near);
            if (n == 1)
            {
                return scale;
            }
            var ticks = scale.Ticks.ToList();
            var need = isBare ? 6 * _zoom : wide is null ? HeightOf(look) * 1.7 : ticks.Max(t => WidthOf(NumberText(r, axis, t), look)) + (14 * _zoom);
            // Excel leaves so much room on an axis that lies, however short its labels are (measured on 2026-12-26: 39 points at 10 points of size, 43.5 at 14).
            var least = wide is null || axis.LogBase is not null ? 0 : Units(28.5) + (1.075 * look.Size);
            if (need * (ticks.Count - 1) <= length && least * (ticks.Count - 1) <= wide.GetValueOrDefault())
            {
                return scale;
            }
        }
    }

    private string NumberText(Rails r, ChartAxis axis, double v)
    {
        var first = r.Rows.FirstOrDefault()?.Data;
        var linked = ReferenceEquals(axis, r.Along) ? first is null ? "General" : SharedCategories(first).Format : r.IsFull ? "0%" : first?.Items.Format ?? "General";
        return _data.Text(v / axis.Unit, axis.FormatLinked ? linked : axis.Format ?? "General");
    }

    private SlotScale SlotsOf(Rails r, double length, bool flat)
    {
        var first = r.Named?.Data;
        if (first is { Group.Kind: ChartKind.Box, Categories.Count: 0 } && r.Rows.Count() is > 1 and var boxes)
        {
            // Nothing names the boxes but the series: each has a place of its own, and its name under it.
            return SlotScale.Names(boxes, [.. r.Rows.Select(row => row.Data.Name)], true, r.Along.Reversed);
        }
        var count = r.Rows.Where(row => row.Data.Group.Kind != ChartKind.Scatter || row.Data == first).Select(row => row.To.Length).DefaultIfEmpty(0).Max();
        var between = r.Value.Between || r.Groups.Any(g => g.Group.Kind is ChartKind.Column or ChartKind.Bar or ChartKind.Histogram or ChartKind.Waterfall or ChartKind.Box);
        var items = first is null ? ChartItems.None : SharedCategories(first);
        var axis = r.Along;
        if (axis.Kind == AxisKind.Date && count > 0 && items.Count >= count && items.Values.Take(count).All(v => v.IsNumber && v.Number is >= 0 and <= Serial.Max))
        {
            var (look, _) = Font(axis.Font);
            string Written(double d) => _data.Text(d, axis is { FormatLinked: false, Format: { } own } ? own : items.Format);
            List<double> dates = [.. items.Values.Take(count).Select(v => v.Number)];
            var need = flat ? Math.Max(WidthOf(Written(dates.Min()), look), WidthOf(Written(dates.Max()), look)) + (12 * _zoom) : HeightOf(look) * 1.3;
            return SlotScale.Dates(dates, axis, between, (int)(length / need) + (between ? 0 : 1), _data.Book.Date1904, Written, r.More.Behind, r.More.Before);
        }
        List<string> texts = [.. Enumerable.Range(0, count).Select(i => first is null ? "" : CategoryOf(first, i, axis))];
        List<IReadOnlyList<(int, int, string)>> groups = [];
        for (var l = 0; l < items.Outer.Count; l++)
        {
            var level = items.Outer[l];
            var list = new List<(int From, int To, string Text)>();
            for (var i = 0; i < Math.Min(count, level.Count); i++)
            {
                // A group ends where the one around it does, even if nothing is written there: what is folded away has no names inside.
                if (!level[i].IsEmpty || list.Count == 0 || items.Outer.Skip(l + 1).Any(o => i < o.Count && !o[i].IsEmpty))
                {
                    list.Add((i, i, _data.Text(level[i], "General")));
                }
                else
                {
                    list[^1] = list[^1] with { To = i };
                }
            }
            groups.Add(list);
        }
        if (!flat && groups.Count > 0)
        {
            // Beside lying bars there is one column of names; the first of a group tells the group as well.
            foreach (var (from, _, text) in groups.SelectMany(g => g).Where(g => g.Item3.Length > 0))
            {
                texts[from] = text + " – " + texts[from];
            }
            groups = [];
        }
        return SlotScale.Names(count, texts, between, axis.Reversed, groups, r.More.Before, r.More.Behind);
    }

    // ---- The axes at the sides ----

    private List<Ruler> RulersOf(List<Rails> rails, Frame plot, Frame room, bool titles)
    {
        var rulers = new List<Ruler>();
        foreach (var r in rails)
        {
            var values = r.Scale;
            Add(r, r.Along, !r.Flat, Crossing(r.Along, values), values.At(values.Min), values.At(values.Max));
            if (r.Across is { } x)
            {
                Add(r, r.Value, r.Flat, Crossing(r.Value, x), x.At(x.Min), x.At(x.Max));
            }
            else
            {
                var slots = r.Slots!;
                var (first, last) = slots.Reversed ? (1.0, 0.0) : (0.0, 1.0);
                Add(r, r.Value, r.Flat, r.Value.CrossesAt is { } at ? slots.Edge(Math.Clamp(at - 1, 0, slots.Count)) : r.Value.Crosses == "max" ? last : first, first, last);
            }
        }
        return rulers;

        static double Crossing(ChartAxis axis, ValueScale other) =>
            other.At(Math.Clamp(axis.CrossesAt ?? (axis.Crosses switch { "min" => other.Min, "max" => other.Max, _ => other.Base }), other.Min, other.Max));

        void Add(Rails r, ChartAxis axis, bool vertical, double cross, double low, double high)
        {
            // The newer charts have one axis of names for both axes of numbers.
            if (axis.IsHidden || rulers.Exists(u => u.Axis == axis))
            {
                return;
            }
            // Labels always stand outside the plot: beside an axis in its middle they would be covered by the marks.
            var place = axis.Labels switch { AxisLabels.Low => low, AxisLabels.High => high, _ => cross };
            var (look, color) = Font(axis.Font);
            var u = new Ruler(axis, vertical ? place > 0.999 ? Side.Right : Side.Left : place > 0.999 ? Side.Top : Side.Bottom, cross, look, color);
            var isNames = ReferenceEquals(axis, r.Along) && r.Slots is not null;
            if (axis.Labels != AxisLabels.None)
            {
                if (isNames)
                {
                    Names(u, r, vertical ? plot.H : plot.W, vertical ? room.W * 0.4 : room.H * 0.35);
                }
                else
                {
                    Numbers(u, r, ReferenceEquals(axis, r.Along) ? r.Across! : r.Scale, vertical ? plot.H : plot.W);
                }
            }
            if (titles)
            {
                var text = axis.Title is { } t && _data.TextOf(Chart.Child(t.Xml, "tx"), _data.Book.Sheets[0]) is { } own ? own.Replace('\n', ' ') : "";
                if (axis.Unit != 1)
                {
                    var unit = "× " + NumberFormat.For("#,##0").Format(axis.Unit, _data.Culture).Text;
                    text = text.Length > 0 ? $"{text} ({unit})" : unit;
                }
                if (text.Length > 0)
                {
                    (u.TitleLook, u.TitleColor) = Font(axis.Title?.Font ?? ChartFont.Auto, 10, bold: true);
                    u.Title = Shorten(text, u.TitleLook, vertical ? plot.H : plot.W);
                    u.TitleRoom = HeightOf(u.TitleLook) + Gap;
                }
            }
            rulers.Add(u);
        }
    }

    private void Numbers(Ruler u, Rails r, ValueScale scale, double length)
    {
        var line = HeightOf(u.Look);
        List<(double At, string Text)> all = [.. scale.Ticks.Select(t => (scale.At(t), NumberText(r, u.Axis, t)))];
        if (all.Count == 0)
        {
            return;
        }
        var widest = all.Max(l => WidthOf(l.Text, u.Look));
        // The file may ask for more lines than can be labelled.
        var need = u.IsVertical ? line : widest + (6 * _zoom);
        var apart = all.Count > 1 ? Math.Abs(all[1].At - all[0].At) * length : length;
        var every = Math.Max(1, (int)Math.Ceiling(need / Math.Max(apart, 0.01)));
        u.Labels = [.. all.Where((_, i) => i % every == 0).Select(l => (l.At, (IReadOnlyList<string>)[l.Text]))];
        var half = u.IsVertical ? line / 2 : widest / 2;
        u.Gap = u.IsVertical ? Gap : Math.Max(Gap, line * 0.55);
        u.Room = u.LabelRoom = (u.IsVertical ? widest : line) + u.Gap;
        u.Over = (half, half);
    }

    private void Names(Ruler u, Rails r, double length, double most)
    {
        var slots = r.Slots!;
        var line = HeightOf(u.Look);
        var slot = Math.Max(length * slots.Slot, 0.001);
        var regular = slots.IsDates;
        // Not even slanted labels can be closer to each other than a line is high.
        var every = regular ? 1 : Math.Max(u.Axis.LabelSkip ?? 1, (int)Math.Ceiling(line * (u.IsVertical ? 1.05 : 1.2) / slot));
        // Of a hundred thousand names only those that are written are looked at.
        List<(int Place, string Text)> Chosen(int n) => [.. Enumerable.Range(0, (slots.Labels.Count + n - 1) / n).Select(i => slots.Labels[i * n])];
        var chosen = Chosen(every);
        List<IReadOnlyList<string>> lines;
        if (u.IsVertical)
        {
            var allowed = regular ? 1 : Math.Clamp((int)(slot * every / line), 1, 3);
            lines = [.. chosen.Select(l => (IReadOnlyList<string>)Wrap(l.Text, u.Look, most, allowed))];
            u.Gap = Gap;
            u.LabelRoom = lines.SelectMany(l => l).Select(l => WidthOf(l, u.Look)).DefaultIfEmpty(0).Max() + Gap;
            u.Over = (line / 2, line / 2);
        }
        else
        {
            double Widest() => chosen.Select(l => l.Text.Split('\n').Max(t => WidthOf(t, u.Look))).DefaultIfEmpty(0).Max();
            var room = (slot * every) - (6 * _zoom);
            var first = r.Named?.Data;
            if (regular || Widest() <= room)
            {
                lines = [.. chosen.Select(l => (IReadOnlyList<string>)[l.Text])];
            }
            else if (room > 0 && chosen.SelectMany(l => l.Text.Split(' ', '\n')).Max(w => WidthOf(w, u.Look)) <= room && chosen.Select(l => (IReadOnlyList<string>)Wrap(l.Text, u.Look, room, 4)).ToList() is var wrapped && wrapped.All(l => l.Count <= 3))
            {
                lines = wrapped;
            }
            else if (first is not null && SharedCategories(first) is { Count: > 0 } items && items.Values.All(v => v.IsNumber) || first is not null && SharedCategories(first).Count == 0 || first is { Steps.Count: > 0, Group.Bins.Sorted: false })
            {
                // Numbers can be left out without anything being lost: the others tell what is between them.
                while (every < slots.Labels.Count && Widest() > (slot * every) - (6 * _zoom))
                {
                    every++;
                    chosen = Chosen(every);
                }
                lines = [.. chosen.Select(l => (IReadOnlyList<string>)[l.Text])];
            }
            else
            {
                u.IsSlanted = true;
                var limit = Math.Max(line * 2, (most / Slant) - line);
                lines = [.. chosen.Select(l => (IReadOnlyList<string>)[Shorten(l.Text.Replace('\n', ' '), u.Look, limit)])];
            }
            var width = lines.SelectMany(l => l).Select(l => WidthOf(l, u.Look)).DefaultIfEmpty(0).Max();
            double before = 0, after = 0;
            for (var i = 0; i < chosen.Count; i++)
            {
                var w = lines[i].Max(l => WidthOf(l, u.Look));
                var x = slots.At(chosen[i].Place) * length;
                // Slanted texts end under their mark and come from the left (over the plot they begin there and go to the right).
                var (left, right) = u.IsSlanted ? u.Side == Side.Bottom ? (Slant * w, line / 2) : (line / 2, Slant * w) : (w / 2, w / 2);
                before = Math.Max(before, left - x);
                after = Math.Max(after, x + right - length);
            }
            u.Over = (before, after);
            // A name reaching out to the left must not run into the lowest number of the other axis.
            u.Gap = before > 0 || after > 0 ? Math.Max(Gap, line * 0.55) : Gap;
            u.LabelRoom = u.Gap + (u.IsSlanted ? (Slant * (width + line)) : lines.Select(l => l.Count).DefaultIfEmpty(1).Max() * line);
        }
        u.Labels = [.. chosen.Select((l, i) => (slots.At(l.Place), lines[i]))];
        u.Room = u.LabelRoom;
        if (!u.IsVertical)
        {
            foreach (var level in slots.Groups)
            {
                u.Groups.Add([.. level.Select(g => (slots.Edge(g.From), slots.Edge(g.To + 1), g.Text))]);
                u.Room += line + (4 * _zoom);
            }
        }
    }

    /// <summary>The sine of 45 degrees.</summary>
    private static readonly double Slant = Math.Sqrt(0.5);

    private void AxisOf(Ruler u)
    {
        var look = u.Look;
        var line = HeightOf(look);
        if (!u.Axis.Line.Color.IsNone)
        {
            // Vertical axes of numbers have no line unless the file gives one: the lines of the grid begin at them.
            if (u.Axis.Kind != AxisKind.Value || !u.Axis.Line.Color.IsAuto || !u.IsVertical)
            {
                var at = Math.Clamp(u.Cross, 0, 1);
                _shapes.Add(new LineShape(ShapeRole.Axis, u.IsVertical ? [new(_plot.X + (at * _plot.W), _plot.Y), new(_plot.X + (at * _plot.W), _plot.Bottom)] : [new(_plot.X, _plot.Bottom - (at * _plot.H)), new(_plot.Right, _plot.Bottom - (at * _plot.H))])
                {
                    Line = u.Axis.Line.Color, Width = Units(u.Axis.Line.Width ?? 0.75), Dash = u.Axis.Line.Dash,
                });
            }
        }
        foreach (var (at, lines) in u.Labels)
        {
            if (u.IsVertical)
            {
                var y = _plot.Bottom - (at * _plot.H) - (lines.Count * line / 2);
                for (var i = 0; i < lines.Count; i++)
                {
                    var w = WidthOf(lines[i], look);
                    Text(lines[i], look, u.Color, new Frame(u.Side == Side.Left ? _plot.X - u.Start - u.Gap - w : _plot.Right + u.Start + u.Gap, y + (i * line), w, line));
                }
                continue;
            }
            var x = _plot.X + (at * _plot.W);
            var below = u.Side == Side.Bottom;
            var edge = below ? _plot.Bottom + u.Start + u.Gap : _plot.Y - u.Start - u.Gap;
            if (u.IsSlanted)
            {
                var w = WidthOf(lines[0], look);
                var pivot = new Spot(x, edge + (line * Slant / 2 * (below ? 1 : -1)));
                Text(lines[0], look, u.Color, new Frame(below ? x - w : x, pivot.Y - (line / 2), w, line), -45, pivot);
                continue;
            }
            for (var i = 0; i < lines.Count; i++)
            {
                var w = WidthOf(lines[i], look);
                Text(lines[i], look, u.Color, new Frame(x - (w / 2), below ? edge + (i * line) : edge - ((lines.Count - i) * line), w, line));
            }
        }
        for (var i = 0; i < u.Groups.Count; i++)
        {
            var far = u.Start + u.LabelRoom + (i * (line + (4 * _zoom))) + (2 * _zoom);
            var y = u.Side == Side.Bottom ? _plot.Bottom + far : _plot.Y - far - line;
            foreach (var (from, to, text) in u.Groups[i])
            {
                var (a, b) = (_plot.X + (Math.Min(from, to) * _plot.W), _plot.X + (Math.Max(from, to) * _plot.W));
                var shown = Shorten(text, look, b - a - (4 * _zoom));
                var w = WidthOf(shown, look);
                Text(shown, look, u.Color, new Frame(((a + b) / 2) - (w / 2), y, w, line));
                foreach (var x in (double[])[a, b])
                {
                    _shapes.Add(new LineShape(ShapeRole.Grid, [new(x, u.Side == Side.Bottom ? _plot.Bottom : _plot.Y), new(x, u.Side == Side.Bottom ? y + line : y)]) { Width = Units(0.75) });
                }
            }
        }
        if (u.Title.Length > 0)
        {
            var (w, h) = _measure(u.Title, u.TitleLook);
            var far = u.Start + u.Room + Gap + (h / 2);
            var middle = u.Side switch
            {
                Side.Left => new Spot(_plot.X - far, _plot.Center.Y),
                Side.Right => new Spot(_plot.Right + far, _plot.Center.Y),
                Side.Top => new Spot(_plot.Center.X, _plot.Y - far),
                _ => new Spot(_plot.Center.X, _plot.Bottom + far),
            };
            Text(u.Title, u.TitleLook, u.TitleColor, new Frame(middle.X - (w / 2), middle.Y - (h / 2), w, h), u.IsVertical ? -90 : 0, middle);
        }
    }

    private void GridLines(Rails r, bool flat)
    {
        void Across(double at, ChartLine line, bool minor)
        {
            if (at is > -0.0001 and < 1.0001 && !line.Color.IsNone)
            {
                _shapes.Add(new LineShape(ShapeRole.Grid, [Place(0, at, flat), Place(1, at, flat)]) { Line = line.Color, Width = Units((line.Width ?? 0.75) * (minor ? 0.6 : 1)), Dash = line.Dash });
            }
        }
        void Up(double at, ChartLine line)
        {
            if (at is > -0.0001 and < 1.0001 && !line.Color.IsNone)
            {
                _shapes.Add(new LineShape(ShapeRole.Grid, [Place(at, 0, flat), Place(at, 1, flat)]) { Line = line.Color, Width = Units(line.Width ?? 0.75), Dash = line.Dash });
            }
        }
        if (r.Value is { MinorGrid: { } fine, LogBase: null } && (r.Value.MinorStep ?? (r.Scale.Step / 5)) is var small && (r.Scale.Max - r.Scale.Min) / small * 4 * _zoom < (flat ? _plot.H : _plot.W))
        {
            foreach (var t in (r.Scale with { Step = small }).Ticks)
            {
                Across(r.Scale.At(t), fine, minor: true);
            }
        }
        if (r.Value.Grid is { } grid)
        {
            foreach (var t in r.Scale.Ticks)
            {
                Across(r.Scale.At(t), grid, minor: false);
            }
        }
        if (r.Along.Grid is { } bars)
        {
            if (r.Across is { } x)
            {
                foreach (var t in x.Ticks)
                {
                    Up(x.At(t), bars);
                }
            }
            else if (r.Slots is { } slots && slots.Count * 4 * _zoom < (flat ? _plot.W : _plot.H))
            {
                for (var i = 0; i <= slots.Count - (slots.Between ? 0 : 1); i++)
                {
                    Up(slots.Edge(i), bars);
                }
            }
        }
    }
}
