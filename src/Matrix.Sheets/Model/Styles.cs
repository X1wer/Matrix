// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Formats;

namespace Matrix.Sheets.Model;

/// <summary>A colour as 0xRRGGBB.</summary>
public readonly record struct Rgb(int Value)
{
    public byte R => (byte)(Value >> 16);

    public byte G => (byte)(Value >> 8);

    public byte B => (byte)Value;

    public static readonly Rgb Black = new(0);
    public static readonly Rgb White = new(0xFFFFFF);

    /// <summary>The same to the eye: shades of a theme and those of a scale are rounded a little differently in Excel.</summary>
    public bool IsLike(Rgb other) => Math.Abs(R - other.R) <= 3 && Math.Abs(G - other.G) <= 3 && Math.Abs(B - other.B) <= 3;

    public string Hex => Value.ToString("X6", CultureInfo.InvariantCulture);

    public static Rgb? Parse(string? hex)
    {
        if (hex is { Length: 8 })
        {
            hex = hex[2..];
        }
        return hex is { Length: 6 } && int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v) ? new Rgb(v) : null;
    }

    /// <summary>How light the colour looks to the eye, from 0 to 1.</summary>
    public double Light
    {
        get
        {
            static double Part(byte v)
            {
                var x = v / 255.0;
                return x <= 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4);
            }
            return (0.2126 * Part(R)) + (0.7152 * Part(G)) + (0.0722 * Part(B));
        }
    }

    /// <summary>How well one colour can be read on the other: 1 (not at all) to 21 (black on white).</summary>
    public static double Contrast(Rgb a, Rgb b) => (Math.Max(a.Light, b.Light) + 0.05) / (Math.Min(a.Light, b.Light) + 0.05);

    /// <summary>A pale shade made for white paper as a dark one of the same colour; dark shades stay.</summary>
    public Rgb OnDark()
    {
        var l = (Math.Max(R, Math.Max(G, B)) + Math.Min(R, Math.Min(G, B))) / 510.0;
        return l <= 0.6 ? this : Tint(((1 - l + 0.12) / l) - 1);
    }

    /// <summary>Excel's lighter (0…1) and darker (-1…0) shades: the lightness changes, hue and saturation stay.</summary>
    public Rgb Tint(double tint)
    {
        if (tint == 0)
        {
            return this;
        }
        double r = R / 255.0, g = G / 255.0, b = B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        double h = 0, s = 0, l = (max + min) / 2, d = max - min;
        if (d > 0)
        {
            s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
            h = max == r ? (g - b) / d + (g < b ? 6 : 0) : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
            h /= 6;
        }
        l = tint < 0 ? l * (1 + tint) : l * (1 - tint) + tint;
        static double Channel(double p, double q, double t)
        {
            t = t < 0 ? t + 1 : t > 1 ? t - 1 : t;
            return t < 1.0 / 6 ? p + (q - p) * 6 * t : t < 0.5 ? q : t < 2.0 / 3 ? p + (q - p) * (2.0 / 3 - t) * 6 : p;
        }
        if (s == 0)
        {
            r = g = b = l;
        }
        else
        {
            var q = l < 0.5 ? l * (1 + s) : l + s - l * s;
            var p = 2 * l - q;
            r = Channel(p, q, h + 1.0 / 3);
            g = Channel(p, q, h);
            b = Channel(p, q, h - 1.0 / 3);
        }
        static int To(double x) => (int)Math.Clamp(Math.Round(x * 255), 0, 255);
        return new Rgb((To(r) << 16) | (To(g) << 8) | To(b));
    }
}

/// <summary>The colours of the workbook's theme and the old numbered palette.</summary>
public sealed class Palette
{
    private static readonly int[] Standard =
    [
        0x000000, 0xFFFFFF, 0xFF0000, 0x00FF00, 0x0000FF, 0xFFFF00, 0xFF00FF, 0x00FFFF, 0x000000, 0xFFFFFF, 0xFF0000, 0x00FF00, 0x0000FF, 0xFFFF00, 0xFF00FF, 0x00FFFF,
        0x800000, 0x008000, 0x000080, 0x808000, 0x800080, 0x008080, 0xC0C0C0, 0x808080, 0x9999FF, 0x993366, 0xFFFFCC, 0xCCFFFF, 0x660066, 0xFF8080, 0x0066CC, 0xCCCCFF,
        0x000080, 0xFF00FF, 0xFFFF00, 0x00FFFF, 0x800080, 0x800000, 0x008080, 0x0000FF, 0x00CCFF, 0xCCFFFF, 0xCCFFCC, 0xFFFF99, 0x99CCFF, 0xFF99CC, 0xCC99FF, 0xFFCC99,
        0x3366FF, 0x33CCCC, 0x99CC00, 0xFFCC00, 0xFF9900, 0xFF6600, 0x666699, 0x969696, 0x003366, 0x339966, 0x003300, 0x333300, 0x993300, 0x993366, 0x333399, 0x333333,
    ];

    // As the theme="…" numbers count them: light 1, dark 1, light 2, dark 2, six accents, link, visited link.
    private readonly Rgb[] _theme = [.. new[] { 0xFFFFFF, 0x000000, 0xE7E6E6, 0x44546A, 0x4472C4, 0xED7D31, 0xA5A5A5, 0xFFC000, 0x5B9BD5, 0x70AD47, 0x0563C1, 0x954F72 }.Select(v => new Rgb(v))];
    private readonly int[] _indexed = [.. Standard];

    public Palette(XElement? theme = null, XElement? styles = null)
    {
        var scheme = theme?.Descendants().FirstOrDefault(e => e.Name.LocalName == "clrScheme");
        string[] names = ["lt1", "dk1", "lt2", "dk2", "accent1", "accent2", "accent3", "accent4", "accent5", "accent6", "hlink", "folHlink"];
        for (var i = 0; i < names.Length; i++)
        {
            var c = scheme?.Elements().FirstOrDefault(e => e.Name.LocalName == names[i])?.Elements().FirstOrDefault();
            if (Rgb.Parse((string?)c?.Attribute("lastClr") ?? (string?)c?.Attribute("val")) is { } rgb)
            {
                _theme[i] = rgb;
            }
        }
        var n = 0;
        foreach (var e in styles?.Element(Sheet.Ns + "colors")?.Element(Sheet.Ns + "indexedColors")?.Elements() ?? [])
        {
            if (n < _indexed.Length && Rgb.Parse((string?)e.Attribute("rgb")) is { } rgb)
            {
                _indexed[n] = rgb.Value;
            }
            n++;
        }
    }

