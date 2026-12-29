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

/// <summary>Diagrams that are made of a list of words, and the program's own icons.</summary>
public class DiagramTests
{
    private const double Dot = 9525;

    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";

    private static Drawing One(Sheet s) => Drawing.Of(s).Single();

    /// <summary>The words of every box, by the name of the box.</summary>
    private static Dictionary<string, string> Words(Sheet s) => ShapePicture.Of(s, Drawing.Of(s)).Values.SelectMany(p => p.In(new ShapeBox(0, 0, 100, 100))).Where(p => p.Part.Name.StartsWith("MatrixItem", StringComparison.Ordinal)).ToDictionary(p => p.Part.Name, p => p.Part.Text!.Plain);

    [Theory]
    [InlineData("Alma\nKörte", "0 Alma/0 Körte")]
    [InlineData("  Alma  \n\n - piros\n-- nagyon\nKörte", "0 Alma/1 piros/2 nagyon/0 Körte")]
    [InlineData("-5 fok\n- hideg", "0 -5 fok/1 hideg")]
    [InlineData("- semmi alatt\n--- ugrik", "0 semmi alatt/1 ugrik")]
    [InlineData("'- kötőjeles\n''idézett'\n- '- alatta", "0 - kötőjeles/0 'idézett'/1 - alatta")]
    [InlineData("---\n-\n- ", "0 ---/0 -/0 -")]
    [InlineData("\n  \n", "")]
    public void AListIsReadAsItIsMeant(string typed, string expected)
    {
        var items = DiagramText.Read(typed);
        Assert.Equal(expected, string.Join("/", items.Select(i => i.Level + " " + i.Text)));
        Assert.Equal(items, DiagramText.Read(DiagramText.Write(items)));
    }

    private static string AnyList(Random random, int most = 25)
    {
        string[] words = ["Nagymama", "Péter", "- kötőjel", "'idézet", "Szállítás két napon belül, ha minden rendben megy", "1,5 kg", "x", "Megrendelés", "Ügyfélszolgálat és panaszkezelés", "漢字", "a\u00ADb", "https://pelda.hu/egy-nagyon-hosszu-cim-amit-nem-lehet-eltorni-sehol", "–", "A&B <c>"];
        var level = 0;
        return DiagramText.Write(Enumerable.Range(0, 1 + random.Next(most)).Select(i => new DiagramItem(level = i == 0 ? 0 : random.Next(Math.Min(level + 2, 5)), words[random.Next(words.Length)])).ToList());
    }

    public static TheoryData<int> Seeds() => [.. Enumerable.Range(0, 10)];

    /// <summary>Whatever the list is like: nothing is lost, no box covers another one, and laid out again in its own box it is as it was.</summary>
    [Theory]
    [MemberData(nameof(Seeds))]
    public void AnyListBecomesADiagram(int seed)
    {
        var random = new Random(4747 + seed);
        for (var round = 0; round < 10; round++)
        {
            var c = New();
            var list = AnyList(random);
            var form = new DiagramForm((DiagramKind)random.Next(5), (DiagramColors)random.Next(3), random.Next(3) == 0 ? 12 + random.Next(10) : 0);
            c.Ed.AddDiagram(c.S, form, list, Put(c.S, 30, 40, 200 + random.Next(900), 80 + random.Next(600)));
            var what = $"{form}\n{list}";
            var (now, back) = c.Ed.DiagramOf(c.S, One(c.S))!.Value;
            Assert.Equal((form, list), (now, back));
            var seen = Seen(c.S);
            var boxes = seen.Where(x => x.Name.StartsWith("MatrixItem", StringComparison.Ordinal)).Select(x => (x.Name, x.Shape.Box)).ToList();
            foreach (var (name, a) in boxes)
            {
                Assert.True(a.Width > 20 * Dot && a.Height > 10 * Dot && double.IsFinite(a.X), what);
                foreach (var (other, b) in boxes.Where(b => string.CompareOrdinal(b.Name, name) > 0))
                {
                    Assert.False(a.X < b.X + b.Width - Dot && b.X < a.X + a.Width - Dot && a.Y < b.Y + b.Height - Dot && b.Y < a.Y + a.Height - Dot, $"{name} covers {other}: {a} {b}\n{what}");
                }
            }
            if (form.Kind == DiagramKind.Tree)
            {
                Assert.Equal(2 * DiagramText.Read(list).Count(i => i.Level > 0), Tied(c.S));
            }
            var frame = new PlainLayout().BoxesOf(c.S, [One(c.S)])[0];
            Assert.True(Math.Abs(frame.X - (30 * Dot)) < 2 && Math.Abs(frame.Y - (40 * Dot)) < 2, what);
            Assert.True(boxes.TrueForAll(b => b.Box.X >= frame.X - 9 && b.Box.X + b.Box.Width <= frame.X + frame.Width + 9 && b.Box.Y + b.Box.Height <= frame.Y + frame.Height + 9), what);
            var saved = XlsxWriter.Write(c.Book);
            PreservationTests.AssertValid(saved);
            var again = XlsxReader.Read(saved, Hu);
            Assert.Equal((form, list), new Editor(again).DiagramOf(again.Sheets[0], One(again.Sheets[0]))!.Value);
            // Another kind and back: the words are the same, and all of them are there.
            var other2 = form with { Kind = (DiagramKind)(((int)form.Kind + 1 + random.Next(4)) % 5) };
            c.Ed.ChangeDiagram(c.S, One(c.S), other2, null);
            Assert.Equal((other2, list), c.Ed.DiagramOf(c.S, One(c.S))!.Value);
            PreservationTests.AssertValid(XlsxWriter.Write(c.Book));
        }
    }

