// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Files.Old;

/// <summary>A colour as Excel 2007 and later note it beside the old number: of the theme, or any of the 16 million.</summary>
/// <param name="Kind">1: an old number, 2: red, green, blue, 3: a colour of the theme; anything else is automatic.</param>
/// <param name="Value">Which one.</param>
/// <param name="Tint">Lighter (up to 1) or darker (down to -1).</param>
internal sealed record NewColor(int Kind, uint Value, double Tint)
{
    /// <summary>From the 16 bytes that hold one.</summary>
    public static NewColor Read(RecordReader r)
    {
        int kind = r.Short(), tint = (short)r.Short();
        var value = r.Int();
        r.Skip(8);
        return new NewColor(kind, value, tint / 32767.0);
    }
}

internal sealed record OldFont(string Name, double Size, bool Bold, bool Italic, bool Strike, bool Outline, bool Shadow, int Underline, int Raised, int Color, int Family, int Charset)
{
    public static OldFont Read(RecordReader r)
    {
        int size = r.Short(), flags = r.Short(), color = r.Short(), weight = r.Short(), raised = r.Short(), underline = r.Byte(), family = r.Byte(), charset = r.Byte();
        r.Byte();
        return new OldFont(r.Text(r.Byte()), size / 20.0, weight >= 600, (flags & 2) != 0, (flags & 8) != 0, (flags & 0x10) != 0, (flags & 0x20) != 0, underline, raised, color, family, charset);
    }
}

/// <summary>A named style: which format it is, and what it is called.</summary>
internal sealed class OldStyle
{
    public int Look { get; private init; }

    public string? Name { get; private init; }

    /// <summary>The number of one of Excel's own; -1 for others.</summary>
    public int BuiltIn { get; private set; } = -1;

    public int Level { get; private set; }

    public static OldStyle Read(RecordReader r)
    {
        var look = r.Short();
        return (look & 0x8000) != 0 ? new OldStyle { Look = look & 0xFFF, BuiltIn = r.Byte(), Level = r.Byte() } : new OldStyle { Look = look & 0xFFF, Name = r.Text() };
    }

    /// <summary>What Excel 2007 and later add: which of its own styles it is, for an older program does not know them.</summary>
    public void ReadMore(RecordReader r)
    {
        r.Skip(12);
        var flags = r.Byte();
        r.Byte();
        if ((flags & 1) != 0)
        {
            (BuiltIn, Level) = (r.Byte(), r.Byte());
        }
    }
}

/// <summary>A format (XF): of cells, or of a style.</summary>
internal sealed class OldLook
{
    private static readonly uint[] Table = MakeTable();

    public int Font { get; private init; }

    public int Format { get; private init; }

    /// <summary>Protection, "style", and the number of the style it was made of.</summary>
    public int Flags { get; private init; }

    public int Align { get; private init; }

    public int Turn { get; private init; }

    public int Indent { get; private init; }

    /// <summary>Which of its parts differ from the style.</summary>
    public int Own { get; private init; }

    public uint Border1 { get; private init; }

    public uint Border2 { get; private init; }

    public int Fill { get; private init; }

    /// <summary>What Excel 2007 and later note beside: a kind of colour or setting, and its value.</summary>
    public Dictionary<int, NewColor>? Colors { get; private set; }

    public int NewIndent { get; private set; } = -1;

    public int Scheme { get; private set; } = -1;

    public bool IsStyle => (Flags & 4) != 0;

    public int Parent => Flags >> 4;

    public static OldLook Read(RecordReader r) => new()
    {
        Font = r.Short(), Format = r.Short(), Flags = r.Short(), Align = r.Byte(), Turn = r.Byte(), Indent = r.Byte(), Own = r.Byte(), Border1 = r.Int(), Border2 = r.Int(), Fill = r.Short(),
    };

    public static void ReadMore(RecordReader r, List<OldLook> looks)
    {
        r.Skip(14);
        var number = r.Short();
        r.Short();
        var count = r.Short();
        if (number >= looks.Count)
        {
            return;
        }
        var look = looks[number];
        ReadColors(r, count, (look.Colors ??= []), (kind, value) =>
        {
            if (kind == 0x0E)
            {
                look.Scheme = value;
            }
            else if (kind == 0x0F)
            {
                look.NewIndent = value;
            }
        });
    }

