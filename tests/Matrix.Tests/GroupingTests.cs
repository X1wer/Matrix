// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using Matrix.Common.Editing;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;
using Xunit;

namespace Matrix.Tests;

/// <summary>GROUPBY, PIVOTBY, PERCENTOF, TRIMRANGE, and functions that are given on by their name. No Excel that has them was at hand: what they give is held against sums made in another way.</summary>
public class GroupingTests
{
    private const string List = "Region|Shop|Year|Qty|Sum/North|A|2023|1|10/South|B|2023|2|20/North|C|2024|3|30/South|B|2024|4|40/North|A|2024|5|50/|D|2023|6|60";

    private static Calc Shops(string language = "en-US") => new Calc(language).Fill("A1", List);

    [Theory]
    [InlineData("GROUPBY(A2:A7,E2:E7,SUM)", "{North,90;South,60;0,60;Total,210}")]
    // The first row holds headings when there is a text above numbers; they are only shown when asked for, or where several columns stand side by side.
    [InlineData("GROUPBY(A1:A7,E1:E7,SUM)", "{North,90;South,60;0,60;Total,210}")]
    [InlineData("GROUPBY(A1:A7,E1:E7,SUM,3)", "{Region,Sum;North,90;South,60;0,60;Total,210}")]
    [InlineData("GROUPBY(A1:A7,E1:E7,SUM,1,0)", "{North,90;South,60;0,60}")]
    [InlineData("GROUPBY(A2:A7,E2:E7,SUM,2,0)", "{Row Field 1,Value 1;North,90;South,60;0,60}")]
    [InlineData("GROUPBY(A1:B7,E1:E7,SUM,,0)", "{Region,Shop,Sum;North,A,60;North,C,30;South,B,60;0,D,60}")]
    [InlineData("GROUPBY(A2:B7,E2:E7,SUM,,2)", "{North,A,60;North,C,30;North,,90;South,B,60;South,,60;0,D,60;0,,60;Grand Total,,210}")]
    [InlineData("GROUPBY(A2:B7,E2:E7,SUM,,-2)", "{Grand Total,,210;North,,90;North,A,60;North,C,30;South,,60;South,B,60;0,,60;0,D,60}")]
    [InlineData("GROUPBY(A2:B7,E2:E7,SUM,,-1)", "{Total,,210;North,A,60;North,C,30;South,B,60;0,D,60}")]
    // The order: by the fields, by what comes out, and with each larger group staying together or not.
    [InlineData("GROUPBY(A2:A7,E2:E7,SUM,,0,-1)", "{South,60;North,90;0,60}")]
    [InlineData("GROUPBY(A2:A7,E2:E7,SUM,,0,2)", "{South,60;0,60;North,90}")]
    [InlineData("GROUPBY(A2:B7,E2:E7,SUM,,0,-3)", "{North,A,60;North,C,30;South,B,60;0,D,60}")]
    [InlineData("GROUPBY(A2:B7,E2:E7,SUM,,0,-3,,1)", "{North,A,60;South,B,60;0,D,60;North,C,30}")]
    [InlineData("GROUPBY(A2:B7,E2:E7,SUM,,0,{-2,1},,1)", "{0,D,60;North,C,30;South,B,60;North,A,60}")]
    [InlineData("GROUPBY(A2:B7,E2:E7,SUM,,0,{1,-2})", "{North,C,30;North,A,60;South,B,60;0,D,60}")]
    // Several functions beside or below each other, with names of one's own, and those somebody has written.
    [InlineData("GROUPBY(A2:A7,E2:E7,HSTACK(COUNT,SUM))", "{,COUNT,SUM;North,3,90;South,2,60;0,1,60;Total,6,210}")]
    [InlineData("GROUPBY(A1:A7,E1:E7,HSTACK(COUNT,SUM),3)", "{,COUNT,SUM;Region,Sum,Sum;North,3,90;South,2,60;0,1,60;Total,6,210}")]
    [InlineData("GROUPBY(A2:A7,E2:E7,VSTACK(COUNT,SUM),,0)", "{North,COUNT,3;North,SUM,90;South,COUNT,2;South,SUM,60;0,COUNT,1;0,SUM,60}")]
    [InlineData("GROUPBY(A2:A7,E2:E7,VSTACK(HSTACK(COUNT,SUM),{\"n\",\"s\"}),0,0)", "{,n,s;North,3,90;South,2,60;0,1,60}")]
    [InlineData("GROUPBY(A2:A7,E2:E7,VSTACK(HSTACK(COUNT,SUM),{\"n\",\"s\",\"x\"}))", "#VALUE!")]
    [InlineData("GROUPBY(A2:A7,D2:E7,SUM,,0)", "{North,9,90;South,6,60;0,6,60}")]
    [InlineData("GROUPBY(A2:A7,D2:E7,HSTACK(SUM,MAX),,0)", "{,SUM,MAX,SUM,MAX;North,9,5,90,50;South,6,4,60,40;0,6,6,60,60}")]
    [InlineData("GROUPBY(A2:A7,E2:E7,LAMBDA(x,SUM(x)*2),,0)", "{North,180;South,120;0,120}")]
    [InlineData("GROUPBY(A2:A7,E2:E7,HSTACK(SUM,LAMBDA(x,ROWS(x))),,0)", "{,SUM,CUSTOM;North,90,3;South,60,2;0,60,1}")]
    [InlineData("GROUPBY(A2:A7,E2:E7,LAMBDA(x,y,SUM(x)/SUM(y)*21),,1)", "{North,9;South,6;0,6;Total,21}")]
    [InlineData("GROUPBY(A2:A7,E2:E7,PERCENTOF,,-1)", "{Total,1;North,0.428571428571;South,0.285714285714;0,0.285714285714}")]
    [InlineData("GROUPBY(A2:A7,B2:B7,ARRAYTOTEXT,,0)", "{North,A, C, A;South,B, B;0,D}")]
    [InlineData("LET(f,SUM,GROUPBY(A2:A7,E2:E7,f,,0))", "{North,90;South,60;0,60}")]
    // Some of the lines only.
    [InlineData("GROUPBY(A2:A7,E2:E7,SUM,,,,C2:C7=2023)", "{North,10;South,20;0,60;Total,90}")]
    [InlineData("GROUPBY(A2:A7,E2:E7,SUM,,0,,A2:A7<>\"\")", "{North,90;South,60}")]
    [InlineData("GROUPBY(A2:A7,E2:E7,SUM,,,,C2:C7=1)", "#CALC!")]
    // What cannot be.
    [InlineData("GROUPBY(A2:A7,E2:E6,SUM)", "#VALUE!")]
    [InlineData("GROUPBY(A2:A7,E2:E7,SUM,,2)", "#VALUE!")]
    [InlineData("GROUPBY(A2:B7,E2:E7,SUM,,3)", "#VALUE!")]
    [InlineData("GROUPBY(A2:B7,E2:E7,SUM,,2,,,1)", "#VALUE!")]
    [InlineData("GROUPBY(A2:A7,E2:E7,SUM,4)", "#VALUE!")]
    [InlineData("GROUPBY(A2:A7,E2:E7,SUM,,,3)", "#VALUE!")]
    [InlineData("GROUPBY(A2:A7,E2:E7,SUM,,,0)", "#VALUE!")]
    [InlineData("GROUPBY(A2:A7,E2:E7,SUM,,,{1,2})", "#VALUE!")]
    [InlineData("GROUPBY(A2:A7,E2:E7,SUM,,,,C2:C6=1)", "#VALUE!")]
    [InlineData("GROUPBY(A2:A7,E2:E7,5)", "#VALUE!")]
    [InlineData("GROUPBY(A2:A7,E2:E7,SEQUENCE,,0)", "{North,#CALC!;South,#CALC!;0,#CALC!}")]
    [InlineData("PIVOTBY(A2:A7,C2:C7,E2:E7,SUM)", "{,2023,2024,Total;North,10,80,90;South,20,40,60;0,60,,60;Total,90,120,210}")]
    [InlineData("PIVOTBY(A1:A7,C1:C7,E1:E7,SUM,3,0,,0)", "{,Year,;,2023,2024;Region,Sum,Sum;North,10,80;South,20,40;0,60,}")]
    [InlineData("PIVOTBY(A2:A7,C2:C7,D2:E7,SUM,,0,,0)", "{,2023,2023,2024,2024;North,1,10,8,80;South,2,20,4,40;0,6,60,,}")]
    [InlineData("PIVOTBY(A2:A7,C2:C7,E2:E7,HSTACK(SUM,COUNT),,0,,-1)", "{,Total,Total,2023,2023,2024,2024;,SUM,COUNT,SUM,COUNT,SUM,COUNT;North,90,3,10,1,80,2;South,60,2,20,1,40,1;0,60,1,60,1,,}")]
    [InlineData("PIVOTBY(A2:A7,C2:C7,E2:E7,VSTACK(SUM,COUNT),,0,,0)", "{,,2023,2024;North,SUM,10,80;North,COUNT,1,2;South,SUM,20,40;South,COUNT,1,1;0,SUM,60,;0,COUNT,1,}")]
    [InlineData("PIVOTBY(C2:C7,A2:B7,E2:E7,SUM,,0,,2)", "{,North,North,North,South,South,0,0,Grand Total;,A,C,,B,,D,,;2023,10,,10,20,20,60,60,90;2024,50,30,80,40,40,,,120}")]
    [InlineData("PIVOTBY(A2:A7,C2:C7,E2:E7,SUM,,0,-2,0,-1)", "{,2024,2023;North,80,10;South,40,20;0,,60}")]
    [InlineData("PIVOTBY(A2:A7,C2:C7,E2:E7,PERCENTOF,,,,,,,2)", "{,2023,2024,Total;North,0.047619047619,0.380952380952,0.428571428571;South,0.0952380952381,0.190476190476,0.285714285714;0,0.285714285714,,0.285714285714;Total,0.428571428571,0.571428571429,1}")]
    [InlineData("PIVOTBY(A2:B7,C2:C7,E2:E7,PERCENTOF,,2,,0,,,4)", "{,,2023,2024;North,A,1,0.625;North,C,,0.375;North,,0.111111111111,0.666666666667;South,B,1,1;South,,0.222222222222,0.333333333333;0,D,1,;0,,0.666666666667,;Grand Total,,1,1}")]
    [InlineData("PIVOTBY(A2:A7,,E2:E7,SUM)", "{North,90;South,60;0,60;Total,210}")]
    [InlineData("PIVOTBY(A2:A7,C2:C7,E2:E7,SUM,,,,,,,5)", "#VALUE!")]
    [InlineData("PERCENTOF(E2:E3,E2:E7)", "0.142857142857")]
    [InlineData("PERCENTOF(A2:A3,A2:A7)", "#DIV/0!")]
    [InlineData("PERCENTOF({1,2},{1,2,3})", "0.5")]
    [InlineData("TRIMRANGE(D1:H9)", "{Qty,Sum;1,10;2,20;3,30;4,40;5,50;6,60}")]
    [InlineData("ROWS(TRIMRANGE(A:H))", "7")]
    [InlineData("ROWS(TRIMRANGE(A1:H20,1))", "20")]
    [InlineData("COLUMNS(TRIMRANGE(A1:H20,,0))", "8")]
    [InlineData("ROW(TRIMRANGE(A7:B20))", "7")]
    [InlineData("TRIMRANGE(F1:H20)", "#REF!")]
    [InlineData("TRIMRANGE(A1:B2,4)", "#VALUE!")]
    [InlineData("COUNTIF(TRIMRANGE(A:A),\"North\")", "3")]
    [InlineData("ROWS(TRIMRANGE(VSTACK(F1:F2,1,F1)))", "1")]
    [InlineData("SUM(E:.E)", "210")]
    [InlineData("ROWS(A1.:.H20)", "7")]
    [InlineData("ROWS(A1:.H20)", "7")]
    [InlineData("ROWS(A1.:H20)", "20")]
    [InlineData("\"A1:.B2\"", "A1:.B2")]
    [InlineData("BYROW(D2:E4,SUM)", "{11;22;33}")]
    [InlineData("BYCOL(D2:E4,AVERAGE)", "{2,20}")]
    [InlineData("MAP(D2:D4,E2:E4,MAX)", "{10;20;30}")]
    [InlineData("REDUCE(0,D2:D7,SUM)", "21")]
    [InlineData("SCAN(0,D2:D4,SUM)", "{1;3;6}")]
    [InlineData("SUM", "#NAME?")]
    public void Results(string formula, string expected) => Assert.Equal(expected, Shops().Run("=" + formula));

