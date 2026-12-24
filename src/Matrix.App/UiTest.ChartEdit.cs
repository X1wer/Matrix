// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Matrix.Common.Settings;
using Matrix.Sheets.Charts;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI;
using Matrix.Sheets.UI.Charts;
using Matrix.Sheets.UI.Panels;

namespace Matrix.App;

/// <summary>Making charts in three steps, changing them, saving them as pictures; and the small charts in cells.</summary>
internal sealed partial class UiTest
{
    /// <summary>All of the panel, also what one has to scroll to.</summary>
    private FrameworkElement WholePanel => (FrameworkElement)VisualTreeHelper.GetChild(VisualTreeHelper.GetChild(View.PanelHost, 0), 0);

    private void Months() => Fill("A1", ["Hónap", "Bevétel", "Kiadás", "Megtakarítás"], ["január", "120", "80", "40"], ["február", "95", "105", "-10"], ["március", "140", "90", "50"], ["április", "160", "120", "40"], ["május", "130", "110", "20"], ["június", "180", "115", "65"]);

    private static void PressButton(Button b) => ((IInvokeProvider)new ButtonAutomationPeer(b)).Invoke();

    private string Kind => ChartForm.Of(Book.CurrentChart!.Chart!.Chart)?.Key ?? "mixed";

    private string TitleOfChart => Book.CurrentChart!.Chart!.Data.Title;

    private async Task ChartMaking()
    {
        await NewBook();
        var grid = View.Grid;

        // An empty sheet: the reason is told, and nothing can be made.
        Go("A1");
        grid.Press(Key.F1, ModifierKeys.Alt);
        await Settle();
        var make = (NewChartPanel)Book.Panel!;
        Check(make.Problem == Loc.Get("refused.chartEmpty") && !make.HasSource && !make.MakeCommand.CanExecute(null), "without numbers there is no chart: " + make.Problem);
        await Shot("new-empty");
        Book.ClosePanel();

        // 1. The cells: one click into the list is enough.
        Months();
        Go("B3");
        View.Ribbon.Show(1, remember: false);
        await Settle();
        PressButton(All<Button>(View.Ribbon).Single(b => b.Command == Book.ChartCommand));
        await Settle(200);
        make = (NewChartPanel)Book.Panel!;
        Same("A1:D7", make.SourceText, "the whole list is found");
        Same("Bevétel, Kiadás, Megtakarítás", string.Join(", ", make.Lines.Where(l => l.IsOn)), "with its columns");
        Check(make.Forms.All(f => f.Sample is { } s && !s.Chart.HasMore), "every kind has a small picture");
        await Shot("new-chart");
        await Shot("new-chart-whole", WholePanel);
        make.Lines[2].IsOn = false;
        Same("A1:C7", make.SourceText, "a column can be left out");
        make.Lines[1].IsOn = false;
        Check(!make.Lines[0].IsFree && make.Lines[1].IsFree, "but not the last one");
        Same("Bevétel", make.TitleText, "a single column gives the title");
        make.Lines[1].IsOn = true;
        Same("", make.TitleText, "several do not");
        make.SwapCommand.Execute(null);
        Same("január, február, március, április, május, június", string.Join(", ", make.Lines), "rows and columns swapped");
        make.SwapCommand.Execute(null);
        Same("Bevétel, Kiadás, Megtakarítás", string.Join(", ", make.Lines.Where(l => l.IsOn)), "and back");
        Go("A1:C7");
        await Settle();
        Same("A1:C7|2", $"{make.SourceText}|{make.Lines.Count}", "the panel follows the selection");

        // 2. The kind, with the keyboard in the gallery; a pie shows one column.
        make.Form = make.Forms.First(f => f.Form.Key == "Pie");
        Check(make.IsSingle && !make.HasTicks && make.Single!.Text == "Bevétel" && make.TitleText == "Bevétel", "a pie takes one column");
        await Shot("new-pie", WholePanel);
        make.Single = make.Lines[1];
        Same("Kiadás", make.TitleText, "another one can be chosen");
        make.Form = make.Forms.First(f => f.Form.Key == "Column");
        make.Lines[0].IsOn = true;

        // 3. The title; Enter makes the chart.
        var field = All<TextBox>(View.PanelHost).Single(t => t.IsVisible);
        field.Text = "Családi pénzügyek";
        Same("Családi pénzügyek", make.TitleText, "a title of one's own");
        make.DefaultCommand!.Execute(null);
        await Settle(200);
        var made = Book.ChosenPicture;
        Check(made is { Chart: not null } && Book.Panel is ChartPanel, "the chart is made and chosen, its panel is open");
        Same("Column|Családi pénzügyek|2", $"{Kind}|{TitleOfChart}|{made!.Chart!.Data.Series.Count}", "as it was put together");
        Check(made.Drawing.From is { Col: 4, Row: 0 }, $"beside the list: {made.Drawing.From}");
        await Shot("chart-made");
        await Shot("chart-panel-whole", WholePanel);
        Tidy(grid.PictureOf(made)!, "the new chart");
        Shell.UndoCommand.Execute(null);
        await Settle();
        Check(Book.PicturesOf(Sheet).Count == 0 && Book.Panel is ChartPanel { IsLost: true }, "undone, the panel says what to do");
        await Shot("chart-gone");
        Shell.RedoCommand.Execute(null);
        await Settle();
        Same(1, Book.PicturesOf(Sheet).Count, "and back again");

        // Making another one: it finds a place of its own.
        Go("B2");
        Book.ChartCommand.Execute(null);
        make = (NewChartPanel)Book.Panel!;
        make.MakeCommand.Execute(null);
        await Settle(200);
        var places = Book.PicturesOf(Sheet).Select(p => grid.Room.RectOf(p.Drawing)).ToList();
        Check(places.Count == 2 && !places[0].IntersectsWith(places[1]), "the second chart does not cover the first: " + string.Join(" / ", places));
        Check(grid.RectOf(Book.ChosenPicture!) is { } seen && seen.Bottom <= grid.ActualHeight + 1, "and it can be seen");
        await Shot("two-charts");

        await EveryKind();
    }

