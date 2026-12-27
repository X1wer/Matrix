// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Xml.Linq;
using Matrix.Common.Files;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Files.Foreign;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;
using Xunit;
using static Matrix.Tests.ForeignSample;

namespace Matrix.Tests;

/// <summary>Files of banks and other programs: web pages, texts and XML under the name of a workbook, and OpenDocument.</summary>
public class ForeignTests
{
    private static readonly CultureInfo Hu = CultureInfo.GetCultureInfo("hu-HU"), En = CultureInfo.GetCultureInfo("en-US");

    private static (Workbook Book, TextImport? Import) Open(byte[] file, bool isText = false, CultureInfo? culture = null)
    {
        var opened = ForeignFile.Open(file, culture ?? Hu, "lista", isText);
        // Whatever it was, what is saved is a sound workbook.
        var saved = XlsxWriter.Write(opened.Book);
        XlsxWriter.Verify(opened.Book, saved);
        PreservationTests.AssertValid(saved);
        return opened;
    }

    private static Workbook Page(string html, CultureInfo? culture = null) => Open(Encoding.UTF8.GetBytes(html), culture: culture).Book;

    private static Workbook Document(string sheets, string styles = "", params (string, object)[] more) => Open(Ods(Content(sheets, styles), more)).Book;

    private static CellValue At(Workbook book, string cell, int sheet = 0) => A1.TryCell(cell, out var row, out var col) ? book.Sheets[sheet].ValueAt(row, col) : throw new ArgumentException(cell);

    private static CellStyle Look(Workbook book, string cell, int sheet = 0) => A1.TryCell(cell, out var row, out var col) ? book.Styles[book.Sheets[sheet].StyleAt(row, col)] : throw new ArgumentException(cell);

    private static string? Formula(Workbook book, string cell, int sheet = 0) => A1.TryCell(cell, out var row, out var col) && book.Sheets[sheet].Cells.Get(row, col)?.Formula is { Tree: { } tree } ? Printer.Print(tree, FormulaSyntax.English, row, col) : null;

    private static OpenProblem Problem(byte[] file) => Assert.Throws<FileOpenException>(() => ForeignFile.Open(file, Hu, "lista")).Problem;

    // ---- What is in it ----

    [Fact]
    public void WhatIsInAFileCountsAndNotItsName()
    {
        Assert.Equal(BookSource.Web, Page("<html><body><table><tr><td>1</td></tr></table></body></html>").Source);
        Assert.Equal(BookSource.Web, Page("  \r\n<!-- x --><TABLE><TR><TD>1</TABLE>").Source);
        Assert.Equal(BookSource.Text, Open("Dátum\tÖsszeg\r\n2026.12.24\t100\r\n"u8.ToArray()).Book.Source);
        Assert.Equal(BookSource.Xml, Open(Encoding.UTF8.GetBytes(Xml(XmlSheet("<Row><Cell><Data ss:Type=\"Number\">1</Data></Cell></Row>")))).Book.Source);
        Assert.Equal(BookSource.OpenDocument, Document(Lap(Row(Number("1")))).Source);
        Assert.Equal(BookSource.Excel, Open(FullSample.Build()).Book.Source);
        Assert.Equal(BookSource.Old, Open(new OldSample().Add("Egy").File()).Book.Source);
        // Also under the name of a text.
        Assert.Equal(BookSource.Excel, ForeignFile.Open(FullSample.Build(), Hu, "x", isText: true).Book.Source);
        Assert.Equal(BookSource.Web, ForeignFile.Open("<table><tr><td>1<td>2</table>"u8.ToArray(), Hu, "x", isText: true).Book.Source);
        Assert.Equal(BookSource.Text, ForeignFile.Open("<p>nincs tábla</p>;1\r\n"u8.ToArray(), Hu, "x", isText: true).Book.Source);
        Assert.Equal(BookSource.Text, ForeignFile.Open([], Hu, "x", isText: true).Book.Source);
    }

    [Fact]
    public void WhatIsNoTableIsToldSo()
    {
        Assert.Equal(OpenProblem.NoTable, Problem("<html><body><p>A munkamenet lejárt.</p></body></html>"u8.ToArray()));
        Assert.Equal(OpenProblem.NoTable, Problem("<?xml version=\"1.0\"?><Document xmlns=\"urn:iso:std:iso:20022\"><Ntry>1</Ntry></Document>"u8.ToArray()));
        // The word in a script is no table, and what Excel saves as a page names others, which nobody looks for.
        Assert.Equal(OpenProblem.NoTable, Problem("<html><head><script>x = '<table><tr><td>1</td></tr></table>'</script></head><frameset><frame src=\"a.htm\"><noframes><body><p>keretek</p></body></noframes></frameset></html>"u8.ToArray()));
        Assert.Equal(OpenProblem.NoTable, Problem(Archive(("a.htm", "text/html", "<p>semmi</p>"))));
        Assert.Equal(OpenProblem.NotKnown, Problem([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52]));
        Assert.Equal(OpenProblem.Empty, Problem([]));
        Assert.Equal(OpenProblem.NotKnown, Problem(Zip(("mimetype", "application/vnd.oasis.opendocument.text"), ("content.xml", Content("")))));
        Assert.Equal(OpenProblem.Damaged, Problem(Ods(Content(""))));
        Assert.Equal(OpenProblem.Damaged, Problem(Ods(Content(Lap(Row(Number("1")))).Replace("</table:table>", ""))));
        Assert.Equal(OpenProblem.Encrypted, Problem(Ods("x", ("META-INF/manifest.xml", "<manifest:manifest xmlns:manifest=\"urn:oasis:names:tc:opendocument:xmlns:manifest:1.0\"><manifest:file-entry manifest:full-path=\"content.xml\"><manifest:encryption-data/></manifest:file-entry></manifest:manifest>"))));
    }

    [Fact]
    public void NothingIsFetchedFromAnywhere()
    {
        // Somebody listens at the address all these files name.
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var web = $"http://127.0.0.1:{port}/";
        var secret = Path.Combine(Path.GetTempPath(), $"matrix-secret-{port}.png");
        File.WriteAllBytes(secret, Png);
        try
        {
            var file = new Uri(secret).AbsoluteUri;
            var page = Page($"<!DOCTYPE html SYSTEM \"{web}x.dtd\"><html><head><base href=\"{web}\"><link rel=stylesheet href=\"{web}a.css\"><script src=\"{web}a.js\"></script><style>@import url({web}b.css); td {{ background:url({web}c.png) }}</style><meta http-equiv=refresh content=\"0;url={web}\"></head>"
                + $"<body onload=\"fetch('{web}')\"><iframe src=\"{web}f\"></iframe><object data=\"{file}\"></object><table background=\"{web}t.png\"><tr><td>1<img src=\"{web}d.png\"><img src=\"{file}\"></td><td><a href=\"{web}\">link</a></td></tr></table></body></html>");
            Assert.Equal((1, "link"), (At(page, "A1").Number, At(page, "B1").Text));
            Assert.True(page.Sheets[0].Links.IsEmpty);

            string Image(string address) => $"<draw:frame svg:width=\"1cm\" svg:height=\"1cm\"><draw:image xlink:href=\"{address}\"/></draw:frame>";
            string[] outside = [web + "a.png", file, "../" + Path.GetFileName(secret), @"\\127.0.0.1\share\a.png", "//127.0.0.1/a.png", "/" + secret];
            var document = Document(Lap($"<table:table-source xlink:href=\"{web}other.ods\"/><table:shapes>{string.Concat(outside.Select(Image))}</table:shapes>" + Row(Number("1"), $"<table:table-cell office:value-type=\"string\"><text:p><text:a xlink:href=\"{file}\">x</text:a></text:p></table:table-cell>",
                Worked($"of:=['{file}'#$Lap.A1]", "5"), Worked($"of:=WEBSERVICE(\"{web}\")", "6"), Worked("of:=DDE(\"soffice\";\"x\";\"y\")", "7"))));
            Assert.Empty(Drawing.Of(document.Sheets[0]));
            Assert.True(document.Sheets[0].Links.IsEmpty);
            Assert.Equal(["formulas", "links", "pictures", "queries"], document.Lost);
            Assert.Equal((5.0, null, 7.0, null), (At(document, "C1").Number, Formula(document, "C1"), At(document, "E1").Number, Formula(document, "E1")));
            Assert.All(document.Package!.PartNames, p => Assert.DoesNotContain(document.Package.Rels(p), r => r.External));

            var xml = Open(Encoding.UTF8.GetBytes(Xml(XmlSheet($"<Row><Cell ss:HRef=\"{file}\"><Data ss:Type=\"Number\">1</Data></Cell><Cell ss:Formula=\"='{web}[a.xls]Lap'!R1C1\"><Data ss:Type=\"Number\">8</Data></Cell></Row>")))).Book;
            Assert.Equal((8.0, null), (At(xml, "B1").Number, Formula(xml, "B1")));
            Assert.True(xml.Sheets[0].Links.IsEmpty);

            // A document type can name other files, and take in what is in them: files with one are not read at all.
            foreach (var type in new[] { $"<!DOCTYPE x SYSTEM \"{web}x.dtd\">", $"<!DOCTYPE x [<!ENTITY e SYSTEM \"{file}\">]>", "<!DOCTYPE x [<!ENTITY a \"aaaaaaaaaa\"><!ENTITY b \"&a;&a;&a;&a;&a;&a;&a;&a;\">]>" })
            {
                Assert.Equal(OpenProblem.Damaged, Problem(Ods(Content(Lap(Row(Text("&e;")))).Replace("?>", "?>" + type))));
                var said = Xml(XmlSheet("<Row><Cell><Data ss:Type=\"String\">&e;</Data></Cell></Row>")).Replace("<Workbook", type + "<Workbook");
                Assert.Equal(OpenProblem.Damaged, Problem(Encoding.UTF8.GetBytes(said)));
            }
            Assert.Equal(OpenProblem.NoTable, Problem(Archive(("main.htm", "text/html", $"<!--[if gte mso 9]><xml><x:ExcelWorksheets><x:ExcelWorksheet><x:Name>A</x:Name><x:WorksheetSource HRef=\"{file}\"/></x:ExcelWorksheet></x:ExcelWorksheets></xml><![endif]--><frameset><frame src=\"{web}\"></frameset>"))));
            Thread.Sleep(50);
            Assert.False(listener.Pending(), "somebody has asked for something");
        }
        finally
        {
            File.Delete(secret);
        }
    }

