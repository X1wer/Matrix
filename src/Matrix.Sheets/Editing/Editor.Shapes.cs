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

/// <summary>Over or under the other things on a sheet.</summary>
public enum LayerMove { Front, Back, Forward, Backward }

/// <summary>A shape that has been copied or cut, as it was at that moment. It can be laid into another workbook as well.</summary>
/// <param name="Sheet">The sheet it is on.</param>
/// <param name="Drawing">The shape.</param>
/// <param name="IsCut">It leaves its place when it is laid somewhere else.</param>
public sealed record ShapeClip(Sheet Sheet, Drawing Drawing, bool IsCut)
{
    /// <summary>The shape is still there; otherwise this is all that is left of it.</summary>
    public bool IsLive { get; init; } = true;

    /// <summary>What is left when the shape is gone: a copy, which takes nothing away when it is pasted.</summary>
    public ShapeClip Loose() => this with { IsCut = false, IsLive = false };

    internal XElement Content { get; init; } = null!;

    /// <summary>The pictures it is filled with, by the links in <see cref="Content"/>.</summary>
    internal IReadOnlyDictionary<string, (byte[] Bytes, string Type, string Kind)> Images { get; init; } = null!;
}

/// <summary>Shapes, lines and boxes with words. Nothing in them leads out of the workbook: a link of a copied shape stays behind.</summary>
public sealed partial class Editor
{
    private string TextLanguage => Hungarian ? "hu-HU" : "en-US";

    /// <summary>Lays a new shape on a sheet, over everything else.</summary>
    /// <param name="sheet">The sheet.</param>
    /// <param name="kind">The name files give it ("rightArrow"), or "textBox".</param>
    /// <param name="place">Where it lies.</param>
    /// <param name="text">What stands on it; a line has no words.</param>
    /// <param name="look">How it differs from a usual one.</param>
    /// <param name="flipX">A line goes from right to left.</param>
    /// <param name="flipY">A line goes from the bottom to the top.</param>
    /// <returns>Which one it is among the drawings of the sheet.</returns>
    public int AddShape(Sheet sheet, string kind, DrawingPlace place, string text = "", ShapeDress? look = null, bool flipX = false, bool flipY = false)
    {
        CheckObjects(sheet);
        look ??= new ShapeDress();
        if (!ShapeKinds.CanMake(kind) || !look.IsSound)
        {
            throw new EditRefusedException("refused.shapeKind");
        }
        text = Clean(text);
        using var note = Note(sheet, [], () => new ShapeStep(kind, text, look, place, flipX, flipY, ""));
        var index = AddDrawing("undo.addShape", sheet, place, (package, part, number) =>
        {
            var names = Drawing.Of(sheet).Select(d => d.Name).ToHashSet();
            var shape = ShapeEdit.Make(Xdr, kind, number, FreeShapeName(names, ShapeKinds.IsLine(kind) ? 1 : kind == ShapeKinds.TextBox ? 2 : 0, number), new ShapePose(0, flipX, flipY, place.Corner, place.Size), text, TextLanguage);
            ShapeEdit.Dress(shape, look);
            return shape;
        });
        note?.Add<ShapeStep>(s => s with { Made = Drawing.Of(sheet).FirstOrDefault(d => d.Index == index)?.Name ?? "" });
        return index;
    }

    private static string Clean(string text) => OoxmlPackage.Proper(text.Length > 32_000 ? text[..32_000] : text).ReplaceLineEndings("\n");

    private string FreeShapeName(HashSet<string> names, int what, int number)
    {
        string Name(int n) => (what, Hungarian) switch { (1, true) => "Vonal ", (1, _) => "Line ", (2, true) => "Szövegdoboz ", (2, _) => "Text box ", (_, true) => "Alakzat ", _ => "Shape " } + n.ToString(CultureInfo.InvariantCulture);
        var n = Math.Max(1, number - 1);
        while (names.Contains(Name(n)))
        {
            n++;
        }
        return Name(n);
    }

    private void ChangeShape(string name, Sheet sheet, Drawing drawing, Action<XElement> change)
    {
        if (drawing.Button is not null)
        {
            // The words and the looks of a button belong to its recording.
            throw new EditRefusedException("refused.shapeKind");
        }
        ChangeDrawing(name, sheet, drawing, Area.Of(drawing.From.Row, drawing.From.Col), (anchor, root, package, part) =>
        {
            if (Drawing.Content(anchor) is { } content)
            {
                var before = new XElement(content);
                change(content);
                if (XNode.DeepEquals(before, content))
                {
                    return;
                }
                package.Set(part, root);
                // A picture that filled it may be needed by nobody now.
                UnlinkUnused(package, part, before, root);
            }
        });
    }

