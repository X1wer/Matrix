// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Matrix.Common.Files;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Files.Foreign;

/// <summary>
/// Opens web pages with tables: what banks and other sites hand out as "xls" is often nothing else. It is read like a text file, so that the user can say what
/// the dates and the amounts mean; the page itself gives the columns, the looks and the exact numbers, when it has them. A page may be packed into one
/// file together with what belongs to it (a web archive, .mht); a workbook Excel has saved like that has a page for each sheet. Nothing outside of
/// the file is ever looked for, not even beside it.
/// </summary>
public static partial class WebPage
{
    /// <exception cref="FileOpenException">There is no table in it, or it is too large.</exception>
    public static (Workbook Book, TextImport? Import) Read(byte[] file, CultureInfo culture, string sheetName) => Mime.IsOne(file) ? ReadArchive(file, culture, sheetName) : ReadPage(file, null, culture, sheetName);

    private static FileOpenException NoTable() => new(OpenProblem.NoTable, "a page without a table");

    private static (Workbook, TextImport?) ReadPage(byte[] file, Encoding? said, CultureInfo culture, string sheetName, string css = "")
    {
        var first = said ?? EncodingOf(file, culture);
        if (HtmlTable.ReadFile(TextOf(file, first), css) is not { } table)
        {
            throw NoTable();
        }
        Encoding[] all = said is not null ? [said] : [.. new[] { first, new UTF8Encoding(false), Page(1250), Page(1252), Page(852), Page(28592) }.DistinctBy(e => e.WebName)];
        var import = new TextImport(e => e.WebName == first.WebName ? table : HtmlTable.ReadFile(TextOf(file, e), css), all, culture);
        var name = SheetsOf(TextOf(file, first)) is [var only] && only.Name.Length > 0 ? only.Name : sheetName;
        var book = Csv.Read(import, import.Guess, culture, Fit([name])[0]);
        Tell(book, table.Formulas);
        return (book, import);
    }

    private static void Tell(Workbook book, int formulas)
    {
        if (formulas > 0)
        {
            (book.Lost, book.LostFormulas) = (["formulas"], formulas);
        }
    }

    /// <summary>Names sheets may have: none twice, none with a sign that is not allowed.</summary>
    private static List<string> Fit(IReadOnlyList<string> names)
    {
        var book = new NewBook(new NewLook());
        book.Name(names);
        return [.. book.Sheets.Select(s => s.Name)];
    }

    // ---- Archives ----

    private static (Workbook, TextImport?) ReadArchive(byte[] file, CultureInfo culture, string sheetName)
    {
        var parts = Mime.Read(file);
        var pages = parts.Where(p => p.Type is "text/html" or "application/xhtml+xml" or "").ToList();
        if (pages.Count == 0)
        {
            throw NoTable();
        }
        Encoding Of(MimePart p) => Known(p.Charset) ?? EncodingOf(p.Bytes, culture);
        var css = string.Join('\n', parts.Where(p => p.Type == "text/css").Take(50).Select(p => TextOf(p.Bytes, Of(p))));
        var main = TextOf(pages[0].Bytes, Of(pages[0]));
        // The first page only names those of the sheets.
        var sheets = SheetsOf(main).Where(s => s.Source is not null).Select(s => (s.Name, Page: pages.Find(p => Leads(s.Source!, p.Location)))).Where(s => s.Page is not null).ToList();
        if (sheets.Count == 0)
        {
            foreach (var p in pages)
            {
                if (HtmlTable.ReadFile(TextOf(p.Bytes, Of(p)), css) is not null)
                {
                    return ReadPage(p.Bytes, Of(p), culture, sheetName, css);
                }
            }
            throw NoTable();
        }
        if (sheets is [var one])
        {
            return ReadPage(one.Page!.Bytes, Of(one.Page), culture, one.Name, css);
        }
        var names = Fit([.. sheets.Select(s => s.Name)]);
        var book = Workbook.Create(culture, names[0]);
        book.Source = BookSource.Web;
        long cells = 0;
        var formulas = 0;
        // Several sheets may name one and the same page: it is read once.
        var read = new Dictionary<MimePart, HtmlTable?>(ReferenceEqualityComparer.Instance);
        for (var i = 0; i < sheets.Count; i++)
        {
            var sheet = i == 0 ? book.Sheets[0] : new Sheet(book, names[i]) { SheetId = i + 1, Changed = true };
            if (i > 0)
            {
                book.Sheets.Add(sheet);
            }
            var page = sheets[i].Page!;
            if (!read.TryGetValue(page, out var known))
            {
                read[page] = known = HtmlTable.ReadFile(TextOf(page.Bytes, Of(page)), css);
            }
            if (known is not { } table)
            {
                // An empty sheet stays one.
                continue;
            }
            cells += table.Cells.Count;
            formulas += table.Formulas;
            if (cells > NewBook.MostRepeated)
            {
                throw new FileOpenException(OpenProblem.TooLarge, "too many cells");
            }
            var import = new TextImport(_ => table, [Encoding.UTF8], culture);
            Csv.Fill(book, sheet, import, import.Guess);
        }
        Tell(book, formulas);
        return (book, null);
    }

