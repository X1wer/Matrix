// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Xml.Linq;
using Matrix.Common.Files;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;
using Matrix.Sheets.Shapes;
using Matrix.Sheets.Pivots;
using Matrix.Sheets.Vba;
using Xunit;
using Xunit.Abstractions;

namespace Matrix.Tests;

/// <summary>
/// For trying the program against Excel itself, which the tests do not start: set MATRIX_EXCEL to a folder. Workbooks made by Excel in
/// "made" are opened and saved again in several ways, and every file the other tests check is put into "written". What Excel
/// says to them is looked at outside of here.
/// </summary>
internal static class ExcelFiles
{
    public static string? Folder { get; } = Environment.GetEnvironmentVariable("MATRIX_EXCEL") is { Length: > 0 } f ? f : null;

    public static string Ending(byte[] file)
    {
        var package = OoxmlPackage.Read(file);
        var type = package.TypeOf(package.MainPart!)!;
        var macros = type.Contains("macroEnabled", StringComparison.OrdinalIgnoreCase);
        return type.Contains("template", StringComparison.OrdinalIgnoreCase) ? macros ? ".xltm" : ".xltx" : macros ? ".xlsm" : ".xlsx";
    }

    public static void Put(string folder, string name, byte[] file)
    {
        if (Folder is { } home)
        {
            Directory.CreateDirectory(Path.Combine(home, folder));
            File.WriteAllBytes(Path.Combine(home, folder, name), file);
        }
    }

    /// <summary>A file one of the tests has written, called after the test.</summary>
    public static void Keep(byte[] file, string test)
    {
        if (Folder is not null)
        {
            Put("written", $"{test} {Convert.ToHexString(SHA256.HashData(file))[..8]}{Ending(file)}", file);
        }
    }
}

public sealed class ExcelFactAttribute : FactAttribute
{
    public ExcelFactAttribute()
    {
        if (ExcelFiles.Folder is null)
        {
            Skip = "only with MATRIX_EXCEL";
        }
    }
}

public class ExcelFilesTests(ITestOutputHelper output)
{
    private static readonly CultureInfo Hu = CultureInfo.GetCultureInfo("hu-HU");

    /// <summary>Far away from everything the samples hold.</summary>
    private static readonly CellPos Free = new(119, 39);

    /// <summary>
    /// The workbooks of print-make.py ("print"): every print setting is taken away and written anew, into "print-here". Excel has to make the
    /// same PDF of both (print.sh back).
    /// </summary>
    /// <summary>What this program gives for a list of formulas (formulas.txt, over the cells of cells.txt); Excel's own answers come from excel/values.ps1.</summary>
    [ExcelFact]
    public void AListOfFormulasIsWorkedOut()
    {
        var formulas = Path.Combine(ExcelFiles.Folder!, "formulas.txt");
        if (!File.Exists(formulas))
        {
            return;
        }
        var c = new Calc();
        foreach (var (line, row) in File.ReadAllLines(Path.Combine(ExcelFiles.Folder!, "cells.txt")).Select((x, i) => (x, i)))
        {
            foreach (var (text, col) in line.Split('\t').Select((x, i) => (x, i)).Where(x => x.x.Length > 0))
            {
                c.Ed.SetInput(c.S, row, col, text);
            }
        }
        using var ours = new StreamWriter(Path.Combine(ExcelFiles.Folder!, "ours.txt"));
        foreach (var formula in File.ReadLines(formulas))
        {
            string said;
            try
            {
                said = c.Run("=" + formula);
            }
            catch (Exception e) when (e is FormulaException or EditRefusedException)
            {
                said = "REFUSED";
            }
            ours.WriteLine(formula + "\t" + said);
        }
    }

    [ExcelFact]
    public void PrintSettingsAreWrittenForExcel()
    {
        foreach (var file in Directory.GetFiles(Path.Combine(ExcelFiles.Folder!, "print"), "*.xlsx"))
        {
            var book = XlsxReader.Read(File.ReadAllBytes(file), Hu);
            var editor = new Editor(book);
            foreach (var s in book.Sheets.Where(s => s.IsWorksheet))
            {
                var (page, breaks) = (PageSettings.Of(s), PageBreaks.Of(s));
                editor.SetPage(s, new PageSettings { Paper = 8, Landscape = !page.Landscape, Scale = 77, Header = "&Cmás", OtherFirst = true, FirstFooter = "x", Notes = NotesOnPaper.AtEnd }.Print([Area.Of(3, 3)]));
                editor.ClearBreaks(s);
                editor.SetPage(s, page);
                foreach (var r in breaks.Rows)
                {
                    editor.BreakPage(s, Area.Of(r, 0), true, true);
                }
                foreach (var c in breaks.Cols)
                {
                    editor.BreakPage(s, Area.Of(0, c), false, true);
                }
                Assert.Equal(page, PageSettings.Of(s));
            }
            var saved = XlsxWriter.Write(book);
            PreservationTests.AssertValid(saved);
            ExcelFiles.Put("print-here", Path.GetFileName(file), saved);
        }
    }

    /// <summary>Windows with pictures, written for Excel ("forms-here"): what it says about them is looked at with forms.ps1 -Look.</summary>
    [ExcelFact]
    public void FormsWithPicturesAreWrittenForExcel()
    {
        // Into a workbook of Excel's own: a project written here from nothing is not enough for it.
        var package = OoxmlPackage.Read(File.ReadAllBytes(Path.Combine(ExcelFiles.Folder!, "forms", "repo.xlsm")));
        var name = package.PartNames.First(n => n.EndsWith("vbaProject.bin", StringComparison.OrdinalIgnoreCase));
        var file = CompoundFile.Read(package.Bytes(name)!);
        var streams = file.Entries.Where(e => !e.IsStorage && !e.Path.StartsWith("Vevo/", StringComparison.Ordinal)).Select(e => (e.Path, file.Bytes(e, int.MaxValue, out _))).ToList();
        // The same project written anew, as it is when it comes out of an old workbook: Excel has to find the frames and pages in it, too.
        List<(string, byte[])> all = [.. file.Entries.Where(e => !e.IsStorage).Select(e => (e.Path, file.Bytes(e, int.MaxValue, out _)))];
        package.Set(name, CompoundWriter.Write(all, file.Entries.Where(e => e.IsStorage).ToDictionary(e => e.Path, e => e.Class)));
        ExcelFiles.Put("forms-here", "anew.xlsm", package.ToBytes());
        foreach (var (what, form) in FormSample.Kinds())
        {
            package.Set(name, CompoundWriter.Write([.. streams, .. form.Streams("Vevo").Select(s => ("Vevo/" + s.Path, s.Bytes))], form.Classes.ToDictionary(c => "Vevo/" + c.Key, c => c.Value)));
            ExcelFiles.Put("forms-here", what + ".xlsm", package.ToBytes());
        }
    }

