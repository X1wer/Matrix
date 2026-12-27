// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Files;

/// <summary>
/// The old drawing format in which Excel still keeps the boxes of notes. These parts are not always proper XML, so they
/// are handled as text, and whatever else is in them stays as it is.
/// </summary>
internal static class Vml
{
    public const string ContentType = "application/vnd.openxmlformats-officedocument.vmlDrawing";

    private const string ShapeType = "<v:shapetype id=\"_x0000_t202\" coordsize=\"21600,21600\" o:spt=\"202\" path=\"m,l,21600r21600,l21600,xe\"><v:stroke joinstyle=\"miter\"/><v:path gradientshapeok=\"t\" o:connecttype=\"rect\"/></v:shapetype>";

    /// <summary>A drawing with nothing in it; <paramref name="group"/> is the number its shapes are counted from in the workbook.</summary>
    public static string New(int group) =>
        "<xml xmlns:v=\"urn:schemas-microsoft-com:vml\" xmlns:o=\"urn:schemas-microsoft-com:office:office\" xmlns:x=\"urn:schemas-microsoft-com:office:excel\"><o:shapelayout v:ext=\"edit\"><o:idmap v:ext=\"edit\" data=\""
        + group.ToString(CultureInfo.InvariantCulture) + "\"/></o:shapelayout>" + ShapeType + "</xml>";

    /// <summary>The highest group number a drawing uses.</summary>
    public static int Group(string vml) => Regex.Matches(vml, @"<o:idmap\b[^>]*\bdata\s*=\s*[""']([\d,\s]+)[""']").SelectMany(m => m.Groups[1].Value.Split(',')).Select(s => int.TryParse(s.Trim(), out var n) ? n : 0).DefaultIfEmpty(0).Max();

    /// <summary>Where the shapes are: from "&lt;v:shape" to the next "&lt;/v:shape&gt;". Looked for by hand, because a pattern goes to the end of the file and back for each one that is not closed.</summary>
    private static IEnumerable<(int Begin, int End)> Places(string vml)
    {
        const string begin = "<v:shape", end = "</v:shape>";
        for (var at = 0; (at = vml.IndexOf(begin, at, StringComparison.Ordinal)) >= 0;)
        {
            var next = at + begin.Length;
            if (next < vml.Length && (char.IsLetterOrDigit(vml[next]) || vml[next] == '_'))
            {
                // "shapetype" is something else.
                at = next;
                continue;
            }
            if (vml.IndexOf(end, next, StringComparison.Ordinal) is not (>= 0 and var close))
            {
                yield break;
            }
            yield return (at, at = close + end.Length);
        }
    }

    public static IEnumerable<string> Shapes(string vml) => Places(vml).Select(p => vml[p.Begin..p.End]);

    public static bool HasShapes(string vml) => Places(vml).Any();

