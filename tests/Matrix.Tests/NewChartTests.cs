// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Charts;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Xunit;
using static Matrix.Tests.ChartSample;

namespace Matrix.Tests;

/// <summary>Bubbles, radars, waterfalls, histograms, columns with lines, and trend lines; the numbers they are held against are Excel's.</summary>
public class NewChartTests
{
    private static readonly CultureInfo Hu = CultureInfo.GetCultureInfo("hu-HU");
    private static readonly DrawingPlace Place = new(new CellPos(1, 14), (0, 0), new CellPos(19, 22), (100_000, 50_000), (8_000_000, 190_500), (5_000_000, 3_400_000));

    private static (double W, double H) Measured(string text, TextLook look) => (text.Length * look.Size * 0.5, look.Size * 1.25);

    private static ChartPicture Picture(Chart chart, Sheet sheet, double w = 640, double h = 400) => ChartLayout.Of(chart, ChartData.Of(chart, sheet), w, h, 1, Measured);

    private static ChartPicture Picture(Sheet sheet, Drawing d) => Picture(Chart.Of(sheet, d)!, sheet);

    private static Drawing Only(Sheet sheet) => Drawing.Of(sheet).Single(d => d.Kind == DrawingKind.Chart);

    private static ChartSource Source(Calc c, params string[] areas) => c.Ed.ChartSourceFor(c.S, [.. areas.Select(Calc.Range)]);

    private static List<string> Texts(ChartPicture p) => [.. p.Shapes.OfType<TextShape>().Select(t => t.Text)];

    private static Drawing Add(Calc c, ChartForm form, string area, string? title = "")
    {
        c.Ed.AddChart(c.S, form, Source(c, area.Split(' ')), title, Place);
        return Drawing.Of(c.S)[^1];
    }

    /// <summary>Written, checked against the schema and read again: the picture is the same.</summary>
    private static Workbook Again(Workbook book)
    {
        var saved = XlsxWriter.Write(book);
        PreservationTests.AssertValid(saved);
        XlsxWriter.Verify(book, saved);
        return XlsxReader.Read(saved, Hu);
    }

    // ---- Trend lines, against the numbers Excel writes beside them ----

    private static readonly (double, double?)[] Points = [(1, 2.1), (2, 3.9), (3, 6.2), (4.5, 8.8), (5, 10.1), (7, 14), (8, 13.2), (10, 19.5)];

    [Theory]
    [InlineData(TrendKind.Linear, 2, null, 0.97801582018, new[] { 0.4359832636, 1.8348675035 })]
    [InlineData(TrendKind.Linear, 2, 0.0, 0.99447117476, new[] { 0, 1.8997245179 })]
    [InlineData(TrendKind.Linear, 2, 2.0, 0.97801582018, new[] { 2, 1.6022038567 })]
    [InlineData(TrendKind.Polynomial, 2, null, 0.97801582084, new[] { 0.43636116621, 1.8346710866, 1.8114465304e-5 })]
    [InlineData(TrendKind.Polynomial, 3, null, 0.98327263731, new[] { -1.3066323169, 3.4148495791, -0.34653900193, 0.021022432868 })]
    [InlineData(TrendKind.Polynomial, 4, null, 0.98968687451, new[] { 2.4259607537, -1.4418557891, 1.4515878310, -0.22619686786, 0.011243168402 })]
    // Of the highest powers Excel itself has the ninth figure different; worked out with more figures it is ours.
    [InlineData(TrendKind.Polynomial, 5, null, 0.99678069824, null)]
    [InlineData(TrendKind.Polynomial, 6, null, 0.999925382453, null)]
    [InlineData(TrendKind.Polynomial, 2, 1.0, 0.97737946860, new[] { 1, 1.6148091173, 0.017591845668 })]
    [InlineData(TrendKind.Polynomial, 2, 0.0, 0.97765536636, new[] { 0, 2.0048850952, -0.013587218210 })]
    [InlineData(TrendKind.Logarithmic, 2, null, 0.89102826114, new[] { -0.13739008111, 7.0237367303 })]
    [InlineData(TrendKind.Power, 2, null, 0.97810012009, new[] { 2.1024309256, 0.94894365963 })]
    [InlineData(TrendKind.Exponential, 2, null, 0.90913290951, new[] { 2.5661080134, 0.22383496506 })]
    [InlineData(TrendKind.Exponential, 2, 1.0, 0.82447824297, new[] { 1, 0.36402526646 })]
    public void ATrendIsTheOneOfExcel(TrendKind kind, int order, double? through, double fits, double[]? numbers)
    {
        var fit = TrendFit.Of(new ChartTrend(kind) { Order = order, Intercept = through }, Points)!;
        Assert.Equal(fits, fit.Fit!.Value, 10);
        if (numbers is not null)
        {
            Assert.Equal(numbers.Length, fit.Numbers.Count);
            Assert.All(numbers.Zip(fit.Numbers), n => Assert.Equal(n.First, n.Second, Math.Abs(n.First) * 1e-9 + 1e-13));
        }
    }

    [Fact]
    public void ATrendOfDaysIsExact()
    {
        // Days are large numbers; their squares differ in the last digits only.
        (double, double?)[] days = [(46023, 10), (46024, 14), (46027, 15), (46034, 22), (46042, 30)];
        var line = TrendFit.Of(new ChartTrend(TrendKind.Linear), days)!;
        Assert.Equal((0.98031496063, 0.98110299516), (Math.Round(line.Numbers[1], 11), Math.Round(line.Fit!.Value, 11)));
        // Seen from another day it is the same curve.
        var curve = TrendFit.Of(new ChartTrend(TrendKind.Polynomial) { Order = 4 }, days)!;
        var near = TrendFit.Of(new ChartTrend(TrendKind.Polynomial) { Order = 4 }, [.. days.Select(d => (d.Item1 - 46023, d.Item2))])!;
        Assert.All(curve.Curve(20).Zip(near.Curve(20)), p => Assert.Equal(p.First.Y, p.Second.Y, 6));
        // Five points can hold a curve of the fourth power and no higher one.
        Assert.Equal(1, curve.Fit!.Value, 9);
        Assert.Equal(5, TrendFit.Of(new ChartTrend(TrendKind.Polynomial) { Order = 6 }, days)!.Numbers.Count);
    }

