// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Sheets.Files.Old;
using Matrix.Sheets.Formats;
using static Matrix.Sheets.Files.Binary.Make;

namespace Matrix.Sheets.Files.Binary;

/// <summary>How cells look: the styles of a binary workbook become those of a new one, with the same numbers.</summary>
internal sealed class BinaryLooks
{
    private readonly record struct Font(int Size, int Flags, int Weight, int Raised, int Underline, int Family, int Charset, XAttribute[] Color, int Scheme, string Name);

    private readonly List<Font> _fonts = [];
    private readonly List<XElement> _formats = [];
    private readonly Dictionary<int, string> _codes = [];
    private readonly List<XElement> _fills = [];
    private readonly List<XElement> _borders = [];
    private readonly List<XElement> _styleXfs = [];
    private readonly List<XElement> _cellXfs = [];
    private readonly List<XElement> _styles = [];
    private readonly List<XElement> _rules = [];
    private readonly List<XElement> _tableStyles = [];
    private readonly List<XElement> _indexed = [];
    private readonly List<XElement> _recent = [];
    private readonly List<XElement> _extensions = [];
    private string? _tableStyle, _pivotStyle;

    /// <summary>So many parts of texts with a look of their own are taken along in a workbook.</summary>
    private const int MostParts = 300_000;

    private HashSet<string> _lost = [];
    private long _parts;

    /// <summary>How many formats of cells there are; a cell with a higher number would make the file a damaged one.</summary>
    public int Count => _cellXfs.Count;

    /// <summary>The same for what rules change.</summary>
    public int Rules => _rules.Count;

    // ---- Reading ----

    public static BinaryLooks Read(byte[]? part, HashSet<string> lost)
    {
        var looks = new BinaryLooks { _lost = lost };
        if (part is not null)
        {
            var r = new BinaryPart(part);
            var isStyle = false;
            while (r.Next())
            {
                try
                {
                    switch (r.Kind)
                    {
                        case 626: isStyle = true; break; // BrtBeginCellStyleXFs
                        case 617: isStyle = false; break; // BrtBeginCellXFs
                        case 47: (isStyle ? looks._styleXfs : looks._cellXfs).Add(looks.Xf(r, isStyle)); break;
                        default: looks.Take(r, lost); break;
                    }
                }
                catch (ShortRecordException)
                {
                    lost.Add("damaged");
                }
            }
            if (r.IsCut)
            {
                lost.Add("damaged");
            }
        }
        looks.Complete();
        return looks;
    }

