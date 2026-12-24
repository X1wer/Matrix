// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Matrix.Common.Settings;
using Matrix.Sheets.Charts;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI;
using Matrix.Sheets.UI.Charts;
using Matrix.Sheets.UI.Panels;
using Matrix.Sheets.UI.Printing;

namespace Matrix.App;

/// <summary>Charts on a sheet, enlarged, on a sheet of their own and on paper.</summary>
internal sealed partial class UiTest
{
    private PictureInfo ChartCalled(string name) => Book.PicturesOf(Sheet).First(p => p.Name == name);

    private async Task OpenCharts(string name)
    {
        var path = Path.Combine(OutDir, name);
        File.Copy(Path.Combine(host.Paths.DataDir, "charts.xlsx"), path, true);
        await NewBook();
        await Shell.OpenAsync(path);
        await Settle(300);
        Same(path, Shell.FilePath, name + " opened");
    }

    /// <summary>Scrolls to a chart and returns where it is.</summary>
    private async Task<Rect> RevealChart(PictureInfo chart)
    {
        View.Grid.ScrollTo(chart.Drawing.From.Row, chart.Drawing.From.Col);
        await Settle(60);
        return View.Grid.RectOf(chart)!.Value;
    }

    /// <summary>Undoing shows the sheet where something changes: back to the charts from there.</summary>
    private async Task UndoElsewhere()
    {
        var sheet = Sheet;
        Shell.UndoCommand.Execute(null);
        Book.Show(sheet);
        await Settle();
    }

    private async Task Charts()
    {
        await OpenCharts("diagramok.xlsx");
        var numbers = Book.Book.FindSheet("Adatok")!;
        Check(Book.Notice?.Contains(Loc.Get("Notice_charts"), StringComparison.Ordinal) == true, "only the kind that cannot be drawn is mentioned: " + Book.Notice);
        Book.Show(Book.Book.FindSheet("Diagramok")!);
        await Settle();
        var all = Book.PicturesOf(Sheet);
        Same("18|Buborék", $"{all.Count}|{string.Join(", ", all.Where(p => p.Chart is null).Select(p => p.Name))}", "every chart but one can be drawn");

        // The exact value under the mouse, and the button that enlarges.
        var first = ChartCalled("Oszlop");
        var r = await RevealChart(first);
        Point At(PictureInfo info, Rect place, int series, int point) => View.Grid.PictureOf(info)!.Hits.First(h => h.Series == series && h.Point == point) is { Box: { } b } ? new Point(place.X + b.Center.X, place.Y + b.Center.Y) : default;
        View.Grid.Hover(null, At(first, r, 0, 0));
        await Settle();
        Same("január, Bevétel: 120", View.Grid.PointedValue, "the value under the mouse");
        await Shot("chart-value");
        Book.Editor.SetInput(numbers, 1, 1, "=60*2+7,5");
        await Settle();
        Same("január, Bevétel: 127,5", View.Grid.PointedValue, "the chart follows the cells");
        await UndoElsewhere();
        View.Grid.Hover(null);
        Same("", View.Grid.PointedValue, "nothing under the mouse");
        var button = View.Grid.ZoomButtonOf(first)!.Value;
        View.Grid.Hover(null, new Point(button.X + 5, button.Y + 5));
        await Shot("chart-button");
        Check(Shell.IsDocumentShown && r.Contains(button), "the button is on the chart");
        Click(new Point(button.X + 5, button.Y + 5));
        await Settle(200);
        Check(Shell.Page is ChartPage, "one click enlarges the chart");
        Same("Bevétel és kiadás", Shell.Title, "with its title");
        var view = ((ChartPage)Shell.Page).Chart;
        Check(view.IsKeyboardFocused || !_window.IsActive, "the arrow keys work at once: " + Keyboard.FocusedElement);
        Check(view.Picture is { } large && large.Width > r.Width * 1.8, $"much larger: {view.Picture?.Width:0} instead of {r.Width:0}");
        view.Press(Key.Right);
        Same("január, Bevétel: 120", view.Said, "the first value with a key");
        view.Press(Key.Right);
        view.Press(Key.Down);
        Same("február, Kiadás: 105", view.Said, "to the next one and to the other series");
        view.Press(Key.End);
        Same("június, Kiadás: 110", view.Said, "to the last one");
        await Shot("chart-enlarged");
        Check(view.Spoken == view.Said, "the screen reader says it");
        view.Press(Key.Escape);
        Check(view.Said.Length == 0 && view.Spoken.Contains("Bevétel és kiadás", StringComparison.Ordinal), "and what the chart is: " + view.Spoken);
        Shell.BackCommand.Execute(null);
        await Settle();
        Check(Shell.IsDocumentShown && Book.ChosenPicture?.Name == "Oszlop", "back at the chart in the sheet");
        View.Grid.Press(Key.Enter, ModifierKeys.None);
        Check(Shell.Page is ChartPage, "Enter enlarges the chosen chart");
        Shell.BackCommand.Execute(null);
        await Settle();
        Book.PicturesCommand.Execute(null);
        await Settle(200);
        Check(Book.Panel is PicturesPanel { IsChart: true } panel && panel.Selected!.Name == "Bevétel és kiadás", "in the panel it is called by its title");
        await Shot("chart-panel");
        Book.ClosePanel();
        Check(Ribbon.PictureMenu(Book).Items.OfType<MenuItem>().Any(i => i.Command == Book.EnlargeCommand), "enlarging is in the menu of a chart");
        Book.ChoosePicture(null);

        // A chart that is moved and made smaller is laid out anew.
        var line = ChartCalled("Vonal");
        r = await RevealChart(line);
        Book.ChoosePicture(line);
        Book.SizePictureCommand.Execute(-1);
        await Settle();
        Check(View.Grid.RectOf(ChartCalled("Vonal")) is { } smaller && smaller.Width < r.Width * 0.95, "a chart can be sized");
        Shell.UndoCommand.Execute(null);
        Book.ChoosePicture(null);

        // No data.
        await RevealChart(first);
        Book.Editor.Clear(numbers, [new Area(1, 1, 6, 2)]);
        await Settle();
        Check(View.Grid.PictureOf(first) is { IsEmpty: true }, "a chart without data says so");
        await Shot("chart-empty");
        await UndoElsewhere();

        await ChartSheet();
        await ChartsOnPaper();
        await ChartsSaved(numbers);
        View.Grid.Hover(null);
    }

