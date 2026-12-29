// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Matrix.Common.Settings;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI;
using Matrix.Sheets.UI.Charts;
using Matrix.Sheets.UI.Grid;
using Matrix.Sheets.UI.Panels;
using Matrix.Sheets.UI.Printing;

namespace Matrix.App;

/// <summary>Charts of pivot tables: made, looked at, filtered with their buttons, and always showing what the table shows.</summary>
internal sealed partial class UiTest
{
    private async Task PivotCharts()
    {
        // One of them alone: MATRIX_UI_ONLY=3.
        var only = Environment.GetEnvironmentVariable("MATRIX_UI_ONLY");
        var all = new Func<Task>[] { PivotChartMaking, PivotChartButtons, PivotChartKeys, PivotChartOnItsOwn, PivotChartKept, PivotChartLooks, PivotChartsOfExcel, PivotChartsInTheWay };
        for (var i = 0; i < all.Length; i++)
        {
            if (string.IsNullOrEmpty(only) || only.Contains((char)('1' + i)))
            {
                await all[i]();
            }
        }
    }

    private PivotChoicePanel ChoicePanel => (PivotChoicePanel)Book.Panel!;

    /// <summary>What the only chart of a sheet shows: its series, each with its points.</summary>
    private static string Drawn(PictureInfo info) => string.Join('/', info.Chart!.Data.Series.Select((s, n) => (info.Chart!.Data.Series.Count > 1 ? s.Name + ": " : "") + string.Join('|', Enumerable.Range(0, s.Values.Count).Select(p => $"{info.Chart!.NameOfPoint(n, p)} {s.Values[p]:0.##}"))));

    private PictureInfo OnlyChart => Book.PicturesOf(Sheet).Single(p => p.Chart is not null);

    private Rect LeverPlace(string text)
    {
        var box = View.Grid.LeversOf(OnlyChart).FirstOrDefault(b => b.Text == text);
        Check(box is not null, $"the chart has the button “{text}”");
        return box?.Place ?? default;
    }