    /// <summary>The list of new properties: 4 and 5 are the colours of the fill, 7 to 11 those of the borders, 13 that of the letters.</summary>
    public static void ReadColors(RecordReader r, int count, Dictionary<int, NewColor> colors, Action<int, int>? other = null)
    {
        for (var i = 0; i < count && r.Left >= 4; i++)
        {
            int kind = r.Short(), size = r.Short() - 4;
            if (size < 0)
            {
                return;
            }
            if (kind is 4 or 5 or (>= 7 and <= 11) or 13 && size == 16)
            {
                colors[kind] = NewColor.Read(r);
            }
            else if (size == 1)
            {
                other?.Invoke(kind, r.Byte());
            }
            else if (size == 2)
            {
                other?.Invoke(kind, r.Short());
            }
            else
            {
                r.Skip(size);
            }
        }
    }

    /// <summary>
    /// The sum Excel makes over all formats when it adds the new colours: when another program has changed the formats since, it is another
    /// one, and the new colours are out of date.
    /// </summary>
    public static uint Sum(ReadOnlySpan<byte> bytes, uint sum)
    {
        foreach (var b in bytes)
        {
            sum = (sum << 8) ^ Table[(sum >> 24) ^ b];
        }
        return sum;
    }

    private static uint[] MakeTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            var v = i << 24;
            for (var bit = 0; bit < 8; bit++)
            {
                v = (v & 0x80000000) != 0 ? (v << 1) ^ 0xAF : v << 1;
            }
            table[i] = v & 0xFFFF;
        }
        return table;
    }
}

/// <summary>Writes the formats of an old workbook as the "styles" part of a new one.</summary>
internal sealed class OldLooks
{
    private static readonly XNamespace N = Sheet.Ns;

    internal static readonly string[] Patterns =
    [
        "none", "solid", "mediumGray", "darkGray", "lightGray", "darkHorizontal", "darkVertical", "darkDown", "darkUp", "darkGrid", "darkTrellis", "lightHorizontal", "lightVertical", "lightDown", "lightUp", "lightGrid", "lightTrellis", "gray125", "gray0625",
    ];

    internal static readonly string[] Lines = ["none", "thin", "medium", "dashed", "dotted", "thick", "double", "hair", "mediumDashed", "dashDot", "mediumDashDot", "dashDotDot", "mediumDashDotDot", "slantDashDot"];

    internal static readonly string[] Across = ["general", "left", "center", "right", "fill", "justify", "centerContinuous", "distributed"];

    internal static readonly string[] Down = ["top", "center", "bottom", "justify", "distributed"];

    private static readonly string[] BuiltIns = ["Normal", "RowLevel_", "ColLevel_", "Comma", "Currency", "Percent", "Comma [0]", "Currency [0]", "Hyperlink", "Followed Hyperlink"];

    private readonly OldBook _book;
    private readonly List<XElement> _fonts = [];
    private readonly List<XElement> _fills = [];
    private readonly List<XElement> _borders = [];
    private readonly Dictionary<string, int> _places = [];
    private readonly Dictionary<int, int> _cells = [];
    private readonly List<XElement> _cellXfs = [];
    private readonly List<XElement> _rules = [];
    private readonly Dictionary<int, int> _styles = [];

    public OldLooks(OldBook book)
    {
        _book = book;
        // The first two fills mean the same in every file.
        Place(_fills, new XElement(N + "fill", new XElement(N + "patternFill", new XAttribute("patternType", "none"))));
        Place(_fills, new XElement(N + "fill", new XElement(N + "patternFill", new XAttribute("patternType", "gray125"))));
        for (var i = 0; i < book.Looks.Count; i++)
        {
            if (book.Looks[i].IsStyle && (_styles.Count == 0 || book.Styles.Exists(s => s.Look == i)))
            {
                _styles[i] = _styles.Count;
            }
        }
        // The plain format of cells is number 15 in an old file, and the first in a new one.
        Cell(book.Looks.FindIndex(l => !l.IsStyle) is >= 0 and var plain ? plain : 0);
    }

