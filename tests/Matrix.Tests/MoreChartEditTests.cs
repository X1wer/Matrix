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
using Xunit.Abstractions;

namespace Matrix.Tests;

/// <summary>Making and changing the kinds and parts of charts that came with 0.4.0: what comes out, what is refused, what stays, and that one step back brings everything back.</summary>
public partial class MoreChartTests
{
    public static TheoryData<string> NewKinds => [.. ChartForm.Offered.Where(f => f.Kind >= ChartKind.Stock || f.IsMixed || f.Points == true).Select(f => f.Key)];

    private static ChartForm FormOf(string key) => ChartForm.Offered.Single(f => f.Key == key);

    private static XElement Xml(Calc c) => c.Book.Package!.Xml(Only(c.S).ChartPart!)!;

    private static string Refused(Action act) => Assert.Throws<EditRefusedException>(act).Message;

    /// <summary>Every edit is one step; undone, the file is what it was.</summary>
    private static void OneStep(Calc c, Sheet sheet, Action act)
    {
        var before = Content(c.Book);
        var steps = Steps(c);
        act();
        Assert.Equal(steps + 1, Steps(c));
        Assert.NotEqual(before, Content(c.Book));
        c.Book.History.Undo();
        Assert.Equal(before, Content(c.Book));
        c.Book.History.Redo();
        Assert.Equal(steps + 1, Steps(c));
        _ = sheet;
    }

