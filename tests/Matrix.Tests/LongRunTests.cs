// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using System.Globalization;
using System.Xml.Linq;
using Matrix.Common.Editing;
using Matrix.Common.Forms;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Charts;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Forms;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Matrix.Sheets.Pivots;
using Matrix.Sheets.Shapes;
using Matrix.Sheets.Slicers;
using Matrix.Sheets.Templates;
using Matrix.Sheets.Vba.Run;
using Xunit;
using Xunit.Abstractions;
using SortKey = Matrix.Sheets.Editing.SortKey;

namespace Matrix.Tests;

/// <summary>
/// One workbook with everything the program knows, edited at random, saved and opened again over and over. What is refused changes
/// nothing, what is taken back is as it was, what is saved is a valid file and says the same when it is opened again.
/// </summary>
/// <remarks>MATRIX_LONG=100-140x400 tries other seeds with more steps each; a short round runs with every test.</remarks>
public class LongRunTests(ITestOutputHelper output)
{
    private static readonly CultureInfo Hu = CultureInfo.GetCultureInfo("hu-HU");
    private static readonly DateTime Today = new(2026, 12, 22, 14, 30, 0);

    private static (int First, int Last, int Steps) Range()
    {
        var parts = (Environment.GetEnvironmentVariable("MATRIX_LONG") ?? "1-3x60").Split('-', 'x').Select(int.Parse).ToArray();
        return (parts[0], parts[1], parts[2]);
    }

    public static IEnumerable<object[]> Seeds() => Enumerable.Range(Range().First, Range().Last - Range().First + 1).Select(i => new object[] { i });

    // ---- The workbook ----

    private static void Fill(Editor ed, Sheet s, string from, string table)
    {
        var (r, c) = Calc.At(from);
        foreach (var (line, i) in table.Split('/').Select((x, i) => (x, i)))
        {
            foreach (var (v, j) in line.Split('|').Select((x, j) => (x, j)).Where(x => x.x.Length > 0))
            {
                ed.SetInput(s, r + i, c + j, v);
            }
        }
    }

    private static DrawingPlace Place(int row, int col) => new(new CellPos(row, col), (0, 0), new CellPos(row + 12, col + 5), (0, 0), (0, 0), (400, 200));

    private static Workbook Open(byte[] file)
    {
        var book = XlsxReader.Read(file, Hu);
        book.Now = () => Today;
        book.Calculator.RecalculateAll();
        return book;
    }

    /// <summary>Everything that can be put into a workbook, on sheets of its own beside what the file had.</summary>
    private static byte[] Everything(int seed)
    {
        var start = (seed % 3) switch
        {
            // Its old button is only sketched, and Excel takes the file for damaged.
            0 when ExcelFiles.Folder is null => VbaSample.Running(),
            0 or 1 => FullSample.Build(true),
            _ => XlsxWriter.Write(Template.All[seed / 3 % Template.All.Count].Make(Hu, Today)),
        };
        var book = Open(start);
        var ed = new Editor(book);
        string[] groups = ["Élelmiszer", "Rezsi", "Utazás", "Ruha"], shops = ["Piac", "Vízmű", "Kisbolt"];
        var random = new Random(7);
        var costs = ed.AddSheet(book.Sheets.Count, "Kiadások");
        Fill(ed, costs, "A1", "Dátum|Kategória|Bolt|Összeg|Megjegyzés/" + string.Join('/', Enumerable.Range(0, 30).Select(i => $"2026.{i % 12 + 1:00}.{i % 27 + 1:00}|{groups[random.Next(4)]}|{shops[random.Next(3)]}|{random.Next(100, 20000)}|{(i % 5 == 0 ? "Kis Éva; Pécs" : "")}")));
        ed.AddRule(costs, [Calc.Range("D2:D31")], new RuleDraft(RuleKind.Cell) { Comparison = Comparison.Greater, First = "10000", Look = new StyleChange { Fill = 0xFFC7CE } });
        ed.AddRule(costs, [Calc.Range("D2:D31")], new RuleDraft(RuleKind.Scale) { Colors = [new Rgb(0xFFFFFF), new Rgb(0x63BE7B)] });
        ed.SetCheck(costs, null, [Calc.Range("B2:B31")], new CheckDraft(CheckKind.List) { Items = [.. groups] });
        ed.SetNote(costs, new CellPos(1, 3), "Ezt ellenőrizni");
        ed.SetLink(costs, new CellPos(0, 7), LinkTarget.From("https://example.org/lista")!, "Honnan");
        ed.AddPicture(costs, FullSample.Picture, Place(40, 8));
        ed.AddChart(costs, new ChartForm(ChartKind.Column), ed.ChartSourceFor(costs, [Calc.Range("C1:D9")]), "Kiadások", Place(2, 8));
        ed.Freeze(costs, 1, 0);

        var customers = ed.AddSheet(book.Sheets.Count, "Ügyfelek");
        Fill(ed, customers, "A1", "Kód|Név|Város/V-01|Minta Mária|Pécs/V-02|Próba Kft.|Győr/V-03|Teszt Elek|Pécs/V-04|Senki Sándor|Eger");
        ed.RenameTable(ed.MakeTable(customers, Calc.Range("A1:C5"), true), "Ügyfél");
        var bills = ed.AddSheet(book.Sheets.Count, "Bizonylatok");
        Fill(ed, bills, "A1", "Szám|Ki|Mennyi|Mikor/1|V-01|1000|2026.01.05/2|V-02|2500|2026.02.06/3|V-01|800|2026.02.09/4|V-03|12000|2026.03.01/5|V-02|999|2026.04.11");
        ed.RenameTable(ed.MakeTable(bills, Calc.Range("A1:D6"), true), "Bizonylat");
        ed.SetLink(book.FindTable("Bizonylat")!, 1, book.FindTable("Ügyfél")!, 0);
        ed.SetColumnRule(book.FindTable("Bizonylat")!, 0, true, true);
        ed.SetForm(book.FindTable("Ügyfél")!, [new FieldLayout("Név") { Label = "Teljes név" }, new FieldLayout("Kód"), new FieldLayout("Város") { IsHidden = true }]);
        ed.AddQuery(book.FindTable("Bizonylat")!, new RecordQuery([new("Szám"), new("Név", "Ki")], [new(new("Város", "Ki"), QueryTest.Equal, "Pécs")]), "Pécsiek", "Kik pécsiek?");

        ed.AddPivot(ed.PivotSourceOf(ed.ListAt(costs, Calc.Range("A1"))), new PivotPlan { Rows = [new PivotBy(1)], Columns = [new PivotBy(0, PivotUnit.Quarters)], Values = [new PivotAsk(3)] }, "Negyedévek");
        ed.AddSlicer(book.FindTable("Bizonylat")!, "Ki", Place(8, 6));
        ed.AddSlicer(book.Sheets.SelectMany(s => s.Pivots.All).Last(), "Dátum", true, Place(12, 1));
        ed.AddSlicer(book.Sheets.SelectMany(s => s.Pivots.All).Last(), "Bolt", false, Place(12, 7));
        ed.AddSummary(ed.ListAt(costs, Calc.Range("A1")), new SummaryPlan(1, GroupUnit.Value, 3, TotalKind.Sum), "Összesen");
        var grouped = ed.DuplicateSheet(costs).Copy;
        ed.RenameSheet(grouped, "Csoportok");
        ed.AddSubtotals(ed.ListAt(grouped, Calc.Range("A1")), new SubtotalPlan(1, TotalKind.Sum, [3]) { Sort = true });

        Recording recording;
        using (var recorder = new Recorder(ed, costs, new CellPos(0, 6)))
        {
            ed.SetInput(costs, 0, 6, "=SZUM(D2:D31)");
            ed.SetStyle(costs, [Calc.Range("G1")], new StyleChange { Bold = true, Format = "#,##0 \"Ft\"" });
            recording = recorder.ToRecording("Összegző", PlayWhere.OpenSheet)!;
        }
        ed.KeepRecording(recording, costs);
        ed.KeepMacro(new Macro("szamozo", "Számozó", "hu", "minden i 1-től 5-ig\n  J{i} = i * 10\nvége"), costs);
        ed.AddButton(costs, book.Recordings.First(r => r.Name == "Összegző"), Place(60, 1));
        return XlsxWriter.Write(book, Kind(book));
    }

