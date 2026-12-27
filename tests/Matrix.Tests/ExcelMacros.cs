// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Matrix.Sheets.Vba;
using Matrix.Sheets.Vba.Run;
using Xunit;
using Module = Matrix.Tests.VbaSample.Module;

namespace Matrix.Tests;

/// <summary>
/// The same macros here and in Excel. Every one begins with "Main" and tells what comes out with "Say", which writes one line after the other
/// on the sheet "Naplo". Excel is not started by the tests: with MATRIX_EXCEL_MACROS the macros of a folder are run here, for a tool that compares.
/// </summary>
internal static class ExcelMacros
{
    /// <summary>Runs a module; further ones follow after lines like "'#class Name".</summary>
    public static IReadOnlyList<string> Run(string text, MacroLimits? limits = null, Func<DateTime>? now = null)
    {
        var pieces = Regex.Split(text.Replace("\r", "", StringComparison.Ordinal), "(?m)^'#(class|module) (\\w+)\\n");
        var more = new List<Module>();
        for (var i = 1; i + 2 < pieces.Length; i += 3)
        {
            more.Add(new Module(pieces[i + 1], pieces[i] == "class" ? VbaModuleKind.Class : VbaModuleKind.Standard, pieces[i + 2]));
        }
        var c = new Calc("hu-HU");
        c.Book.Now = now ?? c.Book.Now;
        c.Ed.RenameSheet(c.S, "Munka1");
        var log = c.Ed.AddSheet(1);
        c.Ed.RenameSheet(log, "Naplo");
        c.Ed.SetStyle(log, [new Area(0, 0, A1.MaxRows - 1, 0)], new Matrix.Sheets.Model.StyleChange { Format = "@" });
        var program = VbaTry.Read(c, VbaTry.Project(pieces[0], [.. more]), "Main");
        if (!program.CanRun)
        {
            return ["REFUSED " + string.Join("; ", program.Problems.Take(5).Select(VbaTry.Said))];
        }
        try
        {
            new VbaRunner(c.Ed, program, c.S, [Calc.Range("A1")], null, limits).RunAll(_ => throw new InvalidOperationException("It asks something."));
        }
        catch (VbaStoppedException e)
        {
            return ["STOPPED " + VbaTry.Said(e.Problem)];
        }
        var said = new List<string>();
        for (var row = 0; c.Book.FindSheet("Naplo")!.ValueAt(row, 0) is { } v && Calc.Text(v) is { Length: > 0 } s; row++)
        {
            said.Add(s);
        }
        return said;
    }
}

public class ExcelMacroTests
{
    /// <summary>
    /// Tens of thousands of expressions and some macros for the rest, with what Excel said to each of them. Where this program says something else on
    /// purpose, that is written down as well: a line that changes has to be looked at.
    /// </summary>
    [Fact]
    public void MacrosSayWhatTheySayInExcel()
    {
        using var stream = typeof(ExcelMacroTests).Assembly.GetManifestResourceStream("macros-by-excel.zip")!;
        using var zip = new ZipArchive(stream);
        string Read(string name)
        {
            using var reader = new StreamReader(zip.GetEntry(name)!.Open());
            return reader.ReadToEnd();
        }
        var differs = Read("differs.txt").Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split('\t')).ToDictionary(p => p[0] + " " + p[1], p => p[2]);
        var all = zip.Entries.Where(e => e.Name.EndsWith(".bas", StringComparison.Ordinal)).Select(e => e.Name[..^4]).Select(name => (Name: name, Text: Read(name + ".bas"), Excel: Read(name + ".txt").TrimEnd('\n').Split('\n'))).ToList();
        Assert.True(all.Count > 150, all.Count.ToString(CultureInfo.InvariantCulture));
        var wrong = new System.Collections.Concurrent.ConcurrentBag<string>();
        Parallel.ForEach(all, new ParallelOptions { MaxDegreeOfParallelism = 4 }, m =>
        {
            var said = ExcelMacros.Run(m.Text);
            for (var i = 0; i < Math.Max(said.Count, m.Excel.Length); i++)
            {
                var (own, expected) = (i < said.Count ? said[i] : "", differs.GetValueOrDefault($"{m.Name} {i + 1}", i < m.Excel.Length ? m.Excel[i] : ""));
                if (own != expected)
                {
                    wrong.Add($"{m.Name} {i + 1}: {own}, expected {expected}");
                }
            }
        });
        Assert.True(wrong.IsEmpty, wrong.Count + "\n" + string.Join("\n", wrong.Order(StringComparer.Ordinal).Take(40)));
    }

    [Fact]
    public void MacrosOfAFolder()
    {
        if (Environment.GetEnvironmentVariable("MATRIX_EXCEL_MACROS") is not { Length: > 0 } folder)
        {
            return;
        }
        var to = Directory.CreateDirectory(Path.Combine(folder, "ours")).FullName;
        Parallel.ForEach(Directory.GetFiles(Path.Combine(folder, "macros"), "*.bas"), new ParallelOptions { MaxDegreeOfParallelism = 8 }, f =>
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("hu-HU");
            IReadOnlyList<string> said;
            try
            {
                said = ExcelMacros.Run(File.ReadAllText(f), now: Path.GetFileName(f).Contains("-now-", StringComparison.Ordinal) ? () => DateTime.Now : null);
            }
            catch (Exception e)
            {
                said = ["BROKEN " + e.ToString().ReplaceLineEndings(" | ")];
            }
            File.WriteAllLines(Path.Combine(to, Path.GetFileNameWithoutExtension(f) + ".txt"), said, new UTF8Encoding(false));
        });
    }
}