    private int Place(List<XElement> list, XElement e)
    {
        var key = e.ToString(SaveOptions.DisableFormatting);
        if (!_places.TryGetValue(key, out var at))
        {
            _places[key] = at = list.Count;
            list.Add(e);
        }
        return at;
    }

    // ---- Colours ----

    /// <summary>The attributes of a colour; null for the automatic one.</summary>
    /// <param name="number">The old number: 8 to 63 from the list of the workbook, 64 and more are those of Windows.</param>
    /// <param name="better">What is noted beside it.</param>
    private XAttribute[]? Attributes(int number, NewColor? better)
    {
        switch (better?.Kind)
        {
            case 2:
                return [Rgb((int)(((better.Value & 0xFF) << 16) | (better.Value & 0xFF00) | ((better.Value >> 16) & 0xFF))), .. Tint(better)];
            case 3 when better.Value < 12:
                return [new XAttribute("theme", better.Value), .. Tint(better)];
        }
        return number is >= 8 and < 64 && _book.Colors is { } own ? [Rgb(own[number - 8])] : number is >= 0 and <= 65 ? [new XAttribute("indexed", number)] : null;
    }

    private static XAttribute Rgb(int rgb) => new("rgb", "FF" + (rgb & 0xFFFFFF).ToString("X6", CultureInfo.InvariantCulture));

    private static XAttribute[] Tint(NewColor c) => Math.Abs(c.Tint) < 1e-4 ? [] : [new XAttribute("tint", Math.Round(c.Tint, 6).ToString("R", CultureInfo.InvariantCulture))];

    public XElement? Color(string name, int number, NewColor? better = null) => Attributes(number, better) is { } a ? new XElement(N + name, a) : null;

    private NewColor? Better(OldLook look, int kind) => _book.HasNewColors ? look.Colors?.GetValueOrDefault(kind) : null;

    // ---- Fonts ----

    /// <summary>The font with a number; number 4 does not exist, so the ones after it lie one place earlier.</summary>
    private OldFont? Font(int number) => _book.Fonts.ElementAtOrDefault(number < 4 ? number : number - 1) ?? _book.Fonts.FirstOrDefault();

    /// <summary>What says how letters look, in the order of a font of cells or of a part of a text.</summary>
    private IEnumerable<XElement?> FontParts(OldFont f, string name, NewColor? color, int scheme)
    {
        XElement? Flag(string n, bool on) => on ? new XElement(N + n) : null;
        yield return Flag("b", f.Bold);
        yield return Flag("i", f.Italic);
        yield return Flag("strike", f.Strike);
        yield return Flag("outline", f.Outline);
        yield return Flag("shadow", f.Shadow);
        yield return f.Underline switch { 1 => new XElement(N + "u"), 2 => Val("u", "double"), 0x21 => Val("u", "singleAccounting"), 0x22 => Val("u", "doubleAccounting"), _ => null };
        yield return f.Raised is 1 or 2 ? Val("vertAlign", f.Raised == 1 ? "superscript" : "subscript") : null;
        // No font of Excel is larger than 409.
        yield return Val("sz", f.Size is >= 1 and <= 409.5 ? f.Size.ToString("R", CultureInfo.InvariantCulture) : "10");
        yield return f.Color == 0x7FFF && color is null ? null : Color("color", f.Color, color);
        yield return Val(name, f.Name.Length > 0 ? f.Name[..Math.Min(f.Name.Length, 31)] : "Arial");
        yield return f.Family is > 0 and <= 5 ? Val("family", f.Family.ToString(CultureInfo.InvariantCulture)) : null;
        yield return f.Charset > 1 ? Val("charset", f.Charset.ToString(CultureInfo.InvariantCulture)) : null;
        yield return scheme is 1 or 2 ? Val("scheme", scheme == 1 ? "major" : "minor") : null;
    }

    private static XElement Val(string name, string value) => new(N + name, new XAttribute("val", value));

