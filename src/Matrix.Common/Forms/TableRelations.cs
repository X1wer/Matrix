// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;

namespace Matrix.Common.Forms;

/// <summary>
/// A column of a table, by names and by numbers: it is found again after either has changed in another program.
/// </summary>
/// <param name="Table">The name of the table.</param>
/// <param name="TableId">The number of the table; 0 when it has none.</param>
/// <param name="Column">The name of the column.</param>
/// <param name="ColumnId">The number of the column; 0 when it has none.</param>
public sealed record ColumnKey(string Table, int TableId, string Column, int ColumnId)
{
    /// <summary>The same column, whatever its numbers are.</summary>
    public bool Is(ColumnKey other) => string.Equals(Table, other.Table, StringComparison.OrdinalIgnoreCase) && string.Equals(Column, other.Column, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// One table refers to another: what stands in the column <paramref name="From"/> of an invoice is found in the column
/// <paramref name="To"/> of the customers, where each thing stands only once. One customer may have many invoices.
/// </summary>
public sealed record TableLink(ColumnKey From, ColumnKey To)
{
    /// <summary>What is referred to cannot be deleted.</summary>
    public bool Protects { get; init; } = true;

    /// <summary>What stands in the file, with whatever a newer version of this program has written there.</summary>
    public XElement? Source { get; init; }

    public bool Equals(TableLink? other) => other is not null && (From, To, Protects) == (other.From, other.To, other.Protects);

    public override int GetHashCode() => HashCode.Combine(From, To, Protects);
}

/// <summary>What a column of a table asks for.</summary>
public sealed record ColumnRule(ColumnKey Column)
{
    /// <summary>It must be filled in on every record.</summary>
    public bool IsRequired { get; init; }

    /// <summary>The same thing may not stand in it twice.</summary>
    public bool IsUnique { get; init; }

    public XElement? Source { get; init; }

    /// <summary>It asks for nothing.</summary>
    public bool IsEmpty => !IsRequired && !IsUnique;

    public bool Equals(ColumnRule? other) => other is not null && (Column, IsRequired, IsUnique) == (other.Column, other.IsRequired, other.IsUnique);

    public override int GetHashCode() => HashCode.Combine(Column, IsRequired, IsUnique);
}

/// <summary>How the tables of a document hang together, as it is kept in the file. A column refers to one other column at most, and has one rule at most.</summary>
public sealed record TableRelations(IReadOnlyList<TableLink> Links, IReadOnlyList<ColumnRule> Rules)
{
    /// <summary>More of them can only be meant badly.</summary>
    private const int MostLinks = 1000, MostRules = 10_000, LongestName = 1000;

    public static readonly XNamespace Ns = "urn:matrix-spreadsheet:links:1";
    public static readonly XName Element = Ns + "links";
    public static readonly TableRelations None = new([], []);

    private static readonly XName LinkName = Ns + "link", FromName = Ns + "from", ToName = Ns + "to", RuleName = Ns + "rule";

    public bool IsEmpty => Links.Count == 0 && Rules.Count == 0;

    public bool Equals(TableRelations? other) => other is not null && Links.SequenceEqual(other.Links) && Rules.SequenceEqual(other.Rules);

    public override int GetHashCode() => HashCode.Combine(Links.Count, Rules.Count);

    /// <summary>With a link, in place of the one its column had.</summary>
    public TableRelations With(TableLink link)
    {
        var at = Links.ToList().FindIndex(l => l.From.Is(link.From));
        return this with { Links = at < 0 ? [.. Links, link] : [.. Links.Select((l, i) => i == at ? link with { Source = l.Source } : l)] };
    }

    /// <summary>With a rule, in place of the one its column had; one that asks for nothing is none.</summary>
    public TableRelations With(ColumnRule rule)
    {
        var at = Rules.ToList().FindIndex(r => r.Column.Is(rule.Column));
        return this with { Rules = [.. at < 0 ? Rules.Append(rule) : Rules.Select((r, i) => i == at ? rule with { Source = r.Source } : r)] };
    }

    // ---- In the file ----

    /// <param name="old">What stands in the file now: what this version does not know stays.</param>
    public XElement ToXml(XElement? old = null)
    {
        var root = new XElement(Element, old?.Attributes().Where(a => !a.IsNamespaceDeclaration));
        foreach (var l in Links)
        {
            root.Add(new XElement(LinkName, Others(l.Source, "protects"), l.Protects ? null : new XAttribute("protects", 0),
                End(FromName, l.From, l.Source?.Element(FromName)), End(ToName, l.To, l.Source?.Element(ToName)), l.Source?.Elements().Where(e => e.Name != FromName && e.Name != ToName)));
        }
        foreach (var r in Rules.Where(r => !r.IsEmpty))
        {
            var rule = End(RuleName, r.Column, r.Source, "required", "unique");
            if (r.IsRequired)
            {
                rule.SetAttributeValue("required", 1);
            }
            if (r.IsUnique)
            {
                rule.SetAttributeValue("unique", 1);
            }
            root.Add(rule);
        }
        root.Add(old?.Elements().Where(e => e.Name != LinkName && e.Name != RuleName));
        return root;
    }

    private static IEnumerable<XAttribute>? Others(XElement? old, params string[] known) => old?.Attributes().Where(a => !a.IsNamespaceDeclaration && !known.Contains(a.Name.LocalName));

    private static XElement End(XName name, ColumnKey key, XElement? old, params string[] known) => new(name, Others(old, ["table", "tableId", "column", "columnId", .. known]),
        new XAttribute("table", key.Table), key.TableId > 0 ? new XAttribute("tableId", key.TableId) : null, new XAttribute("column", key.Column), key.ColumnId > 0 ? new XAttribute("columnId", key.ColumnId) : null, old?.Elements());

    public static TableRelations FromXml(XElement root)
    {
        if (root.Name != Element)
        {
            return None;
        }
        var links = new List<TableLink>();
        foreach (var e in root.Elements(LinkName).Take(MostLinks))
        {
            if (Key(e.Element(FromName)) is { } from && Key(e.Element(ToName)) is { } to && !from.Is(to) && !links.Exists(l => l.From.Is(from)))
            {
                links.Add(new TableLink(from, to) { Protects = (string?)e.Attribute("protects") is not ("0" or "false"), Source = e });
            }
        }
        var rules = new List<ColumnRule>();
        var known = new HashSet<(string, string)>();
        foreach (var e in root.Elements(RuleName).Take(MostRules))
        {
            static bool On(XAttribute? a) => (string?)a is "1" or "true";
            if (Key(e) is { } key && new ColumnRule(key) { IsRequired = On(e.Attribute("required")), IsUnique = On(e.Attribute("unique")), Source = e } is { IsEmpty: false } rule && known.Add((key.Table.ToUpperInvariant(), key.Column.ToUpperInvariant())))
            {
                rules.Add(rule);
            }
        }
        return new TableRelations(links, rules);
    }

    private static ColumnKey? Key(XElement? e)
    {
        static int Number(XAttribute? a) => int.TryParse((string?)a, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : 0;
        return (string?)e?.Attribute("table") is { Length: > 0 and <= LongestName } table && (string?)e.Attribute("column") is { Length: > 0 and <= LongestName } column
            ? new ColumnKey(table, Number(e.Attribute("tableId")), column, Number(e.Attribute("columnId"))) : null;
    }
}
