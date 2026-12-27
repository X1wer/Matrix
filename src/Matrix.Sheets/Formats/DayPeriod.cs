// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;

namespace Matrix.Sheets.Formats;

/// <summary>The words files have for days that move along with the calendar: "lastMonth", "yearToDate"; and for the same months of every year: "M7", "Q3".</summary>
public static class DayPeriod
{
    /// <summary>All that go by today, in the order in which Excel counts them.</summary>
    public static IReadOnlyList<string> Moving { get; } =
    [
        "today", "yesterday", "tomorrow", "thisWeek", "lastWeek", "nextWeek", "thisMonth", "lastMonth", "nextMonth", "thisQuarter", "lastQuarter", "nextQuarter", "thisYear", "lastYear", "nextYear", "yearToDate",
    ];

    /// <summary>The quarters and the months, of whatever year.</summary>
    public static IReadOnlyList<string> Seasons { get; } = [.. Enumerable.Range(1, 4).Select(q => $"Q{q}"), .. Enumerable.Range(1, 12).Select(m => $"M{m}")];

    /// <summary>The first and the last month of "M7" or "Q3".</summary>
    public static (int From, int To)? Season(string type) => type.Length is 2 or 3 && int.TryParse(type.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var n)
        ? type[0] == 'M' && n is >= 1 and <= 12 ? (n, n) : type[0] == 'Q' && n is >= 1 and <= 4 ? (3 * n - 2, 3 * n) : null : null;

    /// <summary>The days a word like "lastMonth" means on a day, counted from 1900; the last one no longer belongs to them.</summary>
    public static (double From, double To)? At(string type, double today)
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
}
