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

/// <summary>Making charts, and changing one property of a chart while everything else in the file stays.</summary>
public class ChartEditTests
{
    private static readonly CultureInfo Hu = CultureInfo.GetCultureInfo("hu-HU");
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly DrawingPlace Place = new(new CellPos(1, 14), (0, 0), new CellPos(19, 22), (100_000, 50_000), (8_000_000, 190_500), (5_000_000, 3_400_000));

    private static (double W, double H) Measured(string text, TextLook look) => (text.Length * look.Size * 0.5, look.Size * 1.25);

    private static ChartPicture Picture(Sheet sheet, Drawing d)
    {
        var chart = Chart.Of(sheet, d)!;
        return ChartLayout.Of(chart, ChartData.Of(chart, sheet), 640, 400, 1, Measured);
    }

    /// <summary>Everything in a picture, written down.</summary>
    private static string Written(ChartPicture p) => string.Join("\n", p.Shapes.Select(s => s switch
    {
        LineShape l => $"line {l.Role} {l.Fill} {l.Line} {l.Width} {string.Join(" ", l.Points)}",
        AreaShape a => $"area {a.Role} {a.Fill} {a.Line} {string.Join(" ", a.Points)}",
        _ => s.ToString(),
    })) + "\n" + string.Join("\n", p.Hits);

    private static Calc Numbered()
    {
        var c = new Calc("hu-HU");
        return c.Fill("A1", Numbers);
    }

    private static ChartSource Source(Calc c, params string[] areas) => c.Ed.ChartSourceFor(c.S, [.. areas.Select(Calc.Range)]);

    private static string Said(ChartSource s) => $"{s.Address} fejléc {s.Top} név {s.Left}{(s.InRows ? " sorokban" : "")}";

    private static Drawing Only(Sheet sheet) => Drawing.Of(sheet).Single(d => d.Kind == DrawingKind.Chart);

    private static XElement Xml(Workbook book, string part = "xl/charts/chart1.xml") => book.Package!.Xml(part)!;

    // ---- Which cells ----

    [Theory]
    // One cell: the list around it, without the sum below it.
    [InlineData("Hónap|Bevétel|Kiadás/január|5|3/február|6|4/Összesen|11|7", "B2", "A1:C3 fejléc 1 név 1")]
    // Selected cells are taken as they are.
    [InlineData("Hónap|Bevétel|Kiadás/január|5|3/február|6|4/Összesen|11|7", "A1:C4", "A1:C4 fejléc 1 név 1")]
    [InlineData("Hónap|Bevétel|Kiadás/január|5|3/február|6|4", "A1:A3 C1:C3", "A1:A3; C1:C3 fejléc 1 név 1")]
    [InlineData("Hónap|Bevétel|Kiadás/január|5|3/február|6|4", "B1:B3", "B1:B3 fejléc 1 név 0")]
    [InlineData("Hónap|Bevétel|Kiadás/január|5|3/február|6|4", "B2:C3", "B2:C3 fejléc 0 név 0")]
    // More columns than rows: the series go across.
    [InlineData("|jan.|febr.|márc.|ápr./Bevétel|5|3|6|7/Kiadás|6|4|2|3", "A1", "A1:E3 fejléc 1 név 1 sorokban")]
    // Years: names at the left, headings at the top; and running numbers.
    [InlineData("Év|Eladás/2023|5/2024|6/2025|7", "A1", "A1:B4 fejléc 1 név 1")]
    [InlineData("Megye|2023|2024/Pest|5|3/Vas|6|4/Zala|1|2", "A1", "A1:C4 fejléc 1 név 1")]
    [InlineData("Sorszám|Név|Pont/1|Anna|5/2|Béla|3/3|Cili|6", "A1", "B1:C4 fejléc 1 név 1")]
    [InlineData("Dátum|Mérés/2026.01.05|5/2026.01.06|6/2026.01.07|4", "B3", "A1:B4 fejléc 1 név 1")]
    // Two columns of texts: the first one names the points; groups written once stay groups.
    [InlineData("Név|Város|Fizetés/Anna|Győr|500/Béla|Pécs|450/Cili|Vác|480", "A1", "A1:A4; C1:C4 fejléc 1 név 1")]
    [InlineData("Negyed|Hó|Bevétel/I.|jan.|5/|febr.|6/|márc.|7/II.|ápr.|4", "A1", "A1:C5 fejléc 1 név 2")]
    // A heading above the whole list, and headings in two rows.
    [InlineData("Családi költségek/Hónap|Bevétel|Kiadás/január|5|3/február|6|4", "A2", "A2:C4 fejléc 1 név 1")]
    [InlineData("|2025|2025|2026/|be|ki|be/január|5|3|7/február|6|4|8/március|6|4|8/április|6|4|8", "B4", "A1:D6 fejléc 2 név 1")]
    // Only numbers, and texts after them that cannot be drawn.
    [InlineData("5/8/3", "A1", "A1:A3 fejléc 0 név 0")]
    [InlineData("Áru|Ár|Megjegyzés/tej|400|friss/vaj|900|/sajt|1200|érlelt", "A1", "A1:B4 fejléc 1 név 1")]
    public void TheProgramFindsOutWhatIsWhat(string cells, string selection, string expected)
    {
        var c = new Calc("hu-HU").Fill("A1", cells);
        Assert.Equal(expected, Said(Source(c, selection.Split(' '))));
    }

    [Fact]
    public void WhatNamesTheWholeListBecomesTheTitle()
    {
        var c = new Calc("hu-HU").Fill("A1", "Családi költségek/Hónap|Bevétel|Kiadás/január|5|3/február|6|4");
        Assert.Equal("Családi költségek", Source(c, "A1").Caption);
        Assert.Equal("", Source(c, "A2:C4").Caption);
    }

    [Fact]
    public void WhereNothingCanBeDrawnTheReasonIsTold()
    {
        var c = new Calc("hu-HU").Fill("A1", "a|b/c|d");
        c.Fill("F1", "1|2|3/4|5|6");
        Assert.Equal("refused.chartEmpty", Assert.Throws<EditRefusedException>(() => Source(c, "A1")).Key);
        Assert.Equal("refused.chartEmpty", Assert.Throws<EditRefusedException>(() => Source(c, "K20")).Key);
        Assert.Equal("refused.chartEmpty", Assert.Throws<EditRefusedException>(() => Source(c, "K20:M30")).Key);
        Assert.Equal("refused.chartAreas", Assert.Throws<EditRefusedException>(() => Source(c, "F1:F2", "G1:G1")).Key);
        var sheet = One(Numbers, Space(Bars(Series(0, 'B')) + Axes())).Book;
        Assert.Equal("F1:H2 fejléc 0 név 0 sorokban", Said(Source(c, "F:H")));
        Assert.NotNull(sheet);
    }

