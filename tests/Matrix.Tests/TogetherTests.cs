// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Xunit;

namespace Matrix.Tests;

/// <summary>Several sheets worked on together: one step for all of them, nothing for any when one refuses, and nothing that would only reach one of them unseen.</summary>
public class TogetherTests
{
    /// <summary>Three months with the same list and other amounts, and a sheet that adds them up in both ways.</summary>
    internal static (Calc Calc, Sheet[] Months, Sheet Sum) Year(string language = "hu-HU")
    {
        var c = new Calc(language);
        string[] names = ["Január", "Február", "Március"];
        c.Ed.RenameSheet(c.S, names[0]);
        c.Ed.AddSheet(1, names[1]);
        c.Ed.AddSheet(2, names[2]);
        var sum = c.Ed.AddSheet(3, "Év");
        var months = names.Select(n => c.Book.FindSheet(n)!).ToArray();
        for (var i = 0; i < 3; i++)
        {
            Fill(c, months[i], "A1", $"Tétel|Összeg/alma|{10 * (i + 1)}/körte|{100 * (i + 1)}");
        }
        c.Ed.SetInput(sum, 1, 1, "=SUM(Január:Március!B2)".Replace("SUM", language == "hu-HU" ? "SZUM" : "SUM"));
        c.Ed.SetInput(sum, 2, 1, "=Január!B3+Február!B3+Március!B3");
        return (c, months, sum);
    }

    internal static void Fill(Calc c, Sheet sheet, string from, string table)
    {
        var (r, col) = Calc.At(from);
        foreach (var (line, i) in table.Split('/').Select((x, i) => (x, i)))
        {
            foreach (var (v, j) in line.Split('|').Select((x, j) => (x, j)))
            {
                if (v.Length > 0)
                {
                    c.Ed.SetInput(sheet, r + i, col + j, v);
                }
            }
        }
    }

    private static string At(Sheet s, string a1) => Calc.At(a1) is var (r, c) ? Calc.Text(s.ValueAt(r, c)) : "";

    private static void Each(Calc c, Sheet front, Action<Sheet> edit) => c.Ed.OnEach(front, Area.Of(0, 0), edit);

    [Fact]
    public void WhatIsTypedGoesOntoAllOfThemAsOneStep()
    {
        var (c, months, _) = Year();
        c.Ed.SetTogether(months);
        var (before, steps) = (Calc.State(c.Book), c.Book.History.LastNumber);
        Each(c, months[1], s => c.Ed.SetInput(s, 3, 1, "=SZUM(B2:B3)"));
        Assert.Equal(["110", "220", "330"], months.Select(m => At(m, "B4")));
        Assert.Equal("undo.together", c.Book.History.UndoName);
        c.Book.History.Undo();
        Assert.Equal(before, Calc.State(c.Book));
        c.Book.History.Redo();
        Assert.Equal(["110", "220", "330"], months.Select(m => At(m, "B4")));
        c.Book.History.Undo();
        Assert.Equal(steps + 1, c.Book.History.LastNumber);
    }

    [Fact]
    public void LooksSizesAndLinesGoOntoAllOfThem()
    {
        var (c, months, sum) = Year();
        c.Ed.SetTogether(months);
        Each(c, months[0], s => c.Ed.SetStyle(s, [Calc.Range("A1:B1")], new StyleChange { Bold = true, Fill = 0xFFFF00 }));
        Each(c, months[0], s => c.Ed.SetWidth(s, 0, 0, 30));
        Each(c, months[0], s => c.Ed.SetBorders(s, [Calc.Range("A1:B3")], BorderKind.All));
        Each(c, months[0], s => c.Ed.HideRows(s, 5, 6, true));
        Assert.All(months, m =>
        {
            Assert.True(c.Book.Styles[m.StyleAt(0, 1)].Bold);
            Assert.Equal(30, m.ColumnAt(0)?.Width);
            Assert.True(m.Cells.Props(5).Hidden);
        });
        Assert.False(c.Book.Styles[sum.StyleAt(0, 1)].Bold);
    }

