// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Xml.Linq;
using Matrix.Sheets.Files.Old;
using Matrix.Sheets.Model;
using static Matrix.Sheets.Files.Binary.Make;

namespace Matrix.Sheets.Files.Binary;

/// <summary>Colouring rules, input rules, filters and small charts in cells.</summary>
internal sealed partial class BinarySheet
{
    private static readonly string[] Sets =
    [
        "3Arrows", "3ArrowsGray", "3Flags", "3TrafficLights1", "3TrafficLights2", "3Signs", "3Symbols", "3Symbols2", "4Arrows", "4ArrowsGray", "4RedToBlack", "4Rating", "4TrafficLights", "5Arrows", "5ArrowsGray", "5Rating", "5Quarters", "3Stars", "3Triangles", "5Boxes",
    ];

    private static readonly string[] Comparisons = ["", "between", "notBetween", "equal", "notEqual", "greaterThan", "lessThan", "greaterThanOrEqual", "lessThanOrEqual"];

    public static string? IconSet(int number) => number >= 0 && number < Sets.Length ? Sets[number] : null;

    /// <summary>A rule while it is read: what follows its record belongs to it.</summary>
    private sealed class Colouring
    {
        /// <summary>Null when the kind of the rule is not known.</summary>
        public XElement? Xml { get; init; }

        /// <summary>It stands among those of Excel 2010 and later.</summary>
        public bool IsNew { get; init; }

        /// <summary>The scale, the bars or the signs.</summary>
        public XElement? Drawn { get; set; }

        public Queue<string> Colors { get; } = new();

        /// <summary>The looks of its own; an old rule has them in the list of the workbook.</summary>
        public List<XElement> Looks { get; } = [];

        public int Look { get; init; } = -1;
    }

    private const string ColourUri = "{78C0D931-6437-407d-A8EE-F0AAD7539E65}", CheckUri = "{CCE6A557-97BC-4b89-ADB6-D9C93CAAB3DF}", SparkUri = "{05C60535-1F16-4fd2-B633-F4F36F0B64E0}";

    private readonly BinaryFilters _filters = new(what => book.Lost.Add(what), book.Looks.Rules);
    private readonly List<XElement> _checks = [];
    private (int Row, int Col) _home;
    private XElement? _block;
    private List<Area> _blockAreas = [];
    private Colouring? _rule;
    private string? _choices;
    private XElement? _group;

