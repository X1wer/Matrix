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

/// <summary>Tables: making them, their look, growing, totals, rows inside them, and what becomes of formulas that name them.</summary>
public class TableTests
{
    private static readonly CultureInfo Hu = CultureInfo.GetCultureInfo("hu-HU");

    /// <summary>A shopping list from A1: name, price, pieces, and their product as a formula.</summary>
    private static Calc Shop(bool table = true)
    {
        var c = new Calc("hu-HU").Fill("A1", "Név|Ár|Darab|Érték/alma|100|2|=B2*C2/körte|200|3|=B3*C3/szilva|300|4|=B4*C4");
        if (table)
        {
            c.Ed.MakeTable(c.S, Calc.Range("A1:D4"), true);
        }
        return c;
    }

    private static TableInfo T(Calc c, int i = 0) => c.Book.Tables[i];

    private static Workbook Again(Workbook book, out byte[] file)
    {
        file = XlsxWriter.Write(book, XlsxKind.Workbook);
        XlsxWriter.Verify(book, file);
        PreservationTests.AssertValid(file);
        return XlsxReader.Read(file, Hu);
    }

    private static string Part(byte[] file, string name) => Encoding.UTF8.GetString(OoxmlPackage.Read(file).Bytes(name) ?? []);

    private static void Filter(Calc c, int column, FilterChoice choice) => c.Ed.SetFilter(c.S, c.S.Filters.First().Area, c.S.Filters.First().Table, column, choice);

    private static void Name(Calc c, string name, string text) => c.Book.History.Run("undo.name", () => c.Book.SetNames([.. c.Book.Names, DefinedName.From(name, null, text)]));

    private static string Refused(Action action) => Assert.Throws<EditRefusedException>(action).Key;

    // ---- Making one ----

    [Fact]
    public void AListBecomesATable()
    {
        var c = Shop(false);
        var t = c.Ed.MakeTable(c.S, Calc.Range("B3"), true);
        Assert.Equal("Táblázat1", t.Name);
        Assert.Equal(Calc.Range("A1:D4"), t.Area);
        Assert.Equal(["Név", "Ár", "Darab", "Érték"], t.Columns);
        Assert.Equal("TableStyleMedium2", t.StyleName);
        Assert.NotNull(t.Filter);
        Assert.Equal("undo.table", c.Book.History.UndoName);
        c.Book.History.Undo();
        Assert.Empty(c.Book.Tables);
        c.Book.History.Redo();
        Assert.Single(c.Book.Tables);
        Assert.Equal("500", c.Run("=SZUM(Táblázat1[Ár])-100"));
    }

    [Fact]
    public void ANewTableIsInTheFile()
    {
        var c = Shop();
        c.Ed.SetTotalsRow(T(c), true);
        var again = Again(c.Book, out var file);
        var t = Assert.Single(again.Tables);
        Assert.Equal(("Táblázat1", Calc.Range("A1:D5"), 1), (t.Name, t.Area, t.TotalsRows));
        Assert.Equal("2000", Calc.Text(again.Sheets[0].ValueAt(4, 3)));
        var xml = Part(file, "xl/tables/table1.xml");
        Assert.Contains("<calculatedColumnFormula>B2*C2</calculatedColumnFormula>", xml);
        Assert.Contains("totalsRowFunction=\"sum\"", xml);
        Assert.Contains("totalsRowLabel=\"Összesen\"", xml);
        // Saving changes nothing in the workbook, so it can be saved again, and going back takes the table out again.
        _ = Again(c.Book, out _);
        c.Book.History.Undo();
        c.Book.History.Undo();
        _ = Again(c.Book, out file);
        Assert.Empty(Part(file, "xl/tables/table1.xml"));
        Assert.DoesNotContain("tablePart", Part(file, "xl/worksheets/sheet1.xml"));
    }

    /// <summary>Only words and formulas may stand in the row of totals: a plain number there makes the file a damaged one for Excel (seen with it).</summary>
    [Fact]
    public void ANumberInTheRowOfTotalsStaysOne()
    {
        var c = new Calc("hu-HU").Fill("A1", "Név|Ár|Nap|Kész/alma|100|3|1/körte|250|4|0");
        c.Ed.MakeTable(c.S, Calc.Range("A1:D3"), true);
        c.Ed.SetTotalsRow(c.Book.Tables[0], true);
        (c["A4"], c["B4"], c["C4"], c["D4"]) = ("12", "-0,5", "2026.03.01", "igaz");
        c["F1"] = "=A4+B4";
        Assert.Equal("12|-0.5|46082|TRUE|11.5", string.Join("|", c["A4"], c["B4"], c["C4"], c["D4"], c["F1"]));
        Assert.Equal("=12|=-0,5", c.Ed.EditText(c.S, 3, 0) + "|" + c.Ed.EditText(c.S, 3, 1));
        var again = Again(c.Book, out _);
        Assert.Equal("12", Calc.Text(again.Sheets[0].ValueAt(3, 0)));
        Assert.All(c.Book.Tables[0].ColumnXml, x => Assert.Equal("custom", (string?)x.Attribute("totalsRowFunction")));
        c.Book.History.Undo();
        c.Book.History.Undo();
        // The sum that stood there before.
        Assert.Equal("1", c["D4"]);
    }