    [Fact]
    public void AListIsChangedAndTheRestStays()
    {
        var c = New();
        c.Ed.AddDiagram(c.S, new DiagramForm(DiagramKind.Process), "Rendelés\nCsomagolás\nSzállítás", Put(c.S, 100, 100, 600, 200));
        // Somebody colours one box and its letters in Excel.
        void Colour(string box, string fill, string letters) => Change(c, group =>
        {
            var shape = group.Descendants().First(e => e.Name.LocalName == "sp" && e.Descendants().Any(x => (string?)x.Attribute("name") == box));
            shape.Descendants().First(e => e.Name.LocalName == "spPr").Elements().First(e => e.Name.LocalName == "solidFill").ReplaceNodes(new XElement(A + "srgbClr", new XAttribute("val", fill)));
            shape.Descendants().First(e => e.Name.LocalName == "rPr").Elements().First(e => e.Name.LocalName == "solidFill").ReplaceNodes(new XElement(A + "srgbClr", new XAttribute("val", letters)));
        });
        Colour("MatrixItem:2", "AA0011", "00FF00");
        (Rgb? Fill, Rgb Letters) Look(string words) => ShapePicture.Of(c.S, Drawing.Of(c.S)).Values.SelectMany(p => p.In(new ShapeBox(0, 0, 100, 100))).Single(p => p.Part.Text?.Plain == words).Part is var p ? ((p.Fill as PlainFill)?.Ink.Color, p.Text!.Paragraphs[0].Runs[0].Ink.Color) : default;
        var usual = Look("Rendelés");
        Assert.Equal((new Rgb(0xAA0011), new Rgb(0x00FF00)), Look("Csomagolás"));
        c.Ed.ChangeDiagram(c.S, One(c.S), null, "Kezdet\nRendelés\nCsomagolás\nFizetés\nSzállítás\nKöszönet");
        Assert.Equal((new Rgb(0xAA0011), new Rgb(0x00FF00)), Look("Csomagolás"));
        Assert.Equal((usual, usual, usual), (Look("Kezdet"), Look("Rendelés"), Look("Szállítás")));
        Assert.Equal(["Kezdet", "Rendelés", "Csomagolás", "Fizetés", "Szállítás", "Köszönet"], Words(c.S).OrderBy(w => w.Key).Select(w => w.Value));
        // The word itself is changed: the box in its place keeps its look.
        c.Ed.ChangeDiagram(c.S, One(c.S), null, "Kezdet\nRendelés\nBecsomagolás\nFizetés\nSzállítás\nKöszönet");
        Assert.Equal(new Rgb(0xAA0011), Look("Becsomagolás").Fill);
        var file = Bytes(c.S);
        // The same list and the same form again: nothing happens.
        var package = c.Book.Package;
        c.Ed.ChangeDiagram(c.S, One(c.S), new DiagramForm(DiagramKind.Process), "Kezdet\nRendelés\nBecsomagolás\nFizetés\nSzállítás\nKöszönet");
        Assert.Same(package, c.Book.Package);
        c.Ed.ChangeDiagram(c.S, One(c.S), new DiagramForm(DiagramKind.List, DiagramColors.Many, 20), "Egy");
        Assert.Equal("Egy", Assert.Single(Words(c.S)).Value);
        c.Book.History.Undo();
        Assert.True(file.AsSpan().SequenceEqual(Bytes(c.S)));
        Assert.Equal("refused.diagramEmpty", Assert.Throws<EditRefusedException>(() => c.Ed.ChangeDiagram(c.S, One(c.S), null, " \n ")).Key);
        Assert.Equal("refused.diagramLong", Assert.Throws<EditRefusedException>(() => c.Ed.ChangeDiagram(c.S, One(c.S), null, string.Join("\n", Enumerable.Range(0, 121)))).Key);
    }

