// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Xunit;
using Xunit.Abstractions;
using SortKey = Matrix.Sheets.Editing.SortKey;

namespace Matrix.Tests;

/// <summary>The numbers of several sheets on one: by place and by the labels, with formulas and without, and nothing changed on the sheets they come from.</summary>
public class GatherTests(ITestOutputHelper output)
{
    private static Calc Months(params string[] tables)
    {
        var c = new Calc("hu-HU");
        for (var i = 0; i < tables.Length; i++)
        {
            var sheet = i == 0 ? c.S : c.Ed.AddSheet(i);
            c.Ed.RenameSheet(sheet, $"{i + 1}. hó");
            TogetherTests.Fill(c, sheet, "A1", tables[i]);
        }
        return c;
    }

    private static string Table(Sheet s) => string.Join('/', Enumerable.Range(0, s.UsedArea.Row2 + 1).Select(r => string.Join('|', Enumerable.Range(0, s.UsedArea.Col2 + 1).Select(c => Calc.Text(s.ValueAt(r, c))))));

    private static string Sources(Calc c, int count) => string.Join("\n", c.Book.Sheets.Where(s => s.Name.EndsWith(". hó", StringComparison.Ordinal)).Take(count).Select(s => s.Name + Table(s) + string.Join(';', s.Cells.In(Area.Whole).Select(x => x.Cell.Formula?.FileText(x.Row, x.Col) + "|" + x.Cell.Style))));

    /// <summary>Gathers in both ways, looks whether the formulas give the same as the finished numbers, and that the sheets are as they were.</summary>
    private static string Both(Calc c, GatherBy by, TotalKind kind = TotalKind.Sum)
    {
        List<Sheet> from = [.. c.Book.Sheets.Where(s => s.Name.EndsWith(". hó", StringComparison.Ordinal))];
        var (state, sources) = (Calc.State(c.Book), Sources(c, from.Count));
        var done = Table(c.Ed.Gather(new GatherPlan(from, by, kind, false), "Összesítés"));
        Assert.Equal(sources, Sources(c, from.Count));
        c.Book.History.Undo();
        Assert.Equal(state, Calc.State(c.Book));
        var sheet = c.Ed.Gather(new GatherPlan(from, by, kind, true), "Összesítés");
        Assert.Equal(from.Count, c.Book.Sheets.IndexOf(sheet));
        // A formula says 0 where there is nothing to add up.
        Assert.Equal(done, string.Join('/', Table(sheet).Split('/').Zip(done.Split('/')).Select(x => string.Join('|', x.First.Split('|').Zip(x.Second.Split('|')).Select(y => y.Second.Length == 0 && y.First == "0" ? "" : y.First)))));
        Assert.All(sheet.Cells.In(Area.Whole).Where(x => x.Cell.Formula is not null), x => Assert.NotNull(x.Cell.Formula!.Tree));
        c.Book.History.Undo();
        Assert.Equal(state, Calc.State(c.Book));
        c.Book.History.Redo();
        return done;
    }

    [Theory]
    [InlineData(TotalKind.Sum, "60|6/300|")]
    [InlineData(TotalKind.Average, "20|3/150|")]
    [InlineData(TotalKind.Count, "3|2/2|")]
    [InlineData(TotalKind.Max, "30|4/200|")]
    [InlineData(TotalKind.Min, "10|2/100|")]
    public void ByPlace(TotalKind kind, string results)
    {
        var c = Months("Január|/Tétel|Forint|Darab/alma|10|2/körte|100|", "Február|/Tétel|Forint|Darab/alma|20|4/körte||", "Március|/Tétel|Forint|Darab/alma|30|/körte|200|");
        var rows = results.Split('/');
        Assert.Equal($"Összesítés: 1. hó – 3. hó||/Tétel|Forint|Darab/alma|{rows[0]}/körte|{rows[1]}", Both(c, GatherBy.Place, kind));
    }

    [Fact]
    public void ByLabels()
    {
        var c = Months("Tétel|Ár|Db/alma|10|1/körte|20|2", "Tétel|Db|Ár|Megjegyzés/körte|3|30|szép/barack|4|40|/ALMA|5|50|", "Tétel|Ár/ barack |60/dió|70");
        Assert.Equal("Tétel|Ár|Db/alma|60|6/körte|50|5/barack|100|4/dió|70|", Both(c, GatherBy.Labels));
        var plan = new GatherPlan([.. c.Book.Sheets.Take(3)], GatherBy.Labels, TotalKind.Sum, true);
        Assert.Equal(["Megjegyzés"], c.Ed.Gather(plan).WithoutNumbers);
        Assert.Equal(GatherBy.Labels, c.Ed.WayToGather(plan.Sheets));
        // What one reads there: every sheet by its name, and whole columns, so that rows to come are seen.
        var s = c.Book.Sheets[3];
        Assert.Equal("=SZUMHA('1. hó'!$A:$A;$A3;'1. hó'!$B:$B)+SZUMHA('2. hó'!$A:$A;$A3;'2. hó'!$C:$C)+SZUMHA('3. hó'!$A:$A;$A3;'3. hó'!$B:$B)", c.Formula("B3", s));
        c.Ed.SetInput(c.Book.Sheets[0], 3, 0, "körte");
        c.Ed.SetInput(c.Book.Sheets[0], 3, 1, "1000");
        Assert.Equal("1050", Calc.Text(s.ValueAt(2, 1)));
        // Another order of the rows makes no difference.
        c.Ed.Sort(c.Book.Sheets[1], Calc.Range("A1:D4"), [new SortKey(0, true)], true);
        Assert.Equal("Tétel|Ár|Db/alma|60|6/körte|1050|5/barack|100|4/dió|70|0", Table(s));
    }

    [Theory]
    [InlineData(TotalKind.Average, "körte|50|5/alma|25|")]
    [InlineData(TotalKind.Count, "körte|1|1/alma|2|")]
    [InlineData(TotalKind.Max, "körte|50|5/alma|40|")]
    [InlineData(TotalKind.Min, "körte|50|5/alma|10|")]
    public void ByLabelsInOtherWays(TotalKind kind, string rows)
    {
        var c = Months("Tétel|Ár/alma|10", "Tétel|Ár|Db/körte|50|5/alma|40|");
        Assert.Equal("Tétel|Ár|Db/" + rows, Both(c, GatherBy.Labels, kind));
        var s = c.Book.Sheets[2];
        c.Ed.SetInput(c.Book.Sheets[0], 1, 1, "");
        c.Ed.SetInput(c.Book.Sheets[1], 2, 1, "");
        Assert.Equal(kind == TotalKind.Count ? "0" : "", Calc.Text(s.ValueAt(2, 1)));
    }

