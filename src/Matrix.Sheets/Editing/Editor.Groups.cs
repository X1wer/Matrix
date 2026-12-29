// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Files;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Matrix.Sheets.Shapes;

namespace Matrix.Sheets.Editing;

/// <summary>
/// Shapes that are put together and taken apart. Nothing moves and nothing gets another size by it: each shape is written down where it is seen, turned and mirrored as it is,
/// in the measure of the group or of the sheet (compared with what Excel writes, see "groups" in <c>drawings.ps1</c>).
/// </summary>
public sealed partial class Editor
{
    /// <summary>More than this nobody puts together by hand.</summary>
    private const int MostTogether = 2000;

    /// <summary>Groups within groups; no file may hold elements some hundreds deep, and nobody makes such a thing by hand.</summary>
    private const int MostLevels = 40;

    private static int Levels(XElement content) => content.DescendantsAndSelf().Where(e => e.Name.LocalName == "grpSp").Select(e => e.AncestorsAndSelf().TakeWhile(x => x != content.Parent).Count(x => x.Name.LocalName == "grpSp")).DefaultIfEmpty(0).Max();

    /// <summary>Why something cannot be part of a group; null when it can. The key of a text.</summary>
    public string? WhyNotGrouped(Sheet sheet, Drawing drawing) => WhyNotGrouped(sheet, [drawing])[0];

    /// <summary>The same for many of them, in their order: what the sheet holds is read only once.</summary>
    public IReadOnlyList<string?> WhyNotGrouped(Sheet sheet, IReadOnlyList<Drawing> drawings)
    {
        var anchors = Book.Package is { } package && DrawingPart(sheet, package) is { } part && package.Xml(part) is { } root ? Drawing.Anchors(root).ToList() : [];
        return [.. drawings.Select(d => WhyNot(d, anchors))];
    }

    private static string? WhyNot(Drawing drawing, List<XElement> anchors) => drawing switch
    {
        { Button: not null } => "group.not.button",
        { Macro: not null } => "group.not.macro",
        { Link: not null } => "group.not.link",
        { Kind: DrawingKind.Chart } => "group.not.chart",
        { Kind: DrawingKind.Slicer } => "group.not.slicer",
        { Kind: DrawingKind.Other } or { CanChange: false } => "group.not.other",
        _ when anchors.ElementAtOrDefault(drawing.Index) is { } lying && Drawing.Content(lying) is { } deep && Levels(deep) > MostLevels => "group.not.deep",
        _ => anchors.ElementAtOrDefault(drawing.Index) is not { } anchor || Drawing.Content(anchor) is not { } content || content.Parent != anchor || anchor.Parent?.Name.LocalName == "Choice" || content.Descendants().Any(e => e.Name.LocalName.EndsWith("Locks", StringComparison.Ordinal) && (string?)e.Attribute("noGrp") is "1" or "true") ? "group.not.other" : null,
    };

    private XElement? AnchorOf(Sheet sheet, Drawing drawing) => Book.Package is { } package && DrawingPart(sheet, package) is { } part && package.Xml(part) is { } root ? Drawing.Anchors(root).ElementAtOrDefault(drawing.Index) : null;

