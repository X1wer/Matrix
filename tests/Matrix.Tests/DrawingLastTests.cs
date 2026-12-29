// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using System.Xml.Linq;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Matrix.Sheets.Shapes;
using Matrix.Sheets.Vba.Run;
using Xunit;
using Xunit.Abstractions;
using static Matrix.Tests.TiedLineTests;

namespace Matrix.Tests;

/// <summary>What reviewer 3 (drawings) has found. Each test fails as long as the bug is there.</summary>
public class DrawingLastTests(ITestOutputHelper output)
{
    private const double Dot = 9525;
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace X = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
    private static readonly XNamespace Mc = "http://schemas.openxmlformats.org/markup-compatibility/2006";
    private static readonly XNamespace A14 = "http://schemas.microsoft.com/office/drawing/2010/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    private static void Change(Sheet s, Action<XElement, OoxmlPackage, string> act)
    {
        var package = s.Book.Package!.Clone();
        var part = package.RelOfKind(s.Part!, "drawing")!.Target;
        var root = package.Xml(part)!;
        act(root, package, part);
        package.Set(part, root);
        s.Book.History.Run("test", () => s.Book.SetPackage(package));
    }

    private static string Where(Sheet s) => string.Join(" | ", Seen(s).Select(x => $"{x.Shape.Seen.X / Dot:0} {x.Shape.Seen.Y / Dot:0} {x.Shape.Seen.Width / Dot:0} {x.Shape.Seen.Height / Dot:0}"));

    private void Tell(string line)
    {
        output.WriteLine(line);
    }

    private static XElement Root(Sheet s) => s.Book.Package!.Xml(s.Book.Package.RelOfKind(s.Part!, "drawing")!.Target)!;

    // ---- a variable for a part of a group that is deleted ----

    [Theory]
    [InlineData("g.Delete")]
    [InlineData("ActiveSheet.Shapes(1).Delete")]
    public void AVariableForAPartOfADeletedGroupIsNoOther(string gone)
    {
        foreach (var use in new[] { "a.Left = 5", "x = a.Name", "a.Delete" })
        {
            var c = New();
            VbaTry.Do(c, "Set a = ActiveSheet.Shapes.AddShape(1, 20, 20, 80, 40)\nSet b = ActiveSheet.Shapes.AddShape(1, 120, 20, 80, 40)\nSet g = ActiveSheet.Shapes.Range(Array(1, 2)).Group\n" + gone
                + "\nSet n = ActiveSheet.Shapes.AddShape(9, 200, 150, 90, 60)\nn.Name = \"uj\"\nOn Error Resume Next\n" + use + "\nRange(\"A1\").Value = Err.Number\nRange(\"A2\").Value = ActiveSheet.Shapes.Count\nRange(\"A3\").Value = ActiveSheet.Shapes(1).Left");
            output.WriteLine($"{use}: {c["A1"]} {c["A2"]} {c["A3"]}");
            Assert.Equal((use, "1", "200"), (use, c["A2"], c["A3"]));
            Assert.NotEqual("0", c["A1"]);
        }
    }

    // ---- two lines with the same number and name ----

    [Fact]
    public void LinesWithTheSameNumberAreNotTouched()
    {
        var c = New();
        int a = Shape(c, "rect", 100, 100), b = Shape(c, "rect", 500, 300), d = Shape(c, "rect", 100, 500), e = Shape(c, "rect", 500, 700);
        c.Ed.ConnectShapes(c.S, "bentConnector3", LineEnd.On(a, 3), LineEnd.On(b, 1));
        c.Ed.ConnectShapes(c.S, "bentConnector3", LineEnd.On(d, 3), LineEnd.On(e, 1));
        Change(c.S, (root, _, _) =>
        {
            foreach (var line in root.Descendants().Where(x => x.Name.LocalName == "cxnSp"))
            {
                line.Descendants().First(x => x.Name.LocalName == "cNvPr").ReplaceAttributes(new XAttribute("id", 0), new XAttribute("name", ""));
                // Its bend pulled about by hand.
                line.Descendants().First(x => x.Name.LocalName == "avLst").ReplaceNodes(new XElement(A + "gd", new XAttribute("name", "adj1"), new XAttribute("fmla", "val 20000")));
            }
        });
        var before = Root(c.S).Elements().Where(x => x.Descendants().Any(y => y.Name.LocalName == "cxnSp")).Select(x => x.ToString()).ToList();
        c.Ed.AddShape(c.S, "rect", Put(c.S, 900, 900, 50, 50));
        var after = Root(c.S).Elements().Where(x => x.Descendants().Any(y => y.Name.LocalName == "cxnSp")).Select(x => x.ToString()).ToList();
        Assert.Equal(before, after);
    }

    // ---- short names in a copied group ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ShortNamesGoAlongWithACopy(bool other)
    {
        var c = New();
        Shape(c, "rect", 100, 100);
        Shape(c, "rect", 300, 100);
        c.Ed.GroupShapes(c.S, Drawing.Of(c.S));
        Change(c.S, (root, _, _) =>
        {
            root.Add(new XAttribute(XNamespace.Xmlns + "a14", A14), new XAttribute(XNamespace.Xmlns + "mc", Mc));
            var sp = root.Descendants().First(e => e.Name.LocalName == "grpSp").Elements().First(e => e.Name.LocalName == "sp");
            sp.ReplaceWith(new XElement(Mc + "AlternateContent", new XElement(Mc + "Choice", new XAttribute("Requires", "a14"), new XElement(sp)), new XElement(Mc + "Fallback", new XElement(sp))));
        });
        PreservationTests.AssertValid(XlsxWriter.Write(c.Book));
        c.Ed.AddSheet(1);
        var target = other ? c.Book.Sheets[1] : c.S;
        c.Ed.PasteShape(c.Ed.CopyShape(c.S, Drawing.Of(c.S).Single()), target, Put(target, 500, 500, 320, 60));
        var saved = XlsxWriter.Write(c.Book);
        var back = XlsxReader.Read(saved, Hu);
        var content = Xml(back.Sheets[other ? 1 : 0], Drawing.Of(back.Sheets[other ? 1 : 0])[^1]);
        foreach (var choice in content.Descendants().Where(e => e.Name.LocalName == "Choice"))
        {
            Assert.NotNull(choice.GetNamespaceOfPrefix((string)choice.Attribute("Requires")!));
        }
        PreservationTests.AssertValid(saved);
    }