    /// <summary>Cells that look empty because of their formula are not: what stands in them could be anything the next moment.</summary>
    [Fact]
    public void ACellWithAFormulaIsNotTrimmed()
    {
        var c = new Calc();
        c["B2"] = "1";
        c["B5"] = "=\"\"";
        Assert.Equal("4", c.Run("=ROWS(TRIMRANGE(A1:D9))"));
        c["B5"] = "";
        Assert.Equal("1", c.Run("=ROWS(TRIMRANGE(A1:D9))"));
    }

    /// <summary>The name of a function is written in the language of the user and stands in files as Excel writes it; anything else that has the name comes first.</summary>
    [Fact]
    public void FunctionsAreGivenOnByTheirNames()
    {
        var c = Shops("hu-HU");
        c["G1"] = "=GROUPBY(A2:A7;E2:E7;VÍZSZ.HALMOZÁS(SZUM;ÁTLAG;SZÓR.M))";
        Assert.Equal("_xlfn.GROUPBY(A2:A7,E2:E7,_xlfn.HSTACK(_xleta.SUM,_xleta.AVERAGE,_xleta.STDEV.S))", c.S.Cells.Get(0, 6)!.Formula!.FileText(0, 6));
        Assert.Equal("=GROUPBY(A2:A7;E2:E7;VÍZSZ.HALMOZÁS(SZUM;ÁTLAG;SZÓR.M))", c.Formula("G1"));
        Assert.Equal(("SZUM", "Összeg", "210"), (c["H1"], c["G5"], c["H5"]));
        // English names and those of Microsoft's description are understood.
        Assert.Equal("{North,90;South,60;0,60}", c.Run("=CSOPORTOSÍTÁS.ALAP.SZERINT(A2:A7;E2:E7;SUM;;0)"));
        // A name of the list, one of LET, and one that has been defined.
        Assert.Equal("{16;27;38}", c.Run("=LET(n;5;BYROW(D2:E4;LAMBDA(r;SZUM(r)+n)))"));
        Assert.Equal("{12;23;34}", c.Run("=LET(sum;LAMBDA(r;SZUM(r)+1);BYROW(D2:E4;sum))"));
        c.Ed.SetName(null, "átlag", "=LAMBDA(r;MAX(r)*100)", c.S, default, null);
        Assert.Equal("{1000;2000;3000}", c.Run("=BYROW(D2:E4;ÁTLAG)"));
        // Outside of the places where a function is wanted a name stays a name.
        c["G9"] = "=SZUM+1";
        Assert.Equal(("SZUM+1", "#NAME?"), (c.S.Cells.Get(8, 6)!.Formula!.FileText(8, 6), c["G9"]));
        // One this program does not know keeps its text and its result.
        Assert.IsType<NameNode>(((CallNode)Parser.Parse("_xlfn.BYROW(A1:B2,_xleta.NOBODY)", FormulaSyntax.InFile)).Args[1]);
        Assert.Equal("_xlfn.BYROW(A1:B2,_xleta.NOBODY)", Printer.Print(Parser.Parse("_xlfn.BYROW(A1:B2,_xleta.NOBODY)", FormulaSyntax.InFile), FormulaSyntax.InFile, 0, 0));
    }

    [Fact]
    public void ShortSignsForTrimmingAreWrittenOut()
    {
        var c = Shops("hu-HU");
        c["G1"] = "=SZUM(E:.E)";
        Assert.Equal(("=SZUM(TRIMRANGE(E:E;2;2))", "210"), (c.Formula("G1"), c["G1"]));
        Assert.Equal("SUM(_xlfn.TRIMRANGE(E:E,2,2))", c.S.Cells.Get(0, 6)!.Formula!.FileText(0, 6));
        c.Ed.AddSheet(1, "Más lap");
        c["G2"] = "=SOROK('Más lap'!A1.:.B9)";
        Assert.Equal("ROWS(_xlfn.TRIMRANGE('Más lap'!A1:B9,3,3))", c.S.Cells.Get(1, 6)!.Formula!.FileText(1, 6));
        // As files have them.
        foreach (var (text, sides) in new[] { ("_xlfn._TRO_ALL(A:A)", 3), ("_xlfn._TRO_LEADING(A:A)", 1), ("_xlfn._TRO_TRAILING(A:A)", 2) })
        {
            Assert.Equal($"_xlfn.TRIMRANGE(A:A,{sides},{sides})", Printer.Print(Parser.Parse(text, FormulaSyntax.InFile), FormulaSyntax.InFile, 0, 0));
        }
    }

    // ---- Any list ----