    /// <summary>Makes one thing of several that lie on a sheet; it lies where the highest of them was.</summary>
    /// <returns>Which one it is among the drawings of the sheet.</returns>
    public int GroupShapes(Sheet sheet, IReadOnlyList<Drawing> drawings)
    {
        CheckObjects(sheet);
        var all = drawings.DistinctBy(d => d.Index).OrderBy(d => d.Index).ToList();
        if (all.Count < 2 || all.Count > MostTogether)
        {
            throw new EditRefusedException("refused.groupFew");
        }
        if (all.Zip(WhyNotGrouped(sheet, all), (d, why) => (Why: why, d.Name)).FirstOrDefault(x => x.Why is not null) is { Why: { } why, Name: var called })
        {
            throw new EditRefusedException($"refused.{why}", called);
        }
        if (all.DistinctBy(d => d.Prints).Count() > 1)
        {
            throw new EditRefusedException("refused.groupPrints");
        }
        var boxes = Room.BoxesOf(sheet, all);
        if (AnchorsOn(sheet) is var lying && all.Zip(boxes).FirstOrDefault(x => IsPressed(sheet, lying.ElementAtOrDefault(x.First.Index), x.First, x.Second)) is { First: { } flat })
        {
            throw new EditRefusedException("refused.group.not.hidden", flat.Name);
        }
        double left = boxes.Min(b => b.X), top = boxes.Min(b => b.Y), right = boxes.Max(b => b.X + b.Width), bottom = boxes.Max(b => b.Y + b.Height);
        var place = Room.PlaceOf(sheet, (left, top), (right - left, bottom - top));
        using var note = Note(sheet, [], () => Drawing.Of(sheet).CountBy(x => x.Name).ToDictionary() is var known && all.TrueForAll(d => d.Name.Length > 0 && known.GetValueOrDefault(d.Name) == 1) ? new GroupShapesStep([.. all.Select(d => d.Name)], "") : new SkippedStep("record.sameName"));
        var index = 0;
        Do("undo.groupShapes", sheet, Area.Of(place.From.Row, place.From.Col), () =>
        {
            var package = Book.Package!.Clone();
            var part = DrawingPart(sheet, package)!;
            var root = package.Xml(part)!;
            var anchors = Drawing.Anchors(root).ToList();
            var number = FreeNumber(root);
            var names = Drawing.All(sheet).Select(d => d.Name).ToHashSet();
            var n = root.Name.Namespace;
            var members = new List<XElement>();
            foreach (var (d, box) in all.Zip(boxes))
            {
                var content = Drawing.Content(anchors[d.Index])!;
                CarryNames(content);
                content.Remove();
                Settle(content, box);
                members.Add(content);
            }
            var a = members[0].Descendants().First(e => e.Name.LocalName == "xfrm").Elements().First().Name.Namespace;
            XElement Pair(string name, string x, string y, double u, double v) => new(a + name, new XAttribute(x, Whole(u)), new XAttribute(y, Whole(v)));
            var group = new XElement(n + "grpSp",
                new XElement(n + "nvGrpSpPr", new XElement(n + "cNvPr", new XAttribute("id", number), new XAttribute("name", FreeShapeName(names, 3, number))), new XElement(n + "cNvGrpSpPr")),
                new XElement(n + "grpSpPr", new XElement(a + "xfrm", Pair("off", "x", "y", left, top), Pair("ext", "cx", "cy", right - left, bottom - top), Pair("chOff", "x", "y", left, top), Pair("chExt", "cx", "cy", right - left, bottom - top))),
                members);
            // What a line in it is tied to outside would have to pull the group about: it lets go there.
            var inside = members.SelectMany(m => m.DescendantsAndSelf()).Where(e => e.Name.LocalName == "cNvPr").Select(e => (string?)e.Attribute("id")).ToHashSet();
            var outer = members.SelectMany(m => m.DescendantsAndSelf()).Where(e => e.Name.LocalName is "stCxn" or "endCxn" && !inside.Contains((string?)e.Attribute("id"))).ToList();
            if (outer.Count > 0)
            {
                outer.ForEach(e => e.Remove());
                _toSay ??= ("note.lineInGroup", []);
            }
            var last = anchors[all[^1].Index];
            var anchor = new XElement(n + "twoCellAnchor", new XAttribute("editAs", "oneCell"), CornerXml("from", place.From, place.FromOffset), CornerXml("to", place.To, place.ToOffset), group, new XElement(n + "clientData", all[0].Prints ? null : new XAttribute("fPrintsWithSheet", 0)));
            Rename(anchor, n);
            last.AddAfterSelf(anchor);
            foreach (var d in all)
            {
                anchors[d.Index].Remove();
            }
            index = Drawing.Anchors(root).ToList().IndexOf(anchor);
            package.Set(part, root);
            Book.SetPackage(package);
        });
        note?.Add<GroupShapesStep>(s => s with { Made = Drawing.Of(sheet).FirstOrDefault(d => d.Index == index)?.Name ?? "" });
        return index;
    }

