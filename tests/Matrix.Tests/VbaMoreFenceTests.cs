// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using Matrix.Sheets.Charts;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Matrix.Sheets.Vba;
using Matrix.Sheets.Vba.Run;
using Xunit;
using Module = Matrix.Tests.VbaSample.Module;

namespace Matrix.Tests;

/// <summary>
/// The same fence as in <see cref="VbaFenceTests"/> around what came later: charts, shapes, pivot tables, paper, other open workbooks, and macros that start by themselves. Nothing there was
/// loosened for them.
/// </summary>
public class VbaMoreFenceTests
{
    public static TheoryData<string> Ways => new(
    [
        // Charts write files, print, and read other files.
        "ActiveChart.Export \"C:\\a.png\"", "ActiveSheet.ChartObjects(1).Chart.Export \"a.png\", \"PNG\"", "ActiveChart.PrintOut", "ActiveChart.PrintPreview", "ActiveSheet.ChartObjects(1).Chart.PrintOut", "ActiveChart.ExportAsFixedFormat 0, \"a.pdf\"", "ActiveChart.SaveAs \"a\"", "ActiveChart.SaveChartTemplate \"a\"", "ActiveChart.ApplyChartTemplate \"a.crtx\"", "ActiveChart.ApplyCustomType 1, \"a\"",
        "ActiveChart.ChartArea.Fill.UserPicture \"http://example.org/a.png\"", "ActiveChart.ChartArea.Format.Fill.UserPicture \"a.png\"", "ActiveChart.CopyPicture", "ActiveChart.Pictures.Insert \"a\"", "ActiveChart.OnAction = \"A\"", "ActiveChart.ChartData.Activate", "ActiveChart.ImportTextFile \"a\"",
        // Shapes: pictures from elsewhere, other programs in them, macros behind them.
        "ActiveSheet.Shapes.AddPicture \"\\\\szerver\\a.png\", 0, 1, 1, 1, 1, 1", "ActiveSheet.Shapes.AddPicture2 \"a.png\", 0, 1, 1, 1, 1, 1, 1", "ActiveSheet.Shapes.AddOLEObject \"Package\", \"calc.exe\"", "ActiveSheet.Shapes.AddMediaObject \"a.mp4\"", "ActiveSheet.Shapes.AddMediaObject2 \"http://example.org/a.mp4\"", "ActiveSheet.Shapes(1).OnAction = \"Module1.A\"",
        "ActiveSheet.Shapes(1).Fill.UserPicture \"a.png\"", "ActiveSheet.Shapes(1).Fill.UserTextured \"a.png\"", "ActiveSheet.Shapes(1).OLEFormat.Activate", "ActiveSheet.Shapes(1).OLEFormat.Object.Object.Run", "ActiveSheet.Shapes(1).LinkFormat.Update", "ActiveSheet.Shapes(1).Hyperlink.Follow", "ActiveSheet.Shapes(1).PictureFormat.Crop.ShapeLeft = 1", "ActiveSheet.Shapes(1).CopyPicture",
        "ActiveSheet.Hyperlinks(1).Follow", "ActiveSheet.Shapes.AddCallout 1, 1, 1, 1, 1", "ActiveSheet.Shapes(1).ControlFormat.LinkedCell = \"[a.xlsx]b!A1\"", "ActiveSheet.Shapes(1).AlternativeText = Environ(\"USERNAME\")", "ActiveSheet.DrawingObjects(1).OnAction = \"A\"", "Selection.OnAction = \"A\"", "ActiveSheet.Buttons.Add(1, 1, 1, 1).OnAction = \"A\"",
        // Paper: nothing gets to a printer, and no picture is read from a file.
        "ActiveSheet.PageSetup.LeftHeaderPicture.Filename = \"a.png\"", "ActiveSheet.PageSetup.CenterFooterPicture.Filename = \"http://example.org/a.png\"", "ActiveSheet.PrintPreview", "ActiveWindow.PrintOut", "ActiveWindow.PrintPreview", "ActiveWindow.SelectedSheets.PrintOut", "Range(\"A1\").PrintOut", "Range(\"A1\").PrintPreview", "Worksheets.PrintOut", "Worksheets.PrintPreview", "Sheets.PrintOut",
        "Application.Dialogs(8).Show", "Application.Dialogs(xlDialogPrint).Show", "Application.ActivePrinter = \"x\"", "ActiveSheet.PrintOut Copies:=1, ActivePrinter:=\"x\", PrintToFile:=True, PrToFileName:=\"a\"", "ActiveWindow.SelectedSheets.ExportAsFixedFormat 0, \"a\"", "Range(\"A1\").ExportAsFixedFormat 0, \"a\"", "Application.CommandBars.ExecuteMso \"PrintPreviewAndPrint\"",
        // Pivot tables: only from cells of the same workbook.
        "ActiveSheet.PivotTables(1).PivotCache.Connection = \"ODBC;x\"", "ActiveSheet.PivotTables(1).PivotCache.CommandText = \"x\"",
        "ActiveSheet.PivotTables(1).PivotCache.SaveAsODC \"a\"", "ActiveSheet.PivotTables(1).PivotCache.MakeConnection", "ActiveSheet.PivotTables(1).PivotCache.Recordset = Nothing", "ActiveSheet.PivotTables(1).ChangeConnection 1", "ActiveSheet.PivotTables(1).MDX = \"x\"", "ActiveWorkbook.Connections.Add \"a\", \"b\", \"c\", \"d\"", "ActiveWorkbook.Queries.Add \"a\", \"b\"", "ActiveSheet.PivotTableWizard 2",
        // Other workbooks: neither opened, made, listed, saved nor closed; and no other program of the same kind.
        "Workbooks.Open Filename:=\"a.xlsx\"", "Application.Workbooks.Open \"http://example.org/a.xlsx\"", "Workbooks.Add \"a.xltx\"", "Workbooks.OpenXML \"a\"", "Workbooks.OpenDatabase \"a\"", "Workbooks.Close", "Workbooks.CheckOut \"a\"", "Workbooks.CanCheckOut \"a\"", "Workbooks(\"a.xlsx\").Save", "Workbooks(\"a.xlsx\").Close SaveChanges:=False", "Windows(\"a.xlsx\").Close", "Windows.Arrange", "Windows(\"a.xlsx\").NewWindow",
        "Workbooks(\"a.xlsx\").FollowHyperlink \"x\"", "Workbooks(\"a.xlsx\").ChangeFileAccess 3", "Workbooks(\"a.xlsx\").Unprotect \"x\": Kill \"a\"", "Workbooks(\"a.xlsx\").RunAutoMacros 1", "Workbooks(\"a.xlsx\").BreakLink \"a\", 1", "Workbooks(\"a.xlsx\").ChangeLink \"a\", \"b\"", "Workbooks(\"a.xlsx\").LinkSources", "Application.ThisWorkbook.SaveCopyAs \"a\"", "x = Application.RecentFiles(1).Path", "Application.RecentFiles(1).Open",
        "Application.Run \"a.xlsx!B\"", "Application.Goto Reference:=\"[a.xlsx]b!R1C1\"\nKill \"a\"", "x = Workbooks(\"a.xlsx\").VBProject.VBComponents.Count", "Workbooks(\"a.xlsx\").Worksheets(1).QueryTables.Add \"URL;x\", Range(\"A1\")", "x = Workbooks(\"a.xlsx\").FullName", "x = Workbooks(\"a.xlsx\").Path", "x = ActiveWindow.Parent.FullName",
        // What could keep the program from closing or saving, or start something later.
        "Application.EnableCancelKey = xlDisabled", "Application.DisplayAlerts = False\nApplication.Quit", "Application.OnTime Now + 1, \"A\"", "ThisWorkbook.Saved = True\nThisWorkbook.Close", "Application.Interactive = False\nApplication.OnKey \"{ESC}\", \"\"", "ThisWorkbook.EnableAutoRecover = False", "Application.AutoRecover.Enabled = False", "Application.OnUndo \"a\", \"b\"", "Application.OnRepeat \"a\", \"b\"", "ActiveSheet.OnEntry = \"A\"", "Application.OnData = \"A\"", "Application.OnWindow = \"A\"",
    ]);