    public Rgb Theme(int number) => number >= 0 && number < _theme.Length ? _theme[number] : Rgb.Black;

    /// <summary>One of the 56 colours macros know by their number, from 1; null for any other number.</summary>
    internal Rgb? Numbered(int number) => number is >= 1 and <= 56 ? new Rgb(_indexed[number + 7]) : null;

    /// <summary>A "color" element (rgb, theme or indexed, with a tint); null for automatic.</summary>
    public Rgb? Read(XElement? e)
    {
        if (e is null)
        {
            return null;
        }
        Rgb? c = null;
        if ((string?)e.Attribute("rgb") is { } hex)
        {
            c = Rgb.Parse(hex);
        }
        else if (int.TryParse((string?)e.Attribute("theme"), out var theme))
        {
            c = Theme(theme);
        }
        else if (int.TryParse((string?)e.Attribute("indexed"), out var index))
        {
            c = index >= 0 && index < _indexed.Length ? new Rgb(_indexed[index]) : null;
        }
        var tint = double.TryParse((string?)e.Attribute("tint"), NumberStyles.Float, CultureInfo.InvariantCulture, out var t) ? t : 0;
        return c?.Tint(tint);
    }
}

public enum HAlign { General, Left, Center, Right, Fill, Justify, CenterAcross, Distributed }

public enum VAlign { Top, Center, Bottom, Justify, Distributed }

public enum LineStyle { None, Thin, Medium, Thick, Double, Hair, Dotted, Dashed, DashDot, DashDotDot, MediumDashed, MediumDashDot, MediumDashDotDot, SlantDashDot }

public enum Underline { None, Single, Double }

/// <summary>Letters that stand smaller above or below the line: m², H₂O.</summary>
public enum Raise { None, Super, Sub }

/// <summary>One side of a border; null colour is automatic (black).</summary>
public readonly record struct Edge(LineStyle Style, Rgb? Color)
{
    public bool Visible => Style != LineStyle.None;
}

/// <summary>How a cell looks, ready for drawing (null colours are automatic).</summary>
public sealed record CellStyle
{
    public int FormatId { get; init; }

    public string Format { get; init; } = "General";

    public string FontName { get; init; } = "Calibri";

    public double FontSize { get; init; } = 11;

    public bool Bold { get; init; }

    public bool Italic { get; init; }

    public Underline Underline { get; init; }

    public bool Strike { get; init; }

    public Raise Raise { get; init; }

    public Rgb? Color { get; init; }

    public Rgb? Fill { get; init; }

    /// <summary>The background is a pattern or runs from one colour to another: what is shown for it is none of the colours it has.</summary>
    public bool Patterned { get; init; }

    public Edge Left { get; init; }

    public Edge Right { get; init; }

    public Edge Top { get; init; }

    public Edge Bottom { get; init; }

    public Edge DiagonalUp { get; init; }

    public Edge DiagonalDown { get; init; }

    public HAlign HAlign { get; init; }

    public VAlign VAlign { get; init; } = VAlign.Bottom;

    public bool Wrap { get; init; }

    public bool Shrink { get; init; }

    public int Indent { get; init; }

    /// <summary>-90…90 degrees upwards; 255 for letters under each other.</summary>
    public int Rotation { get; init; }

    public bool Locked { get; init; } = true;

    /// <summary>While the sheet is protected, only the result is to be seen.</summary>
    public bool HidesFormula { get; init; }

    /// <summary>TRUE and FALSE are shown as a box, ticked or not.</summary>
    public bool IsBox { get; init; }

    /// <summary>The value was typed with an apostrophe in front: it is a text whatever it looks like.</summary>
    public bool QuotePrefix { get; init; }

    /// <summary>The background comes from the style of a table: on a dark sheet it may be shown in a darker shade.</summary>
    public bool FillOfTable { get; init; }

    public bool HasBorder => Left.Visible || Right.Visible || Top.Visible || Bottom.Visible;

    /// <summary>This look, and where it says nothing, what the style of a table gives.</summary>
    public CellStyle Over(StyleChange t)
    {
        Edge Side(Edge own, Edge? given) => own.Visible ? own : given ?? own;
        var fill = Fill ?? (t.Fill is >= 0 and var f ? new Rgb(f) : null);
        // White letters meant for a blue header cannot be read in a cell with a pale background of its own.
        var color = Color ?? (t.Color is >= 0 and var c && (Fill is not { } own || Rgb.Contrast(new Rgb(c), own) >= 3) ? new Rgb(c) : null);
        return this with
        {
            Fill = fill, FillOfTable = Fill is null && fill is not null, Color = color, Bold = Bold || t.Bold == true, Italic = Italic || t.Italic == true, Strike = Strike || t.Strike == true,
            Underline = Underline == Underline.None ? t.Underline ?? Underline : Underline,
            Left = Side(Left, t.Left), Right = Side(Right, t.Right), Top = Side(Top, t.Top), Bottom = Side(Bottom, t.Bottom),
        };
    }

    /// <summary>This look with what a rule changes on it. Rules change neither the font, nor its size, nor the alignment.</summary>
    public CellStyle Under(StyleChange c) => this with
    {
        FillOfTable = FillOfTable && c.Fill is null,
        Format = c.Format ?? Format, Bold = c.Bold ?? Bold, Italic = c.Italic ?? Italic, Underline = c.Underline ?? Underline, Strike = c.Strike ?? Strike,
        Color = c.Color is { } color ? color < 0 ? null : new Rgb(color) : Color, Fill = c.Fill is { } fill ? fill < 0 ? null : new Rgb(fill) : Fill,
        Left = c.Left ?? Left, Right = c.Right ?? Right, Top = c.Top ?? Top, Bottom = c.Bottom ?? Bottom,
    };
}

