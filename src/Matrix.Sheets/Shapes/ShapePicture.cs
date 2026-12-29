// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Common.Files;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Charts;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Shapes;

/// <summary>A box, any unit.</summary>
public readonly record struct ShapeBox(double X, double Y, double Width, double Height)
{
    public Spot Middle => new(X + (Width / 2), Y + (Height / 2));

    public static ShapeBox Around(Spot middle, double width, double height) => new(middle.X - (width / 2), middle.Y - (height / 2), width, height);
}

/// <summary>One shape, or a group of them, as a file describes it. Nothing here leads out of the file.</summary>
public sealed class ShapePart
{
    /// <summary>Its box in the measure of what it lies in; for a shape that lies on the sheet itself the anchor says where it is.</summary>
    public ShapeBox Box { get; init; }

    /// <summary>In degrees, clockwise.</summary>
    public double Turn { get; init; }

    public bool FlipX { get; init; }

    public bool FlipY { get; init; }

    /// <summary>The name of a ready-made shape; empty when it is drawn by hand.</summary>
    public string Preset { get; init; } = "";

    public IReadOnlyList<(string Name, double Value)> Handles { get; init; } = [];

    public XElement? Custom { get; init; }

    public ShapeFill? Fill { get; init; }

    public ShapeLine? Line { get; init; }

    public ShapeShadow? Shadow { get; init; }

    public ShapeText? Text { get; init; }

    /// <summary>A place of their own for the words, in the same measure as <see cref="Box"/>.</summary>
    public (ShapeBox Box, double Turn)? TextBox { get; init; }

    /// <summary>The cell whose value stands on it instead of words of its own ("Sheet1!$A$1").</summary>
    public string? Cell { get; init; }

    /// <summary>The number the file has for it; lines are tied to shapes by it. 0 when there is none.</summary>
    public int Id { get; init; }

    public string Name { get; init; } = "";

    /// <summary>What the beginning of a line is tied to, as the file says; the shape need not be there any more.</summary>
    public ShapeTie? Begin { get; init; }

    public ShapeTie? End { get; init; }

    /// <summary>What a group is made of; null for a shape.</summary>
    public IReadOnlyList<ShapePart>? Children { get; init; }

    /// <summary>The measure of the children of a group.</summary>
    public ShapeBox Inside { get; init; }

    /// <summary>It has only one dimension: it goes from a place to a place.</summary>
    public bool IsLine => Children is null && ShapeKinds.IsLine(Preset);

    /// <summary>The places lines are tied to, counted from the corner of a box of a certain size. A line has none.</summary>
    public IReadOnlyList<Spot> SitesIn(double width, double height) => Children is not null || IsLine ? [] : Custom is not null ? ShapeGeometry.SitesOfCustom(Custom, width, height) : ShapeGeometry.SitesOf(Preset, Handles, width, height);

    /// <summary>The outlines in a box of a certain size; null when nobody here knows this shape.</summary>
    public ShapeForm? FormIn(double width, double height) => Custom is not null ? ShapeGeometry.OfCustom(Custom, width, height) : ShapeGeometry.Of(Preset, Handles, width, height);

    /// <summary>Each shape by itself, in the order they are drawn, where it lies when the whole of it fills a box.</summary>
    public IEnumerable<PlacedShape> In(ShapeBox box) => Placed(this, box, Turn, FlipX, FlipY, Most);

    /// <summary>No box gets beyond what can be drawn, in dots of the screen: a file may have groups within groups that each make theirs larger.</summary>
    private const double Most = 1e7;

    /// <summary>The same for places that are counted in EMU.</summary>
    private const double MostEmu = Most * 9525;

    /// <summary>
    /// A shape on a sheet fills the box of its anchor. Turned by a quarter or nearly so (from 45 degrees on, 135 not any more), it is the other way round:
    /// what the anchor says is what one sees, and the shape itself lies across it (measured).
    /// </summary>
    public static bool LiesAcross(double turn) => ((turn % 180) + 180) % 180 is >= 45 and < 135;

    /// <summary>The box a shape has of its own in the place where it is seen: the other way round when it lies across.</summary>
    public static ShapeBox Lying(double turn, ShapeBox seen) => LiesAcross(turn) ? ShapeBox.Around(seen.Middle, seen.Height, seen.Width) : seen;