    /// <summary>Does something to the group in the file, as another program would.</summary>
    private static void Change(Calc c, Action<XElement> act)
    {
        var package = c.Book.Package!.Clone();
        var part = package.RelOfKind(c.S.Part!, "drawing")!.Target;
        var root = package.Xml(part)!;
        act(Drawing.Content(Drawing.Anchors(root).First())!);
        package.Set(part, root);
        c.Book.History.Run("test", () => c.Book.SetPackage(package));
    }

    /// <summary>What was written on the boxes in Excel is in the list; what was put in by hand makes it a group like any other.</summary>
    [Fact]
    public void WhatExcelHasChangedIsNotLost()
    {
        var c = New();
        c.Ed.AddDiagram(c.S, new DiagramForm(DiagramKind.List), "Alma\n- piros\nKörte", Put(c.S, 100, 100, 600, 200));
        XElement Paragraph(string text, int level) => new(A + "p", level > 0 ? new XElement(A + "pPr", new XAttribute("lvl", level)) : null, new XElement(A + "r", new XElement(A + "rPr"), new XElement(A + "t", text)));
        Change(c, g => g.Descendants().Last(e => e.Name.LocalName == "txBody").Add(Paragraph("második sor", 0), Paragraph("alatta", 1)));
        Assert.Equal("Alma\n- piros\nKörte↵második sor\n- alatta", c.Ed.DiagramOf(c.S, One(c.S))!.Value.List);
        c.Ed.ChangeDiagram(c.S, One(c.S), null, "Alma\n- piros\nKörte↵második sor\n- alatta\nSzilva");
        Assert.Contains("Körte\nmásodik sor\nalatta", Words(c.S).Values);
        // A box that was deleted there is not in the list any more.
        Change(c, g => g.Elements().First(e => e.Name.LocalName == "sp").Remove());
        Assert.Equal("Körte↵második sor\n- alatta\nSzilva", c.Ed.DiagramOf(c.S, One(c.S))!.Value.List);
        // Emptied, it is gone as well.
        Change(c, g => g.Descendants().Last(e => e.Name.LocalName == "txBody").Elements().Where(e => e.Name.LocalName == "p").ToList().ForEach(p => p.ReplaceNodes()));
        Assert.Equal("Körte↵második sor\n- alatta", c.Ed.DiagramOf(c.S, One(c.S))!.Value.List);
        Change(c, g =>
        {
            var other = new XElement(g.Elements().First(e => e.Name.LocalName == "sp"));
            other.Descendants().First(e => e.Name.LocalName == "cNvPr").ReplaceAttributes(new XAttribute("id", 77), new XAttribute("name", "Kézzel"));
            g.Add(other);
        });
        Assert.Null(c.Ed.DiagramOf(c.S, One(c.S)));
        var file = Bytes(c.S);
        Assert.Equal("refused.diagramOther", Assert.Throws<EditRefusedException>(() => c.Ed.ChangeDiagram(c.S, One(c.S), new DiagramForm(DiagramKind.Tree), null)).Key);
        Assert.True(file.AsSpan().SequenceEqual(Bytes(c.S)));
        // Sized it is only stretched, like any group.
        c.Ed.PlaceDrawing(c.S, One(c.S), Put(c.S, 100, 100, 300, 300), true);
        Assert.Contains(Seen(c.S), x => x.Name == "Kézzel");
        c.Ed.UngroupShape(c.S, One(c.S));
        Assert.DoesNotContain(Drawing.Of(c.S), d => d.Name.StartsWith("Matrix", StringComparison.Ordinal));
        PreservationTests.AssertValid(XlsxWriter.Write(c.Book));
    }

