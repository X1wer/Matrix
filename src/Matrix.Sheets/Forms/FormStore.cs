// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Xml.Linq;
using Matrix.Common.Forms;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Files;

namespace Matrix.Sheets.Forms;

/// <summary>The forms of the tables of a workbook, in a part of the file that other programs keep and leave alone.</summary>
internal static class FormStore
{
    /// <summary>More of them can only be meant badly.</summary>
    private const int Most = 1000;

    private static readonly XName Root = FormLayout.Ns + "forms";

    public static IReadOnlyList<FormLayout> Read(OoxmlPackage package, out string? part)
    {
        part = null;
        if (OwnPart.Find(package, Root) is not { } found)
        {
            return [];
        }
        part = found.Part;
        return [.. found.Root.Elements(FormLayout.Element).Take(Most).Select(FormLayout.FromXml).OfType<FormLayout>().DistinctBy(f => f.Table, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Writes a form in the place of the one that stands there for a table.</summary>
    /// <param name="package">The file.</param>
    /// <param name="table">The table as the file names it now.</param>
    /// <param name="form">The form; null when it is to go.</param>
    public static void Put(OoxmlPackage package, string? table, FormLayout? form)
    {
        var found = OwnPart.Find(package, Root);
        var root = found?.Root ?? new XElement(Root);
        bool Is(XElement e, string? name) => name is not null && string.Equals((string?)e.Attribute("table"), name, StringComparison.OrdinalIgnoreCase);
        var old = root.Elements(FormLayout.Element).FirstOrDefault(e => Is(e, table));
        if (form is not null)
        {
            // Left behind by a table that had this name once.
            root.Elements(FormLayout.Element).Where(e => e != old && Is(e, form.Table)).Remove();
        }
        if (form is null)
        {
            old?.Remove();
        }
        else if (old is not null)
        {
            old.ReplaceWith(form.ToXml(old));
        }
        else
        {
            root.Add(form.ToXml());
        }
        OwnPart.Put(package, found?.Part, root);
    }
}