    [Fact]
    public void WithoutAHeaderTheColumnsGetNames()
    {
        var c = new Calc("hu-HU").Fill("B3", "1|2/3|4");
        var t = c.Ed.MakeTable(c.S, Calc.Range("B3:C4"), false);
        // The row above is free, so nothing has to move.
        Assert.Equal(Calc.Range("B2:C4"), t.Area);
        Assert.Equal(("Oszlop1", "Oszlop2", "1"), (c["B2"], c["C2"], c["B3"]));

        c = new Calc("hu-HU").Fill("A1", "1|2||mellette/3|4/||/alatta");
        t = c.Ed.MakeTable(c.S, Calc.Range("A1:B2"), false);
        Assert.Equal(Calc.Range("A1:B3"), t.Area);
        Assert.Equal(("Oszlop1", "1", "3", "mellette", "alatta"), (c["A1"], c["A2"], c["A3"], c["D1"], c["A5"]));
        c.Book.History.Undo();
        Assert.Equal(("1", "3", "mellette", "alatta"), (c["A1"], c["A2"], c["D1"], c["A4"]));
    }

    [Fact]
    public void HeadersBecomeDifferentTexts()
    {
        var c = new Calc("hu-HU").Fill("A1", "Ár|Ár||2026|=1+1/1|2|3|4|5");
        var t = c.Ed.MakeTable(c.S, Calc.Range("A1:E2"), true);
        Assert.Equal(["Ár", "Ár2", "Oszlop3", "2026", "2"], t.Columns);
        Assert.True(c.S.ValueAt(0, 3).IsText);
        Assert.Null(c.S.Cells.Get(0, 4)!.Formula);
        _ = Again(c.Book, out _);
    }

    [Fact]
    public void PlacesThatDoNotSuitATableAreRefused()
    {
        var c = Shop();
        Assert.Equal("refused.tableOverlap", Refused(() => c.Ed.MakeTable(c.S, Calc.Range("C3:F9"), true)));
        Assert.Equal("refused.tableEmpty", Refused(() => c.Ed.MakeTable(c.S, Calc.Range("J20"), true)));
        c.Fill("F1", "a|b/1|2");
        c.Ed.Merge(c.S, Calc.Range("F1:G1"), false);
        Assert.Equal("refused.tableMerged", Refused(() => c.Ed.MakeTable(c.S, Calc.Range("F1:G2"), true)));
        c["J1"] = "=SORSZÁMLISTA(3)";
        Assert.Equal("refused.tableArray", Refused(() => c.Ed.MakeTable(c.S, Calc.Range("J1:J3"), true)));
        Assert.Single(c.Book.Tables);
    }

    [Fact]
    public void TheFilterOfTheListGoesOn()
    {
        var c = Shop(false);
        c.Ed.ToggleFilter(c.S, Calc.Range("A1:D4"));
        Filter(c, 0, new FilterChoice { Values = ["alma"] });
        Assert.True(c.S.Cells.Props(2).Hidden);
        var t = c.Ed.MakeTable(c.S, Calc.Range("A1:D4"), true);
        Assert.Null(c.S.FilterArea);
        Assert.Contains(t.Filter!.Elements(), e => e.Name.LocalName == "filterColumn");
        Assert.True(c.S.Cells.Props(2).Hidden);
        _ = Again(c.Book, out _);
    }

    // ---- Growing ----

    [Fact]
    public void TypingUnderATableMakesItLonger()
    {
        var c = Shop();
        c["F1"] = "=SZUM(B2:B4)";
        c["F2"] = "=SZUM(Táblázat1[Ár])";
        c["F3"] = "=SZUM(B2:B3)";
        c["A5"] = "dió";
        Assert.Equal(Calc.Range("A1:D5"), T(c).Area);
        Assert.Equal("=B5*C5", c.Formula("D5"));
        c["B5"] = "50";
        Assert.Equal(("650", "650", "300"), (c["F1"], c["F2"], c["F3"]));
        Assert.Equal("=SZUM(B2:B5)", c.Formula("F1"));
        Assert.Equal("A1:D5", (string?)T(c).Filter!.Attribute("ref"));
        c.Book.History.Undo();
        c.Book.History.Undo();
        Assert.Equal(Calc.Range("A1:D4"), T(c).Area);
        Assert.Equal(("", "", "=SZUM(B2:B4)"), (c["A5"], c.Formula("D5"), c.Formula("F1")));
        c.Book.History.Redo();
        _ = Again(c.Book, out var file);
        Assert.Contains("ref=\"A1:D5\"", Part(file, "xl/tables/table1.xml"));
    }

