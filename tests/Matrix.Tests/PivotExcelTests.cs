// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;
using Matrix.Sheets.Pivots;
using Xunit;
using static Matrix.Tests.PivotTests;

namespace Matrix.Tests;

/// <summary>
/// Pivot tables made by Excel 2024 with everything that is more than adding up: parts of the whole, running totals, filters by result, ranges,
/// groups by hand, calculated fields and items, totals of other kinds, colours, folded groups. "pivots-by-excel-changed.txt" has the cells
/// Excel itself comes to after the same changes to the list.
/// </summary>
public class PivotExcelTests
{
    internal static byte[] Sample(string name)
    {
        using var stream = typeof(PivotExcelTests).Assembly.GetManifestResourceStream(name)!;
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    private static readonly Lazy<byte[]> File = new(() => Sample("pivots-by-excel.xlsx"));

    /// <summary>What stays of a field that has been changed or taken out, and groups made by hand of days and of entries that have gone.</summary>
    private static readonly Lazy<byte[]> Left = new(() => Sample("pivots-left-by-excel.xlsx"));

    private static readonly Lazy<HashSet<string>> NamesLeft = new(() => [.. XlsxReader.Read(Left.Value, Hu).Sheets.SelectMany(s => s.Pivots.All).Select(t => t.Name)]);

    /// <summary>Closed groups with the results one below the other, errors, parts of nothing; true and false, and what a column can hold in order.</summary>
    private static readonly Lazy<Dictionary<string, string>> More = new(() => new[] { "pivots-below-by-excel", "pivots-truth-by-excel" }.SelectMany(f => XlsxReader.Read(Sample(f + ".xlsx"), Hu).Sheets.SelectMany(s => s.Pivots.All).Select(t => (t.Name, f))).ToDictionary(t => t.Name, t => t.f));

    public static TheoryData<string> AllNames => [.. ((IEnumerable<object[]>)Names).Select(n => (string)n[0]).Concat(More.Value.Keys)];

    public static TheoryData<string> Names
    {
        get
        {
            var names = new TheoryData<string>();
            foreach (var t in XlsxReader.Read(File.Value, Hu).Sheets.SelectMany(s => s.Pivots.All).Select(t => t.Name).Concat(NamesLeft.Value))
            {
                names.Add(t);
            }
            return names;
        }
    }

    /// <param name="name">One of <see cref="Names"/>: the file with it is opened.</param>
    internal static (Workbook Book, Editor Ed) OpenSample(string name = "")
    {
        var (book, ed) = Open(NamesLeft.Value.Contains(name) ? Left.Value : More.Value.TryGetValue(name, out var other) ? Sample(other + ".xlsx") : File.Value);
        // "Last year" is that of the day the sample was made.
        book.Now = () => new DateTime(2026, 12, 25, 10, 0, 0);
        return (book, ed);
    }

    /// <summary>A large number, new names, one that goes, a later day, more pieces than there were.</summary>
    internal static void ChangeTheList(Workbook book)
    {
        var data = book.FindSheet("Data")!;
        book.History.Run("x", () =>
        {
            foreach (var (cell, value) in new (string, CellValue)[] { ("D3", 99999), ("B5", "Zoo"), ("C7", "Yard"), ("A9", 46600), ("E11", 25), ("B14", "Travel"), ("G16", 33.5), ("H20", 45950.75) })
            {
                var (r, c) = Calc.At(cell);
                book.Put(data, r, c, new Cell(value, null, data.StyleAt(r, c)));
            }
        });
    }

    /// <summary>The cells of a sheet after the change, as Excel has them.</summary>
    private static Dictionary<(int, int), CellValue> Changed(string sheet)
    {
        var cells = new Dictionary<(int, int), CellValue>();
        var here = false;
        foreach (var line in System.Text.Encoding.UTF8.GetString(Sample((NamesLeft.Value.Contains(sheet) ? "pivots-left-by-excel" : More.Value.GetValueOrDefault(sheet, "pivots-by-excel")) + "-changed.txt")).Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            if (line[0] == '=')
            {
                here = line[1..] == sheet;
            }
            else if (here && line.Split('\t') is [var at, var kind, var v])
            {
                cells[Calc.At(at)] = kind switch { "n" => double.Parse(v, CultureInfo.InvariantCulture), "e" => Errors.TryParse(v, out var e) ? e : ErrorCode.Value, _ => v };
            }
        }
        Assert.NotEmpty(cells);
        return cells;
    }

    internal static PivotTable Table(Workbook book, string name) => book.Sheets.SelectMany(s => s.Pivots.All).Single(t => t.Name == name);

    private static bool Same(CellValue x, CellValue y) => x.IsNumber && y.IsNumber ? Math.Abs(x.Number - y.Number) <= 1e-9 * Math.Max(1, Math.Abs(y.Number)) : x.IsText && y.IsText ? x.Text == y.Text : x == y;

    [Theory]
    [MemberData(nameof(AllNames))]
    public void ItComesToTheSameAsExcel(string name)
    {
        var (book, ed) = OpenSample(name);
        Assert.Equal("", Reason(ed, Table(book, name)));
        Assert.False(ed.IsPivotOld(Table(book, name)));
        var state = Calc.State(book);

        // Without a change nothing changes, not even in the definition.
        string Lines(PivotTable t) => string.Concat(t.Xml.Elements().Where(e => e.Name.LocalName is "location" or "rowFields" or "rowItems" or "colFields" or "colItems" or "filters" or "conditionalFormats" or "dataFields" or "pivotFields").Select(e => e.ToString()));
        var before = Lines(Table(book, name));
        ed.RefreshPivot(Table(book, name));
        Assert.Equal(before, Lines(Table(book, name)));
        book.History.Undo();
        Assert.Equal(state, Calc.State(book));

        ChangeTheList(book);
        ed.RefreshPivot(Table(book, name));
        var table = Table(book, name);
        var cells = Changed(name);
        var area = cells.Keys.Aggregate(table.Sheet.UsedArea, (a, c) => a.Union(Area.Of(c.Item1, c.Item2)));
        for (var r = area.Row1; r <= area.Row2; r++)
        {
            for (var c = area.Col1; c <= area.Col2; c++)
            {
                CellValue ours = table.Sheet.ValueAt(r, c), theirs = cells.GetValueOrDefault((r, c));
                Assert.True(Same(ours, theirs), $"{A1.Cell(r, c)}: {Calc.Text(ours)} for {Calc.Text(theirs)}");
            }
        }
        Assert.Equal("", Reason(ed, table));

        // Written and read again it is still the same table.
        var (again, ed2) = Open(Saved(book));
        Assert.Equal("", Reason(ed2, Table(again, name)));
        Assert.False(ed2.IsPivotOld(Table(again, name)));
        Assert.Equal(Picture(table.Sheet), Picture(again.FindSheet(name)!));
    }

    /// <summary>Colours by value go along: the cells of the groups are other ones after the change.</summary>
    [Fact]
    public void ColoursGoWithTheirCells()
    {
        var (book, ed) = OpenSample();
        string Rules(Workbook b) => string.Join('\n', b.FindSheet("colours")!.Rules.All.Select(r => $"{r.Kind} {string.Join(' ', r.Areas.Select(A1.Range))}"));
        Assert.Equal("Scale C10:C12 E10:E12 C14:C16 E14:E16 C18:C20 E18:E20 C22 E22 C24:C25 E24:E25 C27:C29 E27:E29\nBar D9:D30 F9:F30 H9:H30".Split('\n').Length, Rules(book).Split('\n').Length);
        var before = Rules(book);
        ChangeTheList(book);
        ed.RefreshPivot(Table(book, "colours"));
        var after = Rules(book);
        Assert.NotEqual(before, after);
        // As in Excel after the same change: every shop of every group, and all of the second value.
        var table = Table(book, "colours");
        var sheet = table.Sheet;
        var scale = sheet.Rules.All.Single(r => r.Kind == RuleKind.Scale);
        var shops = new[] { "Corner", "Mall", "Market", "Yard" };
        for (var r = table.Body.Row1 + 3; r < table.Body.Row2; r++)
        {
            Assert.Equal(shops.Contains(sheet.ValueAt(r, table.Body.Col1).Text), scale.Covers(r, table.Body.Col1 + 1));
        }
        var bar = sheet.Rules.All.Single(r => r.Kind == RuleKind.Bar);
        Assert.True(bar.Covers(table.Body.Row2, table.Body.Col1 + 2) && !bar.Covers(table.Body.Row2 + 1, table.Body.Col1 + 2) && !bar.Covers(table.Body.Row2, table.Body.Col1 + 1));
        Saved(book);

        // Another rule of the user's own on the sheet gives them other numbers; they still belong together.
        ed.AddRule(sheet, [Calc.Range("K1:K5")], new RuleDraft(RuleKind.Scale) { Colors = [new(0xFFFFFF), new(0x63BE7B)] });
        Assert.Equal("", Reason(ed, Table(book, "colours")));
        ed.RefreshPivot(Table(book, "colours"));
        Assert.Equal(3, sheet.Rules.All.Count);
        var (again, ed2) = Open(Saved(book));
        Assert.Equal("", Reason(ed2, Table(again, "colours")));

        // As plain cells they stay coloured, and the file no longer says that a pivot table has the rules.
        ed.MakePivotPlain(Table(book, "colours"));
        Assert.Equal(3, sheet.Rules.All.Count);
        Assert.DoesNotContain("pivot=\"1\"", sheet.Xml.ToString(), StringComparison.Ordinal);
        Saved(book);
        book.History.Undo();
        ed.DeletePivot(Table(book, "colours"));
        Assert.Single(sheet.Rules.All);
        Saved(book);
    }

    /// <summary>Folding a group away and showing it again changes nothing but what is seen; the list does not matter.</summary>
    [Theory]
    [InlineData("parts", "Group", "Food")]
    [InlineData("steps", "Group", null)]
    [InlineData("top", "Pieces", null)]
    [InlineData("field", "Group", "Rent")]
    [InlineData("items", "Group", "Both")]
    [InlineData("totals", "Group", null)]
    [InlineData("totals", "Shop", "Mall")]
    [InlineData("totals at the end", "Group", "Food")]
    [InlineData("closed", "Group", "Fun")]
    [InlineData("values between", "Group", "Fun")]
    [InlineData("said again", "Group", "Food")]
    [InlineData("said again", "Shop", null)]
    [InlineData("colours", "Group", "Food")]
    [InlineData("all of the time", "Hónapok (When)", null)]
    public void GroupsAreFoldedAway(string name, string field, string? item)
    {
        var (book, ed) = OpenSample();
        if (field.Contains('(', StringComparison.Ordinal))
        {
            // Excel gives the fields of a time names of its own.
            field = Table(book, name).Understand().Setup is var s ? s.Fields[s.Rows[1]].Name : "";
        }
        var table = Table(book, name);
        var (picture, rows, state) = (Picture(table.Sheet), table.Body.Rows * table.Body.Cols, Calc.State(book));
        ChangeTheList(book);
        table = ed.FoldPivot(Table(book, name), field, item, true).Table;
        Assert.True(table.Body.Rows * table.Body.Cols < rows, "less is shown");
        Assert.Equal("", Reason(ed, table));
        Assert.True(ed.IsPivotOld(table), "the numbers are still those of before");
        Saved(book);
        table = ed.FoldPivot(table, field, item, false).Table;
        if (name != "closed")
        {
            Assert.Equal(picture, Picture(table.Sheet));
        }
        for (var i = 0; i < 3; i++)
        {
            book.History.Undo();
        }
        Assert.Equal(state, Calc.State(book));
    }

    [Fact]
    public void WhatCanBeFoldedIsKnownByItsCell()
    {
        var (book, ed) = OpenSample();
        var table = Table(book, "closed");
        var sheet = table.Sheet;
        var folds = new List<string>();
        for (var r = table.Body.Row1; r <= table.Body.Row2; r++)
        {
            for (var c = table.Body.Col1; c <= table.Body.Col2; c++)
            {
                if (ed.PivotFoldAt(table, r, c) is { } f)
                {
                    Assert.Equal(f.Item, sheet.ValueAt(r, c).Text);
                    folds.Add($"{f.Field}:{f.Item}:{f.Folded}");
                }
            }
        }
        // The shops have nothing below them but the names of the values.
        Assert.Equal(["Group:Clothes:False", "Group:Food:True", "Group:Fun:False", "Group:Hats:False", "Group:Rent:False", "Group:Travel:False"], folds);
        Assert.Null(ed.PivotFoldAt(table, 0, 0));
        Assert.Equal("pivot.noGroup", Assert.Throws<EditRefusedException>(() => ed.FoldPivot(table, "Shop", null, true)).Key);
        Assert.Equal("pivot.noGroup", Assert.Throws<EditRefusedException>(() => ed.FoldPivot(table, "Group", "Nobody", true)).Key);
    }

    /// <summary>Rows put in above, the sheet copied: the rules and the table stay together.</summary>
    [Fact]
    public void ColoursStayWithTheTableWhenItMoves()
    {
        var (book, ed) = OpenSample();
        var sheet = book.FindSheet("colours")!;
        ed.InsertRows(sheet, 0, 3);
        ed.InsertCols(sheet, 0, 2);
        Assert.Equal("", Reason(ed, Table(book, "colours")));
        var copy = ed.DuplicateSheet(sheet).Copy;
        Assert.All(new[] { sheet, copy }, s => Assert.Equal("", Reason(ed, s.Pivots.All[0])));
        ChangeTheList(book);
        // They share the copy of the data: both are worked out anew, each with its own rules.
        ed.RefreshPivot(sheet.Pivots.All[0]);
        Assert.All(new[] { sheet, copy }, s => Assert.Equal("", Reason(ed, s.Pivots.All[0])));
        Assert.Equal(sheet.Rules.All.Select(r => string.Join(' ', r.Areas.Select(A1.Range))), copy.Rules.All.Select(r => string.Join(' ', r.Areas.Select(A1.Range))));
        Saved(book);
        // A rule taken away on the sheet is gone from the table as well.
        ed.RemoveRule(sheet, sheet.Rules.All.First(r => r.Kind == RuleKind.Bar));
        Assert.Equal("", Reason(ed, sheet.Pivots.All[0]));
        Assert.Single(sheet.Pivots.All[0].Xml.Descendants(), e => e.Name.LocalName == "conditionalFormat");
        ed.RefreshPivot(sheet.Pivots.All[0]);
        Saved(book);
    }

    /// <summary>What a list may turn into, so that a calculated field or item no longer means anything: nothing is spoilt, and the reason is told.</summary>
    [Fact]
    public void WhatTheFormulasNeedMustStay()
    {
        void Refuses(string name, Action<Editor, Sheet> change, string key)
        {
            var (book, ed) = OpenSample();
            change(ed, book.FindSheet("Data")!);
            var state = Calc.State(book);
            Assert.Equal((name, key), (name, Assert.Throws<EditRefusedException>(() => ed.RefreshPivot(Table(book, name))).Key));
            Assert.Equal(state, Calc.State(book));
        }
        Refuses("field", (ed, s) => ed.SetInput(s, 0, 4, "Bits"), "pivot.cannot.columnGone");
        Refuses("field", (ed, s) => ed.SetInput(s, 0, 6, "Per piece"), "pivot.cannot.items");
        Refuses("items", (ed, s) => ed.SetInput(s, 4, 1, "Both"), "pivot.cannot.items");
        Refuses("ranges", (ed, s) => ed.SetInput(s, 4, 4, "many"), "pivot.notNumber");
        Refuses("weeks", (ed, s) => ed.SetInput(s, 4, 0, "someday"), "pivot.notDay");
        var (b, e) = OpenSample();
        // A text among the numbers counts as nothing in a sum; an error goes into every result it is a part of.
        e.SetInput(b.FindSheet("Data")!, 2, 3, "=1/0");
        e.RefreshPivot(Table(b, "field"));
        Assert.Equal("", Reason(e, Table(b, "field")));
        e.RefreshPivot(Table(b, "parts"));
        Assert.Equal("", Reason(e, Table(b, "parts")));
        e.RefreshPivot(Table(b, "steps"));
        Assert.Equal("", Reason(e, Table(b, "steps")));
        Saved(b);
    }

    /// <summary>Whatever a table has that the panel shows no choice for stays when it is arranged anew: with the plan it has it is the same table, before and after a change of the list.</summary>
    [Theory]
    [MemberData(nameof(Names))]
    public void ArrangedAsItIsItStaysAsItIs(string name)
    {
        var (book, ed) = OpenSample(name);
        var table = Table(book, name);
        var (picture, state) = (Picture(table.Sheet), Calc.State(book));
        var plan = ed.PlanOf(table, ed.SourceOf(table));
        Assert.NotNull(plan);
        ed.ChangePivot(table, plan);
        Assert.Equal(picture.Split('\n'), Picture(Table(book, name).Sheet).Split('\n'));
        Assert.Equal("", Reason(ed, Table(book, name)));
        Assert.Equal(Said(plan), Said(ed.PlanOf(Table(book, name), ed.SourceOf(Table(book, name)))!));
        Saved(book);
        book.History.Undo();
        Assert.Equal(state, Calc.State(book));

        ChangeTheList(book);
        ed.ChangePivot(Table(book, name), plan);
        var (sheet, excel) = (Table(book, name).Sheet, Changed(name));
        for (var r = 0; r <= sheet.UsedArea.Row2; r++)
        {
            for (var c = 0; c <= sheet.UsedArea.Col2; c++)
            {
                Assert.True(Same(sheet.ValueAt(r, c), excel.GetValueOrDefault((r, c))), $"{A1.Cell(r, c)}: {sheet.ValueAt(r, c)} and not {excel.GetValueOrDefault((r, c))}");
            }
        }
        Saved(book);
    }

    /// <summary>A plan as a text, everything in it.</summary>
    internal static string Said(PivotPlan p) => $"{string.Join(';', p.Rows)} | {string.Join(';', p.Columns)} | {string.Join(';', p.Filters)} | {string.Join(';', p.Values)} | {string.Join(';', p.Hidden.OrderBy(h => h.Key.ToString(), StringComparer.Ordinal).Select(h => h.Key + ": " + string.Join(',', h.Value.Order(StringComparer.Ordinal))))} | {string.Join(';', (p.Totals ?? new Dictionary<PivotBy, IReadOnlyList<PivotFunction>>()).Select(t => t.Key + ": " + string.Join(',', t.Value)))} | {p.LargestFirst} {p.KeepsOrder} {p.Top} {p.KeepsFilters} {p.ValuesDown} {p.ValuesAt}";
}

/// <summary>In a class of its own, beside the others.</summary>
public class PivotExcelDamageTests
{
    /// <summary>Whatever the parts of such tables hold: they are understood or left alone, and the program goes on. MATRIX_LONG=seeds x rounds makes it longer.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void DamagedOnesDoNoHarm(int seed)
    {
        var (from, to, rounds) = (seed, seed, 45);
        if (Environment.GetEnvironmentVariable("MATRIX_LONG")?.Split('x') is [var seeds, var many])
        {
            (from, to, rounds) = (int.Parse(seeds, CultureInfo.InvariantCulture) * 10 + seed, int.Parse(seeds, CultureInfo.InvariantCulture) * 10 + seed, int.Parse(many, CultureInfo.InvariantCulture));
        }
        var random = new Random(from);
        var (book0, _) = PivotExcelTests.OpenSample();
        var good = XlsxWriter.Write(book0);
        var names = book0.Sheets.SelectMany(s => s.Pivots.All).Select(t => (t.Name, t.Part, t.CachePart)).ToList();
        var (understood, refused) = (0, 0);
        for (var i = 0; i < rounds; i++)
        {
            var (name, part, cache) = names[random.Next(names.Count)];
            var package = OoxmlPackage.Read(good);
            var target = random.Next(3) == 0 ? cache! : part;
            var xml = package.Xml(target)!;
            var said = "";
            for (var k = 0; k < 1 + i % 2; k++)
            {
                // Not only among the hundreds of lines and items.
                var all = xml.Descendants().GroupBy(e => e.Name.LocalName).ElementAt(random.Next(xml.Descendants().Select(e => e.Name.LocalName).Distinct().Count())).ToList();
                var e = all[random.Next(all.Count)];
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
                        a.Value = new[] { "0", "1", "2", "-1", "7", "99999999999", "", "x", "1048828", "1048832", "1E300", "NaN", "0.0000001", "2026-13-45", "1899-01-01T00:00:00", "sum", "days", "Amount+Amount" }[random.Next(18)];
                    }
                    said += $" now {(a.Parent is null ? "gone" : a.Value)};";
                }
                else if (random.Next(2) == 0)
                {
                    said += $" without {e.Name.LocalName};";
                    e.Remove();
                }
                else
                {
                    said += $" twice {e.Name.LocalName};";
                    e.AddAfterSelf(new XElement(e));
                }
            }
            package.Set(target, xml);
            try
            {
                Workbook book;
                try
                {
                    book = XlsxReader.Read(package, Hu);
                }
                catch (Matrix.Common.Files.FileOpenException)
                {
                    continue;
                }
                var ed = new Editor(book);
                if (book.Sheets.SelectMany(s => s.Pivots.All).FirstOrDefault(t => t.Part == part) is not { } table)
                {
                    continue;
                }
                _ = table.Sheet.LookAt(8, 3);
                ed.IsPivotOld(table);
                if (ed.PivotProblem(table) is not null)
                {
                    refused++;
                    continue;
                }
                understood++;
                ed.PlanOf(table, ed.SourceOf(table));
                ed.PivotFoldAt(table, table.Body.Row1 + 3, table.Body.Col1);
                PivotExcelTests.ChangeTheList(book);
                try
                {
                    ed.RefreshPivot(table);
                    Assert.Null(ed.PivotProblem(book.Sheets.SelectMany(s => s.Pivots.All).First(t => t.Part == part)));
                }
                catch (EditRefusedException)
                {
                }
                XlsxWriter.Verify(book, XlsxWriter.Write(book));
            }
            catch (Exception e)
            {
                throw new InvalidOperationException($"seed {from}, round {i}, {name}:{said}", e);
            }
        }
        Assert.True(understood > rounds / 10 && refused > rounds / 5, $"{understood} {refused}");
    }
}
