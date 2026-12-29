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

/// <summary>Charts: how the file is understood, how the axes are divided, where everything stands, and what is written back.</summary>
public class ChartTests
{
    private static readonly CultureInfo Hu = CultureInfo.GetCultureInfo("hu-HU");

    /// <summary>Letters of a fixed size, so that every expected place can be worked out by hand.</summary>
    private static (double W, double H) Measured(string text, TextLook look) => (text.Length * look.Size * 0.5, look.Size * 1.25);

    private static ChartAxis Plain => new("2", AxisKind.Value);

    private static (Chart Chart, ChartData Data, ChartPicture Picture) Drawn(string numbers, string xml, double w = 600, double h = 400, double zoom = 1)
    {
        var (_, sheet) = One(numbers, xml);
        return Drawn(sheet, w, h, zoom);
    }

    private static (Chart Chart, ChartData Data, ChartPicture Picture) Drawn(Sheet sheet, double w = 600, double h = 400, double zoom = 1)
    {
        var chart = Chart.Of(sheet, Drawing.Of(sheet).Single(d => d.Kind == DrawingKind.Chart))!;
        var data = ChartData.Of(chart, sheet);
        return (chart, data, ChartLayout.Of(chart, data, w, h, zoom, Measured));
    }

    private static List<Frame> BarsOf(ChartPicture p) => [.. p.Hits.Select(h => h.Box!.Value)];

    private static List<string> TextsOf(ChartPicture p) => [.. p.Shapes.OfType<TextShape>().Select(t => t.Text)];

    // ---- Dividing an axis ----

    [Theory]
    // The limits come from the rule in Microsoft's KB 214075, worked out by hand.
    [InlineData(10, 30, 0, 35, 5)]
    [InlineData(0, 100, 0, 120, 20)]
    [InlineData(95, 100, 92, 101, 1)]
    [InlineData(5, 5, 0, 6, 1)]
    [InlineData(-10, 20, -15, 25, 5)]
    [InlineData(-10, -5, -12, 0, 2)]
    [InlineData(-100, -95, -101, -92, 1)]
    [InlineData(0, 0, 0, 1, 0.1)]
    [InlineData(0.001, 0.003, 0, 0.0035, 0.0005)]
    [InlineData(1e9, 3e9, 0, 3.5e9, 5e8)]
    [InlineData(-7, -7, -8, 0, 1)]
    public void AnAxisBeginsAndEndsWhereExcelPutsIt(double low, double high, double min, double max, double step)
    {
        var s = ValueScale.For(low, high, Plain, full: false, 10);
        Assert.Equal((min, max, step), (Math.Round(s.Min, 9), Math.Round(s.Max, 9), Math.Round(s.Step, 9)));
        Assert.Equal((0.0, 1.0), (s.At(min), s.At(max)));
        Assert.Equal(min, s.Ticks.First(), 9);
        Assert.Equal(max, s.Ticks.Last(), 9);
    }

    [Fact]
    public void FewerLinesWhereThereIsLittleRoom()
    {
        Assert.Equal([0, 20, 40], ValueScale.For(10, 30, Plain, false, 3).Ticks);
        Assert.Equal([0, 50], ValueScale.For(10, 30, Plain, false, 1).Ticks);
        // Values on both sides of zero need two intervals, however little room there is.
        Assert.Equal([-50, 0, 50], ValueScale.For(-10, 40, Plain, false, 1).Ticks);
        var s = ValueScale.For(-10000, 160000, Plain with { Min = -10000 }, false, 1);
        Assert.True(s.Min == -10000 && s.Max is >= 160000 and <= 500000, $"{s.Min} to {s.Max}");
    }

    [Fact]
    public void WhatTheFilePrescribesForAnAxisCounts()
    {
        Assert.Equal([50, 55, 60, 65, 70, 75, 80], ValueScale.For(10, 30, Plain with { Min = 50, Max = 80 }, false, 10).Ticks);
        Assert.Equal([0, 25, 50, 75, 100, 125], ValueScale.For(10, 101, Plain with { Step = 25 }, false, 10).Ticks);
        // A beginning above every value still gives an axis, and so do ends the wrong way round.
        var s = ValueScale.For(1, 5, Plain with { Min = 100 }, false, 10);
        Assert.True(s.Min == 100 && s.Max > 100);
        s = ValueScale.For(1, 5, Plain with { Min = 10, Max = 2 }, false, 10);
        Assert.True(s.Min < s.Max);
        // A step so small that the lines could not be counted is not followed.
        Assert.True(ValueScale.For(0, 1e6, Plain with { Step = 0.001 }, false, 10).Ticks.Count() <= 11);
        s = ValueScale.For(10, 30, Plain with { Reversed = true }, false, 10);
        Assert.Equal((1.0, 0.0), (s.At(0), s.At(35)));
    }

    [Fact]
    public void PartsOfAWholeGoToAHundredPercent()
    {
        var s = ValueScale.For(0.2, 1, Plain, full: true, 10);
        Assert.Equal((0.0, 1.0, 0.1), (s.Min, s.Max, s.Step));
        s = ValueScale.For(-0.4, 0.6, Plain, full: true, 10);
        Assert.Equal((-1.0, 1.0, 0.2), (s.Min, s.Max, s.Step));
    }

    [Fact]
    public void ALogarithmicAxisHasTheSameRoomForEveryPower()
    {
        var s = ValueScale.For(3, 4000, Plain with { LogBase = 10 }, false, 10);
        Assert.Equal([1, 10, 100, 1000, 10000], s.Ticks);
        Assert.Equal(0.5, s.At(100), 9);
        Assert.Equal(1, s.Base);
        // Nothing can be shown of zero and below.
        s = ValueScale.For(double.MaxValue, double.MinValue, Plain with { LogBase = 10 }, false, 10);
        Assert.Equal([1, 10], s.Ticks);
    }

