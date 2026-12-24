// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Sheets.Formulas;

namespace Matrix.Sheets.Model;

/// <summary>When a rule colours a cell ("conditional formatting" in Excel).</summary>
public enum RuleKind
{
    /// <summary>The cell's value compared with one or two others.</summary>
    Cell,
    Formula,
    Contains,
    NotContains,
    BeginsWith,
    EndsWith,
    Blanks,
    NotBlanks,
    Errors,
    NotErrors,

    /// <summary>Today, last week, next month…</summary>
    Period,

    /// <summary>The largest or smallest few.</summary>
    Top,

    /// <summary>Above or below the average.</summary>
    Average,
    Duplicate,
    Unique,

    /// <summary>A colour between two or three others.</summary>
    Scale,

    /// <summary>A bar in the cell.</summary>
    Bar,
    Icons,

    /// <summary>A kind this program does not know: it stays in the file and is not drawn.</summary>
    Unknown,
}

public enum Comparison { Greater, AtLeast, Less, AtMost, Equal, NotEqual, Between, NotBetween }

public enum LimitKind { Lowest, Highest, Number, Percent, Percentile, Formula, AutoLowest, AutoHighest }

/// <summary>A value at which a colour, a bar or an icon begins.</summary>
/// <param name="Text">The number or the formula as in the file.</param>
/// <param name="Inclusive">The value itself belongs to it.</param>
public sealed record Limit(LimitKind Kind, string Text = "", bool Inclusive = true);

public sealed record ScaleLook(IReadOnlyList<(Limit At, Rgb Color)> Stops);

public enum BarAxis { Automatic, Middle, None }

/// <summary>How the bars of a rule look.</summary>
public sealed record BarLook(Limit Low, Limit High, Rgb Color)
{
    /// <summary>In hundredths of the cell's width.</summary>
    public int Shortest { get; init; } = 10;

    public int Longest { get; init; } = 90;

    public bool ShowValue { get; init; } = true;

    /// <summary>Fades out towards its end.</summary>
    public bool Gradient { get; init; } = true;

    public Rgb? Border { get; init; }

    /// <summary>The bars know negative values (Excel 2010 and later).</summary>
    public bool HasAxis { get; init; }

    public BarAxis Axis { get; init; }

    public Rgb Negative { get; init; }

    public Rgb? NegativeBorder { get; init; }

    public Rgb? AxisColor { get; init; }

    public bool FromRight { get; init; }
}

/// <summary>Which icons a rule draws. The first limit is not looked at: the first icon belongs to everything below the second.</summary>
public sealed record IconLook(string Set, IReadOnlyList<Limit> Limits)
{
    public bool Reverse { get; init; }

    public bool ShowValue { get; init; } = true;

    /// <summary>Icons chosen one by one from several sets; the set "NoIcons" draws nothing.</summary>
    public IReadOnlyList<(string Set, int Index)>? Own { get; init; }
}

/// <summary>
/// One rule of a sheet, read from its XML. A rule never changes; editing makes a new XML and with it new rules
/// (<see cref="Editing.RuleEdit"/>).
/// </summary>
public sealed class FormatRule
{
    /// <summary>The namespace of what Excel 2010 added.</summary>
    internal static readonly XNamespace X14 = "http://schemas.microsoft.com/office/spreadsheetml/2009/9/main";

    /// <summary>The namespace of formulas and areas inside those.</summary>
    internal static readonly XNamespace Xm = "http://schemas.microsoft.com/office/excel/2006/main";

    /// <summary>Marks the newer rules of a sheet among its extensions.</summary>
    internal const string Extension = "{78C0D931-6437-407d-A8EE-F0AAD7539E65}";

    /// <summary>Marks the number that ties an older rule to its newer description.</summary>
    internal const string IdExtension = "{B025F937-C7B1-47D3-B67F-A62EFF666E3E}";

    private Node?[]? _trees;

    private FormatRule(XElement xml, XElement? newer, IReadOnlyList<Area> areas)
    {
        Xml = xml;
        Newer = newer;
        Areas = areas;
        Origin = OriginOf(areas);
    }

    internal XElement Xml { get; }

    /// <summary>The same rule for the same cells, though it may have been read again since: any change of the sheet's settings makes new ones.</summary>
    /// <param name="other">Another rule.</param>
    /// <param name="inOrder">It must also stand at the same place in the order.</param>
    public bool IsSame(FormatRule other, bool inOrder = false) =>
        ReferenceEquals(this, other) || (Priority == other.Priority || !inOrder) && Areas.SequenceEqual(other.Areas) && XNode.DeepEquals(Bare(Xml), Bare(other.Xml)) && XNode.DeepEquals(Bare(Newer), Bare(other.Newer));

