// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Matrix.Common.Editing;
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

    /// <summary>The page says that it is a text, whatever it looks like.</summary>
    public bool IsText { get; init; }

    public StyleChange Style { get; init; } = new();

    /// <summary>Tables that stand in the cell, each with the text in front of it; only until they have been laid out.</summary>
    internal IReadOnlyList<(string Before, HtmlTable Table)>? Inside { get; init; }
}

/// <summary>
/// The tables of a page, from the clipboard or from a file. A page from anywhere is only read: nothing in it is run, fetched or opened,
/// its links and pictures are left out, and all that comes of it is text with simple formats.
/// </summary>
public sealed class HtmlTable
{
    private const int MaxLength = 64 << 20;
    private const int MaxCells = 3_000_000;

    private static readonly HashSet<string> Void = ["area", "base", "br", "col", "embed", "hr", "img", "input", "link", "meta", "param", "source", "track", "wbr"];
    private static readonly HashSet<string> Skipped = ["script", "noscript", "title", "template", "svg", "math", "textarea", "select", "object", "iframe", "audio", "video", "canvas", "xml"];
    private static readonly HashSet<string> Blocks = ["p", "div", "li", "ul", "ol", "h1", "h2", "h3", "h4", "h5", "h6", "blockquote", "pre", "section", "article", "header", "footer", "dt", "dd", "figure", "caption", "address", "hr"];

    private List<HtmlCell> _cells = [];

    private HtmlTable()
    {
    }

    public IReadOnlyList<HtmlCell> Cells => _cells;

    public int Rows { get; private set; }

    public int Cols { get; private set; }

    /// <summary>Rows of a file the page does not show.</summary>
    public IReadOnlySet<int> HiddenRows => _hidden;

    /// <summary>What a spreadsheet says about its columns, in points of the screen; null for one that is as wide as usual.</summary>
    public IReadOnlyList<(int? Width, bool IsHidden)> Columns => _columns;

    /// <summary>How many cells of a file have a formula. They come as their results: a page may be from anyone.</summary>
    public int Formulas { get; private set; }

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

        public bool IsText { get; init; }

        public List<(string, HtmlTable)>? Inside { get; set; }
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

