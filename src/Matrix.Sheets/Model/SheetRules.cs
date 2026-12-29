// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Formulas;

namespace Matrix.Sheets.Model;

/// <summary>A bar in a cell; the numbers are shares of the cell's width, 0…1 from the left.</summary>
public readonly record struct CellBar(double From, double To, bool IsNegative, double? Axis, BarLook Look)
{
    public bool IsEmpty => To <= From;
}

public readonly record struct CellIcon(string Set, int Index);

/// <summary>How a cell looks once the rules have had their say.</summary>
/// <param name="Scaled">The background is one of a scale of colours: white is one of them as well, not just paper.</param>
/// <param name="Mixed">The background and the colour of the text were chosen in different places, so they may not suit each other.</param>
/// <param name="Change">What the rules themselves say; null when they only add a bar or an icon.</param>
public sealed record CellLook(CellStyle Style, CellBar? Bar, CellIcon? Icon, bool HidesValue, bool Scaled, bool Mixed, StyleChange? Change);

/// <summary>
/// The colouring rules of a sheet and what they give. Only the cells asked for are worked out; what needs a whole range
/// (the largest value, the average, how often something occurs) is worked out once and kept until the workbook changes.
/// </summary>
public sealed class SheetRules
{
    private readonly Sheet _sheet;
    private readonly Dictionary<long, CellLook?> _looks = [];
    private readonly Dictionary<FormatRule, RangeFacts> _facts = [];
    private (int Version, int Times, DateTime Day) _state;

    internal SheetRules(Sheet sheet)
    {
        _sheet = sheet;
        Xml = sheet.Xml;
        All = FormatRule.Read(sheet.Xml, sheet.Book.Styles);
    }

    /// <summary>What the rules were read from; when the sheet has another one, they are read again.</summary>
    internal XElement Xml { get; }

    /// <summary>The rules, the first one to be looked at first.</summary>
    public IReadOnlyList<FormatRule> All { get; }

    public bool IsEmpty => All.Count == 0;

    /// <summary>The look of a cell that a rule changes; null when none does.</summary>
    public CellLook? At(int row, int col)
    {
        if (All.Count == 0)
        {
            return null;
        }
        var state = (_sheet.Book.Calculator.Version, _sheet.Book.RuleTimes.Version, _sheet.Book.Now().Date);
        if (state != _state)
        {
            _state = state;
            _looks.Clear();
            _facts.Clear();
        }
        var key = Sheet.Key(row, col);
        if (_looks.TryGetValue(key, out var known))
        {
            return known;
        }
        if (_looks.Count > 200_000)
        {
            _looks.Clear();
        }
        return _looks[key] = Work(row, col);
    }

    private CellLook? Work(int row, int col)
    {
        StyleChange? change = null;
        CellBar? bar = null;
        CellIcon? icon = null;
        bool? hides = null;
        var value = CellValue.Empty;
        bool asked = false, scaled = false;
        FormatRule? filled = null, inked = null;
        foreach (var rule in All)
        {
            if (!rule.IsDrawn || !rule.Covers(row, col) || IsSlow(rule))
            {
                continue;
            }
            if (!asked)
            {
                value = _sheet.ValueAt(row, col);
                asked = true;
            }
            switch (rule.Kind)
            {
                case RuleKind.Scale:
                    if (change?.Fill is null && value.IsNumber && ColorOf(rule, value.Number) is { } color)
                    {
                        change = (change ?? new StyleChange()) with { Fill = color.Value };
                        scaled = true;
                        filled = rule;
                    }
                    continue;
                case RuleKind.Bar:
                    if (bar is null && value.IsNumber && BarOf(rule, value.Number) is { } b)
                    {
                        bar = b;
                        hides = hides == true || !b.Look.ShowValue;
                    }
                    continue;
                case RuleKind.Icons:
                    if (icon is null && value.IsNumber && IconOf(rule, value.Number) is { } i)
                    {
                        icon = i;
                        hides = hides == true || !rule.Icons!.ShowValue;
                    }
                    continue;
            }
            if (!Applies(rule, row, col, value))
            {
                continue;
            }
            if (rule.Look is { } look)
            {
                filled ??= look.Fill is null ? null : rule;
                inked ??= look.Color is null ? null : rule;
                change = change is null ? look : change.Before(look);
            }
            if (rule.Stop)
            {
                break;
            }
        }
        if (change is null && bar is null && icon is null)
        {
            return null;
        }
        var style = _sheet.BaseLook(row, col);
        return new CellLook(change is null ? style : style.Under(change), bar, icon is { Set: "NoIcons" } ? null : icon, hides == true, scaled, filled != inked, change);
    }

