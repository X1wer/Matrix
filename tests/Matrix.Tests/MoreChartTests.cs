// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using Matrix.Sheets.Charts;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Xunit;

namespace Matrix.Tests;

/// <summary>Stock charts, funnels, treemaps, sunbursts, boxes and surfaces; error bars, tables below, bars with lines and columns with points. The numbers they are held against are Excel's.</summary>
public partial class MoreChartTests
{
    private static readonly CultureInfo Hu = CultureInfo.GetCultureInfo("hu-HU");

    private const string Prices = "Nap|Forgalom|Nyitó|Max|Min|Záró/h|1200|50|58|47|55/k|900|55|60|52|53/sze|1500|53|57|49|50/cs|700|50|66|50|64/p|1100|64|70|61|69/szo|2100|69|71|58|60";
    private const string Costs = "Csoport|Tétel|Ft/Lakás|Bér|900/Lakás|Áram|150/Lakás|Víz|60/Étel|Bolt|500/Étel|Étterem|150/Autó|Benzin|220/Autó|Szerviz|80/Más|Mozi|45";
    private const string Spread = "Bolt|Ár|Másik/A|12|5/A|15|7/A|11|6/A|18|9/A|14|8/A|13|5/A|40|6/B|22|11/B|25|14/B|21|12/B|30|13/B|26|10/B|24|30/C|9|4/C|10|3";

    /// <summary>Under the cells, so that a page of paper has both.</summary>
    private static readonly DrawingPlace Place = new(new CellPos(18, 0), (0, 0), new CellPos(38, 8), (0, 0), (0, 0), (5_334_000, 3_556_000));

    private static (double W, double H) Measured(string text, TextLook look) => (text.Length * look.Size * 0.5, look.Size * 1.25);

    private static ChartPicture Picture(Chart chart, Sheet sheet, double w = 640, double h = 400) => ChartLayout.Of(chart, ChartData.Of(chart, sheet), w, h, 1, Measured);

    private static Drawing Only(Sheet sheet) => Drawing.Of(sheet).Single(d => d.Kind == DrawingKind.Chart);

    private static Chart ChartOn(Sheet sheet) => Chart.Of(sheet, Only(sheet))!;

    private static (Sheet Sheet, string Cells) Data(Calc c, Sheet sheet, ChartForm form)
    {
        var (text, cells) = form.IsTree ? (Costs, "A1:C9") : form.Kind == ChartKind.Box ? (Spread, "A1:C16") : (Prices, "A1:F7");
        var at = new CellPos(0, 0);
        foreach (var (line, r) in text.Split('/').Select((l, r) => (l, r)))
        {
            foreach (var (value, k) in line.Split('|').Select((v, k) => (v, k)))
            {
                c.Ed.SetInput(sheet, at.Row + r, at.Col + k, value);
            }
        }
        return (sheet, cells);
    }

    private static Drawing Add(Calc c, Sheet sheet, ChartForm form, string? cells = null, string? title = "Próba")
    {
        var (_, usual) = Data(c, sheet, form);
        c.Ed.AddChart(sheet, form, c.Ed.ChartSourceFor(sheet, [Calc.Range(cells ?? usual)]), title, Place);
        return Drawing.Of(sheet)[^1];
    }

    /// <summary>Written, checked against the schema and read again.</summary>
    private static Workbook Again(Workbook book, [System.Runtime.CompilerServices.CallerMemberName] string test = "")
    {
        var saved = XlsxWriter.Write(book);
        PreservationTests.AssertValid(saved, test);
        XlsxWriter.Verify(book, saved);
        return XlsxReader.Read(saved, Hu);
    }

    // ---- Against Excel ----

