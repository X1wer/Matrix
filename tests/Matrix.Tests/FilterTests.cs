// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Xunit;
using SortKey = Matrix.Sheets.Editing.SortKey;

namespace Matrix.Tests;

/// <summary>Filters by colour, by rank, by the calendar and by days; what Excel does with them is in the sample it has made.</summary>
public class FilterTests
{
    private static readonly CultureInfo Hu = CultureInfo.GetCultureInfo("hu-HU");

    private static Workbook Sample()
    {
        using var stream = typeof(FilterTests).Assembly.GetManifestResourceStream("filters-by-excel.xlsx")!;
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        var book = XlsxReader.Read(bytes, Hu);
        // "This year" is that of the day the sample was made.
        book.Now = () => new DateTime(2026, 12, 25, 10, 0, 0);
        return book;
    }

    private static string Seen(Sheet s, int last) => string.Join(',', Enumerable.Range(2, last - 1).Where(r => !s.Cells.Props(r - 1).Hidden));

    private static string Column(Sheet s, int col, int last = 21) => string.Join(',', Enumerable.Range(1, last - 1).Select(r => Calc.Text(s.ValueAt(r, col))));

    public static TheoryData<string> Names
    {
        get
        {
            var names = new TheoryData<string>();
            foreach (var s in Sample().Sheets)
            {
                names.Add(s.Name);
            }
            return names;
        }
    }

    /// <summary>A filter of Excel, applied anew here, shows the same rows; so it does after it was chosen anew here, saved and read.</summary>
    [Theory]
    [MemberData(nameof(Names))]
    public void FiltersOfExcelShowTheSameHere(string name)
    {
        var book = Sample();
        var ed = new Editor(book);
        var s = book.FindSheet(name)!;
        if (name.StartsWith("sort", StringComparison.Ordinal))
        {
            var was = Column(s, 0);
            // Into the order in which they were before, and back again.
            ed.Sort(s, Calc.Range("A1:D21"), [new SortKey(2, false)], true);
            Assert.NotEqual(was, Column(s, 0));
            ed.Sort(s, Calc.Range("A1:D21"), name switch
            {
                "sortcolour" => [new SortKey(0, false) { On = SortOn.Fill, Color = new Rgb(0xFF0000) }, new SortKey(1, true)],
                "sortlist" => [new SortKey(3, false) { Order = ["open", "new", "done"] }, new SortKey(1, false)],
                _ => [new SortKey(1, true) { On = SortOn.Fill, Color = new Rgb(0xFF0000) }],
            }, true);
            Assert.Equal(was, Column(s, 0));
            return;
        }
        var seen = Seen(s, 21);
        ed.Refilter(s);
        Assert.Equal(seen, Seen(s, 21));
        var filter = s.Filters.Single();
        foreach (var e in filter.Filter.Elements().ToList())
        {
            var column = (int)e.Attribute("colId")!;
            var (choice, known) = ed.FilterChoiceOf(filter.Filter, column);
            Assert.Equal(!name.Contains("icon", StringComparison.Ordinal), known);
            if (choice is not null)
            {
                ed.SetFilter(s, filter.Area, s.Filters.Single().Table, column, null);
                ed.SetFilter(s, filter.Area, s.Filters.Single().Table, column, choice);
            }
        }
        Assert.Equal(seen, Seen(s, 21));
        var saved = XlsxWriter.Write(book);
        PreservationTests.AssertValid(saved, "Filters-" + name);
        var again = XlsxReader.Read(saved, Hu);
        again.Now = book.Now;
        Assert.Equal(seen, Seen(again.FindSheet(name)!, 21));
        new Editor(again).Refilter(again.FindSheet(name)!);
        Assert.Equal(seen, Seen(again.FindSheet(name)!, 21));
    }

    /// <summary>All of them chosen anew in one workbook. A tool outside of this repository lets Excel apply each of them again, and it has to show the same rows.</summary>
    [Fact]
    public void AllFiltersAreWrittenAsExcelWritesThem()
    {
        var book = Sample();
        var ed = new Editor(book);
        foreach (var s in book.Sheets)
        {
            foreach (var f in s.Filters.ToList())
            {
                foreach (var column in f.Filter.Elements().Select(e => (int)e.Attribute("colId")!).ToList())
                {
                    if (ed.FilterChoiceOf(f.Filter, column).Choice is { } choice)
                    {
                        ed.SetFilter(s, f.Area, s.Filters.Single().Table, column, null);
                        ed.SetFilter(s, f.Area, s.Filters.Single().Table, column, choice);
                    }
                }
            }
        }
        var days = ed.AddSheet(0);
        foreach (var (text, row) in new[] { "Nap", "2023.05.01", "2024.01.15", "2024.01.15 13:30", "2024.02.01", "szöveg", "", "2025.07.07" }.Select((t, i) => (t, i)))
        {
            ed.SetInput(days, row, 0, text);
        }
        ed.ToggleFilter(days, Calc.Range("A1:A8"));
        ed.SetFilter(days, Calc.Range("A1:A8"), null, 0, new FilterChoice { Values = ["szöveg"], Blanks = true, Days = [new DayPart(2023), new DayPart(2024, 2), new DayPart(2024, 1, 15, 13)] });
        Assert.Equal("2,4,5,6,7", Seen(days, 8));
        PreservationTests.AssertValid(XlsxWriter.Write(book), "AllFilters");
    }
}
