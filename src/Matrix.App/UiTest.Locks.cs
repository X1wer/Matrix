// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Matrix.Common.Settings;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI;
using Matrix.Sheets.UI.Grid;
using Matrix.Sheets.UI.Panels;

namespace Matrix.App;

/// <summary>Protected sheets, letters inside a cell, named styles, check boxes in cells.</summary>
internal sealed partial class UiTest
{
    private async Task Locks()
    {
        var only = Environment.GetEnvironmentVariable("MATRIX_UI_ONLY");
        var all = new Func<Task>[] { ProtectingASheet, ProtectingWithAPassword, ProtectingTheBook, LettersInACell, NamedStyles, CheckBoxes, LockLooks };
        for (var i = 0; i < all.Length; i++)
        {
            if (string.IsNullOrEmpty(only) || only.Contains((char)('1' + i)))
            {
                await all[i]();
            }
        }
    }

    /// <summary>What the one line of words says that the window shows for a moment.</summary>
    private string Said => Shell.Toast ?? "";

    private async Task ProtectingASheet()
    {
        await NewBook();
        Fill("A1", ["Tétel", "Mennyi", "Ár", "Összesen"], ["Kenyér", "2", "890", "=B2*C2"], ["Tej", "3", "450", "=B3*C3"]);
        Go("B2:B3");
        Book.ProtectCommand.Execute(null);
        await Settle();
        var panel = (ProtectPanel)Book.Panel!;
        Check(panel.IsOff && panel.State.Contains("Munka1", StringComparison.Ordinal), "the panel says how things are: " + panel.State);
        Same(Loc.F("Protect_CellsAreShut", "B2:B3"), panel.CellsText, "the cells are locked to begin with");
        await Shot("protect-panel", WholePanel);
        Usable("protecting a sheet");
        panel.OpenCellsCommand.Execute(null);
        await Told();
        Same(Loc.F("Protect_CellsAreOpen", "B2:B3"), panel.CellsText, "opened");
        Go("A1:B3");
        await Told();
        Same(Loc.F("Protect_CellsMixed", "A1:B3"), panel.CellsText, "some of them");
        Check(!Book.Tabs[0].IsLocked, "no lock on the tab yet");
        panel.OnCommand.Execute(null);
        await Told();
        Check(Book.IsProtected && panel.IsOn && !panel.NeedsPassword && Book.Tabs[0].IsLocked, "protected, with a lock on the tab");
        await Shot("protected");
        Go("B2");
        Type("5");
        await Settle();
        Same("4450", Money("D2").Replace(" ", ""), "an open cell can be written into");
        Go("C2");
        var typing = View.Grid.Editor.Begin("1", enterMode: true);
        await Settle();
        Check(!typing && Said.Contains("Védelem", StringComparison.Ordinal), "a locked one cannot, and it says where the protection is: " + Said);
        Go("B2");
        Book.BoldCommand.Execute(null);
        Check(!Book.Look.Bold && !Book.IsBold, "nor do looks change");
        Book.InsertRowsCommand.Execute(null);
        Same("Kenyér", Shown("A2"), "nor rows");
        Usable("a protected sheet");
        panel.DefaultCommand!.Execute(null);
        await Told();
        Check(!Book.IsProtected && panel.IsOff, "off again with one press");
        // What is allowed stays chosen for the next time.
        panel.Ticks.First(t => t.May == Permissions.Cells).IsOn = true;
        panel.OnCommand.Execute(null);
        await Told();
        Check(panel.Allowed.Contains(Loc.Get("May_Cells"), StringComparison.Ordinal), "it says what is allowed: " + panel.Allowed);
        Book.BoldCommand.Execute(null);
        Check(Book.Look.Bold, "looks may be changed now");
        Shell.UndoCommand.Execute(null);
        Shell.UndoCommand.Execute(null);
        await Told();
        Check(!Book.IsProtected && !Book.Look.Bold, "without a password undoing takes it off");
        panel.Ticks.First(t => t.May == Permissions.Cells).IsOn = false;
        // The formula of a cell is hidden.
        Go("D2");
        Book.FormatCellsCommand.Execute(null);
        var format = (FormatPanel)Book.Panel!;
        Check(format.IsShut && !format.HidesFormula, "the panel of looks tells of the lock");
        format.HidesFormula = true;
        Same("=B2*C2", Book.BarText, "seen as long as the sheet is not protected");
        Book.Editor.Protect(Sheet, Permissions.None);
        await Settle();
        Same("|4450", $"{Book.BarText}|{Money("D2").Replace(" ", "")}", "hidden, but its result is there");
        Check(Book.SpokenCell(1, 3).Contains(Loc.Get("Cell_FormulaHidden"), StringComparison.Ordinal) && !Book.SpokenCell(1, 3).Contains("B2", StringComparison.Ordinal), "it is not read out either: " + Book.SpokenCell(1, 3));
        format.IsShut = false;
        await Told();
        Check(format.IsShut, "what cannot be changed goes back");
        Book.ClosePanel();
        var menu = Matrix.Sheets.UI.Ribbon.SheetMenu(Book);
        Check(menu.Items.OfType<MenuItem>().Any(i => i.Command == Book.ProtectCommand), "in the menu of the tab, too");
    }

