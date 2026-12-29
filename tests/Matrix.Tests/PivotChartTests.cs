// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text;
using System.Xml.Linq;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Charts;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Model;
using Matrix.Sheets.Pivots;
using Matrix.Sheets.Slicers;
using Xunit;
using static Matrix.Tests.PivotTests;

namespace Matrix.Tests;

/// <summary>Charts that show a pivot table: they are made, follow the table through everything that is done to it, and never show a total.</summary>
public class PivotChartTests
{
    private const string List = "Nap|Bolt|Fajta|Darab|Ár/2026.01.05|Piac|x|2|10/2026.01.20|Kert|y|3|30/2026.02.10|Piac|y|5|20/2026.02.11|Gáz|x|1|40/2026.04.01|Sarki|x|2|60/2026.05.15|Gáz|y|4|50";

    internal static readonly DrawingPlace Place = new(new(1, 8), (0, 0), new(16, 14), (0, 0), (500, 20), (480, 300));

    private static readonly ChartForm Columns = new(ChartKind.Column), Pie = new(ChartKind.Pie), Lines = new(ChartKind.Line);

    internal static (Calc C, PivotTable Table) Start(PivotPlan? plan = null, string list = List)
    {
        var c = new Calc("hu-HU").Fill("A1", list);
        return (c, c.Ed.AddPivot(c.Ed.PivotSourceOf(c.Ed.ListAt(c.S, Area.Of(1, 1))), plan ?? new PivotPlan { Rows = [new(1)], Columns = [new(2)], Values = [new(4)] }, "K").Table);
    }

    private static PivotTable Now(Workbook book) => book.Sheets.SelectMany(s => s.Pivots.All).First();

    internal static (Sheet Sheet, Drawing Drawing) ChartIn(Workbook book, int which = 0) => book.Sheets.SelectMany(s => Drawing.Of(s).Where(d => d.ChartPart is not null).Select(d => (s, d))).ElementAt(which);

    /// <summary>What a chart shows, in a few words: "x: Piac 10, Kert -; y: …".</summary>
    internal static string Shown(Workbook book, int which = 0)
    {
        var (sheet, drawing) = ChartIn(book, which);
        var chart = Chart.Of(sheet, drawing)!;
        var data = ChartData.Of(chart, sheet);
        return (data.Title.Length > 0 ? data.Title + " = " : "") + string.Join("; ", data.Series.OrderBy(s => Chart.Whole(s.Series.Xml, "order")).Select(s => s.Name + ": " + string.Join(", ", s.Values.Select((v, i) => NameOf(s.Categories, i) + " " + (s.Passed.Contains(i) ? "?" : v?.ToString("0.##", Hu) ?? "-")))));

        static string NameOf(ChartItems items, int i)
        {
            var outer = items.Outer.Reverse().Select(l => Enumerable.Range(0, i + 1).Reverse().Select(k => k < l.Count ? l[k] : default).FirstOrDefault(v => !v.IsEmpty)).Where(v => !v.IsEmpty).Select(v => v.Text);
            return string.Join("/", outer.Append(items.Values[i].IsEmpty ? "" : items.Values[i].Text));
        }
    }

    /// <summary>Every chart tied to a table says in the file just what the table shows; there is nothing left to be brought up to date.</summary>
    internal static string? Behind(Workbook book)
    {
        foreach (var (name, space) in ExcelPivotChartTests.TiedCharts(book))
        {
            if (ChartEdit.TableOf(space, book) is not { } table)
            {
                return name + " has lost its table";
            }
            var numbers = space.Descendants().Where(e => e.Name.LocalName == "ser").Select(s => Chart.Whole(s, "idx")).ToList();
            if (numbers.Distinct().Count() != numbers.Count)
            {
                return name + " has two series of one number";
            }
            if (table.IsUnderstood && !ReferenceEquals(ChartEdit.Current(space, table.Sheet), space))
            {
                return name + ": " + (ExcelPivotChartTests.Difference(ExcelPivotChartTests.Describe(space), ExcelPivotChartTests.Describe(ChartEdit.Current(space, table.Sheet))) ?? "something about it has changed");
            }
        }
        return null;
    }

    /// <summary>One step does it, one takes all of it back; the list stays; the file is sound, and says the same when it is read again.</summary>
    private static void Done(Calc c, Action act, string expected, int which = 0)
    {
        var (state, list, steps) = (StateOf(c.Book), Picture(c.S), c.Book.History.Position);
        act();
        Assert.Equal(expected, Shown(c.Book, which));
        Assert.Null(Behind(c.Book));
        Assert.Equal(list, Picture(c.S));
        var after = StateOf(c.Book);
        var (book, _) = Open(Saved(c.Book));
        Assert.Equal(expected, Shown(book, which));
        Assert.Null(Behind(book));
        c.Book.History.Undo();
        Assert.Equal((steps, state), (c.Book.History.Position, StateOf(c.Book)));
        c.Book.History.Redo();
        Assert.Equal(after, StateOf(c.Book));
    }

    /// <summary>The cells, and all that the file says of pivot tables and charts.</summary>
    internal static string StateOf(Workbook book) => Calc.State(book) + "\n" + string.Join("\n", book.Package!.PartNames.Where(p => p.StartsWith("xl/charts/chart", StringComparison.Ordinal) || p.StartsWith("xl/pivotTables/", StringComparison.Ordinal) && p.EndsWith(".xml", StringComparison.Ordinal)).Order(StringComparer.Ordinal).Select(p => p + book.Package.Xml(p)));

    /// <summary>A file with one of its parts changed.</summary>
    private static byte[] With(byte[] file, string part, Action<XElement> change)
    {
        var package = OoxmlPackage.Read(file);
        var xml = package.Xml(part)!;
        change(xml);
        package.Set(part, xml);
        return package.ToBytes();
    }

    private static Rgb? ColorOf(Workbook book, string series, int? point = null)
    {
        var (sheet, drawing) = ChartIn(book);
        var chart = Chart.Of(sheet, drawing)!;
        var s = ChartData.Of(chart, sheet).Series.First(s => s.Name == series);
        return chart.ColorOf(s.Group, s.Series, point);
    }

    // ---- Making one ----

    [Fact]
    public void AChartShowsWhatTheTableShowsButNoTotals()
    {
        var (c, table) = Start();
        Assert.Equal((2, 4), Editor.SizeOfChart(table));
        Done(c, () => c.Ed.AddPivotChart(table, Columns, null, Place), "Összeg / Ár = x: Gáz 40, Kert -, Piac 10, Sarki 60; y: Gáz 50, Kert 30, Piac 20, Sarki -");
        var (sheet, drawing) = ChartIn(c.Book);
        var chart = Chart.Of(sheet, drawing)!;
        Assert.True(chart.IsTied);
        Assert.Equal(table.Name, chart.Pivot!.Name);
        Assert.Equal((true, true, true), chart.Buttons);
        Assert.Null(ChartSource.Of(chart, sheet));
        Assert.Equal([(sheet.Name, drawing.Name)], c.Ed.ChartsOf(Now(c.Book)).Select(x => (x.Sheet.Name, x.Drawing.Name)));
    }

    [Fact]
    public void GroupsAreLevelsOfNames()
    {
        var (c, table) = Start(new PivotPlan { Rows = [new(1), new(2)], Values = [new(4)] });
        Done(c, () => c.Ed.AddPivotChart(table, Columns, "Mire ment el?", Place), "Mire ment el? = Összeg: Gáz/x 40, Gáz/y 50, Kert/y 30, Piac/x 10, Piac/y 20, Sarki/x 60");
        // Folded away the group is one point, and comes back with all of its own.
        Done(c, () => c.Ed.FoldPivot(Now(c.Book), "Bolt", "Gáz", true), "Mire ment el? = Összeg: Gáz/ 90, Kert/y 30, Piac/x 10, Piac/y 20, Sarki/x 60");
        Done(c, () => c.Ed.FoldPivot(Now(c.Book), "Bolt", null, true), "Mire ment el? = Összeg: Gáz 90, Kert 30, Piac 30, Sarki 60");
        Done(c, () => c.Ed.FoldPivot(Now(c.Book), "Bolt", null, false), "Mire ment el? = Összeg: Gáz/x 40, Gáz/y 50, Kert/y 30, Piac/x 10, Piac/y 20, Sarki/x 60");
    }

