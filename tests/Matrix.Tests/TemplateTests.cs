// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;
using Matrix.Sheets.Templates;
using Xunit;

namespace Matrix.Tests;

/// <summary>Every formula of the templates against results worked out here, in both languages.</summary>
public class TemplateTests
{
    private static readonly DateTime Today = new(2026, 12, 23);

    public static IEnumerable<object[]> Each => Template.All.SelectMany(t => new object[][] { [t.Id, "hu-HU"], [t.Id, "en-US"] });

    private sealed class Filled
    {
        public Filled(string id, string culture, DateTime? today = null)
        {
            Book = Template.All.Single(t => t.Id == id).Make(CultureInfo.GetCultureInfo(culture), today ?? Today);
            Ed = new Editor(Book);
        }

        public Workbook Book { get; }

        public Editor Ed { get; }

        public Sheet S => Book.Sheets[0];

        public CellValue this[string cell, int sheet = 0] => Calc.At(cell) is var (r, c) ? Book.Sheets[sheet].ValueAt(r, c) : default;

        public double N(string cell, int sheet = 0) => this[cell, sheet] is { IsNumber: true } v ? v.Number : throw new InvalidOperationException($"{cell}: {this[cell, sheet]}");

        public string Shown(string cell, int sheet = 0) => Calc.At(cell) is var (r, c) ? Ed.Shown(Book.Sheets[sheet], r, c).Replace((char)160, ' ') : "";

        public void Put(string cell, object value, int sheet = 0)
        {
            var (r, c) = Calc.At(cell);
            Ed.SetInput(Book.Sheets[sheet], r, c, value switch
            {
                DateTime d => d.ToString("d", Book.Culture),
                double n => n.ToString(Book.Culture),
                int n => n.ToString(CultureInfo.InvariantCulture),
                _ => (string)value,
            });
        }

        public void Row(int row, params object?[] values)
        {
            for (var i = 0; i < values.Length; i++)
            {
                if (values[i] is { } v)
                {
                    Put(A1.Cell(row - 1, i), v);
                }
            }
        }
    }

    [Theory]
    [MemberData(nameof(Each))]
    public void ATemplateIsAWholeWorkbook(string id, string culture)
    {
        var t = new Filled(id, culture);
        Assert.False(t.Book.History.CanUndo);
        Assert.False(t.Book.History.IsDirty);
        // Before anything is filled in, nothing is wrong on it either.
        foreach (var s in t.Book.Sheets)
        {
            Assert.DoesNotContain(s.Cells.In(Area.Whole), c => s.ValueAt(c.Row, c.Col).IsError);
            Assert.Contains(s.Cells.In(Area.Whole), c => c.Cell.Formula is not null);
            Assert.True(PageSettings.Of(s).FitWidth);
        }
        var file = XlsxWriter.Write(t.Book);
        PreservationTests.AssertValid(file);
        XlsxWriter.Verify(t.Book, file);
        // Nothing is left in the other language, and no name is the same twice.
        var texts = t.Book.Sheets.SelectMany(s => s.Cells.In(Area.Whole).Select(c => s.ValueAt(c.Row, c.Col)).Where(v => v.IsText).Select(v => v.Text)).ToList();
        if (culture == "en-US")
        {
            Assert.DoesNotContain(texts, x => x.Any(c => "áéíóöőúüűÁÉÍÓÖŐÚÜŰ".Contains(c)));
        }
        Assert.Equal(t.Book.Tables.Count, t.Book.Tables.Select(x => x.Name.ToUpperInvariant()).Distinct().Count());
        // A row more under a table: it grows, with its formulas and choices.
        var table = t.Book.Tables[0];
        t.Ed.InsertTableRows(table, table.DataArea.Row2 + 1, 1);
        var last = t.Book.Tables.Single(x => x.Name == table.Name).DataArea.Row2;
        foreach (var (_, col, cell) in table.Sheet.Cells.In(table.DataArea with { Row2 = table.DataArea.Row1 }).ToList())
        {
            Assert.Equal(cell.Formula is null, table.Sheet.Cells.Get(last, col)?.Formula is null);
            Assert.Equal(table.Sheet.Checks.At(table.DataArea.Row1, col) is null, table.Sheet.Checks.At(last, col) is null);
        }
    }

