// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Model;
using Matrix.Sheets.Slicers;
using Xunit;

namespace Matrix.Tests;

/// <summary>
/// The slicers and timelines of slicers.ps1 (see excel.sh outside this repository): what they say as they come, after the same clicks, and after the same
/// change of the list, held against what Excel says and shows. Run by excel/slicers.sh.
/// </summary>
public class ExcelSlicerTests
{
    private static readonly CultureInfo Hu = CultureInfo.GetCultureInfo("hu-HU");

    private readonly List<string> _said = [];
    private int _all, _same;

    [ExcelFact]
    public void SlicersOfExcelAreClicked()
    {
        var only = Environment.GetEnvironmentVariable("MATRIX_PIVOTS") ?? "*";
        string Folder(string name) => Path.Combine(ExcelFiles.Folder!, name);
        foreach (var path in Directory.GetFiles(Folder("sli"), only + ".xlsx").Order(StringComparer.Ordinal))
        {
            var name = Path.GetFileName(path);
            var file = File.ReadAllBytes(path);
            Workbook Read(string folder) => XlsxReader.Read(File.ReadAllBytes(Path.Combine(Folder(folder), name)), Hu);
            var clicks = File.ReadAllLines(Path.ChangeExtension(path, ".clicks.txt"));
            foreach (var phase in new[] { "sli", "sli-click", "sli-after" })
            {
                var book = XlsxReader.Read(file, Hu);
                var ed = new Editor(book);
                var made = DateTime.Parse(OoxmlPackage.Read(file).Xml("docProps/core.xml")!.Elements().Last(e => e.Name.LocalName is "created" or "modified").Value, CultureInfo.InvariantCulture);
                book.Now = () => made;
                var failed = new HashSet<string>();
                void Try(string what, Action action)
                {
                    try
                    {
                        action();
                    }
                    catch (EditRefusedException e)
                    {
                        failed.Add(what);
                        _said.Add($"{phase} {name}, {what}: {e.Key}({string.Join(",", e.Args)})");
                    }
                }
                if (phase == "sli")
                {
                    foreach (var t in book.Sheets.SelectMany(s => s.Pivots.All))
                    {
                        Try(t.Name, () => _ = ed.PivotProblem(t) is { } e ? throw e : 0);
                    }
                    // Written anew without a change of meaning, for Excel to look at.
                    foreach (var s in book.Slicers.All.ToList())
                    {
                        Try(s.Name, () => ed.SetSlicerLook(book.Slicers.Named(s.Sheet, s.Name)!, new SlicerLook { Caption = s.Caption + " 2" }));
                    }
                }
                else if (phase == "sli-click")
                {
                    foreach (var click in clicks)
                    {
                        Try(click, () => Click(ed, click));
                    }
                }
                else
                {
                    ExcelFilesTests.ChangeTheList(book);
                    foreach (var sheet in book.Sheets.Where(s => s.Pivots.All.Count > 0).Select(s => s.Name).ToList())
                    {
                        Try(sheet, () => ed.RefreshPivot(book.FindSheet(sheet)!.Pivots.All[0]));
                    }
                }
                Compare($"{phase} {name}", book, Read(phase));
                Say($"{phase} {name}", ed, File.ReadAllLines(Path.Combine(Folder(phase), Path.ChangeExtension(name, ".seen.txt"))));
                var saved = XlsxWriter.Write(book);
                XlsxWriter.Verify(book, saved);
                ExcelFiles.Put(phase + "-here", name, saved);
                PreservationTests.AssertValid(saved);
            }
        }
        File.WriteAllLines(Path.Combine(ExcelFiles.Folder!, $"slicers-{only.Replace('*', '_')}.txt"), [$"{_all} compared, {_same} the same", .. _said]);
    }

    /// <summary>Slicers and timelines out of a binary workbook ("bin\\slicers.xlsb") are pressed as well, and go into an ordinary one ("sli-bin").</summary>
    [ExcelFact]
    public void SlicersOutOfABinaryWorkbook()
    {
        var path = Path.Combine(ExcelFiles.Folder!, "bin", "slicers.xlsb");
        if (!File.Exists(path))
        {
            return;
        }
        var book = XlsxReader.Read(File.ReadAllBytes(path), Hu);
        var ed = new Editor(book);
        Assert.Equal(3, book.Slicers.All.Count());
        foreach (var name in book.Slicers.All.Select(s => s.Name).ToList())
        {
            Slicer Now() => book.Slicers.All.Single(s => s.Name == name);
            Assert.True(ed.SliceProblem(Now().Cache) is null, name + ": " + ed.SliceProblem(Now().Cache)?.Key + string.Join(",", ed.SliceProblem(Now().Cache)?.Args ?? []));
            if (Now().IsTimeline)
            {
                ed.SliceDays(Now(), (Serial.From(new DateTime(2026, 2, 1)), Serial.From(new DateTime(2026, 6, 30))));
                Assert.NotNull(Now().Cache.Chosen);
            }
            else
            {
                ed.Slice(Now(), [ed.SliceItems(Now().Cache)[0].Name]);
                Assert.Equal(1, ed.SliceItems(Now().Cache).Count(i => i.IsOn));
            }
        }
        var saved = XlsxWriter.Write(book);
        XlsxWriter.Verify(book, saved);
        PreservationTests.AssertValid(saved);
        ExcelFiles.Put("sli-bin", "slicers.xlsx", saved);
    }