    /// <summary>The boxes and error bars of all sheets of a sample, from left to right, as Excel has drawn them and as they are here.</summary>
    [Theory]
    [InlineData("box", 33)]
    [InlineData("errors", 60)]
    [InlineData("more", 28)]
    [InlineData("ends", 12)]
    [InlineData("odd", 60)]
    [InlineData("hide", 16)]
    public void BoxesAndErrorBarsReachAsFarAsInExcel(string part, int least)
    {
        var book = ExcelChartTests.Book(part);
        var compared = 0;
        foreach (var sheet in ExcelChartTests.Measured(part).Select(l => l.Split('|')).GroupBy(l => l[0]))
        {
            // Half a point on the paper. On an axis of powers, and where points have bars across as well, nothing can be measured in this way.
            var near = double.Parse(sheet.Single(l => l[1] == "unit")[2], CultureInfo.InvariantCulture) / 2;
            var isArea = sheet.Key.StartsWith("area", StringComparison.Ordinal);
            // Under an area the marks of the axis are one with the bars for whoever measures: only their upper ends count there.
            var lines = sheet.Where(l => l[1] != "unit" && !(isArea && l[3] == "0.0000")).ToList();
            if (lines.Count == 0 || sheet.Key is "log errors" or "points" or "points errors" or "points standard" or "hidden points" or "bubble" or "lying" || ChartOn(book.FindSheet(sheet.Key)!).Groups.All(g => g.Kind != ChartKind.Box && g.Series.All(s => s.Errors.Count == 0)))
            {
                continue;
            }
            var told = Told(ChartOn(book.FindSheet(sheet.Key)!), book.FindSheet(sheet.Key)!);
            Assert.True(lines.Count == told.Count, $"{sheet.Key}: {lines.Count} by Excel, {told.Count} here");
            foreach (var (excel, here) in lines.Zip(told))
            {
                for (var i = 0; i < Math.Min(here.Length, 6); i++)
                {
                    if (excel[i + 2].Length == 0 || double.IsNaN(here[i]) || isArea && i == 0)
                    {
                        continue;
                    }
                    Assert.True(Math.Abs(double.Parse(excel[i + 2], CultureInfo.InvariantCulture) - here[i]) <= near, $"{sheet.Key}: {string.Join(" ", excel)}, here {string.Join(" ", here)}");
                    compared++;
                }
                if (excel.Length > 8)
                {
                    var far = excel[8].Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToList();
                    // Of 1, 2, 3, 4 and 10 Excel leaves the 10 out without a word, as the whisker would end right on the box: here it is drawn.
                    var untold = sheet.Key == "small inclusive" && here[4] == here[2] ? 1 : 0;
                    Assert.True(far.Count + untold == here[^1], $"{sheet.Key}: {string.Join(" ", excel)}, here {string.Join(" ", here)}");
                }
            }
        }
        Assert.True(compared >= least, $"{compared} compared");
    }

    /// <summary>First, middle and third quarter, the ends of the whiskers, the average and how many lie far off; or the ends of an error bar.</summary>
    private static List<double[]> Told(Chart chart, Sheet sheet)
    {
        var data = ChartData.Of(chart, sheet);
        if (chart.Groups[0].Kind == ChartKind.Box)
        {
            var places = data.Series.Max(s => s.Boxes.Count);
            // Where a whisker would end inside the box, Excel draws none: nothing is to be measured there.
            return [.. Enumerable.Range(0, places).SelectMany(i => data.Series.Select(s => s.Boxes[i])).OfType<BoxStats>().Where(b => b.Third > b.First)
                .Select(b => new[] { b.First, b.Middle > b.First && b.Middle < b.Third ? b.Middle : double.NaN, b.Third, b.Low <= b.First && b.High >= b.Third ? b.Low : double.NaN, b.High >= b.Third && b.Low <= b.First ? b.High : double.NaN, b.Mean, b.Far.Count })];
        }
        var count = data.Series.Max(s => s.Values.Count);
        double Under(SeriesData s, int i) => s.Group.Stacking == Stacking.None ? 0 : data.Series.TakeWhile(x => x != s).Sum(x => x.Values[i] ?? 0);
        List<List<double[]>> all = [.. Enumerable.Range(0, count).Select(i => data.Series.SelectMany(s => s.Errors.Where(e => !e.Errors.Across).Select(e => e.At(i) is var (down, up) ? new[] { Under(s, i) + s.Values[i]!.Value - down, Under(s, i) + s.Values[i]!.Value + up } : null)).OfType<double[]>().ToList())];
        // Those on top of each other are one line for whoever measures.
        return [.. all.Where(a => a.Count > 0).SelectMany(a => data.Series[0].Group.Stacking == Stacking.None ? a : [[a.Min(x => x[0]), a.Max(x => x[1])]])];
    }