    private async Task ProtectingWithAPassword()
    {
        const string Secret = "Szilvalekvár 7";
        await NewBook();
        Fill("A1", ["Bevétel"], ["100"]);
        Book.ProtectCommand.Execute(null);
        await Settle();
        var panel = (ProtectPanel)Book.Panel!;
        var fields = All<SecretField>(View.SidePanel).Where(f => f.IsVisible).ToList();
        Same(2, fields.Count, "two fields for the password");
        fields[0].Begin();
        ((PasswordBox)fields[0].Box).Password = Secret;
        await Settle();
        Same(Secret.Length, panel.First.Length, "typed as dots");
        panel.OnCommand.Execute(null);
        Same(Loc.Get("Password_Again"), panel.Wrong, "once more, please");
        ((PasswordBox)fields[1].Box).Password = "szilvalekvár 7";
        panel.OnCommand.Execute(null);
        Same(Loc.Get("Password_Different"), panel.Wrong, "not the same");
        await Shot("password-different", WholePanel);
        ((PasswordBox)fields[1].Box).Password = Secret;
        panel.OnCommand.Execute(null);
        await Told();
        Check(Sheet.Lock.HasPassword && panel.NeedsPassword && panel is { First: "", Second: "", Wrong: null }, "protected, and the fields are empty");
        Same(0, fields.Sum(f => ((PasswordBox)f.Box).Password.Length), "in the boxes, too");
        await Shot("password-on", WholePanel);
        Usable("a sheet with a password");
        // Back and forth is no way around it.
        Shell.UndoCommand.Execute(null);
        await Settle();
        Check(Book.IsProtected && Book.Panel is UnlockPanel, "undoing asks for the password");
        var unlock = (UnlockPanel)Book.Panel!;
        Check(Focused is PasswordBox, "the keyboard is in the field for it: " + Focused);
        Usable("a password for undoing");
        await Shot("password-undo", WholePanel);
        unlock.DefaultCommand!.Execute(null);
        Same(Loc.Get("refused.passwordNeeded"), unlock.Wrong, "nothing typed");
        unlock.First = "más";
        unlock.GoCommand.Execute(null);
        Check(unlock.Wrong == Loc.Get("refused.passwordWrong") && Book.IsProtected, "a wrong one");
        unlock.First = Secret;
        unlock.GoCommand.Execute(null);
        await Told();
        Check(!Book.IsProtected && Book.Panel is null, "the right one takes it back");
        Shell.RedoCommand.Execute(null);
        await Settle();
        Check(Book.IsProtected && Book.Panel is null, "done again without a question: nothing gets open by that");
        Book.ProtectCommand.Execute(null);
        await Settle();
        panel = (ProtectPanel)Book.Panel!;
        Same(1, All<SecretField>(View.SidePanel).Count(f => f.IsVisible), "one field to take it off");
        panel.First = "rossz";
        panel.OffCommand.Execute(null);
        Check(panel.Wrong == Loc.Get("refused.passwordWrong") && Book.IsProtected && panel.First == "rossz", "a wrong password: what was typed stays");
        await Shot("password-wrong", WholePanel);
        panel.First = Secret;
        panel.OffCommand.Execute(null);
        await Told();
        Check(!Book.IsProtected && panel.First.Length == 0, "off with the right one");
        Shell.UndoCommand.Execute(null);
        await Settle();
        Check(Book.IsProtected, "undone it is on again");
        Shell.RedoCommand.Execute(null);
        await Settle();
        Check(Book.IsProtected && Book.Panel is UnlockPanel { Text: var why } && why == Loc.Get("Unlock_Redo"), "and doing it again asks");
        // The panel goes when something else is done meanwhile.
        Book.Editor.SetPage(Sheet, Matrix.Sheets.Editing.PageSettings.Of(Sheet) with { Landscape = true });
        await Told();
        Check(Book.Panel is null, "the question is gone with its step");
        // In the recording there is no password, and it says so.
        Book.RecordCommand.Execute(null);
        Book.Editor.Unprotect(Sheet, Secret);
        Book.Editor.Protect(Sheet, Permissions.Sort, Secret);
        await Settle();
        Check(Said.Contains(Loc.Get("record.password"), StringComparison.Ordinal), "the recorder says what it leaves out: " + Said);
        Book.StopRecordingCommand.Execute(null);
        await Settle();
        Book.ClosePanel();
        // Saved, and nowhere in any file of the program.
        var path = Path.Combine(OutDir, "vedett.xlsx");
        _picker.Answers.Enqueue(path);
        Shell.SaveCommand.Execute(null);
        await Until(() => IsFree && File.Exists(path), "saved");
        var package = Matrix.Common.Ooxml.OoxmlPackage.Read(File.ReadAllBytes(path));
        Check(package.PartNames.All(p => !System.Text.Encoding.UTF8.GetString(package.Bytes(p)!).Contains(Secret, StringComparison.Ordinal)), "the password is not in the file");
        Check(Directory.GetFiles(host.Paths.DataDir, "*", SearchOption.AllDirectories).Where(f => !f.EndsWith(".png", StringComparison.Ordinal)).All(f => !HasWords(f, Secret)), "nor in any other the program has written");
        var again = XlsxReader.Read(File.ReadAllBytes(path), Book.Book.Culture);
        new Matrix.Sheets.Editing.Editor(again).Unprotect(again.Sheets[0], Secret);
        Check(!again.Sheets[0].IsProtected, "opened from the file with it");
    }

