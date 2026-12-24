// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Matrix.Common.Settings;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI;
using Matrix.Sheets.UI.Panels;
using Matrix.Sheets.UI.Writing;

namespace Matrix.App;

/// <summary>Writing macros, trying them, and what may go wrong with that.</summary>
internal sealed partial class UiTest
{
    private async Task Written()
    {
        await Part("writing a macro", MacroWriting);
        await Part("trying it", MacroTrying);
        await Part("macros and everything else", MacroMeetings);
        await Part("a macro without an end", MacroEndless);
        await Part("macros of strangers", MacroStrangers);
        await Part("looks of the editor", MacroEditorLooks);
    }

    private MacroPage Writing => (MacroPage)Shell.Page;

    private TextBox CodeText => Writing.Editor.Box;

    private async Task Write(string text, StoredRecording? stored = null)
    {
        Book.WriteMacro(stored);
        await Settle();
        CodeText.Text = text.Replace("\r\n", "\n").Replace("\n", "\r\n");
        await Settle(40);
    }

    /// <summary>Tries what is written, and waits until it is done.</summary>
    private async Task Try()
    {
        Check(Writing.Press(Key.F5, ModifierKeys.None), "F5 tries it");
        await Played();
    }

    private async Task MacroWriting()
    {
        await NewBook();
        Fill("A1", Takings);
        View.Ribbon.Show(5, remember: false);
        Book.NewMacroCommand.Execute(null);
        await Settle(200);
        Check(Shell.Page is MacroPage && Focused == CodeText, "the page is open, and the keyboard is in the text");
        await Shot("macro-new");
        Usable("the page for writing a macro");
        Check(Writing.Said is [var empty] && empty == Loc.Get("Macro_Empty"), "it says that nothing is there yet");
        // Typed as with the keyboard: the lines begin where they belong.
        void Letters(string text) => CodeText.SelectedText = text;
        void End() => CodeText.Select(CodeText.SelectionStart + CodeText.SelectionLength, 0);
        foreach (var line in new[] { "minden i 2-től 4-ig", "ha C{i} > 1000 akkor", "D{i} = \"sok\"", "különben", "D{i} = \"kevés\"", "vége", "vége" })
        {
            Letters(line);
            End();
            Press(CodeText, Key.Enter);
        }
        Same("minden i 2-től 4-ig\n  ha C{i} > 1000 akkor\n    D{i} = \"sok\"\n  különben\n    D{i} = \"kevés\"\n  vége\nvége\n", Writing.Editor.Text, "what stands inside is further to the right");
        Letters("    ");
        End();
        Press(CodeText, Key.Back);
        Check(Writing.Editor.Text.EndsWith("\n  ", StringComparison.Ordinal), "one step back takes away one level");
        Check(Writing.Press(Key.Z, ModifierKeys.Control) && !Writing.Editor.Text.EndsWith("\n  ", StringComparison.Ordinal) && Shell.Page is MacroPage && Shown("B2") == "Győr", "Ctrl+Z is about the text, not about the sheet");
        for (var i = 0; i < 60 && CodeText.CanUndo; i++)
        {
            Writing.Press(Key.Z, ModifierKeys.Control);
        }
        Check(Writing.Editor.Text.Length < 20 && Shown("B2") == "Győr" && Writing.Press(Key.Z, ModifierKeys.Control) && Shown("B2") == "Győr", "and never goes on with the sheet: " + Writing.Editor.Text);
        for (var i = 0; i < 60 && CodeText.CanRedo; i++)
        {
            Writing.Press(Key.Y, ModifierKeys.Control);
        }
        await Until(() => Writing.Said is [var good] && good == Loc.Get("Macro_Good"), "what is right is said to be so");
        await Shot("macro-written");

        // The coloured letters lie exactly over the real ones.
        var before = CodeText.Text;
        CodeText.Text = "ha őŰ1 = \"árvíztűrő tükörfúrógép\" akkor üzenet \"– „így” €\" // megjegyzés\r\n\tkettő\t\"há\trom\"\r\n" + new string('x', 700) + " = SZUM(A1:A5)";
        await Settle();
        for (var line = 0; line < 2; line++)
        {
            var text = CodeText.GetLineText(line).TrimEnd('\r', '\n');
            var worst = Enumerable.Range(0, text.Length + 1).Max(n => Math.Abs(Writing.Editor.LeftOf(line, n) - Writing.Editor.LeftOf(line, 0) - Writing.Editor.DrawnWidth(text[..n])));
            Check(worst < 0.6, $"the letters of line {line + 1} are where the caret thinks they are: {worst:0.00}");
        }
        await Shot("macro-letters", Writing.Editor);
        CodeText.Select(before.Length > 0 ? CodeText.Text.Length : 0, 0);
        CodeText.ScrollToHorizontalOffset(5000);
        await Shot("macro-long-line", Writing.Editor);
        CodeText.Text = before;

        // What is wrong.
        CodeText.Text = "D1 = SZUMM(C2:C4)\r\nD2 = 5\r\nha D2 > 3 akkor\r\nD3 = \"nem zárt";
        await Until(() => Writing.Said.Count == 3 && Writing.Said[0].Contains("SZUMM", StringComparison.Ordinal), "three mistakes are listed: " + string.Join(" | ", Writing.Said));
        Same("1. sor: Nincs ilyen függvény: SZUMM. Erre gondoltál: SZUM?", Writing.Said[0], "each with its line");
        await Settle();
        Same("0,2,3", string.Join(',', Writing.Editor.MarkedLines.Order()), "and marked in the text");
        await Shot("macro-mistakes");
        PressButton(All<Button>(Writing.Status).ElementAt(0));
        await Settle();
        Same("SZUMM", CodeText.SelectedText, "pressing one goes there");
        CodeText.SelectedText = "SZUM";
        await Settle(20);
        Check(!Writing.Editor.MarkedLines.Contains(0), "a line that is being changed is not marked any more");
        await Try();
        Check(Shell.Page is MacroPage && Shell.Toast == Loc.F("Macro_TryWrong", 3) && !Shell.HasDialog, "with mistakes it does not run: " + Shell.Toast);

        // From another program.
        var data = new DataObject();
        data.SetData(DataFormats.UnicodeText, "ha A1 = 1 akkor\n\tB1 = 2" + (char)0x202E + "\nvége");
        data.SetData(DataFormats.Rtf, @"{\rtf1 x}");
        var pasting = new DataObjectPastingEventArgs(data, false, DataFormats.UnicodeText);
        CodeText.RaiseEvent(pasting);
        Same("ha A1 = 1 akkor\r\n  B1 = 2 \r\nvége", pasting.DataObject.GetData(DataFormats.UnicodeText), "only plain text comes in, and nothing that cannot be seen");

        // The help.
        var help = All<ToggleButton>(Writing.HelpList).ToList();
        Same(MacroExamples.All.Count, help.Count, "every example is there");
        CodeText.Text = "";
        foreach (var one in help)
        {
            ((System.Windows.Automation.Provider.IToggleProvider)new System.Windows.Automation.Peers.ToggleButtonAutomationPeer(one)).Toggle();
            one.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }
        await Settle();
        var inserts = All<Button>(Writing.HelpList).Where(b => b.IsVisible).ToList();
        Same(help.Count, inserts.Count, "all of them can be opened");
        PressButton(inserts[2]);
        await Settle();
        Same(MacroExamples.All[2].Hungarian.Replace("\r", ""), Writing.Editor.Text, "an example is put in");
        CodeText.Select(CodeText.Text.IndexOf("közepes", StringComparison.Ordinal), 0);
        PressButton(inserts[0]);
        await Settle();
        Check(Writing.Editor.Text.Contains("E2 = \"közepes\"\n  // Két törtvonal", StringComparison.Ordinal), "below the line one is in, as far to the right");
        Writing.Press(Key.Z, ModifierKeys.Control);
        Same(MacroExamples.All[2].Hungarian.Replace("\r", ""), Writing.Editor.Text, "undone with one step");

        // The name, and leaving.
        var steps = Book.Book.History.Position;
        Writing.NameField.Text = "Osztályozás";
        Press((UIElement)_window.Content, Key.Escape);
        await Settle();
        Check(Shell.IsDocumentShown && Book.Book.Recordings is [{ Name: "Osztályozás", Macro.Language: "hu" }] && Book.Book.History.Position != steps, "leaving keeps it, with its name");
        Same("undo.keepMacro", Book.Book.History.UndoName, "it is a step of the history");
        Shell.UndoCommand.Execute(null);
        Same(0, Book.Book.Recordings.Count, "a single one, however often it was kept");
        Shell.RedoCommand.Execute(null);
        // A name that is taken does not cost what is written.
        await Write("üzenet \"szia\"");
        Writing.NameField.Text = "osztályozás";
        Shell.Back();
        Check(Shell.Toast?.StartsWith("Már van ilyen nevű", StringComparison.Ordinal) == true && Stored(1) is { Name: "Makró 1", Macro.Text: "üzenet \"szia\"" }, "a name that is taken is refused, the text is kept: " + Shell.Toast);
        // Nothing written, nothing kept.
        await Write("");
        Shell.Back();
        Same(2, Book.Book.Recordings.Count, "an empty one is not kept");
        // The list of all of them.
        Book.RecordingsCommand.Execute(null);
        await Settle();
        var list = (RecordingsPanel)Book.Panel!;
        Same("Makró, 8 sor|Szerkesztés|Futtatás", $"{list.Items[0].About}|{list.Items[0].OpenText}|{list.Items[0].PlayText}", "the list tells what it is");
        await Shot("macro-list");
        Usable("the panel with macros");
        list.OpenCommand.Execute(list.Items[0]);
        await Settle();
        Same("Osztályozás", Writing.NameField.Text, "opened from the list");
        Shell.Back();
        list.DeleteCommand.Execute(list.Items[1]);
        Same(Loc.Get("Macro_Deleted") + "|1", $"{Shell.Toast}|{Book.Book.Recordings.Count}", "deleted from the list");
        Book.ClosePanel();
    }

