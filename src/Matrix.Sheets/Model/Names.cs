// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Xml.Linq;
using Matrix.Sheets.Formulas;

namespace Matrix.Sheets.Model;

/// <summary>A name the user can write in formulas instead of a reference or value.</summary>
public sealed record DefinedName(string Name, Sheet? Scope, string Text, Node? Tree)
{
    /// <summary>All attributes of the file's element except name and localSheetId.</summary>
    public IReadOnlyList<XAttribute> Attributes { get; init; } = [];

    public bool IsHidden => Attributes.Any(a => a.Name == "hidden" && a.Value is "1" or "true");

    /// <summary>Names Excel itself uses (print area, filter area…).</summary>
    public bool IsBuiltIn => Name.StartsWith("_xlnm.", StringComparison.OrdinalIgnoreCase);

    public static DefinedName From(string name, Sheet? scope, string text)
    {
        // Several areas ("A1:B5,D10:E12") stand in a name without the brackets they have in a formula.
        if (!Parser.TryParse(text, FormulaSyntax.InFile, 0, 0, out var tree) && text.Contains(',') && Parser.TryParse($"({text})", FormulaSyntax.InFile, 0, 0, out var inside) && inside is ParenNode { Arg: BinaryNode { Op: Op.Union } all })
        {
            tree = all;
        }
        return new DefinedName(name, scope, text, tree);
    }

    public DefinedName WithTree(Node tree)
    {
        if (ReferenceEquals(tree, Tree))
        {
            return this;
        }
        tree = IsBuiltIn ? WithoutLost(tree) : tree;
        return this with { Tree = tree, Text = Printer.Print(tree, FormulaSyntax.InFile, 0, 0) };
    }

    /// <summary>When one of several areas to be printed has been deleted, the others stay.</summary>
    private static Node WithoutLost(Node tree)
    {
        if (tree is not BinaryNode { Op: Op.Union } both)
        {
            return tree;
        }
        Node left = WithoutLost(both.Left), right = WithoutLost(both.Right);
        return left is ErrorNode ? right : right is ErrorNode ? left : new BinaryNode(Op.Union, left, right);
    }
}

/// <summary>A table: rows under named columns ("Table1[Price]"). The part's XML is the truth; this is what formulas need of it.</summary>
public sealed record TableInfo(string Part, Sheet Sheet, XElement Xml)
{
    /// <summary>Must be written anew when saving.</summary>
    public bool Changed { get; init; }

    /// <summary>The table after an edit (everything below is read from the XML anew).</summary>
    public TableInfo WithXml(XElement xml) => new(Part, Sheet, xml) { Changed = true };

    /// <summary>The table's filter buttons and conditions.</summary>
    public XElement? Filter => Xml.Element(Xml.Name.Namespace + "autoFilter");

    public string Name { get; } = (string?)Xml.Attribute("displayName") ?? (string?)Xml.Attribute("name") ?? "";

    public Area Area { get; } = A1.TryRange((string?)Xml.Attribute("ref") ?? "", out var a) ? a : default;

    public int HeaderRows { get; } = (string?)Xml.Attribute("headerRowCount") == "0" ? 0 : 1;

    public int TotalsRows { get; } = int.TryParse((string?)Xml.Attribute("totalsRowCount"), out var n) ? Math.Clamp(n, 0, 1) : 0;

    private XElement? Style => Xml.Element(Xml.Name.Namespace + "tableStyleInfo");

    /// <summary>The name of the table's style; null when it has none.</summary>
    public string? StyleName => (string?)Style?.Attribute("name");

    /// <summary>The first column stands out.</summary>
    public bool FirstColumn => Sheet.Flag(Style, "showFirstColumn", false);

    public bool LastColumn => Sheet.Flag(Style, "showLastColumn", false);

    public bool RowStripes => Sheet.Flag(Style, "showRowStripes", false);

    public bool ColumnStripes => Sheet.Flag(Style, "showColumnStripes", false);

    /// <summary>The rows come from a query or a web page: other rules apply to what may be done with it.</summary>
    public bool IsQuery => (string?)Xml.Attribute("tableType") is { } type && type != "worksheet";

    /// <summary>The number of the table in the file.</summary>
    public int Id => int.TryParse((string?)Xml.Attribute("id"), out var id) ? id : 0;

    /// <summary>The descriptions of the columns.</summary>
    internal IReadOnlyList<XElement> ColumnXml => [.. Xml.Element(Xml.Name.Namespace + "tableColumns")?.Elements() ?? []];

    public IReadOnlyList<string> Columns { get; } = [.. Xml.Element(Xml.Name.Namespace + "tableColumns")?.Elements().Select(c => Unescape((string?)c.Attribute("name") ?? "")) ?? []];

    /// <summary>The columns with their numbers in the file, which stay when a column gets another name.</summary>
    public IReadOnlyList<(string Name, int Id)> NumberedColumns { get; } = [.. Xml.Element(Xml.Name.Namespace + "tableColumns")?.Elements().Select(c => (Unescape((string?)c.Attribute("name") ?? ""), int.TryParse((string?)c.Attribute("id"), out var id) && id > 0 ? id : 0)) ?? []];

    /// <summary>The rows between header and totals; there is always one.</summary>
    public Area DataArea => new(Area.Row1 + HeaderRows, Area.Col1, Math.Max(Area.Row1 + HeaderRows, Area.Row2 - TotalsRows), Area.Col2);

    /// <summary>Nothing was typed into a row; formulas are there in empty rows, too.</summary>
    internal bool IsBlankRow(int row)
    {
        if (Sheet.Cells.Row(row) is not { } cells)
        {
            return true;
        }
        for (var i = cells.IndexFrom(Area.Col1); i < cells.Count && cells.ColAt(i) <= Area.Col2; i++)
        {
            if (cells.CellAt(i) is { Formula: null, IsBlank: false })
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>Line breaks and the like stand in the file as _x000a_.</summary>
    internal static string Unescape(string s) => System.Text.RegularExpressions.Regex.Replace(s, "_x([0-9A-Fa-f]{4})_", m => ((char)Convert.ToInt32(m.Groups[1].Value, 16)).ToString());

    internal static string Escape(string s) => Files.XText.Encode(s).Replace("\n", "_x000A_", StringComparison.Ordinal).Replace("\t", "_x0009_", StringComparison.Ordinal);

    public int ColumnIndex(string name)
    {
        for (var i = 0; i < Columns.Count; i++)
        {
            if (string.Equals(Columns[i], name, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }
        return -1;
    }
}
