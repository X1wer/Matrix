// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Matrix.Common.Settings;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI;
using Matrix.Sheets.UI.Panels;
using Matrix.Sheets.UI.Printing;

namespace Matrix.App;

/// <summary>Several sheets worked on together: that the user always sees it, is asked before anything unseen is lost, and gets out of it easily. And the numbers of several sheets on one.</summary>
internal sealed partial class UiTest
{
    private async Task Together()
    {
        // One of them alone: MATRIX_UI_ONLY=3.
        var only = Environment.GetEnvironmentVariable("MATRIX_UI_ONLY");
        var all = new Func<Task>[] { ChoosingSheets, TypingOnAll, CommandsForAll, NotForAll, TogetherPanelWork, Gathering, GatheringHere, TogetherLooks };
        for (var i = 0; i < all.Length; i++)
        {
            if (string.IsNullOrEmpty(only) || only.Contains((char)('1' + i)))
            {
                await all[i]();
            }
        }
    }

    private Border TogetherBar => (Border)View.FindName("TogetherBar");

    /// <summary>What the bar says, as long as it can be seen.</summary>
    private string TogetherSaid => TogetherBar.IsVisible ? string.Join(" | ", All<TextBlock>(TogetherBar).Where(t => t.IsVisible && Above<Button>(t) is null).Select(t => t.Text)) : "";

    private Sheet Sheet_(string name) => Book.Book.FindSheet(name)!;

    private string On(string sheet, string cell) => A1.TryCell(cell, out var r, out var c) ? Book.Editor.Shown(Sheet_(sheet), r, c) : "";

    private string OnAll(string cell) => string.Join("; ", Book.Book.Sheets.Where(s => s.IsWorksheet).Select(s => On(s.Name, cell)));

    private void PressTab(string sheet, ModifierKeys keys = ModifierKeys.None) => View.PressTab(Sheet_(sheet), keys);

    /// <summary>Four months with the same list, and a sheet of another kind.</summary>
    private async Task FourMonths()
    {
        await NewBook();
        string[] names = ["Január", "Február", "Március", "Április", "Jegyzet"];
        for (var i = 0; i < names.Length; i++)
        {
            if (i > 0)
            {
                Book.AddSheetCommand.Execute(null);
                await Settle(20);
            }
            Book.Editor.RenameSheet(Sheet, names[i]);
            if (i < 4)
            {
                Fill("A1", ["Tétel", "Összeg"], ["Rezsi", $"{100 * (i + 1)}"], ["Étel", $"{1000 * (i + 1)}"]);
            }
        }
        Book.Show(Sheet_("Január"));
        Go("A1");
        await Settle();
    }

    private async Task ChoosingSheets()
    {
        await FourMonths();
        Same("", TogetherSaid, "nothing is said while one sheet is worked on");
        PressTab("Március", ModifierKeys.Control);
        await Settle();
        Same("Január, Március", string.Join(", ", Book.Editor.Together.Select(s => s.Name)), "Ctrl and a click: the sheet joins the one in front");
        Same("Január", Sheet.Name, "the one in front stays in front");
        Check(TogetherSaid.StartsWith("2 munkalap együtt: Január, Március", StringComparison.Ordinal), $"the bar says so: {TogetherSaid}");
        Same("Január True; Február False; Március True; Április False; Jegyzet False", string.Join("; ", Book.Tabs.Select(t => $"{t.Name} {t.IsTogether}")), "their tabs are marked");
        Same("Március, együtt a többivel", Book.Tabs[2].Spoken, "and a screen reader hears it");
        var name = All<TextBlock>(TogetherBar).First(t => t.Name == "TogetherNames");
        Check(name.FontSize >= 19 && name.FontWeight == FontWeights.Bold && TogetherBar.ActualHeight > 45, $"in large letters ({name.FontSize}, {TogetherBar.ActualHeight:0} high)");
        await Shot("two-together");
        PressTab("Április", ModifierKeys.Shift);
        Same("Január, Február, Március, Április", string.Join(", ", Book.Editor.Together.Select(s => s.Name)), "Shift and a click: all up to there");
        PressTab("Február", ModifierKeys.Control);
        Same("Január, Március, Április", string.Join(", ", Book.Editor.Together.Select(s => s.Name)), "Ctrl and a click once more takes one out");

        // The same cells stay selected on another one of them.
        Go("B2:B3");
        PressTab("Március");
        await Settle();
        Same("Március B2:B3 3", $"{Sheet.Name} {A1.Range(Book.Place.Area)} {Book.Editor.Together.Count}", "another one of them comes to the front with the same cells selected");
        Check(TogetherSaid.Contains("B2:B3", StringComparison.Ordinal) && TogetherSaid.Contains("cellák mind a 3 lapon változnak", StringComparison.Ordinal) && TogetherSaid.Contains("4 cellában más van", StringComparison.Ordinal), $"which cells change, and that something else stands there: {TogetherSaid}");
        Go("B2");
        await Settle();
        Check(TogetherSaid.Contains("A B2 cella mind a 3 lapon", StringComparison.Ordinal) && TogetherSaid.Contains("Január: 100; Április: 400", StringComparison.Ordinal), $"for a single cell what it holds on the others: {TogetherSaid}");
        Go("A1");
        await Settle();
        Check(TogetherSaid.Contains("ugyanez áll itt", StringComparison.Ordinal), $"that it is the same: {TogetherSaid}");
        Go("E9");
        await Settle();
        Check(TogetherSaid.Contains("ez most üres", StringComparison.Ordinal), $"or empty: {TogetherSaid}");

        // Ways out: a sheet that is none of them, Escape, the button.
        PressTab("Jegyzet");
        await Settle();
        Check(!Book.IsTogether && Sheet.Name == "Jegyzet" && TogetherSaid.Length == 0 && Shell.Toast!.Contains("Jegyzet", StringComparison.Ordinal), $"going to another sheet ends it, and says so: {Shell.Toast}");
        PressTab("Január");
        View.Grid.Press(Key.PageDown, ModifierKeys.Control | ModifierKeys.Shift);
        View.Grid.Press(Key.PageDown, ModifierKeys.Control | ModifierKeys.Shift);
        Same("Január, Február, Március", string.Join(", ", Book.Editor.Together.Select(s => s.Name)), "with the keys the next ones join");
        Check(Key_(Key.Escape) && !Book.IsTogether, "Escape ends it");
        PressTab("Február", ModifierKeys.Control);
        await Settle();
        PressButton((Button)View.FindName("ApartButton"));
        await Settle();
        Check(!Book.IsTogether && !TogetherBar.IsVisible && Focused is not null && View.Grid.IsFocused, "so does the button, and the keyboard goes back to the sheet");
        Book.CopyCommand.Execute(null);
        PressTab("Február", ModifierKeys.Control);
        Key_(Key.Escape);
        Check(Book.IsTogether && Book.CopiedArea is null, "Escape first takes the frame of what was copied");
        Key_(Key.Escape);
        Check(!Book.IsTogether, "and then ends it");
        // A formula is typed, and cells are pointed at on another sheet: that is no leaving.
        PressTab("Február", ModifierKeys.Control);
        Go("D1");
        View.Grid.Editor.Begin("=", enterMode: true);
        PressTab("Jegyzet");
        View.Grid.Editor.PointTo(new CellPos(0, 0), false);
        View.Grid.Editor.OnKey(Key.Enter, ModifierKeys.None);
        await Settle();
        Check(Book.IsTogether && Sheet.Name == "Január", "pointing at a cell of another sheet does not end it");
        Same("=Jegyzet!A1; =Jegyzet!A1", string.Join("; ", Book.Editor.Together.Select(s => Book.Editor.EditText(s, 0, 3))), "and the formula is on both");
    }

