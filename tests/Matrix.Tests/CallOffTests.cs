// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using Matrix.Common.Editing;
using Matrix.Common.Files;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Charts;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;
using Matrix.Sheets.Shapes;
using Matrix.Sheets.Pivots;
using Xunit;
using Xunit.Abstractions;
using SortKey = Matrix.Sheets.Editing.SortKey;

namespace Matrix.Tests;

/// <summary>
/// The user calls off what takes long. Wherever that happens, the workbook has to be what it was before, to the last cell, and has to
/// go on as if nothing had been.
/// </summary>
public class CallOffTests(ITestOutputHelper output)
{
    private static readonly CultureInfo Hu = CultureInfo.GetCultureInfo("hu-HU");

    /// <summary>A list with formulas, looks, notes, hidden rows and sums, a table and a pivot table on sheets of their own.</summary>
    private static Calc Sample(int rows = 40)
    {
        var c = new Calc("hu-HU");
        var (ed, s) = (c.Ed, c.S);
        string[] kinds = ["Élelmiszer", "Rezsi", "Utazás", "Ruha", "Élelmiszer "], names = ["Kovács János", "Nagy Éva", "Tóth Anna", "Kis Pál"];
        c.Fill("A1", "Dátum|Fajta|Név|Összeg|Kétszer|Futó/" + string.Join('/', Enumerable.Range(0, rows).Select(i => $"2026.{i % 12 + 1:00}.{i % 27 + 1:00}|{kinds[i * 7 % 5]}|{names[i * 3 % 4]}|{(i * 7919 % 1000) + 0.5:0.0}|=D{i + 2}*2|=SZUM(D$2:D{i + 2})")));
        c["H1"] = $"=SZUM(D2:D{rows + 1})";
        c["H2"] = "=SZUM(D:D)";
        c["H3"] = "=SORSZÁMLISTA(3)";
        c["H7"] = $"=FKERES(\"Rezsi\";B2:D{rows + 1};3;HAMIS)";
        // Groups made by formulas, beside everything else.
        c["AB1"] = $"=GROUPBY(B1:C{rows + 1};D1:D{rows + 1};SZUM;3)";
        c["AG1"] = $"=PIVOTBY(B2:B{rows + 1};C2:C{rows + 1};D2:D{rows + 1};ÁTLAG)";
        ed.SetStyle(s, [Calc.Range("A1:F1")], new StyleChange { Bold = true });
        ed.SetStyle(s, [Calc.Range("B5:B9")], new StyleChange { Fill = 0xFFFF00 });
        ed.SetNote(s, new CellPos(3, 1), "Ezt nézd meg");
        ed.AddRule(s, [Calc.Range($"D2:D{rows + 1}")], new RuleDraft(RuleKind.Cell) { Comparison = Comparison.Greater, First = "500", Look = new StyleChange { Fill = 0xFFC7CE } });
        ed.SetHeight(s, 11, 11, 30);
        ed.ToggleFilter(s, Calc.Range($"A1:F{rows + 1}"));
        ed.DefineName("Összegek", s, Calc.Range($"D2:D{rows + 1}"));
        // Texts that look like numbers, some of them called all right.
        for (var i = 0; i < 20; i++)
        {
            ed.SetInput(s, i, 10, $"'{i * 3},5");
        }
        ed.SetQuiet(s, [Calc.Range("K3:K8")], SuspectKind.TextNumber, true);
        var bills = ed.AddSheet(1, "Számlák");
        for (var i = 0; i <= 20; i++)
        {
            ed.SetInput(bills, i, 0, i == 0 ? "Szám" : i.ToString(Hu));
            ed.SetInput(bills, i, 1, i == 0 ? "Ki" : names[i % 4]);
            ed.SetInput(bills, i, 2, i == 0 ? "Mennyi" : (i * 37 % 100).ToString(Hu));
        }
        ed.MakeTable(bills, Calc.Range("A1:C21"), true);
        ed.AddPivot(ed.PivotSourceOf(ed.ListAt(s, Calc.Range("A1"))), new PivotPlan { Rows = [new PivotBy(1)], Values = [new PivotAsk(3)] }, "Fajták");
        ed.SetInput(s, rows + 4, 0, "=Számlák!C3+D3");
        ed.SaveCase(s, "Drága", [(new CellPos(1, 3), 5000), (new CellPos(2, 3), 6000)]);
        // Shapes with a line between them, a group, a diagram.
        TiedLineTests.Shape(c, "rect", 1500, 100);
        TiedLineTests.Shape(c, "ellipse", 1800, 400);
        ed.ConnectShapes(s, "straightConnector1", LineEnd.On(Drawing.Of(s)[^2].Id), LineEnd.On(Drawing.Of(s)[^1].Id));
        TiedLineTests.Shape(c, "rect", 1500, 700);
        TiedLineTests.Shape(c, "rect", 1800, 700);
        ed.GroupShapes(s, [.. Drawing.Of(s).TakeLast(2)]);
        ed.AddDiagram(s, new DiagramForm(DiagramKind.List), "Alma\nKörte", TiedLineTests.Put(s, 1500, 900, 400, 200));
        ed.MakeWhatIfTable(s, new WhatIfTable([new(null, new CellPos(0, 7), "Összesen")], new(new CellPos(1, 3), "Első", [100, 200, 300]), null, new CellPos(50, 9)));
        return c;
    }

