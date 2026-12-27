// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Charts;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;
using Matrix.Sheets.Pivots;
using Xunit;
using static Matrix.Tests.PivotTests;

namespace Matrix.Tests;

public class PivotTests
{
    internal static readonly CultureInfo Hu = CultureInfo.GetCultureInfo("hu-HU");

    internal static (Workbook Book, Editor Ed) Open(byte[] bytes)
    {
        var book = XlsxReader.Read(bytes, Hu);
        return (book, new Editor(book));
    }

    private static void Set(Editor ed, string sheet, string cell, string text)
    {
        var (r, c) = Calc.At(cell);
        ed.SetInput(ed.Book.FindSheet(sheet)!, r, c, text);
    }

    /// <summary>The cells of a sheet as lines of text, numbers as they are.</summary>
    internal static string Picture(Sheet sheet)
    {
        var used = sheet.UsedArea;
        return string.Join("\n", Enumerable.Range(0, used.Rows).Select(r => string.Join("|", Enumerable.Range(0, used.Cols).Select(c => Calc.Text(sheet.ValueAt(r, c)))).TrimEnd('|')));
    }

    internal static PivotTable Only(Workbook book) => Assert.Single(book.Sheets.SelectMany(s => s.Pivots.All));

    internal static byte[] Saved(Workbook book)
    {
        var file = XlsxWriter.Write(book);
        XlsxWriter.Verify(book, file);
        PreservationTests.AssertValid(file);
        return file;
    }

    internal static string Reason(Editor ed, PivotTable table) => ed.PivotProblem(table) is { } e ? e.Key + "(" + string.Join(",", e.Args) + ")" : "";

    private static XElement Definition(byte[] file, string part = "xl/pivotTables/pivotTable1.xml") => OoxmlPackage.Read(file).Xml(part)!;

    // ---- Tables that come with a file ----

    /// <summary>The words of Excel 2024 for the same columns. What it does not say must not be said: that made it take the file for damaged.</summary>
    [Theory]
    [InlineData("1|2|3|4", "containsSemiMixedTypes=0 containsString=0 containsNumber=1 containsInteger=1")]
    [InlineData("1,5|2|3|4", "containsSemiMixedTypes=0 containsString=0 containsNumber=1")]
    [InlineData("D|D|D|D", "containsSemiMixedTypes=0 containsNonDate=0 containsDate=1 containsString=0")]
    [InlineData("1|2|D|4", "containsSemiMixedTypes=0 containsDate=1 containsString=0 containsMixedTypes=1")]
    [InlineData("1|2|x|4", "containsMixedTypes=1 containsNumber=1 containsInteger=1")]
    [InlineData("1||3|4", "containsString=0 containsBlank=1 containsNumber=1 containsInteger=1")]
    [InlineData("D||D|D", "containsNonDate=0 containsDate=1 containsString=0 containsBlank=1")]
    [InlineData("D|x|D|D", "containsDate=1 containsMixedTypes=1")]
    [InlineData("a||b|c", "containsBlank=1")]
    [InlineData("a|b|c|d", "")]
    [InlineData("1|=1/0|3|4", "containsMixedTypes=1 containsNumber=1 containsInteger=1")]
    [InlineData("D|=1/0|D|D", "containsDate=1 containsMixedTypes=1")]
    [InlineData("a|=1/0|b|c", "")]
    [InlineData("1|IGAZ|3|4", "containsMixedTypes=1 containsNumber=1 containsInteger=1")]
    [InlineData("IGAZ|HAMIS|IGAZ|IGAZ", "")]
    [InlineData("IGAZ|x|HAMIS|y", "")]
    [InlineData("1|D|x|", "containsDate=1 containsBlank=1 containsMixedTypes=1")]
    [InlineData("1|D||4", "containsDate=1 containsString=0 containsBlank=1 containsMixedTypes=1")]
    [InlineData("1|IGAZ|D|4", "containsDate=1 containsMixedTypes=1")]
    public void MixedColumnsAreDescribedAsExcelDescribesThem(string values, string words)
    {
        var c = new Calc("hu-HU").Fill("A1", "Mi|Kevert/a/b/c/d");
        foreach (var (v, i) in values.Split('|').Select((v, i) => (v, i)))
        {
            c["B" + (i + 2)] = v == "D" ? $"2026.03.0{i + 1}" : v;
        }
        c.Ed.AddPivot(c.Ed.PivotSourceOf(new ListPlace(c.S, Calc.Range("A1:B5"), true)), new PivotPlan { Rows = [new PivotBy(0)], Values = [new PivotAsk(1, PivotFunction.Count)] }, "Kimutatás");
        var file = XlsxWriter.Write(c.Book);
        PreservationTests.AssertValid(file);
        var items = OoxmlPackage.Read(file).Xml("xl/pivotCache/pivotCacheDefinition1.xml")!.Descendants().Where(e => e.Name.LocalName == "sharedItems").ElementAt(1);
        Assert.Equal(words.Split(' ', StringSplitOptions.RemoveEmptyEntries).Order(), items.Attributes().Where(a => a.Name.LocalName.StartsWith("contains", StringComparison.Ordinal)).Select(a => $"{a.Name.LocalName}={a.Value}").Order());
        Assert.Equal(words.Contains("containsNumber"), items.Attribute("minValue") is not null);
        Assert.Equal(words.Contains("containsDate"), items.Attribute("minDate") is not null);
    }

    /// <summary>A result that has no room (#SPILL!) is an error Excel does not know among the data of a pivot table: the whole file would be a damaged one (seen with it).</summary>
    [Fact]
    public void NewerErrorsAreOrdinaryOnesInItsData()
    {
        var c = new Calc("hu-HU").Fill("A1", "Mi|Mennyi/a|1/b|2/c|3/d|4");
        c["A2"] = "=SORSZÁMLISTA(2)";
        c["A4"] = "=1+\"x\"";
        c.Ed.AddPivot(c.Ed.PivotSourceOf(new ListPlace(c.S, Calc.Range("A1:B5"), true)), new PivotPlan { Rows = [new PivotBy(0)], Values = [new PivotAsk(1)] }, "Kimutatás");
        var file = XlsxWriter.Write(c.Book);
        PreservationTests.AssertValid(file);
        var errors = OoxmlPackage.Read(file).Xml("xl/pivotCache/pivotCacheDefinition1.xml")!.Descendants().Where(e => e.Name.LocalName == "e").Select(e => (string?)e.Attribute("v"));
        Assert.Equal(["#VALUE!"], errors);
        c.Ed.RefreshPivot(c.Book.Sheets.SelectMany(s => s.Pivots.All).Single());
    }

    [Fact]
    public void ExcelsOwnTablesAreUnderstood()
    {
        foreach (var file in new[] { FullSample.Build(), PivotSample.Build(PivotSample.Compact), PivotSample.Build(PivotSample.ByMonth) })
        {
            var (book, ed) = Open(file);
            Assert.Equal("", Reason(ed, Only(book)));
            Assert.False(ed.IsPivotOld(Only(book)));
            PreservationTests.AssertValid(file);
        }
    }

    [Fact]
    public void RefreshingWithoutAChangeWritesTheSame()
    {
        foreach (var file in new[] { FullSample.Build(), PivotSample.Build(PivotSample.Compact), PivotSample.Build(PivotSample.ByMonth) })
        {
            var (book, ed) = Open(file);
            var table = Only(book);
            var picture = Picture(table.Sheet);
            ed.RefreshPivot(table);
            Assert.Equal(picture, Picture(table.Sheet));
            var saved = Saved(book);
            // The definition comes out as it was, down to the lines for each row; so does the copy of the data, but for the date.
            Assert.Equal(Definition(file).ToString(), Definition(saved).ToString());
            Assert.Equal(Definition(file, "xl/pivotCache/pivotCacheRecords1.xml").ToString(), Definition(saved, "xl/pivotCache/pivotCacheRecords1.xml").ToString());
            XElement a = Definition(file, "xl/pivotCache/pivotCacheDefinition1.xml"), b = Definition(saved, "xl/pivotCache/pivotCacheDefinition1.xml");
            a.SetAttributeValue("refreshedDate", null);
            b.SetAttributeValue("refreshedDate", null);
            Assert.Equal(a.ToString(), b.ToString());
        }
    }

    /// <summary>Many choose whole columns, so that new rows are in it at once. The empty rows below are then a group of their own, "(üres)", as in Excel.</summary>
    [Fact]
    public void TheListMayBeWholeColumns()
    {
        var sample = PivotSample.Compact;
        sample = sample with { Cache = sample.Cache.Replace("ref=\"A1:D9\"", "ref=\"A:D\"", StringComparison.Ordinal) };
        var (book, ed) = Open(PivotSample.Build(sample));
        Assert.Equal("", Reason(ed, Only(book)));
        // How many of the empty rows were counted is no change of the data.
        Assert.False(ed.IsPivotOld(Only(book)));
        ed.RefreshPivot(Only(book));
        (book, ed) = Open(Saved(book));
        Assert.Equal("", Reason(ed, Only(book)));
        Assert.False(ed.IsPivotOld(Only(book)));
        Assert.Contains("Végösszeg|36.5|23||59.5", Picture(Only(book).Sheet), StringComparison.Ordinal);
        Set(ed, "Adatok", "A10", "Dél");
        Set(ed, "Adatok", "B10", "alma");
        Set(ed, "Adatok", "C10", "2026");
        Set(ed, "Adatok", "D10", "1");
        Assert.True(ed.IsPivotOld(Only(book)));
        ed.RefreshPivot(Only(book));
        var now = Picture(Only(book).Sheet);
        Assert.Contains("Dél||1||1\nalma||1||1\nKelet", now, StringComparison.Ordinal);
        Assert.Contains("(üres)\n(üres)\nVégösszeg|36.5|24||60.5", now, StringComparison.Ordinal);
        Assert.Contains("ref=\"A:D\"", Definition(Saved(book), "xl/pivotCache/pivotCacheDefinition1.xml").ToString(), StringComparison.Ordinal);
        Assert.Equal("", Reason(ed, Only(book)));
    }