    /// <summary>Everything that lies on a sheet, as the file says it: read once for all of them.</summary>
    private List<XElement> AnchorsOn(Sheet sheet) => Book.Package is { } package && DrawingPart(sheet, package) is { } part && package.Xml(part) is { } root ? [.. Drawing.Anchors(root)] : [];

    /// <summary>
    /// Over rows or columns that are hidden a shape that is sized with them is smaller at the moment, or has no height or width at all. Written down in a group it would never get that back.
    /// </summary>
    private bool IsPressed(Sheet sheet, XElement? lying, Drawing drawing, ShapeBox seen)
    {
        if (IsPressedFlat(lying, seen))
        {
            return true;
        }
        if (lying is null || (string?)lying.Attribute("editAs") is not (null or "twoCell") || drawing.To is not { } to)
        {
            return false;
        }
        const int Many = 20_000;
        // A corner exactly on the line between two cells: the second one has nothing of it.
        to = new CellPos(drawing.ToOffset.Y > 0 ? to.Row : to.Row - 1, drawing.ToOffset.X > 0 ? to.Col : to.Col - 1);
        return Enumerable.Range(drawing.From.Col, Math.Max(1, to.Col - drawing.From.Col + 1)).Any(c => sheet.ColumnAt(c)?.Hidden == true)
            || Room.HeightsOf(sheet, [.. Enumerable.Range(drawing.From.Row, Math.Clamp(to.Row - drawing.From.Row + 1, 1, Many))]).Any(h => h <= 0);
    }

    private static bool IsPressedFlat(XElement? lying, ShapeBox seen)
    {
        const double dot = 9525;
        if (seen.Width >= dot && seen.Height >= dot || lying is not { } anchor || Drawing.Content(anchor) is not { } content || ShapePicture.Bare(content) is not { } own)
        {
            return false;
        }
        var box = ShapePart.Lying(own.Turn, own.Box);
        return seen.Width < dot && box.Width > 2 * dot || seen.Height < dot && box.Height > 2 * dot;
    }

    /// <summary>Some parts of a file name the words they use only by their short names ("Requires"): what these mean goes along when something is taken out of its place.</summary>
    private static void CarryNames(XElement content)
    {
        foreach (var name in content.Ancestors().SelectMany(e => e.Attributes()).Where(a => a.IsNamespaceDeclaration && a.Name.LocalName != "xmlns").ToList())
        {
            if (content.Attribute(name.Name) is null)
            {
                content.Add(new XAttribute(name.Name, name.Value));
            }
        }
    }

    private static string Whole(double v) => ((long)Math.Round(Math.Clamp(v, -27_273_042_316_900, 27_273_042_316_900))).ToString(CultureInfo.InvariantCulture);

    /// <summary>Writes down where a shape lies that has been a drawing of its own, by the box it was seen in.</summary>
    private static void Settle(XElement content, ShapeBox seen)
    {
        var turn = double.TryParse((string?)FrameOf(content)?.Attribute("rot"), NumberStyles.Float, CultureInfo.InvariantCulture, out var r) ? r / 60_000 : 0;
        Settle(content, ShapePart.Lying(turn, seen), null);
    }

