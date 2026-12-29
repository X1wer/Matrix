// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using System.Text;
using Matrix.Common.Files;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Model;
using Xunit;

namespace Matrix.Tests;

/// <summary>Tables with formats over the clipboard, there and back, and what pages from anywhere may bring.</summary>
public class HtmlTests
{
    private static CellStyle Look(Calc c, string a) => c.S.LookAt(Calc.At(a).Row, Calc.At(a).Col);

    private static Calc Paste(string html, string language = "hu-HU", string at = "A1")
    {
        var c = new Calc(language);
        c.Ed.PasteTable(c.S, new CellPos(Calc.At(at).Row, Calc.At(at).Col), HtmlTable.Read(html)!);
        return c;
    }

    [Fact]
    public void ThereAndBackWithEveryFormat()
    {
        var c = new Calc("hu-HU").Fill("A1", "Név & <jel>|Ár/Alma|1234,5/Körte|0,125");
        c["C2"] = "=B2/7";
        c["A4"] = "két\nsor";
        c["C4"] = "2026.12.24";
        c["B4"] = "IGAZ";
        c["A5"] = "  behúzva";
        c["B5"] = "'007";
        c.Ed.SetStyle(c.S, [Calc.Range("A1:B1")], new StyleChange { Bold = true, Fill = 0x1F6FB2, Color = 0xFFFFFF, HAlign = HAlign.Center, Bottom = new Edge(LineStyle.Medium, new Rgb(0xFF0000)) });
        c.Ed.SetStyle(c.S, [Calc.Range("B2")], new StyleChange { Format = "#,##0.00\\ \"Ft; x\"", Italic = true, Left = new Edge(LineStyle.Thin, null) });
        c.Ed.SetStyle(c.S, [Calc.Range("B3")], new StyleChange { Format = "0.0%", Strike = true, Underline = Underline.Single, VAlign = VAlign.Top, FontSize = 18, FontName = "Arial" });
        c.Ed.SetStyle(c.S, [Calc.Range("A3")], new StyleChange { HAlign = HAlign.Right, Wrap = true });
        c.Ed.Merge(c.S, Calc.Range("A6:C7"), false);
        c["A6"] = "egyben";
        var html = Encoding.UTF8.GetString(ClipboardHtml.Write(c.Ed.CopyHtml(c.S, Calc.Range("A1:C7"))!, HtmlTable.Namespaces));
        var read = ClipboardHtml.Read(Encoding.UTF8.GetBytes(html))!;
        Assert.StartsWith("<html", read);
        var d = Paste(read, at: "D10");
        foreach (var (from, to) in new[] { ("A1", "D10"), ("B1", "E10"), ("A2", "D11"), ("B2", "E11"), ("C2", "F11"), ("A3", "D12"), ("B3", "E12"), ("A4", "D13"), ("B4", "E13"), ("C4", "F13"), ("A6", "D15") })
        {
            Assert.Equal(c[from], d[to]);
            Assert.Equal(c.Shown(from), d.Shown(to));
            CellStyle x = Look(c, from), y = Look(d, to);
            Assert.Equal((x.Bold, x.Italic, x.Underline, x.Strike, x.Fill, x.Color, x.Format, x.FontName, x.FontSize), (y.Bold, y.Italic, y.Underline, y.Strike, y.Fill, y.Color, y.Format, y.FontName, y.FontSize));
            Assert.Equal((x.HAlign, x.VAlign, x.Left, x.Bottom.Style), (y.HAlign, y.VAlign, y.Left, y.Bottom.Style));
        }
        // The exact result comes over, not what the cell shows, and never the formula.
        Assert.Null(d.S.Cells.Get(10, 5)!.Formula);
        Assert.Equal(c.S.ValueAt(1, 2).Number, d.S.ValueAt(10, 5).Number);
        Assert.Equal("D15:F16", A1.Range(d.S.Merges.Single()));
        d.Book.History.Undo();
        Assert.True(d.S.IsEmpty);
    }