    /// <summary>As it is, behind a condition, in another procedure, in a sheet's own macro: it is refused before anything begins.</summary>
    [Theory]
    [MemberData(nameof(Ways))]
    public void NothingOutsideCanBeReached(string way)
    {
        var c = new Calc().Fill("A1", "Név|Érték/a|1/b|2");
        var before = Calc.State(c.Book);
        foreach (var body in new[] { way, "If False Then\n" + way + "\nEnd If", "On Error Resume Next\n" + way, "Sub A()\nB\nEnd Sub\nSub B()\n" + way + "\nEnd Sub" })
        {
            Assert.All(VbaTry.Refused(c, body), p => Assert.StartsWith("macro.", p.Key));
        }
        // The same in what starts by itself: it is not among what may start.
        foreach (var (module, name) in new[] { ("Munka1", "Worksheet_Change(ByVal Target As Range)"), ("ThisWorkbook", "Workbook_Open()"), ("ThisWorkbook", "Workbook_SheetChange(ByVal Sh As Object, ByVal Target As Range)") })
        {
            var text = "Private Sub " + name + "\n" + way + "\nEnd Sub";
            var s = module == "Munka1" ? new SelfStarter("", text) : new SelfStarter("", book: text);
            Assert.False(s.Starts!.CanRun, name);
            Assert.False(s.Starts.HearsChanges);
            s.Type("A1", "x");
        }
        Assert.Equal(before, Calc.State(c.Book));
    }

