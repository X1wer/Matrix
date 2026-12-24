// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text.Json.Nodes;
using Matrix.Common.Files;
using Matrix.Common.Ooxml;
using Matrix.Common.Settings;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Model;
using Xunit;

namespace Matrix.Tests;

/// <summary>Saving that survives an interruption, work left over from a crash, settings.</summary>
public sealed class SafetyTests : IDisposable
{
    private static readonly CultureInfo Hu = CultureInfo.GetCultureInfo("hu-HU");
    private readonly string _dir = Directory.CreateTempSubdirectory("matrix-test-").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    [Fact]
    public void AFailedCheckLeavesTheFileAsItWas()
    {
        var file = Path.Combine(_dir, "a.xlsx");
        File.WriteAllBytes(file, [1, 2, 3]);
        Assert.Throws<SaveCheckException>(() => SafeFile.Write(file, [4, 5], _ => throw new SaveCheckException("no")));
        Assert.Equal([1, 2, 3], File.ReadAllBytes(file));
        Assert.Single(Directory.GetFiles(_dir));
        SafeFile.Write(file, [4, 5]);
        Assert.Equal([4, 5], File.ReadAllBytes(file));
        Assert.Single(Directory.GetFiles(_dir));
    }

    [Theory]
    [InlineData("<v>2</v>", "<v>3</v>")]
    [InlineData("<c r=\"A2\"", "<c r=\"A3\"")]
    [InlineData("<f>A1*2</f>", "<f>A1*3</f>")]
    [InlineData("name=\"Munka1\"", "name=\"Munka2\"")]
    public void ASaveThatLostSomethingIsNoticed(string from, string to)
    {
        var c = new Calc("hu-HU");
        c["A1"] = "1";
        c["A2"] = "2";
        c["B1"] = "=A1*2";
        var bytes = XlsxWriter.Write(c.Book);
        XlsxWriter.Verify(c.Book, bytes);
        var package = OoxmlPackage.Read(bytes);
        var changed = 0;
        foreach (var part in package.PartNames.ToList())
        {
            var text = System.Text.Encoding.UTF8.GetString(package.Bytes(part)!);
            var other = text.Replace(from, to);
            if (other != text && part.EndsWith(".xml", StringComparison.Ordinal))
            {
                package.Set(part, System.Text.Encoding.UTF8.GetBytes(other), package.TypeOf(part));
                changed++;
            }
        }
        Assert.True(changed > 0);
        Assert.Throws<SaveCheckException>(() => XlsxWriter.Verify(c.Book, package.ToBytes()));
        Assert.Throws<SaveCheckException>(() => XlsxWriter.Verify(c.Book, bytes[..(bytes.Length / 2)]));
    }

    [Fact]
    public void WorkOfACrashedProgramIsFound()
    {
        var store = new RecoveryStore(_dir);
        var id = RecoveryStore.NewId();
        store.Save(id, ".xlsx", [1, 2], @"C:\minta\a.xlsx", "a.xlsx");
        // This program is still running, so its work is not "left over".
        Assert.Empty(store.Find());
        var info = Path.Combine(_dir, id + ".json");
        var json = JsonNode.Parse(File.ReadAllText(info))!;
        json["ProcessStart"] = 1;
        File.WriteAllText(info, json.ToJsonString());
        File.WriteAllText(Path.Combine(_dir, "bad.json"), "{");
        var found = Assert.Single(store.Find());
        Assert.Equal((id, @"C:\minta\a.xlsx", "a.xlsx"), (found.Id, found.OriginalPath, found.Title));
        Assert.Equal([1, 2], File.ReadAllBytes(found.File));
        store.Remove(id);
        Assert.Empty(store.Find());
        Assert.Single(Directory.GetFiles(_dir));
    }