    private void Take(BinaryPart r, HashSet<string> lost)
    {
        switch (r.Kind)
        {
            case 43: // BrtFont
                {
                    int size = r.Short(), flags = r.Short(), weight = r.Short(), raised = r.Short(), underline = r.Byte(), family = r.Byte(), charset = r.Byte();
                    r.Byte();
                    var color = Color(r);
                    int scheme = r.Byte();
                    _fonts.Add(new Font(size, flags, weight, raised, underline, family, charset, color, scheme, r.Text()));
                    break;
                }
            case 44: // BrtFmt
                {
                    var id = r.Short();
                    var code = FormatRules.Healed(r.Text());
                    if (code.Length is > 0 and <= 255 && _codes.TryAdd(id, code))
                    {
                        _formats.Add(Format(id, code));
                    }
                    break;
                }
            case 45: _fills.Add(E("fill", Fill(r))); break;
            case 46: _borders.Add(Border(r)); break;
            case 48: // BrtStyle
                {
                    int xf = r.Int(), flags = r.Short(), builtIn = r.Byte(), level = r.Byte();
                    var isOwn = (flags & 1) != 0 && builtIn <= 53;
                    _styles.Add(E("cellStyle", If("name", r.Text()), new XAttribute("xfId", xf), isOwn ? new XAttribute("builtinId", builtIn) : null, isOwn && builtIn is 1 or 2 ? new XAttribute("iLevel", level) : null,
                        On("hidden", (flags & 2) != 0), On("customBuiltin", isOwn && (flags & 4) != 0)));
                    break;
                }
            case 507: // BrtDXF
                r.Short();
                _rules.Add(Rule(r));
                break;
            case 508: // BrtBeginTableStyles
                r.Int();
                (_tableStyle, _pivotStyle) = (r.TextOrNull(), r.TextOrNull());
                break;
            case 510: // BrtBeginTableStyle
                {
                    var flags = r.Short();
                    r.Int();
                    _tableStyles.Add(E("tableStyle", If("name", r.Text()), Off("pivot", (flags & 2) == 0), Off("table", (flags & 4) == 0)));
                    break;
                }
            case 512 when _tableStyles.Count > 0: // BrtTableStyleElement
                {
                    int kind = r.Int(), size = r.Int(), look = r.Int();
                    if (kind >= 0 && kind < Elements.Length)
                    {
                        _tableStyles[^1].Add(E("tableStyleElement", new XAttribute("type", Elements[kind]), size is > 1 and <= 9 && kind is >= 5 and <= 8 ? new XAttribute("size", size) : null, look >= 0 ? new XAttribute("dxfId", look) : null));
                    }
                    break;
                }
            case 475: // BrtIndexedColor
                _indexed.Add(E("rgbColor", new XAttribute("rgb", $"00{r.Byte():X2}{r.Byte():X2}{r.Byte():X2}")));
                break;
            case 572: // BrtMRUColor
                _recent.Add(E("color", Color(r)));
                break;
            case 1142: // BrtBeginSlicerStyles
                r.Int();
                _extensions.Add(Ext("{EB79DEF2-80B8-43e5-95BD-54CBDDF9020C}", X14, "x14", new XElement(X14 + "slicerStyles", If("defaultSlicerStyle", r.Text()))));
                break;
            case 2098: // BrtBeginTimelineStyles
                r.Int();
                _extensions.Add(Ext("{9260A510-F301-46a8-8635-F512D64BE5F5}", X15, "x15", new XElement(X15 + "timelineStyles", If("defaultTimelineStyle", r.Text()))));
                break;
            case 1128 or 2093: // styles of slicers and timelines of the user's own
                lost.Add("slicerStyles");
                break;
        }
    }

    private static readonly string[] Elements =
    [
        "wholeTable", "headerRow", "totalRow", "firstColumn", "lastColumn", "firstRowStripe", "secondRowStripe", "firstColumnStripe", "secondColumnStripe", "firstHeaderCell", "lastHeaderCell", "firstTotalCell", "lastTotalCell",
        "firstSubtotalColumn", "secondSubtotalColumn", "thirdSubtotalColumn", "firstSubtotalRow", "secondSubtotalRow", "thirdSubtotalRow", "blankRow", "firstColumnSubheading", "secondColumnSubheading", "thirdColumnSubheading",
        "firstRowSubheading", "secondRowSubheading", "thirdRowSubheading", "pageFieldLabels", "pageFieldValues",
    ];

