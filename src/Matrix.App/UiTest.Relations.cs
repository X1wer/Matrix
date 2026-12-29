// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Matrix.Common.Forms;
using Matrix.Common.Settings;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI;
using Matrix.Sheets.UI.Panels;
using Matrix.Shell.Forms;

namespace Matrix.App;

/// <summary>Tables that belong together: making the link, what it keeps from happening, the way from one form to another, and questions whose answer gets onto a new sheet.</summary>
internal sealed partial class UiTest
{
    private Sheet Buyers => Book.Book.Sheets.First(s => s.Name == "Vevők");

    private Sheet Bills => Book.Book.Sheets.First(s => s.Name == "Számlák");

    private RelationsPanel LinkPanel => (RelationsPanel)Book.Panel!;

    private QueryPanel Asking => (QueryPanel)Book.Panel!;

    private async Task Relations()
    {
        await Part("a link is made", MakeLink);
        await Part("what it does on the sheet", LinkOnSheet);
        await Part("from form to form", LinkedForms);
        await Part("what has to be filled in", RequiredFields);
        await Part("questions", Questions);
        await Part("links in the file", LinksInFile);
        await Part("looks of links", LinkLooks);
    }

    /// <summary>Customers on one sheet and bills on another; one of the bills is for somebody who is not there.</summary>
    private async Task MakeShop()
    {
        await NewBook();
        Book.Do(() => Book.Editor.RenameSheet(Sheet, "Vevők"));
        Fill("A1", ["Kód", "Név", "Város"], ["V-01", "Minta Mária", "Pécs"], ["V-02", "Próba Bt.", "Győr"], ["V-03", "Teszt Elek", "Pécs"], ["V-04", "Senki Sándor", "Eger"]);
        Book.Do(() => Book.Editor.RenameTable(Book.Editor.MakeTable(Sheet, new Area(0, 0, 4, 2), true), "Vevők"));
        Book.Do(() => Book.Show(Book.Editor.AddSheet(1, "Számlák")), here: true);
        Fill("B2", ["Szám", "Vevő", "Kelt", "Összeg", "Megjegyzés"], ["101", "V-01", "2026.03.04", "12500", "havi díj"], ["102", "V-02", "2026.03.09", "4300"], ["103", "V-01", "2026.04.02", "800"], ["104", "V-09", "2026.04.15", "61000"], ["105", "V-03", "2026.05.01", "2500", "utánvét"]);
        Go("E3:E7");
        Book.FormatCommand.Execute("#,##0\\ \"Ft\"");
        Book.Do(() => Book.Editor.RenameTable(Book.Editor.MakeTable(Sheet, new Area(1, 1, 6, 5), true), "Számlák"));
        await Settle();
    }

