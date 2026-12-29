// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Matrix.Common.Settings;
using Matrix.Sheets.Charts;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI;
using Matrix.Sheets.UI.Charts;
using Matrix.Sheets.UI.Panels;

namespace Matrix.App;

/// <summary>Kinds one does not meet every day: stock charts, funnels, treemaps, sunbursts, boxes, surfaces, bars with a line, columns with points; error bars and the table below a chart.</summary>
internal sealed partial class UiTest
{
    private async Task RareCharts()
    {
        // One of them alone: MATRIX_UI_ONLY=3.
        var only = Environment.GetEnvironmentVariable("MATRIX_UI_ONLY");
        var all = new Func<Task>[] { MoreKinds, StockFromColumns, ErrorsShown, TableUnderneath, BoxesAndGroups, LinesAmongBars, () => RareLooks(100), () => RareLooks(250), RareOnPaper, ChartsAgain };
        for (var i = 0; i < all.Length; i++)
        {
            if (string.IsNullOrEmpty(only) || only.Contains((char)(i < 9 ? '1' + i : 'a' + i - 9)))
            {
                await all[i]();
            }
        }
    }

    /// <summary>What a second look found: other columns, other headings, prices that are not there, and a broken file.</summary>
    private async Task ChartsAgain()
    {
        // A column is no longer drawn, and with it goes its trend line: no other kind has been chosen, so nothing is said of one.
        await NewBook();
        Months();
        var panel = await MakeOf("A1", "Column", "Próba");
        Book.Editor.SetChartTrend(Sheet, Book.CurrentChart!.Drawing, 1, new ChartTrend(TrendKind.Linear));
        await Settle(200);
        panel = (ChartPanel)Book.Panel!;
        Shell.ShowToast("-");
        panel.Lines[1].IsOn = false;
        await Settle(200);
        Same(2, Book.CurrentChart!.Chart!.Data.Series.Count, "the column is gone");
        Check(Shell.Toast?.Contains("új fajtában", StringComparison.Ordinal) != true, "no new kind is spoken of: " + Shell.Toast);
        // The highest price is ticked off.
        await NewBook();
        StockWeek();
        panel = await MakeOf("A1", "Stock", "Próba");
        Note("say: " + "lines: " + string.Join(", ", panel.Lines.Select(l => l.Text + " " + l.IsOn)));
        Shell.ShowToast("-");
        panel.Lines.First(l => l.Text == "Legmagasabb").IsOn = false;
        await Settle(200);
        panel = (ChartPanel)Book.Panel!;
        Check(panel.Prices?.Contains("legmagasabb ár: Nyitó", StringComparison.OrdinalIgnoreCase) != true, "the opening price is not the highest: " + panel.Prices + " / " + Shell.Toast);
        // Another column in a funnel.
        await NewBook();
        Months();
        panel = await MakeOf("A1", "Funnel");
        var title = TitleOfChart;
        panel.Single = panel.Lines[1];
        await Settle(200);
        Same("Bevétel|Kiadás", title + "|" + TitleOfChart, "another column has another heading");
        // Points whose two axes are one, in a broken file.
        await NewBook();
        Months();
        await MakeOf("A1", "Scatter", "Próba");
        var package = Matrix.Common.Ooxml.OoxmlPackage.Read(XlsxWriter.Write(Book.Book));
        var part = Book.CurrentChart!.Drawing.ChartPart!;
        var xml = package.Xml(part)!;
        var ids = xml.Descendants().Where(e => e.Name.LocalName == "axId" && e.Parent!.Name.LocalName == "scatterChart").ToList();
        ids[0].SetAttributeValue("val", (string?)ids[1].Attribute("val"));
        package.Set(part, xml);
        var path = Path.Combine(OutDir, "broken-axes.xlsx");
        await File.WriteAllBytesAsync(path, package.ToBytes());
        await Shell.OpenAsync(path);
        await Settle(400);
        Note("say: " + "notice: " + Book.Notice);
        if (Book.PicturesOf(Sheet).FirstOrDefault(p => p.Chart is not null) is { } drawn)
        {
            Book.ChoosePicture(drawn);
            Book.EditChartCommand.Execute(null);
            await Settle(600);
            Check(Book.Panel is ChartPanel, "the panel opens for a chart with broken axes");
        }
    }

    private static readonly string[] RareKeys = ["Stock", "Funnel", "Treemap", "Sunburst", "Box", "Surface", "Contour", "BarLines", "ColumnPoints"];

    private void StockWeek(string at = "A1") => Fill(at, ["Nap", "Forgalom", "Nyitó", "Legmagasabb", "Legalacsonyabb", "Záró"], ["hétfő", "1200", "50", "58", "47", "55"], ["kedd", "900", "55", "60", "52", "53"], ["szerda", "1500", "53", "57", "49", "50"], ["csütörtök", "700", "50", "66", "50", "64"], ["péntek", "1100", "64", "70", "61", "69"]);

