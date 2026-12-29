// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Xml.Linq;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Editing;

public sealed partial class Editor
{
    /// <summary>The colour links have in new workbooks.</summary>
    private static readonly Rgb LinkColor = new(0x0563C1);

    /// <summary>Excel does not take more on one sheet.</summary>
    private const int MaxLinks = 65_530;

    /// <summary>The link of a cell: its own, or the one its formula makes (HYPERLINK).</summary>
    public Link? LinkAt(Sheet sheet, CellPos at)
    {
        at = Owner(sheet, at);
        if (sheet.Links.At(at.Row, at.Col) is { } own)
        {
            return own;
        }
        if (sheet.Cells.Get(at.Row, at.Col)?.Formula?.Tree is not CallNode { Name: "HYPERLINK", Args: [var address, ..] })
        {
            return null;
        }
        var eval = new Eval(Book, sheet, at.Row, at.Col);
        var value = eval.ToText(eval.One(eval.Run(address, false)));
        if (!value.IsText || value.Text.Trim() is not { Length: > 0 } text)
        {
            return null;
        }
        return text[0] == '#' ? new Link(Area.Of(at.Row, at.Col), null, text[1..], null) : new Link(Area.Of(at.Row, at.Col), text, null, null);
    }

    /// <summary>The place in the workbook a text names: "Sheet!B2", "B2", a name or a table. Null when there is none (any more).</summary>
    public (Sheet Sheet, Area Area)? FindPlace(string text, Sheet home)
    {
        text = text.Trim();
        var (sheet, rest) = (home, text);
        if (text.LastIndexOf('!') is > 0 and var mark)
        {
            if (Book.FindSheet(text[..mark].Trim('\'').Replace("''", "'")) is not { } other)
            {
                return null;
            }
            (sheet, rest) = (other, text[(mark + 1)..]);
        }
        if (A1.TryRange(rest.Replace("$", "").ToUpperInvariant(), out var area))
        {
            return (sheet, area);
        }
        if (Book.FindName(rest, sheet) is { Tree: AreaNode a } && a.At(0, 0) is { } named && (a.Sheet is null ? sheet : a.Sheet.Book is null ? Book.FindSheet(a.Sheet.Name) : null) is { } where)
        {
            return (where, named);
        }
        return Book.FindTable(rest) is { } table ? (table.Sheet, table.DataArea) : null;
    }

    /// <summary>How a link names a place: always with its sheet.</summary>
    public static string PlaceText(Sheet sheet, Area area) => Printer.SheetPrefix(new SheetSpec(sheet.Name)) + A1.Range(area);

    /// <summary>Makes a cell a link to an address outside.</summary>
    public void SetLink(Sheet sheet, CellPos at, LinkTarget target, string? text = null) => PutLink(sheet, at, target.Address, null, text, target.IsMail ? Uri.UnescapeDataString(target.Host) : target.Address);

    /// <summary>Makes a cell a link to a place in the workbook.</summary>
    public void SetLink(Sheet sheet, CellPos at, string place, string? text = null)
    {
        if (FindPlace(place, sheet) is not { } there)
        {
            throw new EditRefusedException("refused.linkPlace", place.Trim());
        }
        // A name goes on meaning its cells wherever they move; a bare address gets the name of its sheet.
        place = place.Trim();
        PutLink(sheet, at, null, A1.TryRange(place[(place.LastIndexOf('!') + 1)..].Replace("$", "").ToUpperInvariant(), out _) ? PlaceText(there.Sheet, there.Area) : place, text, place);
    }

