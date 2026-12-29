// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Formats;

namespace Matrix.Sheets.Charts;

/// <summary>An axis of numbers: where it begins and ends, and where its lines are.</summary>
/// <param name="Min">Its lowest number.</param>
/// <param name="Max">Its highest number.</param>
/// <param name="Step">The distance of its lines (on a logarithmic axis: how many powers).</param>
/// <param name="LogBase">Null on an even axis.</param>
/// <param name="Reversed">The highest number stands where the lowest usually does.</param>
public sealed record ValueScale(double Min, double Max, double Step, double? LogBase = null, bool Reversed = false)
{
    /// <summary>
    /// The limits Excel chooses (Microsoft's KB 214075): the end is the first line at least a twentieth of the spread above
    /// the highest value, and the axis begins at zero unless the values are close to each other. The distance of the
    /// lines is 1, 2 or 5 of some power of ten, so that not more of them are needed than there is room for.
    /// </summary>
    /// <param name="low">The lowest value.</param>
    /// <param name="high">The highest value.</param>
    /// <param name="axis">What the file prescribes.</param>
    /// <param name="full">The values are parts of a whole.</param>
    /// <param name="intervals">The most intervals that can be labelled readably.</param>
    /// <param name="tight">No room beyond the values: around a radar chart nothing is cut off, and Excel leaves none there either; nor over a surface.</param>
    /// <param name="near">The room beyond the values is a part of their own spread, also when the axis begins at zero: so it is in a box chart.</param>
    public static ValueScale For(double low, double high, ChartAxis axis, bool full, int intervals, bool tight = false, bool near = false)
    {
        intervals = Math.Clamp(intervals, 1, 20);
        if (axis.LogBase is { } b)
        {
            return Logarithmic(low, high, axis, b, intervals);
        }
        if (!(low <= high))
        {
            (low, high) = (0, 1);
        }
        // Farther apart than numbers can say no step would ever be long enough.
        const double Most = 4e307;
        double? Finite(double? v) => v is { } x ? Math.Clamp(x, -Most, Most) : null;
        (low, high) = (Math.Clamp(low, -Most, Most), Math.Clamp(high, -Most, Most));
        axis = axis with { Min = Finite(axis.Min), Max = Finite(axis.Max), Step = axis.Step is { } own && double.IsFinite(own) ? own : null };
        if (full)
        {
            // Hundredths of the whole; the axis ends exactly where the whole does.
            var (from, to) = (axis.Min ?? (low < 0 ? -1 : 0), axis.Max ?? (high > 0 || low >= 0 ? 1 : 0));
            return to > from ? new ValueScale(from, to, StepFor(axis.Step, to - from, intervals), null, axis.Reversed) : new ValueScale(0, 1, 0.2, null, axis.Reversed);
        }
        var spread = high - low;
        var beyond = tight ? 0 : 0.05;
        // Where the axis would have to begin and end without rounding.
        double bottom, top;
        // Where it begins at zero, the spread is counted from there (measured on 2026-12-28: 8, 24, 10 end at 30, not at 25).
        if (low >= 0)
        {
            bottom = high > 0 && spread > 0 && spread / high <= 1.0 / 6 ? low - (spread / 2) : 0;
            top = high + (beyond * (spread > 0 && (near || bottom > 0) ? spread : high));
        }
        else if (high <= 0)
        {
            top = spread > 0 && spread / -low <= 1.0 / 6 ? high + (spread / 2) : 0;
            bottom = low - (beyond * (spread > 0 && (near || top < 0) ? spread : -low));
        }
        else
        {
            (bottom, top) = (low - (beyond * spread), high + (beyond * spread));
        }
        if (bottom == 0 && top == 0)
        {
            top = 1;
        }
        // Ends given the wrong way round are taken the right way.
        var (first, last) = axis.Min > axis.Max ? (axis.Max, axis.Min) : (axis.Min, axis.Max);
        bottom = first ?? bottom;
        top = last ?? top;
        if (!(top > bottom))
        {
            // A prescribed end on the wrong side of the values: some room beyond it, so there is an axis at all.
            var some = Math.Max(Math.Abs(first ?? last ?? 1), 1);
            if (first is null)
            {
                bottom = top - some;
            }
            else
            {
                (top, last) = (bottom + some, null);
            }
        }
        if (bottom < 0 && top > 0)
        {
            // Zero is a line of its own: one interval could only hold both sides if it were endless.
            intervals = Math.Max(intervals, 2);
        }
        for (var step = axis.Step ?? NiceFrom((top - bottom) / intervals); ; step = NiceAfter(step))
        {
            var (min, max) = (first ?? Down(bottom, step), last ?? Up(top, step));
            if ((max - min) / step <= intervals + 1e-9 || step == axis.Step && (max - min) / step <= 200)
            {
                return new ValueScale(min, max, step, null, axis.Reversed);
            }
        }
    }

