// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;

namespace Matrix.Sheets.Shapes;

/// <summary>A place in the box of a shape, counted from its upper left corner.</summary>
public readonly record struct Spot(double X, double Y);

/// <summary>What a stroke of the pen does.</summary>
public enum PenMove { To, Line, Curve, Close }

/// <summary>One stroke; a curve has the two points that pull at it before its end.</summary>
public readonly record struct PenStroke(PenMove Move, Spot End, Spot First = default, Spot Second = default);

/// <summary>How a part of a shape is filled: as the shape is, not at all, or a little darker or lighter, for the sides of a cube.</summary>
public enum WayShade { Usual, None, Darken, Darker, Lighter, Lighten }

/// <summary>One way of the pen around a part of a shape.</summary>
public sealed record ShapeWay(IReadOnlyList<PenStroke> Strokes, WayShade Shade, bool HasLine);

/// <summary>What a shape looks like in a box of a certain size, and where its words stand.</summary>
public sealed record ShapeForm(IReadOnlyList<ShapeWay> Ways, double TextLeft, double TextTop, double TextRight, double TextBottom);

/// <summary>
/// Works out the outlines of shapes: the ready-made ones by the table <see cref="ShapePresets"/>, those drawn by hand by the formulas in the file.
/// Whatever a file says, there is an answer: numbers that make no sense count as nothing.
/// </summary>
public static class ShapeGeometry
{
    private const double Turn = 21_600_000;

    /// <summary>More than this no shape needs; a file may say anything.</summary>
    private const int MostStrokes = 50_000;

    private const int MostGuides = 5_000;

    // ---- The numbers a shape is worked out with ----

    private sealed class Numbers(double w, double h)
    {
        private readonly Dictionary<string, double> _own = new(StringComparer.Ordinal);

        public double W => w;

        public double H => h;

        public void Set(string name, double value) => _own[name] = Sound(value);

        public double? Find(string name)
        {
            if (_own.TryGetValue(name, out var v))
            {
                return v;
            }
            var ss = Math.Min(w, h);
            switch (name)
            {
                case "l" or "t": return 0;
                case "r" or "w": return w;
                case "b" or "h": return h;
                case "hc": return w / 2;
                case "vc": return h / 2;
                case "ss": return ss;
                case "ls": return Math.Max(w, h);
                case "cd": return Turn;
                case "cd2": return Turn / 2;
                case "cd4": return Turn / 4;
                case "cd8": return Turn / 8;
                case "tcd4" or "3cd4": return Turn * 3 / 4;
                case "3cd8": return Turn * 3 / 8;
                case "5cd8": return Turn * 5 / 8;
                case "7cd8": return Turn * 7 / 8;
            }
            var side = name.StartsWith("wd", StringComparison.Ordinal) ? w : name.StartsWith("hd", StringComparison.Ordinal) ? h : name.StartsWith("ssd", StringComparison.Ordinal) ? ss : double.NaN;
            return !double.IsNaN(side) && int.TryParse(name.AsSpan(name[0] == 's' ? 3 : 2), NumberStyles.None, CultureInfo.InvariantCulture, out var part) && part > 0 ? side / part : null;
        }

        public double Get(string name) => Find(name) ?? 0;
    }

    private static double Sound(double v) => double.IsFinite(v) ? Math.Clamp(v, -1e12, 1e12) : 0;

    private static double Rad(double angle) => angle * Math.PI / (Turn / 2);