    // ---- what somebody has changed on a diagram in Excel ----

    private static Calc Tree(out Func<Drawing> one, DiagramKind kind = DiagramKind.Tree)
    {
        var c = New();
        c.Ed.AddDiagram(c.S, new DiagramForm(kind), "Fent\n- egyik\n- másik\nKettő", Put(c.S, 100, 100, 500, 300));
        one = () => Drawing.Of(c.S).First(d => Editor.IsDiagram(d));
        return c;
    }

    [Theory]
    [InlineData("kind")]
    [InlineData("style")]
    [InlineData("lineTail")]
    [InlineData("lineKind")]
    public void WhatExcelHasChangedStays(string what)
    {
        var c = Tree(out var one);
        Change(c.S, (root, _, _) =>
        {
            var box = root.Descendants().First(e => e.Name.LocalName == "sp" && ShapePicture.AboutOf(e).Name == "MatrixItem:1");
            var line = root.Descendants().First(e => e.Name.LocalName == "cxnSp");
            var about = box.Elements().First(e => e.Name.LocalName == "spPr");
            switch (what)
            {
                case "kind": about.Elements().First(e => e.Name.LocalName == "prstGeom").ReplaceWith(new XElement(A + "prstGeom", new XAttribute("prst", "ellipse"), new XElement(A + "avLst"))); break;
                case "style":
                    // The gallery of Excel takes the filling away and changes the style.
                    about.Elements().Where(e => e.Name.LocalName is "solidFill" or "ln").Remove();
                    box.Elements().First(e => e.Name.LocalName == "style").Descendants().Where(e => e.Name.LocalName == "schemeClr" && e.Parent!.Name.LocalName == "fillRef").First().SetAttributeValue("val", "accent2");
                    break;
                case "vert": box.Descendants().First(e => e.Name.LocalName == "bodyPr").SetAttributeValue("vert", "vert270"); break;
                case "autofit": box.Descendants().First(e => e.Name.LocalName == "bodyPr").Add(new XElement(A + "normAutofit", new XAttribute("fontScale", 90000))); break;
                case "lineTail": line.Descendants().First(e => e.Name.LocalName == "ln").Add(new XElement(A + "tailEnd", new XAttribute("type", "triangle"))); break;
                case "lineKind": line.Descendants().First(e => e.Name.LocalName == "prstGeom").ReplaceWith(new XElement(A + "prstGeom", new XAttribute("prst", "straightConnector1"), new XElement(A + "avLst"))); break;
                case "name": box.Descendants().First(e => e.Name.LocalName == "cNvPr").SetAttributeValue("title", "cím"); break;
            }
        });
        string Look()
        {
            var g = Xml(c.S, one());
            var parts = ShapePicture.Of(c.S, Drawing.Of(c.S)).Values.Single().In(new ShapeBox(0, 0, 100, 100)).ToList();
            var box = parts.First(p => p.Part.Name == "MatrixItem:1").Part;
            var line = parts.First(p => p.Part.IsLine).Part;
            return $"{box.Preset} {box.Fill} {box.Line} {box.Text?.Turn} {line.Preset[..5]} {line.Line} " + (string?)g.Descendants().First(e => e.Name.LocalName == "cNvPr" && ((string?)e.Attribute("name"))!.StartsWith("MatrixItem:1", StringComparison.Ordinal)).Attribute("title")
                + g.Descendants().Count(e => e.Name.LocalName == "normAutofit");
        }
        var before = Look();
        c.Ed.PlaceDrawing(c.S, one(), Put(c.S, 100, 100, 502, 302), true);
        output.WriteLine(before);
        output.WriteLine(Look());
        Assert.Equal(before, Look());
    }

    // ---- strict files ----

    [Fact]
    public void InAStrictFileDrawingsGoWithTheRows()
    {
        var c = New();
        Shape(c, "rect", 100, 200);
        var y = Seen(c.S)[0].Shape.Seen.Y;
        Change(c.S, (root, package, part) =>
        {
            foreach (var e in root.DescendantsAndSelf())
            {
                e.Name = (e.Name.Namespace == X ? (XNamespace)"http://purl.oclc.org/ooxml/drawingml/spreadsheetDrawing" : e.Name.Namespace == A ? "http://purl.oclc.org/ooxml/drawingml/main" : e.Name.Namespace) + e.Name.LocalName;
                e.Attributes().Where(a => a.IsNamespaceDeclaration).Remove();
            }
        });
        Assert.Equal(y, Seen(c.S)[0].Shape.Seen.Y, 0);
        c.Ed.InsertRows(c.S, 0, 3);
        Assert.Equal(y + (60 * Dot), Seen(c.S)[0].Shape.Seen.Y, 0);
    }

    // ---- rows deleted under the upper edge ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AShapeKeepsItsSizeWhenItsFirstRowIsDeleted(bool group)
    {
        var c = New();
        Shape(c, "rect", 110, 113, 120, 70);
        if (group)
        {
            Shape(c, "rect", 310, 113, 120, 70);
            c.Ed.GroupShapes(c.S, Drawing.Of(c.S));
        }
        var before = Seen(c.S)[0].Shape.Seen;
        c.Ed.DeleteRows(c.S, 5, 1);
        var now = Seen(c.S)[0].Shape.Seen;
        output.WriteLine($"{before} {now}");
        Assert.Equal(before.Height / Dot, now.Height / Dot, 0);
        c.Ed.DeleteCols(c.S, 1, 1);
        now = Seen(c.S)[0].Shape.Seen;
        output.WriteLine($"{now}");
        Assert.Equal(before.Width / Dot, now.Width / Dot, 0);
    }

    // ---- texts ----

