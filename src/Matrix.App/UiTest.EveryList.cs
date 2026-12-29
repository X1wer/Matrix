// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Matrix.Sheets.Shapes;
using Matrix.Sheets.UI;
using Matrix.Sheets.UI.Panels;

namespace Matrix.App;

/// <summary>What only happens when somebody presses it: every list, every menu, by keys and clicks and not by setting what lies behind them. MATRIX_UI_ONLY=a to h for one piece, a number for a random run (<see cref="Monkey"/>).</summary>
internal sealed partial class UiTest
{
    private async Task PressedByHand()
    {
        var only = Environment.GetEnvironmentVariable("MATRIX_UI_ONLY") ?? "";
        if (only.Length > 0 && char.IsDigit(only[0]))
        {
            await Monkey();
            return;
        }
        var all = new Func<Task>[] { ChoosingAKind, OverPageBreaks, GroupMenu, StylesByMouse, EveryList, SeenTogether, EveryMenu, DiagramInHaste };
        for (var i = 0; i < all.Length; i++)
        {
            // "e" goes through every line of every list on every sheet: five to ten minutes, only when it is asked for.
            if (only.Length == 0 ? i != 4 : only.Contains((char)('a' + i)))
            {
                await all[i]();
            }
        }
    }

    /// <summary>a: another kind of subtotal is chosen in its list, with the arrow of the keyboard as anybody would: the whole program is gone (the stack overflows).</summary>
    private async Task ChoosingAKind()
    {
        await NewBook();
        Fill("A1", ["Fajta", "Összeg"], ["a", "1"], ["b", "2"], ["a", "3"]);
        Go("A2");
        Book.SubtotalCommand.Execute(null);
        await Settle(200);
        var kinds = All<ComboBox>(View.SidePanel).Single(b => b.IsVisible && b.Items.Count == Editor.SubtotalKinds.Count);
        kinds.Focus();
        Note("      an arrow in the list of kinds");
        kinds.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(kinds)!, 0, Key.Down) { RoutedEvent = Keyboard.KeyDownEvent });
        await Settle(200);
        Same(1, kinds.SelectedIndex, "the next kind is chosen");
        Same(Loc.Get("Total_" + Editor.SubtotalKinds[1]), ((SubtotalPanel)Book.Panel!).Kind?.Text, "and the panel knows");
    }

    /// <summary>b: a group with a tied line, a diagram and a "what if" table lie over the edges of pages: on paper as on the screen.</summary>
    private async Task OverPageBreaks()
    {
        await NewBook();
        for (var r = 0; r < 70; r++)
        {
            Book.Editor.SetInput(Sheet, r, 0, (r + 1).ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        Go("B45");
        Check(Book.AddDiagram(new DiagramForm(DiagramKind.Tree), "Fő\n- Egyik\n- Másik\n- Harmadik"), "a diagram");
        Go("G46");
        Book.AddShape("rect", "innen", new ShapeDress());
        Go("K58");
        Book.AddShape("ellipse", "ide", new ShapeDress());
        var two = Book.PicturesOf(Sheet).TakeLast(2).Select(p => p.Drawing.Id).ToList();
        Book.Editor.ConnectShapes(Sheet, "bentConnector3", LineEnd.On(two[0], 3), LineEnd.On(two[1], 1), new ShapeDress { End = "triangle", Width = 2.25 });
        Book.Editor.GroupShapes(Sheet, [.. Book.PicturesOf(Sheet).TakeLast(3).Select(p => p.Drawing)]);
        Book.ClosePanel();
        Book.ChoosePicture(null);
        View.Grid.ScrollTo(38, 0);
        await Shot("over-usual");
        Book.LookAtCommand.Execute(ViewKind.Breaks);
        await Settle(200);
        View.Grid.ScrollTo(30, 0);
        await Shot("over-breaks");
        Book.LookAtCommand.Execute(ViewKind.Pages);
        await Settle(200);
        View.Grid.ScrollTo(38, 0);
        await Shot("over-pages");
        SavePages(WholeBook(Book), "over");
        // What is moved there and back is where it was, in every view.
        foreach (var view in new[] { ViewKind.Pages, ViewKind.Breaks, ViewKind.Normal })
        {
            Book.LookAtCommand.Execute(view);
            await Settle(150);
            foreach (var picture in Book.PicturesOf(Sheet).ToList())
            {
                var before = (picture.Drawing.From, picture.Drawing.FromOffset, picture.Drawing.To, picture.Drawing.ToOffset);
                View.Grid.BringIntoView(picture.Drawing.From.Row, picture.Drawing.From.Col);
                await Settle();
                Book.ChoosePicture(picture);
                View.Grid.Press(Key.Down, ModifierKeys.None);
                View.Grid.Press(Key.Up, ModifierKeys.None);
                await Settle();
                var now = Book.PicturesOf(Sheet).Single(p => p.Drawing.Id == picture.Drawing.Id).Drawing;
                Same(before, (now.From, now.FromOffset, now.To, now.ToOffset), $"{picture.Name} moved there and back in {view}");
            }
        }
    }

    /// <summary>c: the menu of groups on the page of data opens.</summary>
    private async Task GroupMenu()
    {
        await NewBook();
        Fill("A1", ["Fajta", "Összeg"], ["a", "1"], ["b", "2"], ["a", "3"]);
        View.Ribbon.Show(3, remember: false);
        await Settle();
        var button = All<Matrix.Shell.DropButton>(View.Ribbon).Single(b => System.Windows.Automation.AutomationProperties.GetAutomationId(b) == "Tool_GroupHint");
        var errors = host.UnexpectedErrors;
        try
        {
            button.IsChecked = true;
            await Settle(200);
            Check(button.ContextMenu!.Items.OfType<MenuItem>().Count() == 7, "it has all its lines");
        }
        catch (NullReferenceException e)
        {
            Check(false, "the menu cannot be opened: " + e.Message);
        }
        button.ContextMenu!.IsOpen = false;
        Same(errors, host.UnexpectedErrors, "and nothing has gone wrong");
    }

    /// <summary>d: styles are chosen by a click, one after the other, as the user does.</summary>
    private async Task StylesByMouse()
    {
        await NewBook();
        Fill("A1", ["Fajta", "Összeg"], ["a", "1"], ["b", "2"], ["a", "3"]);
        Go("A2");
        Book.StylesCommand.Execute(null);
        await Settle(200);
        var names = All<ListBoxItem>(View.SidePanel).Select(x => (x.DataContext as StyleTile)?.Style.Name).OfType<string>().Take(8).ToList();
        Check(names.Count == 8, string.Join(", ", names));
        foreach (var name in names)
        {
            var errors = host.UnexpectedErrors;
            Shell.ShowToast("-");
            var item = All<ListBoxItem>(View.SidePanel).First(x => (x.DataContext as StyleTile)?.Style.Name == name);
            _ = _window.Dispatcher.BeginInvoke(() => item.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent, Source = item }));
            await Settle(150);
            Check(host.UnexpectedErrors == errors && Shell.Toast != Loc.Get("Error_Unexpected"), $"{name} clicked: {Shell.Toast} {(host.UnexpectedErrors == errors ? "" : LastError().Split('\n').First(l => l.Contains("Exception", StringComparison.Ordinal)))}");
            Same(name, Book.Editor.CellStyleAt(Sheet, 1, 0)?.Name, "the cell has it");
        }
        await Shot("styles-after");
    }

    /// <summary>e: whatever stands in any list of any panel can be chosen.</summary>
    private async Task EveryList()
    {
        var files = Directory.GetFiles(host.Paths.DataDir, "monkey-*.xls?").Order().ToList();
        await Shell.OpenAsync(files[int.TryParse(Environment.GetEnvironmentVariable("MATRIX_MONKEY"), out var n) ? n % files.Count : 0]);
        await Until(() => Shell.Document is not null && Shell.IsDocumentShown, "opened");
        await Settle(200);
        string[] never = ["AddPictureCommand", "SaveChartCommand", "ImportCommand", "OpenLinkCommand", "OpenShapeLinkCommand", "ShowPagesCommand", "PlayCommand", "PressButtonCommand", "RecordCommand", "NewMacroCommand", "VbaCommand", "ButtonStepsCommand", "StartsCommand", "TogetherCommand", "ShowFormulasCommand", "LookAtCommand", "CutWindowCommand", "ProtectBookCommand", "FreezeCommand", "SaveCommand", "EnlargeCommand"];
        var commands = typeof(WorkbookViewModel).GetProperties().Where(p => typeof(ICommand).IsAssignableFrom(p.PropertyType) && !never.Contains(p.Name)).ToList();
        var seen = new HashSet<string>();
        var bad = 0;
        foreach (var sheet in Book.Book.Sheets.Where(s => s.State == SheetState.Visible).ToList())
        {
            Book.Show(sheet);
            await Settle(60);
            var places = new List<object> { "A1", "B3", A1.Cell(Math.Min(sheet.UsedArea.Row2, 12), 1) };
            places.AddRange(Book.PicturesOf(sheet).GroupBy(p => (p.Drawing.Kind, p.Chart is null, p.IsDiagram, p.Shape?.Part.Children is null, p.Shape?.Part.IsLine)).Select(g => (object)g.First().Drawing.Id));
            foreach (var place in places)
            {
                foreach (var command in commands)
                {
                    if (Shell.Document is null || !Book.Book.Sheets.Contains(sheet))
                    {
                        break;
                    }
                    View.Grid.Editor.Cancel();
                    if (Book.IsTogether)
                    {
                        Book.ApartCommand.Execute(null);
                    }
                    Book.Show(sheet);
                    Book.ClosePanel();
                    if (place is string cell)
                    {
                        Book.ChoosePicture(null);
                        Go(cell);
                    }
                    else
                    {
                        Book.ChoosePicture(Book.PicturesOf(sheet).FirstOrDefault(p => p.Drawing.Id == (int)place));
                    }
                    var position = Book.Book.History.Position;
                    try
                    {
                        if (command.GetValue(Book) is ICommand c && c.CanExecute(null))
                        {
                            c.Execute(null);
                        }
                    }
                    catch (Exception e) when (e is NullReferenceException or InvalidCastException or ArgumentException)
                    {
                        // It wants to be told more.
                    }
                    await Settle(1);
                    File.AppendAllText(Path.Combine(OutDir, "tried.txt"), $"{sheet.Name} {place} {command.Name} {Book.Panel?.GetType().Name} {Shell.Dialog?.Title} {Shell.Toast}\n");
                    for (var k = 0; k < 4 && Shell.HasDialog; k++)
                    {
                        Shell.Dialog!.CloseCommand.Execute(null);
                        await Settle(1);
                    }
                    if (!Shell.IsDocumentShown)
                    {
                        Shell.BackCommand.Execute(null);
                        await Settle(20);
                    }
                    if (Book.Panel is { } panel && seen.Add($"{panel.GetType().Name} {(place is string ? "" : Book.ChosenPicture?.Drawing.Kind + " " + (Book.ChosenPicture?.Chart is null))}"))
                    {
                        await Settle(150);
                        Note($"      {panel.GetType().Name} on {sheet.Name} {place} ({command.Name})");
                        for (var i = 0; Book.Panel is not null && i < All<System.Windows.Controls.Primitives.Selector>(View.SidePanel).Count(x => x.IsVisible && x.IsEnabled); i++)
                        {
                            for (var k = 0; k < 40; k++)
                            {
                                var lists = All<System.Windows.Controls.Primitives.Selector>(View.SidePanel).Where(x => x.IsVisible && x.IsEnabled).ToList();
                                if (i >= lists.Count || k >= Math.Min(lists[i].Items.Count, 14))
                                {
                                    break;
                                }
                                var list = lists[i];
                                var name = $"{panel.GetType().Name}, {list.GetType().Name} [{System.Windows.Automation.AutomationProperties.GetName(list)}], {k} of {list.Items.Count}";
                                File.WriteAllText(Path.Combine(OutDir, "now.txt"), name);
                                var errors = host.UnexpectedErrors;
                                try
                                {
                                    list.SelectedIndex = k;
                                    await Settle(k < 4 ? 20 : 1);
                                    if (host.UnexpectedErrors != errors)
                                    {
                                        bad++;
                                        Check(false, name + ": " + LastError());
                                    }
                                }
                                catch (Exception e) when (e is not OutOfMemoryException)
                                {
                                    bad++;
                                    Check(false, name + ": " + e);
                                }
                                while (Shell.HasDialog)
                                {
                                    Shell.Dialog!.CloseCommand.Execute(null);
                                    await Settle(1);
                                }
                            }
                        }
                    }
                    for (var k = 0; k < 60 && Book.Book.History.Position != position && Shell.UndoCommand.CanExecute(null); k++)
                    {
                        Shell.UndoCommand.Execute(null);
                    }
                }
            }
        }
        Check(bad == 0, $"{seen.Count} panels, {bad} choices went wrong: " + string.Join("; ", seen.Order()));
    }

    /// <summary>f: pictures of the new views and things beside each other, to be looked at.</summary>
    private async Task SeenTogether()
    {
        await NewBook();
        Fill("A1", ["Hitel", "1000"], ["Kamat", "0,1"], ["Évek", "2"], ["Részlet", "=B1*B2*B3"]);
        Book.Editor.MakeWhatIfTable(Sheet, new WhatIfTable([new(null, new CellPos(3, 1), "Részlet")], new(new CellPos(1, 1), "Kamat", [.1, .2]), new(new CellPos(2, 1), "Évek", [1, 2, 3]), new CellPos(4, 3)));
        Book.Editor.SaveCase(Sheet, "Olcsó", [(new CellPos(1, 1), .05)]);
        Go("E7");
        Book.ShowFormulasCommand.Execute(null);
        await Settle(200);
        await Shot("formulas-what-if");
        Check(Grid_Text("E7") is { Length: > 3 } said && said.Contains("TÁBLA", StringComparison.Ordinal), "the table says what it is: " + Grid_Text("E7") + " / " + Grid_Text("F7"));
        Book.CutWindowCommand.Execute("rows");
        await Settle(200);
        await Shot("formulas-cut");
        Book.LookAtCommand.Execute(ViewKind.Pages);
        await Settle(200);
        await Shot("formulas-pages");
        Book.ShowFormulasCommand.Execute(null);
        await Settle(200);
        var copy = Book.Editor.DuplicateSheet(Sheet).Copy;
        await Settle(200);
        View.PressTab(copy, ModifierKeys.None);
        await Settle(200);
        await Shot("copy");
        Same(ViewKind.Pages, copy.ViewAs, "the copy is seen in the same way");
        Shell.ShowToast("-");
        View.PressTab(Book.Book.Sheets[0], ModifierKeys.Control);
        await Settle(200);
        Check(Book.IsTogether, $"together on paper: {Shell.Toast} / {Shell.Dialog?.Title}, in front {Sheet.Name}");
        Go("B2");
        Type("0,2");
        await Settle(200);
        await Shot("together-pages");
        Same("0,2|0,2", $"{Book.Editor.Shown(Book.Book.Sheets[0], 1, 1)}|{Book.Editor.Shown(copy, 1, 1)}", "typed on both");
        Same("200|400|600", string.Join("|", Enumerable.Range(4, 3).Select(c => Book.Editor.Shown(copy, 7, c))), "the table of the copy follows its own cells");
        Go("E8");
        Shell.ShowToast("-");
        Type("5");
        await Settle(200);
        Note("      into the table of both: " + Shell.Toast + " / " + Book.Problem + " / " + Shell.Dialog?.Title);
        View.Grid.Editor.Cancel();
    }

    /// <summary>What the grid shows in a cell when formulas are to be seen.</summary>
    private string Grid_Text(string cell) => Calc_At(cell) is var (r, c) ? Book.Editor.EditText(Sheet, r, c) : "";

    private static (int Row, int Col) Calc_At(string cell) => A1.TryCell(cell, out var r, out var c) ? (r, c) : default;

    /// <summary>g: every menu behind a button opens, wherever one stands.</summary>
    private async Task EveryMenu()
    {
        var files = Directory.GetFiles(host.Paths.DataDir, "monkey-*.xls?").Order().ToList();
        await Shell.OpenAsync(files[1]);
        await Until(() => Shell.Document is not null && Shell.IsDocumentShown, "opened");
        await Settle(200);
        var (bad, all) = (0, 0);
        foreach (var sheet in Book.Book.Sheets.Where(s => s.State == SheetState.Visible).ToList())
        {
            Book.Show(sheet);
            await Settle(60);
            foreach (var picture in Book.PicturesOf(sheet).Take(3).Select(p => (PictureInfo?)p).Append(null))
            {
                Book.ChoosePicture(picture);
                for (var page = 0; page < 6; page++)
                {
                    View.Ribbon.Show(page, remember: false);
                    await Settle(20);
                    foreach (var button in All<Matrix.Shell.DropButton>(View).Where(b => b.IsVisible && b.IsEnabled).ToList())
                    {
                        var name = System.Windows.Automation.AutomationProperties.GetName(button);
                        try
                        {
                            all++;
                            button.IsChecked = true;
                            await Settle(1);
                            if (button.ContextMenu is { } menu && menu.Items.Count == 0)
                            {
                                bad++;
                                Check(false, $"{sheet.Name} {picture?.Name} {name}: empty");
                            }
                        }
                        catch (Exception e) when (e is not OutOfMemoryException)
                        {
                            bad++;
                            Check(false, $"{sheet.Name} {picture?.Name} {name}: {e}");
                        }
                        button.IsChecked = false;
                    }
                }
            }
        }
        Check(bad == 0, $"{all} menus opened");
    }

    /// <summary>h: somebody types into the list of a diagram and does something else before it has followed.</summary>
    private async Task DiagramInHaste()
    {
        foreach (var next in new[] { "undo", "sheet", "delete", "together", "deleteSheet", "macro", "copySheet", "pages", "cell", "close", "record", "rows", "ungroup" })
        {
            await NewBook();
            Fill("A1", ["1"], ["2"], ["3"]);
            Go("B2");
            var home = Sheet;
            Book.Editor.AddSheet(1, "Másik");
            await Draw(Book.DiagramCommand);
            WordsPanel.Text = "Egy\nKettő";
            WordsPanel.MakeCommand.Execute(null);
            await Settle(200);
            var history = Book.Book.History;
            var (position, start) = (history.Position, Stands());
            ListField.Focus();
            ListField.Text = "Egy\nKettő\nHárom";
            await Settle(10);
            switch (next)
            {
                case "undo": Shell.UndoCommand.Execute(null); break;
                case "sheet": View.PressTab(Book.Book.Sheets[1], ModifierKeys.None); break;
                case "delete": Book.DeletePictureCommand.Execute(null); break;
                case "together": View.PressTab(Book.Book.Sheets[1], ModifierKeys.Control); break;
                case "deleteSheet": Book.SheetCommand.Execute("delete"); break;
                case "macro": Book.Do(() => new Matrix.Sheets.Macros.MacroRunner(Book.Editor, Matrix.Sheets.Macros.MacroProgram.Read("A1 = 5", "hu", Book.Book), Sheet, [Area.Of(0, 0)], null).RunAll()); break;
                case "copySheet": Book.SheetCommand.Execute("copy"); break;
                case "pages": Book.LookAtCommand.Execute(ViewKind.Pages); break;
                case "cell": Click(MiddleOf("A9")); break;
                case "close": Book.ClosePanel(); break;
                case "record": Book.RecordCommand.Execute(null); break;
                case "rows": Go("A1"); Book.InsertRowsCommand.Execute(null); break;
                default: Book.TakeApartCommand.Execute(null); break;
            }
            await Settle(30);
            for (var k = 0; k < 3 && Shell.HasDialog; k++)
            {
                Note($"      {next} asks: {Shell.Dialog!.Title}: {string.Join(" / ", Shell.Dialog.Choices.Select(c => c.Text))}");
                Shell.Dialog.Choices[0].Command.Execute(null);
                await Settle(60);
            }
            await Settle(1000);
            var words = Book.Book.Sheets.Contains(home) ? string.Join(" + ", Book.PicturesOf(home).Select(p => string.Join("|", WordsOn(p)))) : "no sheet";
            Note($"      {next}: {words}; {history.Position - position} steps; undo: {history.UndoName}; {Shell.Toast}");
            var number = 0;
            while (history.Position != position && Shell.UndoCommand.CanExecute(null) && number++ < 9)
            {
                Shell.UndoCommand.Execute(null);
                await Settle(20);
            }
            Check(history.Position == position && Differs(start, Stands()) is null, $"{next}: taken back in {number} steps: " + Differs(start, Stands()));
            // The last chance of the panel to write what it holds.
            await Settle(900);
            Check(history.Position == position, $"{next}: and nothing comes after that ({history.UndoName})");
            Book.ClosePanel();
        }
    }
}
