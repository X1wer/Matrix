// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
namespace Matrix.Sheets.Charts;

/// <summary>Charts without axes of numbers: funnels, treemaps and sunbursts.</summary>
public sealed partial class ChartLayout
{
    // ---- Funnels ----

    /// <summary>Bars in the middle, the largest as wide as there is room; what is not above zero has none.</summary>
    private void Narrowing(Frame room)
    {
        _plot = room;
        if (_data.Series is not [var s, ..] || s.Values.Count == 0)
        {
            return;
        }
        var axis = _chart.Axes.FirstOrDefault();
        var (look, color) = Font(axis?.Font ?? ChartFont.Auto);
        var line = HeightOf(look);
        var count = s.Values.Count;
        var place = room.H / count;
        var hasNames = axis is not { IsHidden: true } && axis?.Labels != AxisLabels.None;
        var every = Math.Max(1, (int)Math.Ceiling(line / Math.Max(place, 0.01)));
        List<(int Point, IReadOnlyList<string> Lines)> names = hasNames ? [.. Enumerable.Range(0, count).Where(i => i % every == 0).Select(i => (i, (IReadOnlyList<string>)Wrap(CategoryOf(s, i, axis), look, room.W * 0.34, Math.Clamp((int)(place * every / line), 1, 3))))] : [];
        var beside = names.SelectMany(n => n.Lines).Select(l => WidthOf(l, look)).DefaultIfEmpty(0).Max();
        beside = beside > 0 ? beside + (2 * Gap) : 0;
        _plot = new Frame(room.X + beside, room.Y, Math.Max(1, room.W - beside), room.H);
        foreach (var (i, lines) in names)
        {
            var y = room.Y + ((i + 0.5) * place) - (lines.Count * line / 2);
            for (var k = 0; k < lines.Count; k++)
            {
                var w = WidthOf(lines[k], look);
                Text(lines[k], look, color, new Frame(_plot.X - Gap - w, y + (k * line), w, line));
            }
        }
        var most = s.Values.Max(v => v ?? 0);
        if (!(most > 0))
        {
            return;
        }
        var high = Math.Max(0.7, place / (1 + (s.Group.Gap / 100)));
        var first = s.Values.FirstOrDefault(v => v > 0);
        var labels = new List<Action>();
        for (var i = 0; i < count; i++)
        {
            if (s.Values[i] is not { } v || !(v > 0))
            {
                continue;
            }
            var wide = Math.Max(_zoom, v / most * _plot.W);
            var box = new Frame(_plot.Center.X - (wide / 2), _plot.Y + ((i + 0.5) * place) - (high / 2), wide, high);
            var paint = Filled(s, i);
            _shapes.Add(Painted(new BoxShape(ShapeRole.Mark, box), paint, clipped: false) with { Apart = false });
            _hits.Add(new ChartHit(0, i, new Spot(box.Right, box.Center.Y)) { Box = box, Share = first is { } f ? v / f : null });
            if (i % every == 0 && s.Series.Labels is { } l && LabelText(s, i, CategoryOf(s, i), null) is { Length: > 0 } text)
            {
                labels.Add(() =>
                {
                    // In the bar where it fits there, otherwise at its right end.
                    if (!TryLabel(text, l, (w, h) => new Frame(box.Center.X - (w / 2), box.Center.Y - (h / 2), w, h), paint.Fill, f => f.W <= box.W - (2 * _zoom) && f.H <= box.H + (2 * _zoom)))
                    {
                        TryLabel(text, l, (w, h) => new Frame(box.Right + Gap, box.Center.Y - (h / 2), w, h), ChartColor.None);
                    }
                });
            }
        }
        labels.ForEach(l => l());
    }

    // ---- Items in groups ----

    private void Tree(Frame room)
    {
        _plot = room;
        if (_data.Series is not [{ Tree: { } tree } s, ..] || !(tree.Top.Sum > 0))
        {
            return;
        }
        if (s.Group.Kind == ChartKind.Treemap)
        {
            Tiles(s, tree, room);
        }
        else
        {
            Rings(s, tree, room);
        }
    }

