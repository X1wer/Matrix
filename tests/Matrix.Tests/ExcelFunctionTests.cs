// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using Matrix.Sheets.Formulas;
using Xunit;

namespace Matrix.Tests;

/// <summary>
/// Results measured with Excel itself, mostly at the edges: odd arguments, too large ones, texts among numbers. Every one of them was asked because
/// this program had once said something else there, or might have.
/// </summary>
public class ExcelFunctionTests
{
    private static string[] Sample(string name)
    {
        using var stream = typeof(ExcelFunctionTests).Assembly.GetManifestResourceStream(name)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().ReplaceLineEndings("\n").Split('\n');
    }

    [Theory]
    [InlineData("functions-by-excel.txt")]
    [InlineData("finance-by-excel.txt")]
    [InlineData("lists-by-excel.txt")]
    [InlineData("complex-by-excel.txt")]
    [InlineData("xml-by-excel.txt")]
    [InlineData("texts-by-excel.txt")]
    public void ResultsAreThoseOfExcel(string sample)
    {
        var lines = Sample(sample);
        var blank = Array.IndexOf(lines, "", 1);
        var c = new Calc("hu-HU");
        string Typed(string formula, int row, int col) => "=" + Printer.Print(Parser.Parse(formula, FormulaSyntax.InFile, row, col), FormulaSyntax.Magyar, row, col);
        for (var r = 1; r < blank; r++)
        {
            foreach (var (text, i) in lines[r].Split('\t').Select((x, i) => (x, i)).Where(x => x.x.Length > 0))
            {
                c.Ed.SetInput(c.S, r - 1, i, text[0] == '=' ? Typed(text[1..], r - 1, i) : double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n.ToString(c.Book.Culture) : text);
            }
        }
        var wrong = new List<string>();
        foreach (var line in lines.Skip(blank + 1).Where(l => l.Length > 0))
        {
            var (formula, expected) = (line.Split('\t')[0], line.Split('\t')[1]);
            // Where Calc.Run puts it.
            var own = c.Run(Typed(formula, 200, 30));
            if (!IsSame(own, expected))
            {
                wrong.Add($"{formula}: {own}, in Excel {expected}");
            }
            c.Ed.SetInput(c.S, 200, 30, Typed(formula, 200, 30));
            if (c.S.Cells.Get(200, 30)?.Formula is { CanCalculate: true } f && Calc.Text(c.Ed.StepsOf(c.S, 200, 30).All().Result) is var stepped && !IsSame(stepped, Calc.Text(f.Result)))
            {
                wrong.Add($"{formula}: {Calc.Text(f.Result)}, step by step {stepped}");
            }
        }
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    /// <summary>Where Excel's own search gives up, or gives a hair's breadth for an answer, the rate is found all the same; and no search goes on for ever.</summary>
    [Theory]
    [InlineData("=RATE(2,-15000,1000,0,0,5)", 14.9409715081)]
    [InlineData("=RATE(60,-50000,100000)", 0.499999999986)]
    [InlineData("=XIRR({-71.402,714.02},{45107,45472},-0.5)", 9)]
    [InlineData("=IRR({-0.182,1.82,15.85,-13.85,99.14,-821.56,113.36})", 2.13775694417)]
    [InlineData("=YIELD(45000,46500,60,95,100,2,1)", 10.000667026)]
    public void RatesAreFoundWhereExcelGivesUp(string formula, double rate) => Assert.Equal(rate, double.Parse(new Calc().Run(formula), CultureInfo.InvariantCulture), 8);

    [Fact]
    public void ASearchWithoutAnEndGivesAnError()
    {
        var c = new Calc();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        foreach (var formula in new[] { "=RATE(12,0,1000)", "=RATE(12,100,1000)", "=IRR({1,2,3})", "=IRR({-1,0.0000001,-1})", "=XIRR({-100,100,-100},{1,1,1})", "=YIELD(1,2958465,1E+300,1E-300,1E+300,4)", "=ODDFYIELD(45000,2958465,44990,45292,0.05,1E+300,100,4,1)", "=RATE(1E+300,-1,1)", "=PRICE(61,2958465,0.05,0.06,100,4)" })
        {
            var said = c.Run(formula);
            Assert.True(said.StartsWith('#') || double.TryParse(said, NumberStyles.Float, CultureInfo.InvariantCulture, out _), formula + ": " + said);
        }
        Assert.True(clock.Elapsed.TotalSeconds < 5, clock.Elapsed.ToString());
    }

    /// <summary>The days of a coupon are counted in one way everywhere: what has gone and what is left are the whole. Excel's COUPDAYS is up to three days off at the end of some months.</summary>
    [Fact]
    public void TheDaysOfACouponAddUp()
    {
        var c = new Calc();
        for (var settlement = 44927; settlement < 46500; settlement += 37)
        {
            foreach (var maturity in new[] { 46446, 46630, 46811, 52656 }.Where(m => m > settlement))
            {
                Assert.Equal(c.Run($"=COUPDAYBS({settlement},{maturity},4,1)+COUPDAYSNC({settlement},{maturity},4,1)"), c.Run($"=COUPDAYS({settlement},{maturity},4,1)"));
            }
        }
    }

    private static bool IsSame(string a, string b)
    {
        var (x, y) = (a.Replace((char)160, ' ').Split(',', ';', '{', '}'), b.Replace((char)160, ' ').Split(',', ';', '{', '}'));
        return x.Length == y.Length && x.Zip(y).All(p => p.First == p.Second
            || double.TryParse(p.First, NumberStyles.Float, CultureInfo.InvariantCulture, out var m) && double.TryParse(p.Second, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && Math.Abs(m - n) <= 1e-9 * Math.Max(1e-3, Math.Max(Math.Abs(m), Math.Abs(n))));
    }

    [Fact]
    public void AMistypedDayDoesNotKeepTheProgramBusy()
    {
        var c = new Calc();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal("#NUM!", c.Run("=NETWORKDAYS(45000,10000000000)"));
        Assert.Equal("#NUM!", c.Run("=NETWORKDAYS.INTL(10000000000,1)"));
        Assert.Equal("#NUM!", c.Run("=WORKDAY(45000,10000000000)"));
        Assert.True(clock.Elapsed.TotalSeconds < 10, clock.Elapsed.ToString());
    }

    [Fact]
    public void ListsWithTruthValuesCanBeTypedInHungarian()
    {
        var c = new Calc("hu-HU");
        Assert.Equal("{TRUE,FALSE;1,2}", c.Run("={IGAZ\\HAMIS;1\\2}"));
        Assert.Equal("3", c.Run("=ÁTLAGA({IGAZ\\3})"));
        Assert.ThrowsAny<Exception>(() => c.Run("={IGAZA\\3}"));
    }
}
