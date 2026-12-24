// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;
using Xunit;

namespace Matrix.Tests;

/// <summary>Putting in and taking out some cells only, with everything that belongs to them.</summary>
public class CellShiftTests
{
    private static readonly CultureInfo Hu = CultureInfo.GetCultureInfo("hu-HU");

    private static string Part(byte[] file, string name) => Encoding.UTF8.GetString(OoxmlPackage.Read(file).Bytes(name) ?? []);

    private static void Refused(string key, Action action) => Assert.Equal(key, Assert.Throws<EditRefusedException>(action).Key);

    private static void Put(Workbook book, Sheet sheet, string name, string xml) => book.History.Run("test", () => book.SetXml(sheet, name, XElement.Parse(xml)));

    [Fact]
    public void CellsMoveDownAndBack()
    {
        var c = new Calc().Fill("A1", "1|2|3/4|5|6/7|8|9");
        c["E1"] = "=SUM(B1:B3)";
        c["E2"] = "=B2*10";
        c["E3"] = "=SUM(A1:C3)";
        c.Ed.InsertCells(c.S, Calc.Range("B2"), true);
        Assert.Equal(["2", "", "5", "8"], new[] { "B1", "B2", "B3", "B4" }.Select(a => c[a]));
        Assert.Equal(["4", "6", "7", "9"], new[] { "A2", "C2", "A3", "C3" }.Select(a => c[a]));
        Assert.Equal(["=SUM(B1:B4)", "=B3*10", "=SUM(A1:C3)"], new[] { "E1", "E2", "E3" }.Select(a => c.Formula(a)));
        c.Ed.DeleteCells(c.S, Calc.Range("B3"), true);
        Assert.Equal(["2", "", "8", ""], new[] { "B1", "B2", "B3", "B4" }.Select(a => c[a]));
        Assert.Equal(["10", "#REF!"], new[] { "E1", "E2" }.Select(a => c[a]));
        c.Book.History.Undo();
        c.Book.History.Undo();
        Assert.Equal(["15", "50", "45"], new[] { "E1", "E2", "E3" }.Select(a => c[a]));
    }

    [Fact]
    public void CellsMoveSideways()
    {
        var c = new Calc().Fill("A1", "1|2|3/4|5|6/7|8|9");
        c["A5"] = "=SUM(A2:C2)";
        c["A6"] = "=C2";
        c["A7"] = "=SUM(B1:B3)";
        c.Ed.InsertCells(c.S, Calc.Range("B2:C2"), false);
        Assert.Equal(["4", "", "", "5", "6"], new[] { "A2", "B2", "C2", "D2", "E2" }.Select(a => c[a]));
        Assert.Equal(["=SUM(A2:E2)", "=E2", "=SUM(B1:B3)"], new[] { "A5", "A6", "A7" }.Select(a => c.Formula(a)));
        c.Ed.DeleteCells(c.S, Calc.Range("A2:C2"), false);
        Assert.Equal(["5", "6", ""], new[] { "A2", "B2", "C2" }.Select(a => c[a]));
        Assert.Equal("11", c["A5"]);
        // The style of the cell before goes on, as with whole columns.
        c.Ed.SetStyle(c.S, [Calc.Range("A1")], new StyleChange { Bold = true });
        c.Ed.InsertCells(c.S, Calc.Range("B1"), false);
        Assert.True(c.Book.Styles[c.S.StyleAt(0, 1)].Bold);
    }

    [Fact]
    public void WholeRowsAndColumnsAreWhatTheyAre()
    {
        var c = new Calc().Fill("A1", "1|2/3|4");
        c.Ed.InsertCells(c.S, Calc.Range("2:2"), false);
        Assert.Equal("3", c["A3"]);
        Assert.Equal("undo.insertRows", c.Book.History.UndoName);
        c.Ed.DeleteCells(c.S, Calc.Range("A:A"), true);
        Assert.Equal("4", c["A3"]);
        Assert.Equal("undo.deleteCols", c.Book.History.UndoName);
    }

