// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Xml.Linq;
using Matrix.Sheets.Formulas;

namespace Matrix.Sheets.Model;

/// <summary>What may be typed into a cell ("data validation" in Excel).</summary>
public enum CheckKind
{
    /// <summary>Anything; such a check only shows a message beside the cell.</summary>
    Any,
    List,
    Whole,
    Number,
    Date,
    Time,

    /// <summary>A text of a certain length.</summary>
    Length,
    Formula,

    /// <summary>A kind this program does not know: it stays in the file and stops nobody.</summary>
    Unknown,
}

/// <summary>What happens when something else is typed.</summary>
public enum CheckLevel
{
    /// <summary>It is not accepted.</summary>
    Stop,

    /// <summary>The user is asked whether it should be accepted.</summary>
    Ask,

    /// <summary>It is accepted, and the user is told.</summary>
    Tell,
}

/// <summary>
/// One check of a sheet, read from its XML: what may be typed into its cells. A check never changes; editing makes a new
/// XML and with it new checks (<see cref="Editing.CheckEdit"/>). A cell has one check at most.
/// </summary>
public sealed class CellCheck
{
    /// <summary>Marks the newer checks of a sheet among its extensions; Excel puts those there that look at other sheets.</summary>
    internal const string Extension = "{CCE6A557-97BC-4b89-ADB6-D9C93CAAB3DF}";

    /// <summary>The limit that stands for "any number" in the checks this program makes (Excel wants a limit always).</summary>
    internal const string NoLimit = "-999999999999999";

    private Node?[]? _trees;

    private CellCheck(XElement xml, IReadOnlyList<Area> areas)
    {
        Xml = xml;
        Areas = areas;
        Origin = FormatRule.OriginOf(areas);
    }

    internal XElement Xml { get; }

    public CheckKind Kind { get; private init; }

    public Comparison Comparison { get; private init; }

    public CheckLevel Level { get; private init; }

    public IReadOnlyList<Area> Areas { get; }

    /// <summary>The cell the formulas are written for: the top left one of the areas' frame.</summary>
    public CellPos Origin { get; }

    /// <summary>The formulas as in the file, without the "=" sign.</summary>
    public IReadOnlyList<string> Formulas { get; private init; } = [];

    /// <summary>The choices written into the check itself; null when they come from cells or a formula.</summary>
    public IReadOnlyList<string>? Items { get; private init; }

    /// <summary>An empty limit is no limit.</summary>
    public bool AllowsBlank { get; private init; }

    /// <summary>The cell of a list has an arrow that opens it.</summary>
    public bool HasArrow { get; private init; }

    /// <summary>What does not suit the check is stopped, asked about or told; otherwise it is only a help with the choices.</summary>
    public bool IsEnforced { get; private init; }

    /// <summary>Shown beside the cell while it is selected.</summary>
    public string PromptTitle { get; private init; } = "";

    public string Prompt { get; private init; } = "";

    /// <summary>What the maker of the file wants to be said about something wrong.</summary>
    public string ProblemTitle { get; private init; } = "";

    public string Problem { get; private init; } = "";

    /// <summary>Whether this program can tell what the check lets through.</summary>
    public bool IsKnown => Kind switch
    {
        CheckKind.Unknown => false,
        CheckKind.Any => true,
        CheckKind.List => Items is not null || Tree(0) is not null,
        CheckKind.Formula => Tree(0) is not null,
        _ => Tree(0) is not null && (Comparison is not (Comparison.Between or Comparison.NotBetween) || Tree(1) is not null),
    };

    /// <summary>Any number, date or time suits it.</summary>
    public bool HasNoLimit => Comparison == Comparison.AtLeast && Formulas is [var first, ..] && first == (Kind is CheckKind.Date or CheckKind.Time or CheckKind.Length ? "0" : NoLimit);

    /// <summary>The same check, though it may have been read again since: any change of the sheet's settings makes new ones.</summary>
    public bool IsSame(CellCheck other) => ReferenceEquals(this, other) || XNode.DeepEquals(Xml, other.Xml);