    private async Task MacroTrying()
    {
        await NewBook();
        Fill("A1", Takings);
        Go("C2:C4");
        const string Text = "minden c ebben: kijelölés\n  ha c > 1000 akkor formázd c félkövér, sárga háttér\nvége\nE1 = \"Összesen\"\nképlet E2 = SZUM(C2:C4)";
        await Write(Text);
        CodeText.Select(10, 0);
        var before = Seen("A1:F5");
        await Try();
        Check(Shell.IsDocumentShown && Book.IsTrial && View.TrialBar.IsVisible, "the sheet is shown, with the question whether to keep it");
        Same("Összesen|4500|True|False", $"{Shown("E1")}|{Shown("E2")}|{Sheet.BaseLook(1, 2).Bold}|{Sheet.BaseLook(2, 2).Bold}", "and what it has done");
        await Shot("macro-trial");
        Whole(View.TrialBar, "the question after a trial");
        View.NextPart(back: false);
        View.NextPart(back: true);
        View.NextPart(back: true);
        Book.EndTrialCommand.Execute(null);
        await Settle();
        Check(Shell.Page is MacroPage && !Book.IsTrial && before == Seen("A1:F5") && !Sheet.BaseLook(1, 2).Bold, "put back, everything is as before");
        Check(Writing.Editor.Text == Text && CodeText.SelectionStart == 10 && Focused == CodeText && CodeText.CanUndo, "and one goes on writing where one was");
        CodeText.AppendText("\r\nE3 = 1");
        await Try();
        Same("1", Shown("E3"), "tried again with something more");
        Book.KeepTrialCommand.Execute(null);
        await Settle();
        Check(!Book.IsTrial && !View.TrialBar.IsVisible && Shown("E2") == "4500", "kept, the question goes away: " + Shell.Toast);
        Shell.UndoCommand.Execute(null);
        Check(Shown("E2") == "" && Book.Book.Recordings.Count == 1, "one step back takes back all it has done, and leaves the macro");

        // Undone in the usual way instead, or something else done meanwhile.
        Book.WriteMacro(Stored(0));
        await Settle();
        await Try();
        Shell.UndoCommand.Execute(null);
        await Settle();
        Check(!Book.IsTrial && !View.TrialBar.IsVisible && Shown("E2") == "", "undone on the sheet, there is nothing to ask any more");
        Shell.RedoCommand.Execute(null);
        await Settle();
        Check(!View.TrialBar.IsVisible && Shown("E2") == "4500", "nor when it is done again");
        Shell.UndoCommand.Execute(null);
        Book.WriteMacro(Stored(0));
        await Settle();
        await Try();
        Go("H1");
        Type("más");
        await Settle();
        Check(!Book.IsTrial && Shown("H1") == "más" && Shown("E2") == "4500", "something else done on the sheet, the result stays");
        Shell.UndoCommand.Execute(null);
        Shell.UndoCommand.Execute(null);
        Book.WriteMacro(Stored(0));
        await Settle();
        await Try();
        Go("H1");
        View.Grid.Editor.Begin("félig", enterMode: true);
        Book.EndTrialCommand.Execute(null);
        await Settle();
        Check(Shell.IsDocumentShown && Shown("H1") == "félig" && Shown("E2") == "4500" && Shell.Toast == Loc.Get("Macro_TrialOver"), "what was being typed is not lost by going back");
        Shell.UndoCommand.Execute(null);
        Shell.UndoCommand.Execute(null);
        Same(before, Seen("A1:F5"), "everything is as it was");

        // It stops somewhere.
        await Write("F1 = 1\nlegyen x = 0\nha 5 / x > 1 akkor F2 = 5", Stored(0));
        await Try();
        Check(Shell.Page is MacroPage && !Shell.HasDialog && Writing.Said[0].StartsWith("3. sor: ", StringComparison.Ordinal) && Shown("F1") == "", "stopped by a mistake: the line is shown, nothing has changed: " + Writing.Said[0]);
        Same("2", string.Join(',', Writing.Editor.MarkedLines), "it is marked");
        await Shot("macro-failed");
        CodeText.Text = "üzenet \"Összesen: \" & SZUM(C2:C4) & \" Ft\"\r\nüzenet \"kész\"";
        await Try();
        Check(Shell.Page is MacroPage && Shell.Dialog?.Text == "Összesen: 4500 Ft\nkész", "messages are shown when it is done: " + Shell.Dialog?.Text);
        await Shot("macro-messages");
        await Answer(-1);
        Same(Loc.F("Macro_Nothing", Stored(0).Name), Shell.Toast, "and that nothing has changed");
        CodeText.Text = "";
        await Try();
        Same(Loc.Get("Macro_Empty"), Shell.Toast, "an empty one does nothing");
        CodeText.Text = "F1 = 1";

        // From a button on the sheet.
        PressButton(Writing.LayButton);
        await Settle();
        Check(Shell.IsDocumentShown && Book.PicturesOf(Sheet).Count == 1, "a button for it from the page");
        View.Grid.Press(MiddleOf(ButtonOn()), false, 1, ModifierKeys.None);
        View.Grid.Release(MiddleOf(ButtonOn()));
        await Played();
        Check(Shown("F1") == "1" && !Book.IsTrial && Shell.Toast == "„Makró 1” lefutott. Visszavonás: Ctrl+Z.", "pressed, it runs: " + Shell.Toast);
        Shell.UndoCommand.Execute(null);
        Book.ChoosePicture(ButtonOn());
        Book.ButtonStepsCommand.Execute(null);
        await Settle();
        Same("F1 = 1", Writing.Editor.Text, "and its text can be opened from the button");
        CodeText.Text = "F2 = 2\r\nha 1 / 0 akkor F1 = 1";
        Shell.Back();
        await PlayNow(0);
        Check(Shell.Dialog?.Title == Loc.Get("Macro_FailedTitle") && Shown("F2") == "", "run from the sheet it tells what went wrong");
        await Shot("macro-failed-dialog");
        await Answer(0);
        await Settle();
        Check(Shell.Page is MacroPage && CodeText.SelectedText.Length > 0, "and shows the line");
        CodeText.Text = "bla bla";
        Shell.Back();
        await PlayNow(0);
        Same(Loc.Get("Macro_WrongTitle"), Shell.Dialog?.Title, "one with mistakes is not started");
        await Answer(-1);
        // Not while recording.
        Book.RecordCommand.Execute(null);
        Check(!Book.NewMacroCommand.CanExecute(null), "while recording none can be written");
        Book.OpenStored(Stored(0).Id);
        Check(Shell.IsDocumentShown && Shell.Toast == Loc.Get("Macro_WhileRecording"), "nor opened");
        Book.DropRecordingCommand.Execute(null);
        await Settle();
    }

