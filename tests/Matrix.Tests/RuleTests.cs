// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;
using Xunit;

namespace Matrix.Tests;

/// <summary>Colouring by rules ("conditional formatting"). The expected results were worked out by hand.</summary>
public class RuleTests
{
    // The looks the rules below refer to: dxfId 0…3.
    private const int Red = 0xFF0000, Green = 0x00FF00;

    private static Calc New()
    {
        var c = new Calc("hu-HU");
        Assert.Equal(0, c.Book.Styles.AddLook(new StyleChange { Fill = Red }));
        Assert.Equal(1, c.Book.Styles.AddLook(new StyleChange { Fill = Green, Bold = true }));
        Assert.Equal(2, c.Book.Styles.AddLook(new StyleChange { Italic = true, Color = 0x0000FF }));
        Assert.Equal(3, c.Book.Styles.AddLook(new StyleChange { Format = "0.0", Bottom = new Edge(LineStyle.Thin, null) }));
        return c;
    }

    /// <summary>Numbers, a text, an empty cell, a logical value and an error in A1:A10.</summary>
    private static Calc Mixed() => New().Fill("A1", "5/3/8/8/-2/alma//IGAZ/#HIÁNYZIK/10");

    /// <summary>Puts rules into the sheet as a file would have them; "x14:" ones go among the extensions.</summary>
    private static void Rules(Calc c, params (string Area, string Rule)[] rules)
    {
        const string Names = "xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:x14=\"http://schemas.microsoft.com/office/spreadsheetml/2009/9/main\" xmlns:xm=\"http://schemas.microsoft.com/office/excel/2006/main\"";
        var xml = new XElement(c.S.Xml);
        xml.Elements().Where(e => e.Name.LocalName is "conditionalFormatting" or "extLst").Remove();
        var newer = "";
        foreach (var (area, rule) in rules)
        {
            if (rule.StartsWith("<x14:", StringComparison.Ordinal))
            {
                newer += $"<x14:conditionalFormatting>{rule}<xm:sqref>{area}</xm:sqref></x14:conditionalFormatting>";
            }
            else
            {
                Sheet.Insert(xml, XElement.Parse($"<conditionalFormatting {Names} sqref=\"{area}\">{rule}</conditionalFormatting>"));
            }
        }
        if (newer.Length > 0)
        {
            Sheet.Insert(xml, XElement.Parse($"<extLst {Names}><ext uri=\"{{78C0D931-6437-407d-A8EE-F0AAD7539E65}}\"><x14:conditionalFormattings>{newer}</x14:conditionalFormattings></ext></extLst>"));
        }
        c.Book.History.Run("rules", () => c.Book.SetXml(c.S, xml), null);
    }

    private static CellLook? Look(Calc c, string cell, Sheet? s = null)
    {
        var (row, col) = Calc.At(cell);
        return (s ?? c.S).Rules.At(row, col);
    }

    /// <summary>The cells of an area that some rule changes.</summary>
    private static string Marked(Calc c, string area, Sheet? s = null)
    {
        var a = Calc.Range(area);
        return string.Join(' ', from r in Enumerable.Range(a.Row1, a.Rows) from k in Enumerable.Range(a.Col1, a.Cols) where (s ?? c.S).Rules.At(r, k) is not null select A1.Cell(r, k));
    }

    private static string Fill(Calc c, string cell) => Look(c, cell)?.Style.Fill?.Hex ?? "";

    private static string Areas(Calc c, Sheet? s = null) => string.Join(" | ", (s ?? c.S).Rules.All.Select(r => string.Join(' ', r.Areas)));

    // ---- Each kind ----

    [Theory]
    // As in Excel: every text is larger than every number, logical values are larger still, and an empty cell counts as 0.
    [InlineData("greaterThan", "5", null, "A3 A4 A6 A8 A10")]
    [InlineData("greaterThanOrEqual", "5", null, "A1 A3 A4 A6 A8 A10")]
    [InlineData("lessThan", "5", null, "A2 A5 A7")]
    [InlineData("lessThanOrEqual", "3", null, "A2 A5 A7")]
    [InlineData("equal", "8", null, "A3 A4")]
    [InlineData("equal", "0", null, "A7")]
    [InlineData("equal", "\"ALMA\"", null, "A6")]
    [InlineData("equal", "2*4", null, "A3 A4")]
    [InlineData("notEqual", "8", null, "A1 A2 A5 A6 A7 A8 A10")]
    [InlineData("between", "3", "8", "A1 A2 A3 A4")]
    [InlineData("between", "8", "3", "A1 A2 A3 A4")]
    [InlineData("notBetween", "3", "8", "A5 A6 A7 A8 A10")]
    [InlineData("greaterThan", "NA()", null, "")]
    [InlineData("greaterThan", "$A$1", null, "A3 A4 A6 A8 A10")]
    public void ComparedValues(string op, string first, string? second, string marked)
    {
        var c = Mixed();
        var more = second is null ? "" : $"<formula>{second}</formula>";
        Rules(c, ("A1:A10", $"<cfRule type=\"cellIs\" dxfId=\"0\" priority=\"1\" operator=\"{op}\"><formula>{first}</formula>{more}</cfRule>"));
        Assert.Equal(marked, Marked(c, "A1:A10"));
        Assert.Equal("", Marked(c, "B1:B10"));
    }

    [Fact]
    public void FormulasAreRelativeToTheFirstCell()
    {
        var c = New().Fill("A1", "|2|6|10/1/5/9");
        Rules(c, ("B2:D4", "<cfRule type=\"expression\" dxfId=\"0\" priority=\"1\"><formula>B$1&gt;$A2</formula></cfRule>"));
        Assert.Equal("B2 C2 D2 C3 D3 D4", Marked(c, "A1:E5"));
        // In several areas the first cell is the corner of their common frame: here A2, though it is in neither.
        Rules(c, ("B2:B4 A4", "<cfRule type=\"expression\" dxfId=\"0\" priority=\"1\"><formula>$A2&gt;4</formula></cfRule>"));
        Assert.Equal("B3 A4 B4", Marked(c, "A1:E5"));
        // Arrays work as in an array formula: does the largest of the row's numbers exceed 8?
        c.Fill("A6", "1|9|2/1|2|3");
        Rules(c, ("A6:A7", "<cfRule type=\"expression\" dxfId=\"0\" priority=\"1\"><formula>MAX(IF($A6:$C6&gt;2,$A6:$C6,0))&gt;8</formula></cfRule>"));
        Assert.Equal("A6", Marked(c, "A6:A7"));
        // A number is true unless it is 0; a text or an error is not.
        c.Fill("A9", "0/2/x");
        c["A12"] = "=1/0";
        Rules(c, ("A9:A12", "<cfRule type=\"expression\" dxfId=\"0\" priority=\"1\"><formula>A9</formula></cfRule>"));
        Assert.Equal("A10", Marked(c, "A9:A12"));
    }

    [Theory]
    [InlineData("containsText", "NOT(ISERROR(SEARCH(\"al\",A1)))", "A1 A2")]
    [InlineData("notContainsText", "ISERROR(SEARCH(\"al\",A1))", "A3 A4 A5")]
    [InlineData("beginsWith", "LEFT(A1,LEN(\"al\"))=\"al\"", "A1")]
    [InlineData("endsWith", "RIGHT(A1,LEN(\"al\"))=\"al\"", "A2")]
    public void Texts(string type, string formula, string marked)
    {
        var c = New().Fill("A1", "Alma/fonal/körte//12");
        Rules(c, ("A1:A5", $"<cfRule type=\"{type}\" dxfId=\"0\" priority=\"1\" text=\"al\"><formula>{formula}</formula></cfRule>"));
        Assert.Equal(marked, Marked(c, "A1:A5"));
        // Some programs leave the formula out.
        Rules(c, ("A1:A5", $"<cfRule type=\"{type}\" dxfId=\"0\" priority=\"1\" text=\"al\"/>"));
        Assert.Equal(marked, Marked(c, "A1:A5"));
    }

