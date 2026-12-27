// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Editing;

/// <summary>What the user chooses of small charts in cells.</summary>
public sealed record SparkLook(SparkKind Kind)
{
    /// <summary>The colour of the line or the columns; null for the first one of the theme.</summary>
    public Rgb? Color { get; init; }

    /// <summary>The largest and the smallest value, the ends, and what is below zero stand out.</summary>
    public bool High { get; init; }

    public bool Low { get; init; }

    public bool Ends { get; init; }

    public bool Negative { get; init; }

    /// <summary>A dot at every value of a line.</summary>
    public bool Dots { get; init; }

    /// <summary>All of them have the same scale, so they can be compared with each other.</summary>
    public bool SameScale { get; init; }

    public static SparkLook Of(SparkGroup g, Palette palette) => new(g.Kind)
    {
        Color = g.Color == palette.Theme(4) ? null : g.Color, High = g.High is not null, Low = g.Low is not null, Ends = g.First is not null || g.Last is not null, Negative = g.Negative is not null, Dots = g.Markers is not null,
        SameScale = g is { Min: SparkEnd.Group, Max: SparkEnd.Group },
    };

    /// <summary>What stands out from the rest.</summary>
    internal static readonly Rgb Special = new(0xC00000);

    /// <summary>What such a chart will look like.</summary>
    public SparkGroup Group(Palette palette) => new(Kind)
    {
        Color = Color ?? palette.Theme(4), High = High ? Special : null, Low = Low ? Special : null, First = Ends ? Special : null, Last = Ends ? Special : null, Negative = Negative ? Special : null,
        Markers = Dots && Kind == SparkKind.Line ? palette.Theme(4) : null, Axis = Negative ? Rgb.Black : null, Weight = 1.5, Missing = Charts.Missing.Gap, Min = SameScale ? SparkEnd.Group : SparkEnd.Own, Max = SameScale ? SparkEnd.Group : SparkEnd.Own,
    };
}

/// <summary>Changes the small charts in the XML of a sheet; what this program does not know of them stays.</summary>
internal sealed class SparkEdit(Workbook book, Sheet sheet)
{
    private const string Extension = "{05C60535-1F16-4fd2-B633-F4F36F0B64E0}";
    private static readonly XNamespace X14 = FormatRule.X14, Xm = FormatRule.Xm;

    /// <summary>The extensions Excel has before this one, in its fixed order: rules, then checks.</summary>
    private static readonly string[] Before = ["{78C0D931-6437-407d-A8EE-F0AAD7539E65}", "{CCE6A557-97BC-4b89-ADB6-D9C93CAAB3DF}"];

    private readonly XElement _xml = new(sheet.Xml);
    private bool _changed;

    public static IEnumerable<XElement> Sparks(XElement xml) => xml.Elements().Where(e => e.Name.LocalName == "extLst").Descendants().Where(e => e.Name.LocalName == "sparkline");

    public static CellPos? At(XElement spark) => spark.Elements().FirstOrDefault(e => e.Name.LocalName == "sqref") is { } place && A1.Ranges(place.Value) is [var a, ..] ? a.TopLeft : null;

    public static string Source(XElement spark) => spark.Elements().FirstOrDefault(e => e.Name.LocalName == "f")?.Value ?? "";

    public static XElement GroupOf(XElement spark) => spark.Ancestors().First(e => e.Name.LocalName == "sparklineGroup");

    /// <summary>Takes away the ones in an area.</summary>
    public void Clear(Func<CellPos, bool> where)
    {
        foreach (var s in Sparks(_xml).Where(s => At(s) is { } at && where(at)).ToList())
        {
            s.Remove();
            _changed = true;
        }
    }

    /// <summary>A group with the look given, drawn from these places.</summary>
    public void Add(SparkLook look, IEnumerable<(string Source, CellPos At)> sparks)
    {
        var group = new XElement(X14 + "sparklineGroup", new XAttribute("displayEmptyCellsAs", "gap"));
        Dress(group, look);
        Add(group, sparks);
    }

    /// <summary>The same look as another group, for other cells.</summary>
    public void AddLike(XElement group, IEnumerable<(string Source, CellPos At)> sparks)
    {
        var copy = new XElement(group);
        copy.Elements().Where(e => e.Name.LocalName == "sparklines").Remove();
        // Its identity stays with the first one.
        copy.Attributes().Where(a => a.Name.LocalName == "uid").Remove();
        Add(copy, sparks);
    }

    private void Add(XElement group, IEnumerable<(string Source, CellPos At)> sparks)
    {
        var all = sparks.ToList();
        if (all.Count == 0)
        {
            return;
        }
        var places = all.Select(s => s.At).ToHashSet();
        Clear(places.Contains);
        group.Add(new XElement(X14 + "sparklines", all.Select(s => new XElement(X14 + "sparkline", new XElement(Xm + "f", s.Source), new XElement(Xm + "sqref", s.At.ToString())))));
        Groups().Add(group);
        _changed = true;
    }