    private async Task MakeLink()
    {
        await MakeShop();
        Go("J20");
        Book.RelationsCommand.Execute(null);
        await Settle();
        Check(!LinkPanel.HasTable && LinkPanel.Tables.Count == 2, "outside of tables the panel offers them");
        await Shot("relations-nowhere");
        LinkPanel.GoCommand.Execute(LinkPanel.Tables.First(t => t.Text == "Számlák").Value);
        await Settle();
        Check(LinkPanel.HasTable && Book.Place.Active.ToString() == "B3", "one press leads there: " + Book.Place.Active);
        Same("Vevő|Vevők|Kód", $"{LinkPanel.Column?.Text}|{LinkPanel.OtherTable?.Text}|{LinkPanel.OtherColumn?.Text}", "what looks like a link is chosen already");
        Same(Loc.F("Relation_SomeLost", 1, 5, "V-09"), LinkPanel.Advice, "and what is wrong with it is said");
        await Shot("relations-new");
        LinkPanel.OtherColumn = LinkPanel.OtherColumns[2];
        Check(!LinkPanel.AddCommand.CanExecute(null) && LinkPanel.Advice.Contains("Pécs", StringComparison.Ordinal), "a town is not one customer: " + LinkPanel.Advice);
        LinkPanel.OtherColumn = LinkPanel.OtherColumns[0];
        PressButton(All<Button>(View.SidePanel).First(b => b.IsVisible && NameOf(b) == Loc.Get("Relation_Add")));
        await Settle();
        Same(Loc.F("Relation_Added", "Vevő", "Vevők"), Shell.Toast, "it is said that it is done");
        Same(1, LinkPanel.Items.Count, "the link is in the list");
        Same(Loc.F("Relation_Orphans", 1), LinkPanel.Items[0].State, "with the row that is wrong");
        Same("C6", string.Join(" ", LinkPanel.MarkedOn(Sheet).Select(w => A1.Cell(w.Row, w.Col))), "that row is marked on the sheet");
        LinkPanel.NextCommand.Execute(null);
        await Settle();
        Check(Book.Place.Active.ToString() == "C6" && LinkPanel.Result.Contains(Loc.Get("Flaw_Orphan"), StringComparison.Ordinal), "one press leads to it, and says why: " + LinkPanel.Result);
        await Shot("relations-made");
        // Undoing with the panel open.
        Shell.UndoCommand.Execute(null);
        await Settle();
        Check(LinkPanel.Items.Count == 0 && LinkPanel.CanAdd && !LinkPanel.HasWrong, "the panel follows when it is undone");
        Shell.RedoCommand.Execute(null);
        await Settle();
        Same(1, LinkPanel.Items.Count, "and done again");
        LinkPanel.Items[0].Protects = false;
        await Settle();
        Check(!Book.Book.Relations.Links[0].Link.Protects && !LinkPanel.Items[0].Protects, "the protection can be taken away");
        Shell.UndoCommand.Execute(null);
        await Settle();
        Check(LinkPanel.Items[0].Protects, "and undone");
        // The rules of the column one is in.
        Go("E4");
        await Settle();
        Same("Összeg", LinkPanel.RuleColumn?.Text, "the column the rules are about is that of the cell");
        CheckBox Tick(string key) => All<CheckBox>(View.SidePanel).First(b => b.IsVisible && Equals(b.Content, Loc.Get(key)));
        var required = Tick("Relation_Required");
        required.IsChecked = true;
        await Settle();
        Same($"Összeg: {Loc.Get("Relation_IsRequired")}", string.Join(";", LinkPanel.Rules), "the rule is there");
        Shell.UndoCommand.Execute(null);
        await Settle();
        Check(required.IsChecked == false && !LinkPanel.HasRules, "the box follows when it is undone");
        Shell.RedoCommand.Execute(null);
        await Settle();
        // The other side.
        LinkPanel.GoCommand.Execute(LinkPanel.Tables.First(t => t.Text == "Vevők").Value);
        await Settle();
        Check(Sheet == Buyers && LinkPanel.Items.Count == 1 && !LinkPanel.Items[0].IsFrom && LinkPanel.IsKey && LinkPanel.IsUnique, "the other table knows of it, too");
        Same(Loc.F("Relation_OrphansThere", 1, "Számlák"), LinkPanel.Items[0].State, "and says where the wrong row is");
        Check(!Tick("Relation_Unique").IsEnabled, "what is referred to cannot be repeated anyway");
        await Shot("relations-parent");
        LinkPanel.DeleteCommand.Execute(LinkPanel.Items[0]);
        await Settle();
        Check(LinkPanel.Items.Count == 0 && Book.Book.Relations.Links.Count == 0, "it can be removed from there");
        Shell.UndoCommand.Execute(null);
        await Settle();
    }

