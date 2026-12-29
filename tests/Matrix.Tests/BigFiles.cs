// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Xunit;
using Xunit.Abstractions;

namespace Matrix.Tests;

/// <summary>Very large files, written as other programs write them (every formula in full, every text shared). All names are made up.</summary>
internal static class BigFiles
{
    private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string Kind = "application/vnd.openxmlformats-officedocument.spreadsheetml.";

    public const int Partners = 5000, Kinds = 20;

    /// <summary>A workbook out of its sheets; each writes its own rows.</summary>
    public static byte[] Pack(string styles, IReadOnlyList<string> texts, params (string Name, Action<TextWriter> Rows)[] sheets)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            void Part(string name, Action<TextWriter> write)
            {
                using var w = new StreamWriter(zip.CreateEntry(name, CompressionLevel.Fastest).Open(), new UTF8Encoding(false), 1 << 16);
                w.Write("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n");
                write(w);
            }
            Part("[Content_Types].xml", w => w.Write("<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>"
                + $"<Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/xl/workbook.xml\" ContentType=\"{Kind}sheet.main+xml\"/><Override PartName=\"/xl/styles.xml\" ContentType=\"{Kind}styles+xml\"/>"
                + $"<Override PartName=\"/xl/sharedStrings.xml\" ContentType=\"{Kind}sharedStrings+xml\"/>" + string.Concat(sheets.Select((_, i) => $"<Override PartName=\"/xl/worksheets/sheet{i + 1}.xml\" ContentType=\"{Kind}worksheet+xml\"/>")) + "</Types>"));
            Part("_rels/.rels", w => w.Write($"<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"{Rel}/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>"));
            Part("xl/workbook.xml", w => w.Write($"<workbook xmlns=\"{Main}\" xmlns:r=\"{Rel}\"><sheets>" + string.Concat(sheets.Select((s, i) => $"<sheet name=\"{s.Name}\" sheetId=\"{i + 1}\" r:id=\"rId{i + 1}\"/>")) + "</sheets></workbook>"));
            Part("xl/_rels/workbook.xml.rels", w => w.Write("<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" + string.Concat(sheets.Select((_, i) => $"<Relationship Id=\"rId{i + 1}\" Type=\"{Rel}/worksheet\" Target=\"worksheets/sheet{i + 1}.xml\"/>"))
                + $"<Relationship Id=\"rId{sheets.Length + 1}\" Type=\"{Rel}/styles\" Target=\"styles.xml\"/><Relationship Id=\"rId{sheets.Length + 2}\" Type=\"{Rel}/sharedStrings\" Target=\"sharedStrings.xml\"/></Relationships>"));
            Part("xl/styles.xml", w => w.Write(styles));
            Part("xl/sharedStrings.xml", w =>
            {
                w.Write($"<sst xmlns=\"{Main}\" uniqueCount=\"{texts.Count}\">");
                foreach (var t in texts)
                {
                    w.Write("<si><t>" + t + "</t></si>");
                }
                w.Write("</sst>");
            });
            for (var i = 0; i < sheets.Length; i++)
            {
                Part($"xl/worksheets/sheet{i + 1}.xml", w =>
                {
                    w.Write($"<worksheet xmlns=\"{Main}\"><sheetData>");
                    sheets[i].Rows(w);
                    w.Write("</sheetData></worksheet>");
                });
            }
        }
        return ms.ToArray();
    }

    private static string Styles(string fonts, string fills, string formats) => $"<styleSheet xmlns=\"{Main}\"><fonts count=\"1\">{fonts}</fonts><fills count=\"2\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill>{fills}</fills>"
        + $"<borders count=\"1\"><border><left/><right/><top/><bottom/><diagonal/></border></borders><cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs><cellXfs>{formats}</cellXfs>"
        + "<cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles></styleSheet>";

    private const string Font = "<font><sz val=\"11\"/><name val=\"Calibri\"/></font>";

    private static string Xf(int format, int font = 0, int fill = 0) => $"<xf numFmtId=\"{format}\" fontId=\"{font}\" fillId=\"{fill}\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\" applyFont=\"1\" applyFill=\"1\"/>";

    private static string N(double v) => v.ToString("R", CultureInfo.InvariantCulture);

