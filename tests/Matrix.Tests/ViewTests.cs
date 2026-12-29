// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Xunit;
using Xunit.Abstractions;

namespace Matrix.Tests;

/// <summary>The window of a sheet as the file says it: cut into parts, frozen rows, the views for paper, the zoom of each, and page breaks that are moved. How it looks is seen in the window test.</summary>
public class ViewTests(ITestOutputHelper output)
{
    private static readonly CultureInfo Hu = CultureInfo.GetCultureInfo("hu-HU");

    private static readonly Lazy<Dictionary<string, (byte[] File, string Seen)>> Excel = new(() =>
    {
        using var zip = new ZipArchive(typeof(ViewTests).Assembly.GetManifestResourceStream("views-by-excel.zip")!);
        byte[] Bytes(string name)
        {
            using var s = zip.GetEntry(name)!.Open();
            using var m = new MemoryStream();
            s.CopyTo(m);
            return m.ToArray();
        }
        return zip.Entries.Where(e => e.Name.EndsWith(".xlsx", StringComparison.Ordinal)).Select(e => Path.GetFileNameWithoutExtension(e.Name)).ToDictionary(n => n, n => (Bytes(n + ".xlsx"), System.Text.Encoding.UTF8.GetString(Bytes(n + ".txt"))));
    });

    public static IEnumerable<object[]> Names() => Excel.Value.Keys.Select(k => new object[] { k });

    private static Workbook Again(Workbook book)
    {
        var file = XlsxWriter.Write(book);
        PreservationTests.AssertValid(file);
        XlsxWriter.Verify(book, file);
        return XlsxReader.Read(file, Hu);
    }

    /// <summary>What a window does when it opens a sheet and saves it again without anybody having moved anything.</summary>
    private static SheetView Left(Sheet s) => new(s.ActiveCell, s.MergeAt(s.ActiveCell.Row, s.ActiveCell.Col) ?? Area.Of(s.ActiveCell.Row, s.ActiveCell.Col), s.ScrolledTo, s.Zoom)
    {
        First = new CellPos(s.Cut is { Down: > 0 } ? s.ViewTopLeft.Row : s.ScrolledTo.Row, s.Cut is { Across: > 0 } ? s.ViewTopLeft.Col : s.ScrolledTo.Col),
        IsLow = s.Cut is null || s.ActivePart.Low, IsRight = s.Cut is null || s.ActivePart.Right,
        Zooms = Enum.GetValues<ViewKind>().Where(k => s.ZoomIn(k) is not null).ToDictionary(k => k, k => s.ZoomIn(k)!.Value),
    };

    private static double Told(string seen, string name) => double.Parse(Regex.Match(seen, $@"\b{name}=([-\d.,]+)").Groups[1].Value.Replace(',', '.'), CultureInfo.InvariantCulture);

    private static string Views(Sheet s) => s.Element("sheetViews")!.ToString(SaveOptions.DisableFormatting);

    /// <summary>The attributes in one order, without those that say what is usual anyway; nor the selection of the first cell.</summary>
    private static string Plain(XElement e) => $"<{e.Name.LocalName} {string.Join(' ', e.Attributes().Where(a => !a.IsNamespaceDeclaration && !(a.Name == "zoomScaleNormal" && a.Value == "100") && !(a.Name == "zoomScaleSheetLayoutView" && a.Value == "60") && !(a.Name.LocalName is "activeCell" or "sqref" && a.Value == "A1")).OrderBy(a => a.Name.LocalName).Select(a => a.Name.LocalName + "=" + a.Value))}>{string.Concat(e.Elements().Select(Plain).Where(t => t != "<selection ></>"))}</>";

