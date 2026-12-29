// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Pivots;

/// <summary>How the days or the numbers of a column are put together. Days may also be put together by sevens (<see cref="PivotBy.Step"/>).</summary>
public enum PivotUnit { Months, Quarters, Years, Days, Hours, Minutes, Seconds, Ranges }

/// <summary>
/// Items put together: days by month, numbers by ranges, or any of them as the user has chosen by hand. The first and the last item of
/// days and ranges are for what lies before and after the limits.
/// </summary>
internal sealed class PivotGroup
{
    /// <summary>More groups than Excel has items for.</summary>
    private const int Most = 32_000;

    private static readonly string[] Patterns = ["yyyy.MM.dd", "yyyy. MM. dd.", "yyyy-MM-dd", "M/d/yyyy", "dd/MM/yyyy", "dd.MM.yyyy", "d.M.yyyy", "dd-MM-yyyy", "yyyy/MM/dd", "yyyy. M. d.", "MM/dd/yyyy", "d/MM/yyyy", "yyyy/M/d", "d-M-yyyy", "d/M/yyyy", "yy.MM.dd"];

    /// <summary>Null when they were put together by hand.</summary>
    public required PivotUnit? Unit { get; init; }

    /// <summary>The cache field whose items are put together.</summary>
    public required int Base { get; init; }

    /// <summary>The names of the groups; those put together by hand may be numbers or days that stand alone.</summary>
    public required IReadOnlyList<PivotItem> Items { get; init; }

    /// <summary>The first and the last day or number.</summary>
    public double Start { get; init; }

    public double End { get; init; }

    /// <summary>How many days or how much belongs to one group.</summary>
    public double Step { get; init; } = 1;

    public bool AutoStart { get; init; } = true;

    public bool AutoEnd { get; init; } = true;

    /// <summary>By hand: the group of each item of the column, by its number.</summary>
    public IReadOnlyList<int>? Parts { get; init; }

    public bool ByHand => Parts is not null;

    public bool OfDays => Unit is not (null or PivotUnit.Ranges);

    /// <summary>Days put together by sevens or the like, not each of the year by itself.</summary>
    private bool ManyDays => Unit == PivotUnit.Days && Step > 1;

    public string TextOf(int item) => Items[item].Value.IsText ? Items[item].Value.Text : Items[item].Value.ToString();

    private int Last => Items.Count - 1;

    /// <summary>Which of the groups a value belongs to; -1 for one that is none of them.</summary>
    /// <param name="value">What stands in the column.</param>
    /// <param name="number">Its number among the different ones.</param>
    /// <param name="date1904">Whether days are counted from 1904.</param>
    public int Of(PivotItem value, int number, bool date1904)
    {
        if (Parts is not null)
        {
            return number < Parts.Count ? Parts[number] : -1;
        }
        if (!value.Value.IsNumber || value.IsDate != OfDays)
        {
            return -1;
        }
        var v = value.Value.Number;
        if (Unit == PivotUnit.Ranges)
        {
            if (v < Start)
            {
                return 0;
            }
            var at = Math.Floor((Exact(v) - Exact(Start)) / Exact(Step));
            return v > End ? Last : (int)Math.Min(at + 1, Last - 1);
        }
        // The limits stand in the file in whole seconds.
        const double Second = 1.0 / 86400;
        if (v < Start - Second)
        {
            return 0;
        }
        if (v > End + Second)
        {
            return Last;
        }
        var day = Math.Floor(v + Second / 2);
        var second = (int)Math.Round((v - day) * 86400);
        switch (Unit)
        {
            case PivotUnit.Hours:
                return second / 3600 + 1;
            case PivotUnit.Minutes:
                return second / 60 % 60 + 1;
            case PivotUnit.Seconds:
                return second % 60 + 1;
            case PivotUnit.Days when ManyDays:
                return Math.Min(Last, (int)((day - Math.Floor(Start)) / Step) + 1);
        }
        var (year, month, date) = Serial.Date(day + (date1904 ? Serial.Offset1904 : 0));
        switch (Unit)
        {
            case PivotUnit.Months:
                return month;
            case PivotUnit.Quarters:
                return (month + 2) / 3;
            case PivotUnit.Days:
                // The 1st of March is the 61st day of every year.
                return new DateTime(2000, month, date).DayOfYear;
        }
        var name = year.ToString(CultureInfo.InvariantCulture);
        for (var i = 1; i < Last; i++)
        {
            if (Items[i].Value is { IsText: true } t && t.Text == name)
            {
                return i;
            }
        }
        throw new EditRefusedException("pivot.cannot.groups");
    }

