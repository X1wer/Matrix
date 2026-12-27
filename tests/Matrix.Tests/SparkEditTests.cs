// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Charts;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Xunit;

namespace Matrix.Tests;

/// <summary>Making small charts in cells, changing them, and what becomes of them when their cells go somewhere.</summary>
public class SparkEditTests
{
    private static readonly CultureInfo Hu = CultureInfo.GetCultureInfo("hu-HU");

    private const string Goods = "Áru|jan.|febr.|márc./Kenyér|12|14|13/Tej|30|28|25/Vaj|-3|5|-1";

    private static readonly SparkLook Line = new(SparkKind.Line);

    private static Area R(string text) => Calc.Range(text);

    private static string Said(Sheet s) => string.Join(" ", s.Sparks.All.OrderBy(x => x.At.Row).ThenBy(x => x.At.Col).Select(x => $"{x.At}={x.Source}"));

    private static Workbook Again(Workbook book)
    {
        var saved = XlsxWriter.Write(book);
        PreservationTests.AssertValid(saved);
        XlsxWriter.Verify(book, saved);
        return XlsxReader.Read(saved, Hu);
    }

    private static Calc Made(SparkLook? look = null)
    {
        var c = new Calc("hu-HU").Fill("A1", Goods);
        c.Ed.AddSparks(c.S, c.S, R("B2:D4"), R("E2:E4"), look ?? Line);
        return c;
    }

    [Fact]
    public void TheNumbersOfAListAreFoundWithoutItsNames()
    {
        var c = new Calc("hu-HU").Fill("A1", Goods);
        Assert.Equal("B2:D4", A1.Range(c.Ed.SparkSourceFor(c.S, R("A1"))));
        Assert.Equal("B2:D4", A1.Range(c.Ed.SparkSourceFor(c.S, R("A1:D4"))));
        Assert.Equal("B3:C3", A1.Range(c.Ed.SparkSourceFor(c.S, R("B3:C3"))));
        // More columns than rows: still one for every row.
        c.Fill("A10", "|h|k|sze|cs|p|szo/x|5|3|6|7|8|9/y|6|4|2|3|1|0");
        Assert.Equal("B11:G12", A1.Range(c.Ed.SparkSourceFor(c.S, R("B11"))));
        Assert.Equal("refused.sparkEmpty", Assert.Throws<EditRefusedException>(() => c.Ed.SparkSourceFor(c.S, R("K20"))).Key);
        // The first free column or row beside them.
        Assert.Equal(("E2:E4", "B5:D5"), (A1.Range(c.Ed.SparkPlaceFor(c.S, R("B2:D4"), true)), A1.Range(c.Ed.SparkPlaceFor(c.S, R("B2:D4"), false))));
        c.Ed.SetInput(c.S, 2, 4, "x");
        c.Ed.AddSparks(c.S, c.S, R("B2:D4"), R("F2:F4"), Line);
        Assert.Equal("G2:G4", A1.Range(c.Ed.SparkPlaceFor(c.S, R("B2:D4"), true)));
    }

    [Fact]
    public void OneForEveryRowOrColumn()
    {
        var c = Made();
        Assert.Equal("E2=Munka1!B2:D2 E3=Munka1!B3:D3 E4=Munka1!B4:D4", Said(c.S));
        c.Ed.AddSparks(c.S, c.S, R("B2:D4"), R("B5:D5"), new SparkLook(SparkKind.Column));
        Assert.EndsWith("B5=Munka1!B2:B4 C5=Munka1!C2:C4 D5=Munka1!D2:D4", Said(c.S));
        // A single row or column of numbers, wherever it stands.
        c.Ed.AddSparks(c.S, c.S, R("B2:D2"), R("H9"), new SparkLook(SparkKind.WinLoss));
        c.Ed.AddSparks(c.S, c.S, R("B2:B4"), R("H10"), Line);
        Assert.EndsWith("H9=Munka1!B2:D2 H10=Munka1!B2:B4", Said(c.S));
        foreach (var (source, target, key) in ((string, string, string)[])[("B2:D4", "E2:E3", "refused.sparkPlace"), ("B2:D4", "G9", "refused.sparkPlace"), ("B2:D4", "D2:D4", "refused.sparkOver")])
        {
            Assert.Equal(key, Assert.Throws<EditRefusedException>(() => c.Ed.AddSparks(c.S, c.S, R(source), R(target), Line)).Key);
        }
        Assert.Equal(Said(c.S), Said(Again(c.Book).Sheets[0]));
        while (c.Book.History.CanUndo)
        {
            c.Book.History.Undo();
        }
        Assert.True(c.S.Sparks.IsEmpty);
        Assert.Null(c.S.Element("extLst"));
    }