    private async Task PivotChartMaking()
    {
        // Together with a new table, in one step.
        await NewBook();
        Fill("A1", Costs);
        Go("B4");
        Book.PivotCommand.Execute(null);
        await Settle();
        PivotPanel.WithChart = true;
        await Shot("pivot-new-with-chart", WholePanel);
        PivotPanel.MakeCommand.Execute(null);
        await Told();
        Same("Autó 15000|Étel 10000|Lakás 15000", Drawn(OnlyChart), "the chart shows the table, without its total");
        Same("Összeg / Összeg", OnlyChart.Chart!.Data.Title, "it is called after what is worked out");
        await Shot("pivot-with-chart");
        Shell.UndoCommand.Execute(null);
        await Told();
        Same(1, Book.Book.Sheets.Count, "table and chart go in one step");
        Shell.RedoCommand.Execute(null);
        await Told();
        Book.Show(Book.Book.Sheets.First(s => !s.Pivots.IsEmpty));
        await Told();
        Same("Autó 15000|Étel 10000|Lakás 15000", Drawn(OnlyChart), "and come back in one");
        Book.Do(() => Book.Editor.DeleteDrawing(Sheet, OnlyChart.Drawing));
        await Told();

        // From the panel of the table.
        Go("A4");
        Book.PivotCommand.Execute(null);
        await Settle();
        PressPanel("Diagram ebből a kimutatásból…");
        await Settle();
        Check(Book.Panel is NewChartPanel { IsOfTable: true, HasSource: true, StillText: null }, "the panel for a new chart knows the table: " + (Book.Panel as NewChartPanel)?.SourceText);
        var make = (NewChartPanel)Book.Panel!;
        Check(make.Forms.Count is > 8 and < 17 && make.Forms.All(f => f.Sample is not null), $"only the kinds that can show it are offered, with its own numbers: {make.Forms.Count}");
        Same("Összeg / Összeg", make.TitleText, "a title is suggested");
        Check(!make.HasTicks && !make.CanSwap && !make.IsSingle, "nothing about cells is asked");
        await Shot("pivot-chart-new");
        Usable("the panel for a new chart of a pivot table");
        make.Form = make.Forms.First(f => f.Form.Key == "Bar");
        await Settle();
        PressPanel("Diagram elkészítése");
        await Told();
        Check(Book.Panel is ChartPanel { IsTied: true, HasLevers: true }, "the panel of the chart opens");
        Same("Autó 15000|Étel 10000|Lakás 15000", Drawn(OnlyChart), "made");
        await Shot("pivot-chart-made");
        await Shot("pivot-chart-panel", WholePanel);
        Usable("the panel of a chart of a pivot table");
        // On its way the keyboard has been in the sheet as well.
        Book.ChoosePicture(OnlyChart);
        await Settle();
        var panel = (ChartPanel)Book.Panel!;
        Check(panel.TieText?.Contains("Kimutatás", StringComparison.Ordinal) == true && panel is { TieProblem: null, IsOfCells: false, CanTurnTable: false }, "it says what it shows: " + panel.TieText);

        // Another kind, another title; the table is arranged anew, and the chart goes along.
        panel.Form = panel.Forms.First(f => f.Form.Key == "Column");
        await Told();
        Same("Autó 15000|Étel 10000|Lakás 15000", Drawn(OnlyChart), "another kind shows the same");
        PressPanel("A kimutatás beállításai…");
        await Told();
        Check(Book.Panel is PivotPanel { IsTable: true, CanArrange: true }, "from the chart to its table");
        Pick(PivotPanel.Across[0].Columns, "Bolt", o => PivotPanel.Across[0].Column = o);
        await Told();
        Check(Drawn(OnlyChart).StartsWith("Benzin: Autó 15000|Étel 0|Lakás 0/", StringComparison.Ordinal) || Drawn(OnlyChart).StartsWith("Benzin: Autó 15000", StringComparison.Ordinal), "shops across are series: " + Drawn(OnlyChart));
        await Shot("pivot-chart-across");
        A1.TryRange("A3:G8", out var full);
        Same(full, Sheet.Pivots.All[0].Full, "the table is wider now");
        Check(OnlyChart.Drawing.From.Col > full.Col2, $"its chart has gone out of the way: {A1.Cell(OnlyChart.Drawing.From.Row, OnlyChart.Drawing.From.Col)}");
        var moved = OnlyChart.Drawing.From.Col;
        Shell.UndoCommand.Execute(null);
        await Told();
        Same(2, OnlyChart.Drawing.From.Col, "one step takes back both");
        Shell.RedoCommand.Execute(null);
        await Told();
        Same(moved, OnlyChart.Drawing.From.Col, "and does both again");
        ClickAt(new Rect(View.Grid.RectOf(OnlyChart)!.Value.TopLeft + new Vector(20, 8), new Size(4, 4)));
        await Settle();
        if (Book.Panel is not ChartPanel)
        {
            Book.EditChartCommand.Execute(null);
            await Settle();
        }
        Check(Book.Panel is ChartPanel { CanTurnTable: true }, "what goes across can be turned");
        PressPanel("Sorok és oszlopok felcserélése");
        await Told();
        Check(Drawn(OnlyChart).StartsWith("Autó: Benzin 15000", StringComparison.Ordinal) && Shown("A5") == "Benzin", "turned, in the table as well: " + Drawn(OnlyChart));
        Shell.UndoCommand.Execute(null);
        await Told();
        Same("Autó", Shown("A5"), "one step back");
        // A pie shows one series: it is said which. (Undoing has led to the table.)
        Book.ChoosePicture(OnlyChart);
        await Settle();
        var again = (ChartPanel)Book.Panel!;
        again.Form = again.Forms.First(f => f.Form.Key == "Pie");
        await Told();
        Check(again.TiePie?.Contains("Benzin", StringComparison.Ordinal) == true, "a pie says which column it shows: " + again.TiePie);
        await Shot("pivot-chart-pie");
        Book.ChoosePicture(null);
        Book.ClosePanel();
        // The menu of the right button.
        Go("A5");
        Check(Ribbon.CellMenu(Book).Items.OfType<MenuItem>().Any(i => i.Header?.ToString() == "Kimutatásdiagram…" && i.Command.CanExecute(null)), "the menu of the table offers a chart");
        Go("K30");
        Check(!Ribbon.CellMenu(Book).Items.OfType<MenuItem>().Any(i => i.Header?.ToString() == "Kimutatásdiagram…"), "beside it the menu does not");
    }

    /// <summary>A table by category and shop, and its chart.</summary>
    private async Task CostsWithChart(bool across = false)
    {
        await CostsByCategory();
        if (across)
        {
            Pick(PivotPanel.Across[0].Columns, "Bolt", o => PivotPanel.Across[0].Column = o);
            await Told();
        }
        Go("A4");
        Book.PivotChartCommand.Execute(null);
        await Settle();
        PressPanel("Diagram elkészítése");
        await Told();
    }

