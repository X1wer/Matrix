// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI;
using Matrix.Sheets.UI.Panels;

namespace Matrix.App;

/// <summary>What has been typed is not lost on the way, buttons tell the truth, and everything can be reached with the keyboard.</summary>
internal sealed partial class UiTest
{
    /// <param name="on">Where the keyboard is.</param>
    /// <param name="key">The key.</param>
    /// <param name="held">It is still down, and comes again.</param>
    private static void Press(UIElement on, Key key, bool held = false)
    {
        var source = PresentationSource.FromVisual(on)!;
        KeyEventArgs Args(RoutedEvent of)
        {
            var args = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = of };
            typeof(KeyEventArgs).GetMethod("SetRepeat", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(args, [held]);
            return args;
        }
        var e = Args(Keyboard.PreviewKeyDownEvent);
        on.RaiseEvent(e);
        if (!e.Handled)
        {
            on.RaiseEvent(Args(Keyboard.KeyDownEvent));
        }
    }

    private object? Focused => FocusManager.GetFocusedElement(_window);

    private Sheet AddSheet()
    {
        Book.AddSheetCommand.Execute(null);
        return Sheet;
    }

    private async Task Handling()
    {
        await NothingIsLost();
        await FormsStay();
        await PanelsFollow();
        await Keys();
        await PickingWithLargeLetters();
        await CopiesOnTheSide();
    }

    private void Pupils() => Fill("A3", ["Név", "Pont", "Csapat"], ["Zoli", "3", "kék"], ["Anna", "9", "piros"], ["Béla", "5", "kék"]);

    /// <summary>Opening another document, saving, and other programs do not cost anything that has been typed.</summary>
    private async Task NothingIsLost()
    {
        await NewBook();
        var first = _window;
        Book.NoteCommand.Execute(null);
        await Settle(60);
        ((NotePanel)Book.Panel!).Text = "Ne vesszen el";
        var count = host.Windows.Count;
        Shell.NewCommand.Execute(null);
        await Until(() => host.Windows.Count == count + 1, "a workbook with a note being written stays, the new one gets a window of its own");
        Same("Ne vesszen el", Sheet.Notes.At(0, 0)?.AllText, "and the note is in it");
        await Settle(200);
        host.Windows.Last(w => w != first).Close();
        await Settle(100);
        Same(count, host.Windows.Count, "the new one is closed");
        Book.ClosePanel();

        Fill("A10", ["", "Pont"], ["Anna", "3"], ["Béla", "5"]);
        Go("A10:B12");
        Book.NewChartCommand.Execute(null);
        ((NewChartPanel)Book.Panel!).MakeCommand.Execute(null);
        Book.EditChartCommand.Execute(null);
        await Settle(60);
        var chart = (ChartPanel)Book.Panel!;
        var history = Book.Book.History;
        chart.TitleText = "Csapatok";
        chart.Commit();
        history.MarkSaved();
        chart.TitleText = "Csapatok pontjai";
        chart.Commit();
        Check(history.IsDirty && TitleOfChart == "Csapatok pontjai", "a title gone on with after saving is not saved yet");
        history.Undo();
        Check(!history.IsDirty && TitleOfChart == "Csapatok", "undoing goes back to what was saved: " + TitleOfChart);
        chart.PickCommand.Execute(null);
        Check(chart.IsPicking && Book.ChosenPicture is null, "while cells are picked the arrow keys are not for the chart");
        View.Grid.Press(Key.Enter, ModifierKeys.None);
        Check(!chart.IsPicking && ReferenceEquals(Book.Panel, chart) && Book.ChosenPicture is not null, "Enter ends the picking, and the chart is chosen again");
        Book.ClosePanel();
        Book.ChoosePicture(null);

        var clipboard = (Matrix.Shell.TestClipboard)host.Clipboard;
        clipboard.IsHeld = true;
        Go("A11:B12");
        Book.CopyCommand.Execute(null);
        Same(Loc.Get("Copy_Held"), Shell.Toast, "a clipboard held by another program is told");
        Check(Book.CopiedArea is null, "and nothing looks as if it had been copied");
        clipboard.IsHeld = false;
        Book.CopyCommand.Execute(null);
        Same("A11:B12", Book.CopiedArea is { } a ? A1.Range(a) : "", "the next time it works");
        Book.ForgetCopy();
    }

