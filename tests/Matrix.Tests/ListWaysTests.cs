// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Xunit;

namespace Matrix.Tests;

/// <summary>
/// Filtering, sorting, pasting and filling in all their ways. What Excel does stands in the samples (<see cref="FilterTests"/>, <see cref="ExcelMacroTests"/>); here is what
/// concerns this program alone, and what macros cannot reach.
/// </summary>
public class ListWaysTests
{
    private static Area R(string a) => Calc.Range(a);

    private static string Seen(Calc c, int last) => string.Join(',', Enumerable.Range(2, last - 1).Where(r => !c.S.Cells.Props(r - 1).Hidden));

    private static string Row(Calc c, string cells) => string.Join('|', Calc.Range(cells) is var a ? Enumerable.Range(a.Row1, a.Rows).SelectMany(r => Enumerable.Range(a.Col1, a.Cols).Select(k => Calc.Text(c.S.ValueAt(r, k)))) : []);

    private static string Formula(Calc c, string cell) => Calc.At(cell) is var (r, k) && c.S.Cells.Get(r, k)?.Formula is { } f ? f.Display(r, k, c.Ed.Syntax) : "";

    // ---- Filters ----

    [Fact]
    public void ALongerListIsFilteredToItsEnd()
    {
        var c = new Calc().Fill("A1", "n/1/2/3");
        c.Ed.ToggleFilter(c.S, R("A1:A4"));
        c.Ed.SetFilter(c.S, R("A1:A4"), null, 0, new FilterChoice { Top = new TopChoice(2) });
        Assert.Equal("3,4", Seen(c, 4));
        c["A5"] = "9";
        c["A6"] = "8";
        // What is typed below it is only looked at when it is filtered again; then the limit is worked out anew.
        c.Ed.Refilter(c.S);
        Assert.Equal("A1:A6", A1.Range(c.S.FilterArea!.Value));
        Assert.Equal("5,6", Seen(c, 6));
        c.Book.History.Undo();
        Assert.Equal("3,4,5,6", Seen(c, 6));
        // The other way round it is as before, and rows below everything are never hidden.
        c.Ed.ToggleFilter(c.S, R("A1"));
        c.Ed.ToggleFilter(c.S, R("A1:A500000"));
        c.Ed.SetFilter(c.S, R("A1:A500000"), null, 0, new FilterChoice { Values = ["1"] });
        Assert.Equal("2", Seen(c, 6));
        Assert.False(c.S.Cells.Props(100).Hidden);
    }

    [Fact]
    public void WhatCannotBeRankedIsRefused()
    {
        var c = new Calc().Fill("A1", "n/a/b");
        c.Ed.ToggleFilter(c.S, R("A1:A3"));
        string Refused(FilterChoice choice) => Assert.Throws<EditRefusedException>(() => c.Ed.SetFilter(c.S, R("A1:A3"), null, 0, choice)).Key;
        Assert.Equal("refused.filterNoNumbers", Refused(new FilterChoice { Top = new TopChoice(3) }));
        Assert.Equal("refused.filterNoNumbers", Refused(new FilterChoice { Period = FilterChoice.BelowAverage }));
        Assert.Equal("refused.filterCount", Refused(new FilterChoice { Top = new TopChoice(0) }));
        Assert.Equal("refused.filterCount", Refused(new FilterChoice { Top = new TopChoice(501) }));
        Assert.Equal("2,3", Seen(c, 3));
        // An error among the numbers is none of them.
        c["A2"] = "=1/0";
        c["A3"] = "5";
        c.Ed.SetFilter(c.S, R("A1:A3"), null, 0, new FilterChoice { Top = new TopChoice(1) });
        Assert.Equal("3", Seen(c, 3));
    }