    [Fact]
    public void ATableAndHiddenColumnsAreUnderstood()
    {
        var c = new Calc("hu-HU").Fill("A1", "Hónap|Bevétel|Titok|Kiadás/január|5|1|3/február|6|1|4/március|6|1|4/április|6|1|4");
        var table = c.Ed.MakeTable(c.S, Calc.Range("A1"), true);
        c.Ed.SetTotalsRow(c.S.Book.Tables[0], true);
        c.Ed.HideCols(c.S, 2, 2, true);
        Assert.Equal("A1:B5; D1:D5 fejléc 1 név 1", Said(Source(c, "B3")));
        Assert.NotNull(table);
    }

    [Fact]
    public void TheSeriesLeftOutCanBeTakenBack()
    {
        var c = Numbered();
        var all = Source(c, "A1:D7");
        var one = all.Only([2]);
        Assert.Equal("A1:A7; C1:C7", one.Address);
        Assert.Equal([1, 2, 3, 4, 6, 7, 8, 9], c.Ed.ChartChoices(one).Lines.Except([5]));
        Assert.Equal("Kiadás", one.TitleOf(2));
        Assert.Equal(("C", "3"), (one.PlaceOf(2), one.Turned.PlaceOf(2)));
        Assert.Equal("A1:D7", all.Turned.Address);
        Assert.Equal([1, 2, 3, 4, 5, 6], all.Turned.Lines);
    }

    // ---- New charts ----

    public static TheoryData<int> Forms => [.. Enumerable.Range(0, ChartForm.Offered.Count)];

    /// <summary>Those an existing chart is changed over to; for the newer ones it is made anew.</summary>
    public static TheoryData<int> OlderForms => [.. Enumerable.Range(0, ChartForm.Offered.Count).Where(i => !ChartForm.Offered[i].IsNewer)];

    private static string TooFew(ChartForm form) => form.Kind == ChartKind.Stock ? "refused.chartStock" : form.IsSurface ? "refused.chartSurface" : form.Points == true ? "refused.chartOnePoint" : "refused.chartOneSeries";

    [Theory]
    [MemberData(nameof(Forms))]
    public void AMadeChartLooksTheSameAfterSavingAndOpening(int number)
    {
        var form = ChartForm.Offered[number];
        // Of some kinds only one column is drawn, and one of them has no names.
        ChartSource Drawn(ChartSource s) => form.Kind == ChartKind.Histogram ? new ChartSource(s.Sheet, s.Rows, [s.Lines[0]], s.Top, 0, s.InRows) : form.IsOfOne && form.Kind != ChartKind.Pie ? s.Only([s.Lines[0]]) : s;
        foreach (var (areas, title) in ((string[], string?)[])[(["A1:C7"], "Bevétel és kiadás"), (["A1:B7"], null), (["F1:G7"], ""), (["H1:J7"], "Pontok & <jelek>"), (["N1:P5"], ""), (["A1:A7", "C1:D7"], ""), (["A2:C7"], "")])
        {
            var c = Numbered();
            // Names in two columns, the groups written once.
            c.Fill("N1", "Negyedév|Hó|Bevétel/I. negyedév|jan.|5/|febr.|6/|márc.|7/II. negyedév|ápr.|4");
            var source = Source(c, areas);
            if (source.Lines.Count < form.Least)
            {
                Assert.Equal(TooFew(form), Assert.Throws<EditRefusedException>(() => c.Ed.AddChart(c.S, form, source, title, Place)).Key);
                continue;
            }
            var index = c.Ed.AddChart(c.S, form, source, title, Place);
            var made = Only(c.S);
            Assert.Equal((0, index, DrawingKind.Chart, true), (index, made.Index, made.Kind, made.CanChange));
            Assert.Equal(form, ChartForm.Of(Chart.Of(c.S, made)!));
            var before = Written(Picture(c.S, made));
            Assert.Equal(before, Written(Sketched(c.S, form, source, title)));
            var saved = XlsxWriter.Write(c.Book);
            PreservationTests.AssertValid(saved);
            XlsxWriter.Verify(c.Book, saved);
            var again = XlsxReader.Read(saved, Hu);
            Assert.Empty(again.Notices);
            Assert.Equal(before, Written(Picture(again.Sheets[0], Only(again.Sheets[0]))));
            Assert.False(Picture(again.Sheets[0], Only(again.Sheets[0])).IsEmpty);
            // Its data are understood again as the block of cells they were taken from.
            Assert.Equal(Said(Drawn(source.For(form))), Said(ChartSource.Of(Chart.Of(again.Sheets[0], Only(again.Sheets[0]))!, again.Sheets[0])!));
            // The remembered values are complete, so programs that only draw have them, too.
            var xml = again.Package!.Xml(Only(again.Sheets[0]).ChartPart!)!;
            Assert.All(xml.Descendants().Where(e => e.Name.LocalName is "numCache" or "strCache" or "multiLvlStrCache"), e => Assert.NotEmpty(e.Descendants(C + "pt")));
            c.Book.History.Undo();
            Assert.Empty(Drawing.Of(c.S));
            c.Book.History.Redo();
            Assert.Equal(before, Written(Picture(c.S, Only(c.S))));
        }

        static ChartPicture Sketched(Sheet s, ChartForm f, ChartSource source, string? title)
        {
            var chart = Editor.SketchChart(s, f, source, title);
            return ChartLayout.Of(chart, ChartData.Of(chart, s), 640, 400, 1, Measured);
        }
    }

