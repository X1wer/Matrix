// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;
using Xunit;

namespace Matrix.Tests;

/// <summary>Looking for the value with which a formula gives what is wanted.</summary>
public class GoalTests
{
    private static CellPos P(string a1) => new(Calc.At(a1).Row, Calc.At(a1).Col);

    private static GoalSearch Seek(Calc c, string target, double goal, string changing, Sheet? on = null) => c.Ed.SeekGoal(c.S, P(target), goal, on ?? c.S, P(changing)).Run();

    private static Calc With(string formula, double? start)
    {
        var c = new Calc();
        c["B1"] = "7";
        if (start is { } x)
        {
            c["A1"] = x.ToString("R", CultureInfo.InvariantCulture);
        }
        c["C1"] = "=" + formula;
        return c;
    }

    /// <summary>The same questions were asked of Excel (local-tools, calc.ps1); where it finds an answer, this is the same one to a thousandth, and nearer to the goal.</summary>
    [Theory]
    [InlineData("A1*2", 1, 10, 5)]
    [InlineData("A1^2", 1, 2, 1.4142135623731)]
    [InlineData("A1^2", 0, 2, 1.4142135623731)]
    [InlineData("A1^2", -1, 2, -1.4142135623731)]
    [InlineData("A1^3-2*A1-5", 1, 0, 2.0945514815423)]
    [InlineData("PMT(A1/12,240,8000000)", 0.05, -60000, 0.06575081981)]
    [InlineData("PMT(A1/12,240,8000000)", 0, -60000, 0.06575081981)]
    [InlineData("PMT(0.07/12,240,A1)", 0, -60000, 7738950.38978)]
    [InlineData("EXP(A1)", 0, 1000, 6.90775527898)]
    [InlineData("LN(A1)", 1, 3, 20.0855369231877)]
    [InlineData("LN(A1)", 0, 3, 20.0855369231877)]
    [InlineData("1/A1", 1, 0.001, 1000)]
    [InlineData("1/A1", 0, 0.5, 2)]
    [InlineData("SIN(A1)", 0, 0.5, 0.523598775598)]
    [InlineData("ROUND(A1,0)", 0, 7, 7)]
    [InlineData("A1*1000000", 0, 1, 0.000001)]
    [InlineData("A1/1000000", 0, 5, 5000000)]
    [InlineData("A1*1E-9", 0, 1, 1000000000)]
    [InlineData("SQRT(A1)", 4, 10, 100)]
    [InlineData("SQRT(A1)", -4, 10, 100)]
    [InlineData("A1+B1", 0, 50, 43)]
    [InlineData("ABS(A1)", 5, 0, 0)]
    [InlineData("A1&\"\"", 1, 7, 7)]
    [InlineData("(A1-3)^2", 0, 0, 3)]
    [InlineData("A1^5", 1, 3125, 5)]
    [InlineData("A1*(1+0.27)", 0, 12700, 10000)]
    [InlineData("NPV(A1,-1000,300,400,500,200)", 0.1, 0, 0.153221380366)]
    [InlineData("A1*0.1", 0, 0.3, 3)]
    [InlineData("(A1-1)*(A1-20)", 0, 0, 1)]
    [InlineData("IF(A1<100,\"\",A1*2)", 5, 300, 150)]
    public void FindsWhatExcelFinds(string formula, double start, double goal, double value)
    {
        var c = With(formula, start);
        var found = Seek(c, "C1", goal, "A1");
        Assert.Equal(GoalEnd.Found, found.End);
        Assert.Equal(value, found.Value!.Value, Math.Max(0, 8 - (int)Math.Max(0, Math.Log10(Math.Max(1, value)))));
        Assert.True(Math.Abs(found.Result - goal) <= 1e-8 * Math.Max(1, Math.Abs(goal)), $"{found.Result}");
        Assert.True(found.Tries < 200, $"{found.Tries} tries");
        // Nothing has changed yet.
        Assert.Equal(start.ToString("R", CultureInfo.InvariantCulture), c["A1"]);
        c.Ed.SetGoal(found);
        Assert.Equal(goal, double.Parse(c["C1"], CultureInfo.InvariantCulture), 6);
        c.Book.History.Undo();
        Assert.Equal(start.ToString("R", CultureInfo.InvariantCulture), c["A1"]);
    }