    private async Task LinkOnSheet()
    {
        // The panel stays open.
        Book.Show(Buyers);
        Go("A2");
        await Settle();
        Book.TableRowsCommand.Execute("delete");
        await Settle();
        Check(Shown("A2") == "V-01" && Shell.Toast?.Contains("V-01", StringComparison.Ordinal) == true, "a customer with bills stays: " + Shell.Toast);
        await Shot("relations-refused");
        Press(View.Grid, Key.Delete);
        await Settle();
        Same("V-01", Shown("A2"), "nor can the code be emptied");
        Type("U-77");
        await Settle();
        Same("U-77|U-77", $"{Calc(Bills, "C3")}|{Calc(Bills, "C5")}", "another code gets into the bills");
        Same(Loc.F("note.linkFollowed", 2, "Számlák"), Shell.Toast, "and that is said");
        Shell.UndoCommand.Execute(null);
        await Settle();
        Same("V-01|V-01", $"{Shown("A2")}|{Calc(Bills, "C3")}", "one step takes both back");
        // Cutting and pasting with the panel open.
        Go("A2");
        Book.CutCommand.Execute(null);
        Go("E10");
        Book.PasteCommand.Execute(null);
        await Settle();
        Check(Shown("A2") == "V-01" && Shown("E10").Length == 0 && Shell.Toast?.Contains("V-01", StringComparison.Ordinal) == true, "a code cannot be cut out either: " + Shell.Toast);
        Go("B2");
        Book.CutCommand.Execute(null);
        Go("B3");
        Book.PasteCommand.Execute(null);
        await Settle();
        Same("|Minta Mária", $"{Shown("B2")}|{Shown("B3")}", "other cells are cut and pasted as ever");
        Shell.UndoCommand.Execute(null);
        await Settle();
        Same("Minta Mária|Próba Bt.", $"{Shown("B2")}|{Shown("B3")}", "and undone");
        Go("A1:C1");
        Book.InsertCellsCommand.Execute(true);
        await Settle();
        Go("A3");
        Book.TableRowsCommand.Execute("delete");
        await Settle();
        Check(Shown("A3") == "V-01" && Shell.Toast?.Contains("V-01", StringComparison.Ordinal) == true && LinkPanel.Items.Count == 1, "pushed down, the table is protected as before");
        Shell.UndoCommand.Execute(null);
        await Settle();
        Same("Kód", Shown("A1"), "all of it is undone");
        // Typing something that is not there.
        Book.ClosePanel();
        Book.Show(Bills);
        Go("C4");
        Type("V-77");
        await Settle(200);
        Check(Shown("C4") == "V-02", "only what is there can be typed");
        await Shot("relations-typed-wrong");
        View.Grid.Editor.OnKey(Key.Escape, ModifierKeys.None);
        View.Grid.Editor.OnKey(Key.Escape, ModifierKeys.None);
        await Settle();
    }

    private static string Calc(Sheet sheet, string cell) => A1.TryRange(cell, out var a) ? sheet.ValueAt(a.Row1, a.Col1).Text ?? "" : "";

