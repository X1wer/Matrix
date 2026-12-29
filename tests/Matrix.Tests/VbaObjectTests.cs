// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Matrix.Sheets.Vba.Run;
using Xunit;

namespace Matrix.Tests;

/// <summary>
/// Charts, shapes, pivot tables and paper in macros of Excel. What each statement gives is held against Excel in macros-by-excel.zip ("charts-*", "shapes-*", "pivots-*", "pages-*"); here is
/// what cannot be seen there: that everything goes back in one step, that protection holds, and that what is not known is said.
/// </summary>
public class VbaObjectTests
{
    private const string List = "Név|Érték|Hely/a|1|x/b|2|y/a|3|x/c|4|y";

    private static Calc Us() => new Calc().Fill("A1", List);

    private static Workbook Again(Calc c) => XlsxReader.Read(XlsxWriter.Write(c.Book), CultureInfo.GetCultureInfo("en-US"));

    /// <summary>Whatever a macro does with these things, one undo brings all of it back, and one redo all of it again.</summary>
    [Theory]
    [InlineData("With ActiveSheet.ChartObjects.Add(10, 10, 300, 200)\n.Name = \"D\"\n.Chart.ChartType = xlLine\n.Chart.SetSourceData Range(\"A1:B5\")\n.Chart.HasTitle = True\n.Chart.ChartTitle.Text = \"Cím\"\n.Chart.Axes(xlValue).MaximumScale = 10\n.Chart.SeriesCollection(1).Format.Line.ForeColor.RGB = 255\nEnd With")]
    [InlineData("Set s = ActiveSheet.Shapes.AddChart2(201, xlColumnClustered)\ns.Chart.SetSourceData Range(\"A1:B5\")\ns.Chart.SeriesCollection(1).Delete\ns.Delete")]
    [InlineData("Set s = ActiveSheet.Shapes.AddShape(msoShapeOval, 10, 10, 50, 40)\ns.Fill.ForeColor.RGB = 255\ns.Line.Weight = 3\ns.TextFrame2.TextRange.Text = \"szöveg\"\ns.Left = 100\ns.Rotation = 30\ns.Visible = False\ns.ZOrder msoSendToBack")]
    [InlineData("Set p = ActiveWorkbook.PivotCaches.Create(xlDatabase, Range(\"A1:C5\")).CreatePivotTable(Range(\"F3\"), \"P\")\np.PivotFields(\"Hely\").Orientation = xlRowField\np.AddDataField p.PivotFields(\"Érték\"), \"Össz\", xlSum\np.PivotFields(\"Név\").Orientation = xlColumnField\np.PivotFields(\"Hely\").PivotItems(\"y\").Visible = False")]
    [InlineData("With ActiveSheet.PageSetup\n.Orientation = xlLandscape\n.PrintArea = \"$A$1:$C$3\"\n.PrintTitleRows = \"$1:$1\"\n.LeftHeader = \"&P\"\n.Zoom = False\n.FitToPagesWide = 1\n.FitToPagesTall = False\n.LeftMargin = 20\nEnd With\nActiveSheet.HPageBreaks.Add Range(\"A3\")\nActiveWindow.View = xlPageBreakPreview\nActiveWindow.SplitRow = 1\nActiveWindow.FreezePanes = True")]
    public void OneUndoBringsAllOfItBack(string body)
    {
        var c = Us();
        var before = Calc.State(c.Book);
        VbaTry.Do(c, body);
        var after = Calc.State(c.Book);
        Assert.True(after != before || body.Contains("s.Delete", StringComparison.Ordinal));
        Assert.True(c.Book.History.CanUndo);
        c.Book.History.Undo();
        Assert.Equal(before, Calc.State(c.Book));
        c.Book.History.Redo();
        Assert.Equal(after, Calc.State(c.Book));
        _ = Again(c);
        // And when it fails at the end, nothing of it is there.
        c.Book.History.Undo();
        Assert.Equal("macro.vba.error", VbaTry.Fails(c, body + "\nWorksheets(\"Nincs\").Activate").Key);
    }