    private bool TakeRule(BinaryPart r)
    {
        if (_filters.Take(r))
        {
            return true;
        }
        switch (r.Kind)
        {
            case 461 or 1046: BeginBlock(r, r.Kind == 1046); break; // BrtBeginConditionalFormatting
            case 462 or 1047: EndBlock(); break;
            case 463: _rule = Rule(r); break; // BrtBeginCFRule
            case 1048: _rule = NewRule(r); break; // BrtBeginCFRule14
            case 464 or 1049: EndRule(); break;
            case 469 or 1157 when _rule is not null: Draw("colorScale"); break; // BrtBeginColorScale
            case 467 when _rule is not null: // BrtBeginDatabar
                {
                    int least = r.Byte(), most = r.Byte(), isShown = r.Byte();
                    Draw("dataBar", Unless("minLength", Math.Min(least, 100), 10), Unless("maxLength", Math.Min(most, 100), 90), Off("showValue", isShown == 0));
                    break;
                }
            case 1051 when _rule is not null: Bars(r); break; // BrtBeginDatabar14
            case 465 or 1052 when _rule is not null: Signs(r, r.Kind == 1052); break; // BrtBeginIconSet
            case 471 or 1050 when _rule?.Drawn is not null: Limit(r, r.Kind == 1050); break; // BrtCFVO
            case 564 when _rule?.Drawn is { } drawn: drawn.Add(new XElement(drawn.Name.Namespace + "color", BinaryLooks.Color(r))); break; // BrtColor
            case 1055 when _rule?.Drawn is { } drawn: // BrtColor14
                r.Int();
                drawn.Add(new XElement(X14 + (_rule.Colors.TryDequeue(out var part) ? part : "color"), BinaryLooks.Color(r)));
                break;
            case 1112 when _rule?.Drawn is { } drawn: // BrtCFIcon
                {
                    r.Int();
                    int set = r.Int(), icon = r.Int();
                    drawn.Add(new XElement(X14 + "cfIcon", new XAttribute("iconSet", IconSet(set) ?? "NoIcons"), new XAttribute("iconId", Math.Max(0, icon))));
                    break;
                }
            case 1146 when _rule?.Xml is { } old: // BrtCFRuleExt: where the rest of an old rule stands
                r.Int();
                old.Add(E("extLst", Ext("{B025F937-C7B1-47D3-B67F-A62EFF666E3E}", X14, "x14", new XElement(X14 + "id", Id(r)))));
                break;
            case 507 when _rule is not null: // BrtDXF
                r.Int();
                r.Short();
                _rule.Looks.Add(book.Looks.Rule(r, X14));
                break;
            case 468 or 470 or 466 or 1155 or 1156 or 1158:
                if (_rule is { Drawn: { } ended, Xml: { } home })
                {
                    home.Add(ended);
                    _rule.Drawn = null;
                }
                break;
            case 505 or 506 or 1135 or 1136 or 1172 or 1173 or 573 or 574 or 1054 or 1154: break;
            case 681: _choices = r.Text(); break; // BrtDValList
            case 64: Check(r, null); break; // BrtDVal
            case 1053: Check(r, r.Head(book, OldPlace.Shared)); break; // BrtDVal14
            case 1058 or 1059 or 1056 or 1057: break;
            case 1041: Group(r); break; // BrtBeginSparklineGroup
            case 1042: // BrtEndSparklineGroup
                if (_group?.Element(X14 + "sparklines") is { HasElements: true })
                {
                    Extension(SparkUri, X14, "x14", "sparklineGroups").Add(_group);
                }
                _group = null;
                break;
            case 1043: Spark(r); break; // BrtSparkline
            default:
                return false;
        }
        return true;
    }

    // ---- Colouring rules ----

    /// <summary>For which cell the formulas of a rule stand: the corner of all its areas together, whichever of them comes first.</summary>
    private static (int Row, int Col) Home(IReadOnlyList<Area> areas) => FormatRule.OriginOf(areas) is var corner ? (corner.Row, corner.Col) : default;

    private void BeginBlock(BinaryPart r, bool isNew)
    {
        var areas = isNew ? r.Head(book, OldPlace.Cell).Areas : null;
        r.Int();
        var isPivot = r.Flag();
        _blockAreas = areas ?? r.Areas();
        _home = Home(_blockAreas);
        _block = isNew ? new XElement(X14 + "conditionalFormatting", On("pivot", isPivot)) : E("conditionalFormatting", On("pivot", isPivot), new XAttribute("sqref", Ranges(_blockAreas)));
    }

    private void EndBlock()
    {
        if (_block is not { HasElements: true } block || _blockAreas.Count == 0)
        {
            _block = null;
            return;
        }
        _block = null;
        if (block.Name.Namespace == X14)
        {
            block.Add(new XElement(Xm + "sqref", Ranges(_blockAreas)));
            Extension(ColourUri, X14, "x14", "conditionalFormattings").Add(block);
        }
        else
        {
            Put(block);
        }
    }