    /// <summary>Changes colours, lines and letters of a shape, or of all shapes of a group.</summary>
    public void DressShape(Sheet sheet, Drawing drawing, ShapeDress look)
    {
        if (!look.IsSound)
        {
            throw new EditRefusedException("refused.shapeKind");
        }
        using var note = Note(sheet, drawing, name => new DressShapeStep(name, look));
        ChangeShape("undo.dressShape", sheet, drawing, content => ShapeEdit.Dress(content, look));
    }

    /// <summary>Writes other words on a shape. If it showed the value of a cell, it no longer does.</summary>
    public void SetShapeText(Sheet sheet, Drawing drawing, string text)
    {
        text = Clean(text);
        using var note = Note(sheet, drawing, name => new ShapeTextStep(name, text));
        ChangeShape("undo.shapeText", sheet, drawing, content =>
        {
            if (!ShapeEdit.CanHaveWords(content))
            {
                throw new EditRefusedException("refused.shapeWords");
            }
            ShapeEdit.SetWords(content, text, TextLanguage);
        });
    }

    /// <summary>Makes another ready-made shape of one; its colours and words stay.</summary>
    public void SetShapeKind(Sheet sheet, Drawing drawing, string kind)
    {
        if (kind == ShapeKinds.TextBox || !ShapeKinds.CanMake(kind))
        {
            throw new EditRefusedException("refused.shapeKind");
        }
        using var note = Note(sheet, drawing, name => new ShapeKindStep(name, kind));
        ChangeShape("undo.shapeKind", sheet, drawing, content =>
        {
            if (content.Name.LocalName is not ("sp" or "cxnSp") || content.Name.LocalName == "cxnSp" != ShapeKinds.IsLine(kind))
            {
                throw new EditRefusedException("refused.shapeKind");
            }
            ShapeEdit.SetKind(content, kind);
        });
    }

    /// <summary>Turns something that lies on a sheet, or shows it in a mirror.</summary>
    /// <param name="sheet">The sheet.</param>
    /// <param name="drawing">What is turned.</param>
    /// <param name="turn">In degrees clockwise, from 0 to 360.</param>
    /// <param name="flipX">Left and right are changed over.</param>
    /// <param name="flipY">Above and below are.</param>
    /// <param name="place">The box in which it is seen afterwards; see <see cref="ShapePart.LiesAcross"/>.</param>
    public void TurnDrawing(Sheet sheet, Drawing drawing, double turn, bool flipX, bool flipY, DrawingPlace place)
    {
        turn = ((turn % 360) + 360) % 360;
        if (drawing.Kind is not (DrawingKind.Shape or DrawingKind.Picture) || drawing.Button is not null || !double.IsFinite(turn))
        {
            throw new EditRefusedException("refused.shapeTurn");
        }
        using var note = Note(sheet, drawing, name => new TurnObjectStep(name, turn, flipX, flipY, place));
        ChangeDrawing("undo.turnShape", sheet, drawing, Area.Of(place.From.Row, place.From.Col), (anchor, root, package, part) =>
        {
            if (Drawing.Content(anchor) is not { } content || FrameOf(content) is not { } frame)
            {
                throw new EditRefusedException("refused.shapeTurn");
            }
            frame.SetAttributeValue("rot", turn == 0 ? null : (int)Math.Round(turn * 60_000));
            frame.SetAttributeValue("flipH", flipX ? 1 : null);
            frame.SetAttributeValue("flipV", flipY ? 1 : null);
            SetAnchor(anchor, place, true);
            SetFrame(content, place, true);
            package.Set(part, root);
        });
    }

    /// <summary>Where a shape, a picture or a group says for itself how it lies.</summary>
    private static XElement? FrameOf(XElement content) => content.Elements().FirstOrDefault(e => e.Name.LocalName is "spPr" or "grpSpPr" or "xfrm") is { } about
        ? about.Name.LocalName == "xfrm" ? about : about.Elements().FirstOrDefault(e => e.Name.LocalName == "xfrm") : null;

    private static void SetAnchor(XElement anchor, DrawingPlace place, bool resized)
    {
        var n = anchor.Name.Namespace;
        void Corner(string name, CellPos at, (double X, double Y) offset)
        {
            if (anchor.Element(n + name) is { } e)
            {
                e.ReplaceNodes(new XElement(n + "col", at.Col), new XElement(n + "colOff", Emu(offset.X)), new XElement(n + "row", at.Row), new XElement(n + "rowOff", Emu(offset.Y)));
            }
        }
        Corner("from", place.From, place.FromOffset);
        Corner("to", place.To, place.ToOffset);
        anchor.Element(n + "pos")?.ReplaceAttributes(new XAttribute("x", Emu(place.Corner.X)), new XAttribute("y", Emu(place.Corner.Y)));
        if (resized)
        {
            anchor.Element(n + "ext")?.ReplaceAttributes(new XAttribute("cx", Emu(place.Size.X)), new XAttribute("cy", Emu(place.Size.Y)));
        }
    }