    private void Spending(string at = "A1") => Fill(at, ["Csoport", "Tétel", "Forint"], ["Lakás", "Bérleti díj", "180000"], ["Lakás", "Áram", "14000"], ["Lakás", "Víz", "6000"], ["Étel", "Bolt", "92000"], ["Étel", "Étterem", "21000"], ["Autó", "Benzin", "38000"], ["Autó", "Szerviz", "15000"], ["Szórakozás", "Mozi", "7000"]);

    private void ShopPrices(string at = "A1") => Fill(at, [["Bolt", "Kenyér ára"], .. "A 620,A 650,A 599,A 640,A 610,A 980,B 720,B 750,B 710,B 800,B 760,C 540,C 560,C 555".Split(',').Select(v => (object[])[v[..1], v[2..]])]);

    private void Weather(string at = "A1") => Fill(at, ["Óra", "hétfő", "kedd", "szerda", "csütörtök"], ["6", "4", "5", "7", "6"], ["9", "8", "9", "12", "10"], ["12", "14", "16", "19", "15"], ["15", "17", "19", "23", "18"], ["18", "12", "14", "17", "13"], ["21", "7", "9", "11", "8"]);

    /// <summary>The words of the value the keyboard is on, in the large picture of the chosen chart.</summary>
    private async Task<List<string>> Walk(params Key[] keys)
    {
        Book.ChoosePicture(Book.PicturesOf(Sheet)[^1]);
        await Settle(30);
        Book.EnlargeCommand.Execute(null);
        await Settle();
        var view = ((ChartPage)Shell.Page!).Chart;
        var said = new List<string>();
        // The mouse of whoever sits here may point at a value.
        view.Press(Key.Escape);
        foreach (var key in keys)
        {
            view.Press(key);
            said.Add(view.Said);
        }
        return said;
    }

    /// <summary>The panel of a chart with the keyboard and a screen reader; on its way the keyboard has been in the sheet, so the chart is chosen again.</summary>
    private async Task<ChartPanel> UsableChart(string what)
    {
        Usable(what);
        Book.ChoosePicture(Book.PicturesOf(Sheet)[^1]);
        await Settle(60);
        return (ChartPanel)Book.Panel!;
    }

    private async Task Back()
    {
        Shell.BackCommand.Execute(null);
        await Settle();
    }

    private async Task MoreKinds()
    {
        await NewBook();
        StockWeek();
        Go("A1");
        Book.NewChartCommand.Execute(null);
        await Settle(100);
        var make = (NewChartPanel)Book.Panel!;
        Same("12|26", $"{make.ShownForms.Count}|{make.Forms.Count}", "the everyday kinds are shown, not all of them");
        await Shot("kinds-few", WholePanel);
        PressPanel(Loc.Get("Chart_FormsMore"));
        await Settle(100);
        Same(26, make.ShownForms.Count, "all of them when one asks");
        Check(make.Forms.All(f => f.Text.Length > 0 && !f.Text.StartsWith("ChartForm_", StringComparison.Ordinal) && f.Sample is not null), "each with a name and a picture");
        await Shot("kinds-all", WholePanel);
        Usable("all kinds of charts");
        // The one that is chosen stays in the short list.
        make.Form = make.Forms.First(f => f.Form.Key == "Stock");
        PressPanel(Loc.Get("Chart_FormsLess"));
        await Settle();
        Same("13|Stock", $"{make.ShownForms.Count}|{make.ShownForms[^1].Form.Key}", "the chosen one stays");
        Book.ClosePanel();

        foreach (var key in RareKeys)
        {
            await NewBook();
            Action fill = key switch { "Stock" => () => StockWeek(), "Funnel" => () => Fill("A1", ["Lépés", "Hányan"], ["Érdeklődött", "1000"], ["Ajánlatot kért", "420"], ["Megrendelte", "150"], ["Visszatért", "60"]), "Treemap" or "Sunburst" => () => Spending(), "Box" => () => ShopPrices(), "Surface" or "Contour" => () => Weather(), _ => Months };
            fill();
            var position = Book.Book.History.Position;
            var panel = await MakeOf("A1", key, "Próba");
            Same(position + 1, Book.Book.History.Position, $"{key}: one step");
            var picture = View.Grid.PictureOf(Book.CurrentChart!)!;
            Tidy(picture, key);
            Check(picture.Hits.Count > 2, $"{key}: {picture.Hits.Count} values to point at");
            var read = key != "ColumnPoints";
            Check((panel.Reading is { Length: > 40 } r && !r.StartsWith("ChartRead_", StringComparison.Ordinal)) == read && panel.Use.Length > 10, $"{key}: how to read it: {panel.Reading}");
            await Shot("rare-" + key.ToLowerInvariant());
            panel = await UsableChart("a chart of the kind " + key);
            // With the keyboard through its values, told in words.
            var said = await Walk(Key.Right, Key.Right, Key.Right, Key.Down);
            Check(said.All(s => s.Length > 3 && !s.Contains("ChartDetail_", StringComparison.Ordinal)) && said.Distinct().Count() > 2, $"{key}: {string.Join(" / ", said)}");
            Tidy(((ChartPage)Shell.Page!).Chart.Picture!, key + " enlarged");
            await Shot("rare-large-" + key.ToLowerInvariant());
            await Back();
            // Without its numbers and its list of colours, and back.
            if (panel.CanValues)
            {
                panel.Values = !panel.Values;
                await Settle(60);
                Tidy(View.Grid.PictureOf(Book.CurrentChart!)!, key + " with its numbers the other way");
                Shell.UndoCommand.Execute(null);
                await Settle(60);
            }
            // Another kind and back in one step: nothing is lost.
            var was = Matrix.Sheets.Charts.ChartForm.Of(NowChart);
            var steps = Book.Book.History.Position;
            Book.ChoosePicture(Book.PicturesOf(Sheet)[^1]);
            await Settle(60);
            panel = (ChartPanel)Book.Panel!;
            panel.Form = panel.Forms.First(f => f.Form.Key == "Column");
            await Settle(60);
            Same("Column", Kind, key + ": made columns");
            Shell.UndoCommand.Execute(null);
            await Settle(60);
            Same($"{was!.Key}|{steps}", $"{Kind}|{Book.Book.History.Position}", key + ": and back in one step");
            Shell.UndoCommand.Execute(null);
            await Settle(60);
            Same($"0|{position}", $"{Book.PicturesOf(Sheet).Count}|{Book.Book.History.Position}", key + ": gone in one step");
            Book.ClosePanel();
        }
    }

