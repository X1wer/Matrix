// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI.Panels;
using Matrix.Shell;
using Matrix.Shell.Localization;

namespace Matrix.App;

/// <summary>What the review at the end of the work has found in the window: each of these went wrong once.</summary>
internal sealed partial class UiTest
{
    private async Task FinalReview()
    {
        await Part("typing goes on after the help", TypingGoesOn);
        await Part("a wrong entry comes forward", WrongEntryComesForward);
        await Part("pressed twice", PressedTwice);
        await Part("where the keyboard is", KeyboardStays);
        await Part("panels remember", PanelsRemember);
        await Part("forms keep to themselves", FormsKeepToThemselves);
        await Part("interrupted", Interrupted);
        await Part("said aloud", SaidAloud);
        await Part("hidden rows", HiddenRowsStay);
    }

    private TextBox CellBox => View.Grid.Editor.Box;

    private async Task TypingGoesOn()
    {
        await NewBook();
        Fill("A1", ["5"], ["6"]);
        Go("C1");
        View.Grid.Editor.Begin("=SZUM(A1", enterMode: true);
        Shell.HelpCommand.Execute(null);
        await Settle(200);
        Check(Shell.IsHelpShown && View.Grid.Editor.Session is not null, "the help comes in front of a formula that is not finished");
        Shell.BackCommand.Execute(null);
        await Settle(200);
        Check(Shell.IsDocumentShown && ReferenceEquals(Focused, CellBox), "and back again one goes on typing: " + Focused);
        CellBox.AppendText(";A2)");
        Press(CellBox, Key.Enter);
        await Settle();
        Same("11", Shown("C1"), "the formula is whole");
        Go("C2");
        View.Grid.Editor.Begin("7", enterMode: true);
        Shell.MenuCommand.Execute(null);
        await Settle(200);
        Shell.BackCommand.Execute(null);
        await Settle(200);
        Check(View.Grid.Editor.Session is null ? Shown("C2") == "7" : ReferenceEquals(Focused, CellBox), "the menu does not take the keyboard away, either");
        View.Grid.Editor.Finish();
    }

    private async Task WrongEntryComesForward()
    {
        await NewBook();
        Fill("A1", ["5"]);
        Go("C1");
        View.Grid.Editor.Begin("=A1+*", enterMode: true);
        Shell.MenuCommand.Execute(null);
        await Settle(200);
        if (View.Grid.Editor.Session is not null)
        {
            Shell.SaveCommand.Execute(null);
            await Settle(200);
            Check(Shell.IsDocumentShown, "what cannot be saved yet comes forward");
            Same(Loc.Get("Finish_First"), Shell.Toast, "and the reason is told");
        }
        View.Grid.Editor.Cancel();

        // The same with a field of a form behind the help.
        await MakeShop();
        Go("C3");
        Book.Do(() => Book.Editor.SetCheck(Sheet, null, [new Area(2, 4, 6, 4)], new Sheets.Editing.CheckDraft(CheckKind.Whole) { Comparison = Comparison.AtLeast, First = "0", Level = CheckLevel.Stop }));
        Book.FormCommand.Execute(null);
        await Settle(200);
        Field("Összeg").Box.Text = "sok";
        Shell.HelpCommand.Execute(null);
        await Settle(200);
        Shell.SaveCommand.Execute(null);
        await Settle(200);
        Check(!Shell.IsHelpShown && Shell.Page is Matrix.Shell.Forms.RecordPage, "a form with a wrong field comes forward");
        Check(!Shell.HasDialog && Book.Book.History.IsDirty, "nothing was saved");
        if (Shell.Page is Matrix.Shell.Forms.RecordPage)
        {
            Form.Escape();
            Field("Összeg").Entry.Forget();
            Shell.BackCommand.Execute(null);
            await Settle();
        }
        Shell.Home();
    }

    private Button FirstChoice => All<Button>((DependencyObject)_window.FindName("DialogChoices")).First(b => b.IsVisible);

