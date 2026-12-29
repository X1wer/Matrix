// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Common.Ooxml;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;
using Matrix.Sheets.Pivots;
using Xunit;
using static Matrix.Tests.PivotTests;

namespace Matrix.Tests;

/// <summary>What the user adds to a pivot table: groups put together by hand, calculated fields, totals of other kinds, and results one below the other.</summary>
public class PivotPartsTests
{
    // What was bought where; the third column is how many pieces, the last what was paid.
    internal const string List = "Nap|Bolt|Darab|Ár (Ft)/2026.01.05|Piac|2|10/2026.01.20|Kert|3|30/2026.02.10|Piac|5|20/2026.02.11|Gáz|1|40/2026.04.01|Sarki|2|60/2026.05.15|Gáz|4|50";

    internal static (Calc C, PivotTable Table) Start(PivotPlan? plan = null, string list = List)
    {
        var c = new Calc("hu-HU").Fill("A1", list);
        var table = c.Ed.AddPivot(c.Ed.PivotSourceOf(c.Ed.ListAt(c.S, Area.Of(1, 1))), plan ?? new PivotPlan { Rows = [new(1)], Values = [new(3)] }, "K").Table;
        return (c, table);
    }

    private static PivotTable Now(Calc c) => c.Book.Sheets.SelectMany(s => s.Pivots.All).Single();

    internal static string Seen(PivotTable t) => Picture(t.Sheet).Trim('\n');

    private static string Refused(Action act)
    {
        var e = Assert.Throws<EditRefusedException>(act);
        return e.Key + (e.Args.Length > 0 ? ": " + string.Join(", ", e.Args) : "");
    }

    /// <summary>The list never changes; the file is a sound one, and what is read from it is the same table; and one step takes everything back.</summary>
    private static PivotTable Done(Calc c, Func<PivotDone> act, string? expected)
    {
        var (state, list) = (Calc.State(c.Book), Picture(c.S));
        var steps = c.Book.History.Position;
        var table = act().Table;
        Assert.Equal(expected ?? Seen(table), Seen(table));
        Assert.Equal("", Reason(c.Ed, table));
        Assert.Equal(list, Picture(c.S));
        var after = Calc.State(c.Book);
        var (book, ed) = Open(Saved(c.Book));
        Assert.Equal("", Reason(ed, Only(book)));
        Assert.Equal(Picture(table.Sheet), Picture(Only(book).Sheet));
        // Read back it says the same, and refreshed or arranged as it is it stays the same.
        var (here, there) = (c.Ed.PlanOf(table, c.Ed.SourceOf(table))!, ed.PlanOf(Only(book), ed.SourceOf(Only(book)))!);
        Assert.Equal(PivotExcelTests.Said(here), PivotExcelTests.Said(there));
        ed.RefreshPivot(Only(book));
        Assert.Equal(Picture(table.Sheet), Picture(Only(book).Sheet));
        ed.ChangePivot(Only(book), there);
        Assert.Equal(Picture(table.Sheet), Picture(Only(book).Sheet));
        c.Book.History.Undo();
        Assert.Equal((steps, state), (c.Book.History.Position, Calc.State(c.Book)));
        c.Book.History.Redo();
        Assert.Equal(after, Calc.State(c.Book));
        return Now(c);
    }

    // ---- Groups ----

    [Fact]
    public void EntriesArePutTogetherUnderAName()
    {
        var (c, table) = Start();
        Assert.Equal(["Bolt"], c.Ed.PivotColumnsToGroup(table));
        var hand = c.Ed.PivotPartiesOf(table, "Bolt");
        Assert.Equal(("", "Bolt", 0, "Gáz|Kert|Piac|Sarki"), (hand.Name, hand.Column, hand.Groups.Count, string.Join('|', hand.Alone)));
        table = Done(c, () => c.Ed.GroupPivot(table, "Bolt", ["Kert", "Piac"], "Szabadtéri"),
            "Bolt csoportjai|Bolt|Összeg / Ár (Ft)\nGáz|Gáz|90\nGáz összesen||90\nSarki|Sarki|60\nSarki összesen||60\nSzabadtéri|Kert|30\n|Piac|30\nSzabadtéri összesen||60\nVégösszeg||210");
        hand = c.Ed.PivotPartiesOf(table, "Bolt");
        Assert.Equal(("Bolt csoportjai", "Szabadtéri: Kert, Piac", "Gáz|Sarki"), (hand.Name, string.Join(';', hand.Groups.Select(g => g.Name + ": " + string.Join(", ", g.Items))), string.Join('|', hand.Alone)));
        // A second group beside it; an entry goes over from one to the other.
        table = Done(c, () => c.Ed.GroupPivot(table, "Bolt", ["Gáz", "Sarki"], " Zárt "),
            "Bolt csoportjai|Bolt|Összeg / Ár (Ft)\nSzabadtéri|Kert|30\n|Piac|30\nSzabadtéri összesen||60\nZárt|Gáz|90\n|Sarki|60\nZárt összesen||150\nVégösszeg||210");
        // What is left of the first one is no group any more: Excel would forget one with a single entry.
        table = Done(c, () => c.Ed.GroupPivot(table, "Bolt", ["Piac"], "zárt"),
            "Bolt csoportjai|Bolt|Összeg / Ár (Ft)\nKert|Kert|30\nKert összesen||30\nZárt|Gáz|90\n|Piac|30\n|Sarki|60\nZárt összesen||180\nVégösszeg||210");
        table = Done(c, () => c.Ed.RenamePivotGroup(table, "Bolt", "Zárt", "Fedett"),
            "Bolt csoportjai|Bolt|Összeg / Ár (Ft)\nFedett|Gáz|90\n|Piac|30\n|Sarki|60\nFedett összesen||180\nKert|Kert|30\nKert összesen||30\nVégösszeg||210");
        // Name and entries at once: just these are in it from now on.
        table = Done(c, () => c.Ed.GroupPivot(table, "Bolt", ["Gáz", "Kert"], "Bent", null, "Fedett"),
            "Bolt csoportjai|Bolt|Összeg / Ár (Ft)\nBent|Gáz|90\n|Kert|30\nBent összesen||120\nPiac|Piac|30\nPiac összesen||30\nSarki|Sarki|60\nSarki összesen||60\nVégösszeg||210");
        c.Book.History.Undo();
        table = Now(c);
        // Only the groups; the entries are not lost.
        var source = c.Ed.SourceOf(table);
        var plan = c.Ed.PlanOf(table, source)!;
        table = Done(c, () => c.Ed.ChangePivot(table, plan with { Rows = [plan.Rows[0]] }), "Bolt csoportjai|Összeg / Ár (Ft)\nFedett|180\nKert|30\nVégösszeg|210");
        Assert.Equal("pivot.noItem: Szabadtéri", Refused(() => c.Ed.UngroupPivot(table, "Bolt", "Szabadtéri")));
        Assert.Equal("pivot.groupOfOne", Refused(() => c.Ed.GroupPivot(table, "Bolt", ["Kert"], "Kint")));
        Assert.Equal("pivot.groupOfOne", Refused(() => c.Ed.GroupPivot(table, "Bolt", ["Gáz"], "Fedett", null, "Fedett")));
        table = Done(c, () => c.Ed.UngroupPivot(table, "Bolt", null, ["Piac"]), "Bolt csoportjai|Összeg / Ár (Ft)\nFedett|150\nKert|30\nPiac|30\nVégösszeg|210");
        table = Done(c, () => c.Ed.UngroupPivot(table, "Bolt", null, ["Sarki"]), "Bolt|Összeg / Ár (Ft)\nGáz|90\nKert|30\nPiac|30\nSarki|60\nVégösszeg|210");
        c.Book.History.Undo();
        table = Now(c);
        // With the last group its field goes, and the entries stand in its place.
        table = Done(c, () => c.Ed.UngroupPivot(table, "Bolt", null), "Bolt|Összeg / Ár (Ft)\nGáz|90\nKert|30\nPiac|30\nSarki|60\nVégösszeg|210");
        Assert.DoesNotContain("discretePr", table.Cache!.ToString(), StringComparison.Ordinal);
        Assert.Equal(0, c.Ed.UngroupPivot(table, "Bolt", null).Grown);
    }

