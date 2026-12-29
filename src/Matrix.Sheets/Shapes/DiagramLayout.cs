// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
namespace Matrix.Sheets.Shapes;

/// <summary>One shape of a diagram.</summary>
/// <param name="Role">"Item" with words, "Step" an arrow or a layer without any, "Line" from one item to another.</param>
/// <param name="Path">Which item it belongs to: "2", in a tree "2.1".</param>
/// <param name="Kind">What files call it.</param>
/// <param name="Box">Where it lies, in points from the corner of the diagram.</param>
internal sealed record DiagramPiece(string Role, string Path, string Kind, ShapeBox Box)
{
    public double Turn { get; init; }

    public IReadOnlyList<(string Name, double Value)> Handles { get; init; } = [];

    /// <summary>What stands on it: the item, and what belongs to it when it has no shape of its own.</summary>
    public IReadOnlyList<DiagramItem> Words { get; init; } = [];

    /// <summary>The words begin at the left, not in the middle.</summary>
    public bool AtLeft { get; init; }

    /// <summary>Which colour it has, from 0.</summary>
    public int Color { get; init; }

    /// <summary>The items a line goes from and to, and at which of their places.</summary>
    public (string From, int Begin, string To, int End) Ends { get; init; }
}

/// <param name="Pieces">The shapes, the lowest first.</param>
/// <param name="Size">The size of the letters of the items, in points.</param>
/// <param name="Width">How wide the whole of it is: more than was asked for when there was no room.</param>
/// <param name="Height">How high.</param>
internal sealed record DiagramPlan(IReadOnlyList<DiagramPiece> Pieces, double Size, double Width, double Height);

/// <summary>
/// Lays out diagrams of words. The letters are as large as the room allows, and never small ones unless they are asked for: when there is no room the diagram grows, so nothing is ever left out.
/// Laid out again in the box it has got, a diagram comes out the same.
/// </summary>
internal static class DiagramLayout
{
    private static readonly double[] Sizes = [28, 24, 20, 18, 16, 14];

    /// <summary>Room between the edge of a shape and its words, in points.</summary>
    internal const double Inset = 5;

    /// <summary>What belongs to an item is a little smaller than the item.</summary>
    internal static double Smaller(double size) => Math.Max(10, Math.Round(size * 0.85));

    /// <summary>How far a line further inside begins.</summary>
    internal static double Indent(int level, double size) => level <= 0 ? 0 : size * 0.8 * level;

    // ---- How much room words take ----

    /// <summary>The width of a letter as a share of its size, those of a usual font without serifs; rather too much than too little.</summary>
    private static double Wide(char c) => c switch
    {
        'i' or 'j' or 'l' or 'í' or '|' or '\'' or '!' or '.' or ',' or ':' or ';' or 'I' => 0.3,
        ' ' or 't' or 'f' or 'r' or '(' or ')' or '[' or ']' or '-' or '/' => 0.36,
        'm' or 'M' or 'W' or '%' or '@' or '—' => 0.95,
        'w' or 'G' or 'O' or 'Q' or 'Ó' or 'Ö' or 'Ő' => 0.8,
        >= 'A' and <= 'Z' or 'Á' or 'É' or 'Ú' or 'Ü' or 'Ű' => 0.72,
        // Letters of the far east are as wide as they are high.
        >= (char)0x1100 => 1.05,
        _ => 0.58,
    };

    private static double Wide(string text, double size) => text.Sum(Wide) * size;

    /// <summary>How high a text is when its lines end at a width; <paramref name="cut"/>: a word had to be cut in two.</summary>
    private static double High(string text, double size, double width, ref bool cut)
    {
        var lines = 0;
        foreach (var part in text.Split(DiagramText.Break))
        {
            double at = 0;
            lines++;
            foreach (var (word, blank) in part.Split(' ').SelectMany(Parted))
            {
                Formulas.WorkGuard.Tick();
                var wide = Wide(word, size);
                if (at > 0 && at + (blank ? 0.36 * size : 0) + wide > width)
                {
                    lines++;
                    at = 0;
                }
                if (wide > width)
                {
                    // Nobody writes a word as long as this but an address, which may be cut.
                    cut |= word.Length <= LongestWord;
                    lines += (int)Math.Min(1000, wide / Math.Max(1, width));
                    wide %= Math.Max(1, width);
                }
                at += (at > 0 && blank ? 0.36 * size : 0) + wide;
            }
        }
        return lines * size * 1.32;
    }

    private const int LongestWord = 30;

