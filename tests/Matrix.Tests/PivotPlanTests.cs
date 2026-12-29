// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Editing;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Model;
using Matrix.Sheets.Pivots;
using Xunit;
using static Matrix.Tests.PivotTests;

namespace Matrix.Tests;

/// <summary>What the panel offers beyond adding up: parts of the whole, running totals, only the largest, weeks and ranges, and free cells to put the table into.</summary>
public class PivotPlanTests
{
    // Pays per month and shop; Kert has nothing in the second quarter.
    private const string List = "Nap|Bolt|Fajta|Ár/2026.01.05|Piac|étel|10/2026.01.20|Kert|virág|30/2026.02.10|Piac|étel|20/2026.02.11|Gáz|autó|40/2026.04.01|Piac|virág|60/2026.05.15|Gáz|autó|40";

    private static (Calc C, PivotSource Source) Start()
    {
        var c = new Calc("hu-HU").Fill("A1", List);
        return (c, c.Ed.PivotSourceOf(c.Ed.ListAt(c.S, Area.Of(1, 1))));
    }

    private static string Made(PivotPlan plan, out string formats)
    {
        var (c, source) = Start();
        var table = c.Ed.AddPivot(source, plan, "K").Table;
        Assert.Equal("", Reason(c.Ed, table));
        formats = c.Book.Styles[table.Sheet.StyleAt(table.Body.Row2 - 1, table.Body.Col2)].Format;
        var (book, ed) = Open(Saved(c.Book));
        Assert.Equal("", Reason(ed, Only(book)));
        Assert.Equal(Picture(table.Sheet), Picture(Only(book).Sheet));
        // The panel reads back what it was asked for, and arranging it the same way changes nothing.
        var read = ed.PlanOf(Only(book), ed.SourceOf(Only(book)))!;
        Assert.Equal((string.Join(';', plan.Rows), string.Join(';', plan.Columns), string.Join(';', plan.Values), plan.Top, plan.LargestFirst), (string.Join(';', read.Rows), string.Join(';', read.Columns), string.Join(';', read.Values), read.Top, read.LargestFirst));
        ed.ChangePivot(Only(book), read);
        Assert.Equal(Picture(table.Sheet), Picture(Only(book).Sheet));
        Saved(book);
        return Picture(table.Sheet).Trim('\n');
    }

    /// <summary>Quarters beside a column whose days a timeline went by once: when that is gone, and days have gone from the list as well, the items are still found by their numbers.</summary>
    [Fact]
    public void ItemsKeepTheirNumbersBesideGroups()
    {
        var c = new Calc("hu-HU").Fill("A1", List);
        var table = c.Ed.AddPivot(c.Ed.PivotSourceOf(c.Ed.ListAt(c.S, Area.Of(1, 1))), new PivotPlan { Rows = [new(1)], Columns = [new(0, PivotUnit.Quarters)], Values = [new(3), new(3, PivotFunction.Count)], ValuesDown = true }, "K").Table;
        c.Ed.AddSlicer(table, "Nap", true, new DrawingPlace(new CellPos(12, 1), (0, 0), new CellPos(20, 6), (0, 0), (0, 0), (400, 200)));
        PivotTable Now() => Only(c.Book);
        c.Ed.ChangePivot(Now(), c.Ed.PlanOf(Now(), c.Ed.SourceOf(Now()))! with { LargestFirst = true });
        c.Ed.DeleteSlicer(c.Book.Slicers.All.Single());
        c.Ed.DeleteRows(c.S, 1, 4);
        var plan = c.Ed.PlanOf(Now(), c.Ed.SourceOf(Now()))!;
        c.Ed.ChangePivot(Now(), plan with { LargestFirst = false });
        Assert.Equal("", Reason(c.Ed, Now()));
        Saved(c.Book);
        c.Ed.ChangePivot(Now(), plan with { Columns = [], Rows = [new(0)], Values = [new(3)], ValuesDown = false });
        Assert.Equal("Nap|Összeg / Ár\n46113|60\n46157|40\nVégösszeg|100", Picture(Now().Sheet).Trim('\n'));
        Saved(c.Book);
    }

    private static PivotPlan By(int row, PivotShow show, PivotFunction function = PivotFunction.Sum) => new() { Rows = [new PivotBy(row)], Values = [new PivotAsk(3, function, show)] };

    [Theory]
    [InlineData(PivotShow.PercentOfTotal, "Összeg / Ár %", "0.4|0.15|0.45|1", "0.0%")]
    [InlineData(PivotShow.PercentOfColumn, "Összeg / Ár %", "0.4|0.15|0.45|1", "0.0%")]
    [InlineData(PivotShow.RunningTotal, "Összeg / Ár, gyűjtve", "80|110|200|", "#,##0")]
    [InlineData(PivotShow.PercentOfRunningTotal, "Összeg / Ár, gyűjtve %", "0.4|0.55|1|", "0.0%")]
    [InlineData(PivotShow.DifferenceFrom, "Összeg / Ár, változás", "|-50|60|", "#,##0")]
    [InlineData(PivotShow.PercentDifferenceFrom, "Összeg / Ár, változás %", "|-0.625|2|", "0.0%")]
    [InlineData(PivotShow.RankDescending, "Összeg / Ár, helyezés", "2|3|1|", "0")]
    [InlineData(PivotShow.RankAscending, "Összeg / Ár, helyezés", "2|1|3|", "0")]
    public void ResultsBesideOthers(PivotShow show, string name, string results, string format)
    {
        var r = results.Split('|');
        string Line(string label, string v) => v.Length > 0 ? label + "|" + v : label;
        Assert.Equal($"Bolt|{name}\n{Line("Gáz", r[0])}\n{Line("Kert", r[1])}\n{Line("Piac", r[2])}\n{Line("Végösszeg", r[3])}", Made(By(1, show), out var has));
        Assert.Equal(format, has);
    }

