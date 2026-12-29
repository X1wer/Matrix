// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO.Compression;
using System.Xml.Linq;
using Matrix.Sheets.Charts;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Matrix.Sheets.Pivots;
using Xunit;
using static Matrix.Tests.PivotTests;

namespace Matrix.Tests;

/// <summary>
/// Charts of pivot tables Excel has made ("pivot-charts-by-excel.zip"): folded groups, coloured columns and slices, charts on other sheets and on sheets of their own; and the same files after the list has been changed and
/// Excel has refreshed them. Many more of them, with the installed Excel: <see cref="ExcelPivotChartTests"/>.
/// </summary>
public class PivotChartExcelTests
{
    private static readonly Lazy<Dictionary<string, byte[]>> All = new(() =>
    {
        using var zip = new ZipArchive(new MemoryStream(PivotExcelTests.Sample("pivot-charts-by-excel.zip")));
        return zip.Entries.ToDictionary(e => e.FullName, e =>
        {
            using var from = e.Open();
            using var copy = new MemoryStream();
            from.CopyTo(copy);
            return copy.ToArray();
        });
    });

    internal static byte[] Sample(string name) => All.Value[name];

    private static IEnumerable<string> Files => All.Value.Keys.Where(n => !n.StartsWith("after/", StringComparison.Ordinal));

    public static TheoryData<string> Names => [.. Files];

    public static TheoryData<string> Changed => [.. Files.Where(n => All.Value.ContainsKey("after/" + n))];

    [Theory]
    [MemberData(nameof(Names))]
    public void WhatExcelShowsIsWorkedOutHereAsWell(string name) => ExcelPivotChartTests.AsTheyCame([(name, All.Value[name])]);

    [Theory]
    [MemberData(nameof(Changed))]
    public void AfterTheListHasChangedTheyShowWhatExcelShows(string name) => ExcelPivotChartTests.Refreshed([(name, All.Value[name], All.Value["after/" + name])], (_, file) => PreservationTests.AssertValid(file));

    /// <summary>Something typed in the list, and the file saved: nothing about the charts changes, not even in its order, until the tables are refreshed.</summary>
    [Theory]
    [MemberData(nameof(Names))]
    public void SavedTheyAreWhatTheyWere(string name)
    {
        var (book, ed) = Open(All.Value[name]);
        var before = Parts(book);
        Assert.NotEmpty(before);
        ed.SetInput(book.Sheets.First(s => s.IsWorksheet && s.Pivots.IsEmpty), 3, 3, "4321");
        var file = XlsxWriter.Write(book);
        XlsxWriter.Verify(book, file);
        PreservationTests.AssertValid(file, untouched: "/xl/charts/");
        var (again, _) = Open(file);
        var after = Parts(again);
        Assert.Equal(before.Keys.Order(), after.Keys.Order());
        Assert.All(before, p => Assert.True(XNode.DeepEquals(p.Value, after[p.Key]), p.Key));
    }

    /// <summary>With one of its items left out every chart still says what its table shows, and with one step back all is as Excel has left it.</summary>
    [Theory]
    [MemberData(nameof(Names))]
    public void WhatTheyShowCanBeChosen(string name)
    {
        var (book, ed) = Open(All.Value[name]);
        var chosen = 0;
        foreach (var (sheet, part) in book.Sheets.SelectMany(s => s.Pivots.All.Select(t => (s, t.Part))).ToList())
        {
            PivotTable Now() => sheet.Pivots.All.First(t => t.Part == part);
            foreach (var field in Editor.LeversOf(Now()).Select(l => l.Field).Distinct().ToList())
            {
                var before = PivotChartTests.StateOf(book);
                var shown = Editor.ItemsOf(Now(), field).Where(i => !i.Hidden).Select(i => i.Name).ToList();
                var steps = book.History.Position;
                try
                {
                    ed.ChoosePivot(Now(), field, [shown[0]]);
                }
                catch (EditRefusedException e)
                {
                    // The only one there is, or nothing would be left with what else is filtered.
                    Assert.Contains(e.Key, new[] { "pivot.allHidden", "pivot.nothingLeft" });
                    continue;
                }
                chosen++;
                Assert.Null(PivotChartTests.Behind(book));
                Assert.DoesNotContain(shown[0], Editor.ItemsOf(Now(), field).Where(i => !i.Hidden).Select(i => i.Name));
                book.History.Undo();
                Assert.Equal(steps, book.History.Position);
                Assert.Equal(before, PivotChartTests.StateOf(book));
            }
        }
        Assert.True(chosen > 0);
    }

    private static Dictionary<string, XElement> Parts(Workbook book) => book.Package!.PartNames.Where(p => p.StartsWith("xl/charts/", StringComparison.Ordinal) && p.EndsWith(".xml", StringComparison.Ordinal)).ToDictionary(p => p, p => book.Package.Xml(p)!);
}