    [Fact]
    public void TheHeaderCountsInBytes()
    {
        var bytes = ClipboardHtml.Write("<table><tr><td>árvíztűrő</td></tr></table>");
        var text = Encoding.UTF8.GetString(bytes);
        int At(string name) => int.Parse(text.AsSpan(text.IndexOf(name) + name.Length + 1, 10));
        Assert.Equal("<table><tr><td>árvíztűrő</td></tr></table>", Encoding.UTF8.GetString(bytes, At("StartFragment"), At("EndFragment") - At("StartFragment")));
        Assert.Equal("<html", Encoding.UTF8.GetString(bytes, At("StartHTML"), 5));
        Assert.Equal("</html>", Encoding.UTF8.GetString(bytes, At("EndHTML") - 7, 7));
        Assert.Null(ClipboardHtml.Read([]));
        Assert.Null(ClipboardHtml.Read("Version:1.0\r\nStartHTML:9999999999\r\n"u8.ToArray()));
    }

    [Fact]
    public void AsExcelWritesIt()
    {
        var c = Paste("""
            <html xmlns:v="urn:schemas-microsoft-com:vml" xmlns:o="urn:schemas-microsoft-com:office:office" xmlns:x="urn:schemas-microsoft-com:office:excel" xmlns="http://www.w3.org/TR/REC-html40">
            <head><meta http-equiv=Content-Type content="text/html; charset=utf-8"><style>
            <!--table {mso-displayed-decimal-separator:"\,"; mso-displayed-thousand-separator:" ";}
            td {padding-top:1px; color:black; font-size:11.0pt; font-weight:400; font-style:normal; font-family:Calibri, sans-serif; mso-number-format:General; text-align:general; vertical-align:bottom; border:none; white-space:nowrap;}
            .xl65 {font-weight:700; background:yellow; mso-pattern:black none;}
            .xl66 {mso-number-format:"\#\,\#\#0\\ \0022Ft\0022"; border:.5pt solid windowtext;}
            .xl67 {mso-number-format:"\@"; white-space:normal;}
            .xl68 {mso-number-format:"Short Date";}
            --></style></head><body link="#0563C1" vlink="#954F72"><table border=0 cellpadding=0 cellspacing=0 width=128 style='border-collapse:collapse;width:96pt'>
            <!--StartFragment--> <col width=64 span=2 style='width:48pt'> <tr height=20 style='height:15.0pt'>
              <td height=20 class=xl65 width=64 style='height:15.0pt;width:48pt'>Név</td>
              <td class=xl65 width=64 style='width:48pt'>Ár<span style='mso-spacerun:yes'> </span></td> </tr>
             <tr height=20 style='height:15.0pt'> <td height=20 class=xl67 style='height:15.0pt'>007</td> <td class=xl66 align=right>12<span style='mso-spacerun:yes'>&nbsp;</span>500 Ft</td> </tr>
             <tr height=0 style='display:none'><td>rejtett</td><td>9</td></tr>
             <tr><td>sor<br>törés</td><td class=xl68 align=right>2026. 12. 24.</td></tr>
            <!--EndFragment--> </table></body></html>
            """);
        Assert.Equal(["Név", "Ár", "007", "12500", "sor\ntörés", "46380", ""], new[] { "A1", "B1", "A2", "B2", "A3", "B3", "A4" }.Select(a => c[a]));
        Assert.True(Look(c, "A1") is { Bold: true, Fill.Value: 0xFFFF00, Color: null, HasBorder: false });
        Assert.Equal(("@", true), (Look(c, "A2").Format, c.S.Cells.Get(1, 0)!.Constant.IsText));
        Assert.Contains("Ft", c.Shown("B2"));
        Assert.Equal((LineStyle.Thin, HAlign.General), (Look(c, "B2").Left.Style, Look(c, "B2").HAlign));
        Assert.True(Look(c, "A3").Wrap);
        Assert.StartsWith("2026", c.Shown("B3"));
    }