    /// <summary>"cells_files/sheet001.htm" is the page at "file:///C:/D0643DF3/cells_files/sheet001.htm".</summary>
    private static bool Leads(string address, string location)
    {
        static string Plain(string s) => Uri.UnescapeDataString(s.Length > 2000 ? s[..2000] : s).Replace('\\', '/').ToLowerInvariant();
        var (to, at) = (Plain(address), Plain(location));
        while (to.StartsWith("./", StringComparison.Ordinal))
        {
            to = to[2..];
        }
        return to.Length > 0 && (at == to || at.EndsWith("/" + to, StringComparison.Ordinal));
    }

    /// <summary>The sheets a page of Excel names in its head; the source is null for one that stands in the page itself.</summary>
    internal static List<(string Name, string? Source)> SheetsOf(string html)
    {
        var all = new List<(string, string?)>();
        for (var at = 0; all.Count < 1000 && html.IndexOf("<x:ExcelWorksheet>", at, StringComparison.OrdinalIgnoreCase) is >= 0 and var from;)
        {
            var end = html.IndexOf("</x:ExcelWorksheet>", from, StringComparison.OrdinalIgnoreCase);
            if (end < 0)
            {
                break;
            }
            var one = html.Substring(from, Math.Min(end - from, 20_000));
            var name = SheetName().Match(one) is { Success: true } n ? Regex.Replace(WebUtility.HtmlDecode(n.Groups[1].Value), @"\s+", " ").Trim() : "";
            all.Add((name, SheetSource().Match(one) is { Success: true } s ? WebUtility.HtmlDecode(s.Groups[1].Value) : null));
            at = end;
        }
        return all;
    }

    [GeneratedRegex("<x:Name>([^<]*)</x:Name>", RegexOptions.IgnoreCase)]
    private static partial Regex SheetName();

    [GeneratedRegex("<x:WorksheetSource[^>]*?HRef\\s*=\\s*\"([^\"]*)\"", RegexOptions.IgnoreCase)]
    private static partial Regex SheetSource();

    // ---- Encodings ----

    /// <summary>Without the mark at the beginning, which is no letter.</summary>
    private static string TextOf(byte[] file, Encoding encoding) => encoding.GetString(file).TrimStart((char)0xFEFF);

    private static Encoding Page(int number)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(number);
    }

    [GeneratedRegex("<meta[^>]{0,300}?charset\\s*=\\s*[\"']?\\s*([A-Za-z0-9_:-]{2,40})|<\\?xml[^>]{0,200}?encoding\\s*=\\s*[\"']([A-Za-z0-9_:-]{2,40})", RegexOptions.IgnoreCase)]
    private static partial Regex Declared();

    /// <summary>The encoding with a name; null for one that is not known, or that cannot be meant.</summary>
    private static Encoding? Known(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return null;
        }
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        try
        {
            // Browsers read Latin 1 as the Windows page that has more signs, and so do pages mean it.
            return Encoding.GetEncoding(name) is var e && e.CodePage is 28591 or 20127 ? Encoding.GetEncoding(1252) : e.CodePage is 65000 ? null : e;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>By the mark at the beginning, by what the page says of itself, or by what the letters look like.</summary>
    internal static Encoding EncodingOf(byte[] file, CultureInfo culture)
    {
        if (file.AsSpan().StartsWith<byte>([0xEF, 0xBB, 0xBF]) || file.AsSpan().StartsWith<byte>([0xFF, 0xFE]) || file.AsSpan().StartsWith<byte>([0xFE, 0xFF]))
        {
            return Csv.Decode(file[..Math.Min(file.Length, 4)], culture).Encoding;
        }
        var guess = Csv.Decode(file, culture).Encoding;
        var said = Declared().Match(Encoding.Latin1.GetString(file, 0, Math.Min(file.Length, 8000))) is { Success: true } m ? Known(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value) : null;
        // A page may say one thing and be another: what is no UTF-8 is none, and nobody reads single bytes as UTF-16.
        return said is null || said.CodePage is 1200 or 1201 || said.CodePage == 65001 && guess.CodePage != 65001 ? guess : said;
    }
}
