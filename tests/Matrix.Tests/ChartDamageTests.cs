// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Charts;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Xunit;
using static Matrix.Tests.ChartSample;

namespace Matrix.Tests;

/// <summary>Charts whose descriptions are damaged at random: they are drawn or not, but nothing breaks and nothing goes on forever.</summary>
public class ChartDamageTests
{
    private static readonly CultureInfo Hu = CultureInfo.GetCultureInfo("hu-HU");

    private static readonly string[] Odd = ["", "-1", "0", "1", "2", "7", "99999999999", "1e308", "-1e308", "NaN", "INF", "x", "true", "poly", "exp", "power", "movingAvg", "r", "maxMin", "none", "percentStacked", "0.0000001", "46023", "#,##0", "yyyy", "[$-40E]", "waterfall", "clusteredColumn", "paretoLine",
        "funnel", "treemap", "sunburst", "boxWhisker", "both", "plus", "minus", "percentage", "stdDev", "stdErr", "cust", "fixedVal", "y", "inclusive", "overlapping", "90", "-45", "size"];

    /// <summary>Workbooks of Excel with the kinds and parts that came with 0.4.0.</summary>
    private static readonly string[] ByExcel = ["stock", "tree", "burst", "box", "funnel", "surface", "errors", "table", "mix", "more"];

    private static readonly string[] Formulas = ["Adatok!$B$2:$B$7", "Adatok!$A:$A", "Adatok!$1:$1", "Adatok!$B$2", "Nincs!$A$1:$A$5", "#REF!", "(Adatok!$B$2:$B$3,Adatok!$C$4:$C$6)", "OFFSET(Adatok!$B$1,1,0,3,1)", "=", "{1,2,\"a\"}", "_xlchart.v1.0", "Adatok!$A$1:$L$7", "1/0", "[1]X!$A$1"];

    private static byte[]? _file, _tied;

    private static byte[] Tied()
    {
        if (_tied is null)
        {
            var (c, _) = PivotChartTests.Start();
            foreach (var form in ((ChartForm[])[new(ChartKind.Column), new(ChartKind.Pie), new(ChartKind.Column, Lines: true)]))
            {
                c.Ed.AddPivotChart(c.Book.Sheets.SelectMany(s => s.Pivots.All).First(), form, null, PivotChartTests.Place);
            }
            c.Ed.SetChartColor(c.Book.Sheets.First(s => !s.Pivots.IsEmpty), Drawing.Of(c.Book.Sheets.First(s => !s.Pivots.IsEmpty))[0], 0, 1, new Rgb(0x336699));
            c.Ed.RenameSheet(c.Book.Sheets.First(s => s.Pivots.IsEmpty), "Adatok");
            _tied = XlsxWriter.Write(c.Book);
        }
        return _tied;
    }

    private static byte[] File()
    {
        if (_file is null)
        {
            var book = XlsxReader.Read(Build(), Hu);
            var ed = new Editor(book);
            var (sheet, data) = (book.FindSheet("Diagramok")!, book.FindSheet("Adatok")!);
            var place = new DrawingPlace(new CellPos(1, 14), (0, 0), new CellPos(19, 22), (100_000, 50_000), (8_000_000, 190_500), (5_000_000, 3_400_000));
            foreach (var (form, area) in ((ChartForm, string)[])[(new(ChartKind.Waterfall), "A1:B7"), (new(ChartKind.Histogram), "B1:B7"), (new(ChartKind.Column, Lines: true), "A1:C7"), (new(ChartKind.Bubble), "H1:J7")])
            {
                ed.AddChart(sheet, form, ed.ChartSourceFor(data, [Calc.Range(area)]), "Próba", place);
            }
            foreach (var form in ChartForm.Offered.Where(f => f.Kind >= ChartKind.Stock || f.Points == true || f is { IsMixed: true, Kind: ChartKind.Bar }))
            {
                ed.AddChart(sheet, form, ed.ChartSourceFor(data, [Calc.Range(form.Kind is ChartKind.Funnel or ChartKind.Treemap or ChartKind.Sunburst ? "A1:B7" : "A1:D7")]), "Próba", place);
            }
            _file = XlsxWriter.Write(book);
        }
        return _file;
    }