    /// <summary>Each shape by itself, where it lies when the whole of it is seen in a box: that of its anchor, in EMU.</summary>
    public IEnumerable<PlacedShape> SeenIn(ShapeBox seen) => Placed(this, Lying(Turn, seen), Turn, FlipX, FlipY, MostEmu);

    private static IEnumerable<PlacedShape> Placed(ShapePart part, ShapeBox box, double turn, bool flipX, bool flipY, double most)
    {
        if (part.Children is null)
        {
            yield return new PlacedShape(part, box, turn, flipX, flipY);
            yield break;
        }
        foreach (var child in Within(part, box, turn, flipX, flipY, most))
        {
            foreach (var p in Placed(child.Part, child.Box, child.Turn, child.FlipX, child.FlipY, most))
            {
                yield return p;
            }
        }
    }

    /// <summary>What a group is made of, where each lies when the group fills a box, in EMU; groups within it are not taken apart.</summary>
    public IEnumerable<PlacedShape> PartsIn(ShapeBox box) => Within(this, box, Turn, FlipX, FlipY, MostEmu);

    private static IEnumerable<PlacedShape> Within(ShapePart part, ShapeBox box, double turn, bool flipX, bool flipY, double most)
    {
        double sx = part.Inside.Width > 0 ? Math.Min(box.Width / part.Inside.Width, most) : 1, sy = part.Inside.Height > 0 ? Math.Min(box.Height / part.Inside.Height, most) : 1;
        var middle = box.Middle;
        double cos = Math.Cos(turn * Math.PI / 180), sin = Math.Sin(turn * Math.PI / 180);
        foreach (var child in part.Children ?? [])
        {
            // Where it is without a turn, then in the mirror, then turned around the middle of the group.
            var at = child.Box.Middle;
            double x = box.X + ((at.X - part.Inside.X) * sx) - middle.X, y = box.Y + ((at.Y - part.Inside.Y) * sy) - middle.Y;
            (x, y) = (flipX ? -x : x, flipY ? -y : y);
            var across = LiesAcross(child.Turn);
            var place = ShapeBox.Around(new Spot(Math.Clamp(middle.X + (x * cos) - (y * sin), -most, most), Math.Clamp(middle.Y + (x * sin) + (y * cos), -most, most)), Math.Min(child.Box.Width * (across ? sy : sx), most), Math.Min(child.Box.Height * (across ? sx : sy), most));
            yield return new PlacedShape(child, place, (flipX != flipY ? -child.Turn : child.Turn) + turn, child.FlipX != flipX, child.FlipY != flipY);
        }
    }
}

/// <summary>A shape where it lies: its box before it is turned around its middle, and in which mirrors it is seen.</summary>
public sealed record PlacedShape(ShapePart Part, ShapeBox Box, double Turn, bool FlipX, bool FlipY)
{
    /// <summary>The box in which it is seen, as an anchor would have it.</summary>
    public ShapeBox Seen => ShapePart.Lying(Turn, Box);

    /// <summary>Where a place of the shape is seen, which is counted from the corner of its box.</summary>
    public Spot To(Spot local)
    {
        double x = (local.X - (Box.Width / 2)) * (FlipX ? -1 : 1), y = (local.Y - (Box.Height / 2)) * (FlipY ? -1 : 1), cos = Math.Cos(Turn * Math.PI / 180), sin = Math.Sin(Turn * Math.PI / 180);
        return new Spot(Box.Middle.X + (x * cos) - (y * sin), Box.Middle.Y + (x * sin) + (y * cos));
    }

    /// <summary>Where a line begins and ends.</summary>
    public (Spot Begin, Spot End) Ends => (To(default), To(new Spot(Box.Width, Box.Height)));

    /// <summary>The places lines are tied to, each with the way out of the shape: 0 to the right, 1 down, 2 to the left, 3 up.</summary>
    public IReadOnlyList<TieSpot> Sites => [.. Part.SitesIn(Box.Width, Box.Height).Select(s => new TieSpot(To(s), WayOut(s)))];

    private int WayOut(Spot s)
    {
        double x = Box.Width > 0 ? (s.X / Box.Width * 2) - 1 : 0, y = Box.Height > 0 ? (s.Y / Box.Height * 2) - 1 : 0, far = Math.Abs(x) - Math.Abs(y);
        // On a slant it goes out on the side that comes next around the shape, as in the format's own description of an oval.
        var way = far > 1e-3 ? x > 0 ? 0 : 2 : far < -1e-3 ? y > 0 ? 1 : 3 : x > 1e-3 ? y > 0 ? 0 : 3 : x < -1e-3 ? y > 0 ? 1 : 2 : 3;
        way = FlipX && way % 2 == 0 || FlipY && way % 2 == 1 ? (way + 2) % 4 : way;
        return (way + (int)Math.Round((((Turn % 360) + 360) % 360) / 90)) % 4;
    }
}