    /// <summary>The functions of the formulas, under their names in our table; files have other names for the same (<see cref="Guide"/>).</summary>
    private static double Do(string name, ReadOnlySpan<double> a) => name switch
    {
        "pin" => a[1] < a[0] ? a[0] : a[1] > a[2] ? a[2] : a[1],
        "sin" => a[0] * Math.Sin(Rad(a[1])),
        "cos" => a[0] * Math.Cos(Rad(a[1])),
        "tan" => a[0] * Math.Tan(Rad(a[1])),
        "at2" => Math.Atan2(a[1], a[0]) * (Turn / 2) / Math.PI,
        "cat2" => a[0] * Math.Cos(Math.Atan2(a[2], a[1])),
        "sat2" => a[0] * Math.Sin(Math.Atan2(a[2], a[1])),
        "mod" => Math.Sqrt((a[0] * a[0]) + (a[1] * a[1]) + (a[2] * a[2])),
        "if" => a[0] > 0 ? a[1] : a[2],
        "min" => Math.Min(a[0], a[1]),
        "max" => Math.Max(a[0], a[1]),
        "abs" => Math.Abs(a[0]),
        "sqrt" => Math.Sqrt(Math.Max(0, a[0])),
        _ => throw new FormatException(name),
    };

    private static int Count(string name) => name switch { "abs" or "sqrt" => 1, "sin" or "cos" or "tan" or "at2" or "min" or "max" => 2, _ => 3 };

    // ---- The table of the ready-made ones ----

    private delegate double Worth(Numbers n);

    private sealed record Step(char Kind, Worth[] Values);

    private sealed record Way(IReadOnlyList<Step> Steps, WayShade Shade, bool HasLine, double Width, double Height);

    private sealed class Preset
    {
        public required string Name { get; init; }

        public List<(string Name, double Value)> Handles { get; } = [];

        public List<(string Name, Worth Value)> Guides { get; } = [];

        public List<Way> Ways { get; } = [];

        public Worth[]? Text { get; set; }

        public (string Other, string How)? Like { get; set; }

        /// <summary>"star" or "regular" and what follows it.</summary>
        public (string Kind, Worth[] Values)? Points { get; set; }
    }

    private static readonly Lazy<Dictionary<string, Preset>> Presets = new(Load);

    /// <summary>The names of all ready-made shapes that can be drawn.</summary>
    public static IReadOnlyCollection<string> Names => Presets.Value.Keys;

    public static bool Knows(string name) => Presets.Value.ContainsKey(name);

    /// <summary>The handles of a ready-made shape as they are when a file says nothing.</summary>
    public static IReadOnlyList<(string Name, double Value)> HandlesOf(string name) => Presets.Value.TryGetValue(name, out var p) ? p.Handles : [];

