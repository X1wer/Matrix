// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Editing;

/// <summary>
/// Changes the colouring rules of a sheet on a copy of its XML; <see cref="Save"/> puts the copy in place as one change.
/// An older rule and its newer description (see <see cref="FormatRule"/>) stand at two places with the same areas, so
/// whatever happens to areas is done to both in the same way.
/// </summary>
internal sealed class RuleEdit
{
    private readonly Workbook book;
    private readonly Sheet sheet;
    private readonly XElement _xml;
    private bool _changed;
    private bool _renumber;

    /// <summary>The rules that belong to pivot tables, with the numbers by which these know them.</summary>
    private readonly List<(XElement Rule, int Number)> _ofPivots;

    public RuleEdit(Workbook book, Sheet sheet)
    {
        (this.book, this.sheet, _xml) = (book, sheet, new XElement(sheet.Xml));
        _ofPivots = sheet.Pivots.IsEmpty ? [] : [.. Pivots.PivotColours.RulesOf(_xml, book.Styles).Select(r => (r.Xml, r.Priority))];
    }

    /// <summary>Whether any rule of a sheet covers a part of an area.</summary>
    public static bool Concerns(XElement xml, Area area) => FormatRule.Containers(xml).Any(c => FormatRule.AreasOf(c).Exists(a => a.Overlaps(area)));

    public void Save()
    {
        if (!_changed)
        {
            return;
        }
        if (_renumber)
        {
            Number(FormatRule.Read(_xml, book.Styles));
        }
        Renew();
        foreach (var c in FormatRule.Containers(_xml).Where(c => !c.Elements(c.Name.Namespace + "cfRule").Any()).ToList())
        {
            c.Remove();
        }
        if (FormatRule.NewerPart(_xml) is { HasElements: false, Parent: { } ext })
        {
            var list = ext.Parent!;
            ext.Remove();
            if (!list.HasElements)
            {
                list.Remove();
            }
        }
        book.SetXml(sheet, _xml);
        TellPivots();
    }

    // ---- Rules of pivot tables ----

    /// <summary>A pivot table knows its rules by their numbers: when these change, so does what it says of them.</summary>
    private void TellPivots()
    {
        var now = _ofPivots.Select(p => (p.Number, Now: p.Rule.Parent?.Parent is null || !Pivots.PivotSetup.Flag(p.Rule.Parent, "pivot", false) ? null : (int?)p.Rule.Attribute("priority"))).Where(p => p.Now != p.Number).ToList();
        if (now.Count == 0)
        {
            return;
        }
        var numbers = now.GroupBy(p => p.Number).ToDictionary(g => g.Key, g => g.First().Now);
        var package = book.Package!.Clone();
        var any = false;
        foreach (var table in sheet.Pivots.All)
        {
            var xml = new XElement(table.Xml);
            var formats = xml.Elements().Where(e => e.Name.LocalName == "conditionalFormats").Elements().ToList();
            var own = formats.Where(f => Pivots.PivotSetup.Number(f, "priority") is { } n && numbers.ContainsKey(n)).ToList();
            foreach (var f in own)
            {
                var list = f.Parent!;
                if (numbers[Pivots.PivotSetup.Number(f, "priority")!.Value] is { } number)
                {
                    f.SetAttributeValue("priority", number);
                    continue;
                }
                f.Remove();
                list.SetAttributeValue("count", list.Elements().Count());
                if (!list.HasElements)
                {
                    list.Remove();
                }
            }
            if (own.Count > 0)
            {
                package.Set(table.Part, xml);
                any = true;
            }
        }
        if (any)
        {
            book.SetPackage(package);
        }
    }

    /// <summary>Other cells for a rule of a pivot table; without any it goes.</summary>
    public void SetPivotAreas(int number, List<Area> areas)
    {
        foreach (var rule in Pivots.PivotColours.RulesOf(_xml, book.Styles).Where(r => r.Priority == number))
        {
            foreach (var xml in new[] { rule.Xml, rule.Newer })
            {
                if (xml?.Parent is not { } container)
                {
                    continue;
                }
                if (container.Elements(xml.Name).Count() > 1)
                {
                    // Another rule for the same cells: from now on they may have different ones.
                    var alone = new XElement(container);
                    alone.Elements(xml.Name).Remove();
                    container.AddAfterSelf(alone);
                    xml.Remove();
                    alone.AddFirst(xml);
                    container = alone;
                }
                SetAreas(container, areas);
            }
        }
        // They belong to the definition that is written beside this: it knows already.
        _ofPivots.RemoveAll(p => p.Number == number);
    }

