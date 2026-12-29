// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Xml.Linq;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;
using Matrix.Sheets.Shapes;

namespace Matrix.Sheets.Vba.Run;

/// <summary>Something in a group.</summary>
/// <param name="Group">The drawing it is a part of.</param>
/// <param name="Content">Its description.</param>
/// <param name="Shape">What it is without its looks; null for a group within the group.</param>
internal sealed record VbaGrouped(Drawing Group, XElement Content, ShapePart? Shape);

/// <summary>Shapes in groups, and lines that are tied to shapes, for macros. How Excel answers was measured ("shapes-tie", "shapes-group" in macros-by-excel.zip). What is in a group can be looked at, and is changed when it is out of it.</summary>
public sealed partial class VbaRunner
{
    /// <summary>What is in the groups of a sheet, by the numbers the file has for it.</summary>
    internal Dictionary<int, VbaGrouped> InGroups(Sheet sheet)
    {
        var all = DrawingsOn(sheet);
        if (_drawn.Grouped is { } known)
        {
            return known;
        }
        var found = new Dictionary<int, VbaGrouped>();
        if (all.Exists(d => d.Kind == DrawingKind.Shape) && AnchorsOf(sheet) is { } anchors)
        {
            var single = all.Select(d => d.Id).ToHashSet();
            foreach (var d in all.Where(d => d.Kind == DrawingKind.Shape && d.Index < anchors.Count))
            {
                if (Drawing.Content(anchors[d.Index]) is not { Name.LocalName: "grpSp" } group)
                {
                    continue;
                }
                foreach (var e in group.Descendants().Where(e => e.Name.LocalName is "sp" or "cxnSp" or "pic" or "graphicFrame" or "grpSp"))
                {
                    WorkGuard.Tick(5);
                    if (ShapePicture.AboutOf(e).Id is > 0 and var number && !single.Contains(number))
                    {
                        found.TryAdd(number, new VbaGrouped(d, e, e.Name.LocalName == "grpSp" ? null : ShapePicture.Bare(e)));
                    }
                }
            }
        }
        _drawn.Grouped = found;
        return found;
    }

    private static List<XElement>? AnchorsOf(Sheet sheet) => sheet.Book.Package is { } package && sheet.Part is { } home && package.RelOfKind(home, "drawing") is { } rel && package.Xml(rel.Target) is { } root ? [.. Drawing.Anchors(root)] : null;

    /// <summary>Set when it is in a group.</summary>
    internal VbaGrouped? InsideOf(VbaDrawn d) => DrawingsOn(d.Sheet).Exists(x => x.Id == d.Number) ? null : InGroups(d.Sheet).GetValueOrDefault(d.Number);

    /// <summary>The description of a drawing, or of a part of a group.</summary>
    internal XElement? ContentOf(VbaDrawn d) => InsideOf(d) is { } inside ? inside.Content : AnchorsOf(d.Sheet)?.ElementAtOrDefault(d.Now.Index) is { } anchor ? Drawing.Content(anchor) : null;

    internal DrawingKind KindOf(VbaDrawn d) => InsideOf(d) is { } inside ? inside.Content.Name.LocalName switch
    {
        "pic" => DrawingKind.Picture,
        "graphicFrame" => UriOf(inside.Content).Contains("chart", StringComparison.OrdinalIgnoreCase) ? DrawingKind.Chart : DrawingKind.Other,
        _ => DrawingKind.Shape,
    } : d.Now.Kind;

    private static string UriOf(XElement frame) => (string?)frame.Descendants().FirstOrDefault(e => e.Name.LocalName == "graphicData")?.Attribute("uri") ?? "";

    /// <summary>A diagram of words Excel has made.</summary>
    internal bool IsSmartArt(VbaDrawn d) => KindOf(d) == DrawingKind.Other && ContentOf(d) is { Name.LocalName: "graphicFrame" } frame && UriOf(frame).Contains("diagram", StringComparison.OrdinalIgnoreCase);

    internal string NameOf(VbaDrawn d) => InsideOf(d) is { } inside ? ShapePicture.AboutOf(inside.Content).Name : d.Now.Name;

    /// <summary>What a part of a group looks like.</summary>
    private ShapePart LookOf(Sheet sheet, VbaGrouped inside)
    {
        _drawn.Parts ??= ShapePicture.Of(sheet, _drawn.All!);
        var number = inside.Shape!.Id;
        return _drawn.Parts.GetValueOrDefault(inside.Group.Index)?.In(new ShapeBox(0, 0, 1, 1)).FirstOrDefault(p => p.Part.Id == number)?.Part ?? inside.Shape;
    }

    /// <summary>Where a part of a group lies on the sheet, in EMU.</summary>
    private PlacedShape PlacedOf(Sheet sheet, VbaGrouped inside)
    {
        var anchors = AnchorsOf(sheet);
        var (x, y, width, height) = SeenOf(sheet, inside.Group);
        var box = new ShapeBox(x * Point, y * Point, width * Point, height * Point);
        var number = ShapePicture.AboutOf(inside.Content).Id;
        return anchors?.ElementAtOrDefault(inside.Group.Index) is { } anchor && Drawing.Content(anchor) is { } group && ShapePicture.Bare(group)?.SeenIn(box).FirstOrDefault(p => p.Part.Id == number) is { } placed ? placed : throw Unsupported("GroupItems(…)");
    }

    // ---- Groups ----