    // ---- Web pages ----

    [Fact]
    public void ABankStatementInAPage()
    {
        var (book, import) = Open("""
            <html><head><meta charset="utf-8"><style>th { background-color: #003366; color: #fff }</style></head><body><h1>Számlatörténet</h1><p>Időszak: 2026.12.01. – 2026.12.31.</p>
            <table border="1"><thead><tr><th>Dátum</th><th>Megjegyzés</th><th>Összeg</th><th>Számlaszám</th><th>Kód</th></tr></thead>
            <tr><td>2026.12.01.</td><td>Bolt &amp; Társa</td><td>-12 345,60</td><td>11773016-01234567-00000000</td><td>0012345</td></tr>
            <tr><td>2026.12.24.</td><td>Fizetés<br>decemberre</td><td>450&nbsp;000,00</td><td>10300002-10203040-50607080</td><td>0000077</td></tr></table></body></html>
            """u8.ToArray());
        Assert.Equal("lista", book.Sheets[0].Name);
        Assert.Equal(("Számlatörténet", "Dátum", "Bolt & Társa", "Fizetés\ndecemberre"), (At(book, "A1").Text, At(book, "A3").Text, At(book, "B4").Text, At(book, "B5").Text));
        Assert.Equal((46357.0, -12345.6, 450000.0), (At(book, "A4").Number, At(book, "C4").Number, At(book, "C5").Number));
        Assert.Equal(("11773016-01234567-00000000", "0012345"), (At(book, "D4").Text, At(book, "E4").Text));
        Assert.True(Look(book, "A3") is { Bold: true, Fill.Value: 0x003366, Color.Value: 0xFFFFFF, Left.Style: LineStyle.Thin });
        Assert.True(Look(book, "B5").Wrap);
        Assert.Equal((true, 2, ','), (import!.IsPage, import.Preface, import.Guess.Decimal));
        Assert.Empty(book.Lost);
    }

    [Fact]
    public void AmountsAndDaysOfAnotherCountry()
    {
        var html = "<table><tr><td colspan=3>Statement</td></tr><tr><td>Date</td><td>Amount</td><td>Balance</td></tr><tr><td>13/12/2026</td><td>1,234.56</td><td>10,234.56</td></tr><tr><td>24/12/2026</td><td>(99.00)</td><td>10,135.56</td></tr></table>";
        var (book, import) = Open(Encoding.UTF8.GetBytes(html));
        Assert.Equal((46369.0, 1234.56, -99.0), (At(book, "A3").Number, At(book, "B3").Number, At(book, "B4").Number));
        Assert.Equal([new Area(0, 0, 0, 2)], book.Sheets[0].Merges);
        // The user may see it otherwise: the same panel as for a text file, and a step that can be undone.
        var ed = new Editor(book);
        ed.ImportAgain(book.Sheets[0], import!, import!.Guess.With(0, new ImportColumn(ImportKind.Text)) with { Skip = import.Preface });
        Assert.Equal(("Date", "13/12/2026", 1234.56), (At(book, "A1").Text, At(book, "A2").Text, At(book, "B2").Number));
        Assert.Empty(book.Sheets[0].Merges);
        ed.ImportAgain(book.Sheets[0], import, import.Guess.With(1, new ImportColumn(ImportKind.Skip)));
        Assert.Equal([new Area(0, 0, 0, 1)], book.Sheets[0].Merges);
        Assert.Equal(10234.56, At(book, "B3").Number);
        book.History.Undo();
        book.History.Undo();
        Assert.Equal((46369.0, "Statement"), (At(book, "A3").Number, At(book, "A1").Text));
        Assert.Equal([new Area(0, 0, 0, 2)], book.Sheets[0].Merges);
    }

    [Theory]
    [InlineData("990,-", 990)]
    [InlineData("1 200,-", 1200)]
    [InlineData("-990,-", -990)]
    [InlineData("990,--", 990)]
    [InlineData("990-", -990)]
    [InlineData("990,50-", -990.5)]
    public void AmountsWithoutChange(string text, double expected) => Assert.Equal(expected, TextImport.ReadNumber(text, ',')!.Value.Value);

    [Fact]
    public void WhatSpreadsheetsAddToAPage()
    {
        var book = Page("""
            <html xmlns:x="urn:schemas-microsoft-com:office:excel"><head><!--[if gte mso 9]><xml><x:ExcelWorkbook><x:ExcelWorksheets><x:ExcelWorksheet><x:Name>Forgalom 2026/12</x:Name></x:ExcelWorksheet></x:ExcelWorksheets></x:ExcelWorkbook></xml><![endif]-->
            <style>.text { mso-number-format:"\@"; } .money { mso-number-format:"\#\,\#\#0\.00\\ \0022Ft\0022"; }</style></head><body><table>
            <tr><th>Kód</th><th>Nap</th><th>Összeg</th><th>Szöveg</th><th>Képlet</th></tr>
            <tr><td class=text>00123</td><td x:num="46380" style='mso-number-format:"yyyy\\-mm\\-dd"'>2026-12-24</td><td class=money x:num="1234.5678">1 234,57 Ft</td><td x:str>007</td><td x:num="3" x:fmla="=1+2">3</td></tr>
            <tr><td class=text>12345</td><td x:num="46381" style='mso-number-format:"yyyy\\-mm\\-dd"'>2026-12-25</td><td class=money>2 000,00 Ft</td><td x:str>2026</td><td x:fmla="=WEBSERVICE(&quot;http://127.0.0.1/&quot;)">x</td></tr></table></body></html>
            """);
        Assert.Equal("Forgalom 2026_12", book.Sheets[0].Name);
        Assert.Equal(("00123", "12345", "007", "2026"), (At(book, "A2").Text, At(book, "A3").Text, At(book, "D2").Text, At(book, "D3").Text));
        Assert.Equal((46380.0, 1234.5678, 2000.0, 3.0), (At(book, "B2").Number, At(book, "C2").Number, At(book, "C3").Number, At(book, "E2").Number));
        Assert.Equal(("@", "yyyy\\-mm\\-dd", "#,##0.00\\ \"Ft\""), (Look(book, "A2").Format, Look(book, "B2").Format, Look(book, "C2").Format));
        // Formulas of a page come as their results.
        Assert.All(book.Sheets[0].Cells.In(Area.Whole), c => Assert.Null(c.Cell.Formula));
        Assert.Equal(("formulas", 2), (book.Lost.Single(), book.LostFormulas));
    }

    [Fact]
    public void TablesThatOnlyMakeTheLayoutAreTakenApart()
    {
        var book = Page("""
            <table width="100%"><tr><td><table><tr><td><a href="/">Főoldal</a></td></tr><tr><td>Kilépés</td></tr></table></td><td>Számlák<table><tr><th>Név</th><th>Összeg</th></tr><tr><td>Áram</td><td>12.500 Ft</td></tr>
            <tr><td>Víz</td><td><table><tr><td>4.300</td><td>Ft</td></tr></table></td></tr></table>Összesen: 2 tétel</td></tr><tr><td colspan=2>Lábléc</td></tr></table>
            """);
        Assert.Equal(["Főoldal\nKilépés", "Számlák", "Név", "Áram", "Víz", "Összesen: 2 tétel", "Lábléc"], Enumerable.Range(0, 7).Select(r => book.Sheets[0].ValueAt(r, 0).Text));
        Assert.Equal((12500.0, 4300.0), (At(book, "B4").Number, At(book, "B5").Number));
        Assert.Empty(book.Sheets[0].Merges);
    }

