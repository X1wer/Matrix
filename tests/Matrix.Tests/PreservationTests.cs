// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using System.Xml.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using Matrix.Common.Files;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;
using Xunit;

namespace Matrix.Tests;

/// <summary>What the program does not know must come out of a save as it went in.</summary>
public class PreservationTests
{
    private static readonly CultureInfo Hu = CultureInfo.GetCultureInfo("hu-HU");

    /// <param name="file">The file.</param>
    /// <param name="test">Which test has made it.</param>
    /// <param name="untouched">Parts that come from Excel as they are: the validator does not know everything new in them.</param>
    internal static void AssertValid(byte[] file, [System.Runtime.CompilerServices.CallerMemberName] string test = "", params string[] untouched)
    {
        ExcelFiles.Keep(file, test);
        using var doc = SpreadsheetDocument.Open(new MemoryStream(file), false);
        var errors = new OpenXmlValidator(FileFormatVersions.Microsoft365).Validate(doc).Where(e => !untouched.Any(u => e.Part?.Uri.ToString().StartsWith(u, StringComparison.Ordinal) == true))
            // The boxes older programs show instead of slicers all have the number 0, as Excel writes them.
            .Where(e => !(e.Path?.XPath.Contains("mc:Fallback[1]/xdr:sp[1]/xdr:nvSpPr[1]/xdr:cNvPr[1]", StringComparison.Ordinal) == true && e.Description.Contains("unique", StringComparison.Ordinal)))
            // The size of the steps of a histogram: the validator wants it as a text, and that Excel takes for damaged (tried on 2026-12-26).
            .Where(e => !(e.Node is { LocalName: "binSize" or "binCount" } && e.Node.GetAttributes().Any(a => a.LocalName == "val") && (e.Description.Contains("'val' attribute is not declared", StringComparison.Ordinal) || e.Description.Contains("text value cannot be empty", StringComparison.Ordinal))))
            // What Excel writes into every chart it makes (that #N/A is a gap); the validator knows only the half of it.
            .Where(e => !(e.Node is { LocalName: "ext" } && e.Node.InnerXml.Contains("dataDisplayOptions16", StringComparison.Ordinal)))
            // Texts and days in one filter: Excel writes it so (tried on 2026-12-25), and so does the standard; only the validator does not know.
            .Where(e => !(e.Description.Contains("main:dateGroupItem", StringComparison.Ordinal) && e.Node?.FirstChild?.LocalName == "filter")).Select(e => $"{e.Part?.Uri} {e.Path?.XPath}: {e.Description} {(e.Node?.OuterXml is { } x ? x[..Math.Min(700, x.Length)] : "")}").ToList();
        Assert.True(errors.Count == 0, string.Join("\n", errors.Take(10)));
    }

    private static (Workbook Book, Editor Ed) Open(byte[] bytes)
    {
        var book = XlsxReader.Read(bytes, Hu);
        return (book, new Editor(book));
    }

    private static void Set(Editor ed, string sheet, string cell, string text)
    {
        var (r, c) = Calc.At(cell);
        ed.SetInput(ed.Book.FindSheet(sheet)!, r, c, text);
    }

    private static string Value(Workbook book, string sheet, string cell)
    {
        var (r, c) = Calc.At(cell);
        return Calc.Text(book.FindSheet(sheet)!.ValueAt(r, c));
    }

    private static string Part(byte[] file, string name) => Encoding.UTF8.GetString(OoxmlPackage.Read(file).Bytes(name) ?? []);