    /// <summary>One line of the file of clicks; see slicers.ps1.</summary>
    internal static void Click(Editor ed, string click)
    {
        var line = click.LastIndexOf('@');
        var at = line > 0 ? line : click.IndexOf('=');
        var (name, what) = (click[..at], click[(at + 1)..]);
        var slicer = ed.Book.Slicers.All.Single(s => s.Name == name);
        if (line > 0)
        {
            double Day(string s) => Serial.From(DateTime.Parse(s, CultureInfo.InvariantCulture));
            ed.SliceDays(slicer, what == "*" ? null : what.Split("..") is [var from, var to] ? (Day(from), Day(to)) : throw new FormatException(click));
            return;
        }
        ed.Slice(slicer, what == "*" ? null : [.. what.Split(';').Select(i => i == "(üres)" ? "" : i)]);
    }

    /// <summary>Every cell of every sheet, and which rows are hidden.</summary>
    private void Compare(string where, Workbook ours, Workbook theirs)
    {
        foreach (var sheet in ours.Sheets)
        {
            var there = theirs.FindSheet(sheet.Name)!;
            var wrong = new List<string>();
            var area = sheet.UsedArea.Union(there.UsedArea);
            for (var r = area.Row1; r <= area.Row2; r++)
            {
                if (sheet.Cells.Props(r).Hidden != there.Cells.Props(r).Hidden)
                {
                    wrong.Add($"row {r + 1} {(there.Cells.Props(r).Hidden ? "not " : "")}hidden");
                }
                for (var c = area.Col1; c <= area.Col2; c++)
                {
                    CellValue x = sheet.ValueAt(r, c), y = there.ValueAt(r, c);
                    if (!(x.IsNumber && y.IsNumber ? Math.Abs(x.Number - y.Number) <= 1e-9 * Math.Max(1, Math.Abs(y.Number)) : x.IsText && y.IsText ? x.Text == y.Text : x.IsEmpty && y is { IsText: true, Text: "" } || x == y))
                    {
                        wrong.Add($"{A1.Cell(r, c)} {Calc.Text(x)} for {Calc.Text(y)}");
                    }
                }
            }
            Count(where + ", " + sheet.Name, wrong);
        }
    }

    /// <summary>What a slicer says otherwise than Excel does.</summary>
    internal static List<string> SaidWrong(Editor ed, string[] seen)
    {
        var test = new ExcelSlicerTests();
        test.Say("", ed, seen);
        return test._said;
    }

    /// <summary>The items in their order, chosen or not, with data or not.</summary>
    private void Say(string where, Editor ed, string[] seen)
    {
        var at = 0;
        while (at < seen.Length)
        {
            var head = seen[at++].Split('|');
            var slicer = ed.Book.Slicers.All.Single(s => s.Name == head[1]);
            var wrong = new List<string>();
            if (head[0] == "line")
            {
                var (from, to) = slicer.Cache.Chosen is { } days ? (Text(days.From), Text(days.To)) : ("-", "-");
                if ((from, to) != (head[2], head[3]))
                {
                    wrong.Add($"{from} to {to} for {head[2]} to {head[3]}");
                }
                if (ed.SliceProblem(slicer.Cache) is { } e)
                {
                    wrong.Add(e.Key + "(" + string.Join(",", e.Args) + ")");
                }
                Count(where + ", " + slicer.Name, wrong);
                continue;
            }
            var items = new List<string>();
            for (; at < seen.Length && seen[at].StartsWith("item|", StringComparison.Ordinal); at++)
            {
                var i = seen[at].Split('|');
                items.Add((i[3] == "0" && slicer.Cache.Empties != SliceEmpties.NotTold ? "~" : "") + (i[2] == "1" ? $"[{i[1]}]" : i[1]));
            }
            var ours = ed.SliceItems(slicer.Cache).Select(i => (i.HasData || slicer.Cache.Empties == SliceEmpties.NotTold ? "" : "~") + (i.IsOn ? $"[{(i.IsBlank ? "(üres)" : i.Name)}]" : i.IsBlank ? "(üres)" : i.Name)).ToList();
            if (!ours.SequenceEqual(items))
            {
                var from = Math.Max(0, Enumerable.Range(0, Math.Min(ours.Count, items.Count)).FirstOrDefault(i => ours[i] != items[i], Math.Min(ours.Count, items.Count)) - 3);
                wrong.Add($"from {from}: " + string.Join(" ", ours.Skip(from).Take(14)) + " for " + string.Join(" ", items.Skip(from).Take(14)));
            }
            Count(where + ", " + slicer.Name, wrong);
        }
    }

