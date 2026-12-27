// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI;
using Matrix.Sheets.UI.Panels;

namespace Matrix.App;

/// <summary>Filters by colour, days and rank, orders of one's own, pasting in many ways, cells dragged with the mouse.</summary>
internal sealed partial class UiTest
{
    private async Task ListWork()
    {
        await FilterWays();
        await SortWays();
        await PasteWays();
        await FillWays();
        await Dragging();
    }

    private string Rows(int last) => string.Join(',', Enumerable.Range(2, last - 1).Where(r => !Sheet.Cells.Props(r - 1).Hidden));

    private FilterItem Item(FilterPanel panel, string name) => panel.Items.First(i => i.Name == name);

    /// <summary>A list with days, colours and numbers.</summary>
    private void Orders()
    {
        Fill("A1", ["Nap", "Tétel", "Összeg", "Állapot"], ["2023.11.05", "Lakbér", "120000", "kész"], ["2024.01.15", "Bolt", "8500", "új"], ["2024.01.20", "Bolt", "12300", "folyamatban"], ["2024.03.02", "Villany", "15400", "új"],
            ["2024.03.15", "Bolt", "6400", "kész"], ["2025.01.08", "Lakbér", "125000", "új"], ["2025.02.11", "Patika", "4200", "folyamatban"]);
        foreach (var (cells, fill) in new[] { ("B3:B4", 0xFFE27A), ("B6", 0xFFE27A), ("B5", 0xA9D99A) })
        {
            Go(cells);
            Book.FillColorCommand.Execute(fill);
        }
        Go("C2");
        Book.TextColorCommand.Execute(0xD92525);
        Go("B2");
    }