    private static XlsxKind Kind(Workbook book) => book.Package?.PartNames.Contains("xl/vbaProject.bin") == true ? XlsxKind.MacroWorkbook : XlsxKind.Workbook;

    // ---- What a workbook says ----

    private static string State(Workbook book) => Calc.State(book) + "\n" + string.Join(";", book.Sheets.SelectMany(s => s.Cells.In(Area.Whole).Where(x => x.Cell.Extra?.Rich is not null).Select(x => $"{s.Name}!{A1.Cell(x.Row, x.Col)} {x.Cell.Extra!.Rich}")))
        + "\n" + book.Lock + "\n" + string.Join(";", book.Styles.CellStylesXml?.Elements().AsEnumerable() ?? []);

    /// <summary>What has to be the same after saving and opening: everything that is seen, and what the program keeps for itself. Not the numbers of parts and styles.</summary>
    private static List<string> Content(Workbook book)
    {
        var all = new List<string>();
        var styles = new Editor(book);
        all.Add($"structure {book.IsStructureLocked}");
        all.AddRange(styles.CellStyles.Where(s => s.IsOwn).Select(s => $"named {s.Name} {s.Look}"));
        foreach (var s in book.Sheets)
        {
            var name = s.Name + ": ";
            all.Add($"{name}{s.State} {s.IsWorksheet} {s.FrozenRows}/{s.FrozenCols} {s.ShowGridLines} {s.FilterArea}");
            all.AddRange(s.Cells.In(Area.Whole).Where(x => !x.Cell.IsBlank || x.Cell.Style > 0).Select(x => $"{name}{A1.Cell(x.Row, x.Col)} ={x.Cell.Formula?.FileText(x.Row, x.Col)} {Shown(x.Cell.Value)} {book.Styles[x.Cell.Style]}"));
            all.AddRange(s.Cells.In(Area.Whole).Where(x => x.Cell.Extra?.Rich is not null).Select(x => $"{name}{A1.Cell(x.Row, x.Col)} letters {string.Join(" ", RichText.Of(book.Styles, x.Cell)?.Parts(book.Styles[x.Cell.Style]).Select(p => $"{p.Start}+{p.Length} {p.Look}") ?? [])}"));
            all.AddRange(s.Cells.In(Area.Whole).Where(x => x.Cell.Style > 0).Select(x => $"{name}{A1.Cell(x.Row, x.Col)} style {styles.StyleNameOf(x.Cell.Style)} box {s.BoxAt(x.Row, x.Col)}"));
            all.Add($"{name}{s.IsProtected} {s.Lock.May}");
            all.AddRange(s.Merges.Select(m => name + "merged " + A1.Range(m)).Order());
            all.Add($"{name}{PageSettings.Of(s)} breaks {string.Join(',', PageBreaks.Of(s).Rows)}|{string.Join(',', PageBreaks.Of(s).Cols)}");
            all.AddRange(s.Notes.All.Select(n => $"{name}note {n.At} {n.Text}").Order());
            all.AddRange(s.Links.All.Select(l => $"{name}link {A1.Range(l.Area)} {l.Target}").Order());
            all.AddRange(Drawing.Of(s).Select(d => $"{name}drawing {d.Kind} {d.Name} {d.From} {d.To} {d.Macro} {(d.Kind == DrawingKind.Chart ? Told(s, d) : null)}"));
            all.AddRange(ShapePicture.Of(s, Drawing.Of(s)).OrderBy(p => p.Key).Select(p => $"{name}shape {p.Key} {string.Join(' ', p.Value.In(new ShapeBox(0, 0, 200, 100)).Select(x => $"{x.Part.Preset} {x.Box} {x.Turn} {x.FlipX}{x.FlipY} {x.Part.Fill} {x.Part.Line} {x.Part.Text?.Plain.ReplaceLineEndings("/")} {x.Part.FormIn(200, 100)!.Ways.Count}"))}"));
            all.AddRange(s.Sparks.All.Select(x => $"{name}spark {x.At} {x.Source} {x.Group.Kind} {x.Group.High} {x.Group.Min}").Order());
            all.AddRange(s.Cells.Rows().Where(r => r.Data.Props.Height is not null || r.Data.Props.Hidden || r.Data.Props.Outline > 0).Select(r => $"{name}row {r.Row + 1} {r.Data.Props.Height} {r.Data.Props.Hidden} {r.Data.Props.Outline}"));
            all.AddRange(s.Columns.Where(c => c.Hidden || c.Outline > 0 || Math.Abs((c.Width ?? s.DefaultColWidth) - s.DefaultColWidth) > 0.001).SelectMany(c => Enumerable.Range(c.First, Math.Min(c.Last - c.First + 1, 60)).Select(i => $"{name}column {i} {c.Width ?? s.DefaultColWidth:0.###} {c.Hidden} {c.Outline}")));
            all.AddRange(s.Rules.All.Select(r => $"{name}rule {r.Kind} {string.Join(' ', r.Areas.Select(A1.Range))}"));
            all.AddRange(s.Checks.All.Select(r => $"{name}check {r.Kind} {string.Join(' ', r.Areas.Select(A1.Range))}"));
            all.AddRange(s.Pivots.All.Select(p => $"{name}pivot {p.Name} {A1.Range(p.Full)}"));
            all.AddRange(book.Slicers.On(s).Select(w => $"{name}slicer {w.Name} {w.Caption} {w.Columns} {w.Level} {w.Cache.Field} {w.Cache.IsFalling} {w.Cache.HidesEmpties} {w.Cache.Chosen} {string.Join(',', w.Cache.Pivots.Select(p => p.Name))}{w.Cache.Table?.Name} "
                + string.Join(' ', new Editor(book).SliceItems(w.Cache).Select(i => (i.HasData ? "" : "~") + (i.IsOn ? $"[{i.Name}]" : i.Name)))).Order());
            all.AddRange(s.Spills.OrderBy(x => x.Key).Select(x => $"{name}spill {x.Key} {Shown(s.ValueAt((int)(x.Key >> 14), (int)(x.Key & 16383)))}"));
        }
        all.AddRange(book.Names.Where(n => !n.Name.StartsWith("_xlnm._FilterDatabase", StringComparison.OrdinalIgnoreCase)).Select(n => $"name {n.Name} {n.Text}").Order());
        all.AddRange(book.Tables.Select(t => $"table {t.Sheet.Name} {t.Name} {A1.Range(t.Area)} {string.Join('|', t.Columns)} {t.StyleName} {book.FormOf(t)?.Fields.Count}").Order());
        all.AddRange(book.Relations.Links.Select(l => $"link {l.Child.Name}.{l.ChildColumnName} {l.Parent.Name}.{l.ParentColumnName} {l.Link.Protects}"));
        all.AddRange(book.Relations.Rules.Select(r => $"rule {r.Table.Name}.{r.Column} {r.Rule.IsRequired} {r.Rule.IsUnique}"));
        all.AddRange(book.Recordings.Select(r => $"recording {r.Id} {r.Name} {r.Digest}"));
        return all;
    }