    /// <summary>A line may end after a hyphen within a word as well.</summary>
    private static IEnumerable<(string Word, bool Blank)> Parted(string word)
    {
        var from = 0;
        for (var i = 1; i < word.Length - 1; i++)
        {
            if (word[i] == '-' && char.IsLetterOrDigit(word[i - 1]) && char.IsLetter(word[i + 1]))
            {
                yield return (word[from..(i + 1)], from == 0);
                from = i + 1;
            }
        }
        yield return (word[from..], from == 0);
    }

    private static double High(IReadOnlyList<DiagramItem> words, double size, double width, ref bool cut)
    {
        double sum = 0;
        for (var i = 0; i < words.Count; i++)
        {
            var own = i == 0 ? size : Smaller(size);
            sum += High(words[i].Text, own, width - (2 * Inset) - (i == 0 ? 0 : Indent(words[i].Level - words[0].Level, own)), ref cut);
        }
        return sum + (2 * Inset);
    }

    // ---- The kinds ----

    /// <summary>An item with what is under it.</summary>
    private sealed record Node(string Path, IReadOnlyList<DiagramItem> Words, List<Node> Children)
    {
        public int Depth { get; init; }
    }

    /// <summary>The items of the first level, each with everything below it as further words.</summary>
    private static List<Node> Blocks(IReadOnlyList<DiagramItem> items)
    {
        var all = new List<Node>();
        for (var i = 0; i < items.Count;)
        {
            var end = i + 1;
            while (end < items.Count && items[end].Level > 0)
            {
                end++;
            }
            all.Add(new Node((all.Count + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), [.. items.Skip(i).Take(end - i)], []));
            i = end;
        }
        return all;
    }

    private static List<Node> Trees(IReadOnlyList<DiagramItem> items)
    {
        var roots = new List<Node>();
        var above = new List<Node>();
        foreach (var item in items)
        {
            // Two levels at once are one: there would be nobody between them.
            var level = Math.Min(item.Level, above.Count);
            above.RemoveRange(level, above.Count - level);
            var brothers = level == 0 ? roots : above[^1].Children;
            var node = new Node((level == 0 ? "" : above[^1].Path + ".") + (brothers.Count + 1), [item with { Level = 0 }], []) { Depth = level };
            brothers.Add(node);
            above.Add(node);
        }
        return roots;
    }

    /// <summary>The items that get a shape of their own, with their first words.</summary>
    public static List<(string Path, string Text)> Paths(DiagramKind kind, IReadOnlyList<DiagramItem> items) => [.. (kind == DiagramKind.Tree ? Trees(items).SelectMany(All) : Blocks(items)).Select(n => (n.Path, n.Words[0].Text))];

    /// <summary>Lays out a list as a diagram.</summary>
    /// <param name="kind">Which kind.</param>
    /// <param name="items">What stands there; at least one.</param>
    /// <param name="width">The room there is, in points.</param>
    /// <param name="height">The same downwards.</param>
    /// <param name="size">The size of the letters; 0 for as large as fits.</param>
    public static DiagramPlan Of(DiagramKind kind, IReadOnlyList<DiagramItem> items, double width, double height, double size)
    {
        (width, height) = (Math.Clamp(width, 60, 20_000), Math.Clamp(height, 30, 20_000));
        for (var round = 0; ; round++)
        {
            var last = round >= 40;
            // A few steps stand in one row, with letters a little smaller, rather than in two; but not with small ones.
            var isRow = kind == DiagramKind.Process && !last && Blocks(items).Count <= 5;
            foreach (var (s, row) in (isRow ? Sizes.Where(s => s >= 16).Select(s => (s, true)) : []).Concat(Sizes.Select(s => (s, false))).Select(x => size > 0 ? (size, x.Item2) : x).Distinct())
            {
                if (Try(kind, items, width, height, s, last, row) is { } pieces)
                {
                    return new DiagramPlan(pieces, s, width, height);
                }
            }
            // There is no room for the smallest letters: the diagram grows, downwards as long as it is flat, and then the way its kind is made to.
            var (across, down) = height < width * 0.5 ? (1, 1.12) : kind switch { DiagramKind.Tree => (1.12, 1.03), DiagramKind.Cycle or DiagramKind.Process => (1.08, 1.08), _ => (round > 8 ? 1.06 : 1, 1.12) };
            (width, height) = (Math.Min(100_000, width * across), Math.Min(100_000, height * down));
        }
    }