    /// <summary>As measured in Excel (together.ps1): SUM(January:March!B2) goes along when all three get the row, and stays B2 when only some do.</summary>
    [Theory]
    [InlineData(new[] { 0, 1, 2 }, "=SZUM(Január:Március!B3)", "60")]
    [InlineData(new[] { 0, 1 }, "=SZUM(Január:Március!B2)", "30")]
    [InlineData(new[] { 0, 2 }, "=SZUM(Január:Március!B2)", "20")]
    public void SumsOverAllOfThemFollowInsertedRows(int[] which, string formula, string result)
    {
        var (c, months, sum) = Year();
        c.Ed.SetTogether([.. which.Select(i => months[i])]);
        var before = Calc.State(c.Book);
        Each(c, months[which[0]], s => c.Ed.InsertRows(s, 1, 1));
        Assert.Equal(formula, c.Formula("B2", sum));
        Assert.Equal(result, At(sum, "B2"));
        // Sheets that are named one by one are followed whatever happens.
        Assert.Equal("600", At(sum, "B3"));
        c.Book.History.Undo();
        Assert.Equal(before, Calc.State(c.Book));
    }

    [Fact]
    public void SumsOverAllOfThemFollowInEveryDirection()
    {
        var (c, months, sum) = Year("en-US");
        c.Ed.SetTogether(months);
        Each(c, months[0], s => c.Ed.InsertCols(s, 1, 2));
        Assert.Equal("=SUM(Január:Március!D2)", c.Formula("B2", sum));
        Each(c, months[0], s => c.Ed.InsertCells(s, Calc.Range("D2:D2"), true));
        Assert.Equal("=SUM(Január:Március!D3)", c.Formula("B2", sum));
        Assert.Equal("60", At(sum, "B2"));
        Each(c, months[0], s => c.Ed.DeleteRows(s, 2, 1));
        Assert.Equal("#REF!", At(sum, "B2"));
        c.Book.History.Undo();
        Assert.Equal("60", At(sum, "B2"));
        // Nothing of that when one sheet is worked on alone.
        c.Ed.SetTogether([]);
        c.Ed.InsertRows(months[1], 0, 1);
        Assert.Equal("=SUM(Január:Március!D3)", c.Formula("B2", sum));
    }

    [Fact]
    public void WhenOneRefusesNothingChangesOnAny()
    {
        var (c, months, _) = Year();
        c.Ed.SetInput(months[2], 9, 0, "={1;2}");
        c.Book.History.Run("test", () => c.Book.Put(months[2], 10, 3, new Cell(CellValue.Empty, new Formula(Parser.Parse("A1:A2*2", FormulaSyntax.InFile, 10, 3), null, FormulaKind.Array, new Area(10, 3, 11, 3)))));
        c.Ed.SetTogether(months);
        var before = Calc.State(c.Book);
        var e = Assert.Throws<EditRefusedException>(() => Each(c, months[0], s => c.Ed.SetInput(s, 11, 3, "x")));
        Assert.Equal("Március", e.On);
        Assert.Equal(before, Calc.State(c.Book));
        // What the sheet in front refuses itself needs no name.
        e = Assert.Throws<EditRefusedException>(() => Each(c, months[2], s => c.Ed.SetInput(s, 11, 3, "x")));
        Assert.Null(e.On);
        Assert.Equal(before, Calc.State(c.Book));
    }

