// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Charts;
using Matrix.Sheets.Files;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Matrix.Sheets.Shapes;

namespace Matrix.Sheets.Editing;

/// <summary>
/// Where something lies on a sheet, said in every way the file may want it: from a cell to a cell, from the corner of the
/// sheet, and by its size. Distances are in EMU (914 400 to an inch).
/// </summary>
public sealed record DrawingPlace(CellPos From, (double X, double Y) FromOffset, CellPos To, (double X, double Y) ToOffset, (double X, double Y) Corner, (double X, double Y) Size);

public sealed partial class Editor
{
    private static readonly XNamespace Xdr = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
    private static readonly XNamespace Dml = "http://schemas.openxmlformats.org/drawingml/2006/main";

    /// <summary>Lays a picture on a sheet, over everything else. The bytes go into the file as they are.</summary>
    /// <param name="sheet">The sheet.</param>
    /// <param name="image">A PNG or JPEG file.</param>
    /// <param name="place">Where it lies.</param>
    /// <param name="description">What it shows, in words.</param>
    /// <returns>Which one it is among the drawings of the sheet.</returns>
    public int AddPicture(Sheet sheet, byte[] image, DrawingPlace place, string description = "")
    {
        CheckObjects(sheet);
        var (ending, type) = image is [0x89, (byte)'P', (byte)'N', (byte)'G', ..] ? ("png", "image/png") : image is [0xFF, 0xD8, 0xFF, ..] ? ("jpeg", "image/jpeg") : throw new EditRefusedException("refused.pictureKind");
        return AddDrawing("undo.addPicture", sheet, place, (package, part, number) =>
        {
            var media = package.FreeName("xl/media/image{0}." + ending);
            package.SetDefaultType(ending, type);
            package.Set(media, image, type);
            var blip = package.AddRel(part, Office + "image", media);
            return new XElement(Xdr + "pic",
                new XElement(Xdr + "nvPicPr",
                    new XElement(Xdr + "cNvPr", new XAttribute("id", number), new XAttribute("name", (Hungarian ? "Kép " : "Picture ") + (number - 1)), description.Length > 0 ? new XAttribute("descr", description) : null),
                    new XElement(Xdr + "cNvPicPr", new XElement(Dml + "picLocks", new XAttribute("noChangeAspect", 1)))),
                new XElement(Xdr + "blipFill", new XElement(Dml + "blip", new XAttribute(XNamespace.Xmlns + "r", Sheet.RelNs), new XAttribute(Sheet.RelNs + "embed", blip)), new XElement(Dml + "stretch", new XElement(Dml + "fillRect"))),
                new XElement(Xdr + "spPr",
                    new XElement(Dml + "xfrm", new XElement(Dml + "off", new XAttribute("x", Emu(place.Corner.X)), new XAttribute("y", Emu(place.Corner.Y))), new XElement(Dml + "ext", new XAttribute("cx", Emu(place.Size.X)), new XAttribute("cy", Emu(place.Size.Y)))),
                    new XElement(Dml + "prstGeom", new XAttribute("prst", "rect"), new XElement(Dml + "avLst"))));
        });
    }

    /// <summary>A number nothing on the sheet has yet, nor any after it that something new may need; also the number of a shape that is gone and to which a line is still tied counts.</summary>
    private static int FreeNumber(XElement root)
    {
        const int Room = 1_000_000;
        var used = root.Descendants().Where(e => e.Name.LocalName is "cNvPr" or "stCxn" or "endCxn").Select(e => int.TryParse((string?)e.Attribute("id"), out var n) ? n : 0).Where(n => n > 0).Append(1).ToHashSet().Order().ToList();
        if (used[^1] < int.MaxValue - Room)
        {
            return used[^1] + 1;
        }
        // Somebody has given out the last numbers there are: there is room between the others.
        var at = used.Zip(used.Skip(1)).FirstOrDefault(x => x.Second - x.First > Room).First;
        return at + 1;
    }

    /// <summary>More than the first ones are not shown: what is made then would be there, and nobody would see it.</summary>
    internal void CheckDrawings(Sheet sheet)
    {
        if (Book.Package is { } package && DrawingPart(sheet, package) is { } part && package.Xml(part) is { } root && Drawing.Anchors(root).Skip(Drawing.Most - 1).Any())
        {
            throw new EditRefusedException("refused.drawingsMany", Drawing.Most);
        }
    }