    private static double StepFor(double? own, double spread, int intervals)
    {
        if (own is { } s && spread / s <= 200)
        {
            return s;
        }
        var step = NiceFrom(spread / intervals);
        while (spread / step > intervals + 1e-9)
        {
            step = NiceAfter(step);
        }
        return step;
    }

    private static ValueScale Logarithmic(double low, double high, ChartAxis axis, double b, int intervals)
    {
        if (!(low <= high))
        {
            (low, high) = (1, b);
        }
        double Power(double v) => Math.Log(v) / Math.Log(b);
        var from = axis.Min is > 0 and var own ? own : Math.Pow(b, Math.Floor(Power(low > 0 && double.IsFinite(low) ? low : 1) + 1e-9));
        var to = axis.Max is > 0 and var end ? end : Math.Pow(b, Math.Ceiling(Power(high > 0 && double.IsFinite(high) ? high : b) - 1e-9));
        if (!(to > from))
        {
            to = from * b;
        }
        if (!double.IsFinite(to) || !double.IsFinite(from))
        {
            // The next power is more than a number can be.
            (from, to) = (1, b);
        }
        return new ValueScale(from, to, Math.Max(1, Math.Ceiling((Power(to) - Power(from)) / intervals)), b, axis.Reversed);
    }

    private static double Down(double v, double step) => Clean(Math.Floor((v / step) + 1e-9) * step, step);

    private static double Up(double v, double step) => Clean(Math.Ceiling((v / step) - 1e-9) * step, step);

    /// <summary>0.30000000000000004 becomes 0.3.</summary>
    private static double Clean(double v, double step)
    {
        var digits = 2 - (int)Math.Floor(Math.Log10(step));
        return digits is >= 0 and <= 15 ? Math.Round(v, digits) : v;
    }

    /// <summary>The first of 1, 2, 5, 10, 20… that is not smaller.</summary>
    internal static double NiceFrom(double v)
    {
        if (!(v > 0) || !double.IsFinite(v))
        {
            return 1;
        }
        var power = Math.Pow(10, Math.Floor(Math.Log10(v)));
        foreach (var m in (ReadOnlySpan<double>)[1, 2, 5])
        {
            if (m * power >= v * (1 - 1e-9))
            {
                return Clean(m * power, power);
            }
        }
        return Clean(10 * power, power);
    }

    private static double NiceAfter(double step) => NiceFrom(step * 1.5);

    /// <summary>The numbers that get a line and a label.</summary>
    public IEnumerable<double> Ticks
    {
        get
        {
            if (LogBase is { } b)
            {
                var first = Math.Ceiling((Math.Log(Min) / Math.Log(b)) - 1e-9);
                if (Math.Pow(b, first) > Max * (1 + 1e-9))
                {
                    // No power between the ends: they say themselves where the axis is.
                    yield return Min;
                    yield return Max;
                    yield break;
                }
                for (var i = 0; i < 400; i++)
                {
                    var v = Math.Pow(b, first + (i * Step));
                    if (v > Max * (1 + 1e-9))
                    {
                        yield break;
                    }
                    yield return v;
                }
                yield break;
            }
            for (var i = 0; i < 400; i++)
            {
                var v = Min + (i * Step);
                if (v > Max + (Step * 1e-6))
                {
                    yield break;
                }
                yield return Clean(v, Step);
            }
        }
    }

