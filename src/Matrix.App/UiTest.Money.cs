// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Matrix.Common.Settings;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI;
using Matrix.Sheets.UI.Panels;

namespace Matrix.App;

/// <summary>Templates, groups and subtotals, repeated rows, texts taken apart, totals by category, and text files.</summary>
internal sealed partial class UiTest
{
    private async Task Money()
    {
        await Part("templates", TemplatesOnTheStartPage);
        await Part("subtotals", Subtotals);
        await Part("groups", Groups);
        await Part("repeated rows", RepeatedRows);
        await Part("texts taken apart", TakingApart);
        await Part("totals", Totals);
        await Part("text files", TextFiles);
        await Part("looks of groups", MoneyLooks);
    }

    private void ClickAt(Rect r)
    {
        var p = new Point(r.X + (r.Width / 2), r.Y + (r.Height / 2));
        View.Grid.Press(p, false, 1, ModifierKeys.None);
        View.Grid.Release(p);
    }

    /// <summary>The panels are told of changes a moment later.</summary>
    private static Task Told() => Settle(350);

    private string Column(string column, int from, int to) => string.Join('|', Enumerable.Range(from, to - from + 1).Select(r => Shown(column + r)));

    private static object[][] Costs =>
    [
        ["Dátum", "Kategória", "Bolt", "Összeg"], ["2026.10.03", "Étel", "Piac", "4000"], ["2026.10.05", "Lakás", "Víz", "6000"], ["2026.11.02", "Étel", "Bolt", "2500"], ["2026.11.09", "Autó", "Benzin", "15000"], ["2026.11.20", "Lakás", "Gáz", "9000"], ["2026.12.01", "Étel", "Piac", "3500"],
    ];

    private async Task TemplatesOnTheStartPage()
    {
        var old = _window;
        _window = host.NewWindow();
        _window.WindowStartupLocation = WindowStartupLocation.Manual;
        (_window.Width, _window.Height) = (1380, 880);
        old.Close();
        await Settle(200);
        old.ViewModel.Dialog?.Choices[1].Command.Execute(null);
        await Settle(200);
        await Shot("templates");
        var tiles = All<ButtonBase>(_window).Where(b => b.IsVisible && b.DataContext is TemplateTile).ToList();
        Same("Havi költségvetés|Bevétel-kiadás napló|Számlák és határidők|Leltár|Címlista", string.Join('|', tiles.Select(NameOf)), "the start page offers the templates");
        var offered = tiles.Select(t => (TemplateTile)t.DataContext).ToList();
        foreach (var tile in offered)
        {
            Shell.NewFromCommand.Execute(tile);
            await Until(() => Shell.Document is WorkbookViewModel b && b.SuggestedName == tile.Name && Shell.IsDocumentShown, $"“{tile.Name}” opened, and is called so");
            await Settle(300);
            Check(!Book.Book.History.IsDirty && Book.OpenedFrom is null, "there is nothing to save in it yet, and it belongs to no file");
            Same(1, host.Windows.Count, "it takes the place of a template that is not filled in");
            await Shot("template-" + tile.Template.Id);
            var wrong = Book.Book.Sheets.Where(s => s.IsWorksheet).SelectMany(s => s.Cells.In(s.UsedArea).Where(c => s.ValueAt(c.Row, c.Col).IsError || Book.Editor.Shown(s, c.Row, c.Col).StartsWith('#')).Select(c => $"{s.Name}!{A1.Cell(c.Row, c.Col)}")).ToList();
            Same(0, wrong.Count, "no cell shows an error: " + string.Join(", ", wrong.Take(5)));
            Shell.MenuCommand.Execute(null);
            await Settle(60);
        }
        // One of them filled in as the user would do it.
        Shell.NewFromCommand.Execute(offered.First(t => t.Template.Id == "budget"));
        await Until(() => Book.SuggestedName == "Havi költségvetés" && Shell.IsDocumentShown, "the budget once more");
        await Settle(250);
        Same("C12", Book.Place.Active.ToString(), "one begins at the first amount");
        Type("400000", Key.Tab);
        Type("410000");
        Go("C16");
        Type("120000", Key.Tab);
        Type("125000");
        Same("280 000 Ft|285 000 Ft|5 000 Ft", $"{Money("C9")}|{Money("D9")}|{Money("E9")}", "what is left over is worked out");
        Check(Book.Book.History.IsDirty, "now there is something to save");
        await Shot("template-budget-filled");
        var path = Path.Combine(OutDir, "koltsegvetes.xlsx");
        _picker.Answers.Enqueue(path);
        Shell.SaveCommand.Execute(null);
        await Until(() => File.Exists(path) && IsFree, "it is saved");
        Check(_picker.Offered?.StartsWith("Havi költségvetés", StringComparison.Ordinal) == true, "under the name of the template: " + _picker.Offered);
        var again = XlsxReader.Read(File.ReadAllBytes(path), Loc.Instance.Texts.Culture);
        Same("280000", again.Sheets[0].ValueAt(8, 2).Number.ToString("0"), "with its formulas");

        // Something typed into one is not thrown away for the next one.
        var count = host.Windows.Count;
        Go("C17");
        Type("5000");
        Shell.MenuCommand.Execute(null);
        Shell.NewFromCommand.Execute(new TemplateTile(host.Modules[0].Templates[1], host.Modules[0]));
        await Until(() => host.Windows.Count == count + 1, "another template gets a window of its own when there is something to lose");
        await Settle(200);
        host.Windows.Last(w => w != _window).Close();
        await Settle(150);
        Shell.Home();

        Loc.Instance.SetLanguage("en");
        await NewBook();
        Shell.MenuCommand.Execute(null);
        await Settle(100);
        await Shot("templates-english");
        foreach (var t in host.Modules[0].Templates)
        {
            Shell.NewFromCommand.Execute(new TemplateTile(t, host.Modules[0]));
            await Until(() => Shell.Document is WorkbookViewModel b && b.SuggestedName == Loc.Get(t.NameKey) && Shell.IsDocumentShown, $"“{Loc.Get(t.NameKey)}” opened");
            await Settle(250);
            await Shot($"template-{t.Id}-english");
        }
        Loc.Instance.SetLanguage("hu");
    }