    /// <summary>Which names belong together, what their numbers add up to, and in which order Excel puts them.</summary>
    [Theory]
    [InlineData("tree", "two", "Home 1110: Rent 900, Power 150, Water 60 | Food 650: Shop 500, Out 150 | Car 300: Petrol 220, Repair 80 | Fun 45: Cinema 45")]
    [InlineData("burst", "three", "A 1760: Home 1110: Rent 900, Power 150, Water 60, Food 650: Shop 500, Out 150 | B 1465: Home 1120: Rent 950, Power 170, Car 300: Petrol 220, Repair 80, Fun 45")]
    [InlineData("tree", "order", "S 35: a 5, b 20, c 10 | L 55: d 50, e 5 | S 1: f 1 | M 30: g 30")]
    [InlineData("burst", "short", "A 10: B 10: C 10 | D 12 | E 8: F 8")]
    [InlineData("more", "same names", "G 15: x 5, x 7, y 3 | H 15: z 15")]
    [InlineData("more", "parent first", "A 16: x 10 | B 5: y 5")]
    [InlineData("more", "parent last", "A 10: x 10 | B 5: y 5")]
    [InlineData("more", "parent between", "A 14: x 10, w 4 | B 5: y 5")]
    [InlineData("more", "blank start", "x 5 | A 9: y 7, z 2")]
    [InlineData("more", "below zero", "A 5: x 5, y 0 | B 4: z 4, w 0, q 0")]
    [InlineData("ends", "no name", "a 5 |  7 | b 3")]
    [InlineData("ends", "hole inside", "A 8: B 8: x 5, y 3 | C 4: z 4")]
    [InlineData("odd", "blank twice around", "A 5 | B 3: x 3 | C 10: y 6")]
    [InlineData("odd", "blank twice", "A 5 | B 3: x 3 | C 10: y 6")]
    [InlineData("ends", "hole names", "A 12: B 5: x 5, D 7: z 4 | E 8: B 6: x 6, C 2: x 2")]
    public void GroupsAreThoseOfExcel(string part, string name, string expected)
    {
        var sheet = ExcelChartTests.Book(part).FindSheet(name)!;
        var tree = ChartData.Of(ChartOn(sheet), sheet).Series[0].Tree!;
        static string Said(ChartBranch b) => $"{b.Name} {b.Sum}" + (b.Parts.Count > 0 ? ": " + string.Join(", ", b.Parts.Select(Said)) : "");
        Assert.Equal(expected, string.Join(" | ", tree.Top.Parts.Select(Said)));
        // Numbered as in Excel: a group, then its parts.
        Assert.Equal(Enumerable.Range(0, tree.All.Count), tree.All.Select(b => b.Number));
        Assert.All(tree.All, b => Assert.All(b.Parts, p => Assert.True(p.Number > b.Number)));
    }

    [Fact]
    public void WhatIsFarIsMoreThanOneAndAHalfTimesTheMiddleHalfAway()
    {
        // Between 10 and 20 lies the middle half; 35 is as far as a whisker can reach.
        double[] values = [.. Enumerable.Repeat(10.0, 10), .. Enumerable.Repeat(20.0, 10), 34.5, 35.5];
        foreach (var inclusive in (bool[])[false, true])
        {
            var b = BoxStats.Of(values, inclusive)!;
            Assert.Equal((10.0, 20.0, 10.0, 34.5, "35.5"), (b.First, b.Third, b.Low, b.High, string.Join(";", b.Far.Select(f => f.ToString(CultureInfo.InvariantCulture)))));
        }
        // What is not shown needs no room on the axis.
        var sheet = ExcelChartTests.Book("box").FindSheet("two")!;
        var chart = ChartOn(sheet);
        double Top() => Picture(ChartOn(sheet), sheet).Shapes.OfType<TextShape>().Select(t => double.TryParse(t.Text, NumberStyles.Any, Hu, out var v) ? v : 0).Max();
        Assert.Equal(45, Top());
        new Editor(sheet.Book).SetChartBox(sheet, Only(sheet), ChartBox.Usual with { Outliers = false });
        Assert.Equal(35, Top());
        Assert.NotNull(chart);
    }

    /// <summary>An axis begins at zero as long as the numbers differ by more than a sixth of the largest one.</summary>
    [Theory]
    [InlineData(83, 100, true)]
    [InlineData(84, 100, false)]
    [InlineData(85, 100, false)]
    [InlineData(-83, -100, true)]
    [InlineData(-85, -100, false)]
    public void AnAxisBeginsAtZeroUnlessTheNumbersAreCloseToEachOther(double near, double far, bool atZero)
    {
        foreach (var kind in (ChartKind[])[ChartKind.Line, ChartKind.Scatter])
        {
            var c = new Calc("hu-HU").Fill("A1", $"x|y/1|{near.ToString(Hu)}/2|{far.ToString(Hu)}/3|{near.ToString(Hu)}");
            c.Ed.AddChart(c.S, new ChartForm(kind), new ChartSource(c.S, [0, 1, 2, 3], [0, 1], 1, 1, false), "", Place);
            var picture = Picture(ChartOn(c.S), c.S);
            var numbers = picture.Shapes.OfType<TextShape>().Where(t => t.Box.Right <= picture.Plot.X && t.Box.Center.Y <= picture.Plot.Bottom + 3).Select(t => double.TryParse(t.Text.Replace('−', '-'), NumberStyles.Any, Hu, out var v) ? v : 1).ToList();
            Assert.Equal(atZero, numbers.Contains(0));
        }
    }