    public static TheoryData<int> Forms => [.. Enumerable.Range(0, ChartForm.Offered.Count)];

    [Theory]
    [MemberData(nameof(Forms))]
    public void EveryKindThatCanShowATableDoes(int which)
    {
        var form = ChartForm.Offered[which];
        var (c, table) = Start();
        if (!Editor.CanShowPivot(form))
        {
            Assert.Equal("refused.chartPivotKind", Assert.Throws<EditRefusedException>(() => c.Ed.AddPivotChart(table, form, "", Place)).Key);
            c.Ed.AddPivotChart(table, Columns, "", Place);
            var (on, at) = ChartIn(c.Book);
            Assert.Equal("refused.chartPivotKind", Assert.Throws<EditRefusedException>(() => c.Ed.SetChartForm(on, at, form)).Key);
            Assert.Null(Editor.SketchChart(on, at, form));
            return;
        }
        const string Expected = "x: Gáz 40, Kert -, Piac 10, Sarki 60; y: Gáz 50, Kert 30, Piac 20, Sarki -";
        Done(c, () => c.Ed.AddPivotChart(table, form, "", Place), Expected);
        var (sheet, drawing) = ChartIn(c.Book);
        Assert.Equal(form, ChartForm.Of(Chart.Of(sheet, drawing)!));
        // In the table everything is changed, and the kind stays.
        c.Ed.ChangePivot(Now(c.Book), c.Ed.PlanOf(Now(c.Book), c.Ed.SourceOf(Now(c.Book)))! with { Rows = [new(2)], Columns = [new(1)] });
        Assert.Equal("Gáz: x 40, y 50; Kert: x -, y 30; Piac: x 10, y 20; Sarki: x 60, y -", Shown(c.Book));
        Assert.Null(Behind(c.Book));
        Assert.NotNull(ChartLayout.Of(Chart.Of(sheet, ChartIn(c.Book).Drawing)!, ChartData.Of(Chart.Of(sheet, ChartIn(c.Book).Drawing)!, sheet), 480, 300, 1, (text, look) => (text.Length * look.Size * 0.5, look.Size * 1.25)));
        // And from every kind to every other.
        foreach (var other in ChartForm.Offered.Where(Editor.CanShowPivot))
        {
            c.Ed.SetChartForm(sheet, ChartIn(c.Book).Drawing, other);
            Assert.Equal("Gáz: x 40, y 50; Kert: x -, y 30; Piac: x 10, y 20; Sarki: x 60, y -", Shown(c.Book));
            Assert.Null(Behind(c.Book));
        }
        Saved(c.Book);
    }

    [Fact]
    public void WhatCannotBeUnderstoodGetsNoChartAndTheReasonIsTold()
    {
        var (book, ed) = Open(NotUnderstood());
        Assert.StartsWith("pivot.cannot.", Assert.Throws<EditRefusedException>(() => ed.AddPivotChart(Now(book), Columns, null, Place)).Key, StringComparison.Ordinal);
        Assert.Empty(Editor.LeversOf(Now(book)));
        // The chart it has already shows what the file says, and is left alone; but it can be given another title.
        const string Same = "Összeg / Ár = x: Gáz 40, Kert -, Piac 10, Sarki 60; y: Gáz 50, Kert 30, Piac 20, Sarki -";
        Assert.Equal(Same, Shown(book));
        var before = StateOf(book);
        ed.SetInput(book.Sheets[0], 1, 4, "1000");
        Assert.Equal(Same, Shown(Open(Saved(book)).Book));
        book.History.Undo();
        Assert.Equal(before, StateOf(book));
        var (sheet, drawing) = ChartIn(book);
        ed.SetChartTitle(sheet, drawing, "Más");
        Assert.Equal("Más" + Same[Same.IndexOf(" =", StringComparison.Ordinal)..], Shown(Open(Saved(book)).Book));
        // It can be made another kind and coloured as well, and still says the same.
        foreach (var form in ChartForm.Offered.Where(Editor.CanShowPivot))
        {
            ed.SetChartForm(sheet, ChartIn(book).Drawing, form);
            ed.SetChartColor(sheet, ChartIn(book).Drawing, 0, null, new Rgb(0x336699));
            Assert.Equal("Más" + Same[Same.IndexOf(" =", StringComparison.Ordinal)..], Shown(Open(Saved(book)).Book));
        }
    }

    /// <summary>A table with a setting this program does not know, and the chart it had.</summary>
    internal static byte[] NotUnderstood()
    {
        var (c, table) = Start();
        c.Ed.AddPivotChart(table, Columns, null, Place);
        return With(Saved(c.Book), "xl/pivotTables/pivotTable1.xml", x => x.SetAttributeValue("mergeItem", 1));
    }

    // ---- Along with the table ----

    [Fact]
    public void TheChartFollowsTheTable()
    {
        var (c, table) = Start();
        c.Ed.AddPivotChart(table, Columns, null, Place);
        PivotPlan Plan() => c.Ed.PlanOf(Now(c.Book), c.Ed.SourceOf(Now(c.Book)))!;
        void Change(Func<PivotPlan, PivotPlan> how) => c.Ed.ChangePivot(Now(c.Book), how(Plan()));
        // Other columns, more of them, none.
        Done(c, () => Change(p => p with { Rows = [new(2)], Columns = [] }), "Összeg / Ár = Összeg: x 110, y 100");
        Done(c, () => Change(p => p with { Rows = [new(0, PivotUnit.Months)], Columns = [new(1)] }), "Összeg / Ár = Gáz: 2026/január -, 2026/február 40, 2026/április -, 2026/május 50; Kert: 2026/január 30, 2026/február -, 2026/április -, 2026/május -; Piac: 2026/január 10, 2026/február 20, 2026/április -, 2026/május -; Sarki: 2026/január -, 2026/február -, 2026/április 60, 2026/május -");
        // With several values their names are those of the series, and there is no heading; with a single one that is the heading again.
        Done(c, () => Change(p => p with { Rows = [new(1)], Columns = [], Values = [new(4), new(3, PivotFunction.Max)] }), "Összeg / Ár: Gáz 90, Kert 30, Piac 30, Sarki 60; Legnagyobb / Darab: Gáz 4, Kert 3, Piac 5, Sarki 2");
        Done(c, () => Change(p => p with { ValuesDown = true }), "Összeg = Összeg: Gáz/Összeg / Ár 90, Gáz/Legnagyobb / Darab 4, Kert/Összeg / Ár 30, Kert/Legnagyobb / Darab 3, Piac/Összeg / Ár 30, Piac/Legnagyobb / Darab 5, Sarki/Összeg / Ár 60, Sarki/Legnagyobb / Darab 2");
        Done(c, () => Change(p => p with { ValuesDown = false, Values = [new(3, PivotFunction.Max)] }), "Legnagyobb / Darab = Összeg: Gáz 4, Kert 3, Piac 5, Sarki 2");
        // Left out, sorted, only the largest, a filter above the table that moves all of it down.
        Done(c, () => Change(p => p with { Values = [new(4)], Hidden = new Dictionary<PivotBy, IReadOnlySet<string>> { [new(1)] = new HashSet<string> { "Kert" } } }), "Összeg / Ár = Összeg: Gáz 90, Piac 30, Sarki 60");
        Done(c, () => Change(p => p with { LargestFirst = true }), "Összeg / Ár = Összeg: Gáz 90, Sarki 60, Piac 30");
        Done(c, () => Change(p => p with { Top = new(2) }), "Összeg / Ár = Összeg: Gáz 90, Sarki 60");
        Done(c, () => Change(p => p with { Top = null, LargestFirst = false, Hidden = new Dictionary<PivotBy, IReadOnlySet<string>>(), Filters = [new(2), new(3)] }), "Összeg / Ár = Összeg: Gáz 90, Kert 30, Piac 30, Sarki 60");
        Done(c, () => Change(p => p with { Values = [new(4, PivotFunction.Sum, PivotShow.PercentOfTotal)] }), "Összeg / Ár % = Összeg: Gáz 0,43, Kert 0,14, Piac 0,14, Sarki 0,29");
        // Groups by hand, a calculated field, and the list itself.
        Done(c, () => Change(p => p with { Values = [new(4)], Filters = [] }), "Összeg / Ár = Összeg: Gáz 90, Kert 30, Piac 30, Sarki 60");
        Done(c, () => c.Ed.GroupPivot(Now(c.Book), "Bolt", ["Kert", "Piac"], "Kint"), "Összeg / Ár = Összeg: Gáz/Gáz 90, Kint/Kert 30, Kint/Piac 30, Sarki/Sarki 60");
        Done(c, () => c.Ed.SetPivotField(Now(c.Book), null, "Egy", "Ár/Darab"), "Összeg / Ár: Gáz/Gáz 90, Kint/Kert 30, Kint/Piac 30, Sarki/Sarki 60; Egy (számított): Gáz/Gáz 18, Kint/Kert 10, Kint/Piac 4,29, Sarki/Sarki 30");
        c.Ed.SetInput(c.S, 1, 4, "1000");
        Assert.EndsWith("Piac 30, Sarki/Sarki 60; Egy (számított): Gáz/Gáz 18, Kint/Kert 10, Kint/Piac 4,29, Sarki/Sarki 30", Shown(c.Book), StringComparison.Ordinal);
        Done(c, () => c.Ed.RefreshPivot(Now(c.Book)), "Összeg / Ár: Gáz/Gáz 90, Kint/Kert 30, Kint/Piac 1020, Sarki/Sarki 60; Egy (számított): Gáz/Gáz 18, Kint/Kert 10, Kint/Piac 145,71, Sarki/Sarki 30");
    }

