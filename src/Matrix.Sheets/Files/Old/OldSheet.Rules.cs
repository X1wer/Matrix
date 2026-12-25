// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Files.Old;

/// <summary>Colouring rules, input rules, filters and tables.</summary>
internal sealed partial class OldSheet
{
    /// <summary>Rules for the same cells.</summary>
    private sealed class Block
    {
        public required List<Area> Areas { get; init; }

        /// <summary>The cell the formulas are written for.</summary>
        public (int Row, int Col) Home { get; init; }

        public List<Colouring> Rules { get; } = [];
    }

    private sealed class Colouring
    {
        public required XElement Xml { get; init; }

        public int? Look { get; set; }

        /// <summary>Which comes first; those of old programs count in the order of the file.</summary>
        public int Priority { get; set; }

        /// <summary>When it holds, those after it are not asked. In an old program that is always so.</summary>
        public bool Stops { get; set; } = true;
    }

    private static readonly string[] Comparisons = ["", "between", "notBetween", "equal", "notEqual", "greaterThan", "lessThan", "greaterThanOrEqual", "lessThanOrEqual"];

    private readonly List<Block> _blocks = [];
    private readonly List<XElement> _checks = [];
    private readonly SortedDictionary<int, (XElement? Filter, bool HidesArrow)> _filters = [];
    private readonly List<OldTable> _tables = [];
    private bool _hasFilter;

    /// <summary>How many arrows of filters and lists lie on the sheet at the most: old programs keep them among the objects.</summary>
    private int _arrows;
    private bool _isFiltered;
    private Block? _expected;

    private bool TakeRule(RecordReader r)
    {
        switch (r.Kind)
        {
            case 0x1B0: // CONDFMT
                TakeBlock(r);
                break;
            case 0x879: // CONDFMT12
                r.Skip(12);
                TakeBlock(r);
                break;
            case 0x1B1: // CF
                TakeColouring(r);
                break;
            case 0x87A: // CF12
                TakeNewColouring(r);
                break;
            case 0x87B: // CFEX
                TakeMore(r);
                break;
            case 0x1BE: // DV
                TakeCheck(r);
                break;
            case 0x1B2: // DVAL
                _arrows++;
                break;
            case 0x9B: // FILTERMODE
                _isFiltered = true;
                break;
            case 0x9D: // AUTOFILTERINFO
                _hasFilter = true;
                _arrows += r.Left >= 2 ? r.Short() : 0;
                break;
            case 0x9E: // AUTOFILTER
                {
                    int column = r.Short();
                    _filters[column] = (Condition(r), false);
                    break;
                }
            case 0x87E: // AUTOFILTER12
                TakeNewFilter(r);
                break;
            case 0x87F: // CONTINUEFRT12
                TakeChoice(r);
                break;
            case 0x872 or 0x878: // FEATURE11, FEATURE12
                TakeTable(r);
                break;
            case 0x877: // LIST12
                TakeTableStyle(r);
                break;
            default:
                return false;
        }
        return true;
    }

    // ---- Colouring rules ----

    private static List<Area> Areas(RecordReader r)
    {
        var all = new List<Area>();
        for (int i = 0, n = r.Short(); i < n && r.Left >= 8; i++)
        {
            all.Add(OldBook.Grown(r.Short(), r.Short(), r.Short(), r.Short()));
        }
        return all;
    }

    private void TakeBlock(RecordReader r)
    {
        r.Short();
        var id = r.Short() >> 1;
        int row = r.Short();
        r.Short();
        int col = r.Short();
        r.Short();
        var block = new Block { Home = (row, col & 0xFF), Areas = Areas(r) };
        _blocks.Add(block);
        _blocksById.TryAdd(id, block);
    }

    private string? FormulaFor((int Row, int Col) home, byte[] tokens) => book.Room(new OldFormula(tokens, [], book, OldPlace.Shared).Text(home.Row, home.Col));

