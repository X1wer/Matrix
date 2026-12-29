// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Xml.Linq;
using Matrix.Sheets.Files;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Matrix.Sheets.Shapes;

namespace Matrix.Sheets.Editing;

/// <summary>Diagrams made of a list of words, and the program's own icons. Both are plain shapes in the file.</summary>
public sealed partial class Editor
{
    private Diagram.Settings DiagramSettings => new(Book.Styles.Colors, TextLanguage);

    /// <summary>The list as it is typed becomes a diagram on the sheet, over everything else.</summary>
    /// <returns>Which one it is among the drawings of the sheet.</returns>
    public int AddDiagram(Sheet sheet, DiagramForm form, string list, DrawingPlace place)
    {
        CheckObjects(sheet);
        var items = ItemsOf(list);
        if (!form.IsSound)
        {
            throw new EditRefusedException("refused.shapeKind");
        }
        // How much room it takes in the end is known only when it is laid out: the anchor is put around it afterwards.
        var (_, box) = Diagram.Make(Xdr, Dml, null, 2, form, items, place.Corner, place.Size, DiagramSettings);
        var whole = Room.PlaceOf(sheet, (box.X, box.Y), (box.Width, box.Height));
        using var note = Note(sheet, [], () => new DiagramStep(form, list, place, ""));
        var index = AddDrawing("undo.addDiagram", sheet, whole, (_, _, number) => Diagram.Make(Xdr, Dml, null, number, form, items, whole.Corner, place.Size, DiagramSettings).Group);
        note?.Add<DiagramStep>(s => s with { Made = Drawing.Of(sheet).FirstOrDefault(d => d.Index == index)?.Name ?? "" });
        return index;
    }

    private static List<DiagramItem> ItemsOf(string list)
    {
        var items = DiagramText.Read(Clean(list));
        if (items.Count == 0)
        {
            throw new EditRefusedException("refused.diagramEmpty");
        }
        if (items.Sum(i => (long)i.Text.Length) > DiagramText.MostLetters)
        {
            throw new EditRefusedException("refused.diagramLetters", DiagramText.MostLetters);
        }
        return items.Count > DiagramText.MostItems || !DiagramText.IsSound(items) ? throw new EditRefusedException("refused.diagramLong", DiagramText.MostItems) : items;
    }

    /// <summary>The form and the list of a diagram of this program; null when it is none, or when it can no longer be laid out from a list.</summary>
    public (DiagramForm Form, string List)? DiagramOf(Sheet sheet, Drawing drawing) =>
        Diagram.IsOne(drawing.Name) && AnchorOf(sheet, drawing) is { } anchor && Drawing.Content(anchor) is { } content && Diagram.Read(content) is var (form, items) ? (form, DiagramText.Write(items)) : null;

    /// <summary>It was made as a diagram here, whatever has become of it since.</summary>
    public static bool IsDiagram(Drawing drawing) => Diagram.IsOne(drawing.Name);

    /// <summary>Whether two names mean the same drawing: that of a diagram says what kind it is and how it is coloured as well, and that may have changed since.</summary>
    public static bool IsSameName(string a, string b) => a == b || Diagram.IsOne(a) && Diagram.IsOne(b) && a[a.LastIndexOf(':')..] == b[b.LastIndexOf(':')..];

    /// <summary>The words of a diagram Excel has made, as a list; empty when there are none, or it is something else.</summary>
    public string WordsOfDiagram(Sheet sheet, Drawing drawing) => WordsOfDiagram(sheet, drawing, out _);

    /// <summary>The same; it is told when there are more lines than one diagram here can have, and the rest is missing.</summary>
    public string WordsOfDiagram(Sheet sheet, Drawing drawing, out bool isCut)
    {
        isCut = false;
        if (drawing.Kind != DrawingKind.Other || Book.Package is not { } package || DrawingPart(sheet, package) is not { } part || AnchorOf(sheet, drawing) is not { } anchor
            || anchor.Descendants().FirstOrDefault(e => e.Name.LocalName == "relIds")?.Attributes().FirstOrDefault(a => a.Name.LocalName == "dm")?.Value is not { } id || package.Rel(part, id) is not { External: false } rel)
        {
            return "";
        }
        try
        {
            if (package.Xml(rel.Target) is not { } data)
            {
                return "";
            }
            var words = Diagram.WordsOf(data);
            isCut = words.Count > DiagramText.MostItems;
            return DiagramText.Write([.. words.Take(DiagramText.MostItems)]);
        }
        catch (Common.Files.FileOpenException)
        {
            return "";
        }
    }