    private async Task Subtotals()
    {
        await NewBook();
        Fill("A1", Costs);
        Go("D2:F7");
        Book.FormatCommand.Execute("#,##0");
        Go("F1");
        Book.FormatCommand.Execute("#,##0");
        Type("=SUM(D2:D7)");
        Go("B4");
        Book.SubtotalCommand.Execute(null);
        var panel = (SubtotalPanel)Book.Panel!;
        Same("Kategória|Összeg", $"{panel.Group?.Text}|{string.Join(',', panel.Columns.Where(c => c.IsOn).Select(c => c.Text))}", "the panel guesses what to group by and what to add up");
        Check(panel.WillSort && !panel.HasSubtotals && panel.Doubled is null, "it says that the list will be sorted");
        await Shot("subtotal-before");

        // Cells cut before are forgotten; what is being typed is entered first.
        Go("D2");
        Book.CutCommand.Execute(null);
        Go("D7");
        View.Grid.Editor.Begin("4500", enterMode: true);
        panel.AddCommand.Execute(null);
        await Told();
        Check(Book.CopiedArea is null, "what had been cut is not left lying about");
        Same("Autó|Autó összesen|Étel|Étel|Étel|Étel összesen|Lakás|Lakás|Lakás összesen|Végösszeg", Column("B", 2, 11), "every group has its row");
        Same("15 000|15 000|4 000|2 500|4 500|11 000|6 000|9 000|15 000|41 000", string.Join('|', Enumerable.Range(2, 10).Select(r => Money("D" + r))), "with its total, and what was being typed counts");
        Check(panel.HasSubtotals && panel.Doubled?.Contains("F1", StringComparison.Ordinal) == true, "a formula that counts everything twice is told: " + panel.Doubled);
        Same(1, Book.Book.Sheets.Count, "all on the same sheet");
        await Shot("subtotal");

        // Another way of counting takes the place of the first one.
        panel.Kind = panel.Kinds.First(k => k.Value == TotalKind.Average);
        panel.AddCommand.Execute(null);
        await Told();
        Same("Autó|Autó – átlag|Étel", Column("B", 2, 4), "averages instead of sums");
        Shell.UndoCommand.Execute(null);
        await Told();
        Same("Autó összesen", Shown("B3"), "one step back: sums");
        Check(ReferenceEquals(Book.Panel, panel) && panel.HasSubtotals, "the panel knows");

        // Sorting would mix them up.
        Go("D4");
        Book.SortCommand.Execute("up");
        await Settle();
        Check(Shell.Toast?.Contains("részösszeg", StringComparison.OrdinalIgnoreCase) == true && Shown("B3") == "Autó összesen", "a list with subtotals is not sorted: " + Shell.Toast);

        panel.RemoveCommand.Execute(null);
        await Told();
        Same("Autó|Étel|Étel|Étel|Lakás|Lakás|", Column("B", 2, 8), "removed: only the list is left");
        Same("41 000", Money("F1"), "and the formula beside it adds up the right cells: " + Book.Editor.EditText(Sheet, 0, 5));
        Same(0, Sheet.RowOutline.Depth, "no groups are left either");
        Check(!panel.HasSubtotals && panel.Doubled is null, "the panel knows this as well");
        Shell.UndoCommand.Execute(null);
        Shell.UndoCommand.Execute(null);
        await Told();
        Same("Étel|Lakás|Étel|Autó|Lakás|Étel|", Column("B", 2, 8), "undone: the list as it was, in its old order");
        Shell.RedoCommand.Execute(null);
        await Told();
        Same("Végösszeg", Shown("B11"), "redone");
        Shell.UndoCommand.Execute(null);

        // By month.
        await Told();
        panel.Kind = panel.Kinds.First(k => k.Value == TotalKind.Sum);
        panel.Group = panel.Groups[0];
        Check(panel.HasUnits && panel.ChosenUnit?.Value == GroupUnit.Month && !panel.WillSort, "days are taken by month");
        panel.AddCommand.Execute(null);
        await Told();
        Same("10 000|26 500|4 500", $"{Money("D4")}|{Money("D8")}|{Money("D10")}", "a total for every month: " + Column("A", 1, 11));
        await Shot("subtotal-months");
        Shell.UndoCommand.Execute(null);

        // Another sheet, and a table.
        var home = Sheet;
        AddSheet();
        await Told();
        Check(Book.Panel is SubtotalPanel { HasNoList: true }, "on an empty sheet the panel says there is no list");
        Fill("A1", ["Ki", "Mennyi"], ["a", "1"], ["b", "2"], ["a", "3"]);
        Go("A2");
        Book.TableCommand.Execute(null);
        Book.SubtotalCommand.Execute(null);
        panel = (SubtotalPanel)Book.Panel!;
        Check(panel.IsTable && !panel.CanAdd, "a table can have none, and the panel says what to do instead");
        await Shot("subtotal-table");
        panel.PlainCommand.Execute(null);
        await Told();
        Check(!panel.IsTable && panel.CanAdd, "made a plain list it can");
        panel.AddCommand.Execute(null);
        await Told();
        Same("a|a|a összesen|b|b összesen|Végösszeg", Column("A", 2, 7), "and it does");
        Book.Show(home);
        await Told();
        Check(panel.List.Sheet == home && panel.CanAdd && !panel.HasSubtotals, "back on the first sheet the panel is about the list there");
        Book.ClosePanel();
    }

