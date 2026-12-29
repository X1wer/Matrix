// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Xml.Linq;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Matrix.Sheets.Shapes;
using Xunit;
using static Matrix.Tests.TiedLineTests;

namespace Matrix.Tests;

/// <summary>Shapes that are put together and taken apart: nothing moves, and nothing gets another size.</summary>
public class GroupTests
{
    private const double Dot = 9525;

    /// <summary>Where every shape is seen, whatever group it is in; the lines by their ends.</summary>
    private static Dictionary<string, (Spot, Spot, Spot)> Places(Sheet s) => Seen(s).ToDictionary(x => x.Name, x => (x.Shape.To(default), x.Shape.To(new Spot(x.Shape.Box.Width, 0)), x.Shape.To(new Spot(x.Shape.Box.Width, x.Shape.Box.Height))));

    private static double Far(Dictionary<string, (Spot A, Spot B, Spot C)> a, Dictionary<string, (Spot A, Spot B, Spot C)> b)
    {
        static double Off(Spot p, Spot q) => Math.Max(Math.Abs(p.X - q.X), Math.Abs(p.Y - q.Y));
        Assert.Equal(a.Keys.Order(), b.Keys.Order());
        return a.Max(x => Math.Max(Off(x.Value.A, b[x.Key].A), Math.Max(Off(x.Value.B, b[x.Key].B), Off(x.Value.C, b[x.Key].C))));
    }

    [Fact]
    public void ShapesBecomeOneAndSingleAgain()
    {
        var c = New();
        int a = Shape(c, "rect", 100, 100), b = Shape(c, "ellipse", 400, 300);
        Shape(c, "star5", 700, 50);
        c.Ed.ConnectShapes(c.S, "bentConnector3", LineEnd.On(a), LineEnd.On(b));
        c.Ed.TurnDrawing(c.S, Named(c.S, "Alakzat 1"), 30, true, false, Put(c.S, 100, 100, 120, 60));
        var (places, file) = (Places(c.S), Bytes(c.S));
        var index = c.Ed.GroupShapes(c.S, [.. Drawing.Of(c.S).Where(d => d.Name != "Alakzat 3")]);
        var group = Drawing.Of(c.S).Single(d => d.Index == index);
        Assert.Equal((2, "Csoport 5", 1), (Drawing.Of(c.S).Count, group.Name, index));
        Assert.True(Far(places, Places(c.S)) < 2);
        Assert.Equal(2, Tied(c.S));
        var saved = XlsxWriter.Write(c.Book);
        PreservationTests.AssertValid(saved);
        Assert.True(Far(places, Places(XlsxReader.Read(saved, Hu).Sheets[0])) < 2);

        // Moved, turned, stretched as one; what is tied inside goes along.
        c.Ed.PlaceDrawing(c.S, group, Put(c.S, 300, 200, 500, 300), true);
        c.Ed.TurnDrawing(c.S, Named(c.S, "Csoport 5"), 50, false, true, Put(c.S, 300, 200, 300, 500));
        var turned = Places(c.S);
        Assert.Null(c.Ed.WhyNotUngrouped(c.S, Named(c.S, "Csoport 5")));
        var made = c.Ed.UngroupShape(c.S, Named(c.S, "Csoport 5"));
        Assert.Equal((3, 4), (made.Count, Drawing.Of(c.S).Count));
        Assert.True(Far(turned, Places(c.S)) < 2, "apart");
        c.Ed.GroupShapes(c.S, [.. made.Select(i => Drawing.Of(c.S).Single(d => d.Index == i))]);
        Assert.True(Far(turned, Places(c.S)) < 2, "together again");
        PreservationTests.AssertValid(XlsxWriter.Write(c.Book));
        for (var i = 0; i < 5; i++)
        {
            c.Book.History.Undo();
        }
        Assert.True(file.AsSpan().SequenceEqual(Bytes(c.S)));
    }