    /// <summary>A comparison or a formula; null when it cannot be said in the new file.</summary>
    private XElement? Compared(Block block, int kind, int comparison, byte[] first, byte[] second)
    {
        if (FormulaFor(block.Home, first) is not { } one || kind is not (1 or 2) || kind == 1 && comparison is < 1 or > 8)
        {
            return null;
        }
        var two = kind == 1 && comparison <= 2 ? FormulaFor(block.Home, second) : null;
        return kind == 1 && comparison <= 2 && two is null ? null : new XElement(N + "cfRule", new XAttribute("type", kind == 1 ? "cellIs" : "expression"), kind == 1 ? new XAttribute("operator", Comparisons[comparison]) : null,
            new XElement(N + "formula", one), two is null ? null : new XElement(N + "formula", two));
    }

    private void Add(Block block, XElement? xml, int? look, int priority, bool stops)
    {
        if (xml is null)
        {
            Lose("rules");
        }
        // One that cannot be said keeps its place, for others are told by their numbers.
        block.Rules.Add(new Colouring { Xml = xml ?? new XElement(N + "cfRule"), Look = look, Priority = priority, Stops = stops });
    }

    private int _rules;

    private readonly Dictionary<int, Block> _blocksById = [];

    private void TakeColouring(RecordReader r)
    {
        if (_blocks.Count == 0)
        {
            return;
        }
        int kind = r.Byte(), comparison = r.Byte(), first = r.Short(), second = r.Short();
        var look = looks.Rule(r);
        r.Skip(Math.Max(0, r.Left - first - second));
        Add(_blocks[^1], Compared(_blocks[^1], kind, comparison, r.Bytes(first), r.Bytes(second)), look, ++_rules, true);
    }

    /// <summary>A rule of Excel 2007 and later: also scales, bars and signs.</summary>
    private void TakeNewColouring(RecordReader r)
    {
        var block = _expected ?? _blocks.LastOrDefault();
        _expected = null;
        if (block is null)
        {
            return;
        }
        r.Skip(12);
        int kind = r.Byte(), comparison = r.Byte(), first = r.Short(), second = r.Short();
        var look = NewLook(r);
        byte[] one = r.Bytes(first), two = r.Bytes(second);
        r.Skip(r.Short());
        var stops = (r.Byte() & 2) != 0;
        int priority = r.Short();
        r.Short();
        r.Skip(r.Byte());
        var xml = kind switch
        {
            1 or 2 => Compared(block, kind, comparison, one, two),
            3 => Scale(block, r),
            4 => Bar(block, r),
            5 => Topmost(r),
            6 => Signs(block, r),
            _ => null,
        };
        Add(block, xml, kind is 3 or 4 or 6 ? null : look, priority, stops);
    }

    private int? NewLook(RecordReader r)
    {
        var size = (int)Math.Min(r.Int(), int.MaxValue);
        if (size == 0)
        {
            r.Short();
            return null;
        }
        return size <= r.Left ? looks.Rule(r, size) : throw new ShortRecordException();
    }

    /// <summary>What Excel 2007 and later note beside an old rule: its place in the order, and its colours without the limits of the old list.</summary>
    private void TakeMore(RecordReader r)
    {
        r.Skip(12);
        var isNew = r.Int() != 0;
        var id = r.Short();
        var block = _blocksById.GetValueOrDefault(id);
        if (isNew)
        {
            // The rule itself follows.
            _expected = block;
            return;
        }
        int which = r.Short();
        r.Short();
        int priority = r.Short(), flags = r.Byte();
        var look = r.Byte() != 0 ? NewLook(r) : null;
        if (block is not null && which < block.Rules.Count)
        {
            var rule = block.Rules[which];
            (rule.Priority, rule.Stops, rule.Look) = (priority, (flags & 2) != 0, look ?? rule.Look);
        }
    }