/// <summary>What to change on the format of some cells; null leaves that part as it is.</summary>
public sealed record StyleChange
{
    public string? Format { get; init; }

    public string? FontName { get; init; }

    public double? FontSize { get; init; }

    public bool? Bold { get; init; }

    public bool? Italic { get; init; }

    public Underline? Underline { get; init; }

    public bool? Strike { get; init; }

    public Raise? Raise { get; init; }

    /// <summary>-1 is automatic.</summary>
    public int? Color { get; init; }

    /// <summary>-1 is none.</summary>
    public int? Fill { get; init; }

    public Edge? Left { get; init; }

    public Edge? Right { get; init; }

    public Edge? Top { get; init; }

    public Edge? Bottom { get; init; }

    public HAlign? HAlign { get; init; }

    public VAlign? VAlign { get; init; }

    public bool? Wrap { get; init; }

    public int? Indent { get; init; }

    public int? Rotation { get; init; }

    public bool? Locked { get; init; }

    public bool? HidesFormula { get; init; }

    public bool? IsBox { get; init; }

    public bool? QuotePrefix { get; init; }

    /// <summary>Something about the letters themselves changes; those of a part of a cell can be changed by themselves as well.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsOfLetters => FontName is not null || FontSize is not null || Bold is not null || Italic is not null || Underline is not null || Strike is not null || Raise is not null || Color is not null;

    /// <summary>What of it is about the letters.</summary>
    internal StyleChange Letters => new() { FontName = FontName, FontSize = FontSize, Bold = Bold, Italic = Italic, Underline = Underline, Strike = Strike, Raise = Raise, Color = Color };

    /// <summary>These changes, and where they say nothing, those of a rule that comes later.</summary>
    public StyleChange Before(StyleChange later) => this with
    {
        Format = Format ?? later.Format, Bold = Bold ?? later.Bold, Italic = Italic ?? later.Italic, Underline = Underline ?? later.Underline, Strike = Strike ?? later.Strike,
        Color = Color ?? later.Color, Fill = Fill ?? later.Fill, Left = Left ?? later.Left, Right = Right ?? later.Right, Top = Top ?? later.Top, Bottom = Bottom ?? later.Bottom,
    };

    /// <summary>A whole format as a change of the plain one.</summary>
    public static StyleChange Of(CellStyle s) => new()
    {
        Format = s.Format, FontName = s.FontName, FontSize = s.FontSize, Bold = s.Bold, Italic = s.Italic, Underline = s.Underline, Strike = s.Strike, Raise = s.Raise,
        Color = s.Color?.Value ?? -1, Fill = s.Fill?.Value ?? -1, Left = s.Left, Right = s.Right, Top = s.Top, Bottom = s.Bottom,
        HAlign = s.HAlign, VAlign = s.VAlign, Wrap = s.Wrap, Indent = s.Indent, Rotation = s.Rotation, Locked = s.Locked, HidesFormula = s.HidesFormula, IsBox = s.IsBox, QuotePrefix = s.QuotePrefix,
    };
}

/// <summary>
/// The formats of the workbook. The numbers in the cells are places in the file's own list, which is only ever added to;
/// a changed format is made from the XML of the old one, so parts this program does not know stay.
/// </summary>
public sealed partial class StyleTable
{
    private static readonly XNamespace N = Sheet.Ns;

    private readonly List<CellStyle> _styles = [];
    private readonly Dictionary<(int, StyleChange), int> _made = [];
    private readonly Dictionary<int, string> _formats = [];

    /// <param name="xml">"styleSheet"; null for a new workbook.</param>
    /// <param name="theme">The theme with its colours.</param>
    /// <param name="bags">The part that says what the extensions of formats mean ("featurePropertyBag").</param>
    public StyleTable(XElement? xml = null, XElement? theme = null, XElement? bags = null)
    {
        Boxes = new BoxMarks(bags);
        Xml = xml is null ? Default() : new XElement(xml);
        Colors = new Palette(theme, Xml);
        MajorFont = (string?)theme?.Descendants().FirstOrDefault(e => e.Name.LocalName == "majorFont")?.Elements().FirstOrDefault(e => e.Name.LocalName == "latin")?.Attribute("typeface") is { Length: > 0 } major ? major : null;
        foreach (var f in Part("numFmts")?.Elements() ?? [])
        {
            if (int.TryParse((string?)f.Attribute("numFmtId"), out var id))
            {
                var code = (string?)f.Attribute("formatCode") ?? "General";
                if (FormatRules.IsDamaged(code))
                {
                    // Excel would not open the file without repairing it: it is put right with the next saving.
                    code = FormatRules.Mended(code)!;
                    f.SetAttributeValue("formatCode", code);
                    Changed = true;
                }
                _formats[id] = code;
            }
        }
        foreach (var name in new[] { "fonts", "fills", "borders", "cellStyleXfs", "cellXfs" })
        {
            if (Part(name) is null)
            {
                Insert(name);
            }
        }
        if (!Part("cellStyleXfs")!.Elements().Any())
        {
            // The ordinary style is the first one: without it the next one to be made would take its place.
            Part("cellStyleXfs")!.Add(new XElement(N + "xf", new XAttribute("numFmtId", 0), new XAttribute("fontId", 0), new XAttribute("fillId", 0), new XAttribute("borderId", 0)));
        }
        if (!Part("cellXfs")!.Elements().Any())
        {
            Part("cellXfs")!.Add(new XElement(N + "xf", new XAttribute("numFmtId", 0), new XAttribute("fontId", 0), new XAttribute("fillId", 0), new XAttribute("borderId", 0), new XAttribute("xfId", 0)));
        }
        foreach (var xf in Part("cellXfs")!.Elements())
        {
            _styles.Add(Read(xf));
        }
    }

    public XElement Xml { get; }

    public Palette Colors { get; }

    public bool Changed { get; private set; }

    public int Count => _styles.Count;

    public CellStyle this[int id] => id >= 0 && id < _styles.Count ? _styles[id] : _styles[0];

    private XElement? Part(string name) => Xml.Element(N + name);