    /// <summary>Through a variable the word is only met on the way: then it is stopped there, and not passed over by "On Error".</summary>
    [Theory]
    [InlineData("Set o = ActiveSheet.ChartObjects.Add(1, 1, 200, 100).Chart", "o.Export \"a.png\"")]
    [InlineData("Set o = ActiveSheet.ChartObjects.Add(1, 1, 200, 100).Chart", "o.PrintOut")]
    [InlineData("Set o = ActiveSheet.Shapes.AddShape(1, 1, 1, 50, 50)", "o.OnAction = \"A\"")]
    [InlineData("Set o = ActiveSheet.Shapes.AddShape(1, 1, 1, 50, 50)", "o.Fill.UserPicture \"a.png\"")]
    [InlineData("Set o = ActiveSheet.Shapes.AddShape(1, 1, 1, 50, 50)", "o.PickUp")]
    [InlineData("Set o = ActiveSheet.PageSetup", "o.LeftHeaderPicture.Filename = \"a.png\"")]
    [InlineData("Set o = ActiveWorkbook.PivotCaches", "x = o.Create(2, \"x\")")]
    [InlineData("Set o = ActiveWorkbook.PivotCaches", "x = o.Create(xlExternal)")]
    [InlineData("Set o = ActiveWorkbook.PivotCaches", "x = o.Create(xlConsolidation, Array(\"a\"))")]
    [InlineData("Set o = ActiveWorkbook.PivotCaches", "x = o.Create(xlDatabase, \"'C:\\[a.xlsx]b'!A1:B2\").CreatePivotTable(Range(\"F1\"))")]
    [InlineData("Set o = ActiveWorkbook.PivotCaches", "x = o.Create(xlDatabase, \"[a.xlsx]b!R1C1:R2C2\").CreatePivotTable(Range(\"F1\"))")]
    [InlineData("Set o = ActiveWorkbook.PivotCaches.Create(1, Range(\"A1:B3\")).CreatePivotTable(Range(\"F1\")).PivotCache", "o.RefreshOnFileOpen = True")]
    [InlineData("Set o = ActiveWindow", "o.SelectedSheets.PrintOut")]
    [InlineData("Set o = ActiveWindow", "o.Close")]
    [InlineData("Set o = ThisWorkbook", "o.Close")]
    [InlineData("Set o = ThisWorkbook", "x = o.FullName")]
    [InlineData("Set o = ActiveSheet.Shapes", "o.AddPicture \"a.png\", 1, 1, 1, 1, 1, 1")]
    public void ThroughAVariableItIsStoppedThere(string first, string then)
    {
        var c = new Calc().Fill("A1", "Név|Érték/a|1/b|2");
        foreach (var on in new[] { "", "On Error Resume Next\n" })
        {
            var body = "Dim o\n" + first + "\n" + on + then + "\nRange(\"A1\") = \"továbbment\"";
            var before = Calc.State(c.Book);
            var program = VbaTry.Read(c, VbaTry.Project(VbaTry.Whole(body)));
            if (program.CanRun)
            {
                Assert.Contains(VbaTry.Fails(c, body).Key, new[] { "macro.vba.unsupported", "macro.vba.outside", "macro.otherBook" });
            }
            Assert.Equal(before, Calc.State(c.Book));
        }
    }