    [Fact]
    public void NamesOfGroupsAreTheirOwn()
    {
        var (c, table) = Start();
        table = c.Ed.GroupPivot(table, "Bolt", ["Kert", "Piac"], "Kint").Table;
        var state = Calc.State(c.Book);
        Assert.Equal("pivot.groupName", Refused(() => c.Ed.GroupPivot(table, "Bolt", ["Gáz"], "  ")));
        Assert.Equal("pivot.groupName", Refused(() => c.Ed.GroupPivot(table, "Bolt", ["Gáz"], new string('x', 201))));
        Assert.Equal("pivot.groupTaken: sarki", Refused(() => c.Ed.GroupPivot(table, "Bolt", ["Gáz"], "sarki")));
        Assert.Equal("pivot.groupTaken: Gáz", Refused(() => c.Ed.RenamePivotGroup(table, "Bolt", "Kint", "Gáz")));
        Assert.Equal("pivot.noItem: Nincs", Refused(() => c.Ed.GroupPivot(table, "Bolt", ["Gáz", "Nincs"], "Bent")));
        Assert.Equal("pivot.noItems", Refused(() => c.Ed.GroupPivot(table, "Bolt", [], "Bent")));
        Assert.Equal("pivot.noItem: Bent", Refused(() => c.Ed.RenamePivotGroup(table, "Bolt", "Bent", "Kint")));
        Assert.Equal("pivot.noHand: Más", Refused(() => c.Ed.GroupPivot(table, "Bolt", ["Gáz"], "Bent", "Más")));
        Assert.Equal("pivot.cannot.columnGone: Szín", Refused(() => c.Ed.GroupPivot(table, "Szín", ["Gáz"], "Bent")));
        Assert.Equal(state, Calc.State(c.Book));
        // A group may be called like one of its own entries, and the whole of another group goes over by its name.
        table = c.Ed.GroupPivot(table, "Bolt", ["Kint", "Gáz"], "Gáz").Table;
        Assert.Equal("Bolt csoportjai|Bolt|Összeg / Ár (Ft)\nGáz|Gáz|90\n|Kert|30\n|Piac|30\nGáz összesen||150\nSarki|Sarki|60\nSarki összesen||60\nVégösszeg||210", Seen(table));
        // Taken out, two would have the same name.
        Assert.Equal("pivot.groupTaken: Gáz", Refused(() => c.Ed.UngroupPivot(table, "Bolt", null, ["Gáz"])));
        Saved(c.Book);
    }

    /// <summary>Numbers and days are put together as well; what is put together by month is not.</summary>
    [Fact]
    public void NumbersAndDays()
    {
        var (c, table) = Start(new PivotPlan { Rows = [new(2)], Columns = [new(0, PivotUnit.Months)], Values = [new(3)] });
        Assert.Equal(["Darab"], c.Ed.PivotColumnsToGroup(table));
        Assert.Equal("pivot.unitsNotItems: Nap", Refused(() => c.Ed.GroupPivot(table, "Nap", ["január"], "Tél")));
        table = Done(c, () => c.Ed.GroupPivot(table, "Darab", ["1", "2"], "kevés"),
            "Összeg / Ár (Ft)||Év|Hónap\n||2026||||2026 összesen|Végösszeg\nDarab csoportjai|Darab|január|február|április|május\n3|3|30||||30|30\n3 összesen||30||||30|30\n4|4||||50|50|50\n4 összesen|||||50|50|50\n5|5||20|||20|20\n5 összesen|||20|||20|20\nkevés|1||40|||40|40\n|2|10||60||70|70\nkevés összesen||10|40|60||110|110\nVégösszeg||40|60|60|50|210|210");
        (c, table) = Start(new PivotPlan { Rows = [new(0)], Values = [new(3)] });
        table = Done(c, () => c.Ed.GroupPivot(table, "Nap", c.Ed.PivotPartiesOf(table, "Nap").Alone.Take(2).ToList(), "Az év eleje"), null);
        Assert.Contains("Az év eleje|46027|10\n|46042|30\nAz év eleje összesen||40\n", Seen(table), StringComparison.Ordinal);
        // A column by month and by hand cannot be had together.
        var plan = c.Ed.PlanOf(table, c.Ed.SourceOf(table))!;
        Assert.Equal("pivot.handAndUnit: Nap", Refused(() => c.Ed.ChangePivot(table, plan with { Rows = [new(0, PivotUnit.Months)] })));
    }

    /// <summary>The list goes on: new entries stand alone, those that have gone leave their group, and it comes back with them.</summary>
    [Fact]
    public void GroupsFollowTheList()
    {
        var (c, table) = Start();
        table = c.Ed.GroupPivot(table, "Bolt", ["Kert", "Piac"], "Kint").Table;
        c["B3"] = "Tó";
        c["A8"] = "2026.06.01";
        c["B8"] = "Piac";
        c["D8"] = "5";
        Assert.True(c.Ed.IsPivotOld(table));
        table = Done(c, () => c.Ed.RefreshPivot(table), "Bolt csoportjai|Bolt|Összeg / Ár (Ft)\nGáz|Gáz|90\nGáz összesen||90\nKint|Piac|35\nKint összesen||35\nSarki|Sarki|60\nSarki összesen||60\nTó|Tó|30\nTó összesen||30\nVégösszeg||215");
        Assert.Equal("Kint: Piac", string.Join(';', c.Ed.PivotPartiesOf(table, "Bolt").Groups.Select(g => g.Name + ": " + string.Join(", ", g.Items))));
        c["B2"] = "Kert";
        table = c.Ed.GroupPivot(table, "Bolt", ["Tó"], "Kint").Table;
        Assert.Contains("Kint|Kert|10\n|Piac|25\n|Tó|30\nKint összesen||65\n", Seen(table), StringComparison.Ordinal);
        Saved(c.Book);
        // The column gone from the list: nothing is lost, and it is said.
        c["B1"] = "Hely";
        Assert.Equal("pivot.cannot.columnGone: Bolt", Refused(() => c.Ed.RefreshPivot(table)));
        Assert.Null(c.Ed.PlanOf(table, c.Ed.SourceOf(table), out var why));
        Assert.Equal("pivot.cannot.columnGone", why!.Key);
    }

    [Fact]
    public void WhatIsSelectedIsKnown()
    {
        var (c, table) = Start(new PivotPlan { Rows = [new(1)], Columns = [new(2)], Values = [new(3)] });
        // A3 is the first of the table: the shops stand from A5 on.
        Assert.Equal("A3:G9", A1.Range(table.Body));
        Assert.Equal(("Bolt", "Gáz|Kert"), c.Ed.PivotItemsAt(table, [Calc.Range("A5:B6")]) is var (column, items) ? (column, string.Join('|', items)) : default);
        Assert.Equal("Gáz|Piac", string.Join('|', c.Ed.PivotItemsAt(table, [Calc.Range("A5"), Calc.Range("A7")])!.Value.Items));
        Assert.Equal(("Darab", "1|2"), c.Ed.PivotItemsAt(table, [Calc.Range("B4:C4")]) is var (across, numbers) ? (across, string.Join('|', numbers)) : default);
        Assert.Null(c.Ed.PivotItemsAt(table, [Calc.Range("A4:C6")]));
        Assert.Null(c.Ed.PivotItemsAt(table, [Calc.Range("B5:C6")]));
        Assert.Null(c.Ed.PivotItemsAt(table, [Calc.Range("A9")]));
        Assert.Null(c.Ed.PivotItemsAt(table, [Calc.Range("J20")]));
        table = c.Ed.GroupPivot(table, "Bolt", ["Gáz", "Kert"], "Kint").Table;
        Assert.Equal("Bolt|Kint", c.Ed.PivotItemsAt(table, [Calc.Range("A5")]) is var (of, groups) ? of + "|" + string.Join('|', groups) : "");
    }

