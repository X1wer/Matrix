// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Xml.Linq;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Matrix.Sheets.Shapes;
using Xunit;

namespace Matrix.Tests;

/// <summary>Shapes, lines and boxes with words: made, changed, copied, saved, and read out of files of others.</summary>
public class ShapeTests
{
    private static readonly CultureInfo Hu = CultureInfo.GetCultureInfo("hu-HU");

    /// <summary>From cell to cell, with the measures of the plain way beside it.</summary>
    internal static DrawingPlace Place(string from, string to, double width = 1_800_000, double height = 900_000)
    {
        var (a, b) = (Calc.At(from), Calc.At(to));
        return new DrawingPlace(new CellPos(a.Row, a.Col), (1000, 2000), new CellPos(b.Row, b.Col), (3000, 4000), ((a.Col * 609_600) + 1000, (a.Row * 190_500) + 2000), (width, height));
    }

    private static Workbook Again(Workbook book)
    {
        var saved = XlsxWriter.Write(book);
        PreservationTests.AssertValid(saved);
        XlsxWriter.Verify(book, saved);
        return XlsxReader.Read(saved, Hu);
    }

    private static Drawing At(Sheet sheet, int index = 0) => Drawing.Of(sheet).Single(d => d.Index == index);

    private static ShapePart Look(Sheet sheet, int index = 0) => ShapePicture.Of(sheet, Drawing.Of(sheet))[index];

    private static XElement Xml(Sheet sheet, int index = 0)
    {
        var package = sheet.Book.Package!;
        return Drawing.Content(Drawing.Anchors(package.Xml(package.RelOfKind(sheet.Part!, "drawing")!.Target)!).ElementAt(index))!;
    }

    [Fact]
    public void AShapeIsMadeAndKept()
    {
        var c = new Calc("hu-HU");
        c.Ed.AddShape(c.S, "rightArrow", Place("B2", "D6"), "Itt nézd!\nEz a sok", new ShapeDress { Fill = 0xFFC000, TextSize = 14, Bold = true });
        c.Ed.AddShape(c.S, ShapeKinds.TextBox, Place("F2", "H6"), "Doboz");
        c.Ed.AddShape(c.S, "straightConnector1", Place("B10", "D12"), look: new ShapeDress { End = "triangle", Width = 2.25 }, flipY: true);
        foreach (var book in new[] { c.Book, Again(c.Book) })
        {
            var s = book.Sheets[0];
            var all = Drawing.Of(s);
            Assert.Equal(["Alakzat 1", "Szövegdoboz 2", "Vonal 3"], all.Select(d => d.Name));
            Assert.All(all, d => Assert.Equal((DrawingKind.Shape, true, true), (d.Kind, d.CanChange, d.Prints)));
            var arrow = Look(s);
            Assert.Equal(("rightArrow", "Itt nézd!\nEz a sok"), (arrow.Preset, arrow.Text!.Plain));
            Assert.Equal(new PlainFill(new Ink(new Rgb(0xFFC000))), arrow.Fill);
            Assert.All(arrow.Text.Paragraphs, p => Assert.Equal((14.0, true, TextSide.Center), (p.Runs[0].Size, p.Runs[0].Bold, p.Side)));
            var line = Look(s, 2);
            Assert.True(line is { IsLine: true, FlipY: true, FlipX: false, Fill: null, Line: { Width: 2.25, Begin: null, End.Kind: "triangle" } });
            Assert.Equal((TextSide.Left, VAlign.Top), (Look(s, 1).Text!.Paragraphs[0].Side, Look(s, 1).Text!.Anchor));
            Assert.DoesNotContain("shapes", book.Notices);
        }
        // Nothing of it is left when all is undone.
        while (c.Book.History.CanUndo)
        {
            c.Book.History.Undo();
        }
        Assert.Empty(Drawing.Of(c.S));
    }

