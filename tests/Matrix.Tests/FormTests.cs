// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Common.Forms;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Forms;
using Matrix.Sheets.Model;
using Xunit;

namespace Matrix.Tests;

/// <summary>The form of a table: how it looks is kept in the file, and records are read, written and found with it.</summary>
public class FormTests
{
    private static readonly CultureInfo Hu = CultureInfo.GetCultureInfo("hu-HU");

    /// <summary>People from A1: name, town, born, fee, twice the fee as a formula.</summary>
    private static Calc People()
    {
        var c = new Calc("hu-HU").Fill("A1", "Név|Város|Született|Díj|Dupla/Kovács Anna|Pécs|1950.03.04|1250|=D2*2/Szűcs Béla|Győr|1948.11.30|900|=D3*2/Őri Éva|Pécs|1961.07.15|1100|=D4*2");
        c.Ed.MakeTable(c.S, Calc.Range("A1:E4"), true);
        return c;
    }

    private static TableInfo T(Calc c, int i = 0) => c.Book.Tables[i];

    private static TableRecords Records(Calc c, int i = 0) => new(c.Ed, T(c, i), e => ("", e is EditRefusedException r ? r.Key : e.GetType().Name));

    private static FieldLayout F(string column, string label = "", bool hidden = false) => new(column) { Label = label, IsHidden = hidden };

    private static Workbook Again(Workbook book, out byte[] file)
    {
        file = XlsxWriter.Write(book);
        PreservationTests.AssertValid(file);
        XlsxWriter.Verify(book, file);
        return XlsxReader.Read(file, Hu);
    }

    private static void Protect(Calc c) => c.Book.History.Run("x", () => c.Book.SetXml(c.S, "sheetProtection", new XElement(Sheet.Ns + "sheetProtection", new XAttribute("sheet", 1))));

    private static List<string> Row(IRecordSource s, int record) => [.. Enumerable.Range(0, s.Fields.Count).Select(i => s.Read(record, i).Shown)];

    // ---- In the file ----

    [Fact]
    public void TheRestOfTheFileStaysAsItWas()
    {
        var file = FullSample.Build();
        var book = XlsxReader.Read(file, Hu);
        var ed = new Editor(book);
        Assert.Empty(book.Forms);
        // Only looking at a form changes nothing.
        var records = new TableRecords(ed, book.Tables[0], _ => ("", ""));
        Assert.True(records.Count > 0);
        Assert.False(book.History.IsDirty);
        Assert.Empty(PreservationTests.Differences(file, XlsxWriter.Write(book)));

        ed.SetForm(book.Tables[0], [.. book.Tables[0].Columns.Select(c => F(c, c + " felirata"))]);
        var again = Again(book, out var saved);
        var added = OoxmlPackage.Read(saved).PartNames.Except(OoxmlPackage.Read(file).PartNames).ToArray();
        Assert.Equal(2, added.Count(p => p.StartsWith("customXml/item", StringComparison.Ordinal)));
        Assert.Empty(PreservationTests.Differences(file, saved, added));
        Assert.Equal(book.Tables[0].Columns[0] + " felirata", again.FormOf(again.Tables[0])!.Fields[0].Label);
        Assert.Equal("megmarad", again.Package!.Xml("customXml/item1.xml")!.Value);

        // Back to how it began: nothing of it is left.
        new Editor(again).SetForm(again.Tables[0], null);
        Again(again, out saved);
        Assert.Empty(PreservationTests.Differences(file, saved));
    }

    [Fact]
    public void TheFormIsKeptWithEverythingInIt()
    {
        var c = People();
        c.Ed.SetForm(T(c), [F("Város", "Hol lakik? < & > \" '"), F("Név"), F("Díj", hidden: true), new FieldLayout("Született") { List = FieldList.None }, new FieldLayout("Dupla") { List = FieldList.Own, Choices = ["igen", " nem \n lesz ", "", "Igen"] }]);
        var form = c.Book.FormOf(T(c))!;
        var book = Again(c.Book, out _);
        Assert.Equal(form, book.FormOf(book.Tables[0]));
        Assert.Equal(["Város", "Név", "Díj", "Született", "Dupla"], form.Fields.Select(f => f.Column));
        Assert.Equal("Hol lakik? < & > \" '", form.Fields[0].Label);
        Assert.True(form.Fields[2].IsHidden);
        Assert.Equal(["igen", "nem lesz"], form.Fields[4].Choices);

        c.Book.History.Undo();
        Assert.Null(c.Book.FormOf(T(c)));
        c.Book.History.Redo();
        Assert.Equal(form, c.Book.FormOf(T(c)));
        // The same again is no step.
        var position = c.Book.History.Position;
        c.Ed.SetForm(T(c), form.Fields);
        Assert.Equal(position, c.Book.History.Position);
        // All as it began is no form.
        c.Ed.SetForm(T(c), [.. T(c).Columns.Select(x => F(x))]);
        Assert.Empty(c.Book.Forms);
    }