    [Fact]
    public void ADiagramIsSizedAndTurnedAsAWhole()
    {
        var c = New();
        c.Ed.AddDiagram(c.S, new DiagramForm(DiagramKind.Tree), "Nagymama\n- Péter\n-- Anna\n-- Bence\n- Kati", Put(c.S, 200, 200, 600, 300));
        double Letters() => ShapePicture.Of(c.S, Drawing.Of(c.S)).Values.SelectMany(p => p.In(new ShapeBox(0, 0, 100, 100))).First(p => p.Part.Text?.Plain == "Anna").Part.Text!.Paragraphs[0].Runs[0].Size;
        var before = Letters();
        c.Ed.PlaceDrawing(c.S, One(c.S), Put(c.S, 200, 200, 1200, 800), true);
        Assert.True(Letters() > before, "larger letters in a larger box");
        Assert.Equal(8, Tied(c.S));
        c.Ed.TurnDrawing(c.S, One(c.S), 90, false, false, Put(c.S, 300, 200, 800, 1200));
        c.Ed.ChangeDiagram(c.S, One(c.S), null, "Nagymama\n- Péter\n-- Anna\n-- Bence\n-- Dani\n- Kati");
        Assert.All(Seen(c.S).Where(x => x.Name.StartsWith("MatrixItem", StringComparison.Ordinal)), x => Assert.Equal(90, x.Shape.Turn, 3));
        Assert.Equal(10, Tied(c.S));
        PreservationTests.AssertValid(XlsxWriter.Write(c.Book));
        // Copied it is a diagram of its own.
        c.Ed.PasteShape(c.Ed.CopyShape(c.S, One(c.S)), c.S, Put(c.S, 1500, 200, 800, 1200));
        Assert.Equal(20, Tied(c.S));
        Assert.All(Drawing.Of(c.S), d => Assert.NotNull(c.Ed.DiagramOf(c.S, d)));
        Assert.Equal(2, Drawing.Of(c.S).Select(d => d.Name).Distinct().Count());
    }

    /// <summary>The words can be read on their boxes, whatever the colours of the workbook are.</summary>
    [Fact]
    public void TheWordsCanBeReadOnEveryColour()
    {
        foreach (var kind in Enum.GetValues<DiagramKind>())
        {
            foreach (var colors in Enum.GetValues<DiagramColors>())
            {
                var c = New();
                c.Ed.AddDiagram(c.S, new DiagramForm(kind, colors), "Egy\nKettő\n- alatta\n-- még lejjebb\nHárom\nNégy\nÖt\nHat\nHét", Put(c.S, 200, 200, 900, 500));
                foreach (var p in ShapePicture.Of(c.S, Drawing.Of(c.S)).Values.SelectMany(p => p.In(new ShapeBox(0, 0, 100, 100))).Where(p => p.Part.Text?.Plain.Length > 0))
                {
                    var back = Assert.IsType<PlainFill>(p.Part.Fill).Ink.Color;
                    Assert.All(p.Part.Text!.Paragraphs.SelectMany(x => x.Runs), r => Assert.True(Diagram.Contrast(back, r.Ink.Color) >= 4.5, $"{kind} {colors}: {r.Ink.Color} on {back}"));
                }
            }
        }
    }

    /// <summary>No word is cut in two: there is room for the longest one between two hyphens, however small the box is that was asked for. (The window test measures the real letters.)</summary>
    [Fact]
    public void NoWordIsCutInTwo()
    {
        foreach (var kind in Enum.GetValues<DiagramKind>())
        {
            foreach (var (width, height) in new[] { (620, 340), (200, 500), (900, 120) })
            {
                var c = New();
                c.Ed.AddDiagram(c.S, new DiagramForm(kind), "Folyószámlahitelkeret-túllépés\nÜgyfélszolgálatvezető\n- Szállítmányozás\nBér\nPénz\nEgy\nKettő", Put(c.S, 50, 50, width, height));
                var d = Assert.Single(Drawing.Of(c.S));
                var box = new PlainLayout().BoxesOf(c.S, [d])[0];
                foreach (var p in ShapePicture.Of(c.S, [d]).Values.Single().In(new ShapeBox(0, 0, box.Width / 12_700, box.Height / 12_700)).Where(p => p.Part.Text is { Plain.Length: > 0 }))
                {
                    foreach (var run in p.Part.Text!.Paragraphs.SelectMany(x => x.Runs))
                    {
                        var longest = run.Text.Split(' ', '-').Max(w => w.Length);
                        Assert.True(longest * run.Size * 0.5 <= p.Box.Width - 10, $"{kind} {width}x{height}: {run.Text} with {run.Size} in {p.Box.Width:0}");
                    }
                }
            }
        }
    }