    [Fact]
    public void AsBrowsersWriteIt()
    {
        var c = Paste("""
            <html><body><!--StartFragment--><h2 style="color: rgb(32, 33, 34);">Népesség</h2><p>Forrás: <a href="javascript:alert(1)" onclick="x()">KSH</a></p>
            <table class="wikitable" style="color: rgb(32, 33, 34); background-color: rgb(248, 249, 250); font-size: 14px;"><caption>Városok</caption><tbody>
            <tr><th style="background-color: rgb(234, 236, 240); text-align: center;">Város</th><th rowspan="2">Fő</th></tr>
            <tr><td><b>Buda</b>pest</td></tr>
            <tr><td><b>Győr</b><img src="https://example.com/spy.png" onerror="alert(1)"></td><td style="text-align:right; color:#c00">132&#160;034</td></tr>
            <tr><td colspan="2"><table><tr><td>belső</td><td>tábla</td></tr></table><script>document.write("x")</script></td></tr>
            <tr><td>=1+1<td>+36 1 234<tr><td>=HYPERLINK("https://example.com")
            </table><p>Utána</p><style>p{color:red}</style></body></html>
            """);
        Assert.Equal(["Népesség", "Forrás: KSH"], new[] { "A1", "A2" }.Select(a => c[a]));
        Assert.Equal(["Város", "Fő", "Budapest", "Győr", "132034", "belső tábla"], new[] { "A3", "B3", "A4", "A5", "B5", "A6" }.Select(a => c[a]));
        Assert.Equal(["=1+1", "+36 1 234", "=HYPERLINK(\"https://example.com\")", "Utána"], new[] { "A7", "B7", "A8", "A9" }.Select(a => c[a]));
        Assert.All(c.S.Cells.In(Area.Whole), x => Assert.Null(x.Cell.Formula));
        Assert.True(c.S.Links.IsEmpty && c.S.Element("drawing") is null);
        // The page's own colours of paper and ink are left behind, real ones are not.
        Assert.True(Look(c, "A4") is { Fill: null, Color: null, Bold: false, FontSize: 11 });
        Assert.True(Look(c, "A5") is { Bold: true } && Look(c, "A3") is { Bold: true, HAlign: HAlign.Center, Fill.Value: 0xEAECF0 });
        Assert.Equal((0xCC0000, HAlign.General), (Look(c, "B5").Color?.Value, Look(c, "B5").HAlign));
        Assert.Equal(["A6:B6", "B3:B4"], c.S.Merges.Select(A1.Range).Order());
    }

    [Theory]
    [InlineData("<table>")]
    [InlineData("<table><tr><td")]
    [InlineData("<table><tr><td class='x")]
    [InlineData("<table></td></tr></table></table></b>")]
    [InlineData("<table><tr></table>")]
    [InlineData("<p>nincs tábla</p>")]
    [InlineData("")]
    public void PagesWithNothingInThem(string html) => Assert.True(HtmlTable.Read(html) is null or { Rows: 1 });

    [Fact]
    public void WhiteOnBlackCanStillBeRead()
    {
        var c = Paste("<table style='background:#000'><tr><td style='color:#fff'>fehér</td><td style='background:#000;color:#fff'>fekete alapon</td></tr></table>");
        Assert.True(Look(c, "A1") is { Color.Value: 0xFFFFFF, Fill.Value: 0 } or { Color: null });
        Assert.True(Look(c, "B1") is { Color.Value: 0xFFFFFF, Fill.Value: 0 });
    }

    /// <summary>Measured by itself: other tests at the same time would be measured, too.</summary>
    [Trait("Category", "Speed")]
    [Collection(nameof(SpeedTests))]
    public class Speed
    {
        [Fact]
        public void HostilePagesTakeNeitherTimeNorMemory()
        {
            var clock = Stopwatch.StartNew();
            foreach (var html in new[]
            {
                "<table>" + string.Concat(Enumerable.Repeat("<tr><td><div>", 60_000)),
                "<table><tr><td>" + string.Concat(Enumerable.Repeat("<b><i><span style='color:red'>", 60_000)) + "x",
                "<style>" + string.Concat(Enumerable.Repeat(".a{color:red}", 100_000)) + "/*" + new string('*', 500_000) + "</style><table><tr><td class=a>x",
                "<table><tr><td style=\"" + new string(';', 500_000) + "\">x",
                "<table><tr><td>" + new string('<', 500_000),
                "<table><tr>" + string.Concat(Enumerable.Repeat("<td x:num=\"1e999\" colspan=-1>1", 15_000)),
            })
            {
                HtmlTable.Read(html);
            }
            Assert.True(clock.Elapsed.TotalSeconds < 15, "took " + clock.Elapsed);
            Assert.Throws<EditRefusedException>(() => HtmlTable.Read("<table>" + string.Concat(Enumerable.Repeat("<tr><td rowspan=1000 colspan=1000>x</td></tr>", 10))));
            Assert.Throws<EditRefusedException>(() => Paste("<table><tr>" + string.Concat(Enumerable.Repeat("<td>1", 17_000))));
        }
    }