    private async Task StockFromColumns()
    {
        await NewBook();
        // In an order Excel would refuse.
        Fill("A1", ["Nap", "Záró", "Min", "Max", "Nyitó"], ["hétfő", "55", "47", "58", "50"], ["kedd", "53", "52", "60", "55"], ["szerda", "50", "49", "57", "53"]);
        Go("A1");
        Book.NewChartCommand.Execute(null);
        await Settle(100);
        var make = (NewChartPanel)Book.Panel!;
        make.Form = make.Forms.First(f => f.Form.Key == "Stock");
        await Settle();
        Same("Ezt olvastam ki az adatokból: nyitó ár: Nyitó, legmagasabb ár: Max, legalacsonyabb ár: Min, záró ár: Záró. Ha nem így van, írd a fejlécükbe, melyik micsoda.", make.Prices, "it is told which column is what");
        await Shot("stock-new", WholePanel);
        make.MakeCommand.Execute(null);
        await Settle(200);
        var panel = (ChartPanel)Book.Panel!;
        Same("Nyitó Max Min Záró", string.Join(" ", Book.CurrentChart!.Chart!.Data.Series.Select(s => s.Name)), "in the order they are needed in");
        Check(panel.Prices?.StartsWith("Most így van rajzolva: nyitó ár: Nyitó, legmagasabb ár: Max", StringComparison.Ordinal) == true && panel.HasTicks && panel.OtherPrices is null, "the panel of the chart tells what is drawn: " + panel.Prices);
        // Other headings do not change the drawing by themselves; it is told, and a button does it.
        Book.Editor.SetInput(Sheet, 0, 1, "Nyitó");
        Book.Editor.SetInput(Sheet, 0, 4, "Záró");
        await Settle();
        Book.ChoosePicture(Book.PicturesOf(Sheet)[0]);
        await Settle();
        panel = (ChartPanel)Book.Panel!;
        Check(panel.Prices?.Contains("nyitó ár: Záró", StringComparison.Ordinal) == true && panel.OtherPrices?.Contains("nyitó ár: Nyitó", StringComparison.Ordinal) == true, "what is drawn, and what the headings say now: " + panel.Prices + " / " + panel.OtherPrices);
        await Shot("stock-headings", WholePanel);
        PressPanel(Loc.Get("Chart_PricesFix"));
        await Settle();
        Same("Nyitó Max Min Záró|", string.Join(" ", Book.CurrentChart!.Chart!.Data.Series.Select(s => s.Name)) + "|" + panel.OtherPrices, "drawn by the headings");
        for (var i = 0; i < 3; i++)
        {
            Shell.UndoCommand.Execute(null);
        }
        await Settle();
        Book.ChoosePicture(Book.PicturesOf(Sheet)[0]);
        await Settle();
        panel = (ChartPanel)Book.Panel!;
        // Three columns are still a stock chart, two are none: that is told, and nothing happens.
        panel.Lines.First(l => l.Text == "Nyitó").IsOn = false;
        await Settle();
        Same("Max Min Záró", string.Join(" ", Book.CurrentChart!.Chart!.Data.Series.Select(s => s.Name)), "without the opening price");
        panel.Lines.First(l => l.Text == "Max").IsOn = false;
        await Settle();
        Same(3, Book.CurrentChart!.Chart!.Data.Series.Count, "two prices are not enough");
        Check(Shell.Toast == Loc.Get("refused.chartStock") && panel.Lines.First(l => l.Text == "Max").IsOn, "it is told why: " + Shell.Toast);
        Shell.UndoCommand.Execute(null);
        await Settle();
        // Its parts have colours of their own.
        Same("Ahol emelkedett, Ahol csökkent, A vonalak", string.Join(", ", panel.Paints), "what can be coloured");
        panel.PaintOf = panel.Paints[1];
        panel.PaintCommand.Execute(0x8B1A1A);
        await Settle();
        Check(Dots(Color.FromRgb(0x8B, 0x1A, 0x1A)) > 200, "where it fell it is red");
        var said = await Walk(Key.Right, Key.Right);
        Check(said[^1].StartsWith("kedd", StringComparison.Ordinal) && said[^1].Contains("Max: 60", StringComparison.Ordinal) && said[^1].Contains("Záró: 53", StringComparison.Ordinal), "a day is told with all its prices: " + said[^1]);
        await Back();
        Book.ClosePanel();
        // Two columns only: the kind is offered with a made-up picture, and the panel says what is missing.
        await NewBook();
        Fill("A1", ["Nap", "Ár"], ["hétfő", "55"], ["kedd", "53"]);
        Go("A1");
        Book.NewChartCommand.Execute(null);
        await Settle(100);
        make = (NewChartPanel)Book.Panel!;
        make.Form = make.Forms.First(f => f.Form.Key == "Stock");
        await Settle();
        Check(make.FormProblem == Loc.Get("refused.chartStock") && !make.MakeCommand.CanExecute(null), "not with one price: " + make.FormProblem);
        await Shot("stock-too-few", WholePanel);
        make.Form = make.Forms.First(f => f.Form.Key == "Surface");
        Check(make.FormProblem == Loc.Get("refused.chartSurface") && !make.MakeCommand.CanExecute(null), "nor a surface: " + make.FormProblem);
        Book.ClosePanel();
    }