    [Fact]
    public void AnAverageIsTakenOfTheLastValues()
    {
        static string Said(params (double, double?)[] p) => string.Join(" ", TrendFit.Of(new ChartTrend(TrendKind.Average), p)?.Points.Select(v => $"{v.X}:{v.Y}") ?? []);
        // As Excel has it: what is missing is left out of the average, and points are taken in the order of the cells.
        Assert.Equal("2:2 3:6 4:6 5:11", Said((1, 2), (2, null), (3, 6), (4, null), (5, 11)));
        Assert.Equal("1:6,5 3:4 9:10,5 2:10".Replace(',', '.'), Said((5, 11), (1, 2), (3, 6), (9, 15), (2, 5)).Replace(',', '.'));
        Assert.Equal("", Said((1, 2)));
    }

    [Fact]
    public void WhereThereCanBeNoLineThereIsNone()
    {
        static TrendFit? Of(TrendKind kind, params (double, double?)[] p) => TrendFit.Of(new ChartTrend(kind), p);
        Assert.Null(Of(TrendKind.Linear, (1, 2)));
        Assert.Null(Of(TrendKind.Linear, (1, 2), (1, 3)));
        Assert.Null(Of(TrendKind.Exponential, (1, 3), (2, -1), (3, 2)));
        Assert.Null(Of(TrendKind.Logarithmic, (0, 3), (2, 1), (3, 2)));
        Assert.Null(Of(TrendKind.Power, (1, 3), (2, 0), (3, 2)));
        Assert.Null(Of(TrendKind.Linear));
        // Values that are all the same are a level line.
        Assert.Equal((1, 5.0), (Of(TrendKind.Linear, (1, 5), (2, 5), (3, 5))!.Fit, Math.Round(Of(TrendKind.Linear, (1, 5), (2, 5), (3, 5))!.Numbers[0], 9)));
        Assert.NotNull(Of(TrendKind.Linear, (1e150, 1e150), (2e150, 3e150), (3e150, 2e150)));
    }

    [Fact]
    public void AnEquationIsWrittenToBeRead()
    {
        string Words(ChartTrend t) => TrendFit.Of(t with { ShowsEquation = true, ShowsFit = true }, Points)!.Words(Hu);
        Assert.Equal("y = 1,8349x + 0,436\nR² = 0,978", Words(new ChartTrend(TrendKind.Linear)));
        Assert.Equal("y = 0,021x³ − 0,3465x² + 3,4148x − 1,3066\nR² = 0,9833", Words(new ChartTrend(TrendKind.Polynomial) { Order = 3 }));
        Assert.Equal("y = 7,0237·ln(x) − 0,1374\nR² = 0,891", Words(new ChartTrend(TrendKind.Logarithmic)));
        Assert.Equal("y = 2,1024·x^0,9489\nR² = 0,9781", Words(new ChartTrend(TrendKind.Power)));
        Assert.Equal("y = 2,5661·e^(0,2238x)\nR² = 0,9091", Words(new ChartTrend(TrendKind.Exponential)));
        Assert.Equal("y = 1,8997x\nR² = 0,9945", Words(new ChartTrend(TrendKind.Linear) { Intercept = 0 }));
        Assert.Equal("", TrendFit.Of(new ChartTrend(TrendKind.Average) { ShowsEquation = true }, Points)!.Words(Hu));
    }

    [Fact]
    public void ATrendGoesOnBeyondTheValues()
    {
        var c = new Calc("hu-HU").Fill("A1", "Hónap|Bevétel/jan.|100/febr.|120/márc.|140/ápr.|160");
        var d = Add(c, new ChartForm(ChartKind.Column), "A1:B5", null);
        c.Ed.SetChartTrend(c.S, d, 0, new ChartTrend(TrendKind.Linear) { Forward = 2, ShowsEquation = true });
        var p = Picture(c.S, Drawing.Of(c.S)[0]);
        var line = Assert.Single(p.Shapes.OfType<LineShape>(), l => l is { Role: ShapeRole.Mark, Clipped: true });
        // It begins over the first column, goes over the end of every other one, and two places farther.
        List<Frame> bars = [.. p.Hits.Select(h => h.Box!.Value)];
        Assert.Equal((bars[0].Center.X, bars[0].Y), (line.Points[0].X, line.Points[0].Y), new Near());
        var step = bars[1].Center.X - bars[0].Center.X;
        Assert.Equal(bars[3].Center.X + (2 * step), line.Points[1].X, 6);
        Assert.Equal(bars[0].Y - (5 * (bars[0].Y - bars[1].Y)), line.Points[1].Y, 6);
        Assert.True(p.Plot.Contains(line.Points[1].X, line.Points[1].Y));
        Assert.Contains(Texts(p), t => t == "y = 20x + 80");
        // Lying bars have it standing.
        c.Ed.SetChartForm(c.S, Drawing.Of(c.S)[0], new ChartForm(ChartKind.Bar));
        p = Picture(c.S, Drawing.Of(c.S)[0]);
        line = Assert.Single(p.Shapes.OfType<LineShape>(), l => l is { Role: ShapeRole.Mark, Clipped: true });
        bars = [.. p.Hits.Select(h => h.Box!.Value)];
        Assert.Equal((bars[0].Right, bars[0].Center.Y), (line.Points[0].X, line.Points[0].Y), new Near());
        // On top of each other, and around a circle, there is none.
        c.Ed.SetChartForm(c.S, Drawing.Of(c.S)[0], new ChartForm(ChartKind.Pie));
        Assert.Equal("refused.chartTrend", Assert.Throws<EditRefusedException>(() => c.Ed.SetChartTrend(c.S, Drawing.Of(c.S)[0], 0, new ChartTrend(TrendKind.Linear))).Key);
        Again(c.Book);
    }

