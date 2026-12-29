// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Charts;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Matrix.Sheets.Pivots;
using Xunit;
using Xunit.Abstractions;
using static Matrix.Tests.PivotTests;

namespace Matrix.Tests;

/// <summary>
/// Charts tied to pivot tables, made by the installed Excel (<c>excel/pivot-charts.ps1</c>, folders "pch" and "pch-after"), held against what this program makes of the same tables. Only with MATRIX_EXCEL.
/// </summary>
public class ExcelPivotChartTests(ITestOutputHelper output)
{
    /// <summary>What a chart shows, one line for each series: its name, the names of its points, its values and where all this stands.</summary>
    internal static List<string> Describe(XElement space, bool places = true)
    {
        string Texts(XElement? holder)
        {
            if (ChartData.Source(holder) is not { } source)
            {
                return "-";
            }
            string Points(XElement of) => string.Join("; ", of.Elements().Where(e => e.Name.LocalName == "pt").Select(p => (string?)p.Attribute("idx") + "=" + (Chart.Child(p, "v")!.Value is var v && holder!.Name.LocalName == "val" && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? Math.Round(n, 9, MidpointRounding.AwayFromZero).ToString("G12", CultureInfo.InvariantCulture) : v)));
            var cache = source.Elements().FirstOrDefault(e => e.Name.LocalName.EndsWith("Cache", StringComparison.Ordinal));
            var levels = cache?.Elements().Where(e => e.Name.LocalName == "lvl").ToList() ?? [];
            return (places ? Chart.Child(source, "f")?.Value + " " : "") + $"n={(cache is null ? "" : Chart.Word(cache, "ptCount"))} {(cache is null ? "" : Chart.Child(cache, "formatCode")?.Value)} [{(cache is null ? "" : levels.Count > 0 ? string.Join(" | ", levels.Select(Points)) : Points(cache))}]";
        }
        return [.. space.Descendants().Where(e => e.Name.LocalName == "ser").OrderBy(s => Chart.Whole(s, "order")).Select(s => $"{Texts(Chart.Child(s, "tx"))} names {Texts(Chart.Child(s, "cat"))} values {Texts(Chart.Child(s, "val"))}")];
    }

    internal static Dictionary<string, XElement> TiedCharts(Workbook book)
    {
        var all = new Dictionary<string, XElement>();
        foreach (var part in book.Sheets.SelectMany(s => Drawing.Of(s)).Select(d => d.ChartPart).OfType<string>())
        {
            if (book.Package!.Xml(part) is { } space && ChartEdit.TieOf(space) is { } tie)
            {
                all[Chart.Child(tie, "name")!.Value.Split(']')[^1] + " " + ChartEdit.NumberOf(space)] = space;
            }
        }
        return all;
    }

    internal static string? Difference(IReadOnlyList<string> ours, IReadOnlyList<string> theirs)
    {
        for (var i = 0; i < Math.Max(ours.Count, theirs.Count); i++)
        {
            string a = i < ours.Count ? ours[i] : "(none)", b = i < theirs.Count ? theirs[i] : "(none)";
            if (a != b)
            {
                var at = Enumerable.Range(0, Math.Min(a.Length, b.Length)).FirstOrDefault(k => a[k] != b[k], Math.Min(a.Length, b.Length));
                string Near(string s) => s[Math.Max(0, at - 70)..Math.Min(s.Length, at + 70)];
                return $"series {i}: …{Near(a)}… for …{Near(b)}…";
            }
        }
        return null;
    }

    /// <summary>Where a series has numbers of several formats, Excel tells that of the first one only.</summary>
    private static XElement WithoutFormats(XElement space)
    {
        var copy = new XElement(space);
        copy.Descendants().Where(e => e.Name.LocalName == "pt").Attributes("formatCode").Remove();
        return copy;
    }

    /// <summary>
    /// Different on purpose, or known: a name shows in the format its cell has got; a table with nothing in it at all is not understood; what is new in the list goes to its place in the order.
    /// </summary>
    private static readonly HashSet<string> Known = ["cells formatted!cells formatted 0", "nothing left no totals!nothing left no totals 0"];

    /// <summary>As they came from Excel there is nothing to be changed in them: the pictures worked out here are those the file remembers.</summary>
    [ExcelFact]
    public void ChartsOfExcelAreWhatIsWorkedOutHere() => output.WriteLine(AsTheyCame(Files("pch")));

    private static IEnumerable<(string Name, byte[] Bytes)> Files(string folder) => Directory.GetFiles(Path.Combine(ExcelFiles.Folder!, folder), "*.xlsx").Order(StringComparer.Ordinal).Select(p => (Path.GetFileName(p), File.ReadAllBytes(p)));