    /// <summary>A text with several looks, or the plain one.</summary>
    /// <param name="name">"si" for the common texts, "text" for those of notes.</param>
    /// <param name="text">The text.</param>
    public XElement Text(string name, OldText text)
    {
        var letters = text.Letters;
        if (text.Runs is not { Length: > 0 } runs || letters.Length == 0)
        {
            return new XElement(N + name, T(letters));
        }
        var parts = new List<XElement>();
        for (var i = -1; i < runs.Length; i++)
        {
            var from = i < 0 ? 0 : Math.Min(runs[i].At, letters.Length);
            var to = i + 1 < runs.Length ? Math.Min(runs[i + 1].At, letters.Length) : letters.Length;
            if (to > from)
            {
                parts.Add(new XElement(N + "r", i >= 0 && Font(runs[i].Font) is { } f ? new XElement(N + "rPr", FontParts(f, "rFont", null, -1)) : null, T(letters[from..to])));
            }
        }
        return new XElement(N + name, parts);
    }

    private static XElement T(string s) => new(N + "t", s.Length > 0 && (char.IsWhiteSpace(s[0]) || char.IsWhiteSpace(s[^1]) || s.Contains('\n')) ? new XAttribute(XNamespace.Xml + "space", "preserve") : null, XText.Encode(s));

    // ---- Formats ----

    /// <summary>The number a format of cells has in the new file.</summary>
    public int Cell(int number)
    {
        if (_cells.TryGetValue(number, out var known))
        {
            return known;
        }
        if (number < 0 || number >= _book.Looks.Count)
        {
            return 0;
        }
        var look = _book.Looks[number];
        // The first one of the list, whatever it is, belongs to "Normal".
        var parent = look.IsStyle ? _styles.GetValueOrDefault(number) : _styles.GetValueOrDefault(look.Parent);
        _cellXfs.Add(Xf(look, parent));
        return _cells[number] = _cellXfs.Count - 1;
    }

    private XElement Xf(OldLook look, int? parent)
    {
        var font = Font(look.Font) ?? new OldFont("Arial", 10, false, false, false, false, false, 0, 0, 0x7FFF, 0, 0);
        var fontId = Place(_fonts, new XElement(N + "font", FontParts(font, "name", Better(look, 13), _book.HasNewColors ? look.Scheme : -1)));
        var pattern = (int)(look.Border2 >> 26);
        var fillId = pattern == 0 ? 0 : Place(_fills, new XElement(N + "fill", Pattern(pattern, look.Fill & 0x7F, (look.Fill >> 7) & 0x7F, Better(look, 4), Better(look, 5))));
        var borderId = Place(_borders, Border(look));
        int across = look.Align & 7, down = (look.Align >> 4) & 7, indent = look.NewIndent >= 0 && _book.HasNewColors ? look.NewIndent : look.Indent & 15, turn = look.Turn;
        XAttribute?[] align =
        [
            across > 0 ? new XAttribute("horizontal", Across[across]) : null, down != 2 && down < Down.Length ? new XAttribute("vertical", Down[down]) : null,
            turn is > 0 and <= 180 or 255 ? new XAttribute("textRotation", turn) : null, (look.Align & 8) != 0 ? new XAttribute("wrapText", 1) : null,
            indent is > 0 and <= 250 ? new XAttribute("indent", indent) : null, (look.Align & 0x80) != 0 && across == 7 ? new XAttribute("justifyLastLine", 1) : null,
            (look.Indent & 0x10) != 0 ? new XAttribute("shrinkToFit", 1) : null, look.Indent >> 6 is 1 or 2 ? new XAttribute("readingOrder", look.Indent >> 6) : null,
        ];
        var aligned = align.Any(a => a is not null);
        bool open = (look.Flags & 1) == 0, hidden = (look.Flags & 2) != 0;
        // For a style the marks say what it leaves alone, for cells what differs from the style.
        XAttribute? Apply(string name, int bit, bool isUsed) => look.IsStyle ? (look.Own & bit) != 0 ? new XAttribute(name, 0) : null : isUsed || (look.Own & bit) != 0 ? new XAttribute(name, 1) : null;
        return new XElement(N + "xf", new XAttribute("numFmtId", look.Format), new XAttribute("fontId", fontId), new XAttribute("fillId", fillId), new XAttribute("borderId", borderId), parent is { } p ? new XAttribute("xfId", p) : null,
            (look.Flags & 8) != 0 ? new XAttribute("quotePrefix", 1) : null, Apply("applyNumberFormat", 4, look.Format != 0), Apply("applyFont", 8, fontId != 0), Apply("applyFill", 0x40, fillId != 0), Apply("applyBorder", 0x20, borderId != 0),
            Apply("applyAlignment", 0x10, aligned), Apply("applyProtection", 0x80, open || hidden),
            aligned ? new XElement(N + "alignment", align) : null,
            open || hidden ? new XElement(N + "protection", open ? new XAttribute("locked", 0) : null, hidden ? new XAttribute("hidden", 1) : null) : null);
    }

