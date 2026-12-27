// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Xunit;

namespace Matrix.Tests;

/// <summary>How sheets are printed, as far as the file says it: settings, page breaks, headers and footers. The pages themselves are looked at in the window test.</summary>
public class PageTests
{
    private static readonly CultureInfo Hu = CultureInfo.GetCultureInfo("hu-HU");

    private static Workbook Again(Workbook book)
    {
        var file = XlsxWriter.Write(book);
        PreservationTests.AssertValid(file);
        XlsxWriter.Verify(book, file);
        return XlsxReader.Read(file, Hu);
    }

    private static string? Name(Workbook book, string name) => book.Names.FirstOrDefault(n => n.Name.Equals("_xlnm." + name, StringComparison.OrdinalIgnoreCase))?.Text;

    [Fact]
    public void EverySettingComesBackFromTheFile()
    {
        var c = new Calc("hu-HU").Fill("A1", "a/b/c");
        var page = new PageSettings
        {
            Paper = 11, Landscape = true, FitWidth = true, Wide = 2, FitHeight = true, Tall = 5, Left = 1, Right = 0.5, Top = 1.25, Bottom = 1.5, HeaderAt = 0.4, FooterAt = 0.6, GridLines = true, Headings = true, Center = true, CenterDown = true,
            Header = "&LBal & \"jobb\"&C&A", Footer = "&C&P / &N", OtherFirst = true, FirstHeader = "&CElső", FirstFooter = "&Rlent", OtherEven = true, EvenHeader = "&LPáros", EvenFooter = "&R&D", EndsScale = false, EndsAlign = false,
            TitleRows = (0, 1), TitleCols = (0, 2), Notes = NotesOnPaper.AtEnd, Errors = ErrorsOnPaper.Dash, Plain = true, FirstNumber = 7, OverThenDown = true,
        }.Print([Calc.Range("A1:B5"), Calc.Range("D10:E12")]);
        c.Ed.SetPage(c.S, page);
        Assert.Equal(page, PageSettings.Of(c.S));
        var again = Again(c.Book);
        Assert.Equal(page, PageSettings.Of(again.Sheets[0]));
        Assert.Equal("Munka1!$A$1:$B$5,Munka1!$D$10:$E$12", Name(again, "Print_Area"));
        Assert.Equal("Munka1!$A:$C,Munka1!$1:$2", Name(again, "Print_Titles"));
        Assert.Equal(["A1:B5", "D10:E12"], PageSettings.Of(again.Sheets[0]).AllAreas.Select(A1.Range));

        // And back to what is usual, without a trace.
        c.Ed.SetPage(c.S, new PageSettings());
        Assert.Equal(new PageSettings(), PageSettings.Of(Again(c.Book).Sheets[0]));
        Assert.Null(c.S.Element("headerFooter"));
        Assert.Null(Name(c.Book, "Print_Area"));
        c.Book.History.Undo();
        Assert.Equal(page, PageSettings.Of(c.S));
    }

    [Fact]
    public void ZerosInTheFileMeanWhatIsUsual()
    {
        // Excel writes them when it had no printer to ask.
        var c = new Calc();
        c.Book.History.Run("undo.page", () => c.Book.SetXml(c.S, "pageSetup", XElement.Parse("<pageSetup xmlns='http://schemas.openxmlformats.org/spreadsheetml/2006/main' paperSize='0' scale='0' orientation='portrait' usePrinterDefaults='0' copies='0'/>")), null);
        c.Book.History.Run("undo.page", () => c.Book.SetXml(c.S, "pageMargins", XElement.Parse("<pageMargins xmlns='http://schemas.openxmlformats.org/spreadsheetml/2006/main' left='-3' right='900' top='1' bottom='NaN' header='0.3' footer='0.3'/>")), null);
        var page = PageSettings.Of(c.S);
        Assert.Equal((9, 100, 0.7, 0.7, 1.0, 0.75), (page.Paper, page.Scale, page.Left, page.Right, page.Top, page.Bottom));
    }

