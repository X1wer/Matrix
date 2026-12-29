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

namespace Matrix.App;

/// <summary>Recording steps, playing them, and buttons on the sheet.</summary>
internal sealed partial class UiTest
{
    private async Task Macros()
    {
        await Part("recording", MacroRecording);
        await Part("its steps", MacroSteps);
        await Part("buttons on the sheet", MacroButtons);
        await Part("what goes wrong", MacroTroubles);
    }

    private async Task MoreMacros()
    {
        await Part("stopping it", MacroStopping);
        await Part("recordings of strangers", MacroForeign);
        await Part("closing while recording", MacroClosing);
        await Part("looks of recordings", MacroLooks);
    }

    private static readonly object[][] Takings = [["Nap", "Bolt", "Bevétel"], ["hétfő", "Győr", "1200"], ["kedd", "Pécs", "800"], ["szerda", "Győr", "2500"]];

    private RecordingPanel StepsPanel => (RecordingPanel)Book.Panel!;

    private double WidthOfColumn(int col) => Sheet.ColumnAt(col)?.Width ?? Sheet.DefaultColWidth;

    private StoredRecording Stored(int n) => Book.Book.Recordings[n];

    /// <summary>A play has come to its end: nothing is busy any more.</summary>
    private async Task Played()
    {
        await Until(() => !Shell.IsBusy, "it has come to its end");
        await Settle(80);
    }

    private async Task PlayNow(int n)
    {
        Book.PlayCommand.Execute(Stored(n));
        await Played();
    }

    /// <summary>A small recording: a header and a sum beside the list.</summary>
    private async Task RecordSum()
    {
        Go("E1");
        Book.RecordCommand.Execute(null);
        Type("Összesen");
        Type("=SZUM(C2:C4)");
        Go("E1");
        Book.BoldCommand.Execute(null);
        Book.StopRecordingCommand.Execute(null);
        await Settle();
    }

    private async Task MacroRecording()
    {
        await NewBook();
        Fill("A1", Takings);
        View.Ribbon.Show(5, remember: false);
        Check(!View.RecordBar.IsVisible && !Book.StopRecordingCommand.CanExecute(null), "nothing is recorded yet");
        await Shot("record-tab");
        Go("E1");
        Book.RecordCommand.Execute(null);
        await Settle();
        Check(View.RecordBar.IsVisible && Book.IsRecording && !Book.RecordCommand.CanExecute(null), "a bar says that everything is recorded");
        Same("Felvétel folyik – 0 lépés|Csináld végig, amit meg szeretnél ismételni, aztán nyomd meg a Vége gombot.", $"{Book.RecordText}|{Book.RecordLast}", "and what to do");
        await Shot("record-begun");
        Type("Összesen");
        Type("=SZUM(C2:C4)");
        Same("Felvétel folyik – 2 lépés|Beírás: =SZUM(C2:C4)", $"{Book.RecordText}|{Book.RecordLast}", "what was typed is recorded");
        Go("E1:E2");
        Book.BoldCommand.Execute(null);
        Book.ItalicCommand.Execute(null);
        Same("Formázás: dőlt", Book.RecordLast, "and what was pressed");
        Shell.UndoCommand.Execute(null);
        Same("Felvétel folyik – 3 lépés|Formázás: félkövér", $"{Book.RecordText}|{Book.RecordLast}", "what is taken back is not in it");
        // Cut and pasted, the way with two halves.
        Go("E1:E2");
        Book.CutCommand.Execute(null);
        Go("G1");
        Book.PasteCommand.Execute(null);
        Same("Áthelyezés innen: E1:E2", Book.RecordLast, "moving cells is one step");
        await Shot("recording");
        // What is still being typed belongs to it.
        Go("G3");
        View.Grid.Editor.Begin("vége", enterMode: true);
        Book.StopRecordingCommand.Execute(null);
        await Settle();
        Check(!Book.IsRecording && !View.RecordBar.IsVisible, "the recording is over");
        Same("vége", Shown("G3"), "what was being typed is in the cell");
        Check(Book.Panel is RecordingPanel, "its steps are shown");
        Same("Beírás: Összesen|Beírás: =SZUM(C2:C4)|Formázás: félkövér|Áthelyezés innen: E1:E2|Beírás: vége", string.Join('|', StepsPanel.Items.Select(i => i.What)), "in words, with what was typed last");
        Same("E1|E2 · a listához igazodik|E1:E2|G1|G3", string.Join('|', StepsPanel.Items.Select(i => i.Where)), "and with their cells");
        Same("Felvétel 1", StepsPanel.Name, "it has a name");
        await Shot("record-steps");

        // Played on another sheet, with a longer list.
        var home = Sheet;
        var other = AddSheet();
        Fill("A1", [.. Takings, ["csütörtök", "Pécs", "500"]]);
        Go("B2");
        var before = Seen("A1:G5");
        await PlayNow(0);
        Same("Összesen|5000|vége", $"{Shown("G1")}|{Shown("G2").Replace((char)160, ' ')}|{Shown("G3")}", "it is done on the sheet in front, down to the end of its list");
        Same("„Felvétel 1” lefutott, 5 lépés. Visszavonás: Ctrl+Z.", Shell.Toast, "and says so");
        Check(Sheet == other && Book.Panel is RecordingPanel, "the panel stays");
        await Shot("record-played");
        Shell.UndoCommand.Execute(null);
        Same(before, Seen("A1:G5"), "one step back takes it all back");
        Shell.RedoCommand.Execute(null);
        Same("vége", Shown("G3"), "and forth");
        Same("Összesen", Book.Editor.Shown(home, 0, 6), "the sheet it comes from is as it was");

        // Once more, over what is there now.
        await PlayNow(0);
        Check(Shell.Toast?.Contains("Kitöltött cellák, amelyekbe más került: 2.", StringComparison.Ordinal) == true, "that filled cells were overwritten is said: " + Shell.Toast);

        // Given up, and nothing recorded.
        Book.RecordCommand.Execute(null);
        Book.StopRecordingCommand.Execute(null);
        Same(Loc.Get("Record_Nothing"), Shell.Toast, "nothing done, nothing kept");
        Book.RecordCommand.Execute(null);
        Type("x");
        await Settle();
        var played = Book.PlayAsync(Stored(0).Id);
        Same(Loc.Get("Play_WhileRecording"), Shell.Toast, "while recording nothing is played");
        await played;
        Book.DropRecordingCommand.Execute(null);
        await Answer(-1);
        Check(Book.IsRecording, "asked, and gone on recording");
        Book.DropRecordingCommand.Execute(null);
        await Answer(0);
        Check(!Book.IsRecording && Book.Book.Recordings.Count == 1, "given up, and not kept");

        // From another program: that cannot be repeated, and is said.
        host.Clipboard.Set("idegen", null);
        Book.RecordCommand.Execute(null);
        Go("J1");
        Book.PasteCommand.Execute(null);
        await Settle(200);
        Check(Shell.Toast?.StartsWith("Ez kimarad a felvételből", StringComparison.Ordinal) == true, "what cannot be recorded is said: " + Shell.Toast);
        await Shot("record-missed");
        Book.StopRecordingCommand.Execute(null);
        Same(Loc.Get("Record_OnlySkipped"), Shell.Toast, "nothing else was done, so nothing is kept");
        Same(1, Book.Book.Recordings.Count, "really");
    }