    private async Task TypingOnAll()
    {
        await FourMonths();
        PressTab("Április", ModifierKeys.Shift);
        var before = Book.Book.History.Position;
        Go("A4");
        Type("Összesen", Key.Tab);
        await Settle();
        Check(!Shell.HasDialog && OnAll("A4") == "Összesen; Összesen; Összesen; Összesen; ", $"where nothing stands nobody is asked: {OnAll("A4")}");
        Type("=SZUM(B2:B3)");
        await Settle();
        Same("1100; 2200; 3300; 4400; ", OnAll("B4").Replace(((char)160).ToString(), ""), "a formula means the cells of its own sheet");
        Shell.UndoCommand.Execute(null);
        Shell.UndoCommand.Execute(null);
        Same((before, "; ; ; ; "), (Book.Book.History.Position, OnAll("A4")), "each is one step for all of them");
        Shell.RedoCommand.Execute(null);
        Same("Összesen; Összesen; Összesen; Összesen; ", OnAll("A4"), "done again on all of them");
        Check(Book.IsTogether, "they stay together");

        // Something else stands there on the others.
        var kept = OnAll("B2");
        Go("B2");
        Type("5");
        await Answer(-1);
        Check(OnAll("B2") == kept && View.Grid.Editor.Session is not null && View.Grid.Editor.Text == "5", "not after all: nothing is written, and typing goes on");
        View.Grid.Editor.OnKey(Key.Enter, ModifierKeys.None);
        await Settle();
        var asked = Shell.Dialog!;
        Check(asked.Text.Contains("Február, B2: 200", StringComparison.Ordinal) && asked.Text.Contains("Április, B2: 400", StringComparison.Ordinal), $"the question names what would be lost: {asked.Text.ReplaceLineEndings(" / ")}");
        Usable("the question about the other sheets");
        await Shot("other-content");
        await Answer(1);
        Same(("5; 5; 5; 5; ", "B3"), (OnAll("B2"), Book.Place.Active.ToString()), "all of them, and on to the next cell");
        Shell.UndoCommand.Execute(null);
        Same(kept, OnAll("B2"), "one undo brings all of it back");
        Go("B2");
        Type("7", Key.Tab);
        await Answer(0);
        Same(("7; 200; 300; 400; ", false, "C2"), (OnAll("B2"), Book.IsTogether, Book.Place.Active.ToString()), "only the one in front, and they are apart then");
        Shell.UndoCommand.Execute(null);

        // Looking at a cell writes nothing.
        PressTab("Április", ModifierKeys.Shift);
        Go("B3");
        View.Grid.Press(Key.F2, ModifierKeys.None);
        View.Grid.Editor.OnKey(Key.Enter, ModifierKeys.None);
        await Settle();
        Check(!Shell.HasDialog && OnAll("B3") == "1000; 2000; 3000; 4000; ", $"F2 and Enter leaves the others alone: {OnAll("B3")}");
        // A wrong formula is told of before anything is asked.
        Go("B2");
        Type("=HA(1>");
        await Settle();
        Check(!Shell.HasDialog && Book.Problem is { Length: > 0 }, "a wrong formula is explained first");
        View.Grid.Editor.Cancel();
        // Ctrl+Enter into all selected cells.
        Go("D2:E3");
        View.Grid.Editor.Begin("x", enterMode: true);
        View.Grid.Editor.OnKey(Key.Enter, ModifierKeys.Control);
        await Settle();
        Same("x; x; x; x; ", OnAll("E3"), "Ctrl+Enter fills the selection on all of them");
        // A long number makes the columns wider everywhere, in the same step.
        Go("G1");
        Type("123456789012 Ft");
        await Settle();
        Check(new[] { "Január", "Április" }.All(n => Sheet_(n).ColumnAt(6)?.Width > 10), $"columns grow on all of them: {Sheet_("Január").ColumnAt(6)?.Width}, {Sheet_("Április").ColumnAt(6)?.Width}");
        Shell.UndoCommand.Execute(null);
        Check(Sheet_("Április").ColumnAt(6)?.Width is null && OnAll("G1") == "; ; ; ; ", "one undo for that, too");

        // The formula points at another sheet, which is in front when the question comes: it is about the one that is typed on.
        Go("B2");
        View.Grid.Editor.Begin("=", enterMode: true);
        PressTab("Jegyzet");
        View.Grid.Editor.PointTo(new CellPos(0, 0), false);
        View.Grid.Editor.OnKey(Key.Enter, ModifierKeys.None);
        await Settle();
        Check(Shell.Dialog?.Choices[0].Text.Contains("Január", StringComparison.Ordinal) == true, $"the question names the sheet that is typed on: {Shell.Dialog?.Choices[0].Text}");
        await Answer(0);
        Check(!Book.IsTogether && Sheet.Name == "Január" && Shell.Toast!.Contains("Január", StringComparison.Ordinal) && Book.Editor.EditText(Sheet, 1, 1) == "=Jegyzet!A1" && On("Február", "B2") == "200", $"and so does what comes after it: {Shell.Toast}");
        Shell.UndoCommand.Execute(null);

        // Two questions about one text, the check of the cell and the other sheets: each is asked once.
        Book.Editor.SetCheck(Sheet_("Január"), null, [new Area(1, 1, 1, 1)], new CheckDraft(CheckKind.Whole) { Comparison = Comparison.Less, First = "50", Level = CheckLevel.Ask });
        PressTab("Február", ModifierKeys.Control);
        Go("B2");
        Type("77");
        for (var i = 0; i < 4 && View.Grid.Editor.Session is not null; i++)
        {
            await Settle();
            Note($"      question {i + 1}: {Shell.Dialog?.Title}");
            await Answer(Shell.Dialog?.Choices.Count == 2 ? 1 : 0);
        }
        Check(View.Grid.Editor.Session is null && On("Január", "B2") == "77" && On("Február", "B2") == "77", "both answers count, and typing comes to an end");
        Shell.UndoCommand.Execute(null);

        // The yes for one cell is none for all that are selected.
        Go("B2:B3");
        Type("88");
        for (var i = 0; i < 2 && Shell.Dialog?.Choices.Count == 2; i++)
        {
            await Answer(1);
            await Settle();
        }
        Check(Shell.Dialog?.Choices.Count == 1, $"the check asks after the sheets have been: {Shell.Dialog?.Title}");
        await Answer(-1);
        View.Grid.Editor.OnKey(Key.Enter, ModifierKeys.Control);
        await Settle();
        Check(Shell.Dialog?.Text.Contains("2 cella", StringComparison.Ordinal) == true && On("Február", "B3") == "2000", $"asked once more, about both cells: {Shell.Dialog?.Text.ReplaceLineEndings(" / ")}");
        await Answer(-1);
        View.Grid.Editor.Cancel();

        // A check on one of the others stops all of them, and says where.
        Book.Leave();
        Book.Editor.SetCheck(Sheet_("Március"), null, [new Area(9, 0, 9, 0)], new CheckDraft(CheckKind.Whole) { Comparison = Comparison.Greater, First = "10" });
        PressTab("Április", ModifierKeys.Shift);
        Go("A10");
        Type("5");
        await Settle();
        Check(Book.Problem?.StartsWith("Március, A10: ", StringComparison.Ordinal) == true && OnAll("A10") == "; ; ; ; ", $"the check of another sheet is named: {Book.Problem}");
        View.Grid.Editor.Cancel();
    }

