// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Xml.Linq;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Matrix.Sheets.Shapes;
using Matrix.Sheets.Vba.Run;
using Xunit;
using static Matrix.Tests.TiedLineTests;

namespace Matrix.Tests;

/// <summary>Drawings where one does not look first: at the edges of the sheet, in rows nobody sees, changed by another program, in recordings, in files that mean no good.</summary>
public class DrawingCornerTests
{
    private const double Dot = 9525;

    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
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

    private static string? Refused(Action act) => Assert.Throws<EditRefusedException>(act).Key;

    // ---- Groups ----

    /// <summary>A group of lines that lie on one height has no height itself; it goes where it is moved all the same.</summary>
    [Theory]
    [InlineData(100, 0, 200, 0)]
    [InlineData(0, 100, 0, 200)]
    public void AFlatGroupIsMoved(double width, double height, double right, double down)
    {
        var c = New();
        Shape(c, "straightConnector1", 100, 200, width, height);
        Shape(c, "straightConnector1", 100 + right, 200 + down, width, height);
        var before = Where(c.S);
        c.Ed.GroupShapes(c.S, Drawing.Of(c.S));
        Assert.Equal(before, Where(c.S));
        c.Ed.PlaceDrawing(c.S, Drawing.Of(c.S).Single(), Put(c.S, 500, 400, right + width, down + height), false);
        var moved = $"500 400 {width} {height} | {500 + right} {400 + down} {width} {height}";
        Assert.Equal(moved, Where(c.S));
        Assert.Equal(moved, Where(XlsxReader.Read(XlsxWriter.Write(c.Book), Hu).Sheets[0]));
        c.Ed.UngroupShape(c.S, Drawing.Of(c.S).Single());
        Assert.Equal(moved, Where(c.S));
    }

    /// <summary>Ink in a group within the group: nobody here can read it, so the group stays whole.</summary>
    [Fact]
    public void WhatNobodyCanReadKeepsTheGroupTogether()
    {
        var c = New();
        Shape(c, "rect", 100, 100);
        Shape(c, "rect", 300, 100);
        Shape(c, "rect", 500, 100);
        c.Ed.GroupShapes(c.S, [.. Drawing.Of(c.S).Take(2)]);
        c.Ed.GroupShapes(c.S, Drawing.Of(c.S));
        Change(c.S, (root, package, part) =>
        {
            XNamespace mc = "http://schemas.openxmlformats.org/markup-compatibility/2006", x14 = "http://schemas.microsoft.com/office/spreadsheetml/2010/spreadsheetDrawing";
            package.Set("xl/ink/ink1.xml", new XElement("ink"), "application/inkml+xml");
            var id = package.AddRel(part, "http://schemas.openxmlformats.org/officeDocument/2006/relationships/customXml", "xl/ink/ink1.xml");
            foreach (var sp in root.Descendants().Last(e => e.Name.LocalName == "grpSp").Elements().Where(e => e.Name.LocalName == "sp").ToList())
            {
                sp.ReplaceWith(new XElement(mc + "AlternateContent", new XElement(mc + "Choice", new XAttribute(XNamespace.Xmlns + "xdr14", x14), new XAttribute("Requires", "xdr14"), new XElement(root.Name.Namespace + "contentPart", new XAttribute(R + "id", id))), new XElement(mc + "Fallback", new XElement(sp))));
            }
        });
        Assert.Equal("refused.ungroup.not.holds", Refused(() => c.Ed.UngroupShape(c.S, Drawing.Of(c.S).Single())));
        Assert.True(c.Book.Package!.Has("xl/ink/ink1.xml"));
    }

    [Fact]
    public void AtTheEdgesOfTheSheet()
    {
        // A line along the very edge lies on the sheet as anything else.
        foreach (var (x, y, width, height) in new[] { (0, 100, 0, 200), (3, 100, 0, 200), (100, 0, 200, 0), (100, 3, 200, 0) })
        {
            var c = New();
            Shape(c, "straightConnector1", x, y, width, height);
            Shape(c, "rect", 200, 200);
            var before = Where(c.S);
            c.Ed.GroupShapes(c.S, Drawing.Of(c.S));
            c.Ed.UngroupShape(c.S, Drawing.Of(c.S).Single());
            Assert.Equal(before, Where(c.S));
        }
        // Beyond the left edge, or the upper one, each by itself: nobody could get hold of it any more. With a part of it on the sheet it can stay outside.
        foreach (var (x, y) in new[] { (true, false), (false, true) })
        {
            foreach (var (by, why) in new[] { (-70, "ungroup.not.edge"), (-40, null) })
            {
                var c = New();
                Shape(c, "rect", 100, 100, 60, 60);
                Shape(c, "rect", 300, 300, 60, 60);
                c.Ed.GroupShapes(c.S, Drawing.Of(c.S));
                Change(c.S, (root, _, _) => root.Descendants().Where(e => e.Name.LocalName == "sp").First().Descendants().First(e => e.Name.LocalName == "off").SetAttributeValue(x ? "x" : "y", (long)(by * Dot)));
                Assert.Equal(why, c.Ed.WhyNotUngrouped(c.S, Drawing.Of(c.S).Single()));
                Assert.Equal(y, !x);
            }
        }
        // Turned at the far end of the sheet a part would look out where there is nothing any more, and be cut off.
        var far = New();
        var right = (PlainLayout.Only.CornerOf(far.S, 0, 16383).X / Dot) + 64;
        Shape(far, "rect", right - 260, 300, 60, 40);
        Shape(far, "ellipse", right - 200, 1100, 60, 40);
        far.Ed.GroupShapes(far.S, Drawing.Of(far.S));
        var box = PlainLayout.Only.BoxesOf(far.S, Drawing.Of(far.S))[0];
        far.Ed.TurnDrawing(far.S, Drawing.Of(far.S)[0], 40, false, false, PlainLayout.Only.PlaceOf(far.S, (box.X, box.Y), (box.Width, box.Height)));
        Assert.Equal("refused.ungroup.not.edge", Refused(() => far.Ed.UngroupShape(far.S, Drawing.Of(far.S)[0])));
    }

