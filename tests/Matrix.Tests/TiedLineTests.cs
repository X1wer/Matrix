// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Matrix.Sheets.Shapes;
using Xunit;
using Xunit.Abstractions;

namespace Matrix.Tests;

/// <summary>Lines that are tied to shapes on a sheet, whatever is done to the sheet; the places after it against those Excel 2024 gives them.</summary>
public class TiedLineTests(ITestOutputHelper output)
{
    private const double Dot = 9525;

    internal static readonly CultureInfo Hu = CultureInfo.GetCultureInfo("hu-HU");

    internal static Calc New()
    {
        var c = new Calc("hu-HU");
        c.Ed.Layout = new PlainLayout();
        return c;
    }

    /// <summary>A place in dots of the screen.</summary>
    internal static DrawingPlace Put(Sheet s, double x, double y, double width, double height) => new PlainLayout().PlaceOf(s, (x * Dot, y * Dot), (width * Dot, height * Dot));

    internal static Drawing Named(Sheet s, string name) => Drawing.All(s).Single(d => d.Name == name);

    internal static int Shape(Calc c, string kind, double x, double y, double width = 120, double height = 60, Sheet? on = null)
    {
        var s = on ?? c.S;
        var index = c.Ed.AddShape(s, kind, Put(s, x, y, width, height));
        return Drawing.Of(s).Single(d => d.Index == index).Id;
    }

    internal static XElement Xml(Sheet sheet, Drawing d)
    {
        var package = sheet.Book.Package!;
        return Drawing.Content(Drawing.Anchors(package.Xml(package.RelOfKind(sheet.Part!, "drawing")!.Target)!).ElementAt(d.Index))!;
    }

    internal static byte[] Bytes(Sheet sheet) => sheet.Book.Package!.Bytes(sheet.Book.Package.RelOfKind(sheet.Part!, "drawing")!.Target)!;

    /// <summary>Everything on a sheet where it is seen, by its name; in dots of the screen.</summary>
    internal static List<(string Name, PlacedShape Shape)> Seen(Sheet s)
    {
        var all = Drawing.All(s);
        var boxes = new PlainLayout().BoxesOf(s, all);
        return [.. all.Zip(boxes).SelectMany(x => ShapePicture.Bare(Xml(s, x.First))!.SeenIn(x.Second)).Select(p => (p.Part.Name, p))];
    }

    /// <summary>Every end that is tied lies where it is tied to; how many do.</summary>
    internal static int Tied(Sheet s, double most = 1.5)
    {
        var all = Seen(s);
        var count = 0;
        foreach (var (name, line) in all.Where(x => x.Shape.Part.IsLine))
        {
            foreach (var (tie, at) in new[] { (line.Part.Begin, line.Ends.Begin), (line.Part.End, line.Ends.End) })
            {
                if (tie is not { } t)
                {
                    continue;
                }
                var spot = all.First(x => x.Shape.Part.Id == t.Shape && !x.Shape.Part.IsLine).Shape.Sites[t.Site].At;
                Assert.True(Math.Abs(spot.X - at.X) <= most * Dot && Math.Abs(spot.Y - at.Y) <= most * Dot, $"{name}: tied to {spot.X / Dot:0.##} {spot.Y / Dot:0.##}, ends at {at.X / Dot:0.##} {at.Y / Dot:0.##}");
                count++;
            }
        }
        return count;
    }