    /// <summary>What is common to old and new rules: the kind, and the attributes that belong to it.</summary>
    /// <param name="kind">How it is worked out.</param>
    /// <param name="template">What the user has chosen.</param>
    /// <param name="number">A comparison, a count, or something else, as the kind asks.</param>
    /// <param name="flags">Whether it stops, and which end of a list is meant.</param>
    /// <param name="words">The text it looks for.</param>
    private static (string Type, XAttribute?[] More)? Kind(int kind, int template, int number, int flags, string? words)
    {
        bool isAbove = (flags & 4) != 0, isBottom = (flags & 8) != 0, isPercent = (flags & 16) != 0;
        string[] texts = ["containsText", "notContainsText", "beginsWith", "endsWith"], operators = ["containsText", "notContains", "beginsWith", "endsWith"];
        switch (kind)
        {
            case 1: return number is >= 1 and <= 8 ? ("cellIs", [new XAttribute("operator", Comparisons[number])]) : null;
            case 3: return ("colorScale", []);
            case 4: return ("dataBar", []);
            case 6: return ("iconSet", []);
            case 5: return ("top10", [On("percent", isPercent), On("bottom", isBottom), new XAttribute("rank", number)]);
            case 2: break;
            default: return null;
        }
        return template switch
        {
            0 or 1 or 2 => ("expression", []),
            7 => ("uniqueValues", []),
            0x1B => ("duplicateValues", []),
            8 when number is >= 0 and <= 3 => (texts[number], [new XAttribute("operator", operators[number]), If("text", words ?? "")]),
            9 => ("containsBlanks", []),
            0x0A => ("notContainsBlanks", []),
            0x0B => ("containsErrors", []),
            0x0C => ("notContainsErrors", []),
            >= 0x0F and <= 0x18 => ("timePeriod", [new XAttribute("timePeriod", ((string[])["today", "tomorrow", "yesterday", "last7Days", "lastMonth", "nextMonth", "thisWeek", "nextWeek", "lastWeek", "thisMonth"])[template - 0x0F])]),
            0x19 or 0x1A or 0x1D or 0x1E => ("aboveAverage", [Off("aboveAverage", !isAbove && template is 0x1A or 0x1E), On("equalAverage", template is 0x1D or 0x1E), number is > 0 and <= 3 ? new XAttribute("stdDev", number) : null]),
            _ => ("expression", []),
        };
    }

    private Colouring Rule(BinaryPart r)
    {
        int kind = r.Int(), template = r.Int(), look = r.Int(), priority = r.Int(), number = r.Int();
        r.Skip(8);
        int flags = r.Short();
        int[] sizes = [r.Int(), r.Int(), r.Int()];
        var words = r.TextOrNull();
        var formulas = new List<string?>();
        foreach (var _ in sizes.Where(s => s != 0))
        {
            formulas.Add(book.Room(r.Formula(book, OldPlace.Shared).Text(_home.Row, _home.Col)));
        }
        if (Kind(kind, template, number, flags, words) is not { } said || formulas.Contains(null) || kind == 2 && template is 0 or 1 && formulas.Count == 0)
        {
            Lose("rules");
            return new Colouring();
        }
        var isDrawn = kind is 3 or 4 or 6;
        return new Colouring
        {
            Xml = E("cfRule", new XAttribute("type", said.Type), !isDrawn && look >= 0 && look < book.Looks.Rules ? new XAttribute("dxfId", look) : null, new XAttribute("priority", Math.Max(1, priority)), On("stopIfTrue", (flags & 2) != 0 && !isDrawn), said.More, isDrawn ? null : formulas.Select(f => E("formula", f))),
        };
    }

    private static string Id(BinaryPart r) => new Guid(r.Bytes(16)).ToString("B").ToUpperInvariant();

    private Colouring NewRule(BinaryPart r)
    {
        var head = r.Head(book, OldPlace.Shared);
        int kind = r.Int(), template = r.Int(), look = r.Int(), priority = r.Int(), number = r.Int();
        r.Skip(8);
        var flags = r.Short();
        r.Skip(16);
        var id = Id(r);
        r.Int();
        var words = r.Left >= 4 ? r.TextOrNull() : null;
        var formulas = head.Formulas.Select(f => book.Room(f.Text(_home.Row, _home.Col))).ToList();
        if (Kind(kind, template, number, flags, words) is not { } said || formulas.Contains(null))
        {
            Lose("rules");
            return new Colouring { IsNew = true };
        }
        var isDrawn = kind is 3 or 4 or 6;
        return new Colouring
        {
            IsNew = true, Look = look,
            Xml = new XElement(X14 + "cfRule", new XAttribute("type", said.Type), priority > 0 ? new XAttribute("priority", priority) : null, On("stopIfTrue", (flags & 2) != 0 && !isDrawn), said.More, new XAttribute("id", id), isDrawn ? null : formulas.Select(f => new XElement(Xm + "f", f))),
        };
    }