    [Fact]
    public void TheirLookIsWhatWasChosen()
    {
        foreach (var kind in Enum.GetValues<SparkKind>())
        {
            foreach (var look in (SparkLook[])[new(kind), new(kind) { High = true, Low = true, Color = new Rgb(0x2E8B57) }, new(kind) { Negative = true, Ends = true, SameScale = true }, new(kind) { Dots = kind == SparkKind.Line }])
            {
                var c = Made(look);
                var palette = c.Book.Styles.Colors;
                var group = Assert.Single(Again(c.Book).Sheets[0].Sparks.All.Select(s => s.Group).Distinct());
                Assert.Equal(look, SparkLook.Of(group, palette));
                // The small picture in the panel is what comes out.
                Assert.Equal(look.Group(palette) with { Weight = group.Weight }, group);
            }
        }
        // Changed as a whole, whatever of it is selected; what Excel knows besides stays.
        var made = Made();
        var xml = new System.Xml.Linq.XElement(made.S.Xml);
        xml.Descendants().First(e => e.Name.LocalName == "sparklineGroup").Add(new System.Xml.Linq.XAttribute("rightToLeft", "1"));
        made.Book.History.Run("x", () => made.Book.SetXml(made.S, xml));
        made.Ed.ChangeSparks(made.S, [R("E3")], new SparkLook(SparkKind.Column) { High = true });
        Assert.All(made.S.Sparks.All, s => Assert.Equal((SparkKind.Column, true, true), (s.Group.Kind, s.Group.High is not null, s.Group.RightToLeft)));
        var steps = made.Book.History.Position;
        Again(made.Book);
        made.Book.History.Undo();
        Assert.All(made.S.Sparks.All, s => Assert.Equal(SparkKind.Line, s.Group.Kind));
        Assert.NotEqual(steps, made.Book.History.Position);
    }

    [Fact]
    public void TheyGoAlongWithTheirCells()
    {
        var c = Made();
        // Copied: as far away from their numbers as before.
        c.Fill("B6", "7|8|9/1|2|3");
        c.Ed.Paste(c.Ed.Copy(c.S, R("E2")), c.S, R("E6:E7"));
        Assert.EndsWith("E4=Munka1!B4:D4 E6=Munka1!B6:D6 E7=Munka1!B7:D7", Said(c.S));
        // Filled down.
        c.Fill("B8", "4|5|6");
        c.Ed.Fill(c.S, R("E7"), R("E7:E8"));
        Assert.EndsWith("E8=Munka1!B8:D8", Said(c.S));
        // Only the values: nothing comes along, and nothing is taken away.
        c.Ed.Paste(c.Ed.Copy(c.S, R("B2")), c.S, R("E8"), PasteWhat.Values);
        Assert.EndsWith("E8=Munka1!B8:D8", Said(c.S));
        // A whole cell in its place takes it away; so does emptying the cell altogether, but not deleting its content.
        c.Ed.Paste(c.Ed.Copy(c.S, R("B2")), c.S, R("E8"));
        Assert.EndsWith("E7=Munka1!B7:D7", Said(c.S));
        c.Ed.Clear(c.S, [R("E7")]);
        Assert.EndsWith("E7=Munka1!B7:D7", Said(c.S));
        c.Ed.Clear(c.S, [R("E7")], formats: true);
        Assert.EndsWith("E6=Munka1!B6:D6", Said(c.S));
        // Too close to the edge for their numbers.
        c.Ed.Paste(c.Ed.Copy(c.S, R("E2")), c.S, R("B1"));
        Assert.DoesNotContain("B1=", Said(c.S));
        // Cut to another sheet: they are there, and show what they have shown.
        var other = c.Ed.AddSheet(1, "Más lap");
        c.Ed.Paste(c.Ed.Cut(c.S, R("E2:E3")), other, R("A1"));
        Assert.Equal(("A1=Munka1!B2:D2 A2=Munka1!B3:D3", "E4=Munka1!B4:D4 E6=Munka1!B6:D6"), (Said(other), Said(c.S)));
        // Their numbers cut there, too: they follow.
        c.Ed.Paste(c.Ed.Cut(c.S, R("B2:D3")), other, R("B1"));
        Assert.Equal("A1='Más lap'!B1:D1 A2='Más lap'!B2:D2", Said(other));
        var again = Again(c.Book);
        Assert.Equal((Said(c.S), Said(other)), (Said(again.Sheets[0]), Said(again.Sheets[1])));
        while (c.Book.History.CanUndo)
        {
            c.Book.History.Undo();
        }
        Assert.True(c.S.Sparks.IsEmpty);
    }

