// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Model;
using static Matrix.Sheets.Files.Binary.Make;

namespace Matrix.Sheets.Files.Foreign;

/// <summary>A line of a cell, by the name it has in a new file; without a colour it is black by itself.</summary>
internal readonly record struct NewEdge(string Style, int? Color);

/// <summary>How letters look. What a file does not say is null, so that one can be laid over another.</summary>
internal sealed record NewFont
{
    public string? Name { get; init; }

    public double? Size { get; init; }

    public bool? Bold { get; init; }

    public bool? Italic { get; init; }

    public bool? Strike { get; init; }

    /// <summary>"none", "single", "double", "singleAccounting", "doubleAccounting".</summary>
    public string? Underline { get; init; }

    /// <summary>"superscript", "subscript", "baseline".</summary>
    public string? Raised { get; init; }

    /// <summary>-1 for the colour of the system.</summary>
    public int? Color { get; init; }

    public NewFont Over(NewFont under) => new()
    {
        Name = Name ?? under.Name, Size = Size ?? under.Size, Bold = Bold ?? under.Bold, Italic = Italic ?? under.Italic, Strike = Strike ?? under.Strike,
        Underline = Underline ?? under.Underline, Raised = Raised ?? under.Raised, Color = Color ?? under.Color,
    };
}

/// <summary>Everything a file of another program says about the look of a cell, or of its style; null is what it leaves open.</summary>
internal sealed record NewLook
{
    public NewFont Font { get; init; } = new();

    /// <summary>-1 for none.</summary>
    public int? Fill { get; init; }

    /// <summary>The name of a pattern other than a plain ground.</summary>
    public string? Pattern { get; init; }

    public int? PatternColor { get; init; }

    public NewEdge? Left { get; init; }

    public NewEdge? Right { get; init; }

    public NewEdge? Top { get; init; }

    public NewEdge? Bottom { get; init; }

    public NewEdge? Rising { get; init; }

    public NewEdge? Falling { get; init; }

    public string? Across { get; init; }

    public string? Down { get; init; }

    /// <summary>As a new file has it: 0 to 90 upwards, 91 to 180 downwards, 255 for letters below each other.</summary>
    public int? Turn { get; init; }

    public bool? Wraps { get; init; }

    public bool? Shrinks { get; init; }

    public int? Indent { get; init; }

    /// <summary>1 from the left, 2 from the right.</summary>
    public int? Direction { get; init; }

    public string? Format { get; init; }

    public bool? IsOpen { get; init; }

    public bool? HidesFormula { get; init; }

    public NewLook Over(NewLook under) => new()
    {
        Font = Font.Over(under.Font), Fill = Fill ?? under.Fill, Pattern = Fill is null && Pattern is null ? under.Pattern : Pattern, PatternColor = PatternColor ?? under.PatternColor,
        Left = Left ?? under.Left, Right = Right ?? under.Right, Top = Top ?? under.Top, Bottom = Bottom ?? under.Bottom, Rising = Rising ?? under.Rising, Falling = Falling ?? under.Falling,
        Across = Across ?? under.Across, Down = Down ?? under.Down, Turn = Turn ?? under.Turn, Wraps = Wraps ?? under.Wraps, Shrinks = Shrinks ?? under.Shrinks, Indent = Indent ?? under.Indent,
        Direction = Direction ?? under.Direction, Format = Format ?? under.Format, IsOpen = IsOpen ?? under.IsOpen, HidesFormula = HidesFormula ?? under.HidesFormula,
    };

    /// <summary>The same look, whether a file says the usual or nothing.</summary>
    public NewLook Settled()
    {
        static bool? If(bool? on) => on == true ? true : null;
        static NewEdge? Seen(NewEdge? e) => e is { Style: not "none" } ? e : null;
        var fill = Fill is >= 0 ? Fill : null;
        return this with
        {
            Font = Font with { Bold = If(Font.Bold), Italic = If(Font.Italic), Strike = If(Font.Strike), Underline = Font.Underline == "none" ? null : Font.Underline, Raised = Font.Raised == "baseline" ? null : Font.Raised, Color = Font.Color is >= 0 ? Font.Color : null },
            Fill = fill, Pattern = Pattern is "none" or "solid" ? null : Pattern, PatternColor = Pattern is "none" or "solid" or null ? null : PatternColor, Left = Seen(Left), Right = Seen(Right), Top = Seen(Top), Bottom = Seen(Bottom), Rising = Seen(Rising), Falling = Seen(Falling),
            Across = Across == "general" ? null : Across, Down = Down == "bottom" ? null : Down, Turn = Turn == 0 ? null : Turn, Wraps = If(Wraps), Shrinks = If(Shrinks), Indent = Indent is > 0 ? Indent : null, Format = Format is "General" or "" ? null : Format,
            IsOpen = If(IsOpen), HidesFormula = If(HidesFormula),
        };
    }
}

