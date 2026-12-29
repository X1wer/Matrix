// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO;
using System.Windows.Controls;
using Matrix.Common.Settings;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Model;
using Matrix.Sheets.Pivots;
using Matrix.Sheets.UI;
using Matrix.Sheets.UI.Panels;

namespace Matrix.App;

/// <summary>What the user adds to a pivot table: items put together by hand, calculations, totals of other kinds; and tables of Excel that could only be refreshed before, arranged anew.</summary>
internal sealed partial class UiTest
{
    private async Task PivotParts()
    {
        // One of them alone: MATRIX_UI_ONLY=3.
        var only = Environment.GetEnvironmentVariable("MATRIX_UI_ONLY");
        var all = new Func<Task>[] { PuttingTogether, GroupsFromTheSheet, OwnCalculations, OwnTotals, UncommonOnes, PivotPartsLooks };
        for (var i = 0; i < all.Length; i++)
        {
            if (string.IsNullOrEmpty(only) || only.Contains((char)('1' + i)))
            {
                await all[i]();
            }
        }
    }

    private PivotGroupsPanel GroupsPanel => (PivotGroupsPanel)Book.Panel!;

    private PivotFieldPanel FieldPanel => (PivotFieldPanel)Book.Panel!;

    /// <summary>A pivot table by category on a sheet of its own, and its panel.</summary>
    private async Task CostsByCategory()
    {
        await NewBook();
        Fill("A1", Costs);
        Go("B4");
        Book.PivotCommand.Execute(null);
        await Settle();
        PivotPanel.MakeCommand.Execute(null);
        await Told();
    }

    private static string Ticked(IEnumerable<ColumnTick> ticks) => string.Join('|', ticks.Where(t => t.IsOn).Select(t => t.Text));

