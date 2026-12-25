// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using Matrix.Sheets.Formats;

namespace Matrix.Sheets.Slicers;

/// <summary>What can be pressed in a slicer or a timeline.</summary>
public enum SlicePart { None, Item, Several, Clear, Back, On, Level }

/// <summary>A place in the window of a slicer.</summary>
/// <param name="Index">Which item, or which part of the time.</param>
public readonly record struct SliceBox(SlicePart Part, int Index, double X, double Y, double Width, double Height)
{
    public bool Contains(double x, double y) => x >= X && x < X + Width && y >= Y && y < Y + Height;
}

/// <summary>A part of the time on a timeline: a month, a year…</summary>
/// <param name="From">Its first day, counted from 1900.</param>
/// <param name="To">Its last day.</param>
/// <param name="Name">What stands at it.</param>
/// <param name="Above">What stands over the first of several that belong together: the year.</param>
/// <param name="IsOn">Some of its days are chosen.</param>
public sealed record TimePart(double From, double To, string Name, string Above, bool IsOn);

/// <summary>
/// Where everything is in the window of a slicer or a timeline. It knows nothing about the screen: all measures are those of the window at
/// normal size, and what is drawn and what is hit by the mouse come from the same boxes.
/// </summary>
public sealed class SlicerPicture
{
    /// <summary>The space around everything, the height of the heading, the side of a button in it, and the width of the strip for going on.</summary>
    public const double Pad = 6, Header = 30, Tool = 26, Strip = 22;
    private const double Gap = 3, TimeTop = 24, TimeName = 20, TimeAbove = 20;

    private SlicerPicture(double width, double height) => (Width, Height) = (width, height);

    public double Width { get; }

    public double Height { get; }

    /// <summary>The place of the heading; null when there is none.</summary>
    public SliceBox? Caption { get; private init; }

    /// <summary>What can be pressed, the items among them.</summary>
    public IReadOnlyList<SliceBox> Boxes { get; private init; } = [];

    /// <summary>The first item that is seen, and how many can be: in items, a whole number of rows.</summary>
    public int First { get; private init; }

    public int Seen { get; private init; }

    public int Count { get; private init; }

    /// <summary>There is more than can be seen at once.</summary>
    public bool Scrolls => Count > Seen;

    /// <summary>So many items stand beside each other.</summary>
    public int Columns { get; private init; } = 1;

    /// <summary>On a timeline: where the words stand that say which days are chosen, and the names of the parts and of the years.</summary>
    public SliceBox? Choice { get; private init; }

    public double NamesTop { get; private init; }

    public double AboveTop { get; private init; }

    public SliceBox? HitAt(double x, double y)
    {
        foreach (var b in Boxes)
        {
            if (b.Contains(x, y))
            {
                return b;
            }
        }
        return null;
    }

    /// <summary>The item nearest to a point, for a selection drawn with the mouse; -1 when none is seen.</summary>
    public int Nearest(double x, double y)
    {
        var best = (-1, double.MaxValue);
        foreach (var b in Boxes.Where(b => b.Part == SlicePart.Item))
        {
            double dx = Math.Max(0, Math.Max(b.X - x, x - b.X - b.Width)), dy = Math.Max(0, Math.Max(b.Y - y, y - b.Y - b.Height));
            best = (dx * dx) + (dy * dy) is var d && d < best.Item2 ? (b.Index, d) : best;
        }
        return best.Item1;
    }

