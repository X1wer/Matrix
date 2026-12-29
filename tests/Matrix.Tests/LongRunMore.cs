// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Matrix.Common.Editing;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Charts;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Files.Foreign;
using Matrix.Sheets.Files.Old;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Matrix.Sheets.Pivots;
using Matrix.Sheets.Shapes;
using Matrix.Sheets.Vba.Run;
using Xunit;

namespace Matrix.Tests;

/// <summary>
/// The long run, with what cycles 37 to 47 have added and what was missing in it: more on several sheets together, everything else refused meanwhile, recordings
/// played in the place of what was recorded, macros of Excel with shapes, charts, pivot tables, windows and paper, other workbooks, groups and diagrams copied, and a long way back.
/// </summary>
/// <remarks>MATRIX_LONG_MORE=0-100: how many of a hundred steps are of this kind (40). MATRIX_LONG_STARTS=1 begins with old, binary and foreign files as well.</remarks>
public partial class LongRunTests
{
    private static readonly int Share = int.Parse(Environment.GetEnvironmentVariable("MATRIX_LONG_MORE") ?? "40");
    /// <summary>MATRIX_LONG_MOVES=1: half of them are recordings played on a copy of the sheet, and from another cell on.</summary>
    private static readonly bool Moves = Environment.GetEnvironmentVariable("MATRIX_LONG_MOVES") == "1";
    private static readonly bool Beginnings = Environment.GetEnvironmentVariable("MATRIX_LONG_STARTS") == "1";

    /// <summary>An xls, an xlsb, an ods and a file of Excel with links, saved as xlsx once, as the program does.</summary>
    private static byte[] Beginning(int which)
    {
        var book = which switch
        {
            4 => OldWorkbook.Read(OldSample.CostsWithMacro().File(), Hu),
            5 => XlsxReader.Read(BinarySample.CostsWithMacro().File(), Hu),
            6 => OpenDocument.Read(ForeignExcelTests.Files()["hand-libre.ods"], Hu),
            _ => XlsxReader.Read(Link("reader.xlsx"), Hu),
        };
        foreach (var taken in book.Sheets.Where(x => x.Name is "Kiadások" or "Ügyfelek" or "Bizonylatok" or "Hitel" or "Csoportok" or "Összesen" or "Negyedévek").ToList())
        {
            new Editor(book).RenameSheet(taken, "Régi " + taken.Name);
        }
        return XlsxWriter.Write(book, Kind(book));
    }

