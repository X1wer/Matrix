// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Matrix.Sheets.Formats;

namespace Matrix.Sheets.Files.Foreign;

/// <summary>The names of the parts of OpenDocument.</summary>
internal static class Odf
{
    private const string Base = "urn:oasis:names:tc:opendocument:xmlns:";

    public static readonly XNamespace Office = Base + "office:1.0", Table = Base + "table:1.0", Text = Base + "text:1.0", Style = Base + "style:1.0", Fo = Base + "xsl-fo-compatible:1.0", Numbers = Base + "datastyle:1.0", Draw = Base + "drawing:1.0",
        Svg = Base + "svg-compatible:1.0", Config = Base + "config:1.0", Meta = Base + "meta:1.0", Manifest = Base + "manifest:1.0", Link = "http://www.w3.org/1999/xlink", Dc = "http://purl.org/dc/elements/1.1/",
        Calc = "urn:org:documentfoundation:names:experimental:calc:xmlns:calcext:1.0", Lo = "urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0";

    /// <summary>A length in points: "1.69333cm", "15pt", "0.7in", "20px".</summary>
    public static double? Points(string? text)
    {
        if (text is not { Length: > 2 and < 40 })
        {
            return null;
        }
        var unit = text.Length;
        while (unit > 0 && (char.IsAsciiLetter(text[unit - 1]) || text[unit - 1] == '%'))
        {
            unit--;
        }
        return Foreign.Real(text[..unit]) is { } n ? text[unit..] switch { "cm" => n * 72 / 2.54, "mm" => n * 72 / 25.4, "in" or "inch" => n * 72, "pt" => n, "pc" => n * 12, "px" => n * 0.75, _ => null } : null;
    }

    public static string? Get(XElement? e, XName name) => (string?)e?.Attribute(name);
}

/// <summary>
/// The looks a document gives names to: those of cells (one may stand behind another), columns, rows, sheets and letters, and the number formats,
/// which are told piece by piece and become a code here.
/// </summary>
internal sealed partial class OpenStyles
{
    private readonly Dictionary<(string Family, string Name), XElement> _styles = [];
    private readonly Dictionary<string, XElement> _formats = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _codes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _fonts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, NewLook> _looks = new(StringComparer.Ordinal);
    private XElement? _usual;

    /// <summary>Takes in the named, the automatic and the usual styles of a part.</summary>
    public void Read(XElement? part)
    {
        foreach (var f in part?.Element(Odf.Office + "font-face-decls")?.Elements(Odf.Style + "font-face") ?? [])
        {
            if (Odf.Get(f, Odf.Style + "name") is { } name)
            {
                _fonts[name] = (Odf.Get(f, Odf.Svg + "font-family") ?? name).Split(',')[0].Trim(' ', '\'', '"');
            }
        }
        foreach (var e in (part?.Element(Odf.Office + "styles")?.Elements() ?? []).Concat(part?.Element(Odf.Office + "automatic-styles")?.Elements() ?? []))
        {
            var name = Odf.Get(e, Odf.Style + "name");
            if (e.Name == Odf.Style + "default-style")
            {
                _usual = Odf.Get(e, Odf.Style + "family") == "table-cell" ? e : _usual;
            }
            else if (name is null)
            {
            }
            else if (e.Name == Odf.Style + "style")
            {
                _styles[(Odf.Get(e, Odf.Style + "family") ?? "", name)] = e;
            }
            else if (e.Name.Namespace == Odf.Numbers)
            {
                _formats[name] = e;
            }
            else if (e.Name == Odf.Style + "page-layout")
            {
                Pages[name] = e;
            }
        }
        foreach (var m in part?.Element(Odf.Office + "master-styles")?.Elements(Odf.Style + "master-page") ?? [])
        {
            if (Odf.Get(m, Odf.Style + "name") is { } name)
            {
                Masters[name] = m;
            }
        }
    }