    private async Task Groups()
    {
        await NewBook();
        Fill("A1", Costs);
        Go("B4");
        Book.SubtotalCommand.Execute(null);
        ((SubtotalPanel)Book.Panel!).AddCommand.Execute(null);
        Book.ClosePanel();
        await Settle();
        Same(2, Sheet.RowOutline.Depth, "the groups and the whole list");
        var group = Sheet.RowOutline.Groups.First(g => g.Summary == 6);
        var button = View.Grid.FoldButton(group);
        Check(button is { Width: >= 16 }, $"there is a button to fold a group up: {button}");
        ClickAt(button!.Value);
        await Settle();
        Check(Sheet.RowOutline.Groups.First(g => g.Summary == 6).IsFolded && View.Grid.RectOf(3, 0) is null, "a click folds it up");
        Same("csoport becsukása", Book.Book.History.UndoName is { } n ? Loc.Get(n) : "", "it can be undone");
        await Shot("group-folded");
        ClickAt(View.Grid.FoldButton(Sheet.RowOutline.Groups.First(g => g.Summary == 6))!.Value);
        await Settle();
        Check(View.Grid.RectOf(3, 0) is not null, "another one folds it out");
        Go("B4");
        ClickAt(View.Grid.LevelButton(true, 2));
        await Settle();
        Check(View.Grid.RectOf(3, 0) is null && View.Grid.RectOf(6, 0) is not null, "the 2 shows only the totals");
        Same("B7", Book.Place.Active.ToString(), "the active cell went to the total of its group");
        await Shot("group-level-2");
        ClickAt(View.Grid.LevelButton(true, 1));
        await Settle();
        Check(View.Grid.RectOf(6, 0) is null && View.Grid.RectOf(10, 0) is not null, "the 1 only the grand total");
        ClickAt(View.Grid.LevelButton(true, 3));
        await Settle();
        Check(View.Grid.RectOf(3, 0) is not null, "the 3 everything");
        Go("B4");
        Check(Book.FoldCommand.CanExecute(true) && !Book.FoldCommand.CanExecute(false), "in a group that is open one can only fold up");
        Book.FoldCommand.Execute(true);
        Book.FoldCommand.Execute(false);
        Check(!Sheet.RowOutline.Groups.Any(g => g.IsFolded), "and out again from its total");
        Book.FoldAllCommand.Execute(true);
        await Settle();
        Check(View.Grid.RectOf(6, 0) is null, "all groups fold up");
        Book.FoldAllCommand.Execute(false);
        await Settle();

        // While something is typed: it is entered first, and then the group folds up.
        Go("C4");
        View.Grid.Editor.Begin("Vásár", enterMode: true);
        ClickAt(View.Grid.FoldButton(Sheet.RowOutline.Groups.First(g => g.Summary == 6))!.Value);
        await Settle();
        Same("Vásár", Shown("C4"), "what was being typed is in its cell");
        Check(Sheet.RowOutline.Groups.First(g => g.Summary == 6).IsFolded, "and the group is folded up");
        Book.FoldAllCommand.Execute(false);

        // A press on a row number still means the row.
        var row = View.Grid.RectOf(3, 0)!.Value;
        var x = View.Grid.LevelButton(true, 3).Right + 12;
        ClickAt(new Rect(x, row.Y, 2, row.Height));
        Same("4:4", A1.Range(Book.Place.Area), "the row numbers are where they are drawn");

        // By hand, with the keys.
        AddSheet();
        Fill("A1", ["Név", "Jan", "Feb", "Már", "Összesen"], ["Kati", "1", "2", "3", "=SUM(B2:D2)"], ["Pista", "4", "5", "6", "=SUM(B3:D3)"]);
        Go("B:D");
        View.Grid.Press(Key.System, ModifierKeys.Alt | ModifierKeys.Shift);
        Check(View.Grid.Press(Key.Right, ModifierKeys.Alt | ModifierKeys.Shift) && Sheet.ColumnOutline.Depth == 1, "Alt+Shift+→ groups the columns");
        await Settle();
        await Shot("group-columns");
        var columns = Sheet.ColumnOutline.Groups[0];
        ClickAt(View.Grid.FoldButton(columns)!.Value);
        await Settle();
        Check(View.Grid.RectOf(0, 2) is null && View.Grid.RectOf(0, 4) is not null, "they fold up into the total beside them");
        Same("E", A1.Col(Book.Place.Active.Col), "the active cell is seen");
        await Shot("group-columns-folded");
        Go("E1");
        Book.FoldCommand.Execute(false);
        Go("B:D");
        View.Grid.Press(Key.Left, ModifierKeys.Alt | ModifierKeys.Shift);
        await Settle();
        Check(Sheet.ColumnOutline.Depth == 0 && View.Grid.RectOf(0, 0)!.Value.Y < 40, "Alt+Shift+← takes the group away, and its strip");
        Go("A2:A3");
        Book.CutCommand.Execute(null);
        Book.GroupCommand.Execute("rows");
        Check(Sheet.RowOutline.Depth == 1 && Book.CopiedArea is null, "grouping forgets what had been cut");
        Shell.UndoCommand.Execute(null);
        Same(0, Sheet.RowOutline.Depth, "undone");
        Go("A:B");
        Book.GroupCommand.Execute("rows");
        Same(Loc.Get("Group_SelectRows"), Shell.Toast, "whole columns are no rows to group");
        Go("A9");
        Book.UngroupCommand.Execute(null);
        Same(Loc.Get("refused.noGroup"), Shell.Toast, "nothing to take away is told");
    }

