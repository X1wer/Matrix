// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Sheets.Charts;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Shapes;

/// <summary>A colour with how much of it is seen, from 0 to 1.</summary>
public readonly record struct Ink(Rgb Color, double Alpha = 1);

/// <summary>What fills a shape; null stands for nothing.</summary>
public abstract record ShapeFill;

public sealed record PlainFill(Ink Ink) : ShapeFill;

/// <summary>From one colour to another.</summary>
/// <param name="Stops">The colours, with their places from 0 to 1.</param>
/// <param name="Angle">Which way it goes, in degrees clockwise from "to the right"; null when it goes from <paramref name="Focus"/> to the edges.</param>
/// <param name="Scaled">The way follows the proportions of the box.</param>
/// <param name="Turns">It turns with the shape.</param>
/// <param name="Focus">Where one without an angle begins, as shares of the box.</param>
public sealed record GradientFill(IReadOnlyList<(double At, Ink Ink)> Stops, double? Angle, bool Scaled, bool Turns, Spot Focus = default) : ShapeFill
{
    /// <summary>
    /// The colours a plain passage from one to the next is made of. Between two only, Excel begins and ends slowly and mixes light, not the numbers of the colours,
    /// so many steps stand for them; three and more it mixes plainly (measured).
    /// </summary>
    public IReadOnlyList<(double At, Ink Ink)> Steps
    {
        get
        {
            if (Stops is not [var a, var z])
            {
                return Stops;
            }
            const int parts = 16;
            return
            [
                .. Enumerable.Range(0, parts + 1).Select(i =>
                {
                    double t = i / (double)parts, slow = t * t * (3 - (2 * t));
                    return (a.At + ((z.At - a.At) * t), new Ink(ChartColors.MixLight(a.Ink.Color, z.Ink.Color, slow), a.Ink.Alpha + ((z.Ink.Alpha - a.Ink.Alpha) * t)));
                }),
            ];
        }
    }
}

/// <summary>Lines or dots of one colour on another; drawn as the mixture of the two that is seen from far away.</summary>
public sealed record PatternFill(string Kind, Ink Front, Ink Back) : ShapeFill;

/// <param name="Image">A picture out of the file itself; what lies elsewhere is never fetched.</param>
/// <param name="Alpha">How much of it is seen.</param>
public sealed record PictureFill(byte[] Image, double Alpha) : ShapeFill
{
    /// <summary>What is cut off at each side, as shares of the whole picture; negative where there is room around it.</summary>
    public (double Left, double Top, double Right, double Bottom) Cut { get; init; }
}

/// <param name="Ink">Its colour.</param>
/// <param name="Blur">How soft its edge is, in points.</param>
/// <param name="X">How far it lies to the right, in points.</param>
/// <param name="Y">How far it lies below.</param>
/// <param name="Turns">It turns with the shape.</param>
public sealed record ShapeShadow(Ink Ink, double Blur, double X, double Y, bool Turns);

/// <param name="Kind">"triangle", "arrow" (open), "stealth", "diamond" or "oval".</param>
/// <param name="Width">0, 1 or 2: small to large.</param>
/// <param name="Length">0, 1 or 2.</param>
public sealed record LineHead(string Kind, int Width = 1, int Length = 1);

/// <param name="Ink">Its colour.</param>
/// <param name="Width">In points.</param>
/// <param name="Dash">The name of the pattern in the file; empty for a whole line.</param>
public sealed record ShapeLine(Ink Ink, double Width, string Dash = "")
{
    public LineHead? Begin { get; init; }

    public LineHead? End { get; init; }

    /// <summary>"flat", "rnd" or "sq".</summary>
    public string Cap { get; init; } = "flat";

    /// <summary>"round", "bevel" or "miter".</summary>
    public string Join { get; init; } = "round";

    /// <summary>"sng", or one of the kinds with several lines beside each other: "dbl", "thickThin", "thinThick", "tri".</summary>
    public string Lines { get; init; } = "sng";
}

public enum TextSide { Left, Center, Right, Justify }

/// <summary>Letters that look the same.</summary>
public sealed record ShapeRun(string Text, double Size, bool Bold, bool Italic, Underline Underline, bool Strike, Ink Ink, string Font, Raise Raise)
{
    /// <summary>The colour of a line around the letters; it is only used where the letters themselves could not be seen.</summary>
    public Ink? Edge { get; init; }
}