    private static bool HasWords(string file, string text)
    {
        try
        {
            var bytes = File.ReadAllBytes(file);
            return bytes.AsSpan().IndexOf(System.Text.Encoding.UTF8.GetBytes(text)) >= 0 || bytes.AsSpan().IndexOf(System.Text.Encoding.Unicode.GetBytes(text)) >= 0;
        }
        catch (IOException)
        {
            // In use at the moment: the files that count are closed.
            return false;
        }
    }

    private async Task ProtectingTheBook()
    {
        await NewBook();
        Book.AddSheetCommand.Execute(null);
        await Settle();
        Book.ProtectBookCommand.Execute(null);
        await Settle();
        var panel = (ProtectBookPanel)Book.Panel!;
        await Shot("book-panel", WholePanel);
        Usable("protecting the sheets of the workbook");
        panel.First = panel.Second = "x1";
        panel.OnCommand.Execute(null);
        await Told();
        Check(Book.Book.IsStructureLocked && panel.NeedsPassword, "the sheets are protected");
        Book.AddSheetCommand.Execute(null);
        Check(Book.Book.Sheets.Count == 2 && Said == Loc.Get("refused.structure"), "none can be added: " + Said);
        Go("A1");
        Type("a cellák nyitva vannak");
        Same("a cellák nyitva vannak", Shown("A1"), "the cells are open");
        panel.First = "x2";
        panel.OffCommand.Execute(null);
        Same(Loc.Get("refused.passwordWrong"), panel.Wrong, "a wrong password");
        panel.First = "x1";
        panel.OffCommand.Execute(null);
        await Told();
        Book.AddSheetCommand.Execute(null);
        Same("False|3", $"{Book.Book.IsStructureLocked}|{Book.Book.Sheets.Count}", "off, and a sheet can be added");
        Book.ClosePanel();
    }