    private static List<DiagramPiece>? Try(DiagramKind kind, IReadOnlyList<DiagramItem> items, double width, double height, double size, bool force, bool row) => kind switch
    {
        DiagramKind.Process => Process(Blocks(items), width, height, size, force, row),
        DiagramKind.Cycle => Cycle(Blocks(items), width, height, size, force),
        DiagramKind.Pyramid => Pyramid(Blocks(items), width, height, size, force),
        DiagramKind.Tree => Tree(Trees(items), width, height, size, force),
        _ => List(Blocks(items), width, height, size, force),
    };

    /// <summary>Boxes below each other; one with more words gets more of the room.</summary>
    private static List<DiagramPiece>? List(List<Node> all, double width, double height, double size, bool force)
    {
        const double gap = 6;
        var cut = false;
        var needs = all.Select(n => High(n.Words, size, width, ref cut)).ToList();
        var spare = height - needs.Sum() - (gap * (all.Count - 1));
        if ((spare < 0 || cut) && !force)
        {
            return null;
        }
        var found = new List<DiagramPiece>();
        double y = 0;
        for (var i = 0; i < all.Count; i++)
        {
            var high = needs[i] + (Math.Max(0, spare) / all.Count);
            found.Add(new DiagramPiece("Item", all[i].Path, "roundRect", new ShapeBox(0, y, width, high)) { Words = all[i].Words, AtLeft = true, Color = i, Handles = Round(width, high) });
            y += high + gap;
        }
        return found;
    }

    /// <summary>Round corners of the same size, whatever the box is like.</summary>
    private static List<(string, double)> Round(double width, double height) => [("adj", Math.Round(Math.Min(0.5, 6 / Math.Max(1, Math.Min(width, height))) * 100_000))];

    /// <summary>One after the other with arrows between them, like the lines of a plough: when the row is full, the next one goes back below it.</summary>
    private static List<DiagramPiece>? Process(List<Node> all, double width, double height, double size, bool force, bool row)
    {
        var arrow = Math.Clamp(size * 1.5, 18, 36);
        List<DiagramPiece>? best = null;
        var least = double.MaxValue;
        for (var across = 1; across <= Math.Min(all.Count, 12); across++)
        {
            if (row && across < all.Count)
            {
                continue;
            }
            var rows = (all.Count + across - 1) / across;
            double wide = (width - ((arrow + 6) * (across - 1))) / across, high = (height - ((arrow + 6) * (rows - 1))) / rows;
            var cut = false;
            var need = all.Max(n => High(n.Words, size, Math.Max(30, wide), ref cut));
            if (wide < 30 || high < 10 || need > high || cut)
            {
                if (!force || across > 1)
                {
                    continue;
                }
            }
            // Not higher than looks well; twice as wide as high looks best.
            high = Math.Min(high, Math.Max(need, wide * 0.7));
            var odd = Math.Abs(Math.Log(Math.Max(1, wide) / Math.Max(1, high) / 2)) + (rows > 1 && across == 1 ? 0.3 : 0);
            if (odd >= least)
            {
                continue;
            }
            (least, best) = (odd, []);
            for (var i = 0; i < all.Count; i++)
            {
                int line = i / across, at = i % across, col = line % 2 == 0 ? at : across - 1 - at;
                var box = new ShapeBox(col * (wide + arrow + 6), line * (high + arrow + 6), wide, high);
                best.Add(new DiagramPiece("Item", all[i].Path, "roundRect", box) { Words = all[i].Words, AtLeft = all[i].Words.Count > 1, Color = i, Handles = Round(wide, high) });
                if (i == all.Count - 1)
                {
                    break;
                }
                var (kind, x, y) = at == across - 1 ? ("downArrow", box.X + ((wide - arrow) / 2), box.Y + high + 3) : line % 2 == 0 ? ("rightArrow", box.X + wide + 3, box.Y + ((high - arrow) / 2)) : ("leftArrow", box.X - arrow - 3, box.Y + ((high - arrow) / 2));
                best.Add(new DiagramPiece("Step", all[i].Path, kind, new ShapeBox(x, y, arrow, arrow)) { Color = i });
            }
        }
        return best;
    }

