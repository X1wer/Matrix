// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Matrix.Common.Files;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Files;

/// <summary>How the values of a column of a text file are understood.</summary>
public enum ImportKind { Auto, Text, Number, Date, Skip }

/// <summary>The order in which a date is written.</summary>
public enum DateOrder { YearFirst, DayFirst, MonthFirst }

/// <param name="Kind">What its values are.</param>
/// <param name="Order">How its days are written; for a column of all kinds of values, how those among them are that are days.</param>
public readonly record struct ImportColumn(ImportKind Kind, DateOrder Order = DateOrder.YearFirst);

/// <summary>Everything that has to be known about a text file to read it.</summary>
public sealed record ImportPlan
{
    public required Encoding Encoding { get; init; }

    public char Separator { get; init; } = ';';

    /// <summary>Lines left out at the top (banks like to write something there).</summary>
    public int Skip { get; init; }

    /// <summary>The sign before the decimals.</summary>
    public char Decimal { get; init; } = ',';

    /// <summary>The first line that is read holds the names of the columns.</summary>
    public bool Header { get; init; }

    /// <summary>Columns beyond these are read as <see cref="ImportKind.Auto"/>.</summary>
    public IReadOnlyList<ImportColumn> Columns { get; init; } = [];

    public ImportColumn Column(int index) => index < Columns.Count ? Columns[index] : default;

    public ImportPlan With(int column, ImportColumn kind)
    {
        var columns = Columns.ToList();
        while (columns.Count <= column)
        {
            columns.Add(default);
        }
        columns[column] = kind;
        return this with { Columns = columns };
    }
}

/// <summary>
/// A text file, or a web page with tables, that is being read into a sheet: guesses how it is meant, and makes the cells the way the user wants them.
/// What stands in a page is a text as well: 1.234,56 or 1,234.56, and 05/06/2026.
/// </summary>
public sealed partial class TextImport
{
    private const int LookedAt = 5000;

    private readonly byte[] _bytes;
    private readonly CultureInfo _culture;
    private (string Encoding, string Text)? _text;
    private (string Text, char Separator, List<List<string>> Rows)? _rows;

    public TextImport(byte[] bytes, CultureInfo culture)
    {
        (_bytes, _culture) = (bytes, culture);
        var (text, encoding) = Csv.Decode(bytes, culture);
        if (text.Contains('\0'))
        {
            throw new FileOpenException(OpenProblem.NotKnown, "not a text file");
        }
        _text = (encoding.WebName, text);
        Encodings = [.. new[] { encoding, new UTF8Encoding(false), Page(1250), Page(1252), Page(852), Page(28592), Encoding.Unicode }.DistinctBy(e => e.WebName)];
        Guess = Guessed(new ImportPlan { Encoding = encoding, Separator = Csv.Guess(text, culture) });
    }

    /// <param name="page">Reads the page in an encoding; null when there is no table in it then.</param>
    /// <param name="encodings">Those the page may be in, the likely one first. With a single one there is nothing to choose.</param>
    /// <param name="culture">The language of the workbook.</param>
    internal TextImport(Func<Encoding, HtmlTable?> page, IReadOnlyList<Encoding> encodings, CultureInfo culture)
    {
        (_bytes, _culture, _page) = ([], culture, page);
        Encodings = encodings;
        Guess = Guessed(new ImportPlan { Encoding = encodings[0], Separator = '\t' });
    }

    private readonly Func<Encoding, HtmlTable?>? _page;
    private (string Encoding, HtmlTable? Table, List<List<string>> Rows)? _read;

    /// <summary>It is a page: its columns are given, and nothing divides them.</summary>
    public bool IsPage => _page is not null;

    /// <summary>The page as it was read; null for a text file.</summary>
    internal HtmlTable? Page(ImportPlan plan) => _page is null ? null : ReadPage(plan.Encoding).Table;