    private async Task CommandsForAll()
    {
        await FourMonths();
        PressTab("Április", ModifierKeys.Shift);
        CellStyle LookOf(string sheet, string cell) => A1.TryCell(cell, out var r, out var c) ? Book.Book.Styles[Sheet_(sheet).StyleAt(r, c)] : throw new ArgumentException(cell);
        bool Every(Func<string, bool> test) => new[] { "Január", "Február", "Március", "Április" }.All(test);
        void Undo()
        {
            Shell.UndoCommand.Execute(null);
        }
        var start = Book.Book.History.Position;
        Go("A1:B1");
        Book.BoldCommand.Execute(null);
        Check(Every(n => LookOf(n, "B1").Bold) && !LookOf("Jegyzet", "B1").Bold, "bold on all of them, and not on the one that is not with them");
        Book.FillColorCommand.Execute(0xFFFF00);
        Book.BorderCommand.Execute(BorderKind.All);
        Book.AlignCommand.Execute(Matrix.Sheets.Model.HAlign.Center);
        Go("B2:B3");
        Book.FormatCommand.Execute("#,##0\\ \"Ft\"");
        await Settle();
        Check(Every(n => LookOf(n, "A1") is { Fill: not null, HAlign: Matrix.Sheets.Model.HAlign.Center } l && l.Top.Visible) && On("Április", "B3").EndsWith("Ft", StringComparison.Ordinal), "colour, lines, place and format, too");
        for (var i = 0; i < 5; i++)
        {
            Undo();
        }
        Same(start, Book.Book.History.Position, "five steps, not twenty");
        Go("A2");
        Book.InsertRowsCommand.Execute(null);
        Same("Rezsi; Rezsi; Rezsi; Rezsi; ", OnAll("A3"), "a row is put in on all of them");
        Undo();
        Go("B:B");
        Book.InsertColsCommand.Execute(null);
        Same("100; 200; 300; 400; ", OnAll("C2"), "a column, too");
        Undo();
        Book.SetWidth((0, 0), 33);
        Check(Every(n => Sheet_(n).ColumnAt(0)?.Width == 33), "widths");
        Book.AutoWidth((0, 0));
        Check(Every(n => Sheet_(n).ColumnAt(0)?.Width < 20), "as wide as what is in them");
        Go("A3");
        Book.HideCommand.Execute("hideRows");
        Check(Every(n => Sheet_(n).Cells.Props(2).Hidden), "hidden rows");
        Book.HideCommand.Execute("showRows");
        Check(Every(n => !Sheet_(n).Cells.Props(2).Hidden), "shown again");
        Book.GridLinesCommand.Execute(null);
        Check(Every(n => !Sheet_(n).ShowGridLines), "grid lines");
        Book.GridLinesCommand.Execute(null);
        Book.FreezeCommand.Execute("row");
        Check(Every(n => Sheet_(n).FrozenRows == 1), "the head stays in sight");

        // What takes something away asks first, when it is something else on the others.
        await Settle();
        Go("A2:A3");
        Book.ClearCommand.Execute(null);
        await Settle();
        Check(!Shell.HasDialog && OnAll("A2") == "; ; ; ; ", "clearing what is the same everywhere needs no question");
        Undo();
        Go("A2:B3");
        Book.ClearCommand.Execute(null);
        await Settle();
        Check(Shell.Dialog?.Text.Contains("Február: 2 cella, az első B2: 200", StringComparison.Ordinal) == true, $"how much is there: {Shell.Dialog?.Text.ReplaceLineEndings(" / ")}");
        await Answer(-1);
        Same("100; 200; 300; 400; ", OnAll("B2"), "nothing happens without a yes");
        View.Grid.Press(Key.Delete, ModifierKeys.None);
        await Answer(1);
        Same("; ; ; ; ", OnAll("B2"), "with it all of them are cleared");
        Undo();
        Go("A2");
        Book.DeleteRowsCommand.Execute(null);
        await Answer(1);
        Same("1000; 2000; 3000; 4000; ", OnAll("B2"), "a row deleted on all of them");
        Undo();
        // Where a filter hides others there, the rows would not fit together afterwards; whole rows taken out as cells are no other case.
        Book.Leave();
        Book.Editor.ToggleFilter(Sheet_("Február"), new Area(0, 0, 2, 1));
        Book.Editor.SetFilter(Sheet_("Február"), new Area(0, 0, 2, 1), null, 0, new FilterChoice { Rules = [new FilterRule("equal", "Étel")] });
        PressTab("Április", ModifierKeys.Shift);
        Go("2:3");
        foreach (var delete in new Action[] { () => Book.DeleteRowsCommand.Execute(null), () => Book.DeleteCellsCommand.Execute(true) })
        {
            Shell.ShowToast("-");
            delete();
            await Settle(30);
            Check(!Shell.HasDialog && Shell.Toast?.Contains("Február", StringComparison.Ordinal) == true && OnAll("B2") == "100; 200; 300; 400; ", $"rows a filter hides on one of them: {Shell.Toast}");
        }
        Undo();
        Undo();
        // Undoing has gone to the sheet with the filter.
        PressTab("Január");
        PressTab("Április", ModifierKeys.Shift);
        Go("2:2");
        Book.DeleteCellsCommand.Execute(true);
        await Answer(1);
        Same("1000; 2000; 3000; 4000; ", OnAll("B2"), "without a filter it is deleted that way, too");
        Undo();

        // Copied once, pasted onto all.
        Go("A1:A3");
        Book.CopyCommand.Execute(null);
        await Settle();
        Go("D1");
        Book.PasteCommand.Execute(null);
        await Settle();
        Same(("Étel; Étel; Étel; Étel; ", "D1:D3"), (OnAll("D3"), A1.Range(Book.Place.Area)), "pasted onto all of them");
        Check(Book.CopiedArea is not null, "it can be pasted once more");
        Go("B1");
        Book.PasteCommand.Execute(null);
        await Answer(-1);
        Same("100; 200; 300; 400; ", OnAll("B2"), "over other amounts only after a yes");
        host.Clipboard.Set("7\t8\n9\t10");
        Go("F1");
        Book.PasteCommand.Execute(null);
        await Settle();
        Same("10; 10; 10; 10; ", OnAll("G2"), "from another program, too");
        // Filling and adding up.
        Go("F1:F2");
        Book.FillTo(new Area(0, 5, 3, 5), false);
        await Settle();
        Same("13; 13; 13; 13; ", OnAll("F4"), "filled on all of them");
        Go("B2:B4");
        Book.SumCommand.Execute("SUM");
        await Settle();
        Same("1100; 2200; 3300; 4400; ", OnAll("B4").Replace(((char)160).ToString(), ""), "each with its own sum");
        Go("A6:B6");
        Book.MergeCommand.Execute(null);
        await Settle();
        Check(Every(n => Sheet_(n).Merges.Count == 1), "merged on all of them");
        Go("A1:B4");
        Book.PrintAreaCommand.Execute(true);
        Check(Every(n => PageSettings.Of(Sheet_(n)).PrintArea is not null), "what is printed");
        Book.StylesCommand.Execute(null);
        await Settle(200);
        Go("A1");
        await Settle();
        var styles = (StylesPanel)Book.Panel!;
        void Choose(string name) => styles.Rows.First(r => r.Tiles.Any(t => t.Text == name)).Chosen = styles.Rows.SelectMany(r => r.Tiles).First(t => t.Text == name);
        var untried = Book.Book.History.Position;
        Choose("Címsor 1");
        Choose("Jó");
        Check(Every(n => LookOf(n, "A1") is { FontSize: 11, Fill: not null }), "a style of cells");
        // Apart now: the next one is for this sheet, and takes nothing from the others.
        PressButton((Button)View.FindName("ApartButton"));
        await Settle();
        Choose("Rossz");
        Check(LookOf("Február", "A1").Fill is { } good && LookOf("Január", "A1").Fill is { } bad && good != bad, "the others keep the style they were given together");
        Undo();
        PressTab("Április", ModifierKeys.Shift);
        Undo();
        Same(untried, Book.Book.History.Position, "trying several is one step, as ever");
        Book.ClosePanel();
        await Shot("all-changed");

        // The format picked up goes onto all of them.
        Go("A1");
        Book.ItalicCommand.Execute(null);
        Book.PaintFormatCommand.Execute(null);
        await Settle();
        Go("D1");
        Book.SelectionMade();
        await Settle();
        Check(Every(n => LookOf(n, "D1").Italic), $"a format painted onto all of them: {string.Join(", ", new[] { "Január", "Február", "Március", "Április" }.Select(n => LookOf(n, "A1").Italic + " " + LookOf(n, "D1").Italic))}; {Shell.Toast}");
    }