    [Fact]
    public void EveryKindCanBeMadeAndRead()
    {
        var c = new Calc("hu-HU");
        foreach (var kind in ShapeGeometry.Names.Append(ShapeKinds.TextBox).Where(ShapeKinds.CanMake))
        {
            c.Ed.AddShape(c.S, kind, Place("B2", "D6"), ShapeKinds.IsLine(kind) ? "" : "x");
        }
        // Lines are written as lines, and nothing else is: a circle of a flow chart is called a connector, too. Excel takes a file for damaged that mixes them up.
        Assert.False(ShapeKinds.IsLine("flowChartConnector") || ShapeKinds.IsLine("flowChartOffpageConnector"));
        Assert.Equal("refused.shapeKind", Assert.Throws<EditRefusedException>(() => c.Ed.AddShape(c.S, "lineInv", Place("B2", "D6"))).Key);
        var book = Again(c.Book);
        var drawn = ShapePicture.Of(book.Sheets[0], Drawing.Of(book.Sheets[0]));
        Assert.Equal(ShapeGeometry.Names.Count, drawn.Count);
        Assert.Equal("refused.shapeKind", Assert.Throws<EditRefusedException>(() => c.Ed.AddShape(c.S, "gear6", Place("B2", "D6"))).Key);
    }

    [Fact]
    public void LooksAreWrittenInTheOrderOfTheFormat()
    {
        var c = new Calc("hu-HU");
        c.Ed.AddShape(c.S, "rect", Place("B2", "D6"), "szöveg");
        // Each by itself and in an order that is not that of the file.
        foreach (var look in new ShapeDress[]
        {
            new() { End = "arrow" }, new() { Dash = "sysDash" }, new() { Line = 0x00FF00 }, new() { Width = 3 }, new() { Fill = 0x112233 }, new() { Clear = 0.25 }, new() { Font = "Arial" }, new() { TextColor = 0xFF0000 }, new() { Italic = true }, new() { Side = TextSide.Right }, new() { Anchor = VAlign.Bottom }, new() { TextSize = 20 },
        })
        {
            c.Ed.DressShape(c.S, At(c.S), look);
        }
        var s = Again(c.Book).Sheets[0];
        var shape = Look(s);
        Assert.Equal(new PlainFill(new Ink(new Rgb(0x112233), 0.75)), shape.Fill);
        Assert.True(shape.Line is { Width: 3, Dash: "sysDash", Ink.Color.Value: 0x00FF00, End: null });
        var run = shape.Text!.Paragraphs[0].Runs[0];
        Assert.Equal(("Arial", 0xFF0000, true, 20.0, TextSide.Right, VAlign.Bottom), (run.Font, run.Ink.Color.Value, run.Italic, run.Size, shape.Text.Paragraphs[0].Side, shape.Text.Anchor));
        c.Ed.DressShape(c.S, At(c.S), new ShapeDress { Fill = -1, Line = -1 });
        Assert.True(Look(Again(c.Book).Sheets[0]) is { Fill: null, Line: null });
        foreach (var wrong in new ShapeDress[] { new() { Fill = -2 }, new() { Width = double.NaN }, new() { Dash = "x" }, new() { End = "x" }, new() { TextSize = 0 }, new() { Clear = 2 }, new() { Font = "" }, new() { Anchor = VAlign.Justify } })
        {
            Assert.Equal("refused.shapeKind", Assert.Throws<EditRefusedException>(() => c.Ed.DressShape(c.S, At(c.S), wrong)).Key);
        }
    }

    [Fact]
    public void WordsThatStayKeepTheirLooks()
    {
        var c = new Calc("hu-HU");
        c.Ed.AddShape(c.S, "rect", Place("B2", "D6"), "egy\nkettő\nhárom");
        // The second paragraph gets looks of its own, as another program would give it.
        Change(c, x =>
        {
            var p = x.Descendants().Where(e => e.Name.LocalName == "p").ElementAt(1);
            p.Descendants().First(e => e.Name.LocalName == "rPr").SetAttributeValue("b", 1);
            p.Elements().First(e => e.Name.LocalName == "pPr").SetAttributeValue("algn", "r");
        });
        c.Ed.SetShapeText(c.S, At(c.S), "egy\nmásfél\nkettő\nhárom és fél");
        var text = Look(Again(c.Book).Sheets[0]).Text!;
        Assert.Equal("egy\nmásfél\nkettő\nhárom és fél", text.Plain);
        Assert.Equal([false, true, false, false], text.Paragraphs.Select(p => p.Runs[0].Bold));
        c.Ed.SetShapeText(c.S, At(c.S), "");
        Assert.Equal("", Look(c.S).Text!.Plain);
        c.Ed.SetShapeText(c.S, At(c.S), "újra\n\nszöveg");
        Assert.Equal("újra\n\nszöveg", Look(Again(c.Book).Sheets[0]).Text!.Plain);
        // Signs no file can hold do not get in.
        c.Ed.SetShapeText(c.S, At(c.S), "a\u0001b\u000Bc");
        Assert.Equal("abc", Look(Again(c.Book).Sheets[0]).Text!.Plain);
        c.Ed.AddShape(c.S, "line", Place("B2", "D6"));
        Assert.Equal("refused.shapeWords", Assert.Throws<EditRefusedException>(() => c.Ed.SetShapeText(c.S, At(c.S, 1), "x")).Key);
    }