    private async Task FilterWays()
    {
        await NewBook();
        Orders();
        Book.ToggleFilterCommand.Execute(null);
        Book.ShowFilter(0, 0);
        await Settle(200);
        var panel = (FilterPanel)Book.Panel!;
        Same("2023|2024|2025", string.Join('|', panel.Items.Select(i => i.Text)), "days are listed by years");
        Check(panel is { HasDays: true, HasNumbers: false } && panel.Colors.Count == 0 && panel.NowText is null, "a column of days offers periods, and nothing it has not");
        panel.Items[1].IsOpen = true;
        Same("2023|2024|január|március|2025", string.Join('|', panel.Items.Select(i => i.Text)), "a year opens into its months");
        panel.Items[2].IsOpen = true;
        await Shot("filter-days");
        Usable("the filter of days");
        Same("15.|20.", string.Join('|', panel.Items.Where(i => i.IsDay).Select(i => i.Text)), "a month opens into its days");
        panel.Items.First(i => i.IsDay).IsOn = false;
        Check(Item(panel, "2024. január").IsOn is null && panel.Items[1].IsOn is null, "of a month and a year only a part is ticked");
        panel.Items[0].IsOn = false;
        panel.ApplyCommand.Execute(null);
        Same("4,5,6,7,8", Rows(8), "the rest is shown");
        Same("2024. január", panel.Items.First(i => i.Text == "január").Name, "the panel stays as it was opened");
        await Shot("filter-days-part");
        panel.Items.First(i => i.Text == "2024").IsOn = true;
        panel.Items.First(i => i.Text == "2025").IsOn = false;
        panel.ApplyCommand.Execute(null);
        Same("3,4,5,6", Rows(8), "pressing a part takes all of it: the year 2024");
        Check(Sheet.Filters.Single().Filter.Descendants().Count(e => e.Name.LocalName == "dateGroupItem") == 1, "a whole year is written as one");
        panel.Search = "2025. január";
        Same("2025. január 8., szerda", string.Join('|', panel.Items.Select(i => i.Text)), "searching finds a day by its month");
        panel.ApplyCommand.Execute(null);
        Same("7", Rows(8), "and only this is shown");
        panel.ClearCommand.Execute(null);
        Same("2,3,4,5,6,7,8", Rows(8), "everything is there again");
        panel.Period = panel.Periods.First(p => p.Value == "Q1");
        panel.ApplyPeriodCommand.Execute(null);
        Same("3,4,5,6,7,8", Rows(8), "the first quarter of any year");
        Same("Most ez látszik: 1. negyedév, bármelyik évben", panel.NowText, "the panel says what is shown");
        await Shot("filter-period");
        panel.ClearCommand.Execute(null);

        Book.ShowFilter(0, 1);
        await Settle(200);
        panel = (FilterPanel)Book.Panel!;
        Same("világos sárga háttér|világos zöld háttér|Nincs háttérszín", string.Join('|', panel.Colors.Select(c => c.Text)), "the colours of a column, the most frequent first");
        await Shot("filter-colours");
        Usable("the filter with colours");
        panel.ColorCommand.Execute(panel.Colors[0]);
        Same("3,4,6", Rows(8), "the yellow ones");
        Same("Most ez látszik: világos sárga háttér", panel.NowText, "it says which colour");
        panel.ColorCommand.Execute(panel.Colors[^1]);
        Same("2,7,8", Rows(8), "those without a colour");
        Book.ShowFilter(0, 2);
        await Settle(200);
        panel = (FilterPanel)Book.Panel!;
        Same("piros betű|Szokásos betűszín", string.Join('|', panel.Colors.Select(c => c.Text)), "colours of letters among what the other column leaves");
        Book.ShowAllCommand.Execute(null);
        await Settle(400);
        Check(panel.HasNumbers && ReferenceEquals(Book.Panel, panel), "numbers can be ranked");
        panel.Count = "3";
        panel.ApplyTopCommand.Execute(null);
        Same("2,5,7", Rows(8), "the three largest");
        Same("Most ez látszik: a legnagyobb 3", panel.NowText, "it says how many");
        panel.Smallest = panel.Ends[1];
        panel.Percent = panel.Units[1];
        panel.Count = "30 %";
        panel.ApplyTopCommand.Execute(null);
        Same("6,8", Rows(8), "the smallest 30 percent of seven are two");
        await Shot("filter-rank");
        panel.Count = "0";
        panel.ApplyTopCommand.Execute(null);
        Same(Loc.F("Filter_WrongCount", 100), Shell.Toast, "none at all cannot be asked for");
        Same("6,8", Rows(8), "and nothing changes");
        panel.AverageCommand.Execute(FilterChoice.AboveAverage);
        Same("2,7", Rows(8), "above the average");
        Fill("C8", ["900000"]);
        Book.RefilterCommand.Execute(null);
        Same("8", Rows(8), "filtering again works the average out anew");
        Book.Book.History.Undo();
        Book.Book.History.Undo();
        Same("2,7", Rows(8), "and can be undone");
        // The panel shows what the column is filtered by when it is opened.
        panel.Operator1 = panel.Operators.First(o => o.Value == "greaterThan");
        panel.Value1 = "10000";
        panel.Operator2 = panel.Operators.First(o => o.Value == "lessThan");
        panel.Value2 = "100000";
        panel.ApplyRulesCommand.Execute(null);
        Same("4,5", Rows(8), "between two numbers");
        panel = new FilterPanel(Book, 0, 2);
        Same("greaterThan 10000 lessThan 100000 False", $"{panel.Operator1?.Value} {panel.Value1} {panel.Operator2?.Value} {panel.Value2} {panel.Either}", "the conditions stand in the panel when it is opened again");
        Book.ShowAllCommand.Execute(null);
        Book.ClosePanel();
    }

