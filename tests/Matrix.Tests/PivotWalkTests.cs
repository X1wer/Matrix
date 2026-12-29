// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using Matrix.Sheets.Charts;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Matrix.Sheets.Pivots;
using Xunit;
using static Matrix.Tests.PivotTests;

namespace Matrix.Tests;

/// <summary>
/// Pivot tables changed at random in every way there is, one step after the other, with the list changing in between. After each step the table is understood, says the same when it is arranged as it is, the
/// list is untouched, and what was refused has left no trace. MATRIX_LONG=first-last x steps tries more; with MATRIX_EXCEL the last state of each goes into "piv-random" for Excel to refresh.
/// </summary>
public class PivotWalkTests
{
    public static TheoryData<int> Seeds
    {
        get
        {
            var parts = (Environment.GetEnvironmentVariable("MATRIX_LONG") ?? "1-4x40").Split('-', 'x').Select(p => int.Parse(p, CultureInfo.InvariantCulture)).ToArray();
            return [.. Enumerable.Range(parts[0], parts.Length > 2 ? parts[1] - parts[0] + 1 : 1)];
        }
    }

    private static int Steps => int.Parse((Environment.GetEnvironmentVariable("MATRIX_LONG") ?? "1-4x40").Split('x')[^1], CultureInfo.InvariantCulture);

