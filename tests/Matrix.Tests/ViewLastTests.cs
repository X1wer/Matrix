// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Xunit;
using Xunit.Abstractions;

namespace Matrix.Tests;

public class ViewLastTests(ITestOutputHelper output)
{
    private static readonly CultureInfo Hu = CultureInfo.GetCultureInfo("hu-HU");

    private static string Views(Sheet s) => s.Element("sheetViews")!.ToString(SaveOptions.DisableFormatting);

    private static Workbook Again(Workbook book)
    {
        var file = XlsxWriter.Write(book);
        PreservationTests.AssertValid(file);
        XlsxWriter.Verify(book, file);
        return XlsxReader.Read(file, Hu);
    }

    private static void SetViews(Calc c, string inner)
    {
        var n = c.S.N;
        c.Book.History.Run("undo.view", () => c.Book.SetXml(c.S, "sheetViews", XElement.Parse($"<sheetViews xmlns=\"{n.NamespaceName}\">{inner}</sheetViews>")));
    }

    /// <summary>As Excel writes it (measured, 2024): the first row frozen and scrolled to H21; the first column frozen and scrolled to H21.</summary>
    [Theory]
    [InlineData("topLeftCell=\"H1\"", "ySplit=\"1\" topLeftCell=\"A21\" activePane=\"bottomLeft\" state=\"frozenSplit\"")]
    [InlineData("topLeftCell=\"A21\"", "xSplit=\"1\" topLeftCell=\"H1\" activePane=\"topRight\" state=\"frozenSplit\"")]
    public void WhatExcelHasFrozenAndScrolledOpensThere(string view, string pane)
    {
        var c = new Calc("hu-HU").Fill("A1", "a|b|c/1|2|3/4|5|6");
        SetViews(c, $"<sheetView tabSelected=\"1\" {view} workbookViewId=\"0\"><pane {pane}/><selection/></sheetView>");
        Assert.Equal(new CellPos(20, 7), c.S.ScrolledTo);
    }

    [Fact]
    public void FrozenRowsScrolledSideways()
    {
        var c = new Calc("hu-HU").Fill("A1", "a|b|c/1|2|3/4|5|6");
        c.Ed.Freeze(c.S, 1, 0);
        c.S.LastView = new SheetView(new CellPos(30, 9), Area.Of(30, 9), new CellPos(20, 7), 1);
        var s = Again(c.Book).Sheets[0];
        output.WriteLine(Views(s));
        output.WriteLine($"{s.ViewTopLeft} {s.ScrolledTo}");
        // The columns of both parts are the same ones: the first of them is said for the upper part too.
        Assert.Equal(s.ScrolledTo.Col, s.ViewTopLeft.Col);
    }

    [Fact]
    public void FrozenColumnsScrolledDown()
    {
        var c = new Calc("hu-HU").Fill("A1", "a|b|c/1|2|3/4|5|6");
        c.Ed.Freeze(c.S, 0, 1);
        c.S.LastView = new SheetView(new CellPos(30, 9), Area.Of(30, 9), new CellPos(20, 7), 1);
        var s = Again(c.Book).Sheets[0];
        output.WriteLine(Views(s));
        Assert.Equal(s.ScrolledTo.Row, s.ViewTopLeft.Row);
    }

    [Fact]
    public void BreaksAndRows()
    {
        var c = new Calc("hu-HU").Fill("A1", "a|b|c/1|2|3/4|5|6");
        c.Ed.BreakPage(c.S, Calc.Range("A31"), true, true);
        c.Ed.BreakPage(c.S, Calc.Range("A61"), true, true);
        string Now() => string.Join(",", PageBreaks.Of(c.S).Rows.Select(r => r + 1));
        c.Ed.InsertRows(c.S, 9, 3);
        output.WriteLine("inserted " + Now());
        c.Ed.DeleteRows(c.S, 29, 10);
        output.WriteLine("deleted over the first " + Now());
        c.Ed.MoveBreak(c.S, true, PageBreaks.Of(c.S).Rows[^1], 20, 80);
        output.WriteLine("moved " + Now() + " " + PageSettings.Of(c.S).Scale);
        while (c.Book.History.CanUndo && c.Book.History.UndoName != "undo.break")
        {
            c.Book.History.Undo();
        }
        Assert.Equal("31,61", Now());
    }