    [Fact]
    public void ACompactTableIsRefreshed()
    {
        var (book, ed) = Open(PivotSample.Build(PivotSample.Compact));
        Set(ed, "Adatok", "D2", "100");       // Nyugat, alma, 2025
        Set(ed, "Adatok", "B9", "barack");    // szilva has gone
        Set(ed, "Adatok", "A10", "Dél");      // a new row right below the list
        Set(ed, "Adatok", "B10", "alma");
        Set(ed, "Adatok", "C10", "2027");
        Set(ed, "Adatok", "D10", "1");
        var table = Only(book);
        Assert.True(ed.IsPivotOld(table));
        var done = ed.RefreshPivot(table);
        Assert.Equal(1, done.Grown);
        Assert.Equal(string.Join("\n",
            "", "",
            "Összeg / Ár|Oszlopcímkék",
            "Sorcímkék|2025|2026|2027|Végösszeg",
            "Dél|||1|1",
            "alma|||1|1",
            "Kelet|22.5|13||35.5",
            "alma|20|8||28",
            "körte|2.5|5||7.5",
            "Nyugat|104|10||114",
            "alma|100|3||103",
            "barack|4|||4",
            "körte||7||7",
            "Végösszeg|126.5|23|1|150.5"), Picture(done.Table.Sheet));
        Assert.Equal("A3:E14", A1.Range(done.Table.Body));
        Assert.False(ed.IsPivotOld(done.Table));
        var saved = Saved(book);
        var (again, ed2) = Open(saved);
        Assert.Equal("", Reason(ed2, Only(again)));
        Assert.Contains("ref=\"A1:D10\"", Definition(saved, "xl/pivotCache/pivotCacheDefinition1.xml").ToString());
        // The item that has gone is still known, and marked.
        Assert.Contains("<s v=\"szilva\" u=\"1\" />", Definition(saved, "xl/pivotCache/pivotCacheDefinition1.xml").ToString());
        Assert.Contains("m=\"1\" x=\"2\"", Definition(saved).ToString());
        while (book.History.CanUndo)
        {
            book.History.Undo();
        }
        Assert.Equal(Definition(PivotSample.Build(PivotSample.Compact)).ToString(), Definition(Saved(book)).ToString());
    }

    [Fact]
    public void ATableByMonthIsRefreshed()
    {
        var (book, ed) = Open(PivotSample.Build(PivotSample.ByMonth));
        Set(ed, "Adatok", "A8", "2024.02.29");
        Set(ed, "Adatok", "B8", "étel");
        Set(ed, "Adatok", "C8", "Sarki");
        Set(ed, "Adatok", "D8", "1000");
        Set(ed, "Adatok", "C2", "Nagy");
        var done = ed.RefreshPivot(Only(book));
        Assert.Equal(string.Join("\n",
            "Bolt|Sarki", "",
            "Évek|Dátum|Összeg / Ár|Darab / Ár",
            "2024|febr|1000|1",
            "2024 összesen||1000|1",
            "2025|nov|50|1",
            "2025 összesen||50|1",
            "2026|jan|30|1",
            "|márc|10|1",
            "2026 összesen||40|2",
            "Végösszeg||1090|4"), Picture(done.Table.Sheet));
        var (again, ed2) = Open(Saved(book));
        Assert.Equal("", Reason(ed2, Only(again)));
        Assert.Equal(Picture(done.Table.Sheet), Picture(again.FindSheet("Kimutatás")!));
    }

    [Fact]
    public void TheRestOfTheFileStays()
    {
        var file = FullSample.Build(true);
        var (book, ed) = Open(file);
        Set(ed, "Adatok", "B2", "100");
        Set(ed, "Adatok", "A4", "narancs");
        ed.RefreshPivot(Only(book));
        Assert.Equal("Sorcímkék|Összeg / Darab\nalma|100\nkörte|5\nnarancs|4\nszilva|10\nVégösszeg|119", Picture(Only(book).Sheet).Trim('\n'));
        var saved = XlsxWriter.Write(book, XlsxKind.MacroWorkbook);
        XlsxWriter.Verify(book, saved);
        PreservationTests.AssertValid(saved);
        var home = Only(book).Sheet.Part!;
        Assert.Empty(PreservationTests.Differences(file, saved, home, "xl/worksheets/sheet2.xml", "xl/tables/table1.xml", "xl/charts/chart2.xml", "xl/worksheets/sheet1.xml",
            "xl/pivotTables/pivotTable1.xml", "xl/pivotCache/pivotCacheDefinition1.xml", "xl/pivotCache/pivotCacheRecords1.xml"));
        // In the parts that belong to the table only what is worked out has changed: the rest is there word for word.
        XNamespace n = FullSample.Main;
        XElement a = Definition(file), b = Definition(saved);
        foreach (var name in new[] { "location", "pivotFields", "rowItems" })
        {
            a.Element(n + name)!.Remove();
            b.Element(n + name)!.Remove();
        }
        Assert.Equal(a.ToString(), b.ToString());
        a = Definition(file, "xl/pivotCache/pivotCacheDefinition1.xml");
        b = Definition(saved, "xl/pivotCache/pivotCacheDefinition1.xml");
        foreach (var x in new[] { a, b })
        {
            x.Element(n + "cacheFields")!.Remove();
            x.SetAttributeValue("refreshedDate", null);
        }
        Assert.Equal(a.ToString(), b.ToString());
    }

    /// <summary>Whatever this program does not do itself must be noticed, or the table would be spoiled.</summary>
    [Theory]
    [InlineData("def", "outline=\"1\"", "outline=\"1\" mergeItem=\"1\"", "pivot.cannot.setting(mergeItem)")]
    [InlineData("def", "outline=\"1\"", "outline=\"1\" somethingNew=\"1\"", "pivot.cannot.setting(somethingNew)")]
    [InlineData("def", "<pivotField axis=\"axisRow\" showAll=\"0\"><items count=\"3\">", "<pivotField axis=\"axisRow\" insertBlankRow=\"1\" showAll=\"0\"><items count=\"3\">", "pivot.cannot.differs(A3)")]
    [InlineData("def", "<item t=\"default\"/></items></pivotField><pivotField axis=\"axisRow\"", "<item t=\"sum\"/></items></pivotField><pivotField axis=\"axisRow\"", "pivot.cannot.subtotals(Régió)")]
    [InlineData("def", "fld=\"3\" baseField", "fld=\"3\" showDataAs=\"percentOfTotal\" baseField", "pivot.cannot.differs(B5)")]
    [InlineData("def", "</dataFields>", "</dataFields><conditionalFormats count=\"1\"><conditionalFormat priority=\"1\"><pivotAreas count=\"1\"><pivotArea/></pivotAreas></conditionalFormat></conditionalFormats>", "pivot.cannot.colours()")]
    [InlineData("def", "<extLst>", "<filters count=\"1\"><filter fld=\"0\" type=\"captionEqual\" evalOrder=\"-1\" id=\"1\"><autoFilter ref=\"A1\"/></filter></filters><extLst>", "pivot.cannot.filter()")]
    // Settings the program takes for harmless or reads itself, but with which the picture is another one.
    [InlineData("def", "<item x=\"1\"/><item x=\"0\"/><item t=\"default\"/></items></pivotField><pivotField axis=\"axisRow\"", "<item x=\"0\"/><item x=\"1\"/><item t=\"default\"/></items></pivotField><pivotField axis=\"axisRow\"", "pivot.cannot.differs(A5)")]
    [InlineData("def", "fld=\"3\" baseField", "fld=\"3\" subtotal=\"max\" baseField", "pivot.cannot.differs(B5)")]
    [InlineData("def", "outlineData=\"1\"", "outlineData=\"1\" colGrandTotals=\"0\"", "pivot.cannot.differs(A3)")]
    [InlineData("cache", "refreshedVersion=\"6\"", "refreshedVersion=\"6\" enableRefresh=\"0\"", "pivot.cannot.disabled()")]
    [InlineData("cache", "type=\"worksheet\"", "type=\"external\"", "pivot.cannot.outside()")]
    [InlineData("cache", "sheet=\"Adatok\"", "sheet=\"Máshol\"", "pivot.cannot.sourceGone(Máshol)")]
    [InlineData("cache", "<cacheField name=\"Ár\" numFmtId=\"0\">", "<cacheField name=\"Ár\" numFmtId=\"0\" formula=\"Bruttó*2\">", "pivot.cannot.calculated()")]
    [InlineData("records", "<n v=\"7\"/>", "<n v=\"7.5\"/>", "pivot.cannot.differs(C8)")]
    [InlineData("records", "<x v=\"0\"/><n v=\"4\"/>", "<x v=\"9\"/><n v=\"4\"/>", "pivot.cannot.noData()")]
    public void WhatIsNotUnderstoodIsLeftAlone(string part, string old, string now, string reason)
    {
        var p = PivotSample.Compact;
        string Change(string name, string text)
        {
            if (name != part)
            {
                return text;
            }
            Assert.Contains(old, text);
            var at = text.IndexOf(old, StringComparison.Ordinal);
            return text[..at] + now + text[(at + old.Length)..];
        }
        var file = PivotSample.Build(p with { Definition = Change("def", p.Definition), Cache = Change("cache", p.Cache), Records = Change("records", p.Records) });
        var (book, ed) = Open(file);
        Assert.Equal(reason, Reason(ed, Only(book)));
        Assert.Equal(!reason.Contains("sourceGone", StringComparison.Ordinal), book.Notices.Contains("pivots"));
        Assert.Throws<EditRefusedException>(() => ed.RefreshPivot(Only(book)));
        Assert.False(book.History.CanUndo);
        foreach (var name in new[] { "xl/pivotTables/pivotTable1.xml", "xl/pivotCache/pivotCacheDefinition1.xml", "xl/pivotCache/pivotCacheRecords1.xml" })
        {
            Assert.Equal(OoxmlPackage.Read(file).Bytes(name), OoxmlPackage.Read(XlsxWriter.Write(book)).Bytes(name));
        }
    }