    [Fact]
    public void ATrendIsChangedAndTakenAway()
    {
        var c = new Calc("hu-HU").Fill("A1", Numbers);
        var d = Add(c, new ChartForm(ChartKind.Line), "A1:C7");
        var before = c.Book.Package!.Xml(d.ChartPart!)!.ToString();
        ChartTrend? Now() => Chart.Of(c.S, Drawing.Of(c.S)[0])!.Groups[0].Series[1].Trends.FirstOrDefault();
        foreach (var t in (ChartTrend[])[new(TrendKind.Linear) { Forward = 1.5, Backward = 0.5, Intercept = 3 }, new(TrendKind.Polynomial) { Order = 4, ShowsFit = true }, new(TrendKind.Average) { Period = 3 }, new(TrendKind.Exponential) { ShowsEquation = true }, new(TrendKind.Logarithmic), new(TrendKind.Power) { Forward = 2 }])
        {
            c.Ed.SetChartTrend(c.S, d, 1, t);
            var now = Now()!;
            Assert.Equal((t.Kind, t.Forward, t.Backward, t.Intercept, t.ShowsEquation, t.ShowsFit), (now.Kind, now.Forward, now.Backward, now.Intercept, now.ShowsEquation, now.ShowsFit));
            Assert.Equal((t.Order, t.Period), (now.Order, now.Period));
            Assert.Null(Chart.Of(c.S, d)!.Groups[0].Series[0].Trends.FirstOrDefault());
            Again(c.Book);
            // It has a place in the list of colours, too.
            Assert.Contains(Texts(Picture(c.S, d)), s => s.Contains("(Kiadás)"));
        }
        c.Ed.SetChartTrend(c.S, d, 1, null);
        Assert.Equal(before, c.Book.Package!.Xml(d.ChartPart!)!.ToString());
    }

    // ---- Histograms ----

    [Theory]
    // What Excel makes of the same numbers by itself.
    [InlineData("5 4 3 5 5 2 4 4 3 5 1 4 3 4 5 3", "1 – 2,6:2 2,6 – 4,2:9 4,2 – 5,8:5")]
    [InlineData("1 2 10", "1 – 13:3")]
    [InlineData("5 5 5", "5 – 10:3")]
    [InlineData("5", "5 – 10:1")]
    [InlineData("0,001 0,0015 0,002 0,0021 0,0034 0,004", "0,001 – 0,0032:4 0,0032 – 0,0054:2")]
    [InlineData("100000 150000 1200000 2100000 340000 4000000 880000", "100000 – 2700000:6 2700000 – 5300000:1")]
    [InlineData("5 3 4 9 1", "1 – 7,1:4 7,1 – 13,2:1")]
    public void TheStepsOfAHistogramAreThoseOfExcel(string values, string expected) => Assert.Equal(expected, Bins(values, new ChartBins()));

    private static string Bins(string values, ChartBins bins)
    {
        var c = new Calc("hu-HU").Fill("A1", "Szám/" + values.Replace(' ', '/'));
        c.Ed.AddChart(c.S, new ChartForm(ChartKind.Histogram), new ChartSource(c.S, [.. Enumerable.Range(0, values.Split(' ').Length + 1)], [0], 1, 0, false), "", Place);
        if (bins != new ChartBins())
        {
            c.Ed.SetChartBins(c.S, Only(c.S), bins);
        }
        var again = Again(c.Book).Sheets[0];
        var data = ChartData.Of(Chart.Of(again, Only(again))!, again).Series[0];
        return string.Join(" ", Enumerable.Range(0, data.Values.Count).Select(i => $"{data.Categories.Values[i].Text}:{data.Values[i]}"));
    }

    public static TheoryData<double?, int?, double?, double?, string> Wanted => new()
    {
        // Sixty numbers, and how many of them Excel counts into each step.
        { null, 7, null, null, "4 8 12 10 11 10 5" }, { null, null, 40, 80, "10 18 16 3 13" }, { 15, null, 40, 80, "10 14 14 9 13" }, { null, 5, 40, 80, "10 13 12 12 13" }, { null, null, null, 50, "8 11 41" },
    };

    [Theory]
    [MemberData(nameof(Wanted))]
    public void TheCountsAreThoseOfExcel(double? width, int? count, double? under, double? over, string expected)
    {
        var values = string.Join(" ", Enumerable.Range(0, 60).Select(i => Math.Round(20 + (i * 7919 % 101 / 101.0 * 60) + (i * 104729 % 97 / 97.0 * 25), 1).ToString(Hu)));
        Assert.Equal(expected, string.Join(" ", Bins(values, new ChartBins(width, count, under, over)).Split(' ').Where(p => p.Contains(':')).Select(p => p.Split(':')[1])));
    }

    [Fact]
    public void StepsAsTheUserWantsThem()
    {
        const string Values = "12 18 25 31 33 38 41 47 52 58 63 95";
        Assert.Equal("12 – 32:4 32 – 52:5 52 – 72:2 72 – 92:0 92 – 112:1", Bins(Values, new ChartBins(20)));
        Assert.Equal("12 – 39,67:6 39,67 – 67,33:5 67,33 – 95:1", Bins(Values, new ChartBins(Count: 3)).Replace("39,66667", "39,67").Replace("67,33333", "67,33"));
        Assert.Equal("≤ 20:2 20 – 30:1 30 – 40:3 40 – 50:2 50 – 60:2 > 60:2", Bins(Values, new ChartBins(10, null, 20, 60)));
        Assert.Equal("≤ 30:3 30 – 60:7 > 60:2", Bins(Values, new ChartBins(null, 3, 30, 60)));
        var c = new Calc("hu-HU").Fill("A1", "a/1/2/3");
        var d = Add(c, new ChartForm(ChartKind.Histogram), "A1:A4");
        Assert.Equal("refused.chartBins", Assert.Throws<EditRefusedException>(() => c.Ed.SetChartBins(c.S, d, new ChartBins(-1))).Key);
        Assert.Equal("refused.chartLimits", Assert.Throws<EditRefusedException>(() => c.Ed.SetChartBins(c.S, d, new ChartBins(Under: 3, Over: 2))).Key);
    }