    [Fact]
    public void ANewChartIsMadeForReading()
    {
        var c = Numbered();
        ChartPicture P(ChartForm form, string? title, params string[] areas)
        {
            var chart = Editor.SketchChart(c.S, form, Source(c, areas), title);
            return ChartLayout.Of(chart, ChartData.Of(chart, c.S), 640, 400, 1, Measured);
        }
        static List<string> Texts(ChartPicture p) => [.. p.Shapes.OfType<TextShape>().Select(t => t.Text)];
        // The only series gives the title, and needs no list of colours.
        var one = P(new ChartForm(ChartKind.Column), null, "A1:B7");
        Assert.Equal(1, Texts(one).Count(t => t == "Bevétel"));
        var two = P(new ChartForm(ChartKind.Column), "", "A1:C7");
        Assert.Contains("Kiadás", Texts(two));
        // Lying bars are read from the top down, with the numbers below.
        var lying = P(new ChartForm(ChartKind.Bar), "", "A1:B7");
        Assert.True(lying.Hits[0].At.Y < lying.Hits[5].At.Y);
        Assert.True(lying.Shapes.OfType<TextShape>().Single(t => t.Text == "0").Box.Y > lying.Plot.Bottom - 1);
        Assert.True(lying.Shapes.OfType<TextShape>().Single(t => t.Text == "január").Box.X < lying.Plot.X);
        // Slices carry their names, so nobody has to tell colours apart.
        var pie = P(new ChartForm(ChartKind.Pie), "", "A1:B7");
        Assert.Contains(Texts(pie), t => t.Contains("június"));
        Assert.Contains(Texts(pie), t => t.Contains('%'));
        // Names below zero do not stand among the bars.
        var negative = P(new ChartForm(ChartKind.Column), "", "A1:A7", "D1:D7");
        Assert.True(negative.Shapes.OfType<TextShape>().Single(t => t.Text == "január").Box.Y > negative.Plot.Bottom - 1);
        // Letters a little larger than those of Excel.
        Assert.All(one.Shapes.OfType<TextShape>(), t => Assert.True(t.Look.Size >= 16));
    }

    [Fact]
    public void AChartCanStandOnASheetWithOtherDrawingsAndPointToAnotherSheet()
    {
        var file = FullSample.Build();
        var book = XlsxReader.Read(file, Hu);
        var ed = new Editor(book);
        var sheet = book.FindSheet("Költségek")!;
        var before = Drawing.Of(sheet).Count;
        var data = book.FindSheet("Adatok")!;
        ed.AddChart(sheet, new ChartForm(ChartKind.Line), ed.ChartSourceFor(data, [Area.Of(1, 1)]), "Próba", Place);
        Assert.Equal(before + 1, Drawing.Of(sheet).Count);
        var saved = XlsxWriter.Write(book);
        PreservationTests.AssertValid(saved);
        var again = XlsxReader.Read(saved, Hu);
        Assert.Equal(before + 1, Drawing.Of(again.FindSheet("Költségek")!).Count);
        ed.RenameSheet(data, "Más név");
        Assert.All(book.Package!.Xml(Drawing.Of(sheet)[^1].ChartPart!)!.Descendants(C + "f"), f => Assert.StartsWith("'Más név'!", f.Value));
        // Rows put in between are drawn, too.
        var count = ChartData.Of(Chart.Of(sheet, Drawing.Of(sheet)[^1])!, sheet).Series[0].Values.Count;
        ed.InsertRows(data, 2, 1);
        Assert.Equal(count + 1, ChartData.Of(Chart.Of(sheet, Drawing.Of(sheet)[^1])!, sheet).Series[0].Values.Count);
        while (book.History.CanUndo)
        {
            book.History.Undo();
        }
        Assert.Equal(before, Drawing.Of(sheet).Count);
        // The cells were written anew; everything else is byte for byte what it was.
        AssertSameParts(file, XlsxWriter.Write(book), "xl/worksheets/sheet1.xml", "xl/worksheets/sheet2.xml");
    }

    private static void AssertSameParts(byte[] before, byte[] after, params string[] except)
    {
        OoxmlPackage a = OoxmlPackage.Read(before), b = OoxmlPackage.Read(after);
        string[] always = ["[Content_Types].xml", "xl/workbook.xml", "xl/_rels/workbook.xml.rels", "xl/sharedStrings.xml", "xl/calcChain.xml", "docProps/core.xml", "docProps/app.xml"];
        List<string> different = [.. a.PartNames.Union(b.PartNames, StringComparer.OrdinalIgnoreCase).Except(always).Except(except).Where(p => !(a.Bytes(p) is { } x && b.Bytes(p) is { } y && x.AsSpan().SequenceEqual(y)))];
        Assert.Empty(different);
    }

    // ---- One property of a chart from another program ----

    private const string Strange = "<c:extLst><c:ext uri=\"{11111111-2222-3333-4444-555555555555}\" xmlns:u=\"urn:unknown\"><u:own a=\"1\"><u:inner>szöveg</u:inner></u:own></c:ext></c:extLst>";

    /// <summary>A chart with something unknown in every place a file may have it, and with looks of its own.</summary>
    private static string Odd()
    {
        var look = "<c:spPr><a:solidFill><a:srgbClr val=\"123456\"><a:alpha val=\"80000\"/></a:srgbClr></a:solidFill><a:ln w=\"12700\"><a:solidFill><a:srgbClr val=\"654321\"/></a:solidFill></a:ln><a:effectLst><a:glow rad=\"63500\"><a:srgbClr val=\"FF0000\"/></a:glow></a:effectLst></c:spPr><c:invertIfNegative val=\"0\"/>";
        var plot = Bars(Series(0, 'B', look + "<c:dPt><c:idx val=\"2\"/><c:invertIfNegative val=\"0\"/><c:bubble3D val=\"0\"/><c:spPr><a:solidFill><a:srgbClr val=\"ABCDEF\"/></a:solidFill></c:spPr></c:dPt>" + Labels("v", "outEnd")
            + "<c:trendline><c:trendlineType val=\"linear\"/><c:dispRSqr val=\"0\"/><c:dispEq val=\"0\"/></c:trendline>", after: Strange) + Series(1, 'C', after: Strange), rest: "") + Axes(scaling: "<c:orientation val=\"minMax\"/><c:max val=\"200\"/>");
        return Space(plot, "Régi cím", root: "<c:style val=\"10\"/>").Replace("<c:legend><c:legendPos val=\"b\"/>", "<c:legend><c:legendPos val=\"b\"/><c:layout><c:manualLayout><c:xMode val=\"edge\"/><c:yMode val=\"edge\"/><c:x val=\"0.1\"/><c:y val=\"0.9\"/></c:manualLayout></c:layout>")
            .Replace("<a:rPr lang=\"hu-HU\"/>", "<a:rPr lang=\"hu-HU\" sz=\"2000\" b=\"0\" i=\"1\"><a:solidFill><a:srgbClr val=\"AA0000\"/></a:solidFill></a:rPr>")
            .Replace("</c:chartSpace>", "<c:printSettings><c:headerFooter/><c:pageMargins b=\"0.75\" l=\"0.7\" r=\"0.7\" t=\"0.75\" header=\"0.3\" footer=\"0.3\"/></c:printSettings>" + Strange + "</c:chartSpace>");
    }