    [Fact]
    public void OneChangeForSeveralSheetsIsOneStep()
    {
        var c = new Calc();
        var second = c.Ed.AddSheet(1);
        c.Ed.SetPage(second, PageSettings.Of(second) with { Landscape = true });
        var before = c.Book.History.Position;
        c.Ed.SetPages([.. c.Book.Sheets.Select(s => (s, PageSettings.Of(s) with { Paper = 8 }))]);
        Assert.Equal(before + 1, c.Book.History.Position);
        Assert.All(c.Book.Sheets, s => Assert.Equal(8, PageSettings.Of(s).Paper));
        Assert.True(PageSettings.Of(second).Landscape);
        c.Book.History.Undo();
        Assert.All(c.Book.Sheets, s => Assert.Equal(9, PageSettings.Of(s).Paper));
    }

    // ---- Page breaks ----

    private static string Breaks(Sheet s) => PageBreaks.Of(s) is var b ? string.Join(",", b.Rows) + "|" + string.Join(",", b.Cols) : "";

    [Fact]
    public void PageBreaksAreSetMovedAndTakenAway()
    {
        var c = new Calc().Fill("A1", "a/b/c");
        c["A60"] = "x";
        c.Ed.BreakPage(c.S, Calc.Range("B20"), true, true);
        c.Ed.BreakPage(c.S, Calc.Range("A10:XFD10"), true, true);
        c.Ed.BreakPage(c.S, Calc.Range("D1"), false, true);
        c.Ed.BreakPage(c.S, Calc.Range("C20"), true, true);
        Assert.Equal("9,19|3", Breaks(c.S));
        Assert.Equal(("2", "2"), ((string?)c.S.Element("rowBreaks")!.Attribute("count"), (string?)c.S.Element("rowBreaks")!.Attribute("manualBreakCount")));
        Assert.Equal("9,19|3", Breaks(Again(c.Book).Sheets[0]));

        c.Ed.InsertRows(c.S, 4, 3);
        Assert.Equal("12,22|3", Breaks(c.S));
        c.Ed.DeleteCols(c.S, 0, 1);
        Assert.Equal("12,22|2", Breaks(c.S));
        c.Ed.BreakPage(c.S, Calc.Range("A10:A15"), true, false);
        Assert.Equal("22|2", Breaks(c.S));
        c.Ed.ClearBreaks(c.S);
        Assert.Equal("|", Breaks(c.S));
        Assert.Null(c.S.Element("rowBreaks"));
        c.Book.History.Undo();
        Assert.Equal("22|2", Breaks(c.S));
    }

    [Fact]
    public void NoBreakBeforeTheFirstRowAndNotTooMany()
    {
        var c = new Calc();
        Assert.Equal("refused.breakFirstRow", Assert.Throws<EditRefusedException>(() => c.Ed.BreakPage(c.S, Calc.Range("A1"), true, true)).Key);
        Assert.Equal("refused.breakFirstCol", Assert.Throws<EditRefusedException>(() => c.Ed.BreakPage(c.S, Calc.Range("A5"), false, true)).Key);
        for (var r = 1; r <= Editor.MaxBreaks; r++)
        {
            c.Ed.BreakPage(c.S, Area.Of(r, 0), true, true);
        }
        Assert.Equal("refused.breaksMany", Assert.Throws<EditRefusedException>(() => c.Ed.BreakPage(c.S, Area.Of(5000, 0), true, true)).Key);
        PreservationTests.AssertValid(XlsxWriter.Write(c.Book));
        // The rows above a break are gone: then there is nothing left to break off.
        c = new Calc();
        c.Ed.BreakPage(c.S, Area.Of(2, 0), true, true);
        c.Ed.BreakPage(c.S, Area.Of(7, 0), true, true);
        c.Ed.DeleteRows(c.S, 0, 2);
        Assert.Equal([5], PageBreaks.Of(c.S).Rows);
        PreservationTests.AssertValid(XlsxWriter.Write(c.Book));
    }