    private async Task PuttingTogether()
    {
        await CostsByCategory();
        PressPanel("Elemek csoportosítása…");
        await Settle();
        Check(Book.Panel is PivotGroupsPanel, "the panel for groups opens");
        Same("Autó|Étel|Lakás", string.Join('|', GroupsPanel.Items.Select(i => i.Text)), "it lists the items of the column");
        Same("", Ticked(GroupsPanel.Items), "none of them is ticked");
        Same("1. csoport", GroupsPanel.Name, "a name is there already");
        Check(!GroupsPanel.SaveCommand.CanExecute(null), "without an item there is nothing to make");
        await Shot("groups-new", WholePanel);
        Usable("the panel for groups");
        foreach (var i in GroupsPanel.Items.Where(i => i.Text is "Autó" or "Lakás"))
        {
            i.IsOn = true;
        }
        Same("Bejelölve: 2", GroupsPanel.Chosen, "it is counted");
        GroupsPanel.Name = "Nagy kiadás";
        await Settle();
        PressPanel("Csoport készítése");
        await Told();
        Same("Kategória csoportjai|Kategória|Összeg / Összeg/Étel|Étel|10 000/Étel összesen||10 000/Nagy kiadás|Autó|15 000/|Lakás|15 000/Nagy kiadás összesen||30 000/Végösszeg||40 000", Seen("A3:C9"), "the table shows the group and what is in it");
        Check(Shell.Toast?.Contains("Nagy kiadás", StringComparison.Ordinal) == true, "it is said: " + Shell.Toast);
        Same("Autó – most itt van: Nagy kiadás|Étel|Lakás – most itt van: Nagy kiadás", string.Join('|', GroupsPanel.Items.Select(i => i.Text)), "the items say where they are now");
        Same("1. csoport", GroupsPanel.Name, "a name nobody has is there for the next one");
        await Shot("groups-made");

        // A name that is taken: told in the panel, and nothing happens.
        GroupsPanel.Items.First(i => i.Text == "Étel").IsOn = true;
        GroupsPanel.Name = "  ";
        Check(!GroupsPanel.SaveCommand.CanExecute(null), "a group needs a name");
        GroupsPanel.Items.First(i => i.Text == "Étel").IsOn = false;
        GroupsPanel.Items.First(i => i.Text.StartsWith("Autó", StringComparison.Ordinal)).IsOn = true;
        GroupsPanel.Name = "Étel";
        await Settle();
        PressPanel("Csoport készítése");
        await Settle();
        Check(GroupsPanel.Problem?.Contains("Étel", StringComparison.Ordinal) == true && Shown("A6") == "Nagy kiadás", "a name that is taken: " + GroupsPanel.Problem);
        await Shot("groups-taken", WholePanel);

        // The group that is there: another name, and one item less.
        Pick(GroupsPanel.Groups, "Nagy kiadás: Autó, Lakás", o => GroupsPanel.Group = o);
        await Settle();
        Same("Autó|Lakás", Ticked(GroupsPanel.Items), "what is in it is ticked");
        Same("Nagy kiadás", GroupsPanel.Name, "and its name is there");
        Check(GroupsPanel.Problem is null, "the old word is gone");
        GroupsPanel.Items.First(i => i.Text == "Lakás").IsOn = false;
        GroupsPanel.Name = "Jármű";
        await Settle();
        PressPanel("Csoport mentése");
        await Settle();
        Check(GroupsPanel.Problem?.Contains("legalább két elem", StringComparison.Ordinal) == true && Shown("A6") == "Nagy kiadás", "one alone is no group: " + GroupsPanel.Problem);
        GroupsPanel.Items.First(i => i.Text == "Étel").IsOn = true;
        await Settle();
        PressPanel("Csoport mentése");
        await Told();
        Same("Jármű|Autó|15 000/|Étel|10 000/Jármű összesen||25 000/Lakás|Lakás|15 000/Lakás összesen||15 000", Seen("A4:C8"), "name and items at once");
        Shell.UndoCommand.Execute(null);
        await Told();
        Same("Nagy kiadás|Autó|15 000/|Lakás|15 000", Seen("A6:C7"), "one step back");
        Same("Nagy kiadás: Autó, Lakás", GroupsPanel.Groups[1].Text, "the panel knows of it");

        // What is ticked and typed stays while something else changes; and a name that is there is not taken for another group.
        GroupsPanel.Items.First(i => i.Text == "Étel").IsOn = true;
        GroupsPanel.Name = "nagy KIADÁS";
        var list = Book.Book.Sheets[0];
        Book.Do(() => Book.Editor.SetInput(list, 1, 3, "4000"));
        await Told();
        Same("Étel|nagy KIADÁS", Ticked(GroupsPanel.Items) + "|" + GroupsPanel.Name, "what is ticked and typed is still there");
        await Settle();
        PressPanel("Csoport készítése");
        await Settle();
        Check(GroupsPanel.Problem?.Contains("Nagy kiadás", StringComparison.Ordinal) == true && Seen("A4:B4") == "Étel|Étel", "nothing goes into another group unasked: " + GroupsPanel.Problem);

        // Taken apart, and all of it gone.
        Pick(GroupsPanel.Groups, "Nagy kiadás: Autó, Lakás", o => GroupsPanel.Group = o);
        await Settle();
        PressPanel("Ez a csoport szűnjön meg");
        await Told();
        Same("Kategória|Összeg / Összeg/Autó|15 000/Étel|10 000/Lakás|15 000/Végösszeg|40 000", Seen("A3:C7"), "with the last group its column goes");
        Check(!GroupsPanel.HasGroups && Seen("A8:C9") == "/", "nothing is left of it");
        PressPanel("Vissza a kimutatáshoz");
        await Settle();
        Check(Book.Panel is PivotPanel { IsTable: true, CanArrange: true }, "back to the panel of the table");
        Same("", string.Join('|', PivotPanel.Hands.Select(h => h.Text)), "without groups");
        var steps = Book.Book.History.Position;
        Shell.UndoCommand.Execute(null);
        await Told();
        Same("Kategória csoportjai|Kategória", string.Join('|', PivotPanel.Rows.Select(r => r.Column?.Text)), "undone, they are lines of the panel like any other");
        // Only the groups: a line less.
        PressPanel("Elvétel: Kategória");
        await Told();
        Same("Kategória csoportjai|Összeg / Összeg/Étel|10 000/Nagy kiadás|30 000/Végösszeg|40 000", Seen("A3:C6"), "only the groups");
        // Leaving a group out, as an item of any column.
        Pick(PivotPanel.FilterColumns, "Kategória csoportjai", o => PivotPanel.FilterColumn = o);
        await Settle();
        PivotPanel.Items.First(i => i.Text == "Étel").IsOn = false;
        await Told();
        Same("Nagy kiadás|30 000/Végösszeg|30 000", Seen("A4:B5"), "a group can be left out");
        Check(Book.Book.History.Position > steps - 1, "each of these was a step");
        // Another column in its place, and the groups can still be chosen.
        Pick(PivotPanel.Rows[0].Columns, "Bolt", o => PivotPanel.Rows[0].Column = o);
        await Told();
        Check(PivotPanel.Rows[0].Columns.Any(c => c.Text == "Kategória csoportjai"), "not shown they are not lost");
    }