    private static Dictionary<string, Preset> Load()
    {
        var all = new Dictionary<string, Preset>(StringComparer.Ordinal);
        Preset? now = null;
        foreach (var read in ShapePresets.Text.ReplaceLineEndings("\n").Split('\n'))
        {
            var line = read;
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }
            if (line[0] != ' ')
            {
                var words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                now = new Preset { Name = words[0] };
                foreach (var word in words.Skip(1))
                {
                    var at = word.IndexOf('=');
                    now.Handles.Add((word[..at], double.Parse(word.AsSpan(at + 1), CultureInfo.InvariantCulture)));
                }
                all.Add(now.Name, now);
                continue;
            }
            line = line.Trim();
            string After(int begin) => line[begin..].Trim();
            if (line.StartsWith("path", StringComparison.Ordinal))
            {
                var colon = line.IndexOf(':');
                now!.Ways.Add(ReadWay(line[4..colon].Split(' ', StringSplitOptions.RemoveEmptyEntries), After(colon + 1)));
            }
            else if (line.StartsWith("text:", StringComparison.Ordinal))
            {
                now!.Text = [.. After(5).Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Read)];
            }
            else if (line.StartsWith("like ", StringComparison.Ordinal))
            {
                var words = line.Split(' ');
                now!.Like = (words[1], words.Length > 2 ? words[2] : "");
            }
            else if (line.StartsWith("star:", StringComparison.Ordinal) || line.StartsWith("regular:", StringComparison.Ordinal))
            {
                var colon = line.IndexOf(':');
                now!.Points = (line[..colon], [.. After(colon + 1).Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Read)]);
            }
            else
            {
                var at = line.IndexOf('=');
                now!.Guides.Add((line[..at].Trim(), Read(After(at + 1))));
            }
        }
        return all;
    }

    private static Way ReadWay(string[] flags, string text)
    {
        var shade = WayShade.Usual;
        var hasLine = true;
        double width = 0, height = 0;
        foreach (var f in flags)
        {
            switch (f)
            {
                case "none": shade = WayShade.None; break;
                case "darken": shade = WayShade.Darken; break;
                case "darker": shade = WayShade.Darker; break;
                case "lighten": shade = WayShade.Lighten; break;
                case "lighter": shade = WayShade.Lighter; break;
                case "edgeless": hasLine = false; break;
                default:
                    var size = f.Split('x');
                    (width, height) = (double.Parse(size[0], CultureInfo.InvariantCulture), double.Parse(size[1], CultureInfo.InvariantCulture));
                    break;
            }
        }
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var steps = new List<Step>();
        for (var i = 0; i < words.Length;)
        {
            var kind = words[i++][0];
            var n = kind switch { 'M' or 'L' => 2, 'A' or 'Q' => 4, 'C' => 6, _ => 0 };
            steps.Add(new Step(kind, [.. words.Skip(i).Take(n).Select(Read)]));
            i += n;
        }
        return new Way(steps, shade, hasLine, width, height);
    }

    // ---- Expressions of the table ----

    private static Worth Read(string text)
    {
        var at = 0;
        var value = Sum(text, ref at);
        return at == text.Length ? value : throw new FormatException(text);
    }

    private static void Skip(string s, ref int at)
    {
        while (at < s.Length && s[at] == ' ')
        {
            at++;
        }
    }

    private static Worth Sum(string s, ref int at)
    {
        var left = Product(s, ref at);
        for (Skip(s, ref at); at < s.Length && s[at] is '+' or '-'; Skip(s, ref at))
        {
            var (a, plus) = (left, s[at++] == '+');
            var b = Product(s, ref at);
            left = plus ? n => a(n) + b(n) : n => a(n) - b(n);
            if (at >= s.Length)
            {
                break;
            }
        }
        return left;
    }

    private static Worth Product(string s, ref int at)
    {
        var left = One(s, ref at);
        for (Skip(s, ref at); at < s.Length && s[at] is '*' or '/'; Skip(s, ref at))
        {
            var (a, times) = (left, s[at++] == '*');
            var b = One(s, ref at);
            left = times ? n => a(n) * b(n) : n => a(n) / b(n);
            if (at >= s.Length)
            {
                break;
            }
        }
        return left;
    }

    private static Worth One(string s, ref int at)
    {
        Skip(s, ref at);
        if (s[at] == '-')
        {
            at++;
            var x = One(s, ref at);
            return n => -x(n);
        }
        if (s[at] == '(')
        {
            at++;
            var inside = Sum(s, ref at);
            at++;
            return inside;
        }
        var from = at;
        while (at < s.Length && (char.IsAsciiLetterOrDigit(s[at]) || s[at] == '.'))
        {
            at++;
        }
        var word = s[from..at];
        if (char.IsAsciiDigit(word[0]))
        {
            var number = double.Parse(word, CultureInfo.InvariantCulture);
            return _ => number;
        }
        if (at >= s.Length || s[at] != '(')
        {
            return n => n.Get(word);
        }
        var values = new List<Worth>();
        do
        {
            at++;
            values.Add(Sum(s, ref at));
        }
        while (s[at] == ',');
        at++;
        if (values.Count != Count(word))
        {
            throw new FormatException(s);
        }
        var all = values.ToArray();
        return n =>
        {
            Span<double> a = stackalloc double[3];
            for (var i = 0; i < all.Length; i++)
            {
                a[i] = all[i](n);
            }
            return Do(word, a);
        };
    }

    // ---- Drawing ----

    /// <summary>A ready-made shape in a box; null when there is none of that name.</summary>
    /// <param name="name">Its name in files, such as "rightArrow".</param>
    /// <param name="handles">What the file says about its handles.</param>
    /// <param name="w">The width of the box.</param>
    /// <param name="h">The height of the box.</param>
    public static ShapeForm? Of(string name, IReadOnlyList<(string Name, double Value)> handles, double w, double h)
    {
        if (!Presets.Value.TryGetValue(name, out var p))
        {
            return null;
        }
        (w, h) = (Math.Max(1e-6, Sound(w)), Math.Max(1e-6, Sound(h)));
        if (p.Like is { } like)
        {
            var turned = like.How == "turn";
            var mine = p.Handles.Select(x => (x.Name, handles.Where(g => g.Name == x.Name).Select(g => (double?)g.Value).FirstOrDefault() ?? x.Value)).ToList();
            var other = Of(like.Other, mine, turned ? h : w, turned ? w : h)!;
            Spot To(Spot s) => like.How switch { "x" => s with { X = w - s.X }, "y" => s with { Y = h - s.Y }, "turn" => new Spot(s.Y, s.X), _ => s };
            Spot a = To(new Spot(other.TextLeft, other.TextTop)), z = To(new Spot(other.TextRight, other.TextBottom));
            return new ShapeForm([.. other.Ways.Select(way => way with { Strokes = [.. way.Strokes.Select(s => new PenStroke(s.Move, To(s.End), To(s.First), To(s.Second)))] })],
                Math.Min(a.X, z.X), Math.Min(a.Y, z.Y), Math.Max(a.X, z.X), Math.Max(a.Y, z.Y));
        }
        var n = new Numbers(w, h);
        foreach (var (handle, value) in p.Handles)
        {
            n.Set(handle, value);
        }
        foreach (var (handle, value) in handles)
        {
            // Some files call the only handle "adj1" or "adj", whichever the shape has.
            n.Set(p.Handles.Count == 1 && handle is "adj" or "adj1" ? p.Handles[0].Name : handle, value);
        }
        foreach (var (guide, value) in p.Guides)
        {
            n.Set(guide, value(n));
        }
        if (p.Points is { } points)
        {
            return Around(points.Kind, [.. points.Values.Select(v => v(n))], n, p.Text);
        }
        return new ShapeForm([.. p.Ways.Select(way => new ShapeWay(Walk(way.Steps.Select(s => (s.Kind, s.Values.Select(v => v(n)).ToArray())), way.Width > 0 ? w / way.Width : 1, way.Height > 0 ? h / way.Height : 1), way.Shade, way.HasLine))],
            p.Text?[0](n) ?? 0, p.Text?[1](n) ?? 0, p.Text?[2](n) ?? w, p.Text?[3](n) ?? h);
    }

    /// <summary>Points around the middle, those of a star far away and near in turn.</summary>
    private static ShapeForm Around(string kind, double[] v, Numbers n, Worth[]? text)
    {
        var isStar = kind == "star";
        var count = (int)v[0];
        var inner = isStar ? Math.Clamp(v[1], 0, 50_000) / 50_000 : 1;
        double across = n.W / 2 * v[^2] / 100_000, down = n.H / 2 * v[^1] / 100_000, x = n.W / 2, y = n.H / 2 * v[^1] / 100_000;
        var strokes = new List<PenStroke>();
        var all = isStar ? count * 2 : count;
        Spot At(double angle, double part) => new(x + (across * part * Math.Sin(angle)), y - (down * part * Math.Cos(angle)));
        for (var i = 0; i < all; i++)
        {
            strokes.Add(new PenStroke(i == 0 ? PenMove.To : PenMove.Line, At(2 * Math.PI * i / all, isStar && i % 2 == 1 ? inner : 1)));
        }
        strokes.Add(new PenStroke(PenMove.Close, strokes[0].End));
        double ix = across * inner * Math.Sqrt(0.5), iy = down * inner * Math.Sqrt(0.5);
        var ways = new[] { new ShapeWay(strokes, WayShade.Usual, true) };
        return text is not null ? new ShapeForm(ways, text[0](n), text[1](n), text[2](n), text[3](n)) : new ShapeForm(ways, x - ix, y - iy, x + ix, y + iy);
    }

    /// <summary>Follows the steps of a way. Arcs and simple curves become curves with two points, the only kind that can be stretched, turned and put into any file.</summary>
    private static List<PenStroke> Walk(IEnumerable<(char Kind, double[] V)> steps, double sx, double sy)
    {
        var strokes = new List<PenStroke>();
        Spot at = default, begin = default;
        Spot To(double x, double y) => new(Sound(x) * sx, Sound(y) * sy);
        void Curve(Spot a, Spot b, Spot end)
        {
            strokes.Add(new PenStroke(PenMove.Curve, To(end.X, end.Y), To(a.X, a.Y), To(b.X, b.Y)));
            at = end;
        }
        foreach (var (kind, v) in steps)
        {
            if (strokes.Count > MostStrokes)
            {
                break;
            }
            for (var i = 0; i < v.Length; i++)
            {
                v[i] = Sound(v[i]);
            }
            switch (kind)
            {
                case 'M':
                    at = begin = new Spot(v[0], v[1]);
                    strokes.Add(new PenStroke(PenMove.To, To(v[0], v[1])));
                    break;
                case 'L':
                    at = new Spot(v[0], v[1]);
                    strokes.Add(new PenStroke(PenMove.Line, To(v[0], v[1])));
                    break;
                case 'Q':
                    Spot q = new(v[0], v[1]), e = new(v[2], v[3]);
                    Curve(new Spot(at.X + ((q.X - at.X) * 2 / 3), at.Y + ((q.Y - at.Y) * 2 / 3)), new Spot(e.X + ((q.X - e.X) * 2 / 3), e.Y + ((q.Y - e.Y) * 2 / 3)), e);
                    break;
                case 'C':
                    Curve(new Spot(v[0], v[1]), new Spot(v[2], v[3]), new Spot(v[4], v[5]));
                    break;
                case 'A':
                    Arc(v[0], v[1], v[2], v[3]);
                    break;
                case 'Z':
                    at = begin;
                    strokes.Add(new PenStroke(PenMove.Close, To(begin.X, begin.Y)));
                    break;
            }
        }
        return strokes;

        void Arc(double rx, double ry, double start, double sweep)
        {
            (rx, ry) = (Math.Abs(rx), Math.Abs(ry));
            sweep = Math.Clamp(sweep, -Turn, Turn);
            if (sweep == 0 || rx == 0 && ry == 0)
            {
                return;
            }
            // The angles are those one sees from the middle of the oval; on a stretched one they are not the ones it is drawn with.
            double Own(double seen) => rx == ry ? Rad(seen) : Math.Atan2(rx * Math.Sin(Rad(seen)), ry * Math.Cos(Rad(seen)));
            double from = Own(start), swept = Own(start + sweep) - from, seen = Rad(sweep);
            swept += Math.Round((seen - swept) / (2 * Math.PI)) * 2 * Math.PI;
            double cx = at.X - (rx * Math.Cos(from)), cy = at.Y - (ry * Math.Sin(from));
            var parts = Math.Max(1, (int)Math.Ceiling((Math.Abs(swept) / (Math.PI / 2)) - 1e-9));
            var each = swept / parts;
            var pull = 4.0 / 3 * Math.Tan(each / 4);
            for (var i = 0; i < parts; i++)
            {
                double a = from + (each * i), b = a + each;
                Spot p = new(cx + (rx * Math.Cos(a)), cy + (ry * Math.Sin(a))), z = new(cx + (rx * Math.Cos(b)), cy + (ry * Math.Sin(b)));
                Curve(new Spot(p.X - (pull * rx * Math.Sin(a)), p.Y + (pull * ry * Math.Cos(a))), new Spot(z.X + (pull * rx * Math.Sin(b)), z.Y - (pull * ry * Math.Cos(b))), z);
            }
        }
    }

    // ---- Shapes drawn by hand ----

    /// <summary>A shape described by formulas and ways of its own ("custGeom").</summary>
    public static ShapeForm OfCustom(XElement e, double w, double h)
    {
        (w, h) = (Math.Max(1e-6, Sound(w)), Math.Max(1e-6, Sound(h)));
        var n = new Numbers(w, h);
        foreach (var list in new[] { "avLst", "gdLst" })
        {
            foreach (var g in Child(e, list)?.Elements().Take(MostGuides) ?? [])
            {
                if ((string?)g.Attribute("name") is { Length: > 0 } name)
                {
                    n.Set(name, Guide((string?)g.Attribute("fmla") ?? "", n));
                }
            }
        }
        double Value(XElement? x, string name) => Of((string?)x?.Attribute(name), n);
        var ways = new List<ShapeWay>();
        var left = MostStrokes;
        foreach (var p in Child(e, "pathLst")?.Elements().Where(x => x.Name.LocalName == "path").Take(1000) ?? [])
        {
            var steps = new List<(char, double[])>();
            foreach (var x in p.Elements().Take(left))
            {
                var points = x.Elements().Where(y => y.Name.LocalName == "pt").Take(3).SelectMany(y => new[] { Value(y, "x"), Value(y, "y") }).ToArray();
                var step = x.Name.LocalName switch
                {
                    "moveTo" when points.Length >= 2 => ('M', points),
                    "lnTo" when points.Length >= 2 => ('L', points),
                    "quadBezTo" when points.Length >= 4 => ('Q', points),
                    "cubicBezTo" when points.Length >= 6 => ('C', points),
                    "arcTo" => ('A', [Value(x, "wR"), Value(x, "hR"), Value(x, "stAng"), Value(x, "swAng")]),
                    "close" => ('Z', []),
                    _ => (' ', points),
                };
                steps.Add(step);
                left--;
            }
            static double Own(string? s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v > 0 ? v : 0;
            double width = Own((string?)p.Attribute("w")), height = Own((string?)p.Attribute("h"));
            var shade = (string?)p.Attribute("fill") switch { "none" => WayShade.None, "darken" => WayShade.Darken, "darkenLess" => WayShade.Darker, "lighten" => WayShade.Lighten, "lightenLess" => WayShade.Lighter, _ => WayShade.Usual };
            ways.Add(new ShapeWay(Walk(steps, width > 0 ? w / width : 1, height > 0 ? h / height : 1), shade, (string?)p.Attribute("stroke") is not ("0" or "false")));
        }
        var text = Child(e, "rect");
        return text is null ? new ShapeForm(ways, 0, 0, w, h) : new ShapeForm(ways, Value(text, "l"), Value(text, "t"), Value(text, "r"), Value(text, "b"));
    }

    private static XElement? Child(XElement e, string name) => e.Elements().FirstOrDefault(x => x.Name.LocalName == name);

    private static double Of(string? word, Numbers n) => word is null ? 0 : double.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? Sound(v) : n.Get(word);

    /// <summary>A formula as files write them: "*/ w 1 2" is a half of the width.</summary>
    private static double Guide(string formula, Numbers n)
    {
        var words = formula.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            return 0;
        }
        double A(int i) => i < words.Length ? Of(words[i], n) : 0;
        return Sound(words[0] switch
        {
            "val" => A(1),
            "*/" => A(1) * A(2) / A(3),
            "+-" => A(1) + A(2) - A(3),
            "+/" => (A(1) + A(2)) / A(3),
            "?:" => A(1) > 0 ? A(2) : A(3),
            "abs" or "sqrt" or "sin" or "cos" or "tan" or "at2" or "min" or "max" or "cat2" or "sat2" or "mod" or "pin" => Do(words[0], [A(1), A(2), A(3)]),
            _ => 0,
        });
    }

    /// <summary>What a formula of a file sets a handle to; only plain numbers are.</summary>
    internal static double? Plain(string? formula) => formula?.Split(' ', StringSplitOptions.RemoveEmptyEntries) is ["val", var v] && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? Sound(number) : null;
}