    private void Insert(string name)
    {
        string[] order = ["numFmts", "fonts", "fills", "borders", "cellStyleXfs", "cellXfs", "cellStyles", "dxfs", "tableStyles", "colors", "extLst"];
        var place = Array.IndexOf(order, name);
        var after = Xml.Elements().LastOrDefault(e => Array.IndexOf(order, e.Name.LocalName) is var i && i >= 0 && i < place);
        var element = new XElement(N + name);
        if (after is null)
        {
            Xml.AddFirst(element);
        }
        else
        {
            after.AddAfterSelf(element);
        }
    }

    private static XElement Default() => XElement.Parse($"""
        <styleSheet xmlns="{N.NamespaceName}"><fonts count="1"><font><sz val="11"/><color theme="1"/><name val="Calibri"/><family val="2"/><scheme val="minor"/></font></fonts><fills count="2"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill></fills><borders count="1"><border><left/><right/><top/><bottom/><diagonal/></border></borders><cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs><cellXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/></cellXfs><cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles><dxfs count="0"/><tableStyles count="0" defaultTableStyle="TableStyleMedium2" defaultPivotStyle="PivotStyleLight16"/></styleSheet>
        """);

    private static int Int(XElement? e, string name, int missing = 0) => int.TryParse((string?)e?.Attribute(name), out var v) ? v : missing;

    /// <summary>The entries of a list of the file, for finding them by number and by what they say: there can be tens of thousands.</summary>
    private sealed class Entries(XElement list)
    {
        public readonly List<XElement> All = [.. list.Elements()];
        public Dictionary<XNode, int>? Places;
    }

    private readonly Dictionary<string, Entries> _entries = [];

    private Entries? EntriesOf(string part)
    {
        if (!_entries.TryGetValue(part, out var known) && Part(part) is { } list)
        {
            _entries[part] = known = new Entries(list);
        }
        return known;
    }

    private XElement? Entry(string part, int index) => EntriesOf(part)?.All.ElementAtOrDefault(index);

    private CellStyle Read(XElement xf)
    {
        var formatId = Int(xf, "numFmtId");
        var font = Entry("fonts", Int(xf, "fontId"));
        var fill = Entry("fills", Int(xf, "fillId"))?.Elements().FirstOrDefault();
        var border = Entry("borders", Int(xf, "borderId"));
        var a = xf.Element(N + "alignment");
        var diagonal = ReadEdge(border?.Element(N + "diagonal"));
        var rotation = Int(a, "textRotation");
        return new CellStyle
        {
            FormatId = formatId,
            Format = _formats.TryGetValue(formatId, out var code) ? code : BuiltInFormats.Code(formatId),
            FontName = (string?)font?.Element(N + "name")?.Attribute("val") ?? "Calibri",
            FontSize = double.TryParse((string?)font?.Element(N + "sz")?.Attribute("val"), NumberStyles.Float, CultureInfo.InvariantCulture, out var size) ? Math.Clamp(size, 1, 409) : 11,
            Bold = On(font, "b"),
            Italic = On(font, "i"),
            Strike = On(font, "strike"),
            Underline = ReadUnderline(font),
            Raise = ReadRaise(font),
            Color = IsAutomatic(font?.Element(N + "color")) ? null : Colors.Read(font?.Element(N + "color")),
            Fill = ReadFill(fill),
            Patterned = fill is not null && (fill.Name.LocalName == "gradientFill" || (string?)fill.Attribute("patternType") is not (null or "none" or "solid")),
            Left = ReadEdge(border?.Element(N + "left") ?? border?.Element(N + "start")),
            Right = ReadEdge(border?.Element(N + "right") ?? border?.Element(N + "end")),
            Top = ReadEdge(border?.Element(N + "top")),
            Bottom = ReadEdge(border?.Element(N + "bottom")),
            DiagonalUp = Sheet.Flag(border, "diagonalUp", false) ? diagonal : default,
            DiagonalDown = Sheet.Flag(border, "diagonalDown", false) ? diagonal : default,
            HAlign = (string?)a?.Attribute("horizontal") switch
            {
                "left" => HAlign.Left, "center" => HAlign.Center, "right" => HAlign.Right, "fill" => HAlign.Fill, "justify" => HAlign.Justify,
                "centerContinuous" => HAlign.CenterAcross, "distributed" => HAlign.Distributed, _ => HAlign.General,
            },
            VAlign = (string?)a?.Attribute("vertical") switch { "top" => VAlign.Top, "center" => VAlign.Center, "justify" => VAlign.Justify, "distributed" => VAlign.Distributed, _ => VAlign.Bottom },
            Wrap = Sheet.Flag(a, "wrapText", false),
            Shrink = Sheet.Flag(a, "shrinkToFit", false),
            Indent = Int(a, "indent"),
            Rotation = rotation is > 90 and <= 180 ? 90 - rotation : rotation,
            Locked = Sheet.Flag(xf.Element(N + "protection"), "locked", true),
            HidesFormula = Sheet.Flag(xf.Element(N + "protection"), "hidden", false),
            IsBox = Boxes.IsBox(xf),
            QuotePrefix = Sheet.Flag(xf, "quotePrefix", false),
        };
    }

    private static Raise ReadRaise(XElement? font) => (string?)font?.Element(N + "vertAlign")?.Attribute("val") switch { "superscript" => Raise.Super, "subscript" => Raise.Sub, _ => Raise.None };

    private static Underline ReadUnderline(XElement? font) =>
        font?.Element(N + "u") is not { } u ? Underline.None : (string?)u.Attribute("val") switch { "none" => Underline.None, "double" or "doubleAccounting" => Underline.Double, _ => Underline.Single };

    /// <summary>The theme's own dark 1 is what "automatic" means to the user: it follows a dark window.</summary>
    private static bool IsAutomatic(XElement? color) => color is null || (string?)color.Attribute("theme") == "1" && color.Attribute("tint") is null || (string?)color.Attribute("auto") is not null;

    private static bool On(XElement? font, string name) => font?.Element(N + name) is { } e && Sheet.Flag(e, "val", true);