    private async Task LettersInACell()
    {
        await NewBook();
        Fill("A1", ["alma piros"], ["12"], ["H2O és m2"], [""]);
        Go("A1");
        // In the cell: letters chosen while typing.
        View.Grid.Editor.Begin(null, enterMode: false);
        View.Grid.Editor.Box.Select(5, 5);
        Book.TextColorCommand.Execute(0xC00000);
        await Settle();
        Check(View.Grid.Editor.Session is null && Said == Loc.Get("Letters_Done"), "the chosen letters change, and the cell shows it");
        Same("[]alma [C00000]piros", LettersOf("A1"), "only those");
        Go("E9");
        await Shot("letters-in-cell", View.Grid);
        Go("A1");
        View.Grid.Editor.Begin(null, enterMode: false);
        View.Grid.Editor.Box.Select(0, 4);
        Check(View.Grid.Editor.OnKey(Key.B, ModifierKeys.Control), "Ctrl+B on chosen letters");
        Same("[b]alma[] [C00000]piros", LettersOf("A1"), "by the keys");
        View.Grid.Editor.Begin(null, enterMode: false);
        View.Grid.Editor.Box.Select(0, 4);
        View.Grid.Editor.OnKey(Key.B, ModifierKeys.Control);
        Same("[]alma [C00000]piros", LettersOf("A1"), "pressed again it is plain");
        // Typed and changed at once.
        View.Grid.Editor.Begin("sárga alma", enterMode: false);
        View.Grid.Editor.Box.Select(0, 5);
        Book.ItalicCommand.Execute(null);
        Same("[i]sárga[] alma", LettersOf("A1"), "typed, and a part of it slanted");
        Go("A2");
        View.Grid.Editor.Begin(null, enterMode: false);
        View.Grid.Editor.Box.Select(0, 1);
        Book.BoldCommand.Execute(null);
        Check(Said == Loc.Get("Letters_OnlyTexts") && !Book.Look.Bold, "a number has no letters of its own: " + Said);

        // In the panel.
        Go("A3");
        View.Grid.Editor.Begin(null, enterMode: false);
        View.Grid.Editor.Box.Select(1, 1);
        Book.LettersCommand.Execute(null);
        await Settle(200);
        var panel = (LettersPanel)Book.Panel!;
        Same((1, 1), panel.Chosen, "what was chosen in the cell is chosen in the panel");
        var box = All<LettersBox>(View.SidePanel).Single();
        Same("2", box.Selection.Text, "and in its field");
        panel.SubCommand.Execute(null);
        await Settle();
        Check(panel is { IsSub: true, IsSuper: false } && box.Selection.Text == "2", "below the line, and still chosen");
        box.Selection.Select(box.Document.ContentStart, box.Document.ContentStart);
        Check(!panel.HasChosen && !panel.BoldCommand.CanExecute(null) && panel.ChosenText == Loc.Get("Letters_Choose"), "nothing chosen, nothing to press");
        panel.Chosen = (8, 1);
        await Settle();
        Same("2", box.Selection.Text, "chosen from outside");
        panel.SuperCommand.Execute(null);
        await Settle();
        Same("[]H[_]2[]O és m[^]2", LettersOf("A3"), "H₂O and m²");
        await Shot("letters");
        await Shot("letters-panel", WholePanel);
        Usable("letters inside a cell");
        panel.AllCommand.Execute(null);
        panel.LargerCommand.Execute(null);
        await Settle();
        Same("12", panel.SizeText, "all of them larger");
        Same("[12]H[_,12]2[12]O és m[^,12]2", LettersOf("A3"), "each keeps the rest of its look");
        panel.AlikeCommand.Execute(null);
        await Settle();
        Check(LettersOf("A3") == "[12]H2O és m2" && !panel.AlikeCommand.CanExecute(null), "all alike again");
        Go("A4");
        await Settle();
        Same(Loc.Get("Letters_Empty"), panel.Problem, "an empty cell");
        Go("A2");
        await Settle();
        Same(Loc.Get("Letters_OnlyTexts"), panel.Problem, "a number");
        // A text in two lines.
        Book.Editor.SetInput(Sheet, 3, 0, "első sor\nmásodik sor");
        Go("A4");
        await Settle();
        panel.Chosen = (9, 7);
        await Settle();
        Same("második", box.Selection.Text, "a word in the second line");
        panel.UnderlineCommand.Execute(null);
        Same("[]első sor\n[u]második[] sor", LettersOf("A4"), "underlined");
        // The keyboard: Shift and the arrows, as anywhere.
        box.Focus();
        box.CaretPosition = box.Document.ContentStart;
        System.Windows.Documents.EditingCommands.SelectRightByWord.Execute(null, box);
        await Settle();
        Same("első", panel.Chosen is var (s, n) ? "első sor\nmásodik sor".Substring(s, n).Trim() : "", "chosen with the keys");
        Book.ClosePanel();
        // Raising a whole cell, from the list of the button.
        Go("A1");
        Book.RaiseCommand.Execute(Raise.Super);
        Same("[^,i]sárga[^] alma", LettersOf("A1").Replace("[i,^]", "[^,i]"), "all of a cell above the line");
        Book.RaiseCommand.Execute(Raise.Super);
        Check(Book.Look.Raise == Raise.None, "and back");
    }