    private static string Text(double day) => Serial.ToDateTime(day)!.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private void Count(string what, List<string> wrong)
    {
        _all++;
        if (wrong.Count == 0)
        {
            _same++;
        }
        else
        {
            _said.Add($"{what}: {wrong.Count} different: {string.Join("; ", wrong.Take(5))}");
        }
    }
}

/// <summary>
/// Slicers and timelines made by Excel 2024: chosen ones in the rows, above and out of sight, timelines over quarters and over months that are shown, one slicer for two
/// tables, one that was deleted, and those of an ordinary table. "slicers-by-excel.txt" has some clicks, and what Excel says of every slicer and shows in every cell
/// before and after them, and after a change of the list.
/// </summary>
public class SlicerExcelTests
{
    private static readonly Lazy<string[][]> Lines = new(() => [.. System.Text.Encoding.UTF8.GetString(PivotExcelTests.Sample("slicers-by-excel.txt")).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split('\t'))]);

    [Theory]
    [InlineData("sli")]
    [InlineData("sli-click")]
    [InlineData("sli-after")]
    public void TheyComeOutAsInExcel(string phase)
    {
        var (book, ed) = PivotTests.Open(PivotExcelTests.Sample("slicers-by-excel.xlsx"));
        Assert.Empty(book.Notices);
        Assert.All(book.Slicers.All, s => Assert.Null(ed.SliceProblem(s.Cache)));
        if (phase == "sli-click")
        {
            foreach (var l in Lines.Value.Where(l => l[0] == "click"))
            {
                ExcelSlicerTests.Click(ed, l[1]);
            }
        }
        else if (phase == "sli-after")
        {
            ExcelFilesTests.ChangeTheList(book);
            foreach (var sheet in book.Sheets.Where(s => !s.Pivots.IsEmpty).Select(s => s.Name).ToList())
            {
                ed.RefreshPivot(book.FindSheet(sheet)!.Pivots.All[0]);
            }
        }
        Check(book, phase);
        // Written, read again, and still so.
        (book, ed) = PivotTests.Open(PivotTests.Saved(book));
        Assert.All(book.Slicers.All, s => Assert.Null(ed.SliceProblem(s.Cache)));
        Check(book, phase);
    }

    private static void Check(Workbook book, string phase)
    {
        var part = Lines.Value.SkipWhile(l => l is not ["phase", var p] || p != phase).Skip(1).TakeWhile(l => l[0] != "phase").ToList();
        var wrong = ExcelSlicerTests.SaidWrong(new Editor(book), [.. part.Where(l => l[0] == "seen").Select(l => l[1])]);
        foreach (var l in part.Where(l => l[0] == "hidden"))
        {
            var rows = string.Join(",", book.FindSheet(l[1])!.Cells.Rows(0, 1000).Where(r => r.Data.Props.Hidden).Select(r => r.Row + 1));
            if (rows != l[2])
            {
                wrong.Add($"{l[1]}: hidden {rows} for {l[2]}");
            }
        }
        foreach (var sheet in part.Where(l => l[0] == "cell").GroupBy(l => l[1]))
        {
            var cells = sheet.ToDictionary(l => Calc.At(l[2]), l => l);
            var at = book.FindSheet(sheet.Key)!;
            foreach (var (row, col, cell) in at.Cells.In(at.UsedArea))
            {
                if (!cells.ContainsKey((row, col)) && !cell.Constant.IsEmpty)
                {
                    wrong.Add($"{sheet.Key} {A1.Cell(row, col)}: {Calc.Text(cell.Constant)} for nothing");
                }
            }
            foreach (var ((row, col), l) in cells)
            {
                var v = at.ValueAt(row, col);
                if (l[3] == "n" ? !v.IsNumber || Math.Abs(v.Number - double.Parse(l[4], CultureInfo.InvariantCulture)) > 1e-7 : Calc.Text(v) != l[4])
                {
                    wrong.Add($"{sheet.Key} {l[2]}: {Calc.Text(v)} for {l[4]}");
                }
            }
        }
        Assert.True(wrong.Count == 0, string.Join("\n", wrong.Take(20)));
    }
}

