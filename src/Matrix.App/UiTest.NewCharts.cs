// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Matrix.Common.Settings;
using Matrix.Sheets.Charts;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI;
using Matrix.Sheets.UI.Charts;
using Matrix.Sheets.UI.Grid;
using Matrix.Sheets.UI.Panels;
using Matrix.Sheets.UI.Printing;

namespace Matrix.App;

/// <summary>The kinds that came later: waterfalls, histograms, bubbles, radars, columns with a line; trend lines; charts copied as charts; small charts made in cells.</summary>
internal sealed partial class UiTest
{
    private async Task NewCharts()
    {
        // One of them alone: MATRIX_UI_ONLY=3; the paper belongs to the looks.
        var only = Environment.GetEnvironmentVariable("MATRIX_UI_ONLY");
        var all = new Func<Task>[] { Waterfalls, Histograms, BubblesAndRadars, OneSeries, ChartsCopied, SparksMade, async () => { await NewLooks(); await NewOnPaper(); } };
        for (var i = 0; i < all.Length; i++)
        {
            if (string.IsNullOrEmpty(only) || only.Contains((char)('1' + i)))
            {
                await all[i]();
            }
        }
    }

    private Chart NowChart => Book.CurrentChart!.Chart!.Chart;

    private List<string> SeenTexts => [.. View.Grid.PictureOf(Book.CurrentChart!)!.Shapes.OfType<TextShape>().Select(t => t.Text)];

    /// <summary>Makes a chart as the user does: from the cells, with the panel.</summary>
    private async Task<ChartPanel> MakeOf(string cells, string kind, string? title = null)
    {
        Go(cells);
        Book.NewChartCommand.Execute(null);
        var make = (NewChartPanel)Book.Panel!;
        make.Form = make.Forms.First(f => f.Form.Key == kind);
        if (title is not null)
        {
            make.TitleText = title;
        }
        await Settle(60);
        make.MakeCommand.Execute(null);
        await Settle(200);
        Same(kind, Kind, $"a chart of the kind {kind} is made");
        return (ChartPanel)Book.Panel!;
    }

    private void Household() => Fill("A1", ["Tétel", "Összeg"], ["Nyitó", "250000"], ["Fizetés", "420000"], ["Lakbér", "-160000"], ["Rezsi", "-58000"], ["Élelem", "-120000"], ["Egyenleg", "332000"], ["Családi pótlék", "24400"], ["Autó", "-95000"], ["Záró", "261400"]);