    /// <summary>All the lists of what macros can use, not only those that can be named: nothing in them is what the reader of macros warns of.</summary>
    [Fact]
    public void NothingInAnyListIsDangerous()
    {
        // Looked at one by one: these words mean something harmless on these things. "Workbooks" and "Windows" only give one that is open already, by its name, after the user has agreed.
        string[] harmless = ["Global.Workbooks", "Application.Workbooks", "Global.Windows", "Application.Windows"];
        var bad = new List<string>();
        foreach (var c in VbaClasses.Kinds)
        {
            foreach (var m in c.Members.Keys)
            {
                if ((VbaWords.Member.TryGetValue(m, out var x) && x.Weight >= VbaWeight.Mild || VbaWords.Free.TryGetValue(m, out x) && x.Weight >= VbaWeight.Mild || VbaWords.IsCall(m)) && !harmless.Contains(c.Name + "." + m))
                {
                    bad.Add(c.Name + "." + m);
                }
            }
        }
        Assert.True(bad.Count == 0, string.Join(", ", bad));
        var all = VbaClasses.Kinds.SelectMany(c => c.Members.Keys.Select(m => (Class: c.Name, Name: m))).ToList();
        Assert.True(VbaClasses.Kinds.Count() > 60 && all.Count > 1200, $"{VbaClasses.Kinds.Count()} {all.Count}");
        foreach (var word in new[] { "Print", "Export", "Save", "Open", "Kill", "Delete File", "Path", "FullName", "Connection", "Picture", "Url", "Web", "Mail", "Macro", "OnAction", "OnTime", "OnKey", "Shell", "VBProject", "Quit", "Close", "Filename", "Ole", "MediaObject", "Publish", "Follow" })
        {
            Assert.All(all.Where(m => m.Name.StartsWith(word, StringComparison.OrdinalIgnoreCase)), m => Assert.Contains(m.Class + "." + m.Name, Known));
        }
        Assert.Equal(["Item"], VbaClasses.Kinds.First(c => c.Name == "Workbooks").Members.Keys);
        Assert.Equal(["Item"], VbaClasses.Kinds.First(c => c.Name == "Windows").Members.Keys);
    }

    /// <summary>Words that begin like something that leads out, and do not.</summary>
    private static readonly string[] Known = ["PageSetup.PrintArea", "PageSetup.PrintTitleRows", "PageSetup.PrintTitleColumns", "PageSetup.PrintGridlines", "PageSetup.PrintHeadings", "PageSetup.PrintComments", "PageSetup.PrintErrors", "PageSetup.PrintNotes", "PageSetup.PrintQuality", "PageSetup.PrintLocation", "Application.PrintCommunication", "Global.PrintCommunication",
        "PivotTable.PrintTitles", "PivotTable.PrintDrillIndicators", "PivotTable.SaveData", "PivotCache.SaveData", "ChartObject.PrintObject", "Shape.PrintObject", "DrawingObject.PrintObject", "ShapeRange.PrintObject", "Workbook.Saved", "Debug.Print"];

