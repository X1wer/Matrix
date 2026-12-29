// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text;
using System.Xml.Linq;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Matrix.Sheets.Shapes;
using Xunit;
using static Matrix.Tests.TiedLineTests;

namespace Matrix.Tests;

/// <summary>Diagrams of words Excel itself has made ("SmartArt"): they are shown, their words can be taken over, and they themselves are never touched.</summary>
public class SmartArtTests
{
    private static Workbook Open(int number) => XlsxReader.Read(Sample()[$"smart-0{number}.xlsx"], Hu);

    private static Editor Ed(Workbook book) => new(book) { Layout = new PlainLayout() };

    /// <summary>What Excel says about each: name, level, words.</summary>
    private static ILookup<string, (int Level, string Text)> Said { get; } = Encoding.UTF8.GetString(Sample()["smart.txt"]).Split('\n').Select(l => l.Split('|')).Where(l => l.Length == 3).ToLookup(l => l[0], l => (int.Parse(l[1]) - 1, l[2]));

    private static readonly string[] Names = ["lap", "folyamat", "szervezet", "kor", "piramis"];

    /// <summary>Everything that belongs to the diagrams of a workbook, byte by byte.</summary>
    private static Dictionary<string, string> Kept(Workbook book)
    {
        var package = OoxmlPackage.Read(XlsxWriter.Write(book));
        return package.PartNames.Where(n => n.Contains("/diagrams/", StringComparison.Ordinal)).ToDictionary(n => n, n => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(package.Bytes(n)!)));
    }

    private static Drawing In(Sheet s, int number) => Drawing.Of(s).Single(d => d.Name == (number == 3 ? "g" : Names[number - 1]));

    [Fact]
    public void ItsWordsAreRead()
    {
        for (var i = 1; i <= 5; i++)
        {
            var book = Open(i);
            var s = book.Sheets[0];
            var name = Names[i - 1];
            if (i == 3)
            {
                Ed(book).UngroupShape(s, In(s, 3));
            }
            var words = Ed(book).WordsOfDiagram(s, Drawing.Of(s).Single(d => d.Name == name));
            Assert.Equal(Said[name], DiagramText.Read(words!).Select(w => (w.Level, w.Text)));
            Assert.Equal(["Második"], DiagramText.Read(words!).Select(w => w.Text).Where(t => t == "Második"));
        }
    }

    /// <summary>It is drawn as Excel has laid it out: nothing is stretched, though its shapes seldom fill the whole frame.</summary>
    [Fact]
    public void ItIsDrawnAsLargeAsExcelMadeIt()
    {
        for (var i = 1; i <= 5; i++)
        {
            var book = Open(i);
            var s = book.Sheets[0];
            var drawing = In(s, i);
            var part = ShapePicture.Of(s, Drawing.Of(s))[drawing.Index];
            var box = PlainLayout.Only.BoxesOf(s, [drawing])[0];
            var drawn = part.In(new ShapeBox(0, 0, box.Width, box.Height)).ToList();
            var tree = book.Package!.Xml(book.Package.PartNames.Single(n => n.EndsWith("diagrams/drawing1.xml", StringComparison.Ordinal)))!;
            var own = tree.Descendants().Where(e => e.Name.LocalName == "sp").Select(e => e.Elements().First(x => x.Name.LocalName == "spPr").Elements().First(x => x.Name.LocalName == "xfrm")).Select(x => x.Elements().ToList()).ToList();
            Assert.True(own.Count >= 3 && drawn.Count == own.Count + (i == 3 ? 1 : 0));
            foreach (var (at, was) in drawn.Zip(own))
            {
                double Of(int e, string n) => (double)was[e].Attribute(n)!;
                Assert.InRange(at.Box.Width / Of(1, "cx"), 0.99, 1.01);
                Assert.InRange(at.Box.Height / Of(1, "cy"), 0.99, 1.01);
                Assert.InRange(at.Box.Y - Of(0, "y"), -20_000, 20_000);
            }
            // The lines between the boxes end where their own box ends, though the file does not say what they are measured in.
            var small = part.In(new ShapeBox(0, 0, box.Width / 9525, box.Height / 9525)).Where(d => d.Part.Custom is not null).ToList();
            Assert.Equal(i == 3 ? 2 : 0, small.Count);
            Assert.All(small, d => Assert.All(d.Part.FormIn(d.Box.Width, d.Box.Height)!.Ways.SelectMany(w => w.Strokes), x => Assert.True(x.End.X <= d.Box.Width * 1.01 && x.End.Y <= d.Box.Height * 1.01, $"{x.End} in {d.Box}")));
            Assert.All(Said[Names[i - 1]], w => Assert.Contains(drawn, d => d.Part.Text?.Plain.Contains(w.Text, StringComparison.Ordinal) == true));
        }
    }

    [Fact]
    public void ItStaysAsItIsWhateverIsDoneBesideIt()
    {
        for (var i = 1; i <= 5; i++)
        {
            var book = Open(i);
            var s = book.Sheets[0];
            var (ed, before) = (Ed(book), Kept(book));
            Assert.Equal(5, before.Count(n => n.Key.EndsWith("1.xml", StringComparison.Ordinal)));
            var frame = Drawing.Anchors(Root(s)).Select(a => a.Descendants().First(e => e.Name.LocalName == "graphicFrame").ToString()).First();
            ed.SetInput(s, 3, 1, "42");
            ed.AddShape(s, "rect", Put2(s, 700, 400, 100, 60), "mellé", new ShapeDress());
            ed.AddDiagram(s, new DiagramForm(DiagramKind.Tree), "Ez\n- itt készült", Put2(s, 100, 600, 400, 300));
            ed.AddIcon(s, "house", Put2(s, 700, 600, 96, 96), "ház");
            ed.InsertRows(s, 1, 2);
            Assert.Equal(before, Kept(book));
            Assert.Contains(frame, Drawing.Anchors(Root(s)).SelectMany(a => a.Descendants().Where(e => e.Name.LocalName == "graphicFrame")).Select(e => e.ToString()));
            PreservationTests.AssertValid(XlsxWriter.Write(book));
            // It cannot be put together with others here, and that is said.
            Assert.Equal(i == 3 ? null : "group.not.other", ed.WhyNotGrouped(s, In(s, i)));
            Assert.Null(ed.DiagramOf(s, In(s, i)));
            // Another program may go on with it after a round through this one.
            Assert.Equal(before, Kept(XlsxReader.Read(XlsxWriter.Write(book), Hu)));
        }
    }

    /// <summary>A line can be tied to its frame in Excel, and follows it here as well.</summary>
    [Fact]
    public void ALineTiedToItFollows()
    {
        var book = Open(2);
        var s = book.Sheets[0];
        var ed = Ed(book);
        (Spot Begin, Spot End) Line() => Seen(s).Single(x => x.Name == "vonal").Shape.Ends;
        var was = Line();
        // It cannot be moved here; a column under it can get wider.
        Assert.False(In(s, 2).CanChange);
        var column = PlainLayout.Only.BoxesOf(s, [In(s, 2)])[0];
        ed.SetWidth(s, 3, 3, 40);
        var wider = PlainLayout.Only.BoxesOf(s, [In(s, 2)])[0].Width - column.Width;
        var now = Line();
        Assert.True(wider > 100 * 9525);
        Assert.True(Math.Abs(now.End.X - was.End.X - (wider / 2)) < 9525 && Math.Abs(now.End.Y - was.End.Y) < 9525, $"{was} -> {now}");
        Assert.True(Math.Abs(now.Begin.X - was.Begin.X - wider) < 9525 && Math.Abs(now.Begin.Y - was.Begin.Y) < 9525, $"{was} -> {now}");
        Assert.Equal(4, ed.TieTargets(s).Single(t => t.Shape.Part.Name == "folyamat").Sites.Count);
        PreservationTests.AssertValid(XlsxWriter.Write(book));
    }

    /// <summary>With a wider column under it Excel lays it out again when it opens the workbook: as large as it fits, in the middle. So it is shown here as well.</summary>
    [Fact]
    public void InAWiderFrameItIsAsLargeAsItFits()
    {
        foreach (var (i, by) in new[] { (2, 529.5 / 420), (4, 1.0), (5, 1.0) })
        {
            var book = Open(i);
            var s = book.Sheets[0];
            List<ShapeBox> Boxes()
            {
                var d = In(s, i);
                var box = PlainLayout.Only.BoxesOf(s, [d])[0];
                return [.. ShapePicture.Of(s, Drawing.Of(s))[d.Index].In(new ShapeBox(0, 0, box.Width, box.Height)).Select(p => p.Box)];
            }
            var before = Boxes();
            Ed(book).SetWidth(s, 3, 3, 30);
            foreach (var (was, now) in before.Zip(Boxes()))
            {
                Assert.InRange(now.Width / was.Width, by * 0.97, by * 1.03);
                Assert.InRange(now.Height / was.Height, by * 0.97, by * 1.03);
            }
        }
    }

    /// <summary>Taken out of a group it lies where it was, still as Excel made it.</summary>
    [Fact]
    public void OutOfAGroupItIsTheSame()
    {
        var book = Open(3);
        var s = book.Sheets[0];
        var ed = Ed(book);
        var (before, seen) = (Kept(book), Seen(s).ToDictionary(x => x.Name, x => x.Shape.Seen));
        Assert.Null(ed.WhyNotUngrouped(s, In(s, 3)));
        Assert.Equal(2, ed.UngroupShape(s, In(s, 3)).Count);
        Assert.Equal(before, Kept(book));
        foreach (var (name, shape) in Seen(s))
        {
            Assert.InRange(Math.Abs(seen[name].X - shape.Seen.X) + Math.Abs(seen[name].Y - shape.Seen.Y) + Math.Abs(seen[name].Width - shape.Seen.Width) + Math.Abs(seen[name].Height - shape.Seen.Height), 0, 4 * 9525);
        }
        Assert.Equal((DrawingKind.Other, true), (In2(s, "szervezet").Kind, ShapePicture.Of(s, Drawing.Of(s)).ContainsKey(In2(s, "szervezet").Index)));
        PreservationTests.AssertValid(XlsxWriter.Write(book));
        book.History.Undo();
        Assert.Equal(["g"], Drawing.Of(s).Select(d => d.Name));
    }

    /// <summary>What nobody here draws in a group, a chart for example, is not left out without a word: a box with its name stands there.</summary>
    [Fact]
    public void AnythingElseInAGroupIsABoxWithItsName()
    {
        var book = Open(3);
        var s = book.Sheets[0];
        var package = book.Package!;
        var part = package.RelOfKind(s.Part!, "drawing")!.Target;
        var root = package.Xml(part)!;
        var data = root.Descendants().Single(e => e.Name.LocalName == "graphicData");
        data.SetAttributeValue("uri", "http://schemas.openxmlformats.org/drawingml/2006/chart");
        data.RemoveNodes();
        package.Set(part, root);
        var drawn = ShapePicture.Of(s, Drawing.Of(s)).Values.Single().In(new ShapeBox(0, 0, 540, 240)).ToList();
        Assert.Equal(["szervezet", ""], drawn.Select(d => d.Part.Text?.Plain ?? ""));
        Assert.Equal((0, 0, 420, 240), ((int)drawn[0].Box.X, (int)drawn[0].Box.Y, (int)Math.Round(drawn[0].Box.Width), (int)Math.Round(drawn[0].Box.Height)));
        Assert.IsType<PlainFill>(drawn[0].Part.Fill);
    }

    private static Drawing In2(Sheet s, string name) => Drawing.Of(s).Single(d => d.Name == name);

    private static XElement Root(Sheet s) => s.Book.Package!.Xml(s.Book.Package.RelOfKind(s.Part!, "drawing")!.Target)!;

    private static DrawingPlace Put2(Sheet s, double x, double y, double width, double height) => PlainLayout.Only.PlaceOf(s, (x * 9525, y * 9525), (width * 9525, height * 9525));
}