    public Dictionary<string, XElement> Pages { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, XElement> Masters { get; } = new(StringComparer.Ordinal);

    /// <summary>The element of a style; null for one that is not there.</summary>
    public XElement? Find(string family, string? name) => name is null ? null : _styles.GetValueOrDefault((family, name));

    /// <summary>What a style of columns, rows or sheets says.</summary>
    public XElement? Properties(string family, string? name) => Find(family, name)?.Elements().FirstOrDefault(e => e.Name.LocalName == family + "-properties");

    // ---- Cells ----

    /// <summary>The look of cells that say nothing.</summary>
    public NewLook Plain => (_styles.ContainsKey(("table-cell", "Default")) ? Look("Default") : new NewLook()).Over(_usual is null ? new NewLook() : Own(_usual)).Over(new NewLook { Font = new NewFont { Name = "Calibri", Size = 11 } });

    /// <summary>The look of a style of cells, with everything behind it.</summary>
    public NewLook Look(string name) => Look(name, 0);

    private NewLook Look(string name, int depth)
    {
        if (_looks.TryGetValue(name, out var known))
        {
            return known;
        }
        if (Find("table-cell", name) is not { } e)
        {
            return new NewLook();
        }
        var own = Own(e);
        if (Odf.Get(e, Odf.Style + "parent-style-name") is { } parent && parent != name && depth < 30)
        {
            own = own.Over(Look(parent, depth + 1));
        }
        return _looks[name] = own;
    }

    /// <summary>What a style changes: only what it says itself, and the styles behind it but for the one all have.</summary>
    public NewLook Changes(string? name)
    {
        var look = new NewLook();
        for (var depth = 0; depth < 20 && name is not (null or "Default") && Find("table-cell", name) is { } e; depth++)
        {
            look = look.Over(Own(e));
            name = Odf.Get(e, Odf.Style + "parent-style-name");
        }
        return look;
    }

    private NewLook Own(XElement e)
    {
        var look = new NewLook();
        if (e.Element(Odf.Style + "table-cell-properties") is { } cell)
        {
            string? Fo(string name) => Odf.Get(cell, Odf.Fo + name);
            string? St(string name) => Odf.Get(cell, Odf.Style + name);
            var all = Line(Fo("border"));
            var turn = Foreign.Real(St("rotation-angle")?.Replace("deg", "", StringComparison.Ordinal)) is { } angle ? (int)Math.Round(((angle % 360) + 360) % 360) : (int?)null;
            var locked = St("cell-protect");
            look = look with
            {
                Fill = Foreign.Color(Fo("background-color")), Left = Line(Fo("border-left")) ?? all, Right = Line(Fo("border-right")) ?? all, Top = Line(Fo("border-top")) ?? all, Bottom = Line(Fo("border-bottom")) ?? all,
                Falling = Line(St("diagonal-tl-br")), Rising = Line(St("diagonal-bl-tr")), Wraps = Fo("wrap-option") switch { "wrap" => true, "no-wrap" => false, _ => null }, Shrinks = St("shrink-to-fit") switch { "true" => true, "false" => false, _ => null },
                Down = St("vertical-align") switch { "top" => "top", "middle" => "center", "bottom" or "automatic" => "bottom", _ => null },
                Turn = St("direction") == "ttb" ? 255 : turn is null ? null : turn <= 90 ? turn : turn >= 270 ? 90 + (360 - turn) : 0,
                IsOpen = locked is null ? null : locked is "none" or "formula-hidden", HidesFormula = locked is null ? null : locked.Contains("hidden", StringComparison.Ordinal),
                Direction = St("writing-mode") switch { "lr-tb" => 1, "rl-tb" => 2, _ => null },
            };
            if (St("repeat-content") == "true")
            {
                look = look with { Across = "fill" };
            }
            // "Automatic" says that numbers stand on the right and texts on the left, whatever else is noted.
            if (St("text-align-source") == "value-type")
            {
                look = look with { Across = "general" };
            }
        }
        if (e.Element(Odf.Style + "paragraph-properties") is { } lines)
        {
            look = look with
            {
                Across = look.Across ?? Odf.Get(lines, Odf.Fo + "text-align") switch { "start" or "left" => "left", "end" or "right" => "right", "center" => "center", "justify" => "justify", _ => null },
                // A step in is about nine points wide.
                Indent = Odf.Points(Odf.Get(lines, Odf.Fo + "margin-left")) is > 0 and < 2000 and var step ? (int)Math.Round(step / 9.9) : null,
            };
        }
        if (e.Element(Odf.Style + "text-properties") is { } letters)
        {
            look = look with { Font = Font(letters) };
        }
        return Odf.Get(e, Odf.Style + "data-style-name") is { } format ? look with { Format = Code(format) } : look;
    }

    /// <summary>The look of a run of letters; null when the style is not there.</summary>
    public NewFont? Letters(string? name)
    {
        var font = (NewFont?)null;
        for (var depth = 0; depth < 20 && Find("text", name) is { } e; depth++)
        {
            var own = e.Element(Odf.Style + "text-properties") is { } p ? Font(p) : new NewFont();
            font = font?.Over(own) ?? own;
            name = Odf.Get(e, Odf.Style + "parent-style-name");
        }
        return font == new NewFont() ? null : font;
    }

    private NewFont Font(XElement p)
    {
        string? Fo(string name) => Odf.Get(p, Odf.Fo + name);
        string? St(string name) => Odf.Get(p, Odf.Style + name);
        var line = St("text-underline-style");
        var raised = St("text-position");
        var name = St("font-name") is { } known ? _fonts.GetValueOrDefault(known, known) : Fo("font-family")?.Split(',')[0].Trim(' ', '\'', '"');
        return new NewFont
        {
            Name = name is { Length: > 0 } ? name : null, Size = Odf.Points(Fo("font-size")), Color = St("use-window-font-color") == "true" ? -1 : Foreign.Color(Fo("color")),
            Bold = Fo("font-weight") switch { "bold" => true, "normal" => false, { } weight => Foreign.Whole(weight) >= 600, _ => null }, Italic = Fo("font-style") switch { "italic" or "oblique" => true, "normal" => false, _ => null },
            Underline = line is null ? null : line == "none" ? "none" : St("text-underline-type") == "double" ? "double" : "single",
            Strike = St("text-line-through-style") is { } strike ? strike != "none" : St("text-line-through-type") is { } kind ? kind != "none" : null,
            Raised = raised is null ? null : raised.StartsWith("super", StringComparison.Ordinal) ? "superscript" : raised.StartsWith("sub", StringComparison.Ordinal) ? "subscript"
                : Foreign.Real(raised.Split(' ')[0].TrimEnd('%')) switch { > 0 => "superscript", < 0 => "subscript", _ => "baseline" },
        };
    }

    /// <summary>"0.06pt solid #000000", "thin solid #000000", "none".</summary>
    private static NewEdge? Line(string? text)
    {
        if (text is null)
        {
            return null;
        }
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0 || words.Contains("none") || words.Contains("hidden"))
        {
            return new NewEdge("none", null);
        }
        var width = words.Select(w => w switch { "thin" => 0.75, "medium" => 1.75, "thick" => 2.5, _ => Odf.Points(w) ?? -1 }).FirstOrDefault(w => w >= 0, 0.75);
        var color = words.Select(Foreign.Color).FirstOrDefault(c => c is not null);
        bool Is(string kind) => words.Contains(kind);
        // The boundaries lie between the widths the menus of the other programs offer: 0.05, 0.75, 1.5 (1.75) and 2.5 points.
        var style = Is("double") || Is("double-thin") ? "double" : Is("dotted") ? "dotted" : Is("dashed") ? width > 1.2 ? "mediumDashed" : "dashed" : Is("fine-dashed") ? "dashed" : Is("dash-dot") ? width > 1.2 ? "mediumDashDot" : "dashDot"
            : Is("dash-dot-dot") ? width > 1.2 ? "mediumDashDotDot" : "dashDotDot" : width < 0.04 ? "hair" : width <= 1.2 ? "thin" : width < 2.2 ? "medium" : "thick";
        return new NewEdge(style, color is >= 0 ? color : null);
    }