    [Theory]
    [MemberData(nameof(Seeds))]
    public void WhateverIsDoneTheTableStaysSound(int seed)
    {
        var random = new Random(seed);
        var (book, ed) = seed % 3 == 0 ? OwnList(random) : PivotExcelTests.OpenSample();
        if (seed % 3 != 0)
        {
            // One of those of Excel, with what is uncommon about it.
            var all = book.Sheets.Where(s => !s.Pivots.IsEmpty).ToList();
            var keep = all[random.Next(all.Count)];
            all.Where(s => s != keep).ToList().ForEach(s => ed.DeleteSheet(s));
        }
        var list = book.Sheets[0];
        // Sometimes there are three tables on the same copy of the data, two or all of them on a slicer: what is done to one must not spoil the others.
        var isLinked = seed % 6 == 0;
        if (isLinked)
        {
            Link(book, ed, random);
        }
        // Charts of the tables go along with every step.
        foreach (var t in book.Sheets.SelectMany(s => s.Pivots.All).Where(_ => seed % 5 > 0).ToList())
        {
            ed.AddPivotChart(book.FindSheet(t.Sheet.Name)!.Pivots.All.First(p => p.Name == t.Name), Forms.Where(f => !f.IsMixed).ElementAt(random.Next(Forms.Count(f => !f.IsMixed))), random.Next(3) == 0 ? "Cím" : null, PivotChartTests.Place);
        }
        var turn = 0;
        PivotTable Now() => book.Sheets.SelectMany(s => s.Pivots.All).ElementAt(turn);
        List<PivotTable> All() => [.. book.Sheets.SelectMany(s => s.Pivots.All)];
        var done = new List<string>();
        var (refused, carried) = (new Dictionary<string, int>(), 0);
        for (var step = 0; step < Steps; step++)
        {
            var (state, cells, position) = (PivotChartTests.StateOf(book), Picture(list), book.History.Position);
            var what = "";
            var isList = false;
            turn = isLinked ? random.Next(All().Count) : 0;
            if (Environment.GetEnvironmentVariable("MATRIX_SAY") is { } say)
            {
                // Which step it is that does not end.
                File.AppendAllText(say, $"{DateTime.Now:mm:ss.f} seed {seed}, step {step}, {Now().Body.Rows} x {Now().Body.Cols}, after {done.LastOrDefault()}\n");
            }
            var pictures = All().Select(t => (t.Sheet.Name, Picture: Picture(t.Sheet), IsOld: ed.IsPivotOld(t), Hands: ed.PlanOf(t, ed.SourceOf(t)) is not { } plan || plan.Rows.Concat(plan.Columns).Concat(plan.Filters).Any(b => b.Hand is not null))).ToList();
            try
            {
                (what, isList) = isLinked && random.Next(8) == 0 ? Slice(random, ed) : seed % 5 > 0 && random.Next(6) == 0 ? OnChart(random, ed, Now()) : Step(random, ed, Now(), list);
                carried++;
            }
            catch (EditRefusedException e)
            {
                refused[e.Key] = refused.GetValueOrDefault(e.Key) + 1;
                Assert.True(state == PivotChartTests.StateOf(book), $"seed {seed}, step {step}: refused ({e.Key}), but something has changed; before: {string.Join("; ", done.TakeLast(8))}");
                Assert.Equal(position, book.History.Position);
                // The reason is one that tells the user something, not that the program has lost its way.
                Assert.True(e.Key != "pivot.cannot.arrange" || e.Args.Length == 0, $"seed {seed}, step {step}: {string.Join(", ", e.Args)}; before: {string.Join("; ", done.TakeLast(8))}");
                continue;
            }
            catch (Exception e) when (e is not Xunit.Sdk.XunitException)
            {
                throw new InvalidOperationException($"seed {seed}, step {step}, after {string.Join("; ", done.TakeLast(8))}", e);
            }
            if (!isList && Now().Body is { } body && (long)body.Rows * body.Cols > 200_000)
            {
                // Every step from here on would take its time, and tell nothing new.
                book.History.Undo();
                continue;
            }
            done.Add(what);
            string Told(string t) => $"seed {seed}, step {step}: {t} after {string.Join("; ", done.TakeLast(8))}";
            if (isList)
            {
                continue;
            }
            if (book.History.Position != position)
            {
                // One step takes everything back, and another one brings it again.
                var now = PivotChartTests.StateOf(book);
                book.History.Undo();
                Assert.True(state == PivotChartTests.StateOf(book), Told("undone it is not what it was"));
                book.History.Redo();
                Assert.True(now == PivotChartTests.StateOf(book), Told("done again it is another one"));
            }
            Assert.True(cells == Picture(list), Told("the list has changed"));
            Assert.True(PivotChartTests.Behind(book) is null, Told(PivotChartTests.Behind(book) ?? ""));
            Assert.All(All(), t => Assert.True(ed.PivotProblem(t) is null, Told(t.Name + " " + ed.PivotProblem(t)?.Key + " " + string.Join(", ", ed.PivotProblem(t)?.Args ?? []))));
            if (isLinked)
            {
                // The others show what they showed, unless it is something they have in common.
                var isShared = what.StartsWith("slice", StringComparison.Ordinal) || what.StartsWith("left out", StringComparison.Ordinal) || what.StartsWith("field", StringComparison.Ordinal);
                var isGroups = what.Contains("group", StringComparison.Ordinal) || what.StartsWith("rename", StringComparison.Ordinal) || what.StartsWith("other items", StringComparison.Ordinal);
                foreach (var before in pictures.Where((p, i) => i != turn && !p.IsOld && !isShared && !(isGroups && p.Hands)))
                {
                    Assert.True(before.Picture == Picture(book.FindSheet(before.Name)!), Told(before.Name + " is another one"));
                }
                if (step % 3 == 0 && !All().Exists(ed.IsPivotOld))
                {
                    // Worked out anew they are all the same.
                    var (seen, there) = (All().Select(t => Picture(t.Sheet)).ToList(), PivotChartTests.StateOf(book));
                    ed.RefreshPivot(Now());
                    Assert.True(seen.SequenceEqual(All().Select(t => Picture(t.Sheet))), Told("refreshed they are others"));
                    book.History.Undo();
                    Assert.True(there == PivotChartTests.StateOf(book), Told("undone it is not what it was"));
                }
            }
            if (step % 4 == 0 && !ed.IsPivotOld(Now()))
            {
                // The same plan once more gives the same table, and one step back is where it was.
                var (picture, after) = (Picture(Now().Sheet), PivotChartTests.StateOf(book));
                try
                {
                    ed.ChangePivot(Now(), ed.PlanOf(Now(), ed.SourceOf(Now()))!);
                }
                catch (EditRefusedException e)
                {
                    Assert.Fail(Told($"{e.Key} {string.Join(", ", e.Args)} {PivotExcelTests.Said(ed.PlanOf(Now(), ed.SourceOf(Now()))!)}"));
                }
                Assert.True(picture == Picture(Now().Sheet), Told("arranged as it is it is another one"));
                book.History.Undo();
                Assert.True(after == PivotChartTests.StateOf(book), Told("undone it is not what it was"));
            }
            if (step % 9 == 0)
            {
                var file = XlsxWriter.Write(book);
                XlsxWriter.Verify(book, file);
                PreservationTests.AssertValid(file);
                var (again, other) = Open(file);
                again.Now = book.Now;
                Assert.True(again.Sheets.SelectMany(s => s.Pivots.All).All(t => other.PivotProblem(t) is null), Told("opened again it is not understood"));
                Assert.True(PivotChartTests.Behind(again) is null, Told("opened again: " + PivotChartTests.Behind(again)));
                foreach (var sheet in book.Sheets)
                {
                    foreach (var chart in Drawing.Of(sheet).Select(d => Chart.Of(sheet, d)).OfType<Chart>())
                    {
                        // Whatever comes out of it can be drawn.
                        ChartLayout.Of(chart, ChartData.Of(chart, sheet), 480, 300, 1, (text, look) => (text.Length * look.Size * 0.5, look.Size * 1.25));
                    }
                }
            }
        }
        Assert.True(carried > Steps / 6, $"seed {seed}: {string.Join(", ", refused)}");
        if (ExcelFiles.Folder is not null)
        {
            for (turn = 0; turn < All().Count; turn++)
            {
                ed.RefreshPivot(Now());
            }
            ExcelFiles.Put("piv-random", $"random-{seed:D5}.xlsx", XlsxWriter.Write(book));
        }
        while (book.History.CanUndo)
        {
            book.History.Undo();
        }
    }