    [Fact]
    public void PartsOfAGroupAndOfAColumn()
    {
        Assert.Equal("Fajta|Bolt|Összeg / Ár %\nautó|Gáz|1\nautó összesen||0.4\nétel|Piac|1\nétel összesen||0.15\nvirág|Kert|0.333333333333\n|Piac|0.666666666667\nvirág összesen||0.45\nVégösszeg||1",
            Made(new PivotPlan { Rows = [new(2), new(1)], Values = [new(3, PivotFunction.Sum, PivotShow.PercentOfParentRow)] }, out _));
        Assert.Equal("Összeg / Ár %|Fajta\nBolt|autó|étel|virág|Végösszeg\nGáz|1|0|0|0.4\nKert|0|0|0.333333333333|0.15\nPiac|0|1|0.666666666667|0.45\nVégösszeg|1|1|1|1",
            Made(new PivotPlan { Rows = [new(1)], Columns = [new(2)], Values = [new(3, PivotFunction.Sum, PivotShow.PercentOfColumn)] }, out _));
        // The running total goes along the last field down: within each year.
        Assert.Equal("Év|Hónap|Összeg / Ár|Összeg / Ár, gyűjtve\n2026|január|40|40\n|február|60|100\n|április|60|160\n|május|40|200\n2026 összesen||200\nVégösszeg||200",
            Made(new PivotPlan { Rows = [new(0, PivotUnit.Months)], Values = [new(3), new(3, PivotFunction.Sum, PivotShow.RunningTotal)] }, out _));
    }