    /// <summary>Items left out, a filter above the table, the largest first and only some of them: with groups as with any column.</summary>
    [Fact]
    public void GroupsAreArrangedLikeColumns()
    {
        var (c, table) = Start();
        table = c.Ed.GroupPivot(table, "Bolt", ["Kert", "Piac"], "Kint").Table;
        var by = new PivotBy(1) { Hand = "Bolt csoportjai" };
        var plan = c.Ed.PlanOf(table, c.Ed.SourceOf(table))!;
        Assert.Equal([by, new PivotBy(1)], plan.Rows);
        table = Done(c, () => c.Ed.ChangePivot(table, plan with { Rows = [by], LargestFirst = true }), "Bolt csoportjai|Összeg / Ár (Ft)\nGáz|90\nSarki|60\nKint|60\nVégösszeg|210");
        table = Done(c, () => c.Ed.ChangePivot(table, plan with { Rows = [by], Top = new PivotTop(1) }), "Bolt csoportjai|Összeg / Ár (Ft)\nGáz|90\nVégösszeg|90");
        table = Done(c, () => c.Ed.ChangePivot(table, plan with { Rows = [by], Hidden = new Dictionary<PivotBy, IReadOnlySet<string>> { [by] = new HashSet<string> { "Gáz" } } }), "Bolt csoportjai|Összeg / Ár (Ft)\nKint|60\nSarki|60\nVégösszeg|120");
        Assert.Equal("Gáz:True|Kint:False|Sarki:False", string.Join('|', c.Ed.ChoicesOf(table, "Bolt", by)!.Select(x => x.Name + ":" + x.Hidden)));
        // With another name it is still left out.
        table = c.Ed.GroupPivot(table, "Bolt", ["Gáz", "Sarki"], "Benzin").Table;
        table = c.Ed.ChangePivot(table, plan with { Rows = [by], Hidden = new Dictionary<PivotBy, IReadOnlySet<string>> { [by] = new HashSet<string> { "Benzin" } } }).Table;
        table = Done(c, () => c.Ed.RenamePivotGroup(table, "Bolt", "Benzin", "Kút"), "Bolt csoportjai|Összeg / Ár (Ft)\nKint|60\nVégösszeg|60");
        table = Done(c, () => c.Ed.ChangePivot(table, new PivotPlan { Rows = [new(2)], Filters = [by], Hidden = new Dictionary<PivotBy, IReadOnlySet<string>> { [by] = new HashSet<string> { "Kút" } }, Values = [new(3)] }), "Bolt csoportjai|Kint\n\nDarab|Összeg / Ár (Ft)\n2|10\n3|30\n5|20\nVégösszeg|60");
        // Not shown at all it is not lost either.
        table = Done(c, () => c.Ed.ChangePivot(table, new PivotPlan { Rows = [new(2)], Values = [new(3)] }), "Darab|Összeg / Ár (Ft)\n1|40\n2|70\n3|30\n4|50\n5|20\nVégösszeg|210");
        Assert.Equal(2, c.Ed.PivotPartiesOf(table, "Bolt").Groups.Count);
        table = Done(c, () => c.Ed.ChangePivot(table, new PivotPlan { Rows = [by], Values = [new(3)] }), "Bolt csoportjai|Összeg / Ár (Ft)\nKint|60\nKút|150\nVégösszeg|210");
        Assert.Equal("pivot.noHand: Más", Refused(() => c.Ed.ChangePivot(table, new PivotPlan { Rows = [by with { Hand = "Más" }], Values = [new(3)] })));
        Assert.Equal("pivot.twice: Bolt", Refused(() => c.Ed.ChangePivot(table, new PivotPlan { Rows = [by], Columns = [by], Values = [new(3)] })));
    }

    // ---- Calculated fields ----

    private static string Formula(PivotTable t) => string.Join(';', OoxmlPackage.Read(Saved(t.Sheet.Book)).Xml("xl/pivotCache/pivotCacheDefinition1.xml")!.Descendants().Select(e => (string?)e.Attribute("formula")).Where(f => f is not null));

    [Fact]
    public void AFieldIsCalculatedFromOthers()
    {
        var (c, table) = Start();
        var desk = c.Ed.PivotDeskOf(table, null);
        Assert.Equal(["Darab", "Ár (Ft)"], desk.Numbers);
        var (formula, total) = desk.Try("=Ár (Ft)/Darab");
        Assert.Equal(("'Ár (Ft)'/Darab", 210.0 / 17), (formula, total.Number));
        // The total is worked out from the totals, not added up.
        table = Done(c, () => c.Ed.SetPivotField(table, null, "Darabár", formula), "Bolt|Összeg / Ár (Ft)|Darabár (számított)\nGáz|90|18\nKert|30|10\nPiac|30|4.28571428571\nSarki|60|30\nVégösszeg|210|12.3529411765");
        Assert.Equal("'Ár (Ft)'/Darab", Formula(table));
        Assert.Equal("#,##0.00", c.Book.Styles[table.Sheet.StyleAt(table.Body.Row2, 2)].Format);
        Assert.Equal([new PivotOwnField("Darabár", "'Ár (Ft)'/Darab", true)], c.Ed.PivotOwnFields(table));
        // One that stands on another; then the first one gets another formula and another name, and all follow.
        table = Done(c, () => c.Ed.SetPivotField(table, null, "Áfával", c.Ed.PivotDeskOf(table, null).Try("Darabár * 1,27").Formula),
            "Bolt|Összeg / Ár (Ft)|Darabár (számított)|Áfával (számított)\nGáz|90|18|22.86\nKert|30|10|12.7\nPiac|30|4.28571428571|5.44285714286\nSarki|60|30|38.1\nVégösszeg|210|12.3529411765|15.6882352941");
        Assert.Equal("pivot.formula.circle", Refused(() => c.Ed.SetPivotField(table, "Darabár", "Darabár", "'Áfával'+1")));
        Assert.Equal("pivot.formula.noField: Áfával", Refused(() => c.Ed.PivotDeskOf(table, "Darabár").Try("Áfával+1")));
        Assert.Equal(["Darab", "Ár (Ft)"], c.Ed.PivotDeskOf(table, "Darabár").Numbers);
        table = Done(c, () => c.Ed.SetPivotField(table, "Darabár", "Egységár", "'Ár (Ft)'"), "Bolt|Összeg / Ár (Ft)|Egységár (számított)|Áfával (számított)\nGáz|90|90|114.3\nKert|30|30|38.1\nPiac|30|30|38.1\nSarki|60|60|76.2\nVégösszeg|210|210|266.7");
        Assert.Equal("'Ár (Ft)';'Egységár'*1.27", Formula(table));
        Assert.Equal("Egységár*1,27", c.Ed.PivotOwnFields(table)[1].Formula);
        Assert.Equal("pivot.fieldUsed: Egységár, Áfával", Refused(() => c.Ed.RemovePivotField(table, "Egységár")));
        table = Done(c, () => c.Ed.RemovePivotField(table, "Áfával"), "Bolt|Összeg / Ár (Ft)|Egységár (számított)\nGáz|90|90\nKert|30|30\nPiac|30|30\nSarki|60|60\nVégösszeg|210|210");
        // Not shown it stays among the fields.
        var plan = c.Ed.PlanOf(table, c.Ed.SourceOf(table))!;
        table = c.Ed.ChangePivot(table, plan with { Values = [plan.Values[0]] }).Table;
        Assert.Equal([new PivotOwnField("Egységár", "'Ár (Ft)'", false)], c.Ed.PivotOwnFields(table));
        table = c.Ed.ChangePivot(table, plan with { Values = [new(-1) { Own = "egységár" }] }).Table;
        Assert.Equal("pivot.fieldOnly: Egységár", Refused(() => c.Ed.RemovePivotField(table, "Egységár")));
        Assert.Equal("pivot.noField: Más", Refused(() => c.Ed.RemovePivotField(table, "Más")));
        Saved(c.Book);
    }

    [Theory]
    [InlineData("Ár (Ft) - Darab*2", "'Ár (Ft)'-Darab*2", 176.0)]
    [InlineData("='Ár (Ft)'*27%", "'Ár (Ft)'*27%", 56.7)]
    [InlineData("HA(Darab>10;Ár (Ft)*0,9;Ár (Ft))", "IF(Darab>10,'Ár (Ft)'*0.9,'Ár (Ft)')", 189.0)]
    [InlineData("ha(ÉS(darab>10; ár (ft)>1000);1;0)", "IF(AND(Darab>10,'Ár (Ft)'>1000),1,0)", 0.0)]
    [InlineData("KEREKÍTÉS(Ár (Ft)/Darab;1)", "ROUND('Ár (Ft)'/Darab,1)", 12.4)]
    [InlineData("MAX(Darab;100)", "MAX(Darab,100)", 100.0)]
    [InlineData("HAHIBA(Ár (Ft)/(Darab-17);-1)", "IFERROR('Ár (Ft)'/(Darab-17),-1)", -1.0)]
    [InlineData("1000", "1000", 1000.0)]
    [InlineData("(Darab+1)^2", "(Darab+1)^2", 324.0)]
    [InlineData("HAELSŐIGAZ(Darab>1;5;IGAZ;6)", "_xlfn.IFS(Darab>1,5,TRUE,6)", 5.0)]
    public void FormulasAreTypedAsInACell(string typed, string file, double total)
    {
        var (c, table) = Start();
        var desk = c.Ed.PivotDeskOf(table, null);
        var (formula, result) = desk.Try(typed);
        Assert.Equal((file, total), (formula, Math.Round(result.Number, 9)));
        // Shown again it can be read again.
        Assert.Equal(file, desk.Try(desk.Shown(file)).Formula);
        table = c.Ed.SetPivotField(table, null, "Mező", formula).Table;
        Assert.Equal(total, Math.Round(table.Sheet.ValueAt(table.Body.Row2, 2).Number, 9));
        Assert.Equal(file, Formula(table));
    }

