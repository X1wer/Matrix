// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Matrix.Sheets.Pivots;
using Matrix.Sheets.Slicers;
using Xunit;
using static Matrix.Tests.PivotTests;

namespace Matrix.Tests;

/// <summary>Slicers and timelines: made here, pressed, refreshed, shared, taken away. How they behave in files of Excel is measured by <see cref="ExcelSlicerTests"/>.</summary>
public class SlicerTests
{
    private const string List = "Nap|Bolt|Fajta|Ár/2026.01.05|Piac|étel|10/2026.01.20|Kert|virág|30/2026.02.10|Piac|étel|20/2026.02.11|Gáz|autó|40/2026.04.01|Piac|virág|60/2026.05.15|Gáz|autó|40/2026.05.16|||5";

    private static readonly DrawingPlace There = new(new CellPos(1, 8), (0, 0), new CellPos(14, 11), (0, 0), (5_000_000, 200_000), (2_000_000, 2_500_000));

    private static Calc Start() => new Calc("hu-HU").Fill("A1", List);

    private static (Calc C, TableInfo Table) WithTable()
    {
        var c = Start();
        return (c, c.Ed.MakeTable(c.S, Calc.Range("A1:D8"), true));
    }

    private static PivotTable WithPivot(Calc c, PivotPlan? plan = null) =>
        c.Ed.AddPivot(c.Ed.PivotSourceOf(c.Ed.ListAt(c.Book.Sheets[0], Area.Of(1, 1))), plan ?? new PivotPlan { Rows = [new PivotBy(1)], Values = [new PivotAsk(3)] }, "Kimutatás").Table;

    private static Slicer Named(Workbook book, string name) => Assert.Single(book.Slicers.All, s => s.Name == name);

    /// <summary>The items: chosen ones in brackets, those without data with a wave.</summary>
    private static string Items(Editor ed, string name) => string.Join(" ", ed.SliceItems(Named(ed.Book, name).Cache).Select(i => (i.HasData ? "" : "~") + (i.IsOn ? $"[{(i.IsBlank ? "()" : i.Name)}]" : i.IsBlank ? "()" : i.Name)));

    private static string Shown(Sheet sheet) => string.Join(",", Enumerable.Range(1, 7).Where(r => !sheet.Cells.Props(r).Hidden).Select(r => r + 1));

    private static PivotTable Table(Workbook book, string name) => Assert.Single(book.Sheets.SelectMany(s => s.Pivots.All), t => t.Name == name);

    /// <summary>Excel keeps a name for every slicer. Without it, or with another one, the whole file is damaged for it.</summary>
    [Fact]
    public void ItsNameStaysAsLongAsItIsThere()
    {
        var (c, table) = WithTable();
        c.Ed.AddSlicer(table, "Bolt", There);
        var name = Assert.Single(c.Book.Names, c.Ed.IsOfSlicer);
        Assert.Equal("#N/A", name.Text);
        var before = Calc.State(c.Book);
        foreach (var act in new Action[] { () => c.Ed.SetName(name, "Más", null, c.S, default), () => c.Ed.SetName(name, name.Name, "5", c.S, default), () => c.Ed.DefineName(name.Name, c.S, Calc.Range("A1")), () => c.Ed.DeleteName(name, c.S) })
        {
            Assert.Equal("refused.nameOfSlicer", Assert.Throws<EditRefusedException>(act).Key);
        }
        Assert.Equal("refused.nameTaken", Assert.Throws<EditRefusedException>(() => c.Ed.SetName(null, name.Name, "5", c.S, default)).Key);
        Assert.Equal(before, Calc.State(c.Book));
        // Others may use it.
        c.Ed.SetName(null, "Más", "=" + name.Name, c.S, default);
        c.Ed.DeleteSlicer(c.Book.Slicers.All.First());
        Assert.DoesNotContain(c.Book.Names, n => n.Name == name.Name);
    }

    /// <summary>Saved, read again and still the same; the file for Excel is kept by the check.</summary>
    private static (Workbook Book, Editor Ed) Again(Workbook book)
    {
        var (now, ed) = Open(Saved(book));
        Assert.Equal(book.Slicers.All.Select(s => (s.Name, s.Caption, s.Cache.Field, Items(new Editor(book), s.Name))), now.Slicers.All.Select(s => (s.Name, s.Caption, s.Cache.Field, Items(ed, s.Name))));
        foreach (var t in now.Sheets.SelectMany(s => s.Pivots.All))
        {
            Assert.Equal("", Reason(ed, t));
        }
        return (now, ed);
    }

    /// <summary>A number beside days stays a number in the slicer, whether the table shows the column or not, and also in the file opened again.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NumbersBesideDaysAreCalledNumbers(bool isShown)
    {
        var c = new Calc("hu-HU").Fill("A1", "Mikor|Bolt|Ár/12|Piac|1/2026.03.04|Kert|2/szöveg|Piac|3/2026.03.05|Kert|4");
        var table = c.Ed.AddPivot(c.Ed.PivotSourceOf(c.Ed.ListAt(c.S, Area.Of(1, 1))), new PivotPlan { Rows = [new PivotBy(isShown ? 0 : 1)], Values = [new PivotAsk(2)] }, "Kimutatás").Table;
        c.Ed.AddSlicer(table, "Mikor", false, There);
        string Names(Editor ed) => string.Join("|", ed.SliceItems(Named(ed.Book, "Mikor").Cache).Select(i => i.Name).Order(StringComparer.Ordinal));
        var names = Names(c.Ed);
        Assert.Contains("12", names.Split('|'));
        Assert.DoesNotContain("1900", names);
        Assert.Equal(2, names.Split('|').Count(n => n.StartsWith("2026", StringComparison.Ordinal)));
        c.Ed.Slice(Named(c.Book, "Mikor"), ["12", "szöveg"]);
        Assert.Equal(["12", "szöveg"], c.Ed.SliceItems(Named(c.Book, "Mikor").Cache).Where(i => i.IsOn).Select(i => i.Name).Order(StringComparer.Ordinal));
        Assert.Equal(names, Names(c.Ed));
        var (_, ed) = Again(c.Book);
        Assert.Equal(names, Names(ed));
    }

    // ---- Tables ----

    [Fact]
    public void ASlicerOfATableIsItsFilter()
    {
        var (c, table) = WithTable();
        Assert.Equal("Bolt", c.Ed.AddSlicer(table, "Bolt", There));
        Assert.Equal("[Gáz] [Kert] [Piac] [()]", Items(c.Ed, "Bolt"));
        c.Ed.Slice(Named(c.Book, "Bolt"), ["Piac"]);
        Assert.Equal(("2,4,6", "Gáz Kert [Piac] ()"), (Shown(c.S), Items(c.Ed, "Bolt")));
        // Another one: what it has nothing of any more stands at its end.
        c.Ed.AddSlicer(c.Book.Tables[0], "Fajta", There);
        Assert.Equal("[étel] [virág] ~[autó] ~[()]", Items(c.Ed, "Fajta"));
        c.Ed.Slice(Named(c.Book, "Fajta"), ["étel"]);
        Assert.Equal(("2,4", "[Piac] ~Gáz ~Kert ~()"), (Shown(c.S), Items(c.Ed, "Bolt")));
        var (book, ed) = Again(c.Book);
        ed.Slice(Named(book, "Bolt"), ["", "Gáz"]);
        Assert.Equal("", Shown(book.Sheets[0]));
        ed.Slice(Named(book, "Fajta"), null);
        Assert.Equal("5,7,8", Shown(book.Sheets[0]));
        // The ordinary filter and the slicer are the same thing.
        ed.ShowAll(book.Sheets[0]);
        Assert.Equal("[Gáz] [Kert] [Piac] [()]", Items(ed, "Bolt"));
        Again(book);
    }