    /// <summary>A chart in one line: its kinds, its numbers, its lines, and that it can be laid out.</summary>
    private static string Told(Sheet s, Drawing d)
    {
        if (Chart.Of(s, d) is not { } chart)
        {
            return "?";
        }
        var data = ChartData.Of(chart, s);
        var picture = ChartLayout.Of(chart, data, 500, 300, 1, (text, look) => (text.Length * look.Size * 0.5, look.Size * 1.25));
        Assert.All(picture.Shapes.OfType<LineShape>().SelectMany(l => l.Points), p => Assert.True(double.IsFinite(p.X) && double.IsFinite(p.Y)));
        return $"{string.Join('+', chart.Groups.Select(g => $"{g.Kind}{g.Stacking}{string.Join(',', g.Series.SelectMany(x => x.Trends).Select(t => t.Kind))}{g.Bins}"))} {data.Title.ReplaceLineEndings("/")} {string.Join('|', data.Series.Select(x => string.Join(';', x.Values.Take(8).Select(v => v?.ToString("G9", CultureInfo.InvariantCulture)))))} {picture.Hits.Count}";
    }

    /// <summary>The newer errors have no name in the file; as a value (not a result) they become #VALUE!, as in Excel's own files.</summary>
    private static string Shown(CellValue v) => v is { IsError: true, Error: > ErrorCode.GettingData and not ErrorCode.Circular } ? "#VALUE!" : Calc.Text(v);

    private static bool HasNewErrors(Workbook book) => book.Sheets.Any(s => s.Cells.In(Area.Whole).Any(x => x.Cell.Value is { IsError: true, Error: > ErrorCode.GettingData }));

    private static void Same(IReadOnlyList<string> expected, IReadOnlyList<string> now, string what)
    {
        if (!expected.SequenceEqual(now))
        {
            Assert.Fail($"{what}\n- {string.Join("\n- ", expected.Except(now).Take(10))}\n+ {string.Join("\n+ ", now.Except(expected).Take(10))}");
        }
    }

    // ---- What is done with it ----

    private sealed class Hand(Random random, Workbook book)
    {
        private readonly string[] _formulas = ["=SZUM(D2:D31)", "=A1+B2", "=SZUM(A:A)", "=HA(D3>5000;\"sok\";\"kevés\")", "=SZUM(Bizonylat[Mennyi])", "=FKERES(\"V-02\";Ügyfél[#Mind];2;HAMIS)", "=SORSZÁMLISTA(2;2)", "=Kiadások!D2*2", "=DARABTELI(B1:B31;\"Rezsi\")", "=RÉSZÖSSZEG(9;D2:D20)", "=EGYEDI(B2:B12)", "=XKERES(\"V-01\";Bizonylat[Ki];Bizonylat[Mennyi])"];
        private readonly string[] _texts = ["", "12", "3,5", "2026.03.04", "V-01", "V-02", "V-99", "Rezsi", "szöveg", "igaz", "'007", "50%", "1500 Ft", "több\nsor"];

        public Editor Ed { get; } = new(book);

        private Workbook Book => Ed.Book;

        private T Any<T>(IReadOnlyList<T> all) => all[random.Next(all.Count)];

        private bool Rarely(int once) => random.Next(once) == 0;

        private Sheet AnySheet()
        {
            var worksheets = Book.Sheets.Where(s => s.IsWorksheet).ToList();
            return Rarely(3) ? Book.FindSheet("Kiadások") ?? Any(worksheets) : Any(worksheets);
        }

        private Area AnyArea(Sheet s)
        {
            var used = s.UsedArea;
            int r = random.Next(Math.Min(used.Row2 + 3, 60)), c = random.Next(Math.Min(used.Col2 + 2, 12));
            return new Area(r, c, r + random.Next(4), c + random.Next(3));
        }

        private ListPlace AnyList(Sheet s) => Ed.ListAt(s, Area.Of(Math.Min(s.UsedArea.Row2, 1 + random.Next(6)), Math.Min(s.UsedArea.Col2, random.Next(4))));

        private void Table(Action<TableInfo> act)
        {
            if (Book.Tables.Count > 0)
            {
                act(Any(Book.Tables));
            }
        }

        /// <summary>Something done to one of the charts, if there is any.</summary>
        private void Charted(Sheet s, Action<Drawing, Chart> act)
        {
            if (Drawing.Of(s).Select(d => (Drawing: d, Chart: Chart.Of(s, d))).Where(d => d.Chart is not null).ToList() is { Count: > 0 } all && Any(all) is var one)
            {
                act(one.Drawing, one.Chart!);
            }
        }

        private void Drawn(Sheet s, Action<Drawing> act)
        {
            if (Drawing.Of(s) is { Count: > 0 } all)
            {
                act(Any(all));
            }
        }

        /// <summary>By one or two columns, with results shown in any way the panel offers.</summary>
        private PivotPlan AnyPlan(int columns)
        {
            var (first, second) = (random.Next(Math.Min(3, columns)), random.Next(Math.Min(4, columns)));
            PivotBy By(int column) => random.Next(5) switch { 0 => new(column, PivotUnit.Days, 7), 1 => new(column, PivotUnit.Ranges, 500), 2 => new(column, PivotUnit.Months), _ => new(column) };
            return new PivotPlan
            {
                Rows = first == second || Rarely(2) ? [By(first)] : [new(first), By(second)], Values = [new(Math.Min(3, columns - 1), Any([PivotFunction.Sum, PivotFunction.Count]), Any([PivotShow.Plain, PivotShow.Plain, PivotShow.PercentOfTotal, PivotShow.RunningTotal, PivotShow.DifferenceFrom, PivotShow.RankDescending]))],
                LargestFirst = Rarely(3), Top = Rarely(4) ? new PivotTop(1 + random.Next(4), Rarely(3)) : null,
            };
        }

        private void Pivot(Action<PivotTable> act)
        {
            if (Book.Sheets.SelectMany(s => s.Pivots.All).ToList() is { Count: > 0 } all)
            {
                act(Any(all));
            }
        }

        private void Sliced(Action<Slicer> act)
        {
            if (Book.Slicers.All.ToList() is { Count: > 0 } all)
            {
                act(Any(all));
            }
        }

        private void Slice(Slicer w)
        {
            if (w.IsTimeline)
            {
                var (from, to) = w.Cache.Bounds ?? (46023, 46387);
                var first = from + random.Next((int)(to - from) + 1);
                Ed.SliceDays(w, Rarely(4) ? null : (first, first + random.Next(120)));
                return;
            }
            var items = Ed.SliceItems(w.Cache);
            Ed.Slice(w, Rarely(4) || items.Count == 0 ? null : [.. items.Where((_, i) => i == 0 || Rarely(3)).Select(i => i.Name)]);
        }

        private string NewName(string name) => name + random.Next(1000);

        private IEnumerable<DefinedName> Names() => Book.Names.Where(n => !n.IsBuiltIn && !n.IsHidden);