    [Fact]
    public void WhatANewerProgramWroteStays()
    {
        var c = People();
        c.Ed.SetForm(T(c), [F("Név", "Neve")]);
        var package = OoxmlPackage.Read(XlsxWriter.Write(c.Book));
        var part = package.PartNames.First(p => p.StartsWith("customXml/item", StringComparison.Ordinal) && !p.Contains("Props"));
        var root = package.Xml(part)!;
        var form = root.Elements().Single();
        form.SetAttributeValue("color", "kék");
        form.Elements().First().SetAttributeValue("size", "nagy");
        form.Elements().First().Add(new XElement(FormLayout.Ns + "picture", "x"));
        form.Add(new XElement(FormLayout.Ns + "page", "y"));
        root.Add(new XElement(FormLayout.Ns + "query", "z"), new XElement(FormLayout.Ns + "form"), new XElement("valami"));
        package.Set(part, root);
        var book = XlsxReader.Read(package.ToBytes(), Hu);
        Assert.Equal("Neve", Assert.Single(book.Forms).Fields[0].Label);
        new Editor(book).SetForm(book.Tables[0], [F("Név", "Másik")]);
        root = Again(book, out _).Package!.Xml(part)!;
        form = root.Elements().First();
        Assert.Equal(("kék", "nagy", "Másik"), ((string?)form.Attribute("color"), (string?)form.Elements().First().Attribute("size"), (string?)form.Elements().First().Attribute("label")));
        Assert.Contains(form.Elements().First().Elements(), e => e.Name.LocalName == "picture");
        Assert.Contains(form.Elements(), e => e.Name.LocalName == "page");
        Assert.Contains(root.Elements(), e => e.Name.LocalName == "query");
    }

    [Theory]
    [InlineData("<forms xmlns='urn:matrix-spreadsheet:forms:1'>")]
    [InlineData("<forms xmlns='urn:matrix-spreadsheet:forms:2'><form table='Táblázat1'><field column='Név' label='x'/></form></forms>")]
    [InlineData("<forms xmlns='urn:matrix-spreadsheet:forms:1'><form table='Táblázat1' id='-5'><field/><field column='Nincs ilyen' id='99999999999999'/><field column='Név' id='x' hidden='talán' list='micsoda'/><field column='Név' label='kétszer'/></form><form table='Táblázat1'/><form table=''/></forms>")]
    public void ADamagedDescriptionDoesNoHarm(string xml)
    {
        var c = People();
        c.Ed.SetForm(T(c), [F("Név", "Neve")]);
        var package = OoxmlPackage.Read(XlsxWriter.Write(c.Book));
        var part = package.PartNames.First(p => p.StartsWith("customXml/item", StringComparison.Ordinal) && !p.Contains("Props"));
        package.Set(part, System.Text.Encoding.UTF8.GetBytes(xml));
        var book = XlsxReader.Read(package.ToBytes(), Hu);
        var records = new TableRecords(new Editor(book), book.Tables[0], _ => ("", ""));
        Assert.Equal(["Név", "Város", "Született", "Díj", "Dupla"], records.Fields.Select(f => f.Label).Order(Comparer<string>.Create((a, b) => Array.IndexOf([.. book.Tables[0].Columns], a) - Array.IndexOf([.. book.Tables[0].Columns], b))));
        Assert.All(records.Fields, f => Assert.False(f.IsHidden));
        new Editor(book).SetForm(book.Tables[0], [F("Név", "Új")]);
        Assert.Equal("Új", book.FormOf(book.Tables[0])!.Fields[0].Label);
        XlsxWriter.Write(book);
    }

    // ---- Along with the table ----

