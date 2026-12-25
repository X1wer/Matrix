// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using Matrix.Common.Files;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Files.Old;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;
using Matrix.Sheets.Vba;
using Xunit;
using static Matrix.Tests.OldSample;

namespace Matrix.Tests;

/// <summary>Workbooks of Excel 97 to 2003 (.xls) are opened and saved as new ones.</summary>
public class OldWorkbookTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static readonly CultureInfo Hu = CultureInfo.GetCultureInfo("hu-HU");

    private static Workbook Open(OldSample sample) => OldWorkbook.Read(sample.File(), Hu);

    /// <summary>Saved as a new file and opened again; the file is one Excel takes.</summary>
    private static Workbook Again(Workbook book, XlsxKind kind = XlsxKind.Workbook, [System.Runtime.CompilerServices.CallerMemberName] string test = "")
    {
        var file = XlsxWriter.Write(book, kind);
        XlsxWriter.Verify(book, file);
        PreservationTests.AssertValid(file, test);
        return XlsxReader.Read(file, Hu);
    }

    private static CellValue At(Workbook book, string a1, int sheet = 0) => Calc.At(a1) is var (r, c) ? book.Sheets[sheet].ValueAt(r, c) : default;

    private static string? FormulaAt(Workbook book, string a1, int sheet = 0) => Calc.At(a1) is var (r, c) ? book.Sheets[sheet].Cells.Get(r, c)?.Formula?.FileText(r, c) : null;

    private static CellStyle LookAt(Workbook book, string a1, int sheet = 0) => Calc.At(a1) is var (r, c) ? book.Sheets[sheet].LookAt(r, c) : null!;

    // ---- Cells ----

    [Fact]
    public void CellsOfEveryKind()
    {
        const string Accents = "Árvíztűrő tükörfúrógép";
        var sample = new OldSample().Add("Első",
            Number(0, 0, 1.5), Of(0x27E, S(0), S(1), S(15), (42 << 2) | 2), Of(0x27E, S(0), S(2), S(15), (1234 << 2) | 3), Of(0x27E, S(0), S(3), S(15), (uint)(BitConverter.DoubleToInt64Bits(0.75) >> 32)),
            Of(0xBD, S(1), S(0), S(15), (7 << 2) | 2, S(15), (-8 << 2) | 2, S(1)), Of(0x205, S(2), S(0), S(15), B(1), B(0)), Of(0x205, S(2), S(1), S(15), B(0), B(0)), Of(0x205, S(2), S(2), S(15), B(0x2A), B(1)), Of(0x205, S(2), S(3), S(15), B(0x07), B(1)),
            Label(3, 0, "plain"), Label(3, 1, Accents), Of(0xFD, S(4), S(0), S(15), 0), Of(0xFD, S(4), S(1), S(15), 1), Of(0xBE, S(5), S(0), S(15), S(16), S(15), S(2)));
        sample.Looks.Add(Look(fill: 0x0D, border2: 1u << 26));
        sample.CommonTexts = Texts([("közös", []), (Accents, [])]);
        var book = Open(sample);
        foreach (var b in new[] { book, Again(book) })
        {
            Assert.Equal("Első", b.Sheets[0].Name);
            Assert.Equal([1.5, 42, 12.34, 0.75, 7, -8], new[] { "A1", "B1", "C1", "D1", "A2", "B2" }.Select(a => At(b, a).Number));
            Assert.Equal([CellValue.True, CellValue.False, ErrorCode.NA, ErrorCode.Div0], new[] { "A3", "B3", "C3", "D3" }.Select(a => At(b, a)));
            Assert.Equal(["plain", Accents, "közös", Accents], new[] { "A4", "B4", "A5", "B5" }.Select(a => At(b, a).Text));
            Assert.True(At(b, "B6").IsEmpty);
            Assert.Equal(new Rgb(0xFFFF00), LookAt(b, "B6").Fill);
            Assert.Null(LookAt(b, "A6").Fill);
        }
        Assert.True(book.IsOld);
        Assert.Empty(book.Lost);
        Assert.False(book.History.IsDirty);
    }

    [Fact]
    public void LongTextsGoOverTheEndsOfRecords()
    {
        var random = new Random(3);
        var texts = Enumerable.Range(0, 300).Select(i => (string.Concat(Enumerable.Range(0, random.Next(0, 400)).Select(_ => (char)(random.Next(12) == 0 ? random.Next(0x100, 0x180) : random.Next(33, 127)))),
            i % 7 == 3 ? new[] { (0, 0), (5, 5), (9, 0) } : [])).ToList();
        texts.Add((new string('é', 20_000) + new string('ő', 12_000), []));
        foreach (var most in new[] { 8224, 512, 97 })
        {
            var sample = new OldSample { CommonTexts = Texts(texts, most) }.Add("Szövegek", [.. texts.Select((_, i) => Of(0xFD, S(i), S(0), S(15), i))]);
            sample.Fonts.Add(Font("Arial", weight: 700));
            var book = Open(sample);
            Assert.Empty(book.Lost);
            Assert.All(texts.Select((t, i) => (t.Item1, i)), x => Assert.Equal(x.Item1, book.Sheets[0].ValueAt(x.i, 0).Text));
            Assert.NotNull(book.Sheets[0].Cells.Get(Enumerable.Range(0, 300).First(i => i % 7 == 3 && texts[i].Item1.Length > 9), 0)!.Extra?.Rich);
        }
    }

    [Fact]
    public void RowsAndColumns()
    {
        var sample = new OldSample().Add("Méretek", Of(0x55, S(9)), Of(0x225, S(0), S(300)), Of(0x7D, S(1), S(2), S(20 * 256), S(15), S(2), S(0)), Of(0x7D, S(4), S(4), S(2560), S(15), S(1 | 0x1200), S(0)), Of(0x7D, S(200), S(255), S(0), S(15), S(1), S(0)),
            Of(0x208, S(0), S(0), S(1), S(600), S(0), S(0), S(0x140), S(15)), Of(0x208, S(1), S(0), S(1), S(300), S(0), S(0), S(0x122), S(15)), Of(0x208, S(2), S(0), S(1), S(300), S(0), S(0), S(0x180), S(16)),
            Number(0, 0, 1), Number(3, 0, 4), Of(0xE5, S(2), S(4), S(6), S(0), S(1), S(5), S(7), S(1), S(2)), Of(0x81, S(0x0401)));
        sample.Looks.Add(Look(align: 2));
        foreach (var book in (Workbook[])[Open(sample), Again(Open(sample))])
        {
            var s = book.Sheets[0];
            Assert.Equal(20, s.ColumnAt(1)!.Width);
            Assert.True(s.ColumnAt(2)!.CustomWidth);
            Assert.True(s.ColumnAt(4)!.Hidden);
            Assert.Equal(2, s.ColumnAt(4)!.Outline);
            // What is hidden to the end stays hidden to the end.
            Assert.True(s.ColumnAt(A1.MaxCols - 1)!.Hidden);
            Assert.Equal((30, true), (s.Cells.Props(0).Height, s.Cells.Props(0).CustomHeight));
            Assert.True(s.Cells.Props(1) is { Hidden: true, Outline: 2 });
            Assert.Equal(HAlign.Center, s.LookAt(2, 5).HAlign);
            // Two merged areas that overlap would be a damaged file.
            Assert.Equal([Calc.Range("A5:B7")], s.Merges);
        }
    }

    // ---- Formulas ----

    private sealed class Names : IOldNames
    {
        public string? Name(int number) => number switch { 1 => "Rate", 2 => "_xlfn.IFERROR", 3 => "_xlfn.STDEV.S", 4 => "_xlfn.FUTURE", 5 => "MyMacro", _ => null };

        public string? Sheets(int number) => number switch { 0 => "First!", 1 => "'It''s two'!", 2 => "First:Last!", 3 => "[1]Other!", _ => null };

        public string? NameElsewhere(int sheets, int number) => number == 1 ? "EDATE" : null;
    }

    private static string? Say(byte[] tokens, byte[]? more = null, OldPlace place = OldPlace.Cell, int row = 0, int col = 0) => new OldFormula(tokens, more ?? [], new Names(), place).Text(row, col);

    private static byte[] Ref(int row, int col, bool a = true, bool b = true) => Raw(B(0x44), Place(row, col, a, b));

    private static byte[] Range(int r1, int c1, int r2, int c2, bool isRelative = true) => Raw(B(0x25), S(r1), S(r2), S(c1 | (isRelative ? 0xC000 : 0)), S(c2 | (isRelative ? 0xC000 : 0)));

    private static byte[] Int(int v) => Raw(B(0x1E), S(v));

    private static byte[] Call(int function, int count) => Raw(B(0x42), B(count), S(function));

    [Fact]
    public void WhatFormulasAreMadeOf()
    {
        byte[] a1 = Ref(0, 0), b1 = Ref(0, 1);
        (string, byte[])[] all =
        [
            ("A1+B1", [.. a1, .. b1, 3]), ("A1-B1", [.. a1, .. b1, 4]), ("A1*B1", [.. a1, .. b1, 5]), ("A1/B1", [.. a1, .. b1, 6]), ("A1^B1", [.. a1, .. b1, 7]), ("A1&B1", [.. a1, .. b1, 8]), ("A1<B1", [.. a1, .. b1, 9]), ("A1<=B1", [.. a1, .. b1, 10]),
            ("A1=B1", [.. a1, .. b1, 11]), ("A1>=B1", [.. a1, .. b1, 12]), ("A1>B1", [.. a1, .. b1, 13]), ("A1<>B1", [.. a1, .. b1, 14]), ("A1 B1", [.. a1, .. b1, 15]), ("A1,B1", [.. a1, .. b1, 16]), ("A1:B1", [.. a1, .. b1, 17]),
            ("+A1", [.. a1, 18]), ("-A1", [.. a1, 19]), ("A1%", [.. a1, 20]), ("(A1)", [.. a1, 21]), ("$A$1", Ref(0, 0, false, false)), ("$A1", Ref(0, 0, true, false)), ("A$1", Ref(0, 0, false)), ("IV65536", Ref(65535, 255)),
            ("\"say \"\"hi\"\"\"", Raw(B(0x17), Short("say \"hi\""))), ("\"ő\"", Raw(B(0x17), Short("ő"))), ("TRUE", [0x1D, 1]), ("FALSE", [0x1D, 0]), ("#N/A", [0x1C, 0x2A]), ("#DIV/0!", [0x1C, 7]), ("65535", Int(65535)), ("1E+100", Raw(B(0x1F), 1e100)), ("0.1", Raw(B(0x1F), 0.1)),
            ("SUM(A1,B1)", [.. a1, .. b1, .. Call(4, 2)]), ("PI()", Raw(B(0x41), S(19))), ("MID(A1,2,3)", [.. a1, .. Int(2), .. Int(3), 0x41, 31, 0]), ("SUM(A1)", [.. a1, 0x19, 0x10, 0, 0]), ("IF(A1,,B1)", [.. a1, 0x16, .. b1, .. Call(1, 3)]), ("TODAY()", Raw(B(0x19), B(1), S(0), B(0x41), S(221))),
            ("CHOOSE(A1,1,2)", [.. a1, 0x19, 4, 2, 0, 1, 0, 2, 0, 3, 0, .. Int(1), 0x19, 8, 9, 0, .. Int(2), .. Call(100, 3)]),
            ("A1:C3", Range(0, 0, 2, 2)), ("$A$1:$C$3", Range(0, 0, 2, 2, false)), ("A:B", Range(0, 0, 65535, 1)), ("$A:$B", Range(0, 0, 65535, 1, false)), ("2:5", Range(1, 0, 4, 255)), ("$2:$5", Range(1, 0, 4, 255, false)), ("A:XFD", Range(0, 0, 65535, 255)),
            ("Rate*2", Raw(B(0x43), S(1), S(0), Int(2), B(5))), ("IFERROR(A1,0)", Raw(B(0x23), S(2), S(0), a1, Int(0), Call(255, 3))), ("_xlfn.STDEV.S(A1)", Raw(B(0x23), S(3), S(0), a1, Call(255, 2))), ("_xlfn.FUTURE()", Raw(B(0x23), S(4), S(0), Call(255, 1))), ("MyMacro(A1)", Raw(B(0x23), S(5), S(0), a1, Call(255, 2))),
            ("EDATE(A1,1)", Raw(B(0x39), S(0), S(1), S(0), a1, Int(1), Call(255, 3))), ("First!A1", Raw(B(0x5A), S(0), Place(0, 0))), ("'It''s two'!$B$2", Raw(B(0x3A), S(1), Place(1, 1, false, false))), ("SUM(First:Last!A1:B2)", Raw(B(0x3B), S(2), S(0), S(1), S(0xC000), S(0xC001), Call(4, 1))),
            ("[1]Other!C3", Raw(B(0x3A), S(3), Place(2, 2))), ("#REF!", Raw(B(0x3A), S(9), Place(2, 2))), ("First!#REF!", Raw(B(0x3C), S(0), 0)), ("#REF!", Raw(B(0x2A), 0)), ("#REF!", Raw(B(0x2B), 0, 0)), ("A1 +B1", [.. a1, .. b1, 0x19, 0x40, 0, 1, 3]), ("( A1)", [.. a1, 0x19, 0x40, 2, 0, 0x15]),
            // Wrapped expressions whose cells were worked out beforehand.
            ("SUM((A1,B1))", Raw(B(0x29), S(11), a1, b1, B(16), B(21), Call(4, 1))),
        ];
        Assert.All(all, x => Assert.Equal(x.Item1 is "( A1)" ? "(A1)" : x.Item1, Say(x.Item2)?.Replace("( A1)", "(A1)")));
        // Each of them is one this program understands, too.
        Assert.All(all.Where(x => !x.Item1.Contains("FUTURE") && x.Item1 != "A1,B1"), x => Assert.True(Parser.TryParse(x.Item1, FormulaSyntax.InFile, 0, 0, out _), x.Item1));
    }

    [Fact]
    public void ArraysInFormulas()
    {
        var array = Raw(B(0x60), 0, S(0), B(0));
        Assert.Equal("{1,2;3,4}", Say(array, Raw(B(1), S(1), B(1), 1.0, B(1), 2.0, B(1), 3.0, B(1), 4.0)));
        Assert.Equal("{\"a\",TRUE,#N/A,-1.5}", Say(array, Raw(B(3), S(0), B(2), Text("a"), B(4), 1.0 is var _ ? Raw(B(1), new byte[7]) : [], B(0x10), Raw(B(0x2A), new byte[7]), B(1), -1.5)));
        // Two of them follow each other behind the tokens; the cells of a reference stand between.
        Assert.Equal("{1}+{2}", Say([.. array, 0x26, 0, 0, 0, 0, 0, 0, .. array, 3], Raw(B(0), S(0), B(1), 1.0, S(1), 0, 0, B(0), S(0), B(1), 2.0)));
        Assert.Null(Say(array, [1, 0]));
        Assert.Null(Say(array, Raw(B(255), S(65535), new byte[90_000])));
    }

    [Fact]
    public void FormulasThatAreSharedOrAreNames()
    {
        byte[] Away(int row, int col) => Raw(B(0x4C), Place(row, col));
        Assert.Equal("B5", Say(Away(0, -1 & 0xFF), place: OldPlace.Shared, row: 4, col: 2));
        Assert.Equal("D4", Say(Away(-1 & 0xFFFF, 1), place: OldPlace.Shared, row: 4, col: 2));
        Assert.Equal("$B$9", Say(Raw(B(0x4C), Place(8, 1, false, false)), place: OldPlace.Shared, row: 4, col: 2));
        // Over the edge it comes round, as it did in the old program.
        Assert.Equal("IV5", Say(Away(0, -1 & 0xFF), place: OldPlace.Shared, row: 4, col: 0));
        var formula = new OldFormula(Away(-1 & 0xFFFF, 0), [], new Names(), OldPlace.Shared);
        Assert.Equal("A5", formula.Text(5, 0));
        Assert.True(formula.Fits(5, 0, 9, 0));
        Assert.False(formula.Fits(5, 0, 0, 0));
        // In a name a relative reference is counted from A1; the cell to the left of it is the last one of the row.
        Assert.Equal("First!XFD1", Say(Raw(B(0x3A), S(0), Place(0, 255)), place: OldPlace.Name));
        Assert.Equal("First!A1048576", Say(Raw(B(0x3A), S(0), Place(65535, 0)), place: OldPlace.Name));
        Assert.Equal("First!B2", Say(Raw(B(0x3A), S(0), Place(1, 1)), place: OldPlace.Name));
        Assert.Equal("First!$IV$65536", Say(Raw(B(0x3A), S(0), Place(65535, 255, false, false)), place: OldPlace.Name));
    }

    [Theory]
    [InlineData(new byte[0])]
    [InlineData(new byte[] { 3 })]
    [InlineData(new byte[] { 0x1E, 1 })]
    [InlineData(new byte[] { 0x1E, 1, 0, 0x1E, 2, 0 })]
    [InlineData(new byte[] { 0x17, 200, 0, 65 })]
    [InlineData(new byte[] { 0x18, 1, 0, 0, 0, 0 })]
    [InlineData(new byte[] { 0x41, 255, 255 })]
    [InlineData(new byte[] { 0x42, 0, 255, 0 })]
    [InlineData(new byte[] { 0x42, 5, 4, 0 })]
    [InlineData(new byte[] { 0x23, 99, 0, 0, 0 })]
    [InlineData(new byte[] { 0x1C, 99 })]
    [InlineData(new byte[] { 0x26, 0, 0, 0, 0, 0, 0, 0x1E, 1, 0 })]
    [InlineData(new byte[] { 1, 0, 0, 0, 0 })]
    public void BrokenFormulasAreNone(byte[] tokens) => Assert.Null(Say(tokens));

    [Fact]
    public void HugeFormulasTakeNoTime()
    {
        // Each step doubles nothing, but adds to an ever longer text.
        byte[] deep = [.. Int(1), .. Enumerable.Repeat((byte)0x15, 8000)];
        Assert.Null(Say(deep));
        byte[] wide = [.. Int(1), .. Enumerable.Range(0, 2000).SelectMany(_ => (byte[])[.. Int(9), 3])];
        Assert.Equal(4001, Say(wide)!.Length);
        Assert.Null(Say([.. Int(1), .. new byte[70_000]]));
        var random = new Random(11);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < 20_000; i++)
        {
            var tokens = new byte[random.Next(1, 60)];
            random.NextBytes(tokens);
            var more = new byte[random.Next(40)];
            random.NextBytes(more);
            _ = Say(tokens, more, (OldPlace)random.Next(3), random.Next(65536), random.Next(256));
        }
        Assert.True(clock.Elapsed.TotalSeconds < 20, clock.Elapsed.ToString());
    }

    [Fact]
    public void FunctionsAreKnown()
    {
        // Those that have a number in an old file and none here are for languages of the far east, or need another program.
        string[] missing = [.. OldFunctions.Names.Where(n => FunctionTable.Find(n, false) is null).Order(StringComparer.Ordinal)];
        Assert.DoesNotContain(missing, n => n is "SUM" or "VLOOKUP" or "SUMPRODUCT" or "INDIRECT" or "SUBTOTAL");
        Assert.True(missing.Length < 100, string.Join(" ", missing));
        for (var i = 0; i < 500; i++)
        {
            if (OldFunctions.Find(i) is { Count: >= 0 } f && FunctionTable.Find(f.Name, false) is { } known)
            {
                Assert.True(f.Count >= known.Min && f.Count <= known.Max, $"{f.Name}: {f.Count}");
            }
        }
        Assert.Equal("EDATE", OldFunctions.AddInName("KALK.DÁTUM"));
        Assert.Equal("NETWORKDAYS", OldFunctions.AddInName("NETWORKDAYS"));
        Assert.Equal("SOMETHING", OldFunctions.AddInName("SOMETHING"));
    }

    [Fact]
    public void FormulasInCells()
    {
        var sum = Raw(B(0x25), S(0), S(2), S(0xC000), S(0xC000), Call(4, 1));
        var sample = new OldSample().Add("Adatok", Number(0, 0, 1), Number(1, 0, 2), Number(2, 0, 4),
            Formula(3, 0, sum, 7.0), Formula(4, 0, [.. Ref(0, 0), 0x1D, 1, 8], null), Of(0x207, Text("1IGAZ")), Formula(5, 0, [0x1D, 1], true), Formula(6, 0, [0x1C, 7], B(7)), Formula(7, 0, Raw(B(0x17), Short("")), null),
            // One formula for three cells, one for four at once, and a table of values.
            Formula(0, 1, Raw(B(1), S(0), S(1)), 2.0), Of(0x4BC, S(0), S(2), B(1), B(1), B(0), B(3), S(9), Raw(B(0x4C), Place(0, 255)), Int(2), B(5)), Formula(1, 1, Raw(B(1), S(0), S(1)), 4.0), Formula(2, 1, Raw(B(1), S(0), S(1)), 8.0),
            Formula(0, 3, Raw(B(1), S(0), S(3)), 2.0), Of(0x221, S(0), S(1), B(3), B(4), S(0), 0, S(13), Range(0, 0, 1, 1), Int(2), B(5)), Formula(0, 4, Raw(B(1), S(0), S(3)), 4.0), Formula(1, 3, Raw(B(1), S(0), S(3)), 4.0), Formula(1, 4, Raw(B(1), S(0), S(3)), 8.0),
            Formula(9, 1, Raw(B(2), S(9), S(1)), 5.0), Of(0x236, S(9), S(10), B(1), B(1), S(0), S(0), S(0), S(0), S(0)), Formula(10, 1, Raw(B(2), S(9), S(1)), 6.0),
            // This one cannot be said: its result stays.
            Formula(12, 0, [0x18, 1, 0, 0, 0, 0], 99.0));
        var book = Open(sample);
        Assert.Equal(["formulas"], book.Lost);
        Assert.Equal(1, book.LostFormulas);
        foreach (var b in (Workbook[])[book, Again(book)])
        {
            Assert.Equal("SUM(A1:A3)", FormulaAt(b, "A4"));
            Assert.Equal(["1IGAZ", ""], new[] { "A5", "A8" }.Select(a => At(b, a).Text));
            Assert.Equal((CellValue.True, ErrorCode.Div0), (At(b, "A6"), At(b, "A7")));
            Assert.Equal(["A1*2", "A2*2", "A3*2"], new[] { "B1", "B2", "B3" }.Select(a => FormulaAt(b, a)));
            Assert.Equal(FormulaKind.Array, b.Sheets[0].Cells.Get(0, 3)!.Formula!.Kind);
            Assert.Equal("A1:B2*2", FormulaAt(b, "D1"));
            Assert.Equal(8, At(b, "E2").Number);
            Assert.Null(FormulaAt(b, "E2"));
            Assert.Equal(FormulaKind.DataTable, b.Sheets[0].Cells.Get(9, 1)!.Formula!.Kind);
            Assert.Equal([5, 6, 99], new[] { "B10", "B11", "A13" }.Select(a => At(b, a).Number));
            Assert.Null(FormulaAt(b, "A13"));
        }
        // It goes on being worked out.
        new Editor(book).SetInput(book.Sheets[0], 0, 0, "10");
        Assert.Equal((16, 20, 20), (At(book, "A4").Number, At(book, "B1").Number, At(book, "D1").Number));
    }

    [Fact]
    public void NamesAndOtherWorkbooks()
    {
        var sample = new OldSample().Add("Adatok", Number(0, 0, 5), Formula(1, 0, Raw(B(0x43), S(1), S(0), Int(2), B(5)), 10.0), Formula(2, 0, Raw(B(0x5A), S(3), Place(0, 0)), 3.0), Formula(3, 0, Raw(B(0x59), S(3), S(1), S(0)), 4.0), Formula(4, 0, Raw(B(0x59), S(4), S(1), S(0), Ref(0, 0), Int(1), Call(255, 3)), 36.0))
            .Add("Más lap", Number(0, 0, 6));
        sample.Globals.AddRange(
        [
            Of(0x1AE, S(2), S(0x0401)), Of(0x1AE, S(2), S(8), Letters("\x1p\x3t.xls"), Text("Ott"), Text("A másik")), Of(0x23, S(0), S(0), S(0), Short("Kulcs"), S(9), B(0x3A), S(0), S(0), S(4), S(1)),
            Of(0x59, S(1), S(0)), Of(0x5A, B(1), B(0), S(0), B(1), 3.0, B(2), Text("három")), Of(0x1AE, S(1), S(0x3A01)), Of(0x23, S(0), S(0), S(0), Short("KALK.DÁTUM"), S(2), B(0x1C), B(0x17)),
            Of(0x17, S(5), Raw(S(0), S(0), S(0)), Raw(S(0), S(1), S(1)), Raw(S(0), S(-2), S(-2)), Raw(S(1), S(0), S(0)), Raw(S(2), S(-2), S(-2))),
            Name("Ár", Raw(B(0x3A), S(0), Place(0, 0, false, false))), Name("\x6", Raw(B(0x3B), S(1), S(0), S(9), S(0), S(3)), sheet: 2, flags: 0x20), Name("Makró", [0x1C, 0x1D], flags: 0x0E), Name("_xlfn.IFERROR", [0x1C, 0x1D], flags: 1), Name("Titkos", Raw(B(0x1E), S(7)), flags: 1),
        ]);
        var book = Open(sample);
        Assert.Empty(book.Lost);
        Assert.Equal(["externalLinks"], book.Notices);
        foreach (var b in (Workbook[])[book, Again(book)])
        {
            Assert.Equal(["Ár", "_xlnm.Print_Area", "Titkos"], b.Names.Select(n => n.Name));
            Assert.Equal(("Adatok!$A$1", "'Más lap'!$A$1:$D$10", true), (b.Names[0].Text, b.Names[1].Text, b.Names[2].IsHidden));
            Assert.Equal("Más lap", b.Names[1].Scope!.Name);
            Assert.Equal(["Ár*2", "[1]Ott!A1", "[1]!Kulcs", "EDATE(A1,1)"], new[] { "A2", "A3", "A4", "A5" }.Select(a => FormulaAt(b, a)));
        }
        var link = book.Package!.Xml("xl/externalLinks/externalLink1.xml")!;
        Assert.Contains(@"p/t.xls", book.Package.Rels("xl/externalLinks/externalLink1.xml")[0].Target);
        Assert.Contains("refersTo=\"=Ott!$B$5\"", link.ToString().Replace("'Ott'", "Ott"));
        Assert.Contains("három", link.ToString());
    }

    [Theory]
    [InlineData("\x1\x1" + "C\x2x", @"C:\\x")]
    [InlineData("\x1\x1@server\x3share\x3" + "book.xls", @"\\server\share\book.xls")]
    [InlineData("\x1\x4\x4one\x3two.xls", @"..\..\one\two.xls")]
    [InlineData("\x1\x5\x15http://e.hu/a.xls", "http://e.hu/a.xls")]
    [InlineData("other.xls", "other.xls")]
    [InlineData("Excel\x3topic", null)]
    [InlineData(" ", null)]
    [InlineData("", null)]
    public void PathsOfOtherWorkbooks(string path, string? expected) => Assert.Equal(expected, OldBook.PathOf(path));

    // ---- Looks ----

    [Fact]
    public void LooksOfCells()
    {
        var sample = new OldSample();
        sample.Fonts.AddRange([Font("Courier New", 14, flags: 2 | 8, color: 10, weight: 700, underline: 2)]);
        sample.Looks.AddRange(
        [
            Look(font: 5, format: 164, align: 2 | 8 | 0x10, turn: 45, indent: 0, fill: 0x0D | (64 << 7), border2: 1u << 26), Look(align: 1 | 0x20, indent: 2), Look(border1: 1 | (2 << 4) | (5 << 8) | (6 << 12) | (10u << 16) | (12u << 23), border2: 11 | (13 << 7)),
            Look(format: 14, align: 0x20), Look(align: 0x20, turn: 255, indent: 0x10, flags: 0), Look(align: 0x20, fill: 10 | (9 << 7), border2: 4u << 26), Look(format: 9), Look(fill: 8 | (64 << 7), border2: 1u << 26),
        ]);
        sample.Globals.AddRange([Of(0x41E, S(164), Text("#,##0.0\\ \"Ft\"")), Of(0x92, S(56), Enumerable.Range(0, 56).SelectMany(i => i == 0 ? Raw(B(0x12), B(0x34), B(0x56), B(0)) : OldPalette(i)).ToArray())]);
        sample.Add("Formák", [.. Enumerable.Range(0, 8).Select(i => Number(i, 0, 1234.5, 16 + i))]);
        foreach (var book in (Workbook[])[Open(sample), Again(Open(sample))])
        {
            var a = LookAt(book, "A1");
            Assert.Equal(("Courier New", 14.0, true, true, true, Underline.Double, new Rgb(0xFF0000), new Rgb(0xFFFF00)), (a.FontName, a.FontSize, a.Bold, a.Italic, a.Strike, a.Underline, a.Color!.Value, a.Fill!.Value));
            Assert.Equal((HAlign.Center, VAlign.Center, true, 45, "#,##0.0\\ \"Ft\""), (a.HAlign, a.VAlign, a.Wrap, a.Rotation, a.Format));
            Assert.Equal((HAlign.Left, 2), (LookAt(book, "A2").HAlign, LookAt(book, "A2").Indent));
            var c = LookAt(book, "A3");
            Assert.Equal((LineStyle.Thin, LineStyle.Medium, LineStyle.Thick, LineStyle.Double), (c.Left.Style, c.Right.Style, c.Top.Style, c.Bottom.Style));
            Assert.Equal((new Rgb(0xFF0000), new Rgb(0x0000FF), new Rgb(0x00FF00), new Rgb(0xFFFF00)), (c.Left.Color!.Value, c.Right.Color!.Value, c.Top.Color!.Value, c.Bottom.Color!.Value));
            Assert.Equal(14, LookAt(book, "A4").FormatId);
            Assert.True(LookAt(book, "A5") is { Rotation: 255, Shrink: true, Locked: false });
            Assert.Equal("0%", LookAt(book, "A7").Format);
            // A colour the workbook has changed for itself.
            Assert.Equal(new Rgb(0x123456), LookAt(book, "A8").Fill);
            Assert.Equal(("Arial", 10.0), (book.Styles[0].FontName, book.Styles[0].FontSize));
        }

        static byte[] OldPalette(int i) => new Palette().Read(new System.Xml.Linq.XElement("color", new System.Xml.Linq.XAttribute("indexed", i + 8))) is { } c ? [c.R, c.G, c.B, 0] : [];
    }

    [Fact]
    public void NewColorsCountOnlyWhileTheyFit()
    {
        // Excel 2007 notes the exact colour beside the old one, with a sum over all formats. After an older program has changed something it is out of date.
        foreach (var isGood in new[] { true, false })
        {
            var sample = new OldSample();
            sample.Looks.Add(Look(fill: 10 | (64 << 7), border2: 1u << 26));
            var bytes = Enumerable.Range(0, 15).SelectMany(_ => Raw(S(0), S(0), S(0xFFF5), B(0x20), B(0), B(0), B(0), 0, 0, S(0x20C0))).Concat(Look().Data).Concat(sample.Looks[0].Data).ToArray();
            sample.Globals.AddRange([Of(0x87C, S(0x87C), new byte[12], S(17), OldLook.Sum(bytes, 0) + (isGood ? 0u : 1u)), Of(0x87D, S(0x87D), new byte[12], S(16), S(0), S(1), S(4), S(20), S(2), S(0), 0x00030201, new byte[8])]);
            sample.Add("Szín", Number(0, 0, 1, 16));
            Assert.Equal(new Rgb(isGood ? 0x010203 : 0xFF0000), LookAt(Open(sample), "A1").Fill);
        }
    }

    // ---- What else is on a sheet ----

    [Fact]
    public void ViewsPagesAndProtection()
    {
        var sample = new OldSample().Add("Lap", Of(0x0D, S(0)), Of(0x2A, S(1)), Of(0x2B, S(1)), Of(0x81, S(0x100 | 0x401)), Of(0x1B, S(1), S(10), S(0), S(255)), Of(0x1A, S(1), S(3), S(0), S(65535)), Of(0x14, Text("&CFejléc ő")), Of(0x15, Text("&P / &N")), Of(0x83, S(1)), Of(0x84, S(0)),
            Of(0x26, 0.5), Of(0x27, 0.25), Of(0x28, 1.5), Of(0x29, 1.25), Of(0xA1, S(8), S(80), S(3), S(1), S(2), S(0x80 | 1), S(600), S(600), 0.3, 0.4, S(2)), Of(0x12, S(1)), Of(0x63, S(1)), Of(0x13, S(0xABCD)),
            Number(0, 0, 1), Of(0x23E, S(0x6B4 | 8 | 0x100), S(0), S(0), S(64), S(0), S(0), S(0), 0), Of(0xA0, S(3), S(2)), Of(0x41, S(1), S(2), S(5), S(4), B(0)), Of(0x1D, B(3), S(0), S(0), S(0), S(1), S(0), S(0), B(0), B(0)), Of(0x1D, B(0), S(6), S(5), S(0), S(1), S(6), S(7), B(5), B(6)),
            Of(0x862, S(0x862), new byte[10], 0x14, 12), Of(0x867, S(0x867), new byte[10], S(2), B(1), -1, 0x4400 | 4 | 0x800)).Add("Rejtett", Number(0, 0, 1)).Add("Nagyon rejtett");
        sample.Pages[1] = sample.Pages[1] with { State = 1 };
        sample.Pages[2] = sample.Pages[2] with { State = 2 };
        sample.Globals.AddRange([Of(0x12, S(1)), Of(0x13, S(0x1234)), Of(0x22, S(1))]);
        var book = Open(sample);
        Assert.Equal([SheetState.Visible, SheetState.Hidden, SheetState.VeryHidden], book.Sheets.Select(s => s.State));
        Assert.True(book.Date1904);
        Assert.Empty(book.Lost);
        Again(book);
        var x = book.Sheets[0].Xml.ToString();
        Assert.All((string[])["showGridLines=\"0\"", "zoomScale=\"150\"", "xSplit=\"1\"", "ySplit=\"2\"", "topLeftCell=\"E6\"", "state=\"frozen\"", "activeCell=\"F7\"", "sqref=\"F7:G8\"", "headings=\"1\"", "gridLines=\"1\"", "horizontalCentered=\"1\"", "fitToPage=\"1\"", "&amp;CFejléc ő", "&amp;P / &amp;N",
            "left=\"0.5\"", "right=\"0.25\"", "top=\"1.5\"", "bottom=\"1.25\"", "header=\"0.3\"", "footer=\"0.4\"", "paperSize=\"8\"", "scale=\"80\"", "orientation=\"landscape\"", "pageOrder=\"overThenDown\"", "fitToHeight=\"2\"", "firstPageNumber=\"3\"", "copies=\"2\"", "id=\"10\"", "max=\"16383\"", "max=\"1048575\"",
            "password=\"ABCD\"", "objects=\"1\"", "formatCells=\"0\"", "sort=\"0\"", "tabColor"], t => Assert.Contains(t, x));
        Assert.DoesNotContain("verticalCentered", x);
        Assert.DoesNotContain("selectLockedCells", x);
        var w = book.Package!.Xml("xl/workbook.xml")!.ToString();
        Assert.Contains("lockStructure=\"1\"", w);
        Assert.Contains("workbookPassword=\"1234\"", w);
        Assert.Contains("calcMode=\"manual\"", w);
        Assert.NotNull(new Editor(book).Refusal(book.Sheets[0], Area.Of(0, 0)));
    }

    [Fact]
    public void NotesAndLinks()
    {
        byte[] Wide(string s) => Raw(s.Length + 1, Encoding.Unicode.GetBytes(s + "\0"));
        byte[] web = new Guid("79EAC9E0-BAF9-11CE-8C82-00AA004BA90B").ToByteArray(), file = new Guid("00000303-0000-0000-C000-000000000046").ToByteArray();
        Rec Link(int row, uint flags, params object[] rest) => Of(0x1B8, S(row), S(row), S(0), S(0), web, 2, flags, Raw(rest));
        var address = Encoding.Unicode.GetBytes("https://example.org/a b?x=1&y=2\0");
        var (plain, exact) = (Encoding.Latin1.GetBytes("C:\\mappa\\Ar.xls\0"), Encoding.Unicode.GetBytes("C:\\mappa\\Ár ő.xls"));
        var sample = new OldSample().Add("Lap", Number(0, 0, 1),
            Of(0x5D, S(0x15), S(0x12), S(0x19), S(1), S(0x4011), new byte[12], 0), Of(0x1B6, S(0x212), S(0), new byte[6], S(14), S(16), 0), Of(0x3C, Letters("Jegyzet, két ő")), Of(0x3C, S(0), S(5), 0, S(14), S(0), 0),
            Of(0x5D, S(0x15), S(0x12), S(0x19), S(2), S(0x4011), new byte[12], 0), Of(0x1B6, S(0x212), S(0), new byte[6], S(5), S(16), 0), Of(0x3C, Letters("maxxx")), Of(0x3C, S(0), S(0), 0, S(5), S(0), 0),
            Of(0x1C, S(0), S(0), S(0), S(1), Text("Szerző")), Of(0x1C, S(3), S(2), S(2), S(2), Text("")),
            Link(0, 0x03, web, address.Length, address), Of(0x800, S(0x800), S(0), S(0), S(0), S(0), Encoding.Unicode.GetBytes("súgó\0")), Link(1, 0x1C, Wide("felirat"), Wide("'Lap'!B2")), Link(2, 0x0B, web, address.Length, address, Wide("rész")),
            Link(3, 0x01, file, S(0), plain.Length, plain, S(0xFFFF), S(0xDEAD), new byte[20], exact.Length + 6, exact.Length, S(3), exact), Link(4, 0x103, Wide(@"\\szerver\mappa")), Link(5, 0x01, new byte[16]));
        sample.Fonts.Add(Font("Arial", weight: 700));
        var book = Open(sample);
        Assert.Equal(["links"], book.Lost);
        foreach (var b in (Workbook[])[book, Again(book)])
        {
            var s = b.Sheets[0];
            Assert.Equal([("A1", "Szerző", "Jegyzet, két ő"), ("C4", "", "maxxx")], s.Notes.All.Select(n => (n.At.ToString(), n.Author, n.Text)));
            Assert.Equal(("https://example.org/a%20b?x=1&y=2", null, "súgó"), (s.Links.At(0, 0)!.Address, s.Links.At(0, 0)!.Place, s.Links.At(0, 0)!.Tip));
            Assert.Equal((null, "'Lap'!B2"), (s.Links.At(1, 0)!.Address, s.Links.At(1, 0)!.Place));
            Assert.Equal("rész", s.Links.At(2, 0)!.Place);
            Assert.Equal(["file:///C:\\mappa\\Ár%20ő.xls", @"file:///\\szerver\mappa"], new[] { 3, 4 }.Select(r => s.Links.At(r, 0)!.Address));
            Assert.Null(s.Links.At(5, 0));
        }
        // The first one is seen only when the mouse is over it, the second one always.
        var vml = Encoding.UTF8.GetString(book.Package!.Bytes("xl/drawings/vmlDrawing1.vml")!);
        Assert.Equal((1, 1), (vml.Split("visibility:hidden").Length - 1, vml.Split("<x:Visible/>").Length - 1));
    }

    [Fact]
    public void RulesAndChecks()
    {
        var blue = Raw(0x04000000 | 0x003FFFFF, S(0x8002), new byte[64], -1, 0, S(700), S(0xFFFF), B(0xFF), B(0), B(0), B(0), 12, 0, -4, 1, 1, 0, 0, 0, 0, S(0));
        var red = Raw(unchecked((int)0xA03BFFFF), S(0x8002), S(0), S(0x40 | (10 << 7)));
        Rec Block(int id, int r1, int r2, int c1, int c2) => Of(0x1B0, S(1), S(id << 1), S(r1), S(r2), S(c1), S(c2), S(1), S(r1), S(r2), S(c1), S(c2));
        byte[] five = Int(5), ten = Int(10), own = [.. Raw(B(0x4C), Place(0, 1)), .. Int(3), 13];
        Rec Check(uint flags, string title, byte[] one, byte[] two, params (int, int, int, int)[] areas) => Of(0x1BE, flags, Text(title), Text("\0"), Text("Üzenet"), Text("\0"), S(one.Length), S(0), one, S(two.Length), S(0), two, S(areas.Length), areas.SelectMany(a => Raw(S(a.Item1), S(a.Item2), S(a.Item3), S(a.Item4))).ToArray());
        var sample = new OldSample().Add("Lap", [.. Enumerable.Range(0, 5).Select(i => Number(i, 0, i * 4)),
            Block(1, 0, 4, 0, 0), Of(0x1B1, B(1), B(1), S(five.Length), S(ten.Length), blue, five, ten), Of(0x1B1, B(1), B(5), S(ten.Length), S(0), red, ten), Block(2, 0, 65535, 2, 2), Of(0x1B1, B(2), B(0), S(own.Length), S(0), red, own),
            Of(0x1B2, S(0), 0, 0, -1, 3), Check(0x000C0183, "Cím", Raw(B(0x17), Short("alma\0körte")), [], (0, 9, 3, 3)), Check(0x000C0101, "\0", Int(1), Int(10), (0, 9, 4, 4), (0, 9, 6, 6)), Check(0x000C0183, "\0", Raw(B(0x17), Short("1,5\02\0a b")), [], (0, 9, 8, 8)), Check(0x00480212, "\0", Raw(B(0x1F), 2.5), [], (0, 65535, 5, 5))]);
        var book = Open(sample);
        Assert.Empty(book.Lost);
        foreach (var b in (Workbook[])[book, Again(book)])
        {
            var s = b.Sheets[0];
            // 8 lies between 5 and 10; 12 and 16 are greater than 10.
            Assert.Equal([(null, null), (null, null), (new Rgb(0x0000FF), null), (null, new Rgb(0xFF0000)), (null, new Rgb(0xFF0000))], Enumerable.Range(0, 5).Select(r => (s.LookAt(r, 0).Color, s.LookAt(r, 0).Fill)));
            Assert.True(s.LookAt(2, 0).Bold);
            Assert.All(s.Rules.All, r => Assert.True(r.IsDrawn));
            Assert.Contains("$C$1:$C$1048576", string.Join(' ', s.Xml.Descendants().SelectMany(e => e.Attributes("sqref")).Select(a => A1.AbsRange(Calc.Range(a.Value.Split(' ')[0])).Replace("$C:$C", "$C$1:$C$1048576"))));
            Assert.Equal("D1>3", (string?)s.Xml.Descendants().First(e => e.Name.LocalName == "cfRule" && (string?)e.Attribute("type") == "expression"));
            var checks = s.Xml.Descendants().Where(e => e.Name.LocalName == "dataValidation").ToList();
            Assert.Equal("\"alma,körte\"", checks[0].Elements().First().Value);
            Assert.Equal(("list", "Cím", "Üzenet", null), ((string?)checks[0].Attribute("type"), (string?)checks[0].Attribute("promptTitle"), (string?)checks[0].Attribute("prompt"), (string?)checks[0].Attribute("errorTitle")));
            Assert.Equal(("whole", "E1:E10 G1:G10", null, "1"), ((string?)checks[1].Attribute("type"), (string?)checks[1].Attribute("sqref"), (string?)checks[1].Attribute("operator"), (string?)checks[1].Attribute("allowBlank")));
            Assert.Equal(("decimal", "warning", "greaterThan", null), ((string?)checks[3].Attribute("type"), (string?)checks[3].Attribute("errorStyle"), (string?)checks[3].Attribute("operator"), (string?)checks[3].Attribute("allowBlank")));
            // A comma inside of an entry does not divide it.
            Assert.Equal(["1,5", "2", "a b"], s.Checks.All.Single(c => c.Covers(0, 8)).Items!);
        }
    }

    [Fact]
    public void FiltersOfAList()
    {
        byte[] Text6(string s, int sign) => Raw(B(6), B(sign), 0, B(s.Length), B(1), S(0));
        byte[] nothing = new byte[10];
        var sample = new OldSample().Add("Lista", Of(0x9B), Of(0x9D, S(3)), Of(0x9E, S(0), S(4), Text6("alma", 2), nothing, Letters("alma")), Of(0x9E, S(1), S(0), Raw(B(4), B(4), 5.0), Raw(B(4), B(1), 9.0)), Of(0x9E, S(2), S(0x10 | 0x20 | (3 << 7)), Raw(B(4), B(6), 1.0), nothing),
            Label(0, 0, "Mi"), Label(0, 1, "Mennyi"), Label(0, 2, "Ár"), Label(1, 0, "alma"), Number(1, 1, 6), Number(1, 2, 3), Of(0x208, S(2), S(0), S(3), S(300), S(0), S(0), S(0x120), S(15)), Label(2, 0, "körte"));
        sample.WithReferences();
        sample.Globals.Add(Name("\xD", Raw(B(0x3B), S(0), S(0), S(2), S(0), S(2)), sheet: 1, flags: 0x21));
        foreach (var book in (Workbook[])[Open(sample), Again(Open(sample))])
        {
            var filter = book.Sheets[0].Element("autoFilter")!;
            Assert.Equal("A1:C3", (string?)filter.Attribute("ref"));
            Assert.Equal(["filters", "customFilters", "top10"], filter.Elements().Select(e => e.Elements().Single().Name.LocalName));
            Assert.Equal("alma", (string?)filter.Descendants().First(e => e.Name.LocalName == "filter").Attribute("val"));
            Assert.Equal("1", (string?)filter.Descendants().First(e => e.Name.LocalName == "customFilters").Attribute("and"));
            Assert.True(book.Sheets[0].Cells.Props(2).Hidden);
        }
    }

    [Fact]
    public void PicturesComeAlongAndShapesAreNamed()
    {
        byte[] Piece(int kind, int instance, int version, params object[] parts) => Raw(parts) is var data ? Raw(S(version | (instance << 4)), S(kind), data.Length, data) : [];
        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");
        var store = Piece(0xF000, 0, 15, Piece(0xF001, 1, 15, Piece(0xF007, 6, 2, B(6), B(6), new byte[16], S(0xFF), png.Length + 25, 1, 0, B(0), B(0), B(0), B(0), Piece(0xF01E, 0x6E0, 0, new byte[16], B(0xFF), png))));
        byte[] Shape(int id, int kind, byte[] about) => Piece(0xF004, 0, 15, Piece(0xF00A, kind, 2, id, 0xA00), about, Piece(0xF010, 0, 0, S(0), S(1), S(512), S(2), S(128), S(3), S(0), S(6), S(0)), Piece(0xF011, 0, 0));
        var name = Encoding.Unicode.GetBytes("Logó\0");
        byte[] pictures = Piece(0xF002, 0, 15, Piece(0xF003, 0, 15, Piece(0xF004, 0, 15, Piece(0xF009, 0, 1, 0, 0, 0, 0), Piece(0xF00A, 0, 2, 1024, 5)), Shape(1025, 75, Piece(0xF00B, 2, 3, S(0x4104), 1, S(0xC380), name.Length, name)), Shape(1026, 1, [])));
        var sample = new OldSample().Add("Képek", Number(0, 0, 1), Of(0xEC, pictures), Of(0x5D, S(0x15), S(0x12), S(8), S(1), S(0x6011), new byte[12], 0), Of(0x5D, S(0x15), S(0x12), S(2), S(2), S(0x6011), new byte[12], 0),
            Of(0x5D, S(0x15), S(0x12), S(5), S(3), S(0x6011), new byte[12], 0), Of(0x809, S(0x600), S(0x20), new byte[12]), Number(9, 9, 99), Of(0x0A), Number(1, 0, 2));
        sample.Globals.Add(Of(0xEB, store));
        var book = Open(sample);
        Assert.Equal(["charts", "shapes"], book.Lost);
        foreach (var b in (Workbook[])[book, Again(book)])
        {
            var d = Assert.Single(Drawing.Of(b.Sheets[0]));
            Assert.Equal((DrawingKind.Picture, "Logó", new CellPos(2, 1), new CellPos(6, 3)), (d.Kind, d.Name, d.From, d.To));
            Assert.Equal(png, d.Image);
            Assert.True(d.FromOffset is { X: > 100_000, Y: > 10_000 });
            // The numbers inside the chart are not cells of the sheet, and those behind it are.
            Assert.True(At(b, "J10").IsEmpty);
            Assert.Equal(2, At(b, "A2").Number);
        }
    }

    /// <summary>A drawing longer than a record goes on behind the objects, and behind the words of the shapes, in records that say nothing about it.</summary>
    [Fact]
    public void ALargeDrawingGoesOnBehindTheObjects()
    {
        byte[] Piece(int kind, int instance, int version, params object[] parts) => Raw(parts) is var data ? Raw(S(version | (instance << 4)), S(kind), data.Length, data) : [];
        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");
        var store = Piece(0xF000, 0, 15, Piece(0xF001, 1, 15, Piece(0xF007, 6, 2, B(6), B(6), new byte[16], S(0xFF), png.Length + 25, 1, 0, B(0), B(0), B(0), B(0), Piece(0xF01E, 0x6E0, 0, new byte[16], B(0xFF), png))));
        byte[] Shape(int id, int kind, byte[] about) => Piece(0xF004, 0, 15, Piece(0xF00A, kind, 2, id, 0xA00), about, Piece(0xF010, 0, 0, S(0), S(1), S(512), S(id - 1024), S(128), S(3), S(0), S(id - 1020), S(0)), Piece(0xF011, 0, 0));
        byte[] Picture(int i) => Shape(1025 + i, 75, Piece(0xF00B, 1, 3, S(0x4104), 1));
        // The third is a note, whose words are followed by the rest as well.
        byte[][] shapes = [Picture(0), Picture(1), Shape(1027, 202, []), Picture(3), Picture(4)];
        var head = Piece(0xF004, 0, 15, Piece(0xF009, 0, 1, 0, 0, 0, 0), Piece(0xF00A, 0, 2, 1024, 5));
        var all = Piece(0xF002, 0, 15, Piece(0xF003, 0, 15, [head, .. shapes]));
        // Cut where Excel and others cut it: before the end of a shape, whose object comes next.
        var first = 16 + head.Length + shapes[0].Length;
        Rec Thing(int kind, int id) => Of(0x5D, S(0x15), S(0x12), S(kind), S(id), S(0x6011), new byte[12], 0);
        var at = first;
        byte[] Part(int i)
        {
            var part = all[at..(at + shapes[i].Length)];
            at += shapes[i].Length;
            return part;
        }
        var sample = new OldSample().Add("Képek", Number(0, 0, 1), Of(0xEC, all[..first]), Thing(8, 1), Of(0x3C, Part(1)), Thing(8, 2), Of(0x3C, Part(2)), Thing(0x19, 3), Of(0x1B6, S(0x212), S(0), new byte[6], S(5), S(16), 0), Of(0x3C, B(0), Encoding.Latin1.GetBytes("Hello")), Of(0x3C, S(0), S(0), 0, S(5), S(0), 0),
            Of(0x3C, Part(3)), Thing(8, 4), Of(0x3C, Part(4)), Thing(8, 5), Of(0x1C, S(0), S(0), S(0), S(3), Text("")), Number(1, 0, 2));
        sample.Globals.Add(Of(0xEB, store));
        var book = Open(sample);
        Assert.Empty(book.Lost);
        Assert.Equal([1, 2, 4, 5], Drawing.Of(book.Sheets[0]).Where(d => d.Kind == DrawingKind.Picture).Select(d => d.From.Row));
        Assert.Equal("Hello", Assert.Single(book.Sheets[0].Notes.All).Text);
        Again(book);
    }

    /// <summary>TAX2010 was a name on the old, smaller sheet; on the new one it is a cell. Excel renames it the same way.</summary>
    [Fact]
    public void NamesThatAreCellsNowGetAnother()
    {
        byte[] Named(int number) => Raw(B(0x23), S(number), S(0));
        var sample = new OldSample().Add("Egy", Number(0, 0, 5), Formula(0, 1, Raw(Named(1), B(0x1E), S(2), B(5)), 10.0), Formula(1, 1, Raw(Named(2), B(0x1E), S(3), B(5)), 15.0), Formula(2, 1, Named(4), 5.0)).WithReferences();
        var a1 = Raw(B(0x3A), S(0), Place(0, 0, false, false));
        sample.Globals.AddRange([Name("TAX2010", a1), Name("VAT1", a1), Name("_VAT1", a1), Name("TAXYEAR", a1)]);
        var book = Open(sample);
        foreach (var b in (Workbook[])[book, Again(book)])
        {
            Assert.Equal(["TAXYEAR", "_TAX2010", "_VAT1", "__VAT1"], b.Names.Select(n => n.Name).Order(StringComparer.Ordinal));
            Assert.Equal(["_TAX2010*2", "__VAT1*3", "TAXYEAR"], new[] { "B1", "B2", "B3" }.Select(a => FormulaAt(b, a)));
            new Editor(b).SetInput(b.Sheets[0], 0, 0, "7");
            Assert.Equal([14.0, 21, 7], new[] { "B1", "B2", "B3" }.Select(a => At(b, a).Number));
        }
    }

    [Fact]
    public void SmallFilesDoNotKeepTheProgramBusy()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        // A shared formula of nothing but blanks before a number: a million letters for every cell.
        var blanks = Raw(Enumerable.Range(0, 4000).Select(_ => (object)Raw(B(0x19), B(0x40), B(0), B(255))).Append(Raw(B(0x1E), S(1))).ToArray());
        var many = new OldSample().Add("Egy", [.. Enumerable.Range(0, 300).SelectMany(i => (Rec[])[Formula(i, 0, Raw(B(1), S(0), S(0)), 1.0), .. i == 0 ? [Of(0x4BC, S(0), S(299), B(0), B(0), B(0), B(44), S(blanks.Length), blanks)] : Array.Empty<Rec>()])]);
        var book = Open(many);
        Assert.Equal(["formulas"], book.Lost);
        Assert.Equal(1, At(book, "A300").Number);
        // Many sheets that are all the same place in the file.
        var sample = new OldSample().Add("Egy", [.. Enumerable.Range(0, 20_000).Select(i => Number(i, 0, i))]).Add("Kettő", Number(0, 0, 1));
        var stream = sample.Stream();
        var entry = 0;
        List<int> starts = [];
        for (var i = 0; i + 4 < stream.Length && starts.Count < 2; i = entry)
        {
            var kind = BitConverter.ToUInt16(stream, i);
            entry = i + 4 + BitConverter.ToUInt16(stream, i + 2);
            if (kind == 0x85)
            {
                starts.Add(i + 4);
            }
        }
        // Two are allowed for, as with a file without its ends; the limit is what all of them read together.
        stream.AsSpan(starts[0], 4).CopyTo(stream.AsSpan(starts[1]));
        Assert.Equal(20_000, OldWorkbook.Read(sample.Boxed(stream), Hu).Sheets[1].Cells.Count);
        var over = new OldBook();
        Assert.Throws<FileOpenException>(() => Enumerable.Range(0, 20).ToList().ForEach(_ => over.HaveRead(stream.Length, stream.Length)));
        Assert.True(clock.Elapsed.TotalSeconds < 20, clock.Elapsed.ToString());
    }

    /// <summary>What does not come along is said; and what is written is what Excel takes.</summary>
    [Fact]
    public void SmallThingsAreNotForgotten()
    {
        Rec List(int id, int flags) => Of(0x5D, S(0x15), S(0x12), S(0x14), S(id), S(flags), new byte[12], 0);
        byte[] Piece(int kind, int instance, int version, params object[] parts) => Raw(parts) is var data ? Raw(S(version | (instance << 4)), S(kind), data.Length, data) : [];
        byte[] Shape(int id) => Piece(0xF004, 0, 15, Piece(0xF00A, 201, 2, id, 0xA00), Piece(0xF010, 0, 0, S(0), S(1), S(0), S(2), S(0), S(3), S(0), S(6), S(0)), Piece(0xF011, 0, 0));
        var drawing = Piece(0xF002, 0, 15, Piece(0xF003, 0, 15, Piece(0xF004, 0, 15, Piece(0xF009, 0, 1, 0, 0, 0, 0), Piece(0xF00A, 0, 2, 1024, 5)), Shape(1025), Shape(1026)));
        // A list somebody has put there, and the arrow of a filter, which is Excel's own.
        var sample = new OldSample().Add("Egy", Label(0, 0, "Név"), Label(1, 0, "Anna"), Of(0x9D, S(1)), Of(0xEC, drawing), List(1, 0x6011), List(2, 0x2101), Of(0x12, S(1)),
            Of(0x868, S(0x868), new byte[10], S(2), new byte[20]), Of(0xA1, S(9), S(100), S(-3), S(1), S(1), S(0x80), S(600), S(600), 0.5, 0.5, S(1)));
        sample.Globals.Add(Of(0x5B, S(1), S(0x1234), S(0)));
        var book = Open(sample);
        Assert.Equal(["controls", "editRanges"], book.Lost);
        var file = XlsxWriter.Write(book);
        PreservationTests.AssertValid(file);
        var package = OoxmlPackage.Read(file);
        var sharing = package.Xml("xl/workbook.xml")!.Elements().Single(e => e.Name.LocalName == "fileSharing");
        Assert.Equal(("1", "1234"), (sharing.Attribute("readOnlyRecommended")?.Value, sharing.Attribute("reservationPassword")?.Value));
        Assert.Null(package.Xml("xl/worksheets/sheet1.xml")!.Descendants().Single(e => e.Name.LocalName == "pageSetup").Attribute("firstPageNumber"));
    }

    /// <summary>The samples of the window test are sound ones.</summary>
    [Fact]
    public void TheSampleOfTheWindowTest()
    {
        var book = Open(CostsWithMacro());
        Assert.Equal(["charts"], book.Lost);
        Assert.Equal(80_000, At(book, "C6").Number);
        Assert.Equal(LineStyle.Double, LookAt(book, "C6").Bottom.Style);
        Assert.NotNull(VbaProject.Of(book));
        Again(book);
    }

    [Fact]
    public void MacrosComeAlong()
    {
        var project = CompoundFile.Read(new VbaSample { Modules = [new("Module1", VbaModuleKind.Standard, VbaSample.Budget)] }.Build());
        var sample = new OldSample().Add("Költségek", Of(0x1BA, Text("Munka1")), Number(0, 0, 1));
        sample.Globals.Add(Of(0x1BA, Text("ThisWorkbook")));
        sample.Others.AddRange(project.Entries.Where(e => !e.IsStorage).Select(e => ("_VBA_PROJECT_CUR/" + e.Path, project.Bytes(e, int.MaxValue, out _))));
        var book = Open(sample);
        Assert.Equal(["macros"], book.Notices);
        Assert.Empty(book.Lost);
        Assert.Contains("HaviÖsszesítő", VbaProject.Of(book)!.Modules.Single(m => m.Name == "Module1").Text);
        Assert.True(XlsxWriter.HasMacros(book));
        var again = Again(book, XlsxKind.MacroWorkbook);
        Assert.Contains("HaviÖsszesítő", VbaProject.Of(again)!.Modules.Single(m => m.Name == "Module1").Text);
        Assert.Equal("Munka1", (string?)again.Sheets[0].Element("sheetPr")!.Attribute("codeName"));
        Assert.False(XlsxWriter.HasMacros(Again(book)));
    }

    [Fact]
    public void WhatHasNoPlaceIsListed()
    {
        var sample = new OldSample().Add("Diagram").Add("Adatok", Of(0xB0, new byte[44]), Of(0xE9, new byte[8]), Of(0x1AD, new byte[8]), Of(0xAE, new byte[8]), Of(0x1AA, new byte[24]), Number(5, 5, 5), Of(0x1AB, S(1)), Formula(0, 0, Raw(B(0x5A), S(2), Place(0, 0)), 3.0), Number(1, 0, 1)).Add("Makrólap");
        sample.Pages[0] = sample.Pages[0] with { Kind = 2 };
        sample.Pages[2] = sample.Pages[2] with { Kind = 1 };
        sample.WithReferences();
        sample.Globals.Add(Name("Oda", Raw(B(0x3A), S(1), Place(0, 0, false, false))));
        sample.Globals.Add(Name("Auto", Raw(B(0x3A), S(2), Place(0, 0, false, false)), sheet: 3));
        var book = Open(sample);
        Assert.Equal(["background", "charts", "oldMacros", "pivots", "queries", "scenarios", "views"], book.Lost);
        Assert.Equal("Adatok", Assert.Single(book.Sheets).Name);
        // A reference to a sheet that is left out leads nowhere; the settings of another view are none of this one.
        Assert.Equal("#REF!", FormulaAt(book, "A1"));
        Assert.True(At(book, "F6").IsEmpty);
        Assert.Equal(["Oda"], book.Names.Select(n => n.Name));
        Again(book);

        var only = new OldSample().Add("Diagram");
        only.Pages[0] = only.Pages[0] with { Kind = 2, State = 1 };
        Assert.Equal(("Diagram", SheetState.Visible, true), (Open(only).Sheets[0].Name, Open(only).Sheets[0].State, Open(only).Sheets[0].IsEmpty));
    }

    [Fact]
    public void SheetNamesAreMadeFit()
    {
        var book = Open(new OldSample().Add("a/b").Add("A_B").Add("").Add(new string('x', 40)).Add(new string('x', 31)).Add("'q'"));
        Assert.Equal(["a_b", "A_B (2)", "Sheet3", new string('x', 31), new string('x', 27) + " (2)", "q"], book.Sheets.Select(s => s.Name));
        Again(book);
    }

    // ---- Passwords ----

    [Theory]
    [InlineData("later", 128)]
    [InlineData("later", 40)]
    [InlineData("later", 56)]
    [InlineData("early", 0)]
    [InlineData("simple", 0)]
    public void LockedOnesOpenWithTheirPassword(string kind, int bits)
    {
        const string Password = "Jelszó 12";
        // Long enough for several keys, and with records that begin in one block and end in another.
        var texts = Enumerable.Range(0, 900).Select(i => ($"szöveg {i} ő", Array.Empty<(int, int)>())).ToList();
        var sample = new OldSample { CommonTexts = Texts(texts) }.Add("Titok", [.. texts.Select((_, i) => Of(0xFD, S(i), S(0), S(15), i)), Number(0, 1, 42)]).Add("Második", Number(0, 0, 7));
        var file = sample.Locked(kind, Password, bits);
        ExcelFiles.Put("old-locked-here", $"{kind}-{bits}.xls", file);
        Assert.True(ProtectedFile.IsOne(file));
        var closed = ProtectedFile.Read(file);
        Assert.False(closed.IsSlow);
        Assert.Null(closed.OpenWithout());
        Assert.Null(closed.Open("jelszó 12"));
        Assert.Null(closed.Open(""));
        var open = closed.Open(Password)!;
        Assert.False(ProtectedFile.IsOne(open));
        var book = OldWorkbook.Read(open, Hu);
        Assert.Empty(book.Lost);
        Assert.Equal((42, 7), (At(book, "B1").Number, At(book, "A1", 1).Number));
        Assert.All(Enumerable.Range(0, 900), i => Assert.Equal(texts[i].Item1, book.Sheets[0].ValueAt(i, 0).Text));
        // Excel locks a workbook whose sheets must not be moved with a password everybody knows.
        var free = ProtectedFile.Read(sample.Locked(kind, "VelvetSweatshop", bits)).OpenWithout();
        Assert.Equal(42, At(OldWorkbook.Read(free!, Hu), "B1").Number);
    }

    [Fact]
    public void UnknownLocksAreToldApart()
    {
        byte[] With(byte[] about)
        {
            var plain = new OldSample().Add("Lap").Stream();
            return new OldSample().Boxed([.. plain[..20], .. Raw(S(0x2F), S(about.Length), about), .. plain[20..]]);
        }
        Assert.Equal(OpenProblem.Encrypted, Assert.Throws<FileOpenException>(() => ProtectedFile.Read(With(Raw(S(1), S(9), S(9), new byte[60]))).Open("x")).Problem);
        Assert.Equal(OpenProblem.Damaged, Assert.Throws<FileOpenException>(() => ProtectedFile.Read(With(Raw(S(1)))).Open("x")).Problem);
        Assert.Equal(OpenProblem.Damaged, Assert.Throws<FileOpenException>(() => ProtectedFile.Read(With(Raw(S(1), S(2), S(2), 4, 900, new byte[60]))).Open("x")).Problem);
        // An open one is asked for nothing.
        Assert.False(ProtectedFile.IsOne(new OldSample().Add("Lap").File()));
    }

    // ---- Large ones ----

    [Fact]
    [Trait("Category", "Speed")]
    public void LargeOnesOpenInTime()
    {
        var web = new Guid("79EAC9E0-BAF9-11CE-8C82-00AA004BA90B").ToByteArray();
        var texts = Enumerable.Range(0, 60_000).Select(i => ($"szöveg {i} ő", Array.Empty<(int, int)>())).ToList();
        var sample = new OldSample { CommonTexts = Texts(texts) }.Add("Sok", [.. Enumerable.Range(0, 60_000).SelectMany(r => (Rec[])[Of(0xFD, S(r), S(0), S(15), r), Number(r, 1, r * 1.17), Number(r, 2, r), Formula(r, 3, Raw(B(1), S(0), S(3)), r * 2.0), .. r == 0 ? (Rec[])[Of(0x4BC, S(0), S(59_999), B(3), B(3), B(0), B(3), S(9), Raw(B(0x4C), Place(0, 255)), Int(2), B(5))] : []])]);
        sample.Add("Hivatkozások", [.. Enumerable.Range(0, 20_000).Select(r => Encoding.Unicode.GetBytes($"https://example.org/{r}\0") is var address ? Of(0x1B8, S(r), S(r), S(0), S(0), web, 2, 3, web, address.Length, address) : null!)]);
        var file = sample.File();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var book = OldWorkbook.Read(file, Hu);
        var time = clock.Elapsed.TotalSeconds;
        Assert.Equal((119_998, "szöveg 59999 ő", "https://example.org/19999"), (book.Sheets[0].ValueAt(59_999, 3).Number, book.Sheets[0].ValueAt(59_999, 0).Text, book.Sheets[1].Links.At(19_999, 0)!.Address));
        Assert.True(time < 20, $"{time:N1} s");
        output.WriteLine($"{file.Length / 1e6:N1} MB in {time:N2} s");
    }

    // ---- Files that are something else, or damaged ----

    [Fact]
    public void OtherFilesAreToldApart()
    {
        OpenProblem Problem(byte[] file) => Assert.Throws<FileOpenException>(() => OldWorkbook.Read(file, Hu)).Problem;
        var good = new OldSample().Add("Lap", Number(0, 0, 1));
        Assert.True(OldWorkbook.IsOne(good.File()));
        Assert.False(OldWorkbook.IsOne(FullSample.Build()));
        Assert.False(OldWorkbook.IsOne("<html><table>"u8.ToArray()));
        Assert.False(OldWorkbook.IsOne([]));
        Assert.False(OldWorkbook.IsOne(CompoundWriter.Write([("WordDocument", new byte[5000])])));
        Assert.Equal(OpenProblem.OldFormat, Problem(new OldSample { Version = 0x500 }.Add("Lap").File()));
        // Excel 2 to 4: no container at all.
        foreach (var version in new byte[] { 0, 2, 4 })
        {
            byte[] bare = [9, version, 6, 0, 0, 0, 0x10, 0, 0, 0, 0x0A, 0, 0, 0];
            Assert.True(OldWorkbook.IsOne(bare));
            Assert.Equal(OpenProblem.OldFormat, Problem(bare));
        }
        // Some programs leave out the container of a newer one, too.
        Assert.Equal(1, At(OldWorkbook.Read(good.Stream(), Hu), "A1").Number);
        Assert.Equal(OpenProblem.Damaged, Problem(good.Boxed([.. good.Stream().Take(200), .. new byte[5000]])));
        Assert.Equal(OpenProblem.Damaged, Problem(good.Boxed(new byte[5000])));
    }

    [Fact]
    public void DamagedOnesOpenOrSayWhyNot()
    {
        var sample = new OldSample { CommonTexts = Texts([.. Enumerable.Range(0, 40).Select(i => ("szöveg ő" + i, new[] { (0, 5), (3, 0) }))]) };
        sample.Fonts.Add(Font("Arial", weight: 700));
        sample.Looks.Add(Look(font: 5, format: 164, fill: 13, border2: 1u << 26));
        sample.Add("Egy", [.. Enumerable.Range(0, 40).Select(i => Of(0xFD, S(i), S(0), S(16), i)), Number(0, 1, 1), Formula(1, 1, Raw(B(1), S(1), S(1)), 2.0), Of(0x4BC, S(1), S(5), B(1), B(1), B(0), B(3), S(9), Raw(B(0x4C), Place(0xFFFF, 0)), Int(2), B(5)), Formula(2, 1, Raw(B(1), S(1), S(1)), 4.0),
            Formula(9, 1, Raw(B(0x5A), S(1), Place(0, 0)), null), Of(0x207, Text("x")), Of(0xE5, S(1), S(4), S(6), S(3), S(4)), Of(0x1B0, S(1), S(2), S(0), S(3), S(0), S(0), S(1), S(0), S(3), S(0), S(0)), Of(0x1B1, B(1), B(5), S(3), S(0), Raw(unchecked((int)0xA03BFFFF), S(0x8002), S(0), S(0x540)), Int(1)),
            Of(0x1BE, 0x000C0101, Text("a"), Text("\0"), Text("b"), Text("\0"), S(3), S(0), Int(1), S(3), S(0), Int(2), S(1), S(0), S(9), S(4), S(4)), Of(0x1C, S(0), S(0), S(0), S(1), Text("Ki")), Of(0x7D, S(1), S(2), S(5120), S(15), S(2), S(0))]).Add("Kettő", Number(0, 0, 3)).WithReferences();
        sample.Globals.AddRange([Of(0x41E, S(164), Text("0.0")), Name("Név", Raw(B(0x3A), S(0), Place(0, 0)))]);
        var stream = sample.Stream();
        var used = stream.Length;
        while (stream[used - 1] == 0)
        {
            used--;
        }
        // MATRIX_LONG=seed x rounds goes on for longer, with other damages.
        var asked = Environment.GetEnvironmentVariable("MATRIX_LONG")?.Split('x').Select(int.Parse).ToArray();
        var random = new Random(asked?[0] ?? 5);
        int opened = 0, refused = 0;
        var unsound = new Dictionary<string, string>();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < (asked?[1] ?? 1500); i++)
        {
            var broken = (byte[])stream.Clone();
            for (var n = random.Next(1, 6); n > 0; n--)
            {
                broken[random.Next(20, used)] = (byte)random.Next(256);
            }
            if (i % 10 == 0)
            {
                broken = broken[..random.Next(100, used)];
            }
            try
            {
                var book = OldWorkbook.Read(sample.Boxed(broken), Hu);
                opened++;
                if (i % 8 == 0)
                {
                    // What opens can be saved, and is a sound file then.
                    var file = XlsxWriter.Write(book);
                    XlsxWriter.Verify(book, file);
                    try
                    {
                        PreservationTests.AssertValid(file);
                    }
                    catch (Xunit.Sdk.XunitException e)
                    {
                        // One of each kind is enough.
                        unsound.TryAdd(System.Text.RegularExpressions.Regex.Replace(e.Message.Split('\n')[0], "[0-9]+", "#"), $"round {i}: {e.Message.Split('\n')[0]}");
                    }
                }
            }
            catch (FileOpenException)
            {
                refused++;
            }
        }
        Assert.True(unsound.Count == 0, string.Join("\n", unsound.Values));
        Assert.True(opened > 500 && refused > 20, $"{opened} opened, {refused} refused");
        Assert.True(asked is not null || clock.Elapsed.TotalSeconds < 120, clock.Elapsed.ToString());
    }
}