    [Fact]
    public void ACopyLeavesOutWhatAFilterHides()
    {
        var c = new Calc().Fill("A1", "n/1/2/3");
        c.Ed.ToggleFilter(c.S, Calc.Range("A1:A4"));
        c.Ed.SetFilter(c.S, Calc.Range("A1:A4"), null, 0, new FilterChoice { Values = ["1", "3"] });
        var html = c.Ed.CopyHtml(c.S, Calc.Range("A1:A4"))!;
        Assert.DoesNotContain(">2<", html);
        Assert.Contains(">3<", html);
        Assert.Null(c.Ed.CopyHtml(c.S, new Area(0, 0, 99_999, 9)) is { Length: > 100_000_000 } ? "" : null);
    }

    [Fact]
    public void TablesAndMergedCellsAreNotBroken()
    {
        var c = new Calc();
        c.Ed.Merge(c.S, Calc.Range("B2:C3"), false);
        var table = HtmlTable.Read("<table><tr><td>1<td>2<tr><td>3<td>4</table>")!;
        Assert.Equal("refused.mergeOverlap", Assert.Throws<EditRefusedException>(() => c.Ed.PasteTable(c.S, new CellPos(0, 0), table)).Key);
        c.Ed.PasteTable(c.S, new CellPos(1, 1), table);
        Assert.Empty(c.S.Merges);
        Assert.Equal("4", c["C3"]);
        c.Fill("F1", "a|b/1|2");
        c.Ed.MakeTable(c.S, Calc.Range("F1:G2"), true);
        // Pasted right under a table the rows become a part of it, but nothing is merged there.
        c.Ed.PasteTable(c.S, new CellPos(2, 5), HtmlTable.Read("<table><tr><td>3<td>4<tr><td colspan=2>5</table>")!);
        Assert.Equal("F1:G4", A1.Range(c.Book.Tables[0].Area));
        Assert.Empty(c.S.Merges);
        PreservationTests.AssertValid(XlsxWriter.Write(c.Book));
    }

    [Theory]
    [InlineData("General", true)]
    [InlineData("0.00", true)]
    [InlineData("#,##0.00\\ \"Ft\";[Red]\\-#,##0.00\\ \"Ft\"", true)]
    [InlineData("_-* #,##0.00\\ _F_t_-;\\-* #,##0.00\\ _F_t_-;_-* \"-\"??\\ _F_t_-;_-@_-", true)]
    [InlineData("yyyy/mm/dd;@", true)]
    [InlineData("[$-40E]yyyy\\.\\ mmmm\\ d\\.;@", true)]
    [InlineData("[$€-2]\\ #,##0.00", true)]
    [InlineData("[h]:mm:ss", true)]
    [InlineData("h:mm AM/PM", true)]
    [InlineData("[<=100]0;[Blue]0.0", true)]
    [InlineData("# ?/16", true)]
    [InlineData("0.00E+00", true)]
    [InlineData("€ 0", true)]
    [InlineData("0 \"Ft", false)]
    [InlineData("[Red", false)]
    [InlineData("[valami]0", false)]
    [InlineData("0 darab", false)]
    [InlineData("0;0;0;0;0", false)]
    [InlineData("0\\", false)]
    [InlineData("0é", false)]
    [InlineData("", false)]
    public void OnlyProperNumberFormatsAreTakenFromOutside(string code, bool ok)
    {
        Assert.Equal(ok, FormatRules.IsTaken(code));
        if (code.Length == 0)
        {
            return;
        }
        var css = "\"" + System.Text.RegularExpressions.Regex.Replace(code, "[^A-Za-z0-9 ]", m => m.Value == "\"" ? "\\0022" : "\\" + m.Value) + "\"";
        var c = new Calc("hu-HU");
        c.Ed.PasteTable(c.S, new CellPos(0, 0), HtmlTable.Read($"<table><tr><td x:num=\"5\" style='mso-number-format:{css}'>5</td></tr></table>")!);
        // Words get the quotation marks they need; what is wrong altogether is left out.
        Assert.Equal(ok ? code : FormatRules.Mended(code) ?? "General", c.Book.Styles[c.S.StyleAt(0, 0)].Format);
        PreservationTests.AssertValid(XlsxWriter.Write(c.Book));
    }

    [Fact]
    public void EveryFormatThisProgramMakesIsProper()
    {
        foreach (var id in Enumerable.Range(0, 50))
        {
            var code = BuiltInFormats.Code(id);
            Assert.True(FormatRules.IsTaken(code), code);
        }
    }
}