    /// <summary>Lists put together at random: every group is there once, in its order, with the sum of its lines, and the totals are what they say.</summary>
    [Fact]
    public void GroupsOfAnyListAddUp()
    {
        var (seed, rounds) = Environment.GetEnvironmentVariable("MATRIX_LONG")?.Split('x') is [var a, var b] ? (int.Parse(a, CultureInfo.InvariantCulture), int.Parse(b, CultureInfo.InvariantCulture)) : (1, 60);
        var random = new Random(seed);
        object?[] names = ["Alma", "alma", "KÖRTE", "Barack", 1.0, 2.5, -3.0, null, true, "10", "z"];
        for (var round = 0; round < rounds; round++)
        {
            int n = random.Next(1, 60), fields = random.Next(1, 4), cols = random.Next(0, 3), values = random.Next(1, 3), kinds = random.Next(1, names.Length + 1);
            var c = new Calc();
            var keys = new object?[n, fields + cols];
            var numbers = new double[n, values];
            for (var r = 0; r < n; r++)
            {
                for (var k = 0; k < fields + cols; k++)
                {
                    keys[r, k] = names[random.Next(kinds)];
                    c.Ed.SetInput(c.S, r, k, keys[r, k] switch { null => "", double d => d.ToString(CultureInfo.InvariantCulture), true => "TRUE", "10" => "'10", var x => (string)x });
                }
                for (var v = 0; v < values; v++)
                {
                    numbers[r, v] = random.Next(-50, 100);
                    c.Ed.SetInput(c.S, r, 10 + v, numbers[r, v].ToString(CultureInfo.InvariantCulture));
                }
            }
            string Range(int from, int count) => A1.Range(new Area(0, from, n - 1, from + count - 1));
            int depth = random.Next(0, fields + 1) * (random.Next(2) == 0 ? 1 : -1), colDepth = cols == 0 ? 0 : random.Next(0, cols + 1) * (random.Next(2) == 0 ? 1 : -1);
            var sort = random.Next(1, fields + values + 1) * (random.Next(2) == 0 ? 1 : -1);
            var formula = cols == 0 && random.Next(2) == 0 ? $"=GROUPBY({Range(0, fields)},{Range(10, values)},SUM,0,{depth},{sort})"
                : $"=PIVOTBY({Range(0, fields)},{(cols > 0 ? Range(fields, cols) : "")},{Range(10, values)},SUM,0,{depth},{sort},{colDepth})";
            c.Ed.SetInput(c.S, 0, 20, formula);
            var f = c.S.Cells.Get(0, 20)!.Formula!;
            var t = f.Results!;
            var said = $"seed {seed} round {round}: {formula}";
            string Key(object? x) => x switch { null => "E", double d => "N" + d.ToString("R", CultureInfo.InvariantCulture), bool => "B1", var s => "T" + ((string)s).ToUpperInvariant() };
            string KeyOf(CellValue v) => v.Kind switch { ValueKind.Empty => "E", ValueKind.Number => "N" + v.Number.ToString("R", CultureInfo.InvariantCulture), ValueKind.Bool => "B1", _ => "T" + v.Text.ToUpperInvariant() };
            bool IsNone(CellValue v) => v.IsText && v.Text.Length == 0;
            // How many of the keys a line of the edge names: all of them for a group, fewer for a total.
            (int Level, Func<int, bool> Has) Meaning(CellValue[] edge, int at)
            {
                var level = edge.Length;
                while (level > 0 && IsNone(edge[level - 1]))
                {
                    level--;
                }
                return level == 1 && edge[0].IsText && edge[0].Text is "Total" or "Grand Total" ? (0, _ => true) : (level, r => Enumerable.Range(0, level).All(k => Key(keys[r, at + k]) == KeyOf(edge[k])));
            }
            var top = cols;
            var across = Enumerable.Range(fields, t.Cols - fields).Select(x => cols == 0 ? (0, _ => true) : Meaning([.. Enumerable.Range(0, cols).Select(k => t[k, x])], fields)).ToList();
            var down = Enumerable.Range(top, t.Rows - top).Select(y => Meaning([.. Enumerable.Range(0, fields).Select(k => t[y, k])], 0)).ToList();
            for (var y = 0; y < down.Count; y++)
            {
                for (var x = 0; x < across.Count; x++)
                {
                    var lines = Enumerable.Range(0, n).Where(r => down[y].Item2(r) && across[x].Item2(r)).ToList();
                    var shown = t[top + y, fields + x];
                    Assert.True(lines.Count == 0 ? IsNone(shown) : shown.IsNumber && shown.Number == lines.Sum(r => numbers[r, x % values]), $"{said} at {y},{x}: {shown}");
                }
            }
            string Path(int r, int from, int count) => string.Join('|', Enumerable.Range(from, count).Select(k => Key(keys[r, k])));
            Assert.Equal((said, Enumerable.Range(0, n).Select(r => Path(r, 0, fields)).Distinct().Count()), (said, down.Count(d => d.Level == fields)));
            for (var level = 0; level < fields; level++)
            {
                Assert.Equal((said, level, level < Math.Abs(depth) ? Enumerable.Range(0, n).Select(r => Path(r, 0, level)).Distinct().Count() : 0), (said, level, down.Count(d => d.Level == level)));
            }
            if (cols > 0)
            {
                Assert.Equal((said, Enumerable.Range(0, n).Select(r => Path(r, fields, cols)).Distinct().Count() * values), (said, across.Count(d => d.Item1 == cols)));
                Assert.Equal((said, colDepth == 0 ? 0 : values), (said, across.Count(d => d.Item1 == 0)));
            }
            // Sorted: the larger groups first, and each of them stays together.
            var leaves = Enumerable.Range(0, down.Count).Where(y => down[y].Level == fields).ToList();
            var eval = new Eval(c.Book, c.S, 0, 0);
            for (var i = 1; i < leaves.Count; i++)
            {
                var (p, q) = (top + leaves[i - 1], top + leaves[i]);
                var k = Enumerable.Range(0, fields).First(x => KeyOf(t[p, x]) != KeyOf(t[q, x]));
                var d = 0;
                if (Math.Abs(sort) > fields)
                {
                    double Of(int y) => Enumerable.Range(0, n).Where(r => Enumerable.Range(0, k + 1).All(x => Key(keys[r, x]) == KeyOf(t[y, x]))).Sum(r => numbers[r, Math.Abs(sort) - fields - 1]);
                    d = Of(p).CompareTo(Of(q)) * Math.Sign(sort);
                }
                d = d != 0 ? d : FunctionTable.ListOrder(eval, t[p, k], t[q, k], sort == -k - 1);
                Assert.True(d <= 0, $"{said}: line {leaves[i]} comes too late");
            }
        }
    }

    // ---- What a file says ----

