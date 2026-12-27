// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Editing;

/// <summary>A colouring rule as the user gives it: values are written as they would be typed into a cell.</summary>
public sealed record RuleDraft(RuleKind Kind)
{
    public Comparison Comparison { get; init; }

    /// <summary>The value to compare with, or the formula.</summary>
    public string First { get; init; } = "";

    public string Second { get; init; } = "";

    public string Text { get; init; } = "";

    public string Period { get; init; } = "today";

    public int Rank { get; init; } = 10;

    public bool Percent { get; init; }

    /// <summary>The smallest ones, or those below the average.</summary>
    public bool Low { get; init; }

    public StyleChange? Look { get; init; }

    /// <summary>Two or three for a scale from the smallest value to the largest, one for bars.</summary>
    public IReadOnlyList<Rgb> Colors { get; init; } = [];

    public string Icons { get; init; } = "3TrafficLights1";

    public bool ReverseIcons { get; init; }

    public bool ShowValue { get; init; } = true;
}

public sealed partial class Editor
{
    // ---- Making and changing rules ----

    /// <summary>Adds a rule; it comes before the others. Throws <see cref="FormulaException"/> when a formula in it is wrong.</summary>
    public void AddRule(Sheet sheet, IReadOnlyList<Area> areas, RuleDraft draft) => PutRule(sheet, null, areas, draft);

    /// <summary>Puts another rule in the place of one.</summary>
    public void ChangeRule(Sheet sheet, FormatRule rule, IReadOnlyList<Area> areas, RuleDraft draft) => PutRule(sheet, rule, areas, draft);

    private static RuleRef RefOf(Sheet sheet, FormatRule rule) => new(IndexOf(sheet, rule), rule.Kind, rule.Areas[0]);

    private void PutRule(Sheet sheet, FormatRule? old, IReadOnlyList<Area> areas, RuleDraft draft)
    {
        using var note = Note(sheet, areas, () => new RuleStep(draft, old is null ? null : RefOf(sheet, old)));
        foreach (var a in areas.Concat(old?.Areas ?? []))
        {
            CheckCells(sheet, a, false);
        }
        var (rule, newer) = Write(sheet, draft, FormatRule.OriginOf(areas));
        var place = old is null ? 0 : IndexOf(sheet, old);
        Do(old is null ? "undo.rule" : "undo.ruleChange", sheet, areas[0], () =>
        {
            if (draft.Look is { } look)
            {
                rule.SetAttributeValue("dxfId", Book.Styles.AddLook(look));
            }
            var edit = new RuleEdit(Book, sheet);
            if (old is not null)
            {
                edit.Remove(place);
            }
            edit.Add(rule, newer, areas, place);
            edit.Save();
        });
    }

    public void RemoveRule(Sheet sheet, FormatRule rule)
    {
        using var note = Note(sheet, rule.Areas, () => new DeleteRuleStep(RefOf(sheet, rule)));
        CheckCells(sheet, rule.Areas[0], false);
        var index = IndexOf(sheet, rule);
        Do("undo.ruleDelete", sheet, rule.Areas[0], () =>
        {
            var edit = new RuleEdit(Book, sheet);
            edit.Remove(index);
            edit.Save();
        });
    }

    /// <summary>Puts a rule before (-1) or behind (1) its neighbour: where two rules want different things, the first one counts.</summary>
    public void MoveRule(Sheet sheet, FormatRule rule, int by)
    {
        using var note = Note(sheet, rule.Areas, () => new MoveRuleStep(RefOf(sheet, rule), by));
        CheckCells(sheet, rule.Areas[0], false);
        var index = IndexOf(sheet, rule);
        if (index + by < 0 || index + by >= sheet.Rules.All.Count)
        {
            return;
        }
        Do("undo.ruleOrder", sheet, rule.Areas[0], () =>
        {
            var edit = new RuleEdit(Book, sheet);
            edit.Move(index, index + by);
            edit.Save();
        });
    }