    /// <summary>What was coloured for a pivot table is coloured for the cells from now on, or not at all.</summary>
    public void ForgetPivot(IEnumerable<int> numbers, bool keep)
    {
        var all = numbers.ToHashSet();
        foreach (var rule in Pivots.PivotColours.RulesOf(_xml, book.Styles).Where(r => all.Contains(r.Priority)).ToList())
        {
            foreach (var container in new[] { rule.Xml.Parent, rule.Newer?.Parent }.OfType<XElement>())
            {
                _changed = true;
                if (keep)
                {
                    container.SetAttributeValue("pivot", null);
                }
                else
                {
                    SetAreas(container, []);
                }
            }
        }
        _ofPivots.Clear();
    }

    // ---- Whole rules; "index" is a rule's place in SheetRules.All ----

    private static void Number(IEnumerable<FormatRule> order)
    {
        var n = 0;
        foreach (var r in order)
        {
            r.Xml.SetAttributeValue("priority", ++n);
        }
    }

    public void Remove(int index)
    {
        var rule = FormatRule.Read(_xml, book.Styles)[index];
        rule.Xml.Remove();
        rule.Newer?.Remove();
        _changed = true;
    }

    public void Move(int index, int to)
    {
        var rules = FormatRule.Read(_xml, book.Styles);
        var rule = rules[index];
        rules.RemoveAt(index);
        rules.Insert(Math.Clamp(to, 0, rules.Count), rule);
        Number(rules);
        _changed = true;
    }

    /// <summary>Adds a rule at a place in the order.</summary>
    public void Add(XElement rule, XElement? newer, IReadOnlyList<Area> areas, int index)
    {
        var places = string.Join(' ', areas.Select(A1.Range));
        rule.SetAttributeValue("priority", 0);
        Sheet.Insert(_xml, new XElement(sheet.N + "conditionalFormatting", new XAttribute("sqref", places), rule));
        if (newer is not null)
        {
            Newer().Add(new XElement(FormatRule.X14 + "conditionalFormatting", new XAttribute(XNamespace.Xmlns + "xm", FormatRule.Xm.NamespaceName), newer, new XElement(FormatRule.Xm + "sqref", places)));
        }
        _changed = true;
        // With the number 0 it is the first one; from there it goes to its place.
        Move(0, index);
    }

    private XElement Newer()
    {
        if (FormatRule.NewerPart(_xml) is { } there)
        {
            return there;
        }
        var part = new XElement(FormatRule.X14 + "conditionalFormattings");
        var list = _xml.Element(sheet.N + "extLst");
        if (list is null)
        {
            Sheet.Insert(_xml, list = new XElement(sheet.N + "extLst"));
        }
        // Excel wants its own extensions in a fixed order, in which this one is the first.
        list.AddFirst(new XElement(sheet.N + "ext", new XAttribute("uri", FormatRule.Extension), new XAttribute(XNamespace.Xmlns + "x14", FormatRule.X14.NamespaceName), part));
        return part;
    }

    /// <summary>
    /// Excel holds rules that look at other sheets in the newer form only, with their look inside. Returns whether there
    /// was a rule to be written that way.
    /// </summary>
    public bool Renew()
    {
        var found = false;
        foreach (var container in _xml.Elements(sheet.N + "conditionalFormatting").ToList())
        {
            foreach (var rule in container.Elements(sheet.N + "cfRule").ToList())
            {
                var formulas = rule.Elements(sheet.N + "formula").ToList();
                if (!formulas.Exists(f => Parser.TryParse(f.Value, FormulaSyntax.InFile, 0, 0, out var tree) && tree is not null && Rewriter.Any(tree, n => n is AreaNode { Sheet: not null })))
                {
                    continue;
                }
                XNamespace x = FormatRule.X14, xm = FormatRule.Xm;
                var look = int.TryParse((string?)rule.Attribute("dxfId"), out var id) ? book.Styles.LookXml(id) : null;
                rule.Remove();
                Newer().Add(new XElement(x + "conditionalFormatting", new XAttribute(XNamespace.Xmlns + "xm", xm.NamespaceName),
                    new XElement(x + "cfRule", rule.Attributes().Where(a => a.Name != "dxfId"), new XAttribute("id", NewId()), formulas.Select(f => new XElement(xm + "f", f.Value)), look is null ? null : new XElement(x + "dxf", look.Elements())),
                    new XElement(xm + "sqref", (string?)container.Attribute("sqref"))));
                _changed = found = true;
            }
        }
        return found;
    }