    /// <param name="content">The shape.</param>
    /// <param name="own">Its own box, before it is turned.</param>
    /// <param name="lie">How it is turned and mirrored; null when that stays.</param>
    private static void Settle(XElement content, ShapeBox own, (double Turn, bool FlipX, bool FlipY)? lie)
    {
        if (FrameOf(content) is not { } frame)
        {
            // Without a place of its own: a picture of another program may leave it out.
            if (content.Elements().FirstOrDefault(e => e.Name.LocalName is "spPr" or "grpSpPr") is not { } about)
            {
                return;
            }
            about.AddFirst(frame = new XElement((about.Elements().FirstOrDefault()?.Name.Namespace ?? Dml) + "xfrm"));
        }
        var a = frame.Name.LocalName == "xfrm" && frame.Name.Namespace.NamespaceName.Contains("spreadsheet", StringComparison.OrdinalIgnoreCase) ? frame.Elements().FirstOrDefault()?.Name.Namespace ?? Dml : frame.Name.Namespace;
        XElement Part(string name)
        {
            var e = frame.Elements().FirstOrDefault(x => x.Name.LocalName == name);
            if (e is null)
            {
                e = new XElement(a + name);
                if (name == "off")
                {
                    frame.AddFirst(e);
                }
                else
                {
                    frame.Elements().First(x => x.Name.LocalName == "off").AddAfterSelf(e);
                }
            }
            return e;
        }
        var isGroup = content.Name.LocalName == "grpSp";
        if (isGroup && frame.Elements().FirstOrDefault(x => x.Name.LocalName == "chExt") is null)
        {
            // Its shapes are counted in the measure the group had until now.
            XElement off = new(Part("off")), ext = new(Part("ext"));
            (off.Name, ext.Name) = (a + "chOff", a + "chExt");
            Part("ext").AddAfterSelf(off, ext);
        }
        KeepMeasure(content);
        Part("off").ReplaceAttributes(new XAttribute("x", Whole(own.X)), new XAttribute("y", Whole(own.Y)));
        Part("ext").ReplaceAttributes(new XAttribute("cx", Whole(own.Width)), new XAttribute("cy", Whole(own.Height)));
        if (lie is var (turn, x, y))
        {
            turn = ((turn % 360) + 360) % 360;
            var whole = (long)Math.Round(turn * 60_000) % 21_600_000;
            frame.SetAttributeValue("rot", whole == 0 ? null : whole);
            frame.SetAttributeValue("flipH", x ? 1 : null);
            frame.SetAttributeValue("flipV", y ? 1 : null);
        }
    }