    [Fact]
    public void ProtectedAndHiddenSheetsStayOut()
    {
        var (c, months, sum) = Year();
        c.Ed.Protect(months[1], Permissions.None);
        c.Ed.SetTogether([.. months, sum]);
        Assert.Equal(["Január", "Március", "Év"], c.Ed.Together.Select(s => s.Name));
        c.Ed.SetTogether([]);
        c.Ed.Unprotect(months[1]);
        c.Ed.SetTogether(months);
        // The protection comes back by undoing: the sheet is not written on any more.
        c.Book.History.Undo();
        var before = Calc.State(c.Book);
        var e = Assert.Throws<EditRefusedException>(() => Each(c, months[0], s => c.Ed.SetInput(s, 0, 5, "x")));
        Assert.Equal("refused.togetherShut", e.Key);
        Assert.Equal(before, Calc.State(c.Book));
        Assert.True(c.Ed.KeepTogether());
        Assert.Equal(["Január", "Március"], c.Ed.Together.Select(s => s.Name));
        Assert.False(c.Ed.KeepTogether());
        // Fewer than two are none.
        c.Ed.SetTogether([months[0]]);
        Assert.False(c.Ed.IsTogether);
    }

    /// <summary>Whatever is not made for several sheets is refused as long as they are together: it would only reach the one that is seen, and nobody would know.</summary>
    [Fact]
    public void WhatIsForOneSheetOnlyIsRefused()
    {
        var (c, months, _) = Year();
        c.Ed.SetTogether(months);
        var s = months[0];
        var before = Calc.State(c.Book);
        foreach (var edit in (Action[])
        [
            () => c.Ed.SetInput(s, 0, 0, "x"), () => c.Ed.InsertRows(s, 0, 1), () => c.Ed.Sort(s, Calc.Range("A1:B3"), [new SortKey(1, true)], true), () => c.Ed.MakeTable(s, Calc.Range("A1:B3"), true),
            () => c.Ed.ToggleFilter(s, Calc.Range("A1:B3")), () => c.Ed.AddSheet(1), () => c.Ed.DeleteSheet(s), () => c.Ed.RenameSheet(s, "Más"), () => c.Ed.SetSheetHidden(s, true), () => c.Ed.DefineName("Név", s, Calc.Range("B2")),
            () => c.Ed.ReplaceAll(s, new FindOptions("a"), "b"), () => c.Ed.SetNote(s, default, "megjegyzés"), () => c.Ed.Protect(s, Permissions.None), () => c.Ed.DuplicateSheet(s), () => c.Ed.Paste(c.Ed.Copy(s, Calc.Range("A1")), s, Calc.Range("D1")),
        ])
        {
            Assert.Equal("refused.together", Assert.Throws<EditRefusedException>(edit).Key);
        }
        Assert.Equal(before, Calc.State(c.Book));
        Assert.False(c.Book.Sheets.Exists(x => x.Name == "Más"));
        // A sheet that is none of them cannot be the one in front.
        Assert.Equal("refused.together", Assert.Throws<EditRefusedException>(() => Each(c, c.Book.Sheets[3], x => c.Ed.SetInput(x, 0, 0, "x"))).Key);
        c.Ed.SetTogether([]);
        c.Ed.SetInput(s, 0, 0, "x");
        Assert.Equal("Tétel", At(months[1], "A1"));
    }

