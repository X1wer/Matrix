// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using Matrix.Common.Editing;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Matrix.Sheets.Vba;
using Matrix.Sheets.Vba.Run;
using Xunit;
using Module = Matrix.Tests.VbaSample.Module;

namespace Matrix.Tests;

/// <summary>What the last review of the macros before 0.4 has found. What the sheets of copied cells do was measured with Excel (excel/macros-last.txt).</summary>
public class VbaLastTests
{
    private static string Row(Calc c, int row, int cols) => string.Join(",", Enumerable.Range(0, cols).Select(i => Calc.Text(c.S.ValueAt(row, i))));

    private static string Col(Calc c, int col, int rows) => string.Join(",", Enumerable.Range(0, rows).Select(i => Calc.Text(c.S.ValueAt(i, col))));

    private static Calc Sample() => new Calc().Fill("A1", "Név|Hely|Érték|Nap/a|x|3|10/b|y|5|20/c|x|7|30/a|y|9|40/b|x|11|50/c|y|13|60");

    /// <summary>What a pivot table shows; or why the macro was stopped.</summary>
    private static string Shown(Calc c, string body)
    {
        try
        {
            VbaTry.Do(c, body);
        }
        catch (VbaStoppedException e)
        {
            return "stopped " + e.Problem.Key;
        }
        return string.Join("/", c.S.Pivots.All.Select(p => string.Join("/", Enumerable.Range(p.Full.Row1, p.Full.Rows).Select(r => string.Join("|", Enumerable.Range(p.Full.Col1, p.Full.Cols).Select(k => Calc.Text(c.S.ValueAt(r, k))))))));
    }

    private const string Kim = "Set p = ThisWorkbook.PivotCaches.Create(1, Range(\"A1:D7\")).CreatePivotTable(Range(\"H3\"), \"Kim\")\np.PivotFields(\"Név\").Orientation = 1\np.AddDataField p.PivotFields(\"Érték\")\n";

    // ---- Copying ----

    /// <summary>A whole row or column copied into another workbook is there once, and not again and again up to the edge of the sheet.</summary>
    [Theory]
    [InlineData("Workbooks(\"B.xlsx\").Worksheets(1).Rows(1).Copy Rows(3)")]
    [InlineData("Workbooks(\"B.xlsx\").Worksheets(1).Rows(1).Copy\nRows(3).Insert")]
    [InlineData("Workbooks(\"B.xlsx\").Worksheets(1).Rows(1).Copy\nRows(3).PasteSpecial xlPasteValues")]
    public void AWholeRowOfAnotherWorkbookComesOnce(string body)
    {
        var s = new SelfStarter(VbaTry.Whole(body));
        s.Beside["B.xlsx"] = (new Calc().Fill("A1", "a|b|c|d"), true);
        s.Run();
        Assert.Equal("a,b,c,d,,,,,,", Row(s.C, 2, 10));
    }

    /// <summary>The same without any macro: that is what "paste" does in the window (WorkbookViewModel.PasteWith).</summary>
    [Fact]
    public void AWholeColumnOfAnotherWorkbookComesOnce()
    {
        var (from, to) = (new Calc().Fill("A1", "a/b/c/d"), new Calc());
        var clip = from.Ed.Copy(from.S, Calc.Range("A:A"));
        to.Ed.Paste(clip.For(to.Book), to.S, Calc.Range("C:C"), new PasteHow());
        Assert.Equal("a,b,c,d,,,,,,", Col(to, 2, 10));
        Assert.Equal(4, to.S.UsedArea.Row2 + 1);
    }

    /// <summary>Copied cells cannot be put into the middle of themselves, as in Excel, and then nothing has moved; before or after them they can, and beside them the others go to the right.</summary>
    [Theory]
    [InlineData("Range(\"A1:A3\").Copy\nRange(\"A2\").Insert", null)]
    [InlineData("Range(\"A1:B3\").Copy\nRange(\"B2\").Insert", null)]
    [InlineData("Range(\"A1:B2\").Copy\nRange(\"A2\").Insert xlToRight", null)]
    [InlineData("Rows(\"1:3\").Copy\nRows(2).Insert", null)]
    [InlineData("Range(\"A1:A3\").Copy\nRange(\"A1\").Insert", "1,2,3,4,5,6,7,8,9,,,")]
    [InlineData("Range(\"A1:A3\").Copy\nRange(\"A4\").Insert", "1,2,3,1,2,3,4,5,6,7,8,9")]
    public void CopiedCellsAreNotPutIntoTheMiddleOfThemselves(string body, string? wanted)
    {
        var c = new Calc().Fill("A1", "1|11/2|12/3|13/4|14/5|15/6|16/7|17/8|18/9|19");
        var before = Calc.State(c.Book);
        Assert.Equal(wanted is null ? ["1004"] : ["0"], VbaTry.Do(c, "On Error Resume Next\n" + body + "\nMsgBox Err.Number"));
        if (wanted is null)
        {
            Assert.Equal(before, Calc.State(c.Book));
        }
        else
        {
            Assert.Equal(wanted, Col(c, 0, 12));
        }
    }