    [Fact]
    public void DaysAreChosenByYearsMonthsAndMoments()
    {
        var c = new Calc("hu-HU").Fill("A1", "Nap/2023.05.01/2024.01.15/2024.01.15 13:30/2024.02.01/szöveg//45306");
        c.Ed.ToggleFilter(c.S, R("A1:A8"));
        string With(params DayPart[] days)
        {
            c.Ed.SetFilter(c.S, R("A1:A8"), null, 0, new FilterChoice { Values = [], Days = days });
            return Seen(c, 8);
        }
        Assert.Equal("3,4,5", With(new DayPart(2024)));
        Assert.Equal("2,3,4", With(new DayPart(2023), new DayPart(2024, 1)));
        Assert.Equal("4", With(new DayPart(2024, 1, 15, 13)));
        Assert.Equal("3", With(new DayPart(2024, 1, 15, 0, 0, 0)));
        // Of the day only one moment is to be seen: neither ticked nor empty.
        var content = c.Ed.FilterContentOf(c.S, R("A1:A8"), c.S.Filters.Single().Filter, 0);
        Assert.Equal("45047 False|45306 |45323 False", string.Join('|', content.Days.Select(d => $"{d.Serial} {d.Shown}")));
        Assert.True(content is { HasBlanks: true, HasNumbers: true } && content.Values.Count == 2);
        // Chosen by its text, a day without a time does not mean the same day at half past one.
        c.Ed.SetFilter(c.S, R("A1:A8"), null, 0, new FilterChoice { Values = ["2024. 01. 15."] });
        Assert.Equal("3", Seen(c, 8));
        c.Ed.SetFilter(c.S, R("A1:A8"), null, 0, new FilterChoice { Values = ["szöveg"], Blanks = true, Days = [new DayPart(2024, 2)] });
        Assert.Equal("5,6,7", Seen(c, 8));
        PreservationTests.AssertValid(XlsxWriter.Write(c.Book));
    }

    [Fact]
    public void AWorkbookThatCountsFrom1904KnowsItsDays()
    {
        var book = XlsxReader.Read(DateSample(), System.Globalization.CultureInfo.GetCultureInfo("en-US"));
        book.Now = () => new DateTime(2026, 12, 22);
        Assert.True(book.Date1904);
        var ed = new Editor(book);
        var s = book.Sheets[0];
        ed.ToggleFilter(s, R("A1:A3"));
        ed.SetFilter(s, R("A1:A3"), null, 0, new FilterChoice { Period = "thisMonth" });
        Assert.Equal((false, true), (s.Cells.Props(1).Hidden, s.Cells.Props(2).Hidden));
        var kind = s.Filters.Single().Filter.Descendants().Single(e => e.Name.LocalName == "dynamicFilter");
        // 1 December 2026, in the days of the workbook.
        Assert.Equal("44895", (string?)kind.Attribute("val"));
        ed.SetFilter(s, R("A1:A3"), null, 0, new FilterChoice { Values = [], Days = [new DayPart(2025)] });
        Assert.Equal((true, false), (s.Cells.Props(1).Hidden, s.Cells.Props(2).Hidden));
    }

    /// <summary>10 December 2026 and 5 May 2025, counted from 1904.</summary>
    private static byte[] DateSample()
    {
        var c = new Calc();
        c["A1"] = "Day";
        c["A2"] = "44904";
        c["A3"] = "44320";
        c.Ed.SetStyle(c.S, [R("A2:A3")], new StyleChange { Format = "yyyy-mm-dd" });
        var package = Matrix.Common.Ooxml.OoxmlPackage.Read(XlsxWriter.Write(c.Book));
        var name = package.PartNames.Single(p => p.EndsWith("workbook.xml", StringComparison.Ordinal));
        var xml = package.Xml(name)!;
        var pr = xml.Element(Sheet.Ns + "workbookPr");
        if (pr is null)
        {
            xml.AddFirst(pr = new System.Xml.Linq.XElement(Sheet.Ns + "workbookPr"));
        }
        pr.SetAttributeValue("date1904", 1);
        package.Set(name, xml);
        return package.ToBytes();
    }