    public static TheoryData<string> Texts => new([
        "<b>&amp;</b> \"x\" ]]>", "a\tb", "\uD83D\uDE00 mosoly", "félbe \uD83D vágva", "nem \u0001 \uFFFE jó", "- ", "--", "- -", "-- mély", "' idéző", "'- kötőjel", "\u200F\u05D0\u05D1", "a\u2028b", "a\u000Bb", "\u3000", "'\u3000", "x\u00A0", "↵ x ↵", "a ↵ b", "MatrixItem:1",
        "- a\n-- b\n--- c\n---- d\n----- e\n------ f\n------- g\n-------- h\n--------- i", "\n\n\nx\n\n\n- y\n\n", "=1+1", "%s {0} {", "e\u0301kezet", "‑kemény kötőjel", "- 1\n- 2",
    ]);

    [Theory]
    [MemberData(nameof(Texts))]
    public void WhatIsTypedComesBack(string typed)
    {
        foreach (var kind in Enum.GetValues<DiagramKind>())
        {
            var c = New();
            var list = "Eleje\n" + typed + "\nVége";
            c.Ed.AddDiagram(c.S, new DiagramForm(kind), list, Put(c.S, 100, 100, 500, 300));
            var first = c.Ed.DiagramOf(c.S, Drawing.Of(c.S)[0]);
            Assert.NotNull(first);
            var saved = XlsxWriter.Write(c.Book);
            PreservationTests.AssertValid(saved);
            var back = new Calc(XlsxReader.Read(saved, Hu));
            back.Ed.Layout = new PlainLayout();
            var again = back.Ed.DiagramOf(back.S, Drawing.Of(back.S)[0]);
            Assert.Equal(first, again);
            // Written into the panel and read again it is the same.
            Assert.Equal(first!.Value.List, DiagramText.Write(DiagramText.Read(first.Value.List)));
            // Sized, nothing of it changes.
            back.Ed.PlaceDrawing(back.S, Drawing.Of(back.S)[0], Put(back.S, 100, 100, 700, 400), true);
            Assert.Equal(first.Value.List, back.Ed.DiagramOf(back.S, Drawing.Of(back.S)[0])!.Value.List);
            if (kind == DiagramKind.List)
            {
                output.WriteLine(first.Value.List.Replace("\n", " / "));
            }
        }
    }

    // ---- Rows that grow and shrink by themselves ----

    /// <summary>Rows as high as the letters in them, as a window has them.</summary>
    private sealed class GrowingLayout : Matrix.Sheets.Macros.ILayout
    {
        private static double High(Sheet s, int row) => s.Cells.Props(row).Height is { } own ? own * 96 / 72 : s.Cells.Row(row) is null ? 20 : Math.Max(20, Enumerable.Range(0, 4).Max(c => s.Book.Styles[s.StyleAt(row, c)].FontSize) * 1.8);

        private static double Wide(int col) => 64;

        public double? BestWidth(Sheet sheet, int col) => null;

        public IReadOnlyList<double> HeightsOf(Sheet sheet, IReadOnlyList<int> rows) => [.. rows.Select(r => High(sheet, r) * Dot)];

        public DrawingPlace Place(Sheet sheet, DrawingPlace place) => CornerOf(sheet, place.From.Row, place.From.Col) is var (x, y) ? PlaceOf(sheet, (x + place.FromOffset.X, y + place.FromOffset.Y), place.Size) : place;

        public (double X, double Y) SizeOf(Sheet sheet, Drawing drawing) => BoxesOf(sheet, [drawing])[0] is var b ? (b.Width, b.Height) : default;

        public IReadOnlyList<ShapeBox> BoxesOf(Sheet sheet, IReadOnlyList<Drawing> drawings) => PlainLayout.BoxesOf(drawings, Wide, r => High(sheet, r));

        public (double X, double Y) CornerOf(Sheet sheet, int row, int col) => (col * 64 * Dot, Enumerable.Range(0, row).Sum(r => High(sheet, r)) * Dot);

        public IReadOnlyList<DrawingPlace> PlacesOf(Sheet sheet, IReadOnlyList<ShapeBox> boxes) => PlainLayout.PlacesOf(boxes, Wide, r => High(sheet, r));

        public DrawingPlace PlaceOf(Sheet sheet, (double X, double Y) corner, (double X, double Y) size) => PlacesOf(sheet, [new ShapeBox(corner.X, corner.Y, size.X, size.Y)])[0];
    }

    /// <summary>A row with large letters is made small again: a shape that is not sized with the cells keeps its height, wherever in the row it begins or ends.</summary>
    [Theory]
    [InlineData("begins in it", 170, 100)]
    [InlineData("ends in it", 20, 150)]
    [InlineData("lies in it", 130, 60)]
    [InlineData("over it", 20, 300)]
    public void AShapeKeepsItsHeightWhenARowShrinks(string what, double y, double height)
    {
        var layout = new GrowingLayout();
        var c = new Calc("hu-HU");
        c.Ed.Layout = layout;
        c["A5"] = "x";
        // The row lies from 80 to 209.6.
        c.Ed.SetStyle(c.S, [Calc.Range("A5")], new StyleChange { FontSize = 72 });
        c.Ed.AddShape(c.S, "rect", layout.PlaceOf(c.S, (300 * Dot, y * Dot), (100 * Dot, height * Dot)));
        double Height() => layout.BoxesOf(c.S, Drawing.Of(c.S))[0].Height / Dot;
        Assert.Equal(height, Height(), 0);
        c.Ed.SetStyle(c.S, [Calc.Range("A5")], new StyleChange { FontSize = 11 });
        output.WriteLine($"{what}: {height} became {Height()}");
        Assert.Equal(height, Height(), 0);
    }

    /// <summary>Two places are given larger letters at once.</summary>
    [Fact]
    public void AShapeKeepsItsHeightWhenSeveralRowsGrow()
    {
        var layout = new GrowingLayout();
        var c = new Calc("hu-HU");
        c.Ed.Layout = layout;
        c["A1"] = "x";
        c["A5"] = "x";
        c.Ed.AddShape(c.S, "rect", layout.PlaceOf(c.S, (300 * Dot, 60 * Dot), (100 * Dot, 100 * Dot)));
        double Height() => layout.BoxesOf(c.S, Drawing.Of(c.S))[0].Height / Dot;
        c.Ed.SetStyle(c.S, [Calc.Range("A1"), Calc.Range("A5")], new StyleChange { FontSize = 72 });
        Assert.Equal(100, Height(), 0);
    }

