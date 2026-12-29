// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Xml.Linq;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI;

namespace Matrix.App;

/// <summary>
/// Somebody who presses whatever there is, in a workbook that has everything: nothing goes wrong that was not foreseen, what one does is one step (or a few that are known), and what is taken
/// back is as it was. MATRIX_UI_ONLY is the seed; MATRIX_MONKEY the number of steps.
/// </summary>
internal sealed partial class UiTest
{
    private readonly List<string> _did = [];
    private Random _dice = new(1);
    private const int MonkeyPages = 6;

    private T Pick<T>(IReadOnlyList<T> all) => all[_dice.Next(all.Count)];

    private bool Once(int of) => _dice.Next(of) == 0;

    private async Task Monkey()
    {
        var seed = int.TryParse(Environment.GetEnvironmentVariable("MATRIX_UI_ONLY"), out var n) ? n : 1;
        var most = int.TryParse(Environment.GetEnvironmentVariable("MATRIX_MONKEY"), out var m) ? m : 150;
        _dice = new Random(seed);
        // What the long random test has left at its end; from 900 on the samples of the other parts.
        var files = Directory.GetFiles(host.Paths.DataDir).Where(f => Path.GetExtension(f) is ".xlsx" or ".xlsm" or ".xls" or ".xlsb" && Path.GetFileName(f).StartsWith("monkey-", StringComparison.Ordinal) == (seed < 900) && new FileInfo(f).Length < 300_000 && !Path.GetFileName(f).Contains("locked", StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToList();
        if (files.Count == 0)
        {
            Check(false, "no workbook to begin with: the unit tests make them (MATRIX_SAMPLES)");
            return;
        }
        var path = files[seed % files.Count];
        Note("      " + Path.GetFileName(path));
        await Shell.OpenAsync(path);
        await Until(() => Shell.Document is not null && Shell.IsDocumentShown, "opened");
        Book.Book.Calculator.MostForTables = TimeSpan.FromSeconds(60);
        if (Once(3))
        {
            (_window.Width, _window.Height) = (1100, 700);
        }
        await Settle(200);
        var problems = 0;
        for (var i = 0; i < most && problems < 6; i++)
        {
            var errors = host.UnexpectedErrors;
            var history = Book.Book.History;
            // What is being typed or filled in is ended by whatever comes next: that is a step of its own.
            var quiet = View.Grid.Editor.Session is null && Focused is not TextBox;
            var (position, number, before) = (history.Position, history.LastNumber, history.IsRunning ? null : Stands());
            string what;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                what = await Something();
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                what = "thrown out of it: " + e;
                Check(false, Tell(what));
                problems++;
            }
            if (clock.ElapsedMilliseconds > 1500)
            {
                Note($"      {clock.ElapsedMilliseconds} ms: {what.Split('\n')[0]}");
            }
            _did.Add(what);
            File.WriteAllLines(Path.Combine(OutDir, "did.txt"), _did);
            for (var k = 0; k < 6 && Shell.Dialog is { Choices.Count: > 0 }; k++)
            {
                var d = Shell.Dialog!;
                var c = Pick([.. d.Choices]);
                _did.Add($"    asked: {d.Title} -> {c.Text}");
                c.Command.Execute(null);
                await Settle(30);
            }
            if (Shell.HasDialog)
            {
                Shell.Dialog!.CloseCommand.Execute(null);
                await Settle(30);
            }
            for (var k = 0; k < 400 && Shell.IsBusy; k++)
            {
                await Task.Delay(50);
            }
            if (Shell.IsBusy)
            {
                Check(false, Tell("it is still busy after 20 seconds"));
                return;
            }
            for (var k = 0; k < 5 && !Shell.IsDocumentShown; k++)
            {
                _did.Add("    back from " + Shell.Page?.GetType().Name);
                Shell.BackCommand.Execute(null);
                await Settle(60);
                if (Shell.HasDialog)
                {
                    Pick([.. Shell.Dialog!.Choices]).Command.Execute(null);
                    await Settle(30);
                }
            }
            if (host.UnexpectedErrors != errors)
            {
                problems++;
                Check(false, Tell("an error nobody has foreseen: " + LastError()));
            }
            if (Shell.Document is null)
            {
                Check(false, Tell("the workbook is gone"));
                return;
            }
            if (!ReferenceEquals(history, Book.Book.History) || history.IsRunning)
            {
                continue;
            }
            if (history.Position == position)
            {
                if (before is not null && history.LastNumber == number && Differs(before, Stands()) is { } change)
                {
                    problems++;
                    Check(false, Tell("changed without a step: " + change));
                }
                continue;
            }
            var steps = history.LastNumber - number;
            if (steps > 1 && quiet)
            {
                Note($"      {steps} steps ({history.UndoName}): {what.Split('\n')[0]}");
            }
            if (before is null || steps < 1 || steps > 12 || !Once(2) || View.Grid.Editor.Session is not null)
            {
                continue;
            }
            // Taken back and done again.
            var after = Stands();
            var names = new List<string?> { history.UndoName };
            var back = 0;
            while (history.Position != position && back < 14 && Shell.UndoCommand.CanExecute(null))
            {
                Shell.UndoCommand.Execute(null);
                await Settle(15);
                back++;
            }
            if (back > 1 && quiet)
            {
                Note($"      it took {back} times to undo: {what.Split('\n')[0]}");
            }
            if (history.Position != position)
            {
                problems++;
                Check(false, Tell($"cannot be taken back, {back} times undone, {Shell.Toast}"));
                continue;
            }
            if (Differs(before, Stands()) is { } other)
            {
                problems++;
                Check(false, Tell("taken back, but not as before: " + other));
            }
            for (; back > 0 && Shell.RedoCommand.CanExecute(null); back--)
            {
                Shell.RedoCommand.Execute(null);
                await Settle(15);
            }
            if (back == 0 && Differs(after, Stands()) is { } again)
            {
                problems++;
                Check(false, Tell("done again, but not the same: " + again));
            }
        }
        Check(problems == 0, $"{_did.Count} things done, {problems} problems");
        File.WriteAllLines(Path.Combine(OutDir, "did.txt"), _did);
        View.Grid.Editor.Cancel();
        var saved = Path.Combine(OutDir, $"monkey-saved-{seed}.xlsx");
        File.WriteAllBytes(saved, XlsxWriter.Write(Book.Book, Book.Book.Package?.PartNames.Contains("xl/vbaProject.bin") == true ? XlsxKind.MacroWorkbook : XlsxKind.Workbook));
        await Shot("monkey-end");
    }

    private string Tell(string what) => what + "\n      after: " + string.Join("\n        ", _did.TakeLast(14));

    private string LastError()
    {
        var log = Path.Combine(host.Paths.LogsDir, "errors.log");
        var text = File.Exists(log) ? File.ReadAllText(log) : "";
        return text.Length > 3500 ? text[^3500..] : text;
    }

    private static string? Differs(string[] before, string[] after)
    {
        if (before.AsSpan().SequenceEqual(after))
        {
            return null;
        }
        static string Short(string s) => s.Length > 300 ? s[..300] : s;
        return "\n      - " + string.Join("\n      - ", before.Except(after).Take(6).Select(Short)) + "\n      + " + string.Join("\n      + ", after.Except(before).Take(6).Select(Short));
    }

    /// <summary>Everything that belongs to the workbook, but not where one looks at it.</summary>
    private string[] Stands()
    {
        var book = Book.Book;
        var all = new List<string>();
        foreach (var s in book.Sheets)
        {
            var name = s.Name + ": ";
            all.Add(name + s.State);
            foreach (var e in s.Xml.Elements())
            {
                if (e.Name.LocalName == "sheetViews")
                {
                    var views = new XElement(e);
                    views.Descendants().Attributes().Where(a => a.Name.LocalName is "topLeftCell" or "tabSelected" or "zoomScale" or "zoomScaleNormal" or "zoomScaleSheetLayoutView" or "zoomScalePageLayoutView" or "activePane").Remove();
                    views.Descendants().Where(x => x.Name.LocalName == "selection").Remove();
                    all.Add(name + views);
                }
                else if (e.Name.LocalName is not ("dimension" or "sheetData"))
                {
                    all.Add(name + e);
                }
            }
            all.AddRange(s.Cells.In(Area.Whole).Where(x => !x.Cell.IsBlank || x.Cell.Style > 0).Select(x => $"{name}{A1.Cell(x.Row, x.Col)} ={x.Cell.Formula?.FileText(x.Row, x.Col)} {(x.Cell.Formula?.Tree is { } tree && Editor.IsMoving(tree) ? "" : x.Cell.Value)} {book.Styles[x.Cell.Style].GetHashCode()}"));
            all.AddRange(s.Merges.Select(x => name + "merged " + A1.Range(x)));
            all.AddRange(s.Notes.All.Select(x => $"{name}note {x.At} {x.Text}"));
            all.AddRange(s.Links.All.Select(x => $"{name}link {A1.Range(x.Area)} {x.Target}"));
            all.AddRange(s.Columns.Select(x => $"{name}columns {x.First}-{x.Last} {x.Width} {x.Hidden} {x.Outline}"));
            all.AddRange(s.Cells.Rows().Where(r => r.Data.Props.Height is not null || r.Data.Props.Hidden || r.Data.Props.Outline > 0).Select(r => $"{name}row {r.Row + 1} {r.Data.Props.Height} {r.Data.Props.Hidden} {r.Data.Props.Outline}"));
        }
        all.AddRange(book.Names.Select(x => $"name {x.Name} {x.Text}"));
        all.AddRange(book.Tables.Select(t => $"table {t.Sheet.Name} {t.Xml}"));
        if (book.Package is { } p)
        {
            all.AddRange(p.PartNames.Order(StringComparer.Ordinal).Select(x => $"part {x} {(p.Bytes(x) is { } b ? b.Length + " " + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(b))[..12] : "-")}"));
        }
        return [.. all];
    }

    private async Task<string> Something()
    {
        var what = await One();
        await Settle(Once(6) ? 250 : 25);
        return what;
    }

    private async Task<string> One()
    {
        var grid = View.Grid;
        var worksheets = Book.Book.Sheets.Where(s => s.State == SheetState.Visible).ToList();
        switch (_dice.Next(100))
        {
            case < 7:
                var to = Pick(worksheets);
                var keys = Pick([ModifierKeys.None, ModifierKeys.None, ModifierKeys.None, ModifierKeys.Control, ModifierKeys.Shift]);
                View.PressTab(to, keys);
                return $"sheet {to.Name} {keys}";
            case < 22:
                var used = Sheet.UsedArea;
                int r = _dice.Next(Math.Min(used.Row2 + 4, 60)), c = _dice.Next(Math.Min(used.Col2 + 3, 14));
                var area = Once(12) ? new Area(r, 0, r + _dice.Next(2), A1.MaxCols - 1) : Once(12) ? new Area(0, c, A1.MaxRows - 1, c) : new Area(r, c, Once(2) ? r : r + _dice.Next(5), Once(2) ? c : c + _dice.Next(4));
                Book.Place.Select(area, add: Once(8));
                grid.Focus();
                return "select " + A1.Range(area);
            case < 28:
                if (Book.PicturesOf(Sheet) is { Count: > 0 } pictures && Pick(pictures) is var one)
                {
                    Book.ChoosePicture(one);
                    return $"choose {one.Name}";
                }
                return "nothing to choose";
            case < 38:
                var text = Pick(["12", "3,5", "2026.03.04", "szöveg", "hgoy", "=B2*2", "=SZUM(D2:D9)", "=EGYEDI(B2:B9)", "=GROUPBY(B1:B31;D1:D31;SZUM;3)", "", "igaz", "'007", "több\nsor", "1500 Ft", "=1/0", "=Kiadások!D2+1"]);
                var end = Pick([Key.Enter, Key.Tab, Key.Down, Key.Escape]);
                if (Once(6))
                {
                    // Left open: whatever comes next has to end it.
                    grid.Editor.Begin(text, enterMode: true);
                    return $"begin typing [{text}] in {Sheet.Name}!{Book.Place.Active}";
                }
                var at = $"{Sheet.Name}!{Book.Place.Active}";
                Type(text, end);
                return $"type [{text}] {end} in {at}";
            case < 54:
                var (key, with) = Pick([(Key.Delete, ModifierKeys.None), (Key.C, ModifierKeys.Control), (Key.C, ModifierKeys.Control), (Key.V, ModifierKeys.Control), (Key.V, ModifierKeys.Control), (Key.X, ModifierKeys.Control), (Key.D, ModifierKeys.Control), (Key.R, ModifierKeys.Control),
                    (Key.F6, ModifierKeys.None), (Key.F8, ModifierKeys.None), (Key.F9, ModifierKeys.None), (Key.Escape, ModifierKeys.None), (Key.Escape, ModifierKeys.None), (Key.K, ModifierKeys.Control | ModifierKeys.Shift), (Key.PageDown, ModifierKeys.Control | ModifierKeys.Shift), (Key.PageDown, ModifierKeys.Control),
                    (Key.PageDown, ModifierKeys.None), (Key.Down, ModifierKeys.None), (Key.Right, ModifierKeys.Shift), (Key.End, ModifierKeys.Control), (Key.Home, ModifierKeys.Control), (Key.Add, ModifierKeys.Control), (Key.Subtract, ModifierKeys.Control), (Key.Space, ModifierKeys.None), (Key.Enter, ModifierKeys.None), (Key.F2, ModifierKeys.None),
                    (Key.Down, ModifierKeys.Alt), (Key.OemSemicolon, ModifierKeys.Control), (Key.B, ModifierKeys.Control), (Key.T, ModifierKeys.Control), (Key.Down, ModifierKeys.Control), (Key.Up, ModifierKeys.Shift | ModifierKeys.Control)]);
                var where = $"{Sheet.Name}!{Book.Place.Active}, {Book.ChosenPicture?.Name}";
                grid.Press(key, with);
                return $"key {with} {key} at {where}";
            case < 62:
                return Shell.UndoCommand.CanExecute(null) && Once(2) ? Run(Shell.UndoCommand, null, "undo") : Shell.RedoCommand.CanExecute(null) ? Run(Shell.RedoCommand, null, "redo") : "nothing to undo";
            case < 70:
                return Fill(View.SidePanel);
            case < 74:
                var menus = new List<ContextMenu> { Ribbon.SheetMenu(Book), Ribbon.CellMenu(Book) };
                if (Book.ChosenPicture is not null)
                {
                    menus = [Ribbon.PictureMenu(Book)];
                }
                ICommand[] shut = [Shell.PrintCommand, Shell.SaveAsCommand, Shell.OpenCommand];
                var items = Items(Pick(menus)).Where(i => i.IsEnabled && i.Command is { } c && !shut.Contains(c) && c.CanExecute(i.CommandParameter)).ToList();
                if (items.Count == 0)
                {
                    return "an empty menu";
                }
                var item = Pick(items);
                var stood = $"{Sheet.Name}!{A1.Range(Book.Place.Area)}, {Book.ChosenPicture?.Name}";
                item.Command.Execute(item.CommandParameter);
                return $"menu: {(item.Header as TextBlock)?.Text ?? $"{item.Header}"} ({item.CommandParameter}) at {stood}";
            case < 90 when Book.Panel is not null && !Once(4):
                return Press(View.SidePanel, "panel " + Book.Panel.GetType().Name);
            default:
                View.Ribbon.Show(_dice.Next(MonkeyPages), remember: false);
                await Settle(10);
                return Press(Once(8) ? View : View.Ribbon, "ribbon");
        }
    }

    private static string Run(ICommand command, object? with, string name)
    {
        command.Execute(with);
        return name;
    }

    /// <summary>Something in the panel is filled in.</summary>
    private string Fill(FrameworkElement part)
    {
        var fields = All<Control>(part).Where(c => c is { IsVisible: true, IsEnabled: true } and (TextBox { IsReadOnly: false } or ComboBox or CheckBox or RadioButton or ListBox) && c.TemplatedParent is not ComboBox).ToList();
        if (fields.Count == 0)
        {
            return "nothing to fill in";
        }
        var field = Pick(fields);
        var name = $"{Book.Panel?.GetType().Name} {field.GetType().Name} {System.Windows.Automation.AutomationProperties.GetName(field)}";
        switch (field)
        {
            case TextBox t:
                t.Focus();
                t.Text = Pick(["", "12", "3,5", "A1:B4", "B2", "szöveg", "=B2*2", "Kiadások!D2:D9", "-1", "Egy\nKettő", "x"]);
                return $"{name} := {t.Text}";
            case ComboBox b when b.Items.Count > 0:
                b.Focus();
                b.SelectedIndex = _dice.Next(b.Items.Count);
                return $"{name} := {b.SelectedIndex}";
            case ListBox l when l.Items.Count > 0:
                l.SelectedIndex = _dice.Next(l.Items.Count);
                return $"{name} := {l.SelectedIndex}";
            case ToggleButton toggle:
                toggle.Focus();
                toggle.IsChecked = toggle is RadioButton || toggle.IsChecked != true;
                return $"{name} := {toggle.IsChecked}";
            default:
                return name;
        }
    }

    /// <summary>Any button there is, or something out of the menu behind it.</summary>
    private string Press(FrameworkElement part, string of)
    {
        ICommand[] never = [Shell.MenuCommand, Shell.NewCommand, Shell.NewFromCommand, Shell.OpenCommand, Shell.OpenPathCommand, Shell.FullScreenCommand, Shell.PrintCommand, Shell.HelpCommand, Shell.SettingsCommand, Shell.PasswordCommand, Shell.SaveCommand, Shell.SaveAsCommand, Shell.AboutCommand];
        var buttons = All<ButtonBase>(part).Where(b => b is { IsVisible: true, IsEnabled: true } && b is not RepeatButton && b.TemplatedParent is not (ComboBox or ScrollBar) && !never.Contains(b.Command)).ToList();
        if (buttons.Count == 0)
        {
            return $"no button in {of}";
        }
        var button = Pick(buttons);
        string Name(FrameworkElement e) => System.Windows.Automation.AutomationProperties.GetName(e) is { Length: > 0 } said ? said : System.Windows.Automation.AutomationProperties.GetAutomationId(e) is { Length: > 0 } id ? id : (e as ContentControl)?.Content?.ToString() ?? "?";
        if (button.ContextMenu is { } menu && button is ToggleButton drop)
        {
            drop.IsChecked = true;
            var items = Items(menu).Where(i => i.IsEnabled && i.Command is { } c && !never.Contains(c) && c.CanExecute(i.CommandParameter)).ToList();
            menu.IsOpen = false;
            drop.IsChecked = false;
            if (items.Count == 0)
            {
                return $"{of}: empty menu {Name(button)}";
            }
            var item = Pick(items);
            item.Command.Execute(item.CommandParameter);
            return $"{of}: {Name(button)} > {(item.Header as TextBlock)?.Text ?? $"{item.Header}"} ({item.CommandParameter}) at {Sheet.Name}!{A1.Range(Book.Place.Area)}, {Book.ChosenPicture?.Name}";
        }
        if (button.Command is { } command)
        {
            if (!command.CanExecute(button.CommandParameter))
            {
                return $"{of}: {Name(button)} cannot be pressed";
            }
            button.Focus();
            command.Execute(button.CommandParameter);
        }
        else
        {
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }
        return $"{of}: {Name(button)} ({button.CommandParameter}) at {Sheet.Name}!{A1.Range(Book.Place.Area)}, {Book.ChosenPicture?.Name}";
    }

    private static IEnumerable<MenuItem> Items(ItemsControl menu) => menu.Items.OfType<MenuItem>().SelectMany(i => i.Items.Count > 0 ? Items(i) : [i]);
}