    /// <summary>A shape knows its place in the plain way, too. The inside of a group is counted from the group and stays.</summary>
    private static void SetFrame(XElement content, DrawingPlace place, bool resized)
    {
        if (FrameOf(content) is not { } frame)
        {
            return;
        }
        var turn = double.TryParse((string?)frame.Attribute("rot"), NumberStyles.Float, CultureInfo.InvariantCulture, out var r) ? r / 60_000 : 0;
        var (off, ext) = new ShapePose(turn, false, false, place.Corner, place.Size).Frame;
        frame.Elements().FirstOrDefault(e => e.Name.LocalName == "off")?.ReplaceAttributes(new XAttribute("x", Emu(off.X)), new XAttribute("y", Emu(off.Y)));
        if (resized)
        {
            frame.Elements().FirstOrDefault(e => e.Name.LocalName == "ext")?.ReplaceAttributes(new XAttribute("cx", Emu(ext.X)), new XAttribute("cy", Emu(ext.Y)));
        }
    }

    /// <summary>Lays something over or under the other things on a sheet.</summary>
    /// <returns>Which one it is among them afterwards.</returns>
    public int OrderDrawing(Sheet sheet, Drawing drawing, LayerMove way)
    {
        using var note = Note(sheet, drawing, name => new OrderObjectStep(name, way));
        CheckObjects(sheet);
        note?.Keep();
        var count = Drawing.Of(sheet).Count;
        var index = way switch { LayerMove.Front => count - 1, LayerMove.Back => 0, LayerMove.Forward => Math.Min(count - 1, drawing.Index + 1), _ => Math.Max(0, drawing.Index - 1) };
        if (index == drawing.Index)
        {
            return index;
        }
        ChangeDrawing("undo.orderShape", sheet, drawing, Area.Of(drawing.From.Row, drawing.From.Col), (anchor, root, package, part) =>
        {
            // Something new may stand there together with what older programs show instead.
            static XElement Whole(XElement e) => e.Ancestors().LastOrDefault(x => x.Name.LocalName == "AlternateContent") ?? e;
            var all = Drawing.Anchors(root).ToList();
            var (own, other) = (Whole(anchor), Whole(all[Math.Min(index, all.Count - 1)]));
            if (own == other)
            {
                return;
            }
            own.Remove();
            if (index > drawing.Index)
            {
                other.AddAfterSelf(own);
            }
            else
            {
                other.AddBeforeSelf(own);
            }
            package.Set(part, root);
        });
        return index;
    }

    // ---- Copying ----

    /// <summary>It can be laid somewhere else as a shape: whatever else it hangs together with is a picture that fills it, or a link, which stays behind.</summary>
    public ShapeClip CopyShape(Sheet sheet, Drawing drawing, bool cut = false)
    {
        if (cut)
        {
            CheckObjects(sheet);
        }
        if (drawing.Kind != DrawingKind.Shape || drawing.Button is not null || !drawing.CanChange || Book.Package is not { } package || DrawingPart(sheet, package) is not { } part || package.Xml(part) is not { } root
            || Drawing.Anchors(root).ElementAtOrDefault(drawing.Index) is not { } anchor || Drawing.Content(anchor) is not { } found)
        {
            throw new EditRefusedException("refused.shapeKind");
        }
        if (found.DescendantsAndSelf().Any(e => e.Name.LocalName is "graphicFrame" or "contentPart"))
        {
            // A group with a chart or handwriting in it: these are parts of their own, and a frame that leads to none would make the whole file damaged for Excel.
            throw new EditRefusedException("refused.shapeHolds");
        }
        var content = new XElement(found);
        // Neither a link nor a macro goes along: both would lead somewhere the user has not seen.
        content.Descendants().Where(e => e.Name.LocalName is "hlinkClick" or "hlinkHover" or "hlinkMouseOver").ToList().ForEach(e => e.Remove());
        foreach (var e in content.DescendantsAndSelf().Where(e => e.Attribute("macro") is not null))
        {
            e.SetAttributeValue("macro", "");
        }
        var images = new Dictionary<string, (byte[], string, string)>();
        foreach (var link in content.Descendants().Attributes().Where(a => a.Name.Namespace == Sheet.RelNs).ToList())
        {
            if (package.Rel(part, link.Value) is { External: false, Kind: "image" } rel && package.Bytes(rel.Target) is { } bytes)
            {
                images[link.Value] = (bytes, package.TypeOf(rel.Target) ?? "image/png", rel.Type);
            }
            else
            {
                link.Remove();
            }
        }
        return new ShapeClip(sheet, drawing, cut) { Content = content, Images = images };
    }

