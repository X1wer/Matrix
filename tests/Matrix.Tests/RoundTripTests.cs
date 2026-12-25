// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using Matrix.Common.Files;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;
using Xunit;
using SortKey = Matrix.Sheets.Editing.SortKey;

namespace Matrix.Tests;

public class RoundTripTests
{
    private static readonly CultureInfo Hu = CultureInfo.GetCultureInfo("hu-HU");

    [Fact]
    public void ANewWorkbookIsAValidFile()
    {
        var c = new Calc("hu-HU").Fill("A1", "Név|Ár|Dátum|Arány/alma|1500 Ft|2026.12.22|50%/körte|2000 Ft|2026.12.23|12,5%");
        c["A5"] = "=SZUM(B2:B3)";
        c["B5"] = "=SORBA.RENDEZ(B2:B3)";
        c["C5"] = "=XKERES(\"alma\";A2:A3;B2:B3)";
        c["D5"] = "több\nsor";
        c["E1"] = "  szóközök  ";
        c["E2"] = "'=nem képlet";
        c["E3"] = "furcsa _x0041_ és " + (char)7;
        c["E4"] = "igaz";
        c["E5"] = "=1/0";
        c["E6"] = "#HIÁNYZIK";
        c["E7"] = "=E7";
        c["E8"] = "=\"  a \"";
        c["E9"] = "0,1";
        c["E10"] = "=1/3";
        var s = c.S;
        c.Ed.SetStyle(s, [Calc.Range("A1:D1")], new StyleChange { Bold = true, Italic = true, Underline = Underline.Single, Strike = true, Color = 0xFF0000, Fill = 0xFFFF00, FontName = "Arial", FontSize = 20, HAlign = HAlign.Center, VAlign = VAlign.Center, Wrap = true, Rotation = 45, Indent = 1 });
        c.Ed.SetStyle(s, [Calc.Range("G:G")], new StyleChange { Fill = 0x00FF00 });
        c.Ed.SetStyle(s, [Calc.Range("20:20")], new StyleChange { Bold = true });
        c.Ed.SetBorders(s, [Calc.Range("A1:D3")], BorderKind.All, LineStyle.Thin, new Rgb(0x123456));
        c.Ed.SetBorders(s, [Calc.Range("A1:D3")], BorderKind.ThickOutline);
        c.Ed.Merge(s, Calc.Range("A8:C9"), true);
        c.Ed.SetWidth(s, 0, 1, 25);
        c.Ed.SetHeight(s, 0, 0, 40);
        c.Ed.HideCols(s, 7, 8, true);
        c.Ed.Freeze(s, 1, 1);
        c.Ed.ShowGridLines(s, false);
        c.Ed.ToggleFilter(s, Calc.Range("A1:D3"));
        c.Ed.SetFilter(s, Calc.Range("A1:D3"), null, 0, new FilterChoice { Values = ["alma"] });
        c.Ed.DefineName("árak", s, Calc.Range("B2:B3"));
        c.Ed.SetTabColor(s, new Rgb(0x00B0F0));
        c.Ed.SetPage(s, new PageSettings { Landscape = true, FitWidth = true, GridLines = true, Center = true, Footer = "&C&P / &N", PrintArea = Calc.Range("A1:E10"), TitleRows = (0, 0) });
        var second = c.Ed.AddSheet(1, "Második & \"lap\"");
        c.Ed.SetInput(second, 0, 0, "=Munka1!B2*2");
        c.Ed.SetSheetHidden(c.Ed.AddSheet(2), true);
        var file = XlsxWriter.Write(c.Book, XlsxKind.Workbook, second);
        PreservationTests.AssertValid(file);
        XlsxWriter.Verify(c.Book, file);

        var again = XlsxReader.Read(file, Hu);
        var t = again.Sheets[0];
        foreach (var (r, col, cell) in s.Cells.In(Area.Whole))
        {
            if (cell.Value.IsError && cell.Value.Error == ErrorCode.Circular)
            {
                continue;
            }
            Assert.Equal(cell.Value, t.ValueAt(r, col));
            Assert.Equal(c.Book.Styles[cell.Style], again.Styles[t.StyleAt(r, col)]);
        }
        Assert.Equal(PageSettings.Of(s), PageSettings.Of(t));
        Assert.Equal(("2000", "1500"), (Calc.Text(s.ValueAt(5, 1)), Calc.Text(t.ValueAt(4, 1))));
        Assert.Equal((1, 1, false), (t.FrozenRows, t.FrozenCols, t.ShowGridLines));
        Assert.True(t.Cells.Props(2).Hidden && t.ColumnAt(8)!.Hidden);
        Assert.Equal(25, t.ColumnAt(1)!.Width);
        Assert.Equal(0x00FF00, again.Styles[t.StyleAt(500, 6)].Fill!.Value.Value);
        Assert.Equal(SheetState.Hidden, again.Sheets[2].State);
        Assert.Equal("Munka1!$B$2:$B$3", again.FindName("árak", null)!.Text);
        // Saving what was read gives a file that says the same.
        XlsxWriter.Verify(again, XlsxWriter.Write(again));
    }

