// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Matrix.Common.Files;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Files.Binary;
using Matrix.Sheets.Files.Old;
using Matrix.Sheets.Model;
using Matrix.Sheets.Vba;
using Xunit;
using static Matrix.Tests.BinarySample;

namespace Matrix.Tests;

/// <summary>Binary workbooks (.xlsb) are opened and saved as new ones.</summary>
public class BinaryWorkbookTests
{
    private const string Ms = "application/vnd.ms-excel.";
    private static readonly CultureInfo Hu = CultureInfo.GetCultureInfo("hu-HU");

    private static byte[] Raw(params object[] parts) => OldSample.Raw(parts);

    private static ushort S(int v) => OldSample.S(v);

    private static byte B(int v) => OldSample.B(v);

    private static OldSample.Rec Of(int kind, params object[] parts) => OldSample.Of(kind, parts);

    private static Workbook Open(BinarySample sample) => XlsxReader.Read(sample.File(), Hu);

    /// <summary>Saved as a new file and opened again; the file is one Excel takes.</summary>
    private static Workbook Again(Workbook book, XlsxKind kind = XlsxKind.Workbook, [System.Runtime.CompilerServices.CallerMemberName] string test = "")
    {
        var file = XlsxWriter.Write(book, kind);
        XlsxWriter.Verify(book, file);
        PreservationTests.AssertValid(file, test);
        return XlsxReader.Read(file, Hu);
    }

    private static CellValue At(Workbook book, string a1, int sheet = 0) => Tests.Calc.At(a1) is var (r, c) ? book.Sheets[sheet].ValueAt(r, c) : default;

    private static string? FormulaAt(Workbook book, string a1, int sheet = 0) => Tests.Calc.At(a1) is var (r, c) ? book.Sheets[sheet].Cells.Get(r, c)?.Formula?.FileText(r, c) : null;

    private static CellStyle LookAt(Workbook book, string a1, int sheet = 0) => Tests.Calc.At(a1) is var (r, c) ? book.Sheets[sheet].LookAt(r, c) : null!;

    /// <summary>A part of the new file, made in memory.</summary>
    private static XElement Part(BinarySample sample, string name) => BinaryWorkbook.Convert(sample.Package()).Package.Xml(name)!;

    private static string? Say(XElement xml, string path, string attribute)
    {
        var e = xml;
        foreach (var name in path.Split('/'))
        {
            e = e?.Elements().FirstOrDefault(x => x.Name.LocalName == name);
        }
        return (string?)e?.Attribute(attribute);
    }

    // ---- Cells ----

    [Fact]
    public void CellsOfEveryKind()
    {
        const string Accents = "Árvíztűrő tükörfúrógép 😀";
        var sample = new BinarySample().Add("Első",
            Row(0), Number(0, 1.5), Of(2, 1, 0, (42 << 2) | 2), Of(2, 2, 0, (1234 << 2) | 3), Of(2, 3, 0, (uint)(BitConverter.DoubleToInt64Bits(0.75) >> 32)),
            Row(2), Of(4, 0, 0, B(1)), Of(4, 1, 0, B(0)), Of(3, 2, 0, B(0x2A)), Of(3, 3, 0, B(0x07)),
            Row(3), Label(0, "plain"), Label(1, Accents), Of(62, 2, 0, B(1), Wide("félkövér szöveg"), 2, S(0), S(1), S(8), S(0)),
            Row(4), Shared(0, 0), Shared(1, 1), Shared(2, 2), Of(1, 3, 1),
            // Short cells leave out their column: it is the next one.
            Row(5), Number(4, 1), Of(16, 0, 2.5), Of(13, 0, (7 << 2) | 2), Of(15, 0, B(1)), Of(18, 0, 0), Of(17, 0, Wide("rövid")), Of(12, 1), Of(14, 0, B(0x07)),
            Row(1_048_575), Number(16_383, 9));
        sample.Fonts.Add(Font("Arial", weight: 700));
        sample.Fills.Add(Fill(1, Color(2, rgb: 0xFFFF00)));
        sample.Looks.Add(Look(fill: 2));
        sample.Texts.AddRange([Text("közös"), Text(Accents), Text("két betű", (0, 1), (3, 0))]);
        var book = Open(sample);
        foreach (var b in new[] { book, Again(book) })
        {
            Assert.Equal("Első", b.Sheets[0].Name);
            Assert.Equal([1.5, 42, 12.34, 0.75, 1, 2.5, 7, 9], new[] { "A1", "B1", "C1", "D1", "E6", "F6", "G6", "XFD1048576" }.Select(a => At(b, a).Number));
            Assert.Equal([CellValue.True, CellValue.False, ErrorCode.NA, ErrorCode.Div0, CellValue.True, ErrorCode.Div0], new[] { "A3", "B3", "C3", "D3", "H6", "L6" }.Select(a => At(b, a)));
            Assert.Equal(["plain", Accents, "félkövér szöveg", "közös", Accents, "két betű", "közös", "rövid"], new[] { "A4", "B4", "C4", "A5", "B5", "C5", "I6", "J6" }.Select(a => At(b, a).Text));
            Assert.NotNull(b.Sheets[0].Cells.Get(3, 2)!.Extra?.Rich);
            Assert.True(At(b, "D5").IsEmpty && At(b, "K6").IsEmpty);
            Assert.Equal(new Rgb(0xFFFF00), LookAt(b, "D5").Fill);
            Assert.Equal(new Rgb(0xFFFF00), LookAt(b, "K6").Fill);
        }
        Assert.True(book is { IsOld: true, IsBinary: true });
        Assert.Empty(book.Lost);
        Assert.False(book.History.IsDirty);
    }

    [Fact]
    public void RowsColumnsAndMergedAreas()
    {
        var sample = new BinarySample().Add("Méretek", Row(0, 600, 0x20), Number(0, 1), Row(1, flags: 0x12), Number(0, 1), Row(2, flags: 0x40, look: 1), Row(3, 450), Number(0, 1));
        var page = sample.Pages[0];
        page.Before.AddRange([Of(485, 20 * 256, S(9), S(300), S(0), B(2), B(1)), Of(390), Of(60, 1, 2, 20 * 256, 0, S(2)), Of(60, 4, 4, 2560, 0, S(1 | 0x1200)), Of(60, 200, 16_383, 0, 0, S(1)), Of(391)]);
        page.After.AddRange([Of(177, 3), Of(176, Area(4, 0, 6, 1)), Of(176, Area(6, 1, 9, 9)), Of(176, Area(20, 3, 20, 3)), Of(178)]);
        sample.Looks.Add(Look(flags: 0x1012));
        foreach (var book in (Workbook[])[Open(sample), Again(Open(sample))])
        {
            var s = book.Sheets[0];
            Assert.Equal(20, s.ColumnAt(1)!.Width);
            Assert.True(s.ColumnAt(2)!.CustomWidth);
            Assert.True(s.ColumnAt(4) is { Hidden: true, Outline: 2 });
            Assert.True(s.ColumnAt(A1.MaxCols - 1)!.Hidden);
            Assert.Equal((30, true), (s.Cells.Props(0).Height, s.Cells.Props(0).CustomHeight));
            Assert.True(s.Cells.Props(1) is { Hidden: true, Outline: 2 });
            Assert.Equal((22.5, false), (s.Cells.Props(3).Height, s.Cells.Props(3).CustomHeight));
            Assert.Equal(HAlign.Center, s.LookAt(2, 5).HAlign);
            // Two merged areas that overlap would be a damaged file.
            Assert.Equal([Tests.Calc.Range("A5:B7")], s.Merges);
        }
        Assert.Equal(["damaged"], Open(sample).Lost);
    }

    // ---- Formulas ----

    private sealed class Names : IOldNames
    {
        public string? Name(int number) => number switch { 1 => "Rate", 2 => "_xlfn.LET", 3 => "_xlpm.x", 4 => "_xlfn.LAMBDA", 5 => "MyMacro", 6 => "_xlfn._xlws.SORT", _ => null };

        public string? Sheets(int number) => number switch { 0 => "First!", 1 => "'It''s two'!", 2 => "First:Last!", 3 => "[1]Other!", _ => null };

        public string? NameElsewhere(int sheets, int number) => number == 70_000 ? "First!Own" : null;

        public (string Name, IReadOnlyList<string> Columns)? Table(uint number) => number == 7 ? ("Costs", ["Day", "What [1]", "Amount"]) : null;

        public string? Field(uint number) => number == 1 ? "'My field'" : null;
    }

    private static string? Told(byte[] tokens, byte[]? more = null, OldPlace place = OldPlace.Cell, int row = 0, int col = 0) => new OldFormula(tokens, more ?? [], new Names(), place, isBinary: true).Text(row, col);

    private static byte[] Table(int columns, int rows, int first = 0, int last = 0, int more = 0, int id = 7) => Raw(B(0x18), B(0x19), S(0), S(columns | (rows << 2) | more), id, S(first), S(last));