    /// <summary>The first of each has to be there, whatever has been read.</summary>
    private void Complete()
    {
        if (_fonts.Count == 0)
        {
            _fonts.Add(new Font(220, 0, 400, 0, 0, 2, 0, [], 0, "Calibri"));
        }
        if (_fills.Count == 0)
        {
            _fills.AddRange([E("fill", E("patternFill", new XAttribute("patternType", "none"))), E("fill", E("patternFill", new XAttribute("patternType", "gray125")))]);
        }
        if (_borders.Count == 0)
        {
            _borders.Add(E("border", E("left"), E("right"), E("top"), E("bottom"), E("diagonal")));
        }
        XElement Plain() => E("xf", new XAttribute("numFmtId", 0), new XAttribute("fontId", 0), new XAttribute("fillId", 0), new XAttribute("borderId", 0));
        if (_styleXfs.Count == 0)
        {
            _styleXfs.Add(Plain());
        }
        if (_cellXfs.Count == 0)
        {
            _cellXfs.Add(Plain());
        }
        // A number beyond the end of its list would make the whole file a damaged one.
        foreach (var xf in _styleXfs.Concat(_cellXfs))
        {
            foreach (var (name, count) in (ReadOnlySpan<(string, int)>)[("fontId", _fonts.Count), ("fillId", _fills.Count), ("borderId", _borders.Count), ("xfId", _styleXfs.Count)])
            {
                if (xf.Attribute(name) is { } a && (int)a >= count)
                {
                    a.Value = "0";
                }
            }
        }
        foreach (var e in _tableStyles.Elements().Where(e => (int?)e.Attribute("dxfId") >= _rules.Count).ToList())
        {
            e.Remove();
        }
        _styles.RemoveAll(s => (long)s.Attribute("xfId")! is var n && (n < 0 || n >= _styleXfs.Count) || (string?)s.Attribute("name") is "" or null);
    }

    // ---- Colours ----

    /// <summary>The attributes of a colour; none for one that is not told.</summary>
    public static XAttribute[] Color(BinaryPart r)
    {
        int kind = r.Byte() >> 1, index = r.Byte(), tint = (short)r.Short();
        int red = r.Byte(), green = r.Byte(), blue = r.Byte(), alpha = r.Byte();
        return Colored(kind, index, tint, red, green, blue, alpha);
    }

    private static XAttribute[] Colored(int kind, int index, int tint, int red, int green, int blue, int alpha)
    {
        XAttribute[] lighter = tint == 0 ? [] : [new XAttribute("tint", (tint / 32767.0).ToString("R", CultureInfo.InvariantCulture))];
        return kind switch
        {
            0 => [new XAttribute("auto", 1)],
            1 => [new XAttribute("indexed", index), .. lighter],
            2 => [new XAttribute("rgb", $"{alpha:X2}{red:X2}{green:X2}{blue:X2}"), .. lighter],
            3 when index < 12 => [new XAttribute("theme", index), .. lighter],
            _ => [],
        };
    }

    // ---- Fonts ----

    private static XElement Val(string name, object value) => E(name, new XAttribute("val", value));

    private static string? Underlined(int kind) => kind switch { 1 => "single", 2 => "double", 0x21 => "singleAccounting", 0x22 => "doubleAccounting", _ => null };

    private static IEnumerable<XElement?> Parts(Font f, string name)
    {
        XElement? Flag(string n, bool on) => on ? E(n) : null;
        yield return Flag("b", f.Weight >= 600);
        yield return Flag("i", (f.Flags & 2) != 0);
        yield return Flag("strike", (f.Flags & 8) != 0);
        yield return Flag("condense", (f.Flags & 0x40) != 0);
        yield return Flag("extend", (f.Flags & 0x80) != 0);
        yield return Flag("outline", (f.Flags & 0x10) != 0);
        yield return Flag("shadow", (f.Flags & 0x20) != 0);
        yield return Underlined(f.Underline) is { } line ? line == "single" ? E("u") : Val("u", line) : null;
        yield return f.Raised is 1 or 2 ? Val("vertAlign", f.Raised == 1 ? "superscript" : "subscript") : null;
        yield return Val("sz", Number(f.Size is >= 20 and <= 8191 ? f.Size / 20.0 : 11));
        yield return f.Color is [] or [{ Name.LocalName: "auto" }] ? null : E("color", f.Color);
        yield return Val(name, f.Name.Length > 0 ? XText.Encode(f.Name[..Math.Min(f.Name.Length, 31)]) : "Calibri");
        yield return f.Family is > 0 and <= 5 ? Val("family", f.Family) : null;
        yield return f.Charset > 0 ? Val("charset", f.Charset) : null;
        yield return f.Scheme is 1 or 2 ? Val("scheme", f.Scheme == 1 ? "major" : "minor") : null;
    }

