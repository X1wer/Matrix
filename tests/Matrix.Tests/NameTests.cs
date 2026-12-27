// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Xunit;

namespace Matrix.Tests;

/// <summary>Names for cells, numbers and formulas: made, changed, called differently, taken away.</summary>
public class NameTests
{
    private static DefinedName N(Calc c, string name, Sheet? scope = null) => c.Book.Names.Single(n => n.Scope == scope && n.Name == name);

    private static void Set(Calc c, string name, string? text, DefinedName? old = null, Sheet? scope = null, string? comment = null, string at = "A1") => c.Ed.SetName(old, name, text, c.S, new CellPos(Calc.At(at).Row, Calc.At(at).Col), scope, comment);

    private static string Refused(Action act) => Assert.Throws<EditRefusedException>(act).Key;

    [Theory]
    [InlineData("27%", "27%", "27%", "0.27")]
    [InlineData("0,27", "0.27", "0,27", "0.27")]
    [InlineData("-5", "-5", "-5", "-5")]
    [InlineData("=0,27", "0.27", "0,27", "0.27")]
    [InlineData("12 500", "12500", "12500", "12500")]
    [InlineData("=1000*(1+27%)", "1000*(1+27%)", "=1000*(1+27%)", "1270")]
    [InlineData("=SZUM(B1:B2)*2", "SUM(Munka1!$B$1:$B$2)*2", "=SZUM(Munka1!$B$1:$B$2)*2", "14")]
    [InlineData("=B1", "Munka1!$B$1", "=Munka1!$B$1", "3")]
    [InlineData("=B:B", "Munka1!$B:$B", "=Munka1!$B:$B", "")]
    [InlineData("alma", "\"alma\"", "alma", "alma")]
    [InlineData("=\"12\"", "\"12\"", "=\"12\"", "12")]
    [InlineData("IGAZ", "TRUE", "=IGAZ", "TRUE")]
    [InlineData("={1;2;3}", "{1;2;3}", "={1;2;3}", "")]
    public void WhatIsTypedIsUnderstood(string typed, string inFile, string again, string value)
    {
        var c = new Calc("hu-HU");
        c.Fill("B1", "3/4");
        Set(c, "Kulcs", typed);
        Assert.Equal(inFile, N(c, "Kulcs").Text);
        Assert.Equal(again, c.Ed.NameText(N(c, "Kulcs"), default));
        if (value.Length > 0)
        {
            Assert.Equal(value, c.Run("=Kulcs"));
        }
        // Typed again as it is shown nothing changes.
        var position = c.Book.History.Position;
        Set(c, "Kulcs", again, N(c, "Kulcs"));
        Assert.Equal(inFile, N(c, "Kulcs").Text);
        Assert.Equal(position, c.Book.History.Position);
        while (c.Book.Names.Count > 0)
        {
            Assert.NotNull(c.Book.History.Undo());
        }
        Assert.Equal("3", c["B1"]);
    }

    [Fact]
    public void EveryFormulaFollowsANameThatIsCalledDifferently()
    {
        var c = new Calc();
        c.Fill("A1", "Név|Ár/alma|100/körte|200");
        var other = c.Ed.AddSheet(1, "Másik");
        Set(c, "Kulcs", "27%");
        Set(c, "Szorzó", "=1+Kulcs");
        Set(c, "Dupla", "=LAMBDA(x,x*2)");
        c.Ed.SetName(null, "Kulcs", "50%", other, default, other);
        c["D1"] = "=B2*Kulcs+kulcs";
        c["D2"] = "=B3*Szorzó";
        c["D3"] = "=LET(Kulcs,3,Kulcs*2)+Kulcs";
        c["D4"] = "=Dupla(Kulcs)";
        c.Ed.SetInput(other, 0, 0, "=Kulcs*2");
        c.Ed.SetInput(other, 1, 0, "=Sheet1!Kulcs*2");
        var before = string.Join("|", c["D1"], c["D2"], c["D3"], c["D4"], Calc.Text(other.ValueAt(0, 0)), Calc.Text(other.ValueAt(1, 0)));
        Set(c, "Áfa", null, N(c, "Kulcs"));
        Assert.Equal("=B2*Áfa+Áfa", c.Formula("D1"));
        Assert.Equal("=LET(Kulcs,3,Kulcs*2)+Áfa", c.Formula("D3"));
        Assert.Equal("=DUPLA(Áfa)", c.Formula("D4"));
        // The other sheet has one of its own that is called the same: that one stays.
        Assert.Equal("=Kulcs*2", c.Formula("A1", other));
        Assert.Equal("1+Áfa", N(c, "Szorzó").Text);
        Assert.Equal(before, string.Join("|", c["D1"], c["D2"], c["D3"], c["D4"], Calc.Text(other.ValueAt(0, 0)), Calc.Text(other.ValueAt(1, 0))));
        Set(c, "Kétszer", null, N(c, "Dupla"));
        Assert.Equal("=Kétszer(Áfa)", c.Formula("D4"));
        Assert.Equal("0.54", c["D4"]);
        // Only written differently: that is no other name.
        Set(c, "ÁFA", null, N(c, "Áfa"));
        Assert.Equal("0.54", c["D4"]);
        c.Book.History.Undo();
        c.Book.History.Undo();
        c.Book.History.Undo();
        Assert.Equal("=B2*Kulcs+kulcs", c.Formula("D1"));
        Assert.Equal(before, string.Join("|", c["D1"], c["D2"], c["D3"], c["D4"], Calc.Text(other.ValueAt(0, 0)), Calc.Text(other.ValueAt(1, 0))));
    }

