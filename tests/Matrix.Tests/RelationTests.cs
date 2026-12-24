// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Common.Forms;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Forms;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Xunit;
using SortKey = Matrix.Sheets.Editing.SortKey;

namespace Matrix.Tests;

/// <summary>Tables that refer to each other: the link is kept in the file, nothing that is referred to gets lost, and the rules of the columns hold.</summary>
public class RelationTests
{
    private static readonly CultureInfo Hu = CultureInfo.GetCultureInfo("hu-HU");

    /// <summary>Four customers on the first sheet, six invoices on the second one; all of them made up.</summary>
    private sealed class Shop
    {
        public Shop(bool linked = true)
        {
            C = new Calc("hu-HU").Fill("A1", "Kód|Név|Város/V-01|Minta Mária|Pécs/V-02|Próba Kft.|Győr/V-03|Teszt Elek|Pécs/V-04|Senki Sándor|Eger");
            Ed.MakeTable(C.S, Calc.Range("A1:C5"), true);
            Ed.RenameTable(Book.Tables[0], "Vevők");
            Invoices = Ed.AddSheet(1, "Számlák");
            Put(Invoices, "A1", "Szám|Vevő|Összeg|Fizetve/1|V-01|1000|igen/2|V-02|2500|nem/3|V-01|800|/4|V-03|12000|igen/5|v-01|40|nem/6|V-02|999|igen");
            Ed.MakeTable(Invoices, Calc.Range("A1:D7"), true);
            Ed.RenameTable(Book.Tables[1], "Bizonylatok");
            if (linked)
            {
                Ed.SetLink(Child, 1, Parent, 0);
            }
            Ed.Said += (key, args) => Said.Add(key + ":" + string.Join(",", args));
        }

        public Calc C { get; }

        public Editor Ed => C.Ed;

        public Workbook Book => C.Book;

        public Sheet Customers => C.S;

        public Sheet Invoices { get; }

        public TableInfo Parent => Book.Tables.First(t => t.Columns.Contains("Város"));

        public TableInfo Child => Book.Tables.First(t => t.Columns.Contains("Összeg"));

        public LiveLink Link => Assert.Single(Book.Relations.Links);

        public List<string> Said { get; } = [];

        public void Put(Sheet s, string from, string table)
        {
            var (r, c) = Calc.At(from);
            foreach (var (line, i) in table.Split('/').Select((x, i) => (x, i)))
            {
                foreach (var (v, j) in line.Split('|').Select((x, j) => (x, j)))
                {
                    if (v.Length > 0)
                    {
                        Ed.SetInput(s, r + i, c + j, v);
                    }
                }
            }
        }

        public string At(Sheet s, string a1) => Calc.At(a1) is var (r, c) ? Calc.Text(s.ValueAt(r, c)) : "";

        /// <summary>Which customer each invoice is for.</summary>
        public string Refs => string.Join(' ', Enumerable.Range(Child.DataArea.Row1, Child.DataArea.Rows).Select(r => Calc.Text(Child.Sheet.ValueAt(r, Child.Area.Col1 + 1))));

        /// <summary>The edit is refused, for this reason, and nothing has changed.</summary>
        public object[] Refused(string key, Action edit)
        {
            var (state, position) = (Calc.State(Book), Book.History.Position);
            var e = Assert.Throws<EditRefusedException>(edit);
            Assert.Equal(key, e.Key);
            Assert.Equal(position, Book.History.Position);
            Assert.Equal(state, Calc.State(Book));
            AssertCounts();
            return e.Args;
        }