    private async Task Waterfalls()
    {
        await NewBook();
        Household();
        Go("A1:B10");
        Book.NewChartCommand.Execute(null);
        var make = (NewChartPanel)Book.Panel!;
        await Settle(100);
        await Shot("new-gallery", WholePanel);
        Check(make.Forms.All(f => f.Text.Length > 0 && !f.Text.StartsWith("ChartForm_", StringComparison.Ordinal)), "every kind has a name");
        Same(26, make.Forms.Count, "kinds to choose");
        Usable("new chart");
        make.Form = make.Forms.First(f => f.Form.Key == "Waterfall");
        Same(Loc.Get("ChartUse_Waterfall"), make.Use, "it says what a waterfall is good for");
        make.MakeCommand.Execute(null);
        await Settle(200);
        var panel = (ChartPanel)Book.Panel!;
        Same("Waterfall|Összeg", $"{Kind}|{TitleOfChart}", "made, with the name of its column");
        Same("Nyitó, Egyenleg, Záró", string.Join(", ", panel.Totals.Where(t => t.IsOn)), "the sums are found by themselves");
        Tidy(View.Grid.PictureOf(Book.CurrentChart!)!, "waterfall");
        await Shot("waterfall");
        await Shot("waterfall-panel", WholePanel);
        Check(panel.HasTotals && !panel.HasBins && !panel.HasSeries, "with what belongs to a waterfall only");
        panel.Totals.First(t => t.Text == "Egyenleg").IsOn = false;
        await Settle();
        Same("Nyitó, Záró", string.Join(", ", panel.Totals.Where(t => t.IsOn)), "a sum can be made a change");
        Check(!NowChart.Groups[0].Series[0].Totals.Contains(5), "in the chart, too");
        Shell.UndoCommand.Execute(null);
        await Settle();
        Same("Nyitó, Egyenleg, Záró", string.Join(", ", panel.Totals.Where(t => t.IsOn)), "and back");
        // Colours: one for all that goes up, one for all that goes down.
        Same("Növekedés, Csökkenés, Végösszeg", string.Join(", ", panel.Paints), "what can be coloured");
        panel.PaintOf = panel.Paints[1];
        panel.PaintCommand.Execute(0x8B1A1A);
        await Settle();
        Check(Dots(Color.FromRgb(0x8B, 0x1A, 0x1A)) > 600 && panel.PaintOf!.Now is SolidColorBrush { Color.R: 0x8B }, "all that goes down is red");
        panel.PaintCommand.Execute(-1);
        // Its numbers, its legend, and the value under the mouse.
        panel.Values = false;
        await Settle();
        Check(!SeenTexts.Exists(t => t.Contains("420", StringComparison.Ordinal)), "without numbers");
        panel.Values = true;
        panel.Legend = panel.Legends[0];
        await Settle();
        Check(!SeenTexts.Contains("Növekedés"), "without the list of colours");
        var r = View.Grid.RectOf(Book.CurrentChart!)!.Value;
        var bar = View.Grid.PictureOf(Book.CurrentChart!)!.Hits[2].Box!.Value;
        View.Grid.Hover(null, new Point(r.X + bar.Center.X, r.Y + bar.Center.Y));
        await Settle();
        Same("Lakbér, Összeg: -160000", View.Grid.PointedValue.Replace('−', '-'), "the value under the mouse");
        View.Grid.Hover(null);
        // Trying other kinds: one step, and the waterfall comes back as it was.
        var position = Book.Book.History.Position;
        foreach (var key in new[] { "Column", "Histogram", "Pie" })
        {
            panel.Form = panel.Forms.First(f => f.Form.Key == key);
            await Settle(60);
            Same(key, Kind, "changed at once");
        }
        Shell.UndoCommand.Execute(null);
        await Settle();
        Same($"Waterfall|{position}", $"{Kind}|{Book.Book.History.Position}", "one step back");
        Usable("waterfall");
        Book.ClosePanel();
    }

    private async Task Histograms()
    {
        await NewBook();
        Fill("A1", [["Számla"], .. Enumerable.Range(0, 60).Select(i => (object[])[(2000 + (i * 7919 % 101 * 160) + (i * i % 37 * 90)).ToString(System.Globalization.CultureInfo.InvariantCulture)])]);
        var panel = await MakeOf("A1", "Histogram", "Számlák nagysága");
        Tidy(View.Grid.PictureOf(Book.CurrentChart!)!, "histogram");
        Same(60.0, Book.CurrentChart!.Chart!.Data.Series[0].Values.Sum(), "every value is counted");
        await Shot("histogram");
        Check(panel.HasBins && !panel.HasBinNumber, "the program chooses the steps");
        panel.BinWayOf = panel.BinWays.First(w => w.Text == Loc.Get("Bins_Width"));
        await Settle();
        Check(panel.HasBinNumber && panel.BinNumber.Length > 0 && NowChart.Groups[0].Bins!.Width > 0, "a size to begin with: " + panel.BinNumber);
        panel.BinNumber = "5000";
        panel.DefaultCommand!.Execute(null);
        await Settle();
        Same(5000.0, NowChart.Groups[0].Bins!.Width, "a step of one's own");
        panel.BinUnder = "5000";
        panel.BinOver = "4000";
        panel.Commit();
        Same(Loc.Get("refused.chartLimits"), panel.SeriesProblem, "the wrong way round");
        Same("4000", panel.BinOver, "what was typed stays");
        panel.BinOver = "15000";
        panel.Commit();
        await Settle();
        Check(panel.SeriesProblem is null && SeenTexts.Exists(t => t.StartsWith("≤ 5000", StringComparison.Ordinal)) && SeenTexts.Exists(t => t.StartsWith("> 15000", StringComparison.Ordinal)), "the ends in one step each: " + string.Join(" | ", SeenTexts.Where(t => t.Contains("000", StringComparison.Ordinal))));
        await Shot("histogram-steps");
        await Shot("histogram-panel", WholePanel);
        panel.BinWayOf = panel.BinWays.First(w => w.Text == Loc.Get("Bins_Count"));
        panel.BinNumber = "abc";
        panel.Commit();
        Same(Loc.F("refused.chartNumber", "abc"), panel.SeriesProblem, "not a number");
        panel.BinNumber = "6";
        panel.Commit();
        await Settle();
        Same("6|6", $"{NowChart.Groups[0].Bins!.Count}|{Book.CurrentChart!.Chart!.Data.Series[0].Values.Count}", "six steps");
        panel.BinWayOf = panel.BinWays[0];
        await Settle();
        Check(NowChart.Groups[0].Bins is { Width: null, Count: null } && !panel.HasBinNumber, "and back to the choice of the program");
        Usable("histogram");
        Book.ClosePanel();
    }

