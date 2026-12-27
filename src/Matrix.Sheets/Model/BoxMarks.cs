// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;

namespace Matrix.Sheets.Model;

/// <summary>
/// Check boxes in cells, as Excel for Microsoft 365 has them since 2024. They are a format: the cell holds TRUE or FALSE, and an extension of its format names, by a number,
/// an entry in a part of its own ("featurePropertyBag"), which leads over two others to the word "Checkbox". Older versions of Excel keep all of that and show TRUE and FALSE.
/// </summary>
internal sealed class BoxMarks
{
    private const string Ext = "{C7286773-470A-42A8-94C5-96B5CB345126}", ListKey = "MappedFeaturePropertyBags", Mapper = "XFComplementsMapperExtRef";

    public const string Part = "xl/featurePropertyBag/featurePropertyBag.xml", Relationship = "http://schemas.microsoft.com/office/2022/11/relationships/FeaturePropertyBag", ContentType = "application/vnd.ms-excel.featurepropertybag+xml";

    public static readonly XNamespace Ns = "http://schemas.microsoft.com/office/spreadsheetml/2022/featurepropertybag";

    private readonly XElement? _bags;
    private readonly HashSet<int> _numbers = [];

    /// <summary>The number new boxes name.</summary>
    private readonly int _own;

    /// <summary>The part has to say what that number means.</summary>
    private readonly bool _isNew;

    public BoxMarks(XElement? bags)
    {
        _bags = bags?.Name == Ns + "FeaturePropertyBags" ? bags : null;
        var all = _bags?.Elements(Ns + "bag").ToList() ?? [];
        // Each points to another one by its place among them.
        XElement? At(string? place) => int.TryParse(place, NumberStyles.None, CultureInfo.InvariantCulture, out var i) && i < all.Count ? all[i] : null;
        static string? Under(XElement? bag, string key) => bag?.Elements(Ns + "bagId").FirstOrDefault(e => (string?)e.Attribute("k") == key)?.Value;
        var listed = List(_bags)?.Elements(Ns + "bagId").ToList() ?? [];
        for (var i = 0; i < listed.Count; i++)
        {
            if ((string?)At(Under(At(Under(At(listed[i].Value), "XFControls")), "CellControl"))?.Attribute("type") == "Checkbox")
            {
                _numbers.Add(i);
            }
        }
        _isNew = _numbers.Count == 0;
        _own = _isNew ? listed.Count : _numbers.Min();
        _numbers.Add(_own);
    }

    /// <summary>A format was made here that shows a box.</summary>
    public bool IsUsed { get; private set; }

    private static XElement? List(XElement? bags) => bags?.Elements(Ns + "bag").FirstOrDefault(b => (string?)b.Attribute("extRef") == Mapper)?.Elements(Ns + "a").FirstOrDefault(a => (string?)a.Attribute("k") == ListKey);

    private static XElement? Mark(XElement xf) => xf.Elements().FirstOrDefault(e => e.Name.LocalName == "extLst")?.Elements().FirstOrDefault(e => string.Equals((string?)e.Attribute("uri"), Ext, StringComparison.OrdinalIgnoreCase));

    public bool IsBox(XElement xf) => xf.HasElements && Mark(xf)?.Element(Ns + "xfComplement") is { } mark && int.TryParse((string?)mark.Attribute("i"), NumberStyles.None, CultureInfo.InvariantCulture, out var i) && _numbers.Contains(i) && (!_isNew || IsUsed || i != _own);

    public void Set(XElement xf, bool on)
    {
        var list = xf.Elements().FirstOrDefault(e => e.Name.LocalName == "extLst");
        Mark(xf)?.Remove();
        if (on)
        {
            IsUsed = true;
            if (list is null)
            {
                xf.Add(list = new XElement(xf.Name.Namespace + "extLst"));
            }
            list.Add(new XElement(xf.Name.Namespace + "ext", new XAttribute("uri", Ext), new XAttribute(XNamespace.Xmlns + "xfpb", Ns.NamespaceName), new XElement(Ns + "xfComplement", new XAttribute("i", _own))));
        }
        else if (list is { HasElements: false })
        {
            list.Remove();
        }
    }

    /// <summary>The part with an entry for boxes; null when it says that already, or when there are none.</summary>
    public XElement? ToWrite()
    {
        if (!_isNew || !IsUsed)
        {
            return null;
        }
        var bags = _bags is null ? new XElement(Ns + "FeaturePropertyBags") : new XElement(_bags);
        var at = bags.Elements(Ns + "bag").Count();
        static XElement Id(int place, string? key = null) => new(Ns + "bagId", key is null ? null : new XAttribute("k", key), place);
        var list = List(bags);
        // The others are numbered by their places, so nothing may come before them.
        bags.Add(new XElement(Ns + "bag", new XAttribute("type", "Checkbox")), new XElement(Ns + "bag", new XAttribute("type", "XFControls"), Id(at, "CellControl")), new XElement(Ns + "bag", new XAttribute("type", "XFComplement"), Id(at + 1, "XFControls")));
        if (list is null)
        {
            bags.Add(new XElement(Ns + "bag", new XAttribute("type", "XFComplements"), new XAttribute("extRef", Mapper), new XElement(Ns + "a", new XAttribute("k", ListKey), Id(at + 2))));
        }
        else
        {
            list.Add(Id(at + 2));
        }
        return bags;
    }
}