    private static SheetView Left(Sheet s) => new(s.ActiveCell, s.MergeAt(s.ActiveCell.Row, s.ActiveCell.Col) ?? Area.Of(s.ActiveCell.Row, s.ActiveCell.Col), s.ScrolledTo, s.Zoom)
    {
        First = new CellPos(s.Cut is { Down: > 0 } ? s.ViewTopLeft.Row : s.ScrolledTo.Row, s.Cut is { Across: > 0 } ? s.ViewTopLeft.Col : s.ScrolledTo.Col),
        IsLow = s.Cut is null || s.ActivePart.Low, IsRight = s.Cut is null || s.ActivePart.Right,
        Zooms = Enum.GetValues<ViewKind>().Where(k => s.ZoomIn(k) is not null).ToDictionary(k => k, k => s.ZoomIn(k)!.Value),
    };

    /// <summary>Views, cuts, frozen rows, breaks and edits in any order: undone and done again it is the same, and a saved file says the same.</summary>
    [Fact]
    public void ViewsAmongEdits()
    {
        for (var seed = 1; seed <= 150; seed++)
        {
            var random = new Random(seed);
            var c = new Calc("hu-HU").Fill("A1", "a|b|c|d/1|2|3|4/4|5|6|7/7|8|9|10");
            var states = new List<string> { Calc.State(c.Book) };
            var log = new List<string>();
            for (var i = 0; i < 25; i++)
            {
                var before = c.Book.History.Position;
                var what = "";
                try
                {
                    int R(int n) => random.Next(n);
                    switch (R(12))
                    {
                        case 0: { var k = (ViewKind)R(3); var (r, x) = (R(3), R(3)); what = $"look {k} {r} {x}"; c.Ed.LookAt(c.S, k, r, x); break; }
                        case 1: { var cut = R(4) == 0 ? null : new WindowCut(R(3) * 77, R(3) * 130); what = "cut " + cut; c.Ed.CutWindow(c.S, cut); break; }
                        case 2: { var (r, x) = (R(4), R(4)); what = $"freeze {r} {x}"; c.Ed.Freeze(c.S, r, x); break; }
                        case 3: { var r = R(60) + 1; what = "break " + r; c.Ed.BreakPage(c.S, Area.Of(r, 1), R(2) == 0, true); break; }
                        case 4: { var b = PageBreaks.Of(c.S); var rows = R(2) == 0; var from = (rows ? b.Rows : b.Cols) is { Count: > 0 } l ? l[R(l.Count)] : 40; var to = R(80); what = $"move {rows} {from} {to}"; c.Ed.MoveBreak(c.S, rows, from, to, R(2) == 0 ? 40 + R(60) : null); break; }
                        case 5: { var r = R(40); what = "insert " + r; c.Ed.InsertRows(c.S, r, 1 + R(3)); break; }
                        case 6: { var r = R(40); what = "delete " + r; c.Ed.DeleteRows(c.S, r, 1 + R(3)); break; }
                        case 7: { var r = R(20); what = "hide " + r; c.Ed.HideRows(c.S, r, r + R(4), R(3) > 0); break; }
                        case 8: { var r = R(8); what = "insert cols " + r; c.Ed.InsertCols(c.S, r, 1); break; }
                        case 9: { what = "print"; c.Ed.SetPage(c.S, PageSettings.Of(c.S).Print(R(3) == 0 ? [] : [new Area(R(5), R(3), 6 + R(20), 3 + R(4))])); break; }
                        case 10: { what = "clear breaks"; c.Ed.ClearBreaks(c.S); break; }
                        default: { what = "type"; c.Ed.SetInput(c.S, R(10), R(5), R(100).ToString(CultureInfo.InvariantCulture)); break; }
                    }
                }
                catch (EditRefusedException e)
                {
                    what += " refused " + e.Key;
                }
                log.Add(what);
                if (c.Book.History.Position != before)
                {
                    states.Add(Calc.State(c.Book));
                }
                else
                {
                    Assert.True(Calc.State(c.Book) == states[^1], $"{seed}: changed without a step: {string.Join(" > ", log)}");
                }
            }
            c.S.LastView = Left(c.S);
            var again = Again(c.Book).Sheets[0];
            string Of(Sheet x) => $"{x.ViewAs} {x.FrozenRows},{x.FrozenCols} from {x.FrozenFrom} to {x.ScrolledTo} breaks {string.Join(",", PageBreaks.Of(x).Rows)}|{string.Join(",", PageBreaks.Of(x).Cols)} {x.Cut is null} {x.ActivePart} {x.ActiveCell} {x.Zoom} {PageSettings.Of(x)}";
            Assert.True(Of(c.S) == Of(again), $"{seed}: {Of(c.S)} became {Of(again)} after {string.Join(" > ", log)}");
            for (var i = states.Count - 2; i >= 0; i--)
            {
                c.Book.History.Undo();
                Assert.True(states[i] == Calc.State(c.Book), $"{seed}: undo {i} of {string.Join(" > ", log)}");
            }
            for (var i = 1; i < states.Count; i++)
            {
                c.Book.History.Redo();
                Assert.True(states[i] == Calc.State(c.Book), $"{seed}: redo {i} of {string.Join(" > ", log)}");
            }
        }
    }