    private async Task MacroSteps()
    {
        await NewBook();
        Fill("A1", Takings);
        await RecordSum();
        Check(StepsPanel.HasLists == false && StepsPanel.UpCommand.CanExecute(null) == false, "the first step is chosen");
        StepsPanel.Selected = StepsPanel.Items[1];
        Check(StepsPanel is { HasLists: true, Follows: true }, "the sum goes along with the list");
        await Shot("record-step", WholePanel);
        StepsPanel.Follows = false;
        Same("E2", StepsPanel.Items[1].Where, "or not, if that is not wanted");
        Check(StepsPanel.Selected == StepsPanel.Items[1], "the step stays chosen");
        Shell.UndoCommand.Execute(null);
        Same("E2 · a listához igazodik|True", $"{StepsPanel.Items[1].Where}|{StepsPanel.Follows}", "undone like everything else");

        StepsPanel.UpCommand.Execute(null);
        Same("Beírás: =SZUM(C2:C4)|Beírás: Összesen|Formázás: félkövér|0", string.Join('|', StepsPanel.Items.Select(i => i.What)) + "|" + StepsPanel.Items.IndexOf(StepsPanel.Selected!), "moved up, and still the chosen one");
        StepsPanel.DownCommand.Execute(null);
        StepsPanel.Selected = StepsPanel.Items[2];
        PressPanel("Lépés törlése");
        Same("2 lépés|Beírás: Összesen|Beírás: =SZUM(C2:C4)", StepsPanel.StepsText + "|" + string.Join('|', StepsPanel.Items.Select(i => i.What)), "a step is taken out");
        // A name being typed when a button is pressed counts.
        StepsPanel.Name = "Heti összeg";
        StepsPanel.PlacesNow = StepsPanel.Places.First(p => p.Value == PlayWhere.FromCell);
        Same("Heti összeg|FromCell|2", $"{Stored(0).Name}|{Stored(0).Recording!.Where}|{Stored(0).Recording!.Steps.Count}", "the name and the place are kept together");
        Go("G5");
        await PlayNow(0);
        Same("Összesen|=SZUM(E6:E8)", $"{Shown("G5")}|{Book.Editor.EditText(Sheet, 5, 6)}", "it begins at the selected cell now, and what it looks at has moved along");
        Same(0, Shell.HasDialog ? 1 : 0, "one's own changes are not asked about");

        // The last one cannot be taken out.
        StepsPanel.RemoveCommand.Execute(null);
        StepsPanel.RemoveCommand.Execute(null);
        Same(Loc.Get("refused.recordingEmpty") + "|1", Shell.Toast + "|" + StepsPanel.Items.Count, "one step has to stay");

        // A second one, and a name that is taken.
        Book.RecordCommand.Execute(null);
        Go("A8");
        Type("még egy");
        Book.StopRecordingCommand.Execute(null);
        await Settle();
        StepsPanel.Name = "heti összeg";
        StepsPanel.FieldLeft();
        Same("Már van ilyen nevű felvétel vagy makró: heti összeg.|Felvétel 1", $"{Shell.Toast}|{StepsPanel.Name}", "two of the same name are not possible");
        StepsPanel.GoCommand.Execute(null);
        Same("A8", A1.Range(Book.Place.Area), "the cells of a step are one press away");

        PressPanel("Az összes felvétel és makró");
        await Settle();
        var list = (RecordingsPanel)Book.Panel!;
        Same("Heti összeg: 1 lépés, a kijelölt cellától|Felvétel 1: 1 lépés, a megnyitott lapon", string.Join('|', list.Items.Select(i => $"{i.Name}: {i.About}")), "all of them in a list");
        await Shot("record-list");
        list.OpenCommand.Execute(list.Items[1]);
        await Settle();
        PressPanel("A felvétel törlése");
        await Settle();
        Check(Book.Panel is RecordingsPanel { Items.Count: 1 }, "deleted, and back at the list");
        Shell.UndoCommand.Execute(null);
        list = (RecordingsPanel)Book.Panel!;
        Same(2, list.Items.Count, "and back again");
        list.OpenCommand.Execute(list.Items[1]);
        await Settle();
        // Undone until the recording was never made, with its steps in sight.
        for (var i = 0; i < 20 && Book.Book.Recordings.Count > 1; i++)
        {
            Shell.UndoCommand.Execute(null);
        }
        await Settle();
        Check(StepsPanel is { IsGone: true, IsKnown: false, IsUnknown: false } && !StepsPanel.PlayCommand.CanExecute(null), "a recording that is gone is said to be gone");
        await Shot("record-gone");
        Shell.RedoCommand.Execute(null);
        Check(StepsPanel is { IsGone: false, IsKnown: true } && StepsPanel.Items.Count == 1, "and it comes back");
        Book.ClosePanel();

        // The menus above the sheet.
        View.Ribbon.Show(5, remember: false);
        await Settle();
        var play = All<DropButton>(View).First(b => System.Windows.Automation.AutomationProperties.GetAutomationId(b) == "Tool_PlayHint");
        for (var tries = 0; tries < 3 && play.ContextMenu is not { IsOpen: true }; tries++)
        {
            // Windows closes an open menu when something happens in another program meanwhile.
            play.IsChecked = true;
            await Settle(200);
        }
        if (play.ContextMenu is { IsOpen: true } menu)
        {
            Same("Heti összeg|Felvétel 1|Új felvétel", string.Join('|', menu.Items.OfType<MenuItem>().Select(i => (i.Header as TextBlock)?.Text ?? i.Header)), "the recordings are in the menu");
            await Shot("record-menu", menu);
            menu.IsOpen = false;
        }
        else
        {
            Check(false, "a menu opens");
        }
    }

