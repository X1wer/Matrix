// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;
using Matrix.Common.Editing;
using Matrix.Sheets.Charts;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Xunit;
using Xunit.Abstractions;
using SortKey = Matrix.Sheets.Editing.SortKey;

namespace Matrix.Tests;

/// <summary>Formulas that read another workbook: held against what Excel makes of them, with the other one shut and open (Samples/links-by-excel.zip).</summary>
public class OtherBookTests(ITestOutputHelper output)
{
    private static readonly CultureInfo Hu = CultureInfo.GetCultureInfo("hu-HU");

    private static byte[] Sample(string name)
    {
        using var zip = new ZipArchive(typeof(OtherBookTests).Assembly.GetManifestResourceStream("links-by-excel.zip")!);
        using var s = zip.GetEntry(name)!.Open();
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    /// <summary>The window test reads them from a folder.</summary>
    [Fact]
    public void SamplesForTheWindowAreWritten()
    {
        if (Environment.GetEnvironmentVariable("MATRIX_SAMPLES") is { Length: > 0 } folder)
        {
            Directory.CreateDirectory(folder);
            foreach (var name in new[] { "reader.xlsx", "source.xlsx", "source-after.xlsx" })
            {
                File.WriteAllBytes(Path.Combine(folder, "links-" + name), Sample(name));
            }
        }
    }

    private static Workbook Open(string name) => XlsxReader.Read(Sample(name), Hu);

    /// <summary>Cell, as Excel has stored it, worked out by Excel with the other workbook shut, with the changed one open.</summary>
    private static List<(string Cell, string Stored, string Shut, string Open)> Seen() =>
        [.. System.Text.Encoding.UTF8.GetString(Sample("seen.txt")).Split('\n').Where(l => l.Length > 0 && l[0] != '#').Select(l => l.Split('\t')).Select(p => (p[0], p[1], p[2], p[3]))];

    private static string Say(CellValue v) => v.Kind switch
    {
        ValueKind.Number => v.Number.ToString("R", CultureInfo.InvariantCulture),
        ValueKind.Bool => "Boolean:" + (v.Bool ? "True" : "False"),
        ValueKind.Error => v.Error switch { ErrorCode.Div0 => "E2007", ErrorCode.NA => "E2042", ErrorCode.Value => "E2015", ErrorCode.Ref => "E2023", _ => "E" + v.Error },
        ValueKind.Text => "String:" + v.Text,
        _ => "(empty)",
    };

    private static string At(Workbook book, string cell) => Calc.At(cell) is var (r, c) ? Say(book.Sheets[0].ValueAt(r, c)) : "";

    private static OthersReport Refresh(Workbook book, Workbook source, string? address = null)
    {
        var other = book.Others.All[0]!;
        return new Editor(book).SetOther(other, OtherReading.Take(source, other, OtherReading.WishesFor(book, other)), book.Sheets[0], address);
    }

    /// <summary>Only Excel knows more than the values of the other workbook, and only while it is open.</summary>
    private static readonly string[] OnlyOpen = ["C22", "C25", "C37", "C38", "C40"];

    [Fact]
    public void TheFileKeepsWhatItNeeds()
    {
        var book = Open("reader.xlsx");
        foreach (var (cell, stored, _, _) in Seen())
        {
            Assert.True(stored == At(book, cell), $"{cell}: {stored} in the file, {At(book, cell)} here");
        }
        // All but these are worked out with what the file has kept: when something beside them changes, they follow.
        var kept = book.Calculator.Outside.Where(f => !f.CanCalculate).Select(f => A1.Cell(f.Row, f.Col)).Order().ToList();
        Assert.Equal(["C19", "C21", "C22", "C37", "C38", "C39", "C40"], kept);
        var ed = new Editor(book);
        ed.SetInput(book.Sheets[0], 0, 0, "3");
        Assert.Equal(("300", "101"), (At(book, "C6"), At(book, "C35") == "150.75" ? "101" : At(book, "C35")));
        ed.SetInput(book.Sheets[0], 1, 0, "körte");
        Assert.Equal(("200", "200", "200"), (At(book, "C8"), At(book, "C9"), At(book, "C33")));
        book.History.Undo();
        book.History.Undo();
        Assert.All(Seen(), s => Assert.Equal(s.Stored, At(book, s.Cell)));
    }

    [Fact]
    public void ReadAgainItShowsWhatExcelShows()
    {
        var book = Open("reader.xlsx");
        var before = Seen().ToDictionary(s => s.Cell, s => At(book, s.Cell));
        var position = book.History.Position;
        var report = Refresh(book, Open("source-after.xlsx"));
        foreach (var (cell, stored, _, open) in Seen())
        {
            Assert.True((OnlyOpen.Contains(cell) ? stored : open) == At(book, cell), $"{cell}: {open} in Excel, {At(book, cell)} here");
        }
        Assert.Equal(Seen().Count(s => s.Stored != s.Open && !OnlyOpen.Contains(s.Cell)), report.Changed);
        // OFFSET, CELL, FORMULATEXT, ISFORMULA, a range put together of two places: these are told of.
        Assert.Equal(5, report.Kept);
        // One step, back and forth.
        Assert.NotEqual(position, book.History.Position);
        book.History.Undo();
        Assert.Equal(position, book.History.Position);
        Assert.All(before, b => Assert.Equal(b.Value, At(book, b.Key)));
        // And they still follow what is beside them, with the old values.
        new Editor(book).SetInput(book.Sheets[0], 0, 0, "5");
        Assert.Equal("500", At(book, "C6"));
        book.History.Undo();
        Refresh(book, Open("source-after.xlsx"));
        book.History.Undo();
        book.History.Redo();
        Assert.Equal(("1000", "2.54", "15000"), (At(book, "C5"), At(book, "C19"), At(book, "C21")));
    }

    /// <summary>Whatever is done after it, undone and done again: the numbers are those of the time.</summary>
    [Fact]
    public void StepsAroundItDoNotMixTheNumbers()
    {
        var book = Open("reader.xlsx");
        var ed = new Editor(book);
        string All() => string.Join("|", Enumerable.Range(4, 41).Select(r => Say(book.Sheets[0].ValueAt(r, 2))));
        var states = new List<string> { All() };
        void Step(Action act)
        {
            act();
            states.Add(All());
        }
        Step(() => ed.SetInput(book.Sheets[0], 0, 0, "7"));
        Step(() => Refresh(book, Open("source-after.xlsx")));
        Step(() => ed.InsertRows(book.Sheets[0], 2, 1));
        Step(() => ed.SetInput(book.Sheets[0], 0, 0, "9"));
        Step(() => Refresh(book, Open("source.xlsx")));
        Step(() => ed.DeleteRows(book.Sheets[0], 2, 1));
        Assert.Equal(states[1].Replace("|700|", "|900|").Length, states[1].Length);
        for (var i = states.Count - 2; i >= 0; i--)
        {
            book.History.Undo();
            Assert.Equal(states[i], All());
        }
        for (var i = 1; i < states.Count; i++)
        {
            book.History.Redo();
            Assert.Equal(states[i], All());
        }
    }

    [Fact]
    public void SavedItHoldsTheNewValues()
    {
        var book = Open("reader.xlsx");
        Refresh(book, Open("source-after.xlsx"));
        var file = XlsxWriter.Write(book);
        PreservationTests.AssertValid(file);
        XlsxWriter.Verify(book, file);
        var again = XlsxReader.Read(file, Hu);
        Assert.All(Seen(), s => Assert.Equal(At(book, s.Cell), At(again, s.Cell)));
        new Editor(again).SetInput(again.Sheets[0], 0, 0, "3");
        Assert.Equal("3000", At(again, "C6"));
        // Where it is stands there as before, in every way the file has said it.
        Assert.Equal(["source.xlsx", @"file:///C:\Adatok\Családi%20pénz\source.xlsx"], again.Others.All[0]!.Addresses);
        // Excel would lose what it cannot work out while the other one is shut, were it asked to work out everything.
        Assert.Null((string?)again.Xml!.Element(Sheet.Ns + "calcPr")?.Attribute("fullCalcOnLoad"));
    }

    [Fact]
    public void AnotherFileCanTakeItsPlace()
    {
        var book = Open("below.xlsx");
        Assert.Equal(["/Adatok/Családi%20pénz/source.xlsx", @"file:///C:\Adatok\Családi%20pénz\source.xlsx", "../source.xlsx"], book.Others.All[0]!.Addresses);
        Assert.Equal("source.xlsx", book.Others.All[0]!.Name);
        Refresh(book, Open("source-after.xlsx"), @"file:///D:\Új\árak 2.xlsx");
        Assert.Equal([@"file:///D:\Új\árak 2.xlsx"], book.Others.All[0]!.Addresses);
        Assert.Equal(("1000", "='[árak 2.xlsx]Árak'!B2"), (At(book, "C5"), new Editor(book).EditText(book.Sheets[0], 4, 2)));
        var again = XlsxReader.Read(XlsxWriter.Write(book), Hu);
        PreservationTests.AssertValid(XlsxWriter.Write(again));
        Assert.Equal([@"file:///D:\Új\árak 2.xlsx"], again.Others.All[0]!.Addresses);
        book.History.Undo();
        Assert.Equal(3, book.Others.All[0]!.Addresses.Count);
        Assert.Equal("100", At(book, "C5"));
    }

    /// <summary>People see what it is called, and write it like that.</summary>
    [Fact]
    public void FormulasNameTheOtherWorkbook()
    {
        var book = Open("reader.xlsx");
        var (ed, s) = (new Editor(book), book.Sheets[0]);
        Assert.Equal("=[source.xlsx]Árak!B2*A1", ed.EditText(s, 5, 2));
        Assert.Equal("=SZUM([source.xlsx]Hó1:Hó3!B4)", ed.EditText(s, 16, 2));
        Assert.Equal("=[source.xlsx]!Kulcs", ed.EditText(s, 17, 2));
        // Entered as it stands, nothing is another formula; and what the file has asked for before can be asked for again.
        ed.SetInput(s, 5, 2, ed.EditText(s, 5, 2));
        Assert.False(book.History.CanUndo);
        foreach (var typed in new[] { "=[source.xlsx]Árak!B2*A1+1", "='[source.xlsx]Árak'!B2*A1+1", "='C:\\Adatok\\Családi pénz\\[source.xlsx]Árak'!B2*A1+1", "=[1]Árak!B2*A1+1" })
        {
            ed.SetInput(s, 60, 2, typed);
            Assert.Equal(("201", "[1]Árak!B2*A1+1"), (At(book, "C61"), s.Cells.Get(60, 2)!.Formula!.FileText(60, 2)));
        }
        // One nobody has asked for so far stays a name: Excel looks for it. There is no number for it until then.
        foreach (var typed in new[] { "=[másik.xlsx]Árak!B2", "='D:\\Máshol\\[source.xlsx]Árak'!B2", "=[másik.xlsx]!Kulcs" })
        {
            ed.SetInput(s, 61, 2, typed);
            Assert.Equal(("E2023", typed), (At(book, "C62"), ed.EditText(s, 61, 2)));
        }
        // With a number the file does not have Excel takes all of it for damaged.
        foreach (var typed in new[] { "=[2]Árak!B2", "=SZUM([0]Árak!B2:B3;1)", "=[77]!Kulcs" })
        {
            Assert.Equal("Typing_OtherBook", Assert.Throws<FormulaException>(() => ed.SetInput(s, 61, 2, typed)).Key);
        }
        Assert.Equal("Typing_OtherBook", Assert.Throws<FormulaException>(() => new Calc("hu-HU")["A1"] = "=[1]Árak!B2").Key);
    }

    /// <summary>A copy of a formula that has not been read yet must not show the number of the cell it was copied from.</summary>
    [Fact]
    public void CopiesHaveNoNumberOfTheirOwnUntilTheyAreRead()
    {
        var book = Open("reader.xlsx");
        var (ed, s) = (new Editor(book), book.Sheets[0]);
        // All of the column B has been asked for by others, but of F only the second row.
        ed.SetInput(s, 60, 4, "=[source.xlsx]Árak!B6");
        ed.SetInput(s, 60, 5, "=[source.xlsx]Árak!F2");
        ed.Fill(s, Calc.Range("E61:F61"), Calc.Range("E61:F63"), FillHow.Copy);
        Assert.Equal(["500", "0", "0", "5", "E2023", "E2023"], new[] { "E61", "E62", "E63", "F61", "F62", "F63" }.Select(c => At(book, c)));
        Refresh(book, Open("source-after.xlsx"));
        Assert.Equal(["5000", "0", "0", "5", "0", "0"], new[] { "E61", "E62", "E63", "F61", "F62", "F63" }.Select(c => At(book, c)));
        // A function nobody knows here is no other.
        var c = new Calc();
        c["A1"] = "=NOSUCH(B1)";
        c.S.Cells.Get(0, 0)!.Formula!.Result = 5;
        c.S.Cells.Get(0, 0)!.Formula!.HasStoredResult = true;
        c.Ed.Fill(c.S, Calc.Range("A1:A1"), Calc.Range("A1:A2"), FillHow.Copy);
        Assert.NotEqual("5", c["A2"]);
    }

    /// <summary>A sheet that is gone from the other workbook takes nothing with it.</summary>
    [Fact]
    public void WhatIsGoneKeepsItsOldValues()
    {
        var book = Open("reader.xlsx");
        var source = Open("source-after.xlsx");
        new Editor(source).DeleteSheet(source.FindSheet("Hó2")!);
        var other = book.Others.All[0]!;
        var content = OtherReading.Take(source, other, OtherReading.WishesFor(book, other));
        Assert.Equal(["Hó2"], content.Missing);
        new Editor(book).SetOther(other, content, book.Sheets[0]);
        Assert.Equal("1000", At(book, "C5"));
        var file = XlsxWriter.Write(book);
        PreservationTests.AssertValid(file);
        var again = XlsxReader.Read(file, Hu);
        Assert.Equal(At(book, "C17"), At(again, "C17"));
        // Renamed altogether: every number stays, and it is told that they do.
        var all = Open("reader.xlsx");
        var empty = Workbook.Create(Hu, "Más");
        var report = new Editor(all).SetOther(all.Others.All[0]!, OtherReading.Take(empty, all.Others.All[0]!, OtherReading.WishesFor(all, all.Others.All[0]!)), all.Sheets[0]);
        Assert.Equal(0, report.Changed);
        Assert.All(Seen(), s => Assert.Equal(s.Stored, At(all, s.Cell)));
    }

    /// <summary>What a file has kept wrong, or not at all, does not get into the numbers: what stood there stays.</summary>
    [Theory]
    [InlineData("B2", "<v>100</v>", "<v>5</v>")]
    [InlineData("B2", "<cell r=\"B2\"><v>100</v></cell>", "")]
    [InlineData("B2", "<sheetDataSet>", "<sheetDataSet><!-- -->")]
    public void AFileThatHasNotKeptEnoughIsNotTrusted(string cell, string old, string now)
    {
        var file = Edit(Sample("reader.xlsx"), "xl/externalLinks/externalLink1.xml", x => x.Replace(old, now));
        var book = XlsxReader.Read(file, Hu);
        Assert.All(Seen(), s => Assert.Equal(s.Stored, At(book, s.Cell)));
        new Editor(book).SetInput(book.Sheets[0], 0, 0, "3");
        Assert.Equal(now.Contains("<!--") ? "300" : "200", At(book, "C6"));
        Assert.NotNull(cell);
        Refresh(book, Open("source-after.xlsx"));
        Assert.Equal("3000", At(book, "C6"));
        book.History.Undo();
        book.History.Undo();
        Assert.All(Seen(), s => Assert.Equal(s.Stored, At(book, s.Cell)));
    }

    internal static byte[] Edit(byte[] file, string part, Func<string, string> change)
    {
        using var ms = new MemoryStream();
        ms.Write(file);
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Update, true))
        {
            var entry = zip.GetEntry(part)!;
            string text;
            using (var r = new StreamReader(entry.Open()))
            {
                text = r.ReadToEnd();
            }
            entry.Delete();
            using var w = new StreamWriter(zip.CreateEntry(part).Open());
            w.Write(change(text));
        }
        return ms.ToArray();
    }

    private static Workbook Homed(Workbook book, string folder)
    {
        book.HomeFolder = folder;
        return book;
    }

    /// <summary>For Excel itself to look at (MATRIX_EXCEL; excel/links.sh outside of this repository): files that were read again here, with names, tables, another file, a sheet that is gone, and marks that were taken off.</summary>
    [Fact]
    public void FilesForExcelAreWritten()
    {
        if (Environment.GetEnvironmentVariable("MATRIX_EXCEL") is not { Length: > 0 } folder)
        {
            return;
        }
        folder = Directory.CreateDirectory(Path.Combine(folder, "links-here")).FullName;
        File.WriteAllBytes(Path.Combine(folder, "source.xlsx"), Sample("source-after.xlsx"));
        void Write(string name, Workbook book) => File.WriteAllBytes(Path.Combine(folder, name), XlsxWriter.Write(book));
        var first = Open("reader.xlsx");
        Write("reader-as-it-was.xlsx", first);
        Refresh(first, Open("source-after.xlsx"));
        Write("reader-read.xlsx", first);
        new Editor(first).SetInput(first.Sheets[0], 0, 0, "3");
        new Editor(first).InsertRows(first.Sheets[0], 2, 2);
        Write("reader-changed.xlsx", first);
        var other = Open("below.xlsx");
        Refresh(other, Open("source-after.xlsx"), "source.xlsx");
        Write("reader-moved.xlsx", other);
        var (gone, source) = (Open("reader.xlsx"), Open("source-after.xlsx"));
        new Editor(source).DeleteSheet(source.FindSheet("Hó2")!);
        Refresh(gone, source);
        Write("reader-gone.xlsx", gone);
        // The file has kept a wrong number (5), and something has changed beside it: Excel is told to work out what this program did not.
        var behind = XlsxReader.Read(Edit(Sample("reader.xlsx"), "xl/externalLinks/externalLink1.xml", x => x.Replace("<v>100</v>", "<v>5</v>", StringComparison.Ordinal)), Hu);
        new Editor(behind).SetInput(behind.Sheets[0], 0, 0, "3");
        Assert.Equal("200", At(behind, "C6"));
        Write("reader-behind.xlsx", behind);
        var (hidden, uneven) = (Open("reader.xlsx"), Open("source-after.xlsx"));
        new Editor(uneven).HideRows(uneven.Sheets[0], 3, 3, true);
        new Editor(hidden).SetInput(hidden.Sheets[0], 60, 0, "=[source.xlsx]!KULCS");
        new Editor(hidden).SetInput(hidden.Sheets[0], 60, 1, "=[source.xlsx]Árak!kulcs");
        Refresh(hidden, uneven);
        Write("reader-hidden.xlsx", hidden);
        File.WriteAllBytes(Path.Combine(folder, "reader-elsewhere.xlsx"), XlsxWriter.Write(Homed(hidden, folder), folder: @"D:\Nincs ilyen"));
        var c = new Calc("hu-HU").Fill("A1", "1|=A1*2/2|=A2*2/3|=A3*3/4|=A4*2/5|=A5*2/6|7/7|=A7*2/8|=A8*2/9|=SZUM(B1:B7)");
        c["C1"] = "=1/0";
        foreach (var s in c.S.Suspects.All())
        {
            c.Ed.SetQuiet(c.S, [Area.Of(s.At.Row, s.At.Col)], s.Kind, true);
        }
        Write("quiet.xlsx", c.Book);
        // A name nobody has asked for before.
        new Editor(first).SetInput(first.Sheets[0], 70, 2, "=[masik.xlsx]Munka1!A1");
        Write("unknown-name.xlsx", first);
    }

    /// <summary>Whoever works by himself does not get at it, and a recording only knows that something was left out.</summary>
    [Fact]
    public void MacrosAndRecordingsDoNotReadOthers()
    {
        var book = Open("reader.xlsx");
        var other = book.Others.All[0]!;
        var ed = new Editor(book) { IsFenced = true };
        var content = OtherReading.Take(Open("source-after.xlsx"), other, OtherReading.WishesFor(book, other));
        Assert.Equal("refused.othersGone", Assert.Throws<EditRefusedException>(() => ed.SetOther(other, content, book.Sheets[0])).Key);
        ed.IsFenced = false;
        using (var recorder = new Recorder(ed, book.Sheets[0], new CellPos(0, 0)))
        {
            ed.SetOther(other, content, book.Sheets[0]);
            Assert.IsType<SkippedStep>(Assert.Single(recorder.Steps));
        }
        // Sheets that are together: only one of them would be told.
        ed.AddSheet(1, "Másik");
        ed.SetTogether([book.Sheets[0], book.Sheets[1]]);
        Assert.Throws<EditRefusedException>(() => ed.SetOther(book.Others.All[0]!, content, book.Sheets[0]));
    }

    /// <summary>Something another program is asked for while it runs is none of this, and stays what it was.</summary>
    [Fact]
    public void OtherProgramsAreLeftAlone()
    {
        var file = Edit(Sample("reader.xlsx"), "xl/externalLinks/externalLink1.xml", _ => "<externalLink xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><ddeLink ddeService=\"cmd\" ddeTopic=\"/c calc\"><ddeItems><ddeItem name=\"x\" advise=\"1\"/></ddeItems></ddeLink></externalLink>");
        var book = XlsxReader.Read(file, Hu);
        var other = Assert.Single(book.Others.All)!;
        Assert.False(other.IsBook);
        Assert.Empty(other.Addresses);
        Assert.All(Seen(), s => Assert.Equal(s.Stored, At(book, s.Cell)));
        Assert.Throws<EditRefusedException>(() => Refresh(book, Open("source-after.xlsx")));
    }

    /// <summary>Damaged and made up: the workbook opens, its numbers are those of the file, and whatever is read afterwards can be saved.</summary>
    [Fact]
    public void DamagedOnesDoNoHarm()
    {
        var (seed, rounds) = Environment.GetEnvironmentVariable("MATRIX_LONG") is { } given && given.Split('x') is [var a, var b] ? (int.Parse(a, CultureInfo.InvariantCulture), int.Parse(b, CultureInfo.InvariantCulture)) : (1, 40);
        var random = new Random(seed);
        string[] odd = ["", "-1", "0", "1", "99999999999", "1048577", "XFE1", "A0", "NaN", "INF", "1E999", "_x0000_", "=1", "#REF!", "[1]Árak!A1", "\\\\server\\share\\a.xlsx", "str", "b", "e", "d", "true"];
        for (var round = 0; round < rounds; round++)
        {
            var file = Edit(Sample(random.Next(2) == 0 ? "reader.xlsx" : "below.xlsx"), "xl/externalLinks/externalLink1.xml", text =>
            {
                var xml = XElement.Parse(text);
                for (var i = random.Next(1, 9); i > 0; i--)
                {
                    var all = xml.Descendants().ToList();
                    if (all.Count == 0)
                    {
                        break;
                    }
                    var e = all[random.Next(all.Count)];
                    switch (random.Next(5))
                    {
                        case 0: e.Remove(); break;
                        case 1: e.AddAfterSelf(new XElement(e)); break;
                        case 2 when e.Attributes().Where(x => !x.IsNamespaceDeclaration).ToList() is { Count: > 0 } those: those[random.Next(those.Count)].Value = odd[random.Next(odd.Length)]; break;
                        case 3 when !e.HasElements: e.Value = odd[random.Next(odd.Length)].Replace("\0", ""); break;
                        default: all[random.Next(all.Count)].Add(new XElement(e)); break;
                    }
                }
                return xml.ToString(SaveOptions.DisableFormatting);
            });
            try
            {
                var book = XlsxReader.Read(file, Hu);
                Assert.All(Seen(), s => Assert.Equal(s.Stored, At(book, s.Cell)));
                if (book.Others.All.FirstOrDefault() is { IsBook: true })
                {
                    try
                    {
                        Refresh(book, Open("source-after.xlsx"));
                    }
                    catch (EditRefusedException)
                    {
                        continue;
                    }
                    PreservationTests.AssertValid(XlsxWriter.Write(book));
                    var again = XlsxReader.Read(XlsxWriter.Write(book), Hu);
                    Assert.All(Seen(), s => Assert.Equal(At(book, s.Cell), At(again, s.Cell)));
                    book.History.Undo();
                    Assert.All(Seen(), s => Assert.Equal(s.Stored, At(book, s.Cell)));
                }
            }
            catch (Exception e) when (e is not Matrix.Common.Files.FileOpenException)
            {
                throw new InvalidOperationException($"seed {seed}, round {round}: {e.Message}", e);
            }
        }
    }

    /// <summary>The file that is read can be damaged as well, or made up by somebody who means harm: it is refused, or something of it is taken, and what is written from that is a valid file.</summary>
    [Fact]
    public void WhatIsReadCanBeDamaged()
    {
        var (seed, rounds) = Environment.GetEnvironmentVariable("MATRIX_LONG") is { } given && given.Split('x') is [var a, var b] ? (int.Parse(a, CultureInfo.InvariantCulture), int.Parse(b, CultureInfo.InvariantCulture)) : (1, 60);
        var random = new Random(seed);
        string[] odd = ["", "-1", "0", "1", "99999999999", "1048577", "XFE1", "A0", "NaN", "INF", "-1E999", "_x0000_", "_xD800_", "=1", "#REF!", ((char)0xFFFD).ToString(), "str", "b", "e", "d", "n", "s", "true", new string('x', 40000)];
        var (taken, refused) = (0, 0);
        for (var round = 0; round < rounds; round++)
        {
            var file = Sample("source-after.xlsx");
            List<string> parts;
            using (var zip = new ZipArchive(new MemoryStream(file)))
            {
                parts = [.. zip.Entries.Select(e => e.FullName).Where(n => n.StartsWith("xl/", StringComparison.Ordinal) && n.EndsWith(".xml", StringComparison.Ordinal))];
            }
            foreach (var part in Enumerable.Range(0, random.Next(1, 4)).Select(_ => parts[random.Next(parts.Count)]).Distinct())
            {
                file = Edit(file, part, text =>
                {
                    var xml = XElement.Parse(text);
                    for (var i = random.Next(1, 12); i > 0; i--)
                    {
                        var all = xml.Descendants().ToList();
                        if (all.Count == 0)
                        {
                            break;
                        }
                        var e = all[random.Next(all.Count)];
                        switch (random.Next(5))
                        {
                            case 0: e.Remove(); break;
                            case 1: e.AddAfterSelf(new XElement(e)); break;
                            case 2 when e.Attributes().Where(x => !x.IsNamespaceDeclaration).ToList() is { Count: > 0 } those: those[random.Next(those.Count)].Value = odd[random.Next(odd.Length)]; break;
                            case 3 when !e.HasElements: e.Value = odd[random.Next(odd.Length)]; break;
                            default: all[random.Next(all.Count)].Add(new XElement(e)); break;
                        }
                    }
                    return xml.ToString(SaveOptions.DisableFormatting);
                });
            }
            try
            {
                var book = Open(random.Next(2) == 0 ? "reader.xlsx" : "below.xlsx");
                try
                {
                    Refresh(book, XlsxReader.Read(file, Hu));
                }
                catch (Exception e) when (e is Matrix.Common.Files.FileOpenException or EditRefusedException)
                {
                    refused++;
                    Assert.All(Seen(), s => Assert.Equal(s.Stored, At(book, s.Cell)));
                    continue;
                }
                taken++;
                var written = XlsxWriter.Write(book);
                PreservationTests.AssertValid(written);
                var again = XlsxReader.Read(written, Hu);
                Assert.All(Seen(), s => Assert.Equal(At(book, s.Cell), At(again, s.Cell)));
                book.History.Undo();
                Assert.All(Seen(), s => Assert.Equal(s.Stored, At(book, s.Cell)));
            }
            catch (Exception e)
            {
                throw new InvalidOperationException($"seed {seed}, round {round}: {e.Message}", e);
            }
        }
        Assert.True(taken > rounds / 4, $"{taken} taken, {refused} refused");
    }

    /// <summary>Names of sheets Excel would not have, on sheets nobody asks for: the others are found all the same, and the file is one for Excel.</summary>
    [Fact]
    public void OddNamesOfOtherSheetsDoNoHarm()
    {
        var (book, plain) = (Open("reader.xlsx"), Open("reader.xlsx"));
        var with = Open("source-after.xlsx");
        new Editor(with).AddSheet(0, "Ideiglenes");
        // A name that is too long, at a place that counts.
        var file = Edit(XlsxWriter.Write(with), "xl/workbook.xml", text => text.Replace("name=\"Ideiglenes\"", $"name=\"{new string('x', 40)}\"", StringComparison.Ordinal));
        Refresh(book, XlsxReader.Read(file, Hu));
        Refresh(plain, Open("source-after.xlsx"));
        Assert.All(Seen(), s => Assert.Equal(At(plain, s.Cell), At(book, s.Cell)));
        PreservationTests.AssertValid(XlsxWriter.Write(book));
        Assert.All(book.Others.All[0]!.SheetNames, n => Assert.True(n.Length <= 31));
    }

    /// <summary>SUMIF adds as many cells as it tests, however few it names: all of them have to be read.</summary>
    [Fact]
    public void AShortRangeToAddIsReadAsFarAsItIsAdded()
    {
        var book = Open("reader.xlsx");
        var (ed, s) = (new Editor(book), book.Sheets[0]);
        ed.SetInput(s, 60, 0, "=SZUMHA([source.xlsx]Árak!A2:A6;\"<>körte\";[source.xlsx]Árak!F2)");
        ed.SetInput(s, 60, 1, "=ÁTLAGHA([source.xlsx]Árak!A2:A6;\"<>körte\";[source.xlsx]Árak!G2)");
        // Only the first of them is in the file: then there is no sum yet.
        Assert.Equal(("E2023", "E2023"), (At(book, "A61"), At(book, "B61")));
        var source = Open("source-after.xlsx");
        new Editor(source).SetInput(source.Sheets[0], 4, 5, "30");
        new Editor(source).SetInput(source.Sheets[0], 5, 6, "9");
        Refresh(book, source);
        Assert.Equal(("35", "8"), (At(book, "A61"), At(book, "B61")));
        // The first range is here and the cells to add are there.
        for (var i = 0; i < 5; i++)
        {
            ed.SetInput(s, 70 + i, 0, i == 3 ? "igen" : "nem");
        }
        ed.SetInput(s, 60, 2, "=SZUMHA(A71:A75;\"igen\";[source.xlsx]Árak!C2)");
        Assert.Equal("45003", At(book, "C61"));
        ed.SetInput(s, 60, 3, "=SZUMHA(A71:A75;\"igen\";[source.xlsx]Hó1!B1)");
        Assert.Equal("E2023", At(book, "D61"));
        Refresh(book, source);
        Assert.NotEqual("E2023", At(book, "D61"));
    }

    /// <summary>Hidden rows over there, and sums among the cells, count in another way for SUBTOTAL: where there are some, the last result stays, and that is said. Excel adds up all of them while the other one is shut.</summary>
    [Theory]
    [InlineData("=RÉSZÖSSZEG(9;[source.xlsx]Árak!B2:B6)")]
    [InlineData("=RÉSZÖSSZEG(109;[source.xlsx]Árak!B2:B6)")]
    [InlineData("=ÖSSZESÍT(9;5;[source.xlsx]Árak!B2:B6)")]
    public void SubtotalsOfOthersStayWhereRowsAreHidden(string formula)
    {
        foreach (var change in new Action<Editor, Sheet>?[] { null, (ed, s) => ed.HideRows(s, 3, 3, true), (ed, s) => ed.SetInput(s, 4, 1, "=RÉSZÖSSZEG(9;B2:B4)") })
        {
            var book = Open("reader.xlsx");
            var (ed, s) = (new Editor(book), book.Sheets[0]);
            ed.SetInput(s, 60, 0, formula);
            // Excel has added up the same cells for another formula of the file: there were none.
            Assert.Equal("1500", At(book, "A61"));
            ed.SetInput(s, 60, 1, formula.Replace("B2:B6", "D2:D2", StringComparison.Ordinal));
            Assert.Equal("E2023", At(book, "B61"));
            var source = Open("source-after.xlsx");
            change?.Invoke(new Editor(source), source.Sheets[0]);
            var report = Refresh(book, source);
            Assert.Equal((change is null ? "15000" : "1500", change is null ? "15000" : "1500"), (At(book, "A61"), At(book, "C42")));
            Assert.Equal(change is null ? 0 : 2, report.Kept - OnlyOpen.Length);
            // Saved and opened again it is still what it was, whatever changes here.
            var again = XlsxReader.Read(XlsxWriter.Write(book), Hu);
            new Editor(again).SetInput(again.Sheets[0], 0, 0, "3");
            Assert.Equal((At(book, "A61"), At(book, "C42")), (At(again, "A61"), At(again, "C42")));
        }
    }

    /// <summary>What the file itself is not sure of is not taken for empty; what stands in it counts.</summary>
    [Fact]
    public void AnUnknownCellIsNoEmptyCell()
    {
        static byte[] Doubtful(string gone) => Edit(Sample("reader.xlsx"), "xl/externalLinks/externalLink1.xml", x => x.Replace(gone, "", StringComparison.Ordinal).Replace("<sheetData sheetId=\"0\">", "<sheetData sheetId=\"0\" refreshError=\"1\">", StringComparison.Ordinal));
        var book = XlsxReader.Read(Doubtful("<cell r=\"B2\"><v>100</v></cell>"), Hu);
        var (ed, s) = (new Editor(book), book.Sheets[0]);
        Assert.All(Seen(), x => Assert.Equal(x.Stored, At(book, x.Cell)));
        ed.SetInput(s, 60, 0, "=[source.xlsx]Árak!B2*2");
        ed.SetInput(s, 60, 1, "=[source.xlsx]Árak!B3*2");
        ed.SetInput(s, 60, 2, "=SZUM([source.xlsx]Árak!B3:B6)");
        ed.SetInput(s, 60, 3, "=SZUM([source.xlsx]Árak!B2:B6)");
        ed.SetInput(s, 60, 4, "=HA(MA()>0;[source.xlsx]Árak!B2;0)");
        Assert.Equal(("E2023", "400", "1400", "E2023", "E2023"), (At(book, "A61"), At(book, "B61"), At(book, "C61"), At(book, "D61"), At(book, "E61")));
        Refresh(book, Open("source-after.xlsx"));
        Assert.Equal(("2000", "4000"), (At(book, "A61"), At(book, "B61")));
        Assert.DoesNotContain("E2023", new[] { "C61", "D61", "E61" }.Select(c => At(book, c)));

        // Opening it changes nothing, not even where today's date is asked for.
        var today = XlsxReader.Read(Edit(Doubtful("<cell r=\"B2\"><v>100</v></cell>"), "xl/worksheets/sheet1.xml", x => x.Replace("<f>[1]Árak!B2*A1</f>", "<f>IF(TODAY()&gt;0,[1]Árak!B2*A1,0)</f>", StringComparison.Ordinal)), Hu);
        Assert.Contains("TODAY", today.Sheets[0].Cells.Get(5, 2)!.Formula!.FileText(5, 2));
        today.Calculator.Recalculate();
        Assert.Equal("200", At(today, "C6"));
    }

    /// <summary>A formula that did not fit reads two workbooks: it is let go when both have been read again, in whatever order.</summary>
    [Fact]
    public void TwoWorkbooksAreReadOneAfterTheOther()
    {
        var file = Edit(Sample("reader.xlsx"), "xl/externalLinks/externalLink1.xml", x => x.Replace("<cell r=\"B2\"><v>100</v></cell>", "<cell r=\"B2\"><v>5</v></cell>", StringComparison.Ordinal));
        file = Edit(file, "xl/worksheets/sheet1.xml", x => x.Replace("<f>[1]Árak!B2*A1</f>", "<f>[1]Árak!B2*A1+[2]Árak!B3*0</f>", StringComparison.Ordinal));
        file = Edit(file, "xl/workbook.xml", x => x.Replace("</externalReferences>", "<externalReference r:id=\"rIdSecond\"/></externalReferences>", StringComparison.Ordinal));
        file = Edit(file, "xl/_rels/workbook.xml.rels", x => x.Replace("</Relationships>", "<Relationship Id=\"rIdSecond\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/externalLink\" Target=\"externalLinks/externalLink2.xml\"/></Relationships>", StringComparison.Ordinal));
        file = Edit(file, "[Content_Types].xml", x => x.Replace("</Types>", "<Override PartName=\"/xl/externalLinks/externalLink2.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.externalLink+xml\"/></Types>", StringComparison.Ordinal));
        file = Copied(file, "xl/externalLinks/externalLink1.xml", "xl/externalLinks/externalLink2.xml", x => x);
        file = Copied(file, "xl/externalLinks/_rels/externalLink1.xml.rels", "xl/externalLinks/_rels/externalLink2.xml.rels", x => x.Replace("source.xlsx", "second.xlsx", StringComparison.Ordinal));
        for (var first = 0; first < 2; first++)
        {
            var book = XlsxReader.Read(file, Hu);
            Assert.Equal(["source.xlsx", "second.xlsx"], book.Others.All.Select(o => o!.Name));
            Assert.Equal("200", At(book, "C6"));
            OthersReport Read(int which) => new Editor(book).SetOther(book.Others.All[which]!, OtherReading.Take(Open("source-after.xlsx"), book.Others.All[which]!, OtherReading.WishesFor(book, book.Others.All[which]!)), book.Sheets[0]);
            Assert.Equal(1, Read(first).Waiting);
            Assert.Equal("200", At(book, "C6"));
            Assert.Equal(0, Read(1 - first).Waiting);
            Assert.Equal("2000", At(book, "C6"));
            // What was read before stays read, whatever is taken back after it.
            book.History.Undo();
            Assert.Equal("200", At(book, "C6"));
            book.History.Redo();
            Assert.Equal("2000", At(book, "C6"));
            Assert.Equal(2, OtherReading.UsersIn(book).Count);
        }
    }

    private static byte[] Copied(byte[] file, string part, string to, Func<string, string> change)
    {
        using var ms = new MemoryStream();
        ms.Write(file);
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Update, true))
        {
            string text;
            using (var r = new StreamReader(zip.GetEntry(part)!.Open()))
            {
                text = r.ReadToEnd();
            }
            using var w = new StreamWriter(zip.CreateEntry(to).Open());
            w.Write(change(text));
        }
        return ms.ToArray();
    }

    /// <summary>A sheet here that is called like the one over there: sorting must not lead a formula to another cell of the other workbook.</summary>
    [Fact]
    public void SortingLeavesThemOnTheirCells()
    {
        var book = Open("reader.xlsx");
        var (ed, s) = (new Editor(book), book.Sheets[0]);
        ed.RenameSheet(s, "Árak");
        for (var i = 0; i < 4; i++)
        {
            ed.SetInput(s, 60 + i, 0, (4 - i).ToString(Hu));
            ed.SetInput(s, 60 + i, 1, $"=[source.xlsx]Árak!B{61 + i}");
            ed.SetInput(s, 60 + i, 2, $"=[source.xlsx]Árak!B{2 + i}");
        }
        var before = new[] { "C61", "C62", "C63", "C64" }.Select(c => At(book, c)).ToList();
        Assert.Equal(["100", "200", "300", "400"], before);
        ed.Sort(s, Calc.Range("A61:C64"), [new SortKey(0, false)], false);
        Assert.Equal(["400", "300", "200", "100"], new[] { "C61", "C62", "C63", "C64" }.Select(c => At(book, c)));
        Assert.Equal("[1]Árak!B64", s.Cells.Get(60, 1)!.Formula!.FileText(60, 1));
    }

    /// <summary>What has fallen behind here because this program cannot work it out, Excel is told to work out: it does not do so by itself where there are other workbooks.</summary>
    [Fact]
    public void ExcelIsToldOfWhatHasFallenBehind()
    {
        static string Told(Workbook book) => string.Join(' ', XElement.Parse(System.Text.Encoding.UTF8.GetString(Common.Ooxml.OoxmlPackage.Read(XlsxWriter.Write(book)).Bytes("xl/worksheets/sheet1.xml")!)).Descendants(Sheet.Ns + "f").Where(f => (string?)f.Attribute("ca") == "1").Select(f => (string?)f.Parent!.Attribute("r")));
        var book = XlsxReader.Read(Edit(Sample("reader.xlsx"), "xl/externalLinks/externalLink1.xml", x => x.Replace("<v>100</v>", "<v>5</v>", StringComparison.Ordinal)), Hu);
        var before = Told(book);
        Assert.DoesNotContain("C6", before.Split(' '));
        new Editor(book).SetInput(book.Sheets[0], 0, 0, "3");
        Assert.Equal("200", At(book, "C6"));
        Assert.Contains("C6", Told(book).Split(' '));
        PreservationTests.AssertValid(XlsxWriter.Write(book));
        // Read again it is up to date.
        Refresh(book, Open("source-after.xlsx"));
        Assert.DoesNotContain("C6", Told(book).Split(' '));
    }

    /// <summary>A chart can read the other workbook without cells between.</summary>
    [Fact]
    public void ChartsShowTheNewNumbers()
    {
        var book = Open("reader.xlsx");
        var (ed, s) = (new Editor(book), book.Sheets[0]);
        for (var i = 0; i < 5; i++)
        {
            ed.SetInput(s, 60 + i, 7, "név " + i);
            ed.SetInput(s, 60 + i, 8, (i + 1).ToString(Hu));
        }
        ed.AddChart(s, new ChartForm(ChartKind.Column), ed.ChartSourceFor(s, [Calc.Range("H61:I65")]), "Próba", PivotChartTests.Place);
        var file = XlsxWriter.Write(book);
        var part = Common.Ooxml.OoxmlPackage.Read(file).PartNames.Single(p => p.StartsWith("xl/charts/chart", StringComparison.Ordinal) && p.EndsWith(".xml", StringComparison.Ordinal));
        file = Edit(file, part, x => System.Text.RegularExpressions.Regex.Replace(x, @"<c:f>[^<]*\$I\$61:\$I\$65</c:f>", "<c:f>[1]Árak!$B$2:$B$6</c:f>"));
        var with = XlsxReader.Read(file, Hu);
        Assert.True(OtherReading.UsersIn(with)[with.Others.All[0]!].HasCharts);
        double?[] Shown(Workbook b) => [.. ChartData.Of(Chart.Of(b.Sheets[0], Drawing.Of(b.Sheets[0]).Single(d => d.Kind == DrawingKind.Chart))!, b.Sheets[0]).Series[0].Values];
        Assert.Equal([100, 200, 300, 400, 500], Shown(with));
        Refresh(with, Open("source-after.xlsx"));
        Assert.Equal([1000, 2000, 3000, 4000, 5000], Shown(with));
        var again = XlsxReader.Read(XlsxWriter.Write(with), Hu);
        Assert.Equal([1000, 2000, 3000, 4000, 5000], Shown(again));
        with.History.Undo();
        Assert.Equal([100, 200, 300, 400, 500], Shown(with));
    }

    /// <summary>A file that counts its days from 1904 is told of.</summary>
    [Fact]
    public void OtherDaysAreToldOf()
    {
        var book = Open("reader.xlsx");
        var file = Edit(Sample("source-after.xlsx"), "xl/workbook.xml", x => x.Replace("<workbookPr ", "<workbookPr date1904=\"1\" ", StringComparison.Ordinal));
        var other = book.Others.All[0]!;
        Assert.True(OtherReading.Take(XlsxReader.Read(file, Hu), other, OtherReading.WishesFor(book, other), book.Date1904).HasOtherDays);
        Assert.False(OtherReading.Take(Open("source-after.xlsx"), other, OtherReading.WishesFor(book, other), book.Date1904).HasOtherDays);
    }

    /// <summary>Saved into another folder it still reads the same file, not one of the same name that happens to lie there.</summary>
    [Fact]
    public void SavedElsewhereItReadsTheSameFile()
    {
        var book = Open("reader.xlsx");
        string[] Links(string? folder) => [.. XlsxReader.Read(XlsxWriter.Write(book, folder: folder), Hu).Others.All[0]!.Addresses];
        string[] old = ["source.xlsx", @"file:///C:\Adatok\Családi%20pénz\source.xlsx"];
        Assert.Equal(old, Links(@"D:\Máshol"));
        book.HomeFolder = @"C:\Pénz";
        Assert.Equal(old, Links(null));
        Assert.Equal(old, Links(@"c:\pénz\"));
        Assert.Equal([@"file:///C:\Pénz\source.xlsx", old[1]], Links(@"D:\Máshol"));
        // In the workbook itself nothing changes: it is still open here, and may be saved again anywhere.
        Assert.Equal(old, book.Others.All[0]!.Addresses);
        PreservationTests.AssertValid(XlsxWriter.Write(book, folder: @"D:\Máshol"));
    }

    /// <summary>Asked for in two ways a name is still one name.</summary>
    [Fact]
    public void ANameIsKeptOnce()
    {
        var book = Open("reader.xlsx");
        var ed = new Editor(book);
        ed.SetInput(book.Sheets[0], 60, 0, "=[source.xlsx]!KULCS");
        ed.SetInput(book.Sheets[0], 60, 1, "=[source.xlsx]Árak!kulcs");
        Refresh(book, Open("source-after.xlsx"));
        var names = book.Others.All[0]!.Names.Select(n => (n.Name.ToUpperInvariant(), n.Sheet)).ToList();
        Assert.Equal(names.Distinct(), names);
        Assert.Equal(At(book, "A61"), At(book, "B61"));
        PreservationTests.AssertValid(XlsxWriter.Write(book));
    }

    /// <summary>A small file that asks for a great deal opens all the same, and soon.</summary>
    [Fact, Trait("Category", "Speed")]
    public void ALargeListOfSheetsIsNoTrouble()
    {
        const int many = 20_000;
        var file = Edit(Sample("reader.xlsx"), "xl/externalLinks/externalLink1.xml", x => x.Replace("</sheetNames>", string.Concat(Enumerable.Range(1, many - 4).Select(i => $"<sheetName val=\"S{i}\"/>")) + "</sheetNames>", StringComparison.Ordinal)
            .Replace("</sheetDataSet>", string.Concat(Enumerable.Range(4, many - 4).Select(i => $"<sheetData sheetId=\"{i}\"/>")) + "</sheetDataSet>", StringComparison.Ordinal)
            .Replace("</definedNames>", string.Concat(Enumerable.Range(1, many).Select(i => $"<definedName name=\"N{i}\" refersTo=\"='Árak'!$B${i}\"/>")) + "</definedNames>", StringComparison.Ordinal));
        file = Edit(file, "xl/worksheets/sheet1.xml", x => x.Replace("</sheetData>", string.Concat(Enumerable.Range(1, 6000).Select(i => $"<row r=\"{1000 + i}\"><c r=\"A{1000 + i}\"><f>SUM([1]S1:S{many - 4}!A{i})</f><v>0</v></c><c r=\"B{1000 + i}\"><f>[1]!N{i}</f><v>0</v></c></row>")) + "</sheetData>", StringComparison.Ordinal));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var book = XlsxReader.Read(file, Hu);
        output.WriteLine($"opened: {watch.ElapsedMilliseconds} ms, {GC.GetTotalMemory(true) / 1_000_000} MB");
        Assert.True(watch.Elapsed.TotalSeconds < 20, $"{watch.Elapsed}");
        Assert.All(Seen(), s => Assert.Equal(s.Stored, At(book, s.Cell)));
        // It can be called off, too.
        Assert.Throws<CalledOffException>(() => new StopSign { AskedAt = 40 }.Watch(() => XlsxReader.Read(file, Hu)));
    }

    /// <summary>Called off anywhere, while the values are looked up or while they are put in, nothing has changed.</summary>
    [Fact]
    public void CalledOffItIsAsBefore()
    {
        var (book, source) = (Open("reader.xlsx"), Open("source-after.xlsx"));
        string Now() => Calc.State(book) + string.Join('|', Seen().Select(s => At(book, s.Cell)));
        var (before, package) = (Now(), book.Package);
        var all = new StopSign();
        all.Watch(() => Refresh(book, source));
        var after = Now();
        Assert.NotEqual(before, after);
        book.History.Undo();
        Assert.Equal(before, Now());
        Assert.True(all.Looks > 10, $"{all.Looks}");
        for (var at = 1L; at <= all.Looks; at += 1 + all.Looks / 150)
        {
            Assert.Throws<CalledOffException>(() => new StopSign { AskedAt = at }.Watch(() => Refresh(book, source)));
            Assert.True(before == Now(), $"called off at {at} of {all.Looks}");
            Assert.True(book.History.UndoNumber == 0 && !book.History.IsRunning, $"called off at {at}");
        }
        Refresh(book, source);
        Assert.Equal(after, Now());
    }

    /// <summary>A long list in the other workbook, read by whole columns.</summary>
    [Fact, Trait("Category", "Speed")]
    public void LongListsAreReadInTime()
    {
        const int rows = 100_000;
        var book = Open("reader.xlsx");
        var source = Csv.Read(System.Text.Encoding.UTF8.GetBytes("Név;Ár\n" + string.Concat(Enumerable.Range(0, rows).Select(i => $"Tétel {i};{i % 977}\n"))), Hu, "Árak");
        var ed = new Editor(book);
        var mark = "[" + book.Others.All[0]!.Name + "]";
        for (var i = 0; i < 300; i++)
        {
            ed.SetInput(book.Sheets[0], 100 + i, 10, $"=SZUM('{mark}Árak'!B:B)+{i}");
            ed.SetInput(book.Sheets[0], 100 + i, 11, $"=FKERES(\"Tétel {i * 300}\";'{mark}Árak'!A:B;2;HAMIS)");
        }
        void Took(string what, double most, Action act)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            act();
            output.WriteLine($"{what}: {watch.ElapsedMilliseconds} ms");
            Assert.True(watch.Elapsed.TotalSeconds < most, $"{what}: {watch.Elapsed}");
        }
        Took("read", 40, () => Refresh(book, source));
        Assert.Equal(300 * 299 % 977, book.Sheets[0].ValueAt(399, 11).Number);
        byte[] file = [];
        Took("saved", 40, () => file = XlsxWriter.Write(book));
        Took("opened", 40, () => book = XlsxReader.Read(file, Hu));
        Assert.Equal(300 * 299 % 977, book.Sheets[0].ValueAt(399, 11).Number);
        Took("typed beside it", 5, () => new Editor(book).SetInput(book.Sheets[0], 90, 10, "1"));
    }
}