    /// <param name="slicer">The slicer.</param>
    /// <param name="count">How many items it shows.</param>
    /// <param name="first">The item that should stand first.</param>
    /// <param name="width">The size of its window at normal size.</param>
    /// <param name="height">The size of its window at normal size.</param>
    public static SlicerPicture OfItems(Slicer slicer, int count, int first, double width, double height)
    {
        var boxes = new List<SliceBox>();
        var caption = Heading(slicer.ShowsHeader, width, boxes, several: true);
        var top = (caption is null ? Pad : Header) + 2;
        var row = Math.Clamp(slicer.RowHeight / 9525, 16, 200);
        var columns = Math.Clamp(slicer.Columns, 1, Math.Max(1, (int)((width - (2 * Pad)) / 24)));
        var rows = (count + columns - 1) / columns;
        var seen = Math.Max(1, (int)((height - top - Pad + Gap) / (row + Gap)));
        var scrolls = rows > seen;
        var firstRow = Math.Clamp(first / columns, 0, Math.Max(0, rows - seen));
        var room = width - (2 * Pad) - (scrolls ? Strip + 4 : 0);
        var wide = Math.Max(4, (room - ((columns - 1) * Gap)) / columns);
        for (var i = firstRow * columns; i < Math.Min(count, (firstRow + seen) * columns); i++)
        {
            boxes.Add(new SliceBox(SlicePart.Item, i, Pad + (i % columns * (wide + Gap)), top + (((i / columns) - firstRow) * (row + Gap)), wide, row));
        }
        if (scrolls)
        {
            // Two large halves are easier to hit than a narrow bar with arrows.
            var (x, half) = (width - Pad - Strip, (height - top - Pad - 3) / 2);
            if (half > 4)
            {
                boxes.Add(new SliceBox(SlicePart.Back, 0, x, top, Strip, half));
                boxes.Add(new SliceBox(SlicePart.On, 0, x, top + half + 3, Strip, half));
            }
        }
        return new SlicerPicture(width, height) { Caption = caption, Boxes = boxes, First = firstRow * columns, Seen = seen * columns, Count = count, Columns = columns };
    }

    /// <summary>How wide a part of the time is.</summary>
    private static double WidthOf(TimeLevel level) => level switch { TimeLevel.Years => 64, TimeLevel.Quarters => 54, TimeLevel.Months => 46, _ => 32 };

    /// <summary>The same for a timeline.</summary>
    public static SlicerPicture OfTime(Slicer slicer, int count, int first, double width, double height)
    {
        var boxes = new List<SliceBox>();
        var caption = Heading(slicer.ShowsHeader, width, boxes, several: false);
        var top = caption is null ? Pad : Header + 2;
        SliceBox? choice = null;
        if (slicer.ShowsChoice || slicer.ShowsLevel)
        {
            var level = slicer.ShowsLevel ? Math.Clamp((width - (2 * Pad)) * 0.42, 0, 110) : 0;
            choice = slicer.ShowsChoice ? new SliceBox(SlicePart.None, 0, Pad, top, Math.Max(0, width - (2 * Pad) - level), TimeTop) : null;
            if (slicer.ShowsLevel)
            {
                boxes.Add(new SliceBox(SlicePart.Level, 0, width - Pad - level, top, level, TimeTop));
            }
            top += TimeTop + 2;
        }
        var part = WidthOf(slicer.Level);
        var seen = Math.Max(1, (int)((width - (2 * Pad)) / part));
        var scrolls = count > seen;
        if (scrolls)
        {
            seen = Math.Max(1, (int)((width - (2 * Pad) - (2 * Strip) - 8) / part));
        }
        first = Math.Clamp(first, 0, Math.Max(0, count - seen));
        var left = Pad + (scrolls ? Strip + 4 : 0);
        var bars = top + TimeAbove + TimeName;
        var high = Math.Clamp(height - bars - Pad, 12, 44);
        for (var i = first; i < Math.Min(count, first + seen); i++)
        {
            // The names over the bars belong to them, too: a larger place to press.
            boxes.Add(new SliceBox(SlicePart.Item, i, left + ((i - first) * part), top + TimeAbove, part, TimeName + high));
        }
        if (scrolls)
        {
            boxes.Add(new SliceBox(SlicePart.Back, 0, Pad, top + TimeAbove, Strip, TimeName + high));
            boxes.Add(new SliceBox(SlicePart.On, 0, width - Pad - Strip, top + TimeAbove, Strip, TimeName + high));
        }
        return new SlicerPicture(width, height) { Caption = caption, Boxes = boxes, First = first, Seen = seen, Count = count, Choice = choice, AboveTop = top, NamesTop = top + TimeAbove };
    }