    [Fact]
    public void OnlyTheLargest()
    {
        Assert.Equal("Bolt|Összeg / Ár\nGáz|80\nPiac|90\nVégösszeg|170", Made(By(1, PivotShow.Plain) with { Top = new PivotTop(2) }, out _));
        Assert.Equal("Bolt|Összeg / Ár\nKert|30\nVégösszeg|30", Made(By(1, PivotShow.Plain) with { Top = new PivotTop(1, Smallest: true) }, out _));
        Assert.Equal("Bolt|Összeg / Ár %\nPiac|0.529411764706\nGáz|0.470588235294\nVégösszeg|1", Made(By(1, PivotShow.PercentOfTotal) with { Top = new PivotTop(2), LargestFirst = true }, out _));
        // Another one comes to the top as soon as the list says so.
        var (c, source) = Start();
        var table = c.Ed.AddPivot(source, By(1, PivotShow.Plain) with { Top = new PivotTop(1) }, "K").Table;
        Assert.Equal("Bolt|Összeg / Ár\nPiac|90\nVégösszeg|90", Picture(table.Sheet).Trim('\n'));
        c["D3"] = "1000";
        Assert.Equal("Bolt|Összeg / Ár\nKert|1000\nVégösszeg|1000", Picture(c.Ed.RefreshPivot(table).Table.Sheet).Trim('\n'));
        // Taken away again nothing of it stays in the file.
        table = c.Ed.ChangePivot(c.Book.Sheets[1].Pivots.All[0], By(1, PivotShow.Plain)).Table;
        Assert.DoesNotContain("<filter", table.Xml.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("measureFilter", table.Xml.ToString(), StringComparison.Ordinal);
        Saved(c.Book);
    }

    [Fact]
    public void WeeksAndRanges()
    {
        // Weeks begin on Monday: the first day of the list is one, the 1st of April a Wednesday.
        var weeks = Made(new PivotPlan { Rows = [new(0, PivotUnit.Days, 7)], Values = [new(3)] }, out _);
        Assert.StartsWith("Hét|Összeg / Ár\n2026. 01. 05. - 2026. 01. 11.|10\n2026. 01. 19. - 2026. 01. 25.|30\n2026. 02. 09. - 2026. 02. 15.|60\n2026. 03. 30. - 2026. 04. 05.|60\n", weeks, StringComparison.Ordinal);
        Assert.Equal("Ár|Darab / Bolt\n0-19|1\n20-39|2\n40-60|3\nVégösszeg|6", Made(new PivotPlan { Rows = [new(3, PivotUnit.Ranges, 20)], Values = [new(1, PivotFunction.Count)] }, out _));

        var (c, source) = Start();
        c["D3"] = "0,25";
        var table = c.Ed.AddPivot(source, new PivotPlan { Rows = [new(3, PivotUnit.Ranges, 0.5)], Values = [new(1, PivotFunction.Count)] }, "K").Table;
        Assert.StartsWith("Ár|Darab / Bolt\n0-0,5|1\n10-10,5|1\n20-20,5|1\n40-40,5|2\n59,5-60|1\n", Picture(table.Sheet).Trim('\n'), StringComparison.Ordinal);
        c["D4"] = "-3";
        c["D5"] = "sok";
        Assert.Equal(("pivot.notNumber", "D5"), Assert.Throws<EditRefusedException>(() => c.Ed.RefreshPivot(table)) is var e ? (e.Key, (string)e.Args[1]) : default);
        c["D5"] = "1E+9";
        Assert.Equal("pivot.tooManyGroups", Assert.Throws<EditRefusedException>(() => c.Ed.RefreshPivot(table)).Key);
        c["D5"] = "100";
        // Below where the ranges begin there is one for all of them.
        table = c.Ed.RefreshPivot(table).Table;
        Assert.StartsWith("Ár|Darab / Bolt\n<0|1\n0-0,5|1\n", Picture(table.Sheet).Trim('\n'), StringComparison.Ordinal);
        Assert.Equal("", Reason(c.Ed, table));
        Saved(c.Book);
        // No unit of its own making, no step of nothing.
        foreach (var by in new PivotBy[] { new(0, PivotUnit.Hours, 2), new(0, PivotUnit.Days, 1.5), new(0, PivotUnit.Years) { Alone = true }, new(0, PivotUnit.Months) { Hand = "x" }, new(3, PivotUnit.Ranges), new(3, PivotUnit.Ranges, double.NaN), new(3, PivotUnit.Ranges, -1) })
        {
            Assert.Equal("pivot.cannot.groups", Assert.Throws<EditRefusedException>(() => c.Ed.AddPivot(source, new PivotPlan { Rows = [by], Values = [new(3)] }, "K")).Key);
        }
        Assert.Equal((-3.0, 100.0, 6), c.Ed.PivotRange(source, 3));
        Assert.Null(c.Ed.PivotRange(source, 0));
        Assert.Null(c.Ed.PivotRange(source, 1));
    }

    [Fact]
    public void IntoFreeCells()
    {
        var (c, source) = Start();
        var state = Calc.State(c.Book);
        var table = c.Ed.AddPivot(source, By(1, PivotShow.Plain) with { Filters = [new(2)] }, "K", (c.S, new CellPos(0, 5))).Table;
        Assert.Equal((c.S, "F3:G7", 1), (table.Sheet, A1.Range(table.Body), c.Book.Sheets.Count));
        Assert.Equal(("Fajta", "(Mind)", "Végösszeg", "200"), (Calc.Text(c.S.ValueAt(0, 5)), Calc.Text(c.S.ValueAt(0, 6)), Calc.Text(c.S.ValueAt(6, 5)), Calc.Text(c.S.ValueAt(6, 6))));
        Assert.Equal("", Reason(c.Ed, table));
        // The list beside it goes on being a list of its own.
        Assert.Equal("A1:D7", A1.Range(c.Ed.ListAt(c.S, Area.Of(1, 1)).Area));
        c["A8"] = "2026.06.01";
        c["B8"] = "Új";
        c["D8"] = "5";
        table = c.Ed.RefreshPivot(table).Table;
        Assert.Equal("F3:G8", A1.Range(table.Body));
        var (book, ed) = Open(Saved(c.Book));
        Assert.Equal("", Reason(ed, Only(book)));
        while (c.Book.History.CanUndo)
        {
            c.Book.History.Undo();
        }

        // Where something stands, nothing is written.
        (c, source) = Start();
        c["G5"] = "Fontos";
        state = Calc.State(c.Book);
        Assert.Equal(("pivot.noRoom", "G5"), Assert.Throws<EditRefusedException>(() => c.Ed.AddPivot(source, By(1, PivotShow.Plain), "K", (c.S, new CellPos(1, 5)))) is var e ? (e.Key, (string)e.Args[0]) : default);
        Assert.Equal("pivot.noRoom", Assert.Throws<EditRefusedException>(() => c.Ed.AddPivot(source, By(1, PivotShow.Plain), "K", (c.S, new CellPos(2, 2)))).Key);
        Assert.Equal(state, Calc.State(c.Book));
        // On another sheet, beside a first one: each has its place.
        var other = c.Ed.AddSheet(1, "Más");
        var one = c.Ed.AddPivot(source, By(1, PivotShow.Plain), "K", (other, new CellPos(0, 0))).Table;
        var two = c.Ed.AddPivot(source, By(2, PivotShow.PercentOfTotal), "K", (other, new CellPos(0, 3))).Table;
        Assert.Equal((2, "A1:B5", "D1:E5"), (other.Pivots.All.Count, A1.Range(one.Body), A1.Range(two.Body)));
        Assert.Equal("pivot.noRoom", Assert.Throws<EditRefusedException>(() => c.Ed.AddPivot(source, By(1, PivotShow.Plain), "K", (other, new CellPos(3, 1)))).Key);
        Saved(c.Book);
    }
}