    [Fact]
    public void NothingIsTorn()
    {
        var c = new Calc().Fill("A1", "a|b|c/1|2|3/4|5|6");
        c.Ed.Merge(c.S, Calc.Range("B5:C5"), false);
        Refused("refused.cellsMerge", () => c.Ed.InsertCells(c.S, Calc.Range("B2"), true));
        Refused("refused.cellsMerge", () => c.Ed.DeleteCells(c.S, Calc.Range("C1"), true));
        c.Ed.InsertCells(c.S, Calc.Range("B4:C4"), true);
        Assert.Equal("B6:C6", A1.Range(c.S.Merges[0]));
        // Below it or beside it nothing is concerned.
        c.Ed.InsertCells(c.S, Calc.Range("B8"), true);
        c.Ed.InsertCells(c.S, Calc.Range("E2"), true);
        c.Ed.Unmerge(c.S, c.S.Merges[0]);
        c.Ed.MakeTable(c.S, Calc.Range("A1:C3"), true);
        Refused("refused.cellsTable", () => c.Ed.InsertCells(c.S, Calc.Range("B2"), true));
        Refused("refused.cellsTable", () => c.Ed.InsertCells(c.S, Calc.Range("A2:B2"), false));
        // Every column of it: then these are rows of the table.
        c.Ed.InsertCells(c.S, Calc.Range("A2:C2"), true);
        Assert.Equal("A1:C4", A1.Range(c.Book.Tables[0].Area));
        c["A9"] = "x";
        c.Ed.InsertCells(c.S, new Area(8, 0, 8, 0), true);
        c.Book.History.Run("test", () => c.Book.Put(c.S, A1.MaxRows - 1, 5, new Cell(1.0)));
        Refused("refused.full", () => c.Ed.InsertCells(c.S, Calc.Range("F2"), true));
        c.Ed.InsertCells(c.S, Calc.Range("G2"), true);
        c.Book.History.Run("test", () => c.Book.Put(c.S, 0, 7, new Cell(CellValue.Empty, new Formula(new NumberNode(2), null, FormulaKind.Array, Calc.Range("H1:I2")))));
        Refused("refused.array", () => c.Ed.InsertCells(c.S, Calc.Range("H1"), true));
        c.Ed.InsertCells(c.S, Calc.Range("H1:I1"), true);
        Assert.Equal(["", "2", "2"], new[] { "H1", "H2", "I3" }.Select(x => c[x]));
    }

    [Fact]
    public void AFilterThatHidesRowsStops()
    {
        var c = new Calc().Fill("A1", "név|db/a|1/b|2/c|3");
        c.Ed.ToggleFilter(c.S, Calc.Range("A1:B4"));
        c.Ed.InsertCells(c.S, Calc.Range("A2:B2"), true);
        c.Book.History.Undo();
        Refused("refused.cellsFilter", () => c.Ed.InsertCells(c.S, Calc.Range("A2"), true));
        Put(c.Book, c.S, "autoFilter", $"<autoFilter xmlns=\"{Sheet.Ns}\" ref=\"A1:B4\"><filterColumn colId=\"0\"><filters><filter val=\"a\"/></filters></filterColumn></autoFilter>");
        Refused("refused.cellsFilter", () => c.Ed.InsertCells(c.S, Calc.Range("A2:B2"), true));
        // Sideways every cell stays in its row.
        c.Ed.InsertCells(c.S, Calc.Range("A1:A4"), false);
        Assert.Equal("B1:C4", (string?)c.S.Element("autoFilter")!.Attribute("ref"));
        Assert.Equal("0", (string?)c.S.Element("autoFilter")!.Elements().Single().Attribute("colId"));
    }

