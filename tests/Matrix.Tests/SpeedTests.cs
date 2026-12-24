// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Matrix.Sheets.Pivots;
using Xunit;

namespace Matrix.Tests;

/// <summary>What is measured runs after the other tests and by itself: they share the garbage collector, which stops all of them.</summary>
[CollectionDefinition(nameof(SpeedTests), DisableParallelization = true)]
public class SpeedCollection;

/// <summary>Large lists and text files do not make one wait.</summary>
[Collection(nameof(SpeedTests))]
public class SpeedTests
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
}