    /// <summary>What is in a group, that of the groups within it as well.</summary>
    internal VbaDrawnList ItemsOf(VbaDrawn group)
    {
        if (KindOf(group) != DrawingKind.Shape || ContentOf(group) is not { Name.LocalName: "grpSp" })
        {
            throw new VbaError(1004);
        }
        var index = group.Now.Index;
        // Two with the same number could not be told apart, and one of them would be passed over.
        if (ContentOf(group)!.Descendants().Count(e => e.Name.LocalName is "sp" or "cxnSp" or "pic" or "graphicFrame") != InGroups(group.Sheet).Values.Count(g => g.Shape is not null && g.Group.Index == index))
        {
            throw Unsupported("GroupItems");
        }
        return new VbaDrawnList([.. InGroups(group.Sheet).Where(g => g.Value.Shape is not null && g.Value.Group.Index == index).Select(g => new VbaDrawn(VbaClasses.Shape, this, group.Sheet, g.Key))], VbaClasses.GroupShapes);
    }

    internal VbaDrawn GroupOf(VbaDrawn d) => InsideOf(d) is { } inside ? new VbaDrawn(VbaClasses.Shape, this, d.Sheet, inside.Group.Id) : throw new VbaError(1004);

    internal VbaDrawn Group(IReadOnlyList<VbaDrawn> all)
    {
        if (all.Count < 2)
        {
            throw new VbaError(1004);
        }
        var sheet = all[0].Sheet;
        var index = Editor.GroupShapes(sheet, [.. all.Select(d => d.Now)]);
        return Made(sheet, index, VbaClasses.Shape);
    }

    internal VbaDrawnList Ungroup(VbaDrawn group)
    {
        if (InsideOf(group) is null && (KindOf(group) != DrawingKind.Shape || ContentOf(group) is not { Name.LocalName: "grpSp" }))
        {
            throw new VbaError(-2147024891);
        }
        var sheet = group.Sheet;
        var made = Editor.UngroupShape(sheet, group.Now);
        group.End();
        Touch(sheet, Area.Of(0, 0));
        var all = DrawingsOn(sheet);
        return new VbaDrawnList([.. made.Select(i => all.Find(d => d.Index == i) ?? throw new VbaError(1004)).Select(d => new VbaDrawn(VbaClasses.Shape, this, sheet, d.Id))]);
    }

    // ---- Lines ----

    internal bool IsConnector(VbaDrawn d) => ContentOf(d) is { Name.LocalName: "cxnSp" };

    /// <summary>The line itself, without its looks. It is an error to ask this of something else.</summary>
    internal ShapePart Line(VbaDrawn d) => ContentOf(d) is { Name.LocalName: "cxnSp" } content && ShapePicture.Bare(content) is { } line ? line : throw new VbaError(NoDrawing);

    /// <summary>What one end of a line is tied to; null when it is loose.</summary>
    internal (VbaDrawn Shape, int Site)? TieOf(VbaDrawn line, bool isEnd)
    {
        var part = Line(line);
        if ((isEnd ? part.End : part.Begin) is not { } tie || !DrawingsOn(line.Sheet).Exists(d => d.Id == tie.Shape) && !InGroups(line.Sheet).ContainsKey(tie.Shape))
        {
            return null;
        }
        return (new VbaDrawn(VbaClasses.Shape, this, line.Sheet, tie.Shape), tie.Site + 1);
    }

    /// <summary>How many places something has for the ends of lines.</summary>
    private int SitesOf(VbaDrawn d) => ContentOf(d) is { } content && ShapePicture.Bare(content) is { Children: null, IsLine: false } part && BoxOf(d) is var box ? part.SitesIn(box.Width, box.Height).Count : 0;

    /// <summary>Ties one end of a line, or both; an end that is not spoken of stays as it is.</summary>
    internal void Tie(VbaDrawn line, LineEnd? begin, LineEnd? end)
    {
        _ = Line(line);
        var (sheet, now) = (line.Sheet, line.Now);
        var (from, to) = Editor.EndsOf(sheet, now);
        var (loose1, loose2) = Editor.SpotsOf(sheet, now);
        static LineEnd Of(LineEnd? asked, LineEnd now, LineEnd spot) => asked is not { } a ? now : a.IsLoose ? spot : a;
        Editor.TieLine(sheet, now, Of(begin, from, loose1), Of(end, to, loose2), mayMeet: true);
        Touch(sheet, Area.Of(0, 0));
    }

    /// <summary>The end of a line at a place of a shape a macro has named.</summary>
    internal LineEnd EndAt(VbaDrawn line, object? shape, object? site)
    {
        var target = shape as VbaDrawn ?? ((shape as VbaDrawnList)?.All is [var only] ? only : throw new VbaError(shape is VbaObject { IsNothing: true } ? 91 : 13));
        return target.Sheet == line.Sheet && !IsConnector(target) && Int(site) is >= 1 and var n && n <= SitesOf(target) ? LineEnd.On(target.Number, n - 1) : throw new VbaError(NoDrawing);
    }

    /// <summary>Ties a line whose both ends are tied to the places that are closest to each other.</summary>
    internal void Reroute(VbaDrawn line)
    {
        if (!IsConnector(line))
        {
            throw Unsupported("RerouteConnections");
        }
        if (TieOf(line, false) is not { } a || TieOf(line, true) is not { } b || a.Shape.Number == b.Shape.Number)
        {
            throw new VbaError(NoDrawing);
        }
        Tie(line, LineEnd.On(a.Shape.Number), LineEnd.On(b.Shape.Number));
    }
}