    private async Task SortWays()
    {
        await NewBook();
        Orders();
        Go("D3");
        Book.SortPanelCommand.Execute(null);
        await Settle(200);
        var sort = (SortPanel)Book.Panel!;
        var line = sort.Lines[0];
        Same("Szokásos sorrend (A–Z, kicsitől a nagyig)|Saját sorrend…", string.Join('|', line.Ways.Select(w => w.Text)), "a column without colours has the usual order and one's own");
        line.Way = line.Ways[^1];
        Same("folyamatban|kész|új", line.Words.ReplaceLineEndings("|"), "one's own order begins with the words there are");
        line.Words = "új\nfolyamatban\n\nkész\núj";
        await Shot("sort-own");
        Usable("the panel for sorting");
        sort.SortCommand.Execute(null);
        Same("új|új|új|folyamatban|folyamatban|kész|kész", Column("D", 2, 8), "sorted in one's own order");
        Go("D3");
        Book.SortPanelCommand.Execute(null);
        sort = (SortPanel)Book.Panel!;
        Check(sort.Lines[0].Ways.Any(w => w.Text == "új, folyamatban, kész"), "the order is offered the next time: " + string.Join('|', sort.Lines[0].Ways.Select(w => w.Text)));
        sort.Lines[0].Column = sort.Columns.First(c => c.Value == 1);
        sort.Lines[0].Way = sort.Lines[0].Ways.First(w => w.Text == "világos zöld háttér");
        sort.Lines[1].Column = sort.Columns.First(c => c.Value == 1);
        sort.Lines[1].Way = sort.Lines[1].Ways.First(w => w.Text == "világos sárga háttér");
        sort.Lines[1].Descending = true;
        sort.Lines[2].Column = sort.Columns.First(c => c.Value == 2);
        Same("Legyen felül|Legyen alul|Növekvő", $"{sort.Lines[0].UpText}|{sort.Lines[1].DownText}|{sort.Lines[2].UpText}", "colours come on top or at the bottom");
        await Shot("sort-colours");
        sort.SortCommand.Execute(null);
        Same("15400|4200|120000|125000|6400|8500|12300", Column("C", 2, 8), "green on top, yellow at the bottom, the rest by its amounts");
        sort.MoreCommand.Execute(null);
        Same(4, sort.Lines.Count, "one more level");

        // Months in their order; and the choices of the cells.
        await NewBook();
        Fill("A1", ["Hó", "Db"], ["március", "3"], ["január", "1"], ["december", "12"], ["február", "2"]);
        Go("A2");
        Book.SortPanelCommand.Execute(null);
        sort = (SortPanel)Book.Panel!;
        Check(sort.Lines[0].Ways.Count == 3, "the months are recognised: " + string.Join('|', sort.Lines[0].Ways.Select(w => w.Text)));
        sort.Lines[0].Way = sort.Lines[0].Ways[1];
        sort.SortCommand.Execute(null);
        Same("1|2|3|12", Column("B", 2, 5), "January comes first, not December");

        // The columns.
        await NewBook();
        Fill("A1", ["", "nyár", "tél", "ősz"], ["fagylalt", "9", "1", "3"], ["tea", "1", "9", "5"]);
        Go("C3");
        Book.SortPanelCommand.Execute(null);
        sort = (SortPanel)Book.Panel!;
        sort.Across = true;
        sort.Header = true;
        await Settle();
        Same("tea (3)", sort.Lines[0].Column?.Text, "rows are chosen by their labels");
        await Shot("sort-across");
        Usable("the panel for sorting columns");
        sort.Lines[0].Descending = true;
        sort.SortCommand.Execute(null);
        Same("tél|ősz|nyár tea|9|5|1", $"{Shown("B1")}|{Shown("C1")}|{Shown("D1")} {Shown("A3")}|{Shown("B3")}|{Shown("C3")}|{Shown("D3")}", "the columns stand in the order of a row, their label stays");
        Book.ClosePanel();
    }