    private async Task PivotChartButtons()
    {
        await CostsWithChart(across: true);
        Same("Kategória|Bolt", string.Join('|', View.Grid.LeversOf(OnlyChart).Select(b => b.Text)), "a button for each of its fields");
        Check(View.Grid.LeversOf(OnlyChart).All(b => b.Place.Height >= 34 && !b.IsFiltered), "they are large");
        Book.ClosePanel();
        ClickAt(LeverPlace("Kategória"));
        await Settle();
        Check(Book.Panel is PivotChoicePanel { HasFields: true, CanGoBack: true }, "a click opens the choices");
        Same("Autó|Étel|Lakás", Ticked(ChoicePanel.Items), "everything is ticked");
        Same("Mind látszik: 3", ChoicePanel.State, "it is counted");
        await Shot("lever-open");
        ChoicePanel.Items.First(i => i.Text == "Étel").IsOn = false;
        await Told();
        Same("Autó|Lakás|Végösszeg", string.Join('|', new[] { "A5", "A6", "A7" }.Select(Shown)), "the table follows");
        Check(!Drawn(OnlyChart).Contains("Étel", StringComparison.Ordinal) && Drawn(OnlyChart).Contains("Lakás", StringComparison.Ordinal), "and the chart: " + Drawn(OnlyChart));
        Same("Látszik: 2 ebből: 3", ChoicePanel.State, "counted again");
        Check(View.Grid.LeversOf(OnlyChart)[0].IsFiltered && !View.Grid.LeversOf(OnlyChart)[1].IsFiltered, "the button shows that something is left out");
        await Shot("lever-filtered");
        Same("Kategória (szűrve)", All<ComboBox>(View.SidePanel).First(b => b.IsVisible).SelectedItem?.ToString(), "the box says which field it is");
        Usable("the panel for what is shown");
        ClickAt(LeverPlace("Kategória"));
        await Settle();
        // The other field, in the same panel.
        ClickAt(LeverPlace("Bolt"));
        await Settle();
        Same("Bolt", ChoicePanel.Field?.Value, "the other button leads to the other field");
        var boxes = All<CheckBox>(View.SidePanel).Where(b => b.IsVisible).ToList();
        ChoicePanel.Items.First(i => i.Text == "Gáz").IsOn = false;
        await Told();
        Check(All<CheckBox>(View.SidePanel).Where(b => b.IsVisible).SequenceEqual(boxes), "the boxes stay the same ones, so the keyboard stays there");
        Same("Benzin: Autó 15000/Víz: Lakás 6000", Drawn(OnlyChart).Replace("|Lakás /", "/").Replace("Autó |", ""), "both at work: only what is left has points");
        PressPanel("Egyik sem");
        await Settle();
        Check(ChoicePanel.Problem?.Contains("Legalább egyet", StringComparison.Ordinal) == true && Shown("A5") == "Autó", "nothing at all is not possible: " + ChoicePanel.Problem);
        await Shot("lever-none", WholePanel);
        ChoicePanel.Items.First(i => i.Text == "Víz").IsOn = true;
        await Told();
        Check(ChoicePanel.Problem is null && Drawn(OnlyChart) == "Lakás 6000", "with the first tick it goes on: " + Drawn(OnlyChart));
        PressPanel("Újra minden látszódjon");
        await Told();
        Same("Mind látszik: 5", ChoicePanel.State, "all of them again");
        Pick(ChoicePanel.Fields, "Kategória (szűrve)", o => ChoicePanel.Field = o);
        await Settle();
        PressPanel("Újra minden látszódjon");
        await Told();
        Check(Drawn(OnlyChart).Contains("Étel", StringComparison.Ordinal) && View.Grid.LeversOf(OnlyChart).All(b => !b.IsFiltered), "nothing is left out any more");
        Shell.UndoCommand.Execute(null);
        await Told();
        Same("Autó|Lakás", Ticked(ChoicePanel.Items), "undone, the panel knows of it");
        Check(!Drawn(OnlyChart).Contains("Étel", StringComparison.Ordinal), "and the chart");
        PressPanel("Vissza a diagramhoz");
        await Settle();
        Check(Book.Panel is ChartPanel { HasButtons: true } back && back.Levers[0].IsFiltered, "back to the chart");
        ((ChartPanel)Book.Panel!).HasButtons = false;
        await Told();
        Same(0, View.Grid.LeversOf(OnlyChart).Count, "the buttons can be taken off the chart");
        Check(((ChartPanel)Book.Panel!).HasLevers, "in the panel they stay");
        await Shot("lever-hidden");
        Shell.UndoCommand.Execute(null);
        await Told();
        Same(2, View.Grid.LeversOf(OnlyChart).Count, "and come back");

        // The list changes: both are old, and are brought up to date together.
        var list = Book.Book.Sheets.First(s => s.Pivots.IsEmpty);
        Book.Do(() => Book.Editor.SetInput(list, 4, 3, "20000"));
        await Told();
        Check(Book.OldPivotText is { Length: > 0 }, "the bar says that the table is old: " + Book.OldPivotText);
        Book.RefreshOldCommand.Execute(null);
        await Told();
        Check(Drawn(OnlyChart).Contains("Autó 20000", StringComparison.Ordinal), "refreshed, the chart shows the new number: " + Drawn(OnlyChart));

        // Filtered in the panel of the table, the button on the chart says so as well.
        Go("A5");
        Book.PivotCommand.Execute(null);
        await Settle();
        Pick(PivotPanel.FilterColumns, "Bolt", o => PivotPanel.FilterColumn = o);
        await Settle();
        PivotPanel.Items.First(i => i.Text == "Piac").IsOn = false;
        await Told();
        Check(View.Grid.LeversOf(OnlyChart).Single(b => b.Text == "Bolt").IsFiltered, "filtered in the panel of the table, the button shows it");
        Same("Bolt (szűrve)", All<ComboBox>(View.SidePanel).Single(b => b.IsVisible && NameOf(b) == "4. Szűrés: mi maradjon ki?").SelectedItem?.ToString(), "the box there still says what is filtered");
    }