    [Fact]
    public void ATableDoesNotGrowOverWhatIsNotItsOwn()
    {
        var c = Shop();
        c["A5"] = "Összesen:";
        Assert.Equal(4, T(c).Area.Rows);
        c["A5"] = "";
        c["B5"] = "=SZUM(B2:B4)";
        Assert.Equal(4, T(c).Area.Rows);
        // The row is taken now.
        c["A5"] = "dió";
        Assert.Equal(4, T(c).Area.Rows);
        c["B5"] = "";
        c["A5"] = "";
        c["A6"] = "messzebb";
        Assert.Equal(4, T(c).Area.Rows);
        c["E9"] = "sehol";
        Assert.Equal(4, T(c).Area.Cols);
    }

    [Fact]
    public void TypingBesideATableMakesItWider()
    {
        var c = Shop();
        c["E1"] = "Megjegyzés";
        Assert.Equal(["Név", "Ár", "Darab", "Érték", "Megjegyzés"], T(c).Columns);
        c["F3"] = "=[@Ár]*2";
        Assert.Equal(["Név", "Ár", "Darab", "Érték", "Megjegyzés", "Oszlop6"], T(c).Columns);
        // A formula in an empty column is meant for all its rows, and the file has to have the name of the table.
        Assert.Equal(("200", "400", "600"), (c["F2"], c["F3"], c["F4"]));
        Assert.Contains("Táblázat1", c.S.Cells.Get(2, 5)!.Formula!.FileText(2, 5));
        _ = Again(c.Book, out var file);
        Assert.Contains("<calculatedColumnFormula>Táblázat1[[#This Row],[Ár]]*2</calculatedColumnFormula>", Part(file, "xl/tables/table1.xml"));
        c.Book.History.Undo();
        Assert.Equal(5, T(c).Area.Cols);
        Assert.Equal("", c["F2"]);
    }

    [Fact]
    public void NewRowsLookLikeTheOnesAbove()
    {
        var c = new Calc("hu-HU").Fill("A1", "Áfa|Mikor/5%|2026.01.02./27%|2026.01.03.");
        c.Ed.MakeTable(c.S, Calc.Range("A1:B3"), true);
        c.Ed.SetStyle(c.S, [Calc.Range("A2:A3")], new StyleChange { Bold = true });
        c["A4"] = "18";
        Assert.Equal("18%", c.Shown("A4"));
        Assert.True(c.Book.Styles[c.S.StyleAt(3, 0)].Bold);
        Assert.False(c.Book.Styles[c.S.StyleAt(3, 1)].Bold);
        Assert.Equal(c.S.StyleAt(2, 1), c.S.StyleAt(3, 1));
    }

    [Fact]
    public void ChecksAndRulesGoOnInNewRows()
    {
        var c = Shop();
        c.Ed.SetCheck(c.S, null, [Calc.Range("C2:C4")], new CheckDraft(CheckKind.Whole) { Comparison = Comparison.Between, First = "1", Second = "9", Level = CheckLevel.Stop });
        Assert.Throws<CheckFailedException>(() => c["C5"] = "12");
        // Taken back whole: the table has not grown either.
        Assert.Equal(4, T(c).Area.Rows);
        c["C5"] = "8";
        Assert.Equal(5, T(c).Area.Rows);
        Assert.NotNull(c.S.Checks.At(4, 2));
        Assert.Null(c.S.Checks.At(5, 2));
        Assert.Null(c.S.Checks.At(4, 1));
    }

    [Fact]
    public void PastingAndFillingPastTheEndTakesTheRowsIn()
    {
        var c = Shop();
        c.Ed.PasteText(c.S, new CellPos(4, 0), "dió\t10\nmogyoró\t20");
        Assert.Equal(6, T(c).Area.Rows);
        Assert.Equal(("dió", "20", "=B6*C6"), (c["A5"], c["B6"], c.Formula("D6")));
        c.Book.History.Undo();
        Assert.Equal(4, T(c).Area.Rows);
        c.Ed.Fill(c.S, Calc.Range("B3:B4"), Calc.Range("B3:B6"));
        Assert.Equal(6, T(c).Area.Rows);
        Assert.Equal(("400", "500"), (c["B5"], c["B6"]));
        c.Book.History.Undo();
        Assert.Equal((4, ""), (T(c).Area.Rows, c["B5"]));
    }

    [Fact]
    public void ARunningTotalIsNotStretched()
    {
        var c = new Calc("hu-HU").Fill("A1", "Be|Eddig/1/2/3");
        c.Ed.MakeTable(c.S, Calc.Range("A1:B4"), true);
        c["B2"] = "=SZUM(A$2:A2)";
        Assert.Equal(("1", "3", "6"), (c["B2"], c["B3"], c["B4"]));
        c["A5"] = "4";
        Assert.Equal(("=SZUM(A$2:A4)", "=SZUM(A$2:A5)", "10"), (c.Formula("B4"), c.Formula("B5"), c["B5"]));
    }

