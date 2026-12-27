// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Xunit;

namespace Matrix.Tests;

/// <summary>Notes, links and pictures: what is read, written, moved, copied and taken away.</summary>
public class NoteTests
{
    private static readonly CultureInfo Hu = CultureInfo.GetCultureInfo("hu-HU");

    private static (Workbook Book, Editor Ed, Sheet S) Sample()
    {
        var book = XlsxReader.Read(FullSample.Build(), Hu);
        return (book, new Editor(book), book.FindSheet("Költségek")!);
    }

    private static CellPos At(string a) => new(Calc.At(a).Row, Calc.At(a).Col);

    private static string Part(byte[] file, string name) => Encoding.UTF8.GetString(OoxmlPackage.Read(file).Bytes(name) ?? []);

    /// <summary>Saves, has two others look at it, and reads it again.</summary>
    private static (byte[] File, Workbook Book) Saved(Workbook book)
    {
        var file = XlsxWriter.Write(book);
        PreservationTests.AssertValid(file);
        XlsxWriter.Verify(book, file);
        return (file, XlsxReader.Read(file, book.Culture));
    }

    private static void Refused(string key, Action action) => Assert.Equal(key, Assert.Throws<EditRefusedException>(action).Key);

    // ---- Notes ----

    [Fact]
    public void EveryKindOfNoteIsRead()
    {
        var (_, _, s) = Sample();
        Assert.Equal(2, s.Notes.Count);
        var plain = s.Notes.At(3, 0)!;
        Assert.Equal(("Minta", "Ez egy jegyzet", false, "", "Ez egy jegyzet"), (plain.Author, plain.Text, plain.IsThread, plain.Prefix, plain.Body));
        var talk = s.Notes.At(4, 1)!;
        Assert.True(talk is { IsThread: true, IsResolved: false });
        Assert.Equal([("Minta", "Kérdés"), ("Minta", "Válasz")], talk.Thread.Select(r => (r.Author, r.Text)));
        Assert.Equal(new DateTime(2026, 1, 3, 3, 4, 5), talk.Thread[1].Time);
        Assert.Equal("Minta: Kérdés\nMinta: Válasz", talk.AllText);
    }

    [Fact]
    public void ANoteInANewWorkbook()
    {
        var c = new Calc("hu-HU");
        c["A1"] = "x";
        c.Ed.SetNote(c.S, At("B2"), "Első sor\r\nmásodik <&> \"sor\"\n");
        c.Ed.SetNote(c.S, At("XFD1048576"), "a sarokban");
        c.Ed.SetNote(c.S, At("A1"), new string('a', 3000));
        var (file, book) = Saved(c.Book);
        var s = book.Sheets[0];
        Assert.Equal("Első sor\nmásodik <&> \"sor\"", s.Notes.At(1, 1)?.Text);
        Assert.Equal("a sarokban", s.Notes.At(A1.MaxRows - 1, A1.MaxCols - 1)?.Text);
        // The list is in the order of the cells, no name is given away, and every note has a box of its own.
        Assert.Equal(["A1", "B2", "XFD1048576"], s.Notes.All.Select(n => n.At.ToString()));
        Assert.Contains("<author></author>", Part(file, "xl/comments1.xml").Replace("<author />", "<author></author>"));
        Assert.Equal(3, Part(file, "xl/drawings/vmlDrawing1.vml").Split("ObjectType=\"Note\"").Length - 1);
        Assert.Equal(3, System.Text.RegularExpressions.Regex.Matches(Part(file, "xl/drawings/vmlDrawing1.vml"), "_x0000_s\\d+").Select(m => m.Value).Distinct().Count());
        // Taken away one by one, nothing is left of them.
        c.Ed.SetNote(c.S, At("B2"), "  ");
        c.Ed.DeleteNotes(c.S, [Area.Whole]);
        Assert.True(c.S.Notes.IsEmpty);
        (file, _) = Saved(c.Book);
        Assert.DoesNotContain(OoxmlPackage.Read(file).PartNames, n => n.Contains("comments") || n.Contains("vml"));
        Assert.DoesNotContain("legacyDrawing", Part(file, "xl/worksheets/sheet1.xml"));
        while (c.Book.History.CanUndo)
        {
            c.Book.History.Undo();
        }
        Assert.Null(c.S.Part);
        Saved(c.Book);
        while (c.Book.History.CanRedo)
        {
            c.Book.History.Redo();
        }
        Saved(c.Book);
    }