    /// <summary>Cut cells, open panels, other sheets, saving and closing.</summary>
    private async Task MacroMeetings()
    {
        await NewBook();
        Fill("A1", Takings);
        // Cells that are cut out wait to be put somewhere, while the macro moves everything.
        await Write("új sor 1\nA1 = \"új\"");
        Shell.Back();
        Go("B2:B3");
        Book.CutCommand.Execute(null);
        Check(Book.CopiedArea is not null, "cells are cut out");
        await PlayNow(0);
        Check(Book.CopiedArea is null && Shown("B3") == "Győr" && Shown("A1") == "új", "a macro ends that; the cells are still there");
        Go("F1");
        Book.PasteCommand.Execute(null);
        await Settle();
        Check(Shown("B3") == "Győr" && host.UnexpectedErrors == 0, "pasting afterwards takes nothing away");
        while (Shell.UndoCommand.CanExecute(null) && Book.Book.History.UndoName != "undo.keepMacro")
        {
            Shell.UndoCommand.Execute(null);
        }
        Same("Nap|Győr", $"{Shown("A1")}|{Shown("B2")}", "all undone");

        // A sheet that is deleted while it is shown, with a panel about it.
        var first = Sheet;
        var second = AddSheet();
        Fill("A1", ["a", "b"], ["1", "2"]);
        Go("A1:B2");
        Book.RulesCommand.Execute(null);
        await Settle();
        await Write($"töröld a lapot \"{second.Name}\"\nA1 = \"itt\"");
        await Try();
        Check(Book.IsTrial && Sheet == first && Book.Book.Sheets.Count == 1 && Shown("A1") == "itt", "the sheet in front may be deleted by it");
        Book.EndTrialCommand.Execute(null);
        await Settle();
        Shell.Back();
        await Settle();
        Check(Sheet == second && Shown("B2") == "2" && Book.Panel is RulePanel && host.UnexpectedErrors == 0, $"put back, the same sheet is shown as before, with its panel: {Sheet.Name}, {Shown("B2")}, {Book.Panel?.GetType().Name}");
        Book.TableCommand.Execute(null);
        await Settle();
        Book.TableCommand.Execute(null);
        await Settle();
        var panel = Book.Panel?.GetType().Name;
        await PlayNow(1);
        Check(Book.Book.Sheets.Count == 1 && host.UnexpectedErrors == 0, $"the same with the panel of a table ({panel}, then {Book.Panel?.GetType().Name})");
        Shell.UndoCommand.Execute(null);
        await Settle();
        Book.ClosePanel();
        Book.Show(first);
        Go("A2");
        View.Grid.Editor.Begin("félbe", enterMode: true);
        await PlayNow(0);
        Check(Shown("A3") == "félbe" && Shown("A1") == "új", "what is being typed is entered before it runs");
        Shell.UndoCommand.Execute(null);
        Shell.UndoCommand.Execute(null);

        // Saving while the page is open takes along what is written there.
        Book.WriteMacro(Stored(0));
        await Settle();
        CodeText.Text = "A1 = \"mentve\"";
        var path = Path.Combine(OutDir, "makro.xlsx");
        File.Delete(path);
        _picker.Answers.Enqueue(path);
        Shell.SaveAsCommand.Execute(null);
        await Until(() => File.Exists(path) && IsFree, "saved from the page");
        Check(Shell.Page is MacroPage && !Book.Book.History.IsDirty, "the page stays open");
        CodeText.Text = "A1 = \"utána\"";
        var old = _window;
        _window.Close();
        await Settle();
        Check(Shell.HasDialog && Book.Book.History.IsDirty, "closing the window with something new written asks about saving");
        await Shot("macro-closing");
        await Answer(-1);
        Check(host.Windows.Contains(old) && Writing.Editor.Text == "A1 = \"utána\"", "not closed after all, it is there");
        Writing.Keep();
        Check(Book.RecoveryCopy(default).Content() is { } copy && XlsxReader.Read(copy, Loc.Instance.Texts.Culture).Recordings[0].Macro?.Text == "A1 = \"utána\"", "it is in the copy that is kept for the worst case");
        Shell.Back();
        await NewBook();
        await Shell.OpenAsync(path);
        await Settle(300);
        Same("A1 = \"mentve\"", Stored(0).Macro?.Text, "in the file is what was written when it was saved");
        await PlayNow(0);
        Check(!Shell.HasDialog && Shown("A1") == "mentve", "and as it was written here, it runs without a question");
        // A file of plain text has no place for a macro.
        await NewBook();
        Type("1");
        await Write("A1 = 2");
        Shell.Back();
        var plain = Path.Combine(OutDir, "makro.csv");
        File.Delete(plain);
        _picker.Answers.Enqueue(plain);
        Shell.SaveAsCommand.Execute(null);
        await Until(() => Shell.HasDialog, "it says that the macro would be lost");
        Same(Loc.Get("Concern_CsvTitle"), Shell.Dialog?.Title, "before saving as text");
        await Answer(-1);
        await Settle();
        Check(!File.Exists(plain) && Book.Book.Recordings.Count == 1, "not wanted: nothing is written");
        // In English.
        Loc.Instance.SetLanguage("en");
        await Write("for i = 1 to 3\n  H{i} = SUM(1, i)\nend");
        await Try();
        Check(Shown("H3") == "4" && Book.Book.Recordings[^1] is { Name: "Macro 1", Macro.Language: "en" }, "in English it is written the English way");
        await Shot("macro-trial-english");
        Book.EndTrialCommand.Execute(null);
        await Settle(200);
        await Shot("macro-english");
        Shell.Back();
        Loc.Instance.SetLanguage("hu");
        await Settle();
    }