    private void EndRule()
    {
        if (_rule is { Xml: { } xml } rule)
        {
            if (rule.Drawn is { } drawn)
            {
                xml.Add(drawn);
            }
            // Each new rule has a list of looks of its own, with one entry; Excel counts it as the first or as the one after nothing.
            if (rule.IsNew && rule.Look >= 0 && rule.Looks.Count > 0 && (string?)xml.Attribute("type") is not ("colorScale" or "dataBar" or "iconSet"))
            {
                xml.Add(rule.Looks[Math.Min(rule.Look, rule.Looks.Count - 1)]);
            }
            // A picture without what it is drawn by would make the file a damaged one.
            if ((string?)xml.Attribute("type") is "colorScale" or "dataBar" or "iconSet" && !(xml.Elements().FirstOrDefault() is { HasElements: true } first && first.Name.LocalName != "extLst"))
            {
                Lose("rules");
            }
            else
            {
                _block?.Add(xml);
            }
        }
        _rule = null;
    }

    private void Draw(string name, params object?[] attributes) => _rule!.Drawn = new XElement((_rule.IsNew ? X14 : N) + name, attributes);

    private void Bars(BinaryPart r)
    {
        r.Int();
        int least = r.Byte(), most = r.Byte(), isShown = r.Byte(), direction = r.Byte(), axis = r.Byte(), flags = r.Short();
        bool hasBorder = (flags & 1) != 0, ownNegative = (flags & 4) != 0, ownNegativeBorder = (flags & 8) != 0;
        Draw("dataBar", Unless("minLength", Math.Min(least, 100), 10), Unless("maxLength", Math.Min(most, 100), 90), Off("showValue", isShown == 0), On("border", hasBorder), Off("gradient", (flags & 2) == 0), direction switch { 1 => new XAttribute("direction", "leftToRight"), 2 => new XAttribute("direction", "rightToLeft"), _ => null },
            On("negativeBarColorSameAsPositive", !ownNegative), Off("negativeBarBorderColorSameAsPositive", ownNegativeBorder), axis switch { 1 => new XAttribute("axisPosition", "middle"), 2 => new XAttribute("axisPosition", "none"), _ => null });
        var colors = _rule!.Colors;
        if (_rule.Xml?.Attribute("priority") is not null)
        {
            colors.Enqueue("fillColor");
        }
        if (hasBorder)
        {
            colors.Enqueue("borderColor");
        }
        if (ownNegative)
        {
            colors.Enqueue("negativeFillColor");
        }
        if (hasBorder && ownNegativeBorder)
        {
            colors.Enqueue("negativeBorderColor");
        }
        if (axis != 2)
        {
            colors.Enqueue("axisColor");
        }
    }

    private void Signs(BinaryPart r, bool isNew)
    {
        if (isNew)
        {
            r.Int();
        }
        int set = r.Int(), flags = r.Short();
        Draw("iconSet", new XAttribute("iconSet", IconSet(set) ?? "3TrafficLights1"), Off("showValue", (flags & 2) != 0), On("reverse", (flags & 4) != 0), isNew ? On("custom", (flags & 1) != 0) : null);
    }

    /// <summary>A limit of a scale, a bar or a sign: how it is told, and the value or the formula.</summary>
    private void Limit(BinaryPart r, bool isNew)
    {
        var head = isNew ? r.Head(book, OldPlace.Shared) : null;
        var kind = r.Int();
        var value = r.Double();
        r.Int();
        var isEqual = r.Flag();
        var size = r.Int();
        var formula = isNew ? head!.Formulas.FirstOrDefault() : size > 0 ? r.Formula(book, OldPlace.Shared) : null;
        var text = formula is null ? kind is 1 or 4 or 5 && double.IsFinite(value) ? Number(value) : null : book.Room(formula.Text(_home.Row, _home.Col));
        var type = kind switch { 1 => "num", 2 => "min", 3 => "max", 4 => "percent", 5 => "percentile", 8 => "autoMin", 9 => "autoMax", _ => "formula" };
        if (text is null && kind is not (2 or 3 or 8 or 9))
        {
            Lose("rules");
            text = "0";
        }
        var gte = Off("gte", !isEqual && _rule!.Drawn!.Name.LocalName == "iconSet");
        _rule!.Drawn!.Add(isNew ? new XElement(X14 + "cfvo", new XAttribute("type", type), gte, text is null ? null : new XElement(Xm + "f", text)) : E("cfvo", new XAttribute("type", type), text is null ? null : new XAttribute("val", text), gte));
    }