    private async Task PivotChartKeys()
    {
        await CostsWithChart(across: true);
        Book.ClosePanel();
        View.Grid.Focus();
        Check(Book.ChosenPicture is not null, "the new chart is chosen");
        View.Grid.Press(Key.Down, ModifierKeys.Alt);
        await Settle();
        Check(Book.Panel is PivotChoicePanel, "Alt+Down on the chart opens the choices");
        // The space bar ticks, as in every list.
        var first = All<CheckBox>(View.SidePanel).First(b => b.IsVisible);
        first.Focus();
        first.IsChecked = false;
        await Told();
        Check(!Drawn(OnlyChart).Contains("Autó", StringComparison.Ordinal), "a tick is seen at once");
        Check(!_window.IsActive || ReferenceEquals(Keyboard.FocusedElement, All<CheckBox>(View.SidePanel).First(b => b.IsVisible)), "the keyboard stays in the list");

        // For those who cannot see: the buttons are read out, and can be pressed.
        var peer = System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(View.Grid);
        var levers = Below(peer).Where(p => p.GetName().Contains("itt választhatsz", StringComparison.Ordinal)).ToList();
        Same("Kategória: 2 látszik ebből: 3. Gomb, itt választhatsz közülük.|Bolt: mind látszik. Gomb, itt választhatsz közülük.", string.Join('|', levers.Select(p => p.GetName())), "the screen reader finds the buttons");
        Book.ClosePanel();
        ((System.Windows.Automation.Provider.IInvokeProvider)levers[1].GetPattern(System.Windows.Automation.Peers.PatternInterface.Invoke)).Invoke();
        await Settle();
        Check(Book.Panel is PivotChoicePanel { Field.Value: "Bolt" }, "and can press them");

        // Many items: they can be searched.
        await NewBook();
        Fill("A1", [["Név", "Összeg"], .. Enumerable.Range(1, 30).Select(i => new object[] { (i % 3 == 0 ? "Kovács " : "Nagy ") + i, i * 100 })]);
        Go("A2");
        Book.PivotCommand.Execute(null);
        await Settle();
        PivotPanel.WithChart = true;
        PivotPanel.MakeCommand.Execute(null);
        await Told();
        Go("A5");
        Book.PivotChooseCommand.Execute(null);
        await Settle();
        Check(ChoicePanel is { CanSearch: true, CanGoBack: false } && ChoicePanel.Items.Count == 30, "with many items there is a search");
        ChoicePanel.Search = "kovacs";
        await Settle();
        Same(10, ChoicePanel.Items.Count, "without accents as well");
        await Shot("lever-search");
        PressPanel("Egyik sem");
        await Told();
        Same("Látszik: 20 ebből: 30", ChoicePanel.State, "none of those found; the others stay");
        ChoicePanel.Search = "xyz";
        await Settle();
        Check(ChoicePanel.NothingFound is not null, "nothing found is said");
        ChoicePanel.Search = "";
        await Settle();
        Same(30, ChoicePanel.Items.Count, "all of them again");
        Same(20, OnlyChart.Chart!.Data.Series[0].Values.Count, "the chart shows the twenty");
    }

    /// <summary>All parts below one, as a screen reader finds them.</summary>
    private static IEnumerable<System.Windows.Automation.Peers.AutomationPeer> Below(System.Windows.Automation.Peers.AutomationPeer peer)
    {
        foreach (var child in peer.GetChildren() ?? [])
        {
            yield return child;
            foreach (var below in Below(child))
            {
                yield return below;
            }
        }
    }

