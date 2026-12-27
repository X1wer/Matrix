// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Charts;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Xunit;
using SortKey = Matrix.Sheets.Editing.SortKey;

namespace Matrix.Tests;

/// <summary>Protected sheets and workbooks: what is let through, with and without a password, and that undoing is no way around it.</summary>
public class SheetLockTests
{
    private static readonly CultureInfo Hu = CultureInfo.GetCultureInfo("hu-HU");

    private static Area R(string a1) => Calc.Range(a1);

    private static string Refused(Action act) => Assert.Throws<EditRefusedException>(act).Key;

    private static Workbook Again(Workbook book)
    {
        var saved = XlsxWriter.Write(book);
        PreservationTests.AssertValid(saved);
        XlsxWriter.Verify(book, saved);
        return XlsxReader.Read(saved, Hu);
    }

    private static readonly DrawingPlace There = new(new CellPos(20, 8), (0, 0), new CellPos(30, 12), (0, 0), (0, 0), (400, 200));

    // ---- What Excel lets through ----

    /// <summary>The sheet the measurement was made with (guard-may.ps1), as far as it matters here.</summary>
    private static Calc Sample()
    {
        var c = new Calc("hu-HU").Fill("A1", "a|b|c|d/5|6|7|8/2|3|4|5/9|101|101|2/szöveg|7|8|9/3|4|5|=A2+1").Fill("F1", "8|x1/7|x2/6|x3/5|x4/4|x5").Fill("L1", "n|1/a|2/b|3/a|4/c|5").Fill("A14", "1/1/1/1").Fill("R1", "p|q/1|1/1|1");
        c.Ed.SetStyle(c.S, [R("A2:B6"), R("F1:G5"), R("J:J"), R("12:12"), R("R2:S9")], new StyleChange { Locked = false });
        c.Ed.SetStyle(c.S, [R("D6")], new StyleChange { HidesFormula = true });
        c.Ed.SetStyle(c.S, [R("C2")], new StyleChange { Bold = true });
        c.Ed.ToggleFilter(c.S, R("L1:M5"));
        c.Ed.SetNote(c.S, new CellPos(1, 0), "megjegyzés");
        c.Ed.AddPicture(c.S, FullSample.Picture, There);
        c.Ed.Group(c.S, true, 13, 15);
        c.Ed.MakeTable(c.S, R("R1:S3"), true);
        c.Book.History.Run("test", () => c.Book.SetXml(c.S, "protectedRanges", new XElement(Sheet.Ns + "protectedRanges", new XElement(Sheet.Ns + "protectedRange", new XAttribute("sqref", "D9"), new XAttribute("name", "Szabad")))));
        return c;
    }