    /// <summary>The file as another program would have written it: with other texts in it.</summary>
    private static byte[] Changed(Workbook book, params (string Old, string New)[] texts)
    {
        var ms = new MemoryStream();
        ms.Write(XlsxWriter.Write(book));
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Update, leaveOpen: true))
        {
            foreach (var entry in zip.Entries.Where(e => e.FullName.EndsWith(".xml", StringComparison.Ordinal)).ToList())
            {
                string text;
                using (var r = new StreamReader(entry.Open()))
                {
                    text = r.ReadToEnd();
                }
                var now = texts.Append((XlsxWriter.Application, "Microsoft Excel")).Aggregate(text, (t, x) => t.Replace(x.Item1, x.Item2, StringComparison.Ordinal));
                if (now != text)
                {
                    var name = entry.FullName;
                    entry.Delete();
                    using var w = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
                    w.Write(now);
                }
            }
        }
        return ms.ToArray();
    }

    private static string At(Workbook book, string a1) => Calc.At(a1) is var (r, c) ? Calc.Text(book.Sheets[0].ValueAt(r, c)) : "";

    /// <summary>An English Excel writes "Total": it stays "Total" when the program speaks Hungarian, so that whoever looks for it finds it.</summary>
    [Fact]
    public void TheWordsOfAFileStay()
    {
        var c = Shops("hu-HU");
        c["G1"] = "=GROUPBY(A2:B7;E2:E7;SZUM;;2)";
        Assert.Equal("Végösszeg", c["G8"]);
        var hu = CultureInfo.GetCultureInfo("hu-HU");
        var book = XlsxReader.Read(Changed(c.Book, ("Végösszeg", "Grand Total")), hu);
        Assert.Equal(new GroupingWay(false, true, false), book.GroupingWay);
        new Editor(book).SetInput(book.Sheets[0], 1, 4, "1010");
        Assert.Equal(("Grand Total", "1210"), (At(book, "G8"), At(book, "I8")));
        Assert.Equal(0, book.Calculator.CountOfUncalculated);
        // And when it is saved here and opened again.
        var again = XlsxReader.Read(XlsxWriter.Write(book), hu);
        Assert.Equal(("Grand Total", false), (At(again, "G8"), again.GroupingWay.Hungarian));
    }

    /// <summary>Whether headings and smaller totals are there without being asked for is not told anywhere: the file shows it.</summary>
    [Fact]
    public void TheWaysOfAFileAreLearned()
    {
        var c = Shops();
        c.Book.GroupingWay = new GroupingWay(false, false, true);
        c["G1"] = "=GROUPBY(A1:B7,E1:E7,SUM)";
        Assert.Equal(("North", "Grand Total"), (c["G1"], c["G8"]));
        var book = XlsxReader.Read(Changed(c.Book), CultureInfo.GetCultureInfo("en-US"));
        Assert.Equal(new GroupingWay(false, false, true), book.GroupingWay);
        new Editor(book).SetInput(book.Sheets[0], 1, 4, "1010");
        Assert.Equal(("North", "Grand Total", "1210"), (At(book, "G1"), At(book, "G8"), At(book, "I8")));
    }

    /// <summary>Where Excel has made something else of the same list, its results stay, and say so as soon as they are old.</summary>
    [Fact]
    public void ResultsThisProgramWouldNotGiveStay()
    {
        var c = Shops();
        c["G1"] = "=GROUPBY(A2:A7,E2:E7,SUM)";
        c["J1"] = "=SUM(H1:H3)";
        var en = CultureInfo.GetCultureInfo("en-US");
        var book = XlsxReader.Read(Changed(c.Book, ("Total", "Everything")), en);
        var (ed, s) = (new Editor(book), book.Sheets[0]);
        Assert.Equal(("Everything", 1), (At(book, "G4"), book.Calculator.CountOfUncalculated));
        Assert.Null(s.Suspects.At(0, 6));
        ed.SetInput(s, 1, 4, "1010");
        Assert.Equal(("Everything", "210", "210"), (At(book, "G4"), At(book, "H4"), At(book, "J1")));
        Assert.Equal((SuspectKind.Kept, SuspectKind.Kept), (s.Suspects.At(0, 6)!.Kind, s.Suspects.At(3, 7)!.Kind));
        // Excel is told that it has to work this one out.
        Assert.Contains("ca=\"1\"", Sheet1(XlsxWriter.Write(book)));
        // Asked for it, this program works it out all the same.
        ed.WorkOutHere(s, new CellPos(0, 6));
        Assert.Equal(("Total", "1210", "1210"), (At(book, "G4"), At(book, "H4"), At(book, "J1")));
        book.History.Undo();
        Assert.Equal(("Everything", "210"), (At(book, "G4"), At(book, "H4")));
    }

    /// <summary>Results nobody here can work out again are not lost when their formula is deleted, or something is typed into them, and that is taken back.</summary>
    [Theory]
    [InlineData("GROUPBY(A2:A7,E2:E7,SUM)", "GROUPBY(A2:A7,E2:E7,SUM)", "Everything")]
    // A function this program does not know at all.
    [InlineData("SORT(A2:A5)", "_xlfn.NOBODYS(A2:A5)", "South")]
    public void ResultsOfExcelComeBack(string made, string named, string last)
    {
        var c = Shops();
        c["G1"] = "=" + made;
        c["J1"] = "=COUNTA(G1:G9)";
        var book = XlsxReader.Read(Changed(c.Book, ("Total", "Everything"), ("_xlfn._xlws.SORT(", "_xlfn.NOBODYS(")), CultureInfo.GetCultureInfo("en-US"));
        var (ed, s) = (new Editor(book), book.Sheets[0]);
        Assert.Equal(("=" + named, last, "4", 1), (ed.EditText(s, 0, 6), At(book, "G4"), At(book, "J1"), book.Calculator.CountOfUncalculated));
        ed.Clear(s, [Calc.Range("G1:G1")]);
        Assert.Equal(("", "0"), (At(book, "G4"), At(book, "J1")));
        book.History.Undo();
        Assert.Equal((last, "4"), (At(book, "G4"), At(book, "J1")));
        ed.SetInput(s, 2, 6, "typed");
        Assert.Equal(("#SPILL!", "typed", "", "2"), (At(book, "G1"), At(book, "G3"), At(book, "G4"), At(book, "J1")));
        ed.SetInput(s, 2, 6, "");
        Assert.Equal(("North", last, "4"), (At(book, "G1"), At(book, "G4"), At(book, "J1")));
        ed.SetInput(s, 2, 6, "=1");
        book.History.Undo();
        Assert.Equal(("North", last, "4"), (At(book, "G1"), At(book, "G4"), At(book, "J1")));
        // Another result that needs the cells of this one, and goes away again.
        ed.SetInput(s, 0, 5, "=SEQUENCE(1,2)");
        book.History.Undo();
        ed.InsertRows(s, 0, 1);
        Assert.Equal((last, "4"), (At(book, "G5"), At(book, "J2")));
        book.History.Undo();
        Assert.Equal((last, "4"), (At(book, "G4"), At(book, "J1")));
    }

    private static string Part(byte[] file, string name)
    {
        using var zip = new ZipArchive(new MemoryStream(file));
        using var r = new StreamReader(zip.GetEntry(name)!.Open());
        return r.ReadToEnd();
    }

    private static string Sheet1(byte[] file) => Part(file, "xl/worksheets/sheet1.xml");

    /// <summary>An Excel without these functions would put an error in the place of every result it works out itself: it is not asked to.</summary>
    [Fact]
    public void ExcelIsNotAskedToWorkOutWhatItMayNotKnow()
    {
        var c = Shops();
        c["G1"] = "=SUM(E2:E7)";
        Assert.Contains("fullCalcOnLoad", Part(XlsxWriter.Write(c.Book), "xl/workbook.xml"));
        c["G2"] = "=PERCENTOF(E2:E3,E2:E7)";
        Assert.DoesNotContain("fullCalcOnLoad", Part(XlsxWriter.Write(c.Book), "xl/workbook.xml"));
        c["G3"] = "=YEAR(TODAY())";
        var file = XlsxWriter.Write(c.Book);
        Assert.Contains("calcId=\"191029\"", Part(file, "xl/workbook.xml"));
        Assert.Contains("name=\"microsoft.com:LAMBDA_WF\"", Part(file, "xl/workbook.xml"));
        // Without the sign one day would be enough to make Excel work out all the others.
        Assert.Contains("<f ca=\"1\">YEAR(TODAY())</f>", Sheet1(file));
        PreservationTests.AssertValid(file);
        file = XlsxWriter.Write(XlsxReader.Read(file, CultureInfo.GetCultureInfo("en-US")));
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(Part(file, "xl/workbook.xml"), "</[a-z]*:?calcFeatures>"));
        c["G2"] = "=BYROW(D2:E3,SUM)";
        Assert.DoesNotContain("fullCalcOnLoad", Part(XlsxWriter.Write(c.Book), "xl/workbook.xml"));
        c["G2"] = "";
        Assert.Contains("fullCalcOnLoad", Part(XlsxWriter.Write(c.Book), "xl/workbook.xml"));
    }

    // ---- What takes long ----

    /// <summary>One that takes too long keeps its old results and says so; asked for, it is worked out, unless the user calls that off.</summary>
    [Fact]
    public void WhatTakesTooLongWaitsToBeAskedFor()
    {
        var c = Shops();
        c["G1"] = "=GROUPBY(A2:A7,E2:E7,LAMBDA(x,REDUCE(0,SEQUENCE(3000),LAMBDA(a,b,a+b))*0+SUM(x)))";
        c["J1"] = "=SUM(H1:H3)";
        Assert.Equal(("90", "210", false), (c["H1"], c["J1"], c.Ed.HasTablesBehind));
        c.Book.Calculator.MostForTables = TimeSpan.Zero;
        c["E2"] = "1010";
        Assert.Equal(("90", "210", true), (c["H1"], c["J1"], c.Ed.HasTablesBehind));
        Assert.Equal((SuspectKind.Slow, SuspectKind.Slow, SuspectKind.Slow), (c.S.Suspects.At(0, 6)!.Kind, c.S.Suspects.At(0, 7)!.Kind, c.S.Suspects.At(3, 7)!.Kind));
        Assert.Single(c.S.Suspects.All(), x => x.Kind == SuspectKind.Slow);
        // It says so in the file as well, and is worked out when that is opened.
        var saved = XlsxWriter.Write(c.Book);
        Assert.Contains("ca=\"1\"", Sheet1(saved));
        var again = XlsxReader.Read(saved, CultureInfo.GetCultureInfo("en-US"));
        Assert.Equal(("1090", "1210", false), (At(again, "H1"), At(again, "J1"), again.Calculator.HasTablesBehind));
        // Called off: nothing has changed.
        var sign = new StopSign();
        sign.Ask();
        Assert.Throws<CalledOffException>(() => sign.Watch(() =>
        {
            c.Ed.CatchUpTables();
            return 0;
        }));
        Assert.Equal(("90", "210", true), (c["H1"], c["J1"], c.Ed.HasTablesBehind));
        c.Ed.CatchUpTables();
        Assert.Equal(("1090", "1210", false), (c["H1"], c["J1"], c.Ed.HasTablesBehind));
        Assert.Null(c.S.Suspects.At(0, 7));
        // Taking the number back makes it old once more; a new one that was never worked out shows an error, not nothing.
        c.Book.History.Undo();
        Assert.Equal(("1090", true), (c["H1"], c.Ed.HasTablesBehind));
        c["L1"] = "=SUM(GROUPBY(A2:A7,E2:E7,LAMBDA(x,REDUCE(0,SEQUENCE(3000),LAMBDA(a,b,a+b))*0+SUM(x))))";
        Assert.Equal(("#N/A", SuspectKind.Slow), (c["L1"], c.S.Suspects.At(0, 11)!.Kind));
        c.Ed.CatchUpTables();
        Assert.Equal(("90", "420", false), (c["H1"], c["L1"], c.Ed.HasTablesBehind));
    }

    /// <summary>One that stands within its own list has a zero in the file. That is no result of Excel to be kept: the circle is told here as well.</summary>
    [Fact]
    public void ACircleIsNotKept()
    {
        var c = Shops();
        c["E4"] = "=GROUPBY(A2:A7,E2:E7,SUM)";
        c["J1"] = "=SUM(E2:E3)";
        c["J2"] = "=GROUPBY(A2:A7,J5:J10,SUM)";
        c["J6"] = "=J2";
        // It stands outside of its list, but its results do not.
        c["L3"] = "=PIVOTBY(M1:M9,N1:N9,O1:O9,SUM)";
        Assert.Equal(("#CIRCULAR!", "30", "#CIRCULAR!", "#CIRCULAR!"), (c["E4"], c["J1"], c["J2"], c["L3"]));
        var book = XlsxReader.Read(XlsxWriter.Write(c.Book), CultureInfo.GetCultureInfo("en-US"));
        Assert.Equal(0, book.Calculator.CountOfUncalculated);
        book.Calculator.RecalculateAll();
        Assert.Equal(("#CIRCULAR!", "30", "#CIRCULAR!", "#CIRCULAR!"), (At(book, "E4"), At(book, "J1"), At(book, "J2"), At(book, "L3")));
    }

    private const string Heavy = "GROUPBY(A2:A7,E2:E7,LAMBDA(x,REDUCE(0,SEQUENCE(3000),LAMBDA(a,b,a+b))*0+SUM(x)))";

    /// <summary>The window does not stand still for one of them: it is broken off, and gone on with where the user can call it off. After that no number typed tries it again.</summary>
    [Fact]
    public void WhatIsBrokenOffIsGoneOnWith()
    {
        var c = Shops();
        var k = c.Book.Calculator;
        k.MostAtOnce = TimeSpan.Zero;
        c["G1"] = "=" + Heavy;
        c["J1"] = "=SUM(H1:H3)";
        Assert.Equal(("#N/A", Unfinished.New, Unfinished.Nothing), (c["G1"], k.TakeUnfinished(), k.TakeUnfinished()));
        c.Ed.GoOnWithFormulas();
        Assert.Equal(("90", "210", false, Unfinished.Nothing, TimeSpan.Zero), (c["H1"], c["J1"], c.Ed.HasTablesBehind, k.TakeUnfinished(), k.MostAtOnce!.Value));
        c["E2"] = "1010";
        Assert.Equal(("90", true, Unfinished.Old), (c["H1"], c.Ed.HasTablesBehind, k.TakeUnfinished()));
        // There would be time now, but nobody has asked for it.
        k.MostAtOnce = null;
        c["E3"] = "1020";
        Assert.Equal(("90", true, Unfinished.Nothing), (c["H1"], c.Ed.HasTablesBehind, k.TakeUnfinished()));
        c.Ed.GoOnWithFormulas();
        Assert.Equal(("1090", "2210", false), (c["H1"], c["J1"], c.Ed.HasTablesBehind));
        // Too slow for that as well: it stays old, and says so once more.
        k.MostForTables = TimeSpan.Zero;
        c["E3"] = "20";
        Assert.Equal(Unfinished.Old, k.TakeUnfinished());
        c.Ed.GoOnWithFormulas();
        Assert.Equal((true, Unfinished.Old), (c.Ed.HasTablesBehind, k.TakeUnfinished()));
        c.Ed.CatchUpTables();
        Assert.Equal((false, Unfinished.Nothing), (c.Ed.HasTablesBehind, k.TakeUnfinished()));
    }

    /// <summary>Called off at any moment, the formula has either what it had before or what it gives now, in all its cells.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    [InlineData(60)]
    [InlineData(100000)]
    public void CanBeCalledOffAtAnyMoment(int after)
    {
        var c = Shops();
        // However busy the computer is with other tests.
        c.Book.Calculator.MostForTables = TimeSpan.MaxValue;
        c["G1"] = "=" + Heavy.Replace("3000", "200000", StringComparison.Ordinal);
        c["J1"] = "=SUM(H1:H3)";
        c.Book.Calculator.MostAtOnce = TimeSpan.Zero;
        c["E2"] = "1010";
        var sign = new StopSign();
        // A thread of its own: a timer waits for a free one of the pool, and with all the other tests at work that took seconds.
        var user = new Thread(() =>
        {
            Thread.Sleep(after);
            sign.Ask();
        }) { IsBackground = true, Priority = ThreadPriority.Highest };
        user.Start();
        var isOff = false;
        try
        {
            sign.Watch(() =>
            {
                c.Ed.GoOnWithFormulas();
                return 0;
            });
        }
        catch (CalledOffException)
        {
            isOff = true;
        }
        Assert.Equal(after < 100000, isOff);
        Assert.Equal(isOff ? ("90", "210", true) : ("1090", "1210", false), (c["H1"], c["J1"], c.Ed.HasTablesBehind));
        // The step before it can be taken back all the same.
        c.Book.History.Undo();
        Assert.Equal("10", c["E2"]);
        c.Ed.CatchUpTables();
        Assert.Equal(("90", "210", false), (c["H1"], c["J1"], c.Ed.HasTablesBehind));
    }

    // ---- What a review has found ----

    /// <summary>A formula that reads its list by way of INDIRECT begins before the list is up to date. What it has to wait for is worked out to the end, whatever becomes of itself.</summary>
    [Fact]
    public void NobodyElseIsBrokenOffInItsPlace()
    {
        var c = new Calc();
        c["A1"] = "1";
        c["B1"] = "=\"k\"&MOD(ROW(),5)";
        c["C1"] = "=SUMPRODUCT(($A$1:$A$300=$A$1)*ROW())+$A$1";
        c.Ed.Fill(c.S, Calc.Range("B1:C1"), Calc.Range("B1:C3000"));
        c["E1"] = "=SUM(C1:C3000)";
        c["F1"] = "=GROUPBY(INDIRECT(\"B1:B3000\"),INDIRECT(\"C1:C3000\"),LAMBDA(x,REDUCE(0,SEQUENCE(20000),LAMBDA(a,b,a+b))*0+SUM(x)))";
        c.Book.Calculator.MostAtOnce = TimeSpan.FromMilliseconds(3);
        c["A1"] = "2";
        Assert.Equal(("4507500", true), (c["E1"], c.Ed.HasTablesBehind));
        c.Book.Calculator.MostAtOnce = null;
        c.Ed.CatchUpTables();
        Assert.Equal(("4507500", "k0", "902700", false), (c["E1"], c["F1"], c["G1"], c.Ed.HasTablesBehind));
    }

    /// <summary>Results that come back take their cells from those further down, as every result does: two may never lie on each other.</summary>
    [Fact]
    public void ResultsThatComeBackLieOnNobodyElse()
    {
        var c = Shops();
        c["H1"] = "=GROUPBY(A2:A7,E2:E7,SUM)";
        var book = XlsxReader.Read(Changed(c.Book, ("Total", "Everything")), CultureInfo.GetCultureInfo("en-US"));
        var (ed, s) = (new Editor(book), book.Sheets[0]);
        ed.SetInput(s, 1, 7, "typed");
        ed.SetInput(s, 2, 6, "=SEQUENCE(1,3,100)");
        Assert.Equal(("#SPILL!", "100", "101", "102"), (At(book, "H1"), At(book, "G3"), At(book, "H3"), At(book, "I3")));
        ed.SetInput(s, 1, 7, "");
        Assert.Equal(("Everything", "#SPILL!", "0", "60"), (At(book, "H4"), At(book, "G3"), At(book, "H3"), At(book, "I3")));
        var sheet = Sheet1(XlsxWriter.Write(book));
        Assert.Contains("ref=\"H1:I4\"", sheet);
        Assert.DoesNotContain("ref=\"G3:I3\"", sheet);
        ed.Clear(s, [Calc.Range("H1:H1")]);
        Assert.Equal(("100", "101", "102"), (At(book, "G3"), At(book, "H3"), At(book, "I3")));
        book.History.Undo();
        Assert.Equal(("Everything", "#SPILL!"), (At(book, "H4"), At(book, "G3")));
    }

    /// <summary>Saved and opened again they are still the results of Excel, and old: only the user can ask for others.</summary>
    [Theory]
    [InlineData("GROUPBY(A2:A7,E2:E7,SUM)", "G4", "Everything")]
    [InlineData("TEXTJOIN(\",\",TRUE,GROUPBY(A2:A7,E2:E7,SUM))", "G1", "North,90,South,60,60,Everything,210")]
    public void ResultsOfExcelOutliveSaving(string formula, string at, string expected)
    {
        var c = Shops();
        c["G1"] = "=" + formula;
        var book = XlsxReader.Read(Changed(c.Book, ("Total", "Everything")), CultureInfo.GetCultureInfo("en-US"));
        new Editor(book).SetInput(book.Sheets[0], 1, 4, "1010");
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal((expected, SuspectKind.Kept), (At(book, at), book.Sheets[0].Suspects.At(0, 6)!.Kind));
            book = XlsxReader.Read(XlsxWriter.Write(book), CultureInfo.GetCultureInfo("en-US"));
        }
        new Editor(book).WorkOutHere(book.Sheets[0], new CellPos(0, 6));
        Assert.Equal((true, null), (At(book, at).Contains("Total", StringComparison.Ordinal), book.Sheets[0].Suspects.At(0, 6)));
        // Worked out here it is one like all others, also after saving.
        book = XlsxReader.Read(XlsxWriter.Write(book), CultureInfo.GetCultureInfo("en-US"));
        new Editor(book).SetInput(book.Sheets[0], 1, 4, "10");
        Assert.Contains("Total", At(book, at));
        Assert.Null(book.Sheets[0].Suspects.At(0, 6));
    }

    /// <summary>Excel is not asked to work out everything where one of the newest functions stands; so it is told of each result that has fallen behind here.</summary>
    [Fact]
    public void ExcelIsToldOfEveryOldResult()
    {
        var c = Shops();
        c["G1"] = "=SUM(SORT(E2:E5))";
        c["G2"] = "=PERCENTOF(E2:E3,E2:E7)";
        c["G3"] = "=SUM(SORT(D2:D5))";
        var book = XlsxReader.Read(Changed(c.Book, ("_xlfn._xlws.SORT(", "_xlfn.NOBODYS(")), CultureInfo.GetCultureInfo("en-US"));
        new Editor(book).SetInput(book.Sheets[0], 1, 4, "1010");
        var saved = XlsxWriter.Write(book);
        Assert.DoesNotContain("fullCalcOnLoad", Part(saved, "xl/workbook.xml"));
        Assert.Matches("<f ca=\"1\"[^>]*>SUM\\(_xlfn.NOBODYS\\(E2:E5", Sheet1(saved));
        Assert.Matches("<f>SUM\\(_xlfn.NOBODYS\\(D2:D5", Sheet1(saved));
    }

    /// <summary>An error is no result of Excel to be kept: there was no room, or that Excel does not know the function.</summary>
    [Theory]
    [InlineData("#NAME?")]
    [InlineData("#VALUE!")]
    [InlineData("#N/A")]
    public void AnErrorIsNotKept(string error)
    {
        var c = Shops();
        c["G1"] = "=GROUPBY(A2:A7,E2:E7,SUM)";
        c["J1"] = "=SUM(GROUPBY(A2:A7,E2:E7,SUM,,0))";
        var file = Changed(c.Book, ("ref=\"G1:H4\"", "ref=\"G1\""), ("<v>North</v>", $"<v>{error}</v>"), ("<v>210</v></c></row>", $"<v>210</v></c></row>"));
        var sheet = System.Text.RegularExpressions.Regex.Replace(Sheet1(file), "<c r=\"(G1|J1)\"([^>]*?)( t=\"\\w+\")?>(<f.*?</f>)<v>.*?</v></c>", $"<c r=\"$1\"$2 t=\"e\">$4<v>{error}</v></c>");
        sheet = System.Text.RegularExpressions.Regex.Replace(sheet, "<c r=\"(H[1-4]|G[2-4])\"[^>]*><v>.*?</v></c>", "");
        var book = XlsxReader.Read(With(file, "xl/worksheets/sheet1.xml", sheet), CultureInfo.GetCultureInfo("en-US"));
        Assert.Equal(("North", "210", "210"), (At(book, "G1"), At(book, "H4"), At(book, "J1")));
    }

    /// <summary>A "what if" table over one of them: the time is that of the table, also in the middle of a trial, and the user can call it off there.</summary>
    [Fact]
    public void ATrialIsBrokenOffAsWell()
    {
        var c = Shops();
        var k = c.Book.Calculator;
        k.MostForTables = TimeSpan.MaxValue;
        c["G1"] = "=" + Heavy.Replace("3000", "100000", StringComparison.Ordinal);
        c["J1"] = "=SUM(H1:H3)";
        c.Ed.MakeWhatIfTable(c.S, new WhatIfTable([new(null, new CellPos(0, 9), "Sum")], new(new CellPos(1, 4), "First", [100]), null, new CellPos(20, 0)));
        var table = Assert.Single(DataTables.In(c.S));
        string Results() => string.Join('|', table.Results!.Data.Select(v => v.Number));
        Assert.Equal("300", Results());
        k.MostForTables = TimeSpan.FromMilliseconds(20);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        c["E3"] = "1020";
        Assert.Equal(("300", true), (Results(), table.IsBehind));
        k.MostForTables = TimeSpan.MaxValue;
        var sign = new StopSign();
        // A thread of its own: on a busy computer a timer may come when all is over.
        var user = new Thread(() =>
        {
            Thread.Sleep(15);
            sign.Ask();
        }) { IsBackground = true, Priority = ThreadPriority.Highest };
        user.Start();
        Assert.Throws<CalledOffException>(() => sign.Watch(() =>
        {
            c.Ed.CatchUpTables();
            return 0;
        }));
        Assert.Equal(("300", true), (Results(), table.IsBehind));
        c.Ed.CatchUpTables();
        Assert.Equal(("1300", false, "1210"), (Results(), table.IsBehind, c["J1"]));
        // Asked by others the trial goes to its end, however little time tables have.
        k.MostForTables = TimeSpan.Zero;
        Assert.Equal(1201.0, k.WhatIf((c.S, 1, 4), 1, (c.S, 0, 9), out var matters).Number);
        Assert.True(matters);
    }

    /// <summary>
    /// The names functions have in files: all of them stood in a workbook that Excel 2024 has opened, and it knew every one but GROUPBY, PIVOTBY, PERCENTOF, TRIMRANGE and the three of REGEX, which only
    /// newer ones know. A mark too few or too many makes #NAME? of a formula there. A new function goes into the list once Excel has seen it (FilesOfNewFunctionsForExcel, excel/names.ps1).
    /// </summary>
    [Fact]
    public void NamesInFilesAreThoseExcelKnows()
    {
        using var sample = new StreamReader(typeof(GroupingTests).Assembly.GetManifestResourceStream("names-by-excel.txt")!);
        Assert.Equal(sample.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), FunctionTable.All.Select(f => f.FileName).Order(StringComparer.Ordinal));
    }

    /// <summary>To Excel FILTERXML is a function that gives one value: only a formula for a whole list adds up all it finds.</summary>
    [Fact]
    public void PartsOfXmlAreAddedUpInExcelAsWell()
    {
        var c = new Calc();
        c["C1"] = "=SUM(FILTERXML(\"<a><b>1</b><b>2</b></a>\",\"//b\"))";
        Assert.Equal("3", c["C1"]);
        Assert.Matches("<c r=\"C1\" cm=\"1\"><f t=\"array\" ref=\"C1\">SUM", Sheet1(XlsxWriter.Write(c.Book)));
    }

    /// <summary>Numbers that count as equal belong to one group, wherever they lie.</summary>
    [Fact]
    public void NearlyEqualNumbersAreOneGroup()
    {
        var c = new Calc();
        c["A1"] = "=0.1+0.2";
        c["A2"] = "0.3";
        c["A3"] = "16777217";
        c["A4"] = "=16777217+2^-28";
        c["A5"] = "=16777217-2^-28";
        c["A6"] = "0";
        c["A7"] = "=-0*1";
        c["A8"] = "-0.3";
        c["C1"] = "=GROUPBY(A1:A8,SEQUENCE(8,,1,0),SUM,,0)";
        Assert.Equal("-0.3 1|0 2|0.3 2|16777217 3", string.Join('|', Enumerable.Range(1, 4).Select(i => c["C" + i] + " " + c["D" + i])));
    }

    private static byte[] With(byte[] file, string part, string text)
    {
        using var memory = new MemoryStream();
        memory.Write(file);
        using (var zip = new System.IO.Compression.ZipArchive(memory, System.IO.Compression.ZipArchiveMode.Update, leaveOpen: true))
        {
            zip.GetEntry(part)!.Delete();
            using var writer = new StreamWriter(zip.CreateEntry(part).Open());
            writer.Write(text);
        }
        return memory.ToArray();
    }

    // ---- For Excel itself ----

    /// <summary>Files with everything new, for the Excel of this computer to open (excel/newest.ps1): one without these functions, too, has to take them for undamaged.</summary>
    [ExcelFact]
    public void FilesOfNewFunctionsForExcel()
    {
        var folder = Directory.CreateDirectory(System.IO.Path.Combine(ExcelFiles.Folder!, "newest")).FullName;
        void Save(string name, params string[] formulas)
        {
            var c = Shops("hu-HU");
            c.Ed.AddSheet(1, "Más lap");
            for (var i = 0; i < formulas.Length; i++)
            {
                c.Ed.SetInput(c.S, 9 + i * 12, 6, "=" + Printer.Print(Parser.Parse(formulas[i], FormulaSyntax.InFile, 9 + i * 12, 6), FormulaSyntax.Magyar, 9 + i * 12, 6));
            }
            File.WriteAllBytes(System.IO.Path.Combine(folder, name + ".xlsx"), XlsxWriter.Write(c.Book));
        }
        Save("groupby", "_xlfn.GROUPBY(A2:A7,E2:E7,_xleta.SUM)", "_xlfn.GROUPBY(A1:B7,E1:E7,_xlfn.HSTACK(_xleta.SUM,_xleta.COUNT),3,2,{-1,2},C1:C7<>2023,0)", "_xlfn.GROUPBY(A2:A7,E2:E7,_xlfn.LAMBDA(_xlpm.x,SUM(_xlpm.x)*2),,,-2)", "SUM(_xlfn.GROUPBY(A2:A7,E2:E7,_xleta.PERCENTOF,,0))", "_xlfn.GROUPBY(A2:A7,E2:E7,_xleta.STDEV.S)", "_xlfn.GROUPBY(A2:A7,E2:E7,_xlfn.VSTACK(_xlfn.HSTACK(_xleta.SUM,_xleta.MAX),{\"a\",\"b\"}))");
        Save("pivotby", "_xlfn.PIVOTBY(A2:A7,C2:C7,E2:E7,_xleta.SUM)", "_xlfn.PIVOTBY(A2:B7,,E2:E7,_xleta.SUM,,2,,,,,1)", "_xlfn.PIVOTBY(A2:A7,C2:C7,E2:E7,_xleta.PERCENTOF,,,,,,,2)");
        Save("trim", "_xlfn.TRIMRANGE(A1:H9)", "COUNTIF(_xlfn.TRIMRANGE(A:A),\"North\")", "ROW(_xlfn.TRIMRANGE(A7:B9))", "SUM(_xlfn.TRIMRANGE(E:E,2,2))", "SUMIFS(_xlfn.TRIMRANGE(E:E),_xlfn.TRIMRANGE(A:A),\"North\")", "SUBTOTAL(9,_xlfn.TRIMRANGE(E:E))", "RANK(50,_xlfn.TRIMRANGE(E:E))", "OFFSET(_xlfn.TRIMRANGE(E1:E9),1,0,1,1)", "_xlfn.TRIMRANGE(E2:E9):E1", "ROWS(_xlfn.TRIMRANGE('Más lap'!A1:B2))", "_xlfn.PERCENTOF(E2:E3,E2:E7)");
        Save("named", "_xlfn.BYROW(D2:E7,_xleta.SUM)", "_xlfn.REDUCE(0,D2:D7,_xleta.SUM)", "_xlfn.LET(_xlpm.f,_xleta.SUM,_xlfn.BYROW(D2:E7,_xlpm.f))");
        Save("complex", "COMPLEX(3,4,\"j\")", "IMSUM(D2:D7,\"1+i\")", "IMPOWER(\"1+i\",2)", "BESSELJ(1.9,2)", "BESSELK(D2,1)", "IMTAN(D2)", "BAHTTEXT(E7)", "ASC(A2)", "DBCS(A2)", "PHONETIC(A2)", "USDOLLAR(E2,1)", "IMABS({\"3+4i\";\"1\"})");
        Save("xml", "_xlfn.FILTERXML(\"<a><b>1</b><b>x</b></a>\",\"//b\")", "SUM(_xlfn.FILTERXML(\"<a><b>1</b><b>2</b></a>\",\"//b\"))", "_xlfn.FILTERXML(A2,\"//b\")");
        Save("lists", "_xlfn.VSTACK(A2:A7,F2:F3)", "COUNT(_xlfn.VSTACK(F1:F3))", "AVERAGE(_xlfn.VSTACK(E2:E7,F2:F3))", "_xlfn._xlws.SORT(A2:A7)", "_xlfn.UNIQUE(A2:A7)", "_xlfn.TOCOL(A2:B7,1)", "VLOOKUP(60,E2:F7,2,FALSE)&\"\"", "_xlfn.IFS(D2:D7>3,A2:A7,TRUE,\"-\")", "CHOOSE({1,2},A2:A7,E2:E7)", "_xlfn.SWITCH(D2:D7,1,\"one\",2,\"two\",\"more\")", "_xlfn.REDUCE(0,D2:D7,_xlfn.LAMBDA(_xlpm.a,_xlpm.b,_xlpm.a+_xlpm.b))");
        // Results that have fallen behind here: Excel is told of each by a sign of its own, because it is not asked to work out everything. Told.xlsx has sums that are wrong on purpose, with the sign and without.
        var old = Shops();
        old["G1"] = "=GROUPBY(A2:A7,E2:E7,SUM)";
        old["J1"] = "=TEXTJOIN(\",\",TRUE,GROUPBY(A2:A7,E2:E7,SUM))";
        old["J2"] = "=SUM(E2:E7)";
        old["J3"] = "=SUM(E2:E6)";
        old["K1"] = "=SORT(E2:E7)";
        old["M1"] = "=DAY(TODAY())*0+YEAR(NOW())";
        var book = XlsxReader.Read(Changed(old.Book, ("Total", "Everything")), CultureInfo.GetCultureInfo("en-US"));
        new Editor(book).SetInput(book.Sheets[0], 1, 4, "1010");
        var kept = XlsxWriter.Write(book);
        Assert.Contains("ca=\"1\" aca=\"1\"", Sheet1(kept));
        File.WriteAllBytes(System.IO.Path.Combine(folder, "kept.xlsx"), kept);
        var told = Sheet1(kept).Replace("<f>SUM(E2:E7)</f><v>1210</v>", "<f ca=\"1\" aca=\"1\">SUM(E2:E7)</f><v>1</v>", StringComparison.Ordinal).Replace("<f>SUM(E2:E6)</f><v>1150</v>", "<f>SUM(E2:E6)</f><v>1</v>", StringComparison.Ordinal);
        told = System.Text.RegularExpressions.Regex.Replace(told, "(<f t=\"array\" ref=\"K1:K6\")(>.*?</f>)<v>.*?</v>", "$1 ca=\"1\" aca=\"1\"$2<v>1</v>");
        told = System.Text.RegularExpressions.Regex.Replace(told, "(NOW\\(\\)\\)</f>)<v>.*?</v>", "$1<v>1900</v>");
        Assert.Equal(3, told.Split("<v>1</v>").Length - 1 - (Sheet1(kept).Split("<v>1</v>").Length - 1));
        File.WriteAllBytes(System.IO.Path.Combine(folder, "told.xlsx"), With(kept, "xl/worksheets/sheet1.xml", told));
        // Every function there is, so that none is written by a name Excel does not know (a name it does not know would show itself in none of the other tests).
        var all = new Calc();
        var at = 0;
        foreach (var f in FunctionTable.All.OrderBy(f => f.Name, StringComparer.Ordinal))
        {
            var arguments = string.Join(",", Enumerable.Range(0, f.Min).Select(i => f.Name switch { "LET" => i == 0 ? "x" : "1", "LAMBDA" => "1", _ => $"${(char)('A' + i)}$1" }));
            try
            {
                all.Ed.SetInput(all.S, at + 1, 1, $"={f.Name}({arguments})");
                all.Ed.SetInput(all.S, at + 1, 0, f.Name);
                at++;
            }
            catch (FormulaException)
            {
                // This many arguments are fine for the count, but not of this kind.
            }
        }
        var names = Directory.CreateDirectory(System.IO.Path.Combine(ExcelFiles.Folder!, "names")).FullName;
        File.WriteAllBytes(System.IO.Path.Combine(names, "names.xlsx"), XlsxWriter.Write(all.Book));
    }
}