    private async Task NotForAll()
    {
        await FourMonths();
        PressTab("Február", ModifierKeys.Control);
        Go("A1:B3");
        var before = (Book.Book.History.Position, string.Join(",", Book.Book.Sheets.Select(s => s.Name)));
        async Task Refused(string what, Action act)
        {
            Shell.ShowToast("-");
            act();
            await Settle(30);
            Check(!Shell.HasDialog && Shell.Toast?.Contains("Csak ez a lap", StringComparison.Ordinal) == true && (Book.Book.History.Position, string.Join(",", Book.Book.Sheets.Select(s => s.Name))) == before && Book.IsTogether, $"{what} works on one sheet only: {Shell.Toast}");
            if (Book.Panel is not null)
            {
                Book.ClosePanel();
            }
        }
        await Refused("a filter", () => Book.ToggleFilterCommand.Execute(null));
        await Refused("a table", () => Book.TableCommand.Execute(null));
        await Refused("cutting", () => Book.CutCommand.Execute(null));
        await Refused("moving with the mouse", () => _ = Book.MoveCellsAsync(new Area(0, 0, 0, 0), new Area(5, 5, 5, 5), false));
        await Refused("a new sheet", () => Book.AddSheetCommand.Execute(null));
        await Refused("deleting a sheet", () => Book.SheetCommand.Execute("delete"));
        await Refused("hiding a sheet", () => Book.SheetCommand.Execute("hide"));
        await Refused("copying a sheet", () => Book.SheetCommand.Execute("copy"));
        await Refused("a form", () => Book.FormCommand.Execute(null));
        await Refused("reading a text file", () => Book.ImportCommand.Execute(null));
        await Refused("groups of rows", () => Book.GroupCommand.Execute("rows"));
        await Refused("check boxes", () => Book.BoxesCommand.Execute(null));
        await Refused("a name", () => Book.GoTo("Valami"));
        await Refused("a note", () => Book.NoteCommand.Execute(null));
        await Refused("a link", () => Book.LinkCommand.Execute(null));
        await Refused("a diagram", () => Book.NewChartCommand.Execute(null));
        await Refused("colouring rules", () => Book.RulesCommand.Execute(null));
        Check(Book.Panel is null, "a panel in which something would be filled in for nothing does not even open");
        // One that is open is entered and closed when sheets come together.
        Book.Leave();
        Go("D9");
        Book.NoteCommand.Execute(null);
        await Settle(100);
        ((NotePanel)Book.Panel!).Text = "nem vész el";
        PressTab("Február", ModifierKeys.Control);
        await Settle();
        Check(Book.IsTogether && Book.Panel is null && Sheet.Notes.At(8, 3)?.Text == "nem vész el", "what was typed into an open panel is kept, and the panel closed");
        // One that waits for its button would be lost: it has to be finished or closed first.
        Book.Leave();
        Book.SortPanelCommand.Execute(null);
        await Settle(100);
        var form = Book.Panel!;
        Check(form is { WorksTogether: false, IsEntered: false }, "a form is open");
        PressTab("Február", ModifierKeys.Control);
        await Settle(30);
        Check(!Book.IsTogether && Book.Panel == form && Shell.Toast?.Contains(form.Title, StringComparison.Ordinal) == true, $"nothing filled in there is lost: {Shell.Toast}");
        Book.ClosePanel();
        PressTab("Február", ModifierKeys.Control);
        Check(Book.IsTogether, "without it they come together");
        before = (Book.Book.History.Position, before.Item2);
        Go("A1:B3");
        Go("A1");
        await Refused("sorting", () => Book.SortCommand.Execute("down"));
        Book.ReplaceCommand.Execute(null);
        await Settle();
        var find = (FindPanel)Book.Panel!;
        (find.Text, find.With) = ("Rezsi", "Lakás");
        await Settle(300);
        await Refused("replacing", () => find.ReplaceAllCommand.Execute(null));
        // Recording goes on, and what is recorded is kept while they are together.
        Book.RecordCommand.Execute(null);
        await Settle();
        Go("D5");
        Type("fel");
        await Settle();
        Book.StopRecordingCommand.Execute(null);
        await Settle(200);
        var recorded = Book.Book.Recordings.FirstOrDefault()?.Recording;
        Same("Január, Február", recorded is null ? "none" : string.Join(", ", recorded.Steps.Select(s => s.On)), "a step for each sheet is recorded, and the recording is not lost");
        Book.ClosePanel();
        before = (Book.Book.History.Position, before.Item2);
        await Refused("playing it", () => Book.PlayCommand.Execute(Book.Book.Recordings[0]));

        // Protected sheets stay out.
        Book.Leave();
        Book.Editor.Protect(Sheet_("Március"), Permissions.None);
        await Settle();
        PressTab("Március", ModifierKeys.Control);
        Check(!Book.IsTogether && Shell.Toast!.Contains("védett", StringComparison.Ordinal), $"a protected sheet cannot join: {Shell.Toast}");
        PressTab("Április", ModifierKeys.Shift);
        Same("Január, Február, Április", string.Join(", ", Book.Editor.Together.Select(s => s.Name)), "and is passed over");
        Book.Show(Sheet_("Március"));
        PressTab("Április", ModifierKeys.Control);
        Check(!Book.IsTogether, "nor can it be the one in front");
        // It is protected again by undoing, while they are together.
        Book.Editor.Unprotect(Sheet_("Március"));
        PressTab("Április", ModifierKeys.Control);
        Check(Book.IsTogether, "without the protection it can");
        Shell.UndoCommand.Execute(null);
        await Settle();
        Check(!Book.IsTogether && !TogetherBar.IsVisible, "when the protection comes back by undoing, they are apart");
    }