    // ---- Whether a rule applies ----

    /// <summary>Its formulas take too long, so it is not shown (<see cref="RuleTimes"/>).</summary>
    public bool IsSlow(FormatRule rule) => _sheet.Book.RuleTimes is { HasSlow: true } times && times.IsSlow(rule.Kind switch
    {
        RuleKind.Scale => [.. rule.Scale!.Stops.Select(s => s.At.Text)],
        RuleKind.Icons => [.. rule.Icons!.Limits.Select(l => l.Text)],
        RuleKind.Bar => [rule.Bar!.Low.Text, rule.Bar.High.Text],
        _ => rule.Formulas,
    });

    private bool Applies(FormatRule rule, int row, int col, CellValue value)
    {
        switch (rule.Kind)
        {
            case RuleKind.Blanks or RuleKind.NotBlanks when rule.Formulas.Count == 0:
                return (value.IsEmpty || value.IsText && string.IsNullOrWhiteSpace(value.Text)) == (rule.Kind == RuleKind.Blanks);
            case RuleKind.Errors or RuleKind.NotErrors when rule.Formulas.Count == 0:
                return value.IsError == (rule.Kind == RuleKind.Errors);
            case RuleKind.Period when rule.Formulas.Count == 0:
                return value.IsNumber && InPeriod(rule.Period, value.Number);
            case RuleKind.Contains or RuleKind.NotContains or RuleKind.BeginsWith or RuleKind.EndsWith when rule.Formulas.Count == 0:
                return HasText(rule, value);
            case RuleKind.Top:
                return value.IsNumber && FactsOf(rule).IsAmong(rule, value.Number);
            case RuleKind.Average:
                return value.IsNumber && FactsOf(rule) is { Count: > 0 } f && FromAverage(rule, value.Number, f);
            case RuleKind.Duplicate or RuleKind.Unique:
                return FactsOf(rule).TimesOf(value) is > 0 and var times && times > 1 == (rule.Kind == RuleKind.Duplicate);
            case RuleKind.Cell:
                return Compare(rule, row, col, value);
            default:
                return rule.Tree(0) is { } tree && Eval.ToBool(Run(rule.Formulas[0], tree, row, col)) is { IsBool: true, Bool: true };
        }
    }

    /// <summary>The first value of a formula; rules work everything out as array formulas do.</summary>
    private CellValue Run(string formula, Node tree, int row, int col)
    {
        try
        {
            return _sheet.Book.RuleTimes.TryRun(formula, () =>
            {
                var eval = new Eval(_sheet.Book, _sheet, row, col);
                var v = eval.Run(tree, true);
                return v.IsSingle ? v.Single : v.Lambda is not null ? ErrorCode.Value : eval.ToArray(v)[0, 0];
            }, out var found) ? found : ErrorCode.Num;
        }
        catch (Exception e) when (e is InsufficientExecutionStackException or FormulaLimitException)
        {
            return ErrorCode.Num;
        }
    }

