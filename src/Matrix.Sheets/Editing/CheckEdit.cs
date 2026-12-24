// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Xml.Linq;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Editing;

/// <summary>
/// Changes the checks of a sheet (what may be typed where) on a copy of its XML; <see cref="Save"/> puts the copy in
/// place as one change. A cell has one check at most, so whatever gets a new one loses the old one first.
/// </summary>
internal sealed class CheckEdit(Workbook book, Sheet sheet)
{
    private readonly XElement _xml = new(sheet.Xml);
    private bool _changed;

    /// <summary>Whether any check of a sheet covers a part of an area.</summary>
    public static bool Concerns(XElement xml, Area area) => CellCheck.Elements(xml).Any(c => CellCheck.AreasOf(c).Exists(a => a.Overlaps(area)));

    public void Save()
    {
        if (!_changed)
        {
            return;
        }
        Renew();
        if (_xml.Element(sheet.N + "dataValidations") is { } old)
        {
            Tidy(old);
        }
        if (CellCheck.NewerPart(_xml) is { } newer)
        {
            Tidy(newer);
            if (newer is { HasElements: false, Parent: { } ext } && ext.Parent is { } list)
            {
                ext.Remove();
                if (!list.HasElements)
                {
                    list.Remove();
                }
            }
        }
        book.SetXml(sheet, _xml);

        // An empty list of them would make the file wrong for Excel, and so would a wrong count.
        void Tidy(XElement list)
        {
            list.SetAttributeValue("count", list.Elements().Count());
            if (!list.HasElements && list.Name.Namespace == sheet.N)
            {
                list.Remove();
            }
        }
    }

    /// <summary>Takes a check out; "index" is its place in <see cref="SheetChecks.All"/>.</summary>
    public void Remove(int index)
    {
        CellCheck.Read(_xml)[index].Xml.Remove();
        _changed = true;
    }

    /// <summary>Gives cells a check, in place of those they had.</summary>
    public void Put(XElement check, IReadOnlyList<Area> areas)
    {
        foreach (var a in areas)
        {
            Clear(a);
        }
        RuleEdit.SetPlaces(check, RuleEdit.Join(areas));
        Older().Add(check);
        _changed = true;
    }

    /// <summary>The cells of the area lose their checks.</summary>
    public void Clear(Area area)
    {
        foreach (var c in CellCheck.Elements(_xml).ToList())
        {
            var areas = CellCheck.AreasOf(c);
            if (areas.Exists(a => a.Overlaps(area)))
            {
                SetAreas(c, RuleEdit.Join(areas.SelectMany(a => RuleEdit.Without(a, area))));
            }
        }
    }

    private void SetAreas(XElement check, List<Area> areas)
    {
        _changed = true;
        if (areas.Count == 0)
        {
            check.Remove();
            return;
        }
        RuleEdit.Rebase(check, FormatRule.OriginOf(CellCheck.AreasOf(check)), FormatRule.OriginOf(areas));
        RuleEdit.SetPlaces(check, areas);
    }

    private XElement Older()
    {
        if (_xml.Element(sheet.N + "dataValidations") is { } there)
        {
            return there;
        }
        var part = new XElement(sheet.N + "dataValidations", new XAttribute("count", 0));
        Sheet.Insert(_xml, part);
        return part;
    }

    private XElement Newer()
    {
        if (CellCheck.NewerPart(_xml) is { } there)
        {
            return there;
        }
        var part = new XElement(FormatRule.X14 + "dataValidations", new XAttribute(XNamespace.Xmlns + "xm", FormatRule.Xm.NamespaceName), new XAttribute("count", 0));
        var list = _xml.Element(sheet.N + "extLst");
        if (list is null)
        {
            Sheet.Insert(_xml, list = new XElement(sheet.N + "extLst"));
        }
        var ext = new XElement(sheet.N + "ext", new XAttribute("uri", CellCheck.Extension), new XAttribute(XNamespace.Xmlns + "x14", FormatRule.X14.NamespaceName), part);
        // Excel wants its own extensions in a fixed order: this one comes behind the colouring rules.
        if (FormatRule.NewerPart(_xml)?.Parent is { } rules)
        {
            rules.AddAfterSelf(ext);
        }
        else
        {
            list.AddFirst(ext);
        }
        return part;
    }