    [Fact]
    public void RulesChecksAndChartsFollowAsWell()
    {
        var c = new Calc();
        c.Fill("A1", "Név|Ár/alma|100/körte|200/szilva|50");
        c.Ed.DefineName("Árak", c.S, Calc.Range("B2:B4"));
        Set(c, "Határ", "120");
        c.Ed.SetCheck(c.S, null, [Calc.Range("D1")], new CheckDraft(CheckKind.List) { First = "=Árak" });
        c.Ed.AddRule(c.S, [Calc.Range("B2:B4")], new RuleDraft(RuleKind.Formula) { Look = new StyleChange { Bold = true }, First = "=B2>Határ" });
        Set(c, "Költségek", null, N(c, "Árak"));
        Set(c, "Küszöb", null, N(c, "Határ"));
        var xml = c.S.Xml.ToString();
        Assert.Contains("Költségek", xml);
        Assert.Contains("Küszöb", xml);
        Assert.DoesNotContain("Árak", xml);
        Assert.DoesNotContain("Határ", xml);
        Assert.Equal(3, c.S.Checks.ChoicesAt(0, 3)!.Shown.Count);
        Assert.NotNull(c.S.Rules.At(2, 1));
    }

    [Fact]
    public void WhatCannotBeIsRefusedWithAReason()
    {
        var c = new Calc();
        c.Fill("A1", "Név|Ár/alma|100");
        c.Ed.MakeTable(c.S, Calc.Range("A1:B2"), true);
        var table = c.Book.Tables[0].Name;
        Set(c, "Első", "1");
        Set(c, "Második", "=Első*2");
        foreach (var wrong in new[] { "", "A1", "XFD1048576", "R1C1", "R", "c", "S", "o", "S1O1", "s2o", "1x", "x y", "x-y", ".x", "€x", @"\x", @"\1", "TRUE", "IGAZ", "_xlnm.x", new string('a', 256) })
        {
            Assert.Equal("refused.name", Refused(() => Set(c, wrong, "5")));
        }
        foreach (var right in new[] { "Áfa", "XFE1", "SUM", "_x", @"\", @"\_x", @"\xy", "x.y", "x?y", "Költség_2024", "Só", "Or", "Os12b", "é", new string('a', 255) })
        {
            Set(c, right, "5");
        }
        Assert.Equal("refused.nameTaken", Refused(() => Set(c, "első", "5")));
        Assert.Equal("refused.nameTaken", Refused(() => Set(c, table, "5")));
        Assert.Equal("refused.nameTaken", Refused(() => Set(c, "Második", null, N(c, "Első"))));
        Assert.Equal("refused.nameEmpty", Refused(() => Set(c, "Új", " ")));
        Assert.Equal("refused.nameCircle", Refused(() => Set(c, "Új", "=Új+1")));
        Assert.Equal("refused.nameCircle", Refused(() => Set(c, "Első", "=Második+1", N(c, "Első"))));
        Assert.Equal("refused.nameRow", Refused(() => Set(c, "Új", "=[@Ár]")));
        Assert.Equal("refused.nameComment", Refused(() => Set(c, "Új", "5", comment: new string('x', 256))));
        Assert.ThrowsAny<FormulaException>(() => Set(c, "Új", "=SUM("));
        // Called like something a formula calls its own.
        c["D1"] = "=LET(x,2,x*Első)";
        Assert.Equal("refused.nameTaken", Refused(() => Set(c, "x", null, N(c, "Első"))));
        Assert.Equal("2", c["D1"]);
        Assert.Equal("=LET(x,2,x*Első)", c.Formula("D1"));
    }

    /// <summary>In Excel, too, the protection of sheets and of the workbook leaves names alone; that a formula is hidden stays so.</summary>
    [Fact]
    public void ProtectionLeavesNamesAlone()
    {
        var c = new Calc();
        c["A1"] = "5";
        c["B1"] = "=A1*Kulcs";
        Set(c, "Kulcs", "2");
        c.Ed.SetStyle(c.S, [Calc.Range("B1")], new StyleChange { HidesFormula = true });
        c.Ed.Protect(c.S, Permissions.None);
        c.Ed.ProtectBook();
        Set(c, "Szorzó", "3", N(c, "Kulcs"));
        Assert.Equal("15", c["B1"]);
        Assert.Equal("", c.Formula("B1"));
        Set(c, "Kerülő", "=FORMULATEXT(B1)");
        c.Ed.UnprotectBook();
        Assert.Equal("#N/A", Calc.Text(c.Ed.NameValue(N(c, "Kerülő"), c.S, default)!.Value));
        c.Ed.DeleteName(N(c, "Szorzó"), c.S);
        Assert.Equal("#NAME?", c["B1"]);
    }

    [Fact]
    public void UsesAreCounted()
    {
        var c = new Calc();
        var other = c.Ed.AddSheet(1, "Másik");
        Set(c, "Kulcs", "2");
        c.Ed.SetName(null, "Kulcs", "3", other, default, other);
        Set(c, "Dupla", "=Kulcs*2");
        for (var i = 0; i < 30; i++)
        {
            c.Ed.SetInput(c.S, i, 0, $"=B{i + 1}*Kulcs");
        }
        c.Ed.SetInput(other, 0, 0, "=Kulcs+Sheet1!Kulcs");
        var uses = FormulaTrace.UsesOfNames(c.Book);
        Assert.Equal((32, 1), (uses[N(c, "Kulcs")], uses[N(c, "Kulcs", other)]));
        Assert.False(uses.ContainsKey(N(c, "Dupla")));
    }

    /// <summary>A name of a file whose addresses have no $ sign means other cells wherever it is used. It is shown for the cell one is at, and stays like that.</summary>
    [Fact]
    public void NamesThatDependOnTheirPlaceStayLikeThat()
    {
        var c = new Calc();
        c.Fill("A1", "1|2/3|4/5|6");
        c.Book.History.Run("x", () => c.Book.SetNames([DefinedName.From("Balra", null, "Sheet1!A1+1")]));
        c["C3"] = "=Balra";
        Assert.True(Editor.IsMoving(N(c, "Balra").Tree!));
        Assert.Equal("=Sheet1!B2+1", c.Ed.NameText(N(c, "Balra"), new CellPos(1, 1)));
        Set(c, "Balra", "=Sheet1!B2+10", N(c, "Balra"), at: "B2");
        Assert.Equal("Sheet1!A1+10", N(c, "Balra").Text);
        Set(c, "Mindig", "=Sheet1!B2+10", at: "B2");
        Assert.Equal("Sheet1!$B$2+10", N(c, "Mindig").Text);
        Assert.False(Editor.IsMoving(N(c, "Mindig").Tree!));
    }

    [Fact]
    public void TheFileKeepsThem()
    {
        var c = new Calc();
        c.Fill("A1", "10|20");
        Set(c, "Áfa", "27%", comment: "A kulcs 2026-ban");
        Set(c, "Bruttó", "=SUM(A1:B1)*(1+Áfa)");
        Set(c, "Dupla", "=LAMBDA(x,x*2)");
        Set(c, "Lista", "={1,2,3}");
        c.Ed.SetName(null, "Helyi", "alma", c.S, default, c.S);
        c["D1"] = "=Bruttó";
        c["D2"] = "=Dupla(Áfa)";
        var bytes = XlsxWriter.Write(c.Book, XlsxKind.Workbook, c.S);
        ExcelFiles.Keep(bytes, "names");
        var back = XlsxReader.Read(bytes, c.Book.Culture);
        Assert.Equal(c.Book.Names.Select(n => (n.Name, n.Text, n.Scope?.Name)), back.Names.Select(n => (n.Name, n.Text, n.Scope?.Name)));
        Assert.Equal("A kulcs 2026-ban", (string?)back.Names.Single(n => n.Name == "Áfa").Attributes.Single(a => a.Name == "comment"));
        Assert.Equal("38.1", Calc.Text(back.Sheets[0].ValueAt(0, 3)));
    }

    [Fact]
    public void ItCanBeRecordedAndPlayedAgain()
    {
        var c = new Calc();
        c.Fill("A1", "5|0");
        c["C1"] = "=A1*4";
        var recording = MacroTests.Record(c, () =>
        {
            Set(c, "Kulcs", "27%", comment: "mire jó");
            Set(c, "Szorzó", "=1+Kulcs");
            Set(c, "Áfa", null, N(c, "Kulcs"));
            c.Ed.SetGoal(c.Ed.SeekGoal(c.S, new CellPos(0, 2), 10, c.S, new CellPos(0, 0)).Run());
            c.Ed.DeleteName(N(c, "Szorzó"), c.S);
        });
        Assert.Equal(["NameFormulaStep", "NameFormulaStep", "NameFormulaStep", "GoalStep", "DeleteNameStep"], recording.Steps.Select(s => s.GetType().Name));
        var again = new Calc();
        again.Fill("A1", "7|0");
        again["C1"] = "=A1*8";
        MacroTests.Play(again, recording);
        Assert.Equal(["Áfa"], again.Book.Names.Select(n => n.Name));
        Assert.Equal("1.25", again["A1"]);
        again.Book.History.Undo();
        Assert.Equal("7", again["A1"]);
        Assert.Empty(again.Book.Names);
        // Without a formula there is nothing to look for: the recording stops, and nothing of it stays.
        var without = new Calc();
        Assert.Throws<PlayStoppedException>(() => MacroTests.Play(without, recording));
        Assert.Empty(without.Book.Names);
    }
}