    [Fact]
    public void MorePartsThanASheetCanHoldStayTogether()
    {
        var c = New();
        Shape(c, "rect", 100, 100);
        Shape(c, "rect", 300, 100);
        c.Ed.GroupShapes(c.S, Drawing.Of(c.S));
        Change(c.S, (root, _, _) =>
        {
            var g = root.Descendants().First(e => e.Name.LocalName == "grpSp");
            var sp = g.Elements().First(e => e.Name.LocalName == "sp");
            for (var i = 0; i < 2100; i++)
            {
                var more = new XElement(sp);
                more.Descendants().First(e => e.Name.LocalName == "cNvPr").ReplaceAttributes(new XAttribute("id", 100 + i), new XAttribute("name", "n" + i));
                g.Add(more);
            }
        });
        Assert.Equal("refused.ungroup.not.many", Refused(() => c.Ed.UngroupShape(c.S, Drawing.Of(c.S).Single())));
    }

    /// <summary>Groups within groups end before the file could not be read again.</summary>
    [Fact]
    public void GroupsWithinGroupsEndSomewhere()
    {
        var c = New();
        Shape(c, "rect", 100, 100);
        string? why = null;
        for (var i = 0; i < 60 && why is null; i++)
        {
            Shape(c, "rect", 100, 100);
            why = c.Ed.WhyNotGrouped(c.S, Drawing.Of(c.S)[0]) ?? c.Ed.WhyNotGrouped(c.S, Drawing.Of(c.S)[1]);
            if (why is null)
            {
                c.Ed.GroupShapes(c.S, Drawing.Of(c.S));
            }
        }
        Assert.Equal("group.not.deep", why);
        Assert.Equal("refused.group.not.deep", Refused(() => c.Ed.GroupShapes(c.S, Drawing.Of(c.S))));
        PreservationTests.AssertValid(XlsxWriter.Write(c.Book));
        Assert.Equal(2, Drawing.Of(XlsxReader.Read(XlsxWriter.Write(c.Book), Hu).Sheets[0]).Count);
    }

    /// <summary>What did not go along with the cells as a group does not do so afterwards either.</summary>
    [Fact]
    public void WhatStoodStillGoesOnStandingStill()
    {
        var c = New();
        Shape(c, "rect", 100, 100, 100, 100);
        Shape(c, "rect", 300, 100, 100, 100);
        c.Ed.GroupShapes(c.S, Drawing.Of(c.S));
        Change(c.S, (root, _, _) =>
        {
            var n = root.Name.Namespace;
            var a = root.Elements().Single();
            a.ReplaceWith(new XElement(n + "absoluteAnchor", new XElement(n + "pos", new XAttribute("x", (long)(100 * Dot)), new XAttribute("y", (long)(100 * Dot))), new XElement(n + "ext", new XAttribute("cx", (long)(300 * Dot)), new XAttribute("cy", (long)(100 * Dot))), a.Elements().Where(e => e.Name.LocalName is "grpSp" or "clientData")));
        });
        var before = Where(c.S);
        c.Ed.InsertRows(c.S, 0, 3);
        Assert.Equal(before, Where(c.S));
        c.Ed.UngroupShape(c.S, Drawing.Of(c.S).Single());
        Assert.Equal(before, Where(c.S));
        c.Ed.InsertRows(c.S, 0, 3);
        Assert.Equal(before, Where(c.S));
    }