    [Fact]
    public void WhatFormulasAreMadeOf()
    {
        byte[] a1 = Ref(0, 0), b1 = Ref(0, 1);
        (string, byte[])[] all =
        [
            ("XFD1048576", Ref(1_048_575, 16_383)), ("$A1+A$1", Raw(Ref(0, 0, true, false), Ref(0, 0, false, true), B(3))), ("B:C", Range(0, 1, 1_048_575, 2)), ("2:3", Range(1, 0, 2, 16_383)), ("1:1048576", Range(0, 0, 1_048_575, 16_383)), ("$A$1:$IV$65536", Range(0, 0, 65_535, 255, false, false)),
            ("\"ő\"\"\"&\"\"", Raw(Str("ő\""), Str(""), B(8))), ("IF(A1,,1)", Raw(a1, B(0x16), Int(1), Call(1, 3))), ("Rate*2", Raw(B(0x43), 1, Int(2), B(5))), ("#REF!", Raw(B(0x4A), Place(0, 0))), ("SUM(#REF!)", Raw(B(0x2B), Spots(0, 0, 1, 1), B(0x19), B(0x10), S(0))),
            ("First!B2", Raw(B(0x5A), S(0), Place(1, 1))), ("'It''s two'!$A$1:$B$3", Raw(B(0x3B), S(1), Spots(0, 0, 2, 1))), ("SUM(First:Last!A1)", Raw(B(0x3A), S(2), Place(0, 0), Call(4, 1))), ("[1]Other!#REF!", Raw(B(0x5C), S(3), Place(0, 0))), ("#REF!", Raw(B(0x5A), S(9), Place(0, 0))),
            ("First!Own", Raw(B(0x59), S(0), 70_000)), ("SUMIFS(A1,B1,1)", Raw(a1, b1, Int(1), Call(482, 3))), ("EDATE(A1,1)", Raw(a1, Int(1), B(0x41), S(449))), ("IFERROR(A1,0)", Raw(a1, Int(0), B(0x41), S(480))),
            ("_xlfn.LET(_xlpm.x,5,_xlpm.x*_xlpm.x)", Raw(B(0x23), 2, B(0x23), 3, Int(5), B(0x43), 3, B(0x43), 3, B(5), Call(255, 4))), ("_xlfn._xlws.SORT(A1)", Raw(B(0x23), 6, a1, Call(255, 2))), ("MyMacro()", Raw(B(0x23), 5, Call(255, 1))),
            // What a formula gives is called in its turn.
            ("_xlfn.LAMBDA(_xlpm.x,_xlpm.x+1)(4)", Raw(B(0x23), 4, B(0x23), 3, B(0x43), 3, Int(1), B(3), Call(255, 3), Int(4), Call(255, 2))),
            ("SUM(Costs[Amount])", Raw(Table(1, 0, 2, 2), Call(4, 1))), ("Costs[]", Table(0, 0)), ("Costs[#All]", Table(0, 1)), ("Costs[#Headers]", Table(0, 2)), ("Costs[#Data]", Table(0, 4)), ("Costs[[#Headers],[#Data]]", Table(0, 6)), ("Costs[#Totals]", Table(0, 8)), ("Costs[[#Data],[#Totals],[Day]]", Table(1, 12)),
            ("Costs[[#This Row],[What '[1']]]", Table(1, 16, 1, 1)), ("Costs[[Day]:[Amount]]", Table(2, 0, 0, 2)), ("Costs[[#All],[Day]:[Amount]]", Table(2, 1, 0, 2)), ("#REF!", Table(1, 0, 0, 0, 0x1000)), ("'My field'/2", Raw(B(0x18), B(0x1D), 1, Int(2), B(6))),
        ];
        Assert.All(all, x => Assert.Equal(x.Item1, Told(x.Item2)));
        // An area worked out beforehand stands among what belongs to the tokens.
        Assert.Equal("SUM(A:B 1:1)+{1}", Told(Raw(B(0x26), 0, S(27), Range(0, 0, 1_048_575, 1), Range(0, 0, 0, 16_383), B(0x0F), Call(4, 1), B(0x40), new byte[14], B(3)), Raw(1, Area(0, 0, 0, 1), 1, 1, B(0), 1.0)));
        Assert.Equal("{1.5,\"a\"\"\";TRUE,#N/A}", Told(Raw(B(0x60), new byte[14]), Raw(2, 2, B(0), 1.5, B(1), S(2), Encoding.Unicode.GetBytes("a\""), B(2), B(1), B(4), B(0x2A), new byte[3])));
    }

    [Fact]
    public void SharedFormulasAndNames()
    {
        // Relative references say how far away they are, and come round at the end of the sheet.
        var up = Raw(B(0x4C), Place(-1 & 0xFFFFF, -1));
        Assert.Equal("B4", Told(up, place: OldPlace.Shared, row: 4, col: 2));
        Assert.Equal("XFD1048576", Told(up, place: OldPlace.Shared));
        Assert.Equal("First!B2:C3", Told(Raw(B(0x3B), S(0), Spots(1, 1, 2, 2, true, true)), place: OldPlace.Name));
        var formula = new OldFormula(up, [], new Names(), OldPlace.Shared, isBinary: true);
        formula.Text(5, 5);
        Assert.True(formula.Fits(5, 5, 9, 9));
        Assert.False(formula.Fits(5, 5, 0, 5));
    }