    [Fact]
    public void AFormulaFillsOnlyAColumnThatIsAllOneFormula()
    {
        var c = Shop();
        var said = new List<string>();
        c.Ed.Said += (key, _) => said.Add(key);
        c["D3"] = "=[@Ár]+1";
        Assert.Equal(("101", "201", "301"), (c["D2"], c["D3"], c["D4"]));
        Assert.Equal(["note.columnFilled"], said);
        c.Book.History.Undo();
        Assert.Equal("=B3*C3", c.Formula("D3"));
        c["D3"] = "7";
        c["D2"] = "=[@Ár]";
        // One of them is a number now: the others are left alone.
        Assert.Equal(("100", "7", "1200"), (c["D2"], c["D3"], c["D4"]));
        Assert.Single(said);
        // The column still knows its formula, and new rows get it.
        c["A5"] = "dió";
        Assert.Equal("=B5*C5", c.Formula("D5"));
    }

    [Fact]
    public void AColumnWithoutItsFormulasForgetsThem()
    {
        var c = Shop();
        c.Ed.Clear(c.S, [Calc.Range("D2:D4")]);
        Assert.DoesNotContain("calculatedColumnFormula", T(c).Xml.ToString());
        c["A5"] = "dió";
        Assert.Equal("", c.Formula("D5"));
    }

    [Fact]
    public void AReferenceWithoutATableIsRefusedOutside()
    {
        var c = Shop();
        Assert.Equal("refused.tableUnnamed", Refused(() => c["H9"] = "=[@Ár]"));
        c["H3"] = "=Táblázat1[@Ár]";
        Assert.Equal("200", c["H3"]);
    }

    // ---- Totals ----

    [Fact]
    public void TotalsComeAndGo()
    {
        var c = Shop();
        c["A6"] = "alatta";
        c.Ed.SetTotalsRow(T(c), true);
        Assert.Equal((Calc.Range("A1:D5"), Calc.Range("A2:D4")), (T(c).Area, T(c).DataArea));
        Assert.Equal(("Összesen", "2000", "alatta"), (c["A5"], c["D5"], c["A6"]));
        Assert.Equal(TotalKind.Sum, c.Ed.TotalOf(T(c), 3));
        Assert.Equal(TotalKind.None, c.Ed.TotalOf(T(c), 0));
        c.Ed.SetTotal(T(c), 1, TotalKind.Average);
        c.Ed.SetTotal(T(c), 2, TotalKind.Count);
        Assert.Equal(("200", "3"), (c["B5"], c["C5"]));
        c["F1"] = "=D5";
        c.Ed.SetTotalsRow(T(c), false);
        Assert.Equal((Calc.Range("A1:D4"), ""), (T(c).Area, c["A5"]));
        Assert.Equal("#REF!", c["F1"]);
        // They come back as they were.
        c.Ed.SetTotalsRow(T(c), true);
        Assert.Equal(("Összesen", "200", "3", "2000"), (c["A5"], c["B5"], c["C5"], c["D5"]));
        _ = Again(c.Book, out var file);
        var xml = Part(file, "xl/tables/table1.xml");
        Assert.Contains("totalsRowFunction=\"average\"", xml);
        Assert.Contains("totalsRowCount=\"1\"", xml);
        c.Book.History.Undo();
        c.Book.History.Undo();
        Assert.Equal("2000", c["F1"]);
    }

    [Fact]
    public void TotalsMakeRoomWhenTheRowIsTaken()
    {
        var c = Shop();
        c["A5"] = "Összesen";
        c["H5"] = "mellette";
        c.Ed.SetTotalsRow(T(c), true);
        // Nothing stands beside the table itself, so the whole row goes down, with what belongs to it.
        Assert.Equal(("Összesen", "Összesen", "", "mellette"), (c["A5"], c["A6"], c["H5"], c["H6"]));
        c.Book.History.Undo();
        Assert.Equal(("Összesen", ""), (c["A5"], c["A6"]));
    }

    [Theory]
    [InlineData(TotalKind.Sum, "600")]
    [InlineData(TotalKind.Average, "200")]
    [InlineData(TotalKind.Count, "3")]
    [InlineData(TotalKind.CountNumbers, "3")]
    [InlineData(TotalKind.Max, "300")]
    [InlineData(TotalKind.Min, "100")]
    [InlineData(TotalKind.StdDev, "100")]
    [InlineData(TotalKind.Var, "10000")]
    [InlineData(TotalKind.None, "")]
    public void EveryTotalSurvivesTheFile(TotalKind kind, string value)
    {
        var c = Shop();
        c.Ed.SetTotalsRow(T(c), true);
        c.Ed.SetTotal(T(c), 1, kind);
        Assert.Equal(value, c["B5"]);
        var again = Again(c.Book, out _);
        Assert.Equal(kind, new Editor(again).TotalOf(again.Tables[0], 1));
    }

    [Fact]
    public void AnOwnFormulaInTheTotalsIsNoted()
    {
        var c = Shop();
        c.Ed.SetTotalsRow(T(c), true);
        c["B5"] = "=MAX([Ár])-1";
        Assert.Equal("299", c["B5"]);
        Assert.Equal(TotalKind.Custom, c.Ed.TotalOf(T(c), 1));
        c["A5"] = "Mind";
        _ = Again(c.Book, out var file);
        var xml = Part(file, "xl/tables/table1.xml");
        Assert.Contains("<totalsRowFormula>MAX(Táblázat1[Ár])-1</totalsRowFormula>", xml);
        Assert.Contains("totalsRowLabel=\"Mind\"", xml);
        c.Ed.SetTotalsRow(T(c), false);
        c.Ed.SetTotalsRow(T(c), true);
        Assert.Equal(("Mind", "299"), (c["A5"], c["B5"]));
    }