    private Edge ReadEdge(XElement? e)
    {
        if (e is null || (string?)e.Attribute("style") is not { } style || style == "none" || !Enum.TryParse<LineStyle>(style, ignoreCase: true, out var s))
        {
            return default;
        }
        return new Edge(s, Colors.Read(e.Element(N + "color")));
    }

    /// <param name="fill">The fill.</param>
    /// <param name="rule">In the look of a rule a plain fill has its colour in "bgColor", and the pattern can be left out.</param>
    private Rgb? ReadFill(XElement? fill, bool rule = false)
    {
        if (fill is null)
        {
            return null;
        }
        if (fill.Name.LocalName == "gradientFill")
        {
            var stops = fill.Elements().Select(s => Colors.Read(s.Element(N + "color"))).OfType<Rgb>().ToList();
            return stops.Count == 0 ? null : Mix(stops[0], stops[^1], 0.5);
        }
        var fg = Colors.Read(fill.Element(N + "fgColor"));
        var bg = Colors.Read(fill.Element(N + "bgColor"));
        if (rule && (string?)fill.Attribute("patternType") is null or "solid")
        {
            return bg ?? fg;
        }
        // Dotted and striped patterns are shown as the shade they give from afar.
        double? share = (string?)fill.Attribute("patternType") switch
        {
            null or "none" => null,
            "solid" => 1,
            "darkGray" => 0.75,
            "mediumGray" => 0.5,
            "lightGray" => 0.25,
            "gray125" => 0.125,
            "gray0625" => 0.0625,
            var p when p.StartsWith("dark", StringComparison.Ordinal) => 0.5,
            _ => 0.25,
        };
        return share is { } x ? x >= 1 ? fg ?? Rgb.Black : Mix(bg ?? Rgb.White, fg ?? Rgb.Black, x) : null;
    }

    internal static Rgb Mix(Rgb a, Rgb b, double t)
    {
        int C(byte x, byte y) => (int)Math.Round(x + (y - x) * t);
        return new Rgb((C(a.R, b.R) << 16) | (C(a.G, b.G) << 8) | C(a.B, b.B));
    }

    // ---- Making new ones ----

    /// <summary>The number of the format that is like another one with some parts changed.</summary>
    public int With(int id, StyleChange change)
    {
        if (id < 0 || id >= _styles.Count)
        {
            id = 0;
        }
        if (_made.TryGetValue((id, change), out var known))
        {
            return known;
        }
        var xf = new XElement(Entry("cellXfs", id)!);
        void Applied(string flag) => xf.SetAttributeValue(flag, 1);

        if (change.Format is { } code)
        {
            xf.SetAttributeValue("numFmtId", FormatNumber(code));
            Applied("applyNumberFormat");
        }
        if (change.IsOfLetters)
        {
            xf.SetAttributeValue("fontId", Place("fonts", ChangedFont(Entry("fonts", Int(xf, "fontId")) ?? new XElement(N + "font"), change)));
            Applied("applyFont");
        }
        if (change.Fill is { } fill)
        {
            xf.SetAttributeValue("fillId", fill < 0 ? 0 : Place("fills", new XElement(N + "fill", new XElement(N + "patternFill", new XAttribute("patternType", "solid"),
                ColorXml("fgColor", new Rgb(fill)), new XElement(N + "bgColor", new XAttribute("indexed", 64))))));
            Applied("applyFill");
        }
        if (change.Left is not null || change.Right is not null || change.Top is not null || change.Bottom is not null)
        {
            var border = new XElement(Entry("borders", Int(xf, "borderId")) ?? new XElement(N + "border"));
            foreach (var (name, edge) in new[] { ("left", change.Left), ("right", change.Right), ("top", change.Top), ("bottom", change.Bottom) })
            {
                if (edge is { } e)
                {
                    Child(border, name, EdgeXml(name, e));
                }
            }
            xf.SetAttributeValue("borderId", Place("borders", border));
            Applied("applyBorder");
        }
        if (change.HAlign is not null || change.VAlign is not null || change.Wrap is not null || change.Indent is not null || change.Rotation is not null)
        {
            var a = xf.Element(N + "alignment");
            if (a is null)
            {
                xf.AddFirst(a = new XElement(N + "alignment"));
            }
            if (change.HAlign is { } h)
            {
                a.SetAttributeValue("horizontal", h switch { HAlign.General => null, HAlign.CenterAcross => "centerContinuous", _ => h.ToString().ToLowerInvariant() });
                if (h is not (HAlign.Left or HAlign.Right or HAlign.Distributed))
                {
                    a.SetAttributeValue("indent", null);
                }
            }
            if (change.VAlign is { } v)
            {
                a.SetAttributeValue("vertical", v == VAlign.Bottom ? null : v.ToString().ToLowerInvariant());
            }
            if (change.Wrap is { } wrap)
            {
                a.SetAttributeValue("wrapText", wrap ? 1 : null);
            }
            if (change.Indent is { } indent)
            {
                a.SetAttributeValue("indent", indent > 0 ? indent : null);
                if (indent > 0 && a.Attribute("horizontal") is null)
                {
                    a.SetAttributeValue("horizontal", "left");
                }
            }
            if (change.Rotation is { } rotation)
            {
                a.SetAttributeValue("textRotation", rotation == 0 ? null : rotation < 0 ? 90 - rotation : rotation);
            }
            if (!a.HasAttributes)
            {
                a.Remove();
            }
            Applied("applyAlignment");
        }
        if (change.Locked is not null || change.HidesFormula is not null)
        {
            var p = xf.Element(N + "protection");
            if (p is null)
            {
                p = new XElement(N + "protection");
                if (xf.Element(N + "alignment") is { } al)
                {
                    al.AddAfterSelf(p);
                }
                else
                {
                    xf.AddFirst(p);
                }
            }
            if (change.Locked is { } locked)
            {
                p.SetAttributeValue("locked", locked ? 1 : 0);
            }
            if (change.HidesFormula is { } hides)
            {
                p.SetAttributeValue("hidden", hides ? 1 : null);
            }
            Applied("applyProtection");
        }
        if (change.QuotePrefix is { } quote)
        {
            xf.SetAttributeValue("quotePrefix", quote ? 1 : null);
        }
        if (change.IsBox is { } box)
        {
            Boxes.Set(xf, box);
        }
        return _made[(id, change)] = Known(xf);
    }