    private XElement Pattern(int pattern, int fore, int back, NewColor? betterFore, NewColor? betterBack) =>
        new(N + "patternFill", new XAttribute("patternType", pattern < Patterns.Length ? Patterns[pattern] : "solid"), Color("fgColor", fore, betterFore), Color("bgColor", back, betterBack));

    private XElement Border(OldLook look)
    {
        var (a, b) = (look.Border1, look.Border2);
        XElement Side(string name, uint line, uint color, int better) => Edge(name, (int)(line & 15), (int)(color & 0x7F), Better(look, better));
        bool down = (a >> 30 & 1) != 0, up = (a >> 31) != 0;
        return new XElement(N + "border", up ? new XAttribute("diagonalUp", 1) : null, down ? new XAttribute("diagonalDown", 1) : null,
            Side("left", a, a >> 16, 9), Side("right", a >> 4, a >> 23, 10), Side("top", a >> 8, b, 7), Side("bottom", a >> 12, b >> 7, 8), up || down ? Side("diagonal", b >> 21, b >> 14, 11) : new XElement(N + "diagonal"));
    }

    private XElement Edge(string name, int line, int color, NewColor? better) =>
        line is > 0 and var n && n < Lines.Length ? new XElement(N + name, new XAttribute("style", Lines[n]), Color("color", color, better)) : new XElement(N + name);

    // ---- What rules change ----