    [Fact]
    public void TheSumOfMoneyIsMoneyAndACountIsANumber()
    {
        var c = new Calc("hu-HU").Fill("A1", "Mi|Ft/a|1200 Ft/b|300 Ft");
        c.Ed.MakeTable(c.S, Calc.Range("A1:B3"), true);
        c.Ed.SetTotalsRow(T(c), true);
        Assert.Contains("Ft", c.Shown("B4"));
        c.Ed.SetTotal(T(c), 1, TotalKind.Count);
        Assert.Equal("2", c.Shown("B4"));
    }

    // ---- Rows inside ----

    [Fact]
    public void RowsInsideATableLeaveWhatIsBesideIt()
    {
        var c = Shop();
        c.Fill("H1", "x1/x2/x3/x4/x5");
        c["A7"] = "alatta";
        c["J1"] = "=A7&H3";
        c["J2"] = "=SZUM(B2:B4)";
        c.Ed.InsertTableRows(T(c), 2, 1);
        Assert.Equal(Calc.Range("A1:D5"), T(c).Area);
        Assert.Equal(("", "körte", "=B3*C3", "x3", "x5", "alatta"), (c["A3"], c["A4"], c.Formula("D3"), c["H3"], c["H5"], c["A8"]));
        Assert.Equal(("alattax3", "600"), (c["J1"], c["J2"]));
        c.Ed.DeleteTableRows(T(c), 1, 2);
        Assert.Equal((Calc.Range("A1:D3"), "körte", "x3", "alatta"), (T(c).Area, c["A2"], c["H3"], c["A6"]));
        Assert.Equal(("alattax3", "500", "=SZUM(B2:B3)"), (c["J1"], c["J2"], c.Formula("J2")));
        c.Book.History.Undo();
        c.Book.History.Undo();
        Assert.Equal(("körte", "alatta", "=A7&H3", "600"), (c["A3"], c["A7"], c.Formula("J1"), c["J2"]));
        _ = Again(c.Book, out _);
    }

    [Fact]
    public void ANewLastRowIsCountedInTheTotals()
    {
        var c = Shop();
        c.Ed.SetTotalsRow(T(c), true);
        c["J2"] = "=SZUM(B2:B4)";
        c["A9"] = "alatta";
        c.Ed.InsertTableRows(T(c), 4, 1);
        c["B5"] = "1000";
        c["C5"] = "1";
        // The filter has the new row, too, and not the totals.
        Assert.Equal("A1:D5", (string?)T(c).Filter!.Attribute("ref"));
        Assert.Equal((Calc.Range("A1:D6"), "3000", "1600", "alatta"), (T(c).Area, c["D6"], c["J2"], c["A10"]));
    }

    [Fact]
    public void TheLastRowIsOnlyEmptied()
    {
        var c = Shop();
        c.Ed.DeleteTableRows(T(c), 1, 3);
        Assert.Equal(Calc.Range("A1:D2"), T(c).Area);
        Assert.Equal(("", "", "=B2*C2"), (c["A2"], c["B2"], c.Formula("D2")));
        Assert.Equal("refused.tableRows", Refused(() => c.Ed.DeleteTableRows(T(c), 0, 0)));
    }

    [Fact]
    public void AFilteredTableKeepsItsHiddenRows()
    {
        var c = Shop();
        c.Fill("H1", "x/x/x/x/x");
        Filter(c, 0, new FilterChoice { Values = ["szilva"] });
        Assert.Equal((true, true, false), (c.S.Cells.Props(1).Hidden, c.S.Cells.Props(2).Hidden, c.S.Cells.Props(3).Hidden));
        c.Ed.DeleteTableRows(T(c), 1, 1);
        Assert.Equal("szilva", c["A3"]);
        Assert.Equal((true, false, false), (c.S.Cells.Props(1).Hidden, c.S.Cells.Props(2).Hidden, c.S.Cells.Props(3).Hidden));
    }

    [Fact]
    public void TwoTablesOneBelowTheOther()
    {
        var c = Shop();
        c.Fill("A6", "X|Y|Z|W/1|2|3|4");
        c.Ed.MakeTable(c.S, Calc.Range("A6:D7"), true);
        Assert.Equal("Táblázat2", T(c, 1).Name);
        c["A5"] = "dió";
        Assert.Equal(5, T(c).Area.Rows);
        // Now they touch: typing cannot make the first one longer, but a new row can push the second one down.
        c["G1"] = "mellette";
        c["G2"] = "=SZUM(Táblázat2[Y])";
        c.Ed.InsertTableRows(T(c), 5, 1);
        Assert.Equal((Calc.Range("A1:D6"), Calc.Range("A7:D8"), "2", "mellette"), (T(c).Area, T(c, 1).Area, c["G2"], c["G1"]));
        Assert.Equal(["X", "Y", "Z", "W"], T(c, 1).Columns);
        _ = Again(c.Book, out _);
    }