    /// <summary>A text with several looks, or the plain one.</summary>
    /// <param name="name">"si" for the common texts, "is" for one in a cell, "text" for those of notes.</param>
    /// <param name="text">The text.</param>
    public XElement Text(string name, (string Letters, (int At, int Font)[] Runs, (string Letters, int From, int Length, int Font, int Kind)[] Hints) text)
    {
        var (letters, runs, hints) = text;
        _parts += runs.Length;
        if (_parts > MostParts)
        {
            // Every part takes a thousand bytes and more once it is written down.
            runs = [];
            _lost.Add("damaged");
        }
        var parts = new List<XElement>();
        if (runs.Length == 0 || letters.Length == 0)
        {
            parts.Add(T(letters));
        }
        for (var i = -1; i < runs.Length && letters.Length > 0 && runs.Length > 0; i++)
        {
            var from = i < 0 ? 0 : Math.Min(runs[i].At, letters.Length);
            var to = i + 1 < runs.Length ? Math.Min(runs[i + 1].At, letters.Length) : letters.Length;
            if (to > from)
            {
                parts.Add(E("r", i >= 0 && runs[i].Font < _fonts.Count ? E("rPr", Parts(_fonts[runs[i].Font], "rFont")) : null, T(letters[from..to])));
            }
        }
        foreach (var h in hints.Where(h => h.Letters.Length > 0 && h.Length > 0 && h.From + h.Length <= letters.Length))
        {
            parts.Add(E("rPh", new XAttribute("sb", h.From), new XAttribute("eb", h.From + h.Length), T(h.Letters)));
        }
        if (hints.Length > 0 && hints[0].Font < _fonts.Count)
        {
            parts.Add(Hint(hints[0].Font, hints[0].Kind & 3, (hints[0].Kind >> 2) & 3));
        }
        return E(name, parts);
    }

    /// <summary>How hints for pronouncing are shown.</summary>
    public static XElement Hint(int font, int kind, int place) => E("phoneticPr", new XAttribute("fontId", font),
        kind == 1 ? null : new XAttribute("type", kind switch { 0 => "halfwidthKatakana", 2 => "Hiragana", _ => "noConversion" }), place == 1 ? null : new XAttribute("alignment", place switch { 0 => "noControl", 2 => "center", _ => "distributed" }));

    private static XElement T(string s) => E("t", s.Length > 0 && (char.IsWhiteSpace(s[0]) || char.IsWhiteSpace(s[^1]) || s.Contains('\n')) ? new XAttribute(XNamespace.Xml + "space", "preserve") : null, XText.Encode(s));

    // ---- The rest of a format ----

    private static XElement Format(int id, string code) => E("numFmt", new XAttribute("numFmtId", id), If("formatCode", code));

    /// <summary>What a number of a format means.</summary>
    public string? Code(int id) => _codes.GetValueOrDefault(id) ?? BuiltInFormats.Code(id);

    private static XElement Fill(BinaryPart r)
    {
        var pattern = r.Int();
        XAttribute[] fore = Color(r), back = Color(r);
        if (pattern != 40)
        {
            // The usual colours are not told: those of letters and paper.
            bool Counts(XAttribute[] color, string usual) => color.Length > 0 && !(color is [{ Name.LocalName: "indexed" } a] && a.Value == usual);
            return E("patternFill", new XAttribute("patternType", pattern >= 0 && pattern < OldLooks.Patterns.Length ? OldLooks.Patterns[pattern] : "solid"), Counts(fore, pattern == 1 ? "" : "64") ? E("fgColor", fore) : null, Counts(back, "65") ? E("bgColor", back) : null);
        }
        var isPath = r.Int() == 1;
        double degree = r.Double(), left = r.Double(), right = r.Double(), top = r.Double(), bottom = r.Double();
        var fill = Gradient(isPath, degree, left, right, top, bottom);
        for (int i = 0, n = r.Int(); i < n; i++)
        {
            var color = Color(r);
            fill.Add(E("stop", new XAttribute("position", Number(r.Double())), E("color", color)));
        }
        return fill;
    }