    [Fact]
    public void AHistogramCountsNumbersOnlyAndStandsOnTheGround()
    {
        var c = new Calc("hu-HU").Fill("A1", "Súly/60/61/62/63/n. a.//64/65/=HIÁNYZIK()/66/67/68/69");
        var d = Add(c, new ChartForm(ChartKind.Histogram), "A1:A14", null);
        var p = Picture(c.S, d);
        Assert.Equal(10, ChartData.Of(Chart.Of(c.S, d)!, c.S).Series[0].Values.Sum());
        Assert.Contains("0", Texts(p));
        Assert.Contains("Súly", Texts(p));
        List<Frame> bars = [.. p.Hits.Select(h => h.Box!.Value)];
        // Side by side, without anything between them.
        Assert.All(bars.Zip(bars.Skip(1)), b => Assert.Equal(b.First.Right, b.Second.X, 6));
        Assert.All(bars, b => Assert.Equal(p.Plot.Bottom, b.Bottom, 6));
    }

    // ---- Waterfalls ----

    private const string Falls = "Tétel|Összeg/Nyitó|1000/Fizetés|450/Lakbér|-300/Élelem|-220/Egyenleg|930/Ajándék|100/Autó|-1100/Záró|-70";

    [Fact]
    public void EveryBarOfAWaterfallGoesOnWhereTheOneBeforeEnded()
    {
        var c = new Calc("hu-HU").Fill("A1", Falls);
        var d = Add(c, new ChartForm(ChartKind.Waterfall), "A1:B9");
        var chart = Chart.Of(c.S, d)!;
        // Sums are found by themselves: they are what the changes before them have come to.
        Assert.Equal([0, 4, 7], chart.Groups[0].Series[0].Totals.Order());
        var p = Picture(c.S, d);
        Assert.Equal(["Növekedés", "Csökkenés", "Végösszeg"], Texts(p).Where(t => t is "Növekedés" or "Csökkenés" or "Végösszeg"));
        List<Frame> b = [.. p.Hits.Select(h => h.Box!.Value)];
        var unit = b[0].H / 1000;
        var zero = b[0].Bottom;
        (double From, double To)[] ends = [(0, 1000), (1000, 1450), (1150, 1450), (930, 1150), (0, 930), (930, 1030), (-70, 1030), (-70, 0)];
        Assert.All(ends.Zip(b), x => Assert.Equal((Math.Round(zero - (x.First.From * unit), 3), Math.Round(zero - (x.First.To * unit), 3)), (Math.Round(x.Second.Bottom, 3), Math.Round(x.Second.Y, 3))));
        // Colours by what they are: up, down, sums.
        var fills = p.Shapes.OfType<BoxShape>().Where(s => s is { Role: ShapeRole.Mark, Clipped: true }).Select(s => s.Fill.Value).ToList();
        var theme = c.Book.Styles.Colors;
        Assert.Equal([theme.Theme(6), theme.Theme(4), theme.Theme(5), theme.Theme(5), theme.Theme(6), theme.Theme(4), theme.Theme(5), theme.Theme(6)], fills);
        // The values stand beside their bars, the names under all of them.
        Assert.Contains("-300", Texts(p).Select(t => t.Replace('−', '-')));
        Assert.True(p.Shapes.OfType<TextShape>().Single(t => t.Text == "Záró").Box.Y > p.Plot.Bottom - 1);
        Assert.Equal(7, p.Shapes.OfType<LineShape>().Count(l => l.Role == ShapeRole.Axis && l.Points[0].Y == l.Points[1].Y && l.Points[1].X - l.Points[0].X < p.Plot.W / 4));
        Again(c.Book);
    }

    [Fact]
    public void ASumThatIsSomethingElseIsWhereTheRestGoesOnFrom()
    {
        // Measured with Excel: a sum shows its own number, and what follows is counted from there.
        var c = new Calc("hu-HU").Fill("A1", "Tétel|Összeg/a|1000/b|450/Sum|500/c|-300/d|-200/e|50");
        var d = Add(c, new ChartForm(ChartKind.Waterfall), "A1:B7");
        Assert.Empty(Chart.Of(c.S, d)!.Groups[0].Series[0].Totals);
        c.Ed.SetChartTotals(c.S, d, new HashSet<int> { 2, 4 });
        var p = Picture(c.S, d);
        List<Frame> b = [.. p.Hits.Select(h => h.Box!.Value)];
        var (unit, zero) = (b[0].H / 1000, b[0].Bottom);
        (double From, double To)[] ends = [(0, 1000), (1000, 1450), (0, 500), (200, 500), (-200, 0), (-200, -150)];
        Assert.All(ends.Zip(b), x => Assert.Equal((Math.Round(zero - (x.First.From * unit), 3), Math.Round(zero - (x.First.To * unit), 3)), (Math.Round(x.Second.Bottom, 3), Math.Round(x.Second.Y, 3))));
        Again(c.Book);
    }