    [Fact]
    public void ColoursOfAColumnAreListed()
    {
        var c = new Calc().Fill("A1", "n/1/2/3/4/5/6");
        c.Ed.SetStyle(c.S, [R("A2:A4")], new StyleChange { Fill = 0xFF0000 });
        c.Ed.SetStyle(c.S, [R("A5")], new StyleChange { Fill = 0x00FF00 });
        c.Ed.AddRule(c.S, [R("A2:A7")], new RuleDraft(RuleKind.Cell) { Comparison = Comparison.Greater, First = "5", Look = new StyleChange { Fill = 0x0000FF, Color = 0xFFFFFF } });
        c.Ed.ToggleFilter(c.S, R("A1:A7"));
        FilterContent Content() => c.Ed.FilterContentOf(c.S, R("A1:A7"), c.S.Filters.Single().Filter, 0);
        Assert.Equal("FF0000|0000FF|00FF00|none / FFFFFF|none", string.Join(" / ", Content().Colors.GroupBy(x => x.OfText).Select(g => string.Join('|', g.Select(x => x.Color?.Hex ?? "none")))));
        // What a rule colours has that colour, whatever is under it.
        c.Ed.SetFilter(c.S, R("A1:A7"), null, 0, new FilterChoice { Color = new ColorChoice(new Rgb(0x0000FF)) });
        Assert.Equal("7", Seen(c, 7));
        c["A2"] = "9";
        c.Ed.Refilter(c.S);
        Assert.Equal("2,7", Seen(c, 7));
        c.Ed.SetFilter(c.S, R("A1:A7"), null, 0, new FilterChoice { Color = new ColorChoice(new Rgb(0xFFFFFF), true) });
        Assert.Equal("2,7", Seen(c, 7));
        PreservationTests.AssertValid(XlsxWriter.Write(c.Book));
    }

    // ---- Sorting ----

    [Fact]
    public void ColumnsAreSortedWithTheirFormulas()
    {
        var c = new Calc();
        c.Fill("A1", "name|d|b|a").Fill("A2", "x|1|3|2");
        c["B3"] = "=B2*2";
        c["C3"] = "=C2+$B2";
        c["D3"] = "=SUM(B2:D2)";
        c.Ed.SetNote(c.S, new CellPos(0, 1), "of d");
        c.Ed.Sort(c.S, R("A1:D3"), [new Matrix.Sheets.Editing.SortKey(0, false)], true, true);
        Assert.Equal("name|a|b|d|x|2|3|1", Row(c, "A1:D2"));
        // What looks at its own column goes on doing so, what looks at others stays with the cells it meant.
        Assert.Equal("=D2*2|=SUM(B2:D2)|6|5|2", $"{Formula(c, "D3")}|{Formula(c, "B3")}|{c["B3"]}|{c["C3"]}|{c["D3"]}");
        Assert.NotNull(c.S.Notes.At(0, 3));
        c.Book.History.Undo();
        Assert.Equal("name|d|b|a", Row(c, "A1:D1"));
        var t = new Calc().Fill("A1", "a|b/2|1");
        t.Ed.MakeTable(t.S, R("A1:B2"), true);
        Assert.Equal("refused.sortAcrossTable", Assert.Throws<EditRefusedException>(() => t.Ed.Sort(t.S, R("A1:B2"), [new Matrix.Sheets.Editing.SortKey(1, false)], false, true)).Key);
    }

    [Theory]
    [InlineData("co-op/coop/con/coz/co'op", "con|coop|co'op|co-op|coz")]
    [InlineData("a-b/ab/aa/ac/a'b", "aa|ab|a'b|a-b|ac")]
    [InlineData("-5x/2x/6x", "2x|-5x|6x")]
    public void HyphensAndApostrophesCountLast(string words, string expected)
    {
        var c = new Calc().Fill("A1", words);
        var last = words.Split('/').Length;
        c.Ed.Sort(c.S, R($"A1:A{last}"), [new Matrix.Sheets.Editing.SortKey(0, false)], false);
        Assert.Equal(expected, Row(c, $"A1:A{last}"));
        // The formulas say the same.
        c["C1"] = "=\"a-b\"<\"ab\"";
        c["C2"] = "=\"a-b\"<\"ac\"";
        c["C3"] = "=\"a-b\"=\"ab\"";
        Assert.Equal("FALSE|TRUE|FALSE", $"{c["C1"]}|{c["C2"]}|{c["C3"]}");
    }