    private (string Encoding, HtmlTable? Table, List<List<string>> Rows) ReadPage(Encoding encoding)
    {
        if (_read is { } known && known.Encoding == encoding.WebName)
        {
            return known;
        }
        var table = _page!(encoding);
        if (table is { Rows: > A1.MaxRows } or { Cols: > A1.MaxCols })
        {
            throw new FileOpenException(OpenProblem.TooLarge, "too many rows or columns");
        }
        var rows = Enumerable.Range(0, table?.Rows ?? 0).Select(_ => new List<string>()).ToList();
        foreach (var c in table?.Cells.OrderBy(c => c.Row).ThenBy(c => c.Col) ?? Enumerable.Empty<HtmlCell>())
        {
            // An empty cell at the end is none, as in a text file.
            if (c.Text.Length > 0 && c.Row < rows.Count)
            {
                var row = rows[c.Row];
                while (row.Count < c.Col)
                {
                    row.Add("");
                }
                if (row.Count == c.Col)
                {
                    row.Add(c.Text);
                }
            }
        }
        _read = (encoding.WebName, table, rows);
        return _read.Value;
    }

    /// <summary>The encodings there are to choose from; the first one is the one the file seems to have.</summary>
    public IReadOnlyList<Encoding> Encodings { get; }

    /// <summary>How the file seems to be meant.</summary>
    public ImportPlan Guess { get; }

    /// <summary>How many lines above the names of the columns belong to something else.</summary>
    public int Preface { get; internal set; }