    private static void Change(Calc c, Action<XElement> change)
    {
        var package = c.Book.Package!.Clone();
        var part = package.RelOfKind(c.S.Part!, "drawing")!.Target;
        var root = package.Xml(part)!;
        change(root);
        package.Set(part, root);
        c.Book.History.Run("test", () => c.Book.SetPackage(package));
    }

    [Fact]
    public void TurnedByAQuarterTheBoxLiesAcross()
    {
        var c = new Calc("hu-HU");
        c.Ed.AddShape(c.S, "rightArrow", Place("C5", "F8", 2_000_000, 1_000_000));
        var place = Place("D3", "E10", 1_000_000, 2_000_000) with { Corner = (2_000_000, 1_000_000) };
        c.Ed.TurnDrawing(c.S, At(c.S), 90, false, false, place);
        var s = Again(c.Book).Sheets[0];
        var shape = Look(s);
        // The shape itself is as wide as before, around the same middle.
        Assert.Equal((90.0, new ShapeBox(1_500_000, 1_500_000, 2_000_000, 1_000_000)), (shape.Turn, shape.Box));
        Assert.Equal((new CellPos(2, 3), new CellPos(9, 4)), (At(s).From, At(s).To));
        // Moved as it is, it still knows how it lies.
        c.Ed.PlaceDrawing(c.S, At(c.S), place with { Corner = (3_000_000, 1_000_000) }, true);
        Assert.Equal(new ShapeBox(2_500_000, 1_500_000, 2_000_000, 1_000_000), Look(c.S).Box);
        c.Ed.TurnDrawing(c.S, At(c.S), -30, true, false, place);
        Assert.True(Look(c.S) is { Turn: 330, FlipX: true, FlipY: false });
        Assert.Equal([false, false, true, true, true, false, false, false, true, true, false], new double[] { 0, 44, 45, 90, 134, 135, 180, 224, 225, 314, 315 }.Select(ShapePart.LiesAcross));
    }

    [Fact]
    public void OneLiesOverTheOther()
    {
        var c = new Calc("hu-HU");
        foreach (var kind in new[] { "rect", "ellipse", "triangle", "diamond" })
        {
            c.Ed.AddShape(c.S, kind, Place("B2", "D6"));
        }
        string Now() => string.Join(" ", Enumerable.Range(0, 4).Select(i => Look(c.S, i).Preset));
        Assert.Equal(3, c.Ed.OrderDrawing(c.S, At(c.S, 1), LayerMove.Front));
        Assert.Equal("rect triangle diamond ellipse", Now());
        Assert.Equal(0, c.Ed.OrderDrawing(c.S, At(c.S, 2), LayerMove.Back));
        Assert.Equal("diamond rect triangle ellipse", Now());
        Assert.Equal(1, c.Ed.OrderDrawing(c.S, At(c.S, 0), LayerMove.Forward));
        Assert.Equal(2, c.Ed.OrderDrawing(c.S, At(c.S, 3), LayerMove.Backward));
        Assert.Equal("rect diamond ellipse triangle", Now());
        Assert.Equal(3, c.Ed.OrderDrawing(c.S, At(c.S, 3), LayerMove.Forward));
        Assert.Equal("rect diamond ellipse triangle", Now());
        c.Book.History.Undo();
        c.Book.History.Undo();
        Assert.Equal("diamond rect triangle ellipse", Now());
    }