    /// <summary>What ends copying in Excel ends it here: other looks, clearing, sorting and the like, but neither writing nor colours.</summary>
    [Theory]
    [InlineData("Range(\"F1\") = 5|Range(\"F1\").Formula = \"=1+1\"|Range(\"F1\").Interior.Color = 255|Range(\"F1\").Font.Color = 255|Range(\"F1\").Interior.ColorIndex = xlNone|Range(\"F1\").Borders(9).Color = 255|Rows(12).RowHeight = 30|Columns(9).Hidden = True|Range(\"H1\").Select|Range(\"H1\").PasteSpecial|ActiveSheet.Paste Range(\"H1\")|Range(\"B1:B9\").Replace \"s\", \"t\"|Range(\"A1\").Calculate|Range(\"H3\").AddComment \"x\"|Range(\"G1\").Characters(1, 1).Font.Color = 255", 1)]
    [InlineData("Range(\"F1\").ClearContents|Range(\"F1\").Clear|Range(\"F1\").ClearFormats|Range(\"F1\").Font.Bold = True|Range(\"F1\").Font.Size = 20|Range(\"F1\").NumberFormat = \"0.0\"|Range(\"F1\").HorizontalAlignment = xlCenter|Range(\"F1\").WrapText = True|Range(\"F1\").Borders(9).LineStyle = xlContinuous|Range(\"F1\").Locked = False|Range(\"F1\").Style = \"Normal\"|Range(\"H8:H9\").Merge|Range(\"H8:H9\").UnMerge|Range(\"B1:B9\").Sort Range(\"B1\")|Range(\"B1\").AutoFill Range(\"B1:B2\")|Range(\"B1:B3\").FillDown|Range(\"C1:C2\") = 5: Range(\"A1:A3\").Copy: Range(\"C1:C2\").RemoveDuplicates 1|Range(\"A1:A3\").AutoFilter 1, \"1\"|Rows(15).Delete|Range(\"A1\").Copy Range(\"I1\")|Range(\"G1\").Cut Range(\"G2\")|Application.Calculate|ActiveSheet.Calculate|ActiveSheet.PageSetup.LeftHeader = \"x\"|Range(\"A1\").Rows.Group|ActiveSheet.Protect|Range(\"G1\").Characters(1, 1).Font.Bold = True", 0)]
    public void WhatEndsCopying(string steps, int mode)
    {
        foreach (var step in steps.Split('|'))
        {
            var c = new Calc().Fill("A1", "1|s1/2|s2/3|s3/4|s4/5|s5/6|s6/7|s7/8|s8/9|s9").Fill("G1", "abc");
            Assert.Equal([step + " " + mode], VbaTry.Do(c, "Range(\"A1:A3\").Copy\n" + step + "\nMsgBox \"" + step.Replace("\"", "\"\"", StringComparison.Ordinal) + " \" & Application.CutCopyMode"));
        }
    }

    /// <summary>Excel copies by the place: what was written into the cells since then is what is pasted; what was pasted before stays.</summary>
    [Theory]
    [InlineData("Range(\"D1\").PasteSpecial", "77")]
    [InlineData("ActiveSheet.Paste Range(\"D1\")", "77")]
    [InlineData("Range(\"D1\").PasteSpecial xlPasteValues", "77")]
    [InlineData("Range(\"D1\").Insert", "77")]
    [InlineData("Range(\"B1\").Copy\nRange(\"A1\") = 8\nRange(\"D1\").PasteSpecial xlPasteValues", "16")]
    [InlineData("Range(\"D1\").PasteSpecial\nRange(\"A1\") = 78\nRange(\"D2\").PasteSpecial", "77")]
    public void WhatIsPastedIsWhatStandsThere(string paste, string pasted)
    {
        var c = new Calc();
        VbaTry.Do(c, "Range(\"A1\") = 5\nRange(\"B1\").Formula = \"=A1*2\"\nRange(\"A1\").Copy\nRange(\"A1\") = 77\n" + paste);
        Assert.Equal(pasted, c["D1"]);
    }

    /// <summary>On another sheet it does not matter in which row or column the copied cells stood: only their shape says where the others go.</summary>
    [Theory]
    [InlineData("D4:F4", "D4", true)]
    [InlineData("D4:D6", "D1", false)]
    [InlineData("D4", "D4", true)]
    public void OnAnotherSheetTheShapeDecides(string from, string to, bool isDown)
    {
        var c = new Calc();
        VbaTry.Do(c, $"Range(\"{from}\").Value = 7\nRange(\"{from}\").Copy\nWorksheets.Add After:=Worksheets(1)\nRange(\"{to}\") = \"x\"\nRange(\"{to}\").Insert");
        var sheet = c.Book.Sheets[1];
        var x = sheet.Cells.In(Area.Whole).Single(k => Calc.Text(sheet.ValueAt(k.Row, k.Col)) == "x");
        var (row, col) = Calc.At(to);
        Assert.Equal(isDown, x.Row > row && x.Col == col);
    }

    /// <summary>Copied cells are put in between only once, and not at all when they were pasted before; then it is an empty row.</summary>
    [Fact]
    public void CopiedCellsArePutInBetweenOnce()
    {
        var c = new Calc().Fill("A1", "1/2/3/4/5/6/7/8/9");
        VbaTry.Do(c, "Rows(2).Copy\nRows(10).PasteSpecial\nRange(\"F1\") = 5\nRows(4).Insert");
        Assert.Equal("1,2,3,,4,5,6,7,8,9,2", Col(c, 0, 11));
        VbaTry.Do(c, "Rows(2).Copy\nRows(6).Insert\nRows(7).Insert");
        Assert.Equal("1,2,3,,4,2,,5,6,7,8,9,2", Col(c, 0, 13));
    }