    [Fact]
    public void AChartIsThereAfterwards()
    {
        var c = Us();
        VbaTry.Do(c, "With ActiveSheet.ChartObjects.Add(10, 10, 300, 200)\n.Name = \"Dia\"\n.Chart.ChartType = xlBarClustered\n.Chart.SetSourceData Range(\"A1:B5\")\n.Chart.HasTitle = True\n.Chart.ChartTitle.Text = \"Címe\"\nEnd With");
        foreach (var book in new[] { c.Book, Again(c) })
        {
            var d = Assert.Single(Drawing.Of(book.Sheets[0]));
            Assert.Equal("Dia", d.Name);
            var chart = Matrix.Sheets.Charts.Chart.Of(book.Sheets[0], d)!;
            Assert.Equal("Címe", Matrix.Sheets.Charts.ChartData.Of(chart, book.Sheets[0]).Title);
            Assert.Equal(4, Matrix.Sheets.Charts.ChartData.Of(chart, book.Sheets[0]).Series[0].Values.Count);
        }
    }

    /// <summary>What a protected sheet forbids the user it forbids a macro, too.</summary>
    [Theory]
    [InlineData("ActiveSheet.ChartObjects.Add 1, 1, 100, 100")]
    [InlineData("ActiveSheet.Shapes.AddShape 1, 1, 1, 50, 50")]
    [InlineData("ActiveSheet.Shapes(1).Delete")]
    [InlineData("ActiveSheet.Shapes(1).Left = 200")]
    [InlineData("ActiveSheet.Shapes(1).TextFrame.Characters.Text = \"x\"")]
    [InlineData("Set p = ActiveWorkbook.PivotCaches.Create(1, Range(\"A1:C5\")).CreatePivotTable(Range(\"F3\"))\np.AddDataField p.PivotFields(2)")]
    public void ProtectionHolds(string body)
    {
        var c = Us();
        VbaTry.Do(c, "ActiveSheet.Shapes.AddShape 1, 1, 1, 50, 50\nActiveSheet.Protect \"titok\"");
        var e = VbaTry.Fails(c, body);
        Assert.True(e.Key is "macro.vba.error" or "macro.stop.refused", VbaTry.Said(e));
        // "On Error Resume Next" gets nowhere either.
        var before = Calc.State(c.Book);
        try
        {
            VbaTry.Do(c, "On Error Resume Next\n" + body);
        }
        catch (VbaStoppedException)
        {
        }
        Assert.Equal(before, Calc.State(c.Book));
    }

    /// <summary>What this program cannot do is said, before it begins or at the place: never something else done instead.</summary>
    [Theory]
    [InlineData("ActiveSheet.Shapes.AddChart2 201, xl3DColumn")]
    [InlineData("ActiveSheet.ChartObjects.Add(1, 1, 100, 100).Chart.ChartType = xl3DPie")]
    [InlineData("ActiveSheet.ChartObjects.Add(1, 1, 100, 100).Chart.ChartStyle = 5")]
    [InlineData("ActiveSheet.Shapes.AddShape(1, 1, 1, 50, 50).Duplicate")]
    [InlineData("ActiveSheet.Shapes.AddShape(1, 1, 1, 50, 50).ThreeD.Visible = True")]
    [InlineData("ActiveSheet.Shapes.AddShape(1, 1, 1, 50, 50).Shadow.Visible = True")]
    [InlineData("ActiveSheet.PageSetup.PaperSize = 999")]
    [InlineData("ActiveWorkbook.PivotCaches.Create(1, Range(\"A1:C5\")).CreatePivotTable(Range(\"F3\")).CalculatedFields.Add \"x\", \"=Érték*2\"")]
    [InlineData("ActiveSheet.PivotTables(1).PivotFields(1).Slicers")]
    [InlineData("ActiveSheet.SlicerCaches")]
    public void WhatIsNotKnownIsSaid(string body)
    {
        var c = Us();
        var before = Calc.State(c.Book);
        var program = VbaTry.Read(c, VbaTry.Project(VbaTry.Whole(body)));
        if (program.CanRun)
        {
            var e = VbaTry.Fails(c, body);
            Assert.True(e.Key is "macro.vba.unsupported" or "macro.vba.error", VbaTry.Said(e));
        }
        else
        {
            Assert.All(program.Problems, p => Assert.True(p.Key is "macro.vba.unsupported" or "macro.vba.unknown" or "macro.vba.outside", VbaTry.Said(p)));
        }
        Assert.Equal(before, Calc.State(c.Book));
    }