    [Theory]
    [InlineData(double.NaN, double.NaN)]
    [InlineData(double.MaxValue, double.MinValue)]
    [InlineData(double.MinValue, double.MaxValue)]
    [InlineData(1e-300, 2e-300)]
    [InlineData(1e300, 1.5e300)]
    [InlineData(1e15, 1e15 + 1)]
    public void NoValuesLeadAstray(double low, double high)
    {
        foreach (var n in (int[])[1, 5, 10])
        {
            var s = ValueScale.For(low, high, Plain, false, n);
            Assert.True(double.IsFinite(s.Min) && double.IsFinite(s.Max) && s.Max > s.Min && s.Step > 0);
            Assert.InRange(s.Ticks.Count(), 1, 400);
        }
    }

    [Fact]
    public void DatesStandAsFarFromEachOtherAsInTheCalendar()
    {
        // 15 January, 15 February and 15 April 2026: in months 0, 1 and 3.
        List<double> dates = [46037, 46068, 46127];
        var axis = new ChartAxis("1", AxisKind.Date);
        var s = SlotScale.Dates(dates, axis, true, 20, false, d => Formats(d, "yyyy/mm/dd"));
        Assert.Equal(4, s.Count);
        Assert.Equal([0, 1, 3], s.Places);
        Assert.Equal(["2026.01.01", "2026.02.01", "2026.03.01", "2026.04.01"], s.Labels.Select(l => l.Text));
        // In days there are 91 places, and only as many labels as there is room for.
        s = SlotScale.Dates(dates, axis with { BaseUnit = TimeUnit.Days }, true, 5, false, d => Formats(d, "yyyy/mm/dd"));
        Assert.Equal(91, s.Count);
        Assert.Equal(["2026.01.15", "2026.02.15", "2026.03.15", "2026.04.15"], s.Labels.Select(l => l.Text));
        Assert.Equal([0, 31, 59, 90], s.Labels.Select(l => l.Place));
        // One date alone, and dates a year apart.
        Assert.Equal(1, SlotScale.Dates([46037], axis, true, 5, false, d => "").Count);
        Assert.Equal(3, SlotScale.Dates([46037, 46037 + 730], axis, true, 5, false, d => "").Count);

        static string Formats(double d, string code) => Matrix.Sheets.Formats.NumberFormat.For(code.Replace("/", "\\.")).Format(d, Hu).Text;
    }

    // ---- What the file says ----

    [Fact]
    public void EveryKindIsUnderstood()
    {
        var book = XlsxReader.Read(Build(), Hu);
        var sheet = book.FindSheet("Diagramok")!;
        var charts = Drawing.Of(sheet).Select(d => (d.Name, Chart: Chart.Of(sheet, d))).ToDictionary(x => x.Name, x => x.Chart);
        Assert.Equal(All.Count, charts.Count);
        ChartGroup G(string name) => Assert.Single(charts[name]!.Groups);
        Assert.Equal((ChartKind.Column, Stacking.None, 60.0), (G("Oszlop").Kind, G("Oszlop").Stacking, G("Oszlop").Gap));
        Assert.Equal((ChartKind.Column, Stacking.Stacked), (G("Halmozott oszlop").Kind, G("Halmozott oszlop").Stacking));
        Assert.Equal((ChartKind.Column, Stacking.Full), (G("Százalékos oszlop").Kind, G("Százalékos oszlop").Stacking));
        Assert.Equal(ChartKind.Bar, G("Sáv").Kind);
        Assert.Equal((ChartKind.Line, false, true), (G("Vonal").Kind, G("Vonal").Series[0].Smooth, G("Sima vonal dátumokkal").Series[0].Smooth));
        Assert.Equal(ChartKind.Area, G("Terület").Kind);
        Assert.Equal((ChartKind.Pie, 90.0), (G("Kör jelmagyarázattal").Kind, G("Kör jelmagyarázattal").FirstAngle));
        Assert.Equal((ChartKind.Ring, 60.0), (G("Gyűrű").Kind, G("Gyűrű").Hole));
        Assert.Equal((ChartKind.Scatter, true), (G("Pont").Kind, G("Pont").HasLines));
        Assert.Equal([ChartKind.Column, ChartKind.Line], charts["Másodlagos tengely"]!.Groups.Select(g => g.Kind));
        Assert.Equal((ChartKind.Bubble, 100.0, false), (G("Buborék").Kind, G("Buborék").BubbleScale, G("Buborék").HasLines));
        Assert.Equal((ChartKind.Radar, false, true, true), (G("Sugár").Kind, G("Sugár").IsFilled, G("Sugár").HasMarks, G("Kitöltött sugár").IsFilled));
        Assert.Equal([TrendKind.Polynomial, TrendKind.Average], G("Trendvonalak").Series.SelectMany(s => s.Trends).Select(t => t.Kind));
        Assert.Null(charts["Kör a körből"]);
        Assert.Equal((ChartKind.Contour, false), (G("Felület").Kind, G("Felület").IsWire));
        Assert.True(G("Árfolyam") is { Kind: ChartKind.Stock, HighLow: not null, UpDown.Gap: 150 });
        Assert.Equal([ErrorKind.Percent, ErrorKind.Standard], G("Hibasávok").Series.SelectMany(s => s.Errors).Select(e => e.Kind));
        Assert.Equal(new ChartTable(true, true, true, true), charts["Adattábla"]!.Table);
        Assert.Equal([ChartKind.Bar, ChartKind.Line], charts["Sáv vonallal"]!.Groups.Select(g => g.Kind));
        Assert.All(charts.Values.OfType<Chart>(), c => Assert.Empty(c.Kept));
        // The theme's first accent, and the text colour made lighter as the grid lines have it.
        Assert.Equal(book.Styles.Colors.Theme(4), G("Oszlop").Series[0].Look.Fill.Value);
        Assert.Equal(new Rgb(0xD9D9D9), charts["Oszlop"]!.Axes[1].Grid!.Color.Value);
        // Only the kind that cannot be drawn is mentioned when the file is opened.
        Assert.Contains("charts", book.Notices);
        Assert.DoesNotContain("chartSheets", book.Notices);
        PreservationTests.AssertValid(Build());
    }