    private async Task ErrorsShown()
    {
        await NewBook();
        Fill("A1", ["Mérés", "Súly", "Eltérés", "Lefelé"], ["első", "10", "1", "0,5"], ["második", "14", "2", "1"], ["harmadik", "8", "0,5", "1,5"], ["negyedik", "20", "3", "2"]);
        var panel = await MakeOf("A1:B5", "Column", "Mérések");
        panel.SeriesCommand.Execute(null);
        await Settle();
        Check(panel is { HasSeries: true, CanErrors: true, HasErrors: false, HasErrorWays: false }, "error bars can be asked for");
        ChartErrors? now() => NowChart.Groups[0].Series[0].Errors.FirstOrDefault();
        var plain = View.Grid.PictureOf(Book.CurrentChart!)!.Shapes.Count;
        panel.ErrorOf = panel.ErrorKinds.First(k => k.Value == ErrorKind.Fixed);
        await Settle();
        Same("Fixed 1 True True", now() is { } e ? $"{e.Kind} {e.Amount} {e.Plus} {e.Minus}" : "", "a number to begin with that can be seen");
        Check(View.Grid.PictureOf(Book.CurrentChart!)!.Shapes.Count > plain, "drawn");
        await Shot("errors");
        await Shot("errors-panel", WholePanel);
        panel = await UsableChart("error bars");
        panel.ErrorAmount = "2,5";
        panel.DefaultCommand!.Execute(null);
        await Settle();
        Same(2.5, now()!.Amount, "a number of one's own");
        panel.ErrorAmount = "sok";
        panel.Commit();
        Same(Loc.F("refused.chartNumber", "sok"), panel.SeriesProblem, "what is no number is told");
        panel.ErrorAmount = "-1";
        panel.Commit();
        Same(Loc.Get("refused.chartErrorSize"), panel.SeriesProblem, "nor is it a length");
        panel.ErrorAmount = "2,5";
        panel.Commit();
        panel.ErrorEndsOf = panel.ErrorEndsAll[1];
        await Settle();
        Same("True False", $"{now()!.Plus} {now()!.Minus}", "only up");
        panel.ErrorOf = panel.ErrorKinds.First(k => k.Value == ErrorKind.Percent);
        await Settle();
        panel.ErrorAmount = "10%";
        panel.Commit();
        await Settle();
        Same("Percent 10 True False", $"{now()!.Kind} {now()!.Amount} {now()!.Plus} {now()!.Minus}", "ten percent, however it is typed");
        panel.ErrorEndsOf = panel.ErrorEndsAll[0];
        await Settle();
        var said = await Walk(Key.Right);
        Same("első, Súly: 10, a hibasáv 9 – 11", said[0], "from where to where, in words");
        await Back();
        foreach (var kind in new[] { ErrorKind.Deviation, ErrorKind.Standard })
        {
            panel.ErrorOf = panel.ErrorKinds.First(k => k.Value == kind);
            await Settle(60);
            Same($"{kind}|{kind == ErrorKind.Deviation}", $"{now()!.Kind}|{panel.AmountText is not null}", "from the numbers themselves");
            Check(panel.ErrorUse.Length > 20, panel.ErrorUse);
        }
        // From cells: the columns of the list are offered by their names.
        panel.ErrorOf = panel.ErrorKinds.First(k => k.Value == ErrorKind.Custom);
        await Settle();
        Same("Eltérés|Eltérés", $"{panel.PlusOf}|{panel.MinusOf}", "the first column that is not drawn");
        panel.MinusOf = panel.MinusCells.First(c => c.Text == "Lefelé");
        await Settle();
        said = await Walk(Key.Right, Key.Right);
        Same("második, Súly: 14, a hibasáv 13 – 16", said[^1], "each value has its own");
        await Shot("errors-own");
        await Back();
        Same("Fölfelé ebből az oszlopból|Lefelé ebből az oszlopból", $"{panel.PlusText}|{panel.MinusText}", "which column is for what");
        await Shot("errors-own-panel", WholePanel);
        panel = await UsableChart("error bars from cells");
        // Another kind keeps them; a pie has none, and that is told.
        panel.Form = panel.Forms.First(f => f.Form.Key == "Line");
        await Settle();
        Same("Custom", now()?.Kind.ToString(), "a line keeps them");
        panel.Form = panel.Forms.First(f => f.Form.Key == "Pie");
        await Settle();
        Same("Pie|" + Loc.F("Chart_Lost", Loc.Get("ChartLost_errors")), $"{Kind}|{Shell.Toast}", "what a pie has no room for is told");
        Shell.UndoCommand.Execute(null);
        await Settle();
        Same("Custom", now()?.Kind.ToString(), "and brought back");
        panel.ErrorOf = panel.ErrorKinds[0];
        await Settle();
        Check(now() is null && !panel.HasErrors, "none again");
        Book.ClosePanel();
        // Of points both numbers may be off.
        await NewBook();
        Fill("A1", ["Távolság", "Idő"], ["1", "2,1"], ["2", "3,9"], ["4", "6,2"], ["7", "8,8"]);
        panel = await MakeOf("A1", "Scatter", "Séta");
        panel.IsSeriesOpen = true;
        await Settle();
        Check(panel.HasErrorWays, "both ways");
        panel.ErrorOf = panel.ErrorKinds.First(k => k.Value == ErrorKind.Fixed);
        panel.ErrorWay = panel.ErrorWays[1];
        await Settle();
        Check(!panel.HasErrors, "nothing across yet");
        panel.ErrorOf = panel.ErrorKinds.First(k => k.Value == ErrorKind.Percent);
        await Settle();
        Same("False True", string.Join(" ", NowChart.Groups[0].Series[0].Errors.Select(x => x.Across)), "up and across");
        said = await Walk(Key.Right);
        Check(said[0].Contains("a hibasáv", StringComparison.Ordinal) && said[0].Contains("vízszintesen", StringComparison.Ordinal), said[0]);
        await Back();
        await Shot("errors-both");
        Book.ClosePanel();
    }