    private static bool PressMouse(UIElement on)
    {
        var e = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Mouse.PreviewMouseDownEvent };
        on.RaiseEvent(e);
        return !e.Handled;
    }

    private async Task PressedTwice()
    {
        await NewBook();
        var asked = Shell.AskAsync("Kérdés", "Mi legyen?", ["Ez", "Az"]);
        await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Loaded);
        Check(_window.IsTooSoon && !PressMouse(FirstChoice), "the second half of a double click does not answer a question nobody has read");
        Press(FirstChoice, Key.Enter);
        Check(Shell.HasDialog && !asked.IsCompleted, "nor does a key pressed twice");
        await Task.Delay(500);
        Check(PressMouse(FirstChoice), "a moment later it is an answer");
        Press(FirstChoice, Key.Enter);
        Same(0, await asked, "the one that was given");
        // What somebody else has made: the keyboard does not start on "run it".
        await OpenVba("vba-run.xlsm");
        await PressOnSheet("Összesítés");
        await Settle(200);
        Check(Shell.HasDialog && Focused is Button { IsVisible: true } button && !ReferenceEquals(button, FirstChoice), "one key too many is no agreement: " + (Focused is Button b ? NameOf(b) : Focused));
        await Shot("final-consent");
        await Answer(-1);
    }

    private async Task KeyboardStays()
    {
        await NewBook();
        Book.NewMacroCommand.Execute(null);
        await Settle(200);
        Writing.Code.Box.Focus();
        var asked = Shell.AskAsync("Kérdés", "Mi legyen?", ["Ez"]);
        await Settle(200);
        Check(!ReferenceEquals(Focused, Writing.Code.Box), "a question takes the keyboard");
        await Answer(-1);
        await asked;
        await Settle(200);
        Check(ReferenceEquals(Focused, Writing.Code.Box), "and gives it back to the page it was asked on: " + Focused);
        Shell.Home();
        await Settle();

        // The bar above the sheet goes, with the button that was pressed.
        Fill("A1", ["1"]);
        Book.RecordCommand.Execute(null);
        await Settle(200);
        var drop = All<Button>(View).First(b => b.IsVisible && b.Command == Book.DropRecordingCommand);
        drop.Focus();
        PressButton(drop);
        await Settle(300);
        if (Shell.HasDialog)
        {
            await Answer(0);
            await Settle(300);
        }
        Check(!Book.IsRecording && ReferenceEquals(Focused, View.Grid), "when a bar goes away, the keyboard goes back to the sheet: " + Focused);

        // Closing is begun, and the user stays after all.
        Book.RecordCommand.Execute(null);
        await Settle();
        Type("5");
        var closes = Shell.MayCloseAsync();
        await Answer(-1);
        Check(!await closes && !Book.IsRecording, "a recording ends when the window is about to be closed");
        Check(Book.Book.Recordings.Count == 1 && Shell.Toast == Loc.F("Record_ClosedKept", Book.Book.Recordings[0].Name), "and that is told when it stays open: " + Shell.Toast);

        // Escape first closes an open list.
        await MakeShop();
        Go("C3");
        Book.FormCommand.Execute(null);
        await Settle(200);
        PressButton(Form.FieldsButton);
        await Settle(200);
        FormFields.List.SelectedIndex = 0;
        FormFields.List.SelectedIndex = 1;
        FormFields.LabelBox.Focus();
        FormFields.LabelBox.Undo();
        Same("Vevő", FormFields.LabelBox.Text, "undo in a field does not bring in what stood there for another one");
        FormFields.ListChoice.Focus();
        FormFields.ListChoice.IsDropDownOpen = true;
        await Settle(100);
        Press(FormFields.ListChoice, Key.Escape);
        await Settle(100);
        Check(Shell.Page is Matrix.Shell.Forms.FieldsPage && !FormFields.ListChoice.IsDropDownOpen, "Escape closes the list, not the page");
        Shell.Home();
        await Settle();
    }

    private async Task PanelsRemember()
    {
        await MakeShop();
        Go("C4");
        Book.QueryCommand.Execute(null);
        await Settle(300);
        Asking.AddCommand.Execute(null);
        Asking.Conditions[1].Field = Asking.Conditions[1].Fields.First(f => f.Text == "Összeg");
        Asking.Conditions[1].Value = "1000";
        Asking.Columns[0].IsOn = false;
        Book.Show(Buyers);
        Go("B2");
        await Settle(300);
        Same(1, Asking.Conditions.Count, "another table has its own question");
        Book.Show(Bills);
        Go("C4");
        await Settle(300);
        Check(Asking.Conditions.Count == 2 && Asking.Conditions[1].Value == "1000" && !Asking.Columns[0].IsOn, "back again, the question is as it was");
        Book.ClosePanel();

        await NewBook();
        Fill("A1", ["Hó", "Bolt", "Összeg"], ["január", "Piac", "4000"], ["február", "Vízmű", "6000"], ["március", "Piac", "3500"]);
        Go("A1");
        Book.PivotCommand.Execute(null);
        await Settle(300);
        PivotPanel.LargestFirst = !PivotPanel.LargestFirst;
        var plan = PivotPanel.Plan;
        Go("J20");
        await Settle(200);
        Go("B2");
        await Settle(200);
        Same(plan.ToString(), PivotPanel.Plan.ToString(), "a click beside the list does not undo the arrangement");
        Check(ReferenceEquals(plan, PivotPanel.Plan), "it is the very same");
        Book.ClosePanel();
    }

    private async Task FormsKeepToThemselves()
    {
        await MakeShop();
        Book.Do(() => Book.Editor.SetLink(Book.Book.FindTable("Számlák")!, 1, Book.Book.FindTable("Vevők")!, 0));
        Go("C3");
        Book.FormCommand.Execute(null);
        await Settle(200);
        Field("Összeg").Box.Focus();
        Field("Összeg").Box.Text = "777";
        PressButton(Field("Vevő").OpenButton);
        await Settle(300);
        Check(Form.Session.Source.Name == "Vevők" && !Form.UndoButton.IsEnabled, "on the customer's form there is nothing to take back yet");
        Same(777.0, Bills.ValueAt(2, 4).Number, "the amount stands");
        Shell.Home();
        await Settle();
    }

    private async Task Interrupted()
    {
        await OpenVba("vba-run.xlsm");
        Go("J30");
        Type("fontos");
        Go("A1");
        View.Grid.BringIntoView(0, 0);
        await Settle();
        await PressOnSheet("Összesítés");
        await Settle(200);
        await Answer(0);
        await Asked(From("Összesít"), "the macro waits for an answer");
        var changed = Shown("A5");
        // Windows is being shut down.
        ((IDocument)Book).Interrupt();
        Shell.KeepForRecovery(force: true);
        // (What this very program keeps is offered to the next one only.)
        var kept = Directory.Exists(host.Paths.RecoveryDir) ? Directory.GetFiles(host.Paths.RecoveryDir, "*.xls?") : [];
        Check(changed == "Összesen" && Shown("A5") != "Összesen", "what the macro has done is taken back: " + changed);
        Check(kept.Any(k => XlsxReader.Read(File.ReadAllBytes(k), Book.Book.Culture).Sheets.Any(s => s.ValueAt(29, 9) is { IsText: true, Text: "fontos" })), $"and the user's own work is kept for the next start ({kept.Length})");
        await Answer(-1);
        await Settle(300);
        Check(!Shell.HasDialog && Shown("A5") != "Összesen" && Shown("J30") == "fontos", "an answer after that changes nothing");
        Type("még megy");
        Check(Book.Book.History.CanUndo, "and one can go on working");
    }

    /// <summary>What a filter hides is not touched by the buttons and keys, either.</summary>
    private async Task HiddenRowsStay()
    {
        await NewBook();
        Fill("A1", ["Fajta", "Ár"], ["alma", "1"], ["körte", "2"], ["alma", "3"], ["körte", "4"], ["alma", "5"]);
        Go("A1");
        Book.ToggleFilterCommand.Execute(null);
        Book.Do(() => Book.Editor.SetFilter(Sheet, Sheet.FilterArea!.Value, null, 0, new Sheets.Editing.FilterChoice { Values = ["alma"] }));
        Go("B4");
        Book.FillDownCommand.Execute(null);
        Same("1", Shown("B4"), "Ctrl+D takes what is to be seen above");
        Go("B2:B6");
        Press(View.Grid, Key.Delete);
        await Settle();
        Same("|2||4|", string.Join("|", Enumerable.Range(2, 5).Select(r => Shown("B" + r))), "Delete leaves the hidden rows alone");
        Book.DeleteRowsCommand.Execute(null);
        await Settle();
        Book.ShowAllCommand.Execute(null);
        await Settle();
        Same("Fajta|körte|körte|", string.Join("|", Enumerable.Range(1, 4).Select(r => Shown("A" + r))), "and so does deleting rows");
        await Shot("final-filter");
    }

    private async Task SaidAloud()
    {
        await NewBook();
        Shell.ShowToast("Próbaüzenet");
        await Settle(100);
        Same("Próbaüzenet", Live.LastTold, "a message is told to screen readers");
        Go("A1");
        Book.FindCommand.Execute(null);
        await Settle(100);
        Shell.ShowToast("Másik üzenet");
        await Settle(100);
        Same("Másik üzenet", Live.LastTold, "each new one");
        Book.ClosePanel();
    }
}