    [Fact]
    public void WhatIsLeftOutOfAChartIsMentioned()
    {
        static IReadOnlyList<string> Notices(string plot) => One(Numbers, Space(plot)).Book.Notices;
        Assert.Empty(Notices(Bars(Series(0, 'B')) + Axes()));
        Assert.Empty(Notices(Bars(Series(0, 'B', Trend("linear"))) + Axes()));
        Assert.Empty(Notices(Bars(Series(0, 'B', "<c:errBars><c:errBarType val=\"both\"/><c:errValType val=\"fixedVal\"/><c:noEndCap val=\"0\"/><c:val val=\"5\"/></c:errBars>")) + Axes()));
        // On top of each other there is no place for such a line.
        Assert.Equal(["chartParts"], Notices(Bars(Series(0, 'B', Trend("linear")), grouping: "stacked") + Axes()));
        Assert.Equal(["charts3d"], Notices(Bars(Series(0, 'B')).Replace("barChart", "bar3DChart") + Axes()));
        // A pie together with columns.
        Assert.Equal(["charts"], Notices(Bars(Series(0, 'B')) + Pie(Series(1, 'C')) + Axes()));
        Assert.Equal(["charts"], Notices(Bars(Series(0, 'B')))); // Without axes.
        Assert.Equal(["charts"], Notices(""));
    }

    [Fact]
    public void ColoursFollowTheThemeAndItsShades()
    {
        XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main";
        var colors = new ChartColors(new Palette());
        Rgb? Of(string fill) => colors.LookOf(XElement.Parse($"<spPr xmlns:a=\"{a}\">{fill}</spPr>")).Fill.Value;
        Assert.Equal(new Rgb(0x123456), Of("<a:solidFill><a:srgbClr val=\"123456\"/></a:solidFill>"));
        Assert.Equal(new Rgb(0x595959), Of("<a:solidFill><a:schemeClr val=\"tx1\"><a:lumMod val=\"65000\"/><a:lumOff val=\"35000\"/></a:schemeClr></a:solidFill>"));
        Assert.Equal(Rgb.White, Of("<a:solidFill><a:schemeClr val=\"bg1\"/></a:solidFill>"));
        Assert.Equal(new Rgb(0xFF0000), Of("<a:solidFill><a:prstClr val=\"red\"/></a:solidFill>"));
        Assert.Equal(new Rgb(0x00FF00), Of("<a:gradFill><a:gsLst><a:gs pos=\"0\"><a:srgbClr val=\"FF0000\"/></a:gs><a:gs pos=\"50000\"><a:srgbClr val=\"00FF00\"/></a:gs><a:gs pos=\"100000\"><a:srgbClr val=\"0000FF\"/></a:gs></a:gsLst></a:gradFill>"));
        // From blue to white: a white column could not be seen on a white ground.
        Assert.Equal(new Rgb(0x1F77B4), Of("<a:gradFill><a:gsLst><a:gs pos=\"0\"><a:srgbClr val=\"1F77B4\"/></a:gs><a:gs pos=\"100000\"><a:srgbClr val=\"FFFFFF\"/></a:gs></a:gsLst></a:gradFill>"));
        Assert.True(colors.LookOf(XElement.Parse($"<spPr xmlns:a=\"{a}\"><a:noFill/><a:ln w=\"25400\"><a:solidFill><a:srgbClr val=\"000000\"/></a:solidFill><a:prstDash val=\"dash\"/></a:ln></spPr>")) is { Fill.IsNone: true, Line: { Width: 2, Dash: "dash" } });
        // The first six series have the accents of the theme, the later ones other shades of them.
        Assert.Equal(Enumerable.Range(4, 6).Select(i => new Palette().Theme(i)), Enumerable.Range(0, 6).Select(colors.Automatic));
        Assert.Equal(24, Enumerable.Range(0, 24).Select(colors.Automatic).Distinct().Count());
        // A grey style, and one in the shades of the second accent.
        Assert.All(Enumerable.Range(0, 6).Select(new ChartColors(new Palette(), 1).Automatic), c => Assert.True(c.R == c.G && c.G == c.B));
        Assert.Equal(new Palette().Theme(5), new ChartColors(new Palette(), 12).Automatic(0));
    }

    // ---- Values from the cells ----

    [Fact]
    public void ValuesFollowTheCells()
    {
        var (book, sheet) = One(Numbers, Space(Bars(Series(0, 'B')) + Axes()));
        var (chart, data, _) = Drawn(sheet);
        Assert.Equal([120, 95, 140, 160, 130, 180], data.Series[0].Values);
        Assert.Equal(("Bevétel", "Bevétel", true), (data.Series[0].Name, data.Title, data.Series[0].HasName));
        var ed = new Editor(book);
        var numbers = book.FindSheet("Adatok")!;
        ed.SetInput(numbers, 1, 1, "=100*2+5");
        ed.SetInput(numbers, 0, 1, "Eladás");
        data = ChartData.Of(chart, sheet);
        Assert.Equal((205.0, "Eladás"), (data.Series[0].Values[0], data.Title));
        book.History.Undo();
        book.History.Undo();
        Assert.Equal((120.0, "Bevétel"), (ChartData.Of(chart, sheet).Series[0].Values[0], ChartData.Of(chart, sheet).Title));
    }

    [Fact]
    public void EmptyTextErrorAndLogicalValues()
    {
        // As in Excel a text counts as zero; an error is not a value, so nothing is drawn in its place.
        var (_, data, picture) = Drawn("k|v/a|5/b|/c|szöveg/d|=GYÖK(-1)/e|IGAZ/f|-3", Space(Bars(Series(0, 'B')) + Axes()));
        Assert.Equal([5, null, 0, null, 1, -3], data.Series[0].Values);
        Assert.Equal([0, 2, 4, 5], picture.Hits.Select(h => h.Point));
        Assert.False(picture.IsEmpty);
        (_, _, picture) = Drawn("k|v/a|/b|", Space(Bars(Series(0, 'B')) + Axes()));
        Assert.True(picture.IsEmpty);
        Assert.Empty(picture.Hits);
    }