    public static (int Quantity, double Price) Line(int i) => (i % 9 + 1, i * 37 % 10_000 / 4.0);

    /// <summary>A list of purchases: seven columns, a formula in every row, and a sheet that sums it up.</summary>
    public static byte[] Rows(int rows)
    {
        string[] heads = ["Sorszám", "Dátum", "Partner", "Fajta", "Mennyiség", "Egységár", "Összeg"];
        List<string> texts = [.. heads, .. Enumerable.Range(0, Partners).Select(i => $"Minta Partner {i:0000} Kft."), .. Enumerable.Range(0, Kinds).Select(i => $"Fajta {i + 1}")];
        return Pack(Styles(Font, "", Xf(0) + Xf(14) + Xf(4)), texts, ("Tételek", w =>
        {
            w.Write("<row r=\"1\">" + string.Concat(heads.Select((_, i) => $"<c r=\"{(char)('A' + i)}1\" t=\"s\"><v>{i}</v></c>")) + "</row>");
            for (var i = 0; i < rows; i++)
            {
                var r = (i + 2).ToString(CultureInfo.InvariantCulture);
                var (quantity, price) = Line(i);
                w.Write($"<row r=\"{r}\"><c r=\"A{r}\"><v>{i + 1}</v></c><c r=\"B{r}\" s=\"1\"><v>{45000 + i % 700}</v></c><c r=\"C{r}\" t=\"s\"><v>{7 + i * 7L % Partners}</v></c><c r=\"D{r}\" t=\"s\"><v>{7 + Partners + i % Kinds}</v></c>");
                w.Write($"<c r=\"E{r}\"><v>{quantity}</v></c><c r=\"F{r}\" s=\"2\"><v>{N(price)}</v></c><c r=\"G{r}\" s=\"2\"><f>E{r}*F{r}</f><v>{N(quantity * price)}</v></c></row>");
            }
        }), ("Összesítő", w =>
        {
            w.Write($"<row r=\"1\"><c r=\"A1\"><f>SUM(Tételek!G2:G{rows + 1})</f></c><c r=\"B1\"><f>COUNTIF(Tételek!C:C,\"Minta Partner 0007 Kft.\")</f></c></row>");
            for (var i = 0; i < Kinds; i++)
            {
                w.Write($"<row r=\"{i + 2}\"><c r=\"A{i + 2}\" t=\"s\"><v>{7 + Partners + i}</v></c><c r=\"B{i + 2}\"><f>SUMIFS(Tételek!G:G,Tételek!D:D,A{i + 2})</f></c></row>");
            }
        }));
    }

    /// <summary>A price list in no order, and a long list that looks its prices up there: exactly, and in the sorted list beside it.</summary>
    public static byte[] Lookups(int rows, int prices)
    {
        var texts = Enumerable.Range(0, prices).Select(i => $"Cikk-{i:000000}").ToList();
        return Pack(Styles(Font, "", Xf(0)), texts, ("Árlista", w =>
        {
            for (var i = 0; i < prices; i++)
            {
                // The same number shuffled: 7919 has no divisor in common with a round number.
                w.Write($"<row r=\"{i + 1}\"><c r=\"A{i + 1}\" t=\"s\"><v>{i * 7919L % prices}</v></c><c r=\"B{i + 1}\"><v>{i * 7919L % prices * 10}</v></c><c r=\"D{i + 1}\"><v>{i * 5}</v></c><c r=\"E{i + 1}\"><v>{i}</v></c></row>");
            }
        }), ("Rendelés", w =>
        {
            for (var i = 0; i < rows; i++)
            {
                var r = i + 1;
                w.Write($"<row r=\"{r}\"><c r=\"A{r}\" t=\"s\"><v>{i * 31L % prices}</v></c><c r=\"B{r}\"><f>VLOOKUP(A{r},Árlista!$A$1:$B${prices},2,FALSE)</f></c><c r=\"C{r}\"><f>VLOOKUP({r * 3L % (prices * 5)},Árlista!$D$1:$E${prices},2,TRUE)</f></c></row>");
            }
        }));
    }