    private Point MiddleOf(PictureInfo button) => View.Grid.RectOf(button) is { } r ? new Point(r.X + (r.Width / 2), r.Y + (r.Height / 2)) : default;

    private PictureInfo ButtonOn(int n = 0) => Book.PicturesOf(Sheet).Where(p => p.IsButton).ElementAt(n);

    private async Task MacroButtons()
    {
        await NewBook();
        Fill("A1", Takings);
        await RecordSum();
        StepsPanel.Name = "Összegzés";
        StepsPanel.Commit();
        Book.ClosePanel();
        Go("G2");
        Book.LayButtonCommand.Execute(Stored(0));
        await Settle();
        Check(Book.PicturesOf(Sheet).Count == 1 && ButtonOn().Drawing.From == new CellPos(1, 6) && Book.ChosenPicture is null, "a button lies on the sheet");
        Same("Gomb|Összegzés", $"{ButtonOn().KindText}|{ButtonOn().Label}", "with the name of the recording");
        await Shot("button");
        var blue = Dots(System.Windows.Media.Color.FromRgb(0x1F, 0x5C, 0x99));
        Check(blue > 1500, $"it is seen: {blue}");
        // A second one, where data is and where the first one lies.
        Go("B2");
        Book.LayButtonCommand.Execute(Stored(0));
        await Settle();
        Check(ButtonOn(1).Drawing.From.Col > 4 && !View.Grid.RectOf(ButtonOn(1))!.Value.IntersectsWith(View.Grid.RectOf(ButtonOn())!.Value), "another one covers neither the data nor the first one: " + ButtonOn(1).Drawing.From);
        Shell.UndoCommand.Execute(null);

        Shell.UndoCommand.Execute(null);
        Go("E1:E2");
        Book.ClearCommand.Execute("contents");
        Go("H6:I8");
        Book.LayButtonCommand.Execute(Stored(0));
        await Settle();
        Same("H6|J9", $"{ButtonOn().Drawing.From}|{ButtonOn().Drawing.To}", "over the selected cells");

        // Pressed.
        Go("A2");
        var at = MiddleOf(ButtonOn());
        View.Grid.Press(at, false, 1, ModifierKeys.None);
        await Settle();
        await Shot("button-down", View.Grid);
        Same("", Shown("E1"), "held down it does nothing yet");
        View.Grid.Move(new Point(at.X, at.Y + 200));
        View.Grid.Release(new Point(at.X, at.Y + 200));
        await Settle();
        Same("", Shown("E1"), "let go beside it nothing happens");
        View.Grid.Press(at, false, 1, ModifierKeys.None);
        View.Grid.Release(at);
        // As with the mouse (SheetGrid.OnMouseDown): while the steps are done on another thread, a press is not listened to.
        if (!Shell.IsAway)
        {
            View.Grid.Press(at, false, 2, ModifierKeys.None);
            View.Grid.Release(at);
        }
        await Played();
        Same("Összesen|4500", $"{Shown("E1")}|{Shown("E2")}", "pressed it does its steps");
        Shell.UndoCommand.Execute(null);
        Same("|", $"{Shown("E1")}|{Shown("E2")}", "and pressed twice in a row it has done them once");
        Same("A2", A1.Range(Book.Place.Area), "the selected cell is the same as before");

        // Something is being typed.
        Go("C2");
        View.Grid.Editor.Begin("2000", enterMode: true);
        View.Grid.Press(at, false, 1, ModifierKeys.None);
        View.Grid.Release(at);
        await Played();
        Same("2000|5300", $"{Shown("C2")}|{Shown("E2")}", "what was being typed is in the cell and in the sum");
        Go("C3");
        View.Grid.Editor.Begin("=SZUM(", enterMode: true);
        View.Grid.Editor.OnKey(Key.A, ModifierKeys.None);
        View.Grid.Press(at, false, 1, ModifierKeys.None);
        View.Grid.Release(at);
        await Settle();
        Check(Book.ChosenPicture is null, "while a formula is written the button is no picture to choose");
        View.Grid.Editor.Cancel();
        await Settle();

        // Chosen with the other button: moved, sized, with its own menu.
        ContextMenu? menu = null;
        for (var tries = 0; tries < 3 && menu is not { IsOpen: true }; tries++)
        {
            View.Grid.Press(at, true, 1, ModifierKeys.None);
            await Settle(200);
            menu = PresentationSource.CurrentSources.OfType<System.Windows.Interop.HwndSource>().Select(s => s.RootVisual).OfType<FrameworkElement>().SelectMany(All<ContextMenu>).FirstOrDefault(m => m.IsOpen);
        }
        Check(Book.ChosenPicture is { IsButton: true }, "the right button chooses it");
        if (menu is not null)
        {
            var items = menu.Items.OfType<MenuItem>().Select(i => i.Header as string).ToList();
            Check(items.Contains("Indítás") && items.Contains("Mit csinál?") && !items.Contains("Nagyítás"), "with a menu of its own: " + string.Join(", ", items));
            await Shot("button-menu", menu);
            menu.IsOpen = false;
        }
        else
        {
            Check(false, "a menu opens");
        }
        var steps = Book.Book.History.Position;
        var from = View.Grid.RectOf(ButtonOn())!.Value;
        View.Grid.Press(at, false, 1, ModifierKeys.None);
        View.Grid.Move(new Point(at.X + 40, at.Y + 60));
        View.Grid.Release(new Point(at.X + 40, at.Y + 60));
        await Settle();
        var now = View.Grid.RectOf(ButtonOn())!.Value;
        Check(Math.Abs(now.X - from.X - 40) < 3 && Math.Abs(now.Y - from.Y - 60) < 3 && Book.Book.History.Position != steps, "chosen it can be moved");
        await Shot("button-chosen");
        // With the keyboard.
        Shell.UndoCommand.Execute(null);
        Go("E1:E2");
        Book.ClearCommand.Execute("contents");
        Book.ChoosePicture(ButtonOn());
        Book.PressButtonCommand.Execute("once");
        await Played();
        Check(Shown("E1") == "Összesen" && Book.ChosenPicture is null, "from its menu it is pressed, and the next click presses it again");
        Shell.UndoCommand.Execute(null);
        Book.ChoosePicture(ButtonOn());
        View.Grid.Press(Key.Enter, ModifierKeys.None);
        await Played();
        Same("Összesen", Shown("E1"), "Enter presses it");
        Book.ChoosePicture(ButtonOn());
        Book.PicturesCommand.Execute(null);
        await Settle();
        await Shot("button-panel", WholePanel);
        PressPanel("Mit csinál?");
        await Settle();
        Check(Book.Panel is RecordingPanel, "from the button to its steps");
        // A new name is the new text of the button.
        StepsPanel.Name = "Heti zárás";
        StepsPanel.Commit();
        await Settle();
        Same("Heti zárás", ButtonOn().Label, "a new name is written on the button");
        Book.ClosePanel();

        // Not on paper.
        Shell.PrintCommand.Execute(null);
        await Settle(400);
        var print = ((Matrix.Sheets.UI.Printing.PrintPage)Shell.Page!).ViewModel;
        Same("1|False", $"{print.Pages.PageCount}|{print.HasMissing}", "the button is not printed, and nothing is said to be missing");
        await Shot("button-print");
        Shell.Home();
        await Settle();

        // Saved and opened again, it still works without a question.
        var path = Path.Combine(OutDir, "gomb.xlsx");
        File.Delete(path);
        _picker.Answers.Enqueue(path);
        Shell.SaveAsCommand.Execute(null);
        await Until(() => File.Exists(path) && IsFree, "saved");
        await NewBook();
        await Shell.OpenAsync(path);
        await Settle(300);
        Check(Book.Notice?.Contains("alakzat", StringComparison.Ordinal) != true, "the button is no shape that is not shown: " + Book.Notice);
        Go("E1:E2");
        Book.ClearCommand.Execute("contents");
        at = MiddleOf(ButtonOn());
        View.Grid.Press(at, false, 1, ModifierKeys.None);
        View.Grid.Release(at);
        await Settle();
        Check(!Shell.HasDialog, "what was recorded here is not asked about");
        await Played();
        Same("Összesen", Shown("E1"), "and it works after opening the file again");

        // On the copy of the sheet, too; and without its recording it says so.
        Go("E1:E2");
        Book.ClearCommand.Execute("contents");
        Book.SheetCommand.Execute("copy");
        await Settle();
        await Book.PressButtonAsync(ButtonOn());
        await Played();
        Same("Összesen", Shown("E1"), "the button of a copied sheet works on the copy");
        Same("", Book.Editor.Shown(Book.Book.Sheets[0], 0, 4), "and not on the first one");
        await Book.PressButtonAsync(new PictureInfo(ButtonOn().Drawing with { Button = new SheetButton("nincs", "Üres") }, null, null)).WaitAsync(TimeSpan.FromMilliseconds(1)).ContinueWith(_ => { }, TaskScheduler.FromCurrentSynchronizationContext());
        await Answer(-1);

        // Deleted.
        Book.ChoosePicture(ButtonOn());
        View.Grid.Press(Key.Delete, ModifierKeys.None);
        Check(Book.PicturesOf(Sheet).Count == 0 && Book.Book.Recordings.Count == 1, "the button is deleted, the recording is not");
    }

