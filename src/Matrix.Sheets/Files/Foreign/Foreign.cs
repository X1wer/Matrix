// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Matrix.Common.Files;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Model;
using static Matrix.Sheets.Files.Binary.Make;

namespace Matrix.Sheets.Files.Foreign;

/// <summary>What the readers of other programs' files have in common.</summary>
internal static partial class Foreign
{
    /// <summary>Runs a reader; whatever a damaged file makes go wrong in it becomes a problem the window has a sentence for.</summary>
    public static Workbook Safely(Func<Workbook> read)
    {
        try
        {
            return read();
        }
        catch (Exception e) when (e is XmlException or InvalidDataException or FormatException or ArgumentException or OverflowException or IndexOutOfRangeException or InvalidOperationException or NotSupportedException or IOException)
        {
            throw new FileOpenException(e is IOException ? OpenProblem.TooLarge : OpenProblem.Damaged, e.Message, e);
        }
    }

    /// <summary>A reader for XML from anywhere: no document type, nothing fetched. Blank lines some programs write in front of it are passed over.</summary>
    public static XmlReader Reader(byte[] file)
    {
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
        var from = 0;
        while (from < file.Length && file[from] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n')
        {
            from++;
        }
        return OoxmlPackage.Reader(new MemoryStream(file, from, file.Length - from, writable: false));
    }

    /// <summary>Goes to the next element on the level the reader stands on; false at the end of it. The reader has to stand behind what was read last.</summary>
    public static bool Next(XmlReader r)
    {
        while (!r.EOF && r.NodeType is not (XmlNodeType.Element or XmlNodeType.EndElement))
        {
            r.Read();
        }
        return r.NodeType == XmlNodeType.Element;
    }

    /// <summary>Goes into the element the reader stands on; false when there is nothing in it (then it is passed).</summary>
    public static bool Enter(XmlReader r)
    {
        var isEmpty = r.IsEmptyElement;
        r.Read();
        return !isEmpty;
    }

    /// <summary>Goes out of the element whose end the reader stands at.</summary>
    public static void Leave(XmlReader r)
    {
        if (r.NodeType == XmlNodeType.EndElement)
        {
            r.Read();
        }
    }

    // ---- Values ----

    public static double? Real(string? text) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : null;

    public static int? Whole(string? text) => Real(text) is { } v && Math.Abs(v) < 1e9 ? (int)v : null;

    /// <summary>"#1F497D"; -1 for "transparent" and "Automatic", null for what is no colour.</summary>
    public static int? Color(string? text) => text is null ? null : text.Trim() is var t && t.Length == 7 && t[0] == '#' && int.TryParse(t.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var rgb) ? rgb
        : t.Equals("transparent", StringComparison.OrdinalIgnoreCase) || t.Equals("Automatic", StringComparison.OrdinalIgnoreCase) ? -1 : HtmlTable.Color(t);

    [GeneratedRegex(@"^\s*(-?\d{1,5})-(\d{1,2})-(\d{1,2})(?:[T ](\d{1,2}):(\d{1,2})(?::(\d{1,2})(?:[.,](\d{1,9}))?)?)?\s*(?:Z|[+-]\d{2}:?\d{2})?\s*$")]
    private static partial Regex IsoDate();

    /// <summary>"2026-12-24T18:30:00" as the number of the day. A time by itself has a day before 1900.</summary>
    public static double? Day(string? text, bool from1904)
    {
        if (text is null || text.Length > 60 || IsoDate().Match(text) is not { Success: true } m)
        {
            return null;
        }
        int At(int i) => m.Groups[i].Success ? int.Parse(m.Groups[i].Value, CultureInfo.InvariantCulture) : 0;
        int y = At(1), mo = At(2), d = At(3), h = At(4), mi = At(5), s = At(6);
        if (y is < 1 or > 9999 || mo is < 1 or > 12 || d < 1 || d > DateTime.DaysInMonth(y, mo) || h > 24 || mi > 59 || s > 60)
        {
            return null;
        }
        var time = (((((h * 60.0) + mi) * 60) + s) + (m.Groups[7].Success ? double.Parse("0." + m.Groups[7].Value, CultureInfo.InvariantCulture) : 0)) / 86400;
        var day = Serial.From(new DateTime(y, mo, d)) - (from1904 ? Serial.Offset1904 : 0);
        return day < 0 ? y >= 1899 ? time : null : day + time;
    }

    /// <summary>The names of errors in a new file; null for what is none.</summary>
    public static string? Error(string? text) => text?.Trim() is { Length: > 2 and < 20 } t && t[0] == '#' && Errors.TryParse(t, out var code) && code != ErrorCode.Circular ? Errors.Name(code) : null;

    /// <summary>The width of a column in letters for one in points, at the size of letters a new workbook has.</summary>
    public static double Letters(double points) => Math.Floor(Math.Round(points * 96 / 72) * 256 / 7) / 256;

    /// <summary>An address the program would offer to open in the browser or the mail program, after a question. Everything else (files, other computers) is left out.</summary>
    public static bool IsWeb(string address) => address.Length <= 2000 && (address.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || address.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || address.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase));