    private static XElement Gradient(bool isPath, double degree, double left, double right, double top, double bottom)
    {
        XAttribute? Part(string name, double value) => value != 0 && double.IsFinite(value) ? new XAttribute(name, Number(value)) : null;
        return E("gradientFill", isPath ? new XAttribute("type", "path") : null, Part("degree", degree), Part("left", left), Part("right", right), Part("top", top), Part("bottom", bottom));
    }

    private static XElement Edge(string name, int line, XAttribute[] color) =>
        line > 0 && line < OldLooks.Lines.Length ? E(name, new XAttribute("style", OldLooks.Lines[line]), color.Length > 0 ? E("color", color) : null) : E(name);

    private static XElement Border(BinaryPart r)
    {
        var flags = r.Byte();
        XElement Side(string name)
        {
            int line = r.Byte();
            r.Byte();
            return Edge(name, line, Color(r));
        }
        XElement top = Side("top"), bottom = Side("bottom"), left = Side("left"), right = Side("right"), diagonal = Side("diagonal");
        return E("border", On("diagonalUp", (flags & 2) != 0), On("diagonalDown", (flags & 1) != 0), left, right, top, bottom, diagonal);
    }

    private XElement Xf(BinaryPart r, bool isStyle)
    {
        int parent = r.Short(), format = r.Short(), font = r.Short(), fill = r.Short(), border = r.Short(), turn = r.Byte(), indent = r.Byte(), flags = r.Short(), own = r.Short();
        int across = flags & 7, down = (flags >> 3) & 7, reading = (flags >> 10) & 3;
        XAttribute?[] align =
        [
            across > 0 ? new XAttribute("horizontal", OldLooks.Across[across]) : null, down != 2 && down < OldLooks.Down.Length ? new XAttribute("vertical", OldLooks.Down[down]) : null, turn is > 0 and <= 180 or 255 ? new XAttribute("textRotation", turn) : null,
            On("wrapText", (flags & 0x40) != 0), indent is > 0 and <= 250 ? new XAttribute("indent", indent) : null, On("justifyLastLine", (flags & 0x80) != 0 && across == 7), On("shrinkToFit", (flags & 0x100) != 0), reading is 1 or 2 ? new XAttribute("readingOrder", reading) : null,
        ];
        bool open = (flags & 0x1000) == 0, hidden = (flags & 0x2000) != 0, isAligned = align.Any(a => a is not null);
        // For a style the marks say what it leaves alone, for cells what differs from the style.
        XAttribute? Apply(string name, int bit) => (own & bit) == 0 ? null : new XAttribute(name, isStyle ? 0 : 1);
        return E("xf", new XAttribute("numFmtId", format), new XAttribute("fontId", font), new XAttribute("fillId", fill), new XAttribute("borderId", border), isStyle ? null : new XAttribute("xfId", parent == 0xFFFF ? 0 : parent),
            On("quotePrefix", (flags & 0x8000) != 0), On("pivotButton", (flags & 0x4000) != 0), Apply("applyNumberFormat", 1), Apply("applyFont", 2), Apply("applyFill", 0x10), Apply("applyBorder", 8), Apply("applyAlignment", 4), Apply("applyProtection", 0x20),
            isAligned ? E("alignment", align) : null, open || hidden ? E("protection", Off("locked", open), On("hidden", hidden)) : null);
    }

    // ---- What rules change ----