    /// <summary>The lines on a sheet that do not end where they are tied to. In a group that is stretched a turned shape is stretched another way than the line beside it: only what lies on the sheet itself counts.</summary>
    internal static IEnumerable<string> Astray(Sheet s)
    {
        if (s.Book.Package is not { } package || s.Part is not { } home || package.RelOfKind(home, "drawing") is not { } rel || package.Bytes(rel.Target)?.AsSpan().IndexOf("Cxn "u8) is null or < 0)
        {
            yield break;
        }
        var all = Drawing.All(s);
        var boxes = new PlainLayout().BoxesOf(s, all);
        var alone = all.Zip(boxes).Select(x => (Part: ShapePicture.Bare(Xml(s, x.First)), x.Second)).Where(x => x.Part is { Children: null }).Select(x => x.Part!.SeenIn(x.Second).Single()).ToList();
        foreach (var line in alone.Where(x => x.Part.IsLine))
        {
            foreach (var (tie, at) in new[] { (line.Part.Begin, line.Ends.Begin), (line.Part.End, line.Ends.End) })
            {
                if (tie is { } t && alone.Find(x => x.Part.Id == t.Shape && !x.Part.IsLine) is { } shape && t.Site < shape.Sites.Count && shape.Sites[t.Site].At is var spot && (Math.Abs(spot.X - at.X) > 2 * Dot || Math.Abs(spot.Y - at.Y) > 2 * Dot))
                {
                    yield return $"{line.Part.Name}: {spot.X / Dot:0.#} {spot.Y / Dot:0.#}, ends at {at.X / Dot:0.#} {at.Y / Dot:0.#}";
                }
            }
        }
    }

    private static Workbook Again(Workbook book)
    {
        var saved = XlsxWriter.Write(book);
        PreservationTests.AssertValid(saved);
        XlsxWriter.Verify(book, saved);
        return XlsxReader.Read(saved, Hu);
    }

    /// <summary>In a workbook of Excel a line in a group may be tied to something outside of it. When that moves, the line would have to pull the group apart: it lets go, and nothing in the group moves.</summary>
    [Fact]
    public void ALineInAGroupLetsGoOfWhatIsOutside()
    {
        var c = New();
        int a = Shape(c, "rect", 100, 100), b = Shape(c, "rect", 500, 300);
        c.Ed.ConnectShapes(c.S, "straightConnector1", LineEnd.On(a, 3), LineEnd.On(b, 1));
        c.Ed.GroupShapes(c.S, [.. Drawing.Of(c.S).Where(d => d.Id != b)]);
        var package = c.Book.Package!;
        var part = package.RelOfKind(c.S.Part!, "drawing")!.Target;
        var root = package.Xml(part)!;
        var begin = root.Descendants().Single(e => e.Name.LocalName == "stCxn");
        Assert.DoesNotContain(root.Descendants(), e => e.Name.LocalName == "endCxn");
        begin.AddAfterSelf(new XElement(begin.Name.Namespace + "endCxn", new XAttribute("id", b), new XAttribute("idx", 1)));
        package.Set(part, root);
        int Ends() => c.Book.Package!.Xml(part)!.Descendants().Count(e => e.Name.LocalName == "endCxn");
        // Nothing beside it is a reason to touch it.
        c.Ed.SetInput(c.S, 0, 0, "1");
        c.Ed.PlaceDrawing(c.S, Drawing.Of(c.S).Single(d => d.Id != b), Put(c.S, 100, 100, 400, 230), false);
        var before = Seen(c.S).Where(x => x.Name != "Alakzat 2").Select(x => x.Shape.Box).ToList();
        Assert.Equal(1, Ends());
        c.Ed.PlaceDrawing(c.S, Drawing.Of(c.S).Single(d => d.Id == b), Put(c.S, 700, 500, 120, 60), false);
        Assert.Equal(0, Ends());
        Assert.Equal(before, Seen(c.S).Where(x => x.Name != "Alakzat 2").Select(x => x.Shape.Box));
        c.Book.History.Undo();
        Assert.Equal(1, Ends());
    }