    /// <summary>A file may have given out the highest number there is: what is new gets one that is free, and lines keep to their shapes.</summary>
    [Fact]
    public void NumbersNeverRunOut()
    {
        var c = New();
        Shape(c, "rect", 50, 50);
        var package = c.Book.Package!;
        var part = package.RelOfKind(c.S.Part!, "drawing")!.Target;
        var root = package.Xml(part)!;
        root.Descendants().Single(e => e.Name.LocalName == "cNvPr").SetAttributeValue("id", int.MaxValue);
        package.Set(part, root);
        c.Ed.AddDiagram(c.S, new DiagramForm(DiagramKind.Tree), "Fent\n- egyik\n- másik", Put(c.S, 300, 50, 500, 300));
        Shape(c, "ellipse", 50, 500);
        c.Ed.ConnectShapes(c.S, "straightConnector1", LineEnd.On(int.MaxValue), LineEnd.On(Drawing.Of(c.S)[^1].Id));
        c.Ed.GroupShapes(c.S, [.. Drawing.Of(c.S).Where(d => d.Id != int.MaxValue).TakeLast(2)]);
        var numbers = package.Xml(part) is not null ? c.Book.Package!.Xml(part)!.Descendants().Where(e => e.Name.LocalName == "cNvPr").Select(e => (int)e.Attribute("id")!).ToList() : [];
        Assert.True(numbers.Count == numbers.Distinct().Count() && numbers.TrueForAll(n => n > 0) && numbers.Count > 6);
        Assert.Equal(5, Tied(c.S));
        PreservationTests.AssertValid(XlsxWriter.Write(c.Book));
    }

    // ---- Icons ----

    [Fact]
    public void EveryIconIsAShapeLikeAnyOther()
    {
        var c = New();
        var names = ShapeIcons.Groups.SelectMany(g => g.Names).ToList();
        Assert.Equal(names.Count, names.Distinct().Count());
        for (var i = 0; i < names.Count; i++)
        {
            c.Ed.AddIcon(c.S, names[i], Put(c.S, 20 + (i % 10 * 110), 20 + (i / 10 * 110), 96, 96), "ez egy " + names[i], new ShapeDress { Fill = 0x336699 });
        }
        foreach (var book in new[] { c.Book, XlsxReader.Read(XlsxWriter.Write(c.Book), Hu) })
        {
            var s = book.Sheets[0];
            var (all, shapes) = (Drawing.Of(s), ShapePicture.Of(s, Drawing.Of(s)));
            Assert.Equal(names.Count, shapes.Count);
            for (var i = 0; i < names.Count; i++)
            {
                Assert.Equal(("ez egy " + names[i], true), (all[i].Description, all[i].CanChange));
                var part = shapes[all[i].Index];
                Assert.Equal((new PlainFill(new Ink(new Rgb(0x336699))), null, 4), (part.Fill, part.Line, part.SitesIn(96, 96).Count));
                var form = part.FormIn(100, 100)!;
                var points = form.Ways.SelectMany(w => w.Strokes).Where(x => x.Move != PenMove.Close).Select(x => x.End).ToList();
                // It fills its box, and looks out of it nowhere.
                Assert.True(points.TrueForAll(p => p is { X: >= -0.5 and <= 100.5, Y: >= -0.5 and <= 100.5 }), names[i]);
                Assert.True(points.Max(p => p.X) - points.Min(p => p.X) > 45 && points.Max(p => p.Y) - points.Min(p => p.Y) > 45, names[i]);
            }
        }
        PreservationTests.AssertValid(XlsxWriter.Write(c.Book));
        Assert.Equal("refused.shapeKind", Assert.Throws<EditRefusedException>(() => c.Ed.AddIcon(c.S, "../x", Put(c.S, 1, 1, 9, 9), "")).Key);
    }
}