    /// <summary>Thousands of different formats.</summary>
    public static byte[] Colours(int rows, int cols, int formats)
    {
        var fonts = string.Concat(Enumerable.Range(0, 200).Select(i => $"<font>{(i % 2 == 0 ? "<b/>" : "")}<sz val=\"{8 + i % 20}\"/><color rgb=\"FF{i:X2}{255 - i:X2}40\"/><name val=\"Calibri\"/></font>"));
        var fills = string.Concat(Enumerable.Range(0, 200).Select(i => $"<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFF0{i + 20:X2}{250 - i:X2}\"/></patternFill></fill>"));
        var xfs = new StringBuilder(Xf(0));
        for (var i = 1; i < formats; i++)
        {
            xfs.Append(Xf(i % 5, i % 200, 2 + i / 200 % 200));
        }
        return Pack(Styles(fonts, fills, xfs.ToString()), ["szöveg"], ("Színes", w =>
        {
            for (var r = 0; r < rows; r++)
            {
                w.Write($"<row r=\"{r + 1}\">");
                for (var c = 0; c < cols; c++)
                {
                    w.Write($"<c r=\"{(char)('A' + c)}{r + 1}\" s=\"{(r * (long)cols + c) * 13 % formats}\"><v>{r + c}</v></c>");
                }
                w.Write("</row>");
            }
        }));
    }
}

/// <summary>Runs only when asked for (<c>dev.sh big</c>): it takes gigabytes and minutes. Says how long everything takes with a million rows, and how much memory.</summary>
public sealed class BigFactAttribute : FactAttribute
{
    public BigFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("MATRIX_BIG") is not { Length: > 0 })
        {
            Skip = "only with MATRIX_BIG";
        }
    }
}

[Collection(nameof(SpeedTests))]
public class BigFileTests(ITestOutputHelper output)
{
    private static readonly CultureInfo Hu = CultureInfo.GetCultureInfo("hu-HU");

    private readonly string _folder = Environment.GetEnvironmentVariable("MATRIX_BIG") ?? "";

    private void Say(string text)
    {
        output.WriteLine(text);
        File.AppendAllText(Path.Combine(_folder, "report.txt"), text + "\n");
    }