    /// <summary>Without the elements an edit was to change (and without the values remembered beside addresses), nothing differs.</summary>
    private static void AssertOnly(XElement before, XElement after, params string[] changed)
    {
        static XElement Rest(XElement e, string[] names)
        {
            var copy = new XElement(e);
            copy.Descendants().Where(x => names.Contains(x.Name.LocalName)).ToList().ForEach(x => x.Remove());
            return copy;
        }
        Assert.Equal(Rest(before, changed).ToString(), Rest(after, changed).ToString());
        Assert.NotEqual(before.ToString(), after.ToString());
    }

    public static TheoryData<string, string> Changes => new()
    {
        { "title", "title" }, { "notitle", "title,autoTitleDeleted" }, { "legend", "legend" }, { "nolegend", "legend" }, { "color", "ser" }, { "point", "ser" }, { "limits", "scaling" },
        { "axis", "valAx" }, { "labels", "dLbls" }, { "form", "grouping,overlap,dLblPos,scaling,valAx,trendline" }, { "data", "f,order" },
    };

    [Theory]
    [MemberData(nameof(Changes))]
    public void OneChangeLeavesEverythingElseInTheFile(string what, string where)
    {
        var file = Build(Numbers, [("Próba", Odd()), ("Másik", Odd())], Odd());
        PreservationTests.AssertValid(file);
        var book = XlsxReader.Read(file, Hu);
        var ed = new Editor(book);
        var sheet = book.FindSheet("Diagramok")!;
        var d = Drawing.Of(sheet)[0];
        var before = Xml(book);
        void Change()
        {
            switch (what)
            {
                case "title": ed.SetChartTitle(sheet, d, "Új cím"); break;
                case "notitle": ed.SetChartTitle(sheet, d, " "); break;
                case "legend": ed.SetChartLegend(sheet, d, Side.Right); break;
                case "nolegend": ed.SetChartLegend(sheet, d, null); break;
                case "color": ed.SetChartColor(sheet, d, 0, null, new Rgb(0x00AA00)); break;
                case "point": ed.SetChartColor(sheet, d, 0, 1, new Rgb(0x00AA00)); break;
                case "limits": ed.SetChartLimits(sheet, d, "2", 50, null); break;
                case "axis": ed.SetChartAxisTitle(sheet, d, "2", "Ezer forint"); break;
                case "labels": ed.SetChartLabels(sheet, d, false); break;
                case "form": ed.SetChartForm(sheet, d, new ChartForm(ChartKind.Column, Stacking.Stacked)); break;
                case "data": ed.SetChartSource(sheet, d, ed.ChartSourceFor(book.FindSheet("Adatok")!, [Calc.Range("A1:C6")])); break;
            }
        }
        Change();
        AssertOnly(before, Xml(book), where.Split(','));
        Assert.True(Xml(book).Descendants().Count(e => e.Name.LocalName == "own") == before.Descendants().Count(e => e.Name.LocalName == "own"));
        var steps = 0;
        var saved = XlsxWriter.Write(book);
        PreservationTests.AssertValid(saved);
        XlsxWriter.Verify(book, saved);
        AssertSameParts(file, saved, "xl/charts/chart1.xml");
        // The same once more is no change.
        Change();
        while (book.History.CanUndo)
        {
            book.History.Undo();
            steps++;
        }
        Assert.Equal(1, steps);
        Assert.Equal(OoxmlPackage.Read(file).Bytes("xl/charts/chart1.xml"), OoxmlPackage.Read(XlsxWriter.Write(book)).Bytes("xl/charts/chart1.xml"));
        // A chart that has a sheet of its own is changed in the same way.
        (sheet, d) = (book.FindSheet("Nagy diagram")!, Only(book.FindSheet("Nagy diagram")!));
        before = Xml(book, "xl/charts/chart900.xml");
        Change();
        AssertOnly(before, Xml(book, "xl/charts/chart900.xml"), where.Split(','));
    }

    [Fact]
    public void TextsKeepTheirLook()
    {
        var (book, sheet) = One(Numbers, Odd());
        var ed = new Editor(book);
        ed.SetChartTitle(sheet, Only(sheet), "Első sor\nMásodik & <harmadik>");
        var chart = Chart.Of(sheet, Only(sheet))!;
        Assert.Equal("Első sor\nMásodik & <harmadik>", ChartData.Of(chart, sheet).Title);
        Assert.Equal((20.0, false, true, new Rgb(0xAA0000)), (chart.Title!.Font.Size, chart.Title.Font.Bold, chart.Title.Font.Italic, chart.Title.Font.Color));
        // An axis standing upright has its title along it.
        ed.SetChartAxisTitle(sheet, Only(sheet), "2", "Ezer forint");
        ed.SetChartAxisTitle(sheet, Only(sheet), "1", "Hónap");
        var axes = Xml(book).Descendants(C + "title").Where(t => t.Parent!.Name.LocalName.EndsWith("Ax", StringComparison.Ordinal)).ToDictionary(t => t.Parent!.Name.LocalName, t => (string?)t.Descendants().First(e => e.Name.LocalName == "bodyPr").Attribute("rot"));
        Assert.Equal(("-5400000", null), (axes["valAx"], axes["catAx"]));
        // The title of a chart taken from a cell becomes a typed one, with the same look.
        const string FromCell = "<c:title><c:tx><c:strRef><c:f>Adatok!$A$1</c:f></c:strRef></c:tx><c:overlay val=\"0\"/><c:txPr><a:bodyPr/><a:lstStyle/><a:p><a:pPr><a:defRPr sz=\"2400\" b=\"1\"/></a:pPr><a:endParaRPr lang=\"hu-HU\"/></a:p></c:txPr></c:title>";
        (book, sheet) = One(Numbers, Space(Bars(Series(0, 'B')) + Axes()).Replace("<c:chart>", "<c:chart>" + FromCell));
        Assert.Equal("Hónap", ChartData.Of(Chart.Of(sheet, Only(sheet))!, sheet).Title);
        new Editor(book).SetChartTitle(sheet, Only(sheet), "Saját");
        chart = Chart.Of(sheet, Only(sheet))!;
        Assert.Equal(("Saját", 24.0, true), (ChartData.Of(chart, sheet).Title, chart.Title!.Font.Size, chart.Title.Font.Bold));
        PreservationTests.AssertValid(XlsxWriter.Write(book));
    }

