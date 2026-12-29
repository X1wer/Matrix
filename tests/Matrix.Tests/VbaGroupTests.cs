// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Matrix.Sheets.Shapes;
using Matrix.Sheets.Vba.Run;
using Xunit;
using static Matrix.Tests.TiedLineTests;

namespace Matrix.Tests;

/// <summary>
/// Groups, tied lines, icons and diagrams in macros of Excel. What each statement gives is held against Excel in macros-by-excel.zip ("shapes-tie", "shapes-group" and the like); here is what cannot
/// be seen there: one step back, another workbook, and that what cannot be done is said.
/// </summary>
public class VbaGroupTests
{
    private const string Two = "Set a = ActiveSheet.Shapes.AddShape(1, 20, 20, 80, 40)\na.Name = \"a\"\nSet b = ActiveSheet.Shapes.AddShape(9, 200, 150, 90, 60)\nb.Name = \"b\"\nSet l = ActiveSheet.Shapes.AddConnector(2, 0, 0, 10, 10)\nl.Name = \"l\"\n";

    private const string Joined = Two + "l.ConnectorFormat.BeginConnect a, 4\nl.ConnectorFormat.EndConnect b, 3\nSet g = ActiveSheet.Shapes.Range(Array(\"a\", \"b\", \"l\")).Group\ng.Name = \"g\"\n";

    private static Calc Us()
    {
        var c = new Calc().Fill("A1", "a|1");
        c.Ed.Layout = new PlainLayout();
        return c;
    }

    [Theory]
    [InlineData(Two + "l.ConnectorFormat.BeginConnect a, 4\nl.ConnectorFormat.EndConnect b, 3\nb.Left = 400\na.Rotation = 40\nl.RerouteConnections")]
    [InlineData(Two + "l.ConnectorFormat.BeginConnect a, 4\nl.ConnectorFormat.Type = msoConnectorCurve\nl.ConnectorFormat.BeginDisconnect\na.Delete")]
    [InlineData(Joined + "g.Left = 200\ng.Rotation = 30\ng.Flip msoFlipHorizontal\ng.Width = 500")]
    [InlineData(Joined + "g.Rotation = 90\ng.Ungroup")]
    [InlineData(Joined + "g.Fill.ForeColor.RGB = vbRed\nSet h = ActiveSheet.Shapes.Range(Array(\"g\", ActiveSheet.Shapes.AddShape(5, 5, 300, 50, 50).Name)).Group\nh.Ungroup")]
    [InlineData(Two + "ActiveSheet.Shapes.Range(Array(\"a\", \"b\")).Select\nSelection.ShapeRange.Group.Select\nSelection.ShapeRange.IncrementLeft 50\nSelection.ShapeRange.Ungroup.Select\nSelection.Delete")]
    public void OneUndoBringsAllOfItBack(string body)
    {
        var c = Us();
        var before = Calc.State(c.Book);
        VbaTry.Do(c, body);
        var after = Calc.State(c.Book);
        Assert.NotEqual(before, after);
        Tied(c.S);
        c.Book.History.Undo();
        Assert.Equal(before, Calc.State(c.Book));
        c.Book.History.Redo();
        Assert.Equal(after, Calc.State(c.Book));
        var saved = XlsxWriter.Write(c.Book);
        PreservationTests.AssertValid(saved);
        Tied(XlsxReader.Read(saved, Hu).Sheets[0]);
        c.Book.History.Undo();
        Assert.Equal("macro.vba.error", VbaTry.Fails(c, body + "\nWorksheets(\"Nincs\").Activate").Key);
        Assert.Equal(before, Calc.State(c.Book));
    }