    /// <summary>A line that is turned or mirrored by itself ends somewhere else: it is tied to nothing any more.</summary>
    [Theory]
    [InlineData(30, false)]
    [InlineData(0, true)]
    public void ATurnedLineLetsGo(double turn, bool flip)
    {
        var c = New();
        int a = Shape(c, "rect", 100, 100), b = Shape(c, "rect", 500, 300);
        c.Ed.ConnectShapes(c.S, "straightConnector1", LineEnd.On(a, 3), LineEnd.On(b, 1));
        c.Ed.TurnDrawing(c.S, Named(c.S, "Vonal 3"), turn, flip, false, Put(c.S, 220, 130, 280, 200));
        var (begin, _, end, _) = c.Ed.TiesOf(c.S, Named(c.S, "Vonal 3"));
        Assert.True(begin is null && end is null);
        c.Book.History.Undo();
        Assert.Equal(2, Tied(c.S));
        // It stays where it was turned to when its old shapes go away.
        c.Book.History.Redo();
        var was = Seen(c.S).Single(x => x.Name == "Vonal 3").Shape.Ends;
        c.Ed.PlaceDrawing(c.S, Drawing.Of(c.S)[0], Put(c.S, 10, 600, 120, 60), false);
        Assert.Equal(was, Seen(c.S).Single(x => x.Name == "Vonal 3").Shape.Ends);
    }

    /// <summary>Another kind of shape has its places elsewhere: the line stays on the side where it was.</summary>
    [Fact]
    public void AnotherKindOfShapeKeepsTheSide()
    {
        var c = New();
        int a = Shape(c, "rect", 100, 100), b = Shape(c, "rect", 400, 100);
        c.Ed.ConnectShapes(c.S, "straightConnector1", LineEnd.On(a, 3), LineEnd.On(b, 1));
        var before = Seen(c.S).Single(x => x.Name == "Vonal 3").Shape.Ends;
        c.Ed.SetShapeKind(c.S, Drawing.Of(c.S)[0], "ellipse");
        var (_, site, _, other) = c.Ed.TiesOf(c.S, Named(c.S, "Vonal 3"));
        var now = Seen(c.S).Single(x => x.Name == "Vonal 3").Shape.Ends;
        Assert.Equal((6, 1, 2), (site, other, Tied(c.S)));
        Assert.True(Math.Abs(before.Begin.X - now.Begin.X) < Dot && Math.Abs(before.Begin.Y - now.Begin.Y) < Dot, $"{before} -> {now}");
    }

    /// <summary>A bend somebody has pulled about by hand stays so far along the way when a shape is moved a little.</summary>
    [Fact]
    public void BendsPulledByHandStay()
    {
        var c = New();
        int a = Shape(c, "rect", 100, 100), b = Shape(c, "rect", 500, 300);
        c.Ed.ConnectShapes(c.S, "bentConnector3", LineEnd.On(a, 3), LineEnd.On(b, 1));
        var package = c.Book.Package!;
        var part = package.RelOfKind(c.S.Part!, "drawing")!.Target;
        var root = package.Xml(part)!;
        var shape = root.Descendants().Single(e => e.Name.LocalName == "cxnSp").Descendants().Single(e => e.Name.LocalName == "prstGeom");
        shape.Elements().Remove();
        shape.Add(new XElement(shape.Name.Namespace + "avLst", new XElement(shape.Name.Namespace + "gd", new XAttribute("name", "adj1"), new XAttribute("fmla", "val 20000"))));
        package.Set(part, root);
        double[] Bends() => [.. ShapePicture.Bare(Xml(c.S, Named(c.S, "Vonal 3")))!.Handles.Select(h => h.Value)];
        c.Ed.PlaceDrawing(c.S, Drawing.Of(c.S)[1], Put(c.S, 540, 330, 120, 60), false);
        Assert.Equal((2, 20_000), (Tied(c.S), Assert.Single(Bends())));
        // Beside each other the other way round it has to go another way: then the bend by hand means nothing any more.
        c.Ed.PlaceDrawing(c.S, Drawing.Of(c.S)[1], Put(c.S, 20, 600, 120, 60), false);
        Assert.Equal(2, Tied(c.S));
        Assert.DoesNotContain(20_000, Bends());
    }