    // ---- Rows of different heights put in and taken out ----

    /// <summary>What moves with the cells and is not sized with them has the same size afterwards.</summary>
    [Fact]
    public void WhatOnlyMovesWithTheCellsKeepsItsSize()
    {
        var bad = new List<string>();
        foreach (var with in new[] { "oneCell", "absolute" })
        {
            foreach (var what in new[] { "insert", "delete", "insert cols", "delete cols", "cells down", "cells up" })
            {
                foreach (var at in new[] { 1, 4, 5, 6, 8 })
                {
                    var c = New();
                    for (var i = 0; i < 14; i++)
                    {
                        c.Ed.SetHeight(c.S, i, i, 12 + (i * 7 % 30));
                        c.Ed.SetWidth(c.S, i, i, 5 + (i * 5 % 9));
                    }
                    Shape(c, "rect", 210, 113, 170, 170);
                    Change(c.S, (root, _, _) => root.Elements().First().SetAttributeValue("editAs", with));
                    var before = Seen(c.S)[0].Shape.Seen;
                    var d = Drawing.Of(c.S)[0];
                    switch (what)
                    {
                        case "insert": c.Ed.InsertRows(c.S, at, 2); break;
                        case "delete": c.Ed.DeleteRows(c.S, at, 2); break;
                        case "insert cols": c.Ed.InsertCols(c.S, at, 2); break;
                        case "delete cols": c.Ed.DeleteCols(c.S, at, 2); break;
                        case "cells down": c.Ed.InsertCells(c.S, new Area(at, 0, at + 1, 14), true); break;
                        default: c.Ed.DeleteCells(c.S, new Area(at, 0, at + 1, 14), true); break;
                    }
                    var now = Seen(c.S)[0].Shape.Seen;
                    if (Math.Abs(before.Height - now.Height) > Dot || Math.Abs(before.Width - now.Width) > Dot || with == "absolute" && (Math.Abs(before.X - now.X) > Dot || Math.Abs(before.Y - now.Y) > Dot))
                    {
                        bad.Add($"{with} {what} at {at}: cells {d.From.Row},{d.From.Col}-{d.To!.Value.Row},{d.To.Value.Col}: {before.X / Dot:0} {before.Y / Dot:0} {before.Width / Dot:0} {before.Height / Dot:0} became {now.X / Dot:0} {now.Y / Dot:0} {now.Width / Dot:0} {now.Height / Dot:0}");
                    }
                }
            }
        }
        bad.ForEach(output.WriteLine);
        Assert.Empty(bad);
    }

    // ---- Two lines with the same number, one of which goes another way ----

    [Fact]
    public void ALineOfAnotherProgramWithTheNumberOfAnotherIsNotLaidAnew()
    {
        var c = New();
        int a = Shape(c, "rect", 100, 100), b = Shape(c, "rect", 500, 300), d = Shape(c, "rect", 500, 700), e = Shape(c, "rect", 100, 500);
        c.Ed.ConnectShapes(c.S, "straightConnector1", LineEnd.On(a, 3), LineEnd.On(b, 1));
        c.Ed.ConnectShapes(c.S, "bentConnector3", LineEnd.On(d, 0), LineEnd.On(e, 2));
        Change(c.S, (root, _, _) =>
        {
            foreach (var line in root.Descendants().Where(x => x.Name.LocalName == "cxnSp"))
            {
                line.Descendants().First(x => x.Name.LocalName == "cNvPr").ReplaceAttributes(new XAttribute("id", 9), new XAttribute("name", "Connector"));
            }
            // As the other program has drawn it: with a bend somewhere else.
            root.Descendants().Last(x => x.Name.LocalName == "avLst").ReplaceNodes(new XElement(A + "gd", new XAttribute("name", "adj1"), new XAttribute("fmla", "val 31000")));
        });
        List<string> Lines() => [.. Root(c.S).Elements().Where(x => x.Descendants().Any(y => y.Name.LocalName == "cxnSp")).Select(x => x.ToString())];
        var before = Lines();
        c.Ed.AddShape(c.S, "rect", Put(c.S, 900, 900, 50, 50));
        Assert.Equal(before, Lines());
    }

    // ---- Columns put in and taken out ----

    /// <summary>A column put in or taken out before everything: a picture, a chart, a diagram further on is as wide as before.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AColumnPutInBeforeADrawingDoesNotMakeItWider(bool insert)
    {
        var c = New();
        c.Ed.SetWidth(c.S, 3, 3, 30);
        c.Ed.AddDiagram(c.S, new DiagramForm(DiagramKind.List), "Alma\nKörte", Put(c.S, 200, 100, 400, 200));
        var before = new PlainLayout().BoxesOf(c.S, Drawing.Of(c.S))[0];
        if (insert)
        {
            c.Ed.InsertCols(c.S, 0, 1);
        }
        else
        {
            c.Ed.DeleteCols(c.S, 0, 1);
        }
        var now = new PlainLayout().BoxesOf(c.S, Drawing.Of(c.S))[0];
        output.WriteLine($"{before.Width / Dot} {now.Width / Dot}");
        Assert.Equal(before.Width / Dot, now.Width / Dot, 0);
    }

    /// <summary>"Do not move or size with cells".</summary>
    [Theory]
    [InlineData("hide")]
    [InlineData("higher")]
    [InlineData("wider")]
    [InlineData("rows")]
    [InlineData("cols")]
    public void WhatDoesNotMoveWithTheCellsStays(string what)
    {
        var c = New();
        c.Ed.SetHeight(c.S, 6, 6, 60);
        c.Ed.SetWidth(c.S, 4, 4, 25);
        Shape(c, "rect", 300, 200);
        Change(c.S, (root, _, _) => root.Elements().First().SetAttributeValue("editAs", "absolute"));
        var before = Where(c.S);
        switch (what)
        {
            case "hide": c.Ed.HideRows(c.S, 1, 2, true); break;
            case "higher": c.Ed.SetHeight(c.S, 1, 1, 60); break;
            case "wider": c.Ed.SetWidth(c.S, 1, 1, 30); break;
            case "rows": c.Ed.InsertRows(c.S, 1, 1); break;
            default: c.Ed.InsertCols(c.S, 1, 1); break;
        }
        Assert.Equal(before, Where(c.S));
    }