    private async Task ChartSheet()
    {
        Book.Show(Book.Book.FindSheet("Nagy diagram")!);
        await Settle(200);
        var view = View.ChartSheet;
        View.Ribbon.Show(0, remember: false);
        await Settle(60);
        Same(0, All<ComboBox>(View.Ribbon).Count(b => b.IsVisible && b.IsEnabled), "there are no letters to choose for a sheet without cells");
        Check(view.IsVisible && view.IsDrawn && view.Picture is { Hits.Count: 18 } && Book.SheetNotice is null, "a sheet that is a chart is shown");
        View.FocusSheet();
        Check(view.IsKeyboardFocused || !_window.IsActive, "and takes the keyboard");
        view.Press(Key.Home);
        Same("január, Bevétel: 120", view.Said, "its values can be asked for");
        await Shot("chart-sheet");
        var letters = view.Picture!.Shapes.OfType<TextShape>().First().Look.Size;
        Book.ZoomCommand.Execute(1);
        await Settle();
        Check(view.Picture!.Shapes.OfType<TextShape>().First().Look.Size > letters, "zooming in makes its letters larger");
        Book.ZoomCommand.Execute(0);
        Book.ShowPrintPage();
        await Settle(300);
        Check(Shell.Page is PrintPage, "it can be printed");
        var print = ((PrintPage)Shell.Page).ViewModel;
        Same("1|True|False", $"{print.Pages.PageCount}|{print.Landscape}|{print.HasMissing}", "on one page lying down, as the file says");
        print.SheetTitle = true;
        print.PageNumbers = true;
        await Shot("chart-sheet-print");
        SavePages(print.Pages, "chart-sheet");
        print.Landscape = false;
        Check(!print.Landscape && !Book.Book.History.IsDirty, "what is set for it does not change the file");
        Shell.BackCommand.Execute(null);
        Book.NextSheet(-1);
        await Settle();
        Check(Book.IsWorksheet && !view.IsVisible, "back to a sheet with cells");
    }

    private async Task ChartsOnPaper()
    {
        Book.Show(Book.Book.FindSheet("Diagramok")!);
        Book.ShowPrintPage();
        await Settle(300);
        var print = ((PrintPage)Shell.Page).ViewModel;
        Check(print.HasMissing, "the chart that cannot be drawn is mentioned before printing");
        print.Fit = PrintFit.Width;
        await Shot("charts-print");
        SavePages(print.Pages, "charts");
        Shell.BackCommand.Execute(null);
        await Settle();
    }