    /// <summary>A form that is filled in stays when one looks at another sheet, or when the sheet is read again.</summary>
    private async Task FormsStay()
    {
        await NewBook();
        Pupils();
        var home = Sheet;
        var other = AddSheet();
        Fill("A1", ["7"]);
        Book.Show(home);

        // Cells pointed at on another sheet, for several cells at once.
        Go("E4:E6");
        View.Grid.Editor.Begin($"={other.Name}!$A$1*2", enterMode: true);
        Book.Show(other);
        View.Grid.Editor.OnKey(Key.Enter, ModifierKeys.Control);
        Same("14|14|14", string.Join('|', new[] { 3, 4, 5 }.Select(r => Book.Editor.Shown(home, r, 4))), "Ctrl+Enter fills the cells it was begun in");
        Same(1, other.Cells.In(other.UsedArea).Count(c => !c.Cell.IsBlank), "and none on the other sheet");

        Book.Show(home);
        Go("B4:B6");
        Book.RulesCommand.Execute(null);
        ((RulePanel)Book.Panel!).First = "4";
        ((RulePanel)Book.Panel!).ApplyCommand.Execute(null);
        var list = (RulesPanel)Book.Panel!;
        list.ChangeCommand.Execute(list.Items[0]);
        var rule = (RulePanel)Book.Panel!;
        rule.First = "6";
        Book.Show(other);
        await Settle(400);
        Check(ReferenceEquals(Book.Panel, rule) && rule.First == "6" && rule.Where.StartsWith(home.Name + ": ", StringComparison.Ordinal), "a rule being changed stays with its sheet: " + rule.Where);
        Book.Show(home);
        // New settings of the sheet make new objects of its rules.
        Book.Editor.SetNote(home, new CellPos(8, 0), "megjegyzés");
        Book.Editor.AddRule(home, [new Area(20, 0, 22, 0)], new RuleDraft(RuleKind.Cell) { Comparison = Comparison.Less, First = "0", Look = new StyleChange { Bold = true } });
        await Settle(400);
        Check(ReferenceEquals(Book.Panel, rule) && rule.First == "6", "and when the sheet is read again");
        Book.Show(other);
        rule.ApplyCommand.Execute(null);
        Same($"{home.Name}|B4:B6: 6|0", $"{Sheet.Name}|{string.Join(", ", home.Rules.All.Where(r => r.Areas[0].Col1 == 1).Select(r => $"{A1.Range(r.Areas[0])}: {Book.Editor.Draft(home, r)?.First}"))}|{other.Rules.All.Count}", "it is changed where it belongs");
        Check(rule.Problem is null, "without a word: " + rule.Problem);

        Go("C4:C6");
        Book.ChecksCommand.Execute(null);
        var check = (CheckPanel)Book.Panel!;
        check.ItemsText = "kék\npiros";
        Book.Show(other);
        Book.Show(home);
        await Settle(400);
        Check(ReferenceEquals(Book.Panel, check) && check.ItemsText.Length > 0, "a list being typed stays");
        check.ApplyCommand.Execute(null);
        Same("C4:C6", A1.Range(home.Checks.All[0].Areas[0]), "and is for the cells selected");

        Go("A12");
        Book.LinkCommand.Execute(null);
        var link = (LinkPanel)Book.Panel!;
        link.Address = "pelda.hu";
        Go("A13");
        Same("pelda.hu", link.Address, "an address typed for the wrong cell comes along to the right one");
        link.SaveCommand.Execute(null);
        Check(Sheet.Links.At(12, 0) is not null && Sheet.Links.At(11, 0) is null, "which gets the link");
        Go("A14");
        Same("", link.Address, "after saving, the next one is empty");
        Book.ClosePanel();
        await Settle();
    }