    [Theory]
    [InlineData("", "pivot.formula.none")]
    [InlineData("=", "pivot.formula.none")]
    [InlineData("Ár*2", "pivot.formula.noField: Ár")]
    [InlineData("Darabka*2", "pivot.formula.noField: Darabka")]
    [InlineData("'Más'*2", "pivot.formula.noField: Más")]
    [InlineData("Darab*1.5", "pivot.formula.point")]
    [InlineData("Darab*", "pivot.formula.wrong")]
    [InlineData("Darab Darab", "pivot.formula.wrong")]
    [InlineData("'Darab", "pivot.formula.wrong")]
    [InlineData("\"x", "pivot.formula.wrong")]
    [InlineData("A1+1", "pivot.formula.noField: A1")]
    [InlineData("SZUM(A1:A3)", "pivot.formula.noField: A1")]
    [InlineData("MA()", "pivot.formula.function: MA")]
    [InlineData("VÉL()*Darab", "pivot.formula.function: VÉL")]
    [InlineData("SZUMHA(Darab;1)", "pivot.formula.function: SZUMHA")]
    [InlineData("INDIREKT(\"A1\")", "pivot.formula.function: INDIREKT")]
    [InlineData("SORSZÁMLISTA(Darab)", "pivot.formula.function: SORSZÁMLISTA")]
    [InlineData("HA(Darab)", "pivot.formula.wrong")]
    [InlineData("NINCSILYEN(Darab)", "pivot.formula.wrong")]
    [InlineData("{1;2}", "pivot.formula.wrong")]
    [InlineData("LAMBDA(x;x)(1)", "pivot.formula.noField: x")]
    [InlineData("pivot_0x", "pivot.formula.wrong")]
    public void WhatCannotBeWorkedOutIsTold(string typed, string reason)
    {
        var (c, table) = Start();
        var state = Calc.State(c.Book);
        Assert.Equal(reason, Refused(() => c.Ed.PivotDeskOf(table, null).Try(typed)));
        Assert.Equal(state, Calc.State(c.Book));
    }

    [Fact]
    public void NamesOfFieldsAreTheirOwn()
    {
        var (c, table) = Start();
        Assert.Equal("pivot.fieldName", Refused(() => c.Ed.SetPivotField(table, null, " ", "1")));
        Assert.Equal("pivot.fieldTaken: darab", Refused(() => c.Ed.SetPivotField(table, null, "darab", "1")));
        foreach (var text in new[] { "NOW()", "A1", "SUM(Data!A1:A3)", "Nobody+1", "INDIRECT(\"A1\")", "WEBSERVICE(\"http://x\")" })
        {
            Assert.Equal("pivot.formula.wrong", Refused(() => c.Ed.SetPivotField(table, null, "Mező", text)));
        }
        // Names that look like something else.
        foreach (var name in new[] { "A1", "2026", "Ár/db", "it's", "[x]", "TRUE", "MAX", "Nyereség (%)", "a\"b", "R1C1", "É", "x!y", "-", "a b" })
        {
            table = c.Ed.SetPivotField(table, null, name, "Darab").Table;
            Assert.Equal("", Reason(c.Ed, table));
            var on = c.Ed.PivotDeskOf(table, null).Try("'" + name.Replace("'", "''") + "'*2").Formula;
            table = c.Ed.SetPivotField(table, null, "Kétszer " + name, on).Table;
            Assert.Equal(34, table.Sheet.ValueAt(table.Body.Row2, table.Body.Col2).Number);
        }
        var (book, ed) = Open(Saved(c.Book));
        Assert.Equal("", Reason(ed, Only(book)));
        Assert.Equal(c.Ed.PivotOwnFields(table), ed.PivotOwnFields(Only(book)));
        // A column of the list that gets the name of a field: then it can no longer be told which one is meant.
        c["C1"] = "É";
        Assert.StartsWith("pivot.cannot", Refused(() => c.Ed.RefreshPivot(table)), StringComparison.Ordinal);
    }

    // ---- Totals ----

    private static Dictionary<PivotBy, IReadOnlyList<PivotFunction>> Totals(PivotBy by, params PivotFunction[] kinds) => new() { [by] = kinds };

    [Fact]
    public void TotalsOfOtherKinds()
    {
        var plan = new PivotPlan { Rows = [new(1), new(2)], Values = [new(3)] };
        var (c, table) = Start(plan);
        table = Done(c, () => c.Ed.ChangePivot(table, plan with { Totals = Totals(new(1), PivotFunction.Average, PivotFunction.Sum) }),
            "Bolt|Darab|Összeg / Ár (Ft)\nGáz|1|40\n|4|50\nGáz Összeg||90\nGáz Átlag||45\nKert|3|30\nKert Összeg||30\nKert Átlag||30\nPiac|2|10\n|5|20\nPiac Összeg||30\nPiac Átlag||15\nSarki|2|60\nSarki Összeg||60\nSarki Átlag||60\nVégösszeg||210");
        Assert.Contains("sumSubtotal=\"1\"", table.Xml.ToString(), StringComparison.Ordinal);
        table = Done(c, () => c.Ed.ChangePivot(table, plan with { Totals = Totals(new(1)) }), "Bolt|Darab|Összeg / Ár (Ft)\nGáz|1|40\n|4|50\nKert|3|30\nPiac|2|10\n|5|20\nSarki|2|60\nVégösszeg||210");
        // A plan that says nothing of them leaves them as they are.
        table = c.Ed.ChangePivot(table, plan with { LargestFirst = true }).Table;
        Assert.DoesNotContain("összesen", Seen(table), StringComparison.Ordinal);
        table = Done(c, () => c.Ed.ChangePivot(table, plan with { Totals = Totals(new(9)) }), "Bolt|Darab|Összeg / Ár (Ft)\nGáz|1|40\n|4|50\nGáz összesen||90\nKert|3|30\nKert összesen||30\nPiac|2|10\n|5|20\nPiac összesen||30\nSarki|2|60\nSarki összesen||60\nVégösszeg||210");
        Assert.DoesNotContain("Subtotal=\"1\"", table.Xml.ToString(), StringComparison.Ordinal);
        // Beside a calculated field Excel leaves half of them empty.
        table = c.Ed.SetPivotField(table, null, "Darabár", "'Ár (Ft)'/Darab").Table;
        var with = c.Ed.PlanOf(table, c.Ed.SourceOf(table))!;
        Assert.Equal("pivot.totalsAndFields", Refused(() => c.Ed.ChangePivot(table, with with { Totals = Totals(new(1), PivotFunction.Max) })));
        // A new table has them from the start.
        (c, table) = Start(plan with { Totals = Totals(new(1), PivotFunction.Count) });
        Assert.StartsWith("Bolt|Darab|Összeg / Ár (Ft)\nGáz|1|40\n|4|50\nGáz Mennyiség||2\n", Seen(table), StringComparison.Ordinal);
        Saved(c.Book);
    }

