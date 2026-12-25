// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Pivots;

/// <summary>
/// A filter that goes by the names or days of a field ("begins with F", "this month") or by its results ("the ten largest", "above
/// 1000"). Where a table has several, each one works on what those before it have left.
/// </summary>
internal sealed record PivotFilter
{
    private enum Test : byte { Equal, NotEqual, Greater, AtLeast, Less, AtMost, Between, NotBetween, Begins, NotBegins, Ends, NotEnds, Contains, NotContains, Largest, Period }

    /// <summary>The number of the field.</summary>
    public required int Field { get; init; }

    /// <summary>For one that goes by results: which value; null for names and days.</summary>
    public int? Measure { get; init; }

    /// <summary>Written "percent", "sum" or "count" in the file.</summary>
    public string Type { get; private init; } = "";

    /// <summary>The ones with the largest results, not the smallest.</summary>
    public bool Top { get; init; } = true;

    /// <summary>How many of them; for the others the first number to compare with.</summary>
    public double Low { get; init; }

    public double High { get; init; }

    public string First { get; private init; } = "";

    public string Second { get; private init; } = "";

    public XElement? Xml { get; init; }

    private Test Kind { get; init; }

    public bool IsOfDays { get; private init; }

    /// <summary>The time of the day does not matter: a timeline goes by whole days.</summary>
    private bool OfWholeDays { get; init; }

    public bool IsOfResults => Measure is not null;

    /// <summary>The largest or smallest so many.</summary>
    public bool IsCount => Kind == Test.Largest && Type == "count";

    /// <summary>What a timeline lets through: the days from one to another, both of them included.</summary>
    /// <param name="field">The number of the field.</param>
    /// <param name="from">The first day, counted from 1900.</param>
    /// <param name="to">The last day.</param>
    public static PivotFilter Days(int field, double from, double to) => new() { Field = field, Type = from == to ? "dateEqual" : "dateBetween", Kind = from == to ? Test.Equal : Test.Between, IsOfDays = true, OfWholeDays = true, Low = from, High = to };

    public static PivotFilter Largest(int field, int count, bool top, int measure = 0) => new() { Field = field, Measure = measure, Type = "count", Kind = Test.Largest, Top = top, Low = count };

    // ---- Reading ----

    public static PivotFilter Read(XElement e)
    {
        static EditRefusedException Cannot() => new("pivot.cannot.filter");
        string type = PivotSetup.Text(e, "type") ?? "";
        var column = e.Descendants().Where(x => x.Name.LocalName == "filterColumn").ToList() is [var one] ? one : throw Cannot();
        var test = column.Elements().ToList() is [var t] ? t : throw Cannot();
        if (PivotSetup.Number(e, "fld") is not { } field || PivotSetup.Number(e, "mpFld") is >= 0 || e.Elements().Any(x => x.Name.LocalName is not ("autoFilter" or "extLst")))
        {
            throw Cannot();
        }
        var filter = new PivotFilter { Field = field, Type = type, Xml = e, First = TableInfo.Unescape(PivotSetup.Text(e, "stringValue1") ?? ""), Second = TableInfo.Unescape(PivotSetup.Text(e, "stringValue2") ?? "") };
        var measure = PivotSetup.Number(e, "iMeasureFld");
        if (type is "count" or "percent" or "sum")
        {
            return test.Name.LocalName == "top10" && measure is >= 0 && PivotSetup.Real(test, "val") is { } many && PivotSetup.Flag(test, "percent", false) == (type == "percent")
                ? filter with { Kind = Test.Largest, Measure = measure, Top = PivotSetup.Flag(test, "top", true), Low = many } : throw Cannot();
        }
        foreach (var (stem, days) in new[] { ("value", false), ("caption", false), ("date", true) })
        {
            if (!type.StartsWith(stem, StringComparison.Ordinal) || type == "dateToday" || TestOf(type[stem.Length..]) is not { } kind)
            {
                continue;
            }
            if (stem == "caption")
            {
                return PivotSetup.Text(e, "stringValue1") is not null ? filter with { Kind = kind } : throw Cannot();
            }
            var numbers = test.Name.LocalName == "customFilters" ? test.Elements().Select(x => PivotSetup.Real(x, "val")).ToList() : [];
            if (numbers.Count != (kind is Test.Between or Test.NotBetween ? 2 : 1) || numbers.Contains(null) || kind > Test.NotBetween || !days && measure is not >= 0)
            {
                throw Cannot();
            }
            return filter with { Kind = kind, IsOfDays = days, OfWholeDays = days && e.Descendants().Any(x => x.Name.LocalName == "pivotFilter" && PivotSetup.Flag(x, "useWholeDay", false)), Measure = days ? null : measure, Low = numbers[0]!.Value, High = numbers[^1]!.Value };
        }
        if (test.Name.LocalName == "dynamicFilter" && PivotSetup.Text(test, "type") == type)
        {
            if (Season(type) is not null)
            {
                return filter with { Kind = Test.Period, IsOfDays = true };
            }
            // What "last month" was when the table was worked out stands beside it.
            if (PivotSetup.Real(test, "val") is { } from && PivotSetup.Real(test, "maxVal") is { } to && PeriodAt(type, 0) is not null)
            {
                return filter with { Kind = Test.Period, IsOfDays = true, Low = from, High = to };
            }
        }
        throw Cannot();
    }