    private async Task TogetherPanelWork()
    {
        await FourMonths();
        Book.Editor.Protect(Sheet_("Február"), Permissions.None);
        await Settle();
        Book.TogetherCommand.Execute(null);
        await Settle(200);
        var panel = (TogetherPanel)Book.Panel!;
        Same("Január (ezt látod most) True; Február (védett, ezért kimarad) False; Március False; Április False; Jegyzet False", string.Join("; ", panel.Sheets.Select(s => $"{s.Text} {s.IsOn}")), "the sheets to tick");
        Same("False False True True True", string.Join(' ', panel.Sheets.Select(s => s.CanChange)), "the one in front stays, the protected one cannot join");
        Usable("the panel of sheets together");
        panel.Sheets[2].IsOn = true;
        await Settle();
        Check(Book.IsTogether && TogetherBar.IsVisible && Book.Tabs[2].IsTogether, "a tick counts at once");
        await Shot("together-panel");
        panel.AllCommand.Execute(null);
        Same("Január, Március, Április, Jegyzet", string.Join(", ", Book.Editor.Together.Select(s => s.Name)), "all that can");
        panel.Sheets[4].IsOn = false;
        Same(3, Book.Editor.Together.Count, "one less");
        Book.Editor.SetTogether([Sheet_("Január"), Sheet_("Március"), Sheet_("Április")]);
        Go("A1:B2");
        await Settle();
        Check(panel.CopyText.Contains("A1:B2", StringComparison.Ordinal), panel.CopyText);
        panel.CopyCommand.Execute(null);
        await Answer(-1);
        Same("100; 200; 300; 400; ", OnAll("B2"), "copied to the others only after a yes");
        panel.CopyCommand.Execute(null);
        await Answer(0);
        Same("100; 200; 100; 100; ", OnAll("B2"), "then to those that are together");
        Shell.UndoCommand.Execute(null);
        PressTab("Március");
        await Settle();
        Check(Book.Panel == panel && panel.Sheets[2].Text.Contains("ezt látod", StringComparison.Ordinal) && panel.Sheets[0].CanChange, "the panel follows to another one of them");

        // Printed together.
        panel.PrintCommand.Execute(null);
        await Settle(300);
        var paper = (PrintViewModel)((PrintPage)Shell.Page).DataContext;
        Same(("Book", "Január, Március, Április"), (paper.What.ToString(), string.Join(", ", paper.Sheets.Where(s => s.IsChosen).Select(s => s.Name))), "on paper it is those sheets");
        Same(3, paper.Pages.PageCount, "a page of each");
        paper.Landscape = true;
        await Settle();
        Check(new[] { "Január", "Március", "Április" }.All(n => PageSettings.Of(Sheet_(n)).Landscape) && !PageSettings.Of(Sheet_("Február")).Landscape, "what is set holds for them");
        await Shot("together-paper");
        Shell.BackCommand.Execute(null);
        await Settle(200);
        Check(Book.IsTogether, "back from there they are still together");
        panel.ApartCommand.Execute(null);
        await Settle();
        Check(!Book.IsTogether && panel.Sheets.Count(s => s.IsOn) == 1, "and apart with the button of the panel");
        Book.ClosePanel();
        // In the file only one sheet is in front.
        PressTab("Április", ModifierKeys.Control);
        var file = XlsxWriter.Write(Book.Book, XlsxKind.Workbook, Sheet);
        File.WriteAllBytes(Path.Combine(OutDir, "together.xlsx"), file);
        Same(1, XlsxReader.Read(file, Book.Book.Culture).Sheets.Count(s => s.Xml.Descendants().Any(e => e.Name.LocalName == "sheetView" && e.Attribute("tabSelected") is not null)), "the file does not open with several sheets together");
    }