    private async Task TableUnderneath()
    {
        await NewBook();
        Months();
        var panel = await MakeOf("A1", "Column", "Félév");
        Check(panel is { CanTable: true, HasBelow: false }, "a table can be asked for");
        panel.HasBelow = true;
        await Settle();
        var picture = View.Grid.PictureOf(Book.CurrentChart!)!;
        Check(NowChart.Table is not null, "it is in the chart");
        if (picture.HasNoRoomForTable)
        {
            Check(panel.IsTableHidden, "too small for it, and that is told");
        }
        // Made small it has no room; the panel says so, and enlarged it is there.
        var drawing = Book.CurrentChart!.Drawing;
        Book.Do(() => Book.Editor.PlaceDrawing(Sheet, drawing, View.Grid.Room.PlaceOf(new Rect(20, 220, 260, 150)), true));
        await Settle();
        Book.ChoosePicture(Book.PicturesOf(Sheet)[0]);
        await Settle();
        panel = (ChartPanel)Book.Panel!;
        Check(View.Grid.PictureOf(Book.CurrentChart!)!.HasNoRoomForTable && panel.IsTableHidden, "a small chart is drawn without its table");
        await Shot("table-hidden");
        await Shot("table-hidden-panel", WholePanel);
        panel = await UsableChart("the table below");
        Book.EnlargeCommand.Execute(null);
        await Settle(200);
        var large = ((ChartPage)Shell.Page!).Chart.Picture!;
        Check(!large.HasNoRoomForTable && large.Shapes.OfType<TextShape>().Any(t => t.Text == "115"), "enlarged it has it");
        Tidy(large, "the table below, enlarged");
        await Shot("table-large");
        await Back();
        drawing = Book.PicturesOf(Sheet)[0].Drawing;
        Book.Do(() => Book.Editor.PlaceDrawing(Sheet, drawing, View.Grid.Room.PlaceOf(new Rect(20, 220, 640, 330)), true));
        await Settle();
        Book.ChoosePicture(Book.PicturesOf(Sheet)[0]);
        await Settle();
        panel = (ChartPanel)Book.Panel!;
        picture = View.Grid.PictureOf(Book.CurrentChart!)!;
        Check(!picture.HasNoRoomForTable && !panel.IsTableHidden && picture.Shapes.OfType<TextShape>().Any(t => t.Text == "115"), "in a larger one it is there");
        Tidy(picture, "the table below");
        await Shot("table-below");
        // It follows the cells.
        Book.Editor.SetInput(Sheet, 6, 2, "777");
        await Settle();
        Check(SeenTexts.Contains("777"), "it follows the cells");
        Shell.UndoCommand.Execute(null);
        await Settle();
        Book.ChoosePicture(Book.PicturesOf(Sheet)[0]);
        await Settle();
        panel = (ChartPanel)Book.Panel!;
        panel.Form = panel.Forms.First(f => f.Form.Key == "Scatter");
        await Settle();
        Same(Loc.F("Chart_Lost", Loc.Get("ChartLost_table")), Shell.Toast, "points have none, and that is told");
        Check(!panel.CanTable, "nor can they get one");
        Shell.UndoCommand.Execute(null);
        await Settle();
        Check(NowChart.Table is not null, "it comes back");
        panel.HasBelow = false;
        await Settle();
        Check(NowChart is { Table: null, Legend: not null }, "without it the list of colours is there again");
        Book.ClosePanel();
        // While sheets are worked on together nothing of a chart can be changed.
        Book.AddSheetCommand.Execute(null);
        await Settle();
        var home = Book.Book.Sheets[0];
        Book.Show(home);
        Book.Editor.SetTogether([.. Book.Book.Sheets]);
        await Settle();
        var before = Book.Book.History.Position;
        Shell.ShowToast("-");
        Book.NewChartCommand.Execute(null);
        await Settle();
        Check(Book.Panel is null && Book.Book.History.Position == before && Shell.Toast?.Contains("Csak ez a lap", StringComparison.Ordinal) == true, "no chart for several sheets at once: " + Shell.Toast);
        Book.Editor.SetTogether([]);
        await Settle();
    }

