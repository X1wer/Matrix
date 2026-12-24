// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using Matrix.Common.Files;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Xunit;

namespace Matrix.Tests;

/// <summary>Sheets are read in two ways, a quick one and a thorough one: what comes out has to be the same, whatever the file looks like.</summary>
public class ScannerTests
{
    private static readonly CultureInfo Hu = CultureInfo.GetCultureInfo("hu-HU");

    private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    /// <summary>A workbook with one sheet, whose XML is given.</summary>
    private static byte[] File(byte[] sheet)
    {
        var p = OoxmlPackage.Read(XlsxWriter.Write(new Calc().Fill("A1", "egy|kettő|<három> & más").Book));
        p.Set("xl/worksheets/sheet1.xml", sheet);
        return p.ToBytes();
    }

    /// <summary>What was read, in words.</summary>
    private static string Read(byte[] file)
    {
        try
        {
            var book = XlsxReader.Read(file, Hu);
            var text = new StringBuilder();
            foreach (var s in book.Sheets.Where(s => s.IsWorksheet))
            {
                text.Append(s.Name).Append(' ').Append(s.Xml).Append('\n');
                foreach (var (row, data) in s.Cells.Rows())
                {
                    var p = data.Props;
                    text.Append($"row {row}: {p.Height} {p.CustomHeight} {p.Hidden} {p.Style} {p.Outline} {string.Join(' ', p.Attributes ?? [])}\n");
                    for (var i = 0; i < data.Count; i++)
                    {
                        var c = data.CellAt(i);
                        text.Append($"  {A1.Cell(row, data.ColAt(i))} {c.Constant.Kind} [{c.Constant}] s{c.Style} {string.Join(' ', c.Extra?.Attributes ?? [])} {c.Extra?.Rich} {string.Concat(c.Extra?.Elements ?? [])}");
                        if (c.Formula is { } f)
                        {
                            text.Append($" ={f.FileText(row, data.ColAt(i))} {f.Kind} {f.ArrayArea} {string.Join(' ', f.Attributes ?? [])} {f.Result.Kind} [{f.Result}] {f.HasStoredResult} {f.CanCalculate} {f.Results?.Rows}x{f.Results?.Cols}");
                        }
                        text.Append('\n');
                    }
                }
            }
            return text.ToString();
        }
        catch (FileOpenException e)
        {
            return e.Problem.ToString();
        }
    }

    /// <summary>A comment in front of the rows is not for the quick reader.</summary>
    private static byte[] Thorough(string sheet) => Encoding.UTF8.GetBytes(sheet.Replace("<sheetData", "<!-- --><sheetData", StringComparison.Ordinal));