    [Fact]
    public void WhatStandsOnTheOthersIsKnownBeforeItIsLost()
    {
        var (c, months, _) = Year();
        c.Ed.SetTogether(months);
        // The same labels are no loss, the amounts are.
        Assert.Empty(c.Ed.OtherContentIn(months[0], [Calc.Range("A1:A3")]));
        var lost = c.Ed.OtherContentIn(months[0], [Calc.Range("A1:B3"), Calc.Range("B2:B2")]);
        Assert.Equal([("Február", 2L, "B2", "20"), ("Március", 2L, "B2", "30")], lost.Select(l => (l.Sheet.Name, l.Cells, l.First.ToString(), l.Shown)));
        Assert.Empty(c.Ed.OtherContentIn(months[0], [Calc.Range("D1:F9")]));
        Assert.Equal(["Február", "Március"], c.Ed.OtherContentUnder(months[0], 1, 1, "5").Select(l => l.Sheet.Name));
        Assert.Equal(["Március"], c.Ed.OtherContentUnder(months[0], 1, 1, "20").Select(l => l.Sheet.Name));
        Assert.Empty(c.Ed.OtherContentUnder(months[0], 0, 0, "Mi"));
        // Formulas that say the same in their own place are the same, whatever they give.
        Each(c, months[0], s => c.Ed.SetInput(s, 3, 1, "=SZUM(B2:B3)"));
        Assert.Empty(c.Ed.OtherContentIn(months[0], [Calc.Range("B4")]));
        // A note counts where it goes, also that of an empty cell.
        c.Ed.SetTogether([]);
        c.Ed.SetNote(months[2], new CellPos(4, 0), "fizetve");
        c.Ed.SetNote(months[2], new CellPos(1, 1), "átutalás");
        c.Ed.SetTogether(months);
        Assert.Empty(c.Ed.OtherContentIn(months[0], [Calc.Range("A5:C5")]));
        Assert.Equal((1L, "fizetve", true), c.Ed.OtherContentIn(months[0], [Calc.Range("A5:C5")], Loses.Contents | Loses.Notes) is [var n] ? (n.Cells, n.Shown, n.IsNote) : default);
        Assert.Equal((3L, "30", false), c.Ed.OtherContentIn(months[0], [Calc.Range("A1:C5")], Loses.Contents | Loses.Notes)[1] is var m ? (m.Cells, m.Shown, m.IsNote) : default);
        Assert.Equal((2L, "átutalás"), c.Ed.OtherContentIn(months[0], [Calc.Range("A1:C5")], Loses.Notes) is [var o] ? (o.Cells, o.Shown) : default);
        // Nothing is lost when only one sheet is worked on.
        c.Ed.SetTogether([]);
        Assert.Empty(c.Ed.OtherContentIn(months[0], [Calc.Range("A1:B3")]));
    }

    [Fact]
    public void CellsGoToTheOtherSheets()
    {
        var (c, months, sum) = Year();
        c.Ed.SetStyle(months[0], [Calc.Range("A1:B1")], new StyleChange { Bold = true });
        c.Ed.SetTogether(months);
        var before = Calc.State(c.Book);
        c.Ed.CopyToOthers(months[0], Calc.Range("A1:B2"));
        Assert.Equal(["10", "10", "10"], months.Select(m => At(m, "B2")));
        Assert.Equal(["100", "200", "300"], months.Select(m => At(m, "B3")));
        Assert.All(months, m => Assert.True(c.Book.Styles[m.StyleAt(0, 0)].Bold));
        Assert.Equal("30", At(sum, "B2"));
        c.Book.History.Undo();
        Assert.Equal(before, Calc.State(c.Book));
    }

    [Theory]
    [InlineData("A1:B2", "D5", false, "D5:E6")]
    [InlineData("A1:B2", "D5:G8", false, "D5:G8")]
    [InlineData("A1:B2", "D5:F9", false, "D5:E6")]
    [InlineData("A1:C2", "D5", true, "D5:E7")]
    [InlineData("A1", "D5:F9", false, "D5:F9")]
    public void WherePastedCellsGoIsKnownBefore(string from, string to, bool turned, string target)
    {
        var c = new Calc();
        c.Fill("A1", "1|2|3/4|5|6");
        var (clip, how) = (c.Ed.Copy(c.S, Calc.Range(from)), new PasteHow { Turned = turned });
        Assert.Equal(target, A1.Range(Editor.PasteTarget(clip, Calc.Range(to), how)));
        Assert.Equal(target, A1.Range(c.Ed.Paste(clip, c.S, Calc.Range(to), how)));
    }