    [Theory]
    [InlineData("containsBlanks", "LEN(TRIM(A1))=0", "A2 A3")]
    [InlineData("notContainsBlanks", "LEN(TRIM(A1))&gt;0", "A1 A5")]
    [InlineData("containsErrors", "ISERROR(A1)", "A4")]
    [InlineData("notContainsErrors", "NOT(ISERROR(A1))", "A1 A2 A3 A5")]
    public void EmptyAndWrongCells(string type, string formula, string marked)
    {
        var c = New().Fill("A1", "1//=\"  \"");
        c["A4"] = "=1/0";
        c["A5"] = "x";
        Rules(c, ("A1:A5", $"<cfRule type=\"{type}\" dxfId=\"0\" priority=\"1\"><formula>{formula}</formula></cfRule>"));
        Assert.Equal(marked, Marked(c, "A1:A5"));
        if (type != "notContainsBlanks")
        {
            Rules(c, ("A1:A5", $"<cfRule type=\"{type}\" dxfId=\"0\" priority=\"1\"/>"));
            Assert.Equal(marked, Marked(c, "A1:A5"));
        }
    }

    // The clock of the tests stands at Tuesday, 22 December 2026; the weeks of these rules begin on Sunday.
    [Theory]
    [InlineData("today", "2026.12.22")]
    [InlineData("yesterday", "2026.12.21")]
    [InlineData("tomorrow", "2026.12.23")]
    [InlineData("last7Days", "2026.12.16 2026.12.19 2026.12.20 2026.12.21 2026.12.22")]
    [InlineData("lastWeek", "2026.12.13 2026.12.15 2026.12.16 2026.12.19")]
    [InlineData("thisWeek", "2026.12.20 2026.12.21 2026.12.22 2026.12.23 2026.12.26")]
    [InlineData("nextWeek", "2026.12.27 2026.12.31 2027.01.02")]
    [InlineData("lastMonth", "2026.11.01 2026.11.30")]
    [InlineData("thisMonth", "2026.12.01 2026.12.12 2026.12.13 2026.12.15 2026.12.16 2026.12.19 2026.12.20 2026.12.21 2026.12.22 2026.12.23 2026.12.26 2026.12.27 2026.12.31")]
    [InlineData("nextMonth", "2027.01.02 2027.01.31")]
    public void Dates(string period, string marked)
    {
        var days = "2026.10.31 2026.11.01 2026.11.30 2026.12.01 2026.12.12 2026.12.13 2026.12.15 2026.12.16 2026.12.19 2026.12.20 2026.12.21 2026.12.22 2026.12.23 2026.12.26 2026.12.27 2026.12.31 2027.01.02 2027.01.31 2027.02.01 2025.12.22".Split(' ');
        var c = New();
        for (var i = 0; i < days.Length; i++)
        {
            c[$"A{i + 1}"] = days[i] + (i % 2 == 0 ? "" : " 23:45");
        }
        c["A30"] = "szöveg";
        string Found() => string.Join(' ', days.Where((_, i) => Look(c, $"A{i + 1}") is not null)) + Marked(c, "A29:A31");
        Rules(c, ("A1:A31", $"<cfRule type=\"timePeriod\" dxfId=\"0\" priority=\"1\" timePeriod=\"{period}\"/>"));
        Assert.Equal(marked, Found());
        // The formula this program (and Excel) writes beside it says the same.
        c.Ed.RemoveRule(c.S, c.S.Rules.All[0]);
        c.Ed.AddRule(c.S, [Calc.Range("A1:A31")], new RuleDraft(RuleKind.Period) { Period = period, Look = new StyleChange { Fill = Red } });
        Assert.Single(c.S.Rules.All[0].Formulas);
        Assert.Equal(marked, Found());
        // The next day it is worked out anew.
        c.Book.Now = () => new DateTime(2028, 5, 5);
        Assert.Equal("", Found());
    }

    [Theory]
    // The numbers: 5, 3, 8, 8, -2, 10.
    [InlineData("rank=\"2\"", "A3 A4 A10")]
    [InlineData("rank=\"1\" bottom=\"1\"", "A5")]
    [InlineData("rank=\"50\" percent=\"1\"", "A3 A4 A10")]
    [InlineData("rank=\"10\" percent=\"1\"", "A10")]
    [InlineData("rank=\"50\" percent=\"1\" bottom=\"1\"", "A1 A2 A5")]
    [InlineData("rank=\"100\"", "A1 A2 A3 A4 A5 A10")]
    public void LargestAndSmallest(string which, string marked)
    {
        var c = Mixed();
        Rules(c, ("A1:A10", $"<cfRule type=\"top10\" dxfId=\"0\" priority=\"1\" {which}/>"));
        Assert.Equal(marked, Marked(c, "A1:A10"));
    }

    [Theory]
    // The mean is 5, the deviation (of the whole population) 2.
    [InlineData("", "A7 A8")]
    [InlineData("aboveAverage=\"0\"", "A1 A2 A3 A4")]
    [InlineData("equalAverage=\"1\"", "A5 A6 A7 A8")]
    [InlineData("aboveAverage=\"0\" equalAverage=\"1\"", "A1 A2 A3 A4 A5 A6")]
    [InlineData("stdDev=\"1\"", "A8")]
    [InlineData("stdDev=\"1\" equalAverage=\"1\"", "A7 A8")]
    [InlineData("aboveAverage=\"0\" stdDev=\"1\"", "A1")]
    public void Averages(string which, string marked)
    {
        var c = New().Fill("A1", "2/4/4/4/5/5/7/9/szöveg");
        Rules(c, ("A1:A10", $"<cfRule type=\"aboveAverage\" dxfId=\"0\" priority=\"1\" {which}/>"));
        Assert.Equal(marked, Marked(c, "A1:A10"));
    }

    [Fact]
    public void Repeated()
    {
        var c = New().Fill("A1", "alma/Alma/körte/1/'1/2///#HIÁNYZIK/#HIÁNYZIK/'12345678901234567/'12345678901234568");
        Rules(c, ("A1:A12", "<cfRule type=\"duplicateValues\" dxfId=\"0\" priority=\"1\"/>"));
        Assert.Equal("A1 A2 A4 A5 A9 A10", Marked(c, "A1:A12"));
        Rules(c, ("A1:A12", "<cfRule type=\"uniqueValues\" dxfId=\"0\" priority=\"1\"/>"));
        Assert.Equal("A3 A6 A11 A12", Marked(c, "A1:A12"));
        // Areas that overlap do not make a value occur twice.
        Rules(c, ("A3:A6 A6:B7", "<cfRule type=\"duplicateValues\" dxfId=\"0\" priority=\"1\"/>"));
        Assert.Equal("A4 A5", Marked(c, "A1:B12"));
    }

    [Fact]
    public void ColourScales()
    {
        var c = New().Fill("A1", "0/25/100/szöveg//#HIÁNYZIK");
        Rules(c, ("A1:A6", "<cfRule type=\"colorScale\" priority=\"1\"><colorScale><cfvo type=\"min\"/><cfvo type=\"max\"/><color rgb=\"FF000000\"/><color rgb=\"FFFFFFFF\"/></colorScale></cfRule>"));
        // A quarter of 255 is 63.75.
        Assert.Equal(["000000", "404040", "FFFFFF", "", "", ""], Enumerable.Range(1, 6).Select(i => Fill(c, $"A{i}")));
        // Three colours; the middle one belongs to the median, 25.
        c.Fill("A4", "10/60");
        c["A6"] = "";
        Rules(c, ("A1:A5", "<cfRule type=\"colorScale\" priority=\"1\"><colorScale><cfvo type=\"min\"/><cfvo type=\"percentile\" val=\"50\"/><cfvo type=\"max\"/><color rgb=\"FFFF0000\"/><color rgb=\"FFFFFF00\"/><color rgb=\"FF00FF00\"/></colorScale></cfRule>"));
        Assert.Equal("FFFF00", Fill(c, "A2"));
        Assert.Equal("FF6600", Fill(c, "A4")); // 10/25 of the way: 102.
        Assert.Equal("88FF00", Fill(c, "A5")); // 35/75 of the way: 119 of the red is gone, 136 is left.
    }