    [Theory]
    [InlineData("A1^2", 1, -1, GoalEnd.Nearest)]
    [InlineData("SIN(A1)", 0, 2, GoalEnd.Nearest)]
    [InlineData("INT(A1)*2", 0, 7, GoalEnd.Nearest)]
    [InlineData("A1*0+3", 1, 4, GoalEnd.Nearest)]
    [InlineData("A1*0+3", 1, 3, GoalEnd.Already)]
    [InlineData("5", 1, 7, GoalEnd.NoEffect)]
    [InlineData("B1*2", 1, 7, GoalEnd.NoEffect)]
    [InlineData("A1/0", 1, 5, GoalEnd.NoNumber)]
    [InlineData("A1&\"x\"", 1, 5, GoalEnd.NoNumber)]
    public void SaysHowItEnds(string formula, double start, double goal, GoalEnd end)
    {
        var c = With(formula, start);
        var search = Seek(c, "C1", goal, "A1");
        Assert.Equal(end, search.End);
        Assert.True(search.Tries <= GoalSearch.MostTries);
        Assert.Equal(end is GoalEnd.NoNumber, search.Value is null);
    }

    /// <summary>The nearest is a number one can read, and not the last one before a jump: Excel takes 14.999999999999998 for 15.</summary>
    [Theory]
    [InlineData("INT(A1)*7", 10, 100, 14, 98)]
    [InlineData("INT(A1)*7", 40, 100, 14, 98)]
    [InlineData("ROUNDUP(A1,1)", 3, 4.23, 4.2, 4.2)]
    [InlineData("IF(A1<2.5,1,10)", 7, 4, 2, 1)]
    public void TheNearestIsAPlainNumber(string formula, double start, double goal, double value, double result)
    {
        var search = Seek(With(formula, start), "C1", goal, "A1");
        Assert.Equal((GoalEnd.Nearest, value, result), (search.End, search.Value!.Value, search.Result));
    }

    [Fact]
    public void AnEmptyCellCountsAsNothing()
    {
        var c = With("A1*4", null);
        var search = Seek(c, "C1", 10, "A1");
        Assert.Equal((GoalEnd.Found, 2.5), (search.End, search.Value));
        Assert.Null(c.S.Cells.Get(0, 0));
        c.Ed.SetGoal(search);
        Assert.Equal("2.5", c["A1"]);
        c.Book.History.Undo();
        Assert.Null(c.S.Cells.Get(0, 0));
    }

    /// <summary>However odd a formula is, the search ends, and leaves everything as it was: the results, the network of formulas, and whether the sheet is to be saved.</summary>
    [Fact]
    public void ItAlwaysEndsAndLeavesNoTrace()
    {
        foreach (var formula in new[]
        {
            "RAND()*A1", "IF(MOD(INT(A1*1000),2)=0,1,-1)", "TAN(A1)", "1/(A1-2)", "IF(A1>3,NA(),A1)", "A1^A1", "SIN(1/A1)", "GAMMA(A1)", "SUM(SEQUENCE(MIN(5,ABS(INT(A1)))))", "INDIRECT(\"A1\")*3", "OFFSET(B1,0,-1)*3", "SUM(A:A)", "D1+A1", "SUMPRODUCT((ROW(1:50)<A1)*1)",
            "IFERROR(LN(A1),-1000)", "FACT(A1)", "A1*1E300*1E300", "TODAY()-A1", "LET(x,A1,x*x-x)", "SUM(E1#)", "VLOOKUP(A1,G1:H3,2)",
        })
        {
            foreach (var goal in new[] { 0, 5, -3, 1e6 })
            {
                var c = With(formula, 2);
                c["D1"] = "=C1";
                c["E1"] = "=SEQUENCE(1+MOD(ABS(INT(A1)),3))";
                c.Fill("G1", "0|1/10|2/20|3");
                c.S.Changed = false;
                string Seen() => string.Join("|", from r in Enumerable.Range(0, 5) from k in Enumerable.Range(0, 8) where !(r == 0 && k is 2 or 3 && formula.Contains("RAND")) select Calc.Text(c.S.ValueAt(r, k)));
                var (before, version) = (Seen(), c.Book.History.Position);
                var clock = System.Diagnostics.Stopwatch.StartNew();
                var search = Seek(c, "C1", goal, "A1");
                Assert.True(clock.Elapsed.TotalSeconds < 20, formula);
                Assert.NotEqual(GoalEnd.None, search.End);
                Assert.Equal(before, Seen());
                Assert.Equal(version, c.Book.History.Position);
                Assert.False(c.S.Changed);
                Assert.False(search.Next());
                // And the workbook goes on working out what is typed into it.
                c["A1"] = "4";
                Assert.Equal("{1;2}", c.Run("=E1#"));
            }
        }
    }