    [Fact]
    public void EveryOneOfThemIsRecordedAndPlayedAgain()
    {
        var (c, months, _) = Year();
        Recording recording;
        using (var recorder = new Recorder(c.Ed, months[0], default))
        {
            c.Ed.SetTogether(months);
            Each(c, months[0], s => c.Ed.SetInput(s, 4, 0, "együtt"));
            Each(c, months[0], s => c.Ed.SetStyle(s, [Calc.Range("A5")], new StyleChange { Bold = true }));
            Assert.Throws<EditRefusedException>(() => Each(c, months[0], s => c.Ed.InsertRows(s, A1.MaxRows - 1, 5)));
            c.Ed.SetTogether([]);
            recording = recorder.ToRecording("Együtt")!;
        }
        Assert.Equal(["Január", "Február", "Március", "Január", "Február", "Március"], recording.Steps.Select(s => s.On));
        Assert.DoesNotContain(recording.Steps, s => s is SkippedStep);
        c.Book.History.Undo();
        c.Book.History.Undo();
        Assert.Equal("", At(months[2], "A5"));
        Assert.True(new Player(c.Ed, recording, months[0], default).PlayAll());
        Assert.All(months, m => Assert.Equal("együtt", At(m, "A5")));
    }

    /// <summary>In the file only the sheet in front is chosen: Excel would open the others with it, and what is typed there would go onto all of them unnoticed.</summary>
    [Fact]
    public void TheFileDoesNotKeepThemTogether()
    {
        var (c, months, _) = Year();
        c.Ed.SetTogether(months);
        Each(c, months[0], s => c.Ed.SetInput(s, 7, 7, "x"));
        var bytes = XlsxWriter.Write(c.Book, XlsxKind.Workbook, months[1]);
        PreservationTests.AssertValid(bytes);
        var again = XlsxReader.Read(bytes, c.Book.Culture);
        Assert.Equal(["Február"], again.Sheets.Where(s => s.Xml.Descendants().Any(e => e.Name.LocalName == "sheetView" && (string?)e.Attribute("tabSelected") is "1" or "true")).Select(s => s.Name));
        Assert.Equal("Február", again.ActiveSheet?.Name);
        Assert.False(new Editor(again).IsTogether);
    }

    /// <summary>What a filter hides on the sheet in front stays there, but not on the others: that is no "same content".</summary>
    [Fact]
    public void AFilterOnOneOfThemHidesNothingFromTheQuestion()
    {
        var (c, months, _) = Year();
        foreach (var m in months)
        {
            Fill(c, m, "A1", "Tétel|Összeg/alma|1/körte|2/alma|3");
        }
        c.Ed.ToggleFilter(months[0], Calc.Range("A1:B4"));
        c.Ed.SetFilter(months[0], Calc.Range("A1:B4"), null, 0, new FilterChoice { Rules = [new FilterRule("equal", "alma")] });
        Assert.True(months[0].Cells.Props(2).Hidden);
        c.Ed.SetTogether(months);
        Assert.Equal([("Február", 2L, "A3"), ("Március", 2L, "A3")], c.Ed.OtherContentIn(months[0], [Calc.Range("A2:B4")]).Select(o => (o.Sheet.Name, o.Cells, o.First.ToString())));
        // Rows can only be deleted where the same ones are hidden.
        Assert.Equal(("refused.togetherFilter", "Február"), Assert.Throws<EditRefusedException>(() => c.Ed.CheckRowsAlike(months[0], new Area(1, 0, 3, A1.MaxCols - 1))) is var e ? (e.Key, (string)e.Args[0]) : default);
        c.Ed.CheckRowsAlike(months[0], new Area(3, 0, 3, A1.MaxCols - 1));
        // Copied to the others the rows stay in their places, hidden ones, too.
        c.Ed.SetTogether([]);
        c.Ed.SetInput(months[0], 3, 1, "33");
        c.Ed.SetTogether(months);
        c.Ed.CopyToOthers(months[0], Calc.Range("A1:B4"));
        Assert.Equal(["alma|1", "körte|2", "alma|33"], Enumerable.Range(2, 3).Select(r => At(months[2], "A" + r) + "|" + At(months[2], "B" + r)));
    }

