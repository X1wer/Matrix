// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Editing;
using Matrix.Sheets.Model;
using Matrix.Sheets.Pivots;
using Xunit;
using static Matrix.Tests.PivotExcelTests;
using static Matrix.Tests.PivotTests;

namespace Matrix.Tests;

/// <summary>Pivot tables of Excel with uncommon settings, arranged in other ways. Three classes with a third of them each, so that they run side by side.</summary>
public class PivotArrangeTests
{
    internal static TheoryData<string> Part(int part) => [.. ((IEnumerable<object[]>)Names).Select(n => (string)n[0]).Where((_, i) => i % 3 == part)];

    public static TheoryData<string> Here => Part(0);

    [Theory]
    [MemberData(nameof(Here))]
    public void ItIsArrangedInOtherWays(string name) => InOtherWays(name);

    /// <summary>Changed in every way the panel offers, each of them is a table that is understood, can be changed again, and goes back to what it was.</summary>
    internal static void InOtherWays(string name)
    {
        var refused = new List<string>();
        var (book, ed) = OpenSample(name);
        var (picture, state) = (Picture(Table(book, name).Sheet), Calc.State(book));
        foreach (var (way, change) in PivotArranging.Ways.Skip(2))
        {
            var source = ed.SourceOf(Table(book, name));
            var plan = ed.PlanOf(Table(book, name), source)!;
            if (change(plan, source) is not { } other)
            {
                continue;
            }
            try
            {
                ed.ChangePivot(Table(book, name), other);
            }
            catch (EditRefusedException e)
            {
                Assert.True(!e.Key.StartsWith("pivot.cannot", StringComparison.Ordinal), $"{way}: {e.Key} {string.Join("; ", e.Args)}");
                refused.Add(way + ": " + e.Key);
                Assert.Equal(state, Calc.State(book));
                continue;
            }
            Assert.Equal((way, ""), (way, Reason(ed, Table(book, name))));
            Saved(book);
            book.History.Undo();
            Assert.Equal((way, state), (way, Calc.State(book)));
            Assert.Equal(picture, Picture(Table(book, name).Sheet));
        }
        // Only what Excel cannot do either.
        Assert.All(refused, r => Assert.Contains(r[(r.IndexOf(": ", StringComparison.Ordinal) + 2)..], new[] { "pivot.totalsAndFields", "pivot.baseGone", "pivot.itemsBeside", "pivot.totalsBeside", "pivot.sortedByChange", "pivot.downAndChange", "pivot.namesFirst", "pivot.nothingLeft", "pivot.tooWide", "pivot.allHidden" }));
        Assert.True(refused.Count < 8, string.Join(", ", refused));
    }
}

public class PivotArrangeMoreTests
{
    public static TheoryData<string> Here => PivotArrangeTests.Part(1);

    [Theory]
    [MemberData(nameof(Here))]
    public void ItIsArrangedInOtherWays(string name) => PivotArrangeTests.InOtherWays(name);
}

public class PivotArrangeLastTests
{
    public static TheoryData<string> Here => PivotArrangeTests.Part(2);

    [Theory]
    [MemberData(nameof(Here))]
    public void ItIsArrangedInOtherWays(string name) => PivotArrangeTests.InOtherWays(name);
}