    public bool Covers(int row, int col)
    {
        foreach (var a in Areas)
        {
            if (a.Contains(row, col))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>A formula read, relative to the cell it is worked out for; null when it cannot be read.</summary>
    internal Node? Tree(int index)
    {
        _trees ??= [.. Formulas.Select(f => Parser.TryParse(f, FormulaSyntax.InFile, Origin.Row, Origin.Col, out var tree) ? tree : null)];
        return index < _trees.Length ? _trees[index] : null;
    }

    // ---- Reading ----

    /// <summary>The elements of the checks, older and newer ones.</summary>
    internal static IEnumerable<XElement> Elements(XElement sheet) =>
        (sheet.Element(sheet.Name.Namespace + "dataValidations")?.Elements(sheet.Name.Namespace + "dataValidation") ?? []).Concat(NewerPart(sheet)?.Elements(FormatRule.X14 + "dataValidation") ?? []);

    internal static XElement? NewerPart(XElement sheet) => sheet.Element(sheet.Name.Namespace + "extLst")?.Elements()
        .FirstOrDefault(e => string.Equals((string?)e.Attribute("uri"), Extension, StringComparison.OrdinalIgnoreCase))?.Element(FormatRule.X14 + "dataValidations");

    internal static List<Area> AreasOf(XElement check) => A1.Ranges(check.Element(FormatRule.Xm + "sqref")?.Value ?? (string?)check.Attribute("sqref"));

    internal static List<CellCheck> Read(XElement sheet)
    {
        var result = new List<CellCheck>();
        foreach (var e in Elements(sheet))
        {
            if (AreasOf(e) is { Count: > 0 } areas)
            {
                result.Add(Read(e, areas));
            }
        }
        return result;
    }

    private static CellCheck Read(XElement xml, IReadOnlyList<Area> areas)
    {
        var kind = (string?)xml.Attribute("type") switch
        {
            null or "none" => CheckKind.Any,
            "list" => CheckKind.List,
            "whole" => CheckKind.Whole,
            "decimal" => CheckKind.Number,
            "date" => CheckKind.Date,
            "time" => CheckKind.Time,
            "textLength" => CheckKind.Length,
            "custom" => CheckKind.Formula,
            _ => CheckKind.Unknown,
        };
        Comparison? comparison = (string?)xml.Attribute("operator") switch
        {
            null or "between" => Comparison.Between,
            "notBetween" => Comparison.NotBetween,
            "equal" => Comparison.Equal,
            "notEqual" => Comparison.NotEqual,
            "lessThan" => Comparison.Less,
            "lessThanOrEqual" => Comparison.AtMost,
            "greaterThan" => Comparison.Greater,
            "greaterThanOrEqual" => Comparison.AtLeast,
            _ => null,
        };
        // The formulas may stand inside a choice of versions ("AlternateContent"), or in an element of their own.
        List<string> formulas = [.. from name in (string[])["formula1", "formula2"] let e = xml.Descendants().FirstOrDefault(x => x.Name.LocalName == name) where e is not null select e.Value];
        var prompts = !Sheet.Flag(xml.Parent, "disablePrompts", false);
        return new CellCheck(xml, areas)
        {
            Kind = comparison is null ? CheckKind.Unknown : kind,
            Comparison = comparison ?? default,
            Level = (string?)xml.Attribute("errorStyle") switch { "warning" => CheckLevel.Ask, "information" => CheckLevel.Tell, _ => CheckLevel.Stop },
            Formulas = formulas,
            Items = kind == CheckKind.List ? ReadItems(xml, formulas) : null,
            AllowsBlank = Sheet.Flag(xml, "allowBlank", false),
            // The name in the file says the opposite of what it does.
            HasArrow = kind == CheckKind.List && !Sheet.Flag(xml, "showDropDown", false),
            IsEnforced = Sheet.Flag(xml, "showErrorMessage", false),
            PromptTitle = prompts && Sheet.Flag(xml, "showInputMessage", false) ? Text(xml, "promptTitle") : "",
            Prompt = prompts && Sheet.Flag(xml, "showInputMessage", false) ? Text(xml, "prompt") : "",
            ProblemTitle = Text(xml, "errorTitle"),
            Problem = Text(xml, "error"),
        };
    }

    /// <summary>Line ends are written as "_x000a_" by some versions.</summary>
    private static string Text(XElement e, string name) => ((string?)e.Attribute(name) ?? "").Replace("_x000a_", "\n", StringComparison.OrdinalIgnoreCase).Replace("_x000d_", "", StringComparison.OrdinalIgnoreCase).Trim();

    private static List<string>? ReadItems(XElement xml, List<string> formulas)
    {
        // Items with a comma in them ("1,5") are listed in quotes in an element that newer versions of Excel write.
        if (xml.Descendants().FirstOrDefault(e => e.Name.LocalName == "list" && e.Name.Namespace.NamespaceName.EndsWith("/ac", StringComparison.Ordinal)) is { } exact)
        {
            return Tidy(Files.Csv.Split(exact.Value, ',').SelectMany(r => r));
        }
        return formulas is [var first, ..] && Parser.TryParse(first, FormulaSyntax.InFile, 0, 0, out var tree) && tree is TextNode text ? Tidy(text.Value.Split(',')) : null;

        static List<string> Tidy(IEnumerable<string> items) => [.. items.Select(i => i.Trim()).Where(i => i.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)];
    }
}
