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
    private static string[] Sample()
    {
        using var stream = typeof(ExcelFunctionTests).Assembly.GetManifestResourceStream("functions-by-excel.txt")!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().ReplaceLineEndings("\n").Split('\n');
    }

    [Fact]
    public void ResultsAreThoseOfExcel()
    {
        var lines = Sample();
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
        }
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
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
