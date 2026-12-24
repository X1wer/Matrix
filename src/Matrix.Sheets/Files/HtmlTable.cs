// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Files;

/// <summary>A cell read from a page: its text and the little of its look that is taken over.</summary>
public sealed record HtmlCell(int Row, int Col, string Text)
{
    public int Rows { get; init; } = 1;

    public int Cols { get; init; } = 1;

    /// <summary>The exact number behind the text; spreadsheets add it.</summary>
    public double? Number { get; init; }

    public StyleChange Style { get; init; } = new();
}

/// <summary>
/// The tables of a page from the clipboard. A page from anywhere is only read: nothing in it is run, fetched or opened,
/// its links and pictures are left out, and all that comes of it is text with simple formats.
/// </summary>
public sealed class HtmlTable
{
    private const int MaxLength = 64 << 20;
    private const int MaxCells = 3_000_000;

    private static readonly HashSet<string> Void = ["area", "base", "br", "col", "embed", "hr", "img", "input", "link", "meta", "param", "source", "track", "wbr"];
    private static readonly HashSet<string> Skipped = ["script", "noscript", "title", "template", "svg", "math", "textarea", "select", "object", "iframe", "audio", "video", "canvas", "xml"];
    private static readonly HashSet<string> Blocks = ["p", "div", "li", "ul", "ol", "h1", "h2", "h3", "h4", "h5", "h6", "blockquote", "pre", "section", "article", "header", "footer", "dt", "dd", "figure", "caption", "address", "hr"];

    private readonly List<HtmlCell> _cells = [];

    private HtmlTable()
    {
    }

    public IReadOnlyList<HtmlCell> Cells => _cells;

    public int Rows { get; private set; }

    public int Cols { get; private set; }

    /// <summary>What an element gives to the text in it.</summary>
    private sealed record Look
    {
        public bool Bold { get; init; }

        public bool Italic { get; init; }

        public bool Underline { get; init; }

        public bool Strike { get; init; }

        public int? Color { get; init; }

        public int? Fill { get; init; }

        public double? Size { get; init; }

        public string? Font { get; init; }

        public HAlign? Align { get; init; }

        public VAlign? VAlign { get; init; }

        public string? Format { get; init; }

        public bool Keep { get; init; }

        public bool Hidden { get; init; }

        public Edge? Left { get; init; }

        public Edge? Right { get; init; }

        public Edge? Top { get; init; }

        public Edge? Bottom { get; init; }
    }

    private sealed record Open(string Name, Look Look);

    private sealed class Building(int row, int col, Look look)
    {
        public int Row => row;

        public int Col => col;

        public Look Look => look;

        public StringBuilder Text { get; } = new();

        public bool Break { get; set; }

        public bool Space { get; set; }

        /// <summary>The look all of its letters have in common.</summary>
        public Look? Common { get; set; }

        public int Rows { get; init; } = 1;

        public int Cols { get; init; } = 1;

        public double? Number { get; init; }
    }