    /// <summary>Lays out a diagram anew: with another list, in another form, or both. It stays where it is, and grows when the words need more room.</summary>
    public void ChangeDiagram(Sheet sheet, Drawing drawing, DiagramForm? form, string? list)
    {
        CheckObjects(sheet);
        if (DiagramOf(sheet, drawing) is not { } now)
        {
            throw new EditRefusedException("refused.diagramOther");
        }
        var items = list is null ? null : ItemsOf(list);
        if (form is { IsSound: false })
        {
            throw new EditRefusedException("refused.shapeKind");
        }
        using var note = Note(sheet, drawing, name => new ChangeDiagramStep(name, form, list));
        note?.Keep();
        if ((form ?? now.Form) == now.Form && (items is null || DiagramText.Write(items) == now.List))
        {
            return;
        }
        ChangeDrawing("undo.changeDiagram", sheet, drawing, Area.Of(drawing.From.Row, drawing.From.Col), (anchor, root, package, part) =>
        {
            var box = Room.BoxesOf(sheet, [drawing])[0];
            // Another kind may need another room, and so may more items: a row of steps is flat, two rows are not.
            box = form is not null && form.Kind != now.Form.Kind || items is not null && items.Count != DiagramText.Read(now.List).Count ? box with { Height = Math.Max(box.Height, box.Width * 0.5) } : box;
            Remake(sheet, anchor, root, form ?? now.Form, items ?? DiagramText.Read(now.List), box);
            package.Set(part, root);
        });
    }

    /// <summary>Lays out the diagram of an anchor in a box, and the anchor around what has come of it.</summary>
    private void Remake(Sheet sheet, XElement anchor, XElement root, DiagramForm form, IReadOnlyList<DiagramItem> items, ShapeBox seen)
    {
        var group = Drawing.Content(anchor)!;
        var bare = ShapePicture.Bare(group)!;
        var own = ShapePart.Lying(bare.Turn, seen);
        var number = FreeNumber(root);
        var a = FrameOf(group)?.Name.Namespace ?? Dml;
        var (_, box) = Diagram.Make(root.Name.Namespace, a, group, number, form, items, (own.X, own.Y), (own.Width, own.Height), DiagramSettings);
        // Its upper left corner stays, turned as it may be.
        var now = ShapePart.Lying(bare.Turn, box);
        var place = Room.PlaceOf(sheet, (seen.X, seen.Y), (now.Width, now.Height));
        SetAnchor(anchor, place, true);
        SetFrame(group, place, true);
    }

    /// <summary>Lays one of the program's own icons on a sheet, over everything else.</summary>
    /// <param name="sheet">The sheet.</param>
    /// <param name="icon">Its name in the table of icons.</param>
    /// <param name="place">Where it lies.</param>
    /// <param name="words">What it shows, for those who cannot see it.</param>
    /// <param name="look">How it differs from a usual one.</param>
    /// <returns>Which one it is among the drawings of the sheet.</returns>
    public int AddIcon(Sheet sheet, string icon, DrawingPlace place, string words, ShapeDress? look = null)
    {
        CheckObjects(sheet);
        look ??= new ShapeDress();
        if (!ShapeIcons.Knows(icon) || !look.IsSound)
        {
            throw new EditRefusedException("refused.shapeKind");
        }
        words = Clean(words);
        using var note = Note(sheet, [], () => new IconStep(icon, words, look, place, ""));
        var index = AddDrawing("undo.addIcon", sheet, place, (_, _, number) =>
        {
            var names = Drawing.All(sheet).Select(d => d.Name).ToHashSet();
            var shape = ShapeEdit.MakeIcon(Xdr, icon, number, FreeShapeName(names, 4, number), words, new ShapePose(0, false, false, place.Corner, place.Size), TextLanguage);
            ShapeEdit.Dress(shape, look);
            return shape;
        });
        note?.Add<IconStep>(s => s with { Made = Drawing.Of(sheet).FirstOrDefault(d => d.Index == index)?.Name ?? "" });
        return index;
    }
}