    [Fact]
    public void TheNewerChartsAreChangedLikeTheOthers()
    {
        var c = new Calc("hu-HU").Fill("A1", Falls);
        var d = Add(c, new ChartForm(ChartKind.Waterfall), "A1:B9", "Háztartás");
        Assert.True(d.CanChange);
        Assert.Equal("xl/charts/chartEx1.xml", d.ChartPart);
        // Excel opens no file with such a chart where these two are missing.
        Assert.Equal(["chartColorStyle", "chartStyle"], c.Book.Package!.Rels(d.ChartPart!).Select(r => r.Kind).Order());
        Chart Now() => Chart.Of(c.S, Only(c.S))!;
        c.Ed.SetChartTitle(c.S, d, "Két\nsor");
        Assert.Equal("Két\nsor", ChartData.Of(Now(), c.S).Title);
        c.Ed.SetChartAxisTitle(c.S, d, "1", "Forint");
        Assert.Contains("Forint", Texts(Picture(c.S, d)));
        c.Ed.SetChartLimits(c.S, d, "1", -500, 2000);
        Assert.Equal((-500, 2000), (Now().Axes[1].Min, Now().Axes[1].Max));
        c.Ed.SetChartLegend(c.S, d, Side.Right);
        Assert.Equal(Side.Right, Now().Legend!.Side);
        c.Ed.SetChartLabels(c.S, d, false);
        Assert.Null(Now().Groups[0].Series[0].Labels);
        c.Ed.SetChartLabels(c.S, d, true);
        Assert.True(Now().Groups[0].Series[0].Labels!.Value);
        // All that go down at once, and a single one.
        c.Ed.SetChartColor(c.S, d, 0, -2, new Rgb(0xAA0000));
        c.Ed.SetChartColor(c.S, d, 0, 1, new Rgb(0x00AA00));
        Assert.Equal([1, 2, 3, 6], Now().Groups[0].Series[0].Points.Keys.Order());
        Again(c.Book);
        c.Ed.SetChartColor(c.S, d, 0, -2, null);
        Assert.Equal([1], Now().Groups[0].Series[0].Points.Keys);
        c.Ed.SetChartSource(c.S, d, Source(c, "A1:B6"));
        Assert.Equal((5, 0), (ChartData.Of(Now(), c.S).Series[0].Values.Count, Now().Groups[0].Series[0].Points.Count));
        Assert.Equal("Két\nsor", ChartData.Of(Again(c.Book).Sheets[0] is var s ? Chart.Of(s, Only(s))! : null!, s).Title);
        c.Ed.SetChartTitle(c.S, d, "");
        c.Ed.SetChartAxisTitle(c.S, d, "1", "");
        c.Ed.SetChartLegend(c.S, d, null);
        c.Ed.SetChartLimits(c.S, d, "1", null, null);
        Assert.Equal((null, "", null), (Now().Legend, ChartData.Of(Now(), c.S).Title, Now().Axes[1].Max));
        Again(c.Book);
    }

    [Fact]
    public void AnOldChartBecomesANewerOneAndBack()
    {
        var c = new Calc("hu-HU").Fill("A1", Falls);
        var d = Add(c, new ChartForm(ChartKind.Column), "A1:B9", "Háztartás");
        c.Ed.DescribeDrawing(c.S, d, "Mire megy el");
        var before = XlsxWriter.Write(c.Book);
        foreach (var form in (ChartForm[])[new(ChartKind.Waterfall), new(ChartKind.Histogram), new(ChartKind.Line), new(ChartKind.Waterfall)])
        {
            c.Ed.SetChartForm(c.S, Only(c.S), form);
            d = Only(c.S);
            Assert.Equal((form, "Háztartás", "Mire megy el"), (ChartForm.Of(Chart.Of(c.S, d)!), ChartData.Of(Chart.Of(c.S, d)!, c.S).Title, d.Description));
            // Nothing of the one before is left in the file.
            string[] parts = [.. c.Book.Package!.PartNames.Where(p => p.StartsWith("xl/charts/", StringComparison.Ordinal) && !p.EndsWith(".rels", StringComparison.Ordinal)).Select(p => p[10..].TrimEnd(".xml".ToCharArray()).TrimEnd('1', '2'))];
            Assert.Equal(form.IsNewer ? ["chartEx", "colors", "style"] : ["chart"], parts.Order());
            Again(c.Book);
        }
        while (c.Book.History.CanUndo && ChartForm.Of(Chart.Of(c.S, Only(c.S))!)!.Kind != ChartKind.Column)
        {
            c.Book.History.Undo();
        }
        Assert.Equal(OoxmlPackage.Read(before).Bytes("xl/charts/chart1.xml"), OoxmlPackage.Read(XlsxWriter.Write(c.Book)).Bytes("xl/charts/chart1.xml"));
        // Data from many places cannot be taken along; and Excel has none of the newer ones on a sheet of its own.
        var (book, sheet) = One(Numbers, Space(Bars(Series(0, 'B') + Series(1, 'C', last: 5)) + Axes()));
        Assert.Equal("refused.chartPlaces", Assert.Throws<EditRefusedException>(() => new Editor(book).SetChartForm(sheet, Only(sheet), new ChartForm(ChartKind.Waterfall))).Key);
        Assert.Null(Editor.SketchChart(sheet, Only(sheet), new ChartForm(ChartKind.Waterfall)));
        book = XlsxReader.Read(Build(), Hu);
        sheet = book.FindSheet("Nagy diagram")!;
        Assert.Equal("refused.chartOwnSheet", Assert.Throws<EditRefusedException>(() => new Editor(book).SetChartForm(sheet, Only(sheet), new ChartForm(ChartKind.Histogram))).Key);
    }

    // ---- Bubbles ----

