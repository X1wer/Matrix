// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Matrix.Sheets.Shapes;
using Xunit;
using static Matrix.Tests.TiedLineTests;

namespace Matrix.Tests;

/// <summary>
/// Tied lines, groups, icons and diagrams for the installed Excel, and what comes back from it: only with MATRIX_EXCEL (excel/drawings.sh). What is written here lies in "draw", what Excel has saved of it in
/// "draw/back"; each has a list of where everything is and what it says beside it, in the same words as Excel's own.
/// </summary>
public class DrawingFilesTests
{
    private static string Home => Path.Combine(ExcelFiles.Folder!, "draw");

    private static string N(double emu) => (emu / 12_700).ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>Everything on the sheets: as somebody sees it, and what cannot be seen but must not be lost.</summary>
    internal static List<string> Said(Workbook book)
    {
        var all = new List<string>();
        foreach (var s in book.Sheets.Where(s => s.IsWorksheet))
        {
            var drawings = Drawing.All(s);
            var looks = ShapePicture.Of(s, drawings);
            foreach (var (d, box) in drawings.Zip(new PlainLayout().BoxesOf(s, drawings)))
            {
                if (ShapePicture.Bare(Xml(s, d)) is not { } whole)
                {
                    continue;
                }
                all.Add($"{s.Name}/{d.Name} = {d.Description}");
                var parts = whole.SeenIn(box).ToList();
                var look = looks.GetValueOrDefault(d.Index)?.In(new ShapeBox(0, 0, 1, 1)).GroupBy(p => p.Part.Id).ToDictionary(g => g.Key, g => g.First().Part) ?? [];
                foreach (var p in parts)
                {
                    string Tie(ShapeTie? t) => t is { } tie ? $"{Seen(s).FirstOrDefault(x => x.Shape.Part.Id == tie.Shape).Name}:{tie.Site + 1}" : "";
                    var own = look.GetValueOrDefault(p.Part.Id);
                    all.Add($"{s.Name}/{(whole.Children is null ? "" : d.Name + "/")}{p.Part.Name}|{N(p.Box.X)} {N(p.Box.Y)} {N(p.Box.Width)} {N(p.Box.Height)}|{(((p.Turn % 360) + 360) % 360).ToString("0.##", CultureInfo.InvariantCulture)}|{own?.Text?.Plain.Replace('\n', '/')}|{Tie(p.Part.Begin)}|{Tie(p.Part.End)}"
                        + $"|{(p.Part.IsLine ? LineRoute.FamilyOf(p.Part.Preset) : p.Part.Preset)}|{(p.Part.Custom is null ? 0 : p.Part.FormIn(100, 100)!.Ways.Sum(w => w.Strokes.Count))}|{own?.Fill}|{own?.Line?.Ink.Color} {own?.Line?.Width} {own?.Line?.Begin?.Kind} {own?.Line?.End?.Kind}|{own?.Text?.Paragraphs.FirstOrDefault()?.Runs.FirstOrDefault()?.Size}");
                }
            }
        }
        return all;
    }

    private static void Keep(string name, Workbook book)
    {
        var file = XlsxWriter.Write(book);
        PreservationTests.AssertValid(file);
        File.WriteAllBytes(Path.Combine(Home, name + ".xlsx"), file);
        File.WriteAllLines(Path.Combine(Home, name + ".ours.txt"), Said(XlsxReader.Read(file, Hu)));
    }

    /// <summary>The same diagrams as this program has written them, and as Excel has saved them again.</summary>
    [Fact]
    public void WhatExcelSavesAgainIsKnown() => Recoloured(XlsxReader.Read(Sample()["words.xlsx"], Hu).Sheets[0], XlsxReader.Read(Sample()["words-before.xlsx"], Hu).Sheets[0]);