    // ---- Areas ----

    /// <summary>The cells of the area lose their rules.</summary>
    public void Clear(Area area)
    {
        foreach (var c in FormatRule.Containers(_xml).ToList())
        {
            var areas = FormatRule.AreasOf(c);
            if (areas.Exists(a => a.Overlaps(area)))
            {
                SetAreas(c, Join(areas.SelectMany(a => Without(a, area))));
            }
        }
    }

    /// <summary>What is left of an area when a part of it is taken out.</summary>
    internal static IEnumerable<Area> Without(Area a, Area hole)
    {
        if (a.Intersect(hole) is not { } x)
        {
            yield return a;
            yield break;
        }
        if (a.Row1 < x.Row1)
        {
            yield return a with { Row2 = x.Row1 - 1 };
        }
        if (a.Col1 < x.Col1)
        {
            yield return new Area(x.Row1, a.Col1, x.Row2, x.Col1 - 1);
        }
        if (a.Col2 > x.Col2)
        {
            yield return new Area(x.Row1, x.Col2 + 1, x.Row2, a.Col2);
        }
        if (a.Row2 > x.Row2)
        {
            yield return a with { Row1 = x.Row2 + 1 };
        }
    }

    /// <summary>What is left of areas when many others are taken out. There may be thousands of both.</summary>
    internal static List<Area> Without(IReadOnlyList<Area> areas, IReadOnlyList<Area> holes)
    {
        // From above downwards, so that a hole is only held against what is beside it.
        var (done, open, waiting) = (new List<Area>(), new List<Area>(), new Queue<Area>(areas.OrderBy(a => a.Row1)));
        foreach (var hole in holes.OrderBy(h => h.Row1))
        {
            WorkGuard.Tick();
            while (waiting.TryPeek(out var a) && a.Row1 <= hole.Row2)
            {
                open.Add(waiting.Dequeue());
            }
            var next = new List<Area>();
            foreach (var a in open)
            {
                if (a.Row2 < hole.Row1)
                {
                    done.Add(a);
                }
                else
                {
                    next.AddRange(Without(a, hole));
                }
            }
            open = next;
        }
        return [.. done, .. open, .. waiting];
    }

    /// <summary>Puts areas together that make up a larger one.</summary>
    internal static List<Area> Join(IEnumerable<Area> areas)
    {
        var list = areas.ToList();
        for (var before = int.MaxValue; list.Count > 1 && list.Count < before;)
        {
            before = list.Count;
            var next = new List<Area>();
            foreach (var a in list.OrderBy(a => a.Col1).ThenBy(a => a.Col2).ThenBy(a => a.Row1))
            {
                if (next.Count > 0 && next[^1] is var b && b.Col1 == a.Col1 && b.Col2 == a.Col2 && a.Row1 <= b.Row2 + 1)
                {
                    next[^1] = b.Union(a);
                }
                else
                {
                    next.Add(a);
                }
            }
            list = [];
            foreach (var a in next.OrderBy(a => a.Row1).ThenBy(a => a.Row2).ThenBy(a => a.Col1))
            {
                if (list.Count > 0 && list[^1] is var b && b.Row1 == a.Row1 && b.Row2 == a.Row2 && a.Col1 <= b.Col2 + 1)
                {
                    list[^1] = b.Union(a);
                }
                else
                {
                    list.Add(a);
                }
            }
        }
        return list;
    }

