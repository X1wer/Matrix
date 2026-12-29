// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Shapes;

/// <summary>What is changed about the look of a shape; what is null stays as it is. For a colour -1 means none.</summary>
public sealed record ShapeDress
{
    public int? Fill { get; init; }

    /// <summary>How much of what lies below is seen through, from 0 to 1.</summary>
    public double? Clear { get; init; }

    public int? Line { get; init; }

    /// <summary>In points.</summary>
    public double? Width { get; init; }

    /// <summary>The pattern of the line, as files call it; "solid" for a whole one.</summary>
    public string? Dash { get; init; }

    /// <summary>The head at the beginning of a line; "none" for none.</summary>
    public string? Begin { get; init; }

    public string? End { get; init; }

    public int? TextColor { get; init; }

    /// <summary>In points.</summary>
    public double? TextSize { get; init; }

    public string? Font { get; init; }

    public bool? Bold { get; init; }

    public bool? Italic { get; init; }

    public TextSide? Side { get; init; }

    public VAlign? Anchor { get; init; }

    internal static readonly string[] Dashes = ["solid", "sysDot", "sysDash", "dash", "dashDot", "lgDash", "lgDashDot", "lgDashDotDot", "dot", "sysDashDot", "sysDashDotDot"];

    internal static readonly string[] Heads = ["none", "triangle", "arrow", "stealth", "diamond", "oval"];

    /// <summary>The words may need more room, or less.</summary>
    public bool HasSize => TextSize is not null || Bold is not null || Font is not null;

    internal bool HasLetters => TextColor is not null || TextSize is not null || Font is not null || Bold is not null || Italic is not null;

    internal bool IsSound
    {
        get
        {
            static bool Colour(int? c) => c is null or (>= -1 and <= 0xFFFFFF);
            return Colour(Fill) && Colour(Line) && Colour(TextColor) && Clear is null or (>= 0 and <= 1) && Width is null or (>= 0 and <= 100) && TextSize is null or (>= 1 and <= 400) && (Dash is null || Dashes.Contains(Dash)) && (Begin is null || Heads.Contains(Begin)) && (End is null || Heads.Contains(End))
                && Font is null or { Length: > 0 and <= 100 } && (Side is not { } s || Enum.IsDefined(s)) && Anchor is null or VAlign.Top or VAlign.Center or VAlign.Bottom;
        }
    }

    /// <summary>What another change adds to this one.</summary>
    public ShapeDress With(ShapeDress more) => new()
    {
        Fill = more.Fill ?? Fill, Clear = more.Clear ?? Clear, Line = more.Line ?? Line, Width = more.Width ?? Width, Dash = more.Dash ?? Dash, Begin = more.Begin ?? Begin, End = more.End ?? End, TextColor = more.TextColor ?? TextColor, TextSize = more.TextSize ?? TextSize, Font = more.Font ?? Font,
        Bold = more.Bold ?? Bold, Italic = more.Italic ?? Italic, Side = more.Side ?? Side, Anchor = more.Anchor ?? Anchor,
    };
}

/// <summary>The kinds of shapes there are to be made.</summary>
public static class ShapeKinds
{
    /// <summary>A rectangle for words; everything else has the name files give it.</summary>
    public const string TextBox = "textBox";

    /// <summary>It only goes from a place to a place.</summary>
    /// <remarks>Two shapes of flow charts, a circle among them, are called connectors as well: they are none.</remarks>
    public static bool IsLine(string kind) => kind is "line" or "lineInv" || kind.StartsWith("straightConnector", StringComparison.Ordinal) || kind.StartsWith("bentConnector", StringComparison.Ordinal) || kind.StartsWith("curvedConnector", StringComparison.Ordinal);

    /// <summary>The falling line is in the format, but Excel takes a file with one for damaged.</summary>
    public static bool CanMake(string kind) => kind == TextBox || kind != "lineInv" && ShapeGeometry.Knows(kind);
}

/// <summary>Makes and changes the description of a shape in a file. Whatever is not spoken of stays, in the order the format asks for.</summary>
internal static class ShapeEdit
{
    private static readonly XNamespace Dml = "http://schemas.openxmlformats.org/drawingml/2006/main";