    public static TheoryData<int> Seeds => [.. Environment.GetEnvironmentVariable("MATRIX_LONG")?.Split('x') is [var seeds, _] && int.TryParse(seeds, out var one) ? [one] : Enumerable.Range(1, 4)];

    /// <summary>MATRIX_LONG=seed x rounds makes it longer.</summary>
    [Theory]
    [MemberData(nameof(Seeds))]
    public void DamagedChartsDoNoHarm(int seed)
    {
        var random = new Random(seed);
        var rounds = Environment.GetEnvironmentVariable("MATRIX_LONG")?.Split('x') is [_, var many] && int.TryParse(many, out var n) ? n : 60;
        T Any<T>(IReadOnlyList<T> all) => all[random.Next(all.Count)];
        for (var round = 0; round < rounds; round++)
        {
            // Every third one is tied to a pivot table.
            var package = OoxmlPackage.Read((round % 6) switch { 0 or 3 => Tied(), 1 => ExcelChartTests.Bytes(Any(ByExcel)), _ => File() });
            var parts = package.PartNames.Where(p => p.StartsWith("xl/charts/chart", StringComparison.Ordinal)).ToList();
            var part = Any(parts);
            var xml = package.Xml(part)!;
            var done = "";
            for (var i = 1 + random.Next(4); i > 0; i--)
            {
                var all = xml.Descendants().ToList();
                var e = Any(all);
                switch (random.Next(7))
                {
                    case 0 when e != xml && all.Count > 3: done += $" -{e.Name.LocalName}"; e.Remove(); break;
                    case 1: done += $" 2×{e.Name.LocalName}"; e.AddAfterSelf(new XElement(e)); break;
                    case 2 when all.Where(x => x.Name.LocalName == "f").ToList() is { Count: > 0 } f: var g = Any(f); g.Value = Any(Formulas); done += $" f={g.Value}"; break;
                    case 3 when all.Where(x => x.Name.LocalName is "v" && !x.HasElements).ToList() is { Count: > 0 } v: var w = Any(v); w.Value = Any(Odd); done += $" v={w.Value}"; break;
                    case 4: var other = Any(all); done += $" {e.Name.LocalName}→{other.Name.LocalName}"; e.Name = other.Name; break;
                    default:
                        if (all.Where(x => x.HasAttributes).ToList() is { Count: > 0 } with && Any(with) is var owner && Any(owner.Attributes().Where(a => !a.IsNamespaceDeclaration).ToList() is { Count: > 0 } own ? own : [new XAttribute("x", 1)]) is { Parent: not null } a)
                        {
                            a.Value = Any(Odd);
                            done += $" {owner.Name.LocalName}@{a.Name.LocalName}={a.Value}";
                        }
                        break;
                }
            }
            package.Set(part, xml);
            try
            {
                Try(package.ToBytes(), part, random);
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                Assert.Fail($"seed {seed}, round {round}, {part}:{done}\n{e}");
            }
        }
    }