    private async Task PivotChartOnItsOwn()
    {
        await CostsWithChart(across: true);
        // Enlarged.
        Book.ChoosePicture(OnlyChart);
        Book.EnlargeCommand.Execute(null);
        await Settle(300);
        var page = Shell.Page as ChartPage;
        Check(page is not null, "the chart is enlarged");
        var row = All<LeverRow>(page!).Single();
        var buttons = All<Button>(row).Where(b => b.IsVisible).ToList();
        Same("Kategória: mind látszik. Gomb, itt választhatsz közülük.|Bolt: mind látszik. Gomb, itt választhatsz közülük.", string.Join('|', buttons.Select(NameOf)), "with its buttons below it");
        Check(buttons.All(b => b.ActualHeight >= 48), "large ones");
        await Shot("lever-enlarged");
        buttons[1].Command.Execute(null);
        await Settle(300);
        Check(Shell.Page is not ChartPage && Book.Panel is PivotChoicePanel { Field.Value: "Bolt" }, "they lead back to the sheet, where the table is seen, too");
        ChoicePanel.Items.First(i => i.Text == "Piac").IsOn = false;
        await Told();
        Book.ChoosePicture(OnlyChart);
        Book.EnlargeCommand.Execute(null);
        await Settle(300);
        await Shot("lever-enlarged-filtered");
        Check(!Drawn(OnlyChart).Contains("Piac", StringComparison.Ordinal), "enlarged it shows the same");
        Shell.BackCommand.Execute(null);
        await Settle();

        // The table goes, the chart stays with its numbers.
        var before = Drawn(OnlyChart);
        Go("A5");
        Book.PivotDeleteCommand.Execute(null);
        await Told();
        Same(before, Drawn(OnlyChart), "the table deleted, the chart has the numbers it had");
        Check(Shell.Toast?.Contains("diagramja is", StringComparison.Ordinal) == true && View.Grid.LeversOf(OnlyChart).Count == 0, "it is said: " + Shell.Toast);
        await Shot("pivot-chart-left");
        Shell.UndoCommand.Execute(null);
        await Told();
        Same(2, View.Grid.LeversOf(OnlyChart).Count, "undone it follows the table again");
        Go("A5");
        Book.PivotCommand.Execute(null);
        await Settle();
        PressPanel("Legyen sima lista");
        await Told();
        Same(before, Drawn(OnlyChart), "made plain, the chart shows its cells");
        A1.TryRange("B5", out var at);
        Book.Do(() => Book.Editor.SetInput(Sheet, at.Row1, at.Col1, "77"));
        await Told();
        Check(Drawn(OnlyChart).Contains("77", StringComparison.Ordinal), "and follows what is typed there: " + Drawn(OnlyChart));
    }