    /// <summary>Signs that mean something else in a condition, texts that look like numbers, and rows without a name. Excel's own way loses the first kind without a word.</summary>
    [Fact]
    public void OddNamesAreTakenAsTheyAre()
    {
        var c = Months("Kód|Ár/a*|1/ab|2/'007|3/'>5|4/a?|5/|6", "Kód|Ár/ab|10/a*|20/7|30/'=x|40/'~|50/|60");
        Assert.Equal("Kód|Ár/ab|12/a*|21/7|30/007|3/>5|4/a?|5/|66/=x|40/~|50".Split('/').Order(), Both(c, GatherBy.Labels).Split('/').Order());
    }

    [Fact]
    public void TotalsAreMadeAnewAndNotCountedTwice()
    {
        var c = Months("Tétel|Ár/alma|10/körte|20/Összesen|=SZUM(B2:B3)", "Tétel|Ár/körte|5/dió|7/Összesen|=SZUM(B2:B3)");
        Assert.Equal("Tétel|Ár/alma|10/körte|25/dió|7/Összesen|42", Both(c, GatherBy.Labels));
        Assert.Equal("=SZUM(B2:B4)", c.Formula("B5", c.Book.Sheets[2]));
        c.Ed.Gather(new GatherPlan([.. c.Book.Sheets.Take(2)], GatherBy.Labels, TotalKind.Sum, true), "x", (c.Ed.AddSheet(3), new CellPos(4, 6)));
        Assert.Equal("=SZUM(H6:H8)", c.Formula("H9", c.Book.Sheets[3]));
        Assert.Equal("42", Calc.Text(c.Book.Sheets[3].ValueAt(8, 7)));
        Assert.Equal("Tétel|Ár/alma|10/körte|20/dió|7", Both(c, GatherBy.Labels, TotalKind.Max));
    }

    /// <summary>The same names in another block of the sheet are not meant.</summary>
    [Fact]
    public void OnlyTheListIsMeant()
    {
        var c = Months("Bevétel|Ft/Egyéb|10/Bér|20/Bérlet|5//Kiadás|Ft/Egyéb|1000", "Bevétel|Ft/Bér|1/Egyéb|2/Bérlet|5");
        Assert.Equal("Bevétel|Ft/Egyéb|12/Bér|21/Bérlet|10", Both(c, GatherBy.Labels));
    }

    [Fact]
    public void TablesAreNamedAndGrow()
    {
        var c = Months("Tétel|Ár/alma|10", "Tétel|Ár/alma|20/körte|1");
        c.Ed.MakeTable(c.Book.Sheets[0], Calc.Range("A1:B2"), true);
        c.Ed.MakeTable(c.Book.Sheets[1], Calc.Range("A1:B3"), true);
        Assert.Equal("Tétel|Ár/alma|30/körte|1", Both(c, GatherBy.Labels));
        c.Ed.SetInput(c.Book.Sheets[0], 2, 0, "körte");
        c.Ed.SetInput(c.Book.Sheets[0], 2, 1, "100");
        Assert.Equal("101", Calc.Text(c.Book.Sheets[2].ValueAt(2, 1)));
    }

    [Fact]
    public void DaysAndYearsAreNames()
    {
        var c = Months("Nap|Km/2026.01.02|5/2026.01.05|7", "Nap|Km/2026.01.03|1/2026.01.05|2");
        Assert.Equal("Nap|Km/46024|5/46025|1/46027|9", Both(c, GatherBy.Labels));
        c = Months("Hely|2024|2025|2026/Bp|1|2|3/Győr|4|5|6", "Hely|2024|2025|2026/Bp|10|20|30/Győr|40|50|60");
        Assert.Equal("Hely|2024|2025|2026/Bp|11|22|33/Győr|44|55|66", Both(c, GatherBy.Place));
        Assert.True(c.Ed.Gather(new GatherPlan([.. c.Book.Sheets.Take(2)], GatherBy.Place, TotalKind.Sum, true)).HasFixed);
        c = Months("Hely|2024|2025/Bp|1|2/Győr|4|5", "Hely|2025|2026/Győr|20|30");
        Assert.Equal("Hely|2024|2025|2026/Bp|1|2|/Győr|4|25|30", Both(c, GatherBy.Labels));
        c = Months("Ssz.|Név|Ft/1|alma|5/2|körte|6/3|dió|7", "Ssz.|Név|Ft/1|alma|50/2|körte|60/3|dió|70");
        Assert.Equal("Ssz.|Név|Ft/1|alma|55/2|körte|66/3|dió|77", Both(c, GatherBy.Place));
        Assert.Equal("Név|Ft/alma|55/körte|66/dió|77", Both(c, GatherBy.Labels));
        // Without names beside them they are amounts.
        c = Months("1|10/2|20/3|30", "1|10/2|20/3|30");
        Assert.Equal("2|20/4|40/6|60", Both(c, GatherBy.Place));
    }

    private static Gathered Look(Calc c, GatherBy by) => c.Ed.Gather(new GatherPlan([.. c.Book.Sheets.Where(s => s.Name.EndsWith(". hó", StringComparison.Ordinal))], by, TotalKind.Sum, true));

    /// <summary>Income and costs on each sheet, and not the same of them is the longer one everywhere.</summary>
    [Fact]
    public void TheSameListIsTakenEverywhere()
    {
        var c = Months("Bevétel|Ft/Bér|100/Egyéb|10/Kamat|5//Kiadás|Ft/Rezsi|50/Étel|60", "Bevétel|Ft/Bér|110//Kiadás|Ft/Rezsi|55/Étel|65/Autó|20");
        Assert.Equal("Kiadás|Ft/Rezsi|105/Étel|125/Autó|20", Both(c, GatherBy.Labels));
        var g = Look(c, GatherBy.Labels);
        Assert.Equal(["1. hó: Bevétel (A1:B4)", "2. hó: Bevétel (A1:B2)"], g.OtherLists);
        Assert.Equal(("Kiadás", "Kiadás, Bevétel", true), (g.NamesFrom, string.Join(", ", g.NameColumns), g.OthersCanBeChosen));
        // The other one can be chosen.
        var plan = new GatherPlan([.. c.Book.Sheets.Take(2)], GatherBy.Labels, TotalKind.Sum, true) { NamesFrom = "Bevétel" };
        Assert.Equal("Bevétel|Ft/Bér|210/Egyéb|10/Kamat|5", Table(c.Ed.Gather(plan, "x")));
        Assert.Equal(["1. hó: Kiadás (A6:B8)", "2. hó: Kiadás (A4:B7)"], c.Ed.Gather(plan).OtherLists);
        Assert.Equal(2, c.Ed.Gather(plan).NameColumns.Count);
        // With the same heads the names of the rows tell which are alike.
        c = Months("Tétel|Ft/Bér|1/Kamat|2/Nyugdíj|3//Tétel|Ft/Rezsi|50/Étel|60", "Tétel|Ft/Bér|110//Tétel|Ft/Rezsi|55/Étel|65/Autó|20");
        Assert.Equal("Tétel|Ft/Rezsi|105/Étel|125/Autó|20", Both(c, GatherBy.Labels));
        c.Book.History.Undo();
        // But then there is nothing to choose.
        Assert.Equal((2, false), Look(c, GatherBy.Labels) is var both ? (both.OtherLists.Count, both.OthersCanBeChosen) : default);
    }