    [Fact]
    public void MergedAndHiddenPartsOfAPage()
    {
        var book = Page("<table><tr><th rowspan=2>Név</th><th colspan=2>2026</th></tr><tr><th>I.</th><th>II.</th></tr><tr><td>Alma</td><td>1</td><td>2</td></tr><tr style=\"display:none\"><td>Rejtett</td><td>3</td><td>4</td></tr>"
            + "<tr><td rowspan=2>Körte</td><td>5</td><td>6</td></tr><tr><td><span style='display:none'>007</span>7</td><td style='display:none'>8</td><td>9</td></tr><tr hidden><td></td></tr></table>");
        var sheet = book.Sheets[0];
        Assert.Equal(["A1:A2", "B1:C1", "A5:A6"], sheet.Merges.Select(A1.Range));
        // A row that is not shown is hidden here, too; a cell stays, or the ones behind it would move.
        Assert.Equal((true, false, 3.0), (sheet.Cells.Props(3).Hidden, sheet.Cells.Props(4).Hidden, At(book, "B4").Number));
        Assert.Equal((7.0, 8.0, 9.0), (At(book, "B6").Number, At(book, "C6").Number, At(book, "D6").Number));
        Assert.Equal(5, sheet.UsedArea.Row2);
    }

    [Fact]
    public void EmptyCellsBesideEachOtherAreNotMerged()
    {
        const string html = "<table><tr><td>a</td><td colspan=3 style='mso-ignore:colspan'></td><td>b</td></tr><tr><td colspan=2 style='height:15.0pt;mso-ignore:colspan'>hosszú</td><td colspan=3 style='mso-ignore:colspan'></td></tr></table>";
        var book = Page(html);
        Assert.Equal(("b", 0), (At(book, "E1").Text, book.Sheets[0].Merges.Count));
        // From the clipboard, too.
        var c = new Calc();
        c.Ed.PasteTable(c.S, new CellPos(0, 0), HtmlTable.Read(html)!);
        Assert.Equal(("b", 0), (c["E1"], c.S.Merges.Count));
    }

