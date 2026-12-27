// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.IO.Compression;
using System.Text;
using Matrix.Sheets.Files.Foreign;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;
using Xunit;

namespace Matrix.Tests;

/// <summary>
/// Workbooks Excel 2024 has saved as OpenDocument, as XML and as web archives, with what it sees in them itself when it opens them again
/// (Samples/foreign-by-excel.zip). The files made by hand, which are in it as well, are for <see cref="ForeignTests"/>.
/// </summary>
public class ForeignExcelTests
{
    private static readonly CultureInfo Hu = CultureInfo.GetCultureInfo("hu-HU");

    internal static Dictionary<string, byte[]> Files()
    {
        using var zip = new ZipArchive(typeof(ForeignExcelTests).Assembly.GetManifestResourceStream("foreign-by-excel.zip")!);
        return zip.Entries.ToDictionary(e => e.FullName, e =>
        {
            using var ms = new MemoryStream();
            using var s = e.Open();
            s.CopyTo(ms);
            return ms.ToArray();
        });
    }

    /// <summary>Where the two differ on purpose: a sheet, a place, and what stands here.</summary>
    private static readonly Dictionary<string, string> Other = new()
    {
        // Excel loses the names of LET and LAMBDA in its own XML, and keeps only the results.
        ["cells.xml|More formulas|21|3"] = "LET(x,5,x*x)", ["cells.xml|More formulas|36|3"] = "LAMBDA(x,x+1)(4)", ["cells.xml|More formulas|46|3"] = "MAP({1;2},LAMBDA(v,v*10))",
        // It names the newer functions; both are the same.
        ["cells.ods|More_formulas|17|1"] = "STDEV({1,2,3,4})", ["cells.ods|More_formulas|18|1"] = "PERCENTILE({1,2,3,4,5},0.3)", ["cells.ods|More_formulas|28|1"] = "RANK(3,Cells!B1:C1)", ["cells.ods|More_formulas|30|1"] = "NORMDIST(1,0,1,TRUE)",
    };

    [Theory]
    [InlineData("cells.ods", 60, 40)]
    [InlineData("cells.xml", 60, 40)]
    [InlineData("cells.mht", 60, 0)]
    [InlineData("lists.ods", 600, 170)]
    [InlineData("lists.xml", 600, 120)]
    [InlineData("lists.mht", 600, 0)]
    [InlineData("pivot.ods", 250, 40)]
    [InlineData("pivot.xml", 250, 40)]
    [InlineData("pivot.mht", 250, 0)]
    public void SeesWhatExcelSees(string name, int least, int leastFormulas)
    {
        var files = Files();
        var book = ForeignFile.Open(files[name], Hu, "x").Book;
        var wrong = new List<string>();
        int cells = 0, formulas = 0;
        foreach (var line in Encoding.UTF8.GetString(files[name + ".txt"]).Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            // The sheet, the place, the value, and the formula; a text may have a stroke in it.
            var parts = line.Split('|');
            var (sheet, row, col) = (book.FindSheet(parts[0]), int.Parse(parts[1], CultureInfo.InvariantCulture) - 1, int.Parse(parts[2], CultureInfo.InvariantCulture) - 1);
            var rest = string.Join('|', parts[3..]);
            var cut = rest.LastIndexOf('|');
            var (value, formula) = (rest[..cut], rest[(cut + 1)..].TrimStart('='));
            if (sheet is null)
            {
                wrong.Add("no sheet " + parts[0]);
                break;
            }
            cells++;
            var v = sheet.ValueAt(row, col);
            var isSame = value[0] switch
            {
                'n' => v.IsNumber && Math.Abs(v.Number - double.Parse(value[2..], CultureInfo.InvariantCulture)) <= Math.Abs(v.Number) * 1e-9,
                'b' => v.Kind == ValueKind.Bool && v.Bool == (value == "b:True"),
                // The names of tables are not in the file: Excel makes an error of the formula, here the last result stays.
                'e' => v.IsError || name == "lists.xml" && v.IsNumber,
                _ => v.IsText && v.Text == value[2..].Replace("\\r", "").Replace("\\n", "\n"),
            };
            if (!isSame)
            {
                wrong.Add($"{parts[0]}!{A1.Cell(row, col)}: Excel {value}, here {v}");
            }
            var tree = sheet.Cells.Get(row, col)?.Formula?.Tree;
            var here = tree is null ? "" : Printer.Print(tree, FormulaSyntax.English, row, col);
            formulas += here.Length > 0 ? 1 : 0;
            var expected = Other.GetValueOrDefault($"{name}|{parts[0]}|{row + 1}|{col + 1}", formula);
            // Where Excel shows the formula of an array in all of its cells, it stands in the first one here.
            if (here != expected && !(here.Length == 0 && name[..5] == "cells" && (col is 2 or 4 && row > 0 || col == 5)) && !(name == "lists.xml" && here.Length == 0 && value[0] == 'e'))
            {
                wrong.Add($"{parts[0]}!{A1.Cell(row, col)}: Excel ={formula}, here ={here}");
            }
        }
        Assert.True(wrong.Count == 0, string.Join("\n", wrong.Take(30)));
        Assert.True(cells >= least && formulas >= leastFormulas, $"{cells} cells, {formulas} formulas");
    }
}
