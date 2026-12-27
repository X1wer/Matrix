// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Xunit;

namespace Matrix.Tests;

/// <summary>Where a number comes from, what is worked out from it, and formulas one step at a time.</summary>
public class FormulaLookTests
{
    private static string Sources(Calc c, string at, Sheet? s = null) => string.Join(" ", c.Ed.SourcesOf(s ?? c.S, Calc.At(at).Row, Calc.At(at).Col, out _).Select(x => (x.Sheet == (s ?? c.S) ? "" : x.Sheet.Name + "!") + A1.Range(x.Area) + (x.Name is null ? "" : $"({x.Name})")));

    private static string Users(Calc c, string at) => string.Join(" ", c.Ed.UsersOf(c.S, Calc.At(at).Row, Calc.At(at).Col, 100).First.Select(x => (x.Sheet == c.S ? "" : x.Sheet.Name + "!") + A1.Cell(x.Row, x.Col)));

    private static string Steps(Calc c, string at) => string.Join(" ; ", c.Ed.StepsOf(c.S, Calc.At(at).Row, Calc.At(at).Col).All().Steps.Select(x => $"{x.Part} > {x.Result}" + (x.Note == StepNote.None ? "" : $" [{x.Note}]")));

    // ---- Where it comes from ----

    [Fact]
    public void SourcesAreToldInTheOrderOfTheFormula()
    {
        var c = new Calc();
        c.Fill("A1", "1|2|3/4|5|6");
        var other = c.Ed.AddSheet(1, "Más lap");
        c.Ed.DefineName("Adó", c.S, Calc.Range("B2"));
        c.Ed.SetName(null, "Bruttó", "=Adó*1.27+Sheet1!C2", c.S, default);
        c["E1"] = "=B1+SUM(A1:C2)*$A$1-B1+'Más lap'!A1:B2+Adó";
        Assert.Equal("B1 A1:C2 A1 Más lap!A1:B2 B2(Adó)", Sources(c, "E1"));
        c["E2"] = "=Bruttó+INDIRECT(\"C\"&A1)+SUM(OFFSET(A1,1,0,1,2))";
        Assert.Equal("B2(Bruttó) C2(Bruttó) C1 A1 A2:B2", Sources(c, "E2"));
        c["E3"] = "=LET(x,A1,y,B1,x+y+Adó)";
        Assert.Equal("A1 B1 B2(Adó)", Sources(c, "E3"));
        c["E4"] = "=SUM('Sheet1:Más lap'!A1)";
        Assert.Equal("A1 Más lap!A1", Sources(c, "E4"));
        c["E5"] = "=5*2";
        Assert.Equal("", Sources(c, "E5"));
        Assert.Equal("", Sources(c, "A1"));
        Assert.Empty(c.Ed.SourcesOf(other, 5, 5, out _));
    }

    [Fact]
    public void UsersAreFoundThroughAreasNamesAndTables()
    {
        var c = new Calc();
        c.Fill("A1", "Név|Ár/alma|5/körte|7");
        c.Ed.MakeTable(c.S, Calc.Range("A1:B3"), true);
        var other = c.Ed.AddSheet(1, "Más");
        c.Ed.DefineName("Ára", c.S, Calc.Range("B2"));
        c["D1"] = "=B2*2";
        c["D2"] = "=SUM(B:B)";
        c["D3"] = $"=SUM({c.Book.Tables[0].Name}[Ár])";
        c["D4"] = "=Ára+1";
        c["D5"] = "=D1+1";
        c["D6"] = "=B3";
        c.Ed.SetInput(other, 0, 0, "=Sheet1!B2");
        Assert.Equal("D1 D2 D3 D4 Más!A1", Users(c, "B2"));
        Assert.Equal("D5", Users(c, "D1"));
        Assert.Equal("", Users(c, "D5"));
        // The first ones, and how many there are.
        for (var i = 10; i < 60; i++)
        {
            c.Ed.SetInput(c.S, i, 5, "=$B$2");
        }
        var (first, count) = c.Ed.UsersOf(c.S, 1, 1, 10);
        Assert.Equal((10, 55), (first.Count, count));
    }