    [Theory]
    [InlineData("straightConnector1")]
    [InlineData("bentConnector3")]
    [InlineData("curvedConnector3")]
    public void ALineFollowsItsShapes(string kind)
    {
        var c = New();
        int a = Shape(c, "rect", 100, 100), b = Shape(c, "ellipse", 400, 300);
        var index = c.Ed.ConnectShapes(c.S, kind, LineEnd.On(a), LineEnd.On(b), new ShapeDress { End = "triangle" });
        var line = Drawing.Of(c.S).Single(d => d.Index == index);
        Assert.Equal((2, "Vonal 3"), (Tied(c.S), line.Name));
        var (begin, i, end, j) = c.Ed.TiesOf(c.S, line);
        Assert.Equal((a, b), (begin!.Id, end!.Id));
        Assert.True(i >= 0 && j >= 0);
        Assert.Equal(2, Tied(Again(c.Book).Sheets[0]));

        var steps = new (string What, Action Do)[]
        {
            ("moved", () => c.Ed.PlaceDrawing(c.S, Named(c.S, "Alakzat 1"), Put(c.S, 250, 420, 120, 60), false)),
            ("sized", () => c.Ed.PlaceDrawing(c.S, Named(c.S, "Alakzat 2"), Put(c.S, 400, 300, 200, 180), true)),
            ("turned", () => c.Ed.TurnDrawing(c.S, Named(c.S, "Alakzat 1"), 30, false, false, Put(c.S, 250, 420, 120, 60))),
            ("turned across", () => c.Ed.TurnDrawing(c.S, Named(c.S, "Alakzat 1"), 90, true, false, Put(c.S, 280, 390, 60, 120))),
            ("another kind", () => c.Ed.SetShapeKind(c.S, Named(c.S, "Alakzat 2"), "octagon")),
            ("rows put in", () => c.Ed.InsertRows(c.S, 18, 4)),
            ("rows gone", () => c.Ed.DeleteRows(c.S, 2, 3)),
            ("columns put in", () => c.Ed.InsertCols(c.S, 5, 2)),
            ("columns gone", () => c.Ed.DeleteCols(c.S, 1, 1)),
            ("row higher", () => c.Ed.SetHeight(c.S, 2, 2, 90)),
            ("column wider", () => c.Ed.SetWidth(c.S, 2, 2, 40)),
            ("rows hidden", () => c.Ed.HideRows(c.S, 5, 8, true)),
            ("another line", () => c.Ed.SetShapeKind(c.S, Named(c.S, "Vonal 3"), kind == "bentConnector3" ? "straightConnector1" : "bentConnector3")),
        };
        foreach (var (what, act) in steps)
        {
            var before = Bytes(c.S);
                        act();
            Assert.True(Tied(c.S) == 2, what);
            var after = Bytes(c.S);
            c.Book.History.Undo();
            Assert.True(before.AsSpan().SequenceEqual(Bytes(c.S)), what + ": undone");
            Assert.Equal(2, Tied(c.S));
            c.Book.History.Redo();
            Assert.True(after.AsSpan().SequenceEqual(Bytes(c.S)), what + ": done again");
        }
        Assert.Equal(2, Tied(Again(c.Book).Sheets[0]));
    }

    [Fact]
    public void ALineLetsGoOfAShapeThatIsGone()
    {
        var c = New();
        string? said = null;
        c.Ed.Said += (key, _) => said = key;
        int a = Shape(c, "rect", 100, 100), b = Shape(c, "rect", 400, 300);
        c.Ed.ConnectShapes(c.S, "straightConnector1", LineEnd.On(a, 3), LineEnd.On(b, 1));
        var before = Seen(c.S).Single(x => x.Name == "Vonal 3").Shape.Ends;
        c.Ed.DeleteDrawing(c.S, Named(c.S, "Alakzat 1"));
        var line = Seen(c.S).Single(x => x.Name == "Vonal 3").Shape;
        Assert.Equal((null, new ShapeTie(b, 1)), (line.Part.Begin, line.Part.End));
        Assert.Equal(before, line.Ends);
        // The next shape does not get the number the line remembers.
        c.Book.History.Undo();
        Assert.Equal(2, Tied(c.S));
        c.Book.History.Redo();
        Assert.Equal(1, Tied(c.S));
        // The loose end stays where it is while the other one goes along.
        c.Ed.PlaceDrawing(c.S, Named(c.S, "Alakzat 2"), Put(c.S, 500, 100, 120, 60), false);
        var now = Seen(c.S).Single(x => x.Name == "Vonal 3").Shape;
        Assert.True(Math.Abs(now.Ends.Begin.X - before.Begin.X) < 2 && Math.Abs(now.Ends.Begin.Y - before.Begin.Y) < 2);
        Assert.Equal(1, Tied(c.S));
        // Moved by itself it lets go, and says so; pulled at one end only of that one.
        Assert.Null(said);
        c.Ed.PlaceDrawing(c.S, Named(c.S, "Vonal 3"), Put(c.S, 300, 300, 100, 60), false);
        Assert.Equal(("note.lineLoose", 0), (said, Tied(c.S)));
        Assert.Null(Seen(c.S).Single(x => x.Name == "Vonal 3").Shape.Part.End);
    }