    private static CellPos? PlaceOf(string shape) =>
        shape.Contains("ObjectType=\"Note\"", StringComparison.Ordinal) && Regex.Match(shape, @"<x:Row>\s*(\d{1,7})\s*</x:Row>") is { Success: true } row && Regex.Match(shape, @"<x:Column>\s*(\d{1,7})\s*</x:Column>") is { Success: true } col
            ? new CellPos(int.Parse(row.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(col.Groups[1].Value, CultureInfo.InvariantCulture)) : null;

    /// <summary>The boxes of the notes by their cells, for putting copies elsewhere: a picture behind the text belongs to this drawing and stays.</summary>
    public static Dictionary<CellPos, string> NoteShapes(string vml)
    {
        var all = new Dictionary<CellPos, string>();
        foreach (var shape in Shapes(vml))
        {
            if (PlaceOf(shape) is { } at)
            {
                all.TryAdd(at, !shape.Contains("relid", StringComparison.OrdinalIgnoreCase) ? shape
                    : Regex.Replace(Regex.Replace(shape, @"<v:fill\b[^>]*\brelid\s*=[^>]*>(\s*</v:fill>)?", "<v:fill color2=\"#ffffe1\"/>", RegexOptions.IgnoreCase), @"<v:imagedata\b[^>]*>(\s*</v:imagedata>)?", "", RegexOptions.IgnoreCase));
            }
        }
        return all;
    }

    public static string WithoutNotes(string vml, Func<CellPos, bool> which) => Changed(vml, shape => PlaceOf(shape) is { } p && which(p) ? "" : shape);

    private static string Changed(string vml, Func<string, string> change)
    {
        var all = new StringBuilder(vml.Length);
        var at = 0;
        foreach (var (begin, end) in Places(vml))
        {
            all.Append(vml, at, begin - at).Append(change(vml[begin..end]));
            at = end;
        }
        return all.Append(vml, at, vml.Length - at).ToString();
    }

    /// <summary>Puts the boxes of notes in, each a copy of another one or a new, hidden one beside its cell with room for the text.</summary>
    public static string WithNotes(string vml, IReadOnlyList<(CellPos At, string Text, string? Like)> notes)
    {
        // The drawing is looked through only once: a note may be pasted on thousands of cells.
        var id = Regex.Matches(vml, @"\bid\s*=\s*[""']_x0000_s(\d{1,9})[""']").Select(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).DefaultIfEmpty(Math.Max(1, Group(vml)) * 1024).Max();
        var shapes = new StringBuilder();
        foreach (var (at, text, like) in notes)
        {
            shapes.Append(Shape(++id, at, text, like));
        }
        var end = vml.LastIndexOf("</xml>", StringComparison.OrdinalIgnoreCase);
        if (end < 0)
        {
            return New(Math.Max(1, id / 1024)).Replace("</xml>", shapes + "</xml>");
        }
        return vml[..end] + (vml.Contains("id=\"_x0000_t202\"", StringComparison.Ordinal) ? "" : ShapeType) + shapes + vml[end..];
    }

    private static string Shape(int id, CellPos at, string text, string? like)
    {
        // Beside the cell, or before it at the edge of the sheet; about 22 letters fit in a line.
        var lines = text.Split('\n').Sum(l => 1 + l.Length / 22);
        var left = at.Col + 4 < A1.MaxCols ? at.Col + 1 : Math.Max(0, at.Col - 3);
        var top = Math.Min(Math.Max(0, at.Row - 1), A1.MaxRows - 6);
        int[] anchor = [left, 15, top, 10, left + 2, 31, Math.Min(A1.MaxRows - 1, top + Math.Clamp(lines + 1, 4, 30)), 9];
        var shape = $"<v:shape id=\"_x0000_s{id}\" type=\"#_x0000_t202\" style=\"position:absolute;margin-left:60pt;margin-top:2pt;width:108pt;height:60pt;z-index:{id % 1024};visibility:hidden\" fillcolor=\"#ffffe1\" o:insetmode=\"auto\"><v:fill color2=\"#ffffe1\"/>"
            + "<v:shadow on=\"t\" color=\"black\" obscured=\"t\"/><v:path o:connecttype=\"none\"/><v:textbox style=\"mso-direction-alt:auto\"><div style=\"text-align:left\"></div></v:textbox>"
            + $"<x:ClientData ObjectType=\"Note\"><x:MoveWithCells/><x:SizeWithCells/><x:Anchor>{string.Join(", ", anchor)}</x:Anchor><x:AutoFill>False</x:AutoFill><x:Row>{at.Row}</x:Row><x:Column>{at.Col}</x:Column></x:ClientData></v:shape>";
        if (like is not null && PlaceOf(like) is { } old)
        {
            return Regex.Replace(Moved(like, old, at), @"(<v:shape\b[^>]*?\bid\s*=\s*[""'])[^""']*", m => m.Groups[1].Value + "_x0000_s" + id);
        }
        return shape;
    }

    /// <summary>The boxes of notes go where their cells have gone.</summary>
    public static string MoveNotes(string vml, Func<CellPos, CellPos> to) => Changed(vml, shape => PlaceOf(shape) is { } old && to(old) is var now && now != old ? Moved(shape, old, now) : shape);

    private static string Moved(string shape, CellPos old, CellPos now)
    {
        shape = Regex.Replace(shape, @"<x:Row>\s*\d+\s*</x:Row>", $"<x:Row>{now.Row}</x:Row>");
        shape = Regex.Replace(shape, @"<x:Column>\s*\d+\s*</x:Column>", $"<x:Column>{now.Col}</x:Column>");
        return Regex.Replace(shape, @"(<x:Anchor>)([^<]*)(</x:Anchor>)", m =>
        {
            // Left column, offset, top row, offset, right column, offset, bottom row, offset.
            var n = m.Groups[2].Value.Split(',').Select(x => int.TryParse(x.Trim(), out var v) ? v : 0).ToArray();
            if (n.Length != 8)
            {
                return m.Value;
            }
            foreach (var (i, by) in new[] { (0, now.Col - old.Col), (4, now.Col - old.Col), (2, now.Row - old.Row), (6, now.Row - old.Row) })
            {
                n[i] = Math.Max(0, n[i] + by);
            }
            return m.Groups[1].Value + string.Join(", ", n) + m.Groups[3].Value;
        });
    }
}