    [Fact]
    public void RowsPutInAboveMoveIt()
    {
        var (c, table) = Start();
        c.Ed.AddPivotChart(table, Columns, null, Place);
        const string Same = "Összeg / Ár = x: Gáz 40, Kert -, Piac 10, Sarki 60; y: Gáz 50, Kert 30, Piac 20, Sarki -";
        Done(c, () => c.Ed.InsertRows(Now(c.Book).Sheet, 0, 3), Same);
        Done(c, () => c.Ed.InsertCols(Now(c.Book).Sheet, 0, 2), Same);
        // What is hidden in the sheet is still in the table, and in the chart: Excel has it so, too.
        Done(c, () => c.Ed.HideRows(Now(c.Book).Sheet, Now(c.Book).Body.Row1 + 2, Now(c.Book).Body.Row1 + 3, true), Same);
    }

    [Fact]
    public void ASlicerChoosesForTheChartAsWell()
    {
        var (c, table) = Start();
        c.Ed.AddPivotChart(table, Columns, null, Place);
        c.Ed.AddSlicer(Now(c.Book), "Bolt", false, Place);
        Done(c, () => c.Ed.Slice(c.Book.Slicers.All.Single(), ["Gáz"]), "Összeg / Ár = x: Gáz 40; y: Gáz 50");
    }

    private static string Levers(PivotTable table) => string.Join("; ", Editor.LeversOf(table).Select(l => $"{l.Place} {l.Field} {l.Items - l.Hidden}/{l.Items}{(l.HasCondition ? " by a condition" : "")}"));

    private static string Items(PivotTable table, string field) => string.Join(" ", Editor.ItemsOf(table, field).Select(i => (i.Hidden ? "-" : "+") + i.Name));

    [Fact]
    public void WhatIsShownIsChosenByItsFields()
    {
        var (c, table) = Start();
        c.Ed.AddPivotChart(table, Columns, null, Place);
        Assert.Equal("Down Bolt 4/4; Across Fajta 2/2", Levers(Now(c.Book)));
        Assert.Equal("+Gáz +Kert +Piac +Sarki", Items(Now(c.Book), "Bolt"));
        Done(c, () => c.Ed.ChoosePivot(Now(c.Book), "Bolt", ["Kert", "Piac"]), "Összeg / Ár = x: Gáz 40, Sarki 60; y: Gáz 50, Sarki -");
        Assert.Equal("Down Bolt 2/4; Across Fajta 2/2", Levers(Now(c.Book)));
        Assert.Equal("+Gáz -Kert -Piac +Sarki", Items(Now(c.Book), "Bolt"));
        Done(c, () => c.Ed.ChoosePivot(Now(c.Book), "fajta", ["y"]), "Összeg / Ár = x: Gáz 40, Sarki 60");
        // Other names than before, and all of them again.
        Done(c, () => c.Ed.ChoosePivot(Now(c.Book), "Bolt", ["Gáz"]), "Összeg / Ár = x: Piac 10, Sarki 60");
        Done(c, () => c.Ed.ChoosePivot(Now(c.Book), "Bolt", null), "Összeg / Ár = x: Gáz 40, Piac 10, Sarki 60");
        Done(c, () => c.Ed.ChoosePivot(Now(c.Book), "Fajta", []), "Összeg / Ár = x: Gáz 40, Kert -, Piac 10, Sarki 60; y: Gáz 50, Kert 30, Piac 20, Sarki -");
        // Nothing at all, and what it is not arranged by.
        var state = StateOf(c.Book);
        Assert.Equal("pivot.allHidden", Assert.Throws<EditRefusedException>(() => c.Ed.ChoosePivot(Now(c.Book), "Fajta", ["x", "y"])).Key);
        Assert.Equal("pivot.noLever", Assert.Throws<EditRefusedException>(() => c.Ed.ChoosePivot(Now(c.Book), "Nap", ["x"])).Key);
        Assert.Equal(state, StateOf(c.Book));
    }

    [Fact]
    public void MonthsAndGroupsAreChosenAsTheyAreCalled()
    {
        var (c, table) = Start(new PivotPlan { Rows = [new(0, PivotUnit.Months)], Values = [new(4)] });
        c.Ed.AddPivotChart(table, Columns, null, Place);
        Assert.Equal("Down Év 1/1; Down Hónap 4/4", Levers(Now(c.Book)));
        Assert.Equal("+január +február +április +május", Items(Now(c.Book), "Hónap"));
        Done(c, () => c.Ed.ChoosePivot(Now(c.Book), "Hónap", ["január", "május"]), "Összeg / Ár = Összeg: 2026/február 60, 2026/április 60");
        var (b, other) = Start(new PivotPlan { Rows = [new(1)], Values = [new(4)] });
        b.Ed.AddPivotChart(other, Columns, null, Place);
        b.Ed.GroupPivot(Now(b.Book), "Bolt", ["Kert", "Piac"], "Kint");
        var group = Editor.LeversOf(Now(b.Book))[0].Field;
        Assert.Equal("+Gáz +Kint +Sarki", Items(Now(b.Book), group));
        Done(b, () => b.Ed.ChoosePivot(Now(b.Book), group, ["Gáz", "Sarki"]), "Összeg / Ár = Összeg: Kint/Kert 30, Kint/Piac 30");
        Done(b, () => b.Ed.ChoosePivot(Now(b.Book), "Bolt", ["Kert"]), "Összeg / Ár = Összeg: Kint/Piac 30");
    }