    /// <summary>The parts of the text of a cell, each with what is not plain about it.</summary>
    private string LettersOf(string cell)
    {
        A1.TryCell(cell, out var r, out var c);
        var text = Book.Editor.LettersOf(Sheet, r, c)!;
        var plain = Book.Book.Styles[0];
        return string.Concat(text.Parts(Book.Book.Styles[Sheet.StyleAt(r, c)]).Select(p =>
        {
            var l = p.Look;
            string[] words = [l.Raise == Raise.Super ? "^" : l.Raise == Raise.Sub ? "_" : "", l.Bold ? "b" : "", l.Italic ? "i" : "", l.Underline != Underline.None ? "u" : "", l.Strike ? "s" : "", l.Color is { } color ? color.Hex : "", l.FontSize != plain.FontSize ? $"{l.FontSize:0.#}" : ""];
            return $"[{string.Join(",", words.Where(w => w.Length > 0))}]{text.Text.Substring(p.Start, p.Length)}";
        }));
    }

    private async Task NamedStyles()
    {
        await NewBook();
        Fill("A1", ["Kiadások", ""], ["Kenyér", "890"], ["Összesen", "890"]);
        Go("A1:B1");
        Book.StylesCommand.Execute(null);
        await Settle(200);
        var panel = (StylesPanel)Book.Panel!;
        Same("Good, Data, Titles, Colors, Numbers", string.Join(", ", panel.Rows.Select(r => r.Tiles[0].Style.Group)), "in groups");
        Same(46, panel.Rows.Sum(r => r.Tiles.Count), "all of Excel's styles");
        await Shot("styles-panel", WholePanel);
        Usable("cell styles");
        StyleTile Tile(string name) => panel.Rows.SelectMany(r => r.Tiles).First(t => t.Text == name);
        void Choose(string name) => panel.Rows.First(r => r.Tiles.Any(t => t.Text == name)).Chosen = Tile(name);
        var position = Book.Book.History.Position;
        Choose("Címsor 2");
        await Settle();
        Choose("Címsor 1");
        await Settle();
        Check(Book.Look is { FontSize: 15, Bold: true } && panel.NowText.Contains("Címsor 1", StringComparison.Ordinal) && panel.Rows[2].Chosen?.Text == "Címsor 1", "a title: " + panel.NowText);
        Shell.UndoCommand.Execute(null);
        await Settle();
        Same(position, Book.Book.History.Position, "trying several is one step");
        Choose("Címsor 1");
        Go("A3:B3");
        await Settle();
        Choose("Összesen");
        Go("B2");
        await Settle();
        Choose("Pénznem [0]");
        await Settle();
        Same("890 Ft", Money("B2").Trim(), "money");
        await Shot("styles");
        // One of one's own.
        Go("D1");
        Type("fontos");
        Go("D1");
        Book.FillColorCommand.Execute(0xFFE08A);
        Book.BoldCommand.Execute(null);
        panel.NewName = "Rossz";
        panel.KeepCommand.Execute(null);
        Check(Said == Loc.F("refused.styleTaken", "Rossz") && panel.NewName == "Rossz", "the name is taken: " + Said);
        panel.NewName = "Fontos dolog";
        panel.KeepCommand.Execute(null);
        await Settle();
        Check(panel.HasOwn && panel.Rows[0].Title == Loc.Get("StyleGroup_Own") && panel.Rows[0].Chosen?.Text == "Fontos dolog" && panel.NewName.Length == 0, "made, and at the top of the list");
        Go("A2");
        await Settle();
        Check(!panel.HasOwn, "another cell has it not");
        Choose("Fontos dolog");
        await Settle();
        Go("D1");
        Book.FillColorCommand.Execute(0xB7E1CD);
        await Settle();
        panel.ChangeCommand.Execute(null);
        await Settle();
        Go("A2");
        Same(new Rgb(0xB7E1CD), Book.Look.Fill, "the other cell has changed with the style");
        await Settle();
        await Shot("styles-own", WholePanel);
        Usable("a style of one's own");
        panel.DeleteCommand.Execute(null);
        await Settle();
        Check(!panel.HasOwn && Book.Look.Fill == new Rgb(0xB7E1CD) && panel.Rows.All(r => r.Tiles.All(t => !t.Style.IsOwn)), "gone from the list, the cell looks as before");
        panel.PlainCommand.Execute(null);
        await Settle();
        Check(Book.Look is { Fill: null, Bold: false }, "back to the plain look");
        Book.ClosePanel();
    }