    private static Encoding Page(int number)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(number);
    }

    private string Text(Encoding encoding)
    {
        if (_text is { } known && known.Encoding == encoding.WebName)
        {
            return known.Text;
        }
        var skip = encoding.GetPreamble() is { Length: > 0 } mark && _bytes.AsSpan().StartsWith(mark) ? mark.Length : encoding.WebName == "utf-8" && _bytes.AsSpan().StartsWith<byte>([0xEF, 0xBB, 0xBF]) ? 3 : 0;
        // Only UTF-16 has zeros in it; anything else read as UTF-16 (or the other way round) may give some.
        var text = encoding.GetString(_bytes, skip, _bytes.Length - skip).Replace("\0", "");
        _text = (encoding.WebName, text);
        return text;
    }

    /// <summary>The file taken apart into rows and columns, all of it.</summary>
    public IReadOnlyList<List<string>> Rows(ImportPlan plan)
    {
        if (_page is not null)
        {
            return ReadPage(plan.Encoding).Rows;
        }
        var text = Text(plan.Encoding);
        if (_rows is { } known && ReferenceEquals(known.Text, text) && known.Separator == plan.Separator)
        {
            return known.Rows;
        }
        var rows = Csv.Split(text, plan.Separator);
        if (rows.Count > 0 && rows[0].Count > 0 && rows[0][0].StartsWith("sep=", StringComparison.OrdinalIgnoreCase))
        {
            // A line for Excel, not for people.
            rows.RemoveAt(0);
        }
        if (rows.Count > A1.MaxRows || rows.Exists(r => r.Count > A1.MaxCols))
        {
            throw new FileOpenException(OpenProblem.TooLarge, "too many rows or columns");
        }
        _rows = (text, plan.Separator, rows);
        return rows;
    }

    // ---- Guessing ----

    /// <summary>Fills in the rest of a plan whose encoding and separator are given.</summary>
    public ImportPlan Guessed(ImportPlan plan)
    {
        var rows = Rows(plan);
        // A line with a single value among wider ones is a title or a remark.
        var wide = rows.Take(LookedAt).Where(r => r.Count(v => v.Length > 0) > 1).ToList();
        var usual = wide.Count == 0 ? 1 : wide.GroupBy(r => r.Count).OrderByDescending(g => g.Count()).ThenByDescending(g => g.Key).First().Key;
        Preface = 0;
        while (usual > 1 && Preface < Math.Min(rows.Count - 1, 100) && (rows[Preface].Count != usual || rows[Preface].Count(v => v.Trim().Length > 0) * 2 < usual))
        {
            Preface++;
        }
        if (Preface >= Math.Min(rows.Count - 1, 100))
        {
            Preface = 0;
        }
        plan = plan with { Decimal = GuessDecimal(rows.Skip(Preface)) };
        var first = rows.Count > Preface ? rows[Preface] : [];
        var body = rows.Skip(Preface + 1).Take(LookedAt).ToList();
        var header = body.Count > 0 && first.Exists(v => v.Trim().Length > 0) && first.TrueForAll(v => v.Trim().Length == 0 || IsWord(v, plan.Decimal));
        var data = header ? body : [.. rows.Skip(Preface).Take(LookedAt)];
        var columns = Enumerable.Range(0, usual).Select(c => GuessColumn([.. data.Where(r => c < r.Count).Select(r => r[c].Trim()).Where(v => v.Length > 0)], plan.Decimal)).ToList();
        if (Page(plan) is { } page)
        {
            // What the page itself calls a text stays one: account numbers, codes with zeros in front.
            var from = Preface + (header ? 1 : 0);
            var words = page.Cells.Where(c => c.Row >= from && c.Text.Length > 0 && c.Col < columns.Count).GroupBy(c => c.Col).Where(g => g.All(c => c.IsText || c.Style.Format == "@")).Select(g => g.Key);
            foreach (var c in words)
            {
                columns[c] = new ImportColumn(ImportKind.Text);
            }
        }
        // When everything is a text, the first line cannot be told from the others by that.
        header = header && (columns.Exists(c => c.Kind is ImportKind.Number or ImportKind.Date) || Preface > 0);
        return plan with { Header = header, Columns = columns };
    }

    private bool IsWord(string v, char point) => ReadNumber(v.Trim(), point) is null && !v.Any(char.IsAsciiDigit) | v.Any(char.IsLetter) && !Enum.GetValues<DateOrder>().Any(o => ReadDate(v.Trim(), o) is not null);

    /// <summary>The sign before the decimals: the one with which more of the amounts make sense.</summary>
    private char GuessDecimal(IEnumerable<List<string>> rows)
    {
        int comma = 0, point = 0;
        foreach (var v in rows.Take(LookedAt).SelectMany(r => r).Where(v => v.Length < 40 && v.AsSpan().IndexOfAny(',', '.') >= 0 && !SaysNothing().IsMatch(v)))
        {
            var (c, p) = (ReadNumber(v, ',') is not null, ReadNumber(v, '.') is not null);
            comma += c && !p ? 1 : 0;
            point += p && !c ? 1 : 0;
        }
        return comma == point ? _culture.NumberFormat.NumberDecimalSeparator[0] == '.' ? '.' : ',' : comma > point ? ',' : '.';
    }

    /// <summary>"1.", "2.": the numbers of the lines, and "2026.11": a month. Neither has decimals, though it could be read so.</summary>
    [GeneratedRegex(@"^\s*(?:\d{1,9}[.,]|(?:19|20)\d\d\.(?:0?[1-9]|1[0-2])\.?)\s*$")]
    private static partial Regex SaysNothing();

    private ImportColumn GuessColumn(List<string> values, char point)
    {
        if (values.Count == 0)
        {
            return default;
        }
        if (values.Exists(IsCode))
        {
            return values.TrueForAll(v => IsCode(v) || v.All(c => char.IsAsciiDigit(c) || c is ' ' or '-' or '/' or '+' or '(' or ')')) ? new ImportColumn(ImportKind.Text) : default;
        }
        var compact = values.Count > 1 && values.TrueForAll(v => v.Length == 8 && v.All(char.IsAsciiDigit) && v[0] is '1' or '2' && ReadDate(v, DateOrder.YearFirst) is { } d && d.Date.Year is > 1949 and < 2101);
        if (compact)
        {
            return new ImportColumn(ImportKind.Date);
        }
        if (values.TrueForAll(v => ReadNumber(v, point) is not null))
        {
            return new ImportColumn(ImportKind.Number);
        }
        List<DateOrder> Orders() => [.. Enum.GetValues<DateOrder>().Where(o => values.TrueForAll(v => ReadDate(v, o) is not null))];
        var (kind, orders) = (ImportKind.Date, Orders());
        if (orders.Count == 0)
        {
            // A line with a sum under the days, or another table below: the days among them still say how they are written.
            (kind, values) = (ImportKind.Auto, values.FindAll(v => AnyDate().IsMatch(v)));
            orders = values.Count == 0 || values.Exists(v => LeadingDigits(v) != 4 && !Regex.IsMatch(v, @"\d{4}")) ? [] : Orders();
        }
        if (orders.Count == 0)
        {
            return default;
        }
        // 26.01.05 and 26.01.31: days of one list are not many years apart.
        int Years(DateOrder o) => values.Select(v => ReadDate(v, o)!.Value.Date.Year).ToHashSet() is var y ? y.Max() - y.Min() : 0;
        var least = orders.Min(Years);
        orders.RemoveAll(o => Years(o) > least);
        // 05/06/2026 may be June or May: with strokes and in English the month comes first.
        var likely = orders.Contains(DateOrder.YearFirst) && values.TrueForAll(v => LeadingDigits(v) == 4) ? DateOrder.YearFirst
            : orders.Contains(DateOrder.MonthFirst) && (!orders.Contains(DateOrder.DayFirst) || values[0].Contains('/') && _culture.Name == "en-US") ? DateOrder.MonthFirst
            : orders.Contains(DateOrder.DayFirst) ? DateOrder.DayFirst : orders[0];
        return new ImportColumn(kind, likely);
    }

    private static int LeadingDigits(string v) => v.TakeWhile(char.IsAsciiDigit).Count();

    /// <summary>Digits that are no number: codes with zeros in front, phone numbers, account numbers.</summary>
    private static bool IsCode(string t) => t.Length > 1 && t[0] == '0' && char.IsAsciiDigit(t[1]) && !t.Any(c => c is '.' or '/' or ':') || t.StartsWith('+') && !t.Contains(',') && t.Count(char.IsAsciiDigit) > 6 || t.StartsWith('\'')
        || TextValue.IsTooLong(t);

    // ---- Values ----

    [GeneratedRegex(@"^[-+(]?\s*(?:Ft|HUF|EUR|USD|CHF|GBP|[$€£])?\s*[-+]?[.,]?\d[\d.,'\p{Zs}]*\s*(?:Ft|HUF|EUR|USD|CHF|GBP|[$€£%])?\.?\s*\)?\s*-?$", RegexOptions.IgnoreCase)]
    private static partial Regex AnyNumber();

    [GeneratedRegex(@"^(?<a>\d{1,4})\s*(?<s>[./\-])\s*(?<b>\d{1,2})\s*\k<s>\s*(?<c>\d{1,4})\.?(?:(?:\s+|T|,\s*)(?<h>\d{1,2})[:.](?<m>\d{2})(?:[:.](?<x>\d{2})(?:[.,]\d+)?)?\s*(?:Z|[+-]\d{2}:?\d{2})?)?$")]
    private static partial Regex AnyDate();

    [GeneratedRegex(@"^(?<a>\d{4})(?<b>\d{2})(?<c>\d{2})$")]
    private static partial Regex CompactDate();

    /// <summary>An amount as banks write them: with or without thousands divided, a currency, a sign in front or behind.</summary>
    public static (double Value, int Decimals, bool Grouped, string? Unit)? ReadNumber(string text, char point)
    {
        // The minus sign and the apostrophe have a typographer's form, too.
        var s = text.Trim().Replace((char)0x2212, '-').Replace((char)0x2019, '\'');
        if (s.Length > 2 && s[^1] == '-' && s.TrimEnd('-') is var flat && flat.Length > 1 && flat[^1] == point && char.IsAsciiDigit(flat[^2]))
        {
            // "990,-": no change, not a debt.
            s = flat[..^1];
        }
        if (s.Length is 0 or > 40 || !AnyNumber().IsMatch(s))
        {
            return null;
        }
        var negative = s[0] == '(' && s[^1] == ')';
        if (negative != (s.Contains('(') || s.Contains(')')))
        {
            return null;
        }
        s = s.Trim('(', ')').Trim();
        string? unit = null;
        foreach (var u in (string[])["Ft.", "Ft", "HUF", "EUR", "USD", "CHF", "GBP", "€", "$", "£", "%"])
        {
            if (s.EndsWith(u, StringComparison.OrdinalIgnoreCase) || s.StartsWith(u, StringComparison.OrdinalIgnoreCase) || s.Length > 1 && s[1..].TrimStart().StartsWith(u, StringComparison.OrdinalIgnoreCase))
            {
                var at = s.IndexOf(u, StringComparison.OrdinalIgnoreCase);
                s = s.Remove(at, u.Length).Trim();
                unit = u == "Ft." ? "Ft" : u;
                break;
            }
        }
        var signs = s.Count(c => c is '-' or '+');
        if (signs > 1 || s.Length == 0)
        {
            return null;
        }
        if (signs == 1)
        {
            if (char.IsAsciiDigit(s[0]) && char.IsAsciiDigit(s[^1]))
            {
                return null;
            }
            negative |= !s.Contains('+');
            s = s.Trim('-', '+').Trim();
        }
        var cut = s.LastIndexOf(point);
        var (whole, decimals) = cut < 0 ? (s, "") : (s[..cut], s[(cut + 1)..]);
        if (whole.Contains(point) || decimals.Any(c => !char.IsAsciiDigit(c)))
        {
            return null;
        }
        var groups = Regex.Split(whole, @"[.,'\p{Zs}]");
        if (groups.Length > 1 && (groups[0].Length is 0 or > 3 || groups.Skip(1).Any(g => g.Length != 3)) || groups.Length == 1 && whole.Length == 0 && decimals.Length == 0)
        {
            return null;
        }
        if (!double.TryParse($"{string.Concat(groups)}.{decimals}0", NumberStyles.Float, CultureInfo.InvariantCulture, out var n))
        {
            return null;
        }
        n = negative && n != 0 ? -n : n;
        return (unit == "%" ? InputParser.Percent(n) : n, decimals.Length, groups.Length > 1, unit);
    }

    /// <summary>A date with a year, with or without the time.</summary>
    public (DateTime Date, bool HasTime)? ReadDate(string text, DateOrder order)
    {
        var s = text.Trim();
        var m = CompactDate().Match(s);
        m = m.Success ? m : AnyDate().Match(s);
        if (!m.Success)
        {
            // Names of months say themselves which one they are.
            return order == DateOrder.YearFirst && s.Any(char.IsLetter) && s.Any(char.IsAsciiDigit) && Regex.IsMatch(s, @"\d{4}") && InputParser.Parse(s, _culture, false, new DateTime(1800, 1, 1)) is { Value.IsNumber: true, Format: { } format } p && NumberFormat.For(format).IsDate && p.Value.Number >= 1
                ? (DateTime.FromOADate(p.Value.Number), p.Value.Number % 1 > 0) : null;
        }
        int a = Int("a"), b = Int("b"), c = Int("c");
        var (y, mo, d) = order switch
        {
            DateOrder.YearFirst => (a, b, c),
            DateOrder.DayFirst => (c, b, a),
            _ => (c, a, b),
        };
        var years = m.Groups[order == DateOrder.YearFirst ? "a" : "c"].Length;
        if (years is 1 or 3 || m.Groups[order == DateOrder.YearFirst ? "c" : "a"].Length > 2)
        {
            return null;
        }
        y = years == 2 ? y + (y < 50 ? 2000 : 1900) : y;
        if (y is < 1901 or > 9999 || mo is < 1 or > 12 || d < 1 || d > DateTime.DaysInMonth(y, mo))
        {
            return null;
        }
        var day = new DateTime(y, mo, d);
        if (!m.Groups["h"].Success)
        {
            return (day, false);
        }
        int h = Int("h"), min = Int("m"), sec = m.Groups["x"].Success ? Int("x") : 0;
        return h > 23 || min > 59 || sec > 59 ? null : (day.AddHours(h).AddMinutes(min).AddSeconds(sec), h + min + sec > 0);

        int Int(string name) => int.Parse(m.Groups[name].Value, CultureInfo.InvariantCulture);
    }

    // ---- Cells ----

    /// <summary>The cells a file gives, row by row; every one of them knows its place on the sheet.</summary>
    public IEnumerable<(int Row, int Col, Cell Cell)> Cells(Workbook book, ImportPlan plan)
    {
        var rows = Rows(plan);
        var width = rows.Select(r => r.Count).DefaultIfEmpty(0).Max();
        var skip = Math.Min(plan.Skip, rows.Count);
        // Until the names of the columns come, everything is a remark.
        var data = plan.Header ? Math.Max(skip, Preface) + 1 : skip;
        var readers = new List<(int From, int To, Func<string, Cell> Read)>();
        for (int c = 0, to = 0; c < width; c++)
        {
            if (plan.Column(c).Kind != ImportKind.Skip)
            {
                readers.Add((c, to++, Reader(book, plan, c, rows, data)));
            }
        }
        var bold = plan.Header ? book.Styles.With(0, new StyleChange { Bold = true }) : 0;
        if (Page(plan) is { } page)
        {
            var known = readers.ToDictionary(x => x.From);
            // Above the names there may be another table, whose amounts are written the same way.
            var above = Reader(book, plan with { Columns = [] }, 0, rows, 0);
            foreach (var c in page.Cells)
            {
                if (c.Row >= skip && known.TryGetValue(c.Col, out var reader))
                {
                    var kind = c.Row >= data ? plan.Column(c.Col).Kind : ImportKind.Auto;
                    var cell = c.Text.Length == 0 ? new Cell(CellValue.Empty, null, 0) : c.Row >= data ? reader.Read(c.Text) : plan.Header && c.Row == data - 1 ? new Cell(c.Text, null, bold) : above(c.Text);
                    if (Dressed(book, c, cell, kind) is { } made && (made.Style != 0 || !made.Constant.IsEmpty))
                    {
                        yield return (c.Row - skip, reader.To, made);
                    }
                }
            }
            yield break;
        }
        for (var r = skip; r < rows.Count; r++)
        {
            Common.Editing.StopSign.Look();
            foreach (var (from, to, read) in readers)
            {
                if (from < rows[r].Count && rows[r][from] is { Length: > 0 } s)
                {
                    yield return (r - skip, to, r >= data ? read(s) : plan.Header && r == data - 1 ? new Cell(s, null, bold) : TextValue.Cell(book, s, 0));
                }
            }
        }
    }

    /// <summary>A cell of a page: the exact number and the look the page gives to it, as far as they do not speak against what the user has chosen.</summary>
    private static Cell Dressed(Workbook book, HtmlCell from, Cell cell, ImportKind kind)
    {
        var change = from.Style;
        var format = change.Format;
        change = change with { Format = null };
        if (kind == ImportKind.Text || kind == ImportKind.Auto && (format == "@" || from.IsText))
        {
            cell = new Cell(from.Text.Length == 0 ? CellValue.Empty : from.Text, null, format == "@" && kind == ImportKind.Auto ? book.Styles.With(0, new StyleChange { Format = "@" }) : cell.Style);
        }
        else
        {
            if (from.Number is { } number && cell.Constant.IsText | cell.Constant.IsNumber)
            {
                cell = new Cell(number, null, cell.Style);
            }
            if (cell.Constant.IsNumber && format is not null && format != "@")
            {
                var (own, said) = (NumberFormat.For(book.Styles[cell.Style].Format), NumberFormat.For(format));
                // The way the number is written tells which kind it is; how it is to look, the page knows better.
                bool SamePercent() => own.IsDate == said.IsDate && book.Styles[cell.Style].Format.Contains('%') == format.Contains('%');
                change = change with { Format = own.IsGeneral || from.Number is not null || SamePercent() ? format : null };
            }
        }
        // Numbers stand on the right, texts on the left, TRUE and FALSE in the middle by themselves.
        if (change.HAlign is { } align && align == (cell.Constant.IsNumber ? HAlign.Right : cell.Constant.IsText ? HAlign.Left : cell.Constant.IsEmpty ? align : HAlign.Center))
        {
            change = change with { HAlign = null };
        }
        return change == new StyleChange() ? cell : cell.WithStyle(book.Styles.With(cell.Style, change));
    }

    /// <summary>What a page says besides its cells, for the places they have on the sheet: merged cells, rows that are not shown, columns as wide as they were.</summary>
    internal (List<Area> Merges, List<int> Hidden, List<(int Col, double? Width, bool IsHidden)> Columns) Shape(ImportPlan plan)
    {
        if (Page(plan) is not { } page)
        {
            return ([], [], []);
        }
        // Where each column goes; those left out go nowhere.
        var to = new int[page.Cols + 1];
        for (var c = 0; c < page.Cols; c++)
        {
            to[c + 1] = to[c] + (plan.Column(c).Kind == ImportKind.Skip ? 0 : 1);
        }
        var skip = Math.Min(plan.Skip, page.Rows);
        var merges = new List<Area>();
        foreach (var c in page.Cells.Where(c => c.Rows > 1 || c.Cols > 1))
        {
            var area = new Area(Math.Max(c.Row - skip, 0), to[c.Col], Math.Min(c.Row + c.Rows, page.Rows) - 1 - skip, to[Math.Min(c.Col + c.Cols, page.Cols)] - 1);
            if (c.Row >= skip && area.Col2 >= area.Col1 && !area.IsSingle)
            {
                merges.Add(area);
            }
        }
        var columns = page.Columns.Take(page.Cols).Select((c, i) => (i, c)).Where(c => plan.Column(c.i).Kind != ImportKind.Skip && (c.c.Width is not null || c.c.IsHidden)).Select(c => (to[c.i], c.c.Width is { } w ? Math.Floor(w * 256 / 7.0) / 256 : (double?)null, c.c.IsHidden)).ToList();
        return (Foreign.NewSheet.Apart(merges), [.. page.HiddenRows.Where(r => r >= skip).Select(r => r - skip).Order()], columns);
    }

    private static string LookOf(string unit, bool grouped, int decimals, int least) => unit == "%" ? decimals > 0 ? "0.00%" : "0%"
        : unit.Length > 0 ? FormatEdit.Build(new FormatChoice(FormatKind.Currency) { Symbol = unit, Decimals = decimals > 0 ? 2 : 0 })
        : grouped ? decimals > 0 ? "#,##0.00" : "#,##0" : decimals == 2 && least == 2 ? "0.00" : "General";

    private Func<string, Cell> Reader(Workbook book, ImportPlan plan, int column, IReadOnlyList<List<string>> rows, int first)
    {
        int Style(string format) => format == "General" ? 0 : book.Styles.With(0, new StyleChange { Format = format });
        switch (plan.Column(column))
        {
            case { Kind: ImportKind.Text }:
                var text = Style("@");
                return s => new Cell(s, null, text);
            case { Kind: ImportKind.Date, Order: var order }:
                int day = Style(BuiltInFormats.ShortDate), time = Style(BuiltInFormats.ShortDateTime);
                return s => ReadDate(s, order) is { } d ? new Cell(Serial.From(d.Date) - (book.Date1904 ? Serial.Offset1904 : 0), null, d.HasTime ? time : day) : new Cell(s);
            case { Kind: ImportKind.Number }:
                // The whole column looks alike: thousands divided if they are anywhere, as many decimals as there are.
                int decimals = 0, least = int.MaxValue;
                var grouped = false;
                var units = new Dictionary<string, int>();
                foreach (var row in rows.Skip(first).Take(LookedAt * 4))
                {
                    if (column < row.Count && ReadNumber(row[column], plan.Decimal) is { } n)
                    {
                        (decimals, least) = (Math.Max(decimals, n.Decimals), Math.Min(least, n.Decimals));
                        grouped |= n.Grouped;
                    }
                }
                // Amounts in several currencies keep their own: nobody could tell them apart otherwise.
                int Look(string unit) => units.TryGetValue(unit, out var style) ? style : units[unit] = Style(LookOf(unit, grouped, decimals, least));
                return s => ReadNumber(s, plan.Decimal) is { } n ? new Cell(n.Value, null, Look(n.Unit ?? "")) : new Cell(s);
            case { Order: var written }:
                // The same categories and names come again and again.
                var known = new Dictionary<string, Cell>();
                // The numbers among them are written in the way of the file, which may not be that of the workbook: 1,234 or 1.234.
                int usualDay = Style(BuiltInFormats.ShortDate), withTime = Style(BuiltInFormats.ShortDateTime);
                Cell Make(string s) => written != DateOrder.YearFirst && ReadDate(s, written) is { } at ? new Cell(Serial.From(at.Date) - (book.Date1904 ? Serial.Offset1904 : 0), null, at.HasTime ? withTime : usualDay) : !IsCode(s.Trim()) && ReadNumber(s, plan.Decimal) is { } n ? new Cell(n.Value, null, Style(LookOf(n.Unit ?? "", n.Grouped, n.Decimals, n.Decimals))) : TextValue.Cell(book, s, 0);
                return s => known.TryGetValue(s, out var cell) ? cell : known[s] = Make(s);
        }
    }
}