/// <summary>What one end of a line is tied to.</summary>
/// <param name="Shape">The number the file has for the shape.</param>
/// <param name="Site">Which of its places, from 0.</param>
public readonly record struct ShapeTie(int Shape, int Site);

/// <summary>A place for the end of a line, and the way the line leaves it.</summary>
/// <param name="At">Where it is.</param>
/// <param name="Way">0 to the right, 1 down, 2 to the left, 3 up; -1 when any way will do.</param>
public readonly record struct TieSpot(Spot At, int Way);

/// <summary>What the shapes of a sheet look like, read out of its drawings.</summary>
public sealed class ShapePicture
{
    /// <summary>More shapes than this in one group are not drawn.</summary>
    private const int Most = 5000;

    private readonly OoxmlPackage _package;
    private readonly string _part;
    private readonly ShapeLooks _looks;
    private int _count;

    private ShapePicture(Sheet sheet, OoxmlPackage package, string part)
    {
        (_package, _part, _images) = (package, part, []);
        var theme = package.MainPart is { } main && package.RelOfKind(main, "theme") is { External: false } rel ? Quietly(() => package.Xml(rel.Target)) : null;
        _looks = new ShapeLooks(sheet.Book.Styles.Colors, theme);
    }

    /// <summary>Only what says where the shapes are, not what they look like.</summary>
    private ShapePicture() => (_package, _part, _looks, _images, _isBare) = (null!, "", null!, [], true);

    private readonly bool _isBare;

    /// <summary>
    /// A shape, or a group of them, without its looks: its number, its place, its outline, and what it is tied to if it is a line. A chart or anything else in a frame counts as a box. Null for what is none of these.
    /// </summary>
    internal static ShapePart? Bare(XElement content)
    {
        if (content.Name.LocalName == "graphicFrame")
        {
            var (id, name) = AboutOf(content);
            return new ShapePart { Id = id, Name = name, Preset = "rect" };
        }
        return new ShapePicture().Read(content, null);
    }

    private static T? Quietly<T>(Func<T?> read)
        where T : class
    {
        try
        {
            return read();
        }
        catch (FileOpenException)
        {
            return null;
        }
    }

    /// <summary>The shapes of a sheet by their numbers among its drawings. What cannot be drawn is left out: a box with its name stands for it.</summary>
    public static IReadOnlyDictionary<int, ShapePart> Of(Sheet sheet, IReadOnlyList<Drawing> drawings)
    {
        var found = new Dictionary<int, ShapePart>();
        if (!drawings.Any(d => d.Kind is DrawingKind.Shape or DrawingKind.Other or DrawingKind.Picture) || sheet.Book.Package is not { } package || sheet.Part is not { } home || package.RelOfKind(home, "drawing") is not { } rel || package.Xml(rel.Target) is not { } root)
        {
            return found;
        }
        var reader = new ShapePicture(sheet, package, rel.Target);
        var anchors = Drawing.Anchors(root).ToList();
        long tangled = 0;
        // Of a diagram only the sheet tells how large it is; asked for all of them at once, and only when there is one.
        var frames = drawings.Where(d => d.Kind == DrawingKind.Other).ToList();
        var sizes = frames.Zip(frames.Count == 0 ? [] : Editing.PlainLayout.Only.BoxesOf(sheet, frames)).ToDictionary(x => x.First.Index, x => x.Second);
        foreach (var d in drawings.Where(d => d.Kind is DrawingKind.Shape or DrawingKind.Other or DrawingKind.Picture && d.Index < anchors.Count))
        {
            reader._count = 0;
            if (Drawing.Content(anchors[d.Index]) is { } content && (d.Kind != DrawingKind.Picture || IsMore(content)) && (content.Name.LocalName == "graphicFrame" ? reader.Diagram(content, sizes.GetValueOrDefault(d.Index)) : reader.Read(content, null)) is { } shape && shape.In(new ShapeBox(0, 0, 100, 100)).All(p => p.Part.Fill is PictureFill || p.Part.FormIn(100, 100) is not null))
            {
                var crossings = shape.In(new ShapeBox(0, 0, 100, 100)).Where(p => p.Part.Custom is not null).Sum(p => p.Part.FormIn(100, 100)!.Ways.Sum(w => ShapeTangle.Of(w.Strokes)));
                if (crossings > ShapeTangle.Most || (tangled += crossings) > ShapeTangle.MostOnSheet)
                {
                    // Windows would draw it for minutes, and the program would stand still.
                    continue;
                }
                found[d.Index] = shape;
            }
        }
        return found;
    }

