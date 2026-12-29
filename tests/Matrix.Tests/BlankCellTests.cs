// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Xunit;

namespace Matrix.Tests;

/// <summary>An empty cell stays empty in a list that a function gives (VSTACK, SORT, FILTER…), as in Excel, and so does everything that asks for it there. All of it was asked of Excel 2024.</summary>
public class BlankCellTests
{
    private const string Red = "FF0000";

    /// <summary>A1 5, A2 empty, A3 a text, A4 2.</summary>
    private static Calc Some() => new Calc().Fill("A1", "5//x/2");

    /// <summary>In a cell nothing would be seen of it: there it is a zero.</summary>
    [Theory]
    [InlineData("VSTACK(A1:A4)", "5", "0", "x", "2")]
    [InlineData("SORT(A1:A4)", "2", "5", "x", "0")]
    [InlineData("UNIQUE(A1:A4)", "5", "0", "x", "2")]
    [InlineData("TOCOL(A1:A4)", "5", "0", "x", "2")]
    [InlineData("TOCOL(A1:A4,1)", "5", "x", "2", "")]
    [InlineData("VSTACK(A1:A4)&\"\"", "5", "", "x", "2")]
    [InlineData("ISBLANK(SORT(A1:A4))", "FALSE", "FALSE", "FALSE", "TRUE")]
    [InlineData("LEN(FILTER(A1:A4,A1:A4<>\"x\"))", "1", "0", "1", "")]
    public void InCells(string formula, params string[] expected)
    {
        var c = Some();
        c["C1"] = "=" + formula;
        Assert.Equal(expected, new[] { "C1", "C2", "C3", "C4" }.Select(a => c[a]));
    }

    [Theory]
    [InlineData("=INDEX(SORT($A$1:$A$4),4)", false)]
    [InlineData("=INDEX(SORT($A$1:$A$4),4)=\"\"", true)]
    [InlineData("=INDEX(SORT($A$1:$A$4),4)=0", true)]
    [InlineData("=ISBLANK(INDEX(VSTACK($A$1:$A$4),2))", true)]
    public void InColouringRulesAndChecks(string formula, bool holds)
    {
        var c = Some();
        c.Ed.AddRule(c.S, [Calc.Range("D1")], new RuleDraft(RuleKind.Formula) { First = formula, Look = new StyleChange { Fill = 0xFF0000 } });
        Assert.Equal(holds ? Red : "", c.S.Rules.At(0, 3)?.Style.Fill?.Hex ?? "");
        c.Ed.SetCheck(c.S, null, [Calc.Range("E1")], new CheckDraft(CheckKind.Formula) { First = formula });
        var typed = Record.Exception(() => c.Ed.SetInput(c.S, 0, 4, "1"));
        Assert.Equal(!holds, typed is CheckFailedException);
    }

    /// <summary>A macro of Excel gets them as Empty.</summary>
    [Theory]
    [InlineData("Sort(Range(\"A1:A4\"))(4, 1)", "Empty")]
    [InlineData("Sort(Range(\"A1:A4\"))(3, 1)", "String")]
    [InlineData("Unique(Range(\"A1:A4\"))(2, 1)", "Empty")]
    [InlineData("Transpose(Range(\"A1:A4\"))(2)", "Empty")]
    [InlineData("VLookup(5, Range(\"A1:B4\"), 2, False)", "Empty")]
    public void InMacrosOfExcel(string call, string expected) =>
        Assert.Equal(expected, VbaTry.Do(Some(), $"MsgBox TypeName(WorksheetFunction.{call})")[0]);

    /// <summary>In a workbook that is opened the results of Excel are the ones this program gives as well: nothing changes when something else is worked out again.</summary>
    [Fact]
    public void AfterOpeningNothingChanges()
    {
        var c = Some();
        c["C1"] = "=SORT(A1:A4)";
        c["D1"] = "=COUNT(C1:C4)&\"/\"&COUNTBLANK(C1:C4)&\"/\"&COUNT(SORT(A1:A4))&\"/\"&COUNTA(SORT(A1:A4))";
        Assert.Equal("3/0/2/4", c["D1"]);
        var book = XlsxReader.Read(XlsxWriter.Write(c.Book), System.Globalization.CultureInfo.GetCultureInfo("en-US"));
        book.Calculator.RecalculateAll();
        Assert.Equal(["2", "5", "x", "0", "3/0/2/4"], new[] { (0, 2), (1, 2), (2, 2), (3, 2), (0, 3) }.Select(x => new Editor(book).Shown(book.Sheets[0], x.Item1, x.Item2)));
    }
}