    /// <summary>Each kind is made, saved and opened again: the pictures are the same, point by point.</summary>
    private async Task EveryKind()
    {
        await NewBook();
        Months();
        var pictures = new Dictionary<string, byte[]>();
        foreach (var form in ChartForm.Offered)
        {
            Go("A1");
            Book.NewChartCommand.Execute(null);
            var make = (NewChartPanel)Book.Panel!;
            make.Form = make.Forms.First(f => f.Form == form);
            make.TitleText = form.Key;
            make.MakeCommand.Execute(null);
            await Settle(60);
            var made = Book.ChosenPicture!;
            Same(form.Key, Kind, "made");
            Tidy(View.Grid.PictureOf(made)!, form.Key);
            pictures[form.Key] = ChartImage.Png(made.Chart!, new Size(560, 340));
        }
        Book.ClosePanel();
        Book.ChoosePicture(null);
        var path = Path.Combine(OutDir, "minden fajta.xlsx");
        _picker.Answers.Enqueue(path);
        Shell.SaveAsCommand.Execute(null);
        await Until(() => File.Exists(path) && IsFree && !Book.Book.History.IsDirty, "saved");
        await NewBook();
        await Shell.OpenAsync(path);
        await Settle(300);
        Check(Book.Notice is null, "nothing to be told about the file: " + Book.Notice);
        foreach (var p in Book.PicturesOf(Sheet))
        {
            var now = ChartImage.Png(p.Chart!, new Size(560, 340));
            var (dots, most) = pictures.Remove(p.Chart!.Data.Title, out var before) ? Between(before, now) : (-1, -1);
            Check(dots == 0, $"{p.Chart.Data.Title}: the same picture after opening; {dots} dots are different, by {most} of 255 at most");
            if (dots != 0 && before is not null)
            {
                File.WriteAllBytes(Path.Combine(OutDir, $"kind-{p.Chart.Data.Title}-before.png"), before);
                File.WriteAllBytes(Path.Combine(OutDir, $"kind-{p.Chart.Data.Title}-after.png"), now);
            }
        }
        Same(0, pictures.Count, "all of them are there");
    }

    /// <summary>How far two pictures are from each other: how many of their dots, and by how much at most.</summary>
    private static (int Dots, int Most) Between(byte[] a, byte[] b)
    {
        static byte[] Pixels(byte[] png)
        {
            var picture = new FormatConvertedBitmap(BitmapFrame.Create(new MemoryStream(png), BitmapCreateOptions.None, BitmapCacheOption.OnLoad), PixelFormats.Gray8, null, 0);
            var all = new byte[picture.PixelWidth * picture.PixelHeight];
            picture.CopyPixels(all, picture.PixelWidth, 0);
            return all;
        }
        var apart = Pixels(a).Zip(Pixels(b), (x, y) => Math.Abs(x - y)).Where(d => d > 0).ToList();
        return (apart.Count, apart.DefaultIfEmpty().Max());
    }

