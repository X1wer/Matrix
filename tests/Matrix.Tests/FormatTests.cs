// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Model;
using Xunit;

namespace Matrix.Tests;

public class FormatTests
{
    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US"), Hu = CultureInfo.GetCultureInfo("hu-HU");

    private static string Clean(string s) => s.Replace((char)160, ' ').Replace((char)8239, ' ');

    [Theory]
    [InlineData("General", 1234.5, "1234.5")]
    [InlineData("General", 0.1 + 0.2, "0.3")]
    [InlineData("General", 1e20, "1E+20")]
    [InlineData("General", 123456789012.0, "1.23457E+11")]
    [InlineData("General", 12345678901.0, "12345678901")]
    [InlineData("General", 1e-10, "1E-10")]
    [InlineData("0", 2.5, "3")]
    [InlineData("0", -2.5, "-3")]
    [InlineData("0.00", 1.005, "1.01")]
    [InlineData("#,##0", 1234567.0, "1,234,567")]
    [InlineData("#,##0.00", -1234.5, "-1,234.50")]
    [InlineData("0.0#", 1.0, "1.0")]
    [InlineData("#.##", 0.5, ".5")]
    [InlineData("0000", 42.0, "0042")]
    [InlineData("0%", 0.256, "26%")]
    [InlineData("0.00%", 0.256, "25.60%")]
    [InlineData("0.00E+00", 12345.0, "1.23E+04")]
    [InlineData("##0.0E+0", 12345.0, "12.3E+3")]
    [InlineData("# ?/?", 1.5, "1 1/2")]
    [InlineData("# ??/??", 3.14159, "3 14/99")]
    [InlineData("0,", 1234567.0, "1235")]
    [InlineData("0.0,,", 1234567.0, "1.2")]
    [InlineData("#,##0;[Red](#,##0)", -1234.0, "(1,234)")]
    [InlineData("0;-0;\"zero\"", 0.0, "zero")]
    [InlineData("[>=100]\"big\";[<0]\"neg\";\"small\"", 150.0, "big")]
    [InlineData("[>=100]\"big\";[<0]\"neg\";\"small\"", -5.0, "neg")]
    [InlineData("[>=100]\"big\";[<0]\"neg\";\"small\"", 5.0, "small")]
    [InlineData("\"Ft \"0", 5.0, "Ft 5")]
    [InlineData("0\" db\"", 5.0, "5 db")]
    [InlineData("\\x0", 5.0, "x5")]
    [InlineData("000-00", 12345.0, "123-45")]
    [InlineData("yyyy-mm-dd", 46378.0, "2026-12-22")]
    [InlineData("d mmmm yyyy", 46378.0, "22 December 2026")]
    [InlineData("ddd, mmm d", 46378.0, "Tue, Dec 22")]
    [InlineData("h:mm AM/PM", 0.75, "6:00 PM")]
    [InlineData("hh:mm:ss", 0.5, "12:00:00")]
    [InlineData("[h]:mm", 1.5, "36:00")]
    [InlineData("mm:ss.0", 0.00001157407, "00:01.0")]
    [InlineData("m/d/yy h:mm", 46378.5, "12/22/2026 12:00")]
    [InlineData("yyyy-mm-dd", 60.0, "1900-02-29")]
    [InlineData("yyyy-mm-dd", 59.0, "1900-02-28")]
    [InlineData("[$-409]mmmm", 46378.0, "December")]
    [InlineData("[$-40E]mmmm", 46378.0, "december")]
    [InlineData("#,##0\\ [$Ft-40E]", 1500.0, "1,500 Ft")]
    [InlineData("[$€-2] #,##0.00", 5.0, "€ 5.00")]
    [InlineData("@", 5.0, "5")]
    public void Numbers(string code, double value, string expected) => Assert.Equal(expected, Clean(NumberFormat.For(code).Format(value, En).Text));

    [Theory]
    [InlineData("#,##0.00", 1234.5, "1 234,50")]
    [InlineData("#,##0\\ \"Ft\"", 12345.0, "12 345 Ft")]
    [InlineData("yyyy. mmmm d.", 46378.0, "2026. december 22.")]
    [InlineData("dddd", 46378.0, "kedd")]
    [InlineData("General", 0.5, "0,5")]
    public void Hungarian(string code, double value, string expected) => Assert.Equal(expected, Clean(NumberFormat.For(code).Format(value, Hu).Text));

    [Fact]
    public void ShortDatesFollowTheLanguage()
    {
        Assert.Equal("2026.12.22", NumberFormat.For(BuiltInFormats.ShortDate).Format(46378, Hu).Text.Replace(" ", "").TrimEnd('.'));
        Assert.Equal("12/22/2026", NumberFormat.For(BuiltInFormats.ShortDate).Format(46378, En).Text);
    }