    [Fact]
    public void LimitsOfScales()
    {
        var c = New().Fill("A1", "-50/20/40/90|10");
        string Of(string low, string high)
        {
            Rules(c, ("A1:A4", $"<cfRule type=\"colorScale\" priority=\"1\"><colorScale>{low}{high}<color rgb=\"FF000000\"/><color rgb=\"FFC8C8C8\"/></colorScale></cfRule>"));
            return string.Join(' ', Enumerable.Range(1, 4).Select(i => int.Parse(Fill(c, $"A{i}")[..2], NumberStyles.HexNumber)));
        }
        // Colour 200 stands for the upper limit, 0 for the lower one.
        Assert.Equal("0 40 80 180", Of("<cfvo type=\"num\" val=\"0\"/>", "<cfvo type=\"num\" val=\"100\"/>"));
        Assert.Equal("0 200 200 200", Of("<cfvo type=\"num\" val=\"0\"/>", "<cfvo type=\"num\" val=\"$B$4*2\"/>"));
        Assert.Equal("0 50 150 200", Of("<cfvo type=\"formula\" val=\"$B$4\"/>", "<cfvo type=\"formula\" val=\"B4+40\"/>"));
        // Percents of the way from -50 to 90: 0 % is -50, 50 % is 20.
        Assert.Equal("0 200 200 200", Of("<cfvo type=\"percent\" val=\"0\"/>", "<cfvo type=\"percent\" val=\"50\"/>"));
        // A limit that is not a number: nothing is coloured.
        Rules(c, ("A1:A4", "<cfRule type=\"colorScale\" priority=\"1\"><colorScale><cfvo type=\"formula\" val=\"NA()\"/><cfvo type=\"max\"/><color rgb=\"FF000000\"/><color rgb=\"FFC8C8C8\"/></colorScale></cfRule>"));
        Assert.Equal("", Marked(c, "A1:A4"));
    }

    private const string Bars = "<cfRule type=\"dataBar\" priority=\"1\"><dataBar{0}><cfvo type=\"min\"/><cfvo type=\"max\"/><color rgb=\"FF638EC6\"/></dataBar>{1}</cfRule>";
    private const string BarId = "<extLst><ext uri=\"{B025F937-C7B1-47D3-B67F-A62EFF666E3E}\"><x14:id>{11111111-0000-0000-0000-000000000001}</x14:id></ext></extLst>";