    private async Task ChartChanging()
    {
        await NewBook();
        Months();
        Go("A1:C7");
        Book.NewChartCommand.Execute(null);
        ((NewChartPanel)Book.Panel!).MakeCommand.Execute(null);
        await Settle(200);
        var panel = (ChartPanel)Book.Panel!;
        var history = Book.Book.History;
        Chart Chart() => Book.CurrentChart!.Chart!.Chart;

        // Trying one kind after the other is one step.
        var start = history.Position;
        foreach (var key in new[] { "Bar", "Pie", "Line" })
        {
            panel.Form = panel.Forms.First(f => f.Form.Key == key);
            await Settle(60);
            Same(key, Kind, "changed at once");
        }
        Same(2, Chart().Axes.Count, "what the pie had no use for is still there");
        await Shot("change-line");
        Shell.UndoCommand.Execute(null);
        await Settle();
        Same($"Column|{start}|Column", $"{Kind}|{history.Position}|{panel.Form?.Form.Key}", "one step back is the chart as it was");
        Shell.RedoCommand.Execute(null);
        await Settle();
        Same("Line", Kind, "and forth again");
        Shell.UndoCommand.Execute(null);

        // The title is in the chart while it is typed, and is one step as well.
        start = history.Position;
        panel.TitleText = "Bevétel ";
        await Settle(800);
        Same("Bevétel", TitleOfChart.Trim(), "the title is seen while typing");
        Same("Bevétel ", panel.TitleText, "a space typed last stays in the field");
        panel.TitleText = "Bevétel és kiadás";
        await Settle(800);
        Same("Bevétel és kiadás", TitleOfChart, "typed on");
        Shell.UndoCommand.Execute(null);
        await Settle();
        Same($"|{start}|", $"{TitleOfChart}|{history.Position}|{panel.TitleText}", "one step back");
        panel.TitleText = "Családi pénzügyek";
        panel.DefaultCommand!.Execute(null);
        Same("Családi pénzügyek", TitleOfChart, "Enter is enough, too");

        // Legend, numbers, colours.
        panel.Legend = panel.Legends.First(l => l.Value == "Right");
        Same("Right", Chart().Legend?.Side.ToString(), "the legend at the right");
        panel.Legend = panel.Legends[0];
        Check(Chart().Legend is null, "no legend");
        panel.Legend = panel.Legends.First(l => l.Value == "Bottom");
        panel.Values = true;
        await Settle();
        Check(panel.Values && View.Grid.PictureOf(Book.CurrentChart!)!.Shapes.OfType<TextShape>().Any(t => t.Text == "160"), "the numbers are beside the columns");
        Same("Bevétel, Kiadás", string.Join(", ", panel.Paints), "the series to colour");
        panel.PaintOf = panel.Paints[1];
        var green = new Rgb(0x2E8B57);
        panel.PaintCommand.Execute(green.Value);
        await Settle();
        Same($"{green}|Kiadás", $"{Chart().ColorOf(Chart().Groups[0], Chart().Groups[0].Series[1])}|{panel.PaintOf}", "the second one is green, and still chosen");
        Check(panel.PaintOf!.Now is SolidColorBrush { Color: var shown } && shown == Color.FromRgb(0x2E, 0x8B, 0x57), "the list shows the colour");
        Check(Dots(Color.FromRgb(0x2E, 0x8B, 0x57)) > 1000, "and so does the sheet");
        await Shot("change-colour");
        panel.PaintCommand.Execute(-1);
        Check(Chart().ColorOf(Chart().Groups[0], Chart().Groups[0].Series[1]) != green, "back to the colour of the program");

        // Axes: words and limits; what is wrong is told and stays in the field.
        panel.MoreCommand.Execute(null);
        await Settle();
        Same("Vízszintes tengely False, Függőleges tengely True", string.Join(", ", panel.Axes.Select(a => $"{a.Heading} {a.HasLimits}")), "the axes");
        panel.Axes[1].TitleText = "Ezer forint";
        panel.Axes[1].Min = "50";
        panel.Axes[1].Max = "2oo";
        panel.Commit();
        Check(panel.Problem == Loc.F("refused.chartNumber", "2oo") && panel.Axes[1].Max == "2oo" && Chart().Axes[1].Min is null, "not a number: " + panel.Problem);
        await Shot("change-axis-wrong", WholePanel);
        panel.Axes[1].Max = "20";
        panel.Commit();
        Same(Loc.Get("refused.chartLimits"), panel.Problem, "the wrong way round");
        panel.Axes[1].Max = "200";
        panel.Commit();
        await Settle();
        Same("|50|200|Ezer forint", $"{panel.Problem}|{Chart().Axes[1].Min}|{Chart().Axes[1].Max}|{panel.Axes[1].TitleText}", "as typed");
        await Shot("change-axis");
        Tidy(View.Grid.PictureOf(Book.CurrentChart!)!, "with titles and limits");
        panel.Axes[1].Min = "";
        panel.FieldLeft();
        Check(Chart().Axes[1].Min is null && Chart().Axes[1].Max == 200, "emptied, the program chooses again");
        // The new kind has the numbers along the other axis.
        panel.Form = panel.Forms.First(f => f.Form.Key == "Bar");
        await Settle();
        Same("Függőleges tengely False, Vízszintes tengely True", string.Join(", ", panel.Axes.Select(a => $"{a.Heading} {a.HasLimits}")), "lying bars have them the other way round");
        Shell.UndoCommand.Execute(null);
        await Settle();

        // Other cells: ticks, the other direction, selecting.
        Same("Bevétel True, Kiadás True, Megtakarítás False", string.Join(", ", panel.Lines.Select(l => $"{l} {l.IsOn}")), "the columns that could be drawn");
        panel.Lines[2].IsOn = true;
        await Settle();
        Same("3|A1:D7", $"{Book.CurrentChart!.Chart!.Data.Series.Count}|{panel.SourceText}", "a third column");
        panel.Lines[0].IsOn = false;
        await Settle();
        Same("Kiadás, Megtakarítás", string.Join(", ", Book.CurrentChart!.Chart!.Data.Series.Select(s => s.Name)), "without the first one");
        panel.SwapCommand.Execute(null);
        await Settle();
        Same("6|január", $"{Book.CurrentChart!.Chart!.Data.Series.Count}|{Book.CurrentChart!.Chart!.Data.Series[0].Name}", "the months are the series now");
        Shell.UndoCommand.Execute(null);
        Shell.UndoCommand.Execute(null);
        await Settle();
        panel.PickCommand.Execute(null);
        await Settle();
        Same("A1:D7|A1:D7", $"{A1.Range(Book.Place.Area)}|{panel.SourceText}", "the cells it has are selected");
        await Shot("change-picking");
        Go("F1");
        Check(panel.SourceText == Loc.Get("refused.chartEmpty") && panel.IsPicking, "nothing there: " + panel.SourceText);
        panel.PickCommand.Execute(null);
        Check(panel.IsPicking, "so it waits for others");
        var was = history.Position;
        Go("A1:B7");
        Same("A1:B7", panel.SourceText, "other cells");
        panel.CancelPickCommand.Execute(null);
        await Settle();
        Same($"{was}|A1:D7|True", $"{history.Position}|{panel.SourceText}|{Book.ChosenPicture is not null}", "cancelled: nothing has changed");
        panel.PickCommand.Execute(null);
        Go("A1:B5");
        panel.PickCommand.Execute(null);
        await Settle();
        Same("A1:B5|1|4", $"{panel.SourceText}|{Book.CurrentChart!.Chart!.Data.Series.Count}|{Book.CurrentChart!.Chart!.Data.Series[0].Values.Count}", "the chart shows the other cells");
        Shell.UndoCommand.Execute(null);
        await Settle();

        // Its data move: the panel and the chart follow.
        Book.Editor.SetInput(Sheet, 1, 1, "500");
        await Settle(500);
        Same(500.0, Book.CurrentChart!.Chart!.Data.Series[0].Values[0], "the chart follows its cells");
        Shell.UndoCommand.Execute(null);
        await Settle();
        Check(Book.ChosenPicture is null && Book.Place.Active == new CellPos(1, 1) && panel.IsLost, "undoing something about a cell goes to the cell");
        Book.ChoosePicture(Book.PicturesOf(Sheet)[0]);
        Check(panel.IsEditing, "the chart clicked again is in the panel again");

        await ChartAsPicture();

        // Keys: F2 is the panel, Delete removes the chart.
        Book.ClosePanel();
        View.Grid.Press(Key.F2, ModifierKeys.None);
        Check(Book.Panel is ChartPanel { IsEditing: true }, "F2 opens the panel of the chosen chart");
        var menu = Ribbon.PictureMenu(Book).Items.OfType<MenuItem>().Select(i => i.Command).ToList();
        Check(menu[0] == Book.EditChartCommand && menu.Contains(Book.SaveChartCommand) && menu.Contains(Book.CopyPictureCommand), "the menu begins with changing it");
        View.Grid.Press(Key.Delete, ModifierKeys.None);
        await Settle();
        Check(Book.PicturesOf(Sheet).Count == 0 && Book.Panel is ChartPanel { IsLost: true, CanMake: true }, "deleted");
        Shell.UndoCommand.Execute(null);
        await Settle();
        Same(1, Book.PicturesOf(Sheet).Count, "and back");
        Book.ClosePanel();
    }