    // ---- Pivot tables ----

    /// <summary>The columns of the list are other ones than when the table was made: it goes on showing the same field, or the macro stops, but it never says "Érték" above the numbers of "Nap".</summary>
    [Theory]
    [InlineData("Columns(2).Delete\np.RowGrand = False")]
    [InlineData("Columns(2).Delete\np.AddDataField p.PivotFields(\"Hely\")")]
    [InlineData("Columns(2).Delete\np.PivotFields(\"Hely\").Orientation = 2")]
    [InlineData("Columns(2).Delete\np.AddDataField p.PivotFields(\"Nap\")")]
    [InlineData("Set f = p.PivotFields(\"Hely\")\nColumns(2).Delete\np.RefreshTable\np.AddDataField f")]
    public void APivotTableOfAChangedListSaysNothingFalse(string then)
    {
        var said = Shown(Sample(), Kim + then);
        Assert.True(said is "stopped macro.vba.pivotOld" or "stopped macro.vba.error" || said.Contains("Sum of Érték", StringComparison.Ordinal) && said.Contains("a|12", StringComparison.Ordinal) && !said.Contains("Hely", StringComparison.Ordinal) && !said.Contains("Érték2", StringComparison.Ordinal), said);
    }

    /// <summary>Whoever holds one of the results of a pivot table holds that one, also when others come, go or change their places.</summary>
    [Theory]
    [InlineData("a.Orientation = 0\nb.Function = xlCount", "Row Labels|Count of Nap|Count of Hely/a|2|2/b|2|2/c|2|2/Grand Total|6|6")]
    [InlineData("a.Orientation = 0\nMsgBox b.Name\nb.Orientation = 0", "Row Labels|Count of Hely/a|2/b|2/c|2/Grand Total|6")]
    [InlineData("b.Position = 1\na.Function = xlMax", "Row Labels|Sum of Nap|Max of Érték|Count of Hely/a|50|9|2/b|70|11|2/c|90|13|2/Grand Total|210|13|6")]
    public void AResultOfAPivotTableStaysTheSameOne(string then, string wanted) =>
        Assert.Equal(wanted, Shown(Sample(), Kim + "p.AddDataField p.PivotFields(\"Nap\")\np.AddDataField p.PivotFields(\"Hely\")\nSet a = p.DataFields(1)\nSet b = p.DataFields(2)\n" + then));

    // ---- What can be saved ----

    /// <summary>No macro leaves a workbook that cannot be saved any more.</summary>
    [Theory]
    [InlineData("ActiveSheet.Name = \"a\" & Chr(1)")]
    [InlineData("ActiveSheet.Name = \"a\" & ChrW(&HD800)")]
    [InlineData("ThisWorkbook.Names.Add \"nev\", \"a\" & Chr(1)")]
    [InlineData("Range(\"A1\").Formula = \"=\"\"\" & Chr(1) & \"\"\"\"")]
    [InlineData("Range(\"A1\").Font.Name = \"A\" & Chr(1)")]
    [InlineData("Range(\"A1\").NumberFormat = \"\"\"\" & Chr(1) & \"\"\"0\"")]
    public void AWorkbookCanBeSavedAfterEveryMacro(string body)
    {
        var c = Sample();
        try
        {
            VbaTry.Do(c, body);
        }
        catch (VbaStoppedException e)
        {
            Assert.Equal("macro.vba.error", e.Problem.Key);
        }
        XlsxWriter.Verify(c.Book, XlsxWriter.Write(c.Book));
    }

    /// <summary>Without any macro: a text like "_x000D_", as badly converted lists have them, with one letter made bold in the middle of it.</summary>
    [Theory]
    [InlineData("a_x000D_b", 2, 1)]
    [InlineData("_x0041_", 0, 1)]
    public void ALetterOfAnOddTextIsMadeBold(string text, int start, int length)
    {
        var c = new Calc();
        c.Ed.SetValues(c.S, Calc.Range("A1"), (_, _) => text, null, accept: true);
        Assert.Equal(text, c["A1"]);
        c.Ed.SetLetters(c.S, 0, 0, start, length, new StyleChange { Bold = true });
        var file = XlsxWriter.Write(c.Book);
        Assert.Equal(text, new Calc(XlsxReader.Read(file, CultureInfo.GetCultureInfo("en-US")))["A1"]);
        XlsxWriter.Verify(c.Book, file);
    }

    // ---- Reading a project ----