    [Fact]
    public void TheSurfaceOfABubbleIsItsNumber()
    {
        var c = new Calc("hu-HU").Fill("A1", "x|y|méret/1|10|5/2|14|20/3|8|45/5|20|80/7|12|/9|25|-125");
        var d = Add(c, new ChartForm(ChartKind.Bubble), "A1:C7");
        var p = Picture(c.S, d);
        // The largest one first; what has no size, or one below zero, is left out.
        Assert.Equal([3, 2, 1, 0], p.Hits.Select(h => h.Point));
        var r = p.Hits.Select(h => h.Radius).ToList();
        // A quarter of the shorter side for the largest number, the one below zero counted as well.
        Assert.Equal(Math.Min(p.Plot.W, p.Plot.H) / 8 * Math.Sqrt(80 / 125.0), r[0], 6);
        Assert.All(((double[])[80, 45, 20, 5]).Zip(r), b => Assert.Equal(Math.Sqrt(b.First / 80), b.Second / r[0], 6));
        // Every bubble is inside as a whole.
        Assert.All(p.Hits, h => Assert.True(p.Plot.Grown(0.5).Contains(h.At.X - h.Radius, h.At.Y - h.Radius) && p.Plot.Grown(0.5).Contains(h.At.X + h.Radius, h.At.Y + h.Radius)));
        Assert.Equal(3, p.HitAt(p.Hits[0].At.X + (r[0] * 0.9), p.Hits[0].At.Y, 0)!.Point);
        var w = ChartLayout.Words(Chart.Of(c.S, d)!, ChartData.Of(Chart.Of(c.S, d)!, c.S), p.Hits[0]);
        Assert.Equal(("5", "20", "80"), (w.Category, w.Value, w.Size));
        c.Ed.SetChartLabels(c.S, d, true);
        Assert.Contains("45", Texts(Picture(c.S, d)));
        Assert.Equal("A1:C7", ChartSource.Of(Chart.Of(c.S, d)!, c.S)!.Address);
        Again(c.Book);
    }

    [Fact]
    public void BubblesOfAFile()
    {
        static ChartPicture P(string rest, int scale = 100) => One("x|y|méret/1|10|5/2|14|20/3|8|45/9|25|-125", Space(Bubbles(Bubble(0, 'A', 'B', 'C').Replace("$7", "$5"), scale, rest) + TwoValues(), legend: "")) is var (_, s) ? Picture(s, Only(s)) : null!;
        // Those below zero are empty inside.
        var p = P("").Hits;
        Assert.Equal(3, p.Count);
        var all = One("x|y|méret/1|10|5/2|14|20/3|8|45/9|25|-125", Space(Bubbles(Bubble(0, 'A', 'B', 'C').Replace("$7", "$5")).Replace("showNegBubbles val=\"0\"", "showNegBubbles val=\"1\"") + TwoValues(), legend: "")) is var (_, sheet) ? Picture(sheet, Only(sheet)) : null!;
        Assert.Equal((4, true, false), (all.Hits.Count, all.Shapes.OfType<PointShape>().First().Fill.IsNone, all.Shapes.OfType<PointShape>().First().Line.IsNone));
        var wide = P("<c:sizeRepresents val=\"w\"/>").Hits;
        Assert.Equal(45.0 / 20, wide[0].Radius / wide[1].Radius, 6);
        Assert.True(P("", 200).Hits[0].Radius > 1.5 * p[0].Radius);
        // Two columns of numbers: how high and how large, one after the other.
        var c = new Calc("hu-HU").Fill("A1", "Név|Magas|Nagy/a|10|5/b|14|20/c|8|45");
        var d = Add(c, new ChartForm(ChartKind.Bubble), "A1:C4");
        var data = Assert.Single(ChartData.Of(Chart.Of(c.S, d)!, c.S).Series);
        Assert.Equal(("1 2 3", "10 14 8", "5 20 45"), (string.Join(" ", data.X), string.Join(" ", data.Values), string.Join(" ", data.Sizes)));
        Again(c.Book);
    }

    // ---- Radars ----

    [Fact]
    public void ARadarHasItsNamesAround()
    {
        var c = new Calc("hu-HU").Fill("A1", "Jellemző|Anna|Béla/Gyors|7|5/Erős|4|8/Olcsó|10|3/Szép|6|6");
        var d = Add(c, new ChartForm(ChartKind.Radar, Lines: true), "A1:C5");
        var p = Picture(c.S, d);
        // The lines from the middle outwards.
        var spokes = p.Shapes.OfType<LineShape>().Where(l => l is { Role: ShapeRole.Grid, Points.Count: 2 }).ToList();
        var center = spokes[0].Points[0];
        var full = center.Y - spokes[0].Points[1].Y;
        Assert.Equal(4, spokes.Count);
        // Ten is at the edge: no room is left around, as in Excel. Up, right, down, left.
        Assert.Equal((0, 0.7), (p.Hits[0].At.X - center.X, (center.Y - p.Hits[0].At.Y) / full), new Near());
        Assert.Equal((0.4, 0), ((p.Hits[1].At.X - center.X) / full, p.Hits[1].At.Y - center.Y), new Near());
        Assert.Equal((0, 1), (p.Hits[2].At.X - center.X, (p.Hits[2].At.Y - center.Y) / full), new Near());
        Assert.Equal(0.6, (center.X - p.Hits[3].At.X) / full, 6);
        TextShape T(string text) => p.Shapes.OfType<TextShape>().Single(t => t.Text == text);
        Assert.True(T("Gyors").Box.Bottom <= center.Y - full && T("Erős").Box.X >= center.X + full && T("Olcsó").Box.Y >= center.Y + full && T("Szép").Box.Right <= center.X - full);
        Assert.Contains("10", Texts(p));
        // The line comes back to where it began.
        var line = p.Shapes.OfType<LineShape>().First(l => l.Role == ShapeRole.Mark && l.Points.Count == 5);
        Assert.Equal(line.Points[0], line.Points[^1]);
        Assert.Equal((4, 8), (p.Hits.Count(h => h.Series == 0), p.Hits.Count));
        Again(c.Book);
    }

    private sealed class Near : IEqualityComparer<(double, double)>
    {
        public bool Equals((double, double) a, (double, double) b) => Math.Abs(a.Item1 - b.Item1) < 1e-4 && Math.Abs(a.Item2 - b.Item2) < 1e-4;

        public int GetHashCode((double, double) v) => 0;
    }

