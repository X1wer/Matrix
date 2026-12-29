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
/// <remarks>MATRIX_LONG=100-140x400 tries other seeds with more steps each; a short round runs with every test. MATRIX_LONG_KEEP names a folder for every file that is saved on the way.</remarks>
public partial class LongRunTests(ITestOutputHelper output)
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
        // On a busy computer a "what if" table would be left behind now and then.
        book.Calculator.MostForTables = TimeSpan.MaxValue;
        book.Calculator.RecalculateAll();
        return book;
    }

    /// <summary>Everything that can be put into a workbook, on sheets of its own beside what the file had.</summary>
    private static byte[] Everything(int seed)
    {
        var start = Beginnings && seed % 8 > 3 ? Beginning(seed % 8) : (seed % 3) switch
        {
            // Its old button is only sketched, and Excel takes the file for damaged.
            0 when ExcelFiles.Folder is null && Environment.GetEnvironmentVariable("MATRIX_LONG_KEEP") is null => VbaSample.Running(),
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

        var loan = ed.AddSheet(book.Sheets.Count, "Hitel");
        Fill(ed, loan, "A1", "Hitel|10000000/Kamat|7,2%/Évek|20/Részlet|=-RÉSZLET(B2;B3;B1)/Kamat összesen|=B4*B3-B1");
        ed.SaveCase(loan, "Olcsó", [(new CellPos(1, 1), 0.05), (new CellPos(2, 1), null)], "Ha a bank enged");
        ed.SaveCase(loan, "Hosszú", [(new CellPos(2, 1), 30)]);
        ed.MakeWhatIfTable(loan, new WhatIfTable([new(null, new CellPos(3, 1), "Részlet"), new(null, new CellPos(4, 1), "Kamat")], new(new CellPos(1, 1), "Kamat", [.05, .06, .07]), null, new CellPos(0, 4)));
        ed.MakeWhatIfTable(loan, new WhatIfTable([new(null, new CellPos(3, 1), "Részlet")], new(new CellPos(1, 1), "Kamat", [.05, .06]), new(new CellPos(2, 1), "Évek", [10, 20, 30]), new CellPos(8, 4)));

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
            all.Add($"{name}{s.State} {s.IsWorksheet} {s.FrozenRows}/{s.FrozenCols} from {s.FrozenFrom} {s.ShowGridLines} {s.FilterArea}");
            all.Add($"{name}window {s.ViewAs} {s.Zoom} {(s.Cut is { } cut ? $"{cut.Down:0} {cut.Across:0}" : "whole")}");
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
            all.AddRange(s.IsWorksheet ? s.Cases.All.Select(x => $"{name}case {x.Name} {x.Comment} {string.Join(' ', x.Cells.Select(c => $"{c.At}={c.Text}"))} {string.Join(' ', s.Cases.Results)}") : []);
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
        return $"{string.Join('+', chart.Groups.Select(g => $"{g.Kind}{g.Stacking}{string.Join(',', g.Series.SelectMany(x => x.Trends).Select(t => t.Kind))}{g.Bins}{string.Join(',', g.Series.SelectMany(x => x.Errors).Select(e => $"{e.Kind}{e.Across}{e.Plus}{e.Minus}{e.Amount}"))}{g.Series[0].Box}"))} {chart.Table is not null} {data.Title.ReplaceLineEndings("/")} {string.Join('|', data.Series.Select(x => string.Join(';', x.Values.Take(8).Select(v => v?.ToString("G9", CultureInfo.InvariantCulture)))))} {picture.Hits.Count}";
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

    internal sealed partial class Hand(Random random, Workbook book)
    {
        private readonly string[] _formulas = ["=SZUM(D2:D31)", "=A1+B2", "=SZUM(A:A)", "=HA(D3>5000;\"sok\";\"kevés\")", "=SZUM(Bizonylat[Mennyi])", "=FKERES(\"V-02\";Ügyfél[#Mind];2;HAMIS)", "=SORSZÁMLISTA(2;2)", "=Kiadások!D2*2", "=DARABTELI(B1:B31;\"Rezsi\")", "=RÉSZÖSSZEG(9;D2:D20)", "=EGYEDI(B2:B12)", "=XKERES(\"V-01\";Bizonylat[Ki];Bizonylat[Mennyi])",
            "=GROUPBY(B1:B31;D1:D31;SZUM;3)", "=GROUPBY(Kiadások!B2:C31;Kiadások!D2:D31;VÍZSZ.HALMOZÁS(SZUM;DARAB);;2;-3)", "=PIVOTBY(B2:B20;C2:C20;D2:D20;ÁTLAG)", "=TRIMRANGE(A1:F40)", "=FÜGG.HALMOZÁS(A1:B5;D1:E3)", "=KÉPZ.ÖSSZEG(A1:A5;\"1+i\")",
            "=XMLSZŰRÉS(\"<a><b>1</b><b>x</b></a>\";\"//b\")", "=PERCENTOF(D2:D9;D2:D31)", "=SORBA.RENDEZ(A1:D12;2)", "=SZUM(TRIMRANGE(D:D))", "=BYROW(A2:D9;SZUM)", "=SZŰRŐ(A2:C31;D2:D31>5000;\"-\")"];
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

        /// <summary>Cases kept, shown, compared and deleted.</summary>
        private void Cases(Sheet s, Area a, Area b)
        {
            if (!s.IsWorksheet)
            {
                return;
            }
            var all = s.Cases.All;
            var results = s.Cells.In(s.UsedArea).Where(x => x.Cell.Formula is not null).Take(100).Where(_ => Rarely(8)).Take(3).Select(x => new CellPos(x.Row, x.Col)).ToList();
            switch (random.Next(all.Count > 0 ? 9 : 2))
            {
                case 0 or 1:
                    var cells = (from r in Enumerable.Range(a.Row1, a.Rows) from c in Enumerable.Range(a.Col1, a.Cols) select new CellPos(r, c)).Where(p => Editor.CanBeInCase(s, p)).ToList();
                    Ed.SaveCase(s, Rarely(3) && all.Count > 0 ? Any(all).Name : "Eset " + random.Next(9), [.. cells.Select(p => (p, Rarely(3) ? (CellValue?)null : Any<CellValue>([5, .25, "szöveg", "007", true, CellValue.Empty, -12345.678])))], Any(_texts), Rarely(4) && all.Count > 0 ? Any(all).Name : null);
                    break;
                case 2:
                    Ed.DeleteCase(s, Any(all).Name);
                    break;
                case 3:
                    Ed.SetCaseResults(s, results);
                    break;
                case 4:
                    Ed.ReportCases(s, results, new Dictionary<CellPos, string>(), "Esetek");
                    break;
                default:
                    var one = Any(all).Name;
                    var over = Rarely(4);
                    var before = State(Book);
                    var seen = Ed.LookAtCase(s, one, results, over);
                    Same([before], [State(Book)], "looking at a case changes nothing");
                    var formulas = s.Cells.In(Area.Whole).Count(x => x.Cell.Formula is not null);
                    Ed.ShowCase(s, one, over, true);
                    Assert.True(over || formulas == s.Cells.In(Area.Whole).Count(x => x.Cell.Formula is not null), "a case puts nothing in place of a formula");
                    if (!seen.Cells.Any(c => c.IsFormula))
                    {
                        Assert.All(seen.Results, r => Assert.True(r.Then == s.ValueAt(r.At.Row, r.At.Col) || s.Cells.Get(r.At.Row, r.At.Col)?.Formula is null or { Volatile: true }, $"{s.Name}!{r.At}: {Shown(r.Then)} was promised, {Shown(s.ValueAt(r.At.Row, r.At.Col))} has come"));
                    }
                    break;
            }
        }

        /// <summary>"What if" tables made, changed at their edges and deleted.</summary>
        private void WhatIf(Sheet s, Area a, Area b)
        {
            if (!s.IsWorksheet)
            {
                return;
            }
            var tables = DataTables.In(s);
            if (tables.Count > 0 && Rarely(2))
            {
                var t = Any(tables);
                var results = t.ArrayArea!.Value;
                switch (random.Next(4))
                {
                    case 0:
                        Ed.DeleteWhatIfTable(s, t);
                        break;
                    case 1:
                        Ed.SetInput(s, results.Row1, results.Col1, "5");
                        break;
                    default:
                        Ed.SetInput(s, results.Row1 + random.Next(results.Rows), results.Col1 - 1, Any(_texts), true);
                        break;
                }
                return;
            }
            var formulas = s.Cells.In(s.UsedArea).Where(x => x.Cell.Formula is not null).Take(200).Select(x => new CellPos(x.Row, x.Col)).ToList();
            var target = formulas.Count > 0 ? Any(formulas) : a.TopLeft;
            var inputs = Ed.InputsOf(s, target.Row, target.Col, 20).Where(i => i.Sheet == s).Select(i => new CellPos(i.Row, i.Col)).ToList();
            var first = inputs.Count > 0 ? Any(inputs) : b.TopLeft;
            var before = State(Book);
            Ed.Matters(s, first, s, target);
            Same([before], [State(Book)], "asking changes nothing");
            var at = Rarely(3) ? b.TopLeft : new CellPos(b.Row1, Math.Min(200, s.UsedArea.Col2 + 2));
            Ed.MakeWhatIfTable(s, new WhatIfTable([new(null, target, "Mi")], new(first, "Ha", [1, 2.5, -3]), Rarely(2) ? new(inputs.Count > 1 ? Any(inputs) : new CellPos(a.Row1, a.Col1), "És", [10, 20]) : null, at), Rarely(2));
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

        /// <summary>The arrangement a table has with one thing about it changed: what comes from groups, calculated fields and totals of its own goes along.</summary>
        private void Rearrange(PivotTable t)
        {
            var source = Ed.SourceOf(t);
            if (Ed.PlanOf(t, source) is not { } p)
            {
                return;
            }
            var by = new PivotBy(random.Next(source.Names.Count), Rarely(4) ? PivotUnit.Months : null) { Alone = false };
            by = by.Unit is not null && Rarely(2) ? by with { Alone = true } : by;
            var totals = p.Rows.Concat(p.Columns).SelectMany(b => b.Parts).Where(_ => Rarely(2)).ToDictionary(b => b, _ => (IReadOnlyList<PivotFunction>)(Rarely(3) ? [] : [.. Enum.GetValues<PivotFunction>().Where(_ => Rarely(4))]));
            var hands = Ed.PivotHandNames(t).Select(h => new PivotBy(source.Names.ToList().IndexOf(h.Column)) { Hand = h.Name }).Where(h => h.Column >= 0).ToList();
            var own = Ed.PivotOwnFields(t).Select(f => new PivotAsk(-1) { Own = f.Name }).ToList();
            Ed.ChangePivot(t, random.Next(12) switch
            {
                0 => p with { Rows = [.. p.Rows, by] },
                1 => p with { Rows = [by, .. p.Rows] },
                2 when p.Rows.Count > 1 => p with { Rows = [.. p.Rows.Skip(1)] },
                3 => p with { Columns = p.Columns.Count > 0 ? [] : [by] },
                4 => p with { Filters = p.Filters.Count > 0 ? [] : [by] },
                5 => p with { ValuesDown = !p.ValuesDown, ValuesAt = null, Values = p.Values.Count > 1 ? p.Values : [.. p.Values, new(Math.Min(3, source.Names.Count - 1), PivotFunction.Count)] },
                6 => p with { Totals = totals },
                7 when hands.Count > 0 => p with { Rows = [Any([.. hands]), .. p.Rows] },
                8 when own.Count > 0 => p with { Values = [.. p.Values, Any([.. own])] },
                9 when p.Values.Count > 1 => p with { Values = [.. p.Values.Skip(1)] },
                10 => p with { LargestFirst = !p.LargestFirst, KeepsOrder = false },
                _ => p with { Top = p.Top is null ? new PivotTop(1 + random.Next(5)) : null, KeepsFilters = false },
            });
        }

        /// <summary>Groups put together, changed and taken apart.</summary>
        private void Regroup(PivotTable t)
        {
            if (Ed.PivotColumnsToGroup(t) is not { Count: > 0 } columns)
            {
                return;
            }
            var column = Any([.. columns]);
            var hand = Ed.PivotPartiesOf(t, column);
            List<string> all = [.. hand.Alone, .. hand.Groups.SelectMany(g => g.Items)];
            var some = all.Where(_ => Rarely(3)).Take(20).DefaultIfEmpty(all.Count > 0 ? all[0] : "x").ToList();
            switch (random.Next(5))
            {
                case 0 when hand.Groups.Count > 0:
                    Ed.UngroupPivot(t, column, Rarely(3) ? null : Any([.. hand.Groups]).Name);
                    break;
                case 1 when hand.Groups.Count > 0:
                    Ed.RenamePivotGroup(t, column, Any([.. hand.Groups]).Name, "Név " + random.Next(1000));
                    break;
                case 2 when hand.Groups.Count > 0:
                    Ed.GroupPivot(t, column, some, "Csop " + random.Next(6), null, Any([.. hand.Groups]).Name);
                    break;
                default:
                    Ed.GroupPivot(t, column, some, "Csop " + random.Next(6));
                    break;
            }
        }

        /// <summary>Calculated fields added, changed and deleted.</summary>
        private void Calculate(PivotTable t)
        {
            var fields = Ed.PivotOwnFields(t);
            var old = fields.Count > 0 && Rarely(2) ? Any([.. fields]).Name : null;
            if (old is not null && Rarely(2))
            {
                Ed.RemovePivotField(t, old);
                return;
            }
            var desk = Ed.PivotDeskOf(t, old);
            string Name() => desk.Numbers.Count == 0 ? "7" : "'" + Any([.. desk.Numbers]).Replace("'", "''", StringComparison.Ordinal) + "'";
            var typed = random.Next(6) switch { 0 => $"{Name()}/{Name()}", 1 => $"{Name()}*1,27", 2 => $"HA({Name()}>100;{Name()};0)", 3 => $"KEREKÍTÉS({Name()}/3;1)-{Name()}", 4 => $"MAX({Name()};{Name()};10)", _ => $"HAHIBA(1/({Name()}-{Name()});-1)" };
            Ed.SetPivotField(t, old, Rarely(3) && old is not null ? old : "Szám " + random.Next(1000), desk.Try(typed).Formula);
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

        private Suspect? AnyMark(Sheet s) => s.IsWorksheet && s.Suspects.All(50) is { Count: > 0 } all ? Any(all) : null;

        /// <summary>Something done to several sheets at once; whatever one of them refuses changes none.</summary>
        private (string, Action) Together(Sheet front, Area a, Area b, Func<string, Action, (string, Action)> tell)
        {
            var may = Book.Sheets.Where(Editor.MayJoin).ToList();
            var others = may.Where(x => x != front && Rarely(2)).Take(3).ToList();
            var clip = Ed.Copy(front, b);
            Area rows = a with { Col1 = 0, Col2 = A1.MaxCols - 1 }, columns = a with { Row1 = 0, Row2 = A1.MaxRows - 1 };
            var (what, edit) = random.Next(10) switch
            {
                0 or 1 => ("type", (Action<Sheet>)(s => Ed.SetInput(s, a.Row1, a.Col1, Any(_texts), true))),
                2 => ("looks", s => Ed.SetStyle(s, [a], new StyleChange { Bold = true, Fill = 0xFFEECC })),
                3 => ("clear", s => Ed.Clear(s, [a])),
                4 or 5 => ("insert rows", s => Ed.InsertRows(s, rows.Row1, rows.Rows)),
                6 => ("insert columns", s => Ed.InsertCols(s, columns.Col1, columns.Cols)),
                7 => ("delete rows", s => Ed.DeleteRows(s, rows.Row1, rows.Rows)),
                8 => ("paste", s => Ed.Paste(clip, s, a)),
                _ => ("borders", s => Ed.SetBorders(s, [a], BorderKind.All)),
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

        public (string What, Action Act) Next()
        {
            var s = AnySheet();
            Area a = AnyArea(s), b = AnyArea(s);
            var to = AnySheet();
            var at = $" at {s.Name}!{A1.Range(a)}";
            (string, Action) Do(string what, Action act) => (what + at, act);
            // Of a sheet that stays protected there would soon be nothing left to try.
            var shut = Book.Sheets.Where(x => x.IsProtected).ToList();
            // More_ is what came later (cycles 37 to 47, together with what was there).
            if (More(s, a, b, to, Do) is { } more)
            {
                return more;
            }
            return random.Next(200) switch
            {
                181 => Do("window cut", () => Ed.CutWindow(s, Rarely(4) ? null : new WindowCut(Rarely(3) ? 0 : 30 + random.Next(500), Rarely(3) ? 0 : 60 + random.Next(700)))),
                182 => Do("looked at", () => Ed.LookAt(s, Any(Enum.GetValues<ViewKind>()), random.Next(3), random.Next(3))),
                185 or 186 or 187 => Do("connect", () =>
                {
                    if (Ed.TieTargets(s).Where(t => t.Id > 0).Select(t => t.Id).ToList() is { Count: > 1 } all && Any(all) is var from)
                    {
                        Ed.ConnectShapes(s, Any(["straightConnector1", "bentConnector3", "curvedConnector3"]), LineEnd.On(from), Rarely(5) ? LineEnd.Loose(random.Next(5_000_000), random.Next(5_000_000)) : LineEnd.On(Any([.. all.Where(x => x != from)])), AnyLook());
                    }
                }),
                188 => Do("tie", () =>
                {
                    if (Drawing.Of(s).Where(d => d.Name.StartsWith("Vonal", StringComparison.Ordinal)).ToList() is { Count: > 0 } lines && Ed.TieTargets(s) is { Count: > 0 } all)
                    {
                        Ed.TieLine(s, Any(lines), LineEnd.On(Any(all).Id), Rarely(2) ? LineEnd.Loose(random.Next(5_000_000), random.Next(5_000_000)) : LineEnd.On(Any(all).Id));
                    }
                }),
                189 or 190 or 191 => Do("group", () => Ed.GroupShapes(s, [.. Drawing.Of(s).Where(d => Ed.WhyNotGrouped(s, d) is null).OrderBy(_ => random.Next()).Take(2 + random.Next(4))])),
                192 or 193 => Do("ungroup", () =>
                {
                    if (Drawing.Of(s).Where(d => Ed.WhyNotUngrouped(s, d) is null).ToList() is { Count: > 0 } groups)
                    {
                        Ed.UngroupShape(s, Any(groups));
                    }
                }),
                194 => Do("icon", () => Ed.AddIcon(s, Any(ShapeIcons.Groups.SelectMany(g => g.Names).ToList()), Place(b.Row1, b.Col1), Any(_texts), AnyLook())),
                195 or 196 => Do("diagram", () => Ed.AddDiagram(s, new DiagramForm(Any(Enum.GetValues<DiagramKind>()), Any(Enum.GetValues<DiagramColors>())), string.Join("\n", Enumerable.Range(0, 1 + random.Next(8)).Select(i => (i > 0 && Rarely(2) ? "- " : "") + Any(_texts) + " " + i)), Place(b.Row1, b.Col1))),
                197 or 198 or 199 => Do("change a diagram", () =>
                {
                    if (Drawing.Of(s).Where(d => Ed.DiagramOf(s, d) is not null).ToList() is { Count: > 0 } diagrams && Any(diagrams) is var one)
                    {
                        Ed.ChangeDiagram(s, one, Rarely(2) ? null : new DiagramForm(Any(Enum.GetValues<DiagramKind>()), Any(Enum.GetValues<DiagramColors>()), Rarely(3) ? 12 : 0), Rarely(2) ? null : Ed.DiagramOf(s, one)!.Value.List + "\nMég egy");
                    }
                }),
                183 or 184 => Do("break moved", () => Ed.MoveBreak(s, Rarely(2), a.Row1 + 1, b.Row1 + random.Next(3), Rarely(3) ? 10 + random.Next(120) : null)),
                170 or 171 or 172 => Do("cases", () => Cases(Rarely(3) ? Book.FindSheet("Hitel") ?? s : s, a, b)),
                173 or 174 or 175 => Do("what if", () => WhatIf(Rarely(3) ? Book.FindSheet("Hitel") ?? s : s, a, b)),
                176 or 177 => Do("forecast", () =>
                {
                    var on = Rarely(2) ? Book.FindSheet("Kiadások") ?? s : s;
                    var list = Ed.ForecastListAt(on, Area.Of(random.Next(1, 8), random.Next(5)));
                    var plan = new ForecastPlan(on, list.Data with { Col1 = Any(list.Values), Col2 = 0 } is var d ? d with { Col2 = d.Col1 } : default, list.Times.Count > 0 && Rarely(2) ? list.Times[0] : null, 1 + random.Next(5), Any([0, 0, 2, 4]), .9, Rarely(2)) { GapsAreZero = Rarely(3) };
                    var before = State(Book);
                    var view = Ed.LookAhead(plan);
                    Same([before], [State(Book)], "looking ahead changes nothing");
                    if (Rarely(3))
                    {
                        var made = Ed.MakeForecast(plan, "Előre");
                        var at = Enumerable.Range(0, made.UsedArea.Row2 + 1).First(r => made.Cells.Get(r, 2)?.Formula?.FileText(r, 2).Contains("FORECAST.ETS", StringComparison.Ordinal) == true);
                        Assert.Equal(view.Next[0].Value, made.ValueAt(at, 2).Number, 6);
                    }
                }),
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
                // In the window these are two steps, on purpose; here every edit is taken back with one.
                179 or 180 => Do("a slip that is put right", () => Book.History.Run("undo.type", () =>
                {
                    var typed = Any(["hgoy", "az öszesen", "Pénetk", "Hétfö 5", "jaunár 5", "nem hgoy"]);
                    var had = Ed.EditText(s, b.Row1, b.Col1);
                    Ed.SetInput(s, b.Row1, b.Col1, typed);
                    if (Ed.CorrectionFor(s, b.TopLeft, typed, had, new AutoCorrect("hu-HU", new Dictionary<string, string>(), _ => false, _ => null)) is { } right)
                    {
                        Ed.CorrectTyped(s, b.TopLeft, null, right.Text);
                        Assert.Equal(right.Text, s.ValueAt(Editor.Owner(s, b.TopLeft).Row, Editor.Owner(s, b.TopLeft).Col).Text);
                    }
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
                150 or 151 or 152 or 153 or 154 => Together(s, a, b, Do),
                158 or 159 => Do("rearrange pivot", () => Pivot(Rearrange)),
                160 or 161 => Do("group in pivot", () => Pivot(Regroup)),
                162 or 163 => Do("calculate in pivot", () => Pivot(Calculate)),
                155 or 156 or 157 => Do("gather", () =>
                {
                    var from = Ed.SheetsWithNumbers.Where(_ => Rarely(2)).Take(5).ToList();
                    var plan = new GatherPlan(from.Count == 0 ? [.. Ed.SheetsWithNumbers.Take(3)] : from, Any(Enum.GetValues<GatherBy>()), Any(GatherPlan.Kinds), Rarely(2));
                    if (plan.Sheets.Count == 0 || Ed.Gather(plan).Results > 1500)
                    {
                        return;
                    }
                    var before = plan.Sheets.Select(x => (x.Xml, x.Cells.In(Area.Whole).Count())).ToList();
                    Ed.Gather(plan, "Együtt", Rarely(3) ? (to, b.TopLeft) : null, Rarely(2));
                    Assert.Equal(before, plan.Sheets.Select(x => (x.Xml, x.Cells.In(Area.Whole).Count())));
                }),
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
                89 => Do("chart series", () => Charted(s, (d, c) => Ed.SetChartSeries(s, d, Any(c.Groups.SelectMany(g => g.Series).ToList()).Index, Any([ChartKind.Column, ChartKind.Line, ChartKind.Area, ChartKind.Bar, ChartKind.Scatter]), Rarely(2)))),
                90 or 91 => Do("trend", () => Charted(s, (d, c) => Ed.SetChartTrend(s, d, Any(c.Groups.SelectMany(g => g.Series).ToList()).Index, Rarely(5) ? null : new ChartTrend(Any(Enum.GetValues<TrendKind>())) { Order = 2 + random.Next(5), Period = 2 + random.Next(4), Forward = random.Next(3), Backward = random.Next(2), ShowsEquation = Rarely(2), ShowsFit = Rarely(2), Intercept = Rarely(4) ? 5 : null }))),
                92 => Do("steps of a chart", () => Charted(s, (d, c) => Ed.SetChartBins(s, d, new ChartBins(Rarely(2) ? 10 * (1 + random.Next(300)) : null, Rarely(2) ? 1 + random.Next(9) : null, Rarely(3) ? 500 : null, Rarely(3) ? 9000 : null)))),
                93 => Do("sums of a chart", () => Charted(s, (d, c) => Ed.SetChartTotals(s, d, Enumerable.Range(0, 4).Select(_ => random.Next(12)).ToHashSet()))),
                94 or 95 when Rarely(2) => Do("paste chart", () => Charted(s, (d, c) => Ed.PasteChart(Ed.CopyChart(s, d, Rarely(2)), AnySheet(), Place(b.Row1, b.Col1)))),
                94 when Rarely(2) => Do("any chart", () => Ed.AddChart(s, Any(ChartForm.Offered), Ed.ChartSourceFor(s, [Rarely(2) ? AnyList(s).Area : a]), Rarely(2) ? null : "Bármi", Place(a.Row1, a.Col1 + 3))),
                95 or 96 => Do("words of a chart", () => Charted(s, (d, c) =>
                {
                    switch (random.Next(8))
                    {
                        case 4 or 5:
                            var look = new ErrorLook(!Rarely(4), Rarely(2), Any(Enum.GetValues<ErrorKind>()), 1 + random.Next(20), s.Name, a, b);
                            Ed.SetChartErrors(s, d, Any(c.Groups.SelectMany(g => g.Series).ToList()).Index, Rarely(4), Rarely(5) ? null : look with { Down = look.Down || !look.Up });
                            break;
                        case 6: Ed.SetChartTable(s, d, !Rarely(3)); break;
                        case 7: Ed.SetChartBox(s, d, new ChartBox(Rarely(2), Rarely(2), Rarely(2), Rarely(2), Rarely(2))); break;
                        case 0: Ed.SetChartTitle(s, d, Any(_texts)); break;
                        case 1: Ed.SetChartLabels(s, d, Rarely(2)); break;
                        case 2: Ed.SetChartLegend(s, d, Any([null, Side.Bottom, (Side?)Side.Right])); break;
                        default: Ed.SetChartColor(s, d, Any(c.Groups.SelectMany(g => g.Series).ToList()).Index, Any([null, 0, 3, -1, -3, (int?)-2]), Rarely(3) ? null : new Rgb(random.Next(0x1000000))); break;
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
                    Ed.Sort(s, list, [colors.Count > 0 && Rarely(2) ? new SortKey(Math.Min(1, list.Cols - 1), Rarely(2)) { On = Any([.. colors]) is { OfText: true } ? SortOn.Text : SortOn.Fill, Color = Any([.. colors]).Color } : new SortKey(random.Next(Math.Min(3, list.Cols)), Rarely(2)) { Order = ["Ruha", "5", "Rezsi"], MatchCase = Rarely(2) }], true);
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
                10 when AnyList(s).Area is var list => Do("sort", () => Ed.Sort(s, list, [new SortKey(random.Next(Math.Min(3, list.Cols)), Rarely(2))], true)),
                11 => Do("format", () => Ed.SetStyle(s, [a], new StyleChange { Bold = Rarely(2), Fill = random.Next(0x1000000), Format = Any(["General", "#,##0", "yyyy.mm.dd", "0%"]) })),
                12 => Do("borders", () => Ed.SetBorders(s, [a], Any([BorderKind.All, BorderKind.Outline, BorderKind.None]))),
                13 => Do("insert cells", () => Ed.InsertCells(s, a, Rarely(2))),
                14 => Do("delete cells", () => Ed.DeleteCells(s, a, Rarely(2))),
                15 => Do("note", () => Ed.SetNote(s, a.TopLeft, Rarely(4) ? "" : NewName("jegyzet "))),
                16 => Do("link", () => Ed.SetLink(s, a.TopLeft, LinkTarget.From("https://example.org/" + random.Next(9))!, Rarely(2) ? "oda" : null)),
                17 => Do("merge", () => Ed.Merge(s, a, Rarely(2))),
                18 => Do("group", () => Ed.Group(s, !Rarely(3), a.Row1, a.Row2)),
                19 => Do("fold", () => Ed.ShowLevel(s, !Rarely(3), 1 + random.Next(3))),
                20 when AnyList(s) is { Area.Cols: > 3 } wide => Do("subtotals", () => Ed.AddSubtotals(wide, new SubtotalPlan(random.Next(3), Any(Editor.SubtotalKinds), [3]) { Sort = !Rarely(4) })),
                21 => Do("no subtotals", () => Ed.RemoveSubtotals(AnyList(s))),
                22 => Do("no repeats", () => Ed.RemoveRepeats(Ed.FindRepeats(AnyList(s) is { Area.Cols: > 2 } wide ? wide : throw new EditRefusedException("refused.sparkEmpty"), [random.Next(3)]))),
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
                36 when Rarely(3) => Do("add sheet", () => Ed.AddSheet(1 + random.Next(Book.Sheets.Count), NewName("Lap "))),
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
                49 when Rarely(3) => Do("chart of a pivot", () => Pivot(p => Ed.AddPivotChart(p, new ChartForm(Any([ChartKind.Column, ChartKind.Line, ChartKind.Pie, ChartKind.Bar])), Rarely(2) ? "Rajz" : null, Place(a.Row1, a.Col1 + 3)))),
                49 when Rarely(2) => Do("choose in a pivot", () => Pivot(p =>
                {
                    if (Editor.LeversOf(p) is { Count: > 0 } levers)
                    {
                        var field = Any([.. levers]).Field;
                        Ed.ChoosePivot(p, field, [.. Editor.ItemsOf(p, field).Where(_ => Rarely(3)).Select(i => i.Name)]);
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
                164 or 165 => Do("all right", () => Ed.SetQuiet(s, [a], AnyMark(s)?.Kind ?? Any(Enum.GetValues<SuspectKind>()), !Rarely(3))),
                166 => Do("text like a number", () => Ed.SetInputs(s, [a], a.TopLeft, Any(["'12", "'1 234,5", "'2026.12.01", "'0012", "'12 Ft"]))),
                167 => Do("numbers out of texts", () => Ed.MakeNumbers(s, [a, s.UsedArea])),
                168 or 169 => Do("like the others", () =>
                {
                    var before = State(Book);
                    var mark = AnyMark(s);
                    var there = mark is null ? null : Ed.ProposalFor(s, mark);
                    Same([before], [State(Book)], "looking for slips changes nothing");
                    if (mark is not null && there is { } it)
                    {
                        Ed.SetInput(s, mark.At.Row, mark.At.Col, it.Formula);
                        Assert.True(s.ValueAt(mark.At.Row, mark.At.Col) == it.Result || s.Cells.Get(mark.At.Row, mark.At.Col)?.Formula is not { Volatile: false }, $"{s.Name}!{mark.At} {it.Formula}: {Shown(it.Result)} was promised, {Shown(s.ValueAt(mark.At.Row, mark.At.Col))} has come");
                    }
                }),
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
        int done = 0, refused = 0, saved = 0, off = 0, together = 0, gathered = 0;
        var log = new List<string>();
        string Told(string what) => $"seed {seed}, step {log.Count}: {what} [{Hand.Detail}], after\n  {string.Join("\n  ", log.TakeLast(12))}";
        for (var i = 0; i < steps; i++)
        {
            var before = State(book);
            var package = book.Package;
            var position = book.History.Position;
            Remember(book, before);
            if (Environment.GetEnvironmentVariable("MATRIX_LONG_FILE_AT") == (i + 1).ToString(CultureInfo.InvariantCulture))
            {
                File.WriteAllBytes(Path.Combine(Environment.GetEnvironmentVariable("MATRIX_LONG_LOG")!, $"before-{seed}-{i + 1}.xlsx"), XlsxWriter.Write(book, Kind(book)));
            }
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
                together += what.Contains("sheets together", StringComparison.Ordinal) && book.History.Position != position ? 1 : 0;
                gathered += what.StartsWith("gather", StringComparison.Ordinal) && book.History.Position != position ? 1 : 0;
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
            Watch(book, log);
            // Excel would not open such a file.
            var over = book.Tables.SelectMany(t => t.Sheet.Merges.Concat(t.Sheet.FilterArea is { } f ? [f] : []).Concat(book.Tables.Where(o => o != t && o.Sheet == t.Sheet).Select(o => o.Area))
                    .Concat(t.Sheet.Spills.Keys.Select(k => (Row: (int)(k >> 14), Col: (int)(k & 16383))).Select(x => new Area(x.Row, x.Col, x.Row, x.Col)))
                .Where(x => x.Overlaps(t.Area)).Select(x => $"{t.Sheet.Name}: {A1.Range(x)} – {t.Name} {A1.Range(t.Area)}")).ToList();
            Assert.True(over.Count == 0, Told("something lies over a table: " + string.Join("; ", over)));
            var loose = book.Sheets.Where(x => x.IsWorksheet).SelectMany(x => TiedLineTests.Astray(x).Select(w => x.Name + ": " + w)).ToList();
            Assert.True(loose.Count == 0, Told("a line is not where it is tied to: " + string.Join("; ", loose)));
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
                WalkBack(book, after, Told);
                book.Calculator.RecalculateAll();
                Same(after.Split(['\n', ';']), State(book).Split(['\n', ';']), Told("worked out anew, but not the same"));
                byte[] file;
                Workbook again;
                try
                {
                    file = XlsxWriter.Write(book, Kind(book));
                    XlsxWriter.Verify(book, file);
                    if (Environment.GetEnvironmentVariable("MATRIX_LONG_KEEP") is { Length: > 0 } keep)
                    {
                        // Excel wants the name to say whether there are macros in it.
                        File.WriteAllBytes(Path.Combine(keep, $"{seed}-{i + 1}.{(macros is null ? "xlsx" : "xlsm")}"), file);
                    }
                    again = Open(file);
                    PreservationTests.AssertValid(file);
                }
                catch (Exception e)
                {
                    Assert.Fail(Told("saving: " + e.Message + At(book, e.Message) + "\n" + e));
                    return;
                }
                Same(after.Split(['\n', ';']), State(book).Split(['\n', ';']), Told("saving has changed it"));
                if (!Content(book).SequenceEqual(Content(again)))
                {
                    File.WriteAllBytes(Path.Combine(Path.GetTempPath(), $"matrix-r7-{seed}-{i + 1}.xlsx"), file);
                }
                Same(Content(book), Content(again), Told("opened again, but not the same"));
                Assert.True((macros is null && again.Package!.Bytes("xl/vbaProject.bin") is null) || macros!.AsSpan().SequenceEqual(again.Package!.Bytes("xl/vbaProject.bin")), Told("the macros are not the same"));
                CheckResults(book, Told);
                CheckResults(again, w => Told("opened again: " + w));
                Same(Marks(book), Marks(again), Told("opened again, other cells are to be checked"));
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
                    _way.Clear();
                }
            }
        }
        if (Environment.GetEnvironmentVariable("MATRIX_LONG_LOG") is { Length: > 0 } notes)
        {
            File.WriteAllLines(Path.Combine(notes, $"{seed}.log"), log);
        }
        if (Environment.GetEnvironmentVariable("MATRIX_SAMPLES") is { Length: > 0 } samples)
        {
            // The random window test goes on with it.
            File.WriteAllBytes(Path.Combine(samples, $"monkey-{800 + seed}.{(macros is null ? "xlsx" : "xlsm")}"), XlsxWriter.Write(book, Kind(book)));
        }
        output.WriteLine($"seed {seed}: {done} done ({together} on several sheets together, {gathered} gathered), {refused} refused, {off} called off, {saved} times saved and opened, {book.Sheets.Count} sheets, {book.Package!.PartNames.Count()} parts, {clock.Elapsed.TotalSeconds:0.0} s");
        Assert.True(done > steps / 4, $"only {done} of {steps} could be done");
    }

    /// <summary>What stands in the cell a message names, and what fills it.</summary>
    private static string At(Workbook book, string message)
    {
        var place = System.Text.RegularExpressions.Regex.Match(message, "cell (.+)!([A-Z]+[0-9]+) ");
        if (!place.Success || book.FindSheet(place.Groups[1].Value) is not { } s)
        {
            return "";
        }
        var (r, c) = Calc.At(place.Groups[2].Value);
        static string Said(Formula? f) => f is null ? "none" : $"{A1.Cell(f.Row, f.Col)} {f.Kind} ={Printer.Print(f.Tree!, FormulaSyntax.English, f.Row, f.Col)} [{f.Result}] fills {f.Filled}, results {f.Results?.Rows}×{f.Results?.Cols}, can {f.CanCalculate}, kept {f.KeepsLast}, stored {f.HasStoredResult}";
        return $": value [{s.ValueAt(r, c)}], constant [{s.Cells.Get(r, c)?.Constant}], formula {Said(s.Cells.Get(r, c)?.Formula)}, spilled from {Said(s.Spills.GetValueOrDefault(Sheet.Key(r, c)))}";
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