    [Theory]
    [InlineData("hu-HU")]
    [InlineData("en-US")]
    public void TheBudgetAddsUp(string culture)
    {
        var t = new Filled("budget", culture);
        Assert.Equal(culture == "hu-HU" ? "2026. december" : "December 2026", t.Shown("B4"));
        // Incomes from row 12, expenses from row 16.
        t.Put("C12", 400000);
        t.Put("D12", 410000);
        t.Put("D15", 5000);
        t.Put("C16", 120000);
        t.Put("D16", 120000);
        t.Put("C18", 15000);
        t.Put("D18", 21500);
        t.Put("C22", 80000);
        Assert.Equal([400000, 415000, 15000], new[] { "C7", "D7", "E7" }.Select(a => t.N(a)));
        Assert.Equal([215000, 141500, 73500], new[] { "C8", "D8", "E8" }.Select(a => t.N(a)));
        Assert.Equal([185000, 273500, 88500], new[] { "C9", "D9", "E9" }.Select(a => t.N(a)));
        Assert.Equal([10000, 5000, 0, -6500, 80000], new[] { "E12", "E15", "E16", "E18", "E22" }.Select(a => t.N(a)));
        Assert.Equal("", t.Shown("E13"));
        Assert.Equal(culture == "hu-HU" ? "-6 500 Ft" : "-6,500.00", t.Shown("E18"));
        Assert.NotNull(t.S.Rules.At(17, 4));
        Assert.Null(t.S.Rules.At(11, 4));
    }

    [Theory]
    [InlineData("hu-HU")]
    [InlineData("en-US")]
    public void TheJournalKeepsItsBalance(string culture)
    {
        var t = new Filled("journal", culture);
        var hu = culture == "hu-HU";
        string food = hu ? "Élelmiszer" : "Groceries", pay = hu ? "Fizetés" : "Salary";
        Assert.Equal(2026, t.N("B4", 1));
        t.Put("B5", 10000, 1);
        t.Row(4, new DateTime(2026, 1, 5), "a", pay, 300000);
        t.Row(5, new DateTime(2026, 1, 31), "b", food, null, 12500);
        t.Row(6, new DateTime(2026, 2, 1), "c", food, null, 7500);
        t.Row(7, new DateTime(2025, 12, 31), "d", food, null, 1000);
        t.Row(8, new DateTime(2026, 12, 31), "e", food.ToUpper(t.Book.Culture), 200, 700);
        Assert.Equal([310000, 297500, 290000, 289000, 288500], Enumerable.Range(4, 5).Select(r => t.N("F" + r)));
        Assert.Equal("", t.Shown("F9"));
        Assert.Equal(288500, t.N("B6", 1));
        Assert.Equal([300000, 12500, 287500], new[] { "B9", "C9", "D9" }.Select(a => t.N(a, 1)));
        Assert.Equal([0, 7500, -7500], new[] { "B10", "C10", "D10" }.Select(a => t.N(a, 1)));
        Assert.Equal([200, 700], new[] { "B20", "C20" }.Select(a => t.N(a, 1)));
        Assert.Equal([300200, 20700, 279500], new[] { "B21", "C21", "D21" }.Select(a => t.N(a, 1)));
        Assert.Equal(hu ? "január" : "January", t.Shown("A9", 1));
        Assert.Equal([300000, 0, 200, 20700], new[] { "B27", "C27", "B30", "C30" }.Select(a => t.N(a, 1)));
        Assert.Equal("", t.Shown("B40", 1));
        // Another year.
        t.Put("B4", 2025, 1);
        Assert.Equal([1000, 1000, 1000], new[] { "C20", "C21", "C30" }.Select(a => t.N(a, 1)));
        // The balance belongs to the place in the list, not to the row: in the order of the days it is worked out anew.
        t.Ed.Sort(t.S, t.Book.Tables[0].DataArea, [new Matrix.Sheets.Editing.SortKey(0, false)], false);
        Assert.Equal([9000, 309000, 296500, 289000, 288500], Enumerable.Range(4, 5).Select(r => t.N("F" + r)));
        // A category of one's own is there to choose at once, and is added up.
        t.Put("A39", "Macska", 1);
        t.Put("B4", 2026, 1);
        Assert.NotNull(t.S.Checks.ChoicesAt(3, 2)!.Find("Macska"));
        Assert.DoesNotContain(t.S.Checks.ChoicesAt(3, 2)!.Shown, c => c.Text.Length == 0);
        t.Row(9, new DateTime(2026, 3, 3), "f", "Macska", null, 4000);
        Assert.Equal(4000, t.N("C39", 1));
        Assert.Single(Drawing.Of(t.Book.Sheets[1]));
    }