    [Fact]
    public void DaysAndNumbersAboveColumnsAreTheirNames()
    {
        var c = Months("Dolgozó|2026.01.01|2026.02.01/Kiss|5|7", "Dolgozó|2026.02.01|2026.03.01/Nagy|1|2");
        Assert.Equal("Dolgozó|46023|46054|46082/Nagy||1|2/Kiss|5|7|", Both(c, GatherBy.Labels));
        c = Months("Tétel|2024|2025|Összesen/alma|1|2|3", "Tétel|2025|2026|Összesen/alma|10|20|30");
        Assert.Equal("Tétel|2024|2025|2026|Összesen/alma|1|12|20|33", Both(c, GatherBy.Labels));
        c = Months("Név|1|2|3|4|5/Kiss|8|8|8|8|8", "Név|1|2|3|4|5|6/Kiss|1|1|1|1|1|1");
        Assert.Equal("Név|1|2|3|4|5|6/Kiss|9|9|9|9|9|1", Both(c, GatherBy.Labels));
        // Without any names the order counts, and that is said.
        c = Months("alma|5|7/körte|3|1", "alma|1|1/körte|4|4");
        Assert.Equal("||/alma|6|8/körte|7|5", Both(c, GatherBy.Labels));
        Assert.Equal(["1. hó", "2. hó"], Look(c, GatherBy.Labels).WithoutHeads);
    }

    [Fact]
    public void OtherNamesInARowAreSeenWhereverTheyStand()
    {
        var c = Months("Kód|Név|Db/101|alma|5/102|körte|3", "Kód|Név|Db/101|alma|4/103|szilva|7");
        var g = Look(c, GatherBy.Place);
        Assert.Equal((2, true), (g.Shifted, g.HasFixed));
        Assert.Equal(GatherBy.Labels, c.Ed.WayToGather([.. c.Book.Sheets]));
        Assert.Equal("Név|Db/alma|9/szilva|7/körte|3", Both(c, GatherBy.Labels));
        // Running numbers may be made by formulas, and names may stand behind the numbers.
        c = Months("Ssz|Név|Db/1|alma|5/=A2+1|körte|3/=A3+1|dió|1", "Ssz|Név|Db/1|alma|1/=A2+1|körte|1/=A3+1|dió|1");
        Assert.Equal("Ssz|Név|Db/1|alma|6/2|körte|4/3|dió|2", Both(c, GatherBy.Place));
        c = Months("Ft|Mi/5|alma/6|körte", "Ft|Mi/5|alma/6|dió");
        Assert.Equal(1, Look(c, GatherBy.Place).Shifted);
        // Remarks that differ name nothing.
        c = Months("Név|Ft|Megjegyzés/alma|5|jó/körte|6|", "Név|Ft|Megjegyzés/alma|5|rossz/körte|6|");
        Assert.Equal((0, 1), Look(c, GatherBy.Place) is var r ? (r.Shifted, r.Emptied) : default);
        Assert.Equal("Név|Ft|Megjegyzés/alma|10|/körte|12|", Both(c, GatherBy.Place));
    }

    /// <summary>Signs nobody sees are no difference, for the formulas either.</summary>
    [Fact]
    public void SpacesOfOtherKindsMakeNoOtherName()
    {
        var c = Months("Tétel|Ft/alma|10/két szó|1", "Tétel|Ft/x|20/y|2/z|5");
        c.Ed.SetInput(c.Book.Sheets[1], 1, 0, "alma" + (char)160);
        c.Ed.SetInput(c.Book.Sheets[1], 2, 0, "két" + (char)160 + "szó");
        c.Ed.SetInput(c.Book.Sheets[1], 3, 0, "két\nszó");
        Assert.Equal("Tétel|Ft/alma|30/két szó|8", Both(c, GatherBy.Labels));
        Assert.Equal("Tétel|Ft/alma|20/két szó|5", Both(c, GatherBy.Labels, TotalKind.Max));
    }

    [Theory]
    [InlineData("Tétel|Ár/alma|10/körte|20/Összesen|=SZUM(B2:B3)", "Tétel|Ár/körte|/dió|5/Összesen|=SZUM(B2:B3)")]
    [InlineData("Tétel|Ár/alma|10/körte|20/Összesen:|30", "Tétel|Ár/dió|5/Összesen|=B2")]
    [InlineData("Tétel|Ár/alma|10/Részösszeg|10/körte|20/Mindösszesen|30", "Tétel|Ár/dió|5")]
    public void RowsThatAddUpOthersNeverCount(string a, string b) =>
        Assert.Equal("Tétel|Ár/alma|10/dió|5/körte|20/Összesen|35".Split('/').Order(), Both(Months(a, b), GatherBy.Labels).Split('/').Order());

    [Fact]
    public void SubtotalsOfTheSameNameDoNotCount()
    {
        var c = Months("Név|Ár/alma|10/alma|20/alma|=RÉSZÖSSZEG(9;B2:B3)/körte|5", "Név|Ár/alma|1/a*|2");
        Assert.Equal("Név|Ár/alma|31/a*|2/körte|5".Split('/').Order(), Both(c, GatherBy.Labels).Split('/').Order());
        Assert.Equal("Név|Ár/alma|20/a*|2/körte|5".Split('/').Order(), Both(c, GatherBy.Labels, TotalKind.Max).Split('/').Order());
    }