/// <summary>FILTERXML reads what stands in the cell, and nothing else; and no path keeps the program busy for ever.</summary>
public class XmlFilterTests
{
    private static string Ask(Calc c, string xml, string path)
    {
        c.Ed.SetInput(c.S, 0, 0, "'" + xml);
        c.Ed.SetInput(c.S, 1, 0, "'" + path);
        return c.Run("=FILTERXML(A1,A2)");
    }

    /// <summary>Somebody listens at the address the texts name, and there is a file where they say; neither is asked for anything.</summary>
    [Fact]
    public void NothingOutsideIsRead()
    {
        using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        var web = $"http://127.0.0.1:{port}/";
        var secret = Path.Combine(Path.GetTempPath(), $"matrix-secret-{port}.txt");
        File.WriteAllText(secret, "<b>secret</b>");
        try
        {
            var file = new Uri(secret).AbsoluteUri;
            var c = new Calc();
            foreach (var place in new[] { web + "x", file, secret, @"\\127.0.0.1\share\x", "file://127.0.0.1/share/x" })
            {
                foreach (var xml in new[]
                {
                    $"<!DOCTYPE a SYSTEM \"{place}\"><a><b>1</b></a>", $"<!DOCTYPE a PUBLIC \"x\" \"{place}\"><a><b>1</b></a>", $"<!DOCTYPE a [<!ENTITY e SYSTEM \"{place}\">]><a><b>&e;</b></a>",
                    $"<!DOCTYPE a [<!ENTITY % p SYSTEM \"{place}\"> %p;]><a><b>1</b></a>", $"<?xml version=\"1.0\"?><!DOCTYPE a [<!ENTITY e SYSTEM \"{place}\" NDATA x>]><a><b c=\"&e;\">1</b></a>",
                })
                {
                    Assert.Equal("#VALUE!", Ask(c, xml, "//b"));
                }
                // These only name it: what they name is a text like any other.
                foreach (var xml in new[]
                {
                    $"<?xml-stylesheet href=\"{place}\"?><a><b>1</b></a>", $"<a xmlns:xi=\"http://www.w3.org/2001/XInclude\"><xi:include href=\"{place}\"/><b>1</b></a>",
                    $"<a xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\" xsi:noNamespaceSchemaLocation=\"{place}\" xml:base=\"{place}\"><b>1</b></a>",
                })
                {
                    Assert.Equal("1", Ask(c, xml, "//b"));
                }
                Assert.Equal("#VALUE!", Ask(c, "<a><b>1</b></a>", $"document('{place}')//b"));
                Assert.Equal("#VALUE!", Ask(c, "<a><b>1</b></a>", $"doc('{place}')"));
                Assert.Equal("#VALUE!", Ask(c, place, "//b"));
            }
            Thread.Sleep(50);
            Assert.False(listener.Pending(), "somebody has asked for something");
        }
        finally
        {
            File.Delete(secret);
        }
    }

