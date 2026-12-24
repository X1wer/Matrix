// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Xml.Linq;
using Matrix.Common.Ooxml;

namespace Matrix.Sheets.Model;

/// <summary>A link on cells: to an address outside, to a place in the workbook, or both (a place in another file).</summary>
public sealed record Link(Area Area, string? Address, string? Place, string? Tip)
{
    /// <summary>The whole target, as it can be shown.</summary>
    public string Target => Address is null ? Place ?? "" : Place is null ? Address : Address + "#" + Place;
}

/// <summary>The links of a sheet, as its XML and its relationships tell them.</summary>
public sealed class SheetLinks
{
    private readonly Dictionary<long, Link> _cells = [];
    private readonly List<Link> _areas = [];

    internal SheetLinks(Sheet sheet)
    {
        (Xml, Package) = (sheet.Xml, sheet.Book.Package);
        foreach (var e in sheet.Element("hyperlinks")?.Elements().Where(e => e.Name.LocalName == "hyperlink") ?? [])
        {
            if (!A1.TryRange((string?)e.Attribute("ref") ?? "", out var area))
            {
                continue;
            }
            var id = (string?)e.Attribute(Sheet.RelNs + "id");
            var rel = id is not null && sheet.Part is { } part ? Package?.Rel(part, id) : null;
            var place = (string?)e.Attribute("location");
            if (rel is null && place is null)
            {
                continue;
            }
            // A target that is a part of the file would be no address at all; such a link leads nowhere.
            var link = new Link(area, rel is null ? null : rel.External ? rel.Target : "", place is { Length: > 0 } ? place : null, (string?)e.Attribute("tooltip"));
            if (area.IsSingle)
            {
                _cells[Sheet.Key(area.Row1, area.Col1)] = link;
            }
            else
            {
                _areas.Add(link);
            }
        }
    }

    internal XElement Xml { get; }

    internal OoxmlPackage? Package { get; }

    public bool IsEmpty => _cells.Count == 0 && _areas.Count == 0;

    public IEnumerable<Link> All => _cells.OrderBy(c => c.Key).Select(c => c.Value).Concat(_areas);

    public Link? At(int row, int col) => _cells.GetValueOrDefault(Sheet.Key(row, col)) ?? (_areas.Count == 0 ? null : _areas.Find(l => l.Area.Contains(row, col)));
}