    /// <summary>The tables of a page with the texts between them; null when it has no table.</summary>
    public static HtmlTable? Read(string html)
    {
        if (html.Length > MaxLength || !html.Contains("<table", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        var result = new HtmlTable();
        result.Parse(html);
        return result._cells.Count > 0 && result.Rows > 0 ? result : null;
    }

    // ---- The page ----

    private readonly Dictionary<string, string> _classes = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Open> _open = [new Open("", new Look())];
    private readonly Dictionary<int, int> _taken = [];
    private Building? _cell;
    private bool _office;
    private int _tables;
    private int _row = -1;
    private int _col;
    private long _covered;

    private Look Now => _open[^1].Look;

    private void Parse(string html)
    {
        // Only a spreadsheet's or Word's own fonts and sizes are worth taking; those of a web page belong to its design.
        _office = html.Contains("schemas-microsoft-com:office", StringComparison.OrdinalIgnoreCase);
        var i = 0;
        while (i < html.Length)
        {
            var next = html.IndexOf('<', i);
            if (next < 0)
            {
                Text(html[i..]);
                break;
            }
            if (next > i)
            {
                Text(html[i..next]);
            }
            if (string.CompareOrdinal(html, next, "<!--", 0, 4) == 0)
            {
                var close = html.IndexOf("-->", next + 4, StringComparison.Ordinal);
                i = close < 0 ? html.Length : close + 3;
                continue;
            }
            if (next + 1 < html.Length && html[next + 1] is '!' or '?')
            {
                var close = html.IndexOf('>', next);
                i = close < 0 ? html.Length : close + 1;
                continue;
            }
            var closing = next + 1 < html.Length && html[next + 1] == '/';
            var p = next + (closing ? 2 : 1);
            if (p >= html.Length || !char.IsAsciiLetter(html[p]))
            {
                Text("<");
                i = next + 1;
                continue;
            }
            var from = p;
            while (p < html.Length && (char.IsAsciiLetterOrDigit(html[p]) || html[p] is ':' or '-'))
            {
                p++;
            }
            var name = html[from..p].ToLowerInvariant();
            var attributes = ReadAttributes(html, ref p);
            i = p;
            if (closing)
            {
                Close(name);
                continue;
            }
            if (name == "style" || Skipped.Contains(name))
            {
                var end = html.IndexOf("</" + name, i, StringComparison.OrdinalIgnoreCase);
                if (end < 0)
                {
                    break;
                }
                if (name == "style")
                {
                    ReadRules(html[i..end]);
                }
                var close = html.IndexOf('>', end);
                i = close < 0 ? html.Length : close + 1;
                continue;
            }
            Start(name, attributes);
        }
        EndCell();
    }

    private static Dictionary<string, string> ReadAttributes(string html, ref int p)
    {
        var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        while (p < html.Length)
        {
            while (p < html.Length && (char.IsWhiteSpace(html[p]) || html[p] == '/'))
            {
                p++;
            }
            if (p >= html.Length)
            {
                break;
            }
            if (html[p] == '>')
            {
                p++;
                break;
            }
            var from = p;
            while (p < html.Length && !char.IsWhiteSpace(html[p]) && html[p] is not ('=' or '>' or '/'))
            {
                p++;
            }
            if (p == from)
            {
                p++;
                continue;
            }
            var name = html[from..p];
            while (p < html.Length && char.IsWhiteSpace(html[p]))
            {
                p++;
            }
            var value = "";
            if (p < html.Length && html[p] == '=')
            {
                p++;
                while (p < html.Length && char.IsWhiteSpace(html[p]))
                {
                    p++;
                }
                if (p < html.Length && html[p] is '"' or '\'')
                {
                    var end = html.IndexOf(html[p], p + 1);
                    end = end < 0 ? html.Length : end;
                    value = html[(p + 1)..end];
                    p = Math.Min(html.Length, end + 1);
                }
                else
                {
                    from = p;
                    while (p < html.Length && !char.IsWhiteSpace(html[p]) && html[p] != '>')
                    {
                        p++;
                    }
                    value = html[from..p];
                }
            }
            found.TryAdd(name, WebUtility.HtmlDecode(value));
        }
        return found;
    }

    /// <summary>Formats by class or element, the way spreadsheets write them at the beginning of the page. Anything more elaborate is passed over.</summary>
    private void ReadRules(string css)
    {
        css = css.Replace("<!--", " ").Replace("-->", " ");
        var plain = new StringBuilder();
        for (var i = 0; i < css.Length;)
        {
            var comment = css.IndexOf("/*", i, StringComparison.Ordinal);
            plain.Append(css, i, (comment < 0 ? css.Length : comment) - i);
            i = comment < 0 || css.IndexOf("*/", comment + 2, StringComparison.Ordinal) is not (>= 0 and var end) ? css.Length : end + 2;
        }
        css = plain.ToString();
        // Each name keeps a copy of what is said of it: a page of a few megabytes must not become gigabytes.
        var room = 8_000_000;
        foreach (var rule in css.Split('}').Take(20_000))
        {
            var brace = rule.IndexOf('{');
            if (brace < 0)
            {
                continue;
            }
            foreach (var selector in rule[..brace].Split(',').Select(s => s.Trim()))
            {
                if (selector.Length is > 0 and < 100 && room > 0 && _classes.GetValueOrDefault(selector, "").Length + rule.Length < 4000 && selector.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-'))
                {
                    var all = _classes.GetValueOrDefault(selector, "") + ";" + rule[(brace + 1)..];
                    _classes[selector] = all;
                    room -= all.Length;
                }
            }
        }
    }

    private void Start(string name, Dictionary<string, string> attributes)
    {
        if (name == "table")
        {
            _tables++;
            if (_tables == 1)
            {
                EndCell();
                _taken.Clear();
            }
        }
        var look = Describe(name, attributes);
        if (name == "br")
        {
            Line(true);
            return;
        }
        if (_tables == 1 && name is "tr" or "td" or "th")
        {
            // Ends that may be left out in HTML.
            EndCell();
            CloseTo(name == "tr" ? ["tr", "td", "th"] : ["td", "th"], "table");
            look = Describe(name, attributes);
            if (name == "tr")
            {
                if (!look.Hidden)
                {
                    NextRow();
                }
            }
            else if (!look.Hidden)
            {
                StartCell(look, attributes);
            }
        }
        else if (_tables > 1 && name is "td" or "th" && _cell is not null)
        {
            _cell.Space = true;
        }
        else if (Blocks.Contains(name) || name is "tr" or "table")
        {
            Line(false);
        }
        if (!Void.Contains(name) && _open.Count < 2000)
        {
            _open.Add(new Open(name, look));
        }
    }

    private void Close(string name)
    {
        if (Void.Contains(name))
        {
            return;
        }
        if (_tables == 1 && name is "td" or "th" or "tr" or "table" or "tbody" or "thead" or "tfoot")
        {
            EndCell();
        }
        else if (Blocks.Contains(name) || name is "tr" or "table")
        {
            Line(false);
        }
        CloseTo([name], name == "table" ? null : "table");
        if (name == "table" && _tables > 0 && --_tables == 0)
        {
            _row = Rows - 1;
        }
    }

    /// <summary>Closes the last of the named elements that is open, and everything in it; not beyond <paramref name="border"/>.</summary>
    private void CloseTo(string[] names, string? border)
    {
        for (var i = _open.Count - 1; i > 0; i--)
        {
            if (names.Contains(_open[i].Name))
            {
                // For a new row the row itself is closed, too, and not only the cell in it.
                while (i > 1 && names.Contains(_open[i - 1].Name))
                {
                    i--;
                }
                _open.RemoveRange(i, _open.Count - i);
                if (names.Length > 1)
                {
                    CloseTo(names, border);
                }
                return;
            }
            if (_open[i].Name == border)
            {
                return;
            }
        }
    }

    // ---- Cells ----

    private void NextRow()
    {
        _row++;
        _col = 0;
        foreach (var col in _taken.Keys.ToList())
        {
            if (--_taken[col] <= 0)
            {
                _taken.Remove(col);
            }
        }
        if (_taken.Count > 0)
        {
            // A row without cells of its own still counts when others reach into it.
            Rows = Math.Max(Rows, _row + 1);
        }
    }

    private void StartCell(Look look, Dictionary<string, string> attributes)
    {
        if (_row < 0)
        {
            NextRow();
        }
        while (_taken.ContainsKey(_col))
        {
            _col++;
        }
        int Span(string name) => int.TryParse(attributes.GetValueOrDefault(name), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? Math.Clamp(n, 1, 1000) : 1;
        int rows = Span("rowspan"), cols = Span("colspan");
        _covered += (long)rows * cols;
        if (_covered > MaxCells)
        {
            throw new EditRefusedException("refused.tooMany");
        }
        _cell = new Building(_row, _col, look)
        {
            Rows = rows, Cols = cols,
            Number = double.TryParse(attributes.GetValueOrDefault("x:num"), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number) ? number : null,
        };
        for (var c = _col; c < _col + cols; c++)
        {
            if (rows > 1)
            {
                _taken[c] = rows;
            }
        }
        _col += cols;
    }

    private void EndCell()
    {
        if (_cell is not { } cell)
        {
            return;
        }
        _cell = null;
        var text = cell.Text.ToString().Trim(' ', '\n');
        if (text.Length > 32_767)
        {
            text = text[..32_767];
        }
        _cells.Add(new HtmlCell(cell.Row, cell.Col, text) { Rows = cell.Rows, Cols = cell.Cols, Number = cell.Number, Style = StyleOf(cell, text) });
        Rows = Math.Max(Rows, cell.Row + 1);
        Cols = Math.Max(Cols, cell.Col + cell.Cols);
    }

    private StyleChange StyleOf(Building cell, string text)
    {
        var (own, letters) = (cell.Look, cell.Common ?? cell.Look);
        // Letters that are nearly black and a ground that is nearly white are only the plain look of the page.
        static bool Plain(int color, bool dark) => new Rgb(color) is var c && Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B)) < 16 && (dark ? c.R < 72 : c.R > 246);
        var fill = own.Fill is { } f && !Plain(f, false) ? f : (int?)null;
        var color = letters.Color is { } l && !(Plain(l, true) && (fill is not { } on || Rgb.Contrast(new Rgb(l), new Rgb(on)) > 4.5)) ? l : (int?)null;
        if (fill is null && color is { } c && Rgb.Contrast(new Rgb(c), Rgb.White) < 1.6)
        {
            // White letters on a dark page would be invisible here.
            color = null;
        }
        return new StyleChange
        {
            Bold = letters.Bold ? true : null, Italic = letters.Italic ? true : null, Underline = letters.Underline ? Underline.Single : null, Strike = letters.Strike ? true : null,
            Color = color, Fill = fill, FontSize = _office ? letters.Size : null, FontName = _office ? letters.Font : null, Format = own.Format,
            HAlign = own.Align ?? (letters.Align is HAlign.Center or HAlign.Right ? letters.Align : null), VAlign = own.VAlign, Wrap = text.Contains('\n') ? true : null,
            Left = own.Left, Right = own.Right, Top = own.Top, Bottom = own.Bottom,
        };
    }

    private void Line(bool always)
    {
        if (_tables == 0)
        {
            // Beside the tables every line is a row.
            EndCell();
            return;
        }
        if (_cell is not { } cell)
        {
            return;
        }
        cell.Space = false;
        if (always)
        {
            cell.Text.Append('\n');
            cell.Break = false;
        }
        else
        {
            cell.Break = true;
        }
    }

    private void Text(string raw)
    {
        if (Now.Hidden)
        {
            return;
        }
        // The hard spaces of pages are there for the layout only.
        var text = WebUtility.HtmlDecode(raw).Replace((char)160, ' ').Replace('\0', ' ').Replace("\r", "");
        if (_cell is null)
        {
            if (_tables > 0 || string.IsNullOrWhiteSpace(text))
            {
                return;
            }
            // Text beside the tables gets a row of its own.
            _row = Rows;
            _cell = new Building(_row, 0, Now with { Fill = null });
        }
        var cell = _cell;
        if (Now.Keep)
        {
            Before(cell);
            cell.Text.Append(text);
            Common(cell, text);
            return;
        }
        foreach (var part in Regex.Matches(text, @"\s+|\S+").Select(m => m.Value))
        {
            if (char.IsWhiteSpace(part[0]))
            {
                cell.Space = true;
                continue;
            }
            Before(cell);
            cell.Text.Append(part);
            Common(cell, part);
        }
    }

    private static void Before(Building cell)
    {
        if (cell.Break && cell.Text.Length > 0 && cell.Text[^1] != '\n')
        {
            cell.Text.Append('\n');
        }
        else if (cell.Space && cell.Text.Length > 0 && cell.Text[^1] is not ('\n' or ' '))
        {
            cell.Text.Append(' ');
        }
        (cell.Break, cell.Space) = (false, false);
    }

    private void Common(Building cell, string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }
        var now = Now;
        cell.Common = cell.Common is not { } c ? now : c with
        {
            Bold = c.Bold && now.Bold, Italic = c.Italic && now.Italic, Underline = c.Underline && now.Underline, Strike = c.Strike && now.Strike, Color = c.Color == now.Color ? c.Color : null,
            Size = c.Size == now.Size ? c.Size : cell.Look.Size, Font = c.Font == now.Font ? c.Font : cell.Look.Font, Align = c.Align == now.Align ? c.Align : null,
        };
    }

    // ---- Looks ----

    private Look Describe(string name, Dictionary<string, string> attributes)
    {
        // What stands around the tables decides nothing: a page may be white on black.
        var look = _tables == 1 && name == "table" ? new Look { Hidden = Now.Hidden } : Now;
        // Lines, the ground and the format belong to a cell; the ground of a row shows through its cells.
        look = look with { Left = null, Right = null, Top = null, Bottom = null, Format = null };
        look = name switch
        {
            "b" or "strong" or "h1" or "h2" or "h3" or "h4" => look with { Bold = true },
            "th" => look with { Bold = true, Align = HAlign.Center },
            "i" or "em" or "cite" => look with { Italic = true },
            "u" or "ins" => look with { Underline = true },
            "s" or "strike" or "del" => look with { Strike = true },
            "pre" => look with { Keep = true },
            _ => look,
        };
        if (name == "font")
        {
            look = look with { Color = attributes.TryGetValue("color", out var color) ? Color(color) ?? look.Color : look.Color, Font = attributes.GetValueOrDefault("face")?.Split(',')[0].Trim() is { Length: > 0 and < 40 } face ? face : look.Font };
        }
        if (attributes.TryGetValue("bgcolor", out var ground))
        {
            look = look with { Fill = Color(ground) ?? look.Fill };
        }
        if (attributes.TryGetValue("align", out var align))
        {
            look = look with { Align = Align(align) ?? look.Align };
        }
        if (attributes.TryGetValue("valign", out var valign))
        {
            look = look with { VAlign = Vertical(valign) ?? look.VAlign };
        }
        if (_classes.Count > 0)
        {
            look = Declared(look, _classes.GetValueOrDefault(name));
            foreach (var c in attributes.GetValueOrDefault("class")?.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(20) ?? [])
            {
                look = Declared(Declared(look, _classes.GetValueOrDefault("." + c)), _classes.GetValueOrDefault(name + "." + c));
            }
        }
        look = Declared(look, attributes.GetValueOrDefault("style"));
        return attributes.ContainsKey("hidden") ? look with { Hidden = true } : look;
    }

    private static Look Declared(Look look, string? css)
    {
        if (css is null)
        {
            return look;
        }
        foreach (var (name, value) in Declarations(css))
        {
            var v = value.ToLowerInvariant();
            look = name switch
            {
                "font-weight" => look with { Bold = v is "bold" or "bolder" || int.TryParse(v, out var weight) && weight >= 600 },
                "font-style" => look with { Italic = v is "italic" or "oblique" },
                "text-decoration" or "text-decoration-line" => v.Contains("none") ? look with { Underline = false, Strike = false } : look with { Underline = look.Underline || v.Contains("underline"), Strike = look.Strike || v.Contains("line-through") },
                "color" => look with { Color = Color(v) ?? (v is "windowtext" or "inherit" or "initial" ? look.Color : null) },
                "background-color" or "background" => look with { Fill = Color(v.Split(' ')[0].StartsWith("rgb") ? v[..(v.IndexOf(')') + 1)] : v.Split(' ')[0]) ?? (v.StartsWith("transparent") || v.StartsWith("none") ? null : look.Fill) },
                "text-align" => look with { Align = Align(v) ?? (v is "general" or "start" ? null : look.Align) },
                "vertical-align" => look with { VAlign = Vertical(v) ?? look.VAlign },
                "font-size" => look with { Size = Points(v) ?? look.Size },
                "font-family" => look with { Font = value.Split(',')[0].Trim(' ', '"', '\'') is { Length: > 0 and < 40 } font ? font : look.Font },
                "white-space" => look with { Keep = v.StartsWith("pre") && v != "pre-line" },
                "display" => look with { Hidden = look.Hidden || v == "none" },
                "mso-number-format" => look with { Format = Format(value) },
                "border" => Line(v) is var all ? look with { Left = all, Right = all, Top = all, Bottom = all } : look,
                "border-left" => look with { Left = Line(v) },
                "border-right" => look with { Right = Line(v) },
                "border-top" => look with { Top = Line(v) },
                "border-bottom" => look with { Bottom = Line(v) },
                _ => look,
            };
        }
        return look;
    }

    private static IEnumerable<(string Name, string Value)> Declarations(string css)
    {
        // A semicolon in quotes belongs to the value (number formats have them).
        var start = 0;
        var quote = '\0';
        for (var i = 0; i <= css.Length; i++)
        {
            if (i < css.Length && quote != '\0')
            {
                quote = css[i] == quote && css[i - 1] != '\\' ? '\0' : quote;
                continue;
            }
            if (i < css.Length && css[i] is '"' or '\'')
            {
                quote = css[i];
                continue;
            }
            if (i == css.Length || css[i] == ';')
            {
                var one = css[start..i];
                start = i + 1;
                if (one.IndexOf(':') is > 0 and var colon)
                {
                    yield return (one[..colon].Trim().ToLowerInvariant(), one[(colon + 1)..].Replace("!important", "").Trim());
                }
            }
        }
    }

    private static HAlign? Align(string v) => v.Trim().ToLowerInvariant() switch { "left" => HAlign.Left, "right" or "end" => HAlign.Right, "center" or "middle" => HAlign.Center, "justify" => HAlign.Left, _ => null };

    private static VAlign? Vertical(string v) => v.Trim().ToLowerInvariant() switch { "top" => VAlign.Top, "middle" or "center" => VAlign.Center, "bottom" => VAlign.Bottom, _ => null };

    private static double? Points(string v)
    {
        var m = Regex.Match(v, @"^([\d.]{1,8})\s*(pt|px)$");
        return m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && (m.Groups[2].Value == "px" ? n * 0.75 : n) is >= 4 and <= 100 and var size ? Math.Round(size * 2) / 2 : null;
    }

    private static Edge? Line(string v)
    {
        var words = v.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0 || words.Contains("none") || words.Contains("hidden") || words[0] is "0" or "0px" or "0pt")
        {
            return null;
        }
        var width = words.Select(w => w == "thin" ? 0.5 : w == "medium" ? 1.5 : w == "thick" ? 2.5 : Regex.Match(w, @"^([\d.]{1,6})(pt|px)$") is { Success: true } m && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? m.Groups[2].Value == "px" ? n * 0.75 : n : -1).FirstOrDefault(w => w >= 0, 1);
        var style = words.Contains("double") ? LineStyle.Double : words.Contains("dashed") ? LineStyle.Dashed : words.Contains("dotted") ? LineStyle.Dotted : words.Contains("hairline") ? LineStyle.Hair : !words.Contains("solid") ? LineStyle.None : width < 0.8 ? LineStyle.Thin : width < 1.9 ? LineStyle.Medium : LineStyle.Thick;
        var color = Color(v[(v.LastIndexOf("rgb", StringComparison.Ordinal) is >= 0 and var i ? i : v.LastIndexOf(' ') + 1)..]);
        return style == LineStyle.None ? null : new Edge(style, color is { } c and not 0 ? new Rgb(c) : null);
    }

