// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using Matrix.Sheets.Model;
using Xunit;
using Xunit.Abstractions;

namespace Matrix.Tests;

/// <summary>What the panel of a filter shows, out of a long list.</summary>
[Trait("Category", "Speed")]
public class FilterSpeedTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(300, 3_000), InlineData(1_000_000, 8_000)]
    public void ValuesOfALongColumn(int different, int most)
    {
        const int Rows = 300_000;
        var c = new Calc("hu-HU");
        c.Ed.SetValues(c.S, new Area(0, 0, Rows - 1, 1), (r, col) => col == 0 ? "név " + (r % different) : r % different * 0.25, (_, col) => col == 0 ? null : "#,##0.00");
        c.Ed.ToggleFilter(c.S, new Area(0, 0, Rows - 1, 1));
        var (area, filter, _, _) = Matrix.Sheets.Editing.Editor.FilterAt(c.S, 0, 0)!.Value;
        for (var column = 0; column < 2; column++)
        {
            var watch = Stopwatch.StartNew();
            var (values, blanks, _) = c.Ed.FilterValues(c.S, area, filter, column);
            output.WriteLine($"{different} different, column {column}: {watch.ElapsedMilliseconds} ms, {values.Count} values");
            Assert.Equal(Math.Min(different, Rows - 1), values.Count);
            Assert.False(blanks);
            Assert.True(watch.ElapsedMilliseconds < most, watch.ElapsedMilliseconds + " ms");
        }
    }
}