    /// <summary>Beyond the last drawing that is shown nothing new may be made.</summary>
    [Fact]
    public void WhatIsMadeIsSeen()
    {
        var c = New();
        Shape(c, "rect", 100, 100);
        Change(c.S, (root, _, _) =>
        {
            var one = root.Elements().First();
            for (var i = 0; i < 1999; i++)
            {
                var more = new XElement(one);
                more.Descendants().First(e => e.Name.LocalName == "cNvPr").ReplaceAttributes(new XAttribute("id", 100 + i), new XAttribute("name", "n" + i));
                root.Add(more);
            }
        });
        Assert.Equal(2000, Drawing.Of(c.S).Count);
        var at = -1;
        try
        {
            at = c.Ed.AddShape(c.S, "rect", Put(c.S, 500, 500, 50, 50));
        }
        catch (EditRefusedException e)
        {
            Assert.Equal("refused.drawingsMany", e.Key);
            return;
        }
        Assert.Contains(Drawing.Of(c.S), d => d.Index == at);
    }

    // ---- At the far end of the sheet ----

    [Theory]
    [InlineData("rect")]
    [InlineData("diagram")]
    [InlineData("icon")]
    public void AtTheEndOfTheSheetItHasItsSize(string what)
    {
        var c = New();
        var room = new PlainLayout();
        var (x, y) = room.CornerOf(c.S, 1_048_575, 16_383);
        var place = room.PlaceOf(c.S, (x + (6 * Dot), y + (6 * Dot)), (300 * Dot, 200 * Dot));
        _ = what switch { "rect" => c.Ed.AddShape(c.S, "rect", place, "szó"), "icon" => c.Ed.AddIcon(c.S, ShapeIcons.Groups[0].Names[0], place, "ikon"), _ => c.Ed.AddDiagram(c.S, new DiagramForm(DiagramKind.List), "Alma\nKörte", place) };
        var box = room.BoxesOf(c.S, Drawing.Of(c.S))[0];
        output.WriteLine($"{what}: {box.Width / Dot} {box.Height / Dot}");
        Assert.True(box.Width / Dot > 290 && box.Height / Dot > 150, $"{box.Width / Dot} {box.Height / Dot}");
    }

    /// <summary>Moved to the edge and back again a shape is as large as before.</summary>
    [Fact]
    public void AShapeMovedToTheEdgeAndBackKeepsItsSize()
    {
        var c = New();
        var room = new PlainLayout();
        var x = room.CornerOf(c.S, 0, 16_383).X;
        c.Ed.AddShape(c.S, "rect", room.PlaceOf(c.S, (x - (300 * Dot), 100 * Dot), (200 * Dot, 100 * Dot)));
        for (var i = 0; i < 2; i++)
        {
            var box = room.BoxesOf(c.S, Drawing.Of(c.S))[0];
            c.Ed.PlaceDrawing(c.S, Drawing.Of(c.S)[0], room.PlaceOf(c.S, (box.X + ((i == 0 ? 250 : -250) * Dot), box.Y), (box.Width, box.Height)), false);
        }
        Assert.Equal(200, room.BoxesOf(c.S, Drawing.Of(c.S))[0].Width / Dot, 0);
    }

    // ---- The cell a shape shows ----

    private static string Link(Sheet s) => string.Join(' ', Root(s).Descendants().Attributes("textlink").Where(a => a.Value.Length > 0).Select(a => a.Value));

    private static Calc Shown(string link = "Munka1!$A$1")
    {
        var c = New();
        c["A1"] = "elso";
        c.Ed.AddSheet(1);
        c.Ed.SetInput(c.Book.Sheets[1], 0, 0, "masik");
        c.Ed.AddDiagram(c.S, new DiagramForm(DiagramKind.List), "Alma\nKörte", Put(c.S, 100, 100, 300, 200));
        Change(c.S, (root, _, _) => root.Descendants().First(e => e.Name.LocalName == "sp").SetAttributeValue("textlink", link));
        return c;
    }

    private static object? ValueOf(Sheet s) => ShapePicture.CellOf(s, Link(s)) is var (sheet, at) ? Calc.Text(sheet.ValueAt(at.Row, at.Col)) : "none";

    [Fact]
    public void AShapeGoesOnShowingItsCell()
    {
        var bad = new List<string>();
        void Try(string what, Action<Calc> act, Func<Calc, Sheet> on, string expected = "elso")
        {
            var c = Shown();
            act(c);
            var s = on(c);
            if (!Equals(ValueOf(s), expected))
            {
                bad.Add($"{what}: {Link(s)} = {ValueOf(s)}");
            }
        }
        Try("rows", c => c.Ed.InsertRows(c.S, 0, 1), c => c.S);
        Try("renamed", c => c.Ed.RenameSheet(c.S, "Más név"), c => c.S);
        Try("copied to the other sheet", c => c.Ed.PasteShape(c.Ed.CopyShape(c.S, Drawing.Of(c.S)[0]), c.Book.Sheets[1], Put(c.Book.Sheets[1], 10, 10, 300, 200)), c => c.Book.Sheets[1]);
        Try("rows, then copied to the other sheet", c =>
        {
            c.Ed.InsertRows(c.S, 0, 1);
            c.Ed.PasteShape(c.Ed.CopyShape(c.S, Drawing.Of(c.S)[0]), c.Book.Sheets[1], Put(c.Book.Sheets[1], 10, 10, 300, 200));
        }, c => c.Book.Sheets[1]);
        Try("rows, then cut to the other sheet", c =>
        {
            c.Ed.InsertRows(c.S, 0, 1);
            c.Ed.PasteShape(c.Ed.CopyShape(c.S, Drawing.Of(c.S)[0], true), c.Book.Sheets[1], Put(c.Book.Sheets[1], 10, 10, 300, 200));
        }, c => c.Book.Sheets[1]);
        bad.ForEach(output.WriteLine);
        Assert.Empty(bad);
    }