    /// <summary>The look of a branch: its own, or that of the nearest group around it that has one, or the colour of the outermost group.</summary>
    private ChartLook LookOf(SeriesData s, ChartBranch branch)
    {
        ChartColor fill = default;
        for (var b = branch; b is { Parent: not null } && fill.IsAuto; b = b.Parent)
        {
            fill = s.Series.Points.TryGetValue(b.Number, out var own) ? own.Look.Fill : default;
        }
        var line = s.Series.Points.TryGetValue(branch.Number, out var known) && known.Look.Line is { Color.IsAuto: false } drawn ? drawn : s.Series.Look.Line;
        return new ChartLook(fill.Or(s.Series.Look.Fill).Or(_chart.Automatic(branch.Root.Place)), line);
    }

    /// <summary>Rectangles as near to squares as they can be, the largest first (Bruls, Huizing and van Wijk).</summary>
    private static List<(ChartBranch Branch, Frame Place)> Squares(IEnumerable<ChartBranch> parts, Frame room)
    {
        var rest = parts.Where(p => p.Sum > 0).OrderByDescending(p => p.Sum).ToList();
        var result = new List<(ChartBranch, Frame)>();
        var sum = rest.Sum(p => p.Sum);
        if (!(sum > 0) || !double.IsFinite(sum))
        {
            return result;
        }
        var unit = room.W * room.H / sum;
        for (var i = 0; i < rest.Count;)
        {
            var side = Math.Max(0.001, Math.Min(room.W, room.H));
            // As many go beside each other as make the row better, not worse.
            var (n, total, worst) = (0, 0.0, double.PositiveInfinity);
            while (i + n < rest.Count)
            {
                var more = total + (rest[i + n].Sum * unit);
                var thick = more / side;
                var now = Math.Max(rest[i].Sum * unit / (thick * thick), thick * thick / (rest[i + n].Sum * unit));
                if (n > 0 && now > worst)
                {
                    break;
                }
                (n, total, worst) = (n + 1, more, now);
            }
            var upright = room.W >= room.H;
            var far = Math.Min(total / side, upright ? room.W : room.H);
            var at = 0.0;
            for (var k = i; k < i + n; k++)
            {
                var part = rest[k].Sum * unit / total * side;
                result.Add((rest[k], upright ? new Frame(room.X, room.Y + at, far, part) : new Frame(room.X + at, room.Y, part, far)));
                at += part;
            }
            room = upright ? new Frame(room.X + far, room.Y, Math.Max(0, room.W - far), room.H) : new Frame(room.X, room.Y + far, room.W, Math.Max(0, room.H - far));
            i += n;
        }
        return result;
    }