/// <summary>A value that comes as a text from somewhere else, not from the keyboard.</summary>
internal static partial class TextValue
{
    /// <summary>
    /// The cell for a text. Numbers that would lose something as numbers stay texts: codes with zeros in front, phone
    /// numbers, account numbers. So do two numbers with a dash or a stroke between them, which nobody meant as a day.
    /// </summary>
    public static Cell Cell(Workbook book, string s, int style)
    {
        if (s.Length == 0)
        {
            return new Cell(CellValue.Empty, null, style);
        }
        var t = s.Trim();
        // "08:30" is a time like "10:15", not a code with a zero in front.
        if (t.Length > 1 && t[0] == '0' && char.IsAsciiDigit(t[1]) && !Time().IsMatch(t) || t.StartsWith('+') || IsTooLong(t) || t.StartsWith('\'') || TwoNumbers().IsMatch(t))
        {
            return new Cell(s, null, style);
        }
        var p = InputParser.Parse(s, book.Culture, book.Date1904, book.Now());
        return new Cell(p.Value, null, p.Format is { } f && NumberFormat.For(book.Styles[style].Format).IsGeneral ? book.Styles.With(style, new StyleChange { Format = f }) : style);
    }

    /// <summary>More digits than a number can keep, such as those of an account. Behind a decimal sign they are only more exact than needed.</summary>
    public static bool IsTooLong(string t)
    {
        if (t.Count(char.IsAsciiDigit) <= 15)
        {
            return false;
        }
        var point = t.IndexOfAny(['.', ',']);
        return point < 0 || t.LastIndexOfAny(['.', ',']) != point || t[..point].Count(char.IsAsciiDigit) > 15 || t.Contains('/') || t.TrimStart('-').Contains('-') && !t.Contains('E', StringComparison.OrdinalIgnoreCase);
    }

    [GeneratedRegex(@"^\d\d:\d\d(?::\d\d(?:[.,]\d+)?)?$")]
    private static partial Regex Time();

    [GeneratedRegex(@"^\d{1,4}\s*[-/]\s*\d{1,4}$")]
    private static partial Regex TwoNumbers();
}