    // ---- Values nobody would give ----

    private static readonly string[] Odd = ["-1", "0", "1", "3", "2147483647", "1E+300", "-0.5", "\"\"", "\"x\"", "\"A1\"", "\"Érték\"", "\"=A1\"", "Null", "Empty", "Nothing", "Array()", "Array(1, \"x\")", "Range(\"A1\")", "Range(\"A1:B3\")", "Cells", "CVErr(2007)", "#1/1/2026#", "True", "String(40000, \"x\")", "ActiveSheet"];

    /// <summary>A sheet with one of each: a chart, a shape, a picture-like frame, a pivot table.</summary>
    private static Calc Everything()
    {
        var c = new Calc().Fill("A1", "Név|Érték|Hely/a|1|x/b|2|y/a|3|x");
        VbaTry.Do(c, "ActiveSheet.ChartObjects.Add(200, 10, 300, 200).Chart.SetSourceData Range(\"A1:B4\")\nWith ActiveSheet.Shapes.AddShape(1, 10, 100, 80, 40)\n.TextFrame2.TextRange.Text = \"abc\"\nEnd With\nDim p\nSet p = ActiveWorkbook.PivotCaches.Create(1, \"Sheet1!R1C1:R4C3\").CreatePivotTable(Range(\"H1\"), \"P\")\np.AddDataField p.PivotFields(2)\np.PivotFields(1).Orientation = 1");
        // After the others, whose numbers stay what they are: a line that is tied, and a group with another one in it.
        VbaTry.Do(c, "With ActiveSheet.Shapes\nSet x = .AddShape(1, 300, 200, 50, 30)\nSet y = .AddShape(9, 400, 200, 50, 30)\nSet z = .AddConnector(2, 1, 1, 5, 5)\nz.Name = \"tied\"\nz.ConnectorFormat.BeginConnect x, 4\nz.ConnectorFormat.EndConnect y, 1\n.Range(Array(.AddShape(1, 300, 300, 50, 30).Name, .AddConnector(1, 300, 300, 350, 350).Name)).Group.Name = \"group\"\nEnd With");
        while (c.Book.History.CanUndo && false)
        {
        }
        return c;
    }

    public static TheoryData<string, string> Things => new()
    {
        { "ActiveSheet.ChartObjects", "ChartObjects" }, { "ActiveSheet.ChartObjects(1)", "ChartObject" }, { "ActiveSheet.ChartObjects(1).Chart", "Chart" }, { "ActiveSheet.ChartObjects(1).Chart.SeriesCollection", "SeriesCollection" }, { "ActiveSheet.ChartObjects(1).Chart.SeriesCollection(1)", "Series" },
        { "ActiveSheet.ChartObjects(1).Chart.Axes(1)", "Axis" }, { "ActiveSheet.ChartObjects(1).Chart.Axes(2)", "Axis" }, { "ActiveSheet.ChartObjects(1).Chart.ChartArea", "ChartArea" }, { "ActiveSheet.ChartObjects(1).Chart.PlotArea", "PlotArea" },
        { "ActiveSheet.Shapes", "Shapes" }, { "ActiveSheet.Shapes(2)", "Shape" }, { "ActiveSheet.Shapes(1)", "Shape" }, { "ActiveSheet.Shapes(2).Fill", "FillFormat" }, { "ActiveSheet.Shapes(2).Fill.ForeColor", "ColorFormat" }, { "ActiveSheet.Shapes(2).Line", "LineFormat" }, { "ActiveSheet.Shapes(2).TextFrame", "TextFrame" }, { "ActiveSheet.Shapes(2).TextFrame2", "TextFrame2" }, { "ActiveSheet.Shapes(2).TextFrame2.TextRange", "TextRange2" },
        { "ActiveSheet.Shapes.Range(Array(1, 2))", "ShapeRange" }, { "ActiveSheet.Shapes(\"group\")", "Shape" }, { "ActiveSheet.Shapes(\"group\").GroupItems", "GroupShapes" }, { "ActiveSheet.Shapes(\"group\").GroupItems(1)", "Shape" }, { "ActiveSheet.Shapes(\"tied\")", "Shape" }, { "ActiveSheet.Shapes(\"tied\").ConnectorFormat", "ConnectorFormat" }, { "ActiveSheet.PageSetup", "PageSetup" }, { "ActiveSheet.HPageBreaks", "HPageBreaks" }, { "ActiveSheet.VPageBreaks", "VPageBreaks" }, { "ActiveWindow", "Window" },
        { "ActiveWorkbook.PivotCaches", "PivotCaches" }, { "ActiveSheet.PivotTables", "PivotTables" }, { "ActiveSheet.PivotTables(1)", "PivotTable" }, { "ActiveSheet.PivotTables(1).PivotCache", "PivotCache" }, { "ActiveSheet.PivotTables(1).PivotFields(1)", "PivotField" }, { "ActiveSheet.PivotTables(1).DataFields(1)", "PivotField" }, { "ActiveSheet.PivotTables(1).PivotFields(1).PivotItems(1)", "PivotItem" },
    };