    private static string? Format(string value)
    {
        value = value.Trim();
        if (value.Length > 1 && value[0] is '"' or '\'' && value[^1] == value[0])
        {
            value = value[1..^1];
        }
        // "\0022" is a quotation mark; every other character may have a backslash in front of it.
        value = Regex.Replace(value, @"\\([0-9A-Fa-f]{4})|\\(.)", m => m.Groups[1].Success ? ((char)Convert.ToInt32(m.Groups[1].Value, 16)).ToString() : m.Groups[2].Value);
        return value.ToLowerInvariant() switch
        {
            "general" or "" => null,
            "fixed" => "0.00",
            "standard" => "#,##0.00",
            "percent" => "0.00%",
            "scientific" => "0.00E+00",
            "short date" => "mm-dd-yy",
            "medium date" => "d-mmm-yy",
            "short time" => "h:mm",
            "long time" => "h:mm:ss",
            _ => NumberFormat.IsWellFormed(value) ? value : null,
        };
    }

    private static readonly Dictionary<string, int> Names = new()
    {
        ["black"] = 0, ["white"] = 0xFFFFFF, ["red"] = 0xFF0000, ["green"] = 0x008000, ["blue"] = 0x0000FF, ["yellow"] = 0xFFFF00, ["orange"] = 0xFFA500, ["gray"] = 0x808080, ["grey"] = 0x808080, ["silver"] = 0xC0C0C0,
        ["maroon"] = 0x800000, ["purple"] = 0x800080, ["fuchsia"] = 0xFF00FF, ["magenta"] = 0xFF00FF, ["lime"] = 0x00FF00, ["olive"] = 0x808000, ["navy"] = 0x000080, ["teal"] = 0x008080, ["aqua"] = 0x00FFFF, ["cyan"] = 0x00FFFF,
        ["pink"] = 0xFFC0CB, ["brown"] = 0xA52A2A, ["gold"] = 0xFFD700, ["lightgray"] = 0xD3D3D3, ["lightgrey"] = 0xD3D3D3, ["darkgray"] = 0xA9A9A9, ["darkred"] = 0x8B0000, ["darkgreen"] = 0x006400, ["darkblue"] = 0x00008B, ["lightblue"] = 0xADD8E6, ["lightgreen"] = 0x90EE90, ["lightyellow"] = 0xFFFFE0,
    };