    [Fact]
    public void ColoursOfGroupsAreInheritedAsInExcel()
    {
        var book = ExcelChartTests.Book("paint");
        // The point Excel has painted, and which tiles are yellow then.
        foreach (var (at, names) in ((int, string)[])[(1, "Rent Power Water"), (2, "Rent"), (4, "Water"), (5, "Shop Out"), (12, "Cinema")])
        {
            foreach (var kind in (int[])[117, 120])
            {
                var sheet = book.FindSheet($"p{kind} {at}")!;
                var chart = ChartOn(sheet);
                var tree = ChartData.Of(chart, sheet).Series[0].Tree!;
                var p = Picture(chart, sheet);
                var yellow = p.Hits.Where(h => tree.All[h.Point].Parts.Count == 0 && p.Shapes.Any(s => s.Fill.Value == new Rgb(0xFFFF00) && (s is BoxShape b && b.Box == h.Box || s is SliceShape c && c == h.Slice! with { Fill = c.Fill, Line = c.Line, Width = c.Width, Apart = c.Apart, Dash = c.Dash })));
                Assert.Equal(names, string.Join(" ", yellow.OrderBy(h => h.Point).Select(h => tree.All[h.Point].Name)));
            }
        }
    }

    [Fact]
    public void TilesAreAsLargeAsTheirNumbers()
    {
        var sheet = ExcelChartTests.Book("tree").FindSheet("two")!;
        var chart = ChartOn(sheet);
        var tree = ChartData.Of(chart, sheet).Series[0].Tree!;
        var p = Picture(chart, sheet);
        Assert.Equal(8, p.Hits.Count);
        var unit = p.Hits.Sum(h => h.Box!.Value.W * h.Box.Value.H) / tree.Top.Sum;
        Assert.All(p.Hits, h => Assert.Equal(tree.All[h.Point].Sum, h.Box!.Value.W * h.Box.Value.H / unit, 6));
        for (var i = 0; i < p.Hits.Count; i++)
        {
            Assert.DoesNotContain(p.Hits.Skip(i + 1), h => h.Box!.Value.Grown(-0.01).Overlaps(p.Hits[i].Box!.Value));
        }
        Assert.Equal(("Home › Rent", "900", "43%"), ChartLayout.Words(chart, ChartData.Of(chart, sheet), p.Hits.MinBy(h => h.Point)!) is var w ? (w.Category, w.Value, w.Percent) : default);
        // Around each other the parts share the circle of their group.
        sheet = ExcelChartTests.Book("burst").FindSheet("two")!;
        chart = ChartOn(sheet);
        p = Picture(chart, sheet);
        Assert.Equal(12, p.Hits.Count);
        Assert.Equal(360, p.Hits.Where(h => tree.All[h.Point].Depth == 1).Sum(h => h.Slice!.Sweep), 6);
        Assert.All(p.Hits, h => Assert.Equal(tree.All[h.Point].Sum / tree.Top.Sum * 360, h.Slice!.Sweep, 6));
    }