    [Fact]
    public void ATableBelowThatWouldBeTornIsAReasonToRefuse()
    {
        var c = Shop();
        c["H2"] = "mellette";
        c.Fill("C7", "X|Y|Z/1|2|3");
        c.Ed.MakeTable(c.S, Calc.Range("C7:E8"), true);
        Assert.Equal("refused.tableBeside", Refused(() => c.Ed.InsertTableRows(T(c), 2, 1)));
        c["A5"] = "dió";
        c["A6"] = "mogyoró";
        Assert.Equal(6, T(c).Area.Rows);
        c.Ed.PasteText(c.S, new CellPos(6, 2), "új");
        Assert.Equal(6, T(c).Area.Rows);
        Assert.Equal("refused.tableOverlap", Refused(() => c.Ed.ResizeTable(T(c), Calc.Range("A1:D7"))));
        Assert.Equal((Calc.Range("A1:D6"), Calc.Range("C7:E8")), (T(c).Area, T(c, 1).Area));
        // With nothing beside the first one whole rows go, and the second one with them.
        c["H2"] = "";
        c.Ed.InsertTableRows(T(c), 2, 1);
        Assert.Equal((Calc.Range("A1:D7"), Calc.Range("C8:E9")), (T(c).Area, T(c, 1).Area));
    }

    [Fact]
    public void WholeRowsInsideATableGetItsFormulas()
    {
        var c = Shop();
        c.Ed.InsertRows(c.S, 2, 2);
        Assert.Equal((Calc.Range("A1:D6"), "=B3*C3", "=B4*C4", "=B5*C5"), (T(c).Area, c.Formula("D3"), c.Formula("D4"), c.Formula("D5")));
        c.Book.History.Undo();
        c.Ed.SetStyle(c.S, [Calc.Range("A1:D1")], new StyleChange { Bold = true });
        c.Ed.InsertRows(c.S, 1, 1);
        // Right under the header the new row must not look like the header.
        Assert.False(c.Book.Styles[c.S.StyleAt(1, 0)].Bold);
        Assert.Equal("=B2*C2", c.Formula("D2"));
    }

    // ---- What becomes of formulas ----

    [Fact]
    public void RenamingReachesEveryFormula()
    {
        var c = Shop();
        c.Ed.AddSheet(1);
        c.Ed.SetInput(c.Book.Sheets[1], 0, 0, "=SZUM(Táblázat1[Ár])");
        Name(c, "Árak", "Táblázat1[Ár]");
        c["D2"] = "=[@Ár]*[@Darab]";
        c["H1"] = "=SZUM(Árak)";
        c.Ed.RenameTable(T(c), "Bolt");
        Assert.Equal("=SZUM(Bolt[Ár])", c.Formula("A1", c.Book.Sheets[1]));
        Assert.Equal("600", c["H1"]);
        Assert.Contains("Bolt[[#This Row],[Ár]]", T(c).Xml.ToString());
        Assert.Equal("refused.nameTaken", Refused(() => c.Ed.RenameTable(T(c), "Árak")));
        Assert.Equal("refused.name", Refused(() => c.Ed.RenameTable(T(c), "A1")));
        Assert.Equal("refused.name", Refused(() => c.Ed.RenameTable(T(c), "két szó")));
        c.Ed.RenameTable(T(c), "BOLT");
        Assert.Equal("BOLT", T(c).Name);
        c.Book.History.Undo();
        c.Book.History.Undo();
        Assert.Equal("=SZUM(Táblázat1[Ár])", c.Formula("A1", c.Book.Sheets[1]));
        _ = Again(c.Book, out _);
    }