    [Fact]
    public void ChangingANoteLeavesTheRest()
    {
        var (book, ed, s) = Sample();
        // As Excel writes it: the name of the author in bold.
        var package = book.Package!.Clone();
        package.Set("xl/comments1.xml", Encoding.UTF8.GetBytes(Part(FullSample.Build(), "xl/comments1.xml").Replace("<r><t>Ez egy jegyzet</t></r>", "<r><rPr><b/><sz val=\"9\"/><rFont val=\"Tahoma\"/></rPr><t>Minta:</t></r><r><rPr><sz val=\"9\"/><rFont val=\"Tahoma\"/></rPr><t xml:space=\"preserve\">\nRégi szöveg</t></r>")));
        book.History.Run("test", () => book.SetPackage(package));
        var old = s.Notes.At(3, 0)!;
        Assert.Equal(("Minta:\n", "Régi szöveg"), (old.Prefix, old.Body));
        ed.SetNote(s, At("A4"), "Új szöveg");
        Assert.Equal("Minta:\nÚj szöveg", s.Notes.At(3, 0)!.Text);
        var (file, _) = Saved(book);
        var xml = Part(file, "xl/comments1.xml");
        Assert.Contains("<b/>", xml.Replace(" />", "/>"));
        Assert.Equal(2, xml.Split("<rPr>").Length - 1);
        Assert.Contains("Threaded comment", xml);
        Assert.Equal(Part(FullSample.Build(), "xl/drawings/vmlDrawing1.vml"), Part(file, "xl/drawings/vmlDrawing1.vml"));
        Assert.Equal(Part(FullSample.Build(), "xl/worksheets/sheet1.xml"), Part(file, "xl/worksheets/sheet1.xml"));
        // A conversation is only read, but can be taken away as a whole.
        Refused("refused.noteThread", () => ed.SetNote(s, At("B5"), "más"));
        ed.DeleteNotes(s, [Calc.Range("B5")]);
        (file, var again) = Saved(book);
        Assert.Equal("A4", again.FindSheet("Költségek")!.Notes.All.Single().At.ToString());
        Assert.False(OoxmlPackage.Read(file).Has("xl/threadedComments/threadedComment1.xml"));
        Assert.DoesNotContain("<x:Row>4</x:Row>", Part(file, "xl/drawings/vmlDrawing1.vml"));
        Refused("refused.noteLong", () => ed.SetNote(s, At("A4"), new string('x', 40_000)));
    }