    [Fact]
    public void ColoursAndTexts()
    {
        Assert.NotNull(NumberFormat.For("0;[Red]-0").Format(-5, En).Color);
        Assert.Null(NumberFormat.For("0;[Red]-0").Format(5, En).Color);
        Assert.Equal("abc", NumberFormat.For("0").Format("abc", En).Text);
        Assert.Equal("<abc>", NumberFormat.For("0;0;0;\"<\"@\">\"").Format("abc", En).Text);
        Assert.Equal("", NumberFormat.For(";;;").Format(5, En).Text);
        Assert.Equal("TRUE", NumberFormat.For("0").Format(true, En).Text);
        Assert.Equal("IGAZ", NumberFormat.For("0").Format(true, Hu).Text);
        Assert.Equal("#ZÉRÓOSZTÓ!", NumberFormat.For("0").Format(ErrorCode.Div0, Hu).Text);
        Assert.Equal("#DIV/0!", NumberFormat.For("0").Format(ErrorCode.Div0, En).Text);
    }

    [Theory]
    [InlineData("12", 12.0, null)]
    [InlineData("1234,5", 1234.5, null)]
    [InlineData("1 234,5", 1234.5, "#,##0.00")]
    [InlineData("-5", -5.0, null)]
    [InlineData("(5)", -5.0, null)]
    [InlineData("50%", 0.5, "0%")]
    [InlineData("12,5%", 0.125, "0.00%")]
    [InlineData("1500 Ft", 1500.0, "*Ft*")]
    [InlineData("2026.12.22", 46378.0, "*")]
    [InlineData("2026.12.22.", 46378.0, "*")]
    [InlineData("2026. 12. 22.", 46378.0, "*")]
    [InlineData("2026-12-22", 46378.0, "*")]
    [InlineData("2026. december 22.", 46378.0, "*")]
    [InlineData("12.22.", 46378.0, "*")]
    [InlineData("dec. 22.", 46378.0, "*")]
    [InlineData("14:30", 0.604166666666667, "*")]
    [InlineData("2026.12.22 12:00", 46378.5, "*")]
    [InlineData("1e3", 1000.0, "*")]
    [InlineData("1/2", null, "*")]
    public void HungarianInput(string typed, double? expected, string? format)
    {
        var p = InputParser.Parse(typed, Hu, false, new DateTime(2026, 12, 22));
        if (expected is null)
        {
            return;
        }
        Assert.True(p.Value.IsNumber, $"{typed} is {p.Value.Kind} {p.Value}");
        Assert.Equal(expected.Value, p.Value.Number, 9);
        if (format is null)
        {
            Assert.Null(p.Format);
        }
        else if (format.StartsWith('*'))
        {
            Assert.Contains(format.Trim('*'), p.Format!);
        }
        else
        {
            Assert.Equal(format, p.Format);
        }
    }

    [Theory]
    [InlineData("1,234.5", 1234.5)]
    [InlineData("$5.50", 5.5)]
    [InlineData("12/22/2026", 46378.0)]
    [InlineData("22-Dec-2026", 46378.0)]
    [InlineData("December 22, 2026", 46378.0)]
    [InlineData("6:00 PM", 0.75)]
    [InlineData("1 1/2", 1.5)]
    public void EnglishInput(string typed, double expected)
    {
        var p = InputParser.Parse(typed, En, false, new DateTime(2026, 12, 22));
        Assert.True(p.Value.IsNumber, $"{typed} is {p.Value.Kind} {p.Value}");
        Assert.Equal(expected, p.Value.Number, 9);
    }

    [Theory]
    [InlineData("alma")]
    [InlineData("12 alma")]
    [InlineData("1.2.3.4")]
    [InlineData("2026.13.45")]
    [InlineData("1,2,3")]
    [InlineData("Kossuth u. 12.")]
    [InlineData("+36 20 123 4567 mobil")]
    [InlineData("- megjegyzés")]
    [InlineData("25:99")]
    public void StaysText(string typed) => Assert.True(InputParser.Parse(typed, Hu, false, new DateTime(2026, 12, 22)).Value.IsText, typed);

    [Fact]
    public void ApostropheMeansText()
    {
        var p = InputParser.Parse("'0012", Hu, false, new DateTime(2026, 12, 22));
        Assert.True(p.Quoted);
        Assert.Equal("0012", p.Value.Text);
    }

    [Theory]
    [InlineData("éééé.hh.nn", "yyyy\\.mm\\.dd")]
    [InlineData("# ##0,00", "#,##0.00")]
    [InlineData("0,0%", "0.0%")]
    [InlineData("óó:pp", "hh:mm")]
    [InlineData("Normál", "General")]
    public void LocalCodes(string local, string file)
    {
        Assert.Equal(file.Replace("\\", ""), LocalFormat.ToFile(local, Hu).Replace("\\", ""));
        // And back to something that means the same.
        Assert.Equal(LocalFormat.ToFile(local, Hu), LocalFormat.ToFile(LocalFormat.FromFile(LocalFormat.ToFile(local, Hu), Hu), Hu));
    }
}