    [Fact]
    public void EndsAreTiedAndLetGo()
    {
        var c = New();
        int a = Shape(c, "rect", 100, 100), b = Shape(c, "rect", 400, 300), d = Shape(c, "rect", 700, 100);
        c.Ed.AddShape(c.S, "bentConnector3", Put(c.S, 20, 400, 100, 50));
        var line = Named(c.S, "Vonal 4");
        c.Ed.TieLine(c.S, line, LineEnd.On(a), LineEnd.On(b));
        Assert.Equal(2, Tied(c.S));
        c.Ed.TieLine(c.S, Named(c.S, "Vonal 4"), LineEnd.On(d, 1), LineEnd.On(b, 0));
        Assert.Equal((new ShapeTie(d, 1), new ShapeTie(b, 0)), Seen(c.S).Single(x => x.Name == "Vonal 4").Shape.Part is var p ? (p.Begin!.Value, p.End!.Value) : default);
        c.Ed.TieLine(c.S, Named(c.S, "Vonal 4"), LineEnd.Loose(50 * Dot, 60 * Dot), LineEnd.On(b));
        Assert.Equal(1, Tied(c.S));
        var ends = Seen(c.S).Single(x => x.Name == "Vonal 4").Shape.Ends;
        Assert.True(Math.Abs(ends.Begin.X - (50 * Dot)) < 2 && Math.Abs(ends.Begin.Y - (60 * Dot)) < 2);
        Assert.Equal("refused.tieSame", Assert.Throws<EditRefusedException>(() => c.Ed.TieLine(c.S, Named(c.S, "Vonal 4"), LineEnd.On(b), LineEnd.On(b))).Key);
        Assert.Equal("refused.tieGone", Assert.Throws<EditRefusedException>(() => c.Ed.TieLine(c.S, Named(c.S, "Vonal 4"), LineEnd.On(99), LineEnd.On(b))).Key);
        Assert.Equal("refused.tieGone", Assert.Throws<EditRefusedException>(() => c.Ed.TieLine(c.S, Named(c.S, "Vonal 4"), LineEnd.On(a, 4), LineEnd.On(b))).Key);
        PreservationTests.AssertValid(XlsxWriter.Write(c.Book));
    }

    [Fact]
    public void ACopyOfTheSheetHasLinesOfItsOwn()
    {
        var c = New();
        int a = Shape(c, "rect", 100, 100), b = Shape(c, "rect", 400, 300);
        c.Ed.ConnectShapes(c.S, "bentConnector3", LineEnd.On(a), LineEnd.On(b));
        var copy = c.Ed.DuplicateSheet(c.S).Copy;
        var was = Bytes(c.S);
        c.Ed.PlaceDrawing(copy, Named(copy, "Alakzat 1"), Put(copy, 600, 500, 120, 60), false);
        Assert.Equal((2, 2), (Tied(copy), Tied(c.S)));
        Assert.True(was.AsSpan().SequenceEqual(Bytes(c.S)));
        c.Ed.MoveSheet(copy, 0);
        c.Ed.PlaceDrawing(copy, Named(copy, "Alakzat 2"), Put(copy, 60, 500, 120, 60), false);
        Assert.Equal(2, Tied(copy));
    }