    [Theory]
    [InlineData("windows-1250", 1250, "")]
    [InlineData("windows-1250", 1250, "<meta charset=windows-1250>")]
    [InlineData("iso-8859-2", 28592, "<meta http-equiv=Content-Type content='text/html; charset=iso-8859-2'>")]
    [InlineData("utf-8", 65001, "")]
    [InlineData("utf-8", 65001, "<meta charset=utf-8>")]
    // It says one thing and is another.
    [InlineData("windows-1250", 1250, "<meta charset=utf-8>")]
    [InlineData("utf-16", 1200, "<meta charset=utf-8>")]
    public void AccentedLettersOfAPage(string name, int page, string said)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var encoding = Encoding.GetEncoding(page);
        var (book, import) = Open([.. page == 1200 ? encoding.GetPreamble() : [], .. encoding.GetBytes($"<html><head>{said}</head><table><tr><td>Őrült űrhajó</td><td>árvíztűrő</td></tr></table></html>")]);
        Assert.Equal("Őrült űrhajó", At(book, "A1").Text);
        Assert.Equal((name, true), (import!.Guess.Encoding.WebName, import.Encodings.Count > 3));
    }

    [Fact]
    public void AWorkbookSavedAsAWebArchive()
    {
        var file = Archive(("file:///C:/x/fuzet.htm", "text/html", "<html xmlns:x=\"urn:schemas-microsoft-com:office:excel\"><!--[if gte mso 9]><xml><x:ExcelWorkbook><x:ExcelWorksheets><x:ExcelWorksheet><x:Name>Első &amp; más</x:Name><x:WorksheetSource HRef=\"fuzet_elemei/sheet001.htm\"/></x:ExcelWorksheet>"
                + "<x:ExcelWorksheet><x:Name>Üres</x:Name><x:WorksheetSource HRef=\"fuzet_elemei/sheet002.htm\"/></x:ExcelWorksheet><x:ExcelWorksheet><x:Name>Harmadik</x:Name><x:WorksheetSource HRef=\"fuzet_elemei/sheet003.htm\"/></x:ExcelWorksheet></x:ExcelWorksheets></x:ExcelWorkbook></xml><![endif]--></html>"),
            ("file:///C:/x/fuzet_elemei/stylesheet.css", "text/css", ".xl65 { font-weight:700; background:#C6EFCE; mso-number-format:\"0\\.0%\" }"),
            ("file:///C:/x/fuzet_elemei/sheet001.htm", "text/html", "<html xmlns:o=\"urn:schemas-microsoft-com:office:office\"><table><col width=198><col width=64 span=2><col width=0 style='display:none'><tr><td>Őr</td><td class=xl65>25,6%</td><td>1</td><td>2</td></tr></table></html>"),
            ("file:///C:/x/fuzet_elemei/sheet002.htm", "text/html", "<html><table><tr><td></td></tr></table></html>"),
            ("file:///C:/x/fuzet_elemei/sheet003.htm", "text/html", "<html><table><tr><td>3</td></tr></table></html>"));
        var (book, import) = Open(file);
        Assert.Null(import);
        Assert.Equal(["Első & más", "Üres", "Harmadik"], book.Sheets.Select(s => s.Name));
        Assert.Equal(("Őr", 0.256, 3.0), (At(book, "A1").Text, At(book, "B1").Number, At(book, "A1", 2).Number));
        Assert.True(Look(book, "B1") is { Bold: true, Fill.Value: 0xC6EFCE, Format: "0.0%" });
        Assert.Equal(28.28515625, book.Sheets[0].ColumnAt(0)!.Width);
        Assert.True(book.Sheets[0].ColumnAt(3)!.Hidden);
        // A page alone in an archive can be read in another way.
        var one = Open(Archive(("x.htm", "text/html", "<table><tr><td>1.234,5</td></tr></table>")));
        Assert.Equal((1234.5, 1), (At(one.Book, "A1").Number, one.Import!.Encodings.Count));
        // Cut off in the middle, what is there is read.
        Assert.Equal("Őr", At(ForeignFile.Open(file[..^300], Hu, "x").Book, "A1").Text);
    }

    // ---- Texts ----

    [Fact]
    public void ATextUnderTheNameOfAWorkbook()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        const string text = "Dátum\tNév\tÖsszeg\r\n2026.12.24\tŐri\t1 234,50\r\n2026.12.25\tŰrge\t-20,00\r\n";
        // With two bytes a letter and no mark that says so, as some programs write it.
        foreach (var file in new[] { Encoding.GetEncoding(1250).GetBytes(text), Encoding.UTF8.GetBytes(text), Encoding.Unicode.GetBytes(text), [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(text)] })
        {
            var (book, import) = Open(file);
            Assert.Equal(('\t', "Őri", 1234.5, 46380.0), (import!.Guess.Separator, At(book, "B2").Text, At(book, "C2").Number, At(book, "A2").Number));
            Assert.False(import.IsPage);
        }
    }

    // ---- XML of Excel 2003 ----

    [Fact]
    public void AWorkbookInXml()
    {
        var file = Xml(XmlSheet("""
            <Column ss:Width="120"/><Column ss:Index="3" ss:Width="80" ss:Span="1"/><Row ss:StyleID="h"><Cell><Data ss:Type="String">Vevő</Data></Cell><Cell><Data ss:Type="String">Kelt</Data></Cell></Row>
            <Row><Cell ss:MergeDown="1"><Data ss:Type="String">Kovács &amp; Társa</Data></Cell><Cell><Data ss:Type="DateTime">2026-12-24T00:00:00.000</Data></Cell><Cell><Data ss:Type="Number">1000</Data></Cell><Cell ss:StyleID="m" ss:Formula="=RC[-1]*1.27"><Data ss:Type="Number">1270</Data></Cell></Row>
            <Row><Cell><Data ss:Type="String">mellette</Data></Cell><Cell><Data ss:Type="Number">2000.5</Data></Cell><Cell ss:Formula="=SUM(R2C3:R3C3)"/></Row>
            <Row ss:Index="6" ss:Height="30" ss:AutoFitHeight="0"><Cell ss:Index="2" ss:MergeAcross="1" ss:HRef="https://example.com/"><Data ss:Type="Boolean">1</Data></Cell><Cell><Data ss:Type="Error">#N/A</Data></Cell><Cell><ss:Data ss:Type="String" xmlns="http://www.w3.org/TR/REC-html40"><B>vastag</B> és <Font html:Color="#FF0000">piros</Font></ss:Data><Comment ss:Author="Én"><ss:Data xmlns="http://www.w3.org/TR/REC-html40">jegyzet</ss:Data></Comment></Cell></Row>
            """, "Számlák", """
            <WorksheetOptions xmlns="urn:schemas-microsoft-com:office:excel"><FreezePanes/><SplitHorizontal>1</SplitHorizontal><Zoom>150</Zoom><ProtectObjects>False</ProtectObjects></WorksheetOptions><AutoFilter x:Range="R1C1:R3C3" xmlns="urn:schemas-microsoft-com:office:excel"><AutoFilterColumn x:Index="3" x:Type="Custom"><AutoFilterCondition x:Operator="GreaterThan" x:Value="5"/></AutoFilterColumn></AutoFilter>
            <DataValidation xmlns="urn:schemas-microsoft-com:office:excel"><Range>R2C3:R3C3</Range><Type>Whole</Type><Min>0</Min><Max>20000</Max></DataValidation><ConditionalFormatting xmlns="urn:schemas-microsoft-com:office:excel"><Range>R2C3:R3C3</Range><Condition><Qualifier>Greater</Qualifier><Value1>RC1</Value1><Format Style='color:red;font-weight:700'/></Condition></ConditionalFormatting>
            """) + "<Worksheet ss:Name=\"Üres\"/>", "<Styles><Style ss:ID=\"Default\" ss:Name=\"Normal\"><Font ss:FontName=\"Arial\" ss:Size=\"9\"/></Style><Style ss:ID=\"h\"><Font ss:Bold=\"1\"/><Interior ss:Color=\"#DDDDDD\" ss:Pattern=\"Solid\"/></Style><Style ss:ID=\"m\"><NumberFormat ss:Format=\"Currency\"/></Style></Styles><Names><NamedRange ss:Name=\"Kulcs\" ss:RefersTo=\"=Számlák!R2C3\"/></Names>");
        var book = Open(Encoding.UTF8.GetBytes(file)).Book;
        var s = book.Sheets[0];
        Assert.Equal((BookSource.Xml, true, 0), (book.Source, book.IsOld, book.Lost.Count));
        Assert.Equal(["Számlák", "Üres"], book.Sheets.Select(x => x.Name));
        Assert.Equal(("Kovács & Társa", 46380.0, "mellette", 3000.5), (At(book, "A2").Text, At(book, "B2").Number, At(book, "B3").Text, At(book, "D3").Number));
        Assert.Equal(("C2*1.27", "SUM($C$2:$C$3)"), (Formula(book, "D2"), Formula(book, "D3")));
        // A day without a format is shown as a day all the same.
        Assert.True(Formats.For(Look(book, "B2").Format));
        Assert.True(Look(book, "A1") is { Bold: true, Fill.Value: 0xDDDDDD } && Look(book, "A2") is { FontName: "Arial", FontSize: 9 } && Look(book, "D2").Format.Contains("Ft"));
        Assert.Equal(["A2:A3", "B6:C6"], s.Merges.Select(A1.Range));
        Assert.True(At(book, "B6").Bool && At(book, "D6").IsError);
        Assert.Equal(("vastag és piros", "jegyzet"), (At(book, "E6").Text, s.Notes.At(5, 4)!.AllText));
        Assert.False(s.Links.IsEmpty);
        Assert.Equal((30.0, 23.0), (s.Cells.Props(5).Height!.Value, Math.Round(s.ColumnAt(0)!.Width!.Value)));
        Assert.True(s.Checks.At(1, 2) is not null && s.Filters.Count() == 1);
        Assert.Contains("ySplit=\"1\"", s.Xml.ToString());
        Assert.Contains("cellIs", s.Xml.ToString());
        Assert.Equal("Számlák!$C$2", book.Names.Single(n => n.Name == "Kulcs").Text);
    }

    [Fact]
    public void AWorkbookInXmlWithOtherLetters()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        // Written by hand, or by a program that does not know better: blank lines in front, another encoding, attributes without their namespace.
        var file = "\r\n  " + Xml("<Worksheet Name=\"Őrlap\"><Table><Row><Cell Index=\"2\"><Data Type=\"Number\">12</Data></Cell><Cell><Data ss:Type=\"String\">űr</Data></Cell><Cell><Data ss:Type=\"Number\">nem szám</Data></Cell></Row></Table></Worksheet>").Replace("UTF-8", "windows-1250");
        var book = Open(Encoding.GetEncoding(1250).GetBytes(file)).Book;
        Assert.Equal(("Őrlap", 12.0, "űr", "nem szám"), (book.Sheets[0].Name, At(book, "B1").Number, At(book, "C1").Text, At(book, "D1").Text));
    }

    private static class Formats
    {
        public static bool For(string code) => Matrix.Sheets.Formats.NumberFormat.For(code).IsDate;
    }

    // ---- OpenDocument ----

    [Fact]
    public void ValuesOfADocument()
    {
        var book = Document(Lap(Row(Number("1.5"), Text("ő &amp; ű"), "<table:table-cell office:value-type=\"date\" office:date-value=\"2026-12-24T18:30:00\"/>", "<table:table-cell office:value-type=\"time\" office:time-value=\"PT26H30M15S\"/>", "<table:table-cell office:value-type=\"boolean\" office:boolean-value=\"true\"/>",
                "<table:table-cell office:value-type=\"percentage\" office:value=\"0.25\"/>", "<table:table-cell office:value-type=\"currency\" office:currency=\"HUF\" office:value=\"-990\"/>", "<table:table-cell office:value-type=\"string\" office:string-value=\"\" calcext:value-type=\"error\"><text:p>#N/A</text:p></table:table-cell>", "<table:table-cell calcext:value-type=\"error\" office:value-type=\"string\"><text:p>Err:502</text:p></table:table-cell>")
            + "<table:table-row table:number-rows-repeated=\"3\">" + Number("7", " table:number-columns-repeated=\"2\"") + "</table:table-row>" + "<table:table-row table:number-rows-repeated=\"1048500\"><table:table-cell table:number-columns-repeated=\"16384\"/></table:table-row>" + Row(Number("9"))));
        Assert.Equal((1.5, "ő & ű", 46380.770833333336, true, 0.25, -990.0), (At(book, "A1").Number, At(book, "B1").Text, At(book, "C1").Number, At(book, "E1").Bool, At(book, "F1").Number, At(book, "G1").Number));
        Assert.Equal(1.10434, At(book, "D1").Number, 1e-5);
        Assert.True(Formats.For(Look(book, "C1").Format) && Formats.For(Look(book, "D1").Format) && Look(book, "F1").Format.Contains('%'));
        Assert.Equal((ErrorCode.NA, ErrorCode.Value), (At(book, "H1").Error, At(book, "I1").Error));
        Assert.Equal((7.0, 7.0, true, 9.0), (At(book, "A2").Number, At(book, "B4").Number, At(book, "C4").IsEmpty, At(book, "A1048505").Number));
        Assert.Equal(1 + 8 + 6 + 1, book.Sheets[0].Cells.In(Area.Whole).Count());
        Assert.Equal((BookSource.OpenDocument, 0), (book.Source, book.Lost.Count));
    }

    [Theory]
    [InlineData("of:=SUM([.A1:.A3];2)", "SUM(A1:A3,2)")]
    [InlineData("of:=[.$A$1]+[$'Másik lap'.B2]", "$A$1+'Másik lap'!B2")]
    [InlineData("of:=SUM([$Lap.A1:$'Másik lap'.B2])", "SUM('Lap:Másik lap'!A1:B2)")]
    [InlineData("oooc:=IF([.A1]>0;\"i;gen\";{1;2|3;4})", "IF(A1>0,\"i;gen\",{1,2;3,4})")]
    [InlineData("=[.A1]&\" [.B1] \"\"x\"\"\"", "A1&\" [.B1] \"\"x\"\"\"")]
    [InlineData("of:=SUM([.A1:.B2]!([.B1:.B3]~[.A5]))", "SUM(A1:B2 (B1:B3,A5))")]
    [InlineData("of:=COM.MICROSOFT.IFS(TRUE();1)", "IFS(TRUE(),1)")]
    [InlineData("of:=LEGACY.NORMSDIST(1)", "NORMSDIST(1)")]
    [InlineData("of:=SUM([.A:.A])", "SUM(A:A)")]
    [InlineData("of:=SUM([.$2:.3])", "SUM($2:3)")]
    [InlineData("of:=1E5+1.5e-3%", "1E5+1.5e-3%")]
    [InlineData("of:=[.A1#REF!]+#DIV/0!", "#REF!+#DIV/0!")]
    [InlineData("msoxl:=SUM(A1:A3)*2", "SUM(A1:A3)*2")]
    [InlineData("of:=[.A1]^2<>-3", "A1^2<>-3")]
    [InlineData("of:=IMSUM(\"1+i\";\"2\")", "IMSUM(\"1+i\",\"2\")")]
    // These have no counterpart, or lead out of the file: the last result stays.
    [InlineData("of:=['file:///C:/mas.ods'#$Lap.A1]", null)]
    [InlineData("of:=ORG.LIBREOFFICE.RAWSUBTRACT(5;2)", null)]
    [InlineData("of:=ORG.OPENOFFICE.EASTERSUNDAY(2026)", null)]
    [InlineData("of:=INDIRECT(\"Lap.A1\")", null)]
    [InlineData("of:=[$Nincs.A1]", null)]
    [InlineData("of:=CEILING(-2.5;1;1)", null)]
    [InlineData("of:=SUM([.A1:.B2", null)]
    [InlineData("of:=VALAMI(1)", null)]
    [InlineData("of:='Fejléc'", null)]
    [InlineData("of:=1+", null)]
    public void FormulasOfADocument(string written, string? expected)
    {
        var book = Document(Lap(Row(Number("1"), Number("2")) + Row(Number("3"), Number("4")) + Row() + Row(Worked(written, "42"))) + Lap(Row(Number("5")), "Másik lap"));
        Assert.Equal(expected, Formula(book, "A4"));
        Assert.Equal(42, At(book, "A4").Number);
        Assert.Equal(expected is null ? 1 : 0, book.LostFormulas);
    }

    [Fact]
    public void LooksOfADocument()
    {
        const string styles = """
            <style:style style:name="co1" style:family="table-column"><style:table-column-properties style:column-width="5.23875cm"/></style:style><style:style style:name="co2" style:family="table-column"><style:table-column-properties style:column-width="1.69333cm"/></style:style>
            <style:style style:name="ro1" style:family="table-row"><style:table-row-properties style:row-height="30pt" style:use-optimal-row-height="false"/></style:style>
            <number:currency-style style:name="N1P0"><number:number number:decimal-places="0" number:min-integer-digits="1" number:grouping="true"/><number:text> </number:text><number:currency-symbol>Ft</number:currency-symbol></number:currency-style>
            <number:currency-style style:name="N1"><style:text-properties fo:color="#ff0000"/><number:text>-</number:text><number:number number:decimal-places="0" number:min-integer-digits="1" number:grouping="true"/><number:text> </number:text><number:currency-symbol>Ft</number:currency-symbol><style:map style:condition="value()&gt;=0" style:apply-style-name="N1P0"/></number:currency-style>
            <number:date-style style:name="N2"><number:year number:style="long"/><number:text>. </number:text><number:month number:style="long" number:textual="true"/><number:text> </number:text><number:day/><number:text>.</number:text></number:date-style>
            <number:time-style style:name="N3" number:truncate-on-overflow="false"><number:hours/><number:text>:</number:text><number:minutes number:style="long"/></number:time-style>
            <number:number-style style:name="N4"><number:number number:decimal-places="3" loext:min-decimal-places="1" number:min-integer-digits="1"/><number:text> kg</number:text></number:number-style>
            <style:style style:name="alap" style:family="table-cell"><style:table-cell-properties fo:background-color="#ffff00" fo:border="0.75pt solid #0000ff" style:vertical-align="middle"/><style:text-properties fo:font-weight="bold" fo:font-size="14pt" fo:color="#112233"/></style:style>
            <style:style style:name="ce1" style:family="table-cell" style:parent-style-name="alap" style:data-style-name="N1"><style:table-cell-properties fo:border-left="none" fo:wrap-option="wrap" style:rotation-angle="270"/><style:paragraph-properties fo:text-align="end"/><style:text-properties fo:font-weight="normal" style:text-underline-style="solid"/></style:style>
            <style:style style:name="ce2" style:family="table-cell" style:data-style-name="N2"/><style:style style:name="ce3" style:family="table-cell" style:data-style-name="N3"/><style:style style:name="ce4" style:family="table-cell" style:data-style-name="N4"/>
            <style:style style:name="T1" style:family="text"><style:text-properties fo:color="#ff0000"/></style:style>
            """;
        var book = Document(Lap("<table:table-column table:style-name=\"co1\" table:default-cell-style-name=\"ce2\"/><table:table-column table:style-name=\"co2\" table:number-columns-repeated=\"16383\"/><table:table-row table:style-name=\"ro1\">"
            + Number("5") + Number("-5", " table:style-name=\"ce1\"") + Number("5", " table:style-name=\"ce3\"") + Number("5", " table:style-name=\"ce4\"") + Text("Egy <text:span text:style-name=\"T1\">piros</text:span><text:s text:c=\"3\"/>\n   szó<text:line-break/>új<text:tab/>sor") + "</table:table-row>"), styles);
        Assert.True(Look(book, "B1") is { Fill.Value: 0xFFFF00, Bold: false, FontSize: 14, Underline: Underline.Single, Color.Value: 0x112233, HAlign: HAlign.Right, VAlign: VAlign.Center, Wrap: true, Rotation: -90, Left.Style: LineStyle.None } look
            && look.Right == new Edge(LineStyle.Thin, new Rgb(0x0000FF)), Look(book, "B1").ToString());
        Assert.Equal(("#,##0\\ \"Ft\";[Red]-#,##0\\ \"Ft\"", "yyyy\\.\\ mmmm\\ d\\.", "[h]:mm", "0.0##\\ \"kg\""), (Look(book, "B1").Format, Look(book, "A1").Format, Look(book, "C1").Format, Look(book, "D1").Format));
        // The empty cells of a column look like it.
        Assert.Equal("yyyy\\.\\ mmmm\\ d\\.", Look(book, "A9").Format);
        Assert.Equal("Egy piros    szó\núj\tsor", At(book, "E1").Text);
        Assert.Equal((28.28515625, 30.0, true), (book.Sheets[0].ColumnAt(0)!.Width, book.Sheets[0].Cells.Props(0).Height, book.Sheets[0].Cells.Props(0).CustomHeight));
        Assert.Null(book.Sheets[0].ColumnAt(5)?.Width);
    }

    [Fact]
    public void WhatElseIsInADocument()
    {
        const string styles = """
            <style:style style:name="ta1" style:family="table" style:master-page-name="mp"><style:table-properties table:display="true"/></style:style><style:style style:name="ta2" style:family="table"><style:table-properties table:display="false"/></style:style>
            <style:style style:name="Rossz" style:family="table-cell"><style:table-cell-properties fo:background-color="#ffcccc"/></style:style><style:style style:name="m" style:family="table-cell"><style:map style:condition="cell-content()&lt;0" style:apply-style-name="Rossz" style:base-cell-address="Lap.A2"/></style:style>
            """;
        var settings = Part("settings", "<office:settings><config:config-item-set config:name=\"ooo:view-settings\"><config:config-item-map-indexed config:name=\"Views\"><config:config-item-map-entry><config:config-item-map-named config:name=\"Tables\"><config:config-item-map-entry config:name=\"Lap\"><config:config-item config:name=\"VerticalSplitMode\">2</config:config-item>"
            + "<config:config-item config:name=\"VerticalSplitPosition\">1</config:config-item><config:config-item config:name=\"ZoomValue\">120</config:config-item></config:config-item-map-entry></config:config-item-map-named><config:config-item config:name=\"ActiveTable\">Lap</config:config-item></config:config-item-map-entry></config:config-item-map-indexed></config:config-item-set></office:settings>");
        var paper = Part("styles", "<office:automatic-styles><style:page-layout style:name=\"pm\"><style:page-layout-properties fo:page-width=\"29.7cm\" fo:page-height=\"21cm\" style:print-orientation=\"landscape\" fo:margin-top=\"2cm\" fo:margin-left=\"1cm\" style:scale-to-X=\"1\" style:scale-to-Y=\"0\"/></style:page-layout></office:automatic-styles>"
            + "<office:master-styles><style:master-page style:name=\"mp\" style:page-layout-name=\"pm\"><style:header><style:region-left><text:p>A &amp; B</text:p></style:region-left><style:region-right><text:p><text:page-number>1</text:page-number>/<text:page-count>9</text:page-count></text:p></style:region-right></style:header></style:master-page></office:master-styles>");
        var sheet = "<table:shapes/><table:table-column/><table:table-column-group table:display=\"false\"><table:table-column table:visibility=\"collapse\"/></table:table-column-group><table:table-column table:number-columns-repeated=\"16382\"/>"
            + "<table:table-header-rows>" + Row(Text("Név"), Text("Ár"), Text("Fajta")) + "</table:table-header-rows>"
            + Row(Number("-1", " table:style-name=\"m\""), Number("2"), Text("x", " table:content-validation-name=\"v\""), "<table:table-cell table:number-columns-spanned=\"2\" table:number-rows-spanned=\"2\" office:value-type=\"string\"><office:annotation office:display=\"true\"><dc:creator>Valaki</dc:creator><text:p>egy</text:p><text:p>kettő</text:p></office:annotation><text:p><text:a xlink:href=\"https://example.com/\">web</text:a></text:p></table:table-cell>", "<table:covered-table-cell/>")
            + Row(Number("3", " table:style-name=\"m\""), Number("4"), Text("y", " table:content-validation-name=\"v\""))
            + "<table:table-row-group><table:table-row table:visibility=\"filter\">" + Number("5", " table:style-name=\"m\"") + "<table:table-cell><draw:frame draw:name=\"Kép\" svg:x=\"1mm\" svg:y=\"1mm\" svg:width=\"2cm\" svg:height=\"1cm\"><draw:image xlink:href=\"Pictures/a.png\"/><svg:desc>pont</svg:desc></draw:frame></table:table-cell></table:table-row></table:table-row-group>"
            + Row("<table:table-cell><draw:frame><draw:object xlink:href=\"./Object 1\"/></draw:frame><draw:custom-shape/><draw:control/></table:table-cell>");
        var file = "<table:content-validations><table:content-validation table:name=\"v\" table:condition=\"of:cell-content-is-in-list(&quot;x&quot;;&quot;y&quot;)\" table:base-cell-address=\"Lap.C2\"><table:error-message table:title=\"Hiba\" table:display=\"true\"><text:p>Válassz!</text:p></table:error-message></table:content-validation></table:content-validations>"
            + Lap(sheet, attributes: " table:style-name=\"ta1\" table:print-ranges=\"Lap.A1:Lap.D9\"") + Lap(Row(Number("1")), "Egy nagyon hosszú nevű munkalap, amely nem fér el", " table:style-name=\"ta2\" table:protected=\"true\" table:protection-key=\"x\"")
            + "<table:named-expressions><table:named-range table:name=\"ár\" table:cell-range-address=\"$Lap.$B$2:.$B$4\" table:base-cell-address=\"$Lap.$A$1\"/><table:named-expression table:name=\"áfa\" table:expression=\"27%\" table:base-cell-address=\"$Lap.$A$1\"/></table:named-expressions>"
            + "<table:database-ranges><table:database-range table:name=\"__Anonymous_Sheet_DB__0\" table:target-range-address=\"Lap.A1:Lap.C4\" table:display-filter-buttons=\"true\"><table:filter><table:filter-condition table:field-number=\"0\" table:value=\"5\" table:operator=\"!=\"/></table:filter></table:database-range></table:database-ranges><table:data-pilot-tables><table:data-pilot-table table:name=\"P\"/></table:data-pilot-tables>";
        var book = Document(file, styles, ("settings.xml", settings), ("styles.xml", paper), ("Pictures/a.png", Png), ("Object 1/mimetype", "application/vnd.oasis.opendocument.chart"), ("meta.xml", Part("meta", "<office:meta><dc:title>Cím</dc:title><meta:initial-creator>Író</meta:initial-creator></office:meta>")));
        var s = book.Sheets[0];
        Assert.Equal(["charts", "controls", "pivots", "shapes", "sheetPassword"], book.Lost);
        Assert.Equal(31, book.Sheets[1].Name.Length);
        Assert.Equal((SheetState.Hidden, true, false), (book.Sheets[1].State, book.Sheets[1].IsProtected, s.IsProtected));
        Assert.Equal(["D2:E3"], s.Merges.Select(A1.Range));
        Assert.Equal((true, 1), (s.Cells.Props(3).Hidden, s.Cells.Props(3).Outline));
        Assert.True(s.ColumnAt(1) is { Hidden: true, Outline: 1 });
        Assert.Equal("egy\nkettő", s.Notes.At(1, 3)!.AllText);
        Assert.Equal(("Kép", "pont", new CellPos(3, 1)), Drawing.Of(s).Select(d => (d.Name, d.Description, d.From)).Single());
        Assert.Equal((true, true), (s.Checks.ChoicesAt(1, 2)?.Find("y") is not null, s.Checks.ChoicesAt(2, 2)?.Find("x") is not null));
        Assert.Equal((true, false), (s.LookAt(1, 0).Fill is { Value: 0xFFCCCC }, s.LookAt(2, 0).Fill is { Value: 0xFFCCCC }));
        Assert.Equal(("Lap!$B$2:$B$4", "27%"), (book.Names.Single(n => n.Name == "ár").Text, book.Names.Single(n => n.Name == "áfa").Text));
        Assert.Equal(("Lap!$A$1:$D$9", "Lap!$1:$1"), (book.Names.Single(n => n.Name == "_xlnm.Print_Area").Text, book.Names.Single(n => n.Name == "_xlnm.Print_Titles").Text));
        var xml = s.Xml.ToString();
        Assert.Contains("state=\"frozen\"", xml);
        Assert.Contains("orientation=\"landscape\"", xml);
        Assert.Contains("&amp;LA &amp;&amp; B&amp;R&amp;P/&amp;N", xml);
        Assert.Contains("operator=\"notEqual\"", xml);
        Assert.Contains("zoomScale=\"120\"", xml);
        Assert.Contains("Cím", book.Package!.Xml("docProps/core.xml")!.Value);
    }

    [Theory]
    [InlineData("&lt;5", "cellIs", "lessThan", "5")]
    [InlineData("between(1,[.B1])", "cellIs", "between", "1|B1")]
    [InlineData("formula-is(MOD([.A1];2)=0)", "expression", null, "MOD(A1,2)=0")]
    [InlineData("contains-text(&quot;x&quot;)", "containsText", "containsText", "NOT(ISERROR(SEARCH(\"x\",A1)))")]
    [InlineData("duplicate", "duplicateValues", null, "")]
    [InlineData("top-percent(10)", "top10", null, "")]
    [InlineData("below-equal-average", "aboveAverage", null, "")]
    [InlineData("is-error", "containsErrors", null, "ISERROR(A1)")]
    [InlineData("valami(1)", null, null, null)]
    public void RulesOfLibreOffice(string value, string? type, string? comparison, string? formulas)
    {
        var book = Document(Lap(Row(Number("1"), Number("2")) + "<calcext:conditional-formats><calcext:conditional-format calcext:target-range-address=\"Lap.A1:Lap.A9\"><calcext:condition calcext:apply-style-name=\"Jó\" calcext:value=\"" + value + "\" calcext:base-cell-address=\"Lap.A1\"/></calcext:conditional-format></calcext:conditional-formats>"),
            "<style:style style:name=\"Jó\" style:family=\"table-cell\"><style:text-properties fo:font-weight=\"bold\"/></style:style>");
        var rule = book.Sheets[0].Xml.Descendants(Sheet.Ns + "cfRule").SingleOrDefault();
        Assert.Equal((type, comparison), ((string?)rule?.Attribute("type"), (string?)rule?.Attribute("operator")));
        Assert.Equal(formulas, rule is null ? null : string.Join('|', rule.Elements().Select(e => e.Value)));
        Assert.Equal(type is null ? ["rules"] : [], book.Lost);
    }

    [Fact]
    public void ScalesBarsAndSignsOfLibreOffice()
    {
        string Rule(string cells, string inside) => $"<calcext:conditional-format calcext:target-range-address=\"Lap.{cells}\">{inside}</calcext:conditional-format>";
        string Entry(string kind, string type, string value, string more = "") => $"<calcext:{kind} calcext:type=\"{type}\" calcext:value=\"{value}\"{more}/>";
        var book = Document(Lap(Row(Number("1"), Number("2"), Number("3")) + "<calcext:conditional-formats>"
            + Rule("A1:Lap.A9", "<calcext:color-scale>" + Entry("color-scale-entry", "minimum", "0", " calcext:color=\"#ffffff\"") + Entry("color-scale-entry", "percentile", "50", " calcext:color=\"#ffff00\"") + Entry("color-scale-entry", "maximum", "0", " calcext:color=\"#ff0000\"") + "</calcext:color-scale>")
            + Rule("B1:Lap.B9", "<calcext:data-bar calcext:positive-color=\"#3465a4\">" + Entry("formatting-entry", "auto-minimum", "0") + Entry("formatting-entry", "auto-maximum", "0") + "</calcext:data-bar>")
            + Rule("C1:Lap.C9", "<calcext:icon-set calcext:icon-set-type=\"3Arrows\">" + Entry("formatting-entry", "percent", "0") + Entry("formatting-entry", "percent", "33") + Entry("formatting-entry", "percent", "66") + "</calcext:icon-set>")
            + Rule("C1:Lap.C9", "<calcext:icon-set calcext:icon-set-type=\"3Smilies\"/>") + "</calcext:conditional-formats>"));
        Assert.Equal(["colorScale", "dataBar", "iconSet"], book.Sheets[0].Xml.Descendants(Sheet.Ns + "cfRule").Select(r => (string?)r.Attribute("type")));
        Assert.Equal(["rules"], book.Lost);
    }

    [Theory]
    [InlineData("cell-content-is-whole-number() and cell-content()&gt;=1", "whole", "greaterThanOrEqual", "1")]
    [InlineData("cell-content-is-decimal-number() and cell-content-is-not-between(1,[.A1])", "decimal", "notBetween", "1|A1")]
    [InlineData("cell-content-text-length()&lt;=5", "textLength", "lessThanOrEqual", "5")]
    [InlineData("cell-content-text-length-is-between(1,5)", "textLength", null, "1|5")]
    [InlineData("cell-content-is-in-list([$Lap.$A$1:.$A$9])", "list", null, "Lap!$A$1:$A$9")]
    [InlineData("is-true-formula([.A1]&gt;0)", "custom", null, "A1>0")]
    [InlineData("cell-content-is-date() and cell-content()&gt;DATE(2026;1;1)", "date", "greaterThan", "DATE(2026,1,1)")]
    [InlineData("valami()", null, null, null)]
    public void InputRulesOfADocument(string condition, string? type, string? comparison, string? formulas)
    {
        var book = Document($"<table:content-validations><table:content-validation table:name=\"v\" table:condition=\"of:{condition}\" table:base-cell-address=\"Lap.A1\"/></table:content-validations>" + Lap(Row(Number("1", " table:content-validation-name=\"v\""))));
        var check = book.Sheets[0].Xml.Descendants(Sheet.Ns + "dataValidation").SingleOrDefault();
        Assert.Equal((type, comparison), ((string?)check?.Attribute("type"), (string?)check?.Attribute("operator")));
        Assert.Equal(formulas, check is null ? null : string.Join('|', check.Elements().Select(e => e.Value)));
        Assert.Equal(type is null ? ["checks"] : [], book.Lost);
    }

    [Fact]
    public void ADocumentAsASingleFile()
    {
        var flat = Content(Lap(Row(Number("7"), $"<table:table-cell><draw:frame svg:width=\"1cm\" svg:height=\"1cm\"><draw:image><office:binary-data>{Convert.ToBase64String(Png)}</office:binary-data></draw:image></draw:frame></table:table-cell>"))).Replace("office:document-content", "office:document");
        var book = Open(Encoding.UTF8.GetBytes(flat)).Book;
        Assert.Equal((7.0, BookSource.OpenDocument), (At(book, "A1").Number, book.Source));
        Assert.Single(Drawing.Of(book.Sheets[0]));
    }

    // ---- Limits ----

    [Fact]
    public void FilesThatWantTooMuchAreRefused()
    {
        // A few letters that say they are billions of cells.
        Assert.Equal(OpenProblem.TooLarge, Problem(Ods(Content(Lap("<table:table-row table:number-rows-repeated=\"1048576\">" + Number("1", " table:number-columns-repeated=\"16384\"") + "</table:table-row>")))));
        Assert.Equal(OpenProblem.TooLarge, Problem(Ods(Content(string.Concat(Enumerable.Range(0, 3000).Select(i => Lap("", "L" + i)))))));
        Assert.Equal(OpenProblem.TooLarge, Problem(Encoding.UTF8.GetBytes("<table>" + string.Concat(Enumerable.Repeat("<tr><td rowspan=1000 colspan=1000>x</td></tr>", 10)) + "</table>")));
        Assert.Equal(OpenProblem.TooLarge, Problem(Encoding.UTF8.GetBytes("<table><tr>" + string.Concat(Enumerable.Repeat("<td>1", 17_000)) + "</table>")));
        // Elements within elements without an end.
        Assert.Equal(OpenProblem.Damaged, Problem(Ods(Content(Lap(Row("<table:table-cell>" + string.Concat(Enumerable.Repeat("<text:span>", 5000)) + string.Concat(Enumerable.Repeat("</text:span>", 5000)) + "</table:table-cell>"))))));
        Assert.Equal(OpenProblem.Damaged, Problem(Encoding.UTF8.GetBytes(Xml(XmlSheet("<Row><Cell><Data ss:Type=\"String\">" + string.Concat(Enumerable.Repeat("<B>", 5000)) + string.Concat(Enumerable.Repeat("</B>", 5000)) + "</Data></Cell></Row>")))));
        Assert.Equal(1, At(Page(string.Concat(Enumerable.Repeat("<table><tr><td>", 3000)) + "1"), "A1").Number);
        foreach (var kind in new[] { "table-rows", "table-row-group", "table-columns", "table-column-group" })
        {
            Assert.Equal(OpenProblem.Damaged, Problem(Ods(Content(Lap(string.Concat(Enumerable.Repeat($"<table:{kind}>", 50_000)) + string.Concat(Enumerable.Repeat($"</table:{kind}>", 50_000)))))));
        }
        // Styles that stand behind themselves.
        var circle = Document(Lap(Row(Number("1", " table:style-name=\"a\""))), "<style:style style:name=\"a\" style:family=\"table-cell\" style:parent-style-name=\"b\"/><style:style style:name=\"b\" style:family=\"table-cell\" style:parent-style-name=\"a\"/>");
        Assert.Equal(1, At(circle, "A1").Number);
        // Empty rows to the edge, each with a look of its own, are no reason to refuse a file.
        var styled = Document(Lap(Row(Number("1")) + "<table:table-row table:number-rows-repeated=\"1048575\"><table:table-cell table:style-name=\"a\" table:number-columns-repeated=\"300\"/></table:table-row>"), "<style:style style:name=\"a\" style:family=\"table-cell\"><style:table-cell-properties fo:background-color=\"#ff0000\"/></style:style>");
        Assert.True(styled.Sheets[0].Cells.Count is > 1 and <= 200_001);
    }

    [Fact]
    public void APackedPartThatUnpacksWithoutEndIsRefused()
    {
        // Three gigabytes of blanks, packed twice as small as nothing.
        using var ms = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        {
            using (var s = zip.CreateEntry("mimetype", System.IO.Compression.CompressionLevel.NoCompression).Open())
            {
                s.Write("application/vnd.oasis.opendocument.spreadsheet"u8);
            }
            using var body = zip.CreateEntry("content.xml", System.IO.Compression.CompressionLevel.Fastest).Open();
            var whole = Content(Lap(Row(Number("1"))));
            var at = whole.IndexOf("<table:table-row", StringComparison.Ordinal);
            body.Write(Encoding.UTF8.GetBytes(whole[..at]));
            var blank = Encoding.UTF8.GetBytes(new string(' ', 1 << 22));
            for (var i = 0; i < 300; i++)
            {
                body.Write(blank);
            }
            body.Write(Encoding.UTF8.GetBytes(whole[at..]));
        }
        Assert.Equal(OpenProblem.TooLarge, Problem(ms.ToArray()));
    }

    // ---- Damaged files ----

    [Fact]
    public void DamagedOnesOpenOrSayWhyNot()
    {
        // MATRIX_LONG=seed x rounds goes on for longer, with other damages.
        var asked = Environment.GetEnvironmentVariable("MATRIX_LONG")?.Split('x').Select(int.Parse).ToArray();
        var random = new Random(asked?[0] ?? 7);
        XElement Load(byte[] file, string? part) => part is null ? XElement.Load(new MemoryStream(file)) : XElement.Load(new System.IO.Compression.ZipArchive(new MemoryStream(file)).GetEntry(part)!.Open());
        var samples = ForeignExcelTests.Files();
        var libre = samples["hand-libre.ods"];
        var (content, styles, settings) = (Load(libre, "content.xml"), Load(libre, "styles.xml"), Load(libre, "settings.xml"));
        var (cells, lists, program) = (Load(samples["cells.xml"], null), Load(samples["lists.xml"], null), Load(samples["hand-program.xls"], null));
        var pages = samples.Where(s => s.Key.EndsWith(".mht", StringComparison.Ordinal) || s.Key.StartsWith("hand-", StringComparison.Ordinal) && !s.Key.Contains("libre") && !s.Key.Contains("program")).OrderBy(s => s.Key, StringComparer.Ordinal).Select(s => s.Value).ToList();
        int opened = 0, refused = 0;
        var unsound = new Dictionary<string, string>();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < (asked?[1] ?? 600); i++)
        {
            byte[] file;
            switch (i % 3)
            {
                case 0:
                    var which = random.Next(5);
                    file = Zip(("mimetype", "application/vnd.oasis.opendocument.spreadsheet"), ("content.xml", (which < 3 ? Damaged(content, random) : content).ToString(SaveOptions.DisableFormatting)), ("styles.xml", (which == 3 ? Damaged(styles, random) : styles).ToString(SaveOptions.DisableFormatting)),
                        ("settings.xml", (which == 4 ? Damaged(settings, random) : settings).ToString(SaveOptions.DisableFormatting)), ("Pictures/1.png", Png));
                    break;
                case 1:
                    file = Encoding.UTF8.GetBytes(Damaged(random.Next(4) switch { 0 => cells, 1 => lists, _ => program }, random).ToString(SaveOptions.DisableFormatting));
                    break;
                default:
                    file = (byte[])pages[random.Next(pages.Count)].Clone();
                    for (var n = random.Next(1, 12); n > 0; n--)
                    {
                        file[random.Next(file.Length)] = random.Next(3) == 0 ? (byte)"<>\"'=&;/ -"[random.Next(10)] : (byte)random.Next(256);
                    }
                    file = random.Next(10) == 0 ? file[..random.Next(1, file.Length)] : file;
                    break;
            }
            Workbook book;
            try
            {
                book = ForeignFile.Open(file, i % 2 == 0 ? Hu : En, "lista").Book;
                opened++;
            }
            catch (FileOpenException)
            {
                refused++;
                continue;
            }
            if (i % 7 < 3)
            {
                // What opens can be saved, and is a sound file then.
                try
                {
                    var saved = XlsxWriter.Write(book);
                    XlsxWriter.Verify(book, saved);
                    PreservationTests.AssertValid(saved);
                }
                catch (Exception e) when (e is Xunit.Sdk.XunitException or SaveCheckException)
                {
                    // One of each kind is enough.
                    if (unsound.TryAdd(System.Text.RegularExpressions.Regex.Replace(e.Message.Split('\n')[0], "[A-Z]*[0-9]+", "#"), $"round {i}: {e.Message.Split('\n')[0]}") && asked is not null)
                    {
                        File.WriteAllBytes(Path.Combine(Path.GetTempPath(), $"matrix-foreign-{asked[0]}-{i}.bin"), file);
                    }
                }
            }
        }
        Assert.True(unsound.Count == 0, string.Join("\n", unsound.Values));
        Assert.True(asked is not null || opened > 350 && refused > 10, $"{opened} opened, {refused} refused");
        Assert.True(asked is not null || clock.Elapsed.TotalSeconds < 120, clock.Elapsed.ToString());
    }

    /// <summary>Measured by themselves: other tests at the same time would be measured, too.</summary>
    [Trait("Category", "Speed")]
    [Collection(nameof(SpeedTests))]
    public class Speed(Xunit.Abstractions.ITestOutputHelper output)
    {
        private void Took(string what, double most, Action act)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            act();
            output.WriteLine($"{what}: {clock.ElapsedMilliseconds} ms");
            Assert.True(clock.Elapsed.TotalSeconds < most, $"{what} took {clock.Elapsed}");
        }

        /// <summary>A list of 60 000 lines with eight columns, in every kind of file.</summary>
        [Fact]
        public void LongListsOpenSoon()
        {
            const int rows = 60_000;
            string Rows(Func<int, string> one) => string.Concat(Enumerable.Range(1, rows).Select(one));
            var ods = Ods(Content(Lap("<table:table-column table:number-columns-repeated=\"16384\"/>" + Rows(i => Row(Number(i.ToString(CultureInfo.InvariantCulture)), Text("Megnevezés " + (i % 500)), Number("12.5"), Number("3"), Worked($"of:=[.C{i}]*[.D{i}]", "37.5"), Text("Őr"), Number("0.25"), "<table:table-cell office:value-type=\"date\" office:date-value=\"2026-12-24\"/>")))));
            var xml = Encoding.UTF8.GetBytes(Xml(XmlSheet(Rows(i => $"<Row><Cell><Data ss:Type=\"Number\">{i}</Data></Cell><Cell><Data ss:Type=\"String\">Megnevezés {i % 500}</Data></Cell><Cell><Data ss:Type=\"Number\">12.5</Data></Cell><Cell><Data ss:Type=\"Number\">3</Data></Cell><Cell ss:Formula=\"=RC[-2]*RC[-1]\"><Data ss:Type=\"Number\">37.5</Data></Cell><Cell><Data ss:Type=\"String\">Őr</Data></Cell><Cell><Data ss:Type=\"Number\">0.25</Data></Cell><Cell><Data ss:Type=\"DateTime\">2026-12-24T00:00:00.000</Data></Cell></Row>"))));
            var page = Encoding.UTF8.GetBytes("<html><table>" + Rows(i => $"<tr><td>{i}</td><td>Megnevezés {i % 500}</td><td>12,50</td><td>3</td><td class=x align=right>37,50</td><td>Őr</td><td>25%</td><td>2026.12.24.</td></tr>\r\n") + "</table></html>");
            foreach (var (what, file) in new[] { ("ods", ods), ("xml", xml), ("page", page) })
            {
                Workbook? book = null;
                Took($"{what}, {file.Length / 1024} KB", 40, () => book = ForeignFile.Open(file, Hu, "lista").Book);
                Assert.Equal((rows, 37.5), (book!.Sheets[0].UsedArea.Rows, book.Sheets[0].ValueAt(rows - 1, 4).Number));
            }
        }

        [Fact]
        public void HostileOnesTakeNeitherTimeNorMemory()
        {
            string Many(int count, string text) => string.Concat(Enumerable.Repeat(text, count));
            byte[][] files =
            [
                Encoding.UTF8.GetBytes("<html>" + Many(60_000, "<table><tr hidden><td>")),
                Encoding.UTF8.GetBytes("<html><table><tr><td>1</td></tr>" + Many(200_000, "<tr hidden><td></td></tr>") + "</table>"),
                Encoding.UTF8.GetBytes("<html><table><tr>" + Many(100_000, "<b><i></b>") + "<td>1</table>"),
                Encoding.UTF8.GetBytes("<html><table><tr><td>" + Many(300_000, "<x:ExcelWorksheet>") + "1</table>"),
                Encoding.UTF8.GetBytes("<html><table>" + Many(300, "<tr style='mso-xlrowspan:9999'><td>x</td></tr>") + "</table>"),
                Encoding.UTF8.GetBytes("MIME-Version: 1.0\r\nContent-Type: multipart/related; boundary=\"-\"\r\n\r\n" + Many(200_000, "---")),
                Encoding.UTF8.GetBytes("MIME-Version: 1.0\r\nContent-Type: multipart/related; boundary=\"-\"\r\n\r\n" + Many(200_000, "---\r\n")),
                Encoding.UTF8.GetBytes(Xml(XmlSheet(Many(3000, "<Row ss:Span=\"1048575\" ss:Hidden=\"1\"/>")))),
                Encoding.UTF8.GetBytes(Xml(XmlSheet(Many(3000, "<Row><Cell ss:MergeDown=\"60000\" ss:MergeAcross=\"9\"/></Row>")))),
                Ods(Content(Lap(Many(20_000, "<table:table-row><table:table-cell table:number-columns-spanned=\"9999\" table:number-rows-spanned=\"99999\"/><table:table-cell office:value-type=\"float\" office:value=\"1\"/></table:table-row>")))),
                Ods(Content(Lap(Row(Text(Many(200_000, "<text:s text:c=\"30000\"/>")))))),
                Ods(Content(Lap("<table:table-row table:number-rows-repeated=\"3000\">" + Many(900, Worked("of:=" + Many(1000, "1+") + "1", "1")) + "</table:table-row>"))),
                Ods(Content(Lap(Row(Text("x", " table:style-name=\"s9999\""))), Many(1, string.Concat(Enumerable.Range(0, 10_000).Select(i => $"<style:style style:name=\"s{i}\" style:family=\"table-cell\" style:parent-style-name=\"s{i - 1}\"/>"))))),
                Ods(Content(Lap(string.Concat(Enumerable.Range(0, 30_000).Select(i => i % 2 == 0 ? Row(Text("x", " table:content-validation-name=\"v\"")) : Row(Text("y")))) ) + "<table:content-validations><table:content-validation table:name=\"v\" table:condition=\"of:cell-content()&gt;1\"/></table:content-validations>")),
            ];
            foreach (var (i, file) in files.Index())
            {
                Took($"file {i}", 30, () =>
                {
                    var before = GC.GetAllocatedBytesForCurrentThread();
                    try
                    {
                        ForeignFile.Open(file, Hu, "x");
                    }
                    catch (FileOpenException e)
                    {
                        output.WriteLine(e.Problem + ": " + e.Message);
                    }
                    output.WriteLine($"{(GC.GetAllocatedBytesForCurrentThread() - before) >> 20} MB");
                });
            }
        }
    }
}