    private async Task MacroTroubles()
    {
        await NewBook();
        Fill("A1", Takings);
        await RecordSum();
        Book.ClosePanel();
        var first = Sheet;
        // A step that cannot be done: the cells are a part of a pivot table there.
        Go("B2");
        Book.PivotCommand.Execute(null);
        ((PivotPanel)Book.Panel!).MakeCommand.Execute(null);
        await Settle(200);
        Book.ClosePanel();
        var table = Sheet.Pivots.All[0].Body;
        Same(3, table.Row1 + 1, "a pivot table is there");
        Book.RecordCommand.Execute(null);
        Go("D1");
        Type("előtte");
        Go("D5");
        Type("utána");
        Book.StopRecordingCommand.Execute(null);
        Book.ClosePanel();
        Go("D1:D5");
        Book.ClearCommand.Execute("contents");
        // Two columns further to the left it runs into the table.
        var r = Stored(1).Recording!;
        Book.Editor.KeepRecording(r with { Where = PlayWhere.FromCell }, Sheet);
        Book.SheetsModule.Trust(Stored(1).Recording!.Digest);
        Go("B1");
        var state = Seen("A1:E9");
        var position = Book.Book.History.Position;
        Book.PlayCommand.Execute(Stored(1));
        await Settle(200);
        Check(Shell.Dialog is { } d && d.Text.Contains("2. Beírás: utána", StringComparison.Ordinal), "it says which step could not be done: " + Shell.Dialog?.Text);
        await Shot("record-failed");
        await Answer(0);
        Same(state + position, Seen("A1:E9") + Book.Book.History.Position, "and everything is as before");
        Check(Book.Panel is RecordingPanel && StepsPanel.Items.IndexOf(StepsPanel.Selected!) == 1, "the step is one press away");
        await Shot("record-failed-step");

        // A sheet that is gone, and one that has another name now.
        Book.Show(first);
        Book.RecordCommand.Execute(null);
        var second = AddSheet();
        Type("lap");
        Book.StopRecordingCommand.Execute(null);
        await Settle();
        Same("Új munkalap: Munka2|Beírás: lap", string.Join('|', StepsPanel.Items.Select(i => i.What)), "a new sheet, and what was typed there");
        await PlayNow(2);
        Check(Sheet != second && Sheet != first && Shown("A1") == "lap", "a further sheet was made, and is shown: " + Sheet.Name);
        Book.ClosePanel();

        // In the other language the same is meant.
        Book.Show(first);
        Go("E1:E2");
        Book.ClearCommand.Execute("contents");
        Loc.Instance.SetLanguage("en");
        await Settle();
        await PlayNow(0);
        Same("Összesen|=SUM(C2:C4)", $"{Shown("E1")}|{Book.Editor.EditText(Sheet, 1, 4)}", "a formula in Hungarian is understood in English");
        Same("“Felvétel 1” is done, 3 steps. To undo it: Ctrl+Z.", Shell.Toast, "told in English");
        Loc.Instance.SetLanguage("hu");
        await Settle();

        // The widest column a number needs.
        Go("E2");
        Book.FormatCommand.Execute("#,##0\\ \"Ft\"");
        Go("C2");
        Type("123456789012");
        Go("E1:E2");
        Book.ClearCommand.Execute("contents");
        var width = WidthOfColumn(4);
        await PlayNow(0);
        Check(WidthOfColumn(4) > width && !Shown("E2").Contains('#'), $"the column is wide enough for the new sum: {width} → {WidthOfColumn(4)}");
        Shell.UndoCommand.Execute(null);
        Same($"|{width}", $"{Shown("E2")}|{WidthOfColumn(4)}", "and that goes with the same step");
    }