    private static long Held()
    {
        GC.Collect(2, GCCollectionMode.Aggressive, true, true);
        return GC.GetTotalMemory(true) / 1_000_000;
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

    private static (double Own, double All, double Possible) Processor()
    {
        // The time of the kernel includes the idle one.
        GetSystemTimes(out var idle, out var kernel, out var user);
        return (Process.GetCurrentProcess().TotalProcessorTime.TotalSeconds, (kernel + user - idle) / 1e7, (kernel + user) / 1e7);
    }

    /// <summary>How long it took, and how busy other programs kept the machine meanwhile.</summary>
    private T Took<T>(string what, Func<T> act)
    {
        var (from, paused) = (Processor(), GC.GetTotalPauseDuration());
        var watch = Stopwatch.StartNew();
        var result = act();
        var took = watch.Elapsed.TotalSeconds;
        var to = Processor();
        var others = (to.All - from.All - (to.Own - from.Own)) / Math.Max(0.001, to.Possible - from.Possible);
        Say(FormattableString.Invariant($"  {what,-34} {took,7:0.00} s   processor {to.Own - from.Own,7:0.00} s   cleaning up {(GC.GetTotalPauseDuration() - paused).TotalSeconds,6:0.00} s   others {Math.Max(0, others),4:0%}   peak {Process.GetCurrentProcess().PeakWorkingSet64 / 1_000_000,6} MB"));
        return result;
    }

    private void Took(string what, Action act) => Took(what, () => { act(); return 0; });

    private void Same(CellValue expected, CellValue got) => Assert.Equal(expected.Number, got.Number, 4);

    [BigFact]
    public void AMillionRows()
    {
        const int rows = A1.MaxRows - 1;
        Say($"# {nameof(AMillionRows)}, {DateTime.Now:yyyy-MM-dd HH:mm}, {Environment.ProcessorCount} processors");
        var file = Took("the file is made", () => BigFiles.Rows(rows));
        File.WriteAllBytes(Path.Combine(_folder, "big-rows.xlsx"), file);
        Say($"  {file.Length / 1_000_000} MB, {rows} rows");
        var before = Held();
        var book = Took("read", () => XlsxReader.Read(file, Hu));
        Say($"  held: {Held() - before} MB");
        var (ed, s, sum) = (new Editor(book), book.Sheets[0], book.Sheets[1]);
        Assert.Equal(rows + 1, s.UsedArea.Rows);
        var total = Enumerable.Range(0, rows).Sum(i => BigFiles.Line(i).Quantity * BigFiles.Line(i).Price);
        Same(total, sum.ValueAt(0, 0));
        Took("one number typed", () => ed.SetInput(s, 5, 4, "1000"));
        var (quantity, price) = BigFiles.Line(4);
        Same(total + (1000 - quantity) * price, sum.ValueAt(0, 0));
        Took("undone", () => book.History.Undo());
        Same(total, sum.ValueAt(0, 0));
        book.Calculator.MostForTables = TimeSpan.FromMinutes(1);
        Took("grouped by a formula", () => ed.SetInput(sum, 0, 5, "=GROUPBY(Tételek!D:D;Tételek!G:G;SZUM;3)"));
        Took("a table made by a formula", () => ed.SetInput(sum, 0, 9, $"=PIVOTBY(Tételek!C2:C{rows + 1};Tételek!D2:D{rows + 1};Tételek!G2:G{rows + 1};ÁTLAG)"));
        Same(total, Enumerable.Range(1, 60).Select(r => sum.ValueAt(r, 6)).Last(v => v.IsNumber));
        Took("both taken away", () => ed.Clear(sum, [new Area(0, 5, 0, 5), new Area(0, 9, 0, 9)]));
        Took("sorted by price", () => ed.Sort(s, new Area(0, 0, rows, 6), [new Matrix.Sheets.Editing.SortKey(5, false)], true));
        Same(total, sum.ValueAt(0, 0));
        Say($"  held: {Held() - before} MB");
        Took("undone", () => book.History.Undo());
        var bytes = Took("written", () => XlsxWriter.Write(book));
        Took("checked", () => XlsxWriter.Verify(book, bytes));
        Say($"  {bytes.Length / 1_000_000} MB; held: {Held() - before} MB");
        GC.KeepAlive(book);
    }

    [BigFact]
    public void ManyLookups()
    {
        const int rows = 200_000, prices = 50_000;
        Say($"# {nameof(ManyLookups)}: {rows} exact and {rows} near ones among {prices}");
        var file = BigFiles.Lookups(rows, prices);
        File.WriteAllBytes(Path.Combine(_folder, "big-lookups.xlsx"), file);
        var book = Took("read, with working out", () => XlsxReader.Read(file, Hu));
        var s = book.Sheets[1];
        for (var i = 0; i < rows; i += 777)
        {
            Same(i * 31L % prices * 10.0, s.ValueAt(i, 1));
            Same(Math.Floor((i + 1) * 3L % (prices * 5) / 5.0), s.ValueAt(i, 2));
        }
        var ed = new Editor(book);
        Took("one price typed", () => ed.SetInput(book.Sheets[0], 0, 1, "5"));
        Same(5, s.ValueAt(0, 1));
        Took("undone", () => book.History.Undo());
    }

    [BigFact]
    public void ManyFormats()
    {
        const int rows = 100_000, cols = 10, formats = 40_000;
        Say($"# {nameof(ManyFormats)}: {formats} formats on {rows * cols} cells");
        var file = BigFiles.Colours(rows, cols, formats);
        File.WriteAllBytes(Path.Combine(_folder, "big-colours.xlsx"), file);
        var before = Held();
        var book = Took("read", () => XlsxReader.Read(file, Hu));
        Say($"  held: {Held() - before} MB");
        var (ed, s) = (new Editor(book), book.Sheets[0]);
        Took("a column made bold", () => ed.SetStyle(s, [new Area(0, 0, rows - 1, 0)], new StyleChange { Bold = true }));
        Assert.True(book.Styles[s.StyleAt(77, 0)].Bold);
        Took("undone", () => book.History.Undo());
        Took("a number typed", () => ed.SetInput(s, 0, 0, "7"));
        var bytes = Took("written", () => XlsxWriter.Write(book));
        Took("checked", () => XlsxWriter.Verify(book, bytes));
    }
}