    [Fact]
    public void ResultsOneBelowTheOther()
    {
        var plan = new PivotPlan { Rows = [new(1)], Values = [new(3), new(2)] };
        var (c, table) = Start(plan);
        table = Done(c, () => c.Ed.ChangePivot(table, plan with { ValuesDown = true }), "Bolt|Értékek\nGáz|Összeg / Ár (Ft)|90\n|Összeg / Darab|5\nKert|Összeg / Ár (Ft)|30\n|Összeg / Darab|3\nPiac|Összeg / Ár (Ft)|30\n|Összeg / Darab|7\nSarki|Összeg / Ár (Ft)|60\n|Összeg / Darab|2\nÖsszesen Összeg / Ár (Ft)||210\nÖsszesen Összeg / Darab||17");
        Assert.Contains("dataOnRows=\"1\"", table.Xml.ToString(), StringComparison.Ordinal);
        table = Done(c, () => c.Ed.ChangePivot(table, plan), "Bolt|Összeg / Ár (Ft)|Összeg / Darab\nGáz|90|5\nKert|30|3\nPiac|30|7\nSarki|60|2\nVégösszeg|210|17");
        Assert.DoesNotContain("dataOnRows", table.Xml.ToString(), StringComparison.Ordinal);
        // With one result only the names are nowhere.
        table = c.Ed.ChangePivot(table, new PivotPlan { Rows = [new(1)], Values = [new(3)], ValuesDown = true }).Table;
        Assert.StartsWith("Bolt|Összeg / Ár (Ft)\n", Seen(table), StringComparison.Ordinal);
        Saved(c.Book);
    }

    [Fact]
    public void MonthsWithAndWithoutTheirYears()
    {
        var list = "Nap|Mi|Ár/2025.01.05|a|10/2026.01.20|b|30/2026.02.10|a|20/2025.05.11|b|40";
        var (c, table) = Start(new PivotPlan { Rows = [new(0, PivotUnit.Months) { Alone = true }], Values = [new(2)] }, list);
        Assert.Equal("Hónap|Összeg / Ár\njanuár|40\nfebruár|20\nmájus|40\nVégösszeg|100", Seen(table));
        Assert.Equal([new PivotBy(0, PivotUnit.Months) { Alone = true }], c.Ed.PlanOf(table, c.Ed.SourceOf(table))!.Rows);
        // As Excel does it by itself: years, quarters and months one within the other.
        PivotBy[] all = [new(0, PivotUnit.Quarters), new(0, PivotUnit.Months) { Alone = true }];
        table = Done(c, () => c.Ed.ChangePivot(table, new PivotPlan { Rows = all, Values = [new(2)] }), null);
        Assert.StartsWith("Év|Negyedév|Hónap|Összeg / Ár\n2025|1. negyedév|január|10\n|1. negyedév összesen||10\n|2. negyedév|május|40\n", Seen(table), StringComparison.Ordinal);
        Assert.Equal(all, c.Ed.PlanOf(table, c.Ed.SourceOf(table))!.Rows);
        // Years down and months across.
        table = Done(c, () => c.Ed.ChangePivot(table, new PivotPlan { Rows = [new(0, PivotUnit.Years)], Columns = [new(0, PivotUnit.Months) { Alone = true }], Values = [new(2)] }), "Összeg / Ár|Hónap\nÉv|január|február|május|Végösszeg\n2025|10||40|50\n2026|30|20||50\nVégösszeg|40|20|40|100");
        Assert.Equal("pivot.twice: Nap", Refused(() => c.Ed.ChangePivot(table, new PivotPlan { Rows = [new(0, PivotUnit.Months)], Columns = [new(0, PivotUnit.Months) { Alone = true }], Values = [new(2)] })));
        // The days themselves beside their months.
        table = Done(c, () => c.Ed.ChangePivot(table, new PivotPlan { Rows = [new(0, PivotUnit.Months) { Alone = true }, new(0)], Values = [new(2)] }), "Hónap|Nap|Összeg / Ár\njanuár|45662|10\n|46042|30\njanuár összesen||40\nfebruár|46063|20\nfebruár összesen||20\nmájus|45788|40\nmájus összesen||40\nVégösszeg||100");
    }

    // ---- What goes along ----

    private static (Calc C, Func<PivotTable> One, Func<PivotTable> Two) Linked(PivotPlan first, PivotPlan second, string slicer, Action<Calc, PivotTable>? before = null)
    {
        var (c, table) = Start(first);
        before?.Invoke(c, table);
        c.Ed.AddPivot(c.Ed.PivotSourceOf(c.Ed.ListAt(c.S, Area.Of(1, 1))), second, "M");
        PivotTable One() => c.Book.FindSheet("K")!.Pivots.All.Single();
        PivotTable Two() => c.Book.FindSheet("M")!.Pivots.All.Single();
        c.Ed.AddSlicer(One(), slicer, false, new DrawingPlace(new CellPos(2, 7), default, new CellPos(12, 10), default, (300, 40), (150, 200)));
        c.Ed.ConnectSlicer(c.Book.Slicers.All.Single(), [One(), Two()]);
        return (c, One, Two);
    }

    private static readonly PivotBy Hand = new(1) { Hand = "Bolt csoportjai" };

    private static IReadOnlySet<string> Names(params string[] names) => names.ToHashSet();

    [Fact]
    public void AnotherTableGoesOnShowingTheGroupItShowed()
    {
        var (c, one, two) = Linked(new PivotPlan { Rows = [new(1)], Values = [new(3)] }, new PivotPlan { Rows = [new(2)], Values = [new(3)] }, "Nap");
        c.Ed.GroupPivot(one(), "Bolt", ["Kert", "Piac"], "Kint");
        c.Ed.ChangePivot(two(), new PivotPlan { Rows = [new(2)], Filters = [Hand], Values = [new(3)], Hidden = new Dictionary<PivotBy, IReadOnlySet<string>> { [Hand] = Names("Gáz", "Sarki") } });
        var before = Seen(two());
        Assert.Contains("Bolt csoportjai|Kint", before, StringComparison.Ordinal);
        // By its new name it stands at another place among the groups.
        c.Ed.RenamePivotGroup(one(), "Bolt", "Kint", "Alfa");
        Assert.Equal(before.Replace("Kint", "Alfa", StringComparison.Ordinal), Seen(two()));
        c.Ed.GroupPivot(one(), "Bolt", ["Gáz", "Sarki"], "Bent");
        Assert.Equal(before.Replace("Kint", "Alfa", StringComparison.Ordinal), Seen(two()));
        // What it is filtered by cannot vanish, and neither can the field.
        Assert.Equal("pivot.cannot.filterGone: Bolt csoportjai", Refused(() => c.Ed.UngroupPivot(one(), "Bolt", "Alfa")));
        Assert.Equal("pivot.fieldUsedIn: Bolt csoportjai, M", Refused(() => c.Ed.UngroupPivot(one(), "Bolt", null)));
    }

    [Fact]
    public void WhatIsHeldAgainstAGroupStaysSo()
    {
        var (c, table) = Start(new PivotPlan { Rows = [new(1)], Values = [new(3)] });
        table = c.Ed.GroupPivot(table, "Bolt", ["Kert", "Piac"], "Kint").Table;
        table = c.Ed.ChangePivot(table, new PivotPlan { Rows = [Hand], Values = [new(3), new(3, PivotFunction.Sum, PivotShow.PercentOf) { Base = new PivotBase(Hand, "Kint") }] }).Table;
        Assert.Contains("Gáz|90|1.5\nKint|60|1\nSarki|60|1", Seen(table), StringComparison.Ordinal);
        var rows = Seen(table).Split('\n')[1..].Order().ToList();
        table = Done(c, () => c.Ed.RenamePivotGroup(table, "Bolt", "Kint", "Alfa"), null);
        Assert.Equal([.. rows.Select(r => r.Replace("Kint", "Alfa", StringComparison.Ordinal)).Order()], Seen(table).Split('\n')[1..].Order());
        Assert.Equal("pivot.baseGone: Alfa", Refused(() => c.Ed.UngroupPivot(table, "Bolt", "Alfa")));
        Assert.Equal("pivot.baseGone: Alfa", Refused(() => c.Ed.UngroupPivot(table, "Bolt", null)));
    }