    /// <summary>
    /// Random edits against a plain table of numbers: where every cell is, what formulas see, and which cells have the
    /// colouring rule, the check, the note and the link they began with.
    /// </summary>
    [Theory]
    [MemberData(nameof(RoundTripTests.Seeds), MemberType = typeof(RoundTripTests))]
    public void RandomShiftsAgreeWithAPlainTable(int seed)
    {
        var random = new Random(seed);
        var c = new Calc();
        const int rows = 12, cols = 7;
        var model = new Dictionary<(int Row, int Col), int>();
        c.Book.History.Run("fill", () =>
        {
            for (var r = 0; r < rows; r++)
            {
                for (var k = 0; k < cols; k++)
                {
                    model[(r, k)] = r * 100 + k + 1;
                    c.Book.Put(c.S, r, k, new Cell((double)model[(r, k)]));
                }
            }
        });
        var refs = c.Ed.AddSheet(1, "Refs");
        foreach (var ((r, k), _) in model)
        {
            c.Ed.SetInput(refs, r, k, $"=Sheet1!{A1.Cell(r, k)}");
        }
        c.Ed.SetInput(refs, 20, 0, "=SUM(Sheet1!A1:G12)");
        Area colored = Calc.Range("B2:E8"), chosen = Calc.Range("A3:C6");
        Put(c.Book, c.S, "conditionalFormatting", $"<conditionalFormatting xmlns=\"{Sheet.Ns}\" sqref=\"{A1.Range(colored)}\"><cfRule type=\"expression\" priority=\"1\"><formula>TRUE</formula></cfRule></conditionalFormatting>");
        Put(c.Book, c.S, "dataValidations", $"<dataValidations xmlns=\"{Sheet.Ns}\" count=\"1\"><dataValidation type=\"whole\" sqref=\"{A1.Range(chosen)}\"><formula1>1</formula1><formula2>99999</formula2></dataValidation></dataValidations>");
        var noted = new HashSet<int>();
        for (var i = 0; i < 6; i++)
        {
            var at = model.ElementAt(random.Next(model.Count));
            c.Ed.SetNote(c.S, new CellPos(at.Key.Row, at.Key.Col), "note " + at.Value);
            c.Ed.SetLink(c.S, new CellPos(at.Key.Row, at.Key.Col), LinkTarget.From("https://example.com/" + at.Value)!);
            noted.Add(at.Value);
        }
        var inRule = model.Where(m => colored.Contains(m.Key.Row, m.Key.Col)).Select(m => m.Value).ToHashSet();
        var inCheck = model.Where(m => chosen.Contains(m.Key.Row, m.Key.Col)).Select(m => m.Value).ToHashSet();
        var start = c.Book.History.Position;
        var first = new Dictionary<(int, int), int>(model);
        var steps = 0;
        var log = "";
        for (var i = 0; i < 40; i++)
        {
            int r = random.Next(rows + 2), k = random.Next(cols + 1);
            var a = new Area(r, k, r + random.Next(3), k + random.Next(3));
            var (insert, down) = (random.Next(5) < 3, random.Next(2) == 0);
            log = $"step {i}: {(insert ? "insert" : "delete")} {A1.Range(a)} {(down ? "down" : "right")}";
            if (insert)
            {
                c.Ed.InsertCells(c.S, a, down);
            }
            else
            {
                c.Ed.DeleteCells(c.S, a, down);
            }
            steps++;
            var next = new Dictionary<(int Row, int Col), int>();
            foreach (var ((row, col), id) in model)
            {
                var beside = down ? col >= a.Col1 && col <= a.Col2 : row >= a.Row1 && row <= a.Row2;
                if (!beside || (down ? row < a.Row1 : col < a.Col1))
                {
                    next[(row, col)] = id;
                }
                else if (insert)
                {
                    next[down ? (row + a.Rows, col) : (row, col + a.Cols)] = id;
                }
                else if (down ? row > a.Row2 : col > a.Col2)
                {
                    next[down ? (row - a.Rows, col) : (row, col - a.Cols)] = id;
                }
            }
            model = next;
            Compare(c.Book, model, log);
        }
        var file = XlsxWriter.Write(c.Book);
        XlsxWriter.Verify(c.Book, file);
        PreservationTests.AssertValid(file);
        Compare(XlsxReader.Read(file, CultureInfo.GetCultureInfo("en-US")), model, "reading");
        for (var i = 0; i < steps && c.Book.History.Position != start; i++)
        {
            c.Book.History.Undo();
        }
        Assert.Equal(start, c.Book.History.Position);
        Compare(c.Book, first, "undo");

        void Compare(Workbook book, Dictionary<(int Row, int Col), int> expected, string what)
        {
            var s = book.Sheets[0];
            Assert.True(s.Cells.In(Area.Whole).Where(x => !x.Cell.IsBlank).ToDictionary(x => (x.Row, x.Col), x => (int)x.Cell.Value.Number).OrderBy(x => x.Key).SequenceEqual(expected.OrderBy(x => x.Key)), what + ": cells");
            for (var r = 0; r < rows; r++)
            {
                for (var k = 0; k < cols; k++)
                {
                    var id = r * 100 + k + 1;
                    Assert.True(Calc.Text(book.Sheets[1].ValueAt(r, k)) == (expected.ContainsValue(id) ? id.ToString() : "#REF!"), $"{what}: the formula for {id} gives {book.Sheets[1].ValueAt(r, k)}");
                }
            }
            var ruled = s.Element("conditionalFormatting") is { } rule ? A1.Ranges((string?)rule.Attribute("sqref")) : [];
            var checks = s.Element("dataValidations")?.Elements().FirstOrDefault() is { } check ? A1.Ranges((string?)check.Attribute("sqref")) : [];
            foreach (var ((r, k), id) in expected)
            {
                Assert.True(ruled.Any(a => a.Contains(r, k)) == inRule.Contains(id), $"{what}: the rule on {id} at {A1.Cell(r, k)} ({string.Join(' ', ruled)})");
                Assert.True(checks.Any(a => a.Contains(r, k)) == inCheck.Contains(id), $"{what}: the check on {id} at {A1.Cell(r, k)} ({string.Join(' ', checks)})");
                Assert.True(s.Notes.At(r, k)?.Text == (noted.Contains(id) ? "note " + id : null), $"{what}: the note on {id} at {A1.Cell(r, k)}: {s.Notes.At(r, k)?.Text}");
                Assert.True(s.Links.At(r, k)?.Address == (noted.Contains(id) ? "https://example.com/" + id : null), $"{what}: the link on {id} at {A1.Cell(r, k)}: {s.Links.At(r, k)?.Address}");
            }
            Assert.Equal(expected.Values.Count(noted.Contains), s.Notes.Count);
            Assert.Equal(expected.Values.Count(noted.Contains), s.Links.All.Count());
        }
    }