    /// <summary>Days beside groups put together by hand are called in a way of their own; left out they stay so when the table is arranged anew.</summary>
    [Fact]
    public void DaysBesideGroupsStayLeftOut()
    {
        var (c, table) = Start(new PivotPlan { Rows = [new(0)], Values = [new(4)] });
        c.Ed.AddPivotChart(table, Columns, null, Place);
        var days = c.Ed.PivotPartiesOf(Now(c.Book), "Nap").Alone;
        c.Ed.GroupPivot(Now(c.Book), "Nap", [days[0], days[1]], "Eleje");
        var group = Editor.LeversOf(Now(c.Book))[0].Field;
        var names = Editor.ItemsOf(Now(c.Book), group).Select(i => i.Name).ToList();
        Assert.Equal(["Eleje", "2026.02.10", "2026.02.11", "2026.04.01", "2026.05.15"], names);
        const string Left = "Összeg / Ár = Összeg: Eleje/2026.01.05 10, Eleje/2026.01.20 30, 2026.04.01/2026.04.01 60, 2026.05.15/2026.05.15 50";
        Done(c, () => c.Ed.ChoosePivot(Now(c.Book), group, [names[1], names[2]]), Left);
        Done(c, () => c.Ed.ChangePivot(Now(c.Book), c.Ed.PlanOf(Now(c.Book), c.Ed.SourceOf(Now(c.Book)))!), Left);
        c.Ed.ChoosePivot(Now(c.Book), group, null);
        // In the panel of the table as well.
        var by = c.Ed.PlanOf(Now(c.Book), c.Ed.SourceOf(Now(c.Book)))! is var plan ? plan.Rows[0] : null!;
        Done(c, () => c.Ed.ChangePivot(Now(c.Book), plan with { Hidden = new Dictionary<PivotBy, IReadOnlySet<string>> { [by] = new HashSet<string> { names[1], names[2] } } }), Left);
    }

    /// <summary>A field above the table takes one item by itself, several of them, or all.</summary>
    [Fact]
    public void WhatStandsAboveTheTableIsChosenFromAsWell()
    {
        var (c, table) = Start(new PivotPlan { Rows = [new(1)], Values = [new(4)], Filters = [new(2)] });
        c.Ed.AddPivotChart(table, Columns, null, Place);
        Assert.Equal("Above Fajta 2/2; Down Bolt 4/4", Levers(Now(c.Book)));
        Done(c, () => c.Ed.ChoosePivot(Now(c.Book), "Fajta", ["y"]), "Összeg / Ár = Összeg: Gáz 40, Piac 10, Sarki 60");
        Assert.Equal(("Above Fajta 1/2; Down Bolt 4/4", "+x -y"), (Levers(Now(c.Book)), Items(Now(c.Book), "Fajta")));
        // The cell above the table says which.
        Assert.Contains("Fajta|x", Picture(Now(c.Book).Sheet), StringComparison.Ordinal);
        Done(c, () => c.Ed.ChoosePivot(Now(c.Book), "Fajta", ["x"]), "Összeg / Ár = Összeg: Gáz 50, Kert 30, Piac 20");
        Done(c, () => c.Ed.ChoosePivot(Now(c.Book), "Fajta", null), "Összeg / Ár = Összeg: Gáz 90, Kert 30, Piac 30, Sarki 60");
        Assert.Equal("Above Fajta 2/2; Down Bolt 4/4", Levers(Now(c.Book)));
    }

    /// <summary>What a slicer chooses from is the same for all of its tables: chosen on the chart of one, the slicer and the other tables go along.</summary>
    [Fact]
    public void WithASlicerItsOtherTablesGoAlong()
    {
        var (c, table) = Start();
        c.Ed.AddPivotChart(table, Columns, null, Place);
        c.Ed.AddPivot(c.Ed.PivotSourceOf(c.Ed.ListAt(c.S, Area.Of(1, 1))), new PivotPlan { Rows = [new(2)], Values = [new(3)] }, "L");
        PivotTable At(int i) => c.Book.FindSheet(i == 0 ? "K" : "L")!.Pivots.All.Single();
        c.Ed.AddSlicer(At(0), "Bolt", false, Place);
        c.Ed.ConnectSlicer(c.Book.Slicers.All.Single(), [At(0), At(1)]);
        var other = Picture(At(1).Sheet);
        Done(c, () => c.Ed.ChoosePivot(At(0), "Bolt", ["Gáz", "Sarki"]), "Összeg / Ár = x: Kert -, Piac 10; y: Kert 30, Piac 20");
        Assert.NotEqual(other, Picture(At(1).Sheet));
        Assert.Equal("-Gáz +Kert +Piac -Sarki", string.Join(" ", c.Ed.SliceItems(c.Book.Slicers.All.Single().Cache).OrderBy(i => i.Name, StringComparer.Ordinal).Select(i => (i.IsOn ? "+" : "-") + i.Name)));
        Done(c, () => c.Ed.Slice(c.Book.Slicers.All.Single(), null), "Összeg / Ár = x: Gáz 40, Kert -, Piac 10, Sarki 60; y: Gáz 50, Kert 30, Piac 20, Sarki -");
        Assert.Equal(other, Picture(At(1).Sheet));
        // Without the slicer each has a choice of its own.
        Done(c, () => c.Ed.ChoosePivot(At(0), "Fajta", ["y"]), "Összeg / Ár = x: Gáz 40, Piac 10, Sarki 60");
        Assert.Equal(other, Picture(At(1).Sheet));
    }

    /// <summary>The numbers stay those of the last refresh, so it works without the list, too; and what has changed there meanwhile does not get in unasked.</summary>
    [Fact]
    public void TheListIsNotNeededForIt()
    {
        var (c, table) = Start();
        c.Ed.AddPivotChart(table, Columns, null, Place);
        c.Ed.SetInput(c.S, 1, 4, "1000");
        Done(c, () => c.Ed.ChoosePivot(Now(c.Book), "Bolt", ["Gáz", "Kert", "Sarki"]), "Összeg / Ár = x: Piac 10; y: Piac 20");
        Assert.True(c.Ed.IsPivotOld(Now(c.Book)));
        c.Ed.ChoosePivot(Now(c.Book), "Bolt", null);
        c.Ed.DeleteSheet(c.S);
        c.Ed.ChoosePivot(Now(c.Book), "Bolt", ["Kert"]);
        Assert.Equal("Összeg / Ár = x: Gáz 40, Piac 10, Sarki 60; y: Gáz 50, Piac 20, Sarki -", Shown(c.Book));
        Assert.Null(Behind(c.Book));
    }

    /// <summary>What was hidden before stays so when the list brings something new, and what is new is told.</summary>
    [Fact]
    public void WhatIsNewInTheListIsShown()
    {
        var (c, table) = Start(new PivotPlan { Rows = [new(1)], Values = [new(4)] });
        c.Ed.AddPivotChart(table, Columns, null, Place);
        c.Ed.ChoosePivot(Now(c.Book), "Bolt", ["Kert"]);
        c.Fill("A8", "2026.06.01|Bazár|x|1|5");
        c.Ed.RefreshPivot(Now(c.Book));
        Assert.Null(Behind(c.Book));
        Assert.Contains("-Kert", Items(Now(c.Book), "Bolt"), StringComparison.Ordinal);
        Assert.Contains("Bazár", Items(Now(c.Book), "Bolt"), StringComparison.Ordinal);
    }

    /// <summary>With several sheets together nothing of this is done: it would only reach the one that is seen.</summary>
    [Fact]
    public void SheetsWorkedOnTogetherGetNoneOfIt()
    {
        var (c, table) = Start();
        c.Ed.AddPivotChart(table, Columns, null, Place);
        c.Ed.AddSheet(2, "Másik");
        var (sheet, drawing) = ChartIn(c.Book);
        c.Ed.SetTogether([sheet, c.Book.FindSheet("Másik")!]);
        var state = StateOf(c.Book);
        foreach (var edit in (Action[])[() => c.Ed.AddPivotChart(Now(c.Book), Columns, null, Place), () => c.Ed.ChoosePivot(Now(c.Book), "Bolt", ["Kert"]), () => c.Ed.SetChartButtons(sheet, drawing, false)])
        {
            Assert.StartsWith("refused.together", Assert.Throws<EditRefusedException>(edit).Key, StringComparison.Ordinal);
        }
        Assert.Equal(state, StateOf(c.Book));
    }