    private async Task MacroStopping()
    {
        await NewBook();
        // Many large steps: some thousand rows formatted again and again.
        Book.Book.History.Run("test", () => Book.Editor.SetInputs(Sheet, [new Area(0, 0, 3999, 5)], default, "=ROW()*COLUMN()+1".Replace("ROW", "SOR").Replace("COLUMN", "OSZLOP")), null);
        Book.RecordCommand.Execute(null);
        Go("A1:F4000");
        Book.BoldCommand.Execute(null);
        Book.StopRecordingCommand.Execute(null);
        await Settle();
        var one = Stored(0).Recording!;
        var bold = one.Steps[0];
        List<MacroStep> steps = [];
        for (var i = 0; i < 25; i++)
        {
            steps.Add(bold with { });
            steps.Add(((FormatStep)bold) with { Change = new StyleChange { Bold = false, Italic = i % 2 == 0 } });
        }
        Check(Book.ChangeRecording(one, one with { Steps = steps }), "fifty large steps");
        Shell.UndoCommand.Execute(null);
        Shell.RedoCommand.Execute(null);
        Book.ClosePanel();
        var position = Book.Book.History.Position;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Book.PlayCommand.Execute(Stored(0));
        await Until(() => Shell is { IsBusy: true, CanStop: true }, "it says that it is busy, and can be stopped");
        // No waiting for a moment without work here: there is none until the end.
        await Task.Delay(400);
        SavePng(Seen((FrameworkElement?)null), Path.Combine(OutDir, $"{++_shot:D2}-record-busy.png"));
        Check(Shell.Busy?.StartsWith("Felvétel 1: ", StringComparison.Ordinal) == true || !Shell.IsBusy, "with how far it is: " + Shell.Busy);
        Note($"      after {watch.ElapsedMilliseconds} ms: {Shell.Busy}");
        Press((UIElement)_window.Content, Key.Escape);
        await Played();
        Same(Loc.Get("Play_Stopped"), Shell.Toast, "Esc stops it");
        Same(position, Book.Book.History.Position, "and nothing is left of it");
        Check(Sheet.BaseLook(5, 1).Bold && !Sheet.BaseLook(5, 1).Italic, "the cells look as before");
        Type("még jó");
        Check(Shown("A1") == "még jó", "and one can go on");
        Shell.UndoCommand.Execute(null);
        watch.Restart();
        Book.PlayCommand.Execute(Stored(0));
        await Until(() => Shell.Toast?.StartsWith("„Felvétel 1” lefutott", StringComparison.Ordinal) == true, "left alone it comes to its end");
        await Played();
        Note($"      50 steps on 24 000 cells: {watch.ElapsedMilliseconds} ms");
        Shell.UndoCommand.Execute(null);
        Same(position, Book.Book.History.Position, "one step back takes back all of them");
    }