    /// <summary>Pressed flat by hidden rows a shape would stay flat in a group for ever.</summary>
    [Fact]
    public void UnderHiddenRowsNothingIsPutTogether()
    {
        var c = New();
        Shape(c, "rect", 100, 100, 100, 100);
        Shape(c, "rect", 300, 400, 100, 100);
        Change(c.S, (root, _, _) => root.Elements().ToList().ForEach(a => a.SetAttributeValue("editAs", "twoCell")));
        var before = Where(c.S);
        c.Ed.HideRows(c.S, 4, 12, true);
        Assert.Equal("refused.group.not.hidden", Refused(() => c.Ed.GroupShapes(c.S, Drawing.Of(c.S))));
        c.Ed.HideRows(c.S, 4, 12, false);
        c.Ed.GroupShapes(c.S, Drawing.Of(c.S));
        c.Ed.UngroupShape(c.S, Drawing.Of(c.S).Single());
        Assert.Equal(before, Where(c.S));
    }

    /// <summary>An outline that does not say what it is measured in is as large after grouping, stretching and taking apart as it is seen.</summary>
    [Fact]
    public void AnOutlineWithoutAMeasureKeepsItsSize()
    {
        var c = New();
        Shape(c, "rect", 100, 100, 100, 100);
        Shape(c, "rect", 300, 100, 100, 100);
        Change(c.S, (root, _, _) =>
        {
            var side = (long)(100 * Dot);
            XElement Pt(long x, long y) => new(A + "pt", new XAttribute("x", x), new XAttribute("y", y));
            root.Descendants().First(e => e.Name.LocalName == "prstGeom").ReplaceWith(new XElement(A + "custGeom", new XElement(A + "avLst"), new XElement(A + "gdLst"), new XElement(A + "ahLst"), new XElement(A + "cxnLst"), new XElement(A + "rect", new XAttribute("l", 0), new XAttribute("t", 0), new XAttribute("r", 0), new XAttribute("b", 0)),
                new XElement(A + "pathLst", new XElement(A + "path", new XElement(A + "moveTo", Pt(0, 0)), new XElement(A + "lnTo", Pt(side, 0)), new XElement(A + "lnTo", Pt(side, side)), new XElement(A + "close")))));
        });
        double Reach()
        {
            var all = Drawing.Of(c.S);
            var looks = ShapePicture.Of(c.S, all);
            var p = all.Zip(new PlainLayout().BoxesOf(c.S, all)).SelectMany(x => looks[x.First.Index].SeenIn(x.Second)).Single(x => x.Part.Custom is not null);
            return p.Part.FormIn(p.Box.Width, p.Box.Height)!.Ways.SelectMany(w => w.Strokes).Max(s => s.End.X) / p.Box.Width;
        }
        Assert.Equal(1, Reach(), 2);
        c.Ed.GroupShapes(c.S, Drawing.Of(c.S));
        Assert.Equal(1, Reach(), 2);
        c.Ed.PlaceDrawing(c.S, Drawing.Of(c.S).Single(), Put(c.S, 100, 100, 600, 200), true);
        Assert.Equal(1, Reach(), 2);
        c.Ed.UngroupShape(c.S, Drawing.Of(c.S).Single());
        Assert.Equal(1, Reach(), 2);
        c.Ed.PlaceDrawing(c.S, Drawing.Of(c.S)[0], Put(c.S, 100, 100, 60, 60), true);
        Assert.Equal(1, Reach(), 2);
    }

    /// <summary>What a short name stands for goes along with who uses it.</summary>
    [Fact]
    public void ShortNamesGoAlong()
    {
        var c = New();
        Shape(c, "rect", 100, 100);
        Shape(c, "rect", 300, 100);
        Shape(c, "rect", 500, 100);
        c.Ed.GroupShapes(c.S, [.. Drawing.Of(c.S).Take(2)]);
        c.Ed.GroupShapes(c.S, Drawing.Of(c.S));
        XNamespace mc = "http://schemas.openxmlformats.org/markup-compatibility/2006", a14 = "http://schemas.microsoft.com/office/drawing/2010/main";
        Change(c.S, (root, _, _) =>
        {
            var outer = root.Descendants().First(e => e.Name.LocalName == "grpSp");
            outer.Add(new XAttribute(XNamespace.Xmlns + "a14", a14), new XAttribute(XNamespace.Xmlns + "mc", mc));
            var sp = outer.Descendants().First(e => e.Name.LocalName == "grpSp").Elements().First(e => e.Name.LocalName == "sp");
            sp.ReplaceWith(new XElement(mc + "AlternateContent", new XElement(mc + "Choice", new XAttribute("Requires", "a14"), new XElement(sp)), new XElement(mc + "Fallback", new XElement(sp))));
        });
        c.Ed.UngroupShape(c.S, Drawing.Of(c.S).Single());
        PreservationTests.AssertValid(XlsxWriter.Write(c.Book));
        c.Ed.GroupShapes(c.S, Drawing.Of(c.S));
        PreservationTests.AssertValid(XlsxWriter.Write(c.Book));
    }

    // ---- Lines ----