    /// <summary>On a protected sheet nothing is chosen and no chart made, unless its owner has allowed pivot tables there.</summary>
    [Fact]
    public void AProtectedSheetStaysAsItIs()
    {
        var (c, table) = Start();
        c.Ed.AddPivotChart(table, Columns, null, Place);
        var (sheet, drawing) = ChartIn(c.Book);
        c.Ed.Protect(sheet, Permissions.None);
        var state = StateOf(c.Book);
        foreach (var edit in (Action[])[() => c.Ed.AddPivotChart(Now(c.Book), Columns, null, Place), () => c.Ed.ChoosePivot(Now(c.Book), "Bolt", ["Kert"]), () => c.Ed.SetChartButtons(sheet, ChartIn(c.Book).Drawing, false)])
        {
            Assert.Throws<EditRefusedException>(edit);
            Assert.Equal(state, StateOf(c.Book));
        }
        c.Ed.Unprotect(sheet);
        c.Ed.Protect(sheet, Permissions.Pivots);
        c.Ed.ChoosePivot(Now(c.Book), "Bolt", ["Kert", "Piac"]);
        Assert.Equal("Összeg / Ár = x: Gáz 40, Sarki 60; y: Gáz 50, Sarki -", Shown(c.Book));
        Assert.Null(Behind(c.Book));
    }

    [Fact]
    public void TheButtonsCanBeTakenOffAndPutBack()
    {
        var (c, table) = Start();
        c.Ed.AddPivotChart(table, Columns, null, Place);
        const string Same = "Összeg / Ár = x: Gáz 40, Kert -, Piac 10, Sarki 60; y: Gáz 50, Kert 30, Piac 20, Sarki -";
        (bool, bool, bool) Buttons() => ChartIn(c.Book) is var (s, d) ? Chart.Of(s, d)!.Buttons : default;
        Done(c, () => c.Ed.SetChartButtons(ChartIn(c.Book).Sheet, ChartIn(c.Book).Drawing, false), Same);
        Assert.Equal((false, false, false), Buttons());
        Done(c, () => c.Ed.ChoosePivot(Now(c.Book), "Fajta", ["x"]), "Összeg / Ár = y: Gáz 50, Kert 30, Piac 20");
        Assert.Equal((false, false, false), Buttons());
        Done(c, () => c.Ed.SetChartButtons(ChartIn(c.Book).Sheet, ChartIn(c.Book).Drawing, true), "Összeg / Ár = y: Gáz 50, Kert 30, Piac 20");
        Assert.Equal((true, true, true), Buttons());
    }

    /// <summary>Two times of one day look alike where the table shows days only: each of them is chosen by itself.</summary>
    [Fact]
    public void ItemsThatLookAlikeAreToldApart()
    {
        var c = new Calc("hu-HU").Fill("A1", "Mikor|Ár/2026.01.05 10:00|10/2026.01.05 14:00|20/2026.02.01 8:00|40");
        c.Ed.SetStyle(c.S, [Calc.Range("A2:A4")], new StyleChange { Format = "yyyy\\-mm\\-dd" });
        c.Ed.AddPivot(c.Ed.PivotSourceOf(c.Ed.ListAt(c.S, Area.Of(1, 1))), new PivotPlan { Rows = [new(0)], Values = [new(1)] }, "K");
        c.Ed.AddPivotChart(Now(c.Book), Columns, null, Place);
        var items = Editor.ItemsOf(Now(c.Book), "Mikor");
        Assert.Equal(["2026-01-05", "2026-01-05", "2026-02-01"], items.Select(i => i.Name));
        Done(c, () => c.Ed.ChoosePivotAt(Now(c.Book), "Mikor", [items[0].Place]), "Összeg / Ár = Összeg: 2026-01-05 20, 2026-02-01 40");
        Assert.Equal([true, false, false], Editor.ItemsOf(Now(c.Book), "Mikor").Select(i => i.Hidden));
        Done(c, () => c.Ed.ChoosePivotAt(Now(c.Book), "Mikor", [items[1].Place]), "Összeg / Ár = Összeg: 2026-01-05 10, 2026-02-01 40");
    }

    /// <summary>One table shows the items of a slicer in the format of the list, another one does not show them at all: what is left out is the same in both.</summary>
    [Fact]
    public void TablesOnASlicerMayNameTheirItemsDifferently()
    {
        foreach (var byChart in new[] { true, false })
        {
            var c = new Calc("hu-HU").Fill("A1", "Bolt|Ár|Darab/Piac|1200|1/Kert|2500|2/Piac|2500|4/Gáz|800|8");
            c.Ed.SetStyle(c.S, [Calc.Range("B2:B5")], new StyleChange { Format = "#,##0\\ \"Ft\"" });
            c.Ed.AddPivot(c.Ed.PivotSourceOf(c.Ed.ListAt(c.S, Area.Of(1, 1))), new PivotPlan { Rows = [new(1)], Values = [new(2)] }, "K");
            c.Ed.AddPivot(c.Ed.PivotSourceOf(c.Ed.ListAt(c.S, Area.Of(1, 1))), new PivotPlan { Rows = [new(0)], Values = [new(2)] }, "L");
            PivotTable In(string sheet) => c.Book.FindSheet(sheet)!.Pivots.All.Single();
            c.Ed.AddPivotChart(In("K"), Columns, null, Place);
            c.Ed.AddSlicer(In("K"), "Ár", false, Place);
            c.Ed.ConnectSlicer(c.Book.Slicers.All.Single(), [In("K"), In("L")]);
            if (byChart)
            {
                c.Ed.ChoosePivot(In("K"), "Ár", [Editor.ItemsOf(In("K"), "Ár")[2].Name]);
            }
            else
            {
                c.Ed.Slice(c.Book.Slicers.All.Single(), [.. c.Ed.SliceItems(c.Book.Slicers.All.Single().Cache).Take(2).Select(i => i.Name)]);
            }
            Assert.Equal((9.0, 9.0), (c.Book.FindSheet("K")!.ValueAt(In("K").Body.Row2, 1).Number, c.Book.FindSheet("L")!.ValueAt(In("L").Body.Row2, 1).Number));
            var picture = Picture(c.Book.FindSheet("L")!);
            c.Ed.RefreshPivot(In("K"));
            Assert.Equal(picture, Picture(c.Book.FindSheet("L")!));
        }
    }

    /// <summary>A table of Excel without totals, and nothing left in it: the chart shows nothing, and all of it comes back with its looks.</summary>
    [Fact]
    public void WhatIsEmptyIsEmptyInTheChart()
    {
        var (c, table) = Start();
        c.Ed.AddPivotChart(table, new ChartForm(ChartKind.Column, Lines: true), null, Place);
        c.Ed.SetChartColor(ChartIn(c.Book).Sheet, ChartIn(c.Book).Drawing, 0, null, new Rgb(0xC00000));
        var file = With(Saved(c.Book), "xl/pivotTables/pivotTable1.xml", x =>
        {
            x.SetAttributeValue("rowGrandTotals", 0);
            x.SetAttributeValue("colGrandTotals", 0);
            x.Element(x.Name.Namespace + "location")!.SetAttributeValue("ref", "A3:C8");
            foreach (var list in x.Elements().Where(e => e.Name.LocalName is "rowItems" or "colItems"))
            {
                list.Elements().Last().Remove();
                list.SetAttributeValue("count", list.Elements().Count());
            }
        });
        file = With(file, OoxmlPackage.Read(file).PartNames.First(p => p.StartsWith("xl/worksheets/sheet", StringComparison.Ordinal) && Encoding.UTF8.GetString(OoxmlPackage.Read(file).Bytes(p)!).Contains("\"A9\"", StringComparison.Ordinal)),
            x => x.Descendants().Where(e => e.Name.LocalName == "c" && ((string)e.Attribute("r")!).StartsWith('D') || e.Name.LocalName == "row" && (string?)e.Attribute("r") == "9").ToList().ForEach(e => e.Remove()));
        var (book, ed) = Open(file);
        Assert.True(Now(book).IsUnderstood, ed.PivotProblem(Now(book))?.Key);
        const string All = "Összeg / Ár = x: Gáz 40, Kert -, Piac 10, Sarki 60; y: Gáz 50, Kert 30, Piac 20, Sarki -";
        Assert.Equal(All, Shown(book));
        ed.AddSlicer(Now(book), "Nap", true, Place);
        Slicer Time() => book.Slicers.All.Single();
        var steps = StateOf(book);
        ed.SliceDays(Time(), (Serial.From(new DateTime(2025, 1, 1)), Serial.From(new DateTime(2025, 2, 1))));
        Assert.All(Series(), s => Assert.Empty(s.Values));
        Assert.Null(Behind(book));
        var (again, ed2) = Open(Saved(book));
        Assert.All(ChartData.Of(Chart.Of(ChartIn(again).Sheet, ChartIn(again).Drawing)!, ChartIn(again).Sheet).Series, s => Assert.Empty(s.Values));
        Assert.Equal("refused.chartPivotEmpty", Assert.Throws<EditRefusedException>(() => ed2.AddPivotChart(Now(again), Columns, null, Place)).Key);
        ed.SliceDays(Time(), null);
        Assert.Equal(All, Shown(book));
        Assert.Equal(new Rgb(0xC00000), ColorOf(book, "x"));
        Assert.Equal(["barChart", "lineChart"], Series().Select(s => s.Group.Kind == ChartKind.Line ? "lineChart" : "barChart"));
        book.History.Undo();
        book.History.Undo();
        Assert.Equal(steps, StateOf(book));

        IReadOnlyList<SeriesData> Series() => ChartData.Of(Chart.Of(ChartIn(book).Sheet, ChartIn(book).Drawing)!, ChartIn(book).Sheet).Series;
    }