    /// <param name="sheet">The sheet.</param>
    /// <param name="at">The cell.</param>
    /// <param name="address">An address outside, or null.</param>
    /// <param name="place">A place in the workbook, or null.</param>
    /// <param name="text">What the cell shall show; null leaves it alone.</param>
    /// <param name="shown">What an empty cell gets.</param>
    private void PutLink(Sheet sheet, CellPos at, string? address, string? place, string? text, string shown)
    {
        CheckMay(sheet, Permissions.Links);
        at = Owner(sheet, at);
        using var note = Note(sheet, Area.Of(at.Row, at.Col), () => new LinkStep(address, place, text));
        CheckCells(sheet, Area.Of(at.Row, at.Col));
        var cell = sheet.Cells.Get(at.Row, at.Col);
        if (text is null && sheet.IsFreeAt(at.Row, at.Col) || text is { Length: 0 })
        {
            text = shown;
        }
        if (text?.Length > 32_767)
        {
            throw new EditRefusedException("refused.noteLong", 32_767);
        }
        var had = sheet.Links.At(at.Row, at.Col) is not null;
        Do(had ? "undo.link" : "undo.addLink", sheet, Area.Of(at.Row, at.Col), () =>
        {
            DropLinks(sheet, [Area.Of(at.Row, at.Col)]);
            PutLinks(sheet, [new Link(Area.Of(at.Row, at.Col), address, place, null)]);
            var style = sheet.StyleAt(at.Row, at.Col);
            var look = Book.Styles[style];
            if (!had && look is { Underline: Underline.None } && look.Color == Book.Styles[0].Color)
            {
                style = Book.Styles.With(style, new StyleChange { Color = LinkColor.Value, Underline = Underline.Single });
            }
            var changed = text is not null && (cell?.Formula is not null || cell is null || !cell.Constant.IsText || cell.Constant.Text != text);
            Book.Put(sheet, at.Row, at.Col, changed ? new Cell(text!, null, style) : (cell ?? new Cell(CellValue.Empty, null, style)).WithStyle(style));
        });
    }

    /// <summary>Takes the links off some cells; the texts stay, without the look of a link.</summary>
    public void DeleteLinks(Sheet sheet, IReadOnlyList<Area> areas)
    {
        CheckMay(sheet, Permissions.Links);
        using var note = Note(sheet, areas, () => new DeleteLinksStep());
        var gone = sheet.Links.All.Where(l => areas.Any(a => a.Overlaps(l.Area))).ToList();
        if (gone.Count == 0)
        {
            note?.Keep();
            return;
        }
        Do("undo.deleteLink", sheet, areas[0], () =>
        {
            DropLinks(sheet, areas);
            foreach (var (r, c, cell) in gone.SelectMany(l => sheet.Cells.In(l.Area)).ToList())
            {
                if (Book.Styles[cell.Style] is { Underline: Underline.Single } look && look.Color == LinkColor)
                {
                    Book.Put(sheet, r, c, cell.WithStyle(Book.Styles.With(cell.Style, new StyleChange { Color = -1, Underline = Underline.None })));
                }
            }
        });
    }

    /// <summary>Links that touch an area go; an address nothing uses any more does not stay in the file.</summary>
    private void DropLinks(Sheet sheet, IReadOnlyList<Area> areas)
    {
        if (sheet.Element("hyperlinks") is not { } links)
        {
            return;
        }
        var now = new XElement(links);
        var gone = new XElement("gone");
        foreach (var e in now.Elements().Where(e => A1.TryRange((string?)e.Attribute("ref") ?? "", out var a) && areas.Any(a.Overlaps)).ToList())
        {
            e.Remove();
            gone.Add(e);
        }
        if (!gone.HasElements)
        {
            return;
        }
        Book.SetXml(sheet, "hyperlinks", now.HasElements ? now : null);
        if (Book.Package is not null && sheet.Part is { } home)
        {
            var package = Book.Package.Clone();
            UnlinkUnused(package, home, gone, sheet.Xml);
            Book.SetPackage(package);
        }
    }

    private void PutLinks(Sheet sheet, IReadOnlyList<Link> links)
    {
        if (links.Count == 0)
        {
            return;
        }
        if (links.Count + sheet.Links.All.Count() > MaxLinks)
        {
            throw new EditRefusedException("refused.tooMany");
        }
        var now = sheet.Element("hyperlinks") is { } old ? new XElement(old) : new XElement(sheet.N + "hyperlinks");
        OoxmlPackage? package = null;
        foreach (var link in links)
        {
            var e = new XElement(sheet.N + "hyperlink", new XAttribute("ref", A1.Range(link.Area)));
            if (link.Address is { Length: > 0 } address)
            {
                var home = HomePart(sheet);
                package ??= Book.Package!.Clone();
                e.Add(new XAttribute(Sheet.RelNs + "id", package.Rels(home).FirstOrDefault(r => r.External && r.Kind == "hyperlink" && r.Target == address)?.Id ?? package.AddRel(home, Office + "hyperlink", address, true)));
            }
            if (link.Place is { } place)
            {
                e.Add(new XAttribute("location", place));
            }
            if (link.Tip is { } tip)
            {
                e.Add(new XAttribute("tooltip", tip));
            }
            now.Add(e);
        }
        if (package is not null)
        {
            Book.SetPackage(package);
        }
        Book.SetXml(sheet, "hyperlinks", now);
    }
}
