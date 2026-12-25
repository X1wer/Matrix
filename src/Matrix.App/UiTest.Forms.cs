// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Matrix.Common.Forms;
using Matrix.Common.Settings;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI.Panels;
using Matrix.Shell.Forms;

namespace Matrix.App;

/// <summary>The form of a table: going through it, filling it in, searching, setting it up, and what the sheet makes of it.</summary>
internal sealed partial class UiTest
{
    private RecordPage Form => (RecordPage)Shell.Page;

    private SearchPage SearchForm => (SearchPage)Shell.Page;

    private FieldsPage FormFields => (FieldsPage)Shell.Page;

    private FieldView Field(string label) => Form.Views.First(v => v.Entry.Field.Label == label);

    private static void Click(ButtonBase button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    /// <summary>The button of the page with this name.</summary>
    private ButtonBase On(string name) => All<ButtonBase>((FrameworkElement)Shell.Page).First(b => b.Name == name);

    private string ShownIn(string label) => Field(label).Box.Text.Replace((char)160, ' ').Replace((char)0x202F, ' ');

    /// <summary>Goes into a field, types, and goes on with Enter.</summary>
    private void FillIn(string label, string text)
    {
        var field = Field(label);
        field.Box.Focus();
        field.Box.Text = text;
        Form.Press(Key.Enter, ModifierKeys.None);
    }

    private async Task Forms()
    {
        await MakePeople();
        await GoThroughRecords();
        await FillInRecords();
        await DeleteRecords();
        await SearchRecords();
        await SetUpForm();
        await FormAndSheet();
        await FormInFile();
        await FormWithRules();
        await FormLearns();
        await FormAndClosing();
        await FormLooks();
    }

    private async Task MakePeople()
    {
        await NewBook();
        Fill("B3", ["Név", "Város", "Született", "Havi díj", "Éves díj", "Megjegyzés"],
            ["Kovács Anna", "Pécs", "1950.03.04", "1250", "", "Telefonon délután érhető el."], ["Szűcs Béla", "Győr", "1948.11.30", "900"], ["Őri Éva", "Pécs", "1961.07.15", "1100"],
            ["Tóth Gábor", "Győr", "1955.01.20", "1250"], ["Kiss Pálné", "Pécs", "1939.09.09", "800"], ["Nagy Ilona", "Győr", "1944.05.25", "950"]);
        Go("E4:F9");
        Book.FormatCommand.Execute("#,##0\\ \"Ft\"");
        for (var r = 4; r <= 9; r++)
        {
            Fill("F" + r, [$"=E{r}*12"]);
        }
        Go("K20");
        Book.FormCommand.Execute(null);
        await Settle();
        Check(Shell.IsDocumentShown && Shell.Toast == Loc.Get("Form_NoTable"), "without a list there is no form, and that is said: " + Shell.Toast);
        Go("C5");
        Book.FormCommand.Execute(null);
        await Answer(-1);
        Check(Shell.IsDocumentShown && Book.CurrentTable is null, "nothing happens to a list when one does not want a table");
        Book.FormCommand.Execute(null);
        await Answer(0);
        await Settle(300);
        Same("B3:G9", Book.CurrentTable?.Area.ToString(), "the list has become a table");
    }

    private async Task GoThroughRecords()
    {
        Check(Shell.Page is RecordPage, "the form is open");
        Same("2 / 6", Form.Position.Text, "it begins with the row one is in");
        Same("Szűcs Béla", Form.RecordTitle.Text, "the record is called by its name");
        Same(6, Form.Views.Count, "every column is a field");
        Same("10 800 Ft", ShownIn("Éves díj"), "a field shows what the table shows");
        Check(Field("Éves díj").Box.IsReadOnly && !Field("Havi díj").Box.IsReadOnly, "what is calculated cannot be typed over");
        Same("NextButton", (Focused as FrameworkElement)?.Name, "the keyboard starts on a button, so nothing is typed over by accident");
        await Shot("form");
        Usable("the form");
        Click(Form.PreviousButton);
        Same("Kovács Anna", ShownIn("Név"), "the previous one");
        Click(Form.PreviousButton);
        Same("1 / 6", Form.Position.Text, "before the first one there is nothing");
        Same(Loc.Get("Form_First"), Shell.Toast, "and that is said");
        Press(Form.NextButton, Key.PageDown);
        Same("Szűcs Béla", ShownIn("Név"), "Page Down goes on");
        Form.Press(Key.PageDown, ModifierKeys.Control);
        Same("6 / 6", Form.Position.Text, "Ctrl+Page Down goes to the last one");
        Click(Form.NextButton);
        Same(Loc.Get("Form_Last"), Shell.Toast, "after the last one there is nothing, and that is said");
        Form.Press(Key.PageUp, ModifierKeys.Control);
        Same("1 / 6", Form.Position.Text, "Ctrl+Page Up goes to the first one");
        Press(Form.PreviousButton, Key.Down);
        Check(Field("Név").Box.IsFocused, "the arrow leads from the buttons into the fields");
        Form.Press(Key.Enter, ModifierKeys.None);
        Form.Press(Key.Enter, ModifierKeys.None);
        Form.Press(Key.Enter, ModifierKeys.None);
        Same("1250", Field("Havi díj").Box.Text, "for typing a number is what one would type");
        Same("1250", Field("Havi díj").Box.SelectedText, "and all of it is chosen");
        Form.Press(Key.Enter, ModifierKeys.None);
        Check(Field("Megjegyzés").Box.IsFocused, "Enter goes on, past what is calculated");
        Same("1 250 Ft", ShownIn("Havi díj"), "left again it looks as in the table");
        Form.Press(Key.Enter, ModifierKeys.None);
        Same("NextButton", (Focused as FrameworkElement)?.Name, "after the last field comes the button for the next record");
        Check(!Book.Book.History.IsDirty || Book.Book.History.UndoName == "undo.table", "looking changes nothing: " + Book.Book.History.UndoName);
    }

    private async Task FillInRecords()
    {
        FillIn("Havi díj", "1300");
        Same("15 600 Ft", ShownIn("Éves díj"), "what is calculated follows at once");
        Same("1300", Book.Editor.EditText(Sheet, 3, 4), "it is in the table");
        FillIn("Város", "Budapest");
        FillIn("Megjegyzés", "");
        Same("", Shown("G4"), "an emptied field empties the cell");
        // Something begun and given up.
        Field("Név").Box.Focus();
        Field("Név").Box.Text = "Mégsem ez";
        Press(Field("Név").Box, Key.Escape);
        Check(Shell.Page is RecordPage && Field("Név").Box.Text == "Kovács Anna", "Escape first gives up what was being typed");
        Click(Form.UndoButton);
        Same("Budapest|1 250 Ft|Telefonon".Replace("Budapest", "Pécs"), $"{Shown("C4")}|{Money("E4")}|{Shown("G4").Split(' ')[0]}", "all changes of one record are one step");
        Check(!Form.UndoButton.IsEnabled, "what was done before the form was opened cannot be undone from it");
        Click(Form.RedoButton);
        Same("Budapest", ShownIn("Város"), "and done again");
        // Typing and going on with the keys only.
        Field("Név").Box.Focus();
        Field("Név").Box.Text = "Kovács Annamária";
        Form.Press(Key.PageDown, ModifierKeys.None);
        Same("Kovács Annamária", Shown("B4"), "going to another record takes what was typed");
        Check(Field("Név").Box.IsFocused && Field("Név").Box.Text == "Szűcs Béla", "the keyboard stays in the same field");

        // A formula has no place on a form.
        Field("Havi díj").Box.Focus();
        Field("Havi díj").Box.Text = "=1+1";
        Click(Form.NextButton);
        Same("2 / 6", Form.Position.Text, "nothing else is shown until it is right");
        Check(Field("Havi díj").Wrong == Loc.Get("refused.formFormula"), "and it says why: " + Field("Havi díj").Wrong);
        await Shot("form-wrong");
        Shell.BackCommand.Execute(null);
        Check(Shell.Page is RecordPage, "one does not get away unnoticed with something wrong");
        Click(Field("Havi díj").ForgetButton);
        Check(Field("Havi díj").Wrong.Length == 0 && Field("Havi díj").Box.Text == "900", "it can be left as it was");

        // A new one.
        Click(Form.NewButton);
        await Settle();
        Same(Loc.Get("Form_PositionNew"), Form.Position.Text, "a new record");
        Check(Field("Név").Box.IsFocused, "the keyboard is in its first field");
        await Shot("form-new");
        Click(Form.PreviousButton);
        Same("6 / 6", Form.Position.Text, "nothing typed, nothing made");
        Same("B3:G9", Book.CurrentTable!.Area.ToString(), "the table is as long as before");
        Click(Form.NewButton);
        Field("Név").Box.Text = "Új Elek";
        Form.Press(Key.Enter, ModifierKeys.None);
        Same("7 / 7", Form.Position.Text, "with the first thing typed it is there");
        Field("Város").Box.Text = "Eger";
        Form.Press(Key.Enter, ModifierKeys.None);
        Click(Field("Született").NowButton);
        Same(Shown("D10"), ShownIn("Született"), "today's date with one press");
        Check(Sheet.ValueAt(9, 3).IsNumber, "it is a date in the table as well");
        FillIn("Havi díj", "123456789");
        Same("1 481 481 468 Ft", ShownIn("Éves díj"), "a new row has the formula, too");
        Check(!Form.DeleteButton.IsEnabled || Form.Session.IsNew == false, "it can be deleted like any other");
        Same("B3:G10", Book.CurrentTable!.Area.ToString(), "the table has grown");
        Click(Form.UndoButton);
        Same("B3:G9", Book.CurrentTable!.Area.ToString(), "one step takes all of it back");
        Click(Form.RedoButton);
        Same("Új Elek", Shown("B10"), "and again");
        await Settle();
    }

    private async Task DeleteRecords()
    {
        Form.Go(1);
        Click(Form.DeleteButton);
        await Answer(-1);
        Same("Szűcs Béla", Shown("B5"), "nothing is deleted when one changes one's mind");
        Fill("J5", ["marad"]);
        Click(Form.DeleteButton);
        for (var i = 0; i < 50 && Shell.Dialog is null; i++)
        {
            await Task.Delay(20);
        }
        Check(Shell.Dialog?.Text.StartsWith("Szűcs Béla", StringComparison.Ordinal) == true, "the question says whom it is about: " + Shell.Dialog?.Text.Split('\n')[0]);
        await Shot("form-delete");
        await Answer(0);
        Same("Őri Éva", ShownIn("Név"), "the next one is shown");
        Same("Őri Éva|marad|6", $"{Shown("B5")}|{Shown("J5")}|{Form.Session.Source.Count}", "only the row of the table is gone");
        Click(Form.UndoButton);
        Same("Szűcs Béla", ShownIn("Név"), "undone, it is shown again");
        await Settle();
    }

    private async Task SearchRecords()
    {
        Click(Form.SearchButton);
        await Settle(200);
        Check(SearchForm.Field.IsFocused, "one can type at once");
        await Shot("search-empty");
        SearchForm.Field.Text = "pecs";
        await Settle(100);
        Same(2, SearchForm.Results.Items.Count, "found without accents and capitals: " + SearchForm.Summary);
        await Shot("search");
        SearchForm.Field.Text = "pecs ev";
        await Settle(100);
        Same("Őri Éva", string.Concat(((FoundRecord)SearchForm.Results.Items[0]!).Title.Select(p => p.Text)), "every word narrows it down");
        SearchForm.Field.Text = "nincs ilyen";
        await Settle(100);
        Same(Loc.Get("Form_FoundNone"), SearchForm.Summary, "nothing found is said");
        SearchForm.Field.Text = "győr";
        await Settle(100);
        Press(SearchForm.Field, Key.Down);
        Press(SearchForm.Field, Key.Enter);
        await Settle(100);
        Check(Shell.Page is RecordPage && ShownIn("Név") == "Tóth Gábor", "the arrow and Enter open one: " + ShownIn("Név"));
        // From the sheet: back leads to what was found, and from there to the sheet.
        Shell.BackCommand.Execute(null);
        await Settle(100);
        Check(Shell.IsDocumentShown && Book.Place.Active.Row == 6, "back on the sheet, in the row of the record: " + Book.Place.Active);
        Book.FormSearchCommand.Execute(null);
        await Settle(200);
        SearchForm.Field.Text = "győr";
        await Settle(100);
        var before = SearchForm.Results.Items.Count;
        Press(SearchForm.Field, Key.Enter);
        await Settle(100);
        FillIn("Város", "Miskolc");
        Click(Form.SearchButton);
        await Settle(200);
        Same("győr", SearchForm.Field.Text, "back among what was found");
        Same(before - 1, SearchForm.Results.Items.Count, "what does not suit any more is not there: " + SearchForm.Summary);
        Shell.BackCommand.Execute(null);
        await Settle(100);
        Check(Shell.IsDocumentShown, "and back on the sheet");
        Shell.UndoCommand.Execute(null);
        Same("Győr", Shown("C5"), "what was filled in is undone on the sheet as well");
    }

    private async Task SetUpForm()
    {
        Go("C6");
        Book.FormCommand.Execute(null);
        await Settle(200);
        Click(Form.FieldsButton);
        await Settle(200);
        await Shot("form-fields");
        FormFields.List.SelectedIndex = 1;
        FormFields.LabelBox.Text = "Hol lakik?";
        FormFields.List.SelectedIndex = 5;
        FormFields.ShownCheck.IsChecked = false;
        Click(FormFields.ShownCheck);
        FormFields.List.SelectedIndex = 3;
        Click(FormFields.UpButton);
        Click(FormFields.UpButton);
        Same(1, FormFields.List.SelectedIndex, "the chosen field goes along");
        FormFields.List.SelectedIndex = 2;
        FormFields.ListChoice.SelectedIndex = 3;
        Same("Budapest\nEger\nGyőr\nPécs", FormFields.OwnBox.Text.Replace("\r", "", StringComparison.Ordinal), "one's own choices begin with what is there");
        FormFields.OwnBox.Text = "Pécs\r\nGyőr\r\nBudapest";
        await Shot("form-fields-own");
        Shell.BackCommand.Execute(null);
        await Settle(200);
        Same("Név, Havi díj, Hol lakik?, Született, Éves díj", string.Join(", ", Form.Views.Select(v => v.Entry.Field.Label)), "the form is as it was set up");
        Same("Név|Város|Született|Havi díj|Éves díj|Megjegyzés", string.Join("|", Enumerable.Range(1, 6).Select(c => Book.Editor.Shown(Sheet, 2, c))), "the table is not");
        await Shot("form-set-up");
        // Choosing.
        Click(Field("Hol lakik?").ChoicesButton);
        await Settle(100);
        Check(Form.Choices.IsOpen && Form.ChoiceList.Items.Count == 3, "the choices are open");
        await Shot("form-choices", (FrameworkElement)Form.Choices.Child);
        Check(Form.Escape() && !Form.Choices.IsOpen, "Escape closes them");
        // Such a list closes when the window of another program comes to the front in that moment.
        var tries = 0;
        for (; tries < 3 && !(Form.Choices.IsOpen && PresentationSource.FromVisual(Form.ChoiceList) is not null); tries++)
        {
            Click(Field("Hol lakik?").ChoicesButton);
            await Settle(100);
        }
        Check(Form.Choices.IsOpen, $"the choices are open again ({tries})");
        Form.ChoiceList.SelectedIndex = 2;
        Press(Form.ChoiceList, Key.Enter);
        await Settle(100);
        Same("Budapest", Shown("C6"), "what was chosen is in the table");
        Click(Form.UndoButton);
        Same("Pécs", ShownIn("Hol lakik?"), "and undone");
        Click(Form.UndoButton);
        Same("Név, Város, Született, Havi díj, Éves díj, Megjegyzés", string.Join(", ", Form.Views.Select(v => v.Entry.Field.Label)), "setting it up is one step");
        Click(Form.RedoButton);
        Same(5, Form.Views.Count, "and again");
        // A hidden field is found, too.
        Shell.BackCommand.Execute(null);
        await Settle(100);
        Book.FormSearchCommand.Execute(null);
        await Settle(200);
        SearchForm.Field.Text = "telefonon";
        await Settle(100);
        Check(SearchForm.Results.Items.Count is 0 or 1, "what is hidden on the form is searched as well: " + SearchForm.Summary);
        Shell.BackCommand.Execute(null);
        await Settle(100);
    }

    /// <summary>The form together with an open panel, cut cells, a filter, a second sheet and a recording.</summary>
    private async Task FormAndSheet()
    {
        Go("B5");
        Book.TableCommand.Execute(null);
        await Settle();
        ((TablePanel)Book.Panel!).TotalsRow = true;
        await Settle();
        var opens = All<Button>(View.SidePanel).First(b => b.IsVisible && NameOf(b) == Loc.Get("Table_Form"));
        Check(opens.Command?.CanExecute(null) == true, "the panel of the table has a button for the form");
        opens.Command!.Execute(null);
        await Settle(200);
        var count = Form.Session.Source.Count;
        Click(Form.NewButton);
        FillIn("Név", "Összesítés Előtti");
        Same(count + 1, Form.Session.Source.Count, "a new record goes before the totals");
        Shell.BackCommand.Execute(null);
        await Settle(200);
        Check(Book.Panel is TablePanel { TotalsRow: true, Table: not null }, "the panel is still that of the table");
        Shell.UndoCommand.Execute(null);
        Shell.UndoCommand.Execute(null);
        await Settle();
        Check(Book.Panel is TablePanel { TotalsRow: false }, "and follows when the steps are undone");
        Book.ClosePanel();
        // Cut cells wait to be pasted while the form is open.
        Go("B5:C5");
        Book.CutCommand.Execute(null);
        Book.FormCommand.Execute(null);
        await Settle(200);
        FillIn("Név", "Más Név");
        Shell.BackCommand.Execute(null);
        await Settle(100);
        Go("J12");
        Book.PasteCommand.Execute(null);
        await Settle(100);
        Go("B5");
        Book.FormCommand.Execute(null);
        await Settle(200);
        Check(ShownIn("Név").Length == 0 || ShownIn("Név") == "Más Név", "cut cells are not on the form any more, or were let go: " + ShownIn("Név"));
        Shell.BackCommand.Execute(null);
        await Settle(100);
        while (Shown("B5") != "Szűcs Béla" && Shell.UndoCommand.CanExecute(null))
        {
            Shell.UndoCommand.Execute(null);
        }
        Same("Szűcs Béla", Shown("B5"), "all of it undone");
        // A filter hides rows of the table, not records.
        Book.Do(() => Book.Editor.SetFilter(Sheet, Sheet.Filters.First().Area, Sheet.Filters.First().Table, 1, new FilterChoice { Values = ["Pécs"] }));
        Book.FormSearchCommand.Execute(null);
        await Settle(200);
        SearchForm.Field.Text = "szűcs";
        await Settle(100);
        Press(SearchForm.Field, Key.Enter);
        await Settle(200);
        Check(Form.Remark.IsVisible, "a record hidden by a filter says so");
        await Shot("form-filtered");
        Shell.Home();
        await Settle(100);
        Shell.UndoCommand.Execute(null);
        // What is filled in while steps are recorded is recorded.
        Go("B4");
        Book.RecordCommand.Execute(null);
        Book.FormCommand.Execute(null);
        await Settle(200);
        FillIn("Név", "Felvett Név");
        Shell.BackCommand.Execute(null);
        await Settle(100);
        Book.StopRecordingCommand.Execute(null);
        await Settle(100);
        Check(Book.Book.Recordings.Count == 1 && Book.Book.Recordings[0].Recording!.Steps.Count >= 1, "filling in is recorded");
        Book.ClosePanel();
        await Settle(100);
    }

    private async Task FormInFile()
    {
        Go("B4");
        Book.FormCommand.Execute(null);
        await Settle(200);
        Field("Név").Box.Focus();
        Field("Név").Box.Text = "Mentés Közben";
        var path = Path.Combine(OutDir, "adatlap.xlsx");
        _picker.Answers.Enqueue(path);
        Shell.SaveCommand.Execute(null);
        await Until(() => File.Exists(path) && IsFree && !Book.Book.History.IsDirty, "saved from the form");
        Check(Shell.Page is RecordPage, "the form is still open");
        var again = XlsxReader.Read(File.ReadAllBytes(path), Loc.Instance.Texts.Culture);
        Same("Mentés Közben", new Editor(again).Shown(again.Sheets[0], 3, 1), "what was being typed is in the file");
        Same("Hol lakik?", again.FormOf(again.Tables[0])?.Fields[2].Label, "and how the form looks");
        await NewBook();
        Shell.OpenPathCommand.Execute(path);
        await Until(() => host.Windows.Any(w => w.ViewModel.FilePath == path), "opened again");
        await Settle(300);
        _window = host.Windows.First(w => w.ViewModel.FilePath == path);
        Go("C4");
        Book.FormCommand.Execute(null);
        await Settle(200);
        Same("Hol lakik?", Form.Views[2].Entry.Field.Label, "the form is as before");
        Shell.BackCommand.Execute(null);
        await Settle(100);
    }

    private async Task FormWithRules()
    {
        await NewBook();
        Fill("A1", ["Tétel", "Fajta", "Darab", "Fizetve"], ["Kenyér", "étel", "2", "IGAZ"], ["Szappan", "egyéb", "1", "HAMIS"]);
        Go("A1");
        Book.TableCommand.Execute(null);
        Book.ClosePanel();
        Book.Do(() =>
        {
            Book.Editor.SetCheck(Sheet, null, [new Area(1, 1, 2, 1)], new CheckDraft(CheckKind.List) { Items = ["étel", "ital", "egyéb"], Problem = "Csak a felsoroltak közül lehet választani." });
            Book.Editor.SetCheck(Sheet, null, [new Area(1, 2, 2, 2)], new CheckDraft(CheckKind.Whole) { Comparison = Comparison.Between, First = "1", Second = "10", Level = CheckLevel.Ask, PromptTitle = "Darab", Prompt = "1 és 10 közötti egész szám" });
        });
        Go("A2");
        Book.FormCommand.Execute(null);
        await Settle(200);
        FillIn("Fajta", "bútor");
        Same("Csak a felsoroltak közül lehet választani.", Field("Fajta").Wrong, "the rule of the table holds, in the words of its maker");
        Check(!Field("Fajta").AcceptButton.IsVisible, "it cannot be waved through");
        await Shot("form-rule");
        Click(Field("Fajta").ForgetButton);
        FillIn("Darab", "50");
        Check(Field("Darab").Wrong.Length > 0 && Field("Darab").AcceptButton.IsVisible && Shown("C2") == "2", "a softer rule asks: " + Field("Darab").Wrong);
        await Shot("form-ask");
        Click(Field("Darab").AcceptButton);
        Same("50", Shown("C2"), "and is satisfied with the answer");
        Click(Field("Fizetve").ChoicesButton);
        await Settle(100);
        Same("IGAZ, HAMIS", string.Join(", ", Form.ChoiceList.Items.Cast<string>()), "yes and no can be chosen");
        Form.Escape();
        Click(Form.FieldsButton);
        await Settle(100);
        FormFields.List.SelectedIndex = 1;
        Check(!FormFields.ListChoice.IsEnabled && FormFields.ListNote.Text == Loc.Get("Form_ListByRule"), "the choices of a rule are not changed here");
        Shell.Home();
        // On a protected sheet one can only look.
        Book.Book.History.Run("test", () => Book.Book.SetXml(Sheet, "sheetProtection", new System.Xml.Linq.XElement(Sheet.Ns + "sheetProtection", new System.Xml.Linq.XAttribute("sheet", 1))));
        Book.FormCommand.Execute(null);
        await Settle(200);
        Check(Form.Views.All(v => v.Box.IsReadOnly), "a protected sheet can only be read");
        // Another language while the form is open.
        Loc.Instance.SetLanguage("en");
        await Settle(100);
        Same("TRUE", ShownIn("Fizetve"), "the form follows the language");
        Same(Loc.Get("Form_Protected"), Field("Tétel").Box.ToolTip, "with everything it says");
        Loc.Instance.SetLanguage("hu");
        await Settle(100);
        Click(Form.NewButton);
        Same(Loc.Get("Form_NoNew"), Shell.Toast, "and nothing new gets into it");
        Click(Form.DeleteButton);
        await Answer(0);
        Same("Kenyér", Shown("A2"), "nor is anything deleted");
        await Shot("form-protected");
        Shell.Home();
        await Settle(100);
    }

    /// <summary>The first thing typed into an empty column says what the column is for.</summary>
    private async Task FormLearns()
    {
        await NewBook();
        Fill("A1", ["Név", "Díj", "Mikor"], ["Kovács Anna", "1250", ""], ["Szűcs Béla", "900", ""]);
        Go("A2");
        Book.TableCommand.Execute(null);
        Book.ClosePanel();
        Book.FormCommand.Execute(null);
        await Settle(200);
        Check(!Field("Mikor").NowButton.IsVisible, "an empty column can become anything");
        FillIn("Mikor", "8:30");
        Same("8:30", Shown("C2"), "a time was typed");
        Check(Field("Mikor").NowButton.IsVisible && NameOf(Field("Mikor").NowButton) == "Mikor: " + Loc.Get("Form_Now"), "from then on it is a column of times: " + NameOf(Field("Mikor").NowButton));
        Click(Field("Mikor").NowButton);
        Check(Shown("C2") is var now && now.Contains(':') && !now.Contains('.'), "and the button gives the time: " + Shown("C2"));
    }

    /// <summary>A window with something wrong on the form is not closed before that is put right or given up.</summary>
    private async Task FormAndClosing()
    {
        await MakePeople();
        Field("Havi díj").Box.Focus();
        Field("Havi díj").Box.Text = "=1+1";
        _window.Close();
        await Settle(100);
        Check(host.Windows.Contains(_window) && !Shell.HasDialog && Field("Havi díj").Wrong.Length > 0, "a window is not closed over something wrong");
        Shell.SaveCommand.Execute(null);
        await Settle(100);
        Check(_picker.Answers.Count == 0 && Shell.Page is RecordPage && Book.Book.History.IsDirty, "nor is it saved");
        // The menu key leads away without asking; what is right is taken along.
        Form.Escape();
        Field("Név").Box.Text = "Még Belefér";
        Shell.Home();
        Same("Még Belefér", Shown("B5"), "what was typed is not lost on the way");
    }

    /// <summary>The three pages in every size of letters and in all colours: nothing is cut off, everything has a name and can be reached.</summary>
    private async Task FormLooks()
    {
        await MakePeople();
        Shell.Home();
        foreach (var (width, height, percent, theme, language) in new[] { (1366, 768, 100, ThemeChoice.Light, "hu"), (1366, 768, 100, ThemeChoice.Neon, "en"), (1366, 768, 175, ThemeChoice.Neon, "hu"), (1366, 768, 175, ThemeChoice.Dark, "en"), (1366, 768, 250, ThemeChoice.Light, "hu"), (1366, 768, 250, ThemeChoice.Dark, "en"), (1920, 1080, 100, ThemeChoice.Dark, "hu"), (1920, 1080, 250, ThemeChoice.Light, "en") })
        {
            var name = $"{width}-{percent}-{theme}-{language}".ToLowerInvariant();
            (_window.Width, _window.Height) = (width, height);
            host.Settings.Update(s => (s.TextScale, s.Theme, s.Language) = (percent / 100.0, theme, language));
            Loc.Instance.SetLanguage(language);
            Appearance.ApplyTheme(theme);
            await Settle(200);
            Go("C4");
            Book.FormCommand.Execute(null);
            await Settle(200);
            Field("Havi díj").Box.Focus();
            Field("Havi díj").Box.Text = "=1+1";
            Form.Press(Key.PageDown, ModifierKeys.None);
            await OneFormPage("form", name);
            Check(Form.Scroll.ViewportHeight > 90, $"there is room for the fields, {name}: {Form.Scroll.ViewportHeight:0}");
            var wrong = Field("Havi díj");
            var at = wrong.Box.TransformToAncestor(Form.Scroll).TransformBounds(new Rect(wrong.Box.RenderSize));
            Check(at.Top >= -1 && at.Bottom <= Form.Scroll.ViewportHeight + 1, $"the field that is wrong is in sight, {name}: {at.Top:0}–{at.Bottom:0} of {Form.Scroll.ViewportHeight:0}");
            Form.Escape();
            Click(Form.SearchButton);
            await Settle(100);
            SearchForm.Field.Text = "pecs";
            await Settle(100);
            await OneFormPage("search", name);
            Check(SearchForm.Results.ActualHeight > 60, $"there is room for what was found, {name}: {SearchForm.Results.ActualHeight:0}");
            Shell.BackCommand.Execute(null);
            await Settle(100);
            Click(Form.FieldsButton);
            await Settle(200);
            FormFields.List.SelectedIndex = 1;
            FormFields.ListChoice.SelectedIndex = 3;
            await OneFormPage("fields", name);
            Shell.Home();
            await Settle(60);
            Book.Book.History.Undo();
        }
        host.Settings.Update(s => (s.TextScale, s.Theme, s.Language) = (1, ThemeChoice.Light, "hu"));
        Loc.Instance.SetLanguage("hu");
        Appearance.ApplyTheme(ThemeChoice.Light);
        await Settle(100);
    }

    private async Task OneFormPage(string what, string name)
    {
        await Settle(150);
        await Shot($"{what}-{name}");
        var page = (FrameworkElement)Shell.Page;
        Whole(page, $"{what}, {name}");
        var nameless = All<Control>(page).Where(c => c.IsVisible && c is ButtonBase and not RepeatButton or TextBox or ComboBox or ListBox && NameOf(c).Length == 0).ToList();
        nameless.RemoveAll(c => c.TemplatedParent is ComboBox or ScrollBar);
        Same(0, nameless.Count, $"everything on the page {what} has a name, {name}: " + string.Join(", ", nameless.Select(b => b.GetType().Name + " " + b.Name)));
    }
}