    private async Task BubblesAndRadars()
    {
        await NewBook();
        Fill("A1", ["Város", "Távolság", "Ár", "Lakosok"], ["Győr", "120", "38", "132"], ["Pécs", "240", "27", "140"], ["Vác", "35", "45", "33"], ["Szeged", "170", "31", "160"], ["Eger", "130", "29", "51"]);
        Go("A1");
        Book.NewChartCommand.Execute(null);
        var make = (NewChartPanel)Book.Panel!;
        make.Form = make.Forms.First(f => f.Form.Key == "Bubble");
        Same(Loc.F("Chart_Bubbles", "Távolság", "Ár", "Lakosok"), make.Bubbles, "which column is for what");
        Check(!make.HasTicks, "there is nothing to tick");
        await Settle();
        await Shot("bubbles-panel", WholePanel);
        make.TitleText = "Városok";
        make.MakeCommand.Execute(null);
        await Settle(200);
        var panel = (ChartPanel)Book.Panel!;
        Same("Bubble|5", $"{Kind}|{View.Grid.PictureOf(Book.CurrentChart!)!.Hits.Count}", "five bubbles");
        panel.Values = true;
        await Settle();
        Check(SeenTexts.Contains("160"), "how large they are can be written beside them");
        Tidy(View.Grid.PictureOf(Book.CurrentChart!)!, "bubbles");
        var r = View.Grid.RectOf(Book.CurrentChart!)!.Value;
        var hit = View.Grid.PictureOf(Book.CurrentChart!)!.Hits[0];
        View.Grid.Hover(null, new Point(r.X + hit.At.X + (hit.Radius * 0.7), r.Y + hit.At.Y));
        await Settle();
        Same("170, Ár: 31, mérete: 160", View.Grid.PointedValue, "anywhere in the bubble its numbers are told");
        await Shot("bubbles");
        View.Grid.Hover(null);
        Book.ClosePanel();

        Fill("G1", ["Tulajdonság", "Régi", "Új"], ["Gyors", "4", "8"], ["Csendes", "7", "6"], ["Olcsó", "9", "5"], ["Szép", "3", "7"], ["Tartós", "8", "9"]);
        panel = await MakeOf("G1", "RadarLines", "Mosógépek");
        Tidy(View.Grid.PictureOf(Book.CurrentChart!)!, "radar");
        Same("Csendes, Gyors, Olcsó, Szép, Tartós", string.Join(", ", SeenTexts.Where(t => t is "Gyors" or "Csendes" or "Olcsó" or "Szép" or "Tartós").Order(StringComparer.Ordinal)), "all names stand around");
        panel.MoreCommand.Execute(null);
        await Settle();
        Same("True|False", string.Join(", ", panel.Axes.Select(a => $"{a.HasLimits}|{a.HasTitle}")), "of a radar only the numbers can be set");
        await Shot("radar");
        View.Grid.Press(Key.Enter, ModifierKeys.None);
        await Settle(200);
        var view = ((ChartPage)Shell.Page!).Chart;
        view.Press(Key.Right);
        view.Press(Key.Right);
        view.Press(Key.Down);
        Same("Csendes, Új: 6", view.Said, "its values with the arrow keys");
        await Shot("radar-large");
        Shell.BackCommand.Execute(null);
        await Settle();
        Book.ClosePanel();
    }