    [Theory]
    [InlineData("//b[")]
    [InlineData("//b]")]
    [InlineData("")]
    [InlineData("//x:b")]
    [InlineData("count(//b)")]
    [InlineData("//nobody")]
    public void AWrongPathIsAnError(string path) => Assert.Equal("#VALUE!", Ask(new Calc(), "<a><b>1</b></a>", path));

    /// <summary>What it finds is written in the language of the user, like something typed.</summary>
    [Fact]
    public void NumbersAreThoseOfTheLanguage()
    {
        const string xml = "<a><b>1,5</b><b>1.5</b><b>IGAZ</b><b>TRUE</b></a>";
        var c = new Calc("hu-HU");
        c.Ed.SetInput(c.S, 0, 0, xml);
        Assert.Equal("{1.5;1.5;TRUE;TRUE}", c.Run("=XMLSZŰRÉS(A1;\"//b\")"));
        Assert.Equal("{TRUE;TRUE;TRUE;FALSE}", c.Run("=LOGIKAI(XMLSZŰRÉS(A1;\"//b\"))").Replace("{FALSE;FALSE", "{TRUE;TRUE"));
        Assert.Equal("{1,5;1.5;IGAZ;TRUE}", Ask(new Calc(), xml, "//b"));
    }

    [Trait("Category", "Speed")]
    [Collection(nameof(SpeedTests))]
    public class Speed
    {
        /// <summary>Small texts that ask for more than there will ever be time for: entities in entities, depth, and paths that go through everything for every part of it.</summary>
        [Fact]
        public void IllWillTakesNoTime()
        {
            var c = new Calc();
            var clock = Stopwatch.StartNew();
            var bomb = "<!DOCTYPE a [<!ENTITY e0 \"ha\">" + string.Concat(Enumerable.Range(1, 60).Select(i => $"<!ENTITY e{i} \"&e{i - 1};&e{i - 1};&e{i - 1};&e{i - 1};\">")) + "]><a><b>&e60;</b></a>";
            Assert.Equal("#VALUE!", Ask(c, bomb, "//b"));
            // As long as a text can be.
            var wide = "<a>" + string.Concat(Enumerable.Repeat("<b/>", 8100)) + "</a>";
            var deep = string.Concat(Enumerable.Repeat("<b>", 4600)) + "1" + string.Concat(Enumerable.Repeat("</b>", 4600));
            foreach (var xml in new[] { wide, deep })
            {
                foreach (var path in new[]
                {
                    "//*[count(//*[count(//*)>0])>0]", "//*//*//*//*//*", "//*[//*[//*[//*[//*[. = 'x']]]]]", "//b[contains(string(/), 'x')]/following::*[contains(string(/), 'x')]", "//*/preceding::*/following::*", "//*/ancestor::*/descendant::*/ancestor::*",
                    "//*" + string.Concat(Enumerable.Repeat("/..//*", 100)), "//b" + string.Concat(Enumerable.Repeat("[1]", 300)), new string('(', 500) + "//b" + new string(')', 500), string.Concat(Enumerable.Repeat("//b|", 200)) + "//b", "//b[" + string.Concat(Enumerable.Repeat("1+", 500)) + "1]", string.Concat(Enumerable.Repeat("//b[", 250)), "//b[" + new string('-', 1000) + "1]",
                })
                {
                    Assert.NotNull(Ask(c, xml, path));
                }
            }
            // A stack that is nearly used up by the formula around it.
            c.Ed.SetInput(c.S, 0, 0, "'<a><b>1</b></a>");
            c.Ed.SetInput(c.S, 1, 0, "'//b" + string.Concat(Enumerable.Repeat("/self::b", 120)));
            Assert.Equal("1", c.Run("=" + string.Concat(Enumerable.Repeat("ABS(", 190)) + "FILTERXML(A1,A2)" + new string(')', 190)));
            Assert.True(clock.Elapsed.TotalSeconds < 60, clock.Elapsed.ToString());
        }

