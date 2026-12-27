// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Matrix.Common.Files;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Files;

/// <summary>A note that is always shown on the sheet, and the place of its box; the offsets are pixels.</summary>
public sealed record ShownNote(Note Note, CellPos From, (double X, double Y) FromOffset, CellPos To, (double X, double Y) ToOffset);

/// <summary>A picture in a header or footer; its size in points.</summary>
public sealed record HeaderPicture(byte[] Image, double Width, double Height);

/// <summary>What only paper needs to know of a sheet's old drawings: the boxes of notes that are always shown, and the pictures of the header.</summary>
public static class PaperParts
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(2);

    public static IReadOnlyList<ShownNote> NotesOf(Sheet sheet)
    {
        var found = new List<ShownNote>();
        if (sheet.Notes.IsEmpty || Text(sheet, "legacyDrawing") is not var (_, _, vml))
        {
            return found;
        }
        foreach (var (at, shape) in Vml.NoteShapes(vml))
        {
            if (sheet.Notes.At(at.Row, at.Col) is { } note && Regex.IsMatch(shape, @"<x:Visible\s*/?>(?!\s*False)", RegexOptions.IgnoreCase, Patience)
                && Regex.Match(shape, "<x:Anchor>([^<]*)</x:Anchor>", RegexOptions.None, Patience) is { Success: true } anchor
                && anchor.Groups[1].Value.Split(',').Select(x => int.TryParse(x, NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite, CultureInfo.InvariantCulture, out var v) ? Math.Min(v, 100_000_000) : -1).ToArray() is { Length: 8 } n && n.All(v => v >= 0)
                && n[0] < A1.MaxCols && n[4] < A1.MaxCols && n[2] < A1.MaxRows && n[6] < A1.MaxRows)
            {
                found.Add(new ShownNote(note, new CellPos(n[2], n[0]), (n[1], n[3]), new CellPos(n[6], n[4]), (n[5], n[7])));
            }
        }
        return found;
    }

    /// <summary>By their places: "LH" is the left one of the header, "CFFIRST" the middle one of the footer of the first page.</summary>
    public static IReadOnlyDictionary<string, HeaderPicture> PicturesOf(Sheet sheet)
    {
        var found = new Dictionary<string, HeaderPicture>(StringComparer.Ordinal);
        if (Text(sheet, "legacyDrawingHF") is not var (package, part, vml))
        {
            return found;
        }
        foreach (var shape in Vml.Shapes(vml))
        {
            if (Regex.Match(shape, @"\bid\s*=\s*[""']([LCR][HF](?:EVEN|FIRST)?)[""']", RegexOptions.None, Patience) is { Success: true } id
                && Regex.Match(shape, @"<v:imagedata\b[^>]*\brelid\s*=\s*[""']([^""']+)", RegexOptions.None, Patience) is { Success: true } image
                && package.Rel(part, image.Groups[1].Value) is { External: false } rel && package.Bytes(rel.Target) is { Length: > 0 } bytes
                && Length(shape, "width") is { } w && Length(shape, "height") is { } h)
            {
                found.TryAdd(id.Groups[1].Value, new HeaderPicture(bytes, w, h));
            }
        }
        return found;
    }

    /// <summary>A length out of the style of a shape, in points.</summary>
    private static double? Length(string shape, string name)
    {
        if (Regex.Match(shape, @"[;""'\s]" + name + @"\s*:\s*(\d+(?:\.\d+)?)\s*(pt|in|px|cm|mm)?", RegexOptions.None, Patience) is not { Success: true } m)
        {
            return null;
        }
        var points = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * m.Groups[2].Value switch { "in" => 72, "cm" => 72 / 2.54, "mm" => 72 / 25.4, "pt" => 1, _ => 0.75 };
        return points is > 0 and < 5000 ? points : null;
    }

    private static (Common.Ooxml.OoxmlPackage Package, string Part, string Text)? Text(Sheet sheet, string element)
    {
        try
        {
            return sheet.Book.Package is { } package && sheet.Part is { } home && (string?)sheet.Element(element)?.Attribute(Sheet.RelNs + "id") is { } id
                && package.Rel(home, id) is { External: false } rel && package.Bytes(rel.Target) is { } bytes ? (package, rel.Target, Encoding.UTF8.GetString(bytes)) : null;
        }
        catch (FileOpenException)
        {
            return null;
        }
    }
}