    [Fact]
    public void EveryPartOfAFileFollows()
    {
        var file = FullSample.Build();
        var book = XlsxReader.Read(file, Hu);
        var ed = new Editor(book);
        var s = book.FindSheet("Költségek")!;
        // The title above is merged over these columns, and the list has a filter over all four.
        Refused("refused.cellsFilter", () => ed.InsertCells(s, Calc.Range("B5"), true));
        Refused("refused.cellsMerge", () => ed.InsertCells(s, Calc.Range("A1:B1"), true));
        ed.InsertCells(s, Calc.Range("A5:D5"), true);
        var saved = XlsxWriter.Write(book);
        PreservationTests.AssertValid(saved);
        XlsxWriter.Verify(book, saved);
        Assert.Contains("$C$4:$C$9", Part(saved, "xl/charts/chart1.xml"));
        Assert.Contains("ref=\"A4\"", Part(saved, "xl/comments1.xml"));
        Assert.Contains("ref=\"B6\"", Part(saved, "xl/comments1.xml"));
        Assert.Contains("ref=\"B6\"", Part(saved, "xl/threadedComments/threadedComment1.xml"));
        Assert.Contains("<x:Row>5</x:Row>", Part(saved, "xl/drawings/vmlDrawing1.vml"));
        Assert.Equal("B10", A1.Range(s.Links.All.First(l => l.Address == "https://example.com/").Area));
        Assert.Contains("sqref=\"C4:C9\"", Part(saved, "xl/worksheets/sheet1.xml"));
        Assert.Contains("<xm:sqref>D4:D9</xm:sqref>", Part(saved, "xl/worksheets/sheet1.xml"));
        // What stands beside these columns has not moved: another list, the chart, the picture.
        Assert.Contains("sqref=\"F4:F6\"", Part(saved, "xl/worksheets/sheet1.xml"));
        Assert.Equal(Part(file, "xl/drawings/drawing1.xml"), Part(saved, "xl/drawings/drawing1.xml"));
        Assert.Equal("180000", Calc.Text(s.ValueAt(5, 5)));
        book.History.Undo();

        // Sideways in the rows under the list: only the link and the sum there go along.
        ed.InsertCells(s, Calc.Range("B9:B9"), false);
        saved = XlsxWriter.Write(book);
        PreservationTests.AssertValid(saved);
        Assert.Equal("C9", A1.Range(s.Links.All.First(l => l.Address == "https://example.com/").Area));
        Assert.Equal("226090", Calc.Text(s.ValueAt(8, 3)));
        Assert.Equal(Part(file, "xl/comments1.xml"), Part(saved, "xl/comments1.xml"));

        // A picture that lies over the moved cells alone goes with them.
        ed.InsertCells(s, new Area(10, 7, 11, 7), true);
        Assert.Equal(18, Drawing.Of(s).First(d => d.Name == "Kép 2").From.Row - 2);
        Assert.Equal(2, Drawing.Of(s).First(d => d.Name == "Diagram 1").From.Row);
        PreservationTests.AssertValid(XlsxWriter.Write(book));
        while (book.History.CanUndo)
        {
            book.History.Undo();
        }
        Assert.Equal(XlsxReader.Read(file, Hu).FindSheet("Költségek")!.Xml.ToString(), s.Xml.ToString());
        Assert.Equal(Part(file, "xl/drawings/drawing1.xml"), Part(XlsxWriter.Write(book), "xl/drawings/drawing1.xml"));
    }

    [Fact]
    public void LinksIntoTheWorkbookFollowTheirCells()
    {
        var c = new Calc();
        var data = c.Ed.AddSheet(1, "Új adatok");
        c.Ed.SetInput(data, 4, 1, "42");
        c.Ed.SetLink(c.S, new CellPos(0, 0), "'Új adatok'!B5", "ide");
        string? Place() => c.S.Links.At(0, 0)?.Place;
        Assert.Equal("'Új adatok'!B5", Place());
        c.Ed.InsertRows(data, 0, 2);
        Assert.Equal("'Új adatok'!B7", Place());
        c.Ed.InsertCells(data, Calc.Range("A7"), false);
        Assert.Equal("'Új adatok'!C7", Place());
        c.Ed.Paste(c.Ed.Cut(data, Calc.Range("C7")), c.S, Calc.Range("D4"));
        Assert.Equal("Sheet1!D4", Place());
        c.Book.History.Undo();
        c.Ed.RenameSheet(data, "Adat");
        Assert.Equal("Adat!C7", Place());
        c.Ed.DeleteSheet(data);
        Assert.Null(c.Ed.FindPlace(Place()!, c.S));
        PreservationTests.AssertValid(XlsxWriter.Write(c.Book));
    }
}