    /// <summary>Saved, opened again, and on another sheet than the table.</summary>
    private async Task PivotChartKept()
    {
        await CostsWithChart(across: true);
        Book.CopyCommand.Execute(null);
        Book.AddSheetCommand.Execute(null);
        await Told();
        Go("B2");
        Book.PasteCommand.Execute(null);
        await Told();
        Check(OnlyChart.Chart is { Chart: { IsTied: true, Pivot: not null } }, "a copy on another sheet shows the same table");
        ClickAt(LeverPlace("Kategória"));
        await Settle();
        ChoicePanel.Items.First(i => i.Text == "Lakás").IsOn = false;
        await Told();
        Check(!Drawn(OnlyChart).Contains("Lakás", StringComparison.Ordinal), "filtered from there");
        await Shot("lever-elsewhere");
        var there = Drawn(OnlyChart);
        var path = Path.Combine(host.Paths.DataDir, "kimutatasdiagram.xlsx");
        _picker.Answers.Enqueue(path);
        Shell.SaveAsCommand.Execute(null);
        await Until(() => IsFree && File.Exists(path) && !Book.Book.History.IsDirty, "saved");
        await Shell.OpenAsync(path);
        await Settle(300);
        Check(Book.Notice is null, "opened again there is nothing to remark: " + Book.Notice);
        foreach (var s in Book.Book.Sheets.Where(s => Book.PicturesOf(s).Any()).ToList())
        {
            Book.Show(s);
            await Told();
            Same(there, Drawn(OnlyChart), $"the chart on “{s.Name}” shows the same");
            Same(2, View.Grid.LeversOf(OnlyChart).Count, "with its buttons");
        }
        // The sheet with the table is deleted while the choices are open beside a chart on another one; and undone.
        var (home, away) = (Book.Book.Sheets.First(s => !s.Pivots.IsEmpty), Book.Book.Sheets.First(s => s.Pivots.IsEmpty && Book.PicturesOf(s).Any()));
        Book.Show(away);
        await Told();
        ClickAt(LeverPlace("Bolt"));
        await Settle();
        Check(Book.Panel is PivotChoicePanel, "the choices are open");
        Book.Do(() => Book.Editor.DeleteSheet(home));
        await Told();
        Check(Book.Panel is not PivotChoicePanel && Drawn(OnlyChart) == there && View.Grid.LeversOf(OnlyChart).Count == 0, "with the table its panel goes, and the chart keeps its numbers");
        Shell.UndoCommand.Execute(null);
        await Told();
        Book.Show(away);
        await Told();
        Same(2, View.Grid.LeversOf(OnlyChart).Count, "undone, the chart is tied again");
        ClickAt(LeverPlace("Bolt"));
        await Settle();
        Book.Show(home);
        await Told();
        Check(Book.Panel is PivotChoicePanel, "on the sheet of the table the choices stay open");
        Book.Do(() => Book.Editor.DeletePivot(Sheet.Pivots.All.Single()));
        await Told();
        Check(Book.Panel is null, "the table deleted, they close");
        Shell.UndoCommand.Execute(null);
        await Told();
        Book.Show(away);
        await Told();
        // On paper there are no buttons.
        Book.ShowPrintPage();
        await Settle(300);
        await Shot("lever-paper");
        SavePages(((PrintPage)Shell.Page!).ViewModel.Pages, "pivot-chart");
        Shell.BackCommand.Execute(null);
        await Settle();
        // Several sheets at once: it is told that this is for one of them only, and nothing happens.
        Book.Show(Book.Book.Sheets.First(s => !s.Pivots.IsEmpty));
        await Told();
        Book.ClosePanel();
        Book.ChoosePicture(null);
        Go("A5");
        Book.Join([.. Book.Book.Sheets.Where(s => s.IsWorksheet)]);
        await Settle();
        Check(Book.IsTogether, "the sheets are together");
        var steps = Book.Book.History.Position;
        ClickAt(LeverPlace("Kategória"));
        await Settle();
        Check(Book.Panel is null && Book.Book.History.Position == steps, "together with other sheets the buttons do nothing: " + Shell.Toast);
        await Shot("lever-together");
        Book.PivotChartCommand.Execute(null);
        await Settle();
        Check(Book.Panel is null && Book.Book.History.Position == steps, "and no chart is made: " + Shell.Toast);
        Book.ApartCommand.Execute(null);
        await Settle();
    }

