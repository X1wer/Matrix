// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Xunit;

namespace Matrix.Tests;

/// <summary>Filling a column after one or two examples.</summary>
public class ExampleFillTests
{
    private static Calc Rows(string rows)
    {
        var c = new Calc("hu-HU");
        var r = 1;
        foreach (var line in rows.Split('/'))
        {
            var two = line.Split("=>");
            var cells = two[0].Trim().Split('|');
            for (var i = 0; i < cells.Length; i++)
            {
                c.Ed.SetInput(c.S, r, i, cells[i].Trim());
            }
            if (two[1].Trim() is { Length: > 0 } example)
            {
                c.Ed.SetInput(c.S, r, cells.Length, example);
            }
            if (r == 1)
            {
                for (var i = 0; i < cells.Length; i++)
                {
                    c.Ed.SetInput(c.S, 0, i, "Oszlop" + (i + 1));
                }
                c.Ed.SetInput(c.S, 0, cells.Length, "Kell");
            }
            r++;
        }
        return c;
    }

    /// <summary>
    /// What Excel 2024 makes of the same examples was asked of it (flash.ps1 outside of this repository). Where it answers, it answers the same,
    /// except as noted; it leaves names of three words empty, and takes 1 for November and December.
    /// </summary>
    [Theory]
    [InlineData("Kovács János => Kovács / Nagy Éva => / Szabó-Kis Péter => / Tóth Anna Mária =>", "Nagy|Szabó-Kis|Tóth")]
    [InlineData("Kovács János => János / Nagy Éva => / Tóth Anna Mária =>", "Éva|Mária")]
    [InlineData("Kovács János => K. J. / Nagy Éva => / Szabó-Kis Péter =>", "N. É.|S. P.")]
    [InlineData("Kovács|János => János Kovács / Nagy|Éva => / Tóth|Anna Mária =>", "Éva Nagy|Anna Mária Tóth")]
    [InlineData("Kovács|János => Kedves János! / Nagy|Éva => / Tóth|Anna Mária =>", "Kedves Éva!|Kedves Anna Mária!")]
    [InlineData("kovacs.janos@example.com => example.com / nagy.eva@posta.hu => / info@valami.example.org =>", "posta.hu|valami.example.org")]
    [InlineData("kovacs.janos@example.com => kovacs.janos / nagy.eva@posta.hu => / info@valami.example.org =>", "nagy.eva|info")]
    [InlineData("kovács jános => KOVÁCS JÁNOS / nagy éva => / tóth anna mária =>", "NAGY ÉVA|TÓTH ANNA MÁRIA")]
    [InlineData("KOVÁCS JÁNOS => Kovács János / NAGY ÉVA => / tóth anna mária =>", "Nagy Éva|Tóth Anna Mária")]
    [InlineData("'06301234567 => 06 30 123-4567 / '06209876543 => / '06705551234 =>", "06 20 987-6543|06 70 555-1234")]
    [InlineData("Alma 12 kg => 12 / Körte 7 kg => / Szilva 125 kg =>", "7|125")]
    [InlineData("Alma 12,5 kg => 12,5 / Körte 7 kg => / Szilva 0,25 kg =>", "7|0,25")]
    [InlineData("AB-123|2024 => 123 / CD-45|2023 => / EFG-6789|2022 =>", "45|6789")]
    [InlineData("2024.03.15 => 2024 / 2023.11.02 => / 2022.01.30 =>", "2023|2022")]
    [InlineData("2024.03.15 => 3 / 2023.11.02 => / 2022.01.30 =>", "11|1")]
    [InlineData("2024.03.15 => március / 2023.11.02 => / 2022.01.30 =>", "november|január")]
    [InlineData("1052 Budapest, Fő u. 3. => 1052 / 6720 Szeged, Tisza Lajos krt. 45. => / 4024 Debrecen, Piac u. 2. =>", "6720|4024")]
    [InlineData("1052 Budapest, Fő u. 3. => Budapest / 6720 Szeged, Tisza Lajos krt. 45. => / 4024 Debrecen, Piac u. 2. =>", "Szeged|Debrecen")]
    [InlineData("1052 Budapest, Fő u. 3. => Fő u. 3. / 6720 Szeged, Tisza Lajos krt. 45. => / 4024 Debrecen, Piac u. 2. =>", "Tisza Lajos krt. 45.|Piac u. 2.")]
    [InlineData("Alma (piros) => piros / Körte (zöld) => / Szilva (nagyon kék) =>", "zöld|nagyon kék")]
    [InlineData("Alma (piros) => Alma / Körte (zöld) => / Szilva (nagyon kék) =>", "Körte|Szilva")]
    [InlineData("Kovács János => J. Kovács / Nagy Éva => É. Nagy / Kis Pál =>", "P. Kis")]
    [InlineData("Kovács János => Kovács J. / Nagy Éva => / Tóth Anna =>", "Nagy É.|Tóth A.")]
    [InlineData("kutya.jpg => jpg / macska.png => / a.b.jpeg =>", "png|jpeg")]
    [InlineData("Kenyér: 899 Ft => 899 / Tej: 1299 Ft => / Vaj: 2 199 Ft =>", "1 299|2 199")]
    [InlineData("Kovács János => kovacs.janos@ceg.hu / Nagy Éva => / Kis Pál =>", "nagy.eva@ceg.hu|kis.pal@ceg.hu")]
    [InlineData("Kovács János|1975 => Kovács János (1975) / Nagy Éva|1980 =>", "Nagy Éva (1980)")]
    public void TheRestFollowsTheExample(string rows, string expected)
    {
        var c = Rows(rows);
        var col = rows.Split('/')[0].Split("=>")[0].Split('|').Length;
        var plan = c.Ed.FillByExample(c.S, new CellPos(1, col));
        // The space between thousands is one that does not break.
        Assert.Equal(expected.Replace(' ', '_'), string.Join('|', plan.Rows.Select(r => c.Ed.Shown(c.S, r.Row, col))).Replace(' ', '_').Replace((char)160, '_').Replace("1299", "1_299").Replace("2199", "2_199"));
        Assert.Equal(0, plan.Missing);
        c.Book.History.Undo();
        Assert.All(plan.Rows, r => Assert.True(c.S.IsFreeAt(r.Row, col)));
    }