        /// <summary>Where numbers come from, and formulas step by step: at the end of the steps there has to stand what the cell shows, and nothing may have changed.</summary>
        private void LooksInto(Sheet s)
        {
            var before = State(Book);
            var all = s.Cells.In(s.UsedArea).Where(x => x.Cell.Formula is { Tree: not null }).Take(300).Select(x => (x.Row, x.Col)).ToList();
            for (var i = 0; i < 5 && all.Count > 0; i++)
            {
                var (row, col) = Any(all);
                Ed.SourcesOf(s, row, col, out _);
                Ed.UsersOf(s, row, col, 20);
                Ed.InputsOf(s, row, col, 20);
                Ed.OriginOfError(s, row, col);
                if (Ed.IsHiddenAt(s, row, col))
                {
                    Assert.Throws<EditRefusedException>(() => Ed.StepsOf(s, row, col));
                    continue;
                }
                var steps = Ed.StepsOf(s, row, col).All();
                // That there is no room for a result, or that it comes from itself, is no matter of the formula alone.
                if (s.ValueAt(row, col) is not { IsError: true, Error: ErrorCode.Spill or ErrorCode.Circular } && s.Cells.Get(row, col)!.Formula is { CanCalculate: true, Volatile: false } && !steps.Steps.Any(x => x.Note == StepNote.Unknown))
                {
                    Assert.True(Shown(s.ValueAt(row, col)) == Shown(steps.Result), $"{s.Name}!{A1.Cell(row, col)} {steps.Formula}: {Shown(s.ValueAt(row, col))} step by step {Shown(steps.Result)}");
                }
            }
            Ed.UsesOfNames();
            Same([before], [State(Book)], "looking changes nothing");
        }

        /// <summary>Does one thing; what it is comes back at once, so that it can be told when it fails.</summary>
        private void Shaped(Sheet s, Action<Drawing> act)
        {
            if (Drawing.Of(s).Where(d => d is { Kind: DrawingKind.Shape, Button: null }).ToList() is { Count: > 0 } all)
            {
                act(Any(all));
            }
        }

        private ShapeDress AnyLook() => new()
        {
            Fill = Rarely(2) ? random.Next(-1, 0x1000000) : null, Clear = Rarely(4) ? random.NextDouble() : null, Line = Rarely(3) ? random.Next(-1, 0x1000000) : null, Width = Rarely(3) ? random.Next(20) / 2.0 : null, Dash = Rarely(4) ? Any(["solid", "dash", "sysDot"]) : null, Begin = Rarely(4) ? Any(["none", "oval"]) : null,
            End = Rarely(4) ? Any(["triangle", "arrow"]) : null, TextColor = Rarely(4) ? random.Next(0x1000000) : null, TextSize = Rarely(3) ? 6 + random.Next(30) : null, Font = Rarely(5) ? "Arial" : null, Bold = Rarely(3) ? Rarely(2) : null, Side = Rarely(4) ? Any(Enum.GetValues<TextSide>()) : null, Anchor = Rarely(4) ? VAlign.Bottom : null,
        };

