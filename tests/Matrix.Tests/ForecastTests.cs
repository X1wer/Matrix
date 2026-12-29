// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;
using Xunit;

namespace Matrix.Tests;

/// <summary>Looking ahead: the numbers have to be those of Excel, digit by digit, though nobody has written down how it gets them.</summary>
public class ForecastTests
{
    private sealed record Asked(string Name, double Season, double Fill, double Together, double[] Times, double[] T, double[] Y, string[] Said);

    private static IEnumerable<Asked> Lists(string text)
    {
        static double N(string s) => s == "_" ? double.NaN : double.Parse(s, CultureInfo.InvariantCulture);
        static double[] All(string s) => [.. s.Split(' ').Select(N)];
        foreach (var line in text.ReplaceLineEndings("\n").Split('\n').Where(l => l.Length > 0 && l[0] != '#'))
        {
            var p = line.Split('\t');
            yield return new Asked(p[0], N(p[1]), N(p[2]), N(p[3]), All(p[4]), All(p[5]), All(p[6]), p[7..]);
        }
    }

    private static string Sample(string name)
    {
        using var reader = new StreamReader(typeof(ForecastTests).Assembly.GetManifestResourceStream(name)!);
        return reader.ReadToEnd();
    }

    private static bool IsSame(CellValue own, string said, double scale) => said.StartsWith('#') ? own.IsError && Errors.Name(own.Error) == said
        : own.IsNumber && double.Parse(said, CultureInfo.InvariantCulture) is var n && Math.Abs(own.Number - n) <= 2e-9 * Math.Max(scale, Math.Abs(n));

    private static List<string> Wrong(Asked a)
    {
        var wrong = new List<string>();
        var s = Smoothing.Of(a.Y, a.T, a.Season, a.Fill, a.Together, false, out var why);
        var scale = a.Y.Where(y => !double.IsNaN(y)).Max(Math.Abs);
        void Check(string what, Func<Smoothing, CellValue> own, string said, double size)
        {
            var v = s is null ? why : own(s);
            if (!IsSame(v, said, size))
            {
                wrong.Add($"{a.Name} {what}: {Calc.Text(v)}, in Excel {said}");
            }
        }
        for (var i = 1; i <= 8; i++)
        {
            // Of times that are not quite regular Excel takes one distance, and it is not known which.
            if (i < 8 || !a.Name.EndsWith("irregular", StringComparison.Ordinal))
            {
                Check("STAT " + i, x => x.Stat(i), a.Said[i - 1], i is 6 or 7 ? scale : 1);
            }
        }
        foreach (var (at, i) in a.Times.Select((t, i) => (t, i)).Where(_ => !a.Name.EndsWith("irregular", StringComparison.Ordinal)))
        {
            Check("at " + at, x => x.At(at), a.Said[9].Split(' ')[i], scale);
            Check("range at " + at, x => x.Range(at, .95), a.Said[10].Split(' ')[i], scale);
            Check("range of 80% at " + at, x => x.Range(at, .8), a.Said[11].Split(' ')[i], scale);
        }
        return wrong;
    }

    [Fact]
    public void ForecastsAreThoseOfExcel()
    {
        var wrong = Lists(Sample("forecast-by-excel.txt")).SelectMany(Wrong).ToList();
        Assert.True(wrong.Count == 0, wrong.Count + "\n" + string.Join("\n", wrong.Take(60)));
    }

    /// <summary>Texts among the times, nothing at all, a season of 4.4, a time between two others: what Excel says to that (cells, and then one formula to a line with its answer).</summary>
    [Fact]
    public void OddQuestionsAreAnsweredAsInExcel()
    {
        var parts = Sample("forecast-odd-by-excel.txt").ReplaceLineEndings("\n").Split("\n\n");
        var c = new Calc();
        foreach (var (line, row) in parts[0].Split('\n').Select((l, i) => (l, i)))
        {
            foreach (var (text, col) in line.Split('\t').Select((x, i) => (x, i)).Where(x => x.x.Length > 0))
            {
                c.Ed.SetInput(c.S, row, col, text);
            }
        }
        var asked = parts[1].Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split('\t')).ToList();
        Assert.True(asked.Count > 750);
        var wrong = new List<string>();
        foreach (var a in asked)
        {
            var said = c.Run("=" + a[0]);
            if (said != a[1] && !(double.TryParse(said, CultureInfo.InvariantCulture, out var x) && double.TryParse(a[1], CultureInfo.InvariantCulture, out var y) && Math.Abs(x - y) <= 1e-9 * Math.Max(1e-3, Math.Abs(y))))
            {
                wrong.Add($"{a[0]}: {said}, Excel {a[1]}");
            }
        }
        Assert.True(wrong.Count == 0, wrong.Count + "\n" + string.Join("\n", wrong.Take(40)));
    }

    [Fact]
    public void TheNamesAreThoseOfExcel()
    {
        var c = new Calc("hu-HU").Fill("A1", "1|5/2|6/3|7");
        c["D1"] = "=ELŐREJELZÉS.ESIM(4;B1:B3;A1:A3)";
        Assert.Equal(("=FORECAST.ETS(4;B1:B3;A1:A3)", "8"), (c.Formula("D1"), c["D1"]));
        Assert.Equal("_xlfn.FORECAST.ETS(4,B1:B3,A1:A3)", c.S.Cells.Get(0, 3)!.Formula!.FileText(0, 3));
    }

    /// <summary>With MATRIX_FORECASTS=(folder): everything that was ever measured, and how often the length of the season is found as Excel finds it.</summary>
    [Fact]
    public void EverythingMeasured()
    {
        if (Environment.GetEnvironmentVariable("MATRIX_FORECASTS") is not { Length: > 0 } folder)
        {
            return;
        }
        var all = Lists(File.ReadAllText(Path.Combine(folder, "all.txt"))).ToList();
        var wrong = all.Select(Wrong).Where(w => w.Count > 0).ToList();
        var found = Lists(File.ReadAllText(Path.Combine(folder, "found.txt"))).ToList();
        var same = found.Count(a => Smoothing.Of(a.Y, a.T, 1, a.Fill, a.Together, false, out _)?.Found.ToString(CultureInfo.InvariantCulture) == a.Said[8]);
        Assert.Fail($"{all.Count} lists, {wrong.Count} other than in Excel; season found alike in {same} of {found.Count}\n" + string.Join("\n", wrong.Take(40).Select(w => w[0])));
    }
}