    private static readonly ChartForm[] Forms = [.. ChartForm.Offered.Where(Editor.CanShowPivot)];

    private static (string What, bool IsList) OnChart(Random random, Editor ed, PivotTable table)
    {
        var all = ed.Book.Sheets.SelectMany(s => Drawing.Of(s).Where(d => d.ChartPart is not null).Select(d => (Sheet: s, Drawing: d))).ToList();
        if (all.Count == 0 || all.Count < 4 && random.Next(6) == 0)
        {
            ed.AddPivotChart(table, Forms[random.Next(Forms.Length)], random.Next(3) == 0 ? "" : null, PivotChartTests.Place);
            return ("a chart", false);
        }
        var (sheet, drawing) = all[random.Next(all.Count)];
        var chart = Chart.Of(sheet, drawing)!;
        var series = chart.Groups.SelectMany(g => g.Series).ToList();
        var one = series[random.Next(series.Count)].Index;
        Rgb? color = random.Next(4) == 0 ? null : new Rgb(random.Next(0x1000000));
        switch (random.Next(14))
        {
            case 10 or 11 or 12:
                // What is chosen on the chart counts for the table, and for those on the same slicer.
                var lever = Editor.LeversOf(table) is { Count: > 0 } levers ? levers[random.Next(levers.Count)] : throw new EditRefusedException("nothing");
                var names = Editor.ItemsOf(table, lever.Field).Select(i => i.Name).Distinct().ToList();
                var isLinked = ed.Book.Slicers.Of(table).Any();
                var hidden = random.Next(4) == 0 ? null : names.Where(_ => random.Next(3) == 0).ToList();
                ed.ChoosePivot(table, lever.Field, hidden);
                return ($"{(isLinked ? "slice" : "choose")} {lever.Field} without {string.Join(',', hidden ?? [])}", false);
            case 13:
                ed.SetChartButtons(sheet, drawing, random.Next(2) == 0);
                return ("chart buttons", false);
            case 0:
                var form = Forms[random.Next(Forms.Length)];
                ed.SetChartForm(sheet, drawing, form);
                return ("chart as " + form.Key, false);
            case 1 or 2:
                ed.SetChartColor(sheet, drawing, one, null, color);
                return ($"chart colour {one} {color?.Hex}", false);
            case 3 or 4:
                var point = random.Next(6);
                ed.SetChartColor(sheet, drawing, one, point, color);
                return ($"chart colour {one}.{point} {color?.Hex}", false);
            case 5:
                ed.SetChartLabels(sheet, drawing, random.Next(2) == 0);
                return ("chart labels", false);
            case 6:
                ed.SetChartLegend(sheet, drawing, random.Next(2) == 0 ? null : Side.Top);
                return ("chart legend", false);
            case 7:
                ed.PasteChart(ed.CopyChart(sheet, drawing, random.Next(3) == 0), ed.Book.Sheets[random.Next(ed.Book.Sheets.Count)], PivotChartTests.Place);
                return ("chart copied", false);
            case 8:
                ed.RenameSheet(table.Sheet, "Lap " + random.Next(90));
                return ("sheet renamed", false);
            default:
                ed.SetChartSeries(sheet, drawing, one, random.Next(2) == 0 ? ChartKind.Line : ChartKind.Column, random.Next(3) == 0);
                return ("chart series", false);
        }
    }