    private async Task BoxesAndGroups()
    {
        await NewBook();
        ShopPrices();
        var panel = await MakeOf("A1", "Box", "Hol mennyi a kenyér?");
        BoxStats Box(int i) => Book.CurrentChart!.Chart!.Data.Series[0].Boxes[i]!;
        Check(panel is { HasBoxes: true, HasSeries: false, HasBins: false } && panel.BoxOutliers && panel.BoxMean && !panel.BoxInner && !panel.BoxLine, "what a box shows");
        Same("980", string.Join(";", Box(0).Far), "the price far from the others");
        await Shot("box-panel", WholePanel);
        panel = await UsableChart("boxes");
        var said = await Walk(Key.Right);
        Check(said[0].StartsWith("A, ", StringComparison.Ordinal) && said[0].Contains("6 érték", StringComparison.Ordinal) && said[0].Contains("a középső 630", StringComparison.Ordinal) && said[0].Contains("kiugró: 980", StringComparison.Ordinal), "a box in words: " + said[0]);
        await Back();
        var first = Box(0).First;
        panel.QuartersOf = panel.Quarters[1];
        await Settle();
        Check(Box(0).First != first && NowChart.Groups[0].Series[0].Box.Inclusive, $"quarters the other way: {first} → {Box(0).First}");
        panel.BoxInner = true;
        panel.BoxLine = true;
        panel.BoxMean = false;
        await Settle();
        Same(new ChartBox(true, true, false, true, true), NowChart.Groups[0].Series[0].Box, "everything can be set");
        await Shot("box-all");
        for (var i = 0; i < 4; i++)
        {
            Shell.UndoCommand.Execute(null);
        }
        await Settle();
        Same(ChartBox.Usual, NowChart.Groups[0].Series[0].Box, "and taken back, one by one");
        Book.ClosePanel();

        // Groups: their colours, and a number nobody would see.
        await NewBook();
        Spending();
        panel = await MakeOf("A1", "Treemap", "Mire megy el?");
        Same("Lakás, Étel, Autó, Szórakozás", string.Join(", ", panel.Paints), "the groups can be coloured");
        panel.PaintOf = panel.Paints[1];
        panel.PaintCommand.Execute(0x2E8B57);
        await Settle();
        Check(Dots(Color.FromRgb(0x2E, 0x8B, 0x57)) > 2000, "with all that is in it");
        Check(panel.LeftOutText is null && panel.UnseenText is null, "nothing is left out");
        Book.Editor.SetInput(Sheet, 3, 2, "-6000");
        await Settle();
        Check(panel.UnseenText?.StartsWith("1 cella", StringComparison.Ordinal) == true, "a number below zero cannot be seen, and that is told: " + panel.UnseenText);
        Shell.UndoCommand.Execute(null);
        await Settle();
        Book.ChoosePicture(Book.PicturesOf(Sheet)[0]);
        await Settle();
        panel = (ChartPanel)Book.Panel!;
        Book.Editor.SetInput(Sheet, 9, 0, "Lakás");
        Book.Editor.SetInput(Sheet, 9, 2, "5000");
        await Settle();
        Same(null, panel.LeftOutText, "a group further down is another one");
        Book.Editor.SetInput(Sheet, 9, 0, "Szórakozás");
        Book.Do(() => Book.Editor.SetChartSource(Sheet, Book.PicturesOf(Sheet)[0].Drawing, Book.Editor.ChartSourceFor(Sheet, [Range("A1:C10")])));
        await Settle();
        Book.ChoosePicture(Book.PicturesOf(Sheet)[0]);
        await Settle();
        panel = (ChartPanel)Book.Panel!;
        Check(panel.LeftOutText?.StartsWith("1 sor", StringComparison.Ordinal) == true, "a number without a name beside others is told: " + panel.LeftOutText);
        await Shot("tree-left-out", WholePanel);
        said = await Walk(Key.Right, Key.Right);
        Check(said.All(s => s.Contains('%')), "a tile with its share: " + string.Join(" / ", said));
        await Back();
        panel.Form = panel.Forms.First(f => f.Form.Key == "Sunburst");
        await Settle();
        Check(Kind == "Sunburst" && SeenTexts.Contains("Lakás"), "around each other");
        Book.ClosePanel();
    }