    /// <summary>The changes a rule, a table or a style of tables makes to a cell: a list of single properties, each with its kind and length.</summary>
    public XElement Rule(BinaryPart r, XNamespace? ns = null)
    {
        r.Short();
        List<XElement?> font = [], align = [], sides = [];
        XElement? fore = null, back = null, gradient = null, letters = null, scheme = null, family = null, charset = null, size = null, name = null, line = null, raised = null;
        XAttribute? pattern = null, locked = null, hidden = null, up = null, down = null;
        List<XAttribute> aligned = [];
        var flags = new Dictionary<int, bool>();
        int? format = null;
        string? code = null;
        for (int i = 0, n = r.Short(); i < n; i++)
        {
            int kind = r.Short(), length = r.Short() - 4;
            var end = r.Left - length;
            if (length < 0 || end < 0)
            {
                throw new ShortRecordException();
            }
            switch (kind)
            {
                case 0x00: pattern = r.Byte() is var p && p < OldLooks.Patterns.Length ? new XAttribute("patternType", OldLooks.Patterns[p]) : null; break;
                case 0x01: fore = Colored("fgColor"); break;
                case 0x02: back = Colored("bgColor"); break;
                case 0x03: gradient = Gradient(r.Int() == 1, r.Double(), r.Double(), r.Double(), r.Double(), r.Double()); break;
                case 0x04:
                    r.Short();
                    gradient?.Add(E("stop", new XAttribute("position", Number(r.Double())), Colored("color")));
                    break;
                case 0x05: letters = Colored("color"); break;
                case >= 0x06 and <= 0x0C:
                    var color = Color(r);
                    sides.Add(Edge(kind switch { 6 => "top", 7 => "bottom", 8 => "left", 9 => "right", 10 => "diagonal", 11 => "vertical", _ => "horizontal" }, r.Short(), color));
                    break;
                case 0x0D: up = On("diagonalUp", r.Byte() != 0); break;
                case 0x0E: down = On("diagonalDown", r.Byte() != 0); break;
                case 0x0F: aligned.Add(new XAttribute("horizontal", OldLooks.Across[Math.Min((int)r.Byte(), 7)])); break;
                case 0x10: aligned.Add(new XAttribute("vertical", OldLooks.Down[Math.Min((int)r.Byte(), 4)])); break;
                case 0x11: aligned.Add(new XAttribute("textRotation", r.Byte())); break;
                case 0x12: aligned.Add(new XAttribute("indent", r.Short())); break;
                case 0x13: aligned.Add(new XAttribute("readingOrder", r.Byte())); break;
                case 0x14: aligned.Add(new XAttribute("wrapText", r.Byte() != 0 ? 1 : 0)); break;
                case 0x15: aligned.Add(new XAttribute("justifyLastLine", r.Byte() != 0 ? 1 : 0)); break;
                case 0x16: aligned.Add(new XAttribute("shrinkToFit", r.Byte() != 0 ? 1 : 0)); break;
                case 0x18: name = r.Short() * 2 is var many && many > 0 ? Val("name", XText.Encode(System.Text.Encoding.Unicode.GetString(r.Bytes(many)))) : null; break;
                case 0x19: flags[kind] = r.Short() >= 600; break;
                case 0x1A: line = Val("u", Underlined(r.Short()) ?? "none"); break;
                case 0x1B: raised = Val("vertAlign", r.Short() switch { 1 => "superscript", 2 => "subscript", _ => "baseline" }); break;
                case >= 0x1C and <= 0x21: flags[kind] = r.Byte() != 0; break;
                case 0x22: charset = Val("charset", r.Byte()); break;
                case 0x23: family = r.Byte() is > 0 and <= 5 and var kindOf ? Val("family", kindOf) : null; break;
                case 0x24: size = r.Int() is >= 20 and <= 8191 and var twips ? Val("sz", Number(twips / 20.0)) : null; break;
                case 0x25: scheme = r.Byte() switch { 1 => Val("scheme", "major"), 2 => Val("scheme", "minor"), _ => null }; break;
                case 0x26: code = System.Text.Encoding.Unicode.GetString(r.Bytes(r.Short() * 2)); break;
                case 0x29: format = r.Short(); break;
                case 0x2A: aligned.Add(new XAttribute("relativeIndent", (short)r.Short())); break;
                case 0x2B: locked = new XAttribute("locked", r.Byte() != 0 ? 1 : 0); break;
                case 0x2C: hidden = new XAttribute("hidden", r.Byte() != 0 ? 1 : 0); break;
            }
            r.Skip(r.Left - end);
        }
        XElement Colored(string n) => E(n, Color(r));
        XElement? Flag(string n, int kind) => flags.TryGetValue(kind, out var on) ? on ? E(n) : Val(n, 0) : null;
        // Bold and italic belong together: where one is told, Excel tells of both.
        font.AddRange([Flag("b", 0x19), Flag("i", 0x1C), Flag("strike", 0x1D), Flag("condense", 0x20), Flag("extend", 0x21), Flag("outline", 0x1E), Flag("shadow", 0x1F), line, raised, size, letters, name, family, charset, scheme]);
        string[] order = ["left", "right", "top", "bottom", "diagonal", "vertical", "horizontal"];
        var fill = gradient ?? (pattern is null && fore is null && back is null ? null : E("patternFill", pattern, fore, back));
        code ??= format is { } known ? Code(known) : null;
        var all = E("dxf", Any(E("font", font)), code is { Length: > 0 and <= 255 } ? Format(format ?? NumberOf(code), code) : null, fill is null ? null : E("fill", fill), aligned.Count > 0 ? E("alignment", aligned.DistinctBy(a => a.Name)) : null,
            sides.Count > 0 || up is not null || down is not null ? E("border", up, down, sides.OfType<XElement>().DistinctBy(s => s.Name).OrderBy(s => Array.IndexOf(order, s.Name.LocalName))) : null,
            locked is null && hidden is null ? null : E("protection", locked, hidden));
        if (ns is not null)
        {
            // Rules of Excel 2010 and later have their looks with them, and the element around them is a new one.
            return new XElement(ns + "dxf", all.Elements());
        }
        return all;
    }

