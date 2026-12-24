// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Sheets.Charts;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Xunit;

namespace Matrix.Tests;

/// <summary>The small charts in cells: what the file says about them, and what is drawn.</summary>
public class SparklineTests
{
    private const string X14 = "http://schemas.microsoft.com/office/spreadsheetml/2009/9/main";
    private const string Xm = "http://schemas.microsoft.com/office/excel/2006/main";

    /// <summary>A workbook with small charts of every kind, for the window test.</summary>
    internal static byte[] Sample()
    {
        var c = new Calc("hu-HU").Fill("A1", "Áru|jan.|febr.|márc.|ápr.|máj.|jún.|Változás|Eladás|Nyereség"
            + "/Kenyér|120|135|128|150|162|171/Tej|90|84|-12|60|72|95/Vaj|40|-22|31|-8|25|38/Sajt|66|70|64|82|79|88");
        string Of(int row) => $"Munka1!B{row}:G{row}";
        (string, string)[] At(char col) => [.. Enumerable.Range(2, 4).Select(r => (Of(r), $"{col}{r}"))];
        Read(c, Group("displayEmptyCellsAs=\"gap\" high=\"1\" low=\"1\" last=\"1\" lineWeight=\"1.5\"", "<x14:colorSeries theme=\"4\"/><x14:colorLast theme=\"4\"/><x14:colorHigh rgb=\"FF00A050\"/><x14:colorLow rgb=\"FFD00000\"/>", At('H'))
            + Group("type=\"column\" negative=\"1\" displayXAxis=\"1\"", "<x14:colorSeries theme=\"5\"/><x14:colorNegative rgb=\"FFD00000\"/><x14:colorAxis rgb=\"FF000000\"/>", At('I'))
            + Group("type=\"stacked\" negative=\"1\"", "<x14:colorSeries rgb=\"FF00A050\"/><x14:colorNegative rgb=\"FFD00000\"/>", At('J')));
        return XlsxWriter.Write(c.Book);
    }

    private static SheetSparks Read(Calc c, string groups)
    {
        var ext = XElement.Parse($"<extLst xmlns=\"{Sheet.Ns}\"><ext uri=\"{{05C60535-1F16-4fd2-B633-F4F36F0B64E0}}\" xmlns:x14=\"{X14}\"><x14:sparklineGroups xmlns:xm=\"{Xm}\">{groups}</x14:sparklineGroups></ext></extLst>");
        c.Book.History.Run("x", () => c.Book.SetXml(c.S, "extLst", ext));
        return c.S.Sparks;
    }

    private static string Group(string attributes, string colors, params (string From, string At)[] sparks) =>
        $"<x14:sparklineGroup {attributes}>{colors}<x14:sparklines>{string.Concat(sparks.Select(s => $"<x14:sparkline><xm:f>{s.From}</xm:f><xm:sqref>{s.At}</xm:sqref></x14:sparkline>"))}</x14:sparklines></x14:sparklineGroup>";

    private static IReadOnlyList<ChartShape> Draw(SheetSparks sparks, string at, double w = 106, double h = 26)
    {
        var p = Calc.At(at);
        var spark = sparks.At(p.Row, p.Col)!;
        return SparkPicture.Of(spark.Group, sparks.ValuesOf(spark)!, w, h, 1);
    }

    [Fact]
    public void AllPropertiesAreRead()
    {
        var c = new Calc("hu-HU").Fill("A1", "1|2|3");
        var sparks = Read(c, Group("type=\"column\" manualMax=\"9.5\" manualMin=\"-2\" lineWeight=\"2.25\" dateAxis=\"1\" displayEmptyCellsAs=\"span\" markers=\"1\" high=\"1\" low=\"1\" first=\"1\" last=\"1\" negative=\"1\" displayXAxis=\"1\" displayHidden=\"1\" minAxisType=\"custom\" maxAxisType=\"group\" rightToLeft=\"1\"",
            "<x14:colorSeries theme=\"5\"/><x14:colorNegative rgb=\"FF000001\"/><x14:colorAxis rgb=\"FF000002\"/><x14:colorMarkers rgb=\"FF000003\"/><x14:colorFirst rgb=\"FF000004\"/><x14:colorLast rgb=\"FF000005\"/><x14:colorHigh rgb=\"FF000006\"/><x14:colorLow rgb=\"FF000007\"/><xm:f>Munka1!A5:C5</xm:f>", ("Munka1!A1:C1", "E1"), ("Munka1!A2:C2", "E2:F3"))
            + Group("", "", ("Munka1!A1:C1", "G1")));
        Assert.Equal(3, sparks.All.Count);
        var g = sparks.At(0, 4)!.Group;
        Assert.Equal((SparkKind.Column, c.Book.Styles.Colors.Theme(5), 2.25, Missing.Span, true, true), (g.Kind, g.Color, g.Weight, g.Missing, g.WithHidden, g.RightToLeft));
        Assert.Equal([1, 2, 3, 4, 5, 6, 7], ((Rgb?[])[g.Negative, g.Axis, g.Markers, g.First, g.Last, g.High, g.Low]).Select(x => x!.Value.Value));
        Assert.Equal((SparkEnd.Given, -2, SparkEnd.Group, "Munka1!A5:C5"), (g.Min, g.GivenMin, g.Max, g.Dates));
        // Merged cells: it stands in the first one.
        Assert.Same(g, sparks.At(1, 4)!.Group);
        Assert.Null(sparks.At(2, 5));
        // Without anything said: a thin line in the first colour of the theme.
        Assert.Equal(new SparkGroup(SparkKind.Line) { Color = c.Book.Styles.Colors.Theme(4) }, sparks.At(0, 6)!.Group);
        Assert.True(new Calc().S.Sparks.IsEmpty);
    }