    private async Task LinkedForms()
    {
        Book.Show(Bills);
        Go("D3");
        Book.FormCommand.Execute(null);
        await Settle(200);
        var buyer = Field("Vevő");
        Same("Vevő: " + Loc.F("Form_Open", "Minta Mária"), NameOf(buyer.OpenButton), "below the code stands whose it is");
        Same("havi díj", Form.RecordTitle.Text, "the bill is not called by the code of its customer");
        await Shot("linked-form");
        // The choices say it, too.
        Click(buyer.ChoicesButton);
        await Settle(100);
        Same("V-01, V-02, V-03, V-04", string.Join(", ", Form.ChoiceList.Items.Cast<string>()), "the codes can be chosen");
        await Shot("linked-choices", (FrameworkElement)Form.Choices.Child);
        Check(All<TextBlock>(Form.Choices.Child).Any(t => t.Text == "Próba Bt."), "with the names beside them");
        Form.ChoiceList.SelectedIndex = 1;
        Press(Form.ChoiceList, Key.Enter);
        await Settle(100);
        Check(ShownIn("Vevő") == "V-02" && NameOf(buyer.OpenButton).Contains("Próba Bt.", StringComparison.Ordinal), "another one is chosen");
        Click(Form.UndoButton);
        await Settle();
        // To the customer and back.
        PressButton(Field("Vevő").OpenButton);
        await Settle(200);
        Check(Form.Session.Source.Name == "Vevők" && ShownIn("Név") == "Minta Mária", "one press opens the customer");
        Same(1, Form.Related.Count, "with the bills below");
        Same(Loc.F("Form_Related", "Számlák", 2), Form.Related[0].Heading, "counted");
        Same(2, Form.Related[0].Rows.Count, "one for each");
        Check(NameOf(Form.Related[0].Rows[0]) is var row && row.Contains("101", StringComparison.Ordinal) && row.Contains("12 500 Ft", StringComparison.Ordinal) | row.Replace((char)160, ' ').Contains("12 500 Ft", StringComparison.Ordinal) && !row.Contains("V-01", StringComparison.Ordinal), "with what is on them: " + NameOf(Form.Related[0].Rows[0]));
        Form.Scroll.ScrollToEnd();
        await Shot("linked-related");
        // A name is changed, and the press on a bill follows at once.
        var bill = Form.Related[0].Rows[1];
        Field("Név").Box.Focus();
        Field("Név").Box.Text = "Minta Márta";
        bill.Focus();
        PressButton(bill);
        await Settle(200);
        Check(Form.Session.Source.Name == "Számlák" && ShownIn("Szám") == "103", "a bill opens from there: " + ShownIn("Szám"));
        Same("Minta Márta", Calc(Buyers, "B2"), "what was being typed is in the table");
        Check(NameOf(Field("Vevő").OpenButton).Contains("Minta Márta", StringComparison.Ordinal), "and is seen at once");
        Shell.BackCommand.Execute(null);
        await Settle(200);
        Check(Shell.IsDocumentShown, "going round in a circle does not get deeper: one step leads back to the sheet");
        Same(4, Book.Place.Active.Row, "to the bill seen last");
        // A new bill for a customer.
        Book.Show(Buyers);
        Go("B3");
        Book.FormCommand.Execute(null);
        await Settle(200);
        Same("Próba Bt.", ShownIn("Név"), "the customer one is at");
        PressButton(Form.Related[0].NewButton);
        await Settle(200);
        Check(Form.Session.IsNew && ShownIn("Vevő") == "V-02", "a new bill, already for this customer: " + ShownIn("Vevő"));
        await Shot("linked-new");
        var steps = Book.Book.History.Position;
        Shell.BackCommand.Execute(null);
        await Settle(200);
        Check(Book.Book.History.Position == steps && Form.Related[0].Rows.Count == 1, "looking at it makes none");
        PressButton(Form.Related[0].NewButton);
        await Settle(200);
        FillIn("Szám", "106");
        Same("106|V-02", $"{Calc106("B")}|{Calc106("C")}", "with the first thing typed the customer is there, too");
        FillIn("Összeg", "990");
        Shell.BackCommand.Execute(null);
        await Settle(200);
        Same(2, Form.Related[0].Rows.Count, "it is among the bills of the customer");
        Shell.BackCommand.Execute(null);
        await Settle(200);
        Check(Shell.IsDocumentShown && Sheet == Buyers, "and back on the sheet");
        // Deleting a customer from the form.
        Book.FormCommand.Execute(null);
        await Settle(200);
        Click(Form.DeleteButton);
        await Answer(0);
        await Settle(200);
        Check(ShownIn("Név") == "Próba Bt." && Shell.Toast?.Contains("V-02", StringComparison.Ordinal) == true, "a customer with bills cannot be deleted here either: " + Shell.Toast);
        Shell.BackCommand.Execute(null);
        await Settle(200);
        await AddCustomerOnTheWay();
    }

    private string Calc106(string column) => Shown(Bills, column + "8");

    private string Shown(Sheet sheet, string cell) => A1.TryRange(cell, out var a) ? Book.Editor.Shown(sheet, a.Row1, a.Col1) : "";