    [Fact]
    public void NotesAndLinksGoWithTheirCells()
    {
        var (book, ed, s) = Sample();
        var data = book.FindSheet("Adatok")!;
        // Copied: a conversation gets identifiers of its own.
        ed.Paste(ed.Copy(s, Calc.Range("A4:B5")), data, Calc.Range("F1:F1"));
        Assert.Equal(["F1", "G2"], data.Notes.All.Select(n => n.At.ToString()));
        Assert.Equal(2, data.Notes.At(1, 6)!.Thread.Count);
        Assert.Equal(2, s.Notes.Count);
        var (file, _) = Saved(book);
        var ids = System.Text.RegularExpressions.Regex.Matches(Part(file, "xl/threadedComments/threadedComment1.xml") + Part(file, "xl/threadedComments/threadedComment2.xml"), " id=\"([^\"]+)\"").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal((4, 4), (ids.Count, ids.Distinct().Count()));
        // The boxes are counted from another number on every sheet.
        Assert.Contains("data=\"2\"", Part(file, "xl/drawings/vmlDrawing2.vml"));

        // Turned over, and more than once.
        ed.Paste(ed.Copy(s, Calc.Range("A4:B5")), data, Calc.Range("J1:M2"), PasteWhat.All, true);
        Assert.Equal(["J1", "L1", "K2", "M2"], data.Notes.All.Where(n => n.At.Col >= 9).Select(n => n.At.ToString()));
        ed.Paste(ed.Copy(s, Calc.Range("A4")), data, Calc.Range("P1"), PasteWhat.Values);
        Assert.Null(data.Notes.At(0, 15));
        // A cell without a note takes away the one it covers.
        ed.Paste(ed.Copy(data, Calc.Range("A1")), data, Calc.Range("F1"));
        Assert.Null(data.Notes.At(0, 5));

        // Cut: they leave their old cells, on the same sheet and on another one.
        ed.SetNote(s, At("F7"), "itt volt");
        ed.Paste(ed.Cut(s, Calc.Range("B9")), s, Calc.Range("F7"));
        Assert.Null(s.Notes.At(6, 5));
        Assert.Equal("https://example.com/", s.Links.At(6, 5)?.Address);
        Assert.Null(s.Links.At(8, 1));
        ed.Paste(ed.Cut(s, Calc.Range("F7")), data, Calc.Range("F7"));
        Assert.Equal("https://example.com/", data.Links.At(6, 5)?.Address);
        Assert.Null(s.Links.At(6, 5));
        Saved(book);

        // To another workbook a conversation goes as plain text, and a place in the old one is no link there.
        var other = new Calc("hu-HU");
        other.Ed.Paste(ed.Copy(s, Calc.Range("A4:B14")).For(other.Book), other.S, Calc.Range("A1"));
        Assert.Equal(["Ez egy jegyzet", "Minta: Kérdés\nMinta: Válasz"], other.S.Notes.All.Select(n => n.Text));
        Assert.True(other.S.Links.All.All(l => l.Address is not null));
        Saved(other.Book);
        while (book.History.CanUndo)
        {
            book.History.Undo();
        }
        Assert.Equal(Part(FullSample.Build(), "xl/comments1.xml"), Part(XlsxWriter.Write(book), "xl/comments1.xml"));
        Assert.False(OoxmlPackage.Read(XlsxWriter.Write(book)).Has("xl/comments2.xml"));
    }

    [Fact]
    public void SortingAndCopyingASheetTakeThemAlong()
    {
        var c = new Calc();
        c.Fill("A1", "c/a/b");
        c.Ed.SetNote(c.S, At("A1"), "of c");
        c.Ed.SetLink(c.S, At("A3"), LinkTarget.From("https://example.com/b")!);
        c.Ed.Sort(c.S, Calc.Range("A1:A3"), [new Matrix.Sheets.Editing.SortKey(0, false)], false);
        Assert.Equal("of c", c.S.Notes.At(2, 0)?.Text);
        Assert.Equal("https://example.com/b", c.S.Links.At(1, 0)?.Address);
        var (copy, incomplete) = c.Ed.DuplicateSheet(c.S);
        Assert.False(incomplete);
        Assert.Equal("of c", copy.Notes.At(2, 0)?.Text);
        Assert.Equal("https://example.com/b", copy.Links.At(1, 0)?.Address);
        c.Ed.SetNote(copy, At("A3"), "changed");
        Assert.Equal("of c", c.S.Notes.At(2, 0)?.Text);
        Saved(c.Book);
        // A sheet that was made and is gone again leaves nothing in the file.
        c.Ed.DeleteSheet(copy);
        var (file, _) = Saved(c.Book);
        Assert.Single(OoxmlPackage.Read(file).PartNames, n => n.StartsWith("xl/worksheets/sheet"));
        Assert.Single(OoxmlPackage.Read(file).PartNames, n => n.StartsWith("xl/comments"));

        var (book, ed, s) = Sample();
        var (second, left) = ed.DuplicateSheet(s);
        Assert.False(left);
        Assert.Equal(2, second.Notes.Count);
        Assert.Equal(6, second.Links.All.Count());
        Assert.Equal(Drawing.Of(s).Select(d => d.Name), Drawing.Of(second).Select(d => d.Name));
        Assert.Contains(Drawing.Of(second), d => d.Kind == DrawingKind.Chart);
        Assert.Equal(FullSample.Picture, Drawing.Of(second).First(d => d.Kind == DrawingKind.Picture).Image);
        Saved(book);
    }

    // ---- Links ----