    private async Task MacroEndless()
    {
        await NewBook();
        Type("itt");
        await Write("legyen n = 0\namíg 1 = 1\n  n = n + 1\n  A{MARADÉK(n; 50) + 1} = n\nvége");
        var before = Book.Book.History.Position;
        Writing.Press(Key.F5, ModifierKeys.None);
        await Until(() => Shell is { IsBusy: true, CanStop: true }, "it says that it is busy, and can be stopped");
        await Task.Delay(400);
        SavePng(Seen((FrameworkElement?)null), Path.Combine(OutDir, $"{++_shot:D2}-macro-busy.png"));
        Press((UIElement)_window.Content, Key.Escape);
        await Played();
        Check(Shell.Page is MacroPage && Shell.Toast == Loc.Get("Macro_Stopped") && Shown("A1") == "itt", "Esc stops it, and nothing is left of it");
        Writing.Press(Key.F5, ModifierKeys.None);
        await Until(() => Shell.CanStop, "started again");
        PressButton(All<Button>(_window).First(b => b.Name == "StopButton"));
        await Played();
        Check(Shown("A1") == "itt" && Shell.Page is MacroPage && !Book.Book.History.IsRunning, "so does the button");
        Shell.Back();
        Same("undo.keepMacro", Book.Book.History.UndoName, "the history knows nothing of it");
        // Within one step as well: a calculation that takes long.
        await Write("A1 = SZORZATÖSSZEG(SORSZÁMLISTA(3000; 3000) * SORSZÁMLISTA(3000; 3000))", Stored(0));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        await Try();
        Check(watch.Elapsed.TotalSeconds < 40 && host.UnexpectedErrors == 0, $"a very large calculation ends in {watch.ElapsedMilliseconds} ms: {(Shell.Page is MacroPage p ? p.Said[0] : "done")}");
        if (Shell.Page is MacroPage)
        {
            Shell.Back();
        }
        Check(before != 0 && !Book.Book.History.IsRunning, "one can go on");
    }