    private async Task CheckBoxes()
    {
        await NewBook();
        Fill("A1", ["Tennivaló", "Kész"], ["bevásárlás", ""], ["mosás", ""], ["levél", ""], ["Kész van:", "=DARABTELI(B2:B4;IGAZ)"]);
        Go("B2:B4");
        Book.BoxesCommand.Execute(null);
        await Settle();
        Check(Said == Loc.Get("Box_Made") && Sheet.BoxAt(1, 1) == false && Sheet.BoxAt(3, 1) == false, "boxes: " + Said);
        await Shot("boxes");
        Point Box(int row) => View.Grid.RectOf(row, 1) is { } r ? CellPainter.BoxAt(Sheet.LookAt(row, 1), r, 1, Book.Zoom) is var b ? new Point(b.X + (b.Width / 2), b.Y + (b.Height / 2)) : default : default;
        Click(Box(2));
        await Settle();
        Same("False|True|False|1", $"{Sheet.BoxAt(1, 1)}|{Sheet.BoxAt(2, 1)}|{Sheet.BoxAt(3, 1)}|{Shown("B5")}", "a click ticks the box");
        Same("B3", Book.PlaceName, "and goes there");
        Click(Box(2));
        await Settle();
        Same(false, Sheet.BoxAt(2, 1), "another one takes the tick away");
        // Beside the box a click only goes to the cell.
        var cell = View.Grid.RectOf(3, 1)!.Value;
        Click(new Point(cell.X + 6, cell.Y + (cell.Height / 2)));
        await Settle();
        Same("B4|False", $"{Book.PlaceName}|{Sheet.BoxAt(3, 1)}", "beside the box nothing is ticked");
        Check(View.Grid.Press(Key.Space, ModifierKeys.None), "the space bar");
        Same(true, Sheet.BoxAt(3, 1), "ticks as well");
        Go("B2:B4");
        View.Grid.Press(Key.Space, ModifierKeys.None);
        Same("3", Shown("B5"), "all of a selection at once, as the active one");
        Shell.UndoCommand.Execute(null);
        await Settle();
        Same("1", Shown("B5"), "one step back");
        Check(Book.SpokenCell(3, 1).Contains(Loc.Get("Cell_BoxOn"), StringComparison.Ordinal) && Book.SpokenCell(1, 1).Contains(Loc.Get("Cell_BoxOff"), StringComparison.Ordinal), "read out: " + Book.SpokenCell(3, 1));
        await ToggledByAScreenReader();
        // Delete: first the ticks, then the boxes.
        Go("B2:B4");
        View.Grid.Press(Key.Delete, ModifierKeys.None);
        Same("0|False", $"{Shown("B5")}|{Sheet.BoxAt(3, 1)}", "Delete takes the ticks away");
        View.Grid.Press(Key.Delete, ModifierKeys.None);
        Check(Sheet.BoxAt(3, 1) is null && Shown("B4").Length == 0, "once more, and the boxes are gone");
        Shell.UndoCommand.Execute(null);
        await Settle();
        Same(false, Sheet.BoxAt(3, 1), "and back");
        Book.BoxesCommand.Execute(null);
        Check(Sheet.BoxAt(3, 1) is null && Said == Loc.Get("Box_Gone"), "the button takes them away, too");
        // A box that a formula ticks.
        Go("C2");
        Type("=A2=\"bevásárlás\"");
        Go("C2");
        Book.BoxesCommand.Execute(null);
        View.Grid.Press(Key.Space, ModifierKeys.None);
        Same($"True|{Loc.Get("Box_Formula")}", $"{Sheet.BoxAt(1, 2)}|{Said}", "what a formula says cannot be ticked by hand");
        // On an ordinary cell the space bar begins a text, as ever.
        Go("D9");
        Check(!View.Grid.Press(Key.Space, ModifierKeys.None), "elsewhere a space is a space");
        // Locked on a protected sheet.
        Go("B2:B4");
        Book.BoxesCommand.Execute(null);
        Go("B2");
        Book.OpenCellsCommand.Execute(null);
        Book.Editor.Protect(Sheet, Permissions.None);
        View.Grid.Press(Key.Space, ModifierKeys.None);
        Go("B3");
        View.Grid.Press(Key.Space, ModifierKeys.None);
        Same("True|False", $"{Sheet.BoxAt(1, 1)}|{Sheet.BoxAt(2, 1)}", "on a protected sheet only an open one");
    }