    private static int IndexOf(Sheet sheet, FormatRule rule)
    {
        var all = sheet.Rules.All.ToList();
        foreach (var isIt in (Predicate<FormatRule>[])[r => ReferenceEquals(r, rule), r => r.IsSame(rule, inOrder: true), r => r.IsSame(rule)])
        {
            if (all.FindIndex(isIt) is >= 0 and var i)
            {
                return i;
            }
        }
        throw new ArgumentException("not a rule of this sheet", nameof(rule));
    }

    // ---- As the file holds them ----

    private static readonly Dictionary<Comparison, (string Name, string Sign)> Comparisons = new()
    {
        [Comparison.Greater] = ("greaterThan", ">"), [Comparison.AtLeast] = ("greaterThanOrEqual", ">="), [Comparison.Less] = ("lessThan", "<"), [Comparison.AtMost] = ("lessThanOrEqual", "<="),
        [Comparison.Equal] = ("equal", "="), [Comparison.NotEqual] = ("notEqual", "<>"), [Comparison.Between] = ("between", ""), [Comparison.NotBetween] = ("notBetween", ""),
    };

    private (XElement Rule, XElement? Newer) Write(Sheet sheet, RuleDraft d, CellPos at)
    {
        var n = sheet.N;
        var cell = at.ToString();
        XElement Rule(string type, params object?[] content) => new(n + "cfRule", [new XAttribute("type", type), .. content]);
        XElement Formula(string text) => new(n + "formula", text);
        XElement Limit(string type, double? value = null) => new(n + "cfvo", new XAttribute("type", type), value is { } v ? new XAttribute("val", v) : null);
        XElement Color(XName name, Rgb c) => new(name, new XAttribute("rgb", "FF" + c.Hex));
        XElement TextRule(string type, string kind, Func<string, string> formula)
        {
            if (d.Text.Length == 0)
            {
                throw new EditRefusedException("refused.ruleText");
            }
            return Rule(type, new XAttribute("operator", kind), new XAttribute("text", d.Text), Formula(formula(Quoted(d.Text))));
        }
        switch (d.Kind)
        {
            case RuleKind.Cell:
            {
                var ordered = d.Comparison is not (Comparison.Equal or Comparison.NotEqual);
                var first = Operand(sheet, d.First, at, ordered);
                var second = d.Comparison is Comparison.Between or Comparison.NotBetween ? Operand(sheet, d.Second, at, ordered) : null;
                if (second is not null && double.TryParse(first, NumberStyles.Float, CultureInfo.InvariantCulture, out var low) && double.TryParse(second, NumberStyles.Float, CultureInfo.InvariantCulture, out var high) && low > high)
                {
                    (first, second) = (second, first);
                }
                // See FormatRule.Compared: headings and empty cells must not count as large or small numbers.
                var guarded = d.Comparison switch
                {
                    Comparison.Greater or Comparison.AtLeast or Comparison.Less or Comparison.AtMost => $"AND(ISNUMBER({cell}),{cell}{Comparisons[d.Comparison].Sign}{first})",
                    Comparison.Equal when first == "0" => $"AND(ISNUMBER({cell}),{cell}=0)",
                    Comparison.NotEqual => $"AND({cell}<>\"\",{cell}<>{first})",
                    Comparison.Between => $"AND(ISNUMBER({cell}),{cell}>={first},{cell}<={second})",
                    _ => null,
                };
                return guarded is not null ? (Rule("expression", Formula(guarded)), null)
                    : (Rule("cellIs", new XAttribute("operator", Comparisons[d.Comparison].Name), Formula(first), second is null ? null : Formula(second)), null);
            }
            case RuleKind.Formula:
            {
                var text = d.First.Trim();
                if (text.Length == 0)
                {
                    throw new EditRefusedException("refused.ruleValue");
                }
                return (Rule("expression", Formula(Printer.Print(ReadFormula(sheet, text, at), FormulaSyntax.InFile, at.Row, at.Col))), null);
            }
            case RuleKind.Contains:
                return (TextRule("containsText", "containsText", t => $"NOT(ISERROR(SEARCH({t},{cell})))"), null);
            case RuleKind.NotContains:
                return (TextRule("notContainsText", "notContains", t => $"ISERROR(SEARCH({t},{cell}))"), null);
            case RuleKind.BeginsWith:
                return (TextRule("beginsWith", "beginsWith", t => $"LEFT({cell},LEN({t}))={t}"), null);
            case RuleKind.EndsWith:
                return (TextRule("endsWith", "endsWith", t => $"RIGHT({cell},LEN({t}))={t}"), null);
            case RuleKind.Blanks:
                return (Rule("containsBlanks", Formula($"LEN(TRIM({cell}))=0")), null);
            case RuleKind.NotBlanks:
                return (Rule("notContainsBlanks", Formula($"LEN(TRIM({cell}))>0")), null);
            case RuleKind.Errors:
                return (Rule("containsErrors", Formula($"ISERROR({cell})")), null);
            case RuleKind.NotErrors:
                return (Rule("notContainsErrors", Formula($"NOT(ISERROR({cell}))")), null);
            case RuleKind.Period:
                return (Rule("timePeriod", new XAttribute("timePeriod", d.Period), Formula(PeriodFormula(d.Period, cell))), null);
            case RuleKind.Top:
                if (d.Rank < 1 || d.Rank > (d.Percent ? 100 : 1000))
                {
                    throw new EditRefusedException("refused.ruleRank");
                }
                return (Rule("top10", d.Percent ? new XAttribute("percent", 1) : null, d.Low ? new XAttribute("bottom", 1) : null, new XAttribute("rank", d.Rank)), null);
            case RuleKind.Average:
                return (Rule("aboveAverage", d.Low ? new XAttribute("aboveAverage", 0) : null), null);
            case RuleKind.Duplicate:
                return (Rule("duplicateValues"), null);
            case RuleKind.Unique:
                return (Rule("uniqueValues"), null);
            case RuleKind.Scale:
                return (Rule("colorScale", new XElement(n + "colorScale", Limit("min"), d.Colors.Count > 2 ? Limit("percentile", 50) : null, Limit("max"), d.Colors.Select(c => Color(n + "color", c)))), null);
            case RuleKind.Bar:
            {
                // Both descriptions, as Excel writes them: the newer one knows negative values and plain colours.
                var x = FormatRule.X14;
                var id = RuleEdit.NewId();
                var show = d.ShowValue ? null : new XAttribute("showValue", 0);
                return (Rule("dataBar", new XElement(n + "dataBar", show, Limit("min"), Limit("max"), Color(n + "color", d.Colors[0])),
                        new XElement(n + "extLst", new XElement(n + "ext", new XAttribute("uri", FormatRule.IdExtension), new XAttribute(XNamespace.Xmlns + "x14", x.NamespaceName), new XElement(x + "id", id)))),
                    new XElement(x + "cfRule", new XAttribute("type", "dataBar"), new XAttribute("id", id),
                        new XElement(x + "dataBar", new XAttribute("minLength", 0), new XAttribute("maxLength", 100), show is null ? null : new XAttribute(show), new XAttribute("gradient", 0),
                            new XElement(x + "cfvo", new XAttribute("type", "autoMin")), new XElement(x + "cfvo", new XAttribute("type", "autoMax")), Color(x + "negativeFillColor", new Rgb(0xF0877D)), Color(x + "axisColor", Rgb.Black))));
            }
            case RuleKind.Icons:
                var count = d.Icons[0] - '0';
                return (Rule("iconSet", new XElement(n + "iconSet", new XAttribute("iconSet", d.Icons), d.ShowValue ? null : new XAttribute("showValue", 0), d.ReverseIcons ? new XAttribute("reverse", 1) : null,
                    Enumerable.Range(0, count).Select(i => Limit("percent", Math.Round(100.0 * i / count))))), null);
            default:
                throw new ArgumentException(d.Kind.ToString(), nameof(d));
        }
    }

