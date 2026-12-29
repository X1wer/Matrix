// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
namespace Matrix.Sheets.Charts;

/// <summary>The values as a table below the chart, every column under the marks it belongs to.</summary>
public sealed partial class ChartLayout
{
    private sealed class TableRoom(ChartTable table, TextLook look, Matrix.Sheets.Model.Rgb? color)
    {
        public ChartTable Table { get; } = table;

        public TextLook Look { get; } = look;

        public Matrix.Sheets.Model.Rgb? Color { get; } = color;

        /// <summary>Its first row has the names that would stand under the axis.</summary>
        public bool ReplacesNames { get; init; }

        /// <summary>How far below the plot it begins.</summary>
        public double Start { get; set; }

        public double Height { get; init; }

        /// <summary>The width of the column with the names of the series, left of the plot.</summary>
        public double Names { get; init; }

        public double Line { get; init; }

        public double HeadHeight { get; init; }

        public IReadOnlyList<IReadOnlyList<string>> Head { get; init; } = [];

        public IReadOnlyList<(SeriesData Series, string Name, IReadOnlyList<string> Cells)> Rows { get; init; } = [];

        /// <summary>The widest number; numbers are never shortened.</summary>
        public double Widest { get; init; }
    }

    private TableRoom TableOf(ChartTable table, List<Rails> rails, double width)
    {
        var (look, color) = Font(table.Font);
        var line = HeightOf(look);
        var pad = 3 * _zoom;
        var main = rails.Find(r => !r.Along.IsHidden) ?? rails[0];
        List<SeriesData> series = [.. _data.Series.Where(s => !s.Group.IsShare)];
        var count = series.Count == 0 ? 0 : series.Max(s => s.Values.Count);
        if (count == 0 || count * 10 * _zoom > width || series.Count > 30)
        {
            // Not even one figure would fit; there is no need to write them all down.
            return new TableRoom(table, look, color) { Widest = double.PositiveInfinity };
        }
        var column = width / count;
        var first = main.Named?.Data ?? series[0];
        var head = Enumerable.Range(0, count).Select(i => (IReadOnlyList<string>)Wrap(CategoryOf(first, i, main.Along), look, Math.Max(1, column - (2 * pad)), 3)).ToList();
        // The series lie in the table as they lie in the chart: what is on top is above.
        if (main.Flat ? series.Exists(s => s.Group.Stacking != Stacking.None) : !main.Along.Reversed)
        {
            series.Reverse();
        }
        var key = table.Keys ? 24 * _zoom : 0;
        var most = _room.W * 0.28;
        List<(SeriesData, string, IReadOnlyList<string>)> rows = [.. series.Select(s => (s, Shorten(s.Name, look, most - key), (IReadOnlyList<string>)[.. Enumerable.Range(0, count).Select(i => s.Items.Values.Count > i && s.Items.Values[i].IsError ? "" : ValueText(s, i))]))];
        var headHeight = (head.Max(h => h.Count) * line) + (2 * pad);
        var height = line + (2 * pad);
        return new TableRoom(table, look, color)
        {
            ReplacesNames = main is { Flat: true, Along: { Labels: not AxisLabels.High, Kind: AxisKind.Category, Reversed: false }, Slots: { Between: true, Groups.Count: 0 } slots } && slots.Count == count,
            Line = height, HeadHeight = headHeight, Height = headHeight + (height * rows.Count), Names = key + rows.Max(r => WidthOf(r.Item2, look)) + (2 * pad),
            Head = head, Rows = rows,
            // Years over the columns are numbers, too.
            Widest = Math.Max(rows.Max(r => r.Item3.Max(t => WidthOf(t, look))), Enumerable.Range(0, count).Select(i => CategoryOf(first, i, main.Along)).Where(IsNumber).Select(t => WidthOf(t, look)).DefaultIfEmpty(0).Max()) + (2 * pad),
        };
    }

    private static bool Fits(TableRoom table, double width) => table.Head.Count > 0 && table.Widest <= width / table.Head.Count;

    private void Table(TableRoom t)
    {
        var count = t.Head.Count;
        var column = _plot.W / count;
        var line = HeightOf(t.Look);
        var pad = 3 * _zoom;
        var top = _plot.Bottom + t.Start + (t.ReplacesNames ? 0 : Gap);
        var left = _plot.X - t.Names;
        void Ruled(double x1, double y1, double x2, double y2) => _shapes.Add(new LineShape(ShapeRole.Grid, [new(x1, y1), new(x2, y2)]) { Line = t.Table.Line.Color, Width = Units(t.Table.Line.Width ?? 0.75), Dash = t.Table.Line.Dash });
        for (var i = 0; i < count; i++)
        {
            for (var k = 0; k < t.Head[i].Count; k++)
            {
                var w = WidthOf(t.Head[i][k], t.Look);
                Text(t.Head[i][k], t.Look, t.Color, new Frame(_plot.X + ((i + 0.5) * column) - (w / 2), top + pad + (k * line), w, line));
            }
        }
        for (var r = 0; r < t.Rows.Count; r++)
        {
            var (series, name, cells) = t.Rows[r];
            var y = top + t.HeadHeight + (r * t.Line);
            if (t.Table.Keys)
            {
                Key(new Entry(name, series, -1), new Frame(left + pad, y + pad, 18 * _zoom, line));
            }
            Text(name, t.Look, t.Color, new Frame(left + pad + (t.Table.Keys ? 24 * _zoom : 0), y + pad, WidthOf(name, t.Look), line));
            for (var i = 0; i < count; i++)
            {
                if (cells[i].Length > 0)
                {
                    var w = WidthOf(cells[i], t.Look);
                    Text(cells[i], t.Look, t.Color, new Frame(_plot.X + ((i + 0.5) * column) - (w / 2), y + pad, w, line));
                }
            }
            if (t.Table.Across)
            {
                Ruled(left, y, _plot.Right, y);
            }
        }
        var (first, bottom) = (top + t.HeadHeight, top + t.Height);
        if (t.Table.Upright)
        {
            for (var i = 1; i < count; i++)
            {
                Ruled(_plot.X + (i * column), top, _plot.X + (i * column), bottom);
            }
            Ruled(_plot.X, top, _plot.X, bottom);
        }
        if (t.Table.Around)
        {
            Ruled(left, bottom, _plot.Right, bottom);
            Ruled(left, first, left, bottom);
            Ruled(_plot.Right, top, _plot.Right, bottom);
            Ruled(_plot.X, top, _plot.Right, top);
            if (!t.Table.Across)
            {
                Ruled(left, first, _plot.X, first);
            }
            if (!t.Table.Upright)
            {
                Ruled(_plot.X, top, _plot.X, first);
            }
        }
    }
}