    /// <summary>What Excel has made: beside its table, on other sheets, and on a sheet of its own; and a table that is not understood.</summary>
    private async Task PivotChartsOfExcel()
    {
        await NewBook();
        await Shell.OpenAsync(Path.Combine(host.Paths.DataDir, "pivot-charts-excel.xlsx"));
        await Settle(300);
        var tied = 0;
        foreach (var s in Book.Book.Sheets.Where(s => s.State == SheetState.Visible && Book.PicturesOf(s).Any(p => p.Chart?.Chart.IsTied == true)).ToList())
        {
            Book.Show(s);
            await Settle(200);
            var chart = Book.PicturesOf(s).First(p => p.Chart?.Chart.IsTied == true);
            tied++;
            Check(chart.Chart!.Chart.Pivot is { IsUnderstood: true }, $"“{s.Name}”: its table is found");
            await Shot($"excel-{s.Name.ToLowerInvariant().Replace(' ', '-').Replace("'", "", StringComparison.Ordinal)}");
            if (!s.IsWorksheet)
            {
                var buttons = All<Button>(All<LeverRow>(View).Single()).Where(b => b.IsVisible).ToList();
                Check(buttons.Count > 0, $"“{s.Name}”: a sheet that is a chart has the buttons below it: " + string.Join("|", buttons.Select(NameOf)));
                var before = Drawn(chart);
                buttons[0].Command.Execute(null);
                await Settle();
                Check(Book.Panel is PivotChoicePanel, "they open the panel beside it");
                ChoicePanel.Items[0].IsOn = !ChoicePanel.Items[0].IsOn;
                await Told();
                Check(Drawn(Book.CurrentChart!) != before && View.ChartSheet.Chart == Book.CurrentChart!.Chart, "and what is chosen is seen at once");
                await Shot("excel-chart-sheet-filtered");
                Shell.UndoCommand.Execute(null);
                await Told();
            }
        }
        Check(tied > 2, $"charts on {tied} sheets");
        await NewBook();
        await Shell.OpenAsync(Path.Combine(host.Paths.DataDir, "pivot-chart-odd.xlsx"));
        await Settle(300);
        Book.Show(Book.Book.Sheets.First(s => !s.Pivots.IsEmpty));
        await Told();
        Same(0, View.Grid.LeversOf(OnlyChart).Count, "a table that is not understood offers no buttons");
        Book.ChoosePicture(OnlyChart);
        Book.EditChartCommand.Execute(null);
        await Settle();
        Check(Book.Panel is ChartPanel { IsTied: true, TieProblem: not null, HasLevers: false, HasTable: true }, "the panel says that it does not follow: " + (Book.Panel as ChartPanel)?.TieProblem);
        await Shot("excel-odd-panel", WholePanel);
        Go("A5");
        Book.ChoosePicture(null);
        Book.NewChartCommand.Execute(null);
        await Settle();
        Check(Book.Panel is NewChartPanel { IsOfTable: false, HasSource: true, StillText: not null }, "a new chart of it is one of its cells, and that is said: " + (Book.Panel as NewChartPanel)?.StillText);
        await Shot("excel-odd-new", WholePanel);
        PressPanel("Diagram elkészítése");
        await Told();
        Check(Book.PicturesOf(Sheet).Count(p => p.Chart is not null) == 2 && Book.PicturesOf(Sheet).Any(p => p.Chart is { Chart.IsTied: false }), "an ordinary chart is made");
        await Shot("excel-odd-made");
    }

    /// <summary>A table that grows under its chart, wherever the user is; what is recorded of it; a hidden table; other formats; and buttons that look alike but are about another chart.</summary>
    private async Task PivotChartsInTheWay()
    {
        await NewBook();
        Fill("A1", [["Bolt", "Fajta", "Összeg"], .. Enumerable.Range(0, 20).Select(i => new object[] { "Bolt " + (char)('A' + (i / 2)), i % 2 == 0 ? "étel" : "ital", 100 * (i + 1) })]);
        Go("A2");
        Book.PivotCommand.Execute(null);
        await Settle();
        PivotPanel.WithChart = true;
        PivotPanel.MakeCommand.Execute(null);
        await Told();
        Pick(PivotPanel.Across[0].Columns, "Fajta", o => PivotPanel.Across[0].Column = o);
        await Told();
        bool IsClear() => !OnlyChart.Drawing.From.Equals(default) && OnlyChart.Drawing.From.Col > Sheet.Pivots.All[0].Full.Col2;
        Check(IsClear(), "the chart is beside its table");
        Book.ChoosePicture(OnlyChart);
        Book.EditChartCommand.Execute(null);
        await Settle();
        // Recorded while the program moves the chart by itself.
        Book.RecordCommand.Execute(null);
        await Settle();
        if (Book.Panel is not ChartPanel)
        {
            Book.EditChartCommand.Execute(null);
            await Settle();
        }
        var position = Book.Book.History.Position;
        PressPanel("Sorok és oszlopok felcserélése");
        await Told();
        Check(Sheet.Pivots.All[0].Full.Cols > 10 && IsClear(), $"ten shops across, and the chart has made way: {A1.Cell(OnlyChart.Drawing.From.Row, OnlyChart.Drawing.From.Col)}");
        await Shot("in-the-way");
        Book.StopRecordingCommand.Execute(null);
        await Settle();
        var steps = Book.Book.Recordings.Select(r => r.Recording).OfType<Matrix.Sheets.Macros.Recording>().Last().Steps;
        Same("ChangePivotStep", string.Join('|', steps.Select(s => s.GetType().Name)), "only what the user has done is recorded");
        Shell.UndoCommand.Execute(null);
        if (Book.Book.History.Position != position)
        {
            Shell.UndoCommand.Execute(null);
        }
        await Told();
        Check(Sheet.Pivots.All[0].Full.Cols < 6 && IsClear(), "undone in one step");
        Shell.RedoCommand.Execute(null);
        await Told();

        // The user is on another sheet with a copy of the chart; the table grows under the first one meanwhile.
        var home = Sheet;
        View.Grid.ScrollTo(OnlyChart.Drawing.From.Row, OnlyChart.Drawing.From.Col);
        await Settle();
        ClickAt(LeverPlace("Bolt"));
        await Settle();
        PressPanel("Egyik sem");
        await Settle();
        ChoicePanel.Items[0].IsOn = true;
        await Told();
        Same("Bolt A", Shown("B4"), "one shop is left");
        var room = View.Grid.Room;
        Book.PlacePicture(OnlyChart, new Rect(room.At(2, 4), room.RectOf(OnlyChart.Drawing).Size), false);
        await Told();
        Book.ChoosePicture(OnlyChart);
        Book.CopyCommand.Execute(null);
        Book.AddSheetCommand.Execute(null);
        await Told();
        Book.PasteCommand.Execute(null);
        await Told();
        var away = Sheet;
        ClickAt(LeverPlace("Bolt"));
        await Settle();
        PressPanel("Újra minden látszódjon");
        await Told();
        Check(Sheet == away && Drawn(OnlyChart).Contains("Bolt J", StringComparison.Ordinal), "all shops again");
        Book.Show(home);
        await Told();
        Check(IsClear(), "there, too, the chart has made way");
        Shell.UndoCommand.Execute(null);
        await Told();
        Book.Show(home);
        await Told();
        Check(Shown("B4") == "Bolt A" && OnlyChart.Drawing.From.Col == 4, "in the same step");
        Shell.RedoCommand.Execute(null);
        await Told();

        // Another format of the numbers is seen at once.
        Book.Show(home);
        await Told();
        Go("B5:K6");
        Book.FormatCommand.Execute("0.00%");
        await Told();
        Same("0.00%", OnlyChart.Chart!.Data.Series[0].Items.Formats[0], "the chart writes its numbers as the table does");
        Shell.UndoCommand.Execute(null);
        await Told();
        Check(OnlyChart.Chart!.Data.Series[0].Items.Formats[0] != "0.00%", "and as before after one step back");

        // The table on a hidden sheet: the buttons still work, its settings cannot be gone to.
        Book.Show(away);
        await Told();
        Book.Do(() => Book.Editor.SetSheetHidden(home, true));
        await Told();
        ClickAt(LeverPlace("Fajta"));
        await Settle();
        ChoicePanel.Items.First(i => i.Text == "ital").IsOn = false;
        await Told();
        Check(!Drawn(OnlyChart).Contains("ital", StringComparison.Ordinal), "its buttons go on working");
        PressPanel("A kimutatás beállításai…");
        await Told();
        Check(Sheet == away && Book.Panel is PivotChoicePanel && Shell.Toast?.Contains("el van rejtve", StringComparison.Ordinal) == true, "a hidden sheet is not opened: " + Shell.Toast);

        // The same words on the buttons of another chart are not the same buttons.
        var row = new LeverRow();
        var pressed = "";
        LeverItem Item(string which) => new("Bolt", "Bolt: mind látszik", false, new RelayCommand(() => pressed = which));
        row.Show([Item("first")]);
        row.Show([Item("second")]);
        row.Children.OfType<Button>().Single().Command.Execute(null);
        Same("second", pressed, "the buttons under a chart are about that chart");
    }

    private async Task PivotChartLooks()
    {
        await CostsWithChart(across: true);
        foreach (var (theme, percent) in new[] { (ThemeChoice.Dark, 100), (ThemeChoice.Light, 250), (ThemeChoice.Neon, 175) })
        {
            host.Settings.Update(s => (s.TextScale, s.Theme) = (percent / 100.0, theme));
            Appearance.ApplyTheme(theme);
            await Settle(300);
            var name = $"{theme}-{percent}".ToLowerInvariant();
            Book.ChoosePicture(OnlyChart);
            Book.EditChartCommand.Execute(null);
            await Settle();
            await Shot("pivot-chart-" + name, WholePanel);
            Whole(View.SidePanel, $"the panel of a chart of a pivot table, {name}");
            Book.PivotChooseCommand.Execute(null);
            await Settle();
            ChoicePanel.Items[0].IsOn = !ChoicePanel.Items[0].IsOn;
            await Told();
            await Shot("lever-" + name);
            Whole(View.SidePanel, $"the panel for what is shown, {name}");
            Usable($"the panel for what is shown, {name}");
            Book.ChoosePicture(null);
            Go("A5");
            Book.PivotChartCommand.Execute(null);
            await Settle();
            await Shot("pivot-chart-new-" + name, WholePanel);
            Whole(View.SidePanel, $"the panel for a new chart of a pivot table, {name}");
        }
        host.Settings.Update(s => (s.TextScale, s.Theme) = (1, ThemeChoice.Light));
        Appearance.ApplyTheme(ThemeChoice.Light);
        await Settle(300);
        // Little room: one button stands for all, and without any room the picture has it.
        Book.ClosePanel();
        var room = View.Grid.Room;
        foreach (var (w, h, count) in new[] { (260.0, 220.0, 1), (560.0, 340.0, 2), (120.0, 90.0, 0) })
        {
            Book.PlacePicture(OnlyChart, new Rect(room.RectOf(OnlyChart.Drawing).TopLeft, new Size(w, h)), true);
            await Told();
            Same(count, View.Grid.LeversOf(OnlyChart).Count, $"{w} by {h}: as many buttons as there is room for");
            await Shot($"lever-size-{w:0}");
        }
        ClickAt(new Rect(View.Grid.RectOf(OnlyChart)!.Value.TopLeft + new Vector(4, 4), new Size(4, 4)));
        await Settle();
    }
}