    /// <summary>Looks at every chart of these files, and fails if one of them is not as it is worked out here.</summary>
    internal static string AsTheyCame(IEnumerable<(string Name, byte[] Bytes)> files)
    {
        var (all, same) = (0, 0);
        var said = new List<string>();
        foreach (var (path, bytes) in files)
        {
            var book = XlsxReader.Read(bytes, Hu);
            foreach (var (name, space) in TiedCharts(book))
            {
                all++;
                var where = $"{path}, {name}: ";
                if (ChartEdit.TableOf(space, book) is not { } table)
                {
                    said.Add(where + "no table");
                    continue;
                }
                if (!table.IsUnderstood)
                {
                    (Known.Contains(name) ? [] : said).Add(where + "not understood: " + new Editor(book).PivotProblem(table)?.Key);
                    continue;
                }
                var now = ChartEdit.Current(space, table.Sheet);
                if (Difference(Describe(now), Describe(space)) is { } other)
                {
                    (Known.Contains(name) ? [] : said).Add(where + other);
                }
                else if (!XNode.DeepEquals(WithoutFormats(now), WithoutFormats(space)))
                {
                    said.Add(where + "something else has changed");
                }
                else
                {
                    same++;
                }
            }
        }
        Assert.True(said.Count == 0, $"{all} charts, {same} the same\n" + string.Join("\n", said.Take(60)));
        return $"{all} charts, {same} the same";
    }

    /// <summary>All that is told, whatever comes first.</summary>
    private static List<string> InOrder(List<string> lines) => [string.Join(" ", string.Join(" ", lines).Split([' ', ';', '[', ']'], StringSplitOptions.RemoveEmptyEntries).Select(w => w.Contains('=') ? w[(w.IndexOf('=') + 1)..] : w).Order(StringComparer.Ordinal))];

    /// <summary>After the same changes to the list both programs refresh the tables, and the charts show the same.</summary>
    [ExcelFact]
    public void ChartsOfExcelAreRefreshed() => output.WriteLine(Refreshed(Files("pch").Zip(Files("pch-after"), (a, b) => (a.Name, a.Bytes, b.Bytes)), (name, file) => ExcelFiles.Put("pch-here", name, file)));

    /// <summary>Changes the lists of these files, refreshes them, and fails if a chart does not show what Excel shows after the same.</summary>
    internal static string Refreshed(IEnumerable<(string Name, byte[] Before, byte[] After)> files, Action<string, byte[]> put)
    {
        var (all, same) = (0, 0);
        var said = new List<string>();
        foreach (var (path, before, after) in files)
        {
            var book = XlsxReader.Read(before, Hu);
            var theirs = TiedCharts(XlsxReader.Read(after, Hu));
            var ed = new Editor(book);
            PivotExcelTests.ChangeTheList(book);
            foreach (var (sheet, part) in book.Sheets.SelectMany(s => s.Pivots.All.Select(t => (s, t.Part))).ToList())
            {
                try
                {
                    ed.RefreshPivot(sheet.Pivots.All.First(t => t.Part == part));
                }
                catch (EditRefusedException e)
                {
                    (Known.Any(k => k.StartsWith(sheet.Name + "!", StringComparison.Ordinal)) ? [] : said).Add($"{path}, {sheet.Name}: not refreshed, {e.Key}({string.Join(",", e.Args)})");
                }
            }
            foreach (var (name, space) in TiedCharts(book))
            {
                all++;
                if (Difference(Describe(space), Describe(theirs[name])) is { } other && !Known.Contains(name) && Difference(InOrder(Describe(space)), InOrder(Describe(theirs[name]))) is not null)
                {
                    said.Add($"{path}, {name}: {other}");
                }
                else
                {
                    same++;
                }
            }
            put(path, XlsxWriter.Write(book));
        }
        Assert.True(said.Count == 0, $"{all} charts, {same} the same\n" + string.Join("\n", said.Take(60)));
        return $"{all} charts, {same} the same";
    }