    private async Task OneSeries()
    {
        await NewBook();
        Fill("A1", ["Hónap", "Bevétel", "Kiadás", "Megtakarítás aránya"], ["január", "420000", "390000", "0,07"], ["február", "420000", "360000", "0,14"], ["március", "450000", "365000", "0,19"], ["április", "450000", "350000", "0,22"], ["május", "470000", "380000", "0,19"], ["június", "480000", "355000", "0,26"]);
        Book.Editor.SetStyle(Sheet, [Range("D2:D7")], new StyleChange { Format = "0%" });
        // The last column, percents, becomes a line with numbers of its own.
        var panel = await MakeOf("A1", "ColumnLines", "Mennyi marad?");
        Same("Column 2, Line 1", string.Join(", ", NowChart.Groups.Select(g => $"{g.Kind} {g.Series.Count}")), "two columns and a line");
        var p = View.Grid.PictureOf(Book.CurrentChart!)!;
        Check(p.Shapes.OfType<TextShape>().Any(t => t.Text.EndsWith('%') && t.Box.X > p.Plot.Right), "percents at the right side");
        Tidy(p, "columns with a line");
        await Shot("mixed");
        Check(panel.HasSeries && !panel.IsSeriesOpen, "a series by itself can be set, when one asks for it");
        panel.SeriesCommand.Execute(null);
        await Settle();
        panel.SeriesOf = panel.AllSeries[2];
        Same("Line|True", $"{panel.Mark?.Value}|{panel.OwnAxis}", "what the third one is");
        panel.SeriesOf = panel.AllSeries[1];
        Same("Column|False", $"{panel.Mark?.Value}|{panel.OwnAxis}", "and the second");
        panel.Mark = panel.Marks.First(m => m.Value == ChartKind.Line);
        await Settle();
        Same("Column 1, Line 1, Line 1", string.Join(", ", NowChart.Groups.Select(g => $"{g.Kind} {g.Series.Count}")), "it is a line now, at the usual axis");
        Shell.UndoCommand.Execute(null);
        await Settle();
        panel.OwnAxis = true;
        await Settle();
        Same("Line|True", $"{panel.Mark?.Value}|{panel.OwnAxis}", "with an axis of its own it becomes a line");
        Shell.UndoCommand.Execute(null);
        await Settle();
        Same("Column|False", $"{panel.Mark?.Value}|{panel.OwnAxis}", "and back");

        // Where the income is going.
        panel.SeriesOf = panel.AllSeries[0];
        panel.TrendOf = panel.Trends.First(t => t.Value == TrendKind.Linear);
        await Settle();
        Check(panel.HasTrend && NowChart.Groups[0].Series[0].Trends.Count == 1 && SeenTexts.Exists(t => t.Contains("(Bevétel)", StringComparison.Ordinal)), "a straight line, with its name in the list of colours");
        var before = View.Grid.PictureOf(Book.CurrentChart!)!.Hits[0].Box!.Value.W;
        panel.TrendForward = "2";
        panel.DefaultCommand!.Execute(null);
        await Settle();
        Check(NowChart.Groups[0].Series[0].Trends[0].Forward == 2 && View.Grid.PictureOf(Book.CurrentChart!)!.Hits[0].Box!.Value.W < before * 0.85, "two months into the future, with room for them");
        panel.TrendWords = true;
        await Settle();
        Check(SeenTexts.Exists(t => t.StartsWith("y = ", StringComparison.Ordinal)) && SeenTexts.Exists(t => t.StartsWith("R² = ", StringComparison.Ordinal)), "its equation: " + SeenTexts.Find(t => t.StartsWith("y = ", StringComparison.Ordinal)));
        Tidy(View.Grid.PictureOf(Book.CurrentChart!)!, "trend line");
        await Shot("trend");
        await Shot("trend-panel", WholePanel);
        panel.TrendOf = panel.Trends.First(t => t.Value == TrendKind.Average);
        Check(panel.CountText == Loc.Get("Trend_Period") && !panel.CanGoOn, "an average has a length");
        panel.TrendCount = "300";
        panel.Commit();
        Same(Loc.F("refused.chartWhole", 2, 255), panel.SeriesProblem, "too long");
        panel.TrendCount = "3";
        panel.Commit();
        await Settle();
        Same("3|", $"{NowChart.Groups[0].Series[0].Trends[0].Period}|{panel.SeriesProblem}", "three months");
        await Shot("trend-average");
        // Below zero there is no logarithm: it is told why nothing is seen.
        panel.TrendOf = panel.Trends.First(t => t.Value == TrendKind.Exponential);
        await Settle();
        Check(!panel.IsTrendMissing, "all numbers are above zero");
        Book.Editor.SetInput(Sheet, 1, 1, "-5");
        await Until(() => panel.IsTrendMissing, "the reason is told when there can be no such line");
        await Shot("trend-missing", WholePanel);
        Shell.UndoCommand.Execute(null);
        await Settle();
        // Undoing shows the cell that has changed; the chart is clicked again.
        Book.ChoosePicture(Book.PicturesOf(Sheet)[0]);
        await Settle();
        panel.TrendOf = panel.Trends[0];
        await Settle();
        Check(!panel.HasTrend && NowChart.Groups[0].Series[0].Trends.Count == 0, "without a line again");
        Usable("one series");
        Book.ClosePanel();
    }

