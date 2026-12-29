// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.IO.Compression;
using System.Text;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;
using Xunit;

namespace Matrix.Tests;

/// <summary>ASC, DBCS and PHONETIC do what Microsoft describes for an Excel of the East; the one of this computer leaves such texts alone, so it could not be asked.</summary>
public class EasternTests
{
    [Theory]
    [InlineData("ＡＢＣ　１２３！", "ABC 123!")]
    [InlineData("アイウ", "ｱｲｳ")]
    [InlineData("ガギパ", "ｶﾞｷﾞﾊﾟ")]
    [InlineData("ヴァー", "ｳﾞｧｰ")]
    [InlineData("。「」、・", "｡｢｣､･")]
    [InlineData("￥￡", "¥£")]
    // What has no narrow form stays: signs of Chinese, hiragana, letters of Europe.
    [InlineData("東京ひらがなéű", "東京ひらがなéű")]
    [InlineData("", "")]
    public void WideAndNarrow(string wide, string narrow)
    {
        var c = new Calc();
        c.Ed.SetInput(c.S, 0, 0, "'" + wide);
        c.Ed.SetInput(c.S, 1, 0, "'" + narrow);
        Assert.Equal((narrow, wide, narrow, wide), (c.Run("=ASC(A1)"), c.Run("=DBCS(A2)"), c.Run("=ASC(A2)"), c.Run("=DBCS(A1)")));
    }

    [Fact]
    public void OddOnes()
    {
        var c = new Calc();
        // A mark with nothing to stand on, or on a letter that takes none.
        Assert.Equal("゛ア゛゜", c.Run("=DBCS(\"ﾞｱﾞﾟ\")"));
        Assert.Equal(("12", "１２", "#N/A", "TRUE"), (c.Run("=ASC(12)"), c.Run("=DBCS(12)"), c.Run("=DBCS(NA())"), c.Run("=ASC(TRUE)")));
        var hu = new Calc("hu-HU");
        Assert.Equal("Ａ", hu.Run("=KBKK(\"A\")"));
    }

    private static Workbook Read(params string[] strings)
    {
        var c = new Calc();
        for (var i = 0; i < strings.Length; i++)
        {
            c.Ed.SetInput(c.S, i, 0, "text " + i);
        }
        using var memory = new MemoryStream();
        memory.Write(XlsxWriter.Write(c.Book));
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Update, leaveOpen: true))
        {
            zip.GetEntry("xl/sharedStrings.xml")!.Delete();
            using var writer = new StreamWriter(zip.CreateEntry("xl/sharedStrings.xml").Open(), new UTF8Encoding(false));
            writer.Write("<sst xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">" + string.Concat(strings.Select(s => "<si>" + s + "</si>")) + "</sst>");
        }
        return XlsxReader.Read(memory.ToArray(), CultureInfo.GetCultureInfo("en-US"));
    }

    /// <summary>The aids stand in the file beside the text, for some of its letters, with the kind of letters they are wanted in.</summary>
    [Fact]
    public void HowATextIsRead()
    {
        const string tokyo = "<t>東京タワー</t><rPh sb=\"0\" eb=\"2\"><t>トウキョウ</t></rPh>";
        var book = Read(tokyo + "<phoneticPr fontId=\"0\"/>", tokyo + "<phoneticPr fontId=\"0\" type=\"Hiragana\"/>", tokyo + "<phoneticPr fontId=\"0\" type=\"halfwidthKatakana\"/>",
            "<t>山田</t><rPh sb=\"0\" eb=\"1\"><t>やま</t></rPh><rPh sb=\"1\" eb=\"2\"><t>だ</t></rPh><phoneticPr fontId=\"0\" type=\"noConversion\"/>", "<t>かな</t>",
            // Aids that lie outside of the text, or over each other, are left out.
            "<t>山田</t><rPh sb=\"0\" eb=\"9\"><t>x</t></rPh><rPh sb=\"0\" eb=\"1\"><t>ヤマ</t></rPh><rPh sb=\"0\" eb=\"2\"><t>y</t></rPh><rPh sb=\"1\" eb=\"1\"><t>z</t></rPh><phoneticPr fontId=\"0\"/>");
        var (ed, s) = (new Editor(book), book.Sheets[0]);
        string Reading(string of)
        {
            ed.SetInput(s, 0, 4, $"=PHONETIC({of})");
            return ed.Shown(s, 0, 4);
        }
        Assert.Equal(["トウキョウタワー", "とうきょうタワー", "ﾄｳｷｮｳタワー", "やまだ", "かな", "ヤマ田"], Enumerable.Range(1, 6).Select(i => Reading("A" + i)));
        Assert.Equal(("トウキョウタワー", "", "#N/A"), (Reading("A1:A3"), Reading("B7"), Reading("(A1,A3)")));
        // They are still there when the file is saved.
        var again = XlsxReader.Read(XlsxWriter.Write(book), CultureInfo.GetCultureInfo("en-US"));
        new Editor(again).SetInput(again.Sheets[0], 0, 5, "=PHONETIC(A2)");
        Assert.Equal("とうきょうタワー", new Editor(again).Shown(again.Sheets[0], 0, 5));
    }

    /// <summary>A letter with digits after it is a code, not a number with nothing before its power of ten.</summary>
    [Theory]
    [InlineData("E12")]
    [InlineData("e5")]
    [InlineData("E+3")]
    [InlineData("-e5", true)]
    [InlineData(",E3")]
    public void CodesStayTexts(string typed, bool isFormula = false)
    {
        var c = new Calc("hu-HU");
        c["A1"] = typed;
        Assert.Equal(isFormula, c.S.Cells.Get(0, 0)!.Formula is not null);
        if (!isFormula)
        {
            Assert.Equal((typed, "FALSE"), (c["A1"], c.Run("=SZÁM(A1)")));
        }
        c["B1"] = "1E3";
        c["B2"] = "1,5e-2";
        Assert.Equal(("1000", "0.015"), (c["B1"], c["B2"]));
    }

    /// <summary>What a lookup finds in an empty cell is empty, until a cell shows it.</summary>
    [Fact]
    public void AnEmptyCellThatIsFound()
    {
        var c = new Calc().Fill("A1", "a|/b|5");
        Assert.Equal(("", "0", "TRUE", "0", "5"), (c.Run("=VLOOKUP(\"a\",A1:B2,2,FALSE)&\"\""), c.Run("=VLOOKUP(\"a\",A1:B2,2,FALSE)"), c.Run("=VLOOKUP(\"a\",A1:B2,2,FALSE)=\"\""), c.Run("=XLOOKUP(\"a\",A1:A2,B1:B2)"), c.Run("=VLOOKUP(\"b\",A1:B2,2,FALSE)&\"\"")));
    }
}