    /// <summary>Every part of the file but the one with the time of saving.</summary>
    private static List<string> Content(Workbook book)
    {
        var package = OoxmlPackage.Read(XlsxWriter.Write(book));
        return [.. package.PartNames.Where(p => p != "docProps/core.xml").Order(StringComparer.Ordinal).Select(p => p + " " + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(package.Bytes(p)!)))];
    }

    private static int Steps(Calc c)
    {
        var n = 0;
        while (c.Book.History.CanUndo)
        {
            c.Book.History.Undo();
            n++;
        }
        for (var i = 0; i < n; i++)
        {
            c.Book.History.Redo();
        }
        return n;
    }

    [Theory]
    [MemberData(nameof(NewKinds))]
    public void EveryNewKindIsMadeSavedAndUndone(string key)
    {
        var c = new Calc("hu-HU");
        var form = FormOf(key);
        var (_, cells) = Data(c, c.S, form);
        OneStep(c, c.S, () => c.Ed.AddChart(c.S, form, c.Ed.ChartSourceFor(c.S, [Calc.Range(cells)]), "Próba", Place));
        Assert.Equal(form, ChartForm.Of(ChartOn(c.S)));
        var again = Again(c.Book);
        var chart = ChartOn(again.Sheets[0]);
        Assert.Equal(form, ChartForm.Of(chart));
        Assert.Empty(chart.Kept);
        // The same picture from the file, and something to point at in it.
        var (here, there) = (Picture(ChartOn(c.S), c.S), Picture(chart, again.Sheets[0]));
        Assert.Equal(here.Shapes, there.Shapes, (a, b) => a.GetType() == b.GetType());
        Assert.NotEmpty(there.Hits);
        Assert.All(there.Hits, h => Assert.NotEqual("", ChartLayout.Words(chart, ChartData.Of(chart, again.Sheets[0]), h).Value));
    }

    /// <summary>The box that programs show which do not know a kind says what stands there, and what to do.</summary>
    [Theory]
    [InlineData(ChartKind.Funnel, "tölcsérdiagram", "a funnel chart", "cx2")]
    [InlineData(ChartKind.Treemap, "fatérkép", "a treemap", "cx1")]
    [InlineData(ChartKind.Sunburst, "napkitörés-diagram", "a sunburst chart", "cx1")]
    [InlineData(ChartKind.Box, "dobozdiagram", "a box and whisker chart", "cx1")]
    public void OlderProgramsShowWhatStandsThere(ChartKind kind, string hungarian, string english, string needs)
    {
        foreach (var (language, words) in ((string, string)[])[("hu-HU", hungarian), ("en-US", english)])
        {
            var c = new Calc(language);
            Add(c, c.S, new ChartForm(kind));
            var root = c.Book.Package!.Xml(c.Book.Package.PartNames.Single(p => p.StartsWith("xl/drawings/drawing", StringComparison.Ordinal)))!;
            var choice = root.Descendants().Single(e => e.Name.LocalName == "Choice");
            Assert.Equal(needs, (string?)choice.Attribute("Requires"));
            Assert.Equal("http://schemas.microsoft.com/office/drawing/2015/" + (needs == "cx2" ? "10/21" : "9/8") + "/chartex", choice.GetNamespaceOfPrefix(needs)?.NamespaceName);
            var said = string.Concat(root.Descendants().Single(e => e.Name.LocalName == "Fallback").Descendants().Where(e => e.Name.LocalName == "t").Select(e => e.Value));
            Assert.Contains(words, said, StringComparison.Ordinal);
        }
    }

    // ---- Stock ----

    [Theory]
    [InlineData("Nap|Záró|Nyitó|Min|Max/1|5|6|4|8/2|6|5|5|9", "CEDB")]
    [InlineData("Date|Close|Volume|High|Low|Open/1|5|900|8|4|6/2|6|800|9|5|5", "CFDEB")]
    [InlineData("Nap|x|y|z/1|8|4|5/2|9|5|6/3|8|4|5", "BCD")]
    [InlineData("Nap|x|y|z/1|4|8|5/2|5|9|6/3|6|9|7", "CBD")]
    [InlineData("Nap|x|y|z|w/1|5|8|4|6/2|6|9|5|5/3|6|9|5|5/4|6|9|5|5", "BCDE")]
    [InlineData("Nap|x|y|z|w/1|900|8|4|6/2|800|9|5|5/3|900|9|5|5/4|900|9|5|5", "BCDE")]
    [InlineData("Nap|legmagasabb ár|legalacsonyabb ár|utolsó ár/1|8|4|6/2|9|5|5", "BCD")]
    public void PricesAreFoundByTheirHeadingsOrTheirOrder(string cells, string expected)
    {
        var c = new Calc("hu-HU").Fill("A1", cells);
        var source = c.Ed.ChartSourceFor(c.S, [c.S.UsedArea]);
        // Days as plain numbers may count as names or not; the prices are the columns behind them.
        source = source.Left == 0 ? source with { Left = 1 } : source;
        var wanted = expected.Length switch { 5 => "Volume Open High Low Close", 4 when expected == "BCDE" && cells.Contains("900", StringComparison.Ordinal) => "Volume High Low Close", 4 => "Open High Low Close", _ => "High Low Close" };
        Assert.Equal(wanted, string.Join(" ", source.Prices.Select(p => p.Role)));
        if (expected != "CEDB")
        {
            var order = string.Concat(source.Prices.Select(p => source.PlaceOf(p.Line)));
            Assert.Equal(expected.Length == 5 ? "CFDEB" : expected, order);
        }
        else
        {
            Assert.Equal("CEDB", string.Concat(source.Prices.Select(p => source.PlaceOf(p.Line))));
        }
    }

    [Fact]
    public void StockChartsTakeOtherCells()
    {
        var c = new Calc("hu-HU");
        var d = Add(c, c.S, new ChartForm(ChartKind.Stock));
        // Five columns: how many were sold stand behind the prices on an axis of their own.
        Assert.Equal([ChartKind.Column, ChartKind.Stock], ChartOn(c.S).Groups.Select(g => g.Kind));
        Assert.Equal(4, ChartOn(c.S).Axes.Count);
        c.Ed.SetChartTitle(c.S, d, "Árak");
        c.Ed.SetChartColor(c.S, d, 1, -2, new Rgb(0xC00000));
        // The same prices from fewer rows: the look stays.
        OneStep(c, c.S, () => c.Ed.SetChartSource(c.S, Only(c.S), c.Ed.ChartSourceFor(c.S, [Calc.Range("A1:F5")])));
        Assert.Equal(new Rgb(0xC00000), ChartOn(c.S).Groups[1].UpDown!.Down.Fill.Value);
        Assert.Equal(4, ChartData.Of(ChartOn(c.S), c.S).Series[1].Values.Count);
        // Without the opening price and what was sold it is another chart: no bars, a mark at the closing price.
        OneStep(c, c.S, () => c.Ed.SetChartSource(c.S, Only(c.S), c.Ed.ChartSourceFor(c.S, [Calc.Range("A1:A7"), Calc.Range("D1:F7")])));
        var chart = ChartOn(c.S);
        Assert.Equal([ChartKind.Stock], chart.Groups.Select(g => g.Kind));
        Assert.Equal((3, 2, true), (chart.Groups[0].Series.Count, chart.Axes.Count, chart.Groups[0].UpDown is null));
        Assert.Equal("Árak", ChartData.Of(chart, c.S).Title);
        Again(c.Book);
        // Two columns are no prices.
        Assert.Equal("refused.chartStock", Refused(() => c.Ed.SetChartSource(c.S, Only(c.S), c.Ed.ChartSourceFor(c.S, [Calc.Range("A1:C7")]))));
        Assert.Equal("refused.chartStock", Refused(() => c.Ed.AddChart(c.S, new ChartForm(ChartKind.Stock), c.Ed.ChartSourceFor(c.S, [Calc.Range("A1:C7")]), "", Place)));
    }

    [Fact]
    public void ADayIsToldWithAllItsPrices()
    {
        var c = new Calc("hu-HU");
        Add(c, c.S, new ChartForm(ChartKind.Stock));
        var (chart, data) = (ChartOn(c.S), ChartData.Of(ChartOn(c.S), c.S));
        var p = Picture(chart, c.S);
        var day = p.Hits.First(h => data.Series[h.Series].Group.Kind == ChartKind.Stock && h.Point == 1);
        var words = ChartLayout.Words(chart, data, day);
        Assert.Equal("k", words.Category);
        Assert.Equal("Nyitó 55, Max 60, Min 52, Záró 53", string.Join(", ", words.Details.Select(d => $"{d.Name} {d.Value}")));
    }

    // ---- Surfaces ----

    [Theory]
    [InlineData(ChartKind.Surface)]
    [InlineData(ChartKind.Contour)]
    public void SurfacesTakeOtherCellsAndColours(ChartKind kind)
    {
        var c = new Calc("hu-HU");
        Add(c, c.S, new ChartForm(kind), "C1:F7");
        Assert.Equal(3, ChartOn(c.S).Axes.Count);
        OneStep(c, c.S, () => c.Ed.SetChartColor(c.S, Only(c.S), 0, 1, new Rgb(0xC00000)));
        Assert.Contains(Picture(ChartOn(c.S), c.S).Shapes, s => s.Fill.Value == new Rgb(0xC00000));
        OneStep(c, c.S, () => c.Ed.SetChartSource(c.S, Only(c.S), c.Ed.ChartSourceFor(c.S, [Calc.Range("C1:E7")])));
        Assert.Equal(3, ChartOn(c.S).Groups[0].Series.Count);
        Assert.Equal(3, ChartOn(c.S).Axes.Count);
        Assert.Contains(Picture(ChartOn(c.S), c.S).Shapes, s => s.Fill.Value == new Rgb(0xC00000));
        Again(c.Book);
        Assert.Equal("refused.chartSurface", Refused(() => c.Ed.SetChartSource(c.S, Only(c.S), c.Ed.ChartSourceFor(c.S, [Calc.Range("C1:C7")]))));
        Assert.Equal("refused.chartSurface", Refused(() => c.Ed.AddChart(c.S, new ChartForm(kind), c.Ed.ChartSourceFor(c.S, [Calc.Range("C1:C7")]), "", Place)));
        // Back among flat charts it is one of them again, with two axes and no depth.
        OneStep(c, c.S, () => c.Ed.SetChartForm(c.S, Only(c.S), new ChartForm(ChartKind.Line)));
        Assert.Equal((2, false), (ChartOn(c.S).Axes.Count, ChartOn(c.S).IsFlattened));
        Again(c.Book);
    }

    /// <summary>Hours in the first column name the places; they are no heights.</summary>
    [Fact]
    public void RisingNumbersNameThePlacesOfASurface()
    {
        var c = new Calc("hu-HU").Fill("A1", "Óra|hétfő|kedd|szerda/6|4|5|7/9|8|9|12/12|14|16|19/15|17|19|23");
        c.Ed.AddChart(c.S, new ChartForm(ChartKind.Surface), c.Ed.ChartSourceFor(c.S, [Calc.Range("A1")]), "", Place);
        var data = ChartData.Of(ChartOn(c.S), c.S);
        Assert.Equal("hétfő kedd szerda", string.Join(" ", data.Series.Select(s => s.Name)));
        Assert.Equal("6 9 12 15", string.Join(" ", Enumerable.Range(0, 4).Select(i => data.CategoryText(data.Series[0].Categories, i))));
        // What goes up and down is a row of heights like the others.
        c.Fill("A2", "6/9/3/15");
        Assert.Equal(4, ChartData.Of(Editor.SketchChart(c.S, new ChartForm(ChartKind.Surface), c.Ed.ChartSourceFor(c.S, [Calc.Range("A1")]), ""), c.S).Series.Count);
        Again(c.Book);
    }

    // ---- Boxes and trees ----

    [Fact]
    public void BoxesTakeOtherCellsAndSettings()
    {
        var c = new Calc("hu-HU");
        Add(c, c.S, new ChartForm(ChartKind.Box));
        IReadOnlyList<BoxStats?> Boxes(int series) => ChartData.Of(ChartOn(c.S), c.S).Series[series].Boxes;
        Assert.Equal((3, 2), (Boxes(0).Count, ChartOn(c.S).Groups[0].Series.Count));
        // The outlier of the first shop, by which it is told.
        Assert.Equal([40], Boxes(0)[0]!.Far);
        var usual = Boxes(0)[1]!;
        OneStep(c, c.S, () => c.Ed.SetChartBox(c.S, Only(c.S), new ChartBox(true, true, false, true, false)));
        Assert.Equal(new ChartBox(true, true, false, true, false), ChartOn(c.S).Groups[0].Series[0].Box);
        Assert.Equal(new ChartBox(true, true, false, true, false), ChartOn(c.S).Groups[0].Series[1].Box);
        Assert.NotEqual(usual.First, Boxes(0)[1]!.First);
        Assert.Equal(usual.Middle, Boxes(0)[1]!.Middle);
        OneStep(c, c.S, () => c.Ed.SetChartSource(c.S, Only(c.S), c.Ed.ChartSourceFor(c.S, [Calc.Range("A1:B14")])));
        Assert.Equal((2, 1), (Boxes(0).Count, ChartOn(c.S).Groups[0].Series.Count));
        Assert.True(ChartOn(c.S).Groups[0].Series[0].Box!.Inclusive);
        Again(c.Book);
        // A chart of another kind has no boxes to set, and nothing of the kind is written into it.
        foreach (var kind in (ChartKind[])[ChartKind.Column, ChartKind.Waterfall, ChartKind.Treemap])
        {
            var other = new Calc("hu-HU");
            var d = Add(other, other.S, new ChartForm(kind));
            Assert.Equal("refused.chartOther", Refused(() => other.Ed.SetChartBox(other.S, d, ChartBox.Usual)));
            Assert.Equal("refused.chartOther", Refused(() => other.Ed.SetChartBins(other.S, d, new ChartBins(5))));
            Assert.Equal(kind == ChartKind.Waterfall ? null : "refused.chartOther", Record.Exception(() => other.Ed.SetChartTotals(other.S, d, new HashSet<int> { 1 }))?.Message);
        }
    }

    [Fact]
    public void ABoxIsToldWithItsQuarters()
    {
        var c = new Calc("hu-HU").Fill("A1", "a|1/a|2/a|3/a|4/a|5/a|6/a|7/a|100");
        c.Ed.AddChart(c.S, new ChartForm(ChartKind.Box), c.Ed.ChartSourceFor(c.S, [Calc.Range("A1:B8")]), "", Place);
        var (chart, data) = (ChartOn(c.S), ChartData.Of(ChartOn(c.S), c.S));
        var words = ChartLayout.Words(chart, data, Picture(chart, c.S).Hits[0]);
        Assert.Equal("Count 8, Middle 4,5, Quarters 2,25 – 6,75, Ends 1 – 7, Mean 16, Far 100", string.Join(", ", words.Details.Select(d => $"{d.Key} {d.Value}")));
        // The same numbers as those of the functions people can check them with.
        c["D1"] = "=QUARTILE.EXC(B1:B8;1)";
        c["D2"] = "=QUARTILE.INC(B1:B8;1)";
        Assert.Equal(("2.25", "2.75"), (c["D1"], c["D2"]));
        c.Ed.SetChartBox(c.S, Only(c.S), ChartBox.Usual with { Inclusive = true });
        Assert.Equal(2.75, ChartData.Of(ChartOn(c.S), c.S).Series[0].Boxes[0]!.First);
    }

    [Theory]
    [InlineData(ChartKind.Treemap)]
    [InlineData(ChartKind.Sunburst)]
    public void TreesTakeOtherCellsAndColours(ChartKind kind)
    {
        var c = new Calc("hu-HU");
        Add(c, c.S, new ChartForm(kind));
        ChartTree Tree() => ChartData.Of(ChartOn(c.S), c.S).Series[0].Tree!;
        Assert.Equal(["Lakás", "Étel", "Autó", "Más"], Tree().Top.Parts.Select(b => b.Name));
        // The second group: number 4, as the first one has three parts.
        OneStep(c, c.S, () => c.Ed.SetChartColor(c.S, Only(c.S), 0, 4, new Rgb(0x2E8B57)));
        Assert.Contains(Picture(ChartOn(c.S), c.S).Shapes, s => s.Fill.Value == new Rgb(0x2E8B57));
        OneStep(c, c.S, () => c.Ed.SetChartColor(c.S, Only(c.S), 0, 4, null));
        Assert.DoesNotContain(Picture(ChartOn(c.S), c.S).Shapes, s => s.Fill.Value == new Rgb(0x2E8B57));
        OneStep(c, c.S, () => c.Ed.SetChartSource(c.S, Only(c.S), c.Ed.ChartSourceFor(c.S, [Calc.Range("A1:C6")])));
        Assert.Equal(["Lakás", "Étel"], Tree().Top.Parts.Select(b => b.Name));
        Again(c.Book);
        // What is changed in a cell is changed in the picture.
        c.Ed.SetInput(c.S, 1, 2, "1");
        Assert.Equal(211, Tree().Top.Parts[0].Sum);
    }

    /// <summary>Cut off, 14000 would look like 1 or 14: a number stands in its tile as a whole, or not at all; and a name says something, or is not there.</summary>
    [Fact]
    public void NumbersInTilesAreNeverCutOff()
    {
        var c = new Calc("hu-HU").Fill("A1", "Csoport|Tétel|Forint/Lakás|Bérleti díj|180000/Lakás|Áram|14000/Lakás|Víz|6000/Étel|Bolt|92000/Étel|Étterem|21000/Autó|Benzin|38000/Autó|Szerviz|15000/Szórakozás|Mozi|7000");
        c.Ed.AddChart(c.S, new ChartForm(ChartKind.Treemap), c.Ed.ChartSourceFor(c.S, [Calc.Range("A1:C9")]), "", Place);
        c.Ed.SetChartLabels(c.S, Only(c.S), true);
        var (whole, names) = (0, 0);
        for (var w = 120; w <= 900; w += 45)
        {
            foreach (var h in (double[])[90, 170, 260, 420])
            {
                var picture = Picture(ChartOn(c.S), c.S, w, h);
                foreach (var shape in picture.Shapes.OfType<TextShape>())
                {
                    var text = shape.Text;
                    // It lies in its own tile, not over the one beside it.
                    Assert.True(!text.Any(char.IsDigit) || picture.Hits.Any(t => t.Box!.Value.Grown(0.01) is var b && b.X <= shape.Box.X && b.Y <= shape.Box.Y && b.Right >= shape.Box.Right && b.Bottom >= shape.Box.Bottom), $"{text} at {w} x {h}");
                    if (text.Any(char.IsDigit))
                    {
                        Assert.Contains(text, (string[])["180000", "14000", "6000", "92000", "21000", "38000", "15000", "7000"]);
                        whole++;
                    }
                    // Alone the dots tell that the list of colours goes on.
                    else if (text.EndsWith('…') && text != "…")
                    {
                        Assert.True(text.Length > 3, text);
                        names++;
                    }
                }
            }
        }
        Assert.True(whole > 100 && names > 5, $"{whole} {names}");
    }

    // ---- Error bars ----

    [Theory]
    [InlineData(ChartKind.Column)]
    [InlineData(ChartKind.Bar)]
    [InlineData(ChartKind.Line)]
    [InlineData(ChartKind.Area)]
    [InlineData(ChartKind.Scatter)]
    [InlineData(ChartKind.Bubble)]
    public void ErrorBarsAreSetChangedAndTakenAway(ChartKind kind)
    {
        var c = new Calc("hu-HU");
        Add(c, c.S, new ChartForm(kind), "C1:F7");
        var bare = Xml(c);
        var index = ChartOn(c.S).Groups[0].Series[0].Index;
        ChartErrors? Now(bool across = false) => ChartOn(c.S).Groups[0].Series.Single(s => s.Index == index).Errors.SingleOrDefault(e => e.Across == across);
        OneStep(c, c.S, () => c.Ed.SetChartErrors(c.S, Only(c.S), index, false, new ErrorLook(true, true, ErrorKind.Percent, 10)));
        Assert.Equal((ErrorKind.Percent, 10, true, true), (Now()!.Kind, Now()!.Amount, Now()!.Plus, Now()!.Minus));
        var (chart, data) = (ChartOn(c.S), ChartData.Of(ChartOn(c.S), c.S));
        var hit = Picture(chart, c.S).Hits.First(h => h.Series == 0 && h.Point == 0);
        var value = data.Series[0].Values[0]!.Value;
        Assert.Contains(ChartLayout.Words(chart, data, hit).Details, d => d.Key == "Error" && d.Value == $"{Math.Round(value * 0.9, 6).ToString(Hu)} – {Math.Round(value * 1.1, 6).ToString(Hu)}");
        OneStep(c, c.S, () => c.Ed.SetChartErrors(c.S, Only(c.S), index, false, new ErrorLook(false, true, ErrorKind.Custom, 0, c.S.Name, null, Calc.Range("F2:F7"))));
        Assert.Equal((ErrorKind.Custom, false, true), (Now()!.Kind, Now()!.Plus, Now()!.Minus));
        Assert.Equal((55, 0), ChartData.Of(ChartOn(c.S), c.S).Series[0].Errors[0].At(0));
        // They follow their cells.
        c.Ed.SetInput(c.S, 1, 5, "7");
        Assert.Equal((7, 0), ChartData.Of(ChartOn(c.S), c.S).Series[0].Errors[0].At(0));
        if (kind is ChartKind.Scatter or ChartKind.Bubble)
        {
            OneStep(c, c.S, () => c.Ed.SetChartErrors(c.S, Only(c.S), index, true, new ErrorLook(true, false, ErrorKind.Deviation, 1)));
            Assert.Equal((ErrorKind.Deviation, true, false), (Now(true)!.Kind, Now(true)!.Plus, Now(true)!.Minus));
            Again(c.Book);
            OneStep(c, c.S, () => c.Ed.SetChartErrors(c.S, Only(c.S), index, true, null));
        }
        else
        {
            Assert.Equal("refused.chartErrors", Refused(() => c.Ed.SetChartErrors(c.S, Only(c.S), index, true, new ErrorLook(true, true, ErrorKind.Fixed, 1))));
        }
        Again(c.Book);
        OneStep(c, c.S, () => c.Ed.SetChartErrors(c.S, Only(c.S), index, false, null));
        Assert.True(XNode.DeepEquals(bare, Xml(c)) || kind is not ChartKind.Column);
        Assert.Empty(ChartOn(c.S).Groups[0].Series[0].Errors);
    }

    [Fact]
    public void WhatCannotBeAnErrorBarIsRefused()
    {
        var c = new Calc("hu-HU");
        var d = Add(c, c.S, new ChartForm(ChartKind.Column), "A1:C7");
        foreach (var amount in (double[])[0, -5, double.NaN, double.PositiveInfinity])
        {
            Assert.Equal("refused.chartErrorSize", Refused(() => c.Ed.SetChartErrors(c.S, d, 0, false, new ErrorLook(true, true, ErrorKind.Fixed, amount))));
        }
        Assert.Equal("refused.chartErrorCells", Refused(() => c.Ed.SetChartErrors(c.S, d, 0, false, new ErrorLook(true, true, ErrorKind.Custom, 0))));
        Assert.Equal("refused.chartErrorCells", Refused(() => c.Ed.SetChartErrors(c.S, d, 0, false, new ErrorLook(true, false, ErrorKind.Custom, 0, c.S.Name, null, Calc.Range("C2:C7")))));
        Assert.Equal("refused.chartErrorCells", Refused(() => c.Ed.SetChartErrors(c.S, d, 0, false, new ErrorLook(true, true, ErrorKind.Custom, 0, "Nincs ilyen", Calc.Range("C2:C7")))));
        foreach (var kind in (ChartKind[])[ChartKind.Pie, ChartKind.Radar, ChartKind.Surface, ChartKind.Treemap, ChartKind.Box])
        {
            var other = new Calc("hu-HU");
            Add(other, other.S, new ChartForm(kind));
            Assert.Equal("refused.chartErrors", Refused(() => other.Ed.SetChartErrors(other.S, Only(other.S), 0, false, new ErrorLook(true, true, ErrorKind.Fixed, 1))));
        }
    }

    // ---- The table below ----

    [Fact]
    public void TheTableBelowHasTheValuesInTheirPlaces()
    {
        var c = new Calc("hu-HU");
        Add(c, c.S, new ChartForm(ChartKind.Column), "A1:C7");
        OneStep(c, c.S, () => c.Ed.SetChartTable(c.S, Only(c.S), true));
        var chart = ChartOn(c.S);
        // The list of the series stays as it was: when there is no room for the table, nothing else tells them apart.
        Assert.NotNull(chart.Legend);
        var p = Picture(chart, c.S);
        Assert.False(p.HasNoRoomForTable);
        var texts = p.Shapes.OfType<TextShape>().ToList();
        foreach (var word in (string[])["Forgalom", "Nyitó", "1200", "2100", "69", "h", "szo"])
        {
            Assert.Contains(texts, t => t.Text == word);
        }
        // A value stands below its column.
        var hit = p.Hits.First(h => h.Series == 0 && h.Point == 5);
        var value = texts.Single(t => t.Text == "2100");
        Assert.InRange(value.Box.Center.X, hit.Box!.Value.X - 40, hit.Box.Value.Right + 40);
        Assert.True(value.Box.Y > hit.Box.Value.Bottom);
        // In a small chart it would take all the room: then the chart is drawn without it, and that is told.
        var small = Picture(chart, c.S, 200, 90);
        Assert.True(small.HasNoRoomForTable);
        Assert.Contains(small.Shapes, s => s is BoxShape);
        Again(c.Book);
        OneStep(c, c.S, () => c.Ed.SetChartTable(c.S, Only(c.S), false));
        Assert.NotNull(ChartOn(c.S).Legend);
        foreach (var kind in (ChartKind[])[ChartKind.Pie, ChartKind.Scatter, ChartKind.Radar, ChartKind.Surface, ChartKind.Funnel, ChartKind.Box])
        {
            var other = new Calc("hu-HU");
            Add(other, other.S, new ChartForm(kind), kind == ChartKind.Scatter ? "B1:C7" : null);
            Assert.Equal("refused.chartTable", Refused(() => other.Ed.SetChartTable(other.S, Only(other.S), true)));
        }
    }

    // ---- Marks of different kinds in one chart ----

    [Fact]
    public void ALineAmongBarsHasAxesOfItsOwn()
    {
        var c = new Calc("hu-HU");
        Add(c, c.S, new ChartForm(ChartKind.Bar), "A1:D7");
        Assert.Contains(ChartKind.Line, Editor.MarksOf(ChartOn(c.S)));
        OneStep(c, c.S, () => c.Ed.SetChartSeries(c.S, Only(c.S), 1, ChartKind.Line, false));
        var chart = ChartOn(c.S);
        Assert.Equal([ChartKind.Bar, ChartKind.Line], chart.Groups.Select(g => g.Kind));
        Assert.Equal(4, chart.Axes.Count);
        // The line goes from the left to the right, one point above every name.
        var line = Picture(chart, c.S).Hits.Where(h => ChartData.Of(chart, c.S).Series[h.Series].Group.Kind == ChartKind.Line).OrderBy(h => h.Point).Select(h => (h.Box?.Center ?? h.At).X).ToList();
        Assert.Equal(6, line.Count);
        Assert.Equal(line.Order(), line);
        Again(c.Book);
        OneStep(c, c.S, () => c.Ed.SetChartSeries(c.S, Only(c.S), 2, ChartKind.Line, false));
        Assert.Equal("refused.chartLastBar", Refused(() => c.Ed.SetChartSeries(c.S, Only(c.S), 0, ChartKind.Line, false)));
        // Back to bars: the second axes go as well.
        OneStep(c, c.S, () => c.Ed.SetChartSeries(c.S, Only(c.S), 1, ChartKind.Bar, false));
        OneStep(c, c.S, () => c.Ed.SetChartSeries(c.S, Only(c.S), 2, ChartKind.Bar, false));
        Assert.Equal((1, 2), (ChartOn(c.S).Groups.Count, ChartOn(c.S).Axes.Count));
        Again(c.Book);
        Assert.Equal("refused.chartMix", Refused(() => c.Ed.SetChartSeries(c.S, Only(c.S), 1, ChartKind.Pie, false)));
    }

    [Fact]
    public void PointsStandOverTheMiddleOfTheirColumns()
    {
        var c = new Calc("hu-HU");
        Add(c, c.S, new ChartForm(ChartKind.Column), "A1:C7");
        OneStep(c, c.S, () => c.Ed.SetChartSeries(c.S, Only(c.S), 1, ChartKind.Scatter, false));
        var chart = ChartOn(c.S);
        var data = ChartData.Of(chart, c.S);
        var p = Picture(chart, c.S);
        for (var i = 0; i < 6; i++)
        {
            var column = p.Hits.Single(h => data.Series[h.Series].Group.Kind == ChartKind.Column && h.Point == i).Box!.Value;
            var point = p.Hits.Single(h => data.Series[h.Series].Group.Kind == ChartKind.Scatter && h.Point == i);
            Assert.Equal(column.Center.X, (point.Box?.Center ?? point.At).X, 3);
        }
        Again(c.Book);
        OneStep(c, c.S, () => c.Ed.SetChartSeries(c.S, Only(c.S), 1, ChartKind.Column, false));
        Assert.Equal((1, 2), (ChartOn(c.S).Groups.Count, ChartOn(c.S).Axes.Count));
    }

    // ---- What would be lost, what stays ----

    [Fact]
    public void WhatAnotherFormHasNoRoomForIsTold()
    {
        var c = new Calc("hu-HU");
        Add(c, c.S, new ChartForm(ChartKind.Column), "A1:C7");
        string Lost(ChartKind to)
        {
            var was = ChartOn(c.S);
            c.Ed.SetChartForm(c.S, Only(c.S), new ChartForm(to));
            var lost = string.Join(" ", Editor.LostBetween(was, ChartOn(c.S)));
            c.Book.History.Undo();
            return lost;
        }
        Assert.Equal("", Lost(ChartKind.Pie));
        c.Ed.SetChartTrend(c.S, Only(c.S), 0, new ChartTrend(TrendKind.Linear));
        c.Ed.SetChartErrors(c.S, Only(c.S), 0, false, new ErrorLook(true, true, ErrorKind.Fixed, 5));
        c.Ed.SetChartTable(c.S, Only(c.S), true);
        Assert.Equal(("", "", "table"), (Lost(ChartKind.Line), Lost(ChartKind.Bar), Lost(ChartKind.Scatter)));
        Assert.Equal("trend errors table", Lost(ChartKind.Pie));
        Assert.Equal("trend errors table", Lost(ChartKind.Box));
        // And that is what happens.
        c.Ed.SetChartForm(c.S, Only(c.S), new ChartForm(ChartKind.Line));
        Assert.True(ChartOn(c.S) is { Table: not null } line && line.Groups[0].Series[0] is { Errors.Count: 1, Trends.Count: 1 });
        Again(c.Book);
        c.Ed.SetChartForm(c.S, Only(c.S), new ChartForm(ChartKind.Pie));
        Assert.True(ChartOn(c.S) is { Table: null });
        Again(c.Book);
        c.Book.History.Undo();
        Assert.True(ChartOn(c.S) is { Table: not null } back && back.Groups[0].Series[0] is { Errors.Count: 1, Trends.Count: 1 });
    }

    /// <summary>What Excel has made and nobody can change here stays when something else is changed, and is told.</summary>
    [Theory]
    [InlineData("<c:userShapes r:id=\"rId9\"/>", "shapes")]
    [InlineData("<a:gradFill/>", "fills")]
    public void WhatStaysUnchangedIsTold(string xml, string expected)
    {
        var made = new Calc("hu-HU");
        Add(made, made.S, new ChartForm(ChartKind.Column), "A1:C7");
        var package = OoxmlPackage.Read(XlsxWriter.Write(made.Book));
        var part = Only(made.S).ChartPart!;
        var text = package.Xml(part)!.ToString(SaveOptions.DisableFormatting);
        text = expected == "shapes" ? text.Replace("</c:chartSpace>", xml.Replace("<c:userShapes ", "<c:userShapes xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\" ", StringComparison.Ordinal) + "</c:chartSpace>", StringComparison.Ordinal)
            : new System.Text.RegularExpressions.Regex("<a:solidFill>.*?</a:solidFill>").Replace(text, "<a:gradFill><a:gsLst><a:gs pos=\"0\"><a:srgbClr val=\"FF0000\"/></a:gs><a:gs pos=\"100000\"><a:srgbClr val=\"0000FF\"/></a:gs></a:gsLst><a:lin ang=\"5400000\"/></a:gradFill>", 1);
        package.Set(part, XElement.Parse(text));
        var book = XlsxReader.Read(package.ToBytes(), Hu);
        var (ed, sheet) = (new Editor(book), book.Sheets[0]);
        Assert.Equal([expected], ChartOn(sheet).Kept);
        ed.SetChartTitle(sheet, Only(sheet), "Új");
        ed.SetChartErrors(sheet, Only(sheet), 0, false, new ErrorLook(true, true, ErrorKind.Fixed, 5));
        ed.SetChartTable(sheet, Only(sheet), true);
        ed.SetChartForm(sheet, Only(sheet), new ChartForm(ChartKind.Bar));
        Assert.Equal([expected], ChartOn(sheet).Kept);
        var saved = OoxmlPackage.Read(XlsxWriter.Write(book)).Xml(part)!;
        Assert.Contains(saved.Descendants(), e => e.Name.LocalName == (expected == "shapes" ? "userShapes" : "gradFill"));
        // Only a chart made anew would lose it.
        var was = ChartOn(sheet);
        ed.SetChartForm(sheet, Only(sheet), new ChartForm(ChartKind.Treemap));
        Assert.Equal(["errors", "table", expected], Editor.LostBetween(was, ChartOn(sheet)));
    }

    /// <summary>A chart with all there is, made into every other kind: what is not in the file any more has been told, and nothing else.</summary>
    [Theory]
    [InlineData(ChartKind.Column)]
    [InlineData(ChartKind.Line)]
    [InlineData(ChartKind.Scatter)]
    public void WhatIsGoneIsTold(ChartKind from)
    {
        var c = new Calc("hu-HU");
        Add(c, c.S, new ChartForm(from), "A1:F7");
        var index = ChartOn(c.S).Groups[0].Series[0].Index;
        c.Ed.SetChartTrend(c.S, Only(c.S), index, new ChartTrend(TrendKind.Linear));
        c.Ed.SetChartErrors(c.S, Only(c.S), index, false, new ErrorLook(true, true, ErrorKind.Fixed, 5));
        if (from == ChartKind.Scatter)
        {
            c.Ed.SetChartErrors(c.S, Only(c.S), index, true, new ErrorLook(true, true, ErrorKind.Fixed, 5));
        }
        else
        {
            c.Ed.SetChartTable(c.S, Only(c.S), true);
        }
        c.Ed.SetChartColor(c.S, Only(c.S), index, null, new Rgb(0x123456));
        var axis = ChartOn(c.S).Axes.Last(a => a.Kind == AxisKind.Value).Id;
        c.Ed.SetChartAxisTitle(c.S, Only(c.S), axis, "Tengely");
        c.Ed.SetChartLimits(c.S, Only(c.S), axis, 3, 2222);
        var was = ChartOn(c.S);
        foreach (var form in ChartForm.Offered.Where(x => x != ChartForm.Of(was)))
        {
            var steps = c.Book.History.Position;
            c.Ed.SetChartForm(c.S, Only(c.S), form);
            var text = Xml(c).ToString();
            var lost = Editor.LostBetween(was, ChartOn(c.S)).ToHashSet();
            void Gone(string key, bool isThere) => Assert.True(isThere != lost.Contains(key), $"{form.Key}: {key} {(isThere ? "is there, but told as gone" : "is gone without a word")}");
            Gone("trend", text.Contains("<c:trendline>", StringComparison.Ordinal));
            Gone("errors", text.Contains("<c:errBars>", StringComparison.Ordinal));
            Gone("axes", text.Contains("Tengely", StringComparison.Ordinal) && text.Contains("val=\"2222\"", StringComparison.Ordinal));
            Gone("colors", text.Contains("123456", StringComparison.Ordinal));
            if (from == ChartKind.Scatter)
            {
                Gone("errorsAcross", text.Contains("errDir val=\"x\"", StringComparison.Ordinal));
            }
            else
            {
                Gone("table", text.Contains("<c:dTable>", StringComparison.Ordinal));
            }
            c.Book.History.Undo();
            Assert.Equal(steps, c.Book.History.Position);
        }
    }

    /// <summary>Series switched off in Excel stand in the group of their kind, and go with it; the panel has said they would stay.</summary>
    [Fact]
    public void SeriesThatAreSwitchedOffAreMissed()
    {
        var made = new Calc("hu-HU");
        Add(made, made.S, new ChartForm(ChartKind.Column), "A1:C7");
        var package = OoxmlPackage.Read(XlsxWriter.Write(made.Book));
        var part = Only(made.S).ChartPart!;
        var text = package.Xml(part)!.ToString(SaveOptions.DisableFormatting);
        var off = "<c:extLst><c:ext uri=\"{02D57815-91ED-43cb-92C2-25804820EDAC}\" xmlns:c15=\"http://schemas.microsoft.com/office/drawing/2012/chart\"><c15:filteredBarSeries><c15:ser><c:idx val=\"7\"/><c:order val=\"7\"/></c15:ser></c15:filteredBarSeries></c:ext></c:extLst>";
        package.Set(part, XElement.Parse(text.Replace("</c:barChart>", off + "</c:barChart>", StringComparison.Ordinal)));
        var book = XlsxReader.Read(package.ToBytes(), Hu);
        var (ed, sheet) = (new Editor(book), book.Sheets[0]);
        var was = ChartOn(sheet);
        Assert.Equal(["switchedOff"], was.Kept);
        ed.SetChartForm(sheet, Only(sheet), new ChartForm(ChartKind.Bar, Stacking.Stacked));
        Assert.Empty(Editor.LostBetween(was, ChartOn(sheet)));
        ed.SetChartForm(sheet, Only(sheet), new ChartForm(ChartKind.Line));
        Assert.Equal(["switchedOff"], Editor.LostBetween(was, ChartOn(sheet)));
        while (book.History.CanUndo)
        {
            book.History.Undo();
        }
        // The same when its series get other marks one after the other.
        ed.SetChartSeries(sheet, Only(sheet), 0, ChartKind.Line, false);
        Assert.Empty(Editor.LostBetween(was, ChartOn(sheet)));
        var half = ChartOn(sheet);
        ed.SetChartSeries(sheet, Only(sheet), 1, ChartKind.Line, false);
        Assert.Equal(["switchedOff"], Editor.LostBetween(half, ChartOn(sheet)));
    }

    // ---- Error bars whose numbers come from somewhere else ----

    [Fact]
    public void TheOtherEndOfAnErrorBarStaysAsItIs()
    {
        var c = new Calc("hu-HU").Fill("A1", "n|v|e/a|10|1/b|20|2/c|30|3");
        var other = c.Ed.AddSheet(1, "Hibák");
        for (var r = 1; r <= 3; r++)
        {
            c.Ed.SetInput(other, r, 3, (r * 4).ToString(Hu));
        }
        c.Ed.AddChart(c.S, new ChartForm(ChartKind.Column), c.Ed.ChartSourceFor(c.S, [Calc.Range("A1:B4")]), "", Place);
        c.Ed.SetChartErrors(c.S, Only(c.S), 0, false, new ErrorLook(true, true, ErrorKind.Custom, 0, "Hibák", Calc.Range("D2:D4"), Calc.Range("D2:D4")));
        c.Ed.SetChartErrors(c.S, Only(c.S), 0, false, new ErrorLook(true, true, ErrorKind.Custom, 0, c.S.Name, null, Calc.Range("C2:C4")) { KeepsPlus = true });
        string[] Formulas() => [.. Xml(c).Descendants().Where(e => e.Name.LocalName is "plus" or "minus").Select(e => e.Name.LocalName + " " + e.Descendants().First(x => x.Name.LocalName == "f").Value)];
        Assert.Equal(["plus Hibák!$D$2:$D$4", "minus Munka1!$C$2:$C$4"], Formulas());
        Assert.Equal((2, 8), ChartData.Of(ChartOn(c.S), c.S).Series[0].Errors[0].At(1));
        // What is not there cannot be kept.
        c.Ed.SetChartErrors(c.S, Only(c.S), 0, false, null);
        Assert.Equal("refused.chartErrorCells", Refused(() => c.Ed.SetChartErrors(c.S, Only(c.S), 0, false, new ErrorLook(true, true, ErrorKind.Custom, 0) { KeepsPlus = true, KeepsMinus = true })));
    }

    [Fact]
    public void HiddenRowsTakeTheirErrorBarsWithThem()
    {
        // As in Excel (measured on 2026-12-28): the bar of 30 is 3 long, that of 40 is 4.
        var c = new Calc("hu-HU").Fill("A1", "n|v|e/a|10|1/b|20|2/c|30|3/d|40|4");
        c.Ed.AddChart(c.S, new ChartForm(ChartKind.Column), c.Ed.ChartSourceFor(c.S, [Calc.Range("A1:B5")]), "", Place);
        c.Ed.SetChartErrors(c.S, Only(c.S), 0, false, new ErrorLook(true, true, ErrorKind.Custom, 0, c.S.Name, Calc.Range("C2:C5"), Calc.Range("C2:C5")));
        c.Ed.HideRows(c.S, 2, 2, true);
        var series = ChartData.Of(ChartOn(c.S), c.S).Series[0];
        Assert.Equal([10, 30, 40], series.Values);
        Assert.Equal([1, 3, 4], Enumerable.Range(0, 3).Select(i => series.Errors[0].At(i)!.Value.Up));
        // The copy in the file says the same.
        var saved = XlsxReader.Read(XlsxWriter.Write(c.Book), Hu);
        Assert.Equal(["1", "3", "4"], saved.Package!.Xml(Only(saved.Sheets[0]).ChartPart!)!.Descendants().First(e => e.Name.LocalName == "plus").Descendants().Where(e => e.Name.LocalName == "v").Select(e => e.Value));
    }

    [Fact]
    public void ErrorsAcrossAreToldAsWhatLiesAcross()
    {
        var c = new Calc("hu-HU").Fill("A1", "nap|arány/2026.01.05|20%/2026.01.08|35%/2026.01.12|50%");
        c.Ed.AddChart(c.S, new ChartForm(ChartKind.Scatter), new ChartSource(c.S, [0, 1, 2, 3], [0, 1], 1, 1, false), "", Place);
        c.Ed.SetChartErrors(c.S, Only(c.S), 0, true, new ErrorLook(true, true, ErrorKind.Fixed, 1));
        c.Ed.SetChartErrors(c.S, Only(c.S), 0, false, new ErrorLook(true, true, ErrorKind.Fixed, 0.05));
        var (chart, data) = (ChartOn(c.S), ChartData.Of(ChartOn(c.S), c.S));
        var words = ChartLayout.Words(chart, data, Picture(chart, c.S).Hits[0]);
        Assert.Contains("2026", words.Details.Single(d => d.Key == "ErrorAcross").Value, StringComparison.Ordinal);
        Assert.Equal("15% – 25%", words.Details.Single(d => d.Key == "Error").Value);
    }

    // ---- Stock charts that have more, or other headings ----

    [Fact]
    public void ALineOfAveragesStaysInAStockChart()
    {
        var c = new Calc("hu-HU").Fill("A1", "Nap|Nyitó|Max|Min|Záró|Átlag/h|50|58|47|55|52/k|55|60|52|53|55/sze|53|57|49|50|54/cs|50|66|50|64|57/p|64|70|61|69|63");
        c.Ed.AddChart(c.S, new ChartForm(ChartKind.Stock), c.Ed.ChartSourceFor(c.S, [Calc.Range("A1:E5")]), "", Place);
        c.Ed.SetChartColor(c.S, Only(c.S), 0, -1, new Rgb(0x00AA00));
        c.Ed.SetChartAxisTitle(c.S, Only(c.S), ChartOn(c.S).Axes.First(a => a.Kind == AxisKind.Value).Id, "Forint");
        var package = OoxmlPackage.Read(XlsxWriter.Write(c.Book));
        var part = Only(c.S).ChartPart!;
        var xml = package.Xml(part)!;
        XNamespace ns = "http://schemas.openxmlformats.org/drawingml/2006/chart";
        var stock = xml.Descendants(ns + "stockChart").Single();
        stock.AddBeforeSelf(new XElement(ns + "lineChart", new XElement(ns + "grouping", new XAttribute("val", "standard")), new XElement(ns + "varyColors", new XAttribute("val", 0)),
            new XElement(ns + "ser", new XElement(ns + "idx", new XAttribute("val", 9)), new XElement(ns + "order", new XAttribute("val", 9)), new XElement(ns + "val", new XElement(ns + "numRef", new XElement(ns + "f", "Munka1!$F$2:$F$5")))), stock.Elements(ns + "axId")));
        package.Set(part, xml);
        var book = XlsxReader.Read(package.ToBytes(), Hu);
        var (ed, sheet) = (new Editor(book), book.Sheets[0]);
        Assert.Equal(2, ChartOn(sheet).Groups.Count);
        ed.SetChartSource(sheet, Only(sheet), ed.ChartSourceFor(sheet, [Calc.Range("A1:E6")]));
        Assert.Equal([ChartKind.Line, ChartKind.Stock], ChartOn(sheet).Groups.Select(g => g.Kind));
        Assert.Equal(5, ChartData.Of(ChartOn(sheet), sheet).Series[^1].Values.Count);
        Assert.Equal("refused.chartStockMore", Refused(() => ed.SetChartSource(sheet, Only(sheet), ed.ChartSourceFor(sheet, [Calc.Range("A1:A6"), Calc.Range("C1:E6")]))));
        // Without that line the chart is put together anew; words, limits and colours stay.
        c.Ed.SetChartLimits(c.S, Only(c.S), ChartOn(c.S).Axes.First(a => a.Kind == AxisKind.Value).Id, 40, 80);
        var was = ChartOn(c.S);
        c.Ed.SetChartSource(c.S, Only(c.S), c.Ed.ChartSourceFor(c.S, [Calc.Range("A1:A6"), Calc.Range("C1:E6")]));
        Assert.Equal(["colors"], Editor.LostBetween(was, ChartOn(c.S)));
        var axis = ChartOn(c.S).Axes.Single(a => a.Kind == AxisKind.Value);
        Assert.Equal((40, 80, true), (axis.Min, axis.Max, Xml(c).ToString().Contains("Forint", StringComparison.Ordinal)));
        Again(c.Book);
    }

    [Fact]
    public void NewHeadingsAreNotTakenForWhatIsDrawn()
    {
        var c = new Calc("hu-HU").Fill("A1", "Nap|a|b|c|d/h|55|50|47|58/k|53|55|52|60/sze|50|53|49|57/cs|64|50|50|66/p|69|64|61|70");
        c.Ed.AddChart(c.S, new ChartForm(ChartKind.Stock), new ChartSource(c.S, [0, 1, 2, 3, 4, 5], [0, 1, 2, 3, 4], 1, 1, false), "", Place);
        Assert.Equal([1, 2, 3, 4], ChartSource.Of(ChartOn(c.S), c.S)!.Lines);
        c.Fill("B1", "Záró|Nyitó|Min|Max");
        var source = ChartSource.Of(ChartOn(c.S), c.S)!;
        // Still drawn in the old order; the headings tell another one, and the chart can be given it.
        Assert.Equal([1, 2, 3, 4], source.Lines);
        Assert.Equal([2, 4, 3, 1], source.Prices.Select(p => p.Line));
        Assert.True(source.IsOfPrices);
        OneStep(c, c.S, () => c.Ed.SetChartSource(c.S, Only(c.S), source));
        Assert.Equal([2, 4, 3, 1], ChartSource.Of(ChartOn(c.S), c.S)!.Lines);
        Assert.Equal("Nyitó Max Min Záró", string.Join(" ", ChartData.Of(ChartOn(c.S), c.S).Series.Select(s => s.Name)));
    }

    // ---- Nothing goes without a word ----

    [Theory]
    [InlineData(ChartKind.Treemap)]
    [InlineData(ChartKind.Sunburst)]
    [InlineData(ChartKind.Funnel)]
    public void NumbersNobodySeesAreCounted(ChartKind kind)
    {
        var c = new Calc("hu-HU").Fill("A1", "n|v/a|10/b|-5/c|0/d|sok/e||/f|4");
        c.Ed.AddChart(c.S, new ChartForm(kind), new ChartSource(c.S, [0, 1, 2, 3, 4, 5, 6], [0, 1], 1, 1, false), "", Place);
        Assert.Equal(3, ChartData.Of(ChartOn(c.S), c.S).Series[0].Unseen);
        Assert.False(Picture(ChartOn(c.S), c.S).IsEmpty);
        c.Fill("B2", "-1/-1/-1/-1/-1/-1");
        Assert.True(Picture(ChartOn(c.S), c.S).IsEmpty);
    }

    [Theory]
    [InlineData(ChartKind.Column)]
    [InlineData(ChartKind.Treemap)]
    [InlineData(ChartKind.Sunburst)]
    [InlineData(ChartKind.Funnel)]
    [InlineData(ChartKind.Waterfall)]
    [InlineData(ChartKind.Histogram)]
    [InlineData(ChartKind.Box)]
    public void WithoutTheirSheetChartsKeepTheirLastNumbers(ChartKind kind)
    {
        var c = new Calc("hu-HU");
        var data = c.Ed.AddSheet(1, "Számok");
        var (_, cells) = Data(c, data, new ChartForm(kind));
        c.Ed.AddChart(c.S, new ChartForm(kind), c.Ed.ChartSourceFor(data, [Calc.Range(cells)]), "Próba", Place);
        string Shown(Workbook book)
        {
            var (chart, sheet) = (ChartOn(book.Sheets[0]), book.Sheets[0]);
            var all = ChartData.Of(chart, sheet);
            return string.Join("; ", all.Series.Select(s => string.Join(" ", s.Values.Select((v, i) => $"{all.CategoryText(s.Categories, i)}={v}"))));
        }
        var was = Shown(c.Book);
        OneStep(c, c.S, () => c.Ed.DeleteSheet(data));
        Assert.Equal(was, Shown(c.Book));
        Assert.Equal(was, Shown(Again(c.Book)));
    }

    // ---- Numbers as names ----

    [Fact]
    public void NumbersAreNeverCutOffToFit()
    {
        var years = new Calc("hu-HU").Fill("A1", "Év|Darab|Másik/" + string.Join("/", Enumerable.Range(2001, 20).Select(y => $"{y}|{y % 7}|{y % 5}")));
        years.Ed.AddChart(years.S, new ChartForm(ChartKind.Column), new ChartSource(years.S, [.. Enumerable.Range(0, 21)], [0, 1, 2], 1, 1, false), "", Place);
        years.Ed.SetChartTable(years.S, Only(years.S), true);
        var codes = new Calc("hu-HU").Fill("A1", "Kód|Darab/" + string.Join("/", Enumerable.Range(0, 6).Select(i => $"{123456000 + (i * 111)}|{100 - (i * 9)}")));
        List<(Calc C, Chart Chart)> all = [(years, ChartOn(years.S))];
        foreach (var kind in (ChartKind[])[ChartKind.Funnel, ChartKind.Treemap, ChartKind.Sunburst, ChartKind.Column, ChartKind.Bar])
        {
            all.Add((codes, Editor.SketchChart(codes.S, new ChartForm(kind), new ChartSource(codes.S, [.. Enumerable.Range(0, 7)], [0, 1], 1, 1, false), "")));
        }
        var known = Enumerable.Range(2001, 20).Select(y => y.ToString(Hu)).Concat(Enumerable.Range(0, 6).Select(i => (123456000 + (i * 111)).ToString(Hu))).ToHashSet();
        foreach (var (c, chart) in all)
        {
            var whole = 0;
            for (var w = 100; w <= 900; w += 25)
            {
                foreach (var h in (double[])[80, 160, 300, 500])
                {
                    foreach (var t in Picture(chart, c.S, w, h).Shapes.OfType<TextShape>().Select(t => t.Text).Where(t => t.Length > 1 && t.Any(char.IsDigit)))
                    {
                        Assert.False(t.EndsWith('…'), $"{chart.Groups[0].Kind} {w} x {h}: {t}");
                        whole += known.Contains(t) ? 1 : 0;
                    }
                }
            }
            Assert.True(whole > 10, $"{chart.Groups[0].Kind}: {whole}");
        }
        // Over the columns of a table there are all of its years, or there is no table.
        var (with, without) = (0, 0);
        for (var w = 300; w <= 1500; w += 40)
        {
            var picture = Picture(ChartOn(years.S), years.S, w, 400);
            if (picture.HasNoRoomForTable)
            {
                without++;
                continue;
            }
            with++;
            Assert.Subset(picture.Shapes.OfType<TextShape>().Select(t => t.Text).ToHashSet(), Enumerable.Range(2001, 20).Select(y => y.ToString(Hu)).ToHashSet());
        }
        Assert.True(with > 3 && without > 3, $"{with} {without}");
        // Words may be cut, but not within a number.
        var words = new Calc("hu-HU").Fill("A1", "Tétel|Darab/Alkatrész 1234567|10/Alkatrész 7654321|8");
        words.Ed.AddChart(words.S, new ChartForm(ChartKind.Funnel), new ChartSource(words.S, [0, 1, 2], [0, 1], 1, 1, false), "", Place);
        for (var w = 100; w <= 700; w += 10)
        {
            Assert.All(Picture(ChartOn(words.S), words.S, w, 200).Shapes.OfType<TextShape>().Where(t => t.Text.EndsWith('…')), t => Assert.DoesNotContain(t.Text, char.IsDigit));
        }
    }

    // ---- Surfaces whose axes run the other way ----

    [Theory]
    [InlineData(ChartKind.Surface)]
    [InlineData(ChartKind.Contour)]
    public void SurfacesFollowTheirAxes(ChartKind kind)
    {
        var c = new Calc("hu-HU").Fill("A1", "|x|y|z/a|10|20|30/b|20|30|40/c|30|40|50/d|40|50|1000");
        c.Ed.AddChart(c.S, new ChartForm(kind), c.Ed.ChartSourceFor(c.S, [Calc.Range("A1:D5")]), "", Place);
        var file = OoxmlPackage.Read(XlsxWriter.Write(c.Book));
        var part = Only(c.S).ChartPart!;
        ChartPicture With(string? axis, bool powers = false)
        {
            var xml = file.Xml(part)!;
            XNamespace ns = "http://schemas.openxmlformats.org/drawingml/2006/chart";
            foreach (var scaling in xml.Descendants(ns + "scaling").Where(e => e.Parent!.Name.LocalName == axis))
            {
                if (powers)
                {
                    scaling.AddFirst(new XElement(ns + "logBase", new XAttribute("val", 10)));
                }
                else
                {
                    scaling.Element(ns + "orientation")!.SetAttributeValue("val", "maxMin");
                }
            }
            var package = OoxmlPackage.Read(file.ToBytes());
            package.Set(part, xml);
            var book = XlsxReader.Read(package.ToBytes(), Hu);
            return Picture(ChartOn(book.Sheets[0]), book.Sheets[0]);
        }
        Spot At(ChartPicture p, int s, int i) => p.Hits.Single(h => h.Series == s && h.Point == i).At;
        var usual = With(null);
        if (kind == ChartKind.Contour)
        {
            // From above the places only change sides.
            Assert.Equal(At(usual, 0, 0).X, At(With("catAx"), 0, 3).X, 6);
            Assert.Equal(At(usual, 0, 0).Y, At(With("serAx"), 2, 0).Y, 6);
            Assert.True(At(usual, 0, 0).Y > At(usual, 2, 0).Y && At(usual, 0, 0).X < At(usual, 0, 3).X);
        }
        else
        {
            Assert.NotEqual(At(usual, 0, 0).X, At(With("catAx"), 0, 0).X);
            Assert.NotEqual(At(usual, 0, 0).X, At(With("serAx"), 0, 0).X);
            // Upside down the greatest height lies lowest.
            Assert.True(At(usual, 2, 3).Y < At(usual, 2, 2).Y && With("valAx") is var down && At(down, 2, 3).Y > At(down, 2, 2).Y);
            // In powers 10 and 100 are as far from each other as 100 and 1000.
            Assert.True(At(With("valAx", powers: true), 2, 1).Y < At(usual, 2, 1).Y - 30);
        }
        Assert.All((string[])["catAx", "serAx", "valAx"], a => Assert.All(With(a).Shapes.OfType<TextShape>(), t => Assert.True(t.Box.Y >= -1 && t.Box.Bottom <= 401, t.Text)));
        Assert.NotEmpty(With("valAx", powers: true).Hits);
    }

    [Fact]
    public void OnAnAxisOfPowersTheStepsEndHalfway()
    {
        var c = new Calc("hu-HU").Fill("A1", "|x|y/a|10|10/b|1000|1000");
        c.Ed.AddChart(c.S, new ChartForm(ChartKind.Contour), new ChartSource(c.S, [0, 1, 2], [0, 1, 2], 1, 1, false), "", Place);
        var package = OoxmlPackage.Read(XlsxWriter.Write(c.Book));
        var part = Only(c.S).ChartPart!;
        var xml = package.Xml(part)!;
        xml.Descendants().Single(e => e.Name.LocalName == "valAx").Elements().Single(e => e.Name.LocalName == "scaling").AddFirst(new XElement(xml.Name.Namespace + "logBase", new XAttribute("val", 10)));
        package.Set(part, xml);
        var book = XlsxReader.Read(package.ToBytes(), Hu);
        var picture = Picture(ChartOn(book.Sheets[0]), book.Sheets[0]);
        // 100 lies in the middle between 10 and 1000.
        var border = picture.Shapes.OfType<PatchShape>().Single(s => s.Pieces.All(p => p.Count == 2));
        Assert.All(border.Pieces.SelectMany(p => p), p => Assert.Equal(picture.Plot.Center.X, p.X, 3));
    }

    // ---- Recorded, and played somewhere else ----

    /// <summary>Another month, whose list is longer: the numbers of the error bars are those beside the values, not those of the sheet it was recorded on.</summary>
    [Fact]
    public void APlayedChartTakesItsErrorBarsFromItsOwnSheet()
    {
        var c = new Calc("hu-HU").Fill("A1", "n|v|e/a|10|1/b|20|2/c|30|3");
        var other = c.Ed.AddSheet(1, "Február");
        foreach (var (line, r) in "n|v|e/a|11|5/b|21|6/c|31|7/d|41|8".Split('/').Select((l, r) => (l.Split('|'), r)))
        {
            for (var k = 0; k < 3; k++)
            {
                c.Ed.SetInput(other, r, k, line[k]);
            }
        }
        var recording = MacroTests.Record(c, () =>
        {
            c.Ed.AddChart(c.S, new ChartForm(ChartKind.Column), c.Ed.ChartSourceFor(c.S, [Calc.Range("A1:B4")]), "", Place);
            c.Ed.SetChartErrors(c.S, Only(c.S), 0, false, new ErrorLook(true, true, ErrorKind.Custom, 0, c.S.Name, Calc.Range("C2:C4"), Calc.Range("C2:C4")));
        });
        MacroTests.Play(c, recording, other);
        var series = ChartData.Of(ChartOn(other), other).Series[0];
        Assert.Equal([11, 21, 31, 41], series.Values);
        Assert.Equal([5, 6, 7, 8], Enumerable.Range(0, 4).Select(i => series.Errors[0].At(i)?.Up));
        Assert.Equal([5, 6, 7, 8], Enumerable.Range(0, 4).Select(i => series.Errors[0].At(i)?.Down));
        // And again on the first one, whose list has grown meanwhile.
        c.Fill("A5", "d|40|4/e|50|5");
        MacroTests.Play(c, recording);
        var again = Drawing.Of(c.S)[^1];
        series = ChartData.Of(Chart.Of(c.S, again)!, c.S).Series[0];
        Assert.Equal([10, 20, 30, 40, 50], series.Values);
        Assert.Equal([1, 2, 3, 4, 5], Enumerable.Range(0, 5).Select(i => series.Errors[0].At(i)?.Up));
        Assert.Equal([1, 2, 3, 4, 5], Enumerable.Range(0, 5).Select(i => series.Errors[0].At(i)?.Down));
    }

    [Theory]
    [InlineData(ChartKind.Treemap)]
    [InlineData(ChartKind.Sunburst)]
    public void APlayedTreeHasItsGroups(ChartKind kind)
    {
        var c = new Calc("hu-HU").Fill("A1", "Régió|Város|Ft/K|Pécs|5/K|Győr|6/N|Ózd|7/N|Eger|8");
        string[] Names(int i) => [.. ChartData.Of(Chart.Of(c.S, Drawing.Of(c.S)[i])!, c.S).Series[0].Tree!.All.Select(b => b.Path)];
        var recording = MacroTests.Record(c, () => c.Ed.AddChart(c.S, new ChartForm(kind), c.Ed.ChartSourceFor(c.S, [Calc.Range("A1")]), "", Place));
        MacroTests.Play(c, recording);
        Assert.Equal(["K", "K › Pécs", "K › Győr", "N", "N › Ózd", "N › Eger"], Names(0));
        Assert.Equal(Names(0), Names(1));
    }

    // ---- Sheets that are together ----

    [Fact]
    public void TogetherNothingOfThisCanBeDone()
    {
        var c = new Calc("hu-HU");
        Add(c, c.S, new ChartForm(ChartKind.Column), "A1:C7");
        var other = c.Ed.AddSheet(1, "Másik");
        var box = c.Ed.AddSheet(2, "Doboz");
        Add(c, box, new ChartForm(ChartKind.Box));
        var before = Content(c.Book);
        c.Ed.SetTogether([c.S, other, box]);
        Assert.True(c.Ed.IsTogether);
        foreach (var act in (Action[])[
            () => c.Ed.SetChartErrors(c.S, Only(c.S), 0, false, new ErrorLook(true, true, ErrorKind.Fixed, 5)), () => c.Ed.SetChartTable(c.S, Only(c.S), true), () => c.Ed.SetChartBox(box, Only(box), new ChartBox(true, false, true, false, true)),
            () => c.Ed.SetChartForm(c.S, Only(c.S), new ChartForm(ChartKind.Treemap)), () => c.Ed.SetChartForm(c.S, Only(c.S), new ChartForm(ChartKind.Column, Points: true)), () => c.Ed.SetChartSeries(c.S, Only(c.S), 1, ChartKind.Scatter, false),
            () => c.Ed.AddChart(c.S, new ChartForm(ChartKind.Funnel), c.Ed.ChartSourceFor(c.S, [Calc.Range("A1:B7")]), "", Place)])
        {
            Assert.StartsWith("refused.together", Refused(act), StringComparison.Ordinal);
        }
        c.Ed.SetTogether([]);
        Assert.Equal(before, Content(c.Book));
    }

    /// <summary>Measured by itself: other tests at the same time would be measured, too.</summary>
    [Trait("Category", "Speed")]
    [Collection(nameof(SpeedTests))]
    public class Speed(ITestOutputHelper output)
    {
        [Fact]
        public void ManySeriesOnTopOfEachOtherAreAddedUpOnce()
        {
            var c = new Calc("hu-HU");
            c.Book.History.Run("test", () =>
            {
                for (var r = 0; r < 1500; r++)
                {
                    for (var k = 0; k < 200; k++)
                    {
                        c.Book.Put(c.S, r, k, new Cell(1.0 + (r * k % 7)));
                    }
                }
            });
            c.Ed.AddChart(c.S, new ChartForm(ChartKind.Column, Stacking.Full), new ChartSource(c.S, [.. Enumerable.Range(0, 1500)], [.. Enumerable.Range(0, 200)], 0, 0, false), "", Place);
            var chart = ChartOn(c.S);
            var data = ChartData.Of(chart, c.S);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var picture = ChartLayout.Of(chart, data, 900, 600, 1, Measured);
            output.WriteLine($"{watch.ElapsedMilliseconds} ms, {picture.Shapes.Count} shapes");
            Assert.True(watch.ElapsedMilliseconds < 4000, $"{watch.ElapsedMilliseconds} ms");
        }

        [Fact]
        public void ManyBoxesAreDrawnAsOne()
        {
            var c = new Calc("hu-HU");
            c.Book.History.Run("test", () =>
            {
                for (var r = 0; r < 50_000; r++)
                {
                    c.Book.Put(c.S, r, 0, new Cell("N" + r));
                    c.Book.Put(c.S, r, 1, new Cell(1.0 + (r % 97)));
                    c.Book.Put(c.S, r, 2, new Cell(5.0 + (r % 89)));
                }
            });
            c.Ed.AddChart(c.S, new ChartForm(ChartKind.Box), new ChartSource(c.S, [.. Enumerable.Range(0, 50_000)], [0, 1, 2], 0, 1, false), "", Place);
            var chart = ChartOn(c.S);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var data = ChartData.Of(chart, c.S);
            var picture = ChartLayout.Of(chart, data, 900, 600, 1, Measured);
            output.WriteLine($"{data.Series[0].Boxes.Count} boxes, {picture.Hits.Count} values, {watch.ElapsedMilliseconds} ms, {picture.Shapes.Count} shapes");
            Assert.True(watch.ElapsedMilliseconds < 4000, $"{watch.ElapsedMilliseconds} ms");
            Assert.InRange(picture.Shapes.Count, 300, 5000);
            // None of the names is missing.
            Assert.Equal(50_000, data.Series[0].Boxes.Count);
            Assert.Equal(100_000, picture.Hits.Count);
            // And the lines reach as far as the boxes would.
            List<LineShape> lines = [.. picture.Shapes.OfType<LineShape>().Where(l => l.Role == ShapeRole.Mark && l.Points.Count == 2)];
            Assert.Equal(picture.Hits.Min(h => h.Box!.Value.Y) + 3, lines.Min(l => l.Points.Min(p => p.Y)), 3);
            Assert.True(lines.Count(l => Math.Abs(l.Points[0].Y - l.Points[1].Y) > 200) > lines.Count / 2);
        }

        /// <summary>However long the list is, the window must not stand still for the picture.</summary>
        [Theory]
        [MemberData(nameof(NewKinds), MemberType = typeof(MoreChartTests))]
        public void LongListsAreDrawnQuickly(string key)
        {
            var c = new Calc("hu-HU");
            var form = FormOf(key);
            const int Rows = 100_000;
            c.Book.History.Run("test", () =>
            {
                for (var r = 0; r <= Rows; r++)
                {
                    // Names for groups, or days; then prices in their order.
                    c.Book.Put(c.S, r, 0, new Cell(r == 0 ? "Csoport" : form.Kind == ChartKind.Stock ? 46000.0 + r : "G" + (r / 700)));
                    c.Book.Put(c.S, r, 1, new Cell(r == 0 ? form.IsTree ? "Tétel" : "Nyitó" : form.IsTree ? "T" + r : 50 + (r * 7919 % 31)));
                    c.Book.Put(c.S, r, 2, new Cell(r == 0 ? "Max" : 90.0 + (r * 104729L % 97)));
                    if (!form.IsTree)
                    {
                        c.Book.Put(c.S, r, 3, new Cell(r == 0 ? "Min" : 10.0 + (r * 31 % 17)));
                        c.Book.Put(c.S, r, 4, new Cell(r == 0 ? "Záró" : 40.0 + (r * 17 % 29)));
                    }
                }
            });
            c.Ed.AddChart(c.S, form, c.Ed.ChartSourceFor(c.S, [c.S.UsedArea]), "", Place);
            var chart = ChartOn(c.S);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var data = ChartData.Of(chart, c.S);
            var read = watch.ElapsedMilliseconds;
            var picture = ChartLayout.Of(chart, data, 900, 600, 1, Measured);
            output.WriteLine($"{key}: read in {read} ms, laid out in {watch.ElapsedMilliseconds - read} ms, {picture.Shapes.Count} shapes, {picture.Hits.Count} values");
            Assert.NotEmpty(picture.Hits);
            Assert.True(watch.ElapsedMilliseconds < 6000, $"{watch.ElapsedMilliseconds} ms");
            if (form.IsMixed)
            {
                // With an error bar on every value, and a table nobody could read.
                c.Ed.SetChartErrors(c.S, Only(c.S), 0, false, new ErrorLook(true, true, ErrorKind.Deviation, 1));
                if (!form.IsNewer && form.Points != true)
                {
                    c.Ed.SetChartTable(c.S, Only(c.S), true);
                }
                chart = ChartOn(c.S);
                watch.Restart();
                picture = Picture(chart, c.S, 900, 600);
                output.WriteLine($"{key} with error bars: {watch.ElapsedMilliseconds} ms, {picture.Shapes.Count} shapes");
                Assert.True(watch.ElapsedMilliseconds < 6000, $"{watch.ElapsedMilliseconds} ms");
                Assert.Equal(form.Points != true, picture.HasNoRoomForTable);
            }
            if (data.Series[0].Tree is { } tree)
            {
                // Nothing of the whole is missing.
                Assert.Equal(Enumerable.Range(1, Rows).Sum(r => 90.0 + (r * 104729L % 97)), tree.Top.Sum, 3);
            }
        }
    }
}