    /// <summary>A limit of a scale, a bar or a sign: how it is told, and the value or the formula.</summary>
    private XElement Limit(Block block, RecordReader r)
    {
        int kind = r.Byte(), size = r.Short();
        var formula = size > 0 ? FormulaFor(block.Home, r.Bytes(size)) : null;
        string? value = size == 0 && kind is not (2 or 3) ? Text(r.Double()) : null;
        return new XElement(N + "cfvo", new XAttribute("type", kind switch { 1 => "num", 2 => "min", 3 => "max", 4 => "percent", 5 => "percentile", _ => "formula" }), (formula ?? value) is { } v ? new XAttribute("val", v) : null);
    }

    private XElement? Scale(Block block, RecordReader r)
    {
        r.Skip(3);
        int limits = r.Byte(), colors = r.Byte();
        r.Byte();
        var parts = new List<XElement?>();
        for (var i = 0; i < limits; i++)
        {
            parts.Add(Limit(block, r));
            r.Double();
        }
        for (var i = 0; i < colors; i++)
        {
            r.Double();
            parts.Add(looks.Color("color", 64, LongColor(r)));
        }
        return limits != colors || limits is < 2 or > 3 || parts.Contains(null) ? null : new XElement(N + "cfRule", new XAttribute("type", "colorScale"), new XElement(N + "colorScale", parts));
    }

    private XElement? Bar(Block block, RecordReader r)
    {
        r.Skip(3);
        int flags = r.Byte(), least = r.Byte(), most = r.Byte();
        var color = looks.Color("color", 64, LongColor(r));
        XElement from = Limit(block, r), to = Limit(block, r);
        return color is null ? null : new XElement(N + "cfRule", new XAttribute("type", "dataBar"),
            new XElement(N + "dataBar", least != 10 && least <= 100 ? new XAttribute("minLength", least) : null, most != 90 && most is > 0 and <= 100 ? new XAttribute("maxLength", most) : null, Off("showValue", (flags & 2) != 0), from, to, color));
    }

    private XElement? Signs(Block block, RecordReader r)
    {
        string[] sets = ["3Arrows", "3ArrowsGray", "3Flags", "3TrafficLights1", "3TrafficLights2", "3Signs", "3Symbols", "3Symbols2", "4Arrows", "4ArrowsGray", "4RedToBlack", "4Rating", "4TrafficLights", "5Arrows", "5ArrowsGray", "5Rating", "5Quarters"];
        r.Skip(3);
        int count = r.Byte(), set = r.Byte(), flags = r.Byte();
        var limits = new List<XElement>();
        for (var i = 0; i < count; i++)
        {
            var limit = Limit(block, r);
            limit.Add(Off("gte", r.Byte() == 0));
            r.Skip(4);
            limits.Add(limit);
        }
        return set >= sets.Length || count != sets[set][0] - '0' ? null : new XElement(N + "cfRule", new XAttribute("type", "iconSet"), new XElement(N + "iconSet", new XAttribute("iconSet", sets[set]), Off("showValue", (flags & 1) != 0), On("reverse", (flags & 4) != 0), limits));
    }

    private static XElement? Topmost(RecordReader r)
    {
        r.Skip(3);
        int flags = r.Byte(), rank = r.Short();
        return rank == 0 ? null : new XElement(N + "cfRule", new XAttribute("type", "top10"), On("percent", (flags & 2) != 0), On("bottom", (flags & 1) == 0), new XAttribute("rank", rank));
    }

    private IEnumerable<XElement> Rules()
    {
        var number = 0;
        var numbers = _blocks.SelectMany(b => b.Rules).Where(x => x.Xml.HasAttributes).OrderBy(x => x.Priority).ToDictionary(x => x, _ => ++number);
        foreach (var block in _blocks.Where(b => b.Areas.Count > 0))
        {
            var rules = block.Rules.Where(numbers.ContainsKey).ToList();
            if (rules.Count == 0)
            {
                continue;
            }
            foreach (var x in rules)
            {
                var isDrawn = (string?)x.Xml.Attribute("type") is "colorScale" or "dataBar" or "iconSet";
                x.Xml.Add(x.Look is { } look ? new XAttribute("dxfId", look) : null, new XAttribute("priority", numbers[x]), x.Stops && !isDrawn ? new XAttribute("stopIfTrue", 1) : null);
            }
            yield return new XElement(N + "conditionalFormatting", new XAttribute("sqref", string.Join(' ', block.Areas.Select(A1.Range))), rules.Select(x => x.Xml));
        }
    }

