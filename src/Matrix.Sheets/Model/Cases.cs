// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Matrix.Sheets.Formats;

namespace Matrix.Sheets.Model;

/// <summary>One cell of a case, and what it holds in it.</summary>
/// <param name="At">The cell.</param>
/// <param name="Text">The value as the file has it: the way it would be typed on the computer it was saved on.</param>
public sealed record CaseCell(CellPos At, string Text)
{
    /// <summary>It would be a formula, and a case never brings one into a sheet.</summary>
    public bool IsFormula => Text.StartsWith('=');
}

/// <summary>Values for some cells, kept under a name ("scenario" in Excel).</summary>
public sealed record Case(string Name, IReadOnlyList<CaseCell> Cells, string Comment)
{
    public bool IsLocked { get; init; } = true;

    public bool IsHidden { get; init; }

    internal XElement? Xml { get; init; }
}

/// <summary>
/// The cases of a sheet. They live in its XML (<c>scenarios</c>), where Excel has them as well; the element also tells the cells somebody wants to see for each of them (<c>sqref</c>).
/// </summary>
public sealed partial class SheetCases
{
    /// <summary>As many cells a case may have in Excel.</summary>
    public const int MostCells = 32;

    /// <summary>More than these nobody goes through, whatever a file says.</summary>
    public const int MostCases = 1000;

    public const int MostLetters = 255;

    /// <summary>The names of the case that keeps what stood in the cells before the first one was shown, in both languages.</summary>
    public static readonly string[] Originals = ["Eredeti számok", "Original numbers"];

    private readonly Sheet _sheet;

    internal SheetCases(Sheet sheet)
    {
        _sheet = sheet;
        Xml = sheet.Xml;
        var all = sheet.Element("scenarios");
        All = [.. (all?.Elements().Where(e => e.Name.LocalName == "scenario") ?? []).Take(MostCases).Select(Read).Where(c => c.Name.Length > 0 && c.Cells.Count > 0)];
        Results = [.. A1.Ranges((string?)all?.Attribute("sqref")).Take(100).Where(a => a.Count <= 100).SelectMany(a => from r in Enumerable.Range(a.Row1, a.Rows) from c in Enumerable.Range(a.Col1, a.Cols) select new CellPos(r, c)).Take(100)];
    }

    internal XElement Xml { get; }

    public IReadOnlyList<Case> All { get; }

    /// <summary>The results somebody has chosen to be compared.</summary>
    public IReadOnlyList<CellPos> Results { get; }

    /// <summary>Names are the same whatever their capitals.</summary>
    public Case? Named(string name) => All.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>The case that keeps the numbers from before.</summary>
    public Case? Original => All.FirstOrDefault(c => Originals.Contains(c.Name, StringComparer.OrdinalIgnoreCase));

    private static Case Read(XElement e) => new((string?)e.Attribute("name") ?? "",
        [.. e.Elements().Where(c => c.Name.LocalName == "inputCells" && !Sheet.Flag(c, "deleted", false) && A1.TryCell((string?)c.Attribute("r") ?? "", out _, out _)).Take(MostCells)
            .Select(c => new CaseCell(A1.TryCell((string)c.Attribute("r")!, out var row, out var col) ? new CellPos(row, col) : default, (string?)c.Attribute("val") ?? ""))],
        (string?)e.Attribute("comment") ?? "")
    {
        IsLocked = Sheet.Flag(e, "locked", false),
        IsHidden = Sheet.Flag(e, "hidden", false),
        Xml = e,
    };

    [GeneratedRegex(@"^\s*[+-]?\d+(?:[.,]\d+)?(?:[eE][+-]?\d+)?\s*$")]
    private static partial Regex Plain();

    /// <summary>
    /// What a case puts into a cell. Excel writes numbers with the sign for decimals its computer has, without a word about it, and takes them for texts on another one; here both signs are understood, as
    /// there never is one for thousands.
    /// </summary>
    public CellValue ValueOf(CaseCell cell)
    {
        var text = cell.Text;
        if (text.Length == 0)
        {
            return CellValue.Empty;
        }
        var book = _sheet.Book;
        if (NumberFormat.For(book.Styles[_sheet.StyleAt(cell.At.Row, cell.At.Col)].Format).IsText)
        {
            // The sign in front that keeps "=abc" from being a formula is no part of it here either.
            return text[0] == '\'' ? text[1..] : text;
        }
        if (Plain().IsMatch(text) && double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && double.IsFinite(n))
        {
            return n;
        }
        if (text.Trim().ToUpperInvariant() is "IGAZ" or "TRUE")
        {
            return true;
        }
        if (text.Trim().ToUpperInvariant() is "HAMIS" or "FALSE")
        {
            return false;
        }
        return text[0] == '\'' ? text[1..] : text[0] == '=' ? text : InputParser.Parse(text, book.Culture, book.Date1904).Value is { IsText: false, IsEmpty: false } v ? v : text;
    }

    /// <summary>The value for the file, as somebody would type it into Excel on this computer.</summary>
    internal static string TextOf(CellValue v, CultureInfo? region = null)
    {
        region ??= CultureInfo.CurrentCulture;
        return v.Kind switch
        {
            ValueKind.Empty => "",
            ValueKind.Number => v.Number.ToString("R", CultureInfo.InvariantCulture).Replace(".", region.NumberFormat.NumberDecimalSeparator is "," ? "," : ".", StringComparison.Ordinal),
            ValueKind.Bool => region.TwoLetterISOLanguageName == "hu" ? v.Bool ? "IGAZ" : "HAMIS" : v.Bool ? "TRUE" : "FALSE",
            ValueKind.Error => Errors.Name(v.Error),
            _ => v.Text,
        };
    }
}