    [Theory]
    [InlineData("https://example.com/a?b=1#c", "https://example.com/a?b=1#c", "example.com")]
    [InlineData("http://example.com", "http://example.com/", "example.com")]
    [InlineData("HTTPS://Example.com/Á", "https://example.com/%C3%81", "example.com")]
    [InlineData("mailto:a@example.com?subject=x%20y", "mailto:a@example.com?subject=x%20y", "a@example.com")]
    // Letters that only look like others are shown for what they are.
    [InlineData("https://еxample.com/", "https://еxample.com/", "xn--xample-2of.com")]
    [InlineData("javascript:alert(1)", null, null)]
    [InlineData(" javascript:alert(1)", null, null)]
    [InlineData("java\nscript:alert(1)", null, null)]
    [InlineData("vbscript:msgbox", null, null)]
    [InlineData("data:text/html,<b>x</b>", null, null)]
    [InlineData("file:///C:/Windows/System32/calc.exe", null, null)]
    [InlineData("file://server/share/x.exe", null, null)]
    [InlineData(@"\\server\share\x.exe", null, null)]
    [InlineData("//server/share/x.exe", null, null)]
    [InlineData(@"C:\Windows\System32\calc.exe", null, null)]
    [InlineData("calc.exe", null, null)]
    [InlineData("..\\masik.xlsx", null, null)]
    [InlineData("ms-settings:privacy", null, null)]
    [InlineData("ms-excel:ofe|u|https://example.com/x.xlsx", null, null)]
    [InlineData("search-ms:query=x", null, null)]
    [InlineData("shell:startup", null, null)]
    [InlineData("tel:123", null, null)]
    [InlineData("ftp://example.com/", null, null)]
    [InlineData("https:example.com", null, null)]
    [InlineData("https://", null, null)]
    [InlineData(@"https:\\example.com", null, null)]
    [InlineData("https://bank.example@other.example/", null, null)]
    [InlineData("https://example.com/\" --renderer=x", null, null)]
    [InlineData("https://example.com/a b", null, null)]
    [InlineData("mailto:", null, null)]
    [InlineData("mailto:a@example.com?attach=C:/x.txt", null, null)]
    [InlineData("mailto:x/../../a.exe", null, null)]
    [InlineData("", null, null)]
    [InlineData(null, null, null)]
    public void OnlyPagesAndLettersAreOpened(string? address, string? opened, string? host)
    {
        var t = LinkTarget.From(address);
        Assert.Equal((opened, host), (t is null ? null : new Uri(t.Address) == new Uri(opened ?? "about:blank") ? opened : t.Address, t?.Host));
    }

    [Theory]
    [InlineData("example.com", "https://example.com/")]
    [InlineData("www.example.com/a?b=1", "https://www.example.com/a?b=1")]
    [InlineData("example.com:8080/x", "https://example.com:8080/x")]
    [InlineData("nagyi@example.com", "mailto:nagyi@example.com")]
    [InlineData("http://example.com", "http://example.com/")]
    [InlineData("nagyi", null)]
    [InlineData("javascript:alert(1)", null)]
    [InlineData(@"C:\a.exe", null)]
    [InlineData(@"\\server\a.exe", null)]
    [InlineData("file:a.exe", null)]
    [InlineData("a@b@c.hu", null)]
    public void TypedAddressesAreCompleted(string typed, string? address) => Assert.Equal(address, LinkTarget.FromTyped(typed)?.Address);