    /// <summary>Workbooks with windows, opened, changed and saved by this program ("forms-here"): Excel has to find the same on them.</summary>
    [ExcelFact]
    public void WorkbooksWithFormsAreSaved()
    {
        foreach (var path in Directory.GetFiles(Path.Combine(ExcelFiles.Folder!, "forms"), "*.xlsm"))
        {
            var book = XlsxReader.Read(File.ReadAllBytes(path), Hu);
            new Editor(book).SetInput(book.Sheets[0], 2, 2, "=1+1");
            ExcelFiles.Put("forms-here", "saved-" + Path.GetFileName(path), XlsxWriter.Write(book, XlsxKind.MacroWorkbook));
        }
    }

    /// <summary>The window Excel has made is opened by its macro, here, and used; what comes of it is saved for Excel ("forms-here"): a new line in the sheet, and the window as it was.</summary>
    [ExcelFact]
    public void AWindowIsUsedAndTheWorkbookSaved()
    {
        var book = XlsxReader.Read(File.ReadAllBytes(Path.Combine(ExcelFiles.Folder!, "forms", "repo.xlsm")), Hu);
        var module = VbaProject.Of(book)!.Modules.First(m => m.Name == "Modul1");
        var program = Matrix.Sheets.Vba.Run.VbaProgram.Read(book, module, module.Procedures.Single(p => p.Name == "VevoFelvetele"));
        Assert.True(program.CanRun, string.Join("; ", program.Problems.Select(VbaTry.Said)));
        var step = 0;
        new Matrix.Sheets.Vba.Run.VbaRunner(new Editor(book), program, book.Sheets[0], [Area.Of(0, 0)]).RunAll(null, r => r.Windows[0] is var f && step++ switch
        {
            0 => r.Write(f.Find("txtNev")!, "Kovács Őrs", 10, 0), 1 => r.Choose(f.Find("cboVaros")!, 1), 2 => r.Press(f.Find("optKartya")!), 3 => r.Press(f.Find("cmdMentes")!), _ => false,
        });
        Assert.Equal(("Kovács Őrs", "Pécs"), (book.Sheets[0].ValueAt(1, 0).Text, book.Sheets[0].ValueAt(1, 1).Text));
        ExcelFiles.Put("forms-here", "used-repo.xlsm", XlsxWriter.Write(book, XlsxKind.MacroWorkbook));
    }

    /// <summary>The windows in "forms", control by control and value by value.</summary>
    [ExcelFact]
    public void FormsAreReadAsExcelSaysTheyAre()
    {
        var (all, bad) = (0, 0);
        foreach (var path in new[] { "forms", "forms-here" }.Select(f => Path.Combine(ExcelFiles.Folder!, f)).Where(Directory.Exists).SelectMany(f => Directory.GetFiles(f, "*.xlsm")).Where(p => File.Exists(Path.ChangeExtension(p, ".seen.txt"))).Order(StringComparer.Ordinal))
        {
            var (wrong, compared) = ExcelForms.Compare(File.ReadAllBytes(path), File.ReadLines(Path.ChangeExtension(path, ".seen.txt")));
            output.WriteLine($"{Path.GetFileName(path)}: {compared} values, {wrong.Count} different");
            // The same thing again and again is said once for each kind.
            foreach (var group in wrong.GroupBy(w => System.Text.RegularExpressions.Regex.Replace(w, @"^\S+ \S+ (?=\()", "")).OrderByDescending(g => g.Count()))
            {
                output.WriteLine($"   {group.Count()} x {group.First()}");
            }
            (all, bad) = (all + compared, bad + wrong.Count);
        }
        output.WriteLine($"{all} values, {bad} different");
        Assert.Equal(0, bad);
    }

