// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;
using Matrix.Common.Editing;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Model;
using Xunit;

namespace Matrix.Tests;

/// <summary>A number format Excel does not take makes the whole file a damaged one: none may get into a file, whoever has written it.</summary>
public class FormatRuleTests
{
    private static readonly CultureInfo Hungarian = CultureInfo.GetCultureInfo("hu-HU"), English = CultureInfo.GetCultureInfo("en-US");

    private static Stream Sample(string name) => typeof(FormatRuleTests).Assembly.GetManifestResourceStream(name)!;

    private static List<(string Code, bool Taken)> ByExcel()
    {
        using var reader = new StreamReader(Sample("formats-by-excel.txt"));
        return [.. reader.ReadToEnd().Split('\n').Where(l => l.Length > 1 && l[0] is '+' or '-').Select(l => (l[1..], l[0] == '+'))];
    }

    /// <summary>What passes here Excel takes, without any exception; what is refused though Excel takes it are a few nobody writes ("A/P%;0").</summary>
    [Fact]
    public void WhatPassesExcelTakes()
    {
        var all = ByExcel();
        Assert.True(all.Count > 3000);
        Assert.Empty(all.Where(c => !c.Taken && FormatRules.IsTaken(c.Code)).Select(c => c.Code));
        var refused = all.Where(c => c.Taken && !FormatRules.IsTaken(c.Code)).Select(c => c.Code).ToList();
        Assert.True(refused.Count < all.Count / 40, $"{refused.Count}: {string.Join("  |  ", refused.Take(60))}");
    }

    /// <summary>What Excel takes is never "put right" when a file is opened (one among thousands is, and means the same afterwards).</summary>
    [Fact]
    public void WhatExcelTakesIsLeftAlone() => Assert.Equal([":;#,##0; ?/?:"], ByExcel().Where(c => c.Taken && FormatRules.Healed(c.Code) != c.Code).Select(c => c.Code));

    /// <summary>Whatever the buttons make of a code Excel takes is again one it takes; and so is every code the program offers.</summary>
    [Fact]
    public void TheButtonsMakeNoOtherOnes()
    {
        foreach (var code in ByExcel().Where(c => c.Taken).Select(c => c.Code).Where(FormatRules.IsTaken))
        {
            foreach (var by in new[] { 1, -1 })
            {
                var made = FormatEdit.ChangeDecimals(code, by, "12", English);
                Assert.True(FormatRules.IsTaken(made), $"{code} -> {made}");
            }
        }
        foreach (var kind in Enum.GetValues<FormatKind>())
        {
            foreach (var symbol in FormatEdit.Symbols)
            {
                for (var digits = 0; digits < 16; digits++)
                {
                    foreach (var red in new[] { true, false })
                    {
                        var made = FormatEdit.Build(new FormatChoice(kind) { Symbol = symbol, Decimals = digits, RedNegative = red, Grouping = red });
                        Assert.True(FormatRules.IsTaken(made), made);
                    }
                }
            }
        }
        Assert.All(FormatEdit.DateCodes.Concat(FormatEdit.TimeCodes).Concat(Enumerable.Range(0, 60).Select(i => BuiltInFormats.Code(i))), c => Assert.True(FormatRules.IsTaken(c), c));
    }

    /// <summary>Those Excel and its templates write themselves, in many countries.</summary>
    [Theory]
    [InlineData("_-* #,##0.00\\ \"Ft\"_-;\\-* #,##0.00\\ \"Ft\"_-;_-* \"-\"??\\ \"Ft\"_-;_-@_-")]
    [InlineData("_(\"$\"* #,##0_);_(\"$\"* \\(#,##0\\);_(\"$\"* \"-\"_);_(@_)")]
    [InlineData("[$-F800]dddd\\,\\ mmmm\\ dd\\,\\ yyyy")]
    [InlineData("[$-409]h:mm:ss\\ AM/PM;@")]
    [InlineData("[$-40E]yyyy/\\ mmm/;@")]
    [InlineData("yyyy\\-mm\\-dd;@")]
    [InlineData("yyyy/mm/dd\\ h:mm;@")]
    [InlineData("[h]:mm:ss;@")]
    [InlineData("mm:ss.0;@")]
    [InlineData("# ?/2")]
    [InlineData("#\\ ??/100")]
    [InlineData("#,##0.00_ ;[Red]\\-#,##0.00\\ ")]
    [InlineData("\"Igen\";\"Igen\";\"Nem\"")]
    [InlineData("[>=1000000]0.0,,\" M\";[>=1000]0.0,\" E\";0")]
    [InlineData("[$€-2]\\ #,##0.00;[Red]\\-[$€-2]\\ #,##0.00")]
    [InlineData("[$-x-sysdate]dddd\\,\\ mmmm\\ dd\\,\\ yyyy")]
    [InlineData("[DBNum1][$-804]General")]
    [InlineData("##0.0E+0")]
    [InlineData("000\\-00\\-0000")]
    [InlineData("[<=9999999]###\\-####;\\(###\\)\\ ###\\-####")]
    [InlineData("General_)")]
    [InlineData(";;;")]
    [InlineData("0%;[Red]\\-0%")]
    [InlineData("@\\ *.")]
    [InlineData("\\+0;\\-0;0")]
    [InlineData("+0;-0;0")]
    [InlineData("d\\.\\ mmmm\\ yyyy")]
    [InlineData("[Green]\"▲\"0;[Red]\"▼\"0")]
    [InlineData("[Color10]0.00%;[Color 3]-0.00%")]
    public void UsualOnesAreLeftAlone(string code) => Assert.Equal((true, false, code), (FormatRules.IsTaken(code), FormatRules.IsDamaged(code), FormatRules.Mended(code)));

