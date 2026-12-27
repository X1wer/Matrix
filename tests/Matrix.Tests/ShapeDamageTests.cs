// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Model;
using Matrix.Sheets.Shapes;
using Xunit;

namespace Matrix.Tests;

/// <summary>Shapes whose descriptions are damaged at random: they are drawn or not, but nothing breaks, nothing goes on forever, and they can be changed and saved.</summary>
public class ShapeDamageTests
{
    private static readonly CultureInfo Hu = CultureInfo.GetCultureInfo("hu-HU");

    private static readonly string[] Odd =
    [
        "", "-1", "0", "1", "7", "50000", "-100000", "5400000", "21600000", "99999999999999999999", "2147483648", "-2147483648", "1e308", "NaN", "x", "true", "50%", "none", "clip", "square", "ctr", "vert270", "wordArtVert", "circle", "path", "FFFFFF", "zzz", "phClr", "accent1", "rId1", "rId99", "C:\\nincs\\ilyen.png", "https://example.com/",
        "roundRect", "swooshArrow", "straightConnector1", "curvedConnector5", "$A$1", "#REF!", "B40", "#Sheet1!A1", "val 1", "*/ w 1 0", "+- a b c", "?: a 1 2", "at2 0 0", "sqrt -1", "pin 5 x 1", "triangle", "sysDashDotDot",
    ];

    private static readonly string[] Files = ["texts", "looks", "groups", "lines", "turned"];

    public static TheoryData<int> Seeds => [.. Environment.GetEnvironmentVariable("MATRIX_LONG")?.Split('x') is [var seeds, _] && int.TryParse(seeds, out var one) ? [one] : Enumerable.Range(1, 4)];

    /// <summary>A shape with ways of its own: its formulas come from the file as well.</summary>
    private const string Own = "<a:custGeom xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\"><a:avLst><a:gd name=\"adj\" fmla=\"val 25000\"/></a:avLst><a:gdLst><a:gd name=\"x\" fmla=\"*/ w adj 100000\"/><a:gd name=\"y\" fmla=\"+- h 0 x\"/></a:gdLst><a:ahLst/><a:cxnLst/><a:rect l=\"0\" t=\"0\" r=\"x\" b=\"y\"/><a:pathLst><a:path w=\"100\" h=\"100\"><a:moveTo><a:pt x=\"0\" y=\"0\"/></a:moveTo><a:lnTo><a:pt x=\"100\" y=\"50\"/></a:lnTo><a:arcTo wR=\"30\" hR=\"20\" stAng=\"0\" swAng=\"5400000\"/><a:cubicBezTo><a:pt x=\"1\" y=\"2\"/><a:pt x=\"3\" y=\"4\"/><a:pt x=\"5\" y=\"6\"/></a:cubicBezTo><a:quadBezTo><a:pt x=\"7\" y=\"8\"/><a:pt x=\"9\" y=\"10\"/></a:quadBezTo><a:close/></a:path></a:pathLst></a:custGeom>";

    /// <summary>MATRIX_LONG=seed x rounds makes it longer.</summary>
    [Theory]
    [MemberData(nameof(Seeds))]
    public void DamagedShapesDoNoHarm(int seed)
    {
        var random = new Random(seed);
        var rounds = Environment.GetEnvironmentVariable("MATRIX_LONG")?.Split('x') is [_, var many] && int.TryParse(many, out var n) ? n : 60;
        var files = Files.Select(ShapeExcelTests.Workbook).ToList();
        for (var round = 0; round < rounds; round++)
        {
            var package = OoxmlPackage.Read(files[random.Next(files.Count)]);
            var part = package.PartNames.First(p => p.StartsWith("xl/drawings/drawing", StringComparison.Ordinal));
            var xml = package.Xml(part)!;
            var done = Damage(xml, random);
            package.Set(part, xml);
            try
            {
                Try(package.ToBytes(), random);
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                Assert.Fail($"seed {seed}, round {round}, {part}:{done}\n{e}");
            }
        }
    }

    /// <summary>Many damaged shapes in one workbook, for the window to draw.</summary>
    internal static byte[] Workbook(int count)
    {
        var random = new Random(34);
        var package = OoxmlPackage.Read(ShapeExcelTests.Workbook("looks"));
        var part = package.PartNames.First(p => p.StartsWith("xl/drawings/drawing", StringComparison.Ordinal));
        var xml = new XElement(package.Xml(part)!);
        xml.RemoveNodes();
        while (xml.Elements().Count() < count)
        {
            var file = OoxmlPackage.Read(ShapeExcelTests.Workbook(Files[random.Next(Files.Length)]));
            var all = file.Xml(file.PartNames.First(p => p.StartsWith("xl/drawings/drawing", StringComparison.Ordinal)))!;
            for (var i = 0; i < 4; i++)
            {
                var one = new XElement(all.Name, new XElement(all.Elements().ElementAt(random.Next(all.Elements().Count()))));
                Damage(one, random);
                xml.Add(one.Elements());
            }
        }
        package.Set(part, xml);
        return package.ToBytes();
    }