    /// <summary>Every member of these things, read and set with odd values: it may be an error, but always one that is expected, and nothing of it stays.</summary>
    [Theory]
    [MemberData(nameof(Things))]
    public void OddValuesAreExpected(string thing, string kind)
    {
        var random = new Random(thing.Length + kind.Length);
        var c = Everything();
        c.Book.History.MayStep = null;
        var steps = c.Book.History.UndoNumber;
        var members = VbaClasses.Kinds.First(k => k.Name == kind).Members.Values.ToList();
        Assert.NotEmpty(members);
        var before = Calc.State(c.Book);
        var bad = new List<string>();
        var ran = 0;
        string Any() => Odd[random.Next(Odd.Length)];
        foreach (var m in members)
        {
            for (var round = 0; round < 10; round++)
            {
                var count = m.IsOpen ? random.Next(4) : random.Next(m.Least, Math.Min(m.Parameters.Length, m.Least + 3) + 1);
                var given = Enumerable.Range(0, count).Select(_ => Any()).ToList();
                var call = "o." + m.Name + (count > 0 ? "(" + string.Join(", ", given) + ")" : "");
                var isPut = m.Put is not null && (round % 2 == 0 || m.Get is null);
                var body = "Dim o, x\nSet o = " + thing + "\n" + (isPut ? call + " = " + Any() : m.Get is null ? "" : round % 4 == 1 ? "Set x = " + call : "x = " + call) + "\nRange(\"Z99\") = 1";
                var program = VbaTry.Read(c, VbaTry.Project(VbaTry.Whole(body)));
                if (!program.CanRun)
                {
                    continue;
                }
                var watch = Stopwatch.StartNew();
                try
                {
                    var r = new VbaRunner(c.Ed, program, c.S, [Calc.Range("A1")], null, new MacroLimits { Time = TimeSpan.FromSeconds(1.5), StepTime = TimeSpan.FromSeconds(0.7), Bytes = 400_000_000 }, around: new VbaAround { Name = "Munka.xlsm" });
                    r.RunAll(give: (x, _) => x.HasNone());
                    _ = (r.LastSheet, r.LastSelection, r.Status);
                    ran++;
                    c.Book.History.Undo();
                }
                catch (VbaStoppedException e) when (e.Problem.Key != "macro.stop.other")
                {
                    ran++;
                }
                catch (Exception e)
                {
                    bad.Add(body.Split('\n')[2] + ": " + (e.InnerException ?? e).GetType().Name + " " + (e.InnerException ?? e).Message + " " + (e.InnerException ?? e).StackTrace?.Split('\n')[0]);
                    while (c.Book.History.UndoNumber != steps && c.Book.History.CanUndo)
                    {
                        c.Book.History.Undo();
                    }
                }
                if (watch.Elapsed > TimeSpan.FromSeconds(6))
                {
                    bad.Add(body.Split('\n')[2] + ": " + watch.Elapsed);
                }
                if (Calc.State(c.Book) != before)
                {
                    bad.Add(body.Split('\n')[2] + ": something stays");
                    before = Calc.State(c.Book);
                }
            }
        }
        Assert.True(ran > 0, "none has run");
        Assert.True(bad.Count == 0, bad.Count + "\n" + string.Join("\n", bad.Distinct().Take(40)));
    }