    private bool Compare(FormatRule rule, int row, int col, CellValue value)
    {
        if (value.IsError || rule.Tree(0) is not { } tree)
        {
            return false;
        }
        var eval = new Eval(_sheet.Book, _sheet, row, col);
        var first = Run(rule.Formulas[0], tree, row, col);
        if (first.IsError)
        {
            return false;
        }
        var d = eval.Compare(value, first);
        switch (rule.Comparison)
        {
            case Comparison.Greater: return d > 0;
            case Comparison.AtLeast: return d >= 0;
            case Comparison.Less: return d < 0;
            case Comparison.AtMost: return d <= 0;
            case Comparison.Equal: return d == 0;
            case Comparison.NotEqual: return d != 0;
        }
        if (rule.Tree(1) is not { } other || Run(rule.Formulas[1], other, row, col) is not { IsError: false } second)
        {
            return false;
        }
        // The two limits may be given in either order.
        if (eval.Compare(first, second) > 0)
        {
            (d, second) = (eval.Compare(value, second), first);
        }
        return (d >= 0 && eval.Compare(value, second) <= 0) == (rule.Comparison == Comparison.Between);
    }

    private bool HasText(FormatRule rule, CellValue value)
    {
        var text = value.IsError ? null : new Eval(_sheet.Book, _sheet, 0, 0).ToText(value).Text;
        return rule.Kind switch
        {
            RuleKind.BeginsWith => text?.StartsWith(rule.Text, StringComparison.OrdinalIgnoreCase) == true,
            RuleKind.EndsWith => text?.EndsWith(rule.Text, StringComparison.OrdinalIgnoreCase) == true,
            _ => (text?.Contains(rule.Text, StringComparison.OrdinalIgnoreCase) == true) == (rule.Kind == RuleKind.Contains),
        };
    }

    /// <summary>The days as Excel's own formulas for these rules count them; its weeks begin on Sunday.</summary>
    private bool InPeriod(string period, double value)
    {
        var today = _sheet.Book.Now().Date;
        var day = Math.Floor(value) + (_sheet.Book.Date1904 ? Serial.Offset1904 : 0);
        double now = Serial.From(today), week = now - (int)today.DayOfWeek, month = Month(0);
        double Month(int step) => Serial.From(new DateTime(today.Year, today.Month, 1).AddMonths(step));
        return period switch
        {
            "today" => day == now,
            "yesterday" => day == now - 1,
            "tomorrow" => day == now + 1,
            "last7Days" => day > now - 7 && day <= now,
            "lastWeek" => day >= week - 7 && day < week,
            "thisWeek" => day >= week && day < week + 7,
            "nextWeek" => day >= week + 7 && day < week + 14,
            "lastMonth" => day >= Month(-1) && day < month,
            "thisMonth" => day >= month && day < Month(1),
            "nextMonth" => day >= Month(1) && day < Month(2),
            _ => false,
        };
    }

    private static bool FromAverage(FormatRule rule, double value, RangeFacts f)
    {
        var limit = f.Average + (rule.Low ? -1 : 1) * rule.Deviations * f.Deviation;
        var d = Eval.CompareNumbers(value, limit);
        return d == 0 ? rule.OrAverage : d < 0 == rule.Low;
    }

    // ---- What needs the whole range ----

    private RangeFacts FactsOf(FormatRule rule)
    {
        if (!_facts.TryGetValue(rule, out var f))
        {
            _facts[rule] = f = new RangeFacts(_sheet, rule.Areas);
        }
        return f;
    }