    /// <summary>Asked for the kind it has already, a line stays exactly as it is.</summary>
    [Theory]
    [InlineData("bentConnector3")]
    [InlineData("curvedConnector3")]
    public void TheSameKindAgainChangesNothing(string kind)
    {
        foreach (var (i, j, x, y) in new[] { (3, 3, 400, 300), (3, 1, 40, 300), (0, 0, 400, 300), (3, 2, 400, 300), (1, 3, 400, 300) })
        {
            var c = New();
            int a = Shape(c, "rect", 100, 100), b = Shape(c, "rect", x, y);
            c.Ed.ConnectShapes(c.S, kind, LineEnd.On(a, i), LineEnd.On(b, j));
            string Line() => Seen(c.S).Single(s => s.Name == "Vonal 3").Shape is var s ? $"{s.Part.Preset} {string.Join(' ', s.Part.Handles)} {s.Box} {s.Turn} {s.FlipX} {s.FlipY}" : "";
            var before = Line();
            c.Ed.SetShapeKind(c.S, Named(c.S, "Vonal 3"), kind);
            Assert.Equal((before, 2), (Line(), Tied(c.S)));
            VbaTry.Do(c, "ActiveSheet.Shapes(\"Vonal 3\").ConnectorFormat.Type = " + (kind[0] == 'b' ? 2 : 3));
            Assert.Equal(before, Line());
        }
    }

    /// <summary>Rows as high as the letters in them, as a window has them.</summary>
    private sealed class GrowingLayout : ILayout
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

    /// <summary>A row that grows with larger letters in it: a shape that is not sized with the cells keeps its height, one that is gets higher, and lines end where their shapes are.</summary>
    [Theory]
    [InlineData("oneCell", 100)]
    [InlineData("twoCell", 210)]
    public void ARowThatGrowsByItselfIsNoticed(string goes, int height)
    {
        var layout = new GrowingLayout();
        var c = new Calc("hu-HU");
        c.Ed.Layout = layout;
        int Lay(double x, double y) => c.Ed.AddShape(c.S, "rect", layout.PlaceOf(c.S, (x * Dot, y * Dot), (100 * Dot, 100 * Dot))) is var index ? Drawing.Of(c.S).Single(d => d.Index == index).Id : 0;
        int a = Lay(300, 60), b = Lay(700, 400);
        Change(c.S, (root, _, _) => root.Elements().ToList().ForEach(e => e.SetAttributeValue("editAs", goes)));
        c.Ed.ConnectShapes(c.S, "straightConnector1", LineEnd.On(a, 3), LineEnd.On(b, 1));
        void Check(double high)
        {
            var all = Drawing.Of(c.S);
            var seen = all.Zip(layout.BoxesOf(c.S, all)).Select(x => ShapePicture.Bare(Xml(c.S, x.First))!.SeenIn(x.Second).Single()).ToList();
            Assert.Equal(high, seen[0].Box.Height / Dot, 0);
            Assert.True(Math.Abs(seen[2].Ends.Begin.Y - seen[0].Sites[3].At.Y) < 2 * Dot && Math.Abs(seen[2].Ends.End.Y - seen[1].Sites[1].At.Y) < 2 * Dot, $"{seen[2].Ends} {seen[0].Sites[3].At} {seen[1].Sites[1].At}");
        }
        c["A5"] = "x";
        Check(100);
        c.Ed.SetStyle(c.S, [Calc.Range("A5")], new StyleChange { FontSize = 72 });
        Check(height);
        c.Book.History.Undo();
        Check(100);
        c.Book.History.Redo();
        Check(height);
    }

    // ---- Diagrams ----

    private static Calc Tree(out Func<Drawing> one)
    {
        var c = New();
        c.Ed.AddDiagram(c.S, new DiagramForm(DiagramKind.Tree), "Fent\n- egyik\n- másik", Put(c.S, 100, 100, 500, 300));
        one = () => Drawing.Of(c.S).First(d => Editor.IsDiagram(d));
        return c;
    }

    private static List<string> Looks(Sheet s) => [.. ShapePicture.Of(s, Drawing.Of(s)).Values.SelectMany(p => p.In(new ShapeBox(0, 0, 100, 100))).Select(p =>
        $"{p.Part.Name}: {p.Part.Fill} {p.Part.Line} {string.Join('/', p.Part.Text?.Paragraphs.SelectMany(x => x.Runs.Select(r => $"{x.Side} {r}")) ?? [])}").Order(StringComparer.Ordinal)];

    public static TheoryData<string> Changes => new(["fill", "line", "width", "clear", "bold", "side", "ink", "italic", "anchor", "dash"]);