    /// <summary>Panels and buttons show what is true after undoing, on another sheet, or when the list has moved.</summary>
    private async Task PanelsFollow()
    {
        await NewBook();
        Pupils();
        var home = Sheet;
        Go("B4");
        Book.SortPanelCommand.Execute(null);
        var sort = (SortPanel)Book.Panel!;
        Same("A3:C6", A1.Range(sort.Area), "the list to sort");
        Fill("A7", ["Dóra", "1", "zöld"]);
        await Settle(400);
        Same("A3:C7", A1.Range(sort.Area), "a line added belongs to it");
        Book.Editor.InsertRows(Sheet, 0, 1);
        Go("B5");
        await Settle(400);
        Same("A4:C8", A1.Range(sort.Area), "and it is found again where it has moved to");
        Fill("A9", ["Ede", "4", "zöld"]);
        Go("B5");
        sort.SortCommand.Execute(null);
        Same("Név|Dóra|Zoli|Ede|Béla|Anna", string.Join('|', new[] { "A4", "A5", "A6", "A7", "A8", "A9" }.Select(Shown)), "sorted with what was typed last, and without its header");
        AddSheet();
        Check(Book.Panel is null, "on another sheet there is nothing to sort");
        Book.Show(home);

        Book.Book.History.Run("test", () => Book.Book.SetNames([.. Book.Book.Names, DefinedName.From("Áfa", null, "0.27"), DefinedName.From("Csapat", home, $"{home.Name}!$C$5:$C$9")]));
        var names = Book.Book.Names;
        Go("E1");
        Book.GoTo("áfa");
        Check(ReferenceEquals(names, Book.Book.Names) && Shell.Toast == Loc.F("Go_NoCells", "Áfa"), "a name for a number is not given to other cells: " + Shell.Toast);
        AddSheet();
        Book.GoTo("Csapat");
        Same($"{home.Name}|C5:C9", $"{Sheet.Name}|{A1.Range(Book.Place.Area)}", "a name of another sheet leads there");
        Check(ReferenceEquals(names.First(n => n.Name == "Csapat"), Book.Book.Names.First(n => n.Name == "Csapat")), "and stays what it was");

        Go("B5");
        var button = All<ButtonBase>(View.Ribbon).OfType<StateButton>();
        View.Ribbon.Show(3, remember: false);
        View.UpdateLayout();
        void Click(ICommand command) => ((IToggleProvider)new Toggled(button.Single(b => b.Command == command)).GetPattern(PatternInterface.Toggle)).Toggle();
        bool Is(ICommand command) => button.Single(b => b.Command == command).IsChecked == true;
        Click(Book.TableCommand);
        await Settle();
        Check(Book.IsInTable && Is(Book.TableCommand), "the button for tables is lit in a table");
        Click(Book.TableCommand);
        await Settle();
        Check(Book.IsInTable && Is(Book.TableCommand), "and stays lit when it only shows the panel");
        Click(Book.ToggleFilterCommand);
        await Settle();
        Check(!Book.IsFiltered && !Is(Book.ToggleFilterCommand), "the button for the filter is out without one");
        Click(Book.ToggleFilterCommand);
        await Settle();
        Check(Book.IsFiltered && Is(Book.ToggleFilterCommand), "and lit with one");
        View.Ribbon.Show(0, remember: false);

        Book.ShowFilter(3, 2);
        var filter = (FilterPanel)Book.Panel!;
        filter.Items.First(i => i.Text == "kék").IsOn = false;
        filter.ApplyCommand.Execute(null);
        Book.Book.History.Undo();
        await Settle(400);
        Check(ReferenceEquals(Book.Panel, filter) && filter.Items.All(i => i.IsOn == true), "undoing a filter ticks its values again");
        filter.Items.First(i => i.Text == "zöld").IsOn = false;
        Fill("C6", ["lila"]);
        await Settle(400);
        Same("kék+|lila+|piros+|zöld-", string.Join('|', filter.Items.OrderBy(i => i.Text, StringComparer.Ordinal).Select(i => i.Text + (i.IsOn == true ? "+" : "-"))), "a new value comes into the list, and what was ticked stays");
        Book.Editor.InsertCols(Sheet, 0, 1);
        await Settle(400);
        Check(Book.Panel is null, "when another column comes into its place, the panel goes");

        Book.SheetCommand.Execute("rename");
        var sheet = (SheetPanel)Book.Panel!;
        var was = sheet.Name;
        sheet.Name = "Tanulók";
        sheet.RenameCommand.Execute(null);
        Book.Book.History.Undo();
        await Settle(400);
        Same(was, sheet.Name, "the old name of the sheet is back in the panel, too");
        Book.ClosePanel();
    }

    private sealed class Toggled(StateButton button) : ToggleButtonAutomationPeer(button)
    {
        public override object GetPattern(PatternInterface pattern) => UIElementAutomationPeer.CreatePeerForElement((UIElement)Owner).GetPattern(pattern);
    }