    // ---- Pasting ----

    [Fact]
    public void PartsOfTheCopyArePasted()
    {
        var c = new Calc();
        c["A1"] = "5";
        c.Ed.SetStyle(c.S, [R("A1")], new StyleChange { Format = "0.00", Bold = true, Left = new Edge(LineStyle.Thin, null) });
        c.Ed.SetNote(c.S, new CellPos(0, 0), "note");
        c.Ed.SetCheck(c.S, null, [R("A1")], new CheckDraft(CheckKind.List) { Items = ["5", "6"] });
        c.Ed.SetWidth(c.S, 0, 0, 30);
        CellStyle Look(string cell) => c.Book.Styles[c.S.StyleAt(Calc.At(cell).Row, Calc.At(cell).Col)];
        var clip = c.Ed.Copy(c.S, R("A1"));
        // Afterwards the original changes; what is pasted is what was copied.
        c.Ed.SetWidth(c.S, 0, 0, 8);

        c["C1"] = "1";
        c.Ed.Paste(clip, c.S, R("C1"), new PasteHow(PasteWhat.Notes));
        Assert.Equal(("1", true, false), (c["C1"], c.S.Notes.At(0, 2) is not null, Look("C1").Bold));
        c.Ed.Paste(clip, c.S, R("D1"), new PasteHow(PasteWhat.Checks));
        Assert.Equal(("", true), (c["D1"], c.S.Checks.At(0, 3) is not null));
        c.Ed.Paste(clip, c.S, R("E1:F1"), new PasteHow(PasteWhat.Widths));
        Assert.Equal(("", 30.0, 30.0), (c["E1"], c.S.ColumnAt(4)!.Width, c.S.ColumnAt(5)!.Width));
        c.Ed.Paste(clip, c.S, R("G1"), new PasteHow(PasteWhat.WithWidths));
        Assert.Equal(("5.00", 30.0, true), (c.Ed.Shown(c.S, 0, 6), c.S.ColumnAt(6)!.Width, c.S.Notes.At(0, 6) is not null));
        c.Ed.SetBorders(c.S, [R("H1")], BorderKind.Bottom, LineStyle.Double, null);
        c.Ed.Paste(clip, c.S, R("H1"), new PasteHow(PasteWhat.ButBorders));
        Assert.Equal((true, LineStyle.Double, false), (Look("H1").Bold, Look("H1").Bottom.Style, Look("H1").Left.Visible));
        c.Ed.Paste(clip, c.S, R("I1"), new PasteHow(PasteWhat.ValuesAndNumbers));
        Assert.Equal(("5.00", false), (c.Ed.Shown(c.S, 0, 8), Look("I1").Bold));
        // The looks of cells stay when only values are pasted, also where the column has looks of its own.
        c.Ed.SetStyle(c.S, [R("M:M")], new StyleChange { Fill = 0xFF0000 });
        c.Ed.SetStyle(c.S, [R("M2")], new StyleChange { Fill = -1 });
        c["M2"] = "4";
        c.Ed.Paste(c.Ed.Copy(c.S, R("K1:K2")), c.S, R("M1:M2"), new PasteHow(PasteWhat.Values));
        Assert.Equal((0xFF0000, (Rgb?)null, ""), (Look("M1").Fill!.Value.Value, Look("M2").Fill, c["M2"]));
        // Empty cells of the copy leave notes alone as well.
        c.Ed.SetNote(c.S, new CellPos(1, 13), "stays");
        c.Ed.SetNote(c.S, new CellPos(0, 13), "goes");
        c.Ed.Paste(c.Ed.Copy(c.S, R("A1:A2")), c.S, R("N1"), new PasteHow { SkipBlanks = true });
        Assert.Equal(("5", "note", "stays"), (c["N1"], c.S.Notes.At(0, 13)!.AllText, c.S.Notes.At(1, 13)!.AllText));
        // Pasting checks from a cell without one takes away what is there.
        c.Ed.Paste(c.Ed.Copy(c.S, R("K1")), c.S, R("D1"), new PasteHow(PasteWhat.Checks));
        Assert.Null(c.S.Checks.At(0, 3));
        PreservationTests.AssertValid(XlsxWriter.Write(c.Book));
    }

