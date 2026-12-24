// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Xml.Linq;

namespace Matrix.Common.Forms;

/// <summary>Where the choices offered for a field come from.</summary>
public enum FieldList
{
    /// <summary>From the rule of the data; without one, from the values when a few of them come back again and again.</summary>
    Auto,

    None,

    /// <summary>Whatever stands in the field on the other records.</summary>
    Values,

    /// <summary>Choices the user has written for the form.</summary>
    Own,
}

/// <summary>How one column of the data is shown on the form.</summary>
/// <param name="Column">The name of the column.</param>
/// <param name="Id">The number of the column, which stays the same when it gets another name; 0 when it has none.</param>
public sealed record FieldLayout(string Column, int Id = 0)
{
    public const int MaxLabel = 255;
    public const int MaxChoices = 500;

    /// <summary>What stands beside the field; empty: the name of the column.</summary>
    public string Label { get; init; } = "";

    public bool IsHidden { get; init; }

    public FieldList List { get; init; }

    /// <summary>The user's own choices.</summary>
    public IReadOnlyList<string> Choices { get; init; } = [];

    /// <summary>Nothing about it differs from how a form begins.</summary>
    public bool IsPlain => Label.Length == 0 && !IsHidden && List == FieldList.Auto && Choices.Count == 0;

    public bool Equals(FieldLayout? other) => other is not null && (Column, Id, Label, IsHidden, List) == (other.Column, other.Id, other.Label, other.IsHidden, other.List) && Choices.SequenceEqual(other.Choices);

    public override int GetHashCode() => HashCode.Combine(Column, Id, Label, IsHidden, List, Choices.Count);

    /// <summary>The same with nothing in it that could not be shown in one line.</summary>
    public FieldLayout Tidy() => this with { Label = OneLine(Label), Choices = [.. Choices.Select(OneLine).Where(c => c.Length > 0).Distinct(StringComparer.CurrentCultureIgnoreCase).Take(MaxChoices)] };

    /// <summary>A text in one line and not too long, wherever it comes from; without marks that turn the direction of writing.</summary>
    public static string OneLine(string text)
    {
        text = string.Join(' ', text.Split(default(char[]), StringSplitOptions.RemoveEmptyEntries));
        text = string.Concat(text.Where(c => !char.IsControl(c) && c is not ((>= (char)0x202A and <= (char)0x202E) or (>= (char)0x2066 and <= (char)0x2069))));
        return text.Length <= MaxLabel ? text : text[..(char.IsHighSurrogate(text[MaxLabel - 1]) ? MaxLabel - 1 : MaxLabel)].Trim();
    }
}

/// <summary>
/// The form of a table as it is kept in the file: order, labels, hidden fields, choices. It names the table and its columns
/// both by name and by number, so it is found again after either has changed in another program.
/// </summary>
public sealed record FormLayout(string Table, int Id, IReadOnlyList<FieldLayout> Fields)
{
    /// <summary>More of them can only be meant badly.</summary>
    private const int MostFields = 16_384;

    public static readonly XNamespace Ns = "urn:matrix-spreadsheet:forms:1";
    public static readonly XName Element = Ns + "form";

    public bool Equals(FormLayout? other) => other is not null && (Table, Id) == (other.Table, other.Id) && Fields.SequenceEqual(other.Fields);

    public override int GetHashCode() => HashCode.Combine(Table, Id, Fields.Count);

    // ---- Together with the columns there really are ----