    /// <summary>A shape that is cut and laid somewhere else on the sheet is still the same one.</summary>
    [Fact]
    public void AShapeThatIsCutTakesItsLinesAlong()
    {
        var c = New();
        int a = Shape(c, "rect", 100, 100), b = Shape(c, "rect", 400, 300);
        c.Ed.ConnectShapes(c.S, "straightConnector1", LineEnd.On(a), LineEnd.On(b));
        c.Ed.PasteShape(c.Ed.CopyShape(c.S, Named(c.S, "Alakzat 1"), true), c.S, Put(c.S, 700, 500, 120, 60));
        Assert.Equal(2, Tied(c.S));
        // A copy has no lines, and a line that is copied is tied to nothing.
        c.Ed.PasteShape(c.Ed.CopyShape(c.S, Named(c.S, "Alakzat 1")), c.S, Put(c.S, 900, 500, 120, 60));
        c.Ed.PasteShape(c.Ed.CopyShape(c.S, Named(c.S, "Vonal 3")), c.S, Put(c.S, 100, 600, 120, 60));
        Assert.Equal((5, 2), (Seen(c.S).Count, Tied(c.S)));
        // On another sheet the line stays behind, loose.
        var other = c.Ed.AddSheet(1, "Másik");
        c.Ed.PasteShape(c.Ed.CopyShape(c.S, Named(c.S, "Alakzat 1"), true), other, Put(other, 10, 10, 120, 60));
        Assert.Equal(1, Tied(c.S));
        PreservationTests.AssertValid(XlsxWriter.Write(c.Book));
    }

    // ---- Of Excel ----

    internal static Dictionary<string, byte[]> Sample()
    {
        using var zip = new ZipArchive(typeof(TiedLineTests).Assembly.GetManifestResourceStream("drawings-by-excel.zip")!);
        return zip.Entries.ToDictionary(e => e.FullName, e =>
        {
            using var s = e.Open();
            using var all = new MemoryStream();
            s.CopyTo(all);
            return all.ToArray();
        });
    }

