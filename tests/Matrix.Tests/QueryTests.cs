// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text.Json;
using Matrix.Common.Forms;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Xunit;

namespace Matrix.Tests;

/// <summary>"Show those where…": which rows are found, also by what stands in another table, and what gets onto the new sheet.</summary>
public class QueryTests
{
    private static readonly CultureInfo Hu = CultureInfo.GetCultureInfo("hu-HU");

    /// <summary>Customers and what they ordered, side by side; all of them made up.</summary>
    private static Calc Shop()
    {
        var c = new Calc("hu-HU").Fill("A1", "Kód|Név|Város/V-01|Minta Mária|Pécs/V-02|Próba Kft.|Győr/V-03|Teszt Elek|pécs/V-04|Senki* Sándor|")
            .Fill("F1", "Szám|Vevő|Összeg|Kelt|Kész/1|V-01|1000|2026.03.04|igen/2|V-02|2500|2026.03.05|/3|v-01|800|2025.12.31|nem/4|V-03|12000|2026.01.02|igen/5||40|2026.03.04|/|||/6|V-04|0|2026.03.06|IGEN");
        c.Ed.MakeTable(c.S, Calc.Range("A1:C5"), true);
        c.Ed.MakeTable(c.S, Calc.Range("F1:J8"), true);
        c.Ed.RenameTable(c.Book.Tables[0], "Vevők");
        c.Ed.RenameTable(c.Book.Tables[1], "Rendelések");
        c.Ed.SetLink(c.Book.Tables[1], 1, c.Book.Tables[0], 0);
        return c;
    }

    private static QueryField F(string column) => column.Split('.') is [var through, var own] ? new QueryField(own, through) : new QueryField(column);

    private static RecordQuery Q(string conditions, bool any = false, string fields = "Szám") => new([.. fields.Split(' ').Select(F)],
        [.. conditions.Split(" & ", StringSplitOptions.RemoveEmptyEntries).Select(c => c.Split(' ', 3)).Select(p => new QueryCondition(F(p[0]), Enum.Parse<QueryTest>(p[1]), p.Length > 2 ? p[2] : ""))], any);

    /// <summary>The numbers of the orders that are found.</summary>
    private static string Found(Calc c, string conditions, bool any = false) => string.Join(' ', c.Ed.Ask(c.Book.Tables[1], Q(conditions, any)).Select(r => Calc.Text(c.S.ValueAt(r, 5))));

    [Theory]
    [InlineData("", "1 2 3 4 5 6")]
    [InlineData("Összeg Greater 1000", "2 4")]
    [InlineData("Összeg AtLeast 1000", "1 2 4")]
    [InlineData("Összeg Less 800", "5 6")]
    [InlineData("Összeg AtMost 800", "3 5 6")]
    [InlineData("Összeg Equal 0", "6")]
    [InlineData("Összeg Equal 1 000", "1")]
    [InlineData("Összeg NotEqual 1000", "2 3 4 5 6")]
    [InlineData("Vevő Equal V-01", "1 3")]
    [InlineData("Vevő NotEqual v-01", "2 4 5 6")]
    [InlineData("Vevő Empty", "5")]
    [InlineData("Vevő Filled", "1 2 3 4 6")]
    [InlineData("Kelt Equal 2026.03.04", "1 5")]
    [InlineData("Kelt Less 2026.01.01", "3")]
    [InlineData("Kelt AtLeast 2026.03.05", "2 6")]
    [InlineData("Kelt Begins 2026.03", "1 2 5 6")]
    [InlineData("Kelt Contains 03. 04", "1 5")]
    [InlineData("Összeg Begins 12000", "4")]
    [InlineData("Kész Equal igen", "1 4 6")]
    [InlineData("Kész Equal", "2 5")]
    [InlineData("Kész Lacks igen", "2 3 5")]
    [InlineData("Kész Contains GE", "1 4 6")]
    // What stands in the other table.
    [InlineData("Vevő.Város Equal Pécs", "1 3 4")]
    [InlineData("Vevő.Város Empty", "5 6")]
    [InlineData("Vevő.Név Ends kft.", "2")]
    [InlineData("Vevő.Név Contains *", "6")]
    [InlineData("Vevő.Név Equal Senki* Sándor", "6")]
    [InlineData("Vevő.Név Equal *", "")]
    [InlineData("Vevő.Név Begins mint", "1 3")]
    // Several of them.
    [InlineData("Vevő.Város Equal Pécs & Összeg AtLeast 1000", "1 4")]
    [InlineData("Összeg Greater 100 & Összeg Less 2000 & Kész Filled", "1 3")]
    public void TheRightOnesAreFound(string conditions, string expected) => Assert.Equal(expected, Found(Shop(), conditions));

    [Fact]
    public void OneOfThemIsEnough() => Assert.Equal("2 3 5 6", Found(Shop(), "Összeg Less 1000 & Vevő Equal V-02", any: true));