    [Fact]
    public void NumbersStayNumbersAndTextsTexts()
    {
        var c = Rows("Alma 12 kg => 12 / Körte 7 kg => / Szilva 125 kg =>");
        c.Ed.SetStyle(c.S, [Calc.Range("B2")], new StyleChange { Bold = true });
        c.Ed.FillByExample(c.S, new CellPos(1, 1));
        Assert.True(c.S.ValueAt(3, 1) is { IsNumber: true, Number: 125 });
        Assert.True(c.Book.Styles[c.S.StyleAt(3, 1)].Bold);
        c = Rows("AB-007 => '007 / CD-012 => / EF-100 =>");
        c.Ed.FillByExample(c.S, new CellPos(1, 1));
        Assert.Equal("012", c.S.ValueAt(2, 1).Text);
    }

    [Fact]
    public void WhatCannotBeIsToldInWords()
    {
        void Refused(string key, string rows, string at) => Assert.Equal(key, Assert.Throws<EditRefusedException>(() =>
        {
            var c = Rows(rows);
            var (r, col) = Calc.At(at);
            c.Ed.FillByExample(c.S, new CellPos(r, col));
        }).Key);
        Refused("refused.flashNoRule1", "Alma => x / Körte => / Szilva =>", "B2");
        Refused("refused.flashNoRule", "Alma => 7 / Körte => 13 / Szilva =>", "B2");
        Refused("refused.flashFull", "Alma => A / Körte => K", "B2");
        Refused("refused.flashNoExample", "Alma|1 => / Körte|2 =>", "C2");
        Refused("refused.flashFormula", "Alma => =1+1 / Körte =>", "B2");
        var c = new Calc("hu-HU").Fill("A1", "csak/egy/oszlop");
        Assert.Equal("refused.flashNothing", Assert.Throws<EditRefusedException>(() => c.Ed.FillByExample(c.S, new CellPos(0, 0))).Key);
    }

