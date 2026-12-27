// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using Matrix.Common.Editing;
using Matrix.Common.Files;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;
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
        ed.SetStyle(s, [Calc.Range("A1:F1")], new StyleChange { Bold = true });
        ed.SetStyle(s, [Calc.Range("B5:B9")], new StyleChange { Fill = 0xFFFF00 });
        ed.SetNote(s, new CellPos(3, 1), "Ezt nézd meg");
        ed.AddRule(s, [Calc.Range($"D2:D{rows + 1}")], new RuleDraft(RuleKind.Cell) { Comparison = Comparison.Greater, First = "500", Look = new StyleChange { Fill = 0xFFC7CE } });
        ed.SetHeight(s, 11, 11, 30);
        ed.ToggleFilter(s, Calc.Range($"A1:F{rows + 1}"));
        ed.DefineName("Összegek", s, Calc.Range($"D2:D{rows + 1}"));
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
        return c;
    }

    private static readonly Dictionary<string, Action<Editor, Sheet>> Edits = new()
    {
        ["sort"] = (ed, s) => ed.Sort(s, ed.ListRegion(s, Calc.Range("C5")), [new SortKey(2, true), new SortKey(3, false)], true),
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
        ["fill"] = (ed, s) => ed.Fill(s, Calc.Range("E2:F3"), Calc.Range("E2:F70"), false),
        ["fill by example"] = (ed, s) => ed.FillByExample(s, new CellPos(1, 6), null),
        ["copy and paste"] = (ed, s) => ed.Paste(ed.Copy(s, Calc.Range("A1:F41")), s, Calc.Range("N3")),
        ["paste turned"] = (ed, s) => ed.Paste(ed.Copy(s, Calc.Range("A1:F41")), s, Calc.Range("N3"), new PasteHow { Turned = true }),
        ["paste added"] = (ed, s) => ed.Paste(ed.Copy(s, Calc.Range("D2:D41")), s, Calc.Range("D2"), new PasteHow(PasteWhat.Values) { Sum = PasteSum.Add }),
        ["cut and paste"] = (ed, s) => ed.Paste(ed.Cut(s, Calc.Range("A1:F41")), s, Calc.Range("N3")),
        ["replace"] = (ed, s) => ed.ReplaceAll(s, new FindOptions("e") { InFormulas = true }, "x"),
        ["filter"] = (ed, s) => ed.SetFilter(s, Calc.Range("A1:F41"), null, 1, new FilterChoice { Rules = [new FilterRule("equal", "R*")] }),
        ["table"] = (ed, s) => ed.MakeTable(s, Calc.Range("A1:F41"), true),
        ["sort a table"] = (ed, s) => ed.Sort(s.Book.FindSheet("Számlák")!, Calc.Range("A1:C21"), [new SortKey(2, true)], true),
        ["totals of a table"] = (ed, s) => ed.SetTotalsRow(s.Book.Tables[0], true),
        ["rows into a table"] = (ed, s) => ed.InsertTableRows(s.Book.Tables[0], 5, 4),
        ["repeats"] = (ed, s) => ed.RemoveRepeats(ed.FindRepeats(ed.ListAt(s, Calc.Range("A1")), [1, 2])),
        ["subtotals"] = (ed, s) => ed.AddSubtotals(ed.ListAt(s, Calc.Range("A1")), new SubtotalPlan(1, TotalKind.Sum, [3]) { Sort = true }),
        ["summary"] = (ed, s) => ed.AddSummary(ed.ListAt(s, Calc.Range("A1")), new SummaryPlan(1, GroupUnit.Value, 3, TotalKind.Sum), "Összesen"),
        ["split"] = (ed, s) =>
        {
            var (list, column) = ed.SplitColumnFor(s, Calc.Range("C2"));
            ed.SplitText(list, column, new SplitPlan(), insert: true);
        },
        ["copy a sheet"] = (ed, s) => ed.DuplicateSheet(s),
        ["delete a sheet"] = (ed, s) => ed.DeleteSheet(s.Book.FindSheet("Számlák")!),
        ["rename a sheet"] = (ed, s) => ed.RenameSheet(s.Book.FindSheet("Számlák")!, "Más név"),
        ["refresh a pivot table"] = (ed, s) => ed.RefreshPivot(s.Book.Sheets.SelectMany(x => x.Pivots.All).First()),
        ["arrange a pivot table"] = (ed, s) => ed.ChangePivot(s.Book.Sheets.SelectMany(x => x.Pivots.All).First(), new PivotPlan { Rows = [new PivotBy(2)], Columns = [new PivotBy(1)], Values = [new PivotAsk(3, PivotFunction.Count)] }),
    };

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