    [Theory]
    [MemberData(nameof(OlderForms))]
    public void AnyChartCanTakeAnyForm(int number)
    {
        var form = ChartForm.Offered[number];
        List<(string Name, string Xml)> charts = [.. All.Where(c => c.Name != "Kör a körből"), ("Térbeli", Space(Bars(Series(0, 'B', Accent(1)) + Series(1, 'C')).Replace("barChart", "bar3DChart").Replace("<c:axId val=\"2\"/>", "<c:axId val=\"2\"/><c:axId val=\"0\"/>") + Axes()).Replace("<c:plotArea>", "<c:view3D><c:rotX val=\"15\"/></c:view3D><c:plotArea>")), ("Különös", Odd())];
        var book = XlsxReader.Read(Build(Numbers, charts), Hu);
        var ed = new Editor(book);
        var sheet = book.FindSheet("Diagramok")!;
        var before = Drawing.Of(sheet).Select(d => ChartData.Of(Chart.Of(sheet, d)!, sheet)).ToList();
        for (var i = 0; i < charts.Count; i++)
        {
            var d = Drawing.Of(sheet)[i];
            if (before[i].Series.Count < form.Least)
            {
                Assert.Equal(TooFew(form), Assert.Throws<EditRefusedException>(() => ed.SetChartForm(sheet, d, form)).Key);
                continue;
            }
            var sketch = Editor.SketchChart(sheet, d, form)!;
            ed.SetChartForm(sheet, d, form);
            var chart = Chart.Of(sheet, d)!;
            Assert.Equal(form, ChartForm.Of(chart));
            // Only a chart that stays what it is keeps its depth.
            Assert.Equal(charts[i].Name == "Térbeli" && form == ChartForm.Offered[0], chart.IsFlattened);
            // Of bubbles the second series says how large the ones of the first are.
            Same(before[i], chart, bubbles: form.Kind == ChartKind.Bubble);
            Assert.Equal(Written(ChartLayout.Of(sketch, ChartData.Of(sketch, sheet), 640, 400, 1, Measured)), Written(Picture(sheet, d)));
            if (form.IsRound)
            {
                Assert.Empty(chart.Axes);
                Assert.True(chart.Legend is not null || chart.Groups[0].Series[0].Labels!.Category);
            }
            else
            {
                Assert.True(chart.Axes.Count == (form.IsSurface ? 3 : 2) || form.IsMixed && chart.Axes.Count == 4);
            }
        }
        var saved = XlsxWriter.Write(book);
        PreservationTests.AssertValid(saved);
        XlsxWriter.Verify(book, saved);
        // And back to columns.
        for (var i = 0; i < charts.Count; i++)
        {
            ed.SetChartForm(sheet, Drawing.Of(sheet)[i], ChartForm.Offered[0]);
            Same(before[i], Chart.Of(sheet, Drawing.Of(sheet)[i])!, bubbles: form.Kind == ChartKind.Bubble);
            var p = Picture(sheet, Drawing.Of(sheet)[i]);
            Assert.True(p.Hits[0].At.X < p.Hits[^1].At.X);
            Assert.All(Chart.Of(sheet, Drawing.Of(sheet)[i])!.Axes.Where(a => a.Kind != AxisKind.Value && charts[i].Name.Contains("sugár", StringComparison.OrdinalIgnoreCase)), a => Assert.Null(a.Grid));
        }
        PreservationTests.AssertValid(XlsxWriter.Write(book));

        void Same(ChartData was, Chart chart, bool bubbles)
        {
            var now = ChartData.Of(chart, sheet).Series;
            // Of three the first one says where the bubbles stand.
            var old = bubbles && now.Count < was.Series.Count ? was.Series.Skip(was.Series.Count == 3 ? 1 : 0).Take(now.Count) : was.Series;
            Assert.Equal(old.Select(s => string.Join(";", s.Values)), now.Select(s => string.Join(";", s.Values)));
            Assert.Equal(old.Select(s => s.Name), now.Select(s => s.Name));
        }
    }

    [Fact]
    public void ColoursGoAlongWhenTheKindChanges()
    {
        var (book, sheet) = One(Numbers, Space(Bars(Series(0, 'B', Fill("112233")) + Series(1, 'C')) + Axes()));
        var ed = new Editor(book);
        Chart Now() => Chart.Of(sheet, Only(sheet))!;
        ed.SetChartForm(sheet, Only(sheet), new ChartForm(ChartKind.Line));
        Assert.Equal([new Rgb(0x112233), book.Styles.Colors.Theme(5)], Now().Groups[0].Series.Select(s => s.Look.Line.Color.Value!.Value));
        ed.SetChartForm(sheet, Only(sheet), new ChartForm(ChartKind.Scatter));
        Assert.All(Now().Groups[0].Series, s => Assert.True(s.Look.Line.Color.IsNone));
        Assert.Equal(new Rgb(0x112233), Now().Groups[0].Series[0].Mark!.Look.Fill.Value);
        ed.SetChartForm(sheet, Only(sheet), new ChartForm(ChartKind.Bar, Stacking.Stacked));
        Assert.Equal([new Rgb(0x112233), book.Styles.Colors.Theme(5)], Now().Groups[0].Series.Select(s => s.Look.Fill.Value!.Value));
        // Slices have their own colours.
        ed.SetChartForm(sheet, Only(sheet), new ChartForm(ChartKind.Pie));
        Assert.True(Now().Groups[0].VaryColors && Now().Groups[0].Series.All(s => s.Look.Fill.IsAuto));
    }