    /// <summary>A line a macro has tied is tied like any other: it follows when the user moves its shape, too.</summary>
    [Fact]
    public void ATiedLineFollowsAfterwards()
    {
        var c = Us();
        VbaTry.Do(c, Two + "l.ConnectorFormat.BeginConnect a, 4\nl.ConnectorFormat.EndConnect b, 1");
        Assert.Equal(2, Tied(c.S));
        c.Ed.PlaceDrawing(c.S, Named(c.S, "b"), Put(c.S, 500, 60, 120, 80), false);
        Assert.Equal(2, Tied(c.S));
        c.Ed.InsertRows(c.S, 1, 5);
        Assert.Equal(2, Tied(c.S));
        // In between both ends may be at the same shape, as when a macro turns a line round.
        VbaTry.Do(c, "Set l = ActiveSheet.Shapes(\"l\")\nl.ConnectorFormat.BeginConnect ActiveSheet.Shapes(\"b\"), 5\nl.ConnectorFormat.EndConnect ActiveSheet.Shapes(\"a\"), 2");
        var (begin, i, end, j) = c.Ed.TiesOf(c.S, Named(c.S, "l"));
        Assert.Equal(("b", 4, "a", 1, 2), (begin!.Shape.Part.Name, i, end!.Shape.Part.Name, j, Tied(c.S)));
    }

    /// <summary>What is in a group can be looked at, and what cannot be done with it is said: nothing else is done instead.</summary>
    [Theory]
    [InlineData("g.GroupItems(1).Left = 5")]
    [InlineData("g.GroupItems(\"a\").TextFrame2.TextRange.Text = \"x\"")]
    [InlineData("a.Fill.ForeColor.RGB = 255")]
    [InlineData("a.Delete")]
    [InlineData("a.Name = \"más\"")]
    [InlineData("ActiveSheet.Shapes(\"b\").Rotation = 5")]
    [InlineData("x = a.ZOrderPosition")]
    [InlineData("x = a.TopLeftCell.Address")]
    [InlineData("x = a.LockAspectRatio\na.Width = 5")]
    [InlineData("l.ConnectorFormat.BeginDisconnect")]
    [InlineData("a.RerouteConnections")]
    [InlineData("x = g.ConnectionSiteCount")]
    [InlineData("g.SmartArt.AllNodes(1).TextFrame2.TextRange.Text = \"x\"")]
    [InlineData("ActiveSheet.Shapes.AddSmartArt Application.SmartArtLayouts(1), 1, 1, 100, 100")]
    [InlineData("ActiveSheet.Shapes.Range(Array(\"g\", \"g\")).Regroup")]
    public void WhatCannotBeDoneIsSaid(string body)
    {
        var c = Us();
        var before = Calc.State(c.Book);
        var program = VbaTry.Read(c, VbaTry.Project(VbaTry.Whole(Joined + body)));
        if (program.CanRun)
        {
            Assert.Equal("macro.vba.unsupported", VbaTry.Fails(c, Joined + body).Key);
        }
        else
        {
            Assert.All(program.Problems, p => Assert.Equal("macro.vba.unsupported", p.Key));
        }
        Assert.Equal(before, Calc.State(c.Book));
    }

    /// <summary>Why something cannot be in a group is told in the words of the program, as when the user tries it.</summary>
    [Fact]
    public void AChartStaysOutside()
    {
        var c = Us();
        var e = Assert.Throws<VbaStoppedException>(() => VbaTry.Do(c, Two + "ActiveSheet.ChartObjects.Add(10, 300, 200, 100).Name = \"d\"\nActiveSheet.Shapes.Range(Array(\"a\", \"d\")).Group"));
        Assert.Equal(("macro.stop.refused", "refused.group.not.chart"), (e.Problem.Key, Assert.IsType<EditRefusedException>(e.InnerException).Key));
        Assert.Empty(Drawing.Of(c.S));
    }