    // ---- New tables ----

    private const string Shop = "Dátum|Kategória|Bolt|Ár|Db/2025.11.05|étel|Sarki|100|2/2025.11.20|ital|Sarki|50|1/2025.12.24|étel|Nagy|70|3/2026.01.02|étel|Sarki|30|1/2026.01.15|ital|Nagy|20|2/2026.03.01|édesség|Sarki|10,5|4";

    private static PivotSource Source(Calc c) => c.Ed.PivotSourceOf(c.Ed.ListAt(c.S, Area.Of(1, 1)));

    internal static PivotPlan Plan(PivotBy[] rows, PivotBy[]? columns = null, PivotAsk[]? values = null) => new() { Rows = rows, Columns = columns ?? [], Values = values ?? [new PivotAsk(3)] };

    private static PivotTable Made(Calc c, PivotPlan plan)
    {
        var table = c.Ed.AddPivot(Source(c), plan, "Kimutatás").Table;
        Assert.Equal("", Reason(c.Ed, table));
        return table;
    }

    [Fact]
    public void ANewTableAddsUpByCategory()
    {
        var c = new Calc("hu-HU").Fill("A1", Shop);
        var table = Made(c, Plan([new(1)]));
        Assert.Equal("Kimutatás", table.Sheet.Name);
        Assert.Equal(1, c.Book.Sheets.IndexOf(table.Sheet));
        Assert.Equal("Kategória|Összeg / Ár\nédesség|10.5\nétel|200\nital|70\nVégösszeg|280.5", Picture(table.Sheet).Trim('\n'));
        Assert.Equal("A3:B7", A1.Range(table.Body));
        var (book, ed) = Open(Saved(c.Book));
        Assert.Equal("", Reason(ed, Only(book)));
        Assert.Equal(Picture(table.Sheet), Picture(book.Sheets[1]));
        Assert.False(ed.IsPivotOld(Only(book)));
        // One step to undo, and nothing of it stays in the file.
        c.Book.History.Undo();
        Assert.Single(c.Book.Sheets);
        Assert.DoesNotContain(OoxmlPackage.Read(Saved(c.Book)).PartNames, n => n.Contains("pivot", StringComparison.OrdinalIgnoreCase));
        c.Book.History.Redo();
        Assert.Equal("", Reason(c.Ed, Only(c.Book)));
        Saved(c.Book);
    }

    [Fact]
    public void AcrossAndSeveralValues()
    {
        var c = new Calc("hu-HU").Fill("A1", Shop);
        var table = Made(c, Plan([new(1)], [new(2)], [new(3), new(4, PivotFunction.Average)]));
        Assert.Equal(string.Join("\n",
            "|Bolt|Értékek",
            "|Nagy||Sarki||Összesen Összeg / Ár|Összesen Átlag / Db",
            "Kategória|Összeg / Ár|Átlag / Db|Összeg / Ár|Átlag / Db",
            "édesség|||10.5|4|10.5|4",
            "étel|70|3|130|1.5|200|2",
            "ital|20|2|50|1|70|1.5",
            "Végösszeg|90|2.5|190.5|2|280.5|" + "2.16666666667"), Picture(table.Sheet).Trim('\n').Replace("\n\n", "\n"));
        var (book, ed) = Open(Saved(c.Book));
        Assert.Equal("", Reason(ed, Only(book)));
    }

    [Fact]
    public void DaysAreAddedUpByMonthOfEachYear()
    {
        var c = new Calc("hu-HU").Fill("A1", Shop);
        var table = Made(c, Plan([new(0, PivotUnit.Months)]));
        Assert.Equal(string.Join("\n",
            "Év|Hónap|Összeg / Ár",
            "2025|november|150",
            "|december|70",
            "2025 összesen||220",
            "2026|január|50",
            "|március|10.5",
            "2026 összesen||60.5",
            "Végösszeg||280.5"), Picture(table.Sheet).Trim('\n'));
        Saved(c.Book);
        table = Made(c, Plan([new(1)], [new(0, PivotUnit.Years)]));
        Assert.Equal("Összeg / Ár|Év\nKategória|2025|2026|Végösszeg\nédesség||10.5|10.5\nétel|170|30|200\nital|50|20|70\nVégösszeg|220|60.5|280.5", Picture(table.Sheet).Trim('\n'));
        // Both in the same file, each with its own copy of the data.
        var (book, ed) = Open(Saved(c.Book));
        Assert.All(book.Sheets.SelectMany(s => s.Pivots.All), t => Assert.Equal("", Reason(ed, t)));
        Assert.Equal(2, book.Sheets.SelectMany(s => s.Pivots.All).Select(t => t.CachePart).Distinct().Count());
        Assert.Equal(2, book.Sheets.SelectMany(s => s.Pivots.All).Select(t => t.Name).Distinct().Count());
    }

    [Fact]
    public void FiltersAndHiddenItems()
    {
        var c = new Calc("hu-HU").Fill("A1", Shop);
        var plan = Plan([new(1)]) with { Filters = [new(2)] };
        var table = Made(c, plan);
        Assert.Equal("Bolt|(Mind)\n\nKategória|Összeg / Ár\nédesség|10.5\nétel|200\nital|70\nVégösszeg|280.5", Picture(table.Sheet));
        table = c.Ed.ChangePivot(table, plan with { Hidden = new Dictionary<PivotBy, IReadOnlySet<string>> { [new(2)] = new HashSet<string> { "Nagy" } } }).Table;
        Assert.Equal("Bolt|Sarki\n\nKategória|Összeg / Ár\nédesség|10.5\nétel|130\nital|50\nVégösszeg|190.5", Picture(table.Sheet));
        Saved(c.Book);
        table = c.Ed.ChangePivot(table, plan with { Hidden = new Dictionary<PivotBy, IReadOnlySet<string>> { [new(1)] = new HashSet<string> { "étel" } } }).Table;
        Assert.Equal("Bolt|(Mind)\n\nKategória|Összeg / Ár\nédesség|10.5\nital|70\nVégösszeg|80.5", Picture(table.Sheet));
        Assert.Equal([("édesség", false), ("étel", true), ("ital", false)], c.Ed.PivotChoices(table, "Kategória", null)!.Select(x => (x.Name, x.Hidden)));
        var (book, ed) = Open(Saved(c.Book));
        Assert.Equal("", Reason(ed, Only(book)));
        // The plan is read back from the file as it was asked for.
        var read = ed.PlanOf(Only(book), ed.SourceOf(Only(book)))!;
        Assert.Equal([new PivotBy(1)], read.Rows);
        Assert.Equal([new PivotBy(2)], read.Filters);
        Assert.Equal([new PivotAsk(3)], read.Values);
        Assert.Equal(["étel"], read.Hidden[new(1)]);
    }

    [Fact]
    public void TheLargestFirst()
    {
        var c = new Calc("hu-HU").Fill("A1", Shop);
        var table = Made(c, Plan([new(1)]) with { LargestFirst = true });
        Assert.Equal("Kategória|Összeg / Ár\nétel|200\nital|70\nédesség|10.5\nVégösszeg|280.5", Picture(table.Sheet).Trim('\n'));
        c["D7"] = "5000";
        table = c.Ed.RefreshPivot(table).Table;
        Assert.Equal("Kategória|Összeg / Ár\nédesség|5000\nétel|200\nital|70\nVégösszeg|5270", Picture(table.Sheet).Trim('\n'));
        var (book, ed) = Open(Saved(c.Book));
        Assert.True(ed.PlanOf(Only(book), ed.SourceOf(Only(book)))!.LargestFirst);
    }