    [Theory]
    [InlineData("gap", 2, 5)]
    [InlineData("zero", 1, 6)]
    [InlineData("span", 1, 5)]
    public void AnEmptyCellBreaksALineOrNot(string blanks, int lines, int points)
    {
        var (_, _, picture) = Drawn("k|v/a|5/b|7/c|/d|9/e|4/f|3", Space(Lines(Series(0, 'B', NoMark, after: Straight)) + Axes(), blanks: blanks));
        Assert.Equal(lines, picture.Shapes.OfType<LineShape>().Count(l => l is { Role: ShapeRole.Mark, Clipped: true }));
        Assert.Equal(points, picture.Hits.Count);
        // "Not available" is always passed over.
        (_, _, picture) = Drawn("k|v/a|5/b|7/c|=HIÁNYZIK()/d|9/e|4/f|3", Space(Lines(Series(0, 'B', NoMark, after: Straight)) + Axes(), blanks: blanks));
        Assert.Single(picture.Shapes.OfType<LineShape>(), l => l is { Role: ShapeRole.Mark, Clipped: true });
        Assert.Equal(5, picture.Hits.Count);
    }

    [Fact]
    public void HiddenRowsAreLeftOutUnlessTheFileSaysOtherwise()
    {
        foreach (var visibleOnly in (bool[])[true, false])
        {
            var (book, sheet) = One(Numbers, Space(Bars(Series(0, 'B')) + Axes(), visibleOnly: visibleOnly));
            new Editor(book).HideRows(book.FindSheet("Adatok")!, 2, 3, true);
            var (_, data, picture) = Drawn(sheet);
            Assert.Equal(visibleOnly ? 4 : 6, data.Series[0].Values.Count);
            Assert.Equal(visibleOnly, !TextsOf(picture).Contains("február"));
        }
    }

    [Fact]
    public void AddressesOfEveryForm()
    {
        var (book, sheet) = One(Numbers, Space(Bars(Series(0, 'B')) + Axes()));
        new Editor(book).DefineName("Sor", book.FindSheet("Adatok")!, Calc.Range("B2:B4"));
        double[] Of(string f) => [.. ChartData.FromCells(f, sheet, true)!.Values.Select(v => v.Number)];
        Assert.Equal([120, 95, 140], Of("Adatok!$B$2:$B$4"));
        Assert.Equal([120, 140, 160], Of("(Adatok!$B$2,Adatok!$B$4:$B$5)"));
        Assert.Equal([120, 95, 140], Of("[0]!Sor"));
        Assert.Equal([120, 95, 140], Of("Sor"));
        Assert.Equal([120, 95], Of("OFFSET(Adatok!$B$1,1,0,2,1)"));
        Assert.Equal(7, ChartData.FromCells("Adatok!$B:$B", sheet, true)!.Count);
        // What cannot be found any more is taken from what the file remembers.
        foreach (var gone in (string[])["#REF!", "[1]Adatok!$B$2:$B$4", "Nincs!$A$1:$A$3", "((", ""])
        {
            Assert.Null(ChartData.FromCells(gone, sheet, true));
        }
        const string Remembered = "<c:val><c:numRef><c:f>[1]Munka1!$A$1:$A$3</c:f><c:numCache><c:formatCode>0.0</c:formatCode><c:ptCount val=\"3\"/><c:pt idx=\"0\"><c:v>4</c:v></c:pt><c:pt idx=\"2\"><c:v>8.5</c:v></c:pt></c:numCache></c:numRef></c:val>";
        var (_, data, picture) = Drawn(Numbers, Space(Bars("<c:ser><c:idx val=\"0\"/><c:order val=\"0\"/>" + Remembered + "</c:ser>") + Axes()));
        Assert.Equal([4, null, 8.5], data.Series[0].Values);
        Assert.Equal(("Adatsor1", ""), (data.Series[0].Name, data.Title));
        // Without names the categories are numbered.
        Assert.Contains("3", TextsOf(picture));
    }

    // ---- Where everything stands ----

    [Fact]
    public void BarsAreAsLongAsTheirValues()
    {
        var (_, _, p) = Drawn("k|v/a|10/b|20/c|30", Space(Bars(Series(0, 'B', last: 4)) + Axes(), noTitle: true, legend: ""));
        // The axis goes from 0 to 35.
        var bars = BarsOf(p);
        Assert.Equal([10 / 35.0, 20 / 35.0, 30 / 35.0], bars.Select(b => b.H / p.Plot.H).Select(x => Math.Round(x, 9)), new Close());
        Assert.All(bars, b => Assert.Equal(p.Plot.Bottom, b.Bottom, 6));
        // A gap of 60 percent: the bar is 1/1.6 of its third.
        Assert.All(bars, b => Assert.Equal(p.Plot.W / 3 / 1.6, b.W, 6));
        Assert.Equal(p.Plot.X + (p.Plot.W / 6), bars[0].Center.X, 6);

        // Lying bars: from left to right, the first at the bottom unless the axis is turned.
        (_, _, p) = Drawn("k|v/a|10/b|20/c|30", Space(Bars(Series(0, 'B', last: 4), "bar") + Axes(lying: true), noTitle: true, legend: ""));
        bars = BarsOf(p);
        Assert.Equal(20 / 35.0, bars[1].W / p.Plot.W, 6);
        Assert.True(bars[0].Y > bars[1].Y && bars[1].Y > bars[2].Y);
        (_, _, p) = Drawn("k|v/a|10/b|20/c|30", Space(Bars(Series(0, 'B', last: 4), "bar") + Axes(lying: true, catScaling: "<c:orientation val=\"maxMin\"/>"), noTitle: true, legend: ""));
        bars = BarsOf(p);
        Assert.True(bars[0].Y < bars[1].Y && bars[1].Y < bars[2].Y);
    }

    private sealed class Close : IEqualityComparer<double>
    {
        public bool Equals(double x, double y) => Math.Abs(x - y) < 1e-6;

        public int GetHashCode(double obj) => 0;
    }