    [Fact]
    public void WhatDoesNotCountIsSaid()
    {
        var c = Months("Tétel|Ár/alma|100/körte|7", "Tétel|Ár/alma|1/körte|'20/dió|3");
        c.Ed.SetInput(c.Book.Sheets[1], 1, 1, "2026.05.03");
        List<Sheet> from = [.. c.Book.Sheets];
        foreach (var by in Enum.GetValues<GatherBy>())
        {
            var plan = new GatherPlan(from, by, TotalKind.Sum, false);
            Assert.Equal("Tétel|Ár/alma|100/körte|7/dió|3", Table(c.Ed.Gather(plan, "x")));
            c.Book.History.Undo();
            Assert.Equal((1, "'2. hó'!B3", "'2. hó'!B2"), c.Ed.Gather(plan) is var g ? (g.TextNumbers, g.TextNumberAt, g.DayAt) : default);
            // Formulas would go on passing over that cell when it has been put right long ago.
            Assert.Equal(("refused.gatherDay", "'2. hó'!B2"), Assert.Throws<EditRefusedException>(() => c.Ed.Gather(plan with { IsLive = true })) is var e ? (e.Key, (string)e.Args[0]) : default);
        }
        c = Months("a|'1200", "a|'1300");
        Assert.Equal(1, Look(c, GatherBy.Place).TextNumbers);
        // The same on every sheet, in a column of numbers.
        c = Months("Tétel|Ár/alma|5/körte|'500", "Tétel|Ár/alma|5/körte|'500");
        Assert.Equal((1, "'1. hó'!B3"), Look(c, GatherBy.Place) is var same ? (same.TextNumbers, same.TextNumberAt) : default);
        Assert.Equal(0, Look(Months("Ház|'12/Ft|5", "Ház|'12/Ft|5"), GatherBy.Place).TextNumbers);
    }

    /// <summary>A single number in the first row that could be a year: only what stands around it can tell.</summary>
    [Fact]
    public void TheRentIsNoYear()
    {
        var c = Months("Lakbér|2000/Rezsi|1500", "Lakbér|2000/Étel|900/Rezsi|1700");
        Assert.Equal("|/Lakbér|4000/Étel|900/Rezsi|3200", Both(c, GatherBy.Labels));
        c.Book.History.Undo();
        Assert.Equal("'1. hó'!B1", Look(c, GatherBy.Labels).YearAt);
        Assert.Equal("'1. hó'!B1", Look(c, GatherBy.Place).YearAt);
        c = Months("Lakbér|2000|bank/Rezsi|1500|posta", "Lakbér|2000|bank/Rezsi|1700|posta");
        Assert.Equal("Lakbér|4000|bank/Rezsi|3200|posta", Both(c, GatherBy.Place));
        // Bold, or beside another heading, it is one.
        c = Months("Tétel|2025/alma|5", "Tétel|2025/alma|6/körte|1");
        foreach (var s in c.Book.Sheets.ToList())
        {
            c.Ed.SetStyle(s, [Calc.Range("A1:B1")], new StyleChange { Bold = true });
        }
        Assert.Equal("Tétel|2025/alma|11/körte|1", Both(c, GatherBy.Labels));
        c.Book.History.Undo();
        Assert.Equal("Tétel|2025/alma|11/körte|1", Both(c, GatherBy.Place));
        c.Book.History.Undo();
        Assert.Null(Look(c, GatherBy.Labels).YearAt);
    }

    /// <summary>A row of heads may hold numbers. They are compared like the words, and never added up.</summary>
    [Fact]
    public void HeadsWithNumbersAreComparedByPlace()
    {
        var c = Months("Hely|2024|2025/A|1|2", "Hely|2025|2026/A|5|6");
        List<Sheet> from = [.. c.Book.Sheets];
        Assert.Equal((2, true), Look(c, GatherBy.Place) is var g ? (g.Shifted, g.HasFixed) : default);
        Assert.Equal(GatherBy.Labels, c.Ed.WayToGather(from));
        Assert.Equal("Hely|2024|2025|2026/A|1|7|6", Both(c, GatherBy.Labels));
        c.Book.History.Undo();
        Assert.Equal("Hely||/A|6|8", Both(c, GatherBy.Place));
        c = Months("Tétel|2025|Terv/alma|1|10", "Tétel|2025|Tény/alma|2|20");
        Assert.Equal((1, "C1: 1. hó: Terv; 2. hó: Tény"), Look(c, GatherBy.Place) is var p ? (p.Shifted, p.ShiftedExample) : default);
        Assert.Equal("Tétel|2025|Tény|Terv/alma|3|20|10", Both(c, GatherBy.Labels));
        // An amount on one sheet where another has a head: they do not fit.
        c = Months("Tétel|2025|2026/alma|1|2", "alma|2000|7/körte|3|4");
        Assert.True(Look(c, GatherBy.Place).Shifted > 0);
    }

    [Theory]
    [InlineData(TotalKind.Min, 10, 20, "alma|10/körte|7")]
    [InlineData(TotalKind.Max, -10, -20, "alma|-10/körte|7")]
    [InlineData(TotalKind.Average, 10, 20, "alma|15/körte|7")]
    public void TablesOfASingleRowCountNothingElse(TotalKind kind, int a, int b, string rows)
    {
        var c = Months($"Tétel|Ár/alma|{a}", $"Tétel|Ár/alma|{b}/körte|7");
        c.Ed.MakeTable(c.Book.Sheets[0], Calc.Range("A1:B2"), true);
        Assert.Equal("Tétel|Ár/" + rows, Both(c, GatherBy.Labels, kind));
        // And it may become longer.
        c.Ed.SetInput(c.Book.Sheets[0], 2, 0, "körte");
        c.Ed.SetInput(c.Book.Sheets[0], 2, 1, "7");
        Assert.Equal("Tétel|Ár/" + rows, Table(c.Book.Sheets[2]));
    }

    /// <summary>An error among the names of another list further down does no harm to formulas that look at the rows to come.</summary>
    [Fact]
    public void ErrorsBelowTheListDoNoHarm()
    {
        var c = Months("Tétel|Ár/alma|10/a*|3", "Tétel|Ár/alma|20/a*|4");
        c.Ed.SetInput(c.Book.Sheets[0], 20, 0, "=1/0");
        Assert.Equal("Tétel|Ár/alma|20/a*|4", Both(c, GatherBy.Labels, TotalKind.Max));
    }

    /// <summary>What is known for a total on one sheet is one on the others, too.</summary>
    [Fact]
    public void ATotalIsKnownByItsNameOnTheOtherSheets()
    {
        var c = Months("Tétel|Ár/alma|10/körte|20/Havi összesen|=SZUM(B2:B3)", "Tétel|Ár/alma|5/dió|7/Havi összesen|12");
        Assert.Equal("Tétel|Ár/alma|15/dió|7/körte|20/Összesen|42", Both(c, GatherBy.Labels));
        c.Book.History.Undo();
        Assert.Equal(["Havi összesen"], Look(c, GatherBy.Labels).TotalRows);
        // With a table, whose own row of totals it is.
        c = Months("Tétel|Ár/alma|10/körte|20", "Tétel|Ár/alma|5/dió|7/Mind|12");
        c.Ed.MakeTable(c.Book.Sheets[0], Calc.Range("A1:B3"), true);
        c.Ed.SetTotalsRow(c.Book.Tables[0], true);
        c.Ed.SetInput(c.Book.Sheets[0], 3, 0, "Mind");
        Assert.Equal("Tétel|Ár/alma|15/dió|7/körte|20/Összesen|42", Both(c, GatherBy.Labels));
    }