    private XElement Groups()
    {
        if (_xml.Elements().Where(e => e.Name.LocalName == "extLst").Descendants().FirstOrDefault(e => e.Name.LocalName == "sparklineGroups") is { } there)
        {
            return there;
        }
        var groups = new XElement(X14 + "sparklineGroups", new XAttribute(XNamespace.Xmlns + "xm", Xm.NamespaceName));
        var list = _xml.Element(sheet.N + "extLst");
        if (list is null)
        {
            Sheet.Insert(_xml, list = new XElement(sheet.N + "extLst"));
        }
        var part = new XElement(sheet.N + "ext", new XAttribute("uri", Extension), new XAttribute(XNamespace.Xmlns + "x14", X14.NamespaceName), groups);
        if (list.Elements().LastOrDefault(e => Before.Contains((string?)e.Attribute("uri"), StringComparer.OrdinalIgnoreCase)) is { } before)
        {
            before.AddAfterSelf(part);
        }
        else
        {
            list.AddFirst(part);
        }
        return groups;
    }

    /// <summary>Gives every group that has one of these cells another look. The whole group: they are to look alike.</summary>
    public void Change(Func<CellPos, bool> where, Action<XElement> change)
    {
        foreach (var g in Sparks(_xml).Where(s => At(s) is { } at && where(at)).Select(GroupOf).Distinct().ToList())
        {
            var before = new XElement(g);
            change(g);
            _changed |= !XNode.DeepEquals(before, g);
        }
    }

    private static readonly string[] ColorOrder = ["colorSeries", "colorNegative", "colorAxis", "colorMarkers", "colorFirst", "colorLast", "colorHigh", "colorLow"];

    public static void Dress(XElement group, SparkLook look)
    {
        void Flag(string name, bool on) => group.SetAttributeValue(name, on ? "1" : null);
        group.SetAttributeValue("type", look.Kind switch { SparkKind.Column => "column", SparkKind.WinLoss => "stacked", _ => null });
        Flag("markers", look.Dots && look.Kind == SparkKind.Line);
        Flag("high", look.High);
        Flag("low", look.Low);
        Flag("first", look.Ends);
        Flag("last", look.Ends);
        Flag("negative", look.Negative);
        // Zero is worth a line of its own where there is something below it.
        Flag("displayXAxis", look.Negative);
        group.SetAttributeValue("minAxisType", look.SameScale ? "group" : null);
        group.SetAttributeValue("maxAxisType", look.SameScale ? "group" : null);
        if (group.Attribute("lineWeight") is null && look.Kind == SparkKind.Line)
        {
            // Excel's own line is hardly to be seen.
            group.SetAttributeValue("lineWeight", "1.5");
        }
        foreach (var name in ColorOrder)
        {
            var old = group.Elements().FirstOrDefault(e => e.Name.LocalName == name);
            if (old is not null && name != "colorSeries")
            {
                continue;
            }
            object[] color = name switch
            {
                "colorSeries" => look.Color is { } c ? [new XAttribute("rgb", "FF" + c.Hex)] : [new XAttribute("theme", 4)],
                "colorAxis" => [new XAttribute("rgb", "FF000000")],
                "colorMarkers" => [new XAttribute("theme", 4)],
                _ => [new XAttribute("rgb", "FF" + SparkLook.Special.Hex)],
            };
            var e = new XElement(X14 + name, color);
            if (old is not null)
            {
                old.ReplaceWith(e);
            }
            else if (group.Elements().LastOrDefault(x => Array.IndexOf(ColorOrder, x.Name.LocalName) is var i && i >= 0 && i < Array.IndexOf(ColorOrder, name)) is { } before)
            {
                before.AddAfterSelf(e);
            }
            else
            {
                group.AddFirst(e);
            }
        }
    }

    public void Save()
    {
        if (!_changed)
        {
            return;
        }
        foreach (var name in (string[])["sparklines", "sparklineGroup", "sparklineGroups", "ext", "extLst"])
        {
            _xml.Descendants().Where(e => e.Name.LocalName == name && (!e.HasElements || name == "sparklineGroup" && !e.Elements().Any(x => x.Name.LocalName == "sparklines")) && (name is not ("ext" or "extLst") || e.Parent == _xml || e.Parent?.Parent == _xml)).ToList().ForEach(e => e.Remove());
        }
        book.SetXml(sheet, _xml);
    }

    /// <summary>The address of a small chart for another cell: as far away from it as before, on the same sheet. Null when that is outside of the sheet.</summary>
    public static string? Moved(string source, int down, int right)
    {
        if (!Parser.TryParse(source, FormulaSyntax.InFile, 0, 0, out var tree))
        {
            return source;
        }
        var lost = false;
        var now = Rewriter.Rewrite(tree!, n =>
        {
            if (n is not AreaNode a || a.At(0, 0) is not { } area)
            {
                return n;
            }
            long row1 = area.Row1 + (area.IsWholeCols ? 0L : down), row2 = area.Row2 + (area.IsWholeCols ? 0L : down), col1 = area.Col1 + (area.IsWholeRows ? 0L : right), col2 = area.Col2 + (area.IsWholeRows ? 0L : right);
            if (row1 < 0 || col1 < 0 || row2 >= A1.MaxRows || col2 >= A1.MaxCols)
            {
                lost = true;
                return n;
            }
            return AreaNode.From(a.Sheet, new Area((int)row1, (int)col1, (int)row2, (int)col2), a.Shape, (a.Row1.Abs, a.Col1.Abs, a.Row2.Abs, a.Col2.Abs), 0, 0);
        });
        return lost ? null : Printer.Print(now, FormulaSyntax.InFile, 0, 0);
    }
}