    private void SetAreas(XElement container, List<Area> areas)
    {
        _changed = true;
        if (areas.Count == 0)
        {
            container.Remove();
            return;
        }
        Rebase(container, FormatRule.OriginOf(FormatRule.AreasOf(container)), FormatRule.OriginOf(areas));
        SetPlaces(container, areas);
    }

    internal static void SetPlaces(XElement container, List<Area> areas)
    {
        var places = string.Join(' ', areas.Select(A1.Range));
        if (container.Element(FormatRule.Xm + "sqref") is { } e)
        {
            e.Value = places;
        }
        else
        {
            container.SetAttributeValue("sqref", places);
        }
    }

    // ---- Formulas ----

    /// <summary>The formulas of a colouring rule or of a check, wherever they stand in it.</summary>
    internal static IEnumerable<(string Text, Action<string> Set)> Formulas(XElement container)
    {
        foreach (var e in container.Descendants().ToList())
        {
            if (e.Name.LocalName is "formula" or "formula1" or "formula2" or "f" && !e.HasElements)
            {
                yield return (e.Value, text => e.Value = text);
            }
            else if (e.Name.LocalName == "cfvo" && (string?)e.Attribute("val") is { } val && !double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
            {
                yield return (val, text => e.SetAttributeValue("val", text));
            }
        }
    }

    /// <summary>Whether the formulas still have all of their cells on the sheet when written for another cell.</summary>
    internal static bool Fits(XElement container, CellPos from, CellPos to) => Formulas(container).All(f =>
        !Parser.TryParse(f.Text, FormulaSyntax.InFile, from.Row, from.Col, out var tree) || tree is null || !Rewriter.Any(tree, n => n is AreaNode a && a.At(from.Row, from.Col) is not null && a.At(to.Row, to.Col) is null));

    /// <summary>Writes the formulas for another first cell: for every cell they mean the same as before.</summary>
    internal static void Rebase(XElement container, CellPos from, CellPos to, Func<Node, Node>? change = null)
    {
        if (from == to && change is null)
        {
            return;
        }
        foreach (var (text, set) in Formulas(container))
        {
            if (Parser.TryParse(text, FormulaSyntax.InFile, from.Row, from.Col, out var tree) && tree is not null)
            {
                var now = change is null ? tree : change(tree);
                if (from != to || !ReferenceEquals(now, tree))
                {
                    set(Printer.Print(now, FormulaSyntax.InFile, to.Row, to.Col));
                }
            }
        }
    }

    // ---- Following copied and moved cells ----

    /// <summary>What the rules in a container say, whatever cells they are for.</summary>
    private static string Meaning(XElement container)
    {
        var copy = new XElement(container);
        // Far from the edges, so relative references can be written out.
        Rebase(copy, FormatRule.OriginOf(FormatRule.AreasOf(container)), new CellPos(A1.MaxRows / 2, A1.MaxCols / 2));
        return string.Concat(copy.Elements(copy.Name.Namespace + "cfRule").Select(r => r.ToString(SaveOptions.DisableFormatting)));
    }

    /// <summary>Gives cells the rules of others, in place of those they had.</summary>
    /// <param name="from">Where the others are, or were.</param>
    /// <param name="xml">That sheet as it was when they were copied.</param>
    /// <param name="source">The cells copied.</param>
    /// <param name="target">The cells that take the rules on.</param>
    /// <param name="map">Where the cells of a part of the source have got to.</param>
    /// <param name="change">What happens to the formulas; it gets the first of the cells a rule goes along with, and its new place.</param>
    public void Take(Sheet from, XElement xml, Area source, Area target, Func<Area, IEnumerable<Area>> map, Func<Node, CellPos, CellPos, Node>? change = null)
    {
        var given = FormatRule.Containers(xml).Select(c => (Container: c, Parts: FormatRule.AreasOf(c).Select(a => a.Intersect(source)).OfType<Area>().ToList())).Where(x => x.Parts.Count > 0).ToList();
        Clear(target);
        var ids = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // By what they say, worked out once: old files may hold thousands of them.
        var known = new Dictionary<(XName, string), XElement>();
        foreach (var c in from == sheet && given.Count > 0 ? FormatRule.Containers(_xml) : [])
        {
            known.TryAdd((c.Name, Meaning(c)), c);
        }
        foreach (var (container, parts) in given)
        {
            var areas = Join(parts.SelectMany(map));
            if (areas.Count == 0)
            {
                continue;
            }
            CellPos first = FormatRule.OriginOf(parts), now = FormatRule.OriginOf(areas);
            var copy = new XElement(container);
            Rebase(copy, FormatRule.OriginOf(FormatRule.AreasOf(container)), now, change is null ? null : tree => change(tree, first, now));
            SetPlaces(copy, areas);
            if (from == sheet && known.GetValueOrDefault((copy.Name, Meaning(copy))) is { } same)
            {
                // The rule is there already: it gets more cells.
                var there = FormatRule.AreasOf(same);
                var all = Join([.. there, .. areas]);
                if (Fits(same, FormatRule.OriginOf(there), FormatRule.OriginOf(all)))
                {
                    SetAreas(same, all);
                    continue;
                }
            }
            Bring(copy, from, ids);
            if (from == sheet && copy.Parent is not null)
            {
                known.TryAdd((copy.Name, Meaning(copy)), copy);
            }
        }
    }

    /// <summary>Adds a copied container; its rules get numbers of their own.</summary>
    private void Bring(XElement copy, Sheet from, Dictionary<string, string> ids)
    {
        foreach (var rule in copy.Elements(copy.Name.Namespace + "cfRule").ToList())
        {
            if (from.Book != book)
            {
                // Other sheets, names and tables mean nothing in another workbook.
                if (Formulas(rule).Any(f => !Parser.TryParse(f.Text, FormulaSyntax.InFile, 0, 0, out var tree) || Rewriter.Any(tree!, n => n is NameNode or TableNode or AreaNode { Sheet: not null })))
                {
                    rule.Remove();
                    continue;
                }
                if (int.TryParse((string?)rule.Attribute("dxfId"), out var look))
                {
                    rule.SetAttributeValue("dxfId", from.Book.Styles.Look(look) is { } change ? book.Styles.AddLook(change) : null);
                }
            }
            switch (FormatRule.IdOf(rule))
            {
                case XAttribute a:
                    a.Value = New(a.Value);
                    break;
                case XElement e:
                    e.Value = New(e.Value);
                    break;
            }
            if (from != sheet && int.TryParse((string?)rule.Attribute("priority"), out var priority))
            {
                // Behind the rules that are here already.
                rule.SetAttributeValue("priority", (int)Math.Min(int.MaxValue - 1, 1_000_000L + priority));
            }
        }
        if (copy.Name.Namespace == FormatRule.X14)
        {
            Newer().Add(copy);
        }
        else
        {
            copy.Attribute("pivot")?.Remove();
            Sheet.Insert(_xml, copy);
        }
        _changed = _renumber = true;

        string New(string id) => ids.TryGetValue(id, out var known) ? known : ids[id] = NewId();
    }

    internal static string NewId() => Guid.NewGuid().ToString("B").ToUpperInvariant();

    /// <summary>Repeats a part of a block all over an area; the repetitions are counted from a cell that may lie outside.</summary>
    /// <param name="part">The part, counted from the block's own first cell.</param>
    /// <param name="rows">The size of the block.</param>
    /// <param name="cols">The size of the block.</param>
    /// <param name="start">Where one of the repetitions begins.</param>
    /// <param name="area">What is filled.</param>
    public static IEnumerable<Area> Repeat(Area part, int rows, int cols, CellPos start, Area area)
    {
        foreach (var (r1, r2) in Lines(part.Row1, part.Row2, rows, start.Row, area.Row1, area.Row2))
        {
            foreach (var (c1, c2) in Lines(part.Col1, part.Col2, cols, start.Col, area.Col1, area.Col2))
            {
                yield return new Area(r1, c1, r2, c2);
            }
        }

        static IEnumerable<(int, int)> Lines(int p1, int p2, int size, int start, int from, int to)
        {
            if (p2 - p1 + 1 == size)
            {
                yield return (from, to);
                yield break;
            }
            for (var at = start + (int)Math.Floor((from - start) / (double)size) * size; at <= to; at += size)
            {
                int a = Math.Max(from, at + p1), b = Math.Min(to, at + p2);
                if (a <= b)
                {
                    yield return (a, b);
                }
            }
        }
    }
}