    /// <summary>Why a group cannot be taken apart; null when it can. The key of a text.</summary>
    public string? WhyNotUngrouped(Sheet sheet, Drawing drawing)
    {
        if (drawing.Button is not null || !drawing.CanChange || AnchorOf(sheet, drawing) is not { } anchor || Drawing.Content(anchor) is not { Name.LocalName: "grpSp" } group)
        {
            return "ungroup.not.group";
        }
        var about = group.Elements().FirstOrDefault(e => e.Name.LocalName == "grpSpPr");
        if (anchor.Parent?.Name.LocalName == "Choice" || group.Parent != anchor || group.Elements().Any(e => e.Name.LocalName is not ("nvGrpSpPr" or "grpSpPr" or "sp" or "cxnSp" or "pic" or "grpSp" or "graphicFrame" or "extLst"))
            || group.Elements().Where(e => e.Name.LocalName == "graphicFrame").Any(e => !((string?)e.Descendants().FirstOrDefault(x => x.Name.LocalName == "graphicData")?.Attribute("uri") is { } kind && (kind.Contains("chart", StringComparison.OrdinalIgnoreCase) || kind.Contains("diagram", StringComparison.OrdinalIgnoreCase)))))
        {
            return "ungroup.not.holds";
        }
        if (group.Elements().FirstOrDefault(e => e.Name.LocalName == "nvGrpSpPr")?.Descendants().Any(e => e.Name.LocalName == "grpSpLocks" && (string?)e.Attribute("noUngrp") is "1" or "true") == true)
        {
            return "ungroup.not.locked";
        }
        // A shadow or a depth of the whole group nobody could give to its parts so that it looks the same.
        if (about?.Elements().Any(e => e.Name.LocalName is "effectLst" or "effectDag" or "scene3d" && e.HasElements) == true)
        {
            return "ungroup.not.effects";
        }
        if (ShapePicture.Bare(group) is not { } whole)
        {
            return "ungroup.not.group";
        }
        var parts = Apart(sheet, drawing, group, whole);
        if (parts.Count < group.Elements().Count(e => e.Name.LocalName is not ("nvGrpSpPr" or "grpSpPr" or "extLst")))
        {
            // A group within it holds only what nobody here can read, ink for example.
            return "ungroup.not.holds";
        }
        if (Drawing.All(sheet).Count + parts.Count > Drawing.Most)
        {
            return "ungroup.not.many";
        }
        // Turned, a part may look out of the sheet; one that would lie beyond it altogether nobody could ever get hold of again. At its far end there is nothing it could look out into.
        const double least = 9525 * 4;
        var places = Room.PlacesOf(sheet, [.. parts.Select(p => p.Place.Seen)]);
        return parts.Exists(p => p.Place.Seen is var b && (b.X < 0 && b.X + b.Width < least || b.Y < 0 && b.Y + b.Height < least)) || places.Any(p => p.To.Col >= A1.MaxCols - 1 || p.To.Row >= A1.MaxRows - 1) ? "ungroup.not.edge" : parts.Exists(p => p.Content.Name.LocalName == "graphicFrame" && (Math.Abs(p.Place.Turn % 360) > 0.001 || p.Place.FlipX || p.Place.FlipY)) ? "ungroup.not.turned" : null;
    }

    /// <summary>The parts of a group with the places where they are seen; groups within it stay whole.</summary>
    private List<(XElement Content, PlacedShape Place)> Apart(Sheet sheet, Drawing drawing, XElement group, ShapePart whole)
    {
        var box = ShapePart.Lying(whole.Turn, Room.BoxesOf(sheet, [drawing])[0]);
        var contents = group.Elements().Where(e => e.Name.LocalName is "sp" or "cxnSp" or "pic" or "grpSp" or "graphicFrame").ToList();
        var bare = contents.Select(c => (Content: c, Part: BareIn(c))).Where(c => c.Part is not null).ToList();
        var parts = new ShapePart { Box = whole.Box, Turn = whole.Turn, FlipX = whole.FlipX, FlipY = whole.FlipY, Inside = whole.Inside, Children = [.. bare.Select(b => b.Part!)] };
        return [.. bare.Zip(parts.PartsIn(box), (b, p) => (b.Content, p))];
    }