    // ---- Input rules ----

    private void TakeCheck(RecordReader r)
    {
        var flags = r.Int();
        string Words() => r.Text() is var s && s == "\0" ? "" : s;
        string promptTitle = Words(), errorTitle = Words(), prompt = Words(), error = Words();
        int size = r.Short();
        r.Short();
        var first = r.Bytes(size);
        size = r.Short();
        r.Short();
        var second = r.Bytes(size);
        var areas = Areas(r);
        if (areas.Count == 0)
        {
            return;
        }
        string[] kinds = ["none", "whole", "decimal", "list", "date", "time", "textLength", "custom"], comparisons = ["between", "notBetween", "equal", "notEqual", "greaterThan", "lessThan", "greaterThanOrEqual", "lessThanOrEqual"];
        int kind = (int)(flags & 15), comparison = (int)(flags >> 20 & 15), style = (int)(flags >> 4 & 7);
        var home = (areas.Min(a => a.Row1), areas.Min(a => a.Col1));
        var one = first.Length > 0 ? FormulaFor(home, first) : null;
        var two = second.Length > 0 ? FormulaFor(home, second) : null;
        if (kind >= kinds.Length || comparison >= comparisons.Length || first.Length > 0 && one is null || second.Length > 0 && two is null)
        {
            Lose("checks");
            return;
        }
        // A list that is written out has its entries divided by zeros. A new file divides them by commas, so entries with a comma ("1,5") need
        // an element of their own, which programs from 2010 on read.
        XElement? list = null;
        if ((flags & 0x80) != 0 && one is not null)
        {
            if (one.Contains(','))
            {
                XNamespace mc = "http://schemas.openxmlformats.org/markup-compatibility/2006", ac = "http://schemas.microsoft.com/office/spreadsheetml/2011/1/ac";
                var entries = one[1..^1].Split('\0').Select(e => e.Contains(',') || e.Contains('"') ? "\"" + e + "\"" : e);
                list = new XElement(mc + "AlternateContent", new XAttribute(XNamespace.Xmlns + "mc", mc), new XAttribute(XNamespace.Xmlns + "x12ac", ac),
                    new XElement(mc + "Choice", new XAttribute("Requires", "x12ac"), new XElement(ac + "list", string.Join(',', entries))), new XElement(mc + "Fallback", new XElement(N + "formula1", one.Replace('\0', ','))));
            }
            one = one.Replace('\0', ',');
        }
        XAttribute? Said(string name, string text) => text.Length > 0 ? new XAttribute(name, XText.Encode(text)) : null;
        _checks.Add(new XElement(N + "dataValidation", kind > 0 ? new XAttribute("type", kinds[kind]) : null, style is 1 or 2 ? new XAttribute("errorStyle", style == 1 ? "warning" : "information") : null,
            comparison > 0 && kind is not (0 or 3 or 7) ? new XAttribute("operator", comparisons[comparison]) : null, On("allowBlank", (flags & 0x100) != 0), On("showDropDown", (flags & 0x200) != 0), On("showInputMessage", (flags & 0x40000) != 0), On("showErrorMessage", (flags & 0x80000) != 0),
            Said("errorTitle", errorTitle), Said("error", error), Said("promptTitle", promptTitle), Said("prompt", prompt), new XAttribute("sqref", string.Join(' ', areas.Select(A1.Range))),
            list ?? (one is null ? null : new XElement(N + "formula1", one)), two is null ? null : new XElement(N + "formula2", two)));
    }

    private XElement? Checks() => _checks.Count == 0 ? null : new XElement(N + "dataValidations", new XAttribute("count", _checks.Count), _checks);

    // ---- Filters ----