    [Fact]
    public void LinksAreMadeAndTakenAway()
    {
        var c = new Calc("hu-HU");
        c["A1"] = "Honlap";
        c["A2"] = "=1+1";
        c.Ed.SetLink(c.S, At("A1"), LinkTarget.From("https://example.com/")!);
        c.Ed.SetLink(c.S, At("A2"), LinkTarget.From("https://example.com/")!);
        c.Ed.SetLink(c.S, At("A3"), LinkTarget.From("mailto:minta@example.com")!);
        c.Ed.SetLink(c.S, At("A4"), "b7", "lejjebb");
        Assert.Equal(["Honlap", "2", "minta@example.com", "lejjebb"], new[] { "A1", "A2", "A3", "A4" }.Select(a => c[a]));
        Assert.Equal("Munka1!B7", c.S.Links.At(3, 0)?.Place);
        var look = c.Book.Styles[c.S.StyleAt(0, 0)];
        Assert.Equal((Underline.Single, 0x0563C1), (look.Underline, look.Color?.Value));
        Refused("refused.linkPlace", () => c.Ed.SetLink(c.S, At("A5"), "Nincs!A1"));
        var (file, book) = Saved(c.Book);
        // The same address is written once.
        Assert.Equal(1, Part(file, "xl/worksheets/_rels/sheet1.xml.rels").Split("https://example.com/").Length - 1);
        Assert.Equal(c.S.Links.All, book.Sheets[0].Links.All);
        // Changed, the old address does not stay in the file.
        c.Ed.SetLink(c.S, At("A3"), LinkTarget.From("https://example.com/2")!, "másik");
        Assert.DoesNotContain("minta@example.com", Part(Saved(c.Book).File, "xl/worksheets/_rels/sheet1.xml.rels"));
        c.Ed.DeleteLinks(c.S, [Calc.Range("A1:A2")]);
        Assert.Equal("Honlap", c["A1"]);
        Assert.Equal((Underline.None, (Rgb?)null), (c.Book.Styles[c.S.StyleAt(0, 0)].Underline, c.Book.Styles[c.S.StyleAt(0, 0)].Color));
        // Emptying a cell takes its link, too; the note stays.
        c.Ed.SetNote(c.S, At("A3"), "marad");
        c.Ed.Clear(c.S, [Calc.Range("A3:A4")]);
        Assert.True(c.S.Links.IsEmpty);
        Assert.Equal("marad", c.S.Notes.At(2, 0)?.Text);
        Assert.DoesNotContain("example.com", Part(Saved(c.Book).File, "xl/worksheets/_rels/sheet1.xml.rels"));
    }

    [Fact]
    public void LinksOfTheSampleAndOfFormulas()
    {
        var (book, ed, s) = Sample();
        Assert.Equal(6, s.Links.All.Count());
        Assert.Equal(("Adatok!B2", "Az adatokhoz"), (s.Links.At(9, 0)!.Place, s.Links.At(9, 0)!.Tip));
        Assert.Equal((book.FindSheet("Adatok")!, Calc.Range("B2")), ed.FindPlace("Adatok!B2", s));
        // Everything dangerous in the file is there to be seen, but none of it can be opened.
        Assert.Equal(["A11", "A12", "A13"], s.Links.All.Where(l => l.Address is not null && LinkTarget.From(l.Address) is null).Select(l => A1.Range(l.Area)));
        var c = new Calc();
        c["A1"] = "example.com";
        c["B1"] = "=HYPERLINK(\"https://\"&A1,\"go\")";
        c["B2"] = "=HYPERLINK(\"#Sheet1!C3\")";
        c["B3"] = "=HYPERLINK(\"file:///c:/x.exe\",\"https://example.com\")";
        Assert.Equal("https://example.com", c.Ed.LinkAt(c.S, At("B1"))?.Address);
        Assert.Equal("Sheet1!C3", c.Ed.LinkAt(c.S, At("B2"))?.Place);
        Assert.Null(LinkTarget.From(c.Ed.LinkAt(c.S, At("B3"))!.Address));
        Assert.Null(c.Ed.LinkAt(c.S, At("A1")));
        c.Ed.DefineName("ide", c.S, Calc.Range("D4:D5"));
        Assert.Equal((c.S, Calc.Range("D4:D5")), c.Ed.FindPlace("ide", c.S));
        Assert.Null(c.Ed.FindPlace("semmi", c.S));
    }

    // ---- Pictures ----

    private static DrawingPlace Place(int row, int col, double width, double height) =>
        new(new CellPos(row, col), (9525, 19050), new CellPos(row + 5, col + 2), (0, 0), (col * 609600 + 9525, row * 190500 + 19050), (width * 9525, height * 9525));