    /// <summary>The number of a format; a new one is added to the list.</summary>
    private int Known(XElement xf)
    {
        var made = Place("cellXfs", xf);
        while (_styles.Count <= made)
        {
            _styles.Add(Read(Entry("cellXfs", _styles.Count)!));
        }
        return made;
    }

    // ---- Letters ----

    /// <summary>A font with some parts of it changed.</summary>
    internal static XElement ChangedFont(XElement old, StyleChange change)
    {
        var font = new XElement(old);
        Toggle(font, "b", change.Bold);
        Toggle(font, "i", change.Italic);
        Toggle(font, "strike", change.Strike);
        if (change.Underline is { } u)
        {
            Toggle(font, "u", u != Underline.None);
            if (u == Underline.Double)
            {
                font.Element(N + "u")!.SetAttributeValue("val", "double");
            }
        }
        if (change.Raise is { } raise)
        {
            Toggle(font, "vertAlign", raise != Raise.None);
            font.Element(N + "vertAlign")?.SetAttributeValue("val", raise == Raise.Super ? "superscript" : "subscript");
        }
        if (change.Color is { } color)
        {
            Child(font, "color", color < 0 ? new XElement(N + "color", new XAttribute("theme", 1)) : ColorXml("color", new Rgb(color)));
        }
        if (change.FontSize is { } size)
        {
            Child(font, "sz", new XElement(N + "sz", new XAttribute("val", size)));
        }
        if (change.FontName is { } name)
        {
            Child(font, "name", new XElement(N + "name", new XAttribute("val", name)));
            // "scheme" would bring the theme's font back.
            font.Element(N + "scheme")?.Remove();
            font.Element(N + "family")?.Remove();
        }
        return font;
    }

    /// <summary>The font of a format, as the file has it.</summary>
    private XElement FontOf(int id) => Entry("fonts", Int(Entry("cellXfs", id >= 0 && id < _styles.Count ? id : 0), "fontId")) ?? new XElement(N + "font");

    /// <summary>
    /// The font of a run of letters inside a text ("rPr"), whole. What it leaves out is not that of its cell but that of an ordinary cell: Excel reads it like this.
    /// </summary>
    /// <param name="run">The run's own words; null when it says nothing.</param>
    /// <param name="cell">The format of the cell for the first run, which says nothing when it looks like its cell; null for the others.</param>
    internal XElement RunFont(XElement? run, int? cell)
    {
        if (run is null || !run.HasElements)
        {
            return new XElement(FontOf(cell ?? 0));
        }
        var font = new XElement(N + "font", run.Elements().Where(e => ChildOrder.Contains(Named(e))).OrderBy(e => Array.IndexOf(ChildOrder, Named(e))).Select(e => new XElement(N + Named(e), e.Attributes())));
        var plain = FontOf(0);
        foreach (var name in new[] { "sz", "color", "name" }.Where(n => font.Element(N + n) is null))
        {
            if (plain.Element(N + name) is { } usual)
            {
                Child(font, name, new XElement(usual));
            }
            if (name == "name" && plain.Element(N + "scheme") is { } scheme && font.Element(N + "scheme") is null)
            {
                Child(font, "scheme", new XElement(scheme));
            }
        }
        return font;

        static string Named(XElement e) => e.Name.LocalName == "rFont" ? "name" : e.Name.LocalName;
    }

    /// <summary>The same as the words of a run.</summary>
    internal static XElement RunXml(XElement font) => new(N + "rPr", font.Elements().Select(e => new XElement(e.Name.LocalName == "name" ? N + "rFont" : e.Name, e.Attributes())));

    /// <summary>The look of letters written in a font, in a cell with a format.</summary>
    internal CellStyle LookOf(XElement font, CellStyle cell) => cell with
    {
        FontName = (string?)font.Element(N + "name")?.Attribute("val") ?? "Calibri",
        FontSize = double.TryParse((string?)font.Element(N + "sz")?.Attribute("val"), NumberStyles.Float, CultureInfo.InvariantCulture, out var size) ? Math.Clamp(size, 1, 409) : 11,
        Bold = On(font, "b"), Italic = On(font, "i"), Strike = On(font, "strike"), Underline = ReadUnderline(font), Raise = ReadRaise(font),
        Color = IsAutomatic(font.Element(N + "color")) ? null : Colors.Read(font.Element(N + "color")),
    };

    /// <summary>A format with another font.</summary>
    internal int WithFont(int id, XElement font)
    {
        if (XNode.DeepEquals(font, FontOf(id)))
        {
            return id;
        }
        var xf = new XElement(Entry("cellXfs", id >= 0 && id < _styles.Count ? id : 0)!);
        xf.SetAttributeValue("fontId", Place("fonts", new XElement(font)));
        xf.SetAttributeValue("applyFont", 1);
        return Known(xf);
    }

    /// <summary>Which formats show a box.</summary>
    internal BoxMarks Boxes { get; }

    // ---- The styles of tables ----

    private readonly Dictionary<string, TableStyle?> _tableStyles = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The style new tables get.</summary>
    public string DefaultTableStyle => (string?)Part("tableStyles")?.Attribute("defaultTableStyle") is { } name && TableStyle(name) is not null ? name : BuiltInTableStyles.Default;

    /// <summary>The names of the table styles the file brings.</summary>
    public IEnumerable<string> OwnTableStyles => (Part("tableStyles")?.Elements() ?? []).Where(e => Sheet.Flag(e, "table", true)).Select(e => (string?)e.Attribute("name")).OfType<string>();

    /// <summary>A table style by its name: the file's own, or one of Excel's; null when there is none.</summary>
    public TableStyle? TableStyle(string? name)
    {
        if (name is null)
        {
            return null;
        }
        if (!_tableStyles.TryGetValue(name, out var style))
        {
            var own = Part("tableStyles")?.Elements().FirstOrDefault(e => string.Equals((string?)e.Attribute("name"), name, StringComparison.OrdinalIgnoreCase));
            _tableStyles[name] = style = own is null ? BuiltInTableStyles.Find(name, Colors) : ReadTableStyle(name, own);
        }
        return style;
    }