    /// <summary>What is printed and what is not would become the same in one group, and what somebody has locked stays by itself.</summary>
    [Fact]
    public void WhatWouldChangeByItIsNotPutTogether()
    {
        var c = New();
        Shape(c, "rect", 100, 100);
        Shape(c, "ellipse", 400, 300);
        var package = c.Book.Package!;
        var part = package.RelOfKind(c.S.Part!, "drawing")!.Target;
        void Change(Action<XElement> change)
        {
            var root = package.Xml(part)!;
            change(root);
            package.Set(part, root);
        }
        Change(r => r.Descendants().First(e => e.Name.LocalName == "clientData").SetAttributeValue("fPrintsWithSheet", 0));
        Assert.Equal("refused.groupPrints", Assert.Throws<EditRefusedException>(() => c.Ed.GroupShapes(c.S, Drawing.Of(c.S))).Key);
        Change(r => r.Descendants().First(e => e.Name.LocalName == "clientData").SetAttributeValue("fPrintsWithSheet", null));
        Change(r => r.Descendants().First(e => e.Name.LocalName == "cNvSpPr").Add(new XElement(A + "spLocks", new XAttribute("noGrp", 1))));
        Assert.Equal(["group.not.other", null], c.Ed.WhyNotGrouped(c.S, Drawing.Of(c.S)));
        Assert.Equal("refused.group.not.other", Assert.Throws<EditRefusedException>(() => c.Ed.GroupShapes(c.S, Drawing.Of(c.S))).Key);
        Assert.Equal(2, Drawing.Of(c.S).Count);
    }

    /// <summary>A frame, of a chart or of a diagram of Excel, cannot lie turned on a sheet by itself: in a turned group it stays.</summary>
    [Fact]
    public void AFrameInATurnedGroupStays()
    {
        var c = new Calc(XlsxReader.Read(Sample()["smart-03.xlsx"], Hu));
        c.Ed.Layout = new PlainLayout();
        c.Ed.TurnDrawing(c.S, Named(c.S, "g"), 30, false, false, Put(c.S, 200, 200, 700, 320));
        Assert.Equal("refused.ungroup.not.turned", Assert.Throws<EditRefusedException>(() => c.Ed.UngroupShape(c.S, Named(c.S, "g"))).Key);
        c.Ed.TurnDrawing(c.S, Named(c.S, "g"), 0, false, false, Put(c.S, 200, 200, 700, 320));
        Assert.Equal(2, c.Ed.UngroupShape(c.S, Named(c.S, "g")).Count);
    }

    /// <summary>Taken apart here, the groups of Excel lie where Excel itself lays their parts.</summary>
    [Fact]
    public void GroupsComeApartAsInExcel()
    {
        var sample = Sample();
        for (var i = 1; i <= 8; i++)
        {
            Sheet Open(string name) => XlsxReader.Read(sample[name], Hu).Sheets[0];
            var s = Open($"groups-0{i}.xlsx");
            var before = Places(s);
            var editor = new Editor(s.Book) { Layout = new PlainLayout() };
            editor.UngroupShape(s, Named(s, "g"));
            Assert.True(Far(before, Places(s)) < 3, $"groups-0{i}: moved");
            PreservationTests.AssertValid(XlsxWriter.Write(s.Book));
            var (ours, theirs) = (Seen(s).ToDictionary(x => x.Name, x => x.Shape), Seen(Open($"groups-0{i}-apart.xlsx")).ToDictionary(x => x.Name, x => x.Shape));
            Assert.Equal(theirs.Keys.Order(), ours.Keys.Order());
            foreach (var (name, p) in ours)
            {
                var q = theirs[name];
                if (i == 7 && name is ("a" or "b"))
                {
                    // A group that looks far out above the sheet Excel makes smaller when it lies there by itself; here it stays as it was.
                    continue;
                }
                Assert.True(Math.Abs(p.Box.Middle.X - q.Box.Middle.X) < 1.6 * Dot && Math.Abs(p.Box.Middle.Y - q.Box.Middle.Y) < 1.6 * Dot && Math.Abs(p.Box.Width - q.Box.Width) < 1.6 * Dot && Math.Abs(p.Box.Height - q.Box.Height) < 1.6 * Dot, $"groups-0{i}, {name}: {p.Box} {q.Box}");
                Assert.Equal((Math.Round(q.Turn, 2) % 360, q.FlipX, q.FlipY), (Math.Round(((p.Turn % 360) + 360) % 360, 2) % 360, p.FlipX, p.FlipY));
            }
        }
    }