    [Fact]
    public void WhatASlicerLeavesOutStaysOut()
    {
        var (c, table) = Start();
        table = c.Ed.GroupPivot(table, "Bolt", ["Kert", "Piac"], "Kint").Table;
        table = c.Ed.ChangePivot(table, new PivotPlan { Rows = [new(2)], Values = [new(3)] }).Table;
        c.Ed.AddSlicer(table, "Bolt csoportjai", false, new DrawingPlace(new CellPos(2, 7), default, new CellPos(12, 10), default, (300, 40), (150, 200)));
        c.Ed.Slice(c.Book.Slicers.All.Single(), ["Kint"]);
        const string Seen1 = "Darab|Összeg / Ár (Ft)\n2|10\n3|30\n5|20\nVégösszeg|60";
        Assert.Equal(Seen1, Seen(Now(c)));
        table = Done(c, () => c.Ed.ChangePivot(Now(c), new PivotPlan { Rows = [new(2)], Values = [new(3), new(3, PivotFunction.Count)] }), "Darab|Összeg / Ár (Ft)|Darab / Ár (Ft)\n2|10|1\n3|30|1\n5|20|1\nVégösszeg|60|3");
        // Shown and taken out again.
        table = Done(c, () => c.Ed.ChangePivot(table, new PivotPlan { Rows = [Hand], Values = [new(3)] }), "Bolt csoportjai|Összeg / Ár (Ft)\nKint|60\nVégösszeg|60");
        table = Done(c, () => c.Ed.ChangePivot(table, new PivotPlan { Rows = [new(2)], Values = [new(3)] }), Seen1);
        Assert.Equal("pivot.fieldSliced: Bolt csoportjai", Refused(() => c.Ed.UngroupPivot(table, "Bolt", null)));
        table = Done(c, () => c.Ed.RenamePivotGroup(table, "Bolt", "Kint", "Alfa"), Seen1);
        Assert.Equal("Alfa", string.Join('|', c.Ed.SliceItems(c.Book.Slicers.All.Single().Cache).Where(i => i.IsOn).Select(i => i.Name)));
    }

    [Fact]
    public void ATableThatOnlySharesTheDataIsNotForgotten()
    {
        // Two tables hang on a slicer; the third only has the same copy of the data.
        var (c, one, _) = Linked(new PivotPlan { Rows = [new(1)], Values = [new(3)] }, new PivotPlan { Rows = [new(2)], Values = [new(3)] }, "Bolt");
        c.Ed.AddPivot(c.Ed.PivotSourceOf(c.Ed.ListAt(c.S, Area.Of(1, 1))), new PivotPlan { Rows = [new(1)], Values = [new(3)] }, "H");
        PivotTable Three() => c.Book.FindSheet("H")!.Pivots.All.Single();
        c.Ed.ConnectSlicer(c.Book.Slicers.All.Single(), [one(), c.Book.FindSheet("M")!.Pivots.All.Single(), Three()]);
        c.Ed.SetPivotField(one(), null, "Dupla", "Darab*2");
        c.Ed.ChangePivot(Three(), new PivotPlan { Rows = [new(1)], Values = [new(3), new(-1) { Own = "Dupla" }] });
        c.Ed.ConnectSlicer(c.Book.Slicers.All.Single(), [one(), c.Book.FindSheet("M")!.Pivots.All.Single()]);
        Assert.Equal(one().CachePart, Three().CachePart);
        Assert.Equal("pivot.fieldUsedIn: Dupla, H", Refused(() => c.Ed.RemovePivotField(one(), "Dupla")));
    }

    [Fact]
    public void DaysAreNotPutTogetherByHandWhileAnotherTableHasTheirMonths()
    {
        var (c, one, two) = Linked(new PivotPlan { Rows = [new(0)], Values = [new(3)] }, new PivotPlan { Rows = [new(1)], Values = [new(3)] }, "Bolt");
        c.Ed.ChangePivot(two(), new PivotPlan { Rows = [new(0, PivotUnit.Months)], Values = [new(3)] });
        var days = c.Ed.PivotPartiesOf(one(), "Nap").Alone;
        Assert.Equal("pivot.unitsElsewhere: Nap", Refused(() => c.Ed.GroupPivot(one(), "Nap", [days[0], days[1]], "Eleje")));
        c.Ed.ChangePivot(two(), new PivotPlan { Rows = [new(1)], Values = [new(3)] });
        c.Ed.GroupPivot(one(), "Nap", [days[0], days[1]], "Eleje");
        Assert.Equal("pivot.handAndUnit: Nap", Refused(() => c.Ed.ChangePivot(two(), new PivotPlan { Rows = [new(0, PivotUnit.Months)], Values = [new(3)] })));
    }

    [Fact]
    public void NoTwoFieldsAreCalledTheSame()
    {
        var (c, table) = Start(new PivotPlan { Rows = [new(0, PivotUnit.Months) { Alone = true }], Values = [new(3)] }, "Nap|Határidő|Darab|Ár/2026.01.05|2026.02.05|2|10/2026.01.20|2026.03.20|3|30/2026.02.10|2026.02.10|5|20");
        var months = new PivotBy(0, PivotUnit.Months) { Alone = true };
        table = Done(c, () => c.Ed.ChangePivot(table, new PivotPlan { Rows = [months, months with { Column = 1 }], Values = [new(3)] }), null);
        Assert.Equal(2, Seen(table).Split('\n')[0].Split('|').Take(2).Distinct(StringComparer.CurrentCultureIgnoreCase).Count());
        // The list gets a column that is called like a field of the table.
        var name = Seen(table).Split('|')[0];
        c.Ed.SetInput(c.S, 0, 2, name);
        table = Done(c, () => c.Ed.ChangePivot(table, new PivotPlan { Rows = [months], Values = [new(3)] }), null);
        Assert.NotEqual(name, Seen(table).Split('|')[0], StringComparer.CurrentCultureIgnoreCase);
    }

    [Fact]
    public void AValueKeepsItsNameWhenTheMonthsOfItsColumnAreGone()
    {
        var (c, _) = Start(new PivotPlan { Rows = [new(0, PivotUnit.Months) { Alone = true }], Values = [new(0, PivotFunction.Count)] });
        var usual = Seen(Now(c)).Split('\n')[0].Split('|')[1];
        var (book, ed) = Open(Changed(Saved(c.Book), "", usual, "Vásárlások"));
        Assert.Equal("", Reason(ed, Only(book)));
        ed.ChangePivot(Only(book), new PivotPlan { Rows = [new(0)], Values = [new(0, PivotFunction.Count)] });
        Assert.StartsWith("Nap|Vásárlások\n", Seen(Only(book)), StringComparison.Ordinal);
    }

    /// <summary>A text in the parts of a file changed for another.</summary>
    private static byte[] Changed(byte[] file, string part, string old, string now)
    {
        using var made = new MemoryStream();
        made.Write(file);
        var count = 0;
        using (var zip = new System.IO.Compression.ZipArchive(made, System.IO.Compression.ZipArchiveMode.Update, leaveOpen: true))
        {
            foreach (var e in zip.Entries.Where(e => e.FullName.EndsWith(".xml", StringComparison.Ordinal) && e.FullName.Contains(part, StringComparison.Ordinal)).ToList())
            {
                using var reader = new StreamReader(e.Open());
                var text = reader.ReadToEnd();
                reader.Close();
                if (text.Contains(old, StringComparison.Ordinal))
                {
                    using var writer = new StreamWriter(e.Open());
                    writer.BaseStream.SetLength(0);
                    writer.Write(text.Replace(old, now, StringComparison.Ordinal));
                    count++;
                }
            }
        }
        Assert.True(count > 0, old);
        return made.ToArray();
    }

    [Fact]
    public void FormulasInACircleAreNoTrap()
    {
        var (c, table) = Start();
        table = c.Ed.SetPivotField(table, null, "a", "Darab+1").Table;
        table = c.Ed.SetPivotField(table, null, "b", "a+1").Table;
        table = c.Ed.SetPivotField(table, null, "c", "Darab*3").Table;
        table = c.Ed.ChangePivot(table, new PivotPlan { Rows = [new(1)], Values = [new(3), new(-1) { Own = "c" }] }).Table;
        var (book, ed) = Open(Changed(Saved(c.Book), "pivotCacheDefinition", "formula=\"Darab+1\"", "formula=\"b+1\""));
        table = Only(book);
        Assert.Equal("", Reason(ed, table));
        Assert.Equal("pivot.formula.circle", Refused(() => ed.PivotDeskOf(table, null).Try("a*2")));
        table = ed.SetPivotField(table, "c", "c", "Darab*4").Table;
        Assert.Equal("pivot.formula.circle", Refused(() => ed.SetPivotField(table, "a", "a", "b*2")));
        table = ed.SetPivotField(table, "a", "a", "Darab").Table;
        ed.RemovePivotField(table, "c");
    }