    [Fact]
    public void ACopiedSheetHasItsOwn()
    {
        var c = Made();
        var (copy, incomplete) = c.Ed.DuplicateSheet(c.S);
        Assert.False(incomplete);
        Assert.Equal("E2='Munka1 (2)'!B2:D2 E3='Munka1 (2)'!B3:D3 E4='Munka1 (2)'!B4:D4", Said(copy));
        Assert.StartsWith("E2=Munka1!", Said(c.S));
        c.Ed.DeleteSparks(copy, [R("E1:E3")]);
        Assert.Equal((1, 3), (copy.Sparks.All.Count, c.S.Sparks.All.Count));
        Again(c.Book);
        c.Ed.DeleteSparks(copy, [R("A1:Z9")]);
        // Nothing empty is left in the file.
        Assert.Null(copy.Element("extLst"));
    }

    [Fact]
    public void TheyStandBesideRulesInTheOrderOfExcel()
    {
        // Rules and checks that look at other sheets, and slicers, live in the same list.
        var c = Made();
        var other = c.Ed.AddSheet(1, "Más");
        c.Ed.SetInput(other, 0, 0, "10");
        c.Ed.AddRule(c.S, [R("B2:D4")], new RuleDraft(RuleKind.Formula) { First = "=B2>Más!$A$1", Look = new StyleChange { Fill = 0xFFFF00 } });
        var ids = c.S.Element("extLst")!.Elements().Select(e => (string?)e.Attribute("uri")).ToList();
        Assert.Equal(["{78C0D931-6437-407d-A8EE-F0AAD7539E65}", "{05C60535-1F16-4fd2-B633-F4F36F0B64E0}"], ids);
        c.Ed.DeleteSparks(c.S, [R("E2:E4")]);
        Assert.Single(c.S.Element("extLst")!.Elements());
        c.Ed.AddSparks(c.S, c.S, R("B2:D4"), R("E2:E4"), Line);
        ids = [.. c.S.Element("extLst")!.Elements().Select(e => (string?)e.Attribute("uri"))];
        Assert.Equal("{05C60535-1F16-4fd2-B633-F4F36F0B64E0}", ids[1]);
        Again(c.Book);
    }

    [Fact]
    public void AProtectedSheetStaysAsItIs()
    {
        var c = Made();
        c.Book.History.Run("x", () => c.Book.SetXml(c.S, "sheetProtection", new System.Xml.Linq.XElement(Sheet.Ns + "sheetProtection", new System.Xml.Linq.XAttribute("sheet", 1))));
        Assert.Equal("refused.protected", Assert.Throws<EditRefusedException>(() => c.Ed.AddSparks(c.S, c.S, R("B2:D4"), R("F2:F4"), Line)).Key);
        Assert.Equal("refused.protected", Assert.Throws<EditRefusedException>(() => c.Ed.DeleteSparks(c.S, [R("E2")])).Key);
        Assert.Equal("refused.protected", Assert.Throws<EditRefusedException>(() => c.Ed.ChangeSparks(c.S, [R("E2")], new SparkLook(SparkKind.Column))).Key);
    }
}