    [Fact]
    public void ATableCanBeArrangedAnew()
    {
        var c = new Calc("hu-HU").Fill("A1", Shop);
        var table = Made(c, Plan([new(1), new(2)], null, [new(3)]));
        Assert.Equal(string.Join("\n",
            "Kategória|Bolt|Összeg / Ár",
            "édesség|Sarki|10.5",
            "édesség összesen||10.5",
            "étel|Nagy|70",
            "|Sarki|130",
            "étel összesen||200",
            "ital|Nagy|20",
            "|Sarki|50",
            "ital összesen||70",
            "Végösszeg||280.5"), Picture(table.Sheet).Trim('\n'));
        foreach (var plan in new[] { Plan([new(2)]), Plan([new(0, PivotUnit.Months)], [new(1)]), Plan([new(0, PivotUnit.Years), new(1)]) with { Filters = [new(2)] }, Plan([new(0)]), Plan([new(4)], null, [new(3, PivotFunction.Max), new(3, PivotFunction.Min), new(1, PivotFunction.Count)]) })
        {
            table = c.Ed.ChangePivot(table, plan).Table;
            var fresh = Made(c, plan);
            Assert.Equal(Picture(fresh.Sheet), Picture(table.Sheet));
            Assert.Equal("", Reason(c.Ed, table));
            Saved(c.Book);
            c.Book.History.Undo();
            var read = c.Ed.PlanOf(table, c.Ed.SourceOf(table))!;
            Assert.Equal((plan.Rows, plan.Columns, plan.Filters, plan.Values), (read.Rows, read.Columns, read.Filters, read.Values), Comparer);
        }
    }

    private static readonly IEqualityComparer<(IReadOnlyList<PivotBy>, IReadOnlyList<PivotBy>, IReadOnlyList<PivotBy>, IReadOnlyList<PivotAsk>)> Comparer =
        EqualityComparer<(IReadOnlyList<PivotBy>, IReadOnlyList<PivotBy>, IReadOnlyList<PivotBy>, IReadOnlyList<PivotAsk>)>.Create((x, y) => x.Item1.SequenceEqual(y.Item1) && x.Item2.SequenceEqual(y.Item2) && x.Item3.SequenceEqual(y.Item3) && x.Item4.SequenceEqual(y.Item4));

    [Fact]
    public void EmptyAndFaultyData()
    {
        var c = new Calc("hu-HU").Fill("A1", "Név|Ár/alma|10/körte|szöveg/Alma|/|5/szilva|");
        c["B4"] = "=1/0";
        var table = Made(c, Plan([new(0)], null, [new(1), new(1, PivotFunction.Count), new(1, PivotFunction.Average)]));
        // An error stays an error, a text counts but adds nothing, and what has no name is shown as such.
        Assert.Equal("Név|Összeg / Ár|Darab / Ár|Átlag / Ár\nalma|#DIV/0!|2|#DIV/0!\nkörte|0|1|#DIV/0!\nszilva\n(üres)|5|1|5\nVégösszeg|#DIV/0!|4|#DIV/0!", Picture(table.Sheet).Trim('\n'));
        var (book, ed) = Open(Saved(c.Book));
        Assert.Equal("", Reason(ed, Only(book)));

        string Why(Action a) => Assert.Throws<EditRefusedException>(a) is var e ? e.Key + "(" + string.Join(",", e.Args) + ")" : "";
        c = new Calc("hu-HU").Fill("A1", "Név||Ár/alma|x|10/körte|y|3");
        Assert.Equal("pivot.noName(B1)", Why(() => Source(c)));
        c = new Calc("hu-HU").Fill("A1", "Név|Ár");
        Assert.Equal("pivot.empty()", Why(() => c.Ed.PivotSourceOf(new ListPlace(c.S, new Area(0, 0, 0, 1), true))));
        Assert.Equal("pivot.empty()", Why(() => c.Ed.PivotSourceOf(new ListPlace(c.S, new Area(0, 0, 3, 1), true))));
        c = new Calc("hu-HU").Fill("A1", "1|2/3|4");
        Assert.Equal("pivot.noHeader()", Why(() => Source(c)));
        c = new Calc("hu-HU").Fill("A1", Shop);
        c["A4"] = "karácsony";
        Assert.Equal("pivot.notDay(Dátum,A4)", Why(() => Made(c, Plan([new(0, PivotUnit.Months)]))));
        Assert.Equal("pivot.noRows()", Why(() => Made(c, Plan([]))));
        Assert.Equal("pivot.noValues()", Why(() => Made(c, Plan([new(1)], null, []))));
        Assert.Equal("pivot.twice(Kategória)", Why(() => Made(c, Plan([new(1)], [new(1)]))));
        Assert.Single(c.Book.Sheets);
    }

    [Fact]
    public void EmptyRowsAreNoGroup()
    {
        // The empty rows of a table made ready for more data.
        var c = new Calc("hu-HU").Fill("A1", Shop);
        c.Ed.MakeTable(c.S, Calc.Range("A1:E20"), true, new TableDress("TableStyleMedium2"));
        var table = Made(c, Plan([new(0, PivotUnit.Months)]));
        Assert.EndsWith("Végösszeg||280.5", Picture(table.Sheet));
        c = new Calc("hu-HU").Fill("A1", Shop);
        c["A9"] = "2026.05.05";
        c["B9"] = "ital";
        c["D9"] = "1";
        table = c.Ed.AddPivot(c.Ed.PivotSourceOf(new ListPlace(c.S, Calc.Range("A1:E9"), true)), Plan([new(1)]), "K").Table;
        Assert.Equal("Kategória|Összeg / Ár\nédesség|10.5\nétel|200\nital|71\nVégösszeg|281.5", Picture(table.Sheet).Trim('\n'));
        // As soon as there is something in the row, it is shown again: nothing may be missing from the total without a word.
        c["D8"] = "1000";
        table = c.Ed.RefreshPivot(table).Table;
        Assert.Equal("Kategória|Összeg / Ár\nédesség|10.5\nétel|200\nital|71\n(üres)|1000\nVégösszeg|1281.5", Picture(table.Sheet).Trim('\n'));
        Saved(c.Book);
    }

    [Fact]
    public void MonthsByNameComeInTheirOrder()
    {
        var c = new Calc("hu-HU").Fill("A1", "Hónap|Ár/március|1/január|2/április|3/február|4/január|5");
        Assert.Equal("Hónap|Összeg / Ár\njanuár|7\nfebruár|4\nmárcius|1\náprilis|3\nVégösszeg|15", Picture(Made(c, Plan([new(0)], null, [new(1)])).Sheet).Trim('\n'));
    }

    // ---- What else happens to a sheet with a pivot table ----

    private static string Refused(Action a) => Assert.Throws<EditRefusedException>(a) is var e ? e.Key + "(" + string.Join(",", e.Args) + ")" : "";

    [Fact]
    public void ItsCellsCannotBeChangedByHand()
    {
        var (book, ed) = Open(PivotSample.Build(PivotSample.ByMonth));
        var s = book.FindSheet("Kimutatás")!;
        var state = Calc.State(book);
        foreach (var cell in new[] { "A1", "B1", "C4", "A9", "D9" })
        {
            Assert.Equal("refused.pivotCells(A1:D9)", Refused(() => Set(ed, "Kimutatás", cell, "5")));
        }
        Assert.Equal("refused.pivotCells(A1:D9)", Refused(() => ed.Clear(s, [Calc.Range("C4:C6")])));
        Assert.Equal("refused.pivotCells(A1:D9)", Refused(() => ed.Cut(s, Calc.Range("A3:D9"))));
        Assert.Equal("refused.pivotCells(A1:D9)", Refused(() => ed.Paste(ed.Copy(s, Calc.Range("C4:C5")), s, Calc.Range("D8"))));
        Assert.Equal("refused.pivotCells(A1:D9)", Refused(() => ed.Fill(s, Calc.Range("A10:A11"), Calc.Range("A8:A11"))));
        Assert.Equal("refused.pivotCells(A1:D9)", Refused(() => ed.Sort(s, Calc.Range("A4:D8"), [new Matrix.Sheets.Editing.SortKey(0, false)], false)));
        foreach (var change in new Action[] { () => ed.DeleteRows(s, 4, 1), () => ed.InsertRows(s, 4, 1), () => ed.InsertRows(s, 1, 1), () => ed.InsertCols(s, 1, 1), () => ed.DeleteRows(s, 0, 20) })
        {
            Assert.Equal("refused.pivot(A1:D9)", Refused(change));
        }
        Assert.Equal(state, Calc.State(book));
        // Beside it everything may be done, and its formats can be changed.
        Set(ed, "Kimutatás", "F4", "=C4*2");
        Assert.Equal("300", Calc.Text(s.ValueAt(3, 5)));
        ed.SetStyle(s, [Calc.Range("C4:C9")], new StyleChange { Bold = true });
        ed.InsertRows(s, 0, 3);
        ed.InsertCols(s, 0, 1);
        Assert.Equal("B6:E12", A1.Range(Only(book).Body));
        Assert.Equal("", Reason(ed, Only(book)));
        // A cell that is still there keeps its format, and a new one gets that of its neighbours.
        Set(ed, "Adatok", "A8", "2024.02.29");
        Set(ed, "Adatok", "C8", "Sarki");
        Set(ed, "Adatok", "D8", "1000");
        ed.RefreshPivot(Only(book));
        for (var r = 6; r < 14; r++)
        {
            Assert.True(book.Styles[s.StyleAt(r, 3)].Bold, "row " + r);
            Assert.False(book.Styles[s.StyleAt(r, 4)].Bold, "row " + r);
        }
        Saved(book);
    }