    private static string Quoted(string text) => "\"" + text.Replace("\"", "\"\"") + "\"";

    /// <summary>The formulas Excel writes for these rules, for programs that do not know them.</summary>
    private static string PeriodFormula(string period, string cell) => period switch
    {
        "yesterday" => $"FLOOR({cell},1)=TODAY()-1",
        "tomorrow" => $"FLOOR({cell},1)=TODAY()+1",
        "last7Days" => $"AND(TODAY()-FLOOR({cell},1)<=6,FLOOR({cell},1)<=TODAY())",
        "lastMonth" => $"AND(MONTH({cell})=MONTH(EDATE(TODAY(),0-1)),YEAR({cell})=YEAR(EDATE(TODAY(),0-1)))",
        "thisMonth" => $"AND(MONTH({cell})=MONTH(TODAY()),YEAR({cell})=YEAR(TODAY()))",
        "nextMonth" => $"AND(MONTH({cell})=MONTH(EDATE(TODAY(),0+1)),YEAR({cell})=YEAR(EDATE(TODAY(),0+1)))",
        "thisWeek" => $"AND(TODAY()-ROUNDDOWN({cell},0)<=WEEKDAY(TODAY())-1,ROUNDDOWN({cell},0)-TODAY()<=7-WEEKDAY(TODAY()))",
        "lastWeek" => $"AND(TODAY()-ROUNDDOWN({cell},0)>=(WEEKDAY(TODAY())),TODAY()-ROUNDDOWN({cell},0)<(WEEKDAY(TODAY())+7))",
        "nextWeek" => $"AND(ROUNDDOWN({cell},0)-TODAY()>(7-WEEKDAY(TODAY())),ROUNDDOWN({cell},0)-TODAY()<=(14-WEEKDAY(TODAY())))",
        _ => $"FLOOR({cell},1)=TODAY()",
    };