    private async Task MacroStrangers()
    {
        // Written somewhere else.
        var path = Path.Combine(OutDir, "idegen.xlsx");
        var book = Workbook.Create(Loc.Instance.Texts.Culture, "Munka1");
        var sheet = book.Sheets[0];
        var editor = new Editor(book);
        editor.KeepMacro(new Macro("m1", "Kedves makró", "hu", "A1 = \"megtörtént\""), sheet);
        editor.KeepMacro(new Macro("m2", "Kíváncsi", "hu", "A1 = WEBSZOLGÁLTATÁS(\"http://example.invalid/\" & B1)"), sheet);
        await File.WriteAllBytesAsync(path, XlsxWriter.Write(book, XlsxKind.Workbook, sheet));
        await NewBook();
        await Shell.OpenAsync(path);
        await Settle(300);
        var known = Book.SheetsModule.Settings.KnownRecordings;
        await PlayNow(0);
        Check(Shell.Dialog?.Title == Loc.Get("Macro_AskTitle") && Shown("A1") == "", "a macro from elsewhere is asked about");
        await Shot("macro-ask");
        await Answer(-1);
        Check(Shown("A1") == "" && !Book.Book.History.IsDirty && Shell.IsDocumentShown, "not wanted: nothing happens");
        await PlayNow(0);
        await Answer(1);
        await Settle();
        Check(Shell.Page is MacroPage && Writing.Editor.Text == "A1 = \"megtörtént\"" && Shown("A1") == "", "its text can be looked at first");
        await Try();
        Check(Shell.Dialog?.Title == Loc.Get("Macro_AskTitle") && Shell.Dialog.Choices.Count == 1, "trying it asks as well");
        await Answer(-1);
        CodeText.AppendText("\r\nA2 = 2");
        var count = known.Count;
        await Try();
        Check(Shell.HasDialog && Shown("A2") == "" && known.Count == count, "changed a little it is still a stranger's");
        await Answer(0);
        await Played();
        Check(Shown("A2") == "2" && Book.IsTrial, "agreed to, it runs");
        Book.EndTrialCommand.Execute(null);
        await Settle();
        CodeText.AppendText("\r\nA3 = 3");
        await Try();
        Check(!Shell.HasDialog && Shown("A3") == "3", "and what is written from then on is known");
        Book.KeepTrialCommand.Execute(null);
        // One that would call out is not even started.
        await PlayNow(1);
        Check(Shell.Dialog?.Title == Loc.Get("Macro_WrongTitle") && Shell.Dialog.Text.Contains("WEBSZOLGÁLTATÁS", StringComparison.Ordinal), "one that wants to reach out is told, not run: " + Shell.Dialog?.Text);
        await Shot("macro-outside");
        await Answer(-1);
        // The user's own macro that plays a recording somebody else has made.
        var strange = new Recorder(Book.Editor, Sheet, default);
        Type("lépés");
        var recording = strange.ToRecording("Idegen felvétel")!;
        strange.Dispose();
        Shell.UndoCommand.Execute(null);
        Book.Editor.KeepRecording(recording, Sheet);
        await Write("lejátszd \"Idegen felvétel\"");
        await Try();
        Check(Shell.Dialog?.Title == Loc.Get("Macro_AskTitle"), "a recording somebody else has made is asked about when a macro plays it");
        await Answer(-1);
        Shell.Back();
        Check(known.Count < 60, $"only what is needed is remembered: {known.Count}");
    }