    [Fact]
    public void SumsArePastedOverWholeColumnsAndFilteredRows()
    {
        var c = new Calc().Fill("A1", "1/2/3").Fill("C1", "10/20/30/40");
        c.Ed.Paste(c.Ed.Copy(c.S, R("A:A")), c.S, R("C:C"), new PasteHow(PasteWhat.Values) { Sum = PasteSum.Multiply });
        Assert.Equal("10|40|90|0", Row(c, "C1:C4"));
        Assert.Equal(7, c.S.Cells.Count);

        // A single number for what is to be seen of a filtered list.
        c = new Calc().Fill("A1", "n|v/1|100/2|200/1|300").Fill("D1", "2");
        c.Ed.ToggleFilter(c.S, R("A1:B4"));
        c.Ed.SetFilter(c.S, R("A1:B4"), null, 0, new FilterChoice { Values = ["1"] });
        c.Ed.Paste(c.Ed.Copy(c.S, R("D1")), c.S, R("B2:B4"), new PasteHow(PasteWhat.Values) { Sum = PasteSum.Multiply });
        Assert.Equal("200|200|600", Row(c, "B2:B4"));
        c.Book.History.Undo();
        Assert.Equal("100|200|300", Row(c, "B2:B4"));
    }

    [Fact]
    public void SumsWithFormulasStayFormulas()
    {
        var c = new Calc("hu-HU");
        c["A1"] = "=B1*2";
        c["A2"] = "-3";
        c["A3"] = "1,5";
        c["B1"] = "4";
        c["D1"] = "=5+E1";
        c["D2"] = "=7";
        c["D3"] = "'2,5";
        c.Ed.Paste(c.Ed.Copy(c.S, R("A1:A3")), c.S, R("D1"), new PasteHow(PasteWhat.Formulas) { Sum = PasteSum.Subtract });
        Assert.Equal("=(5+E1)-(E1*2)|=(7)--3|10", $"{Formula(c, "D1")}|{Formula(c, "D2")}|{c["D2"]}");
        // Texts are read in the language of the workbook.
        Assert.Equal("1", c["D3"]);
        // The parts of an array formula become formulas of their own, as in Excel.
        c["G1"] = "10";
        c.Ed.Paste(c.Ed.Copy(c.S, R("A1:A3")), c.S, R("G1"), new PasteHow(PasteWhat.Values) { Sum = PasteSum.Divide, Turned = true });
        Assert.Equal("1.25", c["G1"]);
        PreservationTests.AssertValid(XlsxWriter.Write(c.Book));
    }

    [Fact]
    public void LinksFollowTheirCells()
    {
        var c = new Calc();
        c["A1"] = "2026-01-05";
        c["B1"] = "x";
        var other = c.Ed.AddSheet(1);
        c.Ed.Paste(c.Ed.Copy(c.S, R("A1:B1")), other, R("C3"), new PasteHow(PasteWhat.ValuesAndNumbers) { Linked = true });
        string At(string cell) => Calc.At(cell) is var (r, k) ? c.Ed.Shown(other, r, k) : "";
        Assert.Equal((c.Ed.Shown(c.S, 0, 0), "x"), (At("C3"), At("D3")));
        c["A1"] = "2026-01-06";
        Assert.Equal(c.Ed.Shown(c.S, 0, 0), At("C3"));
        Assert.Equal("=Sheet1!A1", other.Cells.Get(2, 2)!.Formula!.Display(2, 2, c.Ed.Syntax));
        c.Ed.Paste(c.Ed.Copy(c.S, R("A1")), c.S, R("D5:D6"), new PasteHow { Linked = true });
        Assert.Equal("=$A$1|=$A$1", $"{Formula(c, "D5")}|{Formula(c, "D6")}");
        var foreign = new Calc();
        Assert.Equal("refused.linkElsewhere", Assert.Throws<EditRefusedException>(() => foreign.Ed.Paste(c.Ed.Copy(c.S, R("A1")), foreign.S, R("A1"), new PasteHow { Linked = true })).Key);
        Assert.Equal("refused.cutSpecial", Assert.Throws<EditRefusedException>(() => c.Ed.Paste(c.Ed.Cut(c.S, R("A1")), c.S, R("D9"), new PasteHow(PasteWhat.Values))).Key);
    }