    private async Task LinesAmongBars()
    {
        await NewBook();
        Months();
        var panel = await MakeOf("A1:C7", "Bar", "Félév");
        panel.IsSeriesOpen = true;
        await Settle();
        Same("Sáv, Vonal, Terület", string.Join(", ", panel.Marks), "what can stand among bars");
        panel.SeriesOf = panel.AllSeries[1];
        panel.Mark = panel.Marks.First(m => m.Value == ChartKind.Line);
        await Settle();
        Same("BarLines|True|False", $"{Kind}|{panel.Reading is not null}|{panel.CanOwnAxis}", "a line over the bars, with numbers of its own");
        await Shot("bar-line-made");
        Tidy(View.Grid.PictureOf(Book.CurrentChart!)!, "bars with a line");
        // The last bars have to stay.
        panel.SeriesOf = panel.AllSeries[0];
        panel.Mark = panel.Marks.First(m => m.Value == ChartKind.Line);
        await Settle();
        Same("BarLines|" + Loc.Get("refused.chartLastBar"), $"{Kind}|{Shell.Toast}", "the last bars stay");
        Shell.UndoCommand.Execute(null);
        await Settle();
        Same("Bar", Kind, "back in one step");
        panel.Form = panel.Forms.First(f => f.Form.Key == "Column");
        await Settle();
        Same("Oszlop, Vonal, Terület, Pontok", string.Join(", ", panel.Marks), "and among columns");
        panel.SeriesOf = panel.AllSeries[1];
        panel.Mark = panel.Marks.First(m => m.Value == ChartKind.Scatter);
        await Settle();
        Same("ColumnPoints", Kind, "points over the columns");
        await Shot("column-points-made");
        Book.ClosePanel();

        // What nobody here can change is told: a chart with a drawing over it and a colour that fades.
        var path = Path.Combine(OutDir, "megmarad.xlsx");
        File.WriteAllBytes(path, XlsxWriter.Write(Book.Book));
        var package = Matrix.Common.Ooxml.OoxmlPackage.Read(File.ReadAllBytes(path));
        var part = Book.PicturesOf(Sheet)[0].Drawing.ChartPart!;
        var text = package.Xml(part)!.ToString(System.Xml.Linq.SaveOptions.DisableFormatting);
        var from = text.IndexOf("<a:solidFill>", StringComparison.Ordinal);
        var to = text.IndexOf("</a:solidFill>", from, StringComparison.Ordinal) + "</a:solidFill>".Length;
        package.Set(part, System.Xml.Linq.XElement.Parse(text[..from] + "<a:gradFill><a:gsLst><a:gs pos=\"0\"><a:srgbClr val=\"1F77B4\"/></a:gs><a:gs pos=\"100000\"><a:srgbClr val=\"FFFFFF\"/></a:gs></a:gsLst><a:lin ang=\"5400000\"/></a:gradFill>" + text[to..]));
        File.WriteAllBytes(path, package.ToBytes());
        await NewBook();
        await Shell.OpenAsync(path);
        await Settle(200);
        Book.ChoosePicture(Book.PicturesOf(Sheet)[0]);
        await Settle();
        if (Book.Panel is not ChartPanel)
        {
            Book.EditChartCommand.Execute(null);
            await Settle();
        }
        panel = (ChartPanel)Book.Panel!;
        Same(Loc.F("Chart_Kept", Loc.Get("ChartKept_fills")), panel.KeptText, "what stays as it is, is told");
        await Shot("kept", WholePanel);
        panel = await UsableChart("a chart with something unknown");
        panel.Form = panel.Forms.First(f => f.Form.Key == "Treemap");
        await Settle();
        Same("Treemap|" + Loc.F("Chart_Lost", Loc.Get("ChartLost_fills")), $"{Kind}|{Shell.Toast}", "and when it would be lost");
        Shell.UndoCommand.Execute(null);
        await Settle();
        Book.ClosePanel();
    }