    [Theory]
    [InlineData("hu-HU")]
    [InlineData("en-US")]
    public void BillsKnowTheirDays(string culture)
    {
        var t = new Filled("bills", culture);
        var hu = culture == "hu-HU";
        t.Row(9, "A", "x", 1000, Today.AddDays(-1));
        t.Row(10, "B", "x", 2000, Today);
        t.Row(11, "C", "x", 4000, Today.AddDays(7));
        t.Row(12, "D", "x", 8000, Today.AddDays(8));
        t.Row(13, "E", "x", 16000, Today.AddDays(-30), new DateTime(2026, 12, 1));
        t.Row(14, "F", "x", 32000, Today.AddDays(-60), new DateTime(2026, 11, 30));
        t.Row(15, "G", "x", 64000);
        Assert.Equal(hu ? ["Lejárt", "Hamarosan lejár", "Hamarosan lejár", "Fizetendő", "Fizetve", "Fizetve", "Nincs határidő", ""] : ["Overdue", "Due soon", "Due soon", "To pay", "Paid", "Paid", "No due date", ""], Enumerable.Range(9, 8).Select(r => t.Shown("F" + r)));
        Assert.Equal([79000, 1000, 6000, 16000], new[] { "B3", "B4", "B5", "B6" }.Select(a => t.N(a)));
        Assert.NotNull(t.S.Rules.At(8, 5));
        Assert.Null(t.S.Rules.At(11, 5));
        Assert.NotNull(t.S.Rules.At(12, 5));
        // Tomorrow the one due today is late.
        t.Book.Now = () => Today.AddDays(1);
        t.Book.Calculator.RecalculateAll();
        Assert.Equal([3000, 12000], new[] { "B4", "B5" }.Select(a => t.N(a)));
    }

    [Theory]
    [InlineData("hu-HU")]
    [InlineData("en-US")]
    public void TheInventoryIsValued(string culture)
    {
        var t = new Filled("inventory", culture);
        var hu = culture == "hu-HU";
        t.Row(8, "Liszt", "k", "kamra", 2.5, "kg", 400, null, 3);
        t.Row(9, "Cukor", "k", "kamra", 3, "kg", 350, null, 3);
        t.Row(10, "Só", "k", "kamra", 1, "kg");
        t.Row(11, "Tea", "k", "kamra", null, null, null, null, 1);
        Assert.Equal([4, 2050, 2], new[] { "B3", "B4", "B5" }.Select(a => t.N(a)));
        Assert.Equal([1000, 1050], new[] { "G8", "G9" }.Select(a => t.N(a)));
        Assert.Equal(hu ? ["Pótolni kell", "Rendben", "", "Pótolni kell", ""] : ["Restock", "Fine", "", "Restock", ""], Enumerable.Range(8, 5).Select(r => t.Shown("I" + r)));
        Assert.Equal("", t.Shown("G10"));
    }

    [Theory]
    [InlineData("hu-HU")]
    [InlineData("en-US")]
    public void BirthdaysComeInTime(string culture)
    {
        var t = new Filled("addresses", culture);
        t.Row(8, "Anna", "06301234567", null, "0601", null, null, new DateTime(1950, 12, 22));
        t.Row(9, "Béla", "+36 1 234", null, "1011", null, null, new DateTime(1980, 12, 23));
        t.Row(10, "Cili", null, null, null, null, null, new DateTime(2004, 2, 29));
        t.Row(11, "Dezső");
        Assert.Equal([new DateTime(2027, 12, 22), new DateTime(2026, 12, 23), new DateTime(2027, 2, 28)], new[] { "H8", "H9", "H10" }.Select(a => DateTime.FromOADate(t.N(a))));
        Assert.Equal([77, 46, 23], new[] { "I8", "I9", "I10" }.Select(a => t.N(a)));
        Assert.Equal(["", ""], new[] { t.Shown("H11"), t.Shown("I11") });
        Assert.Equal(["06301234567", "+36 1 234", "0601"], new[] { "B8", "B9", "D8" }.Select(a => t[a].Text));
        Assert.Equal(4, t.N("B3"));
        Assert.Equal("Béla", t.Shown("B4"));
        Assert.Equal(new DateTime(2026, 12, 23), DateTime.FromOADate(t.N("B5")));
        Assert.NotNull(t.S.Rules.At(8, 7));
        Assert.Null(t.S.Rules.At(7, 7));
        Assert.Null(t.S.Rules.At(10, 7));
        t = new Filled("addresses", culture, new DateTime(2028, 2, 29));
        t.Row(8, "Cili", null, null, null, null, null, new DateTime(2004, 2, 29));
        Assert.Equal(new DateTime(2028, 2, 29), DateTime.FromOADate(t.N("H8")));
    }
}