    private async Task MacroEditorLooks()
    {
        await NewBook();
        Fill("A1", Takings);
        const string Text = "// Színes lista\nlegyen határ = 1000\nminden i 2-től UTOLSÓSOR(C:C)-ig\n  ha C{i} > határ akkor\n    formázd A{i}:C{i} félkövér, sárga háttér\n  különben ha C{i} = \"\" akkor\n    C{i} = 0\n  vége\nvége\nE1 = \"Összesen\"\nképlet E2 = SZUM(C2:C4) * 1,27\nüzenet \"Kész: \" & 'Munka1'!E2";
        await Write(Text);
        Shell.Back();
        foreach (var (theme, percent) in new[] { (ThemeChoice.Light, 100), (ThemeChoice.Light, 250), (ThemeChoice.Dark, 100), (ThemeChoice.Dark, 250), (ThemeChoice.Neon, 100), (ThemeChoice.Neon, 175) })
        {
            host.Settings.Update(s => (s.Theme, s.TextScale) = (theme, percent / 100.0));
            Appearance.ApplyTheme(theme);
            var name = $"{theme}-{percent}".ToLowerInvariant();
            await Settle(250);
            Book.WriteMacro(Stored(0));
            await Settle(300);
            await Shot($"macro-page-{name}");
            Whole(Writing, "the page of a macro, " + name);
            Check(!Writing.Editor.IsVisible || Writing.Editor.ActualHeight > 90, $"there is room to write, {name}: {Writing.Editor.ActualHeight:0}");
            Writing.Press(Key.F1, ModifierKeys.None);
            await Settle();
            if (!Writing.Help.IsVisible)
            {
                Writing.Press(Key.F1, ModifierKeys.None);
                await Settle();
            }
            var open = All<ToggleButton>(Writing.HelpList).ElementAt(3);
            ((System.Windows.Automation.Provider.IToggleProvider)new System.Windows.Automation.Peers.ToggleButtonAutomationPeer(open)).Toggle();
            open.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            await Settle(200);
            await Shot($"macro-help-{name}");
            Whole(Writing, "the help, " + name);
            Check(Writing.Help.ActualHeight > 90, $"the help has room, {name}: {Writing.Help.ActualHeight:0}");
            var text = CodeText.Text;
            CodeText.Text = text + "\r\nha E1 = 1 akkor\r\nszeretném tudni";
            Writing.Press(Key.F1, ModifierKeys.None);
            await Until(() => Writing.Said.Count == 2, "mistakes are listed, " + name);
            Writing.Editor.GoTo(13, 0, 0);
            await Shot($"macro-mistakes-{name}");
            Whole(Writing, "the mistakes, " + name);
            CodeText.Text = text;
            await Try();
            await Answer(-1);
            await Settle();
            await Shot($"macro-trial-{name}");
            Whole(View.TrialBar, "the question after a trial, " + name);
            Check(View.EndTrial.IsVisible && View.KeepTrial.IsVisible && View.Grid.ActualHeight > 80, $"the sheet has room beside it, {name}: {View.Grid.ActualHeight:0}");
            Book.EndTrialCommand.Execute(null);
            await Settle();
            Shell.Back();
            await Settle();
        }
        host.Settings.Update(s => (s.Theme, s.TextScale) = (ThemeChoice.Light, 1));
        Appearance.ApplyTheme(ThemeChoice.Light);
        await Settle();
    }
}
