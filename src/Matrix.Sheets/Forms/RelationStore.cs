// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Xml.Linq;
using Matrix.Common.Forms;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Files;

namespace Matrix.Sheets.Forms;

/// <summary>How the tables of a workbook hang together, in a part of the file that other programs keep and leave alone.</summary>
internal static class RelationStore
{
    /// <summary>All of it as one thing; nothing when the file says nothing about it.</summary>
    public static IReadOnlyList<TableRelations> Read(OoxmlPackage package, out string? part)
    {
        part = null;
        if (OwnPart.Find(package, TableRelations.Element) is not { } found)
        {
            return [];
        }
        part = found.Part;
        return [TableRelations.FromXml(found.Root)];
    }

    public static void Put(OoxmlPackage package, TableRelations relations)
    {
        var found = OwnPart.Find(package, TableRelations.Element);
        OwnPart.Put(package, found?.Part, relations.ToXml(found?.Root ?? new XElement(TableRelations.Element)));
    }
}