    /// <summary>The height of the bars below the names on a timeline.</summary>
    public static double BarTop(SliceBox part) => part.Y + TimeName;

    private static SliceBox? Heading(bool shown, double width, List<SliceBox> boxes, bool several)
    {
        if (!shown)
        {
            return null;
        }
        var x = width - Pad - Tool;
        boxes.Add(new SliceBox(SlicePart.Clear, 0, x, 3, Tool, Tool));
        if (several)
        {
            boxes.Add(new SliceBox(SlicePart.Several, 0, x -= Tool + 2, 3, Tool, Tool));
        }
        return new SliceBox(SlicePart.None, 0, Pad, 3, Math.Max(0, x - Pad - 4), Tool);
    }

    // ---- The time ----

    /// <summary>The time with data, cut into years, quarters, months or days.</summary>
    /// <param name="cache">The timeline.</param>
    /// <param name="level">How it is cut.</param>
    /// <param name="culture">For the names of the months.</param>
    public static IReadOnlyList<TimePart> Time(SlicerCache cache, TimeLevel level, CultureInfo culture)
    {
        if (cache.Bounds is not var (from, to) || Serial.ToDateTime(from) is not { } day || Serial.ToDateTime(to) is not { } end)
        {
            return [];
        }
        var chosen = cache.Chosen;
        var parts = new List<TimePart>();
        var at = level == TimeLevel.Days ? day : level == TimeLevel.Months ? new DateTime(day.Year, day.Month, 1) : level == TimeLevel.Quarters ? new DateTime(day.Year, ((day.Month - 1) / 3 * 3) + 1, 1) : new DateTime(day.Year, 1, 1);
        // A single wrong date may make the time thousands of years long.
        while (at <= end && parts.Count < 40_000)
        {
            if (at.Year == 9999)
            {
                // The calendar ends with this year.
                break;
            }
            var next = level switch { TimeLevel.Days => at.AddDays(1), TimeLevel.Months => at.AddMonths(1), TimeLevel.Quarters => at.AddMonths(3), _ => at.AddYears(1) };
            double first = Serial.From(at), last = Serial.From(next) - 1;
            var year = at.Year.ToString(culture);
            var (name, above) = level switch
            {
                TimeLevel.Days => (at.Day.ToString(culture), at.ToString("Y", culture)),
                TimeLevel.Months => (culture.DateTimeFormat.AbbreviatedMonthNames[at.Month - 1].TrimEnd('.'), year),
                TimeLevel.Quarters => (QuarterName(((at.Month - 1) / 3) + 1, culture), year),
                _ => (year, ""),
            };
            parts.Add(new TimePart(first, last, name, above, chosen is null || last >= chosen.Value.From && first <= chosen.Value.To));
            at = next;
        }
        return parts;
    }

    private static string QuarterName(int number, CultureInfo culture) => culture.TwoLetterISOLanguageName == "hu" ? number switch { 1 => "I. né.", 2 => "II. né.", 3 => "III. né.", _ => "IV. né." } : "Q" + number.ToString(culture);

    /// <summary>The chosen days in words, as short as they can be said: whole years and months without their days.</summary>
    public static string Say((double From, double To) days, CultureInfo culture)
    {
        if (Serial.ToDateTime(days.From) is not { } from || Serial.ToDateTime(days.To) is not { } to)
        {
            return "";
        }
        var next = to < DateTime.MaxValue.Date ? to.AddDays(1) : to;
        string Between(string x, string y) => x == y ? x : $"{x} – {y}";
        if (from is { Day: 1, Month: 1 } && next is { Day: 1, Month: 1 })
        {
            return Between(from.Year.ToString(culture), to.Year.ToString(culture));
        }
        return from.Day == 1 && next.Day == 1 ? Between(from.ToString("Y", culture), to.ToString("Y", culture)) : Between(from.ToString("d", culture), to.ToString("d", culture));
    }
}