    /// <summary>What somebody has changed about the looks of a diagram stays when it is only made larger, and new items look like the others.</summary>
    [Theory]
    [MemberData(nameof(Changes))]
    public void LooksStayWhenItIsSized(string what)
    {
        var c = Tree(out var one);
        c.Ed.DressShape(c.S, one(), what switch
        {
            "fill" => new ShapeDress { Fill = 0xFF0000 }, "line" => new ShapeDress { Line = 0xFF0000, Width = 4.5 }, "width" => new ShapeDress { Width = 4.5 }, "clear" => new ShapeDress { Clear = 0.5 },
            "bold" => new ShapeDress { Bold = true }, "side" => new ShapeDress { Side = TextSide.Right }, "ink" => new ShapeDress { TextColor = 0x00FF00 }, "italic" => new ShapeDress { Italic = true }, "anchor" => new ShapeDress { Anchor = VAlign.Top }, _ => new ShapeDress { Dash = "dash", Line = 0x123456 },
        });
        var before = Looks(c.S);
        c.Ed.PlaceDrawing(c.S, one(), Put(c.S, 100, 100, 501, 301), true);
        Assert.Equal(before, Looks(c.S));
        c.Ed.ChangeDiagram(c.S, one(), null, "Fent\n- egyik\n- másik\n- egy harmadik");
        var now = Looks(c.S);
        Assert.Equal(before.Count + 2, now.Count);
        string Bare(string s) => s[(s.IndexOf(": ", StringComparison.Ordinal) + 2)..].Replace("egy harmadik", "másik", StringComparison.Ordinal);
        Assert.Equal(Bare(now.Single(x => x.Contains(" másik ", StringComparison.Ordinal) || x.Contains("= másik,", StringComparison.Ordinal))), Bare(now.Single(x => x.Contains("egy harmadik", StringComparison.Ordinal))));
        PreservationTests.AssertValid(XlsxWriter.Write(c.Book));
    }

    /// <summary>What the program has made itself goes along with another form, as if it had been made that way.</summary>
    [Fact]
    public void WithoutChangesByHandItIsAsNew()
    {
        foreach (var kind in Enum.GetValues<DiagramKind>())
        {
            const string List = "Egy\n- alatta\nKettő\nHárom";
            var c = New();
            c.Ed.AddDiagram(c.S, new DiagramForm(DiagramKind.Tree), List, Put(c.S, 100, 100, 620, 340));
            c.Ed.ChangeDiagram(c.S, Drawing.Of(c.S)[0], new DiagramForm(kind, DiagramColors.Many), null);
            var size = new PlainLayout().BoxesOf(c.S, Drawing.Of(c.S))[0];
            var other = New();
            other.Ed.AddDiagram(other.S, new DiagramForm(kind, DiagramColors.Many), List, Put(other.S, 100, 100, size.Width / Dot, size.Height / Dot));
            Assert.Equal(Looks(other.S), Looks(c.S));
        }
    }

    /// <summary>One size for all letters, given in another program, is the size that is wanted from then on.</summary>
    [Fact]
    public void LettersOfAnotherSizeStay()
    {
        var c = Tree(out var one);
        c.Ed.DressShape(c.S, one(), new ShapeDress { TextSize = 16 });
        Assert.Equal(16, c.Ed.DiagramOf(c.S, one())!.Value.Form.Size);
        c.Ed.PlaceDrawing(c.S, one(), Put(c.S, 100, 100, 800, 600), true);
        Assert.Equal((16, "Fent\n- egyik\n- másik"), (c.Ed.DiagramOf(c.S, one())!.Value.Form.Size, c.Ed.DiagramOf(c.S, one())!.Value.List));
        Assert.All(ShapePicture.Of(c.S, Drawing.Of(c.S)).Values.SelectMany(p => p.In(new ShapeBox(0, 0, 9, 9))).Where(p => p.Part.Text is { Plain.Length: > 0 }), p => Assert.Equal(16, p.Part.Text!.Paragraphs[0].Runs[0].Size));
    }