    private async Task GroupsFromTheSheet()
    {
        await CostsByCategory();
        Book.ClosePanel();
        Go("A4:A5");
        var item = Ribbon.CellMenu(Book).Items.OfType<MenuItem>().First(i => i.Header?.ToString() == "Elemek csoportosítása…");
        item.Command.Execute(null);
        await Settle();
        Same("Autó|Étel", Ticked(GroupsPanel.Items), "what is selected in the table is ticked");
        GroupsPanel.Name = "Gyakori";
        GroupsPanel.DefaultCommand!.Execute(null);
        await Told();
        Same("Gyakori|Autó|15 000/|Étel|10 000/Gyakori összesen||25 000", Seen("A4:C6"), "Enter makes the group");
        // The name of the group is selected: that one is meant.
        Go("A4");
        Book.PivotGroupsCommand.Execute(null);
        await Settle();
        Same("Gyakori", GroupsPanel.Group?.Value, "a group selected in the table is the one to change");
        Same("Autó|Étel", Ticked(GroupsPanel.Items), "with its items");
        Pick(GroupsPanel.Groups, "új csoport", o => GroupsPanel.Group = o);
        Go("B7");
        PressPanel("A táblázatban kijelöltek bejelölése");
        await Settle();
        Same("Lakás", Ticked(GroupsPanel.Items), "ticked from the table while the panel is open");
        Go("C5");
        PressPanel("A táblázatban kijelöltek bejelölése");
        await Settle();
        Check(GroupsPanel.Problem?.Contains("név", StringComparison.Ordinal) == true, "a number is no name: " + GroupsPanel.Problem);

        // By month there is nothing to put together: it is said what to do.
        Book.PivotCommand.Execute(null);
        await Settle();
        Pick(PivotPanel.Rows[0].Columns, "Dátum", o => PivotPanel.Rows[0].Column = o);
        await Told();
        PivotPanel.Rows[1].RemoveCommand.Execute(null);
        await Told();
        PressPanel("Elemek csoportosítása…");
        await Settle();
        Check(GroupsPanel is { HasColumn: false } && GroupsPanel.NoColumn?.Contains("hónapokra", StringComparison.Ordinal) == true, "by month it says why not: " + GroupsPanel.NoColumn);
        await Shot("groups-none", WholePanel);
        // The table gone, the panel goes, too.
        Book.PivotDeleteCommand.CanExecute(null);
        Book.Do(() => Book.Editor.DeletePivot(Sheet.Pivots.All[0]));
        await Told();
        Check(Book.Panel is null, "with the table its panel closes");
    }