    /// <summary>What the program itself makes, macros can tell apart: an icon is a drawing of its own shape, a diagram of words a group; one Excel has made is number 24.</summary>
    [Fact]
    public void TheOtherDrawingsAreTold()
    {
        var c = Us();
        c.Ed.AddIcon(c.S, "house", Put(c.S, 10, 10, 96, 96), "ház");
        c.Ed.AddDiagram(c.S, new DiagramForm(DiagramKind.Tree), "Fent\n- egyik\n- másik", Put(c.S, 200, 10, 500, 300));
        VbaTry.Do(c, "Set s = ActiveSheet.Shapes(1)\nRange(\"A1\") = s.Type & \" \" & s.AlternativeText\nSet s = ActiveSheet.Shapes(2)\nRange(\"A2\") = s.Type & \" \" & s.HasSmartArt & \" \" & s.GroupItems.Count\n"
            + "For Each i In s.GroupItems\nIf Not i.Connector Then t = t & i.TextFrame2.TextRange.Text & \"|\"\nNext\nRange(\"A3\") = t\nRange(\"A4\") = s.GroupItems(1).ConnectorFormat.BeginConnectedShape.TextFrame2.TextRange.Text");
        Assert.Equal(("5 ház", "6 0 5"), (c["A1"], c["A2"]));
        Assert.Equal(["egyik", "Fent", "másik"], c["A3"].Split('|', StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.CurrentCulture));
        Assert.Equal("Fent", c["A4"]);
        // Moved by a macro it is still a diagram whose list can be changed.
        VbaTry.Do(c, "ActiveSheet.Shapes(2).Top = 300");
        Assert.NotNull(c.Ed.DiagramOf(c.S, Drawing.Of(c.S)[1]));
        var smart = new Calc(XlsxReader.Read(Sample()["smart-02.xlsx"], Hu));
        smart.Ed.Layout = new PlainLayout();
        VbaTry.Do(smart, "Set s = ActiveSheet.Shapes(\"folyamat\")\nRange(\"B1\") = s.Type & \" \" & s.HasSmartArt & \" \" & s.AutoShapeType & \" \" & ActiveSheet.Shapes(\"vonal\").ConnectorFormat.EndConnectedShape.Name");
        Assert.Equal("24 -1 -2 folyamat", smart["B1"]);
        Assert.Equal("macro.vba.unsupported", VbaTry.Fails(smart, "ActiveSheet.Shapes(\"folyamat\").Fill.ForeColor.RGB = 255").Key);
    }

    /// <summary>In another workbook as well: one step there.</summary>
    [Fact]
    public void InAnotherWorkbookItIsOneStepThere()
    {
        var s = new SelfStarter(VbaTry.Whole("Set w = Workbooks(\"Másik.xlsx\").Worksheets(1)\nSet a = w.Shapes.AddShape(1, 20, 20, 80, 40)\nSet b = w.Shapes.AddShape(9, 200, 150, 90, 60)\nSet l = w.Shapes.AddConnector(1, 0, 0, 5, 5)\nl.ConnectorFormat.BeginConnect a, 4\n"
            + "l.ConnectorFormat.EndConnect b, 1\nSet g = w.Shapes.Range(Array(a.Name, b.Name, l.Name)).Group\ng.Left = 100\nRange(\"A1\") = g.GroupItems.Count"), name: "Munka.xlsm");
        s.Beside["Másik.xlsx"] = (new Calc().Fill("A1", "idegen"), true);
        var there = s.Beside["Másik.xlsx"].Book;
        var before = Calc.State(there.Book);
        s.Run();
        Assert.Equal("3", s.C["A1"]);
        Assert.Single(Drawing.Of(there.S));
        Assert.Empty(Drawing.Of(s.C.S));
        there.Book.History.Undo();
        Assert.Equal(before, Calc.State(there.Book));
    }

    /// <summary>A shape of another sheet, or none at all, is no place for a line.</summary>
    [Theory]
    [InlineData("l.ConnectorFormat.BeginConnect Nothing, 1", 91)]
    [InlineData("l.ConnectorFormat.BeginConnect Range(\"A1\"), 1", 13)]
    [InlineData("l.ConnectorFormat.BeginConnect o, 1", -2147024809)]
    [InlineData("l.ConnectorFormat.BeginConnect a, 1E+300", 6)]
    [InlineData("l.ConnectorFormat.Type = 0", -2147024809)]
    public void WhatIsNoShapeIsAnError(string body, int number)
    {
        var c = Us();
        VbaTry.Do(c, Two + "Set o = Worksheets.Add().Shapes.AddShape(1, 5, 5, 20, 20)\nOn Error Resume Next\n" + body + "\nWorksheets(1).Range(\"A1\") = Err.Number");
        Assert.Contains(number.ToString(System.Globalization.CultureInfo.InvariantCulture), c.Book.Sheets.Select(s => c.Ed.Shown(s, 0, 0)));
    }
}