    /// <summary>To the panel, to the buttons and back without a mouse.</summary>
    private async Task Keys()
    {
        await NewBook();
        Pupils();
        foreach (var at in new[] { new CellPos(1, 5), new CellPos(12, 5) })
        {
            Go("A3:B6");
            Book.NewChartCommand.Execute(null);
            ((NewChartPanel)Book.Panel!).MakeCommand.Execute(null);
        }
        Book.ClosePanel();
        Book.ChoosePicture(null);
        Go("B4");
        View.FocusSheet();
        await Settle();
        Check(Focused is Matrix.Sheets.UI.Grid.SheetGrid, "the keyboard is in the sheet");
        Check(Ribbon.CellMenu(Book).Items.OfType<MenuItem>().Any(i => i.Command == Book.PicturesCommand), "its menu leads to what lies on it");
        Press(View.Grid, Key.F6);
        Check(WorkbookView.HasKeyboard(View.Ribbon) && Focused is StateButton { Focusable: true }, $"F6 leads to the buttons: {Focused}");
        var bold = All<StateButton>(View.Ribbon).Single(b => b.Command == Book.BoldCommand);
        Check(bold.Focus() && ReferenceEquals(Focused, bold), "each of them can have the keyboard now");
        ((IToggleProvider)UIElementAutomationPeer.CreatePeerForElement(bold).GetPattern(PatternInterface.Toggle)).Toggle();
        await Settle();
        Check(Book.IsBold && Focused is Matrix.Sheets.UI.Grid.SheetGrid, $"after pressing one, one goes on in the sheet: {Focused}");
        Check(!bold.Focusable && !bold.Focus(), "where a click on a button does not take the keyboard away");
        Press(View.Grid, Key.F6);
        Press((UIElement)Focused!, Key.Escape);
        Check(Focused is Matrix.Sheets.UI.Grid.SheetGrid, "Escape leads back as well");

        Book.FindCommand.Execute(null);
        await Settle();
        Check(WorkbookView.HasKeyboard(View.SidePanel), "a panel gets the keyboard");
        Press((UIElement)Focused!, Key.F6);
        Check(WorkbookView.HasKeyboard(View.Ribbon), "from there F6 leads to the buttons");
        Press((UIElement)Focused!, Key.F6);
        Check(Focused is TextBox { Name: "PlaceBox" }, $"then to the address of the cell: {Focused}");
        View.NextPart(back: false);
        View.NextPart(back: false);
        Check(_window.Header.HasKeyboard, $"by way of the sheets to the bar at the top: {Focused}");
        View.NextPart(back: false);
        Check(Focused is Matrix.Sheets.UI.Grid.SheetGrid, "and to the sheet");
        Press(View.Grid, Key.F6);
        Check(WorkbookView.HasKeyboard(View.SidePanel), "and to the panel again");
        View.NextPart(back: true);
        Check(Focused is Matrix.Sheets.UI.Grid.SheetGrid, "backwards, too");
        Book.ClosePanel();

        View.Grid.Press(Key.F3, ModifierKeys.Shift);
        Check(Book.Panel is FunctionsPanel, "Shift+F3 shows the functions");
        Book.ClosePanel();
        View.Grid.Editor.Begin("=", enterMode: true);
        View.Grid.Editor.OnKey(Key.F3, ModifierKeys.Shift);
        Check(Book.Panel is FunctionsPanel && View.Grid.Editor.Session is not null, "also while a formula is typed");
        View.Grid.Editor.Cancel();
        Book.ClosePanel();

        Book.PicturesCommand.Execute(null);
        await Settle();
        var pictures = (PicturesPanel)Book.Panel!;
        var lines = pictures.Items.ToList();
        Same(2, lines.Count, "two charts are in the list");
        pictures.Selected = lines[1];
        await Settle();
        Check(ReferenceEquals(pictures.Items[0], lines[0]) && ReferenceEquals(pictures.Items[1], lines[1]) && ReferenceEquals(pictures.Selected, lines[1]), "going along the list leaves its lines, and with them the keyboard, where they are");
        Same(Book.ChosenPicture?.Drawing.Index, lines[1].Info.Drawing.Index, "and chooses the other chart");
        Book.DeletePictureCommand.Execute(null);
        await Settle();
        Same(1, pictures.Items.Count, "one that is deleted goes from the list");
        Book.ClosePanel();
    }