    private async Task OwnCalculations()
    {
        await NewBook();
        Fill("A1", ["Bolt", "Darab", "Ár (Ft)"], ["Piac", "2", "10"], ["Kert", "3", "30"], ["Piac", "5", "20"], ["Gáz", "1", "40"]);
        Go("A2");
        Book.PivotCommand.Execute(null);
        await Settle();
        PivotPanel.PutValue(0, new PivotAsk(2));
        Check(!All<Button>(View.SidePanel).Any(b => b.IsVisible && NameOf(b) == "Saját számítás…"), "before it is made there is nothing to calculate with");
        PressPanel("Elkészítem új munkalapra");
        await Told();
        PressPanel("Saját számítás…");
        await Settle();
        Same("Darab|Ár (Ft)", string.Join('|', FieldPanel.Columns), "the columns with numbers are offered");
        Check(!FieldPanel.SaveCommand.CanExecute(null) && FieldPanel is { Wrong: null, Result: null }, "nothing typed, nothing said");
        await Shot("field-new", WholePanel);
        Usable("the panel for calculations");
        FieldPanel.Name = "Darabár";
        PressPanel("Ár (Ft)");
        PressPanel("osztva");
        Check(FieldPanel.Wrong is null, "while it is being put together nobody complains");
        await Until(() => FieldPanel.Wrong is not null, "but after a while it is told");
        Check(FieldPanel.Wrong is not null && !FieldPanel.SaveCommand.CanExecute(null), "half a formula is none yet: " + FieldPanel.Wrong);
        PressPanel("Darab");
        await Settle();
        Same("Ár (Ft) / Darab", FieldPanel.Formula, "put together with buttons");
        Check(FieldPanel.Result?.Contains("9,09", StringComparison.Ordinal) == true && FieldPanel.Wrong is null, "the result for the whole list is seen at once: " + FieldPanel.Result);
        await Shot("field-result", WholePanel);
        await Settle();
        PressPanel("Számítás hozzáadása");
        await Told();
        Same("Bolt|Összeg / Ár (Ft)|Darabár (számított)/Gáz|40|40,00/Kert|30|10,00/Piac|30|4,29/Végösszeg|100|9,09", Seen("A3:C7"), "it is in the table");
        await Shot("field-made");
        // Wrong ones are told while they are typed.
        FieldPanel.Name = "Rossz";
        FieldPanel.Formula = "Ár*2";
        FieldPanel.FieldLeft();
        Check(FieldPanel.Wrong?.Contains("Ár", StringComparison.Ordinal) == true, "a column that is not there: " + FieldPanel.Wrong);
        FieldPanel.Formula = "Darab*1.27";
        FieldPanel.FieldLeft();
        Check(FieldPanel.Wrong?.Contains("1,27", StringComparison.Ordinal) == true, "a point: " + FieldPanel.Wrong);
        FieldPanel.Formula = "MA()";
        FieldPanel.FieldLeft();
        Check(FieldPanel.Wrong?.Contains("MA", StringComparison.Ordinal) == true, "a function that is of no use here: " + FieldPanel.Wrong);
        await Shot("field-wrong", WholePanel);
        FieldPanel.Formula = "Darab*2";
        FieldPanel.Name = "Darab";
        await Settle();
        PressPanel("Számítás hozzáadása");
        await Settle();
        Check(FieldPanel.Problem?.Contains("Darab", StringComparison.Ordinal) == true, "a name that is taken: " + FieldPanel.Problem);

        // The one that is there gets another formula.
        Pick(FieldPanel.Fields, "Darabár", o => FieldPanel.Field = o);
        await Settle();
        Same("Darabár|'Ár (Ft)'/Darab", FieldPanel.Name + "|" + FieldPanel.Formula, "what it is stands in the fields");
        FieldPanel.Name = "Áfával";
        FieldPanel.Formula = "Ár (Ft)*1,27";
        await Settle();
        PressPanel("Számítás mentése");
        await Told();
        Same("Bolt|Összeg / Ár (Ft)|Áfával (számított)/Gáz|40|50,80", Seen("A3:C4"), "name and formula at once");
        // Undone, the form shows what there is; and from another sheet it goes back to its own table.
        Pick(FieldPanel.Fields, "Áfával", o => FieldPanel.Field = o);
        await Settle();
        Shell.UndoCommand.Execute(null);
        await Told();
        Check(FieldPanel.Field?.Value is null && FieldPanel.Fields.Any(f => f.Value == "Darabár"), "the name it had before is there again");
        Shell.RedoCommand.Execute(null);
        await Told();
        Book.Show(Book.Book.Sheets[0]);
        await Told();
        Check(FieldPanel.TableText.Contains("Kimutatás", StringComparison.Ordinal), "it says which table it is about: " + FieldPanel.TableText);
        PressPanel("Vissza a kimutatáshoz");
        await Settle();
        Check(Sheet.Name == "Kimutatás" && PivotPanel.IsTable, "back to the table, whatever sheet was in front");
        Same("Ár (Ft)|Áfával (saját számítás)", string.Join('|', PivotPanel.Values.Select(v => v.Column?.Text)), "it is a result among the others");
        Check(PivotPanel.Values[0].HasFunctions && !PivotPanel.Values[1].HasFunctions, "how it is worked out is its own affair");
        Pick(PivotPanel.Values[1].Shows, "az egésznek hány százaléka", o => PivotPanel.Values[1].Show = o);
        await Told();
        Same("40,0%|30,0%|30,0%|100,0%", Column("C", 4, 7), "shown as a part of the whole");
        PressPanel("Elvétel: Áfával (saját számítás)");
        await Told();
        Same("Bolt|Összeg / Ár (Ft)", Seen("A3:C3"), "taken out of the table");
        Check(PivotPanel.Values[0].Columns.Any(c => c.Text == "Áfával (saját számítás)"), "it can be chosen again");
        PressPanel("Saját számítás…");
        await Settle();
        Pick(FieldPanel.Fields, "Áfával (most nem látszik)", o => FieldPanel.Field = o);
        await Settle();
        await Settle();
        PressPanel("Ez a számítás törlése");
        await Told();
        Check(!FieldPanel.HasFields && Shell.Toast?.Contains("Áfával", StringComparison.Ordinal) == true, "deleted: " + Shell.Toast);
        Check(Book.Book.Sheets[0].ValueAt(1, 2).Number == 10 && Book.Book.Sheets[0].UsedArea == new Area(0, 0, 4, 2), "the list has not changed");
    }

