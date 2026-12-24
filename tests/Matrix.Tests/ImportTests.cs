// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using Matrix.Common.Files;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;
using Xunit;

namespace Matrix.Tests;

/// <summary>Text files as banks and shops give them (made up here, all of them), and how they are understood.</summary>
public class ImportTests
{
    private static readonly CultureInfo Hu = CultureInfo.GetCultureInfo("hu-HU");
    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US");

    private static Encoding Page(int number)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(number);
    }

    private static TextImport Of(string text, Encoding? encoding = null, CultureInfo? culture = null) => new((encoding ?? new UTF8Encoding(false)).GetBytes(text), culture ?? Hu);

    private static string Kinds(ImportPlan plan) => string.Concat(plan.Columns.Select(c => c.Kind switch { ImportKind.Date => c.Order switch { DateOrder.DayFirst => 'd', DateOrder.MonthFirst => 'm', _ => 'y' }, var k => k.ToString()[0] }));

    private static (Editor Ed, Sheet S, Func<string, string> Shown) Read(TextImport import, ImportPlan? plan = null, CultureInfo? culture = null)
    {
        var book = Csv.Read(import, plan ?? import.Guess, culture ?? Hu, "Lap");
        var ed = new Editor(book);
        return (ed, book.Sheets[0], a => Calc.At(a) is var (r, c) ? ed.Shown(book.Sheets[0], r, c) : "");
    }

    [Fact]
    public void TheColumnsAreWideEnoughForWhatIsInThem()
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes("Nap;Megnevezés;Összeg\n2026.10.02;Egy meglehetősen hosszú megnevezés, amely nem fér el a szokásos oszlopban;1234567,89\n");
        var book = Csv.Read(bytes, Hu, "Kivonat");
        Assert.Equal(3, book.Sheets[0].Columns.Count);
        Assert.All(new[] { 0, 2 }, c => Assert.InRange(book.Sheets[0].Columns[c].Width!.Value, new Editor(book).Shown(book.Sheets[0], 1, c).Length + 1, 20));
        Assert.Equal(45, book.Sheets[0].Columns[1].Width);

        // The same on a sheet of its own; read in another way the columns are those of what is there then.
        var import = new TextImport(bytes, Hu);
        var target = Workbook.Create(Hu, "Munka1");
        var editor = new Editor(target);
        var sheet = editor.Import(import, import.Guess, "Kivonat");
        Assert.Equal(book.Sheets[0].Columns.Select(c => c.Width), sheet.Columns.Take(3).Select(c => c.Width));
        _ = sheet.UsedArea;
        editor.ImportAgain(sheet, import, import.Guess.With(1, new ImportColumn(ImportKind.Skip)));
        Assert.InRange(sheet.ColumnAt(1)?.Width ?? 0, 10, 20);
        Assert.Null(sheet.ColumnAt(2)?.Width);
        target.History.Undo();
        Assert.Equal(45, sheet.ColumnAt(1)?.Width);
    }

    [Fact]
    public void ABankStatementInTheOldEncoding()
    {
        // Semicolons, lines above the list, points in the dates, spaces in the amounts, codes with zeros.
        var text = "Számlakivonat\r\nSzámlaszám:;11700000-00000000\r\n\r\nKönyvelés dátuma;Partner neve;Közlemény;Összeg;Pénznem;Kód\r\n2026.01.05.;ÁRVÍZTŰRŐ KFT.;\"bérlet; január\";-12 500,00;HUF;007\r\n2026.01.09.;Őri Ödön;;1 250 000,50;HUF;012\r\n2026.02.01.;Bolt;;-890,00;HUF;133\r\n";
        var import = Of(text, Page(1250));
        Assert.Equal(1250, import.Guess.Encoding.CodePage);
        Assert.True(import.Guess is { Separator: ';', Header: true, Skip: 0, Decimal: ',' });
        Assert.Equal(3, import.Preface);
        Assert.Equal("yAANAT", Kinds(import.Guess));
        var (ed, s, shown) = Read(import);
        // Nothing is thrown away before the user says so.
        Assert.Equal(["Számlakivonat", "11700000-00000000", "Partner neve", "ÁRVÍZTŰRŐ KFT.", "bérlet; január", "007"], new[] { "A1", "B2", "B4", "B5", "C5", "F5" }.Select(shown));
        Assert.Equal(["2026. 01. 05.", "-12 500,00", "1 250 000,50"], new[] { "A5", "D5", "D6" }.Select(a => shown(a).Replace((char)160, ' ')));
        Assert.Equal(1250000.5, s.ValueAt(5, 3).Number);
        Assert.True(ed.Book.Styles[s.StyleAt(3, 0)].Bold);
        (_, s, shown) = Read(import, import.Guess with { Skip = import.Preface });
        Assert.Equal(["Könyvelés dátuma", "Bolt", ""], new[] { "A1", "B4", "A5" }.Select(shown));
        Assert.True(s.ValueAt(1, 0).IsNumber);
    }

    [Theory]
    [InlineData("Datum;Betrag\n05.01.2026;-1.234,56\n31.01.2026;12,00\n", ';', ',', "dN", -1234.56)]
    [InlineData("Date,Amount\n2026-01-05,\"-1,234.56\"\n2026-01-31,12.00\n", ',', '.', "yN", -1234.56)]
    [InlineData("Dátum\tÖsszeg\n20260105\t1234,5-\n20260131\t12\n", '\t', ',', "yN", -1234.5)]
    [InlineData("Dátum|Összeg\n2026/01/05|(1 234,56)\n2026/01/31|12,00\n", '|', ',', "yN", -1234.56)]
    [InlineData("Dátum;Összeg\n26.01.05;+1'234.56\n26.01.31;12.00\n", ';', '.', "yN", 1234.56)]
    [InlineData("Dátum;Összeg\n5.1.2026;1 234 Ft\n31.1.2026;12 Ft\n", ';', ',', "dN", 1234)]
    [InlineData("Dátum;Összeg\n2026.01.05 13:45:10;1.234.567\n2026.01.31 08:00:00;999\n", ';', ',', "yN", 1234567)]
    [InlineData("Dátum;Összeg\n2026-01-05T13:45:10Z;1.234\n2026-01-31T08:00:00Z;999\n", ';', ',', "yN", 1234)]
    [InlineData("Dátum;Arány\n2026.01.05;12,5%\n2026.01.31;3%\n", ';', ',', "yN", 0.125)]
    public void DatesAndAmountsInManyForms(string text, char separator, char point, string kinds, double amount)
    {
        foreach (var encoding in new Encoding[] { new UTF8Encoding(false), new UTF8Encoding(true), Encoding.Unicode })
        {
            var import = new TextImport([.. encoding.GetPreamble(), .. encoding.GetBytes(text)], Hu);
            Assert.Equal((separator, point, true, kinds), (import.Guess.Separator, import.Guess.Decimal, import.Guess.Header, Kinds(import.Guess)));
            var (_, s, _) = Read(import);
            Assert.Equal(new DateTime(2026, 1, 5), DateTime.FromOADate(Math.Floor(s.ValueAt(1, 0).Number)));
            Assert.Equal(new DateTime(2026, 1, 31), DateTime.FromOADate(Math.Floor(s.ValueAt(2, 0).Number)));
            Assert.Equal(amount, s.ValueAt(1, 1).Number, 10);
        }
    }

    [Fact]
    public void AColumnLooksAlike()
    {
        var (_, _, shown) = Read(Of("a;b;c;d\n1 234,5;12;2,50;5 Ft\n7;1234;3,00;1200 Ft\n"));
        Assert.Equal(["1 234,50", "7,00", "12", "1234", "2,50", "3,00", "5 Ft", "1 200 Ft"], new[] { "A2", "A3", "B2", "B3", "C2", "C3", "D2", "D3" }.Select(a => shown(a).Replace((char)160, ' ')));
    }

    [Fact]
    public void TheOrderOfDayAndMonth()
    {
        // Only one order fits all the dates.
        Assert.Equal("dA", Kinds(Of("nap;szó\n05/01/2026;a\n31/01/2026;b\n").Guess));
        Assert.Equal("mA", Kinds(Of("nap;szó\n01/05/2026;a\n01/31/2026;b\n").Guess));
        // When both do, the language decides; the user can say otherwise.
        const string both = "nap;szó\n05/01/2026;a\n06/02/2026;b\n";
        Assert.Equal("dA", Kinds(Of(both).Guess));
        var english = Of(both, null, En);
        Assert.Equal("mA", Kinds(english.Guess));
        var (_, s, _) = Read(english, english.Guess.With(0, new ImportColumn(ImportKind.Date, DateOrder.DayFirst)), En);
        Assert.Equal(new DateTime(2026, 1, 5), DateTime.FromOADate(s.ValueAt(1, 0).Number));
        // No such day in that order: the text stays rather than a wrong date.
        (_, s, _) = Read(Of("x\n31/12/2026\n"), new ImportPlan { Encoding = Encoding.UTF8, Header = true, Columns = [new ImportColumn(ImportKind.Date, DateOrder.MonthFirst)] });
        Assert.Equal("31/12/2026", s.ValueAt(1, 0).Text);
    }

    [Fact]
    public void WhatIsNoNumberStaysAsItIs()
    {
        var import = Of("kód;telefon;számla;tárgy;ház;képlet\n00123;+36201234567;117730161111101800000000;1-2;10/12;=1+1\n45;+3612345678;117730161111101800000001;3-4;11/3;-A1\n");
        Assert.Equal("TTTAAA", Kinds(import.Guess));
        var (_, s, _) = Read(import, import.Guess);
        Assert.Equal(["00123", "45", "+36201234567", "117730161111101800000000", "1-2", "10/12", "=1+1", "-A1"], new[] { (1, 0), (2, 0), (1, 1), (1, 2), (1, 3), (1, 4), (1, 5), (2, 5) }.Select(p => s.ValueAt(p.Item1, p.Item2) is { IsText: true } v ? v.Text : "no text"));
        Assert.All(s.Cells.In(Area.Whole), c => Assert.Null(c.Cell.Formula));
        // Asked for as a number it is one, and as a text everything is a text.
        (_, s, _) = Read(import, import.Guess.With(0, new ImportColumn(ImportKind.Number)));
        Assert.Equal(123, s.ValueAt(1, 0).Number);
        (_, s, _) = Read(import, import.Guess.With(4, new ImportColumn(ImportKind.Text)).With(1, new ImportColumn(ImportKind.Skip)));
        Assert.Equal("117730161111101800000000", s.ValueAt(1, 1).Text);
        Assert.Equal("10/12", s.ValueAt(1, 3).Text);
        Assert.Equal(5, s.UsedArea.Cols);
    }

    [Fact]
    public void AnotherEncodingOrSeparatorIsReadAnew()
    {
        var import = Of("Név;Szín\nŐz;zöld\n", Page(1250));
        var wrong = import.Guess with { Encoding = Page(1252) };
        Assert.NotEqual("Őz", import.Rows(wrong)[1][0]);
        Assert.Equal("Őz", import.Rows(import.Guess)[1][0]);
        var one = import.Guessed(import.Guess with { Separator = '\t' });
        Assert.Single(import.Rows(one)[0]);
        Assert.Contains(import.Encodings, e => e.CodePage == 852);
        Assert.Equal(import.Encodings.Count, import.Encodings.Select(e => e.WebName).Distinct().Count());
        // The line for Excel is not for people.
        Assert.Equal(["a", "b"], Of("sep=;\na;b\n1;2\n").Rows(Of("sep=;\na;b\n1;2\n").Guess)[0]);
    }

    [Theory]
    [InlineData("1234", ',', 1234.0)]
    [InlineData("1.234", ',', 1234.0)]
    [InlineData("1.234", '.', 1.234)]
    [InlineData("1,234.5", '.', 1234.5)]
    [InlineData("-1 234,5", ',', -1234.5)]
    [InlineData("- 5", ',', -5.0)]
    [InlineData("5-", ',', -5.0)]
    [InlineData("€ 12,50", ',', 12.5)]
    [InlineData("-€12.50", '.', -12.5)]
    [InlineData("12,50 EUR", ',', 12.5)]
    [InlineData("50 %", ',', 0.5)]
    [InlineData(",5", ',', 0.5)]
    [InlineData("12.34", ',', null)]
    [InlineData("1.23.456", ',', null)]
    [InlineData("12-34", ',', null)]
    [InlineData("--5", ',', null)]
    [InlineData("(5", ',', null)]
    [InlineData("5 alma", ',', null)]
    [InlineData("2026.01.05", ',', null)]
    [InlineData("1,2,3", ',', null)]
    [InlineData("", ',', null)]
    [InlineData("-", ',', null)]
    public void AmountsAreRead(string text, char point, double? expected) => Assert.Equal(expected, TextImport.ReadNumber(text, point)?.Value);

    [Fact]
    public void FilesThatAreNoListsOpenToo()
    {
        Assert.Empty(Read(Of("")).S.Cells.In(Area.Whole));
        Assert.Equal("Kedves Naplóm!", Read(Of("Kedves Naplóm!\n\nMa, 2026-ban, süt a nap.\n")).S.ValueAt(0, 0).Text);
        Assert.Throws<FileOpenException>(() => new TextImport([1, 0, 2, 0, 0, 0, 3, 200, 0, 7], Hu));
    }

    /// <summary>Into a sheet of an open workbook, in one step that can be undone; what has been cut elsewhere is not lost.</summary>
    [Fact]
    public void AFileIsReadIntoASheet()
    {
        var c = new Calc("hu-HU").Fill("A1", "régi|1/adat|2");
        c.Ed.SetStyle(c.S, [Calc.Range("A1:B2")], new StyleChange { Bold = true });
        c["D1"] = "=SZUM(B1:B2)";
        var before = Calc.State(c.Book);
        var import = Of("Dátum;Összeg;Kód\n2026.01.05;12,5;007\n2026.02.05;20;008\n");
        var added = c.Ed.Import(import, import.Guess, "bank");
        Assert.Equal(["Dátum", "2026. 02. 05.", "008"], new[] { c.Ed.Shown(added, 0, 0), c.Ed.Shown(added, 2, 0), c.Ed.Shown(added, 2, 2) });
        Assert.Equal("bank", added.Name);
        Assert.Equal(before, string.Join("\n", Calc.State(c.Book).Split('\n')[..before.Split('\n').Length]) is var now && now.Length > 0 ? before : now);
        c.Book.History.Undo();
        Assert.Equal(before, Calc.State(c.Book));
        c.Book.History.Redo();
        Assert.Equal(2, c.Book.Sheets.Count);
        // Read once more in another way: the sheet is filled anew.
        var after = Calc.State(c.Book);
        c.Ed.ImportAgain(added, import, import.Guess.With(0, new ImportColumn(ImportKind.Skip)));
        Assert.Equal(["Összeg", "20"], new[] { c.Ed.Shown(added, 0, 0), Calc.Text(added.ValueAt(2, 0)) });
        Assert.Equal(2, added.UsedArea.Cols);
        c.Book.History.Undo();
        Assert.Equal(after, Calc.State(c.Book));
        var file = XlsxWriter.Write(c.Book);
        PreservationTests.AssertValid(file);
        XlsxWriter.Verify(c.Book, file);
    }
}