    // ---- Looks written like those of web pages ----

    /// <summary>What a colouring rule changes, told the way of web pages: "font-weight:700;background:#C6EFCE".</summary>
    public static NewLook Styled(string css)
    {
        var look = new NewLook();
        foreach (var (name, value) in HtmlTable.Declarations(css.Length > 4000 ? css[..4000] : css))
        {
            var v = value.ToLowerInvariant();
            NewEdge? edge = name.StartsWith("border", StringComparison.Ordinal) ? HtmlTable.Line(v) is { } line ? new NewEdge(EdgeName(line.Style), line.Color?.Value) : new NewEdge("none", null) : null;
            look = name switch
            {
                "color" => look with { Font = look.Font with { Color = Color(v) is >= 0 and var c ? c : null } },
                "font-weight" => look with { Font = look.Font with { Bold = v == "bold" || Whole(v) >= 600 } },
                "font-style" => look with { Font = look.Font with { Italic = v is "italic" or "oblique" } },
                "text-decoration" => look with { Font = look.Font with { Underline = v.Contains("underline") ? "single" : null, Strike = v.Contains("line-through") ? true : null } },
                "text-underline-style" => look with { Font = look.Font with { Underline = v == "double" ? "double" : v == "none" ? null : "single" } },
                "text-line-through" => look with { Font = look.Font with { Strike = v != "none" } },
                "background" or "background-color" => look with { Fill = Color(v.Split(' ')[0]) is >= 0 and var g ? g : null },
                "border" => look with { Left = edge, Right = edge, Top = edge, Bottom = edge },
                "border-left" => look with { Left = edge },
                "border-right" => look with { Right = edge },
                "border-top" => look with { Top = edge },
                "border-bottom" => look with { Bottom = edge },
                _ => look,
            };
        }
        return look;
    }

    public static string EdgeName(LineStyle style) => style switch
    {
        LineStyle.Thin => "thin", LineStyle.Medium => "medium", LineStyle.Thick => "thick", LineStyle.Double => "double", LineStyle.Dashed => "dashed", LineStyle.Dotted => "dotted", LineStyle.Hair => "hair", LineStyle.MediumDashed => "mediumDashed",
        LineStyle.DashDot => "dashDot", LineStyle.MediumDashDot => "mediumDashDot", LineStyle.DashDotDot => "dashDotDot", LineStyle.MediumDashDotDot => "mediumDashDotDot", LineStyle.None => "none", _ => "slantDashDot",
    };

    // ---- Rules, checks, filters ----

    /// <summary>
    /// A colouring rule that compares the cell with one or two values, or asks a formula (then the operator is null). In the files read here only the
    /// first rule that holds counts.
    /// </summary>
    public static XElement? Rule(NewBook book, string? comparison, string? first, string? second, NewLook look)
    {
        if (first is null || comparison is "between" or "notBetween" && second is null || book.Looks.Rule(look) is not { } number)
        {
            return null;
        }
        return E("cfRule", new XAttribute("type", comparison is null ? "expression" : "cellIs"), new XAttribute("dxfId", number), new XAttribute("priority", 1), new XAttribute("stopIfTrue", 1), comparison is null ? null : new XAttribute("operator", comparison),
            E("formula", first), comparison is "between" or "notBetween" ? E("formula", second!) : null);
    }

    /// <summary>What an input rule says besides its condition.</summary>
    internal sealed record CheckWords(bool TakesEmpty, bool HidesArrow, string? Style, bool ShowsPrompt, string? PromptTitle, string? Prompt, bool ShowsProblem, string? ProblemTitle, string? Problem);