    // ---- Input rules ----

    private void Check(BinaryPart r, Head? head)
    {
        var flags = r.Int();
        var areas = head?.Areas ?? r.Areas();
        string? errorTitle = r.TextOrNull(), error = r.TextOrNull(), promptTitle = r.TextOrNull(), prompt = r.TextOrNull();
        int kind = flags & 15, style = (flags >> 4) & 7, comparison = (flags >> 20) & 15, input = (flags >> 10) & 0xFF;
        var place = Home(areas);
        string? Say(OldFormula? f) => f is null || f.IsEmpty ? "" : book.Room(f.Text(place.Row, place.Col));
        string? one, two;
        if (head is null)
        {
            one = Say(r.Formula(book, OldPlace.Shared));
            two = Say(r.Formula(book, OldPlace.Shared));
        }
        else
        {
            // Those that refer to other sheets stand in front; a flag tells which of the two are there.
            var hasFirst = (flags & 0x1000000) != 0;
            one = hasFirst ? Say(head.Formulas.ElementAtOrDefault(0)) : "";
            two = (flags & 0x2000000) != 0 ? Say(head.Formulas.ElementAtOrDefault(hasFirst ? 1 : 0)) : "";
        }
        // A list with commas inside its entries ("1,5") stands in a record of its own; the formula has it as programs before 2010 see it.
        var choices = _choices;
        _choices = null;
        string[] types = ["none", "whole", "decimal", "list", "date", "time", "textLength", "custom"], comparisons = ["between", "notBetween", "equal", "notEqual", "greaterThan", "lessThan", "greaterThanOrEqual", "lessThanOrEqual"];
        string?[] inputs = [null, "on", "off", "disabled", "hiragana", "fullKatakana", "halfKatakana", "fullAlpha", "halfAlpha", "fullHangul", "halfHangul"];
        if (areas.Count == 0)
        {
            return;
        }
        if (kind >= types.Length || one is null || two is null || kind > 0 && one.Length == 0)
        {
            Lose("checks");
            return;
        }
        object?[] attributes =
        [
            kind == 0 ? null : new XAttribute("type", types[kind]), style switch { 1 => new XAttribute("errorStyle", "warning"), 2 => new XAttribute("errorStyle", "information"), _ => null }, input < inputs.Length && inputs[input] is { } mode ? new XAttribute("imeMode", mode) : null,
            comparison is > 0 and < 8 && kind is not (0 or 3 or 7) ? new XAttribute("operator", comparisons[comparison]) : null, On("allowBlank", (flags & 0x100) != 0), On("showDropDown", (flags & 0x200) != 0), On("showInputMessage", (flags & 0x40000) != 0), On("showErrorMessage", (flags & 0x80000) != 0),
            IfAny("errorTitle", errorTitle), IfAny("error", error), IfAny("promptTitle", promptTitle), IfAny("prompt", prompt),
        ];
        if (head is null)
        {
            _checks.Add(E("dataValidation", attributes, new XAttribute("sqref", Ranges(areas)), one.Length > 0 && kind > 0 ? Listed(E("formula1", one), kind == 3 ? choices : null) : null, two.Length > 0 && kind > 0 ? E("formula2", two) : null));
            return;
        }
        var list = Extension(CheckUri, X14, "x14", "dataValidations");
        list.Add(new XElement(X14 + "dataValidation", attributes, one.Length > 0 ? new XElement(X14 + "formula1", new XElement(Xm + "f", one)) : null, two.Length > 0 ? new XElement(X14 + "formula2", new XElement(Xm + "f", two)) : null, new XElement(Xm + "sqref", Ranges(areas))));
        list.SetAttributeValue("count", list.Elements().Count());
    }