    // ---- Put together while some rows are hidden ----

    /// <summary>Half of a shape lies in hidden rows, by a filter for example: it gets its height back when they are shown, also when it was put into a group meanwhile.</summary>
    [Fact]
    public void HalfHiddenAShapeGetsItsHeightBack()
    {
        var c = New();
        Shape(c, "rect", 100, 100, 100, 200);
        Shape(c, "rect", 300, 500, 100, 100);
        Change(c.S, (root, _, _) => root.Elements().ToList().ForEach(a => a.SetAttributeValue("editAs", "twoCell")));
        var before = Where(c.S);
        c.Ed.HideRows(c.S, 6, 12, true);
        var hidden = Where(c.S);
        try
        {
            c.Ed.GroupShapes(c.S, Drawing.Of(c.S));
        }
        catch (EditRefusedException)
        {
            return;
        }
        Assert.Equal(hidden, Where(c.S));
        c.Ed.HideRows(c.S, 6, 12, false);
        c.Ed.UngroupShape(c.S, Drawing.Of(c.S).Single());
        Assert.Equal(before, Where(c.S));
    }

    // ---- A sheet full of what only Excel makes ----

    private static readonly XNamespace X14 = "http://schemas.microsoft.com/office/excel/2010/spreadsheetDrawing";
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly XNamespace M = "http://schemas.openxmlformats.org/officeDocument/2006/math";

    private static XElement Corner(string name, int col, int row, long x = 0, long y = 0) => new(X + name, new XElement(X + "col", col), new XElement(X + "colOff", x), new XElement(X + "row", row), new XElement(X + "rowOff", y));

    private static XElement Sp(int id, string name, long x = 0, long y = 0, long cx = 600_000, long cy = 300_000) => new(X + "sp", new XAttribute("macro", ""), new XAttribute("textlink", ""), new XElement(X + "nvSpPr", new XElement(X + "cNvPr", new XAttribute("id", id), new XAttribute("name", name)), new XElement(X + "cNvSpPr")),
        new XElement(X + "spPr", new XElement(A + "xfrm", new XElement(A + "off", new XAttribute("x", x), new XAttribute("y", y)), new XElement(A + "ext", new XAttribute("cx", cx), new XAttribute("cy", cy))), new XElement(A + "prstGeom", new XAttribute("prst", "rect"), new XElement(A + "avLst"))),
        new XElement(X + "txBody", new XElement(A + "bodyPr"), new XElement(A + "lstStyle"), new XElement(A + "p", new XElement(A + "r", new XElement(A + "rPr", new XAttribute("lang", "hu-HU")), new XElement(A + "t", name)))));

    /// <summary>Ink, an equation, a group with a chart, a line without its shape, numbers given twice, the three kinds of anchors.</summary>
    private static Calc Full()
    {
        var c = New();
        for (var i = 0; i < 20; i++)
        {
            c.Ed.SetInput(c.S, i, 0, (i + 1).ToString());
        }
        Shape(c, "rect", 100, 100);
        Change(c.S, (root, package, part) =>
        {
            package.Set("xl/ink/ink1.xml", XElement.Parse("<ink xmlns='http://www.w3.org/2003/InkML'><trace>1 1, 2 2</trace></ink>"), "application/inkml+xml");
            var ink = package.AddRel(part, "http://schemas.openxmlformats.org/officeDocument/2006/relationships/customXml", "xl/ink/ink1.xml");
            root.Add(new XComment(" from Excel "));
            root.Add(new XElement(Mc + "AlternateContent", new XAttribute(XNamespace.Xmlns + "mc", Mc), new XElement(Mc + "Choice", new XAttribute(XNamespace.Xmlns + "xdr14", X14), new XAttribute("Requires", "xdr14"),
                new XElement(X + "twoCellAnchor", new XAttribute("editAs", "oneCell"), Corner("from", 8, 2), Corner("to", 10, 6), new XElement(X + "contentPart", new XAttribute(XNamespace.Xmlns + "r", R), new XAttribute(R + "id", ink),
                    new XElement(X14 + "nvContentPartPr", new XElement(X14 + "cNvPr", new XAttribute("id", 20), new XAttribute("name", "Toll 1")), new XElement(X14 + "cNvContentPartPr")), new XElement(X14 + "nvPr"),
                    new XElement(X14 + "xfrm", new XElement(A + "off", new XAttribute("x", 0), new XAttribute("y", 0)), new XElement(A + "ext", new XAttribute("cx", 10), new XAttribute("cy", 10)))), new XElement(X + "clientData"))),
                new XElement(Mc + "Fallback", new XElement(X + "twoCellAnchor", new XAttribute("editAs", "oneCell"), Corner("from", 8, 2), Corner("to", 10, 6), Sp(20, "Toll 1"), new XElement(X + "clientData")))));
            var math = Sp(21, "egyenlet");
            math.Descendants().First(e => e.Name.LocalName == "p").ReplaceNodes(new XElement(A14 + "m", new XElement(M + "oMathPara", new XElement(M + "oMath", new XElement(M + "r", new XElement(M + "t", "x+1"))))));
            root.Add(new XElement(X + "twoCellAnchor", Corner("from", 1, 20), Corner("to", 3, 24), new XElement(Mc + "AlternateContent", new XAttribute(XNamespace.Xmlns + "mc", Mc), new XElement(Mc + "Choice", new XAttribute(XNamespace.Xmlns + "a14", A14), new XAttribute("Requires", "a14"), math),
                new XElement(Mc + "Fallback", Sp(21, "egyenlet"))), new XElement(X + "clientData")));
            root.Add(new XElement(X + "oneCellAnchor", Corner("from", 5, 20, 1000, 1000), new XElement(X + "ext", new XAttribute("cx", 700_000), new XAttribute("cy", 300_000)), Sp(22, "egy sarok"), new XElement(X + "clientData")));
            root.Add(new XElement(X + "absoluteAnchor", new XElement(X + "pos", new XAttribute("x", 5_000_000), new XAttribute("y", 6_000_000)), new XElement(X + "ext", new XAttribute("cx", 700_000), new XAttribute("cy", 300_000)), Sp(23, "álló"), new XElement(X + "clientData")));
            var line = ShapeEdit.Make(X, "straightConnector1", 24, "vonal vég nélkül", new ShapePose(0, false, false, (0, 0), (500_000, 100_000)), "", "hu-HU");
            ShapeEdit.SetTies(line, new ShapeTie(99, 1), new ShapeTie(22, 0));
            root.Add(new XElement(X + "twoCellAnchor", Corner("from", 1, 30), Corner("to", 4, 33), line, new XElement(X + "clientData", new XAttribute("fLocksWithSheet", 0))));
            root.Add(new XElement(X + "twoCellAnchor", Corner("from", 6, 30), Corner("to", 9, 33), Sp(22, "kétszer adott szám"), new XElement(X + "clientData")));
            root.Add(new XElement(X + "twoCellAnchor", Corner("from", 1, 40), Corner("to", 9, 60), new XElement(X + "grpSp", new XElement(X + "nvGrpSpPr", new XElement(X + "cNvPr", new XAttribute("id", 30), new XAttribute("name", "külső")), new XElement(X + "cNvGrpSpPr")),
                new XElement(X + "grpSpPr", new XElement(A + "xfrm", new XElement(A + "off", new XAttribute("x", 0), new XAttribute("y", 0)), new XElement(A + "ext", new XAttribute("cx", 4_000_000), new XAttribute("cy", 3_000_000)), new XElement(A + "chOff", new XAttribute("x", 0), new XAttribute("y", 0)), new XElement(A + "chExt", new XAttribute("cx", 4_000_000), new XAttribute("cy", 3_000_000)))),
                Sp(31, "benne"), new XElement(X + "grpSp", new XElement(X + "nvGrpSpPr", new XElement(X + "cNvPr", new XAttribute("id", 32), new XAttribute("name", "belső")), new XElement(X + "cNvGrpSpPr")),
                    new XElement(X + "grpSpPr", new XElement(A + "xfrm", new XElement(A + "off", new XAttribute("x", 1_000_000), new XAttribute("y", 1_000_000)), new XElement(A + "ext", new XAttribute("cx", 2_000_000), new XAttribute("cy", 1_000_000)), new XElement(A + "chOff", new XAttribute("x", 1_000_000), new XAttribute("y", 1_000_000)), new XElement(A + "chExt", new XAttribute("cx", 2_000_000), new XAttribute("cy", 1_000_000)))),
                    Sp(33, "legbelül", 1_000_000, 1_000_000), Sp(34, "legbelül 2", 2_000_000, 1_500_000))), new XElement(X + "clientData")));
        });
        return c;
    }