    private double? ValueOf(FormatRule rule, Limit limit, RangeFacts f)
    {
        double? Own() => double.TryParse(limit.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n
            : Parser.TryParse(limit.Text, FormulaSyntax.InFile, rule.Origin.Row, rule.Origin.Col, out var tree) && tree is not null && Run(limit.Text, tree, rule.Origin.Row, rule.Origin.Col) is { IsNumber: true } v ? v.Number : null;
        return limit.Kind switch
        {
            LimitKind.Lowest => f.Lowest,
            LimitKind.Highest => f.Highest,
            LimitKind.AutoLowest => Math.Min(0, f.Lowest),
            LimitKind.AutoHighest => Math.Max(0, f.Highest),
            LimitKind.Percent => Own() is { } p ? f.Lowest + (f.Highest - f.Lowest) * p / 100 : null,
            LimitKind.Percentile => Own() is { } p ? f.Percentile(p / 100) : null,
            _ => Own(),
        };
    }

    private double[]? LimitsOf(FormatRule rule, IEnumerable<Limit> limits)
    {
        var f = FactsOf(rule);
        if (f.Count == 0)
        {
            return null;
        }
        return f.Limits ??= [.. limits.Select(l => ValueOf(rule, l, f) ?? double.NaN)];
    }

    private Rgb? ColorOf(FormatRule rule, double value)
    {
        var stops = rule.Scale!.Stops;
        if (LimitsOf(rule, stops.Select(s => s.At)) is not { } at || at.Any(double.IsNaN))
        {
            return null;
        }
        if (value <= at[0])
        {
            return stops[0].Color;
        }
        for (var i = 1; i < at.Length; i++)
        {
            if (value <= at[i])
            {
                return at[i] > at[i - 1] ? StyleTable.Mix(stops[i - 1].Color, stops[i].Color, (value - at[i - 1]) / (at[i] - at[i - 1])) : stops[i].Color;
            }
        }
        return stops[^1].Color;
    }

    private CellBar? BarOf(FormatRule rule, double value)
    {
        var bar = rule.Bar!;
        if (LimitsOf(rule, [bar.Low, bar.High]) is not [var low, var high] || double.IsNaN(low) || double.IsNaN(high))
        {
            return null;
        }
        if (low > high)
        {
            (low, high) = (high, low);
        }
        double from, to, longest = bar.Longest / 100.0, shortest = Math.Min(bar.Shortest / 100.0, longest);
        double? axis = null;
        var negative = bar.HasAxis && value < 0;
        value = Math.Clamp(value, low, high);
        var middle = bar is { HasAxis: true, Axis: BarAxis.Middle };
        if (middle || bar is { HasAxis: true, Axis: BarAxis.Automatic } && low < 0 && high > 0)
        {
            // Bars of negative values go to the left from the axis, the others to the right.
            var most = Math.Max(Math.Abs(low), Math.Abs(high));
            var zero = middle ? 0.5 : -low / (high - low);
            var length = (middle ? most == 0 ? 0 : value / most * 0.5 : value / (high - low)) * longest;
            (from, to, axis) = (zero + Math.Min(0, length), zero + Math.Max(0, length), zero);
        }
        else
        {
            // When every value is negative, the longest bar is that of the smallest one, and they grow from the right.
            var down = bar is { HasAxis: true, Axis: BarAxis.Automatic } && high <= 0 && low < 0;
            var part = high == low ? 1 : (value - low) / (high - low);
            var length = shortest + (down ? 1 - part : part) * (longest - shortest);
            (from, to) = down ? (1 - length, 1.0) : (0.0, length);
        }
        if (bar.FromRight)
        {
            (from, to, axis) = (1 - to, 1 - from, 1 - axis);
        }
        return new CellBar(from, to, negative, axis, bar);
    }

    private CellIcon? IconOf(FormatRule rule, double value)
    {
        var icons = rule.Icons!;
        if (LimitsOf(rule, icons.Limits) is not { } at || at.Skip(1).Any(double.IsNaN))
        {
            return null;
        }
        var index = 0;
        for (var i = 1; i < at.Length; i++)
        {
            var d = Eval.CompareNumbers(value, at[i]);
            if (d > 0 || d == 0 && icons.Limits[i].Inclusive)
            {
                index = i;
            }
        }
        if (icons.Reverse)
        {
            index = at.Length - 1 - index;
        }
        return icons.Own is { } own ? new CellIcon(own[index].Set, own[index].Index) : new CellIcon(icons.Set, index);
    }

    /// <summary>The numbers of a rule's range. Errors in it are left out, so the other cells keep their colours.</summary>
    private sealed class RangeFacts
    {
        private readonly Sheet _sheet;
        private readonly IReadOnlyList<Area> _areas;
        private readonly double[] _numbers;
        private bool _sorted;
        private Dictionary<object, int>? _times;
        private double? _deviation;
        private double? _bound;

        public RangeFacts(Sheet sheet, IReadOnlyList<Area> areas)
        {
            _sheet = sheet;
            _areas = areas;
            _numbers = [.. Values().Where(v => v.IsNumber).Select(v => v.Number)];
            if (_numbers.Length > 0)
            {
                Lowest = _numbers.Min();
                Highest = _numbers.Max();
                Average = _numbers.Average();
            }
        }

        private IEnumerable<CellValue> Values()
        {
            for (var i = 0; i < _areas.Count; i++)
            {
                foreach (var (row, col, value) in _sheet.Book.Calculator.ValuesIn(_sheet, Eval.Trim(_sheet, _areas[i])))
                {
                    // A cell in two of the areas counts once.
                    var before = false;
                    for (var j = 0; j < i && !before; j++)
                    {
                        before = _areas[j].Contains(row, col);
                    }
                    if (!before)
                    {
                        yield return value;
                    }
                }
            }
        }

        public int Count => _numbers.Length;

        public double Lowest { get; }

        public double Highest { get; }

        public double Average { get; }

        public double Deviation => _deviation ??= Math.Sqrt(_numbers.Sum(n => (n - Average) * (n - Average)) / _numbers.Length);

        /// <summary>The limits of the rule as numbers.</summary>
        public double[]? Limits { get; set; }

        private double[] Sorted
        {
            get
            {
                if (!_sorted)
                {
                    Array.Sort(_numbers);
                    _sorted = true;
                }
                return _numbers;
            }
        }

        /// <summary>As PERCENTILE.INC.</summary>
        public double Percentile(double part)
        {
            var at = Math.Clamp(part, 0, 1) * (_numbers.Length - 1);
            var i = (int)at;
            return i + 1 < _numbers.Length ? Sorted[i] + (Sorted[i + 1] - Sorted[i]) * (at - i) : Sorted[i];
        }

        /// <summary>Whether a value is one of the largest or smallest; equal ones belong together.</summary>
        public bool IsAmong(FormatRule rule, double value)
        {
            if (_bound is null)
            {
                var count = Math.Clamp(rule.Percent ? (int)((long)_numbers.Length * rule.Rank / 100) : rule.Rank, 1, Math.Max(1, _numbers.Length));
                _bound = _numbers.Length == 0 ? double.NaN : rule.Low ? Sorted[count - 1] : Sorted[^count];
            }
            return rule.Low ? value <= _bound : value >= _bound;
        }

        /// <summary>How many times a value occurs; 0 for an empty cell.</summary>
        public int TimesOf(CellValue value)
        {
            if (_times is null)
            {
                // Kept only when it is complete: the user may call off what asks for it.
                var times = new Dictionary<object, int>();
                foreach (var v in Values())
                {
                    if (KeyOf(v) is { } k)
                    {
                        times[k] = times.GetValueOrDefault(k) + 1;
                    }
                }
                _times = times;
            }
            return KeyOf(value) is { } key ? _times.GetValueOrDefault(key) : 0;
        }

        /// <summary>Texts are the same in capitals and small letters, and a number is the same when it was entered as a text.</summary>
        private static object? KeyOf(CellValue v)
        {
            switch (v.Kind)
            {
                case ValueKind.Number:
                    return double.Parse(v.Number.ToString("G15", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
                case ValueKind.Text:
                    var t = v.Text;
                    // Longer numbers (cards, accounts) differ in digits a number cannot hold.
                    return t.Length == 0 ? null : t.Length <= 15 && (char.IsAsciiDigit(t[0]) || t[0] == '-') && double.TryParse(t, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n) && n.ToString("R", CultureInfo.InvariantCulture) == t ? n : t.ToUpperInvariant();
                case ValueKind.Bool:
                    return v.Bool;
                case ValueKind.Error:
                    return v.Error;
                default:
                    return null;
            }
        }
    }
}