    private static readonly Dictionary<string, Action<Editor, Sheet>> Edits = new()
    {
        ["sort"] = (ed, s) => ed.Sort(s, ed.ListRegion(s, Calc.Range("C5")), [new SortKey(2, true), new SortKey(3, false)], true),
        ["window cut"] = (ed, s) => ed.CutWindow(s, new WindowCut(100, 200)),
        ["other view"] = (ed, s) => ed.LookAt(s, ViewKind.Pages),
        ["page break moved"] = (ed, s) => ed.MoveBreak(s, true, 20, 40, 70),
        ["sort by words"] = (ed, s) => ed.Sort(s, Calc.Range("A1:F41"), [new SortKey(1, false) { Order = ["Ruha", "Rezsi"] }], true),
        ["insert rows"] = (ed, s) => ed.InsertRows(s, 4, 3),
        ["delete rows"] = (ed, s) => ed.DeleteRows(s, 4, 3),
        ["insert columns"] = (ed, s) => ed.InsertCols(s, 1, 2),
        ["delete columns"] = (ed, s) => ed.DeleteCols(s, 1, 1),
        ["insert cells"] = (ed, s) => ed.InsertCells(s, Calc.Range("H1:H2"), true),
        ["delete cells"] = (ed, s) => ed.DeleteCells(s, Calc.Range("H1:H1"), true),
        ["clear"] = (ed, s) => ed.Clear(s, [Calc.Range("B2:E30")]),
        ["clear everything"] = (ed, s) => ed.Clear(s, [Calc.Range("B2:E30")], contents: true, formats: true),
        ["looks"] = (ed, s) => ed.SetStyle(s, [Calc.Range("A2:F41")], new StyleChange { Italic = true, Fill = 0xCCFFCC }),
        ["borders"] = (ed, s) => ed.SetBorders(s, [Calc.Range("A2:F41")], BorderKind.All),
        ["typed everywhere"] = (ed, s) => ed.SetInputs(s, [Calc.Range("J1:L40")], new CellPos(0, 9), "=D2+1"),
        ["a formula that makes groups"] = (ed, s) => ed.SetInput(s, 0, 40, "=GROUPBY(A2:C41;D2:E41;VÍZSZ.HALMOZÁS(SZUM;DARAB;LAMBDA(x;MAX(x)));;2)"),
        ["worked out here"] = (ed, s) => ed.WorkOutHere(s, new CellPos(0, 27)),
        ["fill"] = (ed, s) => ed.Fill(s, Calc.Range("E2:F3"), Calc.Range("E2:F70"), false),
        ["fill by example"] = (ed, s) => ed.FillByExample(s, new CellPos(1, 6), null),
        ["copy and paste"] = (ed, s) => ed.Paste(ed.Copy(s, Calc.Range("A1:F41")), s, Calc.Range("N3")),
        ["paste turned"] = (ed, s) => ed.Paste(ed.Copy(s, Calc.Range("A1:F41")), s, Calc.Range("N3"), new PasteHow { Turned = true }),
        ["paste added"] = (ed, s) => ed.Paste(ed.Copy(s, Calc.Range("D2:D41")), s, Calc.Range("D2"), new PasteHow(PasteWhat.Values) { Sum = PasteSum.Add }),
        ["cut and paste"] = (ed, s) => ed.Paste(ed.Cut(s, Calc.Range("A1:F41")), s, Calc.Range("N3")),
        ["a word put right everywhere"] = (ed, s) =>
        {
            var walk = new SpellWalk(ed, s, null, t => t == "Rezsi" || t.StartsWith("Ezt", StringComparison.Ordinal) ? [(0, t == "Rezsi" ? 5 : 3)] : [], _ => false);
            walk.Next();
            walk.FixAll("Lakás");
        },
        ["a slip put right in many cells"] = (ed, s) => ed.CorrectTyped(s, new CellPos(1, 1), [Calc.Range("B2:B30")], "összesen"),
        ["replace"] = (ed, s) => ed.ReplaceAll(s, new FindOptions("e") { InFormulas = true }, "x"),
        ["filter"] = (ed, s) => ed.SetFilter(s, Calc.Range("A1:F41"), null, 1, new FilterChoice { Rules = [new FilterRule("equal", "R*")] }),
        ["table"] = (ed, s) => ed.MakeTable(s, Calc.Range("A1:F41"), true),
        ["sort a table"] = (ed, s) => ed.Sort(s.Book.FindSheet("Számlák")!, Calc.Range("A1:C21"), [new SortKey(2, true)], true),
        ["totals of a table"] = (ed, s) => ed.SetTotalsRow(s.Book.Tables[0], true),
        ["rows into a table"] = (ed, s) => ed.InsertTableRows(s.Book.Tables[0], 5, 4),
        ["repeats"] = (ed, s) => ed.RemoveRepeats(ed.FindRepeats(ed.ListAt(s, Calc.Range("A1")), [1, 2])),
        ["subtotals"] = (ed, s) => ed.AddSubtotals(ed.ListAt(s, Calc.Range("A1")), new SubtotalPlan(1, TotalKind.Sum, [3]) { Sort = true }),
        ["summary"] = (ed, s) => ed.AddSummary(ed.ListAt(s, Calc.Range("A1")), new SummaryPlan(1, GroupUnit.Value, 3, TotalKind.Sum), "Összesen"),
        ["gather by place"] = (ed, s) => ed.Gather(new GatherPlan([.. s.Book.Sheets.Where(x => x.IsWorksheet).Take(3)], GatherBy.Place, TotalKind.Sum, false), "Együtt"),
        ["gather by labels"] = (ed, s) => ed.Gather(new GatherPlan([s, s.Book.FindSheet("Számlák")!], GatherBy.Labels, TotalKind.Max, true), "Együtt"),
        ["keep a case"] = (ed, s) => ed.SaveCase(s, "Harmadik", [.. Enumerable.Range(1, 30).Select(i => (new CellPos(i, 3), (CellValue?)(i * 2.0)))]),
        ["show a case"] = (ed, s) => ed.ShowCase(s, "Drága"),
        ["cases beside each other"] = (ed, s) => ed.ReportCases(s, [new CellPos(0, 7), new CellPos(1, 7)], new Dictionary<CellPos, string>(), "Esetek"),
        ["a what if table"] = (ed, s) => ed.MakeWhatIfTable(s, new WhatIfTable([new(null, new CellPos(0, 7), "Összesen")], new(new CellPos(1, 3), "Első", [.. Enumerable.Range(1, 40).Select(i => i * 10.0)]), new(new CellPos(2, 3), "Második", [1, 2, 3]), new CellPos(3, 14))),
        ["delete a what if table"] = (ed, s) => ed.DeleteWhatIfTable(s, DataTables.In(s)[0]),
        ["looking ahead"] = (ed, s) =>
        {
            Smoothing.Forget();
            ed.MakeForecast(new ForecastPlan(s, Calc.Range("D2:D41"), null, 10, 0, .9, false), "Előre");
        },
        ["rows on several sheets"] = (ed, s) => OnAll(ed, s, x => ed.InsertRows(x, 1, 2)),
        ["typed on several sheets"] = (ed, s) => OnAll(ed, s, x => ed.SetInputs(x, [Calc.Range("J1:L40")], new CellPos(0, 9), "=D2+1")),
        ["looks on several sheets"] = (ed, s) => OnAll(ed, s, x => ed.SetStyle(x, [Calc.Range("J2:M41")], new StyleChange { Italic = true })),
        ["split"] = (ed, s) =>
        {
            var (list, column) = ed.SplitColumnFor(s, Calc.Range("C2"));
            ed.SplitText(list, column, new SplitPlan(), insert: true);
        },
        ["copy a sheet"] = (ed, s) => ed.DuplicateSheet(s),
        ["what is called all right"] = (ed, s) => ed.SetQuiet(s, [Calc.Range("E2:E9"), Calc.Range("F4:F5")], SuspectKind.Differs, true),
        ["numbers out of texts"] = (ed, s) => ed.MakeNumbers(s, [Calc.Range("K1:L40")]),
        ["delete a sheet"] = (ed, s) => ed.DeleteSheet(s.Book.FindSheet("Számlák")!),
        ["rename a sheet"] = (ed, s) => ed.RenameSheet(s.Book.FindSheet("Számlák")!, "Más név"),
        ["refresh a pivot table"] = (ed, s) => ed.RefreshPivot(s.Book.Sheets.SelectMany(x => x.Pivots.All).First()),
        ["groups in a pivot table"] = (ed, s) => ed.GroupPivot(s.Book.Sheets.SelectMany(x => x.Pivots.All).First() is var t ? t : null!, ed.PivotColumnsToGroup(t)[0], [.. ed.PivotPartiesOf(t, ed.PivotColumnsToGroup(t)[0]).Alone.Take(2)], "Együtt"),
        ["a calculated field in a pivot table"] = (ed, s) => ed.SetPivotField(s.Book.Sheets.SelectMany(x => x.Pivots.All).First() is var t ? t : null!, null, "Számítás", ed.PivotDeskOf(t, null) is var desk ? desk.Try("'" + desk.Numbers[0].Replace("'", "''", StringComparison.Ordinal) + "'*2").Formula : ""),
        ["a chart of a pivot table"] = (ed, s) => ed.AddPivotChart(s.Book.Sheets.SelectMany(x => x.Pivots.All).First(), new ChartForm(ChartKind.Column), null, PivotChartTests.Place),
        ["choose in a pivot table"] = (ed, s) => ed.ChoosePivot(s.Book.Sheets.SelectMany(x => x.Pivots.All).First() is var t ? t : null!, Editor.LeversOf(t)[0].Field, [Editor.ItemsOf(t, Editor.LeversOf(t)[0].Field)[0].Name]),
        ["a line between two shapes"] = (ed, s) => ed.ConnectShapes(s, "bentConnector3", LineEnd.On(Drawing.Of(s).First(d => d.Name == "Alakzat 1").Id), LineEnd.On(Drawing.Of(s).First(d => d.Name == "Alakzat 2").Id)),
        ["a shape with a line moves"] = (ed, s) => ed.PlaceDrawing(s, Drawing.Of(s).First(d => d.Name == "Alakzat 1"), TiedLineTests.Put(s, 900, 700, 120, 60), false),
        ["shapes together"] = (ed, s) => ed.GroupShapes(s, [.. Drawing.Of(s).Where(d => d.Name is "Alakzat 1" or "Alakzat 2" or "Vonal 3")]),
        ["shapes apart"] = (ed, s) => ed.UngroupShape(s, Drawing.Of(s).First(d => d.Name.StartsWith("Csoport", StringComparison.Ordinal))),
        ["a diagram"] = (ed, s) => ed.AddDiagram(s, new DiagramForm(DiagramKind.Tree), "Nagymama\n- Péter\n- Kati", TiedLineTests.Put(s, 900, 700, 500, 260)),
        ["another diagram"] = (ed, s) => ed.ChangeDiagram(s, Drawing.Of(s).First(Editor.IsDiagram), new DiagramForm(DiagramKind.Cycle), "Egy\nKettő\nHárom"),
        ["arrange a pivot table"] = (ed, s) => ed.ChangePivot(s.Book.Sheets.SelectMany(x => x.Pivots.All).First(), new PivotPlan { Rows = [new PivotBy(2)], Columns = [new PivotBy(1)], Values = [new PivotAsk(3, PivotFunction.Count)] }),
    };