/// <summary>Collects the looks of cells, and makes the part with the styles of a new workbook of them.</summary>
internal sealed class NewLooks
{
    /// <summary>No program makes so many by itself, and Excel takes no more.</summary>
    private const int Most = 60_000;

    private readonly List<XElement> _fonts = [];
    private readonly List<XElement> _fills = [];
    private readonly List<XElement> _borders = [];
    private readonly List<XElement> _cells = [];
    private readonly List<XElement> _rules = [];
    private readonly Dictionary<string, int> _formats = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _places = new(StringComparer.Ordinal);
    private readonly Dictionary<NewLook, int> _known = [];

    /// <param name="plain">What cells look like that say nothing.</param>
    public NewLooks(NewLook plain)
    {
        Plain = plain;
        // The first two grounds mean the same in every file.
        Place("fill", _fills, E("fill", E("patternFill", new XAttribute("patternType", "none"))));
        Place("fill", _fills, E("fill", E("patternFill", new XAttribute("patternType", "gray125"))));
        Cell(plain);
    }

    public NewLook Plain { get; }

    /// <summary>The number the look has in the new file.</summary>
    public int Cell(NewLook look)
    {
        look = look.Over(Plain).Settled();
        if (_known.TryGetValue(look, out var known))
        {
            return known;
        }
        if (_cells.Count >= Most)
        {
            return 0;
        }
        var font = Place("font", _fonts, E("font", FontParts(look.Font, "name")));
        var fill = Ground(look) is { } ground ? Place("fill", _fills, E("fill", ground)) : 0;
        var hasFalling = look.Falling is { Style: not "none" };
        var hasRising = look.Rising is { Style: not "none" };
        var border = Place("border", _borders, E("border", On("diagonalUp", hasRising), On("diagonalDown", hasFalling),
            Side("left", look.Left), Side("right", look.Right), Side("top", look.Top), Side("bottom", look.Bottom), Side("diagonal", hasFalling ? look.Falling : look.Rising)));
        XAttribute?[] align =
        [
            look.Across is { } across && across != "general" ? new XAttribute("horizontal", across) : null, look.Down is { } down && down != "bottom" ? new XAttribute("vertical", down) : null,
            look.Turn is > 0 and (<= 180 or 255) and var turn ? new XAttribute("textRotation", turn) : null, On("wrapText", look.Wraps == true),
            look.Indent is > 0 and <= 250 and var indent ? new XAttribute("indent", indent) : null, On("shrinkToFit", look.Shrinks == true), look.Direction is 1 or 2 ? new XAttribute("readingOrder", look.Direction) : null,
        ];
        var isAligned = align.Any(a => a is not null);
        var isProtected = look.IsOpen == true || look.HidesFormula == true;
        var format = FormatNumber(look.Format);
        _cells.Add(E("xf", new XAttribute("numFmtId", format), new XAttribute("fontId", font), new XAttribute("fillId", fill), new XAttribute("borderId", border), new XAttribute("xfId", 0),
            On("applyNumberFormat", format != 0), On("applyFont", font != 0), On("applyFill", fill != 0), On("applyBorder", border != 0), On("applyAlignment", isAligned), On("applyProtection", isProtected),
            isAligned ? E("alignment", align) : null, isProtected ? E("protection", Off("locked", look.IsOpen == true), On("hidden", look.HidesFormula == true)) : null));
        return _known[look] = _cells.Count - 1;
    }

    /// <summary>What a colouring rule changes; null when that is nothing.</summary>
    public int? Rule(NewLook look)
    {
        XElement? Side(string name, NewEdge? edge) => edge is null ? null : NewLooks.Side(name, edge);
        XElement?[] sides = [Side("left", look.Left), Side("right", look.Right), Side("top", look.Top), Side("bottom", look.Bottom)];
        // The colour of the ground is the second one here, unlike in the look of a cell.
        var fill = look.Fill is >= 0 and var ground ? E("fill", E("patternFill", look.Pattern is { } p ? new XAttribute("patternType", p) : null, look.PatternColor is >= 0 and var pc ? Color("fgColor", pc) : null, Color("bgColor", ground))) : null;
        var f = look.Font with { Name = null, Size = null, Raised = null };
        XElement? Flag(string name, bool? on) => on is null ? null : on.Value ? E(name) : E(name, new XAttribute("val", 0));
        var font = E("font", Flag("b", f.Bold), Flag("i", f.Italic), Flag("strike", f.Strike), f.Underline is { } u ? Val("u", u) : null, f.Color is >= 0 and var c ? Color("color", c) : null);
        var format = look.Format is { } code && NumberFormat.IsWellFormed(code) ? E("numFmt", new XAttribute("numFmtId", FormatNumber(code)), new XAttribute("formatCode", XText.Encode(code))) : null;
        var hasBorder = sides.Any(s => s is not null);
        if (!font.HasElements && format is null && fill is null && !hasBorder || _rules.Count >= Most)
        {
            return null;
        }
        _rules.Add(E("dxf", font.HasElements ? font : null, format, fill, hasBorder ? E("border", sides) : null));
        return _rules.Count - 1;
    }