    /// <summary>What Excel can put on a box: a colour of the theme, some words that look different, a link, a description, the content of a cell.</summary>
    [Fact]
    public void WhatExcelHasPutOnItStays()
    {
        var c = Tree(out var one);
        XElement Box() => Xml(c.S, one()).Elements().First(e => ShapePicture.AboutOf(e).Name == "MatrixItem:1.1");
        Change(c.S, (root, package, part) =>
        {
            var sp = root.Descendants().First(e => e.Name.LocalName == "sp" && ShapePicture.AboutOf(e).Name == "MatrixItem:1.1");
            var id = package.AddRel(part, "http://schemas.openxmlformats.org/officeDocument/2006/relationships/hyperlink", "https://pelda.hu/", true);
            var about = sp.Descendants().First(e => e.Name.LocalName == "cNvPr");
            about.SetAttributeValue("descr", "leírás");
            about.Add(new XElement(A + "hlinkClick", new XAttribute(R + "id", id)));
            sp.Descendants().First(e => e.Name.LocalName == "spPr").Descendants().First(e => e.Name.LocalName == "schemeClr").SetAttributeValue("val", "accent6");
            sp.Descendants().First(e => e.Name.LocalName == "p").Add(new XElement(A + "r", new XElement(A + "rPr", new XAttribute("lang", "hu-HU"), new XAttribute("sz", 1400), new XAttribute("strike", "sngStrike"), new XElement(A + "solidFill", new XElement(A + "srgbClr", new XAttribute("val", "FF0000")))), new XElement(A + "t", " piros")));
        });
        var before = Looks(c.S).Single(x => x.StartsWith("MatrixItem:1.1:", StringComparison.Ordinal));
        void Check(string text)
        {
            var box = Box();
            Assert.Equal(("leírás", 1, "accent6"), ((string?)box.Descendants().First(e => e.Name.LocalName == "cNvPr").Attribute("descr"), box.Descendants().Count(e => e.Name.LocalName == "hlinkClick"), (string?)box.Elements().First(e => e.Name.LocalName == "spPr").Descendants().First(e => e.Name.LocalName == "schemeClr").Attribute("val")));
            Assert.Contains(text, c.Ed.DiagramOf(c.S, one())!.Value.List);
            PreservationTests.AssertValid(XlsxWriter.Write(c.Book));
        }
        c.Ed.PlaceDrawing(c.S, one(), Put(c.S, 100, 100, 501, 301), true);
        Check("egyik piros");
        Assert.Equal(before, Looks(c.S).Single(x => x.StartsWith("MatrixItem:1.1:", StringComparison.Ordinal)));
        c.Ed.ChangeDiagram(c.S, one(), null, "Fent\n- egyik piros\n- másik\n- új");
        Check("egyik piros");
        Assert.Equal(1, Xml(c.S, one()).Descendants().Count(e => e.Name.LocalName == "hlinkClick"));

        c = Tree(out one);
        c["A1"] = "42";
        Change(c.S, (root, _, _) => root.Descendants().First(e => e.Name.LocalName == "sp" && ShapePicture.AboutOf(e).Name == "MatrixItem:1.1").SetAttributeValue("textlink", "Munka1!$A$1"));
        c.Ed.PlaceDrawing(c.S, one(), Put(c.S, 100, 100, 501, 301), true);
        Assert.Equal("Munka1!$A$1", (string?)Box().Attribute("textlink"));
        // Other words in the list are what is meant to stand there.
        c.Ed.ChangeDiagram(c.S, one(), null, "Fent\n- saját szó\n- másik");
        Assert.Equal("", (string?)Box().Attribute("textlink") ?? "");
    }

    /// <summary>A line from outside to a box stays tied to it when the diagram is made larger, coloured or added to.</summary>
    [Fact]
    public void LinesToABoxStayTied()
    {
        var c = Tree(out var one);
        var shape = Shape(c, "rect", 900, 100);
        c.Ed.ConnectShapes(c.S, "straightConnector1", LineEnd.On(shape, 1), LineEnd.On(c.Ed.TieTargets(c.S).First(t => t.Shape.Part.Name == "MatrixItem:1.2").Id, 3));
        void Check(string box) => Assert.Equal((2 + (2 * Xml(c.S, one()).Elements().Count(e => e.Name.LocalName == "cxnSp")), box), (Tied(c.S), c.Ed.TiesOf(c.S, Drawing.Of(c.S)[^1]).End?.Shape.Part.Name));
        Check("MatrixItem:1.2");
        c.Ed.PlaceDrawing(c.S, one(), Put(c.S, 100, 100, 400, 300), true);
        Check("MatrixItem:1.2");
        c.Ed.ChangeDiagram(c.S, one(), new DiagramForm(DiagramKind.Tree, DiagramColors.Many), null);
        Check("MatrixItem:1.2");
        // It goes with the words, wherever these stand now.
        c.Ed.ChangeDiagram(c.S, one(), null, "Fent\n- új\n- egyik\n- másik");
        Check("MatrixItem:1.3");
        c.Ed.ChangeDiagram(c.S, one(), new DiagramForm(DiagramKind.List, DiagramColors.Many), null);
        Assert.Null(c.Ed.TiesOf(c.S, Drawing.Of(c.S)[^1]).End);
    }

    [Theory]
    [InlineData("Alma\n↵\nKörte", "Alma\nKörte")]
    [InlineData("Alma\n- ↵\n-- x", "Alma\n- x")]
    [InlineData("↵ ↵\nx", "x")]
    [InlineData("a↵\n↵b\n↵", null)]
    public void ALineOfNothingIsNoItem(string typed, string? list)
    {
        foreach (var kind in Enum.GetValues<DiagramKind>())
        {
            var c = New();
            c.Ed.AddDiagram(c.S, new DiagramForm(kind), typed, Put(c.S, 100, 100, 500, 300));
            Assert.Equal(list ?? DiagramText.Write(DiagramText.Read(typed)), c.Ed.DiagramOf(c.S, Drawing.Of(c.S)[0])!.Value.List);
        }
        var empty = New();
        Assert.Equal("refused.diagramEmpty", Refused(() => empty.Ed.AddDiagram(empty.S, new DiagramForm(DiagramKind.List), "↵\n \n- ↵", Put(empty.S, 1, 1, 9, 9))));
    }