    private static XElement? Bare(XElement? rule)
    {
        if (rule is null)
        {
            return null;
        }
        var bare = new XElement(rule);
        bare.SetAttributeValue("priority", null);
        return bare;
    }

    /// <summary>What Excel 2010 and later say about the same rule.</summary>
    internal XElement? Newer { get; }

    public RuleKind Kind { get; private init; }

    public IReadOnlyList<Area> Areas { get; }

    /// <summary>The cell the formulas are written for: the top left one of the areas' frame.</summary>
    public CellPos Origin { get; }

    /// <summary>The rule with the smallest number comes first.</summary>
    public int Priority { get; private init; }

    /// <summary>When it applies, the rules after it are not looked at.</summary>
    public bool Stop { get; private init; }

    /// <summary>What it changes on the cell; null when it changes nothing (bars, icons, or only stopping).</summary>
    public StyleChange? Look { get; private init; }

    public Comparison Comparison { get; private init; }

    /// <summary>The formulas as in the file, without the "=" sign.</summary>
    public IReadOnlyList<string> Formulas { get; private init; } = [];

    public string Text { get; private init; } = "";

    /// <summary>"today", "lastWeek"… as in the file.</summary>
    public string Period { get; private init; } = "";

    /// <summary>How many of the largest or smallest.</summary>
    public int Rank { get; private init; }

    public bool Percent { get; private init; }

    /// <summary>The smallest ones, or those below the average.</summary>
    public bool Low { get; private init; }

    /// <summary>The average itself belongs to it.</summary>
    public bool OrAverage { get; private init; }

    /// <summary>So many standard deviations from the average.</summary>
    public int Deviations { get; private init; }

    public ScaleLook? Scale { get; private init; }

    public BarLook? Bar { get; private init; }

    public IconLook? Icons { get; private init; }

    /// <summary>Whether this program draws the rule.</summary>
    public bool IsDrawn => Kind != RuleKind.Unknown && (Kind is not (RuleKind.Cell or RuleKind.Formula) || Tree(0) is not null);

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

    internal static CellPos OriginOf(IReadOnlyList<Area> areas) => areas.Count == 0 ? default : new CellPos(areas.Min(a => a.Row1), areas.Min(a => a.Col1));

    /// <summary>
    /// The comparison a rule means, whichever way it was written: this program asks numeric comparisons as
    /// AND(ISNUMBER(C4),C4&gt;5), so headings and empty cells stay as they are (in Excel's own kind every text is larger
    /// than any number, and an empty cell counts as 0).
    /// </summary>
    public (Comparison Comparison, Node First, Node? Second)? Compared
    {
        get
        {
            if (Kind == RuleKind.Cell)
            {
                return Tree(0) is { } one && (Comparison is not (Comparison.Between or Comparison.NotBetween) || Tree(1) is not null) ? (Comparison, one, Tree(1)) : null;
            }
            if (Kind != RuleKind.Formula || Tree(0) is not CallNode { Name: "AND", Args: { Count: 2 or 3 } args })
            {
                return null;
            }
            static bool Self(Node n) => n is AreaNode { Sheet: null, Shape: AreaShape.Cell, Row1: { Abs: false, Value: 0 }, Col1: { Abs: false, Value: 0 } };
            Comparison? Of(Node n, out Node other)
            {
                other = n;
                if (n is not BinaryNode b || !Self(b.Left))
                {
                    return null;
                }
                other = b.Right;
                return b.Op switch { Op.Gt => Comparison.Greater, Op.Ge => Comparison.AtLeast, Op.Lt => Comparison.Less, Op.Le => Comparison.AtMost, Op.Ne => Comparison.NotEqual, Op.Eq => Comparison.Equal, _ => null };
            }
            var number = args[0] is CallNode { Name: "ISNUMBER", Args: [var self] } && Self(self);
            var filled = Of(args[0], out var nothing) == Comparison.NotEqual && nothing is TextNode { Value: "" };
            if (!number && !filled || Of(args[1], out var first) is not { } comparison)
            {
                return null;
            }
            if (args.Count == 2)
            {
                return number == comparison is not Comparison.NotEqual ? (comparison, first, null) : null;
            }
            return number && comparison == Comparison.AtLeast && Of(args[2], out var second) == Comparison.AtMost ? (Comparison.Between, first, second) : null;
        }
    }

    // ---- Reading ----

    /// <summary>The elements that give areas to rules, older and newer ones.</summary>
    internal static IEnumerable<XElement> Containers(XElement sheet) =>
        sheet.Elements(sheet.Name.Namespace + "conditionalFormatting").Concat(NewerPart(sheet)?.Elements(X14 + "conditionalFormatting") ?? []);