    /// <summary>The panel names a colour for every series or slice: it has to be the one in the picture.</summary>
    [Fact]
    public void TheColourToldIsTheOneThatIsDrawn()
    {
        var sheet = XlsxReader.Read(Build(Numbers, [.. All.Where(c => c.Name != "Kör a körből")]), Hu).FindSheet("Diagramok")!;
        var told = 0;
        foreach (var d in Drawing.Of(sheet))
        {
            var chart = Chart.Of(sheet, d)!;
            var picture = Picture(sheet, d);
            var drawn = picture.Shapes.Where(s => s is not TextShape).SelectMany(s => s switch
            {
                LineShape l => (Rgb?[])[l.Line.Value],
                PointShape q => [q.Fill.Value, q.Line.Value],
                BoxShape b => [b.Fill.Value],
                AreaShape r => [r.Fill.Value],
                SliceShape t => [t.Fill.Value],
                _ => [],
            }).ToHashSet();
            var data = ChartData.Of(chart, sheet).Series;
            foreach (var s in data.Where(s => !s.Group.IsRound || s == data[0] || s.Group.Kind == ChartKind.Ring))
            {
                foreach (var i in chart.Varies(s.Group) ? Enumerable.Range(0, s.Values.Count).Where(i => s.Values[i] is > 0).Select(i => (int?)i) : [null])
                {
                    if (chart.ColorOf(s.Group, s.Series, i) is { } color)
                    {
                        told++;
                        Assert.True(drawn.Contains(color), $"{d.Name}: {s.Name} {i} {color}");
                    }
                }
            }
        }
        Assert.True(told > 30, $"{told} colours");
    }

    /// <summary>The labels that are not written took all the room, and the axis became endless.</summary>
    [Fact]
    public void MoneyOnBothSidesOfZeroIsSeenInSmallPictures()
    {
        var c = new Calc("hu-HU").Fill("A1", "Hónap|Bevétel|Megtakarítás/január|120000|40000/február|95000|-10000/március|140000|50000");
        c.Ed.SetStyle(c.S, [Calc.Range("B2:C4")], new StyleChange { Format = "#,##0\\ \"Ft\"" });
        foreach (var form in ChartForm.Offered.Where(f => f.Kind is ChartKind.Column or ChartKind.Bar && !f.IsMixed))
        {
            foreach (var bare in (bool[])[true, false])
            {
                var chart = Editor.SketchChart(c.S, form, Source(c, "A1:C4"), "", bare);
                var p = ChartLayout.Of(chart, ChartData.Of(chart, c.S), 96, 58, 0.55, Measured);
                var longest = p.Hits.Max(h => form.Kind == ChartKind.Bar ? h.Box!.Value.W / p.Plot.W : h.Box!.Value.H / p.Plot.H);
                Assert.True(longest > (bare ? 0.35 : 0.2), $"{form.Key}, {(bare ? "bare" : "whole")}: {longest:0.000} of the plot");
            }
        }
    }

    [Theory]
    [MemberData(nameof(Forms))]
    public void ASmallPictureHasMarksButNoWords(int number)
    {
        var (c, form) = (Numbered(), ChartForm.Offered[number]);
        foreach (var source in (ChartSource[])[Source(c, "A1:D7"), Source(c, "A1:D7").Turned])
        {
            var small = source.Small(2, 3);
            Assert.Equal((2, 3, source.InRows), (small.Lines.Count, small.Points.Count, small.InRows));
            Assert.Equal(source.Names, small.Names);
            Assert.Equal(source.Labels, small.Labels);
            // A kind that needs more than there is is shown with made-up numbers.
            var (chart, home) = small.Lines.Count < form.Least ? Editor.ExampleChart(form) : (Editor.SketchChart(c.S, form, small, "Cím", bare: true), c.S);
            var p = ChartLayout.Of(chart, ChartData.Of(chart, home), 96, 58, 0.55, Measured);
            Assert.Empty(p.Shapes.OfType<TextShape>());
            // Values are counted together in one, and some bubbles have a size below zero.
            Assert.True(p.Hits.Count >= (form.Kind == ChartKind.Histogram ? 1 : form.Kind == ChartKind.Bubble ? 2 : 3));
        }
        c.Ed.AddChart(c.S, form, Source(c, form.Least > 2 ? "A1:D7" : "A1:C7"), "Cím", Place);
        foreach (var other in ChartForm.Offered)
        {
            if (Editor.SketchChart(c.S, Only(c.S), other, bare: true) is not { } chart)
            {
                Assert.True(other.Least > Chart.Of(c.S, Only(c.S))!.Groups.Sum(g => g.Series.Count));
                continue;
            }
            var p = ChartLayout.Of(chart, ChartData.Of(chart, c.S), 96, 58, 0.55, Measured);
            Assert.Empty(p.Shapes.OfType<TextShape>());
            Assert.NotEmpty(p.Hits);
        }
    }

    [Fact]
    public void ColoursOfSeriesPointsAndSlices()
    {
        var (book, sheet) = One(Numbers, Space(Lines(Series(0, 'B', Accent(1, true), after: Straight) + Series(1, 'C', Accent(2, true) + NoMark, after: Straight)) + Axes()));
        var ed = new Editor(book);
        var red = new Rgb(0xDD0000);
        Chart Now() => Chart.Of(sheet, Only(sheet))!;
        ed.SetChartColor(sheet, Only(sheet), 1, null, red);
        Assert.Equal((red, 2.25), (Now().Groups[0].Series[1].Look.Line.Color.Value, Now().Groups[0].Series[1].Look.Line.Width));
        Assert.Equal(book.Styles.Colors.Theme(4), Now().Groups[0].Series[0].Look.Line.Color.Value);
        ed.SetChartColor(sheet, Only(sheet), 1, null, null);
        Assert.True(Now().Groups[0].Series[1].Look.Line.Color.IsAuto);
        // Points without a line are coloured themselves.
        (book, sheet) = One(Numbers, Space(Scatter(Points(0, 'H', 'I', "<c:spPr><a:ln w=\"19050\"><a:noFill/></a:ln></c:spPr>")) + TwoValues()));
        new Editor(book).SetChartColor(sheet, Only(sheet), 0, null, red);
        Assert.True(Now().Groups[0].Series[0].Look.Line.Color.IsNone);
        Assert.Contains(Picture(sheet, Only(sheet)).Shapes.OfType<PointShape>(), p => p.Fill.Value == red);
        PreservationTests.AssertValid(XlsxWriter.Write(book));
        // Slices: in any order, and back to the colour of the program.
        (book, sheet) = One(Numbers, Space(Pie(Series(0, 'B', Labels("cp", "bestFit", "\n")))));
        ed = new Editor(book);
        ed.SetChartColor(sheet, Only(sheet), 0, 3, red);
        ed.SetChartColor(sheet, Only(sheet), 0, 1, new Rgb(0x00DD00));
        ed.SetChartColor(sheet, Only(sheet), 0, 4, new Rgb(0x0000DD));
        Assert.Equal(["1", "3", "4"], Xml(book).Descendants(C + "dPt").Select(p => (string?)p.Element(C + "idx")!.Attribute("val")));
        Assert.Equal(red, Picture(sheet, Only(sheet)).Shapes.OfType<SliceShape>().ElementAt(3).Fill.Value);
        PreservationTests.AssertValid(XlsxWriter.Write(book));
        ed.SetChartColor(sheet, Only(sheet), 0, 3, null);
        Assert.Equal(book.Styles.Colors.Theme(7), Picture(sheet, Only(sheet)).Shapes.OfType<SliceShape>().ElementAt(3).Fill.Value);
    }