    /// <summary>Where a number stands, from 0 (left or bottom) to 1; outside when the axis does not reach it.</summary>
    public double At(double v)
    {
        var t = LogBase is null ? (v - Min) / (Max - Min) : v <= 0 ? -1 : Math.Log(v / Min) / Math.Log(Max / Min);
        return Reversed ? 1 - t : t;
    }

    /// <summary>The number from which bars and areas grow: zero when the axis has it.</summary>
    public double Base => Math.Clamp(LogBase is null ? 0 : Min, Min, Max);
}

/// <summary>An axis of names or dates: a row of equal places, in some of which the marks stand.</summary>
/// <param name="Count">The number of places.</param>
/// <param name="Places">The place of every point.</param>
/// <param name="Labels">What stands at which place.</param>
/// <param name="Between">Marks stand in the middle of their places; otherwise the first and the last one stand at the ends.</param>
/// <param name="Reversed">The first place is where the last one usually is.</param>
public sealed record SlotScale(int Count, IReadOnlyList<double> Places, IReadOnlyList<(int Place, string Text)> Labels, bool Between, bool Reversed)
{
    /// <summary>The labels stand at regular dates; none of them may be left out just because another is.</summary>
    public bool IsDates { get; init; }

    /// <summary>Groups of categories: from which place to which, and their names, the innermost level first.</summary>
    public IReadOnlyList<IReadOnlyList<(int From, int To, string Text)>> Groups { get; init; } = [];

    /// <summary>On an axis of dates: the number of the first place, counted in days, months or years.</summary>
    public double First { get; init; }

    /// <summary>The width of a place, as a part of the axis.</summary>
    public double Slot => Between || Count < 2 ? 1.0 / Math.Max(1, Count) : 1.0 / (Count - 1);

    /// <summary>The middle of a place, from 0 to 1.</summary>
    public double At(double place)
    {
        var t = Between || Count < 2 ? (place + 0.5) / Math.Max(1, Count) : place / (Count - 1);
        return Reversed ? 1 - t : t;
    }

    /// <summary>The line before a place.</summary>
    public double Edge(double place)
    {
        var t = Between || Count < 2 ? place / Math.Max(1, Count) : place / (Count - 1);
        return Reversed ? 1 - t : t;
    }

    /// <summary>A place for every name, and some free ones before and behind them where a trend line needs them.</summary>
    public static SlotScale Names(int count, IReadOnlyList<string> texts, bool between, bool reversed, IReadOnlyList<IReadOnlyList<(int From, int To, string Text)>>? groups = null, int before = 0, int behind = 0) =>
        new(Math.Max(1, before + count + behind), [.. Enumerable.Range(before, count).Select(i => (double)i)], [.. texts.Take(count).Select((t, i) => (i + before, t))], between, reversed)
        {
            Groups = [.. (groups ?? []).Select(level => (IReadOnlyList<(int, int, string)>)[.. level.Select(g => (g.From + before, g.To + before, g.Text))])],
        };