    [Fact]
    public void NegativeBarsHangFromZero()
    {
        // -10 to 20: the axis goes from -15 to 25, zero stands at 15/40.
        var (_, _, p) = Drawn("k|v/a|-10/b|20", Space(Bars(Series(0, 'B', last: 3)) + Axes(), noTitle: true, legend: ""));
        var zero = p.Plot.Bottom - (p.Plot.H * 15 / 40);
        var bars = BarsOf(p);
        Assert.Equal(zero, bars[0].Y, 6);
        Assert.Equal(p.Plot.H * 10 / 40, bars[0].H, 6);
        Assert.Equal(zero, bars[1].Bottom, 6);
        // The names stand under the plot, not on the bar hanging down.
        Assert.All(p.Shapes.OfType<TextShape>().Where(t => t.Text is "a" or "b"), t => Assert.True(t.Box.Y >= p.Plot.Bottom));
    }

    [Fact]
    public void StackedBarsStandOnEachOther()
    {
        const string Numbers = "k|v|w|z/a|10|20|-5/b|30|10|-15";
        string Xml(string grouping) => Space(Bars(Series(0, 'B', last: 3) + Series(1, 'C', last: 3) + Series(2, 'D', last: 3), grouping: grouping) + Axes(), legend: "");
        var (_, _, p) = Drawn(Numbers, Xml("stacked"));
        // From -15 to 40 (±5% → -17.75…42.75): the axis goes from -20 to 50.
        double Y(double v) => p.Plot.Bottom - (p.Plot.H * (v + 20) / 70);
        var bars = BarsOf(p);
        Assert.Equal((Math.Round(Y(10), 6), Math.Round(Y(0), 6)), (Math.Round(bars[0].Y, 6), Math.Round(bars[0].Bottom, 6)));
        Assert.Equal((Math.Round(Y(30), 6), Math.Round(Y(10), 6)), (Math.Round(bars[2].Y, 6), Math.Round(bars[2].Bottom, 6)));
        Assert.Equal((Math.Round(Y(0), 6), Math.Round(Y(-5), 6)), (Math.Round(bars[4].Y, 6), Math.Round(bars[4].Bottom, 6)));
        // As parts of the whole: 10, 20 and -5 are 10/35, 20/35 and -5/35.
        (_, _, p) = Drawn(Numbers, Xml("percentStacked"));
        Assert.Equal(10 / 35.0, p.Hits[0].Share!.Value, 9);
        Assert.Equal(p.Plot.H / 2 * 10 / 35, BarsOf(p)[0].H, 6);
        Assert.Contains("100%", TextsOf(p));
        Assert.Contains("-100%", TextsOf(p));
    }

    [Fact]
    public void SlicesShareTheCircle()
    {
        var (chart, data, p) = Drawn("k|v/a|10/b|30/c|0/d|-60", Space(Pie(Series(0, 'B', last: 5), 90), legend: "r"));
        // As in Excel a negative value counts by its size; nothing is drawn of zero.
        var slices = p.Hits.Select(h => h.Slice!).ToList();
        Assert.Equal([(90.0, 36.0), (126.0, 108.0), (234.0, 216.0)], slices.Select(s => (Math.Round(s.From, 6), Math.Round(s.Sweep, 6))));
        // The point three quarters down to the right belongs to the second slice.
        var c = slices[0].Center;
        Assert.Equal(1, p.HitAt(c.X + 5, c.Y + 20, 5)!.Point);
        Assert.Equal(new ChartWords("v", "b", "30", "30%"), ChartLayout.Words(chart, data, p.Hits[1]));
        Assert.Null(p.HitAt(1, 1, 5));
        // Each slice has a colour of its own, and the legend lists the categories.
        Assert.Equal(3, p.Shapes.OfType<SliceShape>().Select(s => s.Fill.Value).Distinct().Count());
        Assert.Contains("d", TextsOf(p));
        // Everything in one slice is a whole circle.
        (_, _, p) = Drawn("k|v/a|10", Space(Pie(Series(0, 'B', last: 2)), legend: ""));
        Assert.Equal(360, p.Hits.Single().Slice!.Sweep, 6);
        // Nothing but zeros: no slices, no failure.
        (_, _, p) = Drawn("k|v/a|0/b|0", Space(Pie(Series(0, 'B', last: 3)), legend: ""));
        Assert.Empty(p.Hits);
    }

    [Fact]
    public void ARingHasOneSeriesInsideTheOther()
    {
        var (_, _, p) = Drawn(Numbers, Space(Ring(Series(0, 'B') + Series(1, 'C'), 50), legend: ""));
        var (inner, outer) = (p.Hits.First(h => h.Series == 0).Slice!, p.Hits.First(h => h.Series == 1).Slice!);
        Assert.Equal(inner.Outer, outer.Inner, 9);
        Assert.Equal(outer.Outer / 2, inner.Inner, 9);
    }

    /// <summary>The labels of a ring have nowhere else to go: its hole makes room for them.</summary>
    [Fact]
    public void TheHoleOfARingLeavesRoomForItsLabels()
    {
        var (_, _, p) = Drawn(Numbers, All.First(c => c.Name == "Gyűrű").Xml);
        var outer = p.Hits.Where(h => h.Series == p.Hits.Max(x => x.Series)).ToList();
        var texts = p.Shapes.OfType<TextShape>().Where(t => t.Text.EndsWith('%')).ToList();
        Assert.All(outer.Where(h => h.Share > 0.1), h => Assert.Contains(texts, t => h.Slice!.Contains(t.Box.Center.X, t.Box.Center.Y)));
        Assert.All(p.Hits, h => Assert.True(h.Slice!.Inner > 0));
    }

    [Fact]
    public void PointsStandByBothTheirNumbers()
    {
        var (chart, data, p) = Drawn("n|x/|0|0/|10|100/|5|50", Space(Scatter(PointsOf()) + TwoValues(), legend: "", noTitle: true));
        // x from 0 to 12, y from 0 to 120.
        Assert.Equal(p.Plot.X + (p.Plot.W * 10 / 12), p.Hits[1].At.X, 6);
        Assert.Equal(p.Plot.Bottom - (p.Plot.H * 100 / 120), p.Hits[1].At.Y, 6);
        Assert.Equal(new ChartWords("Adatsor1", "5", "50", ""), ChartLayout.Words(chart, data, p.Hits[2]));

        static string PointsOf() => "<c:ser><c:idx val=\"0\"/><c:order val=\"0\"/><c:xVal><c:numRef><c:f>Adatok!$B$2:$B$4</c:f></c:numRef></c:xVal><c:yVal><c:numRef><c:f>Adatok!$C$2:$C$4</c:f></c:numRef></c:yVal><c:smooth val=\"0\"/></c:ser>";
    }