    /// <summary>
    /// Excel holds checks that look at other sheets in the newer form only. Returns whether there was a check to be
    /// written that way.
    /// </summary>
    public bool Renew()
    {
        var found = false;
        foreach (var check in _xml.Element(sheet.N + "dataValidations")?.Elements(sheet.N + "dataValidation").ToList() ?? [])
        {
            var formulas = check.Descendants().Where(e => e.Name.LocalName is "formula1" or "formula2").ToList();
            if (!formulas.Exists(f => Parser.TryParse(f.Value, FormulaSyntax.InFile, 0, 0, out var tree) && tree is not null && Rewriter.Any(tree, n => n is AreaNode { Sheet: not null })))
            {
                continue;
            }
            XNamespace x = FormatRule.X14, xm = FormatRule.Xm;
            check.Remove();
            Newer().Add(new XElement(x + "dataValidation", check.Attributes().Where(a => a.Name != "sqref" && !a.IsNamespaceDeclaration),
                formulas.Select(f => new XElement(x + f.Name.LocalName, new XElement(xm + "f", f.Value))),
                new XElement(xm + "sqref", (string?)check.Attribute("sqref"))));
            _changed = found = true;
        }
        return found;
    }

    // ---- Following copied and moved cells ----

    /// <summary>What a check says, whatever cells it is for.</summary>
    private static string Meaning(XElement check)
    {
        var copy = new XElement(check);
        // Far from the edges, so relative references can be written out.
        RuleEdit.Rebase(copy, FormatRule.OriginOf(CellCheck.AreasOf(check)), new CellPos(A1.MaxRows / 2, A1.MaxCols / 2));
        copy.Element(FormatRule.Xm + "sqref")?.Remove();
        return string.Join('\n', [.. copy.Attributes().Where(a => a.Name.LocalName is not ("sqref" or "uid") && !a.IsNamespaceDeclaration).Select(a => $"{a.Name.LocalName}={a.Value}").Order(StringComparer.Ordinal), .. copy.Elements().Select(e => $"{e.Name.LocalName}:{e.Value}")]);
    }

    /// <summary>Gives cells the checks of others, in place of those they had; see <see cref="RuleEdit.Take"/>.</summary>
    public void Take(Sheet from, XElement xml, Area source, Area target, Func<Area, IEnumerable<Area>> map, Func<Node, CellPos, CellPos, Node>? change = null)
    {
        var given = CellCheck.Elements(xml).Select(c => (Check: c, Parts: CellCheck.AreasOf(c).Select(a => a.Intersect(source)).OfType<Area>().ToList())).Where(x => x.Parts.Count > 0).ToList();
        Clear(target);
        // By what they say, worked out once.
        var known = new Dictionary<string, XElement>();
        foreach (var c in from == sheet && given.Count > 0 ? CellCheck.Elements(_xml) : [])
        {
            known.TryAdd(Meaning(c), c);
        }
        foreach (var (check, parts) in given)
        {
            var areas = RuleEdit.Join(parts.SelectMany(map));
            if (areas.Count == 0)
            {
                continue;
            }
            CellPos first = FormatRule.OriginOf(parts), now = FormatRule.OriginOf(areas);
            var copy = new XElement(check);
            RuleEdit.Rebase(copy, FormatRule.OriginOf(CellCheck.AreasOf(check)), now, change is null ? null : tree => change(tree, first, now));
            RuleEdit.SetPlaces(copy, areas);
            // Other sheets, names and tables mean nothing in another workbook.
            if (from.Book != book && RuleEdit.Formulas(copy).Any(f => !Parser.TryParse(f.Text, FormulaSyntax.InFile, 0, 0, out var tree) || Rewriter.Any(tree!, n => n is NameNode or TableNode or AreaNode { Sheet: not null })))
            {
                continue;
            }
            var meaning = from == sheet ? Meaning(copy) : "";
            if (from == sheet && known.GetValueOrDefault(meaning) is { } same)
            {
                // The check is there already: it gets more cells.
                var there = CellCheck.AreasOf(same);
                var all = RuleEdit.Join([.. there, .. areas]);
                if (RuleEdit.Fits(same, FormatRule.OriginOf(there), FormatRule.OriginOf(all)))
                {
                    SetAreas(same, all);
                    continue;
                }
            }
            // Identifiers must stay unique in the file.
            copy.Attributes().Where(a => a.Name.LocalName == "uid").Remove();
            (copy.Name.Namespace == FormatRule.X14 ? Newer() : Older()).Add(copy);
            known.TryAdd(meaning, copy);
            _changed = true;
        }
    }
}