    private async Task RepeatedRows()
    {
        await NewBook();
        Fill("A1", ["Név", "Város", "Pont"], ["Anna", "Győr", "3"], ["Béla", "Pécs", "5"], ["anna", "Győr", "3"], ["Cili", "Eger", "1"], ["Béla", "Pécs", "6"], ["Anna", "Győr", "3"]);
        Fill("E1", ["mellette"], [""], [""], [""], [""], [""], ["marad"]);
        Go("B3");
        Book.RepeatsCommand.Execute(null);
        var panel = (RepeatsPanel)Book.Panel!;
        Check(panel.HasRepeats && panel.Result.Contains('2', StringComparison.Ordinal) && panel.Columns.All(c => c.IsOn), "whole rows that come back: " + panel.Result);
        await Shot("repeats");
        Check(panel.MarkedOn(Sheet).Contains((3, 0)) && !panel.MarkedOn(Sheet).Contains((1, 0)), "the later ones are framed, not the first");
        panel.NextCommand.Execute(null);
        Same("A4", Book.Place.Active.ToString(), "it shows the next one");
        panel.NextCommand.Execute(null);
        Same("A7", Book.Place.Active.ToString(), "and the next one");
        panel.NextCommand.Execute(null);
        Same("A4", Book.Place.Active.ToString(), "and begins again");
        panel.Columns[2].IsOn = false;
        Check(panel.Result.Contains('3', StringComparison.Ordinal), "without the points there are more: " + panel.Result);
        // A header typed over does not change what is ticked.
        Go("C1");
        Type("Pontszám");
        await Told();
        Same("Név,Város", string.Join(',', panel.Columns.Where(c => c.IsOn).Select(c => c.Text)), "the ticks stay when a column gets another name");
        panel.CopyCommand.Execute(null);
        await Told();
        Same("Név|Anna|Béla|Cili|", Column("A", 1, 5), "a copy without them on a new sheet: " + Sheet.Name);
        Check(Book.Panel is RepeatsPanel { HasRepeats: false }, "there are none on it");
        Book.Show(Book.Book.Sheets[0]);
        await Told();
        Go("A2");
        Book.CutCommand.Execute(null);
        panel = (RepeatsPanel)Book.Panel!;
        panel.Columns[2].IsOn = false;
        panel.RemoveCommand.Execute(null);
        await Told();
        Same("Név|Anna|Béla|Cili|", Column("A", 1, 5), "the first of each stays");
        Same("marad", Shown("E7"), "what is beside the list stays where it was");
        Check(!panel.HasRepeats && Book.CopiedArea is null, "none are left");
        await Shot("repeats-removed");
        Shell.UndoCommand.Execute(null);
        await Told();
        Same("Név|Anna|Béla|anna|Cili|Béla|Anna", Column("A", 1, 7), "undone");
        Check(panel.HasRepeats, "and the panel finds them again");
        // A few columns selected do not make a list of their own: the rows would be torn apart.
        Go("A2:B7");
        await Told();
        Same("A1:C7", A1.Range(panel.List.Area), "two columns selected still mean the whole list");
        Book.ClosePanel();
        Go("B2:B7");
        Book.RepeatsCommand.Execute(null);
        Same("Város", string.Join(',', ((RepeatsPanel)Book.Panel!).Columns.Where(c => c.IsOn).Select(c => c.Text)), "a selected column is the one looked at");
        foreach (var c in ((RepeatsPanel)Book.Panel!).Columns)
        {
            c.IsOn = false;
        }
        Same(Loc.Get("Repeats_NoColumn"), ((RepeatsPanel)Book.Panel!).Result, "with nothing ticked it says what to do");
        Book.ClosePanel();
    }