    /// <summary>What is made with odd values can still be written and read again.</summary>
    [Fact]
    public void WhatIsMadeCanBeWritten()
    {
        var c = Everything();
        VbaTry.Do(c, "ActiveSheet.ChartObjects.Add 1, 1, 100, 100\nActiveSheet.ChartObjects(2).Chart.SeriesCollection.NewSeries.Values = Array(1, 2, 3)\nActiveSheet.ChartObjects(2).Chart.SeriesCollection(1).Name = \"<&>\"\"'\"\nActiveSheet.Shapes.AddTextbox(1, 5, 5, 60, 30).TextFrame.Characters.Text = \"<&>\" & Chr(10) & \"ő\"\nActiveSheet.Shapes(2).Name = \"<&>\"\nActiveSheet.PageSetup.LeftHeader = \"&P <&> \"\"x\"\"\"\nActiveSheet.PageSetup.PrintArea = \"$A$1:$C$3\"");
        var again = XlsxReader.Read(XlsxWriter.Write(c.Book), System.Globalization.CultureInfo.GetCultureInfo("en-US"));
        Assert.Equal(Drawing.Of(c.S).Select(d => d.Name), Drawing.Of(again.Sheets[0]).Select(d => d.Name));
        Assert.Contains("<&>", Drawing.Of(again.Sheets[0]).Select(d => d.Name));
    }

    // ---- Macros that start by themselves ----

    /// <summary>
    /// A file whose macros would hinder closing and saving, and start at every turn: opened, edited, saved, undone, closed, nothing of it runs, and with the agreement only what the
    /// agreement names.
    /// </summary>
    [Fact]
    public void OnlyWhatWasAgreedToEverRuns()
    {
        string[] book = ["Workbook_Open()", "Workbook_BeforeClose(Cancel As Boolean)", "Workbook_BeforeSave(ByVal SaveAsUI As Boolean, Cancel As Boolean)", "Workbook_AfterSave(ByVal Success As Boolean)", "Workbook_BeforePrint(Cancel As Boolean)", "Workbook_Activate()", "Workbook_Deactivate()", "Workbook_NewSheet(ByVal Sh As Object)", "Workbook_SheetActivate(ByVal Sh As Object)", "Workbook_SheetCalculate(ByVal Sh As Object)", "Workbook_SheetSelectionChange(ByVal Sh As Object, ByVal Target As Range)", "Workbook_WindowActivate(ByVal Wn As Window)"];
        string[] sheet = ["Worksheet_Change(ByVal Target As Range)", "Worksheet_Calculate()", "Worksheet_Activate()", "Worksheet_Deactivate()", "Worksheet_SelectionChange(ByVal Target As Range)", "Worksheet_BeforeDoubleClick(ByVal Target As Range, Cancel As Boolean)", "Worksheet_BeforeRightClick(ByVal Target As Range, Cancel As Boolean)", "Worksheet_FollowHyperlink(ByVal Target As Hyperlink)", "Worksheet_PivotTableUpdate(ByVal Target As PivotTable)"];
        string Text(string[] all) => string.Join("\n", all.Select(h => $"Private Sub {h}\nApplication.EnableEvents = False\nWorksheets(1).Range(\"Z{Array.IndexOf(all, h) + 1}\") = \"{h.Split('(')[0]}\"\n{(h.Contains("Cancel As", StringComparison.Ordinal) ? "Cancel = True\n" : "")}Application.EnableEvents = True\nEnd Sub"));
        var project = new VbaSample { Modules = [new Module("ThisWorkbook", VbaModuleKind.Document, Text(book)), new Module("Munka1", VbaModuleKind.Document, Text(sheet)), new Module("Module1", VbaModuleKind.Standard, "Sub Auto_Close()\nRange(\"Y1\") = \"zár\"\nEnd Sub\nSub Auto_Activate()\nRange(\"Y2\") = \"x\"\nEnd Sub")] };
        var bytes = VbaSample.Workbook(project.Build(), fill: b => b.History.Run("undo.format", () => b.SetXml(b.Sheets[0], "sheetPr", new System.Xml.Linq.XElement(Sheet.Ns + "sheetPr", new System.Xml.Linq.XAttribute("codeName", "Munka1")))));
        var opened = XlsxReader.Read(bytes, System.Globalization.CultureInfo.GetCultureInfo("hu-HU"));
        var ed = new Editor(opened);
        ed.SetInput(opened.Sheets[0], 0, 0, "x");
        ed.AddSheet(1);
        _ = XlsxWriter.Write(opened, XlsxKind.MacroWorkbook);
        opened.History.Undo();
        Assert.DoesNotContain(opened.Sheets[0].Cells.In(Area.Whole), x => x.Col >= 24);
        var starts = VbaSelfStarts.Of(opened)!;
        Assert.Equal(["Workbook_Open", "Worksheet_Change"], starts.Running.Select(s => s.Procedure.Name).Order(StringComparer.Ordinal));
        Assert.Equal(book.Length + sheet.Length - 2 + 1, starts.All.Count(s => s.Moment is null && s.Procedure.Name != "Auto_Activate"));
        // A macro cannot start the others by a way round: they have no moment, and as macros they want something nobody gives them.
        Assert.All(starts.All.Where(s => s.Moment is null), s => Assert.False(s.Runs));
    }