    // ---- Formats ----

    /// <summary>The code of a number format; "General" for one that cannot be said.</summary>
    public string Code(string name)
    {
        if (_codes.TryGetValue(name, out var known))
        {
            return known;
        }
        _codes[name] = "General";
        if (!_formats.TryGetValue(name, out var e))
        {
            return "General";
        }
        var code = Sections(e);
        return _codes[name] = code.Length is > 0 and <= 255 && NumberFormat.IsWellFormed(code) ? code : "General";
    }

    [GeneratedRegex(@"^\s*value\(\)\s*(<=|>=|!=|<|>|=)\s*(-?[\d.]+(?:[eE][+-]?\d+)?)\s*$")]
    private static partial Regex Condition();

    /// <summary>A format may be made of several, each for a part of the numbers: up to three in a code, and one for texts.</summary>
    private string Sections(XElement e)
    {
        var maps = new List<(string Sign, double Limit, string Code)>();
        foreach (var m in e.Elements(Odf.Style + "map").Take(3))
        {
            if (Condition().Match(Odf.Get(m, Odf.Style + "condition") ?? "") is not { Success: true } c || Foreign.Real(c.Groups[2].Value) is not { } limit || !_formats.TryGetValue(Odf.Get(m, Odf.Style + "apply-style-name") ?? "", out var other) || other == e)
            {
                return One(e);
            }
            maps.Add((c.Groups[1].Value, limit, One(other)));
        }
        var own = One(e);
        if (maps.Count == 0)
        {
            return own;
        }
        if (e.Name == Odf.Numbers + "text-style")
        {
            // Three for numbers in front of the one for texts.
            return maps.Count == 3 ? string.Join(';', maps.Select(m => m.Code)) + ";" + own : maps.Count == 2 ? $"{maps[0].Code};{maps[1].Code};{maps[0].Code};{own}" : own;
        }
        // General in a section stands there by its name; "Standard" of the language is the same.
        return maps switch
        {
            [(">=", 0, var zero)] => zero == own ? own : $"{zero};{own}",
            [(">", 0, var more)] => $"[>0]{more};{own}",
            [("<", 0, var less)] => $"[<0]{less};{own}",
            [(">", 0, var more), ("<", 0, var less)] => $"{more};{less};{own}",
            [(">", 0, var more), ("=", 0, var zero)] => $"{more};{own};{zero}",
            [var one] => $"[{Sign(one.Sign)}{Limit(one.Limit)}]{one.Code};{own}",
            [var one, var two, ..] => $"[{Sign(one.Sign)}{Limit(one.Limit)}]{one.Code};[{Sign(two.Sign)}{Limit(two.Limit)}]{two.Code};{own}",
            _ => own,
        };
        static string Sign(string s) => s == "!=" ? "<>" : s;
        static string Limit(double v) => v.ToString("0.############", CultureInfo.InvariantCulture);
    }