    /// <summary>Lays something new on a sheet, over everything else, as one step.</summary>
    /// <param name="name">The name of the step.</param>
    /// <param name="sheet">The sheet.</param>
    /// <param name="place">Where it lies.</param>
    /// <param name="make">Makes it, with the parts it needs; gets the package, the part of the drawings and a free number.</param>
    /// <param name="prints">It is printed with the sheet.</param>
    /// <returns>Which one it is among the drawings of the sheet.</returns>
    private int AddDrawing(string name, Sheet sheet, DrawingPlace place, Func<OoxmlPackage, string, int, XElement> make, bool prints = true)
    {
        CheckDrawings(sheet);
        var index = 0;
        Do(name, sheet, Area.Of(place.From.Row, place.From.Col), () =>
        {
            var home = HomePart(sheet);
            var package = Book.Package!.Clone();
            var part = DrawingPart(sheet, package);
            XElement root;
            if (part is null)
            {
                part = package.FreeName("xl/drawings/drawing{0}.xml");
                root = new XElement(Xdr + "wsDr", new XAttribute(XNamespace.Xmlns + "xdr", Xdr), new XAttribute(XNamespace.Xmlns + "a", Dml));
                package.Set(part, root, "application/vnd.openxmlformats-officedocument.drawing+xml");
                var id = package.AddRel(home, Office + "drawing", part);
                Book.SetXml(sheet, "drawing", new XElement(sheet.N + "drawing", new XAttribute(Sheet.RelNs + "id", id)));
            }
            else
            {
                root = package.Xml(part)!;
            }
            // Also a number that only a line without its shape remembers is taken: the line would be tied to what comes now.
            var number = FreeNumber(root);
            var anchor = new XElement(Xdr + "twoCellAnchor", new XAttribute("editAs", "oneCell"), CornerXml("from", place.From, place.FromOffset), CornerXml("to", place.To, place.ToOffset), make(package, part, number), new XElement(Xdr + "clientData", prints ? null : new XAttribute("fPrintsWithSheet", 0)));
            // Files of the strict kind name the same things in other words.
            Rename(anchor, root.Name.Namespace);
            index = Drawing.Anchors(root).Count();
            root.Add(anchor);
            package.Set(part, root);
            Book.SetPackage(package);
        });
        return index;
    }

    private static void Rename(XElement e, XNamespace to)
    {
        if (to != Xdr)
        {
            foreach (var x in e.DescendantsAndSelf().Where(x => x.Name.Namespace == Xdr))
            {
                x.Name = to + x.Name.LocalName;
            }
        }
    }

    /// <summary>Lays the pictures and shapes of a sheet on its copy, too. False when something could not come along: a slicer, or what hangs together with other parts.</summary>
    private bool CopyDrawings(Sheet from, Sheet to)
    {
        if (Book.Package is null || DrawingPart(from, Book.Package) is not { } old || Book.Package.Xml(old) is not { } root)
        {
            return from.Element("drawing") is null;
        }
        var home = HomePart(to);
        var package = Book.Package.Clone();
        var part = package.FreeName("xl/drawings/drawing{0}.xml");
        var whole = true;
        var charts = new List<(XElement Chart, PartRel Rel)>();
        foreach (var e in root.Elements().ToList())
        {
            if (Drawing.Anchors(new XElement(root.Name, new XElement(e))).FirstOrDefault() is { } anchor && Drawing.Content(anchor) is { Name.LocalName: "graphicFrame" }
                && e.Descendants().Where(x => x.Name.LocalName == "chart" && x.Attributes().Any(a => a.Name.Namespace == Sheet.RelNs)).ToList() is [var chart]
                && package.Rel(old, chart.Attributes().First(a => a.Name.Namespace == Sheet.RelNs).Value) is { External: false, Kind: "chart" or "chartEx" } rel && package.Has(rel.Target))
            {
                charts.Add((chart, rel));
                continue;
            }
            var ids = e.DescendantsAndSelf().Attributes().Where(a => a.Name.Namespace == Sheet.RelNs).Select(a => a.Value).Distinct().ToList();
            if (e.DescendantsAndSelf().Any(x => x.Name.LocalName is "graphicFrame" or "contentPart") || ids.Any(id => package.Rel(old, id) is not ({ Kind: "image" } or { Kind: "hyperlink", External: true } or { Kind: "hyperlink", IsPlace: true })))
            {
                e.Remove();
                whole = false;
            }
        }
        if (!root.HasElements)
        {
            return whole;
        }
        package.Set(part, root, package.TypeOf(old));
        foreach (var (chart, rel) in charts)
        {
            // A chart of the cells of this sheet shows those of the copy there.
            var copy = CopyPart(Book.Package, rel.Target, package);
            if (package.Xml(copy) is { } space)
            {
                Resettle(space, (from, to));
                SettleTie(space, package, copy, (from, to));
                ChartCache.Refresh(space, to);
                package.Set(copy, space);
            }
            chart.Attributes().First(a => a.Name.Namespace == Sheet.RelNs).Value = "+" + package.AddRel(part, rel.Type, copy);
            chart.Ancestors().FirstOrDefault(a => a.Name.LocalName == "graphicFrame")?.Descendants().FirstOrDefault(x => x.Name.LocalName == "cNvPr")?.Elements().Where(x => x.Name.LocalName == "extLst").Remove();
        }
        // The same pictures are not kept twice in the file.
        var known = new Dictionary<string, string>();
        foreach (var a in root.Descendants().Attributes().Where(a => a.Name.Namespace == Sheet.RelNs).ToList())
        {
            if (a.Value.StartsWith('+'))
            {
                // One of the charts, linked already.
                a.Value = a.Value[1..];
                continue;
            }
            if (!known.TryGetValue(a.Value, out var id))
            {
                var same = package.Rel(old, a.Value)!;
                known[a.Value] = id = package.AddRel(part, same.Type, same.Target, same.External);
            }
            a.Value = id;
        }
        package.Set(part, root);
        var link = package.AddRel(home, Office + "drawing", part);
        Book.SetPackage(package);
        Book.SetXml(to, "drawing", new XElement(to.N + "drawing", new XAttribute(Sheet.RelNs + "id", link)));
        return whole;
    }