    [Fact]
    public void ASecondAxisHasItsOwnNumbers()
    {
        var (_, _, p) = Drawn(Numbers, All.First(c => c.Name == "Másodlagos tengely").Xml);
        var texts = p.Shapes.OfType<TextShape>().ToList();
        // Income up to 180 at the left, shares up to 30% at the right.
        Assert.True(texts.Single(t => t.Text == "200").Box.Right <= p.Plot.X);
        Assert.True(texts.Single(t => t.Text == "30%").Box.X >= p.Plot.Right);
        // The points of the line stand over the middles of the bars, although their own axis is not shown.
        Assert.Equal(p.Hits.First(h => h is { Series: 0, Point: 3 }).Box!.Value.Center.X, p.Hits.First(h => h is { Series: 1, Point: 3 }).At.X, 6);
    }

    [Fact]
    public void CategoriesInGroups()
    {
        var (_, _, p) = Drawn(Numbers, All.First(c => c.Name == "Két szintű kategóriák").Xml);
        var texts = p.Shapes.OfType<TextShape>().ToList();
        var (first, group) = (texts.Single(t => t.Text == "jan."), texts.Single(t => t.Text == "I. negyedév"));
        Assert.True(group.Box.Y >= first.Box.Bottom);
        Assert.Equal(p.Plot.X + (p.Plot.W / 4), group.Box.Center.X, 6);
    }

    public static TheoryData<int, int, double> Sizes => new() { { 640, 400, 1 }, { 1600, 1000, 2.5 }, { 320, 220, 1 }, { 640, 400, 2.5 }, { 120, 80, 1 }, { 20, 10, 1 }, { 1900, 300, 1 }, { 300, 1200, 1.5 } };

    /// <summary>Whatever the kind and the size: nothing sticks out of the picture, and no text covers another one.</summary>
    [Theory]
    [MemberData(nameof(Sizes))]
    public void NothingSticksOutAndNoTextCoversAnother(int w, int h, double zoom)
    {
        var book = XlsxReader.Read(Build(), Hu);
        var sheet = book.FindSheet("Diagramok")!;
        foreach (var d in Drawing.Of(sheet))
        {
            if (Chart.Of(sheet, d) is not { } chart)
            {
                continue;
            }
            var p = ChartLayout.Of(chart, ChartData.Of(chart, sheet), w, h, zoom, Measured);
            Assert.All(p.Shapes.OfType<BoxShape>(), b => Assert.True(double.IsFinite(b.Box.X + b.Box.Y) && b.Box.W >= 0 && b.Box.H >= 0));
            if (w < 200)
            {
                continue; // Too small for texts; it only has to survive.
            }
            var texts = p.Shapes.OfType<TextShape>().Where(t => t.Text.Length > 0).ToList();
            var picture = new Frame(-0.5, -0.5, w + 1, h + 1);
            Assert.All(texts, t => Assert.True(picture.Contains(t.Bounds.X, t.Bounds.Y) && picture.Contains(t.Bounds.Right, t.Bounds.Bottom), $"{d.Name}: \"{t.Text}\" sticks out at {t.Bounds}"));
            // 9 points at least.
            Assert.All(texts, t => Assert.True(t.Look.Size >= 12 * zoom - 0.001, t.Text));
            var straight = texts.Where(t => t.Angle == 0).ToList();
            for (var i = 0; i < straight.Count; i++)
            {
                for (var j = i + 1; j < straight.Count; j++)
                {
                    Assert.False(straight[i].Box.Grown(-0.5).Overlaps(straight[j].Box.Grown(-0.5)), $"{d.Name} {w}×{h}: \"{straight[i].Text}\" covers \"{straight[j].Text}\"");
                }
            }
            if (w >= 600 && zoom == 1)
            {
                Assert.True(p.Plot.W > w * 0.4 && p.Plot.H > h * 0.4, d.Name + " " + p.Plot);
                Assert.Contains(p.Shapes, s => s.Role == ShapeRole.Mark);
            }
        }
    }

    [Fact]
    public void LongNamesAreWrappedOrSlantedAndNumbersLeftOut()
    {
        string Xml(int last) => Space(Bars(Series(0, 'B', last: last)) + Axes(), legend: "", noTitle: true);
        // Six names of three words: broken into lines.
        var numbers = "k|v/" + string.Join("/", Enumerable.Range(1, 6).Select(i => $"nagyobb tétel {i}|{i}"));
        var texts = Drawn(numbers, Xml(7)).Picture.Shapes.OfType<TextShape>().ToList();
        Assert.Contains(texts, t => t.Text.StartsWith("nagyobb", StringComparison.Ordinal) && t.Angle == 0);
        // Two dozen names of one word: slanted, every one of them there.
        numbers = "k|v/" + string.Join("/", Enumerable.Range(1, 24).Select(i => $"megnevezés{i}|{i}"));
        texts = Drawn(numbers, Xml(25)).Picture.Shapes.OfType<TextShape>().Where(t => t.Text.StartsWith("megnev", StringComparison.Ordinal)).ToList();
        Assert.Equal(24, texts.Count);
        Assert.All(texts, t => Assert.Equal(-45, t.Angle));
        // Sixty years: only some of them, but level.
        numbers = "k|v/" + string.Join("/", Enumerable.Range(1960, 60).Select(i => $"{i}|{i}"));
        texts = Drawn(numbers, Xml(61)).Picture.Shapes.OfType<TextShape>().Where(t => t.Box.Y > 370).ToList();
        Assert.InRange(texts.Count, 5, 20);
        Assert.All(texts, t => Assert.Equal(0, t.Angle));
    }