    private void Tiles(SeriesData s, ChartTree tree, Frame room)
    {
        var labels = s.Series.Labels;
        var (look, _) = Font(labels?.Font ?? ChartFont.Auto);
        var bold = look with { Bold = true };
        var line = HeightOf(look);
        var pad = 4 * _zoom;
        var whole = tree.Top.Sum;
        var open = new Queue<(ChartBranch Branch, Frame Place)>([(tree.Top, room)]);
        var strips = new List<(ChartBranch Branch, Frame Place)>();
        while (open.TryDequeue(out var next))
        {
            var place = next.Place;
            var isGroup = next.Branch.Parts.Any(p => p.Sum > 0);
            if (next.Branch is { Depth: 1 } && isGroup && tree.Depth > 1)
            {
                strips.Add((next.Branch, place));
                if (s.Group.Parents == ParentNames.Strip && place.H > line * 2.5 && place.W > line * 2)
                {
                    place = place with { Y = place.Y + line + pad, H = place.H - line - pad };
                }
            }
            if (isGroup && (next.Branch.Parent is null || place is { W: > 2, H: > 2 }))
            {
                foreach (var part in Squares(next.Branch.Parts, place))
                {
                    open.Enqueue(part);
                }
                continue;
            }
            if (next.Branch.Parent is null)
            {
                continue;
            }
            var paint = LookOf(s, next.Branch);
            _shapes.Add(Painted(new BoxShape(ShapeRole.Mark, place), paint, clipped: false) with { Apart = paint.Line.Color.IsAuto && Math.Min(place.W, place.H) > 3 * _zoom });
            _hits.Add(new ChartHit(0, next.Branch.Number, place.Center) { Box = place, Share = next.Branch.Sum / whole });
            if (labels is null || labels.Gone.Contains(next.Branch.Number))
            {
                continue;
            }
            // Its name at the bottom, where Excel has it, over it that of its group.
            var words = string.Join(", ", new[] { labels.Series ? s.Name : "", labels.Category ? next.Branch.Name : "" }.Where(p => p.Length > 0));
            var value = labels.Value ? ValueText(s, next.Branch.Number, labels.Format) : "";
            var room2 = place.W - (2 * pad);
            // The name of the group needs its line as well.
            var above = s.Group.Parents == ParentNames.Over && tree.Depth > 1 ? line : 0;
            var most = (int)((place.H - (pad / 2) - above) / line);
            if (room2 < line || most < 1)
            {
                continue;
            }
            var lines = new List<string>();
            var isWhole = value.Length > 0 && WidthOf(value, look) <= room2;
            if (labels.Separator is { Length: > 0 } between && words.Length > 0 && value.Length > 0 && WidthOf(words + between + value, look) <= room2 && !between.Contains('\n', StringComparison.Ordinal))
            {
                lines.Add(words + between + value);
            }
            else
            {
                if (words.Length > 0)
                {
                    lines.AddRange(Wrap(words, look, room2, isWhole && most > 1 ? most - 1 : most));
                    // One or two letters of a name tell nothing.
                    if (lines.Count == 0 || lines[^1] is { Length: < 4 } end && end.EndsWith(Ellipsis, StringComparison.Ordinal))
                    {
                        continue;
                    }
                }
                // A number is written as a whole or not at all: cut off it would be another one.
                if (isWhole && lines.Count < most)
                {
                    lines.Add(value);
                }
            }
            for (var k = 0; k < lines.Count; k++)
            {
                Text(lines[k], look, labels.Font.Color, new Frame(place.X + pad, place.Bottom - (pad / 2) - ((lines.Count - k) * line), WidthOf(lines[k], look), line), on: paint.Fill);
            }
        }
        foreach (var (branch, place) in strips)
        {
            var name = Shorten(branch.Name, bold, place.W - (2 * pad));
            if (labels is null || s.Group.Parents == ParentNames.None || name.Length == 0 || name.Length < 4 && name.EndsWith(Ellipsis, StringComparison.Ordinal) || place.H < line + pad)
            {
                continue;
            }
            var fill = LookOf(s, branch).Fill;
            var wide = WidthOf(name, bold);
            if (s.Group.Parents == ParentNames.Strip && place.H > line * 2.5 && place.W > line * 2)
            {
                var strip = place with { H = line + pad };
                _shapes.Add(new BoxShape(ShapeRole.Mark, strip) { Fill = Darker(fill), Apart = true });
                Text(name, bold, labels.Font.Color, new Frame(strip.X + pad, strip.Y + (pad / 2), wide, line), on: Darker(fill));
            }
            else if (s.Group.Parents == ParentNames.Over)
            {
                // It may lie over several items of one colour; a strip under the letters keeps the borders between them away.
                _shapes.Add(new BoxShape(ShapeRole.Mark, new Frame(place.X + _zoom, place.Y + _zoom, Math.Min(place.W - (2 * _zoom), wide + (2 * pad)), Math.Min(place.H - (2 * _zoom), line + (pad / 2)))) { Fill = Darker(fill) });
                Text(name, bold, labels.Font.Color, new Frame(place.X + pad, place.Y + _zoom + (pad / 4), wide, line), on: Darker(fill));
            }
        }
    }