    /// <summary>Whatever is tried on its sheet: it is refused and nothing has changed, or the table is still what it was.</summary>
    [Fact]
    public void NothingElseSpoilsIt()
    {
        var tries = new (string Name, bool Refused, Action<Editor, Sheet> Do)[]
        {
            ("merge", true, (ed, s) => ed.Merge(s, Calc.Range("A4:B4"), false)),
            ("filter", true, (ed, s) => ed.ToggleFilter(s, Calc.Range("A3:D9"))),
            ("table", true, (ed, s) => ed.MakeTable(s, Calc.Range("A3:D9"), true)),
            ("table beside", true, (ed, s) => ed.MakeTable(s, Calc.Range("C8:E12"), true)),
            ("subtotals", true, (ed, s) => ed.AddSubtotals(new ListPlace(s, Calc.Range("A3:D9"), true), new SubtotalPlan(0, TotalKind.Sum, [2]))),
            ("repeats", true, (ed, s) => ed.RemoveRepeats(ed.FindRepeats(new ListPlace(s, Calc.Range("A3:D9"), true), [1]))),
            ("split", true, (ed, s) => ed.SplitText(new ListPlace(s, Calc.Range("A3:D9"), true), Calc.Range("A4:A9"), new SplitPlan { Marks = " " }, false)),
            ("cells in", true, (ed, s) => ed.InsertCells(s, Calc.Range("A2:B2"), true)),
            ("cells out", true, (ed, s) => ed.DeleteCells(s, Calc.Range("B4:B5"), false)),
            ("import text", true, (ed, s) => ed.PasteText(s, new CellPos(8, 3), "a\tb\nc\td")),
            ("sum over it", false, (ed, s) => ed.SetInput(s, 10, 2, "=SZUM(C4:C8)")),
            ("cells in below", false, (ed, s) => ed.InsertCells(s, Calc.Range("A12:B12"), true)),
            ("cells moved with it", false, (ed, s) => ed.InsertCells(s, Calc.Range("A1:D1"), true)),
            ("rule", false, (ed, s) => ed.AddRule(s, [Calc.Range("C4:C9")], new RuleDraft(RuleKind.Scale) { Colors = [new(0xFFFFFF), new(0x63BE7B)] })),
            ("frozen", false, (ed, s) => ed.Freeze(s, 3, 0)),
            ("grouped", false, (ed, s) => ed.Group(s, true, 3, 5)),
            ("hidden", false, (ed, s) => ed.HideRows(s, 4, 5, true)),
            ("renamed", false, (ed, s) => ed.RenameSheet(s, "Más")),
            ("moved", false, (ed, s) => ed.MoveSheet(s, 0)),
            ("note", false, (ed, s) => ed.SetNote(s, new CellPos(4, 2), "miért?")),
            ("formats cleared", false, (ed, s) => ed.Clear(s, [Calc.Range("A3:D9")], contents: false, formats: true)),
            ("copied out", false, (ed, s) => ed.Paste(ed.Copy(s, Calc.Range("A1:D9")), s, Calc.Range("H1"))),
        };
        foreach (var (name, refused, change) in tries)
        {
            var (book, ed) = Open(PivotSample.Build(PivotSample.ByMonth));
            var s = book.FindSheet("Kimutatás")!;
            var before = Calc.State(book);
            EditRefusedException? why = null;
            try
            {
                change(ed, s);
            }
            catch (EditRefusedException e)
            {
                why = e;
            }
            Assert.True(refused == why is not null, name + ": " + why?.Key);
            if (refused)
            {
                Assert.Equal((name, before), (name, Calc.State(book)));
                Assert.True(why!.Key.StartsWith("refused.", StringComparison.Ordinal), name + ": " + why.Key);
                continue;
            }
            Assert.Equal((name, ""), (name, Reason(ed, Only(book))));
            ed.RefreshPivot(Only(book));
            Assert.Equal((name, ""), (name, Reason(ed, Only(book))));
            Saved(book);
            while (book.History.CanUndo)
            {
                book.History.Undo();
            }
            Assert.Equal((name, before), (name, Calc.State(book)));
        }
        // Replacing goes past its cells, as past any that cannot be changed.
        var (all, editor) = Open(PivotSample.Build(PivotSample.ByMonth));
        var picture = Picture(all.FindSheet("Kimutatás")!);
        try
        {
            editor.ReplaceAll(all.FindSheet("Kimutatás")!, new FindOptions("Sarki") { AllSheets = true }, "Kis");
        }
        catch (EditRefusedException)
        {
        }
        Assert.Equal(picture, Picture(all.FindSheet("Kimutatás")!));
    }