    private static int? Color(string? v)
    {
        v = v?.Trim().ToLowerInvariant() ?? "";
        if (Names.TryGetValue(v, out var named))
        {
            return named;
        }
        if (v.StartsWith('#') && v.Length is 4 or 7 && int.TryParse(v.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var hex))
        {
            return v.Length == 7 ? hex : ((hex >> 8) & 15) * 0x110000 + ((hex >> 4) & 15) * 0x1100 + (hex & 15) * 0x11;
        }
        var m = Regex.Match(v, @"^rgba?\(\s*(\d{1,3})\s*[, ]\s*(\d{1,3})\s*[, ]\s*(\d{1,3})\s*(?:[,/]\s*([\d.]+)\s*)?\)");
        if (!m.Success || m.Groups[4].Success && double.TryParse(m.Groups[4].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var alpha) && alpha < 0.5)
        {
            return null;
        }
        int Part(int i) => Math.Min(255, int.Parse(m.Groups[i].Value, CultureInfo.InvariantCulture));
        return Part(1) << 16 | Part(2) << 8 | Part(3);
    }

    // ---- Writing ----

    /// <summary>Goes on the "html" element, so that spreadsheets take the exact numbers.</summary>
    public const string Namespaces = "xmlns:o=\"urn:schemas-microsoft-com:office:office\" xmlns:x=\"urn:schemas-microsoft-com:office:excel\"";