    private async Task ChartsCopied()
    {
        await NewBook();
        Household();
        await MakeOf("A1", "Column", "Háztartás");
        Book.ClosePanel();
        var first = Book.ChosenPicture!;
        var size = View.Grid.Room.RectOf(first.Drawing).Size;
        var menu = Ribbon.PictureMenu(Book).Items.OfType<MenuItem>().Select(i => i.Header as string ?? "").ToList();
        Check(Ribbon.PictureMenu(Book).Items.OfType<MenuItem>().Count(i => i.Command == Book.CopyPictureCommand) == 2, "copying and cutting are in the menu of a chart");
        // Copied and pasted at once: the copy lies a little beside.
        View.Grid.Press(Key.C, ModifierKeys.Control);
        await Settle();
        Same(Loc.Get("Chart_Copied"), Shell.Toast, "copied");
        Check(Book.CanPasteChart, "it can be pasted as a chart");
        View.Grid.Press(Key.V, ModifierKeys.Control);
        await Settle();
        Same("2|True|Háztartás", $"{Book.PicturesOf(Sheet).Count}|{Book.ChosenPicture?.Chart is not null}|{TitleOfChart}", "a chart, not its picture");
        Check(View.Grid.Room.RectOf(Book.ChosenPicture!.Drawing) is var second && Math.Abs(second.Width - size.Width) < 1 && second.X > View.Grid.Room.RectOf(first.Drawing).X + 20, "as large as the first, beside it");
        Book.Editor.SetInput(Sheet, 1, 1, "300000");
        await Settle();
        Check(Book.PicturesOf(Sheet).All(p => p.Chart!.Data.Series[0].Values[0] == 300000), "both follow the cells");
        Shell.UndoCommand.Execute(null);
        Shell.UndoCommand.Execute(null);
        await Settle();
        Same(1, Book.PicturesOf(Sheet).Count, "one step back");
        // At the active cell of another sheet; as a picture when that is wanted.
        Book.AddSheetCommand.Execute(null);
        await Settle();
        var (home, other) = (Book.Book.Sheets[0], Sheet);
        Go("C4");
        Check(Ribbon.CellMenu(Book).Items.OfType<MenuItem>().Any(i => i.Command == Book.PastePictureCommand), "as a picture, too");
        Book.PasteCommand.Execute(null);
        await Settle();
        Same("C4|Háztartás", $"{Book.ChosenPicture!.Drawing.From}|{TitleOfChart}", "on the other sheet, at the active cell");
        Same(home.Name, ChartSource.Of(NowChart, Sheet)!.Sheet.Name, "it shows the same cells");
        Go("C30");
        Book.PastePictureCommand.Execute(null);
        await Settle();
        Same("2|False", $"{Book.PicturesOf(Sheet).Count}|{Book.ChosenPicture?.Chart is not null}", "as a picture");
        // Cut, it stays until it is pasted, and then it moves.
        Book.Show(home);
        Book.ChoosePicture(Book.PicturesOf(Sheet)[0]);
        View.Grid.Press(Key.X, ModifierKeys.Control);
        await Settle();
        Same($"{Loc.Get("Chart_Cut")}|1", $"{Shell.Toast}|{Book.PicturesOf(Sheet).Count}", "cut, and still there");
        Book.Show(other);
        Go("L4");
        View.Grid.Press(Key.V, ModifierKeys.Control);
        await Settle();
        Same("0|3|L4", $"{Book.PicturesOf(home).Count}|{Book.PicturesOf(other).Count}|{Book.ChosenPicture!.Drawing.From}", "moved");
        View.Grid.Press(Key.V, ModifierKeys.Control);
        await Settle();
        Check(Book.PicturesOf(other).Count(p => p.Chart is not null) == 2, "once only; after that its picture is what there is");
        Shell.UndoCommand.Execute(null);
        Shell.UndoCommand.Execute(null);
        await Settle();
        Same("1|2", $"{Book.PicturesOf(home).Count}|{Book.PicturesOf(other).Count}", "back in its place");
        // Something else on the clipboard: that is what is pasted.
        Book.Show(home);
        Book.ChoosePicture(Book.PicturesOf(Sheet)[0]);
        View.Grid.Press(Key.C, ModifierKeys.Control);
        Go("A1:A2");
        Book.CopyCommand.Execute(null);
        await Settle();
        Check(!Book.CanPasteChart, "cells have taken the place of the chart");
        // A copied sheet has its own chart of its own cells.
        Book.SheetCommand.Execute("copy");
        await Settle(200);
        Check(Sheet != home && Book.PicturesOf(Sheet) is [{ Chart: { } copy }] && ChartSource.Of(copy.Chart, Sheet)!.Sheet == Sheet, "the copy of the sheet has the chart, too");
        Check(Shell.Toast != Loc.Get("Sheet_CopyIncomplete"), "and nothing is missing");
        await Shot("sheet-copied");
        // In another window, another workbook: there its picture is pasted.
        Book.Show(home);
        Book.ChoosePicture(null);
        menu.Clear();
    }