    /// <summary>A formula typed by the user. Excel takes a file for damaged when a rule has a table, a list in brackets or another workbook in it.</summary>
    private Node ReadFormula(Sheet sheet, string typed, CellPos at, string refusal = "refused.ruleFormula")
    {
        var tree = Typed.Read(Book, sheet, typed, Syntax, at.Row, at.Col).Tree!;
        CheckFence(tree, sheet);
        return Rewriter.Any(tree, n => n is TableNode or ArrayNode or BinaryNode { Op: Op.Union or Op.Intersect } or AreaNode { Sheet.Book: not null } or NameNode { Sheet.Book: not null } or CallNode { Sheet: not null }) ? throw new EditRefusedException(refusal) : tree;
    }

    /// <summary>A value typed by the user as a part of a formula in the file.</summary>
    /// <param name="number">Texts are neither larger nor smaller than numbers: only a number or a formula makes sense.</param>
    /// <param name="refusal">What to say about a formula that cannot stand here.</param>
    private string Operand(Sheet sheet, string typed, CellPos at, bool number, string refusal = "refused.ruleFormula")
    {
        typed = typed.Trim();
        if (typed.Length == 0)
        {
            throw new EditRefusedException("refused.ruleValue");
        }
        if (IsFormula(typed))
        {
            var tree = ReadFormula(sheet, typed, at, refusal);
            var text = Printer.Print(tree, FormulaSyntax.InFile, at.Row, at.Col);
            return tree is BinaryNode ? "(" + text + ")" : text;
        }
        var v = InputParser.Parse(typed, Book.Culture, Book.Date1904, Book.Now()).Value;
        if (number && !v.IsNumber)
        {
            // "B3" without the "=" sign: that one cell.
            return A1.TryCell(typed, out var row, out var col) ? $"${A1.Col(col)}${row + 1}" : throw new EditRefusedException("refused.ruleNumber");
        }
        return v.Kind switch
        {
            ValueKind.Number => Printer.Number(v.Number),
            ValueKind.Bool => v.Bool ? "TRUE" : "FALSE",
            ValueKind.Error => Errors.Name(v.Error, false),
            _ => Quoted(v.Text),
        };
    }

    // ---- Back to what the user gave ----