        public (string What, Action Act) Next()
        {
            var s = AnySheet();
            Area a = AnyArea(s), b = AnyArea(s);
            var to = AnySheet();
            var at = $" at {s.Name}!{A1.Range(a)}";
            (string, Action) Do(string what, Action act) => (what + at, act);
            // Of a sheet that stays protected there would soon be nothing left to try.
            var shut = Book.Sheets.Where(x => x.IsProtected).ToList();
            return random.Next(150) switch
            {
                143 or 144 => Do("fill by example", () => Book.History.Run("undo.fill", () =>
                {
                    // Names beside each other, and one example: what there is in the cells otherwise has no rule.
                    var (row, col) = (Math.Min(b.Row1, A1.MaxRows - 6), Math.Min(b.Col1, A1.MaxCols - 2));
                    for (var i = 0; i < 6; i++)
                    {
                        Ed.SetInput(s, row + i, col, Any(["Kovács János", "Nagy Éva", "Tóth Anna Mária", "Kis Pál"]));
                    }
                    Ed.SetInput(s, row, col, "Kovács János");
                    Ed.SetInput(s, row, col + 1, "Kovács");
                    Ed.FillByExample(s, new CellPos(row, col + 1));
                })),
                145 or 146 => Do("spelling", () => Book.History.Run("undo.spelling", () =>
                {
                    var walk = new SpellWalk(Ed, s, Rarely(2) ? [a] : null, t => t.Length > 2 ? [(random.Next(t.Length - 1), 1 + random.Next(2))] : [], _ => Rarely(3));
                    for (var i = 0; i < 4 && walk.Next() is not null; i++)
                    {
                        switch (random.Next(4))
                        {
                            case 0: walk.Fix(Any(["jó", "", "5", "=A1", "2026.12.26"])); break;
                            case 1: walk.FixAll(Any(["szó", "="])); break;
                            case 2: walk.Skip(); break;
                            default: walk.SkipAll(); break;
                        }
                    }
                })),
                131 or 132 => Do("shape", () => Ed.AddShape(s, Any([.. ShapeGeometry.Names.Where(ShapeKinds.CanMake), ShapeKinds.TextBox]), Place(b.Row1, b.Col1), Any(_texts), AnyLook(), Rarely(4), Rarely(4))),
                133 or 134 or 135 => Do("dress a shape", () => Shaped(s, d => Ed.DressShape(s, d, AnyLook()))),
                136 => Do("words of a shape", () => Shaped(s, d => Ed.SetShapeText(s, d, Any(_texts) + (Rarely(3) ? "\nmásodik sor" : "")))),
                137 => Do("turn", () => Shaped(s, d => Ed.TurnDrawing(s, d, 15 * random.Next(24), Rarely(3), Rarely(3), Place(b.Row1, b.Col1)))),
                138 => Do("order", () => Drawn(s, d => Ed.OrderDrawing(s, d, Any(Enum.GetValues<LayerMove>())))),
                139 => Do("another shape", () => Shaped(s, d => Ed.SetShapeKind(s, d, Any([.. ShapeGeometry.Names.Where(ShapeKinds.CanMake)])))),
                147 or 148 => Do($"move whole columns to {to.Name}!{A1.Col(b.Col1)}", () => Ed.Paste(Ed.Cut(s, new Area(0, a.Col1, A1.MaxRows - 1, a.Col1 + (a.Col2 - a.Col1) % 3)), to, new Area(0, b.Col1, A1.MaxRows - 1, b.Col1))),
                149 => Do($"move whole rows to {to.Name}!{b.Row1 + 1}", () => Ed.Paste(Ed.Cut(s, new Area(a.Row1, 0, a.Row1 + (a.Row2 - a.Row1) % 3, A1.MaxCols - 1)), to, new Area(b.Row1, 0, b.Row1, A1.MaxCols - 1))),
                140 or 141 => Do("paste a shape", () => Shaped(s, d => Ed.PasteShape(Ed.CopyShape(s, d, Rarely(3)), AnySheet(), Place(b.Row1, b.Col1)))),
                102 or 103 or 104 => Do("letters", () =>
                {
                    var words = s.Cells.In(s.UsedArea).Where(x => x.Cell is { Formula: null, Constant.IsText: true }).Take(400).ToList();
                    var (row, col, cell) = words.Count > 0 ? Any(words) : (a.Row1, a.Col1, new Cell("szöveg", null, 0));
                    var length = Math.Max(1, cell.Constant.Text.Length);
                    Ed.SetLetters(s, row, col, random.Next(length), 1 + random.Next(length), Any<StyleChange>([new() { Bold = Rarely(2) }, new() { Italic = true, Color = random.Next(0x1000000) }, new() { Raise = Any(Enum.GetValues<Raise>()) }, new() { FontSize = 8 + random.Next(20) }, new() { Underline = Underline.Single, Strike = Rarely(2) }]));
                }),
                105 or 106 => Do("typed into letters", () =>
                {
                    var words = s.Cells.In(s.UsedArea).Where(x => x.Cell.Extra?.Rich is not null).Take(400).ToList();
                    var (row, col, cell) = words.Count > 0 ? Any(words) : (a.Row1, a.Col1, new Cell("szöveg", null, 0));
                    var text = cell.Constant.Text;
                    var (from, gone) = (random.Next(text.Length), random.Next(3));
                    Ed.SetInput(s, row, col, text[..from] + Any(["", "új", " ", "x"]) + text[Math.Min(text.Length, from + gone)..]);
                }),
                107 or 108 or 109 => Do("named style", () => Ed.ApplyStyle(s, [a], Any(Ed.CellStyles))),
                110 => Do("keep a style", () => Ed.KeepStyle(Rarely(2) && Ed.CellStyles.FirstOrDefault(x => x.IsOwn) is { } own ? own.Name : NewName("Stílus "), s, a.Row1, a.Col1, Rarely(2))),
                111 when Rarely(2) => Do("delete a style", () => Ed.DeleteStyle(Ed.CellStyles.FirstOrDefault(x => x.IsOwn)?.Name ?? "Normál", s)),
                112 or 113 => Do("boxes", () => Ed.SetBoxes(s, [a], !Rarely(4))),
                114 or 115 => Do("tick", () => Ed.Tick(s, [a, b], Rarely(2))),
                116 => Do("lock", () => Ed.SetStyle(s, [a], new StyleChange { Locked = Rarely(2), HidesFormula = Rarely(3) ? true : null })),
                117 when shut.Count < 2 => Do("protect", () => Ed.Protect(s, (Permissions)random.Next((int)Permissions.All + 1))),
                118 when Rarely(3) && !Book.IsStructureLocked => Do("protect the sheets", () => Ed.ProtectBook()),
                118 or 119 when Book.IsStructureLocked => Do("open the sheets", () => Ed.UnprotectBook()),
                >= 117 and <= 121 when shut.Count > 0 => Do("unprotect", () => Ed.Unprotect(Any(shut))),
                87 or 88 => Do("chart form", () => Charted(s, (d, c) => Ed.SetChartForm(s, d, Any(ChartForm.Offered)))),
                89 => Do("chart series", () => Charted(s, (d, c) => Ed.SetChartSeries(s, d, Any(c.Groups.SelectMany(g => g.Series).ToList()).Index, Any([ChartKind.Column, ChartKind.Line, ChartKind.Area]), Rarely(2)))),
                90 or 91 => Do("trend", () => Charted(s, (d, c) => Ed.SetChartTrend(s, d, Any(c.Groups.SelectMany(g => g.Series).ToList()).Index, Rarely(5) ? null : new ChartTrend(Any(Enum.GetValues<TrendKind>())) { Order = 2 + random.Next(5), Period = 2 + random.Next(4), Forward = random.Next(3), Backward = random.Next(2), ShowsEquation = Rarely(2), ShowsFit = Rarely(2), Intercept = Rarely(4) ? 5 : null }))),
                92 => Do("steps of a chart", () => Charted(s, (d, c) => Ed.SetChartBins(s, d, new ChartBins(Rarely(2) ? 10 * (1 + random.Next(300)) : null, Rarely(2) ? 1 + random.Next(9) : null, Rarely(3) ? 500 : null, Rarely(3) ? 9000 : null)))),
                93 => Do("sums of a chart", () => Charted(s, (d, c) => Ed.SetChartTotals(s, d, Enumerable.Range(0, 4).Select(_ => random.Next(12)).ToHashSet()))),
                94 or 95 when Rarely(2) => Do("paste chart", () => Charted(s, (d, c) => Ed.PasteChart(Ed.CopyChart(s, d, Rarely(2)), AnySheet(), Place(b.Row1, b.Col1)))),
                94 when Rarely(2) => Do("any chart", () => Ed.AddChart(s, Any(ChartForm.Offered), Ed.ChartSourceFor(s, [Rarely(2) ? AnyList(s).Area : a]), Rarely(2) ? null : "Bármi", Place(a.Row1, a.Col1 + 3))),
                95 or 96 => Do("words of a chart", () => Charted(s, (d, c) =>
                {
                    switch (random.Next(4))
                    {
                        case 0: Ed.SetChartTitle(s, d, Any(_texts)); break;
                        case 1: Ed.SetChartLabels(s, d, Rarely(2)); break;
                        case 2: Ed.SetChartLegend(s, d, Any([null, Side.Bottom, (Side?)Side.Right])); break;
                        default: Ed.SetChartColor(s, d, Any(c.Groups.SelectMany(g => g.Series).ToList()).Index, Any([null, 0, -1, (int?)-2]), Rarely(3) ? null : new Rgb(random.Next(0x1000000))); break;
                    }
                })),
                97 or 98 => Do("sparklines", () =>
                {
                    var source = Ed.SparkSourceFor(s, a);
                    var byRow = Rarely(2);
                    Ed.AddSparks(s, s, source, Ed.SparkPlaceFor(s, source, byRow), new SparkLook(Any(Enum.GetValues<SparkKind>())) { High = Rarely(2), Negative = Rarely(3), SameScale = Rarely(3) });
                }),
                99 => Do("look of sparklines", () => Ed.ChangeSparks(s, [s.Sparks.All.FirstOrDefault() is { } x ? Area.Of(x.At.Row, x.At.Col) : a], new SparkLook(Any(Enum.GetValues<SparkKind>())) { Low = Rarely(2), Ends = Rarely(2) })),
                100 => Do("no sparklines", () => Ed.DeleteSparks(s, [a])),
                79 => Do("sort in another way", () =>
                {
                    var list = AnyList(s).Area;
                    var colors = Ed.FilterContentOf(s, list, new XElement("none"), Math.Min(1, list.Cols - 1)).Colors;
                    Ed.Sort(s, list, [colors.Count > 0 && Rarely(2) ? new SortKey(Math.Min(1, list.Cols - 1), Rarely(2)) { On = Any([.. colors]) is { OfText: true } ? SortOn.Text : SortOn.Fill, Color = Any([.. colors]).Color } : new SortKey(random.Next(3), Rarely(2)) { Order = ["Ruha", "5", "Rezsi"], MatchCase = Rarely(2) }], true);
                }),
                80 => Do("sort columns", () => Ed.Sort(s, a, [new SortKey(random.Next(a.Rows), Rarely(2))], Rarely(3), true)),
                81 or 82 when s.FilterArea is { } f => Do("filter in another way", () => Ed.SetFilter(s, f, null, random.Next(f.Cols), Any<FilterChoice>([
                    new() { Top = new TopChoice(1 + random.Next(5), Rarely(2), Rarely(2)) }, new() { Period = Any([FilterChoice.AboveAverage, "thisYear", "Q1", "lastMonth"]) }, new() { Color = new ColorChoice(Rarely(2) ? null : new Rgb(random.Next(0x1000000)), Rarely(2)) },
                    new() { Values = ["Rezsi"], Days = [new DayPart(2026, 1 + random.Next(12)), new DayPart(2025)], Blanks = Rarely(2) }, new() { Rules = [new FilterRule("notEqual", "Rezsi"), new FilterRule("lessThan", "5000")] }]))),
                83 => Do("filter again", () => Ed.Refilter(s)),
                84 or 85 => Do($"paste in another way to {to.Name}!{A1.Range(b)}", () => Ed.Paste(Ed.Copy(s, a), to, b, new PasteHow(Any(Enum.GetValues<PasteWhat>())) { Sum = Rarely(2) ? Any(Enum.GetValues<PasteSum>()) : PasteSum.None, SkipBlanks = Rarely(3), Turned = Rarely(4), Linked = Rarely(5) })),
                86 => Do("fill in another way", () => Ed.Fill(s, a, Rarely(3) ? a with { Col2 = a.Col2 + 3 } : a with { Row2 = a.Row2 + 5 }, Any(Enum.GetValues<FillHow>()))),
                0 => Do("insert rows", () => Ed.InsertRows(s, a.Row1, a.Rows)),
                1 => Do("delete rows", () => Ed.DeleteRows(s, a.Row1, a.Rows)),
                2 => Do("insert columns", () => Ed.InsertCols(s, a.Col1, 1)),
                3 when Rarely(2) => Do("delete columns", () => Ed.DeleteCols(s, a.Col1, 1)),
                4 or 5 => Do($"copy to {to.Name}!{A1.Range(b)}", () => Ed.Paste(Ed.Copy(s, a), to, b, Any([PasteWhat.All, PasteWhat.All, PasteWhat.Values, PasteWhat.Formats]), Rarely(4))),
                6 or 7 => Do($"cut to {to.Name}!{A1.Range(b)}", () => Ed.Paste(Ed.Cut(s, a), to, b)),
                8 => Do("clear", () => Ed.Clear(s, [a], !Rarely(4), Rarely(3))),
                9 => Do("fill", () => Ed.Fill(s, a, a with { Row2 = a.Row2 + 3 }, Rarely(3))),
                10 => Do("sort", () => Ed.Sort(s, AnyList(s).Area, [new SortKey(random.Next(3), Rarely(2))], true)),
                11 => Do("format", () => Ed.SetStyle(s, [a], new StyleChange { Bold = Rarely(2), Fill = random.Next(0x1000000), Format = Any(["General", "#,##0", "yyyy.mm.dd", "0%"]) })),
                12 => Do("borders", () => Ed.SetBorders(s, [a], Any([BorderKind.All, BorderKind.Outline, BorderKind.None]))),
                13 => Do("insert cells", () => Ed.InsertCells(s, a, Rarely(2))),
                14 => Do("delete cells", () => Ed.DeleteCells(s, a, Rarely(2))),
                15 => Do("note", () => Ed.SetNote(s, a.TopLeft, Rarely(4) ? "" : NewName("jegyzet "))),
                16 => Do("link", () => Ed.SetLink(s, a.TopLeft, LinkTarget.From("https://example.org/" + random.Next(9))!, Rarely(2) ? "oda" : null)),
                17 => Do("merge", () => Ed.Merge(s, a, Rarely(2))),
                18 => Do("group", () => Ed.Group(s, !Rarely(3), a.Row1, a.Row2)),
                19 => Do("fold", () => Ed.ShowLevel(s, !Rarely(3), 1 + random.Next(3))),
                20 => Do("subtotals", () => Ed.AddSubtotals(AnyList(s), new SubtotalPlan(random.Next(3), Any(Editor.SubtotalKinds), [3]) { Sort = !Rarely(4) })),
                21 => Do("no subtotals", () => Ed.RemoveSubtotals(AnyList(s))),
                22 => Do("no repeats", () => Ed.RemoveRepeats(Ed.FindRepeats(AnyList(s), [random.Next(3)]))),
                23 when Rarely(3) => Do("list without repeats", () => Ed.CopyWithoutRepeats(Ed.FindRepeats(AnyList(s), [1]), NewName("Egyszer "))),
                24 => Do("split", () => Ed.SplitText(new ListPlace(s, a, false), a with { Col2 = a.Col1 }, new SplitPlan { Marks = " ;" }, Rarely(2))),
                25 when Rarely(3) => Do("summary", () =>
                {
                    var list = AnyList(s);
                    Ed.AddSummary(list, new SummaryPlan(random.Next(list.Area.Cols), GroupUnit.Value, Math.Min(3, list.Area.Cols - 1), Any([TotalKind.Sum, TotalKind.Average, TotalKind.Count])), NewName("Össz "));
                }),
                26 => Do("filter", () => Ed.ToggleFilter(s, Area.Of(1, 1))),
                27 when s.FilterArea is { } f => Do("filter by", () => Ed.SetFilter(s, f, null, Math.Min(1, f.Cols - 1), new FilterChoice { Values = ["Rezsi", "Ruha"] })),
                28 => Do("show all", () => Ed.ShowAll(s)),
                29 when Rarely(3) => Do("table", () => Ed.MakeTable(s, Area.Of(a.Row1, a.Col1), true)),
                30 => Do("rename table", () => Table(t => Ed.RenameTable(t, NewName("Tábla_")))),
                31 => Do("totals row", () => Table(t => Ed.SetTotalsRow(t, Rarely(2)))),
                32 => Do("table rows", () => Table(t => Ed.InsertTableRows(t, t.DataArea.Row1 + random.Next(t.DataArea.Rows), 1 + random.Next(2)))),
                33 => Do("no table rows", () => Table(t => Ed.DeleteTableRows(t, t.DataArea.Row1, t.DataArea.Row1))),
                34 when Rarely(5) => Do("plain list", () => Table(t => Ed.MakePlain(t, Rarely(2)))),
                35 => Do("table style", () => Table(t => Ed.SetTableDress(t, new TableDress(Any(["TableStyleMedium2", "TableStyleLight9", "TableStyleDark3"]), Rarely(2), true)))),
                36 when Rarely(3) => Do("add sheet", () => Ed.AddSheet(random.Next(Book.Sheets.Count), NewName("Lap "))),
                37 when Book.Sheets.Count < 16 => Do("copy sheet", () => Ed.DuplicateSheet(s)),
                38 when Book.Sheets.Count > 9 || Rarely(8) => Do("delete sheet", () => Ed.DeleteSheet(s)),
                39 => Do("rename sheet", () => Ed.RenameSheet(s, NewName("Új & 'név' "))),
                40 => Do("move sheet", () => Ed.MoveSheet(s, random.Next(Book.Sheets.Count))),
                41 when Rarely(3) => Do("chart", () => Ed.AddChart(s, new ChartForm(Any([ChartKind.Column, ChartKind.Line, ChartKind.Pie])), Ed.ChartSourceFor(s, [AnyList(s).Area]), "Rajz", Place(a.Row1, a.Col1 + 3))),
                42 => Do("move drawing", () => Drawn(s, d => Ed.PlaceDrawing(s, d, Place(b.Row1, b.Col1), true))),
                43 when Rarely(3) => Do("delete drawing", () => Drawn(s, d => Ed.DeleteDrawing(s, d))),
                44 => Do("picture", () => Ed.AddPicture(s, FullSample.Picture, Place(a.Row1, a.Col1))),
                45 when Rarely(3) => Do("pivot", () =>
                {
                    var source = Ed.PivotSourceOf(AnyList(s));
                    Ed.AddPivot(source, AnyPlan(source.Names.Count), NewName("Kim "), Rarely(3) ? (s, new CellPos(random.Next(8), Math.Min(200, s.UsedArea.Col2 + 2))) : null);
                }),
                46 or 47 => Do("refresh pivot", () => Pivot(p => Ed.RefreshPivot(p))),
                48 when Rarely(2) => Do("change pivot", () => Pivot(p => Ed.ChangePivot(p, AnyPlan(Ed.SourceOf(p).Names.Count)))),
                48 => Do("fold pivot", () => Pivot(p =>
                {
                    var folds = Enumerable.Range(p.Body.Row1, Math.Min(60, p.Body.Rows)).Select(r => Ed.PivotFoldAt(p, r, p.Body.Col1)).OfType<PivotFold>().ToList();
                    if (folds.Count > 0)
                    {
                        var fold = Any([.. folds]);
                        Ed.FoldPivot(p, fold.Field, Rarely(3) ? null : fold.Item, !fold.Folded);
                    }
                })),
                49 when Rarely(4) => Do("plain pivot", () => Pivot(p => Ed.MakePivotPlain(p))),
                50 => Do("form", () => Table(t => Ed.SetForm(t, [.. t.Columns.Reverse().Select(c => new FieldLayout(c) { Label = Rarely(2) ? "Mező" : "" })]))),
                51 => Do("write in form", () => Table(t =>
                {
                    var records = new TableRecords(Ed, t, e => ("", e is EditRefusedException or CheckFailedException ? "" : throw new InvalidOperationException("form", e)));
                    if (records.Fields.Count > 0)
                    {
                        records.Write(random.Next(records.Count + 1), random.Next(records.Fields.Count), Any(_texts), Rarely(2));
                    }
                })),
                52 => Do("column rule", () => Table(t => Ed.SetColumnRule(t, random.Next(t.Columns.Count), Rarely(2), Rarely(2)))),
                53 when Rarely(2) => Do("query", () => Table(t => Ed.AddQuery(t, new RecordQuery([.. t.Columns.Take(3).Select(c => new QueryField(c))], [new(new(t.Columns[0]), QueryTest.Filled)]), NewName("Kérd "), "Mi van kitöltve?"))),
                54 => Do("rule", () => Ed.AddRule(s, [a], new RuleDraft(RuleKind.Cell) { Comparison = Comparison.Less, First = "100", Look = new StyleChange { Color = 0xFF0000 } })),
                55 => Do("check", () => Ed.SetCheck(s, null, [a], new CheckDraft(CheckKind.Whole) { Comparison = Comparison.AtLeast, First = "0", Level = CheckLevel.Tell })),
                56 when Book.Recordings.FirstOrDefault(r => r.Recording is not null) is { Recording: { } r } => Do("play", () => new Player(Ed, r, s, a.TopLeft).PlayAll()),
                57 when Book.Recordings.FirstOrDefault(r => r.Macro is not null) is { Macro: { } m } => Do("macro", () => new MacroRunner(Ed, MacroProgram.Read(m.Text, m.Language, Book), s, [a], null).RunAll()),
                58 when VbaProgram.Find(Book, "Összesít") is { } v => Do("Excel macro", () => new VbaRunner(Ed, VbaProgram.Read(Book, v.Module, v.Procedure), s, [a]).RunAll(_ => null)),
                59 => Do("replace", () => Ed.ReplaceAll(s, new FindOptions(Any(["Rezsi", "V-0", "1"])), Any(["Számla", "2", "V-1"]))),
                62 when Rarely(2) => Do("new slicer", () => Table(t => Ed.AddSlicer(t, Any(t.Columns), Place(a.Row1, 8 + random.Next(4))))),
                62 or 63 => Do("new pivot slicer", () => Pivot(p =>
                {
                    var f = Any(Ed.SliceFields(p));
                    Ed.AddSlicer(p, f.Name, f.HasDays && !Rarely(3), Place(a.Row1, 6 + random.Next(4)));
                })),
                >= 64 and < 70 => Do("slice", () => Sliced(w => Slice(w))),
                70 => Do("slicer look", () => Sliced(w => Ed.SetSlicerLook(w, new SlicerLook { Caption = Any(_texts), Columns = random.Next(1, 4), IsFalling = Rarely(2), HidesEmpties = Rarely(2), Level = Any([TimeLevel.Days, TimeLevel.Quarters]) }))),
                71 => Do("connect slicer", () => Sliced(w => Ed.ConnectSlicer(w, [.. Ed.SliceTables(w.Cache).Where(t => t.IsOn || Rarely(2)).Select(t => t.Table)]))),
                72 when Rarely(4) => Do("delete slicer", () => Sliced(Ed.DeleteSlicer)),
                73 => Do("page", () => Ed.SetPage(s, (PageSettings.Of(s) with
                {
                    Landscape = Rarely(2), FitWidth = Rarely(2), Wide = random.Next(1, 4), FitHeight = Rarely(3), Header = Any(["", "&C&P / &N", "&L&A&RKis && Nagy"]), OtherFirst = Rarely(3), FirstHeader = Any(["", "&LCím"]),
                    TitleRows = Rarely(2) ? (a.Row1, a.Row2) : null, TitleCols = Rarely(2) ? (a.Col1, a.Col2) : null, Notes = Any([NotesOnPaper.None, NotesOnPaper.AtEnd]),
                }).Print([.. new[] { a, b, a with { Row1 = a.Row1 + 9, Row2 = a.Row2 + 9 } }.Take(random.Next(4))]))),
                74 or 75 => Do("page break", () => Ed.BreakPage(s, a, Rarely(2), !Rarely(3))),
                76 when Rarely(4) => Do("no page breaks", () => Ed.ClearBreaks(s)),
                122 => Do("name", () => Ed.SetName(null, NewName("Név_"), Any(["27%", "=" + A1.Range(a), "=SZUM(D2:D31)*2", "szöveg", "=D2+1", "=HA(A1>1;1;2)"]), s, a.TopLeft, Rarely(3) ? s : null, Rarely(2) ? "Mire való" : null)),
                123 or 124 when Names().ToList() is { Count: > 0 } names => Do("change name", () =>
                {
                    var name = Any(names);
                    Ed.SetName(name, Rarely(2) ? NewName("Más_") : name.Name, Rarely(2) ? null : Any(["5%", "=" + A1.Range(b), "=" + Any(names).Name + "+1"]), s, a.TopLeft, null, Rarely(3) ? "" : null);
                }),
                125 when Names().ToList() is { Count: > 6 } names => Do("delete name", () => Ed.DeleteName(Any(names), s)),
                126 when Names().ToList() is { Count: > 0 } names => Do("use name", () => Ed.SetInput(s, a.Row1, a.Col1, "=" + Any(names).Name)),
                127 or 128 => Do("goal", () =>
                {
                    var results = s.Cells.In(s.UsedArea).Where(x => x.Cell.Formula is not null).Take(200).Select(x => new CellPos(x.Row, x.Col)).ToList();
                    var target = results.Count > 0 ? Any(results) : a.TopLeft;
                    var inputs = Ed.InputsOf(s, target.Row, target.Col, 20);
                    var (on, row, col) = inputs.Count > 0 ? Any(inputs) : (s, b.Row1, b.Col1);
                    // Whatever is looked for, the search itself changes nothing.
                    var before = State(Book);
                    var search = Ed.SeekGoal(s, target, random.Next(-1000, 20000), on, new CellPos(row, col)).Run();
                    Same([before], [State(Book)], "a search changes nothing");
                    if (search.Value is not null)
                    {
                        Ed.SetGoal(search, true);
                    }
                }),
                129 or 130 => Do("look into", () => LooksInto(s)),
                60 or 61 => Do("formula", () => Ed.SetInput(s, a.Row1, a.Col1, Any(_formulas))),
                _ => Do("type", () => Ed.SetInput(s, a.Row1, a.Col1, Any(_texts), true)),
            };
        }
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void AWorkbookWithEverythingLastsLong(int seed)
    {
        var random = new Random(seed);
        var clock = Stopwatch.StartNew();
        var book = Open(Everything(seed));
        var macros = book.Package!.Bytes("xl/vbaProject.bin");
        var hand = new Hand(random, book);
        var steps = Range().Steps;
        int done = 0, refused = 0, saved = 0, off = 0;
        var log = new List<string>();
        string Told(string what) => $"seed {seed}, step {log.Count}: {what}, after\n  {string.Join("\n  ", log.TakeLast(12))}";
        for (var i = 0; i < steps; i++)
        {
            var before = State(book);
            var package = book.Package;
            var position = book.History.Position;
            var (what, act) = hand.Next();
            log.Add(what);
            // Every other step is called off somewhere on its way, as the user can. (Macros and recordings have an end of their own.)
            var sign = i % 2 == 0 || what.Contains("macro", StringComparison.OrdinalIgnoreCase) || what.StartsWith("play", StringComparison.Ordinal) ? StopSign.None() : new StopSign { AskedAt = random.Next(1 << random.Next(1, 14)) + 1 };
            try
            {
                sign.Watch(() =>
                {
                    act();
                    return true;
                });
                done++;
            }
            catch (CalledOffException)
            {
                off++;
                log[^1] += $" – called off at {sign.Looks}";
                Same(before.Split(['\n', ';']), State(book).Split(['\n', ';']), Told("called off, but not as before"));
                Assert.True(ReferenceEquals(package, book.Package) && position == book.History.Position, Told("called off, but something has changed in the file"));
                continue;
            }
            catch (Exception e) when (e is EditRefusedException or CheckFailedException or PlayStoppedException or MacroStoppedException or VbaStoppedException)
            {
                refused++;
                log[^1] += " – refused: " + (e is EditRefusedException r ? r.Key : e.Message + " " + e.InnerException?.Message);
                Same(before.Split(['\n', ';']), State(book).Split(['\n', ';']), Told("refused, but not as before"));
                Assert.True(ReferenceEquals(package, book.Package) && position == book.History.Position, Told("refused, but something has changed in the file"));
                continue;
            }
            catch (Exception e)
            {
                Assert.Fail(Told(e.ToString()));
            }
            // Excel would not open such a file.
            var over = book.Tables.SelectMany(t => t.Sheet.Merges.Concat(t.Sheet.FilterArea is { } f ? [f] : []).Concat(book.Tables.Where(o => o != t && o.Sheet == t.Sheet).Select(o => o.Area))
                    .Concat(t.Sheet.Spills.Keys.Select(k => (Row: (int)(k >> 14), Col: (int)(k & 16383))).Select(x => new Area(x.Row, x.Col, x.Row, x.Col)))
                .Where(x => x.Overlaps(t.Area)).Select(x => $"{t.Sheet.Name}: {A1.Range(x)} – {t.Name} {A1.Range(t.Area)}")).ToList();
            Assert.True(over.Count == 0, Told("something lies over a table: " + string.Join("; ", over)));
            var after = State(book);
            var made = book.Package;
            if (book.History.Position != position)
            {
                book.History.Undo();
                Same(before.Split(['\n', ';']), State(book).Split(['\n', ';']), Told("taken back, but not as before"));
                Assert.True(ReferenceEquals(package, book.Package), Told("taken back, but the file is not"));
                if (random.Next(5) == 0)
                {
                    // It stays taken back.
                    log[^1] += " – taken back";
                    continue;
                }
                book.History.Redo();
                Same(after.Split(['\n', ';']), State(book).Split(['\n', ';']), Told("done again, but not the same"));
                Assert.True(ReferenceEquals(made, book.Package), Told("done again, but the file is not"));
            }
            else
            {
                Same(before.Split(['\n', ';']), after.Split(['\n', ';']), Told("changed without a step"));
            }
            if (i % 12 == 11 || i == steps - 1)
            {
                book.Calculator.RecalculateAll();
                Same(after.Split(['\n', ';']), State(book).Split(['\n', ';']), Told("worked out anew, but not the same"));
                byte[] file;
                Workbook again;
                try
                {
                    file = XlsxWriter.Write(book, Kind(book));
                    XlsxWriter.Verify(book, file);
                    again = Open(file);
                    PreservationTests.AssertValid(file);
                }
                catch (Exception e)
                {
                    Assert.Fail(Told("saving: " + e));
                    return;
                }
                Same(after.Split(['\n', ';']), State(book).Split(['\n', ';']), Told("saving has changed it"));
                Same(Content(book), Content(again), Told("opened again, but not the same"));
                Assert.True((macros is null && again.Package!.Bytes("xl/vbaProject.bin") is null) || macros!.AsSpan().SequenceEqual(again.Package!.Bytes("xl/vbaProject.bin")), Told("the macros are not the same"));
                if (!HasNewErrors(book))
                {
                    Same([.. book.Sheets.SelectMany(s => s.Pivots.All).Select(p => p.Name + p.IsUnderstood)], [.. again.Sheets.SelectMany(s => s.Pivots.All).Select(p => p.Name + p.IsUnderstood)], Told("opened again, and pivot tables are not understood in the same way"));
                }
                saved++;
                if (random.Next(3) > 0)
                {
                    // The work goes on with the file that was opened again.
                    book = again;
                    hand = new Hand(random, book);
                }
            }
        }
        output.WriteLine($"seed {seed}: {done} done, {refused} refused, {off} called off, {saved} times saved and opened, {book.Sheets.Count} sheets, {book.Package!.PartNames.Count()} parts, {clock.Elapsed.TotalSeconds:0.0} s");
        Assert.True(done > steps / 4, $"only {done} of {steps} could be done");
    }

    /// <summary>Opening and saving again and again adds nothing and loses nothing.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void SavingAgainAndAgainChangesNothing(int start)
    {
        var file = Everything(start);
        var content = Content(Open(file));
        var parts = new List<int>();
        for (var i = 0; i < 25; i++)
        {
            var book = Open(file);
            var sheet = book.Sheets.First(s => s.Name == "Kiadások");
            new Editor(book).SetInput(sheet, 1, 3, (1000 + i).ToString(CultureInfo.InvariantCulture));
            file = XlsxWriter.Write(book, Kind(book));
            XlsxWriter.Verify(book, file);
            parts.Add(OoxmlPackage.Read(file).PartNames.Count());
        }
        PreservationTests.AssertValid(file);
        Assert.Single(parts.Distinct());
        var last = Open(file);
        new Editor(last).SetInput(last.FindSheet("Kiadások")!, 1, 3, Calc.Text(Open(Everything(start)).FindSheet("Kiadások")!.ValueAt(1, 3)));
        Same(content, Content(last), "after 25 rounds");
    }
}