    /// <summary>A bill for a customer who is not there yet.</summary>
    private async Task AddCustomerOnTheWay()
    {
        Book.Show(Bills);
        Go("C6");
        Book.FormCommand.Execute(null);
        await Settle(200);
        Same(Loc.F("Form_FlawOrphan", "Vevők"), Field("Vevő").Wrong, "a code that is not there is shown as wrong");
        Check(Field("Vevő").AddButton.IsVisible && !Field("Vevő").ForgetButton.IsVisible && !Field("Vevő").OpenButton.IsVisible, "and can be added");
        await Shot("linked-orphan");
        Click(Form.NextButton);
        Check(ShownIn("Szám") == "105", "an old mistake does not hold anybody up");
        FillIn("Vevő", "V-12");
        Check(Field("Vevő").Wrong.Length > 0 && Field("Vevő").AddButton.IsVisible && Field("Vevő").ForgetButton.IsVisible, "a new code is refused, with a way out: " + Field("Vevő").Wrong);
        await Shot("linked-unknown");
        PressButton(Field("Vevő").AddButton);
        await Settle(200);
        Check(Form.Session.Source.Name == "Vevők" && Form.Session.IsNew && Field("Kód").Box.Text == "V-12", "the form of a new customer, with the code");
        FillIn("Név", "Új Ubul");
        Same("V-12|Új Ubul", $"{Calc(Buyers, "A6")}|{Calc(Buyers, "B6")}", "the customer is there");
        Shell.BackCommand.Execute(null);
        await Settle(200);
        Check(ShownIn("Vevő") == "V-12" && Field("Vevő").Wrong.Length == 0 && NameOf(Field("Vevő").OpenButton).Contains("Új Ubul", StringComparison.Ordinal), "back on the bill the code is taken");
        // Given up on the way.
        FillIn("Vevő", "V-13");
        PressButton(Field("Vevő").AddButton);
        await Settle(200);
        Form.Escape();
        Shell.BackCommand.Execute(null);
        await Settle(200);
        Check(Field("Vevő").Box.Text == "V-13" && Field("Vevő").Wrong.Length > 0, "without the customer it is as wrong as before");
        Click(Field("Vevő").ForgetButton);
        Same("V-12", ShownIn("Vevő"), "and can be given up");
        Shell.BackCommand.Execute(null);
        await Settle(200);
    }

    private async Task RequiredFields()
    {
        Book.Show(Bills);
        Go("C4");
        Book.FormCommand.Execute(null);
        await Settle(200);
        Check(All<TextBlock>(Field("Összeg")).Any(t => t.Text == Loc.F("Form_RequiredLabel", "Összeg")), "it is said that the field has to be filled in");
        Click(Form.NewButton);
        FillIn("Szám", "107");
        Click(Form.NextButton);
        await Settle();
        Check(ShownIn("Szám") == "107" && Field("Összeg").Wrong.Length > 0 && Field("Összeg").Box.IsFocused, "a new one cannot be left without it: " + Field("Összeg").Wrong);
        await Shot("linked-required");
        Shell.BackCommand.Execute(null);
        await Settle();
        Check(Shell.Page is RecordPage, "nor to the sheet");
        // Every way out is open.
        Click(Form.UndoButton);
        await Settle();
        Check(!Form.Session.Entries.Any(e => e.Problem is not null) && Calc(Bills, "B9").Length == 0, "undoing takes the new one away");
        Click(Form.NewButton);
        FillIn("Szám", "107");
        FillIn("Összeg", "5000");
        Click(Form.PreviousButton);
        await Settle();
        Check(ShownIn("Szám") != "107", "filled in, one can go on: " + ShownIn("Szám"));
        Shell.BackCommand.Execute(null);
        await Settle(200);
        Check(Shell.IsDocumentShown, "and to the sheet");
        // On the sheet.
        Go("E4");
        Press(View.Grid, Key.Delete);
        await Settle();
        Check(Money("E4") == "4 300 Ft" && Shell.Toast?.Contains("Összeg", StringComparison.Ordinal) == true, "on the sheet it cannot be emptied either: " + Shell.Toast);
    }