    private static readonly Dictionary<string, Action<Calc>> Acts = new()
    {
        ["type locked"] = c => c["C3"] = "9", ["type open"] = c => c["A3"] = "9", ["clear open"] = c => c.Ed.Clear(c.S, [R("A3")]), ["clear mixed"] = c => c.Ed.Clear(c.S, [R("A3:C3")]),
        ["bold locked"] = c => c.Ed.SetStyle(c.S, [R("C3")], new StyleChange { Bold = true }), ["bold open"] = c => c.Ed.SetStyle(c.S, [R("A3")], new StyleChange { Bold = true }),
        ["no formats open"] = c => c.Ed.Clear(c.S, [R("A3")], false, true), ["clear all open"] = c => c.Ed.Clear(c.S, [R("A3")], true, true), ["border open"] = c => c.Ed.SetBorders(c.S, [R("A3")], BorderKind.All),
        ["style open"] = c => c.Ed.ApplyStyle(c.S, [R("A3")], c.Ed.CellStyles.First(s => s.BuiltIn == 5)), ["letters open"] = c => c.Ed.SetLetters(c.S, 4, 0, 0, 1, new StyleChange { Bold = true }),
        ["lock open"] = c => c.Ed.SetStyle(c.S, [R("A3")], new StyleChange { Locked = true }), ["unlock locked"] = c => c.Ed.SetStyle(c.S, [R("C3")], new StyleChange { Locked = false }),
        ["merge open"] = c => c.Ed.Merge(c.S, R("A3:B3"), false), ["rule open"] = c => c.Ed.AddRule(c.S, [R("A3")], new RuleDraft(RuleKind.Cell) { Comparison = Comparison.Greater, First = "1", Look = new StyleChange { Bold = true } }),
        ["check open"] = c => c.Ed.SetCheck(c.S, null, [R("A3")], new CheckDraft(CheckKind.Whole) { Comparison = Comparison.AtLeast, First = "1" }),
        ["width"] = c => c.Ed.SetWidth(c.S, 4, 4, 20), ["fit width"] = c => c.Ed.FitWidth(c.S, 4, 4, _ => 12), ["hide column"] = c => c.Ed.HideCols(c.S, 4, 4, true),
        ["height"] = c => c.Ed.SetHeight(c.S, 8, 8, 40), ["hide row"] = c => c.Ed.HideRows(c.S, 8, 8, true),
        ["insert row"] = c => c.Ed.InsertRows(c.S, 8, 1), ["insert column"] = c => c.Ed.InsertCols(c.S, 4, 1), ["insert cells"] = c => c.Ed.InsertCells(c.S, R("A3"), true),
        ["delete locked row"] = c => c.Ed.DeleteRows(c.S, 8, 1), ["delete open row"] = c => c.Ed.DeleteRows(c.S, 11, 1), ["delete locked column"] = c => c.Ed.DeleteCols(c.S, 4, 1), ["delete open column"] = c => c.Ed.DeleteCols(c.S, 9, 1),
        ["sort open"] = c => c.Ed.Sort(c.S, R("F1:G5"), [new SortKey(0, false)], false), ["sort mixed"] = c => c.Ed.Sort(c.S, R("A1:D6"), [new SortKey(0, false)], true),
        ["filter by"] = c => c.Ed.SetFilter(c.S, R("L1:M5"), null, 0, new FilterChoice { Values = ["b"] }), ["filter off"] = c => c.Ed.ToggleFilter(c.S, R("L1")), ["filter again"] = c => c.Ed.Refilter(c.S),
        ["link open"] = c => c.Ed.SetLink(c.S, new CellPos(2, 0), LinkTarget.From("https://example.org")!), ["link locked"] = c => c.Ed.SetLink(c.S, new CellPos(2, 2), LinkTarget.From("https://example.org")!),
        ["note open"] = c => c.Ed.SetNote(c.S, new CellPos(3, 0), "x"), ["note locked"] = c => c.Ed.SetNote(c.S, new CellPos(3, 2), "x"), ["delete note"] = c => c.Ed.DeleteNotes(c.S, [R("A2")]),
        ["add chart"] = c => c.Ed.AddChart(c.S, ChartForm.Offered[0], c.Ed.ChartSourceFor(c.S, [R("F1:G5")]), "", There), ["move shape"] = c => c.Ed.PlaceDrawing(c.S, Drawing.Of(c.S)[0], There with { From = new CellPos(22, 9), To = new CellPos(32, 13) }, false),
        ["delete shape"] = c => c.Ed.DeleteDrawing(c.S, Drawing.Of(c.S)[0]), ["group rows"] = c => c.Ed.Group(c.S, true, 7, 8), ["fold rows"] = c => c.Ed.Fold(c.S, c.S.RowOutline.Groups[0], true),
        ["paste locked to open"] = c => c.Ed.Paste(c.Ed.Copy(c.S, R("C3")), c.S, R("A3")), ["paste looks"] = c => c.Ed.Paste(c.Ed.Copy(c.S, R("C2")), c.S, R("A3")), ["paste over locked"] = c => c.Ed.Paste(c.Ed.Copy(c.S, R("A2")), c.S, R("C3")),
        ["paste open to open"] = c => c.Ed.Paste(c.Ed.Copy(c.S, R("A2")), c.S, R("A3")), ["cut open to open"] = c => c.Ed.Paste(c.Ed.Cut(c.S, R("A2")), c.S, R("B3")), ["fill open"] = c => c.Ed.Fill(c.S, R("A3"), R("A3:A5"), true),
        ["page"] = c => c.Ed.SetPage(c.S, PageSettings.Of(c.S) with { Landscape = true }), ["name"] = c => c.Ed.DefineName("valami_nev", c.S, R("A1")), ["rename sheet"] = c => c.Ed.RenameSheet(c.S, "Átnevezve"),
        ["no repeats open"] = c => c.Ed.RemoveRepeats(c.Ed.FindRepeats(new ListPlace(c.S, R("F1:G5"), false), [0])), ["sparkline open"] = c => c.Ed.AddSparks(c.S, c.S, R("F2:F5"), R("A3"), new SparkLook(SparkKind.Line)),
        ["table row"] = c => c.Ed.InsertTableRows(c.Book.Tables[0], 3, 1), ["type in table"] = c => c["R2"] = "5", ["type below table"] = c => c["R4"] = "5",
        ["table filter"] = c => c.Ed.SetFilter(c.S, c.Book.Tables[0].Area, c.Book.Tables[0], 0, new FilterChoice { Values = ["1"] }), ["free range"] = c => c["D9"] = "5", ["copy sheet"] = c => c.Ed.DuplicateSheet(c.S),
    };