    /// <summary>What says how letters look, in the order of a font of cells ("name") or of a part of a text ("rFont").</summary>
    internal static IEnumerable<XElement?> FontParts(NewFont f, string name)
    {
        yield return f.Bold == true ? E("b") : null;
        yield return f.Italic == true ? E("i") : null;
        yield return f.Strike == true ? E("strike") : null;
        yield return f.Underline is { } u && u != "none" ? u == "single" ? E("u") : Val("u", u) : null;
        yield return f.Raised is "superscript" or "subscript" ? Val("vertAlign", f.Raised) : null;
        yield return f.Size is >= 1 and <= 409 and var size ? Val("sz", Number(Math.Round(size, 2))) : name == "name" ? Val("sz", "11") : null;
        yield return f.Color is >= 0 and var c ? Color("color", c) : null;
        yield return f.Name is { Length: > 0 } font ? Val(name, XText.Encode(font[..Math.Min(font.Length, 31)])) : name == "name" ? Val(name, "Calibri") : null;
    }

    private static XElement Val(string name, string value) => E(name, new XAttribute("val", value));

    private static XElement Color(string name, int rgb) => E(name, new XAttribute("rgb", "FF" + (rgb & 0xFFFFFF).ToString("X6", CultureInfo.InvariantCulture)));

    private static XElement? Ground(NewLook look) => look.Pattern is { } pattern and not ("solid" or "none")
        ? E("patternFill", new XAttribute("patternType", pattern), look.PatternColor is >= 0 and var line ? Color("fgColor", line) : null, look.Fill is >= 0 and var paper ? Color("bgColor", paper) : null)
        : look.Fill is >= 0 and var plain ? E("patternFill", new XAttribute("patternType", "solid"), Color("fgColor", plain)) : null;

    private static XElement Side(string name, NewEdge? edge) => edge is { Style: not "none" } e ? E(name, new XAttribute("style", e.Style), e.Color is >= 0 and var c ? Color("color", c) : null) : E(name);

    private int Place(string kind, List<XElement> list, XElement e)
    {
        var key = kind + e.ToString(SaveOptions.DisableFormatting);
        if (!_places.TryGetValue(key, out var at))
        {
            _places[key] = at = list.Count;
            list.Add(e);
        }
        return at;
    }

    private int FormatNumber(string? code)
    {
        // For a format with a mistake in it Excel takes the whole file for a damaged one.
        if (code is null or "General" or "" || code.Length > 255 || !NumberFormat.IsWellFormed(code))
        {
            return 0;
        }
        if (BuiltInFormats.Number(code) is { } known)
        {
            return known;
        }
        if (!_formats.TryGetValue(code, out var number))
        {
            // Excel takes a few hundred.
            if (_formats.Count >= 4000)
            {
                return 0;
            }
            _formats[code] = number = 164 + _formats.Count;
        }
        return number;
    }

    public XElement Xml()
    {
        XElement List(string name, List<XElement> all) => E(name, new XAttribute("count", all.Count), all);
        var formats = _formats.OrderBy(f => f.Value).Select(f => E("numFmt", new XAttribute("numFmtId", f.Value), new XAttribute("formatCode", XText.Encode(f.Key)))).ToList();
        // "Normal" looks like the first cell.
        var normal = new XElement(_cells[0].Name, _cells[0].Attributes().Where(a => a.Name != "xfId"), _cells[0].Elements());
        return E("styleSheet", formats.Count > 0 ? List("numFmts", formats) : null, List("fonts", _fonts), List("fills", _fills), List("borders", _borders), List("cellStyleXfs", [normal]), List("cellXfs", _cells),
            List("cellStyles", [E("cellStyle", new XAttribute("name", "Normal"), new XAttribute("xfId", 0), new XAttribute("builtinId", 0))]), List("dxfs", _rules),
            E("tableStyles", new XAttribute("count", 0), new XAttribute("defaultTableStyle", "TableStyleMedium2"), new XAttribute("defaultPivotStyle", "PivotStyleLight16")));
    }
}