    private async Task Questions()
    {
        Book.Show(Bills);
        Go("C4");
        Book.QueryCommand.Execute(null);
        await Settle(400);
        Same("Vevő|V-02", $"{Asking.Conditions[0].Field?.Text}|{Asking.Conditions[0].Value}", "the question begins with the cell one is in");
        Same(Loc.F("Query_Result", 2, 7), Asking.Result, "and the answer is counted at once");
        await Shot("query");
        var line = Asking.Conditions[0];
        line.Field = line.Fields.First(f => f.Text == "Vevő › Város");
        line.Value = "pécs";
        Asking.AddCommand.Execute(null);
        await Settle();
        Asking.Conditions[1].Field = line.Fields.First(f => f.Text == "Összeg");
        Asking.Conditions[1].Test = line.Tests.First(t => t.Value == QueryTest.AtLeast);
        Asking.Conditions[1].Value = "1000";
        await Settle(400);
        Same(Loc.F("Query_Result", 1, 7), Asking.Result, "two conditions, one of them about the other table");
        var any = All<RadioButton>(View.SidePanel).First(b => b.IsVisible && Equals(b.Content, Loc.Get("Query_Any")));
        any.IsChecked = true;
        await Settle(400);
        Same(Loc.F("Query_Result", 6, 7), Asking.Result, "one of them is enough");
        Check(!Asking.HasNoColumns && Asking.Columns.Where(c => c.IsOn).Select(c => c.Text).SequenceEqual(["Szám", "Vevő", "Kelt", "Összeg", "Megjegyzés", "Vevő › Név"]), "the name of the customer is among what is to be seen: " + string.Join(", ", Asking.Columns.Where(c => c.IsOn).Select(c => c.Text)));
        await Shot("query-two");
        // The table changes under the panel.
        Shell.UndoCommand.Execute(null);
        await Settle(500);
        Check(Asking.Conditions.Count == 2 && Asking.Conditions[1].Value == "1000", "undoing something leaves the question alone");
        Shell.RedoCommand.Execute(null);
        await Settle(500);
        Asking.IsAny = false;
        PressButton(All<Button>(View.SidePanel).First(b => b.IsVisible && NameOf(b) == Loc.Get("Query_Make")));
        await Settle(300);
        Check(Book.Panel is null && Sheet.Name == Loc.Get("Query_Sheet"), "the answer is on a new sheet: " + Sheet.Name);
        Same("Számlák: Vevő › Város egyenlő pécs és Összeg nagyobb vagy egyenlő 1000", Shown("A1"), "above it stands what was asked");
        Same("101|V-01|12 500 Ft|Minta Márta", $"{Shown("A4")}|{Shown("B4")}|{Money("D4")}|{Shown("F4")}", "with the name from the other table");
        await Shot("query-answer");
        Shell.UndoCommand.Execute(null);
        await Settle();
        Check(Book.Book.Sheets.Count == 2, "one step takes it back");
        // Nothing found.
        Book.Show(Bills);
        Go("B3");
        Book.QueryCommand.Execute(null);
        Asking.Conditions[0].Value = "999";
        await Settle(400);
        Asking.MakeCommand.Execute(null);
        await Settle();
        Check(Book.Book.Sheets.Count == 2 && Shell.Toast == Loc.Get("refused.queryNone"), "without an answer there is no new sheet: " + Shell.Toast);
        Asking.AllCommand.Execute(false);
        Asking.Conditions[0].Value = "101";
        Asking.MakeCommand.Execute(null);
        await Until(() => Shell.Toast == Loc.Get("refused.queryColumns"), "nor without columns");
        Same(2, Book.Book.Sheets.Count, "there is no new sheet then either");
        Asking.RemoveCommand.Execute(Asking.Conditions[0]);
        Asking.AllCommand.Execute(true);
        await Settle(400);
        Same(Loc.F("Query_Result", 7, 7), Asking.Result, "without conditions all of them are meant");
        Book.ClosePanel();
        // The menu of the cell knows both.
        var menu = Ribbon.CellMenu(Book).Items.OfType<MenuItem>().Select(i => i.Command).ToList();
        Check(menu.Contains(Book.RelationsCommand) && menu.Contains(Book.QueryCommand), "both can be reached from there");
    }