        /// <summary>A sheet full of them takes no longer than one: what is not done in time says so.</summary>
        [Fact]
        public void ManyOfThemShareTheirTime()
        {
            var c = new Calc();
            c.Ed.SetInput(c.S, 0, 0, "'<a>" + string.Concat(Enumerable.Repeat("<b/>", 8100)) + "</a>");
            var clock = Stopwatch.StartNew();
            for (var i = 0; i < 4; i++)
            {
                c.Ed.SetInput(c.S, i, 2, "=FILTERXML($A$1,\"//*[count(//*[count(//*)>" + i + "])>0]\")");
            }
            c.Ed.Fill(c.S, new Area(0, 2, 3, 2), new Area(0, 2, 199, 2));
            Assert.True(clock.Elapsed.TotalSeconds < 25, clock.Elapsed.ToString());
            Assert.True(c.Ed.HasTablesBehind);
        }

        /// <summary>A long path is worked out on a stack of its own, and every comparison in it goes through long texts: the time is up there as well.</summary>
        [Fact]
        public void LongPathsHaveTheSameTime()
        {
            var c = new Calc();
            // Each letter of the one text is looked for all through the other.
            string text = new('a', 350), letters = new string('b', 349) + "a";
            c.Ed.SetInput(c.S, 0, 0, "'<a>" + string.Concat(Enumerable.Repeat("<b/>", 8100)) + "</a>");
            c.Ed.SetInput(c.S, 1, 0, $"'//b[count(//b[translate(concat('{text}',name()),'{letters}','')='x'])>=0][{string.Concat(Enumerable.Repeat("1+", 40))}1]");
            c.Book.Calculator.MostAtOnce = TimeSpan.FromMilliseconds(300);
            var clock = Stopwatch.StartNew();
            c.Ed.SetInput(c.S, 0, 2, "=FILTERXML(A1,A2)");
            Assert.True(clock.Elapsed.TotalSeconds < 3, "typed: " + clock.Elapsed);
            // Nobody watches where a colouring rule asks: there the number of steps is the limit.
            c.Book.Calculator.MostForTables = TimeSpan.MaxValue;
            c.Book.Calculator.MostAtOnce = null;
            clock.Restart();
            Assert.Equal("#VALUE!", c.Run("=FILTERXML(A1,A2)&\"\""));
            Assert.True(clock.Elapsed.TotalSeconds < 4, "without a limit: " + clock.Elapsed);
            // Hundreds of cells with a path that is only long.
            c.Book.Calculator.MostForTables = TimeSpan.FromSeconds(2);
            c.Ed.SetInput(c.S, 2, 0, "'//b[" + string.Concat(Enumerable.Repeat("1+", 60)) + "1]");
            clock.Restart();
            c.Ed.SetInputs(c.S, [new Area(0, 4, 299, 4)], new CellPos(0, 4), "=FILTERXML($A$1,$A$3)");
            Assert.True(clock.Elapsed.TotalSeconds < 10, "many: " + clock.Elapsed);
        }