    /// <summary>A picture that is turned, cut, framed or not a rectangle; a plain one is drawn as it is, much quicker.</summary>
    private static bool IsMore(XElement picture)
    {
        var properties = ShapeLooks.Child(picture, "spPr");
        var place = ShapeLooks.Child(properties, "xfrm");
        return ShapeLooks.CutOf(ShapeLooks.Child(ShapeLooks.Child(picture, "blipFill"), "srcRect")) != default || (string?)place?.Attribute("rot") is not (null or "0") || ShapeLooks.Yes((string?)place?.Attribute("flipH")) || ShapeLooks.Yes((string?)place?.Attribute("flipV"))
            || (string?)ShapeLooks.Child(properties, "prstGeom")?.Attribute("prst") is not (null or "rect") || ShapeLooks.Child(properties, "custGeom") is not null || ShapeLooks.Child(properties, "ln") is { } line && line.Elements().Any(e => e.Name.LocalName is "solidFill" or "gradFill");
    }

    private static double Emu(XElement? e, string name) => double.TryParse((string?)e?.Attribute(name), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? Math.Clamp(v, -1e12, 1e12) : 0;

    /// <summary>A picture that many shapes are filled with is taken out of the file once.</summary>
    private readonly Dictionary<string, byte[]?> _images;

    private byte[]? Image(string id)
    {
        if (_package.Rel(_part, id) is not { External: false, Kind: "image" } rel)
        {
            return null;
        }
        if (!_images.TryGetValue(rel.Target, out var known))
        {
            _images[rel.Target] = known = _package.Bytes(rel.Target);
        }
        return known;
    }

    /// <summary>A picture that shows a diagram of words ("SmartArt") as shapes: Office keeps it beside the words.</summary>
    /// <param name="frame">The frame it stands in.</param>
    /// <param name="seen">Where the frame is, in EMU: the shapes need not fill it.</param>
    private ShapePart? Diagram(XElement frame, ShapeBox seen)
    {
        var data = frame.Descendants().FirstOrDefault(e => e.Name.LocalName == "relIds")?.Attributes().FirstOrDefault(a => a.Name.LocalName == "dm")?.Value;
        if (data is null || _package.Rel(_part, data) is not { External: false } model)
        {
            return null;
        }
        var link = Quietly(() => _package.Xml(model.Target))?.Descendants().FirstOrDefault(e => e.Name.LocalName == "dataModelExt")?.Attribute("relId")?.Value;
        var drawn = link is not null && _package.Rel(_part, link) is { External: false, Kind: "diagramDrawing" } own ? own : _package.Rels(_part).Where(r => r is { External: false, Kind: "diagramDrawing" }).ToList() is [var only] ? only : null;
        if (drawn is null || Quietly(() => _package.Xml(drawn.Target))?.Elements().FirstOrDefault(e => e.Name.LocalName == "spTree") is not { } tree)
        {
            return null;
        }
        // Its pictures belong to that part and not to this one.
        var inside = new ShapePicture(this, drawn.Target);
        var children = tree.Elements().Take(Most).Select(e => inside.Read(e, null)).OfType<ShapePart>().ToList();
        _count = inside._count;
        return children.Count == 0 ? null : new ShapePart { Id = AboutOf(frame).Id, Name = AboutOf(frame).Name, Children = children, Inside = Laid(children, seen), Box = seen };
    }

    /// <summary>
    /// The room the shapes of a diagram were laid out in. That is its frame, unless the frame has got another size since, with a column that is wider now: Excel lays it out again then, as large as it
    /// fits and in the middle. In the diagrams Excel makes there is as much room before the shapes as after them, which tells how large the frame was (measured).
    /// </summary>
    private static ShapeBox Laid(List<ShapePart> shapes, ShapeBox seen)
    {
        double left = shapes.Min(c => c.Box.X), top = shapes.Min(c => c.Box.Y), right = shapes.Max(c => c.Box.X + c.Box.Width), bottom = shapes.Max(c => c.Box.Y + c.Box.Height);
        static bool Is(double a, double b) => Math.Abs(a - b) <= Math.Max(a, b) * 0.02;
        var by = Math.Min(seen.Width / Math.Max(1, right - left), seen.Height / Math.Max(1, bottom - top));
        if (seen.Width <= 0 || seen.Height <= 0 || Is(by, 1) || Is(left + right, seen.Width) && Is(top + bottom, seen.Height))
        {
            return new ShapeBox(0, 0, Math.Max(1, seen.Width), Math.Max(1, seen.Height));
        }
        return ShapeBox.Around(new Spot((left + right) / 2, (top + bottom) / 2), seen.Width / by, seen.Height / by);
    }

    /// <summary>The number and the name the file has for a shape, a line, a picture, a frame or a group.</summary>
    internal static (int Id, string Name) AboutOf(XElement content) => content.Descendants().FirstOrDefault(x => x.Name.LocalName == "cNvPr") is { } about ? (int.TryParse((string?)about.Attribute("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var no) ? no : 0, (string?)about.Attribute("name") ?? "") : (0, "");

    /// <summary>What stands in a frame within a group: a diagram of words is drawn, and for anything else, a chart for example, a box with its name.</summary>
    private ShapePart? Frame(XElement frame)
    {
        var place = Drawing.Child(frame, "xfrm");
        var box = new ShapeBox(Emu(Drawing.Child(place, "off"), "x"), Emu(Drawing.Child(place, "off"), "y"), Math.Max(0, Emu(Drawing.Child(place, "ext"), "cx")), Math.Max(0, Emu(Drawing.Child(place, "ext"), "cy")));
        var (id, name) = AboutOf(frame);
        if (_isBare)
        {
            return new ShapePart { Id = id, Name = name, Preset = "rect", Box = box };
        }
        if (!_isWithin && Diagram(frame, box) is { } words)
        {
            return words;
        }
        XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main", none = "";
        XElement Ink(string rgb) => new(a + "solidFill", new XElement(a + "srgbClr", new XAttribute("val", rgb)));
        return Read(new XElement(none + "sp", new XElement(none + "nvSpPr", new XElement(none + "cNvPr", new XAttribute("id", id), new XAttribute("name", name))),
            new XElement(none + "spPr", new XElement(a + "xfrm", new XElement(a + "off", new XAttribute("x", box.X), new XAttribute("y", box.Y)), new XElement(a + "ext", new XAttribute("cx", box.Width), new XAttribute("cy", box.Height))), new XElement(a + "prstGeom", new XAttribute("prst", "rect")), Ink("F2F2F2"), new XElement(a + "ln", new XAttribute("w", 12700), Ink("7F7F7F"))),
            new XElement(none + "txBody", new XElement(a + "bodyPr", new XAttribute("anchor", "ctr")), new XElement(a + "p", new XElement(a + "pPr", new XAttribute("algn", "ctr")), new XElement(a + "r", new XElement(a + "rPr", new XAttribute("sz", 1200), Ink("404040")), new XElement(a + "t", name))))), null);
    }

    private ShapePicture(ShapePicture other, string part) => (_package, _part, _looks, _images, _count, _isWithin) = (other._package, part, other._looks, other._images, other._count, true);

    /// <summary>What Excel has drawn of a diagram is read. There is no diagram within it: a file that says so may mean itself.</summary>
    private readonly bool _isWithin;

    private ShapePart? Read(XElement e, ShapeFill? group)
    {
        if (++_count > Most || e.Name.LocalName is not ("sp" or "cxnSp" or "pic" or "grpSp" or "graphicFrame"))
        {
            return null;
        }
        if (e.Name.LocalName == "graphicFrame")
        {
            return Frame(e);
        }
        var about = e.Descendants().FirstOrDefault(x => x.Name.LocalName == "cNvPr");
        if (!_isBare && ShapeLooks.Yes((string?)about?.Attribute("hidden")) && e.Parent?.Name.LocalName == "grpSp")
        {
            return null;
        }
        XElement? Child(XElement? x, string name) => ShapeLooks.Child(x, name);
        var isGroup = e.Name.LocalName == "grpSp";
        var properties = Child(e, isGroup ? "grpSpPr" : "spPr");
        var style = Child(e, "style");
        var place = Child(properties, "xfrm");
        ShapeBox Box(XElement? x, string off, string ext) => new(Emu(Child(x, off), "x"), Emu(Child(x, off), "y"), Math.Max(0, Emu(Child(x, ext), "cx")), Math.Max(0, Emu(Child(x, ext), "cy")));
        var turn = Emu(place, "rot") / 60_000 % 360;
        bool flipX = ShapeLooks.Yes((string?)place?.Attribute("flipH")), flipY = ShapeLooks.Yes((string?)place?.Attribute("flipV"));
        var box = Box(place, "off", "ext");
        var number = int.TryParse((string?)about?.Attribute("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var no) ? no : 0;
        var name = (string?)about?.Attribute("name") ?? "";
        var fill = _isBare ? null : _looks.FillOf(properties, style, group, Image);
        if (isGroup)
        {
            var children = e.Elements().SelectMany(x => x.Name.LocalName == "AlternateContent" ? (x.Elements().FirstOrDefault(y => y.Name.LocalName == "Choice") ?? x.Elements().FirstOrDefault())?.Elements() ?? [] : [x]).Select(x => Read(x, fill)).OfType<ShapePart>().ToList();
            return children.Count == 0 ? null : new ShapePart { Id = number, Name = name, Box = box, Turn = turn, FlipX = flipX, FlipY = flipY, Children = children, Inside = Box(place, "chOff", "chExt") is { Width: >= 1 } or { Height: >= 1 } ? Box(place, "chOff", "chExt") : box };
        }
        var preset = Child(properties, "prstGeom");
        var custom = Child(properties, "custGeom") is { } outline ? ShapeGeometry.Measured(outline, box.Width, box.Height) : null;
        var handles = (Child(preset, "avLst")?.Elements() ?? []).Take(100).Select(g => ((string?)g.Attribute("name") ?? "", ShapeGeometry.Plain((string?)g.Attribute("fmla")))).Where(g => g.Item2 is not null).Select(g => (g.Item1, g.Item2!.Value)).ToList();
        if (e.Name.LocalName == "pic" && !_isBare)
        {
            fill = _looks.FillOf(new XElement("p", Child(e, "blipFill")), null, null, Image);
        }
        var text = _isBare ? null : _looks.TextOf(Child(e, "txBody"), style);
        var textPlace = Child(e, "txXfrm");
        var ties = e.Name.LocalName == "cxnSp" ? Child(e.Elements().FirstOrDefault(x => x.Name.LocalName == "nvCxnSpPr"), "cNvCxnSpPr") : null;
        return new ShapePart
        {
            Id = number, Name = name, Begin = TieOf(ties, "stCxn"), End = TieOf(ties, "endCxn"), Box = box, Turn = turn, FlipX = flipX, FlipY = flipY, Preset = custom is not null ? "" : (string?)preset?.Attribute("prst") ?? "rect", Handles = handles, Custom = custom, Fill = e.Name.LocalName == "cxnSp" ? null : fill, Line = _isBare ? null : _looks.LineOf(properties, style), Shadow = _isBare ? null : _looks.ShadowOf(properties, style), Text = text,
            TextBox = textPlace is null ? null : (Box(textPlace, "off", "ext"), Emu(textPlace, "rot") / 60_000 % 360), Cell = (string?)e.Attribute("textlink") is { Length: > 0 } cell ? cell : null,
        };
    }

    /// <summary>What an end of a line is tied to, out of the description of the line.</summary>
    internal static ShapeTie? TieOf(XElement? line, string end) => ShapeLooks.Child(line, end) is { } e && int.TryParse((string?)e.Attribute("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var id) && int.TryParse((string?)e.Attribute("idx"), NumberStyles.None, CultureInfo.InvariantCulture, out var site) ? new ShapeTie(id, site) : null;

    /// <summary>The value of the cell a shape shows, as it stands there; null when it is not a single cell of this workbook.</summary>
    /// <param name="sheet">The sheet the shape lies on.</param>
    /// <param name="cell">What the file says.</param>
    public static (Sheet Sheet, CellPos At)? CellOf(Sheet sheet, string cell)
    {
        if (!Parser.TryParse(cell.TrimStart('='), FormulaSyntax.English, 0, 0, out var tree) || tree is not AreaNode { Sheet: null or { Book: null, Last: null, IsDeleted: false } } a || a.At(0, 0) is not { IsSingle: true } area)
        {
            return null;
        }
        return (a.Sheet is { } s ? sheet.Book.FindSheet(s.Name) : sheet) is { IsWorksheet: true } where ? (where, area.TopLeft) : null;
    }
}