    private async Task SparksMade()
    {
        await NewBook();
        Fill("A1", ["Áru", "jan.", "febr.", "márc.", "ápr.", "máj."], ["Kenyér", "12", "14", "13", "18", "21"], ["Tej", "30", "28", "25", "26", "22"], ["Vaj", "-3", "5", "-1", "4", "6"], ["Sajt", "8", "8", "9", "", "12"]);
        Go("H20");
        View.Ribbon.Show(1, remember: false);
        await Settle();
        PressButton(All<Button>(View.Ribbon).Single(b => b.Command == Book.SparkCommand));
        await Settle(200);
        var panel = (SparkPanel)Book.Panel!;
        Same(Loc.Get("refused.sparkEmpty"), panel.Problem, "nothing to make them of");
        Check(!panel.MakeCommand.CanExecute(null), "and nothing is made");
        Go("C3");
        await Settle();
        Same("B2:F5|", $"{panel.SourceText}|{panel.Problem}", "the numbers of the list, without its names");
        Check(panel.BesideText.Contains("G2:G5", StringComparison.Ordinal) && panel.BelowText.Contains("B6:F6", StringComparison.Ordinal), $"where they go: {panel.BesideText} / {panel.BelowText}");
        await Settle();
        await Shot("spark-panel", WholePanel);
        Usable("new sparklines");
        panel.HighLow = true;
        panel.MakeCommand.Execute(null);
        await Settle(200);
        Same("4|G2:G5|True", $"{Sheet.Sparks.All.Count}|{Book.Place.Area.ToString()}|{panel.IsEditing}".Replace(Book.Place.Area.ToString(), A1.Range(Book.Place.Area)), "one for every row, and the panel is about them now");
        Same("B2:F2", panel.SourceText, "what the one in the active cell shows");
        Check(Dots(Color.FromRgb(0xC0, 0, 0)) > 6, $"the largest and the smallest are red: {Dots(Color.FromRgb(0xC0, 0, 0))} dots");
        await Shot("sparks-made");
        Check(Book.SpokenCell(3, 6).Contains("5 érték", StringComparison.Ordinal) && Book.SpokenCell(3, 6).Contains("a legkisebb -3", StringComparison.Ordinal), "a screen reader is told what is in the cell: " + Book.SpokenCell(3, 6));
        panel.Kind = panel.Kinds[1];
        panel.Negative = true;
        panel.SameScale = true;
        await Settle();
        Check(Sheet.Sparks.All.All(s => s.Group is { Kind: SparkKind.Column, Min: SparkEnd.Group, Negative: not null, High: not null }), "all of them are changed at once");
        panel.PaintCommand.Execute(0x2E8B57);
        await Settle();
        Check(Dots(Color.FromRgb(0x2E, 0x8B, 0x57)) > 100, "in another colour");
        await Shot("sparks-columns");
        await Shot("spark-panel-change", WholePanel);
        Usable("sparklines");
        // They go along when cells are copied, and show the cells beside them there.
        Go("G2");
        Book.CopyCommand.Execute(null);
        Go("G6");
        Book.PasteCommand.Execute(null);
        await Settle();
        Check(Sheet.Sparks.At(5, 6) is { } copied && copied.Source.EndsWith("B6:F6", StringComparison.Ordinal), "copied, it shows the row it is in");
        Shell.UndoCommand.Execute(null);
        // Taken away from the menu.
        Go("G2:G3");
        Check(Ribbon.CellMenu(Book).Items.OfType<MenuItem>().Any(i => i.Command == Book.DeleteSparkCommand), "they can be deleted from the menu");
        Book.DeleteSparkCommand.Execute(null);
        await Settle();
        Same(2, Sheet.Sparks.All.Count, "two are left");
        Shell.UndoCommand.Execute(null);
        await Settle();
        Same(4, Sheet.Sparks.All.Count, "and back");
        // One for every column.
        Go("C3");
        await Settle();
        panel.ByColumn = true;
        panel.Kind = panel.Kinds[2];
        panel.MakeCommand.Execute(null);
        await Settle();
        Check(Sheet.Sparks.At(5, 1) is { Group.Kind: SparkKind.WinLoss } column && column.Source.EndsWith("B2:B5", StringComparison.Ordinal), "one for every column");
        // Saved and opened.
        var path = Path.Combine(OutDir, "kis diagramok.xlsx");
        _picker.Answers.Enqueue(path);
        Shell.SaveAsCommand.Execute(null);
        await Until(() => File.Exists(path) && IsFree && !Book.Book.History.IsDirty, "saved");
        await Shell.OpenAsync(path);
        await Settle(300);
        Same(9, Sheet.Sparks.All.Count, "all of them are in the file");
        Book.ClosePanel();
        // With very large letters the panel covers the sheet: the bar takes its place while cells are selected.
        host.Settings.Update(s => s.TextScale = 2.5);
        await Settle(300);
        Go("C3");
        Book.SparkCommand.Execute(null);
        await Settle(200);
        panel = (SparkPanel)Book.Panel!;
        await Shot("spark-panel-250");
        panel.PickCommand.Execute(null);
        await Settle(200);
        Check(panel.IsPicking && !View.SidePanel.IsVisible, "the cells can be seen while they are selected");
        await Shot("spark-pick-250");
        panel.EndPicking(true);
        host.Settings.Update(s => s.TextScale = 1);
        await Settle(300);
        Book.ClosePanel();
    }