    private async Task PasteWays()
    {
        await NewBook();
        Fill("A1", ["100", "200"], ["", "50"]);
        Fill("D1", ["1", "2"], ["3", "4"]);
        Go("A1:B2");
        Book.CopyCommand.Execute(null);
        Go("D1");
        Book.PastePanelCommand.Execute(null);
        await Settle(200);
        var paste = (PastePanel)Book.Panel!;
        Same("Másolva: A1:B2|Ide kerül: D1", $"{paste.From}|{paste.To}", "the panel says what goes where");
        await Shot("paste");
        Usable("the panel for pasting");
        paste.What = paste.Whats.First(w => w.Value == PasteWhat.Values);
        paste.Sum = paste.Sums.First(s => s.Value == PasteSum.Add);
        paste.PasteCommand.Execute(null);
        Same("101|202|3|54", $"{Shown("D1")}|{Shown("E1")}|{Shown("D2")}|{Shown("E2")}", "the numbers are added to those that were there");
        Check(Book.CopiedArea is not null && ReferenceEquals(Book.Panel, paste), "the copy can be pasted again");
        paste.Sum = paste.Sums[0];
        paste.SkipBlanks = true;
        paste.PasteCommand.Execute(null);
        Same("100|200|3|50", $"{Shown("D1")}|{Shown("E1")}|{Shown("D2")}|{Shown("E2")}", "an empty cell of the copy leaves alone what is there");
        Go("D5");
        paste.LinkCommand.Execute(null);
        Fill("A1", ["7"]);
        Same("7", Shown("D5"), "a link follows its cell");
        Same("Másolva: A1:B2", paste.From, "after typing the frame has gone, but what was copied is still known");
        paste.What = paste.Whats.First(w => w.Value == PasteWhat.Formats);
        Check(!paste.HasSum && paste.HasBlanks, "where only looks are pasted, nothing can be added");

        // From the menu of the button.
        Go("B1:B2");
        Book.CopyCommand.Execute(null);
        Go("D1:D2");
        Book.PasteWithCommand.Execute(new PasteHow(PasteWhat.Values) { Sum = PasteSum.Multiply });
        Same("20000|150", $"{Shown("D1").Replace(((char)160).ToString(), "", StringComparison.Ordinal)}|{Shown("D2")}", "multiplied from the menu");
        Go("B1");
        Book.CutCommand.Execute(null);
        Go("G1");
        Book.PasteValuesCommand.Execute(null);
        Same("|200", $"{Shown("G1")}|{Shown("B1")}", "cut cells cannot be pasted in parts");
        Check(Shell.Toast == Loc.Get("refused.cutSpecial"), "and the reason is said: " + Shell.Toast);
        Shell.Host.Clipboard.Set("5\t6");
        Book.PasteWithCommand.Execute(new PasteHow(PasteWhat.Values) { Sum = PasteSum.Add });
        Same(Loc.Get("Paste_OnlyCells"), Shell.Toast, "what comes from another program cannot be added");
        Book.ClosePanel();
    }

    private async Task FillWays()
    {
        await NewBook();
        Fill("A1", ["2024.01.31", "2024.01.05", "2024.02.29"]);
        Go("A1:A4");
        Book.GoOnCommand.Execute("months");
        Go("B1:B4");
        Book.GoOnCommand.Execute("weekdays");
        Go("C1:C4");
        Book.GoOnCommand.Execute("years");
        Same("2024. 03. 31.|2024. 01. 09.|2026. 02. 28.", $"{Shown("A3")}|{Shown("B3")}|{Shown("C3")}", "days go on by months, working days and years");
    }