    [Theory]
    [InlineData("gap", 2, false)]
    [InlineData("span", 1, true)]
    [InlineData("zero", 1, true)]
    public void ARadarWithAMissingValue(string blanks, int parts, bool closed)
    {
        var (_, sheet) = One("Név|a/p|5/q|/r|3/s|2/t|4/u||", Space(Radar(Series(0, 'B', Accent(1, true) + NoMark)) + WebAxes, blanks: blanks));
        var lines = Picture(sheet, Only(sheet)).Shapes.OfType<LineShape>().Where(l => l.Role == ShapeRole.Mark && !l.Points.All(p => p.Y == l.Points[0].Y)).ToList();
        // p stands alone between the two gaps; r, s and t hang together.
        Assert.Equal(blanks == "gap" ? 1 : parts, lines.Count);
        Assert.Equal(closed, lines[0].Points[0] == lines[0].Points[^1]);
        if (blanks == "gap")
        {
            Assert.Equal(3, lines[0].Points.Count);
            Assert.Single(Picture(sheet, Only(sheet)).Shapes.OfType<PointShape>());
        }
    }

    // ---- Columns with a line, and an axis of its own ----

    [Fact]
    public void ASeriesGetsMarksAndAnAxisOfItsOwn()
    {
        var c = new Calc("hu-HU").Fill("A1", Numbers);
        var d = Add(c, new ChartForm(ChartKind.Column), "A1:C7 E1:E7");
        Chart Now() => Chart.Of(c.S, Only(c.S))!;
        string Said() => string.Join(" | ", Now().Groups.Select(g => $"{g.Kind} {string.Join(",", g.Series.Select(s => s.Index))} {(ChartEdit.AxesOf(Now()).Second is { } second && Now().AxesOf(g)!.Value.Value.Id == second.Value.Id ? "2" : "1")}"));
        Assert.Equal("Column 0,1,2 1", Said());
        c.Ed.SetChartSeries(c.S, d, 2, ChartKind.Line, true);
        Assert.Equal("Column 0,1 1 | Line 2 2", Said());
        Assert.Equal(new ChartForm(ChartKind.Column, Lines: true), ChartForm.Of(Now()));
        var p = Picture(c.S, d);
        // Its numbers stand at the right side, written as in the cells.
        Assert.Contains(p.Shapes.OfType<TextShape>(), t => t.Text is "0,3" && t.Box.X > p.Plot.Right);
        // The points of the line stand over the middle of their columns.
        Assert.Equal((p.Hits.First(h => h.Series == 0).Box!.Value.Right, p.Hits.First(h => h.Series == 2).At.X), (p.Hits.First(h => h.Series == 2).At.X, p.Hits.First(h => h.Series == 1).Box!.Value.X), new Near());
        Again(c.Book);
        c.Ed.SetChartSeries(c.S, d, 1, ChartKind.Area, false);
        Assert.Equal("Column 0 1 | Line 2 2 | Area 1 1", Said());
        Again(c.Book);
        c.Ed.SetChartSeries(c.S, d, 2, ChartKind.Column, false);
        Assert.Equal(("Column 0,2 1 | Area 1 1", 2), (Said(), Now().Axes.Count));
        c.Ed.SetChartSeries(c.S, d, 1, ChartKind.Column, false);
        Assert.Equal("Column 0,1,2 1", Said());
        // The last one at the usual axis stays there.
        c.Ed.SetChartSource(c.S, d, Source(c, "A1:B7"));
        c.Ed.SetChartSeries(c.S, d, 0, ChartKind.Line, true);
        Assert.Equal("Line 0 1", Said());
        Again(c.Book);
        c.Ed.SetChartForm(c.S, d, new ChartForm(ChartKind.Pie));
        Assert.Equal("refused.chartMix", Assert.Throws<EditRefusedException>(() => c.Ed.SetChartSeries(c.S, d, 0, ChartKind.Line, false)).Key);
    }

    [Theory]
    // Money and percents, money and pieces: the line needs an axis of its own. Numbers of one kind share theirs.
    [InlineData("A1:B7 E1:E7", true)]
    [InlineData("A1:C7", false)]
    public void ColumnsWithALine(string areas, bool own)
    {
        var c = new Calc("hu-HU").Fill("A1", Numbers);
        var d = Add(c, new ChartForm(ChartKind.Column, Lines: true), areas);
        var chart = Chart.Of(c.S, d)!;
        Assert.Equal([ChartKind.Column, ChartKind.Line], chart.Groups.Select(g => g.Kind));
        Assert.Equal(own ? 4 : 2, chart.Axes.Count);
        // Other cells: the new series are columns, the line stays what it is.
        c.Ed.SetChartSource(c.S, d, Source(c, "A1:D7"));
        Assert.Equal(3, Chart.Of(c.S, d)!.Groups.Sum(g => g.Series.Count));
        Again(c.Book);
        c.Ed.SetChartForm(c.S, d, new ChartForm(ChartKind.Column, Stacking.Stacked));
        Assert.Equal((ChartKind.Column, 3, 2), (Assert.Single(Chart.Of(c.S, d)!.Groups).Kind, Chart.Of(c.S, d)!.Groups[0].Series.Count, Chart.Of(c.S, d)!.Axes.Count));
    }

    // ---- Charts are copied as charts ----