    private int NumberOf(string code) => _codes.FirstOrDefault(c => c.Value == code) is { Value: not null } known ? known.Key : Math.Max(200, _codes.Count == 0 ? 0 : _codes.Keys.Max() + 1);

    // ---- The part ----

    public XElement Xml()
    {
        if (!_styles.Exists(s => (string?)s.Attribute("builtinId") == "0"))
        {
            _styles.Insert(0, E("cellStyle", new XAttribute("name", _styles.Exists(s => string.Equals((string?)s.Attribute("name"), "Normal", StringComparison.OrdinalIgnoreCase)) ? "Normal 0" : "Normal"), new XAttribute("xfId", 0), new XAttribute("builtinId", 0)));
        }
        foreach (var s in _tableStyles)
        {
            s.SetAttributeValue("count", s.Elements().Count());
        }
        return E("styleSheet", List("numFmts", _formats), List("fonts", [.. _fonts.Select(f => E("font", Parts(f, "name")))]), List("fills", _fills), List("borders", _borders), List("cellStyleXfs", _styleXfs), List("cellXfs", _cellXfs),
            List("cellStyles", _styles), E("dxfs", new XAttribute("count", _rules.Count), _rules), E("tableStyles", new XAttribute("count", _tableStyles.Count), If("defaultTableStyle", _tableStyle), If("defaultPivotStyle", _pivotStyle), _tableStyles),
            _indexed.Count > 0 || _recent.Count > 0 ? E("colors", _indexed.Count > 0 ? E("indexedColors", _indexed) : null, _recent.Count > 0 ? E("mruColors", _recent) : null) : null,
            _extensions.Count > 0 ? E("extLst", _extensions) : null);
    }
}