    [Fact]
    public void PicturesAreLaidOnASheet()
    {
        var c = new Calc("hu-HU");
        Assert.Equal(0, c.Ed.AddPicture(c.S, FullSample.Picture, Place(2, 1, 128, 100), "egy piros négyzet"));
        Assert.Equal(1, c.Ed.AddPicture(c.S, FullSample.Picture, Place(4, 1, 128, 100)));
        var (_, book) = Saved(c.Book);
        var first = Drawing.Of(book.Sheets[0])[0];
        Assert.Equal((DrawingKind.Picture, "Kép 1", "egy piros négyzet", 2, 1, 7, 3), (first.Kind, first.Name, first.Description, first.From.Row, first.From.Col, first.To!.Value.Row, first.To.Value.Col));
        Assert.Equal((9525, 19050), first.FromOffset);
        Assert.Equal(FullSample.Picture, first.Image);
        Assert.Equal("Kép 2", Drawing.Of(book.Sheets[0])[1].Name);
        Refused("refused.pictureKind", () => c.Ed.AddPicture(c.S, "<svg/>"u8.ToArray(), Place(0, 0, 1, 1)));

        c.Ed.PlaceDrawing(c.S, Drawing.Of(c.S)[0], Place(10, 3, 300, 200), true);
        c.Ed.DescribeDrawing(c.S, Drawing.Of(c.S)[0], "nagyobb");
        var moved = Drawing.Of(Saved(c.Book).Book.Sheets[0])[0];
        Assert.Equal((10, 3, "nagyobb"), (moved.From.Row, moved.From.Col, moved.Description));
        // Rows put in above it carry it along with its size.
        c.Ed.InsertRows(c.S, 12, 2);
        Assert.Equal((10, 15), (Drawing.Of(c.S)[0].From.Row, Drawing.Of(c.S)[0].To!.Value.Row));
        c.Ed.InsertRows(c.S, 0, 3);
        Assert.Equal((13, 18), (Drawing.Of(c.S)[0].From.Row, Drawing.Of(c.S)[0].To!.Value.Row));

        c.Ed.DeleteDrawing(c.S, Drawing.Of(c.S)[0]);
        Assert.Equal("Kép 2", Drawing.Of(c.S).Single().Name);
        var (file, _) = Saved(c.Book);
        Assert.Single(OoxmlPackage.Read(file).PartNames, n => n.StartsWith("xl/media/"));
        c.Ed.DeleteDrawing(c.S, Drawing.Of(c.S)[0]);
        (file, _) = Saved(c.Book);
        Assert.DoesNotContain(OoxmlPackage.Read(file).PartNames, n => n.StartsWith("xl/media/") || n.StartsWith("xl/drawings/"));
        c.Book.History.Undo();
        c.Book.History.Undo();
        Assert.Equal(2, Drawing.Of(Saved(c.Book).Book.Sheets[0]).Count);
    }

    [Fact]
    public void PicturesOfAFileAreChangedAndNothingBesideThem()
    {
        var (book, ed, s) = Sample();
        ed.PlaceDrawing(s, Drawing.Of(s)[1], Place(30, 2, 50, 40), true);
        var (file, again) = Saved(book);
        var picture = Drawing.Of(again.FindSheet("Költségek")!)[1];
        Assert.Equal((30, 2, null, 476250, 381000), (picture.From.Row, picture.From.Col, picture.To, (int)picture.Size.X, (int)picture.Size.Y));
        Assert.Contains("Szövegdoboz", Part(file, "xl/drawings/drawing1.xml"));
        Assert.Equal(Part(FullSample.Build(), "xl/worksheets/sheet1.xml"), Part(file, "xl/worksheets/sheet1.xml"));
        ed.DeleteDrawing(s, Drawing.Of(s)[1]);
        (file, _) = Saved(book);
        Assert.False(OoxmlPackage.Read(file).Has("xl/media/image1.png"));
        Assert.True(OoxmlPackage.Read(file).Has("xl/charts/chart1.xml"));
        ed.AddPicture(s, FullSample.Picture, Place(1, 1, 5, 5));
        Assert.Equal(["Diagram 1", "Szövegdoboz 3", "Kép 4"], Drawing.Of(Saved(book).Book.FindSheet("Költségek")!).Select(d => d.Name));
        while (book.History.CanUndo)
        {
            book.History.Undo();
        }
        Assert.Equal(Part(FullSample.Build(), "xl/drawings/drawing1.xml"), Part(XlsxWriter.Write(book), "xl/drawings/drawing1.xml"));
    }