    private static XElement Listed(XElement formula, string? choices)
    {
        if (choices is null)
        {
            return formula;
        }
        XNamespace mc = "http://schemas.openxmlformats.org/markup-compatibility/2006", ac = "http://schemas.microsoft.com/office/spreadsheetml/2011/1/ac";
        return new XElement(mc + "AlternateContent", new XAttribute(XNamespace.Xmlns + "mc", mc), new XAttribute(XNamespace.Xmlns + "x12ac", ac), new XElement(mc + "Choice", new XAttribute("Requires", "x12ac"), new XElement(ac + "list", XText.Encode(choices))), new XElement(mc + "Fallback", formula));
    }

    // ---- Small charts ----

    private void Group(BinaryPart r)
    {
        var dates = r.Head(book, OldPlace.Cell).Formulas.FirstOrDefault();
        var flags = r.Short();
        bool Is(int bit) => (flags >> bit & 1) != 0;
        string[] names = ["colorSeries", "colorNegative", "colorAxis", "colorMarkers", "colorFirst", "colorLast", "colorHigh", "colorLow"];
        var colors = names.Select(n => new XElement(X14 + n, BinaryLooks.Color(r))).ToList().Where(c => c.HasAttributes && c.Attribute("auto") is null);
        double most = r.Double(), least = r.Double(), weight = r.Double();
        var kind = r.Int();
        var line = dates is null ? null : book.Room(dates.Text(0, 0));
        string Ends(bool own, bool common) => own ? "individual" : common ? "group" : "custom";
        string high = Ends(Is(11), Is(13)), low = Ends(Is(12), Is(14));
        _group = new XElement(X14 + "sparklineGroup", double.IsFinite(most) ? new XAttribute("manualMax", Number(most)) : null, double.IsFinite(least) ? new XAttribute("manualMin", Number(least)) : null, weight is 0.75 || !double.IsFinite(weight) ? null : new XAttribute("lineWeight", Number(weight)), kind switch { 1 => new XAttribute("type", "column"), 2 => new XAttribute("type", "stacked"), _ => null },
            On("dateAxis", Is(0) && line is not null), (flags >> 1 & 3) switch { 1 => new XAttribute("displayEmptyCellsAs", "gap"), 2 => new XAttribute("displayEmptyCellsAs", "span"), _ => null }, On("markers", Is(3)), On("high", Is(4)), On("low", Is(5)), On("first", Is(6)), On("last", Is(7)), On("negative", Is(8)), On("displayXAxis", Is(9)), On("displayHidden", Is(10)),
            low == "individual" ? null : new XAttribute("minAxisType", low), high == "individual" ? null : new XAttribute("maxAxisType", high), On("rightToLeft", Is(15)), colors, line is null ? null : new XElement(Xm + "f", line), new XElement(X14 + "sparklines"));
    }

    private void Spark(BinaryPart r)
    {
        var head = r.Head(book, OldPlace.Cell);
        if (_group?.Element(X14 + "sparklines") is { } all && head.Areas.Count == 1)
        {
            var data = head.Formulas.Count > 0 ? book.Room(head.Formulas[0].Text(0, 0)) : null;
            all.Add(new XElement(X14 + "sparkline", data is null ? null : new XElement(Xm + "f", data), new XElement(Xm + "sqref", Ranges(head.Areas))));
        }
    }

    private IEnumerable<XElement?> Ruled()
    {
        yield return _filters.Filter;
        yield return _filters.Sort;
        yield return List("dataValidations", _checks);
        if (_extensions.Count > 0)
        {
            // In the order in which Excel writes them.
            string[] order = [ColourUri, CheckUri, SparkUri];
            yield return E("extLst", _extensions.OrderBy(e => Array.IndexOf(order, (string?)e.Attribute("uri")) is >= 0 and var i ? i : order.Length));
        }
    }
}