    [Fact]
    public void CopiedWithinTheWorkbookAndIntoAnother()
    {
        var c = new Calc("hu-HU");
        c.Ed.AddShape(c.S, "heart", Place("B2", "D6"), "szív", new ShapeDress { Fill = 0xFF0000 });
        var other = c.Ed.AddSheet(1);
        var index = c.Ed.PasteShape(c.Ed.CopyShape(c.S, At(c.S)), c.S, Place("F2", "H6"));
        Assert.Equal((1, "heart", "szív"), (index, Look(c.S, 1).Preset, Look(c.S, 1).Text!.Plain));
        Assert.Equal(2, Drawing.Of(c.S).Select(d => d.Name).Distinct().Count());
        c.Ed.PasteShape(c.Ed.CopyShape(c.S, At(c.S), cut: true), other, Place("A1", "B3"));
        Assert.Equal((1, 1), (Drawing.Of(c.S).Count, Drawing.Of(other).Count));
        Assert.Equal("Alakzat 1", At(other).Name);
        var clip = c.Ed.CopyShape(other, At(other));
        var second = new Calc("en-US");
        second.Ed.PasteShape(clip, second.S, Place("A1", "B3"));
        Assert.Equal(("Shape 1", "heart"), (At(second.S).Name, Look(Again(second.Book).Sheets[0]).Preset));
        Again(c.Book);
    }

    [Fact]
    public void AButtonIsNoShapeToBeChanged()
    {
        var c = new Calc("hu-HU");
        c.Ed.KeepRecording(new Recording { Id = "a1b2c3", Name = "Lépések", Home = c.S.Name, Steps = [new TypeStep("1") { On = c.S.Name, At = [Calc.Range("A1")] }] }, c.S);
        c.Ed.AddButton(c.S, c.Book.Recordings[0], Place("B2", "D4"));
        foreach (var edit in new Action[] { () => c.Ed.DressShape(c.S, At(c.S), new ShapeDress { Fill = 0 }), () => c.Ed.SetShapeText(c.S, At(c.S), "x"), () => c.Ed.SetShapeKind(c.S, At(c.S), "rect"), () => c.Ed.CopyShape(c.S, At(c.S)) })
        {
            Assert.Equal("refused.shapeKind", Assert.Throws<EditRefusedException>(edit).Key);
        }
    }

    [Fact]
    public void AProtectedSheetKeepsItsShapes()
    {
        var c = new Calc("hu-HU");
        c.Ed.AddShape(c.S, "rect", Place("B2", "D6"), "x");
        c.Ed.Protect(c.S, Permissions.None);
        foreach (var edit in new Action[]
        {
            () => c.Ed.AddShape(c.S, "rect", Place("B2", "D6")), () => c.Ed.DressShape(c.S, At(c.S), new ShapeDress { Fill = 0 }), () => c.Ed.SetShapeText(c.S, At(c.S), "y"), () => c.Ed.SetShapeKind(c.S, At(c.S), "ellipse"),
            () => c.Ed.TurnDrawing(c.S, At(c.S), 10, false, false, Place("B2", "D6")), () => c.Ed.CopyShape(c.S, At(c.S), cut: true), () => c.Ed.PasteShape(c.Ed.CopyShape(c.S, At(c.S)), c.S, Place("B2", "D6")),
        })
        {
            Assert.Throws<EditRefusedException>(edit);
        }
        Assert.Equal("x", Look(c.S).Text!.Plain);
    }

    // ---- Files of others ----

    private const string Ns = "xmlns:xdr=\"http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing\" xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"";

    /// <summary>A workbook with one shape in it, described by hand; <paramref name="links"/> are its links: id, kind, target, whether it leads out of the file.</summary>
    private static Calc With(string content, params (string Id, string Kind, string Target, bool Out)[] links)
    {
        var c = new Calc("hu-HU");
        c.Ed.AddShape(c.S, "rect", Place("B2", "D6"));
        var package = c.Book.Package!.Clone();
        var part = package.RelOfKind(c.S.Part!, "drawing")!.Target;
        var root = package.Xml(part)!;
        Drawing.Content(Drawing.Anchors(root).First())!.ReplaceWith(XElement.Parse(content.Replace("<xdr:sp ", $"<xdr:sp {Ns} ").Replace("<xdr:grpSp>", $"<xdr:grpSp {Ns}>").Replace("<xdr:pic>", $"<xdr:pic {Ns}>")));
        package.Set(part, root);
        package.SetRels(part, links.Select(l => new PartRel(l.Id, "http://schemas.openxmlformats.org/officeDocument/2006/relationships/" + l.Kind, l.Target, l.Out)));
        c.Book.History.Run("test", () => c.Book.SetPackage(package));
        return c;
    }