    private readonly Dictionary<string, Pivots.PivotStyle?> _pivotStyles = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The style of a pivot table by its name, as for tables.</summary>
    internal Pivots.PivotStyle? PivotStyle(string? name)
    {
        if (name is null)
        {
            return null;
        }
        if (!_pivotStyles.TryGetValue(name, out var style))
        {
            var own = Part("tableStyles")?.Elements().FirstOrDefault(e => string.Equals((string?)e.Attribute("name"), name, StringComparison.OrdinalIgnoreCase));
            _pivotStyles[name] = style = own is null ? Pivots.BuiltInPivotStyles.Find(name, Colors) : Pivots.BuiltInPivotStyles.Read(own, this);
        }
        return style;
    }

    /// <summary>What an entry of the file's list of looks says about a part of a table.</summary>
    internal PartLook? PartOf(int dxf, int size)
    {
        if (Look(dxf) is not { } look)
        {
            return null;
        }
        var border = LookXml(dxf)?.Element(N + "border");
        Edge? Inner(string line) => border?.Element(N + line) is { } x && x.Attribute("style") is not null ? ReadEdge(x) : null;
        return new PartLook(look, Inner("vertical"), Inner("horizontal"), size);
    }

    private TableStyle ReadTableStyle(string name, XElement own)
    {
        var parts = new Dictionary<TablePart, PartLook>();
        foreach (var e in own.Elements())
        {
            // The other kinds are for pivot tables.
            if (Enum.TryParse<TablePart>((string?)e.Attribute("type"), ignoreCase: true, out var part) && PartOf(Int(e, "dxfId", -1), Int(e, "size", 1)) is { } look)
            {
                parts[part] = look;
            }
        }
        return new TableStyle(name, parts);
    }

    // ---- The looks rules give ("dxf") ----

    private readonly List<StyleChange> _looks = [];

    /// <summary>What a rule with this look changes on a cell; null when the file has no such look.</summary>
    public StyleChange? Look(int index)
    {
        while (_looks.Count <= index && Entry("dxfs", _looks.Count) is { } dxf)
        {
            _looks.Add(ReadLook(dxf));
        }
        return index >= 0 && index < _looks.Count ? _looks[index] : null;
    }

    /// <summary>The look as the file has it.</summary>
    internal XElement? LookXml(int index) => index < 0 ? null : Entry("dxfs", index);

    internal StyleChange ReadLook(XElement dxf)
    {
        var font = dxf.Element(N + "font");
        var border = dxf.Element(N + "border");
        var format = dxf.Element(N + "numFmt");
        bool? Given(string name) => font?.Element(N + name) is null ? null : On(font, name);
        Edge? Side(string name, string other) => (border?.Element(N + name) ?? border?.Element(N + other)) is { } e && e.Attribute("style") is not null ? ReadEdge(e) : null;
        return new StyleChange
        {
            Format = (string?)format?.Attribute("formatCode") ?? (format is null ? null : BuiltInFormats.Code(Int(format, "numFmtId"))),
            Bold = Given("b"), Italic = Given("i"), Strike = Given("strike"),
            Underline = font?.Element(N + "u") is null ? null : ReadUnderline(font),
            Color = font?.Element(N + "color") is not { } color ? null : IsAutomatic(color) ? -1 : Colors.Read(color)?.Value,
            Fill = dxf.Element(N + "fill")?.Elements().FirstOrDefault() is not { } fill ? null : (string?)fill.Attribute("patternType") == "none" ? -1 : ReadFill(fill, true)?.Value,
            Left = Side("left", "start"), Right = Side("right", "end"), Top = Side("top", "top"), Bottom = Side("bottom", "bottom"),
        };
    }

    /// <summary>The number of a look for rules; added to the file's list when it is not there yet.</summary>
    public int AddLook(StyleChange change)
    {
        var dxf = new XElement(N + "dxf");
        if (change.Bold is not null || change.Italic is not null || change.Strike is not null || change.Underline is not null || change.Color is not null)
        {
            var font = new XElement(N + "font");
            foreach (var (name, on) in new[] { ("b", change.Bold), ("i", change.Italic), ("strike", change.Strike) })
            {
                if (on is { } given)
                {
                    font.Add(new XElement(N + name, given ? null : new XAttribute("val", 0)));
                }
            }
            if (change.Underline is { } u)
            {
                font.Add(new XElement(N + "u", u == Underline.Single ? null : new XAttribute("val", u == Underline.None ? "none" : "double")));
            }
            if (change.Color is { } color)
            {
                font.Add(color < 0 ? new XElement(N + "color", new XAttribute("theme", 1)) : ColorXml("color", new Rgb(color)));
            }
            dxf.Add(font);
        }
        if (change.Format is { } code)
        {
            code = FormatRules.ForFile(code);
            dxf.Add(new XElement(N + "numFmt", new XAttribute("numFmtId", FormatNumber(code)), new XAttribute("formatCode", code)));
        }
        if (change.Fill is { } back)
        {
            dxf.Add(new XElement(N + "fill", back < 0 ? new XElement(N + "patternFill", new XAttribute("patternType", "none")) : new XElement(N + "patternFill", ColorXml("bgColor", new Rgb(back)))));
        }
        if (change.Left is not null || change.Right is not null || change.Top is not null || change.Bottom is not null)
        {
            dxf.Add(new XElement(N + "border", new[] { ("left", change.Left), ("right", change.Right), ("top", change.Top), ("bottom", change.Bottom) }.Where(x => x.Item2 is not null).Select(x => EdgeXml(x.Item1, x.Item2!.Value))));
        }
        if (Part("dxfs") is null)
        {
            Insert("dxfs");
        }
        return Place("dxfs", dxf);
    }