    private async Task OwnTotals()
    {
        await CostsByCategory();
        Check(!PivotPanel.Rows[0].HasTotals, "one level has no groups to add up");
        PressPanel("Bontás még valami szerint");
        await Told();
        Pick(PivotPanel.Rows[1].Columns, "Bolt", o => PivotPanel.Rows[1].Column = o);
        await Told();
        Check(PivotPanel.Rows[0].HasTotals && !PivotPanel.Rows[1].HasTotals && PivotPanel.Rows[0].Under?.Value == PivotUnder.Usual, "with a second level the first one has");
        Pick(PivotPanel.Rows[0].Unders, "saját részösszeg…", o => PivotPanel.Rows[0].Under = o);
        await Told();
        Same("összeg|átlag", Ticked(PivotPanel.Rows[0].Ticks), "sum and average to begin with");
        Same("Étel|Bolt|2 500/|Piac|7 500/Étel Összeg||10 000/Étel Átlag||3 333", Seen("A7:C10"), "both stand under each group");
        await Shot("own-totals");
        await Shot("own-totals-panel", WholePanel);
        var boxes = All<CheckBox>(View.SidePanel).Where(b => b.IsVisible && b.DataContext is ColumnTick).ToList();
        PivotPanel.Rows[0].Ticks.First(t => t.Text == "összeg").IsOn = false;
        await Told();
        Same("Étel|Bolt|2 500/|Piac|7 500/Étel Átlag||3 333", Seen("A6:C8"), "one of them less");
        Check(All<CheckBox>(View.SidePanel).Where(b => b.IsVisible && b.DataContext is ColumnTick).SequenceEqual(boxes), "the boxes are still the same ones, so the keyboard stays there");
        PivotPanel.Rows[0].Ticks.First(t => t.Text == "átlag").IsOn = false;
        await Settle();
        Same("átlag", Ticked(PivotPanel.Rows[0].Ticks), "the last one stays: for none there is a choice of its own");
        Pick(PivotPanel.Rows[0].Unders, "semmi, csak a tételek", o => PivotPanel.Rows[0].Under = o);
        await Told();
        Same("Autó|Benzin|15 000/Étel|Bolt|2 500/|Piac|7 500/Lakás|Gáz|9 000/|Víz|6 000/Végösszeg||40 000", Seen("A4:C9"), "no totals at all");
        Pick(PivotPanel.Rows[0].Unders, "a szokásos: összesen", o => PivotPanel.Rows[0].Under = o);
        await Told();
        Same("Autó összesen||15 000", Seen("A5:C5"), "and the usual ones again");

        // Two results one below the other.
        Check(!PivotPanel.HasSeveral, "one result has nothing to stand above");
        PressPanel("Számoljon mást is");
        await Told();
        PivotPanel.ValuesDown = true;
        await Told();
        Same("Autó|Benzin|Összeg / Összeg|15 000", Seen("A4:D4"), "the names of the results stand in the rows");
        await Shot("values-down");
        PivotPanel.ValuesDown = false;
        await Told();
        // What Excel would mix up is told, and nothing happens.
        Pick(PivotPanel.Rows[0].Unders, "saját részösszeg…", o => PivotPanel.Rows[0].Under = o);
        await Told();
        PivotPanel.LargestFirst = true;
        await Told();
        var before = Seen("A3:D12");
        Pick(PivotPanel.Tops, "csak a 3 legnagyobb", o => PivotPanel.Top = o);
        await Told();
        Same(before, Seen("A3:D12"), "what does not go together changes nothing");
        Check(PivotPanel is { Top.Value: null, LargestFirst: true }, "and the panel says what there is");
    }