    [ExcelFact]
    public void DrawingsForExcel()
    {
        Directory.CreateDirectory(Home);
        // Tied lines: three kinds between shapes of all sorts, some of them turned; one within a group.
        var c = New();
        string[] kinds = ["rect", "ellipse", "roundRect", "hexagon", "star5", "rightArrow", "cloud", "gear6", "swooshArrow", "circularArrow", "heart", "cube"];
        for (var i = 0; i < 24; i++)
        {
            double x = 40 + (i % 4 * 330), y = 40 + (i / 4 * 200);
            int a = Shape(c, kinds[i % 12], x, y, 90, 60), b = Shape(c, kinds[(i * 5 + 1) % 12], x + 160, y + 80, 90, 60);
            foreach (var (id, turn) in new[] { (a, i % 3 * 35), (b, i % 5 * 50) })
            {
                var d = Drawing.Of(c.S).Single(d => d.Id == id);
                c.Ed.TurnDrawing(c.S, d, turn, i % 4 == 1, i % 7 == 2, ShapePart.LiesAcross(turn) ? Put(c.S, (id == a ? x : x + 160) + 15, (id == a ? y : y + 80) - 15, 60, 90) : Put(c.S, id == a ? x : x + 160, id == a ? y : y + 80, 90, 60));
            }
            c.Ed.ConnectShapes(c.S, new[] { "straightConnector1", "bentConnector3", "curvedConnector3" }[i % 3], LineEnd.On(a), LineEnd.On(b), new ShapeDress { End = "triangle", Width = 2.25 });
        }
        c.Ed.GroupShapes(c.S, [.. Drawing.Of(c.S).Take(3)]);
        Keep("ties", c.Book);

        // Groups: plain, turned, in the mirror, stretched, one within another; and each of them taken apart on a second sheet.
        c = New();
        for (var i = 0; i < 6; i++)
        {
            double x = 60 + (i % 3 * 420), y = 120 + (i / 3 * 420);
            Shape(c, "rect", x, y, 90, 50);
            Shape(c, "ellipse", x + 120, y + 60, 70, 90);
            Shape(c, "rightArrow", x + 30, y + 130, 80, 40);
            var last = Drawing.Of(c.S).TakeLast(3).ToList();
            c.Ed.TurnDrawing(c.S, last[0], 30, false, false, Put(c.S, x, y, 90, 50));
            c.Ed.ConnectShapes(c.S, "bentConnector3", LineEnd.On(last[0].Id), LineEnd.On(last[1].Id));
            c.Ed.GroupShapes(c.S, [.. Drawing.Of(c.S).TakeLast(4).Take(i == 5 ? 2 : 4)]);
            if (i == 5)
            {
                c.Ed.GroupShapes(c.S, [.. Drawing.Of(c.S).TakeLast(3)]);
            }
            var group = Drawing.Of(c.S)[^1];
            c.Ed.TurnDrawing(c.S, group, new[] { 0, 40, 90, 0, 200, 25 }[i], i is 3 or 4, i == 5, i == 2 ? Put(c.S, x + 10, y - 10, 180, 200) : Put(c.S, x, y, i == 1 ? 300 : 200, 180));
        }
        c.Ed.DuplicateSheet(c.S);
        foreach (var g in Drawing.Of(c.Book.Sheets[1]).ToList())
        {
            c.Ed.UngroupShape(c.Book.Sheets[1], Drawing.Of(c.Book.Sheets[1]).First(d => d.Name == g.Name));
        }
        Keep("groups", c.Book);

        // Diagrams of every kind and colour, one of them turned, one copied.
        c = New();
        var lists = new[] { "Első\nMásodik\nHarmadik", "Kovács & Társa <Kft.>\n- Pénzügy\n-- Könyvelés\n-- Bérek\n- Műhely\n- Iroda\nTitkárság", "'- nem kötőjel\nHosszabb szöveg, amely több sorba is kerülhet\n- alatta\nVége" };
        var n = 0;
        foreach (var kind in Enum.GetValues<DiagramKind>())
        {
            foreach (var colors in Enum.GetValues<DiagramColors>())
            {
                c.Ed.AddDiagram(c.S, new DiagramForm(kind, colors, n % 4 == 3 ? 18 : 0), lists[n % 3], Put(c.S, 40 + (n % 3 * 1100), 40 + (n / 3 * 900), 620, 340));
                n++;
            }
        }
        c.Ed.PasteShape(c.Ed.CopyShape(c.S, Drawing.Of(c.S)[6]), c.S, Put(c.S, 40, 4800, 620, 340));
        Keep("diagrams", c.Book);

        // Every icon, some of them coloured and turned; and the ten shapes that were not known until now, with words on them.
        c = New();
        var icons = ShapeIcons.Groups.SelectMany(g => g.Names).ToList();
        for (var i = 0; i < icons.Count; i++)
        {
            c.Ed.AddIcon(c.S, icons[i], Put(c.S, 30 + (i % 10 * 120), 30 + (i / 10 * 120), 96, 96), "ikon: " + icons[i] + " & <ez>", i % 4 == 1 ? new ShapeDress { Fill = 0xC00000 } : null);
            if (i % 9 == 4)
            {
                c.Ed.TurnDrawing(c.S, Drawing.Of(c.S)[^1], 45, false, false, Put(c.S, 30 + (i % 10 * 120), 30 + (i / 10 * 120), 96, 96));
            }
        }
        c.Ed.AddSheet(1);
        var second = c.Book.Sheets[1];
        foreach (var (kind, i) in new[] { "funnel", "cornerTabs", "squareTabs", "plaqueTabs", "swooshArrow", "gear6", "gear9", "circularArrow", "leftCircularArrow", "leftRightCircularArrow" }.Select((k, i) => (k, i)))
        {
            c.Ed.AddShape(second, kind, Put(second, 40 + (i % 3 * 260), 40 + (i / 3 * 200), 200, 150), "Szöveg rajta");
        }
        Keep("icons", c.Book);

        // Beside what Excel has made itself: everything of ours on its sheets, and rows and columns that have moved.
        for (var i = 1; i <= 5; i++)
        {
            var book = XlsxReader.Read(Sample()[$"smart-0{i}.xlsx"], Hu);
            var ed = new Editor(book) { Layout = new PlainLayout() };
            var s = book.Sheets[0];
            var target = Drawing.Of(s)[0];
            ed.AddShape(s, "rect", Put(s, 900, 300, 100, 60), "innen");
            var from = Drawing.Of(s)[^1].Id;
            ed.ConnectShapes(s, "bentConnector3", LineEnd.On(from), LineEnd.On(ShapePicture.AboutOf(Xml(s, target).DescendantsAndSelf().First(e => e.Name.LocalName == "graphicFrame")).Id));
            if (i == 3)
            {
                ed.UngroupShape(s, target);
            }
            ed.AddDiagram(s, new DiagramForm(DiagramKind.Tree), "Ez\n- itt készült", Put(s, 100, 500, 400, 240));
            ed.InsertRows(s, 2, 3);
            ed.SetWidth(s, 3, 3, 30);
            Keep($"beside-{i}", book);
        }
    }

