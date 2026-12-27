// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Xml.Linq;
using Matrix.Sheets.Formats;

namespace Matrix.Sheets.Model;

/// <summary>
/// The named styles of the workbook. A format of a cell names the style it is made of ("xfId") and still says everything itself; "applyFont" and its likes tell which parts
/// are the cell's own. So a style that changes changes the rest of them.
/// </summary>
public sealed partial class StyleTable
{
    /// <summary>The parts of a format: the attribute (or element) that holds it, and the one that says whose it is.</summary>
    private static readonly (string Name, string Applied, bool IsElement)[] Groups =
        [("numFmtId", "applyNumberFormat", false), ("fontId", "applyFont", false), ("fillId", "applyFill", false), ("borderId", "applyBorder", false), ("alignment", "applyAlignment", true), ("protection", "applyProtection", true)];

    /// <summary>The list with the names, as the file has it.</summary>
    internal XElement? CellStylesXml => Part("cellStyles");

    internal void SetCellStyles(XElement list)
    {
        if (Part("cellStyles") is null)
        {
            Insert("cellStyles");
        }
        Part("cellStyles")!.ReplaceWith(list);
        _named = null;
        Changed = true;
    }

    private (bool Hungarian, List<NamedStyle> List)? _named;

    /// <summary>The styles to choose from, those of the file first by their own words, then what Excel has beside them.</summary>
    internal IReadOnlyList<NamedStyle> Named(bool hungarian, Func<int, string> accounting)
    {
        if (_named is { } known && known.Hungarian == hungarian)
        {
            return known.List;
        }
        var list = new List<NamedStyle>();
        foreach (var e in (Part("cellStyles") ?? OrdinaryOnly()).Elements())
        {
            var (xf, builtIn) = (Int(e, "xfId", -1), int.TryParse((string?)e.Attribute("builtinId"), out var id) ? id : (int?)null);
            if (Entry("cellStyleXfs", xf) is not { } xml || builtIn is { } b && BuiltInCellStyles.IsHidden(b) || Sheet.Flag(e, "hidden", false) || list.Exists(s => s.BuiltIn == builtIn && builtIn is not null))
            {
                continue;
            }
            var one = builtIn is { } n ? BuiltInCellStyles.Find(n) : null;
            var name = one is null ? TableInfo.Unescape((string?)e.Attribute("name") ?? "") : hungarian ? one.Hungarian : one.English;
            if (name.Length > 0)
            {
                list.Add(new NamedStyle(name, one is null ? null : builtIn, one?.Group ?? StyleGroup.Own, Alone(xml)) { Xf = xf });
            }
        }
        list.AddRange(BuiltInCellStyles.All.Prepend(BuiltInCellStyles.Normal).Where(o => !list.Exists(s => s.BuiltIn == o.Id)).Select(o => new NamedStyle(hungarian ? o.Hungarian : o.English, o.Id, o.Group, LookOf(o, accounting))).ToList());
        var order = BuiltInCellStyles.All.Select((o, i) => (o.Id, i)).ToDictionary(o => o.Id, o => o.i);
        list = [.. list.OrderBy(s => s.BuiltIn is { } b ? b == 0 ? -1 : order.GetValueOrDefault(b, 1000) : 2000).ThenBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase)];
        _named = (hungarian, list);
        return list;
    }

    /// <summary>The style a format is made of.</summary>
    internal NamedStyle? NameOf(int id, bool hungarian, Func<int, string> accounting) => Entry("cellXfs", id) is { } xf ? Named(hungarian, accounting).FirstOrDefault(s => s.Xf >= 0 && s.Xf == Int(xf, "xfId")) : null;

    /// <summary>What a cell looks like that has only this style: what the style leaves out is that of an ordinary cell.</summary>
    private CellStyle Alone(XElement style)
    {
        var xf = new XElement(Entry("cellXfs", 0)!);
        Take(xf, style, all: false);
        return Read(xf);
    }

    private CellStyle LookOf(BuiltInCellStyles.One one, Func<int, string> accounting)
    {
        Edge Line(string side) => one.Lines.FirstOrDefault(l => l.Side == side) is { Side: not null } l ? new Edge(l.Line, Colors.Read(l.Color.Xml("color"))) : default;
        var plain = _styles[0];
        return plain with
        {
            Bold = one.Bold, Italic = one.Italic, FontSize = one.Size ?? plain.FontSize, Color = one.Ink == new BuiltInCellStyles.Tone(1) ? null : Colors.Read(one.Ink.Xml("color")), FontName = one.Major ? MajorFont ?? plain.FontName : plain.FontName,
            Fill = one.Fill is { } f ? Colors.Read(f.Xml("color")) : null, Left = Line("left"), Right = Line("right"), Top = Line("top"), Bottom = Line("bottom"), Format = one.Format is { } n ? FormatFor(n, accounting) : plain.Format,
        };
    }

    private static string FormatFor(int number, Func<int, string> accounting) => number switch { 44 => accounting(2), 42 => accounting(0), _ => BuiltInFormats.Code(number) };

    /// <summary>The font of headings in the theme; null when there is none.</summary>
    internal string? MajorFont { get; private set; }

    // ---- Formats and their styles ----

    private static bool Speaks(XElement style, string applied) => Sheet.Flag(style, applied, true);

    /// <summary>Takes over from a style what it speaks of.</summary>
    /// <param name="xf">The format of a cell.</param>
    /// <param name="style">The style.</param>
    /// <param name="all">Also what is the cell's own; otherwise only what it has from its style.</param>
    private static void Take(XElement xf, XElement style, bool all)
    {
        foreach (var (name, applied, isElement) in Groups)
        {
            if (Speaks(style, applied) && (all || !Sheet.Flag(xf, applied, false)))
            {
                if (isElement)
                {
                    xf.Element(N + name)?.Remove();
                    if (style.Element(N + name) is { } given)
                    {
                        // Alignment, protection, and then what else there is.
                        var copy = new XElement(given);
                        if (name == "protection" && xf.Element(N + "alignment") is { } before)
                        {
                            before.AddAfterSelf(copy);
                        }
                        else
                        {
                            xf.AddFirst(copy);
                        }
                    }
                }
                else
                {
                    xf.SetAttributeValue(name, Int(style, name));
                }
                xf.SetAttributeValue(applied, null);
                continue;
            }
            Mark(xf, style, name, applied, isElement);
        }
    }

    /// <summary>What differs from the style is said to be the cell's own.</summary>
    private static void Mark(XElement xf, XElement style, string name, string applied, bool isElement)
    {
        var differs = isElement ? !(xf.Element(N + name) is null && style.Element(N + name) is null || XNode.DeepEquals(xf.Element(N + name), style.Element(N + name))) : Int(xf, name) != Int(style, name);
        xf.SetAttributeValue(applied, differs ? 1 : null);
    }

    /// <summary>A format with a named style put over it.</summary>
    internal int WithNamed(int id, NamedStyle style)
    {
        var xf = new XElement(Entry("cellXfs", id >= 0 && id < _styles.Count ? id : 0)!);
        Take(xf, Entry("cellStyleXfs", style.Xf)!, all: true);
        xf.SetAttributeValue("xfId", style.Xf);
        return Known(xf);
    }

    /// <summary>A format made of a style that has changed; others stay.</summary>
    internal int Follow(int id, int old, NamedStyle now)
    {
        if (Entry("cellXfs", id) is not { } was || Int(was, "xfId") != old)
        {
            return id;
        }
        var xf = new XElement(was);
        // Some programs leave out the marks of what is the cell's own: what differs from the old style is.
        foreach (var (name, applied, isElement) in Groups)
        {
            if (!Sheet.Flag(xf, applied, false))
            {
                Mark(xf, Entry("cellStyleXfs", old)!, name, applied, isElement);
            }
        }
        Take(xf, Entry("cellStyleXfs", now.Xf)!, all: false);
        xf.SetAttributeValue("xfId", now.Xf);
        return Known(xf);
    }

    /// <summary>A format made of a style that goes: it looks as before, and is made of the ordinary one.</summary>
    internal int Leave(int id, int old)
    {
        if (Entry("cellXfs", id) is not { } was || Int(was, "xfId") != old || old == 0)
        {
            return id;
        }
        var xf = new XElement(was);
        foreach (var (name, applied, isElement) in Groups)
        {
            Mark(xf, Entry("cellStyleXfs", 0) ?? new XElement(N + "xf"), name, applied, isElement);
        }
        xf.SetAttributeValue("xfId", 0);
        return Known(xf);
    }

    internal bool HasSameFont(int a, int b) => a == b || Int(Entry("cellXfs", a), "fontId") == Int(Entry("cellXfs", b), "fontId");

    // ---- New ones in the list ----

    /// <summary>What a file without a list means: there is the ordinary style, and no other.</summary>
    private static XElement OrdinaryOnly() => new(N + "cellStyles", new XElement(N + "cellStyle", new XAttribute("name", "Normal"), new XAttribute("xfId", 0), new XAttribute("builtinId", 0)));

    /// <summary>The names in the file itself, which may be in another language than those that are shown.</summary>
    internal bool HasName(string name) => Part("cellStyles")?.Elements().Any(e => string.Equals(TableInfo.Unescape((string?)e.Attribute("name") ?? ""), name, StringComparison.OrdinalIgnoreCase)) == true;

    private static bool IsEntryOf(XElement e, NamedStyle style) => Int(e, "xfId", -1) == style.Xf && (style.BuiltIn is { } b ? Int(e, "builtinId", -1) == b : e.Attribute("builtinId") is null && TableInfo.Unescape((string?)e.Attribute("name") ?? "") == style.Name);

    /// <summary>Another name in the list means the same format: some programs write such files, and earlier versions of this one did.</summary>
    internal bool IsShared(NamedStyle style) => Part("cellStyles")?.Elements().Count(e => Int(e, "xfId", -1) == style.Xf) > 1;

    private XElement ListWith(string name, int xf, int? builtIn, NamedStyle? old)
    {
        var list = Part("cellStyles") is { } given ? new XElement(given) : OrdinaryOnly();
        if (old is not null && list.Elements().FirstOrDefault(e => IsEntryOf(e, old)) is { } there)
        {
            there.SetAttributeValue("xfId", xf);
        }
        else
        {
            list.Add(new XElement(N + "cellStyle", new XAttribute("name", TableInfo.Escape(name)), new XAttribute("xfId", xf), builtIn is null ? null : new XAttribute("builtinId", builtIn)));
        }
        list.SetAttributeValue("count", list.Elements().Count());
        return list;
    }

    /// <summary>One of Excel's styles for the file: its place in the list, and the list with it.</summary>
    internal (XElement List, NamedStyle Made) Listing(NamedStyle style)
    {
        var one = BuiltInCellStyles.Find(style.BuiltIn!.Value)!;
        if (style.BuiltIn == 0 && Part("cellStyles")?.Elements().Any(e => Int(e, "xfId", -1) == 0) != true)
        {
            // The ordinary one is always the first, whether the list names it or not.
            return (ListWith(style.Name, 0, 0, null), style with { Xf = 0 });
        }
        var font = new XElement(FontOf(0));
        if (one.HasFont)
        {
            font = ChangedFont(font, new StyleChange { Bold = one.Bold, Italic = one.Italic, Strike = false, Underline = Underline.None, Raise = Raise.None, FontSize = one.Size });
            Child(font, "color", one.Ink.Xml("color"));
            if (one.Major && MajorFont is { } major)
            {
                Child(font, "name", new XElement(N + "name", new XAttribute("val", major)));
                Child(font, "scheme", new XElement(N + "scheme", new XAttribute("val", "major")));
            }
        }
        var border = new XElement(N + "border", new[] { "left", "right", "top", "bottom" }.Select(side =>
        {
            var line = one.Lines.FirstOrDefault(l => l.Side == side);
            return new XElement(N + side, line.Side is null ? null : new XAttribute("style", line.Line.ToString().ToLowerInvariant()), line.Side is null ? null : line.Color.Xml("color"));
        }), new XElement(N + "diagonal"));
        XAttribute? Not(string applied, bool speaks) => speaks ? null : new XAttribute(applied, 0);
        var xf = new XElement(N + "xf", new XAttribute("numFmtId", one.Format is null ? 0 : FormatNumber(style.Look.Format)), new XAttribute("fontId", Place("fonts", font)),
            new XAttribute("fillId", one.Fill is { } f ? Place("fills", new XElement(N + "fill", new XElement(N + "patternFill", new XAttribute("patternType", "solid"), f.Xml("fgColor")))) : 0),
            new XAttribute("borderId", one.Lines.Length > 0 ? Place("borders", border) : 0),
            Not("applyNumberFormat", one.Format is not null), Not("applyFont", one.HasFont), Not("applyFill", one.Fill is not null), Not("applyBorder", one.Lines.Length > 0), Not("applyAlignment", false), Not("applyProtection", false));
        var place = Place("cellStyleXfs", xf);
        return (ListWith(style.Name, place, style.BuiltIn, null), style with { Xf = place });
    }

    /// <summary>A style made of a format; it speaks of what the format says, not of what is ordinary on it.</summary>
    internal (XElement List, NamedStyle Made) Listing(string name, int id, NamedStyle? old)
    {
        var from = Entry("cellXfs", id >= 0 && id < _styles.Count ? id : 0)!;
        var plain = Entry("cellXfs", 0)!;
        var xf = new XElement(N + "xf", from.Attributes().Where(a => a.Name.LocalName is "numFmtId" or "fontId" or "fillId" or "borderId"), from.Element(N + "alignment"));
        void Not(string applied, bool speaks) => xf.SetAttributeValue(applied, speaks ? null : 0);
        Not("applyNumberFormat", Int(from, "numFmtId") != 0);
        Not("applyFont", Int(from, "fontId") != Int(plain, "fontId"));
        Not("applyFill", Int(from, "fillId") != 0);
        Not("applyBorder", Int(from, "borderId") != 0);
        Not("applyAlignment", from.Element(N + "alignment") is not null);
        Not("applyProtection", false);
        // A place of its own, also when another style looks the same: a cell knows its style by the place only.
        var place = Append("cellStyleXfs", xf);
        return (ListWith(name, place, null, old), new NamedStyle(name, null, StyleGroup.Own, Alone(xf)) { Xf = place });
    }

    internal XElement Without(NamedStyle style)
    {
        var list = new XElement(Part("cellStyles")!);
        list.Elements().Where(e => IsEntryOf(e, style)).Remove();
        list.SetAttributeValue("count", list.Elements().Count());
        return list;
    }
}