    [Fact]
    public void LinesFollowAsTheyDoInExcel()
    {
        var sample = Sample();
        var told = new Dictionary<string, Dictionary<string, string[]>>();
        Dictionary<string, string[]>? now = null;
        foreach (var line in System.Text.Encoding.UTF8.GetString(sample["moves.txt"]).Split('\n'))
        {
            if (line.StartsWith("== ", StringComparison.Ordinal))
            {
                told[line[3..]] = now = [];
            }
            else if (line.Split(" | ") is [var name, var rest])
            {
                now![name.Trim()] = rest.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            }
        }
        const double point = 12_700;
        static double N(string s) => double.Parse(s, CultureInfo.InvariantCulture);
        var cases = new (string What, Action<Editor, Sheet> Do)[]
        {
            ("a moved", (e, s) => e.PlaceDrawing(s, Named(s, "a"), new PlainLayout().PlaceOf(s, (200 * point, 40 * point), (80 * point, 50 * point)), false)),
            ("a sized", (e, s) => e.PlaceDrawing(s, Named(s, "a"), new PlainLayout().PlaceOf(s, (60 * point, 40 * point), (80 * point, 120 * point)), true)),
            ("b turned", (e, s) => e.TurnDrawing(s, Named(s, "b"), 40, false, false, new PlainLayout().PlaceOf(s, (300 * point, 200 * point), (80 * point, 60 * point)))),
            ("a turned 90", (e, s) => e.TurnDrawing(s, Named(s, "a"), 90, false, false, new PlainLayout().PlaceOf(s, (75 * point, 25 * point), (50 * point, 80 * point)))),
            ("a mirrored", (e, s) => e.TurnDrawing(s, Named(s, "a"), 0, true, false, new PlainLayout().PlaceOf(s, (60 * point, 40 * point), (80 * point, 50 * point)))),
            ("a gone", (e, s) => e.DeleteDrawing(s, Named(s, "a"))),
            ("rows put in", (e, s) => e.InsertRows(s, 7, 5)),
            ("rows hidden", (e, s) => e.HideRows(s, 5, 8, true)),
            ("row higher", (e, s) => e.SetHeight(s, 7, 7, 80)),
            ("rows deleted", (e, s) => e.DeleteRows(s, 0, 3)),
        };
        var bad = new List<string>();
        foreach (var (what, act) in cases)
        {
            var book = XlsxReader.Read(sample["moves-01.xlsx"], Hu);
            var s = book.Sheets[0];
            var editor = new Editor(book) { Layout = new PlainLayout() };
            act(editor, s);
            // What a hidden row does to a shape is another matter: here a shape keeps its size, there it shrinks.
            foreach (var name in new[] { "line", "bent" })
            {
                var words = told[what][name];
                // at x y w h turn t fx fy begin … end … adj …
                var adj = words.SkipWhile(w => w != "adj").Skip(1).Select((w, i) => ("adj" + (i + 1), N(w) * 100_000)).ToList();
                var kind = name == "line" ? "straightConnector1" : "bentConnector" + (adj.Count + 2);
                var theirs = TieTests.Corners(kind, N(words[6]), words[7] != "0", words[8] != "0", new ShapeBox(N(words[1]) * point, N(words[2]) * point, N(words[3]) * point, N(words[4]) * point), adj);
                var own = Seen(s).Single(x => x.Name == name).Shape;
                var ours = TieTests.Corners(own.Part.Preset, own.Turn, own.FlipX, own.FlipY, own.Box, own.Part.Handles);
                var far = ours.Count != theirs.Count ? 999 : ours.Zip(theirs).Max(x => Math.Max(Math.Abs(x.First.X - x.Second.X), Math.Abs(x.First.Y - x.Second.Y)) / point);
                output.WriteLine($"{what}, {name}: {far:0.##}");
                // Three times Excel leaves its line beside the shape, or counts from the box the shape had before it was turned.
                if (far > 1.6 && (what, name) is not (("rows hidden", _) or ("rows deleted", "line") or ("a turned 90", "bent")))
                {
                    bad.Add($"{what}, {name}: off by {far:0.##}: {string.Join(" ", ours.Select(p => $"{p.X / point:0},{p.Y / point:0}"))}, in Excel {string.Join(" ", theirs.Select(p => $"{p.X / point:0},{p.Y / point:0}"))}");
                }
            }
            Tied(s);
        }
        Assert.Empty(bad);
    }

    /// <summary>What Excel has drawn stays as it is until a shape of it moves.</summary>
    [Fact]
    public void NothingIsTouchedThatDoesNotMove()
    {
        // But for those that have drawings further down as well, where rows are put in here.
        foreach (var (name, bytes) in Sample().Where(x => x.Key.EndsWith(".xlsx", StringComparison.Ordinal) && !x.Key.StartsWith("words", StringComparison.Ordinal)))
        {
            var book = XlsxReader.Read(bytes, Hu);
            var s = book.Sheets[0];
            var editor = new Editor(book) { Layout = new PlainLayout() };
            var before = Bytes(s);
            editor.SetInput(s, 40, 1, "12");
            editor.InsertRows(s, 60, 3);
            editor.SetHeight(s, 69, 69, 50);
            editor.AddShape(s, "rect", Put(s, 900, 900, 50, 50));
            editor.PlaceDrawing(s, Drawing.Of(s)[^1], Put(s, 950, 900, 50, 50), false);
            editor.DeleteDrawing(s, Drawing.Of(s)[^1]);
            var root = OoxmlOf(before);
            Assert.True(XNode.DeepEquals(root, OoxmlOf(Bytes(s))), name);
        }

        static XElement OoxmlOf(byte[] b) => XElement.Load(new MemoryStream(b));
    }
}