    [Fact]
    public void ALineGoesThroughItsValuesAndFollowsThem()
    {
        var c = new Calc("hu-HU").Fill("A1", "1|5|3");
        var sparks = Read(c, Group("displayEmptyCellsAs=\"gap\" high=\"1\"", "<x14:colorSeries rgb=\"FF112233\"/><x14:colorHigh rgb=\"FFFF0000\"/>", ("Munka1!A1:C1", "E1")));
        var line = Assert.Single(Draw(sparks, "E1").OfType<LineShape>());
        Assert.Equal(new Rgb(0x112233), line.Line.Value);
        Assert.Equal(1, line.Width);
        Assert.Equal(3, line.Points.Count);
        Assert.True(line.Points[1].Y < line.Points[2].Y && line.Points[2].Y < line.Points[0].Y);
        Assert.Equal(line.Points[1].X - line.Points[0].X, line.Points[2].X - line.Points[1].X, 6);
        var dot = Assert.Single(Draw(sparks, "E1").OfType<PointShape>());
        Assert.Equal((line.Points[1], new Rgb(0xFF0000)), (dot.Center, dot.Fill.Value!.Value));
        // Nothing sticks out of the cell.
        Assert.All(line.Points, p => Assert.True(p.X is > 0 and < 106 && p.Y is > 0 and < 26));
        c.Ed.SetInput(c.S, 0, 0, "9");
        Assert.True(Draw(sparks, "E1").OfType<LineShape>().Single().Points[0].Y < line.Points[0].Y);
        // The same after saving and opening.
        var again = XlsxReader.Read(XlsxWriter.Write(c.Book), CultureInfo.GetCultureInfo("hu-HU"));
        Assert.Empty(again.Notices);
        Assert.Equal(Draw(c.S.Sparks, "E1").Select(s => s.ToString()!.Length), Draw(again.Sheets[0].Sparks, "E1").Select(s => s.ToString()!.Length));
    }

    [Theory]
    [InlineData("gap", 2, 0)]
    [InlineData("span", 1, 0)]
    [InlineData("zero", 1, 0)]
    public void EmptyCells(string how, int lines, int dots)
    {
        var c = new Calc("hu-HU").Fill("A1", "4|5||6|7");
        var shapes = Draw(Read(c, Group($"displayEmptyCellsAs=\"{how}\"", "", ("Munka1!A1:E1", "G1"))), "G1");
        Assert.Equal((lines, dots), (shapes.OfType<LineShape>().Count(), shapes.OfType<PointShape>().Count()));
        Assert.Equal(how == "zero" ? 5 : 4, shapes.OfType<LineShape>().Sum(l => l.Points.Count));
    }

    [Fact]
    public void AValueAloneIsADot()
    {
        var c = new Calc("hu-HU").Fill("A1", "4||6|7");
        c.Fill("A2", "5");
        var sparks = Read(c, Group("displayEmptyCellsAs=\"gap\"", "", ("Munka1!A1:D1", "G1"), ("Munka1!A2:D2", "G2"), ("Munka1!A3:D3", "G3")));
        Assert.Single(Draw(sparks, "G1").OfType<PointShape>());
        Assert.Single(Draw(sparks, "G2").OfType<PointShape>());
        Assert.Null(sparks.ValuesOf(sparks.At(2, 6)!));
        c.Ed.SetInput(c.S, 2, 1, "=1/0");
        Assert.Null(sparks.ValuesOf(sparks.At(2, 6)!));
    }