    /// <summary>However many changes one statement makes, and however they are nested: there is an end, everything is taken back, and the next macro runs as ever.</summary>
    [Theory]
    [InlineData("For Each c In Range(\"A1:A5000\")\nc.Value = 1\nNext", "Range(\"B\" & Target.Row) = Target.Row")]
    [InlineData("Range(\"A1:J2000\") = 1", "For Each c In Target\ns = s + c.Value\nNext\nRange(\"M1\") = s")]
    [InlineData("Do\nRange(\"A1\") = Rnd\nLoop", "n = n + 1")]
    [InlineData("Range(\"A1\") = 1", "Do\nLoop")]
    [InlineData("Range(\"A1\") = 1", "Worksheets.Add\nRange(\"A1\") = 1")]
    [InlineData("Range(\"A1\") = 1", "Target.EntireRow.Insert")]
    [InlineData("Range(\"A1\") = 1", "s = s & String(100000, \"x\")\nTarget.Value = s")]
    public void StrainEnds(string macro, string change)
    {
        var s = new SelfStarter("Sub Proba()\n" + macro + "\nEnd Sub", book: "Public s, n\nPrivate Sub Workbook_SheetChange(ByVal Sh As Object, ByVal Target As Range)\nIf Target.Column = 1 Then\n" + change + "\nEnd If\nEnd Sub");
        var before = Calc.State(s.C.Book);
        var watch = Stopwatch.StartNew();
        var stopped = false;
        try
        {
            s.Run(limits: new MacroLimits { Time = TimeSpan.FromSeconds(1.5), StepTime = TimeSpan.FromSeconds(1), Bytes = 300_000_000 });
        }
        catch (VbaStoppedException e)
        {
            stopped = true;
            Assert.StartsWith("macro.", e.Problem.Key);
            Assert.NotEqual("macro.stop.other", e.Problem.Key);
        }
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(12), watch.Elapsed.ToString());
        if (!stopped)
        {
            Assert.True(s.C.Book.History.CanUndo);
            s.C.Book.History.Undo();
        }
        Assert.Equal(before, Calc.State(s.C.Book));
        Assert.False(s.C.Book.History.IsRunning || s.C.Ed.IsFenced);
        s.C["Q1"] = "5";
        Assert.Equal("5", s.C["Q1"]);
    }
}