    [Fact]
    public void AnErrorIsFollowedToWhereItBegins()
    {
        var c = new Calc();
        c.Fill("A1", "5|0");
        c["C1"] = "=A1/B1";
        c["C2"] = "=C1+1";
        c["C3"] = "=SUM(C1:C2)";
        c["C4"] = "=C3*2";
        Assert.Equal((c.S, 0, 2), c.Ed.OriginOfError(c.S, 3, 2));
        Assert.Null(c.Ed.OriginOfError(c.S, 0, 2));
        // In a circle it comes to an end as well.
        c["D1"] = "=D2";
        c["D2"] = "=D1";
        _ = c.Ed.OriginOfError(c.S, 0, 3);
    }

    [Fact]
    public void NumbersThatCouldBeTurnedAreOffered()
    {
        var c = new Calc();
        c.Fill("A1", "Ár|1000/Darab|5/Áfa|0.27");
        c["B4"] = "=B1*B2";
        c["B5"] = "=B4*(1+B3)";
        Assert.Equal("B3 B1 B2", string.Join(" ", c.Ed.InputsOf(c.S, 4, 1, 8).Select(x => A1.Cell(x.Row, x.Col))));
    }

    // ---- Step by step ----

    [Fact]
    public void AFormulaIsWorkedOutFromTheInsideOut()
    {
        var c = new Calc();
        c.Fill("A1", "10|4|/2|alma|");
        c["D1"] = "=(A1+B1)*2-A2^3";
        Assert.Equal("A1 > 10 ; B1 > 4 ; 10+4 > 14 ; 14*2 > 28 ; A2 > 2 ; 2^3 > 8 ; 28-8 > 20", Steps(c, "D1"));
        c["D2"] = "=IF(A1>5,SUM(A1:B1),1/0)";
        Assert.Equal("A1 > 10 ; 10>5 > TRUE ; IF(TRUE,SUM(A1:B1),1/0) > SUM(A1:B1) [BranchTrue] ; SUM(A1:B1) > 14", Steps(c, "D2"));
        c["D3"] = "=IFERROR(A1/C1,\"nincs\")&\"!\"";
        Assert.Equal("A1 > 10 ; C1 > (empty) ; 10/(empty) > #DIV/0! ; IFERROR(#DIV/0!,\"nincs\") > \"nincs\" [InsteadOfError] ; \"nincs\"&\"!\" > \"nincs!\"", Steps(c, "D3"));
        c["D4"] = "=VLOOKUP(MAX(1,A2),A2:B2,2)";
        Assert.Equal("MAX(1,A2) > 2 ; VLOOKUP(2,A2:B2,2) > \"alma\"", Steps(c, "D4"));
        c["D5"] = "=-A1%";
        Assert.Equal("A1 > 10 ; 10% > 0.1 ; -0.1 > -0.1", Steps(c, "D5"));
        c["D6"] = "=5";
        Assert.Equal("", Steps(c, "D6"));
        c["D7"] = "=SUMPRODUCT((A1:B1>5)*A1:B1)";
        Assert.Equal("A1:B1>5 > {TRUE,FALSE} ; {TRUE,FALSE}*A1:B1 > {10,0} ; SUMPRODUCT({10,0}) > 10", Steps(c, "D7"));
        c["D8"] = "=LET(x,A1,x*x)+1";
        Assert.Equal("LET(x,A1,x*x) > 100 ; 100+1 > 101", Steps(c, "D8"));
        c["D9"] = "=CHOOSE(A2,1/0,A1,3)";
        Assert.Equal("A2 > 2 ; CHOOSE(2,1/0,A1,3) > A1 ; A1 > 10", Steps(c, "D9"));
    }