    /// <summary>
    /// Where this program follows what Excel says of its permissions, not what it let a script do: filtering by a value is what "filter" is for, taking the buttons away is not; notes
    /// and new charts belong to the objects; and looks cleared without the permission for looks would lock the cell for good.
    /// </summary>
    private static readonly Dictionary<string, string> Differs = new() { ["filter by"] = "filter all", ["filter off"] = "", ["delete note"] = "objects all", ["add chart"] = "objects all", ["table filter"] = "filter all", ["no formats open"] = "cells all" };

    private static readonly Dictionary<string, Permissions> Sets = new()
    {
        ["none"] = Permissions.None, ["cells"] = Permissions.Cells, ["columns"] = Permissions.Columns, ["rows"] = Permissions.Rows, ["insertColumns"] = Permissions.InsertColumns, ["insertRows"] = Permissions.InsertRows, ["links"] = Permissions.Links,
        ["deleteColumns"] = Permissions.DeleteColumns, ["deleteRows"] = Permissions.DeleteRows, ["sort"] = Permissions.Sort, ["filter"] = Permissions.Filter, ["pivots"] = Permissions.Pivots, ["objects"] = Permissions.Objects, ["all"] = Permissions.All,
    };

    [Fact]
    public void WhatIsLetThroughIsWhatExcelLetsThrough()
    {
        using var stream = typeof(SheetLockTests).Assembly.GetManifestResourceStream("protection-by-excel.txt")!;
        var lines = new StreamReader(stream).ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split('\t')).ToList();
        var wrong = new List<string>();
        var tried = 0;
        foreach (var line in lines.Where(l => Acts.ContainsKey(l[0])))
        {
            var yes = (Differs.GetValueOrDefault(line[0]) ?? line[1]).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            foreach (var (name, may) in Sets.Where(s => !line[2].Split(' ').Contains(s.Key)))
            {
                var c = Sample();
                c.Ed.Protect(c.S, may);
                var before = Calc.State(c.Book);
                var problem = "";
                try
                {
                    Acts[line[0]](c);
                }
                catch (EditRefusedException e)
                {
                    problem = e.Key;
                }
                tried++;
                if (problem is not ("" or "refused.protected") || problem.Length == 0 != yes.Contains(name))
                {
                    wrong.Add($"{line[0]} with {name}: {(problem.Length == 0 ? "let through" : problem)}");
                }
                if (problem.Length > 0)
                {
                    Assert.Equal(before, Calc.State(c.Book));
                }
                else
                {
                    Assert.True(c.S.IsProtected);
                    // Whatever came into it, a cell to write into has stayed one, and a locked one locked.
                    if (line[0] is not ("cut open to open" or "delete open row" or "delete open column" or "insert row" or "insert column"))
                    {
                        Assert.Equal((false, true, false), (c.Book.Styles[c.S.StyleAt(2, 0)].Locked, c.Book.Styles[c.S.StyleAt(2, 2)].Locked, c.Book.Styles[c.S.StyleAt(1, 0)].Locked));
                    }
                }
            }
        }
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
        Assert.True(tried > 700, tried.ToString(CultureInfo.InvariantCulture));
    }

    [Fact]
    public void PastingLeavesTheLooksWhereTheyMayNotBeChanged()
    {
        var c = Sample();
        c.Ed.Protect(c.S, Permissions.None);
        c.Ed.Paste(c.Ed.Copy(c.S, R("C2")), c.S, R("A3"));
        Assert.Equal(("7", false), (c["A3"], c.Book.Styles[c.S.StyleAt(2, 0)].Bold));
        c.Ed.Unprotect(c.S);
        c.Ed.Protect(c.S, Permissions.Cells);
        c.Ed.Paste(c.Ed.Copy(c.S, R("C2")), c.S, R("A3"));
        Assert.Equal(("7", true, false), (c["A3"], c.Book.Styles[c.S.StyleAt(2, 0)].Bold, c.Book.Styles[c.S.StyleAt(2, 0)].Locked));
        // Cut cells leave a place behind into which something can be written again.
        c.Ed.Paste(c.Ed.Cut(c.S, R("A3")), c.S, R("B4"));
        c["A3"] = "új";
        Assert.Equal(("új", "7"), (c["A3"], c["B4"]));
        // From an unprotected sheet, where all cells are locked, into this one.
        var other = c.Ed.AddSheet(1);
        c.Ed.SetInput(other, 0, 0, "innen");
        c.Ed.Paste(c.Ed.Copy(other, R("A1")), c.S, R("A3:B3"));
        c["B3"] = "még írható";
        Assert.Equal(("innen", "még írható"), (c["A3"], c["B3"]));
        c.Ed.Paste(c.Ed.Cut(other, R("A1")), c.S, R("A4"));
        c["A4"] = "ez is";
        // Cells with merged ones among them: only what is in them comes.
        c.Ed.SetInput(other, 4, 0, "egyesítve");
        c.Ed.Merge(other, R("A5:B5"), false);
        c.Ed.Paste(c.Ed.Copy(other, R("A5:B5")), c.S, R("A5"));
        Assert.Equal(("egyesítve", 0), (c["A5"], c.S.Merges.Count));
        c.Ed.PasteText(c.S, new CellPos(2, 0), "1\t2");
        c["A3"] = "3";
        Again(c.Book);
    }

    [Fact]
    public void AHiddenFormulaIsNotTold()
    {
        var c = Sample();
        Assert.Equal("=A2+1", c.Formula("D6"));
        c.Ed.Protect(c.S, Permissions.None);
        Assert.Equal(("", "6"), (c.Formula("D6"), c["D6"]));
        c["A3"] = "=KÉPLETSZÖVEG(D6)";
        Assert.Equal("#N/A", c["A3"]);
        c.Ed.Paste(c.Ed.Copy(c.S, R("D6")), c.S, R("A3"));
        Assert.Equal(("6", "6"), (c.Formula("A3"), c["A3"]));
        Assert.Empty(c.Ed.FindAll(c.S, new FindOptions("A2+1") { InFormulas = true }));
        c.Ed.Unprotect(c.S);
        Assert.Equal("=A2+1", c.Formula("D6"));
        var book = Again(c.Book);
        Assert.True(book.Styles[book.Sheets[0].StyleAt(5, 3)].HidesFormula);
    }

    // ---- Passwords ----

    [Fact]
    public void OnlyTheRightPasswordTakesItOff()
    {
        var c = Sample();
        c.Ed.Protect(c.S, Permissions.Sort | Permissions.Objects, "Szőlő 12");
        Assert.Equal((true, true, Permissions.Sort | Permissions.Objects), (c.S.IsProtected, c.S.Lock.HasPassword, c.S.Lock.May));
        Assert.Equal("refused.protectedPassword", Refused(() => c["C3"] = "1"));
        Assert.Equal("refused.passwordNeeded", Refused(() => c.Ed.Unprotect(c.S)));
        Assert.Equal("refused.passwordWrong", Refused(() => c.Ed.Unprotect(c.S, "szőlő 12")));
        Assert.Equal("refused.isProtected", Refused(() => c.Ed.Protect(c.S, Permissions.All)));
        var saved = XlsxWriter.Write(c.Book);
        // What stands in the file is not the password.
        foreach (var part in OoxmlPackage.Read(saved) is var p ? p.PartNames : [])
        {
            Assert.DoesNotContain("Szőlő 12", System.Text.Encoding.UTF8.GetString(p.Bytes(part)!));
        }
        var book = Again(c.Book);
        var ed = new Editor(book);
        Assert.Equal((true, Permissions.Sort | Permissions.Objects), (book.Sheets[0].Lock.HasPassword, book.Sheets[0].Lock.May));
        Assert.Equal("refused.passwordWrong", Refused(() => ed.Unprotect(book.Sheets[0], "Szőlő 13")));
        ed.Unprotect(book.Sheets[0], "Szőlő 12");
        Assert.False(book.Sheets[0].IsProtected);
        ed.SetInput(book.Sheets[0], 2, 2, "írható");
        Assert.Equal("refused.passwordLong", Refused(() => ed.Protect(book.Sheets[0], Permissions.None, new string('a', 256))));
    }

    /// <summary>The words Excel 2024 has written for these passwords ("proba", "fuzet", "tart").</summary>
    [Fact]
    public void ThePasswordsOfExcelAreKnown()
    {
        XElement Of(string attributes) => XElement.Parse($"<x {attributes}/>");
        var sheet = Of("algorithmName='SHA-512' hashValue='cM50mXXdQ4cjJ5XUgr6KqqcExtbpjjelHFDhdeYoP7gMOk3QK0HTYUmDkaj6k/UXSgW2fcZjwHc7ssLZpvpEsg==' saltValue='8LrkbLgXcA5JZ3lz8ARuVw==' spinCount='100000'");
        var book = Of("workbookAlgorithmName='SHA-512' workbookHashValue='AzraATctOd+DXHitltEOE1L6cX13TwAQysbRWSmX6l9y5/RZKc9lyYq9U1d5qq/7fS37ScLpN9Z9kG3tmNXlcA==' workbookSaltValue='pNqRTRRVRM3TPZcgpm8i2g==' workbookSpinCount='100000'");
        Assert.Equal((PasswordAnswer.Right, PasswordAnswer.Wrong), (PasswordSum.Check(sheet, "", "proba"), PasswordSum.Check(sheet, "", "Proba")));
        Assert.Equal((PasswordAnswer.Right, PasswordAnswer.Wrong), (PasswordSum.Check(book, "workbook", "fuzet"), PasswordSum.Check(book, "workbook", "")));
        // The sum of 16 bits, as Excel wrote it into an xls: the letters of the Windows it ran on; what that does not have is a question mark.
        foreach (var (word, sum) in new[] { ("a", "CE88"), ("proba", "C61E"), ("PROBA", "C1DE"), ("Titok123", "E13F"), ("abcdefghijklmno", "C6BC"), ("árvíz", "CC64"), ("őűx", "CD0A"), ("€", "CF4A"), ("αb", "CFBF"), ("a b;c", "C2CC") })
        {
            Assert.Equal((word, PasswordAnswer.Right), (word, PasswordSum.Check(Of($"password='{sum}'"), "", word)));
            Assert.Equal((word, PasswordAnswer.Wrong), (word, PasswordSum.Check(Of($"password='{sum}'"), "", word + "2")));
        }
        // On a Hungarian Windows these letters have numbers of their own.
        Assert.Equal(PasswordAnswer.Right, PasswordSum.Check(Of("password='CF8E'"), "", "őűx"));
        Assert.Equal(PasswordAnswer.Right, PasswordSum.Check(Of("password='0000'"), "", ""));
    }

    [Theory]
    [InlineData("algorithmName='WHIRLPOOL' hashValue='AAAA' saltValue='AAAA' spinCount='1'")]
    [InlineData("algorithmName='SHA-512' hashValue='nem az' saltValue='AAAA' spinCount='1'")]
    [InlineData("algorithmName='SHA-512' hashValue='AAAA' saltValue='AAAA' spinCount='999999999'")]
    [InlineData("algorithmName='SHA-512' hashValue='AAAA' saltValue='AAAA' spinCount='-4'")]
    [InlineData("hashValue='AAAA'")]
    [InlineData("password='zzzz'")]
    public void WhatCannotBeCheckedStaysShut(string attributes)
    {
        var c = new Calc("hu-HU");
        c.Book.History.Run("test", () => c.Book.SetXml(c.S, "sheetProtection", XElement.Parse($"<sheetProtection xmlns='{Sheet.Ns}' {attributes} sheet='1'/>")));
        Assert.True(c.S.Lock.HasPassword);
        Assert.Equal("refused.passwordKind", Refused(() => c.Ed.Unprotect(c.S, "x")));
        Assert.True(c.S.IsProtected);
    }

    /// <summary>Whoever does not know the password cannot get around it by undoing or doing again.</summary>
    [Fact]
    public void UndoingNeedsThePasswordToo()
    {
        var c = Sample();
        var h = c.Book.History;
        c.Ed.Protect(c.S, Permissions.None, "titok");
        c["A3"] = "1";
        h.Undo();
        Assert.Equal("2", c["A3"]);
        var state = Calc.State(c.Book);
        Assert.True(c.Book.NeedsPassword(false));
        Assert.Null(h.Undo());
        Assert.Null(c.Book.StepWith(false, "nem ez"));
        Assert.Equal((state, true), (Calc.State(c.Book), h.CanUndo));
        Assert.NotNull(c.Book.StepWith(false, "titok"));
        Assert.False(c.S.IsProtected);
        // Forth is free: nothing gets open by it.
        Assert.False(c.Book.NeedsPassword(true));
        Assert.NotNull(h.Redo());
        Assert.True(c.S.IsProtected);
        c.Ed.Unprotect(c.S, "titok");
        c["C3"] = "7";
        h.Undo();
        Assert.NotNull(h.Undo());
        Assert.True(c.S.IsProtected);
        // Doing the opening again would open it for whoever comes by.
        Assert.True(c.Book.NeedsPassword(true));
        Assert.Null(h.Redo());
        Assert.NotNull(c.Book.StepWith(true, "titok"));
        Assert.False(c.S.IsProtected);
        // Without a password there is nothing to ask for.
        c.Ed.Protect(c.S, Permissions.None);
        Assert.NotNull(h.Undo());
        Assert.False(c.S.IsProtected);
    }

    [Fact]
    public void ThePasswordStandsNowhereInTheSteps()
    {
        var c = Sample();
        using var recorder = new Recorder(c.Ed, c.S, default);
        var missed = new List<string>();
        recorder.Missed += missed.Add;
        c.Ed.Protect(c.S, Permissions.None, "nagyontitkos");
        c.Ed.Unprotect(c.S, "nagyontitkos");
        c.Ed.ProtectBook("nagyontitkos");
        c.Ed.UnprotectBook("nagyontitkos");
        Assert.Equal(["record.password", "record.password", "record.password", "record.password"], missed);
        Assert.DoesNotContain("nagyontitkos", recorder.ToRecording("Próba")?.ToText() ?? "");
        Assert.DoesNotContain("nagyontitkos", c.Book.History.UndoName + c.S.Xml + c.Book.Xml);
        c.Ed.Protect(c.S, Permissions.Sort);
        c.Ed.Unprotect(c.S);
        Assert.Equal(["ProtectStep", "UnprotectStep"], recorder.Steps.TakeLast(2).Select(s => s.GetType().Name));
    }

    // ---- The workbook ----

    [Fact]
    public void TheSheetsOfAWorkbookCanBeLocked()
    {
        var c = Sample();
        var second = c.Ed.AddSheet(1);
        c.Ed.ProtectBook("füzet");
        Assert.Equal((true, true), (c.Book.IsStructureLocked, c.Book.HasStructurePassword));
        foreach (var act in (Action[])[() => c.Ed.AddSheet(1), () => c.Ed.RenameSheet(second, "Más"), () => c.Ed.DeleteSheet(second), () => c.Ed.MoveSheet(second, 0), () => c.Ed.SetSheetHidden(second, true), () => c.Ed.DuplicateSheet(second)])
        {
            Assert.Equal("refused.structure", Refused(act));
        }
        c.Ed.SetInput(second, 0, 0, "a cellák nyitva vannak");
        var book = Again(c.Book);
        var ed = new Editor(book);
        Assert.True(book.IsStructureLocked);
        Assert.Equal(["refused.passwordNeeded", "refused.passwordWrong"], [Refused(() => ed.UnprotectBook()), Refused(() => ed.UnprotectBook("fuzet"))]);
        ed.UnprotectBook("füzet");
        ed.AddSheet(1);
        Assert.False(Again(book).IsStructureLocked);
        // Undone it is locked again, and then doing it again needs the password.
        book.History.Undo();
        book.History.Undo();
        Assert.True(book.IsStructureLocked);
        Assert.Null(book.History.Redo());
        Assert.NotNull(book.StepWith(true, "füzet"));
        // A workbook that has never been saved, without a password.
        var fresh = new Calc("hu-HU");
        fresh.Ed.ProtectBook();
        Assert.Equal((true, false), (Again(fresh.Book).IsStructureLocked, fresh.Book.HasStructurePassword));
        fresh.Ed.UnprotectBook();
        Assert.False(Again(fresh.Book).IsStructureLocked);
    }

    /// <summary>The same password gives the same sum: opened, changed and shut again in one step, a sheet is as locked as before, and undoing that opens nothing.</summary>
    [Fact]
    public void OpenedAndShutInOneStepNeedsNoPasswordToUndo()
    {
        var c = Sample();
        c.Ed.Protect(c.S, Permissions.Sort, "x");
        c.Book.History.StartGroup("undo.macro");
        c.Ed.Unprotect(c.S, "x");
        c["C3"] = "77";
        c.Ed.Protect(c.S, Permissions.Sort, "x");
        c.Book.History.EndGroup();
        Assert.False(c.Book.NeedsPassword(false));
        Assert.NotNull(c.Book.History.Undo());
        Assert.Equal((true, "4"), (c.S.IsProtected, c["C3"]));
        Assert.NotNull(c.Book.History.Redo());
        // With another password it is another lock.
        c.Book.History.StartGroup("undo.macro");
        c.Ed.Unprotect(c.S, "x");
        c.Ed.Protect(c.S, Permissions.Sort, "y");
        c.Book.History.EndGroup();
        Assert.Null(c.Book.History.Undo());
        Assert.Null(c.Book.StepWith(false, "x"));
        Assert.NotNull(c.Book.StepWith(false, "y"));
        Assert.Equal("refused.passwordWrong", Refused(() => c.Ed.Unprotect(c.S, "y")));
    }

    [Fact]
    public void WhatTheFileSaysBesideStays()
    {
        var c = new Calc("hu-HU");
        c.Book.History.Run("test", () => c.Book.SetXml(c.S, "sheetProtection", XElement.Parse($"<sheetProtection xmlns='{Sheet.Ns}' selectLockedCells='1' formatCells='0'/>")));
        Assert.False(c.S.IsProtected);
        c.Ed.Protect(c.S, Permissions.Objects | Permissions.Scenarios);
        Assert.Equal(["sheet=1", "selectLockedCells=1"], c.S.Element("sheetProtection")!.Attributes().Where(a => !a.IsNamespaceDeclaration).Select(a => $"{a.Name}={a.Value}"));
        // Excel's usual protection, word for word.
        c.Ed.Unprotect(c.S);
        c.Ed.Protect(c.S, Permissions.None);
        Assert.Equal(["sheet=1", "objects=1", "scenarios=1"], c.S.Element("sheetProtection")!.Attributes().Where(a => !a.IsNamespaceDeclaration).Select(a => $"{a.Name}={a.Value}"));
    }

    /// <summary>Without the password a macro gets no further than a person, whatever it tries; Excel lets one put another password in place of the old one.</summary>
    [Fact]
    public void AMacroDoesNotGetPastAPassword()
    {
        var c = Sample();
        c.Ed.Protect(c.S, Permissions.Sort, "Titok");
        c.Ed.ProtectBook("Titok");
        var before = Calc.State(c.Book);
        var tries = new[]
        {
            "Range(\"C3\").Value = 5", "ActiveSheet.Unprotect", "ActiveSheet.Unprotect \"titok\"", "ActiveSheet.Unprotect Password:=\"\"", "ActiveSheet.Protect \"uj\"", "ActiveSheet.Protect UserInterfaceOnly:=True",
            "ActiveSheet.Protect \"uj\", UserInterfaceOnly:=True", "ActiveSheet.Protect \"uj\", False, False, False", "ActiveSheet.Protect , False, False, False", "Range(\"C3\").Locked = False", "Cells.Clear",
            "ActiveWorkbook.Unprotect", "ActiveWorkbook.Unprotect \"titok\"", "ActiveWorkbook.Protect \"uj\", False: ActiveSheet.Name = \"x\"", "ActiveSheet.Copy Before:=ActiveSheet", "Worksheets.Add", "ActiveSheet.Tab.Color = 255",
        };
        var said = VbaTry.Do(c, "Dim n\nOn Error Resume Next\n" + string.Join("\n", tries.Select(t => $"{t}\nn = n & Err.Number & \" \": Err.Clear")) + "\nMsgBox n");
        Assert.Equal([string.Concat(Enumerable.Repeat("1004 ", tries.Length))], said);
        Assert.Equal(before, Calc.State(c.Book));
        // Nobody deals with the error: then it is said what was in the way.
        var e = Assert.Throws<Sheets.Vba.Run.VbaStoppedException>(() => VbaTry.Do(c, "Range(\"C3\").Value = 5"));
        Assert.Equal("refused.protectedPassword", Assert.IsType<EditRefusedException>(e.InnerException).Key);
        // Who knows it can open, change and shut again; one step takes all of it back, and nothing stays open.
        VbaTry.Do(c, "ActiveSheet.Unprotect \"Titok\"\nRange(\"C3\").Value = 5\nActiveSheet.Protect \"Titok\", AllowSorting:=True");
        Assert.Equal(("5", true), (c["C3"], c.S.IsProtected));
        Assert.False(c.Book.NeedsPassword(false));
        c.Book.History.Undo();
        Assert.Equal(before, Calc.State(c.Book));
    }

    /// <summary>"UserInterfaceOnly" is for macros alone, and only as long as the workbook is open.</summary>
    [Fact]
    public void AProtectionForPeopleOnlyLetsMacrosThrough()
    {
        var c = Sample();
        VbaTry.Do(c, "ActiveSheet.Protect UserInterfaceOnly:=True\nRange(\"C3\").Value = 5");
        Assert.Equal("5", c["C3"]);
        Assert.Equal("refused.protected", Refused(() => c.Ed.SetInput(c.S, 2, 2, "6")));
        VbaTry.Do(c, "Range(\"C3\").Value = 7");
        Assert.Equal("7", c["C3"]);
        var again = XlsxReader.Read(XlsxWriter.Write(c.Book), CultureInfo.GetCultureInfo("hu-HU"));
        Assert.True(again.Sheets[0].IsProtected);
        Assert.False(again.Sheets[0].IsOpenToMacros);
        c.Book.History.Undo();
        c.Book.History.Undo();
        Assert.False(c.S.IsProtected);
        // Protected by hand it holds for macros as well.
        c.Ed.Protect(c.S, Permissions.None);
        Assert.Equal(["1004"], VbaTry.Do(c, "On Error Resume Next\nRange(\"C3\").Value = 7\nMsgBox Err.Number"));
    }
}
