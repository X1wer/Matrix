// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Editing;

/// <summary>A condition such as "greater than 5" or "begins with A".</summary>
public sealed record FilterRule(string Operator, string Value);

/// <summary>The largest or smallest numbers of a column: so many of them, or so many percent.</summary>
public sealed record TopChoice(int Count, bool Smallest = false, bool Percent = false)
{
    /// <summary>More than this Excel does not take.</summary>
    public const int Most = 500;
}

/// <summary>What is shown by its colour; without a colour the cells that have none (or letters of the usual one).</summary>
public sealed record ColorChoice(Rgb? Color, bool OfText = false);

/// <summary>Days that belong together: a year, a month of it, a day, or one moment of a day.</summary>
public readonly record struct DayPart(int Year, int? Month = null, int? Day = null, int? Hour = null, int? Minute = null, int? Second = null)
{
    internal bool IsSound() => Year is >= 1900 and <= 9999 && Month is null or >= 1 and <= 12 && Day is null or >= 0 and <= 31 && Hour is null or >= 0 and <= 23 && Minute is null or >= 0 and <= 59 && Second is null or >= 0 and <= 59
        && (Month is not null || Day is null) && (Day is not null || Hour is null) && (Hour is not null || Minute is null) && (Minute is not null || Second is null);

    internal XElement Write(XNamespace n) => new(n + "dateGroupItem", new XAttribute("year", Year), Given("month", Month), Given("day", Day), Given("hour", Hour), Given("minute", Minute), Given("second", Second),
        new XAttribute("dateTimeGrouping", Second is not null ? "second" : Minute is not null ? "minute" : Hour is not null ? "hour" : Day is not null ? "day" : Month is not null ? "month" : "year"));

    private static XAttribute? Given(string name, int? value) => value is { } v ? new XAttribute(name, v) : null;

    internal static DayPart? Read(XElement e)
    {
        int? Of(string name) => int.TryParse((string?)e.Attribute(name), NumberStyles.None, CultureInfo.InvariantCulture, out var v) ? v : null;
        if (Of("year") is not { } year)
        {
            return null;
        }
        var part = new DayPart(year, Of("month"), Of("day"), Of("hour"), Of("minute"), Of("second"));
        // Files may give more than they mean: only as far as the grouping goes it counts.
        part = (string?)e.Attribute("dateTimeGrouping") switch
        {
            "year" => new DayPart(year), "month" => new DayPart(year, part.Month), "day" => new DayPart(year, part.Month, part.Day), "hour" => part with { Minute = null, Second = null }, "minute" => part with { Second = null }, _ => part,
        };
        return part.IsSound() ? part : null;
    }
}

/// <summary>What a filtered column shows: chosen texts and days, up to two conditions, or what one of the other ways to choose gives.</summary>
public sealed record FilterChoice
{
    /// <summary>The texts shown (as they are displayed); null when something else is meant.</summary>
    public IReadOnlyCollection<string>? Values { get; init; }

    /// <summary>With <see cref="Values"/>: the days shown as well.</summary>
    public IReadOnlyCollection<DayPart>? Days { get; init; }

    /// <summary>With <see cref="Values"/>: the empty cells are shown as well.</summary>
    public bool Blanks { get; init; }

    public IReadOnlyList<FilterRule> Rules { get; init; } = [];

    /// <summary>Both rules must hold (otherwise one is enough).</summary>
    public bool And { get; init; } = true;

    public TopChoice? Top { get; init; }

    /// <summary>One of <see cref="DayPeriod.Moving"/> or <see cref="DayPeriod.Seasons"/>, or <see cref="AboveAverage"/> or <see cref="BelowAverage"/>.</summary>
    public string? Period { get; init; }

    public ColorChoice? Color { get; init; }

    /// <summary>The rules say numbers as a file does, with a decimal point; anything else in them is a text.</summary>
    internal bool IsPlain { get; init; }

    public const string AboveAverage = "aboveAverage", BelowAverage = "belowAverage";

    internal static bool IsPeriod(string? type) => type is AboveAverage or BelowAverage || type is not null && (DayPeriod.Moving.Contains(type) || DayPeriod.Seasons.Contains(type));
}

/// <summary>A day of a filtered column.</summary>
/// <param name="Serial">The day, counted from 1900.</param>
/// <param name="Shown">Whether it is shown; null when only some moments of it are.</param>
public readonly record struct FilterDay(int Serial, bool? Shown);

/// <summary>What stands in a filtered column and what of it is to be seen, without what other columns hide.</summary>
public sealed record FilterContent
{
    /// <summary>The different texts, and numbers as they look, in order.</summary>
    public required IReadOnlyList<(string Text, bool Shown)> Values { get; init; }

    public IReadOnlyList<FilterDay> Days { get; init; } = [];

    public bool HasBlanks { get; init; }

    public bool BlanksShown { get; init; }

    /// <summary>There are numbers, days not counted.</summary>
    public bool HasNumbers { get; init; }

    /// <summary>The colours of the cells and of their letters, the most frequent first; "no colour" is only among them when there are others as well.</summary>
    public IReadOnlyList<ColorChoice> Colors { get; init; } = [];
}

/// <summary>The days a filter lets through, for asking about them a million times.</summary>
internal sealed class DaySet
{
    private readonly HashSet<int> _years = [];
    private readonly HashSet<(int, int)> _months = [];
    private readonly HashSet<(int, int, int)> _days = [];
    private readonly List<DayPart> _moments = [];

    public DaySet(IEnumerable<DayPart> parts)
    {
        foreach (var p in parts)
        {
            if (p.Month is not { } month)
            {
                _years.Add(p.Year);
            }
            else if (p.Day is not { } day)
            {
                _months.Add((p.Year, month));
            }
            else if (p.Hour is null)
            {
                _days.Add((p.Year, month, day));
            }
            else
            {
                _moments.Add(p);
            }
        }
    }

    public bool IsEmpty => _years.Count + _months.Count + _days.Count + _moments.Count == 0;

    /// <param name="serial">Counted from 1900.</param>
    public bool Contains(double serial)
    {
        if (serial is < 0 or > Serial.Max + 1)
        {
            return false;
        }
        var (y, m, d) = Serial.Date(serial);
        if (_years.Contains(y) || _months.Contains((y, m)) || _days.Contains((y, m, d)))
        {
            return true;
        }
        if (_moments.Count == 0)
        {
            return false;
        }
        var seconds = (int)Math.Round((serial - Math.Floor(serial)) * 86400);
        return _moments.Exists(p => p.Year == y && p.Month == m && p.Day == d && p.Hour == seconds / 3600 && (p.Minute is null || p.Minute == seconds / 60 % 60) && (p.Second is null || p.Second == seconds % 60));
    }
}