    private static Test? TestOf(string name) => name switch
    {
        "Equal" => Test.Equal, "NotEqual" => Test.NotEqual, "GreaterThan" or "NewerThan" => Test.Greater, "GreaterThanOrEqual" or "NewerThanOrEqual" => Test.AtLeast, "LessThan" or "OlderThan" => Test.Less, "LessThanOrEqual" or "OlderThanOrEqual" => Test.AtMost,
        "Between" => Test.Between, "NotBetween" => Test.NotBetween, "BeginsWith" => Test.Begins, "NotBeginsWith" => Test.NotBegins, "EndsWith" => Test.Ends, "NotEndsWith" => Test.NotEnds, "Contains" => Test.Contains, "NotContains" => Test.NotContains, _ => null,
    };

    /// <summary>The first and the last month of "M7" or "Q3", of whatever year.</summary>
    private static (int From, int To)? Season(string type) => type.Length is 2 or 3 && int.TryParse(type.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var n)
        ? type[0] == 'M' && n is >= 1 and <= 12 ? (n, n) : type[0] == 'Q' && n is >= 1 and <= 4 ? (3 * n - 2, 3 * n) : null : null;

    /// <summary>The days a word like "lastMonth" means on a day; the last one no longer belongs to them.</summary>
    private static (double From, double To)? PeriodAt(string type, double today)
    {
        today = Math.Floor(today);
        DateTime day = Serial.ToDateTime(Math.Max(1, today)) ?? new DateTime(1900, 1, 1);
        (double, double) Between(DateTime from, DateTime to) => (Serial.From(from), Serial.From(to));
        DateTime month = new(day.Year, day.Month, 1), quarter = new(day.Year, (day.Month - 1) / 3 * 3 + 1, 1), year = new(day.Year, 1, 1);
        // The weeks of Excel begin on Sunday.
        var week = today - (int)day.DayOfWeek;
        if (day.Year is < 1902 or > 9990)
        {
            // Only asked whether the word is known.
            month = quarter = year = new DateTime(2000, 1, 1);
        }
        return type switch
        {
            "today" => (today, today + 1), "yesterday" => (today - 1, today), "tomorrow" => (today + 1, today + 2),
            "thisWeek" => (week, week + 7), "lastWeek" => (week - 7, week), "nextWeek" => (week + 7, week + 14),
            "thisMonth" => Between(month, month.AddMonths(1)), "lastMonth" => Between(month.AddMonths(-1), month), "nextMonth" => Between(month.AddMonths(1), month.AddMonths(2)),
            "thisQuarter" => Between(quarter, quarter.AddMonths(3)), "lastQuarter" => Between(quarter.AddMonths(-3), quarter), "nextQuarter" => Between(quarter.AddMonths(3), quarter.AddMonths(6)),
            "thisYear" => Between(year, year.AddYears(1)), "lastYear" => Between(year.AddYears(-1), year), "nextYear" => Between(year.AddYears(1), year.AddYears(2)),
            "yearToDate" => (Serial.From(year), today + 1),
            _ => null,
        };
    }

    /// <summary>With the days its words mean today.</summary>
    /// <param name="today">Counted from 1900.</param>
    public PivotFilter On(double today) => Kind == Test.Period && Season(Type) is null && PeriodAt(Type, today) is var (from, to) ? this with { Low = from, High = to } : this;

    // ---- Using ----

    /// <summary>Whether an item stays, going by its name or day.</summary>
    /// <param name="item">What stands in the column.</param>
    /// <param name="name">What the table calls it.</param>
    public bool Keeps(PivotItem item, string name, Eval eval, bool date1904)
    {
        if (IsOfDays)
        {
            if (!item.IsDate)
            {
                return Kind is Test.NotEqual or Test.NotBetween;
            }
            var day = item.Value.Number + (date1904 ? Serial.Offset1904 : 0);
            day = OfWholeDays ? Math.Floor(day) : day;
            if (Kind == Test.Period)
            {
                return Season(Type) is var (first, last) ? Serial.Date(day).Month is var m && m >= first && m <= last : day >= Low && day < High;
            }
            return Compare(day.CompareTo(Low), day.CompareTo(High));
        }
        switch (Kind)
        {
            case Test.Begins or Test.NotBegins:
                return Wildcard.IsMatch(name, First + "*") == (Kind == Test.Begins);
            case Test.Ends or Test.NotEnds:
                return Wildcard.IsMatch(name, "*" + First) == (Kind == Test.Ends);
            case Test.Contains or Test.NotContains:
                return Wildcard.IsMatch(name, "*" + First + "*") == (Kind == Test.Contains);
            case Test.Equal or Test.NotEqual:
                return Wildcard.IsMatch(name, First) == (Kind == Test.Equal);
        }
        // Numbers are compared as numbers, and stand before every text.
        int To(string text)
        {
            CellValue other = double.TryParse(text, NumberStyles.Float, eval.Culture, out var n) ? n : text;
            return item.Value.IsNumber && other.IsNumber ? item.Value.Number.CompareTo(n) : item.Value.IsNumber ? other.IsText ? -1 : 0 : other.IsNumber ? 1 : eval.CompareText(name, text);
        }
        return Compare(To(First), Kind is Test.Between or Test.NotBetween ? To(Second) : 0);
    }