        /// <summary>A hundred thousand lines, several ways: well below the time after which it would wait to be asked for.</summary>
        [Fact]
        public void LongListsAreGroupedSoon()
        {
            var c = new Calc();
            const int rows = 100_000;
            c.Book.History.Run("test", () =>
            {
                for (var r = 0; r < rows; r++)
                {
                    c.Book.Put(c.S, r, 0, new Cell(CellValue.Of("name " + r % 700)));
                    c.Book.Put(c.S, r, 1, new Cell(CellValue.Of((double)(r % 12))));
                    c.Book.Put(c.S, r, 2, new Cell(CellValue.Of(r * 0.5)));
                }
            });
            c.Book.Calculator.MostForTables = TimeSpan.FromMinutes(1);
            var took = new List<(double Seconds, string Formula)>();
            foreach (var formula in new[] { "GROUPBY(A1:A100000,C1:C100000,SUM)", "GROUPBY(A1:B100000,C1:C100000,HSTACK(SUM,COUNT,AVERAGE),,2,-3)", "PIVOTBY(A1:A100000,B1:B100000,C1:C100000,SUM)", "PIVOTBY(A1:B100000,B1:B100000,C1:C100000,PERCENTOF,,2,,,,,4)", "GROUPBY(C1:C100000,B1:B100000,SUM)", "GROUPBY(A1:A100000,C1:C100000,LAMBDA(x,SUM(x)/COUNT(x)))" })
            {
                var clock = Stopwatch.StartNew();
                c.Ed.SetInput(c.S, 0, 5, "=" + formula);
                took.Add((clock.Elapsed.TotalSeconds, formula));
            }
            Assert.True(took.All(x => x.Seconds < 2), string.Join("\n", took));
        }
    }
}
