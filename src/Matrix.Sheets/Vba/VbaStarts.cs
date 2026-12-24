// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Matrix.Common.Files;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Vba;

/// <summary>What in the workbook names a macro: buttons and pictures on its sheets, and buttons it puts into the window of Excel.</summary>
internal static partial class VbaStarts
{
    /// <summary>A macro that is named somewhere: "Module1.Macro1" or "Macro1".</summary>
    /// <param name="Macro">Its name.</param>
    /// <param name="Kind">By what.</param>
    /// <param name="Sheet">The sheet it is on.</param>
    public sealed record Named(string Macro, VbaStartKind Kind, Sheet? Sheet);

    private const int MaxPart = 16 << 20;
    private const int Most = 2_000;

    // The old drawings are not always proper XML.
    [GeneratedRegex("<x:FmlaMacro>([^<]{1,300})</x:FmlaMacro>", RegexOptions.CultureInvariant)]
    private static partial Regex InOldDrawing();

    public static List<Named> Of(Workbook book)
    {
        var found = new HashSet<Named>();
        if (book.Package is not { } package)
        {
            return [];
        }
        void Add(string? macro, VbaStartKind kind, Sheet? sheet)
        {
            if (found.Count < Most && NameOf(macro) is { } name)
            {
                found.Add(new Named(name, kind, sheet));
            }
        }
        IEnumerable<XElement> Elements(string part)
        {
            try
            {
                return package.Length(part) < MaxPart ? package.Xml(part)?.DescendantsAndSelf() ?? [] : [];
            }
            catch (FileOpenException)
            {
                return [];
            }
        }
        foreach (var sheet in book.Sheets)
        {
            foreach (var control in sheet.Xml.Descendants().Where(e => e.Name.LocalName == "controlPr"))
            {
                Add((string?)control.Attribute("macro"), VbaStartKind.Button, sheet);
            }
            foreach (var rel in sheet.Part is { } part ? package.Rels(part).Where(r => !r.External) : [])
            {
                if (rel.Kind == "drawing")
                {
                    foreach (var e in Elements(rel.Target))
                    {
                        Add((string?)e.Attribute("macro"), VbaStartKind.Button, sheet);
                    }
                }
                else if (rel.Kind == "vmlDrawing" && package.Length(rel.Target) < MaxPart && package.Bytes(rel.Target) is { } bytes)
                {
                    foreach (Match m in InOldDrawing().Matches(Encoding.UTF8.GetString(bytes)))
                    {
                        Add(System.Net.WebUtility.HtmlDecode(m.Groups[1].Value), VbaStartKind.Button, sheet);
                    }
                }
            }
        }
        // Buttons in the window of Excel, and what is called when they are put there.
        foreach (var rel in package.Rels("").Where(r => r.Kind == "extensibility" && !r.External))
        {
            foreach (var e in Elements(rel.Target))
            {
                // Excel asks for the names, pictures and states of the buttons as soon as it shows them ("getLabel", "getImage"): nobody has to press anything.
                foreach (var a in e.Attributes().Where(a => a.Name.LocalName is "onAction" or "onLoad" or "loadImage" || a.Name.LocalName.StartsWith("get", StringComparison.Ordinal)))
                {
                    Add(a.Value, a.Name.LocalName == "onAction" ? VbaStartKind.Ribbon : VbaStartKind.Opening, null);
                }
            }
        }
        return [.. found];
    }

    /// <summary>"[0]!Module1.Macro1" is the macro of this workbook; one with another number, or none, belongs elsewhere.</summary>
    internal static string? NameOf(string? macro)
    {
        if (string.IsNullOrWhiteSpace(macro) || macro.Length > 300)
        {
            return null;
        }
        var at = macro.LastIndexOf('!');
        if (at > 0 && macro[0] == '[' && !macro.StartsWith("[0]", StringComparison.Ordinal))
        {
            return null;
        }
        // Values can follow it: 'Macro1 "a", 5'.
        var name = macro[(at + 1)..].Trim().Trim('\'').Split(' ', '(')[0];
        return name.Length == 0 ? null : name;
    }
}