    private static List<string> Others(Sheet s, Func<XElement, bool> but) => [.. Root(s).Nodes().Where(n => n is not XElement e || !but(e)).Select(n => n.ToString(SaveOptions.DisableFormatting))];

    private static bool Has(XElement e, string name) => e.Descendants().Attributes("name").Any(a => a.Value == name);

    [Fact]
    public void WhatExcelHasMadeStaysWhole()
    {
        var bytes = XlsxWriter.Write(Full().Book);
        PreservationTests.AssertValid(bytes, "", "/xl/drawings");
        Calc Open() => new Calc(XlsxReader.Read(bytes, Hu)) { Ed = { Layout = new PlainLayout() } };
        var c = Open();
        Assert.Equal(Bytes(c.S), Bytes(XlsxReader.Read(XlsxWriter.Write(c.Book), Hu).Sheets[0]));
        // Something else on the sheet: byte for byte.
        var before = Bytes(c.S);
        c["B2"] = "új";
        c.Ed.SetStyle(c.S, [Calc.Range("A1:C9")], new StyleChange { FontSize = 20 });
        c.Ed.SetInput(c.S, 200, 3, "=SUM(A1:A9)");
        Assert.Equal(before, Bytes(XlsxReader.Read(XlsxWriter.Write(c.Book), Hu).Sheets[0]));
        // Each thing that can be moved, sized, coloured, ordered, deleted: the others stay as they are.
        foreach (var d in Drawing.Of(c.S))
        {
            foreach (var what in new[] { "move", "size", "dress", "describe", "delete", "turn", "text", "copy" })
            {
                c = Open();
                var all = Others(c.S, e => Has(e, d.Name));
                var box = new PlainLayout().BoxesOf(c.S, [d])[0];
                var place = new PlainLayout().PlaceOf(c.S, (box.X + 100_000, box.Y + 100_000), (box.Width, box.Height));
                try
                {
                    switch (what)
                    {
                        case "move": c.Ed.PlaceDrawing(c.S, d, place, false); break;
                        case "size": c.Ed.PlaceDrawing(c.S, d, place with { Size = (900_000, 900_000) }, true); break;
                        case "dress": c.Ed.DressShape(c.S, d, new ShapeDress { Fill = 0xFF0000, Bold = true }); break;
                        case "describe": c.Ed.DescribeDrawing(c.S, d, "leírás"); break;
                        case "turn": c.Ed.TurnDrawing(c.S, d, 30, true, false, place); break;
                        case "text": c.Ed.SetShapeText(c.S, d, "más"); break;
                        case "copy": c.Ed.PasteShape(c.Ed.CopyShape(c.S, d), c.S, place); break;
                        default: c.Ed.DeleteDrawing(c.S, d); break;
                    }
                }
                catch (EditRefusedException e)
                {
                    Tell($"{d.Name} {what}: {e.Key}");
                }
                var now = Others(c.S, e => Has(e, d.Name));
                // A line that is tied to it may follow.
                static List<string> But(List<string> x) => [.. x.Where(t => !t.Contains("vonal vég nélkül", StringComparison.Ordinal))];
                if (what != "copy")
                {
                    Assert.True(But(all).SequenceEqual(But(now)), $"{d.Name} {what}\n{string.Join("\n", But(all).Except(But(now)))}\nnow\n{string.Join("\n", But(now).Except(But(all)))}");
                }
                var written = XlsxWriter.Write(c.Book);
                XlsxWriter.Verify(c.Book, written);
                Assert.True(OoxmlPackage.Read(written).Has("xl/ink/ink1.xml") || d.Name == "Toll 1");
                foreach (var choice in Root(c.S).Descendants().Where(e => e.Name.LocalName == "Choice"))
                {
                    Assert.NotNull(choice.GetNamespaceOfPrefix((string)choice.Attribute("Requires")!));
                }
            }
        }
    }