    private static readonly string[] Properties = ["xfrm", "custGeom", "prstGeom", "noFill", "solidFill", "gradFill", "blipFill", "pattFill", "grpFill", "ln", "effectLst", "effectDag", "scene3d", "sp3d", "extLst"];
    private static readonly string[] LineParts = ["noFill", "solidFill", "gradFill", "pattFill", "prstDash", "custDash", "round", "bevel", "miter", "headEnd", "tailEnd", "extLst"];
    private static readonly string[] LetterParts = ["ln", "noFill", "solidFill", "gradFill", "blipFill", "pattFill", "grpFill", "effectLst", "effectDag", "highlight", "uLnTx", "uLn", "uFillTx", "uFill", "latin", "ea", "cs", "sym", "hlinkClick", "hlinkMouseOver", "rtl", "extLst"];
    private static readonly string[] Fills = ["noFill", "solidFill", "gradFill", "blipFill", "pattFill", "grpFill"];

    private static XElement? Child(XElement? e, string name) => Drawing.Child(e, name);

    /// <summary>Puts an element where it belongs among its brothers, in the place of the one there is.</summary>
    private static void Put(XElement parent, XElement child, string[] order, params string[] instead)
    {
        foreach (var old in parent.Elements().Where(e => e.Name.LocalName == child.Name.LocalName || instead.Contains(e.Name.LocalName)).ToList())
        {
            old.Remove();
        }
        var place = Array.IndexOf(order, child.Name.LocalName);
        var next = parent.Elements().FirstOrDefault(e => Array.IndexOf(order, e.Name.LocalName) > place);
        if (next is not null)
        {
            next.AddBeforeSelf(child);
        }
        else
        {
            parent.Add(child);
        }
    }

    private static XElement Paint(XNamespace a, int color, double alpha) =>
        color < 0 ? new XElement(a + "noFill") : new XElement(a + "solidFill", new XElement(a + "srgbClr", new XAttribute("val", new Rgb(color).Hex), alpha < 1 ? new XElement(a + "alpha", new XAttribute("val", (int)Math.Round(Math.Clamp(alpha, 0, 1) * 100_000))) : null));

    /// <summary>The shapes a change is for: the shape itself, or all of a group.</summary>
    private static IEnumerable<XElement> Shapes(XElement content) => content.Name.LocalName == "grpSp" ? content.Descendants().Where(e => e.Name.LocalName is "sp" or "cxnSp") : content.Name.LocalName is "sp" or "cxnSp" or "pic" ? [content] : [];

    public static void Dress(XElement content, ShapeDress dress)
    {
        foreach (var shape in Shapes(content).ToList())
        {
            if (Child(shape, "spPr") is not { } properties)
            {
                continue;
            }
            // The strict kind of files has other names for the same.
            var a = properties.Elements().FirstOrDefault()?.Name.Namespace ?? Dml;
            var isLine = shape.Name.LocalName == "cxnSp";
            if (!isLine && (dress.Fill is not null || dress.Clear is not null))
            {
                Fill(properties, a, dress);
            }
            if (dress.Line is not null || dress.Width is not null || dress.Dash is not null || dress.Begin is not null || dress.End is not null)
            {
                Line(properties, a, dress, isLine || (string?)Child(properties, "prstGeom")?.Attribute("prst") is { } p && ShapeKinds.IsLine(p));
            }
            if (shape.Name.LocalName == "sp" && Child(shape, "txBody") is { } body)
            {
                Letters(body, a, dress);
            }
        }
    }

