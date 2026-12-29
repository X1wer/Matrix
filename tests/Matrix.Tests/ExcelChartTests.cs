// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Charts;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Xunit;

namespace Matrix.Tests;

/// <summary>
/// Charts and sparklines Excel has made ("charts-by-excel.zip"), one on every sheet, and what Excel itself says of their axes, trend
/// lines and steps: bubbles, radars, columns with lines, trend lines, waterfalls, histograms.
/// </summary>
public partial class ExcelChartTests
{
    private static readonly CultureInfo Hu = CultureInfo.GetCultureInfo("hu-HU");

    private static readonly Lazy<Dictionary<string, byte[]>> Files = new(() =>
    {
        var all = new Dictionary<string, byte[]>();
        foreach (var name in (string[])["charts-by-excel.zip", "more-charts-by-excel.zip"])
        {
            using var zip = new ZipArchive(new MemoryStream(PivotExcelTests.Sample(name)));
            foreach (var e in zip.Entries)
            {
                using var from = e.Open();
                using var to = new MemoryStream();
                from.CopyTo(to);
                all.Add(e.FullName, to.ToArray());
            }
        }
        return all;
    });

    public static TheoryData<string> Parts => ["bubble", "radar", "mixed", "trend", "falls", "bins", "stock", "tree", "burst", "box", "funnel", "surface", "errors", "table", "mix", "more", "ends", "paint", "odd", "hide"];

    /// <summary>A sheet of a sample, as the program reads it.</summary>
    internal static Workbook Book(string part) => XlsxReader.Read(Bytes(part), Hu);

    internal static byte[] Bytes(string part) => Files.Value[part + ".xlsx"];

    /// <summary>What has been measured in the picture Excel itself makes of a part: "sheet|error|low|high" and "sheet|box|first|middle|third|low|high|mean|far …".</summary>
    internal static string[] Measured(string part) => System.Text.Encoding.UTF8.GetString(Files.Value[part + ".measured.txt"]).Split('\n', StringSplitOptions.RemoveEmptyEntries);

    private sealed record Said(string Sheet, List<(int Kind, int Group, double Min, double Max, double Step)> Axes, List<(int Kind, int Order, int Period, string Words)> Trends, int Series, int Count, double Width);

    private static List<Said> SaidOf(string part)
    {
        static double N(string s) => double.Parse(s, CultureInfo.InvariantCulture);
        var all = new List<Said>();
        foreach (var line in System.Text.Encoding.UTF8.GetString(Files.Value[part + ".txt"]).Split('\n'))
        {
            if (Head().Match(line) is { Success: true } h)
            {
                all.Add(new Said(h.Groups[1].Value, [], [], 0, 0, 0));
            }
            else if (Axis().Match(line) is { Success: true } a)
            {
                all[^1].Axes.Add((int.Parse(a.Groups[1].Value), int.Parse(a.Groups[2].Value), N(a.Groups[3].Value), N(a.Groups[4].Value), N(a.Groups[5].Value)));
            }
            else if (Trend().Match(line) is { Success: true } t)
            {
                all[^1].Trends.Add((int.Parse(t.Groups[1].Value), int.Parse(t.Groups[2].Value), int.Parse(t.Groups[3].Value), t.Groups[4].Value));
            }
            else if (line.StartsWith("series ", StringComparison.Ordinal))
            {
                all[^1] = all[^1] with { Series = all[^1].Series + 1 };
            }
            else if (Bins().Match(line) is { Success: true } b)
            {
                all[^1] = all[^1] with { Count = int.Parse(b.Groups[1].Value), Width = N(b.Groups[2].Value) };
            }
        }
        return all;
    }

    /// <summary>The numbers along the sides of a picture: which stand under each other, or beside each other.</summary>
    private static List<(double Min, double Max, double Step)> AxesOf(ChartPicture p)
    {
        List<(TextShape Shape, double Value)> numbers = [.. p.Shapes.OfType<TextShape>().Select(t => (t, double.TryParse(t.Text.TrimEnd('%'), NumberStyles.Any, Hu, out var v) ? v / (t.Text.EndsWith('%') ? 100 : 1) : double.NaN)).Where(t => !double.IsNaN(t.Item2))];
        var result = new List<(double, double, double)>();
        foreach (var line in numbers.GroupBy(n => ("x", Math.Round(n.Shape.Box.Right, 2))).Concat(numbers.GroupBy(n => ("l", Math.Round(n.Shape.Box.X, 2)))).Concat(numbers.GroupBy(n => ("y", Math.Round(n.Shape.Box.Y, 2)))).Where(g => g.Count() > 1))
        {
            List<double> all = [.. line.Select(n => n.Value).Order()];
            result.Add((all[0], all[^1], all[1] - all[0]));
        }
        return result;
    }