    /// <summary>What Excel has written its own way is not taken for a change by hand: another form gives the same as before.</summary>
    internal static void Recoloured(Sheet s, Sheet was)
    {
        foreach (var x in new[] { s, was })
        {
            var ed = new Editor(x.Book) { Layout = new PlainLayout() };
            foreach (var name in Drawing.Of(x).Where(Editor.IsDiagram).Select(d => d.Name).ToList())
            {
                var d = Drawing.Of(x).Single(d => d.Name == name);
                var form = ed.DiagramOf(x, d)!.Value.Form;
                ed.ChangeDiagram(x, d, form with { Colors = (DiagramColors)(((int)form.Colors + 1) % 3) }, null);
            }
        }
        Assert.Equal(Said(was.Book), Said(s.Book));
    }

    /// <summary>What Excel has saved again says the same as before.</summary>
    [ExcelFact]
    public void DrawingsBackFromExcel()
    {
        foreach (var file in Directory.Exists(Path.Combine(Home, "back")) ? Directory.GetFiles(Path.Combine(Home, "back"), "*.xlsx") : [])
        {
            var book = XlsxReader.Read(File.ReadAllBytes(file), Hu);
            File.WriteAllLines(Path.Combine(Home, Path.GetFileNameWithoutExtension(file) + ".back.txt"), Said(book));
            var ed = new Editor(book) { Layout = new PlainLayout() };
            var before = XlsxReader.Read(File.ReadAllBytes(Path.Combine(Home, Path.GetFileName(file))), Hu);
            foreach (var (s, was) in book.Sheets.Zip(before.Sheets))
            {
                var old = new Editor(before) { Layout = new PlainLayout() };
                Assert.Equal(Drawing.Of(was).Select(d => old.DiagramOf(was, d) is var (form, list) ? $"{form} {list}" : ""), Drawing.Of(s).Select(d => ed.DiagramOf(s, d) is var (form, list) ? $"{form} {list}" : ""));
                Recoloured(s, was);
            }
        }
    }
}