    private async Task ChartAsPicture()
    {
        var chart = Book.CurrentChart!;
        var path = Path.Combine(OutDir, "kep");
        _picker.Answers.Enqueue(null);
        Book.SaveChartCommand.Execute(null);
        Check(Directory.GetFiles(OutDir, "kep*").Length == 0, "nothing is saved when one changes one's mind");
        _picker.Answers.Enqueue(path);
        Book.SaveChartCommand.Execute(null);
        await Settle();
        var bitmap = BitmapFrame.Create(new MemoryStream(File.ReadAllBytes(path + ".png")));
        Same("1920x1166", $"{bitmap.PixelWidth}x{bitmap.PixelHeight}", "a large picture, with the right ending");
        var corner = new byte[4];
        new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0).CopyPixels(new Int32Rect(bitmap.PixelWidth - 12, bitmap.PixelHeight - 12, 1, 1), corner, 4, 0);
        Same("255 255 255 255", string.Join(" ", corner), "on white");
        // The dark look of the program is not in it.
        var light = ChartImage.Png(chart.Chart!, new Size(560, 340));
        Appearance.ApplyTheme(ThemeChoice.Dark);
        Check(light.AsSpan().SequenceEqual(ChartImage.Png(Book.CurrentChart!.Chart!, new Size(560, 340))), "the same picture with a dark program");
        Appearance.ApplyTheme(ThemeChoice.Light);
        _picker.Answers.Enqueue(Path.Combine(OutDir, "nincs ilyen mappa", "kep.png"));
        Book.SaveChartCommand.Execute(null);
        await Settle();
        Check(Shell.Toast?.Contains("kep.png", StringComparison.Ordinal) == true && host.UnexpectedErrors == 0, "a folder that cannot be written to is told: " + Shell.Toast);

