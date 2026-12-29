// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using Matrix.Sheets.Charts;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Matrix.Sheets.Pivots;
using Xunit;
using Xunit.Abstractions;

namespace Matrix.Tests;

/// <summary>What is measured runs after the other tests and by itself: they share the garbage collector, which stops all of them.</summary>
[CollectionDefinition(nameof(SpeedTests), DisableParallelization = true)]
public class SpeedCollection;

/// <summary>Large lists and text files do not make one wait.</summary>
[Collection(nameof(SpeedTests))]
public class SpeedTests(ITestOutputHelper output)
{
    /// <summary>A big file is read in a moment.</summary>
    [Fact]
    public void ManyRowsAreReadQuickly()
    {
        var sb = new StringBuilder("Dátum;Név;Összeg\n");
        for (var i = 0; i < 100_000; i++)
        {
            sb.Append(CultureInfo.InvariantCulture, $"2026.{i % 12 + 1:00}.{i % 28 + 1:00}.;Partner {i % 97};{i % 9000},50\n");
        }
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var s = Csv.Read(Encoding.UTF8.GetBytes(sb.ToString()), CultureInfo.GetCultureInfo("hu-HU"), "Lap").Sheets[0];
        Assert.Equal(100_001, s.UsedArea.Rows);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(15), watch.Elapsed.ToString());
    }

    /// <summary>Groups, calculated fields and another arrangement for a pivot table of a long list, also by a column where every row has an entry of its own.</summary>
    [Fact]
    public void PivotTablesOfALongListAreArrangedQuickly()
    {
        const int rows = 60_000;
        var sb = new StringBuilder("Nap;Bolt;Sorszám;Összeg;Darab\n");
        for (var i = 0; i < rows; i++)
        {
            sb.Append(CultureInfo.InvariantCulture, $"2026.{i % 12 + 1:00}.{i % 28 + 1:00}.;Bolt {i % 97};S-{i:000000};{i % 9000};{i % 7 + 1}\n");
        }
        var book = Csv.Read(Encoding.UTF8.GetBytes(sb.ToString()), CultureInfo.GetCultureInfo("hu-HU"), "Lap");
        var ed = new Editor(book);
        PivotTable Now() => book.Sheets.SelectMany(s => s.Pivots.All).Single();
        void Took(string what, double most, Action act)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            act();
            _ = ed.PivotProblem(Now());
            output.WriteLine($"{what}: {watch.ElapsedMilliseconds} ms");
            Assert.True(watch.Elapsed.TotalSeconds < most, $"{what}: {watch.Elapsed}");
        }
        PivotPlan Plan() => ed.PlanOf(Now(), ed.SourceOf(Now()))!;
        Took("made", 15, () => ed.AddPivot(ed.PivotSourceOf(ed.ListAt(book.Sheets[0], Area.Of(1, 1))), new PivotPlan { Rows = [new(1)], Values = [new(3)] }, "Kimutatás"));
        Took("a group", 20, () => ed.GroupPivot(Now(), "Bolt", ["Bolt 1", "Bolt 2", "Bolt 3"], "Első"));
        Took("a calculated field", 20, () => ed.SetPivotField(Now(), null, "Átlagár", "'Összeg'/Darab"));
        Took("another arrangement", 20, () => ed.ChangePivot(Now(), Plan() with { Rows = [Plan().Rows[0], new(0, PivotUnit.Months)], LargestFirst = true }));
        // A chart of all that, which goes along with every step from here on.
        Took("a chart of it", 5, () => ed.AddPivotChart(Now(), new ChartForm(ChartKind.Column), null, PivotChartTests.Place));
        Took("something left out of it", 20, () => ed.ChoosePivot(Now(), Editor.LeversOf(Now())[^1].Field, [Editor.ItemsOf(Now(), Editor.LeversOf(Now())[^1].Field)[0].Name]));
        Took("a row for each entry", 40, () => ed.ChangePivot(Now(), new PivotPlan { Rows = [new(2)], Values = [new(3)] }));
        // Moving the chart does not work the table out again; the chart is only read.
        Took("the chart moved", 3, () =>
        {
            var sheet = Now().Sheet;
            ed.PlaceDrawing(sheet, Drawing.Of(sheet)[0], PivotChartTests.Place with { From = new(2, 9), To = new(17, 15) }, false);
            Assert.Equal(rows, Editor.SizeOfChart(Now()).Points);
        });
        Took("a group of many", 60, () => ed.GroupPivot(Now(), "Sorszám", [.. Enumerable.Range(0, 30_000).Select(i => $"S-{i:000000}")], "Fele"));
        Assert.Single(ed.PivotPartiesOf(Now(), "Sorszám").Groups);
        Took("only the groups", 40, () => ed.ChangePivot(Now(), Plan() with { Rows = [Plan().Rows[0]] }));
        Took("taken apart", 60, () => ed.UngroupPivot(Now(), "Sorszám", null));
        Assert.Equal(rows, ed.PivotPartiesOf(Now(), "Sorszám").Alone.Count);
    }

    /// <summary>A press on a slicer of a long list is answered at once, also when the slicer has as many items as the list has rows.</summary>
    [Fact]
    public void SlicersOfALongListAreQuick()
    {
        const int rows = 60_000;
        var sb = new StringBuilder("Nap;Bolt;Sorszám;Összeg\n");
        for (var i = 0; i < rows; i++)
        {
            sb.Append(CultureInfo.InvariantCulture, $"2026.{i % 12 + 1:00}.{i % 28 + 1:00}.;Bolt {i % 97};S-{i:000000};{i % 9000}\n");
        }
        var book = Csv.Read(Encoding.UTF8.GetBytes(sb.ToString()), CultureInfo.GetCultureInfo("hu-HU"), "Lap");
        var (ed, s) = (new Editor(book), book.Sheets[0]);
        var took = new List<(string What, long Ms)>();
        void Took(string what, int limit, Action act)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            act();
            took.Add((what, watch.ElapsedMilliseconds));
            Assert.True(watch.ElapsedMilliseconds < limit, $"{what}: {watch.ElapsedMilliseconds} ms; " + string.Join(", ", took));
        }
        DrawingPlace place = new(new CellPos(1, 6), (0, 0), new CellPos(12, 9), (0, 0), (0, 0), (400, 200));
        Matrix.Sheets.Slicers.Slicer Of(string name) => book.Slicers.All.Single(x => x.Name == name);
        ed.MakeTable(s, new Area(0, 0, rows, 3), true);
        Took("two slicers", 3000, () =>
        {
            ed.AddSlicer(book.Tables[0], "Bolt", place);
            ed.AddSlicer(book.Tables[0], "Sorszám", place);
        });
        Took("items of one", 1000, () => Assert.Equal(97, ed.SliceItems(Of("Bolt").Cache).Count));
        Took("a different one in each row", 2500, () => Assert.Equal(rows, ed.SliceItems(Of("Sorszám").Cache).Count));
        Took("one shop", 2500, () => ed.Slice(Of("Bolt"), ["Bolt 5"]));
        Assert.Equal(Enumerable.Range(0, rows).Count(i => i % 97 == 5), Enumerable.Range(1, rows).Count(r => !s.Cells.Props(r).Hidden));
        Took("everything again", 2500, () => ed.Slice(Of("Bolt"), null));
        var pivot = ed.AddPivot(ed.PivotSourceOf(ed.ListAt(s, Area.Of(1, 1))), new PivotPlan { Rows = [new PivotBy(0, PivotUnit.Months)], Values = [new PivotAsk(3)] }, "Kimutatás").Table;
        Took("a slicer and a timeline of a pivot table", 12000, () =>
        {
            ed.AddSlicer(pivot, "Bolt", false, place);
            ed.AddSlicer(book.Sheets[1].Pivots.All[0], "Nap", true, place);
        });
        var name = book.Slicers.On(book.Sheets[1]).Single(x => !x.IsTimeline).Name;
        Took("one shop in the pivot table", 3000, () => ed.Slice(Of(name), ["Bolt 5"]));
        Took("a month", 3000, () => ed.SliceDays(book.Slicers.All.Single(x => x.IsTimeline), (46054, 46081)));
        Assert.Equal(Enumerable.Range(0, rows).Where(i => i % 97 == 5 && i % 12 == 1).Sum(i => (double)(i % 9000)), book.Sheets[1].ValueAt(book.Sheets[1].Pivots.All[0].Body.Row2, 2).Number);
        output.WriteLine(string.Join(", ", took));
    }

    /// <summary>A seventh of the largest sheet there can be: reading, typing, sorting, saving, and what it takes to keep.</summary>
    [Fact]
    public void LongSheetsAreQuickAndSmall()
    {
        const int rows = 150_000;
        var file = BigFiles.Rows(rows);
        var took = new List<(string What, long Ms)>();
        T Took<T>(string what, int limit, Func<T> act)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var result = act();
            took.Add((what, watch.ElapsedMilliseconds));
            Assert.True(watch.ElapsedMilliseconds < limit, $"{what}: {watch.ElapsedMilliseconds} ms; " + string.Join(", ", took));
            return result;
        }
        static long Held() => GC.GetTotalMemory(true);
        var before = Held();
        var book = Took("read", 8000, () => XlsxReader.Read(file, CultureInfo.GetCultureInfo("hu-HU")));
        var (ed, s, sum) = (new Editor(book), book.Sheets[0], book.Sheets[1]);
        var each = (Held() - before - file.Length) / (double)(rows * s.UsedArea.Cols);
        Assert.True(each < 130, $"{each:0} bytes for a cell");
        var total = sum.ValueAt(0, 0).Number;
        Assert.Equal(Enumerable.Range(0, rows).Sum(i => BigFiles.Line(i).Quantity * BigFiles.Line(i).Price), total, 3);
        Took("one number typed", 1000, () =>
        {
            ed.SetInput(s, 5, 4, "1000");
            return 0;
        });
        Assert.NotEqual(total, sum.ValueAt(0, 0).Number);
        book.History.Undo();
        // A column of formulas: their looks change, and nothing is worked out for that.
        Took("a column of formulas made bold", 1200, () =>
        {
            ed.SetStyle(s, [new Area(0, 6, A1.MaxRows - 1, 6)], new StyleChange { Bold = true });
            return 0;
        });
        Assert.True(book.Styles[s.StyleAt(777, 6)].Bold && s.Cells.Get(777, 6)?.Formula is not null);
        book.History.Undo();
        Took("looked for what is not there", 2500, () =>
        {
            Assert.Empty(ed.FindAll(s, new FindOptions("nincs ilyen")));
            return 0;
        });
        Took("filtered", 3000, () =>
        {
            ed.ToggleFilter(s, Area.Of(1, 1));
            ed.SetFilter(s, s.Filters.Single().Area, null, 2, new FilterChoice { Rules = [new FilterRule("equal", "x*")] });
            return 0;
        });
        Assert.True(s.Cells.Props(rows).Hidden && s.Filters.Single().Area.Row2 == rows);
        book.History.Undo();
        book.History.Undo();
        Assert.False(s.Cells.Props(rows).Hidden);
        Took("sorted", 8000, () =>
        {
            ed.Sort(s, new Area(0, 0, rows, 6), [new Matrix.Sheets.Editing.SortKey(5, false)], true);
            return 0;
        });
        Assert.Equal(total, sum.ValueAt(0, 0).Number, 3);
        var sorted = (Held() - before - file.Length) / (double)(rows * s.UsedArea.Cols);
        Assert.True(sorted < 220, $"{sorted:0} bytes for a cell with the way back");
        var bytes = Took("written", 6000, () => XlsxWriter.Write(book));
        Took("checked", 6000, () =>
        {
            XlsxWriter.Verify(book, bytes);
            return 0;
        });
        GC.KeepAlive(book);
    }

    /// <summary>Lookups by the thousand in the same list, and formats by the thousand on one column.</summary>
    [Fact]
    public void ManyLookupsAndFormatsAreQuick()
    {
        // Going through the list for each of them would be two thousand million comparisons.
        var file = BigFiles.Lookups(40_000, 50_000);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var book = XlsxReader.Read(file, CultureInfo.GetCultureInfo("hu-HU"));
        Assert.Equal(777 * 31L % 50_000 * 10.0, book.Sheets[1].ValueAt(777, 1).Number);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(8), "lookups: " + watch.Elapsed);
        var colours = XlsxReader.Read(BigFiles.Colours(30_000, 4, 20_000), CultureInfo.GetCultureInfo("hu-HU"));
        watch.Restart();
        new Editor(colours).SetStyle(colours.Sheets[0], [new Area(0, 0, 29_999, 0)], new StyleChange { Bold = true });
        Assert.True(colours.Styles[colours.Sheets[0].StyleAt(77, 0)].Bold);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1.5), "formats: " + watch.Elapsed);
    }

    /// <summary>Long tables that refer to each other: neither typing nor deleting looks through all of them.</summary>
    [Fact]
    public void LongLinkedTablesAreQuick()
    {
        const int rows = 50_000, people = 5_000;
        var bytes = Encoding.UTF8.GetBytes("Kód;Név;;Szám;Vevő;Összeg\n" + string.Concat(Enumerable.Range(0, rows).Select(i => $"{(i < people ? $"V{i:0000};Vevő Neve {i}" : ";")};;{i + 1};V{i * 7 % people:0000};{i % 5000}\n")));
        var book = Csv.Read(bytes, CultureInfo.GetCultureInfo("hu-HU"), "Lap");
        var (ed, s) = (new Editor(book), book.Sheets[0]);
        var parent = ed.MakeTable(s, new Area(0, 0, people, 1), true);
        var child = ed.MakeTable(s, new Area(0, 3, rows, 5), true);
        var took = new List<(string What, long Ms)>();
        void Took(string what, int limit, Action act)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            act();
            took.Add((what, watch.ElapsedMilliseconds));
            Assert.True(watch.ElapsedMilliseconds < limit, $"{what}: {watch.ElapsedMilliseconds} ms; " + string.Join(", ", took));
        }
        Took("advice", 1500, () => Assert.Equal(1, LinkAdvice.Best(child)?.Column));
        Took("link", 3000, () => ed.SetLink(child, 1, parent, 0));
        Took("rule", 3000, () => ed.SetColumnRule(child, 0, true, true));
        Took("a hundred numbers", 2000, () =>
        {
            for (var i = 0; i < 100; i++)
            {
                ed.SetInput(s, 1 + i, 3, (rows + 100 + i).ToString(CultureInfo.InvariantCulture));
            }
        });
        Took("a hundred references", 2000, () =>
        {
            for (var i = 0; i < 100; i++)
            {
                ed.SetInput(s, 1 + i, 4, $"V{i:0000}");
            }
        });
        Took("a new name", 1500, () => ed.SetInput(s, 1, 0, "W0000"));
        Took("refusing to delete", 4000, () => Assert.Throws<EditRefusedException>(() => ed.DeleteTableRows(parent, 1, 1)));
        Took("everything that is wrong", 1500, () => Assert.Empty(book.Relations.Flaws(child)));
        Took("a question", 2000, () => Assert.Equal(10, ed.Ask(child, new([new("Szám")], [new(new("Név", "Vevő"), Matrix.Common.Forms.QueryTest.Equal, "Vevő Neve 4000")])).Count));
        Took("undoing it all", 6000, () =>
        {
            while (book.History.CanUndo)
            {
                book.History.Undo();
            }
        });
    }

    /// <summary>The form of a long list opens at once, and all of the list is searched in a moment.</summary>
    [Fact]
    public void TheFormOfALongListIsQuick()
    {
        const int rows = 50_000;
        var bytes = Encoding.UTF8.GetBytes("Nap;Kategória;Név;Összeg\n" + string.Concat(Enumerable.Range(0, rows).Select(i => $"2026.{i % 12 + 1:00}.{i % 28 + 1:00};Fajta {i * 7 % 200};Vevő Neve {i};{i % 5000}\n")));
        var book = Csv.Read(bytes, CultureInfo.GetCultureInfo("hu-HU"), "Lap");
        var (ed, s) = (new Editor(book), book.Sheets[0]);
        var records = new Matrix.Sheets.Forms.TableRecords(ed, ed.MakeTable(s, s.UsedArea, true), _ => ("", ""));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var session = new Matrix.Common.Forms.RecordSession(records, rows / 2);
        Assert.Equal(rows, records.Count);
        for (var i = 0; i < 100; i++)
        {
            session.Go(i * 400);
        }
        Assert.True(watch.ElapsedMilliseconds < 3000, $"going through it: {watch.ElapsedMilliseconds} ms");
        watch.Restart();
        var search = new Matrix.Common.Forms.RecordSearch(records) { Query = "vevo 49999" };
        var most = 0L;
        for (var goes = true; goes;)
        {
            var before = watch.ElapsedMilliseconds;
            goes = search.Go(25);
            most = Math.Max(most, watch.ElapsedMilliseconds - before);
        }
        Assert.Equal([49_999], search.Hits);
        Assert.True(watch.ElapsedMilliseconds < 8000, $"read and searched: {watch.ElapsedMilliseconds} ms");
        Assert.True(most < 1500, $"one go: {most} ms");
        watch.Restart();
        search.Query = "fajta 7";
        while (search.Go(25))
        {
        }
        Assert.True(search.Hits.Count > 1000 && watch.ElapsedMilliseconds < 1500, $"searched again: {watch.ElapsedMilliseconds} ms");
        watch.Restart();
        Assert.Null(records.Write(rows - 1, 1, "Másik", false));
        Assert.Equal("Másik", records.Read(rows - 1, 1).Shown);
        Assert.True(watch.ElapsedMilliseconds < 3000, $"a field written: {watch.ElapsedMilliseconds} ms");
    }

    /// <summary>Nobody waits for a list of a few years; the limits are wide, for a loaded computer takes several times as long.</summary>
    [Fact]
    public void LargeListsDoNotMakeOneWait()
    {
        const int rows = 50_000;
        var bytes = Encoding.UTF8.GetBytes("Nap;Kategória;Név;Összeg\n" + string.Concat(Enumerable.Range(0, rows).Select(i => $"2026.{i % 12 + 1:00}.{i % 28 + 1:00};Fajta {i * 7 % 200};Vevő Neve {i % 9973};{i % 5000}\n")));
        var book = Csv.Read(bytes, CultureInfo.GetCultureInfo("hu-HU"), "Lap");
        var (ed, s) = (new Editor(book), book.Sheets[0]);
        var said = new StringBuilder();
        T Timed<T>(string what, int limit, Func<T> work)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var result = work();
            said.Append(CultureInfo.InvariantCulture, $"{what} {watch.ElapsedMilliseconds} ms; ");
            Assert.True(watch.ElapsedMilliseconds < limit, said.ToString());
            return result;
        }
        var list = Timed("list", 2000, () => ed.ListAt(s, Area.Of(5, 1)));
        Assert.Equal(rows, list.Data.Rows);
        Timed("grouped", 3000, () => ed.IsGrouped(list, 1, GroupUnit.Value));
        Assert.Equal(200, Timed("summary", 4000, () => ed.Summarize(list, new SummaryPlan(1, GroupUnit.Value, 3, TotalKind.Sum))).Count);
        Assert.Equal(12, Timed("months", 4000, () => ed.Summarize(list, new SummaryPlan(0, GroupUnit.Month, 3, TotalKind.Sum))).Count);
        var source = Timed("pivot source", 2000, () => ed.PivotSourceOf(list));
        var plan = new PivotPlan { Rows = [new PivotBy(1)], Columns = [new PivotBy(0, PivotUnit.Months)], Values = [new PivotAsk(3)] };
        Timed("pivot preview", 4000, () => ed.PreviewPivot(source, plan, 8, 4));
        var pivot = Timed("pivot", 12000, () => ed.AddPivot(source, plan, "Kimutatás")).Table;
        Assert.Null(ed.PivotProblem(pivot));
        ed.SetInput(s, 1, 3, "1");
        Timed("pivot refresh", 12000, () => ed.RefreshPivot(pivot));
        ed.DeleteSheet(pivot.Sheet);
        ed.SetInput(s, 1, 3, "0");
        var repeats = Timed("repeats", 6000, () => ed.FindRepeats(list, [2]));
        Assert.Equal(rows - 9973, repeats.Extra.Count);
        Timed("split", 4000, () => ed.PreviewSplit(list, list.Column(2), new SplitPlan()));
        var subtotals = Timed("subtotals", 20000, () => ed.AddSubtotals(list, new SubtotalPlan(1, TotalKind.Sum, [3])));
        Assert.Equal(200, subtotals.Groups);
        Timed("fold", 2500, () => { ed.ShowLevel(s, true, 2); return 0; });
        Timed("remove", 20000, () => ed.RemoveSubtotals(subtotals.List));
        Timed("remove repeats", 20000, () => ed.RemoveRepeats(ed.FindRepeats(ed.ListAt(s, Area.Of(5, 1)), [2])));
        Assert.Equal(9974, s.UsedArea.Rows);
        if (Environment.GetEnvironmentVariable("MATRIX_SAMPLES") is { } folder)
        {
            File.WriteAllText(Path.Combine(folder, "lists.txt"), said.ToString());
        }
    }

    /// <summary>Playing a recording takes hardly more than doing the same without one.</summary>
    [Fact]
    public void PlayingIsAsQuickAsDoing()
    {
        var c = new Calc("hu-HU");
        c.Ed.SetInputs(c.S, [new Area(0, 0, 3999, 5)], default, "=SOR()*OSZLOP()+1");
        var area = new Area(0, 0, 3999, 5);
        long Took(Action work)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            work();
            return watch.ElapsedMilliseconds;
        }
        void Format(int n)
        {
            for (var i = 0; i < n; i++)
            {
                c.Ed.SetStyle(c.S, [area], new StyleChange { Bold = i % 2 == 0, Italic = i % 3 == 0 });
            }
        }
        Format(2);
        var plain = Took(() => Format(5));
        Recording? r = null;
        var recorded = Took(() => r = MacroTests.Record(c, () => Format(5)));
        var played = Took(() => MacroTests.Play(c, r!));
        var undone = Took(() => c.Book.History.Undo());
        var said = $"plain {plain} ms, recorded {recorded} ms, played {played} ms, undone {undone} ms";
        Assert.True(recorded < (plain * 4) + 1500 && played < (plain * 4) + 1500 && undone < (plain * 4) + 1500, said);
        if (Environment.GetEnvironmentVariable("MATRIX_SAMPLES") is { } folder)
        {
            File.WriteAllText(Path.Combine(folder, "macros.txt"), said);
        }
    }

    /// <summary>A macro that goes through a long list, reads it, writes beside it and formats some of it.</summary>
    [Fact]
    public void AMacroGoesThroughALongListQuickly()
    {
        var c = new Calc("hu-HU");
        c.Ed.SetInputs(c.S, [new Area(0, 0, 4999, 1)], default, "=SOR()*OSZLOP()");
        var program = MacroProgram.Read("legyen össz = 0\nminden i 1-től 5000-ig\n  ha MARADÉK(A{i}; 100) = 0 akkor formázd A{i}:B{i} félkövér\n  C{i} = A{i} + B{i}\n  össz = össz + C{i}\nvége\nD1 = össz\nképlet D2 = SZUM(C1:C5000)", "hu", c.Book);
        Assert.True(program.CanRun);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.True(new MacroRunner(c.Ed, program, c.S, [default], null).RunAll());
        var ran = watch.ElapsedMilliseconds;
        watch.Restart();
        Assert.Equal("37507500|37507500", c["D1"] + "|" + c["D2"]);
        c.Book.History.Undo();
        Assert.Equal("", c["C5000"] + c["D1"]);
        var undone = watch.ElapsedMilliseconds;
        var said = $"20,000 lines of a macro: {ran} ms, undone {undone} ms";
        if (Environment.GetEnvironmentVariable("MATRIX_SAMPLES") is { } folder)
        {
            File.WriteAllText(Path.Combine(folder, "written.txt"), said);
        }
        Assert.True(ran < 12_000 && undone < 4_000, said);
    }

    /// <summary>The macros of a file are looked through while it is opened: that must not be felt, not even with the longest module Excel allows.</summary>
    [Fact]
    public void LongMacrosAreReadQuickly()
    {
        var part = Matrix.Common.Ooxml.OoxmlPackage.Read(VbaSample.Large()).Bytes("xl/vbaProject.bin")!;
        Matrix.Sheets.Vba.VbaReport.Of(Matrix.Sheets.Vba.VbaProject.Read(new VbaSample { Modules = [new("A", Matrix.Sheets.Vba.VbaModuleKind.Standard, VbaSample.Budget)] }.Build()));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var project = Matrix.Sheets.Vba.VbaProject.Read(part);
        var read = watch.ElapsedMilliseconds;
        watch.Restart();
        var report = Matrix.Sheets.Vba.VbaReport.Of(project);
        var said = $"65,000 lines of VBA: read {read} ms, looked through {watch.ElapsedMilliseconds} ms";
        Assert.Equal(13_001, project.Modules.Sum(m => m.Procedures.Count));
        Assert.True(report.Statements.All > 39_000);
        if (Environment.GetEnvironmentVariable("MATRIX_SAMPLES") is { } folder)
        {
            File.WriteAllText(Path.Combine(folder, "vba.txt"), said);
        }
        Assert.True(read < 4_000 && watch.ElapsedMilliseconds < 4_000, said);
    }

    /// <summary>The longest list one may look ahead with, a "what if" table of the largest size, and one over a list of many rows.</summary>
    [Fact]
    public void WhatIfIsQuick()
    {
        var c = new Calc();
        c.Book.History.Run("test", () => Enumerable.Range(0, ForecastPlan.MostRows).ToList().ForEach(i =>
        {
            c.Book.Put(c.S, i, 0, new Cell(40_000 + i, null, 0));
            c.Book.Put(c.S, i, 1, new Cell(100 + (i % 365 / 10.0) + (i * 7919 % 13) + (i / 500.0), null, 0));
        }), null);
        var plan = new ForecastPlan(c.S, new Area(0, 1, ForecastPlan.MostRows - 1, 1), 0, 100, 365, .95, false);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        c.Ed.SuggestSeason(plan);
        output.WriteLine($"the season: {clock.ElapsedMilliseconds} ms");
        c.Ed.LookAhead(plan);
        var look = clock.ElapsedMilliseconds;
        clock.Restart();
        Smoothing.Forget();
        c.Ed.MakeForecast(plan, "Ahead");
        var make = clock.ElapsedMilliseconds;
        output.WriteLine($"looked ahead: {look} ms, the sheet: {make} ms");
        clock.Restart();
        (c["D1"], c["D2"], c["F1"]) = ("=B1*F1", "=SUM(B1:B20000)*F1", "2");
        IReadOnlyList<double> Upto(int n) => [.. Enumerable.Range(1, n).Select(i => (double)i)];
        void Table(string result, int col) => c.Ed.MakeWhatIfTable(c.S, new WhatIfTable([new(null, new CellPos(Calc.At(result).Row, 3), "All")], new(new CellPos(0, 5), "Times", Upto(WhatIfTable.MostRows)), new(new CellPos(0, 1), "First", Upto(WhatIfTable.MostColumns)), new CellPos(0, col)));
        clock.Restart();
        Table("D1", 8);
        var table = clock.ElapsedMilliseconds;
        Assert.Equal(1000 * 100, c.S.ValueAt(1001, 108).Number);
        clock.Restart();
        c["B1"] = "5";
        var typed = clock.ElapsedMilliseconds;
        Assert.False(c.Ed.HasTablesBehind);
        // One that would take minutes does not hold anybody up for longer than its two seconds.
        clock.Restart();
        Table("D2", 120);
        var heavy = clock.ElapsedMilliseconds;
        Assert.True(c.Ed.HasTablesBehind);
        clock.Restart();
        c["B7"] = "5";
        var after = clock.ElapsedMilliseconds;
        output.WriteLine($"looking ahead {look} ms, the sheet {make} ms; a table of 100,000 results {table} ms, a number typed after that {typed} ms; one that takes minutes {heavy} ms, a number typed after that {after} ms");
        Assert.True(look < 8000 && make < 16_000 && table < 8000 && typed < 8000 && heavy < 8000 && after < 8000);
    }
}
