// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Matrix.Sheets.Vba.Run;
using Xunit;
using Xunit.Abstractions;

namespace Matrix.Tests;

/// <summary>Days in texts are read by our own code; the function of Windows that Excel uses is the measure, here and nowhere else.</summary>
public class VbaDayTextTests(ITestOutputHelper output)
{
    [DllImport("oleaut32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int VarDateFromStr(string text, int language, uint flags, out double days);

    private const uint WithoutChangesOfTheUser = 0x80000000;

    private static readonly string[] Numbers = ["1", "3", "5", "05", "12", "13", "15", "24", "28", "29", "30", "31", "32", "49", "50", "59", "60", "99", "100", "1899", "1900", "2023", "2024", "9999", "0", "00"];
    private static readonly string[] Between = [".", ". ", "/", "-", " ", ":", ",", ", ", ".", ". ", "/", "-", " ", ":", " - ", "..", " .", "  "];

    private static string Made(Random r, CultureInfo c)
    {
        var f = c.DateTimeFormat;
        string[] words = [f.GetMonthName(r.Next(1, 13)), f.GetAbbreviatedMonthName(r.Next(1, 13)).TrimEnd('.'), f.GetAbbreviatedMonthName(r.Next(1, 13)), f.GetDayName((DayOfWeek)r.Next(7)), "March", "x"];
        string[] halves = [" AM", " PM", " " + f.AMDesignator, " " + f.PMDesignator, "a", "p", "PM"];
        var sb = new StringBuilder(r.Next(20) == 0 ? halves[r.Next(4)].Trim() + " " : "");
        for (var n = r.Next(1, 7); n > 0; n--)
        {
            sb.Append(r.Next(5) == 0 ? words[r.Next(words.Length)] : Numbers[r.Next(Numbers.Length)] + (r.Next(12) == 0 ? halves[r.Next(halves.Length)] : ""));
            if (n > 1 || r.Next(6) == 0)
            {
                sb.Append(Between[r.Next(Between.Length)]);
            }
        }
        return sb.ToString();
    }

    [Theory]
    [InlineData("hu-HU"), InlineData("en-US"), InlineData("en-GB"), InlineData("de-DE")]
    public void DaysAreReadAsWindowsReadsThem(string language)
    {
        var (seed, rounds) = Environment.GetEnvironmentVariable("MATRIX_LONG") is { Length: > 0 } l && l.Split('x') is [var a, var b, ..] ? (int.Parse(a), int.Parse(b)) : (1, 4000);
        var c = CultureInfo.GetCultureInfo(language);
        var r = new Random(seed);
        var wrong = new List<string>();
        for (var i = 0; i < rounds; i++)
        {
            var text = Made(r, c);
            var isDay = VarDateFromStr(text, c.LCID, WithoutChangesOfTheUser, out var days) == 0;
            var own = VbaDayText.TryRead(text, c, DateTime.Today.Year, out var ours);
            if (isDay != own || isDay && Math.Abs(days - ours) > 1e-6)
            {
                wrong.Add($"{text}  |  {(isDay ? VbaConvert.Moment(new VbaDate(days)).ToString("yyyy-MM-dd HH:mm:ss") : "none")}  |  {(own ? VbaConvert.Moment(new VbaDate(ours)).ToString("yyyy-MM-dd HH:mm:ss") : "none")}");
            }
        }
        output.WriteLine($"{language}: {wrong.Count} of {rounds}");
        Assert.True(wrong.Count == 0, $"{language}: {wrong.Count} of {rounds}\n" + string.Join("\n", wrong.Take(45)));
    }
}