    /// <summary>Several windows of one workbook: what is done here is about the first, and the others stay as they are.</summary>
    [Fact]
    public void OtherWindowsStay()
    {
        var c = new Calc("hu-HU").Fill("A1", "a|b|c/1|2|3/4|5|6");
        const string Other = "<sheetView zoomScale=\"70\" view=\"pageBreakPreview\" topLeftCell=\"C9\" workbookViewId=\"1\"><pane ySplit=\"2\" topLeftCell=\"C14\" activePane=\"bottomLeft\" state=\"frozen\"/><selection pane=\"bottomLeft\" activeCell=\"D15\" sqref=\"D15\"/></sheetView>";
        SetViews(c, "<sheetView workbookViewId=\"0\"/>" + Other);
        string Second(Sheet s) => s.Element("sheetViews")!.Elements().Last().ToString(SaveOptions.DisableFormatting).Replace(" xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"", "").Replace(" tabSelected=\"1\"", "").Replace(" />", "/>");
        var before = Second(c.S);
        c.Ed.LookAt(c.S, ViewKind.Pages);
        c.Ed.CutWindow(c.S, new WindowCut(100, 100));
        c.Ed.LookAt(c.S, ViewKind.Normal);
        c.Ed.Freeze(c.S, 1, 1);
        c.S.LastView = new SheetView(new CellPos(30, 9), Area.Of(30, 9), new CellPos(20, 7), 1);
        Assert.Equal(before, Second(c.S));
        Assert.Equal(before, Second(Again(c.Book).Sheets[0]));
    }

    /// <summary>A file that asks for paper and for frozen rows is shown as usual, as in Excel. Letting the rows go must not turn it into paper.</summary>
    [Fact]
    public void LettingRowsGoIsNoOtherView()
    {
        var c = new Calc("hu-HU").Fill("A1", "a|b|c/1|2|3/4|5|6");
        SetViews(c, "<sheetView view=\"pageLayout\" workbookViewId=\"0\"><pane ySplit=\"1\" topLeftCell=\"A2\" activePane=\"bottomLeft\" state=\"frozen\"/><selection pane=\"bottomLeft\"/></sheetView>");
        Assert.Equal(ViewKind.Normal, c.S.ViewAs);
        c.Ed.Freeze(c.S, 0, 0);
        Assert.Equal(ViewKind.Normal, c.S.ViewAs);
        c.Book.History.Undo();
        c.Ed.CutWindow(c.S, new WindowCut(100, 0));
        Assert.Equal(ViewKind.Normal, c.S.ViewAs);
    }
}