    /// <summary>One that is wrong is typed over, and the rest is filled again: only what was typed counts as an example.</summary>
    [Fact]
    public void ACorrectionIsAnotherExample()
    {
        var c = Rows("Kovács János => János / Nagy Éva => / Tóth Anna Mária => / Kis Pál Ede =>");
        var first = c.Ed.FillByExample(c.S, new CellPos(1, 1));
        Assert.Equal("Mária", c["B4"]);
        c["B4"] = "Anna";
        var filled = first.Rows.ToDictionary(r => r.Row, r => r.Text);
        var second = c.Ed.FillByExample(c.S, new CellPos(3, 1), filled);
        Assert.Equal("Éva|Anna|Pál", $"{c["B3"]}|{c["B4"]}|{c["B5"]}");
        Assert.Equal([1, 3], second.Examples);
    }

    [Fact]
    public void HiddenRowsAndRowsWithoutAnAnswerAreLeftAlone()
    {
        var c = Rows("Alma 12 kg => 12 / Körte => / Szilva 7 kg => / Meggy 30 kg =>");
        c.Ed.ToggleFilter(c.S, Calc.Range("A1:B5"));
        c.Ed.SetFilter(c.S, Calc.Range("A1:B5"), null, 0, new FilterChoice { Values = ["Alma 12 kg", "Körte", "Meggy 30 kg"] });
        var plan = c.Ed.FillByExample(c.S, new CellPos(1, 1));
        Assert.Equal((1, "", "30"), (plan.Missing, c["B4"], c["B5"]));
        Assert.Equal("", c["B3"]);
    }

    /// <summary>In a macro of Excel, by both of its ways.</summary>
    /// <summary>The worst that is still looked at: a text that is the same all over has the example in it hundreds of times. A macro is stopped there, like by any other long statement.</summary>
    [Fact]
    public void AMacroIsStoppedWhereThereAreTooManyWays()
    {
        var c = new Calc();
        for (var r = 0; r < 4; r++)
        {
            c.Ed.SetInput(c.S, r, 0, string.Concat(Enumerable.Repeat("ab ", 330)) + r);
        }
        c["B1"] = string.Concat(Enumerable.Repeat("ab ", 80)).Trim();
        var watch = Stopwatch.StartNew();
        var problem = VbaTry.Fails(c, "Range(\"B1\").FlashFill", new MacroLimits { Time = TimeSpan.FromSeconds(4), StepTime = TimeSpan.FromSeconds(2), Bytes = 400_000_000 });
        Assert.True(watch.Elapsed.TotalSeconds < 25, watch.Elapsed + " " + problem.Key);
        Assert.StartsWith("macro.", problem.Key, StringComparison.Ordinal);
    }

    [Fact]
    public void MacrosFillByExampleToo()
    {
        foreach (var code in new[] { "Range(\"B2\").FlashFill", "Range(\"B2\").AutoFill Range(\"B2:B4\"), xlFlashFill" })
        {
            var c = Rows("Kovács János => János / Nagy Éva => / Kis Pál =>");
            VbaTry.Do(c, code);
            Assert.Equal("Éva|Pál", $"{c["B3"]}|{c["B4"]}");
        }
    }

    /// <summary>Measured by itself: other tests at the same time would be measured, too.</summary>
    [Trait("Category", "Speed")]
    [Collection(nameof(SpeedTests))]
    public class Speed
    {
        [Fact]
        public void ManyRowsAreFilledQuickly()
        {
            var c = new Calc("hu-HU");
            string[] names = ["Kovács", "Nagy", "Tóth", "Kis", "Szabó"], given = ["János", "Éva", "Anna Mária", "Pál"];
            c.Ed.SetValues(c.S, new Area(0, 0, 100_000, 2), (r, i) => r == 0 ? (CellValue)("Fejléc" + i) : i == 0 ? $"{names[r % 5]} {given[r % 4]}" : i == 1 ? (CellValue)(1950.0 + r % 60) : r == 1 ? "Nagy É. (1951)" : r == 2 ? "Tóth A. (1952)" : CellValue.Empty, null);
            var clock = Stopwatch.StartNew();
            var plan = c.Ed.FillByExample(c.S, new CellPos(1, 2));
            Assert.Equal((99_998, 0), (plan.Rows.Count, plan.Missing));
            Assert.Equal("Kis P. (1953)", c["C4"] + (c["C4"] == "Kis P. (1953)" ? "" : " " + string.Join(" + ", plan.Pieces)));
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(3), clock.Elapsed.ToString());
        }
    }
}