    private static readonly Dictionary<int, string> Colors = new() { [0] = "[Black]", [0xFFFFFF] = "[White]", [0xFF0000] = "[Red]", [0x00FF00] = "[Green]", [0x0000FF] = "[Blue]", [0xFFFF00] = "[Yellow]", [0xFF00FF] = "[Magenta]", [0x00FFFF] = "[Cyan]" };

    /// <summary>One format without its conditions.</summary>
    private static string One(XElement e)
    {
        var sb = new StringBuilder();
        var isDate = e.Name.LocalName is "date-style" or "time-style";
        var isPercent = e.Name.LocalName == "percentage-style";
        // A duration goes on after 24 hours.
        var isLong = Odf.Get(e, Odf.Numbers + "truncate-on-overflow") == "false";
        if (Foreign.Color(Odf.Get(e.Element(Odf.Style + "text-properties"), Odf.Fo + "color")) is { } color && Colors.TryGetValue(color, out var named))
        {
            sb.Append(named);
        }
        foreach (var p in e.Elements().Where(p => p.Name.Namespace == Odf.Numbers || p.Name.Namespace == Odf.Lo).Take(200))
        {
            string? Of(string name) => Odf.Get(p, Odf.Numbers + name);
            int Many(string name, int usual) => Math.Clamp(Foreign.Whole(Of(name)) ?? usual, 0, 30);
            var isFull = Of("style") == "long";
            switch (p.Name.LocalName)
            {
                case "text":
                    Literal(sb, p.Value, isPercent, isDate);
                    break;
                case "text-content":
                    sb.Append('@');
                    break;
                case "currency-symbol":
                    sb.Append(p.Value.Length is > 0 and < 30 ? "\"" + p.Value.Replace("\"", "", StringComparison.Ordinal) + "\"" : "");
                    break;
                case "fill-character" when p.Value.Length > 0:
                    sb.Append('*').Append(p.Value[0]);
                    break;
                case "number":
                    if (Of("decimal-places") is null && Of("min-decimal-places") is null && Of("grouping") != "true" && Many("min-integer-digits", 1) <= 1 && Of("display-factor") is null && !p.HasElements)
                    {
                        sb.Append("General");
                        break;
                    }
                    Digits(sb, p);
                    break;
                case "scientific-number":
                    Digits(sb, p);
                    sb.Append("E+").Append('0', Math.Max(1, Many("min-exponent-digits", 2)));
                    break;
                case "fraction":
                    sb.Append(Of("min-integer-digits") is null ? "" : Many("min-integer-digits", 0) > 0 ? "0 " : "# ").Append('?', Math.Max(1, Many("min-numerator-digits", 1))).Append('/');
                    if (Foreign.Whole(Of("denominator-value")) is > 0 and var fixedOne)
                    {
                        sb.Append(fixedOne);
                    }
                    else
                    {
                        sb.Append('?', Math.Max(1, Many("min-denominator-digits", 1)));
                    }
                    break;
                case "boolean":
                    sb.Append("General");
                    break;
                case "day":
                    sb.Append(isFull ? "dd" : "d");
                    break;
                case "month":
                    sb.Append(Of("textual") == "true" ? isFull ? "mmmm" : "mmm" : isFull ? "mm" : "m");
                    break;
                case "year":
                    sb.Append(isFull ? "yyyy" : "yy");
                    break;
                case "day-of-week":
                    sb.Append(isFull ? "dddd" : "ddd");
                    break;
                case "hours":
                    sb.Append(isLong ? isFull ? "[hh]" : "[h]" : isFull ? "hh" : "h");
                    isLong = false;
                    break;
                case "minutes":
                    sb.Append(isLong ? isFull ? "[mm]" : "[m]" : isFull ? "mm" : "m");
                    isLong = false;
                    break;
                case "seconds":
                    sb.Append(isLong ? isFull ? "[ss]" : "[s]" : isFull ? "ss" : "s");
                    isLong = false;
                    if (Many("decimal-places", 0) is > 0 and var parts)
                    {
                        sb.Append('.').Append('0', Math.Min(parts, 3));
                    }
                    break;
                case "am-pm":
                    sb.Append("AM/PM");
                    break;
            }
        }
        return sb.ToString();
    }