    private static readonly string[] FilterSigns = ["", "lessThan", "equal", "lessThanOrEqual", "greaterThan", "notEqual", "greaterThanOrEqual"];

    private readonly record struct Wanted(int Kind, int Sign, double Number, int Letters);

    /// <param name="r">Stands in front of it.</param>
    /// <param name="length">Where the length of a text stands: programs before 2007 have it in another place.</param>
    private static Wanted ReadWanted(RecordReader r, int length = 4)
    {
        int kind = r.Byte(), sign = r.Byte();
        var data = r.Bytes(8);
        return new Wanted(kind, sign, kind == 2 ? Short(BitConverter.ToUInt32(data)) : kind == 4 ? BitConverter.ToDouble(data) : data[0], kind == 6 ? data[length] : 0);
    }

    /// <summary>What a column is filtered by, the way programs before 2007 know it; the reader stands behind the number of the column.</summary>
    private XElement? Condition(RecordReader r)
    {
        int flags = r.Short();
        Wanted first = ReadWanted(r), second = ReadWanted(r);
        string one = first.Letters > 0 ? r.Text(first.Letters) : "", two = second.Letters > 0 ? r.Text(second.Letters) : "";
        if ((flags & 0x10) != 0)
        {
            return new XElement(N + "top10", Off("top", (flags & 0x20) == 0), On("percent", (flags & 0x40) != 0), new XAttribute("val", flags >> 7), first.Kind is 2 or 4 ? new XAttribute("filterVal", Text(first.Number)) : null);
        }
        var isOr = (flags & 3) == 1;
        if (first.Kind == 0x0C && second.Kind == 0)
        {
            return new XElement(N + "filters", new XAttribute("blank", 1));
        }
        if (first.Kind == 0x0E && second.Kind == 0)
        {
            return new XElement(N + "customFilters", new XElement(N + "customFilter", new XAttribute("operator", "notEqual"), new XAttribute("val", " ")));
        }
        (Wanted, string)[] all = [.. ((Wanted, string)[])[(first, one), (second, two)]];
        all = [.. all.Where(w => w.Item1.Kind != 0)];
        if (all.Length == 0)
        {
            return null;
        }
        if (all.All(w => w.Item1 is { Kind: 6, Sign: 2 } && w.Item2.Length > 0 && !w.Item2.AsSpan().ContainsAny('*', '?', '~')) && (isOr || all.Length == 1))
        {
            return new XElement(N + "filters", all.Select(w => new XElement(N + "filter", new XAttribute("val", XText.Encode(w.Item2)))));
        }
        var parts = new List<XElement>();
        foreach (var (w, text) in all)
        {
            var value = w.Kind switch { 2 or 4 => Text(w.Number), 6 => XText.Encode(text), 8 => w.Number != 0 ? "TRUE" : "FALSE", _ => null };
            if (value is null || w.Sign is < 1 or > 6)
            {
                Lose("filters");
                return null;
            }
            parts.Add(new XElement(N + "customFilter", w.Sign != 2 ? new XAttribute("operator", FilterSigns[w.Sign]) : null, new XAttribute("val", value)));
        }
        return new XElement(N + "customFilters", parts.Count > 1 && !isOr ? new XAttribute("and", 1) : null, parts);
    }

    private (int Column, OldTable? Table, int Left)? _choices;

    /// <summary>A filter of Excel 2007 and later: any number of chosen values, which follow in records of their own.</summary>
    private void TakeNewFilter(RecordReader r)
    {
        _choices = null;
        r.Skip(12);
        int column = r.Short();
        var hides = r.Int() != 0;
        uint kind = r.Int(), special = r.Int(), count = r.Int(), dates = r.Int();
        r.Skip(6);
        var id = r.Int();
        var table = id is 0 or uint.MaxValue ? null : _tables.Find(t => t.Id == id);
        var all = table?.Filters ?? _filters;
        if (kind != 0 || special != 0 || dates != 0)
        {
            Lose("filters");
            all[column] = (null, hides);
            return;
        }
        if (count == 0)
        {
            all[column] = (all.GetValueOrDefault(column).Filter, hides);
            return;
        }
        all[column] = (new XElement(N + "filters"), hides);
        _choices = (column, table, (int)Math.Min(count, 10_000));
    }