    /// <summary>What people type: words are words, in both languages.</summary>
    [Theory]
    [InlineData("0 kg", "0 \"kg\"", "0 \"kg\"", "13 kg")]
    [InlineData("0 m", "0 \"m\"", "0 \"m\"", "13 m")]
    [InlineData("0 mm", "0 \"mm\"", "0 \"mm\"", "13 mm")]
    [InlineData("0 km/h", "0 \"km\"\\/\"h\"", "0 \"km\"\\/\"h\"", "13 km/h")]
    [InlineData("0 nap", "0 \"nap\"", "0 \"nap\"", "13 nap")]
    [InlineData("0 db.", "0 \"db\"\\.", "0 \"db\"\\.", "13 db.")]
    [InlineData("0 éves", "0 \"éves\"", "0 \"éves\"", "13 éves")]
    [InlineData("0 Ft", "0 \"Ft\"", "0 \"Ft\"", "13 Ft")]
    [InlineData("0 °C", "0 °\"C\"", "0 °\"C\"", "13 °C")]
    [InlineData("\"kb.\" 0 kg", "\"kb.\" 0 \"kg\"", "\"kb.\" 0 \"kg\"", "kb. 13 kg")]
    [InlineData("0\\g", "0\\g", "0\\g", "13g")]
    [InlineData("0:00", "0\\:00", "0\\:00", "0:13")]
    [InlineData("0 \"g\";-0 g;nincs", "0 \"g\";-0 \"g\";\"nincs\"", "0 \"g\";-0 \"g\";\"nincs\"", "13 g")]
    [InlineData("0E+00", "0E+00", "0E+00", "1E+01")]
    [InlineData("# ?/?", "# ?/?", "# ?/?", "12 1/2")]
    [InlineData("Normál", "\"Normál\"", "General", "12,5")]
    [InlineData("0 hó", "0 \"hó\"", "0 \"hó\"", "13 hó")]
    [InlineData("General", "General", "General", "12,5")]
    [InlineData("yyyy-mm-dd", "yyyy-mm-dd", "yyyy-mm-dd", "1900-01-12")]
    [InlineData("[Red]0 kg", "[Red]0 \"kg\"", "[Red]0 \"kg\"", "13 kg")]
    public void WordsNeedNoQuotationMarks(string typed, string english, string hungarian, string shown)
    {
        // "Normál" is only a word in English.
        Assert.Equal((english, hungarian), (FormatRules.FromUser(typed, English), FormatRules.FromUser(typed, Hungarian)));
        Assert.Equal(shown, NumberFormat.For(hungarian).Format(12.5, Hungarian, false).Text.Trim());
        // What the field shows afterwards means the same again.
        Assert.Equal(hungarian, FormatRules.FromUser(LocalFormat.FromFile(hungarian, Hungarian), Hungarian));
    }

    [Theory]
    [InlineData("éééé.hh.nn", "yyyy.mm.dd")]
    [InlineData("éééé. hhhh n.", "yyyy. mmmm d.")]
    [InlineData("óó:pp:mm,00", "hh:mm:ss.00")]
    [InlineData("[ó]:pp", "[h]:mm")]
    [InlineData("# ##0,00 kg", "#,##0.00 \"kg\"")]
    [InlineData("# ##0,00", "#,##0.00")]
    [InlineData("0,0%", "0.0%")]
    [InlineData("hhhh n-én", "mmmm d-\"én\"")]
    [InlineData("\"x", null)]
    [InlineData("0;0;0;0;0", null)]
    [InlineData("@ 0", null)]
    [InlineData("[Piros]0", null)]
    [InlineData("0/0/0", null)]
    [InlineData("óó:pp:mm,0000", null)]
    [InlineData("0\\", null)]
    [InlineData("0_", null)]
    [InlineData("", null)]
    public void InHungarian(string typed, string? code) => Assert.Equal(code, FormatRules.FromUser(typed, Hungarian));

