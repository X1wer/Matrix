// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Files;

public enum DrawingKind { Picture, Chart, Shape, Slicer, Other }

/// <summary>A shape that plays a recording of the workbook when it is pressed.</summary>
/// <param name="Id">Which recording.</param>
/// <param name="Text">What stands on it.</param>
public sealed record SheetButton(string Id, string Text);

/// <summary>Something that lies on a sheet: a picture, a chart, a shape. Distances are in EMU (914 400 to an inch).</summary>
public sealed record Drawing(string Name, DrawingKind Kind, byte[]? Image, CellPos From, (double X, double Y) FromOffset, CellPos? To, (double X, double Y) ToOffset, (double X, double Y) Size)
{
    /// <summary>Counted from the corner of the sheet, not from a cell.</summary>
    public bool IsAbsolute { get; init; }

    /// <summary>Which one it is among everything that lies on the sheet.</summary>
    public int Index { get; init; }

    /// <summary>The number the file has for it: unlike its place it stays when others come and go. 0 when there is none.</summary>
    public int Id { get; init; }

    /// <summary>It is there and not shown: a macro has hidden it, or somebody in Excel.</summary>
    public bool IsHidden { get; init; }

    /// <summary>Its height goes along with its width when somebody pulls at a corner: an icon, or a shape Excel was told so about.</summary>
    public bool KeepsRatio { get; init; }

    /// <summary>What it shows, in words, for those who cannot see it.</summary>
    public string Description { get; init; } = "";

    /// <summary>The part of the file that describes a chart, in the older or in the newer way.</summary>
    public string? ChartPart { get; init; }

    /// <summary>The name of the slicer or the timeline whose window it is.</summary>
    public string? Slicer { get; init; }

    /// <summary>The name of a button begins like this; the number of its recording follows. A name is what every program keeps.</summary>
    internal const string ButtonName = "MatrixButton:";

    /// <summary>What it plays, when it is a button.</summary>
    public SheetButton? Button { get; init; }

    /// <summary>The macro of Excel it is for ("[0]!Macro1"); null when there is none, or the file has no macros. Pressing it starts nothing by itself: the user is asked.</summary>
    public string? Macro { get; init; }

    /// <summary>What stands on a shape that is for a macro.</summary>
    public string MacroText { get; init; } = "";

    /// <summary>Where it leads when it is a link, as the file has it; a place in the workbook begins with "#". Nothing is opened by itself.</summary>
    public string? Link { get; init; }

    /// <summary>It is seen on paper, too.</summary>
    public bool Prints { get; init; } = true;

    /// <summary>It can be moved, sized and deleted without anything else in the file being concerned.</summary>
    public bool CanChange { get; init; }

    /// <summary>What lies on a sheet, the lowest first. Whatever cannot be read is left out: this is only for showing.</summary>
    public static List<Drawing> Of(Sheet sheet) => Read(sheet, false);

    /// <summary>The same, with what is there and not shown.</summary>
    internal static List<Drawing> All(Sheet sheet) => Read(sheet, true);

    /// <summary>More than this are not shown, and must not be made.</summary>
    internal const int Most = 2000;