    /// <summary>One workbook with a chart of every kind, and one for every kind with all others made of it; the installed Excel looks at them (excel/charts.ps1 -Look).</summary>
    [ExcelFact]
    public void ChartsForExcel()
    {
        void Keep(Calc c, string name)
        {
            var file = XlsxWriter.Write(c.Book);
            PreservationTests.AssertValid(file);
            ExcelFiles.Put("charts", name + ".xlsx", file);
        }
        static string Short(string key) => key.Length > 28 ? key[..28] : key;
        var made = new Calc("hu-HU");
        foreach (var form in ChartForm.Offered)
        {
            var sheet = form == ChartForm.Offered[0] ? made.S : made.Ed.AddSheet(made.Book.Sheets.Count, form.Key);
            Add(made, sheet, form);
        }
        Keep(made, "made");
        foreach (var from in ChartForm.Offered)
        {
            var c = new Calc("hu-HU");
            foreach (var to in ChartForm.Offered)
            {
                var sheet = to == ChartForm.Offered[0] ? c.S : c.Ed.AddSheet(c.Book.Sheets.Count, Short(to.Key));
                Add(c, sheet, from);
                try
                {
                    c.Ed.SetChartForm(sheet, Only(sheet), to);
                }
                catch (EditRefusedException)
                {
                    // Of a single line there is no surface.
                }
            }
            Keep(c, "from-" + from.Key);
        }
        var parts = new Calc("hu-HU");
        void Part(string name, ChartForm form, string cells, Action<Sheet, Drawing> change)
        {
            var sheet = parts.Book.Sheets.Count == 1 && parts["A1"].Length == 0 ? parts.S : parts.Ed.AddSheet(parts.Book.Sheets.Count, name);
            Add(parts, sheet, form, cells);
            change(sheet, Only(sheet));
        }
        foreach (var form in ChartForm.Offered.Where(f => f.Kind is ChartKind.Column or ChartKind.Bar or ChartKind.Line or ChartKind.Area or ChartKind.Scatter or ChartKind.Bubble))
        {
            foreach (var kind in form.Kind == ChartKind.Column && form.Stacking == Stacking.None && !form.IsMixed ? Enum.GetValues<ErrorKind>() : [ErrorKind.Percent])
            {
                Part($"e {form.Key} {kind}", form, "A1:F7", (s, d) => parts.Ed.SetChartErrors(s, d, 1, false, kind == ErrorKind.Custom ? new ErrorLook(true, true, kind, 0, s.Name, Calc.Range("E2:E7"), Calc.Range("F2:F7")) : new ErrorLook(true, true, kind, kind == ErrorKind.Percent ? 20 : kind == ErrorKind.Deviation ? 1 : 3)));
            }
        }
        Part("x and y", new ChartForm(ChartKind.Scatter), "C1:D7", (s, d) =>
        {
            parts.Ed.SetChartErrors(s, d, 0, true, new ErrorLook(true, false, ErrorKind.Fixed, 2));
            parts.Ed.SetChartErrors(s, Only(s), 0, false, new ErrorLook(false, true, ErrorKind.Fixed, 4));
        });
        foreach (var form in ChartForm.Offered.Where(f => f.Points != true && f.Kind is ChartKind.Column or ChartKind.Bar or ChartKind.Line or ChartKind.Area or ChartKind.Stock))
        {
            Part($"t {form.Key}", form, "A1:F7", (s, d) => parts.Ed.SetChartTable(s, d, true));
        }
        foreach (var (name, box) in ((string, ChartBox)[])[("inclusive", new ChartBox(true, false, true, false, true)), ("all", new ChartBox(false, true, true, true, true)), ("bare", new ChartBox(false, false, false, false, false))])
        {
            Part("b " + name, new ChartForm(ChartKind.Box), "A1:C16", (s, d) => parts.Ed.SetChartBox(s, d, box));
        }
        foreach (var form in (ChartForm[])[new(ChartKind.Stock), new(ChartKind.Surface), new(ChartKind.Contour), new(ChartKind.Treemap), new(ChartKind.Sunburst), new(ChartKind.Funnel), new(ChartKind.Box)])
        {
            Part("c " + form.Key, form, form.IsTree ? "A1:C9" : form.Kind == ChartKind.Box ? "A1:C16" : "A1:F7", (s, d) =>
            {
                foreach (var point in form.Kind switch { ChartKind.Stock => (int?[])[-1, -2, -3], ChartKind.Surface or ChartKind.Contour => [0, 2], ChartKind.Box => [null], ChartKind.Funnel => [null, 1], _ => [0, 5] })
                {
                    parts.Ed.SetChartColor(s, Only(s), form.Kind == ChartKind.Stock ? 1 : 0, point, new Rgb(point is 0 or -1 ? 0x2E8B57 : point is -3 ? 0x0000FF : 0xC00000));
                }
            });
            Part("l " + form.Key, form, form.IsTree ? "A1:C9" : form.Kind == ChartKind.Box ? "A1:C16" : "A1:F7", (s, d) => parts.Ed.SetChartLabels(s, d, !form.IsTree || form.Kind == ChartKind.Sunburst));
        }
        Part("no names", new ChartForm(ChartKind.Box), "B1:C16", (_, _) => { });
        Part("three prices", new ChartForm(ChartKind.Stock), "D1:F7", (_, _) => { });
        Part("four prices", new ChartForm(ChartKind.Stock), "C1:F7", (_, _) => { });
        Part("own points", new ChartForm(ChartKind.Column, Points: true), "A1:C7", (s, d) => parts.Ed.SetChartSeries(s, d, 1, ChartKind.Scatter, false));
        Part("one level", new ChartForm(ChartKind.Treemap), "B1:C9", (_, _) => { });
        Keep(parts, "parts");
    }
}