    /// <summary>The parts whose content differs, apart from those every save writes anew.</summary>
    internal static List<string> Differences(byte[] before, byte[] after, params string[] expected)
    {
        OoxmlPackage a = OoxmlPackage.Read(before), b = OoxmlPackage.Read(after);
        var always = new[] { "[Content_Types].xml", "xl/workbook.xml", "xl/_rels/workbook.xml.rels", "xl/sharedStrings.xml", "xl/calcChain.xml", "docProps/core.xml", "docProps/app.xml" };
        return [.. a.PartNames.Union(b.PartNames, StringComparer.OrdinalIgnoreCase).Except(always).Except(expected).Where(p => !(a.Bytes(p) is { } x && b.Bytes(p) is { } y && x.AsSpan().SequenceEqual(y)))];
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SavingWithoutAChangeKeepsEveryPart(bool macros)
    {
        var file = FullSample.Build(macros);
        var (book, _) = Open(file);
        var saved = XlsxWriter.Write(book, macros ? XlsxKind.MacroWorkbook : XlsxKind.Workbook);
        Assert.Empty(Differences(file, saved));
        XlsxWriter.Verify(book, saved);
        AssertValid(saved);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ChangingACellKeepsEverythingElse(bool macros)
    {
        var file = FullSample.Build(macros);
        var (book, ed) = Open(file);
        Set(ed, "Költségek", "C7", "9999");
        var saved = XlsxWriter.Write(book, macros ? XlsxKind.MacroWorkbook : XlsxKind.Workbook);
        Assert.Empty(Differences(file, saved, "xl/worksheets/sheet1.xml"));
        XlsxWriter.Verify(book, saved);
        AssertValid(saved);
        // Everything on the changed sheet that is not a cell is still there, word for word.
        XElement a = OoxmlPackage.Read(file).Xml("xl/worksheets/sheet1.xml")!, b = OoxmlPackage.Read(saved).Xml("xl/worksheets/sheet1.xml")!;
        static List<XElement> Rest(XElement x) => [.. x.Elements().Where(e => e.Name.LocalName is not ("sheetData" or "dimension" or "cols"))];
        Assert.Equal(Rest(a).Select(e => e.Name.LocalName), Rest(b).Select(e => e.Name.LocalName));
        foreach (var (x, y) in Rest(a).Zip(Rest(b)))
        {
            Assert.True(XNode.DeepEquals(Plain(x), Plain(y)), x + "\n" + y);
        }
        Assert.Equal(a.Element(a.Name.Namespace + "cols")?.Elements().Count(), b.Element(b.Name.Namespace + "cols")?.Elements().Count());
        // And the other cells.
        XNamespace n = Sheet.Ns;
        var cells = b.Descendants(n + "c").ToDictionary(c => (string)c.Attribute("r")!);
        foreach (var c in a.Descendants(n + "c"))
        {
            var now = cells[(string)c.Attribute("r")!];
            Assert.Equal((string?)c.Attribute("s") ?? "0", (string?)now.Attribute("s") ?? "0");
            Assert.Equal((string?)c.Attribute("cm"), (string?)now.Attribute("cm"));
            Assert.Equal(c.Element(n + "f") is null, now.Element(n + "f") is null);
        }
        Assert.Equal(a.Descendants(n + "c").Count(), b.Descendants(n + "c").Count());
        if (macros)
        {
            Assert.Equal(FullSample.MacroProject, OoxmlPackage.Read(saved).Bytes("xl/vbaProject.bin"));
        }
    }

    /// <summary>Without namespace declarations (they may move to another element) and spaces between elements.</summary>
    private static XElement Plain(XElement e)
    {
        var copy = new XElement(e);
        copy.DescendantsAndSelf().Attributes().Where(a => a.IsNamespaceDeclaration).Remove();
        copy.DescendantNodesAndSelf().OfType<System.Xml.Linq.XText>().Where(t => string.IsNullOrWhiteSpace(t.Value)).Remove();
        return copy;
    }

    [Fact]
    public void ResultsAgreeWithTheStoredOnes()
    {
        var (book, ed) = Open(FullSample.Build());
        Assert.Empty(book.Calculator.Compare().Select(d => $"{d.Sheet.Name}!{A1.Cell(d.Row, d.Col)}: {d.Stored} / {d.Own}"));
        Set(ed, "Adatok", "B2", "100");
        Assert.Equal("200", Value(book, "Adatok", "C2"));
        book.History.Undo();
        Assert.Equal("6", Value(book, "Adatok", "C2"));
    }

    [Fact]
    public void NoticesTellWhatIsNotShown()
    {
        var (book, _) = Open(FullSample.Build(true));
        Assert.Contains("macros", book.Notices);
        // Shapes are drawn; only one nobody here knows is mentioned (ShapeTests).
        Assert.DoesNotContain("shapes", book.Notices);
        // Colouring rules are drawn; only a kind this program does not know is mentioned.
        Assert.DoesNotContain("conditionalFormats", book.Notices);
        Assert.DoesNotContain("validations", book.Notices);
        Assert.DoesNotContain("pivots", book.Notices);
        Assert.DoesNotContain("comments", book.Notices);
        Assert.DoesNotContain("charts", book.Notices);
        Assert.DoesNotContain("sparklines", book.Notices);
        Assert.Empty(XlsxReader.Read(XlsxWriter.Write(new Calc().Book), Hu).Notices);
    }

    [Fact]
    public void InsertedRowsReachEveryPart()
    {
        var file = FullSample.Build();
        var (book, ed) = Open(file);
        var s = book.FindSheet("Költségek")!;
        ed.InsertRows(s, 5, 2); // Before row 6.
        var saved = XlsxWriter.Write(book);
        XlsxWriter.Verify(book, saved);
        AssertValid(saved);
        // The chart's data, the filter, the print area, the notes behind the place.
        Assert.Contains("$C$4:$C$10", Part(saved, "xl/charts/chart1.xml"));
        Assert.Contains("Költségek!$A$3:$D$10", Part(saved, "xl/workbook.xml"));
        Assert.Contains("Költségek!$A$1:$F$14", Part(saved, "xl/workbook.xml"));
        Assert.Contains("ref=\"B5\"", Part(saved, "xl/comments1.xml"));
        ed.InsertRows(s, 0, 1);
        saved = XlsxWriter.Write(book);
        AssertValid(saved);
        Assert.Contains("ref=\"B6\"", Part(saved, "xl/comments1.xml"));
        Assert.Contains("ref=\"B6\"", Part(saved, "xl/threadedComments/threadedComment1.xml"));
        Assert.Contains("<x:Row>5</x:Row>", Part(saved, "xl/drawings/vmlDrawing1.vml"));
        Assert.Contains("$C$5:$C$11", Part(saved, "xl/charts/chart1.xml"));
        // Undoing everything gives the old parts back.
        book.History.Undo();
        book.History.Undo();
        Assert.Empty(Differences(file, XlsxWriter.Write(book), "xl/worksheets/sheet1.xml"));
        Assert.Equal(book.FindSheet("Költségek")!.Xml.ToString(), Open(file).Book.FindSheet("Költségek")!.Xml.ToString());
    }

    [Fact]
    public void InsertedColumnsAndRenamedSheets()
    {
        var (book, ed) = Open(FullSample.Build());
        var data = book.FindSheet("Adatok")!;
        ed.InsertCols(data, 1, 1); // Inside the table.
        var saved = XlsxWriter.Write(book);
        AssertValid(saved);
        XlsxWriter.Verify(book, saved);
        Assert.Equal(["Név", "Oszlop4", "Darab", "Dupla"], book.Tables[0].Columns);
        Assert.Contains("Adatok!$C$2:$C$5", Part(saved, "xl/charts/chart2.xml"));
        Assert.Contains("ref=\"A1:D5\"", Part(saved, "xl/pivotCache/pivotCacheDefinition1.xml"));
        ed.RenameSheet(data, "Új adatok");
        // A renamed column is renamed in the formulas, too.
        Set(ed, "Új adatok", "C1", "Mennyiség");
        saved = XlsxWriter.Write(book);
        AssertValid(saved);
        Assert.Contains("'Új adatok'!$C$2:$C$5", Part(saved, "xl/charts/chart2.xml"));
        Assert.Contains("sheet=\"Új adatok\"", Part(saved, "xl/pivotCache/pivotCacheDefinition1.xml"));
        Assert.Contains("[Mennyiség]", Part(saved, "xl/worksheets/sheet2.xml"));
        Assert.DoesNotContain("[Darab]", Part(saved, "xl/tables/table1.xml"));
        var again = Open(saved).Book;
        Assert.Equal("6", Value(again, "Új adatok", "D2"));
        Assert.Empty(again.Calculator.Compare());
    }

    [Fact]
    public void AGrownTableKeepsEverythingElse()
    {
        var file = FullSample.Build();
        var (book, ed) = Open(file);
        Set(ed, "Adatok", "A6", "barack");
        Set(ed, "Adatok", "B6", "7");
        var saved = XlsxWriter.Write(book);
        AssertValid(saved);
        XlsxWriter.Verify(book, saved);
        // The chart, the pivot table and the choices of a cell on another sheet were the whole list, so the new row is in them, too.
        Assert.Contains("<xm:f>Adatok!$A$2:$A$6</xm:f>", Part(saved, "xl/worksheets/sheet1.xml"));
        Assert.Empty(Differences(file, saved, "xl/worksheets/sheet1.xml", "xl/worksheets/sheet2.xml", "xl/tables/table1.xml", "xl/charts/chart2.xml", "xl/pivotCache/pivotCacheDefinition1.xml"));
        Assert.Contains("Adatok!$B$2:$B$6", Part(saved, "xl/charts/chart2.xml"));
        Assert.Contains("ref=\"A1:C6\"", Part(saved, "xl/pivotCache/pivotCacheDefinition1.xml"));
        Assert.Contains("<autoFilter ref=\"A1:C6\"", Part(saved, "xl/tables/table1.xml"));
        var again = Open(saved).Book;
        Assert.Equal("14", Value(again, "Adatok", "C6"));
        Assert.Empty(again.Calculator.Compare());
        book.History.Undo();
        book.History.Undo();
        Assert.Empty(Differences(file, XlsxWriter.Write(book), "xl/worksheets/sheet1.xml", "xl/worksheets/sheet2.xml"));
    }

    [Fact]
    public void ATableIsChangedAndNothingBesideIt()
    {
        var file = FullSample.Build();
        var (book, ed) = Open(file);
        // Another look is the table's own business: not even its sheet is written.
        ed.SetTableDress(book.Tables[0], new TableDress("Saját csíkos", true, false, true));
        var saved = XlsxWriter.Write(book);
        AssertValid(saved);
        Assert.Empty(Differences(file, saved, "xl/tables/table1.xml"));
        var data = Open(saved).Book.FindSheet("Adatok")!;
        // In this style one row is plain, then two are coloured.
        Assert.Equal((true, null, 0xFFC7CE, 0xFFC7CE, null), (data.LookAt(0, 0).Bold, data.LookAt(1, 0).Fill?.Value, data.LookAt(2, 0).Fill?.Value, data.LookAt(3, 0).Fill?.Value, data.LookAt(4, 0).Fill?.Value));

        ed.RenameTable(book.Tables[0], "Gyümölcsök");
        ed.SetTotalsRow(book.Tables[0], true);
        saved = XlsxWriter.Write(book);
        AssertValid(saved);
        XlsxWriter.Verify(book, saved);
        Assert.Empty(Differences(file, saved, "xl/worksheets/sheet2.xml", "xl/tables/table1.xml"));
        Assert.Contains("Gyümölcsök[[#This Row],[Darab]]*2", Part(saved, "xl/worksheets/sheet2.xml"));
        Assert.Equal("44", Value(Open(saved).Book, "Adatok", "C6"));
        while (book.History.CanUndo)
        {
            book.History.Undo();
        }
        Assert.Empty(Differences(file, XlsxWriter.Write(book), "xl/worksheets/sheet2.xml"));
    }

    [Fact]
    public void AListOfAnOldFileBecomesATableAndBack()
    {
        var file = FullSample.Build();
        var (book, ed) = Open(file);
        var costs = book.FindSheet("Költségek")!;
        ed.MakeTable(costs, Calc.Range("A3:D8"), true);
        ed.MakePlain(book.Tables[0], false);
        var saved = XlsxWriter.Write(book);
        AssertValid(saved);
        XlsxWriter.Verify(book, saved);
        // The old table is gone, and the new one has a part of its own although the name of the old one is free.
        Assert.False(OoxmlPackage.Read(saved).Has("xl/tables/table1.xml"));
        Assert.Contains("displayName=\"Táblázat1\"", Part(saved, "xl/tables/table2.xml"));
        Assert.Contains("<f>$B2*2</f>", Part(saved, "xl/worksheets/sheet2.xml"));
        Assert.DoesNotContain("tablePart", Part(saved, "xl/worksheets/sheet2.xml"));
        // The filter of the sheet belongs to the table now, with the hidden name Excel keeps for it.
        Assert.DoesNotContain("<autoFilter", Part(saved, "xl/worksheets/sheet1.xml"));
        Assert.DoesNotContain("_FilterDatabase", Part(saved, "xl/workbook.xml"));
        Assert.Contains("x14:conditionalFormatting", Part(saved, "xl/worksheets/sheet1.xml"));
        var again = Open(saved).Book;
        Assert.Equal("20", Value(again, "Adatok", "C5"));
        Assert.Empty(again.Calculator.Compare());
        book.History.Undo();
        book.History.Undo();
        Assert.Empty(Differences(file, XlsxWriter.Write(book), "xl/worksheets/sheet1.xml", "xl/worksheets/sheet2.xml"));
    }

    [Fact]
    public void DeletedSheetsLeaveNothingBehind()
    {
        var (book, ed) = Open(FullSample.Build());
        ed.DeleteSheet(book.FindSheet("Kimutatás lap")!);
        var saved = XlsxWriter.Write(book);
        AssertValid(saved);
        var p = OoxmlPackage.Read(saved);
        Assert.DoesNotContain(p.PartNames, n => n.Contains("pivot", StringComparison.OrdinalIgnoreCase) || n.EndsWith("sheet3.xml"));
        ed.DeleteSheet(book.FindSheet("Költségek")!);
        saved = XlsxWriter.Write(book);
        AssertValid(saved);
        p = OoxmlPackage.Read(saved);
        Assert.DoesNotContain(p.PartNames, n => n.Contains("comments") || n.Contains("chart1") || n.Contains("image"));
        // The texts of the deleted sheet are gone from the common list.
        Assert.DoesNotContain("Lakbér", Part(saved, "xl/sharedStrings.xml"));
        Assert.Contains("ismeretlen rész", Part(saved, "xl/jovobeli/valami1.xml"));
        book.History.Undo();
        book.History.Undo();
        Assert.Empty(Differences(FullSample.Build(), XlsxWriter.Write(book), "xl/worksheets/sheet1.xml"));
    }

    [Fact]
    public void ANewSheetInAnOldFile()
    {
        var (book, ed) = Open(FullSample.Build());
        var s = ed.AddSheet(1);
        ed.SetInput(s, 0, 0, "=SZUM(Költségek!C4:C8)");
        ed.SetInput(s, 1, 0, "=SORSZÁMLISTA(3)");
        ed.SetInput(s, 0, 2, "új szöveg");
        ed.SetStyle(s, [Calc.Range("A1")], new StyleChange { Bold = true, Fill = 0xFFFF00, Format = "#,##0\\ \"Ft\"" });
        ed.DuplicateSheet(book.FindSheet("Költségek")!);
        var saved = XlsxWriter.Write(book, XlsxKind.Workbook, s);
        AssertValid(saved);
        XlsxWriter.Verify(book, saved);
        Assert.Contains("activeTab=\"2\"", Part(saved, "xl/workbook.xml"));
        var again = Open(saved).Book;
        Assert.Equal(FormulaKind.Dynamic, again.Sheets[2].Cells.Get(1, 0)!.Formula!.Kind);
        Assert.Equal("3", Calc.Text(again.Sheets[2].ValueAt(3, 0)));
        Assert.Null(again.Sheets[2].Cells.Get(3, 0));
        // Only one sheet is marked as chosen.
        Assert.Equal(1, OoxmlPackage.Read(saved).PartNames.Count(n => n.Contains("/sheet") && n.EndsWith(".xml") && Part(saved, n).Contains("tabSelected=\"1\"")));
    }

    [Fact]
    public void MacrosGoOnlyWhereTheyMay()
    {
        var (book, _) = Open(FullSample.Build(true));
        Assert.True(XlsxWriter.HasMacros(book));
        var plain = XlsxWriter.Write(book, XlsxKind.Workbook);
        AssertValid(plain);
        Assert.False(OoxmlPackage.Read(plain).Has("xl/vbaProject.bin"));
        Assert.True(OoxmlPackage.Read(XlsxWriter.Write(book, XlsxKind.MacroTemplate)).Has("xl/vbaProject.bin"));
    }

    [Fact]
    public void StrictFilesAreOpened()
    {
        var p = OoxmlPackage.Read(FullSample.Build());
        foreach (var part in p.PartNames.Where(n => n.EndsWith(".xml") || n.EndsWith(".rels")).ToList())
        {
            var text = Encoding.UTF8.GetString(p.Bytes(part)!).Replace(Sheet.Ns.NamespaceName, "http://purl.oclc.org/ooxml/spreadsheetml/main").Replace(OoxmlPackage.OfficeRel, "http://purl.oclc.org/ooxml/officeDocument/relationships")
                .Replace("http://schemas.openxmlformats.org/drawingml/2006/", "http://purl.oclc.org/ooxml/drawingml/");
            p.Set(part, Encoding.UTF8.GetBytes(text));
        }
        var (book, ed) = Open(p.ToBytes());
        Assert.Contains("strict", book.Notices);
        Set(ed, "Költségek", "C7", "9999");
        var saved = XlsxWriter.Write(book);
        AssertValid(saved);
        Assert.Contains("piros", Part(saved, "xl/drawings/drawing1.xml"));
    }
}

/// <summary>Writes the sample files for the window test: set MATRIX_SAMPLES to a folder.</summary>
public class SampleFiles
{
    [Fact]
    public void Write()
    {
        if (Environment.GetEnvironmentVariable("MATRIX_SAMPLES") is { Length: > 0 } folder)
        {
            File.WriteAllBytes(Path.Combine(folder, "sample.xlsx"), FullSample.Build());
            File.WriteAllBytes(Path.Combine(folder, "sample.xlsm"), FullSample.Build(macros: true));
            File.WriteAllBytes(Path.Combine(folder, "vba-calm.xlsm"), VbaSample.Calm());
            File.WriteAllBytes(Path.Combine(folder, "vba-alarm.xlsm"), VbaSample.Alarm());
            File.WriteAllBytes(Path.Combine(folder, "vba-run.xlsm"), VbaSample.Running());
            File.WriteAllBytes(Path.Combine(folder, "vba-starts.xlsm"), VbaSample.Starting());
            File.WriteAllBytes(Path.Combine(folder, "vba-corners.xlsm"), VbaSample.Corners());
            File.WriteAllBytes(Path.Combine(folder, "vba-corners-form.xlsm"), VbaSample.CornersWithWindow());
            File.WriteAllBytes(Path.Combine(folder, "vba-forms.xlsm"), VbaFormTests.Workbook());
            File.WriteAllBytes(Path.Combine(folder, "vba-windows.xlsm"), VbaWindowTests.Workbook());
            File.WriteAllBytes(Path.Combine(folder, "vba-large.xlsm"), VbaSample.Large());
            File.WriteAllBytes(Path.Combine(folder, "vba-broken.xlsm"), VbaSample.Broken());
            File.WriteAllBytes(Path.Combine(folder, "vba-hollow.xlsm"), VbaSample.Hollow());
            File.WriteAllBytes(Path.Combine(folder, "charts.xlsx"), ChartSample.Build());
            File.WriteAllBytes(Path.Combine(folder, "pivots.xlsx"), PivotSample.Build(PivotSample.Compact));
            File.WriteAllBytes(Path.Combine(folder, "pivots-excel.xlsx"), PivotExcelTests.Sample("pivots-by-excel.xlsx"));
            File.WriteAllBytes(Path.Combine(folder, "pivot-charts-excel.xlsx"), PivotChartExcelTests.Sample("places.xlsx"));
            File.WriteAllBytes(Path.Combine(folder, "pivot-chart-odd.xlsx"), PivotChartTests.NotUnderstood());
            File.WriteAllBytes(Path.Combine(folder, "slicers-excel.xlsx"), PivotExcelTests.Sample("slicers-by-excel.xlsx"));
            File.WriteAllBytes(Path.Combine(folder, "pivot-other.xlsx"), PivotSample.Build(PivotSample.Compact with { Definition = PivotSample.Compact.Definition.Replace("fld=\"3\" baseField", "fld=\"3\" showDataAs=\"percentOfTotal\" baseField", StringComparison.Ordinal) }));
            File.WriteAllBytes(Path.Combine(folder, "sparks.xlsx"), SparklineTests.Sample());
            File.WriteAllBytes(Path.Combine(folder, "macros.xlsx"), MacroTests.Sample());
            File.WriteAllBytes(Path.Combine(folder, "old.xls"), OldSample.Costs().File());
            File.WriteAllBytes(Path.Combine(folder, "old-macro.xls"), OldSample.CostsWithMacro().File());
            File.WriteAllBytes(Path.Combine(folder, "old-locked.xls"), OldSample.Costs().Locked("early", "Régi Jelszó 7"));
            File.WriteAllBytes(Path.Combine(folder, "binary.xlsb"), BinarySample.CostsWithMacro().File());
            File.WriteAllBytes(Path.Combine(folder, "older.xls"), new OldSample { Version = 0x500 }.Add("Lap").File());
            File.WriteAllBytes(Path.Combine(folder, "shapes-looks.xlsx"), ShapeExcelTests.Workbook("looks"));
            File.WriteAllBytes(Path.Combine(folder, "shapes-groups.xlsx"), ShapeExcelTests.Workbook("groups"));
            File.WriteAllBytes(Path.Combine(folder, "shapes-damaged.xlsx"), ShapeDamageTests.Workbook(400));
            File.WriteAllBytes(Path.Combine(folder, "drawings-smart.xlsx"), TiedLineTests.Sample()["smart-02.xlsx"]);
            File.WriteAllBytes(Path.Combine(folder, "drawings-group.xlsx"), TiedLineTests.Sample()["smart-03.xlsx"]);
            var foreign = ForeignExcelTests.Files();
            File.WriteAllBytes(Path.Combine(folder, "foreign.ods"), foreign["hand-libre.ods"]);
            File.WriteAllBytes(Path.Combine(folder, "foreign-xml.xls"), foreign["hand-program.xls"]);
            File.WriteAllBytes(Path.Combine(folder, "foreign.mht"), foreign["lists.mht"]);
        }
    }
}