    [Fact]
    public void OtherCellsForAChartKeepTheLooksOfTheSeriesThatStay()
    {
        var (book, sheet) = One(Numbers, Space(Bars(Series(0, 'B', Fill("110000")) + Series(1, 'C', Fill("220000") + Labels("v", "outEnd")) + Series(2, 'D', Fill("330000"))) + Axes()));
        var ed = new Editor(book);
        var numbers = book.FindSheet("Adatok")!;
        Chart Now() => Chart.Of(sheet, Only(sheet))!;
        string Looks() => string.Join(" ", Now().Groups[0].Series.Select(s => $"{s.Look.Fill.Value?.Hex ?? "-"}:{ChartSource.AreasOf(s.ValueXml, sheet)!.Value.Areas[0]}"));
        var source = ChartSource.Of(Now(), sheet)!;
        Assert.Equal("A1:D7 fejléc 1 név 1", Said(source));
        // The middle one goes: the others keep their colours.
        ed.SetChartSource(sheet, Only(sheet), source.Only([1, 3]));
        Assert.Equal("110000:B2:B7 330000:D2:D7", Looks());
        // It comes back between them with a colour nobody else has, and with values if the others have them.
        ed.SetChartSource(sheet, Only(sheet), source);
        Assert.Equal($"110000:B2:B7 {book.Styles.Colors.Theme(5).Hex}:C2:C7 330000:D2:D7", Looks());
        ed.SetChartLabels(sheet, Only(sheet), true);
        ed.SetChartSource(sheet, Only(sheet), ed.ChartChoices(source).Only([1, 2, 3, 4]));
        Assert.All(Now().Groups[0].Series, s => Assert.True(s.Labels!.Value));
        PreservationTests.AssertValid(XlsxWriter.Write(book));
        // Other rows, and the other direction.
        ed.SetChartSource(sheet, Only(sheet), ed.ChartSourceFor(numbers, [Calc.Range("A1:C4")]));
        Assert.Equal($"110000:B2:B4 {book.Styles.Colors.Theme(5).Hex}:C2:C4", Looks());
        ed.SetChartSource(sheet, Only(sheet), ed.ChartSourceFor(numbers, [Calc.Range("A1:C4")]).Turned);
        Assert.Equal(["január", "február", "március"], ChartData.Of(Now(), sheet).Series.Select(s => s.Name));
        Assert.Equal(["Bevétel", "Kiadás"], ChartData.Of(Now(), sheet).Series[0].Categories.Values.Select(v => v.Text));
        PreservationTests.AssertValid(XlsxWriter.Write(book));
        // Points in both directions: the first column of numbers is the one across.
        ed.SetChartForm(sheet, Only(sheet), new ChartForm(ChartKind.Scatter));
        ed.SetChartSource(sheet, Only(sheet), ed.ChartSourceFor(numbers, [Calc.Range("H1:J7")]));
        Assert.Equal([1, 2, 3, 4.5, 5, 7], ChartData.Of(Now(), sheet).Series[0].X);
        Assert.Equal(2, ChartData.Of(Now(), sheet).Series.Count);
        PreservationTests.AssertValid(XlsxWriter.Write(book));
    }

    [Fact]
    public void AChartWithTwoAxesLosesTheSecondWithItsLastSeries()
    {
        var (book, sheet) = One(Numbers, All.Single(c => c.Name == "Másodlagos tengely").Xml);
        var ed = new Editor(book);
        var source = ChartSource.Of(Chart.Of(sheet, Only(sheet))!, sheet)!;
        Assert.Equal("A1:B7; E1:E7", source.Address);
        Assert.Equal(new ChartForm(ChartKind.Column, Lines: true), ChartForm.Of(Chart.Of(sheet, Only(sheet))!));
        ed.SetChartSource(sheet, Only(sheet), source.Only([4]));
        var chart = Chart.Of(sheet, Only(sheet))!;
        Assert.Equal((ChartKind.Line, 2), (Assert.Single(chart.Groups).Kind, chart.Axes.Count));
        PreservationTests.AssertValid(XlsxWriter.Write(book));
    }

    [Fact]
    public void AxesOfDatesTakeNoNames()
    {
        var (book, sheet) = One(Numbers, All.Single(c => c.Name == "Sima vonal dátumokkal").Xml);
        var ed = new Editor(book);
        ed.SetChartSource(sheet, Only(sheet), ed.ChartSourceFor(book.FindSheet("Adatok")!, [Calc.Range("A1:B7")]));
        var chart = Chart.Of(sheet, Only(sheet))!;
        Assert.Equal(AxisKind.Category, chart.Axes[0].Kind);
        Assert.Contains("január", Picture(sheet, Only(sheet)).Shapes.OfType<TextShape>().Select(t => t.Text));
        PreservationTests.AssertValid(XlsxWriter.Write(book));
    }