    /// <summary>Excel itself marks a formula without room for its results like this.</summary>
    [Fact]
    public void AFormulaWithoutRoomIsMarkedAsExcelMarksIt()
    {
        var c = new Calc("hu-HU").Fill("B2", "a/b/a");
        c["B1"] = "=EGYEDI(B2:B4)";
        c["D1"] = "=EGYEDI(B2:B4)";
        var book = c.Book;
        string Written() => Encoding.UTF8.GetString(Common.Ooxml.OoxmlPackage.Read(XlsxWriter.Write(book)).Bytes("xl/worksheets/sheet1.xml")!);
        Assert.Contains("<f t=\"array\" ref=\"B1\" aca=\"1\" ca=\"1\">_xlfn.UNIQUE(B2:B4)</f><v>#VALUE!</v>", Written());
        Assert.Contains("<f t=\"array\" ref=\"D1:D2\">_xlfn.UNIQUE(B2:B4)</f>", Written());
        // The marks of a file are not written twice.
        book = XlsxReader.Read(XlsxWriter.Write(book), Hu);
        new Editor(book).SetInput(book.Sheets[0], 8, 8, "1");
        Assert.Contains("<f t=\"array\" ref=\"B1\" aca=\"1\" ca=\"1\">", Written());
        PreservationTests.AssertValid(XlsxWriter.Write(book));
    }

    /// <summary>Other programs may list the cells of an array formula without what they show; such a file can be saved all the same.</summary>
    [Theory]
    [InlineData("<v>1</v>")]
    [InlineData("")]
    public void ResultsLeftOutOfAFileAreNoDifference(string first)
    {
        var c = new Calc("hu-HU").Fill("C1", "1|2|3");
        var file = Common.Ooxml.OoxmlPackage.Read(XlsxWriter.Write(c.Book));
        var xml = Encoding.UTF8.GetString(file.Bytes("xl/worksheets/sheet1.xml")!);
        var changed = xml.Replace("<c r=\"C1\"", "<c r=\"A1\"><f t=\"array\" ref=\"A1:A3\">TRANSPOSE(C1:E1)</f>" + first + "</c><c r=\"C1\"").Replace("</sheetData>", "<row r=\"2\"><c r=\"A2\"/></row><row r=\"3\"><c r=\"A3\"/></row></sheetData>");
        Assert.NotEqual(xml, changed);
        file.Set("xl/worksheets/sheet1.xml", Encoding.UTF8.GetBytes(changed));
        var book = XlsxReader.Read(file.ToBytes(), Hu);
        XlsxWriter.Verify(book, XlsxWriter.Write(book));
        new Editor(book).SetInput(book.Sheets[0], 0, 3, "7");
        Assert.Equal(7, book.Sheets[0].ValueAt(1, 0).Number);
        var written = XlsxWriter.Write(book);
        XlsxWriter.Verify(book, written);
        Assert.Equal(7, XlsxReader.Read(written, Hu).Sheets[0].ValueAt(1, 0).Number);
    }