    [Fact]
    public void TheFormFollowsItsTable()
    {
        var c = People();
        c.Ed.SetForm(T(c), [F("Város", "Hol lakik?"), F("Név", "Neve"), F("Született"), F("Díj", hidden: true), F("Dupla")]);
        c.Ed.RenameTable(T(c), "Tagok");
        Assert.Equal("Tagok", Assert.Single(c.Book.Forms).Table);
        c["B1"] = "Település";
        Assert.Equal(["Település", "Név", "Született", "Díj", "Dupla"], c.Book.FormOf(T(c))!.Fields.Select(f => f.Column));
        Assert.Equal("Hol lakik?", c.Book.FormOf(T(c))!.Fields[0].Label);
        // A new column comes after the one it follows in the table.
        c.Ed.InsertCols(c.S, 1, 1);
        Assert.Equal(["Hol lakik?", "Neve", T(c).Columns[1], "Született", "Díj", "Dupla"], Records(c).Fields.Select(f => f.Label));
        c.Ed.DeleteCols(c.S, 2, 1);
        Assert.DoesNotContain(c.Book.FormOf(T(c))!.Fields, f => f.Column == "Település");
        var book = Again(c.Book, out _);
        Assert.Equal("Neve", book.FormOf(book.Tables[0])!.Fields[0].Label);
        while (c.Book.FormOf(T(c)) is not null)
        {
            c.Book.History.Undo();
        }
        Assert.Equal(["Név", "Város", "Született", "Díj", "Dupla"], Records(c).Fields.Select(f => f.Label));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void WithItsTableTheFormGoes(int how)
    {
        var c = People();
        c.Ed.AddSheet(1);
        c.Ed.SetForm(T(c), [F("Név", "Neve")]);
        switch (how)
        {
            case 0: c.Ed.MakePlain(T(c), true); break;
            case 1: c.Ed.DeleteSheet(c.S); break;
            case 2: c.Ed.DeleteRows(c.S, 0, 6); break;
            default: c.Ed.DeleteCols(c.S, 0, 6); break;
        }
        Assert.Empty(c.Book.Tables);
        Assert.Empty(c.Book.Forms);
        Again(c.Book, out _);
        c.Book.History.Undo();
        Assert.Equal("Neve", c.Book.FormOf(T(c))!.Fields[0].Label);
        c.Book.History.Redo();
        Assert.Empty(c.Book.Forms);
    }

    [Fact]
    public void ACopyOfTheSheetHasTheFormToo()
    {
        var c = People();
        c.Ed.SetForm(T(c), [F("Név", "Neve")]);
        var copy = c.Ed.DuplicateSheet(c.S).Copy;
        var other = c.Book.Tables.Single(t => t.Sheet == copy);
        Assert.Equal("Neve", c.Book.FormOf(other)!.Fields[0].Label);
        c.Ed.SetForm(other, [F("Név", "Másik")]);
        var book = Again(c.Book, out _);
        Assert.Equal(["Neve", "Másik"], book.Tables.Select(t => book.FormOf(t)!.Fields[0].Label));
        c.Book.History.Undo();
        c.Book.History.Undo();
        Assert.Single(c.Book.Forms);
    }

    // ---- Records ----

    [Fact]
    public void ARowIsARecord()
    {
        var c = People();
        var r = Records(c);
        var since = r.LastStep;
        Assert.Equal(3, r.Count);
        Assert.Equal([FieldKind.Text, FieldKind.Text, FieldKind.Date, FieldKind.Number, FieldKind.Number], r.Fields.Select(f => f.Kind));
        Assert.Equal(["Kovács Anna", "Pécs", c.Shown("C2"), "1250", "2500"], Row(r, 0));
        Assert.Equal(FieldLock.Calculated, r.Read(0, 4).Lock);
        Assert.Equal("refused.formCalculated", r.Write(0, 4, "5", false)!.Text);
        Assert.Equal("refused.formFormula", r.Write(0, 3, "=1+1", false)!.Text);

        Assert.Null(r.Write(1, 3, "950", false));
        Assert.Equal("1900", c["E3"]);
        Assert.Null(r.Write(1, 1, "Sopron", false));
        // Both fields of the same record are one step.
        Assert.Equal(1, r.Step(false, since));
        Assert.Equal(("900", "Győr"), (c["D3"], c["B3"]));
        Assert.False(r.CanStep(false, since));
        Assert.Equal(1, r.Step(true, since));
        Assert.Equal(("950", "Sopron"), (c["D3"], c["B3"]));
        Assert.Null(r.Write(1, 1, "", false));
        Assert.Equal("", c["B3"]);
    }

    [Fact]
    public void ANewRecordIsARowAtTheEnd()
    {
        var c = People();
        c.Ed.SetTotalsRow(T(c), true);
        var r = Records(c);
        var s = new RecordSession(r);
        s.New();
        Assert.True(s.IsNew);
        Assert.Equal(FieldLock.Calculated, s.Entries[4].Value.Lock);
        s.Entries[0].Text = "Új Ember";
        Assert.Null(s.Take(s.Entries[0]));
        s.Entries[3].Text = "10";
        Assert.Null(s.Take(s.Entries[3]));
        Assert.Equal((4, 3, false), (r.Count, s.Record, s.IsNew));
        Assert.Equal("20", s.Entries[4].Value.Shown);
        Assert.Equal("A1:E6", T(c).Area.ToString());
        Again(c.Book, out _);
        // One step takes the whole record back, and the row with it.
        Assert.True(s.Step(false));
        Assert.Equal((3, "A1:E5"), (r.Count, T(c).Area.ToString()));
        Assert.True(s.IsNew);
        Assert.False(s.Step(false));
        Assert.True(s.Step(true));
        Assert.Equal("Új Ember", s.Entries[0].Value.Shown);
    }

    [Fact]
    public void EmptyRowsAtTheEndAreFilledFirst()
    {
        var c = People();
        c.Ed.ResizeTable(T(c), Calc.Range("A1:E7"));
        var r = Records(c);
        Assert.Equal(3, r.Count);
        Assert.Null(r.Write(3, 0, "Negyedik", false));
        Assert.Equal(("Negyedik", 4, "A1:E7"), (c["A5"], r.Count, T(c).Area.ToString()));
        // An empty row in the middle is a record like any other.
        Assert.Null(r.Delete(3));
        Assert.Equal((3, "A1:E6"), (r.Count, T(c).Area.ToString()));
    }

    [Fact]
    public void ATableWithNothingInIt()
    {
        var c = new Calc("hu-HU").Fill("A1", "Név|Kor");
        c.Ed.MakeTable(c.S, Calc.Range("A1:B2"), true);
        var s = new RecordSession(Records(c));
        Assert.True(s.IsNew);
        Assert.Null(s.Delete());
        s.Entries[0].Text = "Első";
        Assert.Null(s.Take(s.Entries[0]));
        Assert.Equal(("Első", 1, "A1:B2"), (c["A2"], s.Source.Count, T(c).Area.ToString()));
        // The only row of a table is emptied, not taken out.
        Assert.Null(s.Delete());
        Assert.True(s.IsNew);
        Assert.Equal(("", "A1:B2"), (c["A2"], T(c).Area.ToString()));
        Assert.True(s.Step(false));
        Assert.Equal("Első", s.Entries[0].Value.Shown);
    }

    [Fact]
    public void DeletingShowsTheNextOne()
    {
        var c = People();
        var s = new RecordSession(Records(c), 1);
        c["G3"] = "marad";
        Assert.Null(s.Delete());
        Assert.Equal("Őri Éva", s.Entries[0].Value.Shown);
        Assert.Equal("marad", c["G3"]);
        Assert.Null(s.Delete());
        Assert.Equal((0, "Kovács Anna"), (s.Record, s.Entries[0].Value.Shown));
        Assert.True(s.Step(false));
        Assert.Equal((1, "Őri Éva"), (s.Record, s.Entries[0].Value.Shown));
        Assert.True(s.Step(false));
        Assert.Equal((1, "Szűcs Béla"), (s.Record, s.Entries[0].Value.Shown));
    }

    [Fact]
    public void AProtectedSheetIsOnlyRead()
    {
        var c = People();
        Protect(c);
        var r = Records(c);
        var since = r.LastStep;
        Assert.Equal(FieldLock.Protected, r.Read(0, 0).Lock);
        Assert.Equal(FieldLock.Protected, r.Read(3, 0).Lock);
        Assert.Equal("refused.protected", r.Write(0, 0, "x", false)!.Text);
        Assert.NotNull(r.Write(3, 0, "x", false));
        Assert.NotNull(r.Delete(0));
        Assert.Equal("Kovács Anna", c["A2"]);
        Assert.False(r.CanStep(false, since));
    }

    [Fact]
    public void CodesStayCodes()
    {
        var c = new Calc("hu-HU").Fill("A1", "Kód|Telefon|Szám/'0012|'06301234567|5/'0013|'06209876543|6");
        c.Ed.MakeTable(c.S, Calc.Range("A1:C3"), true);
        var r = Records(c);
        Assert.Equal("0012", r.Read(0, 0).Typed);
        Assert.Equal(FieldKind.Text, r.Fields[0].Kind);
        Assert.Null(r.Write(2, 0, "0014", false));
        Assert.Null(r.Write(2, 1, "06701112222", false));
        Assert.Null(r.Write(2, 2, "007", false));
        Assert.True(c.S.ValueAt(3, 0).IsText);
        Assert.Equal(("0014", "06701112222", "7"), (c["A4"], c["B4"], c["C4"]));
        // What is said with signs that begin a formula elsewhere is a text here.
        c.Fill("E1", "Jegy/alma/körte");
        c.Ed.MakeTable(c.S, Calc.Range("E1:E3"), true);
        var other = Records(c, 1);
        Assert.Null(other.Write(0, 0, "-A2", false));
        Assert.Equal("-A2", c["E2"]);
        Assert.Null(other.Write(0, 0, "'idézet", false));
        Assert.Equal("'idézet", c["E2"]);
        Assert.Equal("'idézet", other.Read(0, 0).Typed);
        Assert.Null(other.Write(0, 0, "két\nsor", false));
        Assert.Equal("két\nsor", c["E2"]);
    }

    [Fact]
    public void AFilterDoesNotHideRecordsFromTheForm()
    {
        var c = People();
        c.Ed.SetFilter(c.S, c.S.Filters.First().Area, c.S.Filters.First().Table, 1, new FilterChoice { Values = ["Pécs"] });
        var r = Records(c);
        Assert.Equal([false, true, false, false], Enumerable.Range(0, 4).Select(r.IsOutOfSight));
        Assert.Equal("Szűcs Béla", r.Read(1, 0).Shown);
    }

    [Fact]
    public void WhatHappensToTheSheetIsSeen()
    {
        var c = People();
        var s = new RecordSession(Records(c), 2);
        var changes = 0;
        s.Changed += () => changes++;
        s.Refresh();
        Assert.Equal(0, changes);
        c.Ed.InsertRows(c.S, 0, 2);
        c["D6"] = "5";
        s.Refresh();
        Assert.Equal(("5", "10"), (s.Entries[3].Value.Shown, s.Entries[4].Value.Shown));
        // What is being typed is not lost.
        s.Entries[0].Text = "Félig írt";
        c["B6"] = "Eger";
        s.Refresh();
        Assert.Equal(("Félig írt", "Eger"), (s.Entries[0].Text, s.Entries[1].Text));
        Assert.Equal(s.Entries[0], s.Open);
        s.Go(0);
        Assert.Null(s.Open);
    }

    [Fact]
    public void WhatWasTakenBackBeforeStaysSo()
    {
        var c = People();
        c.Ed.MakePlain(T(c), false);
        c.Book.History.Undo();
        var r = Records(c);
        var since = r.LastStep;
        // Doing that again would take the table away from under the form.
        Assert.True(c.Book.History.CanRedo);
        Assert.False(r.CanStep(true, since));
        Assert.Null(r.Step(true, since));
        Assert.Equal(3, r.Count);
        Assert.Null(r.Write(0, 1, "Eger", false));
        Assert.Equal(0, r.Step(false, since));
        Assert.Equal(0, r.Step(true, since));
        Assert.Equal("Eger", c["B2"]);
    }

    [Fact]
    public void CutCellsAndTheFormGetAlong()
    {
        var c = People();
        var r = Records(c);
        var since = r.LastStep;
        var clip = c.Ed.Cut(c.S, Calc.Range("A3:B3"));
        Assert.Null(r.Write(1, 3, "950", false));
        c.Ed.Paste(clip, c.S, Calc.Range("H9"));
        Assert.Equal(["", ""], Row(r, 1)[..2]);
        Assert.Equal(("Szűcs Béla", "950"), (c["H9"], c["D3"]));
        // From the form everything done since it was opened can be taken back.
        Assert.Null(r.Step(false, since));
        Assert.Equal("Szűcs Béla", r.Read(1, 0).Shown);
        Assert.Equal(1, r.Step(false, since));
        Assert.Equal("900", r.Read(1, 3).Typed);
        Assert.False(r.CanStep(false, since));
        Again(c.Book, out _);
    }

    [Fact]
    public void WhatIsFilledInIsRecorded()
    {
        var c = People();
        var made = MacroTests.Record(c, () =>
        {
            var r = Records(c);
            Assert.Null(r.Write(0, 1, "Eger", false));
            Assert.Null(r.Write(3, 0, "Új Elek", false));
            Assert.Null(r.Delete(1));
        });
        var other = People();
        MacroTests.Play(other, made);
        Assert.Equal(("Eger", "Őri Éva", "Új Elek", "A1:E4"), (other["B2"], other["A3"], other["A4"], T(other).Area.ToString()));
        // How the form looks is not among the steps, and whoever records is told.
        var looks = MacroTests.Record(c, () => c.Ed.SetForm(T(c), [F("Város"), F("Név")]));
        Assert.IsType<Matrix.Sheets.Macros.SkippedStep>(Assert.Single(looks.Steps));
    }

    // ---- Choices ----

    [Fact]
    public void ChoicesComeFromTheDataOrTheUser()
    {
        var c = new Calc("hu-HU").Fill("A1", "Fajta|Fizetve|Név/étel|IGAZ|a/ital|HAMIS|b/étel|IGAZ|c/étel|IGAZ|d/ital|HAMIS|e/étel|IGAZ|f");
        c.Ed.MakeTable(c.S, Calc.Range("A1:C7"), true);
        var r = Records(c);
        var since = r.LastStep;
        Assert.Equal(["étel", "ital"], r.Choices(0, 0));
        Assert.Equal(["IGAZ", "HAMIS"], r.Choices(6, 1));
        Assert.Empty(r.Choices(0, 2));
        Assert.Null(r.Arrange([new FieldLayout("Fajta") { List = FieldList.None }, F("Fizetve"), new FieldLayout("Név") { List = FieldList.Values }]));
        Assert.Empty(r.Choices(0, 0));
        Assert.Equal(["a", "b", "c", "d", "e", "f"], r.Choices(0, 2));
        // Arranging goes on as one step.
        Assert.Null(r.Arrange([new FieldLayout("Név") { List = FieldList.Own, Choices = ["x", "y"] }, F("Fajta"), F("Fizetve")]));
        Assert.Equal(["x", "y"], r.Choices(0, 0));
        Assert.Null(r.Step(false, since));
        Assert.Null(c.Book.FormOf(T(c)));
        // Anything else may be typed all the same.
        Assert.Null(r.Write(0, 0, "ajándék", false));
    }

    [Fact]
    public void TheRulesOfTheTableHold()
    {
        var c = new Calc("hu-HU").Fill("A1", "Fajta|Darab|Nap/étel|1|2026.01.02/ital|2|2026.01.03");
        c.Ed.MakeTable(c.S, Calc.Range("A1:C3"), true);
        c.Ed.SetCheck(c.S, null, [Calc.Range("A2:A3")], Draft(CheckKind.List, CheckLevel.Stop) with { Items = ["étel", "ital", "egyéb"] });
        c.Ed.SetCheck(c.S, null, [Calc.Range("B2:B3")], Draft(CheckKind.Whole, CheckLevel.Ask) with { Comparison = Comparison.Between, First = "1", Second = "10", PromptTitle = "Darab", Prompt = "1 és 10 között" });
        c.Ed.SetCheck(c.S, null, [Calc.Range("C2:C3")], Draft(CheckKind.Date, CheckLevel.Tell) with { Comparison = Comparison.AtLeast, First = "2026.01.01" });
        var r = Records(c);
        Assert.True(r.Fields[0].HasRuleList);
        Assert.Equal(["étel", "ital", "egyéb"], r.Choices(2, 0));
        Assert.Equal("1 és 10 között", r.Fields[1].Hint);
        Assert.Equal((ProblemLevel.Stop, "étel"), (r.Write(0, 0, "bútor", false)!.Level, c["A2"]));
        Assert.Null(r.Write(0, 0, "egyéb", false));
        Assert.Equal((ProblemLevel.Ask, "1"), (r.Write(0, 1, "50", false)!.Level, c["B2"]));
        Assert.Null(r.Write(0, 1, "50", true));
        Assert.Equal("50", c["B2"]);
        Assert.Equal(ProblemLevel.Tell, r.Write(0, 2, "2020.01.01", false)!.Level);
        Assert.Equal("2020.01.01", c.Shown("C2").Replace(" ", "", StringComparison.Ordinal).TrimEnd((char)46));
        // A refused beginning leaves no row behind.
        Assert.Equal(ProblemLevel.Stop, r.Write(2, 0, "bútor", false)!.Level);
        Assert.Equal((2, "A1:C3"), (r.Count, T(c).Area.ToString()));
        // The rules go on in new rows.
        Assert.Null(r.Write(2, 1, "3", false));
        Assert.Equal(ProblemLevel.Stop, r.Write(2, 0, "bútor", false)!.Level);
    }

    private static CheckDraft Draft(CheckKind kind, CheckLevel level) => new(kind) { Level = level };

    // ---- Searching ----

    private static List<int> Found(IRecordSource source, string query)
    {
        var s = new RecordSearch(source) { Query = query };
        while (s.Go(50))
        {
        }
        return [.. s.Hits];
    }

    [Fact]
    public void WordsAreFoundInAnyField()
    {
        var c = People();
        c["D2"] = "1250 Ft";
        var r = Records(c);
        Assert.Equal([0], Found(r, "kovacs"));
        Assert.Equal([0], Found(r, "KOVÁCS"));
        Assert.Equal([0, 2], Found(r, "pecs"));
        Assert.Equal([2], Found(r, "pécs éva"));
        Assert.Empty(Found(r, "pécs béla"));
        Assert.Equal([1], Found(r, "szucs"));
        Assert.Equal([2], Found(r, "ori"));
        Assert.Equal([0], Found(r, "1250"));
        Assert.Equal([1], Found(r, "1948.11"));
        Assert.Empty(Found(r, "   "));
        Assert.Empty(Found(r, "annapecs"));
        // A hidden field is searched, too.
        r.Arrange([F("Város", hidden: true)]);
        Assert.Equal([1], Found(r, "győr"));
    }

    [Fact]
    public void TheListSaysWhereItWasFound()
    {
        var c = People();
        var r = Records(c);
        var s = new RecordSearch(r) { Query = "pecs an" };
        s.Go(1000);
        Assert.Equal([new TextPiece("Kovács ", false), new TextPiece("An", true), new TextPiece("na", false)], s.Mark("Kovács Anna"));
        var fields = s.Describe(0, RecordSession.TitleOf(r, 0));
        Assert.Equal("Város", fields[0].Label);
        Assert.Equal([new TextPiece("Pécs", true)], fields[0].Text);
        Assert.DoesNotContain(fields, f => f.Label == "Név");
        // The search notices what changes meanwhile.
        c["B3"] = "Pécs";
        c["A3"] = "Antal";
        Assert.False(s.IsDone);
        s.Go(1000);
        Assert.True(s.IsDone);
        Assert.Equal([0, 1], s.Hits);
    }

    [Theory]
    [InlineData("ÁRVÍZTŰRŐ TÜKÖRFÚRÓGÉP", "arvizturo tukorfurogep")]
    [InlineData("Straße Łódź ĳ ǆ", "straße łodz ĳ ǆ")]
    [InlineData("İstanbul", "istanbul")]
    public void PlainTextIsAsLongAsTheText(string text, string plain)
    {
        Assert.Equal(plain, PlainText.Of(text));
        Assert.Equal(text.Length, PlainText.Of(text).Length);
    }

    [Fact]
    public void ARecordIsCalledByItsFirstText()
    {
        var c = new Calc("hu-HU").Fill("A1", "Szám|Név|Megjegyzés/12|Kiss Pál|jó/13||rossz/14");
        c.Ed.MakeTable(c.S, Calc.Range("A1:C4"), true);
        var r = Records(c);
        Assert.Equal(["Kiss Pál", "rossz", "14", ""], Enumerable.Range(0, 4).Select(i => RecordSession.TitleOf(r, i)));
    }
}