        /// <summary>What is known about the columns is what really stands there.</summary>
        public void AssertCounts()
        {
            foreach (var (t, c) in Book.Relations.Links.SelectMany(l => new[] { (l.Child, l.ChildColumn), (l.Parent, l.ParentColumn) }).Concat(Book.Relations.Rules.Select(r => (r.Table, r.Column))))
            {
                var fresh = new KeyColumn(t, c);
                Assert.Equal(fresh.All.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase).Select(k => (k.Key.ToUpperInvariant(), k.Value)), Book.Relations.Keys(t, c).All.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase).Select(k => (k.Key.ToUpperInvariant(), k.Value)));
            }
        }

        public Workbook Again(out byte[] file)
        {
            file = XlsxWriter.Write(Book);
            PreservationTests.AssertValid(file);
            XlsxWriter.Verify(Book, file);
            return XlsxReader.Read(file, Hu);
        }

        /// <summary>The cells the list of a cell offers.</summary>
        public string Offered(string a1) => Calc.At(a1) is var (r, c) ? string.Join(' ', Invoices.Checks.ChoicesAt(r, c)?.Shown.Select(x => x.Text) ?? []) : "";
    }

    private static ColumnKey Key(string table, string column) => new(table, 0, column, 0);

    // ---- In the file ----

    [Fact]
    public void ALinkIsKeptAndIsAListInExcelToo()
    {
        var s = new Shop();
        s.Ed.SetColumnRule(s.Child, 0, true, true);
        s.Ed.SetColumnRule(s.Child, 2, true, false);
        var book = s.Again(out var file);
        Assert.Equal(s.Book.Relations.All, book.Relations.All);
        var link = Assert.Single(book.Relations.Links);
        Assert.Equal(("Bizonylatok", "Vevő", "Vevők", "Kód", true), (link.Child.Name, link.ChildColumnName, link.Parent.Name, link.ParentColumnName, link.Link.Protects));
        Assert.Equal([(true, true), (true, false)], book.Relations.Rules.Select(r => (r.Rule.IsRequired, r.Rule.IsUnique)));
        // Excel knows nothing of links, but it has the list with the arrow.
        var check = book.Sheets[1].Checks.At(1, 1)!;
        Assert.Equal((CheckKind.List, true, CheckLevel.Stop), (check.Kind, check.IsEnforced, check.Level));
        Assert.Equal("Munka1!$A$2:$A$5", Assert.Single(check.Formulas));
        Assert.Equal("B2:B7", string.Join(' ', check.Areas.Select(a => A1.Range(a))));
        Assert.Equal("V-01 V-02 V-03 V-04", s.Offered("B7"));

        new Editor(book).RemoveLink(link.Link);
        Assert.Empty(book.Relations.Links);
        Assert.True(book.Sheets[1].Checks.IsEmpty);
        Assert.Equal(2, book.Relations.Rules.Count);
        Assert.NotEmpty(file);
    }

    [Fact]
    public void TheRestOfTheFileStaysAsItWas()
    {
        var file = FullSample.Build();
        var book = XlsxReader.Read(file, Hu);
        var ed = new Editor(book);
        Assert.True(book.Relations.All.IsEmpty);
        ed.SetColumnRule(book.Tables[0], 0, true, false);
        var saved = XlsxWriter.Write(book);
        PreservationTests.AssertValid(saved);
        var added = OoxmlPackage.Read(saved).PartNames.Except(OoxmlPackage.Read(file).PartNames).ToArray();
        Assert.Equal(2, added.Count(p => p.StartsWith("customXml/item", StringComparison.Ordinal)));
        Assert.Empty(PreservationTests.Differences(file, saved, added));
        ed.SetColumnRule(book.Tables[0], 0, false, false);
        Assert.Empty(PreservationTests.Differences(file, XlsxWriter.Write(book)));
    }

    [Fact]
    public void WhatANewerProgramWroteStays()
    {
        var s = new Shop();
        s.Ed.SetColumnRule(s.Child, 0, true, false);
        var package = OoxmlPackage.Read(XlsxWriter.Write(s.Book));
        var part = OwnPart.Find(package, TableRelations.Element)!.Value.Part;
        var root = package.Xml(part)!;
        root.SetAttributeValue("version", "7");
        var link = root.Elements().First();
        link.SetAttributeValue("follows", "never");
        link.Elements().First().SetAttributeValue("also", "x");
        link.Add(new XElement(TableRelations.Ns + "join", "z"));
        root.Elements().Last().SetAttributeValue("pattern", "V-??");
        root.Add(new XElement(TableRelations.Ns + "query", "q"));
        package.Set(part, root);
        var book = XlsxReader.Read(package.ToBytes(), Hu);
        var ed = new Editor(book);
        ed.RenameTable(book.Tables[0], "Ügyfelek");
        ed.SetColumnRule(book.Tables[1], 0, true, true);
        ed.SetLinkProtection(book.Relations.Links[0].Link, false);
        var now = OwnPart.Find(OoxmlPackage.Read(XlsxWriter.Write(book)), TableRelations.Element)!.Value.Root;
        Assert.Equal("7", (string?)now.Attribute("version"));
        Assert.Equal(("never", "0", "x", "Ügyfelek"), ((string?)now.Elements().First().Attribute("follows"), (string?)now.Elements().First().Attribute("protects"), (string?)now.Elements().First().Elements().First().Attribute("also"), (string?)now.Elements().First().Elements().ElementAt(1).Attribute("table")));
        Assert.Contains(now.Elements().First().Elements(), e => e.Name.LocalName == "join");
        Assert.Contains(now.Elements(), e => (string?)e.Attribute("pattern") == "V-??" && (string?)e.Attribute("unique") == "1");
        Assert.Contains(now.Elements(), e => e.Name.LocalName == "query");
    }

    [Theory]
    [InlineData("<links xmlns='urn:matrix-spreadsheet:links:1'>")]
    [InlineData("<links xmlns='urn:matrix-spreadsheet:links:2'><rule table='Vevők' column='Kód' unique='1'/></links>")]
    [InlineData("<links xmlns='urn:matrix-spreadsheet:links:1'><link/><link><from/><to/></link><link><from table='Bizonylatok' column='Vevő'/><to table='Bizonylatok' column='Vevő'/></link><link><from table='Nincs' column='Vevő'/><to table='Vevők' column='Kód'/></link><link><from table='Bizonylatok' tableId='-3' column='Nincs' columnId='999999999999'/><to table='Vevők' column='Kód'/></link><rule table='' column=''/><rule table='Vevők' column='Nincs' unique='1'/><rule table='Vevők' column='Kód' unique='talán'/><query/></links>")]
    public void ADamagedDescriptionDoesNoHarm(string xml)
    {
        var s = new Shop();
        var package = OoxmlPackage.Read(XlsxWriter.Write(s.Book));
        package.Set(OwnPart.Find(package, TableRelations.Element)!.Value.Part, System.Text.Encoding.UTF8.GetBytes(xml));
        var book = XlsxReader.Read(package.ToBytes(), Hu);
        Assert.Empty(book.Relations.Links);
        Assert.Empty(book.Relations.Rules);
        var ed = new Editor(book);
        ed.DeleteTableRows(book.Tables[0], 1, 1);
        ed.SetLink(book.Tables[1], 1, book.Tables[0], 0);
        Assert.Single(book.Relations.Links);
        XlsxWriter.Write(book);
    }

    [Fact]
    public void ItIsFoundAfterAnotherProgramHasRenamedTheTable()
    {
        var s = new Shop();
        var package = OoxmlPackage.Read(XlsxWriter.Write(s.Book));
        foreach (var part in package.PartNames.Where(p => p.StartsWith("xl/tables/", StringComparison.Ordinal)).ToList())
        {
            var xml = package.Xml(part)!;
            if ((string?)xml.Attribute("name") == "Vevők")
            {
                xml.SetAttributeValue("name", "Partnerek");
                xml.SetAttributeValue("displayName", "Partnerek");
                package.Set(part, xml);
            }
        }
        var book = XlsxReader.Read(package.ToBytes(), Hu);
        Assert.Equal("Partnerek", Assert.Single(book.Relations.Links).Parent.Name);
    }

    // ---- Making a link ----

    [Fact]
    public void WhatCannotBeLinkedIsNot()
    {
        var s = new Shop(linked: false);
        s.Refused("refused.linkSelf", () => s.Ed.SetLink(s.Child, 1, s.Child, 1));
        // A town is not one customer.
        Assert.Equal(["Város", "Pécs"], s.Refused("refused.linkTwice", () => s.Ed.SetLink(s.Child, 1, s.Parent, 2)));
        s.Ed.SetLink(s.Child, 0, s.Parent, 0);
        s.Refused("refused.linkBack", () => s.Ed.SetLink(s.Parent, 0, s.Child, 0));
        // Another one in its place.
        s.Ed.SetLink(s.Child, 0, s.Parent, 1, protects: false);
        Assert.Equal(("Név", false), (s.Link.ParentColumnName, s.Link.Link.Protects));
        s.Book.History.Undo();
        Assert.Equal("Kód", s.Link.ParentColumnName);
        s.Book.History.Undo();
        Assert.True(s.Book.Relations.IsEmpty);
        Assert.True(s.Invoices.Checks.IsEmpty);
        s.Book.History.Redo();
        Assert.Single(s.Book.Relations.Links);
    }

    [Fact]
    public void OnlyWhatIsThereCanBeTyped()
    {
        var s = new Shop();
        Assert.Throws<CheckFailedException>(() => s.Ed.SetInput(s.Invoices, 2, 1, "V-09"));
        s.Ed.SetInput(s.Invoices, 2, 1, "v-04");
        Assert.Equal("V-04", s.At(s.Invoices, "B3"));
        // A new customer is in the list at once, and a new invoice has the list, too.
        s.Put(s.Customers, "A6", "V-05|Új Ubul");
        s.Put(s.Invoices, "A8", "7|V-05|5");
        Assert.Equal((6, 8), (s.Parent.Area.Rows, s.Child.Area.Rows));
        Assert.Equal("V-01 V-02 V-03 V-04 V-05", s.Offered("B8"));
        Assert.Equal("V-01 V-02 V-03 V-04 V-05", s.Offered("B2"));
        Assert.Empty(s.Book.Relations.Flaws(s.Child));
        s.AssertCounts();
    }

    [Fact]
    public void ATableWithOneRowMayGrow()
    {
        var c = new Calc("hu-HU").Fill("A1", "Kód|Név/K1|Egy").Fill("E1", "Kód|Mi/K1|alma");
        c.Ed.MakeTable(c.S, Calc.Range("A1:B2"), true);
        c.Ed.MakeTable(c.S, Calc.Range("E1:F2"), true);
        c.Ed.SetLink(c.Book.Tables[1], 0, c.Book.Tables[0], 0);
        c.Fill("A3", "K2|Kettő").Fill("E3", "K2|körte");
        Assert.Equal(["K1", "K2"], c.S.Checks.ChoicesAt(1, 4)!.Shown.Select(x => x.Text));
        Assert.Equal(["K1", "K2"], c.S.Checks.ChoicesAt(2, 4)!.Shown.Select(x => x.Text));
        // Whatever is undone takes the list back as well.
        c.Book.History.Undo();
        c.Book.History.Undo();
        c.Book.History.Undo();
        c.Book.History.Undo();
        Assert.Equal(["K1"], c.S.Checks.ChoicesAt(1, 4)!.Shown.Select(x => x.Text));
    }

    [Fact]
    public void AListOfTheUsersOwnStays()
    {
        var s = new Shop();
        s.Ed.SetCheck(s.Invoices, s.Invoices.Checks.At(1, 1), [Calc.Range("B2:B7")], new CheckDraft(CheckKind.List) { Items = ["V-01", "V-02", "V-03"] });
        s.Put(s.Customers, "A6", "V-05|Új Ubul");
        Assert.Equal("V-01 V-02 V-03", s.Offered("B2"));
        s.Ed.RemoveLink(s.Link.Link);
        Assert.Equal("V-01 V-02 V-03", s.Offered("B2"));
    }

    // ---- What is referred to stays ----

    [Fact]
    public void WhatIsReferredToCannotBeDeleted()
    {
        var s = new Shop();
        Assert.Equal(["V-01", "Bizonylatok", 3], s.Refused("refused.linked", () => s.Ed.DeleteTableRows(s.Parent, 1, 1)));
        s.Refused("refused.linked", () => s.Ed.DeleteRows(s.Customers, 1, 1));
        s.Refused("refused.linked", () => s.Ed.Clear(s.Customers, [Calc.Range("A2")], true, false));
        Assert.Equal(["V-01", "Bizonylatok", 2], s.Refused("refused.linkedMany", () => s.Ed.Clear(s.Customers, [Calc.Range("A2:C5")], true, false)));
        s.Refused("refused.linked", () => s.Ed.SetInput(s.Customers, 1, 0, ""));
        s.Refused("refused.linkedMany", () => s.Ed.DeleteCols(s.Customers, 0, 1));
        s.Refused("refused.linkedMany", () => s.Ed.DeleteSheet(s.Customers));
        s.Refused("refused.linkedMany", () => s.Ed.ResizeTable(s.Parent, Calc.Range("A1:C2")));
        // Nobody buys from V-04.
        s.Ed.DeleteTableRows(s.Parent, 4, 4);
        Assert.Equal(4, s.Parent.Area.Rows);
        // Without its invoices a customer can go.
        s.Ed.DeleteTableRows(s.Child, 4, 4);
        s.Ed.DeleteTableRows(s.Parent, 3, 3);
        Assert.Equal("V-01 V-02 V-01 v-01 V-02", s.Refs);
        s.AssertCounts();
        // Undoing is never refused.
        while (s.Book.History.CanUndo)
        {
            s.Book.History.Undo();
            s.AssertCounts();
        }
        while (s.Book.History.CanRedo)
        {
            s.Book.History.Redo();
            s.AssertCounts();
        }
        Assert.Equal(3, s.Parent.Area.Rows);
    }

    [Fact]
    public void ItCanBeAllowed()
    {
        var s = new Shop();
        s.Ed.SetLinkProtection(s.Link.Link, false);
        s.Ed.DeleteTableRows(s.Parent, 1, 1);
        Assert.Equal("note.orphans:3,Bizonylatok", s.Said[^1]);
        Assert.Equal([(1, 1), (3, 1), (5, 1)], s.Book.Relations.Flaws(s.Child).Select(f => (f.Row, f.Column)));
        Assert.All(s.Book.Relations.Flaws(s.Child), f => Assert.Equal(FlawKind.Orphan, f.Kind));
        s.Ed.DeleteSheet(s.Customers);
        Assert.Equal("note.linkGone:Vevők,Bizonylatok", s.Said[^1]);
        Assert.True(s.Book.Relations.All.IsEmpty);
        s.Again(out _);
        s.Book.History.Undo();
        Assert.Equal(3, s.Book.Relations.Flaws(s.Child).Count);
    }

    [Fact]
    public void BothAtOnceMayGo()
    {
        // The same rows of both tables: in the end nothing refers to anything that is not there.
        var c = new Calc("hu-HU").Fill("A1", "Kód|Név/K1|Egy/K2|Kettő").Fill("E1", "Kód|Mi/K1|alma/K2|körte");
        c.Ed.MakeTable(c.S, Calc.Range("A1:B3"), true);
        c.Ed.MakeTable(c.S, Calc.Range("E1:F3"), true);
        c.Ed.SetLink(c.Book.Tables[1], 0, c.Book.Tables[0], 0);
        c.Ed.DeleteRows(c.S, 1, 1);
        Assert.Equal(("K2", "K2"), (c["A2"], c["E2"]));
        c.Ed.AddSheet(1);
        c.Ed.DeleteSheet(c.S);
        Assert.Empty(c.Book.Relations.All.Links);
    }

    [Fact]
    public void ReplacingOnBothSidesIsAllRight()
    {
        var s = new Shop();
        s.Ed.ReplaceAll(s.Customers, new FindOptions("V-") { AllSheets = true }, "Ü-");
        Assert.Equal("Ü-01 Ü-02 Ü-01 Ü-03 Ü-01 Ü-02", s.Refs.ToUpperInvariant());
        Assert.Empty(s.Book.Relations.Flaws(s.Child));
        s.Refused("refused.linkedMany", () => s.Ed.ReplaceAll(s.Customers, new FindOptions("Ü-"), "V-"));
    }

    // ---- Another name for the same ----

    [Fact]
    public void ThoseWhoReferFollow()
    {
        var s = new Shop();
        s.Ed.SetInput(s.Customers, 1, 0, "Z-99");
        Assert.Equal("Z-99 V-02 Z-99 V-03 Z-99 V-02", s.Refs);
        Assert.Equal("note.linkFollowed:3,Bizonylatok", s.Said[^1]);
        s.AssertCounts();
        // One step takes back both.
        s.Book.History.Undo();
        Assert.Equal("V-01 V-02 V-01 V-03 v-01 V-02", s.Refs);
        Assert.Equal("V-01", s.At(s.Customers, "A2"));
        s.Book.History.Redo();
        Assert.Equal("Z-99 V-02 Z-99 V-03 Z-99 V-02", s.Refs);
        // Other letters only: it is the same thing.
        var said = s.Said.Count;
        s.Ed.SetInput(s.Customers, 2, 0, "v-02");
        Assert.Equal(said, s.Said.Count);
        Assert.Empty(s.Book.Relations.Flaws(s.Child));
        // Not into another one's name.
        Assert.Equal(["V-03", "Kód", 4], s.Refused("refused.twice", () => s.Ed.SetInput(s.Customers, 2, 0, "V-03")));
    }

    [Fact]
    public void TheyFollowThroughSeveralTablesAndInTheirOwn()
    {
        var c = new Calc("hu-HU").Fill("A1", "Kód|Főnök/K1|/K2|K1/K3|K1").Fill("E1", "Kód/K1/K3").Fill("H1", "Kód/K3/K1");
        c.Ed.MakeTable(c.S, Calc.Range("A1:B4"), true);
        c.Ed.MakeTable(c.S, Calc.Range("E1:E3"), true);
        c.Ed.MakeTable(c.S, Calc.Range("H1:H3"), true);
        c.Ed.SetLink(c.Book.Tables[2], 0, c.Book.Tables[1], 0);
        c.Ed.SetLink(c.Book.Tables[1], 0, c.Book.Tables[0], 0);
        c.Ed.SetLink(c.Book.Tables[0], 1, c.Book.Tables[0], 0);
        c["A2"] = "Q7";
        Assert.Equal(("Q7", "Q7", "Q7", "Q7"), (c["B3"], c["B4"], c["E2"], c["H3"]));
        c.Book.History.Undo();
        Assert.Equal(("K1", "K1", "K1", "K1"), (c["B3"], c["B4"], c["E2"], c["H3"]));
        Assert.Throws<EditRefusedException>(() => c.Ed.DeleteTableRows(c.Book.Tables[0], 1, 1));
    }

    [Fact]
    public void NumbersAndWhatLooksLikeThem()
    {
        var c = new Calc("hu-HU").Fill("A1", "Szám|Név/101|Egy/102|Kettő/0,3|Három").Fill("E1", "Szám/101/'102/=0,1+0,2");
        c.Ed.MakeTable(c.S, Calc.Range("A1:B4"), true);
        c.Ed.MakeTable(c.S, Calc.Range("E1:E4"), true);
        c.Ed.SetLink(c.Book.Tables[1], 0, c.Book.Tables[0], 0);
        Assert.Empty(c.Book.Relations.Flaws(c.Book.Tables[1]));
        c["A3"] = "202";
        Assert.Equal("202", c["E3"]);
        // What a formula gives cannot follow.
        Assert.Equal("refused.linked", Assert.Throws<EditRefusedException>(() => c["A4"] = "7").Key);
    }

    [Fact]
    public void KeysThatAreWorkedOut()
    {
        var c = new Calc("hu-HU").Fill("A1", "Szám|Kód/1|=\"K\"&A2/2|=\"K\"&A3").Fill("E1", "Kód/K1");
        c.Ed.MakeTable(c.S, Calc.Range("A1:B3"), true);
        c.Ed.MakeTable(c.S, Calc.Range("E1:E2"), true);
        c.Ed.SetLink(c.Book.Tables[1], 0, c.Book.Tables[0], 1);
        c["A3"] = "5";
        Assert.Equal("refused.linked", Assert.Throws<EditRefusedException>(() => c["A2"] = "9").Key);
        Assert.Equal("K1", c["B2"]);
        Assert.Equal("refused.twice", Assert.Throws<EditRefusedException>(() => c["A3"] = "1").Key);
        c.Ed.SetInput(c.S, 1, 4, "K5");
        c["A2"] = "9";
        Assert.Equal("K9", c["B2"]);
    }

    // ---- The rules of the columns ----

    [Fact]
    public void NothingTwice()
    {
        var s = new Shop();
        s.Ed.SetColumnRule(s.Child, 0, false, true);
        Assert.Equal(["2", "Szám", 3], s.Refused("refused.twice", () => s.Ed.SetInput(s.Invoices, 5, 0, "2")));
        s.Refused("refused.twice", () => s.Ed.SetInput(s.Invoices, 7, 0, "2"));
        s.Refused("refused.twice", () => s.Ed.Fill(s.Invoices, Calc.Range("A2"), Calc.Range("A2:A4"), true));
        // Sorting only moves things about.
        s.Ed.Sort(s.Invoices, Calc.Range("A1:D7"), [new SortKey(0, true)], true);
        Assert.Equal("6", s.At(s.Invoices, "A2"));
        // What is there twice already is shown, and does not stand in the way of other things.
        s.Ed.SetColumnRule(s.Child, 0, false, false);
        s.Ed.SetInput(s.Invoices, 1, 0, "5");
        s.Ed.SetColumnRule(s.Child, 0, false, true);
        Assert.Equal([FlawKind.Twice, FlawKind.Twice], s.Book.Relations.Flaws(s.Child).Select(f => f.Kind));
        s.Ed.SetInput(s.Invoices, 1, 2, "77");
        s.Ed.SetInput(s.Invoices, 1, 0, "6");
        Assert.Empty(s.Book.Relations.Flaws(s.Child));
        s.AssertCounts();
    }

    [Fact]
    public void WhatHasToBeFilledIn()
    {
        var s = new Shop();
        s.Ed.SetColumnRule(s.Child, 3, true, false);
        Assert.Equal([(3, 3)], s.Book.Relations.Flaws(s.Child).Select(f => (f.Row, f.Column)));
        Assert.Equal(["Fizetve"], s.Refused("refused.required", () => s.Ed.Clear(s.Invoices, [Calc.Range("D2")], true, false)));
        s.Refused("refused.required", () => s.Ed.SetInput(s.Invoices, 1, 3, ""));
        // The whole row may be emptied, or go; and sorting takes the gap along.
        s.Ed.Sort(s.Invoices, Calc.Range("A1:D7"), [new SortKey(2, true)], true);
        s.Ed.Clear(s.Invoices, [Calc.Range("A2:D2")], true, false);
        s.Ed.DeleteTableRows(s.Child, 1, 1);
        s.Ed.SetInput(s.Invoices, s.Child.Area.Row2 + 1, 0, "8");
        Assert.Equal(FlawKind.Missing, s.Book.Relations.FlawAt(s.Child, s.Child.DataArea.Row2, 3));
        Assert.Equal(FlawKind.None, s.Book.Relations.FlawAt(s.Child, 0, 3));
    }

    // ---- Cutting and pasting ----

    [Fact]
    public void CuttingTakesTheKeysAlong()
    {
        var s = new Shop();
        // The code of a customer alone.
        s.Refused("refused.linked", () => s.Ed.Paste(new Clip(s.Customers, Calc.Range("A2"), true), s.Customers, Calc.Range("H20")));
        // Nor all of them at once, and nothing else on top of them.
        s.Refused("refused.linkedMany", () => s.Ed.Paste(new Clip(s.Customers, Calc.Range("A2:C5"), true), s.Customers, Calc.Range("H20")));
        s.Refused("refused.linkedMany", () => s.Ed.Paste(new Clip(s.Customers, Calc.Range("B2:B4"), true), s.Customers, Calc.Range("A2")));
        // The bills may go anywhere; what is not in the table refers to nothing.
        s.Ed.Paste(new Clip(s.Invoices, Calc.Range("B2"), true), s.Invoices, Calc.Range("B12"));
        s.Ed.Paste(new Clip(s.Invoices, Calc.Range("B12"), true), s.Invoices, Calc.Range("B3"));
        Assert.Equal(" V-01 V-01 V-03 v-01 V-02", s.Refs);
        s.Book.History.Undo();
        s.Book.History.Undo();
        s.AssertCounts();
        // A whole table pushed to another place: everything goes along.
        s.Ed.InsertCells(s.Customers, Calc.Range("A1:C9"), true);
        s.Ed.InsertCells(s.Customers, Calc.Range("A10:E14"), false);
        Assert.Equal("F10:H14", A1.Range(s.Parent.Area));
        Assert.Equal("Vevők", s.Link.Parent.Name);
        Assert.Equal("V-01 V-02 V-03 V-04", s.Offered("B2"));
        s.Refused("refused.linked", () => s.Ed.DeleteTableRows(s.Parent, 10, 10));
        s.Ed.SetInput(s.Customers, 10, 5, "W");
        Assert.StartsWith("W V-02 W", s.Refs, StringComparison.Ordinal);
        // Pasted over the keys.
        s.Refused("refused.linkedMany", () => s.Ed.Paste(s.Ed.Copy(s.Invoices, Calc.Range("C2:C4")), s.Customers, Calc.Range("F11")));
        s.AssertCounts();
        s.Again(out _);
        while (s.Book.History.CanUndo)
        {
            s.Book.History.Undo();
        }
    }

    [Fact]
    public void WhatIsPastedIsOnlyShown()
    {
        var s = new Shop();
        s.Ed.SetInput(s.Invoices, 20, 0, "X-9");
        s.Ed.Paste(s.Ed.Copy(s.Invoices, Calc.Range("A21")), s.Invoices, Calc.Range("B4"));
        Assert.Equal([(3, 1)], s.Book.Relations.Flaws(s.Child).Select(f => (f.Row, f.Column)));
        s.Book.History.Undo();
        Assert.Empty(s.Book.Relations.Flaws(s.Child));
    }

    // ---- Along with the tables ----

    [Fact]
    public void TheLinkFollowsItsTables()
    {
        var s = new Shop();
        s.Ed.SetColumnRule(s.Child, 2, true, false);
        s.Ed.RenameTable(s.Parent, "Ügyfelek");
        s.Ed.SetInput(s.Customers, 0, 0, "Azonosító");
        s.Ed.SetInput(s.Invoices, 0, 1, "Ki");
        s.Ed.InsertCols(s.Invoices, 1, 1);
        s.Ed.InsertRows(s.Customers, 0, 3);
        s.Ed.RenameSheet(s.Customers, "Akik vesznek");
        Assert.Equal(("Ügyfelek", "Azonosító", "Ki", 2), (s.Link.Parent.Name, s.Link.ParentColumnName, s.Link.ChildColumnName, s.Link.ChildColumn));
        Assert.Equal("Összeg", Assert.Single(s.Book.Relations.Rules).Rule.Column.Column);
        Assert.Equal("V-01 V-02 V-03 V-04", s.Offered("C2"));
        var book = s.Again(out _);
        Assert.Equal("Azonosító", Assert.Single(book.Relations.Links).ParentColumnName);
        // The column that refers may go: nothing refers any more.
        s.Ed.DeleteCols(s.Invoices, 2, 1);
        Assert.Empty(s.Book.Relations.All.Links);
        Assert.Single(s.Book.Relations.All.Rules);
        s.Book.History.Undo();
        Assert.Equal("Ki", s.Link.ChildColumnName);
        s.Ed.DeleteSheet(s.Invoices);
        Assert.True(s.Book.Relations.All.IsEmpty);
        Assert.Null(OwnPart.Find(OoxmlPackage.Read(XlsxWriter.Write(s.Book)), TableRelations.Element));
    }

    [Fact]
    public void ATableMadePlainHasNoLinks()
    {
        var s = new Shop();
        s.Ed.SetColumnRule(s.Child, 2, true, false);
        s.Ed.MakePlain(s.Parent, true);
        Assert.Equal("note.linkGone:Vevők,Bizonylatok", s.Said[^1]);
        Assert.Empty(s.Book.Relations.All.Links);
        Assert.Single(s.Book.Relations.All.Rules);
        Assert.True(s.Invoices.Checks.IsEmpty);
        s.Book.History.Undo();
        Assert.Equal("V-01 V-02 V-03 V-04", s.Offered("B2"));
        s.Ed.MakePlain(s.Child, true);
        Assert.True(s.Book.Relations.All.IsEmpty);
    }

    [Fact]
    public void ACopyRefersToTheSame()
    {
        var s = new Shop();
        s.Ed.SetColumnRule(s.Child, 0, false, true);
        var copy = s.Ed.DuplicateSheet(s.Invoices).Copy;
        Assert.Equal(2, s.Book.Relations.Links.Count);
        Assert.All(s.Book.Relations.Links, l => Assert.Equal("Vevők", l.Parent.Name));
        Assert.Equal(2, s.Book.Relations.Rules.Count);
        s.Ed.SetInput(s.Customers, 1, 0, "Q");
        Assert.Equal(("Q", "Q"), (s.At(copy, "B2"), s.At(s.Invoices, "B2")));
        // A copy of the customers has nothing to do with the invoices.
        s.Ed.DuplicateSheet(s.Customers);
        Assert.Equal(2, s.Book.Relations.Links.Count);
        s.Again(out _);
    }

    [Fact]
    public void CopiesOfBothBelongTogether()
    {
        var c = new Calc("hu-HU").Fill("A1", "Kód|Név/K1|Egy/K2|Kettő").Fill("E1", "Kód|Mi/K1|alma/K2|körte");
        c.Ed.MakeTable(c.S, Calc.Range("A1:B3"), true);
        c.Ed.MakeTable(c.S, Calc.Range("E1:F3"), true);
        c.Ed.SetLink(c.Book.Tables[1], 0, c.Book.Tables[0], 0);
        var copy = c.Ed.DuplicateSheet(c.S).Copy;
        Assert.All(c.Book.Relations.Links, l => Assert.Equal(l.Child.Sheet, l.Parent.Sheet));
        c.Ed.SetInput(copy, 1, 0, "Q");
        Assert.Equal(("Q", "K1"), (Calc.Text(copy.ValueAt(1, 4)), c["E2"]));
    }

    // ---- Several edits in one ----

    [Fact]
    public void AMacroIsStoppedAsWell()
    {
        var s = new Shop();
        s.Refused("refused.linked", () => s.Book.History.Run("x", () =>
        {
            s.Ed.SetInput(s.Customers, 1, 1, "Más Név");
            s.Ed.DeleteTableRows(s.Parent, 1, 1);
        }));
        Assert.Equal("Minta Mária", s.At(s.Customers, "B2"));
    }

    [Fact]
    public void ManyEditsKeepTheCountsRight()
    {
        var s = new Shop();
        s.Ed.SetColumnRule(s.Child, 0, true, true);
        var random = new Random(16);
        for (var i = 0; i < 400; i++)
        {
            try
            {
                switch (random.Next(9))
                {
                    case 0: s.Ed.SetInput(s.Customers, random.Next(1, 9), 0, "V-0" + random.Next(1, 9), true); break;
                    case 1: s.Ed.SetInput(s.Invoices, random.Next(1, 12), 1, "V-0" + random.Next(1, 9), true); break;
                    case 2: s.Ed.SetInput(s.Invoices, random.Next(1, 12), 0, random.Next(1, 30).ToString(Hu)); break;
                    case 3: s.Ed.DeleteTableRows(s.Child, 1 + random.Next(s.Child.DataArea.Rows), s.Child.DataArea.Row2); break;
                    case 4: s.Ed.InsertTableRows(s.Parent, 1 + random.Next(s.Parent.DataArea.Rows), 2); break;
                    case 5: s.Ed.DeleteTableRows(s.Parent, 1, 1); break;
                    case 6: s.Ed.Clear(s.Customers, [Calc.Range("A2:C3")], true, false); break;
                    case 7: s.Book.History.Undo(); break;
                    default: s.Ed.Sort(s.Invoices, s.Child.Area, [new SortKey(random.Next(3), random.Next(2) == 0)], true); break;
                }
            }
            catch (EditRefusedException)
            {
            }
            s.AssertCounts();
            Assert.DoesNotContain(s.Book.Relations.Flaws(s.Parent), f => f.Kind == FlawKind.Twice);
            Assert.DoesNotContain(s.Book.Relations.Flaws(s.Child), f => f.Kind == FlawKind.Twice);
        }
    }

    [Fact]
    public void RecordingsAndMacrosOfExcelAreStoppedToo()
    {
        var s = new Shop();
        var c = s.C;
        var recording = MacroTests.Record(c, () =>
        {
            c["B2"] = "Más Név";
            c.Ed.DeleteTableRows(s.Parent, 4, 4);
        });
        s.Book.History.Undo();
        s.Book.History.Undo();
        s.Ed.SetInput(s.Invoices, 1, 1, "V-04");
        var before = Calc.State(s.Book);
        var stopped = Assert.Throws<PlayStoppedException>(() => MacroTests.Play(c, recording));
        Assert.Equal("refused.linked", Assert.IsType<EditRefusedException>(stopped.InnerException).Key);
        Assert.Equal(before, Calc.State(s.Book));
        s.Book.History.Undo();
        MacroTests.Play(c, recording);
        Assert.Equal(("Más Név", 4), (c["B2"], s.Parent.Area.Rows));
        s.AssertCounts();

        Assert.Equal("macro.stop.refused", VbaTry.Fails(c, "Range(\"B3\").Value = \"x\"\nRows(2).Delete").Key);
        VbaTry.Do(c, "Range(\"A2\").Value = \"W-1\"");
        Assert.StartsWith("W-1 V-02 W-1", s.Refs, StringComparison.Ordinal);
        s.AssertCounts();
        // Making a link is not something a recording can do again: it says so.
        Assert.IsType<SkippedStep>(Assert.Single(MacroTests.Record(c, () => s.Ed.RemoveLink(s.Link.Link)).Steps));
    }

    // ---- On a form ----

    private static TableRecords Records(Shop s, TableInfo t) => new(s.Ed, t, e => ("", e is EditRefusedException r ? r.Key : e.GetType().Name));

    [Fact]
    public void AFormLeadsToTheOtherTable()
    {
        var s = new Shop();
        var bills = Records(s, s.Child);
        var linked = bills.Linked(2, 1)!;
        Assert.Equal(("Vevők", 0, 0), (linked.Source.Name, linked.Record, linked.Key));
        Assert.Null(bills.Linked(2, 0));
        Assert.Equal(("Minta Mária", "", ""), (RecordSession.MeaningOf(bills, 1, " v-01 "), RecordSession.MeaningOf(bills, 1, "V-09"), RecordSession.MeaningOf(bills, 0, "1")));
        Assert.Equal((0, -1, -1), (bills.Meets(1, "V-01"), bills.Meets(1, ""), bills.Meets(2, "V-01")));
        Assert.Equal(-1, bills.Linked(bills.Count, 1)!.Record);
        // And back: the very same records, so that a form that is open already can be found again.
        var related = Assert.Single(linked.Source.Related(0));
        Assert.Same(bills, related.Source);
        Assert.Equal(("0 2 4", 1, "V-01"), (string.Join(' ', related.Records), related.Field, related.Key));
        Assert.Empty(bills.Related(0));
        Assert.Empty(Assert.Single(linked.Source.Related(3)).Records);
        // The code is what others refer to; the record is called by its name, wherever that stands.
        Assert.Equal("Minta Mária", RecordSession.TitleOf(linked.Source, 0));
        Assert.True(linked.Source.Fields[0].IsKey);
        Assert.Equal(["V-01", "V-02", "V-03", "V-04"], bills.Choices(0, 1));
        // What happens on one is known on the other.
        Assert.Null(linked.Source.Write(0, 0, "Z", false));
        Assert.Equal("Z", bills.Read(0, 1).Shown);
        Assert.Equal("refused.linked", linked.Source.Delete(0)!.Text);
        s.Ed.RemoveLink(s.Link.Link);
        Assert.Null(bills.Linked(2, 1));
        Assert.Empty(linked.Source.Related(0));
        Assert.False(linked.Source.Fields[0].IsKey);
    }

    [Fact]
    public void ANewRecordBelongsToTheOther()
    {
        var s = new Shop();
        var bills = Records(s, s.Child);
        var session = new RecordSession(bills);
        var position = s.Book.History.Position;
        session.New(1, "V-04");
        Assert.True(session.IsNew);
        Assert.Equal(["", "V-04", "", ""], session.Entries.Select(e => e.Value.Shown));
        Assert.Null(session.Open);
        // Nothing has been written; and going away leaves nothing behind.
        session.Go(0);
        session.New();
        Assert.Equal("", session.Entries[1].Value.Shown);
        Assert.Equal(position, s.Book.History.Position);

        session.New(1, "V-04");
        session.Entries[2].Text = "77";
        Assert.Null(session.Take(session.Entries[2]));
        Assert.Equal(("V-04", 7), (session.Entries[1].Value.Shown, bills.Count));
        Assert.Equal("V-04", s.At(s.Invoices, "B8"));
        // One step takes back both.
        session.Step(false);
        Assert.Equal(6, bills.Count);
        // Something else instead.
        session.New(1, "V-04");
        session.Entries[1].Text = "V-02";
        session.Take(session.Entries[1]);
        session.Entries[0].Text = "9";
        session.Take(session.Entries[0]);
        Assert.Equal(("9", "V-02"), (s.At(s.Invoices, "A8"), s.At(s.Invoices, "B8")));
        // Or nothing.
        session.New(1, "V-04");
        session.Entries[1].Text = "";
        Assert.Null(session.Take(session.Entries[1]));
        session.Entries[0].Text = "10";
        session.Take(session.Entries[0]);
        Assert.Equal(("10", ""), (s.At(s.Invoices, "A9"), s.At(s.Invoices, "B9")));
    }

    [Fact]
    public void AWrongCodeDoesNotCutANewRecordOff()
    {
        var s = new Shop();
        var session = new RecordSession(Records(s, s.Child));
        session.New(1, "V-04");
        session.Entries[1].Text = "V-77";
        Assert.NotNull(session.Take(session.Entries[1]));
        // "Leave it as it was": it still belongs to the one it was begun for.
        session.Entries[1].Forget();
        session.Refresh(force: true);
        Assert.Equal("V-04", session.Entries[1].Value.Shown);
        session.Entries[2].Text = "77";
        Assert.Null(session.Take(session.Entries[2]));
        Assert.Equal("V-04", s.At(s.Invoices, "B8"));
    }

    [Fact]
    public void AFormTakesBackOnlyWhatIsDoneOnIt()
    {
        var s = new Shop();
        var bill = new RecordSession(Records(s, s.Child));
        bill.Entries[2].Text = "1111";
        Assert.Null(bill.Take(bill.Entries[2]));
        Assert.True(bill.CanStep(false));
        // From there to the customer: nothing has been done here yet.
        bill.Rest();
        var customer = new RecordSession(bill.Source.Linked(0, 1)!.Source, 0);
        Assert.False(customer.CanStep(false));
        Assert.False(customer.Step(false));
        Assert.Equal("1111", s.At(s.Invoices, "C2"));
        // Only looked at, and back: what was done before can still be taken back.
        bill.Resume();
        Assert.True(bill.CanStep(false));
        bill.Rest();
        customer.Entries[2].Text = "Eger";
        Assert.Null(customer.Take(customer.Entries[2]));
        Assert.True(customer.CanStep(false));
        // The customer is not to be seen here, so it is not changed from here.
        bill.Resume();
        Assert.False(bill.CanStep(false));
        bill.Entries[2].Text = "2222";
        Assert.Null(bill.Take(bill.Entries[2]));
        Assert.True(bill.Step(false));
        Assert.False(bill.CanStep(false));
        Assert.True(bill.CanStep(true));
        Assert.Equal(("1111", "Eger"), (s.At(s.Invoices, "C2"), s.At(s.Customers, "C2")));
    }

    [Fact]
    public void ANewRecordHasToBeWhole()
    {
        var s = new Shop();
        s.Ed.SetColumnRule(s.Child, 3, true, false);
        var bills = Records(s, s.Child);
        var session = new RecordSession(bills, 2);
        Assert.True(session.Entries[3].Field.IsRequired);
        // An old gap is shown, but holds nobody up.
        Assert.Equal((FlawKind.Missing, null), (bills.Flaw(2, 3), session.Missing));
        session.New();
        Assert.Null(session.Missing);
        session.Entries[0].Text = "7";
        session.Take(session.Entries[0]);
        Assert.Same(session.Entries[3], session.Missing);
        session.Entries[3].Text = "igen";
        session.Take(session.Entries[3]);
        Assert.Null(session.Missing);
        session.New();
        session.Entries[0].Text = "8";
        session.Take(session.Entries[0]);
        Assert.Null(session.Delete());
        Assert.Null(session.Missing);
    }

    // ---- What would suit ----

    [Fact]
    public void ALinkIsSuggested()
    {
        var s = new Shop(linked: false);
        Assert.Equal(new LinkAdvice(1, s.Parent, 0), LinkAdvice.Best(s.Child));
        Assert.Null(LinkAdvice.Best(s.Child, 2));
        Assert.Null(LinkAdvice.Best(s.Parent));
        Assert.Equal(new LinkReport(6, 6, [], null), LinkReport.Of(s.Ed, s.Child, 1, s.Parent, 0) with { Lost = [] });
        Assert.Equal("Pécs", LinkReport.Of(s.Ed, s.Child, 1, s.Parent, 2).Repeated);
        s.Ed.SetInput(s.Invoices, 2, 1, "V-09");
        s.Ed.SetInput(s.Invoices, 3, 1, "");
        var report = LinkReport.Of(s.Ed, s.Child, 1, s.Parent, 0);
        Assert.Equal((5, 4, "V-09"), (report.Filled, report.Found, string.Join(',', report.Lost)));
        Assert.Equal(1, LinkAdvice.Best(s.Child)?.Column);
        s.Ed.SetLink(s.Child, 1, s.Parent, 0);
        Assert.Null(LinkAdvice.Best(s.Child));
    }

    [Fact]
    public void RunningNumbersAreNoLink()
    {
        var c = new Calc("hu-HU").Fill("A1", "Sorszám|Mi/1|alma/2|körte/3|dió").Fill("E1", "Darab|Hol/1|itt/2|ott/3|amott").Fill("H1", "Dió|Mennyi/3|7/1|8");
        c.Ed.MakeTable(c.S, Calc.Range("A1:B4"), true);
        c.Ed.MakeTable(c.S, Calc.Range("E1:F4"), true);
        Assert.Null(LinkAdvice.Best(c.Book.Tables[1]));
        // With a name that says so they are.
        c.Ed.RenameTable(c.Book.Tables[0], "Darabok");
        Assert.Equal(0, LinkAdvice.Best(c.Book.Tables[1])?.Column);
    }

    [Fact]
    public void KeysAreFoundByNameAndNumber()
    {
        Assert.True(Key("vevők", "KÓD").Is(new ColumnKey("Vevők", 4, "Kód", 1)));
        var all = TableRelations.None.With(new TableLink(Key("a", "x"), Key("b", "y"))).With(new TableLink(Key("A", "X"), Key("c", "z"))).With(new ColumnRule(Key("a", "x")) { IsUnique = true });
        Assert.Equal("c", Assert.Single(all.Links).To.Table);
        Assert.Equal(all, TableRelations.FromXml(all.ToXml()));
        Assert.Equal(TableRelations.None, all with { Links = [], Rules = [] });
    }
}