    [Fact]
    public void TheAnswerIsATableOnANewSheet()
    {
        var c = Shop();
        c.Ed.SetStyle(c.S, [Calc.Range("H2:H8")], new StyleChange { Format = "#,##0\" Ft\"" });
        c.Ed.SetWidth(c.S, 6, 6, 33);
        var state = Calc.State(c.Book);
        var sheet = c.Ed.AddQuery(c.Book.Tables[1], Q("Összeg AtLeast 1000", fields: "Szám Vevő.Név Összeg Vevő.Kód Szám Vevő.Név"), "Lekérdezés", "Rendelések, ahol…");
        Assert.Equal(1, c.Book.Sheets.IndexOf(sheet));
        Assert.Equal("Lekérdezés", sheet.Name);
        Assert.Equal("Rendelések, ahol…", Calc.Text(sheet.ValueAt(0, 0)));
        var table = Assert.Single(c.Book.Tables, t => t.Sheet == sheet);
        Assert.Equal("A3:F6", A1.Range(table.Area));
        Assert.Equal(["Szám", "Név", "Összeg", "Kód", "Szám 2", "Név (Vevők)"], table.Columns);
        Assert.Equal("1|Minta Mária|1000|V-01;2|Próba Kft.|2500|V-02;4|Teszt Elek|12000|V-03", string.Join(';', Enumerable.Range(3, 3).Select(r => string.Join('|', Enumerable.Range(0, 4).Select(k => Calc.Text(sheet.ValueAt(r, k)))))));
        Assert.Equal("12 000 Ft", c.Ed.Shown(sheet, 5, 2).Replace((char)0xA0, ' '));
        // Nothing in it is a formula: it stays as it is when the orders change.
        c["H2"] = "7";
        Assert.Equal("1000", Calc.Text(sheet.ValueAt(3, 2)));
        // One step takes all of it back.
        c.Book.History.Undo();
        c.Book.History.Undo();
        Assert.Equal(state, Calc.State(c.Book));
        c.Book.History.Redo();
        var file = XlsxWriter.Write(c.Book);
        PreservationTests.AssertValid(file);
        XlsxWriter.Verify(c.Book, file);
        Assert.Equal(3, XlsxReader.Read(file, Hu).Tables.Count);
    }

    [Fact]
    public void WhatCannotBeAskedIsRefused()
    {
        var c = Shop();
        var (orders, position) = (c.Book.Tables[1], c.Book.History.Position);
        string Why(RecordQuery q) => Assert.Throws<EditRefusedException>(() => c.Ed.AddQuery(orders, q, "x", "y")).Key;
        Assert.Equal("refused.queryNone", Why(Q("Összeg Greater 999999")));
        Assert.Equal("refused.queryColumns", Why(Q("") with { Fields = [] }));
        Assert.Equal("refused.macroColumn", Why(Q("Nincs Equal 1")));
        Assert.Equal("refused.macroColumn", Why(Q("", fields: "Vevő.Nincs")));
        Assert.Equal("refused.queryLink", Why(Q("Szám.Név Equal 1")));
        Assert.Equal((position, 1), (c.Book.History.Position, c.Book.Sheets.Count));
        c.Ed.RemoveLink(c.Book.Relations.Links[0].Link);
        Assert.Equal("refused.queryLink", Why(Q("Vevő.Név Filled")));
    }

    [Fact]
    public void ItIsAStepOfAMacro()
    {
        var step = new QueryStep(Q("Vevő.Város Equal Pécs & Összeg Greater 5", any: true, fields: "Szám Vevő.Név"), "Lekérdezés", "Kinek?", "Lekérdezés 2");
        var again = Assert.IsType<QueryStep>(JsonSerializer.Deserialize<MacroStep>(JsonSerializer.Serialize<MacroStep>(step)));
        Assert.Equal(JsonSerializer.Serialize<MacroStep>(step), JsonSerializer.Serialize<MacroStep>(again));
        Assert.Equal((step.Query.IsAny, step.Query.Conditions[0], step.Query.Fields[1]), (again.Query.IsAny, again.Query.Conditions[0], again.Query.Fields[1]));
    }

    [Fact]
    public void RandomOnesAgreeWithWhatWasCountedByHand()
    {
        var random = new Random(61);
        var towns = new[] { "Pécs", "Győr", "Eger", "" };
        var people = Enumerable.Range(1, 30).Select(i => (Id: "K" + i, Town: towns[random.Next(4)])).ToList();
        var orders = Enumerable.Range(1, 400).Select(i => (Id: i, Who: random.Next(10) == 0 ? "" : "K" + random.Next(1, 34), Sum: random.Next(-50, 50))).ToList();
        var c = new Calc("hu-HU").Fill("A1", "Kód|Város/" + string.Join('/', people.Select(p => $"{p.Id}|{p.Town}"))).Fill("D1", "Szám|Ki|Mennyi/" + string.Join('/', orders.Select(o => $"{o.Id}|{o.Who}|{o.Sum}")));
        c.Ed.MakeTable(c.S, new Area(0, 0, 30, 1), true);
        c.Ed.MakeTable(c.S, new Area(0, 3, 400, 5), true);
        c.Ed.SetLink(c.Book.Tables[1], 1, c.Book.Tables[0], 0);
        string? TownOf(string who) => people.FirstOrDefault(p => p.Id == who).Town;
        for (var i = 0; i < 60; i++)
        {
            var (limit, town, any) = (random.Next(-50, 50), towns[random.Next(3)], random.Next(2) == 0);
            var (sum, place) = ((QueryTest)random.Next(6), random.Next(2) == 0 ? QueryTest.Equal : QueryTest.NotEqual);
            bool Sum(int x) => sum switch { QueryTest.Equal => x == limit, QueryTest.NotEqual => x != limit, QueryTest.Greater => x > limit, QueryTest.AtLeast => x >= limit, QueryTest.Less => x < limit, _ => x <= limit };
            bool Place(string who) => (TownOf(who) == town) == (place == QueryTest.Equal);
            var query = new RecordQuery([new("Szám")], [new(new("Mennyi"), sum, limit.ToString(Hu)), new(new("Város", "Ki"), place, town)], any);
            Assert.Equal(orders.Where(o => any ? Sum(o.Sum) || Place(o.Who) : Sum(o.Sum) && Place(o.Who)).Select(o => o.Id), c.Ed.Ask(c.Book.Tables[1], query));
        }
    }
}