    /// <summary>Lays a copied shape on a sheet; one that was cut moves.</summary>
    /// <returns>Which one it is among the drawings of the sheet.</returns>
    public int PasteShape(ShapeClip clip, Sheet sheet, DrawingPlace place)
    {
        CheckObjects(sheet);
        var isOwn = Book.Sheets.Contains(clip.Sheet);
        var old = clip.IsCut && isOwn ? Drawing.Of(clip.Sheet).FirstOrDefault(d => d.Index == clip.Drawing.Index && d.Name == clip.Drawing.Name) : null;
        if (old is not null)
        {
            CheckObjects(clip.Sheet);
        }
        using var note = Note(sheet, [], () => isOwn && clip.Drawing.Name.Length > 0 && Drawing.Of(clip.Sheet).Count(d => d.Name == clip.Drawing.Name) == 1 ? new PasteShapeStep(clip.Drawing.Name, clip.Sheet.Name, clip.IsCut, place, "") : new SkippedStep(isOwn ? "record.sameName" : "undo.pasteShape"));
        var index = 0;
        Do(clip.IsCut ? "undo.moveShape" : "undo.pasteShape", sheet, Area.Of(place.From.Row, place.From.Col), () =>
        {
            if (old is not null)
            {
                DeleteDrawing(clip.Sheet, old);
            }
            index = AddDrawing("undo.pasteShape", sheet, place, (package, part, number) =>
            {
                var names = Drawing.Of(sheet).Select(d => d.Name).ToHashSet();
                var content = new XElement(clip.Content);
                var next = number;
                foreach (var about in content.Descendants().Where(e => e.Name.LocalName == "cNvPr"))
                {
                    about.SetAttributeValue("id", next++);
                    // An identity of its own that newer programs give it: two of the same would be one and the same thing.
                    about.Elements().Where(e => e.Name.LocalName == "extLst").Remove();
                }
                if (old is null || names.Contains(old.Name))
                {
                    var isLine = content.Name.LocalName == "cxnSp";
                    var isBox = content.Descendants().Any(e => e.Name.LocalName == "cNvSpPr" && (string?)e.Attribute("txBox") is "1" or "true") && content.Name.LocalName == "sp";
                    content.Descendants().FirstOrDefault(e => e.Name.LocalName == "cNvPr")?.SetAttributeValue("name", FreeShapeName(names, isLine ? 1 : isBox ? 2 : 0, number));
                }
                // What a line was fastened to is somewhere else.
                content.Descendants().Where(e => e.Name.LocalName is "stCxn" or "endCxn").ToList().ForEach(e => e.Remove());
                if (!isOwn)
                {
                    // The cell it showed is in another workbook; what it said stays.
                    foreach (var e in content.DescendantsAndSelf().Where(e => (string?)e.Attribute("textlink") is { Length: > 0 }))
                    {
                        e.SetAttributeValue("textlink", "");
                    }
                }
                var known = new Dictionary<string, string>();
                foreach (var link in content.Descendants().Attributes().Where(a => a.Name.Namespace == Sheet.RelNs))
                {
                    if (!known.TryGetValue(link.Value, out var id))
                    {
                        var (bytes, type, kind) = clip.Images[link.Value];
                        var ending = type.Split('/')[^1] is var t && t.All(char.IsAsciiLetterOrDigit) && t.Length is > 0 and < 8 ? t : "png";
                        var media = package.FreeName("xl/media/image{0}." + ending);
                        package.SetDefaultType(ending, type);
                        package.Set(media, bytes, type);
                        known[link.Value] = id = package.AddRel(part, kind, media);
                    }
                    link.Value = id;
                }
                SetFrame(content, place, true);
                Rename(content, Xdr, Dml);
                return content;
            }, clip.Drawing.Prints);
        });
        note?.Add<PasteShapeStep>(s => s with { Made = Drawing.Of(sheet).FirstOrDefault(d => d.Index == index)?.Name ?? "" });
        return index;
    }

    /// <summary>In the words of the usual kind of files, whatever kind it came from.</summary>
    private static void Rename(XElement content, XNamespace drawing, XNamespace main)
    {
        foreach (var e in content.DescendantsAndSelf())
        {
            if (e.Name.NamespaceName == "http://purl.oclc.org/ooxml/drawingml/spreadsheetDrawing")
            {
                e.Name = drawing + e.Name.LocalName;
            }
            else if (e.Name.NamespaceName == "http://purl.oclc.org/ooxml/drawingml/main")
            {
                e.Name = main + e.Name.LocalName;
            }
        }
    }
}