    [Fact]
    public void AllChosenIsNoFilter()
    {
        var (c, table) = WithTable();
        c.Ed.AddSlicer(table, "Bolt", There);
        c.Ed.Slice(Named(c.Book, "Bolt"), ["Piac"]);
        c.Ed.Slice(Named(c.Book, "Bolt"), ["Piac", "GÁZ", "Kert", ""]);
        Assert.DoesNotContain(c.Book.Tables[0].Filter!.Elements(), e => e.Name.LocalName == "filterColumn");
        Assert.Equal("slicer.nothing", Assert.Throws<EditRefusedException>(() => c.Ed.Slice(Named(c.Book, "Bolt"), ["Nincs"])).Key);
    }

    [Fact]
    public void DaysOfATableAreFilteredAsExcelWritesIt()
    {
        var (c, table) = WithTable();
        c.Ed.AddSlicer(table, "Nap", There);
        var names = c.Ed.SliceItems(Named(c.Book, "Nap").Cache).Select(i => i.Name).ToList();
        Assert.Equal(7, names.Count);
        c.Ed.Slice(Named(c.Book, "Nap"), [names[2], names[5]]);
        Assert.Equal("4,7", Shown(c.S));
        var days = c.Book.Tables[0].Filter!.Descendants().Where(e => e.Name.LocalName == "dateGroupItem").Select(e => $"{e.Attribute("year")!.Value}-{e.Attribute("month")!.Value}-{e.Attribute("day")!.Value}").Order();
        Assert.Equal(["2026-2-10", "2026-5-15"], days);
        Again(c.Book);
    }

    [Fact]
    public void ATableWithoutFilterButtonsGetsThem()
    {
        var (c, table) = WithTable();
        c.Ed.ToggleFilter(c.S, table.Area);
        Assert.Null(c.Book.Tables[0].Filter);
        c.Ed.AddSlicer(c.Book.Tables[0], "Bolt", There);
        Assert.Equal("[Gáz] [Kert] [Piac] [()]", Items(c.Ed, "Bolt"));
        c.Ed.Slice(Named(c.Book, "Bolt"), ["Kert"]);
        Assert.Equal("3", Shown(c.S));
        Again(c.Book);
    }

    [Fact]
    public void ItFollowsItsTable()
    {
        var (c, table) = WithTable();
        c.Ed.AddSlicer(table, "Bolt", There);
        c.Ed.AddSlicer(c.Book.Tables[0], "Fajta", There);
        c["B1"] = "Hol";
        Assert.Equal("Hol", Named(c.Book, "Bolt").Cache.Field);
        c.Ed.InsertCols(c.S, 0, 1);
        Assert.Equal("[Gáz] [Kert] [Piac] [()]", Items(c.Ed, "Bolt"));
        c.Ed.DeleteCols(c.S, 2, 1);
        Assert.Equal(["Fajta"], c.Book.Slicers.All.Select(s => s.Name));
        Assert.Single(Drawing.Of(c.S));
        c.Book.History.Undo();
        Assert.Equal(2, c.Book.Slicers.All.Count());
        c.Ed.MakePlain(c.Book.Tables[0], true);
        Gone(c.Book);
        c.Book.History.Undo();
        Assert.Equal(2, c.Book.Slicers.All.Count());
        Again(c.Book);
    }