    /// <summary>However many stand in a circle, no box covers another, and it does not get larger than it has to.</summary>
    [Fact]
    public void ManyStandInACircle()
    {
        foreach (var (count, widest) in new[] { (6, 700), (16, 1100), (21, 1500), (40, 2600), (120, 9000) })
        {
            var c = New();
            c.Ed.AddDiagram(c.S, new DiagramForm(DiagramKind.Cycle), string.Join('\n', Enumerable.Range(1, count).Select(i => "Elem " + i)), Put(c.S, 10, 10, 620, 340));
            var d = Assert.Single(Drawing.Of(c.S));
            var box = new PlainLayout().BoxesOf(c.S, [d])[0];
            var all = ShapePicture.Of(c.S, [d]).Values.Single().In(new ShapeBox(0, 0, box.Width / Dot, box.Height / Dot)).Where(p => p.Part.Text is { Plain.Length: > 0 }).Select(p => p.Box).ToList();
            Assert.Equal(count, all.Count);
            Assert.True(box.Width / Dot < widest, $"{count}: {box.Width / Dot:0}");
            Assert.DoesNotContain(all, x => all.Exists(y => y != x && Math.Abs(x.X - y.X) < x.Width - 1 && Math.Abs(x.Y - y.Y) < x.Height - 1));
        }
    }

    // ---- Recordings ----

    private static Recording Record(Calc c, Action act)
    {
        using var recorder = new Recorder(c.Ed, c.S, default);
        act();
        return recorder.ToRecording("Próba", PlayWhere.SamePlace)!;
    }

    private static void Play(Calc c, Recording r) => new Player(c.Ed, r, c.S, default, new PlainLayout()).PlayAll();

    /// <summary>A diagram gets another name with another form; the recording goes on meaning the one it has made itself.</summary>
    [Fact]
    public void ARecordingKnowsItsDiagram()
    {
        var c = New();
        var r = Record(c, () =>
        {
            c.Ed.AddDiagram(c.S, new DiagramForm(DiagramKind.List), "Alma\nKörte", Put(c.S, 100, 100, 300, 200));
            c.Ed.ChangeDiagram(c.S, Drawing.Of(c.S).Single(), new DiagramForm(DiagramKind.Process), null);
            c.Ed.PlaceDrawing(c.S, Drawing.Of(c.S).Single(), Put(c.S, 200, 300, 500, 300), true);
            c.Ed.PlaceDrawing(c.S, Drawing.Of(c.S).Single(), Put(c.S, 500, 500, 500, 300), false);
        });
        var made = Where(c.S);
        var other = New();
        Shape(other, "rect", 10, 10, 20, 20);
        Play(other, r);
        Assert.Equal("10 10 20 20 | " + made, Where(other.S));
        // Here the first one is moved aside: the second time a second one is made, and that is the one that is moved.
        c.Ed.PlaceDrawing(c.S, Drawing.Of(c.S).Single(), Put(c.S, 900, 900, 500, 300), false);
        var aside = Where(c.S);
        Play(c, r);
        Assert.Equal(aside + " | " + made, Where(c.S));
    }

    [Fact]
    public void ARecordingKnowsThePartsOfAGroup()
    {
        var c = New();
        var r = Record(c, () =>
        {
            c.Ed.AddDiagram(c.S, new DiagramForm(DiagramKind.List), "Alma\nKörte", Put(c.S, 100, 100, 300, 200));
            c.Ed.UngroupShape(c.S, Drawing.Of(c.S).Single());
            c.Ed.PlaceDrawing(c.S, Drawing.Of(c.S)[0], Put(c.S, 800, 100, 100, 50), true);
        });
        c.Ed.PlaceDrawing(c.S, Drawing.Of(c.S)[0], Put(c.S, 100, 900, 100, 50), true);
        var before = Where(c.S);
        Play(c, r);
        var now = Where(c.S);
        Assert.StartsWith(before, now, StringComparison.Ordinal);
        Assert.Contains("800 100 100 50", now);
        // The names are in the file of the recording as well.
        Assert.True(r.Steps.OfType<UngroupShapeStep>().Single() is { Made.Count: 2 } step && step.IsSound());
    }

    /// <summary>The boxes of every diagram have the same names: a line is tied to that of the diagram it was meant for.</summary>
    [Fact]
    public void ARecordingTiesToTheRightDiagram()
    {
        var c = New();
        var r = Record(c, () =>
        {
            c.Ed.AddDiagram(c.S, new DiagramForm(DiagramKind.List), "Alma\nKörte", Put(c.S, 100, 100, 300, 200));
            var a = Shape(c, "rect", 600, 100);
            c.Ed.ConnectShapes(c.S, "straightConnector1", LineEnd.On(a, 1), LineEnd.On(c.Ed.TieTargets(c.S).First(t => t.Shape.Part.Name == "MatrixItem:1").Id, 3));
        });
        c.Ed.PlaceDrawing(c.S, Drawing.Of(c.S)[0], Put(c.S, 100, 700, 300, 200), false);
        c.Ed.PlaceDrawing(c.S, Drawing.Of(c.S)[1], Put(c.S, 600, 700, 120, 60), false);
        Play(c, r);
        var (begin, _, end, _) = c.Ed.TiesOf(c.S, Drawing.Of(c.S)[^1]);
        Assert.Equal((4, 3), (begin!.Drawing.Index, end!.Drawing.Index));
        Assert.Equal(4, Tied(c.S));
    }