    [Fact]
    public void BreaksOfAnotherProgramKeepWhatTheySay()
    {
        var c = new Calc();
        c.Book.History.Run("undo.page", () => c.Book.SetXml(c.S, "rowBreaks", XElement.Parse("<rowBreaks xmlns='http://schemas.openxmlformats.org/spreadsheetml/2006/main' count='2' manualBreakCount='1'><brk id='12' min='2' max='5' pt='1'/><brk id='7' max='16383' man='1'/><brk id='x'/><brk id='99999999999'/></rowBreaks>")), null);
        Assert.Equal("7,12|", Breaks(c.S));
        c.Ed.BreakPage(c.S, Calc.Range("A30"), true, true);
        Assert.Equal("7,12,29|", Breaks(c.S));
        var kept = c.S.Element("rowBreaks")!.Elements().Single(e => (string?)e.Attribute("id") == "12");
        Assert.Equal(("2", "5", "1"), ((string?)kept.Attribute("min"), (string?)kept.Attribute("max"), (string?)kept.Attribute("pt")));
        Assert.Equal("2", (string?)c.S.Element("rowBreaks")!.Attribute("manualBreakCount"));
    }

    // ---- Several areas in one name ----

    [Fact]
    public void SeveralAreasFollowTheCells()
    {
        var c = new Calc().Fill("A1", "a/b/c");
        c.Ed.SetPage(c.S, new PageSettings { TitleRows = (0, 0), TitleCols = (0, 0) }.Print([Calc.Range("A1:B5"), Calc.Range("D10:E12"), Calc.Range("H1:I3")]));
        c.Ed.InsertRows(c.S, 6, 2);
        Assert.Equal("Sheet1!$A$1:$B$5,Sheet1!$D$12:$E$14,Sheet1!$H$1:$I$3", Name(c.Book, "Print_Area"));
        c.Ed.InsertCols(c.S, 0, 1);
        Assert.Equal("Sheet1!$B:$B,Sheet1!$1:$1", Name(c.Book, "Print_Titles"));
        c.Ed.RenameSheet(c.S, "Más lap");
        Assert.Equal("'Más lap'!$B$1:$C$5,'Más lap'!$E$12:$F$14,'Más lap'!$I$1:$J$3", Name(c.Book, "Print_Area"));
        // One of them is deleted, the others stay.
        c.Ed.DeleteRows(c.S, 11, 3);
        Assert.Equal("'Más lap'!$B$1:$C$5,'Más lap'!$I$1:$J$3", Name(c.Book, "Print_Area"));
        Assert.Equal(["B1:C5", "I1:J3"], PageSettings.Of(Again(c.Book).Sheets[0]).AllAreas.Select(A1.Range));
    }

    // ---- Headers and footers ----

    [Theory]
    [InlineData("&LBal&CKözép&RJobb", "Bal|Közép|Jobb")]
    [InlineData("csak közép", "|csak közép|")]
    [InlineData("&C&\"Arial,Bold\"&14&A && társa&R&P/&N", "|[Lap] & társa|[Oldal]/[Mind]")]
    [InlineData("&C&P+3 x &N-1 &KFF0000piros&K04+040 téma", "|[Oldal+3] x [Mind-1] piros téma|")]
    [InlineData("&L&D &T&C&F&R&Z&G", "[Nap] [Óra]|[Fájl]|[Mappa][Kép]")]
    [InlineData("&C&\"Times, &B Font,Regular\"szöveg", "|szöveg|")]
    [InlineData("&L&C&R", "||")]
    [InlineData("&", "|&|")]
    [InlineData("&C&K12", "|12|")]
    public void HeadersAreSaidInWords(string code, string said) => Assert.Equal(said, string.Join('|', HeaderCode.Split(code).Select(p => HeaderCode.Say(HeaderCode.Read(p), NameOf))));

    private static string NameOf(HeaderField f) => f switch { HeaderField.Page => "Oldal", HeaderField.Pages => "Mind", HeaderField.Date => "Nap", HeaderField.Time => "Óra", HeaderField.Sheet => "Lap", HeaderField.File => "Fájl", HeaderField.Folder => "Mappa", HeaderField.Picture => "Kép", _ => "?" };

    [Theory]
    [InlineData("[Oldal] / [Mind]", "&P / &N")]
    [InlineData("[ oldal + 3 ]", "&P+3")]
    [InlineData("Kis & Nagy [Kft.]", "Kis && Nagy [Kft.]")]
    [InlineData("[Oldal]+3", "&P&\"-,Regular\"+3")]
    [InlineData("[", "[")]
    [InlineData("[Lap][Lap", "&A[Lap")]
    [InlineData("[Oldal+]", "[Oldal+]")]
    public void WhatIsWrittenBecomesSigns(string text, string code)
    {
        var made = HeaderCode.Write(HeaderCode.Understand(text, NameOf, HeaderLook.Usual));
        Assert.Equal(code, made);
        // What it says stays the same (the brackets are written in one way).
        Assert.Equal(text.Replace(" ", "").ToLowerInvariant(), HeaderCode.Say(HeaderCode.Read(made), NameOf).Replace(" ", "").ToLowerInvariant());
    }