    /// <summary>What only newer programs know stands in "AlternateContent", with something else beside it for the others; copied out of it, it would stand there bare.</summary>
    [Fact]
    public void AnEquationIsNotCopiedWithoutItsFrame()
    {
        var c = Full();
        var refused = Assert.Throws<EditRefusedException>(() => c.Ed.CopyShape(c.S, Drawing.Of(c.S).Single(d => d.Name == "egyenlet")));
        Assert.Equal("refused.shapeHolds", refused.Key);
        Assert.DoesNotContain(Root(c.S).Descendants().Where(e => e.Name.Namespace == A14), e => !e.Ancestors().Any(x => x.Name.LocalName == "AlternateContent"));
    }

    [Fact]
    public void RowsAreMovedUnderWhatExcelHasMade()
    {
        var c = Full();
        Change(c.S, (root, _, _) => root.Descendants().Where(e => e.Name.LocalName is "stCxn" or "endCxn").Remove());
        var before = Root(c.S).Descendants().Where(e => e.Name.LocalName is "from" or "to").Select(e => (int)e.Element(X + "row")!).ToList();
        c.Ed.InsertRows(c.S, 0, 2);
        Assert.Equal(before.Select(r => r + 2), Root(c.S).Descendants().Where(e => e.Name.LocalName is "from" or "to").Select(e => (int)e.Element(X + "row")!));
        c.Ed.DeleteRows(c.S, 0, 2);
        Assert.Equal(before, Root(c.S).Descendants().Where(e => e.Name.LocalName is "from" or "to").Select(e => (int)e.Element(X + "row")!));
    }

    // ---- Many at once ----

    /// <summary>A recording that puts many things into a group reads the sheet once, not once for each.</summary>
    [Fact]
    public void ManyPutTogetherSoon()
    {
        var c = New();
        Shape(c, "straightConnector1", 100, 100, 100, 0);
        Change(c.S, (root, _, _) =>
        {
            var one = root.Elements().First();
            for (var i = 0; i < 399; i++)
            {
                var more = new XElement(one);
                more.Descendants().First(e => e.Name.LocalName == "cNvPr").ReplaceAttributes(new XAttribute("id", 100 + i), new XAttribute("name", "n" + i));
                root.Add(more);
            }
        });
        var watch = Stopwatch.StartNew();
        Matrix.Sheets.Macros.Recording recording;
        using (var recorder = new Matrix.Sheets.Macros.Recorder(c.Ed, c.S, default))
        {
            c.Ed.GroupShapes(c.S, Drawing.Of(c.S));
            recording = recorder.ToRecording("Próba", Matrix.Sheets.Macros.PlayWhere.SamePlace)!;
        }
        Tell($"400 flat lines put together: {watch.ElapsedMilliseconds} ms");
        var first = watch.ElapsedMilliseconds;
        c.Book.History.Undo();
        watch.Restart();
        new Matrix.Sheets.Macros.Player(c.Ed, recording, c.S, default, new PlainLayout()).PlayAll();
        Tell($"played: {watch.ElapsedMilliseconds} ms");
        watch.Restart();
        c.Ed.UngroupShape(c.S, Drawing.Of(c.S)[0]);
        Tell($"ungrouped: {watch.ElapsedMilliseconds} ms");
        Assert.True(first < 25 * watch.ElapsedMilliseconds, $"{first} ms to put together, {watch.ElapsedMilliseconds} to take apart");
    }

    /// <summary>In Excel somebody writes "2 days" on an arrow between two steps. Sized here, or with one more step, the words are still there; or the program says it cannot do it.</summary>
    [Theory]
    [InlineData(DiagramKind.Process, true)]
    [InlineData(DiagramKind.Process, false)]
    [InlineData(DiagramKind.Cycle, false)]
    [InlineData(DiagramKind.Pyramid, false)]
    public void WordsOnAnArrowStay(DiagramKind kind, bool sized)
    {
        var c = New();
        c.Ed.AddDiagram(c.S, new DiagramForm(kind), "Megrendelés\nSzállítás\nFizetés", Put(c.S, 100, 100, 600, 300));
        Change(c.S, (root, _, _) => root.Descendants().First(e => e.Name.LocalName == "sp" && ShapePicture.AboutOf(e).Name == "MatrixStep:1").Descendants().First(e => e.Name.LocalName == "p")
            .ReplaceWith(new XElement(A + "p", new XElement(A + "r", new XElement(A + "rPr", new XAttribute("lang", "hu-HU")), new XElement(A + "t", "2 nap")))));
        bool IsThere() => Root(c.S).Descendants().Any(e => e.Name.LocalName == "t" && e.Value == "2 nap");
        Assert.True(IsThere());
        try
        {
            if (sized)
            {
                c.Ed.PlaceDrawing(c.S, Drawing.Of(c.S)[0], Put(c.S, 100, 100, 700, 400), true);
            }
            else
            {
                c.Ed.ChangeDiagram(c.S, Drawing.Of(c.S)[0], null, "Megrendelés\nSzállítás\nFizetés\nKöszönet");
            }
        }
        catch (EditRefusedException e)
        {
            Assert.Equal("refused.diagramOther", e.Key);
        }
        Assert.True(IsThere());
    }

    /// <summary>One line with too many letters: the answer has to be about letters.</summary>
    [Fact]
    public void WhatIsTooLongIsSaidRightly()
    {
        var c = New();
        var e = Assert.Throws<EditRefusedException>(() => c.Ed.AddDiagram(c.S, new DiagramForm(DiagramKind.List), new string('a', 21_000), Put(c.S, 100, 100, 600, 300)));
        // One line: that there may be 120 of them is no answer.
        Assert.NotEqual("refused.diagramLong", e.Key);
    }
}
