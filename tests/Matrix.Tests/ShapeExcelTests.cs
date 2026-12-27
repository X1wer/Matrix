// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Model;
using Matrix.Sheets.Shapes;
using Xunit;
using Xunit.Abstractions;

namespace Matrix.Tests;

/// <summary>The outlines of the ready-made shapes against those Excel 2024 draws: every kind in two sizes, the second time with other handles.</summary>
public class ShapeExcelTests(ITestOutputHelper output)
{
    /// <summary>What cannot be drawn: the file keeps it, and a box with its name stands there. None of them can be put in from the menus of Excel, but for the arrow that bends around.</summary>
    private static readonly string[] Unknown =
    [
        "circularArrow", "leftCircularArrow", "leftRightCircularArrow", "swooshArrow", "gear6", "gear9", "funnel", "cornerTabs", "squareTabs", "plaqueTabs",
    ];

    internal static IEnumerable<(string Name, double W, double H, List<(string, double)> Handles, List<(string Kind, List<List<Spot>> Lines)> Ways)> Sample()
    {
        using var zip = new ZipArchive(typeof(ShapeExcelTests).Assembly.GetManifestResourceStream("shapes-by-excel.zip")!);
        using var reader = new StreamReader(zip.GetEntry("shapes.txt")!.Open());
        static double N(string s) => double.Parse(s, CultureInfo.InvariantCulture);
        while (reader.ReadLine() is { } line)
        {
            var p = line.Split('|');
            var ways = new List<(string, List<List<Spot>>)>();
            foreach (var way in p[3].Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var colon = way.IndexOf(':');
                var strokes = new List<PenStroke>();
                Spot begin = default;
                var words = way[(colon + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                for (var i = 0; i < words.Length;)
                {
                    var kind = words[i][0];
                    Spot At(string s) => s.TrimStart('M', 'L', 'C').Split(',') is var xy ? new Spot(N(xy[0]), N(xy[1])) : default;
                    switch (kind)
                    {
                        case 'M': strokes.Add(new PenStroke(PenMove.To, begin = At(words[i++]))); break;
                        case 'L': strokes.Add(new PenStroke(PenMove.Line, At(words[i++]))); break;
                        case 'C': strokes.Add(new PenStroke(PenMove.Curve, At(words[i + 2]), At(words[i]), At(words[i + 1]))); i += 3; break;
                        default: strokes.Add(new PenStroke(PenMove.Close, begin)); i++; break;
                    }
                }
                ways.Add((way[..colon], Flat(strokes)));
            }
            yield return (p[0], N(p[1].Split(' ')[0]), N(p[1].Split(' ')[1]), [.. p[2].Split(',', StringSplitOptions.RemoveEmptyEntries).Select(h => (h.Split('=')[0], N(h.Split('=')[1])))], ways);
        }
    }

    /// <summary>Curves as many short lines.</summary>
    internal static List<List<Spot>> Flat(IReadOnlyList<PenStroke> strokes)
    {
        var all = new List<List<Spot>>();
        List<Spot>? now = null;
        foreach (var s in strokes)
        {
            if (s.Move == PenMove.To || now is null)
            {
                all.Add(now = [s.End]);
                continue;
            }
            if (s.Move == PenMove.Curve)
            {
                var a = now[^1];
                for (var i = 1; i < 24; i++)
                {
                    double t = i / 24.0, u = 1 - t;
                    now.Add(new Spot((u * u * u * a.X) + (3 * u * u * t * s.First.X) + (3 * u * t * t * s.Second.X) + (t * t * t * s.End.X), (u * u * u * a.Y) + (3 * u * u * t * s.First.Y) + (3 * u * t * t * s.Second.Y) + (t * t * t * s.End.Y)));
                }
            }
            now.Add(s.End);
        }
        return all;
    }

    /// <summary>How far the points of one drawing lie from the lines of another at most.</summary>
    internal static double Far(List<List<Spot>> from, List<List<Spot>> to)
    {
        double Off(Spot p)
        {
            var best = double.MaxValue;
            foreach (var line in to)
            {
                for (var i = 0; i < line.Count; i++)
                {
                    var (a, b) = (line[Math.Max(0, i - 1)], line[i]);
                    double dx = b.X - a.X, dy = b.Y - a.Y, l = (dx * dx) + (dy * dy), t = l == 0 ? 0 : Math.Clamp((((p.X - a.X) * dx) + ((p.Y - a.Y) * dy)) / l, 0, 1);
                    best = Math.Min(best, Math.Sqrt(Math.Pow(p.X - a.X - (t * dx), 2) + Math.Pow(p.Y - a.Y - (t * dy), 2)));
                }
            }
            return best;
        }
        return from.SelectMany(l => l).Select(Off).DefaultIfEmpty(0).Max();
    }

    [Fact]
    public void ShapesAreDrawnAsExcelDrawsThem()
    {
        var bad = new List<string>();
        var known = 0;
        foreach (var (name, w, h, handles, ways) in Sample())
        {
            if (ShapeGeometry.Of(name, handles, w, h) is not { } form)
            {
                if (!Unknown.Contains(name))
                {
                    bad.Add(name + ": not known");
                }
                continue;
            }
            known++;
            var ours = form.Ways.Where(x => x.HasLine).SelectMany(x => Flat(x.Strokes)).ToList();
            var theirs = ways.Where(x => x.Kind[0] == 'S').SelectMany(x => x.Lines).ToList();
            double a = Far(ours, theirs), b = Far(theirs, ours);
            // Excel counts in whole EMU and dots of 600 to the inch; half a point is less than its thinnest line.
            if (Math.Max(a, b) > 0.5)
            {
                bad.Add(string.Create(CultureInfo.InvariantCulture, $"{name} {w}x{h} [{string.Join(",", handles)}]: ours off by {a:0.00}, theirs by {b:0.00}"));
            }
        }
        foreach (var line in bad)
        {
            output.WriteLine(line);
        }
        Assert.Empty(bad);
        Assert.True(known > 300, known.ToString(CultureInfo.InvariantCulture));
    }

    // ---- Workbooks with shapes made by Excel ----

    internal static byte[] Workbook(string name)
    {
        using var zip = new ZipArchive(typeof(ShapeExcelTests).Assembly.GetManifestResourceStream("shapes-by-excel.zip")!);
        using var s = zip.GetEntry(name + ".xlsx")!.Open();
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    private static List<(Sheet Sheet, Drawing Drawing)> All(Workbook book) => [.. book.Sheets.SelectMany(s => Drawing.Of(s).Select(d => (s, d)))];

    /// <summary>Every one of them can be drawn, and saved again nothing about them has changed.</summary>
    [Theory]
    [InlineData("texts")]
    [InlineData("looks")]
    [InlineData("groups")]
    [InlineData("lines")]
    [InlineData("turned")]
    public void WhatExcelMadeIsSeenAndKept(string name)
    {
        var file = Workbook(name);
        var book = Open(file);
        Assert.Empty(book.Notices);
        var all = All(book);
        Assert.NotEmpty(all);
        foreach (var sheet in book.Sheets)
        {
            var drawn = ShapePicture.Of(sheet, Drawing.Of(sheet));
            Assert.All(Drawing.Of(sheet).Where(d => d.Kind == DrawingKind.Shape), d => Assert.True(drawn.ContainsKey(d.Index), $"{sheet.Name}: {d.Name}"));
            // So that the cells have to be written anew.
            new Editor(book).SetInput(sheet, 500, 0, "új");
        }
        var saved = XlsxWriter.Write(book);
        OoxmlPackage before = OoxmlPackage.Read(file), after = OoxmlPackage.Read(saved);
        foreach (var part in before.PartNames.Where(p => p.Contains("drawing", StringComparison.OrdinalIgnoreCase) || p.Contains("media", StringComparison.OrdinalIgnoreCase)))
        {
            Assert.True(before.Bytes(part).AsSpan().SequenceEqual(after.Bytes(part)), part);
        }
    }

    /// <summary>One shape after the other is changed in every way: the others stay exactly as they are, and so does what this program does not know about the one.</summary>
    [Theory]
    [InlineData("texts")]
    [InlineData("looks")]
    [InlineData("groups")]
    [InlineData("lines")]
    [InlineData("turned")]
    public void AChangeTouchesOnlyItsShape(string name)
    {
        var file = Workbook(name);
        var count = All(Open(file)).Count;
        var faults = ExcelChartTests.Faults(file, "read");
        for (var i = 0; i < count; i++)
        {
            var book = Open(file);
            var ed = new Editor(book);
            var (sheet, drawing) = All(book)[i];
            var number = book.Sheets.ToList().IndexOf(sheet);
            if (drawing is not { Kind: DrawingKind.Shape, CanChange: true })
            {
                continue;
            }
            var before = Anchors(file, number);
            var part = ShapePicture.Of(sheet, Drawing.Of(sheet))[drawing.Index];
            // A hidden one is there in the file, but not among those that are seen.
            Drawing Now() => Drawing.Of(sheet).Single(d => d.Index == drawing.Index);
            if (part.Children is null)
            {
                ed.DressShape(sheet, Now(), new ShapeDress { Line = 0x336699, Width = 1.5 });
                if (!part.IsLine)
                {
                    ed.DressShape(sheet, Now(), new ShapeDress { Fill = 0xFFEEAA, Bold = true, TextSize = 13 });
                    if (part.Cell is null)
                    {
                        ed.SetShapeText(sheet, Now(), "Új szöveg\nkét sorban");
                    }
                }
            }
            var at = Now();
            ed.TurnDrawing(sheet, at, 30, true, false, new DrawingPlace(at.From, at.FromOffset, at.To ?? new CellPos(at.From.Row + 4, at.From.Col + 2), at.ToOffset, (10, 10), at.Size));
            Assert.True(ShapePicture.Of(sheet, Drawing.Of(sheet)).ContainsKey(drawing.Index));
            var saved = XlsxWriter.Write(book);
            var after = Anchors(saved, number);
            Assert.Equal(before.Count, after.Count);
            for (var j = 0; j < before.Count; j++)
            {
                Assert.True(j == drawing.Index != XNode.DeepEquals(before[j], after[j]), $"{name} {sheet.Name}: {i} was changed, look at {j}");
            }
            Assert.Subset(faults, ExcelChartTests.Faults(saved, $"shape-{name}-{i}"));
            var again = Open(saved);
            Assert.Equal(count, All(again).Count);
            // All of it is taken back.
            while (book.History.CanUndo)
            {
                book.History.Undo();
            }
            Assert.True(before.Zip(Anchors(XlsxWriter.Write(book), number), XNode.DeepEquals).All(x => x), $"{name}: {i} taken back");
        }

        static List<XElement> Anchors(byte[] file, int sheet)
        {
            var book = Open(file);
            var package = book.Package!;
            return [.. package.Xml(package.RelOfKind(book.Sheets[sheet].Part!, "drawing")!.Target)!.Elements()];
        }
    }

    private static Workbook Open(byte[] file) => XlsxReader.Read(file, CultureInfo.GetCultureInfo("hu-HU"));
}