    /// <summary>Around in a circle, clockwise, the first one above.</summary>
    private static List<DiagramPiece>? Cycle(List<Node> all, double width, double height, double size, bool force)
    {
        if (all.Count <= 2)
        {
            // Two stand beside each other, with an arrow that goes both ways.
            return Process(all, width, height, size, force, !force)?.ConvertAll(p => p.Role == "Step" ? p with { Kind = p.Kind == "downArrow" ? "upDownArrow" : "leftRightArrow" } : p);
        }
        var arrow = Math.Clamp(size * 1.4, 16, 32);
        // Where they stand on the oval, spread until they fill the room.
        var spots = Enumerable.Range(0, all.Count).Select(i => 2 * Math.PI * i / all.Count).Select(a => new Spot(Math.Sin(a), -Math.Cos(a))).ToList();
        double left = spots.Min(s => s.X), right = spots.Max(s => s.X), top = spots.Min(s => s.Y), bottom = spots.Max(s => s.Y);
        const double narrowest = 0.015;
        for (var part = 0.46; part > narrowest; part = part > 0.16 ? part - 0.04 : part * 0.85)
        {
            var wide = width * part;
            var isLast = force && part * 0.85 <= narrowest;
            // The first two are the closest to each other: when these have no room, the others need not be looked at.
            if (!isLast && (spots[1].X - spots[0].X) / (right - left) * (width - wide) < wide + 6 && (spots[1].Y - spots[0].Y) / (bottom - top) * height < size * 2.2)
            {
                continue;
            }
            var cut = false;
            var high = Math.Max(size * 2.2, all.Max(n => High(n.Words, size, wide, ref cut)));
            if (!force && (cut && size > 11 || high > height * 0.45))
            {
                continue;
            }
            var boxes = spots.Select(s => new ShapeBox((s.X - left) / (right - left) * (width - wide), (s.Y - top) / (bottom - top) * (height - high), wide, high)).ToList();
            var arrows = new List<DiagramPiece>();
            var free = true;
            for (var i = 0; i < boxes.Count; i++)
            {
                ShapeBox a = boxes[i], b = boxes[(i + 1) % boxes.Count];
                for (var j = 0; j < i; j++)
                {
                    free &= Math.Abs(boxes[j].X - a.X) >= wide + 6 || Math.Abs(boxes[j].Y - a.Y) >= high + 6;
                }
                // The arrow stands in the middle of what is seen of the way from one to the other.
                Spot m = a.Middle, n = b.Middle;
                double dx = n.X - m.X, dy = n.Y - m.Y, length = Math.Max(1, Math.Sqrt((dx * dx) + (dy * dy)));
                double Out(double x, double y) => Math.Min(Math.Abs(x) < 1e-6 ? double.MaxValue : wide / 2 / Math.Abs(x), Math.Abs(y) < 1e-6 ? double.MaxValue : high / 2 / Math.Abs(y));
                var edge = Out(dx / length, dy / length);
                free &= length - (2 * edge) >= arrow * 1.4;
                var at = ShapeBox.Around(new Spot((m.X + n.X) / 2, (m.Y + n.Y) / 2), arrow, arrow);
                arrows.Add(new DiagramPiece("Step", all[i].Path, "rightArrow", at) { Turn = ((Math.Atan2(dy, dx) * 180 / Math.PI) + 360) % 360, Color = i });
            }
            if (free || isLast)
            {
                return [.. boxes.Select((b, i) => new DiagramPiece("Item", all[i].Path, "roundRect", b) { Words = all[i].Words, AtLeft = all[i].Words.Count > 1, Color = i, Handles = Round(wide, high) }), .. arrows];
            }
        }
        return null;
    }

    /// <summary>Layers of a pyramid, the first one its top, and the words beside them: in the top itself there would be no room.</summary>
    private static List<DiagramPiece>? Pyramid(List<Node> all, double width, double height, double size, bool force)
    {
        const double gap = 4;
        double foot = Math.Min(width * 0.5, height * 1.1), left = foot / 2, wide = width - left, high = (height - (gap * (all.Count - 1))) / all.Count;
        var cut = false;
        if (!force && (all.Max(n => High(n.Words, size, wide, ref cut)) > high || cut))
        {
            return null;
        }
        var found = new List<DiagramPiece>();
        for (var i = 0; i < all.Count; i++)
        {
            double y = i * (high + gap), upper = foot * y / height, lower = foot * (y + high) / height;
            found.Add(new DiagramPiece("Step", all[i].Path, i == 0 ? "triangle" : "trapezoid", new ShapeBox((foot - lower) / 2, y, lower, high))
            {
                Color = i, Handles = i == 0 ? [] : [("adj", Math.Round((lower - upper) / 2 / Math.Max(1, Math.Min(lower, high)) * 100_000))],
            });
        }
        for (var i = 0; i < all.Count; i++)
        {
            var y = i * (high + gap);
            // The box stands before the layer and leaves some of it to be seen above and below.
            var own = Math.Max(High(all[i].Words, size, wide, ref cut), high * 0.72);
            own = Math.Min(own, high);
            found.Add(new DiagramPiece("Item", all[i].Path, "roundRect", new ShapeBox(left, y + ((high - own) / 2), wide, own)) { Words = all[i].Words, AtLeft = true, Color = i, Handles = Round(wide, own) });
        }
        return found;
    }