    private void TakeChoice(RecordReader r)
    {
        if (_choices is not { Left: > 0 } now || (now.Table?.Filters ?? _filters)[now.Column].Filter is not { } filter)
        {
            return;
        }
        r.Skip(12);
        var w = ReadWanted(r, length: 0);
        var text = w.Letters > 0 ? r.Text(w.Letters) : "";
        _choices = now with { Left = now.Left - 1 };
        switch (w.Kind)
        {
            case 0x0C: filter.SetAttributeValue("blank", 1); break;
            case 6 when text.Length == 0: filter.SetAttributeValue("blank", 1); break;
            case 6: filter.Add(new XElement(N + "filter", new XAttribute("val", XText.Encode(text)))); break;
            case 2 or 4: filter.Add(new XElement(N + "filter", new XAttribute("val", Text(w.Number)))); break;
            case 8: filter.Add(new XElement(N + "filter", new XAttribute("val", w.Number != 0 ? "TRUE" : "FALSE"))); break;
            default: Lose("filters"); break;
        }
    }

    private static XElement FilterXml(Area area, IReadOnlyDictionary<int, (XElement? Filter, bool HidesArrow)> filters) =>
        new(N + "autoFilter", new XAttribute("ref", A1.Range(area)), filters.Where(f => f.Key < area.Cols && (f.Value.Filter is { } x && (x.HasElements || x.HasAttributes) || f.Value.HidesArrow))
            .Select(f => new XElement(N + "filterColumn", new XAttribute("colId", f.Key), On("hiddenButton", f.Value.HidesArrow), f.Value.Filter)));

    private XElement? Filter()
    {
        if (!_hasFilter || book.OwnArea("_xlnm._FilterDatabase", number) is not { } area)
        {
            return null;
        }
        return FilterXml(area, _filters);
    }

    // ---- Tables ----

    private sealed class OldTable
    {
        public uint Id { get; init; }

        public Area Area { get; init; }

        public string Name { get; set; } = "";

        public bool HasHead { get; init; }

        public bool HasTotals { get; init; }

        public bool HasFilter { get; init; }

        /// <summary>The names of the columns; only needed when they do not stand in the cells.</summary>
        public List<string> Columns { get; } = [];

        public SortedDictionary<int, (XElement? Filter, bool HidesArrow)> Filters { get; } = [];

        public string? Style { get; set; }

        public int StyleFlags { get; set; }
    }

    private void TakeTable(RecordReader r)
    {
        r.Skip(12);
        if (r.Short() != 5)
        {
            return;
        }
        r.Skip(5);
        int count = r.Short();
        r.Skip(6);
        if (count != 1 || _tables.Count == 1_000)
        {
            Lose("tables");
            return;
        }
        var area = OldBook.Grown(r.Short(), r.Short(), r.Short(), r.Short());
        var source = r.Int();
        uint id = r.Int(), head = r.Int(), totals = r.Int();
        r.Skip(12);
        var flags = r.Int();
        r.Skip(32);
        var table = new OldTable { Id = id, Area = area, HasHead = head != 0, HasTotals = totals != 0, HasFilter = (flags & 2) != 0, Name = r.Text() };
        _tables.Add(table);
        if (source != 0)
        {
            // Filled by a query or a server: the cells stay, the way to there does not.
            Lose("queries");
        }
        try
        {
            TakeTableColumns(r, table, flags);
        }
        catch (ShortRecordException)
        {
            // The names of the columns stand in the cells, too.
        }
    }

