// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Xml.Linq;
using Matrix.Common.Files;
using Matrix.Common.Ooxml;

namespace Matrix.Sheets.Files;

/// <summary>
/// What this program keeps in a file beyond a workbook stands in parts made for the data of other programs ("custom XML"):
/// Excel keeps such parts and does nothing with them. Each kind has a part of its own, known by its first element.
/// </summary>
internal static class OwnPart
{
    private const string PropsType = "application/vnd.openxmlformats-officedocument.customXmlProperties+xml";
    private const string Rel = OoxmlPackage.OfficeRel + "/";

    private static readonly XNamespace Ds = "http://schemas.openxmlformats.org/officeDocument/2006/customXml";

    /// <summary>The part and what is in it; null when the file has none.</summary>
    /// <param name="package">The file.</param>
    /// <param name="root">The name of its first element.</param>
    public static (string Part, XElement Root)? Find(OoxmlPackage package, XName root)
    {
        if (package.MainPart is not { } main)
        {
            return null;
        }
        foreach (var rel in package.Rels(main).Where(r => r is { Kind: "customXml", External: false }).Take(1000))
        {
            try
            {
                // Data of others may be large; only the name of its first element is looked at.
                using (var reader = package.Reader(rel.Target))
                {
                    if (reader is null || reader.MoveToContent() != System.Xml.XmlNodeType.Element || reader.NamespaceURI != root.NamespaceName || reader.LocalName != root.LocalName)
                    {
                        continue;
                    }
                }
                if (package.Xml(rel.Target) is { } xml)
                {
                    return (rel.Target, xml);
                }
            }
            catch (Exception e) when (e is System.Xml.XmlException or FileOpenException)
            {
                // Damaged data of someone else is no reason not to open or save the workbook.
            }
        }
        return null;
    }

    /// <summary>Writes the part, or makes one when there is none yet. With nothing in it the part goes.</summary>
    /// <param name="package">The file.</param>
    /// <param name="part">The part <see cref="Find"/> gave; null when it found none.</param>
    /// <param name="root">What gets into it.</param>
    public static void Put(OoxmlPackage package, string? part, XElement root)
    {
        if (!root.HasElements)
        {
            if (part is not null)
            {
                Remove(package, part);
            }
            return;
        }
        if (part is not null)
        {
            package.Set(part, root);
            return;
        }
        part = package.FreeName("customXml/item{0}.xml");
        package.SetDefaultType("xml", "application/xml");
        package.Set(part, root, "application/xml");
        var props = package.FreeName("customXml/itemProps{0}.xml");
        package.Set(props, new XElement(Ds + "datastoreItem", new XAttribute(XNamespace.Xmlns + "ds", Ds), new XAttribute(Ds + "itemID", Guid.NewGuid().ToString("B").ToUpperInvariant()),
            new XElement(Ds + "schemaRefs", new XElement(Ds + "schemaRef", new XAttribute(Ds + "uri", root.Name.NamespaceName)))), PropsType);
        package.AddRel(part, Rel + "customXmlProps", props);
        package.AddRel(package.MainPart!, Rel + "customXml", part);
    }

    private static void Remove(OoxmlPackage package, string part)
    {
        var props = package.Rels(part).Where(r => !r.External).Select(r => r.Target).ToList();
        foreach (var rel in package.Rels(package.MainPart!).Where(r => r.Kind == "customXml" && r.Target == part).ToList())
        {
            package.RemoveRel(package.MainPart!, rel.Id);
        }
        package.Remove(part);
        foreach (var p in props)
        {
            package.Remove(p);
        }
    }
}

/// <summary>What stands in such a part, read once. A package is never changed, only replaced by another one, which mostly has the same bytes in this part.</summary>
internal sealed class OwnData<T>(OwnData<T>.Reading read)
{
    public delegate IReadOnlyList<T> Reading(OoxmlPackage package, out string? part);

    private OoxmlPackage? _from;
    private string? _part;
    private object? _content;
    private IReadOnlyList<T> _all = [];

    public IReadOnlyList<T> In(OoxmlPackage? package)
    {
        if (ReferenceEquals(_from, package))
        {
            return _all;
        }
        if (package is null || _part is null || _content is null || !ReferenceEquals(package.Identity(_part), _content))
        {
            _part = null;
            _all = package is null ? [] : read(package, out _part);
            _content = _part is null ? null : package!.Identity(_part);
        }
        _from = package;
        return _all;
    }
}