    private async Task MacroForeign()
    {
        var source = Path.Combine(host.Paths.DataDir, "macros.xlsx");
        Check(File.Exists(source), "macros.xlsx is there");
        var path = Path.Combine(OutDir, "macros.xlsx");
        File.Copy(source, path, true);
        await NewBook();
        await Shell.OpenAsync(path);
        await Settle(300);
        var known = Book.SheetsModule;
        var before = Seen("A1:F5");
        var at = MiddleOf(ButtonOn());
        void PressIt()
        {
            View.Grid.Press(at, false, 1, ModifierKeys.None);
            View.Grid.Release(at);
        }
        PressIt();
        await Settle();
        Check(Shell.Dialog is { } d && d.Title == Loc.Get("Play_AskTitle"), "a recording from elsewhere is asked about");
        await Shot("record-ask");
        Same(before, Seen("A1:F5"), "nothing has happened yet");
        await Answer(-1);
        Check(!Shell.HasDialog && before == Seen("A1:F5") && !Book.Book.History.IsDirty, "not wanted: nothing happens");
        PressIt();
        await Answer(1);
        Check(Book.Panel is RecordingPanel && StepsPanel.Items.Count == 2 && before == Seen("A1:F5"), "its steps can be looked at first");
        // Changing it does not make it known: the rest of it is still the stranger's.
        StepsPanel.RemoveCommand.Execute(null);
        PressIt();
        await Settle();
        Check(Shell.HasDialog, "changed a little it is asked about all the same");
        await Answer(-1);
        Shell.UndoCommand.Execute(null);
        // The key that pressed the button is no answer as long as it is held down.
        Book.ChoosePicture(ButtonOn());
        View.Grid.Focus();
        foreach (var key in new[] { Key.Enter, Key.Space })
        {
            Press(View.Grid, key, held: true);
            await Settle();
            Check(!Shell.HasDialog, $"held down, {key} does not press the button again and again");
            Press(View.Grid, key);
            await Settle();
            Check(Shell.HasDialog && Focused is Button, $"{key} presses the button");
            Press((UIElement)Focused!, key, held: true);
            await Settle();
            Check(Shell.HasDialog && before == Seen("A1:F5"), $"{key} still held down agrees to nothing");
            if (key != Key.Space)
            {
                await Answer(-1);
            }
        }
        // Pressed anew it is, but the keyboard starts on looking at it: one key too many must not agree.
        Check(Focused is Button { IsVisible: true } first && !ReferenceEquals(first, All<Button>((DependencyObject)_window.FindName("DialogChoices")).First()), "the keyboard is not on the button that runs it");
        await Answer(0);
        await Played();
        Same("Összesen|33140", $"{Shown("F1")}|{Shown("F2")}", "agreed to, it is played");
        Shell.UndoCommand.Execute(null);
        Book.ChoosePicture(null);
        PressIt();
        await Settle();
        Check(!Shell.HasDialog && Shown("F1") == "Összesen", "and it is known from now on");
        Check(known.Trusts(Book.Book.Recordings[^1].Recording!.Digest) && known.Settings.KnownRecordings.Count < 60, "the same goes for the next time the program runs");
        Book.ClosePanel();

        // Every kind of step can be read, in both languages.
        foreach (var language in new[] { "hu", "en" })
        {
            Loc.Instance.SetLanguage(language);
            await Settle(40);
            var (count, bad) = (0, new List<string>());
            foreach (var r in Book.Book.Recordings.Select(x => x.Recording!))
            {
                foreach (var s in r.Steps)
                {
                    var (what, where) = (StepText.What(s), StepText.Where(r, s, Book.Book));
                    count++;
                    Note($"      {r.Name}: {what} [{where}]");
                    if (what.Contains('_') || what.Contains('{') || what.Contains("undo.", StringComparison.Ordinal) || what.EndsWith("Step", StringComparison.Ordinal) || what.Length < 5 || where.Contains('_') || where.Contains('{'))
                    {
                        bad.Add(what + " / " + where);
                    }
                }
            }
            Check(count > 90 && bad.Count == 0, $"{count} steps are said in {language}{(bad.Count > 0 ? ": " + string.Join("; ", bad) : "")}");
        }
        Loc.Instance.SetLanguage("hu");
        Book.RecordingsCommand.Execute(null);
        await Settle(200);
        await Shot("record-many");
        View.Ribbon.Show(5, remember: false);
        Book.ClosePanel();

        // One of a later version, or a damaged one.
        var book = XlsxReader.Read(await File.ReadAllBytesAsync(path), Loc.Instance.Texts.Culture);
        var package = book.Package!;
        var part = package.PartNames.First(p => p.EndsWith("item1.xml", StringComparison.OrdinalIgnoreCase));
        package.Set(part, System.Xml.Linq.XElement.Parse(package.Xml(part)!.ToString().Replace("\"do\":\"type\"", "\"do\":\"dance\"", StringComparison.Ordinal)));
        var strange = Path.Combine(OutDir, "ujabb.xlsx");
        await File.WriteAllBytesAsync(strange, package.ToBytes());
        await NewBook();
        await Shell.OpenAsync(strange);
        await Settle(300);
        PressIt();
        await Settle();
        Check(Shell.Dialog?.Title == Loc.Get("Play_UnknownTitle"), "one that is not understood is not played");
        await Shot("record-unknown");
        await Answer(-1);
        Book.RecordingsCommand.Execute(null);
        await Settle();
        var list = (RecordingsPanel)Book.Panel!;
        Check(list.Items.Any(i => !i.IsKnown) && list.Items.Any(i => i.IsKnown), "the others are");
        var unknown = list.Items.First(i => !i.IsKnown);
        Book.Open(new RecordingPanel(Book, unknown.Stored.Id));
        await Settle();
        Check(StepsPanel is { IsUnknown: true, IsKnown: false } && !StepsPanel.PlayCommand.CanExecute(null), "it can be looked at");
        await Shot("record-unknown-panel", WholePanel);
        StepsPanel.DeleteCommand.Execute(null);
        Check(Book.Book.Recordings.All(r => r.Id != unknown.Stored.Id), "and deleted");
        Book.ClosePanel();
    }