    private void TakeTableColumns(RecordReader r, OldTable table, uint flags)
    {
        const uint HasNameOfSource = 1 << 14, HasEntry = 1 << 20, IsSingle = 1 << 9;
        int count = r.Short();
        if ((flags & HasNameOfSource) != 0)
        {
            r.Text();
        }
        if ((flags & HasEntry) != 0)
        {
            r.Text();
        }
        for (var i = 0; i < count; i++)
        {
            r.Skip(16);
            var size = (int)Math.Min(r.Int(), int.MaxValue);
            r.Int();
            var own = r.Int();
            var sizeOfNew = (int)Math.Min(r.Int(), int.MaxValue);
            r.Int();
            var name = r.Text();
            if ((flags & IsSingle) == 0)
            {
                name = r.Text();
            }
            table.Columns.Add(name);
            r.Skip(size);
            r.Skip(sizeOfNew);
            if ((own & 1) != 0)
            {
                var filter = (int)Math.Min(r.Int(), int.MaxValue);
                r.Short();
                if (filter > 0)
                {
                    var rest = r.Left - filter;
                    r.Short();
                    table.Filters[i] = (Condition(r), false);
                    r.Skip(Math.Max(0, r.Left - rest));
                }
            }
            if ((own & 0x4) != 0 || table.HasHead is false)
            {
                // A map of XML, or a head that is not shown: what follows has yet another form.
                return;
            }
            if ((own & 0x8) != 0)
            {
                r.Skip(r.Short());
            }
            if ((own & 0x80) != 0)
            {
                r.Short();
                r.Skip(r.Short());
            }
            if ((own & 0x400) != 0)
            {
                r.Text();
            }
        }
    }

    private void TakeTableStyle(RecordReader r)
    {
        r.Skip(12);
        int kind = r.Short();
        var id = r.Int();
        if (_tables.Find(t => t.Id == id) is not { } table)
        {
            return;
        }
        if (kind == 1)
        {
            (table.StyleFlags, table.Style) = (r.Short(), r.Text());
        }
        else if (kind == 2)
        {
            table.Name = r.Text() is { Length: > 0 } name ? name : table.Name;
        }
    }

    /// <summary>
    /// What stands under a column of a table. The table has to say the same as the cell, or Excel takes the file for a damaged one; so it is
    /// the cell that is asked.
    /// </summary>
    private object?[] Total(int row, int col, Area rows)
    {
        if (WordsAt(row, col) is { } words)
        {
            return [new XAttribute("totalsRowLabel", TableInfo.Escape(words))];
        }
        if (CellAt(row, col) is not { Other: OldResult result } || result.Formula.Text(row, col) is not { } formula)
        {
            return [];
        }
        var column = A1.Cell(rows.Row1, col) + ":" + A1.Cell(rows.Row2, col);
        (int Number, string Name)[] known = [(101, "average"), (103, "count"), (102, "countNums"), (104, "max"), (105, "min"), (109, "sum"), (107, "stdDev"), (110, "var")];
        return Array.Find(known, k => formula.Replace("$", "", StringComparison.Ordinal) == "SUBTOTAL(" + k.Number.ToString(CultureInfo.InvariantCulture) + "," + column + ")").Name is { } name
            ? [new XAttribute("totalsRowFunction", name)] : [new XAttribute("totalsRowFunction", "custom"), new XElement(N + "totalsRowFormula", formula)];
    }

    /// <summary>The cells of the rows that tables ask for, by column; the last one counts where one is there twice.</summary>
    private readonly Dictionary<int, Dictionary<int, OldCell>> _lookedUp = [];

    private OldCell? CellAt(int row, int col)
    {
        if (!_lookedUp.TryGetValue(row, out var cells))
        {
            _lookedUp[row] = cells = [];
            foreach (var c in _rows.TryGetValue(row, out var known) ? known.Cells : [])
            {
                cells[c.Col] = c;
            }
        }
        return cells.TryGetValue(col, out var cell) ? cell : null;
    }

    /// <summary>The text of a cell; null when it holds none.</summary>
    private string? WordsAt(int row, int col)
    {
        if (CellAt(row, col) is not { Holds: not Holds.Nothing } cell)
        {
            return null;
        }
        return cell.Holds switch
        {
            Holds.CommonText => cell.Number < book.Texts.Count ? book.Texts[(int)cell.Number].Letters : null,
            Holds.Text => (cell.Other as OldText?)?.Letters,
            _ => null,
        };
    }

