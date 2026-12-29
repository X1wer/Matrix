// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Common.Files;
using Matrix.Common.Forms;
using Matrix.Common.Settings;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Forms;
using Matrix.Sheets.Model;
using Matrix.Sheets.Vba;
using Xunit;
using Module = Matrix.Tests.VbaSample.Module;

namespace Matrix.Tests;

public class WindowLastTests
{
    /// <summary>Customers and suppliers from A1: what stands first in a row is the same for many of them.</summary>
    private static (Calc C, TableRecords Records) Kinds()
    {
        var c = new Calc("hu-HU").Fill("A1", "Fajta|Név|Állapot|Megjegyzés/Vevő|Anna|él|a/Vevő|Béla|él|b/Vevő|Csaba|él|c/Szállító|Dóra|él|d");
        c.Ed.MakeTable(c.S, Calc.Range("A1:D5"), true);
        return (c, new TableRecords(c.Ed, c.Book.Tables[0], e => ("", e is EditRefusedException r ? r.Key : e.GetType().Name)));
    }

    private static void Type(RecordSession s, int field, string text) => s.Entries[field].Text = text;

    [Fact]
    public void ARecordThatIsGoneIsNotTakenForAnotherOfTheSameKind()
    {
        var (c, records) = Kinds();
        var s = new RecordSession(records, 1);
        Type(s, 2, "kész");
        Assert.Null(s.Take(s.Entries[2]));
        var mark = s.Mark();
        // The macro of the workbook takes away whatever is done.
        c.Ed.DeleteRows(c.S, 2, 1);
        var found = s.Follow(mark);
        Assert.Equal("Csaba", s.Entries[1].Value.Typed);
        Assert.False(found, "Béla is gone, and the form shows Csaba as if he were the same one");
    }

    [Fact]
    public void WhatWasRefusedStaysWithItsRecordWhenThatMoves()
    {
        var (c, records) = Kinds();
        c.Ed.SetCheck(c.S, null, [Calc.Range("D2:D5")], new CheckDraft(CheckKind.Length) { Comparison = Comparison.AtMost, First = "3" });
        var s = new RecordSession(records, 1);
        Type(s, 3, "hosszú megjegyzés");
        Assert.NotNull(s.Take(s.Entries[3]));
        Type(s, 2, "régi");
        Assert.Null(s.Take(s.Entries[2]));
        var mark = s.Mark();
        c.Ed.Sort(c.S, Calc.Range("A1:D5"), [new Matrix.Sheets.Editing.SortKey(1, true)], true);
        Assert.True(s.Follow(mark));
        Assert.Equal("Béla", s.Entries[1].Value.Typed);
        Assert.Equal("hosszú megjegyzés", s.Entries[3].Text);
    }

    [Fact]
    public void WhatWasRefusedDoesNotGetIntoAnotherRecord()
    {
        var (c, records) = Kinds();
        c.Ed.SetCheck(c.S, null, [Calc.Range("D3:D3")], new CheckDraft(CheckKind.Length) { Comparison = Comparison.AtMost, First = "3" });
        var s = new RecordSession(records, 1);
        Type(s, 3, "Béla megjegyzése");
        Assert.NotNull(s.Take(s.Entries[3]));
        Type(s, 2, "kész");
        Assert.Null(s.Take(s.Entries[2]));
        var mark = s.Mark();
        c.Ed.DeleteRows(c.S, 2, 1);
        s.Follow(mark);
        while (s.Open is { } open && s.Take(open) is null)
        {
        }
        Assert.Equal("c", c.Ed.Shown(c.S, 2, 3));
    }