    private static string Sp(string properties, string attributes = "macro=\"\" textlink=\"\"", string about = "", string body = "") =>
        $"<xdr:sp {attributes}><xdr:nvSpPr><xdr:cNvPr id=\"2\" name=\"X\">{about}</xdr:cNvPr><xdr:cNvSpPr/></xdr:nvSpPr><xdr:spPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"100\" cy=\"50\"/></a:xfrm>{properties}</xdr:spPr>{body}</xdr:sp>";

    /// <summary>Whatever a shape in a file says, nothing is asked for on the network and nothing is started.</summary>
    [Fact]
    public async Task NothingIsFetchedOrOpened()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var home = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/";
        var asked = listener.AcceptTcpClientAsync();
        var c = With(Sp("<a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom><a:blipFill><a:blip r:link=\"rId1\" r:embed=\"rId2\"/><a:stretch/></a:blipFill>", "macro=\"[0]!Makro1\" textlink=\"[1]Munka1!$A$1\"",
            "<a:hlinkClick r:id=\"rId3\"/><a:hlinkHover r:id=\"rId3\"/>", "<xdr:txBody><a:bodyPr/><a:p><a:r><a:rPr><a:latin typeface=\"\\\\127.0.0.1\\x\\#Y\"/></a:rPr><a:t>szöveg</a:t></a:r></a:p></xdr:txBody>"),
            ("rId1", "image", home + "1.png", true), ("rId2", "image", home + "2.png", true), ("rId3", "hyperlink", home + "3", true));
        foreach (var book in new[] { c.Book, XlsxReader.Read(XlsxWriter.Write(c.Book), Hu) })
        {
            var s = book.Sheets[0];
            Assert.True(Look(s) is { Fill: null, Cell: "[1]Munka1!$A$1" });
            Assert.Null(ShapePicture.CellOf(s, "[1]Munka1!$A$1"));
            // The link is told, and there is no macro in a workbook without macros.
            Assert.Equal((home + "3", null), (At(s).Link, At(s).Macro));
        }
        // A copy leaves behind what leads out.
        var copy = c.Ed.PasteShape(c.Ed.CopyShape(c.S, At(c.S)), c.S, Place("F2", "H6"));
        Assert.DoesNotContain(Xml(c.S, copy).DescendantsAndSelf().Attributes(), a => a.Name.Namespace == Sheet.RelNs || a.Name.LocalName == "macro" && a.Value.Length > 0);
        await Task.Delay(100);
        Assert.False(asked.IsCompleted);
    }

    /// <summary>A shape may lead to a place in the workbook. Such a link is no part of the file, and has to stay as it is when others are added.</summary>
    [Fact]
    public void ALinkToAPlaceStaysOne()
    {
        var c = With(Sp("<a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom>", about: "<a:hlinkClick r:id=\"rId1\"/>"), ("rId1", "hyperlink", "#Munka1!C5", false));
        c.Ed.AddPicture(c.S, FullSample.Picture, Place("F2", "H6"));
        var package = OoxmlPackage.Read(XlsxWriter.Write(c.Book));
        var rels = Encoding.UTF8.GetString(package.Bytes("xl/drawings/_rels/drawing1.xml.rels")!);
        Assert.Contains("Target=\"#Munka1!C5\"", rels);
        var again = Again(c.Book).Sheets[0];
        Assert.Equal("#Munka1!C5", At(again).Link);
        c.Ed.DuplicateSheet(c.S);
        Assert.Equal("#Munka1!C5", At(Again(c.Book).Sheets[1]).Link);
    }

    [Fact]
    public void AGroupIsDrawnInItsOwnMeasure()
    {
        string Child(string name, string place, string more = "") => $"<xdr:sp macro=\"\" textlink=\"\"><xdr:nvSpPr><xdr:cNvPr id=\"3\" name=\"{name}\"/><xdr:cNvSpPr/></xdr:nvSpPr><xdr:spPr><a:xfrm {more}>{place}</a:xfrm><a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom><a:grpFill/></xdr:spPr></xdr:sp>";
        var c = With($"<xdr:grpSp><xdr:nvGrpSpPr><xdr:cNvPr id=\"2\" name=\"G\"/><xdr:cNvGrpSpPr/></xdr:nvGrpSpPr><xdr:grpSpPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"400\" cy=\"200\"/><a:chOff x=\"100\" y=\"100\"/><a:chExt cx=\"200\" cy=\"200\"/></a:xfrm><a:solidFill><a:srgbClr val=\"00FF00\"/></a:solidFill></xdr:grpSpPr>"
            + Child("a", "<a:off x=\"100\" y=\"100\"/><a:ext cx=\"50\" cy=\"20\"/>") + Child("b", "<a:off x=\"200\" y=\"200\"/><a:ext cx=\"60\" cy=\"20\"/>", "rot=\"5400000\"") + "</xdr:grpSp>");
        var g = Look(c.S);
        var parts = g.In(new ShapeBox(0, 0, 400, 200)).ToList();
        // Twice as wide, as high as before; what lies across is stretched the other way.
        Assert.Equal(new ShapeBox(0, 0, 100, 20), parts[0].Box);
        Assert.Equal((new Spot(260, 110), 60.0, 40.0, 90.0), (parts[1].Box.Middle, parts[1].Box.Width, parts[1].Box.Height, parts[1].Turn));
        Assert.All(parts, p => Assert.Equal(new PlainFill(new Ink(new Rgb(0x00FF00))), p.Part.Fill));
        // Colours go for all of it.
        c.Ed.DressShape(c.S, At(c.S), new ShapeDress { Fill = 0x0000FF });
        Assert.All(Look(c.S).Children!, p => Assert.Equal(new PlainFill(new Ink(new Rgb(0x0000FF))), p.Fill));
        // In a mirror and turned, the parts go along.
        var turned = new ShapePart { Children = g.Children, Inside = g.Inside, Turn = 90, FlipX = true };
        var first = turned.In(new ShapeBox(0, 0, 200, 200)).First();
        Assert.Equal((90.0, true), (first.Turn, first.FlipX));
        Assert.Equal((190.0, 175.0), (Math.Round(first.Box.Middle.X, 6), Math.Round(first.Box.Middle.Y, 6)));
    }

    /// <summary>Descriptions no program writes: there is always an answer, and none of them takes long.</summary>
    [Theory]
    [InlineData("<a:prstGeom prst=\"rightArrow\"><a:avLst><a:gd name=\"adj1\" fmla=\"val 99999999999999\"/><a:gd name=\"adj2\" fmla=\"val -5\"/></a:avLst></a:prstGeom>", true)]
    [InlineData("<a:prstGeom prst=\"nincs ilyen\"/>", false)]
    [InlineData("<a:custGeom><a:gdLst><a:gd name=\"a\" fmla=\"*/ w 1 0\"/><a:gd name=\"b\" fmla=\"sqrt -4\"/><a:gd name=\"c\" fmla=\"?: a\"/><a:gd name=\"d\"/></a:gdLst><a:pathLst><a:path w=\"0\" h=\"-3\"><a:moveTo><a:pt x=\"a\" y=\"zz\"/></a:moveTo><a:arcTo wR=\"b\" hR=\"1e300\" stAng=\"c\" swAng=\"99999999999\"/><a:lnTo/><a:close/></a:path></a:pathLst></a:custGeom>", true)]
    [InlineData("<a:custGeom/>", true)]
    [InlineData("", true)]
    public void OddDescriptionsDoNoHarm(string geometry, bool isDrawn)
    {
        var c = With(Sp(geometry + "<a:gradFill><a:gsLst><a:gs pos=\"x\"><a:schemeClr val=\"nope\"/></a:gs></a:gsLst></a:gradFill><a:ln w=\"-5\"><a:solidFill><a:srgbClr val=\"zz\"/></a:solidFill></a:ln>", body: "<xdr:txBody><a:bodyPr lIns=\"99999999999\" numCol=\"-4\"/><a:p><a:pPr lvl=\"44\" marL=\"x\"><a:lnSpc><a:spcPct val=\"0\"/></a:lnSpc></a:pPr><a:br/><a:fld/></a:p><a:p/></xdr:txBody>"));
        var found = ShapePicture.Of(c.S, Drawing.Of(c.S));
        Assert.Equal(isDrawn, found.Count == 1);
        foreach (var form in found.Values.Select(p => p.FormIn(100, 50)!))
        {
            Assert.All(form.Ways.SelectMany(w => w.Strokes), s => Assert.True(double.IsFinite(s.End.X) && double.IsFinite(s.End.Y)));
        }
        if (!isDrawn)
        {
            Assert.Contains("shapes", XlsxReader.Read(XlsxWriter.Write(c.Book), Hu).Notices);
        }
        // It can be moved and deleted all the same.
        c.Ed.PlaceDrawing(c.S, At(c.S), Place("C3", "E7"), true);
        c.Ed.DressShape(c.S, At(c.S), new ShapeDress { Fill = 0x123456, Line = 1, TextSize = 10 });
        c.Ed.DeleteDrawing(c.S, At(c.S));
        Assert.Empty(Drawing.Of(c.S));
    }

    [Fact]
    public void ACutOrTurnedPictureIsDrawnAsItIs()
    {
        string Pic(string cut, string place) => $"<xdr:pic><xdr:nvPicPr><xdr:cNvPr id=\"2\" name=\"K\"/><xdr:cNvPicPr/></xdr:nvPicPr><xdr:blipFill><a:blip r:embed=\"rId1\"/>{cut}<a:stretch><a:fillRect/></a:stretch></xdr:blipFill><xdr:spPr><a:xfrm {place}><a:off x=\"0\" y=\"0\"/><a:ext cx=\"100\" cy=\"50\"/></a:xfrm><a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom></xdr:spPr></xdr:pic>";
        foreach (var (cut, place, isMore) in new[] { ("", "", false), ("<a:srcRect l=\"25000\" b=\"10000\"/>", "", true), ("", "rot=\"600000\"", true), ("", "flipH=\"1\"", true) })
        {
            var c = With(Pic(cut, place), ("rId1", "image", "xl/media/image1.png", false));
            var package = c.Book.Package!.Clone();
            package.SetDefaultType("png", "image/png");
            package.Set("xl/media/image1.png", FullSample.Picture, "image/png");
            c.Book.History.Run("test", () => c.Book.SetPackage(package));
            var found = ShapePicture.Of(c.S, Drawing.Of(c.S));
            Assert.Equal(isMore, found.Count == 1);
            if (cut.Length > 0)
            {
                Assert.Equal((0.25, 0, 0, 0.1), ((PictureFill)found[0].Fill!).Cut);
            }
        }
    }

    /// <summary>The value of a cell on a shape: rows above it move it along, like any other reference.</summary>
    [Fact]
    public void AShapeMayShowACell()
    {
        var c = With(Sp("<a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom>", "macro=\"\" textlink=\"B3\"", body: "<xdr:txBody><a:bodyPr/><a:p><a:fld id=\"{B1A7E0B4-7C4C-4C5B-8F4B-0B8E4E1F0A11}\" type=\"TxLink\"><a:rPr lang=\"hu-HU\"/><a:t>régi</a:t></a:fld></a:p></xdr:txBody>"));
        c["B3"] = "12,5";
        Assert.Equal((c.S, new CellPos(2, 1)), ShapePicture.CellOf(c.S, Look(c.S).Cell!));
        c.Ed.InsertRows(c.S, 0, 2);
        Assert.Equal(new CellPos(4, 1), ShapePicture.CellOf(c.S, Look(c.S).Cell!)!.Value.At);
        Assert.Null(ShapePicture.CellOf(c.S, "Nincs!$A$1"));
        Assert.Null(ShapePicture.CellOf(c.S, "$A$1:$B$2"));
        Assert.Null(ShapePicture.CellOf(c.S, "SUM(1)"));
        // Words of its own end that.
        c.Ed.SetShapeText(c.S, At(c.S), "saját");
        Assert.True(Look(c.S) is { Cell: null, Text.Plain: "saját" });
    }
}