    private static void Link(Workbook book, Editor ed, Random random)
    {
        var list = book.Sheets[0];
        ed.AddPivot(ed.PivotSourceOf(ed.ListAt(list, Area.Of(1, 1))), new PivotPlan { Rows = [new(2)], Values = [new(3)] }, "L");
        ed.AddPivot(ed.PivotSourceOf(ed.ListAt(list, Area.Of(1, 1))), new PivotPlan { Rows = [new(1)], Columns = [new(5)], Values = [new(4)] }, "M");
        List<PivotTable> All() => [.. book.Sheets.SelectMany(s => s.Pivots.All)];
        ed.AddSlicer(All()[0], random.Next(2) == 0 ? "Hely" : "Mi", false, new DrawingPlace(new CellPos(2, 30), default, new CellPos(12, 33), default, (300, 40), (150, 200)));
        ed.ConnectSlicer(book.Slicers.All.First(), All());
        if (random.Next(2) == 0)
        {
            // The third one goes on sharing the data without the slicer.
            ed.ConnectSlicer(book.Slicers.All.First(), All()[..2]);
        }
    }

    private static (string What, bool IsList) Slice(Random random, Editor ed)
    {
        var slicer = ed.Book.Slicers.All.First();
        var names = ed.SliceItems(slicer.Cache).Where(i => !i.IsGone).Select(i => i.Name).ToList();
        var some = random.Next(3) == 0 ? names : names.Where(_ => random.Next(3) > 0).ToList();
        ed.Slice(slicer, some.Count == 0 ? names : some);
        return ("slice " + string.Join(',', some), false);
    }

    /// <summary>A list with all kinds of entries: gaps, numbers and texts mixed, the same word in other letters, days with a time.</summary>
    private static (Workbook, Editor) OwnList(Random random)
    {
        var c = new Calc("hu-HU").Fill("A1", "Nap|Hely|Mi|Ár (Ft)|Darab|Kész");
        string[] places = ["Piac", "piac", "Kert", "Sarki bolt", "", "12", "Tó/part"], things = ["alma", "Körte", "szilva", "dió & mák", "'idézett'"];
        for (var r = 2; r < 40; r++)
        {
            c["A" + r] = $"202{random.Next(4, 7)}.{random.Next(1, 13):00}.{random.Next(1, 28):00}";
            c["B" + r] = places[random.Next(places.Length)];
            c["C" + r] = things[random.Next(things.Length)];
            c["D" + r] = random.Next(12) == 0 ? "" : (random.Next(-20, 200) * 10).ToString(CultureInfo.InvariantCulture);
            c["E" + r] = random.Next(1, 9).ToString(CultureInfo.InvariantCulture);
            c["F" + r] = random.Next(2) == 0 ? "IGAZ" : "HAMIS";
        }
        c.Ed.AddPivot(c.Ed.PivotSourceOf(c.Ed.ListAt(c.S, Area.Of(1, 1))), new PivotPlan { Rows = [new(1)], Values = [new(3)] }, "K");
        return (c.Book, c.Ed);
    }