    private async Task TakingApart()
    {
        await NewBook();
        Fill("A1", ["Név", "Város"], ["Kovács Kati", "Győr"], ["Nagy Pista", "Pécs"], ["Szabó-Tóth Éva Mária", "Eger"]);
        Go("A2");
        Book.SplitCommand.Execute(null);
        var panel = (SplitPanel)Book.Panel!;
        Check(panel.Space && !panel.Comma && panel.WillInsert, "names are taken apart at spaces, and the town is not written over");
        await Shot("split");
        Loc.Instance.SetLanguage("en");
        Same(Loc.F("Split_Parts", 3), panel.Result, "in another language it says the same");
        Loc.Instance.SetLanguage("hu");
        panel.FirstOnly = true;
        Same("Szabó-Tóth|Éva Mária", string.Join('|', panel.Lines[^1].Parts), "only at the first space");
        Go("A3");
        Check(panel.FirstOnly, "going on in the column changes nothing");
        View.Grid.Editor.Begin("Nagy István", enterMode: true);
        panel.SplitCommand.Execute(null);
        await Told();
        Same("Kovács|Nagy|Szabó-Tóth", Column("A", 2, 4), "the first part stays");
        Same("Kati|István|Éva Mária", Column("B", 2, 4), "the rest is beside it, with what was being typed");
        Same("Város|Győr|Pécs|Eger", Column("C", 1, 4), "the towns moved over");
        Check(Book.Panel is null, "the panel is done");
        await Shot("split-done");
        Shell.UndoCommand.Execute(null);
        Same("Kovács Kati|Győr", $"{Shown("A2")}|{Shown("B2")}", "undone in one step");
        Go("D1");
        Fill("D1", ["12;5;alma"], ["7;;körte"]);
        Go("D1:D2");
        Book.CutCommand.Execute(null);
        Book.SplitCommand.Execute(null);
        panel = (SplitPanel)Book.Panel!;
        Check(panel.Semicolon && !panel.Space && !panel.WillInsert, "the mark is guessed, and there is room");
        panel.Semicolon = false;
        Check(!panel.SplitCommand.CanExecute(null) && panel.Result == Loc.Get("Split_Nothing"), "without a mark there is nothing to do");
        panel.Other = ";";
        panel.SplitCommand.Execute(null);
        await Told();
        Same("12|5|alma|7||körte", string.Join('|', new[] { "D1", "E1", "F1", "D2", "E2", "F2" }.Select(Shown)), "taken apart at a mark one types");
        Check(Sheet.ValueAt(0, 3).IsNumber && Book.CopiedArea is null, "numbers are numbers");
        Book.SplitCommand.Execute(null);
        AddSheet();
        await Told();
        Check(Book.Panel is null, "on another sheet the panel closes");
    }