    [Theory]
    [InlineData("{\"textScale\":1e999}")]
    [InlineData("{\"recentFiles\":[null,\"C:\\\\a.xlsx\"]}")]
    [InlineData("{\"recentFiles\":null,\"modules\":null,\"language\":null}")]
    [InlineData("{\"modules\":{\"sheets\":{\"knownWords\":[null],\"ribbonOpen\":true}}}")]
    public void ABrokenSettingsFileIsNoReasonToFail(string text)
    {
        var dir = Path.Combine(Path.GetTempPath(), "matrix-r6-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "settings.json"), text);
            var s = new SettingsStore(dir);
            s.AddRecent(@"C:\b.xlsx");
            Assert.Equal(@"C:\b.xlsx", s.Current.RecentFiles[0]);
            Assert.DoesNotContain(null, s.Current.RecentFiles);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    private const string Sheet1 = """
        Private Sub Worksheet_Change(ByVal Target As Range)
            If Target.Column = 3 Then
                Select Case Target.Cells(1, 1).Value
                    Case "töröl": Target.EntireRow.Delete
                    Case "beszúr": Rows(1).Insert
                    Case "rendez": Range("A40:D44").Sort Range("B40"), 2, , , , , , 1
                End Select
                Exit Sub
            End If
            If Target.Column = 4 And Target.Cells(1, 1).Value = "beszúr" Then Rows(1).Insert
            If Target.Column <> 5 Then Exit Sub
            Select Case Target.Cells(1, 1).Value
                Case "kettő"
                    Workbooks("Másik.xlsm").Worksheets(1).Range("B" & Target.Row).Value = "makró"
                    If Target.Row = 5 Then MsgBox "Itt tartok"
                    If Target.Row = 6 Then Worksheets("Nincs ilyen").Activate
                Case "három"
                    Workbooks("Másik.xlsm").Worksheets(1).Range("B" & Target.Row).Value = "makró"
                    If Target.Row = 5 Then MsgBox "Itt tartok"
                Case "beszúr": Rows(1).Insert
                Case "kérdez": Target.Offset(0, 1).Value = InputBox("Mennyi legyen?")
                Case "ugrik": Target.Offset(0, 1).Value = "kész": Range("A1").Select
                Case "lassan ugrik": Vár 1.6: Target.Offset(0, 1).Value = "kész": Range("A1").Select
                Case "lassan": Vár 1.6: Target.Offset(0, 1).Value = "kész"
                Case "kell a másik": Target.Offset(0, 1).Value = Workbooks("Másik.xlsm").Worksheets(1).Range("A1").Value & "!"
                Case "kell az egyik": Target.Offset(0, 1).Value = Workbooks("corners.xlsm").Worksheets(1).Range("A1").Value & "!"
                Case "x", ""
            End Select
        End Sub
        Private Sub Vár(ByVal n As Double)
            Dim t
            t = Timer
            Do While Timer < t + n
            Loop
        End Sub
        """;

    private const string Book1 = """
        Private Sub Workbook_SheetChange(ByVal Sh As Object, ByVal Target As Range)
            If Target.Column = 7 Then ActiveSheet.Range("H1").Value = "ide: " & Target.Value
        End Sub
        """;

    private const string Tasks = """
        Sub Olvas()
            Range("B9").Value = Workbooks("Másik.xlsm").Worksheets(1).Range("A1").Value
        End Sub
        Sub Elromlik()
            Range("B9").Value = Workbooks("Másik.xlsm").Worksheets(1).Range("A1").Value
            Worksheets("Nincs ilyen").Activate
        End Sub
        Sub Töröl()
            Workbooks("Másik.xlsm").Worksheets(1).Rows(42).Delete
        End Sub
        Sub Kérdezve()
            Workbooks("Másik.xlsm").Worksheets(1).Range("A2").Value = "félig"
            MsgBox "Itt tartok"
        End Sub
        Sub Sokáig()
            Dim t
            Range("B10").Value = "elkezdte"
            t = Timer
            Do While Timer < t + 3
            Loop
            Range("B10").Value = "vége"
        End Sub
        """;

    /// <summary>For the window test.</summary>
    [Fact]
    public void Samples()
    {
        if (Environment.GetEnvironmentVariable("MATRIX_SAMPLES") is not { Length: > 0 } folder)
        {
            return;
        }
        File.WriteAllBytes(Path.Combine(folder, "corners.xlsm"), VbaSample.Workbook(new VbaSample
        {
            Modules = [new Module("ThisWorkbook", VbaModuleKind.Document, Book1.ReplaceLineEndings("\n")), new Module("Munka1", VbaModuleKind.Document, Sheet1.ReplaceLineEndings("\n")), new Module("Feladatok", VbaModuleKind.Standard, Tasks.ReplaceLineEndings("\n"))],
        }.Build(), [("Olvas", "[0]!Olvas"), ("Elromlik", "[0]!Elromlik"), ("Sokáig", "[0]!Sokáig"), ("Kérdezve", "[0]!Kérdezve"), ("Töröl", "[0]!Töröl")], fill: book =>
        {
            var ed = new Editor(book);
            string[][] rows = [["Fajta", "Név", "Állapot", "Megjegyzés"], ["Vevő", "Anna", "él", "a"], ["Vevő", "Béla", "él", "b"], ["Vevő", "Csaba", "él", "c"], ["Szállító", "Dóra", "él", "d"]];
            for (var r = 0; r < rows.Length; r++)
            {
                for (var c = 0; c < 4; c++)
                {
                    ed.SetInput(book.Sheets[0], r + 39, c, rows[r][c]);
                }
            }
            ed.MakeTable(book.Sheets[0], new Area(39, 0, 43, 3), true);
            ed.AddSheet(1);
            ed.SetInput(book.Sheets[1], 0, 0, "második");
            book.History.Run("undo.format", () => book.SetXml(book.Sheets[0], "sheetPr", new System.Xml.Linq.XElement(Sheet.Ns + "sheetPr", new System.Xml.Linq.XAttribute("codeName", "Munka1"))));
        }));
    }

    /// <summary>Under the same words there may be other links on the sheets that are not to be seen.</summary>
    [Fact]
    public void AnotherLinkUnderTheSameWordsIsSaidBeforeItGoes()
    {
        var (c, months, _) = TogetherTests.Year();
        c.Ed.SetLink(months[0], new CellPos(1, 0), LinkTarget.From("https://example.com/januar")!);
        c.Ed.SetLink(months[1], new CellPos(1, 0), LinkTarget.From("https://example.com/februar")!);
        c.Ed.SetTogether(months);
        var said = c.Ed.OtherContentIn(months[0], [Calc.Range("A2")]);
        c.Ed.OnEach(months[0], Calc.Range("A2"), s => c.Ed.Clear(s, [Calc.Range("A2")]));
        Assert.True(months[1].Links.IsEmpty);
        Assert.NotEmpty(said);
    }

    /// <summary>One word in the settings this version does not know (another version has written it, or somebody has changed the file by hand): what the user has taught the program stays.</summary>
    [Fact]
    public void OneUnknownSettingDoesNotTakeTheOthersWithIt()
    {
        var dir = Path.Combine(Path.GetTempPath(), "matrix-r6-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "settings.json"), "{\"theme\":\"sepia\",\"modules\":{\"sheets\":{\"knownWords\":[\"Matrixban\"]}}}");
            new SettingsStore(dir).AddRecent(@"C:\b.xlsx");
            Assert.Contains(Directory.GetFiles(dir), f => File.ReadAllText(f).Contains("Matrixban", StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