    /// <summary>Among days a number that is not shown as one is no amount.</summary>
    [Fact]
    public void AColumnOfDaysIsNotAddedUp()
    {
        var c = Months("Nap|Fajta|Ft/2026.01.02|Étel|5/46025|Étel|6/2026.01.04|Bér|7", "Nap|Fajta|Ft/2026.02.02|Étel|1/2026.02.03|Bér|2");
        Assert.Equal("Fajta|Ft/Étel|12/Bér|9", Both(c, GatherBy.Labels));
    }

    /// <summary>An error is seen in the result, and only there where it belongs.</summary>
    [Theory]
    [InlineData(TotalKind.Sum)]
    [InlineData(TotalKind.Average)]
    [InlineData(TotalKind.Count)]
    [InlineData(TotalKind.Max)]
    [InlineData(TotalKind.Min)]
    public void ErrorsAreSeenInTheirRow(TotalKind kind)
    {
        var c = Months("Tétel|Ár/alma|10/a*|3/körte|7", "Tétel|Ár/alma|0/a*|4/körte|8");
        c.Ed.SetInput(c.Book.Sheets[1], 1, 1, "=1/0");
        foreach (var by in Enum.GetValues<GatherBy>())
        {
            var rows = Both(c, by, kind).Split('/');
            Assert.Equal(kind == TotalKind.Count ? "alma|1" : "alma|#DIV", rows[1]);
            Assert.DoesNotContain(rows.Skip(2), r => r.Contains('#') && !r.StartsWith("0!", StringComparison.Ordinal));
            c.Book.History.Undo();
        }
        // An error for a name does no harm to the others.
        c.Ed.SetInput(c.Book.Sheets[1], 1, 0, "=1/0");
        Assert.DoesNotContain("#", Both(c, GatherBy.Labels, kind));
        c.Book.History.Undo();
        Assert.Equal((null, "'2. hó'!A2"), Look(c, GatherBy.Labels) is var bad ? (bad.ErrorAt, bad.BadNameAt) : default);
    }

    [Fact]
    public void NamesMayBeNumbers()
    {
        var c = Months("Kód|Db/101|5/102|3", "Kód|Db/103|7/101|4");
        Assert.Equal("Kód|Db/103|7/101|9/102|3".Split('/').Order(), Both(c, GatherBy.Labels).Split('/').Order());
        c = Months("Név|Ár/alma|5/7|1/7|2", "Név|Ár/7|10/8|20/9|30");
        Assert.Equal("Név|Ár/alma|5/7|13/8|20/9|30", Both(c, GatherBy.Labels));
    }

    /// <summary>A list of one row, and a row without a name: FALSE for "another name" must not count as a number.</summary>
    [Theory]
    [InlineData(TotalKind.Count, "1")]
    [InlineData(TotalKind.Average, "-6")]
    [InlineData(TotalKind.Max, "-6")]
    [InlineData(TotalKind.Min, "-6")]
    [InlineData(TotalKind.Sum, "-6")]
    public void AListOfOneRowCountsNothingElse(TotalKind kind, string result)
    {
        var c = Months("Név|Ár/alma|-5/|-6", "Név|Ár/alma|-7");
        Assert.Equal("|" + result, Both(c, GatherBy.Labels, kind).Split('/')[2]);
    }

    [Fact]
    public void WideListsLoseNoColumn()
    {
        var c = Months("Név|k1|k2/alma|1|2");
        c.Book.History.Run("test", () =>
        {
            for (var i = 1; i <= 366; i++)
            {
                c.Book.Put(c.S, 0, i, new Cell("nap " + i));
                c.Book.Put(c.S, 1, i, new Cell((double)i));
            }
        });
        Assert.Equal("366", Calc.Text(c.Ed.Gather(new GatherPlan([c.S], GatherBy.Labels, TotalKind.Sum, true), "x").ValueAt(1, 366)));
    }

    /// <summary>In a diary the days come first, but it is the kind of thing one wants to know about.</summary>
    [Fact]
    public void ADiaryIsGatheredByWhatComesBack()
    {
        var c = Months("Nap|Fajta|Bolt|Ft/2026.01.02|Étel|Piac|100/2026.01.03|Rezsi|Vízmű|50/2026.01.09|Étel|Kisbolt|10", "Nap|Bolt|Fajta|Ft/2026.02.02|Piac|Étel|1/2026.02.03|Piac|Ruha|2/2026.02.05|Piac|Étel|3");
        List<Sheet> from = [.. c.Book.Sheets];
        Assert.Equal(GatherBy.Labels, c.Ed.WayToGather(from));
        Assert.Equal("Fajta|Ft/Étel|114/Ruha|2/Rezsi|50", Both(c, GatherBy.Labels));
        var plan = new GatherPlan(from, GatherBy.Labels, TotalKind.Sum, true);
        Assert.Equal(("Fajta", "Nap, Fajta, Bolt"), (c.Ed.Gather(plan).NamesFrom, string.Join(", ", c.Ed.Gather(plan).NameColumns)));
        c.Book.History.Undo();
        Assert.Equal("Bolt|Ft/Piac|106/Vízmű|50/Kisbolt|10", Table(c.Ed.Gather(plan with { NamesFrom = "bolt" }, "x")));
        c.Book.History.Undo();
        Assert.Equal("Nap|Ft/46024|100/46025|50/46031|10/46055|1/46056|2/46058|3", Table(c.Ed.Gather(plan with { NamesFrom = "Nap" }, "x")));
    }