    private static byte[] Link(string name)
    {
        using var zip = new ZipArchive(typeof(LongRunTests).Assembly.GetManifestResourceStream("links-by-excel.zip")!);
        using var s = zip.GetEntry(name)!.Open();
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    // ---- A long way back and forth ----

    private readonly List<(long Position, string State, OoxmlPackage? Package)> _way = [];

    private void Remember(Workbook book, string state)
    {
        if (_way.Count > 0 && _way[^1].Position == book.History.Position)
        {
            return;
        }
        // What was taken back is not on the way any more.
        _way.RemoveAll(w => w.Position == book.History.Position);
        _way.Add((book.History.Position, state, book.Package));
    }

    private void WalkBack(Workbook book, string now, Func<string, string> told)
    {
        var (position, package) = (book.History.Position, book.Package);
        var steps = 0;
        var known = _way.GroupBy(w => w.Position).ToDictionary(g => g.Key, g => g.Last());
        while (book.History.CanUndo && steps < 60)
        {
            book.History.Undo();
            steps++;
            if (known.TryGetValue(book.History.Position, out var then))
            {
                Same(then.State.Split(['\n', ';']), State(book).Split(['\n', ';']), told($"{steps} steps back, but not as it was then"));
                Assert.True(ReferenceEquals(then.Package, book.Package), told($"{steps} steps back, but the file is not"));
            }
        }
        for (; steps > 0; steps--)
        {
            book.History.Redo();
        }
        Assert.Equal(position, book.History.Position);
        Same(now.Split(['\n', ';']), State(book).Split(['\n', ';']), told("all the way back and forth, but not the same"));
        Assert.True(ReferenceEquals(package, book.Package), told("all the way back and forth, but the file is not"));
    }

    private string _seen = "";

    /// <summary>MATRIX_LONG_WATCH=Sheet!A1 notes when that cell becomes another one.</summary>
    private void Watch(Workbook book, List<string> log)
    {
        if (Environment.GetEnvironmentVariable("MATRIX_LONG_WATCH")?.Split('!') is [var name, var cell] && book.FindSheet(name) is { } s && Calc.At(cell) is var (r, c))
        {
            var now = $"constant [{s.Cells.Get(r, c)?.Constant}] formula {s.Cells.Get(r, c)?.Formula?.FileText(r, c)} value [{s.ValueAt(r, c)}] tables {string.Join(' ', DataTables.In(s).Select(t => A1.Range(t.ArrayArea!.Value) + " " + t.FileText(t.Row, t.Col)))} spilled {s.Spills.ContainsKey(Sheet.Key(r, c))}";
            if (now != _seen)
            {
                log.Add($"    {name}!{cell}: {now}");
                _seen = now;
            }
            if (Environment.GetEnvironmentVariable("MATRIX_LONG_LOG") is { Length: > 0 } notes)
            {
                File.WriteAllLines(Path.Combine(notes, "watch.log"), log);
            }
        }
    }

    /// <summary>What is shown is right, not only the same as before: "what if" tables, charts of pivot tables, pivot tables that are not old, marks of cells to be checked.</summary>
    private static void CheckResults(Workbook book, Func<string, string> told)
    {
        var ed = new Editor(book);
        foreach (var s in book.Sheets.Where(x => x.IsWorksheet).ToList())
        {
            foreach (var t in DataTables.In(s).Where(t => !DataTables.IsBroken(t)).Take(3).ToList())
            {
                var (a, (row, col)) = (t.ArrayArea!.Value, DataTables.InputsOf(t));
                var numbers = Enumerable.Range(a.Row1, a.Rows).SelectMany(r => Enumerable.Range(a.Col1, a.Cols).Select(c => (r, c))).ToList();
                // Heads that are worked out from the cells that change begin from the numbers of now, on purpose.
                bool Fixed(int r, int c) => s.Cells.Get(r, c)?.Formula is null && !s.Spills.ContainsKey(Sheet.Key(r, c));
                if (t.IsBehind || s.ValueAt(a.Row1, a.Col1) is { IsError: true, Error: ErrorCode.Circular } || !Enumerable.Range(a.Row1, a.Rows).All(r => col is null || Fixed(r, a.Col1 - 1)) || !Enumerable.Range(a.Col1, a.Cols).All(c => row is null || Fixed(a.Row1 - 1, c)))
                {
                    continue;
                }
                foreach (var (r, c) in numbers.Where((_, i) => i % 2 == 0).Take(3))
                {
                    var shown = s.ValueAt(r, c);
                    var head = row is not null && col is not null ? new CellPos(a.Row1 - 1, a.Col1 - 1) : row is not null ? new CellPos(r, a.Col1 - 1) : new CellPos(a.Row1 - 1, c);
                    var (across, down) = (s.ValueAt(a.Row1 - 1, c), s.ValueAt(r, a.Col1 - 1));
                    CellValue there = default;
                    book.History.Run("undo.try", () =>
                    {
                        if (row is { } x)
                        {
                            book.Put(s, x.Row, x.Col, new Cell(across, null, s.StyleAt(x.Row, x.Col)));
                        }
                        if (col is { } y)
                        {
                            book.Put(s, y.Row, y.Col, new Cell(down, null, s.StyleAt(y.Row, y.Col)));
                        }
                    });
                    there = s.ValueAt(head.Row, head.Col);
                    book.History.Undo();
                    var same = there.IsEmpty && shown is { IsNumber: true, Number: 0 } || Shown(there) == Shown(shown) || there.IsNumber && shown.IsNumber && Math.Abs(there.Number - shown.Number) <= 1e-9 * Math.Abs(there.Number);
                    // One that has another table on its way keeps the numbers of that one, as in Excel; so does what draws lots.
                    Assert.True(same || s.Cells.Get(head.Row, head.Col)?.Formula is { Volatile: true } || book.Sheets.Any(o => o.IsWorksheet && DataTables.In(o).Any(d => d != t)), told($"{s.Name}!{A1.Cell(r, c)} of the table shows {Shown(shown)}, by hand it is {Shown(there)}"));
                }
            }
            foreach (var p in s.Pivots.All.ToList())
            {
                foreach (var (on, d) in ed.ChartsOf(p))
                {
                    if (Chart.Of(on, d) is not { } chart || !p.IsUnderstood)
                    {
                        continue;
                    }
                    var (shows, says) = (ChartData.Of(chart, on).Series.Select(x => $"{x.Name}:{string.Join('|', x.Values.Select(v => v?.ToString("G9", System.Globalization.CultureInfo.InvariantCulture)))}").ToList(), (List<string>)[]);
                    var sketch = Editor.SketchChart(p, new ChartForm(ChartKind.Column), null);
                    says = [.. ChartData.Of(sketch, on).Series.Select(x => $"{x.Name}:{string.Join('|', x.Values.Select(v => v?.ToString("G9", System.Globalization.CultureInfo.InvariantCulture)))}")];
                    // One that is drawn in another way comes behind the others.
                    Assert.True(chart.Groups[0].Kind is ChartKind.Pie or ChartKind.Ring || shows.Order().SequenceEqual(says.Order()), told($"the chart {d.Name} on {on.Name} shows {string.Join(" ; ", shows)}, its pivot table {p.Name} says {string.Join(" ; ", says)}"));
                }
            }
        }
        foreach (var name in book.Sheets.SelectMany(s => s.Pivots.All).Where(p => p.IsUnderstood).Select(p => p.Name).Take(4).ToList())
        {
            var p = book.Sheets.SelectMany(s => s.Pivots.All).First(x => x.Name == name);
            // Those on one slicer share their data and are refreshed together.
            if (p.Sheet.IsProtected || ed.PivotProblem(p) is not null || book.Sheets.SelectMany(x => x.Pivots.All).Any(ed.IsPivotOld))
            {
                continue;
            }
            var (before, position) = (Content(book), book.History.Position);
            try
            {
                ed.RefreshPivot(p);
            }
            catch (EditRefusedException)
            {
                continue;
            }
            var after = Content(book);
            while (book.History.Position != position)
            {
                book.History.Undo();
            }
            // Its columns may get wider (and what is tied to something there moves), a slicer that leaves nothing out shows what is new in the list, and goes when its column is gone.
            static List<string> Told(List<string> all) => [.. all.Where(l => !l.Contains(": column ", StringComparison.Ordinal) && !l.Contains(": drawing ", StringComparison.Ordinal) && !l.StartsWith("name ", StringComparison.Ordinal) && !l.Contains(": slicer ", StringComparison.Ordinal))];
            Same(Told(before), Told(after), told($"the pivot table {name} is up to date, but refreshed it says something else"));
        }
    }

    /// <summary>What a random window test has left (MATRIX_MONKEY_FILES: a folder): each file is valid, opens, says the same when it is saved again, and what it shows is right.</summary>
    [Fact]
    public void FilesOfTheWindowAreSound()
    {
        if (Environment.GetEnvironmentVariable("MATRIX_MONKEY_FILES") is not { Length: > 0 } folder)
        {
            return;
        }
        var bad = new List<string>();
        foreach (var path in Directory.GetFiles(folder, "monkey-saved-*.xlsx", SearchOption.AllDirectories).Order())
        {
            try
            {
                var file = File.ReadAllBytes(path);
                PreservationTests.AssertValid(file);
                var book = Open(file);
                var again = Open(XlsxWriter.Write(book, Kind(book)));
                Same(Content(book), Content(again), "saved again");
                CheckResults(book, w => w);
            }
            catch (Exception e)
            {
                bad.Add($"{Path.GetFileName(path)}: {e.Message[..Math.Min(1500, e.Message.Length)]}");
            }
        }
        Assert.True(bad.Count == 0, string.Join("\n\n", bad));
    }

    private static List<string> Marks(Workbook book) => [.. book.Sheets.Where(s => s.IsWorksheet).SelectMany(s => s.Suspects.All(400).Select(x => $"{s.Name}!{x.At} {x.Kind} {x.Range} {x.Like}"))];

    /// <summary>Without the conversations: Excel wants a number in them that nothing else has ever had.</summary>
    internal static List<string> Parts(Workbook book) => book.Package is not { } p ? [] : [.. p.PartNames.Where(n => !n.Contains("omment", StringComparison.Ordinal)).Order(StringComparer.Ordinal).Select(n => $"{n} {(p.Bytes(n) is { } b ? b.Length + " " + Convert.ToHexString(SHA256.HashData(b))[..12] : "-")}")];

    internal sealed partial class Hand
    {
        private static readonly object Texts = new();

        private static string Excel(string lines) => "Sub Proba()\n" + lines + "\nEnd Sub";

        private bool _isInner;

        /// <summary>What an operation has chosen on its way, for the message.</summary>
        internal static string Detail { get; set; } = "";

        private (string What, Action Act)? More(Sheet s, Area a, Area b, Sheet to, Func<string, Action, (string, Action)> tell)
        {
            if (Share == 0 || random.Next(100) >= Share)
            {
                return null;
            }
            var may = Book.Sheets.Where(Editor.MayJoin).ToList();
            switch (!_isInner && Moves && Rarely(2) ? random.Next(50, 58) : random.Next(_isInner ? 34 : 58))
            {
                case 0 or 1:
                    return MoreTogether(s, a, b, tell);
                case 2:
                    return tell("copy to others", () =>
                    {
                        Ed.SetTogether([s, .. may.Where(x => x != s && Rarely(2)).Take(3)]);
                        try
                        {
                            Ed.CopyToOthers(s, a);
                        }
                        finally
                        {
                            Ed.SetTogether([]);
                        }
                    });
                case 3:
                    return tell("pages of several sheets", () => Ed.SetPages([.. may.Where(_ => Rarely(2)).Take(3).Select(x => (x, PageSettings.Of(x) with { Landscape = Rarely(2), FitWidth = Rarely(2), Wide = 1, Header = "&C" + random.Next(9) }))]));
                case 4:
                    return tell("hide rows", () => Ed.HideRows(s, a.Row1, a.Row2, !Rarely(3)));
                case 5:
                    return tell("hide columns", () => Ed.HideCols(s, a.Col1, a.Col2, !Rarely(3)));
                case 6:
                    return tell("sizes", () =>
                    {
                        if (Rarely(2))
                        {
                            Ed.SetWidth(s, a.Col1, a.Col2, Rarely(4) ? null : 3 + random.Next(40));
                        }
                        else
                        {
                            Ed.SetHeight(s, a.Row1, a.Row2, Rarely(4) ? null : 8 + random.Next(60));
                        }
                    });
                case 7:
                    return tell("hide or show a sheet", () => Ed.SetSheetHidden(Rarely(2) && Book.Sheets.FirstOrDefault(x => x.State == SheetState.Hidden) is { } hidden ? hidden : s, !Rarely(3) && s.State == SheetState.Visible));
                case 8:
                    return tell("freeze", () => Ed.Freeze(s, random.Next(3), random.Next(3)));
                case 9 or 10:
                    return tell("chart of a pivot, more", () => Pivot(p =>
                    {
                        if (Ed.ChartsOf(p) is { Count: > 0 } charts && Any(charts) is var (on, d))
                        {
                            switch (random.Next(6))
                            {
                                case 0: Ed.SetChartButtons(on, d, Rarely(2)); break;
                                case 1: Ed.SetChartForm(on, d, Any([.. ChartForm.Offered.Where(Editor.CanShowPivot)])); break;
                                case 2: Ed.DuplicateSheet(on); break;
                                case 3: Ed.PasteChart(Ed.CopyChart(on, d, Rarely(2)), to, Place(b.Row1, b.Col1)); break;
                                case 4: Ed.SetChartTitle(on, d, "Cím"); break;
                                default: Ed.SetChartErrors(on, d, 0, false, new ErrorLook(true, true, ErrorKind.Percent, 10)); break;
                            }
                        }
                        else
                        {
                            Ed.AddPivotChart(p, new ChartForm(Any([ChartKind.Column, ChartKind.Line, ChartKind.Bar, ChartKind.Area])), "Rajz", Place(b.Row1, b.Col1 + 3));
                        }
                    }));
                case 11 when Rarely(3):
                    return tell("delete pivot", () => Pivot(Ed.DeletePivot));
                case 12:
                    return tell("chart of what is chosen", () => Charted(s, (d, c) => Ed.SetChartSource(s, d, Ed.ChartSourceFor(s, [AnyList(s).Area]))));
                case 13:
                    return tell("axis of a chart", () => Charted(s, (d, c) =>
                    {
                        if (c.Axes.Count > 0)
                        {
                            var axis = Any([.. c.Axes]).Id;
                            if (Rarely(2))
                            {
                                Ed.SetChartAxisTitle(s, d, axis, Any(["", "Forint"]));
                            }
                            else
                            {
                                Ed.SetChartLimits(s, d, axis, Rarely(2) ? 0 : null, Rarely(2) ? 20000 : null);
                            }
                        }
                    }));
                case 14:
                    return tell("describe", () => Drawn(s, d => Ed.DescribeDrawing(s, d, Any(["", "leírás"]))));
                case 15 or 16 or 17:
                    return tell("paste a group, a diagram, a line", () => AnyDrawn(s, d => Ed.PasteShape(Ed.CopyShape(s, d, Rarely(3)), Rarely(2) ? s : to, Place(b.Row1, b.Col1))));
                case 18:
                    return tell("move a group", () => AnyDrawn(s, d => Ed.PlaceDrawing(s, d, Place(b.Row1, b.Col1) with { To = new CellPos(b.Row1 + 2 + random.Next(20), b.Col1 + 1 + random.Next(6)) }, Rarely(2))));
                case 19:
                    return tell("turn a group", () => AnyDrawn(s, d => Ed.TurnDrawing(s, d, 15 * random.Next(24), Rarely(3), Rarely(3), Place(b.Row1, b.Col1))));
                case 20:
                    return tell("note put right", () =>
                    {
                        if (s.Notes.All.ToList() is { Count: > 0 } notes && Any(notes) is var n)
                        {
                            Ed.CorrectNote(s, n.At, n.Text + " jól");
                        }
                    });
                case 21:
                    return tell("a word put right", () =>
                    {
                        if (s.Cells.In(s.UsedArea).Where(x => x.Cell is { Formula: null, Constant.IsText: true }).Take(400).ToList() is { Count: > 0 } words && Any(words) is var w && w.Cell.Constant.Text is { Length: > 1 } text)
                        {
                            Ed.PutRight(s, new CellPos(w.Row, w.Col), text, 0, text[..1], Any(["Sz", "9", ""]));
                        }
                    });
                case 22:
                    return tell("worked out here", () =>
                    {
                        var all = s.Cells.In(s.UsedArea).Where(x => x.Cell.Formula is not null).Take(300).ToList();
                        if (all.Count > 0 && Any(all) is var x)
                        {
                            Ed.WorkOutHere(s, new CellPos(x.Row, x.Col));
                        }
                    });
                case 23 or 24 when Book.Others.All.Count > 0:
                    return tell("another workbook read", () =>
                    {
                        var other = Any(Book.Others.All.OfType<OtherBook>().ToList());
                        var from = XlsxReader.Read(Link(Rarely(2) ? "source.xlsx" : "source-after.xlsx"), Hu);
                        Ed.SetOther(other, OtherReading.Take(from, other, OtherReading.WishesFor(Book, other)), s);
                    });
                case 25:
                    return tell("tables of cells", () => Table(t =>
                    {
                        switch (random.Next(3))
                        {
                            case 0: Ed.SetTotal(t, random.Next(t.Columns.Count), Any([TotalKind.Sum, TotalKind.Average])); break;
                            case 1: Ed.ResizeTable(t, t.Area with { Row2 = t.Area.Row2 + random.Next(3) }); break;
                            default: Ed.DefineName(NewName("Kör_"), t.Sheet, t.DataArea); break;
                        }
                    }));
                case 26:
                    return tell("unmerge", () => Ed.Unmerge(s, s.Merges.Count > 0 ? Any([.. s.Merges]) : a));
                case 27:
                    return tell("rows here and there", () => Ed.EditRows(s, [a.Row1, a.Row1 + 2, a.Row1 + 5], Rarely(2)));
                case 28:
                    return tell($"typed into many and {A1.Range(b)}", () =>
                    {
                        var typed = Any(_texts.Concat(_formulas).ToList());
                        Detail = typed;
                        Ed.SetInputs(s, [a, b], a.TopLeft, typed);
                    });
                case 29:
                    return tell("a sheet with everything copied", () =>
                    {
                        var had = Content(Book).Where(l => l.StartsWith(s.Name + ": ", StringComparison.Ordinal)).Select(l => l[(s.Name.Length + 2)..]).ToList();
                        if (Book.Sheets.Count > 16)
                        {
                            return;
                        }
                        var (copy, incomplete) = Ed.DuplicateSheet(s);
                        var has = Content(Book).Where(l => l.StartsWith(copy.Name + ": ", StringComparison.Ordinal)).Select(l => l[(copy.Name.Length + 2)..].Replace("'" + copy.Name + "'!", s.Name + "!", StringComparison.Ordinal).Replace(copy.Name + "!", s.Name + "!", StringComparison.Ordinal)).ToList();
                        // Names of tables, pivot tables and slicers have to be others.
                        static bool Counts(string l) => !l.StartsWith("Hidden", StringComparison.Ordinal) && !l.StartsWith("Visible", StringComparison.Ordinal) && !l.StartsWith("pivot ", StringComparison.Ordinal) && !l.StartsWith("slicer ", StringComparison.Ordinal) && !(l.Length > 1 && char.IsUpper(l[0]) && char.IsDigit(l[^1]) && l.Contains(" =", StringComparison.Ordinal));
                        static string Bare(string l) => System.Text.RegularExpressions.Regex.Replace(l, "^([A-Z]+[0-9]+) =(.*?) (?=\\S* ?CellStyle)", m => m.Groups[1].Value + " ");
                        // A formula in a circle through the name of its own sheet is in none on the copy.
                        if (!incomplete && !s.Cells.In(Area.Whole).Any(x => x.Cell.Value is { IsError: true, Error: ErrorCode.Circular }))
                        {
                            Same([.. had.Where(Counts).Select(Bare)], [.. has.Where(Counts).Select(Bare)], $"the copy {copy.Name} says something else");
                        }
                    });
                case 30:
                    return tell("page break in another view", () =>
                    {
                        Ed.LookAt(s, ViewKind.Breaks);
                    });
                case 31:
                    return tell("window cut under what lies there", () => Ed.CutWindow(s, new WindowCut(20 + random.Next(900), 0)));
                case 32 or 33:
                    return tell("what if table over others", () => WhatIf(s, a, b));
                case >= 34 and < 42 when Recordable(s, a, b) is { } inner:
                    return tell("macro recorded and played: " + inner.What, () => RecordAndPlay(s, a, inner.Act));
                case 42 or 43 or 44 when may.Count > 1 && s.IsWorksheet && Editor.MayJoin(s) && Recordable(s, a, b) is { } inner:
                    return tell("alone while others are together: " + inner.What, () => AloneWhileTogether(s, may, inner));
                case 50 or 51 or 52 or 53 when Book.Sheets.Count < 15 && !Book.IsStructureLocked && s.IsWorksheet && OnlyThere(s, a, b) is { } inner:
                    return tell("macro played on a copy of the sheet: " + inner.What, () => RecordAndPlayOnCopy(s, a, inner.Act));
                case 54 or 55 or 56 or 57 when Book.Sheets.Count < 15 && !Book.IsStructureLocked && s.IsWorksheet && OnlyThere(s, a, b) is { } inner:
                    return tell("macro played from another cell: " + inner.What, () => RecordAndPlayOnCopy(s, a, inner.Act, 3, 2));
                default:
                    var lines = AnyMacro(s, a, b);
                    // On a sheet that has what the macro asks for.
                    var fits = Book.Sheets.Where(x => x.IsWorksheet && (lines.Contains("PivotTables(1)", StringComparison.Ordinal) ? x.Pivots.All.Count > 0 : !lines.Contains("Shapes", StringComparison.Ordinal) && !lines.Contains("ChartObjects(1)", StringComparison.Ordinal) || !x.Notes.All.Any() && (!lines.Contains("ChartObjects(1)", StringComparison.Ordinal) || Drawing.Of(x).Any(d => d.Kind == DrawingKind.Chart)))).ToList();
                    s = fits.Contains(s) || fits.Count == 0 ? s : Any(fits);
                    return tell($"on {s.Name}: Excel macro " + lines.Replace("\n", " : "), () => RunExcel(s, a, lines));
            }
        }

        private (string What, Action Act)? Recordable(Sheet s, Area a, Area b)
        {
            _isInner = true;
            try
            {
                for (var i = 0; i < 20; i++)
                {
                    var one = Next();
                    if (!one.What.Contains("macro", StringComparison.OrdinalIgnoreCase) && !one.What.StartsWith("play", StringComparison.Ordinal) && !one.What.Contains("sheets together", StringComparison.Ordinal) && !one.What.StartsWith("copy to others", StringComparison.Ordinal) && !one.What.StartsWith("pages of", StringComparison.Ordinal) && !one.What.StartsWith("fill by example", StringComparison.Ordinal) && !one.What.StartsWith("a slip", StringComparison.Ordinal))
                    {
                        return one;
                    }
                }
                return null;
            }
            finally
            {
                _isInner = false;
            }
        }

        /// <summary>What is recorded gives the same when it is played in place of it, to the last part of the file.</summary>
        private void RecordAndPlay(Sheet s, Area a, Action act)
        {
            var position = Book.History.Position;
            Recording? made;
            using (var recorder = new Recorder(Ed, s, a.TopLeft))
            {
                act();
                made = recorder.ToRecording("Próba", PlayWhere.SamePlace);
            }
            if (Book.History.Position == position)
            {
                return;
            }
            Assert.True(made is not null, "done, but not recorded");
            if (made!.Steps.Any(x => x is SkippedStep))
            {
                return;
            }
            made = Recording.FromText(made.ToText(), made.Id, made.Name);
            Assert.True(made is not null, "recorded, but not read again");
            var (after, parts) = (Content(Book), Parts(Book));
            var steps = 0;
            while (Book.History.Position != position && steps++ < 10)
            {
                Book.History.Undo();
            }
            Assert.True(steps == 1, $"one thing done, {steps} steps");
            try
            {
                new Player(Ed, made!, s, a.TopLeft).PlayAll();
            }
            catch (PlayStoppedException e) when (e.InnerException is not EditRefusedException { Key: "refused.outside" })
            {
                throw new InvalidOperationException($"recorded, but it cannot be played: {(e.InnerException as EditRefusedException)?.Key} {string.Join(',', (e.InnerException as EditRefusedException)?.Args ?? [])} {made!.ToText().ReplaceLineEndings(" ")}", e);
            }
            Same(after, Content(Book), "played, but not the same as what was recorded: " + made!.ToText().ReplaceLineEndings(" "));
            Same(parts, Parts(Book), "played, but the file is not the same as with what was recorded: " + made.ToText().ReplaceLineEndings(" "));
        }

        /// <summary>Something that is about this sheet alone.</summary>
        private (string What, Action Act)? OnlyThere(Sheet s, Area a, Area b)
        {
            for (var i = 0; i < 20; i++)
            {
                if (Recordable(s, a, b) is { } one && one.What.EndsWith($" at {s.Name}!{one.What[(one.What.LastIndexOf('!') + 1)..]}", StringComparison.Ordinal) && !one.What.Contains(" to ", StringComparison.Ordinal)
                    && !Regexes.Of(one.What, "^(gather|name|change name|delete name|use name|summary|list without|copy sheet|delete sheet|move sheet|rename sheet|add sheet|a sheet with|hide or show|protect the|open the|unprotect|query|forecast|paste a|paste chart|another workbook|slic|connect slicer|new slicer|new pivot|chart of a pivot|delete slicer|keep a style|delete a style|table|rename table|totals|no table|plain|write in|form|column rule|tables of|pivot)"))
                {
                    return one;
                }
            }
            return null;
        }

        /// <summary>From another cell on: what names other sheets or fixed places means something else there, on purpose.</summary>
        private static bool WhatStays(Sheet s, Recording? made, int down) => down > 0 && made?.Steps.Any(x => x is PageStep or LookAtStep or FreezeStep or CutWindowStep or ReplaceStep or DiagramStep or ChangeDiagramStep || x.Formulas().Any(f => f.Text.Contains('!') || f.Text.Contains('[') || f.Text.Contains('$'))) != false;

        /// <summary>What is recorded on one sheet and played on a copy of it, made before, gives the same there.</summary>
        private void RecordAndPlayOnCopy(Sheet s, Area a, Action act, int down = 0, int right = 0)
        {
            var (copy, incomplete) = Ed.DuplicateSheet(s);
            if (incomplete)
            {
                Book.History.Undo();
                return;
            }
            var start = Book.History.Position;
            try
            {
                List<string> Says(Sheet x) => [.. Content(Book).Where(l => l.StartsWith(x.Name + ": ", StringComparison.Ordinal)).Select(l => l[(x.Name.Length + 2)..].Replace("'" + copy.Name + "'!", s.Name + "!", StringComparison.Ordinal).Replace(copy.Name, s.Name, StringComparison.Ordinal)).Where(l => !l.StartsWith("Hidden", StringComparison.Ordinal) && !l.StartsWith("Visible", StringComparison.Ordinal) && !l.StartsWith("pivot ", StringComparison.Ordinal) && !l.StartsWith("slicer ", StringComparison.Ordinal)).Order(StringComparer.Ordinal)];
                var alike = Says(s).SequenceEqual(Says(copy));
                if (down > 0)
                {
                    // Everything lies further down and to the right there; in the end it is put back.
                    Ed.InsertRows(copy, 0, down);
                    Ed.InsertCols(copy, 0, right);
                }
                Recording? made;
                using (var recorder = new Recorder(Ed, s, a.TopLeft))
                {
                    act();
                    made = recorder.ToRecording("Próba", down > 0 ? PlayWhere.FromCell : PlayWhere.OpenSheet);
                }
                if (alike && !WhatStays(s, made, down) && Book.History.Position != start && made is not null && !made.Steps.Any(x => x is SkippedStep) && made.Steps.All(x => x.On == s.Name))
                {
                    made = Recording.FromText(made.ToText(), made.Id, made.Name)!;
                    try
                    {
                        new Player(Ed, made, copy, new CellPos(made.Start.Row + down, made.Start.Col + right)).PlayAll();
                        if (Environment.GetEnvironmentVariable("MATRIX_LONG_LOG") is { Length: > 0 } notes)
                        {
                            lock (Texts)
                            {
                                File.AppendAllText(Path.Combine(notes, "compared.txt"), $"{(down > 0 ? "moved" : "copy")} {string.Join(',', made.Steps.Select(x => x.GetType().Name))}\n");
                            }
                        }
                        if (down > 0)
                        {
                            Ed.DeleteCols(copy, 0, right);
                            Ed.DeleteRows(copy, 0, down);
                        }
                        // Looks of the last rows fall off the sheet when others are put in above; a formula that would point beyond the edge does not further down.
                        List<string> Known(Sheet x) => [.. Says(x).Where(l => !l.StartsWith("row 10485", StringComparison.Ordinal))];
                        if (down > 0 && Known(s).Any(l => l.Contains("#REF!", StringComparison.Ordinal)))
                        {
                            return;
                        }
                        Same(Known(s), Known(copy), "played on a copy, but not the same: " + made.ToText().ReplaceLineEndings(" "));
                    }
                    catch (PlayStoppedException e)
                    {
                        var why = e.InnerException as EditRefusedException;
                        Assert.True(why?.Key is "refused.outside", $"recorded, but it cannot be played on a copy: {why?.Key ?? e.InnerException?.ToString()} {string.Join(',', why?.Args ?? [])} {made.ToText().ReplaceLineEndings(" ")}");
                    }
                }
            }
            finally
            {
                while (Book.History.Position != start)
                {
                    Book.History.Undo();
                }
                Book.History.Undo();
            }
        }

        /// <summary>What does not go to every sheet is refused while several are worked on together.</summary>
        private void AloneWhileTogether(Sheet s, List<Sheet> may, (string What, Action Act) inner)
        {
            var position = Book.History.Position;
            Ed.SetTogether([s, .. may.Where(x => x != s).Take(2)]);
            try
            {
                inner.Act();
                Assert.True(position == Book.History.Position, "done to one sheet only while several are together");
            }
            catch (Exception e) when (e is not EditRefusedException and not CheckFailedException and not CalledOffException and not Xunit.Sdk.XunitException)
            {
                throw new InvalidOperationException("while together", e);
            }
            finally
            {
                Ed.SetTogether([]);
            }
        }

        /// <summary>Everything that lies there and can be copied: groups, diagrams and lines, too.</summary>
        private void AnyDrawn(Sheet s, Action<Drawing> act)
        {
            var all = Drawing.Of(s).Where(d => d is { Kind: DrawingKind.Shape or DrawingKind.Other, Button: null }).ToList();
            if (all.Count > 0)
            {
                act(Any(all));
            }
        }

        private (string, Action) MoreTogether(Sheet front, Area a, Area b, Func<string, Action, (string, Action)> tell)
        {
            var others = Book.Sheets.Where(Editor.MayJoin).Where(x => x != front && Rarely(2)).Take(3).ToList();
            var page = PageSettings.Of(front) with { Landscape = Rarely(2), Header = "&C" + random.Next(9) };
            var (rows, columns, down, on) = (random.Next(3), random.Next(3), Rarely(2), Rarely(2));
            var text = Any(_formulas);
            var (what, edit) = random.Next(16) switch
            {
                0 => ("formula", (Action<Sheet>)(s => Ed.SetInput(s, a.Row1, a.Col1, text))),
                1 => ("typed into many", s => Ed.SetInputs(s, [a, b], a.TopLeft, "=A1+1")),
                2 => ("hide rows", s => Ed.HideRows(s, a.Row1, a.Row2, on)),
                3 => ("hide columns", s => Ed.HideCols(s, a.Col1, a.Col2, on)),
                4 => ("width", s => Ed.SetWidth(s, a.Col1, a.Col2, 20)),
                5 => ("height", s => Ed.SetHeight(s, a.Row1, a.Row2, 33)),
                6 => ("freeze", s => Ed.Freeze(s, rows, columns)),
                7 => ("grid", s => Ed.ShowGridLines(s, on)),
                8 => ("page", s => Ed.SetPage(s, page)),
                9 => ("insert cells", s => Ed.InsertCells(s, a, down)),
                10 => ("delete cells", s => Ed.DeleteCells(s, a, down)),
                11 => ("delete columns", s => Ed.DeleteCols(s, a.Col1, 1)),
                12 => ("fill", s => Ed.Fill(s, a, a with { Row2 = a.Row2 + 3 }, on)),
                13 => ("merge", s => Ed.Merge(s, a, on)),
                14 => ("text", s => Ed.PasteText(s, a.TopLeft, "1\t2\n3\talma")),
                _ => ("group rows", s => Ed.Group(s, true, a.Row1, a.Row2)),
            };
            return tell($"{what} on {others.Count + 1} sheets together ({string.Join(", ", others.Select(o => o.Name))})", () =>
            {
                Ed.SetTogether([front, .. others]);
                try
                {
                    Ed.OnEach(front, a, edit);
                }
                finally
                {
                    Ed.SetTogether([]);
                }
            });
        }

        private string AnyMacro(Sheet s, Area a, Area b)
        {
            string at = A1.Range(a).Replace("$", "", StringComparison.Ordinal), there = A1.Range(b).Replace("$", "", StringComparison.Ordinal);
            int x = random.Next(400), y = random.Next(400);
            string[] all =
            [
                $"Set s = ActiveSheet.Shapes.AddShape({Any([1, 5, 9, 33])}, {x}, {y}, 90, 40)\ns.TextFrame2.TextRange.Text = \"szia\"\ns.Rotation = {15 * random.Next(5)}",
                $"Set s = ActiveSheet.Shapes.AddShape(1, {x}, {y}, 90, 40)\nSet t = ActiveSheet.Shapes.AddShape(9, {y}, {x}, 60, 60)\nSet c = ActiveSheet.Shapes.AddConnector(1, 1, 1, 50, 50)\nc.ConnectorFormat.BeginConnect s, 1\nc.ConnectorFormat.EndConnect t, 1\ns.Left = {y}",
                "Set r = ActiveSheet.Shapes.Range(Array(1, 2)).Group\nr.Left = 30",
                "n = ActiveSheet.Shapes.Count\nActiveSheet.Shapes(n).Ungroup",
                "ActiveSheet.Shapes(ActiveSheet.Shapes.Count).Delete",
                $"ActiveSheet.Shapes(1).Top = {y}\nActiveSheet.Rows(\"2:3\").Insert",
                $"With ActiveSheet.ChartObjects.Add({x}, {y}, 300, 200)\n.Chart.ChartType = xlLine\n.Chart.SetSourceData Range(\"A1:D9\")\n.Chart.HasTitle = True\n.Chart.ChartTitle.Text = \"C\"\nEnd With",
                "ActiveSheet.ChartObjects(1).Chart.ChartType = xlBarClustered",
                "ActiveSheet.PivotTables(1).RefreshTable",
                "Set p = ActiveSheet.PivotTables(1)\np.PivotFields(1).Orientation = xlColumnField",
                "Set p = ActiveSheet.PivotTables(1)\np.PivotFields(2).Orientation = xlRowField\np.RefreshTable",
                $"Set p = ActiveWorkbook.PivotCaches.Create(xlDatabase, Worksheets(\"Kiadások\").Range(\"A1:E31\")).CreatePivotTable(Worksheets(\"Kiadások\").Range(\"{A1.Cell(random.Next(5), 30 + random.Next(20))}\"), \"P{random.Next(1000)}\")\np.PivotFields(\"Bolt\").Orientation = xlRowField\np.AddDataField p.PivotFields(\"Összeg\"), \"Össz\", xlSum",
                $"With ActiveSheet.PageSetup\n.Orientation = xlLandscape\n.PrintArea = \"{at}\"\n.CenterHeader = \"&P\"\nEnd With",
                $"ActiveSheet.HPageBreaks.Add Range(\"{A1.Cell(1 + a.Row1, 0)}\")",
                "ActiveWindow.View = xlPageBreakPreview",
                "ActiveWindow.View = xlPageLayoutView",
                $"ActiveWindow.FreezePanes = False\nActiveWindow.SplitRow = {random.Next(6)}\nActiveWindow.SplitColumn = {random.Next(4)}",
                $"Range(\"{A1.Cell(a.Row1 + 1, a.Col1 + 1)}\").Select\nActiveWindow.FreezePanes = {Any(["True", "False"])}",
                $"Range(\"{at}\").Value = {random.Next(100)}",
                $"Range(\"{at}\").Formula = \"=A1+1\"",
                $"Range(\"{at}\").ClearContents",
                $"Range(\"{at}\").Cut Range(\"{there}\")",
                $"Range(\"{at}\").Copy Range(\"{there}\")",
                $"Rows({a.Row1 + 1}).Delete",
                $"Columns({a.Col1 + 1}).Insert",
                "ActiveSheet.Copy After:=ActiveSheet\nActiveSheet.Range(\"A1\").Value = \"másolat\"",
                "Sheets.Add\nActiveSheet.Range(\"A1\").Value = 5",
                $"Range(\"{at}\").AddComment \"jegyzet\"",
                $"Range(\"{at}\").Interior.Color = 255\nRange(\"{at}\").EntireColumn.AutoFit",
                $"Range(\"A1:E31\").Sort Key1:=Range(\"D1\"), Order1:=xlDescending, Header:=xlYes",
                $"Range(\"{at}\").EntireRow.Hidden = {Any(["True", "False"])}",
                "ActiveSheet.UsedRange.Replace \"Rezsi\", \"Lakás\"",
                "Range(\"A1:E31\").AutoFilter 2, \"Rezsi\"",
                $"Range(\"{at}\").Merge",
            ];
            return Any(all);
        }

        private void RunExcel(Sheet s, Area a, string lines)
        {
            var project = VbaTry.Project(Excel(lines));
            var module = project.Modules.First(m => m.Procedures.Count > 0);
            var program = new VbaCompiler(project, Book).Compile(module, module.Procedures[0]);
            Assert.True(program.CanRun, lines + ": " + string.Join("; ", program.Problems.Select(VbaTry.Said)));
            new VbaRunner(Ed, program, s, [a]).RunAll(_ => null);
        }
    }
}

internal static class Regexes
{
    public static bool Of(string text, string pattern) => System.Text.RegularExpressions.Regex.IsMatch(text, pattern);
}
