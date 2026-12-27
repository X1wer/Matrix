// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Files;

/// <summary>Plain text tables: values divided by semicolons, commas or tabs.</summary>
public static class Csv
{
    /// <summary>Takes a text apart; a value in quotation marks may hold separators and line ends.</summary>
    public static List<List<string>> Split(string text, char separator)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var sb = new StringBuilder();
        var i = 0;
        while (i < text.Length)
        {
            var c = text[i];
            if (c == '"' && sb.Length == 0 && Closes(text, i, separator))
            {
                for (i++; i < text.Length; i++)
                {
                    if (text[i] == '"')
                    {
                        if (i + 1 < text.Length && text[i + 1] == '"')
                        {
                            sb.Append('"');
                            i++;
                            continue;
                        }
                        i++;
                        break;
                    }
                    sb.Append(text[i]);
                }
                continue;
            }
            i++;
            if (c == separator)
            {
                row.Add(sb.ToString());
                sb.Clear();
            }
            else if (c is '\r' or '\n')
            {
                if (c == '\r' && i < text.Length && text[i] == '\n')
                {
                    i++;
                }
                row.Add(sb.ToString());
                sb.Clear();
                rows.Add(row);
                row = [];
            }
            else
            {
                sb.Append(c);
            }
        }
        if (sb.Length > 0 || row.Count > 0)
        {
            row.Add(sb.ToString());
            rows.Add(row);
        }
        return rows;
    }

    /// <summary>A quotation mark opens a quoted value only when its pair stands before a separator, a line end or the end.</summary>
    private static bool Closes(string text, int at, char separator)
    {
        for (var i = at + 1; i < text.Length; i++)
        {
            if (text[i] != '"')
            {
                continue;
            }
            if (i + 1 < text.Length && text[i + 1] == '"')
            {
                i++;
                continue;
            }
            return i + 1 == text.Length || text[i + 1] == separator || text[i + 1] is '\r' or '\n';
        }
        return false;
    }

    /// <summary>The text of a file: UTF-8 or UTF-16 by its mark, UTF-8 when it is valid, otherwise the old Windows code page.</summary>
    public static (string Text, Encoding Encoding) Decode(byte[] bytes, CultureInfo culture)
    {
        if (bytes.AsSpan().StartsWith<byte>([0xEF, 0xBB, 0xBF]))
        {
            return (Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3), new UTF8Encoding(true));
        }
        if (bytes.AsSpan().StartsWith<byte>([0xFF, 0xFE]))
        {
            return (Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2), Encoding.Unicode);
        }
        if (bytes.AsSpan().StartsWith<byte>([0xFE, 0xFF]))
        {
            return (Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2), Encoding.BigEndianUnicode);
        }
        if (IsWide(bytes))
        {
            return (Encoding.Unicode.GetString(bytes), Encoding.Unicode);
        }
        try
        {
            return (new UTF8Encoding(false, true).GetString(bytes), new UTF8Encoding(false));
        }
        catch (DecoderFallbackException)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            var e = Encoding.GetEncoding(culture.TextInfo.ANSICodePage is > 0 and var page ? page : 1252);
            return (e.GetString(bytes), e);
        }
    }

    /// <summary>Two bytes for each letter, though no mark says so: of plain letters every second byte is nothing.</summary>
    private static bool IsWide(byte[] bytes)
    {
        var part = bytes.AsSpan(0, Math.Min(bytes.Length & ~1, 4000));
        int low = 0, high = 0;
        for (var i = 0; i < part.Length; i += 2)
        {
            low += part[i] == 0 ? 1 : 0;
            high += part[i + 1] == 0 ? 1 : 0;
        }
        return part.Length >= 8 && low == 0 && high > part.Length / 4;
    }

    /// <summary>The separator the first lines divide into the most even columns with.</summary>
    public static char Guess(string text, CultureInfo culture)
    {
        var first = text.Length > 20_000 ? text[..20_000] : text;
        if (first.StartsWith("sep=", StringComparison.OrdinalIgnoreCase) && first.Length > 4)
        {
            return first[4];
        }
        var best = culture.TwoLetterISOLanguageName == "hu" ? ';' : ',';
        double points = 0;
        foreach (var c in (ReadOnlySpan<char>)[best, ';', ',', '\t', '|'])
        {
            var rows = Split(first, c).Where(r => r.Count > 1 || r[0].Length > 0).Take(50).ToList();
            if (rows.Count == 0)
            {
                continue;
            }
            var usual = rows.GroupBy(r => r.Count).OrderByDescending(g => g.Count()).First();
            var p = usual.Key > 1 ? (double)usual.Count() / rows.Count * (1 + Math.Min(usual.Key, 20) / 20.0) : 0;
            if (p > points + 1e-9)
            {
                (best, points) = (c, p);
            }
        }
        return best;
    }

    /// <summary>Reads a file as it seems to be meant (see <see cref="TextImport"/>).</summary>
    public static Workbook Read(byte[] bytes, CultureInfo culture, string sheetName)
    {
        var import = new TextImport(bytes, culture);
        return Read(import, import.Guess, culture, sheetName);
    }

    public static Workbook Read(TextImport import, ImportPlan plan, CultureInfo culture, string sheetName)
    {
        var book = Workbook.Create(culture, sheetName);
        book.Source = import.IsPage ? BookSource.Web : BookSource.Text;
        Fill(book, book.Sheets[0], import, plan);
        return book;
    }

    /// <summary>Reads into a sheet that is part of a workbook nobody has seen yet.</summary>
    internal static void Fill(Workbook book, Sheet sheet, TextImport import, ImportPlan plan)
    {
        foreach (var (r, c, cell) in import.Cells(book, plan))
        {
            sheet.Cells.Set(r, c, cell);
        }
        var (merges, hidden, columns) = import.Shape(plan);
        sheet.Merges = merges;
        foreach (var row in hidden)
        {
            sheet.Cells.SetProps(row, sheet.Cells.Props(row).WithHidden(true));
        }
        sheet.Columns = Columns(Widths(book, sheet), columns);
    }

    /// <summary>The columns as wide as the file says, or else as what is in them needs.</summary>
    internal static List<ColSpan> Columns(IReadOnlyList<double> widths, IReadOnlyList<(int Col, double? Width, bool IsHidden)> said)
    {
        var own = said.ToDictionary(c => c.Col);
        return [.. Enumerable.Range(0, Math.Max(widths.Count, said.Count == 0 ? 0 : said.Max(c => c.Col) + 1)).Select(c => own.TryGetValue(c, out var o) ? new ColSpan(c, c) { Width = o.Width ?? 9.140625, Hidden = o.IsHidden } : new ColSpan(c, c) { Width = c < widths.Count ? widths[c] : 9.140625 })];
    }

    /// <summary>
    /// How wide the first columns should be for what is in them, about: in a column of the usual width a day could not be read.
    /// </summary>
    internal static IReadOnlyList<double> Widths(Workbook book, Sheet sheet)
    {
        const int most = 60, rows = 500;
        const double narrowest = 9, widest = 45;
        // Asked of the cells themselves: in the middle of a step the sheet still remembers its old extent.
        var widths = Enumerable.Repeat(narrowest, Math.Clamp(sheet.Cells.Last().Col + 1, 0, most)).ToArray();
        foreach (var (row, col, cell) in sheet.Cells.In(new Area(0, 0, rows - 1, most - 1)))
        {
            // The unit is the width of a digit; small letters are narrower, bold and capital ones are wider.
            var text = Text(book, sheet, row, col);
            var wide = text.Sum(c => char.IsUpper(c) || c is 'm' or 'w' ? 1.3 : 1) * (book.Styles[cell.Style].Bold ? 1.08 : 1);
            widths[col] = Math.Max(widths[col], Math.Min(widest, Math.Round(wide + 1.5, 1)));
        }
        return widths;
    }

    /// <summary>A sheet as text, each value as it is shown; the numbers with all their digits.</summary>
    public static byte[] Write(Workbook book, Sheet sheet, char separator)
    {
        var sb = new StringBuilder();
        var last = sheet.UsedArea;
        if (sheet.IsEmpty)
        {
            return new UTF8Encoding(true).GetPreamble();
        }
        for (var r = 0; r <= last.Row2; r++)
        {
            Common.Editing.StopSign.Look();
            var end = -1;
            var values = new string[last.Col2 + 1];
            for (var c = 0; c <= last.Col2; c++)
            {
                values[c] = Exact(book, sheet, r, c);
                end = values[c].Length > 0 ? c : end;
            }
            for (var c = 0; c <= last.Col2; c++)
            {
                var v = values[c];
                sb.Append(c > 0 ? separator.ToString() : "").Append(v.IndexOfAny([separator, '"', '\r', '\n']) >= 0 ? "\"" + v.Replace("\"", "\"\"") + "\"" : v);
            }
            sb.Append("\r\n");
        }
        // Excel recognises the language of the letters by the mark at the front.
        return [.. new UTF8Encoding(true).GetPreamble(), .. new UTF8Encoding(false).GetBytes(sb.ToString())];
    }

    /// <summary>
    /// A value for the file: as it is shown when that says all of it, otherwise in full. The seconds of a time, or a price of
    /// 12.3456 in a column with two decimals, must not get lost because they are not to be seen. What a formula gives is written as shown.
    /// </summary>
    private static string Exact(Workbook book, Sheet sheet, int row, int col)
    {
        var shown = Text(book, sheet, row, col);
        if (sheet.Cells.Get(row, col) is not { Formula: null, Constant: { IsNumber: true } value } cell || NumberFormat.For(book.Styles[cell.Style].Format) is not { IsGeneral: false } format || Says(shown))
        {
            return shown;
        }
        bool Says(string text) => InputParser.Parse(text, book.Culture, book.Date1904, book.Now()).Value is { IsNumber: true } read && Math.Abs(read.Number - value.Number) <= Math.Abs(value.Number) * 1e-14;
        if (format.IsDate)
        {
            string[] ways = value.Number < 1 ? ["hh:mm:ss", "hh:mm:ss.000"] : [BuiltInFormats.ShortDate, "yyyy-mm-dd hh:mm:ss", "yyyy-mm-dd hh:mm:ss.000"];
            foreach (var way in ways)
            {
                // To the thousandth part of a second: more exact no clock is.
                var text = NumberFormat.For(way).Format(value, book.Culture, book.Date1904).Text;
                if (InputParser.Parse(text, book.Culture, book.Date1904, book.Now()).Value is { IsNumber: true } read && Math.Abs(read.Number - value.Number) < 0.0006 / 86400)
                {
                    return text;
                }
            }
        }
        return NumberFormat.General(value.Number, book.Culture);
    }

    private static string Text(Workbook book, Sheet sheet, int row, int col)
    {
        var v = sheet.ValueAt(row, col);
        var format = NumberFormat.For(book.Styles[sheet.StyleAt(row, col)].Format);
        return v.IsNumber && format.IsGeneral ? NumberFormat.General(v.Number, book.Culture) : format.Format(v, book.Culture, book.Date1904).Text;
    }
}