    [Fact]
    public void DeletedTextsDoNotStayInTheFile()
    {
        var c = new Calc();
        c["A1"] = "secret";
        c["A2"] = "public";
        var book = XlsxReader.Read(XlsxWriter.Write(c.Book), Hu);
        var ed = new Editor(book);
        ed.Clear(book.Sheets[0], [Calc.Range("A1")]);
        var file = Matrix.Common.Ooxml.OoxmlPackage.Read(XlsxWriter.Write(book));
        Assert.DoesNotContain(file.PartNames, p => Encoding.UTF8.GetString(file.Bytes(p)!).Contains("secret"));
        Assert.Equal("public", XlsxReader.Read(file.ToBytes(), Hu).Sheets[0].ValueAt(1, 0).Text);
    }

    [Fact]
    public void CsvInAndOut()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var text = "Név;Ár;Kód\r\n\"Kiss; Péter\";1 234,5;007\r\n\"két\nsor\";2026.12.22;+36201234567\r\n=1+1;;\"a \"\"b\"\"\"\r\n";
        foreach (var encoding in new Encoding[] { new UTF8Encoding(true), new UTF8Encoding(false), Encoding.Unicode, Encoding.GetEncoding(1250) })
        {
            var book = Csv.Read([.. encoding.GetPreamble(), .. encoding.GetBytes(text)], Hu, "Munka1");
            var s = book.Sheets[0];
            Assert.Equal("Név", s.ValueAt(0, 0).Text);
            Assert.Equal("Kiss; Péter", s.ValueAt(1, 0).Text);
            Assert.Equal(1234.5, s.ValueAt(1, 1).Number);
            Assert.Equal("007", s.ValueAt(1, 2).Text);
            Assert.Equal("két\nsor", s.ValueAt(2, 0).Text);
            Assert.Equal(46378, s.ValueAt(2, 1).Number);
            Assert.Equal("+36201234567", s.ValueAt(2, 2).Text);
            Assert.Equal("=1+1", s.ValueAt(3, 0).Text);
            Assert.Equal("a \"b\"", s.ValueAt(3, 2).Text);
            var again = Csv.Read(Csv.Write(book, s, ';'), Hu, "Munka1").Sheets[0];
            foreach (var (r, c, cell) in s.Cells.In(Area.Whole))
            {
                Assert.Equal(cell.Value, again.ValueAt(r, c));
            }
        }
        Assert.Equal(',', Csv.Guess("a,b,c\n1,2,3\n", Hu));
        Assert.Equal('\t', Csv.Guess("a\tb\n1\t2\n", Hu));
        Assert.Equal(2.5, Csv.Read("a,b\n1,2.5\n"u8.ToArray(), CultureInfo.GetCultureInfo("en-US"), "S").Sheets[0].ValueAt(1, 1).Number);
    }

    /// <summary>A few by default; MATRIX_SEEDS=100-160 tries others.</summary>
    public static IEnumerable<object[]> Seeds()
    {
        var range = (Environment.GetEnvironmentVariable("MATRIX_SEEDS") ?? "1-6").Split('-').Select(int.Parse).ToArray();
        return Enumerable.Range(range[0], range[1] - range[0] + 1).Select(i => new object[] { i });
    }

    /// <summary>Random edits: each must be undone completely, and working out only what changed must give the same as working out everything.</summary>
    [Theory]
    [MemberData(nameof(Seeds))]
    public void RandomEditsKeepTheWorkbookWhole(int seed)
    {
        var random = new Random(seed);
        var c = new Calc();
        var second = c.Ed.AddSheet(1, "Data");
        string[] formulas = ["=A1+B2", "=SUM(A1:C4)", "=SUM(A:A)", "=Data!B2*2", "=IF(B1>5,C1,\"x\")", "=COUNTIF(A1:D9,\">3\")", "=SEQUENCE(2,2)", "=$B$3&\"a\"", "=INDEX(A1:D9,2,2)", "=SUM(2:3)", "=SORT(B1:B4)", "=OFFSET(A1,1,1)", "=AVERAGE(Data!A1:C3)"];
        string State() => Calc.State(c.Book);
        Area Any()
        {
            int r = random.Next(9), k = random.Next(5);
            return new Area(r, k, r + random.Next(3), k + random.Next(3));
        }
        var last = "";
        void Same(string expected, string what)
        {
            var now = State();
            if (now != expected)
            {
                static string[] Parts(string x) => x.Split(['\n', ';'], StringSplitOptions.None);
                Assert.Fail($"{what} after {last}:\n- {string.Join("\n- ", Parts(expected).Except(Parts(now)).Take(8))}\n+ {string.Join("\n+ ", Parts(now).Except(Parts(expected)).Take(8))}\nformulas: {string.Join("; ", Parts(now).Where(x => x.Contains('=') && !x.Contains('<')).Take(90))}");
            }
        }
        for (var i = 0; i < 180; i++)
        {
            var before = State();
            var position = c.Book.History.Position;
            var s = random.Next(3) == 0 ? second : c.S;
            var a = Any();
            try
            {
                var kind = random.Next(29);
                last = $"step {i}, kind {kind} at {s.Name}!{A1.Range(a)}";
                switch (kind)
                {
                    case 0: c.Ed.InsertRows(s, a.Row1, 1 + random.Next(2)); break;
                    case 1: c.Ed.DeleteRows(s, a.Row1, 1); break;
                    case 2: c.Ed.InsertCols(s, a.Col1, 1); break;
                    case 3: c.Ed.DeleteCols(s, a.Col1, 1); break;
                    case 4: c.Ed.Paste(c.Ed.Copy(s, a), random.Next(2) == 0 ? c.S : second, Any()); break;
                    case 5: c.Ed.Paste(c.Ed.Cut(s, a), random.Next(2) == 0 ? c.S : second, Any()); break;
                    case 6: c.Ed.Clear(s, [a]); break;
                    case 7: c.Ed.Fill(s, a, a with { Row2 = a.Row2 + 2 }); break;
                    case 8: c.Ed.Sort(s, new Area(0, 0, 6, 3), [new SortKey(random.Next(3), random.Next(2) == 0)], false); break;
                    case 9: c.Ed.SetStyle(s, [a], new StyleChange { Bold = random.Next(2) == 0 }); break;
                    case 10 or 11: c.Ed.SetInput(s, a.Row1, a.Col1, formulas[random.Next(formulas.Length)]); break;
                    case 12 when random.Next(4) == 0: c.Ed.DefineName("n" + random.Next(3), s, a); break;
                    case 13: c.Ed.InsertCells(s, a, random.Next(2) == 0); break;
                    case 14: c.Ed.DeleteCells(s, a, random.Next(2) == 0); break;
                    case 15: c.Ed.SetNote(s, a.TopLeft, random.Next(4) == 0 ? "" : "note " + i); break;
                    case 16: c.Ed.SetLink(s, a.TopLeft, LinkTarget.From("https://example.com/" + random.Next(4))!, random.Next(2) == 0 ? "link" : null); break;
                    case 17 when random.Next(2) == 0: c.Ed.SetLink(s, a.TopLeft, "Data!" + A1.Range(Any())); break;
                    case 18 when random.Next(3) == 0: c.Ed.AddPicture(s, FullSample.Picture, new DrawingPlace(a.TopLeft, default, new CellPos(a.Row2 + 1, a.Col2 + 1), default, (0, 0), (9525 * 40, 9525 * 30))); break;
                    case 20: c.Ed.Group(s, random.Next(3) > 0, a.Row1 % 5, a.Row2 % 5 + 5); break;
                    case 21: c.Ed.Ungroup(s, random.Next(3) > 0, a.Row1, a.Row2); break;
                    case 22 when s.RowOutline.Groups is { Count: > 0 } g: c.Ed.Fold(s, g[random.Next(g.Count)], random.Next(3) > 0); break;
                    case 23: c.Ed.ShowLevel(s, random.Next(3) > 0, 1 + random.Next(3)); break;
                    case 24: c.Ed.AddSubtotals(new ListPlace(s, new Area(0, 0, 6, 3), false), new SubtotalPlan(random.Next(2), Editor.SubtotalKinds[random.Next(5)], [2, 3]) { Sort = random.Next(2) == 0 }); break;
                    case 25: c.Ed.RemoveSubtotals(new ListPlace(s, new Area(0, 0, 18, 3), false)); break;
                    case 26: c.Ed.RemoveRepeats(c.Ed.FindRepeats(new ListPlace(s, new Area(0, 0, 8, 3), false), [random.Next(3)])); break;
                    case 27: c.Ed.SplitText(new ListPlace(s, a, false), a with { Col2 = a.Col1 }, new SplitPlan { Marks = "1ae" }, random.Next(2) == 0); break;
                    default: c.Ed.SetInput(s, a.Row1, a.Col1, random.Next(20).ToString()); break;
                }
            }
            catch (EditRefusedException)
            {
                Same(before, "refused");
                continue;
            }
            var after = State();
            if (c.Book.History.Position != position)
            {
                c.Book.History.Undo();
                Same(before, "undo");
                c.Book.History.Redo();
                Same(after, "redo");
            }
            c.Book.Calculator.RecalculateAll();
            Same(after, "recalculation");
        }
        var file = XlsxWriter.Write(c.Book);
        XlsxWriter.Verify(c.Book, file);
        PreservationTests.AssertValid(file);
    }

    [Fact]
    public void SavingIsSafe()
    {
        var folder = Directory.CreateTempSubdirectory("matrix-test");
        try
        {
            var path = Path.Combine(folder.FullName, "a.xlsx");
            var stamp = SafeFile.Write(path, [1, 2, 3]);
            Assert.True(stamp.StillMatches(path));
            Assert.Throws<SaveCheckException>(() => SafeFile.Write(path, [4, 5], _ => throw new SaveCheckException("no")));
            Assert.Equal([1, 2, 3], File.ReadAllBytes(path));
            Assert.Single(folder.GetFiles());
            File.WriteAllBytes(path, [1, 2, 4]);
            Assert.False(stamp.StillMatches(path));
            File.SetAttributes(path, FileAttributes.ReadOnly);
            Assert.Throws<UnauthorizedAccessException>(() => SafeFile.Write(path, [9]));
            File.SetAttributes(path, FileAttributes.Normal);
        }
        finally
        {
            folder.Delete(true);
        }
    }

    /// <summary>Measured by itself: other tests at the same time would be measured, too.</summary>
    [Trait("Category", "Speed")]
    [Collection(nameof(SpeedTests))]
    public class Speed
    {
        [Fact]
        public void LargeSheetsAreQuick()
        {
            var c = new Calc();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            c.Book.History.Run("fill", () =>
            {
                for (var r = 0; r < 50_000; r++)
                {
                    c.Book.Put(c.S, r, 0, new Cell(r + 1.0));
                    c.Book.Put(c.S, r, 1, new Cell("text " + r % 1000));
                }
            });
            c["C1"] = "=A1*2";
            c.Ed.Fill(c.S, Calc.Range("C1"), Calc.Range("C1:C50000"));
            c["D1"] = "=SUM(C:C)";
            c["E1"] = "=SUMIF(B:B,\"text 7\",A:A)";
            Assert.Equal("2500050000", c["D1"]);
            c["A1"] = "2";
            Assert.Equal("2500050002", c["D1"]);
            var edit = System.Diagnostics.Stopwatch.StartNew();
            c["A2"] = "5";
            Assert.True(edit.ElapsedMilliseconds < 1500, "an edit took " + edit.ElapsedMilliseconds);
            var file = XlsxWriter.Write(c.Book);
            var book = XlsxReader.Read(file, Hu);
            Assert.Equal(150_002, book.Sheets[0].Cells.In(Area.Whole).Count());
            Assert.True(clock.Elapsed.TotalSeconds < 30, "took " + clock.Elapsed);
        }
    }
}