    private async Task LinksInFile()
    {
        var path = Path.Combine(OutDir, "kapcsolatok.xlsx");
        _picker.Answers.Enqueue(path);
        Shell.SaveCommand.Execute(null);
        await Until(() => File.Exists(path) && IsFree && !Book.Book.History.IsDirty, "saved");
        await NewBook();
        Shell.OpenPathCommand.Execute(path);
        await Until(() => host.Windows.Any(w => w.ViewModel.FilePath == path), "opened again");
        await Settle(300);
        _window = host.Windows.First(w => w.ViewModel.FilePath == path);
        Same("Vevő → Vevők.Kód", string.Join("; ", Book.Book.Relations.Links.Select(l => $"{l.ChildColumnName} → {l.Parent.Name}.{l.ParentColumnName}")), "the link is still there");
        Same("Összeg", string.Join("; ", Book.Book.Relations.Rules.Where(r => r.Rule.IsRequired).Select(r => r.Rule.Column.Column)), "and the rule");
        Book.Show(Buyers);
        Go("A2");
        Book.TableRowsCommand.Execute("delete");
        await Settle();
        Same("V-01", Shown("A2"), "it protects as before");
        Book.Show(Bills);
        Go("C3");
        Book.FormCommand.Execute(null);
        await Settle(200);
        PressButton(Field("Vevő").OpenButton);
        await Settle(200);
        Same("Minta Márta", ShownIn("Név"), "and leads from form to form");
        Shell.Home();
        await Settle();
    }

    /// <summary>The forms and both panels in every size of letters and in all colours.</summary>
    private async Task LinkLooks()
    {
        await MakeShop();
        Go("C4");
        Book.Do(() => Book.Editor.SetLink(Book.CurrentTable!, 1, Book.Book.Tables.First(t => t.Sheet == Buyers), 0, true, Loc.Get("Relation_ProblemTitle"), Loc.Get("Relation_Problem")));
        Book.Do(() => Book.Editor.SetColumnRule(Book.CurrentTable!, 0, true, true));
        foreach (var (width, height, percent, theme, language) in new[] { (1366, 768, 100, ThemeChoice.Light, "hu"), (1366, 768, 100, ThemeChoice.Neon, "en"), (1366, 768, 175, ThemeChoice.Dark, "hu"), (1366, 768, 250, ThemeChoice.Light, "hu"), (1366, 768, 250, ThemeChoice.Neon, "en"), (1920, 1080, 100, ThemeChoice.Dark, "hu"), (1920, 1080, 250, ThemeChoice.Dark, "en") })
        {
            var name = $"{width}-{percent}-{theme}-{language}".ToLowerInvariant();
            (_window.Width, _window.Height) = (width, height);
            host.Settings.Update(s => (s.TextScale, s.Theme, s.Language) = (percent / 100.0, theme, language));
            Loc.Instance.SetLanguage(language);
            Appearance.ApplyTheme(theme);
            await Settle(200);
            Book.Show(Bills);
            Go("C6");
            Book.RelationsCommand.Execute(null);
            await OnePanel("relations", name);
            Go("C4");
            Book.QueryCommand.Execute(null);
            Asking.AddCommand.Execute(null);
            await Settle(300);
            await OnePanel("query", name);
            Go("C6");
            Book.FormCommand.Execute(null);
            await Settle(200);
            Field("Vevő").BringIntoView();
            await OneFormPage("linked", name);
            Shell.Home();
            await Settle(60);
            Book.Show(Buyers);
            Go("A2");
            Book.FormCommand.Execute(null);
            await Settle(200);
            Form.Related[0].BringIntoView();
            Form.Scroll.ScrollToEnd();
            await OneFormPage("related", name);
            Shell.Home();
            await Settle(60);
        }
        host.Settings.Update(s => (s.TextScale, s.Theme, s.Language) = (1, ThemeChoice.Light, "hu"));
        Loc.Instance.SetLanguage("hu");
        Appearance.ApplyTheme(ThemeChoice.Light);
        await Settle(100);
    }
}