/// <summary>A paragraph of the words on a shape; distances are in points.</summary>
public sealed record ShapeParagraph(IReadOnlyList<ShapeRun> Runs, TextSide Side)
{
    /// <summary>How the letters after the last one would look: the height of an empty line.</summary>
    public required ShapeRun End { get; init; }

    public double Margin { get; init; }

    public double Indent { get; init; }

    /// <summary>What stands before it: a dot, a number.</summary>
    public string Bullet { get; init; } = "";

    public string? BulletFont { get; init; }

    public Ink? BulletInk { get; init; }

    public double BulletSize { get; init; } = 1;

    /// <summary>Room above it; negative when it is given in lines instead of points.</summary>
    public double Before { get; init; }

    public double After { get; init; }

    /// <summary>The height of its lines, as a share of the usual one; negative when it is given in points.</summary>
    public double Line { get; init; } = 1;
}

/// <summary>The words on a shape, and how they stand there.</summary>
public sealed record ShapeText(IReadOnlyList<ShapeParagraph> Paragraphs)
{
    public double Left { get; init; } = 7.2;

    public double Top { get; init; } = 3.6;

    public double Right { get; init; } = 7.2;

    public double Bottom { get; init; } = 3.6;

    /// <summary>Where they stand from top to bottom.</summary>
    public VAlign Anchor { get; init; } = VAlign.Top;

    /// <summary>All of them together stand in the middle.</summary>
    public bool Centered { get; init; }

    public bool Wraps { get; init; } = true;

    /// <summary>How far they are turned against the shape: 0, 90 or 270 degrees; letters below each other count as 0 with <see cref="Stacked"/>.</summary>
    public int Turn { get; init; }

    public bool Stacked { get; init; }

    /// <summary>Lines (or columns of letters below each other) follow each other from right to left; for words turned by 90 degrees the usual way is meant.</summary>
    public bool Backwards { get; init; }

    /// <summary>They stay as they are when the shape is turned.</summary>
    public bool Upright { get; init; }

    /// <summary>The program that wrote them has made them smaller by this to fit.</summary>
    public double Scale { get; init; } = 1;

    public double LineCut { get; init; }

    public int Columns { get; init; } = 1;

    public double ColumnGap { get; init; }

    /// <summary>What does not fit is cut off at the edge.</summary>
    public bool Clips { get; init; }

    public string Plain => string.Join("\n", Paragraphs.Select(p => string.Concat(p.Runs.Select(r => r.Text))));
}

/// <summary>Reads how shapes look: what stands with them, and behind it the ready-made looks of the theme they point to.</summary>
internal sealed class ShapeLooks
{
    private readonly Palette _palette;
    private readonly ChartColors _colors;
    private readonly XElement? _fills;
    private readonly XElement? _lines;
    private readonly XElement? _effects;
    private readonly string _major;
    private readonly string _minor;

    public ShapeLooks(Palette palette, XElement? theme)
    {
        (_palette, _colors) = (palette, new ChartColors(palette));
        XElement? Named(string name) => theme?.Descendants().FirstOrDefault(e => e.Name.LocalName == name);
        (_fills, _lines, _effects) = (Named("fillStyleLst"), Named("lnStyleLst"), Named("effectStyleLst"));
        string Font(string name) => (string?)Child(Named(name), "latin")?.Attribute("typeface") is { Length: > 0 } f ? f : "Calibri";
        (_major, _minor) = (Font("majorFont"), Font("minorFont"));
    }

    internal static XElement? Child(XElement? e, string name) => e?.Elements().FirstOrDefault(x => x.Name.LocalName == name);