    private async Task Totals()
    {
        await NewBook();
        Fill("A1", Costs);
        Go("D2:D7");
        Book.FormatCommand.Execute("#,##0\\ \"Ft\"");
        Go("D3");
        Book.SummaryCommand.Execute(null);
        var panel = (SummaryPanel)Book.Panel!;
        string Lines() => string.Join('|', panel.Lines.Select(l => $"{l.Name}={l.Result}")).Replace((char)160, ' ').Replace((char)0x202F, ' ');
        Same("Kategória/Összeg", $"{panel.Group?.Text}/{panel.Value?.Text}", "one click: the categories and the amounts are found");
        Same("Autó=15 000 Ft|Étel=10 000 Ft|Lakás=15 000 Ft", Lines(), "how much in each category");
        Check(panel.Totals[0].Result.Replace((char)160, ' ').Replace((char)0x202F, ' ') == "40 000 Ft" && panel.Totals.Count == 4, "and the sum of the column: " + string.Join(", ", panel.Totals.Select(t => $"{t.Name} {t.Result}")));
        await Shot("summary");
        Go("D2:D3");
        Same("10 000 Ft", panel.Totals[0].Result.Replace((char)160, ' ').Replace((char)0x202F, ' '), "of the selected cells: " + panel.TotalsOf);
        Same("Autó=15 000 Ft|Étel=10 000 Ft|Lakás=15 000 Ft", Lines(), "the categories are still those of the whole list");
        panel.IsAverage = true;
        Same("Étel=3 333 Ft", Lines().Split('|')[1], "averages");
        panel.IsAverage = false;
        panel.Group = panel.Groups[0];
        Same("2026. október=10 000 Ft|2026. november=26 500 Ft|2026. december=3 500 Ft", Lines(), "by month");
        panel.Value = panel.Values[0];
        Same("2026. október=2|2026. november=3|2026. december=1", Lines(), "or only how many");
        panel.Group = panel.Groups[1];
        panel.Value = panel.Values.First(v => v.Text == "Összeg");
        Go("D2");
        View.Grid.Editor.Begin("5000", enterMode: true);
        panel.ToSheetCommand.Execute(null);
        await Told();
        Same("Összesítés", Sheet.Name, "on a sheet of its own");
        Check(Book.Panel is null, "the panel is done");
        Same("Autó|Étel|Lakás", Column("A", 2, 4), "with the categories: " + Column("A", 1, 6));
        Same("11 000 Ft", Money("B3"), "and what was being typed counts");
        await Shot("summary-sheet");
        var made = Sheet;
        Book.Show(Book.Book.Sheets[0]);
        Go("D2");
        Type("6000");
        Same(12000d, made.ValueAt(2, 1).Number, "it follows the list");
        Shell.UndoCommand.Execute(null);
        Shell.UndoCommand.Execute(null);
        await Told();
        Same(1, Book.Book.Sheets.Count, "undone");
        Go("D3");
        Book.SummaryCommand.Execute(null);
        Go("H20");
        await Told();
        Check(((SummaryPanel)Book.Panel!).HasNoList, "away from a list it says so");
        Book.ClosePanel();
    }

    /// <summary>Statements as banks send them; made up here, name and number alike.</summary>
    private const string Statement = "Számlaszám:;11111111-22222222-00000000\nIdőszak:;2026.10.01 - 2026.10.31\n\nKönyvelés napja;Megnevezés;Ellenszámla;Összeg;Azonosító\n2026.10.02;Fizetés;00012345-00000001;\"412 500,00\";000123\n2026.10.03;Kártyás vásárlás – Piactér;00012345-00000002;\"-4 250,50\";000124\n2026.10.10;Átutalás, űrkutatás;00012345-00000003;\"-60 000,00\";000125\n";