    /// <summary>The user has called an item otherwise in Excel, and taken the column out: it goes on being called so.</summary>
    [Fact]
    public void ItemsKeepTheNamesTheyWereGiven()
    {
        var (book, ed) = PivotExcelTests.OpenSample("renamed");
        PivotTable Table() => PivotExcelTests.Table(book, "renamed");
        var plan = ed.PlanOf(Table(), ed.SourceOf(Table()))!;
        ed.ChangePivot(Table(), plan with { Rows = [new(4)] });
        Assert.Equal("", Reason(ed, Table()));
        ed.ChangePivot(Table(), plan with { Rows = [new(1)] });
        Assert.Contains("Meals|", Seen(Table()), StringComparison.Ordinal);
        Assert.DoesNotContain("Food", Seen(Table()), StringComparison.Ordinal);
        (book, ed) = PivotExcelTests.OpenSample("renamed and gone");
        var gone = PivotExcelTests.Table(book, "renamed and gone");
        ed.ChangePivot(gone, ed.PlanOf(gone, ed.SourceOf(gone))! with { Rows = [new(1)] });
        Assert.Contains("Meals|", Seen(PivotExcelTests.Table(book, "renamed and gone")), StringComparison.Ordinal);
    }

    [Fact]
    public void AColumnACalculationStandsOnCannotVanishUnnoticed()
    {
        var (c, table) = Start();
        table = c.Ed.SetPivotField(table, null, "Darabár", "'Ár (Ft)'/Darab").Table;
        table = c.Ed.ChangePivot(table, new PivotPlan { Rows = [new(1)], Values = [new(3)] }).Table;
        c.Ed.SetInput(c.S, 0, 2, "Mennyi");
        Assert.Equal("pivot.cannot.fieldColumnGone: Darabár, Darab", Refused(() => c.Ed.RefreshPivot(table)));
        Assert.Equal("pivot.cannot.fieldColumnGone: Darabár, Darab", Refused(() => c.Ed.ChangePivot(table, new PivotPlan { Rows = [new(1)], Values = [new(2)] })));
        // Without the calculation it goes on.
        table = Done(c, () => c.Ed.RemovePivotField(table, "Darabár"), null);
        c.Ed.RefreshPivot(table);
    }

    [Fact]
    public void DaysBesideAGroupAreDays()
    {
        var (c, table) = Start(new PivotPlan { Rows = [new(0)], Values = [new(3)] });
        var days = c.Ed.PivotPartiesOf(table, "Nap").Alone;
        table = Done(c, () => c.Ed.GroupPivot(table, "Nap", [days[0], days[1]], "Eleje"), null);
        var row = Enumerable.Range(0, 20).First(r => table.Sheet.Cells.Get(table.Body.Row1 + r, table.Body.Col1)?.Value is { IsNumber: true });
        Assert.StartsWith("2026", c.Ed.Shown(table.Sheet, table.Body.Row1 + row, table.Body.Col1), StringComparison.Ordinal);
        // In a text Excel leaves out the spaces of the day.
        Assert.Contains("\n" + c.Ed.Shown(table.Sheet, table.Body.Row1 + row, table.Body.Col1).Replace(" ", "", StringComparison.Ordinal).TrimEnd('.') + " összesen|", Seen(table), StringComparison.Ordinal);
        Assert.DoesNotContain("46157 összesen", Seen(table), StringComparison.Ordinal);
    }

    // ---- What Excel does not do, or does otherwise ----

    /// <summary>Found by letting Excel refresh the last states of random walks (excel/random.sh).</summary>
    [Fact]
    public void WhatExcelWorksOutOtherwiseIsNotDone()
    {
        PivotAsk sum = new(3), change = new(2, PivotFunction.Sum, PivotShow.DifferenceFrom);
        IReadOnlyDictionary<PivotBy, IReadOnlyList<PivotFunction>> Totals(params PivotBy[] of) => of.ToDictionary(b => b, _ => (IReadOnlyList<PivotFunction>)[PivotFunction.Max, PivotFunction.Average]);
        string Of(PivotPlan plan) => Refused(() => Start(plan));
        // Beside a change from item to item nothing is sorted by its results.
        Assert.Equal("pivot.sortedByChange", Of(new PivotPlan { Rows = [new(1)], Values = [sum, change], LargestFirst = true }));
        Start(new PivotPlan { Rows = [new(1)], Values = [sum, change with { Base = new PivotBase(new(1), "Gáz") }], LargestFirst = true });
        Assert.Equal("pivot.totalsAcross", Of(new PivotPlan { Rows = [new(1), new(2)], Columns = [new(0, PivotUnit.Years), new(0, PivotUnit.Quarters) { Alone = true }], Values = [sum], Totals = Totals(new(1), new(0, PivotUnit.Years)) }));
        Assert.Equal("pivot.totalsDeep", Of(new PivotPlan { Rows = [new(1), new(2)], Columns = [new(0, PivotUnit.Months)], Values = [sum], Totals = Totals(new(1), new(2)) }));
        // With calculated items nothing can be put together, and no calculation of one's own stands beside them.
        var (book, ed) = PivotExcelTests.OpenSample("items");
        PivotTable Table() => PivotExcelTests.Table(book, "items");
        var plan = ed.PlanOf(Table(), ed.SourceOf(Table()))!;
        Assert.Equal("pivot.itemsAndGroups: Group", Refused(() => ed.ChangePivot(Table(), plan with { Filters = [new(0, PivotUnit.Months) { Alone = true }] })));
        Assert.Equal("pivot.itemsBeside", Refused(() => ed.SetPivotField(Table(), null, "Twice", "Pieces*2")));
        Assert.Equal("pivot.itemsBeside", Refused(() => ed.ChangePivot(Table(), plan with { Values = [.. plan.Values, new(2, PivotFunction.Count)] })));
    }

    /// <summary>Of a column that has ranges in its own place Excel takes 0 for a calculation; so these get a field beside it.</summary>
    [Fact]
    public void CalculationsWorkWithTheNumbersOfAColumnWithRanges()
    {
        var by = new PivotBy(2, PivotUnit.Ranges, 3);
        var (c, table) = Start(new PivotPlan { Rows = [by], Values = [new(3)] });
        Assert.Null(table.Cache!.Descendants().First(e => e.Name.LocalName == "fieldGroup").Attribute("par"));
        table = Done(c, () => c.Ed.SetPivotField(table, null, "Kétszer", "Darab*2"), null);
        Assert.Equal("Számköz|Összeg / Ár (Ft)|Kétszer (számított)\n0-2|110|10\n3-5|100|24\nVégösszeg|210|34", Seen(table));
        Assert.NotNull(table.Cache!.Descendants().First(e => e.Name.LocalName == "fieldGroup").Attribute("par"));
        // Years that were there first make room for months: the file has the smaller ones in the place of the column.
        (c, table) = Start(new PivotPlan { Rows = [new(0, PivotUnit.Years)], Values = [new(3)] });
        table = Done(c, () => c.Ed.ChangePivot(table, new PivotPlan { Rows = [new(0, PivotUnit.Years)], Columns = [new(0, PivotUnit.Quarters) { Alone = true }], Values = [new(3)] }), "Összeg / Ár (Ft)|Negyedév\nÉv|1. negyedév|2. negyedév|Végösszeg\n2026|100|110|210\nVégösszeg|100|110|210");
        Assert.Equal("quarters", (string?)table.Cache!.Descendants().First(e => e.Name.LocalName == "rangePr").Attribute("groupBy"));
        // The file has the names of Excel for them: by these it finds again what is left out.
        Assert.Contains("N.év1", table.Cache.ToString(), StringComparison.Ordinal);
    }

    /// <summary>Two tables on one slicer have to say the same of items that are new, or Excel lets go of what is left out of the one that does not show the column.</summary>
    [Fact]
    public void TablesOnASlicerSayTheSameOfNewItems()
    {
        var (c, one, two) = Linked(new PivotPlan { Rows = [new(1)], Values = [new(3)] }, new PivotPlan { Rows = [new(2)], Values = [new(3)] }, "Bolt");
        c.Ed.Slice(c.Book.Slicers.All.Single(), ["Kert", "Gáz"]);
        static string? Of(PivotTable t) => (string?)t.Xml.Descendants().Where(e => e.Name.LocalName == "pivotField").ElementAt(1).Attribute("includeNewItemsInFilter");
        Assert.Equal(("1", "1"), (Of(one()), Of(two())));
        c.Ed.Slice(c.Book.Slicers.All.Single(), null);
        Assert.Equal("Darab|Összeg / Ár (Ft)\n1|40\n2|70\n3|30\n4|50\n5|20\nVégösszeg|210", Seen(two()));
    }