    /// <summary>What Excel has put behind this password ("locked") is opened, and files with it are written for Excel ("locked-here").</summary>
    [ExcelFact]
    public void FilesWithAPasswordGoBothWays()
    {
        const string Password = "Szőlő 12 Űr";
        byte[]? plain = null;
        foreach (var path in Directory.GetFiles(Path.Combine(ExcelFiles.Folder!, "locked"), "*.xls?").Order(StringComparer.Ordinal))
        {
            var file = File.ReadAllBytes(path);
            var name = Path.GetFileName(path);
            Assert.True(ProtectedFile.IsOne(file), name);
            var closed = ProtectedFile.Read(file);
            Assert.Null(closed.OpenWithout());
            Assert.Null(closed.Open(Password.ToLowerInvariant()));
            plain = closed.Open(Password);
            Assert.True(plain is not null, name + ": the password of Excel does not open it");
            var book = XlsxReader.Read(plain, Hu);
            Assert.Equal("Secret", book.Sheets[0].Name);
            Assert.True(book.Sheets[0].ValueAt(0, 7).Number > 100_000);
            book.Calculator.RecalculateAll();
            new Editor(book).SetInput(book.Sheets[0], 0, 8, "itt járt a Mátrix");
            ExcelFiles.Put("locked-here", name, ProtectedFile.Make(XlsxWriter.Write(book, XlsxWriter.KindOf(path)), Password));
            // Everything beside the encrypted parts is, byte for byte, what Excel writes itself.
            CompoundFile theirs = CompoundFile.Read(file), ours = CompoundFile.Read(ProtectedFile.Make(plain, Password));
            Assert.Equal(theirs.Entries.Select(e => e.Path).Order(StringComparer.Ordinal), ours.Entries.Select(e => e.Path).Order(StringComparer.Ordinal));
            foreach (var e in theirs.Entries.Where(e => !e.IsStorage && e.Path[0] == 6))
            {
                Assert.Equal(theirs.Bytes(e, 10_000, out _), ours.Bytes(ours.Find(e.Path)!, 10_000, out _));
            }
        }
        // The kind of Office 2007 is not written any more, neither here nor by Excel, but Excel has to understand what the tests take for it.
        foreach (var bits in new[] { 128, 192, 256 })
        {
            ExcelFiles.Put("locked-here", $"as-in-2007-{bits}.xlsx", ProtectionTests.Older(XlsxWriter.Write(XlsxReader.Read(plain!, Hu)), Password, bits));
        }
        // More than seven megabytes: the container is put together in another way.
        var large = Workbook.Create(Hu, "Nagy");
        var random = new Random(3);
        var ed = new Editor(large);
        ed.PasteText(large.Sheets[0], new CellPos(0, 0), string.Join('\n', Enumerable.Range(0, 90_000).Select(_ => string.Join('\t', Enumerable.Range(0, 8).Select(_ => random.NextInt64(1L << 50))))));
        var packed = XlsxWriter.Write(large);
        Assert.True(packed.Length > 7_200_000, packed.Length.ToString(CultureInfo.InvariantCulture));
        ExcelFiles.Put("locked-here", "large.xlsx", ProtectedFile.Make(packed, Password));
    }