    public static XElement? Check(IReadOnlyList<Area> cells, string type, string? comparison, string? first, string? second, CheckWords words)
    {
        if (cells.Count == 0 || type != "none" && first is null || comparison is "between" or "notBetween" && second is null)
        {
            return null;
        }
        // Excel takes no longer texts than these.
        static string? Cut(string? s, int most) => s is null || s.Length <= most ? s : s[..most];
        return E("dataValidation", type == "none" ? null : new XAttribute("type", type), words.Style is "warning" or "information" ? new XAttribute("errorStyle", words.Style) : null,
            type is "none" or "list" or "custom" || comparison is null or "between" ? null : new XAttribute("operator", comparison), On("allowBlank", words.TakesEmpty), On("showDropDown", words.HidesArrow && type == "list"),
            On("showInputMessage", words.ShowsPrompt), On("showErrorMessage", words.ShowsProblem), IfAny("errorTitle", Cut(words.ProblemTitle, 32)), IfAny("error", Cut(words.Problem, 255)), IfAny("promptTitle", Cut(words.PromptTitle, 32)), IfAny("prompt", Cut(words.Prompt, 255)),
            new XAttribute("sqref", Ranges(cells)), type == "none" ? null : E("formula1", first!), type != "none" && comparison is "between" or "notBetween" ? E("formula2", second!) : null);
    }

    /// <summary>The operator of a new file for a sign or a word; null for what is none.</summary>
    public static string? Comparison(string? sign) => sign switch
    {
        "=" or "Equal" or "Equals" => "equal", "!=" or "<>" or "NotEqual" or "DoesNotEqual" => "notEqual", "<" or "Less" or "LessThan" => "lessThan", "<=" or "LessOrEqual" or "LessThanOrEqual" => "lessThanOrEqual",
        ">" or "Greater" or "GreaterThan" => "greaterThan", ">=" or "GreaterOrEqual" or "GreaterThanOrEqual" => "greaterThanOrEqual", "Between" => "between", "NotBetween" => "notBetween", _ => null,
    };

    /// <summary>One or two conditions of a filter on a column.</summary>
    public static XElement Conditions(IReadOnlyList<(string Operator, string Value)> conditions, bool and) => E("customFilters", On("and", and && conditions.Count > 1),
        conditions.Take(2).Select(c => E("customFilter", c.Operator == "equal" ? null : new XAttribute("operator", c.Operator), new XAttribute("val", XText.Encode(c.Value)))));

    /// <summary>Lays a filter over a list; there is one on a sheet.</summary>
    public static void Filter(NewBook book, int sheet, Area list, IEnumerable<(int Column, XElement Condition)> conditions)
    {
        var target = book.Sheets[sheet];
        target.Filter = E("autoFilter", new XAttribute("ref", A1.Range(list)), conditions.Where(c => c.Column >= 0 && c.Column < list.Cols).DistinctBy(c => c.Column).OrderBy(c => c.Column).Select(c => E("filterColumn", new XAttribute("colId", c.Column), c.Condition)));
        book.Define("_xlnm._FilterDatabase", sheet, Formulas.Printer.SheetPrefix(new Formulas.SheetSpec(target.Name)) + A1.AbsRange(list), hidden: true);
    }

    // ---- Paper ----

    /// <summary>A piece of a header or footer that is a text: a sign that means something there is doubled.</summary>
    public static string Plain(string text) => text.Replace("&", "&&", StringComparison.Ordinal);

    public static XElement Margins(double left, double right, double top, double bottom, double header, double footer)
    {
        static XAttribute Margin(string name, double inches) => new(name, Number(Math.Round(double.IsFinite(inches) ? Math.Clamp(inches, 0, 48) : 0.75, 4)));
        return E("pageMargins", Margin("left", left), Margin("right", right), Margin("top", top), Margin("bottom", bottom), Margin("header", header), Margin("footer", footer));
    }

    /// <summary>The first picture kinds every program shows; other bytes are not taken for one, whatever they are called.</summary>
    public static (string Extension, string Type)? PictureKind(ReadOnlySpan<byte> bytes) => bytes.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]) ? ("png", "image/png") : bytes.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]) ? ("jpeg", "image/jpeg")
        : bytes.StartsWith("GIF8"u8) ? ("gif", "image/gif") : bytes.StartsWith("BM"u8) && bytes.Length > 26 ? ("bmp", "image/bmp") : null;
}