    /// <summary>A pivot table without a value to sum up shows its fields in Excel; here there is no such thing, and the macro is told so at its end.</summary>
    [Fact]
    public void APivotTableNeedsAValueInTheEnd()
    {
        var c = Us();
        const string Begin = "Set p = ActiveWorkbook.PivotCaches.Create(1, Range(\"A1:C5\")).CreatePivotTable(Range(\"F3\"), \"Tábla\")\np.PivotFields(\"Hely\").Orientation = xlRowField\n";
        var e = VbaTry.Fails(c, Begin + "Range(\"Z1\") = 1");
        Assert.Equal(("macro.vba.pivotEmpty", "Tábla"), (e.Key, e.Args[0]));
        VbaTry.Do(c, Begin + "p.AddDataField p.PivotFields(\"Érték\")");
        Assert.Single(c.S.Pivots.All);
    }

    /// <summary>Excel arranges what it remembers of a list; here that is not there any more, so nothing is made of a list that has changed since.</summary>
    [Fact]
    public void AChangedListIsNotTakenForTheOldOne()
    {
        var c = Us();
        const string Make = "Set p = ActiveWorkbook.PivotCaches.Create(1, Range(\"A1:C5\")).CreatePivotTable(Range(\"F3\"), \"Tábla\")\np.AddDataField p.PivotFields(\"Érték\")\np.PivotFields(\"Hely\").Orientation = xlRowField";
        VbaTry.Do(c, Make);
        c["B2"] = "100";
        var e = VbaTry.Fails(c, "ActiveSheet.PivotTables(1).PivotFields(\"Név\").Orientation = xlColumnField");
        Assert.Equal(("macro.vba.pivotOld", "Tábla"), (e.Key, e.Args[0]));
        VbaTry.Do(c, "With ActiveSheet.PivotTables(\"Tábla\")\n.RefreshTable\n.PivotFields(\"Név\").Orientation = xlColumnField\nEnd With");
        Assert.Contains("103", c.S.Cells.In(c.S.Pivots.All.Single().Body).Select(x => Calc.Text(x.Cell.Value)));
    }

    /// <summary>What is put in before a table has its first value moves its list and its place; when the list itself is another one by then, that is said.</summary>
    [Fact]
    public void ATableThatWaitsMovesWithItsCells()
    {
        var c = Us();
        VbaTry.Do(c, "Set p = ActiveWorkbook.PivotCaches.Create(1, Range(\"A1:C5\")).CreatePivotTable(Range(\"F3\"), \"P\")\nColumns(1).Insert\nRows(1).Insert\np.PivotFields(\"Hely\").Orientation = xlRowField\np.AddDataField p.PivotFields(\"Érték\")");
        var t = c.S.Pivots.All.Single();
        Assert.Equal(new CellPos(3, 6), t.Body.TopLeft);
        Assert.Contains("10", c.S.Cells.In(t.Body).Select(x => Calc.Text(x.Cell.Value)));
        Assert.Equal("macro.vba.pivotOld", VbaTry.Fails(Us(), "Set p = ActiveWorkbook.PivotCaches.Create(1, Range(\"A1:C5\")).CreatePivotTable(Range(\"F3\"), \"P\")\nRows(3).Insert\np.AddDataField p.PivotFields(\"Érték\")").Key);
    }

    /// <summary>A field belongs to its table: another table has another column of the same number.</summary>
    [Fact]
    public void AFieldOfAnotherTableIsAnError()
    {
        var c = Us();
        c.Fill("J1", "X|Y/1|2/3|4");
        Assert.Equal("macro.vba.error", VbaTry.Fails(c, "Set p = ActiveWorkbook.PivotCaches.Create(1, Range(\"A1:C5\")).CreatePivotTable(Range(\"F3\"), \"P\")\nSet q = ActiveWorkbook.PivotCaches.Create(1, Range(\"J1:K3\")).CreatePivotTable(Range(\"M3\"), \"Q\")\nq.AddDataField p.PivotFields(\"Hely\")").Key);
    }

