// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text;
using System.Xml.Linq;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Editing;

/// <summary>Moves links and comments from cell to cell when cells are sorted or moved.</summary>
internal sealed class NoteMover(Func<CellPos, CellPos> to)
{
    private CellPos? Moved(string? place) => A1.TryCell(place ?? "", out var r, out var c) && to(new CellPos(r, c)) is var now && now != new CellPos(r, c) ? now : null;

    /// <summary>The new place of a link, which may be over several cells: it goes along when all of them go the same way.</summary>
    private Area? Moved(Area area)
    {
        var first = to(area.TopLeft);
        int down = first.Row - area.Row1, right = first.Col - area.Col1;
        if (down == 0 && right == 0)
        {
            return null;
        }
        for (var r = area.Row1; r <= area.Row2; r++)
        {
            if (to(new CellPos(r, area.Col1)) != new CellPos(r + down, area.Col1 + right) || to(new CellPos(r, area.Col2)) != new CellPos(r + down, area.Col2 + right))
            {
                return null;
            }
        }
        return area.Move(down, right);
    }

    public XElement? Links(XElement links)
    {
        var copy = new XElement(links);
        var changed = false;
        foreach (var e in copy.Elements())
        {
            if (A1.TryRange((string?)e.Attribute("ref") ?? "", out var area) && Moved(area) is { } now)
            {
                e.SetAttributeValue("ref", A1.Range(now));
                changed = true;
            }
        }
        return changed ? copy : null;
    }

    public OoxmlPackage? Comments(OoxmlPackage package, string sheetPart)
    {
        OoxmlPackage? result = null;
        foreach (var rel in package.Rels(sheetPart).Where(r => !r.External && package.Has(r.Target)).ToList())
        {
            if (rel.Kind is "comments" or "threadedComment")
            {
                var xml = package.Xml(rel.Target);
                var changed = false;
                foreach (var e in xml?.Descendants().Where(x => x.Name.LocalName is "comment" or "threadedComment") ?? [])
                {
                    if (Moved((string?)e.Attribute("ref")) is { } now)
                    {
                        e.SetAttributeValue("ref", now.ToString());
                        changed = true;
                    }
                }
                if (changed)
                {
                    // The list of comments is kept in the order of the cells.
                    if (xml!.Elements().FirstOrDefault(e => e.Name.LocalName == "commentList") is { } list)
                    {
                        list.ReplaceNodes(list.Elements().OrderBy(e => A1.TryCell((string?)e.Attribute("ref") ?? "", out var r, out var c) ? Sheet.Key(r, c) : 0).ToList());
                    }
                    result ??= package.Clone();
                    result.Set(rel.Target, xml);
                }
            }
            else if (rel.Kind == "vmlDrawing")
            {
                var text = Encoding.UTF8.GetString(package.Bytes(rel.Target)!);
                var now = Vml.MoveNotes(text, to);
                if (now != text)
                {
                    result ??= package.Clone();
                    result.Set(rel.Target, Encoding.UTF8.GetBytes(now));
                }
            }
        }
        return result;
    }
}