    private static void Fill(XElement properties, XNamespace a, ShapeDress dress)
    {
        var now = properties.Elements().FirstOrDefault(e => Fills.Contains(e.Name.LocalName));
        if (dress.Fill is { } color)
        {
            var before = now?.Descendants().FirstOrDefault(e => e.Name.LocalName == "alpha")?.Attribute("val")?.Value;
            var alpha = dress.Clear is { } c ? 1 - c : double.TryParse(before, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v / 100_000 : 1;
            Put(properties, Paint(a, color, alpha), Properties, Fills);
            return;
        }
        // Only how clear it is changes: every colour in it gets the same.
        foreach (var colour in now?.Descendants().Where(e => e.Name.LocalName.EndsWith("Clr", StringComparison.Ordinal) && e.Name.LocalName is not ("fgClr" or "bgClr")).ToList() ?? [])
        {
            colour.Elements().Where(e => e.Name.LocalName is "alpha" or "alphaMod" or "alphaOff").Remove();
            if (dress.Clear > 0)
            {
                colour.Add(new XElement(a + "alpha", new XAttribute("val", (int)Math.Round((1 - dress.Clear!.Value) * 100_000))));
            }
        }
    }

    private static void Line(XElement properties, XNamespace a, ShapeDress dress, bool hasEnds)
    {
        var line = Child(properties, "ln");
        if (line is null)
        {
            line = new XElement(a + "ln");
            Put(properties, line, Properties);
        }
        if (dress.Line is { } color)
        {
            Put(line, Paint(a, color, 1), LineParts, Fills);
        }
        if (dress.Width is { } width)
        {
            line.SetAttributeValue("w", (int)Math.Round(width * 12_700));
        }
        if (dress.Dash is { } dash)
        {
            Put(line, new XElement(a + "prstDash", new XAttribute("val", dash)), LineParts, "custDash");
        }
        foreach (var (head, name) in new[] { (dress.Begin, "headEnd"), (dress.End, "tailEnd") })
        {
            if (head is not null && hasEnds)
            {
                Put(line, new XElement(a + name, new XAttribute("type", head)), LineParts);
            }
        }
    }

    private static void Letters(XElement body, XNamespace a, ShapeDress dress)
    {
        if (dress.Anchor is { } anchor && Child(body, "bodyPr") is { } about)
        {
            about.SetAttributeValue("anchor", anchor switch { VAlign.Center => "ctr", VAlign.Bottom => "b", _ => "t" });
        }
        foreach (var p in body.Elements().Where(e => e.Name.LocalName == "p"))
        {
            if (dress.Side is { } side)
            {
                var own = Child(p, "pPr");
                if (own is null)
                {
                    p.AddFirst(own = new XElement(a + "pPr"));
                }
                own.SetAttributeValue("algn", side switch { TextSide.Center => "ctr", TextSide.Right => "r", TextSide.Justify => "just", _ => "l" });
            }
            if (!dress.HasLetters)
            {
                continue;
            }
            foreach (var run in p.Elements().Where(e => e.Name.LocalName is "r" or "fld" or "br"))
            {
                var look = Child(run, "rPr");
                if (look is null)
                {
                    run.AddFirst(look = new XElement(a + "rPr"));
                }
                Letter(look, a, dress);
            }
            var end = Child(p, "endParaRPr");
            if (end is null)
            {
                // An empty shape remembers how letters will look that are written there.
                p.Add(end = new XElement(a + "endParaRPr"));
            }
            Letter(end, a, dress);
        }
    }

    private static void Letter(XElement look, XNamespace a, ShapeDress dress)
    {
        if (dress.TextSize is { } size)
        {
            look.SetAttributeValue("sz", (int)Math.Round(size * 100));
        }
        if (dress.Bold is { } bold)
        {
            look.SetAttributeValue("b", bold ? 1 : 0);
        }
        if (dress.Italic is { } italic)
        {
            look.SetAttributeValue("i", italic ? 1 : 0);
        }
        if (dress.TextColor is { } color)
        {
            Put(look, Paint(a, Math.Max(0, color), 1), LetterParts, Fills);
        }
        if (dress.Font is { } font)
        {
            Put(look, new XElement(a + "latin", new XAttribute("typeface", font)), LetterParts);
            Put(look, new XElement(a + "cs", new XAttribute("typeface", font)), LetterParts);
        }
    }

    // ---- Words ----

    public static bool CanHaveWords(XElement content) => content.Name.LocalName == "sp";

    /// <summary>
    /// Writes other words on a shape. A paragraph that stays the same keeps all its looks; a changed one looks like its first letter did, and a new one like the one before it.
    /// </summary>
    public static void SetWords(XElement content, string text, string language)
    {
        var body = Child(content, "txBody");
        var a = Child(content, "spPr")?.Elements().FirstOrDefault()?.Name.Namespace ?? Dml;
        if (body is null)
        {
            body = Body(a, language, false);
            // Between the style and whatever may follow.
            var style = Child(content, "style") ?? Child(content, "spPr")!;
            var renamed = new XElement(content.Name.Namespace + "txBody", body.Elements());
            style.AddAfterSelf(renamed);
            body = renamed;
        }
        content.SetAttributeValue("textlink", "");
        var lines = text.ReplaceLineEndings("\n").Split('\n');
        var old = body.Elements().Where(e => e.Name.LocalName == "p").ToList();
        var now = new List<XElement>();
        XElement? before = null;
        // What is the same at the beginning and at the end stays; what lies between is written anew.
        static string Words(XElement p) => string.Concat(p.Elements().Select(r => r.Name.LocalName switch { "r" or "fld" => Child(r, "t")?.Value ?? "", "br" => "\v", _ => "" }));
        var same = 0;
        while (same < lines.Length && same < old.Count && Words(old[same]) == lines[same])
        {
            same++;
        }
        var tail = 0;
        while (tail < lines.Length - same && tail < old.Count - same && Words(old[^(tail + 1)]) == lines[^(tail + 1)])
        {
            tail++;
        }
        for (var i = 0; i < lines.Length; i++)
        {
            if (i < same)
            {
                now.Add(before = old[i]);
                continue;
            }
            if (i >= lines.Length - tail)
            {
                now.Add(before = old[^(lines.Length - i)]);
                continue;
            }
            var model = i < old.Count - tail ? old[i] : before ?? old.FirstOrDefault();
            var letters = model?.Elements().FirstOrDefault(e => e.Name.LocalName is "r" or "fld") is { } first && Child(first, "rPr") is { } rPr ? new XElement(rPr) : Child(model, "endParaRPr") is { } end ? new XElement(a + "rPr", end.Attributes(), end.Elements().Select(e => new XElement(e))) : new XElement(a + "rPr", new XAttribute("lang", language));
            letters.Elements().Where(e => e.Name.LocalName.StartsWith("hlink", StringComparison.Ordinal)).Remove();
            var p = new XElement(a + "p", Child(model, "pPr") is { } pPr ? new XElement(pPr) : null);
            p.Add(lines[i].Length > 0 ? new XElement(a + "r", letters, new XElement(a + "t", lines[i])) : new XElement(a + "endParaRPr", letters.Attributes(), letters.Elements().Select(e => new XElement(e))));
            now.Add(before = p);
        }
        foreach (var p in old)
        {
            p.Remove();
        }
        body.Add(now);
    }

    private static XElement Body(XNamespace a, string language, bool isBox) =>
        new("body",
            new XElement(a + "bodyPr", new XAttribute("vertOverflow", "clip"), new XAttribute("horzOverflow", "clip"), isBox ? new XAttribute("wrap", "square") : null, new XAttribute("rtlCol", 0), new XAttribute("anchor", isBox ? "t" : "ctr")),
            new XElement(a + "lstStyle"),
            new XElement(a + "p", new XElement(a + "pPr", new XAttribute("algn", isBox ? "l" : "ctr")), new XElement(a + "endParaRPr", new XAttribute("lang", language), new XAttribute("sz", 1100))));

    // ---- New ones ----

    /// <summary>A new shape with the looks Excel gives one, which follow the theme of the workbook.</summary>
    public static XElement Make(XNamespace xdr, string kind, int number, string name, ShapePose pose, string text, string language)
    {
        var a = Dml;
        XElement Ref(string what, object index, string color, params XElement[] more) => new(a + what, new XAttribute("idx", index), new XElement(a + "schemeClr", new XAttribute("val", color), more));
        var isLine = ShapeKinds.IsLine(kind);
        var isBox = kind == ShapeKinds.TextBox;
        static string Number(double v) => Math.Clamp((long)Math.Round(v), -27_273_042_316_900, 27_273_042_316_900).ToString(CultureInfo.InvariantCulture);
        var (off, ext) = pose.Frame;
        var place = new XElement(a + "xfrm", pose.Turn != 0 ? new XAttribute("rot", (int)Math.Round(pose.Turn * 60_000)) : null, pose.FlipX ? new XAttribute("flipH", 1) : null, pose.FlipY ? new XAttribute("flipV", 1) : null,
            new XElement(a + "off", new XAttribute("x", Number(off.X)), new XAttribute("y", Number(off.Y))), new XElement(a + "ext", new XAttribute("cx", Number(ext.X)), new XAttribute("cy", Number(ext.Y))));
        var form = new XElement(a + "prstGeom", new XAttribute("prst", isBox ? "rect" : kind), new XElement(a + "avLst"));
        if (isLine)
        {
            return new XElement(xdr + "cxnSp", new XAttribute("macro", ""),
                new XElement(xdr + "nvCxnSpPr", new XElement(xdr + "cNvPr", new XAttribute("id", number), new XAttribute("name", name)), new XElement(xdr + "cNvCxnSpPr")),
                new XElement(xdr + "spPr", place, form),
                new XElement(xdr + "style", Ref("lnRef", 1, "accent1"), Ref("fillRef", 0, "accent1"), Ref("effectRef", 0, "accent1"), Ref("fontRef", "minor", "tx1")));
        }
        var body = Body(a, language, isBox);
        // Brackets, braces and bows are only lines, as Excel makes them.
        var isOpen = kind is "leftBrace" or "rightBrace" or "leftBracket" or "rightBracket" or "bracePair" or "bracketPair" or "arc";
        var shape = new XElement(xdr + "sp", new XAttribute("macro", ""), new XAttribute("textlink", ""),
            new XElement(xdr + "nvSpPr", new XElement(xdr + "cNvPr", new XAttribute("id", number), new XAttribute("name", name)), new XElement(xdr + "cNvSpPr", isBox ? new XAttribute("txBox", 1) : null)),
            isBox
                ? new XElement(xdr + "spPr", place, form, new XElement(a + "solidFill", new XElement(a + "schemeClr", new XAttribute("val", "lt1"))), new XElement(a + "ln", new XAttribute("w", 9525), new XAttribute("cmpd", "sng"), new XElement(a + "solidFill", new XElement(a + "schemeClr", new XAttribute("val", "lt1"), new XElement(a + "shade", new XAttribute("val", 50_000))))))
                : new XElement(xdr + "spPr", place, form),
            isBox
                ? new XElement(xdr + "style", Ref("lnRef", 0, "accent1"), Ref("fillRef", 0, "accent1"), Ref("effectRef", 0, "accent1"), Ref("fontRef", "minor", "dk1"))
                : isOpen ? new XElement(xdr + "style", Ref("lnRef", 1, "accent1"), Ref("fillRef", 0, "accent1"), Ref("effectRef", 0, "accent1"), Ref("fontRef", "minor", "tx1"))
                : new XElement(xdr + "style", Ref("lnRef", 2, "accent1", new XElement(a + "shade", new XAttribute("val", 15_000))), Ref("fillRef", 1, "accent1"), Ref("effectRef", 0, "accent1"), Ref("fontRef", "minor", "lt1")),
            new XElement(xdr + "txBody", body.Elements()));
        if (text.Length > 0)
        {
            SetWords(shape, text, language);
        }
        return shape;
    }

    /// <summary>One of the program's own icons: a shape with an outline of its own, in one colour and without an edge.</summary>
    public static XElement MakeIcon(XNamespace xdr, string icon, int number, string name, string words, ShapePose pose, string language)
    {
        var shape = Make(xdr, "rect", number, name, pose, "", language);
        var a = Dml;
        var about = shape.Descendants().First(e => e.Name.LocalName == "cNvPr");
        about.SetAttributeValue("descr", words.Length > 0 ? words : null);
        // Pulled at a corner it keeps its proportions.
        shape.Descendants().First(e => e.Name.LocalName == "cNvSpPr").Add(new XElement(a + "spLocks", new XAttribute("noChangeAspect", 1)));
        var properties = Child(shape, "spPr")!;
        Put(properties, IconForm(icon), Properties, "prstGeom");
        Put(properties, new XElement(a + "solidFill", new XElement(a + "schemeClr", new XAttribute("val", "accent1"))), Properties, Fills);
        Put(properties, new XElement(a + "ln", new XElement(a + "noFill")), Properties);
        return shape;
    }

    /// <summary>The outline of an icon as files describe a shape drawn by hand. Lines can be tied to the middles of its sides, as to a picture.</summary>
    private static XElement IconForm(string icon)
    {
        var a = Dml;
        const int measure = 10_000;
        XElement Pt(Spot s) => new(a + "pt", new XAttribute("x", (int)Math.Round(s.X * measure / 100)), new XAttribute("y", (int)Math.Round(s.Y * measure / 100)));
        XElement Site(int angle, string x, string y) => new(a + "cxn", new XAttribute("ang", angle), new XElement(a + "pos", new XAttribute("x", x), new XAttribute("y", y)));
        return new XElement(a + "custGeom", new XElement(a + "avLst"), new XElement(a + "gdLst"), new XElement(a + "ahLst"), new XElement(a + "cxnLst", Site(16_200_000, "hc", "t"), Site(10_800_000, "l", "vc"), Site(5_400_000, "hc", "b"), Site(0, "r", "vc")),
            new XElement(a + "rect", new XAttribute("l", 0), new XAttribute("t", 0), new XAttribute("r", "r"), new XAttribute("b", "b")),
            new XElement(a + "pathLst", ShapeIcons.WaysOf(icon)!.Select(w => new XElement(a + "path", new XAttribute("w", measure), new XAttribute("h", measure), w.Strokes.Select(s => s.Move switch
            {
                PenMove.To => new XElement(a + "moveTo", Pt(s.End)),
                PenMove.Line => new XElement(a + "lnTo", Pt(s.End)),
                PenMove.Curve => new XElement(a + "cubicBezTo", Pt(s.First), Pt(s.Second), Pt(s.End)),
                _ => new XElement(a + "close"),
            })))));
    }

    /// <summary>Makes another ready-made shape of one, with everything else about it kept.</summary>
    /// <param name="content">The shape.</param>
    /// <param name="kind">What files call the other one.</param>
    /// <param name="handles">Its handles, where they are not as usual.</param>
    public static void SetKind(XElement content, string kind, IReadOnlyList<(string Name, double Value)>? handles = null)
    {
        if (Child(content, "spPr") is not { } properties)
        {
            return;
        }
        var a = properties.Elements().FirstOrDefault()?.Name.Namespace ?? Dml;
        Put(properties, new XElement(a + "prstGeom", new XAttribute("prst", kind), new XElement(a + "avLst", handles?.Select(h => new XElement(a + "gd", new XAttribute("name", h.Name), new XAttribute("fmla", "val " + ((long)Math.Round(h.Value)).ToString(CultureInfo.InvariantCulture)))))), Properties, "custGeom");
    }

    /// <summary>Says what the ends of a line are tied to; null for a loose end.</summary>
    public static void SetTies(XElement line, ShapeTie? begin, ShapeTie? end)
    {
        if (line.Descendants().FirstOrDefault(e => e.Name.LocalName == "cNvCxnSpPr") is not { } about)
        {
            return;
        }
        about.Elements().Where(e => e.Name.LocalName is "stCxn" or "endCxn").ToList().ForEach(e => e.Remove());
        var a = Child(line, "spPr")?.Elements().FirstOrDefault()?.Name.Namespace ?? Dml;
        // First the locks, then the ties, then whatever else there is.
        var made = new[] { (begin, "stCxn"), (end, "endCxn") }.Where(t => t.Item1 is not null).Select(t => new XElement(a + t.Item2, new XAttribute("id", t.Item1!.Value.Shape), new XAttribute("idx", t.Item1.Value.Site))).ToList();
        if (Child(about, "cxnSpLocks") is { } locks)
        {
            locks.AddAfterSelf(made);
        }
        else
        {
            about.AddFirst(made);
        }
    }
}

/// <summary>How something lies on a sheet: its box before it is turned, by how much it is, and in which mirrors. Distances are in EMU.</summary>
/// <param name="Turn">In degrees, clockwise.</param>
/// <param name="FlipX">Left and right are changed over.</param>
/// <param name="FlipY">Above and below are.</param>
/// <param name="Corner">The corner of the box that is seen (that of the anchor).</param>
/// <param name="Size">The size of the box that is seen.</param>
public readonly record struct ShapePose(double Turn, bool FlipX, bool FlipY, (double X, double Y) Corner, (double X, double Y) Size)
{
    /// <summary>The box as the shape itself has it: across, when it is turned by a quarter or nearly so.</summary>
    public ((double X, double Y) Off, (double X, double Y) Ext) Frame => !ShapePart.LiesAcross(Turn) ? (Corner, Size)
        : ((Corner.X + ((Size.X - Size.Y) / 2), Corner.Y + ((Size.Y - Size.X) / 2)), (Size.Y, Size.X));
}
