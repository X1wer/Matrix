// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Matrix.Common.Help;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Xunit;

namespace Matrix.Tests;

/// <summary>The manual and the notices: both languages say the same, and what they say is so.</summary>
public partial class HelpTests
{
    private static readonly string Root = FindRoot();

    private static string FindRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder!.FullName, "Matrix.slnx")))
        {
            folder = folder.Parent;
        }
        return folder.FullName;
    }

    private static string Source(string name, string language) => File.ReadAllText(Path.Combine(Root, "docs", name + (language == "hu" ? ".hu" : "") + ".md"));

    private static IReadOnlyList<HelpChapter> Read(string name, string language) => HelpText.Read(Source(name, language));

    private static HashSet<string> Labels(string language)
    {
        var all = new HashSet<string>();
        foreach (var project in (string[])["Matrix.Shell", "Matrix.Sheets.UI"])
        {
            using var file = JsonDocument.Parse(File.ReadAllText(Path.Combine(Root, "src", project, "Localization", $"Strings.{language}.json")));
            all.UnionWith(file.RootElement.EnumerateObject().Select(p => p.Value.GetString()!));
        }
        return all;
    }

    [Fact]
    public void TheParagraphsOfAText()
    {
        var chapters = HelpText.Read("<!-- x -->\n# Whole\n\n[Other](X.md)\n\nBefore\nit begins.\n\n## One\n\n1. **Thick** and `code`\n   goes on\n2. two\n\n- a [link](http://x.y) here\n  - below\n\n### Head\n\n| A | B |\n|---|---|\n| 1 | `=A1*2` |\n\n```\nx\n  y\n```\n\n## Two\n\nLast \\* one * two.\n");
        Assert.Equal(["Whole", "One", "Two"], chapters.Select(c => c.Title));
        Assert.Equal("Before it begins.", chapters[0].Blocks.Single().Text);
        var one = chapters[1].Blocks;
        Assert.Equal([HelpKind.Numbered, HelpKind.Numbered, HelpKind.Point, HelpKind.Point, HelpKind.Heading, HelpKind.HeadRow, HelpKind.Row, HelpKind.Code], one.Select(b => b.Kind));
        Assert.Equal([new HelpRun("Thick", Bold: true), new HelpRun(" and "), new HelpRun("code", Code: true), new HelpRun(" goes on")], one[0].Cells[0]);
        Assert.Equal(("1.", "a link here", 1), (one[0].Mark, one[2].Text, one[3].Level));
        Assert.Equal(("1", "=A1*2"), (one[6].Cells[0][0].Text, one[6].Cells[1][0].Text));
        Assert.Equal("x\n  y", one[7].Text);
        Assert.Equal("Last * one * two.", chapters[2].Blocks[0].Text);
    }

    [Fact]
    public void WhatIsSearchedIsFound()
    {
        var c = new HelpChapter("Szűrő és rendezés", [.. new[] { "Első bekezdés.", "Az őszi ÁRVÍZ.", "Más" }.Select(t => new HelpBlock(HelpKind.Paragraph, [[new HelpRun(t)]]))]);
        Assert.Equal(1, c.Find(HelpText.Words("arviz")));
        Assert.Equal(1, c.Find(HelpText.Words("árvíz őszi")));
        Assert.Equal(-1, c.Find(HelpText.Words("szuro")));
        Assert.Equal(0, c.Find(HelpText.Words("bekezdes mas")));
        Assert.Null(c.Find(HelpText.Words("tavasz")));
        Assert.Empty(HelpText.Words("   "));
    }

    /// <summary>What has been changed in one language has been changed in the other.</summary>
    [Theory]
    [InlineData("MANUAL", 38)]
    [InlineData("PRIVACY", 1)]
    [InlineData("DISCLAIMER", 1)]
    public void BothLanguagesHaveTheSameParts(string name, int chapters)
    {
        var (hu, en) = (Read(name, "hu"), Read(name, "en"));
        Assert.Equal(chapters, hu.Count);
        Assert.Equal(hu.Count, en.Count);
        foreach (var (a, b) in hu.Zip(en))
        {
            Assert.True(a.Blocks.Select(x => (x.Kind, x.Level, x.Mark, x.Cells.Count)).SequenceEqual(b.Blocks.Select(x => (x.Kind, x.Level, x.Mark, x.Cells.Count))), $"{a.Title} – {b.Title}");
        }
        // The keys are the same, but for the names of the keys.
        static IEnumerable<string> Keys(IReadOnlyList<HelpChapter> all) => all.Where(c => c.Title is "Billentyűk" or "Keys").SelectMany(c => c.Blocks).Where(b => b.Kind == HelpKind.Row).Select(b => string.Concat(b.Cells[0].Select(r => r.Text)).Replace("nyíl", "arrow").Replace("szóköz", "Space", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(Keys(hu), Keys(en));
    }

    [Theory]
    [InlineData("hu", "Első lépések")]
    [InlineData("en", "First steps")]
    public void ItBeginsWithTenSteps(string language, string title)
    {
        var first = Read("MANUAL", language)[0];
        Assert.Equal(title, first.Title);
        Assert.Equal(Enumerable.Range(1, 10).Select(i => i + "."), first.Blocks.Where(b => b.Kind == HelpKind.Numbered).Select(b => b.Mark));
    }

    /// <summary>A button that is named in the manual is called that in the program.</summary>
    [Theory]
    [InlineData("hu")]
    [InlineData("en")]
    public void TheNamesOfTheButtonsAreRight(string language)
    {
        string[] own = language == "hu"
            ? ["Mennyi", "Vevő", "Az egész munkafüzetet", "Csak a kijelölést", "legyen piros, ami 10 000 fölött van", "mutasd azokat, ahol a város Pécs, és az összeg legalább 1000", "kinti", "?", "óvatos terv", "bátor terv", "Eredeti számok", "Mi lenne, ha"]
            : ["Price", "Customer", "The whole workbook", "Only the selection", "make red what is over 10,000", "show those where the town is Leeds and the amount is at least 1000", "outside", "?", "careful plan", "bold plan", "Original numbers", "What if"];
        var labels = Labels(language);
        var named = new[] { "MANUAL", "DISCLAIMER" }.SelectMany(n => Quoted().Matches(Source(n, language))).Select(m => m.Groups[1].Value).Distinct().ToList();
        Assert.True(named.Count > 45);
        var styles = Sheets.Model.BuiltInCellStyles.All.Select(s => language == "hu" ? s.Hungarian : s.English).ToHashSet();
        Assert.DoesNotContain(named, n => !labels.Contains(n) && !own.Contains(n) && !styles.Contains(n));
        // The mark on the button beside a cell is the same in every language, and is no text of the program.
        // These two are a part of what the program writes there.
        Assert.Contains(labels, l => l.StartsWith(own[2], StringComparison.Ordinal));
        Assert.Contains(labels, l => l.StartsWith(own[3], StringComparison.Ordinal));
    }

    [GeneratedRegex("[„“]([^”“]+)”")]
    private static partial Regex Quoted();

    /// <summary>Every formula of the manual can be typed as it stands there.</summary>
    [Theory]
    [InlineData("hu", "hu-HU")]
    [InlineData("en", "en-US")]
    public void TheFormulasWork(string language, string culture)
    {
        var c = new Calc(culture);
        c.Fill("A1", "Mi|Ár|Nap/Étel|1200|2027.01.01/Étel|10|2027.01.02");
        c.Ed.AddSheet(1, language == "hu" ? "Árak" : "Prices");
        c.Ed.DefineName(language == "hu" ? "áfa" : "tax", c.S, Calc.Range("E1"));
        var formulas = Read("MANUAL", language).SelectMany(x => x.Blocks).SelectMany(b => b.Cells).SelectMany(x => x).Where(r => r.Code && r.Text.StartsWith('=')).Select(r => r.Text).ToList();
        Assert.True(formulas.Count >= 10, formulas.Count.ToString(CultureInfo.InvariantCulture));
        foreach (var formula in formulas)
        {
            var tree = Parser.Parse(formula[1..], FormulaSyntax.For(language), 1, 5);
            Assert.NotNull(tree);
            if (!formula.Contains('['))
            {
                c["F2"] = formula;
                Assert.DoesNotContain(c["F2"], (string[])["#NÉV?", "#NAME?", "#ÉRTÉK!", "#VALUE!"]);
            }
        }
        // The signs of the errors are those the program shows.
        var shown = string.Join(" ", Read("MANUAL", language).SelectMany(x => x.Blocks).SelectMany(b => b.Cells).SelectMany(x => x).Where(r => r.Code && r.Text.StartsWith('#') && !r.Text.StartsWith("##")).Select(r => r.Text));
        foreach (var (formula, sign) in new[] { ("=1/0", 0), ("=1+\"x\"", 1), ("=#REF!+1", 2), ("=nincsilyen", 3), ("=NA()", 4), ("=SEQUENCE(3)", 5) })
        {
            c["F4"] = sign == 5 ? "x" : "";
            c["F3"] = language == "hu" ? formula.Replace("NA()", "HIÁNYZIK()").Replace("SEQUENCE", "SORSZÁMLISTA").Replace("#REF!", "#HIV!") : formula;
            Assert.Equal(shown.Split(' ')[sign], c.Ed.Shown(c.S, 2, 5));
        }
    }

    [Theory]
    [InlineData("hu", "hu-HU")]
    [InlineData("en", "en-US")]
    public void TheMacroWorks(string language, string culture)
    {
        var text = Read("MANUAL", language).SelectMany(c => c.Blocks).Single(b => b.Kind == HelpKind.Code).Text;
        var c = new Calc(culture);
        (c["C2"], c["C3"]) = ("800", "2500");
        var program = MacroProgram.Read(text, language, c.Book);
        Assert.Empty(program.Problems);
        new MacroRunner(c.Ed, program, c.S, [default], null).RunAll();
        Assert.Equal("3300", c["E2"]);
        Assert.True(c.S.BaseLook(2, 0).Bold);
    }

    /// <summary>What the manual says can be typed into a cell becomes what it says.</summary>
    [Theory]
    [InlineData("hu", "hu-HU")]
    [InlineData("en", "en-US")]
    public void TheDatesAndNumbersAreTaken(string language, string culture)
    {
        var typing = Read("MANUAL", language)[5].Blocks;
        List<string> Codes(int number) => [.. typing.Where(b => b.Text.Contains("Ctrl+,") || b.Text.Contains("15%") || b.Text.Contains("06123")).ElementAt(number).Cells[0].Where(r => r.Code).Select(r => r.Text)];
        var c = new Calc(culture);
        Assert.Equal(3, Codes(0).Count);
        foreach (var date in Codes(0))
        {
            c["A1"] = date;
            Assert.Equal(new DateTime(2026, 12, 24).ToOADate(), Assert.IsType<double>(c.S.ValueAt(0, 0).Boxed()));
            c["A1"] = "";
        }
        foreach (var (number, value) in Codes(1).Zip([1200, 0.15]))
        {
            c["B1"] = number;
            Assert.Equal(value, Assert.IsType<double>(c.S.ValueAt(0, 1).Boxed()), 9);
            c["B1"] = "";
        }
        c["C1"] = Codes(2)[0];
        Assert.Equal("0612345678", c["C1"]);
    }
}

file static class Values
{
    public static object? Boxed(this CellValue v) => v.Kind == ValueKind.Number ? v.Number : v.ToString();
}