    private async Task Gathering()
    {
        await FourMonths();
        Book.GatherCommand.Execute(null);
        await Settle(300);
        var panel = (GatherPanel)Book.Panel!;
        Same("Január, Február, Március, Április", string.Join(", ", panel.Sheets.Where(s => s.IsOn).Select(s => s.Text)), "the sheets with numbers are ticked");
        Check(panel is { IsByPlace: true, IsLive: true, IsNew: true, HasWarnings: false }, $"the same labels stand in the same places: by place ({string.Join(" ", panel.Warnings)})");
        Check(panel.ResultText.StartsWith("4 munkalapból 3 sor és 2 oszlop", StringComparison.Ordinal) && panel.Lines.Count == 2 && panel.Lines[0] is { Name: "Rezsi", Result: "1000" }, $"what comes out is shown before: {panel.ResultText} {string.Join("; ", panel.Lines)}");
        Usable("the panel for adding up sheets");
        await Shot("gather-panel");
        var before = Book.Book.History.Position;
        panel.GatherCommand.Execute(null);
        await Settle(200);
        Same(("Összesítés", "Tétel", "1000", "10000"), (Sheet.Name, Shown("A1"), Shown("B2"), Shown("B3")), "one press, and there it is");
        Same("Április", Book.Book.Sheets[Book.Book.Sheets.IndexOf(Sheet) - 1].Name, "behind the sheets it is made of");
        Same("=SZUM(Január!B2;Február!B2;Március!B2;Április!B2)", Book.Editor.EditText(Sheet, 1, 1), "with a formula that names them");
        Check(Book.Panel is null && Shell.Toast!.Contains("Összesítés", StringComparison.Ordinal), $"it is said: {Shell.Toast}");
        await Shot("gathered");
        Book.Editor.SetInput(Sheet_("Február"), 1, 1, "2200");
        Same("3000", Shown("B2"), "it follows");
        Shell.UndoCommand.Execute(null);
        Shell.UndoCommand.Execute(null);
        await Settle();
        Same((before, 5), (Book.Book.History.Position, Book.Book.Sheets.Count), "one undo takes it away");

        // Other orders: by the labels, and it says why.
        Book.Show(Sheet_("Március"));
        Book.Editor.Sort(Sheet, new Area(0, 0, 2, 1), [new SortKey(1, true)], true);
        Fill("A4", ["Autó", "7"]);
        Book.GatherCommand.Execute(null);
        await Settle(300);
        panel = (GatherPanel)Book.Panel!;
        Check(panel.IsByLabels && panel.Lines.Any(l => l is { Name: "Autó", Result: "7" }), $"by the labels now: {string.Join("; ", panel.Lines)}");
        panel.IsByPlace = true;
        await Settle();
        Check(panel.HasWarnings && panel.Warnings[0].Contains("Március: Étel", StringComparison.Ordinal), $"by place it warns: {string.Join(" ", panel.Warnings)}");
        await Shot("gather-warning");
        panel.IsByLabels = true;
        panel.Sheets.First(s => s.Text == "Április").IsOn = false;
        panel.Kind = panel.KindChoices[1];
        panel.IsDone = true;
        await Settle();
        Check(panel.ResultText.StartsWith("3 munkalapból", StringComparison.Ordinal), panel.ResultText);
        panel.GatherCommand.Execute(null);
        await Settle(200);
        Same(("200", ""), (Shown("B2"), Book.Editor.FilledIn(Sheet, new Area(0, 0, 9, 9)) > 0 && Sheet.Cells.In(Area.Whole).Any(c => c.Cell.Formula is not null) ? "formula" : ""), "the average as a finished number");

        // From sheets that are together: those are meant, and afterwards they are apart.
        PressTab("Január");
        PressTab("Február", ModifierKeys.Control);
        Book.GatherCommand.Execute(null);
        await Settle(300);
        panel = (GatherPanel)Book.Panel!;
        Same("Január, Február", string.Join(", ", panel.Sheets.Where(s => s.IsOn).Select(s => s.Text)), "sheets that are together are the ones meant");
        panel.NoneCommand.Execute(null);
        Check(!panel.GatherCommand.CanExecute(null) && panel.ResultText.Contains("Pipáld ki", StringComparison.Ordinal), panel.ResultText);
        panel.AllCommand.Execute(null);
        Check(panel.Sheets.All(s => s.IsOn) && panel.GatherCommand.CanExecute(null), "all of them");
        panel.GatherCommand.Execute(null);
        await Settle(200);
        Check(!Book.IsTogether && Sheet.Name.StartsWith("Összesítés", StringComparison.Ordinal), $"on a new sheet, and one sheet is worked on again ({Sheet.Name})");
        // The panel about sums leads here as well.
        Book.SummaryCommand.Execute(null);
        await Settle(200);
        ((SummaryPanel)Book.Panel!).GatherCommand.Execute(null);
        await Settle(200);
        Check(Book.Panel is GatherPanel { Sheets: var last } && !last.First(s => s.Text == Sheet.Name).IsOn, "a sheet that adds up others is not ticked");
        Book.ClosePanel();
        File.WriteAllBytes(Path.Combine(OutDir, "gathered.xlsx"), XlsxWriter.Write(Book.Book));
        // Diaries: by what comes back in them, or by another column.
        await NewBook();
        Fill("A1", ["Nap", "Fajta", "Bolt", "Ft"], ["2026.01.02", "Étel", "Piac", "100"], ["2026.01.03", "Rezsi", "Vízmű", "50"], ["2026.01.09", "Étel", "Kisbolt", "10"]);
        Book.AddSheetCommand.Execute(null);
        Fill("A1", ["Nap", "Fajta", "Bolt", "Ft"], ["2026.02.02", "Étel", "Piac", "1"], ["2026.02.05", "Étel", "Piac", "3"]);
        Book.GatherCommand.Execute(null);
        await Settle(300);
        panel = (GatherPanel)Book.Panel!;
        Check(panel is { IsByLabels: true, HasNameChoices: true, NamesFrom: "Fajta" } && panel.Lines[0] is { Name: "Étel", Result: "114" }, $"a diary is added up by what comes back in it: {panel.NamesFrom} {string.Join("; ", panel.Lines)}");
        Usable("the panel with a choice of the column");
        panel.NamesFrom = "Bolt";
        await Settle();
        Check(panel.NamesFrom == "Bolt" && panel.Lines[0] is { Name: "Piac", Result: "104" }, $"or by another column: {string.Join("; ", panel.Lines)}");
        await Shot("gather-diary");
        Book.ClosePanel();
        // Two lists on each sheet: the other one is named, and can be chosen.
        foreach (var name in new[] { "Munka1", "Munka2" })
        {
            Book.Show(Sheet_(name));
            Fill("A9", ["Bevétel", "Forint"], ["Bér", "1000"], ["Kamat", "5"]);
        }
        Book.GatherCommand.Execute(null);
        await Settle(300);
        panel = (GatherPanel)Book.Panel!;
        Check(panel.HasWarnings && panel.Warnings[0].Contains("Bevétel (A9:B11)", StringComparison.Ordinal) && panel.NameChoices.Contains("Bevétel"), $"another list is named: {string.Join(" ", panel.Warnings)} {string.Join(", ", panel.NameChoices)}");
        panel.NamesFrom = "Bevétel";
        await Settle();
        Check(panel.Lines[0] is { Name: "Bér", Result: "2000" } && panel.NameChoices.Contains("Fajta"), $"and can be gathered instead: {string.Join("; ", panel.Lines)}");
        await Shot("gather-other-list");
        // Only sheets are ticked then that have no such column: it is guessed anew.
        foreach (var amount in new[] { "1", "2" })
        {
            Book.AddSheetCommand.Execute(null);
            Fill("A1", ["Fajta", "Ft"], ["Étel", amount], ["Rezsi", "10"]);
        }
        await Settle(300);
        foreach (var tick in panel.Sheets)
        {
            tick.IsOn = tick.Text is "Munka3" or "Munka4";
        }
        panel.IsByLabels = true;
        await Settle();
        Check(panel.NamesFrom == "Fajta" && panel.Lines is [{ Name: "Étel", Result: "3" }, _], $"a column none of them has is forgotten: {panel.NamesFrom} {panel.ResultText} {string.Join("; ", panel.Lines)}");
        // A date among the amounts: not with formulas, but it says why, and what can be done.
        Fill("B2", ["2026.05.03"]);
        await Settle(300);
        Check(panel.Lines.Count == 0 && !panel.GatherCommand.CanExecute(null) && panel.ResultText.Contains("Munka4!B2", StringComparison.Ordinal), $"a date among the amounts: {panel.ResultText}");
        await Shot("gather-date");
        panel.IsDone = true;
        await Settle();
        Check(panel.Lines is [{ Result: "1" }, { Result: "20" }] && panel.HasWarnings, $"as finished numbers it can be done: {string.Join(" ", panel.Warnings)}");
        Book.ClosePanel();
        // Nothing to add up.
        await NewBook();
        Book.GatherCommand.Execute(null);
        await Settle(200);
        Check(Book.Panel is GatherPanel { HasNoSheets: true }, "an empty workbook has nothing to add up");
        Usable("the panel for adding up sheets without any");
        Book.ClosePanel();
    }