    /// <summary>All of the rare kinds on one sheet, for looking at them.</summary>
    private async Task RareSheet()
    {
        await NewBook();
        StockWeek();
        Spending("H1");
        ShopPrices("L1");
        Weather("O1");
        Fill("U1", ["Lépés", "Hányan"], ["Érdeklődött", "1000"], ["Ajánlatot kért", "420"], ["Megrendelte", "150"], ["Visszatért", "60"]);
        Fill("X1", ["Hónap", "Bevétel", "Kiadás"], ["január", "120", "80"], ["február", "95", "105"], ["március", "140", "90"], ["április", "160", "120"]);
        (string Cells, ChartForm Form, string Title)[] all =
        [
            ("A1:F6", new(ChartKind.Stock), "Részvény"), ("U1:V5", new(ChartKind.Funnel), "Hányan maradnak?"), ("H1:J9", new(ChartKind.Treemap), "Mire megy el?"), ("H1:J9", new(ChartKind.Sunburst), "Mire megy el? (körben)"), ("L1:M15", new(ChartKind.Box), "Kenyér ára"),
            ("P1:S7", new(ChartKind.Surface), "Hőmérséklet"), ("P1:S7", new(ChartKind.Contour), "Hőmérséklet felülről"), ("X1:Z5", new(ChartKind.Bar, Lines: true), "Sávok vonallal"), ("X1:Z5", new(ChartKind.Column, Points: true), "Oszlopok pontokkal"), ("X1:Z5", new(ChartKind.Column), "Táblázattal és hibasávval"),
        ];
        for (var i = 0; i < all.Length; i++)
        {
            Book.Editor.AddChart(Sheet, all[i].Form, Book.Editor.ChartSourceFor(Sheet, [Range(all[i].Cells)]), all[i].Title, View.Grid.Room.PlaceOf(new Rect(10 + (i % 2 * 540), 420 + (i / 2 * 340), 520, 320)));
        }
        var last = Matrix.Sheets.Files.Drawing.Of(Sheet)[^1];
        Book.Editor.SetChartTable(Sheet, last, true);
        Book.Editor.SetChartErrors(Sheet, last, 0, false, new Matrix.Sheets.Macros.ErrorLook(true, true, ErrorKind.Percent, 10));
        await Settle(200);
        Book.ClosePanel();
    }

    /// <summary>In every theme, and with very large letters: nothing sticks out, nothing covers anything, all can be read.</summary>
    private async Task RareLooks(int percent)
    {
        await RareSheet();
        foreach (var (theme, name) in new[] { (ThemeChoice.Light, "light"), (ThemeChoice.Dark, "dark"), (ThemeChoice.Neon, "neon") })
        {
            if (percent > 100 && theme == ThemeChoice.Neon)
            {
                continue;
            }
            host.Settings.Update(s => (s.Theme, s.TextScale) = (theme, percent / 100.0));
            Appearance.ApplyTheme(theme);
            await Settle(300);
            foreach (var chart in Book.PicturesOf(Sheet))
            {
                await RevealChart(chart);
                await Shot($"rare-{name}-{percent}-{chart.Drawing.Index + 1}", View.Grid);
                Tidy(View.Grid.PictureOf(chart)!, $"{chart.Label} ({name} {percent})");
                Book.ChoosePicture(chart);
                Book.EnlargeCommand.Execute(null);
                await Settle(60);
                var view = ((ChartPage)Shell.Page!).Chart;
                view.Press(Key.Right);
                view.Press(Key.Right);
                Check(view.Said.Length > 0, $"{chart.Label}: {view.Said}");
                await Shot($"rare-large-{name}-{percent}-{chart.Drawing.Index + 1}");
                Tidy(view.Picture!, $"{chart.Label} enlarged ({name} {percent})");
                Shell.BackCommand.Execute(null);
                await Settle(30);
            }
            // The panel with the long lists, in the theme.
            Book.ChoosePicture(Book.PicturesOf(Sheet)[^1]);
            Book.EditChartCommand.Execute(null);
            await Settle();
            if (Book.Panel is ChartPanel panel)
            {
                panel.FormsCommand.Execute(null);
                panel.IsSeriesOpen = true;
                await Settle(200);
                await Shot($"rare-panel-{name}-{percent}", WholePanel);
                Usable($"the panel of a chart ({name} {percent})");
            }
            Book.ClosePanel();
            Book.ChoosePicture(null);
        }
        host.Settings.Update(s => (s.Theme, s.TextScale) = (ThemeChoice.Light, 1));
        Appearance.ApplyTheme(ThemeChoice.Light);
        await Settle(200);
    }

    /// <summary>On paper and in a PDF there is what the screen shows.</summary>
    private async Task RareOnPaper()
    {
        await RareSheet();
        File.WriteAllBytes(Path.Combine(OutDir, "rare.xlsx"), XlsxWriter.Write(Book.Book));
        Book.Editor.SetPage(Sheet, Matrix.Sheets.Editing.PageSettings.Of(Sheet) with { Landscape = false, FitWidth = true, FitHeight = true });
        await Settle();
        var pages = WholeBook(Book);
        SavePages(pages, "rare-paper");
        var path = Path.Combine(OutDir, "rare.pdf");
        WritePdf(pages, path, "rare");
        var drawn = new DrawnPdf(path);
        Same(pages.PageCount, (await drawn.SizesAsync()).Count, "pages of the PDF");
        for (var i = 0; i < pages.PageCount; i++)
        {
            var (squares, most) = await Apart(pages, drawn, i, Path.Combine(OutDir, $"rare-{i + 1}"));
            Check(squares <= 0.5 && most <= 90, $"page {i + 1} of the PDF is the printed page: {squares:0.00} {most:0}");
        }
        Book.ClosePanel();
    }
}
