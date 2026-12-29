// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Matrix.Sheets.Charts;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Shapes;

/// <summary>The diagrams that are made of a list of words.</summary>
public enum DiagramKind { List, Process, Tree, Cycle, Pyramid }

/// <summary>How a diagram is coloured.</summary>
public enum DiagramColors { One, Many, Light }

/// <summary>One line of the list a diagram is made of.</summary>
/// <param name="Level">0 for an item, 1 for what belongs to the one above it, and so on.</param>
/// <param name="Text">What stands there.</param>
public sealed record DiagramItem(int Level, string Text);

/// <summary>
/// The list of a diagram as it is typed: a line for each item, and hyphens before what belongs to the one above ("- ", "-- "). A line that is meant to begin with a hyphen itself gets an apostrophe before it,
/// as a number that is meant as text does in a cell. A new line within an item, which only another program can have made, is shown by a sign and goes back as a new line.
/// </summary>
public static class DiagramText
{
    /// <summary>The sign for a new line within an item.</summary>
    public const char Break = '↵';

    /// <summary>More items than this nobody could read in one picture.</summary>
    public const int MostItems = 120;

    public const int MostLevel = 6;

    public const int MostLetters = 20_000;

    public static List<DiagramItem> Read(string text)
    {
        var all = new List<DiagramItem>();
        foreach (var line in text.ReplaceLineEndings("\n").Split('\n'))
        {
            var rest = line.Trim();
            var level = 0;
            while (level < rest.Length && rest[level] == '-')
            {
                level++;
            }
            if (level > 0 && level < rest.Length && rest[level] == ' ')
            {
                rest = rest[level..].Trim();
            }
            else
            {
                level = 0;
            }
            if (rest.StartsWith('\''))
            {
                rest = rest[1..];
            }
            if (rest.Trim([' ', Break, '\t', (char)160]).Length > 0)
            {
                // Nothing can belong to an item that is not there.
                all.Add(new DiagramItem(Math.Min(Math.Min(level, MostLevel), all.Count == 0 ? 0 : all[^1].Level + 1), rest));
            }
        }
        return all;
    }

    public static string Write(IEnumerable<DiagramItem> items)
    {
        var all = new StringBuilder();
        foreach (var i in items)
        {
            if (all.Length > 0)
            {
                all.Append('\n');
            }
            if (i.Level > 0)
            {
                all.Append('-', i.Level).Append(' ');
            }
            var text = i.Text.Trim();
            var hyphens = text.TakeWhile(c => c == '-').Count();
            if (text.StartsWith('\'') || hyphens > 0 && hyphens < text.Length && text[hyphens] == ' ')
            {
                all.Append('\'');
            }
            all.Append(text);
        }
        return all.ToString();
    }

    internal static bool IsSound(IReadOnlyList<DiagramItem> items) => items.Count is > 0 and <= MostItems && items.Sum(i => (long)i.Text.Length) <= MostLetters && items[0].Level == 0 && items.All(i => i.Level is >= 0 and <= MostLevel && i.Text.Trim().Length > 0);
}

/// <summary>What a diagram is: which kind, how it looks, and the size of its letters.</summary>
/// <param name="Size">In points; 0 when they are as large as fits.</param>
public sealed record DiagramForm(DiagramKind Kind, DiagramColors Colors = DiagramColors.One, int Size = 0)
{
    internal bool IsSound => Enum.IsDefined(Kind) && Enum.IsDefined(Colors) && Size is 0 or (>= 8 and <= 72);
}

/// <summary>
/// Diagrams of words: a list, steps one after the other, who is under whom. In the file a diagram is a plain group of shapes, so every program shows it alike and nothing can be lost;
/// that it is a diagram, and which shape has which words, stands in the names of its shapes, which every program keeps. The list is read from the shapes themselves: what another program
/// has written on them since is in it.
/// </summary>
internal static class Diagram
{
    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/drawingml/2006/main";

    private const string GroupName = "MatrixDiagram:";
    private const string PartName = "Matrix";

    public static bool IsOne(string name) => FormOf(name) is not null;

    /// <summary>The size of the letters is said twice: the one that was asked for (0: as fits), and the one they were made with, which tells apart what somebody has changed by hand since.</summary>
    private static string NameOf(DiagramForm form, int letters, int number) => string.Create(CultureInfo.InvariantCulture, $"{GroupName}{form.Kind}:{form.Colors}:{form.Size}-{letters}:{number}");

    /// <summary>What the copy of a diagram is called; null when it is none.</summary>
    public static string? NameOfCopy(string name, int number) => FormOf(name) is { } form ? NameOf(form, LettersOf(name), number) : null;