    /// <summary>A file made in English is opened and saved in Hungarian: its chart keeps its words, and says the same.</summary>
    [Fact]
    public void AFileInAnotherLanguageKeepsItsWords()
    {
        foreach (var plan in (PivotPlan[])[new() { Rows = [new(0)], Values = [new(3)] }, new() { Rows = [new(1), new(0)], Values = [new(3)] }, new() { Rows = [new(1)], Columns = [new(0)], Values = [new(3)] }, new() { Rows = [new(2)], Values = [new(3)] }])
        {
            var c = new Calc().Fill("A1", "Day|Shop|Paid|Price/1\\5\\2026|Market|TRUE|10/2\\11\\2026|Gas|FALSE|40/4\\1\\2026|Corner|TRUE|60/|Gas|TRUE|5".Replace("\\", "-", StringComparison.Ordinal));
            c.Ed.AddPivot(c.Ed.PivotSourceOf(c.Ed.ListAt(c.S, Area.Of(1, 1))), plan, "P");
            c.Ed.AddPivotChart(Now(c.Book), Columns, null, Place);
            var file = Saved(c.Book);
            var before = ExcelPivotChartTests.TiedCharts(c.Book).Values.Single();
            var (book, ed) = Open(file);
            // By true and false it stands there with words of the other language, and is left alone as a whole.
            var isKnown = plan.Rows[0].Column != 2;
            Assert.Equal(isKnown, Now(book).IsUnderstood);
            ed.SetInput(book.Sheets[0], 9, 9, "x");
            var after = ExcelPivotChartTests.TiedCharts(Open(Saved(book)).Book).Values.Single();
            Assert.Null(ExcelPivotChartTests.Difference(ExcelPivotChartTests.Describe(after), ExcelPivotChartTests.Describe(before)));
            if (!isKnown)
            {
                continue;
            }
            // Refreshed it is a table of this program, in its language, and still one with its chart.
            ed.SetInput(book.Sheets[0], 1, 3, "11");
            ed.RefreshPivot(Now(book));
            Assert.Null(Behind(book));
        }
    }

    /// <summary>The numbers of the table shown in another way: the chart writes them so, too, at once; and undone it is as before.</summary>
    [Fact]
    public void AnotherFormatOfTheCellsIsSeenInTheChart()
    {
        var (c, table) = Start(new PivotPlan { Rows = [new(0)], Values = [new(4)] });
        c.Ed.AddPivotChart(table, Columns, null, Place);
        ChartItems Values() => ChartData.Of(Chart.Of(ChartIn(c.Book).Sheet, ChartIn(c.Book).Drawing)!, ChartIn(c.Book).Sheet).Series[0].Items;
        string Name() => ChartData.Of(Chart.Of(ChartIn(c.Book).Sheet, ChartIn(c.Book).Drawing)!, ChartIn(c.Book).Sheet).Series[0].Categories.Values[0].Text;
        var (was, called) = (Values().Formats[0], Name());
        var (dress, body) = (Now(c.Book).Dress, Now(c.Book).Body);
        c.Ed.SetStyle(Now(c.Book).Sheet, [new Area(body.Row1 + 1, 1, body.Row2, 1)], new StyleChange { Format = "0.0%" });
        Assert.NotEqual(dress, Now(c.Book).Dress);
        Assert.Equal("0.0%", Values().Formats[0]);
        c.Book.History.Undo();
        Assert.Equal((dress, was, called), (Now(c.Book).Dress, Values().Formats[0], Name()));
    }

    /// <summary>Moving a picture is no reason to work a table out again; what touches it is.</summary>
    [Fact]
    public void WhatIsKnownOfATableIsKept()
    {
        var (c, table) = Start();
        c.Ed.AddPivotChart(table, Columns, null, Place);
        var (first, known) = (Now(c.Book), Now(c.Book).Understand());
        c.Ed.PlaceDrawing(ChartIn(c.Book).Sheet, ChartIn(c.Book).Drawing, Place with { From = new(3, 9), To = new(18, 15) }, false);
        c.Ed.SetInput(c.S, 1, 4, "15");
        Assert.Same(first, Now(c.Book));
        Assert.Same(known, Now(c.Book).Understand());
        Assert.Null(Behind(c.Book));
        c.Ed.InsertRows(Now(c.Book).Sheet, 0, 1);
        Assert.NotSame(first, Now(c.Book));
        c.Ed.AddSlicer(Now(c.Book), "Bolt", false, Place);
        var second = Now(c.Book);
        c.Ed.Slice(c.Book.Slicers.All.Single(), ["Gáz"]);
        Assert.NotSame(second, Now(c.Book));
        Assert.Null(Behind(c.Book));
        c.Book.History.Undo();
        Assert.Equal("Down Bolt 4/4; Across Fajta 2/2", Levers(Now(c.Book)));
    }

    /// <summary>What the program does by itself after an edit is not what the user has done.</summary>
    [Fact]
    public void TablesThatHaveBeenWorkedOutAreToldOnce()
    {
        var (c, table) = Start();
        Assert.Empty(c.Ed.TakeStood());
        var was = table.Full;
        c.Ed.ChoosePivot(table, "Bolt", ["Kert"]);
        c.Ed.ChoosePivot(Now(c.Book), "Bolt", ["Kert", "Gáz"]);
        var told = Assert.Single(c.Ed.TakeStood());
        Assert.Equal((Now(c.Book).Part, was), (told.Table.Part, told.Was));
        Assert.Empty(c.Ed.TakeStood());
    }

    // ---- Looks ----

    [Fact]
    public void ColoursBelongToWhatIsShownNotToItsPlace()
    {
        var (c, table) = Start();
        c.Ed.AddPivotChart(table, Columns, null, Place);
        Rgb red = new(0xC00000), plain = ColorOf(c.Book, "x")!.Value;
        var (sheet, drawing) = ChartIn(c.Book);
        c.Ed.SetChartColor(sheet, drawing, 1, null, red);
        PivotPlan Plan() => c.Ed.PlanOf(Now(c.Book), c.Ed.SourceOf(Now(c.Book)))!;
        PivotBy by = new(2);
        // The first one goes: the other keeps its colour, though it is the first now.
        c.Ed.ChangePivot(Now(c.Book), Plan() with { Hidden = new Dictionary<PivotBy, IReadOnlySet<string>> { [by] = new HashSet<string> { "x" } } });
        Assert.Equal(red, ColorOf(c.Book, "y"));
        c.Ed.ChangePivot(Now(c.Book), Plan() with { Hidden = new Dictionary<PivotBy, IReadOnlySet<string>>() });
        Assert.Equal((plain, red), (ColorOf(c.Book, "x"), ColorOf(c.Book, "y")));
        // It goes itself, and comes back as it was, even from a file.
        c.Ed.ChangePivot(Now(c.Book), Plan() with { Hidden = new Dictionary<PivotBy, IReadOnlySet<string>> { [by] = new HashSet<string> { "y" } } });
        var (book, ed) = Open(Saved(c.Book));
        ed.ChangePivot(Now(book), ed.PlanOf(Now(book), ed.SourceOf(Now(book)))! with { Hidden = new Dictionary<PivotBy, IReadOnlySet<string>>() });
        Assert.Equal((plain, red), (ColorOf(book, "x"), ColorOf(book, "y")));
        // Given back to the program it is one of the usual ones again.
        (sheet, drawing) = ChartIn(book);
        ed.SetChartColor(sheet, drawing, 1, null, null);
        Assert.NotEqual(red, ColorOf(book, "y"));
        Assert.Null(Behind(book));
    }