    private async Task Dragging()
    {
        await NewBook();
        Fill("B2", ["1", "2"], ["=B2*2", "=C2*2"]);
        Fill("F3", ["tele"]);
        var grid = View.Grid;
        Go("B2:C3");
        await Settle();
        var at = grid.RectOf(1, 1)!.Value;
        Point Of(int row, int col) => grid.RectOf(row, col) is { } r ? new Point(r.Left + 9, r.Top) : default;

        // The upper line of the selection, two columns to the right and three rows down.
        grid.Press(new Point(at.Left + 9, at.Top), false, 1, ModifierKeys.None);
        var to = Of(4, 3);
        grid.Move(new Point(to.X, to.Y + 3));
        await Shot("drag");
        grid.Release(new Point(to.X, to.Y + 3));
        await Settle();
        Same("1|2|4 D5:E6", $"{Shown("D5")}|{Shown("E5")}|{Shown("E6")} {A1.Range(Book.Place.Area)}", "cells dragged by their frame have moved, and are selected");
        Same("", Shown("B2") + Shown("C3"), "nothing is left behind");
        Check(Shell.Toast?.Contains("B2:C3 → D5:E6", StringComparison.Ordinal) == true, "it is said where they went: " + Shell.Toast);
        Book.Book.History.Undo();
        Same("1|4", $"{Shown("B2")}|{Shown("C3")}", "undone in one step");

        // With Ctrl a copy.
        Go("B2:C3");
        await Settle();
        grid.Press(new Point(at.Left + 9, at.Top), false, 1, ModifierKeys.None);
        to = Of(6, 1);
        grid.Move(new Point(to.X, to.Y + 3));
        grid.Release(new Point(to.X, to.Y + 3), ctrl: true);
        await Settle();
        Same("1|4|1|4", $"{Shown("B2")}|{Shown("C3")}|{Shown("B7")}|{Shown("C8")}", "with Ctrl they are copied");

        // Onto something: a question.
        Go("B2:C3");
        await Settle();
        grid.Press(new Point(at.Left + 9, at.Top), false, 1, ModifierKeys.None);
        to = Of(1, 4);
        grid.Move(new Point(to.X, to.Y + 3));
        grid.Release(new Point(to.X, to.Y + 3));
        await Settle();
        await Answer(-1);
        Same("1|tele", $"{Shown("B2")}|{Shown("F3")}", "what would be overwritten is asked about first");
        grid.Press(new Point(at.Left + 9, at.Top), false, 1, ModifierKeys.None);
        grid.Move(new Point(to.X, to.Y + 3));
        grid.Release(new Point(to.X, to.Y + 3));
        await Settle(600);
        await Answer(0);
        Same("1|4", $"{Shown("E2")}|{Shown("F3")}", "with a yes it is done");
        Book.Book.History.Undo();

        // Escape, and a mere click.
        Go("B2:C3");
        await Settle();
        grid.Press(new Point(at.Left + 9, at.Top), false, 1, ModifierKeys.None);
        grid.Move(new Point(to.X, to.Y + 3));
        grid.Press(Key.Escape, ModifierKeys.None);
        grid.Release(new Point(to.X, to.Y + 3));
        await Settle();
        Same("1|B2:C3", $"{Shown("B2")}|{A1.Range(Book.Place.Area)}", "Escape leaves everything where it is");
        grid.Press(new Point(at.Left + 9, at.Top + 1), false, 1, ModifierKeys.None);
        grid.Release(new Point(at.Left + 9, at.Top + 1));
        Same("B2", A1.Range(Book.Place.Area), "a click on the frame is a click on the cell");

        // An empty selection cannot be taken anywhere: a press beside its frame begins a new one.
        Go("J10");
        await Settle();
        var empty = grid.RectOf(9, 9)!.Value;
        grid.Press(new Point(empty.Left + 9, empty.Top + 1), false, 1, ModifierKeys.None);
        to = Of(12, 10);
        grid.Move(new Point(to.X, to.Y + 3));
        grid.Release(new Point(to.X, to.Y + 3));
        Same("J10:K13", A1.Range(Book.Place.Area), "empty cells are not dragged, but selected");

        // Whole columns only go sideways.
        Go("B:B");
        await Settle();
        at = grid.RectOf(3, 1)!.Value;
        grid.Press(new Point(at.Left, at.Top + 8), false, 1, ModifierKeys.None);
        to = Of(8, 7);
        grid.Move(new Point(to.X, to.Y + 3));
        grid.Release(new Point(to.X, to.Y + 3));
        await Settle();
        Same("1|H:H", $"{Shown("H2")}|{A1.Range(Book.Place.Area)}", "a whole column has moved: " + (Shell.Dialog?.Title ?? ""));
        await Shot("dragged");
    }
}
