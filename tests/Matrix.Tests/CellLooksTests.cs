// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Model;
using Xunit;

namespace Matrix.Tests;

/// <summary>Letters with looks of their own inside a cell, named styles, and check boxes in cells.</summary>
public class CellLooksTests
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

    /// <summary>"[b]ab[/]cd": the parts of a text, each with what is not plain about it.</summary>
    private static string Letters(Workbook book, string at)
    {
        var (r, c) = Calc.At(at);
        var sheet = book.Sheets[0];
        var text = RichText.Of(book.Styles, sheet.Cells.Get(r, c))!;
        var plain = book.Styles[0];
        return string.Concat(text.Parts(book.Styles[sheet.StyleAt(r, c)]).Select(p =>
        {
            var l = p.Look;
            var words = string.Join(",", new[] { l.Bold ? "b" : "", l.Italic ? "i" : "", l.Underline != Underline.None ? "u" : "", l.Strike ? "s" : "", l.Raise == Raise.Super ? "^" : l.Raise == Raise.Sub ? "_" : "", l.Color is { } color ? color.Hex : "",
                l.FontSize != plain.FontSize ? l.FontSize.ToString(CultureInfo.InvariantCulture) : "", l.FontName != plain.FontName ? l.FontName : "" }.Where(w => w.Length > 0));
            return $"[{words}]{text.Text.Substring(p.Start, p.Length)}";
        }));
    }

    // ---- Letters ----

    [Fact]
    public void SomeLettersLookDifferent()
    {
        var c = new Calc("hu-HU").Fill("A1", "alma piros");
        c.Ed.SetLetters(c.S, 0, 0, 5, 5, new StyleChange { Color = 0xFF0000 });
        Assert.Equal("[]alma [FF0000]piros", Letters(c.Book, "A1"));
        c.Ed.SetLetters(c.S, 0, 0, 3, 4, new StyleChange { Bold = true });
        Assert.Equal("[]alm[b]a [b,FF0000]pi[FF0000]ros", Letters(c.Book, "A1"));
        Assert.Equal(Letters(c.Book, "A1"), Letters(Again(c.Book), "A1"));
        c.Book.History.Undo();
        Assert.Equal("[]alma [FF0000]piros", Letters(c.Book, "A1"));
        // All of them alike again: an ordinary text.
        c.Ed.SetLetters(c.S, 0, 0, 0, 5, new StyleChange { Color = 0xFF0000 });
        Assert.Equal(("[FF0000]alma piros", true, new Rgb(0xFF0000)), (Letters(c.Book, "A1"), c.S.Cells.Get(0, 0)!.Extra is null, c.Book.Styles[c.S.StyleAt(0, 0)].Color));
        c["A2"] = "12";
        c["A3"] = "=\"a\"&\"b\"";
        Assert.Equal(["refused.letters", "refused.letters", "refused.letters"], new[] { 1, 2, 3 }.Select(r => Refused(() => c.Ed.SetLetters(c.S, r, 0, 0, 1, new StyleChange { Bold = true }))));
    }

    /// <summary>The font of the cell is that of its first letter, as in Excel.</summary>
    [Fact]
    public void TheFileSaysItAsExcelDoes()
    {
        var c = new Calc("hu-HU").Fill("A1", "Egy ketto").Fill("A2", "H2O x2");
        c.Ed.SetLetters(c.S, 0, 0, 0, 3, new StyleChange { Bold = true, FontSize = 20 });
        Assert.Equal((true, 20.0), (c.Book.Styles[c.S.StyleAt(0, 0)].Bold, c.Book.Styles[c.S.StyleAt(0, 0)].FontSize));
        c.Ed.SetLetters(c.S, 1, 0, 1, 1, new StyleChange { Raise = Raise.Sub });
        c.Ed.SetLetters(c.S, 1, 0, 5, 1, new StyleChange { Raise = Raise.Super });
        var rich = c.S.Cells.Get(1, 0)!.Extra!.Rich!.ToString(SaveOptions.DisableFormatting).Replace($" xmlns=\"{Sheet.Ns}\"", "");
        const string Usual = "<sz val=\"11\" /><color theme=\"1\" /><rFont val=\"Calibri\" /><family val=\"2\" /><scheme val=\"minor\" /></rPr>";
        Assert.Equal($"<si><r><t>H</t></r><r><rPr><vertAlign val=\"subscript\" />{Usual}<t>2</t></r><r><rPr>{Usual}<t>O x</t></r><r><rPr><vertAlign val=\"superscript\" />{Usual}<t>2</t></r></si>", rich);
        Assert.Equal("[]H[_]2[]O x[^]2", Letters(Again(c.Book), "A2"));
        Assert.Contains("xml:space=\"preserve\"", c.S.Cells.Get(0, 0)!.Extra!.Rich!.ToString());
    }

    /// <summary>Measured with Excel: what a run leaves out is that of an ordinary cell, not of its own one; only the first run without words looks like the cell.</summary>
    [Theory]
    [InlineData("<i/>", "[b,i,u,s,FF0000,20,Arial]ab[i]cd[]ef")]
    [InlineData("<sz val='14'/>", "[b,i,u,s,FF0000,20,Arial]ab[14]cd[]ef")]
    [InlineData("<color rgb='FF0000FF'/>", "[b,i,u,s,FF0000,20,Arial]ab[0000FF]cd[]ef")]
    [InlineData("<rFont val='Times New Roman'/>", "[b,i,u,s,FF0000,20,Arial]ab[Times New Roman]cd[]ef")]
    [InlineData("<vertAlign val='superscript'/>", "[b,i,u,s,FF0000,20,Arial]ab[^]cd[]ef")]
    [InlineData("", "[b,i,u,s,FF0000,20,Arial]ab[b,i,u,s,FF0000,20,Arial]cd[b,i,u,s,FF0000,20,Arial]ef")]
    [InlineData("<b val='0'/><sz val='8'/><rFont val='Calibri'/>", "[b,i,u,s,FF0000,20,Arial]ab[8]cd[]ef")]
    public void RunsAreReadAsExcelReadsThem(string words, string expected)
    {
        var c = new Calc("hu-HU");
        c.Ed.SetStyle(c.S, [R("A1")], new StyleChange { Bold = true, Italic = true, Underline = Underline.Single, Strike = true, FontSize = 20, Color = 0xFF0000, FontName = "Arial" });
        var rich = XElement.Parse($"<si xmlns='{Sheet.Ns}'><r><t>ab</t></r><r><rPr>{words}</rPr><t>cd</t></r><r><t>ef</t></r></si>");
        c.Book.History.Run("test", () => c.Book.Put(c.S, 0, 0, new Cell("abcdef", null, c.S.StyleAt(0, 0), new CellExtra { Rich = rich })));
        Assert.Equal(expected, Letters(c.Book, "A1"));
        Assert.Equal(expected, Letters(Again(c.Book), "A1"));
    }

    [Fact]
    public void WhatIsTypedIntoATextKeepsItsLooks()
    {
        var c = new Calc("hu-HU").Fill("A1", "alma piros");
        c.Ed.SetLetters(c.S, 0, 0, 5, 5, new StyleChange { Color = 0xFF0000 });
        c["A1"] = "alma nagyon piros";
        Assert.Equal("[]alma nagyon [FF0000]piros", Letters(c.Book, "A1"));
        c["A1"] = "alma nagyon piros!";
        Assert.Equal("[]alma nagyon [FF0000]piros[FF0000]!", Letters(c.Book, "A1").Replace("piros!", "piros[FF0000]!"));
        c["A1"] = "körte nagyon piros!";
        Assert.Equal("[]körte nagyon [FF0000]piros!", Letters(c.Book, "A1"));
        c["A1"] = "piros!";
        Assert.Equal(("[FF0000]piros!", true), (Letters(c.Book, "A1"), c.S.Cells.Get(0, 0)!.Extra is null));
        c.Book.History.Undo();
        c.Ed.ReplaceAll(c.S, new FindOptions("nagyon"), "kicsit");
        Assert.Equal("[]körte kicsit [FF0000]piros!", Letters(c.Book, "A1"));
        c["A1"] = "12";
        Assert.Equal(("12", true), (c["A1"], c.S.Cells.Get(0, 0)!.Extra is null));
        // A sign of two letters is not torn.
        c["B1"] = "a😀b";
        c.Ed.SetLetters(c.S, 0, 1, 0, 2, new StyleChange { Bold = true });
        Assert.Equal("[b]a😀[]b", Letters(c.Book, "B1"));
    }

    [Fact]
    public void TheWholeCellChangesAllOfThem()
    {
        var c = new Calc("hu-HU").Fill("A1", "alma piros");
        c.Ed.SetLetters(c.S, 0, 0, 5, 5, new StyleChange { Color = 0xFF0000, Bold = true });
        c.Ed.SetStyle(c.S, [R("A1:A2")], new StyleChange { Italic = true });
        Assert.Equal("[i]alma [b,i,FF0000]piros", Letters(c.Book, "A1"));
        c.Ed.SetStyle(c.S, [R("A1")], new StyleChange { Bold = true });
        Assert.Equal("[b,i]alma [b,i,FF0000]piros", Letters(c.Book, "A1"));
        c.Ed.SetStyle(c.S, [R("A1")], new StyleChange { Fill = 0xFFFF00, Format = "@" });
        Assert.Equal("[b,i]alma [b,i,FF0000]piros", Letters(c.Book, "A1"));
        // Copied they go along, sorted as well; other formats put over them make them alike.
        c.Ed.Paste(c.Ed.Copy(c.S, R("A1")), c.S, R("C1"));
        Assert.Equal("[b,i]alma [b,i,FF0000]piros", Letters(c.Book, "C1"));
        c["D1"] = "sima";
        c.Ed.Paste(c.Ed.Copy(c.S, R("D1")), c.S, R("C1"), PasteWhat.Formats);
        Assert.Equal("[]alma piros", Letters(c.Book, "C1"));
        c.Ed.ApplyStyle(c.S, [R("A1")], c.Ed.CellStyles.First(s => s.BuiltIn == 26));
        Assert.Equal("[006100]alma piros", Letters(c.Book, "A1"));
        Again(c.Book);
    }

    // ---- Named styles ----

    private static NamedStyle Style(Calc c, string name) => c.Ed.CellStyles.First(s => s.Name == name);

    [Fact]
    public void ExcelsStylesAreThere()
    {
        var c = new Calc("hu-HU").Fill("A1", "1234,5");
        Assert.Equal(47, c.Ed.CellStyles.Count);
        Assert.Equal(["Normál", "Jó", "Rossz", "Semleges", "Bevitel"], c.Ed.CellStyles.Take(5).Select(s => s.Name));
        c.Ed.ApplyStyle(c.S, [R("A1")], Style(c, "Jó"));
        Assert.Equal((new Rgb(0x006100), new Rgb(0xC6EFCE), "Jó"), (c.Book.Styles[c.S.StyleAt(0, 0)].Color!.Value, c.Book.Styles[c.S.StyleAt(0, 0)].Fill!.Value, c.Ed.CellStyleAt(c.S, 0, 0)!.Name));
        c.Ed.ApplyStyle(c.S, [R("A1")], Style(c, "Pénznem"));
        // The money leaves the colours.
        Assert.Equal((new Rgb(0xC6EFCE), "Pénznem"), (c.Book.Styles[c.S.StyleAt(0, 0)].Fill!.Value, c.Ed.CellStyleAt(c.S, 0, 0)!.Name));
        Assert.Contains("Ft", c.Shown("A1"));
        var book = Again(c.Book);
        Assert.Equal(("Pénznem", 1), (new Editor(book).CellStyleAt(book.Sheets[0], 0, 0)!.Name, book.Styles.Xml.Element(Sheet.Ns + "cellStyles")!.Elements().Count(e => (string?)e.Attribute("builtinId") == "4")));
        c.Book.History.Undo();
        c.Book.History.Undo();
        Assert.Null(c.Ed.CellStyleAt(c.S, 0, 0));
        Assert.Single(c.Book.Styles.Xml.Element(Sheet.Ns + "cellStyles")!.Elements());
        // In English they are called otherwise, and are the same.
        var e = new Calc();
        Assert.Equal(["Normal", "Good", "Bad", "Neutral", "Input"], e.Ed.CellStyles.Take(5).Select(s => s.Name));
    }

    /// <summary>What each of the styles gives is what Excel 2024 has written for it (styles.xlsx of guard.ps1, by its numbers).</summary>
    [Fact]
    public void TheyLookAsInExcel()
    {
        var c = new Calc("hu-HU");
        var palette = c.Book.Styles.Colors;
        string Told(int id)
        {
            var s = c.Ed.CellStyles.First(x => x.BuiltIn == id).Look;
            string Line(string name, Edge e) => e.Visible ? $" {name}:{e.Style}:{e.Color?.Hex}" : "";
            return $"{(s.Bold ? "b" : "")}{(s.Italic ? "i" : "")}{s.FontSize} {s.Color?.Hex} {s.Fill?.Hex}{Line("l", s.Left)}{Line("r", s.Right)}{Line("t", s.Top)}{Line("b", s.Bottom)} {s.Format}";
        }
        Assert.Equal("11 9C0006 FFC7CE General", Told(27));
        Assert.Equal("b11 3F3F3F F2F2F2 l:Thin:3F3F3F r:Thin:3F3F3F t:Thin:3F3F3F b:Thin:3F3F3F General", Told(21));
        Assert.Equal("b11 FFFFFF A5A5A5 l:Double:3F3F3F r:Double:3F3F3F t:Double:3F3F3F b:Double:3F3F3F General", Told(23));
        Assert.Equal("11 FA7D00  b:Double:FF8001 General", Told(24));
        Assert.Equal($"b15 {palette.Theme(3).Hex}  b:Thick:{palette.Theme(4).Hex} General", Told(16));
        Assert.Equal($"b11   t:Thin:{palette.Theme(4).Hex} b:Double:{palette.Theme(4).Hex} General", Told(25));
        Assert.Equal($"11  {palette.Theme(9).Tint(0.79998168889431442).Hex} General", Told(50));
        Assert.Equal($"11 FFFFFF {palette.Theme(5).Hex} General", Told(33));
        Assert.Equal("11   0%", Told(5));
        Assert.Equal("i11 7F7F7F  General", Told(53));
        // Put on a cell, it is what the list has shown.
        foreach (var s in c.Ed.CellStyles.ToList())
        {
            c.Ed.ApplyStyle(c.S, [R("B2")], c.Ed.CellStyles.First(x => x.BuiltIn == 0));
            c.Ed.ApplyStyle(c.S, [R("B2")], c.Ed.CellStyles.First(x => x.BuiltIn == s.BuiltIn));
            var now = c.Book.Styles[c.S.StyleAt(1, 1)];
            Assert.Equal((s.Name, s.Look with { FormatId = 0 }), (s.Name, now with { FormatId = 0 }));
            Assert.Equal((s.Name, s.Look with { FormatId = 0 }), (s.Name, c.Ed.CellStyles.First(x => x.BuiltIn == s.BuiltIn).Look with { FormatId = 0 }));
        }
        var book = Again(c.Book);
        Assert.Equal(47, new Editor(book).CellStyles.Count(s => s.Xf >= 0));
    }

    [Fact]
    public void AStyleLeavesWhatItDoesNotSpeakOf()
    {
        var c = new Calc("hu-HU").Fill("A1", "5");
        c.Ed.SetStyle(c.S, [R("A1")], new StyleChange { Italic = true, HAlign = HAlign.Center, Format = "0.00" });
        c.Ed.ApplyStyle(c.S, [R("A1")], Style(c, "20% - 1. jelölőszín"));
        var look = c.Book.Styles[c.S.StyleAt(0, 0)];
        Assert.Equal((false, HAlign.Center, "0.00"), (look.Italic, look.HAlign, look.Format));
        var xf = c.Book.Styles.Xml.Element(Sheet.Ns + "cellXfs")!.Elements().ElementAt(c.S.StyleAt(0, 0));
        // As Excel marks it: what is the cell's own, and nothing else.
        Assert.Equal((null, "1", null, null, "1"), ((string?)xf.Attribute("applyFont"), (string?)xf.Attribute("applyNumberFormat"), (string?)xf.Attribute("applyFill"), (string?)xf.Attribute("applyBorder"), (string?)xf.Attribute("applyAlignment")));
    }

    [Fact]
    public void AnOwnStyleChangesItsCells()
    {
        var c = new Calc("hu-HU").Fill("A1", "Fontos|x|y/1|2|3");
        c.Ed.SetStyle(c.S, [R("A1")], new StyleChange { Bold = true, FontSize = 14, Fill = 0xFFFF99 });
        c.Ed.KeepStyle("Kiemelt", c.S, 0, 0);
        Assert.Equal(("Kiemelt", true), (c.Ed.CellStyleAt(c.S, 0, 0)!.Name, Style(c, "Kiemelt").IsOwn));
        c.Ed.ApplyStyle(c.S, [R("B1:C1"), R("E:E"), R("9:9")], Style(c, "Kiemelt"));
        c.Ed.SetStyle(c.S, [R("C1")], new StyleChange { Italic = true });
        Assert.Equal("refused.styleTaken", Refused(() => c.Ed.KeepStyle("kiemelt", c.S, 1, 0)));
        Assert.Equal("refused.styleTaken", Refused(() => c.Ed.KeepStyle("Jó", c.S, 1, 0, true)));
        Assert.Equal("refused.styleName", Refused(() => c.Ed.KeepStyle("  ", c.S, 1, 0)));
        // Changed: letters red, background green.
        c.Ed.SetStyle(c.S, [R("A2")], new StyleChange { Bold = true, FontSize = 14, Fill = 0x99FF99, Color = 0xFF0000 });
        c.Ed.KeepStyle("Kiemelt", c.S, 1, 0, true);
        CellStyle At(Workbook book, string a1) => Calc.At(a1) is var (r, k) ? book.Styles[book.Sheets[0].StyleAt(r, k)] : throw new InvalidOperationException();
        foreach (var book in new[] { c.Book, Again(c.Book) })
        {
            Assert.Equal((new Rgb(0x99FF99), new Rgb(0xFF0000)), (At(book, "B1").Fill!.Value, At(book, "B1").Color!.Value));
            // The slanted one has letters of its own, only the background follows (so does Excel).
            Assert.Equal((new Rgb(0x99FF99), (Rgb?)null, true), (At(book, "C1").Fill!.Value, At(book, "C1").Color, At(book, "C1").Italic));
            Assert.Equal((new Rgb(0x99FF99), new Rgb(0x99FF99)), (At(book, "E40").Fill!.Value, At(book, "M9").Fill!.Value));
            Assert.Equal("Kiemelt", new Editor(book).CellStyleAt(book.Sheets[0], 0, 0)!.Name);
        }
        c.Book.History.Undo();
        Assert.Equal(new Rgb(0xFFFF99), At(c.Book, "B1").Fill!.Value);
        c.Book.History.Redo();
        c.Ed.DeleteStyle("Kiemelt", c.S);
        Assert.Equal((new Rgb(0x99FF99), true), (At(c.Book, "B1").Fill!.Value, c.Ed.CellStyleAt(c.S, 0, 1) is null));
        Assert.DoesNotContain(c.Ed.CellStyles, s => s.IsOwn);
        Assert.Equal("refused.styleFixed", Refused(() => c.Ed.DeleteStyle("Jó", c.S)));
        c.Book.History.Undo();
        Assert.Equal("Kiemelt", c.Ed.CellStyleAt(c.S, 0, 1)!.Name);
        Again(c.Book);
    }

    // ---- Boxes ----

    [Fact]
    public void ABoxIsAWayToShowTrueAndFalse()
    {
        var c = new Calc("hu-HU").Fill("A1", "Kész|Tennivaló/|vaj/igaz|kenyér/szöveg|x/=B2=\"vaj\"|y");
        c.Ed.SetBoxes(c.S, [R("A2:A6")], true);
        Assert.Equal([false, true, null, true, false], Enumerable.Range(1, 5).Select(r => c.S.BoxAt(r, 0)));
        Assert.Equal(("FALSE", "TRUE", "szöveg"), (c["A2"], c["A3"], c["A4"]));
        c.Ed.Tick(c.S, [R("A2:A6")], true);
        // What a formula says stays.
        Assert.Equal(("TRUE", "TRUE", "szöveg", "=B2=\"vaj\"", "TRUE"), (c["A2"], c["A3"], c["A4"], c.Formula("A5"), c["A6"]));
        c["C1"] = "=DARABTELI(A2:A6;IGAZ)";
        Assert.Equal("4", c["C1"]);
        var book = Again(c.Book);
        Assert.Equal([true, true, null, true, true], Enumerable.Range(1, 5).Select(r => book.Sheets[0].BoxAt(r, 0)));
        Assert.Null(book.Sheets[0].BoxAt(0, 0));
        c.Ed.SetBoxes(c.S, [R("A1:B6")], false);
        Assert.Equal(("", "", "szöveg", "=B2=\"vaj\""), (c["A2"], c["A3"], c["A4"], c.Formula("A5")));
        Assert.DoesNotContain(true, Enumerable.Range(0, 6).Select(r => c.Book.Styles[c.S.StyleAt(r, 0)].IsBox));
        c.Book.History.Undo();
        c.Book.History.Undo();
        c.Book.History.Undo();
        c.Book.History.Undo();
        Assert.Equal(("", "TRUE"), (c["A2"], c["A3"]));
    }

    /// <summary>The words of Excel for Microsoft 365. Excel 2024 does not show the boxes, but opens the file and keeps all of it (tried on 2026-12-26).</summary>
    [Fact]
    public void TheFileSaysBoxesAsExcelDoes()
    {
        var c = new Calc("hu-HU").Fill("A1", "igaz");
        c.Ed.SetBoxes(c.S, [R("A1")], true);
        c.Ed.SetStyle(c.S, [R("A1")], new StyleChange { HAlign = HAlign.Left, Locked = false });
        var package = OoxmlPackage.Read(XlsxWriter.Write(c.Book));
        var xf = package.Xml("xl/styles.xml")!.Element(Sheet.Ns + "cellXfs")!.Elements().Last();
        Assert.Equal(["alignment", "protection", "extLst"], xf.Elements().Select(e => e.Name.LocalName));
        Assert.Equal("{C7286773-470A-42A8-94C5-96B5CB345126}", (string?)xf.Element(Sheet.Ns + "extLst")!.Elements().Single().Attribute("uri"));
        Assert.Equal("<FeaturePropertyBags xmlns=\"http://schemas.microsoft.com/office/spreadsheetml/2022/featurepropertybag\"><bag type=\"Checkbox\" /><bag type=\"XFControls\"><bagId k=\"CellControl\">0</bagId></bag><bag type=\"XFComplement\"><bagId k=\"XFControls\">1</bagId></bag>"
            + "<bag type=\"XFComplements\" extRef=\"XFComplementsMapperExtRef\"><a k=\"MappedFeaturePropertyBags\"><bagId>2</bagId></a></bag></FeaturePropertyBags>", package.Xml("xl/featurePropertyBag/featurePropertyBag.xml")!.ToString(SaveOptions.DisableFormatting));
        Assert.Equal("application/vnd.ms-excel.featurepropertybag+xml", package.TypeOf("xl/featurePropertyBag/featurePropertyBag.xml"));
        // Saved once more there is still one of it.
        var again = XlsxReader.Read(XlsxWriter.Write(c.Book), Hu);
        new Editor(again).SetBoxes(again.Sheets[0], [R("B1:B3")], true);
        var third = OoxmlPackage.Read(XlsxWriter.Write(again));
        Assert.Single(third.PartNames, p => p.Contains("ropertyBag", StringComparison.Ordinal) && !p.EndsWith(".rels", StringComparison.Ordinal));
        Assert.Equal(4, third.Xml("xl/featurePropertyBag/featurePropertyBag.xml")!.Elements().Count());
    }

    /// <summary>A file whose part says something else, or nonsense: nothing is taken for a box that is none, and new ones are added behind.</summary>
    [Theory]
    [InlineData("<bag type='Other'/><bag type='XFControls'><bagId k='CellControl'>0</bagId></bag><bag type='XFComplement'><bagId k='XFControls'>1</bagId></bag><bag type='XFComplements' extRef='XFComplementsMapperExtRef'><a k='MappedFeaturePropertyBags'><bagId>2</bagId></a></bag>", 1)]
    [InlineData("<bag type='XFComplements' extRef='XFComplementsMapperExtRef'><a k='MappedFeaturePropertyBags'><bagId>0</bagId><bagId>99</bagId><bagId>x</bagId></a></bag>", 3)]
    [InlineData("", 0)]
    public void AnotherPartStays(string bags, int number)
    {
        var marks = new BoxMarks(XElement.Parse($"<FeaturePropertyBags xmlns='{BoxMarks.Ns}'>{bags}</FeaturePropertyBags>"));
        XElement Xf(int i) => XElement.Parse($"<xf xmlns='{Sheet.Ns}'><extLst><ext uri='{{C7286773-470A-42A8-94C5-96B5CB345126}}' xmlns:x='{BoxMarks.Ns}'><x:xfComplement i='{i}'/></ext></extLst></xf>");
        Assert.DoesNotContain(true, Enumerable.Range(0, 5).Select(i => marks.IsBox(Xf(i))));
        Assert.Null(marks.ToWrite());
        var made = new XElement(Sheet.Ns + "xf");
        marks.Set(made, true);
        Assert.Equal((true, number.ToString(CultureInfo.InvariantCulture)), (marks.IsBox(made), made.Descendants().Last().Attribute("i")!.Value));
        var again = new BoxMarks(marks.ToWrite());
        Assert.Equal((true, true), (again.IsBox(made), again.ToWrite() is null));
        Assert.DoesNotContain(true, Enumerable.Range(0, number).Select(i => again.IsBox(Xf(i))));
        again.Set(made, false);
        Assert.False(made.HasElements);
    }

    [Fact]
    public void ANewRowOfATableHasItsBox()
    {
        var c = new Calc("hu-HU").Fill("A1", "Mi|Kész/vaj|/kenyér|");
        c.Ed.MakeTable(c.S, R("A1:B3"), true);
        c.Ed.SetBoxes(c.S, [R("B2:B3")], true);
        c["A4"] = "tej";
        Assert.Equal((false, "FALSE", "A1:B4"), (c.S.BoxAt(3, 1), c["B4"], A1.Range(c.Book.Tables[0].Area)));
        c.Ed.Tick(c.S, [R("B:B")], true);
        Assert.Equal(["Kész", "TRUE", "TRUE", "TRUE", ""], Enumerable.Range(1, 5).Select(r => c["B" + r]));
        c.Ed.Sort(c.S, R("A1:B4"), [new Sheets.Editing.SortKey(0, false)], true);
        Assert.Equal(true, c.S.BoxAt(3, 1));
        Again(c.Book);
    }

    [Fact]
    public void AMillionBoxesAreNotMeant()
    {
        var c = new Calc("hu-HU").Fill("A1", "x/x/x");
        c.Ed.SetBoxes(c.S, [R("B:B")], true);
        Assert.Equal(("A1:B3", false, null), (A1.Range(c.S.UsedArea), c.S.BoxAt(0, 1), c.S.BoxAt(9, 1)));
        // Beside a list with names above its columns there is none in the row of the names.
        c = new Calc("hu-HU").Fill("A1", "Mi|Mennyi/vaj|1/tej|2");
        c.Ed.SetBoxes(c.S, [R("C:C")], true);
        Assert.Equal([null, false, false, null], Enumerable.Range(0, 4).Select(r => c.S.BoxAt(r, 2)));
        Assert.Equal("refused.tooMany", Refused(() => c.Ed.SetBoxes(c.S, [R("B1:K200000")], true)));
        // On a protected sheet only open ones can be ticked.
        c = new Calc("hu-HU");
        c.Ed.SetBoxes(c.S, [R("A1:A2")], true);
        c.Ed.SetStyle(c.S, [R("A1")], new StyleChange { Locked = false });
        c.Ed.Protect(c.S, Permissions.None);
        c.Ed.Tick(c.S, [R("A1")], true);
        Assert.Equal("refused.protected", Refused(() => c.Ed.Tick(c.S, [R("A1:A2")], true)));
        Assert.Equal((true, false), (c.S.BoxAt(0, 0), c.S.BoxAt(1, 0)));
    }
}