    [Theory]
    [MemberData(nameof(Names))]
    public void WhatExcelSavedIsUnderstood(string name)
    {
        var (file, seen) = Excel.Value[name];
        if (Environment.GetEnvironmentVariable("MATRIX_SAMPLES") is { Length: > 0 } folder && name is "split-scrolled" or "split-zoom150" or "frozen-scrolled" or "breaks-split" or "drag-right" or "layout-zoom")
        {
            // For the window test.
            File.WriteAllBytes(Path.Combine(folder, "views-" + name + ".xlsx"), file);
        }
        var s = XlsxReader.Read(file, Hu).Sheets[0];
        Assert.Equal((int)Told(seen, "view"), (int)s.ViewAs + 1);
        Assert.Equal(Told(seen, "zoom") / 100, s.Zoom);
        var isFrozen = seen.Contains("freeze=True", StringComparison.Ordinal);
        Assert.Equal(isFrozen, s.FrozenRows + s.FrozenCols > 0);
        var isCut = !isFrozen && seen.Contains("split=True", StringComparison.Ordinal);
        Assert.Equal(isCut, s.Cut is not null);
        if (isFrozen)
        {
            Assert.Equal((Told(seen, "row"), Told(seen, "col")), (s.FrozenRows, s.FrozenCols));
        }
        if (s.Cut is { } cut)
        {
            // Excel says it in points of the screen, without its own heads. On paper it counts the margins, and rounds in between.
            var off = s.ViewAs == ViewKind.Pages ? 60 : 6;
            Assert.InRange(cut.Down * s.Zoom * 0.75, Told(seen, "down") - off, Told(seen, "down") + off);
            Assert.InRange(cut.Across * s.Zoom * 0.75, Told(seen, "across") - off, Told(seen, "across") + off);
        }
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void WhatExcelSavedIsStillThereAfterwards(string name)
    {
        var book = XlsxReader.Read(Excel.Value[name].File, Hu);
        var s = book.Sheets[0];
        var before = Plain(s.Element("sheetViews")!);
        // The sheet is written anew, with where the user is.
        new Editor(book).SetInput(s, 2, 0, "valami más");
        s.LastView = Left(s);
        var again = Again(book).Sheets[0];
        Assert.Equal(before, Plain(again.Element("sheetViews")!));
        Assert.True(WindowCut.IsSame(s.Cut, again.Cut));
        Assert.Equal(PageBreaks.Of(s).Rows, PageBreaks.Of(again).Rows);
        Assert.Equal(PageBreaks.Of(s).Cols, PageBreaks.Of(again).Cols);
        Assert.Equal(PageSettings.Of(s), PageSettings.Of(again));
    }

    [Fact]
    public void TheWindowIsCutAndWholeAgain()
    {
        var c = new Calc("hu-HU").Fill("A1", "a|b|c/1|2|3/4|5|6");
        var before = Views(c.S);
        c.Ed.CutWindow(c.S, new WindowCut(120, 0));
        Assert.Equal(120, c.S.Cut!.Down, 0.1);
        Assert.Equal(0, c.S.Cut.Across);
        Assert.Equal(0, c.S.FrozenRows);
        c.Ed.CutWindow(c.S, new WindowCut(120, 300));
        var both = Again(c.Book).Sheets[0].Cut!;
        Assert.Equal(300, both.Across, 0.1);
        Assert.Equal(120, both.Down, 0.1);
        var steps = c.Book.History.Position;
        c.Ed.CutWindow(c.S, new WindowCut(120, 300));
        Assert.Equal(steps, c.Book.History.Position);
        c.Ed.CutWindow(c.S, null);
        Assert.Null(c.S.Cut);
        Assert.Null(Again(c.Book).Sheets[0].Element("sheetViews")!.Descendants(c.S.N + "pane").FirstOrDefault());
        c.Book.History.Undo();
        Assert.Equal(300, c.S.Cut!.Across, 0.1);
        c.Book.History.Undo();
        c.Book.History.Undo();
        Assert.Equal(before, Views(c.S));
    }

    [Fact]
    public void ACutAndFrozenRowsTakeEachOthersPlace()
    {
        var c = new Calc("hu-HU").Fill("A1", "a|b|c/1|2|3/4|5|6");
        c.Ed.Freeze(c.S, 1, 1);
        c.Ed.CutWindow(c.S, new WindowCut(100, 0));
        Assert.Equal((0, 0), (c.S.FrozenRows, c.S.FrozenCols));
        Assert.NotNull(c.S.Cut);
        PreservationTests.AssertValid(XlsxWriter.Write(c.Book));
        c.Ed.Freeze(c.S, 2, 0);
        Assert.Null(c.S.Cut);
        Assert.Equal((2, 0), (c.S.FrozenRows, c.S.FrozenCols));
        c.Ed.LookAt(c.S, ViewKind.Pages);
        Assert.Equal((ViewKind.Pages, 0), (c.S.ViewAs, c.S.FrozenRows));
        PreservationTests.AssertValid(XlsxWriter.Write(c.Book));
        c.Ed.LookAt(c.S, ViewKind.Normal, 2);
        Assert.Equal((ViewKind.Normal, 2), (c.S.ViewAs, c.S.FrozenRows));
        c.Book.History.Undo();
        Assert.Equal((ViewKind.Pages, 0), (c.S.ViewAs, c.S.FrozenRows));
        // Excel shows a sheet with frozen rows in the usual way, whatever the file says; so do we.
        c.Ed.Freeze(c.S, 1, 0);
        Assert.Equal((ViewKind.Normal, 1), (c.S.ViewAs, c.S.FrozenRows));
        c.Ed.LookAt(c.S, ViewKind.Breaks);
        Assert.Equal((ViewKind.Breaks, 1), (c.S.ViewAs, c.S.FrozenRows));
    }

    /// <summary>Excel freezes the rows that are seen first. A file it had saved scrolled down lost its header when it was frozen here: Excel held row 11 at the top, and hid the ten above it.</summary>
    [Fact]
    public void TheFirstRowIsFrozenWhereverTheSheetWasScrolledTo()
    {
        var book = XlsxReader.Read(Excel.Value["split-scrolled"].File, Hu);
        var s = book.Sheets[0];
        new Editor(book).CutWindow(s, null);
        Assert.NotEqual(default, s.ViewTopLeft);
        new Editor(book).Freeze(s, 1, 0);
        var again = Again(book).Sheets[0];
        Assert.Equal((1, default(CellPos), default(CellPos)), (again.FrozenRows, again.FrozenFrom, again.ViewTopLeft));
        Assert.True(again.ScrolledTo.Row >= 1);
    }

    /// <summary>And one that Excel had frozen while it was scrolled shows the same rows here.</summary>
    [Fact]
    public void RowsThatWereFrozenWhileScrolledStay()
    {
        var s = XlsxReader.Read(Excel.Value["frozen-scrolled"].File, Hu).Sheets[0];
        Assert.Equal((4, 2), (s.FrozenRows, s.FrozenCols));
        Assert.Equal((new CellPos(10, 2), new CellPos(29, 4)), (s.FrozenFrom, s.ScrolledTo));
    }

    [Fact]
    public void EveryViewKeepsItsZoom()
    {
        var c = new Calc("hu-HU").Fill("A1", "a|b");
        void Look(ViewKind kind, double zoom)
        {
            c.Ed.LookAt(c.S, kind);
            c.S.LastView = Left(c.S) with { Zoom = zoom, Zooms = new Dictionary<ViewKind, double>(c.S.LastView?.Zooms ?? new Dictionary<ViewKind, double>()) { [kind] = zoom } };
        }
        Look(ViewKind.Normal, 1.2);
        Look(ViewKind.Breaks, 0.8);
        Look(ViewKind.Pages, 0.7);
        var again = Again(c.Book).Sheets[0];
        Assert.Equal((ViewKind.Pages, 0.7, 1.2, 0.8, 0.7), (again.ViewAs, again.Zoom, again.ZoomIn(ViewKind.Normal), again.ZoomIn(ViewKind.Breaks), again.ZoomIn(ViewKind.Pages)));
        // The same as Excel writes for the same steps.
        Assert.Equal(Plain(XlsxReader.Read(Excel.Value["layout-all"].File, Hu).Sheets[0].Element("sheetViews")!), Plain(again.Element("sheetViews")!));
        // 100% among the breaks is not what is usual there, and has to be said.
        Look(ViewKind.Breaks, 1);
        Look(ViewKind.Normal, 1);
        again = Again(c.Book).Sheets[0];
        Assert.Equal((1.0, 1.0), (again.Zoom, again.ZoomIn(ViewKind.Breaks)));
    }

    [Fact]
    public void ACutStaysAtItsRowsWhenTheZoomChanges()
    {
        var c = new Calc("hu-HU").Fill("A1", "a|b");
        c.Ed.CutWindow(c.S, new WindowCut(120, 128));
        c.S.LastView = Left(c.S) with { Zoom = 1.5, TopLeft = new CellPos(6, 2) };
        var again = Again(c.Book).Sheets[0];
        Assert.Equal(1.5, again.Zoom);
        Assert.Equal(120, again.Cut!.Down, 0.2);
        Assert.Equal(128, again.Cut.Across, 0.2);
        // Excel's own numbers for six rows and two columns at 150%, within three pixels.
        var pane = again.Element("sheetViews")!.Descendants(again.N + "pane").Single();
        Assert.InRange((double)pane.Attribute("ySplit")!, 3135 - 45, 3135 + 45);
        Assert.InRange((double)pane.Attribute("xSplit")!, 3480 - 45, 3480 + 45);
    }

    // ---- Breaks that are moved ----

    /// <summary>Every view has a zoom of its own, and the file keeps a cut in the pixels of the screen.</summary>
    [Fact]
    public void ACutStaysAtItsRowsInEveryView()
    {
        var c = new Calc();
        c.Ed.CutWindow(c.S, new WindowCut(200, 128));
        c.S.LastView = Left(c.S) with { Zoom = 1.5, Zooms = new Dictionary<ViewKind, double> { [ViewKind.Breaks] = 0.6, [ViewKind.Pages] = 0.75 } };
        var s = Again(c.Book).Sheets[0];
        var ed = new Editor(s.Book);
        var usual = Views(s);
        foreach (var kind in new[] { ViewKind.Breaks, ViewKind.Pages, ViewKind.Normal, ViewKind.Pages, ViewKind.Breaks, ViewKind.Normal })
        {
            ed.LookAt(s, kind);
            Assert.InRange(s.Cut!.Down, 198.5, 201.5);
            Assert.InRange(s.Cut!.Across, 126.5, 129.5);
            var again = Again(s.Book).Sheets[0];
            Assert.Equal(kind, again.ViewAs);
            Assert.InRange(again.Cut!.Down, 197.5, 202.5);
        }
        while (s.Book.History.CanUndo)
        {
            s.Book.History.Undo();
        }
        Assert.Equal(usual, Views(s));
    }

    private static string Breaks(Sheet s) => $"{string.Join(",", PageBreaks.Of(s).Rows.Select(r => r + 1))}|{string.Join(",", PageBreaks.Of(s).Cols.Select(A1.Col))}|{PageSettings.Of(s).Scale}";

    /// <summary>What Excel makes of the same moves (its paper holds 48 rows here, ours is measured by whoever draws it, and says how small it has to be).</summary>
    [Theory]
    [InlineData("drag-up", true, 48, 39, null)]
    [InlineData("drag-down", true, 48, 69, 69)]
    [InlineData("drag-second", true, 96, 89, null)]
    [InlineData("drag-left", false, 9, 5, null)]
    [InlineData("drag-right", false, 9, 13, 73)]
    public void ABreakIsMovedAsInExcel(string name, bool rows, int from, int to, int? scale)
    {
        var book = XlsxReader.Read(Excel.Value["drag-none"].File, Hu);
        new Editor(book).MoveBreak(book.Sheets[0], rows, from, to, scale);
        var excel = XlsxReader.Read(Excel.Value[name].File, Hu).Sheets[0];
        Assert.Equal(Breaks(excel), Breaks(Again(book).Sheets[0]));
        Assert.Equal(excel.Element(rows ? "rowBreaks" : "colBreaks")!.ToString(), book.Sheets[0].Element(rows ? "rowBreaks" : "colBreaks")!.ToString());
        book.History.Undo();
        Assert.Equal("||100", Breaks(book.Sheets[0]));
    }

    [Fact]
    public void ABreakTakesAwayThoseItIsMovedOver()
    {
        // Excel: "drag-over", 31 and 61 set, the first one moved to 65.
        var c = new Calc("hu-HU").Fill("A1", "a/b");
        c.Ed.BreakPage(c.S, Calc.Range("A31"), true, true);
        c.Ed.BreakPage(c.S, Calc.Range("A61"), true, true);
        c.Ed.BreakPage(c.S, Calc.Range("C1"), false, true);
        c.Ed.MoveBreak(c.S, true, 30, 64, 75);
        Assert.Equal("65|C|75", Breaks(c.S));
        c.Book.History.Undo();
        Assert.Equal("31,61|C|100", Breaks(c.S));
        c.Ed.MoveBreak(c.S, true, 60, 20);
        Assert.Equal("21|C|100", Breaks(c.S));
        Assert.Throws<EditRefusedException>(() => c.Ed.MoveBreak(c.S, true, 20, 0));
        // Fitted to a width the size is not anybody's to say.
        c.Ed.SetPage(c.S, PageSettings.Of(c.S) with { FitWidth = true });
        c.Ed.MoveBreak(c.S, true, 20, 80, 50);
        Assert.Equal("81|C|100", Breaks(c.S));
        Assert.True(PageSettings.Of(c.S).FitWidth);
    }

    [Fact]
    public void SheetsThatAreTogetherKeepTheirWindows()
    {
        var c = new Calc("hu-HU").Fill("A1", "a/b");
        c.Ed.AddSheet(1);
        c.Ed.SetTogether([.. c.Book.Sheets]);
        foreach (var act in new Action[] { () => c.Ed.CutWindow(c.S, new WindowCut(100, 0)), () => c.Ed.LookAt(c.S, ViewKind.Pages), () => c.Ed.MoveBreak(c.S, true, 5, 9) })
        {
            Assert.Equal("refused.together", Assert.Throws<EditRefusedException>(act).Key[..16]);
        }
    }

    /// <summary>Whatever stands in the file, the sheet can be shown.</summary>
    [Fact]
    public void ADamagedWindowDoesNoHarm()
    {
        var random = new Random(45);
        string[] numbers = ["0", "-5", "1", "3", "2100", "1E300", "NaN", "-1E300", "abc", "", "99999999999", "0.5"], cells = ["A1", "XFD1048576", "ZZZZ9", "", "5", "C7", "A0"];
        for (var i = 0; i < 400; i++)
        {
            var book = XlsxReader.Read(Excel.Value[random.Next(2) == 0 ? "split-both" : "frozen-scrolled"].File, Hu);
            var s = book.Sheets[0];
            var views = new XElement(s.Element("sheetViews")!);
            var (view, pane) = (views.Elements().First(), views.Descendants(s.N + "pane").First());
            T Any<T>(IReadOnlyList<T> all) => all[random.Next(all.Count)];
            for (var n = random.Next(1, 5); n > 0; n--)
            {
                var (e, name, value) = random.Next(7) switch
                {
                    0 => (pane, "xSplit", Any(numbers)), 1 => (pane, "ySplit", Any(numbers)), 2 => (pane, "topLeftCell", Any(cells)), 3 => (view, "topLeftCell", Any(cells)),
                    4 => (pane, "state", Any(new[] { "frozen", "split", "frozenSplit", "x", "" })), 5 => (view, Any(new[] { "zoomScale", "zoomScaleNormal", "zoomScaleSheetLayoutView", "zoomScalePageLayoutView" }), Any(numbers)),
                    _ => (view, "view", Any(new[] { "pageLayout", "pageBreakPreview", "x", "normal" })),
                };
                e.SetAttributeValue(name, value);
            }
            book.History.Run("undo.view", () => book.SetXml(s, "sheetViews", views));
            Assert.InRange(s.Zoom, 0.1, 4);
            Assert.InRange(s.FrozenRows, 0, A1.MaxRows - 1);
            Assert.InRange(s.FrozenFrom.Row, 0, A1.MaxRows - 1);
            Assert.InRange(s.ScrolledTo.Row, 0, A1.MaxRows + A1.MaxRows);
            Assert.True(s.Cut is null or { Down: >= 0 and <= WindowCut.Most, Across: >= 0 and <= WindowCut.Most });
            _ = (s.ViewAs, s.ActivePart, s.ActiveCell);
            s.LastView = Left(s) with { Zoom = 1.3 };
            var ed = new Editor(book);
            ed.SetInput(s, 0, 0, "x");
            ed.CutWindow(s, new WindowCut(50, 60));
            ed.LookAt(s, Any(Enum.GetValues<ViewKind>()));
            // What nobody has touched stays as wrong as it was; the file can be read again all the same.
            Assert.Equal(s.ViewAs, XlsxReader.Read(XlsxWriter.Write(book), Hu).Sheets[0].ViewAs);
        }
    }

    /// <summary>What Excel has to say about our windows: written for local-tools/tablazatkezelo/excel/views.ps1 -Look, with what it should see beside each.</summary>
    [Fact]
    public void FilesOfWindowsForExcel()
    {
        if (Environment.GetEnvironmentVariable("MATRIX_EXCEL") is not { Length: > 0 } work)
        {
            return;
        }
        var folder = Directory.CreateDirectory(Path.Combine(work, "views")).FullName;
        void Make(string name, Action<Calc> act, SheetView? left = null)
        {
            var c = new Calc("hu-HU");
            c.Book.History.Run("undo.type", () =>
            {
                for (var i = 0; i < 200 * 26; i++)
                {
                    c.Book.Put(c.S, i / 26, i % 26, new Cell((((i / 26) + 1) * 100.0) + (i % 26), null, 0));
                }
            });
            act(c);
            c.S.LastView = left;
            File.WriteAllBytes(Path.Combine(folder, name + ".xlsx"), XlsxWriter.Write(c.Book));
        }
        SheetView At(string active, string top, double zoom = 1) => new(Calc.At(active) is var (r, c) ? new CellPos(r, c) : default, Calc.Range(active), Calc.At(top) is var (t, l) ? new CellPos(t, l) : default, zoom);
        Make("cut-rows", c => c.Ed.CutWindow(c.S, new WindowCut(120, 0)), At("B103", "A100") with { First = new CellPos(4, 0), IsLow = true });
        Make("cut-both", c => c.Ed.CutWindow(c.S, new WindowCut(120, 128)), At("H103", "F100") with { First = new CellPos(4, 1), IsLow = true, IsRight = true });
        Make("cut-both-150", c => c.Ed.CutWindow(c.S, new WindowCut(120, 128)), At("C6", "F100", 1.5) with { First = new CellPos(4, 1) });
        Make("cut-both-60", c => c.Ed.CutWindow(c.S, new WindowCut(120, 128)), At("G6", "F100", 0.6) with { First = new CellPos(4, 1), IsRight = true });
        Make("cut-gone", c => { c.Ed.CutWindow(c.S, new WindowCut(120, 128)); c.Ed.CutWindow(c.S, null); }, At("C30", "B20"));
        Make("frozen", c => c.Ed.Freeze(c.S, 2, 1), At("C30", "C20"));
        Make("breaks", c => { c.Ed.LookAt(c.S, ViewKind.Breaks); c.Ed.MoveBreak(c.S, true, 50, 39); }, At("C3", "A1", 0.8) with { Zooms = new Dictionary<ViewKind, double> { [ViewKind.Normal] = 1.2 } });
        Make("breaks-cut", c => { c.Ed.LookAt(c.S, ViewKind.Breaks); c.Ed.CutWindow(c.S, new WindowCut(200, 0)); c.Ed.MoveBreak(c.S, false, 9, 5); c.Ed.MoveBreak(c.S, true, 50, 69, 71); }, At("C3", "A60", 0.7));
        Make("cut-then-breaks", c => { c.Ed.CutWindow(c.S, new WindowCut(120, 128)); c.Ed.LookAt(c.S, ViewKind.Breaks); }, At("C3", "F60", 0.6) with { First = new CellPos(4, 1) });
        Make("cut-then-paper", c => { c.Ed.CutWindow(c.S, new WindowCut(200, 0)); c.Ed.LookAt(c.S, ViewKind.Pages); }, At("C3", "A60", 0.7));
        Make("breaks-frozen", c => { c.Ed.Freeze(c.S, 1, 0); c.Ed.LookAt(c.S, ViewKind.Breaks); }, At("C30", "A20", 1));
        Make("paper", c => c.Ed.LookAt(c.S, ViewKind.Pages), At("C3", "A1", 0.7) with { Zooms = new Dictionary<ViewKind, double> { [ViewKind.Normal] = 1.2, [ViewKind.Breaks] = 1 } });
        Make("paper-frozen", c => { c.Ed.Freeze(c.S, 1, 0); c.Ed.LookAt(c.S, ViewKind.Pages); }, At("C60", "A51"));
        Make("paper-back", c => { c.Ed.Freeze(c.S, 1, 0); c.Ed.LookAt(c.S, ViewKind.Pages); c.Ed.LookAt(c.S, ViewKind.Normal, 1); }, At("C60", "A51", 1.1));
        output.WriteLine(folder);
    }
}