    /// <summary>
    /// In a group that is stretched a tied line is stretched as well and not laid anew, so it may end beside a shape whose places do not go along evenly (an arrow, a turned one).
    /// Nor does it move when the group is taken apart: only when a shape it is tied to does. All this is so in Excel, and to the dot.
    /// </summary>
    [Fact]
    public void ALineInAStretchedGroupIsAsInExcel()
    {
        var sample = Sample();
        var told = System.Text.Encoding.UTF8.GetString(sample["stretch.txt"]).Split('\n').Where(l => l.StartsWith("l | at", StringComparison.Ordinal)).Select(l => l.Split(' ')[3..7].Select(n => double.Parse(n, System.Globalization.CultureInfo.InvariantCulture) * 12_700).ToArray()).Chunk(2).ToList();
        Assert.Equal(10, told.Count);
        var gaps = 0;
        for (var i = 1; i <= 10; i++)
        {
            Sheet Open(string name) => XlsxReader.Read(sample[name], Hu).Sheets[0];
            static double Gap(Sheet s)
            {
                var line = Seen(s).Single(x => x.Name == "l").Shape;
                var at = Seen(s).Single(x => x.Name == "a").Shape.Sites[line.Part.Begin!.Value.Site].At;
                return Math.Max(Math.Abs(at.X - line.Ends.Begin.X), Math.Abs(at.Y - line.Ends.Begin.Y)) / Dot;
            }
            void Same(Sheet s, double[] box, string what)
            {
                var seen = Seen(s).Single(x => x.Name == "l").Shape.Box;
                var ours = new[] { seen.X, seen.Y, seen.Width, seen.Height };
                Assert.True(ours.Zip(box).All(x => Math.Abs(x.First - x.Second) < 1.6 * Dot), $"stretch-{i:00} {what}: {string.Join(" ", ours.Select(n => $"{n / Dot:0.#}"))} here, {string.Join(" ", box.Select(n => $"{n / Dot:0.#}"))} in Excel");
            }
            var s = Open($"stretch-{i:00}.xlsx");
            var editor = new Editor(s.Book) { Layout = new PlainLayout() };
            var before = Places(s);
            gaps += Gap(s) > 5 ? 1 : 0;
            Same(s, told[i - 1][0], "together");
            editor.UngroupShape(s, Named(s, "g"));
            Assert.True(Far(before, Places(s)) < 3);
            Same(s, told[i - 1][0], "apart");
            // Moved, a shape takes its line along again.
            var b = Named(s, "b");
            var box = new PlainLayout().BoxesOf(s, [b])[0];
            editor.PlaceDrawing(s, b, new PlainLayout().PlaceOf(s, (box.X + (10 * 12_700), box.Y), (box.Width, box.Height)), false);
            Same(s, told[i - 1][1], "moved");
            Assert.True(Gap(s) < 1.6, $"stretch-{i:00}: {Gap(s)}");
        }
        Assert.True(gaps >= 4, $"{gaps}");
    }

    public static TheoryData<int> Seeds() => [.. Enumerable.Range(0, 12)];

    /// <summary>Groups within groups, turned, mirrored and stretched anyhow: apart and together again everything is where it was.</summary>
    [Theory]
    [MemberData(nameof(Seeds))]
    public void AnyGroupComesApartWithoutMoving(int seed)
    {
        var random = new Random(4700 + seed);
        var c = New();
        for (var i = 0; i < 9; i++)
        {
            Shape(c, new[] { "rect", "rightArrow", "triangle", "ellipse", "line" }[random.Next(5)], 900 + random.Next(500), 900 + random.Next(500), 20 + random.Next(200), 20 + random.Next(150));
            var d = Drawing.Of(c.S)[^1];
            var box = new PlainLayout().BoxesOf(c.S, [d])[0];
            c.Ed.TurnDrawing(c.S, d, random.Next(360), random.Next(2) == 0, random.Next(2) == 0, new PlainLayout().PlaceOf(c.S, (box.X, box.Y), (box.Width, box.Height)));
        }
        var groups = new Stack<string>();
        for (var i = 0; i < 4; i++)
        {
            var all = Drawing.Of(c.S);
            var some = all.OrderBy(_ => random.Next()).Take(Math.Min(all.Count, 2 + random.Next(3))).ToList();
            if (some.Count < 2)
            {
                break;
            }
            var before = Places(c.S);
            var index = c.Ed.GroupShapes(c.S, some);
            Assert.True(Far(before, Places(c.S)) < 3, $"together {i}: {Far(before, Places(c.S))}: {string.Join("; ", some.Select(d => d.Name))}");
            var g = Drawing.Of(c.S).Single(d => d.Index == index);
            groups.Push(g.Name);
            var box = new PlainLayout().BoxesOf(c.S, [g])[0];
            c.Ed.TurnDrawing(c.S, g, random.Next(4) == 0 ? 90 : random.Next(360), random.Next(2) == 0, random.Next(2) == 0, new PlainLayout().PlaceOf(c.S, (box.X, box.Y), (box.Width * (0.5 + random.NextDouble()), box.Height * (0.5 + random.NextDouble()))));
        }
        PreservationTests.AssertValid(XlsxWriter.Write(c.Book));
        while (groups.Count > 0)
        {
            var name = groups.Pop();
            if (!Drawing.Of(c.S).Exists(d => d.Name == name))
            {
                continue;
            }
            var before = Places(c.S);
            var made = c.Ed.UngroupShape(c.S, Named(c.S, name));
            Assert.True(Far(before, Places(c.S)) < 4, name + " apart");
            c.Ed.GroupShapes(c.S, [.. made.Select(i => Drawing.Of(c.S).Single(d => d.Index == i))]);
            Assert.True(Far(before, Places(c.S)) < 4, name + " together again");
            c.Book.History.Undo();
        }
        PreservationTests.AssertValid(XlsxWriter.Write(c.Book));
    }

    [Fact]
    public void LinesKeepToAShapeInAGroup()
    {
        var c = New();
        string? said = null;
        c.Ed.Said += (key, _) => said = key;
        int a = Shape(c, "rect", 100, 100), b = Shape(c, "rect", 400, 300), d = Shape(c, "rect", 700, 100);
        c.Ed.ConnectShapes(c.S, "straightConnector1", LineEnd.On(a), LineEnd.On(d));
        c.Ed.ConnectShapes(c.S, "straightConnector1", LineEnd.On(a), LineEnd.On(b));
        c.Ed.GroupShapes(c.S, [Named(c.S, "Alakzat 1"), Named(c.S, "Alakzat 2")]);
        Assert.Equal((4, null), (Tied(c.S), said));
        var g = Drawing.Of(c.S).Single(x => x.Name.StartsWith("Csoport", StringComparison.Ordinal));
        c.Ed.TurnDrawing(c.S, g, 40, false, false, Put(c.S, 200, 200, 420, 260));
        Assert.Equal(4, Tied(c.S));
        // A line that goes into the group without the other shape lets go of it, and the program says so.
        c.Ed.GroupShapes(c.S, [Named(c.S, g.Name), Named(c.S, "Vonal 4")]);
        Assert.Equal((3, "note.lineInGroup"), (Tied(c.S), said));
        PreservationTests.AssertValid(XlsxWriter.Write(c.Book));
        c.Ed.PlaceDrawing(c.S, Named(c.S, "Alakzat 3"), Put(c.S, 700, 500, 120, 60), false);
        Assert.Equal(3, Tied(c.S));
    }

    [Fact]
    public void WhatCannotBeInAGroupIsSaid()
    {
        var c = New();
        Shape(c, "rect", 100, 100);
        Shape(c, "rect", 400, 300);
        Assert.Equal("refused.groupFew", Assert.Throws<EditRefusedException>(() => c.Ed.GroupShapes(c.S, [Drawing.Of(c.S)[0]])).Key);
        Assert.Equal("refused.ungroup.not.group", Assert.Throws<EditRefusedException>(() => c.Ed.UngroupShape(c.S, Drawing.Of(c.S)[0])).Key);
        var index = c.Ed.GroupShapes(c.S, Drawing.Of(c.S));
        // Shadows of the whole, locks, and what this program does not know stay whole.
        var change = new (string Key, Action<XElement> Do)[]
        {
            ("refused.ungroup.not.effects", g => g.Elements().ElementAt(1).Add(new XElement(A + "effectLst", new XElement(A + "outerShdw", new XElement(A + "srgbClr", new XAttribute("val", "000000")))))),
            ("refused.ungroup.not.locked", g => g.Descendants().First(e => e.Name.LocalName == "cNvGrpSpPr").Add(new XElement(A + "grpSpLocks", new XAttribute("noUngrp", 1)))),
            ("refused.ungroup.not.holds", g => g.Add(new XElement(g.Name.Namespace + "contentPart"))),
        };
        foreach (var (key, act) in change)
        {
            var package = c.Book.Package!.Clone();
            var part = package.RelOfKind(c.S.Part!, "drawing")!.Target;
            var root = package.Xml(part)!;
            act(Drawing.Content(Drawing.Anchors(root).ElementAt(index))!);
            package.Set(part, root);
            c.Book.History.Run("test", () => c.Book.SetPackage(package));
            var file = Bytes(c.S);
            Assert.Equal(key, Assert.Throws<EditRefusedException>(() => c.Ed.UngroupShape(c.S, Drawing.Of(c.S).Single(d => d.Index == index))).Key);
            Assert.True(file.AsSpan().SequenceEqual(Bytes(c.S)));
            c.Book.History.Undo();
        }
        // A part that would lie beyond the sheet altogether.
        c.Ed.TurnDrawing(c.S, Drawing.Of(c.S)[index], 0, false, false, Put(c.S, 0, 0, 1420, 60));
        c.Ed.TurnDrawing(c.S, Drawing.Of(c.S)[index], 30, false, false, Put(c.S, 0, 0, 1420, 60));
        Assert.Equal("refused.ungroup.not.edge", Assert.Throws<EditRefusedException>(() => c.Ed.UngroupShape(c.S, Drawing.Of(c.S)[index])).Key);
    }

    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";

    /// <summary>"The filling of the group" is that of each of its shapes when there is no group any more.</summary>
    [Fact]
    public void TheFillingOfTheGroupStays()
    {
        var c = New();
        Shape(c, "rect", 100, 100);
        Shape(c, "rect", 400, 300);
        var index = c.Ed.GroupShapes(c.S, Drawing.Of(c.S));
        var package = c.Book.Package!.Clone();
        var part = package.RelOfKind(c.S.Part!, "drawing")!.Target;
        var root = package.Xml(part)!;
        var group = Drawing.Content(Drawing.Anchors(root).ElementAt(index))!;
        group.Elements().ElementAt(1).Add(new XElement(A + "solidFill", new XElement(A + "srgbClr", new XAttribute("val", "12AB34"))));
        foreach (var p in group.Descendants().Where(e => e.Name.LocalName == "spPr").ToList())
        {
            p.Add(new XElement(A + "grpFill"));
        }
        package.Set(part, root);
        c.Book.History.Run("test", () => c.Book.SetPackage(package));
        ShapeFill?[] Fills() => [.. Drawing.Of(c.S) is var d ? ShapePicture.Of(c.S, d).Values.SelectMany(p => p.In(new ShapeBox(0, 0, 10, 10))).Select(p => p.Part.Fill) : []];
        var before = Fills();
        Assert.All(before, f => Assert.Equal(new PlainFill(new Ink(new Rgb(0x12AB34))), f));
        c.Ed.UngroupShape(c.S, Drawing.Of(c.S)[0]);
        Assert.Equal(before, Fills());
        PreservationTests.AssertValid(XlsxWriter.Write(c.Book));
    }

    // ---- Files that mean no good ----

    /// <summary>Measured by itself: other tests at the same time would be measured, too.</summary>
    [Trait("Category", "Speed")]
    [Collection(nameof(SpeedTests))]
    public class Speed
    {
        [Fact]
        public void FilesThatMeanNoGoodDoNoHarm()
        {
            var c = New();
            int a = Shape(c, "rect", 100, 100), b = Shape(c, "rect", 400, 300);
            c.Ed.ConnectShapes(c.S, "bentConnector3", LineEnd.On(a), LineEnd.On(b));
            var package = c.Book.Package!.Clone();
            var part = package.RelOfKind(c.S.Part!, "drawing")!.Target;
            var root = package.Xml(part)!;
            var anchors = Drawing.Anchors(root).ToList();
            var x = root.Name.Namespace;
            // Groups within groups, as deep as a file may be; each a thousand times as large as the one around it.
            var inner = new XElement(Drawing.Content(anchors[0])!);
            for (var i = 0; i < 280; i++)
            {
                inner = new XElement(x + "grpSp", new XElement(x + "nvGrpSpPr", new XElement(x + "cNvPr", new XAttribute("id", 1000 + i), new XAttribute("name", "g" + i)), new XElement(x + "cNvGrpSpPr")),
                    new XElement(x + "grpSpPr", new XElement(A + "xfrm", new XAttribute("rot", 3_000_000), new XElement(A + "off", new XAttribute("x", 0), new XAttribute("y", 0)), new XElement(A + "ext", new XAttribute("cx", 9e15), new XAttribute("cy", 9e15)), new XElement(A + "chOff", new XAttribute("x", -9e15), new XAttribute("y", 9e15)), new XElement(A + "chExt", new XAttribute("cx", 1), new XAttribute("cy", 1)))), inner);
            }
            Drawing.Content(anchors[0])!.ReplaceWith(inner);
            // A line that is tied to itself, two that are tied to each other, and one to a place there is not.
            var line = anchors[2];
            XElement Line(int id, string begin, string end, string site)
            {
                var other = new XElement(line);
                other.Descendants().First(e => e.Name.LocalName == "cNvPr").ReplaceAttributes(new XAttribute("id", id), new XAttribute("name", "l" + id));
                other.Descendants().First(e => e.Name.LocalName == "stCxn").ReplaceAttributes(new XAttribute("id", begin), new XAttribute("idx", site));
                other.Descendants().First(e => e.Name.LocalName == "endCxn").ReplaceAttributes(new XAttribute("id", end), new XAttribute("idx", site));
                return other;
            }
            root.Add(Line(50, "50", "50", "0"), Line(51, "52", "52", "1"), Line(52, "51", "51", "2"), Line(53, "2", "3", "4000000000"), Line(54, "2", "3", "77"), Line(55, "-3", "x", "-1"), Line(56, "4", "2", "0"));
            // Many lines at the end of the sheet, with a box that goes on for ever.
            for (var i = 0; i < 1500; i++)
            {
                var far = Line(2000 + i, "3", "2", "1");
                far.Elements().First(e => e.Name.LocalName == "to").ReplaceNodes(new XElement(x + "col", 16383), new XElement(x + "colOff", 99999999999), new XElement(x + "row", 1048575), new XElement(x + "rowOff", 99999999999));
                root.Add(far);
            }
            package.Set(part, root);
            c.Book.History.Run("test", () => c.Book.SetPackage(package));
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var times = new List<string>();
            void Time(string what) => times.Add($"{what} {watch.ElapsedMilliseconds}");
            c.Ed.PlaceDrawing(c.S, Named(c.S, "Alakzat 2"), Put(c.S, 700, 500, 120, 60), false);
            Time("moved");
            c.Ed.InsertRows(c.S, 3, 2);
            Time("rows");
            c.Ed.HideRows(c.S, 5, 8, true);
            Time("hidden");
            c["A1"] = "1";
            Time("typed");
            Assert.NotEmpty(c.Ed.TieTargets(c.S));
            Time("asked");
            var deep = Named(c.S, "g279");
            for (var i = 0; i < 3; i++)
            {
                try
                {
                    c.Ed.UngroupShape(c.S, deep);
                    deep = Drawing.Of(c.S).Single(d => d.Name == "g" + (278 - i));
                }
                catch (EditRefusedException e)
                {
                    Assert.StartsWith("refused.", e.Key, StringComparison.Ordinal);
                    break;
                }
            }
            Time("apart");
            c.Ed.DeleteDrawing(c.S, Named(c.S, "Alakzat 2"));
            Time("deleted");
            while (c.Book.History.CanUndo)
            {
                c.Book.History.Undo();
            }
            Time("undone");
            Assert.True(watch.Elapsed.TotalSeconds < 15, string.Join("; ", times));
        }
    }
}