    [Fact]
    public void AChartIsMovedAndTakenAwayWithEverythingThatIsOnlyItsOwn()
    {
        var (book, ed, s) = Sample();
        var before = book.Package!.PartNames.Where(p => p.Contains("chart", StringComparison.OrdinalIgnoreCase)).ToList();
        var chart = Drawing.Of(s).First(d => d.Kind == DrawingKind.Chart);
        Assert.True(chart.CanChange);
        ed.PlaceDrawing(s, chart, new DrawingPlace(At("B30"), (0, 0), At("F40"), (9525, 9525), (1000, 2000), (900000, 800000)), true);
        var (moved, again) = Saved(book);
        Assert.Equal((At("B30"), At("F40")), Drawing.Of(again.FindSheet("Költségek")!).Where(d => d.Kind == DrawingKind.Chart).Select(d => (d.From, d.To!.Value)).First());
        Assert.All(before, p => Assert.True(OoxmlPackage.Read(moved).Has(p), p));

        ed.DeleteDrawing(s, Drawing.Of(s).First(d => d.Kind == DrawingKind.Chart));
        var (file, _) = Saved(book);
        var parts = OoxmlPackage.Read(file).PartNames.ToList();
        Assert.DoesNotContain(parts, p => p.StartsWith("xl/charts/", StringComparison.Ordinal) && !UsedElsewhere(p));
        Assert.Contains(parts, p => p.StartsWith("xl/media/", StringComparison.Ordinal));
        bool UsedElsewhere(string part) => OoxmlPackage.Read(file).Reachable().Contains(part);

        book.History.Undo();
        Assert.Contains(Drawing.Of(s), d => d.Kind == DrawingKind.Chart);
        Saved(book);
    }

    /// <summary>Measured by itself: other tests at the same time would be measured, too.</summary>
    [Trait("Category", "Speed")]
    [Collection(nameof(SpeedTests))]
    public class Speed
    {
        [Fact]
        public void ANotePastedOnThousandsOfCellsTakesNoTime()
        {
            var c = new Calc("hu-HU");
            c["A1"] = "x";
            c.Ed.SetNote(c.S, At("A1"), "mindenhová");
            var clock = System.Diagnostics.Stopwatch.StartNew();
            c.Ed.Paste(c.Ed.Copy(c.S, Area.Of(0, 0)), c.S, new Area(1, 0, 5000, 0));
            Assert.True(clock.ElapsedMilliseconds < 8000, $"{clock.ElapsedMilliseconds} ms");
            Assert.Equal(5001, c.S.Notes.Count);
            var (file, book) = Saved(c.Book);
            Assert.Equal("mindenhová", book.Sheets[0].Notes.At(5000, 0)?.Text);
            // Every box has a number of its own.
            var ids = System.Text.RegularExpressions.Regex.Matches(Part(file, "xl/drawings/vmlDrawing1.vml"), "_x0000_s\\d+").Select(m => m.Value).ToList();
            Assert.Equal((5001, 5001), (ids.Count, ids.Distinct().Count()));
        }
    }

    [Fact]
    public void AProtectedSheetKeepsItsNotesAndPictures()
    {
        var (book, ed, s) = Sample();
        book.History.Run("test", () => book.SetXml(s, "sheetProtection", new System.Xml.Linq.XElement(Sheet.Ns + "sheetProtection", new System.Xml.Linq.XAttribute("sheet", 1), new System.Xml.Linq.XAttribute("objects", 1))));
        Refused("refused.protected", () => ed.SetNote(s, At("A4"), "x"));
        Refused("refused.protected", () => ed.DeleteNotes(s, [Area.Whole]));
        Refused("refused.protected", () => ed.SetLink(s, At("A4"), LinkTarget.From("https://example.com/")!));
        Refused("refused.protected", () => ed.DeleteDrawing(s, Drawing.Of(s)[1]));
        Refused("refused.protected", () => ed.AddPicture(s, FullSample.Picture, Place(1, 1, 5, 5)));
    }

    [Fact]
    public void ADamagedNotePartIsOnlyKept()
    {
        var p = OoxmlPackage.Read(FullSample.Build());
        p.Set("xl/comments1.xml", "<comments"u8.ToArray());
        p.Set("xl/threadedComments/threadedComment1.xml", "???"u8.ToArray());
        var book = XlsxReader.Read(p.ToBytes(), Hu);
        Assert.True(book.Sheets[0].Notes.IsEmpty);
        Assert.Equal("<comments", Part(XlsxWriter.Write(book), "xl/comments1.xml"));
    }
}