    [Fact]
    public void SettingsAreKeptAndDamagedOnesDoNoHarm()
    {
        var s = new SettingsStore(_dir);
        s.Update(x => x.TextScale = 1.5);
        for (var i = 0; i < 40; i++)
        {
            s.AddRecent($@"C:\{i}.xlsx");
        }
        s.AddRecent(@"c:\39.XLSX");
        var again = new SettingsStore(_dir);
        Assert.Equal(1.5, again.Current.TextScale);
        Assert.Equal(@"c:\39.XLSX", again.Current.RecentFiles[0]);
        Assert.Equal(@"C:\38.xlsx", again.Current.RecentFiles[1]);
        Assert.Equal(AppSettings.MaxRecentFiles, again.Current.RecentFiles.Count);
        File.WriteAllText(Path.Combine(_dir, "settings.json"), "{ \"textScale\": \"sok\"");
        Assert.Equal(new AppSettings().TextScale, new SettingsStore(_dir).Current.TextScale);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void WhereTheUserLeftOffIsKeptInTheFile(int at)
    {
        var book = XlsxReader.Read(FullSample.Build(), Hu);
        var sheet = book.Sheets.Where(s => s.IsWorksheet && s.State == SheetState.Visible).ElementAtOrDefault(at) ?? book.Sheets.Last(s => s.IsWorksheet && s.State == SheetState.Visible);
        new Editor(book).SetInput(sheet, 30, 0, "x");
        sheet.LastView = new SheetView(new CellPos(4, 2), new Area(4, 2, 6, 3), new CellPos(3, 1), 1.4);
        var bytes = XlsxWriter.Write(book, XlsxKind.Workbook, sheet);
        PreservationTests.AssertValid(bytes);
        var again = XlsxReader.Read(bytes, Hu);
        Assert.Equal(sheet.Name, again.ActiveSheet!.Name);
        var package = OoxmlPackage.Read(bytes);
        string Text(string part) => System.Text.Encoding.UTF8.GetString(package.Bytes(part)!);
        Assert.Contains("zoomScale=\"140\"", Text(sheet.Part!));
        Assert.Contains("sqref=\"C5:D7\"", Text(sheet.Part!));
        // Two selected sheets would be edited together in Excel.
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(string.Concat(package.PartNames.Where(p => p.Contains("sheets/sheet", StringComparison.Ordinal) && p.EndsWith(".xml", StringComparison.Ordinal)).Select(Text)), "tabSelected=\"1\""));
    }

    /// <summary>Measured by itself: other tests at the same time would be measured, too.</summary>
    [Trait("Category", "Speed")]
    [Collection(nameof(SpeedTests))]
    public class Speed
    {
        [Fact]
        public void LargeSheetsAreSortedInTime()
        {
            var c = new Calc("hu-HU");
            c.Book.History.Run("undo.type", () =>
            {
                for (var r = 0; r < 30_000; r++)
                {
                    c.Ed.SetInput(c.S, r, 0, $"{r * 7919L % 30_011}");
                    c.Ed.SetInput(c.S, r, 1, $"név {r}");
                }
            });
            var clock = System.Diagnostics.Stopwatch.StartNew();
            Assert.Equal(new Area(0, 0, 29_999, 1), c.Ed.Region(c.S, new Area(12_000, 1, 12_000, 1)));
            c.Ed.Sort(c.S, new Area(0, 0, 29_999, 1), [new Matrix.Sheets.Editing.SortKey(0, false)], false);
            Assert.Equal("0", c["A1"]);
            Assert.True(clock.ElapsedMilliseconds < 5000, $"{clock.ElapsedMilliseconds} ms");
        }
    }

    [Fact]
    public void PicturesAndChartsAreFound()
    {
        var book = XlsxReader.Read(FullSample.Build(), Hu);
        var all = book.Sheets.Where(s => s.IsWorksheet).SelectMany(Drawing.Of).ToList();
        Assert.Contains(all, d => d.Kind == DrawingKind.Chart);
        var picture = Assert.Single(all, d => d.Kind == DrawingKind.Picture);
        Assert.Equal(FullSample.Picture, picture.Image);
        Assert.All(all, d => Assert.True(d.To is not null || d.Size.X > 0));
        Assert.Empty(Drawing.Of(new Calc("hu-HU").Book.Sheets[0]));
    }