    private async Task GatheringHere()
    {
        await FourMonths();
        Book.Show(Sheet_("Jegyzet"));
        Fill("C4", ["fontos"]);
        Go("B3");
        Book.GatherCommand.Execute(null);
        await Settle(300);
        var panel = (GatherPanel)Book.Panel!;
        panel.IsHere = true;
        await Settle();
        Check(panel.HereText.Contains("Jegyzet", StringComparison.Ordinal) && panel.HereText.Contains("B3", StringComparison.Ordinal) && panel.WhereText?.Contains("B3:C5", StringComparison.Ordinal) == true, $"what is in the way is said: {panel.HereText} {panel.WhereText}");
        panel.GatherCommand.Execute(null);
        await Settle();
        Check(Shell.Dialog?.Text.Contains("Jegyzet", StringComparison.Ordinal) == true, $"and asked about: {Shell.Dialog?.Text}");
        await Shot("gather-question");
        await Answer(-1);
        Same(("fontos", ""), (Shown("C4"), Shown("B3")), "nothing is written over without a yes");
        Go("E3");
        await Settle();
        Check(panel.WhereText is null, "another place is free");
        Go("B3");
        panel.GatherCommand.Execute(null);
        await Answer(0);
        await Settle(200);
        Same(("Jegyzet", "Tétel", "1000", "10000"), (Sheet.Name, Shown("B3"), Shown("C4"), Shown("C5")), "then it stands at the selected cell");
        Shell.UndoCommand.Execute(null);
        Same("fontos", Shown("C4"), "one undo brings back what was there");
        // One of the sheets themselves is no place for it.
        Book.Show(Sheet_("Január"));
        Go("F1");
        Book.GatherCommand.Execute(null);
        await Settle(300);
        panel = (GatherPanel)Book.Panel!;
        panel.IsHere = true;
        await Settle();
        Check(panel.WhereText?.Contains("önmagát", StringComparison.Ordinal) == true, $"{panel.WhereText}");
        var before = Book.Book.History.Position;
        panel.GatherCommand.Execute(null);
        await Settle(200);
        Check(Book.Book.History.Position == before && Shell.Toast!.Contains("önmagát", StringComparison.Ordinal), $"it is refused: {Shell.Toast}");
        Book.ClosePanel();
    }