    private static void Digits(StringBuilder sb, XElement p)
    {
        int Many(string name, int usual) => Math.Clamp(Foreign.Whole(Odf.Get(p, Odf.Numbers + name)) ?? usual, 0, 30);
        var (whole, decimals) = (Many("min-integer-digits", 0), Many("decimal-places", 0));
        var least = Math.Min(decimals, Odf.Get(p, Odf.Numbers + "min-decimal-places") is null && Odf.Get(p, Odf.Lo + "min-decimal-places") is null ? Odf.Get(p, Odf.Numbers + "decimal-replacement") is null ? decimals : 0
            : Many("min-decimal-places", Math.Clamp(Foreign.Whole(Odf.Get(p, Odf.Lo + "min-decimal-places")) ?? 0, 0, 30)));
        var isGrouped = Odf.Get(p, Odf.Numbers + "grouping") == "true";
        var digits = new StringBuilder(new string('0', whole).PadLeft(Math.Max(1, isGrouped ? Math.Max(4, whole) : whole), '#'));
        // Signs that stand between the digits, counted from the right; one behind all of them comes at the end.
        var behind = "";
        foreach (var t in p.Elements(Odf.Numbers + "embedded-text").Take(20).OrderBy(t => Foreign.Whole(Odf.Get(t, Odf.Numbers + "position")) ?? 0))
        {
            var at = Foreign.Whole(Odf.Get(t, Odf.Numbers + "position")) ?? 0;
            if (at <= 0 || isGrouped)
            {
                behind += at <= 0 ? t.Value : "";
                continue;
            }
            var quoted = new StringBuilder();
            Literal(quoted, t.Value, false, false);
            digits.Insert(Math.Max(0, digits.Length - at), quoted);
        }
        if (isGrouped)
        {
            for (var at = digits.Length - 3; at > 0; at -= 3)
            {
                digits.Insert(at, ',');
            }
        }
        sb.Append(digits);
        if (decimals > 0)
        {
            sb.Append('.').Append('0', least).Append('#', decimals - least);
        }
        // Shown in thousands, millions…
        for (var factor = Foreign.Real(Odf.Get(p, Odf.Numbers + "display-factor")) ?? 1; factor >= 1000 && factor < 1e13; factor /= 1000)
        {
            sb.Append(',');
        }
        Literal(sb, behind, false, false);
    }

    /// <summary>A text as it stands in a code: signs that mean nothing there as they are, everything else marked.</summary>
    private static void Literal(StringBuilder sb, string text, bool isPercent, bool isDate)
    {
        if (text.Length > 100)
        {
            text = text[..100];
        }
        var run = new StringBuilder();
        void Flush()
        {
            if (run.Length == 1)
            {
                sb.Append('\\').Append(run);
            }
            else if (run.Length > 0)
            {
                sb.Append('"').Append(run).Append('"');
            }
            run.Clear();
        }
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (char.IsLetterOrDigit(c) || c == ' ' && run.Length > 0 && i + 1 < text.Length && char.IsLetterOrDigit(text[i + 1]))
            {
                run.Append(c);
                continue;
            }
            Flush();
            if (c >= ' ')
            {
                // A few signs mean themselves; every other one is marked, the way Excel does it.
                sb.Append(c == '%' && isPercent || c is '-' or '(' or ')' || c == '+' && !isDate || c is ':' or '/' && isDate ? "" : "\\").Append(c);
            }
        }
        Flush();
    }
}