    [Fact]
    public void ALongWayBetweenTheTwoIsNoTrouble()
    {
        var c = new Calc();
        c["A1"] = "1";
        c["B1"] = "=A1*1.5";
        for (var i = 2; i <= 2000; i++)
        {
            c.Ed.SetInput(c.S, i - 1, 1, $"=B{i - 1}+1");
        }
        var second = c.Ed.AddSheet(1, "Másik");
        c.Ed.SetInput(second, 0, 0, "=Sheet1!B2000/2");
        var search = c.Ed.SeekGoal(second, P("A1"), 1003, c.S, P("A1")).Run();
        Assert.Equal(GoalEnd.Found, search.End);
        Assert.Equal((2006 - 1999) / 1.5, search.Value!.Value, 9);
    }

    [Fact]
    public void WhatCannotBeIsRefusedWithAReason()
    {
        var c = With("A1*2", 1);
        c["A2"] = "=1+1";
        c["A3"] = "szó";
        c["E1"] = "=SEQUENCE(3)";
        void Refused(string key, string target, string changing) => Assert.Equal(key, Assert.Throws<EditRefusedException>(() => c.Ed.SeekGoal(c.S, P(target), 5, c.S, P(changing))).Key);
        Refused("refused.goalNoFormula", "B1", "A1");
        Refused("refused.goalFormula", "C1", "A2");
        Refused("refused.goalFormula", "C1", "E2");
        Refused("refused.goalText", "C1", "A3");
        c.Ed.Protect(c.S, Permissions.None);
        Refused("refused.protected", "C1", "A1");
    }

    /// <summary>On a protected sheet a cell that is open can be looked for, as in Excel, also when the formula is hidden: its result is to be seen anyway.</summary>
    [Fact]
    public void OpenCellsOfAProtectedSheetCanBeLookedFor()
    {
        var c = With("A1*2", 1);
        c.Ed.SetStyle(c.S, [Calc.Range("A1")], new StyleChange { Locked = false });
        c.Ed.SetStyle(c.S, [Calc.Range("C1")], new StyleChange { HidesFormula = true });
        c.Ed.Protect(c.S, Permissions.None);
        var search = Seek(c, "C1", 9, "A1");
        c.Ed.SetGoal(search);
        Assert.Equal("4.5", c["A1"]);
    }

    [Fact]
    public void AnEditMeanwhileMakesItWorthless()
    {
        var c = With("A1*B1", 1);
        var search = Seek(c, "C1", 21, "A1");
        c["B1"] = "8";
        Assert.True(search.IsOutdated);
        Assert.Equal("refused.goalOld", Assert.Throws<EditRefusedException>(() => c.Ed.SetGoal(search)).Key);
        Assert.Equal("1", c["A1"]);
    }

    [Fact]
    public void ItEndsWhenItsTimeIsUp()
    {
        var c = With("SIN(A1)*0.999", 0);
        var search = new GoalSearch(c.Book, c.S, P("C1"), 2, c.S, P("A1")) { MostTime = TimeSpan.Zero };
        search.Run();
        Assert.Equal(GoalEnd.OutOfTime, search.End);
        Assert.Equal(1, search.Tries);
    }

    [Fact]
    public void TheStoredResultsOfAFileStayToTheLastDigit()
    {
        var c = With("A1/3*3-A1", 0.1);
        var f = c.S.Cells.Get(0, 2)!.Formula!;
        f.Result = 1.2345678901234567e-17;
        Seek(c, "C1", 5, "A1");
        Assert.Equal(1.2345678901234567e-17, f.Result.Number);
    }
}