    /// <summary>The changes a rule makes to a cell, as the description in the record tells them; the number of the entry in the new file.</summary>
    /// <param name="r">Stands at the beginning of the description.</param>
    /// <param name="length">How long it is, when it comes with new colours behind it.</param>
    public int? Rule(RecordReader r, int? length = null)
    {
        const int Fonts = 1 << 26, Aligns = 1 << 27, Borders = 1 << 28, Fills = 1 << 29, Locks = 1 << 30, Numbers = 1 << 25;
        var end = length is { } l ? r.Left - l : 0;
        int not = (int)r.Int(), more = r.Short();
        XElement? number = null;
        OldFont? font = null;
        (bool Bold, bool Italic, bool Strike, bool Underline, bool Raised, bool Color) has = default;
        if ((not & Numbers) != 0)
        {
            if ((more & 1) != 0)
            {
                // Its length, itself included, stands in front.
                var next = r.Left - r.Short();
                var code = Formats.FormatRules.Healed(r.Text());
                r.Skip(Math.Max(0, r.Left - next));
                number = new XElement(N + "numFmt", new XAttribute("numFmtId", FormatNumber(code)), new XAttribute("formatCode", code));
            }
            else
            {
                r.Byte();
                int id = r.Byte();
                number = new XElement(N + "numFmt", new XAttribute("numFmtId", id), new XAttribute("formatCode", _book.Formats.GetValueOrDefault(id) ?? Formats.BuiltInFormats.Code(id)));
            }
        }
        if ((not & Fonts) != 0)
        {
            r.Skip(64);
            uint size = r.Int(), kind = r.Int();
            int weight = r.Short(), raised = r.Short(), underline = r.Byte();
            r.Skip(3);
            var color = (int)r.Int();
            r.Int();
            var notKind = r.Int();
            bool notRaised = r.Int() != 0, notUnderline = r.Int() != 0, notWeight = r.Int() != 0;
            r.Skip(14);
            has = (!notWeight && weight != 0xFFFF, (notKind & 2) == 0, (notKind & 0x80) == 0, !notUnderline && underline != 0xFF, !notRaised && raised is 1 or 2, color is >= 0 and < 0x7FFF);
            font = new OldFont("", size is > 0 and < 8192 ? size / 20.0 : 0, weight >= 600, (kind & 2) != 0, (kind & 0x80) != 0, false, false, underline, raised, color, 0, 0);
        }
        if ((not & Aligns) != 0)
        {
            r.Skip(8);
        }
        uint border1 = 0, border2 = 0;
        if ((not & Borders) != 0)
        {
            (border1, border2) = (r.Int(), r.Int());
        }
        int pattern = 0, colors = 0;
        if ((not & Fills) != 0)
        {
            (pattern, colors) = (r.Short() >> 10, r.Short());
        }
        if ((not & Locks) != 0)
        {
            r.Skip(2);
        }
        var better = new Dictionary<int, NewColor>();
        if (length is not null && r.Left - end >= 8)
        {
            r.Skip(6);
            OldLook.ReadColors(r, r.Short(), better);
        }
        if (length is not null)
        {
            r.Skip(Math.Max(0, r.Left - end));
        }

        XElement? Flag(string name, bool known, bool on) => known ? on ? new XElement(N + name) : new XElement(N + name, new XAttribute("val", 0)) : null;
        XElement? letters = null;
        if (font is not null || better.ContainsKey(13))
        {
            letters = new XElement(N + "font", font is null ? null : new object?[]
            {
                Flag("b", has.Bold, font.Bold), Flag("i", has.Italic, font.Italic), Flag("strike", has.Strike, font.Strike),
                has.Underline ? Val("u", font.Underline switch { 1 => "single", 2 => "double", 0x21 => "singleAccounting", 0x22 => "doubleAccounting", _ => "none" }) : null,
                has.Raised ? Val("vertAlign", font.Raised == 1 ? "superscript" : "subscript") : null, font.Size is >= 1 and <= 409.5 ? Val("sz", font.Size.ToString("R", CultureInfo.InvariantCulture)) : null,
            }, better.ContainsKey(13) || has.Color ? Color("color", font?.Color ?? 0, better.GetValueOrDefault(13)) : null);
            letters = letters.HasElements ? letters : null;
        }
        XElement? fill = null;
        if ((not & Fills) != 0)
        {
            bool hasPattern = (not & 1 << 16) == 0, hasFore = (not & 1 << 17) == 0, hasBack = (not & 1 << 18) == 0;
            fill = new XElement(N + "fill", new XElement(N + "patternFill", hasPattern && pattern < Patterns.Length ? new XAttribute("patternType", Patterns[pattern]) : null,
                hasFore ? Color("fgColor", colors & 0x7F, better.GetValueOrDefault(4)) : null, hasBack ? Color("bgColor", (colors >> 7) & 0x7F, better.GetValueOrDefault(5)) : null));
        }
        XElement? border = null;
        if ((not & Borders) != 0)
        {
            XElement? Side(string name, int bit, uint line, uint color, int kind) => (not & 1 << bit) != 0 ? null : Edge(name, (int)(line & 15), (int)(color & 0x7F), better.GetValueOrDefault(kind));
            border = new XElement(N + "border", Side("left", 10, border1, border1 >> 16, 9), Side("right", 11, border1 >> 4, border1 >> 23, 10), Side("top", 12, border1 >> 8, border2, 7), Side("bottom", 13, border1 >> 12, border2 >> 7, 8));
        }
        if (letters is null && number is null && fill is null && border is null)
        {
            return null;
        }
        _rules.Add(new XElement(N + "dxf", letters, number, fill, border));
        return _rules.Count - 1;
    }

    private int FormatNumber(string code)
    {
        if (_book.Formats.FirstOrDefault(f => f.Value == code) is { Value: not null } known)
        {
            return known.Key;
        }
        var id = Math.Max(200, _book.Formats.Count == 0 ? 0 : _book.Formats.Keys.Max() + 1);
        _book.Formats[id] = code;
        return id;
    }