    [Fact]
    public void WhatDoesNotBelongTogetherIsSaid()
    {
        var c = Months("Tétel|Ár/alma|10/körte|20", "Tétel|Ár/körte|1/alma|2", "Tétel|Ár/alma|x/körte|5");
        var plan = new GatherPlan([.. c.Book.Sheets], GatherBy.Place, TotalKind.Sum, true);
        var g = c.Ed.Gather(plan);
        Assert.Equal((2, 1), (g.Shifted, g.Mixed));
        Assert.Equal(1, c.Ed.Gather(plan with { By = GatherBy.Labels }).Mixed);
        Assert.Equal("A2: 1. hó: alma; 2. hó: körte", g.ShiftedExample);
        Assert.Equal(GatherBy.Labels, c.Ed.WayToGather(plan.Sheets));
        Assert.Equal("Tétel|Ár/alma|12/körte|26", Both(c, GatherBy.Labels));
        c.Ed.SetInput(c.Book.Sheets[1], 1, 1, "=1/0");
        Assert.Equal("'2. hó'!B2", c.Ed.Gather(plan).ErrorAt);
        Assert.Contains("körte|#DIV/0!", Both(c, GatherBy.Labels));
        // Nothing to go by, nothing to add.
        c = Months("1|2/3|4", "a|b");
        g = c.Ed.Gather(plan with { Sheets = [.. c.Book.Sheets], By = GatherBy.Labels });
        Assert.True(g.IsEmpty);
        Assert.Equal(["1. hó", "2. hó"], g.LeftOut);
        Assert.Equal("refused.gatherNoLabels", Assert.Throws<EditRefusedException>(() => c.Ed.Gather(g_plan(c, GatherBy.Labels), "x")).Key);
        Assert.Equal(["2. hó"], c.Ed.Gather(g_plan(c, GatherBy.Place)).LeftOut);

        static GatherPlan g_plan(Calc c, GatherBy by) => new([.. c.Book.Sheets], by, TotalKind.Sum, true);
    }

    [Fact]
    public void WhatIsThereIsOnlyWrittenOverWhenThatIsWanted()
    {
        var c = Months("Tétel|Ár/alma|10", "Tétel|Ár/alma|20");
        var (plan, to) = (new GatherPlan([.. c.Book.Sheets], GatherBy.Labels, TotalKind.Sum, false), c.Ed.AddSheet(2));
        c.Ed.SetInput(to, 5, 5, "fontos");
        var before = Calc.State(c.Book);
        Assert.Equal("refused.gatherTaken", Assert.Throws<EditRefusedException>(() => c.Ed.Gather(plan, "x", (to, new CellPos(4, 4)))).Key);
        Assert.Equal(1, c.Ed.FilledIn(to, Editor.AreaFor(c.Ed.Gather(plan), new CellPos(4, 4))));
        Assert.Equal("refused.gatherSource", Assert.Throws<EditRefusedException>(() => c.Ed.Gather(plan, "x", (c.S, new CellPos(20, 4)))).Key);
        c.Ed.Merge(to, Calc.Range("A10:B11"), true);
        Assert.Equal("refused.gatherMerged", Assert.Throws<EditRefusedException>(() => c.Ed.Gather(plan, "x", (to, new CellPos(9, 1)))).Key);
        c.Book.History.Undo();
        c.Ed.Protect(to, Permissions.None);
        Assert.StartsWith("refused.protected", Assert.Throws<EditRefusedException>(() => c.Ed.Gather(plan, "x", (to, new CellPos(20, 1)), true)).Key);
        c.Book.History.Undo();
        Assert.Equal(before, Calc.State(c.Book));
        Assert.Same(to, c.Ed.Gather(plan, "x", (to, new CellPos(4, 4)), overwrite: true));
        Assert.Equal("30", Calc.Text(to.ValueAt(5, 5)));
        c.Book.History.Undo();
        Assert.Equal(before, Calc.State(c.Book));
    }

    [Fact]
    public void TheSheetsMeantAreFound()
    {
        var c = Months("Tétel|Ár/alma|10/dió|3", "Tétel|Ár/alma|20/körte|4", "Tétel|Ár/alma|30/szilva|2");
        var other = c.Ed.AddSheet(3, "Autó");
        TogetherTests.Fill(c, other, "A1", "Hónap|Km|Liter/május|500|40");
        c.Ed.AddSheet(4, "Üres");
        Assert.Equal(["1. hó", "2. hó", "3. hó"], c.Ed.SheetsToGather().Select(s => s.Name));
        c.Ed.Gather(new GatherPlan(c.Ed.SheetsToGather(), GatherBy.Labels, TotalKind.Sum, true), "Összesítés");
        // The one that adds them up already is none of them.
        Assert.Equal(["1. hó", "2. hó", "3. hó"], c.Ed.SheetsToGather().Select(s => s.Name));
        c.Ed.SetSheetHidden(c.Book.Sheets[1], true);
        Assert.DoesNotContain("2. hó", c.Ed.SheetsWithNumbers.Select(s => s.Name));
    }

    [Fact]
    public void ItIsRecordedAndPlayedAgain()
    {
        var c = Months("Tétel|Ár/alma|10", "Tétel|Ár/alma|20");
        Recording recording;
        using (var recorder = new Recorder(c.Ed, c.S, default))
        {
            var made = c.Ed.Gather(new GatherPlan([.. c.Book.Sheets], GatherBy.Labels, TotalKind.Sum, true), "Összesítés");
            c.Ed.SetInput(made, 0, 3, "kész");
            var free = c.Ed.AddSheet(3);
            c.Ed.Gather(new GatherPlan([.. c.Book.Sheets.Take(2)], GatherBy.Place, TotalKind.Max, false), "x", (free, new CellPos(2, 2)));
            recording = recorder.ToRecording("Össze")!;
        }
        var expected = c.Book.Sheets.Select(Table).ToList();
        recording = Recording.FromText(recording.ToText(), "r1", "Össze")!;
        Assert.Equal(4, recording.Steps.Count);
        Assert.IsType<GatherStep>(recording.Steps[0]);
        while (c.Book.History.UndoName is "undo.gather" or "undo.addSheet" && c.Book.Sheets.Count > 2 || c.Book.History.UndoName == "undo.type" && c.Book.Sheets.Count > 2)
        {
            c.Book.History.Undo();
        }
        Assert.Equal(2, c.Book.Sheets.Count);
        Assert.True(new Player(c.Ed, recording, c.S, default).PlayAll());
        Assert.Equal(expected, c.Book.Sheets.Select(Table));
    }