    // ---- Filling ----

    [Theory]
    [InlineData("Q1", "Q2|Q3|Q4|Q1")]
    [InlineData("Quarter 3", "Quarter 4|Quarter 1|Quarter 2|Quarter 3")]
    [InlineData("May", "June|July|August|September")]
    [InlineData("monday", "tuesday|wednesday|thursday|friday")]
    [InlineData("Dec", "Jan|Feb|Mar|Apr")]
    [InlineData("12 pieces", "13 pieces|14 pieces|15 pieces|16 pieces")]
    [InlineData("SZ-2026000129", "SZ-2026000130|SZ-2026000131|SZ-2026000132|SZ-2026000133")]
    [InlineData("0.1", "0.1|0.1|0.1|0.1")]
    public void EnglishWordsGoOn(string first, string rest)
    {
        var c = new Calc();
        c["A1"] = first;
        c.Ed.Fill(c.S, R("A1"), R("A1:A5"));
        Assert.Equal(rest, Row(c, "A2:A5"));
    }

    [Fact]
    public void AShortNameGoesOnWithShortOnes()
    {
        var c = new Calc();
        // "May" is both a long and a short name: its neighbour decides.
        c["A1"] = "Apr";
        c["A2"] = "May";
        c.Ed.Fill(c.S, R("A1:A2"), R("A1:A4"));
        c["B1"] = "April";
        c["B2"] = "May";
        c.Ed.Fill(c.S, R("B1:B2"), R("B1:B4"));
        Assert.Equal("Jun|June|Jul|July", $"{c["A3"]}|{c["B3"]}|{c["A4"]}|{c["B4"]}");
        c["C1"] = "0.1";
        c["C2"] = "0.2";
        c.Ed.Fill(c.S, R("C1:C2"), R("C1:C9"));
        Assert.Equal(0.3, c.S.Cells.Get(2, 2)!.Constant.Number);
        Assert.Equal(0.9, c.S.Cells.Get(8, 2)!.Constant.Number);
    }

    /// <summary>Recordings made before there were so many ways are the same text as before: the user is not asked about them again.</summary>
    [Fact]
    public void OldRecordingsStayAsTheyWere()
    {
        var c = new Calc();
        c.Fill("A1", "n|v/2|1/1|2");
        var recording = MacroTests.Record(c, () =>
        {
            c.Ed.Sort(c.S, R("A1:B3"), [new Matrix.Sheets.Editing.SortKey(0, false)], true);
            c.Ed.Paste(c.Ed.Copy(c.S, R("A1:B3")), c.S, R("D1"));
            c.Ed.Fill(c.S, R("A3"), R("A3:A5"));
            c.Ed.ToggleFilter(c.S, R("A1"));
            c.Ed.SetFilter(c.S, c.S.FilterArea!.Value, null, 0, new FilterChoice { Values = ["1"] });
        });
        Assert.Equal(5, recording.Steps.Count);
        var text = recording.ToText();
        foreach (var word in new[] { "order", "color", "across", "matchCase", "textAsNumbers", "sum", "skipBlanks", "linked", "how", "days", "top", "period", "isPlain" })
        {
            Assert.DoesNotContain($"\"{word}\"", text, StringComparison.Ordinal);
        }
    }
}