    /// <summary>A workbook with one chart of every newer kind, for looking at.</summary>
    private async Task ManyKinds()
    {
        await NewBook();
        Household();
        Fill("D1", ["Számla"], ["12"], ["18"], ["25"], ["31"], ["33"], ["38"], ["41"], ["47"], ["52"], ["58"], ["63"], ["95"]);
        Fill("F1", ["Távolság", "Ár", "Lakosok"], ["120", "38", "132"], ["240", "27", "140"], ["35", "45", "33"], ["170", "31", "160"], ["130", "29", "51"]);
        Fill("J1", ["Tulajdonság", "Régi", "Új"], ["Gyors", "4", "8"], ["Csendes", "7", "6"], ["Olcsó", "9", "5"], ["Szép", "3", "7"], ["Tartós", "8", "9"]);
        Fill("N1", ["Hónap", "Bevétel", "Arány"], ["január", "120", "0,07"], ["február", "95", "0,14"], ["március", "140", "0,19"], ["április", "160", "0,22"], ["május", "130", "0,19"], ["június", "180", "0,26"]);
        Book.Editor.SetStyle(Sheet, [Range("P2:P7")], new StyleChange { Format = "0%" });
        Book.Editor.AddSparks(Sheet, Sheet, Range("F2:H6"), Range("I2:I6"), new Matrix.Sheets.Editing.SparkLook(SparkKind.Column) { High = true });
        var sheet = Sheet;
        List<(string Cells, ChartForm Form, string Title)> all =
        [
            ("A1:B10", new(ChartKind.Waterfall), "Háztartás"), ("D1:D13", new(ChartKind.Histogram), "Számlák"), ("F1:H6", new(ChartKind.Bubble), "Városok"), ("J1:L6", new(ChartKind.Radar, Lines: true), "Mosógépek"),
            ("N1:P7", new(ChartKind.Column, Lines: true), "Mennyi marad?"), ("N1:O7", new(ChartKind.Scatter), "Merre tart?"),
        ];
        for (var i = 0; i < all.Count; i++)
        {
            var place = View.Grid.Room.PlaceOf(new Rect(10 + (i % 2 * 480), 330 + (i / 2 * 310), 460, 290));
            Book.Editor.AddChart(sheet, all[i].Form, Book.Editor.ChartSourceFor(sheet, [Range(all[i].Cells)]), all[i].Title, place);
        }
        var drawings = Matrix.Sheets.Files.Drawing.Of(sheet);
        Book.Editor.SetChartTrend(sheet, drawings[5], 0, new ChartTrend(TrendKind.Polynomial) { Order = 2, Forward = 1, ShowsEquation = true, ShowsFit = true });
        Book.Editor.SetChartTrend(sheet, drawings[4], 0, new ChartTrend(TrendKind.Average) { Period = 2 });
        await Settle(200);
    }

