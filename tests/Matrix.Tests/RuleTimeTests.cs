// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using System.Xml.Linq;
using Matrix.Common.Editing;
using Matrix.Sheets.Model;
using Xunit;

namespace Matrix.Tests;

/// <summary>The formulas of colouring and input rules are worked out while the sheet is drawn: a workbook made to do harm must not stop the window with them. They measure time, so they run alone.</summary>
[Trait("Category", "Speed")]
[Collection(nameof(SpeedTests))]
public class RuleTimeTests
{
    /// <summary>A thousand million steps, in few letters.</summary>
    private const string Endless = "REDUCE(0,SEQUENCE(1000),LAMBDA(a,b,a+REDUCE(0,SEQUENCE(1000),LAMBDA(c,d,c+REDUCE(0,SEQUENCE(1000),LAMBDA(e,f,e+1))))))";

    private static readonly XNamespace N = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    private static Calc With(IEnumerable<(string Area, string Formula)> colours, IEnumerable<(string Area, string Kind, string Formula)>? checks = null)
    {
        var c = new Calc("hu-HU");
        c.Book.Styles.AddLook(new StyleChange { Fill = 0xFF0000 });
        var xml = new XElement(c.S.Xml);
        var n = 0;
        foreach (var (area, formula) in colours)
        {
            Sheet.Insert(xml, new XElement(N + "conditionalFormatting", new XAttribute("sqref", area), new XElement(N + "cfRule", new XAttribute("type", "expression"), new XAttribute("dxfId", 0), new XAttribute("priority", ++n), new XElement(N + "formula", formula))));
        }
        if (checks is not null)
        {
            Sheet.Insert(xml, new XElement(N + "dataValidations", checks.Select(k => new XElement(N + "dataValidation", new XAttribute("type", k.Kind), new XAttribute("showErrorMessage", 1), new XAttribute("sqref", k.Area), new XElement(N + "formula1", k.Formula)))));
        }
        c.Book.History.Run("rules", () => c.Book.SetXml(c.S, xml), null);
        return c;
    }

    /// <summary>As the window does it for a whole screen.</summary>
    private static int Coloured(Calc c, int rows = 50, int cols = 26) => Enumerable.Range(0, rows).Sum(r => Enumerable.Range(0, cols).Count(k => c.S.Rules.At(r, k)?.Change is not null));

    [Fact]
    public void ARuleThatNeverEndsIsGivenUp()
    {
        var c = With([("A1:Z100", Endless + ">0"), ("A1:A100", "ROW()>1")]);
        var told = 0;
        c.Book.RuleTimes.GivenUp += () => told++;
        var clock = Stopwatch.StartNew();
        Coloured(c);
        Assert.True(clock.Elapsed.TotalSeconds < 6, $"{clock.ElapsedMilliseconds} ms for the first screen");
        Assert.Equal(1, told);
        Assert.True(c.S.Rules.IsSlow(c.S.Rules.All[0]));
        Assert.False(c.S.Rules.IsSlow(c.S.Rules.All[1]));
        clock.Restart();
        Assert.Equal(49, Coloured(c));
        c["C5"] = "12";
        Assert.Equal(49, Coloured(c));
        c.Book.History.Undo();
        Assert.Equal(49, Coloured(c));
        Assert.True(clock.ElapsedMilliseconds < 800, $"{clock.ElapsedMilliseconds} ms for what comes after it");
        Assert.Equal(1, told);
        // F9.
        c.Book.RuleTimes.Forgive();
        Assert.False(c.S.Rules.IsSlow(c.S.Rules.All[0]));
        Coloured(c);
        Assert.Equal(2, told);
    }

    [Fact]
    public void HundredsOfThemDoNotAddUp()
    {
        var c = With(Enumerable.Range(1, 300).Select(i => ("A1:Z100", $"{Endless}>{i}")).Append(("B1:B100", "TRUE")));
        var clock = Stopwatch.StartNew();
        Coloured(c);
        Assert.True(clock.Elapsed.TotalSeconds < 15, $"{clock.ElapsedMilliseconds} ms");
        clock.Restart();
        Coloured(c);
        Assert.True(clock.ElapsedMilliseconds < 1500, $"{clock.ElapsedMilliseconds} ms the second time");
    }