    public static TheoryData<byte[]> Broken => new()
    {
        Array.Empty<byte>(), new byte[] { 3 }, new byte[] { 0x44, 1 }, new byte[] { 0x44, 0, 0, 0x10, 0, 0, 0 }, new byte[] { 0x44, 255, 255, 255, 255, 0, 0 }, new byte[] { 0x17, 255, 255, 65, 0 }, new byte[] { 0x42, 200, 4, 0 }, new byte[] { 0x18, 0x19, 0 }, new byte[] { 0x18, 0x77, 0, 0, 0, 0 },
        new byte[] { 0x60, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, new byte[] { 0x1E, 1, 0, 0x1E, 1, 0 }, new byte[] { 0x43, 99, 0, 0, 0 }, new byte[] { 0x1F, 0, 0, 0, 0, 0, 0, 0xF0, 0x7F }, new byte[] { 0x26, 0, 0, 0, 0, 0, 0 }, Raw(B(0x1E), S(1), B(0x42), B(1), S(255)), Table(1, 0, 9, 9), Table(1, 3), Table(0, 0, id: 8),
    };

    [Theory]
    [MemberData(nameof(Broken))]
    public void BrokenFormulasAreNone(byte[] tokens)
    {
        Assert.Null(Told(tokens));
        // Lengths that lie about what follows.
        Assert.Null(Told(tokens, Raw(int.MaxValue, int.MaxValue, B(0), 1.0)));
        Assert.Null(Told(tokens, Raw(-5, -5)));
    }

    [Fact]
    public void FormulasInCells()
    {
        var sum = Raw(Range(0, 0, 2, 0), Call(4, 1));
        byte[] Points(int row) => Raw(B(1), row);
        var sample = new BinarySample().Add("Képletek",
            Row(0), Number(0, 1), Calc(1, sum, 6), Calc(2, Points(0), 2.0, Raw(2)), Of(427, Area(0, 2, 2, 2), Formula(Raw(B(0x4C), Place(0, -2), Int(2), B(5)))), Calc(4, Str("a\nb"), "a\nb"), Calc(5, Raw(Int(1), Int(0), B(6)), B(7)), Calc(6, Raw(Int(1), Int(2), B(9)), true), Calc(7, Raw(Int(0), B(0x41), S(74)), 46_000.5, flags: 2),
            Row(1), Number(0, 2), Calc(2, Points(0), 4.0, Raw(2)), Calc(4, Points(1), 1.0, Raw(4)), Of(426, Area(1, 4, 2, 4), B(0), Formula(Raw(Range(0, 0, 1, 0), Call(83, 1)))),
            Row(2), Number(0, 3), Calc(2, Points(0), 6.0, Raw(2)), Calc(4, Points(1), 2.0, Raw(4)), Calc(6, Raw(B(0x7F)), 77.0),
            // A table of values stands before the first of its cells: what the formula above it (A1+4) gives with the numbers to its left.
            Row(3), Calc(1, Raw(B(0x44), Place(0, 0), Int(4), B(3)), 5.0),
            Row(4), Number(0, 1), Of(428, Area(4, 1, 5, 1), 0, 0, 0, 0, B(0)), Number(1, 5), Row(5), Number(0, 2), Number(1, 6));
        // This program works NOW() out itself.
        sample.Pages[0].Cells.RemoveAll(r => r.Kind == 9 && BitConverter.ToInt32(r.Data) == 7);
        foreach (var book in (Workbook[])[Open(sample), Again(Open(sample))])
        {
            Assert.Equal(["SUM(A1:A3)", "A1*2", "A2*2", "A3*2"], new[] { "B1", "C1", "C2", "C3" }.Select(a => FormulaAt(book, a)));
            Assert.Equal([6, 2, 4, 6, 77, 5, 6], new[] { "B1", "C1", "C2", "C3", "G3", "B5", "B6" }.Select(a => At(book, a).Number));
            Assert.Equal(("a\nb", ErrorCode.Div0, CellValue.True), (At(book, "E1").Text, At(book, "F1").Error, At(book, "G1")));
            Assert.Equal("TRANSPOSE(A1:A2)", FormulaAt(book, "E2"));
            // What cannot be said keeps its last result.
            Assert.Null(FormulaAt(book, "G3"));
        }
        var first = Open(sample);
        Assert.Equal(["formulas"], first.Lost);
        Assert.Equal(1, first.LostFormulas);
        var ed = new Editor(first);
        ed.SetInput(first.Sheets[0], 0, 0, "10");
        Assert.Equal([15, 20], new[] { "B1", "C1" }.Select(a => At(first, a).Number));
    }

    [Fact]
    public void ResultsThatSpill()
    {
        // The name of a newer function is noted among the names of the workbook, and the cell is marked.
        var sample = new BinarySample().Add("Új", Row(0), Of(49, 1), Calc(0, Raw(B(1), 0), 1.0, Raw(0)), Of(426, Area(0, 0, 2, 0), B(0), Formula(Raw(B(0x23), 1, Int(3), Call(255, 2)))), Row(1), Calc(0, Raw(B(1), 0), 2.0, Raw(0)), Row(2), Calc(0, Raw(B(1), 0), 3.0, Raw(0)));
        sample.Tail.Add(Name("_xlfn.SEQUENCE", Raw(B(0x1C), B(0x1D)), flags: 0x2000B, comment: null));
        sample.Parts.Add(("marks", "sheetMetadata", "xl/metadata.bin", Ms + "sheetMetadata", Stream([Of(332), Of(334, 1), Of(335, unchecked((int)0xD86AC0B0), 120_000, Wide("XLDAPR")), Of(336), Of(339, 1, Wide("XLDAPR")), Of(52), Of(4096), Of(4097, S(1)), Of(53), Of(340), Of(337, 1, 1), Of(51, 1, 1, 0), Of(338), Of(333)])));
        foreach (var book in (Workbook[])[Open(sample), Again(Open(sample))])
        {
            Assert.Equal("_xlfn.SEQUENCE(3)", FormulaAt(book, "A1"));
            Assert.Equal([1, 2, 3], new[] { "A1", "A2", "A3" }.Select(a => At(book, a).Number));
            Assert.Single(book.Sheets[0].Spills.Values.Distinct());
            Assert.Empty(book.Names);
        }
        Assert.Empty(Open(sample).Lost);
    }

    [Fact]
    public void NamesAndOtherWorkbooks()
    {
        var sample = new BinarySample().Add("Első", Row(0), Calc(0, Raw(B(0x43), 1), 5.0), Calc(1, Raw(B(0x5A), S(3), Place(0, 0, false, false)), 7.0), Calc(2, Raw(B(0x59), S(4), 1), 8.0), Calc(3, Raw(B(0x59), S(0), 2), 9.0)).Add("Nap 2", Row(0), Number(0, 9)).WithReferences(Of(355, Wide("other")));
        sample.Tail.AddRange([Name("Áfa", Int(5), comment: "megjegyzés"), Name("Saját", Raw(B(0x3A), S(1), Place(0, 0, false, false)), sheet: 0), Name("Print_Area", Raw(B(0x3B), S(1), Spots(0, 0, 4, 2)), sheet: 1, flags: 0x20), Name("Rejtett", Raw(B(0x60), new byte[14]), flags: 1, more: Raw(1, 2, B(0), 1.0, B(1), S(1), S('x'))),
            Name("Üres", []), Name("Makró", Int(1), flags: 0x0C), Name("_xlfn.SINGLE", Raw(B(0x1C), B(0x1D)), flags: 0x2000B), Name("Rossz", Raw(B(0x7F))), Name("Balra", Raw(B(0x3A), S(1), Place(0, 1)))]);
        sample.Parts.Add(("other", "externalLink", "xl/externalLinks/externalLink1.bin", Ms + "externalLink", Stream([Of(360, S(0), Wide("path"), Wide(null)), Of(359, 1, Wide("Árak")), Of(577, Wide("Ott")), Of(585, 13, B(0x3B), S(0), S(0), S(0), S(1), S(0), S(0)), Of(586, S(0), 0, B(0)), Of(587),
            Of(363, 0, B(0)), Of(366, 0), Of(368, 0, 7.0), Of(371, 1, Wide("hét")), Of(369, 2, B(1)), Of(370, 3, B(0x2A)), Of(364), Of(588)])));
        var package = sample.Package();
        package.SetRels("xl/externalLinks/externalLink1.bin", [new PartRel("path", OoxmlPackage.OfficeRel + "/externalLinkPath", "file:///C:\\m\\arak.xlsx", true)]);
        var first = XlsxReader.Read(package.ToBytes(), Hu);
        foreach (var book in (Workbook[])[first, Again(first)])
        {
            Assert.Equal(["Áfa", "[1]Árak!$A$1", "[1]!Ott", "Első!Saját"], new[] { "A1", "B1", "C1", "D1" }.Select(a => FormulaAt(book, a)));
            Assert.Equal(["Áfa", "Saját", "_xlnm.Print_Area", "Rejtett", "Balra"], book.Names.Select(n => n.Name));
            Assert.Equal("Első", book.Names[1].Scope?.Name);
            Assert.Equal("'Nap 2'!$A$1:$C$5", book.Names[2].Text);
            Assert.Equal(7, At(book, "B1").Number);
            var link = book.Package!.Xml(book.Package.RelOfKind(book.Package.MainPart!, "externalLink")!.Target)!.Elements().First();
            Assert.Equal("=Árak!$A$1:$A$2", Say(link, "definedNames/definedName", "refersTo"));
            Assert.Equal(["7", "hét", "1", "#N/A"], link.Descendants().Where(e => e.Name.LocalName == "v").Select(e => e.Value));
        }
        Assert.Equal(["names"], first.Lost);
    }

    // ---- Looks ----

    [Fact]
    public void LooksOfCells()
    {
        var sample = new BinarySample().Add("Kinézet", Row(0), Number(0, 0.5, 1), Number(1, 1, 2), Number(2, 1, 3), Number(3, 1, 4), Number(4, 1, 99));
        sample.Formats.Add(Of(44, S(164), Wide("0.0\\ \"db\"")));
        sample.Fonts.AddRange([Font("Georgia", 14.5, 0x2 | 0x8, 700, underline: 2, color: Color(2, rgb: 0xC00000)), Font("Arial", raised: 1, underline: 1, color: Color(3, 4, tint: 0.4))]);
        sample.Fills.AddRange([Fill(1, Color(3, 5, tint: -0.25)), Fill(4, Color(1, 10), Color(1, 13)), Of(45, 40, Color(1, 64), Color(1, 65), 0, 90.0, 0.0, 0.0, 0.0, 0.0, 2, Color(2, rgb: 0xFF0000), 0.0, Color(2, rgb: 0x0000FF), 1.0)]);
        byte[] Line(int kind, int rgb = 0) => Raw(B(kind), B(0), Color(2, rgb: rgb));
        sample.Borders.Add(Of(46, B(2), Line(1, 0xFF0000), Line(6), Line(5), Line(0), Line(4, 0x00FF00)));
        sample.Looks.AddRange([Look(1, 164, 2, 1), Look(2, 9, 3, flags: 0x1010 | 0x40 | 3, turn: 45, indent: 2), Look(fill: 4, flags: 0x0010), Look(font: 77, fill: 88, border: 99)]);
        foreach (var book in (Workbook[])[Open(sample), Again(Open(sample))])
        {
            var a = LookAt(book, "A1");
            Assert.Equal(("0.0\\ \"db\"", "Georgia", 14.5, true, true, true, new Rgb(0xC00000)), (a.Format, a.FontName, a.FontSize, a.Bold, a.Italic, a.Strike, a.Color!.Value));
            Assert.Equal((LineStyle.Thin, LineStyle.Double, LineStyle.Thick), (a.Top.Style, a.Bottom.Style, a.Left.Style));
            var b = LookAt(book, "B1");
            Assert.Equal(("0%", HAlign.Right, true, 45, 2), (b.Format, b.HAlign, b.Wrap, b.Rotation, b.Indent));
            Assert.False(LookAt(book, "C1").Locked);
            // Numbers beyond the end of a list, which would make the file a damaged one.
            Assert.Equal("Calibri", LookAt(book, "D1").FontName);
            Assert.Equal(1, At(book, "E1").Number);
        }
        var fills = Part(sample, "xl/styles.xml").Element(Sheet.Ns + "fills")!.Elements().ToList();
        Assert.Equal(["none", "gray125", "solid", "lightGray", null], fills.Select(f => Say(f, "patternFill", "patternType")));
        Assert.Equal("90", Say(fills[4], "gradientFill", "degree"));
        Assert.Equal(2, fills[4].Descendants(Sheet.Ns + "stop").Count());
    }

    [Fact]
    public void ViewsPagesAndProtection()
    {
        var sample = new BinarySample().Add("Lap", Row(0), Number(0, 1)).Add("Rejtett");
        sample.Pages[1] = new Page("Rejtett", []) { State = 1 };
        sample.Head.AddRange([Of(153, 0x10021, 0, Wide("")), Of(534, S(0xABCD), S(0), S(1)), Of(135), Of(158, 10, 20, 30_000, 20_000, 700, 0, 0, B(0x78)), Of(136)]);
        sample.Tail.Add(Of(157, 191_029, 0, 50, 0.01, 1, S(0x6E)));
        var page = sample.Pages[0];
        page.Before.AddRange([Of(147, S(0x05C9), B(6), Color(2, rgb: 0x00FF00), -1, -1, Wide("Munka1")), Of(133), Of(137, S(0x3F8 & ~0x10), 0, 0, 0, B(64), new byte[3], S(125), S(125), S(0), S(0), 0), Of(151, 1.0, 2.0, 2, 1, 0, B(3)), Of(152, 0, 4, 3, 0, Areas(Area(4, 3, 5, 4), Area(9, 9, 9, 9))), Of(138), Of(134)]);
        page.After.AddRange([Of(535, S(0x1234), 1, 0, 1, 1, 0, 0, 0, 0, 0, 0, 0, 1, 1, 0, 0, 1), Of(536, S(0), Areas(Area(0, 0, 3, 0)), Wide("Szabad"), 0), Of(477, S(0x0D)), Of(476, 0.5, 0.6, 0.7, 0.8, 0.2, 0.3), Of(478, 9, 80, 600, 600, 2, 3, 1, 0, S(0x82), Wide(null)), Of(479, S(0x0D), Wide("&Cfej"), Wide(null), Wide("&Lpáros"), Wide(null), Wide(null), Wide(null)), Of(480),
            Of(392, 1, 1), Of(396, 9, 0, 16_383, 1, 0), Of(393), Of(648), Of(649, 4, Areas(Area(1, 1, 1, 1))), Of(650)]);
        var first = Open(sample);
        Assert.Empty(first.Lost);
        foreach (var book in (Workbook[])[first, Again(first)])
        {
            Assert.True(book.Date1904);
            Assert.Equal(SheetState.Hidden, book.Sheets[1].State);
            var xml = book.Sheets[0].Xml;
            Assert.Equal(("1", "2", "B3", "frozen", "1", "125"), (Say(xml, "sheetViews/sheetView/pane", "xSplit"), Say(xml, "sheetViews/sheetView/pane", "ySplit"), Say(xml, "sheetViews/sheetView/pane", "topLeftCell"), Say(xml, "sheetViews/sheetView/pane", "state"), Say(xml, "sheetViews/sheetView", "rightToLeft"), Say(xml, "sheetViews/sheetView", "zoomScale")));
            Assert.Equal(("D5", "D5:E6 J10"), (Say(xml, "sheetViews/sheetView/selection", "activeCell"), Say(xml, "sheetViews/sheetView/selection", "sqref")));
            Assert.Equal(("1234", "0", "1", null, "0"), (Say(xml, "sheetProtection", "password"), Say(xml, "sheetProtection", "formatCells"), Say(xml, "sheetProtection", "objects"), Say(xml, "sheetProtection", "scenarios"), Say(xml, "sheetProtection", "sort")));
            Assert.Equal(("9", "80", "landscape", "3", "2", "0"), (Say(xml, "pageSetup", "paperSize"), Say(xml, "pageSetup", "scale"), Say(xml, "pageSetup", "orientation"), Say(xml, "pageSetup", "firstPageNumber"), Say(xml, "pageSetup", "copies"), Say(xml, "pageSetup", "fitToHeight")));
            Assert.Equal(("0.5", "9", "Szabad", "Munka1"), (Say(xml, "pageMargins", "left"), Say(xml, "rowBreaks/brk", "id"), Say(xml, "protectedRanges/protectedRange", "name"), Say(xml, "sheetPr", "codeName")));
            Assert.Equal("&Lpáros", xml.Descendants(Sheet.Ns + "evenHeader").Single().Value);
            Assert.Equal("B2", Say(xml, "ignoredErrors/ignoredError", "sqref"));
        }
        var main = Part(sample, "xl/workbook.xml");
        Assert.Equal(("ABCD", "1"), (Say(main, "workbookProtection", "workbookPassword"), Say(main, "workbookProtection", "lockStructure")));
        Assert.Equal(("manual", "1", "50", "0.01"), (Say(main, "calcPr", "calcMode"), Say(main, "calcPr", "iterate"), Say(main, "calcPr", "iterateCount"), Say(main, "calcPr", "iterateDelta")));
    }

    // ---- Rules, tables, notes ----

    /// <summary>The old kind of a rule for colouring.</summary>
    private static OldSample.Rec Colouring(int kind, int template, int look, int priority, int number = 0, int flags = 0, string? words = null, params byte[][] formulas) => Of(463, kind, template, look, priority, number, 0, 0, S(flags), formulas.ElementAtOrDefault(0)?.Length ?? 0, formulas.ElementAtOrDefault(1)?.Length ?? 0, formulas.ElementAtOrDefault(2)?.Length ?? 0, Wide(words),
        formulas.SelectMany(f => Formula(f)).ToArray());

    [Fact]
    public void RulesAndChecks()
    {
        var here = Raw(B(0x4C), Place(0, 0));
        var sample = new BinarySample().Add("Szabályok", Row(0), Number(0, 5)).Add("Lista", Row(0), Label(0, "a")).WithReferences();
        sample.Rules.AddRange([Of(507, S(0x8000), S(0), S(2), S(0x19), S(6), S(700), S(5), S(12), Color(2, rgb: 0xFF0000)), Of(507, S(0), S(0), S(3), S(0), S(5), B(1), S(1), S(12), Color(2, rgb: 0x00FF00), S(0x26), S(4 + 2 + 8), S(4), Encoding.Unicode.GetBytes("0.00"))]);
        byte[] Id(int n) => new Guid(n, 0, 0, new byte[8]).ToByteArray();
        sample.Pages[0].After.AddRange([
            Of(461, 5, 0, Areas(Area(0, 0, 9, 0))), Colouring(1, 0, 0, 3, 5, 2, null, Int(3)), Of(464), Colouring(1, 0, 1, 4, 1, 0, null, Int(1), Int(9)), Of(464), Colouring(2, 8, 0, 5, 2, 0, "al", Raw(here, Str("al"), B(0x0B))), Of(464), Colouring(5, 5, 1, 6, 10, 0x18), Of(464),
            Colouring(3, 2, -1, 7), Of(469), Of(471, 2, 0.0, 0, 0, 0), Of(471, 5, 50.0, 0, 0, 0), Of(471, 7, 0.0, 0, 0, 3, Formula(Int(9))), Of(564, Color(2, rgb: 1)), Of(564, Color(2, rgb: 2)), Of(564, Color(2, rgb: 3)), Of(470), Of(464), Of(462),
            Of(461, 2, 0, Areas(Area(0, 1, 9, 1))), Colouring(4, 3, -1, 8), Of(467, B(0), B(100), B(1)), Of(471, 2, 0.0, 0, 0, 0), Of(471, 3, 0.0, 0, 0, 0), Of(564, Color(2, rgb: 0x638EC6)), Of(468), Of(1146, 0, Id(1)), Of(464),
            Colouring(6, 4, -1, 9), Of(465, 4, S(4)), Of(471, 4, 0.0, 1, 1, 0), Of(471, 4, 33.0, 1, 1, 0), Of(471, 1, 67.0, 1, 0, 0), Of(466), Of(464), Of(462),
            Of(573, new byte[18]), Of(64, 0x000C0123, Areas(Area(0, 2, 9, 2)), Wide("Hiba"), Wide("Válassz"), Wide(null), Wide(null), Formula(Str("igen,nem")), Formula([])), Of(64, 0x006C0111, Areas(Area(0, 3, 9, 3)), Wide(null), Wide(null), Wide(null), Wide("súgó"), Formula(Raw(B(0x4C), Place(0, -1))), Formula([])),
            Of(681, Wide("\"1,5\",2")), Of(64, 0x000C0103, Areas(Area(0, 4, 9, 4)), Wide(null), Wide(null), Wide(null), Wide(null), Formula(Str("1,5,2")), Formula([])), Of(574),
            Of(35, B(2), B(14), S(0)), Of(1135), Of(1046, Head14(Areas(Area(0, 1, 9, 1))), 1, 0), Of(1048, Head14(), 4, 3, 0, -1, 0, 0, 0, S(0), 0, 0, 0, 0, Id(1), 1, Wide(null)), Of(1051, 0, B(0), B(100), B(1), B(0), B(1), S(4)), Of(1050, Head14(), 8, 0.0, 0, 0, 0), Of(1050, Head14(), 9, 0.0, 0, 0, 0), Of(1055, 0, Color(2, rgb: 0xFF0000)), Of(1055, 0, Color(2, rgb: 0)), Of(1156), Of(1049), Of(1047),
            Of(1046, Head14(Areas(Area(0, 5, 9, 5))), 1, 0), Of(1048, Head14(null, Raw(B(0x5A), S(1), Place(0, 0, false, false))), 1, 0, 1, 1, 3, 0, 0, S(2), 9, 0, 0, 0, Id(2), 1, Wide(null)), Of(505, 0, 1), Of(507, 0, S(0x8000), S(0), S(1), S(2), S(12), Color(2, rgb: 0xFFFF00)), Of(506), Of(1049), Of(1047), Of(1136), Of(36),
            Of(35, B(2), B(14), S(0)), Of(1054, new byte[22]), Of(1053, Head14(Areas(Area(0, 6, 9, 6)), Raw(B(0x3B), S(1), Spots(0, 0, 4, 0))), 0x010C0103, Wide(null), Wide(null), Wide(null), Wide(null)), Of(1154), Of(36),
            Of(35, B(2), B(14), S(0)), Of(1058), Of(1041, Head14(), S(0x1818), Enumerable.Range(0, 8).SelectMany(i => i == 0 ? Color(3, 4) : Color(0)).ToArray(), 0.0, 0.0, 1.5, 1), Of(1056), Of(1043, Head14(Areas(Area(0, 7, 0, 7)), Raw(B(0x3B), S(0), Spots(0, 0, 9, 0)))), Of(1057), Of(1042), Of(1059), Of(36)]);
        var first = Open(sample);
        Assert.Empty(first.Lost);
        foreach (var book in (Workbook[])[first, Again(first)])
        {
            var xml = book.Sheets[0].Xml;
            var rules = xml.Elements(Sheet.Ns + "conditionalFormatting").Elements().ToList();
            Assert.Equal(["cellIs", "cellIs", "beginsWith", "top10", "colorScale", "dataBar", "iconSet"], rules.Select(r => (string)r.Attribute("type")!));
            Assert.Equal(("greaterThan", "1", "3"), ((string?)rules[0].Attribute("operator"), (string?)rules[0].Attribute("stopIfTrue"), rules[0].Value));
            Assert.Equal(("A1=\"al\"", "al"), (rules[2].Value, (string?)rules[2].Attribute("text")));
            Assert.Equal(("1", "1", "10"), ((string?)rules[3].Attribute("bottom"), (string?)rules[3].Attribute("percent"), (string?)rules[3].Attribute("rank")));
            Assert.Equal(["min", "percentile", "formula"], rules[4].Descendants(Sheet.Ns + "cfvo").Select(e => (string)e.Attribute("type")!));
            Assert.Equal(("3TrafficLights2", "1", "0"), (Say(rules[6], "iconSet", "iconSet"), Say(rules[6], "iconSet", "reverse"), (string?)rules[6].Descendants(Sheet.Ns + "cfvo").Last().Attribute("gte")));
            var checks = xml.Element(Sheet.Ns + "dataValidations")!.Elements().ToList();
            Assert.Equal((3, "list", "information", "\"igen,nem\"", "Válassz"), (checks.Count, (string?)checks[0].Attribute("type"), (string?)checks[0].Attribute("errorStyle"), checks[0].Value, (string?)checks[0].Attribute("error")));
            Assert.Equal(("whole", "greaterThanOrEqual", "C1"), ((string?)checks[1].Attribute("type"), (string?)checks[1].Attribute("operator"), checks[1].Value));
            Assert.Equal("\"1,5\",2", checks[2].Descendants().Single(e => e.Name.LocalName == "list").Value);
            var newer = xml.Element(Sheet.Ns + "extLst")!;
            Assert.Equal("Lista!$A$1", newer.Descendants().Single(e => e.Name.LocalName == "cfRule" && (string?)e.Attribute("type") == "cellIs").Elements().First().Value);
            Assert.Equal("FFFFFF00", (string?)newer.Descendants(Sheet.Ns + "bgColor").Single().Attribute("rgb"));
            // The colour of the bars themselves stands in the old rule this one belongs to.
            Assert.Equal(["negativeFillColor", "axisColor"], newer.Descendants().Single(e => e.Name.LocalName == "dataBar").Elements().Skip(2).Select(e => e.Name.LocalName));
            Assert.Equal("Lista!$A$1:$A$5", newer.Descendants().Single(e => e.Name.LocalName == "formula1").Value);
            Assert.Equal(("column", "1.5"), newer.Descendants().Single(e => e.Name.LocalName == "sparklineGroup") is var g ? ((string?)g.Attribute("type"), (string?)g.Attribute("lineWeight")) : default);
        }
        Assert.Equal((new Rgb(0xFF0000), true), first.Sheets[0].LookAt(0, 0) is var look ? (look.Color!.Value, look.Bold) : default);
    }

    [Fact]
    public void TablesFiltersAndNotes()
    {
        var sample = Costs();
        var page = sample.Pages[0];
        var list = page.Parts.FindIndex(p => p.Id == "list");
        // The table with a filter of every kind, a row of totals and columns that work something out.
        page.Parts[list] = page.Parts[list] with
        {
            Bytes = Stream([Of(343, Area(0, 0, 6, 2), 0, 1, 1, 1, 0, -1, 0, -1, -1, -1, -1, 0, Wide("Kiadás"), Wide("Kiadás"), Wide("megjegyzés"), Wide(null), Wide(null), Wide(null)), Of(161, Area(0, 0, 5, 2)),
                Of(163, 0, S(0)), Of(165, 1, 0), Of(167, Wide("Rezsi")), Of(166), Of(164), Of(163, 1, S(1)), Of(165, 0, 0), Of(175, S(2026), S(3), 4, S(0), S(0), S(0), S(0), 0, 1), Of(166), Of(164), Of(163, 2, S(0)), Of(172, 1), Of(174, B(4), B(6), 100.0), Of(174, B(6), B(5), new byte[8], Wide("a*")), Of(173), Of(164), Of(162),
                Of(530, S(0), Area(1, 0, 5, 2)), Of(532, S(1), Area(1, 2, 5, 2), 0, 0, Wide(null)), Of(533), Of(532, S(2), Area(1, 0, 5, 0), 0, 0), Of(533), Of(531),
                Of(345, 3), Of(347, 1, 0, -1, -1, -1, 0, Wide(null), Wide("Mire"), Wide("Össz"), Wide(null), Wide(null), Wide(null)), Of(348), Of(347, 2, 2, -1, 0, 55, 0, Wide(null), Wide("Két\nsor"), Wide(null), Wide(null), Wide(null), Wide(null)), Of(348),
                Of(347, 3, 9, -1, -1, -1, 0, Wide(null), Wide("Mennyi"), Wide(null), Wide(null), Wide(null), Wide(null)), Of(351, B(0), Formula(Raw(Table(1, 16, 0, 0, id: 1), Int(2), B(5)))), Of(352, B(0), Formula(Raw(Table(1, 0, 2, 2, id: 1), Call(7, 1)))), Of(348), Of(346), Of(513, S(0x0D), Wide("TableStyleDark1")), Of(344)]),
        };
        sample.Rules.Add(Of(507, S(0), S(0), S(1), S(2), S(12), Color(2, rgb: 0xFF00FF)));
        sample.Texts[1] = Text("Két\nsor");
        var first = Open(sample);
        foreach (var book in (Workbook[])[first, Again(first)])
        {
            var table = Assert.Single(book.Tables);
            Assert.Equal(("Kiadás", 1, 1, "TableStyleDark1"), (table.Name, table.HeaderRows, table.TotalsRows, table.StyleName));
            Assert.Equal(["Mire", "Két\nsor", "Mennyi"], table.Columns);
            Assert.Equal(["Rezsi", "2026", "100", "a*"], table.Xml.Descendants().Where(e => e.Name.LocalName is "filter" or "dateGroupItem" or "customFilter").Select(e => (string?)e.Attribute("val") ?? (string?)e.Attribute("year")));
            Assert.Equal(("1", "1", "greaterThanOrEqual"), (Say(table.Xml, "autoFilter/filterColumn/filters", "blank"), (string?)table.Xml.Descendants(Sheet.Ns + "customFilters").Single().Attribute("and"), (string?)table.Xml.Descendants(Sheet.Ns + "customFilter").First().Attribute("operator")));
            Assert.Equal(["1", null], table.Xml.Descendants(Sheet.Ns + "sortCondition").Select(e => (string?)e.Attribute("descending")));
            Assert.Equal(["Kiadás[[#This Row],[Mire]]*2", "MAX(Kiadás[Mennyi])"], table.Xml.Descendants().Where(e => e.Name.LocalName is "calculatedColumnFormula" or "totalsRowFormula").Select(e => e.Value));
            // A look that is not in the list would make the file a damaged one.
            Assert.Equal(("0", null), ((string?)table.ColumnXml[1].Attribute("dataDxfId"), (string?)table.ColumnXml[1].Attribute("totalsRowDxfId")));
            Assert.Equal("Ez egy jegyzet.", book.Sheets[0].Notes.At(1, 0)?.Text);
        }
        Assert.Equal(["views"], first.Lost);

        // One that cannot be read leaves its cells; what refers to it keeps its results.
        page.Parts[list] = page.Parts[list] with { Bytes = Stream([Of(343, new byte[7])]) };
        var broken = Open(sample);
        Assert.Equal(["formulas", "tables", "views"], broken.Lost);
        Assert.Equal((0, 80_000), (broken.Tables.Count, At(broken, "C7").Number));
        Again(broken);
    }

    [Fact]
    public void LinksPicturesAndCharts()
    {
        var sample = new BinarySample().Add("Lap", Row(0), Label(0, "oda"));
        sample.Pages.Add(new Page("Diagram", [Of(651, S(1), Color(2, rgb: 0xFF0000), Wide("Diagram1")), Of(139), Of(141, S(2), 90, 0), Of(142), Of(140), Of(476, 0.7, 0.7, 0.75, 0.75, 0.3, 0.3), Of(652, 9, 600, 600, 1, S(1), S(1), Wide(null)), Of(550, Wide("d"))]) { Kind = "chartsheet" });
        var chart = OoxmlPackage.Read(ChartSample.Build());
        string drawing = chart.PartNames.First(p => p.StartsWith("xl/drawings/drawing", StringComparison.Ordinal)), one = chart.PartNames.First(p => p.StartsWith("xl/charts/chart", StringComparison.Ordinal));
        var page = sample.Pages[0];
        page.After.AddRange([Of(494, Area(0, 0, 0, 0), Wide("web"), Wide("hely"), Wide("tipp"), Wide("oda")), Of(494, Area(1, 0, 1, 0), Wide(""), Wide("Lap!B2"), Wide(""), Wide("")), Of(494, Area(2, 0, 2, 0), Wide("nincs"), Wide(""), Wide(""), Wide("")), Of(562, Wide("back"))]);
        page.Parts.Add(("web", "hyperlink", "https://example.org/", null, null));
        page.Parts.Add(("back", "image", "xl/media/image1.png", "image/png", [1, 2, 3]));
        var xml = "<xdr:wsDr xmlns:xdr=\"http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing\"/>";
        sample.Pages[1].Parts.Add(("d", "drawing", "xl/drawings/drawing1.xml", "application/vnd.openxmlformats-officedocument.drawing+xml", Encoding.UTF8.GetBytes(xml)));
        Assert.NotEmpty(chart.Bytes(drawing)!);
        Assert.NotEmpty(chart.Bytes(one)!);
        var first = Open(sample);
        // The link without a target is left out.
        Assert.Equal(["links"], first.Lost);
        foreach (var book in (Workbook[])[first, Again(first)])
        {
            Assert.Equal(["Lap", "Diagram"], book.Sheets.Select(s => s.Name));
            Assert.Equal((false, "chartsheet"), (book.Sheets[1].IsWorksheet, book.Sheets[1].Xml.Name.LocalName));
            Assert.Equal(("landscape", "1", "FFFF0000"), (Say(book.Sheets[1].Xml, "pageSetup", "orientation"), Say(book.Sheets[1].Xml, "sheetViews/sheetView", "zoomToFit"), Say(book.Sheets[1].Xml, "sheetPr/tabColor", "rgb")));
            Assert.Equal(["A1", "A2"], book.Sheets[0].Element("hyperlinks")!.Elements().Select(e => (string)e.Attribute("ref")!));
            var rel = book.Package!.Rel(book.Sheets[0].Part!, Say(book.Sheets[0].Xml, "picture", "id") ?? (string?)book.Sheets[0].Element("picture")!.Attribute(Sheet.RelNs + "id"));
            Assert.Equal([1, 2, 3], book.Package.Bytes(rel!.Target)!);
        }
    }

    // ---- Pivot tables ----

    /// <summary>Data with two fields, and a pivot table that sums them up.</summary>
    private static BinarySample Pivot(params OldSample.Rec[] more)
    {
        var sample = new BinarySample().Add("Adat", Row(0), Label(0, "Bolt"), Label(1, "Ár"), Row(1), Label(0, "Piac"), Number(1, 5), Row(2), Label(0, "Mall"), Number(1, 7)).Add("Kimutatás", Row(2), Label(0, "Bolt"), Label(1, "Össz"), Row(3), Label(0, "Mall"), Number(1, 7), Row(4), Label(0, "Piac"), Number(1, 5), Row(5), Label(0, "Végösszeg"), Number(1, 12));
        var name = Ms + "pivotCacheDefinition";
        var cache = Stream([Of(179, B(8), B(3), B(8), B(0x11), -1, 46_000.0, B(3), 2, Wide("Kis Éva"), Wide("records")), Of(185, 0, 0), Of(187, B(0), B(0), B(2), Wide("Adat"), Area(0, 0, 2, 1)), Of(188), Of(186), Of(181, 3),
            Of(183, S(4), 0, S(0), 0, 0, 0, Wide("Bolt")), Of(189, S(0x40B), 2), Of(191, S(2), 2, Wide("Piac"), Wide("Mall")), Of(192), Of(190), Of(184), Of(183, S(4), 0, S(0), 0, 0, 0, Wide("Ár")), Of(189, S(0x5C2), 0, 5.0, 7.0), Of(190), Of(184),
            Of(183, S(0x100), 0, S(0), 0, 0, 0, Wide("Dupla"), Formula(Raw(B(0x18), B(0x1D), 0, Int(2), B(5)))), Of(253, 1), Of(255, 1, B(1), B(0)), Of(256), Of(254), Of(184), Of(182), Of(35, B(2), B(14), S(0)), Of(1066, 0, B(0), 77), Of(1067), Of(36), Of(180)]);
        var table = Stream([Of(280, B(8), Raw(B(0x41), B(0x40), B(0), B(0xF0), B(0x65), B(0x0B), B(0x20), B(0xD9), B(2), B(0), B(0)), B(2), B(0), B(8), B(3), -1, S(1), S(0), 0, 4, Wide("Kimutatás1"), Wide("Értékek")), Of(314, Area(2, 0, 5, 1), 3, 3, 1, 0, 0), Of(313), Of(287, 3),
            Of(285, B(1), S(1), B(0x10), -1, 0x4A15F, 10, -1), Of(283, 3), Of(282, B(0), S(0), 1), Of(281), Of(282, B(0), S(1), 0), Of(281), Of(282, B(1), S(0), -1), Of(281), Of(284), Of(286), Of(285, B(8), S(1), B(0x10), -1, 0x4A15F, 10, -1), Of(286), Of(285, B(0), S(0), B(0x10), -1, 0x4A158, 10, -1), Of(286), Of(288),
            Of(309, 1, 0), Of(310), Of(299, 3), .. Enumerable.Range(0, 3).SelectMany(i => (OldSample.Rec[])[Of(297, S(0), B(i == 2 ? 13 : 0), B(0), 1, 0), Of(388, i == 2 ? 0 : i), Of(389), Of(298)]), Of(300), Of(301, 1), Of(297, S(0), B(0), B(0), 0, 0), Of(298), Of(302), Of(295, 1), Of(293, 1, 0, 0, 0, 0, 3, B(1), Wide("Össz")), Of(294), Of(296),
            .. more, Of(513, S(0x33), Wide("PivotStyleLight16")), Of(315)]);
        sample.Tail.AddRange([Of(384), Of(386, 4, Wide("cache")), Of(387), Of(385)]);
        sample.Parts.Add(("cache", "pivotCacheDefinition", "xl/pivotCache/pivotCacheDefinition1.bin", name, cache));
        sample.Parts.Add(("lines", "pivotCacheRecords", "xl/pivotCache/pivotCacheRecords1.bin", Ms + "pivotCacheRecords", Stream([Of(193, 2), Of(33, 0, 5.0), Of(33, 1, 7.0), Of(194)])));
        sample.Pages[1].Parts.Add(("pivot", "pivotTable", "xl/pivotTables/pivotTable1.bin", Ms + "pivotTable", table));
        return sample;
    }

    private static byte[] Tied(BinarySample sample)
    {
        var package = sample.Package();
        package.SetRels("xl/pivotCache/pivotCacheDefinition1.bin", [new PartRel("records", OoxmlPackage.OfficeRel + "/pivotCacheRecords", "xl/pivotCache/pivotCacheRecords1.bin", false)]);
        package.SetRels("xl/pivotTables/pivotTable1.bin", [new PartRel("cache", OoxmlPackage.OfficeRel + "/pivotCacheDefinition", "xl/pivotCache/pivotCacheDefinition1.bin", false)]);
        package.SetRels("xl/workbook.bin", package.Rels("xl/workbook.bin").Where(r => r.Id != "lines"));
        return package.ToBytes();
    }

    [Fact]
    public void PivotTablesComeAlong()
    {
        // With a look for a part of it, sorted by its numbers, and only its largest ones shown.
        var book = XlsxReader.Read(Tied(Pivot(Of(305, 1), Of(303, S(1), 0), Of(247, -1, B(1), B(0x22), S(0)), Of(249, 1), Of(251, 0, 1, S(1), B(1)), Of(382, 1), Of(383), Of(252), Of(250), Of(248), Of(304), Of(306),
            Of(599, 1), Of(601, 0, -1, 1, -1, 1, 0, -1, S(0)), Of(161, new byte[16]), Of(163, 0, S(0)), Of(170, B(5), 3.0, 3.0), Of(164), Of(162), Of(602), Of(600), Of(35, B(2), B(14), S(0)), Of(1062, 0, B(0), 0, Wide("leírás"), Wide(null), Wide(null)), Of(1063), Of(36))), Hu);
        Assert.Empty(book.Lost);
        var again = Again(book);
        foreach (var b in new[] { book, again })
        {
            var package = b.Package!;
            var xml = package.Xml(package.RelOfKind(b.Sheets[1].Part!, "pivotTable")!.Target)!;
            Assert.Equal(("Kimutatás1", "A3:B6", "1", "1", "1"), ((string?)xml.Attribute("name"), Say(xml, "location", "ref"), Say(xml, "location", "firstHeaderRow"), Say(xml, "location", "firstDataRow"), Say(xml, "location", "firstDataCol")));
            Assert.Equal(["axisRow", null, null], xml.Element(Sheet.Ns + "pivotFields")!.Elements().Select(e => (string?)e.Attribute("axis")));
            Assert.Equal(["1:", "0:1", ":"], xml.Descendants(Sheet.Ns + "item").Select(e => $"{(string?)e.Attribute("x")}:{(string?)e.Attribute("h")}"));
            Assert.Equal(("Össz", "1", "3"), (Say(xml, "dataFields/dataField", "name"), Say(xml, "dataFields/dataField", "fld"), Say(xml, "dataFields/dataField", "numFmtId")));
            Assert.Equal(("count", "3"), (Say(xml, "filters/filter", "type"), Say(xml, "filters/filter/autoFilter/filterColumn/top10", "val")));
            Assert.Equal(("0", "1", "1"), (Say(xml, "formats/format/pivotArea", "dataOnly"), Say(xml, "formats/format/pivotArea", "labelOnly"), Say(xml, "formats/format/pivotArea/references/reference/x", "v")));
            var part = package.RelOfKind(package.MainPart!, "pivotCacheDefinition")!.Target;
            var cache = package.Xml(part)!;
            Assert.Equal(["Piac", "Mall"], cache.Descendants(Sheet.Ns + "s").Select(e => (string)e.Attribute("v")!));
            Assert.Equal(["0", "5", "1", "7"], package.Xml(package.RelOfKind(part, "pivotCacheRecords")!.Target)!.Elements().Elements().Select(e => (string)e.Attribute("v")!));
            Assert.Equal("Ár*2", cache.Descendants(Sheet.Ns + "cacheField").Last() is var f ? (string?)f.Attribute("formula") : null);
            Assert.Equal(("A1:B3", "Adat"), (Say(cache, "cacheSource/worksheetSource", "ref"), Say(cache, "cacheSource/worksheetSource", "sheet")));
        }
    }

    // ---- Found in a review ----

    /// <summary>Formulas of a rule stand for the corner of all its areas together, although the file may begin with another one.</summary>
    [Fact]
    public void RulesOverSeveralAreas()
    {
        var left = Raw(B(0x4C), Place(0, -1));
        var areas = Areas(Area(9, 3, 11, 3), Area(1, 1, 3, 1));
        var sample = new BinarySample().Add("Egy", Row(1), Number(0, 1), Number(1, 2), Row(9), Number(2, 5), Number(3, 6));
        sample.Rules.Add(Of(507, S(0), S(0), S(1), S(5), S(12), Color(2, rgb: 0xFF0000)));
        sample.Pages[0].After.AddRange([Of(461, 1, 0, areas), Colouring(1, 0, 0, 1, 5, 0, null, left), Of(464), Of(462), Of(573, new byte[18]), Of(64, 0x004C0101, areas, Wide(null), Wide(null), Wide(null), Wide(null), Formula(left), Formula([])), Of(574)]);
        var book = Open(sample);
        foreach (var b in (Workbook[])[book, Again(book)])
        {
            Assert.Equal("A2", b.Sheets[0].Xml.Element(Sheet.Ns + "conditionalFormatting")!.Value);
            Assert.Equal("A2", b.Sheets[0].Xml.Element(Sheet.Ns + "dataValidations")!.Value);
            Assert.Equal((new Rgb(0xFF0000), new Rgb(0xFF0000)), (b.Sheets[0].LookAt(1, 1).Color, b.Sheets[0].LookAt(9, 3).Color));
        }
    }

    /// <summary>One formula filled down over part of another: the area of the second one still begins where the first one does.</summary>
    [Fact]
    public void SharedFormulasOverEachOther()
    {
        byte[] Points(int row) => Raw(B(1), row);
        var left = Raw(B(0x4C), Place(0, -1));
        var sample = new BinarySample().Add("Egy", Row(1), Number(0, 2), Calc(1, Points(1), 102.0, Raw(1)), Of(427, Area(1, 1, 3, 1), Formula(Raw(left, Int(100), B(3)))), Calc(2, Points(1), 204.0, Raw(2)), Of(427, Area(1, 1, 3, 2), Formula(Raw(left, Int(2), B(5)))),
            Row(2), Number(0, 3), Calc(1, Points(1), 103.0, Raw(1)), Calc(2, Points(1), 206.0, Raw(2)));
        Assert.Equal(["A2+100", "B2*2", "A3+100", "B3*2"], new[] { "B2", "C2", "B3", "C3" }.Select(a => FormulaAt(Open(sample), a)));
    }

    /// <summary>The name of the workbook, on a sheet with a name of its own that is spelled the same: nobody could tell them apart there.</summary>
    [Fact]
    public void ANameThatIsThereTwice()
    {
        var sample = new BinarySample().Add("Egy", Row(0), Calc(0, Raw(B(0x43), 1), 1.0), Calc(1, Raw(B(0x43), 2), 2.0)).Add("Kettő", Row(0), Calc(0, Raw(B(0x43), 1), 1.0));
        sample.Tail.AddRange([Name("X", Int(1)), Name("X", Int(2), sheet: 0)]);
        var book = Open(sample);
        Assert.Equal([null, "X"], new[] { "A1", "B1" }.Select(a => FormulaAt(book, a)));
        Assert.Equal("X", FormulaAt(book, "A1", 1));
        book.Calculator.RecalculateAll();
        Assert.Equal([1.0, 2, 1], new[] { At(book, "A1"), At(book, "B1"), At(book, "A1", 1) }.Select(v => v.Number));
        Assert.Equal((1, "formulas"), (book.LostFormulas, Assert.Single(book.Lost)));
    }

    [Fact]
    public void AFunctionMayHaveManyArguments()
    {
        var many = Raw([.. Enumerable.Range(0, 200).Select(i => (object)Int(i)), Call(4, 200)]);
        var book = Open(new BinarySample().Add("Egy", Row(0), Calc(0, many, 19_900.0)));
        Assert.Empty(book.Lost);
        book.Calculator.RecalculateAll();
        Assert.Equal(19_900, At(book, "A1").Number);
    }

    [Fact]
    public void ManyMergedAreasInAnyOrder()
    {
        var sample = new BinarySample().Add("Egy", Row(0), Number(0, 1));
        // Excel begins somewhere in the middle and goes on at the top.
        var rows = Enumerable.Range(0, 25_000).Select(i => (i + 2_500) % 25_000 * 2).ToList();
        sample.Pages[0].After.AddRange([Of(177, rows.Count), .. rows.Select(r => Of(176, Area(r, 0, r, 1))), Of(178)]);
        var book = Open(sample);
        Assert.Equal((25_000, 0), (book.Sheets[0].Merges.Count, book.Lost.Count));
        // Those that lie over each other: the later one goes, wherever it stands.
        var over = new BinarySample().Add("Egy", Row(0), Number(0, 1));
        over.Pages[0].After.AddRange([Of(177, 5), Of(176, Area(20, 0, 22, 1)), Of(176, Area(5, 0, 5, 1)), Of(176, Area(30, 0, 30, 1)), Of(176, Area(6, 0, 6, 1)), Of(176, Area(21, 1, 24, 3)), Of(178)]);
        var damaged = Open(over);
        Assert.Equal((4, "damaged"), (damaged.Sheets[0].Merges.Count, Assert.Single(damaged.Lost)));
        Again(damaged);
    }

    /// <summary>A table that can be named, but not read, leaves nothing behind: neither its sheet nor a formula speaks of it.</summary>
    [Fact]
    public void ATableThatFailsIsGoneEverywhere()
    {
        var sample = Costs();
        var page = sample.Pages[0];
        var list = page.Parts.FindIndex(p => p.Id == "list");
        page.Parts[list] = page.Parts[list] with
        {
            Bytes = Stream([Of(343, Area(0, 0, 6, 2), 0, 1, 1, 1, 0, -1, 0, -1, -1, -1, -1, 0, Wide("Kiadás"), Wide("Kiadás"), Wide(null), Wide(null), Wide(null), Wide(null)), Of(345, 3),
                .. new[] { "Mire", "Mikor", "Mennyi" }.SelectMany((n, i) => (OldSample.Rec[])[Of(347, i == 2 ? 1 : i + 1, 0, -1, -1, -1, 0, Wide(null), Wide(n), Wide(null), Wide(null), Wide(null), Wide(null)), Of(348)]), Of(346), Of(344)]),
        };
        var book = Open(sample);
        Assert.Equal(["formulas", "tables", "views"], book.Lost);
        Assert.Empty(book.Tables);
        Assert.Null(book.Sheets[0].Xml.Element(Sheet.Ns + "tableParts"));
        Assert.Null(book.Package!.RelOfKind(book.Sheets[0].Part!, "table"));
        Again(book);
    }

    /// <summary>A workbook open in two windows has a view of a sheet for each.</summary>
    [Fact]
    public void TwoWindows()
    {
        var sample = new BinarySample().Add("Egy", Row(0), Number(0, 1));
        OldSample.Rec View(int window, int zoom) => Of(137, S(0x3DE), 0, 0, 0, B(64), B(0), S(0), S(zoom), S(0), S(0), S(0), window);
        sample.Pages[0].Before.AddRange([Of(133), View(0, 80), Of(138), View(1, 150), Of(138), View(1, 90), Of(138), View(7, 90), Of(138), Of(134)]);
        sample.Head.AddRange([Of(135), .. Enumerable.Range(0, 2).Select(_ => Of(158, 0, 0, 20_000, 10_000, 600, 0, 0, B(0x78))), Of(136)]);
        var book = Open(sample);
        Assert.Equal(["0:80", "1:150"], book.Sheets[0].Xml.Element(Sheet.Ns + "sheetViews")!.Elements().Select(v => (string?)v.Attribute("workbookViewId") + ":" + (string?)v.Attribute("zoomScale")));
        Again(book);
    }

    [Theory]
    [InlineData(304), InlineData(559), InlineData(482), InlineData(602)]
    public void AnEndWithoutABeginningIsNoReasonToRefuseAll(int kind)
    {
        var book = XlsxReader.Read(Tied(Pivot(Of(kind))), Hu);
        Assert.Equal(["pivots"], book.Lost);
        Assert.Equal(12, At(book, "B6", 1).Number);
    }

    [Fact]
    public void WhatIsNotKnownInAPivotTableLeavesItOut()
    {
        // A record of cubes: half a table would show wrong numbers, so there is none, and its cells stay.
        var book = XlsxReader.Read(Tied(Pivot(Of(316, 1), Of(317))), Hu);
        Assert.Equal(["pivots"], book.Lost);
        Assert.Equal(12, At(book, "B6", 1).Number);
        Assert.Null(book.Package!.RelOfKind(book.Sheets[1].Part!, "pivotTable"));
        Again(book);
    }

    [Fact]
    public void SlicersNeedWhatTheyChooseFrom()
    {
        const string X14Rel = "http://schemas.microsoft.com/office/2007/relationships/";
        static BinarySample With(int cache)
        {
            var sample = Pivot();
            sample.Tail.AddRange([Of(35, B(2), B(14), S(0)), Of(1070), Of(1072, 8, S(2), Encoding.Unicode.GetBytes("sc")), Of(1073), Of(1071), Of(36)]);
            sample.Parts.Add(("sc", X14Rel + "slicerCache", "xl/slicerCaches/slicerCache1.bin", Ms + "slicerCache", Stream([Of(1075), Of(1077, Wide("Szeletelő_Bolt"), Wide("Bolt")), Of(1085, 1, 2, Wide("Kimutatás1")), Of(1100, 0, cache, B(0x35)), Of(1102, 2, 1, B(1), 0, B(1)), Of(1101), Of(1078), Of(1076)])));
            var page = sample.Pages[1];
            page.After.AddRange([Of(550, Wide("d")), Of(35, B(2), B(14), S(0)), Of(1079), Of(1081, 8, S(1), Encoding.Unicode.GetBytes("s")), Of(1082), Of(1080), Of(36)]);
            page.Parts.Add(("s", X14Rel + "slicer", "xl/slicers/slicer1.bin", Ms + "slicer", Stream([Of(1115), Of(1083, B(3), 0, 1, 0, 250_000, Wide("Bolt"), Wide("Szeletelő_Bolt"), Wide("Bolt")), Of(1084), Of(1116)])));
            page.Parts.Add(("d", "drawing", "xl/drawings/drawing1.xml", "application/vnd.openxmlformats-officedocument.drawing+xml", Encoding.UTF8.GetBytes(
                "<xdr:wsDr xmlns:xdr=\"http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing\" xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\"><xdr:absoluteAnchor><xdr:pos x=\"0\" y=\"0\"/><xdr:ext cx=\"1828800\" cy=\"1428750\"/><xdr:graphicFrame macro=\"\"><xdr:nvGraphicFramePr><xdr:cNvPr id=\"2\" name=\"Bolt\"/><xdr:cNvGraphicFramePr/></xdr:nvGraphicFramePr>"
                + "<xdr:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"0\" cy=\"0\"/></xdr:xfrm><a:graphic><a:graphicData uri=\"http://schemas.microsoft.com/office/drawing/2010/slicer\"><sle:slicer xmlns:sle=\"http://schemas.microsoft.com/office/drawing/2010/slicer\" name=\"Bolt\"/></a:graphicData></a:graphic></xdr:graphicFrame><xdr:clientData/></xdr:absoluteAnchor></xdr:wsDr>")));
            return sample;
        }
        var book = XlsxReader.Read(Tied(With(77)), Hu);
        Assert.Empty(book.Lost);
        var package = Again(book).Package!;
        Assert.Equal("77", (string?)package.Xml(package.RelOfKind(package.MainPart!, "slicerCache")!.Target)!.Descendants().Single(e => e.Name.LocalName == "tabular").Attribute("pivotCacheId"));
        Assert.NotNull(package.RelOfKind(book.Sheets[1].Part!, "slicer"));
        Assert.Contains("slicerList", book.Sheets[1].Element("extLst")!.ToString());

        // The data it chooses from are not there: neither it nor its frame stays.
        book = XlsxReader.Read(Tied(With(5)), Hu);
        Assert.Equal(["slicers"], book.Lost);
        Assert.Null(book.Package!.RelOfKind(book.Sheets[1].Part!, "slicer"));
        Assert.Null(book.Sheets[1].Element("extLst"));
        Assert.DoesNotContain("graphicFrame", Encoding.UTF8.GetString(book.Package.Bytes("xl/drawings/drawing1.xml")!));
        Again(book);
    }

    // ---- The rest ----

    [Fact]
    public void QueriesComeAlong()
    {
        var sample = new BinarySample().Add("Adat", Row(0), Number(0, 1));
        sample.Parts.Add(("con", "connections", "xl/connections.bin", Ms + "connections", Stream([Of(429), Of(201, B(8), B(0), B(2), B(0), S(0), S(0x50), S(8), 5, 1, 1, B(0), Wide("Lekérdezés")), Of(203, 2, B(2), Wide("Provider=X"), Wide("SELECT 1")), Of(204), Of(202), Of(430)])));
        sample.Pages[0].Parts.Add(("q", "queryTable", "xl/queryTables/queryTable1.bin", Ms + "queryTable", Stream([Of(447, 0x49A49, S(0), 1, Wide("Lekérdezés")), Of(448)])));
        var book = Open(sample);
        Assert.Empty(book.Lost);
        var package = Again(book).Package!;
        var one = package.Xml(package.RelOfKind(package.MainPart!, "connections")!.Target)!;
        Assert.Equal(("Lekérdezés", "5", "SELECT 1"), (Say(one, "connection", "name"), Say(one, "connection", "type"), Say(one, "connection/dbPr", "command")));
        // One of a kind that is not known: then none of them, for they belong together.
        sample.Parts[0] = sample.Parts[0] with { Bytes = Stream([Of(429), Of(201, new byte[40]), Of(205, 1), Of(430)]) };
        book = Open(sample);
        Assert.Equal(["queries"], book.Lost);
        Assert.Null(book.Package!.RelOfKind(book.Sheets[0].Part!, "queryTable"));
        Again(book);
    }

    /// <summary>The samples of the window test are sound ones.</summary>
    [Fact]
    public void TheSampleOfTheWindowTest()
    {
        var book = Open(CostsWithMacro());
        Assert.Equal(["views"], book.Lost);
        Assert.Equal((80_000, "SUM(Kiadás[Mennyi])"), (At(book, "C7").Number, FormulaAt(book, "C7")));
        Assert.Contains("HaviÖsszesítő", VbaProject.Of(book)!.Modules.Single(m => m.Name == "Module1").Text);
        Assert.True(XlsxWriter.HasMacros(book));
        Assert.Contains("HaviÖsszesítő", VbaProject.Of(Again(book, XlsxKind.MacroWorkbook))!.Modules.Single(m => m.Name == "Module1").Text);
        Assert.False(XlsxWriter.HasMacros(Again(book)));
    }

    [Fact]
    public void WhatHasNoPlaceIsListed()
    {
        var sample = new BinarySample();
        sample.Pages.Add(new Page("Makrólap", [Of(145), Of(146)]) { Kind = "macrosheet" });
        sample.Add("Adatok", Row(0), Calc(0, Raw(B(0x5A), S(0), Place(0, 0)), 3.0), Number(1, 1)).WithReferences();
        sample.Tail.AddRange([Name("Oda", Raw(B(0x3A), S(1), Place(0, 0, false, false))), Name("Auto", Raw(B(0x3A), S(0), Place(0, 0, false, false)), sheet: 0), Of(397, new byte[60]), Of(2121)]);
        sample.Head.AddRange([Of(2071, Wide("C:\\Users\\valaki\\titkos\\")), Of(676, new byte[20])]);
        sample.Pages[1].After.AddRange([Of(422), Of(423, new byte[48]), Of(477, S(0x0F)), Of(424), Of(425), Of(3999, new byte[4])]);
        sample.Parts.Add(("later", "later", "xl/later.bin", Ms + "later", [1, 2, 3]));
        var book = Open(sample);
        Assert.Equal(["dataModel", "newer", "oldMacros", "views", "writeLock"], book.Lost);
        Assert.Equal("Adatok", Assert.Single(book.Sheets).Name);
        // A reference to a sheet that is left out leads nowhere; the settings of another view are none of this one.
        Assert.Equal("#REF!", FormulaAt(book, "A1"));
        Assert.Null(book.Sheets[0].Element("printOptions"));
        Assert.Equal(["Oda"], book.Names.Select(n => n.Name));
        Again(book);
        // Excel notes the folder the file lies in, with the name of the user: that does not go any further.
        var file = OoxmlPackage.Read(XlsxWriter.Write(book));
        Assert.All(file.PartNames, p => Assert.DoesNotContain("titkos", Encoding.UTF8.GetString(file.Bytes(p)!)));
    }

    [Fact]
    public void SheetNamesAreMadeFit()
    {
        var sample = new BinarySample().Add("a/b").Add("A_B").Add("").Add(new string('x', 40));
        Assert.Equal(["a_b", "A_B (2)", "Sheet3", new string('x', 31)], Open(sample).Sheets.Select(s => s.Name));
        Again(Open(sample));
    }

    [Fact]
    public void LockedOnesOpenWithTheirPassword()
    {
        var plain = Costs().File();
        var locked = ProtectedFile.Make(plain, "Szőlő 12");
        Assert.True(ProtectedFile.IsOne(locked));
        Assert.Null(ProtectedFile.Read(locked).Open("szőlő 12"));
        Assert.Equal(80_000, At(XlsxReader.Read(ProtectedFile.Read(locked).Open("Szőlő 12")!, Hu), "C7").Number);
    }

    [Fact]
    [Trait("Category", "Speed")]
    public void LargeOnesOpenInTime()
    {
        const int Rows = 60_000;
        var cells = new List<OldSample.Rec>(Rows * 7);
        var product = Raw(B(0x4C), Place(0, -1), Int(3), B(5));
        for (var r = 0; r < Rows; r++)
        {
            cells.AddRange([BinarySample.Row(r), Number(0, r), Calc(1, Raw(B(1), 0), r * 3.0, Raw(1))]);
            if (r == 0)
            {
                cells.Add(Of(427, Area(0, 1, Rows - 1, 1), Formula(product)));
            }
            cells.AddRange([Shared(2, r % 500), Number(3, r / 7.0), Of(4, 4, 0, B(r & 1))]);
        }
        var sample = new BinarySample().Add("Nagy", [.. cells]);
        sample.Texts.AddRange(Enumerable.Range(0, 500).Select(i => Text("szöveg " + i)));
        var file = sample.File();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var book = XlsxReader.Read(file, Hu);
        var time = clock.Elapsed;
        Assert.Equal(((Rows - 1) * 3.0, "szöveg 499", $"A{Rows}*3"), (At(book, "B" + Rows).Number, At(book, "C" + Rows).Text, FormulaAt(book, "B" + Rows)));
        Assert.True(time.TotalSeconds < 12, time.ToString());
    }

    [Fact]
    public void DamagedOnesOpenOrSayWhyNot()
    {
        var sample = CostsWithMacro();
        var extra = Pivot();
        sample.Pages[1].Cells.AddRange([Row(0), Of(49, 1), Calc(0, Raw(B(1), 0), 1.0, Raw(0)), Of(426, Area(0, 0, 2, 0), B(0), Formula(Raw(Range(0, 0, 1, 0), Call(83, 1)))), Of(62, 3, 0, B(1), Wide("gazdag"), 1, S(0), S(1)), Row(1), Calc(1, Raw(B(0x5A), S(0), Place(0, 0)), "x")]);
        sample.Pages[1].After.AddRange([Of(177, 1), Of(176, Area(4, 0, 6, 1)), Of(178), Of(461, 1, 0, Areas(Area(0, 0, 9, 0))), Colouring(1, 0, 0, 3, 5, 2, null, Int(3)), Of(464), Of(462), Of(573, new byte[18]), Of(64, 0x000C0123, Areas(Area(0, 2, 9, 2)), Wide("Hiba"), Wide("Válassz"), Wide(null), Wide(null), Formula(Str("igen,nem")), Formula([])), Of(574), Of(476, 0.5, 0.6, 0.7, 0.8, 0.2, 0.3), Of(478, 9, 80, 600, 600, 2, 3, 1, 0, S(0x82), Wide(null))]);
        sample.Tail.Add(Name("Név", Raw(B(0x3A), S(0), Place(0, 0, false, false))));
        sample.Rules.Add(Of(507, S(0), S(0), S(1), S(2), S(12), Color(2, rgb: 0xFF00FF)));
        sample.Formats.Add(Of(44, S(164), Wide("0.0")));
        var files = new[] { sample.Package(), OoxmlPackage.Read(Tied(extra)) };
        var random = new Random(5);
        int opened = 0, refused = 0;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var unsound = new SortedDictionary<string, int>(StringComparer.Ordinal);
        // MATRIX_LONG=<seed>x<rounds> goes on for longer, with other damages; <seed>x<first>x<rounds> leaves out those before, to come back to one.
        var asked = Environment.GetEnvironmentVariable("MATRIX_LONG")?.Split('x');
        var rounds = asked is null ? 800 : int.Parse(asked[^1], CultureInfo.InvariantCulture);
        random = asked is null ? random : new Random(int.Parse(asked[0], CultureInfo.InvariantCulture));
        for (var i = 0; i < rounds; i++)
        {
            var good = files[i % 4 == 3 ? 1 : 0];
            var broken = good.Clone();
            // Macros have damages, and tests, of their own.
            var parts = good.PartNames.Where(p => p.EndsWith(".bin", StringComparison.Ordinal) && !p.Contains("vba", StringComparison.Ordinal)).ToList();
            for (var n = random.Next(1, 4); n > 0; n--)
            {
                var part = parts[random.Next(parts.Count)];
                var bytes = (byte[])broken.Bytes(part)!.Clone();
                for (var k = random.Next(1, 5); k > 0 && bytes.Length > 0; k--)
                {
                    bytes[random.Next(bytes.Length)] = random.Next(3) == 0 ? (byte)0xFF : (byte)random.Next(256);
                }
                broken.Set(part, i % 10 == 0 ? bytes[..random.Next(bytes.Length)] : bytes);
            }
            if (asked is { Length: 3 } && i < int.Parse(asked[1], CultureInfo.InvariantCulture))
            {
                continue;
            }
            if (asked is not null)
            {
                File.WriteAllBytes(Path.Combine(Path.GetTempPath(), $"matrix-fuzz-{asked[0]}.xlsb"), broken.ToBytes());
            }
            try
            {
                var book = XlsxReader.Read(broken.ToBytes(), Hu);
                opened++;
                if (i % 5 == 0)
                {
                    // What opens can be saved, and is a sound file then.
                    var file = XlsxWriter.Write(book);
                    XlsxWriter.Verify(book, file);
                    PreservationTests.AssertValid(file);
                }
            }
            catch (FileOpenException)
            {
                refused++;
            }
            catch (Exception e)
            {
                unsound[System.Text.RegularExpressions.Regex.Replace(e.Message.Split('\n')[0] + (e is Xunit.Sdk.XunitException ? "" : e.ToString()), @"\[\d+\]|'-?[\d.E+]+'", "")] = i;
            }
        }
        Assert.True(unsound.Count == 0, string.Join("\n", unsound.Select(u => u.Value + ": " + u.Key)));
        Assert.True(opened > rounds * 4 / 10 && refused > rounds / 80, $"{opened} opened, {refused} refused");
        Assert.True(asked is not null || clock.Elapsed.TotalSeconds < 120, clock.Elapsed.ToString());
    }
}