    /// <summary>A place for every day, month or year between the first and the last date.</summary>
    /// <param name="dates">The date of every point.</param>
    /// <param name="axis">What the file prescribes.</param>
    /// <param name="between">Marks stand between the lines.</param>
    /// <param name="labels">The most labels there is room for.</param>
    /// <param name="date1904">The calendar of the workbook begins in 1904.</param>
    /// <param name="text">Writes a date.</param>
    /// <param name="ahead">So many places more behind the last date.</param>
    /// <param name="before">And before the first one.</param>
    public static SlotScale Dates(IReadOnlyList<double> dates, ChartAxis axis, bool between, int labels, bool date1904, Func<double, string> text, int ahead = 0, int before = 0)
    {
        var shift = date1904 ? Serial.Offset1904 : 0;
        var days = dates.Select(d => Math.Clamp(Math.Floor(d) + shift, 0, Serial.Max)).ToList();
        var unit = axis.BaseUnit ?? Closest(days);
        double Index(double day)
        {
            var (y, m, _) = Serial.Date(day);
            return unit switch { TimeUnit.Years => y, TimeUnit.Months => (y * 12) + m - 1, _ => day };
        }
        double First(double index) => unit switch
        {
            TimeUnit.Years => Serial.From((int)index, 1, 1) ?? 0,
            TimeUnit.Months => Serial.From((int)index / 12, ((int)index % 12) + 1, 1) ?? 0,
            _ => index,
        };
        var from = axis.Min is { } min ? Index(Math.Clamp(min + shift, 0, Serial.Max)) : Math.Max(unit == TimeUnit.Days ? 0 : Index(0), Index(days.Count > 0 ? days.Min() : 1) - before);
        var to = Math.Max(from, axis.Max is { } max ? Index(Math.Clamp(max + shift, 0, Serial.Max)) : Math.Min(Index(Serial.Max), Index(days.Count > 0 ? days.Max() : 1) + ahead));
        var count = (int)Math.Min(to - from + 1, 3_000_000);
        // Labels at every so many days, months or years: what the file says, or what there is room for.
        var stepUnit = axis.StepUnit ?? unit;
        var step = Math.Max(1, Math.Round(axis.Step ?? 1));
        var marks = Marks(stepUnit, step);
        if (axis.Step is null || marks.Count > Math.Max(labels, 1))
        {
            foreach (var (u, s) in Steps.Where(s => s.Unit >= unit && (axis.Step is null || s.Unit > stepUnit || s.Unit == stepUnit && s.Step > step)))
            {
                marks = Marks(u, s);
                if (marks.Count <= Math.Max(labels, 1))
                {
                    break;
                }
            }
        }
        return new SlotScale(Math.Max(1, count), [.. days.Select(d => Index(d) - from)], marks, between, axis.Reversed) { IsDates = true, First = from - (unit == TimeUnit.Days ? shift : 0) };

        List<(int, string)> Marks(TimeUnit u, double every)
        {
            var list = new List<(int, string)>();
            var (y, m, d) = Serial.Date(First(from));
            for (var i = 0; list.Count <= 1000; i++)
            {
                var day = u switch
                {
                    TimeUnit.Years => Moved(y + (i * every), m, d),
                    TimeUnit.Months => Moved(y + Math.Floor((m - 1 + (i * every)) / 12), (int)((m - 1 + (i * every)) % 12) + 1, d),
                    _ => First(from) + (i * every),
                };
                if (day is not { } at || Index(at) > from + count - 1)
                {
                    break;
                }
                list.Add(((int)(Index(at) - from), text(at - shift)));
            }
            return list;
        }

        // The 31st of a shorter month is its last day.
        static double? Moved(double year, int month, int day) => year > 9999 ? null : Serial.From((int)year, month, Math.Min(day, DateTime.DaysInMonth((int)Math.Max(1, year), month)));
    }

    private static readonly (TimeUnit Unit, double Step)[] Steps =
    [
        (TimeUnit.Days, 1), (TimeUnit.Days, 2), (TimeUnit.Days, 7), (TimeUnit.Days, 14), (TimeUnit.Months, 1), (TimeUnit.Months, 2), (TimeUnit.Months, 3), (TimeUnit.Months, 6),
        (TimeUnit.Years, 1), (TimeUnit.Years, 2), (TimeUnit.Years, 5), (TimeUnit.Years, 10), (TimeUnit.Years, 20), (TimeUnit.Years, 50), (TimeUnit.Years, 100), (TimeUnit.Years, 500), (TimeUnit.Years, 5000),
    ];

    /// <summary>The unit in which the dates still differ: days, months when no two are in the same one, or years.</summary>
    private static TimeUnit Closest(List<double> days)
    {
        var sorted = days.Distinct().Order().ToList();
        var least = double.MaxValue;
        for (var i = 1; i < sorted.Count; i++)
        {
            least = Math.Min(least, sorted[i] - sorted[i - 1]);
        }
        return least == double.MaxValue ? TimeUnit.Days : least >= 365 ? TimeUnit.Years : least >= 28 ? TimeUnit.Months : TimeUnit.Days;
    }
}