    [Fact]
    public void ColouredSlicesStayWithTheirNames()
    {
        var (c, table) = Start(new PivotPlan { Rows = [new(1)], Values = [new(4)] });
        c.Ed.AddPivotChart(table, Pie, null, Place);
        Rgb red = new(0xC00000);
        var (sheet, drawing) = ChartIn(c.Book);
        // Gáz, Kert, Piac, Sarki
        c.Ed.SetChartColor(sheet, drawing, 0, 2, red);
        PivotPlan Plan() => c.Ed.PlanOf(Now(c.Book), c.Ed.SourceOf(Now(c.Book)))!;
        PivotBy by = new(1);
        void Hide(params string[] names) => c.Ed.ChangePivot(Now(c.Book), Plan() with { Hidden = names.Length == 0 ? new Dictionary<PivotBy, IReadOnlySet<string>>() : new Dictionary<PivotBy, IReadOnlySet<string>> { [by] = names.ToHashSet() } });
        Hide("Gáz");
        Assert.Equal(red, ColorOf(c.Book, "Összeg", 1));
        Assert.NotEqual(red, ColorOf(c.Book, "Összeg", 2));
        Hide("Piac");
        Assert.All(Enumerable.Range(0, 3), i => Assert.NotEqual(red, ColorOf(c.Book, "Összeg", i)));
        Hide();
        Assert.Equal(red, ColorOf(c.Book, "Összeg", 2));
        Assert.Null(Behind(c.Book));
        Saved(c.Book);
    }

    /// <summary>Kinds nobody can choose here for a pivot table, but Excel can: they follow their table all the same.</summary>
    [Theory]
    [InlineData(ChartKind.Surface, false)]
    [InlineData(ChartKind.Contour, false)]
    [InlineData(ChartKind.Surface, true)]
    [InlineData(ChartKind.Bar, true)]
    public void KindsOnlyExcelMakesFollowTheTableToo(ChartKind kind, bool lines)
    {
        var (c, table) = Start();
        c.Ed.AddPivotChart(table, Columns, null, Place);
        var file = OoxmlPackage.Read(XlsxWriter.Write(c.Book));
        var part = ChartIn(c.Book).Drawing.ChartPart!;
        var space = new XElement(file.Xml(part)!);
        new ChartEdit(space, ChartIn(c.Book).Sheet).SetForm(new ChartForm(kind, Lines: lines));
        file.Set(part, space);
        var book = XlsxReader.Read(file.ToBytes(), Hu);
        Assert.Null(Behind(book));
        Assert.Empty(book.Notices);
        var ed = new Editor(book);
        var was = Shown(book);
        Assert.Contains("Piac", was, StringComparison.Ordinal);
        var kinds = Chart.Of(ChartIn(book).Sheet, ChartIn(book).Drawing)!.Groups.Select(g => g.Kind).ToList();
        foreach (var act in (Action[])[() => ed.ChoosePivot(Now(book), "Bolt", ["Kert"]), () => ed.ChoosePivot(Now(book), "Bolt", null), () => ed.ChangePivot(Now(book), new PivotPlan { Rows = [new(2)], Columns = [new(1)], Values = [new(4)] }), () => ed.RefreshPivot(Now(book))])
        {
            act();
            Assert.Null(Behind(book));
            var saved = XlsxWriter.Write(book);
            PreservationTests.AssertValid(saved);
            Assert.Null(Behind(XlsxReader.Read(saved, Hu)));
            var chart = Chart.Of(ChartIn(book).Sheet, ChartIn(book).Drawing)!;
            Assert.Subset(kinds.ToHashSet(), chart.Groups.Select(g => g.Kind).ToHashSet());
            Assert.NotEmpty(ChartLayout.Of(chart, ChartData.Of(chart, ChartIn(book).Sheet), 400, 300, 1, (t, l) => (t.Length * l.Size * 0.5, l.Size * 1.25)).Hits);
        }
        Assert.NotEqual(was, Shown(book));
        while (book.History.CanUndo)
        {
            book.History.Undo();
        }
        Assert.Equal(was, Shown(book));
    }

    [Fact]
    public void ALineBesideColumnsStaysOne()
    {
        var (c, table) = Start(new PivotPlan { Rows = [new(1)], Values = [new(4), new(3)] });
        c.Ed.AddPivotChart(table, new ChartForm(ChartKind.Column, Lines: true), null, Place);
        string Kinds() => ChartIn(c.Book) is var (s, d) && Chart.Of(s, d) is { } chart ? string.Join(" ", chart.Groups.SelectMany(g => g.Series.Select(x => (Order: Chart.Whole(x.Xml, "order"), g.Kind))).OrderBy(x => x.Order).Select(x => x.Kind)) : "";
        Assert.Equal("Column Line", Kinds());
        // Divided by kind there are two of each.
        c.Ed.ChangePivot(Now(c.Book), c.Ed.PlanOf(Now(c.Book), c.Ed.SourceOf(Now(c.Book)))! with { Columns = [new(2)] });
        Assert.Equal("Column Line Column Line", Kinds());
        Assert.Null(Behind(c.Book));
        c.Ed.ChangePivot(Now(c.Book), c.Ed.PlanOf(Now(c.Book), c.Ed.SourceOf(Now(c.Book)))! with { Columns = [], Values = [new(3)] });
        Assert.Equal("Line", Kinds());
        Assert.Equal("Összeg / Darab = Összeg: Gáz 5, Kert 3, Piac 7, Sarki 2", Shown(c.Book));
        Saved(c.Book);
    }

    [Fact]
    public void LabelsLimitsAndWordsStay()
    {
        var (c, table) = Start();
        c.Ed.AddPivotChart(table, Columns, "Saját cím", Place);
        void On(Action<Sheet, Drawing> edit) => edit(ChartIn(c.Book).Sheet, ChartIn(c.Book).Drawing);
        On((s, d) => c.Ed.SetChartLabels(s, d, true));
        On((s, d) => c.Ed.SetChartLegend(s, d, Side.Top));
        On((s, d) => c.Ed.SetChartLimits(s, d, Chart.Of(s, d)!.Axes.First(a => a.Kind == AxisKind.Value).Id, 0, 200));
        On((s, d) => c.Ed.SetChartTrend(s, d, 0, new ChartTrend(TrendKind.Linear)));
        On((s, d) => c.Ed.SetChartButtons(s, d, false));
        c.Ed.ChangePivot(Now(c.Book), c.Ed.PlanOf(Now(c.Book), c.Ed.SourceOf(Now(c.Book)))! with { Rows = [new(0, PivotUnit.Years)] });
        c.Ed.ChangePivot(Now(c.Book), c.Ed.PlanOf(Now(c.Book), c.Ed.SourceOf(Now(c.Book)))! with { Rows = [new(1)] });
        var chart = Chart.Of(ChartIn(c.Book).Sheet, ChartIn(c.Book).Drawing)!;
        Assert.Equal("Saját cím = x: Gáz 40, Kert -, Piac 10, Sarki 60; y: Gáz 50, Kert 30, Piac 20, Sarki -", Shown(c.Book));
        Assert.All(chart.Groups[0].Series, s => Assert.True(s.Labels?.Value));
        Assert.Equal((Side.Top, 200.0, 1, (false, false, false)), (chart.Legend!.Side, chart.Axes.First(a => a.Kind == AxisKind.Value).Max, chart.Groups[0].Series[0].Trends.Count, chart.Buttons));
        On((s, d) => c.Ed.SetChartButtons(s, d, true));
        Assert.Equal((true, true, true), Chart.Of(ChartIn(c.Book).Sheet, ChartIn(c.Book).Drawing)!.Buttons);
        Saved(c.Book);
        // The numbers are chosen in the table, not here.
        Assert.Equal("refused.chartPivot", Assert.Throws<EditRefusedException>(() => On((s, d) => c.Ed.SetChartSource(s, d, c.Ed.ChartSourceFor(c.S, [Area.Of(0, 0)])))).Key);
    }

