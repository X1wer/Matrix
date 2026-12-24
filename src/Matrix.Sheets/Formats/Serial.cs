// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
namespace Matrix.Sheets.Formats;

/// <summary>
/// Dates as numbers: 1 is 1 January 1900. As in Excel, 1900 counts as a leap year (day 60 is a 29 February that never
/// was), because every file relies on it.
/// </summary>
public static class Serial
{
    public const int Offset1904 = 1462;

    /// <summary>31 December 9999.</summary>
    public const double Max = 2958465;

    public static double From(DateTime d)
    {
        var days = (d.Date - new DateTime(1899, 12, 30)).Days;
        return (days < 61 ? days - 1 : days) + d.TimeOfDay.TotalDays;
    }

    /// <summary>Year, month and day may be out of range: month 13 is next January, day 0 the last of the month before.</summary>
    public static double? From(int year, int month, int day)
    {
        var months = (long)year * 12 + month - 1;
        if (months < 1900 * 12L - 1200 || months > 9999 * 12L + 11)
        {
            return null;
        }
        var (y, m) = ((int)(months / 12), (int)(months % 12) + 1);
        if (y < 1)
        {
            return null;
        }
        var serial = From(new DateTime(y, m, 1)) + day - 1;
        if (y == 1900 && m <= 2 && serial >= 60)
        {
            // Going over the day that never was.
            serial = From(new DateTime(1900, m, 1)) + day - 1;
        }
        return serial is >= 0 and <= Max ? serial : null;
    }

    public static (int Year, int Month, int Day) Date(double serial)
    {
        var n = (int)Math.Floor(serial);
        if (n == 60)
        {
            return (1900, 2, 29);
        }
        if (n == 0)
        {
            return (1900, 1, 0);
        }
        var d = new DateTime(1899, 12, 30).AddDays(n < 60 ? n + 1 : n);
        return (d.Year, d.Month, d.Day);
    }

    /// <summary>0 is Sunday; day 60 included, the week goes on without a gap.</summary>
    public static int DayOfWeek(double serial) => (int)((Math.Floor(serial) + 6) % 7);

    public static DateTime? ToDateTime(double serial) =>
        serial is >= 0 and < Max + 1 ? new DateTime(1899, 12, 30).AddDays(serial < 60 ? serial + 1 : serial) : null;
}