    private async Task MacroClosing()
    {
        await NewBook();
        Book.RecordCommand.Execute(null);
        Type("nem vész el");
        var old = _window;
        var book = Book.Book;
        _window.Close();
        await Settle();
        Check(Shell.HasDialog && !Book.IsRecording && book.Recordings.Count == 1, "closing the window keeps the recording, and asks about saving");
        await Shot("record-closing");
        await Answer(-1);
        Check(host.Windows.Contains(old) && Book.Book.Recordings.Count == 1, "not closed after all, it is there");
    }

    private async Task MacroLooks()
    {
        await NewBook();
        Fill("A1", Takings);
        await RecordSum();
        StepsPanel.Name = "Heti összesítés";
        StepsPanel.Commit();
        Go("G2:H3");
        Book.LayButtonCommand.Execute(Stored(0));
        Go("A2");
        View.Ribbon.Show(5, remember: false);
        foreach (var (theme, percent) in new[] { (ThemeChoice.Light, 250), (ThemeChoice.Dark, 100), (ThemeChoice.Dark, 250), (ThemeChoice.Neon, 100), (ThemeChoice.Neon, 175) })
        {
            host.Settings.Update(s => (s.Theme, s.TextScale) = (theme, percent / 100.0));
            Appearance.ApplyTheme(theme);
            var name = $"{theme}-{percent}".ToLowerInvariant();
            await Settle(250);
            Book.Open(new RecordingPanel(Book, Stored(0).Id, 1));
            await Settle(200);
            await Shot($"record-panel-{name}");
            await Shot($"record-panel-{name}-whole", WholePanel);
            Whole(View.SidePanel, "the steps, " + name);
            Book.RecordingsCommand.Execute(null);
            await Settle(200);
            await Shot($"record-list-{name}");
            Whole(View.SidePanel, "the list, " + name);
            Book.ClosePanel();
            Book.RecordCommand.Execute(null);
            Type("nagyon hosszú szöveg, amelyik nem fér ki egy sorban, mert az ablak ennél keskenyebb, és a gomboknak is hely kell");
            await Settle(200);
            await Shot($"record-bar-{name}");
            Whole(View.RecordBar, "the bar while recording, " + name);
            Whole(View.Ribbon, "the names of the tabs, " + name);
            Check(View.Grid.ActualHeight > 80, $"the sheet still has room, {name}: {View.Grid.ActualHeight:0}");
            Check(View.RecordBar.IsVisible != View.StopSmall.IsVisible && View.StopSmall.IsVisible == View.Ribbon.Folds, $"there is one button to end it, {name}");
            Book.DropRecordingCommand.Execute(null);
            await Answer(0);
            Shell.UndoCommand.Execute(null);
        }
        host.Settings.Update(s => (s.Theme, s.TextScale) = (ThemeChoice.Light, 1));
        Appearance.ApplyTheme(ThemeChoice.Light);
        Loc.Instance.SetLanguage("en");
        await Settle(200);
        Book.Open(new RecordingPanel(Book, Stored(0).Id, 1));
        await Settle(200);
        await Shot("record-english");
        Same("Type: Összesen|Type: =SZUM(C2:C4)|Format: bold", string.Join('|', StepsPanel.Items.Select(i => i.What)), "in English");
        Loc.Instance.SetLanguage("hu");
        await Settle(200);
        Same("Beírás: Összesen", StepsPanel.Items[0].What, "and in Hungarian again");
    }
}