    internal static XElement? NewerPart(XElement sheet) => sheet.Element(sheet.Name.Namespace + "extLst")?.Elements()
        .FirstOrDefault(e => string.Equals((string?)e.Attribute("uri"), Extension, StringComparison.OrdinalIgnoreCase))?.Element(X14 + "conditionalFormattings");

    internal static List<Area> AreasOf(XElement container) => A1.Ranges(container.Name.Namespace == X14 ? container.Element(Xm + "sqref")?.Value : (string?)container.Attribute("sqref"));

    /// <summary>The number a rule is known by; for an older rule the one of its newer description.</summary>
    internal static XObject? IdOf(XElement rule) => rule.Name.Namespace == X14 ? rule.Attribute("id") : rule.Element(rule.Name.Namespace + "extLst")?.Descendants(X14 + "id").FirstOrDefault();

    private static string? IdText(XElement rule) => IdOf(rule) switch { XAttribute a => a.Value, XElement e => e.Value, _ => null };

    /// <summary>The rules of a sheet, the first one to be looked at first.</summary>
    internal static List<FormatRule> Read(XElement sheet, StyleTable styles)
    {
        var result = new List<FormatRule>();
        var newer = new Dictionary<string, XElement>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in NewerPart(sheet)?.Descendants(X14 + "cfRule") ?? [])
        {
            if (IdText(r) is { } id)
            {
                newer.TryAdd(id, r);
            }
        }
        var used = new HashSet<XElement>();
        foreach (var container in Containers(sheet))
        {
            var areas = AreasOf(container);
            foreach (var xml in container.Elements(container.Name.Namespace + "cfRule"))
            {
                if (used.Contains(xml))
                {
                    continue;
                }
                var more = xml.Name.Namespace != X14 && IdText(xml) is { } id ? newer.GetValueOrDefault(id) : null;
                if (more is not null)
                {
                    used.Add(more);
                }
                if (areas.Count > 0)
                {
                    result.Add(Read(xml, more, areas, styles));
                }
            }
        }
        return [.. result.OrderBy(r => r.Priority)];
    }

    private static int Int(XElement? e, string name, int missing = 0) => int.TryParse((string?)e?.Attribute(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : missing;

    private static FormatRule Read(XElement xml, XElement? newer, IReadOnlyList<Area> areas, StyleTable styles)
    {
        var n = xml.Name.Namespace;
        var kind = (string?)xml.Attribute("type") switch
        {
            "cellIs" => RuleKind.Cell,
            "expression" => RuleKind.Formula,
            "containsText" => RuleKind.Contains,
            "notContainsText" => RuleKind.NotContains,
            "beginsWith" => RuleKind.BeginsWith,
            "endsWith" => RuleKind.EndsWith,
            "containsBlanks" => RuleKind.Blanks,
            "notContainsBlanks" => RuleKind.NotBlanks,
            "containsErrors" => RuleKind.Errors,
            "notContainsErrors" => RuleKind.NotErrors,
            "timePeriod" => RuleKind.Period,
            "top10" => RuleKind.Top,
            "aboveAverage" => RuleKind.Average,
            "duplicateValues" => RuleKind.Duplicate,
            "uniqueValues" => RuleKind.Unique,
            "colorScale" => RuleKind.Scale,
            "dataBar" => RuleKind.Bar,
            "iconSet" => RuleKind.Icons,
            _ => RuleKind.Unknown,
        };
        Comparison? comparison = (string?)xml.Attribute("operator") switch
        {
            "greaterThan" => Comparison.Greater,
            "greaterThanOrEqual" => Comparison.AtLeast,
            "lessThan" => Comparison.Less,
            "lessThanOrEqual" => Comparison.AtMost,
            "equal" => Comparison.Equal,
            "notEqual" => Comparison.NotEqual,
            "between" => Comparison.Between,
            "notBetween" => Comparison.NotBetween,
            _ => null,
        };
        var scale = kind == RuleKind.Scale ? ReadScale(xml.Element(n + "colorScale"), styles.Colors) : null;
        var bar = kind == RuleKind.Bar ? ReadBar(xml.Element(n + "dataBar"), newer?.Element(X14 + "dataBar") ?? (n == X14 ? xml.Element(n + "dataBar") : null), styles.Colors) : null;
        var icons = kind == RuleKind.Icons ? ReadIcons(xml.Element(n + "iconSet")) : null;
        if (kind == RuleKind.Cell && comparison is null || kind == RuleKind.Scale && scale is null || kind == RuleKind.Bar && bar is null || kind == RuleKind.Icons && icons is null)
        {
            kind = RuleKind.Unknown;
        }
        return new FormatRule(xml, newer, areas)
        {
            Kind = kind,
            Priority = Int(xml, "priority", int.MaxValue),
            Stop = Sheet.Flag(xml, "stopIfTrue", false),
            Look = xml.Element(X14 + "dxf") is { } own ? styles.ReadLook(own) : Int(xml, "dxfId", -1) is >= 0 and var look ? styles.Look(look) : null,
            Comparison = comparison ?? default,
            Formulas = [.. xml.Elements().Where(e => e.Name.LocalName is "formula" or "f").Select(e => e.Value)],
            Text = (string?)xml.Attribute("text") ?? "",
            Period = (string?)xml.Attribute("timePeriod") ?? "",
            Rank = Int(xml, "rank", 10),
            Percent = Sheet.Flag(xml, "percent", false),
            Low = kind == RuleKind.Average ? !Sheet.Flag(xml, "aboveAverage", true) : Sheet.Flag(xml, "bottom", false),
            OrAverage = Sheet.Flag(xml, "equalAverage", false),
            Deviations = Int(xml, "stdDev"),
            Scale = scale,
            Bar = bar,
            Icons = icons,
        };
    }

    private static List<Limit> ReadLimits(XElement? parent) => [.. parent?.Elements().Where(e => e.Name.LocalName == "cfvo").Select(e =>
    {
        var text = e.Element(Xm + "f")?.Value ?? (string?)e.Attribute("val") ?? "";
        var kind = (string?)e.Attribute("type") switch
        {
            "min" => LimitKind.Lowest,
            "max" => LimitKind.Highest,
            "percent" => LimitKind.Percent,
            "percentile" => LimitKind.Percentile,
            "formula" => LimitKind.Formula,
            "autoMin" => LimitKind.AutoLowest,
            "autoMax" => LimitKind.AutoHighest,
            _ => LimitKind.Number,
        };
        return new Limit(kind, text, Sheet.Flag(e, "gte", true));
    }) ?? []];

    private static ScaleLook? ReadScale(XElement? e, Palette colors)
    {
        var limits = ReadLimits(e);
        var given = e?.Elements().Where(x => x.Name.LocalName == "color").Select(x => colors.Read(x) ?? Rgb.White).ToList() ?? [];
        return limits.Count >= 2 && given.Count == limits.Count ? new ScaleLook([.. limits.Zip(given)]) : null;
    }

    private static BarLook? ReadBar(XElement? old, XElement? newer, Palette colors)
    {
        var limits = ReadLimits(newer);
        if (limits.Count != 2)
        {
            limits = ReadLimits(old);
        }
        if (limits.Count != 2)
        {
            return null;
        }
        Rgb? Color(string name) => colors.Read((newer ?? old)!.Elements().FirstOrDefault(x => x.Name.LocalName == name));
        var color = Color("fillColor") ?? colors.Read(old?.Elements().FirstOrDefault(x => x.Name.LocalName == "color")) ?? new Rgb(0x638EC6);
        var bar = new BarLook(limits[0], limits[1], color)
        {
            Shortest = Math.Clamp(Int(newer ?? old, "minLength", 10), 0, 100), Longest = Math.Clamp(Int(newer ?? old, "maxLength", 90), 0, 100), ShowValue = Sheet.Flag(newer ?? old, "showValue", Sheet.Flag(old, "showValue", true)),
            Negative = color,
        };
        if (newer is null)
        {
            return bar;
        }
        var border = Sheet.Flag(newer, "border", false) ? Color("borderColor") ?? color : (Rgb?)null;
        return bar with
        {
            Gradient = Sheet.Flag(newer, "gradient", true),
            Border = border,
            HasAxis = true,
            Axis = (string?)newer.Attribute("axisPosition") switch { "middle" => BarAxis.Middle, "none" => BarAxis.None, _ => BarAxis.Automatic },
            Negative = Sheet.Flag(newer, "negativeBarColorSameAsPositive", false) ? color : Color("negativeFillColor") ?? color,
            NegativeBorder = border is null ? null : Sheet.Flag(newer, "negativeBarBorderColorSameAsPositive", true) ? border : Color("negativeBorderColor") ?? border,
            AxisColor = Color("axisColor"),
            FromRight = (string?)newer.Attribute("direction") == "rightToLeft",
        };
    }

    private static IconLook? ReadIcons(XElement? e)
    {
        var limits = ReadLimits(e);
        var set = (string?)e?.Attribute("iconSet") ?? "3TrafficLights1";
        if (limits.Count is < 3 or > 5)
        {
            return null;
        }
        List<(string, int)> own = [.. e!.Elements().Where(x => x.Name.LocalName == "cfIcon").Select(x => ((string?)x.Attribute("iconSet") ?? "NoIcons", Int(x, "iconId")))];
        return new IconLook(set, limits) { Reverse = Sheet.Flag(e, "reverse", false), ShowValue = Sheet.Flag(e, "showValue", true), Own = own.Count == limits.Count ? own : null };
    }
}