    [Fact]
    public void DigitsAreNotTakenForASize()
    {
        var look = new HeaderLook(Size: 14);
        var code = HeaderCode.Write(HeaderCode.Understand("25 darab", NameOf, look));
        Assert.Equal("&14&\"-,Regular\"25 darab", code);
        Assert.Equal("25 darab", HeaderCode.Say(HeaderCode.Read(code), NameOf));
        Assert.Equal(14, HeaderCode.LookOf(HeaderCode.Read(code)).Size);
        Assert.Equal("&C&14&\"-,Bold\"&P / &N&R&14&\"-,Bold\"x", HeaderCode.Dress("&C&P / &N&Rx", l => l with { Size = 14, Bold = true }));
    }

    /// <summary>Any signs in any order: what is read can be written, and says the same again.</summary>
    [Fact]
    public void AnyHeaderSurvives()
    {
        var random = new Random(2801);
        string[] bits = ["&L", "&C", "&R", "&P", "&N", "&D", "&T", "&A", "&F", "&Z", "&G", "&B", "&I", "&U", "&E", "&S", "&X", "&Y", "&K", "&K00FF00", "&K05-249", "&\"", "&\"Arial,Bold Italic\"", "&\"-,Regular\"", "&8", "&14", "&999", "&&", "&", "+3", "-1", "12", " ", "szó", "[", "]", "\"", ",", "\n", "ő&"];
        for (var i = 0; i < 20_000; i++)
        {
            var code = string.Concat(Enumerable.Range(0, random.Next(1, 12)).Select(_ => bits[random.Next(bits.Length)]));
            var parts = HeaderCode.Split(code).Select(HeaderCode.Read).ToList();
            var again = HeaderCode.Split(HeaderCode.Join([.. parts.Select(HeaderCode.Write)])).Select(HeaderCode.Read).ToList();
            static string Flat(IReadOnlyList<HeaderPiece> p) => string.Concat(p.Select(x => $"{x.Field}{x.Add}{x.Text}\u0001{x.Look}\u0002"));
            // Pieces of the same look may have been put together.
            static string Letters(IReadOnlyList<HeaderPiece> p) => string.Concat(p.SelectMany(x => x.Field == HeaderField.Text ? x.Text.Select(ch => $"{ch}{x.Look with { Font = x.Look.Font ?? "" }}") : [$"{x.Field}{x.Add}{x.Look with { Font = x.Look.Font ?? "" }}"]));
            for (var k = 0; k < 3; k++)
            {
                Assert.True(Letters(parts[k]) == Letters(again[k]), $"{code} [{k}]: {Flat(parts[k])} >>> {Flat(again[k])}");
            }
        }
    }

    // ---- Notes and pictures that only paper needs ----

    [Fact]
    public void NotesThatAreAlwaysShownAreFound()
    {
        var c = new Calc();
        c.Ed.SetNote(c.S, new CellPos(1, 1), "rejtett");
        c.Ed.SetNote(c.S, new CellPos(8, 2), "látszik");
        Assert.Empty(PaperParts.NotesOf(c.S));
        var package = c.Book.Package!.Clone();
        var part = package.PartNames.Single(p => p.EndsWith(".vml", StringComparison.OrdinalIgnoreCase));
        var vml = System.Text.Encoding.UTF8.GetString(package.Bytes(part)!);
        var at = vml.IndexOf("<x:Row>8</x:Row>", StringComparison.Ordinal);
        package.Set(part, System.Text.Encoding.UTF8.GetBytes(vml.Insert(at, "<x:Visible/>")));
        c.Book.History.Run("undo.page", () => c.Book.SetPackage(package), null);
        var shown = Assert.Single(PaperParts.NotesOf(c.S));
        Assert.Equal("látszik", shown.Note.Text);
        Assert.True(shown.To.Row > shown.From.Row && shown.To.Col > shown.From.Col);
    }

