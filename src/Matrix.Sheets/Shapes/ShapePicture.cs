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

    /// <summary>What a group is made of; null for a shape.</summary>
    public IReadOnlyList<ShapePart>? Children { get; init; }

    /// <summary>The measure of the children of a group.</summary>
    public ShapeBox Inside { get; init; }

    /// <summary>It has only one dimension: it goes from a place to a place.</summary>
    public bool IsLine => Children is null && ShapeKinds.IsLine(Preset);

    /// <summary>The outlines in a box of a certain size; null when nobody here knows this shape.</summary>
    public ShapeForm? FormIn(double width, double height) => Custom is not null ? ShapeGeometry.OfCustom(Custom, width, height) : ShapeGeometry.Of(Preset, Handles, width, height);

    /// <summary>Each shape by itself, in the order they are drawn, where it lies when the whole of it fills a box.</summary>
    public IEnumerable<PlacedShape> In(ShapeBox box) => Placed(this, box, Turn, FlipX, FlipY);

    /// <summary>
    /// A shape on a sheet fills the box of its anchor. Turned by a quarter or nearly so (from 45 degrees on, 135 not any more), it is the other way round:
    /// what the anchor says is what one sees, and the shape itself lies across it (measured).
    /// </summary>
    public static bool LiesAcross(double turn) => ((turn % 180) + 180) % 180 is >= 45 and < 135;

    private static IEnumerable<PlacedShape> Placed(ShapePart part, ShapeBox box, double turn, bool flipX, bool flipY)
    {
        if (part.Children is null)
        {
            yield return new PlacedShape(part, box, turn, flipX, flipY);
            yield break;
        }
        // Groups within groups that each make theirs larger: no box gets beyond what can be drawn.
        const double most = 1e7;
        double sx = part.Inside.Width > 0 ? Math.Min(box.Width / part.Inside.Width, most) : 1, sy = part.Inside.Height > 0 ? Math.Min(box.Height / part.Inside.Height, most) : 1;
        var middle = box.Middle;
        double cos = Math.Cos(turn * Math.PI / 180), sin = Math.Sin(turn * Math.PI / 180);
        foreach (var child in part.Children)
        {
            // Where it is without a turn, then in the mirror, then turned around the middle of the group.
            var at = child.Box.Middle;
            double x = box.X + ((at.X - part.Inside.X) * sx) - middle.X, y = box.Y + ((at.Y - part.Inside.Y) * sy) - middle.Y;
            (x, y) = (flipX ? -x : x, flipY ? -y : y);
            var across = LiesAcross(child.Turn);
            var place = ShapeBox.Around(new Spot(Math.Clamp(middle.X + (x * cos) - (y * sin), -most, most), Math.Clamp(middle.Y + (x * sin) + (y * cos), -most, most)), Math.Min(child.Box.Width * (across ? sy : sx), most), Math.Min(child.Box.Height * (across ? sx : sy), most));
            foreach (var p in Placed(child, place, (flipX != flipY ? -child.Turn : child.Turn) + turn, child.FlipX != flipX, child.FlipY != flipY))
            {
                yield return p;
            }
        }
    }
}

/// <summary>A shape where it lies: its box before it is turned around its middle, and in which mirrors it is seen.</summary>
public sealed record PlacedShape(ShapePart Part, ShapeBox Box, double Turn, bool FlipX, bool FlipY);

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
        foreach (var d in drawings.Where(d => d.Kind is DrawingKind.Shape or DrawingKind.Other or DrawingKind.Picture && d.Index < anchors.Count))
        {
            reader._count = 0;
            if (Drawing.Content(anchors[d.Index]) is { } content && (d.Kind != DrawingKind.Picture || IsMore(content)) && (content.Name.LocalName == "graphicFrame" ? reader.Diagram(content) : reader.Read(content, null)) is { } shape && shape.In(new ShapeBox(0, 0, 100, 100)).All(p => p.Part.Fill is PictureFill || p.Part.FormIn(100, 100) is not null))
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
    private ShapePart? Diagram(XElement frame)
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
        var ext = Drawing.Child(Drawing.Child(frame, "xfrm"), "ext");
        // Its pictures belong to that part and not to this one.
        var inside = new ShapePicture(this, drawn.Target);
        var children = tree.Elements().Take(Most).Select(e => inside.Read(e, null)).OfType<ShapePart>().ToList();
        double width = Emu(ext, "cx"), height = Emu(ext, "cy");
        if (width <= 0 || height <= 0)
        {
            (width, height) = (children.Select(c => c.Box.X + c.Box.Width).DefaultIfEmpty(0).Max(), children.Select(c => c.Box.Y + c.Box.Height).DefaultIfEmpty(0).Max());
        }
        return children.Count == 0 ? null : new ShapePart { Children = children, Inside = new ShapeBox(0, 0, width, height), Box = new ShapeBox(0, 0, width, height) };
    }

    private ShapePicture(ShapePicture other, string part) => (_package, _part, _looks, _images) = (other._package, part, other._looks, other._images);

    private ShapePart? Read(XElement e, ShapeFill? group)
    {
        if (++_count > Most || e.Name.LocalName is not ("sp" or "cxnSp" or "pic" or "grpSp"))
        {
            return null;
        }
        var about = e.Descendants().FirstOrDefault(x => x.Name.LocalName == "cNvPr");
        if (ShapeLooks.Yes((string?)about?.Attribute("hidden")) && e.Parent?.Name.LocalName == "grpSp")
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
        var fill = _looks.FillOf(properties, style, group, Image);
        if (isGroup)
        {
            var children = e.Elements().SelectMany(x => x.Name.LocalName == "AlternateContent" ? (x.Elements().FirstOrDefault(y => y.Name.LocalName == "Choice") ?? x.Elements().FirstOrDefault())?.Elements() ?? [] : [x]).Select(x => Read(x, fill)).OfType<ShapePart>().ToList();
            return children.Count == 0 ? null : new ShapePart { Box = box, Turn = turn, FlipX = flipX, FlipY = flipY, Children = children, Inside = Box(place, "chOff", "chExt") is { Width: >= 1, Height: >= 1 } inside ? inside : box };
        }
        var preset = Child(properties, "prstGeom");
        var custom = Child(properties, "custGeom");
        var handles = (Child(preset, "avLst")?.Elements() ?? []).Take(100).Select(g => ((string?)g.Attribute("name") ?? "", ShapeGeometry.Plain((string?)g.Attribute("fmla")))).Where(g => g.Item2 is not null).Select(g => (g.Item1, g.Item2!.Value)).ToList();
        if (e.Name.LocalName == "pic")
        {
            fill = _looks.FillOf(new XElement("p", Child(e, "blipFill")), null, null, Image);
        }
        var text = _looks.TextOf(Child(e, "txBody"), style);
        var textPlace = Child(e, "txXfrm");
        return new ShapePart
        {
            Box = box, Turn = turn, FlipX = flipX, FlipY = flipY, Preset = custom is not null ? "" : (string?)preset?.Attribute("prst") ?? "rect", Handles = handles, Custom = custom, Fill = e.Name.LocalName == "cxnSp" ? null : fill, Line = _looks.LineOf(properties, style), Shadow = _looks.ShadowOf(properties, style), Text = text,
            TextBox = textPlace is null ? null : (Box(textPlace, "off", "ext"), Emu(textPlace, "rot") / 60_000 % 360), Cell = (string?)e.Attribute("textlink") is { Length: > 0 } cell ? cell : null,
        };
    }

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