/// <summary>Whatever the parts of slicers hold: they are shown or left alone, and the program goes on.</summary>
[Trait("Category", "Damage")]
public class SlicerDamageTests
{
    private static readonly string[] Values = ["0", "1", "2", "-1", "7", "99999999999", "", "x", "1E300", "NaN", "2026-13-45", "1899-01-01T00:00:00", "9999-12-31T00:00:00", "0001-01-01T00:00:00", "Shop", "Day", "rows", "descending", "none"];

    /// <summary>MATRIX_LONG=seeds x rounds makes it longer.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void DamagedOnesDoNoHarm(int seed)
    {
        var rounds = 40;
        if (Environment.GetEnvironmentVariable("MATRIX_LONG")?.Split('x') is [var seeds, var many])
        {
            (seed, rounds) = ((int.Parse(seeds, CultureInfo.InvariantCulture) * 10) + seed, int.Parse(many, CultureInfo.InvariantCulture));
        }
        var random = new Random(seed);
        var good = PivotExcelTests.Sample("slicers-by-excel.xlsx");
        for (var i = 0; i < rounds; i++)
        {
            var package = OoxmlPackage.Read(good);
            var parts = package.PartNames.Where(p => p.EndsWith(".xml", StringComparison.Ordinal) && (p.Contains("slicer", StringComparison.OrdinalIgnoreCase) || p.Contains("timeline", StringComparison.OrdinalIgnoreCase) || p.Contains("pivotTables/pivotTable", StringComparison.Ordinal) || p.Contains("drawings/drawing", StringComparison.Ordinal))).ToList();
            var target = parts[random.Next(parts.Count)];
            var xml = package.Xml(target)!;
            var said = $"seed {seed}, round {i}, {target}:";
            for (var k = 0; k <= i % 2; k++)
            {
                var names = xml.DescendantsAndSelf().GroupBy(e => e.Name.LocalName).ToList();
                var alike = names[random.Next(names.Count)].ToList();
                var e = alike[random.Next(alike.Count)];
                var attributes = e.Attributes().Where(a => !a.IsNamespaceDeclaration).ToList();
                if (attributes.Count > 0 && random.Next(4) > 0)
                {
                    var a = attributes[random.Next(attributes.Count)];
                    said += $" {e.Name.LocalName}.{a.Name.LocalName} was {a.Value}";
                    if (random.Next(4) == 0)
                    {
                        a.Remove();
                    }
                    else
                    {
                        a.Value = Values[random.Next(Values.Length)];
                    }
                    said += $" now {(a.Parent is null ? "gone" : a.Value)};";
                }
                else if (e != xml && random.Next(2) == 0)
                {
                    said += $" without {e.Name.LocalName};";
                    e.Remove();
                }
                else if (e != xml)
                {
                    said += $" twice {e.Name.LocalName};";
                    e.AddAfterSelf(new System.Xml.Linq.XElement(e));
                }
            }
            package.Set(target, xml);
            try
            {
                Workbook book;
                try
                {
                    book = XlsxReader.Read(package, PivotTests.Hu);
                }
                catch (Matrix.Common.Files.FileOpenException)
                {
                    continue;
                }
                Use(new Editor(book), random);
                XlsxWriter.Verify(book, XlsxWriter.Write(book));
            }
            catch (Exception e) when (e is not EditRefusedException)
            {
                Assert.Fail(said + "\n" + e);
            }
        }
    }

    private static void Use(Editor ed, Random random)
    {
        var book = ed.Book;
        foreach (var name in book.Slicers.All.Select(s => (s.Sheet, s.Name)).ToList())
        {
            if (book.Slicers.Named(name.Sheet, name.Name) is not { } slicer)
            {
                continue;
            }
            var items = ed.SliceItems(slicer.Cache);
            _ = SlicerPicture.OfItems(slicer, items.Count, random.Next(50), 200, 260);
            var time = SlicerPicture.Time(slicer.Cache, slicer.Level, PivotTests.Hu);
            _ = SlicerPicture.OfTime(slicer, time.Count, random.Next(50), 300, 140);
            try
            {
                switch (random.Next(4))
                {
                    case 0 when slicer.IsTimeline:
                        ed.SliceDays(slicer, (45930, 45960));
                        break;
                    case 0 or 1:
                        ed.Slice(slicer, items.Count == 0 ? null : [items[random.Next(items.Count)].Name]);
                        break;
                    case 2:
                        ed.SetSlicerLook(slicer, new SlicerLook { IsFalling = true, Caption = "x", Level = TimeLevel.Days });
                        break;
                    default:
                        ed.DeleteSlicer(slicer);
                        break;
                }
            }
            catch (EditRefusedException)
            {
            }
        }
    }
}