    [Fact]
    public void SomeChartsAreNotAPlainBlockOfCells()
    {
        static ChartSource? Of(string series) => One(Numbers, Space(Bars(series) + Axes())) is var (_, sheet) ? ChartSource.Of(Chart.Of(sheet, Only(sheet))!, sheet) : null;
        Assert.Equal("A1:C7", Of(Series(0, 'B') + Series(1, 'C'))!.Address);
        Assert.Null(Of(Series(0, 'B') + Series(1, 'C', last: 5)));
        Assert.Null(Of(Series(0, 'B').Replace("Adatok!$B$2:$B$7", "OFFSET(Adatok!$B$1,1,0,3,1)")));
        Assert.Null(Of(Series(0, 'B').Replace("Adatok!$B$1<", "Adatok!$C$1<")));
        Assert.Null(Of(Series(0, 'B').Replace("Adatok!$B$2:$B$7", "[1]Adatok!$B$2:$B$7")));
        Assert.Null(Of(Series(0, 'B', cat: Dates) + Series(1, 'C')));
        // Any of them can be given other cells all the same.
        var (book, sheet) = One(Numbers, Space(Bars(Series(0, 'B', Fill("110000")) + Series(1, 'C', Fill("220000"), last: 5)) + Axes()));
        var ed = new Editor(book);
        ed.SetChartSource(sheet, Only(sheet), ed.ChartSourceFor(book.FindSheet("Adatok")!, [Calc.Range("A1:C6")]));
        Assert.Equal("A1:C6", ChartSource.Of(Chart.Of(sheet, Only(sheet))!, sheet)!.Address);
        Assert.Equal([new Rgb(0x110000), new Rgb(0x220000)], Chart.Of(sheet, Only(sheet))!.Groups[0].Series.Select(s => s.Look.Fill.Value!.Value));
    }

    [Fact]
    public void ValuesAndTheListOfColours()
    {
        var (book, sheet) = One(Numbers, Space(Pie(Series(0, 'B')), legend: ""));
        var ed = new Editor(book);
        Chart Now() => Chart.Of(sheet, Only(sheet))!;
        // Slices without a list get their names beside them.
        ed.SetChartLabels(sheet, Only(sheet), true);
        Assert.True(Now().Groups[0].Series[0].Labels is { Percent: true, Category: true, Value: false });
        ed.SetChartLabels(sheet, Only(sheet), false);
        Assert.Equal((null, Side.Right), (Now().Groups[0].Series[0].Labels, Now().Legend?.Side));
        ed.SetChartLabels(sheet, Only(sheet), true);
        Assert.True(Now().Groups[0].Series[0].Labels is { Percent: true, Category: false });
        ed.SetChartLegend(sheet, Only(sheet), null);
        Assert.True(Now().Groups[0].Series[0].Labels is { Percent: true, Category: true });
        PreservationTests.AssertValid(XlsxWriter.Write(book));
        // Elsewhere the value itself is written.
        ed.SetChartForm(sheet, Only(sheet), new ChartForm(ChartKind.Column));
        Assert.True(Now().Groups[0].Series[0].Labels is { Percent: false, Value: true });
        foreach (var side in Enum.GetValues<Side>())
        {
            ed.SetChartLegend(sheet, Only(sheet), side);
            Assert.Equal(side, Now().Legend!.Side);
        }
        PreservationTests.AssertValid(XlsxWriter.Write(book));
    }

    /// <summary>A series that comes later is labelled like the ones that are there.</summary>
    [Theory]
    [InlineData("v", true, false)]
    [InlineData("vc", true, true)]
    [InlineData("", false, false)]
    public void ALaterSeriesIsLabelledLikeTheOthers(string shows, bool value, bool category)
    {
        var (book, sheet) = One(Numbers, Space(Bars(Series(0, 'B', shows.Length > 0 ? Labels(shows) : "")) + Axes()));
        var ed = new Editor(book);
        var numbers = book.FindSheet("Adatok")!;
        ed.SetChartSource(sheet, Only(sheet), ed.ChartSourceFor(numbers, [Calc.Range("A1:C7")]));
        var labels = Chart.Of(sheet, Only(sheet))!.Groups[0].Series.Select(s => (s.Labels?.Value ?? false, s.Labels?.Category ?? false)).ToList();
        Assert.Equal([(value, category), (value, category)], labels);
        PreservationTests.AssertValid(XlsxWriter.Write(book));
    }

    [Fact]
    public void LimitsOfAnAxis()
    {
        var (book, sheet) = One(Numbers, All.Single(c => c.Name == "Logaritmikus").Xml);
        var ed = new Editor(book);
        Assert.Equal("refused.chartLimits", Assert.Throws<EditRefusedException>(() => ed.SetChartLimits(sheet, Only(sheet), "2", 5, 5)).Key);
        Assert.Equal("refused.chartLog", Assert.Throws<EditRefusedException>(() => ed.SetChartLimits(sheet, Only(sheet), "2", 0, null)).Key);
        ed.SetChartLimits(sheet, Only(sheet), "2", 1, 10000);
        Assert.Equal("logBase orientation max min", string.Join(" ", Xml(book).Descendants(C + "valAx").Single().Element(C + "scaling")!.Elements().Select(e => e.Name.LocalName)));
        PreservationTests.AssertValid(XlsxWriter.Write(book));
        ed.SetChartLimits(sheet, Only(sheet), "2", null, null);
        Assert.Equal((null, null), (Chart.Of(sheet, Only(sheet))!.Axes[1].Min, Chart.Of(sheet, Only(sheet))!.Axes[1].Max));
    }

    [Fact]
    public void WhatCannotBeChangedIsRefused()
    {
        var file = Build();
        var book = XlsxReader.Read(file, Hu);
        var ed = new Editor(book);
        var sheet = book.FindSheet("Diagramok")!;
        var bubble = Drawing.Of(sheet).Single(d => d.Name == "Kör a körből");
        Assert.Equal("refused.chartKind", Assert.Throws<EditRefusedException>(() => ed.SetChartTitle(sheet, bubble, "x")).Key);
        Assert.Null(Editor.SketchChart(sheet, bubble, ChartForm.Offered[0]));
        var c = new Calc("hu-HU").Fill("A1", "a|1/b|2");
        c.Book.History.Run("x", () => c.Book.SetXml(c.S, "sheetProtection", new XElement(Sheet.Ns + "sheetProtection", new XAttribute("sheet", 1), new XAttribute("objects", 1))));
        Assert.Equal("refused.protected", Assert.Throws<EditRefusedException>(() => c.Ed.AddChart(c.S, ChartForm.Offered[0], Source(c, "A1"), "", Place)).Key);
        Assert.Null(c.Book.Package);
        var many = new Calc("hu-HU");
        for (var i = 0; i < 300; i++)
        {
            many.Ed.SetInput(many.S, i, 0, "1");
            many.Ed.SetInput(many.S, i, 1, "2");
        }
        Assert.Equal("refused.chartSeries", Assert.Throws<EditRefusedException>(() => many.Ed.AddChart(many.S, ChartForm.Offered[0], Source(many, "A1").Turned, "", Place)).Key);
    }
}