    /// <summary>No window, no cache, no name and no part of a slicer is left.</summary>
    private static void Gone(Workbook book)
    {
        Assert.Empty(book.Slicers.Caches);
        Assert.Empty(book.Slicers.All);
        Assert.DoesNotContain(book.Names, n => n.Name.StartsWith("Szeletel", StringComparison.Ordinal) || n.Name.StartsWith("Nat", StringComparison.Ordinal));
        Assert.DoesNotContain(book.Sheets.SelectMany(Drawing.Of), d => d.Kind == DrawingKind.Slicer);
        var file = OoxmlPackage.Read(Saved(book));
        Assert.DoesNotContain(file.PartNames, p => p.Contains("slicer", StringComparison.OrdinalIgnoreCase) || p.Contains("timeline", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain("licer", file.Xml(file.MainPart!)!.ToString());
        Assert.DoesNotContain("imeline", file.Xml(file.MainPart!)!.ToString());
    }

    [Fact]
    public void DeletingItLeavesTheFilter()
    {
        var (c, table) = WithTable();
        c.Ed.AddSlicer(table, "Bolt", There);
        c.Ed.Slice(Named(c.Book, "Bolt"), ["Kert"]);
        c.Ed.DeleteDrawing(c.S, Assert.Single(Drawing.Of(c.S)));
        Gone(c.Book);
        Assert.Equal("3", Shown(c.S));
        c.Book.History.Undo();
        Assert.Equal("[Kert] Gáz Piac ()".Split(' ').Order(), Items(c.Ed, "Bolt").Split(' ').Order());
    }

    [Fact]
    public void ACopiedOrDeletedSheet()
    {
        var (c, table) = WithTable();
        c.Ed.AddSlicer(table, "Bolt", There);
        var (copy, incomplete) = c.Ed.DuplicateSheet(c.S);
        Assert.True(incomplete);
        Assert.Empty(c.Book.Slicers.On(copy));
        Again(c.Book);
        c.Ed.DeleteSheet(c.S);
        Gone(c.Book);
        c.Book.History.Undo();
        Assert.Equal("[Gáz] [Kert] [Piac] [()]", Items(c.Ed, "Bolt"));
    }

    // ---- Pivot tables ----

    [Fact]
    public void ASlicerOfAColumnThatIsNotShown()
    {
        var c = Start();
        var pivot = WithPivot(c);
        Assert.Equal("Fajta", c.Ed.AddSlicer(pivot, "Fajta", false, There));
        Assert.Equal("[autó] [étel] [virág] [()]", Items(c.Ed, "Fajta"));
        c.Ed.Slice(Named(c.Book, "Fajta"), ["virág"]);
        Assert.Equal("Bolt|Összeg / Ár\nKert|30\nPiac|60\nVégösszeg|90", Picture(pivot.Sheet).Trim('\n'));
        var (book, ed) = Again(c.Book);
        // New data: a new kind stays out of sight, and what is chosen stays chosen.
        ed.SetInput(book.Sheets[0], 8, 0, "2026.06.01");
        ed.SetInput(book.Sheets[0], 8, 1, "Gáz");
        ed.SetInput(book.Sheets[0], 8, 2, "könyv");
        ed.SetInput(book.Sheets[0], 8, 3, "7");
        ed.SetInput(book.Sheets[0], 5, 3, "61");
        var done = ed.RefreshPivot(Only(book));
        Assert.Equal(["könyv"], done.Unseen);
        Assert.Equal("Bolt|Összeg / Ár\nKert|30\nPiac|61\nVégösszeg|91", Picture(Only(book).Sheet).Trim('\n'));
        Assert.Equal("autó étel könyv [virág] ()", Items(ed, "Fajta"));
        ed.Slice(Named(book, "Fajta"), ["könyv", ""]);
        Assert.Equal("Bolt|Összeg / Ár\nGáz|7\n(üres)|5\nVégösszeg|12", Picture(Only(book).Sheet).Trim('\n'));
        ed.Slice(Named(book, "Fajta"), null);
        Assert.Equal("[autó] [étel] [könyv] [virág] [()]", Items(ed, "Fajta"));
        Again(book);
    }

    [Fact]
    public void WhenTheChosenOnesGoAllAreShown()
    {
        var c = Start();
        var pivot = WithPivot(c);
        c.Ed.AddSlicer(pivot, "Fajta", false, There);
        c.Ed.Slice(Named(c.Book, "Fajta"), ["virág"]);
        c["C3"] = "étel";
        c["C6"] = "étel";
        c.Ed.RefreshPivot(Only(c.Book));
        Assert.Equal("[autó] [étel] [()] ~[virág]", Items(c.Ed, "Fajta"));
        Assert.EndsWith("\nVégösszeg|205", Picture(c.Book.Sheets[1]).Trim('\n'));
        Again(c.Book);
    }

    [Fact]
    public void ItSurvivesAnotherArrangement()
    {
        var c = Start();
        var pivot = WithPivot(c);
        c.Ed.AddSlicer(pivot, "Fajta", false, There);
        c.Ed.Slice(Named(c.Book, "Fajta"), ["virág", "étel"]);
        c.Ed.AddSlicer(Only(c.Book), "Nap", true, There);
        c.Ed.SliceDays(Named(c.Book, "Nap"), (Day("2026.01.01"), Day("2026.03.31")));
        const string First = "Bolt|Összeg / Ár\nKert|30\nPiac|30\nVégösszeg|60";
        Assert.Equal(First, Picture(Only(c.Book).Sheet).Trim('\n'));
        var (book, ed) = Again(c.Book);
        // By month: the days themselves stay in the data beside the months, for the timeline goes by them.
        var plan = ed.PlanOf(Only(book), ed.SourceOf(Only(book)))!;
        Assert.Empty(plan.Hidden);
        ed.ChangePivot(Only(book), plan with { Rows = [new PivotBy(0, PivotUnit.Months)] });
        Assert.Equal("Év|Hónap|Összeg / Ár\n2026|január|40\n|február|20\n2026 összesen||60\nVégösszeg||60", Picture(Only(book).Sheet).Trim('\n'));
        Assert.Equal(["Fajta", "Nap"], book.Slicers.All.Select(s => s.Name).Order());
        (book, ed) = Again(book);
        ed.SliceDays(Named(book, "Nap"), (Day("2026.02.01"), Day("2026.04.30")));
        Assert.Equal("Év|Hónap|Összeg / Ár\n2026|február|20\n|április|60\n2026 összesen||80\nVégösszeg||80", Picture(Only(book).Sheet).Trim('\n'));
        // The sliced column itself, and back.
        ed.ChangePivot(Only(book), ed.PlanOf(Only(book), ed.SourceOf(Only(book)))! with { Rows = [new PivotBy(2)] });
        Assert.Equal("Fajta|Összeg / Ár\nétel|20\nvirág|60\nVégösszeg|80", Picture(Only(book).Sheet).Trim('\n'));
        ed.SliceDays(Named(book, "Nap"), null);
        ed.Slice(Named(book, "Fajta"), null);
        ed.ChangePivot(Only(book), ed.PlanOf(Only(book), ed.SourceOf(Only(book)))! with { Rows = [new PivotBy(1)] });
        Assert.Equal("Bolt|Összeg / Ár\nGáz|80\nKert|30\nPiac|90\n(üres)|5\nVégösszeg|205", Picture(Only(book).Sheet).Trim('\n'));
        Again(book);
    }

    [Fact]
    public void ATimelineBesideMonths()
    {
        var c = Start();
        var pivot = WithPivot(c, new PivotPlan { Rows = [new PivotBy(0, PivotUnit.Months)], Columns = [new PivotBy(1)], Values = [new PivotAsk(3)] });
        var before = Picture(pivot.Sheet);
        Assert.Contains(c.Ed.SliceFields(pivot), f => f is { Name: "Nap", HasDays: true });
        c.Ed.AddSlicer(pivot, "Nap", true, There);
        Assert.Equal(before, Picture(Only(c.Book).Sheet));
        c.Ed.SliceDays(Named(c.Book, "Nap"), (Day("2026.01.10"), Day("2026.02.10")));
        Assert.Equal("Összeg / Ár||Bolt\nÉv|Hónap|Kert|Piac|Végösszeg\n2026|január|30||30\n|február||20|20\n2026 összesen||30|20|50\nVégösszeg||30|20|50", Picture(Only(c.Book).Sheet).Trim('\n'));
        var (book, ed) = Again(c.Book);
        // The panel can still arrange it, and nothing is left of the old copy of the data.
        Assert.NotNull(ed.PlanOf(Only(book), ed.SourceOf(Only(book))));
        Assert.Single(OoxmlPackage.Read(Saved(book)).PartNames, p => p.Contains("pivotCacheDefinition", StringComparison.Ordinal) && !p.Contains("_rels", StringComparison.Ordinal));
        ed.SliceDays(Named(book, "Nap"), null);
        Assert.Equal(before, Picture(Only(book).Sheet));
    }

    private static double Day(string text) => Serial.From(DateTime.Parse(text, Hu));

    [Fact]
    public void ATimeline()
    {
        var c = Start();
        var pivot = WithPivot(c);
        Assert.Equal("slicer.noDays", Assert.Throws<EditRefusedException>(() => c.Ed.AddSlicer(pivot, "Fajta", true, There)).Key);
        c.Ed.AddSlicer(pivot, "Nap", true, There);
        var line = Named(c.Book, "Nap");
        Assert.True(line.IsTimeline);
        Assert.Null(line.Cache.Chosen);
        Assert.Equal((Day("2026.01.01"), Day("2026.12.31")), line.Cache.Bounds);
        c.Ed.SliceDays(line, (Day("2026.02.11"), Day("2026.05.15")));
        Assert.Equal("Bolt|Összeg / Ár\nGáz|80\nPiac|60\nVégösszeg|140", Picture(Only(c.Book).Sheet).Trim('\n'));
        Again(c.Book);
        // Nothing at all: headings and an empty total, as in Excel.
        c.Ed.SliceDays(Named(c.Book, "Nap"), (Day("2026.08.01"), Day("2026.08.31")));
        Assert.Equal("Bolt|Összeg / Ár\nVégösszeg", Picture(Only(c.Book).Sheet).Trim('\n'));
        var (book, ed) = Again(c.Book);
        // A later year in the list makes the timeline longer.
        ed.SetInput(book.Sheets[0], 6, 0, "2027.03.01");
        ed.SliceDays(Named(book, "Nap"), (Day("2027.03.01"), Day("2027.03.01")));
        ed.RefreshPivot(Only(book));
        Assert.Equal((Day("2026.01.01"), Day("2027.12.31")), Named(book, "Nap").Cache.Bounds);
        Assert.Equal("Bolt|Összeg / Ár\nGáz|40\nVégösszeg|40", Picture(Only(book).Sheet).Trim('\n'));
        ed.SetSlicerLook(Named(book, "Nap"), new SlicerLook { Level = TimeLevel.Quarters, Caption = "Mikor" });
        Assert.Equal((TimeLevel.Quarters, "Mikor"), (Named(book, "Nap").Level, Named(book, "Nap").Caption));
        Again(book);
        ed.DeletePivot(Only(book));
        Gone(book);
    }

    [Fact]
    public void WithoutTheSlicerNothingIsLeftOutUnseen()
    {
        var c = Start();
        c.Ed.AddSlicer(WithPivot(c), "Fajta", false, There);
        c.Ed.AddSlicer(Only(c.Book), "Nap", true, There);
        c.Ed.AddSlicer(Only(c.Book), "Bolt", false, There);
        c.Ed.Slice(Named(c.Book, "Fajta"), ["virág", "étel"]);
        c.Ed.SliceDays(Named(c.Book, "Nap"), (Day("2026.01.01"), Day("2026.03.31")));
        c.Ed.Slice(Named(c.Book, "Bolt"), ["Kert"]);
        Assert.Equal("Bolt|Összeg / Ár\nKert|30\nVégösszeg|30", Picture(Only(c.Book).Sheet).Trim('\n'));
        // The column the table shows stays filtered: the panel of the table tells, and can change it.
        c.Ed.DeleteSlicer(Named(c.Book, "Bolt"));
        Assert.Equal("Bolt|Összeg / Ár\nKert|30\nVégösszeg|30", Picture(Only(c.Book).Sheet).Trim('\n'));
        c.Ed.ChangePivot(Only(c.Book), c.Ed.PlanOf(Only(c.Book), c.Ed.SourceOf(Only(c.Book)))! with { Hidden = new Dictionary<PivotBy, IReadOnlySet<string>>() });
        Assert.Equal("Bolt|Összeg / Ár\nKert|30\nPiac|30\nVégösszeg|60", Picture(Only(c.Book).Sheet).Trim('\n'));
        c.Ed.DeleteSlicer(Named(c.Book, "Nap"));
        Assert.Equal("Bolt|Összeg / Ár\nKert|30\nPiac|90\nVégösszeg|120", Picture(Only(c.Book).Sheet).Trim('\n'));
        c.Ed.DeleteSlicer(Named(c.Book, "Fajta"));
        Assert.Equal("Bolt|Összeg / Ár\nGáz|80\nKert|30\nPiac|90\n(üres)|5\nVégösszeg|205", Picture(Only(c.Book).Sheet).Trim('\n'));
        Gone(c.Book);
        Assert.Equal("", Reason(c.Ed, Only(c.Book)));
    }

    [Fact]
    public void AFilterAboveTheTable()
    {
        var c = Start();
        var pivot = WithPivot(c, new PivotPlan { Rows = [new PivotBy(1)], Filters = [new PivotBy(2)], Values = [new PivotAsk(3)] });
        c.Ed.AddSlicer(pivot, "Fajta", false, There);
        c.Ed.Slice(Named(c.Book, "Fajta"), ["virág"]);
        Assert.Equal("Fajta|virág\n\nBolt|Összeg / Ár\nKert|30\nPiac|60\nVégösszeg|90", Picture(Only(c.Book).Sheet).Trim('\n'));
        c.Ed.Slice(Named(c.Book, "Fajta"), ["virág", "autó"]);
        Assert.StartsWith("Fajta|(Több tétel)\n", Picture(Only(c.Book).Sheet).Trim('\n'));
        Again(c.Book);
        // What is chosen in the panel is chosen in the slicer as well.
        var plan = c.Ed.PlanOf(Only(c.Book), c.Ed.SourceOf(Only(c.Book)))!;
        c.Ed.ChangePivot(Only(c.Book), plan with { Hidden = new Dictionary<PivotBy, IReadOnlySet<string>> { [new PivotBy(2)] = new HashSet<string> { "virág", "autó", "(üres)" } } });
        Assert.Equal("autó [étel] virág ()", Items(c.Ed, "Fajta"));
        Again(c.Book);
    }

    // ---- One for several ----

    [Fact]
    public void OneSlicerForSeveralTables()
    {
        var c = Start();
        var first = WithPivot(c).Name;
        // This one puts the days together in the old way, in the field of the days itself.
        var second = WithPivot(c, new PivotPlan { Rows = [new PivotBy(0, PivotUnit.Months)], Values = [new PivotAsk(3)] }).Name;
        c.Ed.AddSlicer(Table(c.Book, first), "Fajta", false, There);
        c.Ed.Slice(Named(c.Book, "Fajta"), ["virág"]);
        Assert.Equal([(first, true), (second, false)], c.Ed.SliceTables(Named(c.Book, "Fajta").Cache).Select(t => (t.Table.Name, t.IsOn)).OrderBy(t => t.Name));
        c.Ed.ConnectSlicer(Named(c.Book, "Fajta"), [Table(c.Book, first), Table(c.Book, second)]);
        const string Flowers = "Év|Hónap|Összeg / Ár\n2026|január|30\n|április|60\n2026 összesen||90\nVégösszeg||90";
        Assert.Equal(Flowers, Picture(Table(c.Book, second).Sheet).Trim('\n'));
        Assert.Equal(Table(c.Book, first).CachePart, Table(c.Book, second).CachePart);
        Assert.Single(OoxmlPackage.Read(Saved(c.Book)).PartNames, p => p.Contains("pivotCacheRecords", StringComparison.Ordinal) && !p.Contains("_rels", StringComparison.Ordinal));
        var (book, ed) = Again(c.Book);
        ed.Slice(Named(book, "Fajta"), ["autó", "étel"]);
        Assert.Equal("Bolt|Összeg / Ár\nGáz|80\nPiac|30\nVégösszeg|110", Picture(Table(book, first).Sheet).Trim('\n'));
        Assert.Equal("Év|Hónap|Összeg / Ár\n2026|január|10\n|február|60\n|május|40\n2026 összesen||110\nVégösszeg||110", Picture(Table(book, second).Sheet).Trim('\n'));
        // One of them arranged anew stays with the others.
        ed.ChangePivot(Table(book, second), ed.PlanOf(Table(book, second), ed.SourceOf(Table(book, second)))! with { Rows = [new PivotBy(2)] });
        Assert.Equal("Fajta|Összeg / Ár\nautó|80\nétel|30\nVégösszeg|110", Picture(Table(book, second).Sheet).Trim('\n'));
        ed.Slice(Named(book, "Fajta"), ["virág"]);
        Assert.Equal("Fajta|Összeg / Ár\nvirág|90\nVégösszeg|90", Picture(Table(book, second).Sheet).Trim('\n'));
        Assert.Equal("Bolt|Összeg / Ár\nKert|30\nPiac|60\nVégösszeg|90", Picture(Table(book, first).Sheet).Trim('\n'));
        (book, ed) = Again(book);
        // One goes: it shows everything, for it does not show the column itself, and the slicer goes on with the other.
        ed.ConnectSlicer(Named(book, "Fajta"), [Table(book, second)]);
        Assert.Equal("Bolt|Összeg / Ár\nGáz|80\nKert|30\nPiac|90\n(üres)|5\nVégösszeg|205", Picture(Table(book, first).Sheet).Trim('\n'));
        Assert.Equal("Fajta|Összeg / Ár\nvirág|90\nVégösszeg|90", Picture(Table(book, second).Sheet).Trim('\n'));
        ed.Slice(Named(book, "Fajta"), null);
        Assert.Equal("Fajta|Összeg / Ár\nautó|80\nétel|30\nvirág|90\n(üres)|5\nVégösszeg|205", Picture(Table(book, second).Sheet).Trim('\n'));
        Again(book);
        ed.DeletePivot(Table(book, second));
        Gone(book);
    }

    [Fact]
    public void ATimelineForSeveral()
    {
        var c = Start();
        var first = WithPivot(c, new PivotPlan { Rows = [new PivotBy(0, PivotUnit.Months)], Values = [new PivotAsk(3)] }).Name;
        var second = WithPivot(c).Name;
        c.Ed.AddSlicer(Table(c.Book, second), "Nap", true, There);
        c.Ed.SliceDays(Named(c.Book, "Nap"), (Day("2026.01.01"), Day("2026.02.28")));
        c.Ed.ConnectSlicer(Named(c.Book, "Nap"), [Table(c.Book, second), Table(c.Book, first)]);
        Assert.Equal("Év|Hónap|Összeg / Ár\n2026|január|40\n|február|60\n2026 összesen||100\nVégösszeg||100", Picture(Table(c.Book, first).Sheet).Trim('\n'));
        var (book, ed) = Again(c.Book);
        ed.SliceDays(Named(book, "Nap"), (Day("2026.02.11"), Day("2026.02.11")));
        Assert.Equal("Bolt|Összeg / Ár\nGáz|40\nVégösszeg|40", Picture(Table(book, second).Sheet).Trim('\n'));
        Assert.Equal("Év|Hónap|Összeg / Ár\n2026|február|40\n2026 összesen||40\nVégösszeg||40", Picture(Table(book, first).Sheet).Trim('\n'));
        Again(book);
        // With one of its tables gone it goes on with the other.
        ed.DeleteSheet(Table(book, first).Sheet);
        ed.SliceDays(Named(book, "Nap"), null);
        Again(book);
        Assert.Equal([second], Named(book, "Nap").Cache.Pivots.Select(p => p.Name));
    }

    [Fact]
    public void OnlyTablesOfTheSameListGoTogether()
    {
        var c = Start();
        var first = WithPivot(c).Name;
        c.Fill("N1", "Bolt|Ár/Piac|1/Kert|2");
        var other = c.Ed.AddPivot(c.Ed.PivotSourceOf(c.Ed.ListAt(c.S, Calc.Range("N2"))), new PivotPlan { Rows = [new PivotBy(0)], Values = [new PivotAsk(1)] }, "Más").Table.Name;
        c.Ed.AddSlicer(Table(c.Book, first), "Bolt", false, There);
        Assert.Equal([first], c.Ed.SliceTables(Named(c.Book, "Bolt").Cache).Select(t => t.Table.Name));
        Assert.Equal("slicer.otherList", Assert.Throws<EditRefusedException>(() => c.Ed.ConnectSlicer(Named(c.Book, "Bolt"), [Table(c.Book, first), Table(c.Book, other)])).Key);
        Assert.Equal("slicer.noTables", Assert.Throws<EditRefusedException>(() => c.Ed.ConnectSlicer(Named(c.Book, "Bolt"), [])).Key);
        Again(c.Book);
    }

    // ---- Looks, undo, recordings ----

    [Fact]
    public void Looks()
    {
        var (c, table) = WithTable();
        c.Ed.AddSlicer(table, "Bolt", There);
        c.Ed.SetSlicerLook(Named(c.Book, "Bolt"), new SlicerLook { Caption = "Hol vettem?", Columns = 3, Style = "SlicerStyleLight4", IsFalling = true, RowHeight = 400_000 });
        var s = Named(c.Book, "Bolt");
        Assert.Equal(("Hol vettem?", 3, "SlicerStyleLight4", 400_000.0, true, "[Piac] [Kert] [Gáz] [()]"), (s.Caption, s.Columns, s.Style, s.RowHeight, s.Cache.IsFalling, Items(c.Ed, "Bolt")));
        c.Ed.SetSlicerLook(s, new SlicerLook { HidesEmpties = true });
        Assert.True(Named(c.Book, "Bolt").Cache.HidesEmpties);
        Again(c.Book);
        c.Ed.SetSlicerLook(Named(c.Book, "Bolt"), new SlicerLook { HidesEmpties = false, IsFalling = false, Columns = 1, Style = "" });
        s = Named(c.Book, "Bolt");
        Assert.Equal((1, null, false, false), (s.Columns, s.Style, s.Cache.IsFalling, s.Cache.HidesEmpties));
        Again(c.Book);
    }

    [Fact]
    public void EveryStepCanBeTakenBack()
    {
        var c = Start();
        var pivot = WithPivot(c);
        var steps = new List<(long, string)>();
        string Now() => string.Join("\n", c.Book.Sheets.Select(Picture)) + string.Join(";", c.Book.Slicers.All.Select(s => s.Name + s.Caption + Items(c.Ed, s.Name) + s.Cache.Chosen)) + string.Join(",", c.Book.Names.Select(n => n.Name));
        void Do(Action a)
        {
            steps.Add((c.Book.History.Position, Now()));
            a();
        }
        Do(() => c.Ed.AddSlicer(pivot, "Fajta", false, There));
        Do(() => c.Ed.Slice(Named(c.Book, "Fajta"), ["étel"]));
        Do(() => c.Ed.AddSlicer(Only(c.Book), "Nap", true, There));
        Do(() => c.Ed.SliceDays(Named(c.Book, "Nap"), (Day("2026.01.01"), Day("2026.01.31"))));
        Do(() => c.Ed.SetSlicerLook(Named(c.Book, "Fajta"), new SlicerLook { Caption = "Mi" }));
        Do(() => c.Ed.DeleteSlicer(Named(c.Book, "Nap")));
        Do(() => c.Ed.DeletePivot(Only(c.Book)));
        var last = Now();
        for (var i = steps.Count - 1; i >= 0; i--)
        {
            c.Book.History.Undo();
            Assert.Equal(steps[i], (c.Book.History.Position, Now()));
        }
        foreach (var _ in steps)
        {
            c.Book.History.Redo();
        }
        Assert.Equal(last, Now());
    }

    [Fact]
    public void ARecordingDoesItAgain()
    {
        static Calc Make()
        {
            var c = Start();
            c.Ed.MakeTable(c.S, Calc.Range("A1:D8"), true);
            WithPivot(c);
            WithPivot(c, new PivotPlan { Rows = [new PivotBy(2)], Values = [new PivotAsk(3)] });
            return c;
        }
        var c = Make();
        var recording = MacroTests.Record(c, () =>
        {
            c.Ed.AddSlicer(c.Book.Tables[0], "Bolt", There);
            c.Ed.Slice(Named(c.Book, "Bolt"), ["Piac", ""]);
            c.Ed.AddSlicer(c.Book.Sheets.SelectMany(s => s.Pivots.All).First(), "Nap", true, There);
            c.Ed.SliceDays(Named(c.Book, "Nap"), (Day("2026.01.01"), Day("2026.04.30")));
            c.Ed.ConnectSlicer(Named(c.Book, "Nap"), [.. c.Book.Sheets.SelectMany(s => s.Pivots.All)]);
            c.Ed.SetSlicerLook(Named(c.Book, "Bolt"), new SlicerLook { Columns = 2 });
            c.Ed.DeleteSlicer(Named(c.Book, "Bolt"));
        });
        Assert.Equal(["AddSlicerStep", "SliceStep", "AddSlicerStep", "SliceDaysStep", "ConnectSlicerStep", "SlicerLookStep", "DeleteObjectStep"], recording.Steps.Select(s => s.GetType().Name));
        var d = Make();
        MacroTests.Play(d, recording);
        Assert.Equal(string.Join("\n", c.Book.Sheets.Select(Picture)), string.Join("\n", d.Book.Sheets.Select(Picture)));
        Assert.Equal(c.Book.Slicers.All.Select(s => (s.Name, s.Cache.Chosen, s.Cache.Pivots.Count)), d.Book.Slicers.All.Select(s => (s.Name, s.Cache.Chosen, s.Cache.Pivots.Count)));
        Assert.Equal(Shown(c.S), Shown(d.S));
    }

    // ---- The size on the sheet ----

    /// <summary>Rows of 20 and columns of 60 units.</summary>
    private sealed class PlainLayout : ILayout
    {
        private const double Emu = 9525;

        private static double Before(Sheet s, int row) => Enumerable.Range(0, row).Sum(r => s.Cells.Props(r).Hidden ? 0 : 20.0);

        public double? BestWidth(Sheet sheet, int col) => null;

        public DrawingPlace Place(Sheet sheet, DrawingPlace place)
        {
            var bottom = Before(sheet, place.From.Row) + (place.FromOffset.Y / Emu) + (place.Size.Y / Emu);
            var row = place.From.Row;
            while (Before(sheet, row + 1) <= bottom)
            {
                row++;
            }
            return place with { To = place.To with { Row = row }, ToOffset = place.ToOffset with { Y = (bottom - Before(sheet, row)) * Emu } };
        }

        public (double X, double Y) SizeOf(Sheet sheet, Drawing d) => ((d.To!.Value.Col - d.From.Col) * 60 * Emu, (Before(sheet, d.To.Value.Row) - Before(sheet, d.From.Row)) * Emu + d.ToOffset.Y - d.FromOffset.Y);
    }

    [Fact]
    public void ItDoesNotShrinkWithTheRowsItHides()
    {
        var (c, table) = WithTable();
        c.Ed.Layout = new PlainLayout();
        c.Ed.AddSlicer(table, "Bolt", There with { To = new CellPos(9, 11), Size = (2_000_000, 8 * 20 * 9525) });
        double Height() => c.Ed.Layout.SizeOf(c.S, Drawing.Of(c.S)[0]).Y / 9525;
        Assert.Equal(160, Height());
        c.Ed.Slice(Named(c.Book, "Bolt"), ["Kert"]);
        Assert.Equal((160, new CellPos(15, 11)), (Height(), Drawing.Of(c.S)[0].To));
        c.Ed.Slice(Named(c.Book, "Bolt"), null);
        Assert.Equal((160, new CellPos(9, 11)), (Height(), Drawing.Of(c.S)[0].To));
        c.Book.History.Undo();
        Assert.Equal(160, Height());
    }

    // ---- What is where in the window ----

    [Fact]
    public void ThePictureOfASlicer()
    {
        var (c, table) = WithTable();
        c.Ed.AddSlicer(table, "Bolt", There);
        var s = Named(c.Book, "Bolt");
        var all = SlicerPicture.OfItems(s, 4, 0, 200, 260);
        Assert.False(all.Scrolls);
        Assert.Equal([0, 1, 2, 3], all.Boxes.Where(b => b.Part == SlicePart.Item).Select(b => b.Index));
        // Nothing lies over anything else, and nothing outside.
        foreach (var p in new[] { all, SlicerPicture.OfItems(s, 100, 37, 200, 260), SlicerPicture.OfItems(s, 100, 99, 90, 60), SlicerPicture.OfItems(s, 1, 0, 30, 20) })
        {
            Assert.All(p.Boxes.SelectMany((a, i) => p.Boxes.Skip(i + 1).Select(b => (a, b))), x => Assert.False(x.a.X < x.b.X + x.b.Width - 0.01 && x.b.X < x.a.X + x.a.Width - 0.01 && x.a.Y < x.b.Y + x.b.Height - 0.01 && x.b.Y < x.a.Y + x.a.Height - 0.01, $"{x.a} {x.b}"));
        }
        var many = SlicerPicture.OfItems(s, 100, 99, 200, 260);
        Assert.Equal((true, 100), (many.Scrolls, many.First + many.Seen));
        Assert.Equal(99, many.Nearest(20, 1000));
        Assert.Equal(SlicePart.Clear, many.HitAt(200 - 10, 10)!.Value.Part);
        c.Ed.SetSlicerLook(s, new SlicerLook { Columns = 3 });
        var three = SlicerPicture.OfItems(Named(c.Book, "Bolt"), 7, 0, 260, 260);
        Assert.Equal(3, three.Boxes.Where(b => b.Part == SlicePart.Item).Select(b => b.X).Distinct().Count());
    }

    // ---- Found in a review: tables that could not be worked out any more ----

    /// <summary>Two tables of the same list, on sheets of their own: one by shop, the other by kind; both filtered by kind with one slicer.</summary>
    private static (Calc C, PivotTable ByShop, PivotTable ByKind) Two()
    {
        var c = Start();
        WithPivot(c);
        WithPivot(c, new PivotPlan { Rows = [new PivotBy(2)], Values = [new PivotAsk(3)] });
        var all = c.Book.Sheets.SelectMany(s => s.Pivots.All).ToList();
        c.Ed.AddSlicer(all[0], "Fajta", false, There);
        all = c.Book.Sheets.SelectMany(s => s.Pivots.All).ToList();
        c.Ed.ConnectSlicer(c.Book.Slicers.All.Single(), all);
        all = c.Book.Sheets.SelectMany(s => s.Pivots.All).ToList();
        PivotTable By(string column) => all.Single(t => t.Sheet.ValueAt(t.Body.Row1, t.Body.Col1).Text == column);
        return (c, By("Bolt"), By("Fajta"));
    }

    /// <summary>The last number of a pivot table, and why it cannot be refreshed (nothing when it can).</summary>
    private static string Total(Calc c, PivotTable t) => t.Sheet.Pivots.All.FirstOrDefault(p => p.Part == t.Part) is { } now ? t.Sheet.ValueAt(now.Body.Row2, now.Body.Col2).Number + Reason(c.Ed, now) : "gone";

    [Fact]
    public void ASlicedColumnCanLeaveTheTable()
    {
        var c = Start();
        var table = WithPivot(c);
        c.Ed.AddSlicer(table, "Bolt", false, There);
        c.Ed.Slice(c.Book.Slicers.All.Single(), ["Piac"]);
        table = c.Book.Sheets.SelectMany(s => s.Pivots.All).Single();
        Assert.Equal("90", Total(c, table));
        c.Ed.ChangePivot(table, new PivotPlan { Rows = [new PivotBy(2)], Values = [new PivotAsk(3)] });
        Assert.Equal(("90", "Gáz Kert [Piac] ()"), (Total(c, table), Items(c.Ed, c.Book.Slicers.All.Single().Name)));
        c.Ed.RefreshPivot(table.Sheet.Pivots.All.Single());
        Again(c.Book);
        c.Ed.Slice(c.Book.Slicers.All.Single(), null);
        Assert.Equal("205", Total(c, table));
        c.Ed.Slice(c.Book.Slicers.All.Single(), ["Gáz"]);
        c.Ed.DeleteSlicer(c.Book.Slicers.All.Single());
        Assert.Equal("205", Total(c, table));
    }

    [Fact]
    public void ATimelineOutlastsItsColumn()
    {
        var c = Start();
        var table = WithPivot(c, new PivotPlan { Rows = [new PivotBy(0)], Values = [new PivotAsk(3)] });
        c.Ed.AddSlicer(table, "Nap", true, There);
        c.Ed.SliceDays(c.Book.Slicers.All.Single(), (Day("2026-02-01"), Day("2026-02-28")));
        table = c.Book.Sheets.SelectMany(s => s.Pivots.All).Single();
        Assert.Equal("60", Total(c, table));
        c.Ed.ChangePivot(table, new PivotPlan { Rows = [new PivotBy(1)], Values = [new PivotAsk(3)] });
        c.Ed.RefreshPivot(table.Sheet.Pivots.All.Single());
        Assert.Equal((1, "60"), (c.Book.Slicers.All.Count(), Total(c, table)));
        Again(c.Book);
    }

    /// <summary>A new kind in the list: both tables leave it out, or both show it.</summary>
    [Fact]
    public void TablesOfOneSlicerSayTheSameAfterARefresh()
    {
        var (c, shop, kind) = Two();
        c.Ed.Slice(c.Book.Slicers.All.Single(), ["étel", "virág"]);
        Assert.Equal(("120", "120"), (Total(c, shop), Total(c, kind)));
        c.Fill("A9", "2026.06.01|Piac|könyv|7");
        c.Ed.RefreshPivot(shop.Sheet.Pivots.All.Single());
        Assert.Equal(Total(c, shop), Total(c, kind));
        Assert.Contains(Total(c, shop), new[] { "120", "127" });
        Assert.Equal(Total(c, shop) == "127", Items(c.Ed, c.Book.Slicers.All.Single().Name).Contains("[könyv]"));
        Again(c.Book);
    }

    [Fact]
    public void WhatIsLeftOutInThePanelIsLeftOutOfAll()
    {
        var (c, shop, kind) = Two();
        var plan = c.Ed.PlanOf(kind, c.Ed.SourceOf(kind))!;
        c.Ed.ChangePivot(kind, plan with { Hidden = new Dictionary<PivotBy, IReadOnlySet<string>> { [plan.Rows[0]] = new HashSet<string>(["autó"]) } });
        Assert.Equal(("125", "125"), (Total(c, shop), Total(c, kind)));
        Assert.DoesNotContain("[autó]", Items(c.Ed, c.Book.Slicers.All.Single().Name));
        Again(c.Book);
    }

    /// <summary>The panel still offers the name the column had; in the list it has another one.</summary>
    [Fact]
    public void AColumnThatIsCalledOtherwiseNow()
    {
        var c = Start();
        var table = WithPivot(c);
        c["C1"] = "Típus";
        var before = Calc.State(c.Book);
        Assert.Equal("slicer.noSource", Assert.Throws<EditRefusedException>(() => c.Ed.AddSlicer(table, "Fajta", false, There)).Key);
        Assert.Equal(before, Calc.State(c.Book));
        Assert.Empty(c.Book.Slicers.All);
    }

    /// <summary>A copy of the sheet has no slicer, so it shows everything; and the first table goes on as it was.</summary>
    [Fact]
    public void ACopyOfASlicedTableShowsAll()
    {
        var c = Start();
        var table = WithPivot(c);
        c.Ed.AddSlicer(table, "Fajta", false, There);
        c.Ed.Slice(c.Book.Slicers.All.Single(), ["étel"]);
        table = c.Book.Sheets.SelectMany(s => s.Pivots.All).Single();
        c.Ed.DuplicateSheet(table.Sheet);
        var copy = c.Book.Sheets.SelectMany(s => s.Pivots.All).Single(p => p.Sheet != table.Sheet);
        Assert.Equal(("30", "205"), (Total(c, table), Total(c, copy)));
        Assert.Single(c.Book.Slicers.All.Single().Cache.Pivots);
        c.Ed.RefreshPivot(copy);
        Again(c.Book);
        // A column that is shown stays filtered there, as in Excel.
        c.Ed.AddSlicer(table.Sheet.Pivots.All.Single(), "Bolt", false, There);
        c.Ed.Slice(c.Book.Slicers.All.Single(s => s.Cache.Field == "Fajta"), null);
        c.Ed.Slice(c.Book.Slicers.All.Single(s => s.Cache.Field == "Bolt"), ["Kert"]);
        c.Ed.DuplicateSheet(table.Sheet);
        Assert.Equal(2, c.Book.Sheets.SelectMany(s => s.Pivots.All).Count(p => Total(c, p) == "30"));
        Again(c.Book);
    }

    [Fact]
    public void ADeletedSheetTakesItsSlicerAlong()
    {
        var (c, shop, kind) = Two();
        c.Ed.Slice(c.Book.Slicers.All.Single(), ["étel"]);
        Assert.Equal(("30", "30"), (Total(c, shop), Total(c, kind)));
        // On the other one the column is not shown: nobody could see that something is left out.
        var (home, other) = c.Book.Slicers.All.Single().Sheet == shop.Sheet ? (shop, kind) : (kind, shop);
        c.Ed.DeleteSheet(home.Sheet);
        Assert.Empty(c.Book.Slicers.All);
        Assert.Equal(other == shop ? "205" : "30", Total(c, other));
        c.Ed.RefreshPivot(other.Sheet.Pivots.All.Single());
        Again(c.Book);
        c.Book.History.Undo();
        c.Book.History.Undo();
        Assert.Equal(("30", "30"), (Total(c, shop), Total(c, kind)));
    }

    [Fact]
    public void OneSlicerForAColumnIsEnough()
    {
        var (c, shop, kind) = Two();
        Assert.Equal("slicer.already", Assert.Throws<EditRefusedException>(() => c.Ed.AddSlicer(shop, "Fajta", false, There)).Key);
        c.Ed.ConnectSlicer(c.Book.Slicers.All.Single(), [shop]);
        kind = kind.Sheet.Pivots.All.Single();
        c.Ed.AddSlicer(kind, "Fajta", false, There);
        shop = shop.Sheet.Pivots.All.Single();
        kind = kind.Sheet.Pivots.All.Single();
        Assert.Equal("slicer.already", Assert.Throws<EditRefusedException>(() => c.Ed.ConnectSlicer(c.Book.Slicers.Of(shop).SelectMany(s => c.Book.Slicers.All.Where(w => w.Cache.Part == s.Part)).Single(), [shop, kind])).Key);
        Again(c.Book);
    }

    /// <summary>Every item is listed, those that have gone from the list as well: that is how Excel does it.</summary>
    [Fact]
    public void ItemsThatHaveGoneAreListed()
    {
        var c = Start();
        var table = WithPivot(c);
        c.Fill("C3", "étel").Fill("C6", "étel");
        c.Ed.AddSlicer(table, "Fajta", false, There);
        table = c.Book.Sheets.SelectMany(s => s.Pivots.All).Single();
        var shared = table.Cache!.Descendants(Sheet.Ns + "cacheField").Single(f => (string?)f.Attribute("name") == "Fajta").Element(Sheet.Ns + "sharedItems")!.Elements().Count();
        Assert.Equal(shared, table.Xml.Element(Sheet.Ns + "pivotFields")!.Elements().ElementAt(2).Element(Sheet.Ns + "items")!.Elements().Count(i => i.Attribute("t") is null));
        Assert.Equal(shared, c.Book.Slicers.All.Single().Cache.Data!.Descendants().Count(e => e.Name.LocalName == "i"));
        Again(c.Book);
    }

    /// <summary>A day, and the same day written as a text: both are shown when it is chosen.</summary>
    [Fact]
    public void ADayWrittenAsAText()
    {
        var c = new Calc("hu-HU").Fill("A1", "Nap|Ár/2026.01.05|1/x|2/2026.01.06|3");
        var shown = c.Shown("A2");
        c["A3"] = "'" + shown;
        c.Ed.AddSlicer(c.Ed.MakeTable(c.S, Calc.Range("A1:B4"), true), "Nap", There);
        c.Ed.Slice(c.Book.Slicers.All.Single(), [shown]);
        Assert.Equal((false, false, true), (c.S.Cells.Props(1).Hidden, c.S.Cells.Props(2).Hidden, c.S.Cells.Props(3).Hidden));
        Again(c.Book);
    }

    /// <summary>However small somebody makes its window: nothing in it has a size below zero, which the drawing would not bear.</summary>
    [Fact]
    public void NoSizeIsTooSmall()
    {
        var c = Start();
        WithPivot(c);
        var pivot = c.Book.Sheets.SelectMany(s => s.Pivots.All).Single();
        c.Ed.AddSlicer(pivot, "Bolt", false, There);
        c.Ed.AddSlicer(c.Book.Sheets.SelectMany(s => s.Pivots.All).Single(), "Nap", true, There);
        var (items, time) = (c.Book.Slicers.All.Single(s => !s.IsTimeline), c.Book.Slicers.All.Single(s => s.IsTimeline));
        for (var width = 1; width < 260; width += 3)
        {
            for (var height = 1; height < 90; height++)
            {
                foreach (var p in new[] { SlicerPicture.OfItems(items, 20, 0, width, height), SlicerPicture.OfTime(time, 40, 0, width, height) })
                {
                    Assert.All(new[] { p.Caption, p.Choice }.OfType<SliceBox>().Concat(p.Boxes), b => Assert.True(b.Width >= 0 && b.Height >= 0, $"{width} x {height}: {b}"));
                }
            }
        }
    }

    [Fact]
    public void ThePictureOfATimeline()
    {
        var c = Start();
        c.Ed.AddSlicer(WithPivot(c), "Nap", true, There);
        var cache = Named(c.Book, "Nap").Cache;
        var months = SlicerPicture.Time(cache, TimeLevel.Months, Hu);
        Assert.Equal((12, "jan", "2026", true), (months.Count, months[0].Name, months[0].Above, months[0].IsOn));
        Assert.Equal((1, 4, 365), (SlicerPicture.Time(cache, TimeLevel.Years, Hu).Count, SlicerPicture.Time(cache, TimeLevel.Quarters, Hu).Count, SlicerPicture.Time(cache, TimeLevel.Days, Hu).Count));
        c.Ed.SliceDays(Named(c.Book, "Nap"), (Day("2026.02.10"), Day("2026.03.31")));
        Assert.Equal([1, 2], SlicerPicture.Time(Named(c.Book, "Nap").Cache, TimeLevel.Months, Hu).Select((m, i) => (m, i)).Where(m => m.m.IsOn).Select(m => m.i));
        Assert.Equal("2026. február – 2026. március", SlicerPicture.Say((Day("2026.02.01"), Day("2026.03.31")), Hu));
        Assert.Equal("2026", SlicerPicture.Say((Day("2026.01.01"), Day("2026.12.31")), Hu));
        Assert.Equal("2026. 02. 10. – 2026. 03. 31.", SlicerPicture.Say((Day("2026.02.10"), Day("2026.03.31")), Hu));
        var p = SlicerPicture.OfTime(Named(c.Book, "Nap"), 12, 0, 440, 152);
        Assert.Equal((true, SlicePart.Level), (p.Scrolls, p.Boxes.Single(b => b.Part == SlicePart.Level).Part));
        Assert.All(p.Boxes, b => Assert.True(b.X >= 0 && b.X + b.Width <= 440 && b.Y >= 0 && b.Y + b.Height <= 152, b.ToString()));
    }
}