    [Fact]
    public void CopyingToAnotherWorkbookTakesTheLookAlong()
    {
        Calc a = new("hu-HU"), b = new("en-US");
        a["A1"] = "5";
        a["B1"] = "=A1*2";
        a["C1"] = "=SZUM(A1:B1)";
        a.Ed.SetStyle(a.Book.Sheets[0], [new Area(0, 0, 0, 2)], new StyleChange { Bold = true, Fill = 0xFF8800, Format = "0.00" });
        var clip = a.Ed.Copy(a.Book.Sheets[0], new Area(0, 0, 0, 2));
        // The styles of the other workbook have other numbers.
        b["H9"] = "x";
        b.Ed.SetStyle(b.Book.Sheets[0], [new Area(8, 7, 8, 7)], new StyleChange { Italic = true });
        b.Ed.Paste(clip.For(b.Book), b.Book.Sheets[0], new Area(2, 1, 2, 1));
        Assert.Equal("5|10|15", $"{b["B3"]}|{b["C3"]}|{b["D3"]}");
        Assert.Equal("=SUM(B3:C3)", b.Formula("D3"));
        var style = b.Book.Styles[b.Book.Sheets[0].StyleAt(2, 1)];
        Assert.True(style.Bold);
        Assert.Equal("5.00", b.Shown("B3"));
        var file = XlsxWriter.Write(b.Book);
        XlsxWriter.Verify(b.Book, file);
        PreservationTests.AssertValid(file);
    }
}

public class FormatEditTests
{
    [Theory]
    [InlineData(FormatKind.Number, 0, false, false, "", "-1234,5", "-1235")]
    [InlineData(FormatKind.Number, 2, true, false, "", "-1234,5", "-1 234,50")]
    [InlineData(FormatKind.Number, 1, true, true, "", "-1234,5", "-1 234,5")]
    [InlineData(FormatKind.Currency, 0, true, false, "Ft", "1234,5", "1 235 Ft")]
    [InlineData(FormatKind.Currency, 2, true, true, "€", "-1234,5", "-1 234,50 €")]
    [InlineData(FormatKind.Currency, 2, true, false, "$", "-1234,5", "-$1 234,50")]
    [InlineData(FormatKind.Currency, 2, true, false, "Kč", "7", "7,00 Kč")]
    [InlineData(FormatKind.Percent, 1, false, false, "", "0,125", "12,5%")]
    [InlineData(FormatKind.Scientific, 2, false, false, "", "12345", "1,23E+04")]
    [InlineData(FormatKind.Fraction, 1, false, false, "", "2,5", "2 1/2")]
    [InlineData(FormatKind.Text, 0, false, false, "", "2,5", "2,5")]
    public void ChoicesBecomeCodesAndAreRecognised(FormatKind kind, int decimals, bool grouping, bool red, string symbol, string value, string shown)
    {
        var code = FormatEdit.Build(new FormatChoice(kind) { Decimals = decimals, Grouping = grouping, RedNegative = red, Symbol = symbol });
        var c = new Calc("hu-HU");
        c["A1"] = value;
        c.Ed.SetStyle(c.Book.Sheets[0], [new Area(0, 0, 0, 0)], new StyleChange { Format = code });
        Assert.Equal(shown, c.Shown("A1").Replace((char)160, ' ').Replace((char)0x202F, ' '));
        var read = FormatEdit.Read(code);
        Assert.Equal(kind, read.Kind);
        if (kind is FormatKind.Number or FormatKind.Currency)
        {
            Assert.Equal((decimals, red), (read.Decimals, read.RedNegative));
            Assert.Equal(symbol.Length > 0 ? symbol : read.Symbol, read.Symbol);
        }
    }

    [Theory]
    [InlineData("General", FormatKind.General)]
    [InlineData("yyyy\\-mm\\-dd", FormatKind.Date)]
    [InlineData("[h]:mm", FormatKind.Time)]
    [InlineData("\"db: \"0", FormatKind.Custom)]
    [InlineData("0.00\\ \"kg\"", FormatKind.Custom)]
    [InlineData("@", FormatKind.Text)]
    public void KindsOfCodes(string code, FormatKind kind) => Assert.Equal(kind, FormatEdit.Read(code).Kind);

    [Theory]
    [InlineData("0", 1, "0.0")]
    [InlineData("0.0", 1, "0.00")]
    [InlineData("0.00", -1, "0.0")]
    [InlineData("0.0", -1, "0")]
    [InlineData("0", -1, "0")]
    [InlineData("#,##0\\ \"Ft\"", 1, "#,##0.0\\ \"Ft\"")]
    [InlineData("#,##0.00\\ \"0.0\";[Red]\\-#,##0.00\\ \"0.0\"", -1, "#,##0.0\\ \"0.0\";[Red]\\-#,##0.0\\ \"0.0\"")]
    [InlineData("0E+00", 1, "0.0E+00")]
    [InlineData("0%", 1, "0.0%")]
    [InlineData("# ?/?", 1, "# ?/?")]
    public void MoreOrFewerDecimals(string code, int by, string expected) => Assert.Equal(expected, FormatEdit.ChangeDecimals(code, by, "", CultureInfo.InvariantCulture));
}