    private async Task TogetherLooks()
    {
        await FourMonths();
        (_window.Width, _window.Height) = (1366, 728);
        Go("B2");
        foreach (var (theme, percent, name) in new[] { (ThemeChoice.Light, 100, "light"), (ThemeChoice.Dark, 100, "dark"), (ThemeChoice.Neon, 100, "neon"), (ThemeChoice.Light, 150, "150"), (ThemeChoice.Light, 250, "250"), (ThemeChoice.Dark, 250, "dark-250") })
        {
            host.Settings.Update(s => (s.Theme, s.TextScale) = (theme, percent / 100.0));
            Matrix.Shell.Appearance.ApplyTheme(theme);
            await Settle(300);
            var usual = View.Grid.ActualHeight;
            PressTab("Április", ModifierKeys.Shift);
            await Settle(100);
            await Shot($"looks-{name}");
            var names = All<TextBlock>(TogetherBar).First(t => t.Name == "TogetherNames");
            var button = (Button)View.FindName("ApartButton");
            Check(TogetherBar.IsVisible && names.IsVisible && names.ActualWidth > 150 && button.IsVisible && button.TranslatePoint(new Point(button.ActualWidth, 0), View).X <= View.ActualWidth + 1, $"{name}: which sheets are together can be read ({names.ActualWidth:0}), and the way out pressed");
            Check(View.Grid.ActualHeight > Math.Min(usual - 12, 150), $"{name}: as much of the sheet is to be seen as ever, or enough ({View.Grid.ActualHeight:0}, usually {usual:0} of {View.ActualHeight:0})");
            foreach (var (what, open) in new (string, Action)[] { ("together", () => Book.TogetherCommand.Execute(null)), ("gather", () => Book.GatherCommand.Execute(null)) })
            {
                open();
                await Settle(200);
                await Shot($"{what}-{name}");
                Check(TogetherBar.IsVisible, $"{name}: also while the panel is open ({what})");
                Book.ClosePanel();
                await Settle(100);
            }
            Book.Leave();
        }
        PressTab("Április", ModifierKeys.Shift);
        host.Settings.Update(s => (s.Theme, s.TextScale, s.Language) = (ThemeChoice.Light, 1, "en"));
        Loc.Instance.SetLanguage("en");
        Matrix.Shell.Appearance.ApplyTheme(ThemeChoice.Light);
        await Settle(300);
        Check(TogetherSaid.StartsWith("4 sheets together: Január", StringComparison.Ordinal) && TogetherSaid.Contains("on all 4 sheets", StringComparison.Ordinal), $"in English: {TogetherSaid}");
        await Shot("english");
        host.Settings.Update(s => s.Language = "hu");
        Loc.Instance.SetLanguage("hu");
        await Settle(200);
        (_window.Width, _window.Height) = (1380, 880);
    }
}