    /// <summary>None of them takes long for one cell, but all of them together do.</summary>
    [Fact]
    public void ManySmallOnesAreNoticedAsWell()
    {
        var c = With([("A1:Z100", "REDUCE(0,SEQUENCE(100,1000),LAMBDA(a,b,a+b))+ROW()>0")]);
        var clock = Stopwatch.StartNew();
        Coloured(c);
        Assert.True(clock.Elapsed.TotalSeconds < 9, $"{clock.ElapsedMilliseconds} ms");
        Assert.True(c.S.Rules.IsSlow(c.S.Rules.All[0]));
    }

    /// <summary>What people really write is never given up, though it is not cheap: codes that are there twice, in a long list.</summary>
    [Fact]
    public void WhatIsMerelyMuchStays()
    {
        var c = With([("A1:A20000", "COUNTIF($A$1:$A$20000,A1)>1"), ("B1:B20000", "SUMPRODUCT(($A$1:$A$200=A1)*1)>1"), ("C1:C20000", "ISNUMBER(VLOOKUP(A1,$A$1:$B$20000,1,FALSE))")]);
        c.Book.History.Run("numbers", () =>
        {
            for (var r = 0; r < 20000; r++)
            {
                c.Ed.SetInput(c.S, r, 0, ((r * 7) % 15000).ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
        }, null);
        // Going through it a screen at a time, as fast as it can be drawn.
        var clock = new Stopwatch();
        var found = 0;
        for (var r = 0; r < 1000; r++)
        {
            if (r % 50 == 0)
            {
                c.Book.RuleTimes.Rest();
            }
            clock.Start();
            found += c.S.Rules.At(r, 0)?.Change is not null | c.S.Rules.At(r, 1)?.Change is not null | c.S.Rules.At(r, 2)?.Change is not null ? 1 : 0;
            clock.Stop();
        }
        Assert.Equal(1000, found);
        Assert.False(c.Book.RuleTimes.HasSlow, $"{clock.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void AnInputRuleThatNeverEndsStopsNobody()
    {
        var c = With([], [("A1:A100", "custom", Endless + ">0"), ("B1:B100", "list", $"IF({Endless}>0,$D$1:$D$3,$D$1:$D$2)"), ("C1:C100", "whole", Endless), ("E1:E100", "list", "$D$1:$D$3")]);
        c.Fill("D1", "alma/körte/dió");
        var clock = Stopwatch.StartNew();
        c["A1"] = "5";
        c["B1"] = "alma";
        c["C1"] = "7";
        Assert.Null(c.S.Checks.ChoicesAt(1, 1));
        Assert.True(clock.Elapsed.TotalSeconds < 12, $"{clock.ElapsedMilliseconds} ms");
        clock.Restart();
        for (var r = 1; r < 50; r++)
        {
            c.Ed.SetInput(c.S, r, 0, "1");
            c.Ed.SetInput(c.S, r, 1, "bármi");
            c.Ed.SetInput(c.S, r, 2, "2");
        }
        Assert.Empty(c.S.Checks.Wrong());
        Assert.True(clock.Elapsed.TotalSeconds < 3, $"{clock.ElapsedMilliseconds} ms afterwards");
        Assert.True(c.S.Checks.IsSlow(c.S.Checks.All[0]));
        // The others go on.
        Assert.Equal(3, c.S.Checks.ChoicesAt(0, 4)!.Shown.Count);
        Assert.Throws<Matrix.Sheets.Editing.CheckFailedException>(() => c.Ed.SetInput(c.S, 0, 4, "szilva"));
    }

    /// <summary>Where the user can call it off, or a macro has its own limits, nothing is given up behind their backs.</summary>
    [Fact]
    public void WhatCanBeCalledOffIsNotLimited()
    {
        var c = With([("A1:Z100", Endless + ">0")]);
        var sign = new StopSign { AskedAt = 20_000 };
        Assert.Throws<CalledOffException>(() => sign.Watch(() => c.S.Rules.At(0, 0)));
        Assert.False(c.Book.RuleTimes.HasSlow);
    }
}