    /// <summary>
    /// A formula this program takes and Excel does not makes the whole file a damaged one for Excel. So: the formulas of the tests, spoilt at
    /// random; those that are taken here are written down, for Excel to say what it thinks of them.
    /// </summary>
    [ExcelFact]
    public void FormulasThatAreTakenHere()
    {
        var known = typeof(FormulaTests).GetMethods().SelectMany(m => m.GetCustomAttributes<InlineDataAttribute>().SelectMany(a => a.GetData(m))).SelectMany(d => d.OfType<string>())
            .Where(s => s.Length is > 1 and < 90 && s[0] == '=' && !s.Contains('!') && !s.Contains(".xls")).Select(s => s[1..]).Distinct().ToList();
        string[] bits = ["?", ":", ",", "(", ")", "$", "'", "\"", "#", "@", "{", "}", "[", "]", "%", "&", "^", " ", "-", "+", "*", "/", ".", "<", ">", "=", ";", "A1", "B2:C3", "A:B", "2:3", "DV", "abc", "TRUE", "1", "0.5", "1E3", "SUM(", "IF(", "Sheet1!", "'Sheet1'!", "#REF!", "#N/A", "{1,2;3,4}", "R1C1", "R", "C", "x.y", "\\a", "_b", "é", "A1#", "LET(x,1,x)", "LAMBDA(x,x)", "A0", "XFE1", "A1048577"];
        var random = new Random(11);
        var taken = new SortedSet<string>(StringComparer.Ordinal);
        var book = Workbook.Create(CultureInfo.GetCultureInfo("en-US"), "Sheet1");
        var ed = new Editor(book);
        void Try(string text)
        {
            // As the user types it.
            var home = book.Sheets[0];
            try
            {
                ed.SetInput(home, 19, 9, "=" + text);
            }
            catch (Exception e) when (e is FormulaException or EditRefusedException)
            {
                return;
            }
            if (home.Cells.Get(19, 9)?.Formula is { } f && f.FileText(19, 9) is var written && !written.Contains('\n') && !written.Contains(".xl", StringComparison.OrdinalIgnoreCase))
            {
                taken.Add(written);
            }
        }
        known.ForEach(Try);
        var sound = taken.Count;
        for (var i = 0; i < 20_000; i++)
        {
            var s = known[random.Next(known.Count)];
            for (var n = random.Next(1, 3); n > 0 && s.Length > 0; n--)
            {
                var at = random.Next(s.Length + 1);
                var to = Math.Min(s.Length, at + random.Next(random.Next(2) == 0 ? 2 : 6));
                s = s[..at] + (random.Next(4) == 0 ? "" : bits[random.Next(bits.Length)]) + s[to..];
            }
            Try(s);
        }
        foreach (var a in bits)
        {
            foreach (var b in bits)
            {
                Try(a + b);
                Try("SUM(" + a + b + ")");
                Try(a + b + bits[random.Next(bits.Length)]);
                Try(bits[random.Next(bits.Length)] + a + b);
            }
        }
        output.WriteLine($"{sound} sound ones, {taken.Count} in all");
        // As many as Excel can be told of in a minute or two.
        var some = taken.ToArray();
        random.Shuffle(some);
        File.WriteAllLines(Path.Combine(ExcelFiles.Folder!, "formulas.txt"), some.Take(12_000).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// What Excel asks of the arguments of every function known here: how many there can be, which of them have to be cells, and which
    /// functions can stand where cells are asked for. The answers are in <see cref="ExcelRules"/>.
    /// </summary>
    [ExcelFact]
    public void EveryFunctionWithEveryKindOfArgument()
    {
        var lines = new List<string>();
        foreach (var f in FunctionTable.All.Where(f => f.Name is not ("LET" or "LAMBDA")).OrderBy(f => f.Name, StringComparer.Ordinal))
        {
            string Usual(int i) => f.Kind(i) switch { 'n' => "1", 's' => "\"a\"", 'b' => "TRUE", 'v' => "1", _ => "A1:A3" };
            string Call(int count, int odd = -1, string with = "1") => $"{f.FileName}({string.Join(",", Enumerable.Range(0, count).Select(i => i == odd ? with : Usual(i)))})";
            var most = Math.Min(f.Max, f.Min + 12);
            lines.AddRange([Call(f.Min), Call(most), $"COUNTIF({Call(f.Min)},1)"]);
            lines.AddRange(Enumerable.Range(f.Min + 1, Math.Max(0, Math.Min(5, most - f.Min - 1))).Select(n => Call(n)));
            var shown = Math.Max(f.Min, Math.Min(f.Max, 5));
            lines.AddRange(Enumerable.Range(0, shown).Where(i => f.Kind(i) is 'r' or 'a').SelectMany(i => new[] { Call(shown, i), Call(shown, i, "") }));
        }
        File.WriteAllLines(Path.Combine(ExcelFiles.Folder!, "functions.txt"), lines.Distinct());
    }

    /// <summary>Pivot tables made here ("pivots"), each in a file of its own: Excel works them out anew as soon as it opens them.</summary>
    [ExcelFact]
    public void PivotTablesMadeHere()
    {
        string[] groups = ["Élelmiszer", "Rezsi", "Utazás", "Ruha"], shops = ["Piac", "Vízmű", "Kisbolt"];
        void Make(string name, PivotPlan plan, Action<Editor, Sheet>? before = null, Action<Editor>? after = null)
        {
            var book = Workbook.Create(Hu, "Kiadások");
            var (ed, s, random) = (new Editor(book), book.Sheets[0], new Random(7));
            ed.PasteText(s, new CellPos(0, 0), "Dátum\tKategória\tBolt\tÖsszeg\tMegjegyzés\n" + string.Join('\n', Enumerable.Range(0, 30).Select(i => $"2026.{i % 12 + 1:00}.{i % 27 + 1:00}\t{groups[random.Next(4)]}\t{shops[random.Next(3)]}\t{random.Next(100, 20000)}\t{(i % 5 == 0 ? "Kis Éva; Pécs" : "")}")));
            before?.Invoke(ed, s);
            ed.AddPivot(ed.PivotSourceOf(ed.ListAt(s, Area.Of(0, 0))), plan, "Kimutatás");
            after?.Invoke(ed);
            var file = XlsxWriter.Write(book);
            XlsxWriter.Verify(book, file);
            ExcelFiles.Put("pivots", name + ".xlsx", file);
        }
        PivotPlan By(int row, params PivotAsk[] values) => new() { Rows = [new PivotBy(row)], Values = values.Length > 0 ? values : [new PivotAsk(3)] };
        Make("1-sum", By(1));
        Make("2-count", By(2, new PivotAsk(3, PivotFunction.Count)));
        Make("3-count-of-texts", By(1, new PivotAsk(2, PivotFunction.Count)));
        Make("4-quarters", new PivotPlan { Rows = [new PivotBy(1)], Columns = [new PivotBy(0, PivotUnit.Quarters)], Values = [new PivotAsk(3)] });
        Make("5-months", new PivotPlan { Rows = [new PivotBy(0, PivotUnit.Months)], Values = [new PivotAsk(3)] });
        Make("6-dates", By(0));
        Make("7-two-values", By(1, new PivotAsk(3), new PivotAsk(3, PivotFunction.Average)));
        Make("8-rows-and-columns", new PivotPlan { Rows = [new PivotBy(1), new PivotBy(2)], Columns = [new PivotBy(4)], Values = [new PivotAsk(3)] });
        Make("9-blanks", By(4));
        Make("10-errors", By(1), (ed, s) => ed.SetInput(s, 4, 3, "=1/0"));
        Make("11-texts-among-numbers", By(3, new PivotAsk(1, PivotFunction.Count)), (ed, s) => ed.SetInput(s, 4, 3, "sok"));
        Make("12-changed-since", By(1), after: ed => ed.SetInput(ed.Book.Sheets[0], 3, 1, "Új kategória"));
        Make("13-formula-above", By(1), after: ed => ed.SetInput(ed.Book.FindSheet("Kimutatás")!, 0, 1, "=EGYEDI(B2:B12)"));
        Make("14-largest-first", By(1) with { LargestFirst = true });
        var show = 0;
        foreach (var s in Enum.GetValues<PivotShow>().Where(s => s is not (PivotShow.PercentOfParent or PivotShow.PercentOf)))
        {
            Make($"20-{++show:00}-{s}", new PivotPlan { Rows = [new PivotBy(1), new PivotBy(2)], Columns = [new PivotBy(0, PivotUnit.Quarters)], Values = [new PivotAsk(3), new PivotAsk(3, PivotFunction.Sum, s)] });
        }
        Make("30-top", new PivotPlan { Rows = [new PivotBy(1), new PivotBy(2)], Values = [new PivotAsk(3)], Top = new PivotTop(2) });
        Make("31-smallest-first-largest", By(2, new PivotAsk(3, PivotFunction.Average, PivotShow.PercentOfTotal)) with { Top = new PivotTop(2, true), LargestFirst = true });
        Make("32-weeks", new PivotPlan { Rows = [new PivotBy(0, PivotUnit.Days, 7)], Values = [new PivotAsk(3)] });
        Make("33-ranges", new PivotPlan { Rows = [new PivotBy(3, PivotUnit.Ranges, 5000)], Columns = [new PivotBy(1)], Values = [new PivotAsk(2, PivotFunction.Count)] });
        Make("34-small-ranges", new PivotPlan { Rows = [new PivotBy(3, PivotUnit.Ranges, 0.25)], Values = [new PivotAsk(2, PivotFunction.Count)] }, (ed, s) =>
        {
            for (var i = 0; i < 30; i++)
            {
                ed.SetInput(s, i + 1, 3, (i * 0.37).ToString("0.00", Hu));
            }
        });
        Make("35-folded", new PivotPlan { Rows = [new PivotBy(1), new PivotBy(2)], Columns = [new PivotBy(0, PivotUnit.Months)], Values = [new PivotAsk(3), new PivotAsk(3, PivotFunction.Count)] }, after: ed =>
        {
            ed.FoldPivot(ed.Book.Sheets[1].Pivots.All[0], "Kategória", "Rezsi", true);
            ed.FoldPivot(ed.Book.Sheets[1].Pivots.All[0], "Év", null, true);
        });
        Make("36-beside", By(1), after: ed => ed.AddPivot(ed.PivotSourceOf(ed.ListAt(ed.Book.Sheets[0], Area.Of(0, 0))), By(2) with { Filters = [new PivotBy(1)] }, "K", (ed.Book.Sheets[0], new CellPos(0, 6))));
        Make("37-changed-back", By(1, new PivotAsk(3, PivotFunction.Sum, PivotShow.RankDescending)) with { Top = new PivotTop(3) }, after: ed => ed.ChangePivot(ed.Book.Sheets[1].Pivots.All[0], By(2)));
        Make("15-two-tables", By(1), after: ed => ed.AddPivot(ed.PivotSourceOf(ed.ListAt(ed.Book.Sheets[0], Area.Of(0, 0))), By(2), "Másik"));
    }

    /// <summary>
    /// Pivot tables made by Excel with one uncommon setting each ("piv", by pivots.ps1). The program has to come to the same cells by itself,
    /// and again after the list has changed: what Excel makes of the same changes is in "piv-after". Ours go into "piv-here", for Excel to
    /// refresh them once more. The first line of the report says how many are understood and how many come out the same.
    /// </summary>
    [ExcelFact]
    public void PivotTablesOfExcelAreRefreshed()
    {
        var (all, understood, same) = (0, 0, 0);
        var said = new List<string>();
        var only = Environment.GetEnvironmentVariable("MATRIX_PIVOTS") ?? "*";
        foreach (var path in Directory.GetFiles(Path.Combine(ExcelFiles.Folder!, "piv"), only + ".xlsx").Order(StringComparer.Ordinal))
        {
            var name = Path.GetFileName(path);
            var file = File.ReadAllBytes(path);
            Workbook book = XlsxReader.Read(file, Hu), theirs = XlsxReader.Read(File.ReadAllBytes(Path.Combine(ExcelFiles.Folder!, "piv-after", name)), Hu);
            var ed = new Editor(book);
            // The day the samples were made, for "last month" and the like.
            var made = DateTime.Parse(OoxmlPackage.Read(file).Xml("docProps/core.xml")!.Elements().Last(e => e.Name.LocalName is "created" or "modified").Value, CultureInfo.InvariantCulture);
            book.Now = () => made;
            var tables = book.Sheets.SelectMany(s => s.Pivots.All).ToList();
            var bad = tables.ToDictionary(t => t.Name, t => ed.PivotProblem(t) is { } e ? e.Key + "(" + string.Join(",", e.Args) + ")" : null);
            ChangeTheList(book);
            foreach (var t in tables)
            {
                all++;
                if (bad[t.Name] is { } why)
                {
                    said.Add($"{name}, {t.Name}: not understood, {why}");
                    continue;
                }
                understood++;
                var sheet = book.FindSheet(t.Sheet.Name)!;
                try
                {
                    ed.RefreshPivot(sheet.Pivots.All[0]);
                }
                catch (EditRefusedException e)
                {
                    said.Add($"{name}, {t.Name}: not refreshed, {e.Key}({string.Join(",", e.Args)})");
                    continue;
                }
                catch (Exception e)
                {
                    said.Add($"{name}, {t.Name}: {e}");
                    continue;
                }
                var there = theirs.FindSheet(t.Sheet.Name)!;
                var wrong = new List<string>();
                var area = sheet.UsedArea.Union(there.UsedArea);
                for (var r = area.Row1; r <= area.Row2; r++)
                {
                    for (var c = area.Col1; c <= area.Col2; c++)
                    {
                        CellValue x = sheet.ValueAt(r, c), y = there.ValueAt(r, c);
                        if (!(x.IsNumber && y.IsNumber ? Math.Abs(x.Number - y.Number) <= 1e-9 * Math.Max(1, Math.Abs(y.Number)) : x.IsText && y.IsText ? x.Text == y.Text : x.IsEmpty && y is { IsText: true, Text: "" } || x == y))
                        {
                            wrong.Add($"{A1.Cell(r, c)} {Calc.Text(x)} for {Calc.Text(y)}");
                        }
                    }
                }
                if (ed.PivotProblem(sheet.Pivots.All[0]) is { } after)
                {
                    wrong.Add("not understood any more: " + after.Key + "(" + string.Join(",", after.Args) + ")");
                }
                XElement ours = sheet.Pivots.All[0].Xml, own = there.Pivots.All[0].Xml;
                foreach (var part in new[] { "location", "rowFields", "rowItems", "colFields", "colItems", "filters", "conditionalFormats" })
                {
                    // Which number an item has does not matter; Excel leaves out those that have gone.
                    string Of(XElement e) => System.Text.RegularExpressions.Regex.Replace(e.Elements().FirstOrDefault(x => x.Name.LocalName == part)?.ToString(SaveOptions.DisableFormatting) ?? "", part.EndsWith("Items", StringComparison.Ordinal) ? "<x( v=\"(?!10488)[0-9]+\")? />" : "<never>", "<x />");
                    if (wrong.Count == 0 && Of(ours) != Of(own))
                    {
                        var at = Enumerable.Range(0, Math.Min(Of(ours).Length, Of(own).Length)).FirstOrDefault(i => Of(ours)[i] != Of(own)[i]);
                        wrong.Add($"{part}: …{Of(ours)[Math.Max(0, at - 60)..Math.Min(Of(ours).Length, at + 60)]}… for …{Of(own)[Math.Max(0, at - 60)..Math.Min(Of(own).Length, at + 60)]}…");
                    }
                }
                if (wrong.Count == 0)
                {
                    same++;
                }
                else
                {
                    said.Add($"{name}, {t.Name}: {wrong.Count} different: {string.Join("; ", wrong.Take(6))}");
                }
            }
            var saved = XlsxWriter.Write(book);
            XlsxWriter.Verify(book, saved);
            ExcelFiles.Put("piv-here", name, saved);
            PreservationTests.AssertValid(saved);
        }
        File.WriteAllLines(Path.Combine(ExcelFiles.Folder!, $"pivots-{only.Replace('*', '_')}.txt"), [$"{all} pivot tables, {understood} understood, {same} the same as Excel's after a change", .. said]);
    }

    /// <summary>Those of Excel with groups folded away and shown again, moved, and arranged anew where the panel can ("piv-folded"); and all of them out of binary workbooks ("piv-bin").</summary>
    [ExcelFact]
    public void PivotTablesOfExcelAreFolded()
    {
        var file = File.ReadAllBytes(Path.Combine(ExcelFiles.Folder!, "piv", "repo.xlsx"));
        foreach (var name in XlsxReader.Read(file, Hu).Sheets.SelectMany(s => s.Pivots.All).Select(t => t.Name))
        {
            var book = XlsxReader.Read(file, Hu);
            var ed = new Editor(book);
            foreach (var other in book.Sheets.Where(s => s.Name != "Data" && s.Name != name).ToList())
            {
                ed.DeleteSheet(other);
            }
            PivotTable Now() => book.Sheets.SelectMany(s => s.Pivots.All).Single();
            var changed = false;
            for (var r = Now().Body.Row1; r <= Now().Body.Row2 && !changed; r++)
            {
                if (ed.PivotFoldAt(Now(), r, Now().Body.Col1) is { } f)
                {
                    ed.FoldPivot(Now(), f.Field, f.Item, !f.Folded);
                    changed = true;
                }
            }
            if (ed.PlanOf(Now(), ed.SourceOf(Now())) is { } plan)
            {
                ed.ChangePivot(Now(), plan with { LargestFirst = !plan.LargestFirst, Top = new PivotTop(3) });
                changed = true;
            }
            if (changed)
            {
                ed.InsertRows(Now().Sheet, 0, 2);
                var saved = XlsxWriter.Write(book);
                XlsxWriter.Verify(book, saved);
                ExcelFiles.Put("piv-folded", name + ".xlsx", saved);
            }
        }
        foreach (var path in Directory.Exists(Path.Combine(ExcelFiles.Folder!, "piv-bin")) ? Directory.GetFiles(Path.Combine(ExcelFiles.Folder!, "piv-bin"), "*.xlsb") : [])
        {
            var book = XlsxReader.Read(File.ReadAllBytes(path), Hu);
            var ed = new Editor(book);
            var tables = book.Sheets.SelectMany(s => s.Pivots.All).ToList();
            var not = tables.Where(t => ed.PivotProblem(t) is not null).Select(t => t.Name + ": " + ed.PivotProblem(t)!.Key + "(" + string.Join(",", ed.PivotProblem(t)!.Args) + ")").ToList();
            output.WriteLine($"{Path.GetFileName(path)}: {tables.Count} pivot tables, {tables.Count - not.Count} understood; {string.Join("; ", not)}; lost {string.Join(", ", book.Lost)}");
        }
    }

    /// <summary>As in pivots.ps1.</summary>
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

    /// <summary>To find the one Excel does not like: each table of the samples named by MATRIX_PIVOTS refreshed alone, in a file of its own ("piv-one").</summary>
    [ExcelFact]
    public void PivotTablesOneByOne()
    {
        if (Environment.GetEnvironmentVariable("MATRIX_PIVOTS") is not { } only)
        {
            return;
        }
        var file = File.ReadAllBytes(Path.Combine(ExcelFiles.Folder!, "piv", only + ".xlsx"));
        foreach (var name in XlsxReader.Read(file, Hu).Sheets.SelectMany(s => s.Pivots.All).Select(t => t.Name))
        {
            var book = XlsxReader.Read(file, Hu);
            var ed = new Editor(book);
            foreach (var other in book.Sheets.Where(s => s.Name != "Data" && s.Name != name).ToList())
            {
                ed.DeleteSheet(other);
            }
            var table = book.Sheets.SelectMany(s => s.Pivots.All).Single();
            if (ed.PivotProblem(table) is null)
            {
                ChangeTheList(book);
                ed.RefreshPivot(book.Sheets.SelectMany(s => s.Pivots.All).Single());
                ExcelFiles.Put("piv-one", $"{only} {name}.xlsx", XlsxWriter.Write(book));
            }
        }
    }

    /// <summary>Old workbooks Excel has put behind a password ("old-locked").</summary>
    [ExcelFact]
    public void OldWorkbooksWithAPasswordOpen()
    {
        foreach (var path in Directory.GetFiles(Path.Combine(ExcelFiles.Folder!, "old-locked"), "*.xls").Order(StringComparer.Ordinal))
        {
            var (file, name) = (File.ReadAllBytes(path), Path.GetFileName(path));
            if (name == "excel95.xls")
            {
                Assert.False(ProtectedFile.IsOne(file));
                Assert.Equal(OpenProblem.OldFormat, Assert.Throws<FileOpenException>(() => Matrix.Sheets.Files.Old.OldWorkbook.Read(file, Hu)).Problem);
                continue;
            }
            if (ProtectedFile.IsOne(file))
            {
                var closed = ProtectedFile.Read(file);
                Assert.Null(closed.Open("abcdef 12"));
                var isFree = closed.OpenWithout();
                Assert.Equal(name == "structure.xls", isFree is not null);
                file = isFree ?? closed.Open(name == "usual.xls" ? "Szőlő 12" : "Abcdef 12");
                Assert.True(file is not null, name + ": the password of Excel does not open it");
            }
            var book = Matrix.Sheets.Files.Old.OldWorkbook.Read(file, Hu);
            output.WriteLine($"{name}: {string.Join(", ", book.Lost)}");
            Assert.Empty(book.Lost);
            Assert.Equal("Secret", book.Sheets[0].Name);
            Assert.Equal(40, Enumerable.Range(1, 40).Count(r => book.Sheets[0].ValueAt(r, 3).Number > 0));
            Assert.Equal(new string('ő', 5000) + "x", book.Sheets[0].ValueAt(1, 9).Text);
            Assert.Equal(20_000, book.Sheets[0].ValueAt(0, 9).Text.Length);
        }
    }

    /// <summary>
    /// Old workbooks made by Excel ("old") are saved as new ones: as they are ("old-here"), and with every cell written anew
    /// ("old-edited"). Excel's own conversion of them ("old-by-excel") is what they are held against outside of here.
    /// </summary>
    [ExcelFact]
    public void OldWorkbooksGoIntoNewOnes() => GoIntoNewOnes("old", "*.xls", Matrix.Sheets.Files.Old.OldWorkbook.Read);

    /// <summary>A binary workbook Excel has put behind a password ("bin-locked").</summary>
    [ExcelFact]
    public void ABinaryWorkbookWithAPasswordOpens()
    {
        var closed = ProtectedFile.Read(File.ReadAllBytes(Path.Combine(ExcelFiles.Folder!, "bin-locked", "locked.xlsb")));
        Assert.Null(closed.Open("abcdef 12"));
        var book = XlsxReader.Read(closed.Open("Abcdef 12")!, Hu);
        Assert.Equal((true, "Secret", 0), (book.IsBinary, book.Sheets[0].Name, book.Lost.Count));
        Assert.True(book.Sheets[0].ValueAt(0, 7).Number > 100_000);
    }

    /// <summary>
    /// The same for binary workbooks ("bin"). "bin-raw" is what is made of them in memory, to be held against Excel's own conversion ("bin-by-excel")
    /// element by element.
    /// </summary>
    [ExcelFact]
    public void BinaryWorkbooksGoIntoNewOnes()
    {
        foreach (var path in Directory.GetFiles(Path.Combine(ExcelFiles.Folder!, "bin"), "*.xlsb"))
        {
            ExcelFiles.Put("bin-raw", Path.GetFileNameWithoutExtension(path) + ".xlsx", Matrix.Sheets.Files.Binary.BinaryWorkbook.Convert(OoxmlPackage.Read(File.ReadAllBytes(path))).Package.ToBytes());
        }
        GoIntoNewOnes("bin", "*.xlsb", XlsxReader.Read);
    }

    /// <summary>
    /// Files in the formats of other programs, made by Excel or by hand ("foreign": ods, xml, mht, htm, txt, xls), as they are ("foreign-here") and with every
    /// cell written anew ("foreign-edited"). What Excel makes of them ("foreign-by-excel") is what they are held against outside of here.
    /// </summary>
    [ExcelFact]
    public void ForeignFilesGoIntoNewOnes()
    {
        var (failed, said) = (new List<string>(), new List<string>());
        foreach (var path in Directory.GetFiles(Path.Combine(ExcelFiles.Folder!, "foreign")).Order(StringComparer.Ordinal))
        {
            var name = Path.GetFileName(path);
            try
            {
                foreach (var folder in (string[])["foreign-here", "foreign-edited"])
                {
                    var (book, import) = Matrix.Sheets.Files.Foreign.ForeignFile.Open(File.ReadAllBytes(path), Hu, Path.GetFileNameWithoutExtension(path), path.EndsWith(".txt", StringComparison.Ordinal));
                    if (folder == "foreign-edited")
                    {
                        var ed = new Editor(book);
                        book.Calculator.RecalculateAll();
                        foreach (var s in book.Sheets.Where(s => ed.Refusal(s, Area.Of(Free.Row, Free.Col)) is null))
                        {
                            ed.SetInput(s, Free.Row, Free.Col, "1");
                        }
                    }
                    else
                    {
                        said.Add($"{name}: {book.Source}, sheets {string.Join(", ", book.Sheets.Select(s => $"{s.Name} {s.UsedArea}"))}; lost {string.Join(", ", book.Lost)} ({book.LostFormulas}); {(import is null ? "" : $"skip {import.Guess.Skip}, preface {import.Preface}, header {import.Guess.Header}, point {import.Guess.Decimal}, {string.Join(" ", import.Guess.Columns.Select(c => c.Kind))}")}");
                    }
                    var saved = XlsxWriter.Write(book);
                    XlsxWriter.Verify(book, saved);
                    ExcelFiles.Put(folder, name + ".xlsx", saved);
                    PreservationTests.AssertValid(saved, untouched: ["/xl/charts/", "/xl/drawings/"]);
                }
            }
            catch (FileOpenException e)
            {
                said.Add($"{name}: NOT OPENED, {e.Problem}");
            }
            catch (Exception e)
            {
                failed.Add($"{name}: {e}");
            }
        }
        File.WriteAllLines(Path.Combine(ExcelFiles.Folder!, "foreign-here.txt"), said);
        Assert.True(failed.Count == 0, string.Join("\n", failed));
    }

    private void GoIntoNewOnes(string source, string kinds, Func<byte[], CultureInfo, Workbook> read)
    {
        var failed = new List<string>();
        foreach (var path in Directory.GetFiles(Path.Combine(ExcelFiles.Folder!, source), kinds).Order(StringComparer.Ordinal))
        {
            var name = Path.GetFileNameWithoutExtension(path);
            try
            {
                var file = File.ReadAllBytes(path);
                if (ProtectedFile.IsOne(file))
                {
                    file = ProtectedFile.Read(file).OpenWithout()!;
                }
                foreach (var folder in (string[])[source + "-here", source + "-edited"])
                {
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    var book = read(file, Hu);
                    var time = clock.ElapsedMilliseconds;
                    var kind = XlsxWriter.HasMacros(book) ? XlsxKind.MacroWorkbook : XlsxKind.Workbook;
                    if (folder == source + "-edited")
                    {
                        var ed = new Editor(book);
                        book.Calculator.RecalculateAll();
                        foreach (var s in book.Sheets.Where(s => s.IsWorksheet && ed.Refusal(s, Area.Of(Free.Row, Free.Col)) is null))
                        {
                            ed.SetInput(s, Free.Row, Free.Col, "1");
                        }
                    }
                    else
                    {
                        output.WriteLine($"{name}: {time} ms, lost {string.Join(", ", book.Lost)} ({book.LostFormulas}); notices {string.Join(", ", book.Notices)}");
                    }
                    var saved = XlsxWriter.Write(book, kind);
                    XlsxWriter.Verify(book, saved);
                    if (time > 300)
                    {
                        clock.Restart();
                        XlsxReader.Read(saved, Hu);
                        output.WriteLine($"  the same as xlsx: {clock.ElapsedMilliseconds} ms");
                    }
                    ExcelFiles.Put(folder, name + (kind == XlsxKind.MacroWorkbook ? ".xlsm" : ".xlsx"), saved);
                    PreservationTests.AssertValid(saved, untouched: ["/xl/charts/", "/xl/drawings/"]);
                }
            }
            catch (Exception e)
            {
                failed.Add($"{name}: {e}");
            }
        }
        Assert.True(failed.Count == 0, string.Join("\n", failed));
    }

    /// <summary>Every kind of shape and many looks, made here: Excel is to draw them as this program does ("shapes").</summary>
    [ExcelFact]
    public void ShapesMadeHere()
    {
        var book = Workbook.Create(Hu, "Fajták");
        var ed = new Editor(book);
        var looks = ed.AddSheet(1, "Kinézet");
        var n = 0;
        DrawingPlace Next()
        {
            const int wide = 609_600, high = 190_500;
            int row = 1 + (n / 4 * 5), col = n % 4 * 2;
            n++;
            return new(new CellPos(row, col), (60_000, 0), new CellPos(row + 3, col + 1), (500_000, 100_000), ((col * wide) + 60_000, row * high), (wide + 440_000, (3 * high) + 100_000));
        }
        foreach (var kind in ShapeGeometry.Names.Where(ShapeKinds.CanMake))
        {
            ed.AddShape(book.Sheets[0], kind, Next(), ShapeKinds.IsLine(kind) ? "" : "Szöveg", new ShapeDress { TextSize = 9 });
        }
        n = 0;
        foreach (var look in new ShapeDress[]
        {
            new(), new() { Fill = 0xFFC000 }, new() { Fill = -1, TextColor = 0 }, new() { Line = -1 }, new() { Line = 0xC00000, Width = 4.5 }, new() { Dash = "dash", Width = 2.25 }, new() { Dash = "sysDot", Width = 3 }, new() { Clear = 0.5 }, new() { Bold = true, TextSize = 16 }, new() { Italic = true, Font = "Times New Roman" },
            new() { TextColor = 0xFFFF00 }, new() { Side = TextSide.Left }, new() { Side = TextSide.Right, Anchor = VAlign.Top }, new() { Anchor = VAlign.Bottom },
        })
        {
            foreach (var kind in new[] { "roundRect", "rightArrow" })
            {
                ed.AddShape(looks, kind, Next(), "Szia, nagyi!", look);
            }
        }
        foreach (var (x, y, turn) in new[] { (false, false, 0), (true, false, 0), (false, true, 0), (true, true, 0), (false, false, 30), (true, false, 30), (false, true, 90), (false, false, 200) })
        {
            var place = Next();
            var index = ed.AddShape(looks, "wedgeRoundRectCallout", place, "Fordul", null, x, y);
            if (turn != 0)
            {
                ed.TurnDrawing(looks, Drawing.Of(looks)[index], turn, x, y, place);
            }
        }
        foreach (var kind in new[] { "straightConnector1", "bentConnector3", "curvedConnector3" })
        {
            foreach (var head in new[] { "triangle", "arrow", "stealth", "diamond", "oval" })
            {
                ed.AddShape(looks, kind, Next(), "", new ShapeDress { End = head, Width = 2.25, Line = 0x2060A0 }, false, n % 2 == 0);
            }
        }
        ExcelFiles.Put("shapes", "made-here.xlsx", XlsxWriter.Write(book));
    }

    [ExcelFact]
    public void OpenAndSaveWhatExcelMade()
    {
        var failed = new List<string>();
        foreach (var path in Directory.GetFiles(Path.Combine(ExcelFiles.Folder!, "made"), "*.xls?").Order(StringComparer.Ordinal))
        {
            Try("same", path, _ => { });
            // Every cell is written anew, with the results worked out here.
            Try("edited", path, ed =>
            {
                ed.Book.Calculator.RecalculateAll();
                foreach (var s in ed.Book.Sheets.Where(s => s.IsWorksheet && ed.Refusal(s, Area.Of(Free.Row, Free.Col)) is null))
                {
                    ed.SetInput(s, Free.Row, Free.Col, "1");
                }
            });
            // Everything is pushed down and to the right, and back again.
            Try("moved", path, ed =>
            {
                foreach (var s in ed.Book.Sheets.Where(s => s.IsWorksheet).ToList())
                {
                    foreach (var act in (Action[])[() => ed.InsertRows(s, 0, 2), () => ed.InsertCols(s, 0, 1), () => ed.DeleteRows(s, 0, 2), () => ed.DeleteCols(s, 0, 1)])
                    {
                        try
                        {
                            act();
                        }
                        catch (EditRefusedException e)
                        {
                            output.WriteLine($"{Path.GetFileName(path)}, {s.Name}: refused, {e.Message}");
                        }
                    }
                }
            });
        }
        Assert.True(failed.Count == 0, string.Join("\n", failed));

        void Try(string folder, string path, Action<Editor> edit)
        {
            var name = Path.GetFileName(path);
            try
            {
                var book = XlsxReader.Read(File.ReadAllBytes(path), Hu);
                output.WriteLine($"{folder} {name}: notices {string.Join(", ", book.Notices)}");
                edit(new Editor(book));
                var saved = XlsxWriter.Write(book, XlsxWriter.KindOf(path));
                XlsxWriter.Verify(book, saved);
                ExcelFiles.Put(folder, name, saved);
            }
            catch (Exception e)
            {
                failed.Add($"{folder} {name}: {e}");
            }
        }
    }
}