    private async Task ChartsSaved(Sheet numbers)
    {
        Book.Editor.SetInput(numbers, 1, 1, "200");
        Shell.SaveCommand.Execute(null);
        await Until(() => !Book.Book.History.IsDirty && IsFree, "saved");
        await Shell.OpenAsync(Shell.FilePath!);
        await Settle(300);
        Book.Show(Book.Book.FindSheet("Diagramok")!);
        var chart = ChartCalled("Oszlop");
        await RevealChart(chart);
        Same(200.0, chart.Chart!.Data.Series[0].Values[0], "the file has the new value");
    }

    /// <summary>Every kind of chart in every theme, small and enlarged, with normal and with very large letters.</summary>
    private async Task ChartLooks()
    {
        await OpenCharts("kinezet.xlsx");
        Book.Show(Book.Book.FindSheet("Diagramok")!);
        Book.CloseNoticeCommand.Execute(null);
        foreach (var (theme, percent, name) in new[] { (ThemeChoice.Light, 100, "light"), (ThemeChoice.Dark, 100, "dark"), (ThemeChoice.Neon, 100, "neon"), (ThemeChoice.Light, 250, "250"), (ThemeChoice.Dark, 250, "dark-250") })
        {
            host.Settings.Update(s => (s.Theme, s.TextScale) = (theme, percent / 100.0));
            Appearance.ApplyTheme(theme);
            await Settle(300);
            var charts = Book.PicturesOf(Sheet);
            for (var i = 0; i < charts.Count; i += percent == 100 ? 2 : 1)
            {
                var chart = charts[i];
                await RevealChart(chart);
                await Shot($"charts-{name}-{i + 1:D2}", View.Grid);
                foreach (var c in percent == 100 ? [chart, charts[i + 1]] : new[] { chart })
                {
                    if (c.Chart is not null && View.Grid.RectOf(c) is not null)
                    {
                        Tidy(View.Grid.PictureOf(c)!, $"{c.Name} ({name})");
                    }
                }
            }
            foreach (var chart in charts.Where(c => c.Chart is not null))
            {
                Book.ChoosePicture(chart);
                Book.EnlargeCommand.Execute(null);
                await Settle(60);
                var view = ((ChartPage)Shell.Page!).Chart;
                view.Press(Key.Right);
                view.Press(Key.Right);
                if (theme != ThemeChoice.Neon)
                {
                    await Shot($"large-{name}-{chart.Drawing.Index + 1:D2}");
                }
                Tidy(view.Picture!, $"{chart.Name} enlarged ({name})");
                Shell.BackCommand.Execute(null);
                await Settle(30);
            }
            Book.ChoosePicture(null);
        }
        Book.Show(Book.Book.FindSheet("Nagy diagram")!);
        await Shot("chart-sheet-dark-250");
        Book.Show(Book.Book.FindSheet("Diagramok")!);
        host.Settings.Update(s => (s.Theme, s.TextScale) = (ThemeChoice.Light, 1));
        Appearance.ApplyTheme(ThemeChoice.Light);
        await Settle(200);
    }

    /// <summary>With the real fonts, too, no text sticks out of the picture or stands on another one, and all can be read.</summary>
    private void Tidy(ChartPicture picture, string what)
    {
        var texts = picture.Shapes.OfType<TextShape>().ToList();
        var outside = texts.Where(t => t.Bounds is var b && (b.X < -0.6 || b.Y < -0.6 || b.Right > picture.Width + 0.6 || b.Bottom > picture.Height + 0.6)).Select(t => t.Text);
        // Slanted names stand beside each other although the frames around them overlap.
        var straight = texts.Where(t => t.Angle is 0 or -90 or 90).ToList();
        var twice = straight.SelectMany((a, i) => straight.Skip(i + 1).Where(b => a.Bounds.Grown(-1).Overlaps(b.Bounds.Grown(-1))).Select(b => $"{a.Text}/{b.Text}"));
        var small = texts.Where(t => t.Look.Size < 11.9).Select(t => t.Text);
        Same("", string.Join(", ", outside.Concat(twice).Concat(small).Take(8)), $"{what}: every text has a place of its own");
    }
}