    private async Task TextFiles()
    {
        // The workbook that is the text file.
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var old = Path.Combine(OutDir, "kivonat.csv");
        await File.WriteAllBytesAsync(old, Encoding.GetEncoding(1250).GetBytes(Statement.Replace('–', '-')));
        await NewBook();
        await Shell.OpenAsync(old);
        await Until(() => Book.OpenedFrom == old && !Shell.IsBusy, "a bank statement opened");
        await Settle(300);
        await Shot("text-file");
        Check(Book.Notice == Loc.Get("Import_Opened") && Book.HasImportSettings, "it says that it can be read in another way");
        Check(View.Grid.Metrics.BestWidth(0, 4, 6) <= Sheet.Columns[0].Width && View.Grid.Metrics.BestWidth(3, 4, 6) <= Sheet.Columns[3].Width, "days and amounts have the room they need");
        Same("Könyvelés napja|Megnevezés|Ellenszámla|Összeg|Azonosító", string.Join('|', "ABCDE".Select(c => Shown(c + "4"))), "the header has its accents");
        Same("000123|Átutalás, űrkutatás", $"{Shown("E5")}|{Shown("B7")}", "zeros in front stay");
        Check(Sheet.ValueAt(4, 3) is { IsNumber: true, Number: 412500 } && Sheet.ValueAt(5, 3).Number == -4250.5 && Sheet.ValueAt(4, 0).IsNumber, "amounts and days are numbers");
        Book.ImportSettingsCommand.Execute(null);
        await Settle(100);
        var panel = (ImportPanel)Book.Panel!;
        Same("Könyvelés napja|Megnevezés|Ellenszámla|Összeg|Azonosító", string.Join('|', panel.Columns.Select(c => c.Name)), "every column can be set");
        await Shot("text-file-settings");
        panel.SkipsPreface = true;
        Same("Könyvelés napja|000123", $"{Shown("A1")}|{Shown("E2")}", "without the lines above the list");
        panel.Columns[4].Kind = panel.Kinds.First(k => k.Value.Kind == ImportKind.Number);
        Same("123", Shown("E2"), "the last column as numbers");
        panel.Columns[2].Kind = panel.Kinds.First(k => k.Value.Kind == ImportKind.Skip);
        Same("Összeg", Shown("C1"), "a column left out");
        await Settle(100);
        await Shot("text-file-changed");
        Check(Book.Book.History.CanUndo, "it is a step");
        panel.DoneCommand.Execute(null);
        await Told();
        Check(Book.Panel is null && Book.HasImportSettings, "done, and it can still be changed");
        Book.ImportSettingsCommand.Execute(null);
        Same("Összeg", Shown("C1"), "opening the settings again changes nothing");
        ((ImportPanel)Book.Panel!).Columns[2].Kind = panel.Kinds[0];
        Same("Ellenszámla|123", $"{Shown("C1")}|{Shown("E2")}", "only what one changes");
        Shell.UndoCommand.Execute(null);
        await Told();
        Same("Számlaszám:|000123", $"{Shown("A1")}|{Shown("E5")}", "all of it is one step to undo");
        Check(!Book.Book.History.CanUndo && Book.Panel is null, "nothing is left to undo");
        Shell.RedoCommand.Execute(null);
        Same("Könyvelés napja", Shown("A1"), "redone");
        Shell.UndoCommand.Execute(null);
        // The wrong encoding on purpose, and back.
        Book.ImportSettingsCommand.Execute(null);
        panel = (ImportPanel)Book.Panel!;
        panel.Encoding = panel.Encodings.First(e => e.Value == 852);
        Check(Shown("A4") != "Könyvelés napja", "read with the wrong letters: " + Shown("A4"));
        panel.Encoding = panel.Encodings.First(e => e.Value == 1250);
        Same("Könyvelés napja", Shown("A4"), "and with the right ones");
        panel.Separator = panel.Separators.First(s => s.Value == ',');
        await Settle(100);
        Check(Shown("A4").Contains(';', StringComparison.Ordinal), "with commas it is no list");
        panel.CancelCommand.Execute(null);
        await Told();
        Same("Könyvelés napja|Megnevezés", $"{Shown("A4")}|{Shown("B4")}", "as it was");
        Check(Book.Panel is null && Book.HasImportSettings && !Book.Book.History.IsDirty, "with nothing to save");
        // Once something else has been done, reading again would undo it.
        Book.ImportSettingsCommand.Execute(null);
        Go("G1");
        Type("saját");
        await Told();
        Check(Book.Panel is null && !Book.HasImportSettings && Book.Notice is null, "after typing something the settings are over");
        Same("saját", Shown("G1"), "and what was typed is there");

        // Into a workbook that is there already.
        await NewBook();
        Fill("A1", ["Ez", "az enyém"]);
        var home = Sheet;
        _picker.Answers.Enqueue(old);
        Go("A1:B1");
        Book.CutCommand.Execute(null);
        Book.ImportCommand.Execute(null);
        await Until(() => Book.Panel is ImportPanel && !Shell.IsBusy, "the file is read into the workbook");
        await Settle(200);
        Same("kivonat|2", $"{Sheet.Name}|{Book.Book.Sheets.Count}", "on a sheet of its own");
        await Shot("import");
        panel = (ImportPanel)Book.Panel!;
        Loc.Instance.SetLanguage("en");
        Same(Loc.Get("Import_DateYmd"), panel.Columns[0].Kind?.Text, "the kinds of the columns follow the language");
        Loc.Instance.SetLanguage("hu");
        panel.SkipsPreface = true;
        panel.Columns[0].Kind = panel.Kinds.First(k => k.Value.Kind == ImportKind.Text);
        Check(!Sheet.ValueAt(1, 0).IsNumber && Shown("A2") == "2026.10.02", "a day as it is written");
        Shell.UndoCommand.Execute(null);
        await Told();
        Same($"{home.Name}|1", $"{Sheet.Name}|{Book.Book.Sheets.Count}", "undone in one step: the sheet is gone, however much was set");
        Check(Book.Panel is null && Shown("B1") == "az enyém", "with its panel; the rest is as it was");
        Shell.RedoCommand.Execute(null);
        await Told();
        Same("2", $"{Book.Book.Sheets.Count}", "redone");
        Shell.UndoCommand.Execute(null);

        _picker.Answers.Enqueue(old);
        Book.ImportCommand.Execute(null);
        await Until(() => Book.Panel is ImportPanel && !Shell.IsBusy, "read once more");
        ((ImportPanel)Book.Panel!).CancelCommand.Execute(null);
        await Told();
        Same(1, Book.Book.Sheets.Count, "not wanted after all: the sheet is gone");
        _picker.Answers.Enqueue(old);
        Book.ImportCommand.Execute(null);
        await Until(() => Book.Panel is ImportPanel && !Shell.IsBusy, "and once more");
        Book.Show(home);
        await Told();
        Check(Book.Panel is null && Book.Book.Sheets.Count == 2, "looking at another sheet closes the settings, and the data stay");

        // From the bank straight to the totals.
        var english = Path.Combine(OutDir, "bank.csv");
        await File.WriteAllTextAsync(english, "Date,Details,Category,Amount\n10/02/2026,Salary,Income,\"2,500.00\"\n10/13/2026,Market,Food,-42.10\n11/03/2026,Market,Food,-17.90\n");
        _picker.Answers.Enqueue(english);
        Book.ImportCommand.Execute(null);
        await Until(() => Book.Panel is ImportPanel && !Shell.IsBusy, "a statement from abroad is read");
        Check(Sheet.ValueAt(1, 3).Number == 2500 && Sheet.ValueAt(2, 3).Number == -42.1, "with its commas and points");
        Same("2026.10.13.", Shown("A3").Replace(" ", ""), "and its days");
        await Shot("import-english");
        Go("D2");
        Book.SummaryCommand.Execute(null);
        Same("Food|Income", string.Join('|', ((SummaryPanel)Book.Panel!).Lines.Select(l => l.Name)), "and its totals are one click away");

        // What is no text file.
        var picture = Path.Combine(OutDir, "ures.csv");
        await File.WriteAllBytesAsync(picture, []);
        _picker.Answers.Enqueue(picture);
        Book.ImportCommand.Execute(null);
        await Answer(-1);
        Same(3, Book.Book.Sheets.Count, "an empty file adds nothing");
        _picker.Answers.Enqueue(null);
        Book.ImportCommand.Execute(null);
        await Settle();
        Same(3, Book.Book.Sheets.Count, "nor does changing one's mind");
        Book.ClosePanel();
    }