    private bool Compare(int low, int high) => Kind switch
    {
        Test.Equal => low == 0, Test.NotEqual => low != 0, Test.Greater => low > 0, Test.AtLeast => low >= 0, Test.Less => low < 0, Test.AtMost => low <= 0, Test.Between => low >= 0 && high <= 0, _ => low < 0 || high > 0,
    };

    /// <summary>Which of the results stay; those of the items of one group.</summary>
    public bool[] Keeps(IReadOnlyList<CellValue> results)
    {
        double Of(CellValue v) => v.IsNumber ? v.Number : 0;
        if (Kind != Test.Largest)
        {
            return [.. results.Select(r => !r.IsError && Compare(Of(r).CompareTo(Low), Of(r).CompareTo(High)))];
        }
        var way = Top ? -1 : 1;
        var order = Enumerable.Range(0, results.Count).Where(i => !results[i].IsError).OrderBy(i => way * Of(results[i])).ToList();
        var stay = new bool[results.Count];
        if (order.Count == 0)
        {
            return stay;
        }
        var goal = Type == "percent" ? Low / 100 * order.Sum(i => Of(results[i])) : Low;
        var sum = 0.0;
        for (var i = 0; i < order.Count; i++)
        {
            // Of several with the same result none is left out for its place alone.
            if (Type == "count" ? i >= Low && Of(results[order[i]]) != Of(results[order[i - 1]]) : i > 0 && sum >= goal)
            {
                break;
            }
            stay[order[i]] = true;
            sum += Of(results[order[i]]);
        }
        return stay;
    }

    // ---- Writing ----

    /// <param name="field">Where its field is now.</param>
    /// <param name="number">A number of its own among the filters.</param>
    public XElement Write(XNamespace n, int number)
    {
        if (Xml is null && IsOfDays)
        {
            XNamespace x15 = "http://schemas.microsoft.com/office/spreadsheetml/2010/11/main";
            XElement Limit(string? way, double day) => new(n + "customFilter", way is null ? null : new XAttribute("operator", way), new XAttribute("val", PivotSetup.Text(day)));
            return new XElement(n + "filter", new XAttribute("fld", Field), new XAttribute("type", Type), new XAttribute("evalOrder", -1), new XAttribute("id", number),
                new XElement(n + "autoFilter", new XAttribute("ref", "A1"), new XElement(n + "filterColumn", new XAttribute("colId", 0),
                    Kind == Test.Equal ? new XElement(n + "customFilters", Limit(null, Low)) : new XElement(n + "customFilters", new XAttribute("and", 1), Limit("greaterThanOrEqual", Low), Limit("lessThanOrEqual", High)))),
                new XElement(n + "extLst", new XElement(n + "ext", new XAttribute("uri", "{0605FD5F-26C8-4aeb-8148-2DB25E43C511}"), new XAttribute(XNamespace.Xmlns + "x15", x15), new XElement(x15 + "pivotFilter", new XAttribute("useWholeDay", 1)))));
        }
        if (Xml is null)
        {
            return new XElement(n + "filter", new XAttribute("fld", Field), new XAttribute("type", "count"), new XAttribute("evalOrder", -1), new XAttribute("id", number), new XAttribute("iMeasureFld", Measure ?? 0),
                new XElement(n + "autoFilter", new XAttribute("ref", "A1"), new XElement(n + "filterColumn", new XAttribute("colId", 0), new XElement(n + "top10", Top ? null : new XAttribute("top", 0), new XAttribute("val", PivotSetup.Text(Low)), new XAttribute("filterVal", PivotSetup.Text(Low))))));
        }
        var e = new XElement(Xml);
        e.SetAttributeValue("fld", Field);
        if (Measure is { } m)
        {
            e.SetAttributeValue("iMeasureFld", m);
        }
        if (Kind == Test.Period && Season(Type) is null && e.Descendants().FirstOrDefault(x => x.Name.LocalName == "dynamicFilter") is { } days)
        {
            days.SetAttributeValue("val", PivotSetup.Text(Low));
            days.SetAttributeValue("maxVal", PivotSetup.Text(High));
        }
        return e;
    }
}