    /// <summary>What a small file can say before anybody has agreed to anything does not hold up its opening: all macros that start by themselves look for the names in all modules.</summary>
    [Theory]
    [InlineData("names")]
    [InlineData("types")]
    public void ASmallFileCannotHoldUpItsOpening(string kind)
    {
        var project = kind == "names"
            ? VbaTry.Project(string.Concat(Enumerable.Range(0, 1_000).Select(i => "Public " + string.Join(",", Enumerable.Range(0, 100).Select(j => $"v{(i * 100) + j}")) + "\n")), [.. Enumerable.Range(0, 150).Select(i => new Module("M" + i, VbaModuleKind.Standard, "Sub Auto_Open()\nEnd Sub"))])
            : VbaTry.Project("Sub Auto_Open()\n" + string.Concat(Enumerable.Range(0, 150).Select(i => "Dim " + string.Join(",", Enumerable.Range(0, 1_000).Select(j => $"a{(i * 1000) + j} As Q")) + "\n")) + "End Sub", [.. Enumerable.Range(0, 1_500).Select(i => new Module("M" + i, VbaModuleKind.Standard, "'"))]);
        var report = VbaReport.Of(project);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var found = VbaSelfStarts.Of(new Calc().Book, project, report)!;
        Assert.NotEmpty(found.All);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(8), watch.Elapsed.ToString());
    }

    // ---- Variables that stay ----

    /// <summary>Where nothing was, or nothing is any more, nothing is forgotten either: a type with cells in it, a list of sheets that were let go of.</summary>
    [Theory]
    [InlineData("Type T\nhol As Range\nn As Long\nEnd Type\nPublic t1 As T\nPublic n As Long\nSub Auto_Open()\nn = 1\nEnd Sub", "t1.n = t1.n + 1\nMsgBox t1.n", "1")]
    [InlineData("Public lapok(3) As Worksheet\nSub Auto_Open()\nSet lapok(1) = Worksheets(1)\nSet lapok(1) = Nothing\nEnd Sub", "MsgBox lapok(1) Is Nothing", "True")]
    public void NothingIsNotForgotten(string standard, string change, string said)
    {
        var s = new SelfStarter(standard, "Private Sub Worksheet_Change(ByVal Target As Range)\n" + change + "\nEnd Sub");
        s.Open();
        s.Type("A1", "x");
        Assert.Equal([said], s.Said);
    }

    /// <summary>A thing that a variable of a module held when the last macro was over, and is let go of now: its end is told (as in Excel), or the macro stops, but it is not passed over in silence.</summary>
    [Theory]
    [InlineData("Set k = Nothing")]
    [InlineData("Set k = New Klass")]
    public void TheEndOfAThingIsNotPassedOver(string change)
    {
        Module[] klass = [new Module("Klass", VbaModuleKind.Class, "Private Sub Class_Terminate()\nRange(\"C1\") = Range(\"C1\") + 1\nEnd Sub")];
        var s = new SelfStarter("Public k As Klass\nSub Auto_Open()\nSet k = New Klass\nEnd Sub", "Private Sub Worksheet_Change(ByVal Target As Range)\nApplication.EnableEvents = False\n" + change + "\nApplication.EnableEvents = True\nEnd Sub", others: klass);
        s.Open();
        try
        {
            s.Type("A1", "x");
        }
        catch (VbaStoppedException e)
        {
            Assert.Equal("macro.vba.forgotten", e.Problem.Key);
            return;
        }
        Assert.Equal("1", s.C["C1"]);
    }

    // ---- Pages ----

    /// <summary>The number of the first page may be below zero, or very large; the file only knows numbers without a sign.</summary>
    [Theory]
    [InlineData(-3)]
    [InlineData(0)]
    [InlineData(40_000)]
    public void AnOddNumberOfTheFirstPage(int number)
    {
        var c = Sample();
        VbaTry.Do(c, "ActiveSheet.PageSetup.FirstPageNumber = " + number);
        var file = XlsxWriter.Write(c.Book);
        PreservationTests.AssertValid(file);
        Assert.Equal(number, PageSettings.Of(XlsxReader.Read(file, CultureInfo.GetCultureInfo("en-US")).Sheets[0]).FirstNumber);
    }

    // ---- Tried in many ways ----

    private static string Checked(Calc c)
    {
        var said = "";
        byte[] file;
        try
        {
            file = XlsxWriter.Write(c.Book);
            XlsxWriter.Verify(c.Book, file);
        }
        catch (Exception e)
        {
            return " NOT SAVED " + e.GetType().Name + " " + e.Message;
        }
        try
        {
            PreservationTests.AssertValid(file);
        }
        catch (Exception e)
        {
            said += " INVALID " + e.Message.Replace("\n", " ")[..Math.Min(700, e.Message.Length)];
        }
        try
        {
            var again = XlsxReader.Read(file, CultureInfo.GetCultureInfo("en-US"));
            string a = Normal(c.Book), b = Normal(again);
            if (a != b)
            {
                var at = a.Zip(b).TakeWhile(x => x.First == x.Second).Count();
                said += " DIFFERS " + a[Math.Max(0, at - 40)..Math.Min(a.Length, at + 80)] + " <> " + b[Math.Max(0, at - 40)..Math.Min(b.Length, at + 80)];
            }
        }
        catch (Exception e)
        {
            said += " NOT READ " + e.GetType().Name + e.Message;
        }
        return said;
    }

    private static string Normal(Workbook b) => string.Join("\n", b.Sheets.Select(s => s.Name + "\n" + string.Join(";", s.Cells.In(Area.Whole).Where(x => !x.Cell.IsBlank).Select(x => $"{A1.Cell(x.Row, x.Col)}={x.Cell.Formula?.FileText(x.Row, x.Col)}|{Calc.Text(s.ValueAt(x.Row, x.Col))}")) + "\n" + string.Join(";", s.Merges.Select(m => A1.Range(m))) + "\n" + string.Join(";", s.Notes.All.Select(n => n.At + " " + n.Text))
        + "\n" + string.Join(";", Drawing.Of(s).Select(d => $"{d.Name} {d.Kind} {d.From} {d.To}")))) + "\n" + string.Join(";", b.Names.Select(n => n.Name + n.Text));

    /// <summary>Letters no file can hold, and those that look like the signs of a file, in every place a macro can put a text: afterwards the workbook can be saved, and says the same.</summary>
    [Fact]
    public void WhateverAMacroWritesCanBeSaved()
    {
        string[] odd = ["Chr(1) & \"x\"", "ChrW(&HD800) & \"x\"", "\"_x0041_\"", "\"x\" & ChrW(&HFFFF)", "\"a\" & Chr(13) & \"b\"", "\"a\" & Chr(10) & \"b\"", "\" x \"", "\"x\" & Chr(9) & \"y\"", "\"&amp;<b>\"", "\"]]>\"", "ChrW(&HD83D) & ChrW(&HDE00)", "\"x\" & ChrW(&H2028)", "\"[a]#'@\""];
        string[] ways =
        [
            "ThisWorkbook.Names.Add {0}, 1", "ThisWorkbook.Names.Add \"nev\", {0}", "ActiveSheet.Name = {0}", "ActiveSheet.Name = {0}\nRange(\"F1\").Formula = \"=A1\"\nThisWorkbook.Names.Add \"nev\", Range(\"A1\")\nActiveSheet.PageSetup.PrintArea = \"A1:B2\"", "Range(\"A1\").NumberFormat = \"\"\"\" & {0} & \"\"\"0\"", "Range(\"A1\").Font.Name = {0}", "Range(\"C1\") = {0}\nSet p = ThisWorkbook.PivotCaches.Create(1, Range(\"A1:D7\")).CreatePivotTable(Range(\"H3\"), \"Kim\")\np.PivotFields(\"Név\").Orientation = 1\np.AddDataField p.PivotFields(3)",
            "Range(\"A2\") = {0}\nSet p = ThisWorkbook.PivotCaches.Create(1, Range(\"A1:D7\")).CreatePivotTable(Range(\"H3\"), \"Kim\")\np.PivotFields(\"Név\").Orientation = 1\np.AddDataField p.PivotFields(3)\np.PivotFields(\"Név\").PivotItems(1).Visible = False", Kim + "p.DataFields(1).Caption = {0}", "Set p = ThisWorkbook.PivotCaches.Create(1, Range(\"A1:D7\")).CreatePivotTable(Range(\"H3\"), {0})\np.PivotFields(\"Név\").Orientation = 1\np.AddDataField p.PivotFields(3)",
            "ActiveSheet.Name = {0}\n" + Kim, "ActiveSheet.Name = {0}\nSet c = ActiveSheet.ChartObjects.Add(1, 1, 200, 200).Chart\nc.SetSourceData Range(\"A1:C7\")", "Range(\"A2\") = {0}\nSet c = ActiveSheet.ChartObjects.Add(1, 1, 200, 200).Chart\nc.SetSourceData Range(\"A1:C7\")", "Range(\"A1:D7\").AutoFilter 1, {0}", "Range(\"A2\") = {0}\nRange(\"A1:D7\").AutoFilter 1, Array({0}, \"b\"), 7", "Range(\"A2\").AddComment {0}", "Range(\"A2\") = {0}\nRange(\"A2\").Characters(1, 1).Font.Bold = True", "Range(\"F1\").Formula = \"=\"\"\" & {0} & \"\"\"\"", "ActiveSheet.PageSetup.CenterHeader = {0}\nActiveSheet.PageSetup.FirstPage.LeftFooter.Text = {0}", "Range(\"F1\").Formula = \"=\"\"q\"\"\"\nRange(\"F1\").Replace \"q\", {0}",
        ];
        var found = new List<string>();
        foreach (var way in ways)
        {
            foreach (var o in odd)
            {
                var c = Sample();
                string end;
                try
                {
                    VbaTry.Do(c, string.Format(CultureInfo.InvariantCulture, way, o));
                    end = "ran" + Checked(c);
                }
                catch (VbaStoppedException e)
                {
                    end = "stopped " + e.Problem.Key + " " + string.Join(",", e.Problem.Args) + " " + e.InnerException?.Message.Split('\n')[0];
                }
                catch (Exception e)
                {
                    end = "THROWN " + e;
                }
                if (end != "ran" && !end.StartsWith("stopped", StringComparison.Ordinal))
                {
                    found.Add($" {o} IN {way.Replace("\n", " : ")} => {end.Replace("\n", " ")[..Math.Min(500, end.Length)]}");
                }
            }
        }
        Assert.True(found.Count == 0, string.Join("\n", found));
    }

    /// <summary>Steps, groups, additions, joining and taking back in any order: undoing and doing again lead to the same states, and a position always means the same state.</summary>
    [Fact]
    public void StepsOfAnySortLeadToTheSameStates()
    {
        for (var seed = 0; seed < 500; seed++)
        {
            var r = new Random(seed);
            var h = new History();
            var doc = new List<int>();
            var next = 1;
            var states = new Dictionary<long, string>();
            string State() => string.Join(",", doc);
            void Check(string what)
            {
                if (!h.IsRunning)
                {
                    if (states.TryGetValue(h.Position, out var known))
                    {
                        Assert.True(known == State(), $"{seed} {what}: position {h.Position} was {known}, is {State()}");
                    }
                    states[h.Position] = State();
                }
            }
            void Put()
            {
                var (v, at) = (next++, r.Next(doc.Count + 1));
                h.Do(() => doc.Insert(at, v), () => doc.RemoveAt(at));
            }
            Check("begin");
            for (var i = 0; i < 40; i++)
            {
                var what = r.Next(9);
                switch (what)
                {
                    case 0 or 1:
                        h.Run("a", Put);
                        break;
                    case 2:
                        h.Undo();
                        break;
                    case 3:
                        h.Redo();
                        break;
                    case 4 when h.CanUndo:
                        h.Extend(Put);
                        break;
                    case 5 or 6:
                        // An edit and what it sets off.
                        h.Run("edit", Put);
                        var (since, stays) = (h.LastNumber, State());
                        var n = r.Next(1, 5);
                        for (var k = 0; k < n; k++)
                        {
                            h.StartGroup("macro");
                            for (var j = r.Next(3); j > 0; j--)
                            {
                                h.Run("x", Put);
                            }
                            if (r.Next(5) == 0)
                            {
                                h.CancelGroup();
                            }
                            else if (h.EndGroup() && r.Next(3) == 0)
                            {
                                h.Extend(Put);
                            }
                            if (what == 5)
                            {
                                h.Join(since);
                            }
                            Check("macro");
                        }
                        if (r.Next(2) == 0)
                        {
                            h.TakeBack(since);
                            Assert.Equal(stays, State());
                            Assert.Equal("edit", h.UndoName);
                        }
                        else
                        {
                            h.Join(since);
                            if (State() != stays)
                            {
                                h.Undo();
                                Assert.True(stays == State(), $"{seed}: {stays} is {State()}");
                                Assert.Equal("edit", h.UndoName);
                                h.Redo();
                            }
                        }
                        break;
                    case 7:
                        h.MarkSaved();
                        break;
                }
                Check(what.ToString(CultureInfo.InvariantCulture));
            }
        }
    }

    private static readonly string[] Kinds =
    [
        // Charts
        "Set co = ActiveSheet.ChartObjects.Add({n}, {n}, {p}, {p})", "Set co = ActiveSheet.ChartObjects({i})", "Set co = ActiveSheet.ChartObjects(ActiveSheet.ChartObjects.Count)", "Set sh = ActiveSheet.Shapes.AddChart2(201, {ct}, {n}, {n}, {p}, {p})", "co.Chart.ChartType = {ct}", "co.Chart.SetSourceData {r}", "co.Chart.SetSourceData {r}, {i}", "Set s = co.Chart.SeriesCollection.NewSeries", "Set s = co.Chart.SeriesCollection({i})", "s.Values = {r}", "s.XValues = {r}", "s.Name = {c}", "s.Name = {t}", "s.Values = Array(1, 2.5, -3)", "s.XValues = Array(\"a\", 2, \"c\")", "s.XValues = \"\"", "s.Name = \"\"",
        "s.ChartType = {ct}", "s.AxisGroup = {i}", "s.Delete", "s.HasDataLabels = {b}", "s.ApplyDataLabels", "s.Format.Fill.ForeColor.RGB = {x}", "s.Format.Line.ForeColor.RGB = {x}", "s.Points({i}).Format.Fill.ForeColor.RGB = {x}", "s.Trendlines.Add {tr}", "s.Trendlines(1).Delete", "co.Chart.HasTitle = {b}", "co.Chart.ChartTitle.Text = {t}", "co.Chart.HasLegend = {b}", "co.Chart.Legend.Position = -4107", "co.Chart.PlotBy = {i}", "co.Chart.HasDataTable = {b}", "co.Chart.Axes({i}).HasTitle = {b}", "co.Chart.Axes({i}).AxisTitle.Text = {t}", "co.Chart.Axes(2).MinimumScale = {n}", "co.Chart.Axes(2).MaximumScale = {n}", "co.Chart.Axes(2).MajorUnit = {n}", "co.Chart.Axes(2).MinimumScaleIsAuto = True", "co.Chart.Axes({i}).HasMajorGridlines = {b}", "co.Chart.Axes({i}, 2).HasMajorGridlines = {b}", "co.Chart.SetElement 201", "co.Chart.SetElement 100", "co.Delete", "co.Left = {n}", "co.Width = {p}", "co.Placement = {i}", "co.Name = {t}", "co.BringToFront", "co.Visible = {b}", "co.Chart.Parent.Name = {t}",
        // Shapes
        "Set h = ActiveSheet.Shapes.AddShape({sh}, {n}, {n}, {p}, {p})", "Set h = ActiveSheet.Shapes({i})", "Set h = ActiveSheet.Shapes.AddTextbox(1, {n}, {n}, {p}, {p})", "Set k = ActiveSheet.Shapes.AddConnector({i}, {n}, {n}, {n}, {n})", "Set h = ActiveSheet.Shapes.AddLine({n}, {n}, {n}, {n})", "h.TextFrame2.TextRange.Text = {t}", "h.TextFrame2.TextRange.Font.Size = {n}", "h.TextFrame2.TextRange.Font.Bold = {b}", "h.Fill.ForeColor.RGB = {x}", "h.Fill.Visible = {b}", "h.Fill.Transparency = 0.5", "h.Line.Visible = {b}", "h.Line.Weight = {i}", "h.Line.DashStyle = 4", "h.Line.EndArrowheadStyle = {i}", "h.Rotation = {n}", "h.Flip {b01}", "h.ZOrder {b01}", "h.Delete", "h.Name = {t}", "h.AutoShapeType = {sh}", "h.Left = {n}", "h.Height = {p}", "h.LockAspectRatio = {b}", "h.AlternativeText = {t}", "h.Visible = {b}", "h.Placement = {i}", "k.ConnectorFormat.BeginConnect h, {i}", "k.ConnectorFormat.EndConnect h, {i}", "k.ConnectorFormat.BeginDisconnect", "k.RerouteConnections", "k.ConnectorFormat.Type = {i}", "Set h = ActiveSheet.Shapes.Range(Array(1, 2)).Group", "h.Ungroup", "Set h = h.GroupItems({i})", "h.TextFrame.HorizontalAlignment = -4108", "h.TextFrame2.TextRange.ParagraphFormat.Alignment = {i}",
        // Cells and sheets
        "{c}.Value = {t}", "{c}.Value = {n}", "{r}.Value = {n}", "{c}.Formula = \"=SUM(K1:L3)*2\"", "{r}.Formula = \"=$K$30+K31\"", "{r}.ClearContents", "{r}.Clear", "Rows({i}).Delete", "Rows({i}).Insert", "Columns({i}).Delete", "Columns({i}).Insert", "{r}.Insert", "{r}.Delete", "{r}.Copy {c}", "{r}.Cut {c}", "{r}.Copy", "{c}.PasteSpecial", "{c}.PasteSpecial -4163, 2, True, True", "ActiveSheet.Paste", "{c}.Insert", "{r}.Merge", "{r}.UnMerge", "{r}.Sort {c}, {i}", "{r}.AutoFilter 1, \"a\"", "{r}.AutoFilter", "ActiveSheet.ShowAllData", "{r}.RemoveDuplicates 1", "{r}.Interior.Color = {x}", "{r}.Borders.LineStyle = 1", "{r}.NumberFormat = \"0.00\"", "{r}.Font.Size = {i}", "{c}.AddComment {t}", "{r}.ClearComments", "{r}.Style = \"Good\"", "ActiveSheet.Name = {t}", "Worksheets.Add", "Worksheets({i}).Activate", "Worksheets({i}).Delete", "ActiveSheet.Copy After:=Worksheets(1)", "ActiveSheet.Move Before:=Worksheets(1)", "ActiveSheet.Visible = {b}", "ThisWorkbook.Names.Add \"nev{i}\", {r}", "ThisWorkbook.Names(\"nev{i}\").Delete", "{r}.Rows.Hidden = {b}", "{r}.Rows.Group", "{r}.Replace \"a\", \"b\"", "{c}.Characters(1, 1).Font.Bold = True", "{r}.FillDown",
        // Paper and window
        "ActiveSheet.PageSetup.PrintArea = {r}.Address", "ActiveSheet.PageSetup.CenterHeader = {t}", "ActiveSheet.PageSetup.Orientation = {i}", "ActiveSheet.PageSetup.Zoom = False", "ActiveSheet.PageSetup.FitToPagesTall = {i}", "ActiveSheet.PageSetup.PrintTitleRows = \"$1:$2\"", "ActiveSheet.HPageBreaks.Add {c}", "ActiveSheet.VPageBreaks.Add {c}", "ActiveSheet.ResetAllPageBreaks", "{c}.Select", "ActiveWindow.FreezePanes = {b}", "ActiveWindow.SplitRow = {i}", "ActiveWindow.View = {i}", "ActiveSheet.PageSetup.DifferentFirstPageHeaderFooter = {b}", "ActiveSheet.PageSetup.FirstPage.CenterHeader.Text = {t}",
        // Pivot tables
        "Set p = ThisWorkbook.PivotCaches.Create(1, Range(\"A1:D7\")).CreatePivotTable({c}, \"Kim{i}\")", "Set p = ActiveSheet.PivotTables({i})", "p.PivotFields(\"Név\").Orientation = {i}", "p.PivotFields(\"Hely\").Orientation = {i}", "p.AddDataField p.PivotFields(\"Érték\")", "p.AddDataField p.PivotFields(\"Érték\"), {t}, -4112", "p.PivotFields(\"Név\").PivotItems(\"a\").Visible = {b}", "p.RefreshTable", "p.RowGrand = {b}", "p.PivotFields(\"Hely\").Position = {i}", "p.ClearTable",
    ];

    private static string Line(Random r)
    {
        string text = Kinds[r.Next(Kinds.Length)];
        string Cell() => $"Range(\"{(char)('A' + r.Next(9))}{r.Next(1, 20)}\")";
        string Any(string key) => key switch
        {
            "n" => (r.Next(5) == 0 ? r.Next(-50, 900) : r.Next(1, 200)).ToString(CultureInfo.InvariantCulture), "p" => r.Next(1, 300).ToString(CultureInfo.InvariantCulture), "i" => r.Next(1, 5).ToString(CultureInfo.InvariantCulture), "b" => r.Next(2) == 0 ? "True" : "False", "b01" => r.Next(2).ToString(CultureInfo.InvariantCulture),
            "ct" => new[] { "51", "52", "53", "57", "4", "65", "5", "-4120", "1", "76", "-4169", "74", "72", "-4151", "81", "82", "58" }[r.Next(17)], "tr" => new[] { "-4132", "3, 3", "6, , 2", "5" }[r.Next(4)], "x" => r.Next(0xFFFFFF).ToString(CultureInfo.InvariantCulture), "sh" => r.Next(1, 140).ToString(CultureInfo.InvariantCulture),
            "t" => new[] { "\"a\"", "\"új 'név\"", "\"<&>\"", "\"=1+1\"", "\"x\" & Chr(10) & \"y\"", "\"\"", "\"Érték\"", "\"A1\"" }[r.Next(8)], "c" => Cell(), "r" => $"Range(\"{(char)('A' + r.Next(4))}{r.Next(1, 7)}:{(char)('A' + r.Next(5))}{r.Next(1, 12)}\")", _ => "",
        };
        return System.Text.RegularExpressions.Regex.Replace(text, "\\{([a-z0-9]+)\\}", m => Any(m.Groups[1].Value));
    }

    [Fact]
    public void RandomMacrosCanBeSavedAndUndone()
    {
        var (from, to) = Environment.GetEnvironmentVariable("MATRIX_LONG")?.Split('x')[0].Split('-') is { } asked ? (int.Parse(asked[0], CultureInfo.InvariantCulture), int.Parse(asked[^1], CultureInfo.InvariantCulture)) : (1, 40);
        var found = new List<string>();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (var seed = from; seed <= to && watch.Elapsed < TimeSpan.FromMinutes(4); seed++)
        {
            var r = new Random(seed);
            // What cannot be done at all is left out one by one, so that the rest is tried.
            List<string> body = [];
            var some = r.Next(1, 8);
            if ((some & 1) != 0)
            {
                body.AddRange(["Set co = ActiveSheet.ChartObjects.Add(10, 10, 300, 200)", r.Next(2) == 0 ? "co.Chart.SetSourceData Range(\"A1:C7\")" : "co.Chart.ChartType = 4", "Set s = co.Chart.SeriesCollection.NewSeries", "s.Values = Range(\"C2:C7\")"]);
            }
            if ((some & 2) != 0)
            {
                body.AddRange(["Set h = ActiveSheet.Shapes.AddShape(1, 300, 10, 60, 60)", "Set h = ActiveSheet.Shapes.AddShape(9, 400, 10, 60, 60)", "Set k = ActiveSheet.Shapes.AddConnector(2, 10, 10, 50, 50)", "k.ConnectorFormat.BeginConnect h, 1"]);
            }
            if ((some & 4) != 0)
            {
                body.AddRange(["Set p = ThisWorkbook.PivotCaches.Create(1, Range(\"A1:D7\")).CreatePivotTable(Range(\"H3\"), \"Kim\")", "p.PivotFields(\"Név\").Orientation = 1", "p.AddDataField p.PivotFields(\"Érték\")"]);
            }
            body.AddRange(Enumerable.Range(0, r.Next(4, 25)).Select(_ => Line(r)).Where(l => ((some & 1) != 0 || !l.Contains("co", StringComparison.Ordinal) && !l.StartsWith("s.", StringComparison.Ordinal)) && ((some & 2) != 0 || !l.StartsWith("h.", StringComparison.Ordinal) && !l.StartsWith("k.", StringComparison.Ordinal)) && ((some & 4) != 0 || !l.StartsWith("p.", StringComparison.Ordinal))));
            string end = "";
            for (var round = 0; round < 30; round++)
            {
                var c = Sample();
                var text = "Dim co, s, h, k, p, sh\nOn Error Resume Next\n" + string.Join("\n", body);
                var before = Calc.State(c.Book);
                var file0 = XlsxWriter.Write(c.Book);
                try
                {
                    VbaTry.Do(c, text, limits: new MacroLimits { Time = TimeSpan.FromSeconds(20), StepTime = TimeSpan.FromSeconds(20) });
                }
                catch (VbaStoppedException e)
                {
                    if (Calc.State(c.Book) != before)
                    {
                        end = "STOPPED BUT CHANGED " + VbaTry.Said(e.Problem);
                        break;
                    }
                    if (e.Problem.Key == "macro.stop.other")
                    {
                        end = "OTHER " + VbaTry.Said(e.Problem) + e.InnerException;
                        break;
                    }
                    if (e.Problem.Line - 3 is >= 0 and var at && at < body.Count)
                    {
                        body.RemoveAt(at);
                        continue;
                    }
                    if (e.Problem.Key == "macro.vba.pivotEmpty")
                    {
                        body.RemoveAll(b => b.Contains("CreatePivotTable", StringComparison.Ordinal));
                        continue;
                    }
                    end = "";
                    break;
                }
                catch (Xunit.Sdk.XunitException e)
                {
                    end = "REFUSED " + e.Message;
                    break;
                }
                string after;
                try
                {
                    after = Calc.State(c.Book);
                }
                catch (Exception e)
                {
                    end = "STATE " + e.Message;
                    break;
                }
                end = Checked(c);
                if (c.Book.History.CanUndo && c.Book.History.UndoName == "undo.macro")
                {
                    c.Book.History.Undo();
                    if (Calc.State(c.Book) != before)
                    {
                        end += " UNDO";
                    }
                    var differ = PreservationTests.Differences(file0, XlsxWriter.Write(c.Book), "xl/styles.xml");
                    if (differ.Count > 0)
                    {
                        end += " UNDONE FILE " + string.Join(",", differ);
                    }
                    c.Book.History.Redo();
                    if (Calc.State(c.Book) != after)
                    {
                        end += " REDO";
                    }
                    if (end.Length == 0 && Checked(c) is { Length: > 0 } then)
                    {
                        end += " AFTER REDO" + then;
                    }
                }
                break;
            }
            if (end.Length > 0)
            {
                found.Add($"#{seed} {end[..Math.Min(end.Length, 1500)]}\n    " + string.Join("\n    ", body));
            }
        }
        Assert.True(found.Count == 0, string.Join("\n", found));
    }
}