    /// <summary>The strips of the groups and the panels with large letters and in the other colours.</summary>
    private async Task MoneyLooks()
    {
        await NewBook();
        Fill("A1", Costs);
        Go("B4");
        Book.SubtotalCommand.Execute(null);
        ((SubtotalPanel)Book.Panel!).AddCommand.Execute(null);
        Go("C:C");
        Book.GroupCommand.Execute("cols");
        Go("B4");
        foreach (var (theme, percent) in new[] { (ThemeChoice.Dark, 100), (ThemeChoice.Neon, 100), (ThemeChoice.Light, 250), (ThemeChoice.Dark, 250) })
        {
            host.Settings.Update(s => (s.TextScale, s.Theme) = (percent / 100.0, theme));
            Appearance.ApplyTheme(theme);
            await Settle(300);
            await Shot($"groups-{theme}-{percent}".ToLowerInvariant());
            var button = View.Grid.FoldButton(Sheet.RowOutline.Groups[0]);
            Check(button is null || button.Value.Width >= 16, $"the buttons of the groups are large enough: {button}");
        }
        Book.ClosePanel();
        await Settle(200);
        View.Grid.BringIntoView(2, 1);
        await Settle();
        await Shot("groups-dark-250-open");
        var fold = Sheet.RowOutline.Groups.Select(g => View.Grid.FoldButton(g)).First(b => b is not null);
        ClickAt(fold!.Value);
        await Settle();
        Check(Sheet.RowOutline.Groups.Any(g => g.IsFolded), "with the largest letters a click folds a group up, too");
        await Shot("groups-dark-250-folded");
        host.Settings.Update(s => (s.TextScale, s.Theme) = (1, ThemeChoice.Light));
        Appearance.ApplyTheme(ThemeChoice.Light);
        await Settle(200);
        SavePages(new global::Matrix.Sheets.UI.Printing.SheetPages(Sheet, PageSettings.Of(Sheet), Book.PicturesOf(Sheet), "", DateTime.Now), "groups-print");
    }
}