    [Fact]
    public void TheStepsSayWhereTheyAre()
    {
        var c = new Calc("hu-HU");
        c.Fill("A1", "10|2,5");
        c.Ed.SetName(null, "Áfa", "27%", c.S, default);
        c["C1"] = "=A1*(1+Áfa)";
        c["C2"] = "=C1+B1";
        var steps = c.Ed.StepsOf(c.S, 1, 2);
        Assert.Equal("C1+B1", steps.Formula);
        Assert.True(steps.Next());
        var first = steps.Steps[0];
        Assert.Equal(("C1+B1", 0, 2, "C1", "12,7"), (first.Text, first.Start, first.Length, first.Part, first.Result));
        Assert.Equal((c.S, 0, 2), first.Cell);
        Assert.Equal("12,7+B1", steps.Text);
        steps.All();
        Assert.Equal(15.2, steps.Result.Number, 12);
        var inner = c.Ed.StepsOf(c.S, 0, 2).All();
        Assert.Equal("A1 > 10 ; Áfa > 0,27 ; 1+0,27 > 1,27 ; 10*1,27 > 12,7", string.Join(" ; ", inner.Steps.Select(s => s.Part + " > " + s.Result)));
        Assert.Equal(["10*(1+Áfa)", 6, 3], new object[] { inner.Steps[1].Text, inner.Steps[1].Start, inner.Steps[1].Length });
    }

    /// <summary>However a formula is made: in the end the steps give what the cell gives.</summary>
    [Fact]
    public void TheLastStepGivesTheResultOfTheCell()
    {
        var c = new Calc();
        c.Fill("A1", "1|2|3/4|5|x/7||9").Fill("E1", "alma|1/körte|2/szilva|3");
        c.Ed.DefineName("Terület", c.S, Calc.Range("A1:B2"));
        c.Ed.SetName(null, "Dupla", "=LAMBDA(x,x*2)", c.S, default);
        var formulas = new List<string>
        {
            "A1+B1*C1-A2/B2", "SUM(A1:B2)*AVERAGE(Terület)", "IF(C2=\"x\",IF(A1>B1,1,B3),3)", "IF(A1:A3>2,A1:A3,0)", "A1:A3*B1", "TRANSPOSE(A1:C1)&\"\"", "INDEX(E1:F3,MATCH(\"körte\",E1:E3,0),2)+1", "SUMIF(A1:A3,\">\"&A1,B1:B3)", "Dupla(A1)+1", "MAP(A1:A3,LAMBDA(v,v+1))",
            "-A1^2", "A1&B1&C2", "NOT(A1>B1)", "AND(A1=1,B1=2,1/0)", "OR(A1=1,B1=5)", "IFS(A1>5,1,B1=2,\"kettő\")", "SWITCH(B1,1,\"a\",2,\"b\",\"c\")", "IFERROR(1/0,A1:A2)", "SUM(A1:A3 A2:C2)", "SUM(A1:INDEX(A1:A9,3))", "ROW(A5)+COLUMN(C1)", "SUM((A1:A3>1)*(B1:B3))", "TEXT(A1,\"0.00\")", "B3+0", "B3&\"\"", "B3", "C2+1", "@A1:A3",
            "SUM(SEQUENCE(3,2)*2)", "XLOOKUP(\"alma\",E1:E3,F1:F3)", "FILTER(E1:E3,F1:F3>1)", "COUNTIF(A1:C3,\">3\")", "RATE(12,-100,1000)", "PRICE(45000,46500,0.05,0.06,100,2)", "IF(TRUE,,5)", "IF(A1=2,5)", "ISREF(A1)", "OFFSET(A1,1,1)*2", "INDIRECT(\"B\"&A1)", "LET(a,A1,b,B1,a+b)*2", "{1,2;3,4}*2", "SUM({1,2,3})", "A1%%", "(((A1)))", "CHOOSE({1,2},A1:A3,B1:B3)", "SUMPRODUCT(--(A1:A3>1))", "ABS(-5)", "MAX(A1:A3,10)-MIN(-1,B1)",
        };
        foreach (var formula in formulas)
        {
            c["AE201"] = "=" + formula;
            var cell = c.S.Cells.Get(200, 30)!.Formula!;
            var expected = Calc.Text(cell.Result);
            var steps = c.Ed.StepsOf(c.S, 200, 30).All();
            Assert.True(steps.IsDone);
            Assert.True(Calc.Text(steps.Result) == Calc.Text(cell.Result), $"{formula}: {Calc.Text(steps.Result)}, not {expected}\n" + string.Join("\n", steps.Steps));
        }
    }