    /// <summary>
    /// The number of the look a filter by colour names. Whatever the colour is one of, it stands as that of a plain background, in "fgColor": Excel
    /// writes it like this, also for the colour of letters.
    /// </summary>
    internal int AddFilterLook(ColorChoice choice)
    {
        XElement Named(string name, string attribute, object value) => new(N + name, new XAttribute(attribute, value));
        var fill = choice.Color is { } c ? new XElement(N + "patternFill", new XAttribute("patternType", "solid"), ColorXml("fgColor", c), ColorXml("bgColor", Rgb.White))
            : choice.OfText ? new XElement(N + "patternFill", new XAttribute("patternType", "solid"), Named("fgColor", "auto", 1), Named("bgColor", "indexed", 65))
            : new XElement(N + "patternFill", new XAttribute("patternType", "none"), Named("fgColor", "indexed", 64), Named("bgColor", "indexed", 65));
        if (Part("dxfs") is null)
        {
            Insert("dxfs");
        }
        return Place("dxfs", new XElement(N + "dxf", new XElement(N + "fill", fill)));
    }

    /// <summary>The colour a filter goes by; null when it is a pattern or cannot be read.</summary>
    internal ColorChoice? FilterLook(int index, bool ofText)
    {
        if (LookXml(index) is not { } dxf)
        {
            return null;
        }
        // Other programs may say it in the way of a rule.
        if (ofText && dxf.Element(N + "font")?.Element(N + "color") is { } ink)
        {
            return IsAutomatic(ink) ? new ColorChoice(null, true) : Colors.Read(ink) is { } c ? new ColorChoice(c, true) : null;
        }
        if (dxf.Element(N + "fill")?.Elements().FirstOrDefault() is not { } fill || fill.Name.LocalName != "patternFill" || (string?)fill.Attribute("patternType") is not (null or "none" or "solid"))
        {
            return null;
        }
        var color = fill.Element(N + "fgColor") is { } fg && (string?)fg.Attribute("indexed") != "64" ? fg : fill.Element(N + "bgColor");
        if ((string?)fill.Attribute("patternType") == "none" || color is null || ofText && IsAutomatic(color))
        {
            return new ColorChoice(null, ofText);
        }
        return Colors.Read(color) is { } known ? new ColorChoice(known, ofText) : null;
    }

    private static XElement EdgeXml(string name, Edge e)
    {
        var element = new XElement(N + name);
        if (e.Visible)
        {
            var style = e.Style.ToString();
            element.SetAttributeValue("style", char.ToLowerInvariant(style[0]) + style[1..]);
            element.Add(e.Color is { } c ? ColorXml("color", c) : new XElement(N + "color", new XAttribute("auto", 1)));
        }
        return element;
    }

    private static XElement ColorXml(string name, Rgb c) => new(N + name, new XAttribute("rgb", "FF" + c.Hex));

    // The order Excel writes the parts of a font and a border in.
    private static readonly string[] ChildOrder =
        ["b", "i", "strike", "condense", "extend", "outline", "shadow", "u", "vertAlign", "sz", "color", "name", "family", "charset", "scheme", "start", "left", "end", "right", "top", "bottom", "diagonal", "vertical", "horizontal"];

    private static void Child(XElement parent, string name, XElement element)
    {
        if (parent.Element(N + name) is { } old)
        {
            old.ReplaceWith(element);
            return;
        }
        var place = Array.IndexOf(ChildOrder, name);
        var after = parent.Elements().LastOrDefault(e => Array.IndexOf(ChildOrder, e.Name.LocalName) < place);
        if (after is null)
        {
            parent.AddFirst(element);
        }
        else
        {
            after.AddAfterSelf(element);
        }
    }

    private static void Toggle(XElement font, string name, bool? on)
    {
        if (on is null)
        {
            return;
        }
        font.Element(N + name)?.Remove();
        if (on.Value)
        {
            Child(font, name, new XElement(N + name));
        }
    }

    /// <summary>The place of an element in its list; added at the end when it is not there yet.</summary>
    private int Place(string part, XElement element)
    {
        var entries = EntriesOf(part)!;
        if (entries.Places is null)
        {
            entries.Places = new Dictionary<XNode, int>(new XNodeEqualityComparer());
            for (var i = 0; i < entries.All.Count; i++)
            {
                entries.Places.TryAdd(entries.All[i], i);
            }
        }
        if (entries.Places.TryGetValue(element, out var place))
        {
            return place;
        }
        return Append(part, element);
    }

    /// <summary>Puts something at the end of a list of the file, whether it is there already or not.</summary>
    private int Append(string part, XElement element)
    {
        var list = Part(part)!;
        var entries = EntriesOf(part)!;
        list.Add(element);
        // The list has a copy when the element was already somewhere else.
        element = (XElement)list.LastNode!;
        var place = entries.All.Count;
        entries.All.Add(element);
        entries.Places?.TryAdd(element, place);
        list.SetAttributeValue("count", place + 1);
        Changed = true;
        return place;
    }

    /// <summary>The format with a number of the file; null for the plain one.</summary>
    internal string? FormatOf(int id) => _formats.TryGetValue(id, out var code) ? code : BuiltInFormats.Code(id) is var known and not "General" ? known : null;

    /// <summary>The file has this format already.</summary>
    internal bool Knows(string format) => _formats.ContainsValue(format) || BuiltInFormats.Number(format) is not null;

    /// <summary>The number of a format; it gets one when it has none yet.</summary>
    internal int FormatNumber(string code)
    {
        if (BuiltInFormats.Number(code) is { } known)
        {
            return known;
        }
        foreach (var (id, c) in _formats)
        {
            if (c == code)
            {
                return id;
            }
        }
        if (FormatRules.ForFile(code) is var taken && taken != code)
        {
            return taken == "General" ? 0 : FormatNumber(taken);
        }
        var next = Math.Max(164, _formats.Count == 0 ? 0 : _formats.Keys.Max() + 1);
        _formats[next] = code;
        if (Part("numFmts") is null)
        {
            Insert("numFmts");
        }
        var list = Part("numFmts")!;
        list.Add(new XElement(N + "numFmt", new XAttribute("numFmtId", next), new XAttribute("formatCode", code)));
        list.SetAttributeValue("count", list.Elements().Count());
        Changed = true;
        return next;
    }
}