    private static (string What, bool IsList) Step(Random random, Editor ed, PivotTable table, Sheet list)
    {
        T Any<T>(IReadOnlyList<T> all) => all[random.Next(all.Count)];
        bool Rarely(int n) => random.Next(n) == 0;
        var source = ed.SourceOf(table);
        var names = source.Names;
        switch (random.Next(20))
        {
            case 0:
                var (row, col) = (random.Next(1, 30), random.Next(names.Count));
                var from = random.Next(1, 30);
                ed.SetInput(list, row, col, Rarely(6) && col is 1 or 2 ? "Új " + random.Next(9) : ed.EditText(list, from, col));
                return ($"list {A1.Cell(row, col)}", true);
            case 1:
                ed.RefreshPivot(table);
                return ("refresh", false);
            case 2 or 3 or 4:
                if (ed.PivotColumnsToGroup(table) is not { Count: > 0 } columns)
                {
                    throw new EditRefusedException("nothing");
                }
                var column = Any(columns);
                var hand = ed.PivotPartiesOf(table, column);
                var items = hand.Alone.Concat(hand.Groups.SelectMany(g => g.Items)).ToList();
                var some = items.Where(_ => Rarely(3)).ToList();
                var old = hand.Groups.Count > 0 ? Any(hand.Groups).Name : null;
                switch (random.Next(5))
                {
                    case 0 when old is not null:
                        ed.RenamePivotGroup(table, column, old, "Csoport " + random.Next(5));
                        return ($"rename {old} of {column}", false);
                    case 1 when old is not null:
                        ed.UngroupPivot(table, column, Rarely(3) ? null : old);
                        return ($"ungroup {old} of {column}", false);
                    case 2 when old is not null:
                        ed.UngroupPivot(table, column, null, some);
                        return ($"out of groups of {column}", false);
                    case 3 when old is not null:
                        ed.GroupPivot(table, column, some, "Csoport " + random.Next(5), null, old);
                        return ($"other items for {old} of {column}", false);
                    default:
                        ed.GroupPivot(table, column, some, "Csoport " + random.Next(5));
                        return ($"group {column}: {string.Join(',', some)}", false);
                }
            case 5 or 6 or 7:
                var fields = ed.PivotOwnFields(table);
                var one = fields.Count > 0 && Rarely(2) ? Any(fields).Name : null;
                if (one is not null && Rarely(2))
                {
                    ed.RemovePivotField(table, one);
                    return ($"remove {one}", false);
                }
                var desk = ed.PivotDeskOf(table, one);
                string N() => "'" + Any(desk.Numbers).Replace("'", "''", StringComparison.Ordinal) + "'";
                var typed = random.Next(5) switch { 0 => $"{N()}/{N()}", 1 => $"{N()}*1,27", 2 => $"HA({N()}>100;{N()};0)", 3 => $"KEREKÍTÉS({N()}/3;1)-{N()}", _ => $"HAHIBA(1/({N()}-{N()});-1)" };
                ed.SetPivotField(table, one, Rarely(2) && one is not null ? one : Any(["Szám ", "Ár/db ", "A"]) + random.Next(30), desk.Try(typed).Formula);
                return ($"field {one ?? "new"} = {typed}", false);
            case 8 when table.Body.Rows > 2:
                var folds = Enumerable.Range(table.Body.Row1, Math.Min(60, table.Body.Rows)).SelectMany(r => Enumerable.Range(table.Body.Col1, Math.Min(4, table.Body.Cols)).Select(c => ed.PivotFoldAt(table, r, c))).OfType<PivotFold>().ToList();
                if (folds.Count > 0)
                {
                    var fold = Any(folds);
                    ed.FoldPivot(table, fold.Field, Rarely(3) ? null : fold.Item, !fold.Folded);
                    return ($"fold {fold.Item}", false);
                }
                throw new EditRefusedException("nothing");
        }
        if (ed.PlanOf(table, source, out var why) is not { } p)
        {
            throw why!;
        }
        PivotBy By()
        {
            var column = random.Next(names.Count);
            var hands = ed.PivotHandNames(table).Select(h => new PivotBy(names.ToList().IndexOf(h.Column)) { Hand = h.Name }).Where(h => h.Column >= 0).ToList();
            if (hands.Count > 0 && Rarely(3))
            {
                return Any(hands);
            }
            if (column == 0)
            {
                var day = new PivotBy(0, Any<PivotUnit?>([PivotUnit.Months, PivotUnit.Quarters, PivotUnit.Years, null]));
                return day.Unit is PivotUnit.Months or PivotUnit.Quarters && Rarely(2) ? day with { Alone = true } : day;
            }
            return Rarely(4) && column == 3 ? new PivotBy(3, PivotUnit.Ranges, 5000) : new PivotBy(column);
        }
        PivotAsk Ask()
        {
            var own = ed.PivotOwnFields(table);
            var show = Any([PivotShow.Plain, PivotShow.Plain, PivotShow.PercentOfTotal, PivotShow.PercentOfColumn, PivotShow.PercentOfRow, PivotShow.RunningTotal, PivotShow.RankDescending, PivotShow.DifferenceFrom, PivotShow.PercentOfParentRow, PivotShow.PercentOfRunningTotal]);
            return own.Count > 0 && Rarely(3) ? new PivotAsk(-1, PivotFunction.Sum, show) { Own = Any(own).Name } : new(random.Next(names.Count), Any([PivotFunction.Sum, PivotFunction.Count, PivotFunction.Average, PivotFunction.Max]), show);
        }
        var totals = p.Rows.Concat(p.Columns).SelectMany(b => b.Parts).Where(_ => Rarely(2)).ToDictionary(b => b, _ => (IReadOnlyList<PivotFunction>)(Rarely(3) ? [] : [.. Enum.GetValues<PivotFunction>().Where(_ => Rarely(4))]));
        var (name, now) = random.Next(14) switch
        {
            0 => ("a row", p with { Rows = [.. p.Rows, By()] }),
            1 => ("a row above", p with { Rows = [By(), .. p.Rows] }),
            2 or 3 when p.Rows.Count > 1 => ("a row less", p with { Rows = [.. p.Rows.Where((_, i) => i != random.Next(p.Rows.Count))] }),
            4 => ("across", p with { Columns = p.Columns.Count > 0 && Rarely(2) ? [] : [By()] }),
            5 => ("filter above", p with { Filters = p.Filters.Count > 0 && Rarely(2) ? [] : [.. p.Filters, By()] }),
            6 => ("a value", p with { Values = [.. p.Values, Ask()] }),
            7 when p.Values.Count > 1 => ("a value less", p with { Values = [.. p.Values.Where((_, i) => i != random.Next(p.Values.Count))] }),
            8 => ("values down", p with { ValuesDown = !p.ValuesDown, ValuesAt = null }),
            9 => ("totals", p with { Totals = totals }),
            10 => ("largest first", p with { LargestFirst = !p.LargestFirst, KeepsOrder = false }),
            11 => ("top", p with { Top = p.Top is null ? new PivotTop(1 + random.Next(4), Rarely(3)) : null, KeepsFilters = false }),
            12 when p.Rows.Concat(p.Columns).ToList() is { Count: > 0 } placed && Any(placed).Parts.Last() is var by => ("left out " + by, p with
            {
                Hidden = new Dictionary<PivotBy, IReadOnlySet<string>>(p.Hidden) { [by] = (ed.ChoicesOf(table, names[by.Column], by) ?? []).Where(_ => Rarely(3)).Select(c => c.Name).ToHashSet() },
            }),
            _ => ("another value", p with { Values = [Ask(), .. p.Values.Skip(1)] }),
        };
        if (now.Rows.Count == 0 || now.Values.Count == 0 || ReferenceEquals(now, p))
        {
            throw new EditRefusedException("nothing");
        }
        ed.ChangePivot(table, now);
        return ($"{name}: {string.Join(',', now.Rows.Select(Short))} x {string.Join(',', now.Columns.Select(Short))} = {string.Join(',', now.Values.Select(v => (v.Own ?? v.Column.ToString(CultureInfo.InvariantCulture)) + v.Function + v.Show))}", false);
    }

    private static string Short(PivotBy b) => b.Column + (b.Hand is null ? "" : "h") + b.Unit + (b.Alone ? "a" : "");
}