    /// <summary>
    /// Writes the tables. Excel takes a file with a table for a damaged one unless the names of its columns are exactly the texts of its first
    /// row, each of them another: where that is not so, the cells stay and the table goes.
    /// </summary>
    private XElement? Tables()
    {
        var list = new XElement(N + "tableParts");
        var taken = new List<Area>();
        if (_hasFilter && book.OwnArea("_xlnm._FilterDatabase", number) is { } filtered)
        {
            taken.Add(filtered);
        }
        foreach (var t in _tables)
        {
            // Tables lying over each other would have the same cells read again and again.
            var isFree = !taken.Exists(a => a.Overlaps(t.Area));
            var names = Enumerable.Range(0, isFree ? t.Area.Cols : 0).Select(i => t.HasHead ? WordsAt(t.Area.Row1, t.Area.Col1 + i) : t.Columns.ElementAtOrDefault(i)).ToList();
            var rows = t.Area.Rows - (t.HasHead ? 1 : 0) - (t.HasTotals ? 1 : 0);
            if (!isFree || names.Exists(n => n is not { Length: > 0 and <= 255 }) || names.Distinct(StringComparer.OrdinalIgnoreCase).Count() != names.Count || rows < 1 || _merges.Exists(m => m.Overlaps(t.Area))
                || !Formulas.ExcelRules.IsName(t.Name) || t.Name.Any(c => !(char.IsLetterOrDigit(c) || c is '_' or '.' or '\\')) || A1.TryCell(t.Name, out _, out _) || book.Names.Exists(n => string.Equals(n.Name, t.Name, StringComparison.OrdinalIgnoreCase)) || !book.Tables.Add(t.Name))
            {
                Lose("tables");
                continue;
            }
            taken.Add(t.Area);
            var last = t.Area.Row2;
            var xml = new XElement(N + "table", new XAttribute("id", book.Tables.Count), new XAttribute("name", t.Name), new XAttribute("displayName", t.Name), new XAttribute("ref", A1.Range(t.Area)), Off("headerRowCount", !t.HasHead),
                t.HasTotals ? new XAttribute("totalsRowCount", 1) : new XAttribute("totalsRowShown", 0),
                t.HasFilter && t.HasHead ? FilterXml(t.Area with { Row2 = t.HasTotals ? last - 1 : last }, t.Filters) : null,
                new XElement(N + "tableColumns", new XAttribute("count", names.Count), names.Select((n, i) =>
                {
                    var column = new XElement(N + "tableColumn", new XAttribute("id", i + 1), new XAttribute("name", TableInfo.Escape(n!)));
                    if (t.HasTotals)
                    {
                        column.Add(Total(last, t.Area.Col1 + i, t.Area with { Row1 = t.Area.Row1 + (t.HasHead ? 1 : 0), Row2 = last - 1 }));
                    }
                    return column;
                })),
                new XElement(N + "tableStyleInfo", t.Style is { Length: > 0 } style ? new XAttribute("name", style) : null, new XAttribute("showFirstColumn", t.StyleFlags & 1), new XAttribute("showLastColumn", t.StyleFlags >> 1 & 1),
                    new XAttribute("showRowStripes", t.StyleFlags >> 2 & 1), new XAttribute("showColumnStripes", t.StyleFlags >> 3 & 1)));
            var file = package.FreeName("xl/tables/table{0}.xml");
            package.Set(file, xml, "application/vnd.openxmlformats-officedocument.spreadsheetml.table+xml");
            list.Add(new XElement(N + "tablePart", new XAttribute(Sheet.RelNs + "id", package.AddRel(part, Sheet.RelNs.NamespaceName + "/table", file))));
        }
        if (!list.HasElements)
        {
            return null;
        }
        list.Add(new XAttribute("count", list.Elements().Count()));
        return list;
    }
}