    /// <summary>The size the letters were made with; 0 when the name does not say it.</summary>
    private static int LettersOf(string name) => name.Split(':') is [_, _, _, var size, ..] && size.Split('-') is [_, var made] && int.TryParse(made, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n is > 0 and <= 200 ? n : 0;

    public static DiagramForm? FormOf(string name)
    {
        if (!name.StartsWith(GroupName, StringComparison.Ordinal) || name[GroupName.Length..].Split(':') is not [var kind, var colors, var size, ..])
        {
            return null;
        }
        return Enum.TryParse<DiagramKind>(kind, out var k) && Enum.TryParse<DiagramColors>(colors, out var c) && int.TryParse(size.Split('-')[0], NumberStyles.None, CultureInfo.InvariantCulture, out var s) && new DiagramForm(k, c, s) is { IsSound: true } form ? form : null;
    }

    private static XElement? Child(XElement? e, string name) => Drawing.Child(e, name);

    private static string NameIn(XElement shape) => (string?)shape.Descendants().FirstOrDefault(e => e.Name.LocalName == "cNvPr")?.Attribute("name") ?? "";

    private static IEnumerable<XElement> Parts(XElement group) => group.Elements().Where(e => e.Name.LocalName is not ("nvGrpSpPr" or "grpSpPr" or "extLst"));

    // ---- Out of the file ----

    /// <summary>The list and the form of a diagram; null when it is none, or when something has been put into it that this program has not made: laid out anew, that would be lost.</summary>
    public static (DiagramForm Form, List<DiagramItem> Items)? Read(XElement group)
    {
        if (group.Name.LocalName != "grpSp" || FormOf(NameIn(group)) is not { } form)
        {
            return null;
        }
        var items = new SortedDictionary<int[], XElement>(Comparer<int[]>.Create(Compare));
        foreach (var part in Parts(group))
        {
            var words = NameIn(part).Split(':');
            if (words is not [PartName + "Item" or PartName + "Step" or PartName + "Line", { Length: > 0 and < 200 } path] || part.Name.LocalName is not ("sp" or "cxnSp") || PathOf(path) is not { } numbers)
            {
                return null;
            }
            if (words[0] == PartName + "Item" && (part.Name.LocalName != "sp" || !items.TryAdd(numbers, part)))
            {
                return null;
            }
            if (words[0] != PartName + "Item" && Child(part, "txBody")?.Elements().Any(p => p.Name.LocalName == "p" && TextOf(p).Length > 0) == true)
            {
                // Somebody has written on an arrow or a layer: the list has no place for that, and laid out anew it would be lost.
                return null;
            }
        }
        var all = new List<DiagramItem>();
        foreach (var (path, part) in items)
        {
            var lines = new List<DiagramItem>();
            foreach (var p in Child(part, "txBody")?.Elements().Where(e => e.Name.LocalName == "p") ?? [])
            {
                var text = TextOf(p);
                var level = int.TryParse((string?)Child(p, "pPr")?.Attribute("lvl"), NumberStyles.None, CultureInfo.InvariantCulture, out var l) ? Math.Min(l, DiagramText.MostLevel) : 0;
                if (lines.Count > 0 && level == 0)
                {
                    // A paragraph more on the same level belongs to the words before it.
                    lines[^1] = lines[^1] with { Text = lines[^1].Text + DiagramText.Break + text };
                }
                else if (text.Length > 0 || lines.Count == 0)
                {
                    lines.Add(new DiagramItem(lines.Count == 0 ? 0 : level, text));
                }
            }
            if (lines.Count == 0 || lines[0].Text.Trim(DiagramText.Break, ' ').Length == 0)
            {
                // Somebody has emptied it in another program: then it is not in the list any more, unless something still belongs to it.
                if (lines.Count <= 1 && !items.Keys.Any(k => k.Length > path.Length && k.AsSpan(0, path.Length).SequenceEqual(path)))
                {
                    continue;
                }
                lines = [new DiagramItem(0, "…"), .. lines.Skip(1)];
            }
            var under = form.Kind == DiagramKind.Tree ? Math.Min(path.Length - 1, all.Count == 0 ? 0 : all[^1].Level + 1) : 0;
            all.AddRange(lines.Select(i => i with { Level = Math.Min(i.Level + under, DiagramText.MostLevel) }));
        }
        if (form.Size == 0 && LettersOf(NameIn(group)) is > 0 and var made && items.Values.Select(FirstSize).Distinct().ToList() is [> 0 and var now] && now != made * 100 && now % 100 == 0 && form with { Size = now / 100 } is { IsSound: true } sized)
        {
            // All letters have been given one other size since: that is the one that is wanted.
            form = sized;
        }
        return DiagramText.IsSound(all) ? (form, all) : null;
    }

    private static int FirstSize(XElement item) => int.TryParse((string?)item.Descendants().FirstOrDefault(e => e.Name.LocalName == "rPr" && e.Parent?.Name.LocalName is "r" or "fld")?.Attribute("sz"), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0;

    /// <summary>The words of a paragraph, as they stand in the list.</summary>
    private static string TextOf(XElement paragraph) => string.Concat(paragraph.Elements().Select(r => r.Name.LocalName switch { "r" or "fld" => Child(r, "t")?.Value ?? "", "br" => DiagramText.Break.ToString(), _ => "" })).Trim();

    private static int[]? PathOf(string path)
    {
        var all = path.Split('.').Select(p => int.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : 0).ToArray();
        return all.All(n => n > 0) ? all : null;
    }

    private static int Compare(int[]? a, int[]? b)
    {
        for (var i = 0; i < Math.Min(a!.Length, b!.Length); i++)
        {
            if (a[i] != b[i])
            {
                return a[i].CompareTo(b[i]);
            }
        }
        return a.Length.CompareTo(b.Length);
    }

    // ---- Into the file ----

    /// <summary>What a diagram needs to know of the workbook.</summary>
    /// <param name="Colors">The colours of the workbook, to see which letters can be read on them.</param>
    /// <param name="Language">Of the words, for the spelling in other programs.</param>
    internal sealed record Settings(Palette Colors, string Language);

    /// <summary>Makes the group of a diagram, or lays out one anew that there is.</summary>
    /// <param name="xdr">The words for drawings in the file.</param>
    /// <param name="a">The words for what is drawn.</param>
    /// <param name="old">The group as it is; null for a new one.</param>
    /// <param name="number">A free number; the shapes get this one and those after it.</param>
    /// <param name="form">The form of the diagram.</param>
    /// <param name="items">Its list.</param>
    /// <param name="corner">Where it begins, in EMU.</param>
    /// <param name="room">How much room it has, in EMU.</param>
    /// <param name="settings">What it needs to know of the workbook.</param>
    /// <returns>The group, and the box it fills: larger than the room when the words need it.</returns>
    public static (XElement Group, ShapeBox Box) Make(XNamespace xdr, XNamespace a, XElement? old, int number, DiagramForm form, IReadOnlyList<DiagramItem> items, (double X, double Y) corner, (double X, double Y) room, Settings settings)
    {
        const double Point = 12_700;
        var plan = DiagramLayout.Of(form.Kind, items, room.X / Point, room.Y / Point, form.Size);
        var next = number;
        var before = old is null ? [] : Known(xdr, a, old, settings);
        var had = Match(items, before, form);
        var made = new Dictionary<string, (int Id, ShapeBox Box)>();
        var shapes = new List<XElement>();
        double left = plan.Pieces.Where(p => p.Role != "Line").Min(p => p.Box.X), top = plan.Pieces.Where(p => p.Role != "Line").Min(p => p.Box.Y);
        ShapeBox Whole(ShapeBox b) => new(Math.Round(corner.X + ((b.X - left) * Point)), Math.Round(corner.Y + ((b.Y - top) * Point)), Math.Round(b.Width * Point), Math.Round(b.Height * Point));
        var lines = new List<(int At, DiagramPiece Piece)>();
        foreach (var piece in plan.Pieces)
        {
            if (piece.Role == "Line")
            {
                // Its ends are known only when the shapes are there.
                lines.Add((shapes.Count, piece));
                continue;
            }
            var box = Whole(piece.Box);
            var (model, isIt) = piece.Role == "Item" ? had.GetValueOrDefault(piece.Path) : Beside(before, piece);
            // The same box keeps its number: lines from outside are tied to it by that.
            var id = isIt && ShapePicture.AboutOf(model!.Now).Id is > 0 and var own ? own : next++;
            var shape = Shape(xdr, a, piece, box, id, form, plan.Size, settings);
            if (model is not null)
            {
                Keep(shape, model, isIt);
            }
            if (piece.Role == "Item")
            {
                made[piece.Path] = (id, box);
            }
            shapes.Add(shape);
        }
        var wires = new List<XElement>();
        foreach (var (_, piece) in lines)
        {
            var ((from, fromBox), (to, toBox)) = (made[piece.Ends.From], made[piece.Ends.To]);
            TieSpot Of(ShapeBox b, int site) => new PlacedShape(new ShapePart { Preset = "rect" }, b, 0, false, false).Sites[site];
            var (model, isIt) = Beside(before, piece);
            var kind = model is null ? piece.Kind : KindNow(model, piece.Kind);
            var lie = LineRoute.Between(kind, Of(fromBox, piece.Ends.Begin), Of(toBox, piece.Ends.End), fromBox, toBox);
            var wire = ShapeEdit.Make(xdr, kind, isIt && ShapePicture.AboutOf(model!.Now).Id is > 0 and var own ? own : next++, PartName + "Line:" + piece.Path, new ShapePose(lie.Turn, lie.FlipX, lie.FlipY, (lie.Seen.X, lie.Seen.Y), (lie.Seen.Width, lie.Seen.Height)), "", settings.Language);
            ShapeEdit.SetKind(wire, lie.Kind, lie.Handles);
            ShapeEdit.SetTies(wire, new ShapeTie(from, piece.Ends.Begin), new ShapeTie(to, piece.Ends.End));
            Child(wire, "spPr")!.Add(Wire(a));
            wire = Words(wire, a);
            if (model is not null)
            {
                KeepPaint(Child(wire, "spPr")!, Child(model.Now, "spPr"), Child(model.Usual, "spPr"));
            }
            wires.Add(wire);
        }
        // The lines first: the boxes stand before them.
        shapes.InsertRange(0, wires);
        var all = plan.Pieces.Where(p => p.Role != "Line").Select(p => Whole(ShapePart.Lying(p.Turn, p.Box))).ToList();
        double x = all.Min(b => b.X), y = all.Min(b => b.Y), right = all.Max(b => b.X + b.Width), bottom = all.Max(b => b.Y + b.Height);
        var whole = new ShapeBox(x, y, right - x, bottom - y);
        XElement Pair(string name, string u, string v, double m, double n) => new(a + name, new XAttribute(u, ((long)m).ToString(CultureInfo.InvariantCulture)), new XAttribute(v, ((long)n).ToString(CultureInfo.InvariantCulture)));
        var place = new XElement(a + "xfrm", Pair("off", "x", "y", x, y), Pair("ext", "cx", "cy", right - x, bottom - y), Pair("chOff", "x", "y", x, y), Pair("chExt", "cx", "cy", right - x, bottom - y));
        if (old is null)
        {
            var group = new XElement(xdr + "grpSp", new XElement(xdr + "nvGrpSpPr", new XElement(xdr + "cNvPr", new XAttribute("id", next), new XAttribute("name", NameOf(form, (int)plan.Size, next))), new XElement(xdr + "cNvGrpSpPr")), new XElement(xdr + "grpSpPr", place), shapes);
            return (group, whole);
        }
        foreach (var part in Parts(old).ToList())
        {
            part.Remove();
        }
        var about = old.Descendants().First(e => e.Name.LocalName == "cNvPr");
        about.SetAttributeValue("name", NameOf(form, (int)plan.Size, NameIn(old).Split(':') is [.., var last] && int.TryParse(last, NumberStyles.None, CultureInfo.InvariantCulture, out var no) ? no : next));
        var properties = Child(old, "grpSpPr")!;
        if (Child(properties, "xfrm") is { } frame)
        {
            // Turned and mirrored it stays.
            frame.ReplaceNodes(place.Elements());
        }
        else
        {
            properties.AddFirst(place);
        }
        properties.AddAfterSelf(shapes);
        return (old, whole);
    }

    private static XElement Ink(XNamespace a, string scheme, int mod = 0, int off = 0) =>
        new(a + "solidFill", new XElement(a + "schemeClr", new XAttribute("val", scheme), mod > 0 ? new XElement(a + "lumMod", new XAttribute("val", mod)) : null, off > 0 ? new XElement(a + "lumOff", new XAttribute("val", off)) : null));

    /// <summary>In the words of the file for what is drawn: strict files have others.</summary>
    private static XElement Words(XElement shape, XNamespace a)
    {
        foreach (var e in shape.DescendantsAndSelf().Where(e => e.Name.Namespace == Main))
        {
            e.Name = a + e.Name.LocalName;
        }
        return shape;
    }

    /// <summary>The colour of a shape and of the letters on it, as the theme names them. The letters can always be read: what is too light for white ones is made darker first.</summary>
    private static (string Scheme, int Mod, string Letters) Colour(DiagramForm form, int index, Palette colors)
    {
        if (form.Colors == DiagramColors.Light)
        {
            return ("lt1", 0, "dk1");
        }
        var number = form.Colors == DiagramColors.Many ? index % 6 : 0;
        var plain = colors.Theme(4 + number);
        Rgb white = colors.Theme(0), black = colors.Theme(1);
        var reader = new ChartColors(colors);
        foreach (var mod in new[] { 0, 75_000, 60_000, 50_000 })
        {
            var now = reader.ColorIn(Ink(Main, "accent" + (number + 1), mod)).Value ?? plain;
            if (Contrast(now, white) >= 4.5)
            {
                return ("accent" + (number + 1), mod, "lt1");
            }
        }
        return ("accent" + (number + 1), 0, Contrast(plain, black) >= Contrast(plain, white) ? "dk1" : "lt1");
    }

    internal static double Contrast(Rgb a, Rgb b)
    {
        static double Light(Rgb c)
        {
            static double Of(int v) => v / 255.0 is var s && s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
            return (0.2126 * Of(c.R)) + (0.7152 * Of(c.G)) + (0.0722 * Of(c.B));
        }
        double x = Light(a), y = Light(b);
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    private static XElement Wire(XNamespace a) => new(a + "ln", new XAttribute("w", 19_050), Ink(a, "tx1", 65_000, 35_000));

    /// <summary>A shape of a diagram as the program makes it by itself.</summary>
    private static XElement Shape(XNamespace xdr, XNamespace a, DiagramPiece piece, ShapeBox box, int id, DiagramForm form, double size, Settings settings)
    {
        var shape = Words(ShapeEdit.Make(xdr, piece.Kind, id, PartName + piece.Role + ":" + piece.Path, new ShapePose(piece.Turn, false, false, (box.X, box.Y), (box.Width, box.Height)), "", settings.Language), a);
        if (piece.Turn != 0 && Child(Child(shape, "spPr"), "xfrm") is { } frame)
        {
            // In a group the box is that of the shape itself, however it is turned.
            Child(frame, "off")!.ReplaceAttributes(new XAttribute("x", (long)box.X), new XAttribute("y", (long)box.Y));
            Child(frame, "ext")!.ReplaceAttributes(new XAttribute("cx", (long)box.Width), new XAttribute("cy", (long)box.Height));
        }
        if (piece.Handles.Count > 0)
        {
            ShapeEdit.SetKind(shape, piece.Kind, piece.Handles);
        }
        Child(shape, "spPr")!.Add(Paint(a, piece, form, settings));
        var body = Child(shape, "txBody")!;
        if (piece.Role != "Item")
        {
            return shape;
        }
        var letters = form.Kind == DiagramKind.Pyramid ? "dk1" : Colour(form, piece.Color, settings.Colors).Letters;
        var about = Child(body, "bodyPr")!;
        about.ReplaceAttributes(new XAttribute("vertOverflow", "overflow"), new XAttribute("horzOverflow", "overflow"), new XAttribute("wrap", "square"), new XAttribute("lIns", (int)(DiagramLayout.Inset * 12_700)), new XAttribute("tIns", (int)(DiagramLayout.Inset * 0.6 * 12_700)), new XAttribute("rIns", (int)(DiagramLayout.Inset * 12_700)),
            new XAttribute("bIns", (int)(DiagramLayout.Inset * 0.6 * 12_700)), new XAttribute("rtlCol", 0), new XAttribute("anchor", "ctr"));
        body.Elements().Where(e => e.Name.LocalName == "p").Remove();
        for (var i = 0; i < piece.Words.Count; i++)
        {
            var own = i == 0 ? size : DiagramLayout.Smaller(size);
            var level = Math.Max(0, piece.Words[i].Level - piece.Words[0].Level);
            var indent = (int)(DiagramLayout.Indent(level, own) * 12_700);
            var look = new XElement(a + "rPr", new XAttribute("lang", settings.Language), new XAttribute("sz", (int)Math.Round(own * 100)), i == 0 && piece.Words.Count > 1 ? new XAttribute("b", 1) : null, Ink(a, letters));
            var p = new XElement(a + "p", new XElement(a + "pPr", i > 0 ? new XAttribute("marL", indent) : null, i > 0 ? new XAttribute("lvl", level) : null, i > 0 ? new XAttribute("indent", -(int)(own * 0.7 * 12_700)) : null, new XAttribute("algn", piece.AtLeft ? "l" : "ctr"),
                i > 0 ? new XElement(a + "buFont", new XAttribute("typeface", "Arial")) : null, i > 0 ? new XElement(a + "buChar", new XAttribute("char", "•")) : null));
            var parts = piece.Words[i].Text.Split(DiagramText.Break);
            for (var j = 0; j < parts.Length; j++)
            {
                if (j > 0)
                {
                    p.Add(new XElement(a + "br", new XElement(look)));
                }
                if (parts[j].Length > 0)
                {
                    p.Add(new XElement(a + "r", new XElement(look), new XElement(a + "t", parts[j])));
                }
            }
            body.Add(p);
        }
        return shape;
    }

    private static XElement[] Paint(XNamespace a, DiagramPiece piece, DiagramForm form, Settings settings)
    {
        var (scheme, mod, _) = Colour(form, piece.Color, settings.Colors);
        if (piece.Role == "Step")
        {
            // An arrow between two boxes, a layer beside its words: paler than what is written on.
            return form.Kind == DiagramKind.Pyramid ? [Ink(a, form.Colors == DiagramColors.Light ? "bg1" : scheme, form.Colors == DiagramColors.Light ? 85_000 : 60_000, form.Colors == DiagramColors.Light ? 0 : 40_000), Edge(a, "lt1", 9_525)] : [Ink(a, "tx1", 50_000, 50_000), NoEdge(a)];
        }
        if (form.Colors == DiagramColors.Light || form.Kind == DiagramKind.Pyramid)
        {
            return [Ink(a, "lt1"), Edge(a, form.Colors == DiagramColors.Light ? "dk1" : scheme, 19_050, form.Colors == DiagramColors.Light ? 0 : mod)];
        }
        return [Ink(a, scheme, mod), NoEdge(a)];
    }

    private static XElement Edge(XNamespace a, string scheme, int width, int mod = 0) => new(a + "ln", new XAttribute("w", width), Ink(a, scheme, mod));

    private static XElement NoEdge(XNamespace a) => new(a + "ln", new XElement(a + "noFill"));

    // ---- What stays when a diagram is laid out anew ----

    /// <summary>A shape of the diagram as it is, and as the program had made it by itself. Where the two differ, somebody has changed it, here or in another program: that stays, and the rest goes along with the new form.</summary>
    /// <param name="Role">"Item", "Step" or "Line".</param>
    /// <param name="Path">Where it is in the list.</param>
    /// <param name="Text">The first words on it.</param>
    private sealed record Model(string Role, string Path, string Text, XElement Now, XElement Usual);

    private static List<Model> Known(XNamespace xdr, XNamespace a, XElement group, Settings settings)
    {
        if (Read(group) is not var (form, items) || FormOf(NameIn(group)) is not { } made)
        {
            return [];
        }
        // The box it was laid out in; it may have been given another one since.
        var room = Child(Child(Child(group, "grpSpPr"), "xfrm"), "chExt");
        double Side(string name) => double.TryParse((string?)room?.Attribute(name), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v > 0 ? v / 12_700 : 300;
        double letters = LettersOf(NameIn(group)) is > 0 and var known ? known : FirstSize(Parts(group).FirstOrDefault(p => NameIn(p).StartsWith(PartName + "Item:", StringComparison.Ordinal)) ?? group) is > 0 and var first ? first / 100.0 : 18;
        var pieces = DiagramLayout.Of(form.Kind, items, Side("cx"), Side("cy"), letters).Pieces.GroupBy(p => (p.Role, p.Path)).ToDictionary(g => g.Key, g => g.First());
        var found = new List<Model>();
        foreach (var part in Parts(group))
        {
            if (NameIn(part).Split(':') is not [var role, var path] || !pieces.TryGetValue((role[PartName.Length..], path), out var piece))
            {
                continue;
            }
            var usual = piece.Role == "Line" ? new XElement(xdr + "cxnSp", new XElement(xdr + "spPr", Wire(a))) : Shape(xdr, a, piece, new ShapeBox(0, 0, 1, 1), 0, made, letters, settings);
            found.Add(new Model(piece.Role, path, Child(part, "txBody")?.Elements().FirstOrDefault(e => e.Name.LocalName == "p") is { } p ? TextOf(p) : "", part, usual));
        }
        return found;
    }

    /// <summary>Which box there was becomes which one now: the one with the same words, then the one in the same place. A new one looks like the one before it, but is not the same.</summary>
    private static Dictionary<string, (Model Model, bool IsIt)> Match(IReadOnlyList<DiagramItem> items, List<Model> before, DiagramForm form)
    {
        var plan = DiagramLayout.Paths(form.Kind, items);
        var found = new Dictionary<string, (Model Model, bool IsIt)>();
        var left = before.Where(m => m.Role == "Item").ToList();
        foreach (var (path, text) in plan)
        {
            if ((left.Find(m => m.Text == text && m.Path == path) ?? left.Find(m => m.Text == text)) is { } same)
            {
                found[path] = (same, true);
                left.Remove(same);
            }
        }
        Model? last = null;
        foreach (var (path, _) in plan)
        {
            if (!found.ContainsKey(path))
            {
                if (left.Find(m => m.Path == path) is { } there)
                {
                    found[path] = (there, true);
                    left.Remove(there);
                }
                else if (last is not null)
                {
                    found[path] = (last, false);
                }
            }
            last = found.TryGetValue(path, out var now) ? now.Model : last;
        }
        return found;
    }

    /// <summary>The arrow or the line in the same place; a new one looks like the others.</summary>
    private static (Model? Model, bool IsIt) Beside(List<Model> before, DiagramPiece piece) =>
        before.Find(m => m.Role == piece.Role && m.Path == piece.Path) is { } same ? (same, true) : (before.FindLast(m => m.Role == piece.Role), false);

    /// <summary>Gives a new shape what somebody has changed about the one that stood for it.</summary>
    /// <param name="shape">The new one, as the program makes it.</param>
    /// <param name="model">The one there was.</param>
    /// <param name="isIt">It is the same item, not only one beside it.</param>
    private static void Keep(XElement shape, Model model, bool isIt)
    {
        var (now, usual) = (model.Now, model.Usual);
        KeepForm(shape, now, usual);
        KeepPaint(Child(shape, "spPr")!, Child(now, "spPr"), Child(usual, "spPr"));
        if (isIt)
        {
            var (about, was) = (shape.Descendants().First(e => e.Name.LocalName == "cNvPr"), now.Descendants().First(e => e.Name.LocalName == "cNvPr"));
            foreach (var word in was.Attributes().Where(x => x.Name.LocalName is "descr" or "title" or "hidden"))
            {
                about.SetAttributeValue(word.Name, word.Value);
            }
            about.Add(was.Elements().Select(e => new XElement(e)));
            if ((string?)now.Attribute("macro") is { Length: > 0 } macro)
            {
                shape.SetAttributeValue("macro", macro);
            }
            if ((string?)now.Attribute("textlink") is { Length: > 0 } cell && Child(shape, "txBody")?.Elements().FirstOrDefault(e => e.Name.LocalName == "p") is { } first && TextOf(first) == model.Text)
            {
                // Its words come from a cell, as long as nobody has written others into the list.
                shape.SetAttributeValue("textlink", cell);
            }
        }
        if (Child(shape, "txBody") is not { } body || Child(now, "txBody") is not { } old || Child(usual, "txBody") is not { } plain)
        {
            return;
        }
        if (Child(body, "bodyPr") is { } frame)
        {
            foreach (var x in Child(old, "bodyPr")?.Attributes().Where(x => !x.IsNamespaceDeclaration && x.Value != (string?)Child(plain, "bodyPr")?.Attribute(x.Name)).ToList() ?? [])
            {
                frame.SetAttributeValue(x.Name, x.Value);
            }
        }
        List<XElement> Lines(XElement b) => [.. b.Elements().Where(e => e.Name.LocalName == "p")];
        var (all, usually) = (Lines(old), Lines(plain));
        var taken = new HashSet<XElement>();
        var lines = Lines(body);
        for (var i = 0; i < lines.Count && all.Count > 0; i++)
        {
            // The line that says the same, or the one in the same place.
            var text = TextOf(lines[i]);
            var from = all.Find(p => !taken.Contains(p) && TextOf(p) == text) ?? all[Math.Min(i, all.Count - 1)];
            taken.Add(from);
            var at = all.IndexOf(from);
            KeepLine(lines[i], from, usually[Math.Min(at, usually.Count - 1)], isIt && TextOf(from) == text);
        }
    }

    private static void KeepLine(XElement line, XElement now, XElement usual, bool isSame)
    {
        XElement? Look(XElement p) => Child(p.Elements().FirstOrDefault(e => e.Name.LocalName is "r" or "fld"), "rPr");
        if (Look(line) is not { } made)
        {
            return;
        }
        if (Child(line, "pPr") is { } about && Child(now, "pPr") is { } was)
        {
            if ((string?)was.Attribute("algn") is var side && (side ?? "l") != ((string?)Child(usual, "pPr")?.Attribute("algn") ?? "l"))
            {
                about.SetAttributeValue("algn", side ?? "l");
            }
            about.AddFirst(was.Elements().Where(e => e.Name.LocalName is "lnSpc" or "spcBef" or "spcAft").Select(e => new XElement(e)));
        }
        // What was meant for these letters, with what somebody has changed about them since.
        XElement Mixed(XElement? look)
        {
            if (look is null || Look(usual) is not { } plain)
            {
                return new XElement(made);
            }
            var mixed = new XElement(look);
            foreach (var name in new[] { "sz", "b", "lang" })
            {
                if (((string?)look.Attribute(name) is "0" or null ? null : (string?)look.Attribute(name)) == (string?)plain.Attribute(name))
                {
                    mixed.SetAttributeValue(name, (string?)made.Attribute(name));
                }
            }
            if (Say(FillOf(look)) == Say(FillOf(plain)) || FillOf(look) is null)
            {
                SetFill(mixed, FillOf(made), "ln");
            }
            return mixed;
        }
        if (isSame)
        {
            var runs = now.Elements().Where(e => e.Name.LocalName is "r" or "br" or "fld").Select(e => new XElement(e)).ToList();
            foreach (var run in runs)
            {
                var look = Child(run, "rPr");
                var mixed = Mixed(look);
                if (look is null)
                {
                    run.AddFirst(mixed);
                }
                else
                {
                    look.ReplaceWith(mixed);
                }
            }
            line.Elements().Where(e => e.Name.LocalName is "r" or "br" or "fld").Remove();
            if (Child(line, "pPr") is { } before)
            {
                before.AddAfterSelf(runs);
            }
            else
            {
                line.AddFirst(runs);
            }
            return;
        }
        foreach (var look in line.Elements().Select(e => Child(e, "rPr")).OfType<XElement>().ToList())
        {
            var mixed = Mixed(Look(now));
            // Where a word led to is no business of the one that stands there now.
            mixed.Elements().Where(e => e.Name.LocalName is "hlinkClick" or "hlinkMouseOver").Remove();
            look.ReplaceWith(mixed);
        }
    }

    // ---- Filling and lines ----

    private static XElement? FillOf(XElement? e) => e?.Elements().FirstOrDefault(x => x.Name.LocalName is "noFill" or "solidFill" or "gradFill" or "blipFill" or "pattFill" or "grpFill");

    /// <summary>What a description says, whatever order its words are in, to compare two of them.</summary>
    private static string Say(XElement? e) => e is null ? "" : $"{e.Name.LocalName}({string.Join(',', e.Attributes().Where(x => !x.IsNamespaceDeclaration).Select(x => x.Name.LocalName + "=" + x.Value).Order(StringComparer.Ordinal))}{string.Concat(e.Elements().Where(x => x.Name.LocalName != "extLst").Select(Say))})";

    /// <summary>Puts a filling in the place of the one there is; without one, before everything but what is named.</summary>
    private static void SetFill(XElement e, XElement? fill, string before)
    {
        if (FillOf(e) is { } old)
        {
            old.ReplaceWith(fill is null ? null : new XElement(fill));
        }
        else if (fill is not null && Child(e, before) is { } edge)
        {
            edge.AddAfterSelf(new XElement(fill));
        }
        else if (fill is not null)
        {
            e.AddFirst(new XElement(fill));
        }
    }

    /// <summary>A line that somebody has made straight, or curved, stays so.</summary>
    private static string KindNow(Model model, string kind)
    {
        static string? Of(string? preset) => preset switch
        {
            { } p when p.StartsWith("bent", StringComparison.Ordinal) => "bentConnector3",
            { } p when p.StartsWith("curved", StringComparison.Ordinal) => "curvedConnector3",
            "line" or "straightConnector1" => "straightConnector1",
            _ => null,
        };
        return Of((string?)Child(Child(model.Now, "spPr"), "prstGeom")?.Attribute("prst")) is { } now && now != Of(kind) ? now : kind;
    }

    /// <summary>Another shape, or another one of the looks a gallery offers: those stand in the style, and the shape itself then says nothing about its filling and its edge.</summary>
    private static void KeepForm(XElement shape, XElement now, XElement usual)
    {
        static XElement? FormOf(XElement x) => Child(x, "spPr")?.Elements().FirstOrDefault(e => e.Name.LocalName is "prstGeom" or "custGeom");
        if (FormOf(now) is { } form && FormOf(usual) is { } plain && (form.Name.LocalName != plain.Name.LocalName || (string?)form.Attribute("prst") != (string?)plain.Attribute("prst")) && FormOf(shape) is { } made)
        {
            made.ReplaceWith(new XElement(form));
        }
        if (Child(now, "style") is not { } style || Child(usual, "style") is not { } known || Child(shape, "style") is not { } own || Say(style) == Say(known))
        {
            return;
        }
        own.ReplaceWith(new XElement(style));
        if (FillOf(Child(now, "spPr")) is null)
        {
            FillOf(Child(shape, "spPr"))?.Remove();
        }
        if (Child(Child(now, "spPr"), "ln") is null)
        {
            Child(Child(shape, "spPr"), "ln")?.Remove();
        }
    }

    private static void KeepPaint(XElement shape, XElement? now, XElement? usual)
    {
        if (now is null || usual is null)
        {
            return;
        }
        if (Say(FillOf(now)) != Say(FillOf(usual)) && FillOf(now) is { } fill)
        {
            if (FillOf(shape) is { } made)
            {
                made.ReplaceWith(new XElement(fill));
            }
            else
            {
                shape.Elements().First(e => e.Name.LocalName is "prstGeom" or "custGeom").AddAfterSelf(new XElement(fill));
            }
        }
        if (Child(now, "ln") is { } line && Child(usual, "ln") is { } plain && Child(shape, "ln") is { } edge)
        {
            var mixed = new XElement(line);
            if (Say(FillOf(line)) == Say(FillOf(plain)) || FillOf(line) is null)
            {
                SetFill(mixed, FillOf(edge), "none");
            }
            if (((string?)line.Attribute("w") ?? "9525") == ((string?)plain.Attribute("w") ?? "9525"))
            {
                mixed.SetAttributeValue("w", (string?)edge.Attribute("w"));
            }
            edge.ReplaceWith(mixed);
        }
        if (now.Elements().Where(e => e.Name.LocalName is "effectLst" or "effectDag" or "scene3d" or "sp3d" && e.HasElements).Select(e => new XElement(e)).ToList() is { Count: > 0 } more)
        {
            Child(shape, "ln")?.AddAfterSelf(more);
        }
    }

    // ---- Of another program ----

    /// <summary>The words of a diagram Excel has made ("SmartArt"), as a list; empty when they cannot be read. Such a diagram itself is never touched.</summary>
    public static List<DiagramItem> WordsOf(XElement data)
    {
        XElement? List(string name) => data.Elements().FirstOrDefault(e => e.Name.LocalName == name);
        var texts = new Dictionary<string, string>();
        string? root = null;
        foreach (var pt in List("ptLst")?.Elements().Take(10_000) ?? [])
        {
            if ((string?)pt.Attribute("modelId") is not { } id)
            {
                continue;
            }
            switch ((string?)pt.Attribute("type"))
            {
                case "doc": root = id; break;
                case null or "node" or "asst":
                    texts[id] = string.Join(DiagramText.Break, Child(pt, "t")?.Elements().Where(e => e.Name.LocalName == "p").Select(p => string.Concat(p.Descendants().Where(e => e.Name.LocalName == "t").Select(e => e.Value))) ?? []).Trim();
                    break;
            }
        }
        var children = new Dictionary<string, List<(int Order, string Id)>>();
        foreach (var c in List("cxnLst")?.Elements().Take(20_000) ?? [])
        {
            if ((string?)c.Attribute("type") is null or "parOf" && (string?)c.Attribute("srcId") is { } from && (string?)c.Attribute("destId") is { } to)
            {
                (children.TryGetValue(from, out var list) ? list : children[from] = []).Add((int.TryParse((string?)c.Attribute("srcOrd"), out var o) ? o : 0, to));
            }
        }
        var all = new List<DiagramItem>();
        var seen = new HashSet<string>();
        void Add(string id, int level, int deep = 0)
        {
            if (all.Count > DiagramText.MostItems || deep > 200 || !seen.Add(id))
            {
                return;
            }
            var text = texts.GetValueOrDefault(id, "");
            if (text.Length > 0)
            {
                all.Add(new DiagramItem(Math.Min(Math.Min(level, DiagramText.MostLevel), all.Count == 0 ? 0 : all[^1].Level + 1), text));
            }
            foreach (var (_, child) in children.GetValueOrDefault(id, []).OrderBy(c => c.Order))
            {
                Add(child, text.Length > 0 ? level + 1 : level, deep + 1);
            }
        }
        if (root is not null)
        {
            seen.Add(root);
            foreach (var (_, child) in children.GetValueOrDefault(root, []).OrderBy(c => c.Order))
            {
                Add(child, 0);
            }
        }
        return all;
    }
}