    /// <summary>Clearing leaves the rows a filter hides, on the other sheets as well: they are not among what is lost.</summary>
    [Fact]
    public void WhatStaysIsNotSaidToBeLost()
    {
        var (c, months, _) = Year();
        foreach (var (m, i) in months.Select((m, i) => (m, i)))
        {
            Fill(c, m, "A1", $"Tétel|Összeg/alma|1/körte|{i}2/alma|3");
            c.Ed.ToggleFilter(m, Calc.Range("A1:B4"));
            c.Ed.SetFilter(m, Calc.Range("A1:B4"), null, 0, new FilterChoice { Rules = [new FilterRule("equal", "alma")] });
        }
        c.Ed.SetTogether(months);
        Assert.Empty(c.Ed.OtherContentIn(months[0], [Calc.Range("A2:B4")]));
        Assert.Equal([("Február", 1L, "B3"), ("Március", 1L, "B3")], c.Ed.OtherContentIn(months[0], [Calc.Range("A2:B4")], Loses.Contents | Loses.HiddenToo).Select(o => (o.Sheet.Name, o.Cells, o.First.ToString())));
        Each(c, months[0], s => c.Ed.Clear(s, [Calc.Range("A2:B4")]));
        Assert.Equal(("", "12", ""), (At(months[1], "B2"), At(months[1], "B3"), At(months[1], "B4")));
        // When nothing of it is to be seen, it is meant as it is.
        Assert.Equal(2, c.Ed.OtherContentIn(months[0], [Calc.Range("A3:B3")]).Count);
    }

    /// <summary>Whatever puts something into cells: those that are covered on a sheet nobody sees stay empty, for sums would count them.</summary>
    [Fact]
    public void NothingGetsUnderTheMergedCellsOfAnotherSheet()
    {
        var (c, months, _) = Year();
        c.Ed.Merge(months[1], Calc.Range("D3:D4"), false);
        Array.ForEach([.. months.Take(2)], s => c.Ed.SetInput(s, 1, 3, "7"));
        c.Ed.SetTogether(months);
        var clip = c.Ed.Copy(months[0], Calc.Range("D2:D2"));
        var before = Calc.State(c.Book);
        foreach (var edit in new Action<Sheet>[]
        {
            s => c.Ed.Fill(s, Calc.Range("D2:D2"), Calc.Range("D2:D6"), copyOnly: true),
            s => c.Ed.Paste(clip, s, Calc.Range("D3:D6"), PasteWhat.Values),
            s => c.Ed.Paste(clip, s, Calc.Range("D3:D6"), new PasteHow { Sum = PasteSum.Add }),
            s => c.Ed.Paste(clip, s, Calc.Range("D3:D6"), new PasteHow { Linked = true }),
            s => c.Ed.PasteText(s, new CellPos(2, 3), "7\n7\n7\n7"),
        })
        {
            Each(c, months[0], edit);
            Assert.True(months[1].Cells.Get(3, 3) is null or { IsBlank: true });
            Assert.Equal(2, months[1].Cells.In(Calc.Range("D4:D6")).Count(x => !x.Cell.IsBlank));
            Assert.Equal(3, months[0].Cells.In(Calc.Range("D4:D6")).Count(x => !x.Cell.IsBlank));
            c.Book.History.Undo();
            Assert.Equal(before, Calc.State(c.Book));
        }
        // Copied as a whole the cells are parted, as on a single sheet.
        Each(c, months[0], s => c.Ed.Paste(clip, s, Calc.Range("D3:D6")));
        Assert.Equal(("7", 0), (At(months[1], "D4"), months[1].Merges.Count));
        c.Book.History.Undo();
        Assert.Equal(("refused.mergeOverlap", "Február"), Assert.Throws<EditRefusedException>(() => Each(c, months[0], s => c.Ed.PasteText(s, new CellPos(3, 3), "7"))) is var e ? (e.Key, e.On) : default);
        Assert.Equal(before, Calc.State(c.Book));
    }