    /// <summary>A formula of a rule as it can be typed: a plain value, or a formula with the "=" sign.</summary>
    public string RuleValue(Sheet sheet, FormatRule rule, Node tree)
    {
        while (tree is ParenNode p)
        {
            tree = p.Arg;
        }
        CellValue? plain = tree switch
        {
            NumberNode n => n.Value,
            UnaryNode { Op: '-', Arg: NumberNode n } => -n.Value,
            TextNode t => t.Value,
            BoolNode b => b.Value,
            _ => null,
        };
        if (plain is not { } v)
        {
            return "=" + Printer.Print(tree, Syntax, rule.Origin.Row, rule.Origin.Col);
        }
        return v.IsText ? NeedsQuote(v.Text) ? "'" + v.Text : v.Text : InputText(v, Book.Styles[StyleOf(sheet, rule)]);
    }

    /// <summary>The format of the first filled cell a rule is for: limits are shown as its values are.</summary>
    private static int StyleOf(Sheet sheet, FormatRule rule) =>
        rule.Areas.SelectMany(a => sheet.Cells.In(Eval.Trim(sheet, a)).Where(c => c.Cell.Formula is not null || c.Cell.Constant.IsNumber).Take(1)).Select(c => c.Cell.Style).FirstOrDefault();

    /// <summary>The rule as the user could have given it; null when it has something that cannot be given here.</summary>
    public RuleDraft? Draft(Sheet sheet, FormatRule rule)
    {
        var draft = new RuleDraft(rule.Kind) { Look = rule.Look };
        if (rule.Stop)
        {
            return null;
        }
        switch (rule.Kind)
        {
            case RuleKind.Cell or RuleKind.Formula:
                if (rule.Compared is { } c)
                {
                    return draft with { Kind = RuleKind.Cell, Comparison = c.Comparison, First = RuleValue(sheet, rule, c.First), Second = c.Second is { } second ? RuleValue(sheet, rule, second) : "" };
                }
                return rule.Kind == RuleKind.Formula && rule.Tree(0) is { } tree ? draft with { First = "=" + Printer.Print(tree, Syntax, rule.Origin.Row, rule.Origin.Col) } : null;
            case RuleKind.Contains or RuleKind.NotContains or RuleKind.BeginsWith or RuleKind.EndsWith:
                return rule.Text.Length > 0 ? draft with { Text = rule.Text } : null;
            case RuleKind.Period:
                return draft with { Period = rule.Period };
            case RuleKind.Top:
                return draft with { Rank = rule.Rank, Percent = rule.Percent, Low = rule.Low };
            case RuleKind.Average:
                return rule.Deviations == 0 && !rule.OrAverage ? draft with { Low = rule.Low } : null;
            case RuleKind.Scale:
                return rule.Scale!.Stops is [{ At.Kind: LimitKind.Lowest }, .., { At.Kind: LimitKind.Highest }] stops && (stops.Count == 2 || stops[1].At is { Kind: LimitKind.Percentile, Text: "50" }) ? draft with { Colors = [.. stops.Select(s => s.Color)] } : null;
            case RuleKind.Bar:
                return rule.Bar is { Low.Kind: LimitKind.Lowest or LimitKind.AutoLowest, High.Kind: LimitKind.Highest or LimitKind.AutoHighest, FromRight: false } bar ? draft with { Colors = [bar.Color], ShowValue = bar.ShowValue } : null;
            case RuleKind.Icons:
                return rule.Icons is { Own: null } icons && icons.Limits.Select((l, i) => l is { Kind: LimitKind.Percent, Inclusive: true } && double.TryParse(l.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var at) && Math.Abs(at - 100.0 * i / icons.Limits.Count) <= 1).All(x => x)
                    ? draft with { Icons = icons.Set, ReverseIcons = icons.Reverse, ShowValue = icons.ShowValue } : null;
            case RuleKind.Unknown:
                return null;
            default:
                return draft;
        }
    }

    // ---- Rules go with their cells ----

