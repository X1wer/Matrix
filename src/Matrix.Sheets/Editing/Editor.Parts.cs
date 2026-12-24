// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Xml.Linq;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Editing;

/// <summary>
/// Notes and pictures live in parts of their own beside the sheet. They are not modelled a second time: an edit changes a
/// copy of the file's parts and puts it in place of the old one, which is all that undoing needs.
/// </summary>
public sealed partial class Editor
{
    private const string Office = OoxmlPackage.OfficeRel + "/";

    /// <summary>The part of a sheet; a sheet (or workbook) that has never been in a file gets one now, and it is filled when saving.</summary>
    private string HomePart(Sheet sheet)
    {
        if (Book.Package is null)
        {
            Book.SetPackage(XlsxWriter.NewPackage());
        }
        if (sheet.Part is { } known && Book.Package!.Has(known))
        {
            return known;
        }
        var package = Book.Package!.Clone();
        var part = package.FreeName("xl/worksheets/sheet{0}.xml");
        package.Set(part, [], XlsxWriter.SheetType);
        package.AddRel(package.MainPart!, Office + "worksheet", part);
        Book.SetPackage(package);
        Book.SetPart(sheet, part);
        return part;
    }

    /// <summary>Cuts a relationship and takes out the parts that nothing else leads to.</summary>
    private static void Unlink(OoxmlPackage package, string part, string id)
    {
        var before = package.Reachable();
        package.RemoveRel(part, id);
        var after = package.Reachable();
        foreach (var gone in before.Where(p => !after.Contains(p)))
        {
            package.Remove(gone);
        }
    }

    /// <summary>Takes out the relationships a piece of XML used, unless something that stays uses them, too.</summary>
    private static void UnlinkUnused(OoxmlPackage package, string part, XElement gone, XElement stays)
    {
        static IEnumerable<string> Ids(XElement e) => e.DescendantsAndSelf().Attributes().Where(a => a.Name.Namespace == Sheet.RelNs).Select(a => a.Value);
        var used = Ids(stays).ToHashSet();
        foreach (var id in Ids(gone).Distinct().Where(id => !used.Contains(id)).ToList())
        {
            Unlink(package, part, id);
        }
    }
}