    /// <summary>The name of the sheet in front can be read, whatever else stands beside it.</summary>
    private void BottomFits(string what)
    {
        var tab = All<ToggleButton>(View.TabList).Single(t => t.DataContext is SheetTab { IsCurrent: true });
        var left = tab.TranslatePoint(default, View.TabScroll).X;
        Check(left >= -1 && left + tab.ActualWidth <= View.TabScroll.ViewportWidth + 1, $"{what}: the sheet's name is in sight ({left:N0} to {left + tab.ActualWidth:N0} of {View.TabScroll.ViewportWidth:N0})");
    }

    /// <summary>With large letters a panel covers the sheet: its first step, "select the cells", brings the sheet back.</summary>
    private async Task PickingWithLargeLetters()
    {
        await NewBook();
        Pupils();
        host.Settings.Update(s => s.TextScale = 2.5);
        await Settle(300);
        Go("B4");
        foreach (var command in new[] { Book.RulesCommand, Book.ChecksCommand })
        {
            command.Execute(null);
            await Settle(200);
            var panel = (CellsFormPanel)Book.Panel!;
            var what = panel.GetType().Name;
            var begin = All<Button>(View).Where(b => b.IsVisible && b.Command == panel.PlaceCommand).ToList();
            Check(begin.Count == 1 && !View.Grid.IsVisible | View.SidePanel.IsVisible, what + ": there is a button to select cells with");
            PressButton(begin[0]);
            await Settle(200);
            Check(!View.SidePanel.IsVisible && View.Grid.RectOf(3, 1) is not null && Focused is Matrix.Sheets.UI.Grid.SheetGrid, what + ": it brings the sheet to the front");
            Go("B4:B6");
            await Settle(100);
            await Shot($"place-{what}");
            BottomFits(what + ": with the sums there");
            Check(All<TextBlock>(View).Any(t => t.IsVisible && t.Text == panel.Where && panel.Where.Contains("B4:B6", StringComparison.Ordinal)), $"{what}: what is selected is told: {panel.Where}");
            Press(View.Grid, Key.Enter);
            await Settle(200);
            Check(View.SidePanel.IsVisible && ReferenceEquals(Book.Panel, panel) && WorkbookView.HasKeyboard(View.SidePanel), what + ": Enter leads back to the panel");
            Same("B4:B6", A1.Range(Book.Place.Area), what + ": which is for these cells now");
            panel.PlaceCommand.Execute(null);
            await Settle(100);
            Go("A1");
            Press(View.Grid, Key.Escape);
            await Settle(200);
            Check(View.SidePanel.IsVisible && ReferenceEquals(Book.Panel, panel), what + ": Escape leads back, too, and does not throw the form away");
            Same("B4:B6", A1.Range(Book.Place.Area), what + ": with the cells there were before");
            Book.ClosePanel();
        }
        var first = Book.Sheet;
        for (var i = 0; i < 4; i++)
        {
            Book.AddSheetCommand.Execute(null);
        }
        Fill("A1", ["12345,678"], ["98765,4321"], ["5"]);
        Go("A1:A3");
        await Settle(200);
        BottomFits("the last of five sheets, with long sums");
        await Shot("bottom-250");
        Go("A1");
        await Settle(250);
        Check(View.ZoomRow.IsVisible, "without sums the zoom is there again");
        BottomFits("the last of five sheets, with the zoom");
        Book.Show(first);
        Go("C4:C6");
        Book.ChecksCommand.Execute(null);
        await Settle(200);
        var check = (CheckPanel)Book.Panel!;
        check.Source = check.Sources[1];
        check.SourceText = "A1:A2";
        check.PickCommand.Execute(null);
        await Settle(100);
        Go("A4:A6");
        Same("A4:A6", check.Picked, "the cells of the list");
        Press(View.Grid, Key.Escape);
        await Settle(100);
        Same("A1:A2|C4:C6", $"{check.SourceText}|{A1.Range(Book.Place.Area)}", "are not taken after Escape");
        check.PickCommand.Execute(null);
        Go("A4:A6");
        Press(View.Grid, Key.Enter);
        await Settle(100);
        Same("A4:A6|C4:C6", $"{check.SourceText}|{A1.Range(Book.Place.Area)}", "but are after Enter");
        Book.ClosePanel();
        host.Settings.Update(s => s.TextScale = 1);
        await Settle(200);
        Pupils();
        Go("B4");
        Book.RulesCommand.Execute(null);
        await Settle(200);
        Check(!((RulePanel)Book.Panel!).IsOverSheet, "beside the sheet no such button is needed");
        Book.ClosePanel();
    }
}