    private void PasteRules(Clip clip, Sheet sheet, Area target, int down, int across, List<int>? rows, bool transpose, bool checks, bool rules = true)
    {
        var source = clip.Area;
        if (rules && (RuleEdit.Concerns(clip.Xml, source) || RuleEdit.Concerns(sheet.Xml, target)))
        {
            var edit = new RuleEdit(Book, sheet);
            edit.Take(clip.Sheet, clip.Xml, source, target, Map, transpose ? (tree, _, _) => TurnOver(tree) : null);
            edit.Save();
        }
        if (checks)
        {
            PasteChecks(clip, sheet, target, Map, transpose);
        }

        IEnumerable<Area> Map(Area a)
        {
            var part = a.Move(-source.Row1, -source.Col1);
            if (rows is not null)
            {
                // Hidden rows were left out, the rest has closed up.
                int first = rows.FindIndex(r => r >= part.Row1), last = rows.FindLastIndex(r => r <= part.Row2);
                if (first < 0 || last < first)
                {
                    return [];
                }
                part = part with { Row1 = first, Row2 = last };
            }
            return RuleEdit.Repeat(transpose ? new Area(part.Col1, part.Row1, part.Col2, part.Row2) : part, down, across, target.TopLeft, target);
        }
    }

    private void FillRules(Sheet sheet, Area source, Area area)
    {
        if (!RuleEdit.Concerns(sheet.Xml, source) && !RuleEdit.Concerns(sheet.Xml, area))
        {
            return;
        }
        var edit = new RuleEdit(Book, sheet);
        edit.Take(sheet, sheet.Xml, source, area, a => RuleEdit.Repeat(a.Move(-source.Row1, -source.Col1), source.Rows, source.Cols, source.TopLeft, area));
        edit.Save();
    }

    private void ClearRules(Sheet sheet, Area area)
    {
        if (RuleEdit.Concerns(sheet.Xml, area))
        {
            var edit = new RuleEdit(Book, sheet);
            edit.Clear(area);
            edit.Save();
        }
    }

    /// <summary>Rules go along with cut cells, and fixed references of rules follow the cells they point to.</summary>
    private void MoveRules(Sheet from, Area source, Sheet sheet, Area target, Func<Sheet, Area, (Sheet, Area)?> map)
    {
        static bool Fixed(AreaNode a) => a.Row1.Abs && a.Col1.Abs && a.Row2.Abs && a.Col2.Abs;
        foreach (var s in Book.Sheets.Where(s => s.IsWorksheet && (FormatRule.Containers(s.Xml).Any() || CellCheck.Elements(s.Xml).Any())).ToList())
        {
            var xml = new XmlReferences(Book, null, (tree, a, b) => Rewriter.Rewrite(tree, n => n is AreaNode r && Fixed(r) ? Rewriter.Follow(n, Book, a, b, map) : n)) { RulesOnly = true }.Map(s);
            if (!ReferenceEquals(xml, s.Xml))
            {
                Book.SetXml(s, xml);
                var written = new RuleEdit(Book, s);
                if (written.Renew())
                {
                    written.Save();
                }
                var checks = new CheckEdit(Book, s);
                if (checks.Renew())
                {
                    checks.Save();
                }
            }
        }
        MoveChecks(from, source, sheet, target, Follow);
        if (!RuleEdit.Concerns(from.Xml, source) && !RuleEdit.Concerns(sheet.Xml, target))
        {
            return;
        }
        var before = from.Xml;
        int down = target.Row1 - source.Row1, right = target.Col1 - source.Col1;
        var edit = new RuleEdit(Book, sheet);
        if (from == sheet)
        {
            edit.Clear(source);
        }
        else if (RuleEdit.Concerns(before, source))
        {
            var left = new RuleEdit(Book, from);
            left.Clear(source);
            left.Save();
        }
        edit.Take(from, before, source, target, a => [a.Move(down, right)], Follow);
        edit.Save();

        // The fixed references have been seen to; the others mean the same cells as before, those that moved included.
        Node Follow(Node tree, CellPos a, CellPos b) => Rewriter.Rewrite(tree, n => n is AreaNode r
            ? Rewriter.Follow(n, Book, new Host(from, a.Row, a.Col), new Host(sheet, b.Row, b.Col), Fixed(r) ? (s, x) => (s, x) : map) : n);
    }
}