    /// <summary>All sheets that can be are worked on together, for this one edit.</summary>
    private static void OnAll(Editor ed, Sheet s, Action<Sheet> edit)
    {
        ed.SetTogether([.. s.Book.Sheets.Where(Editor.MayJoin)]);
        Assert.True(ed.IsTogether);
        try
        {
            ed.OnEach(s, Area.Of(0, 0), edit);
        }
        finally
        {
            ed.SetTogether([]);
        }
    }

    public static IEnumerable<object[]> Names() => Edits.Keys.Select(k => new object[] { k });

    private static string State(Workbook book) => Calc.State(book) + "\n" + string.Join(";", book.Sheets.Select(s => s.State + " " + s.UsedArea)) + string.Join(";", book.Sheets.SelectMany(s => s.Pivots.All).Select(p => p.Name + A1.Range(p.Full)));

    private static void Same(string expected, string now, string what)
    {
        if (expected != now)
        {
            string[] a = expected.Split(['\n', ';']), b = now.Split(['\n', ';']);
            Assert.Fail($"{what}\n- {string.Join("\n- ", a.Except(b).Take(10))}\n+ {string.Join("\n+ ", b.Except(a).Take(10))}");
        }
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void WhereverItIsCalledOffEverythingIsAsBefore(string name)
    {
        var edit = Edits[name];
        // What comes out when nobody interferes, and how often it asks on the way.
        var plain = Sample();
        if (name == "fill by example")
        {
            plain["G2"] = "Kovács";
        }
        var all = new StopSign();
        all.Watch(() =>
        {
            edit(plain.Ed, plain.S);
            return true;
        });
        Assert.True(all.IsShut, "it is one step");
        output.WriteLine($"{name}: {all.Looks} places");
        var expected = State(plain.Book);

        var c = Sample();
        if (name == "fill by example")
        {
            c["G2"] = "Kovács";
        }
        c["A50"] = "megmarad";
        c.Book.History.Undo();
        var history = c.Book.History;
        // The step undone just now can still be done again afterwards.
        var (before, package, position, undo, redo) = (State(c.Book), c.Book.Package, history.Position, history.UndoNumber, history.RedoNumber);
        var each = Math.Max(1, all.Looks / 150);
        var tried = 0;
        for (var at = 1L; at <= all.Looks; at += at <= 20 || at > all.Looks - 20 ? 1 : each)
        {
            var sign = new StopSign { AskedAt = at };
            Assert.Throws<CalledOffException>(() => sign.Watch(() =>
            {
                edit(c.Ed, c.S);
                return true;
            }));
            Same(before, State(c.Book), $"{name}, called off at {at} of {all.Looks}");
            Assert.True(ReferenceEquals(package, c.Book.Package), $"{name}, called off at {at}: something has changed in the file");
            Assert.Equal((position, undo, redo, false, false), (history.Position, history.UndoNumber, history.RedoNumber, history.IsRunning, history.IsTakenBack));
            tried++;
        }
        output.WriteLine($"{name}: called off at {tried} of {all.Looks} places");
        c.Book.Calculator.RecalculateAll();
        Same(before, State(c.Book), "the results were right, too");
        Assert.NotNull(history.Redo());
        Assert.NotNull(history.Undo());

        // It can still be done, comes to the same, and can be undone.
        edit(c.Ed, c.S);
        Same(expected, State(c.Book), name + ", done in the end");
        history.Undo();
        Same(before, State(c.Book), name + ", undone");
        var file = XlsxWriter.Write(c.Book);
        XlsxWriter.Verify(c.Book, file);
        PreservationTests.AssertValid(file);
    }

    [Fact]
    public void AFinishedStepIsNotCalledOff()
    {
        var c = Sample();
        var sign = new StopSign();
        var isTooLate = false;
        c.Book.History.Changed += _ => isTooLate = !sign.Ask();
        sign.Watch(() =>
        {
            c.Ed.SetInput(c.S, 1, 3, "1000");
            return true;
        });
        Assert.True(isTooLate && sign.IsShut && !sign.IsAsked);
        Assert.Equal("2000", c["E2"]);
        Assert.Equal("undo.type", c.Book.History.UndoName);
    }

    /// <summary>Somebody in between takes every exception for something else: at the end the step is taken back all the same.</summary>
    [Fact]
    public void WhatIsSwallowedOnTheWayEndsTheStepAllTheSame()
    {
        var c = Sample();
        var before = State(c.Book);
        var sign = new StopSign { AskedAt = 3 };
        Assert.Throws<CalledOffException>(() => sign.Watch(() => c.Book.History.Run("test", () =>
        {
            for (var i = 0; i < 20; i++)
            {
                try
                {
                    c.Book.Put(c.S, i, 20, new Cell(i));
                }
                catch (OperationCanceledException)
                {
                }
            }
        })));
        Same(before, State(c.Book), "swallowed");
        // What it was refused for does not matter any more either.
        sign = new StopSign();
        Assert.Throws<CalledOffException>(() => sign.Watch<bool>(() =>
        {
            sign.Ask();
            throw new EditRefusedException("refused.full");
        }));
    }

    /// <summary>Several steps one after the other: the first can be called off, and once it is there, all are carried through.</summary>
    [Fact]
    public void OnlyTheFirstOfSeveralStepsCanBeCalledOff()
    {
        var c = Sample();
        var sign = new StopSign();
        sign.Watch(() =>
        {
            c.Ed.SetInput(c.S, 1, 20, "1");
            Assert.False(sign.Ask());
            c.Ed.SetInput(c.S, 2, 20, "2");
            return true;
        });
        Assert.Equal(("1", "2"), (c["U2"], c["U3"]));
    }

    /// <summary>A formula that is worked out in the middle of a step is not left half done.</summary>
    [Fact]
    public void AResultIsNotBrokenOff()
    {
        var c = Sample();
        var sign = new StopSign();
        Assert.Throws<CalledOffException>(() => sign.Watch(() => c.Book.History.Run("test", () =>
        {
            c.Ed.SetInput(c.S, 0, 25, "=SZUM(D2:D41)+SZUMHA(B2:B41;\"Rezsi\";D2:D41)");
            sign.Ask();
            var value = c.S.ValueAt(0, 25);
            Assert.True(value is { IsNumber: true, Number: > 0 });
            StopSign.Look();
        })));
        Assert.Equal("", c["Z1"]);
    }

    /// <summary>An answer that is broken off must not come back as half of one the next time it is asked for.</summary>
    [Fact]
    public void ADoubtfulQuestionIsAskedAnewAfterwards()
    {
        var c = Sample();
        var expected = c.Ed.FindRepeats(c.Ed.ListAt(c.S, Calc.Range("A1")), [1]).Groups.Count;
        var all = new StopSign();
        all.Watch(() => c.Ed.FindRepeats(c.Ed.ListAt(c.S, Calc.Range("A1")), [1]).Groups.Count);
        for (var at = 1L; at <= all.Looks; at++)
        {
            Assert.Throws<CalledOffException>(() => new StopSign { AskedAt = at }.Watch(() => c.Ed.FindRepeats(c.Ed.ListAt(c.S, Calc.Range("A1")), [1]).Groups.Count));
        }
        Assert.Equal(expected, c.Ed.FindRepeats(c.Ed.ListAt(c.S, Calc.Range("A1")), [1]).Groups.Count);
    }

    /// <summary>Which values come twice is counted when the first colour is asked for, by sorting, say: half a count must not be kept.</summary>
    [Fact]
    public void AHalfCountedRuleIsCountedAnew()
    {
        Calc Coloured()
        {
            var c = Sample();
            // Two names stand there only once.
            c["C7"] = "Egyedi Emma";
            c["C30"] = "Egyedi Imre";
            c.Ed.AddRule(c.S, [Calc.Range("C2:C41")], new RuleDraft(RuleKind.Duplicate) { Look = new StyleChange { Fill = 0xC6EFCE } });
            return c;
        }
        static string Seen(Calc c) => string.Join("|", Enumerable.Range(1, 40).Select(r => c.S.LookAt(r, 2)?.ToString()));
        static bool Sort(Calc c)
        {
            c.Ed.Sort(c.S, Calc.Range("A1:F41"), [new SortKey(2, true) { On = SortOn.Fill, Color = new Rgb(0xC6EFCE) }], true);
            return true;
        }
        var expected = Seen(Coloured());
        var all = new StopSign();
        var plain = Coloured();
        all.Watch(() => Sort(plain));
        for (var at = 1L; at <= all.Looks; at += at < 30 ? 1 : 7)
        {
            var c = Coloured();
            Assert.Throws<CalledOffException>(() => new StopSign { AskedAt = at }.Watch(() => Sort(c)));
            Same(expected, Seen(c), $"colours, called off at {at}");
        }
    }

    /// <summary>What is added to a finished step can be called off as well; the results follow back.</summary>
    [Fact]
    public void WhatIsAddedToAStepIsTakenBackWithItsResults()
    {
        var c = Sample();
        c["D2"] = "100";
        var (before, position) = (State(c.Book), c.Book.History.Position);
        for (var at = 2; at <= 7; at++)
        {
            var sign = new StopSign { AskedAt = at };
            Assert.Throws<CalledOffException>(() => sign.Watch(() =>
            {
                c.Book.History.Extend(() =>
                {
                    for (var r = 1; r < 8; r++)
                    {
                        c.Book.Put(c.S, r, 3, new Cell(r * 1000.0));
                        // Some steps look at their results on the way.
                        c.Book.Settle();
                    }
                });
                return true;
            }));
            Same(before, State(c.Book), "called off at " + at);
            Assert.Equal(position, c.Book.History.Position);
        }
        c.Book.Calculator.RecalculateAll();
        Same(before, State(c.Book), "and the results were right");
    }

    // ---- Files ----

    /// <summary>Saving only reads: called off anywhere, the workbook is as it was, and nothing has come out that could be written to a file.</summary>
    [Fact]
    public void SavingCanBeCalledOffAnywhere()
    {
        var c = Sample(200);
        var before = State(c.Book);
        byte[] Save()
        {
            var bytes = XlsxWriter.Write(c.Book);
            XlsxWriter.Verify(c.Book, bytes);
            return bytes;
        }
        var all = new StopSign();
        var whole = all.Watch(Save);
        Assert.InRange(all.Looks, 200, long.MaxValue);
        for (var at = 1L; at <= all.Looks; at += Math.Max(1, all.Looks / 60))
        {
            byte[]? file = null;
            Assert.Throws<CalledOffException>(() => file = new StopSign { AskedAt = at }.Watch(Save));
            Assert.Null(file);
            Same(before, State(c.Book), "saving, called off at " + at);
        }
        Assert.Equal(OoxmlPackage.Read(whole).PartNames.Order(), OoxmlPackage.Read(Save()).PartNames.Order());
    }

    [Fact]
    public void OpeningCanBeCalledOffAnywhere()
    {
        var c = Sample(200);
        var file = XlsxWriter.Write(c.Book);
        var all = new StopSign();
        all.Watch(() => XlsxReader.Read(file, Hu));
        Assert.InRange(all.Looks, 200, long.MaxValue);
        for (var at = 1L; at <= all.Looks; at += Math.Max(1, all.Looks / 60))
        {
            Assert.Throws<CalledOffException>(() => new StopSign { AskedAt = at }.Watch(() => XlsxReader.Read(file, Hu)));
        }
        var csv = System.Text.Encoding.UTF8.GetBytes(string.Join("\n", Enumerable.Range(0, 300).Select(i => $"{i};név {i};{i * 3}")));
        for (var at = 1L; at <= 300; at += 37)
        {
            Assert.Throws<CalledOffException>(() => new StopSign { AskedAt = at }.Watch(() => Csv.Read(csv, Hu, "x")));
        }
    }

    /// <summary>Whatever goes wrong while a file is written, the old one stays whole, and nothing is left beside it.</summary>
    [Fact]
    public void TheOldFileStaysWholeWhateverHappens()
    {
        var folder = Directory.CreateTempSubdirectory("matrix-off").FullName;
        try
        {
            var path = Path.Combine(folder, "régi.xlsx");
            var old = XlsxWriter.Write(Sample().Book);
            File.WriteAllBytes(path, old);
            void IsWhole(string what)
            {
                Assert.True(File.ReadAllBytes(path).AsSpan().SequenceEqual(old), what);
                Assert.Equal([path], Directory.GetFiles(folder));
            }
            var other = Sample(80).Book;
            var now = XlsxWriter.Write(other);
            // The way the program goes: made, checked, and only then written.
            Assert.Throws<CalledOffException>(() => new StopSign { AskedAt = 40 }.Watch(() => SafeFile.Write(path, XlsxWriter.Write(other))));
            IsWhole("called off while it was made");
            Assert.Throws<SaveCheckException>(() => SafeFile.Write(path, now, _ => throw new SaveCheckException("no")));
            IsWhole("what the disk gave back was not the same");
            Assert.Throws<CalledOffException>(() => SafeFile.Write(path, now, _ => throw new CalledOffException()));
            IsWhole("broken off right before it takes the place of the old one");
            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Assert.ThrowsAny<Exception>(() => SafeFile.Write(path, now));
            }
            IsWhole("another program held it");
            SafeFile.Write(path, now);
            Assert.True(File.ReadAllBytes(path).AsSpan().SequenceEqual(now));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    // ---- Who may look ----

    /// <summary>A workbook in the hands of one thread cannot be taken by another, and who looks at it meanwhile is found out.</summary>
    [Fact]
    public void AWorkbookIsInTheHandsOfOneThread()
    {
        var c = Sample();
        c.Book.Hold();
        Assert.True(c.Book.IsHeld);
        var refused = false;
        var thread = new Thread(() =>
        {
            try
            {
                c.Book.Hold();
            }
            catch (InvalidOperationException)
            {
                refused = true;
            }
        });
        thread.Start();
        thread.Join();
        Assert.True(refused);
        c["A1"] = "itt szabad";
        c.Book.LetGo();
        Assert.False(c.Book.IsHeld);
        c.Book.Hold();
        c.Book.LetGo();
    }
}