    /// <summary>Measured by itself: other tests at the same time would be measured, too.</summary>
    [Trait("Category", "Speed")]
    [Collection(nameof(SpeedTests))]
    public class Speed
    {
        [Fact]
        public void ThousandsOfPointsStaySimple()
        {
            var (book, sheet) = One("k|v", Space(Lines(Series(0, 'B', NoMark, last: 20001, after: Straight)) + Axes(), legend: ""));
            var numbers = book.FindSheet("Adatok")!;
            book.History.Run("test", () =>
            {
                for (var i = 1; i <= 20000; i++)
                {
                    book.Put(numbers, i, 1, new Cell(Math.Sin(i / 300.0) * i));
                }
            });
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var (_, data, p) = Drawn(sheet);
            Assert.Equal(20000, data.Series[0].Values.Count);
            Assert.InRange(p.Shapes.OfType<LineShape>().Max(l => l.Points.Count), 500, 3000);
            Assert.True(watch.ElapsedMilliseconds < 3000, watch.ElapsedMilliseconds + " ms");
            // The same as columns: no more of them than can be told apart.
            (_, sheet) = One("k|v/" + string.Join("/", Enumerable.Range(1, 3000).Select(i => $"|{i % 7}")), Space(Bars(Series(0, 'B', last: 3001)) + Axes(), legend: ""));
            Assert.InRange(Drawn(sheet).Picture.Shapes.Count, 100, 3000);
        }
    }

    // ---- Writing ----

    private static byte[] Bytes(byte[] file, string part) => OoxmlPackage.Read(file).Bytes(part)!;

    private static string Text(byte[] file, string part) => Encoding.UTF8.GetString(Bytes(file, part)).Replace(" />", "/>", StringComparison.Ordinal);

    private const string Cached = "<c:val><c:numRef><c:f>Adatok!$B$2:$B$4</c:f><c:numCache><c:formatCode>General</c:formatCode><c:ptCount val=\"3\"/><c:pt idx=\"0\"><c:v>120</c:v></c:pt><c:pt idx=\"1\"><c:v>95</c:v></c:pt><c:pt idx=\"2\"><c:v>140.0</c:v></c:pt></c:numCache></c:numRef></c:val>";
    private const string CachedNames = "<c:cat><c:strRef><c:f>Adatok!$A$2:$A$4</c:f><c:strCache><c:ptCount val=\"3\"/><c:pt idx=\"0\"><c:v>január</c:v></c:pt><c:pt idx=\"1\"><c:v>február</c:v></c:pt><c:pt idx=\"2\"><c:v>március</c:v></c:pt></c:strCache></c:strRef></c:cat>";
    private const string CachedTitle = "<c:tx><c:strRef><c:f>Adatok!$B$1</c:f><c:strCache><c:ptCount val=\"1\"/><c:pt idx=\"0\"><c:v>Bevétel</c:v></c:pt></c:strCache></c:strRef></c:tx>";

    private static string CachedChart(string extra = "") => Space(Bars($"<c:ser><c:idx val=\"0\"/><c:order val=\"0\"/>{CachedTitle}{extra}{CachedNames}{Cached}</c:ser>") + Axes());

    [Fact]
    public void ValuesRememberedInTheFileFollowTheCells()
    {
        const string Unknown = "<c:extLst><c:ext uri=\"{02D57815-91ED-43cb-92C2-25804820EDAC}\" xmlns:c15=\"http://schemas.microsoft.com/office/drawing/2012/chart\"><c15:filteredSeriesTitle><c15:tx><c:strRef><c:f>Adatok!$C$1</c:f><c:strCache><c:ptCount val=\"1\"/><c:pt idx=\"0\"><c:v>régi</c:v></c:pt></c:strCache></c:strRef></c15:tx></c15:filteredSeriesTitle></c:ext></c:extLst>";
        var file = Build(Numbers, [("Próba", CachedChart().Replace("</c:ser>", Unknown + "</c:ser>"))]);
        PreservationTests.AssertValid(file);
        var book = XlsxReader.Read(file, Hu);
        var ed = new Editor(book);
        var numbers = book.FindSheet("Adatok")!;
        // Something else changes: not one byte of the chart does.
        ed.SetInput(numbers, 1, 2, "81");
        Assert.Equal(Bytes(file, "xl/charts/chart1.xml"), Bytes(XlsxWriter.Write(book), "xl/charts/chart1.xml"));
        ed.SetInput(numbers, 1, 1, "=60*2+0,5");
        ed.SetInput(numbers, 2, 1, "");
        ed.SetInput(numbers, 3, 1, "=1/0");
        ed.SetInput(numbers, 0, 1, "Eladás");
        ed.SetInput(numbers, 1, 0, "első");
        var saved = XlsxWriter.Write(book);
        PreservationTests.AssertValid(saved);
        XlsxWriter.Verify(book, saved);
        var chart = Text(saved, "xl/charts/chart1.xml");
        Assert.Contains("<c:ptCount val=\"3\"/><c:pt idx=\"0\"><c:v>120.5</c:v></c:pt><c:pt idx=\"2\"><c:v>0</c:v></c:pt></c:numCache>", chart);
        Assert.Contains("<c:v>Eladás</c:v>", chart);
        // The only error Excel takes among the numbers of a chart is this one; with another one the file is damaged for it.
        ed.SetInput(numbers, 3, 1, "=HIÁNYZIK()");
        Assert.Contains("<c:pt idx=\"2\"><c:v>#N/A</c:v></c:pt></c:numCache>", Text(XlsxWriter.Write(book), "xl/charts/chart1.xml"));
        Assert.Contains("<c:pt idx=\"0\"><c:v>első</c:v></c:pt><c:pt idx=\"1\"><c:v>február</c:v></c:pt>", chart);
        // What this program does not know is left alone.
        Assert.Contains("<c:v>régi</c:v>", chart);
        // Everything taken back: the chart is that of the file again.
        while (book.History.CanUndo)
        {
            book.History.Undo();
        }
        Assert.Equal(Bytes(file, "xl/charts/chart1.xml"), Bytes(XlsxWriter.Write(book), "xl/charts/chart1.xml"));
    }