    [Fact]
    public void ExcelGetsAValidFile()
    {
        foreach (var kind in GatherPlan.Kinds)
        {
            var c = Months("Tétel|Ár|Db/alma|10|1/a*|20|2", "Tétel|Db|Ár/körte|3|30/'007|4|40", "Tétel|Ár/ barack |60/dió|70");
            List<Sheet> from = [.. c.Book.Sheets];
            // Every kind of comparison: a space that does not break, a subtotal of the same name, an error.
            c.Ed.SetInput(from[2], 3, 0, "alma" + (char)160);
            c.Ed.SetInput(from[2], 3, 1, "5");
            TogetherTests.Fill(c, from[1], "A4", "dió|1|7/dió|2|8/dió|=RÉSZÖSSZEG(9;B4:B5)|=RÉSZÖSSZEG(9;C4:C5)/szilva|3|/szőlő|1|2");
            c.Ed.SetInput(from[1], 6, 2, "=1/0");
            // Tables, one of them with a single row.
            for (var i = 0; i < 2; i++)
            {
                from.Add(c.Ed.AddSheet(from.Count));
                TogetherTests.Fill(c, from[^1], "A1", i == 0 ? "Tétel|Ár/alma|-3" : "Tétel|Ár/alma|-4/a*|5");
                c.Ed.MakeTable(from[^1], new Area(0, 0, 1 + i, 1), true);
            }
            c.Ed.Gather(new GatherPlan(from, GatherBy.Labels, kind, true), "Felirat");
            c.Ed.Gather(new GatherPlan(from, GatherBy.Place, kind, true), "Hely");
            var bytes = XlsxWriter.Write(c.Book, XlsxKind.Workbook, c.S);
            PreservationTests.AssertValid(bytes, "gather-" + kind);
            var again = XlsxReader.Read(bytes, c.Book.Culture);
            Assert.Equal(c.Book.Sheets.Select(Table), again.Sheets.Select(Table));
        }
    }

    [Fact]
    public void TooMuchIsRefusedInWords()
    {
        var c = new Calc();
        c.Book.History.Run("test", () =>
        {
            for (var r = 0; r < 200; r++)
            {
                for (var col = 0; col < 160; col++)
                {
                    c.Book.Put(c.S, r, col, new Cell((double)r));
                }
            }
        });
        var plan = new GatherPlan([c.S], GatherBy.Place, TotalKind.Sum, true);
        Assert.Equal("refused.gatherLive", Assert.Throws<EditRefusedException>(() => c.Ed.Gather(plan, "x")).Key);
        Assert.Equal("199", Calc.Text(c.Ed.Gather(plan with { IsLive = false }, "x").ValueAt(199, 159)));
        // A name of 31 letters on each of 250 sheets does not fit into one formula.
        c = new Calc();
        List<Sheet> many = [c.S];
        for (var i = 1; i < 251; i++)
        {
            many.Add(c.Ed.AddSheet(i, $"Egy nagyon hosszú lapnév {i}"));
        }
        many.ForEach(s => c.Ed.SetInput(s, 0, 0, "1"));
        Assert.Equal("refused.gatherSheets", Assert.Throws<EditRefusedException>(() => c.Ed.Gather(plan with { Sheets = many })).Key);
        Assert.Equal("refused.gatherLong", Assert.Throws<EditRefusedException>(() => c.Ed.Gather(plan with { Sheets = [.. many.Take(250)] }, "x")).Key);
        Assert.Equal("250", Calc.Text(c.Ed.Gather(plan with { Sheets = [.. many.Take(250)], IsLive = false }, "x").ValueAt(0, 0)));
    }