    [Fact]
    public void ClearedOrDeletedItLeavesNothingBehind()
    {
        foreach (var delete in new Action<Editor, Sheet>[] { (ed, s) => ed.Clear(s, [Calc.Range("A1:H30")]), (ed, s) => ed.DeletePivot(s.Pivots.All[0]), (ed, s) => ed.DeleteSheet(s), (ed, s) => ed.Clear(s, [new Area(0, 0, A1.MaxRows - 1, A1.MaxCols - 1)], true, true) })
        {
            var (book, ed) = Open(PivotSample.Build(PivotSample.ByMonth));
            var picture = Picture(book.FindSheet("Kimutatás")!);
            delete(ed, book.FindSheet("Kimutatás")!);
            Assert.True(book.FindSheet("Kimutatás") is not { } left || left.Pivots.IsEmpty && Picture(left).Trim('\n').Length == 0);
            var saved = Saved(book);
            Assert.DoesNotContain(OoxmlPackage.Read(saved).PartNames, n => n.Contains("pivot", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain("pivotCache", Encoding.UTF8.GetString(OoxmlPackage.Read(saved).Bytes("xl/workbook.xml")!));
            book.History.Undo();
            Assert.Equal("", Reason(ed, Only(book)));
            Assert.Equal(picture, Picture(book.FindSheet("Kimutatás")!));
            Saved(book);
        }
    }

    [Fact]
    public void ACopyOfTheSheetHasATableOfItsOwn()
    {
        var (book, ed) = Open(PivotSample.Build(PivotSample.Compact));
        var copy = ed.DuplicateSheet(book.FindSheet("Kimutatás")!).Copy;
        var tables = book.Sheets.SelectMany(s => s.Pivots.All).ToList();
        Assert.Equal(2, tables.Count);
        Assert.Single(tables.Select(t => t.CachePart).Distinct());
        Saved(book);
        // They show the same copy of the data, so both are worked out.
        Set(ed, "Adatok", "D2", "1000");
        ed.RefreshPivot(tables[0]);
        Assert.Equal("1049.5", Calc.Text(book.FindSheet("Kimutatás")!.ValueAt(11, 3)));
        Assert.Equal("1049.5", Calc.Text(copy.ValueAt(11, 3)));
        // Arranged in another way, one of them gets a copy for itself.
        ed.ChangePivot(copy.Pivots.All[0], Plan([new(1)]));
        Assert.Equal(2, book.Sheets.SelectMany(s => s.Pivots.All).Select(t => t.CachePart).Distinct().Count());
        Assert.All(book.Sheets.SelectMany(s => s.Pivots.All), t => Assert.Equal("", Reason(ed, t)));
        Saved(book);
        ed.DeleteSheet(book.FindSheet("Kimutatás")!);
        var (again, ed2) = Open(Saved(book));
        Assert.Equal("", Reason(ed2, Only(again)));
        Assert.Single(OoxmlPackage.Read(Saved(again)).PartNames, n => n.Contains("pivotCacheRecords", StringComparison.Ordinal) && !n.EndsWith(".rels", StringComparison.Ordinal));
    }

    [Fact]
    public void NothingIsWrittenOver()
    {
        var (book, ed) = Open(PivotSample.Build(PivotSample.Compact));
        var s = book.FindSheet("Kimutatás")!;
        Set(ed, "Kimutatás", "A14", "Megjegyzés");
        Set(ed, "Adatok", "B3", "szilva");
        // One line more just fits.
        ed.RefreshPivot(Only(book));
        Assert.Equal("Megjegyzés", Calc.Text(s.ValueAt(13, 0)));
        book.History.Undo();
        Set(ed, "Adatok", "B3", "narancs");
        Set(ed, "Adatok", "B4", "banán");
        var state = Calc.State(book);
        Assert.Equal("pivot.noRoom(A14,12,4)", Refused(() => ed.RefreshPivot(Only(book))));
        Assert.Equal(state, Calc.State(book));
        Set(ed, "Kimutatás", "A14", "");
        ed.RefreshPivot(Only(book));
        Assert.Equal("", Reason(ed, Only(book)));
    }

    [Fact]
    public void ItFollowsItsList()
    {
        var c = new Calc("hu-HU").Fill("A1", Shop);
        c.Ed.MakeTable(c.S, Calc.Range("A1:E7"), true, null);
        var table = Made(c, Plan([new(1)]));
        // The table is named, so everything that happens to it is followed.
        c.Ed.RenameSheet(c.S, "Bevételek");
        c.Ed.InsertRows(c.S, 0, 2);
        c.Ed.InsertCols(c.S, 1, 1);
        c.Ed.SetInput(c.S, 9, 0, "2026.04.01");
        c.Ed.SetInput(c.S, 9, 2, "ital");
        c.Ed.SetInput(c.S, 9, 4, "1000");
        table = c.Book.Sheets[1].Pivots.All[0];
        Assert.True(c.Ed.IsPivotOld(table));
        table = c.Ed.RefreshPivot(table).Table;
        Assert.Equal("Kategória|Összeg / Ár\nédesség|10.5\nétel|200\nital|1070\nVégösszeg|1280.5", Picture(table.Sheet).Trim('\n'));
        // A column it does not need may go; one it needs may not.
        c.Ed.DeleteCols(c.S, 3, 1);
        table = c.Ed.RefreshPivot(c.Book.Sheets[1].Pivots.All[0]).Table;
        Assert.Equal("", Reason(c.Ed, table));
        Saved(c.Book);
        c.Ed.SetInput(c.S, 2, 2, "Fajta");
        Assert.Equal("pivot.cannot.columnGone(Kategória)", Refused(() => c.Ed.RefreshPivot(c.Book.Sheets[1].Pivots.All[0])));
        c.Book.History.Undo();
        c.Ed.DeleteSheet(c.S);
        Assert.StartsWith("pivot.cannot.sourceGone", Reason(c.Ed, c.Book.Sheets[0].Pivots.All[0]));
        Saved(c.Book);
    }

    [Fact]
    public void AsOrdinaryCellsItLooksTheSame()
    {
        var c = new Calc("hu-HU").Fill("A1", Shop);
        var table = Made(c, Plan([new(1), new(2)]));
        var s = table.Sheet;
        List<CellStyle> Looks() => [.. Enumerable.Range(0, 14).SelectMany(r => Enumerable.Range(0, 3).Select(k => s.LookAt(r, k)))];
        var (picture, looks) = (Picture(s), Looks());
        Assert.True(s.LookAt(2, 0).Bold && s.LookAt(2, 0).Fill is not null, "the header stands out");
        Assert.True(s.LookAt(table.Body.Row2, 2).Bold, "the total stands out");
        Assert.True(s.LookAt(4, 0).Bold && !s.LookAt(3, 2).Bold, "a subtotal stands out");
        c.Ed.MakePivotPlain(table);
        Assert.True(s.Pivots.IsEmpty);
        Assert.Equal(picture, Picture(s));
        Assert.Equal(looks.Select(l => (l.Bold, l.Fill, l.Color, l.Top, l.Bottom, l.Format)), Looks().Select(l => (l.Bold, l.Fill, l.Color, l.Top, l.Bottom, l.Format)));
        c.Ed.SetInput(s, 3, 0, "más");
        Assert.DoesNotContain(OoxmlPackage.Read(Saved(c.Book)).PartNames, n => n.Contains("pivot", StringComparison.OrdinalIgnoreCase));
        c.Book.History.Undo();
        c.Book.History.Undo();
        Assert.Equal("", Reason(c.Ed, Only(c.Book)));
    }

    [Fact]
    public void FormulasThatAskAPivotTable()
    {
        var (book, ed) = Open(PivotSample.Build(PivotSample.Compact));
        string Run(string formula)
        {
            Set(ed, "Adatok", "H1", formula);
            return Calc.Text(book.Sheets[0].ValueAt(0, 7));
        }
        Assert.Equal("59.5", Run("=KIMUTATÁSADATOT.VESZ(\"Ár\";Kimutatás!A3)"));
        Assert.Equal("35.5", Run("=GETPIVOTDATA(\"Összeg / Ár\";Kimutatás!$A$3;\"Régió\";\"kelet\")"));
        Assert.Equal("8", Run("=GETPIVOTDATA(\"Ár\";Kimutatás!$A$3;\"Régió\";\"Kelet\";\"Termék\";\"alma\";\"Év\";2026)"));
        Assert.Equal("23", Run("=GETPIVOTDATA(\"Ár\";Kimutatás!$A$3;\"Év\";2026)"));
        Assert.Equal("#REF!", Run("=GETPIVOTDATA(\"Ár\";Kimutatás!$A$3;\"Régió\";\"Dél\")"));
        Assert.Equal("#REF!", Run("=GETPIVOTDATA(\"Ár\";Kimutatás!$A$3;\"Termék\";\"alma\")"));
        Assert.Equal("#REF!", Run("=GETPIVOTDATA(\"Darab\";Kimutatás!$A$3)"));
        Assert.Equal("#REF!", Run("=GETPIVOTDATA(\"Ár\";H9)"));
        // After a refresh the formula knows of it; the table itself does not depend on the formula beside the list.
        Run("=GETPIVOTDATA(\"Ár\";Kimutatás!$A$3)");
        Set(ed, "Adatok", "D2", "110");
        Assert.Equal("59.5", Calc.Text(book.Sheets[0].ValueAt(0, 7)));
        ed.RefreshPivot(Only(book));
        Assert.Equal("159.5", Calc.Text(book.Sheets[0].ValueAt(0, 7)));
        Saved(book);
    }

    [Fact]
    public void AChartOfATableGrowsWithIt()
    {
        var c = new Calc("hu-HU").Fill("A1", Shop);
        var table = Made(c, Plan([new(1)]));
        var place = new DrawingPlace(new CellPos(1, 5), (0, 0), new CellPos(19, 12), (100_000, 50_000), (8_000_000, 190_500), (5_000_000, 3_400_000));
        c.Ed.AddChart(table.Sheet, ChartForm.Offered[0], c.Ed.ChartSourceFor(table.Sheet, [new Area(3, 0, 5, 1)]), "", place);
        var part = OoxmlPackage.Read(Saved(c.Book)).PartNames.First(p => p.StartsWith("xl/charts/chart", StringComparison.Ordinal));
        c["A8"] = "2026.05.01";
        c["B8"] = "ruha";
        c["D8"] = "7";
        c.Ed.RefreshPivot(c.Book.Sheets[1].Pivots.All[0]);
        Assert.Contains("$B$4:$B$7", Encoding.UTF8.GetString(OoxmlPackage.Read(Saved(c.Book)).Bytes(part)!));
        c.Book.History.Undo();
        Assert.Contains("$B$4:$B$6", Encoding.UTF8.GetString(OoxmlPackage.Read(Saved(c.Book)).Bytes(part)!));
    }

    /// <summary>A chart waits where it is while nothing is left in its table, and it is said when the table has got other columns.</summary>
    [Fact]
    public void AChartOfATableThatIsSliced()
    {
        var c = new Calc("hu-HU").Fill("A1", "Bolt|Fajta|Ár|Nap/Piac|étel|10|2026.01.05/Kert|virág|20|2026.01.06/Piac|virág|30|2026.03.01");
        var table = Made(c, new PivotPlan { Rows = [new PivotBy(0)], Values = [new PivotAsk(2)] });
        var sheet = table.Sheet;
        c.Ed.AddChart(sheet, ChartForm.Offered[0], c.Ed.ChartSourceFor(sheet, [new Area(table.Body.Row1, 0, table.Body.Row2 - 1, 1)]), "", new DrawingPlace(new CellPos(1, 8), (0, 0), new CellPos(14, 14), (0, 0), (5_000_000, 200_000), (2_000_000, 2_500_000)));
        string Cells() => string.Join(" ", c.Book.Package!.Xml(c.Book.Package.PartNames.Single(p => p.Contains("charts/chart", StringComparison.Ordinal) && p.EndsWith(".xml", StringComparison.Ordinal)))!.Descendants().Where(e => e.Name.LocalName == "f").Select(e => e.Value));
        var before = Cells();
        c.Ed.AddSlicer(table, "Nap", true, new DrawingPlace(new CellPos(20, 8), (0, 0), new CellPos(28, 14), (0, 0), (5_000_000, 200_000), (2_000_000, 2_500_000)));
        c.Ed.SliceDays(c.Book.Slicers.All.Single(), (Serial.From(2026, 2, 1)!.Value, Serial.From(2026, 2, 28)!.Value));
        Assert.Equal(before, Cells());
        c.Ed.SliceDays(c.Book.Slicers.All.Single(), null);
        Assert.Equal((before, false), (Cells(), c.Ed.LeftCharts));
        c.Ed.ChangePivot(sheet.Pivots.All.Single(), new PivotPlan { Rows = [new PivotBy(0)], Columns = [new PivotBy(1)], Values = [new PivotAsk(2)] });
        Assert.True(c.Ed.LeftCharts);
    }

    /// <summary>The days of the rows get another format: their totals say them in the old one until the next refresh.</summary>
    [Fact]
    public void AnotherFormatForTheDays()
    {
        var c = new Calc("hu-HU").Fill("A1", "Nap|Bolt|Ár/2026.01.05|Piac|10/2026.01.05|Kert|20/2026.02.10|Piac|30");
        var table = Made(c, new PivotPlan { Rows = [new PivotBy(0), new PivotBy(1)], Values = [new PivotAsk(2)] });
        c.Ed.SetStyle(table.Sheet, [new Area(table.Body.Row1, table.Body.Col1, table.Body.Row2, table.Body.Col1)], new StyleChange { Format = "yyyy\\-mm\\-dd" });
        table = table.Sheet.Pivots.All.Single();
        Assert.Null(c.Ed.PivotProblem(table));
        c["C2"] = "11";
        c.Ed.RefreshPivot(table);
        Assert.Null(c.Ed.PivotProblem(table.Sheet.Pivots.All.Single()));
    }

    [Fact]
    public void ATableByMonthsWithoutAListIsRefused()
    {
        var c = new Calc("hu-HU").Fill("A1", "Nap|Ár/2026.01.05|10/2026.02.10|30");
        var table = Made(c, new PivotPlan { Rows = [new PivotBy(0, PivotUnit.Months)], Values = [new PivotAsk(1)] });
        c.Ed.Clear(c.S, [Calc.Range("A2:B3")]);
        var e = Assert.ThrowsAny<Exception>(() => c.Ed.RefreshPivot(table));
        Assert.IsType<EditRefusedException>(e);
    }

    /// <summary>A column of the list gets the name of a result, or of the months.</summary>
    [Fact]
    public void AColumnTakesTheNameOfAResult()
    {
        var c = new Calc("hu-HU").Fill("A1", "Nap|Bolt|Ár|Egyéb/2026.01.05|Piac|10|1/2026.02.10|Kert|30|2");
        var table = Made(c, new PivotPlan { Rows = [new PivotBy(0, PivotUnit.Months)], Values = [new PivotAsk(2)] });
        var value = table.Xml.Descendants(Sheet.Ns + "dataField").Single().Attribute("name")!.Value;
        var month = table.Cache!.Descendants(Sheet.Ns + "cacheField").Select(f => (string)f.Attribute("name")!).Last();
        c["D1"] = value;
        c.Ed.RefreshPivot(table.Sheet.Pivots.All.Single());
        var now = table.Sheet.Pivots.All.Single();
        var fields = now.Cache!.Descendants(Sheet.Ns + "cacheField").Select(f => (string)f.Attribute("name")!).ToList();
        Assert.Equal(value + "2", now.Xml.Descendants(Sheet.Ns + "dataField").Single().Attribute("name")!.Value);
        Assert.Contains(value, fields);
        Assert.Null(c.Ed.PivotProblem(now));
        PreservationTests.AssertValid(XlsxWriter.Write(c.Book));
        c["D1"] = month;
        Assert.Equal("pivot.cannot.items", Assert.Throws<EditRefusedException>(() => c.Ed.RefreshPivot(now)).Key);
    }

    [Fact]
    public void AProtectedSheetIsLeftAlone()
    {
        var (book, ed) = Open(PivotSample.Build(PivotSample.Compact, e => e.Book.History.Run("x", () => e.Book.SetXml(e.Book.Sheets[1], "sheetProtection", new XElement(Sheet.Ns + "sheetProtection", new XAttribute("sheet", 1), new XAttribute("objects", 1), new XAttribute("scenarios", 1))))));
        var table = Only(book);
        Set(ed, "Adatok", "D2", "1");
        Assert.Equal("refused.protected()", Refused(() => ed.RefreshPivot(table)));
        Assert.Equal("refused.protected()", Refused(() => ed.DeletePivot(table)));
        Assert.Equal("refused.protected()", Refused(() => ed.MakePivotPlain(table)));
    }

    // ---- Other forms Excel can give a table ----

    private static string Replace(string text, params (string Old, string New)[] changes)
    {
        foreach (var (old, now) in changes)
        {
            Assert.Contains(old, text);
            text = text.Replace(old, now, StringComparison.Ordinal);
        }
        return text;
    }

    [Fact]
    public void OutlineFormWithoutSubtotals()
    {
        var p = PivotSample.Compact;
        var file = PivotSample.Build(p with
        {
            Cells =
            [
                [], [],
                ["Összeg / Ár", null, "Év"],
                ["Régió", "Termék", 2025, 2026],
                ["Kelet"],
                [null, "alma", 20, 8],
                [null, "körte", 2.5, 5],
                ["Nyugat"],
                [null, "alma", 10, 3],
                [null, "körte", null, 7],
                [null, "szilva", 4],
                ["Végösszeg", null, 36.5, 23],
            ],
            Definition = Replace(p.Definition, ("outline=\"1\" outlineData=\"1\"", "rowGrandTotals=\"0\" compact=\"0\" outline=\"1\" outlineData=\"1\" compactData=\"0\""), ("firstDataCol=\"1\"", "firstDataCol=\"2\""), ("<pivotField axis=\"axisRow\" showAll=\"0\"><items count=\"3\">", "<pivotField axis=\"axisRow\" compact=\"0\" showAll=\"0\" defaultSubtotal=\"0\"><items count=\"2\">"),
                ("<item x=\"1\"/><item x=\"0\"/><item t=\"default\"/></items></pivotField><pivotField axis=\"axisRow\"", "<item x=\"1\"/><item x=\"0\"/></items></pivotField><pivotField axis=\"axisRow\" compact=\"0\""),
                ("<pivotField axis=\"axisCol\"", "<pivotField axis=\"axisCol\" compact=\"0\""), ("<pivotField dataField=\"1\"", "<pivotField dataField=\"1\" compact=\"0\""), ("<colItems count=\"3\">", "<colItems count=\"2\">"), ("<i><x v=\"1\"/></i><i t=\"grand\"><x/></i></colItems>", "<i><x v=\"1\"/></i></colItems>")),
        });
        PreservationTests.AssertValid(file);
        var (book, ed) = Open(file);
        Assert.Equal("", Reason(ed, Only(book)));
        ed.RefreshPivot(Only(book));
        Assert.Equal(Definition(file).ToString(), Definition(Saved(book)).ToString());
        Set(ed, "Adatok", "D8", "3,5");
        ed.RefreshPivot(Only(book));
        Assert.Equal("Végösszeg||37.5|23", Picture(book.Sheets[1]).Split('\n')[^1]);
    }

    [Fact]
    public void SeveralItemsOfAFilter()
    {
        var p = PivotSample.ByMonth;
        var file = PivotSample.Build(p with
        {
            Data = [.. p.Data, ["2026.03.02", "étel", "Kis", "500"]],
            Cells = [["Bolt", "(Több elem)"], [], ["Évek", "Dátum", "Összeg / Ár", "Darab / Ár"], ["2025", "nov", 150, 2], [null, "dec", 70, 1], ["2025 összesen", null, 220, 3], ["2026", "jan", 50, 2], [null, "márc", 10, 1], ["2026 összesen", null, 60, 3], ["Végösszeg", null, 280, 6]],
            Definition = Replace(p.Definition, ("A3:D9", "A3:D10"), ("<pivotField axis=\"axisPage\" compact=\"0\" outline=\"0\" showAll=\"0\"><items count=\"3\"><item x=\"1\"/><item x=\"0\"/>", "<pivotField axis=\"axisPage\" compact=\"0\" outline=\"0\" multipleItemSelectionAllowed=\"1\" showAll=\"0\"><items count=\"4\"><item h=\"1\" x=\"2\"/><item x=\"1\"/><item x=\"0\"/>"), ("<pageField fld=\"2\" item=\"1\" hier=\"-1\"/>", "<pageField fld=\"2\" hier=\"-1\"/>"),
                ("<rowItems count=\"6\">", "<rowItems count=\"7\">"), ("<i t=\"default\"><x v=\"1\"/></i>", "<i r=\"1\"><x v=\"12\"/></i><i t=\"default\"><x v=\"1\"/></i>")),
            Cache = Replace(p.Cache, ("A1:D7", "A1:D8"), ("recordCount=\"6\"", "recordCount=\"7\""), ("<sharedItems count=\"2\"><s v=\"Sarki\"/><s v=\"Nagy\"/>", "<sharedItems count=\"3\"><s v=\"Sarki\"/><s v=\"Nagy\"/><s v=\"Kis\"/>"), ("maxDate=\"2026-03-02T00:00:00\" count=\"6\"", "maxDate=\"2026-03-03T00:00:00\" count=\"7\""), ("<d v=\"2026-03-01T00:00:00\"/>", "<d v=\"2026-03-01T00:00:00\"/><d v=\"2026-03-02T00:00:00\"/>"), ("endDate=\"2026-03-02T00:00:00\"", "endDate=\"2026-03-03T00:00:00\""), ("2026. 03. 02.", "2026. 03. 03."), ("maxValue=\"100\"", "maxValue=\"500\"")),
            Records = Replace(p.Records, ("count=\"6\"", "count=\"7\""), ("</pivotCacheRecords>", "<r><x v=\"6\"/><s v=\"étel\"/><x v=\"2\"/><n v=\"500\"/></r></pivotCacheRecords>")),
        });
        PreservationTests.AssertValid(file);
        var (book, ed) = Open(file);
        Assert.Equal("", Reason(ed, Only(book)));
        ed.RefreshPivot(Only(book));
        Assert.Equal(Definition(file).ToString(), Definition(Saved(book)).ToString());
        // As this table is set, a shop nobody has seen yet stays out, as in Excel; but the user is told.
        Set(ed, "Adatok", "C2", "Új");
        Assert.Equal(["Új"], ed.RefreshPivot(Only(book)).Unseen);
        Assert.Equal([("Kis", true), ("Nagy", false), ("Sarki", false), ("Új", true)], ed.PivotChoices(Only(book), "Bolt", null)!.Select(x => (x.Name, x.Hidden)));
        Assert.Equal("Végösszeg||180|5", Picture(book.Sheets[1]).Split('\n')[^1]);
        Assert.Empty(ed.RefreshPivot(Only(book)).Unseen);
        var source = ed.SourceOf(Only(book));
        ed.ChangePivot(Only(book), ed.PlanOf(Only(book), source)! with { Hidden = new Dictionary<PivotBy, IReadOnlySet<string>>() });
        Assert.Equal("Végösszeg||780|7", Picture(book.Sheets[1]).Split('\n')[^1]);
        Saved(book);
    }

    [Fact]
    public void ATableWrittenInAnotherLanguageKeepsIt()
    {
        var p = PivotSample.Compact;
        object?[][] cells = [.. p.Cells.Select(row => row.Select(v => v switch { "Oszlopcímkék" => "Column Labels", "Sorcímkék" => "Row Labels", "Végösszeg" => "Grand Total", "Összeg / Ár" => "Sum of Ár", _ => v }).ToArray())];
        var (book, ed) = Open(PivotSample.Build(p with { Cells = cells, Definition = Replace(p.Definition, ("Összeg / Ár", "Sum of Ár"), ("dataCaption=\"Értékek\"", "dataCaption=\"Values\"")) }));
        Assert.Equal("", Reason(ed, Only(book)));
        Set(ed, "Adatok", "D2", "11");
        ed.RefreshPivot(Only(book));
        Assert.Equal("Grand Total|37.5|23|60.5", Picture(book.Sheets[1]).Split('\n')[^1]);
        Assert.StartsWith("Sum of Ár|Column Labels\nRow Labels|2025", Picture(book.Sheets[1]).Trim('\n'));
    }

    [Fact]
    public void DaysCountedFrom1904()
    {
        var file = OoxmlPackage.Read(XlsxWriter.Write(new Calc("hu-HU").Fill("A1", Shop).Book));
        var xml = file.Xml("xl/workbook.xml")!;
        xml.AddFirst(new XElement(Sheet.Ns + "workbookPr", new XAttribute("date1904", 1)));
        file.Set("xl/workbook.xml", xml);
        var (book, ed) = Open(file.ToBytes());
        Assert.True(book.Date1904);
        // The same numbers now mean days four years and a day later.
        var table = ed.AddPivot(ed.PivotSourceOf(ed.ListAt(book.Sheets[0], Area.Of(1, 1))), Plan([new(0, PivotUnit.Years)]), "K").Table;
        Assert.Equal("Év|Összeg / Ár\n2029|220\n2030|60.5\nVégösszeg|280.5", Picture(table.Sheet).Trim('\n'));
        var saved = Saved(book);
        Assert.Contains("2029-11-06T00:00:00", Encoding.UTF8.GetString(OoxmlPackage.Read(saved).Bytes("xl/pivotCache/pivotCacheDefinition1.xml")!));
        var (again, ed2) = Open(saved);
        Assert.Equal("", Reason(ed2, Only(again)));
        Assert.False(ed2.IsPivotOld(Only(again)));
    }
}

/// <summary>The long ones, in a class of their own: they run beside the others.</summary>
public class PivotRandomTests
{
    /// <summary>Random lists: every result is worked out once more in the plainest way there is.</summary>
    [Theory]
    [InlineData(20261223)]
    public void EveryResultIsRight(int seed)
    {
        var random = new Random(seed);
        PivotFunction[] functions = [PivotFunction.Sum, PivotFunction.Count, PivotFunction.Average, PivotFunction.Min, PivotFunction.Max];
        for (var round = 0; round < 40; round++)
        {
            var c = new Calc("hu-HU");
            var rows = new List<(DateTime Day, string A, string B, double? N)>();
            for (var i = 0; i < random.Next(1, 60); i++)
            {
                rows.Add((new DateTime(2024, 1, 1).AddDays(random.Next(900)), "a" + random.Next(4), random.Next(12) == 0 ? "" : "b" + random.Next(3), random.Next(10) == 0 ? null : Math.Round((random.NextDouble() * 2000) - 500, 2)));
            }
            c.Book.History.Run("x", () =>
            {
                foreach (var (name, i) in new[] { "Nap", "A", "B", "N" }.Select((n, i) => (n, i)))
                {
                    c.Book.Put(c.S, 0, i, new Cell(name));
                }
                var day = c.Book.Styles.With(0, new StyleChange { Format = BuiltInFormats.ShortDate });
                for (var r = 0; r < rows.Count; r++)
                {
                    c.Book.Put(c.S, r + 1, 0, new Cell(Serial.From(rows[r].Day), null, day));
                    c.Book.Put(c.S, r + 1, 1, new Cell(rows[r].A));
                    c.Book.Put(c.S, r + 1, 2, rows[r].B.Length > 0 ? new Cell(rows[r].B) : null);
                    c.Book.Put(c.S, r + 1, 3, rows[r].N is { } n ? new Cell(n) : null);
                }
            });
            var function = functions[round % 5];
            PivotBy down = new[] { new PivotBy(1), new PivotBy(2), new PivotBy(0, PivotUnit.Years) }[random.Next(3)], across = down.Column == 1 ? new PivotBy(2) : new PivotBy(1);
            var plan = Plan([down], [across], [new(3, function)]);
            var source = c.Ed.PivotSourceOf(new ListPlace(c.S, new Area(0, 0, rows.Count, 3), true));
            var table = c.Ed.AddPivot(source, plan, "K").Table;
            string Key(PivotBy by, (DateTime Day, string A, string B, double? N) r) => by.Column switch { 0 => r.Day.Year.ToString(CultureInfo.InvariantCulture), 1 => r.A, _ => r.B.Length > 0 ? r.B : "(üres)" };
            string? Want(string? x, string? y)
            {
                var n = rows.Where(r => (x is null || Key(down, r) == x) && (y is null || Key(across, r) == y)).Select(r => r.N).OfType<double>().ToList();
                return n.Count == 0 ? null : (function switch { PivotFunction.Sum => n.Aggregate(0m, (t, v) => t + (decimal)v), PivotFunction.Count => n.Count, PivotFunction.Average => n.Aggregate(0m, (t, v) => t + (decimal)v) / n.Count, PivotFunction.Min => (decimal)n.Min(), _ => (decimal)n.Max() }).ToString("0.000000", CultureInfo.InvariantCulture);
            }
            string? Has(int r, int col) => table.Sheet.ValueAt(r, col) is { IsNumber: true } v ? ((decimal)v.Number).ToString("0.000000", CultureInfo.InvariantCulture) : null;
            var body = table.Body;
            List<string> names = [.. rows.Select(r => Key(down, r)).Distinct().OrderBy(k => k == "(üres)").ThenBy(k => k, StringComparer.Ordinal)], heads = [.. rows.Select(r => Key(across, r)).Distinct().OrderBy(k => k == "(üres)").ThenBy(k => k, StringComparer.Ordinal)];
            Assert.Equal((names.Count + 3, heads.Count + 2), (body.Rows, body.Cols));
            for (var i = 0; i <= names.Count; i++)
            {
                Assert.Equal(i < names.Count ? names[i] : "Végösszeg", Calc.Text(table.Sheet.ValueAt(body.Row1 + 2 + i, 0)));
                for (var j = 0; j <= heads.Count; j++)
                {
                    Assert.Equal(j < heads.Count ? heads[j] : "Végösszeg", Calc.Text(table.Sheet.ValueAt(body.Row1 + 1, 1 + j)));
                    Assert.Equal(Want(i < names.Count ? names[i] : null, j < heads.Count ? heads[j] : null), Has(body.Row1 + 2 + i, 1 + j));
                }
            }
            var (book, ed) = Open(Saved(c.Book));
            Assert.Equal("", Reason(ed, Only(book)));
            Assert.False(ed.IsPivotOld(Only(book)));
        }
    }

    /// <summary>Whatever the parts of a pivot table hold: it is either understood or left alone, and the program goes on.</summary>
    [Theory]
    [InlineData(1223)]
    [InlineData(4247)]
    [InlineData(114)]
    [InlineData(1)]
    public void DamagedTablesDoNoHarm(int seed)
    {
        var random = new Random(seed);
        var (understood, refused) = (0, 0);
        foreach (var good in new[] { FullSample.Build(), PivotSample.Build(PivotSample.Compact), PivotSample.Build(PivotSample.ByMonth) })
        {
            for (var i = 0; i < 150; i++)
            {
                var package = OoxmlPackage.Read(good);
                var part = package.PartNames.Where(n => n.StartsWith("xl/pivot", StringComparison.Ordinal) && n.EndsWith(".xml", StringComparison.Ordinal)).ElementAt(random.Next(3));
                var xml = package.Xml(part)!;
                for (var k = 0; k < 1 + (i % 2); k++)
                {
                    var all = xml.Descendants().ToList();
                    var e = all[random.Next(all.Count)];
                    var attributes = e.Attributes().Where(a => !a.IsNamespaceDeclaration).ToList();
                    if (attributes.Count > 0 && random.Next(4) > 0)
                    {
                        var a = attributes[random.Next(attributes.Count)];
                        if (random.Next(4) == 0)
                        {
                            a.Remove();
                        }
                        else
                        {
                            a.Value = new[] { "0", "1", "2", "-1", "7", "99999999999", "", "x", "A1:B2", "2026-13-45" }[random.Next(10)];
                        }
                    }
                    else if (random.Next(2) == 0)
                    {
                        e.Remove();
                    }
                    else
                    {
                        e.AddAfterSelf(new XElement(e));
                    }
                }
                package.Set(part, xml);
                Workbook book;
                try
                {
                    book = XlsxReader.Read(package, Hu);
                }
                catch (Matrix.Common.Files.FileOpenException)
                {
                    continue;
                }
                var ed = new Editor(book);
                foreach (var table in book.Sheets.SelectMany(s => s.Pivots.All).ToList())
                {
                    _ = table.Sheet.LookAt(3, 1);
                    ed.IsPivotOld(table);
                    if (ed.PivotProblem(table) is null)
                    {
                        understood++;
                        ed.PlanOf(table, ed.SourceOf(table));
                        var before = Picture(table.Sheet);
                        try
                        {
                            ed.RefreshPivot(table);
                        }
                        catch (EditRefusedException)
                        {
                            continue;
                        }
                        // The data has not changed, so the table must not, either.
                        Assert.Equal(before, Picture(table.Sheet));
                        Assert.Null(ed.PivotProblem(table.Sheet.Pivots.All[0]));
                    }
                    else
                    {
                        refused++;
                    }
                }
                XlsxWriter.Verify(book, XlsxWriter.Write(book));
            }
        }
        Assert.True(understood > 60 && refused > 100, $"{understood} {refused}");
    }
}