    [Theory]
    [MemberData(nameof(Parts))]
    public void TheyComeOutAsInExcel(string part)
    {
        var book = XlsxReader.Read(Files.Value[part + ".xlsx"], Hu);
        // Columns with a radar or a pie among them are the only ones that are not drawn; that is said.
        Assert.Equal(part == "mix" ? ["charts"] : [], book.Notices);
        var wrong = new List<string>();
        foreach (var said in SaidOf(part))
        {
            var sheet = book.FindSheet(said.Sheet)!;
            Assert.Single(Drawing.Of(sheet));
            if (Chart.Of(sheet, Drawing.Of(sheet).Single()) is not { } chart)
            {
                Assert.True(said.Sheet is "column radar" or "column pie", said.Sheet);
                continue;
            }
            var data = ChartData.Of(chart, sheet);
            // As wide as it is there, but higher: Excel lets the numbers that stand above each other touch, and here they do not.
            var picture = ChartLayout.Of(chart, data, 560, 520, 1, (text, look) => (text.Length * look.Size * 0.5, look.Size * 1.25));
            var axes = AxesOf(picture);
            // What Excel says of an axis of dates are days, which are not written as numbers.
            foreach (var a in said.Axes.Where(a => a.Max > a.Min && a.Max is < 40000 or > 50000))
            {
                // Of a surface the steps are the colours: here there are never more than seven, whatever the size. From above no heights are written, and what is not shown has no numbers.
                if (chart.Groups[0].IsSurface || chart.Axes.Any(x => x.LogBase is not null) || chart.Groups.Any(g => chart.AxesOf(g) is var (x, y) && (x.IsHidden || y.IsHidden) && g.Kind == ChartKind.Scatter))
                {
                    continue;
                }
                // Bubbles stay inside as a whole here; how Excel chooses the ends for them is not known, but they are no more than two steps apart.
                // Two radars have another radius here, so other steps; with its first axis switched off a chart ends a step later there than with the second one; and once a trend ends within a hundredth of a step of where another line is needed.
                double Off((double Min, double Max, double Step) x) => chart.Groups[0].Kind == ChartKind.Bubble ? 2 * a.Step : said.Sheet is "close" or "labels" or "exp from one" or "first off" ? a.Step : 0;
                if (!axes.Exists(x => Math.Abs(x.Min - a.Min) <= Off(x) + 1e-9 && Math.Abs(x.Max - a.Max) <= Off(x) + 1e-9 && (a.Step == 0 || Off(x) > 0 || Same(x.Step, a.Step))))
                {
                    wrong.Add($"{said.Sheet}: axis {a}, here {string.Join(" ", axes)}");
                }
            }
            // The line of a Pareto chart belongs to its columns there; and of two series in a waterfall it has switched off the second.
            Assert.Equal(said.Series + (part, said.Sheet) switch { ("bins", "pareto" or "pareto numbers") => 1, ("falls", "two") or ("tree" or "burst" or "funnel", "two series" or "numbers") => -1, _ => 0 }, chart.Groups.Sum(g => g.Series.Count));
            var trends = chart.Groups.SelectMany(g => g.Series).SelectMany(s => s.Trends).ToList();
            var kinds = said.Trends.Select(t => (t.Kind switch { -4132 => TrendKind.Linear, -4133 => TrendKind.Logarithmic, 3 => TrendKind.Polynomial, 4 => TrendKind.Power, 5 => TrendKind.Exponential, _ => TrendKind.Average }, t.Kind == 3 ? t.Order : t.Kind == 6 ? t.Period : 0));
            Assert.Equal(kinds, trends.Select(t => (t.Kind, t.Kind == TrendKind.Polynomial ? t.Order : t.Kind == TrendKind.Average ? t.Period : 0)));
            if (part == "bins")
            {
                Assert.Equal(said.Count, data.Series[0].Values.Count);
                List<string[]> steps = [.. data.Series[0].Categories.Values.Select(v => v.Text.Split(" – ")).Where(v => v.Length == 2)];
                Assert.All(steps, s => Assert.Equal(said.Width, double.Parse(s[1], Hu) - double.Parse(s[0], Hu), 9));
            }
        }
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    /// <summary>What nobody has touched is written as it was, and charts follow their cells, whatever Excel calls the places these are in.</summary>
    [Theory]
    [MemberData(nameof(Parts))]
    [InlineData("sparks")]
    public void TheyStayAsTheyAreAndFollowTheirCells(string part)
    {
        var file = Files.Value[part + ".xlsx"];
        var book = XlsxReader.Read(file, Hu);
        var ed = new Editor(book);
        var saved = XlsxWriter.Write(book);
        var (before, after) = (OoxmlPackage.Read(file), OoxmlPackage.Read(saved));
        var faults = Faults(file);
        if (part is not ("mix" or "stock"))
        {
            Assert.All(book.Sheets, s => Assert.All(Drawing.Of(s), d => Assert.NotNull(Chart.Of(s, d))));
        }
        foreach (var name in before.PartNames.Where(p => p.StartsWith("xl/charts/", StringComparison.Ordinal) || p.StartsWith("xl/drawings/", StringComparison.Ordinal)))
        {
            Assert.Equal(before.Bytes(name), after.Bytes(name));
        }
        Assert.Subset(faults, Faults(saved));
        var was = Numbers(book);
        Assert.Equal(part == "sparks", was.Length == 0);
        foreach (var sheet in book.Sheets.ToList())
        {
            ed.InsertRows(sheet, 0, 3);
            ed.InsertCols(sheet, 0, 1);
        }
        Assert.Equal(was, Numbers(book));
        Assert.Subset(faults, Faults(XlsxWriter.Write(book)));
        // A copy of a sheet shows its own numbers.
        var first = book.Sheets[0];
        var (copy, incomplete) = ed.DuplicateSheet(first);
        Assert.False(incomplete);
        Assert.Equal(first.Sparks.All.Count, copy.Sparks.All.Count);
        if (Numbers(book, first) is { Length: > 0 } own)
        {
            Assert.Equal(own, Numbers(book, copy));
            foreach (var (row, col) in Enumerable.Range(0, 30).SelectMany(r => Enumerable.Range(0, 6).Select(c => (r, c))).Where(p => copy.ValueAt(p.r, p.c).IsNumber).ToList())
            {
                ed.SetInput(copy, row, col, "77");
            }
            Assert.Equal(own, Numbers(book, first));
            Assert.NotEqual(own, Numbers(book, copy));
        }
        saved = XlsxWriter.Write(book);
        Assert.Subset(faults, Faults(saved));
        Assert.Equal(Numbers(book), Numbers(XlsxReader.Read(saved, Hu)));
    }

    /// <summary>What the validator does not like; it does not like everything Excel writes either, so only what is new counts.</summary>
    internal static HashSet<string> Faults(byte[] file, [System.Runtime.CompilerServices.CallerMemberName] string test = "")
    {
        ExcelFiles.Keep(file, test);
        using var doc = SpreadsheetDocument.Open(new MemoryStream(file), false);
        return [.. new OpenXmlValidator(FileFormatVersions.Microsoft365).Validate(doc).Select(e => $"{e.Node?.LocalName}: {e.Description}")];
    }

    /// <summary>Everything the charts show, in words.</summary>
    private static string Numbers(Workbook book, Sheet? only = null) => string.Join("\n", book.Sheets.Where(s => only is null || s == only).SelectMany(s => Drawing.Of(s).Select(d => Chart.Of(s, d) is { } c ? string.Join(" | ", ChartData.Of(c, s).Series.Select(x => $"{x.Name}: {string.Join(" ", x.Categories.Values.Select(v => v.ToString()))} = {string.Join(" ", x.Values)}")) : "-")));

    private static bool Same(double a, double b) => Math.Abs(a - b) <= 1e-9 * Math.Max(1, Math.Abs(b));

    [GeneratedRegex(@"^== (.*?) \| type ")]
    private static partial Regex Head();

    [GeneratedRegex(@"^axis (\d),(\d) \| min (\S+) \S* ?\| max (\S+) \S* ?\| step (\S+)")]
    private static partial Regex Axis();

    [GeneratedRegex(@"^trend (-?\d+) order (\d+) period (\d+) \| name [^|]* \| (.*)")]
    private static partial Regex Trend();

    [GeneratedRegex(@"\| bins \d+ count (\d+) width (\S+)")]
    private static partial Regex Bins();
}