    private async Task UncommonOnes()
    {
        var path = Path.Combine(OutDir, "pivots-arranged.xlsx");
        File.Copy(Path.Combine(host.Paths.DataDir, "pivots-excel.xlsx"), path, true);
        await NewBook();
        await Shell.OpenAsync(path);
        await Settle(400);
        // Each of them can be arranged now, and says what is uncommon about it.
        foreach (var sheet in Book.Book.Sheets.Where(s => !s.Pivots.IsEmpty).ToList())
        {
            Book.Show(sheet);
            Go(A1.Cell(sheet.Pivots.All[0].Body.Row1, sheet.Pivots.All[0].Body.Col1));
            Book.PivotCommand.Execute(null);
            await Told();
            Check(PivotPanel is { CanArrange: true, ArrangeReason: null, Reason: null }, $"{sheet.Name}: the panel can arrange it");
            Check(PivotPanel.Rows.Concat(PivotPanel.Across.Where(a => a.CanRemove)).All(r => r.Column is not null && (!r.HasUnits || r.Unit is not null)) && PivotPanel.Values.All(v => v is { Column: not null, Show: not null } && (!v.HasFunctions || v.Function is not null)) && PivotPanel.Top is not null, $"{sheet.Name}: every choice says what there is");
            Book.ClosePanel();
        }
        Book.Show(Book.Book.FindSheet("by hand")!);
        Go("B8");
        Book.PivotCommand.Execute(null);
        await Told();
        await Shot("excel-by-hand", WholePanel);
        Check(PivotPanel.Hands.Count == 1, "groups made in Excel are there");
        var sum = Seen("B7:E30").Split('/')[^1];
        PressPanel("Elemek csoportosítása…");
        await Settle();
        Check(GroupsPanel.Groups.Any(g => g.Value == "Mine") && GroupsPanel.HasGroups, "and can be changed: " + string.Join("; ", GroupsPanel.Groups.Select(g => g.Text)));
        Pick(GroupsPanel.Groups, GroupsPanel.Groups.First(g => g.Value == "Mine").Text, o => GroupsPanel.Group = o);
        GroupsPanel.Name = "Sajátom";
        await Settle();
        PressPanel("Csoport mentése");
        await Told();
        Check(Seen("B7:E30").Contains("Sajátom", StringComparison.Ordinal) && !Seen("B7:E30").Contains("Mine", StringComparison.Ordinal), "another name for a group of Excel");
        Book.Show(Book.Book.FindSheet("field")!);
        Go("B8");
        Book.PivotCommand.Execute(null);
        await Told();
        Same("Per piece|Odd", string.Join('|', PivotPanel.OwnFields.Select(f => f.Value.Own)), "calculated fields made in Excel are there");
        PivotPanel.LargestFirst = true;
        await Told();
        Check(PivotPanel is { LargestFirst: true, Reason: null }, "and the table is sorted");
        PressPanel("Saját számítás…");
        await Settle();
        Pick(FieldPanel.Fields, FieldPanel.Fields[1].Text, o => FieldPanel.Field = o);
        await Settle();
        Same("Per piece|Amount/Pieces", FieldPanel.Name + "|" + FieldPanel.Formula, "its formula can be read");
        Check(FieldPanel.Result is not null, "and is worked out: " + FieldPanel.Result);
        await Shot("excel-field", WholePanel);
        Book.Show(Book.Book.FindSheet("all of the time")!);
        Go("B8");
        Book.PivotCommand.Execute(null);
        await Told();
        Check(PivotPanel.Rows.Count >= 3 && PivotPanel.Rows.Select(r => r.Unit?.Text).Distinct().Count() == PivotPanel.Rows.Count, "years, months, days, hours of one column: " + string.Join(", ", PivotPanel.Rows.Select(r => r.Unit?.Text)));
        await Shot("excel-times", WholePanel);
        PivotPanel.Rows[^1].RemoveCommand.Execute(null);
        await Told();
        Check(PivotPanel is { CanArrange: true, Reason: null }, "one level less");
        Shell.SaveCommand.Execute(null);
        await Until(() => IsFree && !Book.Book.History.IsDirty, "saved");
        await NewBook();
        await Shell.OpenAsync(path);
        await Settle(300);
        Check(Book.Notice is null && Book.Book.Sheets.SelectMany(s => s.Pivots.All).All(t => t.IsUnderstood), "opened again all are understood");
        _ = sum;
    }