    /// <summary>Thousands that are begun and never finished: each looked through all the others for a name.</summary>
    [Fact]
    public void NotEndlesslyManyAreBegun()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        VbaTry.Fails(Us(), "Set k = ActiveWorkbook.PivotCaches.Create(1, Range(\"A1:C5\"))\nFor i = 1 To 5000\nk.CreatePivotTable Cells(1, 10 + i)\nNext", new MacroLimits { Time = TimeSpan.FromSeconds(4), StepTime = TimeSpan.FromSeconds(2) });
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(15), watch.Elapsed.ToString());
    }

    /// <summary>Hidden shapes, controls and what is grouped: counted like in Excel, and left as they are.</summary>
    [Fact]
    public void ForeignDrawingsAreLeftAsTheyAre()
    {
        var book = XlsxReader.Read(ShapeExcelTests.Workbook("groups"), CultureInfo.GetCultureInfo("hu-HU"));
        var ed = new Editor(book);
        var sheet = book.Sheets.First(s => Drawing.Of(s).Count > 0);
        var before = Calc.State(book);
        var said = new List<string>();
        var project = VbaTry.Project("Sub Proba()\nFor Each s In ActiveSheet.Shapes\nn = n + 1\nt = t & s.Name & s.Type & s.Visible\nNext\nMsgBox n\nEnd Sub");
        new Matrix.Sheets.Vba.Run.VbaRunner(ed, new Matrix.Sheets.Vba.Run.VbaCompiler(project, book).Compile(project.Modules[0], project.Modules[0].Procedures[0]), sheet, [Calc.Range("A1")]).RunAll(q =>
        {
            said.Add(q.Text);
            return null;
        });
        Assert.Equal([Drawing.Of(sheet).Count.ToString(CultureInfo.InvariantCulture)], said);
        Assert.Equal(before, Calc.State(book));
        Assert.False(book.History.CanUndo);
    }
}

/// <summary>Codes such as "E12" are texts. In text files and in what is pasted they became numbers once (12 with an exponent without digits before it): never again.</summary>
public class CodeTextTests
{
    private const string Rows = "Kód;Név;Ár\r\nE12;alma;5\r\nE5;körte;1E3\r\ne3;szilva;2,5E+2\r\nD7;dió;.5E2\r\nE;a;E+5\r\n-E12;b;+E3\r\n";

    [Theory]
    [InlineData("hu-HU"), InlineData("en-US")]
    public void InATextFile(string language)
    {
        var culture = CultureInfo.GetCultureInfo(language);
        var book = Csv.Read(System.Text.Encoding.UTF8.GetBytes(Rows), culture, "Lap");
        var s = book.Sheets[0];
        string Text(int row, int col) => s.Cells.Get(row, col) is { Constant: { IsText: true } v } ? "'" + v.Text : Calc.Text(s.ValueAt(row, col));
        Assert.Equal(["'Kód", "'E12", "'E5", "'e3", "'D7", "'E", "'-E12"], Enumerable.Range(0, 7).Select(r => Text(r, 0)));
        Assert.Equal(("1000", "'E+5", "'+E3"), (Text(2, 2), Text(5, 2), Text(6, 2)));
    }

    [Fact]
    public void WhenPasted()
    {
        var c = new Calc("hu-HU");
        c.Ed.PasteText(c.S, new CellPos(0, 0), "E12\t5\r\nE5\t1E3\r\ne3\tE12");
        Assert.Equal(["E12", "E5", "e3"], Enumerable.Range(0, 3).Select(r => c.S.Cells.Get(r, 0)!.Constant).Select(v => v.IsText ? v.Text : "szám"));
        Assert.Equal(("5", "1000", "E12"), (c["B1"], c["B2"], c["B3"]));
        Assert.True(c.S.Cells.Get(2, 1)!.Constant.IsText);
    }

    [Fact]
    public void WhenPastedFromAWebPage()
    {
        var c = new Calc("hu-HU");
        c.Ed.PasteTable(c.S, new CellPos(0, 0), HtmlTable.Read("<table><tr><td>E12</td><td>5</td></tr><tr><td>E5</td><td>1E3</td></tr></table>")!);
        Assert.True(c.S.Cells.Get(0, 0)!.Constant is { IsText: true, Text: "E12" } && c.S.Cells.Get(1, 0)!.Constant is { IsText: true, Text: "E5" });
    }

    [Theory]
    [InlineData("E12"), InlineData("E5"), InlineData("e1"), InlineData("E+5"), InlineData("E-5"), InlineData(".E5"), InlineData(",E5"), InlineData("E12%")]
    public void WhenTyped(string text)
    {
        foreach (var language in new[] { "hu-HU", "en-US" })
        {
            var c = new Calc(language);
            c["A1"] = text;
            Assert.True(c.S.Cells.Get(0, 0)!.Constant.IsText, language + ": " + c["A1"]);
        }
    }
}