    /// <summary>
    /// The columns of a table in the order of the form. A column the form does not know yet comes after the one it follows in
    /// the table; what the form says of columns that are gone is left out.
    /// </summary>
    /// <param name="layout">The form; null when nobody has changed anything about it.</param>
    /// <param name="columns">The columns with their names and numbers.</param>
    public static IReadOnlyList<(int Column, FieldLayout Field)> For(FormLayout? layout, IReadOnlyList<(string Name, int Id)> columns)
    {
        var result = new List<(int Column, FieldLayout Field)>();
        var known = new bool[columns.Count];
        if (layout is not null)
        {
            var names = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var ids = new Dictionary<int, int>();
            for (var i = 0; i < columns.Count; i++)
            {
                names.TryAdd(columns[i].Name, i);
                if (columns[i].Id > 0)
                {
                    ids.TryAdd(columns[i].Id, i);
                }
            }
            // Names first: numbers may have been given anew by another program.
            var found = new int[layout.Fields.Count];
            for (var i = 0; i < found.Length; i++)
            {
                found[i] = names.TryGetValue(layout.Fields[i].Column, out var c) && !known[c] ? c : -1;
                if (found[i] >= 0)
                {
                    known[found[i]] = true;
                }
            }
            for (var i = 0; i < found.Length; i++)
            {
                if (found[i] < 0 && ids.TryGetValue(layout.Fields[i].Id, out var c) && !known[c])
                {
                    known[c] = true;
                    found[i] = c;
                }
                if (found[i] >= 0)
                {
                    result.Add((found[i], layout.Fields[i] with { Column = columns[found[i]].Name, Id = columns[found[i]].Id }));
                }
            }
        }
        var at = -1;
        for (var i = 0; i < columns.Count; i++)
        {
            if (!known[i])
            {
                // Right after the one before it, wherever that is.
                at = i > 0 && known[i - 1] ? result.FindIndex(f => f.Column == i - 1) + 1 : at + 1;
                result.Insert(at, (i, new FieldLayout(columns[i].Name, columns[i].Id)));
            }
        }
        return result;
    }

    /// <summary>The form after its table has changed: everything it says is about columns that are there.</summary>
    public FormLayout After(string table, int id, IReadOnlyList<(string Name, int Id)> columns) => new(table, id, [.. For(this, columns).Select(f => f.Field)]);

    // ---- In the file ----

    /// <param name="old">What stands in the file now: what a newer version of this program has added there stays.</param>
    public XElement ToXml(XElement? old = null)
    {
        var form = new XElement(Element, old?.Attributes().Where(a => a.Name.LocalName is not ("table" or "id")), new XAttribute("table", Table), new XAttribute("id", Id));
        foreach (var f in Fields)
        {
            var before = old?.Elements(Ns + "field").FirstOrDefault(e => (string?)e.Attribute("column") == f.Column);
            form.Add(new XElement(Ns + "field", before?.Attributes().Where(a => a.Name.LocalName is not ("column" or "id" or "label" or "hidden" or "list")),
                new XAttribute("column", f.Column), f.Id > 0 ? new XAttribute("id", f.Id) : null, f.Label.Length > 0 ? new XAttribute("label", f.Label) : null, f.IsHidden ? new XAttribute("hidden", 1) : null,
                f.List == FieldList.Auto ? null : new XAttribute("list", f.List switch { FieldList.None => "none", FieldList.Values => "values", _ => "own" }),
                f.Choices.Select(c => new XElement(Ns + "choice", c)), before?.Elements().Where(e => e.Name != Ns + "choice")));
        }
        form.Add(old?.Elements().Where(e => e.Name != Ns + "field"));
        return form;
    }

    /// <summary>Null when it names no table.</summary>
    public static FormLayout? FromXml(XElement form)
    {
        if (form.Name != Element || (string?)form.Attribute("table") is not { Length: > 0 and <= 1000 } table)
        {
            return null;
        }
        static int Number(XElement e) => int.TryParse((string?)e.Attribute("id"), out var id) && id > 0 ? id : 0;
        return new FormLayout(table, Number(form), [.. form.Elements(Ns + "field").Where(e => e.Attribute("column") is not null).Take(MostFields).Select(e => new FieldLayout((string)e.Attribute("column")!, Number(e))
        {
            Label = (string?)e.Attribute("label") ?? "",
            IsHidden = (string?)e.Attribute("hidden") is "1" or "true",
            List = (string?)e.Attribute("list") switch { "none" => FieldList.None, "values" => FieldList.Values, "own" => FieldList.Own, _ => FieldList.Auto },
            Choices = [.. e.Elements(Ns + "choice").Take(FieldLayout.MaxChoices).Select(c => c.Value)],
        }.Tidy())]);
    }
}