    // ---- The part ----

    public XElement Xml()
    {
        // Everything is asked for before it is written: the lists grow on the way.
        var styleXfs = _styles.OrderBy(s => s.Value).Select(s => Xf(_book.Looks[s.Key], null)).ToList();
        if (styleXfs.Count == 0)
        {
            styleXfs.Add(new XElement(N + "xf", new XAttribute("numFmtId", 0), new XAttribute("fontId", 0), new XAttribute("fillId", 0), new XAttribute("borderId", 0)));
        }
        if (_cellXfs.Count == 0)
        {
            _cellXfs.Add(new XElement(N + "xf", new XAttribute("numFmtId", 0), new XAttribute("fontId", 0), new XAttribute("fillId", 0), new XAttribute("borderId", 0), new XAttribute("xfId", 0)));
        }
        if (_fonts.Count == 0)
        {
            _fonts.Add(new XElement(N + "font", Val("sz", "10"), Val("name", "Arial")));
        }
        if (_borders.Count == 0)
        {
            _borders.Add(new XElement(N + "border", new XElement(N + "left"), new XElement(N + "right"), new XElement(N + "top"), new XElement(N + "bottom"), new XElement(N + "diagonal")));
        }
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var styles = new List<XElement>();
        foreach (var s in _book.Styles.Where(s => _styles.ContainsKey(s.Look)))
        {
            var isOwn = s.BuiltIn is >= 0 and <= 53;
            var name = s.Name ?? (s.BuiltIn < BuiltIns.Length ? BuiltIns[s.BuiltIn] + (s.BuiltIn is 1 or 2 ? (s.Level + 1).ToString(CultureInfo.InvariantCulture) : "") : "Style " + s.BuiltIn);
            if (name.Length is > 0 and <= 255 && names.Add(name))
            {
                styles.Add(new XElement(N + "cellStyle", new XAttribute("name", XText.Encode(name)), new XAttribute("xfId", _styles[s.Look]), isOwn ? new XAttribute("builtinId", s.BuiltIn) : null, isOwn && s.BuiltIn is 1 or 2 ? new XAttribute("iLevel", s.Level) : null));
            }
        }
        if (!styles.Exists(s => (string?)s.Attribute("builtinId") == "0"))
        {
            styles.Insert(0, new XElement(N + "cellStyle", new XAttribute("name", names.Contains("Normal") ? "Normal 0" : "Normal"), new XAttribute("xfId", 0), new XAttribute("builtinId", 0)));
        }
        XElement List(string name, List<XElement> all) => new(N + name, new XAttribute("count", all.Count), all);
        var formats = _book.Formats.Where(f => f.Value.Length is > 0 and <= 255).OrderBy(f => f.Key).Select(f => new XElement(N + "numFmt", new XAttribute("numFmtId", f.Key), new XAttribute("formatCode", XText.Encode(f.Value)))).ToList();
        return new XElement(N + "styleSheet", formats.Count > 0 ? List("numFmts", formats) : null, List("fonts", _fonts), List("fills", _fills), List("borders", _borders), List("cellStyleXfs", styleXfs), List("cellXfs", _cellXfs),
            List("cellStyles", styles), List("dxfs", _rules), new XElement(N + "tableStyles", new XAttribute("count", 0), new XAttribute("defaultTableStyle", "TableStyleMedium2"), new XAttribute("defaultPivotStyle", "PivotStyleLight16")),
            _book.Colors is { } own ? new XElement(N + "colors", new XElement(N + "indexedColors", Enumerable.Range(0, 64).Select(i => new XElement(N + "rgbColor", new XAttribute("rgb", "00" + (i < 8 ? Standard[i] : own[i - 8]).ToString("X6", CultureInfo.InvariantCulture)))))) : null);
    }

    private static readonly int[] Standard = [0x000000, 0xFFFFFF, 0xFF0000, 0x00FF00, 0x0000FF, 0xFFFF00, 0xFF00FF, 0x00FFFF];
}