    /// <summary>In every theme, and with very large letters: nothing sticks out, nothing covers anything, all can be read.</summary>
    private async Task NewLooks()
    {
        await ManyKinds();
        Book.ClosePanel();
        foreach (var (theme, percent, name) in new[] { (ThemeChoice.Light, 100, "light"), (ThemeChoice.Dark, 100, "dark"), (ThemeChoice.Neon, 100, "neon"), (ThemeChoice.Light, 250, "250"), (ThemeChoice.Dark, 250, "dark-250") })
        {
            host.Settings.Update(s => (s.Theme, s.TextScale) = (theme, percent / 100.0));
            Appearance.ApplyTheme(theme);
            await Settle(300);
            var charts = Book.PicturesOf(Sheet);
            for (var i = 0; i < charts.Count; i += percent == 100 ? 2 : 1)
            {
                await RevealChart(charts[i]);
                await Shot($"kinds-{name}-{i + 1}", View.Grid);
                foreach (var c in percent == 100 ? [charts[i], charts[i + 1]] : new[] { charts[i] })
                {
                    if (View.Grid.RectOf(c) is not null)
                    {
                        Tidy(View.Grid.PictureOf(c)!, $"{c.Label} ({name})");
                    }
                }
            }
            foreach (var chart in charts)
            {
                Book.ChoosePicture(chart);
                Book.EnlargeCommand.Execute(null);
                await Settle(60);
                var view = ((ChartPage)Shell.Page!).Chart;
                view.Press(Key.Right);
                view.Press(Key.Right);
                Check(view.Said.Length > 0, $"{chart.Label}: {view.Said}");
                if (theme != ThemeChoice.Neon)
                {
                    await Shot($"kinds-large-{name}-{chart.Drawing.Index + 1}");
                }
                Tidy(view.Picture!, $"{chart.Label} enlarged ({name})");
                Shell.BackCommand.Execute(null);
                await Settle(30);
            }
            Book.ChoosePicture(null);
        }
        host.Settings.Update(s => (s.Theme, s.TextScale) = (ThemeChoice.Light, 1));
        Appearance.ApplyTheme(ThemeChoice.Light);
        await Settle(200);
    }

    /// <summary>On paper and in a PDF there is what the screen shows: the same texts, and the PDF drawn by Windows beside the printed page.</summary>
    private async Task NewOnPaper()
    {
        // For Excel to be asked about it, too (excel/charts.ps1 -Look).
        File.WriteAllBytes(Path.Combine(OutDir, "kinds.xlsx"), Matrix.Sheets.Files.XlsxWriter.Write(Book.Book));
        // All of it on one page, so that no chart is cut in two.
        Book.Editor.SetPage(Sheet, Matrix.Sheets.Editing.PageSettings.Of(Sheet) with { Landscape = true, FitWidth = true, FitHeight = true });
        await Settle();
        var charts = Book.PicturesOf(Sheet).ToList();
        var pages = WholeBook(Book);
        SavePages(pages, "kinds-paper");
        var path = Path.Combine(OutDir, "kinds.pdf");
        WritePdf(pages, path, "kinds");
        // What is written on the screen, one text in a line: excel/pdf-words.py looks for all of it in the PDF.
        var screen = new List<string>();
        foreach (var chart in charts)
        {
            await RevealChart(chart);
            screen.AddRange(View.Grid.PictureOf(chart)!.Shapes.OfType<TextShape>().Select(t => $"{chart.Label}\t{t.Text}"));
        }
        File.WriteAllLines(Path.Combine(OutDir, "kinds-screen.txt"), screen);
        var drawn = new DrawnPdf(path);
        Same(pages.PageCount, (await drawn.SizesAsync()).Count, "pages of the PDF");
        for (var i = 0; i < pages.PageCount; i++)
        {
            var (squares, most) = await Apart(pages, drawn, i, Path.Combine(OutDir, $"kinds-{i + 1}"));
            Check(squares <= 0.5 && most <= 90, $"page {i + 1} of the PDF is the printed page: {squares:0.00} {most:0}");
        }
    }
}