    /// <summary>As Excel writes them.</summary>
    [Fact]
    public void TrueAndFalseAreWords()
    {
        var (c, table) = Start(new PivotPlan { Rows = [new(1), new(2)], Values = [new(3)] }, "Nap|Kész|Darab|Ár/2026.01.05|IGAZ|2|10/2026.01.20|HAMIS|3|30/2026.02.10|IGAZ|5|20");
        Assert.Equal("Kész|Darab|Összeg / Ár\nHAMIS|3|30\nHAMIS összesen||30\nIGAZ|2|10\n|5|20\nIGAZ összesen||30\nVégösszeg||60", Seen(table));
        Assert.True(table.Sheet.ValueAt(table.Body.Row1 + 1, table.Body.Col1).IsText);
        c.Ed.RefreshPivot(table);
        Done(c, () => c.Ed.ChangePivot(Now(c), new PivotPlan { Rows = [new(2)], Columns = [new(1)], Values = [new(3)] }), "Összeg / Ár|Kész\nDarab|HAMIS|IGAZ|Végösszeg\n2||10|10\n3|30||30\n5||20|20\nVégösszeg|30|30|60");
    }

    [Fact]
    public void AFormulaIsShownSoThatItMeansTheSame()
    {
        var (c, table) = Start(null, "Nap|Bolt|Darab|Ár|Hányad|%/2026.01.05|Piac|2|10|5|1/2026.01.20|Kert|3|30|10|2");
        c.Ed.SetInput(c.S, 0, 4, "Ár/Darab");
        table = c.Ed.RefreshPivot(table).Table;
        table = c.Ed.SetPivotField(table, null, "Egység", c.Ed.PivotDeskOf(table, null).Try("'Ár'/'Darab'").Formula).Table;
        var shown = c.Ed.PivotOwnFields(table).Single().Formula;
        Assert.Equal("'Ár'/'Darab'", shown);
        Assert.Equal(("'Ár'/Darab", shown), (c.Ed.PivotDeskOf(table, "Egység").Try(shown).Formula, c.Ed.PivotDeskOf(table, "Egység").Shown("'Ár'/Darab")));
        // A column called "%" is no obstacle to a per cent.
        Assert.Equal("'Ár'*27%", c.Ed.PivotDeskOf(table, null).Try("Ár*27%").Formula);
        Assert.Equal("'Ár'*'%'", c.Ed.PivotDeskOf(table, null).Try("Ár*'%'").Formula);
    }

    [Fact]
    public void ColoursStayWhenAFormulaChanges()
    {
        var (c, table) = Start();
        table = c.Ed.SetPivotField(table, null, "Dupla", "Darab*2").Table;
        Assert.Equal("#,##0", Format(c, table, 1, 2));
        table = Done(c, () => c.Ed.SetPivotField(table, "Dupla", "Dupla", "'Ár (Ft)'/Darab"), null);
        Assert.Equal("#,##0.00", Format(c, table, 1, 2));
        table = Done(c, () => c.Ed.SetPivotField(table, "Dupla", "Dupla", "'Ár (Ft)'*Darab"), null);
        Assert.Equal("#,##0", Format(c, table, 1, 2));
    }

    private static string Format(Calc c, PivotTable t, int row, int col) => c.Book.Styles[t.Sheet.StyleAt(t.Body.Row1 + row, t.Body.Col1 + col)].Format;

    [Fact]
    public void AnEntryThatHasGoneIsListedStill()
    {
        var (c, table) = Start();
        c.Ed.SetInput(c.S, 5, 1, "Piac");
        table = c.Ed.RefreshPivot(table).Table;
        table = Done(c, () => c.Ed.GroupPivot(table, "Bolt", ["Kert", "Piac"], "Kint"), null);
        var fields = table.Xml.Descendants().Where(e => e.Name.LocalName == "pivotField").ToList();
        var groups = table.Cache!.Descendants().Single(e => e.Name.LocalName == "groupItems").Elements().Count();
        Assert.Equal(groups, fields[^1].Descendants().Count(e => e.Name.LocalName == "item" && e.Attribute("t") is null));
        // Come back, it stands where it belongs.
        c.Ed.SetInput(c.S, 5, 1, "Sarki");
        table = c.Ed.RefreshPivot(table).Table;
        Assert.Equal("Bolt csoportjai|Bolt|Összeg / Ár (Ft)\nGáz|Gáz|90\nGáz összesen||90\nKint|Kert|30\n|Piac|30\nKint összesen||60\nSarki|Sarki|60\nSarki összesen||60\nVégösszeg||210", Seen(table));
    }

    [Fact]
    public void TheNamesOfTheResultsStayWhereTheyStand()
    {
        var (c, table) = Start(new PivotPlan { Rows = [new(1), new(2)], Values = [new(3), new(3, PivotFunction.Count)], ValuesDown = true, ValuesAt = 1 });
        var plan = c.Ed.PlanOf(table, c.Ed.SourceOf(table))!;
        table = Done(c, () => c.Ed.GroupPivot(table, "Bolt", ["Kert", "Piac"], "Kint"), null);
        Assert.Equal(2, c.Ed.PlanOf(table, c.Ed.SourceOf(table))!.ValuesAt);
        table = Done(c, () => c.Ed.UngroupPivot(table, "Bolt", null), null);
        Assert.Equal(plan.ValuesAt, c.Ed.PlanOf(table, c.Ed.SourceOf(table))!.ValuesAt);
    }

    /// <summary>What a slicer and other tables share stays shared: a group made in one of them is there in the copy of the data, and the others stay what they are.</summary>
    [Fact]
    public void TablesThatShareTheirData()
    {
        var (c, table) = Start();
        var other = c.Ed.AddPivot(c.Ed.PivotSourceOf(c.Ed.ListAt(c.S, Area.Of(1, 1))), new PivotPlan { Rows = [new(2)], Values = [new(3)] }, "M").Table;
        PivotTable One() => c.Book.FindSheet("K")!.Pivots.All.Single();
        PivotTable Two() => c.Book.FindSheet("M")!.Pivots.All.Single();
        c.Ed.AddSlicer(table, "Bolt", false, new DrawingPlace(new CellPos(2, 5), default, new CellPos(12, 8), default, (300, 40), (150, 200)));
        c.Ed.ConnectSlicer(c.Book.Slicers.All.Single(), [One(), Two()]);
        Assert.Equal(One().CachePart, Two().CachePart);
        var before = Seen(Two());
        c.Ed.GroupPivot(One(), "Bolt", ["Kert", "Piac"], "Kint");
        Assert.Equal((One().CachePart, before), (Two().CachePart, Seen(Two())));
        Assert.Contains("Kint|Kert|30", Seen(One()), StringComparison.Ordinal);
        c.Ed.SetPivotField(Two(), null, "Darabár", "'Ár (Ft)'/Darab");
        Assert.Equal(One().CachePart, Two().CachePart);
        c.Ed.Slice(c.Book.Slicers.All.Single(), ["Kert", "Gáz"]);
        Assert.Equal("Bolt csoportjai|Bolt|Összeg / Ár (Ft)\nGáz|Gáz|90\nGáz összesen||90\nKint|Kert|30\nKint összesen||30\nVégösszeg||120", Seen(One()));
        Assert.Equal("Darab|Összeg / Ár (Ft)|Darabár (számított)\n1|40|40\n3|30|10\n4|50|12.5\nVégösszeg|120|15", Seen(Two()));
        // The other one shows the field, too: then it cannot go behind its back.
        var plan = c.Ed.PlanOf(One(), c.Ed.SourceOf(One()))!;
        c.Ed.ChangePivot(One(), plan with { Values = [.. plan.Values, new(-1) { Own = "Darabár" }] });
        Assert.Equal("pivot.fieldUsedIn: Darabár, M", Refused(() => c.Ed.RemovePivotField(One(), "Darabár")));
        c.Ed.SetPivotField(One(), "Darabár", "Egységár", "Darab*2");
        Assert.Equal("Darab|Összeg / Ár (Ft)|Egységár (számított)\n1|40|2\n3|30|6\n4|50|8\nVégösszeg|120|16", Seen(Two()));
        c.Ed.UngroupPivot(One(), "Bolt", null);
        var (book, ed) = Open(Saved(c.Book));
        Assert.All(book.Sheets.SelectMany(s => s.Pivots.All), t => Assert.Equal("", Reason(ed, t)));
        while (c.Book.History.CanUndo)
        {
            c.Book.History.Undo();
        }
    }
}