    [Fact]
    public void MergedCellsOfAnotherSheetHideNothing()
    {
        var (c, months, _) = Year();
        c.Ed.SetInput(months[1], 1, 3, "fontos");
        c.Ed.Merge(months[1], Calc.Range("D2:D4"), false);
        c.Ed.SetTogether(months);
        Assert.Equal([("Február", "D2", "fontos")], c.Ed.OtherContentIn(months[0], [Calc.Range("D3")], Loses.Contents | Loses.IntoMerges).Select(o => (o.Sheet.Name, o.First.ToString(), o.Shown)));
        Assert.Equal("D2", Assert.Single(c.Ed.OtherContentUnder(months[0], 2, 3, "x")).First.ToString());
        // Clearing the covered cell takes nothing from the first one.
        Assert.Empty(c.Ed.OtherContentIn(months[0], [Calc.Range("D3")]));
        var before = Calc.State(c.Book);
        Assert.Equal(("refused.mergeOverlap", "Február"), Assert.Throws<EditRefusedException>(() => Each(c, months[0], s => c.Ed.SetInputs(s, [Calc.Range("D3:D4")], new CellPos(2, 3), "5"))) is var e ? (e.Key, e.On) : default);
        Assert.Equal("refused.mergeOverlap", Assert.Throws<EditRefusedException>(() => Each(c, months[0], s => c.Ed.Fill(s, Calc.Range("D1:D2"), Calc.Range("D1:D3")))).Key);
        Assert.Equal(before, Calc.State(c.Book));
        // All of the merged cells: only the first one gets it, for sums count what nobody sees.
        Each(c, months[0], s => c.Ed.SetInputs(s, [Calc.Range("D2:D4")], new CellPos(1, 3), "5"));
        Assert.Equal(("5", "5", "", ""), (At(months[0], "D4"), At(months[1], "D2"), At(months[1], "D3"), At(months[1], "D4")));
    }

    /// <summary>A formula fills the column of a table. On a sheet nobody sees it does not, unless it has done so on the one in front.</summary>
    [Fact]
    public void ATableOnAnotherSheetIsNotFilledUnseen()
    {
        var (c, months, _) = Year();
        foreach (var m in months)
        {
            Fill(c, m, "C1", "Kétszer/=B2*2/=B3*2");
        }
        c.Ed.MakeTable(months[1], Calc.Range("A1:C3"), true);
        c.Ed.SetTogether(months);
        Each(c, months[0], s => c.Ed.SetInput(s, 1, 2, "=B2*3"));
        Assert.Equal(("60", "400"), (At(months[1], "C2"), At(months[1], "C3")));
        c.Book.History.Undo();
        // The table is in front, and on another one, too.
        c.Ed.SetTogether([]);
        c.Ed.MakeTable(months[0], Calc.Range("A1:C3"), true);
        c.Ed.SetInput(months[1], 1, 2, "=B2*5");
        c.Ed.SetInput(months[2], 1, 2, "5");
        Assert.Equal("1000", At(months[1], "C3"));
        c.Ed.SetTogether(months);
        // Where the whole column changes, all of it is asked about.
        Assert.Equal([("Február", 2L, "C2"), ("Március", 1L, "C2")], c.Ed.OtherContentUnder(months[0], 1, 2, "=B2*3").Select(o => (o.Sheet.Name, o.Cells, o.First.ToString())));
        c.Ed.SetTogether([]);
        c.Ed.SetInput(months[1], 1, 2, "=B2*2");
        c.Ed.SetTogether(months);
        Each(c, months[0], s => c.Ed.SetInput(s, 1, 2, "=B2*3"));
        Assert.Equal(("300", "600", "600"), (At(months[0], "C3"), At(months[1], "C3"), At(months[2], "C3")));
    }
}