public class TextTests
{
    [Theory]
    [InlineData("alma.xlsx", "Az „alma.xlsx”")]
    [InlineData("Őszi lista", "Az „Őszi lista”")]
    [InlineData("tábla", "A „tábla”")]
    [InlineData("2026", "A „2026”")]
    [InlineData("5", "Az „5”")]
    [InlineData("1", "Az „1”")]
    [InlineData("12", "A „12”")]
    [InlineData("1200", "Az „1200”")]
    public void TheHungarianArticleFitsTheNextWord(string name, string begins)
    {
        Assert.Equal(begins + " módosítva van.", Matrix.Common.Localization.Texts.WithArticles($"A(z) „{name}” módosítva van."));
    }
}

public class HistoryTests
{
    [Fact]
    public void WhatIsAddedToAStepIsUndoneAndRedoneWithIt()
    {
        var c = new Calc();
        c["A1"] = "1";
        c["A1"] = "2";
        c.Book.History.Extend(() => c["B1"] = "=A1*10");
        Assert.Equal("20", c["B1"]);
        c.Book.History.Undo();
        Assert.Equal("1", c["A1"]);
        Assert.Equal("", c["B1"]);
        c.Book.History.Redo();
        Assert.Equal("2", c["A1"]);
        Assert.Equal("20", c["B1"]);
        c.Book.History.Undo();
        c.Book.History.Undo();
        Assert.False(c.Book.History.IsDirty);
        Assert.Throws<InvalidOperationException>(() => c.Book.History.Extend(() => { }));
    }

    [Fact]
    public void SeveralStepsBecomeOne()
    {
        var c = new Calc();
        var history = c.Book.History;
        c["A1"] = "1";
        history.MarkSaved();
        history.StartGroup("undo.play");
        c["A1"] = "2";
        c["B1"] = "=A1*10";
        Assert.Equal("20", c["B1"]);
        Assert.Throws<InvalidOperationException>(() => history.Run("undo.input", () => history.StartGroup("undo.play"), null));
        Assert.True(history.EndGroup());
        Assert.True(history.IsDirty);
        history.Undo();
        Assert.Equal("1|", c["A1"] + "|" + c["B1"]);
        Assert.False(history.IsDirty);
        history.Redo();
        Assert.Equal("2|20", c["A1"] + "|" + c["B1"]);
        history.Undo();

        // Given up, nothing is left of it, and what could be done again still can be.
        history.StartGroup("undo.play");
        c["A1"] = "3";
        c["C1"] = "=A1*10";
        history.CancelGroup();
        Assert.Equal("1|", c["A1"] + "|" + c["C1"]);
        Assert.False(history.IsDirty);
        Assert.True(history.CanRedo);
        history.StartGroup("undo.play");
        Assert.False(history.EndGroup());
        Assert.False(history.IsDirty);
        history.Redo();
        Assert.Equal("2|20", c["A1"] + "|" + c["B1"]);
        history.Undo();
        history.Undo();
        Assert.Equal("", c["A1"]);
    }

    [Fact]
    public void WhatIsAddedAfterSavingIsNotSaved()
    {
        var c = new Calc();
        var history = c.Book.History;
        c["A1"] = "1";
        history.MarkSaved();
        var saved = history.Position;
        history.Extend(() => c["B1"] = "2");
        Assert.True(history.IsDirty);
        Assert.NotEqual(saved, history.Position);
        history.Undo();
        Assert.True(history.IsDirty);
        history.Redo();
        Assert.True(history.IsDirty);
        history.MarkSaved();
        c["C1"] = "3";
        history.Undo();
        Assert.False(history.IsDirty);
        // What was undone does not fit any more.
        history.Extend(() => c["B1"] = "4");
        Assert.False(history.CanRedo);
        Assert.True(history.IsDirty);
    }

    [Fact]
    public void AFailedAdditionLeavesTheStepAsItWas()
    {
        var c = new Calc();
        c["A1"] = "1";
        Assert.Throws<NotSupportedException>(() => c.Book.History.Extend(() =>
        {
            c["B1"] = "5";
            throw new NotSupportedException();
        }));
        Assert.Equal("", c["B1"]);
        c.Book.History.Undo();
        Assert.Equal("", c["A1"]);
    }
}