    private static double? Number(XElement? e, string name) => double.TryParse(((string?)e?.Attribute(name))?.TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? ((string)e!.Attribute(name)!).EndsWith('%') ? v * 1000 : v : null;

    internal static bool Yes(string? s) => s is "1" or "true";

    // ---- Fills and lines ----

    private static Ink? Inked(ChartColor c) => c.Value is { } rgb ? new Ink(rgb, c.Alpha) : null;

    /// <summary>The colours of a ready-made look, which speaks of "the colour asked for".</summary>
    private ChartColors With(XElement? reference) => reference is null ? _colors : new ChartColors(_palette) { Placeholder = _colors.ColorIn(reference) };

    private static readonly string[] Fills = ["noFill", "solidFill", "gradFill", "blipFill", "pattFill", "grpFill"];

    /// <summary>What fills a shape.</summary>
    /// <param name="properties">"spPr".</param>
    /// <param name="style">"style": the ready-made look.</param>
    /// <param name="group">The filling of the group it is in.</param>
    /// <param name="image">Gives a picture of the file by its link.</param>
    public ShapeFill? FillOf(XElement? properties, XElement? style, ShapeFill? group, Func<string, byte[]?> image)
    {
        if (properties?.Elements().FirstOrDefault(e => Fills.Contains(e.Name.LocalName)) is { } own)
        {
            return own.Name.LocalName == "grpFill" ? group : Fill(own, _colors, image);
        }
        var reference = Child(style, "fillRef");
        var number = (int)(Number(reference, "idx") ?? 0);
        // From 1001 on it is about backgrounds; a file with no theme has the plain look only.
        return number <= 0 ? null : _fills?.Elements().ElementAtOrDefault((number % 1000) - 1) is { } ready ? Fill(ready, With(reference), image) : Inked(_colors.ColorIn(reference!)) is { } ink ? new PlainFill(ink) : null;
    }

    private static ShapeFill? Fill(XElement e, ChartColors colors, Func<string, byte[]?> image)
    {
        switch (e.Name.LocalName)
        {
            case "solidFill":
                return Inked(colors.ColorIn(e)) is { } plain ? new PlainFill(plain) : null;
            case "gradFill":
                var stops = Child(e, "gsLst")?.Elements().Take(100).Select(s => (At: Math.Clamp((Number(s, "pos") ?? 0) / 100_000, 0, 1), Ink: Inked(colors.ColorIn(s)))).Where(s => s.Ink is not null).Select(s => (s.At, s.Ink!.Value)).OrderBy(s => s.At).ToList() ?? [];
                return stops.Count switch
                {
                    0 => null,
                    1 => new PlainFill(stops[0].Value),
                    _ => new GradientFill(stops, Child(e, "path") is not null ? null : (Number(Child(e, "lin"), "ang") ?? 0) / 60_000, Yes((string?)Child(e, "lin")?.Attribute("scaled")), (string?)e.Attribute("rotWithShape") is not ("0" or "false"), Focus(Child(Child(e, "path"), "fillToRect"))),
                };
            case "pattFill":
                Ink Of(string name, Rgb other) => Child(e, name) is { } c && Inked(colors.ColorIn(c)) is { } ink ? ink : new Ink(other);
                return new PatternFill((string?)e.Attribute("prst") ?? "pct50", Of("fgClr", Rgb.Black), Of("bgClr", Rgb.White));
            case "blipFill":
                var blip = Child(e, "blip");
                // "link" would be a file elsewhere: it is not even asked for.
                return blip?.Attributes().FirstOrDefault(a => a.Name.LocalName == "embed")?.Value is { Length: > 0 } id && image(id) is { Length: > 0 } bytes ? new PictureFill(bytes, Math.Clamp((Number(Child(blip, "alphaModFix"), "amt") ?? 100_000) / 100_000, 0, 1)) { Cut = CutOf(Child(e, "srcRect")) } : null;
            default:
                return null;
        }
    }

    /// <summary>The middle of the box a passage begins with.</summary>
    private static Spot Focus(XElement? e)
    {
        double Part(string name) => Math.Clamp((Number(e, name) ?? 0) / 100_000, 0, 1);
        return new Spot(Math.Clamp((Part("l") + 1 - Part("r")) / 2, 0, 1), Math.Clamp((Part("t") + 1 - Part("b")) / 2, 0, 1));
    }

    /// <summary>The shadow behind a shape. Other effects are kept and not drawn.</summary>
    public ShapeShadow? ShadowOf(XElement? properties, XElement? style)
    {
        var colors = _colors;
        var list = Child(properties, "effectLst");
        if (list is null && Child(properties, "effectDag") is null && Child(style, "effectRef") is { } reference && Number(reference, "idx") is > 0 and var number)
        {
            (list, colors) = (Child(_effects?.Elements().ElementAtOrDefault((int)number - 1), "effectLst"), With(reference));
        }
        if (Child(list, "outerShdw") is not { } e || Inked(colors.ColorIn(e)) is not { } ink)
        {
            return null;
        }
        double far = Math.Clamp((Number(e, "dist") ?? 0) / 12_700, 0, 500), way = (Number(e, "dir") ?? 0) / 60_000 * Math.PI / 180;
        return new ShapeShadow(ink, Math.Clamp((Number(e, "blurRad") ?? 0) / 12_700, 0, 200), far * Math.Cos(way), far * Math.Sin(way), (string?)e.Attribute("rotWithShape") is not ("0" or "false"));
    }

    internal static (double, double, double, double) CutOf(XElement? e)
    {
        double Part(string name) => Math.Clamp((Number(e, name) ?? 0) / 100_000, -10, 0.99);
        var (l, t, r, b) = (Part("l"), Part("t"), Part("r"), Part("b"));
        return l + r < 0.995 && t + b < 0.995 ? (l, t, r, b) : default;
    }

    public ShapeLine? LineOf(XElement? properties, XElement? style)
    {
        var own = Child(properties, "ln");
        var reference = Child(style, "lnRef");
        var number = (int)(Number(reference, "idx") ?? 0);
        var ready = number > 0 ? _lines?.Elements().ElementAtOrDefault(number - 1) : null;
        var paint = own?.Elements().FirstOrDefault(e => Fills.Contains(e.Name.LocalName));
        ChartColor color;
        if (paint is not null)
        {
            color = Whole(paint, _colors);
        }
        else if (number > 0)
        {
            color = ready?.Elements().FirstOrDefault(e => Fills.Contains(e.Name.LocalName)) is { } p ? Whole(p, With(reference)) : _colors.ColorIn(reference!);
        }
        else
        {
            return null;
        }
        if (Inked(color) is not { } ink)
        {
            return null;
        }
        string? Word(string name, string attribute) => (string?)(Child(own, name) ?? Child(ready, name))?.Attribute(attribute);
        static LineHead? Head(XElement? e) => (string?)e?.Attribute("type") is { } kind and not "none" ? new LineHead(kind, Size((string?)e.Attribute("w")), Size((string?)e.Attribute("len"))) : null;
        static int Size(string? s) => s switch { "sm" => 0, "lg" => 2, _ => 1 };
        var joins = (own?.Elements() ?? []).Concat(ready?.Elements() ?? []).Select(e => e.Name.LocalName).FirstOrDefault(n => n is "round" or "bevel" or "miter");
        return new ShapeLine(ink, Math.Clamp((Number(own, "w") ?? Number(ready, "w") ?? 9525) / 12_700, 0, 1584), Word("prstDash", "val") is { } dash and not "solid" ? dash : "")
        {
            Begin = Head(Child(own, "headEnd")), End = Head(Child(own, "tailEnd")), Cap = (string?)own?.Attribute("cap") ?? (string?)ready?.Attribute("cap") ?? "flat", Join = joins ?? "round", Lines = (string?)own?.Attribute("cmpd") ?? (string?)ready?.Attribute("cmpd") ?? "sng",
        };
    }

    /// <summary>One colour for a line, whatever fills it.</summary>
    private static ChartColor Whole(XElement paint, ChartColors colors)
    {
        switch (paint.Name.LocalName)
        {
            case "solidFill": return colors.ColorIn(paint);
            case "gradFill":
                var stops = Child(paint, "gsLst")?.Elements().Select(colors.ColorIn).Where(c => !c.IsAuto).ToList() ?? [];
                return stops.Count > 0 ? stops[stops.Count / 2] : ChartColor.None;
            case "pattFill": return Child(paint, "fgClr") is { } front ? colors.ColorIn(front) : ChartColor.None;
            default: return ChartColor.None;
        }
    }

    // ---- Words ----

    /// <param name="Size">In points.</param>
    private sealed record Letters(double Size, bool Bold, bool Italic, Underline Underline, bool Strike, Ink Ink, string Font, Raise Raise, bool Caps, Ink? Edge = null);

    public ShapeText? TextOf(XElement? body, XElement? style)
    {
        if (body is null)
        {
            return null;
        }
        var fontRef = Child(style, "fontRef");
        var usual = new Letters(18, false, false, Underline.None, false, fontRef is not null && Inked(_colors.ColorIn(fontRef)) is { } ink ? ink : new Ink(_palette.Theme(1)), (string?)fontRef?.Attribute("idx") == "major" ? _major : _minor, Raise.None, false);
        var list = Child(body, "lstStyle");
        var about = Child(body, "bodyPr");
        var paragraphs = new List<ShapeParagraph>();
        var numbers = new int[10];
        foreach (var p in body.Elements().Where(e => e.Name.LocalName == "p").Take(5000))
        {
            var own = Child(p, "pPr");
            var level = (int)Math.Clamp(Number(own, "lvl") ?? 0, 0, 8);
            var ready = Child(list, $"lvl{level + 1}pPr") ?? Child(list, "defPPr");
            var letters = Letter(Child(ready, "defRPr"), usual);
            var runs = new List<ShapeRun>();
            foreach (var r in p.Elements().Take(20_000))
            {
                switch (r.Name.LocalName)
                {
                    case "r" or "fld":
                        var look = Letter(Child(r, "rPr"), letters);
                        runs.Add(Run(Child(r, "t")?.Value ?? "", look));
                        break;
                    case "br":
                        runs.Add(Run("\n", Letter(Child(r, "rPr"), letters)));
                        break;
                }
            }
            string? Say(string name) => (string?)own?.Attribute(name) ?? (string?)ready?.Attribute(name);
            double Length(string name) => Math.Clamp((Number(own, name) ?? Number(ready, name) ?? 0) / 12_700, -4032, 4032);
            XElement? Part(string name) => Child(own, name) ?? Child(ready, name);
            // In lines (a share of the line) or in points.
            double Room(string name, double nothing) => Part(name) is not { } e ? nothing : Number(Child(e, "spcPct"), "val") is { } share ? name == "lnSpc" ? Math.Clamp(share / 100_000, 0.1, 20) : -Math.Clamp(share / 100_000, 0, 20) : Number(Child(e, "spcPts"), "val") is { } points ? name == "lnSpc" ? -Math.Clamp(points / 100, 0.1, 5000) : Math.Clamp(points / 100, 0, 5000) : nothing;
            var bullet = "";
            var marks = own?.Elements().FirstOrDefault(IsBullet) ?? ready?.Elements().FirstOrDefault(IsBullet);
            if (marks?.Name.LocalName == "buAutoNum")
            {
                var n = ++numbers[level] + (int)Math.Clamp((Number(marks, "startAt") ?? 1) - 1, 0, 30_000);
                bullet = Numbered((string?)marks.Attribute("type") ?? "", n);
            }
            else
            {
                numbers[level] = 0;
                bullet = marks?.Name.LocalName == "buChar" ? (string?)marks.Attribute("char") ?? "" : "";
            }
            Array.Clear(numbers, level + 1, numbers.Length - level - 1);
            paragraphs.Add(new ShapeParagraph(runs, Say("algn") switch { "ctr" => TextSide.Center, "r" => TextSide.Right, "just" or "dist" or "justLow" or "thaiDist" => TextSide.Justify, _ => TextSide.Left })
            {
                End = Run("", Letter(Child(p, "endParaRPr"), letters)) with { Text = "" }, Margin = Math.Clamp(Length("marL"), 0, 4000), Indent = Math.Clamp(Length("indent"), -4000, 4000), Bullet = bullet, BulletFont = (string?)Part("buFont")?.Attribute("typeface"),
                BulletInk = Part("buClr") is { } c ? Inked(_colors.ColorIn(c)) : null, BulletSize = Math.Clamp((Number(Part("buSzPct"), "val") ?? 100_000) / 100_000, 0.25, 4), Before = Room("spcBef", 0), After = Room("spcAft", 0), Line = Room("lnSpc", 1),
            });
        }
        double Inset(string name, double nothing) => Number(about, name) is { } v ? Math.Clamp(v / 12_700, -2000, 2000) : nothing;
        var turn = (string?)about?.Attribute("vert");
        var fit = Child(about, "normAutofit");
        return new ShapeText(paragraphs)
        {
            Left = Inset("lIns", 7.2), Top = Inset("tIns", 3.6), Right = Inset("rIns", 7.2), Bottom = Inset("bIns", 3.6),
            Anchor = (string?)about?.Attribute("anchor") switch { "ctr" => VAlign.Center, "b" => VAlign.Bottom, _ => VAlign.Top }, Centered = Yes((string?)about?.Attribute("anchorCtr")), Wraps = (string?)about?.Attribute("wrap") != "none",
            Turn = turn switch { "vert" or "eaVert" or "mongolianVert" => 90, "vert270" => 270, _ => 0 }, Stacked = turn is "wordArtVert" or "wordArtVertRtl", Backwards = turn is "wordArtVertRtl" or "mongolianVert", Upright = Yes((string?)about?.Attribute("upright")),
            Scale = Math.Clamp((Number(fit, "fontScale") ?? 100_000) / 100_000, 0.05, 1), LineCut = Math.Clamp((Number(fit, "lnSpcReduction") ?? 0) / 100_000, 0, 0.9), Columns = (int)Math.Clamp(Number(about, "numCol") ?? 1, 1, 16), ColumnGap = Inset("spcCol", 0),
            Clips = (string?)about?.Attribute("vertOverflow") is "clip" or "ellipsis",
        };

        static bool IsBullet(XElement e) => e.Name.LocalName is "buNone" or "buChar" or "buAutoNum" or "buBlip";

        Letters Letter(XElement? e, Letters outer)
        {
            if (e is null)
            {
                return outer;
            }
            static bool? Flag(string? s) => s is null ? null : Yes(s);
            var paint = e.Elements().FirstOrDefault(x => Fills.Contains(x.Name.LocalName));
            var name = (string?)Child(e, "latin")?.Attribute("typeface");
            var raised = Number(e, "baseline");
            return new Letters(Number(e, "sz") is >= 100 and <= 400_000 and var size ? size / 100 : outer.Size, Flag((string?)e.Attribute("b")) ?? outer.Bold, Flag((string?)e.Attribute("i")) ?? outer.Italic,
                (string?)e.Attribute("u") switch { null => outer.Underline, "none" => Underline.None, "dbl" or "wavyDbl" => Underline.Double, _ => Underline.Single }, (string?)e.Attribute("strike") is { } s ? s != "noStrike" : outer.Strike,
                paint is null ? outer.Ink : Inked(Whole(paint, _colors)) ?? new Ink(outer.Ink.Color, 0), name is null or "" ? outer.Font : name.StartsWith("+mj", StringComparison.Ordinal) ? _major : name.StartsWith("+mn", StringComparison.Ordinal) ? _minor : name,
                raised is null ? outer.Raise : raised > 0 ? Raise.Super : raised < 0 ? Raise.Sub : Raise.None, (string?)e.Attribute("cap") is { } caps ? caps == "all" : outer.Caps,
                Child(e, "ln")?.Elements().FirstOrDefault(x => x.Name.LocalName == "solidFill") is { } edge ? Inked(_colors.ColorIn(edge)) : outer.Edge);
        }

        static ShapeRun Run(string text, Letters l)
        {
            text = text.Length > 32_767 ? text[..32_767] : text;
            // Only the line break of our own may end a line.
            text = text == "\n" ? text : text.ReplaceLineEndings(" ").Replace('\v', '\n');
            return new ShapeRun(l.Caps ? text.ToUpper(CultureInfo.CurrentCulture) : text, l.Size, l.Bold, l.Italic, l.Underline, l.Strike, l.Ink, l.Font, l.Raise) { Edge = l.Edge };
        }
    }

    private static string Numbered(string kind, int n)
    {
        string Letter(bool large)
        {
            var s = "";
            for (var x = n; x > 0; x = (x - 1) / 26)
            {
                s = (char)((large ? 'A' : 'a') + ((x - 1) % 26)) + s;
            }
            return s;
        }
        string Roman()
        {
            var s = "";
            var x = Math.Min(n, 3999);
            foreach (var (value, sign) in new[] { (1000, "M"), (900, "CM"), (500, "D"), (400, "CD"), (100, "C"), (90, "XC"), (50, "L"), (40, "XL"), (10, "X"), (9, "IX"), (5, "V"), (4, "IV"), (1, "I") })
            {
                for (; x >= value; x -= value)
                {
                    s += sign;
                }
            }
            return s;
        }
        var number = kind.StartsWith("alphaLc", StringComparison.Ordinal) ? Letter(false) : kind.StartsWith("alphaUc", StringComparison.Ordinal) ? Letter(true) : kind.StartsWith("romanLc", StringComparison.Ordinal) ? Roman().ToLowerInvariant() : kind.StartsWith("romanUc", StringComparison.Ordinal) ? Roman() : n.ToString(CultureInfo.InvariantCulture);
        return kind.EndsWith("ParenBoth", StringComparison.Ordinal) ? $"({number})" : kind.EndsWith("ParenR", StringComparison.Ordinal) ? number + ")" : kind.EndsWith("Plain", StringComparison.Ordinal) ? number : number + ".";
    }
}