    /// <summary>Every way a format gets into a workbook: it becomes a good one, or is refused with the reason.</summary>
    [Fact]
    public void NoneGetsIntoAFile()
    {
        var c = new Calc();
        c["A1"] = "12.5";
        c.Ed.SetStyle(c.S, [Calc.Range("A1")], new StyleChange { Format = "0 kg" });
        Assert.Equal(("0 \"kg\"", "13 kg"), (c.Book.Styles[c.S.StyleAt(0, 0)].Format, c.Shown("A1")));
        var before = Calc.State(c.Book);
        foreach (var bad in new[] { "0;0;0;0;0", "\"x", "[Red][Blue]0", "yyyy 0 0/0/0", "" })
        {
            Assert.Equal("refused.format", Assert.Throws<EditRefusedException>(() => c.Ed.SetStyle(c.S, [Calc.Range("A1")], new StyleChange { Format = bad })).Key);
        }
        Assert.Equal(before, Calc.State(c.Book));
        // In a macro Excel stops with error 1004 at a format it does not take, and so it is here; others it takes as they are.
        Assert.Equal(["1004", "0", "0 x", "0", "0 \"zł\""], VbaTry.Do(c, "On Error Resume Next\nRange(\"A1\").NumberFormat = \"0 kg\"\nMsgBox Err.Number\nErr.Clear\nRange(\"A1\").NumberFormat = \"0 x\"\nMsgBox Err.Number\nMsgBox Range(\"A1\").NumberFormat\nRange(\"A1\").NumberFormat = \"0 zł\"\nMsgBox Err.Number\nMsgBox Range(\"A1\").NumberFormat"));
    }

    /// <summary>A file an earlier version has saved with such a format is put right when it is saved again; one of Excel is left as it is.</summary>
    [Fact]
    public void AFileWithADamagedFormatIsPutRight()
    {
        var c = new Calc();
        c["A1"] = "12.5";
        c.Ed.SetStyle(c.S, [Calc.Range("A1")], new StyleChange { Format = "0.0 \"xy\"" });
        byte[] With(string code)
        {
            using var file = new MemoryStream();
            file.Write(XlsxWriter.Write(c.Book));
            using (var zip = new ZipArchive(file, ZipArchiveMode.Update, true))
            {
                var entry = zip.GetEntry("xl/styles.xml")!;
                XDocument styles;
                using (var s = entry.Open())
                {
                    styles = XDocument.Load(s);
                }
                Assert.Single(styles.Descendants().Attributes("formatCode"), a => a.Value == "0.0 \"xy\"").Value = code;
                entry.Delete();
                using var to = zip.CreateEntry("xl/styles.xml").Open();
                styles.Save(to);
            }
            return file.ToArray();
        }
        static string StylesOf(byte[] file)
        {
            using var zip = new ZipArchive(new MemoryStream(file));
            using var reader = new StreamReader(zip.GetEntry("xl/styles.xml")!.Open());
            return reader.ReadToEnd();
        }
        var damaged = new Calc(XlsxReader.Read(With("0.0 kg"), English));
        Assert.Equal("12.5 kg", damaged.Shown("A1"));
        Assert.Contains("formatCode=\"0.0 &quot;kg&quot;\"", StylesOf(XlsxWriter.Write(damaged.Book)), StringComparison.Ordinal);
        foreach (var good in new[] { "0.0 x", "0.0 zł", "0.0\\ \"xy\"", "A/P%;0" })
        {
            var file = With(good);
            Assert.Equal(StylesOf(file), StylesOf(XlsxWriter.Write(XlsxReader.Read(file, English))));
        }
    }

    /// <summary>All formats in the files Excel has made for the tests are known as good ones.</summary>
    [Fact]
    public void TheFormatsInFilesOfExcelAreAllGood()
    {
        var bad = new HashSet<string>();
        var seen = new HashSet<string>();
        void Look(Stream stream, string name, int depth)
        {
            using var zip = new ZipArchive(stream);
            foreach (var e in zip.Entries)
            {
                if (e.FullName == "xl/styles.xml")
                {
                    using var s = e.Open();
                    foreach (var code in XDocument.Load(s).Descendants().Where(x => x.Name.LocalName == "numFmt").Select(x => (string?)x.Attribute("formatCode") ?? ""))
                    {
                        seen.Add(code);
                        if (!FormatRules.IsTaken(code) || FormatRules.IsDamaged(code))
                        {
                            bad.Add(name + ": " + code);
                        }
                    }
                }
                else if (depth == 0 && Path.GetExtension(e.Name) is ".xlsx" or ".xlsm")
                {
                    using var inner = new MemoryStream();
                    using (var s = e.Open())
                    {
                        s.CopyTo(inner);
                    }
                    inner.Position = 0;
                    try
                    {
                        Look(inner, name + "/" + e.Name, 1);
                    }
                    catch (InvalidDataException)
                    {
                        // One with a password.
                    }
                }
            }
        }
        foreach (var file in typeof(FormatRuleTests).Assembly.GetManifestResourceNames().Where(f => Path.GetExtension(f) is ".zip" or ".xlsx" or ".xlsm"))
        {
            using var s = Sample(file);
            try
            {
                Look(s, file, 0);
            }
            catch (InvalidDataException)
            {
            }
        }
        Assert.NotEmpty(seen);
        Assert.Empty(bad);
    }
}