    /// <summary>Cells as a table with their formats, for other programs. Null when there are too many for that.</summary>
    /// <param name="sheet">The sheet.</param>
    /// <param name="area">The cells.</param>
    /// <param name="shown">What a cell shows.</param>
    public static string? Write(Sheet sheet, Area area, Func<int, int, string> shown)
    {
        if (area.Count > 200_000)
        {
            return null;
        }
        var plain = sheet.Book.Styles[0];
        var all = sheet.IsAllFiltered(area);
        bool IsLeftOut(int row) => !all && sheet.Cells.Props(row).Hidden && sheet.IsFilteredRow(row);
        var sb = new StringBuilder("<table style=\"border-collapse:collapse;").Append(Font(plain.FontName, plain.FontSize)).Append("\">");
        for (var r = area.Row1; r <= area.Row2; r++)
        {
            if (IsLeftOut(r))
            {
                continue;
            }
            sb.Append("<tr>");
            for (var c = area.Col1; c <= area.Col2; c++)
            {
                var merge = sheet.MergeAt(r, c)?.Intersect(area);
                if (merge is { } m && (m.Row1 != r || m.Col1 != c))
                {
                    continue;
                }
                var look = sheet.LookAt(r, c);
                var value = sheet.ValueAt(r, c);
                sb.Append("<td");
                if (merge is { } whole)
                {
                    var rows = Enumerable.Range(whole.Row1, whole.Rows).Count(x => !IsLeftOut(x));
                    sb.Append(rows > 1 ? $" rowspan=\"{rows}\"" : "").Append(whole.Cols > 1 ? $" colspan=\"{whole.Cols}\"" : "");
                }
                if (value.IsNumber)
                {
                    sb.Append(" x:num=\"").Append(value.Number.ToString("R", CultureInfo.InvariantCulture)).Append('"');
                }
                var style = Css(look, plain, value);
                if (style.Length > 0)
                {
                    sb.Append(" style=\"").Append(WebUtility.HtmlEncode(style)).Append('"');
                }
                sb.Append('>').Append(Regex.Replace(WebUtility.HtmlEncode(shown(r, c)), "^ | $|(?<= ) ", "&nbsp;").Replace("\n", "<br>")).Append("</td>");
            }
            sb.Append("</tr>");
        }
        return sb.Append("</table>").ToString();
    }