    /// <summary>The outermost groups inside, their items around them; the largest first, clockwise from the top.</summary>
    private void Rings(SeriesData s, ChartTree tree, Frame room)
    {
        var center = room.Center;
        var radius = Math.Min(room.W, room.H) / 2;
        var thick = radius / (tree.Depth + 1);
        _plot = new Frame(center.X - radius, center.Y - radius, 2 * radius, 2 * radius) is var circle && circle.W >= Math.Min(room.W, room.H) * 0.5 ? room : circle;
        var whole = tree.Top.Sum;
        var open = new Queue<(ChartBranch Branch, double From, double Sweep)>([(tree.Top, 0.0, 360.0)]);
        var labels = new List<Action>();
        var (look, _) = Font(s.Series.Labels?.Font ?? ChartFont.Auto);
        var line = HeightOf(look);
        while (open.TryDequeue(out var next))
        {
            var (branch, from, sweep) = next;
            if (branch.Parent is not null)
            {
                var slice = new SliceShape(center, (branch.Depth + 1) * thick, branch.Depth * thick, from, sweep);
                var paint = LookOf(s, branch);
                _shapes.Add(Painted(slice, paint, clipped: false) with { Apart = paint.Line.Color.IsAuto && sweep * Math.PI / 180 * slice.Outer > 2 * _zoom });
                _hits.Add(new ChartHit(0, branch.Number, slice.At(from + (sweep / 2), (slice.Inner + slice.Outer) / 2)) { Slice = slice, Share = branch.Sum / whole });
                if (s.Series.Labels is { } l && sweep * Math.PI / 180 * slice.Outer > line * 0.9 && !l.Gone.Contains(branch.Number) && (l.Category ? branch.Name : "") is var name && (l.Value ? ValueText(s, branch.Number, l.Format) : "") is var value && (name.Length > 0 || value.Length > 0))
                {
                    var text = name.Length > 0 && value.Length > 0 ? name + (l.Separator is { Length: > 0 } sep ? sep : "\n") + value : name + value;
                    labels.Add(() => RingLabel(text, name, l, slice, paint.Fill, look, line));
                }
            }
            // What the group has of its own comes first and is empty around it.
            var angle = from + (branch.Sum > 0 ? branch.Own / branch.Sum * sweep : 0);
            foreach (var (part, _) in branch.Parts.Select((p, i) => (p, i)).Where(p => p.p.Sum > 0).OrderByDescending(p => p.p.Sum).ThenByDescending(p => p.i))
            {
                var share = part.Sum / branch.Sum * sweep;
                open.Enqueue((part, angle, share));
                angle += share;
            }
        }
        labels.ForEach(l => l());
    }

    /// <summary>Level where it fits, otherwise turned towards the middle; what does not fit is said when one points at it.</summary>
    private void RingLabel(string text, string name, ChartLabels labels, SliceShape slice, ChartColor fill, TextLook look, double line)
    {
        var middle = slice.From + (slice.Sweep / 2);
        var at = slice.At(middle, (slice.Inner + slice.Outer) / 2);
        bool Inside(Frame f) => slice.Contains(f.X, f.Y) && slice.Contains(f.Right, f.Y) && slice.Contains(f.X, f.Bottom) && slice.Contains(f.Right, f.Bottom);
        foreach (var shown in (string[])[text, name.Length > 0 ? name : text])
        {
            if (TryLabel(shown, labels, (w, h) => new Frame(at.X - (w / 2), at.Y - (h / 2), w, h), fill, Inside))
            {
                return;
            }
        }
        var single = (name.Length > 0 ? name : text).Replace('\n', ' ');
        var wide = WidthOf(single, look);
        if (wide > slice.Outer - slice.Inner - (4 * _zoom) || slice.Sweep * Math.PI / 180 * slice.Inner < line * 0.95)
        {
            return;
        }
        // Never upside down.
        var turned = middle % 360;
        var angle = turned < 180 ? turned - 90 : turned + 90;
        Text(single, look, labels.Font.Color, new Frame(at.X - (wide / 2), at.Y - (line / 2), wide, line), angle, at, fill);
    }
}