    [Fact]
    public void AnotherHeaderReachesEveryFormula()
    {
        var c = Shop();
        c["D2"] = "=[@Ár]*[@Darab]";
        c["F1"] = "=SZUM(Táblázat1[Ár])";
        c["B1"] = "Egységár";
        Assert.Equal(("=SZUM(Táblázat1[Egységár])", "600"), (c.Formula("F1"), c["F1"]));
        Assert.Contains("[Egységár]", T(c).Xml.ToString());
        Assert.Equal("200", c["D2"]);
        // An empty or repeated header gets a name of its own.
        c["C1"] = "Egységár";
        Assert.Equal(4, T(c).Columns.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        c["C1"] = "";
        Assert.NotEqual("", c["C1"]);
        Assert.Equal("200", c["D2"]);
    }

    [Fact]
    public void WhatIsDeletedIsAnErrorInTheFormulas()
    {
        var c = Shop();
        c["G1"] = "=SZUM(Táblázat1[Darab])";
        c["G2"] = "=SZUM(Táblázat1[[Ár]:[Darab]])";
        c["G3"] = "=SZUM(Táblázat1[Ár])";
        c.Ed.DeleteCols(c.S, 2, 1);
        Assert.Equal(("#REF!", "600", "600"), (c["F1"], c["F2"], c["F3"]));
        c.Book.History.Undo();
        Assert.Equal(("9", "609", "600"), (c["G1"], c["G2"], c["G3"]));
        c["G9"] = "=SZUM(Táblázat1[Ár])";
        c.Ed.DeleteRows(c.S, 0, 5);
        Assert.Empty(c.Book.Tables);
        Assert.Equal("#REF!", c["G4"]);
        Assert.DoesNotContain("Táblázat1", c.Formula("G4"));
        c.Book.History.Undo();
        Assert.Equal("600", c["G9"]);
        _ = Again(c.Book, out _);
    }

    [Fact]
    public void ATableBecomesAPlainListAgain()
    {
        var c = Shop();
        c.Ed.SetTotalsRow(T(c), true);
        c["D2"] = "=[@Ár]*[@Darab]";
        c["F1"] = "=SZUM(Táblázat1[Ár])";
        c.Ed.AddSheet(1);
        c.Ed.SetInput(c.Book.Sheets[1], 0, 0, "=SZUM(Táblázat1[[Ár]:[Darab]])");
        Name(c, "Árak", "Táblázat1[Ár]");
        Filter(c, 0, new FilterChoice { Values = ["alma"] });
        c.Ed.MakePlain(T(c), true);
        Assert.Empty(c.Book.Tables);
        Assert.False(c.S.Cells.Props(2).Hidden);
        Assert.Equal(("=$B2*$C2", "=$B4*$C4", "=SZUM($B$2:$B$4)", "=SZUM(Munka1!$B$2:$C$4)"), (c.Formula("D2"), c.Formula("D4"), c.Formula("F1"), c.Formula("A1", c.Book.Sheets[1])));
        Assert.Equal(("200", "1200", "600", "2000", "600"), (c["D2"], c["D4"], c["F1"], c["D5"], c.Run("=SZUM(Árak)")));
        // The look has stayed as formats of the cells.
        var header = c.Book.Styles[c.S.StyleAt(0, 0)];
        Assert.True(header.Bold);
        Assert.NotNull(header.Fill);
        Assert.NotEqual(c.Book.Styles[c.S.StyleAt(1, 0)].Fill, c.Book.Styles[c.S.StyleAt(2, 0)].Fill);
        _ = Again(c.Book, out var file);
        Assert.DoesNotContain("tablePart", Part(file, "xl/worksheets/sheet1.xml"));
        c.Book.History.Undo();
        c.Book.History.Undo();
        c.Book.History.Undo();
        Assert.Equal((1, 0), (c.Book.Tables.Count, c.S.StyleAt(0, 0)));
        c.Ed.MakePlain(T(c), false);
        Assert.Equal(0, c.S.StyleAt(0, 0));
    }

    [Fact]
    public void ATableGetsAnotherSize()
    {
        var c = Shop();
        c["G1"] = "=SZUM(Táblázat1[Darab])";
        c.Fill("A5", "Összesen");
        c.Ed.ResizeTable(T(c), Calc.Range("A1:D5"));
        Assert.Equal(5, T(c).Area.Rows);
        c.Ed.ResizeTable(T(c), Calc.Range("A1:B3"));
        Assert.Equal((Calc.Range("A1:B3"), "#REF!"), (T(c).Area, c["G1"]));
        c.Ed.ResizeTable(T(c), Calc.Range("A1:E4"));
        Assert.Equal(["Név", "Ár", "Darab", "Érték", "Oszlop5"], T(c).Columns);
        Assert.Equal("Oszlop5", c["E1"]);
        Assert.Equal("refused.tableResize", Refused(() => c.Ed.ResizeTable(T(c), Calc.Range("A2:E4"))));
        _ = Again(c.Book, out _);
        for (var i = 0; i < 3; i++)
        {
            c.Book.History.Undo();
        }
        Assert.Equal((Calc.Range("A1:D4"), "9"), (T(c).Area, c["G1"]));
    }

    [Fact]
    public void ACopyOfTheSheetHasATableOfItsOwn()
    {
        var c = Shop();
        c["D2"] = "=[@Ár]*[@Darab]";
        c["F1"] = "=SZUM(Táblázat1[Ár])";
        c.Ed.DuplicateSheet(c.S);
        Assert.Equal(["Táblázat1", "Táblázat2"], c.Book.Tables.Select(t => t.Name));
        var copy = c.Book.Sheets[1];
        c.Ed.SetInput(copy, 1, 1, "1000");
        Assert.Equal(("1500", "=SZUM(Táblázat2[Ár])", "600"), (Calc.Text(copy.ValueAt(0, 5)), c.Formula("F1", copy), c["F1"]));
        var again = Again(c.Book, out _);
        Assert.Equal(2, again.Tables.Select(t => t.Id).Distinct().Count());
        c.Book.History.Undo();
        c.Book.History.Undo();
        Assert.Single(c.Book.Tables);
    }

    // ---- The look ----

    [Fact]
    public void AStripedTableHasStripes()
    {
        var c = Shop();
        StyleChange? Look(string a1) => Calc.At(a1) is var (r, col) ? c.S.TableLooks.At(r, col) : null;
        Assert.True(Look("A1")!.Bold);
        Assert.NotNull(Look("A1")!.Fill);
        Assert.NotEqual(Look("A2")!.Fill, Look("A3")?.Fill);
        Assert.Equal(Look("A2")!.Fill, Look("A4")!.Fill);
        Assert.Null(Look("A5"));
        // The own format of a cell counts more.
        c.Ed.SetStyle(c.S, [Calc.Range("A2")], new StyleChange { Fill = 0xFF0000 });
        Assert.Equal(c.Book.Styles[c.S.StyleAt(1, 0)].Fill, c.S.LookAt(1, 0).Fill);
        // Stripes are counted by the rows that can be seen.
        Filter(c, 0, new FilterChoice { Values = ["alma", "szilva"] });
        Assert.NotEqual(Look("A2")!.Fill, Look("A4")?.Fill);
        c.Ed.SetTableDress(T(c), new TableDress(null));
        Assert.Null(Look("A1"));
        c.Ed.SetTableDress(T(c), new TableDress("TableStyleDark3", false, true, true, true));
        var again = Again(c.Book, out _);
        Assert.Equal(new TableDress("TableStyleDark3", false, true, true, true), TableDress.Of(again.Tables[0]));
    }

    [Fact]
    public void EveryBuiltInStyleCanBeRead()
    {
        var names = Enumerable.Range(1, 21).Select(i => "TableStyleLight" + i).Concat(Enumerable.Range(1, 28).Select(i => "TableStyleMedium" + i)).Concat(Enumerable.Range(1, 11).Select(i => "TableStyleDark" + i));
        foreach (var name in names)
        {
            var c = Shop();
            c.Ed.SetTableDress(T(c), new TableDress(name));
            var header = c.S.LookAt(0, 0);
            var body = c.S.LookAt(1, 0);
            Assert.True(header.Bold, name);
            foreach (var s in new[] { header, body, c.S.LookAt(2, 0) })
            {
                Rgb back = s.Fill ?? new Rgb(0xFFFFFF), ink = s.Color ?? Rgb.Black;
                Assert.True(Rgb.Contrast(back, ink) >= 2.9, $"{name}: {back} {ink}");
            }
        }
    }

    // ---- The filter of a table ----

    [Fact]
    public void ATableHasAFilterOfItsOwn()
    {
        var c = Shop();
        c.Fill("H1", "Más/1/2");
        c.Ed.ToggleFilter(c.S, Calc.Range("H1:H3"));
        Assert.NotNull(c.S.FilterArea);
        c.Ed.ToggleFilter(c.S, Calc.Range("B2"));
        Assert.Null(T(c).Filter);
        Assert.NotNull(c.S.FilterArea);
        c.Ed.ToggleFilter(c.S, Calc.Range("B2"));
        Assert.Equal("A1:D4", (string?)T(c).Filter!.Attribute("ref"));
        Assert.NotNull(c.S.FilterArea);
    }

    /// <summary>Tried with Excel: it does not open a file in which the filter of the sheet lies over a table.</summary>
    [Fact]
    public void TheFilterOfTheSheetNeverLiesOverATable()
    {
        var c = new Calc("hu-HU").Fill("A1", "Bevásárlás/minden hétre/Név|Ár/alma|100/körte|200");
        c.Ed.MakeTable(c.S, Calc.Range("A3:B5"), true);
        Assert.Equal("refused.filterTable", Refused(() => c.Ed.ToggleFilter(c.S, Calc.Range("A1"))));
        Assert.Equal("refused.filterTable", Refused(() => c.Ed.ToggleFilter(c.S, Calc.Range("A1:B5"))));
        // A table that grows over a filtered list takes its filter away, and shows what was hidden.
        c.Fill("D3", "Szín/zöld/sárga/zöld");
        c.Ed.ToggleFilter(c.S, Calc.Range("D3:D6"));
        c.Ed.SetFilter(c.S, c.S.FilterArea!.Value, null, 0, new FilterChoice { Values = ["zöld"] });
        Assert.True(c.S.Cells.Props(4).Hidden);
        c.Ed.ResizeTable(T(c), Calc.Range("A3:D6"));
        Assert.Null(c.S.FilterArea);
        Assert.False(c.S.Cells.Props(4).Hidden);
        Again(c.Book, out _);
        c.Book.History.Undo();
        Assert.Equal(Calc.Range("D3:D6"), c.S.FilterArea);
        Assert.True(c.S.Cells.Props(4).Hidden);
    }

    [Fact]
    public void SortingATableLeavesTheTotalsBelow()
    {
        var c = Shop();
        c.Ed.SetTotalsRow(T(c), true);
        c.Ed.Sort(c.S, c.Ed.Region(c.S, Calc.Range("B2")), [new Matrix.Sheets.Editing.SortKey(1, true)], true);
        Assert.Equal(("szilva", "alma", "Összesen", "2000"), (c["A2"], c["A4"], c["A5"], c["D5"]));
    }
}