    private static string Font(string name, double size) => $"font-family:'{name.Replace("'", "")}';font-size:{size.ToString(CultureInfo.InvariantCulture)}pt";

    private static string Css(CellStyle s, CellStyle plain, CellValue value)
    {
        var css = new List<string>();
        if (s.FontName != plain.FontName || !s.FontSize.Equals(plain.FontSize))
        {
            css.Add(Font(s.FontName, s.FontSize));
        }
        void If(bool when, string what)
        {
            if (when)
            {
                css.Add(what);
            }
        }
        If(s.Bold, "font-weight:bold");
        If(s.Italic, "font-style:italic");
        If(s.Underline != Underline.None || s.Strike, "text-decoration:" + (s.Underline != Underline.None ? "underline" : "") + (s.Strike ? " line-through" : ""));
        If(s.Color is not null, "color:#" + s.Color?.Hex);
        If(s.Fill is not null, "background-color:#" + s.Fill?.Hex);
        var align = s.HAlign switch { HAlign.Left => "left", HAlign.Center or HAlign.CenterAcross => "center", HAlign.Right => "right", HAlign.General when value.IsNumber => "right", HAlign.General when value.Kind is ValueKind.Bool or ValueKind.Error => "center", _ => null };
        If(align is not null, "text-align:" + align);
        If(s.VAlign != VAlign.Bottom, "vertical-align:" + (s.VAlign == VAlign.Top ? "top" : "middle"));
        If(!s.Wrap, "white-space:nowrap");
        If(s.Format != "General", "mso-number-format:\"" + Regex.Replace(s.Format, @"[^A-Za-z0-9 ]", m => m.Value == "\"" ? "\\0022" : "\\" + m.Value) + "\"");
        foreach (var (side, edge) in new[] { ("left", s.Left), ("right", s.Right), ("top", s.Top), ("bottom", s.Bottom) })
        {
            If(edge.Visible, $"border-{side}:" + edge.Style switch
            {
                LineStyle.Double => "2.25pt double", LineStyle.Thick => "2pt solid", LineStyle.Medium => "1pt solid", LineStyle.Hair => "0.5pt dotted", LineStyle.Dotted => "0.5pt dotted",
                LineStyle.Thin => "0.5pt solid", LineStyle.MediumDashed or LineStyle.MediumDashDot or LineStyle.MediumDashDotDot => "1pt dashed", _ => "0.5pt dashed",
            } + " #" + (edge.Color?.Hex ?? "000000"));
        }
        return string.Join(';', css);
    }
}