    [Fact]
    public void RememberedValuesGrowWithTheirRowsAndTakeTheirFormats()
    {
        var file = Build(Numbers, [("Próba", CachedChart())]);
        var book = XlsxReader.Read(file, Hu);
        var ed = new Editor(book);
        var numbers = book.FindSheet("Adatok")!;
        ed.InsertRows(numbers, 2, 1);
        ed.SetInput(numbers, 2, 1, "50%");
        ed.SetInput(numbers, 2, 0, "közte");
        var saved = XlsxWriter.Write(book);
        PreservationTests.AssertValid(saved);
        var chart = Text(saved, "xl/charts/chart1.xml");
        Assert.Contains("<c:f>Adatok!$B$2:$B$5</c:f>", chart);
        Assert.Contains("<c:ptCount val=\"4\"/><c:pt idx=\"0\"><c:v>120</c:v></c:pt><c:pt idx=\"1\" formatCode=\"0%\"><c:v>0.5</c:v></c:pt><c:pt idx=\"2\"><c:v>95</c:v></c:pt>", chart);
        // Hidden rows are not remembered either.
        ed.HideRows(numbers, 2, 2, true);
        chart = Text(XlsxWriter.Write(book), "xl/charts/chart1.xml");
        Assert.Contains("<c:ptCount val=\"3\"/><c:pt idx=\"0\"><c:v>120</c:v></c:pt><c:pt idx=\"1\"><c:v>95</c:v></c:pt>", chart);
        Assert.DoesNotContain("közte", chart);
    }

    [Fact]
    public void NamesInGroupsAndNumbersThatBecomeNamesAreRemembered()
    {
        const string Two = "<c:cat><c:multiLvlStrRef><c:f>Adatok!$K$2:$L$4</c:f><c:multiLvlStrCache><c:ptCount val=\"3\"/><c:lvl><c:pt idx=\"0\"><c:v>jan.</c:v></c:pt><c:pt idx=\"1\"><c:v>feb.</c:v></c:pt><c:pt idx=\"2\"><c:v>márc.</c:v></c:pt></c:lvl><c:lvl><c:pt idx=\"0\"><c:v>I. negyedév</c:v></c:pt></c:lvl></c:multiLvlStrCache></c:multiLvlStrRef></c:cat>";
        const string Years = "<c:cat><c:numRef><c:f>Adatok!$H$2:$H$4</c:f><c:numCache><c:formatCode>General</c:formatCode><c:ptCount val=\"3\"/><c:pt idx=\"0\"><c:v>1</c:v></c:pt><c:pt idx=\"1\"><c:v>2</c:v></c:pt><c:pt idx=\"2\"><c:v>3</c:v></c:pt></c:numCache></c:numRef></c:cat>";
        var file = Build(Numbers, [("Egy", CachedChart().Replace(CachedNames, Two)), ("Kettő", CachedChart().Replace(CachedNames, Years))]);
        PreservationTests.AssertValid(file);
        var book = XlsxReader.Read(file, Hu);
        var ed = new Editor(book);
        var numbers = book.FindSheet("Adatok")!;
        ed.SetInput(numbers, 5, 1, "1");
        var saved = XlsxWriter.Write(book);
        Assert.Equal(Bytes(file, "xl/charts/chart1.xml"), Bytes(saved, "xl/charts/chart1.xml"));
        Assert.Equal(Bytes(file, "xl/charts/chart2.xml"), Bytes(saved, "xl/charts/chart2.xml"));
        ed.SetInput(numbers, 2, 11, "febr.");
        ed.SetInput(numbers, 3, 10, "másik");
        ed.SetInput(numbers, 2, 7, "kettő");
        saved = XlsxWriter.Write(book);
        PreservationTests.AssertValid(saved);
        Assert.Contains("<c:lvl><c:pt idx=\"0\"><c:v>jan.</c:v></c:pt><c:pt idx=\"1\"><c:v>febr.</c:v></c:pt><c:pt idx=\"2\"><c:v>márc.</c:v></c:pt></c:lvl><c:lvl><c:pt idx=\"0\"><c:v>I. negyedév</c:v></c:pt><c:pt idx=\"2\"><c:v>másik</c:v></c:pt></c:lvl>", Text(saved, "xl/charts/chart1.xml"));
        Assert.Contains("<c:strRef><c:f>Adatok!$H$2:$H$4</c:f><c:strCache><c:ptCount val=\"3\"/><c:pt idx=\"0\"><c:v>1</c:v></c:pt><c:pt idx=\"1\"><c:v>kettő</c:v></c:pt>", Text(saved, "xl/charts/chart2.xml"));
    }

    [Theory]
    [InlineData("<c:chartSpace xmlns:c=\"http://schemas.openxmlformats.org/drawingml/2006/chart\"><c:chart>")]
    [InlineData("no XML at all")]
    [InlineData("<other/>")]
    public void ADamagedChartIsNoReasonNotToOpenOrSaveAWorkbook(string xml)
    {
        var file = Build(Numbers, [("Próba", xml)]);
        var book = XlsxReader.Read(file, Hu);
        Assert.Equal(["charts"], book.Notices);
        new Editor(book).SetInput(book.FindSheet("Adatok")!, 1, 1, "77");
        var saved = XlsxWriter.Write(book);
        XlsxWriter.Verify(book, saved);
        Assert.Equal(xml, Text(saved, "xl/charts/chart1.xml"));
    }

    [Fact]
    public void TheChartOfAChartSheetIsReadAndRefreshed()
    {
        var file = Build(Numbers, [("Próba", CachedChart())], CachedChart());
        PreservationTests.AssertValid(file);
        var book = XlsxReader.Read(file, Hu);
        var sheet = book.FindSheet("Nagy diagram")!;
        Assert.False(sheet.IsWorksheet);
        Assert.Empty(book.Notices);
        Assert.Equal([120, 95, 140], Drawn(sheet).Data.Series[0].Values);
        new Editor(book).SetInput(book.FindSheet("Adatok")!, 1, 1, "77");
        var saved = XlsxWriter.Write(book);
        PreservationTests.AssertValid(saved);
        Assert.Contains("<c:v>77</c:v>", Text(saved, "xl/charts/chart900.xml"));
    }
}