    private static string Sheet(string rows, string? root = null, string declaration = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n") =>
        declaration + (root ?? $"<worksheet xmlns=\"{Main}\" xmlns:x14ac=\"http://schemas.microsoft.com/office/spreadsheetml/2009/9/ac\">") + "<cols><col min=\"1\" max=\"2\" width=\"12\"/></cols><sheetData>" + rows + "</sheetData><pageMargins left=\"1\" right=\"1\" top=\"1\" bottom=\"1\" header=\"0\" footer=\"0\"/></worksheet>";

    [Theory]
    [InlineData("<row r=\"1\"><c r=\"A1\"><v>1.5</v></c><c r=\"B1\" s=\"0\" t=\"s\"><v>1</v></c><c r=\"C1\" t=\"b\"><v>1</v></c><c r=\"D1\" t=\"e\"><v>#N/A</v></c><c r=\"E1\"/></row>")]
    [InlineData("<row r=\"2\" spans=\"1:3\" ht=\"20.5\" customHeight=\"1\" x14ac:dyDescent=\"0.25\" thickBot=\"1\"><c r=\"B2\"><v>1</v></c></row><row r=\"5\" hidden=\"1\" outlineLevel=\"2\" s=\"7\" customFormat=\"1\"/>")]
    [InlineData("<row><c><v>1</v></c><c><v>2</v></c></row><row><c t=\"s\"><v>2</v></c></row>")]
    [InlineData("<row r=\"3\"><c r=\"C3\"><v>1</v></c><c><v>2</v></c><c r=\"A3\"><v>3</v></c><c><v>4</v></c></row><row r=\"1\"><c r=\"A1\"><v>5</v></c></row><row r=\"3\"><c r=\"D3\"><v>6</v></c></row>")]
    [InlineData("<row r=\"1\"><c r=\"A1\" t=\"str\"><f>\"&lt;a&gt; &amp;amp; \"&amp;1</f><v>&lt;a&gt; &amp;amp; 1&#10;&#x151;</v></c><c r=\"B1\"><f>A1*2</f></c><c r=\"C1\"><f>1+</f><v>7</v></c></row>")]
    [InlineData("<row r=\"1\"><c r=\"A1\"><f t=\"shared\" ref=\"A1:A3\" si=\"0\">B1+1</f><v>1</v></c></row><row r=\"2\"><c r=\"A2\"><f t=\"shared\" si=\"0\"/><v>1</v></c></row><row r=\"3\"><c r=\"A3\"><f t=\"shared\" si=\"0\"></f><v>1</v></c></row>")]
    [InlineData("<row r=\"1\"><c r=\"A1\"><f t=\"array\" ref=\"A1:B2\" ca=\"1\">{1,2;3,4}</f><v>1</v></c><c r=\"B1\"><v>2</v></c></row><row r=\"2\"><c r=\"A2\"><v>3</v></c><c r=\"B2\" s=\"0\"><v>4</v></c></row>")]
    [InlineData("<row r=\"1\"><c r=\"A1\"><f t=\"dataTable\" ref=\"A1:A2\" dt2D=\"1\" dtr=\"1\" r1=\"B1\" r2=\"B2\"/><v>1</v></c><c r=\"B1\"><f xml:space=\"preserve\"> 1 + 1 </f><v>2</v></c></row>")]
    [InlineData("<row r=\"1\"><c r=\"A1\" t=\"inlineStr\"><is><t xml:space=\"preserve\"> egy &amp; más _x0041_ </t></is></c><c r=\"B1\" t=\"inlineStr\"><is><r><rPr><b/></rPr><t>vastag</t></r><r><t> nem</t></r></is></c><c r=\"C1\" t=\"inlineStr\"><is><t/></is></c></row>")]
    [InlineData("<row r=\"1\"><c r=\"A1\" vm=\"1\" ph=\"1\"><v>1</v></c><c r=\"B1\"><v>2</v><extLst><ext uri=\"x\"><c r=\"Z9\"/></ext></extLst></c><c r=\"C1\"><v>3</v></c></row>")]
    [InlineData("<row r=\"1\"><c r=\"A1\"><v> 12 </v></c><c r=\"B1\"><v>1e3</v></c><c r=\"C1\"><v>-0</v></c><c r=\"D1\"><v>1E999</v></c><c r=\"E1\"><v>szöveg</v></c><c r=\"F1\"><v></v></c><c r=\"G1\"><v/></c><c r=\"H1\" t=\"str\"><v></v></c><c r=\"I1\" t=\"s\"/><c r=\"J1\" t=\"n\"><v>5</v></c></row>")]
    [InlineData("<row r=\"1\"><c r=\"A1\" t=\"d\"><v>2026-12-23</v></c><c r=\"B1\" t=\"d\"><v>2026-12-23T12:00:00</v></c><c r=\"C1\" t=\"s\"><v>99</v></c><c r=\"D1\" s=\"999\"><v>1</v></c><c r=\"E1\" s=\"x\"><v>1</v></c><c r=\"F1\" t=\"zzz\"><v>1</v></c></row>")]
    [InlineData("\r\n  <row r=\"1\">\r\n    <c r=\"A1\" t=\"str\">\r\n      <v>egy\r\nkettő</v>\r\n    </c>\r\n  </row>\r\n")]
    [InlineData("<row r=\"1\"><!-- a comment --><c r=\"A1\"><v>1</v></c></row><?note x?><row r='2'><c r='A2' t='str'><v><![CDATA[<x>]]></v></c></row >")]
    [InlineData("<row r=\"1\"><c r=\"a1\"><v>1</v></c><c r = \"B1\"><v >2</v></c><c r=\"C1\"><v>3</v ></c></row>")]
    [InlineData("<row r=\"1\"><c r=\"A1\"><v>1</v></c><c r=\"XFD1\"><v>2</v></c></row><row r=\"1048576\"><c r=\"A1048576\"><v>3</v></c></row>")]
    [InlineData("<row r=\"1\"><c r=\"A2\"><v>1</v></c></row>")]
    [InlineData("<row r=\"1048577\"><c r=\"A1048577\"><v>1</v></c></row>")]
    [InlineData("<row r=\"0\"><c><v>1</v></c></row>")]
    [InlineData("<row r=\"1\"><c r=\"XFE1\"><v>1</v></c></row>")]
    [InlineData("<row r=\"1\"><c r=\"A1\" r=\"B1\"><v>1</v></c></row>")]
    [InlineData("<row r=\"1\"><c r=\"A1\"><v>1</v></row>")]
    [InlineData("<row r=\"1\"><c r=\"A1\"><v>1<v>2</v></c></row>")]
    [InlineData("<row r=\"1\"><c r=\"A1\"><v>&nincs;</v></c></row>")]
    [InlineData("<row r=\"1\"><c r=\"A1\" t=\"str\"><v>&#7;</v></c></row>")]
    [InlineData("<row r=\"1\"><cat r=\"A1\"><v>1</v></cat><c r=\"B1\"><v>2</v></c></row>")]
    [InlineData("")]
    public void BothWaysReadTheSame(string rows)
    {
        var sheet = Sheet(rows);
        Assert.Equal(Read(File(Thorough(sheet))), Read(File(Encoding.UTF8.GetBytes(sheet))));
    }

    [Fact]
    public void OddSheetsAreReadAsWell()
    {
        const string rows = "<row r=\"1\"><c r=\"A1\"><v>1</v></c><c r=\"B1\" t=\"str\"><v>árvíz</v></c></row>";
        var expected = Read(File(Encoding.UTF8.GetBytes(Sheet(rows))));
        Assert.Contains("árvíz", expected);
        // Another encoding, a mark in front, no declaration, names with a prefix.
        var wide = Sheet(rows, declaration: "<?xml version=\"1.0\" encoding=\"utf-16\"?>");
        Assert.Equal(expected, Read(File([.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(wide)])));
        Assert.Equal(expected, Read(File([.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(Sheet(rows))])));
        Assert.Equal(expected, Read(File(Encoding.UTF8.GetBytes(Sheet(rows, declaration: "")))));
        Assert.Equal(expected, Read(File(Encoding.Latin1.GetBytes(Sheet(rows, declaration: "<?xml version=\"1.0\" encoding=\"iso-8859-1\"?>")))));
        var named = $"<x:worksheet xmlns:x=\"{Main}\"><x:sheetData><x:row r=\"1\"><x:c r=\"A1\"><x:v>1</x:v></x:c></x:row></x:sheetData></x:worksheet>";
        Assert.Contains("A1 Number [1]", Read(File(Encoding.UTF8.GetBytes(named))));
        // The rows belong to something else.
        var foreign = $"<x:worksheet xmlns:x=\"{Main}\" xmlns=\"urn:other\"><sheetData><row r=\"1\"><c r=\"A1\"><v>1</v></c></row></sheetData></x:worksheet>";
        Assert.DoesNotContain("A1 Number", Read(File(Encoding.UTF8.GetBytes(foreign))));
        foreach (var none in new[] { "<sheetData/>", "<sheetData></sheetData>", "<sheetData />", "" })
        {
            Assert.DoesNotContain("row", Read(File(Encoding.UTF8.GetBytes($"<worksheet xmlns=\"{Main}\">{none}</worksheet>"))));
        }
    }

    [Fact]
    public void TheEdgesOfTheReadPiecesDoNotShow()
    {
        // Texts of all lengths, so that every kind of piece is cut at the end of what is read at a time, once with one far longer.
        var rows = new StringBuilder();
        for (var i = 1; i <= 9000; i++)
        {
            rows.Append(CultureInfo.InvariantCulture, $"<row r=\"{i}\"><c r=\"A{i}\" t=\"str\"><f>\"x\"&amp;{i}</f><v>{new string('é', i % 97)}&lt;{i}</v></c><c r=\"B{i}\"><v>{i / 7.0:R}</v></c><c r=\"C{i}\" t=\"s\"><v>{i % 3}</v></c>  </row>\n");
        }
        rows.Append("<row r=\"9001\"><c r=\"A9001\" t=\"str\"><v>").Append('ő', 900_000).Append("</v></c></row>");
        var sheet = Sheet(rows.ToString());
        Assert.Equal(Read(File(Thorough(sheet))), Read(File(Encoding.UTF8.GetBytes(sheet))));
    }

    [Fact]
    public void BrokenSheetsAreBrokenBothWays()
    {
        var random = new Random(17);
        var good = Sheet("<row r=\"1\" ht=\"20\"><c r=\"A1\" s=\"0\"><v>1.5</v></c><c r=\"B1\" t=\"s\"><v>1</v></c><c r=\"C1\" t=\"str\"><f>\"a\"&amp;B1</f><v>a&amp;b</v></c></row><row r=\"2\"><c r=\"A2\" t=\"inlineStr\"><is><t>kő</t></is></c><c r=\"B2\"/><c r=\"D2\" t=\"b\"><v>1</v></c></row>");
        var from = good.IndexOf("<sheetData>", StringComparison.Ordinal) + 11;
        var to = good.IndexOf("</sheetData>", StringComparison.Ordinal);
        for (var i = 0; i < 600; i++)
        {
            var broken = new StringBuilder(good);
            for (var k = random.Next(3); k >= 0; k--)
            {
                var at = random.Next(from, to);
                switch (random.Next(3))
                {
                    case 0:
                        broken[at] = " <>\"/09A&=;'crvstf\n"[random.Next(19)];
                        break;
                    case 1:
                        broken.Remove(at, 1);
                        broken.Insert(to - 1, ' ');
                        break;
                    default:
                        broken.Insert(at, " <>\"/09A&=;'crvstf\n"[random.Next(19)]);
                        break;
                }
            }
            var text = broken.ToString();
            Assert.Equal((text, Read(File(Thorough(text)))), (text, Read(File(Encoding.UTF8.GetBytes(text)))));
        }
    }
}