    private static string Bar(Calc c, string cell) => Look(c, cell)?.Bar is { } b ? string.Create(CultureInfo.InvariantCulture, $"{b.From * 100:0.#}-{b.To * 100:0.#}{(b.Axis is { } a ? $" axis {a * 100:0.#}" : "")}{(b.IsNegative ? " negative" : "")}") : "";

    [Fact]
    public void OldBars()
    {
        var c = New().Fill("A1", "10/15/20/x");
        Rules(c, ("A1:A5", string.Format(CultureInfo.InvariantCulture, Bars, "", "")));
        // From a tenth of the cell to nine tenths.
        Assert.Equal(["0-10", "0-50", "0-90", "", ""], Enumerable.Range(1, 5).Select(i => Bar(c, $"A{i}")));
        Assert.True(Look(c, "A1")!.Bar!.Value.Look.Gradient);
        Assert.False(Look(c, "A1")!.HidesValue);
        Rules(c, ("A1:A5", string.Format(CultureInfo.InvariantCulture, Bars, " minLength=\"0\" maxLength=\"100\" showValue=\"0\"", "")));
        Assert.Equal(["0-0", "0-50", "0-100"], Enumerable.Range(1, 3).Select(i => Bar(c, $"A{i}")));
        Assert.True(Look(c, "A1")!.HidesValue);
    }

    [Theory]
    [InlineData("-5/5/15", "", "0-25 axis 25 negative", "25-50 axis 25", "25-100 axis 25")]
    [InlineData("-5/5/15", "axisPosition=\"middle\"", "33.3-50 axis 50 negative", "50-66.7 axis 50", "50-100 axis 50")]
    [InlineData("-5/5/15", "axisPosition=\"none\"", "0-0 negative", "0-50", "0-100")]
    [InlineData("-5/5/15", "direction=\"rightToLeft\"", "75-100 axis 75 negative", "50-75 axis 75", "0-75 axis 75")]
    // Only positive or only negative ones: the automatic limits include 0.
    [InlineData("5/10/20", "", "0-25", "0-50", "0-100")]
    [InlineData("-5/-10/-20", "", "75-100 negative", "50-100 negative", "0-100 negative")]
    [InlineData("5/5/5", "", "0-100", "0-100", "0-100")]
    public void NewBars(string numbers, string how, params string[] bars)
    {
        var c = New().Fill("A1", numbers);
        Rules(c, ("A1:A3", string.Format(CultureInfo.InvariantCulture, Bars, "", BarId)),
            ("A1:A3", $"<x14:cfRule type=\"dataBar\" id=\"{{11111111-0000-0000-0000-000000000001}}\"><x14:dataBar minLength=\"0\" maxLength=\"100\" gradient=\"0\" border=\"1\" {how}><x14:cfvo type=\"autoMin\"/><x14:cfvo type=\"autoMax\"/><x14:borderColor rgb=\"FF000001\"/><x14:negativeFillColor rgb=\"FFFF0000\"/><x14:axisColor rgb=\"FF000002\"/></x14:dataBar></x14:cfRule>"));
        Assert.Equal(bars, Enumerable.Range(1, 3).Select(i => Bar(c, $"A{i}")));
        var rule = Assert.Single(c.S.Rules.All);
        Assert.Equal((0x638EC6, 0xFF0000, 1, 1, 2, false), (rule.Bar!.Color.Value, rule.Bar.Negative.Value, rule.Bar.Border!.Value.Value, rule.Bar.NegativeBorder!.Value.Value, rule.Bar.AxisColor!.Value.Value, rule.Bar.Gradient));
    }

    private static string Icons(Calc c, string area)
    {
        var a = Calc.Range(area);
        return string.Join(' ', Enumerable.Range(a.Row1, a.Rows).Select(r => c.S.Rules.At(r, a.Col1)?.Icon is { } i ? i.Set + i.Index : "-"));
    }

    [Fact]
    public void IconSets()
    {
        var c = New().Fill("A1", "0/32,9/33/67/100/x/");
        const string Limits = "<cfvo type=\"percent\" val=\"0\"/><cfvo type=\"percent\" val=\"33\"/><cfvo type=\"percent\" val=\"67\"/>";
        Rules(c, ("A1:A7", $"<cfRule type=\"iconSet\" priority=\"1\"><iconSet>{Limits}</iconSet></cfRule>"));
        Assert.Equal("3TrafficLights10 3TrafficLights10 3TrafficLights11 3TrafficLights12 3TrafficLights12 - -", Icons(c, "A1:A7"));
        Rules(c, ("A1:A7", $"<cfRule type=\"iconSet\" priority=\"1\"><iconSet iconSet=\"3Arrows\" reverse=\"1\" showValue=\"0\">{Limits.Replace("val=\"33\"", "val=\"33\" gte=\"0\"")}</iconSet></cfRule>"));
        Assert.Equal("3Arrows2 3Arrows2 3Arrows2 3Arrows0 3Arrows0 - -", Icons(c, "A1:A7"));
        Assert.True(Look(c, "A1")!.HidesValue);
        Rules(c, ("A1:A5", "<cfRule type=\"iconSet\" priority=\"1\"><iconSet iconSet=\"5Arrows\"><cfvo type=\"percent\" val=\"0\"/><cfvo type=\"num\" val=\"1\"/><cfvo type=\"num\" val=\"33\"/><cfvo type=\"percentile\" val=\"75\"/><cfvo type=\"max\"/></iconSet></cfRule>"));
        Assert.Equal("5Arrows0 5Arrows1 5Arrows2 5Arrows3 5Arrows4", Icons(c, "A1:A5"));
        // Icons of one's own choice exist only in the newer form.
        Rules(c, ("A1:A5", "<x14:cfRule type=\"iconSet\" priority=\"1\" id=\"{11111111-0000-0000-0000-000000000002}\"><x14:iconSet iconSet=\"3Stars\" custom=\"1\"><x14:cfvo type=\"percent\"><xm:f>0</xm:f></x14:cfvo><x14:cfvo type=\"num\"><xm:f>$A$3</xm:f></x14:cfvo><x14:cfvo type=\"num\"><xm:f>90</xm:f></x14:cfvo><x14:cfIcon iconSet=\"NoIcons\" iconId=\"0\"/><x14:cfIcon iconSet=\"3Flags\" iconId=\"1\"/><x14:cfIcon iconSet=\"3Stars\" iconId=\"2\"/></x14:iconSet></x14:cfRule>"));
        Assert.Equal("- - 3Flags1 3Flags1 3Stars2", Icons(c, "A1:A5"));
    }

    [Fact]
    public void UnknownKindsAreKeptAndNotDrawn()
    {
        var c = Mixed();
        Rules(c, ("A1:A10", "<cfRule type=\"future\" dxfId=\"0\" priority=\"1\"/>"), ("A1:A2", "<cfRule type=\"expression\" dxfId=\"0\" priority=\"2\"><formula>)(</formula></cfRule>"), ("A3", "<cfRule type=\"cellIs\" dxfId=\"0\" priority=\"3\" operator=\"equal\"><formula>8</formula></cfRule>"));
        Assert.Equal("A3", Marked(c, "A1:A10"));
        Assert.Equal([false, false, true], c.S.Rules.All.Select(r => r.IsDrawn));
        c.Ed.InsertRows(c.S, 0, 1);
        Assert.Equal("A2:A11 | A2:A3 | A4", Areas(c));
        Assert.Contains("type=\"future\"", c.S.Xml.ToString());
        Assert.Contains(")(", c.S.Xml.ToString());
    }

    // ---- Several rules on a cell ----

    [Fact]
    public void RulesAddUp()
    {
        var c = New().Fill("A1", "5/15/25");
        const string Over = "<cfRule type=\"cellIs\" dxfId=\"{0}\" priority=\"{1}\" operator=\"greaterThan\"{3}><formula>{2}</formula></cfRule>";
        string Rule(int look, int priority, int limit, bool stop = false) => string.Format(CultureInfo.InvariantCulture, Over, look, priority, limit, stop ? " stopIfTrue=\"1\"" : "");
        // Where two want different things, the one with the smaller number counts, whatever their order in the file.
        Rules(c, ("A1:A3", Rule(0, 2, 0)), ("A1:A3", Rule(1, 1, 10)), ("A1:A3", Rule(2, 3, 20)), ("A2", Rule(3, 4, 0)));
        Assert.Equal("FF0000", Fill(c, "A1"));
        Assert.False(Look(c, "A1")!.Style.Bold);
        Assert.Equal("00FF00", Fill(c, "A2"));
        var s = Look(c, "A2")!.Style;
        Assert.True(s.Bold);
        Assert.False(s.Italic);
        Assert.Equal(("0.0", LineStyle.Thin, LineStyle.None), (s.Format, s.Bottom.Style, s.Top.Style));
        s = Look(c, "A3")!.Style;
        Assert.Equal((true, true, 0x0000FF), (s.Bold, s.Italic, s.Color!.Value.Value));
        // A rule may stop the ones after it.
        Rules(c, ("A1:A3", Rule(0, 2, 0)), ("A1:A3", Rule(2, 1, 10, true)));
        Assert.Equal(["FF0000", "", ""], Enumerable.Range(1, 3).Select(i => Fill(c, $"A{i}")));
        Assert.True(Look(c, "A3")!.Style.Italic);
        // Also when it changes nothing itself.
        Rules(c, ("A1:A3", Rule(0, 2, 0)), ("A1:A3", "<cfRule type=\"cellIs\" priority=\"1\" operator=\"greaterThan\" stopIfTrue=\"1\"><formula>10</formula></cfRule>"));
        Assert.Equal("A1", Marked(c, "A1:A3"));
        // A fill of a rule before a scale hides the scale; bars and icons go together with it.
        Rules(c, ("A1:A3", Rule(0, 1, 20)), ("A1:A3", "<cfRule type=\"colorScale\" priority=\"2\"><colorScale><cfvo type=\"min\"/><cfvo type=\"max\"/><color rgb=\"FF000000\"/><color rgb=\"FFFFFFFF\"/></colorScale></cfRule>"),
            ("A3", string.Format(CultureInfo.InvariantCulture, Bars, "", "").Replace("priority=\"1\"", "priority=\"3\"")), ("A3", "<cfRule type=\"iconSet\" priority=\"4\"><iconSet><cfvo type=\"percent\" val=\"0\"/><cfvo type=\"percent\" val=\"33\"/><cfvo type=\"percent\" val=\"67\"/></iconSet></cfRule>"));
        Assert.Equal(["000000", "808080", "FF0000"], Enumerable.Range(1, 3).Select(i => Fill(c, $"A{i}")));
        Assert.NotNull(Look(c, "A3")!.Bar);
        Assert.NotNull(Look(c, "A3")!.Icon);
        // What the cell has of its own stays under what the rules change.
        c.Ed.SetStyle(c.S, [Calc.Range("A3")], new StyleChange { FontSize = 20, Bold = true, Fill = 0x123456 });
        s = Look(c, "A3")!.Style;
        Assert.Equal((20.0, true, "FF0000"), (s.FontSize, s.Bold, s.Fill!.Value.Hex));
    }

    [Fact]
    public void ResultsFollowTheCells()
    {
        var c = New().Fill("A1", "1/2/3|10");
        c["A4"] = "=A3*2";
        Rules(c, ("A1:A4", "<cfRule type=\"top10\" dxfId=\"0\" priority=\"1\" rank=\"1\"/>"), ("A1:A4", "<cfRule type=\"cellIs\" dxfId=\"2\" priority=\"2\" operator=\"lessThan\"><formula>$B$3</formula></cfRule>"));
        Assert.Equal("FF0000", Fill(c, "A4"));
        c["A1"] = "50";
        Assert.Equal(("FF0000", ""), (Fill(c, "A1"), Fill(c, "A4")));
        Assert.True(Look(c, "A4")!.Style.Italic);
        c["A3"] = "30";
        Assert.Equal(("", "FF0000"), (Fill(c, "A1"), Fill(c, "A4")));
        Assert.False(Look(c, "A4")!.Style.Italic);
        c["B3"] = "100";
        Assert.True(Look(c, "A4")!.Style.Italic);
        c.Book.History.Undo();
        c.Book.History.Undo();
        Assert.Equal(("FF0000", ""), (Fill(c, "A1"), Fill(c, "A4")));
    }

    // ---- The sample file ----

    [Fact]
    public void RulesOfTheSample()
    {
        var book = XlsxReader.Read(FullSample.Build(), CultureInfo.GetCultureInfo("hu-HU"));
        var s = book.FindSheet("Költségek")!;
        CellLook? At(string cell) => s.Rules.At(Calc.At(cell).Row, Calc.At(cell).Col);
        Assert.Equal(8, s.Rules.All.Count);
        // Over 20,000; icons by the way from 4300 to 180000: 5 % is 13085.
        Assert.Equal("FFC7CE 3Arrows2, 3Arrows0, FFC7CE 3Arrows1, 3Arrows0, 3Arrows0", string.Join(", ", new[] { "C4", "C5", "C6", "C7", "C8" }.Select(x => (((At(x)!.Style.Color?.Hex == "9C0006" ? At(x)!.Style.Fill?.Hex : null) is { } f ? f + " " : "") + At(x)!.Icon!.Value.Set + At(x)!.Icon!.Value.Index))));
        // The bars begin at 0: 15875 of 228600.
        Assert.Equal(15875.0 / 228600, At("D5")!.Bar!.Value.To, 12);
        Assert.Equal("3Stars1 3Stars1 3Stars1 3Stars0 3Stars0", string.Join(' ', new[] { "D4", "D5", "D6", "D7", "D8" }.Select(x => At(x)!.Icon!.Value.Set + At(x)!.Icon!.Value.Index)));
        var b = At("B4")!.Style;
        Assert.Equal((true, "ED7D31", LineStyle.Thin, "FF0000"), (b.Bold, b.Color!.Value.Hex, b.Top.Style, b.Top.Color!.Value.Hex));
        Assert.Null(At("B5"));
        Assert.Null(At("A4"));
        Assert.Equal("FFC7CE", At("A5")!.Style.Fill!.Value.Hex);
        Assert.Equal(["F8696B", "FFEB84", "63BE7B"], new[] { "F4", "F5", "F6" }.Select(x => At(x)!.Style.Fill!.Value.Hex));
        // A rule of the newer kind looks at another sheet; its look is written into the rule.
        var nine = At("A9")!.Style;
        Assert.Equal((true, "FFFFFF", "375623"), (nine.Bold, nine.Color!.Value.Hex, nine.Fill!.Value.Hex));
    }

    // ---- Rules made here ----

    public static TheoryData<string, RuleDraft, string> Drafts => new()
    {
        { "greater", new RuleDraft(RuleKind.Cell) { Comparison = Comparison.Greater, First = "5" }, "A3 A4 A10" },
        { "at least", new RuleDraft(RuleKind.Cell) { Comparison = Comparison.AtLeast, First = "5" }, "A1 A3 A4 A10" },
        { "less", new RuleDraft(RuleKind.Cell) { Comparison = Comparison.Less, First = "5" }, "A2 A5" },
        { "at most", new RuleDraft(RuleKind.Cell) { Comparison = Comparison.AtMost, First = "-2" }, "A5" },
        { "equal", new RuleDraft(RuleKind.Cell) { Comparison = Comparison.Equal, First = "8" }, "A3 A4" },
        { "equal to 0", new RuleDraft(RuleKind.Cell) { Comparison = Comparison.Equal, First = "0" }, "" },
        { "equal text", new RuleDraft(RuleKind.Cell) { Comparison = Comparison.Equal, First = "Alma" }, "A6" },
        { "not equal", new RuleDraft(RuleKind.Cell) { Comparison = Comparison.NotEqual, First = "8" }, "A1 A2 A5 A6 A8 A10" },
        { "between", new RuleDraft(RuleKind.Cell) { Comparison = Comparison.Between, First = "-3", Second = "5,5" }, "A1 A2 A5" },
        { "to a cell", new RuleDraft(RuleKind.Cell) { Comparison = Comparison.Greater, First = "=$A$1" }, "A3 A4 A10" },
        { "to its neighbour", new RuleDraft(RuleKind.Cell) { Comparison = Comparison.Less, First = "=A2+1" }, "A2 A3" },
        { "formula", new RuleDraft(RuleKind.Formula) { First = "=MARADÉK(SOR(A1);2)=0" }, "A2 A4 A6 A8 A10" },
        { "contains", new RuleDraft(RuleKind.Contains) { Text = "LM" }, "A6" },
        { "does not contain", new RuleDraft(RuleKind.NotContains) { Text = "8" }, "A1 A2 A5 A6 A7 A8 A9 A10" },
        { "begins", new RuleDraft(RuleKind.BeginsWith) { Text = "al" }, "A6" },
        { "ends", new RuleDraft(RuleKind.EndsWith) { Text = "\"" }, "" },
        { "empty", new RuleDraft(RuleKind.Blanks), "A7" },
        { "not empty", new RuleDraft(RuleKind.NotBlanks), "A1 A2 A3 A4 A5 A6 A8 A10" },
        { "wrong", new RuleDraft(RuleKind.Errors), "A9" },
        { "not wrong", new RuleDraft(RuleKind.NotErrors), "A1 A2 A3 A4 A5 A6 A7 A8 A10" },
        { "date", new RuleDraft(RuleKind.Period) { Period = "nextWeek" }, "" },
        { "largest", new RuleDraft(RuleKind.Top) { Rank = 3 }, "A3 A4 A10" },
        { "smallest percent", new RuleDraft(RuleKind.Top) { Rank = 20, Percent = true, Low = true }, "A5" },
        { "above", new RuleDraft(RuleKind.Average), "A3 A4 A10" },
        { "below", new RuleDraft(RuleKind.Average) { Low = true }, "A1 A2 A5" },
        { "repeated", new RuleDraft(RuleKind.Duplicate), "A3 A4" },
        { "single", new RuleDraft(RuleKind.Unique), "A1 A2 A5 A6 A8 A9 A10" },
        { "scale of two", new RuleDraft(RuleKind.Scale) { Colors = [new(0xFFFFFF), new(0x63BE7B)], Look = null }, "A1 A2 A3 A4 A5 A10" },
        { "scale of three", new RuleDraft(RuleKind.Scale) { Colors = [new(0xF8696B), new(0xFFEB84), new(0x63BE7B)], Look = null }, "A1 A2 A3 A4 A5 A10" },
        { "bars", new RuleDraft(RuleKind.Bar) { Colors = [new(0x5B9BD5)], Look = null }, "A1 A2 A3 A4 A5 A10" },
        { "bars alone", new RuleDraft(RuleKind.Bar) { Colors = [new(0x5B9BD5)], ShowValue = false, Look = null }, "A1 A2 A3 A4 A5 A10" },
        { "icons", new RuleDraft(RuleKind.Icons) { Icons = "3Arrows", Look = null }, "A1 A2 A3 A4 A5 A10" },
        { "five icons turned", new RuleDraft(RuleKind.Icons) { Icons = "5Quarters", ReverseIcons = true, ShowValue = false, Look = null }, "A1 A2 A3 A4 A5 A10" },
        { "four icons", new RuleDraft(RuleKind.Icons) { Icons = "4Rating", Look = null }, "A1 A2 A3 A4 A5 A10" },
    };

    [Theory]
    [MemberData(nameof(Drafts))]
    public void MadeWrittenAndRead(string name, RuleDraft draft, string marked)
    {
        _ = name;
        var c = Mixed();
        if (draft.Kind is not (RuleKind.Scale or RuleKind.Bar or RuleKind.Icons))
        {
            draft = draft with { Look = new StyleChange { Color = 0x9C0006, Fill = 0xFFC7CE, Bold = true } };
        }
        c.Ed.AddRule(c.S, [Calc.Range("A1:A10")], draft);
        Assert.Equal(marked, Marked(c, "A1:A12"));
        var file = XlsxWriter.Write(c.Book);
        PreservationTests.AssertValid(file);
        var book = XlsxReader.Read(file, c.Book.Culture);
        book.Now = c.Book.Now;
        Assert.Equal(marked, Marked(c, "A1:A12", book.Sheets[0]));
        // What was asked for can be given back, to change it.
        var ed = new Editor(book);
        var again = ed.Draft(book.Sheets[0], Assert.Single(book.Sheets[0].Rules.All))!;
        Assert.Equal(draft.Colors, again.Colors);
        Assert.Equal(draft with { Colors = [] }, again with { Colors = [] });
        // Nothing of it is left after deleting it.
        ed.RemoveRule(book.Sheets[0], book.Sheets[0].Rules.All[0]);
        Assert.DoesNotContain("cfRule", book.Sheets[0].Xml.ToString());
        Assert.DoesNotContain("extLst", book.Sheets[0].Xml.ToString());
        Assert.Equal("", Marked(c, "A1:A12", book.Sheets[0]));
        PreservationTests.AssertValid(XlsxWriter.Write(book));
    }

    [Fact]
    public void ValuesAreGivenAsTyped()
    {
        var c = New().Fill("B2", "2026.12.24/2026.12.20/fejléc");
        string First() => c.Ed.Draft(c.S, c.S.Rules.All[0])!.First;
        void Rule(string first) => c.Ed.AddRule(c.S, [Calc.Range("B2:B4")], new RuleDraft(RuleKind.Cell) { Comparison = Comparison.Less, First = first, Look = new StyleChange { Bold = true } });
        Rule("2026.12.22");
        Assert.Equal("B3", Marked(c, "B2:B4"));
        Assert.StartsWith("2026.", First());
        Rule("=MA()");
        Assert.Equal("B3", Marked(c, "B2:B4"));
        Assert.Equal("=MA()", First());
        Rule("=C2*(1+B$1)");
        Assert.Equal("=(C2*(1+B$1))", c.Ed.Draft(c.S, c.S.Rules.All[0]) is { } d ? "=" + "(" + d.First[1..] + ")" : "");
        c.Fill("B2", "50%/75%");
        c.Ed.RemoveRule(c.S, c.S.Rules.All[2]);
        c.Ed.RemoveRule(c.S, c.S.Rules.All[1]);
        c.Ed.RemoveRule(c.S, c.S.Rules.All[0]);
        c.Ed.SetStyle(c.S, [Calc.Range("B2:B3")], new StyleChange { Format = "0%" });
        Rule("60%");
        Assert.Equal("B2", Marked(c, "B2:B4"));
        Assert.Equal("60%", First());
        // A text that looks like a number keeps its mark.
        c.Ed.AddRule(c.S, [Calc.Range("B2:B4")], new RuleDraft(RuleKind.Cell) { Comparison = Comparison.Equal, First = "'12", Look = new StyleChange { Bold = true } });
        Assert.Equal("'12", First());
        Assert.Throws<EditRefusedException>(() => Rule("  "));
        Assert.Throws<FormulaException>(() => Rule("=SZUM("));
        Assert.Throws<EditRefusedException>(() => c.Ed.AddRule(c.S, [Calc.Range("B2:B4")], new RuleDraft(RuleKind.Contains) { Look = new StyleChange { Bold = true } }));
        Assert.Throws<EditRefusedException>(() => c.Ed.AddRule(c.S, [Calc.Range("B2:B4")], new RuleDraft(RuleKind.Top) { Rank = 0, Look = new StyleChange { Bold = true } }));
        // A text is neither larger nor smaller than a number; the address of a cell without the "=" sign means that one cell.
        Assert.Equal("refused.ruleNumber", Assert.Throws<EditRefusedException>(() => Rule("sok")).Key);
        Rule("b$3");
        Assert.Equal("=$B$3", First());
        Assert.Equal("B2", Marked(c, "B2:B4")[..2]);
        // Limits given the wrong way round are turned.
        c.Fill("D1", "5/50");
        c.Ed.AddRule(c.S, [Calc.Range("D1:D2")], new RuleDraft(RuleKind.Cell) { Comparison = Comparison.Between, First = "10", Second = "1", Look = new StyleChange { Bold = true } });
        Assert.Equal("D1", Marked(c, "D1:D2"));
    }

    /// <summary>How many rules a sheet has in the older and in the newer form.</summary>
    private static string Form(Sheet s)
    {
        int old = s.Xml.Descendants(s.N + "cfRule").Count(), newer = s.Xml.Descendants(FormatRule.X14 + "cfRule").Count();
        return string.Join(' ', new[] { old > 0 ? $"old {old}" : "", newer > 0 ? $"x14 {newer}" : "" }.Where(x => x.Length > 0));
    }

    [Fact]
    public void RulesThatLookAtOtherSheets()
    {
        var c = Mixed();
        c.Ed.AddSheet(1, "Más lap");
        var other = c.Book.FindSheet("Más lap")!;
        c.Ed.SetInput(other, 0, 0, "6");
        var look = new StyleChange { Color = 0x9C0006, Fill = 0xFFC7CE, Bold = true };
        c.Ed.AddRule(c.S, [Calc.Range("A1:A10")], new RuleDraft(RuleKind.Duplicate) { Look = new StyleChange { Italic = true } });
        var draft = new RuleDraft(RuleKind.Cell) { Comparison = Comparison.Greater, First = "='Más lap'!$A$1", Look = look };
        c.Ed.AddRule(c.S, [Calc.Range("A1:A10")], draft);
        Assert.Equal("old 1 x14 1", Form(c.S));
        var file = XlsxWriter.Write(c.Book);
        PreservationTests.AssertValid(file);
        var book = XlsxReader.Read(file, c.Book.Culture);
        var s = book.Sheets[0];
        Assert.Equal([RuleKind.Formula, RuleKind.Duplicate], s.Rules.All.Select(r => r.Kind));
        Assert.Equal("A3 A4 A10", Marked(c, "A1:A12", s));
        Assert.Equal(("FFC7CE", true, true), (s.Rules.At(2, 0)!.Style.Fill?.Hex, s.Rules.At(2, 0)!.Style.Bold, s.Rules.At(2, 0)!.Style.Italic));
        var ed = new Editor(book);
        Assert.Equal(draft, ed.Draft(s, s.Rules.All[0])! with { Colors = draft.Colors });
        // Changed so that it needs the other sheet no more, it is a plain rule again.
        ed.ChangeRule(s, s.Rules.All[0], [Calc.Range("A1:A10")], draft with { First = "9" });
        Assert.Equal("old 2", Form(s));
        Assert.DoesNotContain("extLst", s.Xml.ToString());
        Assert.Equal("A3 A4 A10", Marked(c, "A1:A12", s));
        PreservationTests.AssertValid(XlsxWriter.Write(book));

        // The cell a rule looks at goes to another sheet.
        c.Fill("D1", "4");
        c.Ed.ChangeRule(c.S, c.S.Rules.All[0], [Calc.Range("A1:A10")], draft with { First = "D1" });
        Assert.Equal("old 2", Form(c.S));
        c.Ed.Paste(c.Ed.Cut(c.S, Calc.Range("D1")), other, Calc.Range("C3"));
        Assert.Equal("old 1 x14 1", Form(c.S));
        Assert.Equal("='Más lap'!$C$3", c.Ed.Draft(c.S, c.S.Rules.All[0])!.First);
        Assert.Equal("A1 A3 A4 A10", Marked(c, "A1:A12"));
        PreservationTests.AssertValid(XlsxWriter.Write(c.Book));
        c.Book.History.Undo();
        Assert.Equal("old 2", Form(c.S));

        // What Excel would take for damage is refused.
        foreach (var bad in new[] { "=VAGY(A1={1;2})", "=A1>SZUM((B1;C1))", "=A1>[Más.xlsx]Lap!A1" })
        {
            Assert.Equal("refused.ruleFormula", Assert.Throws<EditRefusedException>(() => c.Ed.AddRule(c.S, [Calc.Range("A1")], new RuleDraft(RuleKind.Formula) { First = bad, Look = look })).Key);
        }
    }

    [Fact]
    public void OrderAndChanges()
    {
        var c = Mixed();
        RuleDraft Over(int limit, int fill) => new(RuleKind.Cell) { Comparison = Comparison.Greater, First = $"{limit}", Look = new StyleChange { Fill = fill } };
        Area[] all = [Calc.Range("A1:A10")];
        c.Ed.AddRule(c.S, all, Over(0, 1));
        c.Ed.AddRule(c.S, all, Over(4, 2));
        c.Ed.AddRule(c.S, all, Over(7, 3));
        string Colours() => string.Join(' ', new[] { "A2", "A1", "A3" }.Select(x => Fill(c, x)[5..]));
        string Order() => string.Join(' ', c.S.Rules.All.Select(r => $"{r.Priority}:{c.Ed.Draft(c.S, r)!.First}"));
        // A new rule comes first.
        Assert.Equal("1:7 2:4 3:0", Order());
        Assert.Equal("1 2 3", Colours());
        c.Ed.MoveRule(c.S, c.S.Rules.All[0], 1);
        Assert.Equal("1:4 2:7 3:0", Order());
        Assert.Equal("1 2 2", Colours());
        c.Ed.MoveRule(c.S, c.S.Rules.All[2], 1);
        c.Ed.MoveRule(c.S, c.S.Rules.All[0], -1);
        Assert.Equal("1:4 2:7 3:0", Order());
        // A changed rule keeps its place.
        c.Ed.ChangeRule(c.S, c.S.Rules.All[1], [Calc.Range("A1:A3")], Over(2, 5));
        Assert.Equal("1:4 2:2 3:0", Order());
        Assert.Equal("5 2 2", Colours());
        for (var i = 0; i < 2; i++)
        {
            c.Book.History.Undo();
        }
        Assert.Equal("1:7 2:4 3:0", Order());
        c.Book.History.Undo();
        c.Book.History.Undo();
        c.Book.History.Undo();
        Assert.Empty(c.S.Rules.All);
        Assert.DoesNotContain("conditionalFormatting", c.S.Xml.ToString());
    }

    // ---- Going with the cells ----

    private const string OverLeft = "<cfRule type=\"expression\" dxfId=\"0\" priority=\"1\"><formula>B2&gt;$A2+B$1</formula></cfRule>";

    [Fact]
    public void InsertingAndDeleting()
    {
        var c = New().Fill("A1", "|1/1|5|1/2|1|9");
        Rules(c, ("B2:C3", OverLeft));
        Assert.Equal("B2 C3", Marked(c, "A1:F6"));
        c.Ed.InsertRows(c.S, 0, 1);
        c.Ed.InsertCols(c.S, 1, 1);
        Assert.Equal("C3:D4", Areas(c));
        Assert.Equal("C3>$A3+C$2", c.S.Rules.All[0].Formulas[0]);
        Assert.Equal("C3 D4", Marked(c, "A1:F6"));
        c.Ed.InsertRows(c.S, 3, 1);
        Assert.Equal("C3:D5", Areas(c));
        Assert.Equal("C3 D5", Marked(c, "A1:F6"));
        c.Ed.DeleteRows(c.S, 2, 1);
        Assert.Equal("C3:D4", Areas(c));
        c.Ed.DeleteRows(c.S, 2, 2);
        Assert.Empty(c.S.Rules.All);
    }

    [Fact]
    public void Copying()
    {
        var c = New().Fill("A1", "|1|1|1|1/1|5|1|3|1/2|1|9|1|1/3|7|7|7|7/4|1|1|1|9");
        Rules(c, ("B2:C3", OverLeft));
        // Over cells below: the rule gets more cells, it is not repeated.
        c.Ed.Paste(c.Ed.Copy(c.S, Calc.Range("B3:C3")), c.S, Calc.Range("B4:C5"), PasteWhat.Formats);
        Assert.Equal("B2:C5", Areas(c));
        Assert.Equal("B2 C3 B4 C4", Marked(c, "A1:F6"));
        // To the side, the content included.
        c.Ed.Paste(c.Ed.Copy(c.S, Calc.Range("B2:B5")), c.S, Calc.Range("D2"));
        Assert.Equal("B2:D5", Areas(c));
        // Values alone bring no rules, and leave those that are there.
        c.Ed.Paste(c.Ed.Copy(c.S, Calc.Range("B2:B5")), c.S, Calc.Range("E2"), PasteWhat.Values);
        c.Ed.Paste(c.Ed.Copy(c.S, Calc.Range("E2:E5")), c.S, Calc.Range("C2"), PasteWhat.Formulas);
        Assert.Equal("B2:D5", Areas(c));
        // A cell without a rule takes it away.
        c.Ed.Paste(c.Ed.Copy(c.S, Calc.Range("E2")), c.S, Calc.Range("C3:C4"), PasteWhat.Formats);
        Assert.Equal(["B2:D2", "B3:B4", "B5:D5", "D3:D4"], Areas(c).Split(' ').Order());
        Assert.Equal("B2>$A2+B$1", c.S.Rules.All[0].Formulas[0]);
        // When the first cell goes, the formula is written for the new one.
        c.Ed.Paste(c.Ed.Copy(c.S, Calc.Range("E2")), c.S, Calc.Range("B2:D2"), PasteWhat.Formats);
        Assert.Equal("B3>$A3+B$1", c.S.Rules.All[0].Formulas[0]);
        for (var i = 0; i < 5; i++)
        {
            c.Book.History.Undo();
        }
        Assert.Equal("B2:C5", Areas(c));
    }

    [Fact]
    public void CopyingElsewhere()
    {
        var c = New().Fill("A1", "1|5/2|1/3|9");
        c.Ed.AddRule(c.S, [Calc.Range("B1:B3")], new RuleDraft(RuleKind.Formula) { First = "=B1>A1*2", Look = new StyleChange { Fill = Red } });
        c.Ed.AddRule(c.S, [Calc.Range("B1:B3")], new RuleDraft(RuleKind.Bar) { Colors = [new(0x123456)] });
        Assert.Equal("FF0000", Fill(c, "B1"));
        // To the edge of the sheet, where the neighbour the formula looks at is missing: the first rule stays as it was.
        c.Ed.Paste(c.Ed.Copy(c.S, Calc.Range("B1:B3")), c.S, Calc.Range("A5"));
        Assert.Contains("B1>A1*2", c.S.Rules.All.SelectMany(r => r.Formulas));
        Assert.Equal("FF0000", Fill(c, "B1"));
        c.Book.History.Undo();
        // To another sheet and to another workbook, bars and all.
        c.Ed.AddSheet(1, "Másik");
        var other = c.Book.FindSheet("Másik")!;
        c.Ed.Paste(c.Ed.Copy(c.S, Calc.Range("A1:B3")), other, Calc.Range("C5"));
        Assert.Equal("D5:D7 | D5:D7", Areas(c, other));
        Assert.Equal("D5>C5*2", other.Rules.All[1].Formulas[0]);
        Assert.True(other.Rules.All[0].Bar!.HasAxis);
        Assert.Equal("FF0000", Look(c, "D7", other)!.Style.Fill!.Value.Hex);
        PreservationTests.AssertValid(XlsxWriter.Write(c.Book));
        Assert.Equal(2, c.S.Xml.Descendants(FormatRule.X14 + "id").Concat(other.Xml.Descendants(FormatRule.X14 + "id")).Select(e => e.Value).Distinct().Count());

        var d = new Calc("hu-HU");
        d.Ed.Paste(c.Ed.Copy(c.S, Calc.Range("A1:B3")).For(d.Book), d.S, Calc.Range("A1"));
        Assert.Equal("B1:B3 | B1:B3", Areas(d));
        Assert.Equal(("FF0000", "", "FF0000"), (Fill(d, "B1"), Fill(d, "B2"), Fill(d, "B3")));
        Assert.True(d.S.Rules.All[0].Bar!.HasAxis);
        PreservationTests.AssertValid(XlsxWriter.Write(d.Book));

        // Turned over: "the cell on the left" becomes "the cell above".
        c.Ed.Paste(c.Ed.Copy(c.S, Calc.Range("A1:B3")), other, Calc.Range("A20"), PasteWhat.All, true);
        Assert.Contains("A21:C21", Areas(c, other));
        Assert.Contains("A21>A20*2", other.Rules.All.SelectMany(r => r.Formulas));
        Assert.Equal(("FF0000", null, "FF0000"), (Look(c, "A21", other)!.Style.Fill?.Hex, Look(c, "B21", other)!.Style.Fill?.Hex, Look(c, "C21", other)!.Style.Fill?.Hex));
        // A copied sheet has rules of its own.
        c.Ed.DuplicateSheet(c.S);
        PreservationTests.AssertValid(XlsxWriter.Write(c.Book));
    }

    [Fact]
    public void FillingAndMoving()
    {
        var c = New().Fill("A1", "1|5/2|1/3|9/4|4/5|50");
        void Start() => Rules(c, ("B1:B2", "<cfRule type=\"expression\" dxfId=\"0\" priority=\"1\"><formula>B1&gt;$A1*2+$D$1</formula></cfRule>"));
        Start();
        c.Ed.Fill(c.S, Calc.Range("B1:B2"), Calc.Range("B1:B5"));
        Assert.Equal("B1:B5", Areas(c));
        c.Book.History.Undo();
        // Only every second row has it: so has every second one of the filled ones.
        Rules(c, ("B2", "<cfRule type=\"cellIs\" dxfId=\"0\" priority=\"1\" operator=\"lessThan\"><formula>5</formula></cfRule>"));
        c.Ed.Fill(c.S, Calc.Range("B1:B2"), Calc.Range("B1:B5"));
        Assert.Equal("B2 B4", Areas(c));
        c.Book.History.Undo();
        c.Ed.Fill(c.S, Calc.Range("B1:B2"), Calc.Range("B1:E2"));
        Assert.Equal("B2:E2", Areas(c));
        c.Book.History.Undo();

        // Cut cells take their rule along; it still looks at column A, and at D1.
        Start();
        c.Ed.Paste(c.Ed.Cut(c.S, Calc.Range("B1:B2")), c.S, Calc.Range("C2"));
        Assert.Equal("C2:C3", Areas(c));
        Assert.Equal("C2>$A1*2+$D$1", c.S.Rules.All[0].Formulas[0]);
        Assert.Equal("C2", Marked(c, "A1:F6"));
        // A cell that a rule names goes elsewhere: the rule follows.
        c.Ed.Paste(c.Ed.Cut(c.S, Calc.Range("D1")), c.S, Calc.Range("F9"));
        Assert.Equal("C2>$A1*2+$F$9", c.S.Rules.All[0].Formulas[0]);
        // Part of the cells move on, and to another sheet.
        c.Ed.AddSheet(1, "Másik");
        var other = c.Book.FindSheet("Másik")!;
        c.Ed.Paste(c.Ed.Cut(c.S, Calc.Range("C3")), other, Calc.Range("A1"));
        Assert.Equal("C2", Areas(c));
        Assert.Equal("A1", Areas(c, other));
        Assert.Equal("A1>Munka1!$A2*2+Munka1!$F$9", other.Rules.All[0].Formulas[0]);
        Assert.Equal("x14 1", Form(other));
        PreservationTests.AssertValid(XlsxWriter.Write(c.Book));
        for (var i = 0; i < 4; i++)
        {
            c.Book.History.Undo();
        }
        Assert.Equal("B1:B2", Areas(c));
    }

    [Fact]
    public void SortingAndClearing()
    {
        var c = New().Fill("A1", "3/1/2");
        Rules(c, ("A1:A3", "<cfRule type=\"cellIs\" dxfId=\"0\" priority=\"1\" operator=\"greaterThan\"><formula>2</formula></cfRule>"), ("A1:A3", "<cfRule type=\"dataBar\" priority=\"2\"><dataBar><cfvo type=\"min\"/><cfvo type=\"max\"/><color rgb=\"FF638EC6\"/></dataBar></cfRule>"));
        Assert.Equal("FF0000", Fill(c, "A1"));
        c.Ed.Sort(c.S, Calc.Range("A1:A3"), [new Matrix.Sheets.Editing.SortKey(0, false)], false);
        Assert.Equal(("", "FF0000"), (Fill(c, "A1"), Fill(c, "A3")));
        Assert.Equal("A1:A3 | A1:A3", Areas(c));
        // Deleting the content leaves the rules, deleting the look takes them.
        c.Ed.Clear(c.S, [Calc.Range("A2")]);
        Assert.Equal("A1:A3 | A1:A3", Areas(c));
        c.Ed.Clear(c.S, [Calc.Range("A2")], false, true);
        Assert.Equal("A1 A3 | A1 A3", Areas(c));
        c.Ed.Clear(c.S, [Area.Whole], false, true);
        Assert.Empty(c.S.Rules.All);
    }

    [Fact]
    public void FilteredRowsCloseUp()
    {
        var c = New().Fill("A1", "név|szám/a|1/b|2/c|3/d|4");
        Rules(c, ("B2:B3", "<cfRule type=\"cellIs\" dxfId=\"0\" priority=\"1\" operator=\"greaterThan\"><formula>0</formula></cfRule>"), ("B4:B5", "<cfRule type=\"cellIs\" dxfId=\"1\" priority=\"2\" operator=\"greaterThan\"><formula>0</formula></cfRule>"));
        // The second row is hidden by the filter; the copy is a row shorter.
        c.Ed.ToggleFilter(c.S, Calc.Range("A1:B5"));
        c.Ed.SetFilter(c.S, Calc.Range("A1:B5"), null, 0, new FilterChoice { Values = new HashSet<string> { "a", "c", "d" } });
        c.Ed.Paste(c.Ed.Copy(c.S, Calc.Range("A1:B5")), c.S, Calc.Range("D11"));
        Assert.Equal("1 3 4", string.Join(' ', new[] { "E12", "E13", "E14" }.Select(x => c[x])));
        Assert.Contains("E12", Areas(c).Split(" | ")[0]);
        Assert.Contains("E13:E14", Areas(c).Split(" | ")[1]);
    }

    [Fact]
    public void AreasJoin()
    {
        string Joined(string areas) => string.Join(' ', RuleEdit.Join(A1.Ranges(areas)));
        Assert.Equal("A1:C3", Joined("A1 B1:C1 A2:C2 A3:B3 C3"));
        Assert.Equal("A1:A9", Joined("A1:A5 A3:A9"));
        Assert.Equal("A1 C1", Joined("A1 C1"));
        Assert.Equal("A1:B2 D4", Joined("D4 A2:B2 A1 B1"));
    }

    // ---- Speed ----

    /// <summary>Measured by itself: other tests at the same time would be measured, too.</summary>
    [Trait("Category", "Speed")]
    [Collection(nameof(SpeedTests))]
    public class Speed
    {
        [Fact]
        public void LargeRangesAreWorkedOutOnce()
        {
            const int Rows = 60_000;
            var c = New();
            c.Book.History.Run("fill", () =>
            {
                for (var r = 0; r < Rows; r++)
                {
                    c.Book.Put(c.S, r, 0, new Cell((r * 7919L % 100_003) / 10.0, null, 0));
                }
            }, null);
            var kinds = new[]
            {
                "<cfRule type=\"top10\" dxfId=\"0\" priority=\"1\" rank=\"10\" percent=\"1\"/>", "<cfRule type=\"duplicateValues\" dxfId=\"2\" priority=\"2\"/>", "<cfRule type=\"aboveAverage\" dxfId=\"3\" priority=\"3\"/>",
                "<cfRule type=\"colorScale\" priority=\"4\"><colorScale><cfvo type=\"min\"/><cfvo type=\"percentile\" val=\"50\"/><cfvo type=\"max\"/><color rgb=\"FFFF0000\"/><color rgb=\"FFFFFF00\"/><color rgb=\"FF00FF00\"/></colorScale></cfRule>",
                string.Format(CultureInfo.InvariantCulture, Bars, "", "").Replace("priority=\"1\"", "priority=\"5\""),
            };
            Rules(c, [.. kinds.Select(k => ("A:A", k))]);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            // Four hundred screens of forty rows; then an edit, and the first screen again.
            for (var r = 0; r < 16_000; r++)
            {
                Assert.NotNull(c.S.Rules.At(r * 3, 0));
            }
            var scroll = clock.ElapsedMilliseconds;
            clock.Restart();
            c["A1"] = "99999";
            Assert.Equal("FF0000", Fill(c, "A1"));
            Assert.True(scroll < 3000 && clock.ElapsedMilliseconds < 1500, $"{scroll} ms, then {clock.ElapsedMilliseconds} ms");
        }
    }
}