    /// <summary>A part of a group; the frame of a chart has its place in other words than a shape has.</summary>
    private static ShapePart? BareIn(XElement content)
    {
        if (content.Name.LocalName != "graphicFrame")
        {
            return ShapePicture.Bare(content);
        }
        double Of(string part, string name) => double.TryParse((string?)FrameOf(content)?.Elements().FirstOrDefault(e => e.Name.LocalName == part)?.Attribute(name), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? Math.Clamp(v, -1e12, 1e12) : 0;
        return new ShapePart { Preset = "rect", Box = new ShapeBox(Of("off", "x"), Of("off", "y"), Math.Max(0, Of("ext", "cx")), Math.Max(0, Of("ext", "cy"))) };
    }

    /// <summary>Makes single things of a group, each where it was seen; groups within it stay groups.</summary>
    /// <returns>Which ones they are among the drawings of the sheet.</returns>
    public IReadOnlyList<int> UngroupShape(Sheet sheet, Drawing drawing)
    {
        CheckObjects(sheet);
        if (WhyNotUngrouped(sheet, drawing) is { } why)
        {
            throw new EditRefusedException($"refused.{why}");
        }
        using var note = Note(sheet, drawing, name => new UngroupShapeStep(name));
        var made = new List<int>();
        ChangeDrawing("undo.ungroupShapes", sheet, drawing, Area.Of(drawing.From.Row, drawing.From.Col), (anchor, root, package, part) =>
        {
            var group = Drawing.Content(anchor)!;
            var before = new XElement(anchor);
            var paint = group.Elements().FirstOrDefault(e => e.Name.LocalName == "grpSpPr")?.Elements().FirstOrDefault(e => e.Name.LocalName is "noFill" or "solidFill" or "gradFill" or "blipFill" or "pattFill");
            var names = Drawing.All(sheet).Select(d => d.Name).ToHashSet();
            var isDiagram = Diagram.IsOne(drawing.Name);
            var parts = Apart(sheet, drawing, group, ShapePicture.Bare(group)!);
            var anchors = new List<XElement>();
            foreach (var (content, at) in parts)
            {
                CarryNames(content);
                content.Remove();
                // "The filling of the group" means nothing any more.
                foreach (var e in content.DescendantsAndSelf().Where(e => e.Name.LocalName == "grpFill" && (content.Name.LocalName != "grpSp" || !e.Ancestors().TakeWhile(x => x != content).Any(x => x.Name.LocalName == "grpSp" && HasFill(x)) && !HasFill(content))).ToList())
                {
                    e.ReplaceWith(paint is null ? new XElement(e.Name.Namespace + "noFill") : new XElement(paint));
                }
                if (isDiagram)
                {
                    foreach (var about in content.DescendantsAndSelf().Where(e => e.Name.LocalName == "cNvPr"))
                    {
                        // The names a diagram knows its parts by say nothing by themselves.
                        var name = FreeShapeName(names, content.Name.LocalName == "cxnSp" ? 1 : 0, 2);
                        names.Add(name);
                        about.SetAttributeValue("name", name);
                    }
                }
                var seen = at.Seen;
                var place = Room.PlaceOf(sheet, (seen.X, seen.Y), (seen.Width, seen.Height));
                if (content.Name.LocalName == "graphicFrame")
                {
                    // A chart or a diagram says nothing about its place when it lies on the sheet itself.
                    Settle(content, default, null);
                }
                else
                {
                    Settle(content, at.Box, (at.Turn, at.FlipX, at.FlipY));
                }
                var own = new XElement(anchor.Name.Namespace + "twoCellAnchor", new XAttribute("editAs", (string?)anchor.Attribute("editAs") ?? (anchor.Name.LocalName switch { "twoCellAnchor" => "twoCell", "absoluteAnchor" => "absolute", _ => "oneCell" })), CornerXml("from", place.From, place.FromOffset), CornerXml("to", place.To, place.ToOffset), content,
                    before.Elements().FirstOrDefault(e => e.Name.LocalName == "clientData") is { } data ? new XElement(data) : new XElement(Xdr + "clientData"));
                Rename(own, root.Name.Namespace);
                anchors.Add(own);
            }
            anchor.AddAfterSelf(anchors);
            anchor.Remove();
            var all = Drawing.Anchors(root).ToList();
            made.AddRange(anchors.Select(x => all.IndexOf(x)));
            package.Set(part, root);
            UnlinkUnused(package, part, before, root);
            if (!isDiagram && (drawing.Link is not null || drawing.Description.Length > 0))
            {
                _toSay ??= ("note.groupWords", []);
            }
        });
        note?.Add<UngroupShapeStep>(s => Drawing.All(sheet).ToDictionary(d => d.Index, d => d.Name) is var names ? s with { Made = [.. made.Select(m => names.GetValueOrDefault(m, ""))] } : s);
        return made;

        static bool HasFill(XElement group) => group.Elements().FirstOrDefault(e => e.Name.LocalName == "grpSpPr")?.Elements().Any(e => e.Name.LocalName is "noFill" or "solidFill" or "gradFill" or "blipFill" or "pattFill") == true;
    }
}