    private static void Try(byte[] file, string part, Random random)
    {
        var book = XlsxReader.Read(file, Hu);
        var ed = new Editor(book);
        foreach (var sheet in book.Sheets)
        {
            foreach (var d in Drawing.Of(sheet))
            {
                if (Chart.Of(sheet, d) is not { } chart)
                {
                    continue;
                }
                Look(chart, sheet);
                _ = ChartSource.Of(chart, sheet);
                // The others are sound; of them some are enough.
                if (d.ChartPart != part && random.Next(8) > 0)
                {
                    continue;
                }
                void Do(Action act)
                {
                    try
                    {
                        act();
                    }
                    catch (EditRefusedException)
                    {
                    }
                    if (Chart.Of(sheet, Drawing.Of(sheet).First(x => x.Index == d.Index)) is { } now)
                    {
                        Look(now, sheet);
                        _ = Editor.LostBetween(chart, now);
                    }
                }
                Drawing Now() => Drawing.Of(sheet).First(x => x.Index == d.Index);
                var series = chart.Groups.SelectMany(g => g.Series).Select(s => s.Index).DefaultIfEmpty(0).First();
                for (var i = book.Sheets.Sum(s => s.Pivots.All.Count); i > 0; i--)
                {
                    // Whatever is done to the table is done to its charts, sound or not.
                    Do(() => ed.ChoosePivot(book.Sheets.SelectMany(s => s.Pivots.All).First(), "Bolt", random.Next(2) == 0 ? ["Kert"] : null));
                    Do(() => ed.SetChartButtons(sheet, Now(), random.Next(2) == 0));
                    ed.TakeStood();
                }
                var form = ChartForm.Offered[random.Next(ChartForm.Offered.Count)];
                _ = Editor.SketchChart(sheet, d, form) is { } sketch ? ChartLayout.Of(sketch, ChartData.Of(sketch, sheet), 60, 40, 1, (_, _) => (5, 5)) : null;
                switch (random.Next(13))
                {
                    case 0: Do(() => ed.SetChartForm(sheet, Now(), form)); break;
                    case 9: Do(() => ed.SetChartErrors(sheet, Now(), series, random.Next(3) == 0, random.Next(4) == 0 ? null : new ErrorLook(true, random.Next(2) == 0, (ErrorKind)random.Next(5), 5, sheet.IsWorksheet ? sheet.Name : null, Calc.Range("B2:B7"), Calc.Range("C2:C3")))); break;
                    case 10: Do(() => ed.SetChartTable(sheet, Now(), random.Next(4) > 0)); break;
                    case 11: Do(() => ed.SetChartBox(sheet, Now(), new ChartBox(random.Next(2) == 0, random.Next(2) == 0, random.Next(2) == 0, random.Next(2) == 0, random.Next(2) == 0))); break;
                    case 12: Do(() => ed.SetChartSeries(sheet, Now(), series, Editor.MarksOf(chart) is { Count: > 0 } marks ? marks[random.Next(marks.Count)] : ChartKind.Scatter, random.Next(2) == 0)); break;
                    case 1: Do(() => ed.SetChartTitle(sheet, Now(), "Új")); break;
                    case 2: Do(() => ed.SetChartTrend(sheet, Now(), series, new ChartTrend((TrendKind)random.Next(6)) { ShowsEquation = true, Forward = 1 })); break;
                    case 3: Do(() => ed.SetChartSeries(sheet, Now(), series, ChartKind.Line, true)); break;
                    case 4: Do(() => ed.SetChartLabels(sheet, Now(), true)); break;
                    case 5: Do(() => ed.SetChartColor(sheet, Now(), series, random.Next(-3, 3), new Rgb(0x00AA00))); break;
                    case 6: Do(() => ed.SetChartSource(sheet, Now(), ed.ChartSourceFor(book.FindSheet("Adatok") ?? book.Sheets[0], [Calc.Range(random.Next(2) == 0 ? "A1:C7" : "A1:E7")]))); break;
                    case 7 when sheet.IsWorksheet: Do(() => ed.PasteChart(ed.CopyChart(sheet, Now()), sheet, new DrawingPlace(default, default, new CellPos(5, 5), default, default, (1e6, 1e6)))); break;
                    default: Do(() => ed.SetChartBins(sheet, Now(), new ChartBins(5))); break;
                }
            }
        }
        XlsxWriter.Write(book);
    }

    private static void Look(Chart chart, Sheet sheet)
    {
        var picture = ChartLayout.Of(chart, ChartData.Of(chart, sheet), 400, 260, 1, (text, look) => (text.Length * look.Size * 0.5, look.Size * 1.25));
        foreach (var s in picture.Shapes)
        {
            var spots = s switch { LineShape l => l.Points, AreaShape a => a.Points, PointShape p => [p.Center], BoxShape b => [b.Box.Center], TextShape t => [t.Box.Center], SliceShape c => [c.Center], PatchShape q => [.. q.Pieces.SelectMany(x => x)], _ => (IReadOnlyList<Spot>)[] };
            Assert.True(spots.All(p => double.IsFinite(p.X) && double.IsFinite(p.Y)), $"{string.Join(" ", chart.Groups.Select(g => g.Kind))}: {(s as TextShape)?.Text} {s.GetType().Name} {string.Join(" ", chart.Groups.SelectMany(g => g.Series).Select(x => x.Xml.Parent))}");
        }
        Assert.True(picture.Shapes.Count < 200_000);
        foreach (var h in picture.Hits.Take(3))
        {
            _ = ChartLayout.Words(chart, ChartData.Of(chart, sheet), h);
        }
    }
}