    // ---- Names, copies, and without the table ----

    [Fact]
    public void ARenamedSheetIsStillFound()
    {
        var (c, table) = Start();
        c.Ed.AddPivotChart(table, Columns, null, Place);
        const string Same = "Összeg / Ár = x: Gáz 40, Kert -, Piac 10, Sarki 60; y: Gáz 50, Kert 30, Piac 20, Sarki -";
        Done(c, () => c.Ed.RenameSheet(Now(c.Book).Sheet, "Kiadás '26"), Same);
        Assert.EndsWith("]Kiadás '26!" + table.Name, ExcelPivotChartTests.TiedCharts(c.Book).Single().Value.Descendants().First(e => e.Name.LocalName == "pivotSource").Elements().First().Value, StringComparison.Ordinal);
        // A chart that nobody has told of it finds its table by the addresses it has.
        var (book, ed) = Open(With(Saved(c.Book), "xl/charts/chart1.xml", x => x.Descendants().First(e => e.Name.LocalName == "pivotSource").Elements().First().Value = "[a.xlsx]Régi!" + table.Name));
        ed.ChangePivot(Now(book), ed.PlanOf(Now(book), ed.SourceOf(Now(book)))! with { Columns = [] });
        Assert.Equal("Összeg / Ár = Összeg: Gáz 90, Kert 30, Piac 30, Sarki 60", Shown(book));
        Assert.Null(Behind(book));
    }

    [Fact]
    public void ACopyShowsTheSameTableAndHasLooksOfItsOwn()
    {
        var (c, table) = Start();
        c.Ed.AddPivotChart(table, Columns, null, Place);
        var (sheet, drawing) = ChartIn(c.Book);
        Rgb red = new(0xC00000), blue = new(0x0000C0);
        c.Ed.SetChartColor(sheet, drawing, 1, null, red);
        const string Same = "Összeg / Ár = x: Gáz 40, Kert -, Piac 10, Sarki 60; y: Gáz 50, Kert 30, Piac 20, Sarki -";
        (sheet, drawing) = ChartIn(c.Book);
        Done(c, () => c.Ed.PasteChart(c.Ed.CopyChart(sheet, drawing), c.S, Place), Same);
        Assert.Equal([0, 1], ExcelPivotChartTests.TiedCharts(c.Book).Values.Select(ChartEdit.NumberOf).Order());
        // The copy is on the sheet of the list, which comes first.
        c.Ed.SetChartColor(ChartIn(c.Book).Sheet, ChartIn(c.Book).Drawing, 1, null, blue);
        PivotPlan Plan() => c.Ed.PlanOf(Now(c.Book), c.Ed.SourceOf(Now(c.Book)))!;
        c.Ed.ChangePivot(Now(c.Book), Plan() with { Hidden = new Dictionary<PivotBy, IReadOnlySet<string>> { [new(2)] = new HashSet<string> { "y" } } });
        c.Ed.ChangePivot(Now(c.Book), Plan() with { Hidden = new Dictionary<PivotBy, IReadOnlySet<string>>() });
        foreach (var (which, color) in new[] { (0, blue), (1, red) })
        {
            var (s, d) = ChartIn(c.Book, which);
            var chart = Chart.Of(s, d)!;
            Assert.Equal(color, chart.ColorOf(chart.Groups[0], chart.Groups[0].Series[1]));
            Assert.Equal(Same, Shown(c.Book, which));
        }
        Assert.Null(Behind(c.Book));
        // Cut out and laid somewhere else it stays the one it was.
        var clip = c.Ed.CopyChart(ChartIn(c.Book).Sheet, ChartIn(c.Book).Drawing, cut: true);
        c.Ed.PasteChart(clip, Now(c.Book).Sheet, Place);
        Assert.Equal([0, 1], ExcelPivotChartTests.TiedCharts(c.Book).Values.Select(ChartEdit.NumberOf).Order());
        Assert.Null(Behind(c.Book));
        Saved(c.Book);
    }

    [Fact]
    public void ACopyOfTheSheetHasATableAndAChartOfItsOwn()
    {
        var (c, table) = Start();
        c.Ed.AddPivotChart(table, Columns, null, Place);
        c.Ed.DuplicateSheet(Now(c.Book).Sheet);
        Assert.Null(Behind(c.Book));
        var copy = c.Book.Sheets.Last(s => !s.Pivots.IsEmpty);
        c.Ed.ChangePivot(copy.Pivots.All[0], c.Ed.PlanOf(copy.Pivots.All[0], c.Ed.SourceOf(copy.Pivots.All[0]))! with { Columns = [] });
        Assert.Equal("Összeg / Ár = x: Gáz 40, Kert -, Piac 10, Sarki 60; y: Gáz 50, Kert 30, Piac 20, Sarki -", Shown(c.Book, 0));
        Assert.Equal("Összeg / Ár = Összeg: Gáz 90, Kert 30, Piac 30, Sarki 60", Shown(c.Book, 1));
        Assert.Null(Behind(c.Book));
        Saved(c.Book);
    }

    [Fact]
    public void WithoutItsTableTheChartKeepsItsNumbers()
    {
        var (c, table) = Start(new PivotPlan { Rows = [new(1), new(2)], Values = [new(4)] });
        c.Ed.AddPivotChart(table, Columns, null, Place);
        c.Ed.PasteChart(c.Ed.CopyChart(ChartIn(c.Book).Sheet, ChartIn(c.Book).Drawing), c.S, Place);
        const string Left = "Összeg / Ár = Összeg: Gáz – x 40, Gáz – y 50, Kert – y 30, Piac – x 10, Piac – y 20, Sarki – x 60";
        var state = StateOf(c.Book);
        Done(c, () => c.Ed.DeletePivot(Now(c.Book)), Left, 1);
        Assert.Equal(Left, Shown(c.Book, 0));
        Assert.Empty(ExcelPivotChartTests.TiedCharts(c.Book));
        c.Book.History.Undo();
        Assert.Equal(state, StateOf(c.Book));
        // The same when the sheet goes; the chart on the other sheet stays.
        Done(c, () => c.Ed.DeleteSheet(Now(c.Book).Sheet), Left);
        c.Book.History.Undo();
        Assert.Null(Behind(c.Book));
    }

    [Fact]
    public void ATableMadeOrdinaryCellsGoesOnBeingShown()
    {
        var (c, table) = Start();
        c.Ed.AddPivotChart(table, Columns, null, Place);
        Done(c, () => c.Ed.MakePivotPlain(Now(c.Book)), "Összeg / Ár = x: Gáz 40, Kert -, Piac 10, Sarki 60; y: Gáz 50, Kert 30, Piac 20, Sarki -");
        Assert.Empty(ExcelPivotChartTests.TiedCharts(c.Book));
        var (sheet, drawing) = ChartIn(c.Book);
        // It is a chart of cells like any other now, and follows them.
        Assert.NotNull(ChartSource.Of(Chart.Of(sheet, drawing)!, sheet));
        var (row, col) = Calc.At("B5");
        c.Ed.SetInput(sheet, row, col, "7");
        Assert.Equal("Összeg / Ár = x: Gáz 7, Kert -, Piac 10, Sarki 60; y: Gáz 50, Kert 30, Piac 20, Sarki -", Shown(c.Book));
        Saved(c.Book);
    }

    [Fact]
    public void TotalsBetweenTheCellsAreLeftOutOfAnOrdinaryChartToo()
    {
        var (c, table) = Start(new PivotPlan { Rows = [new(1), new(2)], Values = [new(4)] });
        c.Ed.AddPivotChart(table, Lines, null, Place);
        Done(c, () => c.Ed.MakePivotPlain(Now(c.Book)), "Összeg / Ár = Összeg: Gáz – x 40, Gáz – y 50, Kert – y 30, Piac – x 10, Piac – y 20, Sarki – x 60");
    }
}