    [Fact]
    public void ColumnsStandOnZero()
    {
        var c = new Calc("hu-HU").Fill("A1", "4|-2|0|8");
        var sparks = Read(c, Group("type=\"column\" negative=\"1\" displayXAxis=\"1\"", "<x14:colorSeries rgb=\"FF0000FF\"/><x14:colorNegative rgb=\"FFFF0000\"/><x14:colorAxis rgb=\"FF000000\"/>", ("Munka1!A1:D1", "G1")));
        var shapes = Draw(sparks, "G1");
        var bars = shapes.OfType<BoxShape>().ToList();
        var axis = Assert.Single(shapes.OfType<LineShape>());
        Assert.Equal(3, bars.Count);
        Assert.Equal(bars[0].Box.Bottom, axis.Points[0].Y, 6);
        Assert.Equal(bars[1].Box.Y, axis.Points[0].Y, 6);
        Assert.Equal(bars[2].Box.H, 2 * bars[0].Box.H, 6);
        Assert.Equal([0x0000FF, 0xFF0000, 0x0000FF], bars.Select(b => b.Fill.Value!.Value.Value));
        // All above zero: the smallest is the end of the scale, but it is still seen.
        c.Fill("A2", "10|11|12");
        c.Fill("A3", "-10|-11|-12");
        c.Fill("A4", "5|5|5");
        sparks = Read(c, Group("type=\"column\"", "", ("Munka1!A2:C2", "G2"), ("Munka1!A3:C3", "G3"), ("Munka1!A4:C4", "G4")));
        bars = [.. Draw(sparks, "G2").OfType<BoxShape>()];
        Assert.True(bars[0].Box.H is > 0.5 and < 5 && bars[2].Box.H > 18);
        Assert.All(bars, b => Assert.Equal(bars[0].Box.Bottom, b.Box.Bottom, 6));
        bars = [.. Draw(sparks, "G3").OfType<BoxShape>()];
        Assert.True(bars[0].Box.H < bars[2].Box.H);
        Assert.All(bars, b => Assert.Equal(bars[0].Box.Y, b.Box.Y, 6));
        Assert.All(Draw(sparks, "G4").OfType<BoxShape>(), b => Assert.True(b.Box.H > 18));
    }

    [Fact]
    public void GainsAndLossesAreAllOfOneSize()
    {
        var c = new Calc("hu-HU").Fill("A1", "4|-2|0|800");
        var bars = Draw(Read(c, Group("type=\"stacked\" negative=\"1\"", "<x14:colorNegative rgb=\"FFFF0000\"/>", ("Munka1!A1:D1", "G1"))), "G1").OfType<BoxShape>().ToList();
        Assert.Equal(3, bars.Count);
        Assert.All(bars, b => Assert.Equal(bars[0].Box.H, b.Box.H, 6));
        Assert.True(bars[0].Box.Bottom <= bars[1].Box.Y);
        Assert.Equal(new Rgb(0xFF0000), bars[1].Fill.Value);
    }

    [Fact]
    public void ScalesOfTheirOwnOfTheGroupOrGiven()
    {
        var c = new Calc("hu-HU").Fill("A1", "1|2/10|20");
        (double, double) Ends(string attributes, string at)
        {
            var sparks = Read(c, Group(attributes, "", ("Munka1!A1:B1", "G1"), ("Munka1!A2:B2", "G2")));
            var p = Calc.At(at);
            var v = sparks.ValuesOf(sparks.At(p.Row, p.Col)!)!;
            return (v.Min, v.Max);
        }
        Assert.Equal((1, 2), Ends("", "G1"));
        Assert.Equal((1, 20), Ends("minAxisType=\"group\" maxAxisType=\"group\"", "G1"));
        Assert.Equal((10, 20), Ends("maxAxisType=\"group\"", "G2"));
        Assert.Equal((0, 50), Ends("minAxisType=\"custom\" manualMin=\"0\" maxAxisType=\"custom\" manualMax=\"50\"", "G2"));
        // Ends the wrong way round must not stop the drawing.
        Assert.NotEmpty(Draw(Read(c, Group("minAxisType=\"custom\" manualMin=\"90\"", "", ("Munka1!A1:B1", "G1"))), "G1"));
        Assert.NotEmpty(Draw(Read(c, Group("type=\"column\" minAxisType=\"custom\" manualMin=\"90\"", "", ("Munka1!A1:B1", "G1"))), "G1"));
    }

    [Fact]
    public void DatesHiddenColumnsAndTheOtherDirection()
    {
        var c = new Calc("hu-HU").Fill("A1", "1|2|3/2026.01.01|2026.01.02|2026.01.11");
        List<Spot> Points(string attributes, string more = "") => [.. Draw(Read(c, Group(attributes, more, ("Munka1!A1:C1", "G1"))), "G1").OfType<LineShape>().Single().Points];
        var even = Points("");
        var dated = Points("dateAxis=\"1\"", "<xm:f>Munka1!A2:C2</xm:f>");
        Assert.True(dated[1].X < even[1].X);
        Assert.Equal((even[0].X, even[2].X), (dated[0].X, dated[2].X));
        var back = Points("rightToLeft=\"1\"");
        Assert.True(back[0].X > back[2].X && back[0].Y > back[2].Y);
        c.Ed.HideCols(c.S, 1, 1, true);
        Assert.Equal(2, Points("").Count);
        Assert.Equal(3, Points("displayHidden=\"1\"").Count);
    }

    [Fact]
    public void TheyFollowInsertedRows()
    {
        var book = XlsxReader.Read(FullSample.Build(), CultureInfo.GetCultureInfo("hu-HU"));
        var sheet = book.FindSheet("Költségek")!;
        var before = sheet.Sparks.All.Single();
        var values = sheet.Sparks.ValuesOf(before)!.Values.ToList();
        new Matrix.Sheets.Editing.Editor(book).InsertRows(sheet, 1, 2);
        var after = sheet.Sparks.All.Single();
        Assert.Equal((before.At.Row + 2, before.At.Col), (after.At.Row, after.At.Col));
        Assert.Equal(values, sheet.Sparks.ValuesOf(after)!.Values);
    }
}