    /// <summary>New charts of every kind for tables of every shape, some of them coloured, for Excel to open and to refresh ("pch-made"): it has to see the same in them.</summary>
    [ExcelFact]
    public void ChartsMadeHereAreForExcel()
    {
        PivotPlan[] plans =
        [
            new() { Rows = [new(1)], Values = [new(4)] },
            new() { Rows = [new(1)], Columns = [new(2)], Values = [new(4)] },
            new() { Rows = [new(1), new(2)], Values = [new(4)] },
            new() { Rows = [new(1)], Values = [new(4), new(3)] },
            new() { Rows = [new(1)], Columns = [new(2)], Values = [new(4), new(3, PivotFunction.Average)] },
            new() { Rows = [new(1), new(2)], Values = [new(4), new(3)], ValuesDown = true },
            new() { Rows = [new(0, PivotUnit.Months)], Columns = [new(1)], Values = [new(4)] },
            new() { Rows = [new(2)], Columns = [new(1), new(0, PivotUnit.Quarters) { Alone = true }], Values = [new(4, PivotFunction.Sum, PivotShow.PercentOfTotal)], Filters = [new(3)] },
            new() { Rows = [new(1)], Columns = [new(2)], Values = [new(4)], LargestFirst = true, Hidden = new Dictionary<PivotBy, IReadOnlySet<string>> { [new(1)] = new HashSet<string> { "Kert" } } },
        ];
        for (var i = 0; i < plans.Length; i++)
        {
            var (c, _) = PivotChartTests.Start(plans[i]);
            PivotTable Now() => c.Book.Sheets.SelectMany(s => s.Pivots.All).Single();
            var n = 0;
            foreach (var form in ChartForm.Offered.Where(Editor.CanShowPivot).Where(f => !f.IsMixed || Editor.SizeOfChart(Now()).Series > 1))
            {
                var row = 1 + (n / 3 * 18);
                var index = c.Ed.AddPivotChart(Now(), form, n % 4 == 1 ? "Saját cím" : n % 4 == 2 ? "" : null, new DrawingPlace(new(row, 8 + (n % 3 * 8)), (0, 0), new(row + 16, 15 + (n % 3 * 8)), (0, 0), (500, 20), (480, 300)));
                var sheet = Now().Sheet;
                Drawing Of() => Drawing.Of(sheet).First(d => d.Index == index);
                if (n % 2 == 0)
                {
                    c.Ed.SetChartColor(sheet, Of(), 0, form.IsRound ? 1 : null, new Rgb(0xC00000 + n));
                }
                if (n % 3 == 0)
                {
                    c.Ed.SetChartLabels(sheet, Of(), true);
                }
                n++;
            }
            Assert.Null(PivotChartTests.Behind(c.Book));
            var file = XlsxWriter.Write(c.Book);
            PreservationTests.AssertValid(file);
            ExcelFiles.Put("pch-made", $"plan-{i}.xlsx", file);
            // The same table arranged in another way, with all its charts.
            c.Ed.ChangePivot(Now(), c.Ed.PlanOf(Now(), c.Ed.SourceOf(Now()))! with { Rows = [new(3), new(2)], Columns = [], Filters = [new(1)], Hidden = new Dictionary<PivotBy, IReadOnlySet<string>>() });
            Assert.Null(PivotChartTests.Behind(c.Book));
            ExcelFiles.Put("pch-made", $"plan-{i}-changed.xlsx", XlsxWriter.Write(c.Book));
        }
        // Chosen with the buttons of the chart: down, across, above the table one or several, months, and with a slicer for two tables.
        (string Name, PivotPlan Plan, (string Field, string[] Hidden)[] Chosen)[] chosen =
        [
            ("down", plans[0], [("Bolt", ["Kert", "Gáz"])]), ("across", plans[1], [("Fajta", ["x"]), ("Bolt", ["Sarki"])]), ("groups", plans[2], [("Bolt", ["Gáz"]), ("Fajta", ["x"])]), ("all-again", plans[1], [("Bolt", ["Gáz", "Kert"]), ("Bolt", [])]),
            ("above-one", plans[0] with { Filters = [new(2)] }, [("Fajta", ["y"])]), ("above-several", plans[0] with { Filters = [new(3)] }, [("Darab", ["2", "4"])]), ("months", plans[6], [("Hónap", ["január", "május"]), ("Bolt", ["Piac"])]), ("slicer", plans[1], [("Bolt", ["Kert"])]),
        ];
        foreach (var (name, plan, choices) in chosen)
        {
            var (c, _) = PivotChartTests.Start(plan);
            PivotTable Now() => c.Book.FindSheet("K")!.Pivots.All.Single();
            c.Ed.AddPivotChart(Now(), new ChartForm(ChartKind.Column), null, PivotChartTests.Place);
            if (name == "slicer")
            {
                c.Ed.AddPivot(c.Ed.PivotSourceOf(c.Ed.ListAt(c.S, Area.Of(1, 1))), plans[0], "L");
                c.Ed.AddPivotChart(c.Book.FindSheet("L")!.Pivots.All.Single(), new ChartForm(ChartKind.Pie), null, PivotChartTests.Place);
                c.Ed.AddSlicer(Now(), "Bolt", false, PivotChartTests.Place);
                c.Ed.ConnectSlicer(c.Book.Slicers.All.Single(), [Now(), c.Book.FindSheet("L")!.Pivots.All.Single()]);
            }
            foreach (var (field, hidden) in choices)
            {
                c.Ed.ChoosePivot(Now(), field, hidden);
            }
            Assert.Null(PivotChartTests.Behind(c.Book));
            ExcelFiles.Put("pch-made", $"chosen-{name}.xlsx", XlsxWriter.Write(c.Book));
        }
    }
}