    /// <summary>
    /// The same for a page that is a file. Pages are often laid out with tables: those that stand in the cells of others are taken out
    /// of them here, and come one below the other. Rows that are not shown are taken along, hidden.
    /// </summary>
    /// <param name="html">The page.</param>
    /// <param name="css">Formats that stand in another part of the same file.</param>
    public static HtmlTable? ReadFile(string html, string css = "")
    {
        if (html.Length > MaxLength)
        {
            throw new Matrix.Common.Files.FileOpenException(Matrix.Common.Files.OpenProblem.TooLarge, "the page is too long");
        }
        if (!html.Contains("<table", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        var result = new HtmlTable { _isFile = true };
        try
        {
            result.ReadRules(css);
            result.Parse(html);
        }
        catch (EditRefusedException e)
        {
            throw new Matrix.Common.Files.FileOpenException(Matrix.Common.Files.OpenProblem.TooLarge, "too many cells", e);
        }
        // The word may stand in a script, or the tables be in frames: files of their own, which nobody goes to look for.
        return result._hasTable && result._cells.Exists(c => c.Text.Length > 0) && result.Rows > 0 ? result : null;
    }

    private bool _isFile;
    private bool _hasTable;

    /// <summary>The table has lines around its cells, in the old way (border="1").</summary>
    private bool _hasLines;
    private HashSet<int> _hidden = [];
    private List<(int? Width, bool IsHidden)> _columns = [];

    /// <summary>Where the reading stood when a table began in a file.</summary>
    private sealed record Outside(List<HtmlCell> Cells, int Rows, int Cols, HashSet<int> Hidden, List<(int?, bool)> Columns, Dictionary<int, int> Taken, Building? Cell, int Row, int Col, bool HasLines);

    private readonly Stack<Outside> _outside = [];

    /// <summary>A table within so many others is only text.</summary>
    private const int MostNested = 40;

    private void BeginTable()
    {
        _outside.Push(new Outside(_cells, Rows, Cols, _hidden, _columns, _taken, _cell, _row, _col, _hasLines));
        (_cells, Rows, Cols, _hidden, _columns, _taken, _cell, _row, _col, _hasLines) = ([], 0, 0, [], [], [], null, -1, 0, false);
    }

    private void EndTable()
    {
        EndCell();
        _hasTable |= _cells.Count > 0;
        // The last rows are often there only to keep the columns apart.
        var filled = _cells.Where(c => c.Text.Length > 0 || c.Inside is not null).Select(c => c.Row + c.Rows).DefaultIfEmpty(0).Max();
        var before = Rows;
        while (Rows > filled && _hidden.Remove(Rows - 1))
        {
            Rows--;
        }
        if (Rows < before)
        {
            _cells.RemoveAll(c => c.Row >= Rows);
        }
        var table = new HtmlTable { _cells = _cells, Rows = Rows, Cols = Cols, _hidden = _hidden, _columns = _columns };
        table.LayOut();
        var o = _outside.Pop();
        (_cells, Rows, Cols, _hidden, _columns, _taken, _cell, _row, _col, _hasLines) = (o.Cells, o.Rows, o.Cols, o.Hidden, o.Columns, o.Taken, o.Cell, o.Row, o.Col, o.HasLines);
        if (table.Rows == 0)
        {
            return;
        }
        if (_cell is not { } cell)
        {
            Append(table);
            _row = Rows - 1;
            return;
        }
        if (table.Rows > 1 && table.Cols > 1 && table._cells.Count(c => c.Text.Length > 0) > 2)
        {
            (cell.Inside ??= []).Add((cell.Text.ToString().Trim(' ', '\n'), table));
            cell.Text.Clear();
            (cell.Break, cell.Space) = (false, false);
            return;
        }
        // A small one only keeps a few words apart.
        var row = 0;
        foreach (var c in table._cells.Where(c => c.Text.Length > 0))
        {
            cell.Break |= c.Row != row || cell.Text.Length > 0 && c.Col == 0;
            cell.Space = true;
            row = c.Row;
            Before(cell);
            cell.Text.Append(c.Text);
        }
    }

    /// <summary>Puts a finished table below what is there.</summary>
    private void Append(HtmlTable table)
    {
        if (_cells.Count == 0 && _columns.Count == 0)
        {
            _columns = table._columns;
        }
        _cells.AddRange(table._cells.Select(c => c with { Row = c.Row + Rows }));
        _hidden.UnionWith(table._hidden.Select(r => r + Rows));
        Rows += table.Rows;
        Cols = Math.Max(Cols, table.Cols);
    }

    /// <summary>Takes tables out of the cells they stand in. A table that has some is only there for the layout: what is in its cells comes one below the other.</summary>
    private void LayOut()
    {
        if (!_cells.Exists(c => c.Inside is not null))
        {
            return;
        }
        var old = _cells;
        (_cells, Rows, Cols, _columns) = ([], 0, 0, []);
        void Line(HtmlCell c, string text, int col)
        {
            if (text.Length > 0)
            {
                _cells.Add(c with { Row = Rows, Col = col, Text = text, Rows = 1, Cols = 1, Inside = null });
                Cols = Math.Max(Cols, col + 1);
            }
        }
        foreach (var row in old.GroupBy(c => c.Row).OrderBy(g => g.Key))
        {
            if (!row.Any(c => c.Inside is not null))
            {
                foreach (var c in row)
                {
                    Line(c, c.Text, c.Col);
                }
                Rows++;
                continue;
            }
            foreach (var c in row)
            {
                foreach (var (before, table) in c.Inside ?? [])
                {
                    Line(c, before, 0);
                    Rows += before.Length > 0 ? 1 : 0;
                    Append(table);
                }
                Line(c, c.Text, 0);
                Rows += c.Text.Length > 0 ? 1 : 0;
            }
        }
        // Numbers of rows that belonged to the old order mean nothing any more.
        _columns = [];
    }

    // ---- The page ----

    private readonly Dictionary<string, string> _classes = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>What the rules of the page say of a tag with certain classes, read once: thousands of cells have the same ones.</summary>
    private readonly Dictionary<(string Tag, string Classes), List<(string Name, string Value)>> _ruled = [];

    /// <summary>Each name keeps a copy of what is said of it: a page of a few megabytes must not become gigabytes, however many blocks of rules it has.</summary>
    private int _room = 8_000_000;
    private readonly List<Open> _open = [new Open("", new Look())];
    private Dictionary<int, int> _taken = [];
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
            StopSign.Look();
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
        while (_outside.Count > 0)
        {
            EndTable();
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
        _ruled.Clear();
        foreach (var rule in css.Split('}').Take(20_000))
        {
            var brace = rule.IndexOf('{');
            if (brace < 0)
            {
                continue;
            }
            foreach (var selector in rule[..brace].Split(',').Select(s => s.Trim()))
            {
                if (selector.Length is > 0 and < 100 && _room > 0 && _classes.GetValueOrDefault(selector, "").Length + rule.Length < 4000 && selector.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-'))
                {
                    var all = _classes.GetValueOrDefault(selector, "") + ";" + rule[(brace + 1)..];
                    _classes[selector] = all;
                    _room -= all.Length;
                }
            }
        }
    }

    private void Start(string name, Dictionary<string, string> attributes)
    {
        if (name == "table")
        {
            if (_isFile && _outside.Count < MostNested)
            {
                if (_tables == 0)
                {
                    EndCell();
                }
                BeginTable();
                _tables = 1;
                _hasLines = attributes.TryGetValue("border", out var border) && border.Trim() is not ("0" or "0px");
            }
            else
            {
                _tables++;
            }
            if (_tables == 1 && !_isFile)
            {
                EndCell();
                _taken.Clear();
            }
        }
        var look = Describe(name, attributes);
        if (name == "col" && _isFile && _office && _tables == 1 && _columns.Count < 1000)
        {
            var width = int.TryParse(attributes.GetValueOrDefault("width"), NumberStyles.None, CultureInfo.InvariantCulture, out var w) && w is > 0 and < 2000 ? w : (int?)null;
            var span = int.TryParse(attributes.GetValueOrDefault("span"), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? Math.Clamp(n, 1, 1000) : 1;
            _columns.AddRange(Enumerable.Repeat((width, look.Hidden), span));
        }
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
                // Excel writes several empty rows as one that is as high as all of them.
                for (var more = RowsIn(attributes); more > 1 && !look.Hidden; more--)
                {
                    NextRow();
                    Rows = Math.Max(Rows, _row + 1);
                }
                if (_isFile && look.Hidden && !Now.Hidden)
                {
                    NextRow();
                    _hidden.Add(_row);
                    look = look with { Hidden = false };
                    Rows = Math.Max(Rows, _row + 1);
                }
                else if (!look.Hidden)
                {
                    NextRow();
                }
            }
            else if (!look.Hidden || _isFile && !Now.Hidden)
            {
                // Left out, the cells behind it would stand under wrong heads.
                look = look with { Hidden = false };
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
        // Browsers go no deeper, either.
        if (!Void.Contains(name) && _open.Count < 512)
        {
            _open.Add(new Open(name, look));
        }
    }

    private int RowsIn(Dictionary<string, string> attributes)
    {
        if (attributes.GetValueOrDefault("style") is not { } css || !css.Contains("mso-xlrowspan", StringComparison.OrdinalIgnoreCase))
        {
            return 1;
        }
        var many = Declarations(css).Where(d => d.Name == "mso-xlrowspan").Select(d => int.TryParse(d.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? Math.Clamp(n, 1, 1_048_576) : 1).FirstOrDefault(1);
        _covered += many;
        return _covered > MaxCells ? throw new EditRefusedException("refused.tooMany") : many;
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
        if (name != "table" || _tables == 0)
        {
            return;
        }
        if (_isFile && _tables == 1 && _outside.Count > 0)
        {
            EndTable();
            _tables = _outside.Count > 0 ? 1 : 0;
        }
        else if (--_tables == 0)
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
        // Excel writes empty cells beside each other as one, and a text that reaches over its neighbours, too: those are not merged.
        if (_hasLines && look is { Left: null, Right: null, Top: null, Bottom: null })
        {
            var line = new Edge(LineStyle.Thin, null);
            look = look with { Left = line, Right = line, Top = line, Bottom = line };
        }
        var isLoose = attributes.GetValueOrDefault("style") is { } css && css.Contains("mso-ignore", StringComparison.OrdinalIgnoreCase) && css.IndexOf("colspan", StringComparison.OrdinalIgnoreCase) > css.IndexOf("mso-ignore", StringComparison.OrdinalIgnoreCase);
        Formulas += _isFile && attributes.ContainsKey("x:fmla") ? 1 : 0;
        _cell = new Building(_row, _col, look)
        {
            Rows = isLoose ? 1 : rows, Cols = isLoose ? 1 : cols, IsText = attributes.ContainsKey("x:str"),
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
        _cells.Add(new HtmlCell(cell.Row, cell.Col, text) { Rows = cell.Rows, Cols = cell.Cols, Number = cell.Number, IsText = cell.IsText, Style = StyleOf(cell, text), Inside = cell.Inside });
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
        for (var i = 0; i < text.Length;)
        {
            var begin = i;
            var isSpace = char.IsWhiteSpace(text[i]);
            while (i < text.Length && char.IsWhiteSpace(text[i]) == isSpace)
            {
                i++;
            }
            if (isSpace)
            {
                cell.Space = true;
                continue;
            }
            Before(cell);
            cell.Text.Append(text, begin, i - begin);
        }
        Common(cell, text);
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
            look = look with { Color = attributes.TryGetValue("color", out var color) ? Color(color) ?? look.Color : look.Color, Font = attributes.GetValueOrDefault("face")?.Split(',')[0].Trim() is { Length: > 0 and < 32 } face && IsWritten(face) ? face : look.Font };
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
            look = Declared(look, Ruled(name, attributes.GetValueOrDefault("class") ?? ""));
        }
        if (attributes.GetValueOrDefault("style") is { } style)
        {
            look = Declared(look, Declarations(style));
        }
        return attributes.ContainsKey("hidden") ? look with { Hidden = true } : look;
    }

    private List<(string Name, string Value)> Ruled(string tag, string classes)
    {
        if (classes.Length > 2000)
        {
            classes = classes[..2000];
        }
        if (_ruled.TryGetValue((tag, classes), out var known))
        {
            return known;
        }
        IEnumerable<string?> css = [_classes.GetValueOrDefault(tag), .. classes.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(20).SelectMany(c => (string?[])[_classes.GetValueOrDefault("." + c), _classes.GetValueOrDefault(tag + "." + c)])];
        // The last ones count; no page of a real program says more than this of a cell.
        var all = css.OfType<string>().SelectMany(Declarations).TakeLast(300).ToList();
        if (_ruled.Count < 20_000)
        {
            _ruled[(tag, classes)] = all;
        }
        return all;
    }

    private static Look Declared(Look look, IEnumerable<(string Name, string Value)> css)
    {
        foreach (var (name, value) in css)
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
                "font-family" => look with { Font = value.Split(',')[0].Trim(' ', '"', '\'') is { Length: > 0 and < 32 } font && IsWritten(font) ? font : look.Font },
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

    internal static IEnumerable<(string Name, string Value)> Declarations(string css)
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

    internal static Edge? Line(string v)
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

    /// <summary>Nothing in it that no file could hold: a bell, half of a letter made of two.</summary>
    private static bool IsWritten(string text) => text.All(c => c >= ' ' && c < 0xFFFE && !char.IsSurrogate(c));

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
            _ => IsWritten(value) && value.Length <= 255 && NumberFormat.IsWellFormed(value) ? value : null,
        };
    }

    private static readonly Dictionary<string, int> Names = new()
    {
        ["black"] = 0, ["white"] = 0xFFFFFF, ["red"] = 0xFF0000, ["green"] = 0x008000, ["blue"] = 0x0000FF, ["yellow"] = 0xFFFF00, ["orange"] = 0xFFA500, ["gray"] = 0x808080, ["grey"] = 0x808080, ["silver"] = 0xC0C0C0,
        ["maroon"] = 0x800000, ["purple"] = 0x800080, ["fuchsia"] = 0xFF00FF, ["magenta"] = 0xFF00FF, ["lime"] = 0x00FF00, ["olive"] = 0x808000, ["navy"] = 0x000080, ["teal"] = 0x008080, ["aqua"] = 0x00FFFF, ["cyan"] = 0x00FFFF,
        ["pink"] = 0xFFC0CB, ["brown"] = 0xA52A2A, ["gold"] = 0xFFD700, ["lightgray"] = 0xD3D3D3, ["lightgrey"] = 0xD3D3D3, ["darkgray"] = 0xA9A9A9, ["darkred"] = 0x8B0000, ["darkgreen"] = 0x006400, ["darkblue"] = 0x00008B, ["lightblue"] = 0xADD8E6, ["lightgreen"] = 0x90EE90, ["lightyellow"] = 0xFFFFE0,
    };

    internal static int? Color(string? v)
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