    private static List<Drawing> Read(Sheet sheet, bool hidden)
    {
        var found = new List<Drawing>();
        if (sheet.Book.Package is not { } package || sheet.Part is not { } part || package.RelOfKind(part, "drawing") is not { } rel || package.Xml(rel.Target) is not { } root)
        {
            return found;
        }
        var index = -1;
        // The same picture may lie there a thousand times: it is taken out of the file once.
        var images = new Dictionary<string, byte[]?>();
        var hasMacros = Vba.VbaProject.PartOf(sheet.Book) is not null;
        foreach (var anchor in Anchors(root).Take(Most))
        {
            index++;
            var content = Content(anchor);
            var about = content?.Descendants().FirstOrDefault(e => e.Name.LocalName == "cNvPr");
            if (content is null)
            {
                continue;
            }
            // The buttons of the "Developer" tab are hidden here; what they are stands with the sheet.
            var isHidden = (string?)about?.Attribute("hidden") is "1" or "true";
            var number = int.TryParse((string?)about?.Attribute("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var no) ? no : 0;
            var isOld = isHidden && !(hidden && !IsControl(sheet, (string?)about!.Attribute("id")));
            var called = !hasMacros || content.Name.LocalName is not ("sp" or "pic") ? null : isOld ? MacroOfOldButton(sheet, package, (string?)about!.Attribute("id")) : (string?)content.Attribute("macro");
            var macro = Vba.VbaStarts.NameOf(called) is null ? null : called;
            if (isOld && macro is null)
            {
                continue;
            }
            byte[]? image = null;
            var kind = content.Name.LocalName switch
            {
                "pic" => DrawingKind.Picture,
                "graphicFrame" => ((string?)content.Descendants().FirstOrDefault(e => e.Name.LocalName == "graphicData")?.Attribute("uri") ?? "").Contains("chart", StringComparison.OrdinalIgnoreCase) ? DrawingKind.Chart : DrawingKind.Other,
                "contentPart" => DrawingKind.Other,
                _ => DrawingKind.Shape,
            };
            if (kind == DrawingKind.Picture && content.Descendants().FirstOrDefault(e => e.Name.LocalName == "blip")?.Attributes().FirstOrDefault(a => a.Name.LocalName == "embed")?.Value is { } id
                && package.Rel(rel.Target, id) is { External: false } picture)
            {
                if (!images.TryGetValue(picture.Target, out image))
                {
                    images[picture.Target] = image = package.Bytes(picture.Target);
                }
            }
            // The newer kinds (a waterfall, a map…) have another kind of link.
            var chart = kind == DrawingKind.Chart && content.Descendants().FirstOrDefault(e => e.Name.LocalName == "chart")?.Attributes().FirstOrDefault(a => a.Name.LocalName == "id")?.Value is { } link
                && package.Rel(rel.Target, link) is { External: false, Kind: "chart" or "chartEx" } plain ? plain.Target : null;
            string? slicer = null;
            if (kind == DrawingKind.Other && (string?)content.Descendants().FirstOrDefault(e => e.Name.LocalName is "slicer" or "timeslicer")?.Attribute("name") is { } window && sheet.Book.Slicers.Named(sheet, window) is not null)
            {
                (kind, slicer) = (DrawingKind.Slicer, window);
            }
            var keeps = kind == DrawingKind.Shape && content.Name.LocalName == "sp" && (string?)Child(content.Elements().FirstOrDefault(), "cNvSpPr")?.Elements().FirstOrDefault(e => e.Name.LocalName == "spLocks")?.Attribute("noChangeAspect") is "1" or "true";
            var (from, fromOffset) = Corner(anchor, "from");
            var (to, toOffset) = Corner(anchor, "to");
            var name = (string?)about?.Attribute("name") ?? "";
            var description = (string?)about?.Attribute("descr") ?? "";
            var button = content.Name.LocalName == "sp" && name.StartsWith(ButtonName, StringComparison.Ordinal) && name[ButtonName.Length..].Split(':')[0] is var recording && Macros.RecordingStore.IsId(recording)
                ? new SheetButton(recording, string.Join(" ", content.Descendants().Where(e => e.Name.LocalName == "t").Take(100).Select(e => e.Value)).Trim()) : null;
            var words = macro is not null && content.Name.LocalName == "sp" ? string.Join(" ", content.Descendants().Where(e => e.Name.LocalName == "t").Take(100).Select(e => e.Value)).Trim() : "";
            var prints = (string?)anchor.Elements().FirstOrDefault(e => e.Name.LocalName == "clientData")?.Attribute("fPrintsWithSheet") is not ("0" or "false");
            var led = Child(about, "hlinkClick") is not { } click ? null : click.Attributes().FirstOrDefault(a => a.Name.LocalName == "id")?.Value is { Length: > 0 } linkId && package.Rel(rel.Target, linkId) is { } there ? (there.External || there.IsPlace ? there.Target : null) : null;
            // What something still newer is made of hangs together with other parts.
            var simple = !isOld && about is not null && (kind is DrawingKind.Picture or DrawingKind.Chart or DrawingKind.Slicer || kind == DrawingKind.Shape && content.Name.LocalName is "sp" or "cxnSp" or "grpSp");
            if (anchor.Name.LocalName == "absoluteAnchor")
            {
                found.Add(new Drawing(name, kind, image, default, Pair(anchor, "pos", "x", "y"), null, default, Pair(anchor, "ext", "cx", "cy")) { IsAbsolute = true, KeepsRatio = keeps, Index = index, Description = description, ChartPart = chart, Slicer = slicer, CanChange = simple, Button = button, Macro = button is null ? macro : null, MacroText = words, Prints = prints, Link = led, Id = number, IsHidden = isHidden });
            }
            else if (from is { } start)
            {
                found.Add(new Drawing(name, kind, image, start, fromOffset, anchor.Name.LocalName == "twoCellAnchor" ? to : null, toOffset, Pair(anchor, "ext", "cx", "cy")) { KeepsRatio = keeps, Index = index, Description = description, ChartPart = chart, Slicer = slicer, CanChange = simple, Button = button, Macro = button is null ? macro : null, MacroText = words, Prints = prints, Link = led, Id = number, IsHidden = isHidden });
            }
        }
        return found;
    }

    /// <summary>What stands for a control of the "Developer" tab; the control itself is described with the sheet.</summary>
    private static bool IsControl(Sheet sheet, string? id) => sheet.Xml.Descendants().Any(e => e.Name.LocalName == "control" && (string?)e.Attribute("shapeId") == id);

    /// <summary>What a button of the "Developer" tab starts; null for the boxes and lists there, which would have to change something as well.</summary>
    private static string? MacroOfOldButton(Sheet sheet, OoxmlPackage package, string? id)
    {
        if (id is null || sheet.Xml.Descendants().FirstOrDefault(e => e.Name.LocalName == "control" && (string?)e.Attribute("shapeId") == id) is not { } control
            || control.Attributes().FirstOrDefault(a => a.Name.LocalName == "id" && a.Name.NamespaceName.Length > 0)?.Value is not { } link || package.Rel(sheet.Part!, link) is not { External: false, Kind: "ctrlProp" } rel
            || (string?)package.Xml(rel.Target)?.Attribute("objectType") != "Button")
        {
            return null;
        }
        return (string?)control.Elements().FirstOrDefault(e => e.Name.LocalName == "controlPr")?.Attribute("macro");
    }

    /// <summary>The places on the sheet, each with one thing on it.</summary>
    internal static IEnumerable<XElement> Anchors(XElement root) => Unwrap(root.Elements()).Where(e => e.Name.LocalName is "twoCellAnchor" or "oneCellAnchor" or "absoluteAnchor");

    internal static XElement? Child(XElement? e, string name) => e?.Elements().FirstOrDefault(x => x.Name.LocalName == name);

    internal static XElement? Content(XElement anchor) => Unwrap(anchor.Elements()).FirstOrDefault(e => e.Name.LocalName is "pic" or "graphicFrame" or "sp" or "cxnSp" or "grpSp" or "contentPart");

    private static IEnumerable<XElement> Unwrap(IEnumerable<XElement> elements) =>
        elements.SelectMany(e => e.Name.LocalName == "AlternateContent" ? (e.Elements().FirstOrDefault(x => x.Name.LocalName == "Choice") ?? e.Elements().FirstOrDefault())?.Elements() ?? [] : [e]);

    private static double Number(string? s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? Math.Clamp(v, 0, 1e10) : 0;

    private static (double, double) Pair(XElement anchor, string name, string x, string y)
    {
        var e = anchor.Elements().FirstOrDefault(a => a.Name.LocalName == name);
        return (Number((string?)e?.Attribute(x)), Number((string?)e?.Attribute(y)));
    }

    private static (CellPos?, (double, double)) Corner(XElement anchor, string name)
    {
        if (anchor.Elements().FirstOrDefault(a => a.Name.LocalName == name) is not { } e)
        {
            return (null, default);
        }
        double Part(string part) => Number(e.Elements().FirstOrDefault(x => x.Name.LocalName == part)?.Value.Trim());
        // A turned shape may look out of the sheet: Excel writes that as a distance before the first row or column.
        double Offset(string part) => double.TryParse(e.Elements().FirstOrDefault(x => x.Name.LocalName == part)?.Value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? Math.Clamp(v, -1e10, 1e10) : 0;
        return (new CellPos((int)Math.Min(Part("row"), A1.MaxRows - 1), (int)Math.Min(Part("col"), A1.MaxCols - 1)), (Offset("colOff"), Offset("rowOff")));
    }
}