        // What is being typed belongs to it already.
        var had = Book.CurrentChart!.Chart!.Data.Title;
        Book.EditChartCommand.Execute(null);
        await Settle();
        ((ChartPanel)Book.Panel!).TitleText = "Gépelés közben";
        _picker.Answers.Enqueue(null);
        Book.SaveChartCommand.Execute(null);
        Same("Gépelés közben.png", _picker.Offered, "a title typed just now is that of the picture");
        await Settle();
        Shell.UndoCommand.Execute(null);
        await Settle();
        Same(had, Book.CurrentChart!.Chart!.Data.Title, "and is taken back in one step");
        Book.ClosePanel();
        await Settle();

        // Copied, it can be pasted as a picture.
        View.Grid.Press(Key.C, ModifierKeys.Control);
        await Settle();
        Same(Loc.Get("Chart_Copied"), Shell.Toast, "copied");
        View.Grid.Press(Key.X, ModifierKeys.Control);
        await Settle();
        Same($"{Loc.Get("Chart_NoCut")}|1", $"{Shell.Toast}|{Book.PicturesOf(Sheet).Count}", "but not cut: only its picture would be left");
        Go("A12");
        Book.PasteCommand.Execute(null);
        await Settle();
        Same("2|False", $"{Book.PicturesOf(Sheet).Count}|{Book.ChosenPicture?.Chart is not null}", "pasted as a picture");
        Shell.UndoCommand.Execute(null);
        await Settle();
        Book.ChoosePicture(Book.PicturesOf(Sheet)[0]);
        await Settle();
    }

    /// <summary>Charts from another program: every one of them can be opened in the panel and changed; and a chart that is a sheet.</summary>
    private async Task ForeignCharts()
    {
        await OpenCharts("idegen.xlsx");
        Book.Show(Book.Book.FindSheet("Diagramok")!);
        await Settle();
        foreach (var name in Book.PicturesOf(Sheet).Where(p => p.Chart is not null).Select(p => p.Name).ToList())
        {
            await RevealChart(ChartCalled(name));
            Book.ChoosePicture(ChartCalled(name));
            Book.EditChartCommand.Execute(null);
            await Settle(100);
            var panel = (ChartPanel)Book.Panel!;
            var (kind, count, source) = (Kind, Book.CurrentChart!.Chart!.Data.Series.Count, panel.SourceText);
            Check(panel.Forms.All(f => f.Sample is not null) && panel.Paints.Count > 0 && source.Length > 0, $"{name}: {kind}, {source}, {panel.Paints.Count} colours, {panel.Axes.Count} axes");
            if (name is "Vegyes" or "Kör" or "Oszlop" or "Pontok")
            {
                await Shot("foreign-" + name);
            }
            panel.Form = panel.Forms.First(f => f.Form.Key == (kind == "BarStacked" ? "Column" : "BarStacked"));
            panel.TitleText = "Próba " + name;
            panel.Commit();
            panel.Values = !panel.Values;
            await Settle(60);
            Same($"Próba {name}|{count}", $"{TitleOfChart}|{Book.CurrentChart!.Chart!.Data.Series.Count}", "changed");
            for (var i = 0; i < 3; i++)
            {
                await UndoElsewhere();
            }
            Same($"{kind}|{source}", $"{ChartForm.Of(ChartCalled(name).Chart!.Chart)?.Key ?? "mixed"}|{source}", "and as it was");
        }
        Check(!Book.Book.History.IsDirty, "all of it undone");

        // The sheet that is a chart.
        Book.Show(Book.Book.FindSheet("Nagy diagram")!);
        await Settle(200);
        Check(Book.ChartCommand.CanExecute(null) && !Book.NewChartCommand.CanExecute(null), "the button is for changing this chart");
        Book.ChartCommand.Execute(null);
        await Settle(200);
        var large = (ChartPanel)Book.Panel!;
        Check(large is { IsEditing: true, IsOnSheet: false }, "the panel is about it");
        large.TitleText = "Az egész év";
        large.Commit();
        await Settle();
        Check(View.ChartSheet.Picture!.Shapes.OfType<TextShape>().Any(t => t.Text == "Az egész év"), "it is drawn with the new title");
        await Shot("chart-sheet-panel");
        large.PickCommand.Execute(null);
        await Settle();
        Same("Adatok", Sheet.Name, "to the sheet with its cells");
        Go("A1:B7");
        large.PickCommand.Execute(null);
        await Settle(200);
        Same("Nagy diagram|1|Adatok: A1:B7", $"{Sheet.Name}|{Book.CurrentChart!.Chart!.Data.Series.Count}|{large.SourceText}", "and back with them");
        _picker.Answers.Enqueue(Path.Combine(OutDir, "lap.png"));
        Book.SaveChartCommand.Execute(null);
        Check(File.Exists(Path.Combine(OutDir, "lap.png")), "it can be saved as a picture");
        Book.ClosePanel();
    }

    /// <summary>The panels in every theme and with very large letters, where they cover the sheet.</summary>
    private async Task ChartPanelLooks()
    {
        await NewBook();
        Months();
        foreach (var (theme, percent, name) in new[] { (ThemeChoice.Dark, 100, "dark"), (ThemeChoice.Neon, 100, "neon"), (ThemeChoice.Light, 250, "250"), (ThemeChoice.Dark, 250, "dark-250") })
        {
            host.Settings.Update(s => (s.Theme, s.TextScale) = (theme, percent / 100.0));
            Appearance.ApplyTheme(theme);
            await Settle(300);
            Book.ChoosePicture(null);
            Go("A1:C7");
            Book.NewChartCommand.Execute(null);
            await Settle(200);
            var make = (NewChartPanel)Book.Panel!;
            await Shot($"looks-new-{name}");
            await Shot($"looks-new-{name}-whole", WholePanel);
            if (percent == 250)
            {
                make.PickCommand.Execute(null);
                await Settle(200);
                Check(!View.SidePanel.IsVisible && make.IsPicking, name + ": the sheet can be seen while cells are selected");
                Check(View.Grid.RectOf(0, 0) is not null, name + ": and what is selected is there");
                Go("A1:B7");
                await Shot($"looks-picking-{name}");
                PressButton(All<Button>(View).Single(b => b.IsVisible && b.Command == make.PickCommand));
                await Settle(200);
                Check(View.SidePanel.IsVisible && make.SourceText == "A1:B7", $"{name}: and the panel comes back with them");
            }
            make.TitleText = "Családi pénzügyek";
            make.MakeCommand.Execute(null);
            await Settle(200);
            Check(Book.ChosenPicture is { Chart: not null } && View.Grid.RectOf(Book.ChosenPicture) is not null && View.SidePanel.IsVisible == (percent == 100), name + ": the new chart is not hidden by a panel");
            await Shot($"looks-made-{name}");
            Book.EditChartCommand.Execute(null);
            await Settle(200);
            ((ChartPanel)Book.Panel!).MoreCommand.Execute(null);
            await Settle(100);
            await Shot($"looks-change-{name}");
            await Shot($"looks-change-{name}-whole", WholePanel);
            Book.ClosePanel();
            Book.DeletePictureCommand.Execute(null);
            await Settle();
        }
        host.Settings.Update(s => (s.Theme, s.TextScale) = (ThemeChoice.Light, 1));
        Appearance.ApplyTheme(ThemeChoice.Light);
        Loc.Instance.SetLanguage("en");
        Go("A1:C7");
        Book.NewChartCommand.Execute(null);
        await Settle(200);
        await Shot("looks-english", WholePanel);
        ((NewChartPanel)Book.Panel!).MakeCommand.Execute(null);
        await Settle(200);
        Same("Bottom|At the bottom", ((ChartPanel)Book.Panel!).Legend!.Value + "|" + ((ChartPanel)Book.Panel!).Legend!.Text, "the panel in English");
        await Shot("looks-english-change", WholePanel);
        Loc.Instance.SetLanguage("hu");
        await Settle();
        Same("Alul", ((ChartPanel)Book.Panel!).Legend!.Text, "and in Hungarian again");
        Book.ClosePanel();
    }

    /// <summary>The small charts in cells.</summary>
    private async Task Sparks()
    {
        var path = Path.Combine(OutDir, "gorbek.xlsx");
        File.Copy(Path.Combine(host.Paths.DataDir, "sparks.xlsx"), path, true);
        await NewBook();
        await Shell.OpenAsync(path);
        await Settle(300);
        Check(Book.Notice is null && Sheet.Sparks.All.Count == 12, "small charts in cells are shown, not only kept");
        foreach (var (theme, percent, name) in new[] { (ThemeChoice.Light, 100, "light"), (ThemeChoice.Dark, 100, "dark"), (ThemeChoice.Neon, 100, "neon"), (ThemeChoice.Light, 250, "250") })
        {
            host.Settings.Update(s => (s.Theme, s.TextScale) = (theme, percent / 100.0));
            Appearance.ApplyTheme(theme);
            await Settle(300);
            View.Grid.ScrollTo(0, percent == 250 ? 6 : 0);
            await Shot("sparks-" + name, View.Grid);
        }
        host.Settings.Update(s => (s.Theme, s.TextScale) = (ThemeChoice.Light, 1));
        Appearance.ApplyTheme(ThemeChoice.Light);
        await Settle(200);
        var red = Color.FromRgb(0xD0, 0, 0);
        var before = Dots(red);
        Book.Editor.SetInput(Sheet, 2, 3, "60");
        await Settle();
        Check(before > 60 && Dots(red) < before, $"they follow the cells: {before} red dots, then {Dots(red)}");
        Shell.UndoCommand.Execute(null);
        Book.ShowPrintPage();
        await Settle(300);
        SavePages(((Matrix.Sheets.UI.Printing.PrintPage)Shell.Page!).ViewModel.Pages, "sparks");
        Shell.BackCommand.Execute(null);
        await Settle();
    }
}