    [Theory]
    [InlineData(ChartKind.Column)]
    [InlineData(ChartKind.Waterfall)]
    public void AChartIsLaidSomewhereElse(ChartKind kind)
    {
        var c = new Calc("hu-HU").Fill("A1", Falls);
        var d = Add(c, new ChartForm(kind), "A1:B9", "Háztartás");
        var other = c.Ed.AddSheet(1, "Másik");
        var clip = c.Ed.CopyChart(c.S, d);
        // What has been done to the chart since does not matter: it was copied as it was.
        c.Ed.SetChartTitle(c.S, d, "Más");
        var index = c.Ed.PasteChart(clip, other, Place);
        var copy = Drawing.Of(other)[index];
        Assert.Equal(("Háztartás", Place.From), (ChartData.Of(Chart.Of(other, copy)!, other).Title, copy.From));
        Assert.NotEqual(copy.ChartPart, d.ChartPart);
        // The same cells, also from the other sheet; and each of them for itself.
        Assert.Equal(ChartSource.Of(Chart.Of(c.S, d)!, c.S)!.Address, ChartSource.Of(Chart.Of(other, copy)!, other)!.Address);
        c.Ed.SetInput(c.S, 1, 1, "5000");
        Assert.Equal(5000, ChartData.Of(Chart.Of(other, copy)!, other).Series[0].Values[0]);
        c.Ed.PasteChart(clip, c.S, Place);
        Assert.Equal(2, Drawing.Of(c.S).Select(x => x.Name).Distinct().Count());
        var again = Again(c.Book);
        Assert.Equal((2, 1), (Drawing.Of(again.Sheets[0]).Count, Drawing.Of(again.Sheets[1]).Count));
        // Cut and laid on the other sheet it is the same chart in another place.
        var cut = c.Ed.CopyChart(c.S, Drawing.Of(c.S)[0], cut: true);
        c.Ed.PasteChart(cut, other, Place);
        Assert.Equal((1, 2), (Drawing.Of(c.S).Count, Drawing.Of(other).Count));
        Assert.NotEqual(Drawing.Of(other)[0].Name, Drawing.Of(other)[1].Name);
        Assert.Equal("Más", ChartData.Of(Chart.Of(other, Drawing.Of(other)[1])!, other).Title);
        Again(c.Book);
        c.Book.History.Undo();
        Assert.Equal((2, 1), (Drawing.Of(c.S).Count, Drawing.Of(other).Count));
        while (c.Book.History.CanUndo)
        {
            c.Book.History.Undo();
        }
        Assert.Empty(Drawing.Of(c.S));
    }

    [Fact]
    public void ACopiedSheetHasItsOwnCharts()
    {
        var book = XlsxReader.Read(Build(), Hu);
        var ed = new Editor(book);
        // Data and charts on one sheet, one of each family, and one that shows another sheet.
        var sheet = book.FindSheet("Adatok")!;
        ed.AddChart(sheet, new ChartForm(ChartKind.Line), ed.ChartSourceFor(sheet, [Calc.Range("A1:C7")]), "Saját", Place);
        ed.AddChart(sheet, new ChartForm(ChartKind.Waterfall), ed.ChartSourceFor(sheet, [Calc.Range("A1:B7")]), "Esés", Place);
        var elsewhere = ed.AddSheet(2, "Külön");
        ed.SetInput(elsewhere, 0, 0, "1");
        ed.SetInput(elsewhere, 1, 0, "2");
        ed.AddChart(sheet, new ChartForm(ChartKind.Column), ed.ChartSourceFor(elsewhere, [Calc.Range("A1:A2")]), "Máshonnan", Place);
        var (copy, incomplete) = ed.DuplicateSheet(sheet);
        Assert.False(incomplete);
        var (old, now) = (Drawing.Of(sheet), Drawing.Of(copy));
        Assert.Equal(old.Select(d => (d.Name, d.From)), now.Select(d => (d.Name, d.From)));
        Assert.Empty(old.Select(d => d.ChartPart).Intersect(now.Select(d => d.ChartPart)));
        Sheet Shown(int i) => ChartSource.Of(Chart.Of(copy, now[i])!, copy)!.Sheet;
        Assert.Equal((copy, copy, elsewhere), (Shown(0), Shown(1), Shown(2)));
        ed.SetInput(copy, 1, 1, "999");
        Assert.Equal((999, 120), (ChartData.Of(Chart.Of(copy, now[0])!, copy).Series[0].Values[0], ChartData.Of(Chart.Of(sheet, old[0])!, sheet).Series[0].Values[0]));
        var again = Again(book);
        Assert.Equal(999, ChartData.Of(Chart.Of(again.FindSheet(copy.Name)!, Drawing.Of(again.FindSheet(copy.Name)!)[1])!, again.FindSheet(copy.Name)!).Series[0].Values[0]);
        // The sheet with all the kinds.
        (copy, incomplete) = ed.DuplicateSheet(book.FindSheet("Diagramok")!);
        Assert.Equal((false, All.Count), (incomplete, Drawing.Of(copy).Count));
        ed.DeleteSheet(copy);
        Again(book);
    }

    [Fact]
    public void StylesOfAChartGoAlong()
    {
        var file = OoxmlPackage.Read(Build(Numbers, [("Próba", Space(Bars(Series(0, 'B')) + Axes()))]));
        file.Set("xl/charts/style1.xml", Encoding.UTF8.GetBytes("<cs:chartStyle xmlns:cs=\"http://schemas.microsoft.com/office/drawing/2012/chartStyle\" id=\"201\"/>"), "application/vnd.ms-office.chartstyle+xml");
        file.AddRel("xl/charts/chart1.xml", "http://schemas.microsoft.com/office/2011/relationships/chartStyle", "xl/charts/style1.xml");
        var book = XlsxReader.Read(file.ToBytes(), Hu);
        var ed = new Editor(book);
        var sheet = book.FindSheet("Diagramok")!;
        ed.PasteChart(ed.CopyChart(sheet, Only(sheet)), sheet, Place);
        var package = book.Package!;
        Assert.Equal("xl/charts/style2.xml", package.RelOfKind(Drawing.Of(sheet)[1].ChartPart!, "chartStyle")!.Target);
        Assert.Equal(package.Bytes("xl/charts/style1.xml"), package.Bytes("xl/charts/style2.xml"));
        // Deleted, it takes along what is its own.
        ed.DeleteDrawing(sheet, Drawing.Of(sheet)[1]);
        Assert.False(book.Package!.Has("xl/charts/style2.xml"));
        Assert.True(book.Package.Has("xl/charts/style1.xml"));
    }
}