    private async Task PivotPartsLooks()
    {
        await CostsByCategory();
        PressPanel("Bontás még valami szerint");
        await Told();
        Pick(PivotPanel.Rows[0].Unders, "saját részösszeg…", o => PivotPanel.Rows[0].Under = o);
        PressPanel("Számoljon mást is");
        await Told();
        foreach (var (theme, percent) in new[] { (ThemeChoice.Dark, 100), (ThemeChoice.Light, 250), (ThemeChoice.Neon, 175) })
        {
            host.Settings.Update(s => (s.TextScale, s.Theme) = (percent / 100.0, theme));
            Appearance.ApplyTheme(theme);
            await Settle(300);
            var name = $"{theme}-{percent}".ToLowerInvariant();
            Go("A4");
            Book.PivotCommand.Execute(null);
            await Settle();
            await Shot("own-parts-" + name, WholePanel);
            Whole(View.SidePanel, $"the panel of a pivot table, {name}");
            Go("A4");
            Book.PivotGroupsCommand.Execute(null);
            await Settle();
            GroupsPanel.Items[0].IsOn = true;
            GroupsPanel.Name = "";
            await Shot("groups-" + name, WholePanel);
            Whole(View.SidePanel, $"the panel for groups, {name}");
            Book.PivotFieldsCommand.Execute(null);
            await Settle();
            FieldPanel.Name = "Bruttó";
            FieldPanel.Formula = "Összeg*1,27";
            await Shot("field-" + name, WholePanel);
            Whole(View.SidePanel, $"the panel for calculations, {name}");
            Usable($"the panel for calculations, {name}");
        }
        host.Settings.Update(s => (s.TextScale, s.Theme) = (1, ThemeChoice.Light));
        Appearance.ApplyTheme(ThemeChoice.Light);
        await Settle(300);
    }
}