    [Fact]
    public void PicturesOfTheHeaderAreFound()
    {
        var c = new Calc();
        c["A1"] = "x";
        var book = XlsxReader.Read(XlsxWriter.Write(c.Book), Hu);
        var package = book.Package!.Clone();
        var home = book.Sheets[0].Part!;
        package.SetDefaultType("vml", "application/vnd.openxmlformats-officedocument.vmlDrawing");
        package.Set("xl/media/logo.png", [1, 2, 3], "image/png");
        package.Set("xl/drawings/vmlDrawing9.vml", System.Text.Encoding.UTF8.GetBytes("<xml xmlns:v=\"urn:schemas-microsoft-com:vml\" xmlns:o=\"urn:schemas-microsoft-com:office:office\"><v:shapetype id=\"_x0000_t75\"></v:shapetype><v:shape id=\"LH\" type=\"#_x0000_t75\" style='position:absolute;margin-left:0;width:1.5in;height:36pt;z-index:1'><v:imagedata o:relid=\"rId1\" o:title=\"logo\"/></v:shape><v:shape id=\"CFFIRST\" style='width:0;height:36pt'><v:imagedata o:relid=\"rId1\"/></v:shape><v:shape id=\"RF\" style='width:9pt;height:9pt'><v:imagedata o:relid=\"rId7\"/></v:shape></xml>"));
        package.AddRel("xl/drawings/vmlDrawing9.vml", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/image", "xl/media/logo.png");
        var id = package.AddRel(home, "http://schemas.openxmlformats.org/officeDocument/2006/relationships/vmlDrawing", "xl/drawings/vmlDrawing9.vml");
        book.History.Run("undo.page", () => book.SetPackage(package), null);
        book.History.Run("undo.page", () => book.SetXml(book.Sheets[0], "legacyDrawingHF", new XElement(Sheet.Ns + "legacyDrawingHF", new XAttribute(Sheet.RelNs + "id", id))), null);
        var picture = Assert.Single(PaperParts.PicturesOf(book.Sheets[0]));
        Assert.Equal(("LH", 108.0, 36.0, 3), (picture.Key, picture.Value.Width, picture.Value.Height, picture.Value.Image.Length));
    }

    /// <summary>What a damaged file may say in these places does no harm.</summary>
    [Fact]
    public void DamagedDrawingsDoNoHarm()
    {
        var c = new Calc();
        c.Ed.SetNote(c.S, new CellPos(3, 3), "szöveg");
        var package = c.Book.Package!;
        var part = package.PartNames.Single(p => p.EndsWith(".vml", StringComparison.OrdinalIgnoreCase));
        var good = System.Text.Encoding.UTF8.GetString(package.Bytes(part)!).Replace("<x:AutoFill>", "<x:Visible/><x:AutoFill>");
        var random = new Random(2802);
        for (var i = 0; i < 400; i++)
        {
            var bad = new System.Text.StringBuilder(good);
            for (var k = random.Next(1, 6); k > 0; k--)
            {
                bad[random.Next(bad.Length)] = "<>\"0123456789,-;: x"[random.Next(18)];
            }
            var copy = package.Clone();
            copy.Set(part, System.Text.Encoding.UTF8.GetBytes(bad.ToString()));
            c.Book.History.Run("undo.page", () => c.Book.SetPackage(copy), null);
            foreach (var n in PaperParts.NotesOf(c.S))
            {
                Assert.True(n.From.Row < A1.MaxRows && n.To.Row < A1.MaxRows && n.From.Col < A1.MaxCols && n.To.Col < A1.MaxCols);
            }
        }
    }

    // ---- The width of columns that say nothing ----

    [Theory]
    [InlineData(null, null, 9.140625)]
    [InlineData("10", null, 11.42578125)]
    [InlineData("10", "12.5", 12.5)]
    public void AColumnThatSaysNothingIsAsWideAsInExcel(string? digits, string? width, double expected)
    {
        var c = new Calc();
        var f = new XElement(c.S.Element("sheetFormatPr")!);
        f.SetAttributeValue("baseColWidth", digits);
        f.SetAttributeValue("defaultColWidth", width);
        c.Book.History.Run("undo.page", () => c.Book.SetXml(c.S, "sheetFormatPr", f), null);
        Assert.Equal(expected, c.S.DefaultColWidth);
    }
}