    // ---- Macros ----

    /// <summary>The file gives the number of a deleted shape to the next one; a variable goes on meaning the deleted one, and that is an error.</summary>
    [Theory]
    [InlineData("a.Delete")]
    [InlineData("Set c = ActiveSheet.Shapes.AddShape(1, 5, 5, 10, 10)\nSet a = ActiveSheet.Shapes.Range(Array(1, 2)).Group\nActiveSheet.Shapes(1).Ungroup")]
    public void ADeletedShapeIsNoOther(string gone)
    {
        foreach (var use in new[] { "x = a.Name", "a.Delete", "a.Left = 5", "x = a.ID", "a.Select", "x = a.Type" })
        {
            var c = New();
            VbaTry.Do(c, "Set a = ActiveSheet.Shapes.AddShape(1, 20, 20, 80, 40)\n" + gone + "\nSet b = ActiveSheet.Shapes.AddShape(9, 200, 150, 90, 60)\nb.Name = \"b\"\nn = ActiveSheet.Shapes.Count\nOn Error Resume Next\n" + use + "\nIf Err.Number = 0 And TypeName(Selection) <> \"Range\" Then x = Selection.Name\nRange(\"A1\") = Err.Number\nRange(\"A2\") = n - ActiveSheet.Shapes.Count");
            Assert.Equal((use, "424", "0"), (use, c["A1"], c["A2"]));
        }
    }

    [Fact]
    public void NumbersGivenTwiceAreSaid()
    {
        var c = New();
        Shape(c, "rect", 100, 100);
        Shape(c, "ellipse", 300, 100);
        Shape(c, "rect", 500, 100);
        c.Ed.GroupShapes(c.S, Drawing.Of(c.S));
        Change(c.S, (root, _, _) => root.Descendants().Where(e => e.Name.LocalName == "cNvPr").Skip(1).ToList().ForEach(e => e.SetAttributeValue("id", 2)));
        Assert.Equal("macro.vba.unsupported", VbaTry.Fails(c, "x = ActiveSheet.Shapes(1).GroupItems.Count").Key);
    }

    // ---- Files that mean no good ----

    private static XElement Frame(string dm)
    {
        XNamespace dgm = "http://schemas.openxmlformats.org/drawingml/2006/diagram", x = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
        return new XElement(x + "graphicFrame", new XElement(x + "nvGraphicFramePr", new XElement(x + "cNvPr", new XAttribute("id", 5), new XAttribute("name", "again"))),
            new XElement(x + "xfrm", new XElement(A + "off", new XAttribute("x", 0), new XAttribute("y", 0)), new XElement(A + "ext", new XAttribute("cx", 100_000), new XAttribute("cy", 100_000))),
            new XElement(A + "graphic", new XElement(A + "graphicData", new XAttribute("uri", "http://schemas.openxmlformats.org/drawingml/2006/diagram"), new XElement(dgm + "relIds", new XAttribute(R + "dm", dm)))));
    }

    /// <summary>A diagram of Excel whose picture holds the diagram itself once more, or eight others that each hold eight others: it ends, and soon.</summary>
    [Fact]
    public void ADiagramWithinItselfEnds()
    {
        const string data = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/diagramData", drawn = "http://schemas.microsoft.com/office/2007/relationships/diagramDrawing", own = "xl/diagrams/drawing1.xml";
        var package = OoxmlPackage.Read(Sample()["smart-02.xlsx"]);
        var root = package.Xml(own)!;
        var words = package.AddRel(own, data, "xl/diagrams/data1.xml");
        var self = package.AddRel(own, drawn, own);
        var model = package.Xml("xl/diagrams/data1.xml")!;
        model.Descendants().First(e => e.Name.LocalName == "dataModelExt").SetAttributeValue("relId", self);
        package.Set("xl/diagrams/data1.xml", model);
        var tree = root.Elements().First(e => e.Name.LocalName == "spTree");
        for (var i = 0; i < 8; i++)
        {
            tree.Add(Frame(words));
        }
        package.Set(own, root);
        // From the sheet the picture is found all the same: it is the only one there is.
        var book = XlsxReader.Read(package.ToBytes(), Hu);
        var s = book.Sheets[0];
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var part = ShapePicture.Of(s, Drawing.Of(s))[Drawing.Of(s).Single(d => d.Name == "folyamat").Index];
        Assert.Contains("Második", part.In(new ShapeBox(0, 0, 9, 9)).Select(p => p.Part.Text?.Plain));
        Assert.True(watch.Elapsed.TotalSeconds < 3);
    }
}