    internal static string Damage(XElement xml, Random random)
    {
        T Any<T>(IReadOnlyList<T> all) => all[random.Next(all.Count)];
        XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main";
        var done = "";
        if (random.Next(3) == 0 && xml.Descendants(a + "prstGeom").ToList() is { Count: > 0 } ready)
        {
            Any(ready).ReplaceWith(XElement.Parse(Own));
            done += " own way";
        }
        for (var i = 1 + random.Next(6); i > 0; i--)
        {
            var all = xml.Descendants().ToList();
            if (all.Count == 0)
            {
                break;
            }
            var e = Any(all);
            switch (random.Next(8))
            {
                case 0 when all.Count > 3: done += $" -{e.Name.LocalName}"; e.Remove(); break;
                case 1: done += $" 2×{e.Name.LocalName}"; e.AddAfterSelf(new XElement(e)); break;
                case 2: var other = Any(all); done += $" {e.Name.LocalName}→{other.Name.LocalName}"; e.Name = other.Name; break;
                case 3: var into = Any(all); if (!e.DescendantsAndSelf().Contains(into) && e.Descendants().Count() < 200) { done += $" {e.Name.LocalName} in {into.Name.LocalName}"; into.Add(new XElement(e)); } break;
                default:
                    if (all.Where(x => x.HasAttributes).ToList() is { Count: > 0 } with && Any(with) is var owner && owner.Attributes().Where(x => !x.IsNamespaceDeclaration).ToList() is { Count: > 0 } own && Any(own) is var one)
                    {
                        one.Value = Any(Odd);
                        done += $" {owner.Name.LocalName}@{one.Name.LocalName}={one.Value}";
                    }
                    break;
            }
        }
        return done;
    }

    private static void Try(byte[] file, Random random)
    {
        var book = XlsxReader.Read(file, Hu);
        var ed = new Editor(book);
        foreach (var sheet in book.Sheets)
        {
            Look(sheet);
            foreach (var d in Drawing.Of(sheet).Take(40).OrderBy(_ => random.Next()).Take(4).ToList())
            {
                Drawing? Now() => Drawing.Of(sheet).FirstOrDefault(x => x.Index == d.Index);
                var place = new DrawingPlace(new CellPos(1, 1), (0, 0), new CellPos(5, 3), (0, 0), (609_600, 190_500), (1_200_000, 760_000));
                try
                {
                    if (Now() is not { } now)
                    {
                        continue;
                    }
                    switch (random.Next(9))
                    {
                        case 0: ed.DressShape(sheet, now, new ShapeDress { Fill = 0x336699, Line = -1, TextColor = 0xFFFFFF, Bold = true }); break;
                        case 1: ed.DressShape(sheet, now, new ShapeDress { Width = 3, Dash = "dash", End = "triangle", Clear = 0.5 }); break;
                        case 2: ed.SetShapeText(sheet, now, "Új\nszöveg"); break;
                        case 3: ed.SetShapeKind(sheet, now, "heart"); break;
                        case 4: ed.TurnDrawing(sheet, now, random.Next(360), true, false, place); break;
                        case 5: ed.OrderDrawing(sheet, now, LayerMove.Front); break;
                        case 6: ed.PasteShape(ed.CopyShape(sheet, now), sheet, place); break;
                        case 7: ed.PlaceDrawing(sheet, now, place, true); break;
                        default: ed.DeleteDrawing(sheet, now); break;
                    }
                }
                catch (EditRefusedException)
                {
                }
                Look(sheet);
            }
            ed.InsertRows(sheet, 3, 2);
            Look(sheet);
        }
        var saved = XlsxWriter.Write(book);
        foreach (var sheet in XlsxReader.Read(saved, Hu).Sheets)
        {
            Look(sheet);
        }
    }

    private static void Look(Sheet sheet)
    {
        foreach (var shape in ShapePicture.Of(sheet, Drawing.Of(sheet)).Values)
        {
            Look(shape, 0);
        }
    }

    private static void Look(ShapePart part, int depth)
    {
        Assert.True(depth < 200);
        foreach (var child in part.Children ?? [])
        {
            Look(child, depth + 1);
        }
        _ = part.Text?.Plain;
        foreach (var (w, h) in new[] { (180.0, 90.0), (0.0, 0.0), (1.0, 4000.0) })
        {
            if (part.FormIn(w, h) is not { } form)
            {
                continue;
            }
            var spots = form.Ways.SelectMany(x => x.Strokes).SelectMany(s => new[] { s.End, s.First, s.Second }).ToList();
            Assert.True(spots.Count < 1_000_000);
            Assert.True(spots.TrueForAll(p => double.IsFinite(p.X) && double.IsFinite(p.Y)), $"{part.Preset} {w}x{h}");
        }
    }
}