    /// <summary>What a group is called on the sheet, where the name the file has for it says little; null when it says enough. Excel finds items again by the names it gives itself, so the file has to have these.</summary>
    internal string? NameFor(int item) => Unit == PivotUnit.Quarters && item is >= 1 and <= 4 && Items[item].Value is { IsText: true } v && v.Text == $"N.év{item}" ? $"{item}. negyedév" : null;

    /// <summary>Tenths and hundredths have to come out as the user sees them.</summary>
    private static decimal Exact(double v) => Math.Abs(v) < 1e15 ? (decimal)v : throw new EditRefusedException("pivot.cannot.groups");

    private static PivotItem Text(string text) => new(text);

    /// <summary>The groups for days or numbers that reach from one to another.</summary>
    /// <param name="before">What the table had: its own limits, the names of its months and the way it writes days are kept.</param>
    public static PivotGroup Make(PivotUnit unit, double step, int field, double first, double last, bool whole, bool date1904, CultureInfo culture, PivotGroup? before = null)
    {
        double start = before is { AutoStart: false } ? before.Start : first, end = before is { AutoEnd: false } ? before.End : last;
        bool autoStart = before?.AutoStart ?? true, autoEnd = before?.AutoEnd ?? true;
        if (unit == PivotUnit.Ranges)
        {
            return new PivotGroup { Unit = unit, Base = field, Step = step, Items = [.. Ranges(start, end, step, whole, culture).Select(Text)], Start = start, End = end, AutoStart = autoStart, AutoEnd = autoEnd };
        }
        if (before is null && unit == PivotUnit.Days && step == 7)
        {
            // A new table by weeks begins on a Monday, whatever day comes first in the list.
            start = Math.Floor(first) - ((int)Math.Floor(first) + (date1904 ? (int)Serial.Offset1904 : 0) + 5) % 7;
            autoStart = false;
        }
        if (autoEnd && end == Math.Floor(end))
        {
            end++;
        }
        var by = date1904 ? Serial.Offset1904 : 0;
        var pattern = before is null ? null : PatternOf(before, by, culture);
        string Day(double serial) => pattern is not null && Serial.ToDateTime(Math.Floor(serial) + by) is { } d ? d.ToString(pattern, CultureInfo.InvariantCulture) : NumberFormat.For(BuiltInFormats.ShortDate).Format(Math.Floor(serial), culture, date1904).Text;
        IEnumerable<string> Known(IEnumerable<string> usual) => before is not null && before.Unit == unit && !before.ManyDays ? before.Items.Skip(1).SkipLast(1).Select(i => i.Value.Text) : usual;
        IEnumerable<string> Weeks()
        {
            var count = Math.Ceiling((Math.Floor(end) + (autoEnd && last == Math.Floor(last) ? 0 : 1) - Math.Floor(start)) / step);
            for (var i = 0; i < Math.Clamp(count, 1, Most); i++)
            {
                var from = Math.Floor(start) + i * step;
                // The last one ends with the data.
                yield return Day(from) + " - " + Day(Math.Min(from + step - 1, Math.Max(from, Math.Floor(end))));
            }
        }
        var middle = unit switch
        {
            // Those the file has are kept, whatever language they are in.
            PivotUnit.Months => Known(Enumerable.Range(1, 12).Select(m => culture.DateTimeFormat.GetMonthName(m))),
            PivotUnit.Quarters => Known(Enumerable.Range(1, 4).Select(q => culture.TwoLetterISOLanguageName == "hu" ? $"N.év{q}" : $"Qtr{q}")),
            PivotUnit.Days when step > 1 => Weeks(),
            PivotUnit.Days => Known(Enumerable.Range(0, 366).Select(d => new DateTime(2000, 1, 1).AddDays(d).ToString("dd.MMM", culture))),
            PivotUnit.Hours => Known(Enumerable.Range(0, 24).Select(h => h.ToString(CultureInfo.InvariantCulture))),
            PivotUnit.Minutes or PivotUnit.Seconds => Known(Enumerable.Range(0, 60).Select(m => ":" + m.ToString("00", CultureInfo.InvariantCulture))),
            _ => Years(Serial.Date(start + by).Year, Serial.Date((autoEnd ? Math.Floor(last) : end) + by).Year),
        };
        return new PivotGroup { Unit = unit, Base = field, Step = step, Items = [Text("<" + Day(start)), .. middle.Select(Text), Text(">" + Day(end))], Start = start, End = end, AutoStart = autoStart, AutoEnd = autoEnd };

        static IEnumerable<string> Years(int from, int to) => Enumerable.Range(from, Math.Clamp(to - from + 1, 1, Most)).Select(y => y.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>The names of ranges: "1-2", "3-4" for whole numbers, "0-0,5", "0,5-1" for others. The last one takes in the end when a range would begin there.</summary>
    private static IEnumerable<string> Ranges(double start, double end, double step, bool whole, CultureInfo culture)
    {
        decimal from = Exact(start), to = Exact(end), by = Exact(step);
        if (by <= 0 || to < from || (to - from) / by > Most)
        {
            throw new EditRefusedException("pivot.tooManyGroups");
        }
        string Name(decimal d) => d.ToString("0.############", culture);
        var count = Math.Max(1, (int)Math.Ceiling((to - from) / by));
        var last = from + count * by;
        yield return "<" + Name(from);
        for (var i = 0; i < count; i++)
        {
            var low = from + i * by;
            yield return Name(low) + "-" + Name(i == count - 1 && last == to ? to : low + by - (whole ? 1 : 0));
        }
        yield return ">" + Name(last);
    }

    /// <summary>How the table writes days: the pattern with which its limits come out.</summary>
    private static string? PatternOf(PivotGroup group, double by, CultureInfo culture)
    {
        if (Serial.ToDateTime(Math.Floor(group.Start) + by) is not { } first || Serial.ToDateTime(Math.Floor(group.End) + by) is not { } last || group.Items is not [{ Value: { IsText: true } low }, .., { Value: { IsText: true } high }])
        {
            return null;
        }
        // Where the end of the last week is told and not that of the data, the first limit has to do.
        bool Fits(string p) => low.Text == "<" + first.ToString(p, CultureInfo.InvariantCulture) && (group.ManyDays || high.Text == ">" + last.ToString(p, CultureInfo.InvariantCulture));
        return Patterns.Prepend(culture.DateTimeFormat.ShortDatePattern).FirstOrDefault(Fits) ?? CultureInfo.GetCultures(CultureTypes.SpecificCultures).Select(c => c.DateTimeFormat.ShortDatePattern).Distinct().FirstOrDefault(Fits);
    }

    // ---- In the file ----

    /// <summary>Reads what a cache field says about its groups; null when it only names the field that has them.</summary>
    public static PivotGroup? Read(XElement e, int number, PivotTable table, XElement? items)
    {
        static EditRefusedException Cannot(string why) => new("pivot.cannot." + why);
        var range = PivotData.Child(e, "rangePr");
        var parts = PivotData.Child(e, "discretePr");
        if (range is null && parts is null)
        {
            return PivotData.Child(e, "groupItems") is null ? null : throw Cannot("groups");
        }
        var book = table.Sheet.Book;
        var names = (PivotData.Child(e, "groupItems")?.Elements() ?? []).Select(x => PivotData.Read(x.Name.LocalName, (string?)x.Attribute("v"), book.Date1904)).ToList();
        var field = PivotSetup.Number(e, "base") ?? number;
        if (parts is not null)
        {
            var map = parts.Elements().Select(x => PivotSetup.Number(x, "v") ?? 0).ToList();
            var known = items?.Elements().Count() ?? 0;
            // The name of a group may be any text, but two of the same name could not be told apart.
            return range is null && map.Count == known && names.Count > 0 && map.All(m => m >= 0 && m < names.Count) && names.Distinct().Count() == names.Count
                ? new PivotGroup { Unit = null, Base = field, Items = names, Parts = map } : throw Cannot("groups");
        }
        var unit = PivotSetup.Text(range, "groupBy") switch
        {
            null or "range" => PivotUnit.Ranges, "months" => PivotUnit.Months, "quarters" => PivotUnit.Quarters, "years" => PivotUnit.Years, "days" => PivotUnit.Days, "hours" => PivotUnit.Hours, "minutes" => PivotUnit.Minutes, "seconds" => PivotUnit.Seconds,
            _ => throw Cannot("groups"),
        };
        var step = PivotSetup.Real(range, "groupInterval") ?? 1;
        bool autoStart = PivotSetup.Flag(range, "autoStart", true), autoEnd = PivotSetup.Flag(range, "autoEnd", true);
        if (names.Count < 3 || step <= 0 || names.Any(n => !n.Value.IsText))
        {
            throw Cannot("groups");
        }
        if (unit == PivotUnit.Ranges)
        {
            if (PivotSetup.Real(range, "startNum") is not { } low || PivotSetup.Real(range, "endNum") is not { } high)
            {
                throw Cannot("groups");
            }
            var made = new PivotGroup { Unit = unit, Base = field, Items = names, Start = low, End = high, Step = step, AutoStart = autoStart, AutoEnd = autoEnd };
            // The names tell whether the program understands the limits; decimal points may be those of another language.
            return names.Select(n => n.Value.Text).ToList() is var texts && (made.IsNamed(texts, true, book.Culture) || made.IsNamed(texts, false, book.Culture) || made.IsNamed(texts, false, CultureInfo.InvariantCulture)) ? made : throw Cannot("groups");
        }
        if (names.Skip(1).SkipLast(1).Distinct().Count() < names.Count - 2)
        {
            // Two years of the same name could not be told apart once the table is worked out anew.
            throw Cannot("items");
        }
        var count = unit switch { PivotUnit.Months => 14, PivotUnit.Quarters => 6, PivotUnit.Days when step == 1 => 368, PivotUnit.Hours => 26, PivotUnit.Minutes or PivotUnit.Seconds => 62, _ => names.Count };
        if (PivotData.ReadDate(PivotSetup.Text(range, "startDate")) is not { } start || PivotData.ReadDate(PivotSetup.Text(range, "endDate")) is not { } end || names.Count != count || step != Math.Floor(step) || step > 1 && unit != PivotUnit.Days)
        {
            throw Cannot("groups");
        }
        var by = book.Date1904 ? Serial.Offset1904 : 0;
        var days = new PivotGroup { Unit = unit, Base = field, Items = names, Start = start - by, End = end - by, Step = step, AutoStart = autoStart, AutoEnd = autoEnd };
        // Weeks get other names when the list grows, so the way they are written has to be known.
        return !days.ManyDays || Make(unit, step, field, days.Start, days.AutoEnd && days.End == Math.Floor(days.End) ? days.End - 1 : days.End, false, book.Date1904, book.Culture, days).Items.Skip(1).SkipLast(1).SequenceEqual(names.Skip(1).SkipLast(1)) ? days : throw Cannot("groups");
    }

    private bool IsNamed(List<string> texts, bool whole, CultureInfo culture) => Ranges(Start, End, Step, whole, culture).SequenceEqual(texts);

    /// <summary>Whether ranges have names like "1-2" and not "1-3" for all from 1 to below 3.</summary>
    public bool IsWhole(CultureInfo culture) => Unit == PivotUnit.Ranges && Items.Select(i => i.Value.Text).ToList() is var texts && IsNamed(texts, true, culture);

    /// <summary>What the cache field says about them.</summary>
    /// <param name="parent">The field with the next larger groups of the same column.</param>
    public XElement Write(XNamespace n, int? parent, bool date1904)
    {
        var by = date1904 ? Serial.Offset1904 : 0;
        XElement how;
        if (Parts is not null)
        {
            how = new XElement(n + "discretePr", new XAttribute("count", Parts.Count), Parts.Select(p => new XElement(n + "x", new XAttribute("v", p))));
        }
        else
        {
            how = new XElement(n + "rangePr", AutoStart ? null : new XAttribute("autoStart", 0), AutoEnd ? null : new XAttribute("autoEnd", 0));
            if (Unit == PivotUnit.Ranges)
            {
                how.Add(new XAttribute("startNum", PivotSetup.Text(Start)), new XAttribute("endNum", PivotSetup.Text(End)), new XAttribute("groupInterval", PivotSetup.Text(Step)));
            }
            else
            {
                how.Add(new XAttribute("groupBy", Unit!.Value.ToString().ToLowerInvariant()), new XAttribute("startDate", PivotData.WriteDate(Start + by)), new XAttribute("endDate", PivotData.WriteDate(End + by)), Step == 1 ? null : new XAttribute("groupInterval", PivotSetup.Text(Step)));
            }
        }
        return new XElement(n + "fieldGroup", parent is { } p ? new XAttribute("par", p) : null, new XAttribute("base", Base), how, new XElement(n + "groupItems", new XAttribute("count", Items.Count), Items.Select(i =>
        {
            var (kind, v) = PivotData.Write(i, date1904);
            return new XElement(n + kind, v is null ? null : new XAttribute("v", v));
        })));
    }

    /// <summary>The same groups for a column that has other items by now; each new one is a group by itself, as in Excel.</summary>
    public PivotGroup With(int field, PivotColumn column)
    {
        var (items, parts) = (Items.ToList(), Parts!.ToList());
        for (var i = parts.Count; i < column.Items.Count; i++)
        {
            var at = items.IndexOf(column.Items[i]);
            if (at < 0)
            {
                at = items.Count;
                items.Add(column.Items[i]);
            }
            parts.Add(at);
        }
        return new PivotGroup { Unit = null, Base = field, Items = items, Parts = parts };
    }

    public PivotGroup On(int field) => new() { Unit = Unit, Base = field, Items = Items, Parts = Parts, Start = Start, End = End, Step = Step, AutoStart = AutoStart, AutoEnd = AutoEnd };
}