    [Fact]
    public void LongAndDeepFormulasComeToAnEnd()
    {
        var c = new Calc();
        c.Fill("A1", "1|2");
        c["C1"] = "=" + string.Join("+", Enumerable.Repeat("A1", 900));
        var steps = c.Ed.StepsOf(c.S, 0, 2).All();
        Assert.Equal(FormulaSteps.MostSteps, steps.Steps.Count);
        Assert.Equal(900, steps.Result.Number);
        c["C2"] = "=" + new string('(', 60) + "A1" + string.Concat(Enumerable.Repeat("+1)", 60));
        Assert.Equal(61, c.Ed.StepsOf(c.S, 1, 2).All().Result.Number);
        c["C3"] = "=RAND()*A1";
        Assert.True(c.Ed.StepsOf(c.S, 2, 2).All().IsDone);
    }

    // ---- What is hidden stays hidden ----

    /// <summary>A formula that is not to be seen can be read neither by its steps nor by what it reads, nor by being among those that read a cell; and it does not lie on the way of an error.</summary>
    [Fact]
    public void HiddenFormulasCannotBeReadThisWay()
    {
        var c = new Calc();
        c.Fill("A1", "5|0|3");
        c["D1"] = "=A1/B1+C1";
        c["D2"] = "=D1*2";
        c["D3"] = "=A1*7";
        c["E1"] = "=SEQUENCE(3)*A1";
        c.Ed.SetStyle(c.S, [Calc.Range("D1"), Calc.Range("E1")], new StyleChange { HidesFormula = true });
        // Without the protection nothing is hidden yet.
        Assert.Equal("A1 B1 C1", Sources(c, "D1"));
        Assert.Equal("D1 E1 D3", Users(c, "A1"));
        Assert.Equal((c.S, 0, 3), c.Ed.OriginOfError(c.S, 1, 3));
        Assert.False(c.Ed.HasHiddenFormulas);
        c.Ed.Protect(c.S, Permissions.All);
        Assert.True(c.Ed.HasHiddenFormulas);
        Assert.Equal("", Sources(c, "D1"));
        Assert.Equal("", Sources(c, "E1"));
        Assert.Equal("", Sources(c, "E2"));
        Assert.Equal("D3", Users(c, "A1"));
        Assert.Equal(1, c.Ed.UsersOf(c.S, 0, 0, 0).Count);
        Assert.Equal("D1", Sources(c, "D2"));
        Assert.Equal((c.S, 0, 3), c.Ed.OriginOfError(c.S, 1, 3));
        Assert.Null(c.Ed.OriginOfError(c.S, 0, 3));
        Assert.Empty(c.Ed.InputsOf(c.S, 0, 3, 9));
        Assert.Empty(c.Ed.InputsOf(c.S, 1, 3, 9));
        foreach (var at in new[] { "D1", "E1", "E2" })
        {
            Assert.Equal("refused.formulaHidden", Assert.Throws<EditRefusedException>(() => c.Ed.StepsOf(c.S, Calc.At(at).Row, Calc.At(at).Col)).Key);
            Assert.Equal("", c.Formula(at));
        }
        // A step that only looks at the hidden cell shows its result and nothing more.
        var step = Assert.Single(c.Ed.StepsOf(c.S, 1, 3).All().Steps, s => s.Cell is not null);
        Assert.Equal(("D1", "#DIV/0!"), (step.Part, step.Result));
    }
}