    /// <summary>Lists put together at random, against sums worked out from what they were made of. MATRIX_LONG=seedxrounds for more.</summary>
    [Fact]
    public void AnyListsGiveWhatTheyHold()
    {
        var (seed, rounds) = Environment.GetEnvironmentVariable("MATRIX_LONG")?.Split('x') is [var a, var b] ? (int.Parse(a, CultureInfo.InvariantCulture), int.Parse(b, CultureInfo.InvariantCulture)) : (37, 60);
        string[] names = ["alma", "Alma", "ALMA ", "körte", "a*", "a?", "~", "ab", "'007", "7", "'>5", "'<>", "'=x", "2026.03.01", "igaz", "két  szó", "két szó", "", "ő", "o", "cs", "Összesen", "'-", "1/2"], heads = ["Ár", "Db", "ár", "Ft/hó", "2025", "Kedvezmény%"];
        for (var round = seed * 1000; round < seed * 1000 + rounds; round++)
        {
            var random = new Random(round);
            var c = new Calc("hu-HU");
            var expected = new Dictionary<(string, string), List<double>>();
            var count = random.Next(1, 6);
            var from = new List<Sheet>();
            for (var i = 0; i < count; i++)
            {
                var s = i == 0 ? c.S : c.Ed.AddSheet(i);
                c.Ed.RenameSheet(s, random.Next(3) switch { 0 => $"Lap {i}", 1 => $"L{i}", _ => $"{i}'{i} (hó)" });
                from.Add(s);
                var (top, left) = (random.Next(4), random.Next(3));
                if (top > 1 && random.Next(2) == 0)
                {
                    c.Ed.SetInput(s, 0, left, "Kimutatás " + i);
                }
                var columns = heads.OrderBy(_ => random.Next()).Take(random.Next(1, 4)).DistinctBy(h => h.ToUpperInvariant()).Select(h => h.Replace("2025", "Év", StringComparison.Ordinal)).ToList();
                c.Ed.SetInput(s, top, left, "Név");
                for (var j = 0; j < columns.Count; j++)
                {
                    c.Ed.SetInput(s, top, left + 1 + j, columns[j]);
                }
                var rows = random.Next(1, 9);
                for (var r = 1; r <= rows; r++)
                {
                    // The first two rows have texts and numbers, so that it is clear what is the list.
                    var name = r == 1 ? "alma" : names[random.Next(names.Length)];
                    c.Ed.SetInput(s, top + r, left, name);
                    for (var j = 0; j < columns.Count; j++)
                    {
                        if (r > 1 && random.Next(5) == 0 && !(name.Length == 0 && j == 0))
                        {
                            continue;
                        }
                        var number = random.Next(-500, 5000) / 4.0;
                        c.Ed.SetInput(s, top + r, left + 1 + j, number.ToString(c.Book.Culture));
                        if (name == "Összesen")
                        {
                            // It adds up others, whatever it says.
                            continue;
                        }
                        var key = (Key(s.ValueAt(top + r, left)), columns[j].ToUpperInvariant());
                        (expected.TryGetValue(key, out var list) ? list : expected[key] = []).Add(number);
                    }
                }
                if (random.Next(4) == 0)
                {
                    c.Ed.MakeTable(s, new Area(top, left, top + rows, left + columns.Count), true);
                }
                else if (random.Next(3) == 0)
                {
                    c.Ed.SetInput(s, top + rows + 1, left, "Összesen");
                    for (var j = 0; j < columns.Count; j++)
                    {
                        c.Ed.SetInput(s, top + rows + 1, left + 1 + j, $"=SZUM({A1.Range(new Area(top + 1, left + 1 + j, top + rows, left + 1 + j))})");
                    }
                }
                else if (random.Next(3) == 0)
                {
                    // Something else below it, with the same names.
                    TogetherTests.Fill(c, s, A1.Cell(top + rows + 3, left), "alma|99999");
                }
            }
            var kind = GatherPlan.Kinds[random.Next(5)];
            var before = Calc.State(c.Book);
            foreach (var live in (bool[])[false, true])
            {
                var made = c.Ed.Gather(new GatherPlan(from, GatherBy.Labels, kind, live), "Együtt");
                var used = made.UsedArea;
                var found = new Dictionary<(string, string), string>();
                for (var r = 1; r <= used.Row2; r++)
                {
                    for (var col = 1; col <= used.Col2; col++)
                    {
                        found[(Key(made.ValueAt(r, 0)), made.ValueAt(0, col).Text.ToUpperInvariant())] = Calc.Text(made.ValueAt(r, col));
                    }
                }
                foreach (var (key, numbers) in expected)
                {
                    var result = kind switch { TotalKind.Sum => numbers.Sum(), TotalKind.Average => numbers.Average(), TotalKind.Count => numbers.Count, TotalKind.Max => numbers.Max(), _ => numbers.Min() };
                    {
                        Assert.True(found.TryGetValue(key, out var text) && text == Calc.Text(CellValue.Of(result)), $"round {round}, {kind}, live {live}, {key}: {text}, not {result}\n{Table(made)}\n{string.Join("\n", from.Select(f => f.Name + ": " + Table(f)))}");
                    }
                }
                foreach (var (key, text) in found.Where(f => f.Key.Item1 == "tÖSSZESEN"))
                {
                    var sums = expected.Where(e => e.Key.Item2 == key.Item2).Sum(e => kind == TotalKind.Count ? e.Value.Count : e.Value.Sum());
                    Assert.True(text == Calc.Text(CellValue.Of(sums)), $"round {round}, live {live}: the total of {key.Item2} is {text}, not {sums}\n{Table(made)}");
                }
                foreach (var (key, text) in found.Where(f => !expected.ContainsKey(f.Key) && f.Key.Item1 != "tÖSSZESEN"))
                {
                    Assert.True(text is "" or "0", $"round {round}: {key} {text}");
                }
                c.Book.History.Undo();
                Assert.Equal(before, Calc.State(c.Book));
            }
        }
        output.WriteLine($"{rounds} rounds");

        static string Key(CellValue v) => v.IsNumber ? "n" + v.Number.ToString("R", CultureInfo.InvariantCulture) : v.IsBool ? "b" + v.Bool : "t" + string.Join(' ', v.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToUpper(CultureInfo.GetCultureInfo("hu-HU"));
    }

    /// <summary>Measured by themselves: other tests at the same time would be measured, too.</summary>
    [Trait("Category", "Speed")]
    [Collection(nameof(SpeedTests))]
    public class Speed(ITestOutputHelper output)
    {
        private static Calc Large(int sheets, int rows, int names)
        {
            var c = new Calc("hu-HU");
            var all = Enumerable.Range(0, sheets).Select(i => i == 0 ? c.S : c.Ed.AddSheet(i)).ToList();
            var day = c.Book.Styles.With(0, new StyleChange { Format = "yyyy\\.mm\\.dd" });
            c.Book.History.Run("test", () =>
            {
                foreach (var s in all)
                {
                    foreach (var (text, i) in new[] { "Nap", "Fajta", "Ft", "Db" }.Select((t, i) => (t, i)))
                    {
                        c.Book.Put(s, 0, i, new Cell(text));
                    }
                    for (var r = 1; r <= rows; r++)
                    {
                        c.Book.Put(s, r, 0, new Cell((double)(46000 + r % 365), null, day));
                        c.Book.Put(s, r, 1, new Cell("fajta " + r % names));
                        c.Book.Put(s, r, 2, new Cell((double)(r % 1000)));
                        c.Book.Put(s, r, 3, new Cell((double)(r % 7)));
                    }
                }
            });
            return c;
        }

        [Fact]
        public void ManyAndLongSheetsAreGatheredSoon()
        {
            foreach (var (sheets, rows, names) in Environment.GetEnvironmentVariable("MATRIX_LONG") is null ? new[] { (12, 1000, 60), (3, 12_000, 50) } : [(12, 3000, 100), (3, 100_000, 50)])
            {
                var c = Large(sheets, rows, names);
                List<Sheet> from = [.. c.Book.Sheets];
                var clock = System.Diagnostics.Stopwatch.StartNew();
                Assert.Equal(sheets, c.Ed.SheetsToGather().Count);
                Assert.Equal(GatherBy.Place, c.Ed.WayToGather(from));
                var looked = clock.ElapsedMilliseconds;
                foreach (var kind in GatherPlan.Kinds)
                {
                    if (kind is TotalKind.Max or TotalKind.Min && names * 2L * rows * sheets > 5_000_000)
                    {
                        // It would take too long after every change, and is not done.
                        Assert.Equal("refused.gatherLive", Assert.Throws<EditRefusedException>(() => c.Ed.Gather(new GatherPlan(from, GatherBy.Labels, kind, true))).Key);
                        continue;
                    }
                    clock.Restart();
                    var plan = new GatherPlan(from, GatherBy.Labels, kind, true);
                    var made = c.Ed.Gather(plan, "Ö");
                    var live = clock.ElapsedMilliseconds;
                    var done = c.Ed.Gather(plan with { IsLive = false }, "Ö");
                    Assert.Equal(Table(done), Table(made));
                    output.WriteLine($"{sheets} sheets of {rows} rows, {names} names, {kind}: looked at {looked} ms, with formulas {live} ms, finished {clock.ElapsedMilliseconds - live} ms");
                    Assert.True(live < 15_000, $"{live} ms");
                    clock.Restart();
                    c.Ed.SetInput(from[1], 5, 2, "123456");
                    output.WriteLine($"  a number changed: {clock.ElapsedMilliseconds} ms");
                    Assert.True(clock.ElapsedMilliseconds < 9000, $"changed: {clock.ElapsedMilliseconds} ms");
                    c.Book.History.Undo();
                    c.Book.History.Undo();
                    c.Book.History.Undo();
                }
                clock.Restart();
                c.Ed.SetTogether(from);
                c.Ed.OnEach(from[0], Area.Of(0, 0), s => c.Ed.InsertRows(s, 5, 2));
                output.WriteLine($"  rows put in on all: {clock.ElapsedMilliseconds} ms");
                Assert.True(clock.ElapsedMilliseconds < 15_000);
                clock.Restart();
                Assert.Empty(c.Ed.OtherContentIn(from[0], [new Area(0, 0, A1.MaxRows - 1, 3)]));
                Assert.True(clock.ElapsedMilliseconds < 3000);
            }
        }
    }
}