    private static string Emu(double v) => Math.Clamp((long)Math.Round(v), 0, 27_273_042_316_900).ToString(CultureInfo.InvariantCulture);

    private static XElement CornerXml(string name, CellPos at, (double X, double Y) offset) =>
        new(Xdr + name, new XElement(Xdr + "col", at.Col), new XElement(Xdr + "colOff", Whole(offset.X)), new XElement(Xdr + "row", at.Row), new XElement(Xdr + "rowOff", Whole(offset.Y)));

    private static string? DrawingPart(Sheet sheet, OoxmlPackage package) => sheet.Part is { } home && package.RelOfKind(home, "drawing") is { } rel && package.Has(rel.Target) ? rel.Target : null;

    /// <summary>Changes one thing that lies on a sheet; <paramref name="change"/> gets its anchor and the root it stands in.</summary>
    private void ChangeDrawing(string name, Sheet sheet, Drawing drawing, Area where, Action<XElement, XElement, OoxmlPackage, string> change)
    {
        CheckObjects(sheet);
        if (!drawing.CanChange)
        {
            throw new EditRefusedException("refused.drawing");
        }
        if (Book.Package is null || DrawingPart(sheet, Book.Package) is not { } part || Book.Package.Xml(part) is not { } root || Drawing.Anchors(root).ElementAtOrDefault(drawing.Index) is not { } anchor)
        {
            return;
        }
        Do(name, sheet, where, () =>
        {
            var package = Book.Package!.Clone();
            change(anchor, root, package, part);
            Book.SetPackage(package);
        }, drawing);
    }

    /// <summary>Moves or sizes something that lies on a sheet.</summary>
    /// <param name="byItself">The program does it, not the user: it happens by itself again when the edit it belongs to is played back.</param>
    public void PlaceDrawing(Sheet sheet, Drawing drawing, DrawingPlace place, bool resized, bool byItself = false)
    {
        using var note = byItself ? Note(sheet, [], () => null) : Note(sheet, drawing, name => new PlaceObjectStep(name, place, resized));
        ChangeDrawing(resized ? "undo.sizePicture" : "undo.movePicture", sheet, drawing, Area.Of(place.From.Row, place.From.Col), (anchor, root, package, part) =>
        {
            SetAnchor(anchor, place, resized);
            if (drawing.Slicer is null && Drawing.Content(anchor) is { } content)
            {
                if (!byItself)
                {
                    LetGo(sheet, drawing, content, place);
                }
                SetFrame(content, place, resized);
                if (resized && !byItself && Diagram.Read(content) is var (form, items))
                {
                    // Its letters go along with the room.
                    Remake(sheet, anchor, root, form, items, new ShapeBox(place.Corner.X, place.Corner.Y, place.Size.X, place.Size.Y));
                }
            }
            package.Set(part, root);
        });
    }

    /// <summary>Says in words what a picture shows; screen readers read this out.</summary>
    public void DescribeDrawing(Sheet sheet, Drawing drawing, string description)
    {
        description = description.Trim();
        using var note = Note(sheet, drawing, name => new DescribeObjectStep(name, description));
        note?.Keep();
        if (description != drawing.Description)
        {
            ChangeDrawing("undo.describePicture", sheet, drawing, Area.Of(drawing.From.Row, drawing.From.Col), (anchor, root, package, part) =>
            {
                Drawing.Content(anchor)?.Descendants().FirstOrDefault(e => e.Name.LocalName == "cNvPr")?.SetAttributeValue("descr", description.Length > 0 ? description : null);
                package.Set(part, root);
            });
        }
    }

    public void DeleteDrawing(Sheet sheet, Drawing drawing)
    {
        if (drawing.Slicer is { } name && Book.Slicers.Named(sheet, name) is { } slicer)
        {
            DeleteSlicer(slicer);
            return;
        }
        using var note = Note(sheet, drawing, name => new DeleteObjectStep(name));
        ChangeDrawing("undo.deletePicture", sheet, drawing, Area.Of(drawing.From.Row, drawing.From.Col), (anchor, root, package, part) =>
        {
            // Something new may stand there together with what older programs show instead.
            var whole = anchor.Ancestors().LastOrDefault(e => e.Name.LocalName == "AlternateContent") ?? anchor;
            whole.Remove();
            if (root.HasElements)
            {
                package.Set(part, root);
                UnlinkUnused(package, part, whole, root);
                return;
            }
            foreach (var rel in package.Rels(sheet.Part!).Where(r => r.Kind == "drawing").ToList())
            {
                Unlink(package, sheet.Part!, rel.Id);
            }
            Book.SetXml(sheet, "drawing", null);
        });
    }
}