    // ---- Who is under whom ----

    private const double Between = 10;

    private static List<DiagramPiece>? Tree(List<Node> roots, double width, double height, double size, bool force)
    {
        foreach (var hangs in new[] { false, true })
        {
            int Columns(Node n) => n.Children.Count == 0 || hangs && n.Children.TrueForAll(c => c.Children.Count == 0) ? 1 : n.Children.Sum(Columns);
            int Rows(Node n) => n.Children.Count == 0 ? 1 : hangs && n.Children.TrueForAll(c => c.Children.Count == 0) ? 1 + n.Children.Count : 1 + n.Children.Max(Rows);
            int across = roots.Sum(Columns), down = roots.Max(Rows);
            double column = (width - (Between * (across - 1))) / across, high = (height - (Math.Max(Between, size * 1.4) * (down - 1))) / down, step = down > 1 ? (height - high) / (down - 1) : 0;
            // Those that hang below stand to the right of the middle of the one above: the line comes down from it, and to each of them from the side.
            var wide = hangs ? (column * 0.65) - 10 : column;
            // Not a wall of bricks: a box is at most four times as wide as it is high.
            wide = Math.Min(wide, Math.Max(high * 4, 40));
            var cut = false;
            var need = roots.Max(r => All(r).Max(n => High(n.Words, size, Math.Max(24, wide), ref cut)));
            if (!force && (wide < 24 || need > high || cut))
            {
                continue;
            }
            high = Math.Min(high, Math.Max(need, wide * 0.6));
            step = down > 1 ? Math.Min((height - high) / (down - 1), high * 2.2) : 0;
            var places = new Dictionary<string, ShapeBox>();
            var hanging = new HashSet<string>();
            double next = 0;
            double Put(Node n, int row)
            {
                Formulas.WorkGuard.Tick(4);
                double x;
                if (n.Children.Count == 0 || hangs && n.Children.TrueForAll(c => c.Children.Count == 0))
                {
                    x = next;
                    next += column + Between;
                    for (var i = 0; i < n.Children.Count; i++)
                    {
                        places[n.Children[i].Path] = new ShapeBox(x + column - wide, (row + 1 + i) * step, wide, high);
                        hanging.Add(n.Children[i].Path);
                    }
                    x += n.Children.Count > 0 ? 0 : (column - wide) / 2;
                }
                else
                {
                    var middles = n.Children.Select(c => Put(c, row + 1)).ToList();
                    // Over the one in the middle, when there is one: its line goes straight down.
                    var middle = (middles[0] + middles[^1]) / 2;
                    x = (middles.Count % 2 == 1 && Math.Abs(middles[middles.Count / 2] - middle) < wide / 2 ? middles[middles.Count / 2] : middle) - (wide / 2);
                }
                places[n.Path] = new ShapeBox(x, row * step, wide, high);
                return x + (wide / 2);
            }
            foreach (var r in roots)
            {
                Put(r, 0);
            }
            Fill(places, width, Math.Min(height, (step * (down - 1)) + high));
            var found = new List<DiagramPiece>();
            foreach (var n in roots.SelectMany(All))
            {
                foreach (var c in n.Children)
                {
                    found.Add(new DiagramPiece("Line", c.Path, "bentConnector3", default) { Ends = (n.Path, 2, c.Path, hanging.Contains(c.Path) ? 1 : 0) });
                }
            }
            found.AddRange(roots.SelectMany(All).Select(n => new DiagramPiece("Item", n.Path, "roundRect", places[n.Path]) { Words = n.Words, Color = n.Depth, Handles = Round(places[n.Path].Width, high) }));
            return found;
        }
        return null;
    }

    private static IEnumerable<Node> All(Node n) => n.Children.SelectMany(All).Prepend(n);

    /// <summary>Spreads boxes until they reach every side of the room; none gets another size.</summary>
    private static void Fill(Dictionary<string, ShapeBox> places, double width, double height)
    {
        double left = places.Values.Min(b => b.X), right = places.Values.Max(b => b.X + b.Width), top = places.Values.Min(b => b.Y), bottom = places.Values.Max(b => b.Y + b.Height);
        static double Move(double at, double own, double from, double to, double room) => to - from - own < 0.01 ? (room - own) / 2 : (at - from) * (room - own) / (to - from - own);
        foreach (var (path, b) in places.ToList())
        {
            places[path] = b with { X = Move(b.X, b.Width, left, right, width), Y = Move(b.Y, b.Height, top, bottom, height) };
        }
    }
}