    /// <summary>Through Windows, as a screen reader does it.</summary>
    private async Task ToggledByAScreenReader()
    {
        Go("B2");
        await Settle();
        var handle = new System.Windows.Interop.WindowInteropHelper(_window).Handle;
        var (before, after) = await Task.Run(() =>
        {
            var cell = AutomationElement.FromHandle(handle).FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "B2"));
            if (cell?.TryGetCurrentPattern(TogglePattern.Pattern, out var pattern) != true || pattern is not TogglePattern box)
            {
                return ("none", "none");
            }
            var was = box.Current.ToggleState.ToString();
            box.Toggle();
            return (was, box.Current.ToggleState.ToString());
        });
        Same("Off|On", $"{before}|{after}", "a screen reader sees a box and ticks it");
        await Settle();
        Same(true, Sheet.BoxAt(1, 1), "in the sheet, too");
        Shell.UndoCommand.Execute(null);
        await Settle();
    }

    /// <summary>All of it in every theme and with the largest letters, on paper and in a PDF.</summary>
    private async Task LockLooks()
    {
        await NewBook();
        Fill("A1", ["Betűk", "Doboz", "Stílusok"], ["m2 és H2O", "", "Jó"], ["alma piros nagy", "", "Rossz"], ["x2 + y2 = z2", "", "Semleges"], ["hosszú szöveg két sorban, benne m3", "", "Bevitel"], ["mind fent", "", "Ellenőrzőcella"], ["jobbra m2", "", "Összesen"]);
        void Letters(string cell, int start, int length, StyleChange change)
        {
            A1.TryCell(cell, out var r, out var c);
            Book.Editor.SetLetters(Sheet, r, c, start, length, change);
        }
        Letters("A2", 1, 1, new StyleChange { Raise = Raise.Super });
        Letters("A2", 7, 1, new StyleChange { Raise = Raise.Sub });
        Letters("A3", 5, 5, new StyleChange { Color = 0xC00000, Bold = true });
        Letters("A3", 11, 4, new StyleChange { FontSize = 18, Underline = Underline.Single });
        foreach (var at in new[] { 1, 6, 11 })
        {
            Letters("A4", at, 1, new StyleChange { Raise = Raise.Super, Color = 0x0B57D0 });
        }
        Letters("A5", 33, 1, new StyleChange { Raise = Raise.Super });
        Letters("A7", 8, 1, new StyleChange { Raise = Raise.Super });
        Go("A5");
        Book.WrapCommand.Execute(null);
        Go("A6");
        Book.RaiseCommand.Execute(Raise.Super);
        Go("A7");
        Book.AlignCommand.Execute(HAlign.Right);
        Go("B2:B7");
        Book.BoxesCommand.Execute(null);
        Go("B3:B5");
        Book.Tick(Book.Place.Areas, true);
        Go("B4");
        Book.TextColorCommand.Execute(0x2E7D32);
        Go("B5");
        Book.FillColorCommand.Execute(0x1F3864);
        Go("B6");
        Book.AlignCommand.Execute(HAlign.Left);
        Go("B7");
        Book.FontSize = "20";
        for (var r = 1; r < 7; r++)
        {
            Go($"C{r + 1}");
            Book.Editor.ApplyStyle(Sheet, Book.Place.Areas, Book.Editor.CellStyles.First(s => s.Name == Shown($"C{r + 1}")));
        }
        Book.Editor.SetWidth(Sheet, 0, 0, 24);
        Book.Editor.SetWidth(Sheet, 2, 2, 20);
        // The rows have grown with raised letters and larger ones.
        await Settle();
        double Height(int row) => View.Grid.Metrics.RowHeight(row) * 0.75;
        Check(Height(1) > 15.5 && Height(1) < 21 && Height(2) > 22 && Height(4) > 29, $"rows with raised letters are higher: {Height(1):0.#}, {Height(2):0.#}, {Height(4):0.#} (Excel: 18 for the first)");
        Go("E1");
        foreach (var (theme, percent, name) in new[] { (ThemeChoice.Light, 100, "light"), (ThemeChoice.Dark, 100, "dark"), (ThemeChoice.Neon, 100, "neon"), (ThemeChoice.Light, 250, "250"), (ThemeChoice.Dark, 250, "dark-250") })
        {
            host.Settings.Update(s => (s.Theme, s.TextScale) = (theme, percent / 100.0));
            Appearance.ApplyTheme(theme);
            await Settle(300);
            Book.Zoom = percent == 100 ? 1.6 : 1;
            await Shot($"looks-{name}", View.Grid);
            foreach (var (what, open) in new (string, Action)[] { ("protect", () => Book.ProtectCommand.Execute(null)), ("book", () => Book.ProtectBookCommand.Execute(null)), ("letters", () => Book.LettersCommand.Execute(null)), ("styles", () => Book.StylesCommand.Execute(null)), ("unlock", () => Book.Open(new UnlockPanel(Book, false))) })
            {
                Go("A3");
                open();
                await OnePanel(what, name);
            }
        }
        host.Settings.Update(s => (s.Theme, s.TextScale) = (ThemeChoice.Light, 1));
        Appearance.ApplyTheme(ThemeChoice.Light);
        Book.Zoom = 1;
        await Settle(200);
        File.WriteAllBytes(Path.Combine(OutDir, "looks.xlsx"), XlsxWriter.Write(Book.Book));
        var pages = WholeBook(Book);
        SavePages(pages, "looks-paper");
        var path = Path.Combine(OutDir, "looks.pdf");
        WritePdf(pages, path, "Kinézet");
        var drawn = new DrawnPdf(path);
        for (var i = 0; i < pages.PageCount; i++)
        {
            var (squares, most) = await Apart(pages, drawn, i, Path.Combine(OutDir, $"looks-{i + 1}"));
            Check(squares <= 0.5 && most <= 90, $"page {i + 1} of the PDF is the printed page: {squares:0.00} {most:0}");
        }
    }
}
